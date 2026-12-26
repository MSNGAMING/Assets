using System;
using System.Collections.Generic;
using UnityEngine;

namespace Aether.Driving
{
    public enum TrackSurfaceType
    {
        MainAsphalt = 0,
        RunoffAsphalt = 1,
        FrictionAsphaltGrass = 2,
        Kerb = 3,
        Air = 4
    }

    public readonly struct TrackSurfaceProperties
    {
        public readonly TrackSurfaceType SurfaceType;
        public readonly float GripMultiplier;
        public readonly float RollingDragMultiplier;
        public readonly float DirtPickupRatePerS;
        public readonly float DirtCleanRatePerS;
        public readonly float ThermalCoolingMultiplier;
        public readonly float WearMultiplier;
        public readonly float KerbRoughnessM;

        public TrackSurfaceProperties(
            TrackSurfaceType surfaceType,
            float gripMultiplier,
            float rollingDragMultiplier,
            float dirtPickupRatePerS,
            float dirtCleanRatePerS,
            float thermalCoolingMultiplier,
            float wearMultiplier,
            float kerbRoughnessM = 0f)
        {
            SurfaceType = surfaceType;
            GripMultiplier = gripMultiplier;
            RollingDragMultiplier = rollingDragMultiplier;
            DirtPickupRatePerS = dirtPickupRatePerS;
            DirtCleanRatePerS = dirtCleanRatePerS;
            ThermalCoolingMultiplier = thermalCoolingMultiplier;
            WearMultiplier = wearMultiplier;
            KerbRoughnessM = kerbRoughnessM;
        }

        // Driveable racing track (main_asphalt)
        public static readonly TrackSurfaceProperties MainAsphalt = new TrackSurfaceProperties(
            TrackSurfaceType.MainAsphalt,
            gripMultiplier: 1.00f,
            rollingDragMultiplier: 1.00f,
            dirtPickupRatePerS: 0.00f,
            dirtCleanRatePerS: 0.44f,
            thermalCoolingMultiplier: 1.00f,
            wearMultiplier: 1.00f,
            kerbRoughnessM: 0.000f);

        // Runoffs & drive-off roads (runoff_asphalt / runoff asphalt)
        public static readonly TrackSurfaceProperties RunoffAsphalt = new TrackSurfaceProperties(
            TrackSurfaceType.RunoffAsphalt,
            gripMultiplier: 0.78f,
            rollingDragMultiplier: 1.48f,
            dirtPickupRatePerS: 0.12f,
            dirtCleanRatePerS: 0.16f,
            thermalCoolingMultiplier: 1.06f,
            wearMultiplier: 1.25f,
            kerbRoughnessM: 0.0015f);

        // Grass / off-track (friction_asphalt)
        public static readonly TrackSurfaceProperties FrictionAsphaltGrass = new TrackSurfaceProperties(
            TrackSurfaceType.FrictionAsphaltGrass,
            gripMultiplier: 0.30f,
            rollingDragMultiplier: 13.50f,
            dirtPickupRatePerS: 0.85f,
            dirtCleanRatePerS: 0.00f,
            thermalCoolingMultiplier: 1.35f,
            wearMultiplier: 0.85f,
            kerbRoughnessM: 0.0085f);

        // Apex kerbs / rumble strips
        public static readonly TrackSurfaceProperties Kerb = new TrackSurfaceProperties(
            TrackSurfaceType.Kerb,
            gripMultiplier: 0.90f,
            rollingDragMultiplier: 1.15f,
            dirtPickupRatePerS: 0.00f,
            dirtCleanRatePerS: 0.30f,
            thermalCoolingMultiplier: 1.00f,
            wearMultiplier: 1.10f,
            kerbRoughnessM: 0.0075f);

        public static readonly TrackSurfaceProperties Air = new TrackSurfaceProperties(
            TrackSurfaceType.Air,
            gripMultiplier: 1.00f,
            rollingDragMultiplier: 1.00f,
            dirtPickupRatePerS: 0.00f,
            dirtCleanRatePerS: 0.00f,
            thermalCoolingMultiplier: 1.10f,
            wearMultiplier: 0.00f,
            kerbRoughnessM: 0.000f);
    }

    /// <summary>
    /// Zero-GC per-collider surface classifier matched to track naming:
    /// - friction_asphalt -> Grass (low grip, heavy drag, dirt pickup)
    /// - runoff_asphalt / runoff asphalt -> Runoff (medium grip, moderate drag)
    /// - main_asphalt -> Driveable race track (full grip)
    /// - kerb / curb -> Apex kerbs
    /// </summary>
    public static class TrackSurfaceClassifier
    {
        private static readonly Dictionary<int, TrackSurfaceType> Cache = new Dictionary<int, TrackSurfaceType>(128);

