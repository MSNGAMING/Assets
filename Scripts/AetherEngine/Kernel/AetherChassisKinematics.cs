using System;
using System.Runtime.CompilerServices;

namespace Aether.Kernel
{
    /// <summary>
    /// Headless F1 Double-Wishbone / Pushrod / Heave Third-Spring Suspension & Steering Kinematics Kernel.
    /// Separates pitch/ride-height control (heave spring) from roll stiffness (corner torsion + ARB),
    /// with dual-stage slow/fast dampers, progressive rubber packers, series tyre compliance, and Ackermann geometry.
    /// Zero allocations, zero UnityEngine dependencies.
    /// </summary>
    public static class AetherChassisKinematics
    {
        /// <summary>
        /// Fuel-burn Center-of-Mass shift: fuel tank sits behind driver; burning 100 kg shifts CoM
        /// slightly forward (+0.032m) and lowers CoM height (-0.016m) for sharper qualifying balance.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Vec3 ComputeDynamicComLocal(in CarConfig2026 cfg, float fuelKg)
        {
            float maxFuel = MathF.Max(1f, cfg.MaxFuelKg);
            float fuelDelta01 = AetherMath.Clamp01(fuelKg / maxFuel) - 0.5f; // -0.5 (empty) .. +0.5 (full)
            return new Vec3(
                cfg.CenterOfMassLocalM.X,
                cfg.CenterOfMassLocalM.Y + fuelDelta01 * 0.018f,
                cfg.CenterOfMassLocalM.Z - fuelDelta01 * 0.036f);
        }

        /// <summary>Fuel-burn moment of inertia scaling (low-fuel quali car rotates ~10% crisper).</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Vec3 ComputeDynamicInertia(in CarConfig2026 cfg, float fuelKg)
        {
            float maxFuel = MathF.Max(1f, cfg.MaxFuelKg);
            float fuelFrac = AetherMath.Clamp01(fuelKg / maxFuel);
            float scale = 0.94f + 0.11f * fuelFrac;
            return cfg.InertiaDiagonalKgM2 * scale;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static float ComputeSpeedSteerLimitDeg(in CarConfig2026 cfg, float speedMps)
        {
            // Physics-exact optimal-slip steering limit:
            // At low speed (< 45 kph) grants full hairpin lock (28 deg).
            // At medium/high speed, caps front wheel angle to geometric turn angle + optimal Pirelli peak slip angle (~7.5-9.5 deg)
            // so full steering input on phone/keyboard puts the fronts DEAD ON 100% peak lateral grip instead of over-scrubbing!
            float speedKph = speedMps * 3.6f;
            float t = AetherMath.Clamp01((speedKph - 45f) / 215f);
            float curved = t * t * (3f - 2f * t);
            float baseLimit = AetherMath.Lerp(cfg.MaxSteerDegLowSpeed, cfg.MaxSteerDegHighSpeed, curved);

            if (cfg.HandlingAssist != KernelHandlingAssistMode.SimRaw && speedMps > 14f)
            {
                float maxLatG = cfg.VehicleClass == VehicleClassKind.Formula2026 ? 44f : 25f;
                float kinDeg = MathF.Atan((maxLatG * cfg.WheelbaseM) / MathF.Max(100f, speedMps * speedMps)) * AetherMath.Rad2Deg;
                // Allow authentic high-speed slip headroom so full steering can provoke progressive slides & trail-brake oversteer
                float hiSpeedBlend = AetherMath.Clamp01((speedKph - 90f) / 190f);
                float optSlipHeadroom = cfg.VehicleClass == VehicleClassKind.Formula2026
                    ? AetherMath.Lerp(9.8f, 6.8f, hiSpeedBlend)
                    : AetherMath.Lerp(10.4f, 7.4f, hiSpeedBlend);
                return MathF.Min(baseLimit, kinDeg + optSlipHeadroom);
            }
            return baseLimit;
        }

        /// <summary>Ackermann front-wheel steering angle (radians) + static/bump toe.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static float ComputeWheelSteerRad(
            in CarConfig2026 cfg,
            bool isFront,
            bool isLeft,
            float steerNorm,
            float counterSteerAssistDeg,
            float speedMps,
            float compressionM,
            float suspensionDamage01)
        {
            float baseToeDeg = isFront ? cfg.FrontToeDeg : cfg.RearToeDeg;
            // Subtle realistic bump-steer toe change (0.12 deg per 30mm compression)
            float bumpToeDeg = (compressionM * 4.0f) * (isFront ? -1f : 0.6f);
            // Bent suspension pull from severe barrier impacts (SimRaw full pull; forgiving presets ignore minor brushes
            // so glancing a kerb or wall never causes mysterious permanent pulling to one side)
            float damageToeDeg = 0f;
            if (cfg.HandlingAssist == KernelHandlingAssistMode.SimRaw && suspensionDamage01 > 0.08f)
                damageToeDeg = suspensionDamage01 * (isLeft ? -2.2f : 2.2f);
            else if (cfg.HandlingAssist == KernelHandlingAssistMode.CodemastersEdge && suspensionDamage01 > 0.50f)
                damageToeDeg = (suspensionDamage01 - 0.50f) * (isLeft ? -1.0f : 1.0f);
            float totalToeDeg = (baseToeDeg + bumpToeDeg) * (isLeft ? 1f : -1f) + damageToeDeg;

            if (!isFront)
                return totalToeDeg * AetherMath.Deg2Rad;

            float maxDeg = ComputeSpeedSteerLimitDeg(in cfg, speedMps);
            float centerDeg = AetherMath.Clamp(steerNorm * maxDeg + counterSteerAssistDeg, -maxDeg, maxDeg);
            float ackScale = 1f;
            bool isInside = (centerDeg > 0f && !isLeft) || (centerDeg < 0f && isLeft);
            if (MathF.Abs(centerDeg) > 0.05f)
            {
                ackScale = isInside ? (1f + cfg.AckermannFactor * 0.45f) : (1f - cfg.AckermannFactor * 0.35f);
            }
            return (centerDeg * ackScale + totalToeDeg) * AetherMath.Deg2Rad;
        }

