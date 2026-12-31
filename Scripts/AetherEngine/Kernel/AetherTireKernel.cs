using System;
using System.Numerics;
using System.Runtime.CompilerServices;

namespace Aether.Kernel
{
    /// <summary>
    /// Phase 1 Sim-Grade Headless Tire Kernel (LMU / ACC / iRacing MF6.1 + Brush Hybrid, tuned for F1 25/RR3 forgiveness).
    /// Features:
    /// - 4-wide hardware SIMD precomputation (load sensitivity, thermal/pressure crown factors) via AetherSimd4
    /// - OptimalHotPressureBar crown-shape grip, sidewall stiffness & relaxation-length coupling
    /// - 60/40 Carcass-vs-Tread thermal grip split with asymmetric overheating cliff
    /// - 3-zone lateral thermal diffusion (Inner <-> Center <-> Outer) + brake-to-rim gas & inner-shoulder radiation
    /// - Load-scaled & pressure-scaled transient relaxation-length slip dynamics
    /// - Off-line marble pickup & clean-groove shedding, aquaplaning, graining, blistering, flat-spots & dirt
    /// Zero allocations, zero UnityEngine dependencies.
    /// </summary>
    public static class AetherTireKernel
    {
        public struct CompoundSpec
        {
            public float BaseMuX;
            public float BaseMuY;
            public float OptimalTempC;
            public float TempWindowC;
            public float ColdPressureBar;
            public float OptimalHotPressureBar;
            public float WearRateScale;
            public float WetDrainageMm;      // Max water depth before severe hydroplaning
            public float WetGripFloor;
            public float RelaxationLenXM;
            public float RelaxationLenYM;
            public float VerticalStiffnessNPerM;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static CompoundSpec GetCompoundSpec(CompoundKind compound, bool isRear)
        {
            // Firm planted grip balance: subtle +5% F1 grip bump with slightly stronger rear bias; GT3 unchanged
            bool isGt3Compound = compound == CompoundKind.Gt3DryDhe || compound == CompoundKind.Gt3WetWhb;
            float rearBoost = isGt3Compound
                ? (isRear ? 1.032f : 1.020f)
                : (isRear ? 1.092f : 1.070f);
            float kVert = isRear ? 328000f : 302000f;

            switch (compound)
            {
                case CompoundKind.C1Hard:
                    return new CompoundSpec { BaseMuX = 1.93f * rearBoost, BaseMuY = 1.97f * rearBoost, OptimalTempC = 104f, TempWindowC = 24f, ColdPressureBar = 1.48f, OptimalHotPressureBar = 1.66f, WearRateScale = 0.65f, WetDrainageMm = 0.8f, WetGripFloor = 0.42f, RelaxationLenXM = 0.24f, RelaxationLenYM = 0.32f, VerticalStiffnessNPerM = kVert };
                case CompoundKind.C2HardMid:
                    return new CompoundSpec { BaseMuX = 2.01f * rearBoost, BaseMuY = 2.05f * rearBoost, OptimalTempC = 100f, TempWindowC = 23f, ColdPressureBar = 1.46f, OptimalHotPressureBar = 1.64f, WearRateScale = 0.80f, WetDrainageMm = 0.8f, WetGripFloor = 0.43f, RelaxationLenXM = 0.23f, RelaxationLenYM = 0.30f, VerticalStiffnessNPerM = kVert };
                case CompoundKind.C4Soft:
                    return new CompoundSpec { BaseMuX = 2.18f * rearBoost, BaseMuY = 2.22f * rearBoost, OptimalTempC = 92f,  TempWindowC = 21f, ColdPressureBar = 1.42f, OptimalHotPressureBar = 1.60f, WearRateScale = 1.32f, WetDrainageMm = 0.8f, WetGripFloor = 0.45f, RelaxationLenXM = 0.21f, RelaxationLenYM = 0.27f, VerticalStiffnessNPerM = kVert };
                case CompoundKind.C5HyperSoft:
                    return new CompoundSpec { BaseMuX = 2.27f * rearBoost, BaseMuY = 2.32f * rearBoost, OptimalTempC = 88f,  TempWindowC = 19f, ColdPressureBar = 1.40f, OptimalHotPressureBar = 1.58f, WearRateScale = 1.65f, WetDrainageMm = 0.8f, WetGripFloor = 0.46f, RelaxationLenXM = 0.20f, RelaxationLenYM = 0.26f, VerticalStiffnessNPerM = kVert };
                case CompoundKind.Intermediate:
                    return new CompoundSpec { BaseMuX = 1.70f * rearBoost, BaseMuY = 1.75f * rearBoost, OptimalTempC = 72f,  TempWindowC = 26f, ColdPressureBar = 1.38f, OptimalHotPressureBar = 1.54f, WearRateScale = 1.15f, WetDrainageMm = 3.6f, WetGripFloor = 0.78f, RelaxationLenXM = 0.26f, RelaxationLenYM = 0.34f, VerticalStiffnessNPerM = kVert * 0.94f };
                case CompoundKind.FullWet:
                    return new CompoundSpec { BaseMuX = 1.52f * rearBoost, BaseMuY = 1.57f * rearBoost, OptimalTempC = 58f,  TempWindowC = 28f, ColdPressureBar = 1.34f, OptimalHotPressureBar = 1.48f, WearRateScale = 1.05f, WetDrainageMm = 7.5f, WetGripFloor = 0.88f, RelaxationLenXM = 0.28f, RelaxationLenYM = 0.36f, VerticalStiffnessNPerM = kVert * 0.90f };
                case CompoundKind.Gt3DryDhe:
                    // ACC / LMU Pirelli P Zero DHE GT3 Slick (26.8 PSI = 1.85 bar hot sweet spot, 78-88C window)
                    return new CompoundSpec { BaseMuX = 1.72f * rearBoost, BaseMuY = 1.76f * rearBoost, OptimalTempC = 82f,  TempWindowC = 20f, ColdPressureBar = 1.54f, OptimalHotPressureBar = 1.85f, WearRateScale = 0.55f, WetDrainageMm = 0.9f, WetGripFloor = 0.48f, RelaxationLenXM = 0.34f, RelaxationLenYM = 0.42f, VerticalStiffnessNPerM = isRear ? 262000f : 246000f };
                case CompoundKind.Gt3WetWhb:
                    // ACC Pirelli Cinturato WHB GT3 Wet
                    return new CompoundSpec { BaseMuX = 1.43f * rearBoost, BaseMuY = 1.47f * rearBoost, OptimalTempC = 55f,  TempWindowC = 26f, ColdPressureBar = 1.50f, OptimalHotPressureBar = 1.78f, WearRateScale = 0.72f, WetDrainageMm = 7.0f, WetGripFloor = 0.86f, RelaxationLenXM = 0.36f, RelaxationLenYM = 0.44f, VerticalStiffnessNPerM = isRear ? 242000f : 228000f };
                case CompoundKind.C3Medium:
                default:
                    return new CompoundSpec { BaseMuX = 2.10f * rearBoost, BaseMuY = 2.14f * rearBoost, OptimalTempC = 96f,  TempWindowC = 22f, ColdPressureBar = 1.44f, OptimalHotPressureBar = 1.62f, WearRateScale = 1.00f, WetDrainageMm = 0.8f, WetGripFloor = 0.44f, RelaxationLenXM = 0.22f, RelaxationLenYM = 0.28f, VerticalStiffnessNPerM = kVert };
            }
        }

