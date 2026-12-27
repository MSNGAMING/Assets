#if UNITY_EDITOR
using System;
using System.IO;
using UnityEditor;
using UnityEngine;
using Aether.Driving;
using Aether.Pipeline;

namespace Aether.EditorTools
{
    /// <summary>
    /// Automatically detects any newly imported or saved AC .kn5 Car Prefab or Track Prefab/Scene
    /// in Assets/ and registers it immediately into Assets/Resources/AetherContentRegistry.asset
    /// with class separation (FORMULA 2026 vs FIA GT3), so the Main Menu updates automatically
    /// the instant a prefab is added to the project.
    /// </summary>
    public sealed class AetherPrefabAutoRegistrar : AssetPostprocessor
    {
        private const string RegistryAssetPath = "Assets/Resources/AetherContentRegistry.asset";
        private static readonly System.Collections.Generic.HashSet<string> pendingImported =
            new System.Collections.Generic.HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private static readonly System.Collections.Generic.HashSet<string> pendingDeleted =
            new System.Collections.Generic.HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private static bool pendingSyncScheduled;

        private static void OnPostprocessAllAssets(
            string[] importedAssets,
            string[] deletedAssets,
            string[] movedAssets,
            string[] movedFromAssetPaths)
        {
            bool anyQueued = false;
            if (importedAssets != null)
            {
                for (int i = 0; i < importedAssets.Length; i++)
                {
                    if (IsRelevantAssetPath(importedAssets[i]))
                    {
                        pendingImported.Add(importedAssets[i]);
                        anyQueued = true;
                    }
                }
            }
            if (movedAssets != null)
            {
                for (int i = 0; i < movedAssets.Length; i++)
                {
                    if (IsRelevantAssetPath(movedAssets[i]))
                    {
                        pendingImported.Add(movedAssets[i]);
                        anyQueued = true;
                    }
                }
            }
            if (deletedAssets != null)
            {
                for (int i = 0; i < deletedAssets.Length; i++)
                {
                    if (IsRelevantAssetPath(deletedAssets[i]))
                    {
                        pendingDeleted.Add(deletedAssets[i]);
                        anyQueued = true;
                    }
                }
            }
            if (movedFromAssetPaths != null)
            {
                for (int i = 0; i < movedFromAssetPaths.Length; i++)
                {
                    if (IsRelevantAssetPath(movedFromAssetPaths[i]))
                    {
                        pendingDeleted.Add(movedFromAssetPaths[i]);
                        anyQueued = true;
                    }
                }
            }

            if (anyQueued)
                ScheduleDeferredSync();
        }

        private static bool IsRelevantAssetPath(string path)
        {
            return !string.IsNullOrEmpty(path) &&
                   (path.EndsWith(".prefab", StringComparison.OrdinalIgnoreCase) ||
                    path.EndsWith(".unity", StringComparison.OrdinalIgnoreCase));
        }

        private static void ScheduleDeferredSync()
        {
            if (pendingSyncScheduled) return;
            pendingSyncScheduled = true;
            EditorApplication.delayCall += ProcessPendingRegistrySync;
        }

