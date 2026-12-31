#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.AssetImporters;
using UnityEngine;
using UnityEngine.Rendering;
using Aether.Pipeline;

namespace Aether.EditorTools
{
    [Serializable]
    public class AetherMaterialManifestEntry
    {
        public string name;
        public string surfaceType;
        public bool doubleSided;
        public float metallic;
        public float smoothness;
        public float emissionR;
        public float emissionG;
        public float emissionB;
        public float emissionStrength;
        public string albedoPng;
        public string normalPng;
        public string metallicSmoothnessPng;
        public string detailNormalPng;
    }

    [Serializable]
    public class AetherModelManifest
    {
        public string format;
        public int version;
        public string assetName;
        public string assetType;
        public string texturesSubfolder;
        public AetherMaterialManifestEntry[] materials;
    }

    /// <summary>
    /// Native Unity 6 ScriptedImporter for Project Aether's proprietary AEMC v1 binary containers
    /// (.aethercar and .aethertrack) exported by Aether Studio for Blender 5.3.
    ///
    /// Eliminates FBX axis/rotation bugs, .fbm infinite import loops, and read-only embedded materials.
    /// Imports exact Unity Left-Handed Y-Up coordinates, outward normals, tangents, UInt32 large-mesh
    /// indices, exact wheel/aero/steering pivots, and auto-binds editable URP/Lit materials.
    /// </summary>
    [ScriptedImporter(3, new[] { "aethercar", "aethertrack" })]
    public sealed class AetherModelScriptedImporter : ScriptedImporter
    {
        private const string Magic = "AEMC";
        private const string MagicV3 = "ETH3";

        public static string SanitizeAssetName(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return "Aether_Mat";
            var sb = new StringBuilder(raw.Length);
            for (int i = 0; i < raw.Length; i++)
            {
                char c = raw[i];
                if (char.IsLetterOrDigit(c) || c == '_' || c == '-')
                    sb.Append(c);
                else
                    sb.Append('_');
            }
            string res = sb.ToString().Trim('_');
            return string.IsNullOrEmpty(res) ? "Aether_Mat" : res;
        }

        public static AetherModelManifest ReadManifestFromFile(string diskPath)
        {
            if (string.IsNullOrEmpty(diskPath) || !File.Exists(diskPath))
                return null;

            using (var fs = new FileStream(diskPath, FileMode.Open, FileAccess.Read, FileShare.Read))
            using (var br = new BinaryReader(fs, Encoding.UTF8))
            {
                if (fs.Length < 12) return null;
                string magic = Encoding.ASCII.GetString(br.ReadBytes(4));
                if (magic != Magic) return null;

                ushort version = br.ReadUInt16();
                ushort assetType = br.ReadUInt16();
                uint manifestLen = br.ReadUInt32();
                if (version == 0 || manifestLen == 0 || fs.Position + manifestLen > fs.Length)
                    return null;

                byte[] jsonBytes = br.ReadBytes((int)manifestLen);
                string json = Encoding.UTF8.GetString(jsonBytes);
                return JsonUtility.FromJson<AetherModelManifest>(json);
            }
        }