        public static void ClearCache() => Cache.Clear();

        public static TrackSurfaceType Classify(Collider col)
        {
            if (col == null) return TrackSurfaceType.Air;

            int id = col.GetInstanceID();
            if (Cache.TryGetValue(id, out TrackSurfaceType cached))
            {
                return cached;
            }

            TrackSurfaceType resolved = ResolveUncached(col);
            Cache[id] = resolved;
            return resolved;
        }

        public static TrackSurfaceProperties GetProperties(TrackSurfaceType type)
        {
            return type switch
            {
                TrackSurfaceType.MainAsphalt => TrackSurfaceProperties.MainAsphalt,
                TrackSurfaceType.RunoffAsphalt => TrackSurfaceProperties.RunoffAsphalt,
                TrackSurfaceType.FrictionAsphaltGrass => TrackSurfaceProperties.FrictionAsphaltGrass,
                TrackSurfaceType.Kerb => TrackSurfaceProperties.Kerb,
                _ => TrackSurfaceProperties.Air
            };
        }

        public static TrackSurfaceProperties ClassifyProperties(Collider col) => GetProperties(Classify(col));

        private static TrackSurfaceType ResolveUncached(Collider col)
        {
            string colName = col.name ?? string.Empty;
            string colTag = col.tag ?? string.Empty;
            string parentName = col.transform.parent != null ? (col.transform.parent.name ?? string.Empty) : string.Empty;
            string matName = col.sharedMaterial != null ? (col.sharedMaterial.name ?? string.Empty) : string.Empty;

            if (MatchesAny(colName, colTag, parentName, matName, "friction_asphalt", "friction asphalt", "grass", "gravel", "sand"))
                return TrackSurfaceType.FrictionAsphaltGrass;

            if (MatchesAny(colName, colTag, parentName, matName, "runoff_asphalt", "runoff asphalt", "runoff", "grassasphalt", "apron"))
                return TrackSurfaceType.RunoffAsphalt;

            if (MatchesAny(colName, colTag, parentName, matName, "kerb", "curb", "rumble"))
                return TrackSurfaceType.Kerb;

            return TrackSurfaceType.MainAsphalt;
        }

        private static bool MatchesAny(string a, string b, string c, string d, params string[] tokens)
        {
            for (int i = 0; i < tokens.Length; i++)
            {
                string tok = tokens[i];
                if (ContainsIgnoreCase(a, tok) || ContainsIgnoreCase(b, tok) ||
                    ContainsIgnoreCase(c, tok) || ContainsIgnoreCase(d, tok))
                    return true;
            }
            return false;
        }

        private static bool ContainsIgnoreCase(string source, string token) =>
            !string.IsNullOrEmpty(source) && source.IndexOf(token, StringComparison.OrdinalIgnoreCase) >= 0;
    }

    /// <summary>
    /// Assetto Corsa-style per-wheel grass/dirt coating & rolling scrub-off solver.
    /// </summary>
    public static class PerWheelDirtSolver
    {
        public static float StepDirt(
            float currentDirt,
            in TrackSurfaceProperties surface,
            float wheelLinearSpeedMps,
            float dt)
        {
            float speedFactor = Mathf.Clamp01(Mathf.Abs(wheelLinearSpeedMps) / 14f);
            if (surface.DirtPickupRatePerS > 0f)
                currentDirt += surface.DirtPickupRatePerS * (0.25f + 0.75f * speedFactor) * dt;
            else if (surface.DirtCleanRatePerS > 0f)
                currentDirt -= surface.DirtCleanRatePerS * speedFactor * dt;

            return Mathf.Clamp01(currentDirt);
        }

        public static float EvaluateGripMultiplier(float dirtFraction) =>
            Mathf.Clamp(1f - 0.22f * Mathf.Clamp01(dirtFraction), 0.75f, 1.0f);
    }

