using UnityEngine;

namespace Aether.Pipeline
{
    public enum AetherAudioOutputDevice
    {
        AutoDetect = 0,
        DeviceSpeaker = 1,
        Headphones = 2
    }

    /// <summary>
    /// Broadcast Camera Dynamics Profile (G-force head lag, speed-coupled FOV expansion,
    /// look-to-apex yaw anticipation, and kerb/high-speed micro-vibration).
    /// Zero-GC spring-damper solver designed to plug cleanly into W17SimCameraRig or any chase/cockpit camera.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class AetherCameraDynamicsProfile : MonoBehaviour
    {
        [Header("Speed-Coupled FOV")]
        [SerializeField, Range(45f, 80f)] private float baseFovDeg = 58f;
        [SerializeField, Range(0f, 22f)] private float maxSpeedFovBoostDeg = 13.5f;
        [SerializeField] private float maxFovSpeedKph = 330f;

        [Header("G-Force Head Dynamics")]
        [SerializeField, Range(0f, 0.12f)] private float longitudinalLagMetersPerG = 0.022f;
        [SerializeField, Range(0f, 0.08f)] private float lateralSwayMetersPerG = 0.018f;
        [SerializeField, Range(0f, 4.5f)] private float lateralRollDegPerG = 1.45f;
        [SerializeField, Range(0f, 12f)] private float lookToApexMaxYawDeg = 5.5f;
        [SerializeField, Range(2f, 20f)] private float springStiffness = 11f;

        [Header("High-Speed & Kerb Vibration")]
        [SerializeField, Range(0f, 0.02f)] private float highSpeedAeroShakeAmp = 0.0045f;

        private Vector3 smoothedLocalOffset;
        private float smoothedRollDeg;
        private float smoothedApexYawDeg;
        private float smoothedFovDeg;

        public Vector3 CurrentLocalOffset => smoothedLocalOffset;
        public Quaternion CurrentLocalRotationOffset => Quaternion.Euler(0f, smoothedApexYawDeg, smoothedRollDeg);
        public float CurrentFovDeg => smoothedFovDeg;

        private void Awake()
        {
            smoothedFovDeg = baseFovDeg;
        }

        public void EvaluateStep(float speedKph, float longG, float latG, float steerInput, float kerbRumble01, float dt)
        {
            if (dt <= 1e-5f) return;

            float speed01 = Mathf.Clamp01(speedKph / Mathf.Max(50f, maxFovSpeedKph));
            float targetFov = baseFovDeg + maxSpeedFovBoostDeg * (speed01 * speed01);
            smoothedFovDeg = Mathf.Lerp(smoothedFovDeg, targetFov, 1f - Mathf.Exp(-6.5f * dt));

            // Head lags backward on acceleration (+longG), pitches forward under heavy braking (-longG)
            float targetZ = Mathf.Clamp(-longG * longitudinalLagMetersPerG, -0.09f, 0.07f);
            float targetX = Mathf.Clamp(-latG * lateralSwayMetersPerG, -0.08f, 0.08f);
            float shakeFreq = 28f + speed01 * 24f;
            float shakeAmp = (speed01 * speed01 * highSpeedAeroShakeAmp) + (kerbRumble01 * 0.011f);
            float vibY = Mathf.Sin(Time.time * shakeFreq) * shakeAmp;
            float vibX = Mathf.Cos(Time.time * shakeFreq * 0.73f) * shakeAmp * 0.65f;

            Vector3 targetOffset = new Vector3(targetX + vibX, vibY, targetZ);
            float lerpK = 1f - Mathf.Exp(-springStiffness * dt);
            smoothedLocalOffset = Vector3.Lerp(smoothedLocalOffset, targetOffset, lerpK);

            float targetRoll = Mathf.Clamp(-latG * lateralRollDegPerG, -4.5f, 4.5f);
            smoothedRollDeg = Mathf.Lerp(smoothedRollDeg, targetRoll, lerpK);

            float targetApexYaw = Mathf.Clamp(steerInput * lookToApexMaxYawDeg * Mathf.Clamp01(speedKph / 60f), -lookToApexMaxYawDeg, lookToApexMaxYawDeg);
            smoothedApexYawDeg = Mathf.Lerp(smoothedApexYawDeg, targetApexYaw, 1f - Mathf.Exp(-7.5f * dt));
        }
    }

