using System;
using UnityEngine;

namespace Aether.Driving
{
    public enum PirelliCompound2026
    {
        C1Hard = 0,
        C2MediumHard = 1,
        C3Medium = 2,
        C4MediumSoft = 3,
        C5Soft = 4,
        Intermediate = 5,
        FullWet = 6
    }

    [Serializable]
    public struct TireThermalParameters
    {
        [Header("Operating Windows (C)")]
        [Min(1f)] public float OptimalTreadTemperatureC;
        [Min(1f)] public float OptimalCarcassTemperatureC;
        [Min(1f)] public float WorkingPlateauHalfWidthC;
        [Min(1f)] public float ColdHalfWidthC;
        [Min(1f)] public float HotHalfWidthC;
        [Min(1f)] public float BlisterThresholdC;
        [Min(1f)] public float GrainingThresholdC;

        [Header("Pressure & Contact Patch (Bar)")]
        [Min(0.5f)] public float ColdPressureBar;
        [Min(0.5f)] public float OptimalHotPressureBar;
        [Min(0.05f)] public float PressureSensitivity;
        [Min(1f)] public float ReferenceLoadN;

        [Header("Heat Generation & Capacities (SI)")]
        [Range(0.1f, 0.95f)] public float SlipHeatToTreadFraction;
        [Min(1f)] public float TreadZoneHeatCapacityJPerC;
        [Min(1f)] public float CarcassHeatCapacityJPerC;
        [Min(1f)] public float GasHeatCapacityJPerC;
        [Min(0f)] public float CarcassHysteresisFactor;
        [Range(0f, 0.2f)] public float BrakeToCarcassHeatFraction;
        [Min(0f)] public float BrakeRimRadiantCoeffWPerC;

        [Header("Thermal Exchange Rates (1/s)")]
        [Min(0.01f)] public float TreadToCarcassTimeConstantS;
        [Min(0f)] public float LateralTreadConductionPerS;
        [Min(0f)] public float CarcassToGasRatePerS;
        [Min(0f)] public float TrackExchangeRatePerS;
        [Min(0f)] public float AirCoolingBasePerS;
        [Min(0f)] public float AirCoolingSpeedPerSPerMps;

        [Header("Wear, Graining, Blistering & Flat-Spotting")]
        [Min(1f)] public float WearEnergyPerFullWearJ;
        [Min(0f)] public float GrainingBuildRate;
        [Min(0f)] public float GrainingCleanRate;
        [Min(0f)] public float BlisteringRatePerS;
        [Min(0f)] public float FlatSpotBuildRatePerS;
        [Range(0f, 1f)] public float MinimumColdGrip;
        [Range(0f, 1f)] public float MinimumOverheatGrip;
        [Range(0f, 1f)] public float MinimumWearGrip;
        [Range(0f, 0.5f)] public float MaxGrainingGripPenalty;
        [Range(0f, 0.5f)] public float MaxBlisteringGripPenalty;
        [Range(0f, 0.35f)] public float MaxFlatSpotGripPenalty;

        public float OptimalMinTempC => OptimalTreadTemperatureC - WorkingPlateauHalfWidthC;
        public float OptimalMaxTempC => OptimalTreadTemperatureC + WorkingPlateauHalfWidthC;

        public float MinimumTemperatureGrip
        {
            get => Mathf.Min(MinimumColdGrip, MinimumOverheatGrip);
            set
            {
                MinimumColdGrip = value;
                MinimumOverheatGrip = value;
            }
        }

        public float TemperatureHalfWidthC
        {
            get => (ColdHalfWidthC + HotHalfWidthC) * 0.5f;
            set
            {
                ColdHalfWidthC = value;
                HotHalfWidthC = value;
            }
        }

        public float TreadHeatCapacityJPerC
        {
            get => TreadZoneHeatCapacityJPerC;
            set => TreadZoneHeatCapacityJPerC = value;
        }

        public static TireThermalParameters Baseline => Front2026C3;

        public static string GetCompoundShortName(PirelliCompound2026 compound)
        {
            return compound switch
            {
                PirelliCompound2026.C1Hard => "C1 HARD",
                PirelliCompound2026.C2MediumHard => "C2 MED-HARD",
                PirelliCompound2026.C3Medium => "C3 MEDIUM",
                PirelliCompound2026.C4MediumSoft => "C4 MED-SOFT",
                PirelliCompound2026.C5Soft => "C5 SOFT",
                PirelliCompound2026.Intermediate => "INTERMEDIATE",
                PirelliCompound2026.FullWet => "FULL WET",
                _ => "C3 MEDIUM"
            };
        }

