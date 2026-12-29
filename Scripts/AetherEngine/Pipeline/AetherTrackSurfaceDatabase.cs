using System;
using System.Collections.Generic;
using UnityEngine;

namespace Aether.Pipeline
{
    /// <summary>
    /// Zero-GC runtime bridge between compiled Assetto Corsa data/surfaces.ini rules (.aethertrack)
    /// and the v3 Headless Simulation Kernel (AetherVehiclePhysics -> AetherSimKernel).
    /// Caches collider InstanceID -> surface record index on first hit so steady-state physics
    /// queries perform ZERO string operations and ZERO heap allocations.
    /// Automatically falls back to Kunos Assetto Corsa system/data/surfaces.ini defaults if no custom table is loaded.
    /// </summary>
    [DefaultExecutionOrder(-50)]
    public sealed class AetherTrackSurfaceDatabase : MonoBehaviour
    {
        public static AetherTrackSurfaceDatabase Active { get; private set; }

        [SerializeField] private AetherSurfacePhysicsRecord[] surfaces = Array.Empty<AetherSurfacePhysicsRecord>();

        private readonly Dictionary<Collider, int> colliderToSurfaceIndex = new Dictionary<Collider, int>(256);

        private void OnEnable()
        {
            Active = this;
            EnsureDefaultKunosSurfaces();
            colliderToSurfaceIndex.Clear();
        }

        private void OnDisable()
        {
            if (Active == this) Active = null;
        }

        public void SetSurfaces(List<AetherSurfacePhysicsRecord> records)
        {
            surfaces = (records != null && records.Count > 0) ? records.ToArray() : BuildDefaultKunosSurfaces();
            colliderToSurfaceIndex.Clear();
        }

        public void EnsureDefaultKunosSurfaces()
        {
            if (surfaces == null || surfaces.Length == 0)
            {
                surfaces = BuildDefaultKunosSurfaces();
                colliderToSurfaceIndex.Clear();
            }
        }

        /// <summary>
        /// Exact Kunos Assetto Corsa system/data/surfaces.ini baseline surface table.
        /// </summary>
        public static AetherSurfacePhysicsRecord[] BuildDefaultKunosSurfaces()
        {
            return new[]
            {
                new AetherSurfacePhysicsRecord { Prefix = "ROAD",     Friction = 0.98f, Damping = 0.00f, DirtAdditive = 0.00f, VibrationGain = 0.00f, VibrationLength = 1.00f, IsValidTrack = true,  IsPitlane = false },
                new AetherSurfacePhysicsRecord { Prefix = "ASPHALT",  Friction = 0.98f, Damping = 0.00f, DirtAdditive = 0.00f, VibrationGain = 0.00f, VibrationLength = 1.00f, IsValidTrack = true,  IsPitlane = false },
                new AetherSurfacePhysicsRecord { Prefix = "PITLANE",  Friction = 0.95f, Damping = 0.00f, DirtAdditive = 0.00f, VibrationGain = 0.00f, VibrationLength = 1.00f, IsValidTrack = true,  IsPitlane = true  },
                new AetherSurfacePhysicsRecord { Prefix = "PIT",      Friction = 0.95f, Damping = 0.00f, DirtAdditive = 0.00f, VibrationGain = 0.00f, VibrationLength = 1.00f, IsValidTrack = true,  IsPitlane = true  },
                new AetherSurfacePhysicsRecord { Prefix = "KERB",     Friction = 0.92f, Damping = 0.00f, DirtAdditive = 0.00f, VibrationGain = 0.12f, VibrationLength = 0.22f, IsValidTrack = true,  IsPitlane = false },
                new AetherSurfacePhysicsRecord { Prefix = "CURB",     Friction = 0.92f, Damping = 0.00f, DirtAdditive = 0.00f, VibrationGain = 0.12f, VibrationLength = 0.22f, IsValidTrack = true,  IsPitlane = false },
                new AetherSurfacePhysicsRecord { Prefix = "CONCRETE", Friction = 0.90f, Damping = 0.01f, DirtAdditive = 0.00f, VibrationGain = 0.02f, VibrationLength = 0.80f, IsValidTrack = false, IsPitlane = false },
                new AetherSurfacePhysicsRecord { Prefix = "RUNOFF",   Friction = 0.86f, Damping = 0.02f, DirtAdditive = 0.05f, VibrationGain = 0.03f, VibrationLength = 0.80f, IsValidTrack = false, IsPitlane = false },
                new AetherSurfacePhysicsRecord { Prefix = "ASTRO",    Friction = 0.72f, Damping = 0.05f, DirtAdditive = 0.12f, VibrationGain = 0.08f, VibrationLength = 0.40f, IsValidTrack = false, IsPitlane = false },
                new AetherSurfacePhysicsRecord { Prefix = "GRASS",    Friction = 0.62f, Damping = 0.08f, DirtAdditive = 0.80f, VibrationGain = 0.20f, VibrationLength = 0.60f, IsValidTrack = false, IsPitlane = false },
                new AetherSurfacePhysicsRecord { Prefix = "VERGE",    Friction = 0.65f, Damping = 0.06f, DirtAdditive = 0.70f, VibrationGain = 0.16f, VibrationLength = 0.60f, IsValidTrack = false, IsPitlane = false },
                new AetherSurfacePhysicsRecord { Prefix = "GRAVEL",   Friction = 0.46f, Damping = 0.16f, DirtAdditive = 0.90f, VibrationGain = 0.26f, VibrationLength = 0.30f, IsValidTrack = false, IsPitlane = false },
                new AetherSurfacePhysicsRecord { Prefix = "SAND",     Friction = 0.44f, Damping = 0.18f, DirtAdditive = 0.90f, VibrationGain = 0.24f, VibrationLength = 0.30f, IsValidTrack = false, IsPitlane = false }
            };
        }