    /// <summary>
    /// Dual-Output Mobile Audio Mastering Bus (Phone Speaker vs. Headphones) + Load-Split
    /// Accel/Decel/Coast Harmonic Crossfade Solver.
    /// Protects tiny mobile speakers from sub-bass distortion while unlocking full wide-band
    /// cockpit/exterior dynamic range on headphones.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class AetherAudioMasteringBus : MonoBehaviour
    {
        public static AetherAudioMasteringBus Instance { get; private set; }

        [Header("Output Mastering Profile")]
        [SerializeField] private AetherAudioOutputDevice outputDevice = AetherAudioOutputDevice.AutoDetect;
        [SerializeField, Range(0f, 1.5f)] private float masterGain = 1.0f;

        [Header("Live Computed Bus Gains")]
        [SerializeField] private float engineGain = 1.0f;
        [SerializeField] private float tireScrubGain = 0.85f;
        [SerializeField] private float windAeroGain = 0.65f;
        [SerializeField] private float ambientCrowdGain = 0.45f;
        [SerializeField] private float cockpitLowPassCutoffHz = 22000f;

        public float EngineGain => engineGain * masterGain;
        public float TireScrubGain => tireScrubGain * masterGain;
        public float WindAeroGain => windAeroGain * masterGain;
        public float AmbientCrowdGain => ambientCrowdGain * masterGain;
        public float CockpitLowPassCutoffHz => cockpitLowPassCutoffHz;
        public AetherAudioOutputDevice ActiveOutputDevice => outputDevice;

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }
            Instance = this;
            ApplyOutputMastering(outputDevice);
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        public void ApplyOutputMastering(AetherAudioOutputDevice device)
        {
            outputDevice = device;
            bool isHeadphones = device == AetherAudioOutputDevice.Headphones ||
                                (device == AetherAudioOutputDevice.AutoDetect && !Application.isMobilePlatform);

            if (isHeadphones)
            {
                // Full dynamic range wide stereo mix for headphones / desktop monitors
                engineGain = 0.94f;
                tireScrubGain = 0.88f;
                windAeroGain = 0.72f;
                ambientCrowdGain = 0.55f;
                cockpitLowPassCutoffHz = 22000f;
            }
            else
            {
                // Tighter mobile phone speaker mix: accentuates tire slip cues & mid-range engine bark
                engineGain = 1.05f;
                tireScrubGain = 1.08f;
                windAeroGain = 0.48f;
                ambientCrowdGain = 0.35f;
                cockpitLowPassCutoffHz = 14500f;
            }
        }

        /// <summary>
        /// Computes equal-power crossfade weights for Accel (on-throttle load), Decel (off-throttle overrun),
        /// and Idle harmonic layers so engine transitions never dip in loudness.
        /// </summary>
        public static void ComputeLoadSplitWeights(
            float rpmNorm01,
            float throttle01,
            out float idleWeight,
            out float accelWeight,
            out float decelWeight)
        {
            float rpm = Mathf.Clamp01(rpmNorm01);
            float thr = Mathf.Clamp01(throttle01);

            idleWeight = Mathf.Clamp01(1f - rpm * 3.4f);
            float active = 1f - idleWeight;

            // Equal-power sinusoidal crossfade between Accel load and Decel overrun
            float angle = thr * (Mathf.PI * 0.5f);
            accelWeight = active * Mathf.Sin(angle);
            decelWeight = active * Mathf.Cos(angle);
        }
    }
}