        public static TireThermalParameters GetPreset(PirelliCompound2026 compound, bool isFront)
        {
            return compound switch
            {
                PirelliCompound2026.C1Hard => isFront ? Front2026C1 : Rear2026C1,
                PirelliCompound2026.C2MediumHard => isFront ? Front2026C2 : Rear2026C2,
                PirelliCompound2026.C3Medium => isFront ? Front2026C3 : Rear2026C3,
                PirelliCompound2026.C4MediumSoft => isFront ? Front2026C4 : Rear2026C4,
                PirelliCompound2026.C5Soft => isFront ? Front2026C5 : Rear2026C5,
                PirelliCompound2026.Intermediate => isFront ? Front2026Intermediate : Rear2026Intermediate,
                PirelliCompound2026.FullWet => isFront ? Front2026FullWet : Rear2026FullWet,
                _ => isFront ? Front2026C3 : Rear2026C3
            };
        }

        public static TireThermalParameters Front2026C1 => CreateFrontPreset(
            optimalTreadC: 106f, optimalCarcassC: 95f, plateauHalfW: 12f,
            blisterC: 142f, grainingC: 72f, wearEnergyJ: 245000000f,
            minCold: 0.80f, minHot: 0.78f);

        public static TireThermalParameters Front2026C2 => CreateFrontPreset(
            optimalTreadC: 101f, optimalCarcassC: 91f, plateauHalfW: 11.5f,
            blisterC: 138f, grainingC: 68f, wearEnergyJ: 215000000f,
            minCold: 0.81f, minHot: 0.78f);

        public static TireThermalParameters Front2026C3 => CreateFrontPreset(
            optimalTreadC: 96f, optimalCarcassC: 87f, plateauHalfW: 11.5f,
            blisterC: 133f, grainingC: 64f, wearEnergyJ: 190000000f,
            minCold: 0.82f, minHot: 0.78f);

        public static TireThermalParameters Front2026C4 => CreateFrontPreset(
            optimalTreadC: 92f, optimalCarcassC: 83f, plateauHalfW: 10.5f,
            blisterC: 127f, grainingC: 60f, wearEnergyJ: 152000000f,
            minCold: 0.84f, minHot: 0.76f);

        public static TireThermalParameters Front2026C5 => CreateFrontPreset(
            optimalTreadC: 88f, optimalCarcassC: 80f, plateauHalfW: 10.0f,
            blisterC: 122f, grainingC: 56f, wearEnergyJ: 122000000f,
            minCold: 0.85f, minHot: 0.74f);

        public static TireThermalParameters Rear2026C1 => CreateRearPreset(
            optimalTreadC: 108f, optimalCarcassC: 97f, plateauHalfW: 12f,
            blisterC: 145f, grainingC: 72f, wearEnergyJ: 285000000f,
            minCold: 0.81f, minHot: 0.78f);

        public static TireThermalParameters Rear2026C2 => CreateRearPreset(
            optimalTreadC: 103f, optimalCarcassC: 93f, plateauHalfW: 11.5f,
            blisterC: 140f, grainingC: 68f, wearEnergyJ: 250000000f,
            minCold: 0.82f, minHot: 0.78f);

        public static TireThermalParameters Rear2026C3 => CreateRearPreset(
            optimalTreadC: 98f, optimalCarcassC: 89f, plateauHalfW: 11.5f,
            blisterC: 135f, grainingC: 64f, wearEnergyJ: 220000000f,
            minCold: 0.83f, minHot: 0.78f);

        public static TireThermalParameters Rear2026C4 => CreateRearPreset(
            optimalTreadC: 94f, optimalCarcassC: 85f, plateauHalfW: 10.5f,
            blisterC: 129f, grainingC: 60f, wearEnergyJ: 176000000f,
            minCold: 0.84f, minHot: 0.76f);

        public static TireThermalParameters Rear2026C5 => CreateRearPreset(
            optimalTreadC: 90f, optimalCarcassC: 81f, plateauHalfW: 10.0f,
            blisterC: 124f, grainingC: 56f, wearEnergyJ: 142000000f,
            minCold: 0.85f, minHot: 0.74f);

        public static TireThermalParameters Front2026Intermediate => CreateFrontPreset(
            optimalTreadC: 72f, optimalCarcassC: 66f, plateauHalfW: 12.0f,
            blisterC: 108f, grainingC: 40f, wearEnergyJ: 175000000f,
            minCold: 0.86f, minHot: 0.72f);

        public static TireThermalParameters Rear2026Intermediate => CreateRearPreset(
            optimalTreadC: 74f, optimalCarcassC: 68f, plateauHalfW: 12.0f,
            blisterC: 110f, grainingC: 40f, wearEnergyJ: 195000000f,
            minCold: 0.86f, minHot: 0.72f);

        public static TireThermalParameters Front2026FullWet => CreateFrontPreset(
            optimalTreadC: 58f, optimalCarcassC: 52f, plateauHalfW: 13.0f,
            blisterC: 94f, grainingC: 28f, wearEnergyJ: 160000000f,
            minCold: 0.88f, minHot: 0.68f);

        public static TireThermalParameters Rear2026FullWet => CreateRearPreset(
            optimalTreadC: 60f, optimalCarcassC: 54f, plateauHalfW: 13.0f,
            blisterC: 96f, grainingC: 28f, wearEnergyJ: 180000000f,
            minCold: 0.88f, minHot: 0.68f);

