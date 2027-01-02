using System;
using System.Runtime.CompilerServices;

namespace Aether.Kernel
{
    /// <summary>
    /// Complete bit-exact simulation state snapshot for deterministic 400 Hz rewind,
    /// full-physics replay resume, verification hashing, and future transport-agnostic rollback.
    /// 100% blittable value type — zero heap allocations, zero UnityEngine dependencies.
    /// </summary>
    [Serializable]
    public struct AetherKernelFullState
    {
        public uint TickIndex;
        public double SimTimeS;
        public EnvironmentSimState EnvState;
        public ChassisSimState State;
        public ulong StateHash64;
    }

    /// <summary>
    /// Compact 16-byte quantized driver input packet for 400 Hz deterministic input recording
    /// (6.4 KB/sec at 400 Hz). Transport-agnostic and endian-safe across ARM64 & x86_64.
    /// </summary>
    [Serializable]
    public struct AetherInputFrame
    {
        public uint TickIndex;
        public short SteerQ15;      // -32767 .. +32767
        public ushort ThrottleQ16;  // 0 .. 65535
        public ushort BrakeQ16;     // 0 .. 65535
        public ushort ClutchQ16;    // 0 .. 65535
        public byte Flags0;         // bit0:Upshift, bit1:Downshift, bit2:MOM, bit3:PitLimiter, bit4:Abs, bit5:AeroXMode
        public byte Modes1;         // low nibble: ErsModeKind, high nibble: TcModeKind
        public ushort Reserved;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static AetherInputFrame Pack(uint tick, in DriverControlInput input)
        {
            byte flags = 0;
            if (input.UpshiftRequest) flags |= 1 << 0;
            if (input.DownshiftRequest) flags |= 1 << 1;
            if (input.ManualOverrideMom) flags |= 1 << 2;
            if (input.PitLimiterActive) flags |= 1 << 3;
            if (input.AbsEnabled) flags |= 1 << 4;
            if (input.RequestedAeroMode == AeroModeKind.XModeLowDrag) flags |= 1 << 5;

            byte modes = (byte)((((byte)input.ErsMode) & 0x0F) | ((((byte)input.TcMode) & 0x0F) << 4));

            return new AetherInputFrame
            {
                TickIndex = tick,
                SteerQ15 = (short)MathF.Round(AetherMath.Clamp(input.SteeringNorm, -1f, 1f) * 32767f),
                ThrottleQ16 = (ushort)MathF.Round(AetherMath.Clamp01(input.Throttle01) * 65535f),
                BrakeQ16 = (ushort)MathF.Round(AetherMath.Clamp01(input.Brake01) * 65535f),
                ClutchQ16 = (ushort)MathF.Round(AetherMath.Clamp01(input.Clutch01) * 65535f),
                Flags0 = flags,
                Modes1 = modes,
                Reserved = 0
            };
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void Unpack(out DriverControlInput input)
        {
            input = new DriverControlInput
            {
                SteeringNorm = SteerQ15 * (1f / 32767f),
                Throttle01 = ThrottleQ16 * (1f / 65535f),
                Brake01 = BrakeQ16 * (1f / 65535f),
                Clutch01 = ClutchQ16 * (1f / 65535f),
                UpshiftRequest = (Flags0 & (1 << 0)) != 0,
                DownshiftRequest = (Flags0 & (1 << 1)) != 0,
                ManualOverrideMom = (Flags0 & (1 << 2)) != 0,
                PitLimiterActive = (Flags0 & (1 << 3)) != 0,
                AbsEnabled = (Flags0 & (1 << 4)) != 0,
                RequestedAeroMode = (Flags0 & (1 << 5)) != 0 ? AeroModeKind.XModeLowDrag : AeroModeKind.ZModeHighDownforce,
                ErsMode = (ErsModeKind)(Modes1 & 0x0F),
                TcMode = (TcModeKind)((Modes1 >> 4) & 0x0F)
            };
        }
    }

