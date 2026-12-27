using System;
using Aether.Driving;
using UnityEngine;
using UnityEngine.UI;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace Aether.Hud
{
    public enum W17HudStyle
    {
        CmrtEssential = 0,
        F1_2004_08 = 1,
        F1_2016 = 2,
        Wec_2016 = 3,
        F1_2019_21 = 4,
        Hidden = 5
    }

    /// <summary>
    /// Zero-allocation MaskableGraphic that renders a single slice of a Texture2DArray by writing
    /// the slice index into UIVertex.uv1.x. All stacked layers of a HUD share ONE Material and ONE
    /// Texture2DArray bind, batching the entire animated HUD into a single UI draw call.
    /// </summary>
    [RequireComponent(typeof(CanvasRenderer))]
    public sealed class W17HudArrayLayer : MaskableGraphic
    {
        private int sliceIndex;

        public int SliceIndex => sliceIndex;

        public void SetSlice(int newSlice)
        {
            if (newSlice < 0) newSlice = 0;
            if (sliceIndex == newSlice) return;
            sliceIndex = newSlice;
            SetVerticesDirty();
        }

        public void SetLayerVisible(bool visible)
        {
            if (enabled != visible)
                enabled = visible;
        }

        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            Rect r = GetPixelAdjustedRect();
            Color32 c = color;
            Vector2 uv1Slice = new Vector2(sliceIndex, 0f);

            UIVertex v0 = UIVertex.simpleVert;
            v0.position = new Vector3(r.xMin, r.yMin, 0f);
            v0.color = c;
            v0.uv0 = new Vector2(0f, 0f);
            v0.uv1 = uv1Slice;

            UIVertex v1 = UIVertex.simpleVert;
            v1.position = new Vector3(r.xMin, r.yMax, 0f);
            v1.color = c;
            v1.uv0 = new Vector2(0f, 1f);
            v1.uv1 = uv1Slice;

            UIVertex v2 = UIVertex.simpleVert;
            v2.position = new Vector3(r.xMax, r.yMax, 0f);
            v2.color = c;
            v2.uv0 = new Vector2(1f, 1f);
            v2.uv1 = uv1Slice;

            UIVertex v3 = UIVertex.simpleVert;
            v3.position = new Vector3(r.xMax, r.yMin, 0f);
            v3.color = c;
            v3.uv0 = new Vector2(1f, 0f);
            v3.uv1 = uv1Slice;

            vh.AddVert(v0);
            vh.AddVert(v1);
            vh.AddVert(v2);
            vh.AddVert(v3);
            vh.AddTriangle(0, 1, 2);
            vh.AddTriangle(2, 3, 0);
        }
    }

    /// <summary>
    /// Production-grade 1:1 Multi-HUD Switcher for Aether (CMRT Essential + Ákos Fődi F1 2004-08,
    /// F1 2016, WEC 2016, and F1 2019-21 F1TV). Uses hardware-compressed Texture2DArray assets
    /// with lazy single-HUD residency, single-draw-call layer batching, and exact 1:1 telemetry mapping.
    /// Toggle/Cycle via Main Menu, Pause Menu, or 'H' hotkey.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class W17MultiHudManager : MonoBehaviour
    {
        public const string PrefKeyHudStyle = "W17_SelectedHudStyle";
        private static readonly int PropMainTexArray = Shader.PropertyToID("_MainTexArray");

        [Header("Core References (Auto-wired)")]
        [SerializeField] private AetherVehiclePhysics vehiclePhysics;
        [SerializeField] private CmrtEssentialHudController cmrtHud;

        [Header("HUD Layout & Scale")]
        [SerializeField] private W17HudStyle defaultStyle = W17HudStyle.CmrtEssential;
        [SerializeField, Range(0.55f, 1.5f)] private float hudScale = 1.0f;

        private W17HudStyle activeStyle;
        private Canvas overlayCanvas;
        private GameObject canvasGo;
        private Material sharedArrayMat;
        private Texture2DArray loadedArray;
        private string loadedArrayPath;

        // Root containers per HUD
        private GameObject root2004;
        private GameObject root2016;
        private GameObject rootWec2016;
        private GameObject root2019;

        // --- F1 2004-08 layers & state ---
        private W17HudArrayLayer l08Bg, l08Brake, l08Throttle, l08Speed, l08KersBg, l08KersBar, l08KersOvl, l08RpmLock, l08RpmBar, l08Gear, l08Labels;
        private float f08RpmLock;
        private float f08RpmDelay;

        // --- F1 2016 layers, sprites & state ---
        private W17HudArrayLayer l16Bg, l16Brake, l16Throttle, l16Speed, l16Labels, l16Drs;
        private Texture2D f16DigitsAtlas;
        private readonly RawImage[] f16GearImgs = new RawImage[10];
        private readonly float[] f16GearX = new float[10];
        private readonly float[] f16GearY = new float[10];
        private readonly float[] f16GearW = new float[10];
        private readonly float[] f16GearH = new float[10];
        private readonly int[] f16LastGearRow = { -1, -1, -1, -1, -1, -1, -1, -1, -1, -1 };
        private readonly RawImage[] f16SpeedDigits = new RawImage[3];
        private readonly RawImage[] f16RpmDigits = new RawImage[5];
        private int f16DisplayGear = 1;
        private int f16PrevRawGear = 1;
        private float f16NeutralTimer;

        // --- WEC 2016 layers ---
        private W17HudArrayLayer lWecBg, lWecBrake, lWecThrottle, lWecSpeed, lWecKersBg, lWecKersBar, lWecKersOvl, lWecRpmBar, lWecGear, lWecLabels;

        // --- F1 2019-21 layers & text ---
        private W17HudArrayLayer l19Bg, l19Speed, l19Throttle, l19Brake, l19Drs, l19Labels;
        private Text l19SpeedText, l19GearText, l19RpmText, l19DrsText;
        private Font f1RegularFont;
        private int last19Speed = -1;
        private int last19Rpm = -1;
        private int last19Gear = -99;

        public W17HudStyle ActiveStyle => activeStyle;

        private W17CmrtTrackMapWidget trackMapWidget;
        private Transform safeAreaContainer;
        private Rect lastSafeArea;
        private int last16Kph = -1;
        private int last16Rpm = -1;

        public void AssignVehicle(AetherVehiclePhysics physics) => vehiclePhysics = physics;

        public static string GetStyleDisplayName(W17HudStyle style)
        {
            switch (style)
            {
                case W17HudStyle.CmrtEssential: return "CMRT ESSENTIAL";
                case W17HudStyle.F1_2004_08:    return "F1 2004-08 TV";
                case W17HudStyle.F1_2016:       return "F1 2016 HALO";
                case W17HudStyle.Wec_2016:      return "WEC 2016 BAR";
                case W17HudStyle.F1_2019_21:    return "F1 2019-21 F1TV";
                case W17HudStyle.Hidden:        return "HUD OFF";
                default:                        return "CMRT ESSENTIAL";
            }
        }

        public static W17HudStyle GetSavedStyle(W17HudStyle fallback = W17HudStyle.CmrtEssential)
        {
            int raw = PlayerPrefs.GetInt(PrefKeyHudStyle, (int)fallback);
            if (raw < 0 || raw > (int)W17HudStyle.Hidden)
                return fallback;
            return (W17HudStyle)raw;
        }

        public static void SaveStylePreference(W17HudStyle style)
        {
            PlayerPrefs.SetInt(PrefKeyHudStyle, (int)style);
            PlayerPrefs.Save();
        }

        private void Awake()
        {
            if (vehiclePhysics == null)
                vehiclePhysics = GetComponent<AetherVehiclePhysics>(); if (vehiclePhysics == null) vehiclePhysics = FindAnyObjectByType<AetherVehiclePhysics>();
            if (cmrtHud == null)
                cmrtHud = FindAnyObjectByType<CmrtEssentialHudController>();

            Shader sh = Shader.Find("Aether/UI/Texture2DArrayHUD");
            if (sh == null)
                sh = Resources.Load<Shader>("W17_Shaders/W17_UI_TextureArray");

            if (sh != null)
            {
                sharedArrayMat = new Material(sh) { name = "W17_SharedHudArrayMat" };
            }
            else
            {
                Debug.LogError("[W17MultiHudManager] Shader 'Aether/UI/Texture2DArrayHUD' not found!");
            }

            BuildOverlayCanvas();
            if (canvasGo != null && canvasGo.GetComponent<AetherHudLayoutPersister>() == null)
                canvasGo.AddComponent<AetherHudLayoutPersister>();
            SetHudStyle(GetSavedStyle(defaultStyle), savePreference: false);
        }

        private void OnDestroy()
        {
            UnloadCurrentArray();
            if (f16DigitsAtlas != null)
            {
                Resources.UnloadAsset(f16DigitsAtlas);
                f16DigitsAtlas = null;
            }
            if (sharedArrayMat != null) Destroy(sharedArrayMat);
            if (canvasGo != null) Destroy(canvasGo);
        }

        private void Update()
        {
            if (WasCycleHotkeyPressed())
                CycleHudStyle();

            if (safeAreaContainer != null && Screen.safeArea != lastSafeArea)
                ApplySafeArea();

            if (Time.timeScale <= 0.01f || vehiclePhysics == null || activeStyle == W17HudStyle.CmrtEssential || activeStyle == W17HudStyle.Hidden)
                return;

            float dt = Time.deltaTime;
            switch (activeStyle)
            {
                case W17HudStyle.F1_2004_08: UpdateF1_2004_08(dt); break;
                case W17HudStyle.F1_2016:    UpdateF1_2016(dt); break;
                case W17HudStyle.Wec_2016:   UpdateWec_2016(); break;
                case W17HudStyle.F1_2019_21: UpdateF1_2019_21(); break;
            }
        }

        private static bool WasCycleHotkeyPressed()
        {
#if ENABLE_INPUT_SYSTEM
            if (Keyboard.current != null && Keyboard.current.hKey.wasPressedThisFrame)
                return true;
#endif
#if ENABLE_LEGACY_INPUT_MANAGER
            if (Input.GetKeyDown(KeyCode.H))
                return true;
#endif
            return false;
        }

        public void CycleHudStyle()
        {
            int next = ((int)activeStyle + 1) % ((int)W17HudStyle.Hidden + 1);
            SetHudStyle((W17HudStyle)next, savePreference: true);
        }

        public void SetHudStyle(W17HudStyle style, bool savePreference = true)
        {
            activeStyle = style;
            if (savePreference)
                SaveStylePreference(style);

            // Toggle CMRT Essential HUD root canvas cleanly
            if (cmrtHud == null)
                cmrtHud = FindAnyObjectByType<CmrtEssentialHudController>();

            if (cmrtHud != null)
            {
                bool showCmrt = (style == W17HudStyle.CmrtEssential);
                cmrtHud.enabled = showCmrt;
                Canvas cmrtCanvas = cmrtHud.GetComponentInParent<Canvas>();
                if (cmrtCanvas != null && cmrtCanvas.gameObject != cmrtHud.gameObject)
                    cmrtCanvas.enabled = showCmrt;
                else
                    cmrtHud.gameObject.SetActive(showCmrt);
            }

            if (trackMapWidget == null)
                trackMapWidget = FindAnyObjectByType<W17CmrtTrackMapWidget>();
            if (trackMapWidget != null)
                trackMapWidget.SetHudVisible(style != W17HudStyle.Hidden);

            if (root2004 != null) root2004.SetActive(false);
            if (root2016 != null) root2016.SetActive(false);
            if (rootWec2016 != null) rootWec2016.SetActive(false);
            if (root2019 != null) root2019.SetActive(false);

            switch (style)
            {
                case W17HudStyle.CmrtEssential:
                case W17HudStyle.Hidden:
                    UnloadCurrentArray();
                    if (overlayCanvas != null) overlayCanvas.enabled = false;
                    break;

                case W17HudStyle.F1_2004_08:
                    LoadHudArray("W17_Huds/W17_HUD_F1_2004_08");
                    EnsureF1_2004_08Built();
                    root2004.SetActive(true);
                    if (overlayCanvas != null) overlayCanvas.enabled = true;
                    break;

                case W17HudStyle.F1_2016:
                    LoadHudArray("W17_Huds/W17_HUD_F1_2016");
                    EnsureF1_2016Built();
                    root2016.SetActive(true);
                    if (overlayCanvas != null) overlayCanvas.enabled = true;
                    break;

                case W17HudStyle.Wec_2016:
                    LoadHudArray("W17_Huds/W17_HUD_WEC_2016");
                    EnsureWec_2016Built();
                    rootWec2016.SetActive(true);
                    if (overlayCanvas != null) overlayCanvas.enabled = true;
                    break;

                case W17HudStyle.F1_2019_21:
                    LoadHudArray("W17_Huds/W17_HUD_F1_2019_21");
                    EnsureF1_2019_21Built();
                    root2019.SetActive(true);
                    if (overlayCanvas != null) overlayCanvas.enabled = true;
                    break;
            }
        }

        private void LoadHudArray(string resourcePath)
        {
            if (loadedArrayPath == resourcePath && loadedArray != null)
                return;

            UnloadCurrentArray();
            loadedArray = Resources.Load<Texture2DArray>(resourcePath);
            loadedArrayPath = resourcePath;

            if (loadedArray == null)
            {
                Debug.LogWarning($"[W17MultiHudManager] Texture2DArray '{resourcePath}' failed to load! Run 'W17 Simulator -> 1. ONE-CLICK FULL AUTO-SETUP' so the PNG imports as Texture2DArray.");
                return;
            }
            if (loadedArray.depth > 256)
            {
                Debug.LogWarning($"[W17MultiHudManager] Texture2DArray '{resourcePath}' has {loadedArray.depth} slices (> 256 GLES 3.0 min guarantee) — may render black on budget mobile GPUs.");
            }

            if (sharedArrayMat != null)
                sharedArrayMat.SetTexture(PropMainTexArray, loadedArray);
        }

        private void UnloadCurrentArray()
        {
            if (root2004 != null) root2004.SetActive(false);
            if (root2010 != null) root2010.SetActive(false);
            if (root2016 != null) root2016.SetActive(false);
            if (root2019 != null) root2019.SetActive(false);
            if (root2022 != null) root2022.SetActive(false);

            if (sharedArrayMat != null)
                sharedArrayMat.SetTexture(PropMainTexArray, null);

            if (loadedArray != null)
            {
                Resources.UnloadAsset(loadedArray);
                loadedArray = null;
            }
            loadedArrayPath = null;
        }

        private void BuildOverlayCanvas()
        {
            canvasGo = new GameObject("W17_BroadcastHud_Canvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler));
            canvasGo.transform.SetParent(transform, false);

            overlayCanvas = canvasGo.GetComponent<Canvas>();
            overlayCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
            overlayCanvas.sortingOrder = 55;
            // CRITICAL: Enable TexCoord1 so W17HudArrayLayer can pass slice index in uv1.x!
            overlayCanvas.additionalShaderChannels |= AdditionalCanvasShaderChannels.TexCoord1;

            CanvasScaler scaler = canvasGo.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 0.5f;

            GameObject safeGo = new GameObject("SafeArea", typeof(RectTransform));
            safeGo.transform.SetParent(canvasGo.transform, false);
            safeAreaContainer = safeGo.transform;
            ApplySafeArea();
        }

        private void ApplySafeArea()
        {
            if (safeAreaContainer == null || Screen.width <= 0 || Screen.height <= 0) return;
            Rect safe = Screen.safeArea;
            lastSafeArea = safe;
            RectTransform rt = (RectTransform)safeAreaContainer;
            rt.anchorMin = new Vector2(safe.x / Screen.width, safe.y / Screen.height);
            rt.anchorMax = new Vector2((safe.x + safe.width) / Screen.width, (safe.y + safe.height) / Screen.height);
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
        }

        private Transform HudParentTransform => safeAreaContainer != null ? safeAreaContainer : canvasGo.transform;

        private W17HudArrayLayer CreateArrayLayer(Transform parent, string name, int initialSlice = 0)
        {
            GameObject go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(W17HudArrayLayer));
            go.transform.SetParent(parent, false);
            RectTransform rt = go.GetComponent<RectTransform>();
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;

            W17HudArrayLayer layer = go.GetComponent<W17HudArrayLayer>();
            layer.raycastTarget = false;
            layer.material = sharedArrayMat;
            layer.color = Color.white;
            layer.SetSlice(initialSlice);
            return layer;
        }

        // =====================================================================
        // 1. F1 2004-08 HUD (352x500, exact Ákos Fődi app09.py 1:1 layer stack)
        // =====================================================================
        private void EnsureF1_2004_08Built()
        {
            if (root2004 != null) return;

            root2004 = new GameObject("HUD_F1_2004_08", typeof(RectTransform));
            root2004.transform.SetParent(HudParentTransform, false);
            RectTransform rt = root2004.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(0.0f, 0.0f);
            rt.anchorMax = new Vector2(0.0f, 0.0f);
            rt.pivot = new Vector2(0.0f, 0.0f);
            rt.sizeDelta = new Vector2(352f, 500f);
            rt.anchoredPosition = new Vector2(28f, 180f);
            rt.localScale = Vector3.one * (0.86f * hudScale);

            l08Bg      = CreateArrayLayer(root2004.transform, "Background", 0);
            l08Brake   = CreateArrayLayer(root2004.transform, "Brake", 2);
            l08Throttle = CreateArrayLayer(root2004.transform, "Throttle", 49);
            l08Speed   = CreateArrayLayer(root2004.transform, "SpeedSteps", 29);
            l08KersBg  = CreateArrayLayer(root2004.transform, "KersBg", 25);
            l08KersBar = CreateArrayLayer(root2004.transform, "KersBar", 14);
            l08KersOvl = CreateArrayLayer(root2004.transform, "KersOverlay", 27);
            l08RpmLock = CreateArrayLayer(root2004.transform, "RpmLockRedBar", 181);
            l08RpmBar  = CreateArrayLayer(root2004.transform, "RpmBar", 79);
            l08Gear    = CreateArrayLayer(root2004.transform, "Gear", 5);
            l08Labels  = CreateArrayLayer(root2004.transform, "Labels", 1);
        }

        private void UpdateF1_2004_08(float dt)
        {
            // Brake: off=2, on=3
            l08Brake.SetSlice(vehiclePhysics.Brake > 0.02f ? 3 : 2);

            // Throttle: 49..78 (30 steps)
            int thIdx = Mathf.Clamp(Mathf.RoundToInt(vehiclePhysics.Throttle * 29f), 0, 29);
            l08Throttle.SetSlice(49 + thIdx);

            // Speed: 29..48 (20 steps, speed / 19)
            int spdIdx = Mathf.Clamp(Mathf.RoundToInt(vehiclePhysics.SpeedKph / 19f), 0, 19);
            l08Speed.SetSlice(29 + spdIdx);

            // ERS/KERS: 14..24 (0..10), bg=25 idle / 26 active deployment
            bool ersDeploying = vehiclePhysics.Telemetry.MgukPowerKw > 5f;
            l08KersBg.SetSlice(ersDeploying ? 26 : 25);
            int kersIdx = Mathf.Clamp(Mathf.RoundToInt(vehiclePhysics.BatterySoC * 10f), 0, 10);
            l08KersBar.SetSlice(14 + kersIdx);
            l08KersOvl.SetSlice(27);

            // RPM + Peak-Hold Red Bar (exact app09.py logic scaled cleanly to W17's rev limit)
            float maxRpm = Mathf.Max(9000f, vehiclePhysics.EngineLimiterRpm);
            // Scale car RPM onto 0..18000 V8 dial range so the full 2004-08 tachometer sweeps naturally
            float dialRpm = Mathf.Clamp(vehiclePhysics.EngineRpm * (18000f / maxRpm), 0f, 18000f);
            float reduction = 7500f * dt;
            if (dialRpm <= f08RpmLock)
                f08RpmDelay += dt;
            else
            {
                f08RpmLock = dialRpm;
                f08RpmDelay = 0f;
            }
            if (dialRpm < 7000f)
                f08RpmDelay = 6f;
            if (f08RpmDelay >= 6f && f08RpmLock - dialRpm >= reduction)
                f08RpmLock -= reduction;
            else if (f08RpmLock < 15500f)
                f08RpmLock = dialRpm;

            l08RpmBar.SetSlice(Map08RpmSlice(dialRpm, 79, 80));
            l08RpmLock.SetSlice(Map08RpmSlice(f08RpmLock, 181, 182));

            // Gear: 4 + acGear (0=R, 1=N, 2..9=1..8)
            int acGear = Mathf.Clamp(vehiclePhysics.Gear + 1, 0, 9);
            l08Gear.SetSlice(4 + acGear);
        }

        private static int Map08RpmSlice(float dialRpm, int zeroSlice, int base45Slice)
        {
            int step = Mathf.RoundToInt(dialRpm / 144f);
            if (step < 45) return zeroSlice;
            return base45Slice + Mathf.Clamp(step - 45, 0, 100);
        }

        // =====================================================================
        // 2. F1 2016 HUD (316x296, exact Ákos Fődi app15.py 1:1 layout)
        // =====================================================================
        private void EnsureF1_2016Built()
        {
            if (root2016 != null) return;

            f16DigitsAtlas = Resources.Load<Texture2D>("W17_Huds/W17_HUD_F1_2016_Digits");

            root2016 = new GameObject("HUD_F1_2016", typeof(RectTransform));
            root2016.transform.SetParent(HudParentTransform, false);
            RectTransform rt = root2016.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(0.5f, 0.0f);
            rt.anchorMax = new Vector2(0.5f, 0.0f);
            rt.pivot = new Vector2(0.5f, 0.0f);
            rt.sizeDelta = new Vector2(316f, 296f);
            rt.anchoredPosition = new Vector2(0f, 36f);
            rt.localScale = Vector3.one * (1.12f * hudScale);

            l16Bg = CreateArrayLayer(root2016.transform, "Background", 0);

            // Gears strip (10 gears: 0=R, 1=N, 2..9=1..8) placed behind gauges_bg/labels like app15.py
            for (int i = 0; i < 10; i++)
            {
                RawImage img = CreateTopLeftAtlasImage(root2016.transform, "Gear_" + i, f16DigitsAtlas, 158f + i * 20f, 128f, 20f, 25f);
                f16GearImgs[i] = img;
                f16GearX[i] = 158f + i * 20f;
                f16GearY[i] = 128f;
                f16GearW[i] = 20f;
                f16GearH[i] = 25f;
            }

            l16Brake    = CreateArrayLayer(root2016.transform, "Brake", 2);
            l16Throttle = CreateArrayLayer(root2016.transform, "Throttle", 105);
            l16Speed    = CreateArrayLayer(root2016.transform, "SpeedSteps", 6);
            l16Labels   = CreateArrayLayer(root2016.transform, "Labels", 1);
            l16Drs      = CreateArrayLayer(root2016.transform, "DRS", 4);

            // Digital speed digits (3 digits @ x=118+i*27, y=238, size=27x40)
            for (int i = 0; i < 3; i++)
                f16SpeedDigits[i] = CreateTopLeftAtlasImage(root2016.transform, "SpeedDigit_" + i, f16DigitsAtlas, 118f + i * 27f, 238f, 27f, 40f);

            // Digital RPM digits (5 digits @ x=128+i*12, y=186, size=12x22)
            for (int i = 0; i < 5; i++)
                f16RpmDigits[i] = CreateTopLeftAtlasImage(root2016.transform, "RpmDigit_" + i, f16DigitsAtlas, 128f + i * 12f, 186f, 12f, 22f);
        }

        private static RawImage CreateTopLeftAtlasImage(Transform parent, string name, Texture2D atlas, float x, float yTop, float w, float h)
        {
            GameObject go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(RawImage));
            go.transform.SetParent(parent, false);
            RectTransform rt = go.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 1f);
            rt.anchoredPosition = new Vector2(x, -yTop);
            rt.sizeDelta = new Vector2(w, h);

            RawImage img = go.GetComponent<RawImage>();
            img.texture = atlas;
            img.raycastTarget = false;
            return img;
        }

        private static Rect PixelRectToUv(float px, float pyTop, float pw, float ph, float atlasW, float atlasH)
        {
            // Unity UV y=0 is bottom; PNG y=0 is top.
            float yBottom = atlasH - (pyTop + ph);
            return new Rect(px / atlasW, yBottom / atlasH, pw / atlasW, ph / atlasH);
        }

        private void UpdateF1_2016(float dt)
        {
            float kph = Mathf.Max(0f, vehiclePhysics.SpeedKph);
            int kphInt = Mathf.Clamp(Mathf.RoundToInt(kph), 0, 999);
            int rpmInt = Mathf.Clamp(Mathf.RoundToInt(vehiclePhysics.EngineRpm), 0, 99999);

            // Speed arc: 6..104 (0..98 for 0..360 km/h)
            int spdStep = Mathf.Clamp(Mathf.RoundToInt(98f * kph / 360f), 0, 98);
            l16Speed.SetSlice(6 + spdStep);

            // Throttle arc: 105..164 (0..59)
            int thStep = Mathf.Clamp(Mathf.RoundToInt(59f * vehiclePhysics.Throttle), 0, 59);
            l16Throttle.SetSlice(105 + thStep);

            // Brake & DRS/Active Aero
            l16Brake.SetSlice(vehiclePhysics.Brake > 0.02f ? 3 : 2);
            bool drsOn = vehiclePhysics.AeroMode == ActiveAeroMode.XModeLowDrag;
            l16Drs.SetSlice(drsOn ? 5 : 4);

            // Digital Speed (white <= 200, color > 200)
            float atlasW = (f16DigitsAtlas != null && f16DigitsAtlas.width > 0) ? f16DigitsAtlas.width : 384f;
            float atlasH = (f16DigitsAtlas != null && f16DigitsAtlas.height > 0) ? f16DigitsAtlas.height : 256f;
            if (kphInt != last16Kph)
            {
                last16Kph = kphInt;
                float spdRowY = kphInt <= 200 ? 144f : 184f;
                int d0 = (kphInt / 100) % 10;
                int d1 = (kphInt / 10) % 10;
                int d2 = kphInt % 10;
                f16SpeedDigits[0].uvRect = PixelRectToUv(d0 * 27f, spdRowY, 27f, 40f, atlasW, atlasH);
                f16SpeedDigits[1].uvRect = PixelRectToUv(d1 * 27f, spdRowY, 27f, 40f, atlasW, atlasH);
                f16SpeedDigits[2].uvRect = PixelRectToUv(d2 * 27f, spdRowY, 27f, 40f, atlasW, atlasH);
            }

            // Digital RPM (5 digits)
            if (rpmInt != last16Rpm)
            {
                last16Rpm = rpmInt;
                int r0 = (rpmInt / 10000) % 10;
                int r1 = (rpmInt / 1000) % 10;
                int r2 = (rpmInt / 100) % 10;
                int r3 = (rpmInt / 10) % 10;
                int r4 = rpmInt % 10;
                f16RpmDigits[0].uvRect = PixelRectToUv(r0 * 12f, 224f, 12f, 22f, atlasW, atlasH);
                f16RpmDigits[1].uvRect = PixelRectToUv(r1 * 12f, 224f, 12f, 22f, atlasW, atlasH);
                f16RpmDigits[2].uvRect = PixelRectToUv(r2 * 12f, 224f, 12f, 22f, atlasW, atlasH);
                f16RpmDigits[3].uvRect = PixelRectToUv(r3 * 12f, 224f, 12f, 22f, atlasW, atlasH);
                f16RpmDigits[4].uvRect = PixelRectToUv(r4 * 12f, 224f, 12f, 22f, atlasW, atlasH);
            }

            // Gear strip with Neutral-skip & smooth slide (exact app15.py behavior)
            int rawGear = Mathf.Clamp(vehiclePhysics.Gear + 1, 0, 9);
            f16NeutralTimer += dt;
            if (rawGear != f16PrevRawGear) f16NeutralTimer = 0f;
            if (rawGear != 1)
                f16DisplayGear = rawGear;
            else if (f16DisplayGear <= 1 || f16NeutralTimer >= 1.0f)
                f16DisplayGear = 1;
            f16PrevRawGear = rawGear;

            float centerY = 128f;
            float gearsX = f16DisplayGear == 0 ? (316f * 0.5f - 18f) : (316f * 0.5f - 27f - f16DisplayGear * 20f);
            float accumW = 0f;
            float lerpT = 1f - Mathf.Exp(-14f * dt);

            for (int i = 0; i < 10; i++)
            {
                int dist = Mathf.Abs(i - f16DisplayGear);
                bool vis = dist <= 2;
                float targetW = dist == 0 ? 38f : (dist == 1 ? 28f : 20f);
                float targetH = dist == 0 ? 48f : (dist == 1 ? 33f : 25f);
                float targetY = dist == 0 ? centerY : (dist == 1 ? centerY + 8f : centerY + 12f);
                int row = dist == 0 ? 0 : (dist == 1 ? 1 : 2);

                float targetX = accumW + gearsX;
                accumW += f16GearW[i];

                float prevX = f16GearX[i];
                float prevY = f16GearY[i];
                float prevW = f16GearW[i];
                float prevH = f16GearH[i];

                f16GearX[i] = Mathf.Abs(prevX - targetX) > 0.05f ? Mathf.Lerp(prevX, targetX, lerpT) : targetX;
                f16GearY[i] = Mathf.Abs(prevY - targetY) > 0.05f ? Mathf.Lerp(prevY, targetY, lerpT) : targetY;
                f16GearW[i] = Mathf.Abs(prevW - targetW) > 0.05f ? Mathf.Lerp(prevW, targetW, lerpT) : targetW;
                f16GearH[i] = Mathf.Abs(prevH - targetH) > 0.05f ? Mathf.Lerp(prevH, targetH, lerpT) : targetH;

                RawImage img = f16GearImgs[i];
                if (img.enabled != vis) img.enabled = vis;
                if (vis)
                {
                    RectTransform grt = img.rectTransform;
                    if (Mathf.Abs(f16GearX[i] - prevX) > 0.02f || Mathf.Abs(f16GearY[i] - prevY) > 0.02f)
                        grt.anchoredPosition = new Vector2(f16GearX[i], -f16GearY[i]);
                    if (Mathf.Abs(f16GearW[i] - prevW) > 0.02f || Mathf.Abs(f16GearH[i] - prevH) > 0.02f)
                        grt.sizeDelta = new Vector2(f16GearW[i], f16GearH[i]);
                    if (f16LastGearRow[i] != row)
                    {
                        f16LastGearRow[i] = row;
                        img.uvRect = PixelRectToUv(i * 38f, row * 48f, 38f, 48f, atlasW, atlasH);
                    }
                }
            }
        }

        // =====================================================================
        // 3. WEC 2016 HUD (652x92, exact Ákos Fődi appwec16.py 1:1 bar)
        // =====================================================================
        private void EnsureWec_2016Built()
        {
            if (rootWec2016 != null) return;

            rootWec2016 = new GameObject("HUD_WEC_2016", typeof(RectTransform));
            rootWec2016.transform.SetParent(HudParentTransform, false);
            RectTransform rt = rootWec2016.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(0.5f, 0.0f);
            rt.anchorMax = new Vector2(0.5f, 0.0f);
            rt.pivot = new Vector2(0.5f, 0.0f);
            rt.sizeDelta = new Vector2(652f, 92f);
            rt.anchoredPosition = new Vector2(0f, 34f);
            rt.localScale = Vector3.one * (1.18f * hudScale);

            lWecBg       = CreateArrayLayer(rootWec2016.transform, "Background", 0);
            lWecBrake    = CreateArrayLayer(rootWec2016.transform, "Brake", 2);
            lWecThrottle = CreateArrayLayer(rootWec2016.transform, "Throttle", 59);
            lWecSpeed    = CreateArrayLayer(rootWec2016.transform, "Speed", 105);
            lWecKersBg   = CreateArrayLayer(rootWec2016.transform, "KersBg", 32);
            lWecKersBar  = CreateArrayLayer(rootWec2016.transform, "KersBar", 14);
            lWecKersOvl  = CreateArrayLayer(rootWec2016.transform, "KersOverlay", 34);
            lWecRpmBar   = CreateArrayLayer(rootWec2016.transform, "RpmBar", 36);
            lWecGear     = CreateArrayLayer(rootWec2016.transform, "Gear", 5);
            lWecLabels   = CreateArrayLayer(rootWec2016.transform, "Labels", 1);
        }

        private void UpdateWec_2016()
        {
            lWecBrake.SetSlice(vehiclePhysics.Brake > 0.02f ? 3 : 2);

            int thIdx = Mathf.Clamp(Mathf.RoundToInt(vehiclePhysics.Throttle * 45f), 0, 45);
            lWecThrottle.SetSlice(59 + thIdx);

            int spdIdx = Mathf.Clamp(Mathf.RoundToInt(vehiclePhysics.SpeedKph), 0, 380);
            lWecSpeed.SetSlice(105 + spdIdx);

            bool ersDeploying = vehiclePhysics.Telemetry.MgukPowerKw > 5f;
            lWecKersBg.SetSlice(ersDeploying ? 33 : 32);
            int kersIdx = Mathf.Clamp(Mathf.RoundToInt(vehiclePhysics.BatterySoC * 17f), 0, 17);
            lWecKersBar.SetSlice(14 + kersIdx);
            lWecKersOvl.SetSlice(34);

            float maxRpm = Mathf.Max(9000f, vehiclePhysics.EngineLimiterRpm);
            float rpmNorm = Mathf.Clamp01(vehiclePhysics.EngineRpm / maxRpm);
            int rpmIdx = Mathf.Clamp(Mathf.RoundToInt(rpmNorm * 22f), 0, 22);
            lWecRpmBar.SetSlice(36 + rpmIdx);

            int acGear = Mathf.Clamp(vehiclePhysics.Gear + 1, 0, 9);
            lWecGear.SetSlice(4 + acGear);
        }

        // =====================================================================
        // 4. F1 2019-21 F1TV HUD (348x348, exact Ákos Fődi SimHUB .djson)
        // =====================================================================
        private void EnsureF1_2019_21Built()
        {
            if (root2019 != null) return;

            if (f1RegularFont == null)
            {
                f1RegularFont = Resources.Load<Font>("W17_Huds/Formula1-Regular");
                if (f1RegularFont == null)
                    f1RegularFont = CmrtHudTheme.ArchivoBoldFont;
            }

            root2019 = new GameObject("HUD_F1_2019_21", typeof(RectTransform));
            root2019.transform.SetParent(HudParentTransform, false);
            RectTransform rt = root2019.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(0.5f, 0.0f);
            rt.anchorMax = new Vector2(0.5f, 0.0f);
            rt.pivot = new Vector2(0.5f, 0.0f);
            rt.sizeDelta = new Vector2(348f, 348f);
            rt.anchoredPosition = new Vector2(0f, 30f);
            rt.localScale = Vector3.one * (1.02f * hudScale);

            l19Bg       = CreateArrayLayer(root2019.transform, "BG", 0);
            l19Speed    = CreateArrayLayer(root2019.transform, "SpeedArc", 4);
            l19Throttle = CreateArrayLayer(root2019.transform, "ThrottleArc", 205);
            l19Brake    = CreateArrayLayer(root2019.transform, "BrakeArc", 2);
            l19Brake.SetLayerVisible(false);
            l19Drs      = CreateArrayLayer(root2019.transform, "DrsGlow", 3);
            l19Drs.SetLayerVisible(false);
            l19Labels   = CreateArrayLayer(root2019.transform, "Labels", 1);

            // Outer speed scale ticks (exact .djson rects)
            CreateF19Text(root2019.transform, "Tick0",   "0",   41f,  271f, 40f, 40f, 13, new Color(0.85f, 0.85f, 0.85f, 0.9f));
            CreateF19Text(root2019.transform, "Tick60",  "60",  -9f,  152f, 40f, 40f, 13, new Color(0.85f, 0.85f, 0.85f, 0.9f));
            CreateF19Text(root2019.transform, "Tick120", "120", 41f,  34f,  40f, 40f, 13, new Color(0.85f, 0.85f, 0.85f, 0.9f));
            CreateF19Text(root2019.transform, "Tick180", "180", 154f, -10f, 40f, 40f, 13, new Color(0.85f, 0.85f, 0.85f, 0.9f));
            CreateF19Text(root2019.transform, "Tick240", "240", 269f, 40f,  40f, 40f, 13, new Color(0.85f, 0.85f, 0.85f, 0.9f));
            CreateF19Text(root2019.transform, "Tick300", "300", 315f, 153f, 40f, 40f, 13, new Color(0.85f, 0.85f, 0.85f, 0.9f));
            CreateF19Text(root2019.transform, "Tick360", "360", 269f, 266f, 40f, 40f, 13, new Color(0.85f, 0.85f, 0.85f, 0.9f));

            l19SpeedText = CreateF19Text(root2019.transform, "SpeedVal", "0", 0f, 86f, 346f, 80f, 52, Color.white);
            CreateF19Text(root2019.transform, "SpeedUnit", "KMH", 0f, 132f, 346f, 44f, 14, new Color(0.78f, 0.78f, 0.78f, 0.95f));

            l19RpmText = CreateF19Text(root2019.transform, "RpmVal", "0", 0f, 180f, 346f, 30f, 22, Color.white);
            CreateF19Text(root2019.transform, "RpmUnit", "RPM", 0f, 204f, 346f, 26f, 12, new Color(0.75f, 0.75f, 0.75f, 0.9f));

            l19DrsText = CreateF19Text(root2019.transform, "DrsLabel", "DRS", 0f, 259f, 346f, 26f, 15, new Color(0.55f, 0.55f, 0.55f, 0.9f));

            CreateF19Text(root2019.transform, "GearLabel", "GEAR", 122f, 294f, 64f, 44f, 13, new Color(0.78f, 0.78f, 0.78f, 0.95f));
            l19GearText = CreateF19Text(root2019.transform, "GearVal", "N", 176f, 289f, 50f, 50f, 32, Color.white);
        }

        private Text CreateF19Text(Transform parent, string name, string initial, float x, float yTop, float w, float h, int fontSize, Color col)
        {
            GameObject go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Text));
            go.transform.SetParent(parent, false);
            RectTransform rt = go.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 1f);
            rt.anchoredPosition = new Vector2(x, -yTop);
            rt.sizeDelta = new Vector2(w, h);

            Text t = go.GetComponent<Text>();
            t.font = f1RegularFont;
            t.text = initial;
            t.fontSize = fontSize;
            t.color = col;
            t.alignment = TextAnchor.MiddleCenter;
            t.raycastTarget = false;
            return t;
        }

        private void UpdateF1_2019_21()
        {
            float kph = Mathf.Max(0f, vehiclePhysics.SpeedKph);
            int spdSlice = Mathf.Clamp(Mathf.RoundToInt(kph * 0.5f), 0, 200);
            l19Speed.SetSlice(4 + spdSlice);

            int thSlice = Mathf.Clamp(Mathf.RoundToInt(vehiclePhysics.Throttle * 100f), 0, 100);
            l19Throttle.SetSlice(205 + thSlice);

            l19Brake.SetLayerVisible(vehiclePhysics.Brake > 0.02f);

            bool drsOn = vehiclePhysics.AeroMode == ActiveAeroMode.XModeLowDrag;
            l19Drs.SetLayerVisible(drsOn);
            Color drsTargetCol = drsOn ? new Color(0.20f, 1.0f, 0.42f, 1f) : new Color(0.45f, 0.45f, 0.45f, 0.75f);
            if (l19DrsText.color != drsTargetCol)
                l19DrsText.color = drsTargetCol;

            int spdInt = Mathf.Clamp(Mathf.RoundToInt(kph), 0, 400);
            if (spdInt != last19Speed)
            {
                last19Speed = spdInt;
                l19SpeedText.text = spdInt.ToString();
            }

            int rpmInt = Mathf.Clamp(Mathf.RoundToInt(vehiclePhysics.EngineRpm / 10f) * 10, 0, 20000);
            if (rpmInt != last19Rpm)
            {
                last19Rpm = rpmInt;
                l19RpmText.text = rpmInt.ToString();
            }

            int g = vehiclePhysics.Gear;
            if (g != last19Gear)
            {
                last19Gear = g;
                l19GearText.text = vehiclePhysics.GearDisplay;
            }
        }
    }
}