        /// <summary>
        /// FIA 2026 tread water evacuation capacity in liters/second at 300 km/h.
        /// Slicks (~4.5 L/s) aquaplane severely in standing water; Intermediates (~34 L/s)
        /// handle damp/light rain; Full Wets (~85 L/s) cut through deep puddles.
        /// </summary>
        public static float GetWaterEvacuationLitersPerSec(PirelliCompound2026 compound)
        {
            return compound switch
            {
                PirelliCompound2026.Intermediate => 34.0f,
                PirelliCompound2026.FullWet => 85.0f,
                _ => 4.5f
            };
        }

        private static TireThermalParameters CreateFrontPreset(
            float optimalTreadC,
            float optimalCarcassC,
            float plateauHalfW,
            float blisterC,
            float grainingC,
            float wearEnergyJ,
            float minCold,
            float minHot)
        {
            return new TireThermalParameters
            {
                OptimalTreadTemperatureC = optimalTreadC,
                OptimalCarcassTemperatureC = optimalCarcassC,
                WorkingPlateauHalfWidthC = plateauHalfW,
                ColdHalfWidthC = 32f,
                HotHalfWidthC = 23f,
                BlisterThresholdC = blisterC,
                GrainingThresholdC = grainingC,
                ColdPressureBar = 1.56f,
                OptimalHotPressureBar = 1.84f,
                PressureSensitivity = 0.56f,
                ReferenceLoadN = 3600f,
                SlipHeatToTreadFraction = 0.78f,
                TreadZoneHeatCapacityJPerC = 235f,
                CarcassHeatCapacityJPerC = 4200f,
                GasHeatCapacityJPerC = 900f,
                CarcassHysteresisFactor = 0.0025f,
                BrakeToCarcassHeatFraction = 0.015f,
                BrakeRimRadiantCoeffWPerC = 0.38f,
                TreadToCarcassTimeConstantS = 8.8f,
                LateralTreadConductionPerS = 0.16f,
                CarcassToGasRatePerS = 0.068f,
                TrackExchangeRatePerS = 0.088f,
                AirCoolingBasePerS = 0.014f,
                AirCoolingSpeedPerSPerMps = 0.00090f,
                WearEnergyPerFullWearJ = wearEnergyJ,
                GrainingBuildRate = 0.0000028f,
                GrainingCleanRate = 0.024f,
                BlisteringRatePerS = 0.0032f,
                FlatSpotBuildRatePerS = 0.12f,
                MinimumColdGrip = minCold,
                MinimumOverheatGrip = minHot,
                MinimumWearGrip = 0.75f,
                MaxGrainingGripPenalty = 0.11f,
                MaxBlisteringGripPenalty = 0.16f,
                MaxFlatSpotGripPenalty = 0.09f
            };
        }

        private static TireThermalParameters CreateRearPreset(
            float optimalTreadC,
            float optimalCarcassC,
            float plateauHalfW,
            float blisterC,
            float grainingC,
            float wearEnergyJ,
            float minCold,
            float minHot)
        {
            return new TireThermalParameters
            {
                OptimalTreadTemperatureC = optimalTreadC,
                OptimalCarcassTemperatureC = optimalCarcassC,
                WorkingPlateauHalfWidthC = plateauHalfW,
                ColdHalfWidthC = 34f,
                HotHalfWidthC = 24f,
                BlisterThresholdC = blisterC,
                GrainingThresholdC = grainingC,
                ColdPressureBar = 1.40f,
                OptimalHotPressureBar = 1.66f,
                PressureSensitivity = 0.52f,
                ReferenceLoadN = 4100f,
                SlipHeatToTreadFraction = 0.76f,
                TreadZoneHeatCapacityJPerC = 315f,
                CarcassHeatCapacityJPerC = 5300f,
                GasHeatCapacityJPerC = 1180f,
                CarcassHysteresisFactor = 0.0023f,
                BrakeToCarcassHeatFraction = 0.010f,
                BrakeRimRadiantCoeffWPerC = 0.28f,
                TreadToCarcassTimeConstantS = 10.2f,
                LateralTreadConductionPerS = 0.14f,
                CarcassToGasRatePerS = 0.058f,
                TrackExchangeRatePerS = 0.082f,
                AirCoolingBasePerS = 0.013f,
                AirCoolingSpeedPerSPerMps = 0.00084f,
                WearEnergyPerFullWearJ = wearEnergyJ,
                GrainingBuildRate = 0.0000024f,
                GrainingCleanRate = 0.022f,
                BlisteringRatePerS = 0.0030f,
                FlatSpotBuildRatePerS = 0.10f,
                MinimumColdGrip = minCold,
                MinimumOverheatGrip = minHot,
                MinimumWearGrip = 0.73f,
                MaxGrainingGripPenalty = 0.10f,
                MaxBlisteringGripPenalty = 0.18f,
                MaxFlatSpotGripPenalty = 0.08f
            };
        }

