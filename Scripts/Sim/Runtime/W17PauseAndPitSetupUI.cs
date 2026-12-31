using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using Aether.Hud;
using UnityEngine.UI;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;
#endif

namespace Aether.Driving
{
    /// <summary>
    /// Full AC / iRacing / Official F1-Grade In-Race Pause Menu & 7-Tab Scrollable Live Pit Garage.
    /// Exposes every real 333 Hz kernel parameter: Aero, Tyres & Pressure, Corner Springs, Heave/3rd Springs,
    /// ARBs, Packer Gaps, Ride Height, 4-Way Slow/Fast Bump & Rebound Dampers + Knee Velocity, Camber, Toe,
    /// Ackermann, Anti-Dive/Squat, Brake Bias & Pressure, E-Diff Power/Coast/Preload, Final Drive,
    /// Steering & Analog Pedal Deadzones/Curves, Assists, Factory Presets, and 3 Saveable Custom Preset Slots.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class W17PauseAndPitSetupUI : MonoBehaviour
    {
        [Header("Core References (Auto-wired)")]
        [SerializeField] private AetherVehiclePhysics vehiclePhysics;
        [SerializeField] private W17WeatherVisualController weatherController;
        [SerializeField] private W17MobilePerformanceManager perfManager;
        [SerializeField] private MobileDriveInput mobileInput;

        // Motorsport Sim Charcoal & Racing Red Palette
        private static readonly Color ColOverlay = new Color(0.035f, 0.039f, 0.047f, 0.88f);
        private static readonly Color ColPanel   = new Color(0.086f, 0.094f, 0.110f, 0.97f);
        private static readonly Color ColHeader  = new Color(0.055f, 0.059f, 0.071f, 0.99f);
        private static readonly Color ColRow     = new Color(0.115f, 0.127f, 0.148f, 0.96f);
        private static readonly Color ColRowAlt  = new Color(0.098f, 0.108f, 0.125f, 0.96f);
        private static readonly Color ColBorder  = new Color(0.200f, 0.216f, 0.247f, 0.92f);
        private static readonly Color ColAccent  = new Color(0.882f, 0.149f, 0.110f, 1.00f);
        private static readonly Color ColGreen   = new Color(0.120f, 0.560f, 0.300f, 1.00f);
        private static readonly Color ColText    = new Color(0.945f, 0.953f, 0.965f, 1.00f);
        private static readonly Color ColMuted   = new Color(0.580f, 0.608f, 0.651f, 1.00f);
        private static readonly Color ColDanger  = new Color(0.520f, 0.130f, 0.130f, 1.00f);

        private const int TabCount = 7;

        private W17GameSessionManager session;
        private W17MobileHapticsController hapticsController;
        private W17MultiHudManager multiHud;
        private LapTimer lapTimer;
        private W17CarSetupData workingSetup;
        private bool isPaused;

        private Font boldFont;
        private Font mediumFont;
        private Font displayFont;

        private GameObject canvasGo;
        private GameObject pauseBtnGo;
        private GameObject tyreTempsBtnGo;
        private Image tyreTempsBtnBorder;
        private Text tyreTempsBtnText;
        private CmrtEssentialHudController cmrtHud;
        private GameObject pauseMenuRoot;
        private GameObject pitSetupRoot;
        private GameObject simpleSetupPage;
        private GameObject tabStripGo;
        private RectTransform setupBodyRect;
        private Text pitHeaderTitleText;
        private Text advancedToggleBtnLabel;
        private bool showAdvancedSetup;

        private readonly GameObject[] setupPages = new GameObject[TabCount];
        private readonly Image[] setupTabLines = new Image[TabCount];
        private readonly Text[] setupTabTexts = new Text[TabCount];
        private readonly List<Action> sliderRefreshers = new List<Action>();
        private bool pitModifiedFuelOrCompound;

        private Text liveTelemetrySummaryText;
        private Text weatherCycleLabel;
        private Text hudCycleLabel;
        private Text trackLimitsToggleLabel;
        private W17TrackLimitsMonitor trackLimitsMonitor;
        private Text compoundBtnLabel;
        private Text blanketsBtnLabel;
        private Text activeAeroBtnLabel;
        private Text ersBtnLabel;
        private Text pedalModeBtnLabel;
        private Text handlingTierBtnLabel;
        private Text tcBtnLabel;
        private Text absBtnLabel;
        private Text hapticsBtnLabel;
        private Text simpleHandlingBtnLabel;
        private Text simpleTcBtnLabel;
        private Text simpleAbsBtnLabel;
        private Text simplePedalBtnLabel;
        private Text simpleCompoundBtnLabel;
        private Text simpleBlanketsBtnLabel;
        private Text simpleErsBtnLabel;
        private Text simpleHapticsBtnLabel;
        private Text presetStatusText;
        private readonly Text[] slotLoadLabels = new Text[3];

        private void Awake()
        {
            if (vehiclePhysics == null) vehiclePhysics = GetComponent<AetherVehiclePhysics>();
            if (vehiclePhysics == null) vehiclePhysics = FindAnyObjectByType<AetherVehiclePhysics>();
            if (weatherController == null) weatherController = GetComponent<W17WeatherVisualController>();
            if (weatherController == null) weatherController = FindAnyObjectByType<W17WeatherVisualController>();
            if (perfManager == null) perfManager = GetComponent<W17MobilePerformanceManager>();
            if (perfManager == null) perfManager = FindAnyObjectByType<W17MobilePerformanceManager>();
            if (mobileInput == null) mobileInput = GetComponent<MobileDriveInput>();
            if (mobileInput == null) mobileInput = FindAnyObjectByType<MobileDriveInput>();
            hapticsController = GetComponent<W17MobileHapticsController>();
            if (hapticsController == null) hapticsController = FindAnyObjectByType<W17MobileHapticsController>();
            multiHud = GetComponent<W17MultiHudManager>();
            if (multiHud == null) multiHud = FindAnyObjectByType<W17MultiHudManager>();
            lapTimer = LapTimer.SelectBestLapTimer();

            session = W17GameSessionManager.EnsureInstance();
        }

        private void Start()
        {
            EnsureEventSystem();
            boldFont = CmrtHudTheme.ArchivoBoldFont;
            mediumFont = CmrtHudTheme.ArchivoMediumFont;
            displayFont = CmrtHudTheme.OptiEdgarFont;

            SyncWorkingSetupFromCar();
            if (mobileInput != null)
                mobileInput.ApplyControlSetup(in workingSetup);

            BuildClassicPauseUi();
            SetPaused(false);
        }

        private static void EnsureEventSystem()
        {
            EventSystem es = FindAnyObjectByType<EventSystem>(FindObjectsInactive.Include);
            if (es == null)
            {
                GameObject esGo = new GameObject("EventSystem");
                es = esGo.AddComponent<EventSystem>();
            }
#if ENABLE_INPUT_SYSTEM
            InputSystemUIInputModule uiMod = es.GetComponent<InputSystemUIInputModule>();
            if (uiMod == null)
            {
                StandaloneInputModule legacy = es.GetComponent<StandaloneInputModule>();
                if (legacy != null) Destroy(legacy);
                uiMod = es.gameObject.AddComponent<InputSystemUIInputModule>();
            }
            uiMod.enabled = true;
#else
            StandaloneInputModule legacyMod = es.GetComponent<StandaloneInputModule>();
            if (legacyMod == null) legacyMod = es.gameObject.AddComponent<StandaloneInputModule>();
            legacyMod.enabled = true;
#endif
        }

        private void OnDestroy()
        {
            if (isPaused)
            {
                Time.timeScale = 1f;
                AudioListener.pause = false;
            }
            if (canvasGo != null) Destroy(canvasGo);
        }

        private void Update()
        {
            if (WasPauseKeyPressed())
            {
                if (pitSetupRoot != null && pitSetupRoot.activeSelf)
                    ClosePitSetupToPauseMenu();
                else
                    SetPaused(!isPaused);
            }
        }

        private static bool WasPauseKeyPressed()
        {
#if ENABLE_INPUT_SYSTEM
            if (Keyboard.current != null && (Keyboard.current.escapeKey.wasPressedThisFrame || Keyboard.current.pKey.wasPressedThisFrame))
                return true;
#endif
#if ENABLE_LEGACY_INPUT_MANAGER
            if (Input.GetKeyDown(KeyCode.Escape) || Input.GetKeyDown(KeyCode.P))
                return true;
#endif
            return false;
        }

        public void SetPaused(bool paused)
        {
            isPaused = paused;
            Time.timeScale = paused ? 0f : 1f;
            AudioListener.pause = paused;

            if (pauseBtnGo != null) pauseBtnGo.SetActive(!paused);
            if (tyreTempsBtnGo != null) tyreTempsBtnGo.SetActive(!paused);
            if (pauseMenuRoot != null) pauseMenuRoot.SetActive(paused);
            if (pitSetupRoot != null) pitSetupRoot.SetActive(false);

            if (paused)
            {
                SyncWorkingSetupFromCar();
                RefreshLabelsAndTelemetry();
            }
            else
            {
                RefreshTyreTempsButtonVisual();
            }
        }

        private void ToggleTyreTemps()
        {
            if (cmrtHud == null) cmrtHud = FindAnyObjectByType<CmrtEssentialHudController>();
            if (cmrtHud == null) return;
            cmrtHud.SetTyreTempsVisible(!cmrtHud.TyreTempsVisible);
            RefreshTyreTempsButtonVisual();
        }

        private void RefreshTyreTempsButtonVisual()
        {
            if (cmrtHud == null) cmrtHud = FindAnyObjectByType<CmrtEssentialHudController>();
            bool on = cmrtHud != null && cmrtHud.TyreTempsVisible;
            if (tyreTempsBtnBorder != null) tyreTempsBtnBorder.color = on ? ColAccent : ColBorder;
            if (tyreTempsBtnText != null) tyreTempsBtnText.color = on ? ColText : ColMuted;
        }

        private void OpenPitSetup()
        {
            pitModifiedFuelOrCompound = false;
            showAdvancedSetup = false;
            SyncWorkingSetupFromCar();
            if (pauseMenuRoot != null) pauseMenuRoot.SetActive(false);
            if (pitSetupRoot != null) pitSetupRoot.SetActive(true);
            ApplySetupComplexityMode();
            RefreshSliders();
            RefreshLabelsAndTelemetry();
        }

        private void ToggleAdvancedSetupMode()
        {
            showAdvancedSetup = !showAdvancedSetup;
            ApplySetupComplexityMode();
            RefreshSliders();
            RefreshLabelsAndTelemetry();
        }

        private void ApplySetupComplexityMode()
        {
            if (simpleSetupPage != null) simpleSetupPage.SetActive(!showAdvancedSetup);
            if (tabStripGo != null) tabStripGo.SetActive(showAdvancedSetup);
            if (setupBodyRect != null)
                setupBodyRect.anchorMax = new Vector2(0.985f, showAdvancedSetup ? 0.825f : 0.895f);
            if (pitHeaderTitleText != null)
                pitHeaderTitleText.text = showAdvancedSetup ? "ADVANCED CAR SETUP" : "CAR SETUP";
            if (advancedToggleBtnLabel != null)
                advancedToggleBtnLabel.text = showAdvancedSetup ? "SIMPLE VIEW" : "ADVANCED SETUP";

            if (showAdvancedSetup)
                SelectSetupTab(0);
            else
            {
                for (int i = 0; i < setupPages.Length; i++)
                    if (setupPages[i] != null) setupPages[i].SetActive(false);
            }
        }

        private void ClosePitSetupToPauseMenu()
        {
            if (pitSetupRoot != null) pitSetupRoot.SetActive(false);
            if (pauseMenuRoot != null) pauseMenuRoot.SetActive(true);
            RefreshLabelsAndTelemetry();
        }

        private void SyncWorkingSetupFromCar()
        {
            if (vehiclePhysics != null)
            {
                workingSetup = vehiclePhysics.GetCurrentSetupData();
                if (session != null)
                {
                    // Preserve user's persisted control & pedal tuning fields
                    workingSetup.tiltSensitivity = session.activeSetup.tiltSensitivity;
                    workingSetup.steeringDeadZone = session.activeSetup.steeringDeadZone;
                    workingSetup.steeringExpo = session.activeSetup.steeringExpo;
                    workingSetup.steeringResponse = session.activeSetup.steeringResponse;
                    workingSetup.pedalInputMode = session.activeSetup.pedalInputMode;
                    workingSetup.throttleGamma = session.activeSetup.throttleGamma;
                    workingSetup.throttleDeadZoneBottom = session.activeSetup.throttleDeadZoneBottom;
                    workingSetup.throttleDeadZoneTop = session.activeSetup.throttleDeadZoneTop;
                    workingSetup.brakeGamma = session.activeSetup.brakeGamma;
                    workingSetup.brakeDeadZoneBottom = session.activeSetup.brakeDeadZoneBottom;
                    workingSetup.brakeDeadZoneTop = session.activeSetup.brakeDeadZoneTop;
                }
            }
            else if (session != null)
            {
                workingSetup = session.activeSetup;
            }
            else
            {
                workingSetup = W17CarSetupData.CreateW17StockDefaults();
            }
            workingSetup.SanitizeDefaults();
        }

        private void ApplyWorkingSetupAndResume(bool resetFuelAndTyres)
        {
            bool shouldReset = resetFuelAndTyres || pitModifiedFuelOrCompound;
            workingSetup.SanitizeDefaults();

            if (session != null)
            {
                float savedStartFuel = session.activeSetup.fuelKg;
                session.activeSetup = workingSetup;
                if (!shouldReset)
                    session.activeSetup.fuelKg = savedStartFuel;
                session.SaveToPrefs();
            }
            if (vehiclePhysics != null)
                vehiclePhysics.ApplyLivePitSetup(in workingSetup, shouldReset);
            if (mobileInput != null)
                mobileInput.ApplyControlSetup(in workingSetup);
            if (perfManager != null && session != null)
                perfManager.ApplyGraphicsTier(session.selectedGraphicsTier);
            W17RealTimeMirrorsController mirrors = FindAnyObjectByType<W17RealTimeMirrorsController>();
            if (mirrors != null && session != null)
                mirrors.ApplyGraphicsTier(session.selectedGraphicsTier);

            pitModifiedFuelOrCompound = false;
            SetPaused(false);
        }

        private void LoadPresetIntoWorking(W17CarSetupData preset, string presetName)
        {
            // Keep player's personal steering/pedal sensitivity when switching car mechanical presets
            float tilt = workingSetup.tiltSensitivity;
            float sDz = workingSetup.steeringDeadZone;
            float sExpo = workingSetup.steeringExpo;
            float sResp = workingSetup.steeringResponse;
            int pMode = workingSetup.pedalInputMode;
            float tGam = workingSetup.throttleGamma;
            float tMin = workingSetup.throttleDeadZoneBottom;
            float tMax = workingSetup.throttleDeadZoneTop;
            float bGam = workingSetup.brakeGamma;
            float bMin = workingSetup.brakeDeadZoneBottom;
            float bMax = workingSetup.brakeDeadZoneTop;

            workingSetup = preset;
            workingSetup.SanitizeDefaults();
            workingSetup.tiltSensitivity = tilt;
            workingSetup.steeringDeadZone = sDz;
            workingSetup.steeringExpo = sExpo;
            workingSetup.steeringResponse = sResp;
            workingSetup.pedalInputMode = pMode;
            workingSetup.throttleGamma = tGam;
            workingSetup.throttleDeadZoneBottom = tMin;
            workingSetup.throttleDeadZoneTop = tMax;
            workingSetup.brakeGamma = bGam;
            workingSetup.brakeDeadZoneBottom = bMin;
            workingSetup.brakeDeadZoneTop = bMax;

            pitModifiedFuelOrCompound = true;
            RefreshSliders();
            RefreshLabelsAndTelemetry();
            if (presetStatusText != null)
                presetStatusText.text = $"LOADED PRESET: {presetName}  (Click APPLY to commit to car)";
        }

        private void BuildClassicPauseUi()
        {
            canvasGo = new GameObject("W17_ClassicPauseAndPitCanvas");
            Canvas canvas = canvasGo.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 120;

            CanvasScaler scaler = canvasGo.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;
            canvasGo.AddComponent<GraphicRaycaster>();

            GameObject safeRoot = CreateBox(canvasGo.transform, "SafeArea", Vector2.zero, Vector2.one, Color.clear);
            RectTransform safeRt = safeRoot.GetComponent<RectTransform>();
            Rect sa = Screen.safeArea;
            float sw = Mathf.Max(1f, Screen.width);
            float sh = Mathf.Max(1f, Screen.height);
            safeRt.anchorMin = new Vector2(sa.x / sw, sa.y / sh);
            safeRt.anchorMax = new Vector2((sa.x + sa.width) / sw, (sa.y + sa.height) / sh);

            // 1. Minimalist Top-Left Icon-Only Pause Button (58x58 square, 28px safe-area inset, clear above track map)
            GameObject pOuter = CreateBox(safeRoot.transform, "PauseButton", new Vector2(0f, 1f), new Vector2(0f, 1f), ColBorder);
            RectTransform pOuterRt = pOuter.GetComponent<RectTransform>();
            pOuterRt.pivot = new Vector2(0f, 1f);
            pOuterRt.anchoredPosition = new Vector2(28f, -24f);
            pOuterRt.sizeDelta = new Vector2(58f, 58f);
            pauseBtnGo = pOuter;

            GameObject pInner = CreateBox(pOuter.transform, "Inner", Vector2.zero, Vector2.one, new Color(0.06f, 0.08f, 0.10f, 0.88f));
            RectTransform prt = pInner.GetComponent<RectTransform>();
            prt.offsetMin = new Vector2(1f, 1f); prt.offsetMax = new Vector2(-1f, -1f);
            Button pBtn = pInner.AddComponent<Button>();
            pBtn.targetGraphic = pInner.GetComponent<Image>();
            pBtn.onClick.AddListener(() => SetPaused(true));

            // Two crisp vertical pause bars (no text)
            CreateBox(pInner.transform, "PauseBar_L", new Vector2(0.30f, 0.25f), new Vector2(0.44f, 0.75f), ColText).GetComponent<Image>().raycastTarget = false;
            CreateBox(pInner.transform, "PauseBar_R", new Vector2(0.56f, 0.25f), new Vector2(0.70f, 0.75f), ColText).GetComponent<Image>().raycastTarget = false;

            // 1b. Matching Tyre Temps Toggle Button right beside PauseButton (hidden by default)
            GameObject tOuter = CreateBox(safeRoot.transform, "TyreTempsButton", new Vector2(0f, 1f), new Vector2(0f, 1f), ColBorder);
            RectTransform tOuterRt = tOuter.GetComponent<RectTransform>();
            tOuterRt.pivot = new Vector2(0f, 1f);
            tOuterRt.anchoredPosition = new Vector2(98f, -24f);
            tOuterRt.sizeDelta = new Vector2(58f, 58f);
            tyreTempsBtnGo = tOuter;
            tyreTempsBtnBorder = tOuter.GetComponent<Image>();

            GameObject tInner = CreateBox(tOuter.transform, "Inner", Vector2.zero, Vector2.one, new Color(0.06f, 0.08f, 0.10f, 0.88f));
            RectTransform trt = tInner.GetComponent<RectTransform>();
            trt.offsetMin = new Vector2(1f, 1f); trt.offsetMax = new Vector2(-1f, -1f);
            Button tBtn = tInner.AddComponent<Button>();
            tBtn.targetGraphic = tInner.GetComponent<Image>();
            tyreTempsBtnText = CreateText(tInner.transform, "Lbl", "TYRE", boldFont, 13, ColMuted, TextAnchor.MiddleCenter, Vector2.zero, Vector2.one);
            tyreTempsBtnText.raycastTarget = false;
            tBtn.onClick.AddListener(ToggleTyreTemps);
            RefreshTyreTempsButtonVisual();

            // 2. Clean 2-Column Pause Overlay (fullscreen dim backdrop on canvasGo, interactive panels inside safeRoot)
            pauseMenuRoot = CreateBox(canvasGo.transform, "PauseOverlay", Vector2.zero, Vector2.one, ColOverlay);
            GameObject pauseSafe = CreateBox(pauseMenuRoot.transform, "PauseSafe", safeRt.anchorMin, safeRt.anchorMax, Color.clear);

            GameObject leftMenu = CreateFramedPanel(pauseSafe.transform, "PauseList", new Vector2(0.16f, 0.18f), new Vector2(0.45f, 0.82f));
            CreateSectionHeader(leftMenu.transform, "PAUSED", 0.88f, 1f);

            CreateFlatButton(leftMenu.transform, "ResumeBtn", "RESUME", boldFont, 19, ColAccent, Color.white,
                new Vector2(0.05f, 0.755f), new Vector2(0.95f, 0.845f), () => SetPaused(false), out _, out _);
            CreateFlatButton(leftMenu.transform, "PitBtn", "CAR SETUP", boldFont, 18, ColRow, ColText,
                new Vector2(0.05f, 0.642f), new Vector2(0.95f, 0.732f), OpenPitSetup, out _, out _);
            CreateFlatButton(leftMenu.transform, "HudBtn", "HUD: CMRT ESSENTIAL", boldFont, 18, ColRow, ColText,
                new Vector2(0.05f, 0.529f), new Vector2(0.95f, 0.619f), () =>
                {
                    if (multiHud == null) multiHud = FindAnyObjectByType<W17MultiHudManager>();
                    if (multiHud != null)
                        multiHud.CycleHudStyle();
                    else
                    {
                        W17HudStyle cur = W17MultiHudManager.GetSavedStyle();
                        W17HudStyle nxt = (W17HudStyle)(((int)cur + 1) % ((int)W17HudStyle.Hidden + 1));
                        W17MultiHudManager.SaveStylePreference(nxt);
                    }
                    RefreshLabelsAndTelemetry();
                }, out _, out hudCycleLabel);
            CreateFlatButton(leftMenu.transform, "WeatherBtn", "WEATHER: DRY", boldFont, 18, ColRow, ColText,
                new Vector2(0.05f, 0.416f), new Vector2(0.95f, 0.506f), () =>
                {
                    session.selectedWeather = (TrackWeatherPreset)(((int)session.selectedWeather + 1) % 3);
                    if (weatherController != null) weatherController.SetWeatherPreset(session.selectedWeather);
                    else if (vehiclePhysics != null) vehiclePhysics.SetWeatherPreset(session.selectedWeather, true);
                    SyncWorkingSetupFromCar();
                    RefreshLabelsAndTelemetry();
                }, out _, out weatherCycleLabel);
            CreateFlatButton(leftMenu.transform, "TrackLimitsBtn", "TRACK LIMITS: ON", boldFont, 18, ColRow, ColText,
                new Vector2(0.05f, 0.303f), new Vector2(0.95f, 0.393f), () =>
                {
                    if (trackLimitsMonitor == null) trackLimitsMonitor = FindAnyObjectByType<W17TrackLimitsMonitor>();
                    bool cur = trackLimitsMonitor != null
                        ? trackLimitsMonitor.TrackLimitsEnabled
                        : W17TrackLimitsMonitor.GetSavedTrackLimitsEnabled();
                    bool next = !cur;
                    if (trackLimitsMonitor != null)
                        trackLimitsMonitor.SetTrackLimitsEnabled(next);
                    else
                        W17TrackLimitsMonitor.SaveTrackLimitsEnabled(next);
                    RefreshLabelsAndTelemetry();
                }, out _, out trackLimitsToggleLabel);
            CreateFlatButton(leftMenu.transform, "RestartBtn", "RESTART", boldFont, 18, ColRow, ColText,
                new Vector2(0.05f, 0.190f), new Vector2(0.95f, 0.280f), () => session.RestartCurrentSession(), out _, out _);
            CreateFlatButton(leftMenu.transform, "ExitBtn", "MAIN MENU", boldFont, 18, ColDanger, ColText,
                new Vector2(0.05f, 0.055f), new Vector2(0.95f, 0.145f), () => session.ReturnToMainMenu(), out _, out _);

            GameObject rightInfo = CreateFramedPanel(pauseSafe.transform, "TelemetryInfo", new Vector2(0.47f, 0.18f), new Vector2(0.84f, 0.82f));
            CreateSectionHeader(rightInfo.transform, "SESSION INFO", 0.88f, 1f);
            liveTelemetrySummaryText = CreateText(rightInfo.transform, "Summary", "", mediumFont, 19, ColText, TextAnchor.UpperLeft,
                new Vector2(0.05f, 0.06f), new Vector2(0.95f, 0.83f));

            // 3. Simple-First Car Setup Window with ADVANCED SETUP toggle for full 7-tab sim garage
            pitSetupRoot = CreateBox(canvasGo.transform, "PitSetupOverlay", Vector2.zero, Vector2.one, ColOverlay);
            GameObject pitSafe = CreateBox(pitSetupRoot.transform, "PitSafe", safeRt.anchorMin, safeRt.anchorMax, Color.clear);
            GameObject pitWin = CreateFramedPanel(pitSafe.transform, "PitWindow", new Vector2(0.04f, 0.04f), new Vector2(0.96f, 0.96f));

            GameObject pitHdr = CreateBox(pitWin.transform, "PitHdr", new Vector2(0f, 0.91f), new Vector2(1f, 1f), ColHeader);
            CreateHairline(pitHdr.transform, false, 0f, ColBorder);
            pitHeaderTitleText = CreateText(pitHdr.transform, "T", "CAR SETUP", displayFont, 24, ColText, TextAnchor.MiddleLeft,
                new Vector2(0.025f, 0f), new Vector2(0.62f, 1f));
            CreateFlatButton(pitHdr.transform, "AdvancedToggleBtn", "ADVANCED SETUP", boldFont, 15, ColRow, ColText,
                new Vector2(0.66f, 0.16f), new Vector2(0.865f, 0.84f), ToggleAdvancedSetupMode, out _, out advancedToggleBtnLabel);
            CreateFlatButton(pitHdr.transform, "BackBtn", "< BACK", boldFont, 16, ColRow, ColText,
                new Vector2(0.88f, 0.16f), new Vector2(0.98f, 0.84f), ClosePitSetupToPauseMenu, out _, out _);

            // 7 Underline Tabs (hidden in Simple View)
            tabStripGo = CreateBox(pitWin.transform, "TabStrip", new Vector2(0f, 0.835f), new Vector2(1f, 0.91f), ColPanel);
            CreateHairline(tabStripGo.transform, false, 0f, ColBorder);
            string[] tabNames = { "AERO & TYRES", "SPRINGS & HEAVE", "DAMPERS", "GEOMETRY", "BRAKES & DIFF", "CONTROLS", "ASSISTS & PRESETS" };
            float tabW = 0.98f / TabCount;
            for (int i = 0; i < TabCount; i++)
            {
                int idx = i;
                float x0 = 0.01f + i * tabW;
                GameObject tgo = CreateBox(tabStripGo.transform, $"Tab_{i}", new Vector2(x0, 0f), new Vector2(x0 + tabW - 0.004f, 1f), Color.clear);
                Button tb = tgo.AddComponent<Button>();
                tb.transition = Selectable.Transition.None;
                tb.onClick.AddListener(() => SelectSetupTab(idx));
                setupTabTexts[i] = CreateText(tgo.transform, "L", tabNames[i], boldFont, 14, ColMuted, TextAnchor.MiddleCenter, Vector2.zero, Vector2.one);
                setupTabLines[i] = CreateBox(tgo.transform, "UL", new Vector2(0.04f, 0f), new Vector2(0.96f, 0.07f), ColAccent).GetComponent<Image>();
            }

            GameObject body = CreateBox(pitWin.transform, "Body", new Vector2(0.015f, 0.125f), new Vector2(0.985f, 0.895f), Color.clear);
            setupBodyRect = body.GetComponent<RectTransform>();

            // SIMPLE VIEW (default when opening Car Setup — clean, jargon-free mobile essentials)
            Transform cSimple = CreateScrollablePage(body.transform, "P_SimpleSetup", out simpleSetupPage);
            AddScrollSectionTitle(cSimple, "DRIVING MODE & ASSISTS");
            AddScrollButtonRow(cSimple,
                ("MODE", () => { workingSetup.handlingTier = (HandlingPresetTier)(((int)workingSetup.handlingTier + 1) % 3); RefreshLabelsAndTelemetry(); }), t => simpleHandlingBtnLabel = t,
                ("TC", () => { workingSetup.tractionControl = (TractionControlMode)(((int)workingSetup.tractionControl + 1) % 3); RefreshLabelsAndTelemetry(); }), t => simpleTcBtnLabel = t,
                ("ABS", () => { workingSetup.absEnabled = !workingSetup.absEnabled; RefreshLabelsAndTelemetry(); }), t => simpleAbsBtnLabel = t);
            AddScrollButtonRow(cSimple,
                ("PEDAL MODE", () => { workingSetup.pedalInputMode = (workingSetup.pedalInputMode + 1) % 3; RefreshLabelsAndTelemetry(); }), t => simplePedalBtnLabel = t,
                ("HAPTICS", () =>
                {
                    bool cur = hapticsController != null ? hapticsController.HapticsEnabled : (PlayerPrefs.GetInt(W17MobileHapticsController.PrefsKeyHapticsEnabled, 1) != 0);
                    bool next = !cur;
                    if (hapticsController != null) hapticsController.HapticsEnabled = next;
                    else { PlayerPrefs.SetInt(W17MobileHapticsController.PrefsKeyHapticsEnabled, next ? 1 : 0); PlayerPrefs.Save(); }
                    RefreshLabelsAndTelemetry();
                }), t => simpleHapticsBtnLabel = t,
                ("CAL TILT", () =>
                {
                    if (mobileInput != null) mobileInput.CalibrateSteering();
                }), null);

            AddScrollSectionTitle(cSimple, "STEERING FEEL");
            AddScrollSlider(cSimple, "STEERING SENSITIVITY (Higher = sharper tilt turn-in)", 0.50f, 1.80f, () => workingSetup.tiltSensitivity, v => $"{v:F2}x", v => workingSetup.tiltSensitivity = v);
            AddScrollSlider(cSimple, "STEERING SMOOTHNESS (Lower = calmer on straights)", 4f, 25f, () => workingSetup.steeringResponse, v => $"{v:F1}", v => workingSetup.steeringResponse = v);

            AddScrollSectionTitle(cSimple, "TYRES, FUEL & BRAKES");
            AddScrollButtonRow(cSimple,
                ("TYRES", () => { workingSetup.compound = (PirelliCompound2026)(((int)workingSetup.compound + 1) % 7); pitModifiedFuelOrCompound = true; RefreshLabelsAndTelemetry(); }), t => simpleCompoundBtnLabel = t,
                ("BLANKETS", () => { workingSetup.tyreBlankets = !workingSetup.tyreBlankets; pitModifiedFuelOrCompound = true; RefreshLabelsAndTelemetry(); }), t => simpleBlanketsBtnLabel = t,
                ("BATTERY", () => { workingSetup.ersMode = (ErsDeployMode)(((int)workingSetup.ersMode + 1) % 5); RefreshLabelsAndTelemetry(); }), t => simpleErsBtnLabel = t);
            AddScrollSlider(cSimple, "FUEL LOAD (Less fuel = lighter & faster)", 8f, 110f, () => workingSetup.fuelKg, v => $"{v:F0} kg", v => { workingSetup.fuelKg = v; pitModifiedFuelOrCompound = true; });
            AddScrollSlider(cSimple, "BRAKE BALANCE (Higher % = more stable braking)", 48f, 63f, () => workingSetup.brakeBiasFrontPercent, v => $"{v:F1}% Front", v => workingSetup.brakeBiasFrontPercent = v);

            AddScrollSectionTitle(cSimple, "QUICK PRESETS  (Need springs, dampers & aero? Tap ADVANCED SETUP above)");
            AddScrollButtonRow(cSimple,
                ("BALANCED", () => LoadPresetIntoWorking(W17CarSetupData.CreateW17StockDefaults(), "BALANCED")), null,
                ("QUALIFYING", () => LoadPresetIntoWorking(W17CarSetupData.CreateQualifyingAttackPreset(), "QUALIFYING")), null,
                ("HIGH SPEED", () => LoadPresetIntoWorking(W17CarSetupData.CreateMonzaLowDragPreset(), "HIGH SPEED (MONZA)")), null);
            AddScrollButtonRow(cSimple,
                ("MAX GRIP (MONACO)", () => LoadPresetIntoWorking(W17CarSetupData.CreateMonacoMaxDownforcePreset(), "MAX GRIP (MONACO)")), null);

            // TAB 0: AERO & TYRES
            Transform c0 = CreateScrollablePage(body.transform, "P_AeroTyres", out setupPages[0]);
            AddScrollSlider(c0, "FRONT WING DOWNFORCE (Z-MODE ClA)", 0.55f, 1.50f, () => workingSetup.frontWingClA, v => $"{v:F2}", v => workingSetup.frontWingClA = v);
            AddScrollSlider(c0, "REAR WING DOWNFORCE (Z-MODE ClA)", 0.50f, 1.75f, () => workingSetup.rearWingClA, v => $"{v:F2}", v => workingSetup.rearWingClA = v);
            AddScrollButtonRow(c0,
                ("AUTO ACTIVE AERO", () => { workingSetup.autoActiveAero = !workingSetup.autoActiveAero; RefreshLabelsAndTelemetry(); }), t => activeAeroBtnLabel = t,
                ("COMPOUND", () => { workingSetup.compound = (PirelliCompound2026)(((int)workingSetup.compound + 1) % 7); pitModifiedFuelOrCompound = true; RefreshLabelsAndTelemetry(); }), t => compoundBtnLabel = t,
                ("TYRE BLANKETS", () => { workingSetup.tyreBlankets = !workingSetup.tyreBlankets; pitModifiedFuelOrCompound = true; RefreshLabelsAndTelemetry(); }), t => blanketsBtnLabel = t);
            AddScrollSlider(c0, "TARGET HOT TYRE PRESSURE (BAR / PSI)", 1.30f, 2.15f, () => workingSetup.targetTyrePressureBar, v => $"{v:F2} bar ({v * 14.5038f:F1} psi)", v => { workingSetup.targetTyrePressureBar = v; pitModifiedFuelOrCompound = true; });
            AddScrollSlider(c0, "FUEL LOAD (KG)", 8f, 110f, () => workingSetup.fuelKg, v => $"{v:F0} kg", v => { workingSetup.fuelKg = v; pitModifiedFuelOrCompound = true; });

            // TAB 1: SPRINGS, HEAVE, ARBs & RIDE HEIGHT
            Transform c1 = CreateScrollablePage(body.transform, "P_SpringsHeave", out setupPages[1]);
            AddScrollSlider(c1, "FRONT CORNER SPRING RATE (kN/m)", 60f, 260f, () => workingSetup.frontCornerSpringNPerM / 1000f, v => $"{v:F0} kN/m", v => workingSetup.frontCornerSpringNPerM = v * 1000f);
            AddScrollSlider(c1, "REAR CORNER SPRING RATE (kN/m)", 55f, 240f, () => workingSetup.rearCornerSpringNPerM / 1000f, v => $"{v:F0} kN/m", v => workingSetup.rearCornerSpringNPerM = v * 1000f);
            AddScrollSlider(c1, "FRONT HEAVE / 3RD SPRING (kN/m)", 50f, 360f, () => workingSetup.frontHeaveSpringNPerM / 1000f, v => $"{v:F0} kN/m", v => workingSetup.frontHeaveSpringNPerM = v * 1000f);
            AddScrollSlider(c1, "REAR HEAVE / 3RD SPRING (kN/m)", 45f, 320f, () => workingSetup.rearHeaveSpringNPerM / 1000f, v => $"{v:F0} kN/m", v => workingSetup.rearHeaveSpringNPerM = v * 1000f);
            AddScrollSlider(c1, "FRONT ANTI-ROLL BAR (kN/m)", 10f, 120f, () => workingSetup.frontArbNPerM / 1000f, v => $"{v:F0} kN/m", v => workingSetup.frontArbNPerM = v * 1000f);
            AddScrollSlider(c1, "REAR ANTI-ROLL BAR (kN/m)", 5f, 85f, () => workingSetup.rearArbNPerM / 1000f, v => $"{v:F0} kN/m", v => workingSetup.rearArbNPerM = v * 1000f);
            AddScrollSlider(c1, "FRONT BUMPSTOP / PACKER GAP (mm)", 6f, 48f, () => workingSetup.frontPackerGapMm, v => $"{v:F1} mm", v => workingSetup.frontPackerGapMm = v);
            AddScrollSlider(c1, "REAR BUMPSTOP / PACKER GAP (mm)", 6f, 52f, () => workingSetup.rearPackerGapMm, v => $"{v:F1} mm", v => workingSetup.rearPackerGapMm = v);
            AddScrollSlider(c1, "CHASSIS RIDE HEIGHT OFFSET (mm)", -12f, 22f, () => workingSetup.rideHeightOffsetMm, v => $"{v:+0.0;-0.0;0.0} mm", v => workingSetup.rideHeightOffsetMm = v);

            // TAB 2: 4-WAY DAMPERS
            Transform c2 = CreateScrollablePage(body.transform, "P_Dampers", out setupPages[2]);
            AddScrollSlider(c2, "FRONT SLOW BUMP (Ns/m)", 3000f, 22000f, () => workingSetup.frontBumpSlow, v => $"{v:F0} Ns/m", v => workingSetup.frontBumpSlow = v);
            AddScrollSlider(c2, "FRONT FAST BUMP — KERBS (Ns/m)", 1500f, 14000f, () => workingSetup.frontBumpFast, v => $"{v:F0} Ns/m", v => workingSetup.frontBumpFast = v);
            AddScrollSlider(c2, "FRONT SLOW REBOUND (Ns/m)", 3500f, 26000f, () => workingSetup.frontReboundSlow, v => $"{v:F0} Ns/m", v => workingSetup.frontReboundSlow = v);
            AddScrollSlider(c2, "FRONT FAST REBOUND (Ns/m)", 1800f, 16000f, () => workingSetup.frontReboundFast, v => $"{v:F0} Ns/m", v => workingSetup.frontReboundFast = v);
            AddScrollSlider(c2, "REAR SLOW BUMP (Ns/m)", 3000f, 22000f, () => workingSetup.rearBumpSlow, v => $"{v:F0} Ns/m", v => workingSetup.rearBumpSlow = v);
            AddScrollSlider(c2, "REAR FAST BUMP — KERBS (Ns/m)", 1500f, 14000f, () => workingSetup.rearBumpFast, v => $"{v:F0} Ns/m", v => workingSetup.rearBumpFast = v);
            AddScrollSlider(c2, "REAR SLOW REBOUND (Ns/m)", 3500f, 26000f, () => workingSetup.rearReboundSlow, v => $"{v:F0} Ns/m", v => workingSetup.rearReboundSlow = v);
            AddScrollSlider(c2, "REAR FAST REBOUND (Ns/m)", 1800f, 16000f, () => workingSetup.rearReboundFast, v => $"{v:F0} Ns/m", v => workingSetup.rearReboundFast = v);
            AddScrollSlider(c2, "DAMPER BLOW-OFF KNEE VELOCITY (mm/s)", 25f, 140f, () => workingSetup.damperKneeVelMms, v => $"{v:F0} mm/s", v => workingSetup.damperKneeVelMms = v);

            // TAB 3: GEOMETRY & ALIGNMENT
            Transform c3 = CreateScrollablePage(body.transform, "P_Geometry", out setupPages[3]);
            AddScrollSlider(c3, "FRONT STATIC CAMBER (DEG)", -4.5f, -0.8f, () => workingSetup.frontCamberDeg, v => $"{v:F2}°", v => workingSetup.frontCamberDeg = v);
            AddScrollSlider(c3, "REAR STATIC CAMBER (DEG)", -3.5f, -0.5f, () => workingSetup.rearCamberDeg, v => $"{v:F2}°", v => workingSetup.rearCamberDeg = v);
            AddScrollSlider(c3, "FRONT TOE ANGLE (NEG = TOE-OUT)", -0.40f, 0.30f, () => workingSetup.frontToeDeg, v => $"{v:+0.00;-0.00;0.00}°", v => workingSetup.frontToeDeg = v);
            AddScrollSlider(c3, "REAR TOE ANGLE (POS = TOE-IN)", -0.10f, 0.55f, () => workingSetup.rearToeDeg, v => $"{v:+0.00;-0.00;0.00}°", v => workingSetup.rearToeDeg = v);
            AddScrollSlider(c3, "STEERING ACKERMANN GEOMETRY (%)", 0f, 60f, () => workingSetup.ackermannFactor * 100f, v => $"{v:F0}%", v => workingSetup.ackermannFactor = v * 0.01f);
            AddScrollSlider(c3, "FRONT ANTI-DIVE GEOMETRY (%)", 0f, 60f, () => workingSetup.antiDiveFactor * 100f, v => $"{v:F0}%", v => workingSetup.antiDiveFactor = v * 0.01f);
            AddScrollSlider(c3, "REAR ANTI-SQUAT GEOMETRY (%)", 0f, 60f, () => workingSetup.antiSquatFactor * 100f, v => $"{v:F0}%", v => workingSetup.antiSquatFactor = v * 0.01f);

            // TAB 4: BRAKES, DIFF & GEARBOX
            Transform c4 = CreateScrollablePage(body.transform, "P_BrakesDiff", out setupPages[4]);
            AddScrollSlider(c4, "BRAKE BIAS (FRONT %)", 48f, 63f, () => workingSetup.brakeBiasFrontPercent, v => $"{v:F1}%", v => workingSetup.brakeBiasFrontPercent = v);
            AddScrollSlider(c4, "BRAKE PRESSURE / MAX TORQUE (%)", 70f, 115f, () => workingSetup.brakePressurePercent, v => $"{v:F0}%", v => workingSetup.brakePressurePercent = v);
            AddScrollSlider(c4, "E-DIFF ON-THROTTLE POWER LOCK (%)", 10f, 90f, () => workingSetup.diffPowerLock * 100f, v => $"{v:F0}%", v => workingSetup.diffPowerLock = v * 0.01f);
            AddScrollSlider(c4, "E-DIFF OFF-THROTTLE COAST LOCK (%)", 10f, 70f, () => workingSetup.diffCoastLock * 100f, v => $"{v:F0}%", v => workingSetup.diffCoastLock = v * 0.01f);
            AddScrollSlider(c4, "DIFFERENTIAL PRELOAD (Nm)", 15f, 180f, () => workingSetup.diffPreloadNm, v => $"{v:F0} Nm", v => workingSetup.diffPreloadNm = v);
            AddScrollSlider(c4, "FINAL DRIVE GEAR RATIO (LOW = TOP SPEED)", 3.40f, 5.00f, () => workingSetup.finalDriveRatio, v => $"{v:F2}:1", v => workingSetup.finalDriveRatio = v);
            AddScrollButtonRow(c4,
                ("ERS STRAT", () => { workingSetup.ersMode = (ErsDeployMode)(((int)workingSetup.ersMode + 1) % 5); RefreshLabelsAndTelemetry(); }), t => ersBtnLabel = t);

            // TAB 5: CONTROLS & ANALOG PEDALS
            Transform c5 = CreateScrollablePage(body.transform, "P_Controls", out setupPages[5]);
            AddScrollButtonRow(c5,
                ("PEDAL MODE", () => { workingSetup.pedalInputMode = (workingSetup.pedalInputMode + 1) % 3; RefreshLabelsAndTelemetry(); }), t => pedalModeBtnLabel = t);
            AddScrollSlider(c5, "STEERING TILT SENSITIVITY", 0.50f, 1.80f, () => workingSetup.tiltSensitivity, v => $"{v:F2}x", v => workingSetup.tiltSensitivity = v);
            AddScrollSlider(c5, "STEERING CENTER DEADZONE (%)", 0f, 15f, () => workingSetup.steeringDeadZone * 100f, v => $"{v:F1}%", v => workingSetup.steeringDeadZone = v * 0.01f);
            AddScrollSlider(c5, "STEERING NON-LINEARITY / EXPO", 1.00f, 2.60f, () => workingSetup.steeringExpo, v => $"{v:F2}x", v => workingSetup.steeringExpo = v);
            AddScrollSlider(c5, "STEERING SMOOTHING / RESPONSE", 4f, 25f, () => workingSetup.steeringResponse, v => $"{v:F1}", v => workingSetup.steeringResponse = v);
            AddScrollSlider(c5, "THROTTLE SENSITIVITY GAMMA (1.35 = SIM)", 0.70f, 2.30f, () => workingSetup.throttleGamma, v => $"{v:F2}", v => workingSetup.throttleGamma = v);
            AddScrollSlider(c5, "THROTTLE LOWER DEADZONE (%)", 0f, 18f, () => workingSetup.throttleDeadZoneBottom * 100f, v => $"{v:F0}%", v => workingSetup.throttleDeadZoneBottom = v * 0.01f);
            AddScrollSlider(c5, "THROTTLE UPPER SATURATION LOCK (%)", 75f, 100f, () => workingSetup.throttleDeadZoneTop * 100f, v => $"{v:F0}%", v => workingSetup.throttleDeadZoneTop = v * 0.01f);
            AddScrollSlider(c5, "BRAKE LOAD-CELL GAMMA (1.65 = SIM)", 0.70f, 2.50f, () => workingSetup.brakeGamma, v => $"{v:F2}", v => workingSetup.brakeGamma = v);
            AddScrollSlider(c5, "BRAKE LOWER DEADZONE (%)", 0f, 18f, () => workingSetup.brakeDeadZoneBottom * 100f, v => $"{v:F0}%", v => workingSetup.brakeDeadZoneBottom = v * 0.01f);
            AddScrollSlider(c5, "BRAKE UPPER SATURATION LOCK (%)", 75f, 100f, () => workingSetup.brakeDeadZoneTop * 100f, v => $"{v:F0}%", v => workingSetup.brakeDeadZoneTop = v * 0.01f);

            // TAB 6: ASSISTS & SAVEABLE PRESETS
            Transform c6 = CreateScrollablePage(body.transform, "P_AssistsPresets", out setupPages[6]);
            AddScrollButtonRow(c6,
                ("HANDLING TIER", () => { workingSetup.handlingTier = (HandlingPresetTier)(((int)workingSetup.handlingTier + 1) % 3); RefreshLabelsAndTelemetry(); }), t => handlingTierBtnLabel = t,
                ("TC", () => { workingSetup.tractionControl = (TractionControlMode)(((int)workingSetup.tractionControl + 1) % 3); RefreshLabelsAndTelemetry(); }), t => tcBtnLabel = t,
                ("ABS", () => { workingSetup.absEnabled = !workingSetup.absEnabled; RefreshLabelsAndTelemetry(); }), t => absBtnLabel = t);
            AddScrollButtonRow(c6,
                ("HAPTICS", () =>
                {
                    bool cur = hapticsController != null ? hapticsController.HapticsEnabled : (PlayerPrefs.GetInt(W17MobileHapticsController.PrefsKeyHapticsEnabled, 1) != 0);
                    bool next = !cur;
                    if (hapticsController != null) hapticsController.HapticsEnabled = next;
                    else { PlayerPrefs.SetInt(W17MobileHapticsController.PrefsKeyHapticsEnabled, next ? 1 : 0); PlayerPrefs.Save(); }
                    RefreshLabelsAndTelemetry();
                }), t => hapticsBtnLabel = t);
            AddScrollSlider(c6, "YAW STABILITY ASSIST (%)", 0f, 100f, () => workingSetup.yawStabilization * 100f, v => $"{v:F0}%", v => workingSetup.yawStabilization = v * 0.01f);

            AddScrollSectionTitle(c6, "FACTORY SIM PRESETS");
            AddScrollButtonRow(c6,
                ("STOCK BALANCED", () => LoadPresetIntoWorking(W17CarSetupData.CreateW17StockDefaults(), "STOCK BALANCED")), null,
                ("QUALIFYING ATTACK", () => LoadPresetIntoWorking(W17CarSetupData.CreateQualifyingAttackPreset(), "QUALIFYING ATTACK")), null,
                ("MONZA LOW DRAG", () => LoadPresetIntoWorking(W17CarSetupData.CreateMonzaLowDragPreset(), "MONZA LOW DRAG")), null);
            AddScrollButtonRow(c6,
                ("MONACO MAX DF", () => LoadPresetIntoWorking(W17CarSetupData.CreateMonacoMaxDownforcePreset(), "MONACO MAX DF")), null);

            AddScrollSectionTitle(c6, "YOUR SAVEABLE CUSTOM SETUP SLOTS");
            for (int slot = 1; slot <= 3; slot++)
            {
                int slotIdx = slot;
                AddScrollButtonRow(c6,
                    ($"SAVE SLOT {slotIdx}", () =>
                    {
                        if (session != null)
                        {
                            session.SavePresetSlot(slotIdx, $"CUSTOM {slotIdx}", in workingSetup);
                            RefreshLabelsAndTelemetry();
                            if (presetStatusText != null) presetStatusText.text = $"SAVED CURRENT SETUP TO CUSTOM SLOT {slotIdx}!";
                        }
                    }), null,
                    ($"LOAD SLOT {slotIdx}", () =>
                    {
                        if (session != null && session.TryLoadPresetSlot(slotIdx, out W17CarSetupData loaded))
                        {
                            workingSetup = loaded;
                            pitModifiedFuelOrCompound = true;
                            RefreshSliders();
                            RefreshLabelsAndTelemetry();
                            if (presetStatusText != null) presetStatusText.text = $"LOADED CUSTOM SLOT {slotIdx} (Click APPLY to commit)";
                        }
                        else if (presetStatusText != null)
                        {
                            presetStatusText.text = $"CUSTOM SLOT {slotIdx} IS EMPTY — SAVE A SETUP FIRST";
                        }
                    }), t => slotLoadLabels[slotIdx - 1] = t);
            }

            GameObject statusRow = CreateLayoutRow(c6, "PresetStatus", 38f, Color.clear);
            presetStatusText = CreateText(statusRow.transform, "T", "Select a Factory Preset or Save/Load your own setup slots above.", mediumFont, 15, ColMuted, TextAnchor.MiddleLeft, new Vector2(0.01f, 0f), new Vector2(0.99f, 1f));

            // Footer Bar
            GameObject pFoot = CreateBox(pitWin.transform, "PitFooter", new Vector2(0f, 0f), new Vector2(1f, 0.11f), ColHeader);
            CreateHairline(pFoot.transform, false, 1f, ColBorder);
            CreateFlatButton(pFoot.transform, "CancelBtn", "CANCEL", boldFont, 16, ColRow, ColText,
                new Vector2(0.02f, 0.18f), new Vector2(0.18f, 0.82f), ClosePitSetupToPauseMenu, out _, out _);
            CreateFlatButton(pFoot.transform, "ResetBtn", "RESET DEFAULTS", boldFont, 16, ColDanger, ColText,
                new Vector2(0.20f, 0.18f), new Vector2(0.40f, 0.82f), () =>
                {
                    workingSetup = W17CarSetupData.CreateW17StockDefaults();
                    RefreshSliders();
                    ApplyWorkingSetupAndResume(resetFuelAndTyres: true);
                }, out _, out _);
            CreateFlatButton(pFoot.transform, "ApplyPitBtn", "APPLY + NEW TYRES", boldFont, 16, ColGreen, Color.white,
                new Vector2(0.42f, 0.18f), new Vector2(0.70f, 0.82f), () => ApplyWorkingSetupAndResume(resetFuelAndTyres: true), out _, out _);
            CreateFlatButton(pFoot.transform, "ApplyBtn", "APPLY & DRIVE", boldFont, 18, ColAccent, Color.white,
                new Vector2(0.72f, 0.18f), new Vector2(0.98f, 0.82f), () => ApplyWorkingSetupAndResume(resetFuelAndTyres: false), out _, out _);
        }

        private void SelectSetupTab(int idx)
        {
            for (int i = 0; i < setupPages.Length; i++)
            {
                if (setupPages[i] != null) setupPages[i].SetActive(i == idx);
                if (setupTabLines[i] != null) setupTabLines[i].enabled = (i == idx);
                if (setupTabTexts[i] != null) setupTabTexts[i].color = (i == idx) ? ColText : ColMuted;
            }
        }

        private void RefreshLabelsAndTelemetry()
        {
            if (trackLimitsMonitor == null) trackLimitsMonitor = FindAnyObjectByType<W17TrackLimitsMonitor>();
            bool trackLimitsOn = trackLimitsMonitor != null
                ? trackLimitsMonitor.TrackLimitsEnabled
                : W17TrackLimitsMonitor.GetSavedTrackLimitsEnabled();

            if (liveTelemetrySummaryText != null)
            {
                if (lapTimer == null) lapTimer = LapTimer.SelectBestLapTimer();
                string curLap = lapTimer != null && lapTimer.RaceStarted ? $"LAP {lapTimer.CurrentLap}  ({LapTimer.FormatTime(lapTimer.CurrentLapTime)})" : "OUT LAP";
                string bestLap = lapTimer != null && lapTimer.HasBestLap ? LapTimer.FormatTime(lapTimer.BestLapTime) : "--:--.---";
                string validStr = lapTimer != null && !lapTimer.IsCurrentLapValid ? "INVALIDATED (TRACK LIMITS)" : "VALID";
                float fuel = vehiclePhysics != null ? vehiclePhysics.FuelKg : workingSetup.fuelKg;
                int soc = vehiclePhysics != null ? Mathf.RoundToInt(vehiclePhysics.BatterySoC * 100f) : 85;
                string cmp = TireThermalParameters.GetCompoundShortName(workingSetup.compound);

                liveTelemetrySummaryText.text =
                    $"LAP:          {curLap}\n" +
                    $"BEST:         {bestLap}\n" +
                    $"STATUS:       {validStr}\n" +
                    $"TRACK LIMITS: {(trackLimitsOn ? "ON" : "OFF")}\n\n" +
                    $"MODE:         {workingSetup.handlingTier}\n" +
                    $"TYRES:        {cmp}\n" +
                    $"FUEL:         {fuel:F1} kg\n" +
                    $"BATTERY:      {soc}%  ({workingSetup.ersMode})\n" +
                    $"BRAKES:       {workingSetup.brakeBiasFrontPercent:F1}% Front";
            }

            if (hudCycleLabel != null)
            {
                W17HudStyle st = multiHud != null ? multiHud.ActiveStyle : W17MultiHudManager.GetSavedStyle();
                hudCycleLabel.text = "HUD: " + W17MultiHudManager.GetStyleDisplayName(st);
            }
            if (weatherCycleLabel != null) weatherCycleLabel.text = $"WEATHER: {session.selectedWeather.ToString().ToUpperInvariant()}";
            if (trackLimitsToggleLabel != null) trackLimitsToggleLabel.text = $"TRACK LIMITS: {(trackLimitsOn ? "ON" : "OFF")}";

            string cmpShort = TireThermalParameters.GetCompoundShortName(workingSetup.compound);
            string blanketsTxt = $"BLANKETS: {(workingSetup.tyreBlankets ? "ON" : "OFF")}";
            string ersTxt = $"ERS: {workingSetup.ersMode.ToString().ToUpperInvariant()}";
            string modeName = workingSetup.pedalInputMode == 0 ? "ANALOG SLIDE" : (workingSetup.pedalInputMode == 1 ? "PROGRESSIVE RAMP" : "HYBRID SLIDE");
            string tierTxt = $"MODE: {workingSetup.handlingTier.ToString().ToUpperInvariant()}";
            string tcTxt = $"TC: {workingSetup.tractionControl.ToString().ToUpperInvariant()}";
            string absTxt = $"ABS: {(workingSetup.absEnabled ? "ON" : "OFF")}";
            bool hOn = hapticsController != null ? hapticsController.HapticsEnabled : (PlayerPrefs.GetInt(W17MobileHapticsController.PrefsKeyHapticsEnabled, 1) != 0);
            string hapTxt = $"HAPTICS: {(hOn ? "ON" : "OFF")}";

            if (compoundBtnLabel != null) compoundBtnLabel.text = $"COMPOUND: {cmpShort}";
            if (blanketsBtnLabel != null) blanketsBtnLabel.text = $"TYRE {blanketsTxt}";
            if (activeAeroBtnLabel != null) activeAeroBtnLabel.text = $"AUTO X-AERO: {(workingSetup.autoActiveAero ? "ON" : "OFF")}";
            if (ersBtnLabel != null) ersBtnLabel.text = $"ERS STRAT: {workingSetup.ersMode.ToString().ToUpperInvariant()}";
            if (pedalModeBtnLabel != null) pedalModeBtnLabel.text = $"PEDAL MODE: {modeName}";
            if (handlingTierBtnLabel != null) handlingTierBtnLabel.text = $"PHYSICS: {workingSetup.handlingTier.ToString().ToUpperInvariant()}";
            if (tcBtnLabel != null) tcBtnLabel.text = tcTxt;
            if (absBtnLabel != null) absBtnLabel.text = absTxt;
            if (hapticsBtnLabel != null) hapticsBtnLabel.text = hapTxt;

            if (simpleCompoundBtnLabel != null) simpleCompoundBtnLabel.text = $"TYRES: {cmpShort}";
            if (simpleBlanketsBtnLabel != null) simpleBlanketsBtnLabel.text = blanketsTxt;
            if (simpleErsBtnLabel != null) simpleErsBtnLabel.text = ersTxt;
            if (simplePedalBtnLabel != null) simplePedalBtnLabel.text = $"PEDALS: {modeName}";
            if (simpleHandlingBtnLabel != null) simpleHandlingBtnLabel.text = tierTxt;
            if (simpleTcBtnLabel != null) simpleTcBtnLabel.text = tcTxt;
            if (simpleAbsBtnLabel != null) simpleAbsBtnLabel.text = absTxt;
            if (simpleHapticsBtnLabel != null) simpleHapticsBtnLabel.text = hapTxt;

            for (int i = 0; i < 3; i++)
            {
                if (slotLoadLabels[i] != null)
                {
                    bool saved = session != null && session.HasPresetSlot(i + 1);
                    slotLoadLabels[i].text = saved ? $"LOAD SLOT {i + 1} (SAVED)" : $"LOAD SLOT {i + 1} (EMPTY)";
                }
            }
        }

        private void RefreshSliders()
        {
            for (int i = 0; i < sliderRefreshers.Count; i++) sliderRefreshers[i]?.Invoke();
        }

        private Transform CreateScrollablePage(Transform parent, string name, out GameObject pageRoot)
        {
            pageRoot = CreateBox(parent, name, Vector2.zero, Vector2.one, Color.clear);
            ScrollRect sr = pageRoot.AddComponent<ScrollRect>();
            sr.horizontal = false;
            sr.vertical = true;
            sr.movementType = ScrollRect.MovementType.Elastic;
            sr.scrollSensitivity = 32f;

            GameObject viewport = CreateBox(pageRoot.transform, "Viewport", Vector2.zero, Vector2.one, Color.clear);
            viewport.AddComponent<RectMask2D>();

            GameObject content = new GameObject("Content", typeof(RectTransform));
            content.transform.SetParent(viewport.transform, false);
            RectTransform crt = content.GetComponent<RectTransform>();
            crt.anchorMin = new Vector2(0f, 1f);
            crt.anchorMax = new Vector2(1f, 1f);
            crt.pivot = new Vector2(0.5f, 1f);
            crt.anchoredPosition = Vector2.zero;
            crt.sizeDelta = Vector2.zero;

            VerticalLayoutGroup vlg = content.AddComponent<VerticalLayoutGroup>();
            vlg.spacing = 8f;
            vlg.padding = new RectOffset(8, 8, 8, 16);
            vlg.childControlWidth = true;
            vlg.childControlHeight = false;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;

            ContentSizeFitter csf = content.AddComponent<ContentSizeFitter>();
            csf.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            sr.viewport = viewport.GetComponent<RectTransform>();
            sr.content = crt;
            return content.transform;
        }

        private GameObject CreateLayoutRow(Transform parent, string name, float height, Color bgColor)
        {
            GameObject go = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(LayoutElement));
            go.transform.SetParent(parent, false);
            go.GetComponent<Image>().color = bgColor;
            LayoutElement le = go.GetComponent<LayoutElement>();
            le.preferredHeight = height;
            le.minHeight = height;
            return go;
        }

