using UnityEngine;
using Aether.Driving;

namespace Aether.Sim
{
    /// <summary>
    /// Phase 3 Car Visual Feedback Controller (zero-GC MaterialPropertyBlock rendering):
    /// - ActiveAero_FrontFlap & ActiveAero_RearFlap actuation (Z-Mode <-> X-Mode)
    /// - Carbon brake disc thermal emission glow (disc_fl..rr)
    /// - Non-spinning brake caliper hub/steer tracking (caliper_fl..rr)
    /// - Rear FIA RainLight_ERS 4Hz clipping / pit-limiter LED
    /// - Titanium Plank_Sparks emitter on high-speed bottoming
    /// </summary>
    [DefaultExecutionOrder(110)]
    [DisallowMultipleComponent]
    public sealed class W17CarVisualEffects : MonoBehaviour
    {
        private static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");
        private static readonly int GlobalCarSpeed01Id = Shader.PropertyToID("_W17CarSpeed01");

        [Header("Core Reference")]
        [SerializeField] private AetherVehiclePhysics vehiclePhysics;

        [Header("2026 Active Aero Flaps (Optional)")]
        [SerializeField] private Transform frontAeroFlap;
        [SerializeField] private Transform rearAeroFlap;
        [SerializeField] private Vector3 frontFlapOpenEuler = new Vector3(-14f, 0f, 0f);
        [SerializeField] private Vector3 rearFlapOpenEuler = new Vector3(-28f, 0f, 0f);

        [Header("Carbon Brake Disc Thermal Glow (disc_fl..rr)")]
        [SerializeField] private Renderer[] brakeDiscRenderers = new Renderer[4];
        [SerializeField] private float glowStartTempC = 460f;
        [SerializeField] private float glowMaxTempC = 1050f;
        [SerializeField, Range(0.5f, 6f)] private float maxEmissionIntensity = 3.2f;

        [Header("Non-Spinning Caliper Mounts (caliper_fl..rr)")]
        [SerializeField] private Transform[] caliperTransforms = new Transform[4];

        [Header("FIA Rear Rain / ERS Clipping LED (RainLight_ERS)")]
        [SerializeField] private Renderer rainLightRenderer;
        [SerializeField] private Color rainLightLedColor = new Color(1f, 0.05f, 0.02f, 1f);
        [SerializeField, Range(1f, 8f)] private float rainLightIntensity = 4.0f;

        [Header("Titanium Plank Sparks (Plank_Sparks)")]
        [SerializeField] private ParticleSystem plankSparksEmitter;
        [SerializeField] private float sparkTriggerRideHeightMm = 6.5f;
        [SerializeField] private float sparkMinSpeedKph = 175f;

        private Quaternion frontFlapBaseRot;
        private Quaternion rearFlapBaseRot;
        private readonly Transform[] caliperPivots = new Transform[4];
        private bool caliperPivotsBuilt;
        private MaterialPropertyBlock propBlock;
        private Material sparksMaterial;
        private readonly Color[] lastDiscGlow = new Color[4];
        private readonly bool[] discGlowInitialized = new bool[4];
        private bool rainLightInitialized;
        private bool lastRainLedOn;