        public bool IsValid =>
            IsFinite(OptimalTreadTemperatureC) && OptimalTreadTemperatureC > 0f &&
            IsFinite(OptimalCarcassTemperatureC) && OptimalCarcassTemperatureC > 0f &&
            IsFinite(WorkingPlateauHalfWidthC) && WorkingPlateauHalfWidthC >= 0f &&
            IsFinite(ColdHalfWidthC) && ColdHalfWidthC > 0f &&
            IsFinite(HotHalfWidthC) && HotHalfWidthC > 0f &&
            IsFinite(BlisterThresholdC) && BlisterThresholdC > OptimalTreadTemperatureC &&
            IsFinite(GrainingThresholdC) && GrainingThresholdC >= 0f &&
            IsFinite(ColdPressureBar) && ColdPressureBar > 0.2f &&
            IsFinite(OptimalHotPressureBar) && OptimalHotPressureBar > 0.2f &&
            IsFinite(PressureSensitivity) && PressureSensitivity >= 0f &&
            IsFinite(ReferenceLoadN) && ReferenceLoadN > 0f &&
            IsFinite(SlipHeatToTreadFraction) && SlipHeatToTreadFraction >= 0.1f && SlipHeatToTreadFraction <= 0.95f &&
            IsFinite(TreadZoneHeatCapacityJPerC) && TreadZoneHeatCapacityJPerC > 0f &&
            IsFinite(CarcassHeatCapacityJPerC) && CarcassHeatCapacityJPerC > 0f &&
            IsFinite(GasHeatCapacityJPerC) && GasHeatCapacityJPerC > 0f &&
            IsFinite(TreadToCarcassTimeConstantS) && TreadToCarcassTimeConstantS > 0f &&
            IsFinite(WearEnergyPerFullWearJ) && WearEnergyPerFullWearJ > 0f;

        private static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
    }

    [Serializable]
    public struct TireThermalState
    {
        public float InnerTreadC;
        public float CenterTreadC;
        public float OuterTreadC;
        public float CarcassC;
        public float GasTemperatureC;
        public float PressureBar;
        [Range(0f, 1f)] public float WearFraction;
        [Range(0f, 1f)] public float GrainingFraction;
        [Range(0f, 1f)] public float BlisteringFraction;
        [Range(0f, 1f)] public float FlatSpotFraction;
        public float LastInnerWeight;
        public float LastCenterWeight;
        public float LastOuterWeight;

        public float AverageTreadTemperatureC => (InnerTreadC + CenterTreadC + OuterTreadC) * 0.33333334f;

        public static TireThermalState Cold(float temperatureC, float coldPressureBar = 1.48f)
        {
            return new TireThermalState
            {
                InnerTreadC = temperatureC,
                CenterTreadC = temperatureC,
                OuterTreadC = temperatureC,
                CarcassC = temperatureC,
                GasTemperatureC = temperatureC,
                PressureBar = coldPressureBar,
                WearFraction = 0f,
                GrainingFraction = 0f,
                BlisteringFraction = 0f,
                FlatSpotFraction = 0f,
                LastInnerWeight = 0.33333334f,
                LastCenterWeight = 0.33333334f,
                LastOuterWeight = 0.33333334f
            };
        }

        public static TireThermalState FromBlankets(in TireThermalParameters parameters, float blanketTempC = 82f)
        {
            float absCold = parameters.ColdPressureBar + 1.01325f;
            float hotAbs = absCold * ((blanketTempC + 273.15f) / (25f + 273.15f));
            return new TireThermalState
            {
                InnerTreadC = blanketTempC,
                CenterTreadC = blanketTempC,
                OuterTreadC = blanketTempC,
                CarcassC = blanketTempC - 2f,
                GasTemperatureC = blanketTempC - 4f,
                PressureBar = Mathf.Max(0.5f, hotAbs - 1.01325f),
                WearFraction = 0f,
                GrainingFraction = 0f,
                BlisteringFraction = 0f,
                FlatSpotFraction = 0f,
                LastInnerWeight = 0.33333334f,
                LastCenterWeight = 0.33333334f,
                LastOuterWeight = 0.33333334f
            };
        }

        public bool IsValid =>
            IsFinite(InnerTreadC) && IsFinite(CenterTreadC) &&
            IsFinite(OuterTreadC) && IsFinite(CarcassC) &&
            IsFinite(GasTemperatureC) && IsFinite(PressureBar) && PressureBar > 0f &&
            IsFinite(WearFraction) && WearFraction >= 0f && WearFraction <= 1f &&
            IsFinite(GrainingFraction) && GrainingFraction >= 0f && GrainingFraction <= 1f &&
            IsFinite(BlisteringFraction) && BlisteringFraction >= 0f && BlisteringFraction <= 1f &&
            IsFinite(FlatSpotFraction) && FlatSpotFraction >= 0f && FlatSpotFraction <= 1f;

