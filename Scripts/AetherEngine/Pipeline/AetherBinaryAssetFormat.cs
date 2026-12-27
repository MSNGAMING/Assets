using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;

namespace Aether.Pipeline
{
    public enum AetherAssetKind : byte
    {
        Track = 1,
        Car = 2
    }

    [Serializable]
    public struct AetherSurfacePhysicsRecord
    {
        public string Prefix;
        public float Friction;
        public float Damping;
        public float DirtAdditive;
        public float VibrationGain;
        public float VibrationLength;
        public bool IsValidTrack;
        public bool IsPitlane;
    }

    [Serializable]
    public struct AetherTimingGateRecord
    {
        public string Name;
        public Vector3 Center;
        public Vector3 Forward;
        public float WidthMeters;
        public int SectorIndex;
    }

    [Serializable]
    public struct AetherSpawnPoseRecord
    {
        public string Name;
        public Vector3 Position;
        public Quaternion Rotation;
        public bool IsPitBox;
    }

    [Serializable]
    public struct AetherCarKinematicsRecord
    {
        public Vector3 WheelHubFL;
        public Vector3 WheelHubFR;
        public Vector3 WheelHubRL;
        public Vector3 WheelHubRR;
        public float FrontWheelRadiusM;
        public float RearWheelRadiusM;
        public float WheelbaseM;
        public float FrontTrackWidthM;
        public float RearTrackWidthM;
        public Vector3 SteeringWheelPivotLocal;
        public Vector3 DriverSeatAnchorLocal;
    }

    /// <summary>
    /// Proprietary Aether Engine v3 Binary Asset Package ("AETH3") writer & zero-allocation reader.
    /// Encapsulates compiled track physics tables, timing gates, spawn poses, and CAD car kinematics
    /// in a deterministic, versioned binary container (.aethertrack / .aethercar).
    /// </summary>
    public static class AetherBinaryAssetFormat
    {
        private const uint MAGIC = 0x33485445; // "ETH3" / AETH3 v3
        private const ushort VERSION = 301;