        /// <summary>
        /// 4-Wide Hardware SIMD Precompute for all 4 wheels (load sensitivity + pressure crown grip)
        /// executed once per substep in a single ARM64 NEON / x86 SSE register pass.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void PrecomputeSimd4(
            in Corner4<WheelSimState> wheels,
            float optHotFrontBar,
            float optHotRearBar,
            out Vector4 loadSens4,
            out Vector4 pressureCrown4)
        {
            Vector4 fz4 = new Vector4(wheels.FL.NormalLoadN, wheels.FR.NormalLoadN, wheels.RL.NormalLoadN, wheels.RR.NormalLoadN);
            loadSens4 = AetherSimd4.LoadSensitivity4(fz4, 3775f);

            Vector4 p4 = new Vector4(wheels.FL.PressureBar, wheels.FR.PressureBar, wheels.RL.PressureBar, wheels.RR.PressureBar);
            Vector4 opt4 = new Vector4(optHotFrontBar, optHotFrontBar, optHotRearBar, optHotRearBar);
            Vector4 pDeltaNorm = (p4 - opt4) * (1f / 0.26f);
            // Forgiving crown plateau: 1.00x at optimal hot pressure, smoothly tapers to 0.88x when severely over/under-inflated
            pressureCrown4 = new Vector4(0.88f) + new Vector4(0.12f) * AetherSimd4.FastGaussian4(pDeltaNorm);
        }