        private static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
    }

    public readonly struct TireThermalInput
    {
        public readonly float NormalLoadN;
        public readonly float LongitudinalForceN;
        public readonly float LateralForceN;
        public readonly float LongitudinalSlipSpeedMps;
        public readonly float LateralSlipSpeedMps;
        public readonly float VehicleSpeedMps;
        public readonly float DynamicCamberDegrees;
        public readonly float ToeDegrees;
        public readonly float BrakePowerW;
        public readonly float TrackTemperatureC;
        public readonly float AmbientTemperatureC;
        public readonly bool IsLeftWheel;
        public readonly float BrakeDiscTemperatureC;
        public readonly bool IsWheelLocked;

        public float CamberDegrees => DynamicCamberDegrees;

        public TireThermalInput(
            float normalLoadN,
            float longitudinalForceN,
            float lateralForceN,
            float longitudinalSlipSpeedMps,
            float lateralSlipSpeedMps,
            float vehicleSpeedMps,
            float camberDegrees,
            float trackTemperatureC,
            float ambientTemperatureC,
            bool isLeftWheel = true,
            float toeDegrees = 0f,
            float brakePowerW = 0f,
            float brakeDiscTemperatureC = 25f,
            bool isWheelLocked = false)
        {
            NormalLoadN = normalLoadN;
            LongitudinalForceN = longitudinalForceN;
            LateralForceN = lateralForceN;
            LongitudinalSlipSpeedMps = longitudinalSlipSpeedMps;
            LateralSlipSpeedMps = lateralSlipSpeedMps;
            VehicleSpeedMps = vehicleSpeedMps;
            DynamicCamberDegrees = camberDegrees;
            ToeDegrees = toeDegrees;
            BrakePowerW = brakePowerW;
            TrackTemperatureC = trackTemperatureC;
            AmbientTemperatureC = ambientTemperatureC;
            IsLeftWheel = isLeftWheel;
            BrakeDiscTemperatureC = brakeDiscTemperatureC;
            IsWheelLocked = isWheelLocked;
        }

        public bool IsValid =>
            IsFinite(NormalLoadN) && NormalLoadN >= 0f &&
            IsFinite(LongitudinalForceN) && IsFinite(LateralForceN) &&
            IsFinite(LongitudinalSlipSpeedMps) && IsFinite(LateralSlipSpeedMps) &&
            IsFinite(VehicleSpeedMps) && VehicleSpeedMps >= 0f &&
            IsFinite(DynamicCamberDegrees) && IsFinite(ToeDegrees) &&
            IsFinite(BrakePowerW) && BrakePowerW >= 0f &&
            IsFinite(TrackTemperatureC) && IsFinite(AmbientTemperatureC) &&
            IsFinite(BrakeDiscTemperatureC);

        private static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
    }

    public readonly struct TireThermalEffects
    {
        public readonly float GripMultiplier;
        public readonly float StiffnessMultiplier;
        public readonly float RollingResistanceMultiplier;
        public readonly float PneumaticTrailMultiplier;
        public readonly float InnerZoneGrip;
        public readonly float CenterZoneGrip;
        public readonly float OuterZoneGrip;

        public TireThermalEffects(
            float gripMultiplier,
            float stiffnessMultiplier,
            float rollingResistanceMultiplier,
            float pneumaticTrailMultiplier,
            float innerZoneGrip,
            float centerZoneGrip,
            float outerZoneGrip)
        {
            GripMultiplier = gripMultiplier;
            StiffnessMultiplier = stiffnessMultiplier;
            RollingResistanceMultiplier = rollingResistanceMultiplier;
            PneumaticTrailMultiplier = pneumaticTrailMultiplier;
            InnerZoneGrip = innerZoneGrip;
            CenterZoneGrip = centerZoneGrip;
            OuterZoneGrip = outerZoneGrip;
        }
    }

    public static class TireThermalModel
    {
        private const float AtmosphericBar = 1.01325f;
        private const float ColdReferenceTempK = 298.15f;