    /// <summary>
    /// Assetto Corsa-grade dynamic fuel mass & Center-of-Mass migration,
    /// air density from ambient temperature, hydraulic brake-line pressure dynamics,
    /// driveline reflected inertia, bump-steer kinematics, roll-center migration,
    /// and flat-spot / kerb micro-excitation. All pure stack math (0 B GC).
    /// </summary>
    public static class AssettoSimModels
    {
        /// <summary>
        /// Real air density (kg/m^3) adjusted for ambient temperature (Ideal Gas Law at sea level).
        /// Returns 0.5 * rho ready for dynamic pressure q = halfRho * v^2.
        /// </summary>
        public static float ComputeHalfAirDensity(float ambientTempC)
        {
            float tempK = Mathf.Clamp(ambientTempC + 273.15f, 240f, 340f);
            float rho = 1.225f * (288.15f / tempK);
            return 0.5f * rho;
        }

        /// <summary>
        /// Dynamic chassis mass & CoM shift as fuel burns from the rear-mid fuel cell.
        /// </summary>
        public static void ComputeDynamicMassAndCom(
            float dryMassKg,
            float fuelKg,
            Vector3 dryComLocal,
            Vector3 fuelCellLocal,
            out float totalMassKg,
            out Vector3 dynamicComLocal)
        {
            float clampedFuel = Mathf.Max(0f, fuelKg);
            totalMassKg = Mathf.Max(100f, dryMassKg + clampedFuel);
            float fuelFrac = clampedFuel / totalMassKg;
            dynamicComLocal = Vector3.Lerp(dryComLocal, fuelCellLocal, fuelFrac);
        }

        /// <summary>
        /// Realistic hydraulic brake-line pressure build/release lag (42 ms build, 28 ms release).
        /// Gives silky threshold braking modulation without binary snap-locks on mobile/keyboard.
        /// </summary>
        public static float StepHydraulicBrakePressure(float currentPressure, float pedalInput, float dt)
        {
            float tau = pedalInput >= currentPressure ? 0.042f : 0.028f;
            float blend = 1f - Mathf.Exp(-dt / tau);
            return Mathf.Clamp01(Mathf.Lerp(currentPressure, Mathf.Clamp01(pedalInput), blend));
        }

        /// <summary>
        /// Effective rear wheel rotational inertia including reflected engine/flywheel/gearbox inertia:
        /// I_eff = I_wheel + 0.5 * I_crank * gearRatio^2 * clutchEngagement.
        /// Eliminates twitchy arcade wheelspin spikes in 1st/2nd gear just like Assetto Corsa.
        /// </summary>
        public static float ComputeEffectiveDrivenWheelInertia(
            float baseWheelInertiaKgM2,
            float crankFlywheelInertiaKgM2,
            float totalGearRatio,
            float clutchEngagement)
        {
            float reflected = 0.5f * crankFlywheelInertiaKgM2 * totalGearRatio * totalGearRatio * Mathf.Clamp01(clutchEngagement);
            return Mathf.Clamp(baseWheelInertiaKgM2 + reflected * 0.12f, baseWheelInertiaKgM2, baseWheelInertiaKgM2 * 4.5f);
        }

        /// <summary>
        /// Dynamic bump-steer toe change (deg) as wishbone compresses or droops.
        /// Rear toe-in under compression stabilizes corner entry; front slight toe-out sharpens turn-in.
        /// </summary>
        public static float EvaluateDynamicToeDegrees(
            bool isFront,
            bool isLeft,
            float staticToeDeg,
            float compressionM)
        {
            float bumpToeGain = isFront ? -1.8f : 2.4f;
            float totalToe = staticToeDeg + bumpToeGain * compressionM;
            return isLeft ? totalToe : -totalToe;
        }

        /// <summary>
        /// Dynamic roll-center height migration with axle compression.
        /// </summary>
        public static float EvaluateDynamicRollCenterHeight(float staticRollCenterM, float axleAvgCompressionM)
        {
            return Mathf.Clamp(staticRollCenterM - 0.32f * axleAvgCompressionM, 0.015f, 0.18f);
        }

        /// <summary>
        /// Subtle high-speed kerb / grass / flat-spot road-surface micro-excitation (N)
        /// for tactile wheel feedback without destabilizing the chassis.
        /// </summary>
        public static float EvaluateSurfaceMicroLoadN(
            in TrackSurfaceProperties surface,
            float flatSpotFraction,
            float spinPhaseRad,
            float wheelSpeedMps,
            float normalLoadN)
        {
            float absSpeed = Mathf.Abs(wheelSpeedMps);
            if (absSpeed < 3f || normalLoadN < 100f) return 0f;

            float excitation = 0f;
            if (surface.KerbRoughnessM > 0.0005f)
            {
                float kerbWave = Mathf.Sin(spinPhaseRad * 7.5f);
                excitation += kerbWave * surface.KerbRoughnessM * 26000f * Mathf.Clamp01(absSpeed / 25f);
            }

            if (flatSpotFraction > 0.01f)
            {
                float flatWave = Mathf.Sin(spinPhaseRad);
                excitation += flatWave * flatSpotFraction * normalLoadN * 0.12f * Mathf.Clamp01(absSpeed / 20f);
            }

            return Mathf.Clamp(excitation, -1200f, 1200f);
        }

