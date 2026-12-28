using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace Aether.Driving
{
    /// <summary>
    /// High-Resolution Toggleable Wet Weather, Wet-Patch Reflections, Overcast Shadows,
    /// 4-Wheel Rooster-Tail Spray, Diffuser Wake Plume & Onboard Camera Lens Raindrop System.
    /// Styled after broadcast heavy-rain F1 onboard footage while remaining zero-GC and 60 FPS on mobile.
    /// Press 'R' (PC/Editor) or call CycleWeatherPreset() / SetWeatherPreset() at runtime to toggle:
    ///   Dry -> Damp / Light Rain (Intermediates) -> Heavy Rain Storm (Full Wets).
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class W17WeatherVisualController : MonoBehaviour
    {
        [Header("Core References")]
        [SerializeField] private AetherVehiclePhysics vehiclePhysics;
        [SerializeField] private Camera targetCamera;
        [SerializeField] private Light sunLight;

        [Header("Toggleable Weather Mode")]
        [SerializeField] private TrackWeatherPreset weatherPreset = TrackWeatherPreset.Dry;
        [SerializeField] private bool allowKeyboardToggleR = true;
        [SerializeField, Min(0.1f)] private float transitionSpeed = 1.6f;

        [Header("Atmospheric Overcast, Mist & Shadows")]
        [SerializeField] private Color heavyRainFogColor = new Color(0.50f, 0.56f, 0.64f, 1f);
        [SerializeField] private float heavyRainFogDensity = 0.00145f;
        [SerializeField] private Color heavyRainSunColor = new Color(0.80f, 0.86f, 0.95f, 1f);
        [SerializeField, Range(0.15f, 1f)] private float heavyRainSunIntensityScale = 0.60f;
        [SerializeField, Range(0.2f, 1f)] private float heavyRainShadowStrength = 0.55f;

        [Header("Wet Track Reflections & Puddle Patches")]
        [SerializeField] private bool enableWetTrackMaterialResponse = true;
        [SerializeField, Range(0.4f, 1f)] private float wetAsphaltAlbedoDarken = 0.78f;
        [SerializeField, Range(0.5f, 0.98f)] private float wetAsphaltMaxSmoothness = 0.78f;

        [Header("High-Res Tyre Spray, Diffuser Plume & Falling Rain")]
        [SerializeField] private bool enableWheelSpray = true;
        [SerializeField] private bool enableFallingRainStreaks = true;
        [SerializeField] private bool enableCameraLensDroplets = true;
        [SerializeField, Range(0.4f, 2f)] private float sprayIntensityScale = 1.15f;

        private struct TrackMatBackup
        {
            public Material Mat;
            public bool HasBaseColor;
            public Color OrigBaseColor;
            public bool HasColor;
            public Color OrigColor;
            public bool HasSmoothness;
            public float OrigSmoothness;
            public bool HasGlossiness;
            public float OrigGlossiness;
        }

        private struct TrackRendererBackup
        {
            public Renderer Rend;
            public Material[] SharedOrig;
        }

        private struct LensDrop
        {
            public Image Img;
            public RectTransform Rect;
            public Vector2 NormPos;     // -0.5..0.5 screen-centered
            public Vector2 Vel;
            public float Life;
            public float MaxLife;
            public float BaseSize;
            public float MaxAlpha;
            public bool Active;
        }

        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private static readonly int ColorId = Shader.PropertyToID("_Color");
        private static readonly int SmoothnessId = Shader.PropertyToID("_Smoothness");
        private static readonly int GlossinessId = Shader.PropertyToID("_Glossiness");
        private static readonly int GlobalTrackWetnessId = Shader.PropertyToID("_W17TrackWetness");
        private static readonly int GlobalRainIntensityId = Shader.PropertyToID("_W17RainIntensity");
        private static readonly int SkyTintId = Shader.PropertyToID("_SkyTint");
        private static readonly int SkyGroundColorId = Shader.PropertyToID("_GroundColor");
        private static readonly int SkyAtmoId = Shader.PropertyToID("_AtmosphereThickness");
        private static readonly int SkyExposureId = Shader.PropertyToID("_Exposure");

        private readonly List<TrackMatBackup> trackMaterials = new List<TrackMatBackup>(32);
        private readonly List<TrackRendererBackup> trackRendererBackups = new List<TrackRendererBackup>(32);
        private readonly ParticleSystem[] wheelSprayEmitters = new ParticleSystem[4];
        private ParticleSystem diffuserSprayEmitter;
        private ParticleSystem fallingRainEmitter;

        private Texture2D volumetricMistTex;
        private Texture2D rainStreakTex;
        private Texture2D lensDropTex;
        private Sprite lensDropSprite;
        private Material sprayMat;
        private Material rainMat;

        private GameObject lensCanvasGo;
        private RectTransform lensCanvasRect;
        private LensDrop[] lensDrops;
        private int nextDropIdx;
        private float dropSpawnAccum;

        // Cached dry-scene lighting state so toggling back to Dry restores 1:1
        private bool dryFogEnabled;
        private FogMode dryFogMode;
        private Color dryFogColor;
        private float dryFogDensity;
        private Color drySunColor = Color.white;
        private float drySunIntensity = 1.2f;
        private float drySunShadowStrength = 0.85f;
        private Color dryAmbientSky;
        private Color dryAmbientEquator;
        private Color dryAmbientGround;
        private Material runtimeSkyboxInstance;
        private Material origSkyboxShared;
        private Color drySkyTint = new Color(0.38f, 0.55f, 0.80f, 1f);
        private Color drySkyGround = new Color(0.26f, 0.28f, 0.30f, 1f);
        private float drySkyAtmo = 0.72f;
        private float drySkyExposure = 1.32f;
        private bool lightingCached;

        private float currentWetnessVisual;
        private float currentRainVisual;
        private float lastGiRefreshWet = -1f;
        private TrackWeatherPreset appliedPreset;
        private readonly List<Material> suppressedUnlitMaterialInstances = new List<Material>(8);

        public TrackWeatherPreset CurrentWeatherPreset => weatherPreset;

        private void Awake()
        {
            if (vehiclePhysics == null)
                vehiclePhysics = GetComponent<AetherVehiclePhysics>(); if (vehiclePhysics == null) vehiclePhysics = FindAnyObjectByType<AetherVehiclePhysics>();
            if (targetCamera == null)
                targetCamera = Camera.main;
            if (sunLight == null)
                sunLight = FindPrimaryDirectionalLight();

            CacheDryLightingState();
            if (enableWetTrackMaterialResponse)
                CacheTrackSurfaceMaterials();

            BuildProceduralWeatherTexturesAndMaterials();
            if (enableWheelSpray) BuildSprayEmitters();
            if (enableFallingRainStreaks) BuildFallingRainEmitter();
            if (enableCameraLensDroplets) BuildLensDropletOverlay();

            appliedPreset = weatherPreset;
            ApplyWeatherToPhysics(weatherPreset, switchCompound: true);
            GetTargetWetRain(weatherPreset, out currentWetnessVisual, out currentRainVisual);
            ApplyAtmosphereAndTrackVisuals(currentWetnessVisual, currentRainVisual);
        }

        private void Start()
        {
            // Fallback guarantee so pitgebouw:Layer1 stays unlit even in scenes without AetherTimeOfDayDirector.
            if (Aether.Pipeline.AetherTimeOfDayDirector.Instance == null)
                Aether.Pipeline.AetherTimeOfDayDirector.SuppressForcedUnlitObjectsInScene(suppressedUnlitMaterialInstances);
        }

        private void OnDestroy()
        {
            // Restore original track sharedMaterials and destroy runtime clones so nothing leaks or dirties Editor assets
            RestoreTrackMaterials(destroyClones: true);
            for (int i = 0; i < suppressedUnlitMaterialInstances.Count; i++)
            {
                if (suppressedUnlitMaterialInstances[i] != null)
                    Destroy(suppressedUnlitMaterialInstances[i]);
            }
            suppressedUnlitMaterialInstances.Clear();
            if (lensCanvasGo != null) Destroy(lensCanvasGo);
            if (fallingRainEmitter != null) Destroy(fallingRainEmitter.gameObject);
            if (diffuserSprayEmitter != null) Destroy(diffuserSprayEmitter.gameObject);
            for (int i = 0; i < wheelSprayEmitters.Length; i++)
            {
                if (wheelSprayEmitters[i] != null) Destroy(wheelSprayEmitters[i].gameObject);
            }
            if (volumetricMistTex != null) Destroy(volumetricMistTex);
            if (rainStreakTex != null) Destroy(rainStreakTex);
            if (lensDropTex != null) Destroy(lensDropTex);
            if (lensDropSprite != null) Destroy(lensDropSprite);
            if (sprayMat != null) Destroy(sprayMat);
            if (rainMat != null) Destroy(rainMat);
            if (runtimeSkyboxInstance != null)
            {
                if (origSkyboxShared != null && RenderSettings.skybox == runtimeSkyboxInstance)
                    RenderSettings.skybox = origSkyboxShared;
                Destroy(runtimeSkyboxInstance);
            }
        }

        public void SetWeatherPreset(TrackWeatherPreset preset)
        {
            SetWeatherPreset(preset, switchCompound: true);
        }

        public void SetWeatherPreset(TrackWeatherPreset preset, bool switchCompound)
        {
            weatherPreset = preset;
            appliedPreset = preset;
            ApplyWeatherToPhysics(preset, switchCompound);
        }

        public void CycleWeatherPreset()
        {
            int next = ((int)weatherPreset + 1) % 3;
            SetWeatherPreset((TrackWeatherPreset)next, switchCompound: true);
        }

        private void Update()
        {
            if (allowKeyboardToggleR && Time.timeScale > 0.01f && WasToggleKeyPressed())
            {
                CycleWeatherPreset();
            }

            if (weatherPreset != appliedPreset)
            {
                appliedPreset = weatherPreset;
                ApplyWeatherToPhysics(weatherPreset, switchCompound: true);
            }

            float dt = Time.unscaledDeltaTime;
            GetTargetWetRain(weatherPreset, out float targetWet, out float targetRain);

            bool changed = !Mathf.Approximately(currentWetnessVisual, targetWet) ||
                           !Mathf.Approximately(currentRainVisual, targetRain);
            currentWetnessVisual = Mathf.MoveTowards(currentWetnessVisual, targetWet, dt * transitionSpeed);
            currentRainVisual = Mathf.MoveTowards(currentRainVisual, targetRain, dt * transitionSpeed);

            if (changed)
            {
                ApplyAtmosphereAndTrackVisuals(currentWetnessVisual, currentRainVisual);
                // Refresh skybox ambient/reflection GI once per transition completion (avoids 3x mid-transition hitches)
                bool finished = Mathf.Approximately(currentWetnessVisual, targetWet) && Mathf.Approximately(currentRainVisual, targetRain);
                if (finished && !Mathf.Approximately(currentWetnessVisual, lastGiRefreshWet))
                {
                    lastGiRefreshWet = currentWetnessVisual;
                    DynamicGI.UpdateEnvironment();
                    ReflectionProbe[] probes = FindObjectsByType<ReflectionProbe>(FindObjectsSortMode.None);
                    for (int i = 0; i < probes.Length; i++)
                    {
                        if (probes[i] != null && probes[i].enabled && probes[i].mode == ReflectionProbeMode.Realtime)
                            probes[i].RenderProbe();
                    }
                }
            }
        }

        private void LateUpdate()
        {
            if (Time.timeScale <= 0.01f) return;
            if (vehiclePhysics == null) return;
            if (targetCamera == null) targetCamera = Camera.main;

            float dt = Time.deltaTime;
            float speedKph = vehiclePhysics.SpeedKph;
            float speedMps = speedKph / 3.6f;

            if (enableWheelSpray)
                UpdateSprayEmitters(speedMps);
            if (enableFallingRainStreaks)
                UpdateFallingRainEmitter(speedMps);
            if (enableCameraLensDroplets)
                UpdateLensDroplets(dt, speedMps);
        }

        private static bool WasToggleKeyPressed()
        {
#if ENABLE_INPUT_SYSTEM
            if (Keyboard.current != null && Keyboard.current.rKey.wasPressedThisFrame)
                return true;
#endif
#if ENABLE_LEGACY_INPUT_MANAGER
            if (Input.GetKeyDown(KeyCode.R))
                return true;
#endif
            return false;
        }

        private void ApplyWeatherToPhysics(TrackWeatherPreset preset, bool switchCompound)
        {
            if (vehiclePhysics != null)
                vehiclePhysics.SetWeatherPreset(preset, switchCompound);
        }

        private static void GetTargetWetRain(TrackWeatherPreset preset, out float wet, out float rain)
        {
            switch (preset)
            {
                case TrackWeatherPreset.DampLightRain:
                    wet = 0.48f;
                    rain = 0.42f;
                    break;
                case TrackWeatherPreset.HeavyRainStorm:
                    wet = 0.96f;
                    rain = 1.00f;
                    break;
                default:
                    wet = 0f;
                    rain = 0f;
                    break;
            }
        }

        public void SyncDryBaselineFromScene()
        {
            // Called by AetherTimeOfDayDirector after switching Morning/Noon/Afternoon/Sunset/Night
            // so returning from Rain -> Dry restores the active Time-of-Day lighting instead of stale Awake values
            dryFogEnabled = RenderSettings.fog;
            dryFogMode = RenderSettings.fogMode;
            dryFogColor = RenderSettings.fogColor;
            dryFogDensity = RenderSettings.fogDensity;
            dryAmbientSky = RenderSettings.ambientSkyColor;
            dryAmbientEquator = RenderSettings.ambientEquatorColor;
            dryAmbientGround = RenderSettings.ambientGroundColor;
            if (sunLight == null) sunLight = FindPrimaryDirectionalLight();
            if (sunLight != null)
            {
                drySunColor = sunLight.color;
                drySunIntensity = sunLight.intensity;
                drySunShadowStrength = sunLight.shadowStrength;
            }
            lightingCached = true;
            ApplyAtmosphereAndTrackVisuals(currentWetnessVisual, currentRainVisual);
        }

        private void CacheDryLightingState()
        {
            dryFogEnabled = RenderSettings.fog;
            dryFogMode = RenderSettings.fogMode;
            dryFogColor = RenderSettings.fogColor;
            dryFogDensity = RenderSettings.fogDensity;
            dryAmbientSky = RenderSettings.ambientSkyColor;
            dryAmbientEquator = RenderSettings.ambientEquatorColor;
            dryAmbientGround = RenderSettings.ambientGroundColor;

            if (sunLight != null)
            {
                drySunColor = sunLight.color;
                drySunIntensity = sunLight.intensity;
                drySunShadowStrength = sunLight.shadowStrength;
            }
            if (RenderSettings.skybox != null && RenderSettings.skybox.HasProperty(SkyTintId))
            {
                origSkyboxShared = RenderSettings.skybox;
                runtimeSkyboxInstance = new Material(origSkyboxShared);
                drySkyTint = runtimeSkyboxInstance.GetColor(SkyTintId);
                if (runtimeSkyboxInstance.HasProperty(SkyGroundColorId)) drySkyGround = runtimeSkyboxInstance.GetColor(SkyGroundColorId);
                if (runtimeSkyboxInstance.HasProperty(SkyAtmoId)) drySkyAtmo = runtimeSkyboxInstance.GetFloat(SkyAtmoId);
                if (runtimeSkyboxInstance.HasProperty(SkyExposureId)) drySkyExposure = runtimeSkyboxInstance.GetFloat(SkyExposureId);
                RenderSettings.skybox = runtimeSkyboxInstance;
            }
            lightingCached = true;
        }

        private void CacheTrackSurfaceMaterials()
        {
            trackMaterials.Clear();
            HashSet<Material> seen = new HashSet<Material>();
            int trackLayer = LayerMask.NameToLayer("TrackSurface");

            Renderer[] allRenderers = FindObjectsByType<Renderer>(FindObjectsSortMode.None);
            for (int i = 0; i < allRenderers.Length; i++)
            {
                Renderer r = allRenderers[i];
                if (r == null) continue;

                string n = r.gameObject.name.ToLowerInvariant();
                bool isTrackMesh = (trackLayer >= 0 && r.gameObject.layer == trackLayer) ||
                                   n.Contains("asphalt") || n.Contains("kerb") || n.Contains("curb") ||
                                   n.Contains("road") || n.Contains("track");
                if (!isTrackMesh || n.Contains("grass") || n.Contains("friction_asphalt"))
                    continue;

                // Skip materials using Aether/W17 shaders that already respond globally via _W17TrackWetness
                // (avoids r.materials cloning which breaks SRP batching AND double-darkens wet asphalt into pitch black!)
                Material[] shared = r.sharedMaterials;
                bool hasLegacyTrackMat = false;
                for (int sm = 0; sm < shared.Length; sm++)
                {
                    Material mat = shared[sm];
                    if (mat == null || mat.shader == null) continue;
                    string shName = mat.shader.name;
                    if (shName != "Aether/TrackSurface_URP" && shName != "W17/PBR_MultiMatArray" && shName != "Aether/Foliage_URP")
                    {
                        hasLegacyTrackMat = true;
                        break;
                    }
                }
                if (!hasLegacyTrackMat) continue;

                Material[] origShared = new Material[shared.Length];
                System.Array.Copy(shared, origShared, shared.Length);
                Material[] mats = r.materials;
                trackRendererBackups.Add(new TrackRendererBackup { Rend = r, SharedOrig = origShared });
                for (int m = 0; m < mats.Length; m++)
                {
                    Material mat = mats[m];
                    if (mat == null || mat.shader == null || !seen.Add(mat)) continue;
                    string shName = mat.shader.name;
                    if (shName == "Aether/TrackSurface_URP" || shName == "W17/PBR_MultiMatArray" || shName == "Aether/Foliage_URP")
                        continue;

                    TrackMatBackup b = new TrackMatBackup
                    {
                        Mat = mat,
                        HasBaseColor = mat.HasProperty(BaseColorId),
                        OrigBaseColor = mat.HasProperty(BaseColorId) ? mat.GetColor(BaseColorId) : Color.white,
                        HasColor = mat.HasProperty(ColorId),
                        OrigColor = mat.HasProperty(ColorId) ? mat.GetColor(ColorId) : Color.white,
                        HasSmoothness = mat.HasProperty(SmoothnessId),
                        OrigSmoothness = mat.HasProperty(SmoothnessId) ? mat.GetFloat(SmoothnessId) : 0.2f,
                        HasGlossiness = mat.HasProperty(GlossinessId),
                        OrigGlossiness = mat.HasProperty(GlossinessId) ? mat.GetFloat(GlossinessId) : 0.2f
                    };
                    trackMaterials.Add(b);
                }
            }
        }

        private void RestoreTrackMaterials(bool destroyClones = false)
        {
            Shader.SetGlobalFloat(GlobalTrackWetnessId, 0f);
            Shader.SetGlobalFloat(GlobalRainIntensityId, 0f);
            for (int i = 0; i < trackMaterials.Count; i++)
            {
                TrackMatBackup b = trackMaterials[i];
                if (b.Mat == null) continue;
                if (b.HasBaseColor) b.Mat.SetColor(BaseColorId, b.OrigBaseColor);
                if (b.HasColor) b.Mat.SetColor(ColorId, b.OrigColor);
                if (b.HasSmoothness) b.Mat.SetFloat(SmoothnessId, b.OrigSmoothness);
                if (b.HasGlossiness) b.Mat.SetFloat(GlossinessId, b.OrigGlossiness);
            }

            if (destroyClones)
            {
                for (int i = 0; i < trackRendererBackups.Count; i++)
                {
                    TrackRendererBackup rb = trackRendererBackups[i];
                    if (rb.Rend != null && rb.SharedOrig != null)
                        rb.Rend.sharedMaterials = rb.SharedOrig;
                }
                for (int i = 0; i < trackMaterials.Count; i++)
                {
                    if (trackMaterials[i].Mat != null)
                        Destroy(trackMaterials[i].Mat);
                }
                trackRendererBackups.Clear();
                trackMaterials.Clear();
            }
        }

        private void ApplyAtmosphereAndTrackVisuals(float wet01, float rain01)
        {
            Shader.SetGlobalFloat(GlobalTrackWetnessId, Mathf.Clamp01(wet01));
            Shader.SetGlobalFloat(GlobalRainIntensityId, Mathf.Clamp01(rain01));
            if (lightingCached)
            {
                // Preserve Time-of-Day darkness: scale storm overcast colors by current dry ambient luminance (prevents night turning grey!)
                float dryLum = 0.2126f * dryAmbientSky.r + 0.7152f * dryAmbientSky.g + 0.0722f * dryAmbientSky.b;
                float todScale = Mathf.Clamp(dryLum / 0.45f, 0.12f, 1.0f);
                float nightFactor = Mathf.Clamp01(Shader.GetGlobalFloat("_AetherNightFactor"));
                todScale = Mathf.Min(todScale, Mathf.Lerp(1.0f, 0.18f, nightFactor));

                if (rain01 > 0.01f || wet01 > 0.01f)
                {
                    Camera mainCam = targetCamera != null ? targetCamera : Camera.main;
                    float farClip = mainCam != null ? Mathf.Clamp(mainCam.farClipPlane, 600f, 1000f) : 900f;
                    float minHorizonFog = 1.55f / farClip;

                    RenderSettings.fog = true;
                    RenderSettings.fogMode = FogMode.ExponentialSquared;
                    float mist = Mathf.Clamp01(rain01 * 0.85f + wet01 * 0.15f);
                    Color scaledRainFog = new Color(
                        heavyRainFogColor.r * todScale,
                        heavyRainFogColor.g * todScale,
                        heavyRainFogColor.b * todScale,
                        1f);
                    RenderSettings.fogColor = Color.Lerp(dryFogColor, scaledRainFog, mist);
                    float baseDryFog = Mathf.Max(dryFogEnabled ? dryFogDensity : minHorizonFog, minHorizonFog);
                    RenderSettings.fogDensity = Mathf.Lerp(baseDryFog, Mathf.Max(heavyRainFogDensity, minHorizonFog), mist);
                }
                else
                {
                    RenderSettings.fog = dryFogEnabled;
                    RenderSettings.fogMode = dryFogMode;
                    RenderSettings.fogColor = dryFogColor;
                    RenderSettings.fogDensity = dryFogDensity;
                }

                // Dramatic luminous cool-slate overcast ambient (scaled by ToD luminance)
                Color stormSky = new Color(0.46f * todScale, 0.52f * todScale, 0.60f * todScale, 1f);
                Color stormEq = new Color(0.36f * todScale, 0.41f * todScale, 0.47f * todScale, 1f);
                Color stormGnd = new Color(0.20f * todScale, 0.22f * todScale, 0.25f * todScale, 1f);
                RenderSettings.ambientSkyColor = Color.Lerp(dryAmbientSky, stormSky, rain01);
                RenderSettings.ambientEquatorColor = Color.Lerp(dryAmbientEquator, stormEq, rain01);
                RenderSettings.ambientGroundColor = Color.Lerp(dryAmbientGround, stormGnd, rain01);

                if (sunLight != null)
                {
                    sunLight.color = Color.Lerp(drySunColor, heavyRainSunColor, rain01);
                    sunLight.intensity = Mathf.Lerp(drySunIntensity, drySunIntensity * heavyRainSunIntensityScale, rain01);
                    sunLight.shadowStrength = Mathf.Lerp(drySunShadowStrength, heavyRainShadowStrength, rain01);
                    if (rain01 > 0.1f && sunLight.shadows == LightShadows.None)
                        sunLight.shadows = LightShadows.Soft;
                }

                // Dramatic Spa/Silverstone overcast storm skybox transition (never mutates shared asset!)
                if (runtimeSkyboxInstance != null)
                {
                    Color stormTint = new Color(0.34f * todScale, 0.38f * todScale, 0.44f * todScale, 1f);
                    Color stormGround = new Color(0.16f * todScale, 0.18f * todScale, 0.20f * todScale, 1f);
                    runtimeSkyboxInstance.SetColor(SkyTintId, Color.Lerp(drySkyTint, stormTint, rain01));
                    if (runtimeSkyboxInstance.HasProperty(SkyGroundColorId))
                        runtimeSkyboxInstance.SetColor(SkyGroundColorId, Color.Lerp(drySkyGround, stormGround, rain01));
                    if (runtimeSkyboxInstance.HasProperty(SkyAtmoId))
                        runtimeSkyboxInstance.SetFloat(SkyAtmoId, Mathf.Lerp(drySkyAtmo, 1.38f, rain01));
                    if (runtimeSkyboxInstance.HasProperty(SkyExposureId))
                        runtimeSkyboxInstance.SetFloat(SkyExposureId, Mathf.Lerp(drySkyExposure, 0.72f, rain01));
                }
            }

            if (enableWetTrackMaterialResponse)
            {
                float darken = Mathf.Lerp(1f, wetAsphaltAlbedoDarken, wet01);
                for (int i = 0; i < trackMaterials.Count; i++)
                {
                    TrackMatBackup b = trackMaterials[i];
                    if (b.Mat == null) continue;

                    // Give each track material subtle puddle-sheen smoothness variation
                    float matVar = 0.94f + 0.06f * Mathf.Sin(i * 1.7f);
                    float targetSmooth = Mathf.Clamp(wetAsphaltMaxSmoothness * matVar, 0.5f, 0.96f);

                    if (b.HasBaseColor)
                        b.Mat.SetColor(BaseColorId, new Color(b.OrigBaseColor.r * darken, b.OrigBaseColor.g * darken, b.OrigBaseColor.b * darken, b.OrigBaseColor.a));
                    if (b.HasColor)
                        b.Mat.SetColor(ColorId, new Color(b.OrigColor.r * darken, b.OrigColor.g * darken, b.OrigColor.b * darken, b.OrigColor.a));
                    if (b.HasSmoothness)
                        b.Mat.SetFloat(SmoothnessId, Mathf.Lerp(b.OrigSmoothness, targetSmooth, wet01));
                    if (b.HasGlossiness)
                        b.Mat.SetFloat(GlossinessId, Mathf.Lerp(b.OrigGlossiness, targetSmooth, wet01));
                }
            }
        }

        private void BuildProceduralWeatherTexturesAndMaterials()
        {
            volumetricMistTex = CreateVolumetricMistTexture(256);
            rainStreakTex = CreateRainStreakTexture(32, 128);
            lensDropTex = CreateLensDropletTexture(128);
            lensDropSprite = Sprite.Create(lensDropTex, new Rect(0, 0, lensDropTex.width, lensDropTex.height), new Vector2(0.5f, 0.5f), 100f);

            Shader volShader = Resources.Load<Shader>("W17_Shaders/Aether_VolumetricVFX_URP");
            if (volShader == null) volShader = Shader.Find("Aether/VolumetricVFX_URP");
            Shader partShader = Shader.Find("Universal Render Pipeline/Particles/Unlit");
            if (partShader == null) partShader = Shader.Find("Particles/Standard Unlit");
            if (partShader == null) partShader = Shader.Find("Sprites/Default");

            Shader spraySh = volShader != null ? volShader : partShader;
            if (spraySh != null)
            {
                sprayMat = new Material(spraySh);
                ConfigureTransparentParticleMat(sprayMat, volumetricMistTex);
                if (sprayMat.HasProperty("_WrapLight")) sprayMat.SetFloat("_WrapLight", 0.78f);
                if (sprayMat.HasProperty("_ForwardScatter")) sprayMat.SetFloat("_ForwardScatter", 0.85f);
                if (sprayMat.HasProperty("_NearFadeDist")) sprayMat.SetFloat("_NearFadeDist", 1.55f);
                if (sprayMat.HasProperty("_CurlSpeed")) sprayMat.SetFloat("_CurlSpeed", 0.65f);
            }
            else
            {
                Debug.LogWarning("[W17WeatherVisualController] No particle shader found for sprayMat.");
            }

            Shader rainSh = partShader != null ? partShader : volShader;
            if (rainSh != null)
            {
                rainMat = new Material(rainSh);
                ConfigureTransparentParticleMat(rainMat, rainStreakTex);
            }
            else
            {
                Debug.LogWarning("[W17WeatherVisualController] No particle shader found for rainMat.");
            }
        }

        private static void ConfigureTransparentParticleMat(Material mat, Texture2D tex)
        {
            mat.mainTexture = tex;
            if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", tex);
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", Color.white);
            if (mat.HasProperty("_Color")) mat.SetColor("_Color", Color.white);
            if (mat.HasProperty("_Surface")) mat.SetFloat("_Surface", 1f);
            if (mat.HasProperty("_Blend")) mat.SetFloat("_Blend", 0f);
            if (mat.HasProperty("_SrcBlend")) mat.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
            if (mat.HasProperty("_DstBlend")) mat.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
            if (mat.HasProperty("_SrcBlendAlpha")) mat.SetInt("_SrcBlendAlpha", (int)BlendMode.One);
            if (mat.HasProperty("_DstBlendAlpha")) mat.SetInt("_DstBlendAlpha", (int)BlendMode.OneMinusSrcAlpha);
            if (mat.HasProperty("_ZWrite")) mat.SetInt("_ZWrite", 0);
            if (mat.HasProperty("_Cull")) mat.SetInt("_Cull", (int)CullMode.Off);
            mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            mat.DisableKeyword("_ALPHATEST_ON");
            mat.SetOverrideTag("RenderType", "Transparent");
            mat.renderQueue = (int)RenderQueue.Transparent;
        }

        private void BuildSprayEmitters()
        {
            string[] names = { "Spray_FL", "Spray_FR", "Spray_RL", "Spray_RR" };
            for (int i = 0; i < 4; i++)
            {
                GameObject go = new GameObject(names[i]);
                go.transform.SetParent(transform, false);
                ParticleSystem ps = go.AddComponent<ParticleSystem>();

                var main = ps.main;
                main.loop = true;
                main.playOnAwake = true;
                main.simulationSpace = ParticleSystemSimulationSpace.World;
                main.startLifetime = new ParticleSystem.MinMaxCurve(0.28f, 0.62f);
                main.startSpeed = new ParticleSystem.MinMaxCurve(1.8f, 4.5f);
                main.startSize = new ParticleSystem.MinMaxCurve(0.45f, 1.05f);
                main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
                main.startColor = new Color(0.84f, 0.88f, 0.92f, 0.34f);
                main.gravityModifier = -0.05f;
                main.maxParticles = Application.isMobilePlatform ? 28 : 96;

                var emission = ps.emission;
                emission.rateOverTime = 0f;

                var shape = ps.shape;
                shape.shapeType = ParticleSystemShapeType.Cone;
                shape.angle = 18f;
                shape.radius = 0.14f;

                var sizeOverLife = ps.sizeOverLifetime;
                sizeOverLife.enabled = true;
                sizeOverLife.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 0.55f, 1f, 2.35f));

                var colOverLife = ps.colorOverLifetime;
                colOverLife.enabled = true;
                Gradient g = new Gradient();
                g.SetKeys(
                    new[] { new GradientColorKey(new Color(0.88f, 0.91f, 0.95f), 0f), new GradientColorKey(new Color(0.75f, 0.79f, 0.84f), 1f) },
                    new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(0.85f, 0.14f), new GradientAlphaKey(0f, 1f) });
                colOverLife.color = g;

                var rend = ps.GetComponent<ParticleSystemRenderer>();
                rend.sharedMaterial = sprayMat;
                rend.shadowCastingMode = ShadowCastingMode.Off;
                rend.receiveShadows = false;

                ps.Play();
                wheelSprayEmitters[i] = ps;
            }

            // Central rear diffuser wake rooster-tail plume
            GameObject diffGo = new GameObject("Diffuser_Spray");
            diffGo.transform.SetParent(transform, false);
            diffGo.transform.localPosition = new Vector3(0f, 0.28f, -2.35f);
            diffGo.transform.localRotation = Quaternion.Euler(-16f, 180f, 0f);
            diffuserSprayEmitter = diffGo.AddComponent<ParticleSystem>();

            var dm = diffuserSprayEmitter.main;
            dm.loop = true;
            dm.playOnAwake = true;
            dm.simulationSpace = ParticleSystemSimulationSpace.World;
            dm.startLifetime = new ParticleSystem.MinMaxCurve(0.42f, 0.85f);
            dm.startSpeed = new ParticleSystem.MinMaxCurve(3.0f, 7.5f);
            dm.startSize = new ParticleSystem.MinMaxCurve(0.95f, 1.95f);
            dm.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            dm.startColor = new Color(0.82f, 0.86f, 0.91f, 0.30f);
            dm.gravityModifier = -0.10f;
            dm.maxParticles = Application.isMobilePlatform ? 32 : 110;

            var de = diffuserSprayEmitter.emission;
            de.rateOverTime = 0f;

            var ds = diffuserSprayEmitter.shape;
            ds.shapeType = ParticleSystemShapeType.Box;
            ds.scale = new Vector3(1.1f, 0.35f, 0.25f);

            var dsol = diffuserSprayEmitter.sizeOverLifetime;
            dsol.enabled = true;
            dsol.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 0.65f, 1f, 2.65f));

            var dcol = diffuserSprayEmitter.colorOverLifetime;
            dcol.enabled = true;
            Gradient dg = new Gradient();
            dg.SetKeys(
                new[] { new GradientColorKey(new Color(0.85f, 0.89f, 0.93f), 0f), new GradientColorKey(new Color(0.72f, 0.76f, 0.82f), 1f) },
                new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(0.80f, 0.16f), new GradientAlphaKey(0f, 1f) });
            dcol.color = dg;

            var dr = diffuserSprayEmitter.GetComponent<ParticleSystemRenderer>();
            dr.sharedMaterial = sprayMat;
            dr.shadowCastingMode = ShadowCastingMode.Off;
            dr.receiveShadows = false;
            diffuserSprayEmitter.Play();
        }

        private void BuildFallingRainEmitter()
        {
            GameObject go = new GameObject("W17_FallingRainStreaks");
            fallingRainEmitter = go.AddComponent<ParticleSystem>();

            var main = fallingRainEmitter.main;
            main.loop = true;
            main.playOnAwake = true;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.40f, 0.68f);
            main.startSpeed = 0f;
            main.startSize = new ParticleSystem.MinMaxCurve(0.018f, 0.032f);
            main.startColor = new Color(0.88f, 0.94f, 1.00f, 0.36f);
            main.maxParticles = Application.isMobilePlatform ? 240 : 880;

            var emission = fallingRainEmitter.emission;
            emission.rateOverTime = 0f;

            var shape = fallingRainEmitter.shape;
            shape.shapeType = ParticleSystemShapeType.Box;
            shape.scale = new Vector3(20f, 1.5f, 20f);

            var vel = fallingRainEmitter.velocityOverLifetime;
            vel.enabled = true;
            vel.space = ParticleSystemSimulationSpace.World;
            vel.y = -22f;

            var rend = fallingRainEmitter.GetComponent<ParticleSystemRenderer>();
            rend.sharedMaterial = rainMat;
            rend.renderMode = ParticleSystemRenderMode.Stretch;
            rend.velocityScale = 0.032f;
            rend.lengthScale = 1.65f;
            rend.shadowCastingMode = ShadowCastingMode.Off;
            rend.receiveShadows = false;
            fallingRainEmitter.Play();
        }

        private void BuildLensDropletOverlay()
        {
            lensCanvasGo = new GameObject("W17_LensRainCanvas");
            Canvas canvas = lensCanvasGo.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 5; // Behind CMRT HUD so telemetry stays razor-sharp
            lensCanvasRect = lensCanvasGo.GetComponent<RectTransform>();

            CanvasScaler scaler = lensCanvasGo.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;

            int poolCount = Application.isMobilePlatform ? 22 : 34;
            lensDrops = new LensDrop[poolCount];
            for (int i = 0; i < poolCount; i++)
            {
                GameObject dropGo = new GameObject($"LensDrop_{i}");
                dropGo.transform.SetParent(lensCanvasGo.transform, false);
                Image img = dropGo.AddComponent<Image>();
                img.sprite = lensDropSprite;
                img.raycastTarget = false;
                img.color = new Color(1f, 1f, 1f, 0f);

                RectTransform rt = img.rectTransform;
                rt.anchorMin = new Vector2(0.5f, 0.5f);
                rt.anchorMax = new Vector2(0.5f, 0.5f);
                rt.pivot = new Vector2(0.5f, 0.5f);
                rt.sizeDelta = new Vector2(36f, 36f);

                lensDrops[i] = new LensDrop
                {
                    Img = img,
                    Rect = rt,
                    Active = false
                };
            }
        }

        private void UpdateSprayEmitters(float speedMps)
        {
            float maxWater = 0f;
            Vector3 backDir = -transform.forward;
            Vector3 upDir = transform.up;

            for (int i = 0; i < 4; i++)
            {
                ParticleSystem ps = wheelSprayEmitters[i];
                if (ps == null) continue;

                bool grounded = vehiclePhysics.TryGetWheelContactState(i, out bool isG, out Vector3 contactWorld, out _, out _) && isG;
                float waterMm = vehiclePhysics.GetWheelWaterDepthMm(i);
                if (waterMm > maxWater) maxWater = waterMm;

                var em = ps.emission;
                if (!grounded || waterMm < 0.08f || speedMps < 5f)
                {
                    em.rateOverTime = 0f;
                    continue;
                }

                // Position slightly behind & above wheel contact patch, angled up & back like F1 spray
                Vector3 sprayDir = (backDir * 0.84f + upDir * 0.54f).normalized;
                ps.transform.position = contactWorld + backDir * 0.24f + upDir * 0.16f;
                ps.transform.rotation = Quaternion.LookRotation(sprayDir, upDir);

                float speedFactor = Mathf.Clamp01((speedMps - 5f) / 62f);
                float waterFactor = Mathf.Clamp01(waterMm / 2.2f);
                float rate = Mathf.Lerp(10f, Application.isMobilePlatform ? 44f : 82f, speedFactor * speedFactor) *
                             Mathf.Lerp(0.35f, 1.35f, waterFactor) * sprayIntensityScale;
                em.rateOverTime = rate;

                var main = ps.main;
                main.startSpeed = Mathf.Lerp(1.6f, 6.2f, speedFactor);
                main.startSize = new ParticleSystem.MinMaxCurve(
                    Mathf.Lerp(0.36f, 0.72f, speedFactor),
                    Mathf.Lerp(0.75f, 1.55f, speedFactor));
                float alpha = Mathf.Clamp01(0.22f + 0.44f * speedFactor * waterFactor);
                main.startColor = new Color(0.88f, 0.92f, 0.97f, alpha);
            }

            if (diffuserSprayEmitter != null)
            {
                var de = diffuserSprayEmitter.emission;
                if (maxWater < 0.10f || speedMps < 12f)
                {
                    de.rateOverTime = 0f;
                }
                else
                {
                    float speedFactor = Mathf.Clamp01((speedMps - 12f) / 60f);
                    float waterFactor = Mathf.Clamp01(maxWater / 2.4f);
                    de.rateOverTime = Mathf.Lerp(12f, Application.isMobilePlatform ? 28f : 92f, speedFactor * speedFactor) *
                                      Mathf.Lerp(0.4f, 1.3f, waterFactor) * sprayIntensityScale;
                }
            }
        }

        private void UpdateFallingRainEmitter(float speedMps)
        {
            if (fallingRainEmitter == null || targetCamera == null) return;

            var em = fallingRainEmitter.emission;
            if (currentRainVisual < 0.02f)
            {
                em.rateOverTime = 0f;
                return;
            }

            // Anchor rain box ahead and above camera so streaks fly directly past the T-cam
            Vector3 camPos = targetCamera.transform.position;
            Vector3 fwd = transform.forward;
            // Keep rain volume 15..35m ahead of camera so NO raindrop ever clips right in front of the lens!
            fallingRainEmitter.transform.position = camPos + fwd * Mathf.Lerp(15f, 26f, Mathf.Clamp01(speedMps / 75f)) + Vector3.up * 7.5f;

            float maxRate = Application.isMobilePlatform ? 240f : 600f;
            em.rateOverTime = maxRate * currentRainVisual;

            var vel = fallingRainEmitter.velocityOverLifetime;
            Vector3 streakVel = (-fwd * (speedMps * 0.55f)) + (Vector3.down * Mathf.Lerp(18f, 26f, currentRainVisual));
            vel.x = streakVel.x;
            vel.y = streakVel.y;
            vel.z = streakVel.z;
        }

        private void UpdateLensDroplets(float dt, float speedMps)
        {
            if (lensDrops == null) return;

            float intensity = Mathf.Clamp01(currentRainVisual * 0.85f + currentWetnessVisual * Mathf.Clamp01(speedMps / 55f) * 0.45f);
            if (intensity > 0.03f)
            {
                float spawnRate = Mathf.Lerp(2f, Application.isMobilePlatform ? 14f : 22f, intensity);
                dropSpawnAccum += spawnRate * dt;
                while (dropSpawnAccum >= 1f)
                {
                    dropSpawnAccum -= 1f;
                    SpawnLensDrop(intensity);
                }
            }

            Vector2 canvasSize = lensCanvasRect != null && lensCanvasRect.rect.width > 10f
                ? lensCanvasRect.rect.size
                : new Vector2(1920f, 1080f);

            float windOutward = Mathf.Lerp(0.02f, 0.32f, Mathf.Clamp01(speedMps / 70f));
            for (int i = 0; i < lensDrops.Length; i++)
            {
                if (!lensDrops[i].Active) continue;
                ref LensDrop d = ref lensDrops[i];
                d.Life += dt;
                if (d.Life >= d.MaxLife || currentRainVisual < 0.01f && currentWetnessVisual < 0.01f)
                {
                    d.Active = false;
                    d.Img.color = new Color(1f, 1f, 1f, 0f);
                    continue;
                }

                // Aerodynamic radial streaking away from screen center at high F1 speeds
                Vector2 radial = d.NormPos.sqrMagnitude > 0.0004f ? d.NormPos.normalized : Vector2.up;
                d.NormPos += (radial * windOutward + Vector2.down * 0.035f + d.Vel) * dt;

                float t = d.Life / d.MaxLife;
                float fadeIn = Mathf.Clamp01(t / 0.12f);
                float fadeOut = 1f - Mathf.Clamp01((t - 0.55f) / 0.45f);
                float alpha = d.MaxAlpha * fadeIn * fadeOut * Mathf.Clamp01(intensity * 1.4f);

                d.Rect.anchoredPosition = new Vector2(d.NormPos.x * canvasSize.x, d.NormPos.y * canvasSize.y);
                float stretch = 1f + windOutward * 2.2f * Mathf.Clamp01(d.NormPos.magnitude * 2f);
                d.Rect.sizeDelta = new Vector2(d.BaseSize, d.BaseSize * stretch);
                float angle = Mathf.Atan2(radial.y, radial.x) * Mathf.Rad2Deg - 90f;
                d.Rect.localRotation = Quaternion.Euler(0f, 0f, angle);
                d.Img.color = new Color(0.92f, 0.96f, 1f, alpha);
            }
        }

        private void SpawnLensDrop(float intensity)
        {
            ref LensDrop d = ref lensDrops[nextDropIdx];
            nextDropIdx = (nextDropIdx + 1) % lensDrops.Length;

            // Bias slightly toward upper & outer windshield/lens edges so center apex sightline stays readable
            float x = Random.Range(-0.48f, 0.48f);
            float y = Random.Range(-0.38f, 0.48f);
            if (Mathf.Abs(x) < 0.14f && Mathf.Abs(y) < 0.14f)
                x += x >= 0f ? 0.18f : -0.18f;

            d.NormPos = new Vector2(x, y);
            d.Vel = new Vector2(Random.Range(-0.015f, 0.015f), Random.Range(-0.025f, 0.01f));
            d.Life = 0f;
            d.MaxLife = Random.Range(0.75f, 1.95f);
            d.BaseSize = Random.Range(12f, 28f) * Mathf.Lerp(0.85f, 1.18f, intensity);
            d.MaxAlpha = Random.Range(0.22f, 0.44f);
            d.Active = true;
        }

        private static Light FindPrimaryDirectionalLight()
        {
            Light[] lights = FindObjectsByType<Light>(FindObjectsSortMode.None);
            Light best = null;
            for (int i = 0; i < lights.Length; i++)
            {
                if (lights[i].type == LightType.Directional)
                {
                    if (best == null || lights[i].intensity > best.intensity)
                        best = lights[i];
                }
            }
            return best;
        }

        /// <summary>
        /// High-resolution 256x256 multi-octave FBM volumetric water-mist texture (looks like real turbulent spray).
        /// </summary>
        private static Texture2D CreateVolumetricMistTexture(int size)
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
                    float fbm = 0.54f * Mathf.PerlinNoise(u * 4.5f + 3.1f, v * 4.5f + 7.4f)
                              + 0.30f * Mathf.PerlinNoise(u * 9.5f + 13.7f, v * 9.5f + 2.3f)
                              + 0.16f * Mathf.PerlinNoise(u * 19.0f + 21.1f, v * 19.0f + 11.8f);

                    float a = Mathf.Clamp01(radial * (0.45f + 0.85f * fbm));
                    byte shade = (byte)Mathf.RoundToInt(Mathf.Lerp(210f, 255f, fbm));
                    px[y * size + x] = new Color32(shade, shade, 255, (byte)Mathf.RoundToInt(a * 255f));
                }
            }
            tex.SetPixels32(px);
            tex.Apply(false, true);
            return tex;
        }

        private static Texture2D CreateRainStreakTexture(int w, int h)
        {
            Texture2D tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
            tex.wrapMode = TextureWrapMode.Clamp;
            Color32[] px = new Color32[w * h];
            for (int y = 0; y < h; y++)
            {
                float ty = y / (float)(h - 1);
                float vFade = Mathf.Sin(ty * Mathf.PI);
                for (int x = 0; x < w; x++)
                {
                    float tx = (x + 0.5f) / w * 2f - 1f;
                    float hFade = Mathf.Clamp01(1f - Mathf.Abs(tx));
                    float a = hFade * hFade * vFade;
                    px[y * w + x] = new Color32(235, 244, 255, (byte)Mathf.RoundToInt(a * 255f));
                }
            }
            tex.SetPixels32(px);
            tex.Apply(false, true);
            return tex;
        }

        /// <summary>
        /// High-resolution 128x128 refractive onboard camera water-droplet texture with meniscus rim & highlight.
        /// </summary>
        private static Texture2D CreateLensDropletTexture(int size)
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
                    // Slight organic droplet oval
                    float r = Mathf.Sqrt((nx * nx) / 0.88f + (ny * ny) / 0.96f);
                    if (r >= 1f)
                    {
                        px[y * size + x] = new Color32(255, 255, 255, 0);
                        continue;
                    }

                    // Refractive meniscus edge + bright top-left specular highlight
                    float edgeFade = Mathf.Clamp01((1f - r) / 0.14f);
                    float rim = Mathf.Clamp01((r - 0.62f) / 0.34f);
                    float dx = nx + 0.28f;
                    float dy = ny - 0.30f;
                    float spec = Mathf.Exp(-(dx * dx + dy * dy) * 14f);
                    float bottomGlow = Mathf.Clamp01((-ny - 0.1f) * 0.7f) * (1f - rim * 0.5f);

                    float lum = Mathf.Clamp01(0.45f + 0.55f * spec + 0.30f * bottomGlow - 0.22f * rim);
                    float alpha = edgeFade * Mathf.Clamp01(0.22f + 0.52f * rim + 0.65f * spec);

                    byte c = (byte)Mathf.RoundToInt(lum * 255f);
                    byte b = (byte)Mathf.RoundToInt(Mathf.Clamp01(lum + 0.06f) * 255f);
                    px[y * size + x] = new Color32(c, c, b, (byte)Mathf.RoundToInt(alpha * 255f));
                }
            }
            tex.SetPixels32(px);
            tex.Apply(false, true);
            return tex;
        }
    }
}
