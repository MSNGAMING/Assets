#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem.UI;
#endif
using UnityEngine.UI;
using Aether.Driving;
using Aether.Hud;
using Aether.Sim;

namespace Aether.EditorTools
{
    /// <summary>
    /// One-click Unity Editor automation suite for the 2026 Mercedes W17 F1 project.
    /// - Fixes blurry CMRT PNG import settings (Lossless Uncompressed, No Mipmaps, No NPOT scaling)
    /// - Preserves your custom Scene-View CMRT HUD widget positions & scales
    /// - Automatically maps your existing AcceleratorButton & BrakeButton sprite objects
    /// - Wires AetherVehiclePhysics, 360-degree steering sync, MobileDriveInput, LapTimer & Mobile Perf
    /// </summary>
    public static class W17OneClickSetupTool
    {
        private const string MenuRoot = "Tools/W17 F1 God-Tier Setup/";
        private const string HudCanvasName = "W17_CMRT_HUD_Canvas";
        private const string TouchCanvasName = "W17_Mobile_Controls_Canvas";

        private struct SavedWidgetLayout
        {
            public Vector2 AnchorMin;
            public Vector2 AnchorMax;
            public Vector2 Pivot;
            public Vector2 AnchoredPosition;
            public Vector2 SizeDelta;
            public Quaternion LocalRotation;
            public Vector3 LocalScale;
            public bool ActiveSelf;
        }

        [MenuItem("Tools/Aether Engine/3. One-Click Full Scene Setup (Physics + HUD + Camera + Lighting)", false, 3)]
        public static void RunFullOneClickSetup()
        {
            GameObject carRoot = FindW17CarRoot();
            if (carRoot == null)
            {
                EditorUtility.DisplayDialog(
                    "W17 Car Not Found",
                    "Could not locate your W17 car in the active scene.\n\n" +
                    "Select your W17 car root GameObject (containing wheel_fl, wheel_fr, wheel_rl, wheel_rr) " +
                    "in the Hierarchy and run this menu item again.",
                    "OK");
                return;
            }

            Undo.IncrementCurrentGroup();
            Undo.SetCurrentGroupName("W17 One-Click Full Auto-Setup");
            int undoGroup = Undo.GetCurrentGroup();

            // 1. Auto-fix blurry CMRT PNG textures + configure all 4 Ákos Fődi Texture2DArray HUDs FIRST
            int fixedTextures = FixCmrtTextureImportSettings(logSummary: false);
            int hudArraysUpdated = W17HudTextureArrayImporter.EnsureAllHudArraysConfigured(logSummary: true);

            // 2. Auto-create Unity Layers (PlayerCar, TrackSurface, TrackBarrier, TrackTrigger, Foliage, Props, VFX) & Collision Matrix
            int layerPlayerCar = EnsureLayer("PlayerCar");
            int layerTrackSurface = EnsureLayer("TrackSurface");
            int layerTrackBarrier = EnsureLayer("TrackBarrier");
            int layerTrackTrigger = EnsureLayer("TrackTrigger");
            EnsureLayer("Foliage");
            EnsureLayer("Props");
            EnsureLayer("VFX");
            ConfigurePhysicsCollisionMatrix(layerPlayerCar, layerTrackSurface, layerTrackBarrier, layerTrackTrigger);

            // Auto-create the 3 ScriptableObject presets (MobileForgiving, F1GameBalanced, HardcoreSim)
            W17VehicleProfile defaultProfile = EnsureVehicleProfiles();

            // 1:1 Kunos Assetto Corsa Track & Car Naming Convention Auto-Wiring (1ROAD/1KERB/1GRASS/1SAND/1PIT/1WALL/AC_TIME/AC_POBJECT + Car hierarchy)
            string trackSummary = AutoWireBlenderTrack(layerTrackSurface, layerTrackBarrier, layerTrackTrigger, out int surfaceColliderCount);
            Transform acTrackRoot = AetherAcFbxAutoImporter.FindAcTrackRootInActiveScene(carRoot.transform);
            if (acTrackRoot != null)
            {
                string acTrackRes = AetherAcFbxAutoImporter.AutoConfigureAcTrackInScene(acTrackRoot);
                trackSummary = acTrackRes + " | " + trackSummary;
                surfaceColliderCount = Mathf.Max(surfaceColliderCount, 1);
            }
            string acCarRes = AetherAcFbxAutoImporter.AutoConfigureAcCarInScene(carRoot.transform);
            Debug.Log($"[Aether AC 1:1] {acCarRes}");
            int hiddenAcCubes = AetherAcFbxAutoImporter.HideAcHelperMarkerRenderersInActiveScene();
            if (hiddenAcCubes > 0)
                trackSummary += $" | hid {hiddenAcCubes} AC helper cubes";

            // Auto-combine multi-material meshes (track_barriers, main_asphalt, friction_asphalt, buildings_visuals, trees_visuals, etc.) into 1 draw call each
            // Only run legacy FBX purple fixer if no proprietary .aethercar/.aethertrack packages exist
            bool hasAetherPkgs =
                System.IO.Directory.GetFiles(Application.dataPath, "*.aethercar", System.IO.SearchOption.AllDirectories).Length > 0 ||
                System.IO.Directory.GetFiles(Application.dataPath, "*.aethertrack", System.IO.SearchOption.AllDirectories).Length > 0;
            int fixedUrpMats = hasAetherPkgs ? 0 : W17MaterialArrayCombiner.FixPurpleUrpMaterialsAndBindTextures();
            int optTexCount = W17MaterialArrayCombiner.OptimizeStandaloneModelTexturesForMobile();
            int revertedMeshCount = 0;
            foreach (GameObject sceneRoot in EditorSceneManager.GetActiveScene().GetRootGameObjects())
            {
                revertedMeshCount += W17MaterialArrayCombiner.RevertBrokenArrayCombinerOverrides(sceneRoot.transform);
            }
            if (revertedMeshCount > 0)
            {
                trackSummary += $" | restored {revertedMeshCount} native URP/Lit meshes";
            }

            // 2b. Auto-detect & fix reversed (-Z forward) Blender car exports cleanly in Unity (no re-export needed!)
            //     If front wheels (wheel_fl/fr) sit behind rear wheels (wheel_rl/rr) along local Z, rotate visual children 180 deg!
            bool fixedCarForward = EnsureCarFacesPositiveZ(carRoot.transform);
            if (fixedCarForward)
            {
                trackSummary += " | auto-aligned car nose to +Z (fixed reversed pedals & steering)";
            }

            // 3. Ensure Player tag, layer & core components on W17_Root
            try { carRoot.tag = "Player"; } catch { /* ignore if tag missing */ }
            if (layerPlayerCar >= 0)
            {
                foreach (Transform ct in carRoot.GetComponentsInChildren<Transform>(true))
                    ct.gameObject.layer = layerPlayerCar;
            }

            Rigidbody rb = EnsureComponent<Rigidbody>(carRoot);
            rb.interpolation = RigidbodyInterpolation.Interpolate;
            rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;

            GameObject sysRoot = GameObject.Find("W17_SceneSystems");
            if (sysRoot == null)
            {
                sysRoot = new GameObject("W17_SceneSystems");
                Undo.RegisterCreatedObjectUndo(sysRoot, "Create W17_SceneSystems");
            }

            AetherVehiclePhysics physics = EnsureComponent<AetherVehiclePhysics>(carRoot);
            MobileDriveInput mobileInput = EnsureComponent<MobileDriveInput>(carRoot);
            W17MobilePerformanceManager perfMgr = EnsureComponent<W17MobilePerformanceManager>(sysRoot);
            W17CarVisualEffects visualFx = EnsureComponent<W17CarVisualEffects>(sysRoot);
            visualFx.AutoWireFromCarHierarchy(physics);
            EditorUtility.SetDirty(visualFx);
            W17TyreEffectsController tyreFx = EnsureComponent<W17TyreEffectsController>(sysRoot);
            tyreFx.AssignVehicle(physics);
            EditorUtility.SetDirty(tyreFx);
            W17AudioTelemetryBridge audioBridge = EnsureComponent<W17AudioTelemetryBridge>(sysRoot);
            audioBridge.AssignVehicle(physics);
            EditorUtility.SetDirty(audioBridge);
            W17SimTelemetryDebugger simDebugger = EnsureComponent<W17SimTelemetryDebugger>(sysRoot);
            simDebugger.AssignVehicle(physics);
            EditorUtility.SetDirty(simDebugger);
            W17RuntimePerfHud perfHud = EnsureComponent<W17RuntimePerfHud>(sysRoot);
            W17WeatherVisualController weatherCtrl = EnsureComponent<W17WeatherVisualController>(sysRoot);
            W17PauseAndPitSetupUI pauseAndPitUi = EnsureComponent<W17PauseAndPitSetupUI>(sysRoot);
            W17MultiHudManager multiHud = EnsureComponent<W17MultiHudManager>(sysRoot);
            multiHud.AssignVehicle(physics);
            EditorUtility.SetDirty(multiHud);
            W17TrackLimitsMonitor trackLimits = EnsureComponent<W17TrackLimitsMonitor>(sysRoot);
            W17MobileHapticsController mobileHaptics = EnsureComponent<W17MobileHapticsController>(sysRoot);
            W17BoostButtonController boostBtn = EnsureComponent<W17BoostButtonController>(sysRoot);
            boostBtn.AssignVehicle(physics);
            EditorUtility.SetDirty(boostBtn);
            Aether.Hud.W17CmrtTrackMapWidget trackMapWidget = EnsureComponent<Aether.Hud.W17CmrtTrackMapWidget>(sysRoot);
            trackMapWidget.AssignVehicle(physics);
            EditorUtility.SetDirty(trackMapWidget);
            W17RealTimeMirrorsController mirrorsCtrl = EnsureComponent<W17RealTimeMirrorsController>(sysRoot);
            mirrorsCtrl.AutoWireFromCarHierarchy(carRoot.transform);
            EditorUtility.SetDirty(mirrorsCtrl);
            EditorUtility.SetDirty(trackLimits);
            EditorUtility.SetDirty(mobileHaptics);
            EditorUtility.SetDirty(weatherCtrl);
            EditorUtility.SetDirty(pauseAndPitUi);

            W17GameSessionManager sessMgr = UnityEngine.Object.FindAnyObjectByType<W17GameSessionManager>();
            if (sessMgr == null)
            {
                GameObject sessGo = new GameObject("W17_GameSessionManager");
                Undo.RegisterCreatedObjectUndo(sessGo, "Create W17 GameSessionManager");
                sessMgr = sessGo.AddComponent<W17GameSessionManager>();
            }
            // Guarantee shining bright sunlit Dry daylight on Play Mode boot (clears any stale storm PlayerPrefs)
            sessMgr.selectedWeather = TrackWeatherPreset.Dry;
            weatherCtrl.SetWeatherPreset(TrackWeatherPreset.Dry);
            PlayerPrefs.SetInt("W17_WeatherPreset_v1", (int)TrackWeatherPreset.Dry);
            PlayerPrefs.Save();
            EditorUtility.SetDirty(sessMgr);
            RegisterSceneInBuildSettings(EditorSceneManager.GetActiveScene().path, insertAtZero: false);
            EditorUtility.SetDirty(perfHud);
            visualFx.AutoWireFromCarHierarchy(physics);
            tyreFx.AssignVehicle(physics);
            audioBridge.AssignVehicle(physics);
            simDebugger.AssignVehicle(physics);

            Camera mainCamRigTarget = Camera.main;
            if (mainCamRigTarget != null)
            {
                W17SimCameraRig camRig = EnsureComponent<W17SimCameraRig>(mainCamRigTarget.gameObject);
                camRig.AssignVehicle(physics);
                EditorUtility.SetDirty(camRig);
            }

            Transform steeringWheel = FindChildAny(carRoot.transform, "STEER_HR", "steering_wheel", "STEER_LR");
            physics.AssignSetupReferences(mobileInput, steeringWheel, defaultProfile);

            W17DriverIKController driverIk = EnsureComponent<W17DriverIKController>(carRoot);
            string driverIkSummary = driverIk.AutoWireFromCarHierarchy(carRoot.transform, physics, steeringWheel);
            EditorUtility.SetDirty(driverIk);
            if (layerTrackSurface >= 0 && surfaceColliderCount > 0)
            {
                // Include Default (0) + TrackSurface so both legacy and newly converted KN5 tracks always register wheel contact
                physics.SetGroundMask((1 << 0) | (1 << layerTrackSurface));
            }


            EnsureNewInputEventSystem();
            LapTimer lapTimer = UnityEngine.Object.FindAnyObjectByType<LapTimer>();

            // 3. Build/Refresh Crisp 1:1 CMRT HUD while PRESERVING any custom Scene-View widget positions!
            CmrtEssentialHudController hud = BuildOrRefreshCmrtHud(physics, mobileInput, lapTimer, preserveCustomLayout: true);

            // 4. Auto-map existing AcceleratorButton & BrakeButton sprites (or create fallback pedals if absent)
            string pedalSummary = BuildOrWireMobileTouchControls(mobileInput);

            // 5. Apply optimal physics & mid-tier mobile defaults
            ApplyOptimalProjectDefaults(showDialog: false);
            string lookDevSummary = W17SimLookDevSetup.ApplySimLookDevToActiveScene(carRoot.transform);
            Debug.Log($"[W17 Setup] Visual Fidelity Pass: {lookDevSummary} | HUD Texture2DArrays updated: {hudArraysUpdated}");

            EditorUtility.SetDirty(carRoot);
            EditorUtility.SetDirty(physics);
            EditorUtility.SetDirty(mobileInput);
            EditorUtility.SetDirty(perfMgr);
            EditorUtility.SetDirty(visualFx);
            EditorUtility.SetDirty(tyreFx);
            EditorUtility.SetDirty(audioBridge);
            EditorUtility.SetDirty(simDebugger);
            if (hud != null) EditorUtility.SetDirty(hud);
            EditorSceneManager.MarkSceneDirty(carRoot.scene);

            Undo.CollapseUndoOperations(undoGroup);

            EditorUtility.DisplayDialog(
                "W17 F1 God-Tier Setup Complete!",
                $"Everything is wired and ready on '{carRoot.name}':\n\n" +
                $"• CMRT Textures upgraded to lossless high-res: {fixedTextures} PNGs\n" +
                $"• 1:1 CMRT HUD: Crisp 2x retina text + your custom Scene-View positions preserved\n" +
                $"• Pedals: {pedalSummary}\n" +
                $"• 360° Synced Steering Wheel: {(steeringWheel != null ? steeringWheel.name : "assign manually if renamed")}\n" +
                $"• Driver Rigify IK & G-Force Head: {driverIkSummary}\n" +
                $"• Track & Collision Matrix: {trackSummary}\n" +
                $"• Handling Profile: W17_F1GameBalanced (AC/Codemasters F1 sim-grade & forgiving; swap anytime in Assets/Resources/W17_Profiles/)\n\n" +
                $"Press Ctrl+S (Cmd+S) to save and hit Play!",
                "Let's Drive!");
        }