        /// <summary>
        /// Zero-GC lookup of Kunos surfaces.ini parameters for a hit MeshCollider.
        /// Returns true if a surfaces.ini prefix matched.
        /// </summary>
        public bool TryQuerySurface(
            Collider col,
            out float friction,
            out float damping,
            out float dirtAdditive,
            out float vibrationGain,
            out float vibrationLength)
        {
            friction = 1f;
            damping = 0f;
            dirtAdditive = 0f;
            vibrationGain = 0f;
            vibrationLength = 1f;

            if (col == null || surfaces == null || surfaces.Length == 0)
                return false;

            if (!colliderToSurfaceIndex.TryGetValue(col, out int idx))
            {
                idx = ResolveSurfaceIndexByName(col.gameObject.name);
                colliderToSurfaceIndex[col] = idx;
            }

            if (idx < 0 || idx >= surfaces.Length)
                return false;

            AetherSurfacePhysicsRecord rec = surfaces[idx];
            friction = rec.Friction > 0.05f ? rec.Friction : 1f;
            damping = Mathf.Max(0f, rec.Damping);
            dirtAdditive = Mathf.Max(0f, rec.DirtAdditive);
            vibrationGain = Mathf.Max(0f, rec.VibrationGain);
            vibrationLength = Mathf.Max(0.05f, rec.VibrationLength);
            return true;
        }

        private int ResolveSurfaceIndexByName(string objName)
        {
            if (string.IsNullOrEmpty(objName)) return -1;
            string upper = objName.ToUpperInvariant();

            // Strip leading physics digit(s) (e.g. "1ROAD_01" -> "ROAD_01")
            int start = 0;
            while (start < upper.Length && char.IsDigit(upper[start])) start++;
            string stripped = start > 0 ? upper.Substring(start) : upper;

            int bestIdx = -1;
            int bestLen = -1;
            for (int i = 0; i < surfaces.Length; i++)
            {
                string key = surfaces[i].Prefix;
                if (string.IsNullOrEmpty(key)) continue;
                // Strict prefix match after stripping AC leading physics digit(s) to avoid false hits like BILLBOARD_ROADSIGN
                if (stripped.StartsWith(key, StringComparison.OrdinalIgnoreCase) && key.Length > bestLen)
                {
                    bestIdx = i;
                    bestLen = key.Length;
                }
            }
            return bestIdx;
        }
    }
}
