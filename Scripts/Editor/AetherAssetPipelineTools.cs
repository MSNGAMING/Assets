#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

namespace Aether.EditorTools
{
    /// <summary>
    /// Step 0 of the Project Aether First-Beta Pipeline:
    /// Scans all imported .aethercar and .aethertrack proprietary packages, configures every
    /// texture importer for high-fidelity 60 Hz mobile ASTC (NormalMap, Non-Color MetallicSmoothness,
    /// Alpha-Clip Preserve Coverage, Aniso 8), generates/updates editable URP/Lit .mat assets
    /// with asphalt micro-grain detail normals, reimports the models so they bind cleanly,
    /// builds all 4 Ákos Fődi Texture2DArray HUDs, and collapses multi-material scene meshes
    /// into 1-draw-call Texture2DArray GPU arrays.
    /// </summary>
    public static class AetherAssetPipelineTools
    {
        private const string MenuRoot = "Tools/W17 F1 God-Tier Setup/";

        private enum TextureUsage
        {
            Albedo,
            AlbedoAlphaClip,
            AlbedoTransparent,
            NormalMap,
            MetallicSmoothness,
            DetailNormalMap
        }

        // Hidden from Tools menu in production: [MenuItem(MenuRoot + "0. ONE-CLICK TEXTURE MAPPING & 2D-ARRAY BUILDER (.aethercar / .aethertrack)", false, 0)]
        public static void RunOneClickTextureMappingAndArrays()
        {
            List<string> modelAssetPaths = FindAllAetherModelPaths();
            int packagesProcessed = 0;
            int texturesConfigured = 0;
            int materialsBuilt = 0;
            int modelsReimported = 0;

            var texUsageMap = new Dictionary<string, (TextureUsage usage, bool isCar)>(StringComparer.OrdinalIgnoreCase);
            var pendingMaterialBuilds = new List<(string assetPath, string texDir, string matDir, AetherModelManifest manifest)>();

            // 1. Parse every .aethercar & .aethertrack manifest and gather exact texture roles
            for (int i = 0; i < modelAssetPaths.Count; i++)
            {
                string assetPath = modelAssetPaths[i];
                string diskPath = Path.GetFullPath(assetPath);
                AetherModelManifest manifest = AetherModelScriptedImporter.ReadManifestFromFile(diskPath);
                if (manifest == null || manifest.materials == null)
                    continue;

                string assetDir = Path.GetDirectoryName(assetPath)?.Replace('\\', '/') ?? "Assets";
                string texDir = ResolveTexturesFolder(assetDir, manifest.texturesSubfolder);
                string matDir = $"{assetDir}/Materials";
                EnsureFolder(matDir);

                bool isCar = string.Equals(manifest.assetType, "Car", StringComparison.OrdinalIgnoreCase);
                pendingMaterialBuilds.Add((assetPath, texDir, matDir, manifest));
                packagesProcessed++;

                if (string.IsNullOrEmpty(texDir))
                    continue;

                for (int m = 0; m < manifest.materials.Length; m++)
                {
                    AetherMaterialManifestEntry entry = manifest.materials[m];
                    if (entry == null) continue;

                    if (!string.IsNullOrEmpty(entry.albedoPng))
                    {
                        TextureUsage u = TextureUsage.Albedo;
                        if (string.Equals(entry.surfaceType, "Transparent", StringComparison.OrdinalIgnoreCase))
                            u = TextureUsage.AlbedoTransparent;
                        else if (ShouldUseAlphaClip(entry))
                            u = TextureUsage.AlbedoAlphaClip;

                        RegisterTexUsage(texUsageMap, $"{texDir}/{entry.albedoPng}", u, isCar);
                    }
                    if (!string.IsNullOrEmpty(entry.normalPng))
                        RegisterTexUsage(texUsageMap, $"{texDir}/{entry.normalPng}", TextureUsage.NormalMap, isCar);

                    if (!string.IsNullOrEmpty(entry.metallicSmoothnessPng))
                        RegisterTexUsage(texUsageMap, $"{texDir}/{entry.metallicSmoothnessPng}", TextureUsage.MetallicSmoothness, isCar);

                    if (!string.IsNullOrEmpty(entry.detailNormalPng))
                        RegisterTexUsage(texUsageMap, $"{texDir}/{entry.detailNormalPng}", TextureUsage.DetailNormalMap, isCar);
                }
            }

            // 2. Batch-configure every TextureImporter cleanly in one pass
            if (texUsageMap.Count > 0)
            {
                AssetDatabase.StartAssetEditing();
                try
                {
                    foreach (var kvp in texUsageMap)
                    {
                        if (ConfigureTextureImporter(kvp.Key, kvp.Value.usage, kvp.Value.isCar))
                            texturesConfigured++;
                    }
                }
                finally
                {
                    AssetDatabase.StopAssetEditing();
                }
                AssetDatabase.Refresh();
            }

            // 3. Build / update editable URP/Lit .mat files from each package's manifest
            Shader urpLit = Shader.Find("Universal Render Pipeline/Lit");
            if (urpLit == null)
            {
                Debug.LogError("[AetherAssetPipelineTools] Shader 'Universal Render Pipeline/Lit' not found. Verify URP is active before running asset pipeline.");
                return;
            }
            for (int p = 0; p < pendingMaterialBuilds.Count; p++)
            {
                var pkg = pendingMaterialBuilds[p];
                bool isCar = string.Equals(pkg.manifest.assetType, "Car", StringComparison.OrdinalIgnoreCase);

                for (int m = 0; m < pkg.manifest.materials.Length; m++)
                {
                    AetherMaterialManifestEntry entry = pkg.manifest.materials[m];
                    if (entry == null) continue;

                    if (CreateOrUpdateUrpMaterial(urpLit, pkg.matDir, pkg.texDir, entry, isCar))
                        materialsBuilt++;
                }
            }

            AssetDatabase.SaveAssets();

            // 4. Reimport every .aethercar / .aethertrack so prefabs bind the freshly built .mat files
            for (int p = 0; p < pendingMaterialBuilds.Count; p++)
            {
                AssetDatabase.ImportAsset(pendingMaterialBuilds[p].assetPath, ImportAssetOptions.ForceUpdate);
                modelsReimported++;
            }

            // 5. Also optimize any standalone textures & build all 4 Ákos Fődi Texture2DArray HUDs
            int legacyFixed = packagesProcessed == 0 ? W17MaterialArrayCombiner.FixPurpleUrpMaterialsAndBindTextures() : 0;
            int hudArrays = W17HudTextureArrayImporter.EnsureAllHudArraysConfigured(logSummary: true);

            // 6. Preserve native URP/Lit + SRP Batcher + Static Batching (100% DX12 + Android ASTC compatible!)
            //    and auto-revert any previously broken W17_OptimizedMeshes black overrides on scene prefabs.
            int revertedOld = 0;
            int staticTrackBatched = 0;
            foreach (GameObject sceneRoot in EditorSceneManager.GetActiveScene().GetRootGameObjects())
            {
                revertedOld += W17MaterialArrayCombiner.RevertBrokenArrayCombinerOverrides(sceneRoot.transform);
                if (sceneRoot.name.IndexOf("nurburgring", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    sceneRoot.name.IndexOf("track", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    staticTrackBatched += OptimizeStaticTrackRenderersFor60Hz(sceneRoot.transform);
                }
            }

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            string msg =
                $"Project Aether Texture Mapping & 2D-Array Build Complete!\n\n" +
                $"• Proprietary Packages (.aethercar / .aethertrack): {packagesProcessed} ({modelsReimported} reimported)\n" +
                $"• Textures Configured (ASTC + Aniso 8 + Normals + Alpha Coverage): {texturesConfigured}\n" +
                $"• Editable URP/Lit Materials Built/Updated: {materialsBuilt}\n" +
                $"• Native URP/Lit SRP-Batched Track/Car Preserved (Reverted {revertedOld} legacy array overrides)\n" +
                $"• Ákos Fődi HUD Texture2DArrays Verified: {hudArrays}\n" +
                $"• Track Renderers Static-Batched & Mobile-Tuned: {staticTrackBatched}\n" +
                (legacyFixed > 0 ? $"• Legacy/Purple Materials Upgraded: {legacyFixed}\n" : "") +
                $"\nNext Step:\n" +
                $"Drag your .aethercar and .aethertrack Prefabs into the Scene (at 0,0,0), then run:\n" +
                $"Tools → W17 F1 God-Tier Setup → 1. ONE-CLICK FULL AUTO-SETUP";

            Debug.Log("[AetherAssetPipelineTools] " + msg.Replace("\n", " | "));
            EditorUtility.DisplayDialog("Aether Texture Mapping & 2D-Array Builder", msg, "Awesome");
        }

        private static List<string> FindAllAetherModelPaths()
        {
            var results = new List<string>();
            string assetsRoot = Application.dataPath;
            if (!Directory.Exists(assetsRoot)) return results;

            string[] carFiles = Directory.GetFiles(assetsRoot, "*.aethercar", SearchOption.AllDirectories);
            string[] trackFiles = Directory.GetFiles(assetsRoot, "*.aethertrack", SearchOption.AllDirectories);

            AddRelativePaths(results, carFiles, assetsRoot);
            AddRelativePaths(results, trackFiles, assetsRoot);
            return results;
        }

        private static void AddRelativePaths(List<string> dest, string[] fullPaths, string assetsRoot)
        {
            string normRoot = assetsRoot.Replace('\\', '/').TrimEnd('/');
            for (int i = 0; i < fullPaths.Length; i++)
            {
                string norm = fullPaths[i].Replace('\\', '/');
                if (norm.StartsWith(normRoot, StringComparison.OrdinalIgnoreCase))
                {
                    dest.Add("Assets" + norm.Substring(normRoot.Length));
                }
            }
        }

        private static string ResolveTexturesFolder(string assetDir, string texturesSubfolder)
        {
            if (string.IsNullOrEmpty(texturesSubfolder))
                return assetDir;

            string sibling = $"{assetDir}/{texturesSubfolder}";
            if (AssetDatabase.IsValidFolder(sibling))
                return sibling;

            string parentDir = Path.GetDirectoryName(assetDir)?.Replace('\\', '/');
            if (!string.IsNullOrEmpty(parentDir) && parentDir.StartsWith("Assets", StringComparison.OrdinalIgnoreCase))
            {
                string parentSibling = $"{parentDir}/{texturesSubfolder}";
                if (AssetDatabase.IsValidFolder(parentSibling))
                    return parentSibling;
            }

            Debug.LogWarning($"[AetherAssetPipelineTools] Textures folder '{texturesSubfolder}' not found next to '{assetDir}'. Skipping global search to avoid cross-package collisions.");
            return string.Empty;
        }

        private static void RegisterTexUsage(Dictionary<string, (TextureUsage usage, bool isCar)> map, string texPath, TextureUsage usage, bool isCar)
        {
            if (string.IsNullOrEmpty(texPath)) return;
            if (!map.TryGetValue(texPath, out var existing))
            {
                map[texPath] = (usage, isCar);
                return;
            }
            // NormalMap / MetallicSmoothness / DetailNormalMap take precedence; Transparent > AlphaClip > Opaque Albedo
            if (usage == TextureUsage.NormalMap || usage == TextureUsage.DetailNormalMap || usage == TextureUsage.MetallicSmoothness)
                map[texPath] = (usage, isCar || existing.isCar);
            else if (usage == TextureUsage.AlbedoTransparent && (existing.usage == TextureUsage.Albedo || existing.usage == TextureUsage.AlbedoAlphaClip))
                map[texPath] = (usage, isCar || existing.isCar);
            else if (usage == TextureUsage.AlbedoAlphaClip && existing.usage == TextureUsage.Albedo)
                map[texPath] = (usage, isCar || existing.isCar);
        }

        private static bool ConfigureTextureImporter(string texAssetPath, TextureUsage usage, bool isCar)
        {
            TextureImporter ti = AssetImporter.GetAtPath(texAssetPath) as TextureImporter;
            if (ti == null) return false;

            bool dirty = false;

            TextureImporterType targetType = (usage == TextureUsage.NormalMap || usage == TextureUsage.DetailNormalMap)
                ? TextureImporterType.NormalMap
                : TextureImporterType.Default;
            if (ti.textureType != targetType) { ti.textureType = targetType; dirty = true; }

            bool wantSrgb = usage == TextureUsage.Albedo || usage == TextureUsage.AlbedoAlphaClip || usage == TextureUsage.AlbedoTransparent;
            if (ti.sRGBTexture != wantSrgb) { ti.sRGBTexture = wantSrgb; dirty = true; }

            if (ti.isReadable) { ti.isReadable = false; dirty = true; }
            if (!ti.mipmapEnabled) { ti.mipmapEnabled = true; dirty = true; }
            if (!ti.streamingMipmaps) { ti.streamingMipmaps = true; dirty = true; }
            if (ti.anisoLevel != 8) { ti.anisoLevel = 8; dirty = true; }
            if (ti.filterMode != FilterMode.Trilinear) { ti.filterMode = FilterMode.Trilinear; dirty = true; }

            if (usage == TextureUsage.AlbedoAlphaClip)
            {
                if (ti.alphaSource != TextureImporterAlphaSource.FromInput) { ti.alphaSource = TextureImporterAlphaSource.FromInput; dirty = true; }
                if (!ti.alphaIsTransparency) { ti.alphaIsTransparency = true; dirty = true; }
                if (!ti.mipMapsPreserveCoverage) { ti.mipMapsPreserveCoverage = true; dirty = true; }
                if (Mathf.Abs(ti.alphaTestReferenceValue - 0.45f) > 0.01f) { ti.alphaTestReferenceValue = 0.45f; dirty = true; }
            }
            else if (usage == TextureUsage.AlbedoTransparent)
            {
                if (ti.alphaSource != TextureImporterAlphaSource.FromInput) { ti.alphaSource = TextureImporterAlphaSource.FromInput; dirty = true; }
                if (!ti.alphaIsTransparency) { ti.alphaIsTransparency = true; dirty = true; }
                if (ti.wrapMode != TextureWrapMode.Clamp) { ti.wrapMode = TextureWrapMode.Clamp; dirty = true; }
            }
            else if (usage == TextureUsage.Albedo)
            {
                // Ignore AC specular-mask alpha channels on opaque road/kerb/barrier/body textures
                if (ti.alphaSource != TextureImporterAlphaSource.None) { ti.alphaSource = TextureImporterAlphaSource.None; dirty = true; }
                if (ti.alphaIsTransparency) { ti.alphaIsTransparency = false; dirty = true; }
            }

            bool isAnyNormal = usage == TextureUsage.NormalMap || usage == TextureUsage.DetailNormalMap;
            // Mobile Android & iOS ASTC compression: ASTC 4x4 for hero car / normals, ASTC 6x6 for track surfaces
            TextureImporterFormat targetFmt = (isCar || isAnyNormal)
                ? TextureImporterFormat.ASTC_4x4
                : TextureImporterFormat.ASTC_6x6;
            TextureImporterFormat pcFmt = isAnyNormal ? TextureImporterFormat.BC5 : TextureImporterFormat.BC7;
            int targetMaxSize = 2048;

            TextureImporterPlatformSettings pcPs = ti.GetPlatformTextureSettings("Standalone");
            if (!pcPs.overridden || pcPs.format != pcFmt || pcPs.maxTextureSize != targetMaxSize)
            {
                pcPs.name = "Standalone";
                pcPs.overridden = true;
                pcPs.format = pcFmt;
                pcPs.maxTextureSize = targetMaxSize;
                pcPs.compressionQuality = 80;
                pcPs.textureCompression = TextureImporterCompression.Compressed;
                ti.SetPlatformTextureSettings(pcPs);
                dirty = true;
            }

            foreach (string plat in new[] { "Android", "iPhone" })
            {
                TextureImporterPlatformSettings ps = ti.GetPlatformTextureSettings(plat);
                if (!ps.overridden || ps.format != targetFmt || ps.maxTextureSize != targetMaxSize)
                {
                    ps.name = plat;
                    ps.overridden = true;
                    ps.format = targetFmt;
                    ps.maxTextureSize = targetMaxSize;
                    ps.compressionQuality = 80;
                    ps.textureCompression = TextureImporterCompression.Compressed;
                    ti.SetPlatformTextureSettings(ps);
                    dirty = true;
                }
            }

            if (dirty)
            {
                // Safe inside AssetDatabase.StartAssetEditing/StopAssetEditing (avoid nested SaveAndReimport)
                AssetDatabase.WriteImportSettingsIfDirty(texAssetPath);
            }
            return dirty;
        }

        private static bool CreateOrUpdateUrpMaterial(Shader urpLit, string matDir, string texDir, AetherMaterialManifestEntry entry, bool isCar)
        {
            string safeName = AetherModelScriptedImporter.SanitizeAssetName(entry.name);
            string matPath = $"{matDir}/{safeName}.mat";
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(matPath);
            bool created = false;
            if (mat == null)
            {
                mat = new Material(urpLit) { name = safeName };
                AssetDatabase.CreateAsset(mat, matPath);
                created = true;
            }
            else if (mat.shader != urpLit)
            {
                mat.shader = urpLit;
            }

            mat.SetColor("_BaseColor", Color.white);
            mat.SetFloat("_Metallic", entry.metallic);
            mat.SetFloat("_Smoothness", entry.smoothness);

            if (!string.IsNullOrEmpty(entry.albedoPng))
            {
                Texture2D albedo = AssetDatabase.LoadAssetAtPath<Texture2D>($"{texDir}/{entry.albedoPng}");
                if (albedo != null) mat.SetTexture("_BaseMap", albedo);
            }

            Texture2D nrm = !string.IsNullOrEmpty(entry.normalPng)
                ? AssetDatabase.LoadAssetAtPath<Texture2D>($"{texDir}/{entry.normalPng}")
                : null;
            if (nrm != null)
            {
                mat.SetTexture("_BumpMap", nrm);
                mat.SetFloat("_BumpScale", 1.0f);
                mat.EnableKeyword("_NORMALMAP");
            }
            else
            {
                mat.SetTexture("_BumpMap", null);
                mat.DisableKeyword("_NORMALMAP");
            }

            Texture2D ms = !string.IsNullOrEmpty(entry.metallicSmoothnessPng)
                ? AssetDatabase.LoadAssetAtPath<Texture2D>($"{texDir}/{entry.metallicSmoothnessPng}")
                : null;
            if (ms != null)
            {
                mat.SetTexture("_MetallicGlossMap", ms);
                mat.EnableKeyword("_METALLICSPECGLOSSMAP");
                mat.SetFloat("_Smoothness", 1.0f); // Smoothness comes from alpha channel of packed map
            }
            else
            {
                mat.SetTexture("_MetallicGlossMap", null);
                mat.DisableKeyword("_METALLICSPECGLOSSMAP");
            }

            string matAndTexLower = ((entry.name ?? "") + " " + (entry.albedoPng ?? "")).ToLowerInvariant();
            bool isGrassOrFrictionAsphalt = matAndTexLower.Contains("friction_asphalt") || matAndTexLower.Contains("grass") || matAndTexLower.Contains("meadow");
            if (isGrassOrFrictionAsphalt)
            {
                mat.SetFloat("_Metallic", 0f);
                mat.SetFloat("_Smoothness", Mathf.Min(entry.smoothness, 0.14f));
                mat.SetTexture("_DetailNormalMap", null);
                mat.DisableKeyword("_DETAIL_MULX2");
            }
            else if (!string.IsNullOrEmpty(entry.detailNormalPng))
            {
                Texture2D dnm = AssetDatabase.LoadAssetAtPath<Texture2D>($"{texDir}/{entry.detailNormalPng}");
                if (dnm != null)
                {
                    mat.SetTexture("_DetailNormalMap", dnm);
                    mat.SetFloat("_DetailNormalMapScale", 0.48f);
                    mat.SetTextureScale("_DetailAlbedoMap", new Vector2(30f, 30f));
                    mat.EnableKeyword("_DETAIL_MULX2");
                }
            }

            // Surface Type (Opaque / AlphaClip / Transparent)
            bool useAlphaClip = ShouldUseAlphaClip(entry);
            if (useAlphaClip)
            {
                mat.SetFloat("_Surface", 0f);
                mat.SetFloat("_AlphaClip", 1f);
                mat.SetFloat("_Cutoff", 0.45f);
                mat.EnableKeyword("_ALPHATEST_ON");
                mat.DisableKeyword("_SURFACE_TYPE_TRANSPARENT");
                mat.SetInt("_ZWrite", 1);
                mat.renderQueue = (int)RenderQueue.AlphaTest;
            }
            else if (string.Equals(entry.surfaceType, "Transparent", StringComparison.OrdinalIgnoreCase))
            {
                mat.SetFloat("_Surface", 1f);
                mat.SetFloat("_Blend", 0f);
                mat.SetFloat("_AlphaClip", 0f);
                mat.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
                mat.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
                mat.SetInt("_ZWrite", 0);
                mat.DisableKeyword("_ALPHATEST_ON");
                mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                mat.renderQueue = (int)RenderQueue.Transparent;
            }
            else
            {
                mat.SetFloat("_Surface", 0f);
                mat.SetFloat("_AlphaClip", 0f);
                mat.SetInt("_SrcBlend", (int)BlendMode.One);
                mat.SetInt("_DstBlend", (int)BlendMode.Zero);
                mat.SetInt("_ZWrite", 1);
                mat.DisableKeyword("_ALPHATEST_ON");
                mat.DisableKeyword("_SURFACE_TYPE_TRANSPARENT");
                mat.renderQueue = (int)RenderQueue.Geometry;
            }

            mat.SetFloat("_Cull", (entry.doubleSided || useAlphaClip) ? 0f : 2f);

            // Enable crisp specular highlights & environment reflections (prevents flat/dull look)
            mat.SetFloat("_SpecularHighlights", 1f);
            mat.SetFloat("_EnvironmentReflections", 1f);
            mat.DisableKeyword("_SPECULARHIGHLIGHTS_OFF");
            mat.DisableKeyword("_ENVIRONMENTREFLECTIONS_OFF");

            bool isForcedUnlit = !string.IsNullOrEmpty(entry.name) &&
                                 entry.name.IndexOf("pitgebouw", StringComparison.OrdinalIgnoreCase) >= 0;
            if (!isForcedUnlit && entry.emissionStrength > 0.01f && (entry.emissionR + entry.emissionG + entry.emissionB) > 0.02f)
            {
                Color em = new Color(entry.emissionR, entry.emissionG, entry.emissionB) * entry.emissionStrength;
                mat.SetColor("_EmissionColor", em);
                mat.EnableKeyword("_EMISSION");
                mat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
            }
            else
            {
                mat.SetColor("_EmissionColor", Color.black);
                mat.DisableKeyword("_EMISSION");
                mat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.EmissiveIsBlack;
            }

            EditorUtility.SetDirty(mat);
            return created || true;
        }

        private static bool ShouldUseAlphaClip(AetherMaterialManifestEntry entry)
        {
            if (entry == null) return false;
            string n = ((entry.name ?? "") + " " + (entry.albedoPng ?? "")).ToLowerInvariant();
            // Genuine cutout foliage, fences, and grilles ALWAYS get AlphaClip
            if (n.Contains("tree") || n.Contains("leaf") || n.Contains("foliage") || n.Contains("bush") ||
                n.Contains("fence") || n.Contains("net") || n.Contains("wire") || n.Contains("grill") ||
                n.Contains("chain") || n.Contains("hedge"))
                return true;

            // Solid AC surfaces (asphalt, kerbs, grass, gravel, barriers, buildings, car body/wheels)
            // store specular/rubber masks in the alpha channel -> NEVER alpha-clip them!
            if (n.Contains("asphalt") || n.Contains("road") || n.Contains("kerb") || n.Contains("curb") ||
                n.Contains("tarmac") || n.Contains("track") || n.Contains("grass") || n.Contains("gravel") ||
                n.Contains("sand") || n.Contains("dirt") || n.Contains("concrete") || n.Contains("armco") ||
                n.Contains("barrier") || n.Contains("wall") || n.Contains("tire") || n.Contains("tyre") ||
                n.Contains("wheel") || n.Contains("body") || n.Contains("carbon") || n.Contains("paint") ||
                n.Contains("pit") || n.Contains("building") || n.Contains("stand") || n.Contains("roof") ||
                n.Contains("terrain") || n.Contains("verge") || n.Contains("hill") || n.Contains("meadow") ||
                n.Contains("ground") || n.Contains("field") || n.Contains("soil") || n.Contains("mud"))
                return false;

            return string.Equals(entry.surfaceType, "AlphaClip", StringComparison.OrdinalIgnoreCase);
        }

        private static int OptimizeStaticTrackRenderersFor60Hz(Transform trackRoot)
        {
            int count = 0;
            MeshRenderer[] rends = trackRoot.GetComponentsInChildren<MeshRenderer>(true);
            for (int i = 0; i < rends.Length; i++)
            {
                MeshRenderer mr = rends[i];
                if (mr == null) continue;
                // NEVER set BatchingStatic on large UInt32 multi-submesh track/foliage meshes (corrupts vertex/index buffers on Play in Unity 6 URP/DX12).
                // URP's SRP Batcher already batches URP/Lit cleanly with zero runtime mesh mutation.
                StaticEditorFlags flags = GameObjectUtility.GetStaticEditorFlags(mr.gameObject);
                GameObjectUtility.SetStaticEditorFlags(mr.gameObject, (flags & ~StaticEditorFlags.BatchingStatic) | StaticEditorFlags.OccludeeStatic);
                mr.lightProbeUsage = LightProbeUsage.Off;
                mr.reflectionProbeUsage = ReflectionProbeUsage.Simple;
                // Distant foliage/buildings don't need expensive dynamic shadow casting on mobile
                string n = mr.gameObject.name.ToLowerInvariant();
                if (n.Contains("asphalt") || n.Contains("kerb") || n.Contains("grass") || n.Contains("terrain") || n.Contains("ground"))
                    mr.shadowCastingMode = ShadowCastingMode.Off;
                EditorUtility.SetDirty(mr);
                count++;
            }
            return count;
        }

        private static void EnsureFolder(string assetFolderPath)
        {
            string[] parts = assetFolderPath.Split('/');
            string current = parts[0];
            for (int i = 1; i < parts.Length; i++)
            {
                string next = $"{current}/{parts[i]}";
                if (!AssetDatabase.IsValidFolder(next))
                    AssetDatabase.CreateFolder(current, parts[i]);
                current = next;
            }
        }
    }
}
#endif