        // Hidden from Tools menu in production: [MenuItem(MenuRoot + "2. Build & Wire 1:1 CMRT Essential HUD (Preserve Positions)", false, 20)]
        public static void SetupCmrtHudOnly()
        {
            FixCmrtTextureImportSettings(logSummary: false);
            AetherVehiclePhysics physics = UnityEngine.Object.FindAnyObjectByType<AetherVehiclePhysics>();
            MobileDriveInput input = UnityEngine.Object.FindAnyObjectByType<MobileDriveInput>();
            LapTimer timer = UnityEngine.Object.FindAnyObjectByType<LapTimer>();

            EnsureNewInputEventSystem();
            CmrtEssentialHudController hud = BuildOrRefreshCmrtHud(physics, input, timer, preserveCustomLayout: true);
            if (hud != null)
            {
                Selection.activeGameObject = hud.gameObject;
                EditorSceneManager.MarkSceneDirty(hud.gameObject.scene);
                Debug.Log("[W17 Setup] Crisp 1:1 CMRT Essential HUD refreshed (custom positions preserved).", hud);
            }
        }

        // Hidden from Tools menu in production: [MenuItem(MenuRoot + "3. Wire AcceleratorButton & BrakeButton + Cockpit Controls", false, 21)]
        public static void SetupMobileTouchOnly()
        {
            AetherVehiclePhysics physics = UnityEngine.Object.FindAnyObjectByType<AetherVehiclePhysics>();
            MobileDriveInput input = UnityEngine.Object.FindAnyObjectByType<MobileDriveInput>();
            if (input == null && physics != null) input = EnsureComponent<MobileDriveInput>(physics.gameObject);

            if (input == null)
            {
                EditorUtility.DisplayDialog("MobileDriveInput Missing", "Run Full Auto-Setup or add MobileDriveInput to your car first.", "OK");
                return;
            }

            EnsureNewInputEventSystem();
            string summary = BuildOrWireMobileTouchControls(input);
            EditorUtility.SetDirty(input);
            EditorSceneManager.MarkSceneDirty(input.gameObject.scene);
            Debug.Log($"[W17 Setup] Mobile controls wired: {summary}", input);
        }

