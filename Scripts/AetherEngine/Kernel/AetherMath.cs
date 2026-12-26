using System;
using System.Numerics;
using System.Runtime.CompilerServices;

namespace Aether.Kernel
{
    /// <summary>
    /// Headless, zero-GC, Burst/IL2CPP-compatible 3D vector primitive for the Aether Engine v3.2 simulation kernel.
    /// Zero UnityEngine dependencies so the entire physics core runs deterministically on any thread or server.
    /// </summary>
    [Serializable]
    public struct Vec3
    {
        public float X;
        public float Y;
        public float Z;

        public static readonly Vec3 Zero = new Vec3(0f, 0f, 0f);
        public static readonly Vec3 One = new Vec3(1f, 1f, 1f);
        public static readonly Vec3 Up = new Vec3(0f, 1f, 0f);
        public static readonly Vec3 Down = new Vec3(0f, -1f, 0f);
        public static readonly Vec3 Right = new Vec3(1f, 0f, 0f);
        public static readonly Vec3 Forward = new Vec3(0f, 0f, 1f);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public Vec3(float x, float y, float z)
        {
            X = x;
            Y = y;
            Z = z;
        }

        public float SqrMagnitude
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => X * X + Y * Y + Z * Z;
        }

        public float Magnitude
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => MathF.Sqrt(X * X + Y * Y + Z * Z);
        }

        public Vec3 Normalized
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get
            {
                float sq = X * X + Y * Y + Z * Z;
                if (sq < 1e-12f) return Zero;
                float inv = 1f / MathF.Sqrt(sq);
                return new Vec3(X * inv, Y * inv, Z * inv);
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Vec3 operator +(Vec3 a, Vec3 b) => new Vec3(a.X + b.X, a.Y + b.Y, a.Z + b.Z);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Vec3 operator -(Vec3 a, Vec3 b) => new Vec3(a.X - b.X, a.Y - b.Y, a.Z - b.Z);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Vec3 operator -(Vec3 a) => new Vec3(-a.X, -a.Y, -a.Z);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Vec3 operator *(Vec3 a, float s) => new Vec3(a.X * s, a.Y * s, a.Z * s);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Vec3 operator *(float s, Vec3 a) => new Vec3(a.X * s, a.Y * s, a.Z * s);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Vec3 operator /(Vec3 a, float s)
        {
            float inv = 1f / s;
            return new Vec3(a.X * inv, a.Y * inv, a.Z * inv);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static float Dot(Vec3 a, Vec3 b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static float Distance(Vec3 a, Vec3 b) => (a - b).Magnitude;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Vec3 Cross(Vec3 a, Vec3 b) => new Vec3(
            a.Y * b.Z - a.Z * b.Y,
            a.Z * b.X - a.X * b.Z,
            a.X * b.Y - a.Y * b.X);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Vec3 Lerp(Vec3 a, Vec3 b, float t) => new Vec3(
            a.X + (b.X - a.X) * t,
            a.Y + (b.Y - a.Y) * t,
            a.Z + (b.Z - a.Z) * t);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Vec3 ProjectOnPlane(Vec3 v, Vec3 planeNormal)
        {
            float d = Dot(v, planeNormal);
            return new Vec3(v.X - planeNormal.X * d, v.Y - planeNormal.Y * d, v.Z - planeNormal.Z * d);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool IsFinite() =>
            AetherMath.IsFinite(X) && AetherMath.IsFinite(Y) && AetherMath.IsFinite(Z);
    }

    /// <summary>
    /// Headless unit quaternion (x, y, z, w) matching Unity's left-handed coordinate convention.
    /// </summary>
    [Serializable]
    public struct Quat
    {
        public float X;
        public float Y;
        public float Z;
        public float W;

        public static readonly Quat Identity = new Quat(0f, 0f, 0f, 1f);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public Quat(float x, float y, float z, float w)
        {
            X = x; Y = y; Z = z; W = w;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public Quat Normalized()
        {
            float sq = X * X + Y * Y + Z * Z + W * W;
            if (sq < 1e-12f) return Identity;
            float inv = 1f / MathF.Sqrt(sq);
            return new Quat(X * inv, Y * inv, Z * inv, W * inv);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public Quat Conjugate() => new Quat(-X, -Y, -Z, W);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Quat operator *(Quat a, Quat b) => new Quat(
            a.W * b.X + a.X * b.W + a.Y * b.Z - a.Z * b.Y,
            a.W * b.Y - a.X * b.Z + a.Y * b.W + a.Z * b.X,
            a.W * b.Z + a.X * b.Y - a.Y * b.X + a.Z * b.W,
            a.W * b.W - a.X * b.X - a.Y * b.Y - a.Z * b.Z);

        /// <summary>Rotates vector v by unit quaternion q (zero allocations).</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public Vec3 Rotate(Vec3 v)
        {
            float tx = 2f * (Y * v.Z - Z * v.Y);
            float ty = 2f * (Z * v.X - X * v.Z);
            float tz = 2f * (X * v.Y - Y * v.X);
            return new Vec3(
                v.X + W * tx + (Y * tz - Z * ty),
                v.Y + W * ty + (Z * tx - X * tz),
                v.Z + W * tz + (X * ty - Y * tx));
        }

        /// <summary>Rotates vector v by inverse (conjugate) of unit quaternion q.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public Vec3 InverseRotate(Vec3 v)
        {
            float tx = 2f * (-Y * v.Z + Z * v.Y);
            float ty = 2f * (-Z * v.X + X * v.Z);
            float tz = 2f * (-X * v.Y + Y * v.X);
            return new Vec3(
                v.X + W * tx + (-Y * tz + Z * ty),
                v.Y + W * ty + (-Z * tx + X * tz),
                v.Z + W * tz + (-X * ty + Y * tx));
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Quat FromAxisAngle(Vec3 axisNormalized, float angleRad)
        {
            float half = angleRad * 0.5f;
            float s = MathF.Sin(half);
            return new Quat(axisNormalized.X * s, axisNormalized.Y * s, axisNormalized.Z * s, MathF.Cos(half));
        }

        /// <summary>Integrates world angular velocity omega (rad/s) over dt seconds.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Quat Integrate(Quat q, Vec3 worldOmega, float dt)
        {
            float halfDt = 0.5f * dt;
            Quat dq = new Quat(
                worldOmega.X * halfDt,
                worldOmega.Y * halfDt,
                worldOmega.Z * halfDt,
                0f) * q;
            return new Quat(q.X + dq.X, q.Y + dq.Y, q.Z + dq.Z, q.W + dq.W).Normalized();
        }

        /// <summary>Shortest-path normalized linear interpolation (nlerp) for 60-120 Hz render smoothing.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Quat Nlerp(Quat a, Quat b, float t)
        {
            float dot = a.X * b.X + a.Y * b.Y + a.Z * b.Z + a.W * b.W;
            if (dot < 0f)
            {
                b = new Quat(-b.X, -b.Y, -b.Z, -b.W);
            }
            return new Quat(
                a.X + (b.X - a.X) * t,
                a.Y + (b.Y - a.Y) * t,
                a.Z + (b.Z - a.Z) * t,
                a.W + (b.W - a.W) * t).Normalized();
        }
    }

    /// <summary>
    /// 4-wide vector math for all 4 corners (FL, FR, RL, RR).
    /// System.Numerics may map these operations to hardware SIMD depending on the Unity runtime and target.
    /// </summary>
    public static class AetherSimd4
    {
        public static readonly Vector4 Zero = Vector4.Zero;
        public static readonly Vector4 One = Vector4.One;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Vector4 Clamp(Vector4 v, Vector4 min, Vector4 max) =>
            Vector4.Min(Vector4.Max(v, min), max);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Vector4 Clamp(Vector4 v, float min, float max) =>
            Vector4.Min(Vector4.Max(v, new Vector4(min)), new Vector4(max));

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Vector4 Clamp01(Vector4 v) =>
            Vector4.Min(Vector4.Max(v, Vector4.Zero), Vector4.One);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Vector4 Lerp(Vector4 a, Vector4 b, Vector4 t) =>
            a + (b - a) * t;

        /// <summary>
        /// Fast 4-wide Padé approximation of exp(-x^2) for thermal/pressure curves.
        /// Absolute error is below 2e-6 over x in [-3, 3].
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Vector4 FastGaussian4(Vector4 x)
        {
            Vector4 x2 = Clamp(x * x, 0f, 25f);
            Vector4 y = x2 * 0.125f;
            Vector4 y2 = y * y;
            Vector4 y3 = y2 * y;
            Vector4 numerator = new Vector4(120f) - y * 60f + y2 * 12f - y3;
            Vector4 denominator = new Vector4(120f) + y * 60f + y2 * 12f + y3;
            Vector4 p = numerator / denominator;
            p *= p;
            p *= p;
            p *= p;
            return p;
        }

        /// <summary>
        /// Vectorized 4-corner load-sensitivity curve: (Fz / refLoad)^(-0.085).
        /// A degree-6 binomial approximation keeps absolute error below 0.001 across 0.12x..4.5x nominal load.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Vector4 LoadSensitivity4(Vector4 fzN, float refLoadN)
        {
            Vector4 norm = Vector4.Max(new Vector4(0.12f), fzN * (1f / refLoadN));
            Vector4 sqrtN = Vector4.SquareRoot(norm);
            Vector4 fourthN = Vector4.SquareRoot(sqrtN);
            Vector4 u = fourthN - One;
            Vector4 u2 = u * u;
            Vector4 u3 = u2 * u;
            Vector4 u4 = u2 * u2;
            Vector4 u5 = u4 * u;
            Vector4 u6 = u3 * u3;
            Vector4 powNeg = One - 0.34f * u + 0.2278f * u2 - 0.177684f * u3
                             + 0.14836614f * u4 - 0.12878181f * u5 + 0.11461581f * u6;
            return Clamp(powNeg, 0.84f, 1.24f);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static float GetLane(Vector4 v, int lane)
        {
            switch (lane)
            {
                case 0: return v.X;
                case 1: return v.Y;
                case 2: return v.Z;
                default: return v.W;
            }
        }
    }

    /// <summary>
    /// Scalar math utilities with deterministic NaN/Inf sanitization for high-frequency sim loops.
    /// </summary>
    public static class AetherMath
    {
        public const float Pi = 3.1415926535897932f;
        public const float TwoPi = 6.2831853071795865f;
        public const float Deg2Rad = Pi / 180f;
        public const float Rad2Deg = 180f / Pi;
        public const float GravityMps2 = 9.80665f;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool IsFinite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static float Sanitize(float v, float fallback = 0f) => IsFinite(v) ? v : fallback;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static float Max(float a, float b) => MathF.Max(a, b);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static float Abs(float v) => MathF.Abs(v);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static float Clamp(float v, float min, float max) => v < min ? min : (v > max ? max : v);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static float Clamp01(float v) => v < 0f ? 0f : (v > 1f ? 1f : v);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static float Lerp(float a, float b, float t) => a + (b - a) * t;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static float SmoothStep(float edge0, float edge1, float x)
        {
            float t = Clamp01((x - edge0) / MathF.Max(1e-6f, edge1 - edge0));
            return t * t * (3f - 2f * t);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static float InverseLerp(float a, float b, float v)
        {
            float d = b - a;
            return MathF.Abs(d) > 1e-8f ? Clamp01((v - a) / d) : 0f;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static float MoveTowards(float cur, float target, float maxDelta)
        {
            float diff = target - cur;
            if (MathF.Abs(diff) <= maxDelta) return target;
            return cur + MathF.Sign(diff) * maxDelta;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static float ExpSmooth(float cur, float target, float rateHz, float dt)
        {
            float alpha = 1f - MathF.Exp(-MathF.Max(0f, rateHz) * dt);
            return cur + (target - cur) * alpha;
        }

        /// <summary>Fast deterministic Gaussian approximation used by the simulation kernels.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static float FastGaussian(float x)
        {
            float x2 = Clamp(x * x, 0f, 25f);
            float y = x2 * 0.125f;
            float y2 = y * y;
            float y3 = y2 * y;
            float p = (120f - 60f * y + 12f * y2 - y3) /
                      (120f + 60f * y + 12f * y2 + y3);
            float p2 = p * p;
            p2 *= p2;
            p2 *= p2;
            return p2;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static float Repeat(float v, float length) =>
            Clamp(v - MathF.Floor(v / length) * length, 0f, length);
    }
}
