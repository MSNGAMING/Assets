using UnityEngine;
using Aether.Driving;

namespace Aether.Sim
{
    /// <summary>
    /// Phase 3 Dynamic F1 Sim Camera Rig (Assetto Corsa / F1 24-25 Cockpit & T-Cam feel).
    /// Preserves your existing camera placement and adds subtle speed FOV expansion,
    /// damped G-force head inertia, look-to-apex, and tactile kerb/grass/plank micro-shake.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(Camera))]
    public sealed class W17SimCameraRig : MonoBehaviour
    {
        [Header("References")]
        [SerializeField] private AetherVehiclePhysics vehiclePhysics;

        [Header("Dynamic Speed FOV")]
        [SerializeField] private bool enableSpeedFov = true;
        [SerializeField, Range(0f, 15f)] private float maxSpeedFovAddDeg = 6.5f;
        [SerializeField] private float maxFovSpeedKph = 330f;

        [Header("G-Force Head Inertia & Look-To-Apex")]
        [SerializeField] private bool enableGForceInertia = true;
        [SerializeField, Range(0f, 0.08f)] private float lateralGOffsetM = 0.014f;
        [SerializeField, Range(0f, 0.08f)] private float brakingDiveOffsetM = 0.016f;
        [SerializeField, Range(0f, 8f)] private float lookToApexMaxDeg = 2.8f;
        [SerializeField, Range(0f, 0.85f)] private float horizonLockFactor = 0.38f;
        [SerializeField, Range(0f, 0.04f)] private float shiftKickOffsetM = 0.012f;

        [Header("Tactile Kerb / Grass / Speed Shake")]
        [SerializeField] private bool enableSurfaceShake = true;
        [SerializeField, Range(0f, 0.02f)] private float kerbShakeAmplitudeM = 0.0055f;
        [SerializeField, Range(0f, 0.02f)] private float highSpeedShakeAmplitudeM = 0.0018f;

        private Camera cam;
        private float baseFov;
        private Vector3 baseLocalPos;
        private Quaternion baseLocalRot;
        private Vector3 smoothedOffset;
        private float smoothedLookYaw;
        private float smoothedHorizonPitch;
        private float smoothedHorizonRoll;
        private float shiftImpulseZ;
        private int lastObservedGear = 1;
        private bool isChildOfVehicle;

        public void AssignVehicle(AetherVehiclePhysics physics)
        {
            vehiclePhysics = physics;
            isChildOfVehicle = vehiclePhysics != null && transform.IsChildOf(vehiclePhysics.transform);
        }

        public void ApplyCameraMount(Vector3 localPosition, Quaternion localRotation, float fovDeg)
        {
            baseLocalPos = localPosition;
            baseLocalRot = localRotation;
            transform.localPosition = localPosition;
            transform.localRotation = localRotation;

            smoothedOffset = Vector3.zero;
            smoothedLookYaw = 0f;
            smoothedHorizonPitch = 0f;
            smoothedHorizonRoll = 0f;
            shiftImpulseZ = 0f;

            if (cam == null) cam = GetComponent<Camera>();
            if (fovDeg > 5f)
            {
                baseFov = Mathf.Clamp(fovDeg, 20f, 120f);
                if (cam != null) cam.fieldOfView = baseFov;
            }
        }

        private void Awake()
        {
            cam = GetComponent<Camera>();
            baseFov = cam.fieldOfView;
            if (vehiclePhysics == null) vehiclePhysics = GetComponentInParent<AetherVehiclePhysics>();
            if (vehiclePhysics == null) vehiclePhysics = FindAnyObjectByType<AetherVehiclePhysics>();

            isChildOfVehicle = vehiclePhysics != null && transform.IsChildOf(vehiclePhysics.transform);
            baseLocalPos = transform.localPosition;
            baseLocalRot = transform.localRotation;
        }