    /// <summary>
    /// Compact 80-byte visual & telemetry keyframe for silky-smooth replay scrubbing,
    /// slow-motion playback, and .aetherghost binary lap files (~144 KB per 90s lap at 20 Hz).
    /// </summary>
    [Serializable]
    public struct AetherCompactPoseFrame
    {
        public float SimTimeS;
        public float LapTimeS;
        public float SplineDistanceM;
        public Vec3 PositionWorld;
        public Quat RotationWorld;
        public Vec3 LinearVelWorld;
        public Corner4<float> WheelHubYLocalM;
        public float FrontSteerRad;
        public float WheelSpinRadFL;
        public float WheelSpinRadRL;
        public float EngineRpm;
        public float ActiveAeroBlend01;
        public sbyte Gear;
        public byte ThrottleByte;
        public byte BrakeByte;
        public byte Flags; // bit0:ErsDeploy, bit1:BrakeLight, bit2:SkidSparks, bit3:TcCut

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static AetherCompactPoseFrame Capture(
            in AetherSimKernel kernel,
            in DriverControlInput input,
            float lapTimeS,
            float splineDistM)
        {
            byte flags = 0;
            if (kernel.State.MgukPowerKw > 15f) flags |= 1 << 0;
            if (input.Brake01 > 0.05f || kernel.State.IsClipping) flags |= 1 << 1;
            if (kernel.State.SkidBlockBottoming01 > 0.15f) flags |= 1 << 2;
            if (kernel.State.TcSparkCut01 > 0.05f) flags |= 1 << 3;

            return new AetherCompactPoseFrame
            {
                SimTimeS = (float)kernel.SimTimeS,
                LapTimeS = lapTimeS,
                SplineDistanceM = splineDistM,
                PositionWorld = kernel.State.PositionWorld,
                RotationWorld = kernel.State.RotationWorld,
                LinearVelWorld = kernel.State.LinearVelWorld,
                WheelHubYLocalM = new Corner4<float>
                {
                    FL = kernel.State.Wheels.FL.HubLocalM.Y,
                    FR = kernel.State.Wheels.FR.HubLocalM.Y,
                    RL = kernel.State.Wheels.RL.HubLocalM.Y,
                    RR = kernel.State.Wheels.RR.HubLocalM.Y
                },
                FrontSteerRad = 0.5f * (kernel.State.Wheels.FL.SteerAngleRad + kernel.State.Wheels.FR.SteerAngleRad),
                WheelSpinRadFL = kernel.State.Wheels.FL.SpinAngleRad,
                WheelSpinRadRL = kernel.State.Wheels.RL.SpinAngleRad,
                EngineRpm = kernel.State.EngineRpm,
                ActiveAeroBlend01 = kernel.State.ActiveAeroBlend01,
                Gear = (sbyte)AetherMath.Clamp(kernel.State.Gear, -1, 12),
                ThrottleByte = (byte)MathF.Round(AetherMath.Clamp01(input.Throttle01) * 255f),
                BrakeByte = (byte)MathF.Round(AetherMath.Clamp01(input.Brake01) * 255f),
                Flags = flags
            };
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static AetherCompactPoseFrame Interpolate(in AetherCompactPoseFrame a, in AetherCompactPoseFrame b, float alpha)
        {
            alpha = AetherMath.Clamp01(alpha);
            float dSpinF = b.WheelSpinRadFL - a.WheelSpinRadFL;
            if (dSpinF > AetherMath.Pi) dSpinF -= AetherMath.TwoPi;
            else if (dSpinF < -AetherMath.Pi) dSpinF += AetherMath.TwoPi;

            float dSpinR = b.WheelSpinRadRL - a.WheelSpinRadRL;
            if (dSpinR > AetherMath.Pi) dSpinR -= AetherMath.TwoPi;
            else if (dSpinR < -AetherMath.Pi) dSpinR += AetherMath.TwoPi;

            return new AetherCompactPoseFrame
            {
                SimTimeS = AetherMath.Lerp(a.SimTimeS, b.SimTimeS, alpha),
                LapTimeS = AetherMath.Lerp(a.LapTimeS, b.LapTimeS, alpha),
                SplineDistanceM = AetherMath.Lerp(a.SplineDistanceM, b.SplineDistanceM, alpha),
                PositionWorld = Vec3.Lerp(a.PositionWorld, b.PositionWorld, alpha),
                RotationWorld = Quat.Nlerp(a.RotationWorld, b.RotationWorld, alpha),
                LinearVelWorld = Vec3.Lerp(a.LinearVelWorld, b.LinearVelWorld, alpha),
                WheelHubYLocalM = new Corner4<float>
                {
                    FL = AetherMath.Lerp(a.WheelHubYLocalM.FL, b.WheelHubYLocalM.FL, alpha),
                    FR = AetherMath.Lerp(a.WheelHubYLocalM.FR, b.WheelHubYLocalM.FR, alpha),
                    RL = AetherMath.Lerp(a.WheelHubYLocalM.RL, b.WheelHubYLocalM.RL, alpha),
                    RR = AetherMath.Lerp(a.WheelHubYLocalM.RR, b.WheelHubYLocalM.RR, alpha)
                },
                FrontSteerRad = AetherMath.Lerp(a.FrontSteerRad, b.FrontSteerRad, alpha),
                WheelSpinRadFL = AetherMath.Repeat(a.WheelSpinRadFL + dSpinF * alpha, AetherMath.TwoPi),
                WheelSpinRadRL = AetherMath.Repeat(a.WheelSpinRadRL + dSpinR * alpha, AetherMath.TwoPi),
                EngineRpm = AetherMath.Lerp(a.EngineRpm, b.EngineRpm, alpha),
                ActiveAeroBlend01 = AetherMath.Lerp(a.ActiveAeroBlend01, b.ActiveAeroBlend01, alpha),
                Gear = alpha < 0.5f ? a.Gear : b.Gear,
                ThrottleByte = (byte)MathF.Round(AetherMath.Lerp(a.ThrottleByte, b.ThrottleByte, alpha)),
                BrakeByte = (byte)MathF.Round(AetherMath.Lerp(a.BrakeByte, b.BrakeByte, alpha)),
                Flags = alpha < 0.5f ? a.Flags : b.Flags
            };
        }
    }

    /// <summary>
    /// Zero-GC, endian-deterministic IEEE-754 binary serializer, FNV-1a 64-bit state hasher,
    /// and IEEE 802.3 CRC32 integrity validator for Project Aether's 400 Hz headless kernel.
    /// </summary>
    public static class AetherStateSerializer
    {
        public const uint FullStateMagic = 0x54534541u; // "AEST"
        public const ushort FormatVersion = 1;
        public const int InputFrameByteSize = 16;
        public const int CompactPoseByteSize = 92;
        public const int MaxFullStateByteSize = 2048;

        private const ulong FnvOffsetBasis64 = 14695981039346656037UL;
        private const ulong FnvPrime64 = 1099511628211UL;

        private static readonly uint[] Crc32Table = BuildCrc32Table();

