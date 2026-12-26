using System;
using System.Collections.Generic;
using UnityEngine;
using Aether.Hud;
using Aether.Pipeline;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem.UI;
#endif

namespace Aether.Driving
{
    /// <summary>
    /// Authentic Open-Source Assetto Corsa Content Manager (gro-ove/actools / FirstFloor.ModernUI) + rFactor Sim Main Menu.
    /// Features:
    /// - FirstFloor.ModernUI top-right micro-navigation (DRIVE, LAP TIMES, SETUP, SETTINGS) + lowercase page title.
    /// - Real expandable, scrollable listed dragdowns (ScrollRect) for both Cars and Tracks that scale to 50+ entries.
    /// - Deep 3-column Quick Drive workspace: Car/Track + map.png outline, Conditions (Weather, Track Surface Grip,
    ///   Temps, Compound, Blankets/Aero), and Realism/Quick Tune (Assists, ERS, Fuel, Brake Bias, Tilt).
    /// - Dedicated Lap Times leaderboard tab + Save Preset + classic Go! launch bar.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class W17MainMenuController : MonoBehaviour
    {
        [Serializable]
        public struct TrackListEntry
        {
            public string displayName;
            public string sceneName;
            public string country;
            public string circuitLength;
            public string cornersLabel;
            public string mapResourcePath;
            public string outlineResourcePath;
            public string previewResourcePath;
        }

        [Serializable]
        public struct CarListEntry
        {
            public string carId;
            public string carClass;
            public string displayName;
            public string powerWeightSpec;
            public string drivetrainSpec;
            public string previewResourcePath;
            public string badgeResourcePath;
        }

        [Header("Expandable Track & Car Catalogs (Auto-populated if empty)")]
        [SerializeField] private List<TrackListEntry> trackEntries = new List<TrackListEntry>();
        [SerializeField] private List<CarListEntry> carEntries = new List<CarListEntry>();

        // Authentic FirstFloor.ModernUI / Content Manager Dark Theme Tokens
        private static readonly Color ColWindow   = new Color(0.098f, 0.098f, 0.106f, 1.00f); // #19191B
        private static readonly Color ColSurface  = new Color(0.118f, 0.118f, 0.126f, 1.00f); // #1E1E20
        private static readonly Color ColControl  = new Color(0.153f, 0.157f, 0.169f, 1.00f); // #27282B
        private static readonly Color ColPopupBg  = new Color(0.130f, 0.133f, 0.145f, 0.99f); // #212225
        private static readonly Color ColRowHover = new Color(0.200f, 0.205f, 0.220f, 1.00f); // #333438
        private static readonly Color ColDivider  = new Color(1.00f, 1.00f, 1.00f, 0.085f);
        private static readonly Color ColAccent   = new Color(0.808f, 0.145f, 0.118f, 1.00f); // #CE251E (CM/rF2 Red)
        private static readonly Color ColText     = new Color(0.925f, 0.929f, 0.941f, 1.00f);
        private static readonly Color ColMuted    = new Color(0.600f, 0.612f, 0.635f, 1.00f);
        private static readonly Color ColDim      = new Color(0.430f, 0.442f, 0.465f, 1.00f);

        private static readonly string[] SurfaceNames = { "Optimum (100%)", "Fast (98%)", "Green (95%)", "Dusty (92%)" };
        private static readonly float[] SurfaceGrips  = { 1.00f, 0.98f, 0.95f, 0.92f };

        private W17GameSessionManager session;
        private Font boldFont;
        private Font mediumFont;

        private readonly GameObject[] pages = new GameObject[4];
        private readonly Text[] topNavTexts = new Text[4];
        private readonly Image[] topNavLines = new Image[4];


        private Text pageTitleText;
        private Text carDropLabel;
        private Text carSpecBlock;
        private Image trackPreviewImage;
        private Image carPreviewImage;
        private Image carBadgeImage;
        private Text trackDropLabel;
        private Text trackSpecBlock;
        private GameObject carDropdownDrawer;
        private GameObject trackDropdownDrawer;

        private Text weatherValText;
        private Text surfaceValText;
        private Text tempReadoutText;
        private Text tyreValText;
        private Text handlingValText;
        private Text ersValText;
        private Text blanketsCheckText;
        private Text activeAeroCheckText;
        private Text hapticsCheckText;
        private Text hudStyleValueText;
        private Text graphicsTierValueText;
        private Text footerBreadcrumb;
        private Text saveFeedbackText;
        private int activeCarClassFilter; // 0 = ALL, 1 = FORMULA 2026, 2 = FIA GT3
        private readonly Image[] classTabBgs = new Image[3];
        private readonly Text[] classTabTexts = new Text[3];
        private Transform carDrawerContent;

        private int surfacePresetIdx;
        private readonly List<Action> sliderRefreshers = new List<Action>();

        private void Start()
        {
            Time.timeScale = 1f;
            AudioListener.pause = false;
            EnsureEventSystem();
            session = W17GameSessionManager.EnsureInstance();

            boldFont = CmrtHudTheme.ArchivoBoldFont;
            mediumFont = CmrtHudTheme.ArchivoMediumFont;

            PopulateCatalogsIfNeeded();
            if (string.IsNullOrEmpty(session.selectedTrackSceneName) && trackEntries.Count > 0)
                session.selectedTrackSceneName = trackEntries[0].sceneName;
            if (string.IsNullOrEmpty(session.selectedCarId) && carEntries.Count > 0)
                session.selectedCarId = carEntries[0].carId;

            surfacePresetIdx = FindClosestSurfaceIdx(session.activeSetup.trackSurfaceGrip);

            BuildContentManagerUi();
            SelectPage(0);
            RefreshAllStates();
        }

        private void PopulateCatalogsIfNeeded()
        {
            AetherContentRegistry reg = AetherContentRegistry.LoadRuntime();
            if (reg != null)
            {
                if (reg.cars != null)
                {
                    for (int i = 0; i < reg.cars.Count; i++)
                    {
                        AetherRegisteredCar rc = reg.cars[i];
                        if (rc == null || string.IsNullOrEmpty(rc.carId)) continue;
                        if (carEntries.Exists(c => string.Equals(c.carId, rc.carId, StringComparison.OrdinalIgnoreCase))) continue;
                        carEntries.Add(new CarListEntry
                        {
                            carId = rc.carId,
                            carClass = string.IsNullOrEmpty(rc.carClass) ? "F1 2026" : rc.carClass,
                            displayName = string.IsNullOrEmpty(rc.displayName) ? rc.carId : rc.displayName,
                            powerWeightSpec = rc.powerWeightSpec,
                            drivetrainSpec = rc.drivetrainSpec,
                            previewResourcePath = rc.previewResourcePath,
                            badgeResourcePath = rc.badgeResourcePath
                        });
                    }
                }
                if (reg.tracks != null)
                {
                    for (int i = 0; i < reg.tracks.Count; i++)
                    {
                        AetherRegisteredTrack rt = reg.tracks[i];
                        if (rt == null || string.IsNullOrEmpty(rt.sceneName)) continue;
                        if (trackEntries.Exists(t => string.Equals(t.sceneName, rt.sceneName, StringComparison.OrdinalIgnoreCase))) continue;
                        trackEntries.Add(new TrackListEntry
                        {
                            displayName = string.IsNullOrEmpty(rt.displayName) ? rt.sceneName : rt.displayName,
                            sceneName = rt.sceneName,
                            country = rt.country,
                            circuitLength = rt.circuitLength,
                            cornersLabel = rt.cornersLabel,
                            mapResourcePath = rt.mapResourcePath,
                            outlineResourcePath = rt.outlineResourcePath,
                            previewResourcePath = rt.previewResourcePath
                        });
                    }
                }
            }

            if (carEntries.Count == 0)
            {
                carEntries.Add(new CarListEntry
                {
                    carId = "w17_2026",
                    carClass = "FORMULA 2026",
                    displayName = "Mercedes-AMG F1 W17",
                    powerWeightSpec = "768 kg  •  405 kW ICE + 350 kW MGU-K  •  1.02 kg/kW",
                    drivetrainSpec = "RWD  •  8-Speed Seamless (14 ms)  •  Active Aero Z/X"
                });
                carEntries.Add(new CarListEntry
                {
                    carId = "gt3_mid_2026",
                    carClass = "FIA GT3",
                    displayName = "FIA GT3 Mid-Engine Spec",
                    powerWeightSpec = "1,295 kg  •  432 kW (580 HP) BoP ICE  •  2.99 kg/kW",
                    drivetrainSpec = "RWD  •  6-Speed Seq (52 ms)  •  Pirelli P Zero DHE  •  Bosch ABS"
                });
            }

            if (trackEntries.Count == 0)
            {
                int count = SceneManager.sceneCountInBuildSettings;
                for (int i = 0; i < count; i++)
                {
                    string path = SceneUtility.GetScenePathByBuildIndex(i);
                    string name = System.IO.Path.GetFileNameWithoutExtension(path);
                    if (string.IsNullOrEmpty(name)) continue;
                    if (string.Equals(name, session.mainMenuSceneName, StringComparison.OrdinalIgnoreCase)) continue;
                    bool isNurb = name.ToLowerInvariant().Contains("nurb");
                    trackEntries.Add(new TrackListEntry
                    {
                        displayName = isNurb ? "Nürburgring Combined" : name.Replace("_", " "),
                        sceneName = name,
                        country = isNurb ? "Germany" : "Circuit",
                        circuitLength = isNurb ? "25.378 km" : "Custom",
                        cornersLabel = isNurb ? "Nordschleife + GP" : "Track"
                    });
                }

                if (trackEntries.Count == 0)
                {
                    trackEntries.Add(new TrackListEntry
                    {
                        displayName = "Nürburgring Combined",
                        sceneName = "SampleScene",
                        country = "Germany",
                        circuitLength = "25.378 km",
                        cornersLabel = "Nordschleife + GP"
                    });
                }
            }
        }

        private void BuildContentManagerUi()
        {
            GameObject canvasGo = new GameObject("W17_ContentManagerCanvas");
            Canvas canvas = canvasGo.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 50;

            CanvasScaler scaler = canvasGo.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;
            canvasGo.AddComponent<GraphicRaycaster>();

            GameObject bg = CreateBox(canvasGo.transform, "WindowBg", Vector2.zero, Vector2.one, ColWindow);
            GameObject root = CreateBox(bg.transform, "Window", Vector2.zero, Vector2.one, Color.clear);
            RectTransform rootRt = root.GetComponent<RectTransform>();
            Rect sa = Screen.safeArea;
            float sw = Mathf.Max(1f, Screen.width);
            float sh = Mathf.Max(1f, Screen.height);
            rootRt.anchorMin = new Vector2(sa.x / sw, sa.y / sh);
            rootRt.anchorMax = new Vector2((sa.x + sa.width) / sw, (sa.y + sa.height) / sh);

            // 1. FIRSTFLOOR.MODERNUI HEADER (Top-right micro-nav + lowercase title + sub-mode links)
            GameObject header = CreateBox(root.transform, "ModernHeader", new Vector2(0f, 0.875f), new Vector2(1f, 1f), ColWindow);
            CreateHairline(header.transform, false, 0f, ColDivider);

            // Top-left subtle app signature
            CreateText(header.transform, "Brand", "AETHER ENGINE v3.2  //  FORMULA 2026 & FIA GT3 SIMULATOR", boldFont, 12, ColDim, TextAnchor.MiddleLeft,
                new Vector2(0.025f, 0.72f), new Vector2(0.35f, 0.96f));

            // Top-right ModernUI uppercase global nav
            string[] topNavs = { "DRIVE", "LAP TIMES", "CAR SETUP", "SETTINGS" };
            for (int i = 0; i < 4; i++)
            {
                int idx = i;
                float x0 = 0.59f + i * 0.098f;
                GameObject nGo = CreateBox(header.transform, $"TopNav_{i}", new Vector2(x0, 0.64f), new Vector2(x0 + 0.092f, 0.96f), Color.clear);
                Button b = nGo.AddComponent<Button>();
                b.transition = Selectable.Transition.None;
                b.onClick.AddListener(() => SelectPage(idx));
                topNavTexts[i] = CreateText(nGo.transform, "T", topNavs[i], boldFont, 13, ColMuted, TextAnchor.MiddleCenter, Vector2.zero, Vector2.one);
                topNavLines[i] = CreateBox(nGo.transform, "UL", new Vector2(0.12f, 0f), new Vector2(0.88f, 0.08f), ColAccent).GetComponent<Image>();
            }

            // Large lowercase ModernUI page heading ("drive", "lap times", "car setup", "settings")
            pageTitleText = CreateText(header.transform, "PageTitle", "drive", mediumFont, 38, ColText, TextAnchor.MiddleLeft,
                new Vector2(0.025f, 0.10f), new Vector2(0.32f, 0.70f));

            // Quick Session Preset links inline next to page title (exact CM QuickDrive sub-strip)
            CreateHeaderPresetLink(header.transform, "QUICK HOTLAP", 0.34f, () =>
            {
                session.selectedWeather = TrackWeatherPreset.Dry;
                session.activeSetup.compound = PirelliCompound2026.C5Soft;
                session.activeSetup.fuelKg = 15f;
                session.activeSetup.ersMode = ErsDeployMode.Quali;
                SelectPage(0); RefreshAllStates();
            });
            CreateHeaderPresetLink(header.transform, "RACE STINT", 0.45f, () =>
            {
                session.selectedWeather = TrackWeatherPreset.Dry;
                session.activeSetup.compound = PirelliCompound2026.C3Medium;
                session.activeSetup.fuelKg = 55f;
                session.activeSetup.ersMode = ErsDeployMode.Balanced;
                SelectPage(0); RefreshAllStates();
            });
            CreateHeaderPresetLink(header.transform, "WET PRACTICE", 0.55f, () =>
            {
                session.selectedWeather = TrackWeatherPreset.HeavyRainStorm;
                session.activeSetup.compound = PirelliCompound2026.FullWet;
                session.activeSetup.fuelKg = 45f;
                session.activeSetup.ersMode = ErsDeployMode.Balanced;
                SelectPage(0); RefreshAllStates();
            });

            // 2. WORKSPACE BODY
            GameObject body = CreateBox(root.transform, "Body", new Vector2(0.025f, 0.095f), new Vector2(0.975f, 0.858f), ColSurface);

            pages[0] = BuildQuickDrivePage(body.transform);
            pages[1] = BuildLapTimesPage(body.transform);
            pages[2] = BuildCarSetupPage(body.transform);
            pages[3] = BuildSettingsPage(body.transform);

            // 3. BOTTOM ACTION BAR (Content Manager status breadcrumb + Save Preset + Go!)
            GameObject footer = CreateBox(root.transform, "Footer", new Vector2(0f, 0f), new Vector2(1f, 0.082f), ColWindow);
            CreateHairline(footer.transform, false, 1f, ColDivider);

            footerBreadcrumb = CreateText(footer.transform, "Breadcrumb", "", mediumFont, 14, ColMuted, TextAnchor.MiddleLeft,
                new Vector2(0.025f, 0f), new Vector2(0.68f, 1f));

            saveFeedbackText = CreateText(footer.transform, "SaveFeedback", "", mediumFont, 13, ColAccent, TextAnchor.MiddleRight,
                new Vector2(0.64f, 0f), new Vector2(0.75f, 1f));

            CreateFlatButton(footer.transform, "SaveBtn", "Save preset", mediumFont, 15, ColControl, ColText,
                new Vector2(0.76f, 0.20f), new Vector2(0.855f, 0.80f), () =>
                {
                    session.SaveToPrefs();
                    if (saveFeedbackText != null) saveFeedbackText.text = "Saved";
                }, out _, out _);

            CreateFlatButton(footer.transform, "GoBtn", "Go!", boldFont, 21, ColAccent, Color.white,
                new Vector2(0.868f, 0.16f), new Vector2(0.975f, 0.84f), () =>
                {
                    CloseAllDrawers();
                    session.LaunchTrackScene(session.selectedTrackSceneName);
                }, out _, out _);
        }

        private GameObject BuildQuickDrivePage(Transform parent)
        {
            GameObject page = CreateBox(parent, "Page_Drive", new Vector2(0.02f, 0.03f), new Vector2(0.98f, 0.97f), Color.clear);

            // === LEFT COLUMN (31%): Class-Separated Car & Track Listed Dragdowns + map.png ===
            CreateText(page.transform, "CarLbl", "Car", boldFont, 14, ColMuted, TextAnchor.MiddleLeft, new Vector2(0f, 0.935f), new Vector2(0.065f, 0.995f));
            string[] clsLabels = { "ALL", "F1 2026", "FIA GT3" };
            for (int ci = 0; ci < 3; ci++)
            {
                int cIdx = ci;
                float cx0 = 0.068f + ci * 0.079f;
                GameObject tb = CreateBox(page.transform, $"ClsTab_{ci}", new Vector2(cx0, 0.938f), new Vector2(cx0 + 0.076f, 0.992f), ColControl);
                classTabBgs[ci] = tb.GetComponent<Image>();
                Button tBtn = tb.AddComponent<Button>();
                tBtn.targetGraphic = classTabBgs[ci];
                tBtn.onClick.AddListener(() => SelectCarClassFilter(cIdx));
                classTabTexts[ci] = CreateText(tb.transform, "T", clsLabels[ci], boldFont, 11, ColMuted, TextAnchor.MiddleCenter, Vector2.zero, Vector2.one);
            }
            CreateDragdownTrigger(page.transform, "CarDropTrigger", new Vector2(0f, 0.835f), new Vector2(0.305f, 0.925f), () =>
            {
                bool open = carDropdownDrawer != null && !carDropdownDrawer.activeSelf;
                CloseAllDrawers();
                if (carDropdownDrawer != null) carDropdownDrawer.SetActive(open);
            }, out carDropLabel);

            carSpecBlock = CreateText(page.transform, "CarSpecs", "", mediumFont, 13, ColMuted, TextAnchor.UpperLeft,
                new Vector2(0.005f, 0.72f), new Vector2(0.305f, 0.822f));

            CreateHairline(page.transform, false, 0.70f, ColDivider);

            CreateText(page.transform, "TrkLbl", "Track", boldFont, 14, ColMuted, TextAnchor.MiddleLeft, new Vector2(0f, 0.635f), new Vector2(0.30f, 0.69f));
            CreateDragdownTrigger(page.transform, "TrackDropTrigger", new Vector2(0f, 0.54f), new Vector2(0.305f, 0.63f), () =>
            {
                bool open = trackDropdownDrawer != null && !trackDropdownDrawer.activeSelf;
                CloseAllDrawers();
                if (trackDropdownDrawer != null) trackDropdownDrawer.SetActive(open);
            }, out trackDropLabel);

            trackSpecBlock = CreateText(page.transform, "TrackSpecs", "", mediumFont, 13, ColMuted, TextAnchor.UpperLeft,
                new Vector2(0.005f, 0.43f), new Vector2(0.305f, 0.525f));

            // Dynamic per-car AC skins/*/preview.jpg + ui/badge.png (tucked right of car specs when available)
            GameObject carPrevGo = CreateBox(page.transform, "CarPreview", new Vector2(0.205f, 0.715f), new Vector2(0.305f, 0.822f), Color.white);
            carPreviewImage = carPrevGo.GetComponent<Image>();
            carPreviewImage.preserveAspect = true;
            carPreviewImage.raycastTarget = false;
            carPreviewImage.enabled = false;

            GameObject carBadgeGo = CreateBox(page.transform, "CarBadge", new Vector2(0.275f, 0.785f), new Vector2(0.305f, 0.822f), Color.white);
            carBadgeImage = carBadgeGo.GetComponent<Image>();
            carBadgeImage.preserveAspect = true;
            carBadgeImage.raycastTarget = false;
            carBadgeImage.enabled = false;

            // Dynamic per-track AC map.png (background-less outline / preview) in bottom-left under Track specs
            GameObject mapGo = CreateBox(page.transform, "TrackOutline", new Vector2(0.02f, 0.02f), new Vector2(0.285f, 0.42f), new Color(1f, 1f, 1f, 0.94f));
            trackPreviewImage = mapGo.GetComponent<Image>();
            trackPreviewImage.sprite = LoadSprite("CMRT/track_map");
            trackPreviewImage.preserveAspect = true;
            trackPreviewImage.raycastTarget = false;
            trackPreviewImage.enabled = trackPreviewImage.sprite != null;

            CreateHairline(page.transform, true, 0.325f, ColDivider);

            // === CENTER COLUMN (33%): Content Manager Conditions & Surface ===
            CreateText(page.transform, "CondHdr", "Conditions & Track", boldFont, 15, ColText, TextAnchor.MiddleLeft,
                new Vector2(0.345f, 0.92f), new Vector2(0.655f, 0.99f));

            AddCmDropdownRow(page.transform, "Weather", 0.345f, 0.655f, 0.80f, 0.89f, () =>
            {
                session.selectedWeather = (TrackWeatherPreset)(((int)session.selectedWeather + 1) % 3);
                if (session.selectedWeather == TrackWeatherPreset.DampLightRain) session.activeSetup.compound = PirelliCompound2026.Intermediate;
                else if (session.selectedWeather == TrackWeatherPreset.HeavyRainStorm) session.activeSetup.compound = PirelliCompound2026.FullWet;
                else if (session.activeSetup.compound == PirelliCompound2026.Intermediate || session.activeSetup.compound == PirelliCompound2026.FullWet)
                    session.activeSetup.compound = PirelliCompound2026.C3Medium;
                RefreshAllStates();
            }, out weatherValText);

            AddCmDropdownRow(page.transform, "Track surface", 0.345f, 0.655f, 0.69f, 0.78f, () =>
            {
                surfacePresetIdx = (surfacePresetIdx + 1) % SurfaceNames.Length;
                session.activeSetup.trackSurfaceGrip = SurfaceGrips[surfacePresetIdx];
                RefreshAllStates();
            }, out surfaceValText);

            tempReadoutText = CreateText(page.transform, "Temps", "", mediumFont, 14, ColMuted, TextAnchor.MiddleLeft,
                new Vector2(0.345f, 0.59f), new Vector2(0.655f, 0.665f));

            AddCmDropdownRow(page.transform, "Tyre compound", 0.345f, 0.655f, 0.47f, 0.56f, () =>
            {
                session.activeSetup.compound = (PirelliCompound2026)(((int)session.activeSetup.compound + 1) % 7);
                RefreshAllStates();
            }, out tyreValText);

            AddCmCheckbox(page.transform, "Tyre blankets (82 °C)", 0.345f, 0.655f, 0.36f, 0.43f, () =>
            {
                session.activeSetup.tyreBlankets = !session.activeSetup.tyreBlankets;
                RefreshAllStates();
            }, out blanketsCheckText);

            AddCmCheckbox(page.transform, "Auto active aero (X-Mode)", 0.345f, 0.655f, 0.28f, 0.35f, () =>
            {
                session.activeSetup.autoActiveAero = !session.activeSetup.autoActiveAero;
                RefreshAllStates();
            }, out activeAeroCheckText);

            CreateText(page.transform, "CondNote",
                "Track surface grip scales live tarmac friction.\nWet weather activates spatial puddles, aquaplaning,\n4-wheel spray, and FIA 4 Hz rain light.",
                mediumFont, 13, ColDim, TextAnchor.UpperLeft,
                new Vector2(0.345f, 0.04f), new Vector2(0.655f, 0.24f));

            CreateHairline(page.transform, true, 0.675f, ColDivider);

            // === RIGHT COLUMN (31%): Realism, Aids & Quick Tune ===
            CreateText(page.transform, "RealHdr", "Realism & Quick Tune", boldFont, 15, ColText, TextAnchor.MiddleLeft,
                new Vector2(0.695f, 0.92f), new Vector2(1.0f, 0.99f));

            AddCmDropdownRow(page.transform, "Driving aids", 0.695f, 1.0f, 0.80f, 0.89f, () =>
            {
                ApplyHandlingTier((HandlingPresetTier)(((int)session.activeSetup.handlingTier + 1) % 3));
                RefreshAllStates();
            }, out handlingValText);

            AddCmDropdownRow(page.transform, "ERS strategy", 0.695f, 1.0f, 0.69f, 0.78f, () =>
            {
                session.activeSetup.ersMode = (ErsDeployMode)(((int)session.activeSetup.ersMode + 1) % 5);
                RefreshAllStates();
            }, out ersValText);

            AddCmThinSlider(page.transform, "Fuel load", 10f, 110f, () => session.activeSetup.fuelKg,
                v => $"{v:F0} kg", v => { session.activeSetup.fuelKg = v; RefreshFooter(); }, 0.695f, 1.0f, 0.56f);
            AddCmThinSlider(page.transform, "Brake bias (front)", 48f, 62f, () => session.activeSetup.brakeBiasFrontPercent,
                v => $"{v:F1}%", v => { session.activeSetup.brakeBiasFrontPercent = v; }, 0.695f, 1.0f, 0.43f);
            AddCmThinSlider(page.transform, "Tilt sensitivity", 0.6f, 1.6f, () => session.activeSetup.tiltSensitivity,
                v => $"{v:F2}x", v => { session.activeSetup.tiltSensitivity = v; }, 0.695f, 1.0f, 0.30f);

            CreateText(page.transform, "RightFoot",
                "Press E / Boost Button in-race to cycle ERS.\nPress R to toggle Dry / Damp / Heavy Rain live.\nPress Esc / Pause for 5-tab AC Pit Garage.",
                mediumFont, 13, ColDim, TextAnchor.UpperLeft,
                new Vector2(0.695f, 0.04f), new Vector2(1.0f, 0.22f));

            // === EXPANDABLE SCROLLABLE DRAGDOWN DRAWERS (Rendered last so they float cleanly on top!) ===
            carDropdownDrawer = BuildScrollableCarDrawer(page.transform);
            trackDropdownDrawer = BuildScrollableTrackDrawer(page.transform);
            CloseAllDrawers();

            return page;
        }

        private GameObject BuildScrollableCarDrawer(Transform parent)
        {
            GameObject drawer = CreateScrollDrawerFrame(parent, "CarDropdownDrawer", new Vector2(0f, 0.28f), new Vector2(0.305f, 0.832f), out carDrawerContent);
            RebuildCarDrawerRows();
            return drawer;
        }

        private void SelectCarClassFilter(int filterIdx)
        {
            activeCarClassFilter = Mathf.Clamp(filterIdx, 0, 2);
            RebuildCarDrawerRows();
            bool currentMatches = false;
            int firstMatchingIdx = -1;
            for (int i = 0; i < carEntries.Count; i++)
            {
                if (!MatchesClassFilter(carEntries[i].carClass, activeCarClassFilter)) continue;
                if (firstMatchingIdx < 0) firstMatchingIdx = i;
                if (string.Equals(carEntries[i].carId, session.selectedCarId, StringComparison.OrdinalIgnoreCase))
                    currentMatches = true;
            }
            if (!currentMatches && firstMatchingIdx >= 0)
                session.selectedCarId = carEntries[firstMatchingIdx].carId;
            RefreshAllStates();
        }

        private static bool MatchesClassFilter(string carClass, int filterIdx)
        {
            if (filterIdx == 0) return true;
            string u = (carClass ?? string.Empty).ToUpperInvariant();
            bool isGt3 = u.Contains("GT3");
            return filterIdx == 2 ? isGt3 : !isGt3;
        }

        private void RebuildCarDrawerRows()
        {
            if (carDrawerContent == null) return;
            for (int i = carDrawerContent.childCount - 1; i >= 0; i--)
                Destroy(carDrawerContent.GetChild(i).gameObject);

            for (int i = 0; i < carEntries.Count; i++)
            {
                if (!MatchesClassFilter(carEntries[i].carClass, activeCarClassFilter)) continue;
                int idx = i;
                CarListEntry ce = carEntries[i];
                GameObject row = CreateDrawerRow(carDrawerContent, $"CarOpt_{i}", 58f, () =>
                {
                    session.selectedCarId = carEntries[idx].carId;
                    CloseAllDrawers();
                    RefreshAllStates();
                });
                CreateText(row.transform, "Cls", ce.carClass, boldFont, 11, ColAccent, TextAnchor.MiddleLeft, new Vector2(0.04f, 0.62f), new Vector2(0.96f, 0.94f));
                CreateText(row.transform, "Nm", ce.displayName, boldFont, 16, ColText, TextAnchor.MiddleLeft, new Vector2(0.04f, 0.14f), new Vector2(0.96f, 0.64f));
            }
        }

        private GameObject BuildScrollableTrackDrawer(Transform parent)
        {
            GameObject drawer = CreateScrollDrawerFrame(parent, "TrackDropdownDrawer", new Vector2(0f, 0.04f), new Vector2(0.305f, 0.537f), out Transform content);
            for (int i = 0; i < trackEntries.Count; i++)
            {
                int idx = i;
                TrackListEntry te = trackEntries[i];
                GameObject row = CreateDrawerRow(content, $"TrkOpt_{i}", 58f, () =>
                {
                    session.selectedTrackSceneName = trackEntries[idx].sceneName;
                    CloseAllDrawers();
                    RefreshAllStates();
                });
                CreateText(row.transform, "Nm", te.displayName, boldFont, 16, ColText, TextAnchor.MiddleLeft, new Vector2(0.04f, 0.44f), new Vector2(0.72f, 0.92f));
                CreateText(row.transform, "Sub", $"{te.country}  •  {te.circuitLength}", mediumFont, 12, ColMuted, TextAnchor.MiddleLeft, new Vector2(0.04f, 0.08f), new Vector2(0.72f, 0.46f));
                float pb = LapTimer.GetSavedBestLapForScene(te.sceneName);
                CreateText(row.transform, "PB", pb > 0f ? LapTimer.FormatTime(pb) : "--:--.---", boldFont, 12, ColMuted, TextAnchor.MiddleRight, new Vector2(0.70f, 0f), new Vector2(0.96f, 1f));
            }
            return drawer;
        }

        private GameObject BuildLapTimesPage(Transform parent)
        {
            GameObject page = CreateBox(parent, "Page_LapTimes", new Vector2(0.025f, 0.04f), new Vector2(0.975f, 0.96f), Color.clear);
            CreateText(page.transform, "Hdr", "FIA Valid Personal Bests (4-Wheel Track Limits Enforced)", boldFont, 18, ColText, TextAnchor.MiddleLeft,
                new Vector2(0f, 0.91f), new Vector2(0.80f, 0.99f));
            CreateHairline(page.transform, false, 0.90f, ColDivider);

            GameObject listFrame = CreateScrollDrawerFrame(page.transform, "LapTimesScroll", new Vector2(0f, 0.02f), new Vector2(1f, 0.89f), out Transform content);
            Image listBg = listFrame.GetComponent<Image>();
            if (listBg != null) listBg.color = Color.clear;

            for (int i = 0; i < trackEntries.Count; i++)
            {
                int idx = i;
                TrackListEntry te = trackEntries[i];
                GameObject row = CreateDrawerRow(content, $"PbRow_{i}", 68f, () => session.LaunchTrackScene(trackEntries[idx].sceneName));
                CreateText(row.transform, "T", te.displayName, boldFont, 18, ColText, TextAnchor.MiddleLeft, new Vector2(0.02f, 0f), new Vector2(0.36f, 1f));
                CreateText(row.transform, "L", $"{te.country}  •  {te.circuitLength}", mediumFont, 15, ColMuted, TextAnchor.MiddleLeft, new Vector2(0.36f, 0f), new Vector2(0.62f, 1f));
                float pb = LapTimer.GetSavedBestLapForScene(te.sceneName);
                CreateText(row.transform, "PB", pb > 0f ? LapTimer.FormatTime(pb) : "No valid lap", boldFont, 18, pb > 0f ? ColText : ColDim, TextAnchor.MiddleRight, new Vector2(0.62f, 0f), new Vector2(0.84f, 1f));
                CreateFlatButton(row.transform, "Go", "Drive", boldFont, 16, ColAccent, Color.white,
                    new Vector2(0.87f, 0.16f), new Vector2(0.98f, 0.84f), () => session.LaunchTrackScene(trackEntries[idx].sceneName), out _, out _);
            }
            return page;
        }

        private GameObject BuildCarSetupPage(Transform parent)
        {
            GameObject page = CreateBox(parent, "Page_Setup", new Vector2(0.025f, 0.04f), new Vector2(0.975f, 0.96f), Color.clear);
            CreateText(page.transform, "Hdr", "W17 2026 Car Setup  (1:1 AC data.acd baseline)", boldFont, 18, ColText, TextAnchor.MiddleLeft,
                new Vector2(0f, 0.91f), new Vector2(0.75f, 0.99f));
            CreateFlatButton(page.transform, "Reset", "Reset stock", mediumFont, 15, ColControl, ColText,
                new Vector2(0.86f, 0.915f), new Vector2(1f, 0.985f), () => { session.ResetSetupToStock(); RefreshAllStates(); }, out _, out _);
            CreateHairline(page.transform, false, 0.90f, ColDivider);

            AddCmThinSlider(page.transform, "Front wing (Z-Mode ClA)", 0.85f, 1.38f, () => session.activeSetup.frontWingClA,
                v => $"{v:F2}", v => session.activeSetup.frontWingClA = v, 0f, 0.46f, 0.78f);
            AddCmThinSlider(page.transform, "Rear wing (Z-Mode ClA)", 0.72f, 1.55f, () => session.activeSetup.rearWingClA,
                v => $"{v:F2}", v => session.activeSetup.rearWingClA = v, 0f, 0.46f, 0.63f);
            AddCmThinSlider(page.transform, "Brake bias (front %)", 48f, 62f, () => session.activeSetup.brakeBiasFrontPercent,
                v => $"{v:F1}%", v => session.activeSetup.brakeBiasFrontPercent = v, 0f, 0.46f, 0.48f);
            AddCmThinSlider(page.transform, "Fuel load (kg)", 10f, 110f, () => session.activeSetup.fuelKg,
                v => $"{v:F0} kg", v => { session.activeSetup.fuelKg = v; RefreshFooter(); }, 0f, 0.46f, 0.33f);

            AddCmThinSlider(page.transform, "E-Diff power lock", 10f, 85f, () => session.activeSetup.diffPowerLock * 100f,
                v => $"{v:F0}%", v => session.activeSetup.diffPowerLock = v / 100f, 0.52f, 1f, 0.78f);
            AddCmThinSlider(page.transform, "Front anti-roll bar", 20f, 95f, () => session.activeSetup.frontArbNPerM / 1000f,
                v => $"{v:F0} kN/m", v => session.activeSetup.frontArbNPerM = v * 1000f, 0.52f, 1f, 0.63f);
            AddCmThinSlider(page.transform, "Rear anti-roll bar", 10f, 75f, () => session.activeSetup.rearArbNPerM / 1000f,
                v => $"{v:F0} kN/m", v => session.activeSetup.rearArbNPerM = v * 1000f, 0.52f, 1f, 0.48f);
            AddCmThinSlider(page.transform, "Front static camber", -4.2f, -1.5f, () => session.activeSetup.frontCamberDeg,
                v => $"{v:F2}°", v => session.activeSetup.frontCamberDeg = v, 0.52f, 1f, 0.33f);

            return page;
        }

        private GameObject BuildSettingsPage(Transform parent)
        {
            GameObject page = CreateBox(parent, "Page_Settings", new Vector2(0.025f, 0.04f), new Vector2(0.975f, 0.96f), Color.clear);
            CreateText(page.transform, "Hdr", "Controls & Haptics", boldFont, 18, ColText, TextAnchor.MiddleLeft,
                new Vector2(0f, 0.91f), new Vector2(0.48f, 0.99f));
            CreateHairline(page.transform, false, 0.90f, ColDivider);

            AddCmThinSlider(page.transform, "Phone tilt steering sensitivity", 0.6f, 1.6f, () => session.activeSetup.tiltSensitivity,
                v => $"{v:F2}x", v => { session.activeSetup.tiltSensitivity = v; }, 0f, 0.46f, 0.78f);

            AddCmCheckbox(page.transform, "Android linear haptics (shifts, kerbs, lockups)", 0f, 0.46f, 0.62f, 0.70f, () =>
            {
                bool cur = PlayerPrefs.GetInt(W17MobileHapticsController.PrefsKeyHapticsEnabled, 1) != 0;
                PlayerPrefs.SetInt(W17MobileHapticsController.PrefsKeyHapticsEnabled, cur ? 0 : 1);
                PlayerPrefs.Save();
                RefreshAllStates();
            }, out hapticsCheckText);

            CreateText(page.transform, "HudLbl", "Broadcast HUD Style (tap to cycle):", mediumFont, 14, ColMuted, TextAnchor.MiddleLeft,
                new Vector2(0f, 0.49f), new Vector2(0.46f, 0.56f));
            GameObject hudRow = CreateBox(page.transform, "HudStyleBtn", new Vector2(0f, 0.39f), new Vector2(0.46f, 0.48f), ColControl);
            Button hudBtn = hudRow.AddComponent<Button>();
            hudBtn.targetGraphic = hudRow.GetComponent<Image>();
            hudBtn.onClick.AddListener(() =>
            {
                W17HudStyle cur = W17MultiHudManager.GetSavedStyle();
                W17HudStyle nxt = (W17HudStyle)(((int)cur + 1) % ((int)W17HudStyle.Hidden + 1));
                W17MultiHudManager.SaveStylePreference(nxt);
                RefreshAllStates();
            });
            hudStyleValueText = CreateText(hudRow.transform, "HudVal", "CMRT ESSENTIAL", boldFont, 15, ColText, TextAnchor.MiddleCenter,
                Vector2.zero, Vector2.one);

            CreateText(page.transform, "GfxLbl", "Mobile Graphics & FPS Target (Mint-3 Tier):", mediumFont, 14, ColMuted, TextAnchor.MiddleLeft,
                new Vector2(0f, 0.29f), new Vector2(0.46f, 0.36f));
            GameObject gfxRow = CreateBox(page.transform, "GfxTierBtn", new Vector2(0f, 0.19f), new Vector2(0.46f, 0.28f), ColControl);
            Button gfxBtn = gfxRow.AddComponent<Button>();
            gfxBtn.targetGraphic = gfxRow.GetComponent<Image>();
            gfxBtn.onClick.AddListener(() =>
            {
                int cur = PlayerPrefs.GetInt(W17MobilePerformanceManager.PrefsKeyMobileGraphicsTier, 0);
                int nxt = (cur + 1) % 4;
                PlayerPrefs.SetInt(W17MobilePerformanceManager.PrefsKeyMobileGraphicsTier, nxt);
                PlayerPrefs.Save();
                RefreshAllStates();
            });
            graphicsTierValueText = CreateText(gfxRow.transform, "GfxVal", "AUTO (60/90/120 Hz)", boldFont, 15, ColText, TextAnchor.MiddleCenter,
                Vector2.zero, Vector2.one);

            CreateText(page.transform, "KeyHdr", "Keyboard & Touch Reference", boldFont, 16, ColText, TextAnchor.MiddleLeft,
                new Vector2(0.52f, 0.91f), new Vector2(1f, 0.99f));
            CreateText(page.transform, "Keys",
                "• Phone Tilt or A / D:  Steering\n" +
                "• Accelerator / Brake Pedals or W / S:  Throttle & Brakes\n" +
                "• Boost Button or E:  Cycle ERS Strat (Harvest / Balanced / Deploy / Overtake)\n" +
                "• Hold Left Shift:  Temporary Instant Overtake\n" +
                "• R:  Toggle Weather (Dry / Damp / Heavy Rain Storm)\n" +
                "• Pause Button or Esc / P:  Pause & Live 5-Tab Pit Garage\n" +
                "• H:  Cycle Broadcast HUD (CMRT / F1 04-08 / F1 16 / WEC 16 / F1 19-21 / Off)\n" +
                "• F3 / F4:  Sim Telemetry & Frame Pacing Overlay",
                mediumFont, 14, ColMuted, TextAnchor.UpperLeft,
                new Vector2(0.52f, 0.25f), new Vector2(1f, 0.86f));

            return page;
        }

        private void CloseAllDrawers()
        {
            if (carDropdownDrawer != null) carDropdownDrawer.SetActive(false);
            if (trackDropdownDrawer != null) trackDropdownDrawer.SetActive(false);
        }

        private void SelectPage(int idx)
        {
            CloseAllDrawers();
            string[] titles = { "drive", "lap times", "car setup", "settings" };
            if (pageTitleText != null) pageTitleText.text = titles[Mathf.Clamp(idx, 0, titles.Length - 1)];

            for (int i = 0; i < pages.Length; i++)
            {
                if (pages[i] != null) pages[i].SetActive(i == idx);
                if (topNavTexts[i] != null) topNavTexts[i].color = (i == idx) ? ColText : ColMuted;
                if (topNavLines[i] != null) topNavLines[i].enabled = (i == idx);
            }
        }

        private void ApplyHandlingTier(HandlingPresetTier tier)
        {
            session.activeSetup.handlingTier = tier;
            switch (tier)
            {
                case HandlingPresetTier.MobileForgiving:
                    session.activeSetup.tractionControl = TractionControlMode.Medium;
                    session.activeSetup.absEnabled = true;
                    session.activeSetup.yawStabilization = 0.42f;
                    break;
                case HandlingPresetTier.F1GameBalanced:
                    session.activeSetup.tractionControl = TractionControlMode.Medium;
                    session.activeSetup.absEnabled = true;
                    session.activeSetup.yawStabilization = 0.22f;
                    break;
                case HandlingPresetTier.HardcoreSim:
                    session.activeSetup.tractionControl = TractionControlMode.Off;
                    session.activeSetup.absEnabled = false;
                    session.activeSetup.yawStabilization = 0.0f;
                    break;
            }
        }

        private void RefreshAllStates()
        {
            CarListEntry selCar = carEntries.Count > 0 ? carEntries[0] : default;
            for (int i = 0; i < carEntries.Count; i++)
                if (string.Equals(carEntries[i].carId, session.selectedCarId, StringComparison.OrdinalIgnoreCase))
                    selCar = carEntries[i];

            TrackListEntry selTrack = trackEntries.Count > 0 ? trackEntries[0] : default;
            for (int i = 0; i < trackEntries.Count; i++)
                if (string.Equals(trackEntries[i].sceneName, session.selectedTrackSceneName, StringComparison.OrdinalIgnoreCase))
                    selTrack = trackEntries[i];

            if (carDropLabel != null) carDropLabel.text = $"{selCar.displayName}   [{selCar.carClass}]";
            if (carSpecBlock != null) carSpecBlock.text = $"{selCar.powerWeightSpec}\n{selCar.drivetrainSpec}";

            float pb = LapTimer.GetSavedBestLapForScene(selTrack.sceneName);
            string pbStr = pb > 0f ? LapTimer.FormatTime(pb) : "No valid PB";
            if (trackDropLabel != null) trackDropLabel.text = selTrack.displayName;
            if (trackSpecBlock != null) trackSpecBlock.text = $"{selTrack.country}  •  {selTrack.circuitLength}  •  {selTrack.cornersLabel}\nValid PB: {pbStr}";

            if (trackPreviewImage != null)
            {
                Sprite trkSp = null;
                if (!string.IsNullOrEmpty(selTrack.mapResourcePath)) trkSp = LoadSprite(selTrack.mapResourcePath);
                if (trkSp == null && !string.IsNullOrEmpty(selTrack.outlineResourcePath)) trkSp = LoadSprite(selTrack.outlineResourcePath);
                if (trkSp == null && !string.IsNullOrEmpty(selTrack.previewResourcePath)) trkSp = LoadSprite(selTrack.previewResourcePath);
                if (trkSp == null) trkSp = LoadSprite("CMRT/track_map");
                trackPreviewImage.sprite = trkSp;
                trackPreviewImage.enabled = trkSp != null;
            }
            if (carPreviewImage != null)
            {
                Sprite cPrev = !string.IsNullOrEmpty(selCar.previewResourcePath) ? LoadSprite(selCar.previewResourcePath) : null;
                carPreviewImage.sprite = cPrev;
                carPreviewImage.enabled = cPrev != null;
            }
            if (carBadgeImage != null)
            {
                Sprite cBadge = !string.IsNullOrEmpty(selCar.badgeResourcePath) ? LoadSprite(selCar.badgeResourcePath) : null;
                carBadgeImage.sprite = cBadge;
                carBadgeImage.enabled = cBadge != null;
            }

            string wLabel = session.selectedWeather switch
            {
                TrackWeatherPreset.DampLightRain => "Damp / Light Rain",
                TrackWeatherPreset.HeavyRainStorm => "Heavy Rain Storm",
                _ => "Dry (Clear)"
            };
            string temps = session.selectedWeather switch
            {
                TrackWeatherPreset.DampLightRain => "Ambient: 17 °C   •   Track: 20 °C   •   Film: ~0.6 mm",
                TrackWeatherPreset.HeavyRainStorm => "Ambient: 13 °C   •   Track: 13 °C   •   Puddles: up to 4 mm",
                _ => "Ambient: 24 °C   •   Track: 34 °C   •   Dry tarmac"
            };
            string cmp = TireThermalParameters.GetCompoundShortName(session.activeSetup.compound);
            string aid = session.activeSetup.handlingTier switch
            {
                HandlingPresetTier.F1GameBalanced => "F1 Game Balanced",
                HandlingPresetTier.HardcoreSim => "Hardcore AC / iRacing",
                _ => "Mobile Forgiving"
            };

            if (weatherValText != null) weatherValText.text = wLabel;
            if (surfaceValText != null) surfaceValText.text = SurfaceNames[Mathf.Clamp(surfacePresetIdx, 0, SurfaceNames.Length - 1)];
            if (tempReadoutText != null) tempReadoutText.text = temps;
            if (tyreValText != null) tyreValText.text = cmp;
            if (handlingValText != null) handlingValText.text = aid;
            if (ersValText != null) ersValText.text = session.activeSetup.ersMode.ToString();

            if (blanketsCheckText != null) blanketsCheckText.text = session.activeSetup.tyreBlankets ? "[✓]  Tyre blankets (82 °C)" : "[  ]  Tyre blankets (82 °C)";
            if (activeAeroCheckText != null) activeAeroCheckText.text = session.activeSetup.autoActiveAero ? "[✓]  Auto active aero (X-Mode)" : "[  ]  Auto active aero (X-Mode)";
            if (hudStyleValueText != null)
                hudStyleValueText.text = "HUD: " + W17MultiHudManager.GetStyleDisplayName(W17MultiHudManager.GetSavedStyle());

            if (graphicsTierValueText != null)
            {
                int gTier = PlayerPrefs.GetInt(W17MobilePerformanceManager.PrefsKeyMobileGraphicsTier, 0);
                graphicsTierValueText.text = gTier switch
                {
                    1 => "LOW / BATTERY  (60 Hz Locked • 0.76x 3D)",
                    2 => "MID-RANGE  (60 Hz Locked • 0.88x 3D • 2x MSAA)",
                    3 => "ULTRA / FLAGSHIP  (90–120 Hz • Native 1.0x)",
                    _ => "AUTO-DETECT  (60 / 90 / 120 Hz Mint-3)"
                };
            }

            for (int ci = 0; ci < 3; ci++)
            {
                bool active = (ci == activeCarClassFilter);
                if (classTabBgs[ci] != null) classTabBgs[ci].color = active ? ColAccent : ColControl;
                if (classTabTexts[ci] != null) classTabTexts[ci].color = active ? Color.white : ColMuted;
            }
            if (hapticsCheckText != null)
            {
                bool hp = PlayerPrefs.GetInt(W17MobileHapticsController.PrefsKeyHapticsEnabled, 1) != 0;
                hapticsCheckText.text = hp ? "[✓]  Android linear haptics (shifts, kerbs, lockups)" : "[  ]  Android linear haptics (shifts, kerbs, lockups)";
            }



            for (int i = 0; i < sliderRefreshers.Count; i++)
                sliderRefreshers[i]?.Invoke();

            if (saveFeedbackText != null) saveFeedbackText.text = "";
            RefreshFooter();
        }

        private void RefreshFooter()
        {
            if (footerBreadcrumb == null) return;
            footerBreadcrumb.text =
                $"drive  ›  {session.selectedCarId}  @  {session.selectedTrackSceneName}  •  {session.selectedWeather}  •  {TireThermalParameters.GetCompoundShortName(session.activeSetup.compound)}  •  {session.activeSetup.fuelKg:F0} kg";
        }

        private static int FindClosestSurfaceIdx(float grip)
        {
            if (grip <= 0.1f) return 0;
            int best = 0; float bestD = 99f;
            for (int i = 0; i < SurfaceGrips.Length; i++)
            {
                float d = Mathf.Abs(SurfaceGrips[i] - grip);
                if (d < bestD) { bestD = d; best = i; }
            }
            return best;
        }

        private void CreateHeaderPresetLink(Transform parent, string label, float x0, Action onClick)
        {
            GameObject go = CreateBox(parent, $"Sub_{label}", new Vector2(x0, 0.22f), new Vector2(x0 + 0.10f, 0.50f), Color.clear);
            Button b = go.AddComponent<Button>();
            b.transition = Selectable.Transition.None;
            b.onClick.AddListener(() => onClick?.Invoke());
            CreateText(go.transform, "L", label, boldFont, 12, ColMuted, TextAnchor.MiddleLeft, Vector2.zero, Vector2.one);
        }

        private void CreateDragdownTrigger(Transform parent, string name, Vector2 aMin, Vector2 aMax, Action onClick, out Text labelText)
        {
            GameObject go = CreateBox(parent, name, aMin, aMax, ColControl);
            CreateHairline(go.transform, false, 0f, ColAccent);
            Button b = go.AddComponent<Button>();
            b.targetGraphic = go.GetComponent<Image>();
            b.onClick.AddListener(() => onClick?.Invoke());
            labelText = CreateText(go.transform, "Lbl", "", boldFont, 17, ColText, TextAnchor.MiddleLeft, new Vector2(0.04f, 0f), new Vector2(0.86f, 1f));
            CreateText(go.transform, "Arrow", "▾", boldFont, 18, ColMuted, TextAnchor.MiddleRight, new Vector2(0.84f, 0f), new Vector2(0.95f, 1f));
        }

        private GameObject CreateScrollDrawerFrame(Transform parent, string name, Vector2 aMin, Vector2 aMax, out Transform contentTransform)
        {
            GameObject outer = CreateBox(parent, name, aMin, aMax, new Color(1f, 1f, 1f, 0.14f));
            GameObject inner = CreateBox(outer.transform, "Inner", Vector2.zero, Vector2.one, ColPopupBg);
            RectTransform irt = inner.GetComponent<RectTransform>();
            irt.offsetMin = new Vector2(1f, 1f); irt.offsetMax = new Vector2(-1f, -1f);

            ScrollRect sr = inner.AddComponent<ScrollRect>();
            sr.horizontal = false;
            sr.vertical = true;
            sr.movementType = ScrollRect.MovementType.Clamped;
            sr.scrollSensitivity = 28f;

            GameObject viewport = CreateBox(inner.transform, "Viewport", Vector2.zero, Vector2.one, Color.clear);
            viewport.AddComponent<RectMask2D>();
            sr.viewport = viewport.GetComponent<RectTransform>();

            GameObject content = new GameObject("Content");
            content.transform.SetParent(viewport.transform, false);
            RectTransform crt = content.AddComponent<RectTransform>();
            crt.anchorMin = new Vector2(0f, 1f); crt.anchorMax = new Vector2(1f, 1f);
            crt.pivot = new Vector2(0.5f, 1f);
            crt.offsetMin = Vector2.zero; crt.offsetMax = Vector2.zero;

            VerticalLayoutGroup vlg = content.AddComponent<VerticalLayoutGroup>();
            vlg.childControlWidth = true; vlg.childControlHeight = false;
            vlg.childForceExpandWidth = true; vlg.childForceExpandHeight = false;
            vlg.spacing = 2f;

            ContentSizeFitter csf = content.AddComponent<ContentSizeFitter>();
            csf.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            sr.content = crt;
            contentTransform = content.transform;
            return outer;
        }

        private GameObject CreateDrawerRow(Transform content, string name, float heightPx, Action onClick)
        {
            GameObject row = new GameObject(name);
            row.transform.SetParent(content, false);
            LayoutElement le = row.AddComponent<LayoutElement>();
            le.preferredHeight = heightPx;
            Image bg = row.AddComponent<Image>();
            bg.color = ColControl;
            CreateHairline(row.transform, false, 0f, ColDivider);
            Button b = row.AddComponent<Button>();
            b.targetGraphic = bg;
            b.onClick.AddListener(() => onClick?.Invoke());
            return row;
        }

        private static void EnsureEventSystem()
        {
            EventSystem es = FindAnyObjectByType<EventSystem>();
            if (es == null)
            {
                GameObject esGo = new GameObject("EventSystem");
                es = esGo.AddComponent<EventSystem>();
            }
#if ENABLE_INPUT_SYSTEM
            if (es.GetComponent<InputSystemUIInputModule>() == null)
            {
                var legacy = es.GetComponent<StandaloneInputModule>();
                if (legacy != null) Destroy(legacy);
                es.gameObject.AddComponent<InputSystemUIInputModule>();
            }
#else
            if (es.GetComponent<StandaloneInputModule>() == null)
            {
                es.gameObject.AddComponent<StandaloneInputModule>();
            }
#endif
        }

        private void AddCmDropdownRow(Transform parent, string label, float x0, float x1, float y0, float y1, Action onClick, out Text valText)
        {
            GameObject row = CreateBox(parent, $"Drop_{label}", new Vector2(x0, y0), new Vector2(x1, y1), Color.clear);
            CreateText(row.transform, "L", label, mediumFont, 16, ColMuted, TextAnchor.MiddleLeft, new Vector2(0f, 0f), new Vector2(0.38f, 1f));
            GameObject field = CreateBox(row.transform, "Field", new Vector2(0.40f, 0.10f), new Vector2(1f, 0.90f), ColControl);
            Button b = field.AddComponent<Button>();
            b.targetGraphic = field.GetComponent<Image>();
            b.onClick.AddListener(() => onClick?.Invoke());
            valText = CreateText(field.transform, "V", "", boldFont, 16, ColText, TextAnchor.MiddleLeft, new Vector2(0.05f, 0f), new Vector2(0.86f, 1f));
            CreateText(field.transform, "Arr", "▾", boldFont, 17, ColMuted, TextAnchor.MiddleRight, new Vector2(0.84f, 0f), new Vector2(0.95f, 1f));
        }

        private void AddCmThinSlider(Transform parent, string label, float min, float max, Func<float> getter,
            Func<float, string> fmt, Action<float> onChanged, float x0, float x1, float yCenter)
        {
            float initial = getter != null ? getter() : min;
            GameObject row = CreateBox(parent, $"Sl_{label}", new Vector2(x0, yCenter - 0.048f), new Vector2(x1, yCenter + 0.055f), Color.clear);
            CreateText(row.transform, "L", label, mediumFont, 16, ColMuted, TextAnchor.MiddleLeft, new Vector2(0f, 0.50f), new Vector2(0.72f, 1f));
            Text valTxt = CreateText(row.transform, "V", fmt(initial), boldFont, 16, ColText, TextAnchor.MiddleRight, new Vector2(0.72f, 0.50f), new Vector2(1f, 1f));

            GameObject slGo = new GameObject("Slider");
            slGo.transform.SetParent(row.transform, false);
            RectTransform rt = slGo.AddComponent<RectTransform>();
            rt.anchorMin = new Vector2(0f, 0.10f); rt.anchorMax = new Vector2(1f, 0.46f);
            rt.offsetMin = Vector2.zero; rt.offsetMax = Vector2.zero;

            CreateBox(slGo.transform, "Bg", new Vector2(0f, 0.40f), new Vector2(1f, 0.60f), new Color(1f, 1f, 1f, 0.14f));
            GameObject fillArea = CreateBox(slGo.transform, "FillArea", new Vector2(0f, 0.40f), new Vector2(1f, 0.60f), Color.clear);
            GameObject fill = CreateBox(fillArea.transform, "Fill", Vector2.zero, Vector2.one, ColAccent);
            GameObject handleArea = CreateBox(slGo.transform, "HandleArea", Vector2.zero, Vector2.one, Color.clear);
            GameObject handle = CreateBox(handleArea.transform, "Handle", new Vector2(0f, 0.10f), new Vector2(0f, 0.90f), ColText);
            RectTransform hrt = handle.GetComponent<RectTransform>();
            hrt.offsetMin = new Vector2(-16f, 0f); hrt.offsetMax = new Vector2(16f, 0f);

            Slider slider = slGo.AddComponent<Slider>();
            slider.minValue = min; slider.maxValue = max;
            slider.value = Mathf.Clamp(initial, min, max);
            slider.fillRect = fill.GetComponent<RectTransform>();
            slider.handleRect = hrt;
            slider.targetGraphic = handle.GetComponent<Image>();
            slider.onValueChanged.AddListener(v => { valTxt.text = fmt(v); onChanged?.Invoke(v); });

            sliderRefreshers.Add(() =>
            {
                if (getter == null) return;
                float clamped = Mathf.Clamp(getter(), min, max);
                slider.SetValueWithoutNotify(clamped);
                valTxt.text = fmt(clamped);
            });
        }

        private void AddCmCheckbox(Transform parent, string label, float x0, float x1, float y0, float y1, Action onClick, out Text chkText)
        {
            GameObject go = CreateBox(parent, $"Chk_{label}", new Vector2(x0, y0), new Vector2(x1, y1), Color.clear);
            Button b = go.AddComponent<Button>();
            b.transition = Selectable.Transition.None;
            b.onClick.AddListener(() => onClick?.Invoke());
            chkText = CreateText(go.transform, "L", label, mediumFont, 16, ColText, TextAnchor.MiddleLeft, Vector2.zero, Vector2.one);
        }

        private readonly Dictionary<string, Sprite> createdFallbackSprites = new Dictionary<string, Sprite>();

        private void OnDestroy()
        {
            foreach (var kv in createdFallbackSprites)
                if (kv.Value != null) Destroy(kv.Value);
            createdFallbackSprites.Clear();
        }

        private Sprite LoadSprite(string path)
        {
            if (string.IsNullOrEmpty(path)) return null;
            if (createdFallbackSprites.TryGetValue(path, out Sprite cached) && cached != null)
                return cached;
            Sprite sp = Resources.Load<Sprite>(path);
            if (sp != null) return sp;
            Texture2D tex = Resources.Load<Texture2D>(path);
            if (tex == null) return null;
            Sprite created = Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f), 100f);
            createdFallbackSprites[path] = created;
            return created;
        }

        private static void CreateHairline(Transform parent, bool vertical, float anchorPos, Color col)
        {
            GameObject line = new GameObject("Hairline");
            line.transform.SetParent(parent, false);
            RectTransform rt = line.AddComponent<RectTransform>();
            if (vertical) { rt.anchorMin = new Vector2(anchorPos, 0f); rt.anchorMax = new Vector2(anchorPos, 1f); rt.offsetMin = Vector2.zero; rt.offsetMax = new Vector2(1f, 0f); }
            else { rt.anchorMin = new Vector2(0f, anchorPos); rt.anchorMax = new Vector2(1f, anchorPos); rt.offsetMin = Vector2.zero; rt.offsetMax = new Vector2(0f, 1f); }
            Image img = line.AddComponent<Image>();
            img.color = col; img.raycastTarget = false;
        }

        private static GameObject CreateBox(Transform parent, string name, Vector2 aMin, Vector2 aMax, Color col)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            RectTransform rt = go.AddComponent<RectTransform>();
            rt.anchorMin = aMin; rt.anchorMax = aMax;
            rt.offsetMin = Vector2.zero; rt.offsetMax = Vector2.zero;
            if (col.a > 0.001f) { Image img = go.AddComponent<Image>(); img.color = col; }
            return go;
        }

        private static Text CreateText(Transform parent, string name, string content, Font font, int size, Color col, TextAnchor align, Vector2 aMin, Vector2 aMax)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            RectTransform rt = go.AddComponent<RectTransform>();
            rt.anchorMin = aMin; rt.anchorMax = aMax;
            rt.offsetMin = Vector2.zero; rt.offsetMax = Vector2.zero;
            Text txt = go.AddComponent<Text>();
            txt.text = content; txt.font = font; txt.fontSize = size; txt.color = col; txt.alignment = align; txt.raycastTarget = false;
            return txt;
        }

        private static Button CreateFlatButton(Transform parent, string name, string label, Font font, int size, Color bgCol, Color txtCol,
            Vector2 aMin, Vector2 aMax, Action onClick, out Image bgImg, out Text txtComp)
        {
            GameObject go = CreateBox(parent, name, aMin, aMax, bgCol);
            bgImg = go.GetComponent<Image>();
            Button btn = go.AddComponent<Button>();
            btn.targetGraphic = bgImg;
            btn.onClick.AddListener(() => onClick?.Invoke());
            txtComp = CreateText(go.transform, "Label", label, font, size, txtCol, TextAnchor.MiddleCenter, Vector2.zero, Vector2.one);
            return btn;
        }
    }
}