        /// <summary>
        /// Evaluates one tyre corner for a single deterministic substep.
        /// Updates WheelSimState forces, load/pressure-scaled relaxed slips, 3-zone thermal gradients,
        /// carcass/rim gas temps, pressure crown, marbles, wear, and SAT.
        /// </summary>
        public static void StepCorner(
            ref WheelSimState w,
            in WheelContactSample contact,
            in CompoundSpec spec,
            float baseRadiusM,
            float vLongMps,
            float vLatMps,
            float ambientTempC,
            float optimalHotPressureBar,
            float brakeDuctCooling01,
            float precomputedLoadSens,
            float precomputedPressureCrown,
            float airDensityRatio,
            float standingWaterDragN,
            bool isLeft,
            float puncture01,
            float dt,
            KernelHandlingAssistMode assistMode = KernelHandlingAssistMode.SimRaw,
            float offTrackSpeedDragScale = 1f)
        {
            float optHotBar = optimalHotPressureBar > 0.5f ? optimalHotPressureBar : spec.OptimalHotPressureBar;
            float pDeltaFromOpt = w.PressureBar - optHotBar;
            float pressureStiffScale = AetherMath.Clamp(1f + pDeltaFromOpt * 0.42f, 0.78f, 1.24f);
            w.DynamicVerticalStiffnessNPerM = spec.VerticalStiffnessNPerM * pressureStiffScale;
            w.PressureGripMult = precomputedPressureCrown;

            // 1. Dynamic loaded radius (centrifugal growth + thermal pressure + vertical deflection)
            float pressureDeltaCold = w.PressureBar - spec.ColdPressureBar;
            float centrifugalGrowth = 4.6e-8f * w.AngularVelRadS * w.AngularVelRadS;
            float unLoadedRadius = baseRadiusM + centrifugalGrowth + pressureDeltaCold * 0.0045f - puncture01 * 0.032f;
            w.EffectiveRadiusM = MathF.Max(0.24f, unLoadedRadius - w.TyreDeflectionM * 0.35f);

            if (!contact.HasContact || w.NormalLoadN <= 1f)
            {
                w.ForceLongN = 0f;
                w.ForceLatN = 0f;
                w.SelfAligningTorqueNm = 0f;
                w.CombinedUtilization = 0f;
                w.SlipRatioRaw = 0f;
                w.SlipAngleRawRad = 0f;
                w.SlipRatioRelaxed = AetherMath.ExpSmooth(w.SlipRatioRelaxed, 0f, 18f, dt);
                w.SlipAngleRelaxedRad = AetherMath.ExpSmooth(w.SlipAngleRelaxedRad, 0f, 18f, dt);
                w.Hydroplane01 = 0f;
                CoolUnloadedTire(ref w, MathF.Abs(vLongMps), ambientTempC, airDensityRatio, dt);
                return;
            }

            // 2. Contact-patch slip kinematics with low-speed numerical denominator stabilizer
            float wheelSurfVel = w.AngularVelRadS * w.EffectiveRadiusM;
            float absVLong = MathF.Abs(vLongMps);
            float denomLong = MathF.Max(absVLong, MathF.Max(MathF.Abs(wheelSurfVel), 2.2f));
            float rawKappa = AetherMath.Clamp((wheelSurfVel - vLongMps) / denomLong, -1.5f, 1.5f);

            float denomLat = MathF.Max(absVLong, 2.6f);
            float rawAlpha = MathF.Atan2(-vLatMps, denomLat);

            w.SlipRatioRaw = rawKappa;
            w.SlipAngleRawRad = rawAlpha;

            // 3. Load-Scaled & Pressure-Scaled Transient Relaxation-Length ODE (MF6.1 compliant turn-in!)
            // Higher aero vertical load increases patch length; higher pressure stiffens carcass -> shorter relaxation length
            float fz = w.NormalLoadN;
            float loadNorm = MathF.Max(0.12f, fz / 3775f);
            float sqrtLoad = MathF.Sqrt(loadNorm);
            float invSqrtPress = 1f / MathF.Sqrt(pressureStiffScale);
            float dynRelaxX = AetherMath.Clamp(spec.RelaxationLenXM * (0.62f + 0.38f * sqrtLoad) * invSqrtPress, 0.10f, 0.55f);
            float dynRelaxY = AetherMath.Clamp(spec.RelaxationLenYM * (0.58f + 0.42f * sqrtLoad) * invSqrtPress, 0.14f, 0.68f);

            float relaxSpeed = MathF.Max(absVLong, 3.0f);
            float rateX = MathF.Min(relaxSpeed / dynRelaxX, 145f);
            float rateY = MathF.Min(relaxSpeed / dynRelaxY, 145f);
            w.SlipRatioRelaxed = AetherMath.ExpSmooth(w.SlipRatioRelaxed, rawKappa, rateX, dt);
            w.SlipAngleRelaxedRad = AetherMath.ExpSmooth(w.SlipAngleRelaxedRad, rawAlpha, rateY, dt);

            float slipVelX = wheelSurfVel - vLongMps;
            float slipVelY = -vLatMps;
            w.SlipVelocityMps = MathF.Sqrt(slipVelX * slipVelX + slipVelY * slipVelY);

            // 4. 60/40 Carcass-vs-Tread Thermal Grip Split with Asymmetric Overheating Cliff
            float meanTreadC = (w.TempInnerC + w.TempCenterC + w.TempOuterC) * 0.3333333f;
            float treadDiff = meanTreadC - spec.OptimalTempC;
            // Asymmetric cliff: overheating drops grip faster than cold tyres (greasy overheated surface feel!)
            float treadWin = treadDiff > 0f ? MathF.Max(7f, spec.TempWindowC * 0.74f) : MathF.Max(9f, spec.TempWindowC * 1.15f);
            float treadGauss = AetherMath.FastGaussian((treadDiff / treadWin) * 0.68f);
            float treadMult = AetherMath.Clamp(0.68f + 0.34f * treadGauss, 0.64f, 1.02f);

            float carcassOptC = spec.OptimalTempC - 4f;
            float carcassDiff = w.TempCarcassC - carcassOptC;
            float carcassWin = carcassDiff > 0f ? MathF.Max(8f, spec.TempWindowC * 0.80f) : MathF.Max(10f, spec.TempWindowC * 1.25f);
            float carcassGauss = AetherMath.FastGaussian((carcassDiff / carcassWin) * 0.64f);
            float carcassMult = AetherMath.Clamp(0.72f + 0.30f * carcassGauss, 0.68f, 1.02f);

            w.ThermalTreadMult = treadMult;
            w.ThermalCarcassMult = carcassMult;
            float thermalMult = carcassMult * 0.60f + treadMult * 0.40f;
            w.ThermalGripMult = thermalMult;

            // Wear cliff past 82% wear + graining/blistering loss
            float wearCliff = w.Wear01 > 0.82f ? (w.Wear01 - 0.82f) * 1.45f : w.Wear01 * 0.14f;
            float wearMult = AetherMath.Clamp(1f - wearCliff - w.Graining01 * 0.14f - w.Blistering01 * 0.18f, 0.45f, 1f);

            // Water depth & aquaplaning (quadratic with speed above critical drainage depth)
            float hydro = 0f;
            float wetGripMult = 1f;
            if (contact.WaterDepthMm > 0.05f)
            {
                float depthRatio = contact.WaterDepthMm / MathF.Max(0.5f, spec.WetDrainageMm);
                float speedRatio = AetherMath.Clamp01((absVLong - 22f) / 55f);
                hydro = AetherMath.Clamp01(depthRatio * speedRatio * speedRatio * 0.85f);
                wetGripMult = AetherMath.Lerp(1f, spec.WetGripFloor, AetherMath.Clamp01(depthRatio * 0.65f)) * (1f - hydro * 0.65f);
            }
            w.Hydroplane01 = hydro;

            // Dirt pick-up on grass/gravel + off-line marble pick-up on dirty asphalt
            if (contact.Surface == SurfaceKind.Grass || contact.Surface == SurfaceKind.Gravel)
            {
                w.DirtContamination01 = AetherMath.Clamp01(w.DirtContamination01 + absVLong * dt * 0.045f);
            }
            else if (contact.Surface == SurfaceKind.MainAsphalt || contact.Surface == SurfaceKind.RunoffAsphalt)
            {
                // Scrub dirt off 2x faster on clean tarmac so off-track excursions recover crisply
                w.DirtContamination01 = AetherMath.Clamp01(w.DirtContamination01 - absVLong * dt * 0.040f);
                if (contact.RubberGroove01 < 0.25f && contact.WaterDepthMm < 0.2f && absVLong > 14f)
                    w.MarbleContamination01 = AetherMath.Clamp01(w.MarbleContamination01 + absVLong * dt * 0.0028f * (0.25f - contact.RubberGroove01));
                else if (contact.RubberGroove01 >= 0.40f || contact.WaterDepthMm >= 0.2f)
                    w.MarbleContamination01 = AetherMath.Clamp01(w.MarbleContamination01 - absVLong * dt * 0.0095f);
            }

            // Max dirt grip loss capped at -12% (down from -24%) so grass stays steerable and recoverable
            float dirtMult = 1f - w.DirtContamination01 * 0.12f - w.MarbleContamination01 * 0.075f;
            float grooveMult = 1f + contact.RubberGroove01 * 0.055f;
            float punctureMult = 1f - puncture01 * 0.58f;

            // 5. Load-sensitive Magic Formula 6.1 peak friction (SIMD precomputed loadSens + pressureCrown)
            // Tier-scaled post-peak curve softening: SimRaw stays 100% pure; Default & MobileForgiving drop off progressively instead of snapping!
            float slidingDecayRate = assistMode == KernelHandlingAssistMode.MobileForgiving
                ? 0.0046f
                : (assistMode == KernelHandlingAssistMode.CodemastersEdge ? 0.0062f : 0.0082f);
            float slidingDecay = 1f / (1f + slidingDecayRate * w.SlipVelocityMps);
            float envMult = contact.GripScale * thermalMult * precomputedPressureCrown * wearMult * wetGripMult * dirtMult * grooveMult * punctureMult * precomputedLoadSens * slidingDecay;

            // Authentic Kunos/iRacing camber-dependent lateral peak grip
            float effNegCamber = -w.DynamicCamberDeg;
            float camberGripMult = effNegCamber >= 0f
                ? (1f + 0.036f * AetherMath.FastGaussian((effNegCamber - 2.3f) / 1.8f) - MathF.Max(0f, effNegCamber - 4.8f) * 0.025f)
                : AetherMath.Clamp(1f + effNegCamber * 0.045f, 0.84f, 1f);

            float muX = spec.BaseMuX * envMult;
            float muY = spec.BaseMuY * envMult * camberGripMult;

            // 6. Pure Magic Formula Curves (X & Y) — SimRaw unchanged; Default & MobileForgiving widen peak slip plateau & flatten post-peak cliff
            float cx = 1.49f;
            float cy = 1.50f;
            float ex = -0.06f;
            float ey = -0.08f;
            float bxScale = 31.5f;
            float byScale = 32.5f;
            float gXFloor = 0.64f;
            float gYFloor = 0.66f;
            float gXCoupling = 3.9f;
            float gYCoupling = 3.5f;

            if (assistMode == KernelHandlingAssistMode.CodemastersEdge)
            {
                // Default mode: progressive, predictable drop-off past peak slip
                cx = 1.34f;
                cy = 1.35f;
                ex = -0.40f;
                ey = -0.45f;
                bxScale = 29.0f;
                byScale = 30.0f;
                gXFloor = 0.70f;
                gYFloor = 0.72f;
                gXCoupling = 3.4f;
                gYCoupling = 3.1f;
            }
            else if (assistMode == KernelHandlingAssistMode.MobileForgiving)
            {
                // Mobile Forgiving: wider peak-grip window & smooth catchable tail for touch/tilt inputs
                cx = 1.24f;
                cy = 1.25f;
                ex = -0.60f;
                ey = -0.64f;
                bxScale = 26.8f;
                byScale = 27.6f;
                gXFloor = 0.76f;
                gYFloor = 0.78f;
                gXCoupling = 2.95f;
                gYCoupling = 2.75f;
            }

            float Bx = bxScale / (cx * MathF.Max(0.4f, muX));
            float By = byScale / (cy * MathF.Max(0.4f, muY));

            float xArg = Bx * w.SlipRatioRelaxed;
            float mfX = MathF.Sin(cx * MathF.Atan(xArg - ex * (xArg - MathF.Atan(xArg))));

            float camberRad = w.DynamicCamberDeg * AetherMath.Deg2Rad;
            float camberSign = isLeft ? 1f : -1f;
            float camberRollScale = AetherMath.Clamp01(absVLong / 1.5f);
            float alphaEff = w.SlipAngleRelaxedRad + camberRad * camberSign * 0.045f * camberRollScale;
            float yArg = By * alphaEff;
            float mfY = MathF.Sin(cy * MathF.Atan(yArg - ey * (yArg - MathF.Atan(yArg))));

            // 7. Combined-Slip Friction Ellipse (holds firmly in trail-braking corners, progressive breakaway at the limit)
            float gX = MathF.Cos(0.95f * MathF.Atan(gXCoupling * MathF.Abs(w.SlipAngleRelaxedRad)));
            float gY = MathF.Cos(0.98f * MathF.Atan(gYCoupling * MathF.Abs(w.SlipRatioRelaxed)));
            gX = MathF.Max(gXFloor, gX);
            gY = MathF.Max(gYFloor, gY);

            float fx = fz * muX * mfX * gX;
            float fy = fz * muY * mfY * gY;

            // Rolling resistance (asphalt + speed-scaled grass/gravel sinkage drag + under-inflation hysteresis drag)
            // Moderate at low speed so the car always pulls free (70-100 km/h on grass, 45-60 km/h on gravel),
            // ramping up strongly at high speed so corner cutting is punished.
            bool isOffTrackSurface = contact.Surface == SurfaceKind.Grass ||
                                     contact.Surface == SurfaceKind.Gravel ||
                                     contact.Surface == SurfaceKind.Astroturf;
            float speedSinkageMult = 1f;
            if (isOffTrackSurface)
            {
                float sinkBase = contact.Surface == SurfaceKind.Gravel ? 0.52f : (contact.Surface == SurfaceKind.Grass ? 0.45f : 0.65f);
                float sinkSlope = contact.Surface == SurfaceKind.Gravel ? 0.145f : (contact.Surface == SurfaceKind.Grass ? 0.068f : 0.055f);
                float dragScale = offTrackSpeedDragScale > 0.001f ? offTrackSpeedDragScale : 1f;
                speedSinkageMult = (sinkBase + absVLong * sinkSlope) * dragScale;
            }
            float underInflDrag = 1f + MathF.Max(0f, -pDeltaFromOpt) * 0.45f;
            float crr = 0.0135f * contact.RollingDragScale * speedSinkageMult * underInflDrag * (1f + puncture01 * 4.5f);
            float rollingResN = fz * crr * MathF.Tanh(vLongMps * 0.8f);
            // Asymmetric spatial puddle displacement drag opposes rolling direction
            float waterDragSignedN = standingWaterDragN * MathF.Tanh(vLongMps * 0.5f);
            fx -= (rollingResN + waterDragSignedN);

            // Flat-spot 1-per-rev vibration harmonic
            if (w.FlatSpot01 > 0.01f && absVLong > 4f)
            {
                float vib = MathF.Sin(w.SpinAngleRad) * w.FlatSpot01 * 0.08f * fz;
                fy += vib * 0.15f;
            }

            w.ForceLongN = AetherMath.Sanitize(fx);
            w.ForceLatN = AetherMath.Sanitize(fy);

            float peakCap = MathF.Max(1f, fz * MathF.Max(muX, muY));
            w.CombinedUtilization = AetherMath.Clamp01(MathF.Sqrt(fx * fx + fy * fy) / peakCap);

            // 8. Pneumatic Trail + Mechanical Caster Trail -> Authentic Self-Aligning Torque (Mz)
            float contactHalfLen = 0.095f * sqrtLoad;
            float trailDrop = MathF.Cos(1.18f * MathF.Atan(9.8f * MathF.Abs(w.SlipAngleRelaxedRad)));
            float pneumaticTrail = contactHalfLen * 0.44f * trailDrop;
            float mechanicalCasterTrail = 0.022f;
            w.SelfAligningTorqueNm = AetherMath.Sanitize(-fy * (pneumaticTrail + mechanicalCasterTrail));

            // 9. 3-Zone Lateral Diffusion + Brake-to-Rim Gas & Inner-Shoulder Thermal Integration
            UpdateThermalAndWear(ref w, in contact, in spec, fz, absVLong, ambientTempC, airDensityRatio, pDeltaFromOpt, brakeDuctCooling01, isLeft, dt);
        }

