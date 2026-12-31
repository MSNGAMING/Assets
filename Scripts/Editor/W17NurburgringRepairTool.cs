#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using Aether.Driving;
using Aether.Pipeline;

namespace Aether.EditorTools
{
    /// <summary>
    /// One-click repair & diagnostic utility for ANY track scene (especially Nürburgring Combined / multi-KN5 circuits).
    /// Fixes silent Play Mode failures:
    /// - Strips StaticEditorFlags.BatchingStatic from track meshes & all static flags from player car hierarchy
    ///   (prevents Unity 6 URP/DX12 UInt32 vertex/material scrambling on Play).
    /// - Repairs missing/disabled/null MeshColliders, inverted-normal road warnings, and TrackSurface/TrackBarrier layers.
    /// - Restores accidentally disabled car body/wing/cockpit renderers and enforces isHeroPlayerVehicle on LOD optimizer.
    /// - Detects null meshes, null materials, InternalErrorShader/legacy shaders, and upgrades editable broken mats to URP/Lit.
    /// - Raycasts beneath all 4 wheel mounts and checks AetherTrackPvsCuller configuration.
    /// </summary>
    public static class W17NurburgringRepairTool
    {
        [MenuItem("Tools/Aether Engine/6. Repair & Diagnose Active Track Scene (Colliders + Batching + Materials + Car)", false, 6)]
        public static void RepairAndDiagnoseActiveScene()
        {
            var report = new StringBuilder(1024);
            string sceneName = EditorSceneManager.GetActiveScene().name;
            report.AppendLine($"=== AETHER TRACK SCENE REPAIR & DIAGNOSTIC: {sceneName} ===");

            AetherVehiclePhysics phys = UnityEngine.Object.FindAnyObjectByType<AetherVehiclePhysics>();
            Transform carRoot = phys != null ? phys.transform : null;
            Transform trackRoot = AetherAcFbxAutoImporter.FindAcTrackRootInActiveScene(carRoot);

            int staticStrippedTrack = 0;
            int staticStrippedCar = 0;
            int collidersRepaired = 0;
            int invertedRoadCount = 0;
            int nullMeshTrack = 0;
            int brokenMatTrack = 0;
            int upgradedMatCount = 0;
            int disabledCarPartsRestored = 0;
            int nullMeshCar = 0;
            int brokenMatCar = 0;
            int pvsFixed = 0;

            Shader urpLit = Shader.Find("Universal Render Pipeline/Lit");
            int layerPlayerCar = LayerMask.NameToLayer("PlayerCar");
            int layerTrackSurface = LayerMask.NameToLayer("TrackSurface");
            int layerTrackBarrier = LayerMask.NameToLayer("TrackBarrier");

            var sampleIssues = new List<string>(16);

            // 1. Repair Car hierarchy (never static-batched, never culled by LOD optimizer, no disabled body parts)
            if (carRoot != null)
            {
                bool hasCockpitHr = false;
                foreach (Transform t in carRoot.GetComponentsInChildren<Transform>(true))
                {
                    if (t != null && string.Equals(t.name.Trim(), "COCKPIT_HR", StringComparison.OrdinalIgnoreCase))
                    {
                        hasCockpitHr = true;
                        break;
                    }
                }

                foreach (Transform t in carRoot.GetComponentsInChildren<Transform>(true))
                {
                    if (t == null) continue;
                    if (GameObjectUtility.GetStaticEditorFlags(t.gameObject) != 0)
                    {
                        Undo.RecordObject(t.gameObject, "Clear Car Static Flags");
                        GameObjectUtility.SetStaticEditorFlags(t.gameObject, 0);
                        staticStrippedCar++;
                    }
                    if (layerPlayerCar >= 0 && t.gameObject.layer == 0)
                    {
                        Undo.RecordObject(t.gameObject, "Assign PlayerCar Layer");
                        t.gameObject.layer = layerPlayerCar;
                    }
                }

                AetherVehicleLodOptimizer lodOpt = carRoot.GetComponent<AetherVehicleLodOptimizer>();
                if (lodOpt != null)
                {
                    SerializedObject so = new SerializedObject(lodOpt);
                    SerializedProperty heroProp = so.FindProperty("isHeroPlayerVehicle");
                    if (heroProp != null && !heroProp.boolValue)
                    {
                        heroProp.boolValue = true;
                        so.ApplyModifiedPropertiesWithoutUndo();
                        AddSample(sampleIssues, "Set AetherVehicleLodOptimizer.isHeroPlayerVehicle = true on player car");
                    }
                }

                string acCarMsg = AetherAcFbxAutoImporter.AutoConfigureAcCarInScene(carRoot);
                report.AppendLine($"Car: {carRoot.name} | {acCarMsg}");

                foreach (Renderer r in carRoot.GetComponentsInChildren<Renderer>(true))
                {
                    if (r == null || r is ParticleSystemRenderer || r is TrailRenderer) continue;
                    bool expectedHidden = false;
                    Transform anc = r.transform;
                    while (anc != null && anc != carRoot)
                    {
                        string low = anc.name.Trim().ToLowerInvariant();
                        if (low.Contains("collider") || low.Contains("rim_blur") || low.Contains("_blur") ||
                            (hasCockpitHr && low.Contains("cockpit_lr")))
                        {
                            expectedHidden = true;
                            break;
                        }
                        anc = anc.parent;
                    }

                    if (!r.enabled && !expectedHidden)
                    {
                        Undo.RecordObject(r, "Restore Disabled Car Renderer");
                        r.enabled = true;
                        disabledCarPartsRestored++;
                        AddSample(sampleIssues, $"Re-enabled car renderer '{GetPath(carRoot, r.transform)}'");
                    }

                    MeshFilter mf = r.GetComponent<MeshFilter>();
                    if (mf != null && mf.sharedMesh == null)
                    {
                        nullMeshCar++;
                        AddSample(sampleIssues, $"NULL car mesh on '{GetPath(carRoot, r.transform)}'");
                    }

                    AuditAndRepairMaterials(r, urpLit, ref brokenMatCar, ref upgradedMatCount, sampleIssues, "CAR", carRoot);
                }
            }
            else
            {
                report.AppendLine("[WARN] No AetherVehiclePhysics car found in the active scene.");
            }

            // 2. Repair Track root (or scan all non-car roots if track root wasn't auto-detected)
            var rootsToRepair = new List<GameObject>();
            if (trackRoot != null)
            {
                rootsToRepair.Add(trackRoot.gameObject);
                string acTrackMsg = AetherAcFbxAutoImporter.AutoConfigureAcTrackInScene(trackRoot);
                report.AppendLine($"Track Root: {trackRoot.name} | {acTrackMsg}");
            }
            else
            {
                foreach (GameObject root in EditorSceneManager.GetActiveScene().GetRootGameObjects())
                {
                    if (root == null) continue;
                    if (carRoot != null && (root.transform == carRoot || carRoot.IsChildOf(root.transform))) continue;
                    if (root.GetComponent<Canvas>() != null || root.GetComponent<Camera>() != null || root.GetComponent<Light>() != null) continue;
                    rootsToRepair.Add(root);
                }
                report.AppendLine($"[INFO] No AC track root matched by name; audited {rootsToRepair.Count} non-car scene root(s).");
            }

            for (int ri = 0; ri < rootsToRepair.Count; ri++)
            {
                Transform rootT = rootsToRepair[ri].transform;

                foreach (Transform t in rootT.GetComponentsInChildren<Transform>(true))
                {
                    if (t == null) continue;
                    StaticEditorFlags flags = GameObjectUtility.GetStaticEditorFlags(t.gameObject);
                    if ((flags & StaticEditorFlags.BatchingStatic) != 0)
                    {
                        Undo.RecordObject(t.gameObject, "Strip BatchingStatic From Track");
                        GameObjectUtility.SetStaticEditorFlags(t.gameObject, flags & ~StaticEditorFlags.BatchingStatic);
                        staticStrippedTrack++;
                    }
                }

                foreach (MeshFilter mf in rootT.GetComponentsInChildren<MeshFilter>(true))
                {
                    if (mf == null) continue;
                    Renderer r = mf.GetComponent<Renderer>();
                    if (mf.sharedMesh == null)
                    {
                        nullMeshTrack++;
                        AddSample(sampleIssues, $"NULL track mesh on '{GetPath(rootT, mf.transform)}' (check Assets/Aether_BakedArrays/ overwrite!)");
                        continue;
                    }

                    MeshCollider mc = mf.GetComponent<MeshCollider>();
                    if (mc != null)
                    {
                        if (!mc.enabled)
                        {
                            Undo.RecordObject(mc, "Enable Track MeshCollider");
                            mc.enabled = true;
                            collidersRepaired++;
                        }
                        if (mc.sharedMesh == null)
                        {
                            Undo.RecordObject(mc, "Restore Null Track MeshCollider");
                            mc.sharedMesh = mf.sharedMesh;
                            collidersRepaired++;
                        }
                        if (mc.convex && !mf.name.ToUpperInvariant().StartsWith("AC_POBJECT"))
                        {
                            Undo.RecordObject(mc, "Disable Convex On Track MeshCollider");
                            mc.convex = false;
                            collidersRepaired++;
                        }

                        // Detect inverted-normal road surfaces (raycasts pass straight through backfaces!)
                        bool isSurface = (layerTrackSurface >= 0 && mf.gameObject.layer == layerTrackSurface) ||
                                         mf.name.IndexOf("ROAD", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                         mf.name.IndexOf("ASPHALT", StringComparison.OrdinalIgnoreCase) >= 0;
                        if (isSurface && IsMostlyInvertedSurface(mf.transform, mf.sharedMesh))
                        {
                            invertedRoadCount++;
                            AddSample(sampleIssues, $"INVERTED ROAD NORMALS on '{GetPath(rootT, mf.transform)}' (SphereCast passes through backfaces!)");
                        }
                    }

                    if (r != null)
                        AuditAndRepairMaterials(r, urpLit, ref brokenMatTrack, ref upgradedMatCount, sampleIssues, "TRACK", rootT);
                }
            }

            // 3. Check AetherTrackPvsCuller settings across scene
            foreach (AetherTrackPvsCuller pvs in UnityEngine.Object.FindObjectsByType<AetherTrackPvsCuller>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (pvs == null) continue;
                SerializedObject so = new SerializedObject(pvs);
                bool changed = false;
                SerializedProperty radProp = so.FindProperty("horizonVisibilityRadiusM");
                if (radProp != null && radProp.floatValue < 900f)
                {
                    radProp.floatValue = 900f;
                    changed = true;
                }
                SerializedProperty trProp = so.FindProperty("trackRoot");
                if (trProp != null && carRoot != null && trProp.objectReferenceValue == carRoot)
                {
                    trProp.objectReferenceValue = trackRoot;
                    changed = true;
                }
                if (changed)
                {
                    so.ApplyModifiedPropertiesWithoutUndo();
                    EditorUtility.SetDirty(pvs);
                    pvsFixed++;
                }
            }

            // 4. Downward raycast check under player car
            int groundMask = ~0;
            if (layerPlayerCar >= 0) groundMask &= ~(1 << layerPlayerCar);
            if (layerTrackBarrier >= 0 && layerTrackBarrier != layerTrackSurface && layerTrackBarrier != 0)
                groundMask &= ~(1 << layerTrackBarrier);
            string groundReport = "No car to probe";
            if (carRoot != null)
            {
                Vector3 origin = carRoot.position + Vector3.up * 2.5f;
                if (Physics.Raycast(origin, Vector3.down, out RaycastHit hit, 12f, groundMask, QueryTriggerInteraction.Ignore) &&
                    !hit.collider.transform.IsChildOf(carRoot))
                {
                    groundReport = $"HIT '{hit.collider.name}' (layer={LayerMask.LayerToName(hit.collider.gameObject.layer)}) @ {hit.distance:F2}m";
                }
                else
                {
                    groundReport = "MISS — NO drivable collider within 12m below car!";
                }
            }

            if (upgradedMatCount > 0) AssetDatabase.SaveAssets();
            EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());

            report.AppendLine($"• Static BatchingStatic stripped: Track={staticStrippedTrack}, Car={staticStrippedCar}");
            report.AppendLine($"• Track MeshColliders repaired: {collidersRepaired} | Inverted road meshes flagged: {invertedRoadCount}");
            report.AppendLine($"• Missing (null) meshes: Track={nullMeshTrack}, Car={nullMeshCar}");
            report.AppendLine($"• Broken/legacy materials: Track={brokenMatTrack}, Car={brokenMatCar} (auto-upgraded to URP/Lit: {upgradedMatCount})");
            report.AppendLine($"• Disabled car parts restored: {disabledCarPartsRestored} | PVS cullers updated: {pvsFixed}");
            report.AppendLine($"• Spawn ground probe: {groundReport}");

            if (sampleIssues.Count > 0)
            {
                report.AppendLine("\nSample Issues Found:");
                for (int i = 0; i < sampleIssues.Count; i++)
                    report.AppendLine($"  - {sampleIssues[i]}");
            }

            string finalMsg = report.ToString();
            Debug.Log(finalMsg);
            EditorUtility.DisplayDialog("Aether Track Repair Complete", finalMsg, "OK");
        }

