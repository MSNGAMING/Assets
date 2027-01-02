using System;
using UnityEngine;
using Aether.Kernel;
using Aether.Pipeline;
using Unity.Profiling;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace Aether.Driving
{
    public enum ActiveAeroMode
    {
        ZModeHighDownforce = 0, // 2026 Corner Mode
        XModeLowDrag = 1        // 2026 Straight Mode
    }

    public enum VehiclePhysicsProfile
    {
        Formula2026_W17 = 0,
        Gt3_MidEngine = 1,      // Ferrari 296 GT3 / Huracan GT3 / 720S GT3
        Gt3_FrontMid = 2,       // Mercedes-AMG GT3 Evo / BMW M4 GT3
        Gt3_RearEngine = 3      // Porsche 911 GT3 R (992)
    }

    public enum TractionControlMode
    {
        Off = 0,
        Medium = 1,
        Full = 2
    }

    public enum ErsDeployMode
    {
        Harvest = 0,   // Heavy recharge, conservative deploy
        Balanced = 1,  // Race stint equilibrium
        Attack = 2,    // High deploy, standard harvesting
        Quali = 3,     // Maximum 350kW hotlap deployment
        Overtake = 4   // FIA 2026 Manual Override (full 350kW sustained to 337 kph)
    }

    public readonly struct WheelTelemetry
    {
        public readonly bool Grounded;
        public readonly float NormalLoadN;
        public readonly float CompressionM;
        public readonly float SpringForceN;
        public readonly float HeaveForceN;
        public readonly float DamperForceN;
        public readonly float ArbForceN;
        public readonly float SlipRatio;
        public readonly float SlipAngleDeg;
        public readonly float LongitudinalForceN;
        public readonly float LateralForceN;
        public readonly float SelfAligningTorqueNm;
        public readonly float FrictionCoeff;
        public readonly float CombinedUtilization;
        public readonly float DynamicCamberDeg;
        public readonly float AngularSpeedRadS;
        public readonly float InnerTempC;
        public readonly float CenterTempC;
        public readonly float OuterTempC;
        public readonly float CarcassTempC;
        public readonly float PressureBar;
        public readonly float WearFraction;
        public readonly float GrainingFraction;
        public readonly float BlisteringFraction;
        public readonly float ThermalGripMultiplier;
        public readonly float BrakeDiscTempC;
        public readonly float FlatSpotFraction;
        public float TempC => (InnerTempC + CenterTempC + OuterTempC) * (1f / 3f);

        public WheelTelemetry(
            bool grounded,
            float normalLoadN,
            float compressionM,
            float springForceN,
            float heaveForceN,
            float damperForceN,
            float arbForceN,
            float slipRatio,
            float slipAngleDeg,
            float longitudinalForceN,
            float lateralForceN,
            float selfAligningTorqueNm,
            float frictionCoeff,
            float combinedUtilization,
            float dynamicCamberDeg,
            float angularSpeedRadS,
            float innerTempC,
            float centerTempC,
            float outerTempC,
            float carcassTempC,
            float pressureBar,
            float wearFraction,
            float grainingFraction,
            float blisteringFraction,
            float thermalGripMultiplier,
            float brakeDiscTempC = 250f,
            float flatSpotFraction = 0f)
        {
            Grounded = grounded;
            NormalLoadN = normalLoadN;
            CompressionM = compressionM;
            SpringForceN = springForceN;
            HeaveForceN = heaveForceN;
            DamperForceN = damperForceN;
            ArbForceN = arbForceN;
            SlipRatio = slipRatio;
            SlipAngleDeg = slipAngleDeg;
            LongitudinalForceN = longitudinalForceN;
            LateralForceN = lateralForceN;
            SelfAligningTorqueNm = selfAligningTorqueNm;
            FrictionCoeff = frictionCoeff;
            CombinedUtilization = combinedUtilization;
            DynamicCamberDeg = dynamicCamberDeg;
            AngularSpeedRadS = angularSpeedRadS;
            InnerTempC = innerTempC;
            CenterTempC = centerTempC;
            OuterTempC = outerTempC;
            CarcassTempC = carcassTempC;
            PressureBar = pressureBar;
            WearFraction = wearFraction;
            GrainingFraction = grainingFraction;
            BlisteringFraction = blisteringFraction;
            ThermalGripMultiplier = thermalGripMultiplier;
            BrakeDiscTempC = brakeDiscTempC;
            FlatSpotFraction = flatSpotFraction;
        }
    }

    public readonly struct VehicleTelemetrySnapshot
    {
        public readonly float SpeedKph;
        public readonly float EngineRpm;
        public readonly int Gear;
        public readonly bool IsReversing;
        public readonly float Throttle;
        public readonly float Brake;
        public readonly float Steering;
        public readonly float LongitudinalG;
        public readonly float LateralG;
        public readonly float VerticalG;
        public readonly float YawRateDegPerS;

        public readonly ActiveAeroMode AeroMode;
        public readonly float ActiveAeroBlend;
        public readonly float TotalDownforceN;
        public readonly float FrontDownforceN;
        public readonly float RearDownforceN;
        public readonly float TotalDragN;
        public readonly float AeroBalanceFrontPercent;
        public readonly float FrontRideHeightMm;
        public readonly float RearRideHeightMm;
        public readonly float PitchDegrees;
        public readonly float RollDegrees;
        public readonly bool IsAeroStalled;

        public readonly float IcePowerKw;
        public readonly float MgukPowerKw;
        public readonly float BatterySoC;
        public readonly bool ManualOverrideActive;
        public readonly float ActiveBrakeBiasFrontPercent;
        public readonly float RearHydraulicBrakeFraction;
        public readonly float DiffLockTorqueNm;
        public readonly TractionControlMode TractionControl;
        public readonly float TractionControlIntervention;
        public readonly ErsDeployMode ErsMode;
        public readonly float SteeringRackTorqueNm;
        public readonly bool PitLimiterActive;
        public readonly float TurboBoostFraction;
        public readonly float SteeringWheelAngleDeg;
        public readonly float Clutch;
        public readonly float NormalizedFfb;
        public readonly float FuelKg;
        public readonly float MaxFuelKg;
        public readonly float EstimatedLapsRemaining;
        public readonly float EngineLimiterRpm;
        public readonly PirelliCompound2026 ActiveCompound;
        public readonly bool IsClipping;
        public readonly bool IsSuperClipping;

        public VehicleTelemetrySnapshot(
            float speedKph,
            float engineRpm,
            int gear,
            bool isReversing,
            float throttle,
            float brake,
            float steering,
            float longitudinalG,
            float lateralG,
            float verticalG,
            float yawRateDegPerS,
            ActiveAeroMode aeroMode,
            float activeAeroBlend,
            float totalDownforceN,
            float frontDownforceN,
            float rearDownforceN,
            float totalDragN,
            float aeroBalanceFrontPercent,
            float frontRideHeightMm,
            float rearRideHeightMm,
            float pitchDegrees,
            float rollDegrees,
            bool isAeroStalled,
            float icePowerKw,
            float mgukPowerKw,
            float batterySoC,
            bool manualOverrideActive,
            float activeBrakeBiasFrontPercent,
            float rearHydraulicBrakeFraction,
            float diffLockTorqueNm,
            TractionControlMode tractionControl,
            float tractionControlIntervention,
            ErsDeployMode ersMode = ErsDeployMode.Balanced,
            float steeringRackTorqueNm = 0f,
            bool pitLimiterActive = false,
            float turboBoostFraction = 0f,
            float steeringWheelAngleDeg = 0f,
            float clutch = 0f,
            float normalizedFfb = 0f,
            float fuelKg = 35f,
            float maxFuelKg = 110f,
            float estimatedLapsRemaining = 20f,
            float engineLimiterRpm = 13200f,
            PirelliCompound2026 activeCompound = PirelliCompound2026.C3Medium,
            bool isClipping = false,
            bool isSuperClipping = false)
        {
            SpeedKph = speedKph;
            EngineRpm = engineRpm;
            Gear = gear;
            IsReversing = isReversing;
            Throttle = throttle;
            Brake = brake;
            Steering = steering;
            LongitudinalG = longitudinalG;
            LateralG = lateralG;
            VerticalG = verticalG;
            YawRateDegPerS = yawRateDegPerS;
            AeroMode = aeroMode;
            ActiveAeroBlend = activeAeroBlend;
            TotalDownforceN = totalDownforceN;
            FrontDownforceN = frontDownforceN;
            RearDownforceN = rearDownforceN;
            TotalDragN = totalDragN;
            AeroBalanceFrontPercent = aeroBalanceFrontPercent;
            FrontRideHeightMm = frontRideHeightMm;
            RearRideHeightMm = rearRideHeightMm;
            PitchDegrees = pitchDegrees;
            RollDegrees = rollDegrees;
            IsAeroStalled = isAeroStalled;
            IcePowerKw = icePowerKw;
            MgukPowerKw = mgukPowerKw;
            BatterySoC = batterySoC;
            ManualOverrideActive = manualOverrideActive;
            ActiveBrakeBiasFrontPercent = activeBrakeBiasFrontPercent;
            RearHydraulicBrakeFraction = rearHydraulicBrakeFraction;
            DiffLockTorqueNm = diffLockTorqueNm;
            TractionControl = tractionControl;
            TractionControlIntervention = tractionControlIntervention;
            ErsMode = ersMode;
            SteeringRackTorqueNm = steeringRackTorqueNm;
            PitLimiterActive = pitLimiterActive;
            TurboBoostFraction = turboBoostFraction;
            SteeringWheelAngleDeg = steeringWheelAngleDeg;
            Clutch = clutch;
            NormalizedFfb = normalizedFfb;
            FuelKg = fuelKg;
            MaxFuelKg = maxFuelKg;
            EstimatedLapsRemaining = estimatedLapsRemaining;
            EngineLimiterRpm = engineLimiterRpm;
            ActiveCompound = activeCompound;
            IsClipping = isClipping;
            IsSuperClipping = isSuperClipping;
        }
    }

    [DisallowMultipleComponent]
    [RequireComponent(typeof(Rigidbody))]
    public sealed class AetherVehiclePhysics : MonoBehaviour
    {
        private static readonly string[][] WheelNameCandidates =
        {
            new[] { "wheel_fl", "WHEEL_LF", "FL_Wheel", "LF_Wheel", "wheel_lf", "Wheel_FL", "FrontLeftWheel", "tyre_fl", "tire_fl", "WHEEL_FL" },
            new[] { "wheel_fr", "WHEEL_RF", "FR_Wheel", "RF_Wheel", "wheel_rf", "Wheel_FR", "FrontRightWheel", "tyre_fr", "tire_fr", "WHEEL_FR" },
            new[] { "wheel_rl", "WHEEL_LR", "RL_Wheel", "LR_Wheel", "wheel_lr", "Wheel_RL", "RearLeftWheel", "tyre_rl", "tire_rl", "WHEEL_RL" },
            new[] { "wheel_rr", "WHEEL_RR", "RR_Wheel", "wheel_rr", "Wheel_RR", "RearRightWheel", "tyre_rr", "tire_rr", "WHEEL_RR" }
        };

        private static readonly string[] SteeringWheelCandidates = { "STEER_HR", "steering_wheel", "STEER_LR" };
        private static readonly string[][] KnuckleNameCandidates =
        {
            new[] { "SUSP_LF", "HUB_LF", "susp_fl", "hub_fl" },
            new[] { "SUSP_RF", "HUB_RF", "susp_fr", "hub_fr" },
            new[] { "SUSP_LR", "HUB_LR", "susp_rl", "hub_rl" },
            new[] { "SUSP_RR", "HUB_RR", "susp_rr", "hub_rr" }
        };

        [Header("Core References")]
        [SerializeField] private MobileDriveInput driveInput;
        [SerializeField] private Transform steeringWheelVisual;
        [SerializeField] private W17VehicleProfile vehicleProfile;
        [SerializeField] private LayerMask groundMask = ~0;

        [Header("Vehicle Class & Physics Profile (Formula 2026 / FIA GT3)")]
        [SerializeField] private VehiclePhysicsProfile physicsProfile = VehiclePhysicsProfile.Formula2026_W17;

        [Header("Aether Engine v3 Headless Kernel (Sole Authoritative Physics)")]
        [SerializeField, Range(2, 8)] private int physicsSubSteps = 4;
        [SerializeField] private bool enableLaserScanMicroBumps = true;
        [SerializeField, Range(0f, 1f)] private float damageMultiplier = 1f;
        [SerializeField] private bool autoActiveAeroOnStraights = true;
        [SerializeField] private bool autoShiftGears = true;
        [SerializeField] private bool startWithTyreBlankets = true;

        [Header("Visual Steering & Wheel Calibration")]
        [SerializeField] private Vector3 steeringWheelRotationAxis = new Vector3(0f, -0.26f, 0.965f);
        [SerializeField] private float steeringWheelRotationSign = -1f;
        [SerializeField] private float steeringWheelLockAngleDegrees = 180f;
        [SerializeField] private bool invertWheelSpinVisual = false;

        [Header("Driver Assists & Weather State")]
        [SerializeField] private HandlingPresetTier activeHandlingTier = HandlingPresetTier.F1GameBalanced;
        [SerializeField] private TractionControlMode tractionControlMode = TractionControlMode.Medium;
        [SerializeField] private ErsDeployMode ersDeployMode = ErsDeployMode.Balanced;
        [SerializeField] private bool absEnabled = true;
        [SerializeField] private bool pitLimiterActive = false;
        [SerializeField] private PirelliCompound2026 activeCompound = PirelliCompound2026.C3Medium;
        [SerializeField] private TrackWeatherPreset weatherPreset = TrackWeatherPreset.Dry;
        [SerializeField, Range(0f, 1f)] private float trackWetness = 0f;
        [SerializeField, Range(0f, 1f)] private float rainIntensity = 0f;
        [SerializeField] private float ambientTemperatureC = 24f;
        [SerializeField] private float trackTemperatureC = 34f;
        [SerializeField] private float asphaltGrip = 1.0f;
        private float baseAmbientTemperatureC = 24f;
        private float todAmbientOffsetC;
        private float todBaseSolarLoad01 = 0.78f;

        [Header("Drivability, Off-Track & Trail-Braking Tuning")]
        [SerializeField, Range(0.35f, 0.85f)] private float grassGripMultiplier = 0.62f;
        [SerializeField, Range(1.2f, 10.0f)] private float grassRollingDrag = 3.8f;
        [SerializeField, Range(0.28f, 0.70f)] private float gravelGripMultiplier = 0.46f;
        [SerializeField, Range(2.0f, 14.0f)] private float gravelRollingDrag = 6.8f;
        [SerializeField, Range(0.45f, 0.90f)] private float astroturfGripMultiplier = 0.72f;
        [SerializeField, Range(1.0f, 6.0f)] private float astroturfRollingDrag = 2.4f;
        [SerializeField, Range(0.4f, 2.0f)] private float offTrackSpeedDragScale = 1.0f;
        [SerializeField, Range(0.20f, 1.0f)] private float tcOffTrackMinThrottleFloor = 0.35f;
        [SerializeField, Range(0f, 0.70f)] private float absTrailBrakeCorneringFactor = 0.38f;
        [SerializeField, Range(0f, 2.0f)] private float defaultAssistStrength = 1.0f;
        [SerializeField, Range(0f, 2.0f)] private float forgivingAssistStrength = 1.0f;
        [SerializeField, Range(0.75f, 1.60f)] private float trailBrakeSkidThreshold = 1.05f;
        [SerializeField, Range(9f, 22f)] private float trailBrakeSkidAngleDeg = 13.5f;
        [SerializeField, Range(3f, 20f)] private float skidAudioSmoothRate = 9.5f;
        private float smoothedSteerInput;

        private sealed class WheelVisualSlot
        {
            public Transform Visual;
            public Transform VisualPivot;
            public Transform KnucklePivot;
            public Vector3 KnuckleHubOffsetLocal;
            public Renderer[] StaticRimRenderers;
            public Renderer[] BlurredRimRenderers;
            public bool UsingBlurredRim;
            public Vector3 RollAxisLocal;
            public float RollSpinSign;
            public float VisualSpinRad;
            public float VisualSteerDeg;
            public Vector3 LastContactWorld;
            public Vector3 LastNormalWorld = Vector3.up;
            public TrackSurfaceType LastSurfaceType = TrackSurfaceType.MainAsphalt;
            public float LastWaterDepthMm;
        }

        private Rigidbody body;
        private AetherSimKernel kernel;
        private CarConfig2026 config;
        private readonly RaycastHit[] hitBuffer = new RaycastHit[24];
        private readonly System.Collections.Generic.Dictionary<Collider, (SurfaceKind surf, float grip, float rollDrag, TrackSurfaceType legacy)> surfaceClassificationCache =
            new System.Collections.Generic.Dictionary<Collider, (SurfaceKind, float, float, TrackSurfaceType)>(128);
        private PhysicsMaterial runtimeChassisPhysicsMat;
        private readonly WheelVisualSlot[] visualSlots = new WheelVisualSlot[4];
        private readonly WheelTelemetry[] wheelTelemetryBuffer = new WheelTelemetry[4];
        private VehicleTelemetrySnapshot latestTelemetry;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        private AetherTelemetryRecorder telemetryRecorder;
#endif
        private TireThermalParameters frontThermalParameters = TireThermalParameters.Front2026C3;
        private TireThermalParameters rearThermalParameters = TireThermalParameters.Rear2026C3;

        private Quaternion steeringWheelBaseLocalRot = Quaternion.identity;
        private Transform secondarySteeringWheelVisual;
        private Quaternion secondarySteeringWheelBaseLocalRot = Quaternion.identity;
        private float steeringWheelVisualAngle;
        private float smoothedSpeedKph;
        private float lapDeployedMj;
        private float batteryTempC = 36f;
        private int physicsConfigurationRevision;
        private string physicsConfigurationSnapshotJson = string.Empty;
        private bool kernelInitialized;
        private bool prevUpshift;
        private bool prevDownshift;
        private int effectiveGroundMask = ~0;
        private float lastBarrierImpactTime = -10f;
        private Vector3 lastSafeGroundedPos;
        private Quaternion lastSafeGroundedRot = Quaternion.identity;
        private bool hasSafeGroundedPose;

        public event Action<TractionControlMode> OnTractionControlChanged;
        public event Action<ErsDeployMode> OnErsModeChanged;

        // Public Telemetry Properties (100% backed by Headless v3 AetherSimKernel)
        public ref readonly AetherSimKernel V3Kernel => ref kernel;
        public float SpeedKph => smoothedSpeedKph;
        public float RawPlanarSpeedKph => body != null ? new Vector3(body.linearVelocity.x, 0f, body.linearVelocity.z).magnitude * 3.6f : 0f;
        public VehiclePhysicsProfile PhysicsProfile => physicsProfile;
        public int PhysicsSubSteps => physicsSubSteps;
        public HandlingPresetTier HandlingTier => activeHandlingTier;
        public float TrailBrakeSkidThreshold => trailBrakeSkidThreshold;
        public float TrailBrakeSkidAngleDeg => trailBrakeSkidAngleDeg;
        public float SkidAudioSmoothRate => skidAudioSmoothRate;
        public bool AbsEnabled => absEnabled;
        public bool LaserScanMicroBumpsEnabled => enableLaserScanMicroBumps;
        public bool AutoActiveAeroEnabled => autoActiveAeroOnStraights;
        public bool AutoShiftEnabled => autoShiftGears;
        public bool StartsWithTyreBlankets => startWithTyreBlankets;
        public float DamageMultiplier => damageMultiplier;
        public LayerMask GroundMask => groundMask;
        public W17VehicleProfile VehicleProfile => vehicleProfile;
        public int PhysicsConfigurationRevision => physicsConfigurationRevision;
        public string PhysicsConfigurationSnapshotJson => physicsConfigurationSnapshotJson;
        public float ErsBatteryTempC => batteryTempC;
        public float ErsLapHarvestedMj => kernel.State.LapHarvestedMj;
        public float ErsLapDeployedMj => lapDeployedMj;
        public float PlankWearMm => kernel.State.Damage.PlankWearMm;
        public CarDamageState Damage => kernel.State.Damage;
        public float ClutchSlipFraction => 1f - kernel.State.ClutchEngagement01;
        public float MaxWheelAquaplaneFraction
        {
            get
            {
                float max = 0f;
                for (int i = 0; i < 4; i++)
                    max = Mathf.Max(max, kernel.State.Wheels[i].Hydroplane01);
                return max;
            }
        }
        public float EngineRpm => kernel.State.EngineRpm;
        public int Gear => kernel.State.Gear;
        public bool IsReversing => kernel.State.Gear == -1;
        public string GearDisplay => kernel.State.Gear == -1 ? "R" : (kernel.State.Gear == 0 ? "N" : kernel.State.Gear.ToString());
        public float Throttle { get; private set; }
        public float Brake { get; private set; }
        public float Steering { get; private set; }
        public ActiveAeroMode AeroMode => kernel.State.ActiveAeroBlend01 > 0.5f ? ActiveAeroMode.XModeLowDrag : ActiveAeroMode.ZModeHighDownforce;
        public TractionControlMode TractionControl => tractionControlMode;
        public ErsDeployMode ErsMode => ersDeployMode;
        public bool PitLimiterActive => pitLimiterActive;
        public float BatterySoC => kernel.State.BatterySoc01;
        public float EngineLimiterRpm => config.RedlineRpm > 100f ? config.RedlineRpm : 13200f;
        public float SteeringWheelAngleDegrees => steeringWheelVisualAngle;
        public float SteeringWheelLockAngleDegrees => steeringWheelLockAngleDegrees;
        public float FuelKg => kernel.State.FuelKg;
        public float MaxFuelKg => config.MaxFuelKg > 1f ? config.MaxFuelKg : 110f;
        public PirelliCompound2026 ActiveCompound => activeCompound;
        public TrackWeatherPreset WeatherPreset => weatherPreset;
        public float TrackWetness => trackWetness;
        public float RainIntensity => rainIntensity;
        public float AmbientTemperatureC => ambientTemperatureC;
        public float TrackTemperatureC => (kernelInitialized && kernel.EnvState.LiveTrackTempC > -10f) ? kernel.EnvState.LiveTrackTempC : trackTemperatureC;
        public bool IsWetConditions => trackWetness > 0.08f || rainIntensity > 0.08f;
        public TireThermalParameters FrontThermalParameters => frontThermalParameters;
        public TireThermalParameters RearThermalParameters => rearThermalParameters;
        public VehicleTelemetrySnapshot Telemetry => latestTelemetry;

        public void NotifyNewLapStarted()
        {
            kernel.State.LapHarvestedMj = 0f;
            lapDeployedMj = 0f;
        }

        public TrackSurfaceType GetWheelSurfaceType(int wheelIndex) =>
            (wheelIndex >= 0 && wheelIndex < 4 && visualSlots[wheelIndex] != null)
                ? visualSlots[wheelIndex].LastSurfaceType
                : TrackSurfaceType.MainAsphalt;

        public float GetWheelWaterDepthMm(int wheelIndex) =>
            (wheelIndex >= 0 && wheelIndex < 4 && visualSlots[wheelIndex] != null)
                ? visualSlots[wheelIndex].LastWaterDepthMm
                : 0f;

        public float GetWheelAquaplaneFraction(int wheelIndex) =>
            (wheelIndex >= 0 && wheelIndex < 4) ? kernel.State.Wheels[wheelIndex].Hydroplane01 : 0f;

        public WheelTelemetry GetWheelTelemetry(int wheelIndex) =>
            (wheelIndex >= 0 && wheelIndex < 4) ? wheelTelemetryBuffer[wheelIndex] : default;

        public bool TryGetWheelVisualHubState(int wheelIndex, out Vector3 hubWorldPos, out float steerDeg)
        {
            if (wheelIndex < 0 || wheelIndex >= 4 || visualSlots[wheelIndex] == null)
            {
                hubWorldPos = Vector3.zero;
                steerDeg = 0f;
                return false;
            }
            WheelVisualSlot slot = visualSlots[wheelIndex];
            hubWorldPos = slot.VisualPivot != null
                ? slot.VisualPivot.position
                : transform.TransformPoint(ToUnity(kernel.State.Wheels[wheelIndex].HubLocalM));
            steerDeg = slot.VisualSteerDeg;
            return true;
        }

        public bool TryGetWheelContactState(
            int wheelIndex,
            out bool grounded,
            out Vector3 contactWorld,
            out Vector3 normalWorld,
            out TrackSurfaceType surfaceType)
        {
            if (wheelIndex < 0 || wheelIndex >= 4 || visualSlots[wheelIndex] == null)
            {
                grounded = false; contactWorld = Vector3.zero; normalWorld = Vector3.up; surfaceType = TrackSurfaceType.Air;
                return false;
            }
            WheelVisualSlot slot = visualSlots[wheelIndex];
            grounded = kernel.State.Wheels[wheelIndex].Grounded;
            contactWorld = slot.LastContactWorld;
            normalWorld = slot.LastNormalWorld;
            surfaceType = slot.LastSurfaceType;
            return true;
        }

        public void SetPhysicsSubSteps(int steps) => physicsSubSteps = Mathf.Clamp(steps, 2, 8);
        public void SetGroundMask(LayerMask mask) { if (mask.value != 0) groundMask = mask; }

        public void AssignSetupReferences(
            MobileDriveInput input,
            Transform steerWheel = null,
            W17VehicleProfile profile = null)
        {
            if (input != null) driveInput = input;
            if (steerWheel != null) steeringWheelVisual = steerWheel;
            if (Mathf.Abs(Vector3.Dot(steeringWheelRotationAxis.normalized, Vector3.up)) > 0.95f)
            {
                steeringWheelRotationAxis = new Vector3(0f, -0.26f, 0.965f);
                steeringWheelRotationSign = -1f;
            }
            if (profile != null) ApplyVehicleProfile(profile);
        }

        public void ApplyVehicleProfile(W17VehicleProfile profile)
        {
            if (profile == null) return;
            vehicleProfile = profile;
            activeHandlingTier = profile.presetTier;
            if (!kernelInitialized) config = CreateActiveProfileConfig();

            config.DryMassKg = profile.dryMassKg;
            config.CenterOfMassLocalM = ToKernel(profile.centerOfMassLocalM);
            config.FrontCornerSpringNPerM = profile.frontSpringRateNPerM;
            config.RearCornerSpringNPerM = profile.rearSpringRateNPerM;
            config.FrontHeaveSpringNPerM = profile.frontHeaveSpringRateNPerM;
            config.RearHeaveSpringNPerM = profile.rearHeaveSpringRateNPerM;
            config.FrontArbNPerM = profile.frontAntiRollRateNPerM;
            config.RearArbNPerM = profile.rearAntiRollRateNPerM;
            config.ZFrontWingClA = profile.zModeFrontWingClA;
            config.ZFloorClA = profile.zModeFloorClA;
            config.ZRearWingClA = profile.zModeRearWingClA;
            config.ZDragCdA = profile.zModeDragCdA;
            config.XFrontWingClA = profile.xModeFrontWingClA;
            config.XFloorClA = profile.xModeFloorClA;
            config.XRearWingClA = profile.xModeRearWingClA;
            config.XDragCdA = profile.xModeDragCdA;
            config.BrakeBiasFront01 = Mathf.Clamp(profile.baseBrakeBiasFrontPercent * 0.01f, 0.45f, 0.65f);
            config.DiffPowerLock01 = profile.diffPowerLockRatio;
            config.DiffCoastLock01 = profile.diffCoastLockRatio;
            config.MaxSteerDegLowSpeed = profile.maximumRoadWheelAngleDegrees;
            config.MaxSteerDegHighSpeed = profile.highSpeedRoadWheelAngleDegrees;
            autoActiveAeroOnStraights = profile.autoActiveAeroOnStraights;
            ersDeployMode = profile.defaultErsMode;
            tractionControlMode = profile.tractionControl;
            absEnabled = profile.absEnabled;
            steeringWheelLockAngleDegrees = profile.steeringWheelLockAngleDegrees;
            startWithTyreBlankets = profile.startWithTyreBlankets;
            SetPirelliCompound(profile.compound);
            if (kernelInitialized) RefreshPhysicsConfigurationSnapshot();
        }

        public void SetTimeOfDayConditions(float baseSolarLoad01, float ambientOffsetC)
        {
            todBaseSolarLoad01 = Mathf.Clamp01(baseSolarLoad01);
            todAmbientOffsetC = Mathf.Clamp(ambientOffsetC, -15f, 15f);
            ambientTemperatureC = baseAmbientTemperatureC + todAmbientOffsetC;
            config.AmbientTempC = ambientTemperatureC;
            SyncKernelEnvironment(snapTrackTemp: true);
        }

        public void SetWeatherPreset(TrackWeatherPreset preset, bool switchCompound = true)
        {
            weatherPreset = preset;
            switch (preset)
            {
                case TrackWeatherPreset.DampLightRain:
                    trackWetness = 0.48f; rainIntensity = 0.42f; baseAmbientTemperatureC = 17f;
                    if (switchCompound) SetPirelliCompound(PirelliCompound2026.Intermediate);
                    break;
                case TrackWeatherPreset.HeavyRainStorm:
                    trackWetness = 0.96f; rainIntensity = 1.00f; baseAmbientTemperatureC = 13f;
                    if (switchCompound) SetPirelliCompound(PirelliCompound2026.FullWet);
                    break;
                default:
                    trackWetness = 0f; rainIntensity = 0f; baseAmbientTemperatureC = 24f;
                    if (switchCompound && (activeCompound == PirelliCompound2026.Intermediate || activeCompound == PirelliCompound2026.FullWet))
                        SetPirelliCompound(PirelliCompound2026.C3Medium);
                    break;
            }
            ambientTemperatureC = baseAmbientTemperatureC + todAmbientOffsetC;
            config.AmbientTempC = ambientTemperatureC;
            SyncKernelEnvironment(snapTrackTemp: true);

            // When weather is applied at session launch, align starting tyre temps to the new compound/weather window
            if (kernelInitialized && kernel.SimTimeS < 2.0)
            {
                for (int i = 0; i < 4; i++)
                {
                    bool isRear = i >= 2;
                    var spec = AetherTireKernel.GetCompoundSpec(isRear ? config.RearCompound : config.FrontCompound, isRear);
                    float initTemp = startWithTyreBlankets ? Mathf.Min(92f, spec.OptimalTempC - 4f) : ambientTemperatureC;
                    var w = kernel.State.Wheels[i];
                    w.TempInnerC = initTemp;
                    w.TempCenterC = initTemp;
                    w.TempOuterC = initTemp;
                    w.TempCarcassC = initTemp * 0.92f;
                    w.RimGasTempC = initTemp * 0.88f;
                    w.PressureBar = spec.ColdPressureBar * ((w.RimGasTempC + 273.15f) / (ambientTemperatureC + 273.15f));
                    kernel.State.Wheels[i] = w;
                }
            }
        }

        private void SyncKernelEnvironment(bool snapTrackTemp = false)
        {
            float clampedRain = Mathf.Clamp01(rainIntensity);
            float clampedWet = Mathf.Clamp01(trackWetness);
            float effectiveSolar = Mathf.Lerp(todBaseSolarLoad01, Mathf.Min(todBaseSolarLoad01, 0.14f), clampedRain);

            if (!kernelInitialized)
            {
                var tmpEnv = new EnvironmentConfig
                {
                    AmbientTempC = ambientTemperatureC,
                    SolarLoad01 = effectiveSolar,
                    RainIntensity01 = clampedRain,
                    TrackWetness01 = clampedWet
                };
                trackTemperatureC = AetherEnvironmentKernel.ComputeTargetTrackTempC(in tmpEnv);
                return;
            }

            kernel.EnvConfig.RainIntensity01 = clampedRain;
            kernel.EnvConfig.TrackWetness01 = clampedWet;
            kernel.EnvConfig.SolarLoad01 = effectiveSolar;
            kernel.EnvConfig.AmbientTempC = ambientTemperatureC;
            config.AmbientTempC = ambientTemperatureC;
            kernel.Config.AmbientTempC = ambientTemperatureC;

            trackTemperatureC = AetherEnvironmentKernel.ComputeTargetTrackTempC(in kernel.EnvConfig);
            if (snapTrackTemp)
                kernel.EnvState.LiveTrackTempC = trackTemperatureC;
        }

        public void SetCustomWeather(float wetness01, float rain01)
        {
            trackWetness = Mathf.Clamp01(wetness01);
            rainIntensity = Mathf.Clamp01(rain01);
            weatherPreset = trackWetness > 0.72f ? TrackWeatherPreset.HeavyRainStorm
                : (trackWetness > 0.12f ? TrackWeatherPreset.DampLightRain : TrackWeatherPreset.Dry);
            baseAmbientTemperatureC = weatherPreset == TrackWeatherPreset.HeavyRainStorm ? 13f
                : (weatherPreset == TrackWeatherPreset.DampLightRain ? 17f : 24f);
            ambientTemperatureC = baseAmbientTemperatureC + todAmbientOffsetC;
            SyncKernelEnvironment(snapTrackTemp: false);
        }

        public void SetPirelliCompound(PirelliCompound2026 compound)
        {
            activeCompound = compound;
            CompoundKind ck = MapCompound(compound);
            config.FrontCompound = ck;
            config.RearCompound = ck;
            frontThermalParameters = TireThermalParameters.GetPreset(compound, isFront: true);
            rearThermalParameters = TireThermalParameters.GetPreset(compound, isFront: false);
            if (kernelInitialized) RefreshPhysicsConfigurationSnapshot();
        }

        public void CycleTractionControl() => SetTractionControlMode((TractionControlMode)(((int)tractionControlMode + 1) % 3));
        public void SetTractionControlIndex(int idx) => SetTractionControlMode((TractionControlMode)Mathf.Clamp(idx, 0, 2));
        public void SetTractionControlMode(TractionControlMode mode)
        {
            if (tractionControlMode == mode) return;
            tractionControlMode = mode;
            OnTractionControlChanged?.Invoke(tractionControlMode);
        }

        public void CycleErsDeployMode()
        {
            ErsDeployMode next = ersDeployMode switch
            {
                ErsDeployMode.Harvest => ErsDeployMode.Balanced,
                ErsDeployMode.Balanced => ErsDeployMode.Attack,
                ErsDeployMode.Attack => ErsDeployMode.Overtake,
                _ => ErsDeployMode.Harvest
            };
            SetErsDeployMode(next);
        }

        public void SetErsDeployMode(ErsDeployMode mode)
        {
            if (ersDeployMode == mode) return;
            ersDeployMode = mode;
            OnErsModeChanged?.Invoke(ersDeployMode);
        }

        public void TogglePitLimiter() => pitLimiterActive = !pitLimiterActive;

        public W17CarSetupData GetCurrentSetupData()
        {
            var s = W17CarSetupData.CreateW17StockDefaults();
            s.frontWingClA = config.ZFrontWingClA;
            s.rearWingClA = config.ZRearWingClA;
            s.autoActiveAero = autoActiveAeroOnStraights;
            s.compound = activeCompound;
            s.fuelKg = kernelInitialized ? kernel.State.FuelKg : 55f;
            s.tyreBlankets = startWithTyreBlankets;
            s.targetTyrePressureBar = config.OptimalHotPressureBar;
            s.brakeBiasFrontPercent = config.BrakeBiasFront01 * 100f;
            s.brakePressurePercent = Mathf.Clamp((config.MaxFrontBrakeTorqueNm / 4200f) * 100f, 60f, 120f);
            s.diffPowerLock = config.DiffPowerLock01;
            s.diffCoastLock = config.DiffCoastLock01;
            s.diffPreloadNm = config.DiffPreloadNm;
            s.finalDriveRatio = config.FinalDriveRatio;
            s.ersMode = ersDeployMode;
            s.frontCornerSpringNPerM = config.FrontCornerSpringNPerM;
            s.rearCornerSpringNPerM = config.RearCornerSpringNPerM;
            s.frontHeaveSpringNPerM = config.FrontHeaveSpringNPerM;
            s.rearHeaveSpringNPerM = config.RearHeaveSpringNPerM;
            s.frontArbNPerM = config.FrontArbNPerM;
            s.rearArbNPerM = config.RearArbNPerM;
            s.frontPackerGapMm = config.FrontPackerGapM * 1000f;
            s.rearPackerGapMm = config.RearPackerGapM * 1000f;
            s.rideHeightOffsetMm = (config.RestSpringLengthM - 0.145f) * 1000f;
            s.frontBumpSlow = config.FrontBumpSlowNsPerM;
            s.frontBumpFast = config.FrontBumpFastNsPerM;
            s.frontReboundSlow = config.FrontReboundSlowNsPerM;
            s.frontReboundFast = config.FrontReboundFastNsPerM;
            s.rearBumpSlow = config.RearBumpSlowNsPerM;
            s.rearBumpFast = config.RearBumpFastNsPerM;
            s.rearReboundSlow = config.RearReboundSlowNsPerM;
            s.rearReboundFast = config.RearReboundFastNsPerM;
            s.damperKneeVelMms = config.DamperKneeVelMps * 1000f;
            s.frontCamberDeg = config.FrontStaticCamberDeg;
            s.rearCamberDeg = config.RearStaticCamberDeg;
            s.frontToeDeg = config.FrontToeDeg;
            s.rearToeDeg = config.RearToeDeg;
            s.ackermannFactor = config.AckermannFactor;
            s.antiDiveFactor = config.AntiDiveFactor;
            s.antiSquatFactor = config.AntiSquatFactor;
            s.handlingTier = activeHandlingTier;
            s.tractionControl = tractionControlMode;
            s.absEnabled = absEnabled;
            s.yawStabilization = activeHandlingTier == HandlingPresetTier.HardcoreSim ? 0f : (activeHandlingTier == HandlingPresetTier.F1GameBalanced ? 0.25f : 0.55f);
            s.trackSurfaceGrip = asphaltGrip;
            return s;
        }

        public void ApplyLivePitSetup(in W17CarSetupData setup, bool resetFuelAndTyres)
        {
            config.ZFrontWingClA = Mathf.Clamp(setup.frontWingClA, 0.55f, 1.65f);
            config.ZRearWingClA = Mathf.Clamp(setup.rearWingClA, 0.50f, 1.75f);
            autoActiveAeroOnStraights = setup.autoActiveAero;
            activeHandlingTier = setup.handlingTier;
            config.HandlingAssist = setup.handlingTier == HandlingPresetTier.HardcoreSim
                ? KernelHandlingAssistMode.SimRaw
                : (setup.handlingTier == HandlingPresetTier.F1GameBalanced
                    ? KernelHandlingAssistMode.CodemastersEdge
                    : KernelHandlingAssistMode.MobileForgiving);

            config.OptimalHotPressureBar = Mathf.Clamp(setup.targetTyrePressureBar > 0.5f ? setup.targetTyrePressureBar : 1.62f, 1.25f, 2.20f);
            config.BrakeBiasFront01 = Mathf.Clamp(setup.brakeBiasFrontPercent * 0.01f, 0.45f, 0.65f);
            float brakeScale = Mathf.Clamp((setup.brakePressurePercent > 10f ? setup.brakePressurePercent : 100f) * 0.01f, 0.60f, 1.20f);
            config.MaxFrontBrakeTorqueNm = 4200f * brakeScale;
            config.MaxRearBrakeTorqueNm = 1950f * brakeScale;

            config.DiffPowerLock01 = Mathf.Clamp01(setup.diffPowerLock);
            config.DiffCoastLock01 = Mathf.Clamp01(setup.diffCoastLock);
            config.DiffPreloadNm = Mathf.Clamp(setup.diffPreloadNm > 0.5f ? setup.diffPreloadNm : 45f, 10f, 220f);
            config.FinalDriveRatio = Mathf.Clamp(setup.finalDriveRatio > 0.5f ? setup.finalDriveRatio : 4.15f, 3.20f, 5.20f);

            config.FrontCornerSpringNPerM = Mathf.Clamp(setup.frontCornerSpringNPerM > 1000f ? setup.frontCornerSpringNPerM : 126000f, 55000f, 280000f);
            config.RearCornerSpringNPerM = Mathf.Clamp(setup.rearCornerSpringNPerM > 1000f ? setup.rearCornerSpringNPerM : 124000f, 50000f, 260000f);
            config.FrontHeaveSpringNPerM = Mathf.Clamp(setup.frontHeaveSpringNPerM > 1000f ? setup.frontHeaveSpringNPerM : 185000f, 40000f, 380000f);
            config.RearHeaveSpringNPerM = Mathf.Clamp(setup.rearHeaveSpringNPerM > 1000f ? setup.rearHeaveSpringNPerM : 165000f, 40000f, 340000f);
            config.FrontArbNPerM = Mathf.Clamp(setup.frontArbNPerM, 8000f, 130000f);
            config.RearArbNPerM = Mathf.Clamp(setup.rearArbNPerM, 4000f, 90000f);
            config.FrontPackerGapM = Mathf.Clamp((setup.frontPackerGapMm > 0.5f ? setup.frontPackerGapMm : 36f) * 0.001f, 0.005f, 0.055f);
            config.RearPackerGapM = Mathf.Clamp((setup.rearPackerGapMm > 0.5f ? setup.rearPackerGapMm : 42f) * 0.001f, 0.005f, 0.060f);
            config.RestSpringLengthM = Mathf.Clamp(0.145f + Mathf.Clamp(setup.rideHeightOffsetMm, -15f, 25f) * 0.001f, 0.125f, 0.175f);

            config.FrontBumpSlowNsPerM = Mathf.Clamp(setup.frontBumpSlow > 100f ? setup.frontBumpSlow : 10800f, 2500f, 24000f);
            config.FrontBumpFastNsPerM = Mathf.Clamp(setup.frontBumpFast > 100f ? setup.frontBumpFast : 5600f, 1500f, 16000f);
            config.FrontReboundSlowNsPerM = Mathf.Clamp(setup.frontReboundSlow > 100f ? setup.frontReboundSlow : 13200f, 3000f, 28000f);
            config.FrontReboundFastNsPerM = Mathf.Clamp(setup.frontReboundFast > 100f ? setup.frontReboundFast : 6800f, 1500f, 18000f);
            config.RearBumpSlowNsPerM = Mathf.Clamp(setup.rearBumpSlow > 100f ? setup.rearBumpSlow : 9600f, 2500f, 24000f);
            config.RearBumpFastNsPerM = Mathf.Clamp(setup.rearBumpFast > 100f ? setup.rearBumpFast : 5100f, 1500f, 16000f);
            config.RearReboundSlowNsPerM = Mathf.Clamp(setup.rearReboundSlow > 100f ? setup.rearReboundSlow : 11800f, 3000f, 28000f);
            config.RearReboundFastNsPerM = Mathf.Clamp(setup.rearReboundFast > 100f ? setup.rearReboundFast : 6100f, 1500f, 18000f);
            config.DamperKneeVelMps = Mathf.Clamp((setup.damperKneeVelMms > 5f ? setup.damperKneeVelMms : 65f) * 0.001f, 0.020f, 0.160f);

            config.FrontStaticCamberDeg = Mathf.Clamp(setup.frontCamberDeg, -4.5f, -0.5f);
            config.RearStaticCamberDeg = Mathf.Clamp(setup.rearCamberDeg, -3.5f, -0.3f);
            config.FrontToeDeg = Mathf.Clamp(setup.frontToeDeg, -0.50f, 0.50f);
            config.RearToeDeg = Mathf.Clamp(setup.rearToeDeg, -0.25f, 0.65f);
            config.AckermannFactor = Mathf.Clamp(setup.ackermannFactor > 0.001f ? setup.ackermannFactor : 0.22f, 0f, 0.65f);
            config.AntiDiveFactor = Mathf.Clamp(setup.antiDiveFactor > 0.001f ? setup.antiDiveFactor : 0.28f, 0f, 0.65f);
            config.AntiSquatFactor = Mathf.Clamp(setup.antiSquatFactor > 0.001f ? setup.antiSquatFactor : 0.24f, 0f, 0.65f);

            SetErsDeployMode(setup.ersMode);
            SetTractionControlMode(setup.tractionControl);
            absEnabled = setup.absEnabled;
            asphaltGrip = Mathf.Clamp(setup.trackSurfaceGrip, 0.7f, 1.25f);
            startWithTyreBlankets = setup.tyreBlankets;
            SetPirelliCompound(setup.compound);

            if (kernelInitialized)
            {
                RefreshPhysicsConfigurationSnapshot();
                if (resetFuelAndTyres)
                {
                    kernel.State.FuelKg = Mathf.Clamp(setup.fuelKg, 5f, config.MaxFuelKg);
                    kernel.State.Damage = default;
                    for (int i = 0; i < 4; i++)
                    {
                        var w = kernel.State.Wheels[i];
                        var spec = AetherTireKernel.GetCompoundSpec(i >= 2 ? config.RearCompound : config.FrontCompound, i >= 2);
                        float t = startWithTyreBlankets ? Mathf.Min(92f, spec.OptimalTempC - 4f) : config.AmbientTempC;
                        w.Wear01 = 0f; w.Graining01 = 0f; w.Blistering01 = 0f; w.FlatSpot01 = 0f; w.DirtContamination01 = 0f; w.MarbleContamination01 = 0f;
                        w.TempInnerC = t; w.TempCenterC = t; w.TempOuterC = t; w.TempCarcassC = t * 0.92f; w.RimGasTempC = t * 0.88f;
                        w.PressureBar = spec.ColdPressureBar * ((w.RimGasTempC + 273.15f) / (config.AmbientTempC + 273.15f));
                        w.PressureGripMult = 1f; w.DynamicVerticalStiffnessNPerM = spec.VerticalStiffnessNPerM;
                        kernel.State.Wheels[i] = w;
                    }
                }
            }
        }

        private void Awake()
        {
            body = GetComponent<Rigidbody>();
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            telemetryRecorder = GetComponent<AetherTelemetryRecorder>();
            if (telemetryRecorder == null)
                telemetryRecorder = gameObject.AddComponent<AetherTelemetryRecorder>();
            else if (!telemetryRecorder.enabled)
                telemetryRecorder.enabled = true;
#endif
            if (driveInput == null) driveInput = GetComponent<MobileDriveInput>();
            if (steeringWheelVisual == null)
                steeringWheelVisual = FindFirstChildByNames(transform, SteeringWheelCandidates);
            if (steeringWheelVisual != null)
            {
                steeringWheelBaseLocalRot = steeringWheelVisual.localRotation;
                Transform lrSteer = FindFirstChildByNames(transform, new[] { "STEER_LR" });
                if (lrSteer != null && lrSteer != steeringWheelVisual && !lrSteer.IsChildOf(steeringWheelVisual))
                {
                    secondarySteeringWheelVisual = lrSteer;
                    secondarySteeringWheelBaseLocalRot = lrSteer.localRotation;
                }
            }

            config = CreateActiveProfileConfig();
            if (body != null)
            {
                body.mass = config.DryMassKg;
                // Headless v3 AetherSimKernel integrates exact gravity + suspension + tyre forces:
                // disable PhysX gravity to prevent 2G double-gravity from pinning the chassis!
                body.useGravity = false;
                body.linearDamping = 0f;
                body.angularDamping = 0.05f;
            }
            if (vehicleProfile != null) ApplyVehicleProfile(vehicleProfile);
            baseAmbientTemperatureC = weatherPreset == TrackWeatherPreset.HeavyRainStorm ? 13f
                : (weatherPreset == TrackWeatherPreset.DampLightRain ? 17f : 24f);
            if (AetherTimeOfDayDirector.Instance != null)
            {
                switch (AetherTimeOfDayDirector.Instance.ActivePreset)
                {
                    case AetherTimeOfDayPreset.Morning:   todBaseSolarLoad01 = 0.48f; todAmbientOffsetC = -3f; break;
                    case AetherTimeOfDayPreset.Noon:      todBaseSolarLoad01 = 1.00f; todAmbientOffsetC =  4f; break;
                    case AetherTimeOfDayPreset.Sunset:    todBaseSolarLoad01 = 0.25f; todAmbientOffsetC = -4f; break;
                    case AetherTimeOfDayPreset.Night:     todBaseSolarLoad01 = 0.00f; todAmbientOffsetC = -7f; break;
                    default:                              todBaseSolarLoad01 = 0.78f; todAmbientOffsetC =  0f; break;
                }
            }
            ambientTemperatureC = baseAmbientTemperatureC + todAmbientOffsetC;
            config.AmbientTempC = ambientTemperatureC;
            config.FrontCompound = MapCompound(activeCompound);
            config.RearCompound = config.FrontCompound;

            effectiveGroundMask = ComputeEffectiveGroundMask();
            BuildWheelVisualsAndCalibrateMounts();
            EnsureChassisCollider();

            body.mass = config.DryMassKg + Mathf.Min(config.MaxFuelKg, 55f);
            body.centerOfMass = ToUnity(config.CenterOfMassLocalM);
            body.inertiaTensor = ToUnity(config.InertiaDiagonalKgM2);
            body.inertiaTensorRotation = Quaternion.identity;
            body.interpolation = RigidbodyInterpolation.Interpolate;
            body.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            body.solverIterations = 8;
            body.solverVelocityIterations = 4;
            body.maxAngularVelocity = 7.5f;
            body.linearDamping = 0.01f;
            body.angularDamping = 0.05f;

            int trackSurfLayer = LayerMask.NameToLayer("TrackSurface");
            if (trackSurfLayer >= 0)
                Physics.IgnoreLayerCollision(gameObject.layer, trackSurfLayer, false);
            int trackTrigLayer = LayerMask.NameToLayer("TrackTrigger");
            if (trackTrigLayer >= 0)
                Physics.IgnoreLayerCollision(gameObject.layer, trackTrigLayer, false);

            SnapChassisToTrackSurface();
            lastSafeGroundedPos = body.position;
            lastSafeGroundedRot = body.rotation;
            hasSafeGroundedPose = true;

            kernel.Initialize(in config, ToKernel(body.position), ToKernel(body.rotation), startWithTyreBlankets);
            kernelInitialized = true;
            // Re-apply weather & time-of-day conditions after kernel.Initialize resets EnvConfig
            SyncKernelEnvironment(snapTrackTemp: true);
            RefreshPhysicsConfigurationSnapshot();
            ApplyRigidbodyMassProperties(force: true);
            UpdateTelemetrySnapshot();
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            telemetryRecorder.BeginRecording();
            LogRuntimeSceneIntegrityIfBroken();
#endif
        }

        private void OnDestroy()
        {
            surfaceClassificationCache.Clear();
            if (runtimeChassisPhysicsMat != null)
            {
                Destroy(runtimeChassisPhysicsMat);
                runtimeChassisPhysicsMat = null;
            }
        }

        private DriverControlInput lastSampledInput;
        private bool replayPlaybackActive;

        public DriverControlInput LastSampledInput => lastSampledInput;

        public void SetExternalDirtyAirFactor(float factor01)
        {
            kernel.State.DirtyAirFactor01 = Mathf.Clamp01(factor01);
        }

        public void SetReplayPlaybackActive(bool active)
        {
            replayPlaybackActive = active;
            if (body != null)
            {
                body.isKinematic = active;
                if (active)
                {
                    body.linearVelocity = Vector3.zero;
                    body.angularVelocity = Vector3.zero;
                }
            }
        }

        public void ApplyReplayPose(in AetherCompactPoseFrame pose)
        {
            Vector3 p = ToUnity(pose.PositionWorld);
            Quaternion r = new Quaternion(pose.RotationWorld.X, pose.RotationWorld.Y, pose.RotationWorld.Z, pose.RotationWorld.W);
            transform.SetPositionAndRotation(p, r);
            if (body != null)
            {
                body.position = p;
                body.rotation = r;
            }
            kernel.State.PositionWorld = pose.PositionWorld;
            kernel.State.RotationWorld = pose.RotationWorld;
            kernel.State.LinearVelWorld = pose.LinearVelWorld;
            kernel.State.EngineRpm = pose.EngineRpm;
            kernel.State.Gear = pose.Gear;
            kernel.State.ActiveAeroBlend01 = pose.ActiveAeroBlend01;
        }

        public void RestoreDeterministicState(in AetherKernelFullState snap)
        {
            kernel.TickIndex = snap.TickIndex;
            kernel.SimTimeS = snap.SimTimeS;
            kernel.EnvState = snap.EnvState;
            kernel.State = snap.State;

            Vector3 p = ToUnity(snap.State.PositionWorld);
            Quaternion r = new Quaternion(snap.State.RotationWorld.X, snap.State.RotationWorld.Y, snap.State.RotationWorld.Z, snap.State.RotationWorld.W);
            transform.SetPositionAndRotation(p, r);
            if (body != null)
            {
                body.position = p;
                body.rotation = r;
                if (!body.isKinematic)
                {
                    body.linearVelocity = ToUnity(snap.State.LinearVelWorld);
                    body.angularVelocity = ToUnity(snap.State.AngularVelWorld);
                }
            }
            kernel.CaptureSnapshot(out kernel.CurrSnapshot);
            kernel.PrevSnapshot = kernel.CurrSnapshot;
        }

        private void FixedUpdate()
        {
            if (!kernelInitialized || body == null || replayPlaybackActive) return;

            if (driveInput != null)
                driveInput.SetVehicleSpeedMps(body.linearVelocity.magnitude);

            // Live Play Mode tuning sync (zero GC)
            config.HandlingAssist = MapHandlingAssist(activeHandlingTier);
            config.DefaultAssistStrength = defaultAssistStrength;
            config.ForgivingAssistStrength = forgivingAssistStrength;
            config.AbsTrailBrakeCorneringFactor = absTrailBrakeCorneringFactor;
            config.TcOffTrackMinThrottleFloor = tcOffTrackMinThrottleFloor;
            config.OffTrackSpeedDragScale = offTrackSpeedDragScale;
            kernel.Config = config;

            SampleDriverInput(out DriverControlInput ctrl);
            lastSampledInput = ctrl;

            // Guarantee >= 4 substeps even on mobile so stiff F1 springs/packers never destabilize at 100 Hz
            int steps = Mathf.Clamp(physicsSubSteps, 4, 8);
            float fixedDt = Time.fixedDeltaTime;
            float subDt = fixedDt / steps;

            // Sync PhysX pose/vel into headless v3 kernel
            kernel.State.PositionWorld = ToKernel(body.position);
            kernel.State.RotationWorld = ToKernel(body.rotation);
            kernel.State.LinearVelWorld = ToKernel(body.linearVelocity);
            kernel.State.AngularVelWorld = ToKernel(body.angularVelocity);

            Corner4<WheelContactSample> contacts = SampleAllFourCornersNonAlloc();

            int groundedCount = 0;
            for (int ci = 0; ci < 4; ci++)
                if (contacts[ci].HasContact) groundedCount++;
            if (groundedCount >= 3 && Vector3.Dot(transform.up, Vector3.up) > 0.72f)
            {
                lastSafeGroundedPos = body.position;
                lastSafeGroundedRot = Quaternion.LookRotation(Vector3.ProjectOnPlane(transform.forward, Vector3.up).normalized, Vector3.up);
                hasSafeGroundedPose = true;
            }
            else if (hasSafeGroundedPose && groundedCount == 0 && body.position.y < lastSafeGroundedPos.y - 12.0f)
            {
                Vector3 recoverPos = lastSafeGroundedPos + Vector3.up * 0.35f;
                body.position = recoverPos;
                body.rotation = lastSafeGroundedRot;
                body.linearVelocity = Vector3.zero;
                body.angularVelocity = Vector3.zero;
                transform.SetPositionAndRotation(recoverPos, lastSafeGroundedRot);
                kernel.State.PositionWorld = ToKernel(recoverPos);
                kernel.State.RotationWorld = ToKernel(lastSafeGroundedRot);
                kernel.State.LinearVelWorld = Vec3.Zero;
                kernel.State.AngularVelWorld = Vec3.Zero;
                return;
            }

            Vec3 accumForce = Vec3.Zero;
            Vec3 accumTorque = Vec3.Zero;
            for (int s = 0; s < steps; s++)
            {
                // Auto-shift logic (F1 seamless 8-speed)
                if (autoShiftGears && s == 0)
                    EvaluateAutoShift(ref ctrl);

#if UNITY_EDITOR || DEVELOPMENT_BUILD
                long substepStartTimestamp = telemetryRecorder != null && telemetryRecorder.IsRecording
                    ? System.Diagnostics.Stopwatch.GetTimestamp()
                    : 0L;
#endif
                kernel.StepSubstep(in ctrl, in contacts, subDt, integrateBody: false, out Vec3 fW, out Vec3 tW);
                accumForce = accumForce + fW;
                accumTorque = accumTorque + tW;

                if (kernel.State.MgukPowerKw > 0.1f)
                    lapDeployedMj += kernel.State.MgukPowerKw * 0.001f * subDt;

                float currentMassKg = config.DryMassKg + kernel.State.FuelKg;
                float invM = 1f / currentMassKg;
                kernel.State.LinearVelWorld = kernel.State.LinearVelWorld + (fW * invM) * subDt;
                Vec3 dynInertia = AetherChassisKinematics.ComputeDynamicInertia(in config, kernel.State.FuelKg);
                Vec3 tLocal = kernel.State.RotationWorld.InverseRotate(tW);
                Vec3 wLocal = kernel.State.RotationWorld.InverseRotate(kernel.State.AngularVelWorld);
                Vec3 iwLocal = new Vec3(wLocal.X * dynInertia.X, wLocal.Y * dynInertia.Y, wLocal.Z * dynInertia.Z);
                Vec3 gyroLocal = Vec3.Cross(wLocal, iwLocal);
                Vec3 dwLocal = new Vec3(
                    (tLocal.X - gyroLocal.X) / MathF.Max(50f, dynInertia.X),
                    (tLocal.Y - gyroLocal.Y) / MathF.Max(50f, dynInertia.Y),
                    (tLocal.Z - gyroLocal.Z) / MathF.Max(50f, dynInertia.Z)) * subDt;
                wLocal = wLocal + dwLocal;
                // Substep angular damping & spike clamp keep multi-substep body attitude crisp over kerbs
                wLocal = new Vec3(
                    wLocal.X * (1f - 0.35f * subDt),
                    wLocal.Y * (1f - 0.18f * subDt),
                    wLocal.Z * (1f - 0.35f * subDt));
                float wMagSq = wLocal.SqrMagnitude;
                if (wMagSq > 56.25f) // 7.5 rad/s max
                    wLocal = wLocal * (7.5f / MathF.Sqrt(wMagSq));
                kernel.State.AngularVelWorld = kernel.State.RotationWorld.Rotate(wLocal);

                // Propagate each corner's exact contact distance (linear + pitch/roll velocity) across substeps
                Vec3 downK = kernel.State.RotationWorld.Rotate(new Vec3(0f, -1f, 0f));
                Vec3 dynComLocal = AetherChassisKinematics.ComputeDynamicComLocal(in config, kernel.State.FuelKg);
                Vec3 comK = kernel.State.PositionWorld + kernel.State.RotationWorld.Rotate(dynComLocal);
                for (int ci = 0; ci < 4; ci++)
                {
                    WheelContactSample cs = contacts[ci];
                    if (cs.HasContact)
                    {
                        Vec3 mountK = kernel.State.PositionWorld + kernel.State.RotationWorld.Rotate(config.WheelMountLocalM[ci]);
                        Vec3 cornerVel = kernel.State.LinearVelWorld + Vec3.Cross(kernel.State.AngularVelWorld, mountK - comK);
                        float vDownCorner = Vec3.Dot(cornerVel, downK);
                        cs.HitDistanceM = Mathf.Max(0.02f, cs.HitDistanceM - vDownCorner * subDt);
                        contacts[ci] = cs;
                    }
                }
#if UNITY_EDITOR || DEVELOPMENT_BUILD
                if (substepStartTimestamp != 0L && telemetryRecorder != null && telemetryRecorder.IsRecording)
                {
                    double substepCpuMicroseconds =
                        (System.Diagnostics.Stopwatch.GetTimestamp() - substepStartTimestamp) *
                        (1_000_000.0 / System.Diagnostics.Stopwatch.Frequency);
                    telemetryRecorder.CaptureSubstep(
                        this, in ctrl, in contacts, fixedDt, subDt, s, steps, substepCpuMicroseconds, fW, tW);
                }
#endif
                // Only send shift requests on the first substep
                ctrl.UpshiftRequest = false;
                ctrl.DownshiftRequest = false;
            }

            float invSteps = 1f / steps;
            ApplyRigidbodyMassProperties();
            Vec3 outputForceWorld = accumForce * invSteps;
            Vec3 outputTorqueWorld = accumTorque * invSteps;
            if (!outputForceWorld.IsFinite()) outputForceWorld = Vec3.Zero;
            if (!outputTorqueWorld.IsFinite()) outputTorqueWorld = Vec3.Zero;
            const float maxForceN = 140000f;
            const float maxTorqueNm = 120000f;
            if (outputForceWorld.SqrMagnitude > maxForceN * maxForceN)
                outputForceWorld = outputForceWorld * (maxForceN / outputForceWorld.Magnitude);
            if (outputTorqueWorld.SqrMagnitude > maxTorqueNm * maxTorqueNm)
                outputTorqueWorld = outputTorqueWorld * (maxTorqueNm / outputTorqueWorld.Magnitude);
            body.AddForce(ToUnity(outputForceWorld), ForceMode.Force);
            body.AddTorque(ToUnity(outputTorqueWorld), ForceMode.Force);

            float rawKph = RawPlanarSpeedKph;
            smoothedSpeedKph = Mathf.Lerp(smoothedSpeedKph, rawKph, 1f - Mathf.Exp(-18f * fixedDt));
            batteryTempC = Mathf.Clamp(batteryTempC + (Mathf.Abs(kernel.State.MgukPowerKw) * 0.0015f - (batteryTempC - ambientTemperatureC) * 0.015f) * fixedDt, ambientTemperatureC, 65f);

            UpdateTelemetrySnapshot();
        }

        private float lastAppliedMassFuelKg = -999f;

        private void ApplyRigidbodyMassProperties(bool force = false)
        {
            float fuelKg = kernel.State.FuelKg;
            if (!force && Mathf.Abs(fuelKg - lastAppliedMassFuelKg) < 0.05f)
                return;
            lastAppliedMassFuelKg = fuelKg;
            body.mass = config.DryMassKg + fuelKg;
            body.centerOfMass = ToUnity(AetherChassisKinematics.ComputeDynamicComLocal(in config, fuelKg));
            body.inertiaTensor = ToUnity(AetherChassisKinematics.ComputeDynamicInertia(in config, fuelKg));
            body.inertiaTensorRotation = Quaternion.identity;
        }

        private void LateUpdate()
        {
            if (!kernelInitialized) return;

            // 1. Sync cockpit steering wheel 1:1 with the actual front-axle road wheel steering angle via mechanical rack ratio
            float avgFrontSteerDeg = 0.5f * (kernel.State.Wheels.FL.SteerAngleRad + kernel.State.Wheels.FR.SteerAngleRad) * Mathf.Rad2Deg;
            float rackRatio = steeringWheelLockAngleDegrees / Mathf.Max(5f, config.MaxSteerDegLowSpeed);
            float targetWheelDeg = Mathf.Clamp(avgFrontSteerDeg * rackRatio, -steeringWheelLockAngleDegrees, steeringWheelLockAngleDegrees);
            steeringWheelVisualAngle = Mathf.Lerp(steeringWheelVisualAngle, targetWheelDeg, 1f - Mathf.Exp(-32f * Time.deltaTime));
            if (steeringWheelVisual != null)
            {
                // Rotate around chassis-space steering column axis transformed into parent space (immune to Blender/AC mesh local rotation!)
                Vector3 chassisAxis = steeringWheelRotationAxis.sqrMagnitude > 1e-4f ? steeringWheelRotationAxis.normalized : new Vector3(0f, -0.26f, 0.965f);
                Vector3 worldAxis = transform.TransformDirection(chassisAxis);
                Vector3 parentAxis = steeringWheelVisual.parent != null
                    ? steeringWheelVisual.parent.InverseTransformDirection(worldAxis).normalized
                    : chassisAxis;
                steeringWheelVisual.localRotation = Quaternion.AngleAxis(steeringWheelVisualAngle * steeringWheelRotationSign, parentAxis) * steeringWheelBaseLocalRot;
                if (secondarySteeringWheelVisual != null)
                {
                    Vector3 lrParentAxis = secondarySteeringWheelVisual.parent != null
                        ? secondarySteeringWheelVisual.parent.InverseTransformDirection(worldAxis).normalized
                        : chassisAxis;
                    secondarySteeringWheelVisual.localRotation = Quaternion.AngleAxis(steeringWheelVisualAngle * steeringWheelRotationSign, lrParentAxis) * secondarySteeringWheelBaseLocalRot;
                }
            }

            // 2. Sync 4-corner wheel visual pivots directly in Car-Root local space (immune to FBX scale/rotation shear & world-origin jitter!)
            float steerSmooth = 1f - Mathf.Exp(-28f * Time.deltaTime);
            for (int i = 0; i < 4; i++)
            {
                WheelVisualSlot slot = visualSlots[i];
                if (slot == null || slot.VisualPivot == null) continue;
                WheelSimState w = kernel.State.Wheels[i];
                bool isFront = i < 2;

                slot.VisualPivot.localPosition = ToUnity(w.HubLocalM);

                // Front wheels steer cleanly around vertical Y axis; rear wheels never steer/wobble
                float targetSteerDeg = isFront ? (w.SteerAngleRad * Mathf.Rad2Deg) : 0f;
                slot.VisualSteerDeg = isFront ? Mathf.Lerp(slot.VisualSteerDeg, targetSteerDeg, steerSmooth) : 0f;

                // Only advance rolling spin when wheel is actually rotating (prevents standstill micro-jitter)
                if (Mathf.Abs(w.AngularVelRadS) > 0.08f)
                    slot.VisualSpinRad = w.SpinAngleRad * slot.RollSpinSign;

                Quaternion localSteerRot = isFront
                    ? Quaternion.AngleAxis(slot.VisualSteerDeg, Vector3.up)
                    : Quaternion.identity;

                slot.VisualPivot.localRotation =
                    localSteerRot *
                    Quaternion.AngleAxis(slot.VisualSpinRad * Mathf.Rad2Deg, slot.RollAxisLocal);

                // Sync AC .kn5 non-spinning suspension knuckle/caliper upright (steers with front wheels, travels with suspension, NEVER spins)
                if (slot.KnucklePivot != null)
                {
                    slot.KnucklePivot.localPosition = ToUnity(w.HubLocalM) + slot.KnuckleHubOffsetLocal;
                    slot.KnucklePivot.localRotation = localSteerRot;
                }

                // Authentic AC blurred rim swap at high wheel angular speed (>42 rad/s ~ 53 kph)
                if (slot.BlurredRimRenderers != null && slot.BlurredRimRenderers.Length > 0)
                {
                    bool wantBlur = Mathf.Abs(w.AngularVelRadS) > 42f;
                    if (wantBlur != slot.UsingBlurredRim)
                    {
                        slot.UsingBlurredRim = wantBlur;
                        for (int r = 0; r < slot.BlurredRimRenderers.Length; r++)
                            if (slot.BlurredRimRenderers[r] != null) slot.BlurredRimRenderers[r].enabled = wantBlur;
                        if (slot.StaticRimRenderers != null)
                            for (int r = 0; r < slot.StaticRimRenderers.Length; r++)
                                if (slot.StaticRimRenderers[r] != null) slot.StaticRimRenderers[r].enabled = !wantBlur;
                    }
                }
            }

            if (driveInput != null)
            {
                string tcShort = tractionControlMode == TractionControlMode.Off ? "OFF"
                    : (tractionControlMode == TractionControlMode.Full ? "HIGH" : "MED");
                string ersShort = ersDeployMode switch
                {
                    ErsDeployMode.Harvest => "HARV",
                    ErsDeployMode.Attack => "ATK",
                    ErsDeployMode.Overtake => "OVR",
                    ErsDeployMode.Quali => "QUALI",
                    _ => "BAL"
                };
                driveInput.SetCockpitButtonVisualState(
                    kernel.State.ActiveAeroBlend01 > 0.1f || driveInput.ActiveAeroRequested,
                    driveInput.ManualOverrideRequested || kernel.State.ManualOverrideActive,
                    pitLimiterActive,
                    tcShort,
                    ersShort);
            }
        }

        private void OnCollisionEnter(Collision collision) => ForwardBarrierCollision(collision, isEnter: true);
        private void OnCollisionStay(Collision collision) => ForwardBarrierCollision(collision, isEnter: false);

        private void ForwardBarrierCollision(Collision collision, bool isEnter)
        {
            if (!kernelInitialized || body == null || collision == null || collision.contactCount == 0) return;
            ContactPoint cp = collision.GetContact(0);
            // Ignore road / floor / kerb contacts (only handle steep vertical barrier walls)
            if (cp.normal.y > 0.45f) return;

            if (!isEnter)
            {
                // Continuous barrier scrape: damp inward velocity & pitch/roll wobble without stacking bounce impulses
                Vector3 horizN = new Vector3(cp.normal.x, 0f, cp.normal.z);
                if (horizN.sqrMagnitude > 0.01f)
                {
                    horizN.Normalize();
                    float vn = Vector3.Dot(body.linearVelocity, horizN);
                    if (vn < -0.5f)
                        body.linearVelocity -= horizN * (vn * 0.4f);
                    // Suppress barrier-induced roll/pitch flipping during wall slides
                    Vector3 av = body.angularVelocity;
                    body.angularVelocity = new Vector3(av.x * 0.75f, av.y * 0.90f, av.z * 0.75f);
                }
                return;
            }

            if (Time.fixedTime - lastBarrierImpactTime < 0.15f) return;
            lastBarrierImpactTime = Time.fixedTime;

            var res = AetherCollisionKernel.ResolveBarrierImpact(
                ref kernel.State, in config,
                ToKernel(cp.point), ToKernel(cp.normal),
                Mathf.Max(0f, -cp.separation), damageMultiplier);

            if (res.ImpulseWorld.SqrMagnitude > 1e-4f)
            {
                body.AddForce(ToUnity(res.ImpulseWorld), ForceMode.Impulse);
                body.AddTorque(ToUnity(res.AngularImpulseWorld), ForceMode.Impulse);
            }
        }

        private void SampleDriverInput(out DriverControlInput ctrl)
        {
            ctrl = default;
            float throttle = 0f, brake = 0f, steer = 0f;
            bool up = false, down = false;
            bool manualMom = false;
            bool manualXMode = false;

            if (driveInput != null)
            {
                throttle = Mathf.Clamp01(driveInput.Throttle);
                brake = Mathf.Clamp01(driveInput.Brake);
                steer = Mathf.Clamp(driveInput.Steering, -1f, 1f);

                if (driveInput.ConsumeTractionControlCycleRequest()) CycleTractionControl();
                if (driveInput.ConsumeErsModeCycleRequest()) CycleErsDeployMode();
                if (driveInput.ConsumePitLimiterToggleRequest()) TogglePitLimiter();

                float bbDelta = driveInput.ConsumeBrakeBiasDelta();
                if (Mathf.Abs(bbDelta) > 0.001f)
                    config.BrakeBiasFront01 = Mathf.Clamp(config.BrakeBiasFront01 + bbDelta * 0.01f, 0.45f, 0.65f);

                int shiftDelta = driveInput.ConsumeShiftRequest();
                up = shiftDelta > 0;
                down = shiftDelta < 0;

                manualMom = driveInput.ManualOverrideRequested;
                manualXMode = driveInput.ActiveAeroRequested;
            }

            // Reverse engagement when stationary and holding Brake
            if (kernel.State.Gear >= 0 && smoothedSpeedKph < 3f && brake > 0.65f && throttle < 0.05f)
            {
                kernel.State.Gear = -1;
            }
            else if (kernel.State.Gear == -1 && throttle > 0.15f)
            {
                kernel.State.Gear = 1;
            }

            // In Reverse, Brake pedal drives backward cleanly (standard sim/F1 convention)
            if (kernel.State.Gear == -1)
            {
                float revThrot = brake;
                brake = throttle;
                throttle = revThrot;
            }

            float finalSteer = steer;
            if (activeHandlingTier == HandlingPresetTier.HardcoreSim)
            {
                smoothedSteerInput = steer;
            }
            else
            {
                float speed01 = Mathf.Clamp01(smoothedSpeedKph / 260f);
                bool isForgiving = activeHandlingTier == HandlingPresetTier.MobileForgiving;
                float targetSteer = isForgiving
                    ? Mathf.Sign(steer) * Mathf.Pow(Mathf.Abs(steer), 1.18f)
                    : steer;
                float steerRate = isForgiving
                    ? Mathf.Lerp(11.5f, 6.5f, speed01)
                    : Mathf.Lerp(16.0f, 9.5f, speed01);
                // Return-to-center stays noticeably quicker than turn-in so corrections feel crisp
                if (Mathf.Abs(targetSteer) < Mathf.Abs(smoothedSteerInput) || targetSteer * smoothedSteerInput < 0f)
                    steerRate *= 1.45f;
                smoothedSteerInput = Mathf.Lerp(smoothedSteerInput, targetSteer, 1f - Mathf.Exp(-steerRate * Time.fixedDeltaTime));
                finalSteer = smoothedSteerInput;
            }

            Throttle = throttle;
            Brake = brake;
            Steering = finalSteer;

            bool straightSafe = Mathf.Abs(finalSteer) < 0.04f && brake < 0.02f;
            bool autoXMode = autoActiveAeroOnStraights && smoothedSpeedKph > 165f && straightSafe && throttle > 0.7f;
            bool xMode = autoXMode || (manualXMode && smoothedSpeedKph > 100f && straightSafe);
            if (!straightSafe && driveInput != null && manualXMode)
                driveInput.ForceCloseActiveAero();

            ctrl.SteeringNorm = finalSteer;
            ctrl.Throttle01 = throttle;
            ctrl.Brake01 = brake;
            ctrl.UpshiftRequest = up && !prevUpshift;
            ctrl.DownshiftRequest = down && !prevDownshift;
            ctrl.ManualOverrideMom = manualMom || (ersDeployMode == ErsDeployMode.Overtake);
            ctrl.PitLimiterActive = pitLimiterActive;
            ctrl.RequestedAeroMode = xMode ? AeroModeKind.XModeLowDrag : AeroModeKind.ZModeHighDownforce;
            ctrl.ErsMode = MapErsMode(ersDeployMode);
            ctrl.TcMode = MapTcMode(tractionControlMode);
            ctrl.AbsEnabled = absEnabled;

            prevUpshift = up;
            prevDownshift = down;
        }

        private void EvaluateAutoShift(ref DriverControlInput ctrl)
        {
            int g = kernel.State.Gear;
            if (g < 1) return;
            float rpm = kernel.State.EngineRpm;
            int maxFwd = config.MaxForwardGears > 0 ? config.MaxForwardGears : 8;
            if (g < maxFwd && rpm >= config.RedlineRpm * 0.935f && Throttle > 0.25f)
                ctrl.UpshiftRequest = true;
            else if (g > 1 && rpm <= config.RedlineRpm * 0.56f)
                ctrl.DownshiftRequest = true;
        }

        private Corner4<WheelContactSample> SampleAllFourCornersNonAlloc()
        {
            Corner4<WheelContactSample> contacts = default;
            Vector3 down = -transform.up;
            Vector3 right = transform.right;

            for (int i = 0; i < 4; i++)
            {
                bool isFront = i < 2;
                float radius = isFront ? config.FrontWheelRadiusM : config.RearWheelRadiusM;
                float probeR = radius * 0.36f;
                float shoulderOff = isFront ? 0.085f : 0.115f;
                const float castStartLift = 0.55f;
                float maxReach = radius + config.RestSpringLengthM + config.MaxDroopM + 0.22f;
                float castDist = castStartLift + maxReach;
                Vector3 mountWorld = transform.TransformPoint(ToUnity(config.WheelMountLocalM[i]));

                Vector3 weightedPt = Vector3.zero;
                Vector3 weightedNrm = Vector3.zero;
                float weightedDist = 0f;
                float totalW = 0f;
                float closestPrimaryDist = float.PositiveInfinity;
                Collider primaryCol = null;

                for (int p = -1; p <= 1; p++)
                {
                    float w = (p == 0) ? 0.50f : 0.25f;
                    // Start probe above the wheel mount so heavy compression never starts overlapping the track surface
                    Vector3 origin = mountWorld - down * castStartLift + right * (p * shoulderOff);
                    float r = (p == 0) ? probeR : probeR * 0.72f;
                    int hits = Physics.SphereCastNonAlloc(origin, r, down, hitBuffer, castDist, effectiveGroundMask, QueryTriggerInteraction.Ignore);

                    float closest = float.PositiveInfinity;
                    int bestIdx = -1;
                    for (int h = 0; h < hits; h++)
                    {
                        if (hitBuffer[h].collider == null || hitBuffer[h].collider.transform.IsChildOf(transform))
                            continue;
                        if (hitBuffer[h].distance > 0.0001f && hitBuffer[h].distance < closest)
                        {
                            closest = hitBuffer[h].distance;
                            bestIdx = h;
                        }
                    }

                    if (bestIdx >= 0)
                    {
                        RaycastHit hit = hitBuffer[bestIdx];
                        // Exact symmetric distance from mountWorld along down to contact point (zero left/right probe bias)
                        float distFromMount = Vector3.Dot(hit.point - mountWorld, down);
                        if (distFromMount >= -0.25f && distFromMount <= maxReach + 0.12f)
                        {
                            weightedPt += hit.point * w;
                            weightedNrm += hit.normal * w;
                            weightedDist += distFromMount * w;
                            totalW += w;
                            if (p == 0 || (primaryCol == null && distFromMount < closestPrimaryDist))
                            {
                                closestPrimaryDist = distFromMount;
                                primaryCol = hit.collider;
                            }
                        }
                    }
                }

                WheelContactSample sample = default;
                WheelVisualSlot slot = visualSlots[i];
                if (totalW > 0.01f && primaryCol != null)
                {
                    Vector3 avgPt = weightedPt / totalW;
                    Vector3 avgNrm = (weightedNrm / totalW).normalized;
                    float bestDist = weightedDist / totalW;
                    SurfaceKind surf = ClassifySurface(primaryCol, out float grip, out float rollDrag, out TrackSurfaceType legacySurf);
                    // Apply live Inspector overrides so Play Mode tweaks take effect immediately without rebuilding surface cache
                    if (surf == SurfaceKind.Grass)
                    {
                        grip = grassGripMultiplier;
                        rollDrag = grassRollingDrag;
                    }
                    else if (surf == SurfaceKind.Gravel)
                    {
                        grip = gravelGripMultiplier;
                        rollDrag = gravelRollingDrag;
                    }
                    else if (surf == SurfaceKind.Astroturf)
                    {
                        grip = astroturfGripMultiplier;
                        rollDrag = astroturfRollingDrag;
                    }

                    float bumpM = enableLaserScanMicroBumps ? AetherCollisionKernel.SampleSurfaceMicroBumpM(ToKernel(avgPt), surf) : 0f;
                    if (AetherTrackSurfaceDatabase.Active != null &&
                        AetherTrackSurfaceDatabase.Active.TryQuerySurface(primaryCol, out float iniFric, out float iniDamp, out _, out float vibGain, out float vibLen))
                    {
                        if (surf == SurfaceKind.Grass || surf == SurfaceKind.Gravel || surf == SurfaceKind.Astroturf)
                        {
                            // Keep external surfaces.ini within recoverable anti-strand bounds so tracks never recreate a 6 km/h trap
                            float minOffTrackGrip = surf == SurfaceKind.Gravel ? gravelGripMultiplier * 0.85f : (surf == SurfaceKind.Grass ? grassGripMultiplier * 0.88f : astroturfGripMultiplier * 0.90f);
                            float maxOffTrackDamp = surf == SurfaceKind.Gravel ? 0.22f : (surf == SurfaceKind.Grass ? 0.14f : 0.10f);
                            float clampedDamp = Mathf.Min(iniDamp, maxOffTrackDamp);
                            grip = Mathf.Clamp(iniFric, minOffTrackGrip, grip);
                            rollDrag += clampedDamp * (surf == SurfaceKind.Gravel ? 8.0f : 6.0f);
                        }
                        else
                        {
                            grip = iniFric;
                            rollDrag += Mathf.Min(iniDamp, 0.12f) * 8.0f;
                        }
                        if (vibGain > 0.0001f)
                            bumpM += Mathf.Sin((avgPt.x + avgPt.z) * (6.283185f / vibLen)) * vibGain * 0.0035f;
                    }

                    // Pneumatic tyre carcass envelope smoothing: prevents sharp 3D kerb bevel normals from flipping/launching the car
                    if (surf == SurfaceKind.Kerb)
                        avgNrm = Vector3.Slerp(avgNrm, transform.up, 0.72f).normalized;
                    avgNrm = Vector3.RotateTowards(transform.up, avgNrm, 22f * Mathf.Deg2Rad, 0f).normalized;

                    // Exact 1:1 visual-to-physics spatial puddle depth synchronized with Aether_TrackSurface_URP.shader!
                    float waterMm = surf == SurfaceKind.MainAsphalt || surf == SurfaceKind.RunoffAsphalt
                        ? AetherEnvironmentKernel.SampleSpatialPuddleDepthMm(avgPt.x, avgPt.z, trackWetness)
                        : trackWetness * 3.8f;

                    float liveGroove = kernelInitialized ? kernel.EnvState.LiveRubberGroove01 : 0.65f;
                    float liveTrackT = (kernelInitialized && kernel.EnvState.LiveTrackTempC > -10f)
                        ? kernel.EnvState.LiveTrackTempC
                        : trackTemperatureC;

                    sample.HasContact = true;
                    sample.ContactPointWorld = ToKernel(avgPt);
                    sample.SurfaceNormalWorld = ToKernel(avgNrm);
                    sample.HitDistanceM = Mathf.Max(0.02f, bestDist - bumpM);
                    sample.Surface = surf;
                    sample.GripScale = grip * asphaltGrip;
                    sample.RollingDragScale = rollDrag;
                    sample.WaterDepthMm = waterMm;
                    sample.RubberGroove01 = surf == SurfaceKind.MainAsphalt ? liveGroove : 0f;
                    sample.TrackTempC = liveTrackT;

                    if (slot != null)
                    {
                        slot.LastContactWorld = avgPt;
                        slot.LastNormalWorld = avgNrm;
                        slot.LastSurfaceType = legacySurf;
                        slot.LastWaterDepthMm = waterMm;
                    }
                }
                else
                {
                    sample.HasContact = false;
                    sample.Surface = SurfaceKind.Air;
                    if (slot != null) slot.LastSurfaceType = TrackSurfaceType.Air;
                }

                contacts[i] = sample;
            }
            return contacts;
        }

        private void BuildWheelVisualsAndCalibrateMounts()
        {
            int foundCount = 0;
            Vector3[] detectedHubsLocal = new Vector3[4];
            Transform[] cornerWheels = DiscoverAllFourWheelTransforms();

            for (int i = 0; i < 4; i++)
            {
                Transform wheel = cornerWheels[i];
                var slot = new WheelVisualSlot { Visual = wheel, RollAxisLocal = Vector3.right, RollSpinSign = invertWheelSpinVisual ? -1f : 1f };
                if (wheel != null)
                {
                    // Ensure wheel mesh is never static-batched so steer & spin always render live
                    if (wheel.gameObject.isStatic) wheel.gameObject.isStatic = false;
                    foreach (Transform child in wheel.GetComponentsInChildren<Transform>(true))
                        if (child.gameObject.isStatic) child.gameObject.isStatic = false;

                    ComputeExactWheelHubAndAxle(wheel, out Vector3 worldCenter, out Vector3 chassisRollAxis, out float exactRadius);
                    slot.VisualPivot = CreateWheelVisualPivot(wheel, worldCenter);
                    slot.RollAxisLocal = chassisRollAxis;
                    slot.RollSpinSign = (Vector3.Dot(Vector3.right, chassisRollAxis) >= 0f ? 1f : -1f) * (invertWheelSpinVisual ? -1f : 1f);

                    // Bind AC .kn5 non-spinning knuckle (SUSP_LF/RF/LR/RR) if separate from wheel hierarchy
                    Transform knuckle = FindFirstChildByNames(transform, KnuckleNameCandidates[i]);
                    if (knuckle != null && knuckle != wheel && !knuckle.IsChildOf(wheel) && !wheel.IsChildOf(knuckle))
                    {
                        if (knuckle.gameObject.isStatic) knuckle.gameObject.isStatic = false;
                        foreach (Transform kc in knuckle.GetComponentsInChildren<Transform>(true))
                            if (kc.gameObject.isStatic) kc.gameObject.isStatic = false;
                        slot.KnucklePivot = CreateWheelVisualPivot(knuckle, worldCenter);
                        slot.KnuckleHubOffsetLocal = Vector3.zero;
                    }

                    // 1) Detach any non-spinning caliper/brake-duct/upright/aero-cover children out of VisualPivot onto KnucklePivot so calipers NEVER spin!
                    if (slot.VisualPivot != null)
                    {
                        var nonSpinningToDetach = new System.Collections.Generic.List<Transform>();
                        foreach (Transform child in slot.VisualPivot.GetComponentsInChildren<Transform>(true))
                        {
                            if (child == slot.VisualPivot || child == wheel) continue;
                            if (IsNonSpinningWheelPartName(child.name.ToLowerInvariant()))
                                nonSpinningToDetach.Add(child);
                        }
                        if (nonSpinningToDetach.Count > 0)
                        {
                            if (slot.KnucklePivot == null)
                            {
                                GameObject knGo = new GameObject($"{wheel.name}_AetherKnucklePivot");
                                slot.KnucklePivot = knGo.transform;
                                slot.KnucklePivot.SetParent(slot.VisualPivot.parent, false);
                                slot.KnucklePivot.position = worldCenter;
                                slot.KnucklePivot.rotation = transform.rotation;
                                slot.KnucklePivot.localScale = slot.VisualPivot.localScale;
                                slot.KnuckleHubOffsetLocal = Vector3.zero;
                            }
                            foreach (Transform ns in nonSpinningToDetach)
                            {
                                if (ns != null && ns.IsChildOf(slot.VisualPivot))
                                {
                                    ns.gameObject.isStatic = false;
                                    ns.SetParent(slot.KnucklePivot, true);
                                }
                            }
                        }

                        // 2) Gather any detached sibling tyre/rim/disc meshes at this same wheel corner (common on converted AC F1 mods like RB22)
                        foreach (Renderer r in GetComponentsInChildren<Renderer>(true))
                        {
                            if (r == null || r.transform.IsChildOf(slot.VisualPivot)) continue;
                            if (slot.KnucklePivot != null && r.transform.IsChildOf(slot.KnucklePivot)) continue;
                            string rn = r.gameObject.name.ToLowerInvariant();
                            if (IsNonSpinningWheelPartName(rn)) continue;
                            if (!(rn.Contains("tyre") || rn.Contains("tire") || rn.Contains("rim") || rn.Contains("wheel") || rn.Contains("tread") || rn.Contains("sidewall")))
                                continue;
                            float rRadius = 0.5f * (r.bounds.extents.y + r.bounds.extents.z);
                            if (rRadius < 0.14f || rRadius > 0.56f) continue;
                            if (Vector3.Distance(r.bounds.center, worldCenter) <= 0.36f)
                            {
                                r.gameObject.isStatic = false;
                                r.transform.SetParent(slot.VisualPivot, true);
                            }
                        }

                        // Compute the tyre cylinder's exact symmetry axis (captures baked camber/toe!) and exact concentric center
                        ComputeExactWheelHubAndAxle(slot.VisualPivot, out Vector3 meshCenter, out Vector3 trueSymmetryAxis, out float refinedRadius);
                        if (refinedRadius > 0.22f && refinedRadius < 0.55f)
                            exactRadius = refinedRadius;

                        // Trust authored Kunos WHEEL_LF/RF/LR/RR pivot if already concentric (< 1.5cm from tyre center); otherwise snap to exact tyre center
                        if (Vector3.Distance(wheel.position, meshCenter) <= 0.015f)
                            worldCenter = wheel.position;
                        else if (refinedRadius > 0.22f && refinedRadius < 0.55f)
                            worldCenter = meshCenter;

                        chassisRollAxis = trueSymmetryAxis.sqrMagnitude > 0.5f ? trueSymmetryAxis.normalized : Vector3.right;
                        if (Vector3.Dot(chassisRollAxis, Vector3.right) < 0f) chassisRollAxis = -chassisRollAxis;
                        slot.RollAxisLocal = chassisRollAxis;
                        slot.RollSpinSign = invertWheelSpinVisual ? -1f : 1f;

                        if (Vector3.Distance(slot.VisualPivot.position, worldCenter) > 0.0005f)
                        {
                            RecenterPivotPreservingChildren(slot.VisualPivot, worldCenter, transform.rotation);
                            if (slot.KnucklePivot != null)
                                RecenterPivotPreservingChildren(slot.KnucklePivot, worldCenter, transform.rotation);
                        }
                    }

                    Vector3 restHubLocal = transform.InverseTransformPoint(worldCenter);
                    detectedHubsLocal[i] = restHubLocal;
                    foundCount++;
                    config.WheelMountLocalM[i] = ToKernel(restHubLocal + Vector3.up * config.RestSpringLengthM);
                    if (exactRadius > 0.22f && exactRadius < 0.55f)
                    {
                        if (i < 2) config.FrontWheelRadiusM = exactRadius;
                        else config.RearWheelRadiusM = exactRadius;
                    }

                    // Detect AC .kn5 blurred rim vs static rim meshes (hide blurred rim at standstill)
                    var blurList = new System.Collections.Generic.List<Renderer>();
                    var staticRimList = new System.Collections.Generic.List<Renderer>();
                    foreach (Renderer r in wheel.GetComponentsInChildren<Renderer>(true))
                    {
                        string rn = r.gameObject.name.ToLowerInvariant();
                        if (rn.Contains("blur"))
                            blurList.Add(r);
                        else if (rn.Contains("rim") && !rn.Contains("tyre") && !rn.Contains("tire"))
                            staticRimList.Add(r);
                    }
                    if (blurList.Count > 0)
                    {
                        slot.BlurredRimRenderers = blurList.ToArray();
                        slot.StaticRimRenderers = staticRimList.ToArray();
                        slot.UsingBlurredRim = false;
                        for (int b = 0; b < slot.BlurredRimRenderers.Length; b++)
                            slot.BlurredRimRenderers[b].enabled = false;
                    }
                }
                visualSlots[i] = slot;
            }

            Debug.Log($"[AetherVehiclePhysics] Bound {foundCount}/4 wheels: " +
                      $"FL={cornerWheels[0]?.name ?? "MISSING"} (axis={visualSlots[0]?.RollAxisLocal}), " +
                      $"FR={cornerWheels[1]?.name ?? "MISSING"} (axis={visualSlots[1]?.RollAxisLocal}), " +
                      $"RL={cornerWheels[2]?.name ?? "MISSING"}, RR={cornerWheels[3]?.name ?? "MISSING"} | " +
                      $"R_F={config.FrontWheelRadiusM:F3}m, R_R={config.RearWheelRadiusM:F3}m, CoM.Z={config.CenterOfMassLocalM.Z:F3}m");

            // Sync axle Z and track widths with actual visual wheel hubs so static weight balance matches the 3D car 1:1
            if (foundCount == 4)
            {
                float frontZ = 0.5f * (detectedHubsLocal[0].z + detectedHubsLocal[1].z);
                float rearZ = 0.5f * (detectedHubsLocal[2].z + detectedHubsLocal[3].z);
                if (frontZ - rearZ > 1.2f)
                {
                    config.FrontAxleZLocalM = frontZ;
                    config.RearAxleZLocalM = rearZ;
                    config.WheelbaseM = frontZ - rearZ;
                    // Auto-calibrate longitudinal CoM relative to actual 3D wheel hubs (exact 48/52 F1 or 48.5/51.5 GT3 balance on ANY AC FBX!)
                    float targetFrontWeightFrac = config.VehicleClass == VehicleClassKind.Formula2026 ? 0.48f : 0.485f;
                    config.CenterOfMassLocalM = new Vec3(
                        0f,
                        config.VehicleClass == VehicleClassKind.Formula2026 ? 0.255f : 0.36f,
                        Mathf.Lerp(rearZ, frontZ, targetFrontWeightFrac));
                }
                float fTrack = Mathf.Abs(detectedHubsLocal[1].x - detectedHubsLocal[0].x);
                float rTrack = Mathf.Abs(detectedHubsLocal[3].x - detectedHubsLocal[2].x);
                if (fTrack > 0.8f) config.FrontTrackM = fTrack;
                if (rTrack > 0.8f) config.RearTrackM = rTrack;
            }
        }

        private void SnapChassisToTrackSurface()
        {
            if (body == null) return;
            float sumDeltaY = 0f;
            int hitsCount = 0;
            Vector3 down = -transform.up;

            for (int i = 0; i < 4; i++)
            {
                bool isFront = i < 2;
                float radius = isFront ? config.FrontWheelRadiusM : config.RearWheelRadiusM;
                Vector3 mountWorld = transform.TransformPoint(ToUnity(config.WheelMountLocalM[i]));
                Vector3 rayOrigin = mountWorld - down * 1.40f;
                int hits = Physics.RaycastNonAlloc(rayOrigin, down, hitBuffer, 4.0f, effectiveGroundMask, QueryTriggerInteraction.Ignore);
                float closest = float.PositiveInfinity;
                Vector3 bestPt = Vector3.zero;
                for (int h = 0; h < hits; h++)
                {
                    if (hitBuffer[h].collider == null || hitBuffer[h].collider.transform.IsChildOf(transform)) continue;
                    if (hitBuffer[h].distance < closest)
                    {
                        closest = hitBuffer[h].distance;
                        bestPt = hitBuffer[h].point;
                    }
                }
                if (closest < float.PositiveInfinity)
                {
                    // Desired wheel bottom sits at mountWorld.y - RestSpringLengthM - radius == bestPt.y
                    float expectedBottomY = mountWorld.y - config.RestSpringLengthM - radius;
                    float deltaY = bestPt.y - expectedBottomY;
                    if (deltaY > -1.20f && deltaY < 1.20f)
                    {
                        sumDeltaY += deltaY;
                        hitsCount++;
                    }
                }
            }

            if (hitsCount >= 2)
            {
                float avgDeltaY = sumDeltaY / hitsCount;
                Vector3 snapped = transform.position + Vector3.up * avgDeltaY;
                transform.position = snapped;
                body.position = snapped;
                body.linearVelocity = Vector3.zero;
                body.angularVelocity = Vector3.zero;
            }
        }

        private Transform CreateWheelVisualPivot(Transform wheel, Vector3 visualCenter)
        {
            if (wheel.parent != null && wheel.parent.name.EndsWith("_AetherVisualPivot", StringComparison.Ordinal))
                return wheel.parent;

            // Parent directly to car root (this.transform) with unit localScale & identity localRotation
            // so rotated/scaled Blender/AC FBX parents can NEVER induce shear or wobble!
            GameObject go = new GameObject($"{wheel.name}_AetherVisualPivot");
            Transform pivot = go.transform;
            pivot.SetParent(transform, false);
            pivot.localPosition = transform.InverseTransformPoint(visualCenter);
            pivot.localRotation = Quaternion.identity;
            pivot.localScale = Vector3.one;
            wheel.SetParent(pivot, true);
            return pivot;
        }

        private static void RecenterPivotPreservingChildren(Transform pivot, Vector3 newWorldCenter, Quaternion newWorldRot)
        {
            if (pivot == null) return;
            int childCount = pivot.childCount;
            if (childCount == 0)
            {
                pivot.SetPositionAndRotation(newWorldCenter, newWorldRot);
                return;
            }
            Transform parent = pivot.parent;
            Transform[] children = new Transform[childCount];
            for (int i = 0; i < childCount; i++)
                children[i] = pivot.GetChild(i);
            for (int i = 0; i < childCount; i++)
                children[i].SetParent(parent, true);

            pivot.SetPositionAndRotation(newWorldCenter, newWorldRot);

            for (int i = 0; i < childCount; i++)
                children[i].SetParent(pivot, true);
        }

        /// <summary>
        /// Computes the exact concentric center and 3D symmetry axis of the tyre cylinder in chassis-local space.
        /// Captures baked-in F1/GT3 static camber & toe (so spinning a cambered tyre NEVER produces conical wobble!).
        /// Uses 3x3 covariance minimum-eigenvector on readable meshes and smallest-extent local axis on non-readable meshes.
        /// </summary>
        private void ComputeExactWheelHubAndAxle(Transform wheel, out Vector3 worldCenter, out Vector3 chassisRollAxis, out float exactRadius)
        {
            chassisRollAxis = Vector3.right;

            // Isolate the primary symmetric TYRE MeshFilter (strictly ignoring calipers, brake ducts, uprights, blurred rims)
            MeshFilter bestTyreMf = null;
            float bestTyreScore = -1f;
            foreach (MeshFilter cand in wheel.GetComponentsInChildren<MeshFilter>(true))
            {
                if (cand == null || cand.sharedMesh == null) continue;
                string ln = cand.gameObject.name.ToLowerInvariant();
                if (IsNonSpinningWheelPartName(ln) || ln.Contains("blur")) continue;
                Renderer rr = cand.GetComponent<Renderer>();
                float approxR = rr != null
                    ? 0.5f * (rr.bounds.extents.y + rr.bounds.extents.z)
                    : 0.5f * (cand.sharedMesh.bounds.extents.y + cand.sharedMesh.bounds.extents.z);
                if (approxR < 0.16f || approxR > 0.60f) continue;

                float score = approxR * 10f;
                if (ln.Contains("tyre") || ln.Contains("tire")) score += 25f;
                else if (ln.Contains("wheel")) score += 8f;
                else if (ln.Contains("rim")) score += 4f;
                if (score > bestTyreScore)
                {
                    bestTyreScore = score;
                    bestTyreMf = cand;
                }
            }

            if (bestTyreMf != null && bestTyreMf.sharedMesh != null)
            {
                Mesh mesh = bestTyreMf.sharedMesh;
                Transform mfT = bestTyreMf.transform;

                if (mesh.isReadable && mesh.vertexCount >= 24)
                {
                    Vector3[] verts = mesh.vertices;
                    int step = Mathf.Max(1, verts.Length / 2048);

                    // Pass 1: mean center in chassis-local space
                    double sx = 0, sy = 0, sz = 0;
                    int count = 0;
                    for (int i = 0; i < verts.Length; i += step)
                    {
                        Vector3 c = transform.InverseTransformPoint(mfT.TransformPoint(verts[i]));
                        sx += c.x; sy += c.y; sz += c.z;
                        count++;
                    }
                    Vector3 mean = new Vector3((float)(sx / count), (float)(sy / count), (float)(sz / count));

                    // Pass 2: 3x3 symmetric covariance matrix in chassis-local space
                    // A tyre cylinder's smallest-variance principal axis is its exact 3D axle (including baked camber & toe!)
                    double cxx = 0, cxy = 0, cxz = 0, cyy = 0, cyz = 0, czz = 0;
                    for (int i = 0; i < verts.Length; i += step)
                    {
                        Vector3 d = transform.InverseTransformPoint(mfT.TransformPoint(verts[i])) - mean;
                        cxx += d.x * d.x; cxy += d.x * d.y; cxz += d.x * d.z;
                        cyy += d.y * d.y; cyz += d.y * d.z; czz += d.z * d.z;
                    }
                    double invN = 1.0 / count;
                    cxx *= invN; cxy *= invN; cxz *= invN; cyy *= invN; cyz *= invN; czz *= invN;

                    // Power iteration on (maxTrace * I - Cov) converges directly to the minimum-variance eigenvector (the exact tyre axle)
                    double shift = cxx + cyy + czz + 1e-4;
                    double a00 = shift - cxx, a01 = -cxy,        a02 = -cxz;
                    double a11 = shift - cyy, a12 = -cyz;
                    double a22 = shift - czz;

                    double vx = 1.0, vy = 0.0, vz = 0.0;
                    for (int it = 0; it < 16; it++)
                    {
                        double nx = a00 * vx + a01 * vy + a02 * vz;
                        double ny = a01 * vx + a11 * vy + a12 * vz;
                        double nz = a02 * vx + a12 * vy + a22 * vz;
                        double len = Math.Sqrt(nx * nx + ny * ny + nz * nz);
                        if (len > 1e-12) { vx = nx / len; vy = ny / len; vz = nz / len; }
                    }
                    Vector3 axis = new Vector3((float)vx, (float)vy, (float)vz).normalized;
                    if (Vector3.Dot(axis, Vector3.right) < 0f) axis = -axis;
                    // Sanity guard: axle must lie within 18 deg of chassis right
                    if (Vector3.Dot(axis, Vector3.right) > 0.95f)
                        chassisRollAxis = axis;

                    // Pass 3: exact concentric center & radius in the plane orthogonal to chassisRollAxis
                    Vector3 uAxis = Vector3.Cross(chassisRollAxis, Vector3.forward).normalized;
                    if (uAxis.sqrMagnitude < 0.5f) uAxis = Vector3.up;
                    Vector3 vAxis = Vector3.Cross(chassisRollAxis, uAxis).normalized;

                    float minA = float.MaxValue, maxA = float.MinValue;
                    float minU = float.MaxValue, maxU = float.MinValue;
                    float minV = float.MaxValue, maxV = float.MinValue;
                    for (int i = 0; i < verts.Length; i += step)
                    {
                        Vector3 d = transform.InverseTransformPoint(mfT.TransformPoint(verts[i])) - mean;
                        float pa = Vector3.Dot(d, chassisRollAxis);
                        float pu = Vector3.Dot(d, uAxis);
                        float pv = Vector3.Dot(d, vAxis);
                        if (pa < minA) minA = pa; if (pa > maxA) maxA = pa;
                        if (pu < minU) minU = pu; if (pu > maxU) maxU = pu;
                        if (pv < minV) minV = pv; if (pv > maxV) maxV = pv;
                    }
                    Vector3 exactLocal = mean
                        + chassisRollAxis * (0.5f * (minA + maxA))
                        + uAxis * (0.5f * (minU + maxU))
                        + vAxis * (0.5f * (minV + maxV));
                    exactRadius = 0.25f * ((maxU - minU) + (maxV - minV));
                    worldCenter = transform.TransformPoint(exactLocal);
                    return;
                }

                // Non-readable mesh fallback:
                // 1) Exact center from mesh local bounds (yaw-immune)
                Bounds lb = mesh.bounds;
                worldCenter = mfT.TransformPoint(lb.center);
                Vector3 ls = mfT.lossyScale;
                float ex = Mathf.Abs(lb.extents.x * ls.x);
                float ey = Mathf.Abs(lb.extents.y * ls.y);
                float ez = Mathf.Abs(lb.extents.z * ls.z);

                // 2) Smallest-extent local axis IS the tyre's exact tread-width axle (captures any baked camber/toe transform rotation!)
                Vector3 worldAxle = (ex <= ey && ex <= ez) ? mfT.right
                                  : (ey <= ex && ey <= ez) ? mfT.up
                                  : mfT.forward;
                Vector3 localAxle = transform.InverseTransformDirection(worldAxle).normalized;
                if (Vector3.Dot(localAxle, Vector3.right) < 0f) localAxle = -localAxle;
                if (Vector3.Dot(localAxle, Vector3.right) > 0.94f)
                    chassisRollAxis = localAxle;

                // 3) Radius is the mean of the two larger (circular diameter) extents
                float maxExt = Mathf.Max(ex, Mathf.Max(ey, ez));
                float midExt = (ex + ey + ez) - maxExt - Mathf.Min(ex, Mathf.Min(ey, ez));
                exactRadius = 0.5f * (maxExt + midExt);
                return;
            }

            worldCenter = wheel.position;
            exactRadius = 0.3525f;
        }

        private int ComputeEffectiveGroundMask()
        {
            int mask = groundMask.value;
            if (mask == 0) mask = ~0;
            // Always include Default (0) and TrackSurface so legacy scenes never miss the road mesh
            mask |= (1 << 0);
            int trackSurf = LayerMask.NameToLayer("TrackSurface");
            if (trackSurf >= 0) mask |= (1 << trackSurf);
            // Exclude player car layer (ONLY when not Default layer 0 — self-colliders are already ignored per hit!), Ignore Raycast (2), TrackTrigger, and TrackBarrier
            if (gameObject.layer != 0)
                mask &= ~(1 << gameObject.layer);
            mask &= ~(1 << 2);
            int trigLayer = LayerMask.NameToLayer("TrackTrigger");
            if (trigLayer >= 0) mask &= ~(1 << trigLayer);
            int barrierLayer = LayerMask.NameToLayer("TrackBarrier");
            if (barrierLayer >= 0 && barrierLayer != trackSurf && barrierLayer != 0) mask &= ~(1 << barrierLayer);
            return mask;
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        private static bool IsExpectedHiddenCarRenderer(Transform leaf, Transform carRoot, bool hasCockpitHr)
        {
            Transform cur = leaf;
            while (cur != null && cur != carRoot)
            {
                string low = cur.name.Trim().ToLowerInvariant();
                if (low.Contains("collider") || low.Contains("rim_blur") || low.Contains("_blur") ||
                    (hasCockpitHr && low.Contains("cockpit_lr")))
                    return true;
                cur = cur.parent;
            }
            return false;
        }

        private void LogRuntimeSceneIntegrityIfBroken()
        {
            int missingMeshes = 0;
            int brokenMats = 0;
            int disabledBodyRends = 0;
            string sampleIssue = "";
            bool hasCockpitHr = false;
            foreach (Transform t in GetComponentsInChildren<Transform>(true))
            {
                if (t != null && string.Equals(t.name.Trim(), "COCKPIT_HR", System.StringComparison.OrdinalIgnoreCase))
                {
                    hasCockpitHr = true;
                    break;
                }
            }
            foreach (Renderer r in GetComponentsInChildren<Renderer>(true))
            {
                if (r == null || r is ParticleSystemRenderer || r is TrailRenderer) continue;
                bool expectedHidden = IsExpectedHiddenCarRenderer(r.transform, transform, hasCockpitHr);
                if (!r.enabled && !expectedHidden)
                {
                    disabledBodyRends++;
                    if (string.IsNullOrEmpty(sampleIssue)) sampleIssue = $"disabled car renderer '{r.gameObject.name}'";
                }
                MeshFilter mf = r.GetComponent<MeshFilter>();
                if (mf != null && mf.sharedMesh == null)
                {
                    missingMeshes++;
                    if (string.IsNullOrEmpty(sampleIssue)) sampleIssue = $"null car mesh '{r.gameObject.name}'";
                }
                Material[] mats = r.sharedMaterials;
                if (mats != null)
                {
                    for (int m = 0; m < mats.Length; m++)
                    {
                        if (mats[m] == null || mats[m].shader == null || mats[m].shader.name == "Hidden/InternalErrorShader")
                        {
                            brokenMats++;
                            if (string.IsNullOrEmpty(sampleIssue)) sampleIssue = $"broken car material on '{r.gameObject.name}'";
                        }
                    }
                }
            }

            Vector3 probeOrigin = transform.position + Vector3.up * 2.0f;
            bool hitGround = Physics.Raycast(probeOrigin, Vector3.down, out RaycastHit gHit, 8.0f, effectiveGroundMask, QueryTriggerInteraction.Ignore)
                             && !gHit.collider.transform.IsChildOf(transform);

            if (!hitGround || missingMeshes > 0 || brokenMats > 0 || disabledBodyRends > 0 || gameObject.layer == 0)
            {
                Debug.LogWarning(
                    $"[AetherSceneDiag] Scene='{UnityEngine.SceneManagement.SceneManager.GetActiveScene().name}' Car='{gameObject.name}' (layer={LayerMask.LayerToName(gameObject.layer)}/{gameObject.layer}) | " +
                    $"GroundBelow={hitGround}{(hitGround ? $" ({gHit.collider.name} @ {gHit.distance:F2}m)" : " [NO COLLIDER HIT]")} | " +
                    $"CarIssues: missingMeshes={missingMeshes}, brokenMats={brokenMats}, disabledBodyRends={disabledBodyRends}" +
                    (!string.IsNullOrEmpty(sampleIssue) ? $" | First={sampleIssue}" : "") +
                    " | Tip: Run Tools -> Aether Engine -> 6. Repair & Diagnose Active Track Scene.");
            }
        }
#endif

        private static bool IsNonSpinningWheelPartName(string lowerName)
        {
            if (string.IsNullOrEmpty(lowerName)) return false;
            return lowerName.Contains("caliper") || lowerName.Contains("brake_duct") || lowerName.Contains("brakeduct") ||
                   lowerName.Contains("duct") || lowerName.Contains("susp") || lowerName.Contains("wishbone") ||
                   lowerName.Contains("pushrod") || lowerName.Contains("pullrod") || lowerName.Contains("upright") ||
                   lowerName.Contains("knuckle") || lowerName.Contains("steering") || lowerName.Contains("steer") ||
                   lowerName.Contains("pivot") || lowerName.Contains("fender") || lowerName.Contains("deflector") ||
                   lowerName.Contains("winglet") || lowerName.Contains("shield") ||
                   (lowerName.Contains("brake") && !lowerName.Contains("disc") && !lowerName.Contains("rotor"));
        }

        private static float GetMaxSpinningRendererRadius(Transform root)
        {
            if (root == null) return 0f;
            float maxR = 0f;
            foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true))
            {
                if (r == null) continue;
                if (IsNonSpinningWheelPartName(r.gameObject.name.ToLowerInvariant())) continue;
                float rad = 0.5f * (r.bounds.extents.y + r.bounds.extents.z);
                if (rad > maxR) maxR = rad;
            }
            return maxR;
        }

        private Transform[] DiscoverAllFourWheelTransforms()
        {
            Transform[] result = new Transform[4];
            Transform[] all = GetComponentsInChildren<Transform>(true);

            // Pass 1: Canonical name match, requiring a real tyre-sized spinning renderer (radius >= 0.22m, rejecting caliper-only hubs)
            for (int c = 0; c < 4; c++)
            {
                Transform fallbackSmall = null;
                string[] names = WheelNameCandidates[c];
                for (int n = 0; n < names.Length && result[c] == null; n++)
                {
                    for (int i = 0; i < all.Length; i++)
                    {
                        Transform t = all[i];
                        if (t == transform) continue;
                        if (IsNonSpinningWheelPartName(t.name.ToLowerInvariant())) continue;
                        if (string.Equals(t.name.Trim(), names[n], StringComparison.OrdinalIgnoreCase))
                        {
                            float spinR = GetMaxSpinningRendererRadius(t);
                            if (spinR >= 0.22f && spinR <= 0.58f)
                            {
                                result[c] = t;
                                break;
                            }
                            if (fallbackSmall == null && t.GetComponentInChildren<Renderer>(true) != null)
                                fallbackSmall = t;
                        }
                    }
                }
                if (result[c] == null) result[c] = fallbackSmall;
            }

            // Pass 2: Spatial tyre/rim discovery for any corner still missing or stuck on a tiny caliper/hub (< 0.22m)
            for (int c = 0; c < 4; c++)
            {
                if (result[c] != null && GetMaxSpinningRendererRadius(result[c]) >= 0.22f)
                    continue;

                bool wantFront = c < 2;
                bool wantRight = (c == 1 || c == 3);
                Transform bestCandidate = null;
                float bestScore = -1f;

                for (int i = 0; i < all.Length; i++)
                {
                    Transform t = all[i];
                    if (t == transform) continue;
                    string ln = t.name.ToLowerInvariant();
                    if (IsNonSpinningWheelPartName(ln)) continue;
                    if (!(ln.Contains("tyre") || ln.Contains("tire") || ln.Contains("wheel") || ln.Contains("rim")))
                        continue;

                    Renderer r = t.GetComponent<Renderer>();
                    if (r == null) r = t.GetComponentInChildren<Renderer>(true);
                    if (r == null) continue;

                    float spinR = GetMaxSpinningRendererRadius(t);
                    if (spinR < 0.22f || spinR > 0.56f) continue;

                    // Skip if already assigned to another corner
                    bool alreadyUsed = false;
                    for (int oc = 0; oc < 4; oc++)
                        if (oc != c && result[oc] != null && (t == result[oc] || t.IsChildOf(result[oc]))) { alreadyUsed = true; break; }
                    if (alreadyUsed) continue;

                    Vector3 localPos = transform.InverseTransformPoint(r.bounds.center);
                    bool isFront = localPos.z >= 0f;
                    bool isRight = localPos.x >= 0f;
                    if (isFront != wantFront || isRight != wantRight) continue;

                    float score = spinR * 10f;
                    if (ln.Contains("tyre") || ln.Contains("tire")) score += 5f;
                    if (ln.Contains("wheel")) score += 3f;
                    if (score > bestScore)
                    {
                        bestScore = score;
                        bestCandidate = t;
                    }
                }

                if (bestCandidate != null)
                    result[c] = bestCandidate;
            }

            return result;
        }

        private void EnsureChassisCollider()
        {
            BoxCollider bc = GetComponent<BoxCollider>();
            if (bc == null)
            {
                bc = gameObject.AddComponent<BoxCollider>();
                if (config.VehicleClass == VehicleClassKind.Formula2026)
                {
                    bc.center = new Vector3(0f, 0.42f, 0.05f);
                    bc.size = new Vector3(1.55f, 0.60f, 5.10f);
                }
                else
                {
                    float len = Mathf.Clamp(config.WheelbaseM + 1.85f, 4.10f, 5.00f);
                    float wid = Mathf.Clamp(Mathf.Max(config.FrontTrackM, config.RearTrackM) + 0.30f, 1.75f, 2.08f);
                    bc.center = new Vector3(0f, 0.56f, 0.0f);
                    bc.size = new Vector3(wid, 1.05f, len);
                }
            }

            if (runtimeChassisPhysicsMat != null) Destroy(runtimeChassisPhysicsMat);
            runtimeChassisPhysicsMat = new PhysicsMaterial("AetherZeroFrictionChassis")
            {
                dynamicFriction = 0f,
                staticFriction = 0f,
                bounciness = 0.05f,
                frictionCombine = PhysicsMaterialCombine.Minimum,
                bounceCombine = PhysicsMaterialCombine.Minimum
            };
            bc.sharedMaterial = runtimeChassisPhysicsMat;

            // Place zero-friction chassis floor plank 75 mm above actual tyre contact patch:
            // never drags during normal driving, and prevents chassis bottoming through the road on big kerbs
            float minWheelBottomY = float.MaxValue;
            for (int i = 0; i < 4; i++)
            {
                float r = i < 2 ? config.FrontWheelRadiusM : config.RearWheelRadiusM;
                float restHubY = config.WheelMountLocalM[i].Y - config.RestSpringLengthM;
                float bottomY = restHubY - r;
                if (bottomY < minWheelBottomY) minWheelBottomY = bottomY;
            }
            if (minWheelBottomY < 100f)
            {
                float targetBottomY = minWheelBottomY + 0.145f;
                float height = Mathf.Clamp(bc.size.y, 0.42f, 0.65f);
                bc.size = new Vector3(bc.size.x, height, bc.size.z);
                bc.center = new Vector3(bc.center.x, targetBottomY + height * 0.5f, bc.center.z);
            }
        }

        private void UpdateTelemetrySnapshot()
        {
            SimRenderSnapshot s = kernel.CurrSnapshot;
            for (int i = 0; i < 4; i++)
            {
                WheelSimState w = kernel.State.Wheels[i];
                float muEst = w.NormalLoadN > 1f ? Mathf.Sqrt(w.ForceLongN * w.ForceLongN + w.ForceLatN * w.ForceLatN) / w.NormalLoadN : 0f;
                wheelTelemetryBuffer[i] = new WheelTelemetry(
                    w.Grounded,
                    w.NormalLoadN,
                    w.CompressionM,
                    w.NormalLoadN,
                    0f,
                    0f,
                    0f,
                    w.SlipRatioRaw,
                    w.SlipAngleRawRad * Mathf.Rad2Deg,
                    w.ForceLongN,
                    w.ForceLatN,
                    w.SelfAligningTorqueNm,
                    muEst,
                    w.CombinedUtilization,
                    w.DynamicCamberDeg,
                    w.AngularVelRadS,
                    w.TempInnerC,
                    w.TempCenterC,
                    w.TempOuterC,
                    w.TempCarcassC,
                    w.PressureBar,
                    w.Wear01,
                    w.Graining01,
                    w.Blistering01,
                    w.ThermalGripMult,
                    w.BrakeDiscTempC,
                    w.FlatSpot01);
            }

            float lonG = s.AccelLocalMps2.Z / 9.80665f;
            float latG = s.AccelLocalMps2.X / 9.80665f;
            float vertG = (s.AccelLocalMps2.Y / 9.80665f) + 1f;
            float yawRateDegS = kernel.State.AngularVelWorld.Y * Mathf.Rad2Deg;
            float estLaps = s.FuelKg / 1.75f;
            float rearHydFrac = config.MaxRearBrakeTorqueNm > 1f ? Mathf.Clamp01(kernel.State.FilteredRearHydBrakeNm / config.MaxRearBrakeTorqueNm) : 0f;
            float turboBoost = Mathf.Clamp01((s.EngineRpm - config.IdleRpm) / Mathf.Max(1f, config.RedlineRpm - config.IdleRpm)) * Throttle;
            float normFfb = Mathf.Clamp(s.SteeringRackTorqueNm / 18f, -1f, 1f);

            latestTelemetry = new VehicleTelemetrySnapshot(
                smoothedSpeedKph,
                s.EngineRpm,
                s.Gear,
                s.Gear == -1,
                Throttle,
                Brake,
                Steering,
                lonG,
                latG,
                vertG,
                yawRateDegS,
                AeroMode,
                s.ActiveAeroBlend01,
                s.TotalDownforceN,
                kernel.State.DownforceFrontN,
                kernel.State.DownforceRearN,
                s.TotalDragN,
                s.AeroBalanceFrontPct,
                s.FrontRideHeightMm,
                s.RearRideHeightMm,
                kernel.State.PitchDeg,
                kernel.State.RollDeg,
                s.IsAeroStalled,
                s.IcePowerKw,
                s.MgukPowerKw,
                s.BatterySoc01,
                s.ManualOverrideActive,
                config.BrakeBiasFront01 * 100f,
                rearHydFrac,
                0f,
                tractionControlMode,
                s.TcIntervention01,
                ersDeployMode,
                s.SteeringRackTorqueNm,
                pitLimiterActive,
                turboBoost,
                steeringWheelVisualAngle,
                1f - kernel.State.ClutchEngagement01,
                normFfb,
                s.FuelKg,
                config.MaxFuelKg,
                estLaps,
                config.RedlineRpm,
                activeCompound,
                s.IsClipping,
                s.IsClipping && s.SpeedMps > 75f);
        }

        private SurfaceKind ClassifySurface(Collider col, out float grip, out float rollDrag, out TrackSurfaceType legacy)
        {
            if (col == null)
            {
                grip = 1f; rollDrag = 1f; legacy = TrackSurfaceType.MainAsphalt; return SurfaceKind.MainAsphalt;
            }
            if (surfaceClassificationCache.TryGetValue(col, out var cached))
            {
                grip = cached.grip;
                rollDrag = cached.rollDrag;
                legacy = cached.legacy;
                return cached.surf;
            }

            string objName = col.gameObject.name ?? string.Empty;
            string tagName = col.gameObject.tag ?? string.Empty;
            string parentName = col.transform.parent != null ? (col.transform.parent.name ?? string.Empty) : string.Empty;
            string physMatName = col.sharedMaterial != null ? (col.sharedMaterial.name ?? string.Empty) : string.Empty;
            string rendMatName = string.Empty;
            Renderer r = col.GetComponent<Renderer>();
            if (r != null && r.sharedMaterial != null)
                rendMatName = r.sharedMaterial.name ?? string.Empty;

            SurfaceKind surf = ClassifySurfaceTokens(objName, tagName, parentName, physMatName, rendMatName,
                out grip, out rollDrag, out legacy);
            surfaceClassificationCache[col] = (surf, grip, rollDrag, legacy);
            return surf;
        }

        private static bool AnyContainsToken(string a, string b, string c, string d, string e, params string[] tokens)
        {
            for (int i = 0; i < tokens.Length; i++)
            {
                string tok = tokens[i];
                if (a.IndexOf(tok, StringComparison.OrdinalIgnoreCase) >= 0 ||
                    b.IndexOf(tok, StringComparison.OrdinalIgnoreCase) >= 0 ||
                    c.IndexOf(tok, StringComparison.OrdinalIgnoreCase) >= 0 ||
                    d.IndexOf(tok, StringComparison.OrdinalIgnoreCase) >= 0 ||
                    e.IndexOf(tok, StringComparison.OrdinalIgnoreCase) >= 0)
                    return true;
            }
            return false;
        }

        private static SurfaceKind ClassifySurfaceTokens(
            string objName, string tagName, string parentName, string physMatName, string rendMatName,
            out float grip, out float rollDrag, out TrackSurfaceType legacy)
        {
            if (AnyContainsToken(objName, tagName, parentName, physMatName, rendMatName,
                "gravel", "sand", "trap"))
            {
                grip = 0.46f; rollDrag = 6.8f; legacy = TrackSurfaceType.FrictionAsphaltGrass; return SurfaceKind.Gravel;
            }
            if (AnyContainsToken(objName, tagName, parentName, physMatName, rendMatName,
                "friction_asphalt", "friction asphalt", "grass", "verge", "meadow", "turf", "lawn"))
            {
                grip = 0.62f; rollDrag = 3.8f; legacy = TrackSurfaceType.FrictionAsphaltGrass; return SurfaceKind.Grass;
            }
            if (AnyContainsToken(objName, tagName, parentName, physMatName, rendMatName,
                "astro"))
            {
                grip = 0.72f; rollDrag = 2.4f; legacy = TrackSurfaceType.FrictionAsphaltGrass; return SurfaceKind.Astroturf;
            }
            if (AnyContainsToken(objName, tagName, parentName, physMatName, rendMatName,
                "kerb", "curb", "rumble"))
            {
                grip = 0.88f; rollDrag = 1.15f; legacy = TrackSurfaceType.Kerb; return SurfaceKind.Kerb;
            }
            if (AnyContainsToken(objName, tagName, parentName, physMatName, rendMatName,
                "runoff"))
            {
                grip = 0.86f; rollDrag = 1.6f; legacy = TrackSurfaceType.RunoffAsphalt; return SurfaceKind.RunoffAsphalt;
            }
            grip = 1f; rollDrag = 1f; legacy = TrackSurfaceType.MainAsphalt; return SurfaceKind.MainAsphalt;
        }

        private static CompoundKind MapCompound(PirelliCompound2026 c) => c switch
        {
            PirelliCompound2026.C1Hard => CompoundKind.C1Hard,
            PirelliCompound2026.C2MediumHard => CompoundKind.C2HardMid,
            PirelliCompound2026.C4MediumSoft => CompoundKind.C4Soft,
            PirelliCompound2026.C5Soft => CompoundKind.C5HyperSoft,
            PirelliCompound2026.Intermediate => CompoundKind.Intermediate,
            PirelliCompound2026.FullWet => CompoundKind.FullWet,
            _ => CompoundKind.C3Medium
        };

        private static ErsModeKind MapErsMode(ErsDeployMode m) => m switch
        {
            ErsDeployMode.Harvest => ErsModeKind.Harvest,
            ErsDeployMode.Attack => ErsModeKind.Hotlap,
            ErsDeployMode.Quali => ErsModeKind.Hotlap,
            ErsDeployMode.Overtake => ErsModeKind.Overtake,
            _ => ErsModeKind.Balanced
        };

        private CarConfig2026 CreateActiveProfileConfig()
        {
            CarConfig2026 cfg = physicsProfile switch
            {
                VehiclePhysicsProfile.Gt3_MidEngine => AetherGt3Factory.CreateGt3MidEngine(),
                VehiclePhysicsProfile.Gt3_FrontMid => AetherGt3Factory.CreateGt3FrontMid(),
                VehiclePhysicsProfile.Gt3_RearEngine => AetherGt3Factory.CreateGt3RearEngine(),
                _ => CarConfig2026.CreateW17Stock()
            };
            cfg.HandlingAssist = MapHandlingAssist(activeHandlingTier);
            return cfg;
        }

        public void SetVehiclePhysicsProfile(VehiclePhysicsProfile profile)
        {
            physicsProfile = profile;
            config = CreateActiveProfileConfig();
            if (body != null) body.mass = config.DryMassKg;
            if (kernelInitialized) RefreshPhysicsConfigurationSnapshot();
        }

        private void RefreshPhysicsConfigurationSnapshot()
        {
            if (!kernelInitialized)
                return;
            kernel.Config = config;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            physicsConfigurationRevision++;
            physicsConfigurationSnapshotJson = JsonUtility.ToJson(config, false);
#endif
        }

        private static KernelHandlingAssistMode MapHandlingAssist(HandlingPresetTier tier) => tier switch
        {
            HandlingPresetTier.HardcoreSim => KernelHandlingAssistMode.SimRaw,
            HandlingPresetTier.MobileForgiving => KernelHandlingAssistMode.MobileForgiving,
            _ => KernelHandlingAssistMode.CodemastersEdge
        };

        private static TcModeKind MapTcMode(TractionControlMode m) => m switch
        {
            TractionControlMode.Off => TcModeKind.Off,
            TractionControlMode.Full => TcModeKind.High,
            _ => TcModeKind.Medium
        };

        private static Transform FindFirstChildByNames(Transform root, string[] names)
        {
            if (root == null || names == null) return null;
            Transform[] all = root.GetComponentsInChildren<Transform>(true);
            for (int n = 0; n < names.Length; n++)
            {
                for (int i = 0; i < all.Length; i++)
                {
                    if (string.Equals(all[i].name.Trim(), names[n], StringComparison.OrdinalIgnoreCase))
                        return all[i];
                }
            }
            return null;
        }

        private static Vec3 ToKernel(Vector3 v) => new Vec3(v.x, v.y, v.z);
        private static Vector3 ToUnity(Vec3 v) => new Vector3(v.X, v.Y, v.Z);
        private static Quat ToKernel(Quaternion q) => new Quat(q.x, q.y, q.z, q.w);
    }
}