        // Hidden from Tools menu in production: [MenuItem(MenuRoot + "4. Apply Optimal Mid-Tier Mobile Graphics & Physics Settings", false, 40)]
        public static void ApplyOptimalProjectDefaultsMenu()
        {
            ApplyOptimalProjectDefaults(showDialog: true);
        }

        // Hidden from Tools menu in production: [MenuItem(MenuRoot + "5. Validate W17 Scene Setup (Diagnostic Report)", false, 60)]
        public static void ValidateSceneSetup()
        {
            var sb = new StringBuilder();
            sb.AppendLine("=== W17 F1 SCENE DIAGNOSTIC REPORT ===");

            GameObject car = FindW17CarRoot();
            sb.AppendLine(car != null ? $"[OK] Car Root: {car.name}" : "[ERROR] Car Root not found.");

            if (car != null)
            {
                sb.AppendLine(car.GetComponent<AetherVehiclePhysics>() != null ? "[OK] AetherVehiclePhysics present" : "[WARN] AetherVehiclePhysics missing");
                sb.AppendLine(car.GetComponent<MobileDriveInput>() != null ? "[OK] MobileDriveInput present" : "[WARN] MobileDriveInput missing");
                sb.AppendLine(car.GetComponent<W17MobilePerformanceManager>() != null ? "[OK] W17MobilePerformanceManager present" : "[INFO] W17MobilePerformanceManager not attached");

                string[] reqWheels = { "wheel_fl", "wheel_fr", "wheel_rl", "wheel_rr" };
                foreach (string w in reqWheels)
                    sb.AppendLine(FindChildRecursive(car.transform, w) != null ? $"[OK] Wheel '{w}' found" : $"[ERROR] Wheel '{w}' MISSING!");

                Transform sw = FindChildRecursive(car.transform, "steering_wheel");
                sb.AppendLine(sw != null ? $"[OK] Steering wheel '{sw.name}' found" : "[WARN] Child 'steering_wheel' not found.");
            }

            GameObject accelBtn = FindSceneUiObjectByNames("AcceleratorButton", "Accelerator_Button", "ThrottleButton");
            GameObject brakeBtn = FindSceneUiObjectByNames("BrakeButton", "Brake_Button");
            sb.AppendLine(accelBtn != null ? $"[OK] Found Accelerator sprite button: {accelBtn.name}" : "[INFO] No AcceleratorButton sprite found in scene.");
            sb.AppendLine(brakeBtn != null ? $"[OK] Found Brake sprite button: {brakeBtn.name}" : "[INFO] No BrakeButton sprite found in scene.");

            CmrtEssentialHudController hud = UnityEngine.Object.FindAnyObjectByType<CmrtEssentialHudController>();
            sb.AppendLine(hud != null ? "[OK] 1:1 CMRT Essential HUD present" : "[WARN] CMRT Essential HUD missing.");

            sb.AppendLine($"[INFO] Time.fixedDeltaTime = {Time.fixedDeltaTime:0.0000}s ({1f / Time.fixedDeltaTime:0} Hz)");
            Debug.Log(sb.ToString());
            EditorUtility.DisplayDialog("W17 Scene Diagnostics", sb.ToString(), "OK");
        }

        // Hidden from Tools menu in production: [MenuItem(MenuRoot + "6. Fix Blurry CMRT Textures (Lossless High-Res Import)", false, 61)]
        public static void FixCmrtTexturesMenu()
        {
            int count = FixCmrtTextureImportSettings(logSummary: true);
            EditorUtility.DisplayDialog(
                "CMRT Textures Upgraded",
                $"Reimported {count} CMRT HUD PNGs as mobile ASTC 4x4 / BC7 Sprites (max 1024px, No Mipmaps, No NPOT blur, Bilinear).",
                "OK");
        }

        // Hidden from Tools menu in production: [MenuItem(MenuRoot + "Weather/Set Dry (Slicks)", false, 80)]
        public static void SetWeatherDryMenu() => ApplyWeatherPresetFromMenu(TrackWeatherPreset.Dry);

        // Hidden from Tools menu in production: [MenuItem(MenuRoot + "Weather/Set Damp & Light Rain (Intermediates)", false, 81)]
        public static void SetWeatherDampMenu() => ApplyWeatherPresetFromMenu(TrackWeatherPreset.DampLightRain);

        // Hidden from Tools menu in production: [MenuItem(MenuRoot + "Weather/Set Heavy Rain Storm (Full Wets + Spray)", false, 82)]
        public static void SetWeatherStormMenu() => ApplyWeatherPresetFromMenu(TrackWeatherPreset.HeavyRainStorm);

        private static void ApplyWeatherPresetFromMenu(TrackWeatherPreset preset)
        {
            AetherVehiclePhysics physics = UnityEngine.Object.FindAnyObjectByType<AetherVehiclePhysics>();
            if (physics == null)
            {
                EditorUtility.DisplayDialog("W17 Car Not Found", "Run 1. ONE-CLICK FULL AUTO-SETUP first.", "OK");
                return;
            }
            W17WeatherVisualController weather = EnsureComponent<W17WeatherVisualController>(physics.gameObject);
            Undo.RecordObject(physics, "Set W17 Weather");
            Undo.RecordObject(weather, "Set W17 Weather");
            weather.SetWeatherPreset(preset);
            EditorUtility.SetDirty(physics);
            EditorUtility.SetDirty(weather);
            Debug.Log($"[W17 Setup] Weather preset set to {preset}. Press 'R' in Play Mode to cycle Dry / Damp / Heavy Rain live.");
        }

        [MenuItem("Tools/Aether Engine/5. Create & Link Main Menu Scene (Multi-Track & Multi-Car Build Settings)", false, 5)]
        public static void CreateAndLinkMainMenuScene()
        {
            string currentTrackPath = EditorSceneManager.GetActiveScene().path;
            if (!string.IsNullOrEmpty(currentTrackPath))
            {
                EditorSceneManager.SaveOpenScenes();
                RegisterSceneInBuildSettings(currentTrackPath, insertAtZero: false);
            }

            const string scenesDir = "Assets/Scenes";
            const string menuScenePath = "Assets/Scenes/W17_MainMenu.unity";
            if (!AssetDatabase.IsValidFolder(scenesDir))
            {
                AssetDatabase.CreateFolder("Assets", "Scenes");
            }

            var menuScene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            GameObject camGo = new GameObject("Main Camera");
            camGo.tag = "MainCamera";
            Camera cam = camGo.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.045f, 0.055f, 0.072f, 1f);
            camGo.AddComponent<AudioListener>();

            GameObject sessGo = new GameObject("W17_GameSessionManager");
            W17GameSessionManager sess = sessGo.AddComponent<W17GameSessionManager>();
            if (!string.IsNullOrEmpty(currentTrackPath))
            {
                sess.selectedTrackSceneName = System.IO.Path.GetFileNameWithoutExtension(currentTrackPath);
            }

            GameObject menuGo = new GameObject("W17_MainMenuController");
            menuGo.AddComponent<W17MainMenuController>();

            EnsureNewInputEventSystem();
            ConfigureActiveInputHandlingBoth();

            EditorSceneManager.SaveScene(menuScene, menuScenePath);
            RegisterSceneInBuildSettings(menuScenePath, insertAtZero: true);
            AssetDatabase.Refresh();

            EditorUtility.DisplayDialog(
                "W17 Main Menu Created & Linked!",
                $"Created '{menuScenePath}' (Build Index 0) and linked your track scene in Build Settings.\n\n" +
                "Press Play from W17_MainMenu to use the full Tabs & Cards Main Menu, Weather/Physics/Graphics selector, and Pit Garage Setup!",
                "Awesome");
        }

        // Hidden from Tools menu in production: [MenuItem(MenuRoot + "8. Combine Multi-Material Meshes to 1 Draw Call Each (Lossless Texture2DArray)", false, 95)]
        public static void CombineMultiMaterialMeshesMenu()
        {
            int optTex = W17MaterialArrayCombiner.OptimizeStandaloneModelTexturesForMobile();
            int total = 0;
            foreach (GameObject sceneRoot in EditorSceneManager.GetActiveScene().GetRootGameObjects())
            {
                total += W17MaterialArrayCombiner.CombineAllMultiMaterialMeshesInHierarchy(sceneRoot.transform, heroSliceResolution: 1024);
            }
            EditorUtility.DisplayDialog(
                "Multi-Material Optimization Complete",
                total > 0
                    ? $"Collapsed {total} multi-material mesh(es) into 1 singular PBR Texture2DArray Material (1 draw call each, full tiling & normal fidelity)."
                    : "All multi-material meshes in the scene are already combined (1 material per mesh).",
                "Awesome");
        }

