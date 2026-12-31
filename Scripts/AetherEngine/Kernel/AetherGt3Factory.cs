using System;

namespace Aether.Kernel
{
    /// <summary>
    /// Authentic FIA GT3 Physics Factory (Assetto Corsa Competizione / iRacing SI-Unit Benchmark).
    /// Provides three distinct BoP-balanced GT3 mechanical layouts:
    /// - Mid-Engine (Ferrari 296 GT3 / Huracan GT3 Evo2 / McLaren 720S GT3): 43/57 weight, razor turn-in.
    /// - Front-Mid Engine (Mercedes-AMG GT3 Evo / BMW M4 GT3): 51/49 weight, ultra-planted kerb compliance.
    /// - Rear-Engine (Porsche 911 GT3 R 992): 39/61 weight, monster traction & trail-braking rotation.
    /// Zero allocations, zero UnityEngine dependencies.
    /// </summary>
    public static class AetherGt3Factory
    {
        public static CarConfig2026 CreateGt3MidEngine()
        {
            var cfg = CreateBaseGt3(
                VehicleClassKind.Gt3MidEngine,
                dryMassKg: 1295f,
                comLocal: new Vec3(0f, 0.435f, -0.18f),       // 43% Front / 57% Rear
                inertiaDiag: new Vec3(2080f, 2460f, 610f),
                wheelbaseM: 2.66f,
                frontTrackM: 1.69f,
                rearTrackM: 1.66f,
                frontAxleZ: 1.48f,
                rearAxleZ: -1.18f,
                maxIceKw: 432f,                                // ~580 hp BoP 3.0L TT V6 / 5.2L V10
                idleRpm: 1850f,
                redlineRpm: 8500f,
                finalDrive: 3.72f,
                frontSpringNPerM: 172000f,
                rearSpringNPerM: 188000f,
                frontArbNPerM: 52000f,
                rearArbNPerM: 26000f,
                brakeBiasFront: 0.575f,
                diffPreloadNm: 95f,
                diffPowerLock: 0.48f,
                diffCoastLock: 0.34f);
            return cfg;
        }

        public static CarConfig2026 CreateGt3FrontMid()
        {
            var cfg = CreateBaseGt3(
                VehicleClassKind.Gt3FrontMid,
                dryMassKg: 1315f,
                comLocal: new Vec3(0f, 0.450f, 0.04f),         // 51% Front / 49% Rear
                inertiaDiag: new Vec3(2240f, 2680f, 650f),
                wheelbaseM: 2.63f,
                frontTrackM: 1.71f,
                rearTrackM: 1.68f,
                frontAxleZ: 1.30f,
                rearAxleZ: -1.33f,
                maxIceKw: 428f,                                // ~575 hp BoP 6.2L NA V8 / 3.0L I6 TT
                idleRpm: 1550f,
                redlineRpm: 7450f,
                finalDrive: 3.55f,
                frontSpringNPerM: 192000f,
                rearSpringNPerM: 168000f,
                frontArbNPerM: 58000f,
                rearArbNPerM: 22000f,
                brakeBiasFront: 0.590f,
                diffPreloadNm: 115f,
                diffPowerLock: 0.52f,
                diffCoastLock: 0.38f);
            return cfg;
        }

        public static CarConfig2026 CreateGt3RearEngine()
        {
            var cfg = CreateBaseGt3(
                VehicleClassKind.Gt3RearEngine,
                dryMassKg: 1285f,
                comLocal: new Vec3(0f, 0.445f, -0.28f),        // 39% Front / 61% Rear (992 GT3 R)
                inertiaDiag: new Vec3(2040f, 2520f, 620f),
                wheelbaseM: 2.51f,
                frontTrackM: 1.66f,
                rearTrackM: 1.68f,
                frontAxleZ: 1.50f,
                rearAxleZ: -1.01f,
                maxIceKw: 416f,                                // ~558 hp BoP 4.2L NA Flat-6
                idleRpm: 1900f,
                redlineRpm: 9250f,
                finalDrive: 3.92f,
                frontSpringNPerM: 158000f,
                rearSpringNPerM: 205000f,
                frontArbNPerM: 48000f,
                rearArbNPerM: 24000f,
                brakeBiasFront: 0.555f,
                diffPreloadNm: 105f,
                diffPowerLock: 0.54f,
                diffCoastLock: 0.42f);
            return cfg;
        }

