using System;
using UnityEngine;

namespace Aether.Driving
{
    public enum HandlingPresetTier
    {
        MobileForgiving = 0,
        F1GameBalanced = 1,
        HardcoreSim = 2
    }

    /// <summary>
    /// Modular ScriptableObject vehicle & handling setup profile for the 2026 Mercedes W17.
    /// Allows 1-click swapping between MobileForgiving, F1GameBalanced, and HardcoreSim
    /// in the Unity Inspector or at runtime without duplicating car prefabs.
    /// </summary>
    [CreateAssetMenu(fileName = "W17_VehicleProfile", menuName = "Synthonic/W17 F1/Vehicle Profile", order = 1)]
    public sealed class W17VehicleProfile : ScriptableObject
    {
        [Header("Preset Identity")]
        public string profileName = "W17 2026 — Mobile Forgiving";
        public HandlingPresetTier presetTier = HandlingPresetTier.MobileForgiving;

        [Header("Chassis & Mass (SI)")]
        [Min(400f)] public float dryMassKg = 768f;
        public Vector3 centerOfMassLocalM = new Vector3(0f, 0.255f, -0.01f);
        public Vector3 fuelCellLocalM = new Vector3(0f, 0.28f, -0.34f);
        public bool enableDynamicFuelMassAndCom = true;
        [Min(1f)] public float startingFuelKg = 55f;

        [Header("Suspension & Mechanical Balance")]
        [Min(10000f)] public float frontSpringRateNPerM = 138000f;
        [Min(10000f)] public float rearSpringRateNPerM = 136000f;
        [Min(0f)] public float frontHeaveSpringRateNPerM = 195000f;
        [Min(0f)] public float rearHeaveSpringRateNPerM = 210000f;
        [Min(0f)] public float frontAntiRollRateNPerM = 64000f;
        [Min(0f)] public float rearAntiRollRateNPerM = 15000f;

        [Header("2026 Active Aero Map (Z-Mode Corner / X-Mode Straight)")]
        public bool autoActiveAeroOnStraights = true;
        [Min(0f)] public float zModeFrontWingClA = 1.14f;
        [Min(0f)] public float zModeFloorClA = 1.64f;
        [Min(0f)] public float zModeRearWingClA = 1.46f;
        [Min(0f)] public float zModeDragCdA = 0.89f;
        [Min(0f)] public float xModeFrontWingClA = 0.56f;
        [Min(0f)] public float xModeFloorClA = 1.64f; // Venturi floor remains sealed in X-mode (front & rear flaps open)
        [Min(0f)] public float xModeRearWingClA = 0.58f;
        [Min(0f)] public float xModeDragCdA = 0.47f;

        [Header("2026 50/50 Powertrain, E-Diff & Brakes")]
        public ErsDeployMode defaultErsMode = ErsDeployMode.Balanced;
        public bool enforceFia50KphMgukLaunchRule = false;
        public bool enforceStrictPerLapErsLockout = false;
        [Min(0f)] public float diffPreloadNm = 50f;
        [Range(0f, 1f)] public float diffPowerLockRatio = 0.58f;
        [Range(0f, 1f)] public float diffCoastLockRatio = 0.24f;
        [Min(1000f)] public float totalBrakeTorqueNm = 7600f;
        [Range(46f, 66f)] public float baseBrakeBiasFrontPercent = 54.0f;

        [Header("2026 Pirelli Slicks & Compound")]
        public PirelliCompound2026 compound = PirelliCompound2026.C3Medium;
        public bool startWithTyreBlankets = true;
        public float blanketTemperatureC = 82f;

        [Header("Forgiving Driver Envelope & Steering")]
        public TractionControlMode tractionControl = TractionControlMode.Medium;
        [Range(0.05f, 0.35f)] public float tcMediumTargetSlip = 0.11f;
        [Range(0.14f, 0.70f)] public float tcMediumCutSlip = 0.24f;
        [Range(0f, 1f)] public float tcMediumCutStrength = 0.68f;
        public bool absEnabled = true;
        [Range(0.06f, 0.35f)] public float absLockSlipThreshold = 0.17f;
        [Range(0f, 1f)] public float simcadeYawStabilization = 0.42f;
        [Range(0f, 1f)] public float simcadeCounterSteerAssist = 0.34f;
        [Range(0f, 1f)] public float simcadeUndersteerProtection = 0.0f;
        [Range(1.0f, 2.0f)] public float throttlePedalMapExpo = 1.32f;
        [Range(5f, 32f)] public float maximumRoadWheelAngleDegrees = 28.0f;
        [Range(4f, 22f)] public float highSpeedRoadWheelAngleDegrees = 7.5f;
        [Range(90f, 270f)] public float steeringWheelLockAngleDegrees = 180f;

        public void PopulatePreset(HandlingPresetTier tier)
        {
            presetTier = tier;
            compound = PirelliCompound2026.C3Medium;
            startWithTyreBlankets = true;
            blanketTemperatureC = 82f;
            autoActiveAeroOnStraights = true;
            defaultErsMode = ErsDeployMode.Balanced;

            switch (tier)
            {
                case HandlingPresetTier.MobileForgiving:
                    profileName = "W17 2026 — Mobile Forgiving (AC/iRacing Core)";
                    tractionControl = TractionControlMode.Medium;
                    tcMediumTargetSlip = 0.08f;
                    tcMediumCutSlip = 0.18f;
                    tcMediumCutStrength = 0.85f;
                    absEnabled = true;
                    absLockSlipThreshold = 0.17f;
                    simcadeYawStabilization = 0.58f;
                    simcadeCounterSteerAssist = 0.48f;
                    simcadeUndersteerProtection = 0.0f;
                    throttlePedalMapExpo = 1.28f;
                    maximumRoadWheelAngleDegrees = 24.5f;
                    highSpeedRoadWheelAngleDegrees = 7.2f;
                    enforceFia50KphMgukLaunchRule = false;
                    enforceStrictPerLapErsLockout = false;
                    break;

                case HandlingPresetTier.F1GameBalanced:
                    profileName = "W17 2026 — F1 Game Balanced";
                    tractionControl = TractionControlMode.Medium;
                    tcMediumTargetSlip = 0.10f;
                    tcMediumCutSlip = 0.21f;
                    tcMediumCutStrength = 0.72f;
                    absEnabled = true;
                    absLockSlipThreshold = 0.19f;
                    simcadeYawStabilization = 0.42f;
                    simcadeCounterSteerAssist = 0.34f;
                    simcadeUndersteerProtection = 0.0f;
                    throttlePedalMapExpo = 1.22f;
                    maximumRoadWheelAngleDegrees = 28.0f;
                    highSpeedRoadWheelAngleDegrees = 8.2f;
                    enforceFia50KphMgukLaunchRule = true;
                    enforceStrictPerLapErsLockout = false;
                    break;

                case HandlingPresetTier.HardcoreSim:
                    profileName = "W17 2026 — Hardcore iRacing / AC Sim";
                    tractionControl = TractionControlMode.Off;
                    absEnabled = false;
                    simcadeYawStabilization = 0.0f;
                    simcadeCounterSteerAssist = 0.0f;
                    simcadeUndersteerProtection = 0.0f;
                    throttlePedalMapExpo = 1.0f;
                    maximumRoadWheelAngleDegrees = 28.0f;
                    highSpeedRoadWheelAngleDegrees = 9.5f;
                    blanketTemperatureC = 70f;
                    enforceFia50KphMgukLaunchRule = true;
                    enforceStrictPerLapErsLockout = true;
                    break;
            }
        }
    }
}
