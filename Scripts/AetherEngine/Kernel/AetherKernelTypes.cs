using System;
using System.Runtime.CompilerServices;

namespace Aether.Kernel
{
    public enum SurfaceKind : byte
    {
        MainAsphalt = 0,
        RunoffAsphalt = 1,
        Kerb = 2,
        Astroturf = 3,
        Grass = 4,
        Gravel = 5,
        PaintedLine = 6,
        Air = 7
    }

    public enum CompoundKind : byte
    {
        C1Hard = 0,
        C2HardMid = 1,
        C3Medium = 2,
        C4Soft = 3,
        C5HyperSoft = 4,
        Intermediate = 5,
        FullWet = 6,
        Gt3DryDhe = 7,
        Gt3WetWhb = 8
    }

    public enum VehicleClassKind : byte
    {
        Formula2026 = 0,
        Gt3MidEngine = 1,
        Gt3FrontMid = 2,
        Gt3RearEngine = 3
    }

    public enum KernelHandlingAssistMode : byte
    {
        SimRaw = 0,
        CodemastersEdge = 1,
        MobileForgiving = 2
    }

    public enum AeroModeKind : byte
    {
        ZModeHighDownforce = 0,
        XModeLowDrag = 1
    }

    public enum ErsModeKind : byte
    {
        None = 0,
        Harvest = 1,
        Balanced = 2,
        Hotlap = 3,
        Overtake = 4
    }

    public enum TcModeKind : byte
    {
        Off = 0,
        Low = 1,
        Medium = 2,
        High = 3
    }

    /// <summary>
    /// Zero-allocation fixed 4-corner inline array (FL=0, FR=1, RL=2, RR=3).
    /// Eliminates heap array indirection and GC pressure in the 400 Hz physics loop.
    /// </summary>
    [Serializable]
    public struct Corner4<T> where T : struct
    {
        public T FL;
        public T FR;
        public T RL;
        public T RR;