        private static CarConfig2026 CreateBaseGt3(
            VehicleClassKind cls,
            float dryMassKg,
            Vec3 comLocal,
            Vec3 inertiaDiag,
            float wheelbaseM,
            float frontTrackM,
            float rearTrackM,
            float frontAxleZ,
            float rearAxleZ,
            float maxIceKw,
            float idleRpm,
            float redlineRpm,
            float finalDrive,
            float frontSpringNPerM,
            float rearSpringNPerM,
            float frontArbNPerM,
            float rearArbNPerM,
            float brakeBiasFront,
            float diffPreloadNm,
            float diffPowerLock,
            float diffCoastLock)
        {
            var cfg = new CarConfig2026
            {
                VehicleClass = cls,
                HasActiveAero = false,
                HasHybridMguk = false,
                MaxForwardGears = 6,
                UpshiftDurationS = 0.052f,
                DownshiftDurationS = 0.060f,
                DiffPreloadNm = diffPreloadNm,
                OptimalHotPressureBar = 1.85f,                 // ACC Pirelli DHE 26.8 PSI sweet spot
                TirePeakSlipDeg = 8.6f,                        // Communicable GT3 sidewall slip peak
                HandlingAssist = KernelHandlingAssistMode.CodemastersEdge,
                DefaultAssistStrength = 1.0f,
                ForgivingAssistStrength = 1.0f,
                AbsTrailBrakeCorneringFactor = 0.38f,
                TcOffTrackMinThrottleFloor = 0.35f,
                OffTrackSpeedDragScale = 1.0f,

                DryMassKg = dryMassKg,
                CenterOfMassLocalM = comLocal,
                InertiaDiagonalKgM2 = inertiaDiag,

                WheelbaseM = wheelbaseM,
                FrontTrackM = frontTrackM,
                RearTrackM = rearTrackM,
                FrontWheelRadiusM = 0.340f,                    // 305/680-18 GT3 front
                RearWheelRadiusM = 0.352f,                     // 325/705-18 GT3 rear
                FrontWheelInertiaKgM2 = 1.42f,
                RearWheelInertiaKgM2 = 1.68f,

                // Compliant GT3 coilover suspension (swallows Nordschleife kerbs cleanly)
                RestSpringLengthM = 0.175f,
                MaxCompressionM = 0.082f,
                MaxDroopM = 0.095f,
                FrontCornerSpringNPerM = frontSpringNPerM,
                RearCornerSpringNPerM = rearSpringNPerM,
                FrontHeaveSpringNPerM = 0f,                    // Pure GT3 corner coilovers (no F1 heave spring)
                RearHeaveSpringNPerM = 0f,
                FrontArbNPerM = frontArbNPerM,
                RearArbNPerM = rearArbNPerM,
                FrontPackerGapM = 0.044f,
                RearPackerGapM = 0.052f,
                PackerStiffnessNPerM = 420000f,                // Progressive urethane bumpstop
                FrontBumpSlowNsPerM = 11200f,
                FrontBumpFastNsPerM = 4800f,                   // High-speed blowoff for kerbs
                FrontReboundSlowNsPerM = 14800f,
                FrontReboundFastNsPerM = 6200f,
                RearBumpSlowNsPerM = 10800f,
                RearBumpFastNsPerM = 4600f,
                RearReboundSlowNsPerM = 14200f,
                RearReboundFastNsPerM = 5900f,
                DamperKneeVelMps = 0.055f,
                FrontStaticCamberDeg = -3.6f,                  // Classic ACC GT3 aggressive front camber
                RearStaticCamberDeg = -2.7f,
                FrontCamberGainDegPerM = -14f,
                RearCamberGainDegPerM = -11f,
                FrontToeDeg = -0.08f,
                RearToeDeg = 0.18f,
                AckermannFactor = 0.28f,
                AntiDiveFactor = 0.18f,
                AntiSquatFactor = 0.16f,
                MaxSteerDegLowSpeed = 29.0f,
                MaxSteerDegHighSpeed = 9.5f,

                // FIA GT3 Aero: Splitter + Diveplanes + Flat Floor + Swan-Neck Rear Wing
                AirDensityKgM3 = 1.225f,
                ZFrontWingClA = 0.50f,                         // Front splitter + diveplanes
                ZFloorClA = 0.54f,                             // Flat floor + rear diffuser
                ZRearWingClA = 0.64f,                          // Swan-neck GT3 wing
                ZDragCdA = 0.90f,                              // Authentic GT3 ~270-282 kph Vmax
                XFrontWingClA = 0.50f,                         // No active aero in FIA GT3
                XFloorClA = 0.54f,
                XRearWingClA = 0.64f,
                XDragCdA = 0.90f,
                OptimalVenturiHeightM = 0.058f,                // Optimal GT3 front splitter ride height (58mm)
                AeroStallHeightM = 0.022f,                     // Splitter stall/scrape below 22mm
                FrontAxleZLocalM = frontAxleZ,
                RearAxleZLocalM = rearAxleZ,

                // Pure ICE Powertrain + Bosch Motorsport Brakes + Salisbury Mechanical LSD
                IdleRpm = idleRpm,
                RedlineRpm = redlineRpm,
                MaxIcePowerKw = maxIceKw,
                MaxMgukDeployKw = 0f,
                MaxMgukHarvestKw = 0f,
                BatteryCapacityMj = 0f,
                FinalDriveRatio = finalDrive,
                MaxFrontBrakeTorqueNm = 4950f,                 // 390mm 6-piston Brembo/AP Racing steel discs
                MaxRearBrakeTorqueNm = 3650f,
                BrakeBiasFront01 = brakeBiasFront,
                DiffPowerLock01 = diffPowerLock,
                DiffCoastLock01 = diffCoastLock,
                MaxFuelKg = 120f,                              // FIA GT3 endurance fuel cell
                AmbientTempC = 23f,

                FrontCompound = CompoundKind.Gt3DryDhe,
                RearCompound = CompoundKind.Gt3DryDhe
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
