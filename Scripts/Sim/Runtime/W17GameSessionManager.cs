using System;
using UnityEngine;
using UnityEngine.SceneManagement;
using Aether.Pipeline;
using Aether.Hud;
using Aether.Sim;

namespace Aether.Driving
{
    public enum W17GraphicsTier
    {
        Battery60Fps = 0,
        BalancedHigh60Fps = 1,
        Xiaomi13ProUltra = 2
    }

    /// <summary>
    /// Serializable AC-style Pit Garage car setup payload synced live with AetherVehiclePhysics
    /// and persisted across Main Menu -> Track Scene transitions.
    /// </summary>
    [Serializable]
    public struct W17CarSetupData
    {
        // Aero (Z-Mode high-downforce wing ClA)
        public float frontWingClA;
        public float rearWingClA;
        public bool autoActiveAero;

        // Tyres & Fuel
        public PirelliCompound2026 compound;
        public float fuelKg;
        public bool tyreBlankets;
        public float targetTyrePressureBar;

        // Brakes, Diff, Gearbox & ERS
        public float brakeBiasFrontPercent;
        public float brakePressurePercent;
        public float diffPowerLock;
        public float diffCoastLock;
        public float diffPreloadNm;
        public float finalDriveRatio;
        public ErsDeployMode ersMode;

        // Suspension, Heave & Packers
        public float frontCornerSpringNPerM;
        public float rearCornerSpringNPerM;
        public float frontHeaveSpringNPerM;
        public float rearHeaveSpringNPerM;
        public float frontArbNPerM;
        public float rearArbNPerM;
        public float frontPackerGapMm;
        public float rearPackerGapMm;
        public float rideHeightOffsetMm;

        // 4-Way Dampers (Slow/Fast Bump & Rebound)
        public float frontBumpSlow;
        public float frontBumpFast;
        public float frontReboundSlow;
        public float frontReboundFast;
        public float rearBumpSlow;
        public float rearBumpFast;
        public float rearReboundSlow;
        public float rearReboundFast;
        public float damperKneeVelMms;

        // Alignment & Kinematics
        public float frontCamberDeg;
        public float rearCamberDeg;
        public float frontToeDeg;
        public float rearToeDeg;
        public float ackermannFactor;
        public float antiDiveFactor;
        public float antiSquatFactor;

        // Steering & Analog Pedal Controls
        public float tiltSensitivity;
        public float steeringDeadZone;
        public float steeringExpo;
        public float steeringResponse;
        public int pedalInputMode; // 0=VerticalSlideAnalog, 1=ProgressiveHoldRamp, 2=HybridSlideAndRamp
        public float throttleGamma;
        public float throttleDeadZoneBottom;
        public float throttleDeadZoneTop;
        public float brakeGamma;
        public float brakeDeadZoneBottom;
        public float brakeDeadZoneTop;

        // Handling & Driver Assists
        public HandlingPresetTier handlingTier;
        public TractionControlMode tractionControl;
        public bool absEnabled;
        public float yawStabilization;
        public float trackSurfaceGrip;