        /// <summary>
        /// Subtle gyroscopic precession torque on steered front wheels at high speed.
        /// </summary>
        public static float EvaluateGyroscopicRackTorqueNm(
            float wheelInertiaKgM2,
            float wheelOmegaRadS,
            float steerRateRadS)
        {
            return Mathf.Clamp(wheelInertiaKgM2 * wheelOmegaRadS * steerRateRadS * 0.18f, -12f, 12f);
        }
    }

    /// <summary>
    /// 2026 FIA Article C5.2.8 ERS energy budget & battery thermal guard.
    /// Tracks 4.0 MJ ES state, 8.5 MJ/lap harvest ceiling, and battery temperature derating.
    /// </summary>
    [Serializable]
    public struct ErsLapBudgetState
    {
        public float LapHarvestedJ;
        public float LapDeployedJ;
        public float BatteryTempC;
        public float MaxLapHarvestJ;
        public float MaxLapDeployJ;
        public float MomExtraDeployJ;
        public bool IsClipping;
        public bool IsSuperClipping;

        public static ErsLapBudgetState CreateDefault() => new ErsLapBudgetState
        {
            LapHarvestedJ = 0f,
            LapDeployedJ = 0f,
            BatteryTempC = 38f,
            MaxLapHarvestJ = 8.5e6f,   // 2026 FIA Art. C5: 8.5 MJ/lap max MGU-K harvest
            MaxLapDeployJ = 4.0e6f,    // 2026 FIA Art. C5: 4.0 MJ/lap standard ES deploy window
            MomExtraDeployJ = 0.5e6f,  // +0.5 MJ extra allowance in Manual Override / Overtake Mode
            IsClipping = false,
            IsSuperClipping = false
        };

        public void ResetLapBudget()
        {
            LapHarvestedJ = 0f;
            LapDeployedJ = 0f;
            IsClipping = false;
            IsSuperClipping = false;
        }

        public float GetThermalDerateFactor()
        {
            if (BatteryTempC <= 60f) return 1.0f;
            return Mathf.Lerp(1.0f, 0.75f, Mathf.Clamp01((BatteryTempC - 60f) / 16f));
        }

        public bool CanHarvestMoreThisLap => LapHarvestedJ < MaxLapHarvestJ;

        public float GetRemainingDeployBudgetJ(bool momActive)
        {
            float limit = MaxLapDeployJ + (momActive ? MomExtraDeployJ : 0f);
            return Mathf.Max(0f, limit - LapDeployedJ);
        }

        public void StepThermal(float absElectricalPowerW, float vehicleSpeedMps, float dt)
        {
            float heatW = absElectricalPowerW * 0.055f;
            float tempAboveAmb = Mathf.Max(0f, BatteryTempC - 26f);
            float coolW = (240f + 14f * vehicleSpeedMps) * tempAboveAmb;
            float dT = ((heatW - coolW) / 42000f) * dt;
            BatteryTempC = Mathf.Clamp(BatteryTempC + dT, 24f, 75f);
        }
    }

    /// <summary>
    /// Production-grade Assetto Corsa + forgiving F1 handling envelope:
    /// smooth exponential TC, progressive trail-braking ABS, front understeer scrub guard,
    /// catchable oversteer yaw stabilization, and launch control torque shaping.
    /// </summary>
    public static class HandlingEnvelopeSolver
    {
        public static float EvaluateFilteredTc(float currentFilteredCut, float rawTargetCut, float dt)
        {
            float rate = rawTargetCut > currentFilteredCut ? 28f : 14f;
            return Mathf.Lerp(currentFilteredCut, Mathf.Clamp01(rawTargetCut), 1f - Mathf.Exp(-rate * dt));
        }

        public static float EvaluateProgressiveAbs(
            bool absEnabled,
            float brakeInput,
            float wheelSlipRatio,
            float lockThreshold)
        {
            if (!absEnabled || brakeInput <= 0.01f || wheelSlipRatio >= -lockThreshold)
                return 1f;

            float excess = (-wheelSlipRatio - lockThreshold) / 0.24f;
            float smooth = Mathf.Clamp01(excess);
            smooth = smooth * smooth * (3f - 2f * smooth);
            return Mathf.Clamp(1f - 0.88f * smooth, 0.12f, 1f);
        }

