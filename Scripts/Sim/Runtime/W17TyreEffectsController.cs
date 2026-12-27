using UnityEngine;
using Aether.Driving;

namespace Aether.Sim
{
    /// <summary>
    /// Phase 3 Zero-GC Tyre Smoke, Lockup Puff, Grass Kickup, and Single-Draw-Call Pooled Skidmarks.
    /// Driven 1:1 by live AetherVehiclePhysics contact patches, SlipRatio, SlipAngleDeg, and TrackSurfaceType.
    /// Runs in a single dynamic Mesh ring-buffer (1 draw call) so mid-tier phones stay locked at 60 FPS.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class W17TyreEffectsController : MonoBehaviour
    {
        private const int MaxSkidQuads = 768; // Ring buffer -> 0 runtime GC, 1 draw call total
        private const float MinSegmentDistM = 0.28f;

        [Header("Core Reference")]
        [SerializeField] private AetherVehiclePhysics vehiclePhysics;

        [Header("Lockup & Slide Thresholds")]
        [SerializeField, Range(0.10f, 0.45f)] private float brakeLockSlipThreshold = 0.19f;
        [SerializeField, Range(0.14f, 0.55f)] private float wheelspinSlipThreshold = 0.24f;
        [SerializeField, Range(6f, 22f)] private float lateralSlideDegThreshold = 12.5f;
        [SerializeField] private float minSpeedForEffectsKph = 12f;

        [Header("Visual Tuning")]
        [SerializeField] private bool enableTyreSmoke = true;
        [SerializeField] private bool enableSkidmarks = true;
        [SerializeField] private Color asphaltSmokeColor = new Color(0.90f, 0.91f, 0.93f, 0.42f);
        [SerializeField] private Color lockupSmokeColor = new Color(0.96f, 0.96f, 0.98f, 0.58f);
        [SerializeField] private Color grassDustColor = new Color(0.42f, 0.36f, 0.24f, 0.48f);
        [SerializeField] private Color skidmarkColor = new Color(0.05f, 0.05f, 0.06f, 0.72f);

        private readonly ParticleSystem[] wheelSmokeSystems = new ParticleSystem[4];
        private readonly Vector3[] prevLeftVert = new Vector3[4];
        private readonly Vector3[] prevRightVert = new Vector3[4];
        private readonly Vector3[] prevContactPos = new Vector3[4];
        private readonly bool[] hasPrevSkid = new bool[4];

        private GameObject skidMeshObj;
        private Mesh skidMesh;
        private Vector3[] skidVertices;
        private Vector3[] skidNormals;
        private Vector2[] skidUvs;
        private Color32[] skidColors;
        private int[] skidTriangles;
        private Texture2D skidTex;
        private int nextQuadIndex;
        private bool skidDirty;
        private bool skidBoundsInitialized;

        private Texture2D softSmokeTex;
        private Material smokeMat;
        private Material skidMat;

        public void AssignVehicle(AetherVehiclePhysics physics) => vehiclePhysics = physics;

        private void Awake()
        {
            if (vehiclePhysics == null) vehiclePhysics = GetComponent<AetherVehiclePhysics>();
            if (enableTyreSmoke) BuildSmokeEmitters();
            if (enableSkidmarks) BuildSkidmarkPool();
        }

        private void OnDestroy()
        {
            if (skidMeshObj != null) Destroy(skidMeshObj);
            if (skidMesh != null) Destroy(skidMesh);
            for (int i = 0; i < wheelSmokeSystems.Length; i++)
            {
                if (wheelSmokeSystems[i] != null) Destroy(wheelSmokeSystems[i].gameObject);
            }
            if (softSmokeTex != null) Destroy(softSmokeTex);
            if (skidTex != null) Destroy(skidTex);
            if (smokeMat != null) Destroy(smokeMat);
            if (skidMat != null) Destroy(skidMat);
        }

        private void LateUpdate()
        {
            if (Time.timeScale <= 0.01f) return;
            if (vehiclePhysics == null) return;

            float speedKph = vehiclePhysics.SpeedKph;
            skidDirty = false;

            for (int i = 0; i < 4; i++)
            {
                if (!vehiclePhysics.TryGetWheelContactState(
                        i,
                        out bool grounded,
                        out Vector3 contactWorld,
                        out Vector3 normalWorld,
                        out TrackSurfaceType surface))
                {
                    hasPrevSkid[i] = false;
                    SetSmokeRate(i, 0f, asphaltSmokeColor);
                    continue;
                }

                if (!grounded || speedKph < minSpeedForEffectsKph)
                {
                    hasPrevSkid[i] = false;
                    SetSmokeRate(i, 0f, asphaltSmokeColor);
                    continue;
                }

                WheelTelemetry wt = vehiclePhysics.GetWheelTelemetry(i);
                bool isLockup = wt.SlipRatio < -brakeLockSlipThreshold;
                bool isWheelspin = wt.SlipRatio > wheelspinSlipThreshold;
                float absSlipDeg = Mathf.Abs(wt.SlipAngleDeg);
                bool isLateralSlide = absSlipDeg > lateralSlideDegThreshold;
                bool isGrass = surface == TrackSurfaceType.FrictionAsphaltGrass;

                float lockIntensity = isLockup ? Mathf.Clamp01((-wt.SlipRatio - brakeLockSlipThreshold) / 0.45f) : 0f;
                float spinIntensity = isWheelspin ? Mathf.Clamp01((wt.SlipRatio - wheelspinSlipThreshold) / 0.50f) : 0f;
                float latIntensity = isLateralSlide ? Mathf.Clamp01((absSlipDeg - lateralSlideDegThreshold) / 14f) : 0f;
                float intensity = Mathf.Max(lockIntensity, Mathf.Max(spinIntensity, latIntensity));

                if (enableTyreSmoke)
                {
                    if (isGrass)
                    {
                        float grassRate = Mathf.Clamp01(speedKph / 120f) * 28f;
                        MoveAndEmitSmoke(i, contactWorld + normalWorld * 0.08f, grassRate, grassDustColor, 0.55f);
                    }
                    else if (intensity > 0.02f)
                    {
                        // Thermal tyre smoke density: cold lockup = wispy white; hot 125C+ rubber = thick volumetric plume
                        float meanTreadTempC = (wt.InnerTempC + wt.CenterTempC + wt.OuterTempC) * (1f / 3f);
                        float thermalDensity = Mathf.Clamp01((meanTreadTempC - 68f) / 62f);
                        float combinedDensity = Mathf.Clamp01(intensity * Mathf.Lerp(0.65f, 1.35f, thermalDensity));
                        Color col = isLockup ? lockupSmokeColor : asphaltSmokeColor;
                        col.a = Mathf.Clamp01(col.a * Mathf.Lerp(0.72f, 1.38f, thermalDensity));
                        float rate = Mathf.Lerp(12f, isLockup ? 68f : 48f, combinedDensity);
                        float size = Mathf.Lerp(0.48f, isLockup ? 1.28f : 0.98f, combinedDensity);
                        MoveAndEmitSmoke(i, contactWorld + normalWorld * 0.07f, rate, col, size);
                    }
                    else
                    {
                        SetSmokeRate(i, 0f, asphaltSmokeColor);
                    }
                }

                if (enableSkidmarks && !isGrass && intensity > 0.06f)
                {
                    float halfW = (i < 2) ? 0.135f : 0.180f; // Real 280mm F / 375mm R F1 tyre width
                    EmitSkidSegment(i, contactWorld, normalWorld, halfW, intensity);
                }
                else
                {
                    hasPrevSkid[i] = false;
                }
            }

            if (skidDirty && skidMesh != null)
            {
                skidMesh.vertices = skidVertices;
                skidMesh.normals = skidNormals;
                skidMesh.colors32 = skidColors;
                skidMesh.RecalculateBounds();
            }
        }

        private void MoveAndEmitSmoke(int idx, Vector3 worldPos, float rate, Color col, float startSize)
        {
            ParticleSystem ps = wheelSmokeSystems[idx];
            if (ps == null) return;
            ps.transform.position = worldPos;
            var main = ps.main;
            main.startColor = col;
            main.startSize = startSize;
            var em = ps.emission;
            em.rateOverTime = rate;
        }

        private void SetSmokeRate(int idx, float rate, Color col)
        {
            ParticleSystem ps = wheelSmokeSystems[idx];
            if (ps == null) return;
            var em = ps.emission;
            em.rateOverTime = rate;
        }

        private void EmitSkidSegment(int wheelIdx, Vector3 contact, Vector3 normal, float halfWidth, float intensity)
        {
            Vector3 lifted = contact + normal * 0.015f;
            if (!hasPrevSkid[wheelIdx])
            {
                Vector3 right = Vector3.Cross(normal, vehiclePhysics.transform.forward).normalized;
                prevLeftVert[wheelIdx] = lifted - right * halfWidth;
                prevRightVert[wheelIdx] = lifted + right * halfWidth;
                prevContactPos[wheelIdx] = lifted;
                hasPrevSkid[wheelIdx] = true;
                return;
            }

            Vector3 delta = lifted - prevContactPos[wheelIdx];
            float dist = delta.magnitude;
            if (dist < MinSegmentDistM) return;
            if (dist > 6f)
            {
                hasPrevSkid[wheelIdx] = false;
                return;
            }

            Vector3 segRight = Vector3.Cross(normal, delta / dist).normalized;
            Vector3 curLeft = lifted - segRight * halfWidth;
            Vector3 curRight = lifted + segRight * halfWidth;

            if (!skidBoundsInitialized)
            {
                // Avoid stretching the pooled mesh bounds back to world origin (0,0,0) before all slots fill
                for (int i = 0; i < skidVertices.Length; i++)
                {
                    skidVertices[i] = lifted;
                }
                skidBoundsInitialized = true;
            }

            int vBase = nextQuadIndex * 4;
            skidVertices[vBase + 0] = prevLeftVert[wheelIdx];
            skidVertices[vBase + 1] = prevRightVert[wheelIdx];
            skidVertices[vBase + 2] = curRight;
            skidVertices[vBase + 3] = curLeft;

            skidNormals[vBase + 0] = normal;
            skidNormals[vBase + 1] = normal;
            skidNormals[vBase + 2] = normal;
            skidNormals[vBase + 3] = normal;

            byte alpha = (byte)Mathf.RoundToInt(Mathf.Clamp01(intensity) * skidmarkColor.a * 255f);
            Color32 c = new Color32(
                (byte)(skidmarkColor.r * 255f),
                (byte)(skidmarkColor.g * 255f),
                (byte)(skidmarkColor.b * 255f),
                alpha);

            skidColors[vBase + 0] = c;
            skidColors[vBase + 1] = c;
            skidColors[vBase + 2] = c;
            skidColors[vBase + 3] = c;

            nextQuadIndex = (nextQuadIndex + 1) % MaxSkidQuads;
            prevLeftVert[wheelIdx] = curLeft;
            prevRightVert[wheelIdx] = curRight;
            prevContactPos[wheelIdx] = lifted;
            skidDirty = true;
        }

        private void BuildSmokeEmitters()
        {
            softSmokeTex = CreateVolumetricSmokeTexture(256);
            Shader sh = Resources.Load<Shader>("W17_Shaders/Aether_VolumetricVFX_URP");
            if (sh == null) sh = Shader.Find("Aether/VolumetricVFX_URP");
            if (sh == null) sh = Shader.Find("Universal Render Pipeline/Particles/Unlit");
            if (sh == null) sh = Shader.Find("Particles/Standard Unlit");
            if (sh == null) sh = Shader.Find("Sprites/Default");
            if (sh == null)
            {
                Debug.LogWarning("[W17TyreEffectsController] No particle shader available for tyre smoke; skipping smoke emitters.");
                return;
            }
            smokeMat = new Material(sh) { mainTexture = softSmokeTex };
            if (smokeMat.HasProperty("_BaseMap")) smokeMat.SetTexture("_BaseMap", softSmokeTex);
            if (smokeMat.HasProperty("_BaseColor")) smokeMat.SetColor("_BaseColor", Color.white);
            if (smokeMat.HasProperty("_WrapLight")) smokeMat.SetFloat("_WrapLight", 0.68f);
            if (smokeMat.HasProperty("_ForwardScatter")) smokeMat.SetFloat("_ForwardScatter", 0.52f);
            if (smokeMat.HasProperty("_NearFadeDist")) smokeMat.SetFloat("_NearFadeDist", 1.25f);
            if (smokeMat.HasProperty("_CurlSpeed")) smokeMat.SetFloat("_CurlSpeed", 0.42f);
            if (smokeMat.HasProperty("_Surface")) smokeMat.SetFloat("_Surface", 1f);
            if (smokeMat.HasProperty("_Blend")) smokeMat.SetFloat("_Blend", 0f);
            if (smokeMat.HasProperty("_SrcBlend")) smokeMat.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
            if (smokeMat.HasProperty("_DstBlend")) smokeMat.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            if (smokeMat.HasProperty("_SrcBlendAlpha")) smokeMat.SetInt("_SrcBlendAlpha", (int)UnityEngine.Rendering.BlendMode.One);
            if (smokeMat.HasProperty("_DstBlendAlpha")) smokeMat.SetInt("_DstBlendAlpha", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            if (smokeMat.HasProperty("_ZWrite")) smokeMat.SetInt("_ZWrite", 0);
            if (smokeMat.HasProperty("_Cull")) smokeMat.SetInt("_Cull", (int)UnityEngine.Rendering.CullMode.Off);
            smokeMat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            smokeMat.DisableKeyword("_ALPHATEST_ON");
            smokeMat.SetOverrideTag("RenderType", "Transparent");
            smokeMat.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;

            string[] names = { "Smoke_FL", "Smoke_FR", "Smoke_RL", "Smoke_RR" };
            for (int i = 0; i < 4; i++)
            {
                GameObject go = new GameObject(names[i]);
                go.transform.SetParent(transform, false);
                ParticleSystem ps = go.AddComponent<ParticleSystem>();

                var main = ps.main;
                main.loop = true;
                main.simulationSpace = ParticleSystemSimulationSpace.World;
                main.startLifetime = new ParticleSystem.MinMaxCurve(0.55f, 1.05f);
                main.startSpeed = new ParticleSystem.MinMaxCurve(0.6f, 1.8f);
                main.startSize = 0.65f;
                main.maxParticles = 64;

                var em = ps.emission;
                em.rateOverTime = 0f;

                var shape = ps.shape;
                shape.shapeType = ParticleSystemShapeType.Sphere;
                shape.radius = 0.14f;

                var sizeOverLife = ps.sizeOverLifetime;
                sizeOverLife.enabled = true;
                sizeOverLife.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 0.65f, 1f, 2.2f));

                var colOverLife = ps.colorOverLifetime;
                colOverLife.enabled = true;
                main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
                var rotOverLife = ps.rotationOverLifetime;
                rotOverLife.enabled = true;
                rotOverLife.z = new ParticleSystem.MinMaxCurve(-0.9f, 0.9f);

                // Aerodynamic turbulence curl so tyre smoke billows organically in the car wake
                var noise = ps.noise;
                noise.enabled = true;
                noise.strength = 0.65f;
                noise.frequency = 0.85f;
                noise.scrollSpeed = 0.45f;
                noise.quality = ParticleSystemNoiseQuality.Low;

                Gradient g = new Gradient();
                g.SetKeys(
                    new[] { new GradientColorKey(new Color(0.92f, 0.93f, 0.95f), 0f), new GradientColorKey(new Color(0.76f, 0.78f, 0.80f), 1f) },
                    new[] { new GradientAlphaKey(0.0f, 0f), new GradientAlphaKey(0.42f, 0.14f), new GradientAlphaKey(0.24f, 0.55f), new GradientAlphaKey(0f, 1f) });
                colOverLife.color = g;

                var rend = ps.GetComponent<ParticleSystemRenderer>();
                rend.sharedMaterial = smokeMat;
                rend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                rend.receiveShadows = false;

                wheelSmokeSystems[i] = ps;
            }
        }