        public void SanitizeDefaults()
        {
            var d = CreateW17StockDefaults();
            if (frontWingClA <= 0.1f) frontWingClA = d.frontWingClA;
            if (rearWingClA <= 0.1f) rearWingClA = d.rearWingClA;
            if (fuelKg <= 0.5f) fuelKg = d.fuelKg;
            if (targetTyrePressureBar <= 0.5f) targetTyrePressureBar = d.targetTyrePressureBar;
            if (brakeBiasFrontPercent <= 10f) brakeBiasFrontPercent = d.brakeBiasFrontPercent;
            if (brakePressurePercent <= 10f) brakePressurePercent = d.brakePressurePercent;
            if (diffPreloadNm <= 0.5f) diffPreloadNm = d.diffPreloadNm;
            if (finalDriveRatio <= 0.5f) finalDriveRatio = d.finalDriveRatio;
            if (frontCornerSpringNPerM <= 1000f) frontCornerSpringNPerM = d.frontCornerSpringNPerM;
            if (rearCornerSpringNPerM <= 1000f) rearCornerSpringNPerM = d.rearCornerSpringNPerM;
            if (frontHeaveSpringNPerM <= 1000f) frontHeaveSpringNPerM = d.frontHeaveSpringNPerM;
            if (rearHeaveSpringNPerM <= 1000f) rearHeaveSpringNPerM = d.rearHeaveSpringNPerM;
            if (frontArbNPerM <= 500f) frontArbNPerM = d.frontArbNPerM;
            if (rearArbNPerM <= 500f) rearArbNPerM = d.rearArbNPerM;
            if (frontPackerGapMm <= 0.5f) frontPackerGapMm = d.frontPackerGapMm;
            if (rearPackerGapMm <= 0.5f) rearPackerGapMm = d.rearPackerGapMm;
            if (frontBumpSlow <= 100f) frontBumpSlow = d.frontBumpSlow;
            if (frontBumpFast <= 100f) frontBumpFast = d.frontBumpFast;
            if (frontReboundSlow <= 100f) frontReboundSlow = d.frontReboundSlow;
            if (frontReboundFast <= 100f) frontReboundFast = d.frontReboundFast;
            if (rearBumpSlow <= 100f) rearBumpSlow = d.rearBumpSlow;
            if (rearBumpFast <= 100f) rearBumpFast = d.rearBumpFast;
            if (rearReboundSlow <= 100f) rearReboundSlow = d.rearReboundSlow;
            if (rearReboundFast <= 100f) rearReboundFast = d.rearReboundFast;
            if (damperKneeVelMms <= 5f) damperKneeVelMms = d.damperKneeVelMms;
            if (ackermannFactor <= 0.001f) ackermannFactor = d.ackermannFactor;
            if (antiDiveFactor <= 0.001f) antiDiveFactor = d.antiDiveFactor;
            if (antiSquatFactor <= 0.001f) antiSquatFactor = d.antiSquatFactor;
            if (tiltSensitivity <= 0.1f) tiltSensitivity = d.tiltSensitivity;
            if (steeringExpo <= 0.5f) steeringExpo = d.steeringExpo;
            if (steeringResponse <= 0.5f) steeringResponse = d.steeringResponse;
            if (throttleGamma <= 0.2f) throttleGamma = d.throttleGamma;
            if (throttleDeadZoneTop <= 0.5f) throttleDeadZoneTop = d.throttleDeadZoneTop;
            if (brakeGamma <= 0.2f) brakeGamma = d.brakeGamma;
            if (brakeDeadZoneTop <= 0.5f) brakeDeadZoneTop = d.brakeDeadZoneTop;
            if (trackSurfaceGrip <= 0.2f) trackSurfaceGrip = d.trackSurfaceGrip;
        }