        public static bool TryStep(
            ref TireThermalState state,
            in TireThermalParameters parameters,
            in TireThermalInput input,
            float deltaTime)
        {
            if (!parameters.IsValid || !input.IsValid || !state.IsValid || !IsFinite(deltaTime) || deltaTime <= 0f)
            {
                return false;
            }

            float pressureError = (state.PressureBar - parameters.OptimalHotPressureBar) /
                                  Mathf.Max(0.2f, parameters.OptimalHotPressureBar);
            float centerShare = Mathf.Clamp(0.34f + pressureError * 0.45f * parameters.PressureSensitivity, 0.16f, 0.56f);
            float shoulderPool = 1f - centerShare;

            float inwardSign = input.IsLeftWheel ? 1f : -1f;
            float normalizedInwardLat = input.NormalLoadN > 50f
                ? Mathf.Clamp((input.LateralForceN * inwardSign) / input.NormalLoadN, -2.8f, 2.8f)
                : 0f;

            float shoulderBiasToOuter = Mathf.Clamp(
                input.DynamicCamberDegrees * 0.068f + normalizedInwardLat * 0.19f + input.ToeDegrees * 0.032f,
                -0.44f,
                0.44f);

            float outerShare = shoulderPool * (0.5f + shoulderBiasToOuter);
            float innerShare = shoulderPool - outerShare;

            float slipPowerW =
                Mathf.Abs(input.LongitudinalForceN * input.LongitudinalSlipSpeedMps) +
                Mathf.Abs(input.LateralForceN * input.LateralSlipSpeedMps);

            float toeRad = Mathf.Abs(input.ToeDegrees) * Mathf.Deg2Rad;
            float toeScrubPowerW = input.NormalLoadN * toeRad * input.VehicleSpeedMps * 0.085f;
            float lockupHeatBoost = input.IsWheelLocked && input.VehicleSpeedMps > 12f ? 1.35f : 1f;
            float totalSlipEnergyJ = (slipPowerW * lockupHeatBoost + toeScrubPowerW) * deltaTime;
            if (!IsFinite(totalSlipEnergyJ))
            {
                return false;
            }

            float underInflationFlex = 1f + Mathf.Max(0f, -pressureError) * 0.85f;
            float carcassFlexEnergyJ =
                parameters.CarcassHysteresisFactor * input.NormalLoadN * input.VehicleSpeedMps *
                underInflationFlex * deltaTime;

            float brakeDirectEnergyJ = input.BrakePowerW * parameters.BrakeToCarcassHeatFraction * deltaTime;
            float discToRimDeltaC = Mathf.Max(0f, input.BrakeDiscTemperatureC - state.CarcassC);
            float brakeRimSoakEnergyJ = discToRimDeltaC * parameters.BrakeRimRadiantCoeffWPerC * deltaTime;
            float totalBrakeHeatToWheelJ = brakeDirectEnergyJ + brakeRimSoakEnergyJ;

            float treadEnergyJ = totalSlipEnergyJ * parameters.SlipHeatToTreadFraction;
            float invTreadCap = 1f / parameters.TreadZoneHeatCapacityJPerC;
            float invCarcassCap = 1f / parameters.CarcassHeatCapacityJPerC;

            float inner = state.InnerTreadC + treadEnergyJ * innerShare * invTreadCap;
            float center = state.CenterTreadC + treadEnergyJ * centerShare * invTreadCap;
            float outer = state.OuterTreadC + treadEnergyJ * outerShare * invTreadCap;
            float carcass = state.CarcassC +
                            (totalSlipEnergyJ * (1f - parameters.SlipHeatToTreadFraction) +
                             carcassFlexEnergyJ +
                             totalBrakeHeatToWheelJ * 0.65f) * invCarcassCap;
            float gas = state.GasTemperatureC +
                        (totalBrakeHeatToWheelJ * 0.35f) / parameters.GasHeatCapacityJPerC;

            float latCond = 1f - Mathf.Exp(-parameters.LateralTreadConductionPerS * deltaTime);
            float icTransfer = (inner - center) * latCond * 0.5f;
            float ocTransfer = (outer - center) * latCond * 0.5f;
            inner -= icTransfer;
            outer -= ocTransfer;
            center += icTransfer + ocTransfer;

            float treadCarcassBlend = 1f - Mathf.Exp(-deltaTime / parameters.TreadToCarcassTimeConstantS);
            float treadToCarcassCapRatio = parameters.TreadZoneHeatCapacityJPerC * invCarcassCap;
            ExchangeWithCarcass(ref inner, ref carcass, treadCarcassBlend, treadToCarcassCapRatio);
            ExchangeWithCarcass(ref center, ref carcass, treadCarcassBlend, treadToCarcassCapRatio);
            ExchangeWithCarcass(ref outer, ref carcass, treadCarcassBlend, treadToCarcassCapRatio);

            float gasBlend = 1f - Mathf.Exp(-parameters.CarcassToGasRatePerS * deltaTime);
            float gasDelta = (carcass - gas) * gasBlend;
            gas += gasDelta;
            carcass -= gasDelta * (parameters.GasHeatCapacityJPerC * invCarcassCap);

            float absColdPressure = parameters.ColdPressureBar + AtmosphericBar;
            float nextPressureBar = Mathf.Max(
                0.4f,
                absColdPressure * ((gas + 273.15f) / ColdReferenceTempK) - AtmosphericBar);

            if (input.NormalLoadN > 1f)
            {
                float contactLoadFactor = Mathf.Clamp(input.NormalLoadN / parameters.ReferenceLoadN, 0.2f, 2.8f);
                float baseTrackRate = parameters.TrackExchangeRatePerS * contactLoadFactor * deltaTime;
                inner = Mathf.Lerp(inner, input.TrackTemperatureC, 1f - Mathf.Exp(-baseTrackRate * (innerShare * 3f)));
                center = Mathf.Lerp(center, input.TrackTemperatureC, 1f - Mathf.Exp(-baseTrackRate * (centerShare * 3f)));
                outer = Mathf.Lerp(outer, input.TrackTemperatureC, 1f - Mathf.Exp(-baseTrackRate * (outerShare * 3f)));
            }

            float airRate = parameters.AirCoolingBasePerS +
                            parameters.AirCoolingSpeedPerSPerMps * input.VehicleSpeedMps;
            float innerAir = 1f - Mathf.Exp(-airRate * 0.90f * deltaTime);
            float centerAir = 1f - Mathf.Exp(-airRate * deltaTime);
            float outerAir = 1f - Mathf.Exp(-airRate * 1.10f * deltaTime);
            float carcassAir = 1f - Mathf.Exp(-airRate * 0.22f * deltaTime);

            inner = Mathf.Lerp(inner, input.AmbientTemperatureC, innerAir);
            center = Mathf.Lerp(center, input.AmbientTemperatureC, centerAir);
            outer = Mathf.Lerp(outer, input.AmbientTemperatureC, outerAir);
            carcass = Mathf.Lerp(carcass, input.AmbientTemperatureC, carcassAir);

            inner = Mathf.Clamp(inner, -20f, 240f);
            center = Mathf.Clamp(center, -20f, 240f);
            outer = Mathf.Clamp(outer, -20f, 240f);
            carcass = Mathf.Clamp(carcass, -20f, 210f);
            gas = Mathf.Clamp(gas, -20f, 185f);

            float avgTread = (inner + center + outer) * 0.33333334f;
            float maxTread = Mathf.Max(inner, Mathf.Max(center, outer));

            float overheatExcess = Mathf.Max(0f, avgTread - (parameters.OptimalTreadTemperatureC + parameters.WorkingPlateauHalfWidthC));
            float wearRateMult = 1f + overheatExcess * 0.032f + state.GrainingFraction * 0.50f + (input.IsWheelLocked ? 2.0f : 0f);
            float wear = Mathf.Clamp01(state.WearFraction + (totalSlipEnergyJ * wearRateMult) / parameters.WearEnergyPerFullWearJ);

            float graining = state.GrainingFraction;
            if (avgTread < parameters.GrainingThresholdC && slipPowerW > 1800f)
            {
                float coldSeverity = Mathf.Clamp01((parameters.GrainingThresholdC - avgTread) / 28f);
                graining += slipPowerW * parameters.GrainingBuildRate * coldSeverity * deltaTime;
            }
            else if (avgTread >= parameters.GrainingThresholdC + 4f &&
                     avgTread <= parameters.OptimalTreadTemperatureC + 16f &&
                     input.VehicleSpeedMps > 12f)
            {
                graining -= parameters.GrainingCleanRate * deltaTime;
            }
            graining = Mathf.Clamp01(graining);

            float blistering = state.BlisteringFraction;
            float blisterTemp = Mathf.Max(carcass + 6f, maxTread);
            if (blisterTemp > parameters.BlisterThresholdC && input.NormalLoadN > 200f)
            {
                float severity = Mathf.Clamp01((blisterTemp - parameters.BlisterThresholdC) / 24f);
                blistering = Mathf.Clamp01(blistering + parameters.BlisteringRatePerS * severity * deltaTime);
            }

            float flatSpot = state.FlatSpotFraction;
            if (input.IsWheelLocked && input.NormalLoadN > 500f && input.VehicleSpeedMps > 18f)
            {
                float speedSeverity = Mathf.Clamp01((input.VehicleSpeedMps - 18f) / 55f);
                float loadSeverity = Mathf.Clamp01(input.NormalLoadN / parameters.ReferenceLoadN);
                flatSpot = Mathf.Clamp01(flatSpot + parameters.FlatSpotBuildRatePerS * speedSeverity * loadSeverity * deltaTime);
            }

            var nextState = new TireThermalState
            {
                InnerTreadC = inner,
                CenterTreadC = center,
                OuterTreadC = outer,
                CarcassC = carcass,
                GasTemperatureC = gas,
                PressureBar = nextPressureBar,
                WearFraction = wear,
                GrainingFraction = graining,
                BlisteringFraction = blistering,
                FlatSpotFraction = flatSpot,
                LastInnerWeight = innerShare,
                LastCenterWeight = centerShare,
                LastOuterWeight = outerShare
            };

            if (!nextState.IsValid)
            {
                return false;
            }

            state = nextState;
            return true;
        }