        /// <summary>Evaluates all 4 corners including coupled Heave Third-Spring and Anti-Roll Bar forces.</summary>
        public static void SolveAllCorners(
            ref ChassisSimState state,
            in CarConfig2026 cfg,
            in Corner4<WheelContactSample> contacts,
            float steerNorm,
            float speedMps,
            float dt)
        {
            // Pass 1: compute raw suspension compression & continuous rigid-body damper velocities for all 4 corners
            // Codemasters F1 25 Dynamic Counter-Steer Assist (0% in SimRaw -> pure AC/iRacing!)
            // Gently nudges front wheels into an oversteer slide proportional to yaw slip so mobile drivers catch snaps naturally
            float targetCsDeg = 0f;
            if (cfg.HandlingAssist != KernelHandlingAssistMode.SimRaw && speedMps > 9.5f)
            {
                float absYaw = MathF.Abs(state.YawSlipDeg);
                bool isForgiving = cfg.HandlingAssist == KernelHandlingAssistMode.MobileForgiving;
                float strength = isForgiving
                    ? (cfg.ForgivingAssistStrength >= 0.001f ? AetherMath.Clamp(cfg.ForgivingAssistStrength, 0f, 2f) : 1f)
                    : (cfg.DefaultAssistStrength >= 0.001f ? AetherMath.Clamp(cfg.DefaultAssistStrength, 0f, 2f) : 1f);
                float csTriggerDeg = isForgiving ? 3.8f : 5.4f;
                if (absYaw > csTriggerDeg && strength > 0.001f)
                {
                    float csGain = (isForgiving ? 0.72f : 0.44f) * strength;
                    float csCap = (isForgiving ? 10.5f : 7.0f) * MathF.Min(1.4f, 0.5f + 0.5f * strength);
                    // Positive YawSlipDeg (tail sliding left, velocity pointing right) -> counter-steer right (+)
                    float excessDeg = absYaw - csTriggerDeg;
                    targetCsDeg = AetherMath.Clamp(MathF.Sign(state.YawSlipDeg) * excessDeg * csGain, -csCap, csCap);
                }
            }
            state.CounterSteerAssistDeg = AetherMath.ExpSmooth(state.CounterSteerAssistDeg, targetCsDeg, 16f, dt);

            Quat qBody = state.RotationWorld;
            Vec3 dynComLocal = ComputeDynamicComLocal(in cfg, state.FuelKg);
            Vec3 comWorld = state.PositionWorld + qBody.Rotate(dynComLocal);
            for (int i = 0; i < 4; i++)
            {
                bool isFront = i < 2;
                bool isLeft = (i == 0 || i == 2);
                WheelSimState w = state.Wheels[i];
                WheelContactSample c = contacts[i];
                float baseRadius = isFront ? cfg.FrontWheelRadiusM : cfg.RearWheelRadiusM;
                float prevComp = w.CompressionM;

                if (c.HasContact)
                {
                    float targetSpringLen = c.HitDistanceM - baseRadius;
                    // Allow raw compression beyond MaxCompressionM so progressive bump-stops generate hard restoring force (never sinks!)
                    float rawComp = cfg.RestSpringLengthM - targetSpringLen;
                    float comp = AetherMath.Clamp(rawComp, -cfg.MaxDroopM, cfg.MaxCompressionM + 0.14f);

                    // Continuous Kunos/iRacing-grade corner damper velocity from rigid-body kinematics (noise-free across substeps!)
                    Vec3 mountWorld = state.PositionWorld + qBody.Rotate(cfg.WheelMountLocalM[i]);
                    Vec3 cornerVelWorld = state.LinearVelWorld + Vec3.Cross(state.AngularVelWorld, mountWorld - comWorld);
                    float kinVel = -Vec3.Dot(cornerVelWorld, c.SurfaceNormalWorld);
                    w.CompressionVelMps = AetherMath.Clamp(kinVel, -6.5f, 6.5f);
                    w.CompressionM = comp;
                    w.Grounded = true;
                    w.ContactSurface = c.Surface;
                }
                else
                {
                    // Rebound smoothly toward max droop when airborne
                    float targetComp = -cfg.MaxDroopM;
                    float nextComp = AetherMath.MoveTowards(prevComp, targetComp, 2.2f * dt);
                    w.CompressionVelMps = (nextComp - prevComp) / MathF.Max(1e-5f, dt);
                    w.CompressionM = nextComp;
                    w.Grounded = false;
                    w.ContactSurface = SurfaceKind.Air;
                }

                float dmg = state.Damage.SuspensionDamage01[i];
                w.SteerAngleRad = ComputeWheelSteerRad(in cfg, isFront, isLeft, steerNorm, state.CounterSteerAssistDeg, speedMps, w.CompressionM, dmg);
                float baseCamber = isFront ? cfg.FrontStaticCamberDeg : cfg.RearStaticCamberDeg;
                float camberGain = isFront ? cfg.FrontCamberGainDegPerM : cfg.RearCamberGainDegPerM;
                w.DynamicCamberDeg = baseCamber + w.CompressionM * camberGain - dmg * 4.5f;
                w.ToeDeg = isFront ? cfg.FrontToeDeg : cfg.RearToeDeg;

                float visualComp = AetherMath.Clamp(w.CompressionM, -cfg.MaxDroopM, cfg.MaxCompressionM);
                float currentSpringLen = cfg.RestSpringLengthM - visualComp;
                Vec3 mount = cfg.WheelMountLocalM[i];
                w.HubLocalM = new Vec3(mount.X, mount.Y - currentSpringLen, mount.Z);

                state.Wheels[i] = w;
            }

            // Pass 2: coupled axle Heave Third-Spring + Anti-Roll Bar + Dual-Stage Damper + Packers
            SolveAxlePair(ref state, in cfg, 0, 1, isFront: true);
            SolveAxlePair(ref state, in cfg, 2, 3, isFront: false);

            // Compute live chassis front & rear ride heights above ground
            float frontCompAvg = 0.5f * (state.Wheels.FL.CompressionM + state.Wheels.FR.CompressionM);
            float rearCompAvg = 0.5f * (state.Wheels.RL.CompressionM + state.Wheels.RR.CompressionM);
            float frontTyreDefAvg = 0.5f * (state.Wheels.FL.TyreDeflectionM + state.Wheels.FR.TyreDeflectionM);
            float rearTyreDefAvg = 0.5f * (state.Wheels.RL.TyreDeflectionM + state.Wheels.RR.TyreDeflectionM);

            // 2026 FIA static ride height ~48mm front, ~64mm rear minus compression & tyre deflection
            state.FrontRideHeightM = MathF.Max(0.002f, 0.048f - frontCompAvg - frontTyreDefAvg * 0.5f);
            state.RearRideHeightM = MathF.Max(0.002f, 0.064f - rearCompAvg - rearTyreDefAvg * 0.5f);
        }