        public static W17CarSetupData CreateW17StockDefaults()
        {
            return new W17CarSetupData
            {
                frontWingClA = 1.32f,
                rearWingClA = 1.30f,
                autoActiveAero = true,
                compound = PirelliCompound2026.C3Medium,
                fuelKg = 55f,
                tyreBlankets = true,
                targetTyrePressureBar = 1.62f,
                brakeBiasFrontPercent = 57.5f,
                brakePressurePercent = 100f,
                diffPowerLock = 0.58f,
                diffCoastLock = 0.24f,
                diffPreloadNm = 45f,
                finalDriveRatio = 4.15f,
                ersMode = ErsDeployMode.Balanced,
                frontCornerSpringNPerM = 126000f,
                rearCornerSpringNPerM = 124000f,
                frontHeaveSpringNPerM = 185000f,
                rearHeaveSpringNPerM = 165000f,
                frontArbNPerM = 34000f,
                rearArbNPerM = 28000f,
                frontPackerGapMm = 36f,
                rearPackerGapMm = 42f,
                rideHeightOffsetMm = 0f,
                frontBumpSlow = 8800f,
                frontBumpFast = 4800f,
                frontReboundSlow = 11200f,
                frontReboundFast = 5800f,
                rearBumpSlow = 8200f,
                rearBumpFast = 4400f,
                rearReboundSlow = 10400f,
                rearReboundFast = 5400f,
                damperKneeVelMms = 65f,
                frontCamberDeg = -3.1f,
                rearCamberDeg = -1.9f,
                frontToeDeg = -0.18f,
                rearToeDeg = 0.20f,
                ackermannFactor = 0.24f,
                antiDiveFactor = 0.28f,
                antiSquatFactor = 0.24f,
                tiltSensitivity = 1.0f,
                steeringDeadZone = 0.085f,
                steeringExpo = 1.50f,
                steeringResponse = 8.2f,
                pedalInputMode = 1, // ProgressiveHoldRamp (realistic & forgiving default on mobile touch)
                throttleGamma = 1.28f,
                throttleDeadZoneBottom = 0.06f,
                throttleDeadZoneTop = 0.92f,
                brakeGamma = 1.45f,
                brakeDeadZoneBottom = 0.06f,
                brakeDeadZoneTop = 0.92f,
                handlingTier = HandlingPresetTier.F1GameBalanced,
                tractionControl = TractionControlMode.Medium,
                absEnabled = true,
                yawStabilization = 0.42f,
                trackSurfaceGrip = 1.0f
            };
        }

        public static W17CarSetupData CreateQualifyingAttackPreset()
        {
            var s = CreateW17StockDefaults();
            s.frontWingClA = 1.24f;
            s.rearWingClA = 1.34f;
            s.compound = PirelliCompound2026.C5Soft;
            s.fuelKg = 14f;
            s.ersMode = ErsDeployMode.Quali;
            s.brakeBiasFrontPercent = 55.5f;
            s.diffPowerLock = 0.64f;
            s.diffCoastLock = 0.20f;
            s.frontCornerSpringNPerM = 152000f;
            s.rearCornerSpringNPerM = 132000f;
            s.frontHeaveSpringNPerM = 215000f;
            s.rearHeaveSpringNPerM = 180000f;
            s.frontCamberDeg = -3.45f;
            s.rearCamberDeg = -2.10f;
            s.frontToeDeg = -0.14f;
            s.rearToeDeg = 0.18f;
            s.handlingTier = HandlingPresetTier.HardcoreSim;
            s.tractionControl = TractionControlMode.Off;
            s.absEnabled = false;
            return s;
        }

        public static W17CarSetupData CreateMonzaLowDragPreset()
        {
            var s = CreateW17StockDefaults();
            s.frontWingClA = 0.86f;
            s.rearWingClA = 0.74f;
            s.finalDriveRatio = 3.82f;
            s.frontHeaveSpringNPerM = 235000f;
            s.rearHeaveSpringNPerM = 195000f;
            s.frontBumpFast = 4600f;
            s.rearBumpFast = 4200f;
            s.frontCamberDeg = -2.75f;
            s.rearCamberDeg = -1.65f;
            s.frontToeDeg = -0.05f;
            s.rearToeDeg = 0.26f;
            s.brakeBiasFrontPercent = 56.0f;
            return s;
        }

        public static W17CarSetupData CreateMonacoMaxDownforcePreset()
        {
            var s = CreateW17StockDefaults();
            s.frontWingClA = 1.38f;
            s.rearWingClA = 1.46f;
            s.finalDriveRatio = 4.48f;
            s.frontCornerSpringNPerM = 118000f;
            s.rearCornerSpringNPerM = 104000f;
            s.frontArbNPerM = 26000f;
            s.rearArbNPerM = 22000f;
            s.frontBumpFast = 4200f;
            s.rearBumpFast = 3800f;
            s.diffPowerLock = 0.46f;
            s.diffCoastLock = 0.18f;
            s.frontCamberDeg = -3.60f;
            s.rearCamberDeg = -2.25f;
            return s;
        }
    }