        private static void ProcessPendingRegistrySync()
        {
            pendingSyncScheduled = false;
            if (EditorApplication.isCompiling || EditorApplication.isUpdating)
            {
                ScheduleDeferredSync();
                return;
            }

            if (pendingImported.Count == 0 && pendingDeleted.Count == 0)
                return;

            var importedSnapshot = new System.Collections.Generic.List<string>(pendingImported);
            var deletedSnapshot = new System.Collections.Generic.List<string>(pendingDeleted);
            pendingImported.Clear();
            pendingDeleted.Clear();

            bool dirty = false;
            AetherContentRegistry registry = AssetDatabase.LoadAssetAtPath<AetherContentRegistry>(RegistryAssetPath);

            if (registry != null && deletedSnapshot.Count > 0)
            {
                for (int i = 0; i < deletedSnapshot.Count; i++)
                {
                    string delPath = deletedSnapshot[i];
                    string rawName = Path.GetFileNameWithoutExtension(delPath);
                    if (delPath.EndsWith(".prefab", StringComparison.OrdinalIgnoreCase))
                    {
                        string carId = rawName.ToLowerInvariant().Replace(" ", "_");
                        int removed = registry.cars.RemoveAll(c => c == null || c.carPrefab == null || string.Equals(c.carId, carId, StringComparison.OrdinalIgnoreCase));
                        if (removed > 0) dirty = true;
                    }
                    else if (delPath.EndsWith(".unity", StringComparison.OrdinalIgnoreCase))
                    {
                        int removed = registry.tracks.RemoveAll(t => t == null || string.Equals(t.sceneName, rawName, StringComparison.OrdinalIgnoreCase));
                        if (removed > 0) dirty = true;
                    }
                }
            }

            for (int i = 0; i < importedSnapshot.Count; i++)
            {
                string path = importedSnapshot[i];
                if (!File.Exists(path)) continue;
                if (path.EndsWith(".prefab", StringComparison.OrdinalIgnoreCase))
                {
                    if (TryRegisterCarPrefab(path, ref registry))
                        dirty = true;
                }
                else if (path.EndsWith(".unity", StringComparison.OrdinalIgnoreCase))
                {
                    if (TryRegisterTrackScene(path, ref registry))
                        dirty = true;
                }
            }

            if (dirty && registry != null)
            {
                EditorUtility.SetDirty(registry);
                AssetDatabase.SaveAssetIfDirty(registry);
            }
        }

        public static AetherContentRegistry LoadOrCreateRegistry()
        {
            AetherContentRegistry reg = AssetDatabase.LoadAssetAtPath<AetherContentRegistry>(RegistryAssetPath);
            if (reg != null) return reg;

            if (!AssetDatabase.IsValidFolder("Assets/Resources"))
                AssetDatabase.CreateFolder("Assets", "Resources");

            reg = ScriptableObject.CreateInstance<AetherContentRegistry>();
            AssetDatabase.CreateAsset(reg, RegistryAssetPath);
            AssetDatabase.SaveAssets();
            return reg;
        }

        private static bool TryRegisterCarPrefab(string prefabPath, ref AetherContentRegistry registry)
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
            if (prefab == null) return false;

            // Detect car prefab by AetherVehiclePhysics OR universal AC .kn5 car nodes (single-pass child scan)
            AetherVehiclePhysics phys = prefab.GetComponent<AetherVehiclePhysics>();
            bool hasAcCarNodes = phys != null || HasAnyChildNamed(prefab.transform, "WHEEL_LF", "wheel_fl", "STEER_HR");
            if (!hasAcCarNodes) return false;

            if (registry == null) registry = LoadOrCreateRegistry();

            string rawName = Path.GetFileNameWithoutExtension(prefabPath);
            string carId = rawName.ToLowerInvariant().Replace(" ", "_");
            string lower = rawName.ToLowerInvariant();

            bool isGt3 = lower.Contains("gt3") || lower.Contains("porsche") || lower.Contains("992") ||
                         lower.Contains("ferrari_296") || lower.Contains("296") || lower.Contains("huracan") ||
                         lower.Contains("720s") || lower.Contains("amg_gt") || lower.Contains("m4_gt") ||
                         lower.Contains("bmw_m4") || lower.Contains("corvette") || lower.Contains("bentley") ||
                         lower.Contains("nsx") || lower.Contains("r8_lms") || lower.Contains("audi_r8") ||
                         lower.Contains("viper") || lower.Contains("aston") || lower.Contains("mustang_gt") ||
                         lower.Contains("lexus");

            string carClass = isGt3 ? "FIA GT3" : "FORMULA 2026";
            string powerSpec = isGt3
                ? "1,295 kg  •  432 kW (580 HP) BoP ICE  •  2.99 kg/kW"
                : "768 kg  •  405 kW ICE + 350 kW MGU-K  •  1.02 kg/kW";
            string driveSpec = isGt3
                ? "RWD  •  6-Speed Seq (52 ms)  •  Pirelli P Zero DHE  •  Bosch ABS"
                : "RWD  •  8-Speed Seamless (14 ms)  •  Active Aero Z/X  •  Pirelli C1-C5";

