#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;

namespace Aether.EditorTools
{
    /// <summary>
    /// Cross-Platform Mint 3 / Kunos Texture2DArray Baker for Unity 6 URP.
    /// Permanently solves the Windows DX12 vs. Mobile ASTC black-texture problem:
    /// - Queries SystemInfo.IsFormatSupported at bake time: uses RGBA32/BC7-safe linear/sRGB formats
    ///   in Windows/macOS Editor & Standalone builds, and ASTC 4x4/6x6 when targeting Android/iOS!
    /// - Collapses multi-submesh track meshes (main_asphalt, kerbs, friction_asphalt, buildings_visuals)
    ///   into 1 singular draw call using Aether/TrackSurface_URP with per-slice UV tiling, PBR, and asphalt flags.
    /// </summary>
    public static class AetherTextureArrayBaker
    {
        private const string OutputRoot = "Assets/Aether_BakedArrays";
        private const int MaxSlices = 64;

        public static int BakeTrackMultiMaterialMeshes(Transform trackRoot, int sliceResolution = 1024)
        {
            if (trackRoot == null) return 0;

            Shader trackShader = Shader.Find("Aether/TrackSurface_URP");
            if (trackShader == null)
            {
                Debug.LogWarning("[AetherTextureArrayBaker] Shader 'Aether/TrackSurface_URP' not found.");
                return 0;
            }

            string trackPrefix = SanitizeFileName(trackRoot.gameObject.name);
            if (string.IsNullOrEmpty(trackPrefix)) trackPrefix = "Track";
            string sceneKey = ComputeSceneNamespaceKey(trackRoot.gameObject.scene);
            string trackOutputDir = $"{OutputRoot}/{trackPrefix}_{sceneKey}";
            EnsureFolder(OutputRoot);
            EnsureFolder(trackOutputDir);
            int bakedCount = 0;

            MeshRenderer[] renderers = trackRoot.GetComponentsInChildren<MeshRenderer>(true);
            for (int rIdx = 0; rIdx < renderers.Length; rIdx++)
            {
                MeshRenderer mr = renderers[rIdx];
                if (mr == null) continue;
                string objLower = mr.gameObject.name.ToLowerInvariant();
                // Foliage stays on Aether/Foliage_URP (double-sided Alpha-to-Coverage)
                if (objLower.Contains("tree") || objLower.Contains("foliage") || objLower.Contains("bush") ||
                    objLower.Contains("glass") || objLower.Contains("fence") || objLower.Contains("pitgebouw"))
                    continue;

                Material[] mats = mr.sharedMaterials;
                if (mats == null || mats.Length < 2 || mats.Length > MaxSlices)
                    continue;
                if (mats[0] != null && mats[0].shader == trackShader)
                    continue;
                if (ShouldPreserveNativeMaterials(mats))
                    continue;

                MeshFilter mf = mr.GetComponent<MeshFilter>();
                if (mf == null || mf.sharedMesh == null) continue;
                Mesh srcMesh = mf.sharedMesh;
                if (!srcMesh.isReadable || srcMesh.subMeshCount < 2 || srcMesh.vertexCount == 0) continue;

                if (BakeSingleMeshRenderer(trackRoot, trackOutputDir, mr, mf, srcMesh, mats, trackShader, sliceResolution))
                {
                    bakedCount++;
                }
            }

            if (bakedCount > 0)
            {
                AssetDatabase.SaveAssets();
                AssetDatabase.Refresh();
            }
            return bakedCount;
        }