        private void BuildSkidmarkPool()
        {
            skidMeshObj = new GameObject("W17_PooledSkidmarks");
            skidMeshObj.transform.position = Vector3.zero;
            skidMeshObj.transform.rotation = Quaternion.identity;

            MeshFilter mf = skidMeshObj.AddComponent<MeshFilter>();
            MeshRenderer mr = skidMeshObj.AddComponent<MeshRenderer>();

            skidVertices = new Vector3[MaxSkidQuads * 4];
            skidNormals = new Vector3[MaxSkidQuads * 4];
            skidUvs = new Vector2[MaxSkidQuads * 4];
            skidColors = new Color32[MaxSkidQuads * 4];
            skidTriangles = new int[MaxSkidQuads * 6];

            for (int q = 0; q < MaxSkidQuads; q++)
            {
                int v = q * 4;
                int t = q * 6;
                skidUvs[v + 0] = new Vector2(0f, 0f);
                skidUvs[v + 1] = new Vector2(1f, 0f);
                skidUvs[v + 2] = new Vector2(1f, 1f);
                skidUvs[v + 3] = new Vector2(0f, 1f);
                skidTriangles[t + 0] = v + 0;
                skidTriangles[t + 1] = v + 1;
                skidTriangles[t + 2] = v + 2;
                skidTriangles[t + 3] = v + 0;
                skidTriangles[t + 4] = v + 2;
                skidTriangles[t + 5] = v + 3;
            }

            skidMesh = new Mesh { name = "W17_Skidmarks_Pool" };
            skidMesh.MarkDynamic();
            skidMesh.vertices = skidVertices;
            skidMesh.normals = skidNormals;
            skidMesh.uv = skidUvs;
            skidMesh.colors32 = skidColors;
            skidMesh.triangles = skidTriangles;
            mf.sharedMesh = skidMesh;

            skidTex = CreateFeatheredSkidTexture(64);
            Shader sh = Shader.Find("Sprites/Default");
            if (sh == null) sh = Shader.Find("Universal Render Pipeline/Particles/Unlit");
            if (sh == null) sh = Resources.Load<Shader>("W17_Shaders/Aether_VolumetricVFX_URP");
            if (sh == null)
            {
                Debug.LogWarning("[W17TyreEffectsController] No shader available for skidmarks; skipping skid material.");
                return;
            }
            skidMat = new Material(sh) { mainTexture = skidTex };
            if (skidMat.HasProperty("_BaseMap")) skidMat.SetTexture("_BaseMap", skidTex);
            mr.sharedMaterial = skidMat;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;
        }