        private static void SolveAxlePair(ref ChassisSimState state, in CarConfig2026 cfg, int leftIdx, int rightIdx, bool isFront)
        {
            WheelSimState wl = state.Wheels[leftIdx];
            WheelSimState wr = state.Wheels[rightIdx];

            float kCorner = isFront ? cfg.FrontCornerSpringNPerM : cfg.RearCornerSpringNPerM;
            float kHeave = isFront ? cfg.FrontHeaveSpringNPerM : cfg.RearHeaveSpringNPerM;
            float kArb = isFront ? cfg.FrontArbNPerM : cfg.RearArbNPerM;
            float packerGap = isFront ? cfg.FrontPackerGapM : cfg.RearPackerGapM;
            float baseKTyre = AetherTireKernel.GetCompoundSpec(isFront ? cfg.FrontCompound : cfg.RearCompound, !isFront).VerticalStiffnessNPerM;
            float kTyreL = wl.DynamicVerticalStiffnessNPerM > 10000f ? wl.DynamicVerticalStiffnessNPerM : baseKTyre;
            float kTyreR = wr.DynamicVerticalStiffnessNPerM > 10000f ? wr.DynamicVerticalStiffnessNPerM : baseKTyre;

            // Heave (average axle compression) resists aerodynamic pitch/squat without stiffening single-wheel kerb ride!
            float heaveComp = 0.5f * (wl.CompressionM + wr.CompressionM);
            float heaveForcePerSide = MathF.Max(0f, heaveComp) * kHeave * 0.5f;

            // Anti-Roll Bar transfers load across the axle proportional to (compL - compR)
            float arbDelta = wl.CompressionM - wr.CompressionM;
            float arbForceL = arbDelta * kArb;
            float arbForceR = -arbForceL;

            // Exact analytical static corner preload from actual mass + CoM longitudinal balance
            // (guarantees 0.0 mm static sink/drop on spawn for both Formula 2026 and all GT3 classes)
            float totalMassKg = cfg.DryMassKg + state.FuelKg;
            float wheelbase = MathF.Max(0.5f, cfg.FrontAxleZLocalM - cfg.RearAxleZLocalM);
            Vec3 dynCom = ComputeDynamicComLocal(in cfg, state.FuelKg);
            float frontWeightFrac = AetherMath.Clamp((dynCom.Z - cfg.RearAxleZLocalM) / wheelbase, 0.25f, 0.75f);
            float axleWeightFrac = isFront ? frontWeightFrac : (1f - frontWeightFrac);
            float staticCornerPreloadN = 0.5f * totalMassKg * AetherMath.GravityMps2 * axleWeightFrac;

            SolveSingleCornerForce(ref wl, in cfg, isFront, kCorner, kTyreL, packerGap, staticCornerPreloadN, heaveForcePerSide + arbForceL);
            SolveSingleCornerForce(ref wr, in cfg, isFront, kCorner, kTyreR, packerGap, staticCornerPreloadN, heaveForcePerSide + arbForceR);

            state.Wheels[leftIdx] = wl;
            state.Wheels[rightIdx] = wr;
        }

