using System;
using System.Runtime.CompilerServices;

namespace Aether.Kernel
{
    /// <summary>
    /// 2026 FIA 50/50 Hybrid Power Unit, Seamless 8-Speed Gearbox, Active Electronic Differential,
    /// Brake-By-Wire (BBW) Rear Regen Blender, and TC/ABS/Pit-Limiter Kernel.
    /// Zero allocations, zero UnityEngine dependencies.
    /// </summary>
    public static class AetherDrivetrainKernel
    {
        // Authentic 2026 W17 close-ratio 8-speed gearset (index 0=R, 1=N, 2..9 = 1st..8th)
        private static readonly float[] GearRatios =
        {
            -2.85f, // Reverse
             0.00f, // Neutral
             3.18f, // 1st
             2.46f, // 2nd
             1.96f, // 3rd
             1.61f, // 4th
             1.36f, // 5th
             1.17f, // 6th
             1.02f, // 7th
             0.90f  // 8th
        };

        // Authentic FIA GT3 6-speed sequential dog-ring gearset (R, N, 1..6)
        private static readonly float[] Gt3GearRatios =
        {
            -3.10f, // Reverse
             0.00f, // Neutral
             2.95f, // 1st
             2.15f, // 2nd
             1.68f, // 3rd
             1.36f, // 4th
             1.13f, // 5th
             0.94f  // 6th
        };

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static float GetGearRatio(int gear, bool isGt3 = false)
        {
            float[] table = isGt3 ? Gt3GearRatios : GearRatios;
            int idx = gear + 1;
            if (idx < 0 || idx >= table.Length) return 0f;
            return table[idx];
        }