        /// <summary>
        /// High-resolution 256x256 multi-octave FBM volumetric billowing tyre smoke texture (AC / iRacing fidelity).
        /// </summary>
        private static Texture2D CreateVolumetricSmokeTexture(int size)
        {
            Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            tex.wrapMode = TextureWrapMode.Clamp;
            Color32[] px = new Color32[size * size];
            float inv = 1f / size;

            for (int y = 0; y < size; y++)
            {
                float ny = (y + 0.5f) * inv * 2f - 1f;
                for (int x = 0; x < size; x++)
                {
                    float nx = (x + 0.5f) * inv * 2f - 1f;
                    float dist = Mathf.Sqrt(nx * nx + ny * ny);
                    float radial = Mathf.Clamp01(1f - dist);
                    radial = radial * radial * (3f - 2f * radial);

                    float u = x * inv;
                    float v = y * inv;
                    float fbm = 0.52f * Mathf.PerlinNoise(u * 4.2f + 1.9f, v * 4.2f + 5.7f)
                              + 0.30f * Mathf.PerlinNoise(u * 8.8f + 11.3f, v * 8.8f + 3.1f)
                              + 0.18f * Mathf.PerlinNoise(u * 17.5f + 19.7f, v * 17.5f + 9.4f);

                    float alpha = Mathf.Clamp01(radial * radial * (0.35f + 1.15f * fbm));
                    byte shade = (byte)Mathf.RoundToInt(Mathf.Lerp(198f, 248f, fbm));
                    px[y * size + x] = new Color32(shade, shade, shade, (byte)Mathf.RoundToInt(alpha * 255f));
                }
            }
            tex.SetPixels32(px);
            tex.Apply(false, false);
            return tex;
        }

