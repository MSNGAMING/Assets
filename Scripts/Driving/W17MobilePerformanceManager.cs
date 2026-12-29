using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Aether.Driving
{
    /// <summary>
    /// Keeps mid-tier Android/iOS phones cool and locked at 60 FPS WITHOUT downscaling
    /// Screen.SetResolution (so the CMRT HUD stays 100% native-resolution razor-sharp!).
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class W17MobilePerformanceManager : MonoBehaviour
    {
        public enum MobileTier
        {
            AutoDetect = 0,
            Budget45Fps = 1,
            MidTier60Fps = 2,
            Flagship90Fps = 3
        }

        public const string PrefsKeyMobileGraphicsTier = "Aether_MobileGraphicsTier_v1";

        [Header("Target Profile")]
        [SerializeField] private MobileTier performanceTier = MobileTier.AutoDetect;
        [SerializeField] private AetherVehiclePhysics vehiclePhysics;
        [SerializeField] private bool preventScreenSleep = true;
        [SerializeField] private bool enableThermalFpsGuard = true;

        [Header("Frame Pacing & Physics Sub-Steps")]
        [SerializeField, Range(30, 120)] private int midTierTargetFps = 60;
        [SerializeField, Range(2, 8)] private int midTierPhysicsSubSteps = 4;
        [SerializeField, Range(2, 8)] private int flagshipPhysicsSubSteps = 6;

        private float fpsCheckTimer;
        private int frameCount;
        private int thermalStepDowns;
        private float warmupTimer;

        private void Awake()
        {
            if (vehiclePhysics == null)
                vehiclePhysics = FindAnyObjectByType<AetherVehiclePhysics>();

            if (preventScreenSleep)
                Screen.sleepTimeout = SleepTimeout.NeverSleep;

            ApplyProfile();
        }

        public void ApplyProfile()
        {
            // Force crisp anisotropic filtering so asphalt & kerbs stay sharp down long straights
            QualitySettings.anisotropicFiltering = AnisotropicFiltering.ForceEnable;
            Time.maximumDeltaTime = 0.05f;

            if (!Application.isMobilePlatform)
            {
                QualitySettings.vSyncCount = 0;
                Application.targetFrameRate = 120;
                return;
            }

            QualitySettings.vSyncCount = 0;
            int savedTier = PlayerPrefs.GetInt(PrefsKeyMobileGraphicsTier, (int)performanceTier);
            MobileTier requested = (MobileTier)Mathf.Clamp(savedTier, 0, 3);
            MobileTier resolved = requested == MobileTier.AutoDetect
                ? DetectMobileTier()
                : requested;

            switch (resolved)
            {
                case MobileTier.Budget45Fps:
                    // Low-end / Battery mobile: locked 60 FPS, 1 cascade / 45m, 2x MSAA, LDR, 700m far clip
                    Application.targetFrameRate = 60;
                    ApplyUrpAndQualitySettings(45f, 1, 2, 0.78f, 0.74f, mipLimit: 1, enableHdr: false, farClipM: 700f);
                    ApplySphericalCullDistances(360f, 180f);
                    if (vehiclePhysics != null) vehiclePhysics.SetPhysicsSubSteps(3);
                    break;

                case MobileTier.MidTier60Fps:
                    // Mid-range mobile: locked 60 FPS, 1 cascade / 55m, 2x MSAA, LDR, 850m far clip
                    Application.targetFrameRate = midTierTargetFps;
                    ApplyUrpAndQualitySettings(55f, 1, 2, 0.96f, 0.90f, mipLimit: 0, enableHdr: false, farClipM: 850f);
                    ApplySphericalCullDistances(520f, 260f);
                    if (vehiclePhysics != null) vehiclePhysics.SetPhysicsSubSteps(midTierPhysicsSubSteps);
                    break;

                case MobileTier.Flagship90Fps:
                    // High-end / Flagship mobile: HDR + ACES/Bloom, 2 cascades / 80m, 4x MSAA, 1000m far clip
                    int hz = Mathf.RoundToInt((float)Screen.currentResolution.refreshRateRatio.value);
                    Application.targetFrameRate = hz >= 115 ? 120 : (hz >= 85 ? 90 : 60);
                    ApplyUrpAndQualitySettings(80f, 2, 4, 1.25f, 1.0f, mipLimit: 0, enableHdr: true, farClipM: 1000f);
                    ApplySphericalCullDistances(800f, 420f);
                    if (vehiclePhysics != null) vehiclePhysics.SetPhysicsSubSteps(flagshipPhysicsSubSteps);
                    break;
            }
        }

        public void ApplyGraphicsTier(W17GraphicsTier tier)
        {
            QualitySettings.vSyncCount = 0;
            QualitySettings.anisotropicFiltering = AnisotropicFiltering.ForceEnable;
            Time.maximumDeltaTime = 0.05f;
            Physics.defaultSolverIterations = 6;

            switch (tier)
            {
                case W17GraphicsTier.Battery60Fps:
                    Application.targetFrameRate = 60;
                    ApplyUrpAndQualitySettings(45f, 1, 2, 0.80f, 0.78f, mipLimit: 1, enableHdr: false, farClipM: 700f);
                    ApplySphericalCullDistances(360f, 180f);
                    if (vehiclePhysics != null) vehiclePhysics.SetPhysicsSubSteps(4);
                    break;

                case W17GraphicsTier.BalancedHigh60Fps:
                    Application.targetFrameRate = 60;
                    ApplyUrpAndQualitySettings(55f, 1, 2, 1.00f, 0.90f, mipLimit: 0, enableHdr: false, farClipM: 850f);
                    ApplySphericalCullDistances(520f, 260f);
                    if (vehiclePhysics != null) vehiclePhysics.SetPhysicsSubSteps(5);
                    break;

                case W17GraphicsTier.Xiaomi13ProUltra:
                default:
                    Application.targetFrameRate = Application.isMobilePlatform ? 60 : 120;
                    ApplyUrpAndQualitySettings(80f, 2, 4, 1.30f, 1.0f, mipLimit: 0, enableHdr: true, farClipM: 1000f);
                    ApplySphericalCullDistances(820f, 420f);
                    if (vehiclePhysics != null) vehiclePhysics.SetPhysicsSubSteps(Application.isMobilePlatform ? 6 : 8);
                    break;
            }
        }

        private static void ApplyUrpAndQualitySettings(
            float shadowDist,
            int cascades,
            int msaa,
            float lodBias,
            float mobileRenderScale = 1.0f,
            int mipLimit = 0,
            bool enableHdr = false,
            float farClipM = 850f)
        {
            float clampedShadow = Mathf.Clamp(shadowDist, 40f, 80f);
            int clampedCascades = Mathf.Clamp(cascades, 1, 2);
            int clampedMsaa = msaa >= 4 ? 4 : 2;

            QualitySettings.shadowDistance = clampedShadow;
            QualitySettings.shadowCascades = clampedCascades;
            QualitySettings.antiAliasing = clampedMsaa;
            QualitySettings.lodBias = lodBias;

            QualitySettings.globalTextureMipmapLimit = Application.isMobilePlatform ? Mathf.Max(0, mipLimit) : 0;
            QualitySettings.anisotropicFiltering = AnisotropicFiltering.ForceEnable;

            Camera cam = Camera.main;
            if (cam != null)
            {
                cam.nearClipPlane = 0.20f;
                cam.farClipPlane = Mathf.Clamp(farClipM, 600f, 1000f);
                cam.allowHDR = enableHdr;
                cam.allowMSAA = clampedMsaa >= 2;
            }

#if !UNITY_EDITOR
            UniversalRenderPipelineAsset urp =
                (GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset) ??
                (QualitySettings.renderPipeline as UniversalRenderPipelineAsset);
            if (urp != null)
            {
                // Desktop stays 1.0x crisp native; mobile scales 3D pass cleanly while keeping Canvas HUD 100% native-res
                urp.renderScale = Application.isMobilePlatform ? Mathf.Clamp(mobileRenderScale, 0.65f, 1.0f) : 1.0f;
                urp.supportsHDR = enableHdr;
                urp.shadowDistance = clampedShadow;
                urp.shadowCascadeCount = clampedCascades;
                urp.msaaSampleCount = clampedMsaa;
            }
#endif
        }

        private static void ApplySphericalCullDistances(float foliageDistM, float propsDistM)
        {
            Camera cam = Camera.main;
            if (cam == null) return;
            if (GraphicsSettings.currentRenderPipeline == null)
                cam.layerCullSpherical = true;
            float[] dists = cam.layerCullDistances;
            if (dists == null || dists.Length != 32) dists = new float[32];
            int foliageLayer = LayerMask.NameToLayer("Foliage");
            int propsLayer = LayerMask.NameToLayer("Props");
            if (foliageLayer >= 0) dists[foliageLayer] = foliageDistM;
            if (propsLayer >= 0) dists[propsLayer] = propsDistM;
            cam.layerCullDistances = dists;
        }

        private void Update()
        {
            if (!enableThermalFpsGuard || !Application.isMobilePlatform || thermalStepDowns >= 2)
                return;

            if (Time.timeScale <= 0.01f || !Application.isFocused)
            {
                fpsCheckTimer = 0f;
                frameCount = 0;
                return;
            }

            if (warmupTimer < 8f)
            {
                warmupTimer += Time.unscaledDeltaTime;
                return;
            }

            frameCount++;
            fpsCheckTimer += Time.unscaledDeltaTime;
            if (fpsCheckTimer < 6f) return;

            float avgFps = frameCount / fpsCheckTimer;
            fpsCheckTimer = 0f;
            frameCount = 0;

            if (avgFps < Application.targetFrameRate * 0.80f)
            {
                thermalStepDowns++;
                float nextShadow = Mathf.Max(32f, QualitySettings.shadowDistance - 14f);
                float nextLod = Mathf.Max(0.75f, QualitySettings.lodBias - 0.12f);
                ApplyUrpAndQualitySettings(nextShadow, 1, 2, nextLod);
                if (vehiclePhysics != null && thermalStepDowns >= 2)
                    vehiclePhysics.SetPhysicsSubSteps(3);
            }
        }

        private static MobileTier DetectMobileTier()
        {
            int ramMb = SystemInfo.systemMemorySize;
            int cores = SystemInfo.processorCount;
            string gpu = (SystemInfo.graphicsDeviceName ?? string.Empty).ToLowerInvariant();

            bool isFlagshipGpu =
                gpu.Contains("adreno (tm) 74") || gpu.Contains("adreno (tm) 75") || gpu.Contains("adreno (tm) 8") ||
                gpu.Contains("apple a16") || gpu.Contains("apple a17") || gpu.Contains("apple a18") || gpu.Contains("apple a19") ||
                gpu.Contains("immortalis") || gpu.Contains("xclipse 94");

            if (isFlagshipGpu && ramMb >= 7500) return MobileTier.Flagship90Fps;
            if (ramMb <= 3800 || cores <= 4) return MobileTier.Budget45Fps;
            return MobileTier.MidTier60Fps;
        }
    }
}