        private void LateUpdate()
        {
            if (vehiclePhysics == null || cam == null || Time.timeScale <= 0.01f) return;

            float dt = Mathf.Clamp(Time.deltaTime, 0.0001f, 0.05f);
            VehicleTelemetrySnapshot snap = vehiclePhysics.Telemetry;
            float speedNorm = Mathf.Clamp01(snap.SpeedKph / Mathf.Max(50f, maxFovSpeedKph));

            if (enableSpeedFov)
            {
                float targetFov = baseFov + maxSpeedFovAddDeg * (speedNorm * speedNorm);
                cam.fieldOfView = Mathf.Lerp(cam.fieldOfView, targetFov, 1f - Mathf.Exp(-6f * dt));
            }

            // Only apply local position/rotation offsets when camera is mounted on the car (Cockpit / T-Cam)
            if (!isChildOfVehicle) return;

            Vector3 targetOffset = Vector3.zero;
            if (enableGForceInertia)
            {
                if (snap.Gear != lastObservedGear)
                {
                    if (snap.Gear > lastObservedGear && snap.Gear >= 1 && snap.SpeedKph > 25f)
                        shiftImpulseZ = -shiftKickOffsetM; // Head snaps back subtly on seamless upshift kick
                    else if (snap.Gear < lastObservedGear && snap.Gear >= 1)
                        shiftImpulseZ = shiftKickOffsetM * 0.6f; // Subtle forward nod on downshift compression
                    lastObservedGear = snap.Gear;
                }
                shiftImpulseZ = Mathf.Lerp(shiftImpulseZ, 0f, 1f - Mathf.Exp(-14f * dt));

                float latShift = Mathf.Clamp(-snap.LateralG * lateralGOffsetM, -0.055f, 0.055f);
                float longShift = Mathf.Clamp(-snap.LongitudinalG * brakingDiveOffsetM, -0.05f, 0.05f) + shiftImpulseZ;
                float vertShift = Mathf.Clamp(-(snap.VerticalG - 1f) * 0.008f, -0.018f, 0.018f);
                targetOffset = new Vector3(latShift, vertShift, longShift);
            }

            smoothedOffset = Vector3.Lerp(smoothedOffset, targetOffset, 1f - Mathf.Exp(-10f * dt));

            Vector3 shake = Vector3.zero;
            if (enableSurfaceShake && snap.SpeedKph > 15f)
            {
                bool onRoughSurface = false;
                for (int i = 0; i < 4; i++)
                {
                    if (vehiclePhysics.TryGetWheelContactState(i, out bool g, out _, out _, out TrackSurfaceType st) &&
                        g && (st == TrackSurfaceType.Kerb || st == TrackSurfaceType.FrictionAsphaltGrass))
                    {
                        onRoughSurface = true;
                        break;
                    }
                }

                bool plankBottoming = snap.SpeedKph > 180f && Mathf.Min(snap.FrontRideHeightMm, snap.RearRideHeightMm) < 12f;
                float hydroShake = vehiclePhysics.MaxWheelAquaplaneFraction * 0.0032f;
                float amp = highSpeedShakeAmplitudeM * speedNorm * speedNorm + hydroShake;
                if (onRoughSurface || plankBottoming) amp += kerbShakeAmplitudeM * Mathf.Clamp01(snap.SpeedKph / 120f);

                float t = Time.time * 52f;
                shake = new Vector3(
                    (Mathf.PerlinNoise(t, 1.3f) - 0.5f) * 2f * amp,
                    (Mathf.PerlinNoise(2.7f, t) - 0.5f) * 2f * amp,
                    0f);
            }

            float targetYaw = enableGForceInertia ? snap.Steering * lookToApexMaxDeg * Mathf.Clamp01(snap.SpeedKph / 45f) : 0f;
            smoothedLookYaw = Mathf.Lerp(smoothedLookYaw, targetYaw, 1f - Mathf.Exp(-8f * dt));

            float targetHorizonPitch = -snap.PitchDegrees * horizonLockFactor;
            float targetHorizonRoll = -snap.RollDegrees * horizonLockFactor;
            smoothedHorizonPitch = Mathf.Lerp(smoothedHorizonPitch, targetHorizonPitch, 1f - Mathf.Exp(-7f * dt));
            smoothedHorizonRoll = Mathf.Lerp(smoothedHorizonRoll, targetHorizonRoll, 1f - Mathf.Exp(-7f * dt));

            transform.localPosition = baseLocalPos + smoothedOffset + shake;
            transform.localRotation = Quaternion.Euler(smoothedHorizonPitch, smoothedLookYaw, smoothedHorizonRoll) * baseLocalRot;
        }
    }
}