        private static uint[] BuildCrc32Table()
        {
            var table = new uint[256];
            for (uint i = 0; i < 256; i++)
            {
                uint c = i;
                for (int k = 0; k < 8; k++)
                    c = (c & 1u) != 0 ? (0xEDB88320u ^ (c >> 1)) : (c >> 1);
                table[i] = c;
            }
            return table;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static uint ComputeCrc32(byte[] data, int offset, int count)
        {
            uint crc = 0xFFFFFFFFu;
            int end = offset + count;
            for (int i = offset; i < end; i++)
                crc = Crc32Table[(crc ^ data[i]) & 0xFFu] ^ (crc >> 8);
            return crc ^ 0xFFFFFFFFu;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static ulong HashStringFnv1a64(string text)
        {
            ulong h = FnvOffsetBasis64;
            if (string.IsNullOrEmpty(text)) return h;
            for (int i = 0; i < text.Length; i++)
            {
                char ch = text[i];
                h = (h ^ (byte)(ch & 0xFF)) * FnvPrime64;
                h = (h ^ (byte)((ch >> 8) & 0xFF)) * FnvPrime64;
            }
            return h;
        }

        // --- Low-level zero-GC little-endian primitives ---
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void WriteU16(byte[] dst, ref int pos, ushort v)
        {
            dst[pos++] = (byte)(v & 0xFF);
            dst[pos++] = (byte)((v >> 8) & 0xFF);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static ushort ReadU16(byte[] src, ref int pos)
        {
            int v = src[pos] | (src[pos + 1] << 8);
            pos += 2;
            return (ushort)v;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void WriteI16(byte[] dst, ref int pos, short v) => WriteU16(dst, ref pos, (ushort)v);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static short ReadI16(byte[] src, ref int pos) => (short)ReadU16(src, ref pos);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void WriteU32(byte[] dst, ref int pos, uint v)
        {
            dst[pos++] = (byte)(v & 0xFF);
            dst[pos++] = (byte)((v >> 8) & 0xFF);
            dst[pos++] = (byte)((v >> 16) & 0xFF);
            dst[pos++] = (byte)((v >> 24) & 0xFF);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static uint ReadU32(byte[] src, ref int pos)
        {
            uint v = (uint)src[pos]
                   | ((uint)src[pos + 1] << 8)
                   | ((uint)src[pos + 2] << 16)
                   | ((uint)src[pos + 3] << 24);
            pos += 4;
            return v;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void WriteI32(byte[] dst, ref int pos, int v) => WriteU32(dst, ref pos, (uint)v);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int ReadI32(byte[] src, ref int pos) => (int)ReadU32(src, ref pos);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void WriteU64(byte[] dst, ref int pos, ulong v)
        {
            WriteU32(dst, ref pos, (uint)(v & 0xFFFFFFFFUL));
            WriteU32(dst, ref pos, (uint)(v >> 32));
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static ulong ReadU64(byte[] src, ref int pos)
        {
            ulong lo = ReadU32(src, ref pos);
            ulong hi = ReadU32(src, ref pos);
            return lo | (hi << 32);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static int CanonicalFloatBits(float v)
        {
            // Canonicalize -0.0f -> +0.0f and NaN -> 0 for strict cross-CPU determinism
            if (v == 0f || float.IsNaN(v)) return 0;
            return BitConverter.SingleToInt32Bits(v);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static long CanonicalDoubleBits(double v)
        {
            if (v == 0.0 || double.IsNaN(v)) return 0L;
            return BitConverter.DoubleToInt64Bits(v);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void WriteF32(byte[] dst, ref int pos, float v) => WriteU32(dst, ref pos, (uint)CanonicalFloatBits(v));

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static float ReadF32(byte[] src, ref int pos) => BitConverter.Int32BitsToSingle(ReadI32(src, ref pos));

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void WriteF64(byte[] dst, ref int pos, double v) => WriteU64(dst, ref pos, (ulong)CanonicalDoubleBits(v));

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static double ReadF64(byte[] src, ref int pos) => BitConverter.Int64BitsToDouble((long)ReadU64(src, ref pos));

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void WriteVec3(byte[] dst, ref int pos, in Vec3 v)
        {
            WriteF32(dst, ref pos, v.X);
            WriteF32(dst, ref pos, v.Y);
            WriteF32(dst, ref pos, v.Z);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Vec3 ReadVec3(byte[] src, ref int pos) =>
            new Vec3(ReadF32(src, ref pos), ReadF32(src, ref pos), ReadF32(src, ref pos));

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void WriteQuat(byte[] dst, ref int pos, in Quat q)
        {
            WriteF32(dst, ref pos, q.X);
            WriteF32(dst, ref pos, q.Y);
            WriteF32(dst, ref pos, q.Z);
            WriteF32(dst, ref pos, q.W);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Quat ReadQuat(byte[] src, ref int pos) =>
            new Quat(ReadF32(src, ref pos), ReadF32(src, ref pos), ReadF32(src, ref pos), ReadF32(src, ref pos));

        // --- Streaming FNV-1a 64-bit State Hash (Zero Allocation) ---
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void HashU32(ref ulong h, uint v)
        {
            h = (h ^ (v & 0xFFu)) * FnvPrime64;
            h = (h ^ ((v >> 8) & 0xFFu)) * FnvPrime64;
            h = (h ^ ((v >> 16) & 0xFFu)) * FnvPrime64;
            h = (h ^ ((v >> 24) & 0xFFu)) * FnvPrime64;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void HashU64(ref ulong h, ulong v)
        {
            HashU32(ref h, (uint)(v & 0xFFFFFFFFUL));
            HashU32(ref h, (uint)(v >> 32));
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void HashF32(ref ulong h, float v) => HashU32(ref h, (uint)CanonicalFloatBits(v));

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void HashVec3(ref ulong h, in Vec3 v)
        {
            HashF32(ref h, v.X);
            HashF32(ref h, v.Y);
            HashF32(ref h, v.Z);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void HashQuat(ref ulong h, in Quat q)
        {
            HashF32(ref h, q.X);
            HashF32(ref h, q.Y);
            HashF32(ref h, q.Z);
            HashF32(ref h, q.W);
        }

        /// <summary>
        /// Computes a bit-exact 64-bit FNV-1a determinism digest of the entire physics state
        /// (pose, velocities, aero, powertrain, thermals, all 4 wheels, damage, and environment).
        /// </summary>
        public static ulong ComputeStateHash64(in AetherKernelFullState full)
        {
            ulong h = FnvOffsetBasis64;
            HashU32(ref h, full.TickIndex);
            HashU64(ref h, (ulong)CanonicalDoubleBits(full.SimTimeS));

            HashF32(ref h, full.EnvState.AirDensityKgM3);
            HashF32(ref h, full.EnvState.LiveTrackTempC);
            HashF32(ref h, full.EnvState.LiveRubberGroove01);
            HashVec3(ref h, in full.EnvState.LiveWindWorldMps);

            ref readonly ChassisSimState s = ref full.State;
            HashVec3(ref h, in s.PositionWorld);
            HashQuat(ref h, in s.RotationWorld);
            HashVec3(ref h, in s.LinearVelWorld);
            HashVec3(ref h, in s.AngularVelWorld);
            HashF32(ref h, s.FrontRideHeightM);
            HashF32(ref h, s.RearRideHeightM);
            HashF32(ref h, s.ActiveAeroBlend01);
            HashF32(ref h, s.FloorStallBlend01);
            HashU32(ref h, (uint)s.Gear);
            HashF32(ref h, s.EngineRpm);
            HashF32(ref h, s.ShiftTimerS);
            HashF32(ref h, s.ClutchEngagement01);
            HashF32(ref h, s.TurboBoost01);
            HashF32(ref h, s.BatterySoc01);
            HashF32(ref h, s.FuelKg);
            HashF32(ref h, s.EngineWaterTempC);
            HashF32(ref h, s.EngineOilTempC);
            HashF32(ref h, s.BatteryTempC);
            HashF32(ref h, s.PowertrainThermalDerate01);
            HashF32(ref h, s.TcSparkPhase01);
            HashF32(ref h, s.AbsPulsePhase01);
            HashF32(ref h, s.DrivelineTwistRad);
            HashF32(ref h, s.DrivelineTwistVelRadS);
            HashF32(ref h, s.FuelSloshLocalX);
            HashF32(ref h, s.FuelSloshLocalZ);
            HashF32(ref h, s.FuelSloshVelX);
            HashF32(ref h, s.FuelSloshVelZ);
            HashF32(ref h, s.ChassisTorsionRad);
            HashF32(ref h, s.ChassisTorsionVelRadS);
            HashF32(ref h, s.FrontMgukPowerKw);
            HashF32(ref h, s.VirtualEnergyMj);

            for (int i = 0; i < 4; i++)
            {
                WheelSimState w = s.Wheels[i];
                HashF32(ref h, w.CompressionM);
                HashF32(ref h, w.CompressionVelMps);
                HashF32(ref h, w.SteerAngleRad);
                HashF32(ref h, w.AngularVelRadS);
                HashF32(ref h, w.SpinAngleRad);
                HashF32(ref h, w.SlipRatioRelaxed);
                HashF32(ref h, w.SlipAngleRelaxedRad);
                HashF32(ref h, w.TempInnerC);
                HashF32(ref h, w.TempCenterC);
                HashF32(ref h, w.TempOuterC);
                HashF32(ref h, w.TempCarcassC);
                HashF32(ref h, w.TempSurfaceFlashC);
                HashF32(ref h, w.RimGasTempC);
                HashF32(ref h, w.PressureBar);
                HashF32(ref h, w.Wear01);
                HashF32(ref h, w.FlatSpot01);
                HashF32(ref h, w.FlatSpotAngleRad);
                HashF32(ref h, w.BrakeDiscTempC);
                HashF32(ref h, w.BrakeGlaze01);
            }

            HashF32(ref h, s.Damage.FrontWingLeft01);
            HashF32(ref h, s.Damage.FrontWingRight01);
            HashF32(ref h, s.Damage.RearWing01);
            HashF32(ref h, s.Damage.PlankWearMm);
            return h;
        }

        // --- Input Frame Serialization (16 bytes) ---
        public static int WriteInputFrame(in AetherInputFrame frame, byte[] dst, int offset)
        {
            int pos = offset;
            WriteU32(dst, ref pos, frame.TickIndex);
            WriteI16(dst, ref pos, frame.SteerQ15);
            WriteU16(dst, ref pos, frame.ThrottleQ16);
            WriteU16(dst, ref pos, frame.BrakeQ16);
            WriteU16(dst, ref pos, frame.ClutchQ16);
            dst[pos++] = frame.Flags0;
            dst[pos++] = frame.Modes1;
            WriteU16(dst, ref pos, frame.Reserved);
            return pos - offset;
        }

        public static bool TryReadInputFrame(byte[] src, int offset, int length, out AetherInputFrame frame)
        {
            frame = default;
            if (src == null || length < InputFrameByteSize || offset + InputFrameByteSize > src.Length)
                return false;
            int pos = offset;
            frame.TickIndex = ReadU32(src, ref pos);
            frame.SteerQ15 = ReadI16(src, ref pos);
            frame.ThrottleQ16 = ReadU16(src, ref pos);
            frame.BrakeQ16 = ReadU16(src, ref pos);
            frame.ClutchQ16 = ReadU16(src, ref pos);
            frame.Flags0 = src[pos++];
            frame.Modes1 = src[pos++];
            frame.Reserved = ReadU16(src, ref pos);
            return true;
        }

        // --- Compact Pose Frame Serialization (84 bytes) ---
        public static int WriteCompactPoseFrame(in AetherCompactPoseFrame frame, byte[] dst, int offset)
        {
            int pos = offset;
            WriteF32(dst, ref pos, frame.SimTimeS);
            WriteF32(dst, ref pos, frame.LapTimeS);
            WriteF32(dst, ref pos, frame.SplineDistanceM);
            WriteVec3(dst, ref pos, in frame.PositionWorld);
            WriteQuat(dst, ref pos, in frame.RotationWorld);
            WriteVec3(dst, ref pos, in frame.LinearVelWorld);
            WriteF32(dst, ref pos, frame.WheelHubYLocalM.FL);
            WriteF32(dst, ref pos, frame.WheelHubYLocalM.FR);
            WriteF32(dst, ref pos, frame.WheelHubYLocalM.RL);
            WriteF32(dst, ref pos, frame.WheelHubYLocalM.RR);
            WriteF32(dst, ref pos, frame.FrontSteerRad);
            WriteF32(dst, ref pos, frame.WheelSpinRadFL);
            WriteF32(dst, ref pos, frame.WheelSpinRadRL);
            WriteF32(dst, ref pos, frame.EngineRpm);
            WriteF32(dst, ref pos, frame.ActiveAeroBlend01);
            dst[pos++] = (byte)frame.Gear;
            dst[pos++] = frame.ThrottleByte;
            dst[pos++] = frame.BrakeByte;
            dst[pos++] = frame.Flags;
            return pos - offset;
        }

        public static bool TryReadCompactPoseFrame(byte[] src, int offset, int length, out AetherCompactPoseFrame frame)
        {
            frame = default;
            if (src == null || length < CompactPoseByteSize || offset + CompactPoseByteSize > src.Length)
                return false;
            int pos = offset;
            frame.SimTimeS = ReadF32(src, ref pos);
            frame.LapTimeS = ReadF32(src, ref pos);
            frame.SplineDistanceM = ReadF32(src, ref pos);
            frame.PositionWorld = ReadVec3(src, ref pos);
            frame.RotationWorld = ReadQuat(src, ref pos);
            frame.LinearVelWorld = ReadVec3(src, ref pos);
            frame.WheelHubYLocalM.FL = ReadF32(src, ref pos);
            frame.WheelHubYLocalM.FR = ReadF32(src, ref pos);
            frame.WheelHubYLocalM.RL = ReadF32(src, ref pos);
            frame.WheelHubYLocalM.RR = ReadF32(src, ref pos);
            frame.FrontSteerRad = ReadF32(src, ref pos);
            frame.WheelSpinRadFL = ReadF32(src, ref pos);
            frame.WheelSpinRadRL = ReadF32(src, ref pos);
            frame.EngineRpm = ReadF32(src, ref pos);
            frame.ActiveAeroBlend01 = ReadF32(src, ref pos);
            frame.Gear = (sbyte)src[pos++];
            frame.ThrottleByte = src[pos++];
            frame.BrakeByte = src[pos++];
            frame.Flags = src[pos++];
            return true;
        }

        // --- Full Physics State Serialization (Bit-Exact + CRC32) ---
        public static int WriteFullState(in AetherKernelFullState full, byte[] dst, int offset)
        {
            int pos = offset;
            WriteU32(dst, ref pos, FullStateMagic);
            WriteU16(dst, ref pos, FormatVersion);
            int payloadLenPos = pos;
            WriteU16(dst, ref pos, 0); // patched after write

            WriteU32(dst, ref pos, full.TickIndex);
            WriteF64(dst, ref pos, full.SimTimeS);
            WriteU64(dst, ref pos, full.StateHash64);

            // EnvironmentSimState
            WriteF32(dst, ref pos, full.EnvState.AirDensityKgM3);
            WriteF32(dst, ref pos, full.EnvState.AirDensityRatio);
            WriteF32(dst, ref pos, full.EnvState.LiveTrackTempC);
            WriteF32(dst, ref pos, full.EnvState.LiveRubberGroove01);
            WriteVec3(dst, ref pos, in full.EnvState.LiveWindWorldMps);

            // ChassisSimState
            ref readonly ChassisSimState s = ref full.State;
            WriteVec3(dst, ref pos, in s.PositionWorld);
            WriteQuat(dst, ref pos, in s.RotationWorld);
            WriteVec3(dst, ref pos, in s.LinearVelWorld);
            WriteVec3(dst, ref pos, in s.AngularVelWorld);
            WriteVec3(dst, ref pos, in s.AccelLocalMps2);

            WriteF32(dst, ref pos, s.FrontRideHeightM);
            WriteF32(dst, ref pos, s.RearRideHeightM);
            WriteF32(dst, ref pos, s.PitchDeg);
            WriteF32(dst, ref pos, s.RollDeg);
            WriteF32(dst, ref pos, s.YawSlipDeg);

            WriteF32(dst, ref pos, s.ActiveAeroBlend01);
            WriteF32(dst, ref pos, s.DownforceFrontN);
            WriteF32(dst, ref pos, s.DownforceRearN);
            WriteF32(dst, ref pos, s.TotalDragN);
            WriteF32(dst, ref pos, s.AeroSideForceN);
            WriteF32(dst, ref pos, s.AeroPitchTorqueNm);
            WriteF32(dst, ref pos, s.AeroYawTorqueNm);
            WriteF32(dst, ref pos, s.AeroBalanceFrontPct);
            WriteF32(dst, ref pos, s.FloorStallBlend01);
            WriteF32(dst, ref pos, s.SkidBlockBottoming01);
            WriteF32(dst, ref pos, s.DirtyAirFactor01);
            WriteF32(dst, ref pos, s.LiveAirDensityKgM3);
            WriteVec3(dst, ref pos, in s.LiveWindWorldMps);

            WriteI32(dst, ref pos, s.Gear);
            WriteF32(dst, ref pos, s.EngineRpm);
            WriteF32(dst, ref pos, s.ShiftTimerS);
            WriteF32(dst, ref pos, s.ClutchEngagement01);
            WriteF32(dst, ref pos, s.IcePowerKw);
            WriteF32(dst, ref pos, s.TurboBoost01);
            WriteF32(dst, ref pos, s.MgukPowerKw);
            WriteF32(dst, ref pos, s.BatterySoc01);
            WriteF32(dst, ref pos, s.LapHarvestedMj);
            WriteF32(dst, ref pos, s.FuelKg);
            WriteF32(dst, ref pos, s.EngineWaterTempC);
            WriteF32(dst, ref pos, s.EngineOilTempC);
            WriteF32(dst, ref pos, s.BatteryTempC);
            WriteF32(dst, ref pos, s.PowertrainThermalDerate01);
            WriteF32(dst, ref pos, s.FilteredRearHydBrakeNm);
            WriteF32(dst, ref pos, s.LiveBrakeBiasFront01);
            WriteF32(dst, ref pos, s.TcIntervention01);
            WriteF32(dst, ref pos, s.TcSparkCut01);
            WriteF32(dst, ref pos, s.TcMgukTrim01);
            WriteF32(dst, ref pos, s.TcSparkPhase01);
            WriteF32(dst, ref pos, s.PrevRearMaxSlipRatio);
            WriteF32(dst, ref pos, s.AbsIntervention01);
            WriteF32(dst, ref pos, s.AbsPulsePhase01);
            WriteF32(dst, ref pos, s.DrivelineTwistRad);
            WriteF32(dst, ref pos, s.DrivelineTwistVelRadS);
            WriteF32(dst, ref pos, s.FuelSloshLocalX);
            WriteF32(dst, ref pos, s.FuelSloshLocalZ);
            WriteF32(dst, ref pos, s.FuelSloshVelX);
            WriteF32(dst, ref pos, s.FuelSloshVelZ);
            WriteF32(dst, ref pos, s.ChassisTorsionRad);
            WriteF32(dst, ref pos, s.ChassisTorsionVelRadS);
            WriteF32(dst, ref pos, s.FrontMgukPowerKw);
            WriteF32(dst, ref pos, s.VirtualEnergyMj);

            WriteF32(dst, ref pos, s.SteeringRackTorqueNm);
            WriteF32(dst, ref pos, s.LiveFrontRollCenterM);
            WriteF32(dst, ref pos, s.LiveRearRollCenterM);
            WriteF32(dst, ref pos, s.CounterSteerAssistDeg);

            byte chassisFlags = 0;
            if (s.IsAeroStalled) chassisFlags |= 1 << 0;
            if (s.IsClipping) chassisFlags |= 1 << 1;
            if (s.ManualOverrideActive) chassisFlags |= 1 << 2;
            dst[pos++] = chassisFlags;

            // 4 Wheels
            for (int i = 0; i < 4; i++)
            {
                WheelSimState w = s.Wheels[i];
                WriteVec3(dst, ref pos, in w.HubLocalM);
                WriteF32(dst, ref pos, w.CompressionM);
                WriteF32(dst, ref pos, w.CompressionVelMps);
                WriteF32(dst, ref pos, w.SteerAngleRad);
                WriteF32(dst, ref pos, w.DynamicCamberDeg);
                WriteF32(dst, ref pos, w.ToeDeg);
                WriteF32(dst, ref pos, w.NormalLoadN);
                WriteF32(dst, ref pos, w.TyreDeflectionM);
                WriteF32(dst, ref pos, w.EffectiveRadiusM);
                WriteF32(dst, ref pos, w.DynamicVerticalStiffnessNPerM);
                WriteF32(dst, ref pos, w.AngularVelRadS);
                WriteF32(dst, ref pos, w.SpinAngleRad);
                WriteF32(dst, ref pos, w.SlipRatioRaw);
                WriteF32(dst, ref pos, w.SlipAngleRawRad);
                WriteF32(dst, ref pos, w.SlipRatioRelaxed);
                WriteF32(dst, ref pos, w.SlipAngleRelaxedRad);
                WriteF32(dst, ref pos, w.SlipVelocityMps);
                WriteF32(dst, ref pos, w.ForceLongN);
                WriteF32(dst, ref pos, w.ForceLatN);
                WriteF32(dst, ref pos, w.SelfAligningTorqueNm);
                WriteF32(dst, ref pos, w.CombinedUtilization);
                WriteF32(dst, ref pos, w.TempInnerC);
                WriteF32(dst, ref pos, w.TempCenterC);
                WriteF32(dst, ref pos, w.TempOuterC);
                WriteF32(dst, ref pos, w.TempCarcassC);
                WriteF32(dst, ref pos, w.TempSurfaceFlashC);
                WriteF32(dst, ref pos, w.RimGasTempC);
                WriteF32(dst, ref pos, w.PressureBar);
                WriteF32(dst, ref pos, w.PressureGripMult);
                WriteF32(dst, ref pos, w.ThermalCarcassMult);
                WriteF32(dst, ref pos, w.ThermalTreadMult);
                WriteF32(dst, ref pos, w.Wear01);
                WriteF32(dst, ref pos, w.Graining01);
                WriteF32(dst, ref pos, w.Blistering01);
                WriteF32(dst, ref pos, w.FlatSpot01);
                WriteF32(dst, ref pos, w.FlatSpotAngleRad);
                WriteF32(dst, ref pos, w.FlatSpotVibNm);
                WriteF32(dst, ref pos, w.BrakeGlaze01);
                WriteF32(dst, ref pos, w.DirtContamination01);
                WriteF32(dst, ref pos, w.MarbleContamination01);
                WriteF32(dst, ref pos, w.Hydroplane01);
                WriteF32(dst, ref pos, w.ThermalGripMult);
                WriteF32(dst, ref pos, w.BrakeDiscTempC);
                WriteF32(dst, ref pos, w.AppliedBrakeTorqueNm);
                dst[pos++] = (byte)w.ContactSurface;
                dst[pos++] = (byte)(w.Grounded ? 1 : 0);
            }

            // CarDamageState
            WriteF32(dst, ref pos, s.Damage.FrontWingLeft01);
            WriteF32(dst, ref pos, s.Damage.FrontWingRight01);
            WriteF32(dst, ref pos, s.Damage.RearWing01);
            WriteF32(dst, ref pos, s.Damage.FloorPlank01);
            WriteF32(dst, ref pos, s.Damage.PlankWearMm);
            for (int i = 0; i < 4; i++) WriteF32(dst, ref pos, s.Damage.SuspensionDamage01[i]);
            for (int i = 0; i < 4; i++) WriteF32(dst, ref pos, s.Damage.TyrePuncture01[i]);

            int payloadBytes = pos - (offset + 8);
            int patchPos = payloadLenPos;
            WriteU16(dst, ref patchPos, (ushort)payloadBytes);

            uint crc = ComputeCrc32(dst, offset, pos - offset);
            WriteU32(dst, ref pos, crc);
            return pos - offset;
        }

        public static bool TryReadFullState(byte[] src, int offset, int length, out AetherKernelFullState full)
        {
            full = default;
            if (src == null || length < 16 || offset + length > src.Length)
                return false;

            int pos = offset;
            uint magic = ReadU32(src, ref pos);
            ushort ver = ReadU16(src, ref pos);
            ushort payloadBytes = ReadU16(src, ref pos);
            int totalRequired = 8 + payloadBytes + 4;
            if (magic != FullStateMagic || ver != FormatVersion || length < totalRequired)
                return false;

            uint expectedCrc = ComputeCrc32(src, offset, 8 + payloadBytes);
            int crcPos = offset + 8 + payloadBytes;
            uint storedCrc = ReadU32(src, ref crcPos);
            if (expectedCrc != storedCrc)
                return false;

            full.TickIndex = ReadU32(src, ref pos);
            full.SimTimeS = ReadF64(src, ref pos);
            full.StateHash64 = ReadU64(src, ref pos);

            full.EnvState.AirDensityKgM3 = ReadF32(src, ref pos);
            full.EnvState.AirDensityRatio = ReadF32(src, ref pos);
            full.EnvState.LiveTrackTempC = ReadF32(src, ref pos);
            full.EnvState.LiveRubberGroove01 = ReadF32(src, ref pos);
            full.EnvState.LiveWindWorldMps = ReadVec3(src, ref pos);

            ChassisSimState s = default;
            s.PositionWorld = ReadVec3(src, ref pos);
            s.RotationWorld = ReadQuat(src, ref pos);
            s.LinearVelWorld = ReadVec3(src, ref pos);
            s.AngularVelWorld = ReadVec3(src, ref pos);
            s.AccelLocalMps2 = ReadVec3(src, ref pos);

            s.FrontRideHeightM = ReadF32(src, ref pos);
            s.RearRideHeightM = ReadF32(src, ref pos);
            s.PitchDeg = ReadF32(src, ref pos);
            s.RollDeg = ReadF32(src, ref pos);
            s.YawSlipDeg = ReadF32(src, ref pos);

            s.ActiveAeroBlend01 = ReadF32(src, ref pos);
            s.DownforceFrontN = ReadF32(src, ref pos);
            s.DownforceRearN = ReadF32(src, ref pos);
            s.TotalDragN = ReadF32(src, ref pos);
            s.AeroSideForceN = ReadF32(src, ref pos);
            s.AeroPitchTorqueNm = ReadF32(src, ref pos);
            s.AeroYawTorqueNm = ReadF32(src, ref pos);
            s.AeroBalanceFrontPct = ReadF32(src, ref pos);
            s.FloorStallBlend01 = ReadF32(src, ref pos);
            s.SkidBlockBottoming01 = ReadF32(src, ref pos);
            s.DirtyAirFactor01 = ReadF32(src, ref pos);
            s.LiveAirDensityKgM3 = ReadF32(src, ref pos);
            s.LiveWindWorldMps = ReadVec3(src, ref pos);

            s.Gear = ReadI32(src, ref pos);
            s.EngineRpm = ReadF32(src, ref pos);
            s.ShiftTimerS = ReadF32(src, ref pos);
            s.ClutchEngagement01 = ReadF32(src, ref pos);
            s.IcePowerKw = ReadF32(src, ref pos);
            s.TurboBoost01 = ReadF32(src, ref pos);
            s.MgukPowerKw = ReadF32(src, ref pos);
            s.BatterySoc01 = ReadF32(src, ref pos);
            s.LapHarvestedMj = ReadF32(src, ref pos);
            s.FuelKg = ReadF32(src, ref pos);
            s.EngineWaterTempC = ReadF32(src, ref pos);
            s.EngineOilTempC = ReadF32(src, ref pos);
            s.BatteryTempC = ReadF32(src, ref pos);
            s.PowertrainThermalDerate01 = ReadF32(src, ref pos);
            s.FilteredRearHydBrakeNm = ReadF32(src, ref pos);
            s.LiveBrakeBiasFront01 = ReadF32(src, ref pos);
            s.TcIntervention01 = ReadF32(src, ref pos);
            s.TcSparkCut01 = ReadF32(src, ref pos);
            s.TcMgukTrim01 = ReadF32(src, ref pos);
            s.TcSparkPhase01 = ReadF32(src, ref pos);
            s.PrevRearMaxSlipRatio = ReadF32(src, ref pos);
            s.AbsIntervention01 = ReadF32(src, ref pos);
            s.AbsPulsePhase01 = ReadF32(src, ref pos);
            s.DrivelineTwistRad = ReadF32(src, ref pos);
            s.DrivelineTwistVelRadS = ReadF32(src, ref pos);
            s.FuelSloshLocalX = ReadF32(src, ref pos);
            s.FuelSloshLocalZ = ReadF32(src, ref pos);
            s.FuelSloshVelX = ReadF32(src, ref pos);
            s.FuelSloshVelZ = ReadF32(src, ref pos);
            s.ChassisTorsionRad = ReadF32(src, ref pos);
            s.ChassisTorsionVelRadS = ReadF32(src, ref pos);
            s.FrontMgukPowerKw = ReadF32(src, ref pos);
            s.VirtualEnergyMj = ReadF32(src, ref pos);

            s.SteeringRackTorqueNm = ReadF32(src, ref pos);
            s.LiveFrontRollCenterM = ReadF32(src, ref pos);
            s.LiveRearRollCenterM = ReadF32(src, ref pos);
            s.CounterSteerAssistDeg = ReadF32(src, ref pos);

            byte chassisFlags = src[pos++];
            s.IsAeroStalled = (chassisFlags & (1 << 0)) != 0;
            s.IsClipping = (chassisFlags & (1 << 1)) != 0;
            s.ManualOverrideActive = (chassisFlags & (1 << 2)) != 0;

            for (int i = 0; i < 4; i++)
            {
                WheelSimState w = default;
                w.HubLocalM = ReadVec3(src, ref pos);
                w.CompressionM = ReadF32(src, ref pos);
                w.CompressionVelMps = ReadF32(src, ref pos);
                w.SteerAngleRad = ReadF32(src, ref pos);
                w.DynamicCamberDeg = ReadF32(src, ref pos);
                w.ToeDeg = ReadF32(src, ref pos);
                w.NormalLoadN = ReadF32(src, ref pos);
                w.TyreDeflectionM = ReadF32(src, ref pos);
                w.EffectiveRadiusM = ReadF32(src, ref pos);
                w.DynamicVerticalStiffnessNPerM = ReadF32(src, ref pos);
                w.AngularVelRadS = ReadF32(src, ref pos);
                w.SpinAngleRad = ReadF32(src, ref pos);
                w.SlipRatioRaw = ReadF32(src, ref pos);
                w.SlipAngleRawRad = ReadF32(src, ref pos);
                w.SlipRatioRelaxed = ReadF32(src, ref pos);
                w.SlipAngleRelaxedRad = ReadF32(src, ref pos);
                w.SlipVelocityMps = ReadF32(src, ref pos);
                w.ForceLongN = ReadF32(src, ref pos);
                w.ForceLatN = ReadF32(src, ref pos);
                w.SelfAligningTorqueNm = ReadF32(src, ref pos);
                w.CombinedUtilization = ReadF32(src, ref pos);
                w.TempInnerC = ReadF32(src, ref pos);
                w.TempCenterC = ReadF32(src, ref pos);
                w.TempOuterC = ReadF32(src, ref pos);
                w.TempCarcassC = ReadF32(src, ref pos);
                w.TempSurfaceFlashC = ReadF32(src, ref pos);
                w.RimGasTempC = ReadF32(src, ref pos);
                w.PressureBar = ReadF32(src, ref pos);
                w.PressureGripMult = ReadF32(src, ref pos);
                w.ThermalCarcassMult = ReadF32(src, ref pos);
                w.ThermalTreadMult = ReadF32(src, ref pos);
                w.Wear01 = ReadF32(src, ref pos);
                w.Graining01 = ReadF32(src, ref pos);
                w.Blistering01 = ReadF32(src, ref pos);
                w.FlatSpot01 = ReadF32(src, ref pos);
                w.FlatSpotAngleRad = ReadF32(src, ref pos);
                w.FlatSpotVibNm = ReadF32(src, ref pos);
                w.BrakeGlaze01 = ReadF32(src, ref pos);
                w.DirtContamination01 = ReadF32(src, ref pos);
                w.MarbleContamination01 = ReadF32(src, ref pos);
                w.Hydroplane01 = ReadF32(src, ref pos);
                w.ThermalGripMult = ReadF32(src, ref pos);
                w.BrakeDiscTempC = ReadF32(src, ref pos);
                w.AppliedBrakeTorqueNm = ReadF32(src, ref pos);
                w.ContactSurface = (SurfaceKind)src[pos++];
                w.Grounded = src[pos++] != 0;
                s.Wheels[i] = w;
            }

            s.Damage.FrontWingLeft01 = ReadF32(src, ref pos);
            s.Damage.FrontWingRight01 = ReadF32(src, ref pos);
            s.Damage.RearWing01 = ReadF32(src, ref pos);
            s.Damage.FloorPlank01 = ReadF32(src, ref pos);
            s.Damage.PlankWearMm = ReadF32(src, ref pos);
            for (int i = 0; i < 4; i++) s.Damage.SuspensionDamage01[i] = ReadF32(src, ref pos);
            for (int i = 0; i < 4; i++) s.Damage.TyrePuncture01[i] = ReadF32(src, ref pos);

            full.State = s;
            return true;
        }
    }
}
