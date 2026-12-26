using System;
using System.Numerics;
using System.Runtime.CompilerServices;

namespace Aether.Kernel
{
    /// <summary>
    /// Headless Zero-GC Atmospheric, 3D Wind/Gust, Track Evolution, and 1:1 Visual-Sync Spatial Puddle Kernel.
    /// - CIPM / ISA Barometric + Magnus-Tetens Moist-Air Density (altitude, ambient temp, humidity)
    /// - Deterministic Multi-Frequency 3D Wind + Spatial Gust Turbulence Field
    /// - Dynamic Track Temperature (solar insolation, cloud cover, rain evaporative cooling) & Rubber Groove evolution
    /// - Exact 1:1 world-space spatial puddle depth synchronized with Aether_TrackSurface_URP.shader
    /// Zero heap allocations, zero UnityEngine dependencies.
    /// </summary>
    public static class AetherEnvironmentKernel
    {
        public const float StandardAirDensityKgM3 = 1.225f;
        private const float GasConstantDryAir = 287.058f;   // J / (kg * K)
        private const float GasConstantWaterVapor = 461.495f;

        /// <summary>
        /// Computes exact moist-air density rho (kg/m^3) via ISA Barometric Altitude + Magnus-Tetens Vapor Pressure.
        /// Sea-level 15C dry -> ~1.225 kg/m^3; Mexico City (2285m, 24C) -> ~0.955 kg/m^3 (-22% aero & cooling).
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static float ComputeMoistAirDensityKgM3(float altitudeM, float ambientTempC, float relativeHumidity01)
        {
            float alt = AetherMath.Clamp(altitudeM, -300f, 4500f);
            float tempC = AetherMath.Clamp(ambientTempC, -20f, 60f);
            float rh = AetherMath.Clamp01(relativeHumidity01);
            float tempK = tempC + 273.15f;

            // ISA barometric pressure P(h) in Pascals
            float pTotalPa = 101325f * MathF.Pow(1f - 2.25577e-5f * alt, 5.25588f);

            // Magnus-Tetens saturation vapor pressure (Pa)
            float pSatPa = 610.78f * MathF.Exp((17.27f * tempC) / (tempC + 237.3f));
            float pVaporPa = rh * pSatPa;
            float pDryPa = MathF.Max(10000f, pTotalPa - pVaporPa);

            float rho = (pDryPa / (GasConstantDryAir * tempK)) + (pVaporPa / (GasConstantWaterVapor * tempK));
            return AetherMath.Clamp(AetherMath.Sanitize(rho, StandardAirDensityKgM3), 0.72f, 1.50f);
        }

        /// <summary>
        /// Evaluates deterministic 3D world wind velocity (m/s) with multi-frequency gusting and spatial track variation.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Vec3 SampleWindWorldMps(in EnvironmentConfig env, Vec3 worldPos, double simTimeS)
        {
            if (env.BaseWindWorldMps.SqrMagnitude < 1e-4f && env.WindGustMps < 1e-3f)
                return Vec3.Zero;

            float t = (float)(simTimeS % 3600.0);
            float spatialPhase = worldPos.X * 0.0085f + worldPos.Z * 0.0062f;

            // Incommensurate low-frequency gust harmonics (zero RNG, 100% replay-deterministic)
            float gustWave = 0.55f * MathF.Sin(t * 0.37f + spatialPhase)
                           + 0.30f * MathF.Sin(t * 0.83f - spatialPhase * 1.3f)
                           + 0.15f * MathF.Cos(t * 1.41f + spatialPhase * 0.7f);

            float crossWave = MathF.Sin(t * 0.29f + spatialPhase * 0.9f);

            Vec3 baseDir = env.BaseWindWorldMps.SqrMagnitude > 1e-4f
                ? env.BaseWindWorldMps.Normalized
                : new Vec3(1f, 0f, 0f);
            Vec3 perpDir = new Vec3(-baseDir.Z, 0f, baseDir.X);

            float rainGustScale = 1f + AetherMath.Clamp01(env.RainIntensity01) * 0.55f;
            float gustMag = env.WindGustMps * rainGustScale;

            return env.BaseWindWorldMps
                 + baseDir * (gustWave * gustMag)
                 + perpDir * (crossWave * gustMag * 0.35f);
        }

        /// <summary>
        /// Equilibrium track surface temperature (C) from ambient air, solar insolation, rain, and standing water.
        /// Clamped slightly near ambient in heavy rain so wet tarmac never drops unnaturally 8C below air temp.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static float ComputeTargetTrackTempC(in EnvironmentConfig envCfg)
        {
            float rain = AetherMath.Clamp01(envCfg.RainIntensity01);
            float wet = AetherMath.Clamp01(envCfg.TrackWetness01);
            float solar = AetherMath.Clamp01(envCfg.SolarLoad01) * (1f - rain * 0.85f);
            float wetCoolFloor = MathF.Max(0f, envCfg.AmbientTempC - 0.5f);
            return MathF.Max(wetCoolFloor, envCfg.AmbientTempC + solar * 13.0f - rain * 1.6f - wet * 0.9f);
        }

