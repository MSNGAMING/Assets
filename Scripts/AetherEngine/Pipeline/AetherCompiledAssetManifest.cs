using System.Collections.Generic;
using UnityEngine;

namespace Aether.Pipeline
{
    /// <summary>
    /// Unity ScriptableObject companion manifest generated alongside every .aethertrack / .aethercar
    /// binary package so designers can inspect compiled physics, CAD kinematics, and timing gates.
    /// </summary>
    public sealed class AetherCompiledAssetManifest : ScriptableObject
    {
        public string assetName;
        public AetherAssetKind assetKind;
        public string sourceFilePath;
        public string binaryPackagePath;
        public int kn5Version;
        public int meshCount;
        public int materialCount;
        public int textureCount;
        public int physicsColliderCount;

        public AetherCarKinematicsRecord carKinematics;
        public List<AetherSurfacePhysicsRecord> surfaces = new List<AetherSurfacePhysicsRecord>();
        public List<AetherTimingGateRecord> timingGates = new List<AetherTimingGateRecord>();
        public List<AetherSpawnPoseRecord> spawnPoses = new List<AetherSpawnPoseRecord>();
    }
}
