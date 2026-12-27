using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;

namespace Aether.Pipeline
{
    /// <summary>
    /// Native Zero-Dependency C# Binary Reader for Assetto Corsa .kn5 (v5 & v6, magic "sc6969"),
    /// plus companion parsers for AC models*.ini (multi-KN5 tracks) and data/surfaces.ini.
    ///
    /// Performs mathematically exact AC Right-Handed (+X Left, +Y Up, +Z Forward) to
    /// Unity Left-Handed (+X Right, +Y Up, +Z Forward) coordinate reflection and triangle winding flip.
    /// </summary>
    public static class AetherKn5Reader
    {
        public enum Kn5NodeClass
        {
            Dummy = 1,
            Mesh = 2,
            SkinnedMesh = 3
        }

        public enum Kn5BlendMode : byte
        {
            Opaque = 0,
            AlphaBlend = 1,
            AlphaToCoverage = 2
        }

        public sealed class Kn5Texture
        {
            public int Active;
            public string Name;
            public byte[] Data;
        }

        public sealed class Kn5ShaderProperty
        {
            public string Name;
            public float ValueA;
            public Vector2 ValueB;
            public Vector3 ValueC;
            public Vector4 ValueD;
        }

        public sealed class Kn5TextureMapping
        {
            public string SamplerName;
            public int Slot;
            public string TextureName;
        }

        public sealed class Kn5Material
        {
            public string Name;
            public string ShaderName;
            public Kn5BlendMode BlendMode;
            public bool AlphaTested;
            public int DepthMode;
            public List<Kn5ShaderProperty> Properties = new List<Kn5ShaderProperty>();
            public List<Kn5TextureMapping> TextureMappings = new List<Kn5TextureMapping>();

            public string GetTexture(string samplerName)
            {
                for (int i = 0; i < TextureMappings.Count; i++)
                {
                    if (string.Equals(TextureMappings[i].SamplerName, samplerName, StringComparison.OrdinalIgnoreCase))
                        return TextureMappings[i].TextureName;
                }
                return null;
            }

            public float GetFloat(string propName, float fallback)
            {
                for (int i = 0; i < Properties.Count; i++)
                {
                    if (string.Equals(Properties[i].Name, propName, StringComparison.OrdinalIgnoreCase))
                        return Properties[i].ValueA;
                }
                return fallback;
            }

            public Vector3 GetVec3(string propName, Vector3 fallback)
            {
                for (int i = 0; i < Properties.Count; i++)
                {
                    if (string.Equals(Properties[i].Name, propName, StringComparison.OrdinalIgnoreCase))
                        return Properties[i].ValueC;
                }
                return fallback;
            }
        }

        public sealed class Kn5Bone
        {
            public string Name;
            public Matrix4x4 Transform;
        }

        public sealed class Kn5Node
        {
            public Kn5NodeClass NodeClass;
            public string Name;
            public bool Active;
            public Matrix4x4 LocalMatrix = Matrix4x4.identity;

            // Mesh / SkinnedMesh payload
            public bool CastShadows;
            public bool IsVisible;
            public bool IsTransparent;
            public bool IsRenderable = true;
            public int MaterialId = -1;
            public int Layer;
            public float LodIn;
            public float LodOut;
            public Vector3 BoundingSphereCenter;
            public float BoundingSphereRadius;

            public Vector3[] Positions;
            public Vector3[] Normals;
            public Vector2[] UVs;
            public Vector4[] Tangents;
            public BoneWeight[] BoneWeights;
            public List<Kn5Bone> Bones;
            public int[] Indices;

            public List<Kn5Node> Children = new List<Kn5Node>();
        }

        public sealed class Kn5File
        {
            public string SourcePath;
            public int Version;
            public int ExtraUnknown;
            public List<Kn5Texture> Textures = new List<Kn5Texture>();
            public List<Kn5Material> Materials = new List<Kn5Material>();
            public Kn5Node RootNode;
        }

        public sealed class AcModelEntry
        {
            public string FileName;
            public Vector3 Position;
            public Vector3 RotationEuler;
        }

        public sealed class AcSurfaceEntry
        {
            public string KeyPrefix;
            public float Friction = 1.0f;
            public float Damping = 0.0f;
            public float DirtAdditive = 0.0f;
            public float VibrationGain = 0.0f;
            public float VibrationLength = 1.0f;
            public bool IsValidTrack = true;
            public bool IsPitlane = false;
        }

        public static Kn5File ReadFile(string path)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
                throw new FileNotFoundException("KN5 file not found.", path);

            using FileStream fs = File.OpenRead(path);
            using BinaryReader br = new BinaryReader(fs, Encoding.UTF8, leaveOpen: false);