        private void AddScrollSectionTitle(Transform parent, string title)
        {
            GameObject row = CreateLayoutRow(parent, "Hdr_" + title, 34f, ColHeader);
            CreateText(row.transform, "L", title, boldFont, 15, ColAccent, TextAnchor.MiddleLeft, new Vector2(0.015f, 0f), new Vector2(0.985f, 1f));
        }

        private void AddScrollSlider(
            Transform parent,
            string title,
            float min,
            float max,
            Func<float> getter,
            Func<float, string> formatter,
            Action<float> setter)
        {
            GameObject row = CreateLayoutRow(parent, "Row_" + title, 62f, ColRowAlt);
            CreateText(row.transform, "Title", title, boldFont, 15, ColText, TextAnchor.MiddleLeft, new Vector2(0.015f, 0.48f), new Vector2(0.72f, 0.96f));
            Text valText = CreateText(row.transform, "Val", formatter(getter()), boldFont, 16, ColAccent, TextAnchor.MiddleRight, new Vector2(0.72f, 0.48f), new Vector2(0.985f, 0.96f));

            GameObject slGo = CreateBox(row.transform, "Slider", new Vector2(0.015f, 0.08f), new Vector2(0.985f, 0.46f), new Color(0.18f, 0.20f, 0.23f, 1f));
            Slider sl = slGo.AddComponent<Slider>();
            sl.minValue = min;
            sl.maxValue = max;

            GameObject fillArea = CreateBox(slGo.transform, "FillArea", Vector2.zero, Vector2.one, Color.clear);
            GameObject fill = CreateBox(fillArea.transform, "Fill", Vector2.zero, Vector2.one, ColAccent);
            sl.fillRect = fill.GetComponent<RectTransform>();

            GameObject handleArea = CreateBox(slGo.transform, "HandleArea", Vector2.zero, Vector2.one, Color.clear);
            GameObject handle = CreateBox(handleArea.transform, "Handle", new Vector2(0f, 0f), new Vector2(0f, 1f), Color.white);
            handle.GetComponent<RectTransform>().sizeDelta = new Vector2(22f, 0f);
            sl.handleRect = handle.GetComponent<RectTransform>();
            sl.targetGraphic = handle.GetComponent<Image>();

            sl.SetValueWithoutNotify(Mathf.Clamp(getter(), min, max));
            sl.onValueChanged.AddListener(v => { setter(v); valText.text = formatter(v); });
            sliderRefreshers.Add(() =>
            {
                float cur = Mathf.Clamp(getter(), min, max);
                sl.SetValueWithoutNotify(cur);
                valText.text = formatter(cur);
            });
        }