        private static Texture2D CreateSoftRadialTexture(int size)
        {
            Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            Color32[] px = new Color32[size * size];
            float c = (size - 1) * 0.5f;
            float invR = 1f / (size * 0.5f);
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = (x - c) * invR;
                    float dy = (y - c) * invR;
                    float r = Mathf.Clamp01(Mathf.Sqrt(dx * dx + dy * dy));
                    float a = Mathf.Pow(1f - r, 2.2f);
                    px[y * size + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(a * 255f));
                }
            }
            tex.SetPixels32(px);
            tex.Apply(false, false);
            return tex;
        }

        private static Texture2D CreateFeatheredSkidTexture(int size)
        {
            Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            tex.wrapMode = TextureWrapMode.Repeat;
            Color32[] px = new Color32[size * size];
            float inv = 1f / size;
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float u = (x + 0.5f) * inv;
                    float edge = Mathf.Sin(u * Mathf.PI);
                    float shoulder = Mathf.Pow(Mathf.Clamp01(edge * 1.15f), 0.55f);
                    // Subtle longitudinal rubber rib grain
                    float grain = 0.78f + 0.22f * Mathf.PerlinNoise(u * 14f, y * inv * 6f);
                    byte a = (byte)Mathf.RoundToInt(Mathf.Clamp01(shoulder * grain) * 255f);
                    px[y * size + x] = new Color32(255, 255, 255, a);
                }
            }
            tex.SetPixels32(px);
            tex.Apply(false, false);
            return tex;
        }
    }
}