            byte[] magicBytes = br.ReadBytes(6);
            string magic = Encoding.ASCII.GetString(magicBytes);
            if (magic != "sc6969")
                throw new InvalidDataException($"Invalid KN5 magic '{magic}' in {Path.GetFileName(path)} (expected 'sc6969').");

            Kn5File kn5 = new Kn5File
            {
                SourcePath = path,
                Version = br.ReadInt32()
            };

            if (kn5.Version > 5)
                kn5.ExtraUnknown = br.ReadInt32();

            // 1. Textures
            int texCount = br.ReadInt32();
            if (texCount < 0 || texCount > 4096) throw new InvalidDataException($"Invalid KN5 texture count: {texCount}");
            kn5.Textures.Capacity = texCount;
            for (int i = 0; i < texCount; i++)
            {
                int active = br.ReadInt32();
                string name = ReadKn5String(br);
                int length = br.ReadInt32();
                if (length < 0 || length > 128 * 1024 * 1024 || length > br.BaseStream.Length - br.BaseStream.Position)
                    throw new InvalidDataException($"Invalid KN5 texture byte length: {length}");
                byte[] bytes = length > 0 ? br.ReadBytes(length) : Array.Empty<byte>();
                kn5.Textures.Add(new Kn5Texture { Active = active, Name = name, Data = bytes });
            }

            // 2. Materials
            int matCount = br.ReadInt32();
            if (matCount < 0 || matCount > 4096) throw new InvalidDataException($"Invalid KN5 material count: {matCount}");
            kn5.Materials.Capacity = matCount;
            for (int i = 0; i < matCount; i++)
            {
                Kn5Material mat = new Kn5Material
                {
                    Name = ReadKn5String(br),
                    ShaderName = ReadKn5String(br),
                    BlendMode = (Kn5BlendMode)br.ReadByte(),
                    AlphaTested = br.ReadByte() != 0
                };
                if (kn5.Version > 4)
                    mat.DepthMode = br.ReadInt32();

                int propCount = br.ReadInt32();
                if (propCount < 0 || propCount > 512) throw new InvalidDataException($"Invalid KN5 material property count: {propCount}");
                for (int p = 0; p < propCount; p++)
                {
                    Kn5ShaderProperty prop = new Kn5ShaderProperty
                    {
                        Name = ReadKn5String(br),
                        ValueA = br.ReadSingle(),
                        ValueB = new Vector2(br.ReadSingle(), br.ReadSingle()),
                        ValueC = new Vector3(br.ReadSingle(), br.ReadSingle(), br.ReadSingle()),
                        ValueD = new Vector4(br.ReadSingle(), br.ReadSingle(), br.ReadSingle(), br.ReadSingle())
                    };
                    mat.Properties.Add(prop);
                }

                int mapCount = br.ReadInt32();
                if (mapCount < 0 || mapCount > 64) throw new InvalidDataException($"Invalid KN5 texture map count: {mapCount}");
                for (int m = 0; m < mapCount; m++)
                {
                    mat.TextureMappings.Add(new Kn5TextureMapping
                    {
                        SamplerName = ReadKn5String(br),
                        Slot = br.ReadInt32(),
                        TextureName = ReadKn5String(br)
                    });
                }

                kn5.Materials.Add(mat);
            }

            // 3. Recursive Node Tree
            kn5.RootNode = ReadNodeRecursive(br, 0);
            return kn5;
        }

        private const int MaxNodeDepth = 64;
        private const int MaxChildrenPerNode = 16384;
        private const int MaxBonesPerMesh = 256;
        private const int MaxVertsPerMesh = 1000000;
        private const int MaxIndicesPerMesh = 3000000;

