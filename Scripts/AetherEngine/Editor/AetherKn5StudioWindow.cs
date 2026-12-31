#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using Aether.Driving;
using Aether.Pipeline;
using Aether.Sim;

namespace Aether.EditorTools
{
    /// <summary>
    /// Project Aether Engine v3.1 — Native KN5 Studio (One-Click Importer & Proprietary Asset Compiler).
    ///
    /// Eliminates external kn5-converter.exe, libfbxsdk.dll, manual DDS->PNG conversion, and mandatory Blender prep:
    /// 1. Reads raw Assetto Corsa .kn5 (v5/v6) or multi-KN5 models*.ini + data/surfaces.ini natively in C#.
    /// 2. Decodes embedded DDS (BC1-BC5, DX10, uncompressed) & PNG/JPG into Unity textures with Mobile ASTC overrides.
    /// 3. Compiles Kunos shaders directly onto Mint 3 URP SRP-Batcher shaders (TrackSurface, CarLivery, Foliage, Lit).
    /// 4. Writes proprietary .aethertrack / .aethercar binary packages + Unity Meshes + ready-to-drive Prefab.
    /// 5. Auto-wires v3 Headless Kernel (AetherVehiclePhysics) + W17DriverIKController + DriverSeatAnchor + AC track colliders.
    /// </summary>
    public sealed class AetherKn5StudioWindow : EditorWindow
    {
        private string sourcePath = string.Empty;
        private string assetName = string.Empty;
        private AetherAssetKind assetKind = AetherAssetKind.Track;
        private bool autoDetectKind = true;
        private bool autoBakeMint3TrackArrays = true;
        private bool spawnInActiveScene = true;
        private bool mobileAstcOverrides = true;
        private int maxTextureSize = 2048;
        private string statusLog = "Select any Assetto Corsa .kn5 file (Car or Track) or a multi-KN5 track models*.ini file.";

        [MenuItem("Tools/Aether Engine/1. Aether KN5 Studio (One-Click .kn5 & models.ini -> Proprietary Asset)", false, 1)]
        public static void ShowWindow()
        {
            AetherKn5StudioWindow win = GetWindow<AetherKn5StudioWindow>("Aether KN5 Studio");
            win.minSize = new Vector2(520f, 380f);
            win.Show();
        }

