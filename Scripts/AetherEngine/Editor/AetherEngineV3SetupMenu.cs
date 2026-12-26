#if UNITY_EDITOR
using System;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using Aether.Driving;

namespace Aether.EditorTools
{
    /// <summary>
    /// Unified Unity 6 Editor Suite for Project Aether Engine v3.0 (Headless v3 Kernel + Mint 3 URP + Native AC FBX):
    /// 1. Bakes cross-platform Mint-3 Texture2DArray track materials + Foliage Wind + Clearcoat Livery.
    /// 2. Zero-Blender Native Assetto Corsa FBX Track Auto-Setup (1ROAD/1KERB/1GRASS/1SAND/1WALL + AC_TIME gates).
    /// </summary>
    public static class AetherEngineV3SetupMenu
    {
        private const string MenuRoot = "Tools/Aether Engine/";

        [MenuItem(MenuRoot + "2. Bake Mint-3 Mobile Ultra Graphics (Texture2DArray + LODs + ASTC)", false, 2)]
        public static void BakeMint3GraphicsPipeline()
        {
            Undo.IncrementCurrentGroup();
            Undo.SetCurrentGroupName("Aether Engine v3 Mint-3 Graphics Bake");
            int group = Undo.GetCurrentGroup();

            Transform trackRoot = FindTrackRoot();
            Transform carRoot = FindCarRoot();

            int bakedTrackMeshes = 0;
            int foliageMats = 0;
            int liveryMats = 0;

            if (trackRoot != null)
            {
                bakedTrackMeshes = AetherTextureArrayBaker.BakeTrackMultiMaterialMeshes(trackRoot, sliceResolution: 1024);
                foliageMats = UpgradeFoliageToAetherShader(trackRoot);
            }

            if (carRoot != null)
            {
                liveryMats = UpgradeCarLiveryToClearcoat(carRoot);
            }

            EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
            Undo.CollapseUndoOperations(group);

            EditorUtility.DisplayDialog(
                "Aether Engine v3 — Mint 3 Graphics Baked!",
                $"Cross-platform DX12 + Mobile URP graphics pass complete:\n\n" +
                $"• Multi-material track meshes collapsed to 1-draw-call Texture2DArray: {bakedTrackMeshes}\n" +
                $"• Foliage materials upgraded to Aether/Foliage_URP (Alpha-to-Coverage + Wind): {foliageMats}\n" +
                $"• Hero car bodywork upgraded to Aether/CarLivery_URP (Dual-Layer Clearcoat): {liveryMats}\n\n" +
                $"Press Ctrl+S to save your scene.",
                "Awesome");
        }

        // Legacy FBX menu hidden (superseded by native KN5 Studio #1)
        public static void AutoSetupRawAcFbxTrack()
        {
            Transform trackRoot = Selection.activeGameObject != null ? Selection.activeGameObject.transform : FindTrackRoot();
            if (trackRoot == null)
            {
                EditorUtility.DisplayDialog("AC Track Not Found", "Select your imported Assetto Corsa track root in the Hierarchy and run again.", "OK");
                return;
            }

            string summary = AetherAcFbxAutoImporter.AutoConfigureAcTrackInScene(trackRoot);
            EditorUtility.DisplayDialog("AC FBX Track Auto-Setup Complete", summary, "Awesome");
        }

