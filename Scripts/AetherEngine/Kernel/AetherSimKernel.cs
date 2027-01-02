using System;
using System.Numerics;
using System.Runtime.CompilerServices;

namespace Aether.Kernel
{
    /// <summary>
    /// Master Headless Zero-GC 6-DOF Simulation Kernel (Kunos 333-400 Hz / iRacing 360 Hz Architecture).
    /// Orchestrates Suspension Kinematics, 2D Ride-Height Active Aero, Brush+MF6.1 Tires, 2026 Power Unit + BBW,
    /// Glancing Barrier Collisions, and Symplectic Rigid-Body Integration with double-buffered interpolation.
    /// Zero heap allocations per step, zero UnityEngine dependencies.
    /// </summary>
    public struct AetherSimKernel
    {
        public CarConfig2026 Config;
        public EnvironmentConfig EnvConfig;
        public EnvironmentSimState EnvState;
        public ChassisSimState State;
        public SimRenderSnapshot PrevSnapshot;
        public SimRenderSnapshot CurrSnapshot;
        public double SimTimeS;
        public uint TickIndex;
        public float FixedStepS;
        public float AccumulatorS;

        public AetherKernelFullState CaptureFullState()
        {
            var full = new AetherKernelFullState
            {
                TickIndex = TickIndex,
                SimTimeS = SimTimeS,
                EnvState = EnvState,
                State = State
            };
            full.StateHash64 = AetherStateSerializer.ComputeStateHash64(in full);
            return full;
        }

        public ulong ComputeStateHash64()
        {
            var full = new AetherKernelFullState
            {
                TickIndex = TickIndex,
                SimTimeS = SimTimeS,
                EnvState = EnvState,
                State = State
            };
            return AetherStateSerializer.ComputeStateHash64(in full);
        }

        public void Initialize(in CarConfig2026 config, Vec3 startPosWorld, Quat startRotWorld, bool startWithBlankets = true)
        {
            Config = config;
            EnvConfig = EnvironmentConfig.CreateDefaultEuropeanDaylight();
            EnvConfig.AmbientTempC = config.AmbientTempC;
            EnvState = new EnvironmentSimState
            {
                AirDensityKgM3 = AetherEnvironmentKernel.ComputeMoistAirDensityKgM3(EnvConfig.AltitudeM, EnvConfig.AmbientTempC, EnvConfig.RelativeHumidity01),
                AirDensityRatio = 1f,
                LiveTrackTempC = -99f,
                LiveRubberGroove01 = EnvConfig.BaseRubberGroove01,
                LiveWindWorldMps = EnvConfig.BaseWindWorldMps
            };
            EnvState.AirDensityRatio = EnvState.AirDensityKgM3 / AetherEnvironmentKernel.StandardAirDensityKgM3;
            SimTimeS = 0.0;
            TickIndex = 0u;
            FixedStepS = 1f / 333f; // Kunos-grade 333 Hz deterministic core (tunable to 250-400 Hz)
            AccumulatorS = 0f;

            State = default;
            State.PositionWorld = startPosWorld;
            State.RotationWorld = startRotWorld.Normalized();
            State.Gear = 1;
            State.EngineRpm = config.IdleRpm;
            State.ClutchEngagement01 = 1f;
            State.BatterySoc01 = 0.92f;
            State.FuelKg = MathF.Min(config.MaxFuelKg, 55f);
            State.FrontRideHeightM = 0.048f;
            State.RearRideHeightM = 0.064f;
            State.AeroBalanceFrontPct = 46f;

            for (int i = 0; i < 4; i++)
            {
                bool isRear = i >= 2;
                var spec = AetherTireKernel.GetCompoundSpec(isRear ? config.RearCompound : config.FrontCompound, isRear);
                float initTemp = startWithBlankets ? MathF.Min(92f, spec.OptimalTempC - 4f) : config.AmbientTempC;
                WheelSimState w = default;
                w.HubLocalM = config.WheelMountLocalM[i] - new Vec3(0f, config.RestSpringLengthM, 0f);
                w.EffectiveRadiusM = isRear ? config.RearWheelRadiusM : config.FrontWheelRadiusM;
                w.TempInnerC = initTemp;
                w.TempCenterC = initTemp;
                w.TempOuterC = initTemp;
                w.TempCarcassC = initTemp * 0.92f;
                w.RimGasTempC = initTemp * 0.88f;
                w.PressureBar = spec.ColdPressureBar * ((w.RimGasTempC + 273.15f) / (config.AmbientTempC + 273.15f));
                w.PressureGripMult = 1f;
                w.ThermalCarcassMult = 1f;
                w.ThermalTreadMult = 1f;
                w.DynamicVerticalStiffnessNPerM = spec.VerticalStiffnessNPerM;
                w.BrakeDiscTempC = 180f;
                w.ThermalGripMult = 1f;
                State.Wheels[i] = w;
            }

            CaptureSnapshot(out CurrSnapshot);
            PrevSnapshot = CurrSnapshot;
        }