        private void AddScrollButtonRow(
            Transform parent,
            (string label, Action onClick) b1,
            (string label, Action onClick)? b2,
            (string label, Action onClick)? b3,
            out Text t1,
            out Text t2,
            out Text t3)
        {
            t1 = null; t2 = null; t3 = null;
            GameObject row = CreateLayoutRow(parent, "BtnRow", 54f, Color.clear);
            int count = 1 + (b2.HasValue ? 1 : 0) + (b3.HasValue ? 1 : 0);
            float w = 1f / count;
            CreateFlatButton(row.transform, "B1", b1.label, boldFont, 15, ColRow, ColText, new Vector2(0f, 0.05f), new Vector2(w - 0.01f, 0.95f), b1.onClick, out _, out t1);
            if (b2.HasValue)
                CreateFlatButton(row.transform, "B2", b2.Value.label, boldFont, 15, ColRow, ColText, new Vector2(w + 0.005f, 0.05f), new Vector2(2f * w - 0.005f, 0.95f), b2.Value.onClick, out _, out t2);
            if (b3.HasValue)
                CreateFlatButton(row.transform, "B3", b3.Value.label, boldFont, 15, ColRow, ColText, new Vector2(2f * w + 0.01f, 0.05f), new Vector2(1f, 0.95f), b3.Value.onClick, out _, out t3);
        }