        private static int UpgradeFoliageToAetherShader(Transform trackRoot)
        {
            Shader foliageShader = Shader.Find("Aether/Foliage_URP");
            if (foliageShader == null) return 0;

            int updated = 0;
            foreach (MeshRenderer mr in trackRoot.GetComponentsInChildren<MeshRenderer>(true))
            {
                if (mr == null) continue;
                string n = mr.gameObject.name.ToLowerInvariant();
                if (!n.Contains("tree") && !n.Contains("foliage") && !n.Contains("bush"))
                    continue;

                StaticEditorFlags flags = GameObjectUtility.GetStaticEditorFlags(mr.gameObject);
                if ((flags & StaticEditorFlags.BatchingStatic) != 0)
                    GameObjectUtility.SetStaticEditorFlags(mr.gameObject, (flags & ~StaticEditorFlags.BatchingStatic) | StaticEditorFlags.OccludeeStatic);

                foreach (Material m in mr.sharedMaterials)
                {
                    if (m == null || m.shader == foliageShader) continue;
                    string path = AssetDatabase.GetAssetPath(m);
                    if (string.IsNullOrEmpty(path) || !path.EndsWith(".mat", StringComparison.OrdinalIgnoreCase))
                        continue;

                    Texture baseTex = m.HasProperty("_BaseMap") ? m.GetTexture("_BaseMap") : m.mainTexture;
                    Color baseCol = m.HasProperty("_BaseColor") ? m.GetColor("_BaseColor") : Color.white;
                    Undo.RecordObject(m, "Upgrade Foliage to Aether/Foliage_URP");
                    m.shader = foliageShader;
                    if (baseTex != null) m.SetTexture("_BaseMap", baseTex);
                    m.SetColor("_BaseColor", baseCol);
                    m.SetFloat("_Cutoff", 0.42f);
                    m.SetFloat("_WindSpeed", 1.35f);
                    m.SetFloat("_WindAmplitude", 0.08f);
                    EditorUtility.SetDirty(m);
                    updated++;
                }
            }
            if (updated > 0) AssetDatabase.SaveAssets();
            return updated;
        }

        private static int UpgradeCarLiveryToClearcoat(Transform carRoot)
        {
            Shader liveryShader = Shader.Find("Aether/CarLivery_URP");
            if (liveryShader == null) return 0;

            int updated = 0;
            foreach (Renderer r in carRoot.GetComponentsInChildren<Renderer>(true))
            {
                if (r == null) continue;
                string rn = r.name.ToLowerInvariant();
                if (!rn.Contains("body") && !rn.Contains("aero") && !rn.Contains("wing"))
                    continue;

                foreach (Material m in r.sharedMaterials)
                {
                    if (m == null || m.shader == liveryShader) continue;
                    string path = AssetDatabase.GetAssetPath(m);
                    if (string.IsNullOrEmpty(path) || !path.EndsWith(".mat", StringComparison.OrdinalIgnoreCase))
                        continue;

                    Texture baseTex = m.HasProperty("_BaseMap") ? m.GetTexture("_BaseMap") : m.mainTexture;
                    Texture bumpTex = m.HasProperty("_BumpMap") ? m.GetTexture("_BumpMap") : null;
                    Color baseCol = m.HasProperty("_BaseColor") ? m.GetColor("_BaseColor") : Color.white;
                    Undo.RecordObject(m, "Upgrade Bodywork to Aether/CarLivery_URP");
                    m.shader = liveryShader;
                    if (baseTex != null) m.SetTexture("_BaseMap", baseTex);
                    if (bumpTex != null) m.SetTexture("_BumpMap", bumpTex);
                    m.SetColor("_BaseColor", baseCol);
                    m.SetFloat("_Metallic", 0.24f);
                    m.SetFloat("_Smoothness", 0.80f);
                    m.SetFloat("_ClearcoatMask", 0.88f);
                    m.SetFloat("_ClearcoatSmoothness", 0.94f);
                    EditorUtility.SetDirty(m);
                    updated++;
                }
            }
            if (updated > 0) AssetDatabase.SaveAssets();
            return updated;
        }

        private static Transform FindTrackRoot()
        {
            foreach (GameObject root in EditorSceneManager.GetActiveScene().GetRootGameObjects())
            {
                string n = root.name.ToLowerInvariant();
                if (n.Contains("nurburgring") || n.Contains("track"))
                    return root.transform;
            }
            return null;
        }

        private static Transform FindCarRoot()
        {
            AetherVehiclePhysics avp = UnityEngine.Object.FindAnyObjectByType<AetherVehiclePhysics>();
            if (avp != null) return avp.transform;
            if (Selection.activeGameObject != null) return Selection.activeGameObject.transform;
            return null;
        }
    }
}
#endif