        private static bool BakeSingleMeshRenderer(
            Transform trackRoot,
            string trackOutputDir,
            MeshRenderer mr,
            MeshFilter mf,
            Mesh srcMesh,
            Material[] mats,
            Shader trackShader,
            int resolution)
        {
            int sliceCount = Mathf.Min(mats.Length, srcMesh.subMeshCount, MaxSlices);
            string safeName = SanitizeFileName(mr.gameObject.name);
            string pathHash = ComputeStableHash8(GetRelativePath(trackRoot, mr.transform));
            string assetBase = $"{trackOutputDir}/{safeName}_{pathHash}";
            string albedoPath = $"{assetBase}_AlbedoArray.asset";
            string normalPath = $"{assetBase}_NormalArray.asset";
            string matPath = $"{assetBase}_AetherTrackMat.mat";
            string meshPath = $"{assetBase}_CollapsedMesh.asset";

            // Always build pixel data in uncompressed RGBA32 first (calling SetPixels32 directly on ASTC throws/corrupts!).
            TextureFormat targetAlbedoFmt = TextureFormat.RGBA32;
            TextureFormat targetNormalFmt = TextureFormat.RGBA32;
            bool wantAstcCompress =
                EditorUserBuildSettings.activeBuildTarget == BuildTarget.Android ||
                EditorUserBuildSettings.activeBuildTarget == BuildTarget.iOS;
            if (wantAstcCompress)
            {
                bool okAlbedo = SystemInfo.IsFormatSupported(GraphicsFormat.RGBA_ASTC6X6_SRGB, GraphicsFormatUsage.Sample);
                bool okNormal = SystemInfo.IsFormatSupported(GraphicsFormat.RGBA_ASTC4X4_UNorm, GraphicsFormatUsage.Sample);
                if (!okAlbedo || !okNormal)
                {
                    Debug.LogWarning($"[AetherTextureArrayBaker] Skipping '{mr.gameObject.name}': Editor host GPU does not support ASTC sampling ({okAlbedo}/{okNormal}); refusing to silently bake uncompressed RGBA32 arrays (~682 MiB per pair). Bake on an ASTC-capable host or keep TextureImporter per-platform overrides.");
                    return false;
                }
                targetAlbedoFmt = TextureFormat.ASTC_6x6;
                targetNormalFmt = TextureFormat.ASTC_4x4;
            }

            Texture2DArray albedoArr = new Texture2DArray(resolution, resolution, sliceCount, TextureFormat.RGBA32, true, false)
            {
                filterMode = FilterMode.Trilinear,
                anisoLevel = 8,
                wrapMode = TextureWrapMode.Repeat
            };
            Texture2DArray normalArr = new Texture2DArray(resolution, resolution, sliceCount, TextureFormat.RGBA32, true, true)
            {
                filterMode = FilterMode.Trilinear,
                anisoLevel = 4,
                wrapMode = TextureWrapMode.Repeat
            };

            Vector4[] sliceColors = new Vector4[MaxSlices];
            Vector4[] slicePbr = new Vector4[MaxSlices];
            Vector4[] sliceST = new Vector4[MaxSlices];
            Vector4[] sliceFlags = new Vector4[MaxSlices];

            RenderTexture rtColor = new RenderTexture(resolution, resolution, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            RenderTexture rtLinear = new RenderTexture(resolution, resolution, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
            Texture2D scratchColor = new Texture2D(resolution, resolution, TextureFormat.RGBA32, true, false);
            Texture2D scratchLinear = new Texture2D(resolution, resolution, TextureFormat.RGBA32, true, true);
            Texture2D flatNormal = CreateFlatNormalTexture();

            try
            {
                for (int i = 0; i < sliceCount; i++)
                {
                    Material m = mats[i];
                    Texture albedoTex = m != null ? (m.HasProperty("_BaseMap") ? m.GetTexture("_BaseMap") : m.mainTexture) : null;
                    Texture normalTex = m != null && m.HasProperty("_BumpMap") ? m.GetTexture("_BumpMap") : null;

                    Color col = m != null && m.HasProperty("_BaseColor") ? m.GetColor("_BaseColor") : Color.white;
                    // Guard against accidentally-black untextured material tints
                    if (col.r + col.g + col.b < 0.01f && albedoTex != null) col = Color.white;

                    BlitToTexture2D(albedoTex != null ? albedoTex : Texture2D.whiteTexture, rtColor, scratchColor);
                    Color32[] px = scratchColor.GetPixels32();
                    for (int p = 0; p < px.Length; p++)
                    {
                        px[p].r = (byte)Mathf.Clamp(Mathf.RoundToInt(px[p].r * col.r), 0, 255);
                        px[p].g = (byte)Mathf.Clamp(Mathf.RoundToInt(px[p].g * col.g), 0, 255);
                        px[p].b = (byte)Mathf.Clamp(Mathf.RoundToInt(px[p].b * col.b), 0, 255);
                    }
                    albedoArr.SetPixels32(px, i);

                    BlitToTexture2D(normalTex != null ? normalTex : flatNormal, rtLinear, scratchLinear);
                    normalArr.SetPixels32(scratchLinear.GetPixels32(), i);
                    float smooth = m != null && m.HasProperty("_Smoothness") ? m.GetFloat("_Smoothness") : 0.22f;
                    float metal = m != null && m.HasProperty("_Metallic") ? m.GetFloat("_Metallic") : 0.0f;
                    float bumpScale = m != null && m.HasProperty("_BumpScale") ? m.GetFloat("_BumpScale") : 1.0f;
                    Vector2 tiling = m != null && m.HasProperty("_BaseMap") ? m.GetTextureScale("_BaseMap") : Vector2.one;
                    Vector2 offset = m != null && m.HasProperty("_BaseMap") ? m.GetTextureOffset("_BaseMap") : Vector2.zero;

                    string mn = m != null ? m.name.ToLowerInvariant() : "";
                    bool isAsphalt = (mn.Contains("asphalt") || mn.Contains("road") || mn.Contains("tarmac")) &&
                                     !mn.Contains("friction_asphalt") && !mn.Contains("grass") &&
                                     !mn.Contains("barrier") && !mn.Contains("wall") && !mn.Contains("gravel");
                    bool isKerb = mn.Contains("kerb") || mn.Contains("curb");

                    sliceColors[i] = new Vector4(col.r, col.g, col.b, col.a);
                    slicePbr[i] = new Vector4(smooth, metal, bumpScale, normalTex != null ? 1f : 0f);
                    sliceST[i] = new Vector4(tiling.x, tiling.y, offset.x, offset.y);
                    sliceFlags[i] = new Vector4(isAsphalt ? 1f : 0f, isKerb ? 1f : 0f, 0f, 0f);
                }

                albedoArr.Apply(updateMipmaps: true, makeNoLongerReadable: false);
                normalArr.Apply(updateMipmaps: true, makeNoLongerReadable: false);
                albedoArr = TryCompressArraySlices(albedoArr, targetAlbedoFmt, linear: false, aniso: 8);
                normalArr = TryCompressArraySlices(normalArr, targetNormalFmt, linear: true, aniso: 4);
                if (albedoArr.format == TextureFormat.RGBA32) albedoArr.Apply(updateMipmaps: false, makeNoLongerReadable: true);
                if (normalArr.format == TextureFormat.RGBA32) normalArr.Apply(updateMipmaps: false, makeNoLongerReadable: true);
            }
            finally
            {
                RenderTexture.active = null;
                rtColor.Release(); UnityEngine.Object.DestroyImmediate(rtColor);
                rtLinear.Release(); UnityEngine.Object.DestroyImmediate(rtLinear);
                UnityEngine.Object.DestroyImmediate(scratchColor);
                UnityEngine.Object.DestroyImmediate(scratchLinear);
                UnityEngine.Object.DestroyImmediate(flatNormal);
            }

            // Collapse all submeshes first and verify geometry before creating/saving array assets
            Mesh collapsed = CollapseMeshWithSliceMetadata(srcMesh, sliceCount, sliceST, slicePbr, sliceFlags);
            if (collapsed.vertexCount == 0 || collapsed.GetIndexCount(0) < 3)
            {
                UnityEngine.Object.DestroyImmediate(collapsed);
                UnityEngine.Object.DestroyImmediate(albedoArr);
                UnityEngine.Object.DestroyImmediate(normalArr);
                return false;
            }

            CreateOrReplaceAsset(albedoArr, albedoPath);
            CreateOrReplaceAsset(normalArr, normalPath);
            CreateOrReplaceAsset(collapsed, meshPath);

            Material bakedMat = new Material(trackShader)
            {
                name = $"{safeName}_{pathHash}_AetherTrackMat",
                enableInstancing = true
            };
            bakedMat.SetColor("_BaseColor", Color.white);
            bakedMat.SetTexture("_AlbedoArray", AssetDatabase.LoadAssetAtPath<Texture2DArray>(albedoPath));
            bakedMat.SetTexture("_NormalArray", AssetDatabase.LoadAssetAtPath<Texture2DArray>(normalPath));
            CreateOrReplaceAsset(bakedMat, matPath);

            Mesh collapsedMeshAsset = AssetDatabase.LoadAssetAtPath<Mesh>(meshPath);
            Undo.RecordObject(mf, "Assign Collapsed Aether Track Mesh");
            Undo.RecordObject(mr, "Assign Aether Texture2DArray Material");
            mf.sharedMesh = collapsedMeshAsset;
            mr.sharedMaterials = new[] { AssetDatabase.LoadAssetAtPath<Material>(matPath) };
            MeshCollider mc = mf.GetComponent<MeshCollider>();
            if (mc != null && collapsedMeshAsset != null)
            {
                Undo.RecordObject(mc, "Update Collapsed Aether Track MeshCollider");
                mc.sharedMesh = collapsedMeshAsset;
                EditorUtility.SetDirty(mc);
            }
            // NEVER set BatchingStatic on large UInt32 meshes
            StaticEditorFlags flags = GameObjectUtility.GetStaticEditorFlags(mr.gameObject);
            if ((flags & StaticEditorFlags.BatchingStatic) != 0 || (flags & StaticEditorFlags.OccludeeStatic) == 0)
            {
                Undo.RecordObject(mr.gameObject, "Update StaticEditorFlags");
                GameObjectUtility.SetStaticEditorFlags(mr.gameObject, (flags & ~StaticEditorFlags.BatchingStatic) | StaticEditorFlags.OccludeeStatic);
            }
            EditorUtility.SetDirty(mf);
            EditorUtility.SetDirty(mr);
            return true;
        }

        private static bool ShouldPreserveNativeMaterials(Material[] mats)
        {
            for (int i = 0; i < mats.Length; i++)
            {
                Material m = mats[i];
                if (m == null) return true;
                if (m.HasProperty("_Surface") && m.GetFloat("_Surface") >= 0.5f) return true;
                if ((m.HasProperty("_AlphaClip") && m.GetFloat("_AlphaClip") >= 0.5f) || m.IsKeywordEnabled("_ALPHATEST_ON")) return true;
                if (m.HasProperty("_Cull") && m.GetFloat("_Cull") < 0.5f) return true;
                if (m.HasProperty("_Metallic") && m.GetFloat("_Metallic") > 0.25f) return true;
                if (m.IsKeywordEnabled("_EMISSION") && m.HasProperty("_EmissionColor"))
                {
                    Color ec = m.GetColor("_EmissionColor");
                    if (ec.r + ec.g + ec.b > 0.05f) return true;
                }
                string mn = m.name.ToLowerInvariant();
                if (mn.Contains("glass") || mn.Contains("window") || mn.Contains("mirror") ||
                    mn.Contains("fence") || mn.Contains("tree") || mn.Contains("leaf") ||
                    mn.Contains("foliage") || mn.Contains("light") || mn.Contains("lamp") ||
                    mn.Contains("led") || mn.Contains("sign") || mn.Contains("pitgebouw"))
                    return true;
            }
            return false;
        }

        private static string GetRelativePath(Transform root, Transform node)
        {
            if (node == null) return string.Empty;
            string path = node.name;
            Transform cur = node.parent;
            while (cur != null && cur != root)
            {
                path = cur.name + "/" + path;
                cur = cur.parent;
            }
            return path;
        }

        private static string ComputeStableHash8(string text)
        {
            unchecked
            {
                uint hash = 2166136261u;
                for (int i = 0; i < text.Length; i++)
                {
                    hash ^= text[i];
                    hash *= 16777619u;
                }
                return hash.ToString("x8");
            }
        }

        private static Mesh CollapseMeshWithSliceMetadata(
            Mesh src,
            int sliceCount,
            Vector4[] sliceST,
            Vector4[] slicePbr,
            Vector4[] sliceFlags)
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
            var outUv1 = new List<Vector2>(srcVerts.Length);
            var outUv2 = new List<Vector2>(srcVerts.Length);
            int estimatedIndices = 0;
            for (int sm = 0; sm < sliceCount; sm++)
                estimatedIndices += (int)src.GetIndexCount(sm);
            var outTris = new List<int>(estimatedIndices);

            var remap = new Dictionary<int, int>(1024);

            for (int sm = 0; sm < sliceCount; sm++)
            {
                remap.Clear();
                Vector4 st = sliceST[sm];
                Vector2 uv1Val = new Vector2(sm, slicePbr[sm].x);
                Vector2 uv2Val = new Vector2(sliceFlags[sm].x, slicePbr[sm].w);
                int[] tris = src.GetTriangles(sm);

                for (int t = 0; t < tris.Length; t++)
                {
                    int oldIdx = tris[t];
                    if (!remap.TryGetValue(oldIdx, out int newIdx))
                    {
                        newIdx = outVerts.Count;
                        remap[oldIdx] = newIdx;
                        outVerts.Add(srcVerts[oldIdx]);
                        if (hasNorms) outNorms.Add(srcNorms[oldIdx]);
                        if (hasTans) outTans.Add(srcTans[oldIdx]);
                        Vector2 rawUv = hasUv0 ? srcUv0[oldIdx] : Vector2.zero;
                        outUv0.Add(new Vector2(rawUv.x * st.x + st.z, rawUv.y * st.y + st.w));
                        outUv1.Add(uv1Val);
                        outUv2.Add(uv2Val);
                    }
                    outTris.Add(newIdx);
                }
            }

            Mesh m = new Mesh { name = src.name + "_Aether1Draw" };
            if (outVerts.Count > 65535) m.indexFormat = IndexFormat.UInt32;
            m.SetVertices(outVerts);
            if (hasNorms) m.SetNormals(outNorms); else m.RecalculateNormals();
            if (hasTans) m.SetTangents(outTans); else m.RecalculateTangents();
            m.SetUVs(0, outUv0);
            m.SetUVs(1, outUv1);
            m.SetUVs(2, outUv2);
            m.SetTriangles(outTris, 0);
            m.RecalculateBounds();
            m.Optimize();
            return m;
        }

        private static void BlitToTexture2D(Texture src, RenderTexture rt, Texture2D dst)
        {
            Graphics.Blit(src, rt);
            RenderTexture.active = rt;
            dst.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0, false);
            dst.Apply(false, false);
        }