        private void AddScrollButtonRow(
            Transform parent,
            (string label, Action onClick) b1,
            Action<Text> bind1,
            (string label, Action onClick)? b2 = null,
            Action<Text> bind2 = null,
            (string label, Action onClick)? b3 = null,
            Action<Text> bind3 = null)
        {
            AddScrollButtonRow(parent, b1, b2, b3, out Text t1, out Text t2, out Text t3);
            bind1?.Invoke(t1);
            bind2?.Invoke(t2);
            bind3?.Invoke(t3);
        }

        private GameObject CreateFramedPanel(Transform parent, string name, Vector2 min, Vector2 max)
        {
            GameObject border = CreateBox(parent, name, min, max, ColBorder);
            GameObject inner = CreateBox(border.transform, "Inner", Vector2.zero, Vector2.one, ColPanel);
            RectTransform rt = inner.GetComponent<RectTransform>();
            rt.offsetMin = new Vector2(1f, 1f);
            rt.offsetMax = new Vector2(-1f, -1f);
            return inner;
        }

        private void CreateSectionHeader(Transform parent, string title, float yMin, float yMax)
        {
            GameObject hdr = CreateBox(parent, "Hdr_" + title, new Vector2(0f, yMin), new Vector2(1f, yMax), ColHeader);
            CreateHairline(hdr.transform, false, 0f, ColBorder);
            CreateText(hdr.transform, "T", title, boldFont, 16, ColMuted, TextAnchor.MiddleLeft, new Vector2(0.05f, 0f), new Vector2(0.95f, 1f));
        }