        private static void SolveSingleCornerForce(
            ref WheelSimState w,
            in CarConfig2026 cfg,
            bool isFront,
            float kCorner,
            float kTyre,
            float packerGap,
            float preloadN,
            float coupledAxleForceN)
        {
            if (!w.Grounded)
            {
                w.NormalLoadN = 0f;
                w.TyreDeflectionM = 0f;
                return;
            }

            // Series compliance of corner spring and tyre sidewall
            float kEff = (kCorner * kTyre) / MathF.Max(1f, kCorner + kTyre);
            // Exact analytical static preload holds car at neutral ride height at rest
            float springN = preloadN + w.CompressionM * kEff + coupledAxleForceN;

            // Progressive rubber packer / bump-stop engagement (compliant over kerbs — never catapults chassis)
            float packerDampN = 0f;
            if (w.CompressionM > packerGap)
            {
                float pDefl = w.CompressionM - packerGap;
                springN += cfg.PackerStiffnessNPerM * pDefl * (1f + 6f * pDefl);
                if (w.CompressionVelMps > 0f)
                {
                    float eng01 = AetherMath.Clamp01(pDefl / 0.006f);
                    packerDampN = 3800f * w.CompressionVelMps * eng01;
                }
            }

            // Dual-stage bump / rebound damper (slow body-control + high-speed kerb blow-off valve)
            float v = w.CompressionVelMps;
            float absV = MathF.Abs(v);
            float cSlow = v >= 0f
                ? (isFront ? cfg.FrontBumpSlowNsPerM : cfg.RearBumpSlowNsPerM)
                : (isFront ? cfg.FrontReboundSlowNsPerM : cfg.RearReboundSlowNsPerM);
            float cFast = v >= 0f
                ? (isFront ? cfg.FrontBumpFastNsPerM : cfg.RearBumpFastNsPerM)
                : (isFront ? cfg.FrontReboundFastNsPerM : cfg.RearReboundFastNsPerM);

            float dampN;
            if (absV <= cfg.DamperKneeVelMps)
                dampN = v * cSlow;
            else
                dampN = MathF.Sign(v) * (cfg.DamperKneeVelMps * cSlow + (absV - cfg.DamperKneeVelMps) * cFast);

            // Tyre sidewall hysteresis damping + packer damping
            dampN += v * 480f + packerDampN;

            float maxCornerLoadN = MathF.Min(21000f, MathF.Max(8500f, preloadN * 5.2f));
            float fz = AetherMath.Clamp(AetherMath.Sanitize(springN + dampN), 0f, maxCornerLoadN);
            w.NormalLoadN = fz;
            w.TyreDeflectionM = AetherMath.Clamp(fz / MathF.Max(10000f, kTyre), 0f, 0.048f);
        }
    }
}