        public override void OnImportAsset(AssetImportContext ctx)
        {
            string fullPath = Path.GetFullPath(ctx.assetPath);
            if (!File.Exists(fullPath))
            {
                ctx.LogImportError($"[AetherModelImporter] File not found: {ctx.assetPath}");
                return;
            }

            // Detect Aether Engine v3 binary package ("ETH3") vs legacy Blender AEMC ("AEMC")
            string headerMagic = null;
            using (var probe = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                if (probe.Length >= 4)
                {
                    byte[] magicBytes = new byte[4];
                    if (probe.Read(magicBytes, 0, 4) == 4)
                        headerMagic = Encoding.ASCII.GetString(magicBytes);
                }
            }

            if (headerMagic == MagicV3)
            {
                AetherCompiledAssetManifest compiled = ScriptableObject.CreateInstance<AetherCompiledAssetManifest>();
                if (!AetherBinaryAssetFormat.TryReadPackage(fullPath, compiled))
                {
                    UnityEngine.Object.DestroyImmediate(compiled);
                    ctx.LogImportError($"[AetherModelImporter] Failed to parse ETH3 v3 package: {ctx.assetPath}");
                    return;
                }

                compiled.name = string.IsNullOrEmpty(compiled.assetName)
                    ? Path.GetFileNameWithoutExtension(ctx.assetPath)
                    : compiled.assetName;
                ctx.AddObjectToAsset("main", compiled);
                ctx.SetMainObject(compiled);
                return;
            }

            string assetDir = Path.GetDirectoryName(ctx.assetPath)?.Replace('\\', '/') ?? "Assets";
            string materialsDir = $"{assetDir}/Materials";

            using (var fs = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.Read))
            using (var br = new BinaryReader(fs, Encoding.UTF8))
            {
                if (fs.Length < 16)
                {
                    ctx.LogImportError($"[AetherModelImporter] Truncated AEMC container: {ctx.assetPath}");
                    return;
                }

                string magic = Encoding.ASCII.GetString(br.ReadBytes(4));
                if (magic != Magic)
                {
                    ctx.LogImportError($"[AetherModelImporter] Invalid magic '{magic}' in {ctx.assetPath}. Expected '{Magic}' or '{MagicV3}'.");
                    return;
                }

                ushort version = br.ReadUInt16();
                ushort assetType = br.ReadUInt16(); // 0 = Car, 1 = Track
                uint manifestLen = br.ReadUInt32();
                if (version == 0 || manifestLen == 0 || (long)manifestLen > fs.Length - fs.Position)
                {
                    ctx.LogImportError($"[AetherModelImporter] Invalid manifest header in {ctx.assetPath}.");
                    return;
                }
                string manifestJson = Encoding.UTF8.GetString(br.ReadBytes((int)manifestLen));
                AetherModelManifest manifest = JsonUtility.FromJson<AetherModelManifest>(manifestJson);
                if (manifest == null)
                {
                    ctx.LogImportError($"[AetherModelImporter] Failed to parse embedded JSON manifest in {ctx.assetPath}.");
                    return;
                }

                // Resolve materials: prefer external editable .mat created by Step 0, else build URP/Lit fallback
                int matCount = manifest.materials != null ? manifest.materials.Length : 0;
                Material[] resolvedMaterials = new Material[Mathf.Max(1, matCount)];
                Shader urpLit = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");

                string texDir = string.IsNullOrEmpty(manifest.texturesSubfolder)
                    ? assetDir
                    : $"{assetDir}/{manifest.texturesSubfolder}";

                for (int i = 0; i < matCount; i++)
                {
                    AetherMaterialManifestEntry entry = manifest.materials[i];
                    string safeName = SanitizeAssetName(entry?.name ?? $"Mat_{i}");
                    string extMatPath = $"{materialsDir}/{safeName}.mat";

                    Material externalMat = AssetDatabase.LoadAssetAtPath<Material>(extMatPath);
                    if (externalMat != null)
                    {
                        ctx.DependsOnArtifact(extMatPath);
                        resolvedMaterials[i] = externalMat;
                        continue;
                    }

                    // Fallback URP/Lit material so model never imports purple even before Step 0
                    Material fallback = new Material(urpLit) { name = safeName };
                    ApplyManifestDefaultsToMaterial(ctx, fallback, entry, texDir);
                    ctx.AddObjectToAsset($"mat_{i}_{safeName}", fallback);
                    resolvedMaterials[i] = fallback;
                }

                if (matCount == 0)
                {
                    Material defMat = new Material(urpLit) { name = "Aether_Default_Mat" };
                    ctx.AddObjectToAsset("mat_default", defMat);
                    resolvedMaterials[0] = defMat;
                }

                uint nodeCount = br.ReadUInt32();
                if (nodeCount == 0)
                {
                    GameObject emptyRoot = new GameObject(string.IsNullOrEmpty(manifest.assetName) ? "AetherAsset" : manifest.assetName);
                    ctx.AddObjectToAsset("root", emptyRoot);
                    ctx.SetMainObject(emptyRoot);
                    return;
                }
                if (nodeCount > 65536)
                {
                    ctx.LogImportError($"[AetherModelImporter] Suspicious nodeCount ({nodeCount}) in {ctx.assetPath}.");
                    return;
                }

                GameObject[] nodeObjects = new GameObject[nodeCount];
                int[] nodeParents = new int[nodeCount];
                Vector3[] nodeLocalPos = new Vector3[nodeCount];
                Quaternion[] nodeLocalRot = new Quaternion[nodeCount];
                Vector3[] nodeLocalScale = new Vector3[nodeCount];
                var pendingSkins = new List<(GameObject go, Mesh mesh, Material[] mats, int[] boneNodeIndices)>();
                int meshCounter = 0;

                for (uint n = 0; n < nodeCount; n++)
                {
                    if (fs.Position + 4 > fs.Length)
                    {
                        ctx.LogImportError($"[AetherModelImporter] Unexpected EOF reading node {n} in {ctx.assetPath}.");
                        return;
                    }
                    uint nameLen = br.ReadUInt32();
                    if (nameLen > 4096 || (long)nameLen > fs.Length - fs.Position)
                    {
                        ctx.LogImportError($"[AetherModelImporter] Corrupt node name length in {ctx.assetPath}.");
                        return;
                    }
                    string nodeName = Encoding.UTF8.GetString(br.ReadBytes((int)nameLen));
                    int parentIdx = br.ReadInt32();

                    Vector3 localPos = new Vector3(br.ReadSingle(), br.ReadSingle(), br.ReadSingle());
                    Quaternion localRot = new Quaternion(br.ReadSingle(), br.ReadSingle(), br.ReadSingle(), br.ReadSingle());
                    Vector3 localScale = new Vector3(br.ReadSingle(), br.ReadSingle(), br.ReadSingle());

                    GameObject go = new GameObject(string.IsNullOrEmpty(nodeName) ? $"Node_{n}" : nodeName);
                    nodeObjects[n] = go;
                    nodeParents[n] = parentIdx;
                    nodeLocalPos[n] = localPos;
                    nodeLocalRot[n] = localRot;
                    nodeLocalScale[n] = localScale;

                    byte hasMesh = br.ReadByte();
                    if (hasMesh == 1)
                    {
                        uint vertCount = br.ReadUInt32();
                        Vector3[] positions = new Vector3[vertCount];
                        for (uint v = 0; v < vertCount; v++)
                            positions[v] = new Vector3(br.ReadSingle(), br.ReadSingle(), br.ReadSingle());

                        Vector3[] normals = new Vector3[vertCount];
                        for (uint v = 0; v < vertCount; v++)
                            normals[v] = new Vector3(br.ReadSingle(), br.ReadSingle(), br.ReadSingle());

                        Vector2[] uvs = new Vector2[vertCount];
                        for (uint v = 0; v < vertCount; v++)
                            uvs[v] = new Vector2(br.ReadSingle(), br.ReadSingle());

                        uint submeshCount = br.ReadUInt32();
                        var submeshIndices = new List<int[]>((int)submeshCount);
                        var submeshMats = new List<Material>((int)submeshCount);

                        for (uint s = 0; s < submeshCount; s++)
                        {
                            int matIdx = br.ReadInt32();
                            uint idxCount = br.ReadUInt32();
                            int[] indices = new int[idxCount];
                            for (uint k = 0; k < idxCount; k++)
                                indices[k] = (int)br.ReadUInt32();

                            submeshIndices.Add(indices);
                            if (resolvedMaterials != null && resolvedMaterials.Length > 0)
                            {
                                int clampedMat = Mathf.Clamp(matIdx, 0, resolvedMaterials.Length - 1);
                                submeshMats.Add(resolvedMaterials[clampedMat]);
                            }
                            else
                            {
                                submeshMats.Add(null);
                            }
                        }

                        Mesh mesh = new Mesh
                        {
                            name = $"{go.name}_Mesh",
                            indexFormat = vertCount >= 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16
                        };
                        mesh.SetVertices(positions);
                        mesh.SetNormals(normals);
                        mesh.SetUVs(0, uvs);
                        mesh.subMeshCount = submeshIndices.Count;
                        for (int s = 0; s < submeshIndices.Count; s++)
                        {
                            mesh.SetIndices(submeshIndices[s], MeshTopology.Triangles, s, calculateBounds: false);
                        }
                        mesh.RecalculateBounds();
                        mesh.RecalculateTangents();

                        // AEMC v2: optional SkinnedMeshRenderer 4-bone weights
                        byte hasSkin = (version >= 2) ? br.ReadByte() : (byte)0;
                        if (hasSkin == 1)
                        {
                            uint boneCount = br.ReadUInt32();
                            int[] boneNodeIndices = new int[boneCount];
                            for (uint b = 0; b < boneCount; b++)
                                boneNodeIndices[b] = br.ReadInt32();

                            ushort[] rawBoneIdx = new ushort[vertCount * 4];
                            for (int k = 0; k < rawBoneIdx.Length; k++)
                                rawBoneIdx[k] = br.ReadUInt16();

                            float[] rawBoneWgt = new float[vertCount * 4];
                            for (int k = 0; k < rawBoneWgt.Length; k++)
                                rawBoneWgt[k] = br.ReadSingle();

                            BoneWeight[] bws = new BoneWeight[vertCount];
                            for (uint v = 0; v < vertCount; v++)
                            {
                                int o = (int)v * 4;
                                bws[v] = new BoneWeight
                                {
                                    boneIndex0 = rawBoneIdx[o],
                                    boneIndex1 = rawBoneIdx[o + 1],
                                    boneIndex2 = rawBoneIdx[o + 2],
                                    boneIndex3 = rawBoneIdx[o + 3],
                                    weight0 = rawBoneWgt[o],
                                    weight1 = rawBoneWgt[o + 1],
                                    weight2 = rawBoneWgt[o + 2],
                                    weight3 = rawBoneWgt[o + 3]
                                };
                            }
                            mesh.boneWeights = bws;
                            ctx.AddObjectToAsset($"mesh_{meshCounter++}_{SanitizeAssetName(go.name)}", mesh);
                            pendingSkins.Add((go, mesh, submeshMats.ToArray(), boneNodeIndices));
                        }
                        else
                        {
                            ctx.AddObjectToAsset($"mesh_{meshCounter++}_{SanitizeAssetName(go.name)}", mesh);

                            MeshFilter mf = go.AddComponent<MeshFilter>();
                            mf.sharedMesh = mesh;

                            MeshRenderer mr = go.AddComponent<MeshRenderer>();
                            mr.sharedMaterials = submeshMats.ToArray();

                            // Contact shadow quad should never cast shadows onto itself
                            if (go.name.Equals("w17_contact_shadow", StringComparison.OrdinalIgnoreCase))
                            {
                                mr.shadowCastingMode = ShadowCastingMode.Off;
                                mr.receiveShadows = false;
                            }
                        }
                    }
                }

                // Build full parent-child transform hierarchy (supports out-of-order parent indices & multiple roots)
                int rootCount = 0;
                for (int n = 0; n < nodeObjects.Length; n++)
                {
                    int pIdx = nodeParents[n];
                    if (pIdx >= 0 && pIdx < nodeObjects.Length && pIdx != n && nodeObjects[pIdx] != null)
                    {
                        nodeObjects[n].transform.SetParent(nodeObjects[pIdx].transform, false);
                    }
                    else
                    {
                        rootCount++;
                    }
                    nodeObjects[n].transform.localPosition = nodeLocalPos[n];
                    nodeObjects[n].transform.localRotation = nodeLocalRot[n];
                    nodeObjects[n].transform.localScale = nodeLocalScale[n];
                }

                // Resolve all SkinnedMeshRenderers & exact rest-pose bindposes now that all bone nodes & transforms exist
                for (int s = 0; s < pendingSkins.Count; s++)
                {
                    var sk = pendingSkins[s];
                    int bCount = sk.boneNodeIndices.Length;
                    Transform[] bones = new Transform[bCount];
                    Matrix4x4[] bindposes = new Matrix4x4[bCount];
                    Matrix4x4 meshLocalToWorld = sk.go.transform.localToWorldMatrix;

                    for (int b = 0; b < bCount; b++)
                    {
                        int nIdx = Mathf.Clamp(sk.boneNodeIndices[b], 0, nodeObjects.Length - 1);
                        bones[b] = nodeObjects[nIdx].transform;
                        bindposes[b] = bones[b].worldToLocalMatrix * meshLocalToWorld;
                    }

                    sk.mesh.bindposes = bindposes;
                    SkinnedMeshRenderer smr = sk.go.AddComponent<SkinnedMeshRenderer>();
                    smr.bones = bones;
                    smr.rootBone = bCount > 0 ? bones[0] : sk.go.transform;
                    smr.sharedMesh = sk.mesh;
                    smr.sharedMaterials = sk.mats;
                    smr.quality = SkinQuality.Auto;
                    smr.updateWhenOffscreen = false;
                }

                GameObject rootGo;
                if (rootCount == 1)
                {
                    rootGo = nodeObjects[0];
                    for (int n = 0; n < nodeObjects.Length; n++)
                    {
                        if (nodeObjects[n].transform.parent == null)
                        {
                            rootGo = nodeObjects[n];
                            break;
                        }
                    }
                }
                else
                {
                    rootGo = new GameObject(string.IsNullOrEmpty(manifest.assetName) ? "AetherAsset" : manifest.assetName);
                    for (int n = 0; n < nodeObjects.Length; n++)
                    {
                        if (nodeObjects[n].transform.parent == null)
                            nodeObjects[n].transform.SetParent(rootGo.transform, false);
                    }
                }
                ctx.AddObjectToAsset("root", rootGo);
                ctx.SetMainObject(rootGo);
            }
        }