        private static Kn5Node ReadNodeRecursive(BinaryReader br, int depth)
        {
            if (depth > MaxNodeDepth)
                throw new InvalidDataException($"KN5 hierarchy exceeded max recursion depth ({MaxNodeDepth}).");

            Kn5Node node = new Kn5Node
            {
                NodeClass = (Kn5NodeClass)br.ReadInt32(),
                Name = ReadKn5String(br)
            };

            int childCount = br.ReadInt32();
            if (childCount < 0 || childCount > MaxChildrenPerNode)
                throw new InvalidDataException($"Invalid KN5 child count ({childCount}) on node '{node.Name}'.");
            node.Active = br.ReadByte() != 0;

            if (node.NodeClass == Kn5NodeClass.Dummy)
            {
                node.LocalMatrix = ReadAcMatrixToUnity(br);
            }
            else if (node.NodeClass == Kn5NodeClass.Mesh || node.NodeClass == Kn5NodeClass.SkinnedMesh)
            {
                node.CastShadows = br.ReadByte() != 0;
                node.IsVisible = br.ReadByte() != 0;
                node.IsTransparent = br.ReadByte() != 0;

                int boneCount = 0;
                if (node.NodeClass == Kn5NodeClass.SkinnedMesh)
                {
                    boneCount = br.ReadInt32();
                    if (boneCount < 0 || boneCount > MaxBonesPerMesh)
                        throw new InvalidDataException($"Invalid KN5 bone count ({boneCount}) on node '{node.Name}'.");
                    node.Bones = new List<Kn5Bone>(boneCount);
                    for (int b = 0; b < boneCount; b++)
                    {
                        node.Bones.Add(new Kn5Bone
                        {
                            Name = ReadKn5String(br),
                            Transform = ReadAcMatrixToUnity(br)
                        });
                    }
                }

                int vertCount = br.ReadInt32();
                if (vertCount < 0 || vertCount > MaxVertsPerMesh)
                    throw new InvalidDataException($"Invalid KN5 vertex count ({vertCount}) on node '{node.Name}'.");
                node.Positions = new Vector3[vertCount];
                node.Normals = new Vector3[vertCount];
                node.UVs = new Vector2[vertCount];
                node.Tangents = new Vector4[vertCount];
                if (node.NodeClass == Kn5NodeClass.SkinnedMesh)
                    node.BoneWeights = new BoneWeight[vertCount];

                int maxBoneIdx = Math.Max(0, boneCount - 1);
                for (int v = 0; v < vertCount; v++)
                {
                    // AC (+X Left, +Y Up, +Z Forward) -> Unity (+X Right, +Y Up, +Z Forward): negate X
                    float px = br.ReadSingle();
                    float py = br.ReadSingle();
                    float pz = br.ReadSingle();
                    node.Positions[v] = new Vector3(-px, py, pz);

                    float nx = br.ReadSingle();
                    float ny = br.ReadSingle();
                    float nz = br.ReadSingle();
                    node.Normals[v] = new Vector3(-nx, ny, nz);

                    float u = br.ReadSingle();
                    float vCoord = br.ReadSingle();
                    node.UVs[v] = new Vector2(u, 1f - vCoord);

                    float tx = br.ReadSingle();
                    float ty = br.ReadSingle();
                    float tz = br.ReadSingle();
                    node.Tangents[v] = new Vector4(-tx, ty, tz, -1f);

                    if (node.NodeClass == Kn5NodeClass.SkinnedMesh)
                    {
                        float w0 = br.ReadSingle();
                        float w1 = br.ReadSingle();
                        float w2 = br.ReadSingle();
                        float w3 = br.ReadSingle();
                        int bi0 = Mathf.Clamp(Mathf.RoundToInt(br.ReadSingle()), 0, maxBoneIdx);
                        int bi1 = Mathf.Clamp(Mathf.RoundToInt(br.ReadSingle()), 0, maxBoneIdx);
                        int bi2 = Mathf.Clamp(Mathf.RoundToInt(br.ReadSingle()), 0, maxBoneIdx);
                        int bi3 = Mathf.Clamp(Mathf.RoundToInt(br.ReadSingle()), 0, maxBoneIdx);
                        node.BoneWeights[v] = new BoneWeight
                        {
                            weight0 = w0, weight1 = w1, weight2 = w2, weight3 = w3,
                            boneIndex0 = bi0, boneIndex1 = bi1, boneIndex2 = bi2, boneIndex3 = bi3
                        };
                    }
                }

                int indexCount = br.ReadInt32();
                if (indexCount < 0 || indexCount > MaxIndicesPerMesh || (indexCount % 3) != 0 ||
                    (long)indexCount * 2L > br.BaseStream.Length - br.BaseStream.Position)
                    throw new InvalidDataException($"Invalid KN5 index count ({indexCount}) on node '{node.Name}'.");
                node.Indices = new int[indexCount];
                for (int i = 0; i < indexCount; i++)
                {
                    int idx = br.ReadUInt16();
                    if (vertCount > 0 && idx >= vertCount)
                        throw new InvalidDataException($"KN5 index out of range ({idx} >= {vertCount}) on node '{node.Name}'.");
                    node.Indices[i] = idx;
                }

                // Reverse triangle winding because X was negated (RH -> LH reflection)
                for (int i = 0; i + 2 < indexCount; i += 3)
                {
                    int tmp = node.Indices[i + 1];
                    node.Indices[i + 1] = node.Indices[i + 2];
                    node.Indices[i + 2] = tmp;
                }

                node.MaterialId = br.ReadInt32();
                node.Layer = br.ReadInt32();
                node.LodIn = br.ReadSingle();
                node.LodOut = br.ReadSingle();

                if (node.NodeClass == Kn5NodeClass.Mesh)
                {
                    float bx = br.ReadSingle();
                    float by = br.ReadSingle();
                    float bz = br.ReadSingle();
                    node.BoundingSphereCenter = new Vector3(-bx, by, bz);
                    node.BoundingSphereRadius = br.ReadSingle();
                    node.IsRenderable = br.ReadByte() != 0;
                }
            }

            node.Children.Capacity = childCount;
            for (int c = 0; c < childCount; c++)
                node.Children.Add(ReadNodeRecursive(br, depth + 1));

            return node;
        }

