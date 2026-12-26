using UnityEngine;

namespace Aether.Driving
{
    /// <summary>
    /// Zero-GC Mobile Linear Haptics Controller tailored for Android API 26+ VibrationEffect
    /// (crisp amplitude-controlled pulses on Xiaomi 13 Pro X-axis linear motor & mid-tier phones).
    /// Triggers distinct tactile cues for:
    /// - 15 ms seamless gear shifts (crisp micro-click)
    /// - Riding painted kerbs (speed-scaled rhythmic rumble)
    /// - Front brake lockup / heavy wheelspin (modulation warning pulse)
    /// - Barrier / wall collisions (impulse-scaled impact thud)
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class W17MobileHapticsController : MonoBehaviour
    {
        public const string PrefsKeyHapticsEnabled = "W17_HapticsEnabled_v1";

        [Header("Core Reference (Auto-wired)")]
        [SerializeField] private AetherVehiclePhysics vehiclePhysics;

        [Header("Haptics Settings")]
        [SerializeField] private bool hapticsEnabled = true;
        [SerializeField, Range(0.2f, 1.5f)] private float intensityScale = 1.0f;
        [SerializeField] private bool enableShiftClick = true;
        [SerializeField] private bool enableKerbRumble = true;
        [SerializeField] private bool enableLockupBuzz = true;
        [SerializeField] private bool enableImpactThud = true;

        private int previousGear = 1;
        private float kerbCooldownS;
        private float lockupCooldownS;
        private float impactCooldownS;
#if UNITY_IOS && !UNITY_EDITOR
        private float iosVibrateCooldownUntil;
#endif

#if UNITY_ANDROID && !UNITY_EDITOR
        private AndroidJavaObject androidVibrator;
        private AndroidJavaClass vibrationEffectClass;
        private int androidSdkInt;
        private bool hasAmplitudeControl;
#endif

        public bool HapticsEnabled
        {
            get => hapticsEnabled;
            set
            {
                hapticsEnabled = value;
                PlayerPrefs.SetInt(PrefsKeyHapticsEnabled, value ? 1 : 0);
                PlayerPrefs.Save();
            }
        }

        private void Awake()
        {
            if (vehiclePhysics == null)
                vehiclePhysics = GetComponent<AetherVehiclePhysics>(); if (vehiclePhysics == null) vehiclePhysics = FindAnyObjectByType<AetherVehiclePhysics>();

            hapticsEnabled = PlayerPrefs.GetInt(PrefsKeyHapticsEnabled, 1) != 0;
            InitAndroidVibrator();
        }

        private void Start()
        {
            if (vehiclePhysics != null)
                previousGear = vehiclePhysics.Gear;
        }

        private void OnDestroy()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            androidVibrator?.Dispose();
            vibrationEffectClass?.Dispose();
            androidVibrator = null;
            vibrationEffectClass = null;
#endif
        }

        private void Update()
        {
            if (!hapticsEnabled || vehiclePhysics == null || Time.timeScale <= 0.01f)
                return;

            float dt = Time.unscaledDeltaTime;
            if (kerbCooldownS > 0f) kerbCooldownS -= dt;
            if (lockupCooldownS > 0f) lockupCooldownS -= dt;
            if (impactCooldownS > 0f) impactCooldownS -= dt;

            float speedKph = vehiclePhysics.SpeedKph;

            // 1. Crisp 15ms F1 gear-shift micro-click
            int curGear = vehiclePhysics.Gear;
            if (enableShiftClick && curGear != previousGear)
            {
                previousGear = curGear;
                if (speedKph > 15f && curGear >= 1)
                {
                    TriggerOneShot(14, 95);
                }
            }

            if (speedKph < 18f) return;

            // 2. Kerb rumble + Front brake lockup detection across all 4 wheels
            bool anyKerb = false;
            float maxFrontLockSlip = 0f;
            for (int i = 0; i < 4; i++)
            {
                WheelTelemetry wt = vehiclePhysics.GetWheelTelemetry(i);
                if (!wt.Grounded) continue;

                if (vehiclePhysics.GetWheelSurfaceType(i) == TrackSurfaceType.Kerb)
                    anyKerb = true;

                if (i < 2 && vehiclePhysics.Brake > 0.25f)
                {
                    float absSlip = Mathf.Abs(wt.SlipRatio);
                    if (absSlip > maxFrontLockSlip) maxFrontLockSlip = absSlip;
                }
            }

            if (enableKerbRumble && anyKerb && kerbCooldownS <= 0f)
            {
                float spd01 = Mathf.Clamp01((speedKph - 20f) / 180f);
                int amp = Mathf.RoundToInt(Mathf.Lerp(65f, 145f, spd01));
                TriggerOneShot(18, amp);
                kerbCooldownS = Mathf.Lerp(0.11f, 0.055f, spd01);
            }

            if (enableLockupBuzz && maxFrontLockSlip > 0.24f && lockupCooldownS <= 0f)
            {
                float slip01 = Mathf.Clamp01((maxFrontLockSlip - 0.24f) / 0.45f);
                int amp = Mathf.RoundToInt(Mathf.Lerp(115f, 195f, slip01));
                TriggerOneShot(22, amp);
                lockupCooldownS = 0.085f;
            }
        }