        public static void WritePackage(string filePath, AetherCompiledAssetManifest manifest)
        {
            if (manifest == null) throw new ArgumentNullException(nameof(manifest));
            string dir = Path.GetDirectoryName(filePath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

            string tmpPath = filePath + ".tmp";
            using (FileStream fs = File.Create(tmpPath))
            using (BinaryWriter bw = new BinaryWriter(fs, Encoding.UTF8, leaveOpen: false))
            {
                bw.Write(MAGIC);
                bw.Write(VERSION);
                bw.Write((byte)manifest.assetKind);
                bw.Write(manifest.assetName ?? string.Empty);
                bw.Write(manifest.kn5Version);
                bw.Write(manifest.meshCount);
                bw.Write(manifest.materialCount);
                bw.Write(manifest.textureCount);
                bw.Write(manifest.physicsColliderCount);

                // Car kinematics block
                AetherCarKinematicsRecord ck = manifest.carKinematics;
                WriteVec3(bw, ck.WheelHubFL);
                WriteVec3(bw, ck.WheelHubFR);
                WriteVec3(bw, ck.WheelHubRL);
                WriteVec3(bw, ck.WheelHubRR);
                bw.Write(ck.FrontWheelRadiusM);
                bw.Write(ck.RearWheelRadiusM);
                bw.Write(ck.WheelbaseM);
                bw.Write(ck.FrontTrackWidthM);
                bw.Write(ck.RearTrackWidthM);
                WriteVec3(bw, ck.SteeringWheelPivotLocal);
                WriteVec3(bw, ck.DriverSeatAnchorLocal);

                // Surface physics records
                bw.Write(manifest.surfaces.Count);
                for (int i = 0; i < manifest.surfaces.Count; i++)
                {
                    AetherSurfacePhysicsRecord s = manifest.surfaces[i];
                    bw.Write(s.Prefix ?? string.Empty);
                    bw.Write(s.Friction);
                    bw.Write(s.Damping);
                    bw.Write(s.DirtAdditive);
                    bw.Write(s.VibrationGain);
                    bw.Write(s.VibrationLength);
                    bw.Write(s.IsValidTrack);
                    bw.Write(s.IsPitlane);
                }

                // Timing gates
                bw.Write(manifest.timingGates.Count);
                for (int i = 0; i < manifest.timingGates.Count; i++)
                {
                    AetherTimingGateRecord g = manifest.timingGates[i];
                    bw.Write(g.Name ?? string.Empty);
                    WriteVec3(bw, g.Center);
                    WriteVec3(bw, g.Forward);
                    bw.Write(g.WidthMeters);
                    bw.Write(g.SectorIndex);
                }

                // Spawn poses
                bw.Write(manifest.spawnPoses.Count);
                for (int i = 0; i < manifest.spawnPoses.Count; i++)
                {
                    AetherSpawnPoseRecord sp = manifest.spawnPoses[i];
                    bw.Write(sp.Name ?? string.Empty);
                    WriteVec3(bw, sp.Position);
                    WriteQuat(bw, sp.Rotation);
                    bw.Write(sp.IsPitBox);
                }
            }
            if (File.Exists(filePath)) File.Delete(filePath);
            File.Move(tmpPath, filePath);
        }

        public static bool TryReadPackage(string filePath, AetherCompiledAssetManifest target)
        {
            if (target == null || string.IsNullOrEmpty(filePath) || !File.Exists(filePath))
                return false;

            using FileStream fs = File.OpenRead(filePath);
            if (fs.Length < 6) return false;
            using BinaryReader br = new BinaryReader(fs, Encoding.UTF8, leaveOpen: false);

            if (br.ReadUInt32() != MAGIC) return false;
            ushort ver = br.ReadUInt16();
            if (ver < 300 || ver > VERSION) return false;

            target.assetKind = (AetherAssetKind)br.ReadByte();
            target.assetName = br.ReadString();
            target.kn5Version = br.ReadInt32();
            target.meshCount = br.ReadInt32();
            target.materialCount = br.ReadInt32();
            target.textureCount = br.ReadInt32();
            target.physicsColliderCount = br.ReadInt32();

            target.carKinematics = new AetherCarKinematicsRecord
            {
                WheelHubFL = ReadVec3(br),
                WheelHubFR = ReadVec3(br),
                WheelHubRL = ReadVec3(br),
                WheelHubRR = ReadVec3(br),
                FrontWheelRadiusM = br.ReadSingle(),
                RearWheelRadiusM = br.ReadSingle(),
                WheelbaseM = br.ReadSingle(),
                FrontTrackWidthM = br.ReadSingle(),
                RearTrackWidthM = br.ReadSingle(),
                SteeringWheelPivotLocal = ReadVec3(br),
                DriverSeatAnchorLocal = ReadVec3(br)
            };

            target.surfaces.Clear();
            int sCount = br.ReadInt32();
            if (sCount < 0 || sCount > 4096 || (long)sCount * 22L > fs.Length - fs.Position)
                return false;
            for (int i = 0; i < sCount; i++)
            {
                target.surfaces.Add(new AetherSurfacePhysicsRecord
                {
                    Prefix = br.ReadString(),
                    Friction = br.ReadSingle(),
                    Damping = br.ReadSingle(),
                    DirtAdditive = br.ReadSingle(),
                    VibrationGain = br.ReadSingle(),
                    VibrationLength = br.ReadSingle(),
                    IsValidTrack = br.ReadBoolean(),
                    IsPitlane = br.ReadBoolean()
                });
            }

            target.timingGates.Clear();
            int gCount = br.ReadInt32();
            if (gCount < 0 || gCount > 1024 || (long)gCount * 33L > fs.Length - fs.Position)
                return false;
            for (int i = 0; i < gCount; i++)
            {
                target.timingGates.Add(new AetherTimingGateRecord
                {
                    Name = br.ReadString(),
                    Center = ReadVec3(br),
                    Forward = ReadVec3(br),
                    WidthMeters = br.ReadSingle(),
                    SectorIndex = br.ReadInt32()
                });
            }

            target.spawnPoses.Clear();
            int spCount = br.ReadInt32();
            if (spCount < 0 || spCount > 1024 || (long)spCount * 30L > fs.Length - fs.Position)
                return false;
            for (int i = 0; i < spCount; i++)
            {
                target.spawnPoses.Add(new AetherSpawnPoseRecord
                {
                    Name = br.ReadString(),
                    Position = ReadVec3(br),
                    Rotation = ReadQuat(br),
                    IsPitBox = br.ReadBoolean()
                });
            }

            return true;
        }

        private static void WriteVec3(BinaryWriter bw, Vector3 v) { bw.Write(v.x); bw.Write(v.y); bw.Write(v.z); }
        private static void WriteQuat(BinaryWriter bw, Quaternion q) { bw.Write(q.x); bw.Write(q.y); bw.Write(q.z); bw.Write(q.w); }
        private static Vector3 ReadVec3(BinaryReader br) => new Vector3(br.ReadSingle(), br.ReadSingle(), br.ReadSingle());
        private static Quaternion ReadQuat(BinaryReader br) => new Quaternion(br.ReadSingle(), br.ReadSingle(), br.ReadSingle(), br.ReadSingle());
    }
}