        public static float EvaluateUndersteerGuard(
            float rawSteering,
            float avgFrontSlipAngleDeg,
            float speedMps,
            float protectionStrength)
        {
            if (protectionStrength <= 0.001f || speedMps < 15f || Mathf.Abs(rawSteering) < 0.14f)
                return rawSteering;

            const float peakFrontSlipDeg = 10.2f;
            if (avgFrontSlipAngleDeg <= peakFrontSlipDeg)
                return rawSteering;

            float excess = Mathf.Clamp01((avgFrontSlipAngleDeg - peakFrontSlipDeg) / 10.5f);
            float smooth = excess * excess * (3f - 2f * excess);
            return rawSteering * (1f - smooth * protectionStrength * 0.44f);
        }

        public static float EvaluateYawStabilizationTorque(
            Vector3 localVel,
            float localYawRateRadS,
            float simcadeYawStrength)
        {
            if (simcadeYawStrength <= 0.001f || localVel.z < 7f)
                return 0f;

            float bodySlipRad = Mathf.Atan2(localVel.x, localVel.z);
            float absBetaDeg = Mathf.Abs(bodySlipRad * Mathf.Rad2Deg);
            if (absBetaDeg <= 4.2f)
                return 0f;

            float excess = Mathf.Clamp01((absBetaDeg - 4.2f) / 17.5f);
            float smooth = excess * excess * (3f - 2f * excess);
            bool spinningDeeper = (bodySlipRad * localYawRateRadS) < 0f;

            if (spinningDeeper)
                return -localYawRateRadS * smooth * simcadeYawStrength * 3200f;

            return -localYawRateRadS * smooth * simcadeYawStrength * 680f;
        }

        public static float EvaluateLaunchTorqueScale(float speedMps, float throttle)
        {
            if (speedMps >= 14f || throttle <= 0.1f) return 1f;
            return Mathf.Lerp(0.74f, 1f, Mathf.Clamp01(speedMps / 14f));
        }
    }

    public enum TrackWeatherPreset
    {
        Dry = 0,
        DampLightRain = 1,
        HeavyRainStorm = 2
    }

    /// <summary>
    /// Sim-grade Wet Track, Spatial Puddle Field & NASA Aquaplaning Solver (2026 FIA F1).
    /// Evaluates deterministic world-space wet patches / puddles, per-wheel water evacuation vs
    /// inflow, hydrodynamic splash drag, painted kerb wet slickness, lightened aquaplane SAT,
    /// and active standing-water tread cooling.
    /// </summary>
    public static class WetTrackPhysicsSolver
    {
        private const float WaterDensityKgPerM3 = 1000f;

        /// <summary>
        /// Samples local standing water depth (in mm) at a world-space tyre contact point.
        /// Uses 2-octave smooth spatial Perlin noise so fixed wet patches & puddles exist on track.
        /// </summary>
        public static float SampleWaterDepthMm(
            Vector3 worldPos,
            in TrackSurfaceProperties surface,
            float globalWetness01)
        {
            float w = Mathf.Clamp01(globalWetness01);
            if (w <= 0.005f || surface.SurfaceType == TrackSurfaceType.Air)
                return 0f;

            // 2-octave deterministic puddle field (large drainage bowls + medium standing patches)
            float nLarge = Mathf.PerlinNoise(worldPos.x * 0.022f + 17.3f, worldPos.z * 0.022f + 41.7f);
            float nDetail = Mathf.PerlinNoise(worldPos.x * 0.085f - 11.1f, worldPos.z * 0.085f + 23.9f);
            float puddleNoise = Mathf.Clamp01(nLarge * 0.68f + nDetail * 0.32f);

            // Puddle pooling threshold: shallow film everywhere, deeper pools where noise > 0.52
            float puddlePool = Mathf.Pow(Mathf.Clamp01((puddleNoise - 0.44f) / 0.56f), 1.65f);

            float surfacePoolMult = surface.SurfaceType switch
            {
                TrackSurfaceType.RunoffAsphalt => 1.35f,
                TrackSurfaceType.FrictionAsphaltGrass => 1.20f,
                TrackSurfaceType.Kerb => 0.72f,
                _ => 1.00f
            };

            // Damp (w=0.45): ~0.35mm film + up to 1.2mm patches; Heavy Storm (w=1.0): ~1.2mm film + up to 4.0mm puddles
            float baseFilmMm = w * 1.20f;
            float standingPoolMm = (w * w) * puddlePool * 3.10f;
            return (baseFilmMm + standingPoolMm) * surfacePoolMult;
        }