        public void AutoWireFromCarHierarchy(AetherVehiclePhysics physics)
        {
            vehiclePhysics = physics;
            Transform root = physics != null ? physics.transform : transform;

            frontAeroFlap = FindChild(root, "front_active_aero") ?? FindChild(root, "ActiveAero_FrontFlap");
            rearAeroFlap = FindChild(root, "rear_active_aero") ?? FindChild(root, "ActiveAero_RearFlap");

            Transform rainT = FindChild(root, "rainlight_ers") ?? FindChild(root, "RainLight_ERS") ?? FindChild(root, "rearwing_top.005");
            rainLightRenderer = rainT != null ? rainT.GetComponentInChildren<Renderer>(true) : null;
            rainLightInitialized = false;

            string[] discNames = { "disc_fl", "disc_fr", "disc_rl", "disc_rr" };
            string[] acDiscFallbacks = { "g_Disc_LF", "g_Disc_RF", "g_Disc_LR", "g_Disc_RR" };
            string[] caliperNames = { "caliper_fl", "caliper_fr", "caliper_rl", "caliper_rr" };
            if (brakeDiscRenderers == null || brakeDiscRenderers.Length != 4) brakeDiscRenderers = new Renderer[4];
            if (caliperTransforms == null || caliperTransforms.Length != 4) caliperTransforms = new Transform[4];

            for (int i = 0; i < 4; i++)
            {
                Transform dt = FindChild(root, discNames[i]) ?? FindChild(root, acDiscFallbacks[i]);
                brakeDiscRenderers[i] = dt != null ? dt.GetComponentInChildren<Renderer>(true) : null;
                discGlowInitialized[i] = false;
                caliperTransforms[i] = FindChild(root, caliperNames[i]);
            }

            Transform sparksT = FindChild(root, "Plank_Sparks");
            if (sparksT == null)
            {
                GameObject spGo = new GameObject("Plank_Sparks");
                spGo.transform.SetParent(root, false);
                spGo.transform.localPosition = new Vector3(0f, 0.04f, -0.65f);
                sparksT = spGo.transform;
            }
            plankSparksEmitter = sparksT.GetComponent<ParticleSystem>();
            if (plankSparksEmitter == null)
            {
                plankSparksEmitter = BuildTitaniumSparksEmitter(sparksT.gameObject);
            }
        }

        private void OnDestroy()
        {
            if (sparksMaterial != null) Destroy(sparksMaterial);
        }

        private void Awake()
        {
            propBlock = new MaterialPropertyBlock();
            if (vehiclePhysics == null) vehiclePhysics = GetComponent<AetherVehiclePhysics>();

            if (frontAeroFlap != null) frontFlapBaseRot = frontAeroFlap.localRotation;
            if (rearAeroFlap != null) rearFlapBaseRot = rearAeroFlap.localRotation;

            // Caliper pivots are anchored cleanly in Start() once AetherVehiclePhysics finishes wheel hub calibration
        }

        private void LateUpdate()
        {
            if (vehiclePhysics == null) return;
            VehicleTelemetrySnapshot snap = vehiclePhysics.Telemetry;
            Shader.SetGlobalFloat(GlobalCarSpeed01Id, Mathf.Clamp01(snap.SpeedKph / 320f));

            UpdateActiveAeroFlaps(snap.ActiveAeroBlend);
            UpdateBrakeDiscGlow();
            UpdateNonSpinningCalipers();
            UpdateRainLightLed(in snap);
            UpdatePlankSparks(in snap);
        }

        private void UpdateActiveAeroFlaps(float blend)
        {
            float t = Mathf.Clamp01(blend);
            if (frontAeroFlap != null)
            {
                frontAeroFlap.localRotation = frontFlapBaseRot * Quaternion.Euler(frontFlapOpenEuler * t);
            }
            if (rearAeroFlap != null)
            {
                rearAeroFlap.localRotation = rearFlapBaseRot * Quaternion.Euler(rearFlapOpenEuler * t);
            }
        }

        private void UpdateBrakeDiscGlow()
        {
            if (brakeDiscRenderers == null) return;
            for (int i = 0; i < Mathf.Min(4, brakeDiscRenderers.Length); i++)
            {
                Renderer rend = brakeDiscRenderers[i];
                if (rend == null) continue;

                float tempC = vehiclePhysics.GetWheelTelemetry(i).BrakeDiscTempC;
                float norm = Mathf.InverseLerp(glowStartTempC, glowMaxTempC, tempC);
                Color glowColor = Color.black;
                if (norm > 0.01f)
                {
                    // Realistic carbon-carbon blackbody ramp: dark cherry -> bright orange-yellow
                    Color cherry = new Color(0.95f, 0.12f, 0.02f);
                    Color molten = new Color(1.00f, 0.62f, 0.14f);
                    glowColor = Color.Lerp(cherry, molten, norm * norm) * (norm * maxEmissionIntensity);
                }

                if (discGlowInitialized[i] &&
                    Mathf.Abs(glowColor.r - lastDiscGlow[i].r) < 0.01f &&
                    Mathf.Abs(glowColor.g - lastDiscGlow[i].g) < 0.01f &&
                    Mathf.Abs(glowColor.b - lastDiscGlow[i].b) < 0.01f)
                    continue;

                discGlowInitialized[i] = true;
                lastDiscGlow[i] = glowColor;

                if (glowColor == Color.black)
                {
                    rend.SetPropertyBlock(null);
                    continue;
                }

                rend.GetPropertyBlock(propBlock);
                propBlock.SetColor(EmissionColorId, glowColor);
                rend.SetPropertyBlock(propBlock);
            }
        }