        private void CreateHairline(Transform parent, bool vertical, float pos, Color color)
        {
            Vector2 min = vertical ? new Vector2(pos, 0f) : new Vector2(0f, pos);
            Vector2 max = vertical ? new Vector2(pos, 1f) : new Vector2(1f, pos);
            GameObject go = CreateBox(parent, "Line", min, max, color);
            RectTransform rt = go.GetComponent<RectTransform>();
            rt.sizeDelta = vertical ? new Vector2(1f, 0f) : new Vector2(0f, 1f);
            go.GetComponent<Image>().raycastTarget = false;
        }

        private static GameObject CreateBox(Transform parent, string name, Vector2 min, Vector2 max, Color color)
        {
            GameObject go = new GameObject(name, typeof(RectTransform), typeof(Image));
            go.transform.SetParent(parent, false);
            RectTransform rt = go.GetComponent<RectTransform>();
            rt.anchorMin = min; rt.anchorMax = max;
            rt.offsetMin = Vector2.zero; rt.offsetMax = Vector2.zero;
            go.GetComponent<Image>().color = color;
            return go;
        }

        private static Text CreateText(Transform parent, string name, string content, Font font, int size, Color color, TextAnchor align, Vector2 min, Vector2 max)
        {
            GameObject go = new GameObject(name, typeof(RectTransform), typeof(Text));
            go.transform.SetParent(parent, false);
            RectTransform rt = go.GetComponent<RectTransform>();
            rt.anchorMin = min; rt.anchorMax = max;
            rt.offsetMin = Vector2.zero; rt.offsetMax = Vector2.zero;
            Text t = go.GetComponent<Text>();
            t.text = content; t.font = font; t.fontSize = size; t.color = color; t.alignment = align;
            t.raycastTarget = false;
            return t;
        }

        private static void CreateFlatButton(Transform parent, string name, string label, Font font, int fontSize, Color bgColor, Color textColor, Vector2 min, Vector2 max, Action onClick, out Image bgImg, out Text txt)
        {
            GameObject border = CreateBox(parent, name, min, max, ColBorder);
            GameObject inner = CreateBox(border.transform, "Inner", Vector2.zero, Vector2.one, bgColor);
            RectTransform rt = inner.GetComponent<RectTransform>();
            rt.offsetMin = new Vector2(1f, 1f); rt.offsetMax = new Vector2(-1f, -1f);
            bgImg = inner.GetComponent<Image>();
            Button btn = inner.AddComponent<Button>();
            btn.targetGraphic = bgImg;
            if (onClick != null) btn.onClick.AddListener(() => onClick());
            txt = CreateText(inner.transform, "L", label, font, fontSize, textColor, TextAnchor.MiddleCenter, Vector2.zero, Vector2.one);
        }
    }
}