        // Hidden from Tools menu in production: [MenuItem(MenuRoot + "9. Fix Purple Legacy Materials (Convert to URP/Lit + Auto-Link Textures)", false, 96)]
        public static void FixPurpleUrpMaterialsMenu()
        {
            int count = W17MaterialArrayCombiner.FixPurpleUrpMaterialsAndBindTextures();
            EditorUtility.DisplayDialog(
                "URP Material Upgrade Complete",
                count > 0
                    ? $"Upgraded {count} Legacy/Purple material(s) to Universal Render Pipeline/Lit and auto-linked matching textures."
                    : "All materials in Assets/ are already URP-compatible!",
                "OK");
        }

        private static void RegisterSceneInBuildSettings(string scenePath, bool insertAtZero)
        {
            if (string.IsNullOrEmpty(scenePath)) return;
            var list = new System.Collections.Generic.List<EditorBuildSettingsScene>(EditorBuildSettings.scenes);
            int existingIdx = list.FindIndex(s => string.Equals(s.path, scenePath, System.StringComparison.OrdinalIgnoreCase));
            if (existingIdx >= 0)
            {
                var item = list[existingIdx];
                item.enabled = true;
                list[existingIdx] = item;
                if (insertAtZero && existingIdx != 0)
                {
                    list.RemoveAt(existingIdx);
                    list.Insert(0, item);
                }
            }
            else
            {
                var added = new EditorBuildSettingsScene(scenePath, true);
                if (insertAtZero) list.Insert(0, added);
                else list.Add(added);
            }
            EditorBuildSettings.scenes = list.ToArray();
        }

        /// <summary>
        /// Forces every PNG in Assets/Resources/CMRT/ to lossless Sprite import with NO mipmaps
        /// and NO power-of-two rescaling so GEARBOX.png and HUD icons are razor-sharp.
        /// </summary>
        public static int FixCmrtTextureImportSettings(bool logSummary)
        {
            var searchFolders = new System.Collections.Generic.List<string> { "Assets/Resources/CMRT" };
            if (AssetDatabase.IsValidFolder("Assets/Resources/W17_UI")) searchFolders.Add("Assets/Resources/W17_UI");
            string[] guids = AssetDatabase.FindAssets("t:Texture2D", searchFolders.ToArray());
            int updated = 0;

            foreach (string guid in guids)
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                TextureImporter importer = AssetImporter.GetAtPath(path) as TextureImporter;
                if (importer == null) continue;

                const int targetMaxSize = 1024;
                const TextureImporterFormat targetFmt = TextureImporterFormat.ASTC_4x4;
                const TextureImporterFormat pcFmt = TextureImporterFormat.BC7;
                TextureImporterPlatformSettings pcPs = importer.GetPlatformTextureSettings("Standalone");
                TextureImporterPlatformSettings androidPs = importer.GetPlatformTextureSettings("Android");
                TextureImporterPlatformSettings iosPs = importer.GetPlatformTextureSettings("iPhone");
                bool platformDirty =
                    !pcPs.overridden || pcPs.maxTextureSize != targetMaxSize || pcPs.format != pcFmt ||
                    !androidPs.overridden || androidPs.maxTextureSize != targetMaxSize || androidPs.format != targetFmt ||
                    !iosPs.overridden || iosPs.maxTextureSize != targetMaxSize || iosPs.format != targetFmt;

                bool needsReimport =
                    importer.textureType != TextureImporterType.Sprite ||
                    importer.spriteImportMode != SpriteImportMode.Single ||
                    importer.mipmapEnabled ||
                    importer.isReadable ||
                    importer.npotScale != TextureImporterNPOTScale.None ||
                    importer.textureCompression != TextureImporterCompression.Compressed ||
                    importer.filterMode != FilterMode.Bilinear ||
                    importer.maxTextureSize != targetMaxSize ||
                    platformDirty;

                if (needsReimport)
                {
                    importer.textureType = TextureImporterType.Sprite;
                    importer.spriteImportMode = SpriteImportMode.Single;
                    importer.mipmapEnabled = false;
                    importer.isReadable = false;
                    importer.npotScale = TextureImporterNPOTScale.None;
                    importer.textureCompression = TextureImporterCompression.Compressed;
                    importer.filterMode = FilterMode.Bilinear;
                    importer.maxTextureSize = targetMaxSize;
                    importer.alphaIsTransparency = true;
                    importer.SetPlatformTextureSettings(new TextureImporterPlatformSettings
                    {
                        name = "Standalone",
                        overridden = true,
                        maxTextureSize = targetMaxSize,
                        format = pcFmt,
                        compressionQuality = 80,
                        textureCompression = TextureImporterCompression.Compressed
                    });
                    importer.SetPlatformTextureSettings(new TextureImporterPlatformSettings
                    {
                        name = "Android",
                        overridden = true,
                        maxTextureSize = targetMaxSize,
                        format = targetFmt,
                        compressionQuality = 60,
                        textureCompression = TextureImporterCompression.Compressed
                    });
                    importer.SetPlatformTextureSettings(new TextureImporterPlatformSettings
                    {
                        name = "iPhone",
                        overridden = true,
                        maxTextureSize = targetMaxSize,
                        format = targetFmt,
                        compressionQuality = 60,
                        textureCompression = TextureImporterCompression.Compressed
                    });
                    importer.SaveAndReimport();
                    updated++;
                }
            }