    /// <summary>
    /// Persistent cross-scene game session manager (Main Menu <-> Track Scenes).
    /// Stores selected track, weather, graphics tier (Xiaomi 13 Pro / Mid-Tier Mobile),
    /// and AC-style Pit Setup, and applies them automatically whenever a track scene loads.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class W17GameSessionManager : MonoBehaviour
    {
        private const string PrefsKeySetup = "W17_CarSetup_v2";
        private const string PrefsKeyWeather = "W17_WeatherPreset_v1";
        private const string PrefsKeyGraphics = "W17_GraphicsTier_v1";

        public static W17GameSessionManager Instance { get; private set; }

        [Header("Scene Routing")]
        public string mainMenuSceneName = "W17_MainMenu";
        public string selectedTrackSceneName = "";
        public string selectedCarId = "w17_2026";

        [Header("Active Session State")]
        public TrackWeatherPreset selectedWeather = TrackWeatherPreset.Dry;
        public W17GraphicsTier selectedGraphicsTier = W17GraphicsTier.Xiaomi13ProUltra;
        public W17CarSetupData activeSetup = W17CarSetupData.CreateW17StockDefaults();

        private bool hasInitializedSetup;
        private bool launchedFromMainMenu;

        public static W17GameSessionManager EnsureInstance()
        {
            if (Instance != null) return Instance;
            W17GameSessionManager existing = FindAnyObjectByType<W17GameSessionManager>();
            if (existing != null)
            {
                Instance = existing;
                return existing;
            }
            GameObject go = new GameObject("W17_GameSessionManager");
            return go.AddComponent<W17GameSessionManager>();
        }

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(this);
                return;
            }
            Instance = this;
            DontDestroyOnLoad(gameObject);
            LoadFromPrefs();
            SceneManager.sceneLoaded += HandleSceneLoaded;
        }

        private void OnDestroy()
        {
            if (Instance == this)
            {
                SceneManager.sceneLoaded -= HandleSceneLoaded;
                Instance = null;
            }
        }

        public void LoadFromPrefs()
        {
            if (hasInitializedSetup) return;
            hasInitializedSetup = true;

            if (PlayerPrefs.HasKey(PrefsKeySetup))
            {
                try
                {
                    activeSetup = JsonUtility.FromJson<W17CarSetupData>(PlayerPrefs.GetString(PrefsKeySetup));
                    activeSetup.SanitizeDefaults();
                }
                catch
                {
                    activeSetup = W17CarSetupData.CreateW17StockDefaults();
                }
            }
            else
            {
                activeSetup = W17CarSetupData.CreateW17StockDefaults();
            }

            if (PlayerPrefs.HasKey(PrefsKeyWeather))
            {
                int w = PlayerPrefs.GetInt(PrefsKeyWeather, (int)TrackWeatherPreset.Dry);
                if (Enum.IsDefined(typeof(TrackWeatherPreset), w))
                    selectedWeather = (TrackWeatherPreset)w;
                else
                    selectedWeather = TrackWeatherPreset.Dry;
            }
            else
            {
                selectedWeather = TrackWeatherPreset.Dry;
            }

            if (PlayerPrefs.HasKey(PrefsKeyGraphics))
            {
                int g = PlayerPrefs.GetInt(PrefsKeyGraphics, (int)W17GraphicsTier.Xiaomi13ProUltra);
                if (Enum.IsDefined(typeof(W17GraphicsTier), g))
                    selectedGraphicsTier = (W17GraphicsTier)g;
                else
                    selectedGraphicsTier = W17GraphicsTier.Xiaomi13ProUltra;
            }
            else
            {
                selectedGraphicsTier = W17GraphicsTier.Xiaomi13ProUltra;
            }
        }


        public void SavePresetSlot(int slotIndex, string slotLabel, in W17CarSetupData data)
        {
            int idx = Mathf.Clamp(slotIndex, 1, 3);
            PlayerPrefs.SetString($"Aether_SetupPresetSlot_{idx}_v1", JsonUtility.ToJson(data));
            PlayerPrefs.SetString($"Aether_SetupPresetLabel_{idx}_v1", string.IsNullOrEmpty(slotLabel) ? $"CUSTOM {idx}" : slotLabel);
            PlayerPrefs.Save();
        }

        public bool TryLoadPresetSlot(int slotIndex, out W17CarSetupData data)
        {
            int idx = Mathf.Clamp(slotIndex, 1, 3);
            string key = $"Aether_SetupPresetSlot_{idx}_v1";
            if (!PlayerPrefs.HasKey(key))
            {
                data = W17CarSetupData.CreateW17StockDefaults();
                return false;
            }
            try
            {
                data = JsonUtility.FromJson<W17CarSetupData>(PlayerPrefs.GetString(key));
                data.SanitizeDefaults();
                return true;
            }
            catch
            {
                data = W17CarSetupData.CreateW17StockDefaults();
                return false;
            }
        }

        public bool HasPresetSlot(int slotIndex)
        {
            int idx = Mathf.Clamp(slotIndex, 1, 3);
            return PlayerPrefs.HasKey($"Aether_SetupPresetSlot_{idx}_v1");
        }

        public void SaveToPrefs()
        {
            PlayerPrefs.SetString(PrefsKeySetup, JsonUtility.ToJson(activeSetup));
            PlayerPrefs.SetInt(PrefsKeyWeather, (int)selectedWeather);
            PlayerPrefs.SetInt(PrefsKeyGraphics, (int)selectedGraphicsTier);
            PlayerPrefs.Save();
        }

        public void ResetSetupToStock()
        {
            activeSetup = W17CarSetupData.CreateW17StockDefaults();
            SaveToPrefs();
        }

        public void LaunchTrackScene(string sceneName)
        {
            SaveToPrefs();
            Time.timeScale = 1f;
            AudioListener.pause = false;
            if (!string.IsNullOrEmpty(sceneName))
                selectedTrackSceneName = sceneName;
            launchedFromMainMenu = true;

            if (!string.IsNullOrEmpty(selectedTrackSceneName) && Application.CanStreamedLevelBeLoaded(selectedTrackSceneName))
            {
                SceneManager.LoadScene(selectedTrackSceneName, LoadSceneMode.Single);
                return;
            }

            // Fallback: load first non-menu scene in Build Settings
            int count = SceneManager.sceneCountInBuildSettings;
            for (int i = 0; i < count; i++)
            {
                string path = SceneUtility.GetScenePathByBuildIndex(i);
                string name = System.IO.Path.GetFileNameWithoutExtension(path);
                if (!string.Equals(name, mainMenuSceneName, StringComparison.OrdinalIgnoreCase))
                {
                    selectedTrackSceneName = name;
                    SceneManager.LoadScene(i, LoadSceneMode.Single);
                    return;
                }
            }

            Debug.LogWarning("[W17 Session] No track scene found in Build Settings. Add your track scene in File -> Build Settings.");
        }

        public void RestartCurrentSession()
        {
            SaveToPrefs();
            Time.timeScale = 1f;
            AudioListener.pause = false;
            Scene current = SceneManager.GetActiveScene();
            if (current.buildIndex >= 0)
                SceneManager.LoadScene(current.buildIndex, LoadSceneMode.Single);
            else if (!string.IsNullOrEmpty(current.name))
                SceneManager.LoadScene(current.name, LoadSceneMode.Single);
            else if (SceneManager.sceneCountInBuildSettings > 0)
                SceneManager.LoadScene(0, LoadSceneMode.Single);
        }

        public void ReturnToMainMenu()
        {
            SaveToPrefs();
            launchedFromMainMenu = false;
            Time.timeScale = 1f;
            AudioListener.pause = false;
            if (!string.IsNullOrEmpty(mainMenuSceneName) && Application.CanStreamedLevelBeLoaded(mainMenuSceneName))
            {
                SceneManager.LoadScene(mainMenuSceneName, LoadSceneMode.Single);
            }
            else if (SceneManager.sceneCountInBuildSettings > 0)
            {
                SceneManager.LoadScene(0, LoadSceneMode.Single);
            }
        }

        private void HandleSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            Time.timeScale = 1f;
            AudioListener.pause = false;
            bool allowCarSwap = launchedFromMainMenu;
            launchedFromMainMenu = false;
            ApplySessionToActiveTrackScene(resetFuelAndTyres: true, allowCarSwap: allowCarSwap);
        }

        public void ApplySessionToActiveTrackScene(bool resetFuelAndTyres) =>
            ApplySessionToActiveTrackScene(resetFuelAndTyres, allowCarSwap: false);

        public void ApplySessionToActiveTrackScene(bool resetFuelAndTyres, bool allowCarSwap)
        {
            W17MobilePerformanceManager perf = FindAnyObjectByType<W17MobilePerformanceManager>();
            if (perf != null)
            {
                perf.ApplyGraphicsTier(selectedGraphicsTier);
            }
            W17RealTimeMirrorsController mirrors = FindAnyObjectByType<W17RealTimeMirrorsController>();
            if (mirrors != null)
            {
                mirrors.ApplyGraphicsTier(selectedGraphicsTier);
            }

            AetherVehiclePhysics physics = allowCarSwap
                ? EnsureSelectedCarSpawnedAndBound()
                : FindAnyObjectByType<AetherVehiclePhysics>();
            if (physics != null)
            {
                physics.ApplyLivePitSetup(in activeSetup, resetFuelAndTyres);
            }

            W17WeatherVisualController weather = FindAnyObjectByType<W17WeatherVisualController>();
            if (weather != null)
            {
                weather.SetWeatherPreset(selectedWeather, switchCompound: false);
            }
            else if (physics != null)
            {
                physics.SetWeatherPreset(selectedWeather, switchCompound: false);
            }

            MobileDriveInput mobileInput = FindAnyObjectByType<MobileDriveInput>();
            if (mobileInput != null)
            {
                mobileInput.SetTiltSensitivityScale(activeSetup.tiltSensitivity);
            }
        }

        private AetherVehiclePhysics EnsureSelectedCarSpawnedAndBound()
        {
            AetherVehiclePhysics existing = FindAnyObjectByType<AetherVehiclePhysics>();
            AetherContentRegistry reg = AetherContentRegistry.LoadRuntime();
            if (reg == null || string.IsNullOrEmpty(selectedCarId))
                return existing;

            AetherRegisteredCar entry = reg.FindCar(selectedCarId);
            if (entry == null || entry.carPrefab == null)
                return existing;

            // Never destroy the scene car if the candidate prefab has no AetherVehiclePhysics component
            if (entry.carPrefab.GetComponentInChildren<AetherVehiclePhysics>(true) == null)
            {
                Debug.LogWarning($"[W17 Session] Registered car prefab '{entry.carId}' is missing AetherVehiclePhysics; keeping existing scene car.");
                return existing;
            }

            // Exact normalized carId match (avoids substring collisions between e.g. 'w17' and 'w17_b')
            if (existing != null)
            {
                string existingId = existing.gameObject.name.Replace("(Clone)", string.Empty).Trim().ToLowerInvariant().Replace(" ", "_");
                if (string.Equals(existingId, entry.carId, StringComparison.OrdinalIgnoreCase))
                    return existing;
            }

            Vector3 spawnPos = existing != null ? existing.transform.position : Vector3.zero;
            Quaternion spawnRot = existing != null ? existing.transform.rotation : Quaternion.identity;

            if (existing != null)
            {
                GameObject sysRoot = GameObject.Find("W17_SceneSystems") ?? gameObject;
                Transform oldRoot = existing.transform;
                foreach (Camera cam in existing.GetComponentsInChildren<Camera>(true))
                {
                    if (cam.name.IndexOf("Mirror", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                    cam.transform.SetParent(sysRoot.transform, true);
                }
                foreach (AudioListener listener in existing.GetComponentsInChildren<AudioListener>(true))
                {
                    if (listener.transform.IsChildOf(oldRoot))
                        listener.transform.SetParent(sysRoot.transform, true);
                }
                foreach (ReflectionProbe probe in existing.GetComponentsInChildren<ReflectionProbe>(true))
                {
                    if (probe.transform.IsChildOf(oldRoot))
                        probe.transform.SetParent(sysRoot.transform, true);
                }

                existing.gameObject.SetActive(false);
                Destroy(existing.gameObject);
            }

            GameObject spawned = Instantiate(entry.carPrefab, spawnPos, spawnRot);
            spawned.name = entry.carId;
            AetherVehiclePhysics newPhys = spawned.GetComponentInChildren<AetherVehiclePhysics>(true);
            if (newPhys == null) return null;

            // Re-bind all preserved UI/HUD, FX, Mirrors, Audio, Culling & Camera controllers to the newly spawned car
            MobileDriveInput input = newPhys.GetComponent<MobileDriveInput>() ?? FindAnyObjectByType<MobileDriveInput>();
            if (input != null) input.AutoResolveAllTouchControls();
            LapTimer lapTimer = LapTimer.SelectBestLapTimer();
            if (lapTimer != null) lapTimer.SetTrackedPlayer(newPhys.transform);
            CmrtEssentialHudController cmrtHud = FindAnyObjectByType<CmrtEssentialHudController>();
            if (cmrtHud != null) cmrtHud.AssignReferences(newPhys, input, lapTimer);
            W17CmrtTrackMapWidget trackMap = FindAnyObjectByType<W17CmrtTrackMapWidget>();
            if (trackMap != null) trackMap.AssignVehicle(newPhys);
            W17MultiHudManager multiHud = FindAnyObjectByType<W17MultiHudManager>();
            if (multiHud != null) multiHud.AssignVehicle(newPhys);
            W17SimCameraRig camRig = FindAnyObjectByType<W17SimCameraRig>();
            if (camRig != null) camRig.AssignVehicle(newPhys);
            W17BoostButtonController boostBtn = FindAnyObjectByType<W17BoostButtonController>();
            if (boostBtn != null) boostBtn.AssignVehicle(newPhys);
            W17TyreEffectsController tyreFx = FindAnyObjectByType<W17TyreEffectsController>();
            if (tyreFx != null) tyreFx.AssignVehicle(newPhys);
            W17AudioTelemetryBridge audioBridge = FindAnyObjectByType<W17AudioTelemetryBridge>();
            if (audioBridge != null) audioBridge.AssignVehicle(newPhys);
            W17SimTelemetryDebugger simDbg = FindAnyObjectByType<W17SimTelemetryDebugger>();
            if (simDbg != null) simDbg.AssignVehicle(newPhys);
            W17CarVisualEffects visFx = FindAnyObjectByType<W17CarVisualEffects>();
            if (visFx != null) visFx.AutoWireFromCarHierarchy(newPhys);
            W17RealTimeMirrorsController mirrorsCtrl = newPhys.GetComponent<W17RealTimeMirrorsController>() ?? FindAnyObjectByType<W17RealTimeMirrorsController>();
            if (mirrorsCtrl != null) mirrorsCtrl.AutoWireFromCarHierarchy(newPhys.transform);
            AetherTrackPvsCuller pvs = FindAnyObjectByType<AetherTrackPvsCuller>();
            if (pvs != null && Camera.main != null) pvs.SetViewer(Camera.main.transform);

            return newPhys;
        }

    }
}