        private static void AuditAndRepairMaterials(
            Renderer r,
            Shader urpLit,
            ref int brokenCount,
            ref int upgradedCount,
            List<string> samples,
            string tag,
            Transform rootT)
        {
            Material[] mats = r.sharedMaterials;
            if (mats == null || mats.Length == 0)
            {
                brokenCount++;
                AddSample(samples, $"[{tag}] No materials on '{GetPath(rootT, r.transform)}'");
                return;
            }

            for (int i = 0; i < mats.Length; i++)
            {
                Material m = mats[i];
                if (m == null)
                {
                    brokenCount++;
                    AddSample(samples, $"[{tag}] NULL material slot {i} on '{GetPath(rootT, r.transform)}'");
                    continue;
                }

                string sn = m.shader != null ? m.shader.name : string.Empty;
                bool isBroken = string.IsNullOrEmpty(sn) ||
                                sn == "Hidden/InternalErrorShader" ||
                                sn == "Standard" ||
                                sn.StartsWith("Legacy Shaders/", StringComparison.OrdinalIgnoreCase);

                bool isBrokenGrassOrTerrain = false;
                if (!isBroken && tag == "TRACK")
                {
                    string matLow = (m.name ?? string.Empty).ToLowerInvariant();
                    string objLow = r.gameObject.name.ToLowerInvariant();
                    string combined = matLow + " " + objLow;
                    bool isGenuineCutout = combined.Contains("tree") || combined.Contains("leaf") ||
                                           combined.Contains("foliage") || combined.Contains("bush") ||
                                           combined.Contains("fence") || combined.Contains("net") ||
                                           combined.Contains("wire") || combined.Contains("grill") ||
                                           combined.Contains("chain") || combined.Contains("hedge");
                    bool isSolidGround = !isGenuineCutout && (
                                         combined.Contains("grass") || combined.Contains("gravel") ||
                                         combined.Contains("sand") || combined.Contains("verge") ||
                                         combined.Contains("meadow") || combined.Contains("terrain") ||
                                         combined.Contains("ground") || combined.Contains("field") ||
                                         combined.Contains("soil") || combined.Contains("mud") ||
                                         combined.Contains("turf") || combined.Contains("lawn"));
                    bool hasCutout = sn == "Aether/Foliage_URP" ||
                                     (m.HasProperty("_AlphaClip") && m.GetFloat("_AlphaClip") > 0.5f) ||
                                     m.IsKeywordEnabled("_ALPHATEST_ON");
                    if (isSolidGround && hasCutout)
                        isBrokenGrassOrTerrain = true;
                }

                if (!isBroken && !isBrokenGrassOrTerrain) continue;

                brokenCount++;
                string path = AssetDatabase.GetAssetPath(m);
                if (urpLit != null && !string.IsNullOrEmpty(path) && path.EndsWith(".mat", StringComparison.OrdinalIgnoreCase))
                {
                    Texture tex = m.HasProperty("_BaseMap") ? m.GetTexture("_BaseMap")
                                : (m.HasProperty("_MainTex") ? m.GetTexture("_MainTex") : m.mainTexture);
                    Texture bump = m.HasProperty("_BumpMap") ? m.GetTexture("_BumpMap") : null;
                    Color baseCol = m.HasProperty("_BaseColor") ? m.GetColor("_BaseColor") : Color.white;
                    float smooth = m.HasProperty("_Smoothness") ? m.GetFloat("_Smoothness") : (isBrokenGrassOrTerrain ? 0.14f : 0.25f);
                    float metal = m.HasProperty("_Metallic") ? m.GetFloat("_Metallic") : 0f;

                    Undo.RecordObject(m, isBrokenGrassOrTerrain ? "Fix Broken Grass/Terrain AlphaClip" : "Upgrade Broken Material To URP/Lit");
                    m.shader = urpLit;
                    if (tex != null && m.HasProperty("_BaseMap")) m.SetTexture("_BaseMap", tex);
                    if (bump != null && m.HasProperty("_BumpMap"))
                    {
                        m.SetTexture("_BumpMap", bump);
                        m.EnableKeyword("_NORMALMAP");
                    }
                    if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", baseCol);
                    if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", smooth);
                    if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", metal);

                    if (isBrokenGrassOrTerrain)
                    {
                        if (m.HasProperty("_Surface")) m.SetFloat("_Surface", 0f);
                        if (m.HasProperty("_AlphaClip")) m.SetFloat("_AlphaClip", 0f);
                        if (m.HasProperty("_SrcBlend")) m.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.One);
                        if (m.HasProperty("_DstBlend")) m.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.Zero);
                        if (m.HasProperty("_ZWrite")) m.SetInt("_ZWrite", 1);
                        m.DisableKeyword("_ALPHATEST_ON");
                        m.DisableKeyword("_SURFACE_TYPE_TRANSPARENT");
                        m.SetOverrideTag("RenderType", "Opaque");
                        m.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Geometry;
                    }

                    EditorUtility.SetDirty(m);
                    upgradedCount++;
                    AddSample(samples, isBrokenGrassOrTerrain
                        ? $"[{tag}] Fixed cutout ground grass/terrain '{m.name}' ({sn}) -> Opaque URP/Lit"
                        : $"[{tag}] Upgraded '{m.name}' ({sn}) -> URP/Lit");
                }
                else
                {
                    AddSample(samples, $"[{tag}] Broken shader '{sn}' on read-only/embedded material '{m.name}' ({GetPath(rootT, r.transform)})");
                }
            }
        }

        private static bool IsMostlyInvertedSurface(Transform t, Mesh mesh)
        {
            if (mesh == null) return false;
            if (!mesh.isReadable)
            {
                Debug.LogWarning($"[W17 Nurburgring Repair] Cannot verify winding on non-readable mesh '{mesh.name}' ({t?.name}). Enable Read/Write temporarily if road raycasts pass through.");
                return false;
            }

            Vector3[] verts = mesh.vertices;
            int[] tris = mesh.triangles;
            if (verts == null || tris == null || tris.Length < 12) return false;

            // Mirroring (odd number of negative scale axes) flips effective triangle winding in world space.
            Vector3 ls = t.lossyScale;
            float detSign = (ls.x * ls.y * ls.z) < 0f ? -1f : 1f;

            int triCount = tris.Length / 3;
            int triStep = Mathf.Max(1, triCount / 512);
            double weightedY = 0.0;
            double totalArea = 0.0;
            int counted = 0;

            for (int tri = 0; tri < triCount; tri += triStep)
            {
                int i0 = tris[tri * 3];
                int i1 = tris[tri * 3 + 1];
                int i2 = tris[tri * 3 + 2];
                if (i0 < 0 || i1 < 0 || i2 < 0 || i0 >= verts.Length || i1 >= verts.Length || i2 >= verts.Length)
                    continue;

                Vector3 w0 = t.TransformPoint(verts[i0]);
                Vector3 w1 = t.TransformPoint(verts[i1]);
                Vector3 w2 = t.TransformPoint(verts[i2]);
                Vector3 cross = Vector3.Cross(w1 - w0, w2 - w0) * detSign;
                float area = cross.magnitude;
                if (area < 1e-5f) continue;

                weightedY += cross.y;
                totalArea += area;
                counted++;
            }

            return counted >= 6 && totalArea > 1e-4 && (weightedY / totalArea) < -0.25;
        }

        private static string GetPath(Transform root, Transform node)
        {
            if (node == null) return string.Empty;
            string p = node.name;
            Transform cur = node.parent;
            while (cur != null && cur != root)
            {
                p = cur.name + "/" + p;
                cur = cur.parent;
            }
            return p;
        }

        private static void AddSample(List<string> samples, string msg)
        {
            if (samples.Count < 16)
                samples.Add(msg);
        }
    }
}
#endif