        private static string ReadKn5String(BinaryReader br)
        {
            int len = br.ReadInt32();
            if (len <= 0)
            {
                if (len < 0) throw new InvalidDataException($"Invalid negative KN5 string length: {len}");
                return string.Empty;
            }
            if (len > 65536 || len > br.BaseStream.Length - br.BaseStream.Position)
                throw new InvalidDataException($"Invalid KN5 string length: {len}");
            byte[] buf = br.ReadBytes(len);
            return Encoding.UTF8.GetString(buf);
        }

        /// <summary>
        /// Reads a 4x4 DirectX row-major matrix from KN5, transposes to Unity column-major,
        /// and conjugates by S = diag(-1, 1, 1) so AC (+X Left) maps cleanly to Unity (+X Right).
        /// </summary>
        private static Matrix4x4 ReadAcMatrixToUnity(BinaryReader br)
        {
            float m00 = br.ReadSingle(), m01 = br.ReadSingle(), m02 = br.ReadSingle(), m03 = br.ReadSingle();
            float m10 = br.ReadSingle(), m11 = br.ReadSingle(), m12 = br.ReadSingle(), m13 = br.ReadSingle();
            float m20 = br.ReadSingle(), m21 = br.ReadSingle(), m22 = br.ReadSingle(), m23 = br.ReadSingle();
            float m30 = br.ReadSingle(), m31 = br.ReadSingle(), m32 = br.ReadSingle(), m33 = br.ReadSingle();

            // Transpose row-vector (DX) -> column-vector (Unity), then conjugate by S = diag(-1,1,1):
            // Signs flipped on row 0 cols 1,2,3 and col 0 rows 1,2,3
            Matrix4x4 u = new Matrix4x4();
            u.m00 =  m00; u.m01 = -m10; u.m02 = -m20; u.m03 = -m30;
            u.m10 = -m01; u.m11 =  m11; u.m12 =  m21; u.m13 =  m31;
            u.m20 = -m02; u.m21 =  m12; u.m22 =  m22; u.m23 =  m32;
            u.m30 = -m03; u.m31 =  m13; u.m32 =  m23; u.m33 =  m33;
            return u;
        }

        public static void DecomposeMatrix(Matrix4x4 m, out Vector3 position, out Quaternion rotation, out Vector3 scale)
        {
            position = new Vector3(m.m03, m.m13, m.m23);
            Vector3 cx = new Vector3(m.m00, m.m10, m.m20);
            Vector3 cy = new Vector3(m.m01, m.m11, m.m21);
            Vector3 cz = new Vector3(m.m02, m.m12, m.m22);

            float sx = cx.magnitude;
            float sy = cy.magnitude;
            float sz = cz.magnitude;

            if (sx < 1e-6f) sx = 1f;
            if (sy < 1e-6f) sy = 1f;
            if (sz < 1e-6f) sz = 1f;

            Vector3 rx = cx / sx;
            Vector3 ry = cy / sy;
            Vector3 rz = cz / sz;

            // Detect negative determinant (mirrored sub-node)
            if (Vector3.Dot(Vector3.Cross(rx, ry), rz) < 0f)
            {
                sx = -sx;
                rx = -rx;
            }

            scale = new Vector3(sx, sy, sz);
            Matrix4x4 rotMat = Matrix4x4.identity;
            rotMat.SetColumn(0, new Vector4(rx.x, rx.y, rx.z, 0f));
            rotMat.SetColumn(1, new Vector4(ry.x, ry.y, ry.z, 0f));
            rotMat.SetColumn(2, new Vector4(rz.x, rz.y, rz.z, 0f));
            rotation = rotMat.rotation;
        }