        private void EnsureCaliperPivots()
        {
            if (caliperPivotsBuilt || caliperTransforms == null || vehiclePhysics == null) return;
            caliperPivotsBuilt = true;
            Quaternion chassisRot = vehiclePhysics.transform.rotation;

            for (int i = 0; i < Mathf.Min(4, caliperTransforms.Length); i++)
            {
                Transform cal = caliperTransforms[i];
                if (cal == null) continue;
                if (!vehiclePhysics.TryGetWheelVisualHubState(i, out Vector3 hubWorldPos, out _))
                    continue;

                if (cal.parent != null && cal.parent.name.EndsWith("_CaliperPivot", System.StringComparison.Ordinal))
                {
                    caliperPivots[i] = cal.parent;
                    continue;
                }

                Transform parent = vehiclePhysics.transform;
                Vector3 parentScale = parent != null ? parent.lossyScale : Vector3.one;
                if (Mathf.Abs(parentScale.x) < 1e-4f || Mathf.Abs(parentScale.y) < 1e-4f || Mathf.Abs(parentScale.z) < 1e-4f)
                    continue;

                GameObject pivotGo = new GameObject($"{cal.name}_CaliperPivot");
                Transform pivot = pivotGo.transform;
                pivot.SetParent(parent, false);
                pivot.position = hubWorldPos;
                pivot.rotation = chassisRot;
                pivot.localScale = new Vector3(1f / parentScale.x, 1f / parentScale.y, 1f / parentScale.z);
                cal.SetParent(pivot, true);
                caliperPivots[i] = pivot;
            }
        }

        private void UpdateNonSpinningCalipers()
        {
            if (caliperTransforms == null) return;
            if (!caliperPivotsBuilt) EnsureCaliperPivots();
            Quaternion chassisRot = vehiclePhysics.transform.rotation;

            for (int i = 0; i < Mathf.Min(4, caliperPivots.Length); i++)
            {
                Transform pivot = caliperPivots[i];
                if (pivot == null) continue;

                if (vehiclePhysics.TryGetWheelVisualHubState(i, out Vector3 hubWorldPos, out float steerDeg))
                {
                    pivot.position = hubWorldPos;
                    pivot.rotation = chassisRot * Quaternion.AngleAxis(steerDeg, Vector3.up);
                }
            }
        }

        private void UpdateRainLightLed(in VehicleTelemetrySnapshot snap)
        {
            if (rainLightRenderer == null) return;

            bool isWet = vehiclePhysics != null && vehiclePhysics.IsWetConditions;
            bool shouldBlink = snap.IsClipping || snap.IsSuperClipping || snap.PitLimiterActive || isWet;
            float freqHz = (isWet || snap.IsSuperClipping) ? 8.0f : 4.0f;
            bool ledOn = shouldBlink && (((int)(Time.time * freqHz) & 1) == 0);

            if (rainLightInitialized && ledOn == lastRainLedOn) return;
            rainLightInitialized = true;
            lastRainLedOn = ledOn;

            if (!ledOn)
            {
                rainLightRenderer.SetPropertyBlock(null);
                return;
            }

            rainLightRenderer.GetPropertyBlock(propBlock);
            propBlock.SetColor(EmissionColorId, rainLightLedColor * rainLightIntensity);
            rainLightRenderer.SetPropertyBlock(propBlock);
        }

