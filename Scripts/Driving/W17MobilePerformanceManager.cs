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
                    // Low-end / Battery mobile: locked smooth 60 FPS via 0.76x 3D renderScale & half-res mips
                    Application.targetFrameRate = 60;
                    ApplyUrpAndQualitySettings(36f, 1, 0, 0.78f, 0.76f, mipLimit: 1);
                    ApplySphericalCullDistances(450f, 220f);
                    if (vehiclePhysics != null) vehiclePhysics.SetPhysicsSubSteps(3);
                    break;

                case MobileTier.MidTier60Fps:
                    // Mid-range mobile: locked 60 FPS, crisp 0.92x 3D renderScale, 2x MSAA, 2 shadow cascades
                    Application.targetFrameRate = midTierTargetFps;
                    ApplyUrpAndQualitySettings(78f, 2, 2, 1.10f, 0.92f, mipLimit: 0);
                    ApplySphericalCullDistances(840f, 420f);
                    if (vehiclePhysics != null) vehiclePhysics.SetPhysicsSubSteps(midTierPhysicsSubSteps);
                    break;

                case MobileTier.Flagship90Fps:
                    // High-end / Flagship Ultra mobile: native 1.0x renderScale, 3 cascades, locked 90/120 Hz cadence
                    int hz = Mathf.RoundToInt((float)Screen.currentResolution.refreshRateRatio.value);
                    Application.targetFrameRate = hz >= 115 ? 120 : (hz >= 85 ? 90 : 60);
                    ApplyUrpAndQualitySettings(115f, 3, 4, 1.35f, 1.0f, mipLimit: 0);
                    ApplySphericalCullDistances(1150f, 580f);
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
                    ApplyUrpAndQualitySettings(42f, 1, 0, 0.85f, 0.80f, mipLimit: 1);
                    if (vehiclePhysics != null) vehiclePhysics.SetPhysicsSubSteps(4);
                    break;

                case W17GraphicsTier.BalancedHigh60Fps:
                    Application.targetFrameRate = 60;
                    ApplyUrpAndQualitySettings(78f, 2, 2, 1.12f, 0.92f, mipLimit: 0);
                    if (vehiclePhysics != null) vehiclePhysics.SetPhysicsSubSteps(5);
                    break;

                case W17GraphicsTier.Xiaomi13ProUltra:
                default:
                    Application.targetFrameRate = Application.isMobilePlatform ? 60 : 120;
                    ApplyUrpAndQualitySettings(115f, 3, Application.isMobilePlatform ? 2 : 4, 1.40f, 1.0f, mipLimit: 0);
                    if (vehiclePhysics != null) vehiclePhysics.SetPhysicsSubSteps(Application.isMobilePlatform ? 6 : 8);
                    break;
            }
        }

        private static void ApplyUrpAndQualitySettings(float shadowDist, int cascades, int msaa, float lodBias, float mobileRenderScale = 1.0f, int mipLimit = 0)
        {
            QualitySettings.shadowDistance = shadowDist;
            QualitySettings.shadowCascades = cascades;
            QualitySettings.antiAliasing = msaa;
            QualitySettings.lodBias = lodBias;

            UniversalRenderPipelineAsset urp =
                (GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset) ??
                (QualitySettings.renderPipeline as UniversalRenderPipelineAsset);
            QualitySettings.globalTextureMipmapLimit = Application.isMobilePlatform ? Mathf.Max(0, mipLimit) : 0;
            QualitySettings.anisotropicFiltering = AnisotropicFiltering.ForceEnable;
#if !UNITY_EDITOR
            if (urp != null)
            {
                // Desktop stays 1.0x crisp native; mobile scales 3D pass cleanly while keeping Canvas HUD 100% native-res
                urp.renderScale = Application.isMobilePlatform ? Mathf.Clamp(mobileRenderScale, 0.65f, 1.0f) : 1.0f;
                urp.shadowDistance = Application.isMobilePlatform ? shadowDist : Mathf.Max(shadowDist, 140f);
                urp.shadowCascadeCount = Application.isMobilePlatform ? Mathf.Clamp(cascades, 1, 4) : 4;
                urp.msaaSampleCount = Application.isMobilePlatform ? (msaa <= 0 ? 1 : msaa) : 4;
            }
#endif
        }

        private static void ApplySphericalCullDistances(float foliageDistM, float propsDistM)
        {
            Camera cam = Camera.main;
            if (cam == null) return;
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
