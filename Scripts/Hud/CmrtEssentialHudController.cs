using System;
using System.Globalization;
using UnityEngine;
using UnityEngine.UI;
using Aether.Driving;
using Aether.Kernel;

namespace Aether.Hud
{
    /// <summary>
    /// Complete 1:1 Unity UGUI port of Assetto Corsa's CMRT Essential HUD v1.0.13
    /// wired directly to AetherVehiclePhysics, MobileDriveInput, and LapTimer.
    /// Features 2x supersampled retina text, high-tessellation vector rings,
    /// and full Scene-View layout preservation (never overwrites your custom widget positions).
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class CmrtEssentialHudController : MonoBehaviour
    {
        [Header("Auto-Wired References")]
        [SerializeField] private AetherVehiclePhysics vehiclePhysics;
        [SerializeField] private MobileDriveInput driveInput;
        [SerializeField] private LapTimer lapTimer;

        [Header("Widget Visibility")]
        [SerializeField] private bool showGearbox = true;
        [SerializeField] private bool showPedalsAndTelemetry = true;
        [SerializeField] private bool showTyresAndBrakes = false;
        [SerializeField] private bool showDeltaBar = true;
        [SerializeField] private bool showSectorsAndLaps = true;
        [SerializeField] private bool showClockPill = true;
        [SerializeField] private bool showProximityRadar = true;
        [SerializeField] private bool showDamageIndicator = true;
        [SerializeField] private bool showW17F1Strip = true;
        [SerializeField] private bool showMph;

        [Header("Layout & Scaling")]
        [SerializeField, Range(0.6f, 1.5f)] private float hudScale = 1.0f;
        [SerializeField] private bool applyMobileSafeArea = true;

        private RectTransform safeAreaRoot;
        private Rect lastSafeArea;
        private bool uiBuilt;

        // Gearbox widget refs
        private Image gearboxBgImage;
        private Image gearboxWarningOverlay;
        private CmrtArcGraphic rpmTrackArc;
        private CmrtArcGraphic rpmFillArc;
        private Text gearText;
        private Text speedValueText;
        private Text speedUnitText;
        private Text rpmValueText;
        private readonly Image[] rpmDots = new Image[14];
        private readonly Image[] rpmDotBlooms = new Image[14];
        private CmrtPillGraphic fuelPillBorder;
        private Image fuelDotImage;
        private Text fuelValueText;
        private Text estLapValueText;

        // W17 2026 F1 Strip refs
        private Image ersBarFill;
        private Text ersSocText;
        private Text aeroBadgeText;
        private Image aeroBadgeBg;
        private Text momBadgeText;
        private Image momBadgeBg;
        private Text tcBadgeText;
        private Text ersModeText;
        private Text brakeBiasText;
        private GameObject pitBadgeRoot;

        // Pedals & Telemetry widget refs
        private RectTransform telemetryGraphContainer;
        private CmrtTelemetryGraphGraphic telemetryGraph;
        private bool telemetryExpanded = true;
        private Image clutchFill;
        private Image clutchCap;
        private Image brakeFill;
        private Image brakeCap;
        private Image gasFill;
        private Image gasCap;
        private Image ffbFill;
        private Image ffbCap;
        private CmrtArcGraphic steerRingTrack;
        private CmrtArcGraphic steerRingMarker;

        // Tyres & Brakes widget refs (0=FL, 1=FR, 2=RL, 3=RR)
        private RectTransform tyreWidgetRoot;
        private bool tyreLayoutVerified;
        private readonly Image[,] tyreZones = new Image[4, 3];
        private readonly Image[] tyreSlipIcons = new Image[4];
        private readonly Text[] tyrePressureTexts = new Text[4];
        private readonly Text[] tyreTempTexts = new Text[4];
        private readonly Text[] tyreWearTexts = new Text[4];
        private readonly Image[] brakeTempBars = new Image[4];
        private Text compoundBadgeText;
        private Text weatherTempBadgeText;
        private int lastCompoundKey = -1;
        private int lastWeatherTempKey = int.MinValue;
        private readonly int[,] lastZoneTempKey = new int[4, 3];
        private readonly int[] lastBrakeTempKey = { -999, -999, -999, -999 };
        private readonly int[] lastSlipState = { -1, -1, -1, -1 };
        private readonly int[] lastTyreTempColorKey = { -999, -999, -999, -999 };

        // Delta bar refs
        private RectTransform deltaFillRect;
        private Image deltaFillImage;
        private Text deltaValueText;
        private Text deltaSpeedText;

        // Sectors & Lap Timing refs
        private Text lapHeaderText;
        private Text currentLapText;
        private Text lastLapText;
        private Text bestLapText;
        private readonly Image[] sectorBarImages = new Image[3];
        private readonly Text[] sectorTimeTexts = new Text[3];

        // Clock pill
        private Text clockText;
        private float clockTimer;

        // Proximity radar
        private CanvasGroup radarGroup;
        private Image radarLeftWarning;
        private Image radarRightWarning;
        private float radarScanTimer;
        private bool opponentTagAvailable = true;
        private Transform[] cachedOpponents = Array.Empty<Transform>();

        // Car damage indicator refs (top-right below CMRT_Sectors, auto-show above 5%)
        private CanvasGroup damageGroup;
        private Text damagePercentText;
        private Image damageFrontWingLeft;
        private Image damageFrontWingRight;
        private Image damageRearWing;
        private Image damageFloorPlank;
        private readonly Image[] damageSuspImages = new Image[4];
        private readonly Image[] damageWheelImages = new Image[4];
        private int lastDamagePctInt = -1;
        private int lastDmgFwLState = -1;
        private int lastDmgFwRState = -1;
        private int lastDmgRwState = -1;
        private int lastDmgFloorState = -1;
        private readonly int[] lastDmgSuspState = { -1, -1, -1, -1 };
        private readonly int[] lastDmgWheelState = { -1, -1, -1, -1 };
        private static readonly string[] DamagePctStrings = BuildDamagePctStrings();

        private static string[] BuildDamagePctStrings()
        {
            string[] arr = new string[101];
            for (int i = 0; i <= 100; i++) arr[i] = i.ToString(CultureInfo.InvariantCulture) + "%";
            return arr;
        }

        // Zero-GC string caches
        private int lastSpeedInt = int.MinValue;
        private int lastRpmInt = int.MinValue;
        private int lastGearInt = int.MinValue;
        private int lastErsInt = int.MinValue;
        private int lastFuelTenth = int.MinValue;
        private int lastEstLapTenth = int.MinValue;
        private int lastBbTenth = int.MinValue;
        private int lastLapMs = int.MinValue;
        private int lastBestMs = int.MinValue;
        private int lastPrevMs = int.MinValue;
        private int lastLapNum = int.MinValue;
        private int lastDeltaMs = int.MinValue;
        private int lastDeltaKph = int.MinValue;
        private bool lastDeltaValid;
        private int lastClockMinute = int.MinValue;
        private readonly int[] lastSectorMs = { -1, -1, -1 };
        private readonly int[] lastTyreTempInt = { -999, -999, -999, -999 };
        private readonly int[] lastTyreWearInt = { -999, -999, -999, -999 };
        private readonly int[] lastTyrePressHundredth = { -999, -999, -999, -999 };
        private int lastRpmArcQuant = int.MinValue;
        private int lastRpmColorKey = -1;
        private int lastWarnAlphaQuant = -1;
        private int lastFuelLowState = -1;
        private int lastErsScaleQuant = int.MinValue;
        private int lastErsColorKey = -1;
        private int lastAeroState = -1;
        private int lastMomState = -1;
        private int lastTcStateKey = -1;
        private int lastErsModeKey = -1;
        private readonly int[] lastDotQuant = { -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1 };
        private int lastClutchQuant = -1;
        private int lastBrakeQuant = -1;
        private int lastGasQuant = -1;
        private int lastFfbQuant = -1;
        private int lastFfbClipState = -1;
        private int lastClutchCapState = -1;
        private int lastBrakeCapState = -1;
        private int lastGasCapState = -1;
        private int lastDeltaBarQuant = -1;
        private int lastDeltaFasterState = -1;
        private readonly int[] lastSectorBarState = { -1, -1, -1 };

        private void RefreshWeatherTempBadge()
        {
            if (vehiclePhysics == null || weatherTempBadgeText == null) return;
            int airInt = Mathf.RoundToInt(vehiclePhysics.AmbientTemperatureC);
            int trkInt = Mathf.RoundToInt(vehiclePhysics.TrackTemperatureC);
            int wxKey = ((int)vehiclePhysics.WeatherPreset) * 100000 + (airInt + 50) * 100 + (trkInt + 50);
            if (wxKey == lastWeatherTempKey) return;
            lastWeatherTempKey = wxKey;
            TrackWeatherPreset wx = vehiclePhysics.WeatherPreset;
            string wxLabel = wx == TrackWeatherPreset.HeavyRainStorm ? "RAIN"
                : (wx == TrackWeatherPreset.DampLightRain ? "DAMP" : "DRY");
            weatherTempBadgeText.text = $"{wxLabel} • AIR {airInt}°C  TRK {trkInt}°C";
            weatherTempBadgeText.color = wx == TrackWeatherPreset.HeavyRainStorm ? CmrtHudTheme.IndicatorBlue
                : (wx == TrackWeatherPreset.DampLightRain ? CmrtHudTheme.LightGreen : CmrtHudTheme.TextGray);
        }

        public void AssignReferences(AetherVehiclePhysics physics, MobileDriveInput input, LapTimer timer)
        {
            if (physics != null) vehiclePhysics = physics;
            if (input != null) driveInput = input;
            if (timer != null) lapTimer = timer;
        }

        private void Awake()
        {
            showTyresAndBrakes = false;
            AutoResolveReferences();
            BuildHudIfNeeded(forceRebuild: false);
        }

        private void AutoResolveReferences()
        {
            if (vehiclePhysics == null) vehiclePhysics = FindAnyObjectByType<AetherVehiclePhysics>();
            if (driveInput == null) driveInput = FindAnyObjectByType<MobileDriveInput>();
            if (lapTimer == null) lapTimer = LapTimer.SelectBestLapTimer();
        }

        [ContextMenu("Rebuild CMRT HUD (Reset Layout to Default)")]
        public void ForceRebuildDefaultLayout()
        {
            BuildHudIfNeeded(forceRebuild: true);
        }

        public void BuildHudIfNeeded(bool forceRebuild = false)
        {
            if (uiBuilt && !forceRebuild && safeAreaRoot != null) return;

            Transform existing = transform.Find("CMRT_SafeAreaRoot");
            if (existing != null && !forceRebuild)
            {
                // Preserve 100% of the user's Scene View widget positions, anchors, scales & toggles!
                if (TryBindExistingHierarchy(existing))
                {
                    ApplySafeArea();
                    uiBuilt = true;
                    return;
                }
            }

            if (existing != null)
            {
                if (Application.isPlaying) Destroy(existing.gameObject);
                else DestroyImmediate(existing.gameObject);
            }

            safeAreaRoot = CreateRect("CMRT_SafeAreaRoot", transform);
            StretchFull(safeAreaRoot);

            if (showGearbox) BuildGearboxWidget(safeAreaRoot);
            if (showPedalsAndTelemetry) BuildPedalsWidget(safeAreaRoot);
            BuildTyresWidget(safeAreaRoot);
            if (tyreWidgetRoot != null) tyreWidgetRoot.gameObject.SetActive(showTyresAndBrakes);
            if (showDeltaBar) BuildDeltaBarWidget(safeAreaRoot);
            if (showSectorsAndLaps) BuildSectorsWidget(safeAreaRoot);
            if (showClockPill) BuildClockWidget(safeAreaRoot);
            if (showProximityRadar) BuildRadarWidget(safeAreaRoot);
            if (showDamageIndicator) BuildDamageWidget(safeAreaRoot);

            ApplySafeArea();
            uiBuilt = true;
        }

        public bool TyreTempsVisible => showTyresAndBrakes;

        public void SetTyreTempsVisible(bool visible)
        {
            showTyresAndBrakes = visible;
            if (!uiBuilt) BuildHudIfNeeded(forceRebuild: false);
            if (visible && tyreWidgetRoot == null && safeAreaRoot != null)
            {
                BuildTyresWidget(safeAreaRoot);
            }
            if (tyreWidgetRoot != null && tyreWidgetRoot.gameObject.activeSelf != visible)
            {
                tyreWidgetRoot.gameObject.SetActive(visible);
            }
            if (visible && vehiclePhysics != null && tyreZones[0, 0] != null)
            {
                VehicleTelemetrySnapshot snap = vehiclePhysics.Telemetry;
                UpdateTyres(in snap);
            }
        }

        /// <summary>
        /// Binds runtime references directly to an existing Scene-View HUD hierarchy
        /// so custom widget positions, anchors, and scales are 100% preserved in Play Mode.
        /// </summary>
        private bool TryBindExistingHierarchy(Transform root)
        {
            safeAreaRoot = root as RectTransform;
            if (safeAreaRoot == null) return false;

            // Gearbox
            Transform gb = root.Find("CMRT_Gearbox");
            if (gb != null)
            {
                Transform panel = gb.Find("GearboxPanel");
                if (panel != null)
                {
                    gearboxBgImage = panel.GetComponent<Image>();
                    gearboxWarningOverlay = FindComp<Image>(panel, "ShiftWarningOverlay");
                    rpmTrackArc = FindComp<CmrtArcGraphic>(panel, "RpmRingTrack");
                    rpmFillArc = FindComp<CmrtArcGraphic>(panel, "RpmRingFill");
                    gearText = FindComp<Text>(panel, "GearText");
                    speedUnitText = FindComp<Text>(panel, "SpeedUnit");
                    speedValueText = FindComp<Text>(panel, "SpeedValue");
                    rpmValueText = FindComp<Text>(panel, "RpmValue");
                    for (int i = 0; i < 14; i++)
                    {
                        rpmDots[i] = FindComp<Image>(panel, $"RpmDot_{i}");
                        rpmDotBlooms[i] = FindComp<Image>(panel, $"DotBloom_{i}");
                    }
                }

                Transform pillBg = gb.Find("FuelPillBg");
                if (pillBg != null)
                {
                    fuelDotImage = FindComp<Image>(pillBg, "FuelDot");
                    fuelValueText = FindComp<Text>(pillBg, "FuelVal");
                    estLapValueText = FindComp<Text>(pillBg, "EstVal");
                }
                fuelPillBorder = FindComp<CmrtPillGraphic>(gb, "FuelPillBorder");

                Transform strip = gb.Find("W17_F1_Strip");
                if (strip != null)
                {
                    ersBarFill = FindComp<Image>(strip, "ErsTrack/ErsFill");
                    ersSocText = FindComp<Text>(strip, "ErsSocText");
                    aeroBadgeBg = FindComp<Image>(strip, "AeroBadge");
                    aeroBadgeText = FindComp<Text>(strip, "AeroBadge/AeroTxt");
                    momBadgeBg = FindComp<Image>(strip, "MomBadge");
                    momBadgeText = FindComp<Text>(strip, "MomBadge/MomTxt");
                    tcBadgeText = FindComp<Text>(strip, "TcTxt");
                    ersModeText = FindComp<Text>(strip, "ErsModeTxt");
                    brakeBiasText = FindComp<Text>(strip, "BbTxt");
                }

                Transform pit = gb.Find("PitBadge");
                pitBadgeRoot = pit != null ? pit.gameObject : null;
            }

            // Pedals
            Transform ped = root.Find("CMRT_Pedals");
            if (ped != null)
            {
                Button tabBtn = FindComp<Button>(ped, "TelemetryTab");
                if (tabBtn != null)
                {
                    tabBtn.onClick.RemoveListener(ToggleTelemetryGraph);
                    tabBtn.onClick.AddListener(ToggleTelemetryGraph);
                }

                telemetryGraphContainer = ped.Find("TelemetryGraphArea") as RectTransform;
                if (telemetryGraphContainer != null)
                {
                    telemetryExpanded = telemetryGraphContainer.gameObject.activeSelf;
                    telemetryGraph = FindComp<CmrtTelemetryGraphGraphic>(telemetryGraphContainer, "GraphLines");
                }

                Transform cap = ped.Find("PedalsCapsule");
                if (cap != null)
                {
                    clutchCap = FindComp<Image>(cap, "Clutch_Cap");
                    clutchFill = FindComp<Image>(cap, "Clutch_Track/Clutch_Fill");
                    if (clutchFill != null) clutchFill.rectTransform.sizeDelta = new Vector2(0f, 51f);
                    brakeCap = FindComp<Image>(cap, "Brake_Cap");
                    brakeFill = FindComp<Image>(cap, "Brake_Track/Brake_Fill");
                    if (brakeFill != null) brakeFill.rectTransform.sizeDelta = new Vector2(0f, 51f);
                    gasCap = FindComp<Image>(cap, "Gas_Cap");
                    gasFill = FindComp<Image>(cap, "Gas_Track/Gas_Fill");
                    if (gasFill != null) gasFill.rectTransform.sizeDelta = new Vector2(0f, 51f);
                    ffbCap = FindComp<Image>(cap, "Ffb_Cap");
                    ffbFill = FindComp<Image>(cap, "Ffb_Track/Ffb_Fill");
                    if (ffbFill != null) ffbFill.rectTransform.sizeDelta = new Vector2(0f, 51f);
                    steerRingTrack = FindComp<CmrtArcGraphic>(cap, "SteerRingTrack");
                    steerRingMarker = FindComp<CmrtArcGraphic>(cap, "SteerRingMarker");
                }
            }

            // Tyres
            Transform tyr = root.Find("CMRT_Tyres");
            if (tyr != null)
            {
                tyreWidgetRoot = tyr as RectTransform;
                compoundBadgeText = FindComp<Text>(tyr, "CompoundBadge");
                weatherTempBadgeText = FindComp<Text>(tyr, "WeatherTempBadge");
                RefreshWeatherTempBadge();
                if (tyreWidgetRoot != null) tyreWidgetRoot.gameObject.SetActive(showTyresAndBrakes);

            for (int w = 0; w < 4; w++)
                {
                    for (int z = 0; z < 3; z++)
                        tyreZones[w, z] = FindComp<Image>(tyr, $"Tyre_{w}_Z{z}");
                    brakeTempBars[w] = FindComp<Image>(tyr, $"Brake_{w}");
                    tyreSlipIcons[w] = FindComp<Image>(tyr, $"Slip_{w}");
                    tyrePressureTexts[w] = FindComp<Text>(tyr, $"Press_{w}");
                    tyreTempTexts[w] = FindComp<Text>(tyr, $"Temp_{w}");
                    tyreWearTexts[w] = FindComp<Text>(tyr, $"Wear_{w}");
                }
                UpgradeTyreWidgetLayoutIfCompact(tyreWidgetRoot);
            }

            // Delta Bar
            Transform del = root.Find("CMRT_DeltaBar");
            if (del != null)
            {
                Transform fillT = del.Find("DeltaTrack/DeltaFill");
                deltaFillRect = fillT as RectTransform;
                if (deltaFillRect != null) deltaFillRect.sizeDelta = new Vector2(120f, 0f);
                deltaFillImage = fillT != null ? fillT.GetComponent<Image>() : null;
                deltaValueText = FindComp<Text>(del, "DeltaVal");
                deltaSpeedText = FindComp<Text>(del, "DeltaSpd");
            }

            // Sectors
            Transform sec = root.Find("CMRT_Sectors");
            if (sec != null)
            {
                lapHeaderText = FindComp<Text>(sec, "LapHdr");
                currentLapText = FindComp<Text>(sec, "CurLap");
                lastLapText = FindComp<Text>(sec, "LastVal");
                bestLapText = FindComp<Text>(sec, "BestVal");
                for (int s = 0; s < 3; s++)
                {
                    sectorBarImages[s] = FindComp<Image>(sec, $"SectorBar_{s}");
                    sectorTimeTexts[s] = FindComp<Text>(sec, $"SectorTxt_{s}");
                }
            }

            // Clock
            Transform clk = root.Find("CMRT_Clock");
            if (clk != null)
            {
                clockText = FindComp<Text>(clk, "ClockTxt");
            }

            // Radar
            Transform rad = root.Find("CMRT_Radar");
            if (rad != null)
            {
                radarGroup = rad.GetComponent<CanvasGroup>();
                radarLeftWarning = FindComp<Image>(rad, "LeftWarn");
                radarRightWarning = FindComp<Image>(rad, "RightWarn");
            }

            // Car Damage Indicator (auto-add cleanly onto existing saved scenes without rebuilding other widgets)
            if (showDamageIndicator)
            {
                Transform dmg = root.Find("CMRT_Damage");
                if (dmg != null)
                {
                    BindDamageWidget(dmg);
                }
                else
                {
                    BuildDamageWidget(safeAreaRoot);
                }
            }

            return true;
        }

        private static T FindComp<T>(Transform parent, string path) where T : Component
        {
            if (parent == null) return null;
            Transform t = parent.Find(path);
            return t != null ? t.GetComponent<T>() : null;
        }

        private void Update()
        {
            if (!uiBuilt) BuildHudIfNeeded(forceRebuild: false);
            Rect targetSafe = applyMobileSafeArea ? Screen.safeArea : new Rect(0f, 0f, Screen.width, Screen.height);
            if (targetSafe != lastSafeArea) ApplySafeArea();

            if (vehiclePhysics == null)
            {
                vehiclePhysics = FindAnyObjectByType<AetherVehiclePhysics>();
                if (vehiclePhysics == null) return;
            }
            if (!tyreLayoutVerified && tyreWidgetRoot != null)
            {
                // Ensures enlarged readable monitor survives any older saved AetherHudLayoutPersister snapshot
                UpgradeTyreWidgetLayoutIfCompact(tyreWidgetRoot);
                tyreLayoutVerified = true;
            }
            RefreshWeatherTempBadge();
            if (lapTimer == null) lapTimer = LapTimer.SelectBestLapTimer();

            float dt = Mathf.Clamp(Time.deltaTime, 0.0001f, 0.05f);
            VehicleTelemetrySnapshot snap = vehiclePhysics.Telemetry;

            if (showGearbox && gearText != null) UpdateGearbox(in snap);
            if (showPedalsAndTelemetry && gasFill != null) UpdatePedals(in snap, dt);
            if (showTyresAndBrakes && tyreZones[0, 0] != null) UpdateTyres(in snap);
            if (showDeltaBar && deltaValueText != null) UpdateDeltaBar();
            if (showSectorsAndLaps && currentLapText != null) UpdateSectors();
            if (showClockPill && clockText != null) UpdateClock(Time.unscaledDeltaTime);
            if (showProximityRadar && radarGroup != null && Time.timeScale > 0.01f) UpdateRadar(dt);
            if (showDamageIndicator && damageGroup != null) UpdateDamageIndicator(dt);
        }

        private void ApplySafeArea()
        {
            if (safeAreaRoot == null || Screen.width <= 0 || Screen.height <= 0) return;
            Rect safe = applyMobileSafeArea ? Screen.safeArea : new Rect(0f, 0f, Screen.width, Screen.height);
            lastSafeArea = safe;

            Vector2 anchorMin = safe.position;
            Vector2 anchorMax = safe.position + safe.size;
            anchorMin.x /= Screen.width;
            anchorMin.y /= Screen.height;
            anchorMax.x /= Screen.width;
            anchorMax.y /= Screen.height;

            safeAreaRoot.anchorMin = anchorMin;
            safeAreaRoot.anchorMax = anchorMax;
            safeAreaRoot.offsetMin = Vector2.zero;
            safeAreaRoot.offsetMax = Vector2.zero;
        }

        // =========================================================================
        // 1. CMRT GEARBOX (Bottom-Right) + 2026 W17 F1 TELEMETRY STRIP
        // =========================================================================
        private void BuildGearboxWidget(Transform parent)
        {
            RectTransform root = CreateRect("CMRT_Gearbox", parent);
            root.anchorMin = new Vector2(1f, 0f);
            root.anchorMax = new Vector2(1f, 0f);
            root.pivot = new Vector2(1f, 0f);
            root.sizeDelta = new Vector2(365f, 152f);
            root.anchoredPosition = new Vector2(-36f, 28f);
            root.localScale = Vector3.one * hudScale;

            RectTransform panel = CreateRect("GearboxPanel", root);
            panel.anchorMin = new Vector2(0f, 1f);
            panel.anchorMax = new Vector2(0f, 1f);
            panel.pivot = new Vector2(0f, 1f);
            panel.sizeDelta = new Vector2(365f, 100f);
            panel.anchoredPosition = Vector2.zero;

            Sprite gearboxSprite = CmrtHudTheme.LoadSprite("GEARBOX") ?? CmrtHudTheme.LoadSprite("gearbox");
            Sprite gradSprite = CmrtHudTheme.LoadSprite("rpm_gauge_gradient");
            Sprite bloomSprite = CmrtHudTheme.LoadSprite("bloom");

            gearboxBgImage = panel.gameObject.AddComponent<Image>();
            gearboxBgImage.sprite = gearboxSprite;
            gearboxBgImage.color = CmrtHudTheme.Bg;
            gearboxBgImage.raycastTarget = false;

            if (gradSprite != null)
            {
                RectTransform gradRect = CreateRect("RpmGradient", panel);
                StretchFull(gradRect);
                Image gradImg = gradRect.gameObject.AddComponent<Image>();
                gradImg.sprite = gradSprite;
                gradImg.color = Color.white;
                gradImg.raycastTarget = false;
            }

            RectTransform warnRect = CreateRect("ShiftWarningOverlay", panel);
            StretchFull(warnRect);
            gearboxWarningOverlay = warnRect.gameObject.AddComponent<Image>();
            gearboxWarningOverlay.sprite = gearboxSprite;
            gearboxWarningOverlay.color = CmrtHudTheme.Transparent;
            gearboxWarningOverlay.raycastTarget = false;

            RectTransform ringRect = CreateRect("RpmRingTrack", panel);
            ringRect.anchorMin = new Vector2(0f, 1f);
            ringRect.anchorMax = new Vector2(0f, 1f);
            ringRect.pivot = new Vector2(0.5f, 0.5f);
            ringRect.sizeDelta = new Vector2(88f, 88f);
            ringRect.anchoredPosition = new Vector2(50f, -50f);
            rpmTrackArc = ringRect.gameObject.AddComponent<CmrtArcGraphic>();
            rpmTrackArc.raycastTarget = false;
            rpmTrackArc.SetArc(95.4f, -349.2f, 6f, CmrtHudTheme.Gray, 80);

            RectTransform fillRingRect = CreateRect("RpmRingFill", panel);
            fillRingRect.anchorMin = new Vector2(0f, 1f);
            fillRingRect.anchorMax = new Vector2(0f, 1f);
            fillRingRect.pivot = new Vector2(0.5f, 0.5f);
            fillRingRect.sizeDelta = new Vector2(88f, 88f);
            fillRingRect.anchoredPosition = new Vector2(50f, -50f);
            rpmFillArc = fillRingRect.gameObject.AddComponent<CmrtArcGraphic>();
            rpmFillArc.raycastTarget = false;
            rpmFillArc.SetArc(95.4f, 0f, 6f, CmrtHudTheme.LightGreen, 80);

            gearText = CreateCrispCenteredText("GearText", panel, "1", CmrtHudTheme.OptiEdgarFont, 34, CmrtHudTheme.White, 50f, -50f, 68f, 54f);

            Sprite dotSprite = CmrtHudTheme.LoadSprite("cmrt_circle") ?? CmrtHudTheme.LoadSprite("tyres_dot");
            for (int i = 0; i < 14; i++)
            {
                float x = 114f + 14.5f * i;
                float y = -20f;

                RectTransform bloomRt = CreateRect($"DotBloom_{i}", panel);
                bloomRt.anchorMin = new Vector2(0f, 1f);
                bloomRt.anchorMax = new Vector2(0f, 1f);
                bloomRt.pivot = new Vector2(0.5f, 0.5f);
                bloomRt.sizeDelta = new Vector2(28f, 28f);
                bloomRt.anchoredPosition = new Vector2(x, y);
                Image bloomImg = bloomRt.gameObject.AddComponent<Image>();
                bloomImg.sprite = bloomSprite;
                bloomImg.color = CmrtHudTheme.Transparent;
                bloomImg.raycastTarget = false;
                rpmDotBlooms[i] = bloomImg;

                RectTransform dotRt = CreateRect($"RpmDot_{i}", panel);
                dotRt.anchorMin = new Vector2(0f, 1f);
                dotRt.anchorMax = new Vector2(0f, 1f);
                dotRt.pivot = new Vector2(0.5f, 0.5f);
                dotRt.sizeDelta = new Vector2(9.5f, 9.5f);
                dotRt.anchoredPosition = new Vector2(x, y);
                Image dotImg = dotRt.gameObject.AddComponent<Image>();
                dotImg.sprite = dotSprite;
                dotImg.color = CmrtHudTheme.Gray;
                dotImg.raycastTarget = false;
                rpmDots[i] = dotImg;
            }

            speedUnitText = CreateCrispText("SpeedUnit", panel, showMph ? "MPH" : "KMH", CmrtHudTheme.ArchivoMediumFont, 11, TextAnchor.MiddleLeft, CmrtHudTheme.TextGray, 112f, -38f, 60f, 16f);
            speedValueText = CreateCrispText("SpeedValue", panel, "0", CmrtHudTheme.OptiEdgarFont, 22, TextAnchor.MiddleLeft, CmrtHudTheme.White, 112f, -54f, 82f, 28f);

            CreateCrispText("RpmUnit", panel, "RPM", CmrtHudTheme.ArchivoMediumFont, 11, TextAnchor.MiddleLeft, CmrtHudTheme.TextGray, 206f, -38f, 60f, 16f);
            rpmValueText = CreateCrispText("RpmValue", panel, "4200", CmrtHudTheme.OptiEdgarFont, 22, TextAnchor.MiddleLeft, CmrtHudTheme.White, 206f, -54f, 128f, 28f);

            RectTransform pillBgRt = CreateRect("FuelPillBg", root);
            PlaceTopLeft(pillBgRt, 82f, -89f, 260f, 22f);
            CmrtPillGraphic pillFill = pillBgRt.gameObject.AddComponent<CmrtPillGraphic>();
            pillFill.Configure(11f, CmrtHudTheme.Bg);
            pillFill.raycastTarget = false;

            RectTransform pillBorderRt = CreateRect("FuelPillBorder", root);
            PlaceTopLeft(pillBorderRt, 82f, -89f, 260f, 22f);
            fuelPillBorder = pillBorderRt.gameObject.AddComponent<CmrtPillGraphic>();
            fuelPillBorder.Configure(11f, CmrtHudTheme.PillBorder, true, 2f);
            fuelPillBorder.raycastTarget = false;

            RectTransform fuelDotRt = CreateRect("FuelDot", pillBgRt);
            fuelDotRt.anchorMin = new Vector2(0f, 0.5f);
            fuelDotRt.anchorMax = new Vector2(0f, 0.5f);
            fuelDotRt.pivot = new Vector2(0.5f, 0.5f);
            fuelDotRt.sizeDelta = new Vector2(10f, 10f);
            fuelDotRt.anchoredPosition = new Vector2(13f, 0f);
            fuelDotImage = fuelDotRt.gameObject.AddComponent<Image>();
            fuelDotImage.sprite = dotSprite;
            fuelDotImage.color = CmrtHudTheme.LightGray;
            fuelDotImage.raycastTarget = false;

            CreateCrispText("FuelLbl", pillBgRt, "FUEL", CmrtHudTheme.ArchivoMediumFont, 10, TextAnchor.MiddleLeft, CmrtHudTheme.TextGray, 24f, -2f, 38f, 18f);
            fuelValueText = CreateCrispText("FuelVal", pillBgRt, "35.0kg", CmrtHudTheme.ArchivoBoldFont, 11, TextAnchor.MiddleLeft, CmrtHudTheme.White, 60f, -2f, 64f, 18f);
            CreateCrispText("EstLbl", pillBgRt, "EST. LAP", CmrtHudTheme.ArchivoMediumFont, 10, TextAnchor.MiddleLeft, CmrtHudTheme.TextGray, 134f, -2f, 62f, 18f);
            estLapValueText = CreateCrispText("EstVal", pillBgRt, "20.0", CmrtHudTheme.ArchivoBoldFont, 11, TextAnchor.MiddleLeft, CmrtHudTheme.White, 196f, -2f, 56f, 18f);

            if (showW17F1Strip)
            {
                RectTransform strip = CreateRect("W17_F1_Strip", root);
                PlaceTopLeft(strip, 12f, -118f, 348f, 30f);
                CmrtPillGraphic stripBg = strip.gameObject.AddComponent<CmrtPillGraphic>();
                stripBg.Configure(7f, CmrtHudTheme.DarkBg);
                stripBg.raycastTarget = false;

                RectTransform ersTrack = CreateRect("ErsTrack", strip);
                PlaceTopLeft(ersTrack, 8f, -18f, 102f, 6f);
                Image ersTrackImg = ersTrack.gameObject.AddComponent<Image>();
                ersTrackImg.color = CmrtHudTheme.Gray;
                ersTrackImg.raycastTarget = false;

                RectTransform ersFillRt = CreateRect("ErsFill", ersTrack);
                ersFillRt.anchorMin = new Vector2(0f, 0f);
                ersFillRt.anchorMax = new Vector2(0f, 1f);
                ersFillRt.pivot = new Vector2(0f, 0.5f);
                ersFillRt.sizeDelta = new Vector2(102f, 0f);
                ersBarFill = ersFillRt.gameObject.AddComponent<Image>();
                ersBarFill.color = CmrtHudTheme.Yellow;
                ersBarFill.raycastTarget = false;

                ersSocText = CreateCrispText("ErsSocText", strip, "ERS 85%", CmrtHudTheme.ArchivoBoldFont, 10, TextAnchor.MiddleLeft, CmrtHudTheme.Yellow, 8f, -2f, 104f, 15f);

                RectTransform aeroRt = CreateRect("AeroBadge", strip);
                PlaceTopLeft(aeroRt, 118f, -5f, 44f, 20f);
                aeroBadgeBg = aeroRt.gameObject.AddComponent<Image>();
                aeroBadgeBg.color = CmrtHudTheme.DarkGray;
                aeroBadgeBg.raycastTarget = false;
                aeroBadgeText = CreateCrispStretchText("AeroTxt", aeroRt, "Z-DF", CmrtHudTheme.ArchivoBoldFont, 10, TextAnchor.MiddleCenter, CmrtHudTheme.White);

                RectTransform momRt = CreateRect("MomBadge", strip);
                PlaceTopLeft(momRt, 166f, -5f, 42f, 20f);
                momBadgeBg = momRt.gameObject.AddComponent<Image>();
                momBadgeBg.color = CmrtHudTheme.DarkGray;
                momBadgeBg.raycastTarget = false;
                momBadgeText = CreateCrispStretchText("MomTxt", momRt, "OVT", CmrtHudTheme.ArchivoBoldFont, 10, TextAnchor.MiddleCenter, CmrtHudTheme.TextLightGray);

                tcBadgeText = CreateCrispText("TcTxt", strip, "TC:MED", CmrtHudTheme.ArchivoMediumFont, 10, TextAnchor.MiddleCenter, CmrtHudTheme.TextGray, 212f, -5f, 48f, 20f);
                ersModeText = CreateCrispText("ErsModeTxt", strip, "BAL", CmrtHudTheme.ArchivoMediumFont, 10, TextAnchor.MiddleCenter, CmrtHudTheme.IndicatorBlue, 260f, -5f, 36f, 20f);
                brakeBiasText = CreateCrispText("BbTxt", strip, "BB 56.0", CmrtHudTheme.ArchivoBoldFont, 10, TextAnchor.MiddleRight, CmrtHudTheme.TextGray, 294f, -5f, 48f, 20f);

                RectTransform pitRt = CreateRect("PitBadge", root);
                PlaceTopLeft(pitRt, 12f, 24f, 110f, 20f);
                Image pitBg = pitRt.gameObject.AddComponent<Image>();
                pitBg.color = CmrtHudTheme.IndicatorBlue;
                pitBg.raycastTarget = false;
                CreateCrispStretchText("PitTxt", pitRt, "PIT LIMITER", CmrtHudTheme.ArchivoBoldFont, 10, TextAnchor.MiddleCenter, CmrtHudTheme.White);
                pitBadgeRoot = pitRt.gameObject;
                pitBadgeRoot.SetActive(false);
            }
        }

        private void UpdateGearbox(in VehicleTelemetrySnapshot snap)
        {
            float limiter = Mathf.Max(1000f, snap.EngineLimiterRpm);
            float rpmFrac = Mathf.Clamp01(snap.EngineRpm / limiter);

            Color rpmColor = CmrtHudTheme.LightGreen;
            int rpmColorKey = 0;
            if (snap.EngineRpm >= limiter * (12f / 14f)) { rpmColor = CmrtHudTheme.Yellow; rpmColorKey = 1; }
            bool atLimiter = snap.EngineRpm >= limiter - 300f;
            if (atLimiter) { rpmColor = CmrtHudTheme.Red; rpmColorKey = 2; }

            float warnBlend = Mathf.Clamp01((snap.EngineRpm - (limiter - 1300f)) / 1000f);
            bool flashOn = !atLimiter || ((int)(Time.unscaledTime * 10f) & 1) == 0;
            int warnQuant = (warnBlend > 0.01f && flashOn) ? Mathf.RoundToInt(warnBlend * 100f) : 0;
            if (gearboxWarningOverlay != null && warnQuant != lastWarnAlphaQuant)
            {
                lastWarnAlphaQuant = warnQuant;
                gearboxWarningOverlay.color = warnQuant > 0
                    ? new Color(CmrtHudTheme.Red.r, CmrtHudTheme.Red.g, CmrtHudTheme.Red.b, (warnQuant * 0.01f) * 0.45f)
                    : CmrtHudTheme.Transparent;
            }

            int rpmArcQuant = Mathf.RoundToInt(rpmFrac * 350f);
            if (rpmFillArc != null && (rpmArcQuant != lastRpmArcQuant || rpmColorKey != lastRpmColorKey))
            {
                lastRpmArcQuant = rpmArcQuant;
                rpmFillArc.SetArc(95.4f, -349.2f * rpmFrac, 6f, rpmColor, 80);
            }

            float activeDots = rpmFrac * 14f;
            for (int i = 0; i < 14; i++)
            {
                float prog = Mathf.Clamp01(activeDots - i);
                int dotQuant = Mathf.RoundToInt(prog * 32f);
                if (dotQuant == lastDotQuant[i] && rpmColorKey == lastRpmColorKey) continue;
                lastDotQuant[i] = dotQuant;
                float smooth = prog * prog * (3f - 2f * prog);
                if (rpmDots[i] != null) rpmDots[i].color = Color.Lerp(CmrtHudTheme.Gray, rpmColor, smooth);
                if (rpmDotBlooms[i] != null)
                {
                    rpmDotBlooms[i].color = prog > 0.05f
                        ? new Color(rpmColor.r, rpmColor.g, rpmColor.b, smooth * 0.55f)
                        : CmrtHudTheme.Transparent;
                }
            }
            lastRpmColorKey = rpmColorKey;

            if (snap.Gear != lastGearInt)
            {
                lastGearInt = snap.Gear;
                gearText.text = snap.Gear < 0 ? "R" : snap.Gear == 0 ? "N" : snap.Gear.ToString(CultureInfo.InvariantCulture);
            }

            float displaySpeed = showMph ? snap.SpeedKph * 0.621371f : snap.SpeedKph;
            int spdInt = Mathf.Max(0, Mathf.RoundToInt(displaySpeed));
            if (spdInt != lastSpeedInt && speedValueText != null)
            {
                lastSpeedInt = spdInt;
                speedValueText.text = spdInt.ToString(CultureInfo.InvariantCulture);
            }

            int rpmInt = Mathf.Max(0, Mathf.RoundToInt(snap.EngineRpm));
            if (rpmInt != lastRpmInt && rpmValueText != null)
            {
                lastRpmInt = rpmInt;
                rpmValueText.text = rpmInt.ToString(CultureInfo.InvariantCulture);
            }

            int fuelTenth = Mathf.RoundToInt(snap.FuelKg * 10f);
            if (fuelTenth != lastFuelTenth && fuelValueText != null)
            {
                lastFuelTenth = fuelTenth;
                fuelValueText.text = string.Format(CultureInfo.InvariantCulture, "{0:0.0}kg", snap.FuelKg);
            }

            int estTenth = Mathf.RoundToInt(snap.EstimatedLapsRemaining * 10f);
            if (estTenth != lastEstLapTenth && estLapValueText != null)
            {
                lastEstLapTenth = estTenth;
                estLapValueText.text = string.Format(CultureInfo.InvariantCulture, "{0:0.0}", snap.EstimatedLapsRemaining);
            }

            if (fuelDotImage != null)
            {
                int lowFuelKey = (snap.FuelKg < 5.0f || (snap.FuelKg > 0.01f && snap.EstimatedLapsRemaining > 0.01f && snap.EstimatedLapsRemaining < 2.0f)) ? 1 : 0;
                if (lowFuelKey != lastFuelLowState)
                {
                    lastFuelLowState = lowFuelKey;
                    fuelDotImage.color = lowFuelKey == 1 ? CmrtHudTheme.WarningRed : CmrtHudTheme.LightGray;
                }
            }

            if (showW17F1Strip && ersBarFill != null)
            {
                float soc = Mathf.Clamp01(snap.BatterySoC);
                int ersScaleQuant = Mathf.RoundToInt(soc * 200f);
                if (ersScaleQuant != lastErsScaleQuant)
                {
                    lastErsScaleQuant = ersScaleQuant;
                    // Use localScale instead of sizeDelta to avoid dirtying the entire Canvas layout every frame
                    ersBarFill.rectTransform.localScale = new Vector3(soc, 1f, 1f);
                }

                int ersColorKey = snap.ManualOverrideActive ? 2 : (snap.MgukPowerKw < -5f ? 1 : 0);
                if (ersColorKey != lastErsColorKey)
                {
                    lastErsColorKey = ersColorKey;
                    ersBarFill.color = ersColorKey == 2
                        ? CmrtHudTheme.Purple
                        : (ersColorKey == 1 ? CmrtHudTheme.LightGreen : CmrtHudTheme.Yellow);
                }

                int ersInt = Mathf.RoundToInt(soc * 100f);
                if (ersInt != lastErsInt && ersSocText != null)
                {
                    lastErsInt = ersInt;
                    ersSocText.text = $"ERS {ersInt}%";
                }

                int aeroState = snap.AeroMode == ActiveAeroMode.XModeLowDrag ? 1 : 0;
                if (aeroState != lastAeroState)
                {
                    lastAeroState = aeroState;
                    bool xMode = aeroState == 1;
                    if (aeroBadgeBg != null) aeroBadgeBg.color = xMode ? CmrtHudTheme.LightGreen : CmrtHudTheme.DarkGray;
                    if (aeroBadgeText != null)
                    {
                        aeroBadgeText.text = xMode ? "X-AERO" : "Z-DF";
                        aeroBadgeText.color = xMode ? CmrtHudTheme.Black : CmrtHudTheme.White;
                    }
                }

                int momState = snap.ManualOverrideActive ? 1 : 0;
                if (momState != lastMomState)
                {
                    lastMomState = momState;
                    if (momBadgeBg != null) momBadgeBg.color = snap.ManualOverrideActive ? CmrtHudTheme.Purple : CmrtHudTheme.DarkGray;
                    if (momBadgeText != null) momBadgeText.color = snap.ManualOverrideActive ? CmrtHudTheme.White : CmrtHudTheme.TextLightGray;
                }

                int tcIntervening = snap.TractionControlIntervention > 0.08f ? 1 : 0;
                int tcKey = (int)snap.TractionControl * 2 + tcIntervening;
                if (tcBadgeText != null && tcKey != lastTcStateKey)
                {
                    lastTcStateKey = tcKey;
                    tcBadgeText.text = snap.TractionControl == TractionControlMode.Off
                        ? "TC:OFF"
                        : snap.TractionControl == TractionControlMode.Medium ? "TC:MED" : "TC:FULL";
                    tcBadgeText.color = tcIntervening == 1 ? CmrtHudTheme.Yellow : CmrtHudTheme.TextGray;
                }

                int ersModeKey = snap.IsSuperClipping ? 100 : (snap.IsClipping ? 101 : (int)snap.ErsMode);
                if (ersModeText != null && ersModeKey != lastErsModeKey)
                {
                    lastErsModeKey = ersModeKey;
                    if (snap.IsSuperClipping)
                    {
                        ersModeText.text = "S-CLP";
                        ersModeText.color = CmrtHudTheme.LightGreen;
                    }
                    else if (snap.IsClipping)
                    {
                        ersModeText.text = "CLIP";
                        ersModeText.color = CmrtHudTheme.WarningRed;
                    }
                    else
                    {
                        ersModeText.color = CmrtHudTheme.IndicatorBlue;
                        ersModeText.text = snap.ErsMode switch
                        {
                            ErsDeployMode.Harvest => "HARV",
                            ErsDeployMode.Balanced => "BAL",
                            ErsDeployMode.Attack => "ATK",
                            ErsDeployMode.Overtake => "OVT",
                            ErsDeployMode.Quali => "QUALI",
                            _ => "BAL"
                        };
                    }
                }

                int bbTenth = Mathf.RoundToInt(snap.ActiveBrakeBiasFrontPercent * 10f);
                if (bbTenth != lastBbTenth && brakeBiasText != null)
                {
                    lastBbTenth = bbTenth;
                    brakeBiasText.text = string.Format(CultureInfo.InvariantCulture, "BB {0:0.0}", snap.ActiveBrakeBiasFrontPercent);
                }

                if (pitBadgeRoot != null && pitBadgeRoot.activeSelf != snap.PitLimiterActive)
                    pitBadgeRoot.SetActive(snap.PitLimiterActive);
            }
        }

        // =========================================================================
        // 2. CMRT PEDALS + LIVE 5-SECOND TELEMETRY GRAPH (Bottom-Center)
        // =========================================================================
        private void BuildPedalsWidget(Transform parent)
        {
            RectTransform root = CreateRect("CMRT_Pedals", parent);
            root.anchorMin = new Vector2(0.5f, 0f);
            root.anchorMax = new Vector2(0.5f, 0f);
            root.pivot = new Vector2(0.5f, 0f);
            root.sizeDelta = new Vector2(360f, 74f);
            root.anchoredPosition = new Vector2(0f, 28f);
            root.localScale = Vector3.one * hudScale;

            RectTransform tabRt = CreateRect("TelemetryTab", root);
            PlaceTopLeft(tabRt, 0f, 0f, 20f, 74f);
            Image tabImg = tabRt.gameObject.AddComponent<Image>();
            tabImg.color = CmrtHudTheme.DarkBg;
            Button tabBtn = tabRt.gameObject.AddComponent<Button>();
            tabBtn.onClick.AddListener(ToggleTelemetryGraph);

            CreateCrispStretchText("TabLbl", tabRt, "TEL", CmrtHudTheme.ArchivoBoldFont, 8, TextAnchor.MiddleCenter, CmrtHudTheme.TextGray);

            telemetryGraphContainer = CreateRect("TelemetryGraphArea", root);
            PlaceTopLeft(telemetryGraphContainer, 20f, 0f, 200f, 74f);
            Image graphBg = telemetryGraphContainer.gameObject.AddComponent<Image>();
            graphBg.color = CmrtHudTheme.LightBg;
            graphBg.raycastTarget = false;

            float bandH = (74f - 16f - 3f) / 4f;
            for (int i = 0; i < 4; i++)
            {
                RectTransform band = CreateRect($"GridBand_{i}", telemetryGraphContainer);
                PlaceTopLeft(band, 8f, -(8f + (bandH + 1f) * i), 184f, bandH);
                Image bImg = band.gameObject.AddComponent<Image>();
                bImg.color = new Color(0f, 0f, 0f, 0.35f);
                bImg.raycastTarget = false;
            }

            RectTransform graphRt = CreateRect("GraphLines", telemetryGraphContainer);
            PlaceTopLeft(graphRt, 8f, -8f, 184f, 58f);
            telemetryGraph = graphRt.gameObject.AddComponent<CmrtTelemetryGraphGraphic>();
            telemetryGraph.raycastTarget = false;

            RectTransform pedalsRt = CreateRect("PedalsCapsule", root);
            PlaceTopLeft(pedalsRt, 220f, 0f, 140f, 74f);
            CmrtPillGraphic capBg = pedalsRt.gameObject.AddComponent<CmrtPillGraphic>();
            capBg.Configure(36f, CmrtHudTheme.LightBg);
            capBg.raycastTarget = false;

            BuildPedalBar(pedalsRt, "Clutch", 10f, CmrtHudTheme.Blue, out clutchFill, out clutchCap);
            BuildPedalBar(pedalsRt, "Brake", 25f, CmrtHudTheme.Red, out brakeFill, out brakeCap);
            BuildPedalBar(pedalsRt, "Gas", 40f, CmrtHudTheme.Green, out gasFill, out gasCap);
            BuildPedalBar(pedalsRt, "Ffb", 55f, CmrtHudTheme.LightGray, out ffbFill, out ffbCap);

            RectTransform steerTrackRt = CreateRect("SteerRingTrack", pedalsRt);
            steerTrackRt.anchorMin = new Vector2(0f, 0.5f);
            steerTrackRt.anchorMax = new Vector2(0f, 0.5f);
            steerTrackRt.pivot = new Vector2(0.5f, 0.5f);
            steerTrackRt.sizeDelta = new Vector2(54f, 54f);
            steerTrackRt.anchoredPosition = new Vector2(104f, 0f);
            steerRingTrack = steerTrackRt.gameObject.AddComponent<CmrtArcGraphic>();
            steerRingTrack.raycastTarget = false;
            steerRingTrack.SetArc(0f, 360f, 7f, new Color(0f, 0f, 0f, 0.45f), 56);

            RectTransform steerMarkRt = CreateRect("SteerRingMarker", pedalsRt);
            steerMarkRt.anchorMin = new Vector2(0f, 0.5f);
            steerMarkRt.anchorMax = new Vector2(0f, 0.5f);
            steerMarkRt.pivot = new Vector2(0.5f, 0.5f);
            steerMarkRt.sizeDelta = new Vector2(54f, 54f);
            steerMarkRt.anchoredPosition = new Vector2(104f, 0f);
            steerRingMarker = steerMarkRt.gameObject.AddComponent<CmrtArcGraphic>();
            steerRingMarker.raycastTarget = false;
            steerRingMarker.SetArc(98f, -16f, 7f, CmrtHudTheme.White, 20);
        }

        private void BuildPedalBar(Transform parent, string label, float x, Color barColor, out Image fillImg, out Image capImg)
        {
            const float barW = 13f;
            const float capH = 6f;
            const float barH = 51f;

            RectTransform capRt = CreateRect($"{label}_Cap", parent);
            PlaceTopLeft(capRt, x, -8f, barW, capH);
            capImg = capRt.gameObject.AddComponent<Image>();
            capImg.color = new Color(0f, 0f, 0f, 0.4f);
            capImg.raycastTarget = false;

            RectTransform trackRt = CreateRect($"{label}_Track", parent);
            PlaceTopLeft(trackRt, x, -15f, barW, barH);
            Image trackImg = trackRt.gameObject.AddComponent<Image>();
            trackImg.color = new Color(0f, 0f, 0f, 0.4f);
            trackImg.raycastTarget = false;

            RectTransform fillRt = CreateRect($"{label}_Fill", trackRt);
            fillRt.anchorMin = new Vector2(0f, 0f);
            fillRt.anchorMax = new Vector2(1f, 0f);
            fillRt.pivot = new Vector2(0.5f, 0f);
            fillRt.sizeDelta = new Vector2(0f, barH);
            fillRt.localScale = new Vector3(1f, 0f, 1f);
            fillImg = fillRt.gameObject.AddComponent<Image>();
            fillImg.color = barColor;
            fillImg.raycastTarget = false;
        }

        private void ToggleTelemetryGraph()
        {
            telemetryExpanded = !telemetryExpanded;
            if (telemetryGraphContainer != null) telemetryGraphContainer.gameObject.SetActive(telemetryExpanded);
        }

        private void UpdatePedals(in VehicleTelemetrySnapshot snap, float dt)
        {
            Color emptyCap = new Color(0f, 0f, 0f, 0.4f);

            if (clutchFill != null)
            {
                float c01 = Mathf.Clamp01(snap.Clutch);
                int cq = Mathf.RoundToInt(c01 * 200f);
                if (cq != lastClutchQuant)
                {
                    lastClutchQuant = cq;
                    clutchFill.rectTransform.localScale = new Vector3(1f, cq / 200f, 1f);
                }
                int cs = c01 >= 0.98f ? 1 : 0;
                if (clutchCap != null && cs != lastClutchCapState)
                {
                    lastClutchCapState = cs;
                    clutchCap.color = cs == 1 ? CmrtHudTheme.Blue : emptyCap;
                }
            }

            if (brakeFill != null)
            {
                float b01 = Mathf.Clamp01(snap.Brake);
                int bq = Mathf.RoundToInt(b01 * 200f);
                if (bq != lastBrakeQuant)
                {
                    lastBrakeQuant = bq;
                    brakeFill.rectTransform.localScale = new Vector3(1f, bq / 200f, 1f);
                }
                int bs = b01 >= 0.98f ? 1 : 0;
                if (brakeCap != null && bs != lastBrakeCapState)
                {
                    lastBrakeCapState = bs;
                    brakeCap.color = bs == 1 ? CmrtHudTheme.Red : emptyCap;
                }
            }

            float g01 = Mathf.Clamp01(snap.Throttle);
            int gq = Mathf.RoundToInt(g01 * 200f);
            if (gq != lastGasQuant)
            {
                lastGasQuant = gq;
                gasFill.rectTransform.localScale = new Vector3(1f, gq / 200f, 1f);
            }
            int gs = g01 >= 0.98f ? 1 : 0;
            if (gasCap != null && gs != lastGasCapState)
            {
                lastGasCapState = gs;
                gasCap.color = gs == 1 ? CmrtHudTheme.Green : emptyCap;
            }

            float ffbAbs = Mathf.Clamp01(Mathf.Abs(snap.NormalizedFfb));
            int ffbClip = ffbAbs >= 0.98f ? 1 : 0;
            if (ffbFill != null)
            {
                int fq = Mathf.RoundToInt(ffbAbs * 200f);
                if (fq != lastFfbQuant)
                {
                    lastFfbQuant = fq;
                    ffbFill.rectTransform.localScale = new Vector3(1f, fq / 200f, 1f);
                }
                if (ffbClip != lastFfbClipState)
                {
                    lastFfbClipState = ffbClip;
                    ffbFill.color = ffbClip == 1 ? CmrtHudTheme.Red : CmrtHudTheme.LightGray;
                    if (ffbCap != null) ffbCap.color = ffbClip == 1 ? CmrtHudTheme.Red : emptyCap;
                }
            }
            else if (ffbCap != null && ffbClip != lastFfbClipState)
            {
                lastFfbClipState = ffbClip;
                ffbCap.color = ffbClip == 1 ? CmrtHudTheme.Red : emptyCap;
            }

            if (steerRingMarker != null)
            {
                float steerMarkerCenterDeg = 90f - snap.SteeringWheelAngleDeg;
                steerRingMarker.SetArc(steerMarkerCenterDeg + 8f, -16f, 7f, CmrtHudTheme.White, 20);
            }

            if (telemetryExpanded && telemetryGraph != null && Time.timeScale > 0.01f)
            {
                telemetryGraph.PushSample(snap.Throttle, snap.Brake, snap.Clutch, ffbAbs, dt);
            }
        }

        // =========================================================================
        // 3. CMRT TYRES & BRAKES (Bottom-Left — Enlarged for Mobile Readability)
        // =========================================================================
        private const float TyreWidgetW = 304f;
        private const float TyreWidgetH = 220f;

        private static readonly Vector2[] TyreWidgetCenters =
        {
            new Vector2(112f, -88f),
            new Vector2(192f, -88f),
            new Vector2(112f, -170f),
            new Vector2(192f, -170f)
        };

        private void BuildTyresWidget(Transform parent)
        {
            RectTransform root = CreateRect("CMRT_Tyres", parent);
            tyreWidgetRoot = root;
            root.anchorMin = new Vector2(0f, 0f);
            root.anchorMax = new Vector2(0f, 0f);
            root.pivot = new Vector2(0f, 0f);
            root.sizeDelta = new Vector2(TyreWidgetW, TyreWidgetH);
            root.anchoredPosition = new Vector2(36f, 28f);
            root.localScale = Vector3.one * hudScale;

            CmrtPillGraphic bg = root.gameObject.AddComponent<CmrtPillGraphic>();
            bg.Configure(16f, CmrtHudTheme.Bg);
            bg.raycastTarget = false;

            compoundBadgeText = CreateCrispText("CompoundBadge", root, "C3 MEDIUM", CmrtHudTheme.ArchivoBoldFont, 13, TextAnchor.MiddleCenter, CmrtHudTheme.Yellow, 0f, -6f, TyreWidgetW, 20f);
            weatherTempBadgeText = CreateCrispText("WeatherTempBadge", root, "DRY • AIR 24° TRK 34°", CmrtHudTheme.ArchivoMediumFont, 10, TextAnchor.MiddleCenter, CmrtHudTheme.TextGray, 0f, -25f, TyreWidgetW, 15f);

            Sprite slipSprite = CmrtHudTheme.LoadSprite("slip");
            RefreshWeatherTempBadge();

            for (int w = 0; w < 4; w++)
            {
                bool isRight = (w == 1 || w == 3);
                Vector2 c = TyreWidgetCenters[w];

                for (int z = 0; z < 3; z++)
                {
                    RectTransform zRt = CreateRect($"Tyre_{w}_Z{z}", root);
                    zRt.anchorMin = new Vector2(0f, 1f);
                    zRt.anchorMax = new Vector2(0f, 1f);
                    zRt.pivot = new Vector2(0.5f, 0.5f);
                    zRt.sizeDelta = new Vector2(11f, 58f);
                    zRt.anchoredPosition = c + new Vector2((z - 1) * 13f, 0f);
                    Image zImg = zRt.gameObject.AddComponent<Image>();
                    zImg.color = CmrtHudTheme.TyreGreen;
                    zImg.raycastTarget = false;
                    tyreZones[w, z] = zImg;
                }

                RectTransform brkRt = CreateRect($"Brake_{w}", root);
                brkRt.anchorMin = new Vector2(0f, 1f);
                brkRt.anchorMax = new Vector2(0f, 1f);
                brkRt.pivot = new Vector2(0.5f, 0.5f);
                brkRt.sizeDelta = new Vector2(5f, 48f);
                brkRt.anchoredPosition = c + new Vector2(isRight ? -24f : 24f, 0f);
                Image brkImg = brkRt.gameObject.AddComponent<Image>();
                brkImg.color = CmrtHudTheme.IndicatorBlue;
                brkImg.raycastTarget = false;
                brakeTempBars[w] = brkImg;

                RectTransform slipRt = CreateRect($"Slip_{w}", root);
                slipRt.anchorMin = new Vector2(0f, 1f);
                slipRt.anchorMax = new Vector2(0f, 1f);
                slipRt.pivot = new Vector2(0.5f, 0.5f);
                slipRt.sizeDelta = new Vector2(36f, 26f);
                slipRt.anchoredPosition = c;
                Image slipImg = slipRt.gameObject.AddComponent<Image>();
                slipImg.sprite = slipSprite;
                slipImg.color = CmrtHudTheme.Transparent;
                slipImg.raycastTarget = false;
                tyreSlipIcons[w] = slipImg;

                float textX = isRight ? (c.x + 26f) : 8f;
                TextAnchor align = isRight ? TextAnchor.MiddleLeft : TextAnchor.MiddleRight;
                float textW = 76f;

                tyrePressureTexts[w] = CreateCrispText($"Press_{w}", root, "1.62b", CmrtHudTheme.ArchivoMediumFont, 13, align, CmrtHudTheme.TextGray, textX, c.y + 30f, textW, 18f);
                tyreTempTexts[w] = CreateCrispText($"Temp_{w}", root, "92°C", CmrtHudTheme.ArchivoBoldFont, 17, align, CmrtHudTheme.White, textX, c.y + 11f, textW, 22f);
                tyreWearTexts[w] = CreateCrispText($"Wear_{w}", root, "100%", CmrtHudTheme.ArchivoMediumFont, 13, align, CmrtHudTheme.TextGray, textX, c.y - 12f, textW, 18f);
            }
            tyreLayoutVerified = true;
        }

        private void UpgradeTyreWidgetLayoutIfCompact(RectTransform root)
        {
            if (root == null || (root.sizeDelta.x >= 280f && root.sizeDelta.y >= 216f && weatherTempBadgeText != null)) return;

            root.sizeDelta = new Vector2(TyreWidgetW, TyreWidgetH);
            CmrtPillGraphic bg = root.GetComponent<CmrtPillGraphic>();
            if (bg != null) bg.Configure(16f, CmrtHudTheme.Bg);

            if (compoundBadgeText != null)
            {
                RectTransform cRt = compoundBadgeText.rectTransform;
                cRt.sizeDelta = new Vector2(TyreWidgetW * 2f, 20f * 2f);
                cRt.anchoredPosition = new Vector2(0f, -6f);
                compoundBadgeText.fontSize = 13 * 2;
            }
            if (weatherTempBadgeText == null)
                weatherTempBadgeText = CreateCrispText("WeatherTempBadge", root, "DRY • AIR 24° TRK 34°", CmrtHudTheme.ArchivoMediumFont, 10, TextAnchor.MiddleCenter, CmrtHudTheme.TextGray, 0f, -25f, TyreWidgetW, 15f);
            else
                ApplyCrispRect(weatherTempBadgeText, 0f, -25f, TyreWidgetW, 15f, 10);
            RefreshWeatherTempBadge();

            for (int w = 0; w < 4; w++)
            {
                bool isRight = (w == 1 || w == 3);
                Vector2 c = TyreWidgetCenters[w];

                for (int z = 0; z < 3; z++)
                {
                    if (tyreZones[w, z] == null) continue;
                    RectTransform zRt = tyreZones[w, z].rectTransform;
                    zRt.sizeDelta = new Vector2(11f, 58f);
                    zRt.anchoredPosition = c + new Vector2((z - 1) * 13f, 0f);
                }

                if (brakeTempBars[w] != null)
                {
                    RectTransform bRt = brakeTempBars[w].rectTransform;
                    bRt.sizeDelta = new Vector2(5f, 48f);
                    bRt.anchoredPosition = c + new Vector2(isRight ? -24f : 24f, 0f);
                }

                if (tyreSlipIcons[w] != null)
                {
                    RectTransform sRt = tyreSlipIcons[w].rectTransform;
                    sRt.sizeDelta = new Vector2(36f, 26f);
                    sRt.anchoredPosition = c;
                }

                float textX = isRight ? (c.x + 26f) : 8f;
                const float textW = 76f;
                ApplyCrispRect(tyrePressureTexts[w], textX, c.y + 30f, textW, 18f, 13);
                ApplyCrispRect(tyreTempTexts[w], textX, c.y + 11f, textW, 22f, 17);
                ApplyCrispRect(tyreWearTexts[w], textX, c.y - 12f, textW, 18f, 13);
            }
        }

        private static void ApplyCrispRect(Text t, float x, float y, float w, float h, int fontSize)
        {
            if (t == null) return;
            RectTransform rt = t.rectTransform;
            rt.sizeDelta = new Vector2(w * 2f, h * 2f);
            rt.anchoredPosition = new Vector2(x, y);
            rt.localScale = new Vector3(0.5f, 0.5f, 1f);
            t.fontSize = fontSize * 2;
        }

        private void UpdateTyres(in VehicleTelemetrySnapshot snap)
        {
            TireThermalParameters frontP = vehiclePhysics.FrontThermalParameters;
            TireThermalParameters rearP = vehiclePhysics.RearThermalParameters;

            int compoundKey = (int)snap.ActiveCompound;
            if (compoundBadgeText != null && compoundKey != lastCompoundKey)
            {
                lastCompoundKey = compoundKey;
                compoundBadgeText.text = TireThermalParameters.GetCompoundShortName(snap.ActiveCompound);
                compoundBadgeText.color = snap.ActiveCompound switch
                {
                    PirelliCompound2026.C1Hard => CmrtHudTheme.White,
                    PirelliCompound2026.C2MediumHard => CmrtHudTheme.White,
                    PirelliCompound2026.C3Medium => CmrtHudTheme.Yellow,
                    PirelliCompound2026.C4MediumSoft => CmrtHudTheme.Red,
                    PirelliCompound2026.C5Soft => CmrtHudTheme.Red,
                    PirelliCompound2026.Intermediate => CmrtHudTheme.Green,
                    PirelliCompound2026.FullWet => CmrtHudTheme.IndicatorBlue,
                    _ => CmrtHudTheme.Yellow
                };
            }

            int airInt = Mathf.RoundToInt(vehiclePhysics.AmbientTemperatureC);
            int trkInt = Mathf.RoundToInt(vehiclePhysics.TrackTemperatureC);
            int wxKey = ((int)vehiclePhysics.WeatherPreset) * 100000 + (airInt + 50) * 100 + (trkInt + 50);
            if (weatherTempBadgeText != null && wxKey != lastWeatherTempKey)
            {
                lastWeatherTempKey = wxKey;
                TrackWeatherPreset wx = vehiclePhysics.WeatherPreset;
                string wxLabel = wx == TrackWeatherPreset.HeavyRainStorm ? "RAIN"
                    : (wx == TrackWeatherPreset.DampLightRain ? "DAMP" : "DRY");
                weatherTempBadgeText.text = $"{wxLabel} • AIR {airInt}°C  TRK {trkInt}°C";
                weatherTempBadgeText.color = wx == TrackWeatherPreset.HeavyRainStorm ? CmrtHudTheme.IndicatorBlue
                    : (wx == TrackWeatherPreset.DampLightRain ? CmrtHudTheme.LightGreen : CmrtHudTheme.TextGray);
            }

            for (int w = 0; w < 4; w++)
            {
                WheelTelemetry wt = vehiclePhysics.GetWheelTelemetry(w);
                TireThermalParameters tp = w < 2 ? frontP : rearP;
                bool isLeft = (w == 0 || w == 2);

                float leftZoneC = isLeft ? wt.OuterTempC : wt.InnerTempC;
                float midZoneC = wt.CenterTempC;
                float rightZoneC = isLeft ? wt.InnerTempC : wt.OuterTempC;

                int z0Key = Mathf.RoundToInt(leftZoneC) + compoundKey * 1000;
                int z1Key = Mathf.RoundToInt(midZoneC) + compoundKey * 1000;
                int z2Key = Mathf.RoundToInt(rightZoneC) + compoundKey * 1000;
                if (tyreZones[w, 0] != null && z0Key != lastZoneTempKey[w, 0])
                {
                    lastZoneTempKey[w, 0] = z0Key;
                    tyreZones[w, 0].color = CmrtHudTheme.EvaluateTyreTempColor(leftZoneC, tp.OptimalMinTempC, tp.OptimalMaxTempC);
                }
                if (tyreZones[w, 1] != null && z1Key != lastZoneTempKey[w, 1])
                {
                    lastZoneTempKey[w, 1] = z1Key;
                    tyreZones[w, 1].color = CmrtHudTheme.EvaluateTyreTempColor(midZoneC, tp.OptimalMinTempC, tp.OptimalMaxTempC);
                }
                if (tyreZones[w, 2] != null && z2Key != lastZoneTempKey[w, 2])
                {
                    lastZoneTempKey[w, 2] = z2Key;
                    tyreZones[w, 2].color = CmrtHudTheme.EvaluateTyreTempColor(rightZoneC, tp.OptimalMinTempC, tp.OptimalMaxTempC);
                }

                int brkKey = Mathf.RoundToInt(wt.BrakeDiscTempC * 0.1f);
                if (brakeTempBars[w] != null && brkKey != lastBrakeTempKey[w])
                {
                    lastBrakeTempKey[w] = brkKey;
                    brakeTempBars[w].color = CmrtHudTheme.EvaluateBrakeTempColor(wt.BrakeDiscTempC);
                }

                int slipKey = (Mathf.Abs(wt.SlipRatio) > 0.22f || Mathf.Abs(wt.SlipAngleDeg) > 13f) ? 1 : 0;
                if (tyreSlipIcons[w] != null && slipKey != lastSlipState[w])
                {
                    lastSlipState[w] = slipKey;
                    tyreSlipIcons[w].color = slipKey == 1 ? Color.white : CmrtHudTheme.Transparent;
                }

                int pHund = Mathf.RoundToInt(wt.PressureBar * 100f);
                if (pHund != lastTyrePressHundredth[w] && tyrePressureTexts[w] != null)
                {
                    lastTyrePressHundredth[w] = pHund;
                    tyrePressureTexts[w].text = string.Format(CultureInfo.InvariantCulture, "{0:0.00}b", wt.PressureBar);
                }

                // Display live tread average so temperature readout matches the 3-zone thermal bars 1:1
                float displayTempC = wt.TempC;
                int tempInt = Mathf.RoundToInt(displayTempC);
                if (tyreTempTexts[w] != null)
                {
                    if (tempInt != lastTyreTempInt[w])
                    {
                        lastTyreTempInt[w] = tempInt;
                        tyreTempTexts[w].text = $"{tempInt}°C";
                    }
                    int tempColorKey = tempInt + compoundKey * 1000;
                    if (tempColorKey != lastTyreTempColorKey[w])
                    {
                        lastTyreTempColorKey[w] = tempColorKey;
                        tyreTempTexts[w].color = CmrtHudTheme.EvaluateTyreTempColor(displayTempC, tp.OptimalMinTempC, tp.OptimalMaxTempC, true);
                    }
                }

                int wearPct = Mathf.Clamp(Mathf.RoundToInt((1f - wt.WearFraction) * 100f), 0, 100);
                if (wearPct != lastTyreWearInt[w] && tyreWearTexts[w] != null)
                {
                    lastTyreWearInt[w] = wearPct;
                    tyreWearTexts[w].text = $"{wearPct}%";
                }
            }
        }

        // =========================================================================
        // 4. CMRT DELTA BAR (Top-Center)
        // =========================================================================
        private void BuildDeltaBarWidget(Transform parent)
        {
            RectTransform root = CreateRect("CMRT_DeltaBar", parent);
            root.anchorMin = new Vector2(0.5f, 1f);
            root.anchorMax = new Vector2(0.5f, 1f);
            root.pivot = new Vector2(0.5f, 1f);
            root.sizeDelta = new Vector2(260f, 44f);
            root.anchoredPosition = new Vector2(0f, -44f);
            root.localScale = Vector3.one * hudScale;

            CmrtPillGraphic bg = root.gameObject.AddComponent<CmrtPillGraphic>();
            bg.Configure(8f, CmrtHudTheme.DarkBg);
            bg.raycastTarget = false;

            RectTransform track = CreateRect("DeltaTrack", root);
            PlaceTopLeft(track, 10f, -26f, 240f, 10f);
            Image trackImg = track.gameObject.AddComponent<Image>();
            trackImg.color = CmrtHudTheme.Gray;
            trackImg.raycastTarget = false;

            deltaFillRect = CreateRect("DeltaFill", track);
            deltaFillRect.anchorMin = new Vector2(0.5f, 0f);
            deltaFillRect.anchorMax = new Vector2(0.5f, 1f);
            deltaFillRect.pivot = new Vector2(0.5f, 0.5f);
            deltaFillRect.sizeDelta = new Vector2(120f, 0f);
            deltaFillRect.localScale = new Vector3(0f, 1f, 1f);
            deltaFillImage = deltaFillRect.gameObject.AddComponent<Image>();
            deltaFillImage.color = CmrtHudTheme.Green;
            deltaFillImage.raycastTarget = false;

            RectTransform tick = CreateRect("ZeroTick", track);
            tick.anchorMin = new Vector2(0.5f, 0f);
            tick.anchorMax = new Vector2(0.5f, 1f);
            tick.pivot = new Vector2(0.5f, 0.5f);
            tick.sizeDelta = new Vector2(2f, 4f);
            Image tickImg = tick.gameObject.AddComponent<Image>();
            tickImg.color = CmrtHudTheme.White;
            tickImg.raycastTarget = false;

            deltaValueText = CreateCrispText("DeltaVal", root, "+0.000", CmrtHudTheme.ArchivoBoldFont, 14, TextAnchor.MiddleCenter, CmrtHudTheme.White, 65f, -4f, 130f, 20f);
            deltaSpeedText = CreateCrispText("DeltaSpd", root, "", CmrtHudTheme.ArchivoMediumFont, 10, TextAnchor.MiddleRight, CmrtHudTheme.TextGray, 188f, -5f, 62f, 18f);
        }

        private void UpdateDeltaBar()
        {
            if (lapTimer == null || !lapTimer.RaceStarted || !lapTimer.HasDeltaReference)
            {
                if (lastDeltaValid || lastDeltaMs == int.MinValue)
                {
                    lastDeltaValid = false;
                    lastDeltaMs = int.MinValue;
                    lastDeltaKph = int.MinValue;
                    lastDeltaBarQuant = -1;
                    lastDeltaFasterState = -1;
                    deltaValueText.text = (lapTimer != null && lapTimer.RaceStarted) ? "SET REF" : "--.---";
                    deltaValueText.color = CmrtHudTheme.TextGray;
                    if (deltaSpeedText != null) deltaSpeedText.text = string.Empty;
                    if (deltaFillRect != null) deltaFillRect.localScale = new Vector3(0f, 1f, 1f);
                }
                return;
            }

            lastDeltaValid = true;
            float delta = lapTimer.LiveDeltaSeconds;
            bool faster = delta <= 0f;
            int fasterKey = faster ? 1 : 0;
            Color c = faster ? CmrtHudTheme.Green : CmrtHudTheme.DeltaRed;

            int deltaMs = Mathf.RoundToInt(delta * 1000f);
            if (deltaMs != lastDeltaMs)
            {
                lastDeltaMs = deltaMs;
                deltaValueText.text = string.Format(CultureInfo.InvariantCulture, "{0:+0.000;-0.000;+0.000}", delta);
            }

            if (fasterKey != lastDeltaFasterState)
            {
                lastDeltaFasterState = fasterKey;
                deltaValueText.color = c;
                if (deltaFillRect != null)
                {
                    deltaFillRect.pivot = new Vector2(faster ? 1f : 0f, 0.5f);
                    deltaFillRect.anchoredPosition = Vector2.zero;
                }
                if (deltaFillImage != null) deltaFillImage.color = c;
            }

            if (deltaFillRect != null)
            {
                float norm = Mathf.Clamp(Mathf.Abs(delta) / 2.0f, 0f, 1f);
                int q = Mathf.RoundToInt(norm * 200f);
                if (q != lastDeltaBarQuant)
                {
                    lastDeltaBarQuant = q;
                    deltaFillRect.localScale = new Vector3(q / 200f, 1f, 1f);
                }
            }

            int spdDeltaInt = Mathf.RoundToInt(lapTimer.LiveSpeedDeltaKph);
            bool usingFallback = !lapTimer.HasBestLap && lapTimer.UsingSessionFallbackRef;
            int spdKey = spdDeltaInt * 2 + (usingFallback ? 1 : 0);
            if (deltaSpeedText != null && spdKey != lastDeltaKph)
            {
                lastDeltaKph = spdKey;
                deltaSpeedText.text = usingFallback
                    ? string.Format(CultureInfo.InvariantCulture, "REF {0:+0;-0;0}", spdDeltaInt)
                    : string.Format(CultureInfo.InvariantCulture, "{0:+0;-0;0} KMH", spdDeltaInt);
            }
        }

        // =========================================================================
        // 5. CMRT SECTORS & LAP TIMING (Top-Right)
        // =========================================================================
        private void BuildSectorsWidget(Transform parent)
        {
            RectTransform root = CreateRect("CMRT_Sectors", parent);
            root.anchorMin = new Vector2(1f, 1f);
            root.anchorMax = new Vector2(1f, 1f);
            root.pivot = new Vector2(1f, 1f);
            root.sizeDelta = new Vector2(238f, 94f);
            root.anchoredPosition = new Vector2(-36f, -24f);
            root.localScale = Vector3.one * hudScale;

            CmrtPillGraphic bg = root.gameObject.AddComponent<CmrtPillGraphic>();
            bg.Configure(8f, CmrtHudTheme.DarkBg);
            bg.raycastTarget = false;

            lapHeaderText = CreateCrispText("LapHdr", root, "LAP 0", CmrtHudTheme.ArchivoBoldFont, 11, TextAnchor.MiddleLeft, CmrtHudTheme.LightGreen, 10f, -6f, 80f, 16f);
            currentLapText = CreateCrispText("CurLap", root, "00:00.000", CmrtHudTheme.ArchivoBoldFont, 14, TextAnchor.MiddleRight, CmrtHudTheme.White, 92f, -5f, 136f, 18f);

            CreateCrispText("LastLbl", root, "LAST", CmrtHudTheme.ArchivoMediumFont, 10, TextAnchor.MiddleLeft, CmrtHudTheme.TextGray, 10f, -26f, 45f, 14f);
            lastLapText = CreateCrispText("LastVal", root, "--:--.---", CmrtHudTheme.ArchivoBoldFont, 11, TextAnchor.MiddleRight, CmrtHudTheme.White, 108f, -26f, 120f, 14f);

            CreateCrispText("BestLbl", root, "BEST", CmrtHudTheme.ArchivoMediumFont, 10, TextAnchor.MiddleLeft, CmrtHudTheme.Purple, 10f, -43f, 45f, 14f);
            bestLapText = CreateCrispText("BestVal", root, "--:--.---", CmrtHudTheme.ArchivoBoldFont, 11, TextAnchor.MiddleRight, CmrtHudTheme.Purple, 108f, -43f, 120f, 14f);

            for (int s = 0; s < 3; s++)
            {
                float sx = 10f + s * 74f;
                RectTransform barRt = CreateRect($"SectorBar_{s}", root);
                PlaceTopLeft(barRt, sx, -64f, 70f, 7f);
                Image barImg = barRt.gameObject.AddComponent<Image>();
                barImg.color = CmrtHudTheme.Gray;
                barImg.raycastTarget = false;
                sectorBarImages[s] = barImg;

                sectorTimeTexts[s] = CreateCrispText($"SectorTxt_{s}", root, $"S{s + 1} --.-", CmrtHudTheme.ArchivoMediumFont, 10, TextAnchor.MiddleCenter, CmrtHudTheme.TextGray, sx, -73f, 70f, 15f);
            }
        }

        private void UpdateSectors()
        {
            if (lapTimer == null) return;

            bool invalidLap = lapTimer.RaceStarted && !lapTimer.IsCurrentLapValid;
            int lapKey = lapTimer.CurrentLap * 2 + (invalidLap ? 1 : 0);
            if (lapKey != lastLapNum && lapHeaderText != null)
            {
                lastLapNum = lapKey;
                lapHeaderText.text = invalidLap ? $"LAP {lapTimer.CurrentLap} INV" : $"LAP {lapTimer.CurrentLap}";
                lapHeaderText.color = invalidLap ? CmrtHudTheme.DeltaRed : CmrtHudTheme.LightGreen;
            }

            int curMs = Mathf.RoundToInt(lapTimer.CurrentLapTime * 1000f);
            if (curMs != lastLapMs)
            {
                lastLapMs = curMs;
                currentLapText.text = LapTimer.FormatTime(lapTimer.CurrentLapTime);
            }

            if (lapTimer.HasLastLap)
            {
                int prevMs = Mathf.RoundToInt(lapTimer.LastLapTime * 1000f);
                if (prevMs != lastPrevMs && lastLapText != null)
                {
                    lastPrevMs = prevMs;
                    lastLapText.text = LapTimer.FormatTime(lapTimer.LastLapTime);
                }
            }
            else if (lastPrevMs != -1 && lastLapText != null)
            {
                lastPrevMs = -1;
                lastLapText.text = "--:--.---";
            }

            if (lapTimer.HasBestLap)
            {
                int bestMs = Mathf.RoundToInt(lapTimer.BestLapTime * 1000f);
                if (bestMs != lastBestMs && bestLapText != null)
                {
                    lastBestMs = bestMs;
                    bestLapText.text = LapTimer.FormatTime(lapTimer.BestLapTime);
                }
            }
            else if (lastBestMs != -1 && bestLapText != null)
            {
                lastBestMs = -1;
                bestLapText.text = "--:--.---";
            }

            for (int s = 0; s < 3; s++)
            {
                float cur = lapTimer.GetCurrentSectorTime(s);
                if (cur > 0.01f)
                {
                    SectorSplitStatus status = lapTimer.GetSectorStatus(s);
                    int barKey = 10 + (int)status;
                    Color secCol = status == SectorSplitStatus.Purple ? CmrtHudTheme.Purple :
                                   status == SectorSplitStatus.Green ? CmrtHudTheme.Green : CmrtHudTheme.Yellow;
                    if (sectorBarImages[s] != null && barKey != lastSectorBarState[s])
                    {
                        lastSectorBarState[s] = barKey;
                        sectorBarImages[s].color = secCol;
                    }
                    int secTenths = Mathf.RoundToInt(cur * 10f);
                    if (sectorTimeTexts[s] != null && secTenths != lastSectorMs[s])
                    {
                        lastSectorMs[s] = secTenths;
                        sectorTimeTexts[s].text = string.Format(CultureInfo.InvariantCulture, "S{0} {1:0.0}", s + 1, cur);
                        sectorTimeTexts[s].color = secCol;
                    }
                }
                else
                {
                    bool isActiveSec = lapTimer.RaceStarted && lapTimer.CurrentSector == s;
                    int barKey = isActiveSec ? 1 : 0;
                    if (sectorBarImages[s] != null && barKey != lastSectorBarState[s])
                    {
                        lastSectorBarState[s] = barKey;
                        sectorBarImages[s].color = isActiveSec ? CmrtHudTheme.LightGreen : CmrtHudTheme.Gray;
                    }
                    if (isActiveSec && sectorTimeTexts[s] != null)
                    {
                        float liveSec = lapTimer.CurrentSectorElapsedTime;
                        int liveTenths = Mathf.RoundToInt(liveSec * 10f);
                        if (liveTenths != lastSectorMs[s])
                        {
                            lastSectorMs[s] = liveTenths;
                            sectorTimeTexts[s].text = string.Format(CultureInfo.InvariantCulture, "S{0} {1:0.0}", s + 1, liveSec);
                            sectorTimeTexts[s].color = CmrtHudTheme.White;
                        }
                    }
                    else if (lastSectorMs[s] != -1 && sectorTimeTexts[s] != null)
                    {
                        lastSectorMs[s] = -1;
                        sectorTimeTexts[s].text = $"S{s + 1} --.-";
                        sectorTimeTexts[s].color = CmrtHudTheme.TextGray;
                    }
                }
            }
        }

        // =========================================================================
        // 6. CMRT CLOCK PILL (Top-Center Slim Bar)
        // =========================================================================
        private void BuildClockWidget(Transform parent)
        {
            RectTransform root = CreateRect("CMRT_Clock", parent);
            root.anchorMin = new Vector2(0.5f, 1f);
            root.anchorMax = new Vector2(0.5f, 1f);
            root.pivot = new Vector2(0.5f, 1f);
            root.sizeDelta = new Vector2(78f, 24f);
            root.anchoredPosition = new Vector2(0f, -14f);
            root.localScale = Vector3.one * hudScale;

            Image bg = root.gameObject.AddComponent<Image>();
            bg.color = CmrtHudTheme.DarkBg;
            bg.raycastTarget = false;

            clockText = CreateCrispStretchText("ClockTxt", root, DateTime.Now.ToString("HH:mm"), CmrtHudTheme.ArchivoMediumFont, 13, TextAnchor.MiddleCenter, CmrtHudTheme.White);
        }

        private void UpdateClock(float dt)
        {
            clockTimer += dt;
            if (clockTimer < 1f) return;
            clockTimer = 0f;
            DateTime now = DateTime.Now;
            int minKey = now.Hour * 60 + now.Minute;
            if (clockText != null && minKey != lastClockMinute)
            {
                lastClockMinute = minKey;
                clockText.text = now.ToString("HH:mm");
            }
        }

        // =========================================================================
        // 7. CMRT PROXIMITY RADAR (Center)
        // =========================================================================
        private void BuildRadarWidget(Transform parent)
        {
            RectTransform root = CreateRect("CMRT_Radar", parent);
            root.anchorMin = new Vector2(0.5f, 0.5f);
            root.anchorMax = new Vector2(0.5f, 0.5f);
            root.pivot = new Vector2(0.5f, 0.5f);
            root.sizeDelta = new Vector2(210f, 210f);
            root.anchoredPosition = new Vector2(0f, -35f);
            root.localScale = Vector3.one * hudScale;

            radarGroup = root.gameObject.AddComponent<CanvasGroup>();
            radarGroup.alpha = 0f;
            radarGroup.blocksRaycasts = false;
            radarGroup.interactable = false;

            Image bg = root.gameObject.AddComponent<Image>();
            bg.sprite = CmrtHudTheme.LoadSprite("radar_bg");
            bg.color = new Color(1f, 1f, 1f, 0.7f);
            bg.raycastTarget = false;

            RectTransform playerBox = CreateRect("PlayerBox", root);
            playerBox.anchorMin = new Vector2(0.5f, 0.5f);
            playerBox.anchorMax = new Vector2(0.5f, 0.5f);
            playerBox.pivot = new Vector2(0.5f, 0.5f);
            playerBox.sizeDelta = new Vector2(14f, 34f);
            CmrtPillGraphic pG = playerBox.gameObject.AddComponent<CmrtPillGraphic>();
            pG.Configure(3f, CmrtHudTheme.White);
            pG.raycastTarget = false;

            RectTransform leftW = CreateRect("LeftWarn", root);
            PlaceTopLeft(leftW, 20f, -75f, 80f, 60f);
            radarLeftWarning = leftW.gameObject.AddComponent<Image>();
            radarLeftWarning.color = CmrtHudTheme.Transparent;
            radarLeftWarning.raycastTarget = false;

            RectTransform rightW = CreateRect("RightWarn", root);
            PlaceTopLeft(rightW, 110f, -75f, 80f, 60f);
            radarRightWarning = rightW.gameObject.AddComponent<Image>();
            radarRightWarning.color = CmrtHudTheme.Transparent;
            radarRightWarning.raycastTarget = false;
        }

        private void UpdateRadar(float dt)
        {
            if (radarGroup == null || vehiclePhysics == null) return;
            if (!opponentTagAvailable)
            {
                radarGroup.alpha = 0f;
                return;
            }

            radarScanTimer += dt;
            if (radarScanTimer >= 2f)
            {
                radarScanTimer = 0f;
                try
                {
                    GameObject[] opps = GameObject.FindGameObjectsWithTag("Opponent");
                    if (opps.Length != cachedOpponents.Length)
                        cachedOpponents = new Transform[opps.Length];
                    for (int i = 0; i < opps.Length; i++) cachedOpponents[i] = opps[i].transform;
                }
                catch (UnityException)
                {
                    opponentTagAvailable = false;
                    cachedOpponents = Array.Empty<Transform>();
                }
            }

            if (cachedOpponents.Length == 0)
            {
                radarGroup.alpha = 0f;
                return;
            }

            Transform carT = vehiclePhysics.transform;
            float maxAlpha = 0f;
            Color leftCol = CmrtHudTheme.Transparent;
            Color rightCol = CmrtHudTheme.Transparent;

            for (int i = 0; i < cachedOpponents.Length; i++)
            {
                Transform opp = cachedOpponents[i];
                if (opp == null) continue;
                Vector3 localOffset = carT.InverseTransformPoint(opp.position);
                float dist = localOffset.magnitude;
                if (dist > 12f) continue;

                float a = Mathf.Clamp01((12f - dist) / 4f);
                if (a > maxAlpha) maxAlpha = a;

                bool alongside = Mathf.Abs(localOffset.z) < 4.8f;
                Color warn = alongside ? CmrtHudTheme.Red : CmrtHudTheme.TextYellow;
                warn.a = a * 0.45f;
                if (localOffset.x < -0.5f) leftCol = warn;
                else if (localOffset.x > 0.5f) rightCol = warn;
            }

            radarGroup.alpha = Mathf.MoveTowards(radarGroup.alpha, maxAlpha, dt * 6f);
            if (radarLeftWarning != null) radarLeftWarning.color = leftCol;
            if (radarRightWarning != null) radarRightWarning.color = rightCol;
        }

        // =========================================================================
        // UI Factory Helpers (2x Supersampled Retina Text)
        // =========================================================================
        private static RectTransform CreateRect(string name, Transform parent)
        {
            GameObject go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            return (RectTransform)go.transform;
        }

        // =========================================================================
        // 8. CMRT CAR DAMAGE INDICATOR (Top-Right below CMRT_Sectors, Auto-Show)
        // =========================================================================
        private static readonly Color DmgCleanColor  = new Color(0.28f, 0.72f, 0.42f, 0.65f);
        private static readonly Color DmgOrangeColor = new Color(1.00f, 0.48f, 0.12f, 1.00f);
        private static readonly Color DmgBodyColor   = new Color(0.86f, 0.89f, 0.94f, 0.28f);
        private static readonly Color DmgWheelClean  = new Color(0.75f, 0.78f, 0.82f, 0.55f);

        private void BuildDamageWidget(Transform parent)
        {
            if (parent == null) return;
            RectTransform root = CreateRect("CMRT_Damage", parent);
            root.anchorMin = new Vector2(1f, 1f);
            root.anchorMax = new Vector2(1f, 1f);
            root.pivot = new Vector2(1f, 1f);
            root.sizeDelta = new Vector2(128f, 152f);
            root.anchoredPosition = new Vector2(-36f, -132f);
            root.localScale = Vector3.one * hudScale;

            CmrtPillGraphic bg = root.gameObject.AddComponent<CmrtPillGraphic>();
            bg.Configure(8f, CmrtHudTheme.DarkBg);
            bg.raycastTarget = false;

            damageGroup = root.gameObject.AddComponent<CanvasGroup>();
            damageGroup.alpha = 0f;
            damageGroup.blocksRaycasts = false;
            damageGroup.interactable = false;

            CreateCrispText("DmgLbl", root, "DMG", CmrtHudTheme.ArchivoBoldFont, 11, TextAnchor.MiddleLeft, CmrtHudTheme.TextGray, 10f, -6f, 48f, 18f);
            damagePercentText = CreateCrispText("DmgPct", root, "0%", CmrtHudTheme.ArchivoBoldFont, 12, TextAnchor.MiddleRight, CmrtHudTheme.White, 64f, -6f, 54f, 18f);

            // Top-down F1 silhouette
            damageFrontWingLeft  = CreateDmgPart(root, "Dmg_FWL",     20f,  -34f, 36f, 11f, DmgCleanColor);
            damageFrontWingRight = CreateDmgPart(root, "Dmg_FWR",     72f,  -34f, 36f, 11f, DmgCleanColor);
            CreateDmgPart(root,                        "Dmg_Nose",    57f,  -31f, 14f, 28f, DmgBodyColor);

            damageSuspImages[0]  = CreateDmgPart(root, "Dmg_SuspFL",  36f,  -54f, 21f,  5f, DmgCleanColor);
            damageSuspImages[1]  = CreateDmgPart(root, "Dmg_SuspFR",  71f,  -54f, 21f,  5f, DmgCleanColor);
            damageWheelImages[0] = CreateDmgPart(root, "Dmg_WheelFL", 22f,  -46f, 14f, 24f, DmgWheelClean);
            damageWheelImages[1] = CreateDmgPart(root, "Dmg_WheelFR", 92f,  -46f, 14f, 24f, DmgWheelClean);

            damageFloorPlank     = CreateDmgPart(root, "Dmg_Floor",   44f,  -60f, 40f, 50f, DmgCleanColor);
            CreateDmgPart(root,                        "Dmg_Body",    56f,  -58f, 16f, 54f, DmgBodyColor);

            damageSuspImages[2]  = CreateDmgPart(root, "Dmg_SuspRL",  37f, -112f, 19f,  5f, DmgCleanColor);
            damageSuspImages[3]  = CreateDmgPart(root, "Dmg_SuspRR",  72f, -112f, 19f,  5f, DmgCleanColor);
            damageWheelImages[2] = CreateDmgPart(root, "Dmg_WheelRL", 21f, -102f, 16f, 26f, DmgWheelClean);
            damageWheelImages[3] = CreateDmgPart(root, "Dmg_WheelRR", 91f, -102f, 16f, 26f, DmgWheelClean);

            damageRearWing       = CreateDmgPart(root, "Dmg_RW",      36f, -130f, 56f, 12f, DmgCleanColor);

            lastDamagePctInt = -1;
            lastDmgFwLState = -1;
            lastDmgFwRState = -1;
            lastDmgRwState = -1;
            lastDmgFloorState = -1;
            for (int i = 0; i < 4; i++)
            {
                lastDmgSuspState[i] = -1;
                lastDmgWheelState[i] = -1;
            }
        }

        private void BindDamageWidget(Transform dmg)
        {
            damageGroup = dmg.GetComponent<CanvasGroup>();
            damagePercentText = FindComp<Text>(dmg, "DmgPct");
            damageFrontWingLeft = FindComp<Image>(dmg, "Dmg_FWL");
            damageFrontWingRight = FindComp<Image>(dmg, "Dmg_FWR");
            damageRearWing = FindComp<Image>(dmg, "Dmg_RW");
            damageFloorPlank = FindComp<Image>(dmg, "Dmg_Floor");
            damageSuspImages[0] = FindComp<Image>(dmg, "Dmg_SuspFL");
            damageSuspImages[1] = FindComp<Image>(dmg, "Dmg_SuspFR");
            damageSuspImages[2] = FindComp<Image>(dmg, "Dmg_SuspRL");
            damageSuspImages[3] = FindComp<Image>(dmg, "Dmg_SuspRR");
            damageWheelImages[0] = FindComp<Image>(dmg, "Dmg_WheelFL");
            damageWheelImages[1] = FindComp<Image>(dmg, "Dmg_WheelFR");
            damageWheelImages[2] = FindComp<Image>(dmg, "Dmg_WheelRL");
            damageWheelImages[3] = FindComp<Image>(dmg, "Dmg_WheelRR");
        }

        private static Image CreateDmgPart(Transform parent, string name, float x, float y, float w, float h, Color color)
        {
            RectTransform rt = CreateRect(name, parent);
            PlaceTopLeft(rt, x, y, w, h);
            Image img = rt.gameObject.AddComponent<Image>();
            img.color = color;
            img.raycastTarget = false;
            return img;
        }

        private static int QuantizeDamageTier(float dmg01)
        {
            if (dmg01 < 0.05f) return 0;
            if (dmg01 < 0.35f) return 1;
            if (dmg01 < 0.65f) return 2;
            return 3;
        }

        private static Color EvaluateDamageColor(int tier)
        {
            switch (tier)
            {
                case 1:  return CmrtHudTheme.IndicatorYellow;
                case 2:  return DmgOrangeColor;
                case 3:  return CmrtHudTheme.Red;
                default: return DmgCleanColor;
            }
        }

        private void UpdateDamageIndicator(float dt)
        {
            if (damageGroup == null || vehiclePhysics == null) return;
            CarDamageState d = vehiclePhysics.Damage;

            float maxDmg = Mathf.Max(
                Mathf.Max(d.FrontWingLeft01, d.FrontWingRight01),
                Mathf.Max(d.RearWing01, d.FloorPlank01));
            bool anyPuncture = false;
            for (int i = 0; i < 4; i++)
            {
                if (d.SuspensionDamage01[i] > maxDmg) maxDmg = d.SuspensionDamage01[i];
                if (d.TyrePuncture01[i] > 0.15f)
                {
                    anyPuncture = true;
                    if (d.TyrePuncture01[i] > maxDmg) maxDmg = d.TyrePuncture01[i];
                }
            }

            float targetAlpha = (maxDmg >= 0.05f || anyPuncture) ? 1f : 0f;
            if (Mathf.Abs(damageGroup.alpha - targetAlpha) > 0.005f)
                damageGroup.alpha = Mathf.MoveTowards(damageGroup.alpha, targetAlpha, dt * 4.5f);
            if (damageGroup.alpha <= 0.005f && targetAlpha <= 0f) return;

            int pctInt = Mathf.Clamp(Mathf.RoundToInt(maxDmg * 100f), 0, 100);
            if (damagePercentText != null && pctInt != lastDamagePctInt)
            {
                lastDamagePctInt = pctInt;
                damagePercentText.text = DamagePctStrings[pctInt];
                damagePercentText.color = EvaluateDamageColor(QuantizeDamageTier(maxDmg));
            }

            int fwLTier = QuantizeDamageTier(d.FrontWingLeft01);
            if (damageFrontWingLeft != null && fwLTier != lastDmgFwLState)
            {
                lastDmgFwLState = fwLTier;
                damageFrontWingLeft.color = EvaluateDamageColor(fwLTier);
            }

            int fwRTier = QuantizeDamageTier(d.FrontWingRight01);
            if (damageFrontWingRight != null && fwRTier != lastDmgFwRState)
            {
                lastDmgFwRState = fwRTier;
                damageFrontWingRight.color = EvaluateDamageColor(fwRTier);
            }

            int rwTier = QuantizeDamageTier(d.RearWing01);
            if (damageRearWing != null && rwTier != lastDmgRwState)
            {
                lastDmgRwState = rwTier;
                damageRearWing.color = EvaluateDamageColor(rwTier);
            }

            int flTier = QuantizeDamageTier(d.FloorPlank01);
            if (damageFloorPlank != null && flTier != lastDmgFloorState)
            {
                lastDmgFloorState = flTier;
                damageFloorPlank.color = EvaluateDamageColor(flTier);
            }

            bool pulseOn = Mathf.Sin(Time.unscaledTime * 11f) > 0f;
            for (int i = 0; i < 4; i++)
            {
                int sTier = QuantizeDamageTier(d.SuspensionDamage01[i]);
                if (damageSuspImages[i] != null && sTier != lastDmgSuspState[i])
                {
                    lastDmgSuspState[i] = sTier;
                    damageSuspImages[i].color = EvaluateDamageColor(sTier);
                }

                bool punctured = d.TyrePuncture01[i] > 0.15f;
                int wKey = punctured ? (pulseOn ? 11 : 10) : sTier;
                if (damageWheelImages[i] != null && wKey != lastDmgWheelState[i])
                {
                    lastDmgWheelState[i] = wKey;
                    if (punctured)
                        damageWheelImages[i].color = pulseOn ? CmrtHudTheme.Red : new Color(0.45f, 0.08f, 0.08f, 0.9f);
                    else
                        damageWheelImages[i].color = sTier == 0 ? DmgWheelClean : EvaluateDamageColor(sTier);
                }
            }
        }

        private static void StretchFull(RectTransform rt)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
        }