        /// <summary>
        /// Advances live atmospheric density, track temperature evolution, rubber groove, and local wind.
        /// </summary>
        public static void StepEnvironment(
            ref EnvironmentSimState envState,
            in EnvironmentConfig envCfg,
            Vec3 carWorldPos,
            double simTimeS,
            float dt)
        {
            float rain = AetherMath.Clamp01(envCfg.RainIntensity01);
            float wet = AetherMath.Clamp01(envCfg.TrackWetness01);

            // Live moist-air density from altitude, ambient temp, and rain-boosted humidity
            float effHumidity = AetherMath.Clamp01(envCfg.RelativeHumidity01 + rain * 0.35f + wet * 0.12f);
            float rho = ComputeMoistAirDensityKgM3(envCfg.AltitudeM, envCfg.AmbientTempC, effHumidity);
            envState.AirDensityKgM3 = rho;
            envState.AirDensityRatio = rho / StandardAirDensityKgM3;

            // Dynamic track surface temperature equilibrium (solar heating minus rain evaporative cooling)
            float targetTrackTempC = ComputeTargetTrackTempC(in envCfg);
            if (envState.LiveTrackTempC < -10f)
                envState.LiveTrackTempC = targetTrackTempC;
            else
                envState.LiveTrackTempC = AetherMath.ExpSmooth(envState.LiveTrackTempC, targetTrackTempC, 0.25f, dt);

            // Session rubber groove evolution (builds slowly in dry, washes down gently in heavy rain)
            float baseGroove = AetherMath.Clamp01(envCfg.BaseRubberGroove01);
            if (envState.LiveRubberGroove01 <= 0.001f && baseGroove > 0.001f)
                envState.LiveRubberGroove01 = baseGroove;

            float grooveRate = rain > 0.25f ? (-0.0012f * rain) : 0.00018f;
            envState.LiveRubberGroove01 = AetherMath.Clamp(envState.LiveRubberGroove01 + grooveRate * dt, 0.15f, 1.0f);

            // Sample live 3D wind vector at chassis location
            envState.LiveWindWorldMps = SampleWindWorldMps(in envCfg, carWorldPos, simTimeS);
        }

        /// <summary>
        /// Exact C# twin of AetherHashNoise in Aether_TrackSurface_URP.shader so physics spatial puddles
        /// match rendered mirror puddles 1:1 in world space!
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static float HashNoise2D(float px, float pz)
        {
            float ix = MathF.Floor(px);
            float iz = MathF.Floor(pz);
            float fx = px - ix;
            float fz = pz - iz;
            fx = fx * fx * (3f - 2f * fx);
            fz = fz * fz * (3f - 2f * fz);

            float h00 = HashCorner(ix, iz);
            float h10 = HashCorner(ix + 1f, iz);
            float h01 = HashCorner(ix, iz + 1f);
            float h11 = HashCorner(ix + 1f, iz + 1f);

            float a = h00 + (h10 - h00) * fx;
            float b = h01 + (h11 - h01) * fx;
            return a + (b - a) * fz;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static float HashCorner(float x, float z)
        {
            float d = x * 127.1f + z * 311.7f;
            float s = MathF.Sin(d) * 43758.5453f;
            return s - MathF.Floor(s);
        }

        /// <summary>
        /// Computes exact local standing-water depth (mm) synchronized 1:1 with Aether_TrackSurface_URP.shader
        /// spatial puddle drainage basins. Enables authentic asymmetric left/right puddle hydroplaning & drag!
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static float SampleSpatialPuddleDepthMm(float worldX, float worldZ, float trackWetness01)
        {
            float wet = AetherMath.Clamp01(trackWetness01);
            if (wet < 0.02f) return 0f;

            float basin = HashNoise2D(worldX * 0.055f, worldZ * 0.055f);
            float med = HashNoise2D(worldX * 0.19f + 7.3f, worldZ * 0.19f + 13.1f);
            float micro = HashNoise2D(worldX * 0.62f, worldZ * 0.62f);
            float puddleHeight = basin * 0.56f + med * 0.30f + micro * 0.14f;

            float puddleMask = AetherMath.SmoothStep(0.47f, 0.66f, puddleHeight + wet * 0.14f) * wet;
            // Base damp film (0..2.2mm) + deep spatial puddle basins (up to +5.8mm -> 8.0mm total)
            return wet * 2.2f + puddleMask * 5.8f;
        }

        /// <summary>
        /// 4-Wide Hardware SIMD Standing-Water Asymmetric Displacement Drag (N) for all 4 wheels.
        /// Hitting a deep puddle on one side generates authentic hydrodynamic drag & steering tug!
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Vector4 ComputeStandingWaterDrag4(Vector4 waterDepthMm4, Vector4 wheelSpeedMps4, float tyreWidthM)
        {
            Vector4 depthM = Vector4.Max(Vector4.Zero, waterDepthMm4 - new Vector4(0.8f)) * 0.001f;
            Vector4 v2 = wheelSpeedMps4 * wheelSpeedMps4;
            // Hydrodynamic water-wedge displacement: F_water = 0.5 * rho_water(1000) * Cd(0.42) * width * depth * v^2
            float kWater = 0.5f * 1000f * 0.42f * tyreWidthM;
            return AetherSimd4.Clamp(depthM * v2 * kWater, 0f, 1650f);
        }
    }
}