        private void UpdatePlankSparks(in VehicleTelemetrySnapshot snap)
        {
            if (plankSparksEmitter == null) return;

            float minRh = Mathf.Min(snap.FrontRideHeightMm, snap.RearRideHeightMm);
            bool sparking = snap.SpeedKph >= sparkMinSpeedKph && minRh <= sparkTriggerRideHeightMm;

            var emission = plankSparksEmitter.emission;
            if (emission.enabled != sparking)
            {
                emission.enabled = sparking;
            }
            if (sparking)
            {
                float pen01 = Mathf.Clamp01((sparkTriggerRideHeightMm - minRh) / Mathf.Max(1f, sparkTriggerRideHeightMm));
                float spd01 = Mathf.Clamp01((snap.SpeedKph - sparkMinSpeedKph) / 140f);
                emission.rateOverTime = Mathf.Lerp(40f, 165f, Mathf.Max(pen01, spd01 * 0.7f));
                var main = plankSparksEmitter.main;
                main.startSpeed = new ParticleSystem.MinMaxCurve(Mathf.Lerp(7f, 16f, spd01), Mathf.Lerp(12f, 25f, spd01));
            }
        }

        private ParticleSystem BuildTitaniumSparksEmitter(GameObject go)
        {
            ParticleSystem ps = go.AddComponent<ParticleSystem>();
            var main = ps.main;
            main.loop = true;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.18f, 0.42f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(6f, 15f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.03f, 0.07f);
            main.startColor = new Color(1.0f, 0.78f, 0.28f, 1f);
            main.gravityModifier = 1.6f;
            main.maxParticles = 96;

            var em = ps.emission;
            em.rateOverTime = 75f;
            em.enabled = false;

            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Cone;
            shape.angle = 18f;
            shape.radius = 0.22f;
            shape.rotation = new Vector3(-12f, 180f, 0f);

            var rend = ps.GetComponent<ParticleSystemRenderer>();
            rend.renderMode = ParticleSystemRenderMode.Stretch;
            rend.velocityScale = 0.06f;
            rend.lengthScale = 2.4f;
            rend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            Shader sparkShader = Shader.Find("Universal Render Pipeline/Particles/Unlit");
            if (sparkShader == null) sparkShader = Shader.Find("Particles/Standard Unlit");
            if (sparkShader == null) sparkShader = Shader.Find("Sprites/Default");
            if (sparkShader != null)
            {
                // HDR-intense additive titanium sparks (exceeds 2.40 Bloom threshold for authentic F1 spark trails!)
                sparksMaterial = new Material(sparkShader) { name = "W17_TitaniumSparksMat" };
                Color hdrSpark = new Color(3.8f, 2.2f, 0.55f, 1f);
                if (sparksMaterial.HasProperty("_BaseColor")) sparksMaterial.SetColor("_BaseColor", hdrSpark);
                if (sparksMaterial.HasProperty("_Color")) sparksMaterial.SetColor("_Color", hdrSpark);
                if (sparksMaterial.HasProperty("_Surface")) sparksMaterial.SetFloat("_Surface", 1f);
                if (sparksMaterial.HasProperty("_Blend")) sparksMaterial.SetFloat("_Blend", 2f); // Additive
                if (sparksMaterial.HasProperty("_SrcBlend")) sparksMaterial.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
                if (sparksMaterial.HasProperty("_DstBlend")) sparksMaterial.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.One);
                if (sparksMaterial.HasProperty("_ZWrite")) sparksMaterial.SetInt("_ZWrite", 0);
                sparksMaterial.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
                rend.sharedMaterial = sparksMaterial;
            }
            return ps;
        }

        private static Transform FindChild(Transform root, string exactName)
        {
            if (root == null) return null;
            foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
            {
                if (string.Equals(t.name.Trim(), exactName, System.StringComparison.OrdinalIgnoreCase))
                    return t;
            }
            return null;
        }
    }
}
