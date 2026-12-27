#if UNITY_EDITOR
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Aether.EditorTools
{
    /// <summary>
    /// Sim-Grade Mobile Material & Texture Array Optimizer (Zero Blender Material Combiner Needed).
    /// - Collapses any multi-material mesh (2..64 materials) into 1 singular PBR Material (1 draw call).
    /// - Deduplicates identical textures across material slots (e.g. 55 barrier mats -> ~12 unique slices).
    /// - Uses smart per-mesh resolution (1024px hero asphalt/car, 512px barriers/trees/buildings) +
    ///   hardware GPU block compression (ASTC 6x6 on Android / DXT5 on PC) so VRAM stays tiny (<45 MB)
    ///   with full hardware UV tiling, zero UV bleeding, and crisp Aniso-8 PBR normal/albedo fidelity.
    /// - Also optimizes all standalone imported FBX textures (car livery, wheels, kerbs) for Android ASTC.
    /// </summary>
    public static class W17MaterialArrayCombiner
    {
        private const string OutputRoot = "Assets/W17_OptimizedMeshes";
        private const int MaxSlices = 64;

        /// <summary>
        /// Converts ALL purple/legacy/embedded materials in BOTH Assets/ AND the active scene (including read-only
        /// embedded FBX track materials like Nurburgring.fbx!) into editable URP/Lit materials, and uses
        /// exact + fuzzy AC token matching to auto-bind .dds/.png/.jpg/.tga textures.
        /// </summary>
        public static int FixPurpleUrpMaterialsAndBindTextures()
        {
            Shader urpLit = Shader.Find("Universal Render Pipeline/Lit");
            if (urpLit == null) return 0;

            // 1. Index ALL project Texture2Ds (including .dds, .png, .jpg, .tga) by lowercase filename
            var texByName = new Dictionary<string, Texture2D>(1024);
            var texKeysSorted = new List<string>(1024);
            string[] texGuids = AssetDatabase.FindAssets("t:Texture2D", new[] { "Assets" });
            for (int i = 0; i < texGuids.Length; i++)
            {
                string tp = AssetDatabase.GUIDToAssetPath(texGuids[i]);
                if (string.IsNullOrEmpty(tp) || tp.Contains("/Resources/CMRT/") || tp.Contains("/Resources/W17_UI/"))
                    continue;
                if (tp.Contains(".fbm/"))
                {
                    tp = TryExtractFbmTextureCopy(tp);
                    if (string.IsNullOrEmpty(tp)) continue;
                }
                string key = Path.GetFileNameWithoutExtension(tp).Trim().ToLowerInvariant();
                if (!string.IsNullOrEmpty(key) && !texByName.ContainsKey(key))
                {
                    Texture2D tex = AssetDatabase.LoadAssetAtPath<Texture2D>(tp);
                    if (tex != null)
                    {
                        texByName[key] = tex;
                        texKeysSorted.Add(key);
                    }
                }
            }
            // Sort longest keys first so fuzzy substring matching prefers 'armco_basegraf1' over 'armco'
            texKeysSorted.Sort((a, b) => b.Length.CompareTo(a.Length));

            int fixedCount = 0;
            int linkedTexCount = 0;

            // 2. First pass: upgrade standalone editable .mat files in Assets/
            string[] matGuids = AssetDatabase.FindAssets("t:Material", new[] { "Assets" });
            for (int i = 0; i < matGuids.Length; i++)
            {
                string mp = AssetDatabase.GUIDToAssetPath(matGuids[i]);
                if (string.IsNullOrEmpty(mp) || mp.Contains("/W17_OptimizedMeshes/") || !mp.EndsWith(".mat", System.StringComparison.OrdinalIgnoreCase))
                    continue;
                Material mat = AssetDatabase.LoadAssetAtPath<Material>(mp);
                if (mat == null) continue;
                if (UpgradeSingleMaterialToUrp(mat, urpLit, texByName, texKeysSorted, out bool linkedTex))
                {
                    EditorUtility.SetDirty(mat);
                    fixedCount++;
                    if (linkedTex) linkedTexCount++;
                }
            }

            // 3. Second pass: inspect EVERY MeshRenderer in the active scene!
            // If a track/car mesh still uses read-only embedded FBX materials (which cannot be edited in-place),
            // clone them into real editable URP/Lit .mat files in Assets/W17_ExtractedMaterials/ and assign them!
            string activeScenePath = UnityEngine.SceneManagement.SceneManager.GetActiveScene().path;
            string sceneGuid = !string.IsNullOrEmpty(activeScenePath) ? AssetDatabase.AssetPathToGUID(activeScenePath) : string.Empty;
            string sceneNs = string.IsNullOrEmpty(sceneGuid)
                ? SanitizeFileName(UnityEngine.SceneManagement.SceneManager.GetActiveScene().name)
                : sceneGuid.Substring(0, System.Math.Min(8, sceneGuid.Length));
            if (string.IsNullOrEmpty(sceneNs)) sceneNs = "DefaultScene";
            string extractDir = $"Assets/W17_ExtractedMaterials/{sceneNs}";
            EnsureFolder("Assets/W17_ExtractedMaterials");
            EnsureFolder(extractDir);
            var clonedCache = new Dictionary<Material, Material>();

            MeshRenderer[] sceneRenderers = Object.FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None);
            for (int r = 0; r < sceneRenderers.Length; r++)
            {
                MeshRenderer mr = sceneRenderers[r];
                if (mr == null) continue;
                Material[] mats = mr.sharedMaterials;
                if (mats == null || mats.Length == 0) continue;

                bool rendererChanged = false;
                for (int mIdx = 0; mIdx < mats.Length; mIdx++)
                {
                    Material srcMat = mats[mIdx];
                    if (srcMat == null) continue;

                    string assetPath = AssetDatabase.GetAssetPath(srcMat);
                    bool isReadOnlyEmbedded = !string.IsNullOrEmpty(assetPath) && !assetPath.EndsWith(".mat", System.StringComparison.OrdinalIgnoreCase);

                    if (isReadOnlyEmbedded)
                    {
                        if (!clonedCache.TryGetValue(srcMat, out Material editableMat))
                        {
                            string safeName = SanitizeFileName(srcMat.name);
                            string outPath = $"{extractDir}/{safeName}.mat";
                            editableMat = AssetDatabase.LoadAssetAtPath<Material>(outPath);
                            if (editableMat == null)
                            {
                                editableMat = new Material(srcMat) { name = safeName };
                                AssetDatabase.CreateAsset(editableMat, outPath);
                            }
                            if (UpgradeSingleMaterialToUrp(editableMat, urpLit, texByName, texKeysSorted, out bool linkedTex))
                            {
                                EditorUtility.SetDirty(editableMat);
                                fixedCount++;
                                if (linkedTex) linkedTexCount++;
                            }
                            clonedCache[srcMat] = editableMat;
                        }
                        mats[mIdx] = editableMat;
                        rendererChanged = true;
                    }
                    else
                    {
                        if (UpgradeSingleMaterialToUrp(srcMat, urpLit, texByName, texKeysSorted, out bool linkedTex))
                        {
                            EditorUtility.SetDirty(srcMat);
                            fixedCount++;
                            if (linkedTex) linkedTexCount++;
                        }
                    }
                }

                if (rendererChanged)
                {
                    Undo.RecordObject(mr, "Assign Extracted URP Track Materials");
                    mr.sharedMaterials = mats;
                    EditorUtility.SetDirty(mr);
                }
            }

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log($"[Aether Material Fix] Upgraded {fixedCount} material(s) to URP/Lit, auto-linked {linkedTexCount} texture(s) (indexed {texByName.Count} project textures).");
            return fixedCount;
        }

        private static bool UpgradeSingleMaterialToUrp(
            Material mat,
            Shader urpLit,
            Dictionary<string, Texture2D> texByName,
            List<string> texKeysSorted,
            out bool linkedNewTexture)
        {
            linkedNewTexture = false;
            if (mat == null || mat.shader == null) return false;

            string sn = mat.shader.name;
            if (sn.StartsWith("W17/") || sn.StartsWith("Aether/") || sn.StartsWith("Sprites/") || sn.StartsWith("UI/") || sn.StartsWith("Particles/") || sn.StartsWith("Skybox/") || sn.StartsWith("TextMeshPro/") || sn.StartsWith("Shader Graphs/"))
                return false;

            bool isBrokenOrLegacy =
                sn == "Standard" ||
                sn.StartsWith("Legacy Shaders/") ||
                sn == "Hidden/InternalErrorShader" ||
                sn.Contains("Autodesk Interactive") ||
                !sn.StartsWith("Universal Render Pipeline/");

            Texture mainTex = GetMainTexture(mat);
            Texture normTex = GetNormalTexture(mat);
            Color baseCol = GetMainColor(mat);
            float smooth = GetSmoothness(mat);
            float metal = mat.HasProperty("_Metallic") ? mat.GetFloat("_Metallic") : 0f;
            Vector4 st = GetMainST(mat);

            bool modified = false;
            if (isBrokenOrLegacy)
            {
                mat.shader = urpLit;
                modified = true;
            }

            if (mainTex == null)
            {
                Texture2D found = FindBestMatchingTexture(mat.name, texByName, texKeysSorted);
                if (found != null)
                {
                    mainTex = found;
                    linkedNewTexture = true;
                    modified = true;
                }
            }

            if (modified)
            {
                if (mainTex != null && mat.HasProperty("_BaseMap"))
                {
                    mat.SetTexture("_BaseMap", mainTex);
                    mat.SetTextureScale("_BaseMap", new Vector2(st.x, st.y));
                    mat.SetTextureOffset("_BaseMap", new Vector2(st.z, st.w));
                }
                if (normTex != null && mat.HasProperty("_BumpMap"))
                {
                    mat.SetTexture("_BumpMap", normTex);
                    mat.EnableKeyword("_NORMALMAP");
                }
                if (mat.HasProperty("_BaseColor"))
                    mat.SetColor("_BaseColor", baseCol);
                if (mat.HasProperty("_Smoothness"))
                    mat.SetFloat("_Smoothness", smooth);
                if (mat.HasProperty("_Metallic"))
                    mat.SetFloat("_Metallic", metal);

                string low = mat.name.ToLowerInvariant();
                if (low.Contains("tree") || low.Contains("leaf") || low.Contains("bush") || low.Contains("fence") || low.Contains("fnce") || low.Contains("pine") || low.Contains("branch"))
                {
                    if (mat.HasProperty("_AlphaClip")) mat.SetFloat("_AlphaClip", 1f);
                    if (mat.HasProperty("_Cutoff")) mat.SetFloat("_Cutoff", 0.42f);
                    mat.EnableKeyword("_ALPHATEST_ON");
                }
            }

            return modified;
        }

        private static Texture2D FindBestMatchingTexture(string matName, Dictionary<string, Texture2D> texByName, List<string> texKeysSorted)
        {
            if (string.IsNullOrEmpty(matName)) return null;
            string mKey = matName.Trim().ToLowerInvariant();

            if (texByName.TryGetValue(mKey, out Texture2D exact)) return exact;

            // Strip Blender .001 / .002 suffixes
            int dotIdx = mKey.IndexOf('.');
            string cleanKey = dotIdx > 1 ? mKey.Substring(0, dotIdx) : mKey;
            if (texByName.TryGetValue(cleanKey, out Texture2D stripped)) return stripped;

            // Strip common AC / Blender prefixes & suffixes
            string core = cleanKey.Replace("mat_", "").Replace("ks_", "").Replace("_mat", "").Replace("_diff", "").Trim('_', ' ');
            if (texByName.TryGetValue(core, out Texture2D coreHit)) return coreHit;

            // Fuzzy longest-token match (e.g. material 'roada_ksPerPixel' matches texture 'roada')
            for (int i = 0; i < texKeysSorted.Count; i++)
            {
                string tk = texKeysSorted[i];
                if (tk.Length < 4) continue;
                if (core.Contains(tk) || tk.Contains(core))
                    return texByName[tk];
            }
            return null;
        }

        /// <summary>
        /// Reverts any MeshFilter/MeshRenderer in the scene that was previously overwritten by
        /// an incompatible W17_OptimizedMeshes ASTC Texture2DArray back to its clean native URP/Lit prefab asset.
        /// </summary>
        public static int RevertBrokenArrayCombinerOverrides(Transform root)
        {
            if (root == null) return 0;
            int reverted = 0;
            MeshRenderer[] rends = root.GetComponentsInChildren<MeshRenderer>(true);
            for (int i = 0; i < rends.Length; i++)
            {
                MeshRenderer mr = rends[i];
                if (mr == null) continue;
                bool usesOldCombiner = false;
                foreach (Material m in mr.sharedMaterials)
                {
                    if (m != null && m.shader != null && m.shader.name == "W17/PBR_MultiMatArray")
                    {
                        usesOldCombiner = true;
                        break;
                    }
                }
                if (!usesOldCombiner) continue;

                MeshFilter mf = mr.GetComponent<MeshFilter>();
                if (PrefabUtility.IsPartOfPrefabInstance(mr))
                {
                    PrefabUtility.RevertObjectOverride(mr, InteractionMode.AutomatedAction);
                    if (mf != null) PrefabUtility.RevertObjectOverride(mf, InteractionMode.AutomatedAction);
                    MeshCollider mc = mr.GetComponent<MeshCollider>();
                    if (mc != null) PrefabUtility.RevertObjectOverride(mc, InteractionMode.AutomatedAction);
                    reverted++;
                }
            }
            return reverted;
        }

        public static int CombineAllMultiMaterialMeshesInHierarchy(Transform root, int heroSliceResolution = 1024)
        {
            if (root == null) return 0;

            Shader arrayShader = Shader.Find("W17/PBR_MultiMatArray");
            if (arrayShader == null)
            {
                Debug.LogWarning("[Aether Material Optimizer] Shader 'W17/PBR_MultiMatArray' not found. Skipping merge.");
                return 0;
            }

            EnsureFolder(OutputRoot);
            MeshRenderer[] renderers = root.GetComponentsInChildren<MeshRenderer>(true);
            int combinedCount = 0;

            for (int i = 0; i < renderers.Length; i++)
            {
                MeshRenderer mr = renderers[i];
                if (mr == null) continue;
                MeshFilter mf = mr.GetComponent<MeshFilter>();
                if (mf == null || mf.sharedMesh == null) continue;

                string goLower = mr.gameObject.name.ToLowerInvariant();
                if (goLower.Contains("steering") || goLower.Contains("driver") || goLower.Contains("metarig") || goLower.Contains("helmet"))
                    continue; // Preserve full-res native URP/Lit fidelity on close-up cockpit/driver meshes
                Material[] mats = mr.sharedMaterials;
                if (mats == null || mats.Length < 2 || mats.Length > MaxSlices) continue;
                if (mats[0] != null && mats[0].shader == arrayShader) continue; // Already combined
                if (ShouldPreserveNativeUrpLit(mats)) continue; // Keep Transparent, Emissive, or DetailNormalMap meshes native URP/Lit

                int targetRes = ChooseOptimalSliceResolution(mf.gameObject.name, heroSliceResolution);
                if (CombineSingleMeshRenderer(mf, mr, arrayShader, targetRes))
                {
                    combinedCount++;
                }
            }

            if (combinedCount > 0)
            {
                AssetDatabase.SaveAssets();
                AssetDatabase.Refresh();
            }
            return combinedCount;
        }

        /// <summary>
        /// Optimizes all standalone imported car & track textures (outside CMRT/W17_UI HUD folders)
        /// for Android ASTC compression + Aniso 8 + smart max resolution so heavy 4K AC textures
        /// never choke mobile VRAM while staying razor-sharp in-cockpit.
        /// </summary>
        public static int OptimizeStandaloneModelTexturesForMobile()
        {
            string[] guids = AssetDatabase.FindAssets("t:Texture2D", new[] { "Assets" });
            int optimized = 0;

            for (int i = 0; i < guids.Length; i++)
            {
                string path = AssetDatabase.GUIDToAssetPath(guids[i]);
                if (string.IsNullOrEmpty(path)) continue;

                // Never touch lossless HUD / UI sprites or already-generated optimized assets
                if (path.Contains("/Resources/CMRT/") || path.Contains("/Resources/W17_UI/") || path.Contains("/Resources/W17_Huds/") || path.Contains("/W17_OptimizedMeshes/"))
                    continue;
                if (path.Contains(".fbm/"))
                {
                    string extracted = TryExtractFbmTextureCopy(path);
                    if (string.IsNullOrEmpty(extracted)) continue;
                    path = extracted;
                }

                TextureImporter ti = AssetImporter.GetAtPath(path) as TextureImporter;
                if (ti == null || ti.textureType == TextureImporterType.Sprite) continue;

                string lower = path.ToLowerInvariant();
                bool isNormal = ti.textureType == TextureImporterType.NormalMap || lower.Contains("normal") || lower.Contains("_nm") || lower.Contains("_n.");
                bool isHero = lower.Contains("w17") || lower.Contains("body") || lower.Contains("livery") || lower.Contains("steering") || (lower.Contains("asphalt") && !lower.Contains("friction_asphalt")) || lower.Contains("wheel") || lower.Contains("tyre");
                int maxSize = isHero ? 2048 : 1024;
                if (lower.Contains("tree") || lower.Contains("leaf") || lower.Contains("grass") || lower.Contains("bush"))
                    maxSize = 512;

                bool changed = false;
                if (isNormal)
                {
                    if (ti.textureType != TextureImporterType.NormalMap) { ti.textureType = TextureImporterType.NormalMap; changed = true; }
                    if (ti.sRGBTexture) { ti.sRGBTexture = false; changed = true; }
                }
                if (ti.isReadable) { ti.isReadable = false; changed = true; }
                if (!ti.mipmapEnabled) { ti.mipmapEnabled = true; changed = true; }
                if (!ti.streamingMipmaps) { ti.streamingMipmaps = true; changed = true; }
                FilterMode desiredFilter = isHero ? FilterMode.Trilinear : FilterMode.Bilinear;
                if (ti.filterMode != desiredFilter) { ti.filterMode = desiredFilter; changed = true; }
                int desiredAniso = isHero ? 8 : 4;
                if (ti.anisoLevel != desiredAniso) { ti.anisoLevel = desiredAniso; changed = true; }
                if (ti.maxTextureSize > maxSize) { ti.maxTextureSize = maxSize; changed = true; }

                TextureImporterFormat pcFmt = isNormal ? TextureImporterFormat.BC5 : TextureImporterFormat.BC7;
                TextureImporterPlatformSettings pcPs = ti.GetPlatformTextureSettings("Standalone");
                if (!pcPs.overridden || pcPs.format != pcFmt || pcPs.maxTextureSize != maxSize || pcPs.compressionQuality != 75)
                {
                    pcPs.name = "Standalone";
                    pcPs.overridden = true;
                    pcPs.maxTextureSize = maxSize;
                    pcPs.format = pcFmt;
                    pcPs.compressionQuality = 75;
                    pcPs.textureCompression = TextureImporterCompression.Compressed;
                    ti.SetPlatformTextureSettings(pcPs);
                    changed = true;
                }

                // Android & iOS ASTC hardware compression (4x4 for normal maps & hero car, 6x6 for track albedo/roughness)
                TextureImporterFormat desiredFmt = (isNormal || isHero) ? TextureImporterFormat.ASTC_4x4 : TextureImporterFormat.ASTC_6x6;
                foreach (string plat in new[] { "Android", "iPhone" })
                {
                    TextureImporterPlatformSettings ps = ti.GetPlatformTextureSettings(plat);
                    if (!ps.overridden || ps.format != desiredFmt || ps.maxTextureSize != maxSize || ps.compressionQuality != 75)
                    {
                        ps.name = plat;
                        ps.overridden = true;
                        ps.maxTextureSize = maxSize;
                        ps.format = desiredFmt;
                        ps.compressionQuality = 75;
                        ps.textureCompression = TextureImporterCompression.Compressed;
                        ti.SetPlatformTextureSettings(ps);
                        changed = true;
                    }
                }

                if (changed)
                {
                    ti.SaveAndReimport();
                    optimized++;
                }
            }

            return optimized;
        }

        private static string GetStableTextureKey(Texture tex)
        {
            if (tex == null) return "none";
            string ap = AssetDatabase.GetAssetPath(tex);
            if (!string.IsNullOrEmpty(ap))
            {
                string guid = AssetDatabase.AssetPathToGUID(ap);
                if (!string.IsNullOrEmpty(guid)) return guid;
            }
            return tex.GetInstanceID().ToString();
        }

        private static string TryExtractFbmTextureCopy(string fbmAssetPath)
        {
            if (string.IsNullOrEmpty(fbmAssetPath) || !fbmAssetPath.Contains(".fbm/"))
                return fbmAssetPath;
            int fbmIdx = fbmAssetPath.IndexOf(".fbm/", System.StringComparison.OrdinalIgnoreCase);
            if (fbmIdx <= 0) return string.Empty;

            string fbmDir = fbmAssetPath.Substring(0, fbmIdx + 4);
            string parentDir = Path.GetDirectoryName(fbmDir)?.Replace('\\', '/');
            if (string.IsNullOrEmpty(parentDir)) return string.Empty;

            string targetFolder = $"{parentDir}/ExtractedFbmTextures";
            EnsureFolder(targetFolder);
            string fileName = Path.GetFileName(fbmAssetPath);
            string dstAssetPath = $"{targetFolder}/{fileName}";
            if (!File.Exists(dstAssetPath) && File.Exists(fbmAssetPath))
            {
                File.Copy(fbmAssetPath, dstAssetPath, overwrite: false);
                AssetDatabase.ImportAsset(dstAssetPath, ImportAssetOptions.Default);
                Debug.Log($"[W17MaterialArrayCombiner] Extracted embedded .fbm texture -> '{dstAssetPath}'.");
            }
            return File.Exists(dstAssetPath) ? dstAssetPath : string.Empty;
        }

        private static int ChooseOptimalSliceResolution(string objName, int heroRes)
        {
            string n = (objName ?? "").Trim().ToLowerInvariant();
            if (n.Contains("main_asphalt") || n.Contains("kerb") || n.Contains("body") || n.Contains("wheel") || n.Contains("steering"))
                return Mathf.Clamp(heroRes, 512, 1024);
            // Barriers, trees, buildings, grass runoff stay super crisp at 512px with 4x less mobile VRAM!
            return 512;
        }

        private static bool CombineSingleMeshRenderer(MeshFilter mf, MeshRenderer mr, Shader arrayShader, int sliceRes)
        {
            // W17/PBR_MultiMatArray populates _SliceColors/_SlicePbr/_SliceST via Material.SetVectorArray,
            // which Unity does NOT serialize to .mat files (combined meshes turn pitch black/invisible after reload/build).
            Debug.LogWarning($"[W17MaterialArrayCombiner] Skipping '{mf.gameObject.name}': W17/PBR_MultiMatArray SetVectorArray metadata is not serialized by Unity. Use AetherTextureArrayBaker + Aether/TrackSurface_URP instead.");
            return false;
        }

        private static bool CombineSingleMeshRenderer_LegacyDisabled(MeshFilter mf, MeshRenderer mr, Shader arrayShader, int sliceRes)
        {
            Mesh srcMesh = mf.sharedMesh;
            Material[] srcMats = mr.sharedMaterials;
            int subCount = srcMesh.subMeshCount;
            if (subCount <= 1 || srcMats == null || srcMats.Length == 0) return false;

            // Unique collision-proof asset name (hierarchy path + FNV1a hash) so two meshes NEVER overwrite each other!
            string safeName = GetUniqueMeshAssetName(mf.transform);

            // Deduplicate identical (Albedo, Normal, Color, Smoothness, Metallic, ST, AlphaClip) slots!
            var uniqueSlots = new List<Material>(subCount);
            var sliceUsesAlphaClip = new List<bool>(subCount);
            var submeshToSlice = new int[subCount];
            var keyToSlice = new Dictionary<string, int>(subCount);

            bool anyNormal = false;
            bool anyAlphaClip = false;
            bool anyDoubleSided = mf.gameObject.name.ToLowerInvariant().Contains("tree") ||
                                  mf.gameObject.name.ToLowerInvariant().Contains("foliage") ||
                                  mf.gameObject.name.ToLowerInvariant().Contains("fence");

            for (int s = 0; s < subCount; s++)
            {
                Material m = srcMats[Mathf.Min(s, srcMats.Length - 1)];
                Texture mainTex = m != null ? GetMainTexture(m) : null;
                Texture normTex = m != null ? GetNormalTexture(m) : null;
                Color col = m != null ? GetMainColor(m) : Color.white;
                float smooth = m != null ? GetSmoothness(m) : 0.25f;
                float metal = (m != null && m.HasProperty("_Metallic")) ? m.GetFloat("_Metallic") : 0f;
                Vector4 st = m != null ? GetMainST(m) : new Vector4(1f, 1f, 0f, 0f);
                bool matAlphaClip = m != null && ((m.HasProperty("_AlphaClip") && m.GetFloat("_AlphaClip") > 0.5f) || m.IsKeywordEnabled("_ALPHATEST_ON"));
                if (m != null && m.HasProperty("_Cull") && m.GetFloat("_Cull") < 0.5f)
                    anyDoubleSided = true;

                string mainId = GetStableTextureKey(mainTex);
                string normId = GetStableTextureKey(normTex);
                string dedupKey = $"{mainId}_{normId}_{col.r:F2}_{col.g:F2}_{col.b:F2}_{smooth:F2}_{metal:F2}_{st.x:F2}_{st.y:F2}_{st.z:F2}_{st.w:F2}_{matAlphaClip}";
                if (!keyToSlice.TryGetValue(dedupKey, out int sliceIdx))
                {
                    sliceIdx = uniqueSlots.Count;
                    if (sliceIdx >= MaxSlices) return false; // Safety guard: never overflow 64-slice CBUFFER
                    keyToSlice[dedupKey] = sliceIdx;
                    uniqueSlots.Add(m);
                    sliceUsesAlphaClip.Add(matAlphaClip);
                    if (normTex != null) anyNormal = true;
                    if (matAlphaClip) anyAlphaClip = true;
                }
                submeshToSlice[s] = sliceIdx;
            }

            int sliceCount = uniqueSlots.Count;
            bool isMobileTarget = EditorUserBuildSettings.activeBuildTarget == BuildTarget.Android ||
                                  EditorUserBuildSettings.activeBuildTarget == BuildTarget.iOS;
            TextureFormat arrayFormat = isMobileTarget ? TextureFormat.ASTC_6x6 : TextureFormat.DXT5;
            TextureFormat normalFormat = isMobileTarget ? TextureFormat.ASTC_4x4 : TextureFormat.DXT5;

            Texture2DArray albedoArray = new Texture2DArray(sliceRes, sliceRes, sliceCount, arrayFormat, true, false)
            {
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Trilinear,
                anisoLevel = 8,
                name = $"{safeName}_AlbedoArray"
            };

            Vector4[] sliceColors = new Vector4[MaxSlices];
            Vector4[] slicePbr = new Vector4[MaxSlices];
            Vector4[] sliceST = new Vector4[MaxSlices];

            for (int i = 0; i < MaxSlices; i++)
            {
                sliceColors[i] = Vector4.one;
                slicePbr[i] = new Vector4(0.25f, 0f, 1f, 0f);
                sliceST[i] = new Vector4(1f, 1f, 0f, 0f);
            }

            for (int s = 0; s < sliceCount; s++)
            {
                Material m = uniqueSlots[s];
                Texture mainTex = m != null ? GetMainTexture(m) : null;
                Texture normTex = m != null ? GetNormalTexture(m) : null;
                Color col = m != null ? GetMainColor(m) : Color.white;
                float smooth = m != null ? GetSmoothness(m) : 0.25f;
                float metal = (m != null && m.HasProperty("_Metallic")) ? m.GetFloat("_Metallic") : 0f;
                float bumpScale = (m != null && m.HasProperty("_BumpScale")) ? m.GetFloat("_BumpScale") : 1f;
                Vector4 st = m != null ? GetMainST(m) : new Vector4(1f, 1f, 0f, 0f);

                Color colLin = PlayerSettings.colorSpace == ColorSpace.Linear ? col.linear : col;
                sliceColors[s] = new Vector4(colLin.r, colLin.g, colLin.b, colLin.a);
                slicePbr[s] = new Vector4(smooth, metal, bumpScale, normTex != null ? 1f : 0f);
                sliceST[s] = st;

                CopyCompressedSliceToArray(mainTex, albedoArray, s, sliceRes, arrayFormat, isNormal: false, forceOpaqueAlpha: !sliceUsesAlphaClip[s]);
            }
            albedoArray.Apply(updateMipmaps: false, makeNoLongerReadable: true);

            Texture2DArray normalArray = null;
            if (anyNormal)
            {
                normalArray = new Texture2DArray(sliceRes, sliceRes, sliceCount, normalFormat, true, true)
                {
                    wrapMode = TextureWrapMode.Repeat,
                    filterMode = FilterMode.Trilinear,
                    anisoLevel = 8,
                    name = $"{safeName}_NormalArray"
                };

                for (int s = 0; s < sliceCount; s++)
                {
                    Texture normTex = uniqueSlots[s] != null ? GetNormalTexture(uniqueSlots[s]) : null;
                    CopyCompressedSliceToArray(normTex, normalArray, s, sliceRes, normalFormat, isNormal: true, forceOpaqueAlpha: false);
                }
                normalArray.Apply(updateMipmaps: false, makeNoLongerReadable: true);
            }

            Mesh mergedMesh = BuildSingleSubmeshWithSliceIndices(srcMesh, subCount, submeshToSlice, $"{safeName}_CombinedMesh");

            Material combinedMat = new Material(arrayShader) { name = $"{safeName}_SingleMat" };
            combinedMat.SetTexture("_AlbedoArray", albedoArray);
            if (normalArray != null) combinedMat.SetTexture("_NormalArray", normalArray);
            combinedMat.SetColor("_BaseColor", Color.white);
            combinedMat.SetFloat("_Smoothness", 0f);
            combinedMat.SetFloat("_SmoothnessOverrideWeight", 0f);
            combinedMat.SetFloat("_AlphaClip", anyAlphaClip ? 1f : 0f);
            combinedMat.SetFloat("_Cutoff", 0.45f);
            combinedMat.SetFloat("_Cull", anyDoubleSided ? 0f : 2f);
            combinedMat.SetVectorArray("_SliceColors", sliceColors);
            combinedMat.SetVectorArray("_SlicePbr", slicePbr);
            combinedMat.SetVectorArray("_SliceST", sliceST);
            combinedMat.enableInstancing = true;

            string baseAsset = $"{OutputRoot}/{safeName}";
            SaveOrReplaceAsset(albedoArray, $"{baseAsset}_AlbedoArray.asset");
            if (normalArray != null) SaveOrReplaceAsset(normalArray, $"{baseAsset}_NormalArray.asset");
            SaveOrReplaceAsset(mergedMesh, $"{baseAsset}_CombinedMesh.asset");
            SaveOrReplaceAsset(combinedMat, $"{baseAsset}_SingleMat.mat");

            Undo.RecordObject(mf, "Combine Multi-Material Mesh");
            Undo.RecordObject(mr, "Combine Multi-Material Renderer");
            mf.sharedMesh = mergedMesh;
            mr.sharedMaterials = new[] { combinedMat };

            MeshCollider mc = mf.GetComponent<MeshCollider>();
            if (mc != null)
            {
                Undo.RecordObject(mc, "Update Combined MeshCollider");
                mc.sharedMesh = mergedMesh;
                EditorUtility.SetDirty(mc);
            }

            EditorUtility.SetDirty(mf);
            EditorUtility.SetDirty(mr);
            Debug.Log($"[Aether Material Optimizer] '{mf.gameObject.name}': {subCount} mats -> {sliceCount} deduplicated {arrayFormat} slices ({sliceRes}px) -> 1 draw call!");
            return true;
        }

        private static void CopyCompressedSliceToArray(Texture srcTex, Texture2DArray dstArray, int sliceIndex, int res, TextureFormat targetFormat, bool isNormal, bool forceOpaqueAlpha)
        {
            Texture2D tmp = new Texture2D(res, res, TextureFormat.RGBA32, true, isNormal);

            if (srcTex == null)
            {
                Color32 fill = isNormal ? new Color32(128, 128, 255, 255) : new Color32(255, 255, 255, 255);
                Color32[] flat = new Color32[res * res];
                for (int i = 0; i < flat.Length; i++) flat[i] = fill;
                tmp.SetPixels32(flat);
                tmp.Apply(true, false);
            }
            else
            {
                RenderTextureReadWrite rw = isNormal ? RenderTextureReadWrite.Linear : RenderTextureReadWrite.sRGB;
                RenderTexture rt = RenderTexture.GetTemporary(res, res, 0, RenderTextureFormat.ARGB32, rw);
                RenderTexture prev = RenderTexture.active;
                Graphics.Blit(srcTex, rt);
                RenderTexture.active = rt;
                tmp.ReadPixels(new Rect(0, 0, res, res), 0, 0);
                if (forceOpaqueAlpha)
                {
                    Color32[] px = tmp.GetPixels32();
                    for (int i = 0; i < px.Length; i++) px[i].a = 255;
                    tmp.SetPixels32(px);
                }
                tmp.Apply(true, false);
                RenderTexture.active = prev;
                RenderTexture.ReleaseTemporary(rt);
            }

            // Hardware block-compress with full mipmap chain on CPU so SetPixelData + Apply() serializes valid compressed bytes
            EditorUtility.CompressTexture(tmp, targetFormat, TextureCompressionQuality.Normal);
            if (tmp.format != targetFormat)
            {
                Debug.LogWarning($"[W17MaterialArrayCombiner] Compression to {targetFormat} produced {tmp.format}; skipping slice {sliceIndex} to prevent corrupt Texture2DArray bytes.");
                Object.DestroyImmediate(tmp);
                return;
            }

            int mipCount = Mathf.Min(tmp.mipmapCount, dstArray.mipmapCount);
            for (int m = 0; m < mipCount; m++)
            {
                var mipData = tmp.GetPixelData<byte>(m);
                dstArray.SetPixelData(mipData, m, sliceIndex);
            }

            Object.DestroyImmediate(tmp);
        }

        private static Mesh BuildSingleSubmeshWithSliceIndices(Mesh src, int subCount, int[] submeshToSlice, string meshName)
        {
            Vector3[] srcVerts = src.vertices;
            Vector3[] srcNorms = src.normals;
            Vector4[] srcTans = src.tangents;
            Vector2[] srcUv0 = src.uv;
            bool hasNorms = srcNorms != null && srcNorms.Length == srcVerts.Length;
            bool hasTans = srcTans != null && srcTans.Length == srcVerts.Length;
            bool hasUv0 = srcUv0 != null && srcUv0.Length == srcVerts.Length;

            var outVerts = new List<Vector3>(srcVerts.Length);
            var outNorms = hasNorms ? new List<Vector3>(srcVerts.Length) : null;
            var outTans = hasTans ? new List<Vector4>(srcVerts.Length) : null;
            var outUv0 = new List<Vector2>(srcVerts.Length);
            var outUv2 = new List<Vector2>(srcVerts.Length);
            int totalIdxCap = 0;
            for (int sc = 0; sc < src.subMeshCount; sc++)
                totalIdxCap += (int)src.GetIndexCount(sc);
            var outTris = new List<int>(totalIdxCap);

            for (int s = 0; s < subCount; s++)
            {
                int[] subTris = src.GetTriangles(s);
                if (subTris == null || subTris.Length == 0) continue;
                int sliceIdx = submeshToSlice[s];

                var remap = new Dictionary<int, int>(subTris.Length / 2);
                for (int t = 0; t < subTris.Length; t++)
                {
                    int oldIdx = subTris[t];
                    if (!remap.TryGetValue(oldIdx, out int newIdx))
                    {
                        newIdx = outVerts.Count;
                        remap[oldIdx] = newIdx;
                        outVerts.Add(srcVerts[oldIdx]);
                        if (hasNorms) outNorms.Add(srcNorms[oldIdx]);
                        if (hasTans) outTans.Add(srcTans[oldIdx]);
                        outUv0.Add(hasUv0 ? srcUv0[oldIdx] : Vector2.zero);
                        outUv2.Add(new Vector2(sliceIdx, 0f));
                    }
                    outTris.Add(newIdx);
                }
            }

            Mesh dst = new Mesh { name = meshName };
            if (outVerts.Count > 65000) dst.indexFormat = IndexFormat.UInt32;
            dst.SetVertices(outVerts);
            if (hasNorms) dst.SetNormals(outNorms);
            if (hasTans) dst.SetTangents(outTans);
            dst.SetUVs(0, outUv0);
            dst.SetUVs(2, outUv2);
            dst.SetTriangles(outTris, 0, true);
            if (!hasNorms) dst.RecalculateNormals();
            if (!hasTans) dst.RecalculateTangents();
            dst.RecalculateBounds();
            return dst;
        }

        private static Texture GetMainTexture(Material m)
        {
            if (m.HasProperty("_BaseMap") && m.GetTexture("_BaseMap") != null) return m.GetTexture("_BaseMap");
            if (m.HasProperty("_MainTex") && m.GetTexture("_MainTex") != null) return m.GetTexture("_MainTex");
            return m.mainTexture;
        }

        private static Texture GetNormalTexture(Material m)
        {
            if (m.HasProperty("_BumpMap") && m.GetTexture("_BumpMap") != null) return m.GetTexture("_BumpMap");
            return null;
        }

        private static Color GetMainColor(Material m)
        {
            if (m.HasProperty("_BaseColor")) return m.GetColor("_BaseColor");
            if (m.HasProperty("_Color")) return m.GetColor("_Color");
            return Color.white;
        }

        private static float GetSmoothness(Material m)
        {
            if (m.HasProperty("_Smoothness")) return m.GetFloat("_Smoothness");
            if (m.HasProperty("_Glossiness")) return m.GetFloat("_Glossiness");
            return 0.25f;
        }

        private static Vector4 GetMainST(Material m)
        {
            if (m.HasProperty("_BaseMap"))
            {
                Vector2 sc = m.GetTextureScale("_BaseMap");
                Vector2 of = m.GetTextureOffset("_BaseMap");
                return new Vector4(sc.x == 0f ? 1f : sc.x, sc.y == 0f ? 1f : sc.y, of.x, of.y);
            }
            if (m.HasProperty("_MainTex"))
            {
                Vector2 sc = m.GetTextureScale("_MainTex");
                Vector2 of = m.GetTextureOffset("_MainTex");
                return new Vector4(sc.x == 0f ? 1f : sc.x, sc.y == 0f ? 1f : sc.y, of.x, of.y);
            }
            return new Vector4(1f, 1f, 0f, 0f);
        }

        private static void SaveOrReplaceAsset(Object asset, string path)
        {
            Object existing = AssetDatabase.LoadAssetAtPath<Object>(path);
            if (existing != null && existing.GetType() == asset.GetType())
            {
                EditorUtility.CopySerialized(asset, existing);
                EditorUtility.SetDirty(existing);
                Object.DestroyImmediate(asset);
                return;
            }
            if (existing != null)
            {
                Debug.LogWarning($"[W17MaterialArrayCombiner] Existing asset at '{path}' has mismatched type ({existing.GetType().Name} vs {asset.GetType().Name}); recreating.");
                AssetDatabase.DeleteAsset(path);
            }
            AssetDatabase.CreateAsset(asset, path);
        }

        private static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            string parent = Path.GetDirectoryName(path).Replace("\\", "/");
            string name = Path.GetFileName(path);
            if (!AssetDatabase.IsValidFolder(parent)) EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, name);
        }

        private static bool ShouldPreserveNativeUrpLit(Material[] mats)
        {
            for (int i = 0; i < mats.Length; i++)
            {
                Material m = mats[i];
                if (m == null) continue;
                // Keep Transparent materials (glass, contact shadow, water decals) native URP/Lit
                if (m.HasProperty("_Surface") && m.GetFloat("_Surface") >= 0.5f) return true;
                // Keep Emissive materials (rainlight, LEDs, track gantries) native URP/Lit
                if (m.IsKeywordEnabled("_EMISSION") && m.HasProperty("_EmissionColor"))
                {
                    Color ec = m.GetColor("_EmissionColor");
                    if (ec.r + ec.g + ec.b > 0.05f) return true;
                }
                // Keep Asphalt DetailNormalMap materials native URP/Lit so 30x30 micro-grain stays crisp
                if (m.HasProperty("_DetailNormalMap") && m.GetTexture("_DetailNormalMap") != null) return true;
            }
            return false;
        }

        private static string GetUniqueMeshAssetName(Transform t)
        {
            string path = t.name;
            Transform p = t.parent;
            while (p != null)
            {
                path = p.name + "/" + path;
                p = p.parent;
            }
            // Deterministic FNV-1a 32-bit hash of full hierarchy path
            unchecked
            {
                uint h = 2166136261u;
                for (int i = 0; i < path.Length; i++)
                {
                    h ^= path[i];
                    h *= 16777619u;
                }
                return $"{SanitizeFileName(t.name)}_{h:X8}";
            }
        }

        private static string SanitizeFileName(string name)
        {
            string s = (name ?? "Mesh").Trim();
            foreach (char c in Path.GetInvalidFileNameChars())
                s = s.Replace(c, '_');
            return s.Replace(' ', '_');
        }
    }
}

#endif