        public static void StepPowertrainAndBrakes(
            ref ChassisSimState state,
            in CarConfig2026 cfg,
            in DriverControlInput input,
            float speedMps,
            float airDensityRatio,
            out Corner4<float> driveTorqueNm,
            out Corner4<float> brakeTorqueNm,
            float dt)
        {
            driveTorqueNm = default;
            brakeTorqueNm = default;

            float speedKph = speedMps * 3.6f;

            // 1. Seamless 8-Speed Gearbox Shifting + Auto-Shift Safety
            if (state.ShiftTimerS > 0f)
                state.ShiftTimerS = MathF.Max(0f, state.ShiftTimerS - dt);

            bool isGt3 = cfg.VehicleClass != VehicleClassKind.Formula2026;
            int maxGear = cfg.MaxForwardGears > 0 ? cfg.MaxForwardGears : (isGt3 ? 6 : 8);
            float upTime = cfg.UpshiftDurationS > 0.005f ? cfg.UpshiftDurationS : (isGt3 ? 0.052f : 0.014f);
            float downTime = cfg.DownshiftDurationS > 0.005f ? cfg.DownshiftDurationS : (isGt3 ? 0.060f : 0.018f);

            if (input.UpshiftRequest && state.ShiftTimerS <= 0f && state.Gear < maxGear)
            {
                state.Gear = state.Gear == -1 ? 0 : state.Gear + 1;
                state.ShiftTimerS = upTime;
            }
            else if (input.DownshiftRequest && state.ShiftTimerS <= 0f && state.Gear > -1)
            {
                if (state.Gear > 1 || speedKph < 18f)
                {
                    state.Gear--;
                    state.ShiftTimerS = downTime;
                    // Authentic F1 seamless / GT3 pneumatic downshift rev-match blip (prevents rear axle lock on corner entry)
                    float nextRatio = (cfg.HasCustomGearRatios ? cfg.CustomGearRatios.GetRatio(state.Gear) : GetGearRatio(state.Gear, isGt3)) * cfg.FinalDriveRatio;
                    float avgRearNow = 0.5f * (state.Wheels.RL.AngularVelRadS + state.Wheels.RR.AngularVelRadS);
                    float matchedRpm = MathF.Abs(avgRearNow * nextRatio) * (60f / AetherMath.TwoPi);
                    state.EngineRpm = AetherMath.Clamp(MathF.Max(state.EngineRpm, matchedRpm * 1.03f), cfg.IdleRpm, cfg.RedlineRpm);
                }
            }

            float gearRatio = cfg.HasCustomGearRatios ? cfg.CustomGearRatios.GetRatio(state.Gear) : GetGearRatio(state.Gear, isGt3);
            float totalRatio = gearRatio * cfg.FinalDriveRatio;
            float avgRearOmega = 0.5f * (state.Wheels.RL.AngularVelRadS + state.Wheels.RR.AngularVelRadS);

            // Launch clutch slip below 55 km/h in 1st/Reverse so engine never stalls
            float wheelDrivenRpm = MathF.Abs(avgRearOmega * totalRatio) * (60f / AetherMath.TwoPi);
            float targetClutch = (state.Gear == 0 || input.Clutch01 > 0.5f)
                ? 0f
                : AetherMath.Clamp01((speedKph - 4f) / 38f + input.Throttle01 * 0.45f);
            state.ClutchEngagement01 = AetherMath.ExpSmooth(state.ClutchEngagement01, targetClutch, 18f, dt);

            float freeRevRpm = cfg.IdleRpm + input.Throttle01 * (cfg.RedlineRpm - cfg.IdleRpm) * 0.92f;
            float targetRpm = state.Gear == 0
                ? freeRevRpm
                : AetherMath.Lerp(MathF.Max(cfg.IdleRpm, freeRevRpm * 0.65f), wheelDrivenRpm, state.ClutchEngagement01);
            state.EngineRpm = AetherMath.Clamp(AetherMath.ExpSmooth(state.EngineRpm, targetRpm, 28f, dt), cfg.IdleRpm * 0.9f, cfg.RedlineRpm + 350f);

            // 2. Pit Limiter, 40 km/h Reverse Speed Cap & Multi-Mode Traction Control (TC)
            float effectiveThrottle = input.Throttle01;
            if (input.PitLimiterActive && speedKph > 79.2f)
                effectiveThrottle *= AetherMath.Clamp01((81.0f - speedKph) / 1.8f);
            bool reversingBackward = state.Gear == -1 && avgRearOmega < -0.5f;
            float reverseLimitBrakeNm = 0f;
            if (reversingBackward)
            {
                // Soft electronic throttle taper from 36 -> 40 km/h (mirrors pit limiter, frame-rate independent)
                if (speedKph > 36.0f)
                    effectiveThrottle *= AetherMath.Clamp01((40.0f - speedKph) / 4.0f);
                if (speedKph > 40.0f)
                    reverseLimitBrakeNm = AetherMath.Clamp((speedKph - 40.0f) * 320f, 0f, 1800f);
            }

            bool rlOffTrack = state.Wheels.RL.ContactSurface == SurfaceKind.Grass ||
                              state.Wheels.RL.ContactSurface == SurfaceKind.Gravel ||
                              state.Wheels.RL.ContactSurface == SurfaceKind.Astroturf;
            bool rrOffTrack = state.Wheels.RR.ContactSurface == SurfaceKind.Grass ||
                              state.Wheels.RR.ContactSurface == SurfaceKind.Gravel ||
                              state.Wheels.RR.ContactSurface == SurfaceKind.Astroturf;
            bool rearOffTrack = rlOffTrack || rrOffTrack;
            bool rearOnGravel = state.Wheels.RL.ContactSurface == SurfaceKind.Gravel || state.Wheels.RR.ContactSurface == SurfaceKind.Gravel;

            // 2D Friction-Circle Traction Control (Codemasters F1 25 / Real F1 ECU):
            // Combines rear longitudinal wheelspin AND rear lateral slip/yaw so corner-exit power stays planted on the edge,
            // while enforcing a minimum torque floor off-track so low-grip grass/gravel NEVER chokes the car to 6 km/h!
            float tcCut = 0f;
            if (input.TcMode != TcModeKind.Off && state.Gear >= 1 && effectiveThrottle > 0.05f)
            {
                float maxRearRaw = MathF.Max(state.Wheels.RL.SlipRatioRaw, state.Wheels.RR.SlipRatioRaw);
                float maxRearRelaxed = MathF.Max(state.Wheels.RL.SlipRatioRelaxed, state.Wheels.RR.SlipRatioRelaxed);
                float maxRearSlip = MathF.Max(maxRearRaw, maxRearRelaxed);
                float maxRearLatDeg = MathF.Max(MathF.Abs(state.Wheels.RL.SlipAngleRelaxedRad), MathF.Abs(state.Wheels.RR.SlipAngleRelaxedRad)) * AetherMath.Rad2Deg;
                float absYawDeg = MathF.Abs(state.YawSlipDeg);
                float latUsage01 = AetherMath.Clamp01(MathF.Max(maxRearLatDeg, absYawDeg) / 7.5f);

                bool useOffTrackAntiDonut = rearOffTrack && cfg.HandlingAssist != KernelHandlingAssistMode.SimRaw;
                float baseLongThresh = input.TcMode == TcModeKind.High ? 0.064f : (input.TcMode == TcModeKind.Medium ? 0.084f : 0.135f);
                if (rearOffTrack)
                {
                    if (useOffTrackAntiDonut)
                        baseLongThresh += rearOnGravel ? 0.09f : 0.06f; // Allow modest wheelspin to recover without spinning out
                    else
                        baseLongThresh += rearOnGravel ? 0.14f : 0.10f;
                }

                // Tighten allowable wheelspin smoothly as lateral cornering G rises (friction-circle protection)
                float dynLongThresh = baseLongThresh * (1f - latUsage01 * (useOffTrackAntiDonut ? 0.48f : (rearOffTrack ? 0.25f : 0.52f)));

                float longCut = maxRearSlip > dynLongThresh
                    ? AetherMath.Clamp01((maxRearSlip - dynLongThresh) / (useOffTrackAntiDonut ? 0.09f : (rearOffTrack ? 0.14f : 0.065f)))
                    : 0f;
                // Progressive corner-exit yaw guard (lets power-oversteer rotate cleanly up to 5.8 deg in TC:MED!)
                // In Default & MobileForgiving, escalate yaw-spin cut off-track so going wide onto grass/gravel doesn't loop into donuts.
                float yawTriggerDeg = input.TcMode == TcModeKind.High ? 4.6f : (input.TcMode == TcModeKind.Medium ? 5.8f : 10.5f);
                float yawCutGain = input.TcMode == TcModeKind.High ? 0.84f : (input.TcMode == TcModeKind.Medium ? 0.62f : 0.28f);
                if (useOffTrackAntiDonut)
                {
                    yawTriggerDeg = MathF.Min(yawTriggerDeg, 4.5f);
                    yawCutGain = MathF.Max(yawCutGain, rearOnGravel ? 0.98f : 0.88f);
                }
                else if (rearOffTrack)
                {
                    yawCutGain *= 0.40f;
                }
                float yawExitCut = (absYawDeg > yawTriggerDeg && speedKph > (useOffTrackAntiDonut ? 14f : 30f))
                    ? AetherMath.Clamp01((absYawDeg - yawTriggerDeg) / (useOffTrackAntiDonut ? 4.5f : 7.5f)) * yawCutGain
                    : 0f;

                tcCut = MathF.Max(longCut, yawExitCut);
                float maxCutStrength = (useOffTrackAntiDonut && absYawDeg > 6.0f)
                    ? 0.98f
                    : (input.TcMode == TcModeKind.High ? 0.96f : 0.90f);
                float tcScale = 1f - tcCut * maxCutStrength;
                if (rearOffTrack)
                {
                    float minFloor = cfg.TcOffTrackMinThrottleFloor > 0.01f
                        ? AetherMath.Clamp(cfg.TcOffTrackMinThrottleFloor, 0.15f, 1.0f)
                        : 0.35f;
                    // Gravel gets a slightly higher straight-line recovery floor when pointing straight
                    if (rearOnGravel)
                        minFloor = MathF.Max(minFloor, useOffTrackAntiDonut ? 0.42f : 0.62f);
                    // Smoothly ramp the floor down as sideways slip grows (prevents snap-re-spin torque cliff!)
                    if (useOffTrackAntiDonut)
                    {
                        float spinBlend = AetherMath.Clamp01((absYawDeg - 3.0f) / 7.0f);
                        minFloor = AetherMath.Lerp(minFloor, 0.04f, spinBlend);
                    }
                    tcScale = MathF.Max(tcScale, minFloor);
                }
                effectiveThrottle *= tcScale;
            }
            state.TcIntervention01 = AetherMath.ExpSmooth(state.TcIntervention01, tcCut, 28f, dt);

            // 3. Class-Authentic ICE Power Curve (AC power.lut override if imported, else F1 1.6L V6 Turbo vs GT3 BoP curve)
            float rpmNorm = AetherMath.Clamp01(AetherMath.InverseLerp(cfg.IdleRpm, cfg.RedlineRpm, state.EngineRpm));
            float iceCurve;
            if (cfg.HasCustomTorqueCurve)
            {
                float lutKw = cfg.CustomTorqueCurve.EvaluatePowerKw(state.EngineRpm);
                iceCurve = AetherMath.Clamp01(lutKw / MathF.Max(1f, cfg.MaxIcePowerKw));
            }
            else
            {
                iceCurve = isGt3
                    ? (0.28f + 0.72f * MathF.Pow(MathF.Sin(rpmNorm * AetherMath.Pi * 0.56f), 0.92f))
                    : (0.58f + 0.42f * MathF.Sin(rpmNorm * AetherMath.Pi * 0.64f));
            }
            float hasFuel = state.FuelKg > 0.01f ? 1f : 0f;
            float revCut = state.EngineRpm >= cfg.RedlineRpm ? 0.05f : 1f;
            // Authentic altitude air-density breathing: NA GT3 loses ~75% of density drop; F1 turbo compensates ~82% via boost
            float densRatio = AetherMath.Clamp(airDensityRatio, 0.60f, 1.25f);
            float altPowerScale = isGt3 ? AetherMath.Lerp(1f, densRatio, 0.75f) : AetherMath.Lerp(1f, densRatio, 0.18f);

            // 2026 FIA Turbocharger Spool Dynamics (electric torque-fill erases deep turbo lag on F1 launch)
            float turboDelivery = 1f;
            if (cfg.HasTurbocharger)
            {
                float targetBoost = effectiveThrottle * (0.28f + 0.72f * rpmNorm);
                float spoolMult = isGt3 ? 1.0f : 1.5f;
                float spoolRateHz = (targetBoost > state.TurboBoost01 ? (3.4f + 4.8f * rpmNorm) : 5.5f) * spoolMult;
                state.TurboBoost01 = AetherMath.ExpSmooth(state.TurboBoost01, targetBoost, spoolRateHz, dt);
                float baseBreath = isGt3 ? 0.46f : 0.68f;
                turboDelivery = baseBreath + (1f - baseBreath) * AetherMath.Clamp01(state.TurboBoost01 / MathF.Max(0.18f, targetBoost + 0.08f));
            }
            else
            {
                state.TurboBoost01 = 0f;
            }

            float icePowerKw = cfg.MaxIcePowerKw * iceCurve * altPowerScale * turboDelivery * effectiveThrottle * hasFuel * revCut;
            if (state.ShiftTimerS > 0f && state.Gear > 1) icePowerKw *= 0.86f; // Seamless torque-fill dip
            state.IcePowerKw = icePowerKw;

            // 2026 FIA fuel mass flow (~100 kg/h peak -> 0.0278 kg/s)
            if (state.FuelKg > 0f)
                state.FuelKg = MathF.Max(0f, state.FuelKg - (0.0022f + 0.0255f * (icePowerKw / MathF.Max(1f, cfg.MaxIcePowerKw))) * dt);

            // 4. 2026 FIA 350 kW MGU-K Deploy Taper (290 -> 355 kph) & Manual Override Mode (337 kph)
            float mgukKw = 0f;
            bool momActive = input.ManualOverrideMom && state.BatterySoc01 > 0.03f && effectiveThrottle > 0.65f && speedKph > 120f;
            state.ManualOverrideActive = momActive;
            state.IsClipping = false;

            if (cfg.HasHybridMguk && effectiveThrottle > 0.08f && input.Brake01 < 0.05f && state.Gear >= 1)
            {
                // FIA 2026 straight-line electrical deploy ramp-down above 290 kph (unless MOM active!)
                float fiaTaper = momActive
                    ? AetherMath.Clamp01((355f - speedKph) / 18f) // MOM holds full 350kW to 337 kph!
                    : AetherMath.Clamp01((355f - speedKph) / 65f);

                float modeScale = 0.84f;
                if (momActive || input.ErsMode == ErsModeKind.Overtake) modeScale = 1.00f;
                else if (input.ErsMode == ErsModeKind.Hotlap) modeScale = 0.96f;
                else if (input.ErsMode == ErsModeKind.Balanced) modeScale = 0.84f;
                else if (input.ErsMode == ErsModeKind.Harvest) modeScale = 0.30f;
                else if (input.ErsMode == ErsModeKind.None) modeScale = 0f;

                if (state.BatterySoc01 > 0.02f && modeScale > 0f)
                {
                    // Authentic F1 ECU lower-gear MGU-K torque shaping (punchy launch with TC keeping rear planted)
                    float gearDeployScale = state.Gear == 1 ? 0.78f : (state.Gear == 2 ? 0.94f : 1.0f);
                    // Suppress electric torque dump during off-track slides/wheelspin in Default & MobileForgiving
                    float offTrackErsScale = (rearOffTrack && cfg.HandlingAssist != KernelHandlingAssistMode.SimRaw)
                        ? AetherMath.Clamp01(1f - tcCut * 1.15f)
                        : 1f;
                    mgukKw = cfg.MaxMgukDeployKw * fiaTaper * modeScale * gearDeployScale * offTrackErsScale * effectiveThrottle;
                    state.BatterySoc01 = AetherMath.Clamp01(state.BatterySoc01 - (mgukKw * 0.001f * dt) / MathF.Max(0.5f, cfg.BatteryCapacityMj));
                }
                else if (modeScale > 0.3f && effectiveThrottle > 0.85f && speedKph > 220f)
                {
                    state.IsClipping = true;
                }
            }
            else if (cfg.HasHybridMguk && (input.Brake01 > 0.04f || effectiveThrottle < 0.05f) && speedKph > 40f && state.BatterySoc01 < 0.995f)
            {
                // MGU-K Kinetic Energy Regeneration under braking/coasting (gentle on lift-off so zero coasting snap-oversteer!)
                float harvestDemand = input.Brake01 > 0.04f ? AetherMath.Clamp01(input.Brake01 * 1.15f) : 0.07f;
                float harvestKw = cfg.MaxMgukHarvestKw * harvestDemand * AetherMath.Clamp01((speedKph - 35f) / 95f);
                mgukKw = -harvestKw;
                float harvestedMj = harvestKw * 0.001f * dt;
                state.BatterySoc01 = AetherMath.Clamp01(state.BatterySoc01 + harvestedMj / MathF.Max(0.5f, cfg.BatteryCapacityMj));
                state.LapHarvestedMj += harvestedMj;
            }
            state.MgukPowerKw = mgukKw;

            // 5. Rear Axle Drive Torque + Active Electronic Differential (RL & RR)
            float engineOmega = MathF.Max(120f, state.EngineRpm * (AetherMath.TwoPi / 60f));
            float engineTorqueNm = ((icePowerKw + MathF.Max(0f, mgukKw)) * 1000f) / engineOmega;
            float clutchEng = state.ClutchEngagement01;
            float engineBrakeDir = MathF.Tanh(avgRearOmega * 0.5f); // 0 at standstill, opposes actual wheel spin direction
            float engineBrakingNm = (1f - effectiveThrottle) * 42f * (state.EngineRpm / cfg.RedlineRpm) * clutchEng;
            float driveAxleNm = engineTorqueNm * totalRatio * 0.94f;
            float brakeAxleNm = -engineBrakingNm * MathF.Abs(totalRatio) * 0.94f * engineBrakeDir;
            float axleTorqueNm = state.Gear == 0 ? 0f : (driveAxleNm + brakeAxleNm);

            // 3-Stage Active Electronic Differential (Entry Braking / Mid-Corner Rotation / Exit Power-On) + Torque-Sensing Ramp
            float midLock = cfg.DiffMidCornerLock01 > 0.01f ? cfg.DiffMidCornerLock01 : 0.16f;
            float diffLock;
            if (effectiveThrottle > 0.08f)
                diffLock = AetherMath.Lerp(midLock, cfg.DiffPowerLock01, AetherMath.Clamp01(effectiveThrottle * 1.4f));
            else if (input.Brake01 > 0.08f)
                diffLock = AetherMath.Lerp(midLock, cfg.DiffCoastLock01, AetherMath.Clamp01(input.Brake01 * 1.3f));
            else
                diffLock = midLock; // Free-rolling mid-corner rotation

            float omegaDiff = state.Wheels.RL.AngularVelRadS - state.Wheels.RR.AngularVelRadS;
            float preloadNm = cfg.DiffPreloadNm > 0f ? cfg.DiffPreloadNm : 45f;
            float rearWheelI = cfg.RearWheelInertiaKgM2 > 0.1f ? cfg.RearWheelInertiaKgM2 : 1.46f;
            float safeDt = MathF.Max(0.0005f, dt);
            // Substep-safe active differential: exact exponential viscous decay + monotone-clamped
            // torque-sensing ramp so RL/RR speed differences NEVER oscillate or snap the car sideways.
            float torqueRampCap = preloadNm + MathF.Abs(axleTorqueNm) * diffLock * 0.34f;
            float viscousRate = (diffLock * 28f + preloadNm * 0.22f) / rearWheelI;
            float viscAlpha = 1f - MathF.Exp(-viscousRate * safeDt);
            float halfIByDt = (0.5f * rearWheelI) / safeDt;
            float viscousTerm = (omegaDiff * viscAlpha) * halfIByDt;
            float rampTerm = MathF.Tanh(omegaDiff * 0.45f) * torqueRampCap * 0.22f;
            float maxSafeLockNm = MathF.Min(MathF.Abs(omegaDiff) * halfIByDt * 0.85f, 1350f);
            float lockTransferNm = AetherMath.Clamp(viscousTerm + rampTerm, -maxSafeLockNm, maxSafeLockNm);

            driveTorqueNm.RL = 0.5f * axleTorqueNm - lockTransferNm;
            driveTorqueNm.RR = 0.5f * axleTorqueNm + lockTransferNm;

            // 6. Carbon-Carbon Brakes + F1 Brake Migration (BMIG) + True F1 2026 BBW + Smart ABS
            // Brake Migration shifts bias forward at peak pedal pressure, then migrates rearward as you trail-brake into apex!
            float bmigDelta = (cfg.BrakeMigrationPct * 0.01f) * AetherMath.SmoothStep(0.32f, 0.94f, input.Brake01);
            float frontBias = AetherMath.Clamp(cfg.BrakeBiasFront01 + bmigDelta, 0.50f, 0.68f);
            state.LiveBrakeBiasFront01 = frontBias;
            float totalFrontTargetNm = input.Brake01 * cfg.MaxFrontBrakeTorqueNm * (frontBias / 0.575f);
            float totalRearTargetNm = input.Brake01 * cfg.MaxRearBrakeTorqueNm * ((1f - frontBias) / 0.425f);

            // Dynamic F1 Brake-By-Wire load proportioning: bleeds rear torque as weight transfers forward so rears NEVER lock first!
            float frontAxleLoadN = state.Wheels.FL.NormalLoadN + state.Wheels.FR.NormalLoadN;
            float rearAxleLoadN = state.Wheels.RL.NormalLoadN + state.Wheels.RR.NormalLoadN;
            float totalAxleLoadN = frontAxleLoadN + rearAxleLoadN;
            if (totalAxleLoadN > 500f && input.Brake01 > 0.05f)
            {
                float rearLoadFrac = AetherMath.Clamp(rearAxleLoadN / totalAxleLoadN, 0.18f, 0.55f);
                // Allow controlled trail-brake weight transfer rotation while keeping rears composed
                float bbwLoadScale = AetherMath.Clamp(rearLoadFrac / 0.42f, 0.42f, 1.0f);
                totalRearTargetNm *= bbwLoadScale;
            }

            // Real F1 BBW: MGU-K regen REPLACES rear hydraulic pressure and NEVER exceeds totalRearTargetNm!
            float rearWheelOmega = MathF.Max(22f, MathF.Abs(avgRearOmega));
            float rawMgukPerWheelNm = mgukKw < 0f ? (-mgukKw * 500f) / rearWheelOmega : 0f;
            float cappedMgukPerWheelNm = input.Brake01 > 0.04f
                ? MathF.Min(rawMgukPerWheelNm, totalRearTargetNm * 0.85f)
                : MathF.Min(rawMgukPerWheelNm, 180f);
            float targetRearHydNm = MathF.Max(0f, totalRearTargetNm - cappedMgukPerWheelNm);
            state.FilteredRearHydBrakeNm = AetherMath.ExpSmooth(state.FilteredRearHydBrakeNm, targetRearHydNm, 32f, dt);

            float rearCombinedPerWheelNm = state.FilteredRearHydBrakeNm + cappedMgukPerWheelNm;

            float absMax = 0f;
            for (int i = 0; i < 4; i++)
            {
                bool isFront = i < 2;
                float reqBrake = isFront ? totalFrontTargetNm : rearCombinedPerWheelNm;

                // Real Kunos/iRacing Brake Disc Thermal Efficiency Curve (Carbon-Carbon F1 vs Cast-Iron GT3)
                float discT = state.Wheels[i].BrakeDiscTempC;
                float brakeThermalEff;
                if (isGt3)
                {
                    // GT3 Cast-Iron/Steel: strong cold bite (0.90x), optimal 260-640 C (1.00x), fades > 760 C
                    if (discT < 260f) brakeThermalEff = AetherMath.Lerp(0.90f, 1.00f, AetherMath.Clamp01((discT - 80f) / 180f));
                    else if (discT <= 640f) brakeThermalEff = 1.00f;
                    else brakeThermalEff = AetherMath.Lerp(1.00f, 0.70f, AetherMath.Clamp01((discT - 640f) / 260f));
                }
                else
                {
                    // F1 Carbon-Carbon: colder bite loss (0.78x < 260 C), optimal 420-780 C (1.00x), fades > 940 C
                    if (discT < 420f) brakeThermalEff = AetherMath.Lerp(0.78f, 1.00f, AetherMath.Clamp01((discT - 120f) / 300f));
                    else if (discT <= 780f) brakeThermalEff = 1.00f;
                    else brakeThermalEff = AetherMath.Lerp(1.00f, 0.74f, AetherMath.Clamp01((discT - 780f) / 280f));
                }
                reqBrake *= brakeThermalEff;
                if (input.AbsEnabled && input.Brake01 > 0.08f && speedKph > 8f)
                {
                    float slip = MathF.Min(state.Wheels[i].SlipRatioRaw, state.Wheels[i].SlipRatioRelaxed);
                    float absSlipAngleDeg = MathF.Abs(state.Wheels[i].SlipAngleRelaxedRad) * AetherMath.Rad2Deg;
                    float latLoadFrac = AetherMath.Clamp01((absSlipAngleDeg - 2.5f) / 10.0f);
                    float cornerFactor = cfg.AbsTrailBrakeCorneringFactor >= 0f
                        ? AetherMath.Clamp(cfg.AbsTrailBrakeCorneringFactor, 0f, 0.70f)
                        : 0.38f;

                    // Cornering-aware progressive motorsport ABS:
                    // Allows full straight-line threshold braking (~9.0-9.5% slip) and smoothly tightens
                    // threshold slip as lateral cornering load rises so trail braking preserves steering bite!
                    float baseAbsSlipThresh = isFront ? (isGt3 ? -0.090f : -0.095f) : -0.085f;
                    float absSlipThresh = baseAbsSlipThresh * (1f - latLoadFrac * cornerFactor);
                    float absWindow = isFront ? 0.070f : 0.064f;
                    if (slip < absSlipThresh)
                    {
                        float cut = AetherMath.Clamp01((-slip + absSlipThresh) / absWindow);
                        reqBrake *= (1f - cut * 0.90f);
                        if (cut > absMax) absMax = cut;
                    }
                    // Also cap braking torque to the wheel's live combined-slip traction budget so bumps/curbs never snap-lock
                    float wheelLoad = state.Wheels[i].NormalLoadN;
                    if (wheelLoad > 50f)
                    {
                        float latBudgetScale = 1f - latLoadFrac * (cornerFactor * 0.55f);
                        float maxGripTorqueNm = wheelLoad * (isFront ? 2.40f : 2.08f) * latBudgetScale * state.Wheels[i].EffectiveRadiusM;
                        if (reqBrake > maxGripTorqueNm)
                            reqBrake = maxGripTorqueNm;
                    }
                }
                if (reverseLimitBrakeNm > 0f)
                    reqBrake = MathF.Max(reqBrake, reverseLimitBrakeNm * (isFront ? 0.55f : 0.45f));
                brakeTorqueNm[i] = reqBrake;

                // Update carbon-carbon brake disc thermal state
                WheelSimState w = state.Wheels[i];
                w.AppliedBrakeTorqueNm = reqBrake;
                float brakePowerW = reqBrake * MathF.Abs(w.AngularVelRadS);
                float heatRate = brakePowerW * 0.00048f;
                float ductCool = 0.72f + AetherMath.Clamp01(cfg.BrakeDuctCooling01) * 0.56f;
                float coolRate = (w.BrakeDiscTempC - cfg.AmbientTempC) * (0.016f + 0.00085f * speedMps) * densRatio * ductCool;
                w.BrakeDiscTempC = AetherMath.Clamp(w.BrakeDiscTempC + (heatRate - coolRate) * dt, cfg.AmbientTempC, 1180f);
                state.Wheels[i] = w;
            }
            state.AbsIntervention01 = AetherMath.ExpSmooth(state.AbsIntervention01, absMax, 24f, dt);
        }
    }
}