        private static void PlaceTopLeft(RectTransform rt, float x, float y, float w, float h)
        {
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 1f);
            rt.sizeDelta = new Vector2(w, h);
            rt.anchoredPosition = new Vector2(x, y);
        }

        private static Text CreateCrispText(
            string name, Transform parent, string content, Font font, int size, TextAnchor align, Color color,
            float x, float y, float w, float h)
        {
            RectTransform rt = CreateRect(name, parent);
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 1f);
            rt.sizeDelta = new Vector2(w * 2f, h * 2f);
            rt.anchoredPosition = new Vector2(x, y);
            rt.localScale = new Vector3(0.5f, 0.5f, 1f);

            Text t = rt.gameObject.AddComponent<Text>();
            t.text = content;
            t.font = font;
            t.fontSize = size * 2;
            t.alignment = align;
            t.color = color;
            t.horizontalOverflow = HorizontalWrapMode.Overflow;
            t.verticalOverflow = VerticalWrapMode.Overflow;
            t.raycastTarget = false;
            return t;
        }

        private static Text CreateCrispCenteredText(
            string name, Transform parent, string content, Font font, int size, Color color,
            float cx, float cy, float w, float h)
        {
            RectTransform rt = CreateRect(name, parent);
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.sizeDelta = new Vector2(w * 2f, h * 2f);
            rt.anchoredPosition = new Vector2(cx, cy);
            rt.localScale = new Vector3(0.5f, 0.5f, 1f);

            Text t = rt.gameObject.AddComponent<Text>();
            t.text = content;
            t.font = font;
            t.fontSize = size * 2;
            t.alignment = TextAnchor.MiddleCenter;
            t.color = color;
            t.horizontalOverflow = HorizontalWrapMode.Overflow;
            t.verticalOverflow = VerticalWrapMode.Overflow;
            t.raycastTarget = false;
            return t;
        }

        private static Text CreateCrispStretchText(
            string name, Transform parent, string content, Font font, int size, TextAnchor align, Color color)
        {
            RectTransform rt = CreateRect(name, parent);
            rt.anchorMin = new Vector2(-0.5f, -0.5f);
            rt.anchorMax = new Vector2(1.5f, 1.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
            rt.localScale = new Vector3(0.5f, 0.5f, 1f);

            Text t = rt.gameObject.AddComponent<Text>();
            t.text = content;
            t.font = font;
            t.fontSize = size * 2;
            t.alignment = align;
            t.color = color;
            t.horizontalOverflow = HorizontalWrapMode.Overflow;
            t.verticalOverflow = VerticalWrapMode.Overflow;
            t.raycastTarget = false;
            return t;
        }
    }
}