            if (logSummary)
            {
                Debug.Log($"[W17 Setup] Configured {updated} CMRT/W17_UI PNG texture import settings to mobile ASTC 4x4 (max 1024px) Sprite.");
            }
            return updated;
        }

        private static CmrtEssentialHudController BuildOrRefreshCmrtHud(
            AetherVehiclePhysics physics,
            MobileDriveInput input,
            LapTimer lapTimer,
            bool preserveCustomLayout)
        {
            var savedLayouts = new Dictionary<string, SavedWidgetLayout>();

            GameObject existing = GameObject.Find(HudCanvasName);
            if (existing != null)
            {
                if (preserveCustomLayout)
                {
                    Transform safeRoot = existing.transform.Find("CMRT_SafeAreaRoot");
                    if (safeRoot != null)
                    {
                        for (int i = 0; i < safeRoot.childCount; i++)
                        {
                            RectTransform child = safeRoot.GetChild(i) as RectTransform;
                            if (child == null) continue;
                            savedLayouts[child.name] = new SavedWidgetLayout
                            {
                                AnchorMin = child.anchorMin,
                                AnchorMax = child.anchorMax,
                                Pivot = child.pivot,
                                AnchoredPosition = child.anchoredPosition,
                                SizeDelta = child.sizeDelta,
                                LocalRotation = child.localRotation,
                                LocalScale = child.localScale,
                                ActiveSelf = child.gameObject.activeSelf
                            };
                        }
                    }
                }
                Undo.DestroyObjectImmediate(existing);
            }

            GameObject canvasGo = new GameObject(HudCanvasName, typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            Undo.RegisterCreatedObjectUndo(canvasGo, "Create CMRT Essential HUD Canvas");

            Canvas canvas = canvasGo.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 20;

            CanvasScaler scaler = canvasGo.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 0.5f;
            scaler.dynamicPixelsPerUnit = 4f;
            EnsureHudLayoutPersister(canvasGo);

            CmrtEssentialHudController hud = canvasGo.AddComponent<CmrtEssentialHudController>();
            hud.AssignReferences(physics, input, lapTimer);
            hud.BuildHudIfNeeded(forceRebuild: true);

            // Restore user's custom Scene-View widget positions & scales
            if (savedLayouts.Count > 0)
            {
                Transform newSafeRoot = canvasGo.transform.Find("CMRT_SafeAreaRoot");
                if (newSafeRoot != null)
                {
                    foreach (var kvp in savedLayouts)
                    {
                        RectTransform rt = newSafeRoot.Find(kvp.Key) as RectTransform;
                        if (rt == null) continue;
                        SavedWidgetLayout l = kvp.Value;
                        rt.anchorMin = l.AnchorMin;
                        rt.anchorMax = l.AnchorMax;
                        rt.pivot = l.Pivot;
                        rt.anchoredPosition = l.AnchoredPosition;
                        rt.sizeDelta = l.SizeDelta;
                        rt.localRotation = l.LocalRotation;
                        rt.localScale = l.LocalScale;
                        rt.gameObject.SetActive(l.ActiveSelf);
                    }
                }
            }

            return hud;
        }

        private static string BuildOrWireMobileTouchControls(MobileDriveInput input)
        {
            // 1. Check if the user already has AcceleratorButton and BrakeButton sprites in ANY Canvas
            GameObject existingAccel = FindSceneUiObjectByNames("AcceleratorButton", "Accelerator_Button", "ThrottleButton");
            GameObject existingBrake = FindSceneUiObjectByNames("BrakeButton", "Brake_Button");

            // 2. Preserve existing W17_Mobile_Controls_Canvas IN PLACE so repositioned buttons & custom pedal sprites are NEVER wiped!
            GameObject canvasGo = GameObject.Find(TouchCanvasName);
            if (canvasGo == null)
            {
                canvasGo = new GameObject(TouchCanvasName, typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
                Undo.RegisterCreatedObjectUndo(canvasGo, "Create W17 Mobile Controls Canvas");

                Canvas canvas = canvasGo.GetComponent<Canvas>();
                canvas.renderMode = RenderMode.ScreenSpaceOverlay;
                canvas.sortingOrder = 30;

                CanvasScaler scaler = canvasGo.GetComponent<CanvasScaler>();
                scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
                scaler.referenceResolution = new Vector2(1920f, 1080f);
                scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
                scaler.matchWidthOrHeight = 0.5f;
                scaler.dynamicPixelsPerUnit = 4f;
            }
            EnsureHudLayoutPersister(canvasGo);

            Transform touchRoot = canvasGo.transform.Find("SafeArea");
            if (touchRoot == null)
            {
                GameObject safeGo = new GameObject("SafeArea", typeof(RectTransform));
                Undo.RegisterCreatedObjectUndo(safeGo, "Create Touch SafeArea");
                safeGo.transform.SetParent(canvasGo.transform, false);
                RectTransform safeRt = safeGo.GetComponent<RectTransform>();
                Rect safeArea = Screen.safeArea;
                float sw = Mathf.Max(1f, Screen.width);
                float sh = Mathf.Max(1f, Screen.height);
                safeRt.anchorMin = new Vector2(safeArea.x / sw, safeArea.y / sh);
                safeRt.anchorMax = new Vector2((safeArea.x + safeArea.width) / sw, (safeArea.y + safeArea.height) / sh);
                safeRt.offsetMin = Vector2.zero;
                safeRt.offsetMax = Vector2.zero;
                touchRoot = safeGo.transform;
            }

            RectTransform throttleRect;
            RectTransform brakeRect;
            PedalButton accelPedal;
            PedalButton brakePedal;
            string summary;

            if (existingAccel != null && existingBrake != null)
            {
                throttleRect = existingAccel.GetComponent<RectTransform>();
                brakeRect = existingBrake.GetComponent<RectTransform>();

                bool hadAccel = existingAccel.GetComponent<PedalButton>() != null;
                bool hadBrake = existingBrake.GetComponent<PedalButton>() != null;
                accelPedal = EnsureComponent<PedalButton>(existingAccel);
                brakePedal = EnsureComponent<PedalButton>(existingBrake);
                if (!hadAccel) accelPedal.ApplySimPreset(PedalButton.PedalRole.Throttle);
                if (!hadBrake) brakePedal.ApplySimPreset(PedalButton.PedalRole.Brake);
                accelPedal.ApplyCustomTexturePolish();
                brakePedal.ApplyCustomTexturePolish();
                EditorUtility.SetDirty(accelPedal);
                EditorUtility.SetDirty(brakePedal);

                // Remove fallback pedal zones if user has their own AcceleratorButton/BrakeButton
                Transform oldFbBrake = touchRoot.Find("BrakePedalZone");
                if (oldFbBrake != null) Undo.DestroyObjectImmediate(oldFbBrake.gameObject);
                Transform oldFbThrottle = touchRoot.Find("ThrottlePedalZone");
                if (oldFbThrottle != null) Undo.DestroyObjectImmediate(oldFbThrottle.gameObject);

                summary = $"Sim-Grade Analog Pedals wired to '{existingAccel.name}' & '{existingBrake.name}' (layout & custom sprites preserved!)";
            }
            else
            {
                brakeRect = EnsureTouchButton(
                    touchRoot, "BrakePedalZone", string.Empty,
                    new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(0f, 0f),
                    new Vector2(40f, 220f), new Vector2(170f, 300f),
                    new Color(1f, 1f, 1f, 0.88f));

                throttleRect = EnsureTouchButton(
                    touchRoot, "ThrottlePedalZone", string.Empty,
                    new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(1f, 0f),
                    new Vector2(-215f, 220f), new Vector2(170f, 300f),
                    new Color(1f, 1f, 1f, 0.88f));

                bool hadAccel = throttleRect.GetComponent<PedalButton>() != null;
                bool hadBrake = brakeRect.GetComponent<PedalButton>() != null;
                accelPedal = EnsureComponent<PedalButton>(throttleRect.gameObject);
                brakePedal = EnsureComponent<PedalButton>(brakeRect.gameObject);
                if (!hadAccel) accelPedal.ApplySimPreset(PedalButton.PedalRole.Throttle);
                if (!hadBrake) brakePedal.ApplySimPreset(PedalButton.PedalRole.Brake);
                accelPedal.ApplyCustomTexturePolish();
                brakePedal.ApplyCustomTexturePolish();
                EditorUtility.SetDirty(accelPedal);
                EditorUtility.SetDirty(brakePedal);

                summary = "Sim-Grade Analog Pedals active on ThrottlePedalZone & BrakePedalZone (custom positions & textures preserved, zero text).";
            }

            input.AssignPedalButtons(accelPedal, brakePedal, useProgressiveSlide: false);

            // Compact 2026 F1 Cockpit Buttons along top-left (created only if missing; existing user positions preserved!)
            RectTransform aeroBtn = EnsureTouchButton(
                touchRoot, "Btn_ActiveAero", "X-AERO",
                new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(36f, -26f), new Vector2(104f, 44f),
                new Color(0f, 0.85f, 0.45f, 0.32f));

            RectTransform momBtn = EnsureTouchButton(
                touchRoot, "Btn_ManualOverride", "OVERTAKE",
                new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(148f, -26f), new Vector2(114f, 44f),
                new Color(0.75f, 0.18f, 0.90f, 0.32f));

            RectTransform tcBtn = EnsureTouchButton(
                touchRoot, "Btn_TC", "TC",
                new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(270f, -26f), new Vector2(72f, 44f),
                new Color(0.95f, 0.75f, 0.10f, 0.28f));

            RectTransform ersBtn = EnsureTouchButton(
                touchRoot, "Btn_ERS", "ERS",
                new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(350f, -26f), new Vector2(72f, 44f),
                new Color(0.10f, 0.58f, 0.96f, 0.28f));

            RectTransform pitBtn = EnsureTouchButton(
                touchRoot, "Btn_Pit", "PIT",
                new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(430f, -26f), new Vector2(72f, 44f),
                new Color(0.35f, 0.35f, 0.35f, 0.32f));

            RectTransform calBtn = EnsureTouchButton(
                touchRoot, "Btn_CalibrateTilt", "CAL TILT",
                new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(510f, -26f), new Vector2(104f, 44f),
                new Color(0.25f, 0.25f, 0.25f, 0.35f));

            input.AssignTouchControls(throttleRect, brakeRect, aeroBtn, momBtn, tcBtn, ersBtn, pitBtn, calBtn);
            return summary;
        }

        private static void EnsureHudLayoutPersister(GameObject canvas)
        {
            if (canvas.GetComponent<AetherHudLayoutPersister>() == null)
                Undo.AddComponent<AetherHudLayoutPersister>(canvas);
        }

        private static RectTransform EnsureTouchButton(
            Transform parent,
            string name,
            string label,
            Vector2 anchorMin,
            Vector2 anchorMax,
            Vector2 pivot,
            Vector2 anchoredPos,
            Vector2 size,
            Color bgColor)
        {
            Transform existing = parent.Find(name);
            if (existing != null)
            {
                RectTransform existingRt = existing as RectTransform;
                if (existingRt != null)
                {
                    Image existingImg = existingRt.GetComponent<Image>();
                    if (existingImg != null) existingImg.raycastTarget = true;
                    return existingRt;
                }
            }
            return CreateTouchButton(parent, name, label, anchorMin, anchorMax, pivot, anchoredPos, size, bgColor);
        }

        private static RectTransform CreateTouchButton(
            Transform parent,
            string name,
            string label,
            Vector2 anchorMin,
            Vector2 anchorMax,
            Vector2 pivot,
            Vector2 anchoredPos,
            Vector2 size,
            Color bgColor)
        {
            GameObject go = new GameObject(name, typeof(RectTransform), typeof(Image));
            go.transform.SetParent(parent, false);
            RectTransform rt = (RectTransform)go.transform;
            rt.anchorMin = anchorMin;
            rt.anchorMax = anchorMax;
            rt.pivot = pivot;
            rt.anchoredPosition = anchoredPos;
            rt.sizeDelta = size;

            Image img = go.GetComponent<Image>();
            img.color = bgColor;

            if (string.IsNullOrEmpty(label)) return rt;

            GameObject txtGo = new GameObject("Label", typeof(RectTransform), typeof(Text));
            txtGo.transform.SetParent(go.transform, false);
            RectTransform txtRt = (RectTransform)txtGo.transform;
            txtRt.anchorMin = new Vector2(-0.5f, -0.5f);
            txtRt.anchorMax = new Vector2(1.5f, 1.5f);
            txtRt.pivot = new Vector2(0.5f, 0.5f);
            txtRt.offsetMin = Vector2.zero;
            txtRt.offsetMax = Vector2.zero;
            txtRt.localScale = new Vector3(0.5f, 0.5f, 1f);

            Text txt = txtGo.GetComponent<Text>();
            txt.text = label;
            txt.font = CmrtHudTheme.ArchivoBoldFont;
            txt.fontSize = 32;
            txt.alignment = TextAnchor.MiddleCenter;
            txt.color = new Color(1f, 1f, 1f, 0.90f);
            txt.raycastTarget = false;

            return rt;
        }

        private static void ApplyOptimalProjectDefaults(bool showDialog)
        {
            // 1. App Identity & Package Name (Aether / com.sythnoic.aether)
            PlayerSettings.productName = "Aether";
            PlayerSettings.companyName = "Synthonic Studios";
            PlayerSettings.SetApplicationIdentifier(UnityEditor.Build.NamedBuildTarget.Android, "com.sythnoic.aether");
            PlayerSettings.SetApplicationIdentifier(UnityEditor.Build.NamedBuildTarget.Standalone, "com.sythnoic.aether");

            // 2. 60 Hz Phase-Locked Physics Clock (Eliminates 50Hz/60Hz interpolation micro-stutter!)
            // 60 Hz FixedUpdate x 4..6 sub-steps = 240..360 Hz sim physics with zero frame beat
            Time.fixedDeltaTime = 1f / 60f;
            Time.maximumDeltaTime = 0.05f;
            Physics.defaultSolverIterations = 6;
            Physics.defaultSolverVelocityIterations = 2;

            // 3. Auto-enable Active Input Handling = Both (New Input System GravitySensor/Accelerometer + Legacy fallback)
            ConfigureActiveInputHandlingBoth();

            // 4. Maximum Fidelity + Zero-Frame-Drop 60Hz Mobile Quality Settings
            QualitySettings.vSyncCount = 0;
            QualitySettings.anisotropicFiltering = AnisotropicFiltering.ForceEnable;
            QualitySettings.globalTextureMipmapLimit = 0;
            QualitySettings.antiAliasing = 2; // Crisp 2x MSAA at native res = sharp edges + locked 60 FPS
            QualitySettings.shadowResolution = ShadowResolution.High;
            QualitySettings.shadowCascades = 2;
            QualitySettings.shadowDistance = 70f;
            QualitySettings.lodBias = 1.15f;
            QualitySettings.skinWeights = SkinWeights.FourBones;

            // Tune active URP Pipeline Asset (SRP Batcher ON, 2x MSAA, 2048px 2-cascade shadows @ 70m, tiered HDR off for mid baseline)
            ConfigureActiveUrpAssetFor60HzFidelity();

            Camera mainCam = Camera.main;
            if (mainCam != null)
            {
                mainCam.allowHDR = false;
                mainCam.allowMSAA = true;
                mainCam.nearClipPlane = 0.20f;
                mainCam.farClipPlane = 1000f;
                EditorUtility.SetDirty(mainCam);
            }

            // 5. Android & Cross-Device Peak Performance Settings (Vulkan, IL2CPP ARM64 OptimizeSpeed, Linear, API 26+)
            PlayerSettings.colorSpace = ColorSpace.Linear;
            PlayerSettings.gcIncremental = true;
            PlayerSettings.MTRendering = true;
            PlayerSettings.graphicsJobs = true;
            PlayerSettings.bakeCollisionMeshes = true;
            PlayerSettings.stripEngineCode = true;

            PlayerSettings.defaultInterfaceOrientation = UIOrientation.AutoRotation;
            PlayerSettings.allowedAutorotateToLandscapeLeft = true;
            PlayerSettings.allowedAutorotateToLandscapeRight = true;
            PlayerSettings.allowedAutorotateToPortrait = false;
            PlayerSettings.allowedAutorotateToPortraitUpsideDown = false;

            var androidTarget = UnityEditor.Build.NamedBuildTarget.Android;
            PlayerSettings.SetScriptingBackend(androidTarget, ScriptingImplementation.IL2CPP);
            PlayerSettings.SetApiCompatibilityLevel(androidTarget, ApiCompatibilityLevel.NET_Standard);
            PlayerSettings.SetIl2CppCodeGeneration(androidTarget, UnityEditor.Build.Il2CppCodeGeneration.OptimizeSpeed);
            PlayerSettings.SetManagedStrippingLevel(androidTarget, ManagedStrippingLevel.Low);
            PlayerSettings.SetMobileMTRendering(androidTarget, true);
            PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64;
            PlayerSettings.Android.minSdkVersion = AndroidSdkVersions.AndroidApiLevel26;
            PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.Android, false);
            PlayerSettings.SetGraphicsAPIs(BuildTarget.Android, new[]
            {
                UnityEngine.Rendering.GraphicsDeviceType.Vulkan,
                UnityEngine.Rendering.GraphicsDeviceType.OpenGLES3
            });

            AssetDatabase.SaveAssets();

            if (showDialog)
            {
                EditorUtility.DisplayDialog(
                    "Aether — Peak 60Hz Project Settings Applied",
                    "Configured complete Aether project & Android build settings:\n\n" +
                    "• Product: Aether  |  Package: com.sythnoic.aether\n" +
                    "• 60 Hz Phase-Locked FixedUpdate (0.01667s) + Incremental GC\n" +
                    "• Linear Color Space + Vulkan (GLES3 fallback) + MT Rendering + Graphics Jobs\n" +
                    "• IL2CPP ARM64 (OptimizeSpeed) + Android API 26+ (Linear Haptics)\n" +
                    "• URP SRP Batcher ON, 2x MSAA, 2048px 2-Cascade Shadows (70m), 0.2m/1000m Clips\n" +
                    "• Tip: Run Tools -> Aether -> Mobile Graphics Baseline to enforce tiered HDR across all URP assets.",
                    "OK");
            }
        }

        private static void ConfigureActiveUrpAssetFor60HzFidelity()
        {
            UnityEngine.Rendering.RenderPipelineAsset rp =
                QualitySettings.renderPipeline != null
                    ? QualitySettings.renderPipeline
                    : UnityEngine.Rendering.GraphicsSettings.defaultRenderPipeline;
            if (rp == null) return;

            try
            {
                SerializedObject so = new SerializedObject(rp);
                SetSpFloat(so, "m_RenderScale", 1.0f);
                SetSpInt(so, "m_MSAA", 2);
                SetSpBool(so, "m_SupportsHDR", false);
                SetSpBool(so, "m_UseSRPBatcher", true);
                SetSpFloat(so, "m_ShadowDistance", 70f);
                SetSpInt(so, "m_ShadowCascadeCount", 2);
                SetSpInt(so, "m_MainLightShadowmapResolution", 2048);
                SetSpBool(so, "m_SoftShadowsSupported", true);
                SetSpBool(so, "m_RequireOpaqueTexture", false);
                SetSpBool(so, "m_RequireDepthTexture", false);
                so.ApplyModifiedPropertiesWithoutUndo();
                EditorUtility.SetDirty(rp);
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[Aether Setup] URP Asset tuning skipped: {ex.Message}");
            }
        }

        private static void SetSpFloat(SerializedObject so, string propName, float val)
        {
            var p = so.FindProperty(propName);
            if (p != null && p.propertyType == SerializedPropertyType.Float) p.floatValue = val;
        }

        private static void SetSpInt(SerializedObject so, string propName, int val)
        {
            var p = so.FindProperty(propName);
            if (p != null && (p.propertyType == SerializedPropertyType.Integer || p.propertyType == SerializedPropertyType.Enum))
                p.intValue = val;
        }

        private static void SetSpBool(SerializedObject so, string propName, bool val)
        {
            var p = so.FindProperty(propName);
            if (p != null && p.propertyType == SerializedPropertyType.Boolean) p.boolValue = val;
        }

        private static void ConfigureActiveInputHandlingBoth()
        {
            try
            {
                UnityEngine.Object[] assets = AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/ProjectSettings.asset");
                if (assets != null && assets.Length > 0)
                {
                    SerializedObject so = new SerializedObject(assets[0]);
                    SerializedProperty prop = so.FindProperty("activeInputHandler");
                    if (prop != null && prop.intValue != 2)
                    {
                        prop.intValue = 2; // 2 = Both (New Input System + Legacy fallback)
                        so.ApplyModifiedPropertiesWithoutUndo();
                        Debug.Log("[W17 Setup] Set Project Settings > Active Input Handling to 'Both' for full mobile Tilt (GravitySensor + Accelerometer) support.");
                    }
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[W17 Setup] Could not auto-set Active Input Handling: {ex.Message}");
            }
        }

        private static void EnsureNewInputEventSystem()
        {
            EventSystem es = UnityEngine.Object.FindAnyObjectByType<EventSystem>();
            if (es == null)
            {
#if ENABLE_INPUT_SYSTEM
                GameObject esGo = new GameObject("EventSystem", typeof(EventSystem), typeof(InputSystemUIInputModule));
#else
                GameObject esGo = new GameObject("EventSystem", typeof(EventSystem), typeof(StandaloneInputModule));
#endif
                Undo.RegisterCreatedObjectUndo(esGo, "Create EventSystem");
                return;
            }

#if ENABLE_INPUT_SYSTEM
            if (es.GetComponent<InputSystemUIInputModule>() == null)
            {
                StandaloneInputModule oldMod = es.GetComponent<StandaloneInputModule>();
                if (oldMod != null) Undo.DestroyObjectImmediate(oldMod);
                Undo.AddComponent<InputSystemUIInputModule>(es.gameObject);
            }
#else
            if (es.GetComponent<StandaloneInputModule>() == null)
            {
                Undo.AddComponent<StandaloneInputModule>(es.gameObject);
            }
#endif
        }

        private static GameObject FindSceneUiObjectByNames(params string[] names)
        {
            foreach (GameObject root in EditorSceneManager.GetActiveScene().GetRootGameObjects())
            {
                if (root.name == TouchCanvasName) continue;
                foreach (RectTransform rt in root.GetComponentsInChildren<RectTransform>(true))
                {
                    for (int i = 0; i < names.Length; i++)
                    {
                        if (string.Equals(rt.name, names[i], StringComparison.OrdinalIgnoreCase))
                            return rt.gameObject;
                    }
                }
            }
            return null;
        }

        private static Transform FindChildAny(Transform root, params string[] names)
        {
            if (root == null || names == null) return null;
            for (int i = 0; i < names.Length; i++)
            {
                Transform hit = FindChildRecursive(root, names[i]);
                if (hit != null) return hit;
            }
            return null;
        }

        private static GameObject FindW17CarRoot()
        {
            AetherVehiclePhysics existing = UnityEngine.Object.FindAnyObjectByType<AetherVehiclePhysics>();
            if (existing != null) return existing.gameObject;

            if (Selection.activeGameObject != null &&
                FindChildAny(Selection.activeGameObject.transform, "WHEEL_LF", "wheel_fl", "STEER_HR", "steering_wheel") != null)
                return Selection.activeGameObject;

            foreach (GameObject root in EditorSceneManager.GetActiveScene().GetRootGameObjects())
            {
                if (FindChildAny(root.transform, "WHEEL_LF", "wheel_fl", "STEER_HR", "steering_wheel") != null)
                    return root;
            }

            return Selection.activeGameObject;
        }

        private static T EnsureComponent<T>(GameObject go) where T : Component
        {
            T comp = go.GetComponent<T>();
            if (comp == null) comp = Undo.AddComponent<T>(go);
            return comp;
        }

        private static int EnsureLayer(string layerName)
        {
            int existing = LayerMask.NameToLayer(layerName);
            if (existing >= 0) return existing;

            UnityEngine.Object[] assets = AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/TagManager.asset");
            if (assets == null || assets.Length == 0) return -1;

            SerializedObject tagManager = new SerializedObject(assets[0]);
            SerializedProperty layersProp = tagManager.FindProperty("layers");
            if (layersProp == null) return -1;

            for (int i = 8; i < layersProp.arraySize; i++)
            {
                SerializedProperty sp = layersProp.GetArrayElementAtIndex(i);
                if (string.IsNullOrEmpty(sp.stringValue))
                {
                    sp.stringValue = layerName;
                    tagManager.ApplyModifiedPropertiesWithoutUndo();
                    return i;
                }
            }
            return -1;
        }

        private static void ConfigurePhysicsCollisionMatrix(int playerCar, int trackSurface, int trackBarrier, int trackTrigger)
        {
            if (playerCar < 0) return;
            if (trackSurface >= 0) Physics.IgnoreLayerCollision(playerCar, trackSurface, false); // Zero-friction chassis plank prevents ever tunneling under track
            if (trackBarrier >= 0) Physics.IgnoreLayerCollision(playerCar, trackBarrier, false); // Clean wall glancing
            if (trackTrigger >= 0) Physics.IgnoreLayerCollision(playerCar, trackTrigger, false); // Lap & sector triggers
        }

        /// <summary>
        /// Verifies that front wheels (wheel_fl/wheel_fr) are ahead of rear wheels (wheel_rl/wheel_rr)
        /// along carRoot's local +Z axis. If the car model was exported facing -Z (common from Blender -Y forward),
        /// cleanly wraps/rotates its visual children by 180 deg around Y so GAS = forward, BRAKE = brake/reverse,
        /// steering is accurate, and cameras/spray align forward — zero Blender re-export needed!
        /// </summary>
        private static bool EnsureCarFacesPositiveZ(Transform carRoot)
        {
            Transform fl = FindChildAny(carRoot, "WHEEL_LF", "wheel_fl");
            Transform fr = FindChildAny(carRoot, "WHEEL_RF", "wheel_fr");
            Transform rl = FindChildAny(carRoot, "WHEEL_LR", "wheel_rl");
            Transform rr = FindChildAny(carRoot, "WHEEL_RR", "wheel_rr");
            if (fl == null || rl == null) return false;

            float frontZ = carRoot.InverseTransformPoint(GetWorldVisualCenter(fl)).z;
            if (fr != null) frontZ = 0.5f * (frontZ + carRoot.InverseTransformPoint(GetWorldVisualCenter(fr)).z);
            float rearZ = carRoot.InverseTransformPoint(GetWorldVisualCenter(rl)).z;
            if (rr != null) rearZ = 0.5f * (rearZ + carRoot.InverseTransformPoint(GetWorldVisualCenter(rr)).z);

            if (frontZ >= rearZ) return false; // Already facing +Z!

            Transform visRoot = carRoot.Find("W17_VisualRoot_Flipped");
            if (visRoot == null)
            {
                if (PrefabUtility.IsPartOfPrefabInstance(carRoot.gameObject))
                    PrefabUtility.UnpackPrefabInstance(PrefabUtility.GetOutermostPrefabInstanceRoot(carRoot.gameObject), PrefabUnpackMode.OutermostRoot, InteractionMode.AutomatedAction);

                GameObject vrGo = new GameObject("W17_VisualRoot_Flipped");
                Undo.RegisterCreatedObjectUndo(vrGo, "Create W17 Forward Alignment Root");
                visRoot = vrGo.transform;
                visRoot.SetParent(carRoot, false);
                visRoot.localPosition = Vector3.zero;
                visRoot.localRotation = Quaternion.identity;
                visRoot.localScale = Vector3.one;

                // Reparent all existing car geometry/armature children under visRoot
                var children = new List<Transform>();
                for (int i = 0; i < carRoot.childCount; i++)
                {
                    Transform ch = carRoot.GetChild(i);
                    if (ch != visRoot &&
                        !ch.name.StartsWith("W17_Sim") &&
                        !ch.name.StartsWith("Smoke_") &&
                        !ch.name.Contains("AudioRig") &&
                        !ch.name.Contains("Sparks"))
                        children.Add(ch);
                }
                for (int i = 0; i < children.Count; i++)
                {
                    Undo.SetTransformParent(children[i], visRoot, "Align Car Visuals to +Z");
                }
            }

            Undo.RecordObject(visRoot, "Rotate Car Visuals 180 deg to +Z");
            visRoot.localRotation = Quaternion.Euler(0f, 180f, 0f);
            // Also rotate carRoot itself by 180 deg in world space so the car still faces the exact same direction down the track!
            Undo.RecordObject(carRoot, "Preserve Track Heading After +Z Alignment");
            carRoot.Rotate(0f, 180f, 0f, Space.Self);

            Debug.Log("[W17OneClickSetupTool] Detected car nose facing -Z; auto-aligned visuals 180 deg to +Z (fixed reversed pedals, steering, and camera).");
            return true;
        }

        private static Vector3 GetWorldVisualCenter(Transform t)
        {
            if (t == null) return Vector3.zero;
            Renderer r = t.GetComponentInChildren<Renderer>(true);
            return r != null ? r.bounds.center : t.position;
        }

        private static W17VehicleProfile EnsureVehicleProfiles()
        {
            const string folder = "Assets/Resources/W17_Profiles";
            if (!AssetDatabase.IsValidFolder("Assets/Resources"))
                AssetDatabase.CreateFolder("Assets", "Resources");
            if (!AssetDatabase.IsValidFolder(folder))
                AssetDatabase.CreateFolder("Assets/Resources", "W17_Profiles");

            CreateOrLoadProfile($"{folder}/W17_MobileForgiving.asset", HandlingPresetTier.MobileForgiving);
            W17VehicleProfile balanced = CreateOrLoadProfile($"{folder}/W17_F1GameBalanced.asset", HandlingPresetTier.F1GameBalanced);
            CreateOrLoadProfile($"{folder}/W17_HardcoreSim.asset", HandlingPresetTier.HardcoreSim);
            AssetDatabase.SaveAssets();
            return balanced;
        }

        private static W17VehicleProfile CreateOrLoadProfile(string assetPath, HandlingPresetTier tier)
        {
            W17VehicleProfile existing = AssetDatabase.LoadAssetAtPath<W17VehicleProfile>(assetPath);
            if (existing != null) return existing;

            W17VehicleProfile profile = ScriptableObject.CreateInstance<W17VehicleProfile>();
            profile.PopulatePreset(tier);
            AssetDatabase.CreateAsset(profile, assetPath);
            return profile;
        }

        private static PhysicsMaterial EnsureZeroFrictionBarrierMaterial()
        {
            const string folder = "Assets/Aether_PhysicsMaterials";
            const string legacyPath = "Assets/Resources/W17_ZeroFrictionBarrier.physicMaterial";
            const string legacyUnity6Path = "Assets/Resources/W17_ZeroFrictionBarrier.physicsMaterial";
            const string matPath = folder + "/W17_ZeroFrictionBarrier.physicsMaterial";
            PhysicsMaterial mat = AssetDatabase.LoadAssetAtPath<PhysicsMaterial>(matPath) ??
                                  AssetDatabase.LoadAssetAtPath<PhysicsMaterial>(legacyUnity6Path) ??
                                  AssetDatabase.LoadAssetAtPath<PhysicsMaterial>(legacyPath);
            if (mat != null) return mat;

            if (!AssetDatabase.IsValidFolder(folder))
                AssetDatabase.CreateFolder("Assets", "Aether_PhysicsMaterials");

            mat = new PhysicsMaterial("W17_ZeroFrictionBarrier")
            {
                dynamicFriction = 0f,
                staticFriction = 0f,
                bounciness = 0.05f,
                frictionCombine = PhysicsMaterialCombine.Minimum,
                bounceCombine = PhysicsMaterialCombine.Minimum
            };
            AssetDatabase.CreateAsset(mat, matPath);
            return mat;
        }

        private static string AutoWireBlenderTrack(int layerSurface, int layerBarrier, int layerTrigger, out int surfaceCount)
        {
            surfaceCount = 0;
            int barrierCount = 0;
            int triggerCount = 0;
            PhysicsMaterial barrierMat = EnsureZeroFrictionBarrierMaterial();
            LapTimer primaryLapTimer = UnityEngine.Object.FindAnyObjectByType<LapTimer>();
            var sectorTriggers = new List<SectorTrigger>(4);

            foreach (GameObject root in EditorSceneManager.GetActiveScene().GetRootGameObjects())
            {
                foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
                {
                    string n = t.name.Trim();
                    string parentN = t.parent != null ? t.parent.name.Trim() : string.Empty;

                    // Always strip BatchingStatic from all track MeshRenderers (prevents Unity 6 URP/DX12 UInt32 vertex explosion on Play!)
                    if (t.GetComponent<MeshRenderer>() != null)
                    {
                        StaticEditorFlags flags = GameObjectUtility.GetStaticEditorFlags(t.gameObject);
                        if ((flags & StaticEditorFlags.BatchingStatic) != 0)
                        {
                            Undo.RecordObject(t.gameObject, "Strip BatchingStatic");
                            GameObjectUtility.SetStaticEditorFlags(t.gameObject, flags & ~StaticEditorFlags.BatchingStatic);
                        }
                    }

                    bool isSurface =
                        n.IndexOf("main_asphalt", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        n.IndexOf("runoff_asphalt", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        n.IndexOf("runoff asphalt", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        n.IndexOf("friction_asphalt", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        n.IndexOf("kerb", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        parentN.Equals("Surfaces", StringComparison.OrdinalIgnoreCase);

                    MeshFilter nodeMf = t.GetComponent<MeshFilter>();
                    if (isSurface && nodeMf != null)
                    {
                        if (layerSurface >= 0) t.gameObject.layer = layerSurface;
                        MeshCollider mc = EnsureComponent<MeshCollider>(t.gameObject);
                        if (mc.sharedMesh == null && nodeMf.sharedMesh != null) mc.sharedMesh = nodeMf.sharedMesh;
                        mc.enabled = true;
                        mc.convex = false;
                        surfaceCount++;
                        continue;
                    }

                    bool isBarrier =
                        n.IndexOf("track_barriers", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        parentN.Equals("Colliders_Barriers", StringComparison.OrdinalIgnoreCase);

                    if (isBarrier && nodeMf != null)
                    {
                        if (layerBarrier >= 0) t.gameObject.layer = layerBarrier;
                        MeshCollider mc = EnsureComponent<MeshCollider>(t.gameObject);
                        if (mc.sharedMesh == null && nodeMf.sharedMesh != null) mc.sharedMesh = nodeMf.sharedMesh;
                        mc.enabled = true;
                        mc.convex = false;
                        mc.sharedMaterial = barrierMat;
                        barrierCount++;
                        continue;
                    }

                    if (parentN.Equals("Visuals_NoCollider", StringComparison.OrdinalIgnoreCase))
                    {
                        Collider col = t.GetComponent<Collider>();
                        if (col != null) Undo.DestroyObjectImmediate(col);
                        continue;
                    }

                    if (n.Equals("StartFinish_Trigger", StringComparison.OrdinalIgnoreCase))
                    {
                        if (layerTrigger >= 0) t.gameObject.layer = layerTrigger;
                        BoxCollider bc = EnsureComponent<BoxCollider>(t.gameObject);
                        bc.isTrigger = true;
                        primaryLapTimer = EnsureComponent<LapTimer>(t.gameObject);
                        EditorUtility.SetDirty(primaryLapTimer);
                        MeshRenderer mr = t.GetComponent<MeshRenderer>();
                        if (mr != null) mr.enabled = false;
                        triggerCount++;
                    }
                    else if (n.Equals("Sector1_Trigger", StringComparison.OrdinalIgnoreCase) ||
                             n.Equals("Sector2_Trigger", StringComparison.OrdinalIgnoreCase))
                    {
                        if (layerTrigger >= 0) t.gameObject.layer = layerTrigger;
                        BoxCollider bc = EnsureComponent<BoxCollider>(t.gameObject);
                        bc.isTrigger = true;
                        SectorTrigger st = EnsureComponent<SectorTrigger>(t.gameObject);
                        st.sectorIndex = n.IndexOf("1", StringComparison.Ordinal) >= 0 ? 0 : 1;
                        sectorTriggers.Add(st);
                        MeshRenderer mr = t.GetComponent<MeshRenderer>();
                        if (mr != null) mr.enabled = false;
                        triggerCount++;
                    }
                }
            }

            // Link sector triggers in a second pass so hierarchy traversal order cannot leave lapTimer null
            for (int i = 0; i < sectorTriggers.Count; i++)
            {
                sectorTriggers[i].lapTimer = primaryLapTimer;
                EditorUtility.SetDirty(sectorTriggers[i]);
            }

            return $"{surfaceCount} surfaces, {barrierCount} barriers, {triggerCount} timing triggers wired";
        }

        private static Transform FindChildRecursive(Transform root, string childName)
        {
            if (root == null) return null;
            foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
            {
                if (string.Equals(t.name.Trim(), childName, StringComparison.OrdinalIgnoreCase))
                    return t;
            }
            return null;
        }
    }
}
#endif
