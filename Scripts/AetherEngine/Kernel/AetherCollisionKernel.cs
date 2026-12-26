using System;
using System.Runtime.CompilerServices;

namespace Aether.Kernel
{
    /// <summary>
    /// Codemasters/Kunos-grade Glancing Barrier Collision, Multi-Zone Damage, and
    /// Procedural Laser-Scan Micro-Bump Surface Undulation Kernel.
    /// Guarantees zero wall-sticking on Armco scrapes while feeding wing/suspension damage directly
    /// back into the aero and kinematics kernels. Zero allocations, zero UnityEngine dependencies.
    /// </summary>
    public static class AetherCollisionKernel
    {
        public struct BarrierImpactResult
        {
            public Vec3 ImpulseWorld;
            public Vec3 AngularImpulseWorld;
            public float ImpactSeverity01;
        }

        /// <summary>
        /// Deterministic procedural laser-scan micro-bump height (meters) for asphalt, serrated kerbs,
        /// grass, and gravel so tyres & suspension feel alive even on clean track ribbons.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static float SampleSurfaceMicroBumpM(Vec3 worldPos, SurfaceKind surface)
        {
            switch (surface)
            {
                case SurfaceKind.MainAsphalt:
                case SurfaceKind.RunoffAsphalt:
                {
                    // Subtle 1-2mm Nürburgring tarmac undulations
                    float s1 = MathF.Sin(worldPos.X * 1.9f + worldPos.Z * 1.7f);
                    float s2 = MathF.Sin(worldPos.X * 6.3f - worldPos.Z * 5.1f);
                    return (s1 * 0.0011f + s2 * 0.0005f);
                }
                case SurfaceKind.Kerb:
                {
                    // Realistic 4mm periodic rumble-strip vibration (3D kerb geometry provides primary vertical profile)
                    float tooth = MathF.Sin((worldPos.X + worldPos.Z) * 14.5f);
                    return MathF.Max(0f, tooth) * 0.004f;
                }
                case SurfaceKind.Grass:
                {
                    float g1 = MathF.Sin(worldPos.X * 3.1f) * MathF.Cos(worldPos.Z * 2.8f);
                    float g2 = MathF.Sin(worldPos.X * 9.7f + worldPos.Z * 8.3f);
                    return g1 * 0.016f + g2 * 0.008f;
                }
                case SurfaceKind.Gravel:
                {
                    float r1 = MathF.Sin(worldPos.X * 11.4f + worldPos.Z * 13.1f);
                    float r2 = MathF.Cos(worldPos.X * 23.0f - worldPos.Z * 19.7f);
                    return r1 * 0.022f + r2 * 0.011f;
                }
                default:
                    return 0f;
            }
        }

        /// <summary>
        /// Resolves a glancing barrier contact with zero wall-sticking and updates multi-zone car damage.
        /// </summary>
        public static BarrierImpactResult ResolveBarrierImpact(
            ref ChassisSimState state,
            in CarConfig2026 cfg,
            Vec3 contactPointWorld,
            Vec3 contactNormalWorld,
            float penetrationM,
            float damageScale01 = 1f)
        {
            // Flatten barrier normal onto horizontal plane so angled barriers NEVER catapult or flip the car vertically
            Vec3 n = new Vec3(contactNormalWorld.X, 0f, contactNormalWorld.Z).Normalized;
            if (n.SqrMagnitude < 0.5f) return default;

            Vec3 r = contactPointWorld - state.PositionWorld;
            Vec3 rPlanar = new Vec3(r.X, 0f, r.Z);
            Vec3 pointVel = state.LinearVelWorld + Vec3.Cross(state.AngularVelWorld, r);
            float vn = Vec3.Dot(pointVel, n);

            // Already separating
            if (vn >= 0f && penetrationM <= 0.002f) return default;

            float totalMass = cfg.DryMassKg + state.FuelKg;
            // Gentle glancing correction (PhysX already resolves primary rigid-body normal bounce; avoids double-impulse launch)
            float restitution = 0.08f;
            float jNormal = -(1f + restitution) * MathF.Min(0f, vn) * totalMass * 0.22f;
            if (penetrationM > 0.004f)
                jNormal += MathF.Min(penetrationM, 0.08f) * totalMass * 4.5f;

            // Ultra-low glancing tangential friction (0.04) prevents velcro wall-sticking at 250 kph!
            Vec3 vTan = pointVel - n * vn;
            vTan.Y = 0f;
            float tanSpeed = vTan.Magnitude;
            Vec3 jTan = tanSpeed > 0.05f
                ? -(vTan / tanSpeed) * MathF.Min(jNormal * 0.04f, tanSpeed * totalMass * 0.08f)
                : Vec3.Zero;

            Vec3 totalImpulse = n * jNormal + jTan;
            totalImpulse.Y = 0f;
            // Yaw-only angular kick (zero pitch/roll launch torque from wall brushes)
            Vec3 rawAng = Vec3.Cross(rPlanar, totalImpulse);
            Vec3 angImpulse = new Vec3(0f, AetherMath.Clamp(rawAng.Y * 0.25f, -totalMass * 2.5f, totalMass * 2.5f), 0f);

            // Apply velocity correction directly to headless state
            state.LinearVelWorld = state.LinearVelWorld + totalImpulse / totalMass;
            state.AngularVelWorld = state.AngularVelWorld + new Vec3(
                angImpulse.X / cfg.InertiaDiagonalKgM2.X,
                angImpulse.Y / cfg.InertiaDiagonalKgM2.Y,
                angImpulse.Z / cfg.InertiaDiagonalKgM2.Z);

            // Multi-zone damage attribution based on impact point in chassis local frame
            float closingSpeedMps = MathF.Max(0f, -vn);
            float severity = AetherMath.Clamp01((closingSpeedMps - 8.5f) / 28f) * AetherMath.Clamp01(damageScale01);
            if (severity > 0.01f)
            {
                Vec3 localHit = state.RotationWorld.InverseRotate(r);
                if (localHit.Z > 1.2f)
                {
                    // Front wing endplate / mainplane impact
                    if (localHit.X < 0f)
                        state.Damage.FrontWingLeft01 = AetherMath.Clamp01(state.Damage.FrontWingLeft01 + severity * 0.85f);
                    else
                        state.Damage.FrontWingRight01 = AetherMath.Clamp01(state.Damage.FrontWingRight01 + severity * 0.85f);
                }
                else if (localHit.Z < -1.1f)
                {
                    state.Damage.RearWing01 = AetherMath.Clamp01(state.Damage.RearWing01 + severity * 0.70f);
                }

                // Corner wheel/wishbone damage if impact occurs near an axle
                if (severity > 0.18f)
                {
                    int corner = (localHit.Z >= 0f ? 0 : 2) + (localHit.X >= 0f ? 1 : 0);
                    state.Damage.SuspensionDamage01[corner] = AetherMath.Clamp01(
                        state.Damage.SuspensionDamage01[corner] + (severity - 0.15f) * 0.65f);
                }
            }

            return new BarrierImpactResult
            {
                ImpulseWorld = totalImpulse,
                AngularImpulseWorld = angImpulse,
                ImpactSeverity01 = severity
            };
        }
    }
}