            string display = FormatDisplayName(rawName);
            AetherRegisteredCar existing = registry.FindCar(carId);
            if (existing != null)
            {
                if (existing.carPrefab == prefab && existing.carClass == carClass)
                    return false;
                existing.carPrefab = prefab;
                existing.carClass = carClass;
                existing.displayName = display;
                existing.powerWeightSpec = powerSpec;
                existing.drivetrainSpec = driveSpec;
                return true;
            }

            registry.cars.Add(new AetherRegisteredCar
            {
                carId = carId,
                displayName = display,
                carClass = carClass,
                powerWeightSpec = powerSpec,
                drivetrainSpec = driveSpec,
                carPrefab = prefab
            });
            Debug.Log($"[AetherContentRegistry] Auto-registered car prefab '{display}' [{carClass}] -> Main Menu.");
            return true;
        }

        private static bool TryRegisterTrackScene(string scenePath, ref AetherContentRegistry registry)
        {
            string sceneName = Path.GetFileNameWithoutExtension(scenePath);
            if (string.IsNullOrEmpty(sceneName)) return false;
            string lower = sceneName.ToLowerInvariant();
            if (lower.Contains("menu") || lower.Contains("boot") || lower.Contains("init"))
                return false;

            if (registry == null) registry = LoadOrCreateRegistry();
            for (int i = 0; i < registry.tracks.Count; i++)
            {
                if (registry.tracks[i] != null &&
                    string.Equals(registry.tracks[i].sceneName, sceneName, StringComparison.OrdinalIgnoreCase))
                    return false;
            }

            bool isNurb = lower.Contains("nurb");
            bool isSpa = lower.Contains("spa");
            bool isMonza = lower.Contains("monza");
            bool isSilver = lower.Contains("silverstone");
            bool isSuzuka = lower.Contains("suzuka");

            string country = isNurb ? "Germany" : (isSpa ? "Belgium" : (isMonza ? "Italy" : (isSilver ? "United Kingdom" : (isSuzuka ? "Japan" : "Circuit"))));
            string length = isNurb ? "25.378 km" : (isSpa ? "7.004 km" : (isMonza ? "5.793 km" : (isSilver ? "5.891 km" : (isSuzuka ? "5.807 km" : "Custom"))));
            string corners = isNurb ? "Nordschleife + GP" : (isSpa ? "19 Corners" : (isMonza ? "11 Corners" : (isSilver ? "18 Corners" : (isSuzuka ? "18 Corners" : "AC Track"))));

            registry.tracks.Add(new AetherRegisteredTrack
            {
                displayName = FormatDisplayName(sceneName),
                sceneName = sceneName,
                country = country,
                circuitLength = length,
                cornersLabel = corners
            });
            Debug.Log($"[AetherContentRegistry] Auto-registered track scene '{sceneName}' -> Main Menu.");
            return true;
        }

        private static bool HasAnyChildNamed(Transform root, string nameA, string nameB, string nameC)
        {
            if (root == null) return false;
            Transform[] children = root.GetComponentsInChildren<Transform>(true);
            for (int i = 0; i < children.Length; i++)
            {
                string n = children[i].name.Trim();
                if (string.Equals(n, nameA, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(n, nameB, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(n, nameC, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        private static string FormatDisplayName(string raw)
        {
            string cleaned = raw.Replace("_", " ").Replace("-", " ").Trim();
            if (cleaned.Length == 0) return raw;
            string[] parts = cleaned.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < parts.Length; i++)
            {
                string p = parts[i];
                if (p.Length <= 3 || p.Equals("gt3", StringComparison.OrdinalIgnoreCase) || p.Equals("amg", StringComparison.OrdinalIgnoreCase))
                    parts[i] = p.ToUpperInvariant();
                else
                    parts[i] = char.ToUpperInvariant(p[0]) + p.Substring(1);
            }
            return string.Join(" ", parts);
        }
    }
}
#endif