        private static Texture2DArray TryCompressArraySlices(Texture2DArray srcArr, TextureFormat targetFmt, bool linear, int aniso)
        {
            if (targetFmt == TextureFormat.RGBA32 || srcArr == null)
                return srcArr;

            if ((SystemInfo.copyTextureSupport & CopyTextureSupport.Copy3D) == 0 &&
                (SystemInfo.copyTextureSupport & CopyTextureSupport.Basic) == 0)
            {
                Debug.LogWarning($"[AetherTextureArrayBaker] CopyTexture unavailable; keeping RGBA32 instead of {targetFmt}.");
                return srcArr;
            }

            int w = srcArr.width;
            int h = srcArr.height;
            int slices = srcArr.depth;
            Texture2DArray compressedArr = new Texture2DArray(w, h, slices, targetFmt, true, linear)
            {
                filterMode = srcArr.filterMode,
                anisoLevel = aniso,
                wrapMode = srcArr.wrapMode
            };
            Texture2D tmp = new Texture2D(w, h, TextureFormat.RGBA32, true, linear);
            try
            {
                for (int s = 0; s < slices; s++)
                {
                    tmp.SetPixels32(srcArr.GetPixels32(s));
                    tmp.Apply(updateMipmaps: true, makeNoLongerReadable: false);
                    EditorUtility.CompressTexture(tmp, targetFmt, TextureCompressionQuality.Normal);
                    if (tmp.format != targetFmt)
                    {
                        Debug.LogWarning($"[AetherTextureArrayBaker] Editor failed to compress slice {s} to {targetFmt} (got {tmp.format}); keeping RGBA32.");
                        UnityEngine.Object.DestroyImmediate(compressedArr);
                        return srcArr;
                    }
                    int mips = Mathf.Min(tmp.mipmapCount, compressedArr.mipmapCount);
                    for (int m = 0; m < mips; m++)
                        Graphics.CopyTexture(tmp, 0, m, compressedArr, s, m);
                }
                UnityEngine.Object.DestroyImmediate(srcArr);
                return compressedArr;
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[AetherTextureArrayBaker] Slice compression to {targetFmt} failed ({ex.Message}); keeping RGBA32.");
                UnityEngine.Object.DestroyImmediate(compressedArr);
                return srcArr;
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(tmp);
            }
        }