        private static void UpdateThermalAndWear(
            ref WheelSimState w,
            in WheelContactSample contact,
            in CompoundSpec spec,
            float fz,
            float speedMps,
            float ambientTempC,
            float airDensityRatio,
            float pDeltaFromOpt,
            float brakeDuctCooling01,
            bool isLeft,
            float dt)
        {
            // Friction power P = |Fx * Vsx| + |Fy * Vsy| + carcass hysteresis flexing
            // Calibrated so dry push laps sit at 90-108C tread / 86-102C carcass, overdrive peaks >125C,
            // and wet running cools cleanly into the 58-72C Inter/Wet window.
            float frictionPowerW = (MathF.Abs(w.ForceLongN) + MathF.Abs(w.ForceLatN)) * w.SlipVelocityMps;
            float hysteresisPowerW = fz * speedMps * (0.0042f + MathF.Max(0f, -pDeltaFromOpt) * 0.0035f);
            float heatInputCPerS = (frictionPowerW * 0.00012f + hysteresisPowerW * 0.00105f);

            // Shoulder vs Center distribution from dynamic camber + lateral load + toe + pressure crown shape
            float camberBias = w.DynamicCamberDeg * 0.065f;
            float latNorm = AetherMath.Clamp(w.ForceLatN / MathF.Max(800f, fz * 1.8f), -1f, 1f) * (isLeft ? 1f : -1f);
            float outerBias = AetherMath.Clamp(camberBias + latNorm * 0.20f + w.ToeDeg * 0.03f, -0.42f, 0.42f);

            // Over-inflation concentrates heat in the center rib; under-inflation scrubs inner & outer shoulders
            float centerCrownShift = AetherMath.Clamp(pDeltaFromOpt * 0.35f, -0.14f, 0.16f);
            float wCenter = AetherMath.Clamp(0.34f + centerCrownShift, 0.20f, 0.52f);
            float shoulderPool = 1f - wCenter;
            float wInner = shoulderPool * (0.5f - outerBias * 0.72f);
            float wOuter = shoulderPool - wInner;

            // Convective air cooling + wet track evaporative cooling + carcass conduction + lateral I-M-O diffusion
            float densScale = AetherMath.Clamp(airDensityRatio, 0.60f, 1.35f);
            float airCool = (0.011f + 0.00062f * speedMps) * densScale * (1f + contact.WaterDepthMm * 0.065f);
            float trackCool = 0.013f + contact.WaterDepthMm * 0.0055f;
            const float condToCarcass = 0.16f;
            const float latDiff = 0.28f; // Lateral conduction across I <-> M <-> O ribs

            // Brake-to-Rim & Inner-Shoulder radiation (modulated by BrakeDuctCooling01)
            float ductRadScale = 1f - AetherMath.Clamp01(brakeDuctCooling01) * 0.52f;
            float brakeExcessC = MathF.Max(0f, w.BrakeDiscTempC - 240f);
            float brakeRadiateTotal = brakeExcessC * 0.0018f * ductRadScale;

            float tI = w.TempInnerC;
            float tC = w.TempCenterC;
            float tO = w.TempOuterC;
            float tCarc = w.TempCarcassC;

            float dTi = heatInputCPerS * wInner * 3f + brakeRadiateTotal * 0.48f
                        - (tI - ambientTempC) * airCool - (tI - contact.TrackTempC) * trackCool
                        - (tI - tCarc) * condToCarcass + (tC - tI) * latDiff;
            float dTc = heatInputCPerS * wCenter * 3f
                        - (tC - ambientTempC) * airCool - (tC - contact.TrackTempC) * trackCool
                        - (tC - tCarc) * condToCarcass + ((tI - tC) + (tO - tC)) * latDiff;
            float dTo = heatInputCPerS * wOuter * 3f
                        - (tO - ambientTempC) * airCool - (tO - contact.TrackTempC) * trackCool
                        - (tO - tCarc) * condToCarcass + (tC - tO) * latDiff;

            w.TempInnerC = AetherMath.Clamp(tI + dTi * dt, ambientTempC - 5f, 175f);
            w.TempCenterC = AetherMath.Clamp(tC + dTc * dt, ambientTempC - 5f, 175f);
            w.TempOuterC = AetherMath.Clamp(tO + dTo * dt, ambientTempC - 5f, 175f);

            float avgTread = (w.TempInnerC + w.TempCenterC + w.TempOuterC) * 0.3333333f;
            w.TempCarcassC = AetherMath.Clamp(
                tCarc + ((avgTread - tCarc) * 0.12f + brakeRadiateTotal * 0.38f - (tCarc - ambientTempC) * 0.0045f) * dt,
                ambientTempC - 5f, 165f);

            // Internal Rim/Nitrogen Gas Temperature (heated by brake radiation + carcass -> drives Ideal Gas Law pressure!)
            float rimGas = w.RimGasTempC > 1f ? w.RimGasTempC : tCarc * 0.92f;
            float dRimGas = (w.TempCarcassC - rimGas) * 0.10f + brakeRadiateTotal * 0.52f - (rimGas - ambientTempC) * (0.0035f + 0.00022f * speedMps);
            w.RimGasTempC = AetherMath.Clamp(rimGas + dRimGas * dt, ambientTempC - 5f, 155f);

            // Ideal Gas Law pressure rise (P = P0 * T_gas_K / T_ambient_K)
            float targetBar = spec.ColdPressureBar * ((w.RimGasTempC + 273.15f) / (ambientTempC + 273.15f));
            w.PressureBar = AetherMath.ExpSmooth(w.PressureBar, targetBar, 0.75f, dt);

            // Abrasion wear + flat-spotting under lockup + graining/blistering
            float wearRate = (frictionPowerW * 1.15e-8f + speedMps * 1.2e-6f) * spec.WearRateScale;
            w.Wear01 = AetherMath.Clamp01(w.Wear01 + wearRate * dt);

            if (w.SlipRatioRaw < -0.55f && speedMps > 18f && fz > 1200f)
                w.FlatSpot01 = AetherMath.Clamp01(w.FlatSpot01 + dt * 0.14f);

            if (avgTread < spec.OptimalTempC - 20f && w.CombinedUtilization > 0.72f)
                w.Graining01 = AetherMath.Clamp01(w.Graining01 + dt * 0.006f);
            else if (avgTread >= spec.OptimalTempC - 8f)
                w.Graining01 = AetherMath.Clamp01(w.Graining01 - dt * 0.004f);

            if (w.TempCarcassC > spec.OptimalTempC + 22f)
                w.Blistering01 = AetherMath.Clamp01(w.Blistering01 + dt * 0.008f);
        }

        private static void CoolUnloadedTire(ref WheelSimState w, float speedMps, float ambientTempC, float airDensityRatio, float dt)
        {
            float cool = (0.012f + 0.00065f * speedMps) * AetherMath.Clamp(airDensityRatio, 0.60f, 1.35f);
            w.TempInnerC = AetherMath.ExpSmooth(w.TempInnerC, ambientTempC, cool, dt);
            w.TempCenterC = AetherMath.ExpSmooth(w.TempCenterC, ambientTempC, cool, dt);
            w.TempOuterC = AetherMath.ExpSmooth(w.TempOuterC, ambientTempC, cool, dt);
            w.TempCarcassC = AetherMath.ExpSmooth(w.TempCarcassC, ambientTempC, cool * 0.35f, dt);
            w.RimGasTempC = AetherMath.ExpSmooth(w.RimGasTempC, ambientTempC, cool * 0.25f, dt);
        }
    }
}