        public static bool TryEvaluateEffects(
            in TireThermalState state,
            in TireThermalParameters parameters,
            out TireThermalEffects effects)
        {
            effects = default;
            if (!state.IsValid || !parameters.IsValid)
            {
                return false;
            }

            float gInner = EvaluateAsymmetricWindow(state.InnerTreadC, parameters.OptimalTreadTemperatureC, parameters);
            float gCenter = EvaluateAsymmetricWindow(state.CenterTreadC, parameters.OptimalTreadTemperatureC, parameters);
            float gOuter = EvaluateAsymmetricWindow(state.OuterTreadC, parameters.OptimalTreadTemperatureC, parameters);

            float wI = state.LastInnerWeight;
            float wC = state.LastCenterWeight;
            float wO = state.LastOuterWeight;
            float wSum = wI + wC + wO;
            if (wSum < 0.01f)
            {
                wI = wC = wO = 0.33333334f;
            }
            else
            {
                float inv = 1f / wSum;
                wI *= inv;
                wC *= inv;
                wO *= inv;
            }

            float treadGrip = wI * gInner + wC * gCenter + wO * gOuter;
            float carcassGrip = EvaluateAsymmetricWindow(state.CarcassC, parameters.OptimalCarcassTemperatureC, parameters);
            float thermalGrip = Mathf.Lerp(treadGrip, carcassGrip, 0.24f);

            float pressureRelError = (state.PressureBar - parameters.OptimalHotPressureBar) /
                                     Mathf.Max(0.2f, parameters.OptimalHotPressureBar);
            float pressureGrip = Mathf.Clamp(1f - pressureRelError * pressureRelError * 0.30f, 0.90f, 1.0f);

            float cliffFactor = state.WearFraction < 0.75f
                ? state.WearFraction * 0.68f
                : 0.51f + (state.WearFraction - 0.75f) * 1.96f;
            float wearGrip = Mathf.Lerp(1f, parameters.MinimumWearGrip, Mathf.Clamp01(cliffFactor));

            float damageGrip = 1f -
                               state.GrainingFraction * parameters.MaxGrainingGripPenalty -
                               state.BlisteringFraction * parameters.MaxBlisteringGripPenalty -
                               state.FlatSpotFraction * parameters.MaxFlatSpotGripPenalty;
            damageGrip = Mathf.Clamp(damageGrip, 0.65f, 1f);

            float thermalAndPressureGrip = Mathf.Max(
                parameters.MinimumTemperatureGrip,
                thermalGrip * pressureGrip);
            float finalGrip = thermalAndPressureGrip * wearGrip * damageGrip;

            float tempStiffDelta = (parameters.OptimalCarcassTemperatureC - state.CarcassC) * 0.0022f;
            float pressureStiffDelta = pressureRelError * 0.30f;
            float stiffnessMult = Mathf.Clamp(
                1f + tempStiffDelta + pressureStiffDelta - state.BlisteringFraction * 0.12f,
                0.78f,
                1.24f);

            float rrMult = Mathf.Clamp(
                1f - pressureRelError * 0.35f + Mathf.Max(0f, (80f - state.CarcassC) * 0.003f),
                0.78f,
                1.35f);

            float trailMult = Mathf.Clamp(
                (0.80f + 0.20f * thermalGrip) *
                (1f - state.GrainingFraction * 0.20f - state.WearFraction * 0.10f - state.FlatSpotFraction * 0.12f),
                0.60f,
                1.08f);

            if (!IsFinite(finalGrip) || !IsFinite(stiffnessMult) || !IsFinite(rrMult) || !IsFinite(trailMult))
            {
                return false;
            }

            effects = new TireThermalEffects(
                finalGrip,
                stiffnessMult,
                rrMult,
                trailMult,
                gInner,
                gCenter,
                gOuter);
            return true;
        }