        private static Texture2D CreateFlatNormalTexture()
        {
            Texture2D t = new Texture2D(4, 4, TextureFormat.RGBA32, false, true);
            Color32 flat = new Color32(128, 128, 255, 255);
            Color32[] px = new Color32[16];
            for (int i = 0; i < 16; i++) px[i] = flat;
            t.SetPixels32(px);
            t.Apply(false, false);
            return t;
        }

        private static void CreateOrReplaceAsset(UnityEngine.Object asset, string path)
        {
            UnityEngine.Object existing = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(path);
            if (existing != null && existing.GetType() == asset.GetType())
            {
                EditorUtility.CopySerialized(asset, existing);
                EditorUtility.SetDirty(existing);
                UnityEngine.Object.DestroyImmediate(asset);
                return;
            }
            if (existing != null)
            {
                Debug.LogWarning($"[AetherTextureArrayBaker] Existing asset at '{path}' has mismatched type ({existing.GetType().Name} vs {asset.GetType().Name}); recreating.");
                AssetDatabase.DeleteAsset(path);
            }
            AssetDatabase.CreateAsset(asset, path);
        }

        private static string ComputeSceneNamespaceKey(UnityEngine.SceneManagement.Scene scene)
        {
            string scenePath = scene.IsValid() ? scene.path : string.Empty;
            string guid = !string.IsNullOrEmpty(scenePath) ? AssetDatabase.AssetPathToGUID(scenePath) : string.Empty;
            string basis = !string.IsNullOrEmpty(guid) ? guid : (scene.IsValid() && !string.IsNullOrEmpty(scene.name) ? scene.name : "UnsavedScene");
            return ComputeStableHash8(basis);
        }

        private static string SanitizeFileName(string name)
        {
            foreach (char c in Path.GetInvalidFileNameChars())
                name = name.Replace(c, '_');
            return name.Trim();
        }

        private static void EnsureFolder(string assetPath)
        {
            string[] parts = assetPath.Split('/');
            string cur = parts[0];
            for (int i = 1; i < parts.Length; i++)
            {
                string next = $"{cur}/{parts[i]}";
                if (!AssetDatabase.IsValidFolder(next))
                    AssetDatabase.CreateFolder(cur, parts[i]);
                cur = next;
            }
        }
    }
}
#endif