        private void OnCollisionEnter(Collision collision)
        {
            if (!hapticsEnabled || !enableImpactThud || impactCooldownS > 0f || Time.timeScale <= 0.01f)
                return;

            float relSpeed = collision.relativeVelocity.magnitude;
            if (relSpeed < 2.2f) return;

            float imp01 = Mathf.Clamp01((relSpeed - 2.2f) / 22f);
            long durMs = (long)Mathf.Lerp(32f, 82f, imp01);
            int amp = Mathf.RoundToInt(Mathf.Lerp(140f, 255f, imp01));
            TriggerOneShot(durMs, amp);
            impactCooldownS = 0.22f;
        }

        public void TriggerOneShot(long durationMs, int amplitude)
        {
            if (!hapticsEnabled) return;
            int scaledAmp = Mathf.Clamp(Mathf.RoundToInt(amplitude * intensityScale), 1, 255);

#if UNITY_ANDROID && !UNITY_EDITOR
            if (androidVibrator == null) return;
            try
            {
                if (androidSdkInt >= 26 && vibrationEffectClass != null)
                {
                    int finalAmp = hasAmplitudeControl ? scaledAmp : -1; // -1 = DEFAULT_AMPLITUDE
                    using (AndroidJavaObject effect = vibrationEffectClass.CallStatic<AndroidJavaObject>("createOneShot", durationMs, finalAmp))
                    {
                        androidVibrator.Call("vibrate", effect);
                    }
                }
                else
                {
                    androidVibrator.Call("vibrate", durationMs);
                }
            }
            catch
            {
                // Ignore if device lacks vibrator permission or hardware motor
            }
#elif UNITY_IOS && !UNITY_EDITOR
            // Unity's standard iOS API exposes Handheld.Vibrate() (~400ms Taptic/vibe pulse),
            // so reserve it for strong lockups or barrier collisions to avoid continuous buzzing.
            if (durationMs >= 26 && scaledAmp >= 165 && Time.unscaledTime >= iosVibrateCooldownUntil)
            {
                Handheld.Vibrate();
                iosVibrateCooldownUntil = Time.unscaledTime + 0.45f;
            }
#endif
        }

        private void InitAndroidVibrator()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            try
            {
                using (AndroidJavaClass version = new AndroidJavaClass("android.os.Build$VERSION"))
                {
                    androidSdkInt = version.GetStatic<int>("SDK_INT");
                }
                using (AndroidJavaClass unityPlayer = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
                using (AndroidJavaObject activity = unityPlayer.GetStatic<AndroidJavaObject>("currentActivity"))
                {
                    androidVibrator = activity.Call<AndroidJavaObject>("getSystemService", "vibrator");
                }
                if (androidSdkInt >= 26 && androidVibrator != null)
                {
                    vibrationEffectClass = new AndroidJavaClass("android.os.VibrationEffect");
                    hasAmplitudeControl = androidVibrator.Call<bool>("hasAmplitudeControl");
                }
            }
            catch
            {
                androidVibrator = null;
            }
#endif
        }
    }
}