        public T this[int idx]
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get
            {
                switch (idx)
                {
                    case 0: return FL;
                    case 1: return FR;
                    case 2: return RL;
                    default: return RR;
                }
            }
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            set
            {
                switch (idx)
                {
                    case 0: FL = value; break;
                    case 1: FR = value; break;
                    case 2: RL = value; break;
                    default: RR = value; break;
                }
            }
        }
    }

    /// <summary>
    /// Zero-allocation blittable 16-sample engine torque lookup table (Nm vs RPM)
    /// used by AetherAcCarDataCompiler when importing Assetto Corsa power.lut files.
    /// </summary>
    [Serializable]
    public struct TorqueCurveLut16
    {
        public float MinRpm;
        public float MaxRpm;
        public float S0, S1, S2, S3;
        public float S4, S5, S6, S7;
        public float S8, S9, S10, S11;
        public float S12, S13, S14, S15;

        public float this[int idx]
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get
            {
                switch (idx)
                {
                    case 0: return S0;
                    case 1: return S1;
                    case 2: return S2;
                    case 3: return S3;
                    case 4: return S4;
                    case 5: return S5;
                    case 6: return S6;
                    case 7: return S7;
                    case 8: return S8;
                    case 9: return S9;
                    case 10: return S10;
                    case 11: return S11;
                    case 12: return S12;
                    case 13: return S13;
                    case 14: return S14;
                    default: return S15;
                }
            }
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            set
            {
                switch (idx)
                {
                    case 0: S0 = value; break;
                    case 1: S1 = value; break;
                    case 2: S2 = value; break;
                    case 3: S3 = value; break;
                    case 4: S4 = value; break;
                    case 5: S5 = value; break;
                    case 6: S6 = value; break;
                    case 7: S7 = value; break;
                    case 8: S8 = value; break;
                    case 9: S9 = value; break;
                    case 10: S10 = value; break;
                    case 11: S11 = value; break;
                    case 12: S12 = value; break;
                    case 13: S13 = value; break;
                    case 14: S14 = value; break;
                    default: S15 = value; break;
                }
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public float EvaluateNm(float rpm)
        {
            float span = MaxRpm - MinRpm;
            if (span <= 1e-3f) return S0;
            float u = AetherMath.Clamp01((rpm - MinRpm) / span) * 15f;
            int i0 = (int)MathF.Floor(u);
            if (i0 >= 15) return S15;
            float t = u - i0;
            return AetherMath.Lerp(this[i0], this[i0 + 1], t);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public float EvaluatePowerKw(float rpm)
        {
            float nm = EvaluateNm(rpm);
            return (nm * rpm * AetherMath.TwoPi) / 60000f;
        }
    }

    /// <summary>
    /// Zero-allocation blittable reverse + 8 forward gear ratios table
    /// used by AetherAcCarDataCompiler when importing Assetto Corsa drivetrain.ini files.
    /// </summary>
    [Serializable]
    public struct GearRatios8
    {
        public float Reverse;
        public float G1;
        public float G2;
        public float G3;
        public float G4;
        public float G5;
        public float G6;
        public float G7;
        public float G8;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void SetForwardRatio(int gear, float ratio)
        {
            switch (gear)
            {
                case 1: G1 = ratio; break;
                case 2: G2 = ratio; break;
                case 3: G3 = ratio; break;
                case 4: G4 = ratio; break;
                case 5: G5 = ratio; break;
                case 6: G6 = ratio; break;
                case 7: G7 = ratio; break;
                case 8: G8 = ratio; break;
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public float GetForwardRatio(int gear)
        {
            switch (gear)
            {
                case 1: return G1;
                case 2: return G2;
                case 3: return G3;
                case 4: return G4;
                case 5: return G5;
                case 6: return G6;
                case 7: return G7;
                case 8: return G8;
                default: return 0f;
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public float GetRatio(int gear)
        {
            if (gear == -1) return Reverse;
            if (gear == 0) return 0f;
            return GetForwardRatio(gear);
        }
    }

    /// <summary>
    /// Zero-allocation blittable 8-point aero lookup table (ride-height or AoA vs Cl/Cd)
    /// used by AetherAcCarDataCompiler when importing Assetto Corsa aero.ini LUT files.
    /// </summary>
    [Serializable]
    public struct AeroHeightLut8
    {
        public int Count;
        public float H0, H1, H2, H3, H4, H5, H6, H7;
        public float V0, V1, V2, V3, V4, V5, V6, V7;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void SetPoint(int index, float heightOrAoa, float value)
        {
            switch (index)
            {
                case 0: H0 = heightOrAoa; V0 = value; break;
                case 1: H1 = heightOrAoa; V1 = value; break;
                case 2: H2 = heightOrAoa; V2 = value; break;
                case 3: H3 = heightOrAoa; V3 = value; break;
                case 4: H4 = heightOrAoa; V4 = value; break;
                case 5: H5 = heightOrAoa; V5 = value; break;
                case 6: H6 = heightOrAoa; V6 = value; break;
                case 7: H7 = heightOrAoa; V7 = value; break;
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void GetPoint(int index, out float heightOrAoa, out float value)
        {
            switch (index)
            {
                case 0: heightOrAoa = H0; value = V0; break;
                case 1: heightOrAoa = H1; value = V1; break;
                case 2: heightOrAoa = H2; value = V2; break;
                case 3: heightOrAoa = H3; value = V3; break;
                case 4: heightOrAoa = H4; value = V4; break;
                case 5: heightOrAoa = H5; value = V5; break;
                case 6: heightOrAoa = H6; value = V6; break;
                default: heightOrAoa = H7; value = V7; break;
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public float Evaluate(float x)
        {
            int n = Count;
            if (n <= 0) return 0f;
            if (n == 1) return V0;
            if (n > 8) n = 8;

            GetPoint(0, out float h0, out float v0);
            if (x <= h0) return v0;

            for (int i = 1; i < n; i++)
            {
                GetPoint(i, out float h1, out float v1);
                if (x <= h1)
                {
                    float span = h1 - h0;
                    float t = span > 1e-6f ? (x - h0) / span : 0f;
                    return AetherMath.Lerp(v0, v1, t);
                }
                h0 = h1;
                v0 = v1;
            }
            return v0;
        }
    }

    /// <summary>Driver inputs sampled once per physics step.</summary>
    [Serializable]
    public struct DriverControlInput
    {
        public float SteeringNorm;       // -1 (left) .. +1 (right)
        public float Throttle01;         // 0 .. 1
        public float Brake01;            // 0 .. 1
        public float Clutch01;           // 0 (engaged) .. 1 (disengaged)
        public bool UpshiftRequest;
        public bool DownshiftRequest;
        public bool ManualOverrideMom;   // 2026 FIA 350 kW MOM button
        public bool PitLimiterActive;
        public AeroModeKind RequestedAeroMode;
        public ErsModeKind ErsMode;
        public TcModeKind TcMode;
        public bool AbsEnabled;
    }

    /// <summary>
    /// Ground contact sample supplied per wheel by the non-alloc Unity PhysicsScene bridge
    /// (or a headless track spline sampler).
    /// </summary>
    [Serializable]
    public struct WheelContactSample
    {
        public bool HasContact;
        public Vec3 ContactPointWorld;
        public Vec3 SurfaceNormalWorld;
        public float HitDistanceM;
        public SurfaceKind Surface;
        public float GripScale;          // Track surface base grip multiplier
        public float RollingDragScale;   // Grass/gravel rolling resistance multiplier
        public float WaterDepthMm;       // 0 = dry, 0.5-2.0 = damp, 3.0-8.0 = heavy rain puddles
        public float RubberGroove01;     // 0 = green track, 1 = rubbered-in racing line
        public float TrackTempC;
    }

    /// <summary>Blittable atmospheric, altitude, wind, and track-evolution configuration.</summary>
    [Serializable]
    public struct EnvironmentConfig
    {
        public float AltitudeM;              // Circuit elevation above sea level (m)
        public float AmbientTempC;           // Ambient air temperature (C)
        public float RelativeHumidity01;     // 0..1 relative humidity
        public float SolarLoad01;            // 0 = night/overcast, 1 = midday sun
        public float RainIntensity01;        // 0 = dry, 1 = heavy storm
        public float TrackWetness01;         // 0 = dry, 1 = standing puddles
        public float BaseRubberGroove01;     // Starting racing-line rubber level
        public Vec3 BaseWindWorldMps;        // Steady world-space wind vector (m/s)
        public float WindGustMps;            // Peak deterministic gust amplitude (m/s)

        public static EnvironmentConfig CreateDefaultEuropeanDaylight() => new EnvironmentConfig
        {
            AltitudeM = 120f,
            AmbientTempC = 24f,
            RelativeHumidity01 = 0.48f,
            SolarLoad01 = 0.78f,
            RainIntensity01 = 0f,
            TrackWetness01 = 0f,
            BaseRubberGroove01 = 0.65f,
            BaseWindWorldMps = Vec3.Zero,
            WindGustMps = 0f
        };
    }

    /// <summary>Live evaluated atmospheric & track evolution state per physics substep.</summary>
    [Serializable]
    public struct EnvironmentSimState
    {
        public float AirDensityKgM3;
        public float AirDensityRatio;        // AirDensityKgM3 / 1.225
        public float LiveTrackTempC;
        public float LiveRubberGroove01;
        public Vec3 LiveWindWorldMps;
    }

    /// <summary>Multi-zone mechanical and aero damage state (0 = pristine, 1 = destroyed).</summary>
    [Serializable]
    public struct CarDamageState
    {
        public float FrontWingLeft01;
        public float FrontWingRight01;
        public float RearWing01;
        public float FloorPlank01;
        public float PlankWearMm;
        public Corner4<float> SuspensionDamage01;
        public Corner4<float> TyrePuncture01;

        public float TotalFrontWingDamage01 => 0.5f * (FrontWingLeft01 + FrontWingRight01);
    }

    /// <summary>Per-wheel live physics state inside the headless 400 Hz simulation.</summary>
    [Serializable]
    public struct WheelSimState
    {
        // Kinematics & Suspension
        public Vec3 HubLocalM;
        public float CompressionM;
        public float CompressionVelMps;
        public float SteerAngleRad;
        public float DynamicCamberDeg;
        public float ToeDeg;
        public float NormalLoadN;
        public float TyreDeflectionM;
        public float EffectiveRadiusM;
        public float DynamicVerticalStiffnessNPerM; // Pressure-coupled vertical sidewall stiffness

        // Rotation & Slip (Transient Load/Pressure-Scaled Relaxation Length State)
        public float AngularVelRadS;
        public float SpinAngleRad;
        public float SlipRatioRaw;
        public float SlipAngleRawRad;
        public float SlipRatioRelaxed;
        public float SlipAngleRelaxedRad;
        public float SlipVelocityMps;

        // Contact Patch Forces (Wheel Local Frame: X=Lateral, Y=Normal, Z=Longitudinal)
        public float ForceLongN;
        public float ForceLatN;
        public float SelfAligningTorqueNm;
        public float CombinedUtilization;

        // 3-Zone Thermal, Carcass, Rim Gas, Pressure Crown, Wear & Contamination
        public float TempInnerC;
        public float TempCenterC;
        public float TempOuterC;
        public float TempCarcassC;
        public float RimGasTempC;           // Internal tyre nitrogen/air gas temp heated by brake radiation + carcass
        public float PressureBar;
        public float PressureGripMult;      // Contact-patch crown efficiency from hot pressure vs OptimalHotPressureBar
        public float ThermalCarcassMult;
        public float ThermalTreadMult;
        public float Wear01;
        public float Graining01;
        public float Blistering01;
        public float FlatSpot01;
        public float DirtContamination01;
        public float MarbleContamination01; // Off-line rubber marble pickup (sheds back on racing line)
        public float Hydroplane01;
        public float ThermalGripMult;

        // Carbon-Carbon Brakes
        public float BrakeDiscTempC;
        public float AppliedBrakeTorqueNm;

        // Surface telemetry
        public SurfaceKind ContactSurface;
        public bool Grounded;
    }

    /// <summary>6-DOF Rigid Body & Powertrain State.</summary>
    [Serializable]
    public struct ChassisSimState
    {
        public Vec3 PositionWorld;
        public Quat RotationWorld;
        public Vec3 LinearVelWorld;
        public Vec3 AngularVelWorld;
        public Vec3 AccelLocalMps2;

        // Ride Heights & Attitude
        public float FrontRideHeightM;
        public float RearRideHeightM;
        public float PitchDeg;
        public float RollDeg;
        public float YawSlipDeg;

        // Aero State (Phase 2 6-DOF + Stall Hysteresis)
        public float ActiveAeroBlend01;      // 0 = Z-Mode, 1 = X-Mode
        public float DownforceFrontN;
        public float DownforceRearN;
        public float TotalDragN;
        public float AeroSideForceN;
        public float AeroPitchTorqueNm;
        public float AeroYawTorqueNm;
        public float AeroBalanceFrontPct;
        public float FloorStallBlend01;      // Flow-reattachment hysteresis state (0..1)
        public bool IsAeroStalled;
        public float DirtyAirFactor01;
        public float LiveAirDensityKgM3;
        public Vec3 LiveWindWorldMps;

        // 2026 Power Unit & Transmission
        public int Gear;                     // -1=R, 0=N, 1..8
        public float EngineRpm;
        public float ShiftTimerS;
        public float ClutchEngagement01;
        public float IcePowerKw;
        public float TurboBoost01;           // 2026 FIA no-MGU-H turbo spool state (0..1)
        public float MgukPowerKw;            // +Deploy / -Harvest (instantaneous electric torque fill!)
        public float BatterySoc01;           // 4 MJ FIA ES
        public float LapHarvestedMj;
        public bool IsClipping;
        public bool ManualOverrideActive;
        public float FuelKg;
        public float FilteredRearHydBrakeNm;
        public float LiveBrakeBiasFront01;   // Dynamic Brake Migration (BMIG) live front bias
        public float TcIntervention01;
        public float AbsIntervention01;

        // Steering Rack & Dynamic Counter-Steer Assist
        public float SteeringRackTorqueNm;
        public float CounterSteerAssistDeg;  // 0 in SimRaw; subtle catch-slide assist in CodemastersEdge/MobileForgiving

        // 4 Corners & Damage
        public Corner4<WheelSimState> Wheels;
        public CarDamageState Damage;
    }

    /// <summary>
    /// Compact blittable snapshot double-buffered between the fixed-step physics kernel
    /// and the 60/90/120 Hz render/HUD/audio/camera layer.
    /// </summary>
    [Serializable]
    public struct SimRenderSnapshot
    {
        public double SimTimeS;
        public Vec3 PositionWorld;
        public Quat RotationWorld;
        public Vec3 LinearVelWorld;
        public Vec3 AngularVelWorld;
        public Vec3 AccelLocalMps2;

        public Corner4<Vec3> WheelHubLocalM;
        public Corner4<float> WheelSteerRad;
        public Corner4<float> WheelSpinRad;
        public Corner4<float> WheelCamberDeg;
        public Corner4<float> WheelLoadN;
        public Corner4<float> WheelTempCenterC;
        public Corner4<float> WheelBrakeTempC;
        public Corner4<float> WheelSlipRatio;
        public Corner4<float> WheelSlipAngleDeg;

        public float SpeedMps;
        public float EngineRpm;
        public int Gear;
        public float ActiveAeroBlend01;
        public float FrontRideHeightMm;
        public float RearRideHeightMm;
        public float TotalDownforceN;
        public float TotalDragN;
        public float AeroBalanceFrontPct;
        public float AirDensityKgM3;
        public float LiveTrackTempC;
        public float LiveWindSpeedMps;
        public float IcePowerKw;
        public float TurboBoost01;
        public float MgukPowerKw;
        public float BatterySoc01;
        public float FuelKg;
        public float SteeringRackTorqueNm;
        public float TcIntervention01;
        public bool IsAeroStalled;
        public bool IsClipping;
        public bool ManualOverrideActive;
        public CarDamageState Damage;

        public static SimRenderSnapshot Interpolate(in SimRenderSnapshot a, in SimRenderSnapshot b, float alpha)
        {
            SimRenderSnapshot s = b;
            s.SimTimeS = a.SimTimeS + (b.SimTimeS - a.SimTimeS) * alpha;
            s.PositionWorld = Vec3.Lerp(a.PositionWorld, b.PositionWorld, alpha);
            s.RotationWorld = Quat.Nlerp(a.RotationWorld, b.RotationWorld, alpha);
            s.LinearVelWorld = Vec3.Lerp(a.LinearVelWorld, b.LinearVelWorld, alpha);
            s.AngularVelWorld = Vec3.Lerp(a.AngularVelWorld, b.AngularVelWorld, alpha);
            s.AccelLocalMps2 = Vec3.Lerp(a.AccelLocalMps2, b.AccelLocalMps2, alpha);
            for (int i = 0; i < 4; i++)
            {
                s.WheelHubLocalM[i] = Vec3.Lerp(a.WheelHubLocalM[i], b.WheelHubLocalM[i], alpha);
                s.WheelSteerRad[i] = AetherMath.Lerp(a.WheelSteerRad[i], b.WheelSteerRad[i], alpha);
                s.WheelCamberDeg[i] = AetherMath.Lerp(a.WheelCamberDeg[i], b.WheelCamberDeg[i], alpha);
                // Shortest-angle spin interpolation around 2*PI
                float dSpin = b.WheelSpinRad[i] - a.WheelSpinRad[i];
                if (dSpin > AetherMath.Pi) dSpin -= AetherMath.TwoPi;
                else if (dSpin < -AetherMath.Pi) dSpin += AetherMath.TwoPi;
                s.WheelSpinRad[i] = AetherMath.Repeat(a.WheelSpinRad[i] + dSpin * alpha, AetherMath.TwoPi);
            }
            s.ActiveAeroBlend01 = AetherMath.Lerp(a.ActiveAeroBlend01, b.ActiveAeroBlend01, alpha);
            return s;
        }
    }

    /// <summary>
    /// Complete 2026 FIA Mercedes-AMG W17 SI-unit vehicle configuration struct.
    /// Zero references — can be serialized, hashed, or copied cleanly across threads.
    /// </summary>
    [Serializable]
    public struct CarConfig2026
    {
        // Vehicle Class & Architecture (Formula 2026 vs FIA GT3)
        public VehicleClassKind VehicleClass;
        public bool HasActiveAero;
        public bool HasHybridMguk;
        public bool HasTurbocharger;
        public int MaxForwardGears;
        public float UpshiftDurationS;
        public float DownshiftDurationS;
        public float DiffPreloadNm;
        public float OptimalHotPressureBar;
        public float BrakeDuctCooling01;      // 0 = closed (high brake-to-rim heating), 1 = fully open (max cooling)
        public float TirePeakSlipDeg;
        public KernelHandlingAssistMode HandlingAssist;
        public float DefaultAssistStrength;         // Multiplier for F1GameBalanced (CodemastersEdge) yaw damping & counter-steer (1.0 default)
        public float ForgivingAssistStrength;       // Multiplier for MobileForgiving yaw damping & counter-steer (1.0 default)
        public float AbsTrailBrakeCorneringFactor;  // Tightens ABS longitudinal slip threshold as lateral slip rises during trail braking
        public float TcOffTrackMinThrottleFloor;    // Prevents TC from choking engine torque to zero on Grass/Gravel/Astroturf
        public float OffTrackSpeedDragScale;        // Speed-scaled off-track sinkage drag so high speed bleeds while standstill stays recoverable

        // Mass & Inertia (2026 FIA 768 kg dry minimum + driver)
        public float DryMassKg;
        public Vec3 CenterOfMassLocalM;
        public Vec3 InertiaDiagonalKgM2;

        // Geometry
        public float WheelbaseM;
        public float FrontTrackM;
        public float RearTrackM;
        public float FrontWheelRadiusM;
        public float RearWheelRadiusM;
        public float FrontWheelInertiaKgM2;
        public float RearWheelInertiaKgM2;
        public Corner4<Vec3> WheelMountLocalM;

        // Suspension & Heave Kinematics
        public float RestSpringLengthM;
        public float MaxCompressionM;
        public float MaxDroopM;
        public float FrontCornerSpringNPerM;
        public float RearCornerSpringNPerM;
        public float FrontHeaveSpringNPerM;
        public float RearHeaveSpringNPerM;
        public float FrontArbNPerM;
        public float RearArbNPerM;
        public float FrontPackerGapM;
        public float RearPackerGapM;
        public float PackerStiffnessNPerM;
        public float FrontBumpSlowNsPerM;
        public float FrontBumpFastNsPerM;
        public float FrontReboundSlowNsPerM;
        public float FrontReboundFastNsPerM;
        public float RearBumpSlowNsPerM;
        public float RearBumpFastNsPerM;
        public float RearReboundSlowNsPerM;
        public float RearReboundFastNsPerM;
        public float DamperKneeVelMps;
        public float FrontStaticCamberDeg;
        public float RearStaticCamberDeg;
        public float FrontCamberGainDegPerM;
        public float RearCamberGainDegPerM;
        public float FrontToeDeg;
        public float RearToeDeg;
        public float AckermannFactor;
        public float AntiDiveFactor;
        public float AntiSquatFactor;
        public float FrontRollCenterHeightM;
        public float RearRollCenterHeightM;
        public float MaxSteerDegLowSpeed;
        public float MaxSteerDegHighSpeed;

        // 2026 FIA Active Aero (Z-Mode / X-Mode)
        public float AirDensityKgM3;
        public float ZFrontWingClA;
        public float ZFloorClA;
        public float ZRearWingClA;
        public float ZDragCdA;
        public float XFrontWingClA;
        public float XFloorClA;
        public float XRearWingClA;
        public float XDragCdA;
        public float OptimalVenturiHeightM;
        public float AeroStallHeightM;
        public float FrontAxleZLocalM;
        public float RearAxleZLocalM;

        // 2026 FIA Power Unit (1.6L V6 + 350 kW MGU-K)
        public float IdleRpm;
        public float RedlineRpm;
        public float MaxIcePowerKw;          // ~400 kW
        public float MaxMgukDeployKw;        // 350 kW
        public float MaxMgukHarvestKw;       // 350 kW
        public float BatteryCapacityMj;      // 4.0 MJ
        public float FinalDriveRatio;
        public bool HasCustomTorqueCurve;
        public TorqueCurveLut16 CustomTorqueCurve;
        public bool HasCustomGearRatios;
        public GearRatios8 CustomGearRatios;

        // AC engine.ini / suspensions.ini / aero.ini / electronics.ini parity fields
        public float EngineBrakeMaxNm;
        public float AntiStallRpm;
        public float CasterAngleDeg;
        public float KingpinInclinationDeg;
        public float ScrubRadiusM;
        public float FrontWingAngleDeg;
        public float RearWingAngleDeg;
        public bool HasCustomAeroHeightLuts;
        public AeroHeightLut8 FrontWingHeightClLut;
        public AeroHeightLut8 DiffuserHeightClLut;
        public AeroHeightLut8 DiffuserHeightCdLut;
        public bool HasCustomAeroAoaLuts;
        public AeroHeightLut8 FrontWingAoaClLut;
        public AeroHeightLut8 RearWingAoaClLut;
        public AeroHeightLut8 RearWingAoaCdLut;
        public float TcSlipLimitHigh;
        public float TcSlipLimitMed;
        public float TcSlipLimitLow;
        public float TcMinSpeedKph;
        public float TcRateHz;
        public float AbsSlipLimit;
        public float AbsRateHz;

        public float MaxFrontBrakeTorqueNm;
        public float MaxRearBrakeTorqueNm;
        public float BrakeBiasFront01;
        public float BrakeMigrationPct;      // +front bias % at peak brake pressure (F1 BMIG, e.g. +2.2%)
        public float DiffPowerLock01;        // Exit throttle lock
        public float DiffMidCornerLock01;    // Mid-corner free-roll rotation lock
        public float DiffCoastLock01;        // Entry heavy-braking stability lock
        public float MaxFuelKg;
        public float AmbientTempC;

        public CompoundKind FrontCompound;
        public CompoundKind RearCompound;

        public static CarConfig2026 CreateW17Stock()
        {
            var cfg = new CarConfig2026
            {
                VehicleClass = VehicleClassKind.Formula2026,
                HasActiveAero = true,
                HasHybridMguk = true,
                HasTurbocharger = true,
                MaxForwardGears = 8,
                UpshiftDurationS = 0.014f,
                DownshiftDurationS = 0.018f,
                DiffPreloadNm = 45f,
                OptimalHotPressureBar = 1.62f,
                BrakeDuctCooling01 = 0.55f,
                TirePeakSlipDeg = 6.5f,
                HandlingAssist = KernelHandlingAssistMode.CodemastersEdge,
                DefaultAssistStrength = 1.0f,
                ForgivingAssistStrength = 1.0f,
                AbsTrailBrakeCorneringFactor = 0.38f,
                TcOffTrackMinThrottleFloor = 0.35f,
                OffTrackSpeedDragScale = 1.0f,

                DryMassKg = 768f,
                CenterOfMassLocalM = new Vec3(0f, 0.255f, -0.04f),
                InertiaDiagonalKgM2 = new Vec3(1480f, 1620f, 360f),

                WheelbaseM = 3.40f,
                FrontTrackM = 1.62f,
                RearTrackM = 1.60f,
                FrontWheelRadiusM = 0.3525f,
                RearWheelRadiusM = 0.3550f,
                FrontWheelInertiaKgM2 = 1.18f,
                RearWheelInertiaKgM2 = 1.46f,

                RestSpringLengthM = 0.145f,
                MaxCompressionM = 0.055f,
                MaxDroopM = 0.065f,
                FrontCornerSpringNPerM = 126000f,
                RearCornerSpringNPerM = 124000f,
                FrontHeaveSpringNPerM = 185000f,
                RearHeaveSpringNPerM = 165000f,
                FrontArbNPerM = 34000f,
                RearArbNPerM = 28000f,
                FrontPackerGapM = 0.036f,
                RearPackerGapM = 0.042f,
                PackerStiffnessNPerM = 240000f,
                FrontBumpSlowNsPerM = 8800f,
                FrontBumpFastNsPerM = 4800f,
                FrontReboundSlowNsPerM = 11200f,
                FrontReboundFastNsPerM = 5800f,
                RearBumpSlowNsPerM = 8200f,
                RearBumpFastNsPerM = 4400f,
                RearReboundSlowNsPerM = 10400f,
                RearReboundFastNsPerM = 5400f,
                DamperKneeVelMps = 0.065f,
                FrontStaticCamberDeg = -3.1f,
                RearStaticCamberDeg = -1.9f,
                FrontCamberGainDegPerM = -16f,
                RearCamberGainDegPerM = -12f,
                FrontToeDeg = -0.18f,
                RearToeDeg = 0.20f,
                AckermannFactor = 0.24f,
                AntiDiveFactor = 0.28f,
                AntiSquatFactor = 0.24f,
                FrontRollCenterHeightM = 0.045f,
                RearRollCenterHeightM = 0.068f,
                MaxSteerDegLowSpeed = 28.0f,
                MaxSteerDegHighSpeed = 12.5f,

                AirDensityKgM3 = 1.225f,
                ZFrontWingClA = 1.32f,
                ZFloorClA = 1.72f,
                ZRearWingClA = 1.46f,
                ZDragCdA = 0.89f,
                XFrontWingClA = 0.64f,
                XFloorClA = 1.64f,
                XRearWingClA = 0.58f,
                XDragCdA = 0.47f,
                OptimalVenturiHeightM = 0.032f,
                AeroStallHeightM = 0.011f,
                FrontAxleZLocalM = 1.78f,
                RearAxleZLocalM = -1.62f,

                IdleRpm = 3800f,
                RedlineRpm = 13200f,
                MaxIcePowerKw = 480f,
                MaxMgukDeployKw = 350f,
                MaxMgukHarvestKw = 350f,
                BatteryCapacityMj = 4.0f,
                FinalDriveRatio = 4.15f,
                MaxFrontBrakeTorqueNm = 4200f,
                MaxRearBrakeTorqueNm = 1950f,
                BrakeBiasFront01 = 0.575f,
                BrakeMigrationPct = 2.2f,
                DiffPowerLock01 = 0.58f,
                DiffMidCornerLock01 = 0.16f,
                DiffCoastLock01 = 0.28f,
                MaxFuelKg = 110f,
                AmbientTempC = 24f,

                FrontCompound = CompoundKind.C3Medium,
                RearCompound = CompoundKind.C3Medium
            };

            float halfF = cfg.FrontTrackM * 0.5f;
            float halfR = cfg.RearTrackM * 0.5f;
            float mountY = cfg.FrontWheelRadiusM + cfg.RestSpringLengthM;
            cfg.WheelMountLocalM.FL = new Vec3(-halfF, mountY, cfg.FrontAxleZLocalM);
            cfg.WheelMountLocalM.FR = new Vec3( halfF, mountY, cfg.FrontAxleZLocalM);
            cfg.WheelMountLocalM.RL = new Vec3(-halfR, mountY, cfg.RearAxleZLocalM);
            cfg.WheelMountLocalM.RR = new Vec3( halfR, mountY, cfg.RearAxleZLocalM);
            return cfg;
        }
    }
}
