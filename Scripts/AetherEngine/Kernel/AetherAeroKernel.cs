using System;
using System.Runtime.CompilerServices;

namespace Aether.Kernel
{
    /// <summary>
    /// Phase 2 6-DOF Active Aero & 2D Ride-Height Ground-Effect Venturi Kernel.
    /// Models:
    /// - True relative 3D airspeed (chassis velocity minus live 3D wind + gusts) and live moist-air density rho
    /// - Independent Front Wing, Venturi Throat, Underfloor/Diffuser, Rear Wing, Z/X Active Aero
    /// - Flow-reattachment stall hysteresis (45ms collapse / 75ms reattachment -> authentic porpoising only when slammed)
    /// - Center-of-Pressure (CoP) drag height pitch torque + weathercock yaw sideforce & stabilizing yaw moment
    /// - Dirty-air wake slipstream & multi-zone mechanical wing/floor damage penalties
    /// Zero allocations, zero UnityEngine dependencies.
    /// </summary>
    public static class AetherAeroKernel
    {
        public struct AeroOutput
        {
            public float FrontDownforceN;
            public float RearDownforceN;
            public float DragN;
            public float SideForceLocalN;      // Crosswind / aero yaw lateral force in body-local X
            public float PitchTorqueLocalNm;   // CoP drag-height pitch moment (nose-lift / rear squat)
            public float YawTorqueLocalNm;     // Rear-wing / fin weathercock stabilizing yaw moment
            public float BalanceFrontPct;
            public bool IsStalled;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static AeroOutput Evaluate(
            ref ChassisSimState state,
            in CarConfig2026 cfg,
            AeroModeKind requestedMode,
            Vec3 airVelLocalMps,
            float liveAirDensityKgM3,
            float pitchDeg,
            float rollDeg,
            float dt)
        {
            // Hydraulic active aero flap actuation (snaps closed ~0.08s back to Z-Mode on turn-in/braking; disabled on FIA GT3)
            float targetBlend = (cfg.HasActiveAero && requestedMode == AeroModeKind.XModeLowDrag) ? 1f : 0f;
            float flapRate = targetBlend < state.ActiveAeroBlend01 ? 12.5f : 3.8f;
            state.ActiveAeroBlend01 = cfg.HasActiveAero
                ? AetherMath.MoveTowards(state.ActiveAeroBlend01, targetBlend, dt * flapRate)
                : 0f;

            float airSpeedSq = airVelLocalMps.X * airVelLocalMps.X + airVelLocalMps.Z * airVelLocalMps.Z;
            float airSpeedMps = MathF.Sqrt(airSpeedSq);
            float forwardAirMps = MathF.Max(0f, airVelLocalMps.Z);

            if (!AetherMath.IsFinite(airSpeedMps) || airSpeedMps < 1.5f)
            {
                state.DownforceFrontN = 0f;
                state.DownforceRearN = 0f;
                state.TotalDragN = 0f;
                state.AeroSideForceN = 0f;
                state.AeroPitchTorqueNm = 0f;
                state.AeroYawTorqueNm = 0f;
                state.AeroBalanceFrontPct = 46f;
                state.FloorStallBlend01 = AetherMath.ExpSmooth(state.FloorStallBlend01, 0f, 14f, dt);
                state.IsAeroStalled = false;
                return default;
            }

            float rho = liveAirDensityKgM3 > 0.5f ? liveAirDensityKgM3 : cfg.AirDensityKgM3;
            float qForward = 0.5f * rho * forwardAirMps * forwardAirMps;
            float qTotal = 0.5f * rho * airSpeedSq;
            float aeroYawRad = MathF.Atan2(airVelLocalMps.X, MathF.Max(1.0f, MathF.Abs(airVelLocalMps.Z)));
            float aeroYawDeg = aeroYawRad * AetherMath.Rad2Deg;

            float frh = MathF.Max(0.001f, state.FrontRideHeightM);
            float rrh = MathF.Max(0.001f, state.RearRideHeightM);
            float minRh = MathF.Min(frh, rrh);

            // 1. Blend Z-Mode (High Downforce) <-> X-Mode (Low Drag Straight-Line)
            float b = state.ActiveAeroBlend01;
            float fwClA = AetherMath.Lerp(cfg.ZFrontWingClA, cfg.XFrontWingClA, b);
            float flClA = AetherMath.Lerp(cfg.ZFloorClA, cfg.XFloorClA, b);
            float rwClA = AetherMath.Lerp(cfg.ZRearWingClA, cfg.XRearWingClA, b);
            float cdA = AetherMath.Lerp(cfg.ZDragCdA, cfg.XDragCdA, b);

            // 2. Front Wing ground-proximity suction + stall bleed below 12mm
            float fwDelta = (frh - 0.022f) / 0.022f;
            float fwGroundGain = 1f + 0.16f * AetherMath.FastGaussian(fwDelta);
            if (frh < 0.012f)
                fwGroundGain *= AetherMath.Lerp(0.84f, 1.0f, frh / 0.012f);

            // 3. 2D Venturi Throat + Rear Diffuser efficiency map
            float throatD = (frh - cfg.OptimalVenturiHeightM * 0.85f) / 0.032f;
            float diffD = (rrh - cfg.OptimalVenturiHeightM * 1.15f) / 0.044f;
            float floorEff = 0.45f * AetherMath.FastGaussian(throatD) + 0.55f * AetherMath.FastGaussian(diffD);
            float rakeGain = 1f + AetherMath.Clamp(pitchDeg * 0.042f, -0.08f, 0.09f);
            float rollSeal = 1f - AetherMath.Clamp01(MathF.Abs(rollDeg) * 0.016f);

            // Ground-effect Venturi stall with authentic flow-reattachment hysteresis
            // (45ms stall collapse vs 75ms reattachment lag -> realistic porpoising only if ride height slams < AeroStallHeightM)
            float targetStall01 = 0f;
            if (minRh < cfg.AeroStallHeightM)
            {
                float ratio = AetherMath.Clamp01(minRh / MathF.Max(0.001f, cfg.AeroStallHeightM));
                targetStall01 = 1f - ratio * ratio;
            }
            float stallRateHz = targetStall01 > state.FloorStallBlend01 ? 22f : 13.5f;
            state.FloorStallBlend01 = AetherMath.ExpSmooth(state.FloorStallBlend01, targetStall01, stallRateHz, dt);
            bool stalled = state.FloorStallBlend01 > 0.15f;
            float stallMult = AetherMath.Lerp(1f, 0.58f, state.FloorStallBlend01);

            // 4. Aerodynamic yaw-angle efficiency drop & dirty-air wake slipstream
            float absAeroYaw = MathF.Abs(aeroYawDeg);
            float yawEff = 1f - AetherMath.Clamp01((absAeroYaw - 2.5f) / 28f) * 0.28f;
            float dirty = AetherMath.Clamp01(state.DirtyAirFactor01);
            float dirtyFrontMult = 1f - dirty * 0.24f;
            float dirtyFloorMult = 1f - dirty * 0.14f;
            float slipstreamDragMult = 1f - dirty * 0.18f;

            // 5. Mechanical wing/floor damage aero loss + broken-wing drag spike
            float fwDmg = state.Damage.TotalFrontWingDamage01;
            float rwDmg = state.Damage.RearWing01;
            float flDmg = state.Damage.FloorPlank01;

            float fwForce = qForward * fwClA * fwGroundGain * yawEff * dirtyFrontMult * (1f - fwDmg * 0.62f);
            float floorForce = qForward * flClA * floorEff * rakeGain * rollSeal * stallMult * yawEff * dirtyFloorMult * (1f - flDmg * 0.35f);
            float rwForce = qForward * rwClA * yawEff * (1f - dirty * 0.08f) * (1f - rwDmg * 0.65f);

            // Floor Center-of-Pressure longitudinal migration with pitch/rake
            float rakeSensitivity = cfg.HasActiveAero ? 2.2f : 3.4f;
            float baseSplit = cfg.HasActiveAero ? 0.41f : 0.44f;
            float floorFrontSplit = AetherMath.Clamp(baseSplit + (rrh - frh) * rakeSensitivity, 0.32f, 0.54f);
            float totalFront = AetherMath.Sanitize(fwForce + floorForce * floorFrontSplit);
            float totalRear = AetherMath.Sanitize(rwForce + floorForce * (1f - floorFrontSplit));

            // Induced drag + damage parasitic drag + stall drag
            float inducedCdA = (totalFront + totalRear) / MathF.Max(1f, qForward) * 0.042f;
            float damageDragMult = 1f + fwDmg * 0.12f + rwDmg * 0.10f + flDmg * 0.08f;
            float totalDrag = AetherMath.Sanitize(qTotal * (cdA + inducedCdA) * slipstreamDragMult * damageDragMult * (1f + state.FloorStallBlend01 * 0.06f));

            // 6. CoP Drag-Height Pitch Moment + Crosswind/Yaw Sideforce & Stabilizing Fin Yaw Moment
            // Drag acts above CoM (y_CoP ~ 0.52m F1 / 0.68m GT3 -> gentle high-speed nose-lift / rear-squat pitch torque)
            float copHeightAboveComM = cfg.HasActiveAero ? 0.24f : 0.30f;
            float pitchTorqueNm = AetherMath.Sanitize(-totalDrag * copHeightAboveComM);

            // Aero sideforce (Cy * sin(beta)) & balanced weathercock stabilizing yaw moment (allows genuine high-speed slip!)
            float sinBeta = MathF.Sin(AetherMath.Clamp(aeroYawRad, -0.65f, 0.65f));
            float sideAreaCyA = cfg.HasActiveAero ? 0.65f : 0.86f;
            float sideForceLocalN = AetherMath.Sanitize(-qTotal * sideAreaCyA * sinBeta);
            // Center of lateral aero pressure sits ~0.38m behind CoM -> planted high-speed stability while still allowing controlled slip
            float yawMomentArmM = cfg.HasActiveAero ? 0.38f : 0.32f;
            float yawTorqueLocalNm = AetherMath.Sanitize(-sideForceLocalN * yawMomentArmM);

            float sumDf = totalFront + totalRear;
            float balPct = sumDf > 1f ? (totalFront / sumDf) * 100f : 46f;

            state.DownforceFrontN = totalFront;
            state.DownforceRearN = totalRear;
            state.TotalDragN = totalDrag;
            state.AeroSideForceN = sideForceLocalN;
            state.AeroPitchTorqueNm = pitchTorqueNm;
            state.AeroYawTorqueNm = yawTorqueLocalNm;
            state.AeroBalanceFrontPct = balPct;
            state.IsAeroStalled = stalled;

            return new AeroOutput
            {
                FrontDownforceN = totalFront,
                RearDownforceN = totalRear,
                DragN = totalDrag,
                SideForceLocalN = sideForceLocalN,
                PitchTorqueLocalNm = pitchTorqueNm,
                YawTorqueLocalNm = yawTorqueLocalNm,
                BalanceFrontPct = balPct,
                IsStalled = stalled
            };
        }
    }
}