        private static void ApplyManifestDefaultsToMaterial(AssetImportContext ctx, Material mat, AetherMaterialManifestEntry entry, string texDir)
        {
            if (mat == null || entry == null) return;

            mat.SetFloat("_Metallic", entry.metallic);
            mat.SetFloat("_Smoothness", entry.smoothness);

            if (!string.IsNullOrEmpty(entry.albedoPng))
            {
                string texPath = $"{texDir}/{entry.albedoPng}";
                Texture2D albedo = AssetDatabase.LoadAssetAtPath<Texture2D>(texPath);
                if (albedo != null)
                {
                    ctx.DependsOnArtifact(texPath);
                    mat.SetTexture("_BaseMap", albedo);
                    mat.SetColor("_BaseColor", Color.white);
                }
            }

            string matEntryLow = ((entry.name ?? string.Empty) + " " + (entry.albedoPng ?? string.Empty)).ToLowerInvariant();
            bool isCutoutEntry = matEntryLow.Contains("tree") || matEntryLow.Contains("leaf") ||
                                 matEntryLow.Contains("foliage") || matEntryLow.Contains("bush") ||
                                 matEntryLow.Contains("fence") || matEntryLow.Contains("net") ||
                                 matEntryLow.Contains("wire") || matEntryLow.Contains("grill") ||
                                 matEntryLow.Contains("chain") || matEntryLow.Contains("hedge");
            bool isSolidSurfaceEntry = !isCutoutEntry && (
                                       matEntryLow.Contains("asphalt") || matEntryLow.Contains("road") ||
                                       matEntryLow.Contains("kerb") || matEntryLow.Contains("curb") ||
                                       matEntryLow.Contains("tarmac") || matEntryLow.Contains("grass") ||
                                       matEntryLow.Contains("gravel") || matEntryLow.Contains("sand") ||
                                       matEntryLow.Contains("dirt") || matEntryLow.Contains("concrete") ||
                                       matEntryLow.Contains("verge") || matEntryLow.Contains("terrain") ||
                                       matEntryLow.Contains("meadow") || matEntryLow.Contains("ground") ||
                                       matEntryLow.Contains("field") || matEntryLow.Contains("soil") ||
                                       matEntryLow.Contains("mud"));

            if (string.Equals(entry.surfaceType, "AlphaClip", StringComparison.OrdinalIgnoreCase) && !isSolidSurfaceEntry)
            {
                mat.SetFloat("_AlphaClip", 1f);
                mat.SetFloat("_Cutoff", 0.45f);
                mat.EnableKeyword("_ALPHATEST_ON");
                mat.renderQueue = (int)RenderQueue.AlphaTest;
            }
            else if (string.Equals(entry.surfaceType, "Transparent", StringComparison.OrdinalIgnoreCase))
            {
                mat.SetFloat("_Surface", 1f);
                mat.SetFloat("_Blend", 0f);
                mat.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
                mat.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
                mat.SetInt("_ZWrite", 0);
                mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                mat.renderQueue = (int)RenderQueue.Transparent;
            }

            if (entry.doubleSided)
            {
                mat.SetFloat("_Cull", 0f);
            }

            bool isForcedUnlit = !string.IsNullOrEmpty(entry.name) &&
                                 entry.name.IndexOf("pitgebouw", StringComparison.OrdinalIgnoreCase) >= 0;
            if (!isForcedUnlit && entry.emissionStrength > 0.01f && (entry.emissionR + entry.emissionG + entry.emissionB) > 0.02f)
            {
                Color em = new Color(entry.emissionR, entry.emissionG, entry.emissionB) * entry.emissionStrength;
                mat.SetColor("_EmissionColor", em);
                mat.EnableKeyword("_EMISSION");
            }
            else
            {
                mat.SetColor("_EmissionColor", Color.black);
                mat.DisableKeyword("_EMISSION");
                mat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.EmissiveIsBlack;
            }
        }
    }
}
#endif