        /// <summary>
        /// Advances one deterministic physics substep (zero GC allocations).
        /// Set integrateBody = true for fully standalone 6-DOF motion, or false to output net world
        /// force/torque for an external Unity Rigidbody adapter.
        /// </summary>
        public void StepSubstep(
            in DriverControlInput input,
            in Corner4<WheelContactSample> contacts,
            float dt,
            bool integrateBody,
            out Vec3 netForceWorld,
            out Vec3 netTorqueWorld)
        {
            PrevSnapshot = CurrSnapshot;
            dt = AetherMath.Clamp(dt, 0.0005f, 0.01f);

            Quat q = State.RotationWorld;
            Vec3 velLocal = q.InverseRotate(State.LinearVelWorld);
            float forwardSpeedMps = velLocal.Z;
            float speedMps = State.LinearVelWorld.Magnitude;

            // Attitude telemetry (pitch, roll, yaw slip)
            Vec3 upWorld = q.Rotate(Vec3.Up);
            Vec3 fwdWorld = q.Rotate(Vec3.Forward);
            State.PitchDeg = MathF.Asin(AetherMath.Clamp(-fwdWorld.Y, -1f, 1f)) * AetherMath.Rad2Deg;
            State.RollDeg = MathF.Asin(AetherMath.Clamp(q.Rotate(Vec3.Right).Y, -1f, 1f)) * AetherMath.Rad2Deg;
            State.YawSlipDeg = speedMps > 2.5f ? MathF.Atan2(velLocal.X, MathF.Max(1f, MathF.Abs(velLocal.Z))) * AetherMath.Rad2Deg : 0f;

            // 1. Suspension & Steering Kinematics (Heave Third-Spring + ARB + Dual-Stage Dampers + Packers)
            AetherChassisKinematics.SolveAllCorners(ref State, in Config, in contacts, input.SteeringNorm, speedMps, dt);

            // 1b. Live Atmospheric Density, 3D Wind + Gust Field & Track Evolution
            AetherEnvironmentKernel.StepEnvironment(ref EnvState, in EnvConfig, State.PositionWorld, SimTimeS, dt);
            State.LiveAirDensityKgM3 = EnvState.AirDensityKgM3;
            State.LiveWindWorldMps = EnvState.LiveWindWorldMps;

            Vec3 relAirWorld = State.LinearVelWorld - EnvState.LiveWindWorldMps;
            Vec3 relAirLocal = q.InverseRotate(relAirWorld);
            float relAirSpeedMps = relAirWorld.Magnitude;

            // 2. Phase 2 6-DOF Active Aero (Relative 3D Airspeed + Live Rho + CoP Pitch + Yaw Weathercock + Stall Hysteresis)
            var aero = AetherAeroKernel.Evaluate(
                ref State, in Config, input.RequestedAeroMode,
                relAirLocal, EnvState.AirDensityKgM3, State.PitchDeg, State.RollDeg, dt);

            // 3. 2026 Power Unit (V6 + 350 kW MGU-K/MOM) + Seamless Gearbox + BBW + Active Diff
            AetherDrivetrainKernel.StepPowertrainAndBrakes(
                ref State, in Config, in input, speedMps, EnvState.AirDensityRatio,
                out Corner4<float> driveTorqueNm, out Corner4<float> brakeTorqueNm, dt);

            // 4. Accumulate Gravity, 6-DOF Aero, Suspension & Brush+MF6.1 Tire Forces
            float totalMassKg = Config.DryMassKg + State.FuelKg;
            Vec3 totalForceWorld = new Vec3(0f, -totalMassKg * AetherMath.GravityMps2, 0f);
            Vec3 totalTorqueWorld = Vec3.Zero;
            Vec3 dynComLocal = AetherChassisKinematics.ComputeDynamicComLocal(in Config, State.FuelKg);
            Vec3 dynInertia = AetherChassisKinematics.ComputeDynamicInertia(in Config, State.FuelKg);
            Vec3 comWorld = State.PositionWorld + q.Rotate(dynComLocal);

            // Apply Front & Rear Downforce at axle Z positions + Aerodynamic Drag, Sideforce, CoP Pitch & Yaw Moments
            Vec3 downDir = -upWorld;
            Vec3 frontAeroPos = State.PositionWorld + q.Rotate(new Vec3(0f, Config.CenterOfMassLocalM.Y, Config.FrontAxleZLocalM));
            Vec3 rearAeroPos = State.PositionWorld + q.Rotate(new Vec3(0f, Config.CenterOfMassLocalM.Y, Config.RearAxleZLocalM));
            Vec3 fFrontDf = downDir * aero.FrontDownforceN;
            Vec3 fRearDf = downDir * aero.RearDownforceN;
            totalForceWorld = totalForceWorld + fFrontDf + fRearDf;
            totalTorqueWorld = totalTorqueWorld + Vec3.Cross(frontAeroPos - comWorld, fFrontDf)
                                                + Vec3.Cross(rearAeroPos - comWorld, fRearDf);

            if (relAirSpeedMps > 0.25f)
            {
                Vec3 dragForce = -(relAirWorld / relAirSpeedMps) * aero.DragN;
                Vec3 sideForceWorld = q.Rotate(new Vec3(aero.SideForceLocalN, 0f, 0f));
                Vec3 aeroMomentsWorld = q.Rotate(new Vec3(aero.PitchTorqueLocalNm, aero.YawTorqueLocalNm, 0f));
                totalForceWorld = totalForceWorld + dragForce + sideForceWorld;
                totalTorqueWorld = totalTorqueWorld + aeroMomentsWorld;
            }

            // 4-Wide Hardware SIMD Tyre Precompute (Load Sensitivity + Pressure Crown Efficiency)
            float optHotF = Config.OptimalHotPressureBar > 0.5f ? Config.OptimalHotPressureBar : AetherTireKernel.GetCompoundSpec(Config.FrontCompound, false).OptimalHotPressureBar;
            float optHotR = Config.OptimalHotPressureBar > 0.5f ? Config.OptimalHotPressureBar : AetherTireKernel.GetCompoundSpec(Config.RearCompound, true).OptimalHotPressureBar;
            AetherTireKernel.PrecomputeSimd4(in State.Wheels, optHotF, optHotR, out var loadSens4, out var pressureCrown4);
            Vector4 waterDepth4 = new Vector4(contacts.FL.WaterDepthMm, contacts.FR.WaterDepthMm, contacts.RL.WaterDepthMm, contacts.RR.WaterDepthMm);
            Vector4 speed4 = new Vector4(speedMps);
            Vector4 waterDrag4 = AetherEnvironmentKernel.ComputeStandingWaterDrag4(waterDepth4, speed4, Config.VehicleClass == VehicleClassKind.Formula2026 ? 0.35f : 0.31f);

            // Evaluate all 4 tyres & wheel spin inertia
            float rackTorqueSum = 0f;
            int groundedCount = 0;
            float totalNormalLoadN = 0f;
            Vec3 avgContactNormal = Vec3.Zero;
            for (int i = 0; i < 4; i++)
            {
                bool isFront = i < 2;
                bool isLeft = (i == 0 || i == 2);
                WheelSimState w = State.Wheels[i];
                WheelContactSample c = contacts[i];
                var spec = AetherTireKernel.GetCompoundSpec(isFront ? Config.FrontCompound : Config.RearCompound, !isFront);
                float baseR = isFront ? Config.FrontWheelRadiusM : Config.RearWheelRadiusM;
                float wheelI = isFront ? Config.FrontWheelInertiaKgM2 : Config.RearWheelInertiaKgM2;

                // Wheel local basis aligned with steering angle on the ground plane
                Quat steerQ = Quat.FromAxisAngle(Vec3.Up, w.SteerAngleRad);
                Quat wheelWorldQ = q * steerQ;
                Vec3 wFwd = c.HasContact ? Vec3.ProjectOnPlane(wheelWorldQ.Rotate(Vec3.Forward), c.SurfaceNormalWorld).Normalized : wheelWorldQ.Rotate(Vec3.Forward);
                Vec3 wRight = c.HasContact ? Vec3.Cross(c.SurfaceNormalWorld, wFwd).Normalized : wheelWorldQ.Rotate(Vec3.Right);

                Vec3 contactWorld = c.HasContact ? c.ContactPointWorld : (State.PositionWorld + q.Rotate(w.HubLocalM));
                Vec3 arm = contactWorld - comWorld;
                Vec3 patchVelWorld = State.LinearVelWorld + Vec3.Cross(State.AngularVelWorld, arm);

                float vLong = Vec3.Dot(patchVelWorld, wFwd);
                float vLat = Vec3.Dot(patchVelWorld, wRight);

                // Step Phase 1+2 Brush+MF6.1 Tire Kernel (SIMD loadSens, pressureCrown, live rho cooling, tier-shaped slip & asymmetric puddle drag)
                AetherTireKernel.StepCorner(
                    ref w, in c, in spec, baseR, vLong, vLat,
                    EnvConfig.AmbientTempC, isFront ? optHotF : optHotR, Config.BrakeDuctCooling01,
                    AetherSimd4.GetLane(loadSens4, i), AetherSimd4.GetLane(pressureCrown4, i),
                    EnvState.AirDensityRatio, AetherSimd4.GetLane(waterDrag4, i),
                    isLeft, State.Damage.TyrePuncture01[i], dt,
                    Config.HandlingAssist,
                    Config.OffTrackSpeedDragScale > 0.001f ? Config.OffTrackSpeedDragScale : 1f);

                // Integrate Wheel Angular Velocity (Drive Torque - Road Reaction Torque - Brake Torque)
                float roadReactionNm = w.ForceLongN * w.EffectiveRadiusM;
                float brakeSign = MathF.Abs(w.AngularVelRadS) > 0.08f ? MathF.Sign(w.AngularVelRadS) : MathF.Sign(vLong);
                float maxStopTorque = MathF.Abs(w.AngularVelRadS) * wheelI / dt;
                float effBrakeNm = MathF.Min(brakeTorqueNm[i], maxStopTorque + MathF.Abs(driveTorqueNm[i] - roadReactionNm));
                float netWheelTorque = driveTorqueNm[i] - roadReactionNm - brakeSign * effBrakeNm;

                w.AngularVelRadS = AetherMath.Clamp(w.AngularVelRadS + (netWheelTorque / wheelI) * dt, -140f, 380f);
                // Clean zero-crossing brake hold or idle standstill hold
                if (MathF.Abs(vLong) < 0.25f && brakeTorqueNm[i] > 120f && MathF.Abs(driveTorqueNm[i]) < brakeTorqueNm[i])
                    w.AngularVelRadS = 0f;
                else if (input.Throttle01 < 0.04f && MathF.Abs(vLong) < 0.30f && MathF.Abs(driveTorqueNm[i]) < 1f)
                    w.AngularVelRadS = AetherMath.ExpSmooth(w.AngularVelRadS, 0f, 25f, dt);

                w.SpinAngleRad = AetherMath.Repeat(w.SpinAngleRad + w.AngularVelRadS * dt, AetherMath.TwoPi);

                // Accumulate suspension normal + tyre longitudinal/lateral forces onto chassis
                if (c.HasContact && w.NormalLoadN > 0f)
                {
                    groundedCount++;
                    totalNormalLoadN += w.NormalLoadN;
                    avgContactNormal = avgContactNormal + c.SurfaceNormalWorld;
                    // Separate normal/longitudinal forces (anti-dive/anti-squat pitch lever) from lateral force (geometric roll-center height!)
                    Vec3 normAndLongF = c.SurfaceNormalWorld * w.NormalLoadN + wFwd * w.ForceLongN;
                    Vec3 latF = wRight * w.ForceLatN;
                    float antiFactor = isFront ? Config.AntiDiveFactor : Config.AntiSquatFactor;
                    Vec3 longApplyPos = State.PositionWorld + q.Rotate(new Vec3(w.HubLocalM.X, w.HubLocalM.Y * (1f - antiFactor * 0.5f), w.HubLocalM.Z));

                    float rcHeight = isFront
                        ? (Config.FrontRollCenterHeightM > 0.005f ? Config.FrontRollCenterHeightM : 0.045f)
                        : (Config.RearRollCenterHeightM > 0.005f ? Config.RearRollCenterHeightM : 0.068f);
                    // Geometric roll-center vertical lever reduces elastic body roll & sharpens initial turn-in response
                    float latApplyY = AetherMath.Lerp(w.HubLocalM.Y, w.HubLocalM.Y + rcHeight, 0.70f);
                    Vec3 latApplyPos = State.PositionWorld + q.Rotate(new Vec3(w.HubLocalM.X, latApplyY, w.HubLocalM.Z));

                    totalForceWorld = totalForceWorld + normAndLongF + latF;
                    totalTorqueWorld = totalTorqueWorld + Vec3.Cross(longApplyPos - comWorld, normAndLongF)
                                                        + Vec3.Cross(latApplyPos - comWorld, latF);
                }

                if (isFront)
                    rackTorqueSum += w.SelfAligningTorqueNm;

                State.Wheels[i] = w;
            }

            // Track plank wear when bottoming hard at high speed (< 7mm)
            float minRh = MathF.Min(State.FrontRideHeightM, State.RearRideHeightM);
            if (minRh < 0.007f && speedMps > 45f)
            {
                State.Damage.PlankWearMm += (0.007f - minRh) * speedMps * dt * 0.12f;
                State.Damage.FloorPlank01 = AetherMath.Clamp01(State.Damage.PlankWearMm / 1.5f);
            }

            State.SteeringRackTorqueNm = AetherMath.Sanitize(rackTorqueSum * 0.045f);
            // 4b. Codemasters F1 25 "On-The-Edge & Forgiving" Progressive Stability Envelope (0% in SimRaw -> pure AC/iRacing!)
            // Leaves 0..9.5 deg slip completely free for real corner slides, trail-brake rotation & drifts, gently catching large snaps.
            if (Config.HandlingAssist != KernelHandlingAssistMode.SimRaw && speedMps > 7f)
            {
                Vec3 wLocalAssist = q.InverseRotate(State.AngularVelWorld);
                bool isForgiving = Config.HandlingAssist == KernelHandlingAssistMode.MobileForgiving;
                float strength = isForgiving
                    ? (Config.ForgivingAssistStrength >= 0.001f ? AetherMath.Clamp(Config.ForgivingAssistStrength, 0f, 2f) : 1f)
                    : (Config.DefaultAssistStrength >= 0.001f ? AetherMath.Clamp(Config.DefaultAssistStrength, 0f, 2f) : 1f);
                float assistGain = (isForgiving ? 0.92f : 0.56f) * strength;
                float stabTorqueY = 0f;

                // Progressive yaw-rate damping calms snap rotation on turn-in/trail-braking while keeping Default playful
                float speedStab01 = AetherMath.Clamp01((speedMps - (isForgiving ? 16f : 20f)) / 48f);
                stabTorqueY -= wLocalAssist.Y * speedStab01 * assistGain * Config.InertiaDiagonalKgM2.Y * (isForgiving ? 0.42f : 0.34f);

                float absYawDeg = MathF.Abs(State.YawSlipDeg);
                float slipTriggerDeg = isForgiving
                    ? (Config.VehicleClass == VehicleClassKind.Formula2026 ? 5.6f : 6.6f)
                    : (Config.VehicleClass == VehicleClassKind.Formula2026 ? 6.8f : 7.8f);
                if (absYawDeg > slipTriggerDeg && assistGain > 0.001f)
                {
                    float excess01 = AetherMath.Clamp01((absYawDeg - slipTriggerDeg) / (isForgiving ? 9.5f : 11.5f));
                    // yawSign = direction of oversteer spin; damp outward spin velocity AND gently self-center large slides
                    float yawSign = State.YawSlipDeg > 0f ? -1f : 1f;
                    float outwardYawRate = wLocalAssist.Y * yawSign;
                    if (outwardYawRate > 0.02f)
                        stabTorqueY -= yawSign * outwardYawRate * excess01 * assistGain * Config.InertiaDiagonalKgM2.Y * 2.55f;
                    if (absYawDeg > slipTriggerDeg + (isForgiving ? 2.0f : 2.8f))
                    {
                        float restore01 = AetherMath.Clamp01((absYawDeg - (slipTriggerDeg + (isForgiving ? 2.0f : 2.8f))) / 12.0f);
                        stabTorqueY -= yawSign * restore01 * assistGain * Config.InertiaDiagonalKgM2.Y * (isForgiving ? 1.30f : 1.05f);
                    }
                }
                totalTorqueWorld = totalTorqueWorld + q.Rotate(new Vec3(0f, stabTorqueY, 0f));
            }

            // 4c. Kunos/AC-grade Low-Speed Coulomb Static Friction Hold (eliminates road-camber/slope slide & standstill creep)
            if (groundedCount >= 2 && totalNormalLoadN > 100f && speedMps < 1.35f)
            {
                Vec3 nrm = avgContactNormal.SqrMagnitude > 1e-4f ? avgContactNormal.Normalized : Vec3.Up;
                Vec3 gravWorld = new Vec3(0f, -AetherMath.GravityMps2, 0f);
                Vec3 tangentVel = Vec3.ProjectOnPlane(State.LinearVelWorld, nrm);
                Vec3 tangentGrav = Vec3.ProjectOnPlane(gravWorld, nrm);
                float maxStaticForceN = totalNormalLoadN * 0.95f;

                if (input.Throttle01 < 0.04f && MathF.Abs(forwardSpeedMps) < 1.15f)
                {
                    // Full 2D tangent-plane static friction hold when parked/coasting to rest
                    float holdBlend = 1f - AetherMath.Clamp01((speedMps - 0.35f) / 0.85f);
                    Vec3 holdForce = (tangentVel * (-totalMassKg / 0.12f) - tangentGrav * totalMassKg) * holdBlend;
                    float holdMag = holdForce.Magnitude;
                    if (holdMag > maxStaticForceN && holdMag > 1e-4f)
                        holdForce = holdForce * (maxStaticForceN / holdMag);
                    totalForceWorld = totalForceWorld + holdForce;

                    // Damp residual yaw/roll jitter at standstill
                    totalTorqueWorld = totalTorqueWorld - State.AngularVelWorld * (totalMassKg * 0.38f * holdBlend);
                }
                else if (MathF.Abs(input.SteeringNorm) < 0.05f)
                {
                    // Straight-line launch lateral stiction so road banking never drifts the car sideways off the line
                    Vec3 fwdPlane = Vec3.ProjectOnPlane(fwdWorld, nrm);
                    if (fwdPlane.SqrMagnitude > 1e-4f)
                    {
                        Vec3 rightPlane = Vec3.Cross(nrm, fwdPlane.Normalized).Normalized;
                        float latVel = Vec3.Dot(tangentVel, rightPlane);
                        float latGrav = Vec3.Dot(tangentGrav, rightPlane);
                        float latBlend = 1f - AetherMath.Clamp01(speedMps / 1.35f);
                        float latHoldN = AetherMath.Clamp((-latVel / 0.12f - latGrav) * totalMassKg * latBlend, -maxStaticForceN * 0.6f, maxStaticForceN * 0.6f);
                        totalForceWorld = totalForceWorld + rightPlane * latHoldN;
                    }
                }
            }

            netForceWorld = totalForceWorld.IsFinite() ? totalForceWorld : Vec3.Zero;
            netTorqueWorld = totalTorqueWorld.IsFinite() ? totalTorqueWorld : Vec3.Zero;

            // 5. Symplectic Semi-Implicit 6-DOF Rigid Body Integration (when running standalone headless)
            Vec3 prevVelWorld = State.LinearVelWorld;
            if (integrateBody)
            {
                Vec3 linearAccel = netForceWorld / totalMassKg;
                State.LinearVelWorld = State.LinearVelWorld + linearAccel * dt;
                State.PositionWorld = State.PositionWorld + State.LinearVelWorld * dt;

                // Angular acceleration in body-local inertia frame with gyroscopic term: I*dw/dt + w x (I*w) = tau_local
                Vec3 tauLocal = q.InverseRotate(netTorqueWorld);
                Vec3 wLocal = q.InverseRotate(State.AngularVelWorld);
                Vec3 Iw = new Vec3(wLocal.X * dynInertia.X, wLocal.Y * dynInertia.Y, wLocal.Z * dynInertia.Z);
                Vec3 gyro = Vec3.Cross(wLocal, Iw);
                Vec3 dwLocal = new Vec3(
                    (tauLocal.X - gyro.X) / dynInertia.X,
                    (tauLocal.Y - gyro.Y) / dynInertia.Y,
                    (tauLocal.Z - gyro.Z) / dynInertia.Z);

                wLocal = wLocal + dwLocal * dt;
                // Subtle aero yaw/roll damping for clean 333 Hz stability
                wLocal = new Vec3(wLocal.X * (1f - 0.12f * dt), wLocal.Y * (1f - 0.08f * dt), wLocal.Z * (1f - 0.12f * dt));
                State.AngularVelWorld = q.Rotate(wLocal);
                State.RotationWorld = Quat.Integrate(q, State.AngularVelWorld, dt);
            }

            Vec3 worldAccel = (State.LinearVelWorld - prevVelWorld) / dt;
            State.AccelLocalMps2 = State.RotationWorld.InverseRotate(worldAccel);

            SimTimeS += dt;
            TickIndex++;
            CaptureSnapshot(out CurrSnapshot);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void CaptureSnapshot(out SimRenderSnapshot snap)
        {
            snap = default;
            snap.SimTimeS = SimTimeS;
            snap.PositionWorld = State.PositionWorld;
            snap.RotationWorld = State.RotationWorld;
            snap.LinearVelWorld = State.LinearVelWorld;
            snap.AngularVelWorld = State.AngularVelWorld;
            snap.AccelLocalMps2 = State.AccelLocalMps2;

            for (int i = 0; i < 4; i++)
            {
                WheelSimState w = State.Wheels[i];
                snap.WheelHubLocalM[i] = w.HubLocalM;
                snap.WheelSteerRad[i] = w.SteerAngleRad;
                snap.WheelSpinRad[i] = w.SpinAngleRad;
                snap.WheelCamberDeg[i] = w.DynamicCamberDeg;
                snap.WheelLoadN[i] = w.NormalLoadN;
                snap.WheelTempCenterC[i] = w.TempCenterC;
                snap.WheelBrakeTempC[i] = w.BrakeDiscTempC;
                snap.WheelSlipRatio[i] = w.SlipRatioRaw;
                snap.WheelSlipAngleDeg[i] = w.SlipAngleRawRad * AetherMath.Rad2Deg;
            }

            snap.SpeedMps = State.LinearVelWorld.Magnitude;
            snap.EngineRpm = State.EngineRpm;
            snap.Gear = State.Gear;
            snap.ActiveAeroBlend01 = State.ActiveAeroBlend01;
            snap.FrontRideHeightMm = State.FrontRideHeightM * 1000f;
            snap.RearRideHeightMm = State.RearRideHeightM * 1000f;
            snap.TotalDownforceN = State.DownforceFrontN + State.DownforceRearN;
            snap.TotalDragN = State.TotalDragN;
            snap.AeroBalanceFrontPct = State.AeroBalanceFrontPct;
            snap.AirDensityKgM3 = EnvState.AirDensityKgM3;
            snap.LiveTrackTempC = EnvState.LiveTrackTempC;
            snap.LiveWindSpeedMps = EnvState.LiveWindWorldMps.Magnitude;
            snap.IcePowerKw = State.IcePowerKw;
            snap.TurboBoost01 = State.TurboBoost01;
            snap.MgukPowerKw = State.MgukPowerKw;
            snap.BatterySoc01 = State.BatterySoc01;
            snap.FuelKg = State.FuelKg;
            snap.SteeringRackTorqueNm = State.SteeringRackTorqueNm;
            snap.TcIntervention01 = State.TcIntervention01;
            snap.IsAeroStalled = State.IsAeroStalled;
            snap.IsClipping = State.IsClipping;
            snap.ManualOverrideActive = State.ManualOverrideActive;
            snap.Damage = State.Damage;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public SimRenderSnapshot GetInterpolatedSnapshot(float alpha01) =>
            SimRenderSnapshot.Interpolate(in PrevSnapshot, in CurrSnapshot, AetherMath.Clamp01(alpha01));
    }
}