        /// <summary>
        /// Parses Assetto Corsa models*.ini (multi-KN5 tracks like Nuerburgring Combined).
        /// </summary>
        public static List<AcModelEntry> ParseModelsIni(string iniPath)
        {
            List<AcModelEntry> list = new List<AcModelEntry>();
            if (string.IsNullOrEmpty(iniPath) || !File.Exists(iniPath)) return list;

            AcModelEntry current = null;
            foreach (string rawLine in File.ReadAllLines(iniPath))
            {
                string line = StripIniComment(rawLine).Trim();
                if (string.IsNullOrEmpty(line)) continue;
                if (line.StartsWith("[") && line.EndsWith("]"))
                {
                    string sec = line.Substring(1, line.Length - 2).Trim();
                    if (sec.StartsWith("MODEL_", StringComparison.OrdinalIgnoreCase))
                    {
                        current = new AcModelEntry();
                        list.Add(current);
                    }
                    else
                    {
                        current = null;
                    }
                    continue;
                }
                if (current == null) continue;
                int eq = line.IndexOf('=');
                if (eq <= 0) continue;
                string key = line.Substring(0, eq).Trim().ToUpperInvariant();
                string val = line.Substring(eq + 1).Trim();

                if (key == "FILE") current.FileName = val;
                else if (key == "POSITION") current.Position = ParseAcVec3ToUnity(val);
                else if (key == "ROTATION") current.RotationEuler = ParseVec3Raw(val);
            }
            list.RemoveAll(e => string.IsNullOrEmpty(e.FileName));
            return list;
        }

        /// <summary>
        /// Parses Assetto Corsa data/surfaces.ini for exact track grip, damping, dirt, and kerb vibration.
        /// </summary>
        public static List<AcSurfaceEntry> ParseSurfacesIni(string iniPath)
        {
            List<AcSurfaceEntry> list = new List<AcSurfaceEntry>();
            if (string.IsNullOrEmpty(iniPath) || !File.Exists(iniPath)) return list;

            AcSurfaceEntry current = null;
            foreach (string rawLine in File.ReadAllLines(iniPath))
            {
                string line = StripIniComment(rawLine).Trim();
                if (string.IsNullOrEmpty(line)) continue;
                if (line.StartsWith("[") && line.EndsWith("]"))
                {
                    string sec = line.Substring(1, line.Length - 2).Trim();
                    if (sec.StartsWith("SURFACE_", StringComparison.OrdinalIgnoreCase))
                    {
                        current = new AcSurfaceEntry();
                        list.Add(current);
                    }
                    else
                    {
                        current = null;
                    }
                    continue;
                }
                if (current == null) continue;
                int eq = line.IndexOf('=');
                if (eq <= 0) continue;
                string key = line.Substring(0, eq).Trim().ToUpperInvariant();
                string val = line.Substring(eq + 1).Trim();

                switch (key)
                {
                    case "KEY": current.KeyPrefix = val.ToUpperInvariant(); break;
                    case "FRICTION": current.Friction = ParseFloat(val, 1f); break;
                    case "DAMPING": current.Damping = ParseFloat(val, 0f); break;
                    case "DIRT_ADDITIVE": current.DirtAdditive = ParseFloat(val, 0f); break;
                    case "VIBRATION_GAIN": current.VibrationGain = ParseFloat(val, 0f); break;
                    case "VIBRATION_LENGTH": current.VibrationLength = ParseFloat(val, 1f); break;
                    case "IS_VALID_TRACK": current.IsValidTrack = val == "1" || val.Equals("TRUE", StringComparison.OrdinalIgnoreCase); break;
                    case "IS_PITLANE": current.IsPitlane = val == "1" || val.Equals("TRUE", StringComparison.OrdinalIgnoreCase); break;
                }
            }
            list.RemoveAll(s => string.IsNullOrEmpty(s.KeyPrefix));
            return list;
        }

        private static string StripIniComment(string line)
        {
            int semi = line.IndexOf(';');
            int slash = line.IndexOf("//", StringComparison.Ordinal);
            int cut = -1;
            if (semi >= 0) cut = semi;
            if (slash >= 0 && (cut < 0 || slash < cut)) cut = slash;
            return cut >= 0 ? line.Substring(0, cut) : line;
        }

        private static float ParseFloat(string s, float def)
        {
            return float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out float v) ? v : def;
        }

        private static Vector3 ParseVec3Raw(string s)
        {
            string[] parts = s.Split(',');
            if (parts.Length < 3) return Vector3.zero;
            return new Vector3(ParseFloat(parts[0], 0f), ParseFloat(parts[1], 0f), ParseFloat(parts[2], 0f));
        }

        private static Vector3 ParseAcVec3ToUnity(string s)
        {
            Vector3 raw = ParseVec3Raw(s);
            return new Vector3(-raw.x, raw.y, raw.z);
        }
    }
}
