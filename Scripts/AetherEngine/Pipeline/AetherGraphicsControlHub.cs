using System;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Aether.Pipeline
{
    /// <summary>
    /// Centralized AAA mobile graphics & optimization master controller for Aether Engine v3.2.
    /// Separates hardware tier specs from granular 16-flag rendering features, drives URP +
    /// SRP-Batcher-safe global shader uniforms without material swaps, and runs a closed-loop
    /// thermal frame-time governor that protects locked 60/90/120 Hz pacing.
    /// </summary>
    [DefaultExecutionOrder(-110)]
    [DisallowMultipleComponent]
    public sealed class AetherGraphicsControlHub : MonoBehaviour
    {
        public const string PrefsKeyProfileJson = "Aether_GraphicsProfileJson_v2";

        private static readonly int ControlActiveId = Shader.PropertyToID("_AetherControlActive");
        private static readonly int ShaderTierId = Shader.PropertyToID("_AetherShaderTier");
        private static readonly int FeatureMaskAId = Shader.PropertyToID("_AetherFeatureMaskA");
        private static readonly int FeatureMaskBId = Shader.PropertyToID("_AetherFeatureMaskB");
        private static readonly int PuddleReflectBoostId = Shader.PropertyToID("_AetherPuddleReflectBoost");
        private static readonly int HemiReflectStrengthId = Shader.PropertyToID("_AetherHemiReflectStrength");
        private static readonly int ContactShadowOpacityId = Shader.PropertyToID("_AetherContactShadowOpacity");

        public static AetherGraphicsControlHub Instance { get; private set; }

        public event Action<AetherGraphicsSettings> OnSettingsApplied;

        [Header("Active Graphics & Optimization Profile")]
        [SerializeField] private AetherHardwareTier startupTier = AetherHardwareTier.Auto;
        [SerializeField] private bool loadSavedUserProfileOnAwake = true;
        [SerializeField] private AetherGraphicsSettings activeSettings = new AetherGraphicsSettings();

        [Header("Closed-Loop Thermal Governor")]
        [SerializeField] private float governorWarmupSeconds = 6f;
        [SerializeField] private float governorSampleWindowSeconds = 4f;
        [SerializeField, Range(0.02f, 0.10f)] private float renderScaleStep = 0.05f;

        private float warmupTimer;
        private float sampleTimer;
        private int sampleFrames;
        private float currentDynamicRenderScale = 1f;
        private float smoothedFps = 60f;
        private int thermalThrottleLevel;
        private Volume cachedVolume;
        private VolumeProfile runtimeVolumeProfileClone;

        public AetherGraphicsSettings ActiveSettings => activeSettings;
        public float SmoothedFps => smoothedFps;
        public float CurrentDynamicRenderScale => currentDynamicRenderScale;
        public int ThermalThrottleLevel => thermalThrottleLevel;

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(this);
                return;
            }
            Instance = this;

            if (loadSavedUserProfileOnAwake && PlayerPrefs.HasKey(PrefsKeyProfileJson))
            {
                string saved = PlayerPrefs.GetString(PrefsKeyProfileJson, string.Empty);
                if (!string.IsNullOrWhiteSpace(saved))
                {
                    activeSettings = AetherGraphicsSettings.FromJson(saved);
                    ApplySettings(activeSettings, saveToPrefs: false);
                    return;
                }
            }

            AetherHardwareTier resolved = startupTier == AetherHardwareTier.Auto
                ? DetectHardwareTier()
                : startupTier;
            ApplyTier(resolved, saveToPrefs: false);
        }

        private void OnDestroy()
        {
            if (runtimeVolumeProfileClone != null)
            {
                Destroy(runtimeVolumeProfileClone);
                runtimeVolumeProfileClone = null;
            }
            if (Instance == this) Instance = null;
        }

        /// <summary>
        /// Auto-detects the optimal 6-tier hardware profile using GPU model, RAM, CPU cores, and ultrawide aspect ratio.
        /// </summary>
        public static AetherHardwareTier DetectHardwareTier()
        {
            if (!Application.isMobilePlatform)
                return AetherHardwareTier.MobileUltra;

            int ramMb = SystemInfo.systemMemorySize;
            int cores = SystemInfo.processorCount;
            string gpu = (SystemInfo.graphicsDeviceName ?? string.Empty).ToLowerInvariant();
            float aspect = Screen.height > 0 ? (float)Mathf.Max(Screen.width, Screen.height) / Mathf.Min(Screen.width, Screen.height) : 1.78f;

            bool isUltraGpu =
                gpu.Contains("adreno (tm) 75") || gpu.Contains("adreno (tm) 8") ||
                gpu.Contains("apple a17") || gpu.Contains("apple a18") || gpu.Contains("apple a19") ||
                gpu.Contains("apple m") || gpu.Contains("immortalis-g720") || gpu.Contains("immortalis-g925") ||
                gpu.Contains("xclipse 94") || gpu.Contains("xclipse 95");

            bool isHighGpu = isUltraGpu ||
                gpu.Contains("adreno (tm) 73") || gpu.Contains("adreno (tm) 74") ||
                gpu.Contains("apple a15") || gpu.Contains("apple a16") ||
                gpu.Contains("immortalis") || gpu.Contains("mali-g715") || gpu.Contains("mali-g710");

            bool isMidPlusGpu = isHighGpu ||
                gpu.Contains("adreno (tm) 65") || gpu.Contains("adreno (tm) 66") || gpu.Contains("adreno (tm) 71") || gpu.Contains("adreno (tm) 72") ||
                gpu.Contains("apple a13") || gpu.Contains("apple a14") ||
                gpu.Contains("mali-g78") || gpu.Contains("mali-g77") || gpu.Contains("mali-g610");

            if (isUltraGpu && ramMb >= 7500)
                return aspect >= 2.12f ? AetherHardwareTier.MobileUltraWide : AetherHardwareTier.MobileUltra;
            if (isHighGpu && ramMb >= 5800)
                return AetherHardwareTier.MobileHigh;
            if (isMidPlusGpu && ramMb >= 4500)
                return AetherHardwareTier.MobileMidPlus;
            if (ramMb <= 3600 || cores <= 4)
                return AetherHardwareTier.MobileLow;

            return AetherHardwareTier.MobileMid;
        }

        public void ApplyTier(AetherHardwareTier tier, bool saveToPrefs = true)
        {
            AetherHardwareTier resolved = tier == AetherHardwareTier.Auto ? DetectHardwareTier() : tier;
            activeSettings = AetherGraphicsSettings.CreatePreset(resolved);
            ApplySettings(activeSettings, saveToPrefs);
        }

        public void ApplySettings(AetherGraphicsSettings settings, bool saveToPrefs = true)
        {
            if (settings == null) return;
            activeSettings = settings;
            thermalThrottleLevel = 0;
            currentDynamicRenderScale = Mathf.Clamp(settings.RenderScale, 0.50f, 1.25f);

            PushAllSubsystems();

            if (saveToPrefs)
                SaveUserProfile();

            OnSettingsApplied?.Invoke(activeSettings);
        }

        public void SetFeature(AetherGraphicsFeatures flag, bool enabled, bool saveToPrefs = true)
        {
            activeSettings.SetFeature(flag, enabled);
            PushAllSubsystems();
            if (saveToPrefs) SaveUserProfile();
            OnSettingsApplied?.Invoke(activeSettings);
        }

        public void SetRenderScale(float scale, bool saveToPrefs = true)
        {
            activeSettings.RenderScale = Mathf.Clamp(scale, 0.50f, 1.25f);
            currentDynamicRenderScale = activeSettings.RenderScale;
            PushUrpAndQuality();
            if (saveToPrefs) SaveUserProfile();
            OnSettingsApplied?.Invoke(activeSettings);
        }

        public void SetTargetFps(int fps, bool saveToPrefs = true)
        {
            activeSettings.TargetFps = Mathf.Clamp(fps, 30, 120);
            PushFramePacing();
            if (saveToPrefs) SaveUserProfile();
            OnSettingsApplied?.Invoke(activeSettings);
        }

        public void SaveUserProfile()
        {
            PlayerPrefs.SetString(PrefsKeyProfileJson, activeSettings.ToJson(false));
            PlayerPrefs.Save();
        }

        public void ResetToAutoDetect()
        {
            PlayerPrefs.DeleteKey(PrefsKeyProfileJson);
            ApplyTier(DetectHardwareTier(), saveToPrefs: false);
        }

        public string ExportProfileJson() => activeSettings.ToJson(true);

        public void ImportProfileJson(string json, bool saveToPrefs = true)
        {
            ApplySettings(AetherGraphicsSettings.FromJson(json), saveToPrefs);
        }

        private void PushAllSubsystems()
        {
            PushFramePacing();
            PushUrpAndQuality();
            PushPostProcessing();
            PushCameraCulling();
            PushGlobalShaderUniforms();
        }

        private void PushFramePacing()
        {
            QualitySettings.vSyncCount = 0;
            Screen.sleepTimeout = SleepTimeout.NeverSleep;
            Time.maximumDeltaTime = 0.05f;

            int refreshHz = Mathf.RoundToInt((float)Screen.currentResolution.refreshRateRatio.value);
            int target = activeSettings.TargetFps;
            if (Application.isMobilePlatform && refreshHz > 0)
                target = Mathf.Min(target, Mathf.Max(60, refreshHz));

            Application.targetFrameRate = Mathf.Clamp(target, 30, 120);
        }

        private void PushUrpAndQuality()
        {
            QualitySettings.anisotropicFiltering = activeSettings.AnisoMode;
            QualitySettings.globalTextureMipmapLimit = Mathf.Clamp(activeSettings.TextureMipmapLimit, 0, 2);
            QualitySettings.lodBias = Mathf.Clamp(activeSettings.LodBias, 0.50f, 2.00f);
            float clampedShadowDist = Mathf.Clamp(activeSettings.ShadowDistanceM, 0f, 80f);
            int clampedCascades = Mathf.Clamp(activeSettings.ShadowCascades, 1, 2);
            int clampedMsaa = activeSettings.MsaaSamples >= 4 ? 4 : 2;
            QualitySettings.shadowDistance = clampedShadowDist;
            QualitySettings.shadowCascades = clampedCascades;
            QualitySettings.antiAliasing = clampedMsaa;

#if !UNITY_EDITOR
            UniversalRenderPipelineAsset urp =
                (GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset) ??
                (QualitySettings.renderPipeline as UniversalRenderPipelineAsset);

            if (urp != null)
            {
                // Keep desktop at native 1.0x unless user explicitly supersamples; mobile uses exact RenderScale while Canvas HUD stays 100% native-res
                float effectiveScale = Application.isMobilePlatform
                    ? Mathf.Clamp(currentDynamicRenderScale, 0.50f, 1.25f)
                    : Mathf.Clamp(currentDynamicRenderScale, 0.75f, 1.25f);

                urp.renderScale = effectiveScale;
                urp.supportsHDR = activeSettings.EnableHdr;
                urp.shadowDistance = clampedShadowDist;
                urp.shadowCascadeCount = clampedCascades;
                urp.msaaSampleCount = clampedMsaa;
            }
#endif
        }

        private void PushPostProcessing()
        {
            if (cachedVolume == null)
                cachedVolume = FindAnyObjectByType<Volume>();
            if (cachedVolume == null || cachedVolume.sharedProfile == null)
                return;

            // Clone once so runtime tier switches never mutate the shared VolumeProfile asset on disk.
            if (runtimeVolumeProfileClone == null)
            {
                runtimeVolumeProfileClone = Instantiate(cachedVolume.sharedProfile);
                runtimeVolumeProfileClone.name = cachedVolume.sharedProfile.name + "_RuntimeClone";
                cachedVolume.profile = runtimeVolumeProfileClone;
            }

            bool wantBloom = activeSettings.EnableHdr && activeSettings.HasFeature(AetherGraphicsFeatures.PostProcessBloom);
            bool wantTonemap = activeSettings.EnableHdr && activeSettings.HasFeature(AetherGraphicsFeatures.PostProcessTonemapping);

            if (runtimeVolumeProfileClone.TryGet(out Bloom bloom))
                bloom.active = wantBloom;
            if (runtimeVolumeProfileClone.TryGet(out Tonemapping tonemap))
                tonemap.active = wantTonemap;

            // Strip heavy desktop-only effects from mobile TBDR GPUs
            if (runtimeVolumeProfileClone.TryGet(out MotionBlur mb))
                mb.active = false;
            if (runtimeVolumeProfileClone.TryGet(out DepthOfField dof))
                dof.active = false;
            if (runtimeVolumeProfileClone.TryGet(out FilmGrain fg))
                fg.active = false;
        }

        private void PushCameraCulling()
        {
            Camera cam = Camera.main;
            if (cam == null) return;

            cam.nearClipPlane = Mathf.Clamp(activeSettings.NearClipM, 0.1f, 0.3f);
            cam.farClipPlane = Mathf.Clamp(activeSettings.FarClipM, 600f, 1000f);
            cam.allowHDR = activeSettings.EnableHdr;
            cam.allowMSAA = activeSettings.MsaaSamples >= 2;

            UniversalAdditionalCameraData uac = cam.GetComponent<UniversalAdditionalCameraData>();
            if (uac != null)
            {
                uac.renderPostProcessing = activeSettings.EnableHdr &&
                    (activeSettings.HasFeature(AetherGraphicsFeatures.PostProcessBloom) ||
                     activeSettings.HasFeature(AetherGraphicsFeatures.PostProcessTonemapping));
                uac.antialiasing = AntialiasingMode.None; // Hardware 2x/4x MSAA beats post-process TAA/FXAA on mobile TBDR GPUs
            }

            if (GraphicsSettings.currentRenderPipeline == null)
                cam.layerCullSpherical = activeSettings.HasFeature(AetherGraphicsFeatures.SphericalLayerCulling);

            float[] dists = cam.layerCullDistances;
            if (dists == null || dists.Length != 32) dists = new float[32];

            int foliageLayer = LayerMask.NameToLayer("Foliage");
            int propsLayer = LayerMask.NameToLayer("Props");
            if (foliageLayer >= 0) dists[foliageLayer] = Mathf.Min(activeSettings.FoliageCullDistanceM, cam.farClipPlane);
            if (propsLayer >= 0) dists[propsLayer] = Mathf.Min(activeSettings.PropsCullDistanceM, cam.farClipPlane);
            cam.layerCullDistances = dists;
        }

        private void PushGlobalShaderUniforms()
        {
            // Global shader uniforms keep every material 100% SRP-Batcher compatible with zero variant explosion
            Shader.SetGlobalFloat(ControlActiveId, 1f);
            Shader.SetGlobalFloat(ShaderTierId, Mathf.Clamp(activeSettings.ShaderQualityTier, 0, 3));

            Vector4 maskA = new Vector4(
                activeSettings.HasFeature(AetherGraphicsFeatures.MetallicFlakes) ? 1f : 0f,
                activeSettings.HasFeature(AetherGraphicsFeatures.BodyworkRainBeads) ? 1f : 0f,
                activeSettings.HasFeature(AetherGraphicsFeatures.AsphaltQuartzGlint) ? 1f : 0f,
                activeSettings.HasFeature(AetherGraphicsFeatures.PuddleRipples) ? 1f : 0f);

            Vector4 maskB = new Vector4(
                activeSettings.HasFeature(AetherGraphicsFeatures.PuddleMirrorReflections) ? 1f : 0f,
                activeSettings.HasFeature(AetherGraphicsFeatures.HemisphereReflectionFallback) ? 1f : 0f,
                activeSettings.HasFeature(AetherGraphicsFeatures.ClearcoatPaint) ? 1f : 0f,
                activeSettings.HasFeature(AetherGraphicsFeatures.BroadcastClouds) ? 1f : 0f);

            Shader.SetGlobalVector(FeatureMaskAId, maskA);
            Shader.SetGlobalVector(FeatureMaskBId, maskB);
            Shader.SetGlobalFloat(PuddleReflectBoostId, activeSettings.PuddleReflectionIntensity);
            Shader.SetGlobalFloat(HemiReflectStrengthId, activeSettings.HemisphereReflectStrength);
            Shader.SetGlobalFloat(ContactShadowOpacityId,
                activeSettings.HasFeature(AetherGraphicsFeatures.UnderbodyContactShadow)
                    ? activeSettings.UnderbodyContactShadowOpacity
                    : 0f);
        }

        private void Update()
        {
            if (Time.timeScale <= 0.01f || !Application.isFocused)
            {
                sampleTimer = 0f;
                sampleFrames = 0;
                return;
            }

            float dt = Time.unscaledDeltaTime;
            if (dt > 0.0001f)
                smoothedFps = Mathf.Lerp(smoothedFps, 1f / dt, 0.08f);

            if (!activeSettings.EnableDynamicThermalScaler || !Application.isMobilePlatform)
                return;

            if (warmupTimer < governorWarmupSeconds)
            {
                warmupTimer += dt;
                return;
            }

            sampleFrames++;
            sampleTimer += dt;
            if (sampleTimer < governorSampleWindowSeconds)
                return;

            float windowFps = sampleFrames / sampleTimer;
            sampleTimer = 0f;
            sampleFrames = 0;

            float target = Mathf.Max(30f, Application.targetFrameRate);

            // Sustained dip below 86% of target FPS -> step down render scale cleanly
            if (windowFps < target * 0.86f && currentDynamicRenderScale > activeSettings.DynamicResMinScale + 0.005f)
            {
                currentDynamicRenderScale = Mathf.Max(activeSettings.DynamicResMinScale, currentDynamicRenderScale - renderScaleStep);
                thermalThrottleLevel = Mathf.Min(3, thermalThrottleLevel + 1);
                PushUrpAndQuality();
            }
            // Sustained headroom above 97% of target FPS -> gently recover render scale
            else if (windowFps >= target * 0.97f && currentDynamicRenderScale < activeSettings.RenderScale - 0.005f)
            {
                currentDynamicRenderScale = Mathf.Min(activeSettings.RenderScale, currentDynamicRenderScale + renderScaleStep * 0.5f);
                thermalThrottleLevel = Mathf.Max(0, thermalThrottleLevel - 1);
                PushUrpAndQuality();
            }
        }
    }
}