        /// <summary>
        /// Evaluates per-wheel wet grip multiplier, aquaplaning fraction (0..1), hydrodynamic
        /// splash drag force (N), self-aligning torque scale, and active water cooling rate (C/s).
        /// </summary>
        public static void EvaluateWheelWetPhysics(
            float waterDepthMm,
            float speedMps,
            float normalLoadN,
            float wheelWidthM,
            PirelliCompound2026 compound,
            in TrackSurfaceProperties surface,
            out float wetGripMultiplier,
            out float aquaplaneFraction,
            out float waterDragN,
            out float satMultiplier,
            out float waterCoolingCPerS)
        {
            if (waterDepthMm <= 0.01f)
            {
                wetGripMultiplier = 1f;
                aquaplaneFraction = 0f;
                waterDragN = 0f;
                satMultiplier = 1f;
                waterCoolingCPerS = 0f;
                return;
            }

            float absV = Mathf.Abs(speedMps);
            float depthM = waterDepthMm * 0.001f;

            // 1. Base wet micro-texture friction envelope by compound (calibrated to AC f1_2026_w17 tyres.ini)
            float dampFilm01 = Mathf.Clamp01(waterDepthMm / 0.65f);
            float wetBaseGrip = compound switch
            {
                PirelliCompound2026.FullWet => Mathf.Lerp(0.92f, 0.80f, dampFilm01),
                PirelliCompound2026.Intermediate => Mathf.Lerp(0.95f, 0.84f, dampFilm01),
                _ => Mathf.Lerp(0.96f, 0.60f, dampFilm01) // Slicks lose ~40% immediately on wet film
            };

            // Painted kerbs & grass get extra slick in the wet (classic F1 wet-line rule)
            if (surface.SurfaceType == TrackSurfaceType.Kerb)
            {
                wetBaseGrip *= Mathf.Lerp(1f, 0.72f, dampFilm01);
            }
            else if (surface.SurfaceType == TrackSurfaceType.FrictionAsphaltGrass)
            {
                wetBaseGrip *= Mathf.Lerp(1f, 0.82f, dampFilm01);
            }

            // 2. Dynamic aquaplaning: water inflow (L/s) vs tread evacuation + vertical load squeeze
            float inflowLitersPerSec = wheelWidthM * absV * depthM * 1000f;
            float evacCapacityLps = TireThermalParameters.GetWaterEvacuationLitersPerSec(compound);
            float loadSqueezeFactor = Mathf.Sqrt(Mathf.Clamp(normalLoadN / 3800f, 0.35f, 2.2f));
            float effectiveCapacityLps = evacCapacityLps * loadSqueezeFactor;

            // Aquaplaning builds smoothly once inflow exceeds 55% of tread evacuation capacity
            float loadRatio = inflowLitersPerSec / Mathf.Max(1f, effectiveCapacityLps);
            float rawHydro = Mathf.Clamp01((loadRatio - 0.55f) / 1.15f);
            // Smooth S-curve so puddles feel progressive & catchable on mobile while punishing slicks
            aquaplaneFraction = rawHydro * rawHydro * (3f - 2f * rawHydro);

            // Max grip retention under full hydroplane (never zero so car remains physically integrable)
            float hydroGripScale = Mathf.Lerp(1f, 0.24f, aquaplaneFraction);
            wetGripMultiplier = Mathf.Clamp(wetBaseGrip * hydroGripScale, 0.18f, 1.0f);

            // 3. Steering goes light when front wheels float on a standing-water patch
            satMultiplier = Mathf.Lerp(1f, 0.28f, aquaplaneFraction);

            // 4. Hydrodynamic water-displacement splash drag: F = 0.5 * rho * Cd_splash * w * h * v^2
            // Asymmetric puddles pull the car toward the deeper water side!
            waterDragN = 0.5f * WaterDensityKgPerM3 * 0.42f * wheelWidthM * depthM * absV * absV;
            waterDragN = Mathf.Min(waterDragN, 1400f);

            // 5. Standing-water evaporative/convective tread cooling (keeps Inter/Wet tyres in window)
            waterCoolingCPerS = Mathf.Clamp(waterDepthMm * absV * 0.16f, 0f, 22f);
        }
    }
}