        public static bool TryGetGripMultiplier(
            in TireThermalState state,
            in TireThermalParameters parameters,
            out float gripMultiplier)
        {
            if (TryEvaluateEffects(state, parameters, out TireThermalEffects effects))
            {
                gripMultiplier = effects.GripMultiplier;
                return true;
            }

            gripMultiplier = 0f;
            return false;
        }

        private static float EvaluateAsymmetricWindow(
            float tempC,
            float optimalC,
            in TireThermalParameters parameters)
        {
            float delta = tempC - optimalC;
            float absDelta = Mathf.Abs(delta);
            if (absDelta <= parameters.WorkingPlateauHalfWidthC)
            {
                return 1f;
            }

            float excess = absDelta - parameters.WorkingPlateauHalfWidthC;
            if (delta < 0f)
            {
                float norm = excess / parameters.ColdHalfWidthC;
                float window = Mathf.Exp(-0.56f * norm * norm);
                return Mathf.Lerp(parameters.MinimumColdGrip, 1f, window);
            }
            else
            {
                float norm = excess / parameters.HotHalfWidthC;
                float window = Mathf.Exp(-0.78f * norm * norm);
                return Mathf.Lerp(parameters.MinimumOverheatGrip, 1f, window);
            }
        }

        private static void ExchangeWithCarcass(
            ref float treadTemperature,
            ref float carcassTemperature,
            float exchangeFraction,
            float treadToCarcassCapRatio)
        {
            float transferC = (treadTemperature - carcassTemperature) * exchangeFraction;
            treadTemperature -= transferC;
            carcassTemperature += transferC * treadToCarcassCapRatio;
        }

        private static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
    }
}