        private void OnGUI()
        {
            GUILayout.Space(8f);
            EditorGUILayout.LabelField("Project Aether v3.1 — Native KN5 -> Proprietary Asset Compiler", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox(
                "Zero external converters. Zero manual DDS->PNG conversion. Reads raw AC .kn5 / models*.ini + surfaces.ini, " +
                "compiles Mint 3 URP shaders + ASTC mobile textures + .aethertrack/.aethercar binary, and wires the v3 Headless Kernel & Driver IK in one click.",
                MessageType.Info);

            GUILayout.Space(6f);
            EditorGUILayout.BeginHorizontal();
            sourcePath = EditorGUILayout.TextField("Source (.kn5 or models.ini)", sourcePath);
            if (GUILayout.Button("Browse .kn5", GUILayout.Width(95f)))
            {
                string picked = EditorUtility.OpenFilePanel("Select Assetto Corsa .kn5", "", "kn5");
                if (!string.IsNullOrEmpty(picked)) ApplySourceSelection(picked);
            }
            if (GUILayout.Button("models.ini", GUILayout.Width(80f)))
            {
                string picked = EditorUtility.OpenFilePanel("Select AC Track models*.ini", "", "ini");
                if (!string.IsNullOrEmpty(picked)) ApplySourceSelection(picked);
            }
            EditorGUILayout.EndHorizontal();

            assetName = EditorGUILayout.TextField("Proprietary Asset Name", assetName);
            autoDetectKind = EditorGUILayout.Toggle("Auto-Detect Car vs Track", autoDetectKind);
            using (new EditorGUI.DisabledScope(autoDetectKind))
            {
                assetKind = (AetherAssetKind)EditorGUILayout.EnumPopup("Asset Kind", assetKind);
            }

            GUILayout.Space(4f);
            mobileAstcOverrides = EditorGUILayout.Toggle("Apply Mobile ASTC 4x4/6x6 Overrides", mobileAstcOverrides);
            maxTextureSize = EditorGUILayout.IntPopup("Max Texture Resolution", maxTextureSize, new[] { "1024", "2048", "4096" }, new[] { 1024, 2048, 4096 });
            autoBakeMint3TrackArrays = EditorGUILayout.Toggle("Auto-Bake Mint-3 Texture2DArray (Tracks)", autoBakeMint3TrackArrays);
            spawnInActiveScene = EditorGUILayout.Toggle("Spawn Ready-to-Drive Prefab in Scene", spawnInActiveScene);

            GUILayout.Space(10f);
            using (new EditorGUI.DisabledScope(string.IsNullOrEmpty(sourcePath) || !File.Exists(sourcePath)))
            {
                GUI.backgroundColor = new Color(0.25f, 0.85f, 0.55f);
                if (GUILayout.Button("ONE-CLICK COMPILE TO PROPRIETARY AETHER ASSET", GUILayout.Height(40f)))
                {
                    CompileSelectedAsset();
                }
                GUI.backgroundColor = Color.white;
            }

            GUILayout.Space(8f);
            EditorGUILayout.LabelField("Pipeline Log", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox(statusLog, MessageType.None);
        }

        private void ApplySourceSelection(string picked)
        {
            sourcePath = picked;
            string fn = Path.GetFileNameWithoutExtension(picked);
            if (picked.EndsWith(".ini", StringComparison.OrdinalIgnoreCase))
            {
                DirectoryInfo parent = Directory.GetParent(picked);
                assetName = SanitizeName(parent != null ? parent.Name : fn);
                assetKind = AetherAssetKind.Track;
            }
            else
            {
                assetName = SanitizeName(fn);
            }
        }

        private void CompileSelectedAsset()
        {
            try
            {
                EditorUtility.DisplayProgressBar("Aether KN5 Studio", "Reading KN5 binary files...", 0.05f);

                List<(AetherKn5Reader.Kn5File kn5, Vector3 offsetPos, Vector3 offsetRot)> loadedFiles =
                    new List<(AetherKn5Reader.Kn5File, Vector3, Vector3)>();
                List<AetherKn5Reader.AcSurfaceEntry> surfaceEntries = new List<AetherKn5Reader.AcSurfaceEntry>();

                string sourceDir = Path.GetDirectoryName(sourcePath);

                if (sourcePath.EndsWith(".ini", StringComparison.OrdinalIgnoreCase))
                {
                    List<AetherKn5Reader.AcModelEntry> entries = AetherKn5Reader.ParseModelsIni(sourcePath);
                    for (int i = 0; i < entries.Count; i++)
                    {
                        string kn5Full = Path.Combine(sourceDir, entries[i].FileName);
                        if (File.Exists(kn5Full))
                        {
                            EditorUtility.DisplayProgressBar("Aether KN5 Studio", $"Parsing {entries[i].FileName}...", 0.05f + 0.2f * ((float)i / Math.Max(1, entries.Count)));
                            loadedFiles.Add((AetherKn5Reader.ReadFile(kn5Full), entries[i].Position, entries[i].RotationEuler));
                        }
                    }
                    TryLoadSurfacesIni(sourceDir, surfaceEntries);
                }
                else
                {
                    loadedFiles.Add((AetherKn5Reader.ReadFile(sourcePath), Vector3.zero, Vector3.zero));
                    TryLoadSurfacesIni(sourceDir, surfaceEntries);
                }

                if (loadedFiles.Count == 0)
                {
                    EditorUtility.ClearProgressBar();
                    statusLog = "No valid .kn5 files were found to compile.";
                    return;
                }

                if (autoDetectKind)
                    assetKind = DetectCarVsTrack(loadedFiles);

                string safeName = string.IsNullOrWhiteSpace(assetName) ? "AetherAsset" : SanitizeName(assetName);
                string assetFolder = $"Assets/AetherAssets/{safeName}";
                string texFolder = $"{assetFolder}/Textures";
                string matFolder = $"{assetFolder}/Materials";
                string meshFolder = $"{assetFolder}/Meshes";
                EnsureAssetFolder(assetFolder);
                EnsureAssetFolder(texFolder);
                EnsureAssetFolder(matFolder);
                EnsureAssetFolder(meshFolder);

                // 1. Decode & import all unique textures across loaded KN5s
                Dictionary<string, Texture2D> textureCache = new Dictionary<string, Texture2D>(StringComparer.OrdinalIgnoreCase);
                HashSet<string> normalTexNames = CollectNormalMapNames(loadedFiles);
                HashSet<string> linearTexNames = CollectLinearMapNames(loadedFiles);

                int totalTex = 0;
                foreach (var pair in loadedFiles) totalTex += pair.kn5.Textures.Count;
                int processedTex = 0;

                foreach (var pair in loadedFiles)
                {
                    foreach (AetherKn5Reader.Kn5Texture kTex in pair.kn5.Textures)
                    {
                        processedTex++;
                        if (string.IsNullOrEmpty(kTex.Name) || kTex.Data == null || kTex.Data.Length < 16) continue;
                        if (textureCache.ContainsKey(kTex.Name)) continue;

                        if (processedTex % 4 == 0)
                            EditorUtility.DisplayProgressBar("Aether KN5 Studio", $"Decoding texture {kTex.Name} ({processedTex}/{totalTex})...", 0.25f + 0.30f * ((float)processedTex / Math.Max(1, totalTex)));

                        bool isNormal = normalTexNames.Contains(kTex.Name) || kTex.Name.IndexOf("_nm", StringComparison.OrdinalIgnoreCase) >= 0 || kTex.Name.IndexOf("normal", StringComparison.OrdinalIgnoreCase) >= 0;
                        bool isLinear = isNormal || linearTexNames.Contains(kTex.Name);

                        Texture2D decoded = AetherDdsDecoder.DecodeToTexture2D(kTex.Data, kTex.Name, isNormal, out _);
                        if (decoded == null) continue;

                        string pngFileName = SanitizeName(Path.GetFileNameWithoutExtension(kTex.Name)) + ".png";
                        string pngAssetPath = $"{texFolder}/{pngFileName}";
                        byte[] pngBytes = decoded.EncodeToPNG();
                        UnityEngine.Object.DestroyImmediate(decoded);
                        if (pngBytes == null || pngBytes.Length == 0) continue;

                        File.WriteAllBytes(pngAssetPath, pngBytes);
                        AssetDatabase.ImportAsset(pngAssetPath, ImportAssetOptions.ForceUpdate);

                        ConfigureImportedTexture(pngAssetPath, isNormal, isLinear);
                        Texture2D imported = AssetDatabase.LoadAssetAtPath<Texture2D>(pngAssetPath);
                        if (imported != null) textureCache[kTex.Name] = imported;
                    }
                }

                // 2. Build Root GameObject + Materials + Meshes
                GameObject rootGo = new GameObject(safeName);
                int totalMeshes = 0;
                int totalMaterials = 0;
                int totalColliders = 0;

                List<AetherTimingGateRecord> timingGates = new List<AetherTimingGateRecord>();
                List<AetherSpawnPoseRecord> spawnPoses = new List<AetherSpawnPoseRecord>();

                for (int f = 0; f < loadedFiles.Count; f++)
                {
                    var (kn5, offsetPos, offsetRot) = loadedFiles[f];
                    EditorUtility.DisplayProgressBar("Aether KN5 Studio", $"Compiling materials & meshes ({f + 1}/{loadedFiles.Count})...", 0.55f + 0.30f * ((float)f / loadedFiles.Count));

                    Material[] unityMats = new Material[kn5.Materials.Count];
                    for (int m = 0; m < kn5.Materials.Count; m++)
                    {
                        unityMats[m] = BuildMint3Material(kn5.Materials[m], textureCache, matFolder, assetKind);
                        totalMaterials++;
                    }

                    Transform subParent = rootGo.transform;
                    if (loadedFiles.Count > 1)
                    {
                        GameObject layerGo = new GameObject(SanitizeName(Path.GetFileNameWithoutExtension(kn5.SourcePath)));
                        layerGo.transform.SetParent(rootGo.transform, false);
                        layerGo.transform.localPosition = offsetPos;
                        layerGo.transform.localEulerAngles = offsetRot;
                        subParent = layerGo.transform;
                    }

                    BuildNodeHierarchyRecursive(
                        kn5.RootNode, subParent, unityMats, meshFolder, assetKind,
                        ref totalMeshes, ref totalColliders, timingGates, spawnPoses);
                }

                // 3. Car vs Track Specialized Wiring
                AetherCompiledAssetManifest manifest = ScriptableObject.CreateInstance<AetherCompiledAssetManifest>();
                manifest.assetName = safeName;
                manifest.assetKind = assetKind;
                manifest.sourceFilePath = sourcePath;
                manifest.kn5Version = loadedFiles[0].kn5.Version;
                manifest.meshCount = totalMeshes;
                manifest.materialCount = totalMaterials;
                manifest.textureCount = textureCache.Count;
                manifest.physicsColliderCount = totalColliders;
                manifest.timingGates = timingGates;
                manifest.spawnPoses = spawnPoses;

                for (int i = 0; i < surfaceEntries.Count; i++)
                {
                    var s = surfaceEntries[i];
                    manifest.surfaces.Add(new AetherSurfacePhysicsRecord
                    {
                        Prefix = s.KeyPrefix,
                        Friction = s.Friction,
                        Damping = s.Damping,
                        DirtAdditive = s.DirtAdditive,
                        VibrationGain = s.VibrationGain,
                        VibrationLength = s.VibrationLength,
                        IsValidTrack = s.IsValidTrack,
                        IsPitlane = s.IsPitlane
                    });
                }

                if (assetKind == AetherAssetKind.Car)
                {
                    EditorUtility.DisplayProgressBar("Aether KN5 Studio", "Binding v3 Headless Kernel + Driver IK...", 0.88f);
                    manifest.carKinematics = WireCarOneClick(rootGo);
                }
                else
                {
                    EditorUtility.DisplayProgressBar("Aether KN5 Studio", "Finalizing Track Colliders, surfaces.ini DB & Mint-3 Arrays...", 0.88f);
                    AetherTrackSurfaceDatabase surfDb = rootGo.GetComponent<AetherTrackSurfaceDatabase>();
                    if (surfDb == null) surfDb = rootGo.AddComponent<AetherTrackSurfaceDatabase>();
                    surfDb.SetSurfaces(manifest.surfaces);

                    if (rootGo.GetComponent<AetherMobilePerformanceDirector>() == null)
                        rootGo.AddComponent<AetherMobilePerformanceDirector>();

                    // Auto-build live StartFinish_Trigger / Sector1_Trigger / Sector2_Trigger BoxColliders from AC_TIME_*_L/R
                    AetherAcFbxAutoImporter.AutoConfigureAcTrackInScene(rootGo.transform);

                    if (autoBakeMint3TrackArrays)
                        AetherTextureArrayBaker.BakeTrackMultiMaterialMeshes(rootGo.transform, sliceResolution: 1024);
                }

                // 4. Write Proprietary Binary (.aethertrack / .aethercar) + Manifest + Prefab
                string ext = assetKind == AetherAssetKind.Car ? ".aethercar" : ".aethertrack";
                string binPath = $"{assetFolder}/{safeName}{ext}";
                manifest.binaryPackagePath = binPath;
                AetherBinaryAssetFormat.WritePackage(binPath, manifest);

                string manifestAssetPath = $"{assetFolder}/{safeName}_Manifest.asset";
                AssetDatabase.CreateAsset(manifest, manifestAssetPath);

                string prefabPath = $"{assetFolder}/{safeName}.prefab";
                GameObject savedPrefab = PrefabUtility.SaveAsPrefabAssetAndConnect(rootGo, prefabPath, InteractionMode.AutomatedAction);
                if (assetKind == AetherAssetKind.Car && savedPrefab != null)
                    RegisterCarInContentRegistry(safeName, savedPrefab, sourceDir);
                else if (assetKind == AetherAssetKind.Track)
                    RegisterTrackUiAssetsInContentRegistry(safeName, sourceDir);

                AssetDatabase.SaveAssets();
                AssetDatabase.Refresh();

                if (!spawnInActiveScene)
                    UnityEngine.Object.DestroyImmediate(rootGo);
                else
                {
                    Selection.activeGameObject = rootGo;
                    EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
                }

                EditorUtility.ClearProgressBar();

                statusLog =
                    $"SUCCESS! Compiled {assetKind} '{safeName}' into proprietary package:\n" +
                    $"• Binary: {binPath}\n" +
                    $"• Prefab: {prefabPath}\n" +
                    $"• Decoded Textures: {textureCache.Count} | Materials: {totalMaterials} | Meshes: {totalMeshes} | Physics Colliders: {totalColliders}\n" +
                    (assetKind == AetherAssetKind.Car
                        ? $"• Wheelbase: {manifest.carKinematics.WheelbaseM:F3}m | Front R: {manifest.carKinematics.FrontWheelRadiusM:F3}m | Rear R: {manifest.carKinematics.RearWheelRadiusM:F3}m\n• DriverSeatAnchor + W17DriverIKController + v3 AetherVehiclePhysics auto-wired!"
                        : $"• Timing Gates: {timingGates.Count} | Spawn/Pit Poses: {spawnPoses.Count} | Surfaces.ini Rules: {surfaceEntries.Count}");

                EditorUtility.DisplayDialog("Aether KN5 Studio — Compile Complete!", statusLog, "Awesome");
            }
            catch (Exception ex)
            {
                EditorUtility.ClearProgressBar();
                statusLog = $"Compile failed: {ex.Message}";
                Debug.LogException(ex);
                EditorUtility.DisplayDialog("Aether KN5 Studio Error", ex.Message, "OK");
            }
        }

        private static AetherCarKinematicsRecord WireCarOneClick(GameObject carRoot)
        {
            // Detect Formula 2026 vs FIA GT3 (Mid / Front-Mid / Rear-Engine) from car asset name
            VehiclePhysicsProfile detectedProfile = DetectCarPhysicsProfile(carRoot.name);
            float targetMass = detectedProfile == VehiclePhysicsProfile.Formula2026_W17 ? 768f
                : (detectedProfile == VehiclePhysicsProfile.Gt3_FrontMid ? 1315f
                : (detectedProfile == VehiclePhysicsProfile.Gt3_RearEngine ? 1285f : 1295f));

            // 1. Rigidbody (class-accurate FIA dry mass, continuous speculative collision)
            Rigidbody rb = carRoot.GetComponent<Rigidbody>();
            if (rb == null) rb = carRoot.AddComponent<Rigidbody>();
            rb.mass = targetMass;
            rb.useGravity = false; // Headless v3 AetherSimKernel integrates exact gravity
            rb.linearDamping = 0f;
            rb.angularDamping = 0.05f;
            rb.interpolation = RigidbodyInterpolation.Interpolate;
            rb.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;

            // 2. Attach unified v3-Kernel-ONLY AetherVehiclePhysics & set detected class profile
            AetherVehiclePhysics physics = carRoot.GetComponent<AetherVehiclePhysics>();
            if (physics == null) physics = carRoot.AddComponent<AetherVehiclePhysics>();
            SerializedObject physSo = new SerializedObject(physics);
            SerializedProperty pProf = physSo.FindProperty("physicsProfile");
            if (pProf != null) pProf.enumValueIndex = (int)detectedProfile;
            physSo.ApplyModifiedPropertiesWithoutUndo();

            // 3. Extract exact CAD wheel hubs & radii from WHEEL_LF/RF/LR/RR
            Transform wFL = FindByNames(carRoot.transform, "WHEEL_LF", "wheel_fl");
            Transform wFR = FindByNames(carRoot.transform, "WHEEL_RF", "wheel_fr");
            Transform wRL = FindByNames(carRoot.transform, "WHEEL_LR", "wheel_rl");
            Transform wRR = FindByNames(carRoot.transform, "WHEEL_RR", "wheel_rr");
            Transform steer = FindByNames(carRoot.transform, "STEER_HR", "STEER_LR", "steering_wheel");

            AetherCarKinematicsRecord kin = new AetherCarKinematicsRecord
            {
                WheelHubFL = wFL != null ? carRoot.transform.InverseTransformPoint(wFL.position) : new Vector3(-0.82f, 0.36f, 1.80f),
                WheelHubFR = wFR != null ? carRoot.transform.InverseTransformPoint(wFR.position) : new Vector3(0.82f, 0.36f, 1.80f),
                WheelHubRL = wRL != null ? carRoot.transform.InverseTransformPoint(wRL.position) : new Vector3(-0.80f, 0.36f, -1.60f),
                WheelHubRR = wRR != null ? carRoot.transform.InverseTransformPoint(wRR.position) : new Vector3(0.80f, 0.36f, -1.60f),
                FrontWheelRadiusM = EstimateWheelRadius(wFL, 0.3525f),
                RearWheelRadiusM = EstimateWheelRadius(wRL, 0.3550f),
                SteeringWheelPivotLocal = steer != null ? carRoot.transform.InverseTransformPoint(steer.position) : new Vector3(0f, 0.52f, 0.25f)
            };

            kin.WheelbaseM = Mathf.Abs(((kin.WheelHubFL.z + kin.WheelHubFR.z) * 0.5f) - ((kin.WheelHubRL.z + kin.WheelHubRR.z) * 0.5f));
            kin.FrontTrackWidthM = Mathf.Abs(kin.WheelHubFR.x - kin.WheelHubFL.x);
            kin.RearTrackWidthM = Mathf.Abs(kin.WheelHubRR.x - kin.WheelHubRL.x);

            // 4. Create DriverSeatAnchor (user only positions their driver model inside this anchor!)
            Transform seatAnchor = carRoot.transform.Find("DriverSeatAnchor");
            if (seatAnchor == null)
            {
                GameObject anchorGo = new GameObject("DriverSeatAnchor");
                anchorGo.transform.SetParent(carRoot.transform, false);
                Vector3 seatLocal = kin.SteeringWheelPivotLocal + new Vector3(0f, -0.22f, -0.46f);
                anchorGo.transform.localPosition = seatLocal;
                seatAnchor = anchorGo.transform;
            }
            kin.DriverSeatAnchorLocal = seatAnchor.localPosition;

            // 5. Attach & auto-wire W17DriverIKController so hands, shift paddles, and G-force helmet work immediately
            W17DriverIKController driverIk = carRoot.GetComponent<W17DriverIKController>();
            if (driverIk == null) driverIk = carRoot.AddComponent<W17DriverIKController>();
            SerializedObject ikSo = new SerializedObject(driverIk);
            SerializedProperty pVeh = ikSo.FindProperty("vehiclePhysics");
            if (pVeh != null) pVeh.objectReferenceValue = physics;
            SerializedProperty pSteer = ikSo.FindProperty("steeringWheel");
            if (pSteer != null && steer != null) pSteer.objectReferenceValue = steer;
            SerializedProperty pDriver = ikSo.FindProperty("driverRoot");
            if (pDriver != null) pDriver.objectReferenceValue = seatAnchor;
            ikSo.ApplyModifiedPropertiesWithoutUndo();

            // 6. Add clean aerodynamic chassis capsule/box collider (never raw high-poly mesh collider on car body)
            if (carRoot.GetComponent<BoxCollider>() == null)
            {
                BoxCollider chassisCol = carRoot.AddComponent<BoxCollider>();
                chassisCol.center = new Vector3(0f, 0.42f, 0.1f);
                chassisCol.size = new Vector3(Mathf.Max(1.6f, kin.FrontTrackWidthM * 0.96f), 0.52f, Mathf.Max(4.2f, kin.WheelbaseM + 1.55f));
            }

            return kin;
        }

        private static float EstimateWheelRadius(Transform wheelTransform, float fallback)
        {
            if (wheelTransform == null) return fallback;
            Bounds combined = new Bounds(wheelTransform.position, Vector3.zero);
            bool hasAny = false;
            foreach (MeshRenderer mr in wheelTransform.GetComponentsInChildren<MeshRenderer>(true))
            {
                if (!hasAny) { combined = mr.bounds; hasAny = true; }
                else combined.Encapsulate(mr.bounds);
            }
            if (!hasAny) return fallback;
            float r = combined.extents.y;
            return (r > 0.18f && r < 0.65f) ? r : fallback;
        }

        private static void BuildNodeHierarchyRecursive(
            AetherKn5Reader.Kn5Node node,
            Transform parent,
            Material[] unityMats,
            string meshFolder,
            AetherAssetKind kind,
            ref int totalMeshes,
            ref int totalColliders,
            List<AetherTimingGateRecord> timingGates,
            List<AetherSpawnPoseRecord> spawnPoses)
        {
            if (node == null) return;

            GameObject go = new GameObject(string.IsNullOrEmpty(node.Name) ? "Node" : node.Name);
            go.transform.SetParent(parent, false);
            go.SetActive(node.Active);

            if (node.NodeClass == AetherKn5Reader.Kn5NodeClass.Dummy)
            {
                AetherKn5Reader.DecomposeMatrix(node.LocalMatrix, out Vector3 pos, out Quaternion rot, out Vector3 scale);
                go.transform.localPosition = pos;
                go.transform.localRotation = rot;
                go.transform.localScale = scale;

                // Capture AC Track Spawns & Timing Markers
                if (kind == AetherAssetKind.Track)
                    RecordAcMarker(go.transform, timingGates, spawnPoses);
            }
            else if ((node.NodeClass == AetherKn5Reader.Kn5NodeClass.Mesh || node.NodeClass == AetherKn5Reader.Kn5NodeClass.SkinnedMesh)
                     && node.Positions != null && node.Positions.Length > 0 && node.Indices != null && node.Indices.Length >= 3)
            {
                Mesh mesh = new Mesh { name = go.name };
                if (node.Positions.Length > 65535)
                    mesh.indexFormat = IndexFormat.UInt32;
                mesh.vertices = node.Positions;
                mesh.normals = node.Normals;
                mesh.uv = node.UVs;
                mesh.tangents = node.Tangents;
                bool isSkinned = node.NodeClass == AetherKn5Reader.Kn5NodeClass.SkinnedMesh &&
                                 node.Bones != null && node.Bones.Count > 0 &&
                                 node.BoneWeights != null && node.BoneWeights.Length == node.Positions.Length;
                if (isSkinned)
                {
                    mesh.boneWeights = node.BoneWeights;
                    Matrix4x4[] bindPoses = new Matrix4x4[node.Bones.Count];
                    for (int b = 0; b < node.Bones.Count; b++)
                        bindPoses[b] = node.Bones[b].Transform;
                    mesh.bindposes = bindPoses;
                }
                mesh.triangles = node.Indices;
                mesh.RecalculateBounds();
                mesh.Optimize();

                bool needsCpuRead = go.name.IndexOf("mirror", StringComparison.OrdinalIgnoreCase) >= 0;

                string meshAssetPath = AssetDatabase.GenerateUniqueAssetPath($"{meshFolder}/{SanitizeName(go.name)}.asset");
                AssetDatabase.CreateAsset(mesh, meshAssetPath);
                totalMeshes++;

                Renderer rend;
                if (isSkinned)
                {
                    Transform boneRoot = new GameObject($"{go.name}_Bones").transform;
                    boneRoot.SetParent(go.transform, false);
                    Transform[] bones = new Transform[node.Bones.Count];
                    for (int b = 0; b < node.Bones.Count; b++)
                    {
                        GameObject bGo = new GameObject(string.IsNullOrEmpty(node.Bones[b].Name) ? $"Bone_{b}" : node.Bones[b].Name);
                        bGo.transform.SetParent(boneRoot, false);
                        Matrix4x4 inv = node.Bones[b].Transform.inverse;
                        bGo.transform.localPosition = inv.GetColumn(3);
                        bGo.transform.localRotation = inv.rotation;
                        bGo.transform.localScale = inv.lossyScale;
                        bones[b] = bGo.transform;
                    }
                    SkinnedMeshRenderer smr = go.AddComponent<SkinnedMeshRenderer>();
                    smr.sharedMesh = mesh;
                    smr.bones = bones;
                    smr.rootBone = bones[0];
                    smr.quality = SkinQuality.Auto;
                    smr.updateWhenOffscreen = false;
                    rend = smr;
                }
                else
                {
                    MeshFilter mf = go.AddComponent<MeshFilter>();
                    mf.sharedMesh = mesh;
                    rend = go.AddComponent<MeshRenderer>();
                }

                if (node.MaterialId >= 0 && node.MaterialId < unityMats.Length)
                    rend.sharedMaterial = unityMats[node.MaterialId];
                bool disableMobileShadow = kind == AetherAssetKind.Track &&
                    (go.name.IndexOf("ROAD", StringComparison.OrdinalIgnoreCase) >= 0 ||
                     go.name.IndexOf("KERB", StringComparison.OrdinalIgnoreCase) >= 0 ||
                     go.name.IndexOf("GRASS", StringComparison.OrdinalIgnoreCase) >= 0 ||
                     go.name.IndexOf("TREE", StringComparison.OrdinalIgnoreCase) >= 0 ||
                     go.name.IndexOf("BUSH", StringComparison.OrdinalIgnoreCase) >= 0);
                bool isAcHelperCube = kind == AetherAssetKind.Track && IsAcHelperMarkerName(go.name);
                rend.shadowCastingMode = (!disableMobileShadow && !isAcHelperCube && node.CastShadows) ? ShadowCastingMode.On : ShadowCastingMode.Off;
                rend.enabled = !isAcHelperCube && node.IsVisible && node.IsRenderable;

                if (node.LodIn > 0f && node.LodOut > node.LodIn)
                {
                    LODGroup lg = go.AddComponent<LODGroup>();
                    float screenRel = Mathf.Clamp(1f / Mathf.Max(1f, node.LodOut * 0.05f), 0.01f, 0.5f);
                    lg.SetLODs(new[] { new LOD(screenRel, new[] { rend }) });
                    lg.RecalculateBounds();
                }

                // Never enable BatchingStatic (prevents mobile tree stretching / UInt32 corruption)
                GameObjectUtility.SetStaticEditorFlags(go, kind == AetherAssetKind.Track ? StaticEditorFlags.OccludeeStatic : 0);

                bool isTrackPhysics = false;
                if (kind == AetherAssetKind.Track && rend is MeshRenderer mr)
                {
                    if (ConfigureTrackPhysicsNode(go, mr, mesh))
                    {
                        isTrackPhysics = true;
                        totalColliders++;
                    }
                }

                if (!isTrackPhysics && !needsCpuRead && !isSkinned)
                {
                    mesh.UploadMeshData(true);
                    EditorUtility.SetDirty(mesh);
                }
            }

            for (int c = 0; c < node.Children.Count; c++)
            {
                BuildNodeHierarchyRecursive(
                    node.Children[c], go.transform, unityMats, meshFolder, kind,
                    ref totalMeshes, ref totalColliders, timingGates, spawnPoses);
            }
        }

        private static bool ConfigureTrackPhysicsNode(GameObject go, MeshRenderer mr, Mesh mesh)
        {
            string upper = go.name.ToUpperInvariant();
            bool startsWithDigit = upper.Length > 1 && char.IsDigit(upper[0]);
            if (!startsWithDigit) return false;

            bool isWall = upper.Contains("WALL") || upper.Contains("BARRIER") || upper.Contains("GUARDRAIL") ||
                          upper.Contains("ARMCO") || upper.Contains("TYREWALL") || upper.Contains("TECPRO") ||
                          upper.Contains("SAFER") || upper.Contains("CATCHFENCE");
            bool isRoad = upper.Contains("ROAD") || upper.Contains("ASPHALT") || upper.Contains("PIT") ||
                          upper.Contains("TARMAC") || upper.Contains("RUNOFF") || upper.Contains("SURFACE") ||
                          (!isWall && upper.Contains("CONCRETE"));
            bool isKerb = upper.Contains("KERB") || upper.Contains("CURB");
            bool isGrass = upper.Contains("GRASS") || upper.Contains("SAND") || upper.Contains("GRAVEL") || upper.Contains("TURF") || upper.Contains("VERGE") || upper.Contains("ASTRO");

            if (!isRoad && !isKerb && !isGrass && !isWall)
                return false;

            MeshCollider mc = go.AddComponent<MeshCollider>();
            mc.sharedMesh = mesh;
            mc.convex = false;
            mc.cookingOptions = MeshColliderCookingOptions.CookForFasterSimulation |
                                MeshColliderCookingOptions.EnableMeshCleaning |
                                MeshColliderCookingOptions.WeldColocatedVertices;

            int layer = isWall ? LayerMask.NameToLayer("TrackBarrier") : LayerMask.NameToLayer("TrackSurface");
            if (layer >= 0) go.layer = layer;

            if (isWall && (upper.Contains("INVIS") || upper.Substring(1).StartsWith("WALL")))
                mr.enabled = false;

            return true;
        }

        private static bool IsAcHelperMarkerName(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            string u = name.Trim().ToUpperInvariant();
            return u.StartsWith("AC_START") || u.StartsWith("AC_PIT") || u.StartsWith("AC_HOTLAP") ||
                   u.StartsWith("AC_TIME") || u.StartsWith("AC_AB_") || u.StartsWith("AC_CREW") ||
                   u.StartsWith("AC_AUDIO") || u.StartsWith("AC_OPEN_") || u.StartsWith("1WALL");
        }

        private static void RecordAcMarker(Transform t, List<AetherTimingGateRecord> gates, List<AetherSpawnPoseRecord> spawns)
        {
            string u = t.name.ToUpperInvariant();
            if (u.StartsWith("AC_START_") || u.StartsWith("AC_PIT_") || u.StartsWith("AC_HOTLAP_START"))
            {
                spawns.Add(new AetherSpawnPoseRecord
                {
                    Name = t.name,
                    Position = t.position,
                    Rotation = t.rotation,
                    IsPitBox = u.StartsWith("AC_PIT_")
                });
            }
            else if (u.StartsWith("AC_TIME_") && u.EndsWith("_L"))
            {
                int sec = 0;
                if (u.Contains("_1_")) sec = 1;
                else if (u.Contains("_2_")) sec = 2;
                gates.Add(new AetherTimingGateRecord
                {
                    Name = t.name,
                    Center = t.position,
                    Forward = t.forward,
                    WidthMeters = 18f,
                    SectorIndex = sec
                });
            }
        }

        private static Material BuildMint3Material(
            AetherKn5Reader.Kn5Material kMat,
            Dictionary<string, Texture2D> textures,
            string matFolder,
            AetherAssetKind kind)
        {
            string shLower = (kMat.ShaderName ?? string.Empty).ToLowerInvariant();
            string matLower = (kMat.Name ?? string.Empty).ToLowerInvariant();

            Shader targetShader;
            bool isGenuineCutout = shLower.Contains("tree") || matLower.Contains("tree") ||
                                   matLower.Contains("foliage") || matLower.Contains("bush") ||
                                   matLower.Contains("leaf") || matLower.Contains("hedge");
            bool isSolidTerrain = !isGenuineCutout && (
                                  matLower.Contains("grass") || matLower.Contains("gravel") ||
                                  matLower.Contains("sand") || matLower.Contains("verge") ||
                                  matLower.Contains("meadow") || matLower.Contains("terrain") ||
                                  matLower.Contains("ground") || matLower.Contains("field") ||
                                  matLower.Contains("soil") || matLower.Contains("mud") ||
                                  matLower.Contains("asphalt") || matLower.Contains("road") ||
                                  matLower.Contains("tarmac") || matLower.Contains("kerb") ||
                                  matLower.Contains("curb") || matLower.Contains("runoff") ||
                                  matLower.Contains("concrete") || matLower.Contains("barrier") ||
                                  matLower.Contains("wall") || shLower.Contains("multilayer"));
            bool isFoliage = isGenuineCutout && !isSolidTerrain;
            bool isCarLivery = kind == AetherAssetKind.Car && (shLower.Contains("damage_dirt") || shLower.Contains("carpaint") || matLower.Contains("body") || matLower.Contains("livery") || matLower.Contains("paint"));
            bool isTrackRoad = kind == AetherAssetKind.Track && (shLower.Contains("multilayer") || matLower.Contains("asphalt") || matLower.Contains("road") || matLower.Contains("tarmac"));

            if (isFoliage)
                targetShader = Shader.Find("Aether/Foliage_URP") ?? Shader.Find("Universal Render Pipeline/Lit");
            else if (isCarLivery)
                targetShader = Shader.Find("Aether/CarLivery_URP") ?? Shader.Find("Universal Render Pipeline/Lit");
            else if (isTrackRoad)
                targetShader = Shader.Find("Universal Render Pipeline/Lit"); // Ready for AetherTextureArrayBaker upgrade
            else
                targetShader = Shader.Find("Universal Render Pipeline/Lit");

            Material mat = new Material(targetShader) { name = string.IsNullOrEmpty(kMat.Name) ? "Kn5Mat" : kMat.Name };

            Texture2D diff = LookupTex(textures, kMat.GetTexture("txDiffuse"));
            Texture2D norm = LookupTex(textures, kMat.GetTexture("txNormal")) ?? LookupTex(textures, kMat.GetTexture("txDetailNM"));
            Texture2D maps = LookupTex(textures, kMat.GetTexture("txMaps"));

            if (diff != null && mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", diff);
            if (norm != null && mat.HasProperty("_BumpMap"))
            {
                mat.SetTexture("_BumpMap", norm);
                mat.EnableKeyword("_NORMALMAP");
            }
            // Note: AC txMaps encodes (Specular, Gloss, SunSpec), NOT URP (Metallic, _, _, Smoothness).
            // Binding txMaps directly to _MetallicGlossMap produces wrong PBR response.
            if (maps != null && isCarLivery && mat.HasProperty("_MetallicGlossMap"))
                Debug.Log($"[AetherKn5Studio] Skipped binding incompatible AC txMaps '{maps.name}' to _MetallicGlossMap on '{mat.name}'.");

            float ksSpec = Mathf.Clamp01(kMat.GetFloat("ksSpecular", 0.25f));
            float ksSpecExp = kMat.GetFloat("ksSpecularEXP", 30f);
            float smoothness = Mathf.Clamp(Mathf.Log(Mathf.Max(1f, ksSpecExp), 256f), 0.12f, 0.92f);

            if (isFoliage)
            {
                if (mat.HasProperty("_Cutoff")) mat.SetFloat("_Cutoff", 0.42f);
                if (mat.HasProperty("_WindSpeed")) mat.SetFloat("_WindSpeed", 1.35f);
                if (mat.HasProperty("_WindAmplitude")) mat.SetFloat("_WindAmplitude", 0.08f);
            }
            else if (isCarLivery)
            {
                if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", Mathf.Clamp(ksSpec * 0.6f, 0.18f, 0.45f));
                if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", Mathf.Max(0.78f, smoothness));
                if (mat.HasProperty("_ClearcoatMask")) mat.SetFloat("_ClearcoatMask", 0.90f);
                if (mat.HasProperty("_ClearcoatSmoothness")) mat.SetFloat("_ClearcoatSmoothness", 0.95f);
            }
            else
            {
                if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", smoothness);
                if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", ksSpec * 0.2f);
                if (kMat.BlendMode == AetherKn5Reader.Kn5BlendMode.AlphaBlend || shLower.Contains("windscreen") || shLower.Contains("glass"))
                {
                    mat.SetFloat("_Surface", 1f);
                    mat.SetFloat("_Blend", 0f);
                    if (mat.HasProperty("_SrcBlend")) mat.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
                    if (mat.HasProperty("_DstBlend")) mat.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
                    if (mat.HasProperty("_SrcBlendAlpha")) mat.SetInt("_SrcBlendAlpha", (int)BlendMode.One);
                    if (mat.HasProperty("_DstBlendAlpha")) mat.SetInt("_DstBlendAlpha", (int)BlendMode.OneMinusSrcAlpha);
                    if (mat.HasProperty("_ZWrite")) mat.SetInt("_ZWrite", 0);
                    mat.SetOverrideTag("RenderType", "Transparent");
                    mat.renderQueue = (int)RenderQueue.Transparent;
                    mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                }
                else if (!isSolidTerrain && (kMat.AlphaTested || kMat.BlendMode == AetherKn5Reader.Kn5BlendMode.AlphaToCoverage))
                {
                    mat.SetFloat("_AlphaClip", 1f);
                    mat.SetFloat("_Cutoff", 0.45f);
                    if (mat.HasProperty("_Cull")) mat.SetInt("_Cull", (int)CullMode.Off);
                    mat.SetOverrideTag("RenderType", "TransparentCutout");
                    mat.renderQueue = (int)RenderQueue.AlphaTest;
                    mat.EnableKeyword("_ALPHATEST_ON");
                }
            }

            string matPath = AssetDatabase.GenerateUniqueAssetPath($"{matFolder}/{SanitizeName(mat.name)}.mat");
            AssetDatabase.CreateAsset(mat, matPath);
            return mat;
        }

        private void ConfigureImportedTexture(string assetPath, bool isNormal, bool isLinear)
        {
            TextureImporter ti = AssetImporter.GetAtPath(assetPath) as TextureImporter;
            if (ti == null) return;

            bool isHeroCar = assetPath.IndexOf("/Cars/", StringComparison.OrdinalIgnoreCase) >= 0;
            ti.textureType = isNormal ? TextureImporterType.NormalMap : TextureImporterType.Default;
            ti.sRGBTexture = !isLinear;
            ti.isReadable = false;
            ti.mipmapEnabled = true;
            ti.streamingMipmaps = true;
            ti.anisoLevel = isNormal ? 4 : 8;
            ti.maxTextureSize = maxTextureSize;

            if (mobileAstcOverrides)
            {
                TextureImporterFormat astcFmt = (isNormal || isHeroCar) ? TextureImporterFormat.ASTC_4x4 : TextureImporterFormat.ASTC_6x6;
                ti.SetPlatformTextureSettings(new TextureImporterPlatformSettings
                {
                    name = "Android",
                    overridden = true,
                    maxTextureSize = maxTextureSize,
                    format = astcFmt,
                    textureCompression = TextureImporterCompression.Compressed,
                    compressionQuality = 75
                });
                ti.SetPlatformTextureSettings(new TextureImporterPlatformSettings
                {
                    name = "iPhone",
                    overridden = true,
                    maxTextureSize = maxTextureSize,
                    format = astcFmt,
                    textureCompression = TextureImporterCompression.Compressed,
                    compressionQuality = 75
                });
                ti.SetPlatformTextureSettings(new TextureImporterPlatformSettings
                {
                    name = "Standalone",
                    overridden = true,
                    maxTextureSize = maxTextureSize,
                    format = isNormal ? TextureImporterFormat.BC5 : TextureImporterFormat.BC7,
                    textureCompression = TextureImporterCompression.Compressed,
                    compressionQuality = 75
                });
            }

            ti.SaveAndReimport();
        }

        private static Texture2D LookupTex(Dictionary<string, Texture2D> cache, string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            return cache.TryGetValue(name, out Texture2D tex) ? tex : null;
        }

        private static HashSet<string> CollectNormalMapNames(List<(AetherKn5Reader.Kn5File kn5, Vector3, Vector3)> files)
        {
            HashSet<string> set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var f in files)
            {
                foreach (var mat in f.kn5.Materials)
                {
                    foreach (var map in mat.TextureMappings)
                    {
                        if (map.SamplerName.IndexOf("Normal", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            map.SamplerName.IndexOf("NM", StringComparison.OrdinalIgnoreCase) >= 0)
                            set.Add(map.TextureName);
                    }
                }
            }
            return set;
        }

        private static HashSet<string> CollectLinearMapNames(List<(AetherKn5Reader.Kn5File kn5, Vector3, Vector3)> files)
        {
            HashSet<string> set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var f in files)
            {
                foreach (var mat in f.kn5.Materials)
                {
                    foreach (var map in mat.TextureMappings)
                    {
                        string sn = map.SamplerName;
                        if (sn.Equals("txMaps", StringComparison.OrdinalIgnoreCase) ||
                            sn.Equals("txMask", StringComparison.OrdinalIgnoreCase) ||
                            sn.IndexOf("Gloss", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            sn.IndexOf("Rough", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            sn.IndexOf("AO", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            sn.IndexOf("Detail", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            sn.IndexOf("Specular", StringComparison.OrdinalIgnoreCase) >= 0)
                            set.Add(map.TextureName);
                    }
                }
            }
            return set;
        }

        private static AetherAssetKind DetectCarVsTrack(List<(AetherKn5Reader.Kn5File kn5, Vector3, Vector3)> files)
        {
            foreach (var f in files)
            {
                if (HasNodeNamed(f.kn5.RootNode, "WHEEL_LF") || HasNodeNamed(f.kn5.RootNode, "STEER_HR") || HasNodeNamed(f.kn5.RootNode, "COCKPIT_HR"))
                    return AetherAssetKind.Car;
            }
            return AetherAssetKind.Track;
        }

        private static bool HasNodeNamed(AetherKn5Reader.Kn5Node node, string name)
        {
            if (node == null) return false;
            if (string.Equals(node.Name, name, StringComparison.OrdinalIgnoreCase)) return true;
            for (int i = 0; i < node.Children.Count; i++)
                if (HasNodeNamed(node.Children[i], name)) return true;
            return false;
        }

        private static void TryLoadSurfacesIni(string dir, List<AetherKn5Reader.AcSurfaceEntry> dst)
        {
            if (string.IsNullOrEmpty(dir)) return;
            string[] candidates =
            {
                Path.Combine(dir, "data", "surfaces.ini"),
                Path.Combine(dir, "surfaces.ini")
            };
            foreach (string c in candidates)
            {
                if (File.Exists(c))
                {
                    dst.AddRange(AetherKn5Reader.ParseSurfacesIni(c));
                    return;
                }
            }
        }

        private static Transform FindByNames(Transform root, params string[] names)
        {
            foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
            {
                for (int i = 0; i < names.Length; i++)
                    if (string.Equals(t.name, names[i], StringComparison.OrdinalIgnoreCase))
                        return t;
            }
            return null;
        }

        private static void EnsureAssetFolder(string folderPath)
        {
            string[] parts = folderPath.Split('/');
            string cur = parts[0];
            for (int i = 1; i < parts.Length; i++)
            {
                string next = cur + "/" + parts[i];
                if (!AssetDatabase.IsValidFolder(next))
                    AssetDatabase.CreateFolder(cur, parts[i]);
                cur = next;
            }
        }


        private static void RegisterCarInContentRegistry(string carId, GameObject carPrefab, string sourceDir)
        {
            AetherContentRegistry reg = EnsureContentRegistryAsset();

            // Ingest official Assetto Corsa car UI & skin preview assets:
            //   ui/ui_car.json, ui/badge.png, skins/<first_skin>/preview.jpg (or .png), skins/<first_skin>/livery.png
            string displayName = carId.Replace("_", " ");
            string brand = "";
            string uiBhp = "", uiWeight = "", uiClass = "";

            string uiCarJsonPath = FindFirstExistingFile(sourceDir, "ui/ui_car.json", "../ui/ui_car.json");
            if (!string.IsNullOrEmpty(uiCarJsonPath))
            {
                string json = File.ReadAllText(uiCarJsonPath);
                string jName = ExtractJsonString(json, "name");
                string jBrand = ExtractJsonString(json, "brand");
                string jClass = ExtractJsonString(json, "class");
                uiBhp = ExtractJsonString(json, "bhp");
                uiWeight = ExtractJsonString(json, "weight");
                if (!string.IsNullOrEmpty(jName)) displayName = jName;
                if (!string.IsNullOrEmpty(jBrand)) brand = jBrand;
                if (!string.IsNullOrEmpty(jClass)) uiClass = jClass;
            }

            string badgeSrc = FindFirstExistingFile(sourceDir, "ui/badge.png", "../ui/badge.png");
            string badgeRes = CopyAcUiSpriteToResources(badgeSrc, "Assets/Resources/AetherCars", $"{carId}_badge");

            string previewSrc = FindFirstSkinImage(sourceDir, "preview.jpg", "preview.png");
            if (string.IsNullOrEmpty(previewSrc))
                previewSrc = FindFirstExistingFile(sourceDir, "ui/preview.jpg", "ui/preview.png");
            string previewRes = CopyAcUiSpriteToResources(previewSrc, "Assets/Resources/AetherCars", $"{carId}_preview");

            string liverySrc = FindFirstSkinImage(sourceDir, "livery.png", "livery.jpg");
            string liveryRes = CopyAcUiSpriteToResources(liverySrc, "Assets/Resources/AetherCars", $"{carId}_livery");

            VehiclePhysicsProfile prof = DetectCarPhysicsProfile(carId + " " + displayName + " " + uiClass);
            bool isGt3 = prof != VehiclePhysicsProfile.Formula2026_W17;
            string powerSpec = (!string.IsNullOrEmpty(uiBhp) || !string.IsNullOrEmpty(uiWeight))
                ? $"{(string.IsNullOrEmpty(uiWeight) ? (isGt3 ? "1295 kg" : "768 kg") : uiWeight)}  •  {(string.IsNullOrEmpty(uiBhp) ? (isGt3 ? "580 bhp" : "1000 bhp") : uiBhp)}"
                : (isGt3 ? "1295 kg  •  430 kW BoP ICE  •  3.01 kg/kW" : "768 kg  •  400 kW ICE + 350 kW MGU-K  •  1.02 kg/kW");

            AetherRegisteredCar existing = reg.FindCar(carId);
            if (existing != null)
            {
                existing.carPrefab = carPrefab;
                if (!string.IsNullOrEmpty(displayName)) existing.displayName = displayName;
                if (!string.IsNullOrEmpty(brand)) existing.brand = brand;
                if (!string.IsNullOrEmpty(previewRes)) existing.previewResourcePath = previewRes;
                if (!string.IsNullOrEmpty(badgeRes)) existing.badgeResourcePath = badgeRes;
                if (!string.IsNullOrEmpty(liveryRes)) existing.liveryResourcePath = liveryRes;
                existing.powerWeightSpec = powerSpec;
            }
            else
            {
                reg.cars.Add(new AetherRegisteredCar
                {
                    carId = carId,
                    displayName = displayName,
                    brand = brand,
                    carClass = isGt3 ? "FIA GT3" : "F1 2026",
                    powerWeightSpec = powerSpec,
                    drivetrainSpec = isGt3 ? "RWD  •  6-Speed Sequential  •  Bosch ABS/TC" : "RWD  •  8-Speed Seamless (15 ms)  •  Active Aero Z/X",
                    previewResourcePath = previewRes,
                    badgeResourcePath = badgeRes,
                    liveryResourcePath = liveryRes,
                    carPrefab = carPrefab
                });
            }
            EditorUtility.SetDirty(reg);
        }

        private static void RegisterTrackUiAssetsInContentRegistry(string trackSafeName, string sourceDir)
        {
            AetherContentRegistry reg = EnsureContentRegistryAsset();

            // Ingest official Assetto Corsa track UI & minimap assets:
            //   map.png, data/map.ini, ui/preview.png (or .jpg), ui/outline.png, ui/ui_track.json
            string mapSrc = FindFirstExistingFile(sourceDir, "map.png", "../map.png");
            string mapRes = CopyAcUiSpriteToResources(mapSrc, "Assets/Resources/AetherTracks", $"{trackSafeName}_map");

            string previewSrc = FindFirstExistingFile(sourceDir, "ui/preview.png", "ui/preview.jpg", "../ui/preview.png", "../ui/preview.jpg");
            string previewRes = CopyAcUiSpriteToResources(previewSrc, "Assets/Resources/AetherTracks", $"{trackSafeName}_preview");

            string outlineSrc = FindFirstExistingFile(sourceDir, "ui/outline.png", "../ui/outline.png");
            string outlineRes = CopyAcUiSpriteToResources(outlineSrc, "Assets/Resources/AetherTracks", $"{trackSafeName}_outline");

            string displayName = trackSafeName.Replace("_", " ");
            string country = "Circuit";
            string length = "Custom";
            string corners = "AC Circuit";

            string uiTrackJsonPath = FindFirstExistingFile(sourceDir, "ui/ui_track.json", "../ui/ui_track.json");
            if (!string.IsNullOrEmpty(uiTrackJsonPath))
            {
                string json = File.ReadAllText(uiTrackJsonPath);
                string jName = ExtractJsonString(json, "name");
                string jCountry = ExtractJsonString(json, "country");
                string jLen = ExtractJsonString(json, "length");
                string jPits = ExtractJsonString(json, "pitboxes");
                if (!string.IsNullOrEmpty(jName)) displayName = jName;
                if (!string.IsNullOrEmpty(jCountry)) country = jCountry;
                if (!string.IsNullOrEmpty(jLen)) length = jLen.EndsWith("m") || jLen.Contains("km") ? jLen : (jLen + " m");
                if (!string.IsNullOrEmpty(jPits)) corners = $"{jPits} Pitboxes";
            }

            // Parse exact Kunos data/map.ini projection parameters (including layout subfolders)
            bool hasMapIni = false;
            float mW = 0f, mH = 0f, mX = 0f, mZ = 0f, mScale = 1f, mMargin = 20f;
            string mapIniPath = FindFirstExistingFile(sourceDir, "data/map.ini", "../data/map.ini");
            if (string.IsNullOrEmpty(mapIniPath) && !string.IsNullOrEmpty(sourceDir) && Directory.Exists(sourceDir))
            {
                try
                {
                    foreach (string sub in Directory.GetDirectories(sourceDir))
                    {
                        string cand = Path.Combine(sub, "data", "map.ini");
                        if (File.Exists(cand)) { mapIniPath = cand; break; }
                    }
                }
                catch (Exception ex) { Debug.LogWarning($"[AetherKn5Studio] Failed scanning map.ini under '{sourceDir}': {ex.Message}"); }
            }
            if (!string.IsNullOrEmpty(mapIniPath))
            {
                foreach (string rawLine in File.ReadAllLines(mapIniPath))
                {
                    string line = rawLine.Trim();
                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;
                    string k = line.Substring(0, eq).Trim().ToUpperInvariant();
                    string vStr = line.Substring(eq + 1).Split(';')[0].Trim();
                    if (!float.TryParse(vStr, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float fv))
                        continue;
                    if (k == "WIDTH") { mW = fv; hasMapIni = true; }
                    else if (k == "HEIGHT") { mH = fv; hasMapIni = true; }
                    else if (k == "X_OFFSET") mX = fv;
                    else if (k == "Z_OFFSET") mZ = fv;
                    else if (k == "SCALE_FACTOR") mScale = Mathf.Max(0.001f, fv);
                    else if (k == "MARGIN") mMargin = fv;
                }
            }

            AetherRegisteredTrack existing = reg.FindTrackByScene(trackSafeName);
            if (existing == null)
            {
                existing = new AetherRegisteredTrack
                {
                    sceneName = trackSafeName,
                    displayName = displayName,
                    country = country,
                    circuitLength = length,
                    cornersLabel = corners
                };
                reg.tracks.Add(existing);
            }
            else
            {
                if (!string.IsNullOrEmpty(displayName)) existing.displayName = displayName;
                if (!string.IsNullOrEmpty(country)) existing.country = country;
                if (!string.IsNullOrEmpty(length)) existing.circuitLength = length;
                if (!string.IsNullOrEmpty(corners)) existing.cornersLabel = corners;
            }

            if (!string.IsNullOrEmpty(mapRes)) existing.mapResourcePath = mapRes;
            if (!string.IsNullOrEmpty(previewRes)) existing.previewResourcePath = previewRes;
            if (!string.IsNullOrEmpty(outlineRes)) existing.outlineResourcePath = outlineRes;
            if (hasMapIni)
            {
                existing.hasMapIni = true;
                existing.mapWidth = mW;
                existing.mapHeight = mH;
                existing.mapXOffset = mX;
                existing.mapZOffset = mZ;
                existing.mapScaleFactor = mScale;
                existing.mapMargin = mMargin;
            }
            EditorUtility.SetDirty(reg);
        }

        private static AetherContentRegistry EnsureContentRegistryAsset()
        {
            EnsureAssetFolder("Assets/Resources");
            const string regPath = "Assets/Resources/AetherContentRegistry.asset";
            AetherContentRegistry reg = AssetDatabase.LoadAssetAtPath<AetherContentRegistry>(regPath);
            if (reg == null)
            {
                reg = ScriptableObject.CreateInstance<AetherContentRegistry>();
                AssetDatabase.CreateAsset(reg, regPath);
            }
            return reg;
        }

        private static string FindFirstExistingFile(string baseDir, params string[] relativeCandidates)
        {
            if (string.IsNullOrEmpty(baseDir)) return string.Empty;
            for (int i = 0; i < relativeCandidates.Length; i++)
            {
                try
                {
                    string full = Path.GetFullPath(Path.Combine(baseDir, relativeCandidates[i]));
                    if (File.Exists(full)) return full;
                }
                catch (Exception ex) { Debug.LogWarning($"[AetherKn5Studio] Failed checking candidate path under '{baseDir}': {ex.Message}"); }
            }
            // Check 1-level layout subfolders under ui/ (common for multi-layout AC tracks)
            try
            {
                string uiDir = Path.Combine(baseDir, "ui");
                if (Directory.Exists(uiDir))
                {
                    foreach (string sub in Directory.GetDirectories(uiDir))
                    {
                        for (int i = 0; i < relativeCandidates.Length; i++)
                        {
                            string fileName = Path.GetFileName(relativeCandidates[i]);
                            string cand = Path.Combine(sub, fileName);
                            if (File.Exists(cand)) return cand;
                        }
                    }
                }
            }
            catch (Exception ex) { Debug.LogWarning($"[AetherKn5Studio] Failed scanning ui subfolders under '{baseDir}': {ex.Message}"); }
            return string.Empty;
        }

        private static string FindFirstSkinImage(string carDir, params string[] fileNames)
        {
            if (string.IsNullOrEmpty(carDir)) return string.Empty;
            try
            {
                string skinsDir = Path.Combine(carDir, "skins");
                if (!Directory.Exists(skinsDir)) return string.Empty;
                string[] skinFolders = Directory.GetDirectories(skinsDir);
                Array.Sort(skinFolders, StringComparer.OrdinalIgnoreCase);
                for (int s = 0; s < skinFolders.Length; s++)
                {
                    for (int f = 0; f < fileNames.Length; f++)
                    {
                        string p = Path.Combine(skinFolders[s], fileNames[f]);
                        if (File.Exists(p)) return p;
                    }
                }
            }
            catch (Exception ex) { Debug.LogWarning($"[AetherKn5Studio] Failed scanning skin images under '{carDir}': {ex.Message}"); }
            return string.Empty;
        }

        private static string CopyAcUiSpriteToResources(string sourceFile, string targetAssetFolder, string targetBaseName)
        {
            if (string.IsNullOrEmpty(sourceFile) || !File.Exists(sourceFile)) return string.Empty;
            EnsureAssetFolder(targetAssetFolder);
            string ext = Path.GetExtension(sourceFile).ToLowerInvariant();
            if (ext != ".png" && ext != ".jpg" && ext != ".jpeg") return string.Empty;

            string assetPath = $"{targetAssetFolder}/{targetBaseName}{ext}";
            string fullDst = Path.Combine(Application.dataPath.Substring(0, Application.dataPath.Length - "Assets".Length), assetPath);
            File.Copy(sourceFile, fullDst, overwrite: true);
            AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceSynchronousImport);

            TextureImporter ti = AssetImporter.GetAtPath(assetPath) as TextureImporter;
            if (ti != null)
            {
                ti.textureType = TextureImporterType.Sprite;
                ti.spriteImportMode = SpriteImportMode.Single;
                ti.mipmapEnabled = false;
                ti.npotScale = TextureImporterNPOTScale.None;
                ti.alphaIsTransparency = true;
                ti.textureCompression = TextureImporterCompression.Compressed;
                ti.maxTextureSize = 1024;
                ti.SetPlatformTextureSettings(new TextureImporterPlatformSettings
                {
                    name = "Android",
                    overridden = true,
                    maxTextureSize = 1024,
                    format = TextureImporterFormat.ASTC_4x4,
                    compressionQuality = 60,
                    textureCompression = TextureImporterCompression.Compressed
                });
                ti.SetPlatformTextureSettings(new TextureImporterPlatformSettings
                {
                    name = "iPhone",
                    overridden = true,
                    maxTextureSize = 1024,
                    format = TextureImporterFormat.ASTC_4x4,
                    compressionQuality = 60,
                    textureCompression = TextureImporterCompression.Compressed
                });
                ti.SaveAndReimport();
            }

            // Return Resources-relative path without extension
            const string prefix = "Assets/Resources/";
            string rel = assetPath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                ? assetPath.Substring(prefix.Length)
                : assetPath;
            int dot = rel.LastIndexOf('.');
            return dot > 0 ? rel.Substring(0, dot) : rel;
        }

        private static string ExtractJsonString(string json, string key)
        {
            if (string.IsNullOrEmpty(json) || string.IsNullOrEmpty(key)) return string.Empty;
            string pat = "\"" + Regex.Escape(key) + "\"\\s*:\\s*\"([^\"]+)\"";
            Match m = Regex.Match(json, pat, RegexOptions.IgnoreCase);
            return m.Success ? m.Groups[1].Value.Trim() : string.Empty;
        }

        private static VehiclePhysicsProfile DetectCarPhysicsProfile(string name)
        {
            if (string.IsNullOrEmpty(name)) return VehiclePhysicsProfile.Formula2026_W17;
            string n = name.ToLowerInvariant();
            if (n.Contains("911") || n.Contains("992") || n.Contains("porsche"))
                return VehiclePhysicsProfile.Gt3_RearEngine;
            if (n.Contains("amg_gt") || n.Contains("m4") || n.Contains("m6") || n.Contains("vantage") || n.Contains("aston") || n.Contains("mustang") || n.Contains("lexus") || n.Contains("rcf") || n.Contains("bentley"))
                return VehiclePhysicsProfile.Gt3_FrontMid;
            if (n.Contains("gt3") || n.Contains("296") || n.Contains("488") || n.Contains("huracan") || n.Contains("720s") || n.Contains("r8") || n.Contains("nsx") || n.Contains("corvette") || n.Contains("c8"))
                return VehiclePhysicsProfile.Gt3_MidEngine;
            return VehiclePhysicsProfile.Formula2026_W17;
        }

        private static string SanitizeName(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "Asset";
            char[] invalid = Path.GetInvalidFileNameChars();
            string s = raw;
            for (int i = 0; i < invalid.Length; i++) s = s.Replace(invalid[i], '_');
            return s.Replace(' ', '_').Replace('.', '_');
        }
    }
}
#endif
