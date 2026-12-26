using UnityEngine;
using Aether.Hud;
using UnityEngine.EventSystems;
using UnityEngine.UI;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace Aether.Driving
{
    /// <summary>
    /// Real F1-Game Style ERS / Boost Strat Mode Button with Live Radial Battery SoC Gauge.
    /// - Tap to cycle: HARVEST (Green) -> BALANCED (Teal) -> DEPLOY/ATTACK (Amber) -> OVERTAKE/MOM (Crimson 350kW).
    /// - Automatically binds to an existing "BoostButton" / "ErsButton" sprite in your scene if present,
    ///   or creates a crisp, native-resolution carbon F1 steering-wheel Boost Button above your right-thumb pedal.
    /// - Keyboard: Press 'E' to cycle strat modes, or hold 'Left Shift' for temporary instant Overtake override.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class W17BoostButtonController : MonoBehaviour
    {
        [Header("Core References (Auto-wired)")]
        [SerializeField] private AetherVehiclePhysics vehiclePhysics;
        [SerializeField] private W17MobileHapticsController hapticsController;

        [Header("Optional Custom Scene Button Sprite (Auto-detected if left empty)")]
        [SerializeField] private GameObject customBoostButtonObject;

        [Header("Layout (1920x1080 Reference)")]
        [SerializeField] private Vector2 buttonAnchoredPosition = new Vector2(-115f, 505f);
        [SerializeField] private float buttonDiameterPx = 148f;

        private static readonly Color ColHarvest  = new Color(0.00f, 0.90f, 0.46f, 1f); // Emerald Green
        private static readonly Color ColBalanced = new Color(0.00f, 0.824f, 0.745f, 1f); // Mercedes Teal
        private static readonly Color ColDeploy   = new Color(1.00f, 0.70f, 0.00f, 1f); // Electric Amber
        private static readonly Color ColOvertake = new Color(1.00f, 0.09f, 0.27f, 1f); // Hot Crimson
        private static readonly Color ColQuali    = new Color(0.76f, 0.25f, 1.00f, 1f); // Purple Hotlap
        private static readonly Color ColLowBatt  = new Color(1.00f, 0.32f, 0.12f, 1f);

        private GameObject canvasGo;
        private RectTransform buttonRect;
        private Image buttonBaseImage;
        private Image socRingFillImage;
        private Image socRingBgImage;
        private Text modeLabelText;
        private Text socPercentText;

        private ErsDeployMode lastShownMode = (ErsDeployMode)(-1);
        private int lastShownSocPct = int.MinValue;
        private int lastSocFillQuant = -1;
        private int lastRingColorKey = -1;
        private bool lastBtnWasOvertake;
        private readonly System.Collections.Generic.List<Sprite> createdFallbackSprites = new System.Collections.Generic.List<Sprite>(4);
        private float punchScale = 1f;
        private bool shiftOverrideActive;
        private ErsDeployMode preShiftMode = ErsDeployMode.Balanced;

        public void AssignVehicle(AetherVehiclePhysics physics) => vehiclePhysics = physics;

        private void Awake()
        {
            if (vehiclePhysics == null)
                vehiclePhysics = GetComponent<AetherVehiclePhysics>(); if (vehiclePhysics == null) vehiclePhysics = FindAnyObjectByType<AetherVehiclePhysics>();
            if (hapticsController == null)
                hapticsController = GetComponent<W17MobileHapticsController>(); if (hapticsController == null) hapticsController = FindAnyObjectByType<W17MobileHapticsController>();
        }

        private void Start()
        {
            if (customBoostButtonObject == null)
                customBoostButtonObject = FindCustomSceneBoostButton();

            if (customBoostButtonObject != null)
                BindExistingBoostButton(customBoostButtonObject);
            else
                BuildDefaultBoostButtonUi();

            RefreshModeVisuals(force: true);
        }

        private void OnDisable()
        {
            if (shiftOverrideActive && vehiclePhysics != null)
            {
                shiftOverrideActive = false;
                vehiclePhysics.SetErsDeployMode(preShiftMode);
            }
        }

        private void OnDestroy()
        {
            for (int i = 0; i < createdFallbackSprites.Count; i++)
                if (createdFallbackSprites[i] != null) Destroy(createdFallbackSprites[i]);
            createdFallbackSprites.Clear();
            if (canvasGo != null) Destroy(canvasGo);
        }

        private void Update()
        {
            if (vehiclePhysics == null || Time.timeScale <= 0.01f) return;

            HandleKeyboardShortcuts();
            RefreshModeVisuals(force: false);

            // Smooth tactile button press punch recovery
            if (buttonRect != null && Mathf.Abs(punchScale - 1f) > 0.001f)
            {
                punchScale = Mathf.Lerp(punchScale, 1f, 1f - Mathf.Exp(-18f * Time.unscaledDeltaTime));
                buttonRect.localScale = new Vector3(punchScale, punchScale, 1f);
            }
        }

        public void OnBoostButtonPressed()
        {
            if (vehiclePhysics == null || Time.timeScale <= 0.01f) return;

            vehiclePhysics.CycleErsDeployMode();
            punchScale = 0.86f;
            if (hapticsController != null)
                hapticsController.TriggerOneShot(16, 130);

            RefreshModeVisuals(force: true);
        }

        private void HandleKeyboardShortcuts()
        {
            bool cyclePressed = false;
            bool shiftHeld = false;

#if ENABLE_INPUT_SYSTEM
            if (Keyboard.current != null)
            {
                if (Keyboard.current.eKey.wasPressedThisFrame) cyclePressed = true;
                if (Keyboard.current.leftShiftKey.isPressed) shiftHeld = true;
            }
#endif
#if ENABLE_LEGACY_INPUT_MANAGER
            if (Input.GetKeyDown(KeyCode.E)) cyclePressed = true;
            if (Input.GetKey(KeyCode.LeftShift)) shiftHeld = true;
#endif

            if (cyclePressed)
            {
                OnBoostButtonPressed();
            }

            // Hold Left Shift = temporary instant Overtake (like F1 game overtake paddle)
            if (shiftHeld && !shiftOverrideActive)
            {
                shiftOverrideActive = true;
                preShiftMode = vehiclePhysics.ErsMode;
                if (preShiftMode != ErsDeployMode.Overtake)
                    vehiclePhysics.SetErsDeployMode(ErsDeployMode.Overtake);
            }
            else if (!shiftHeld && shiftOverrideActive)
            {
                shiftOverrideActive = false;
                if (vehiclePhysics.ErsMode == ErsDeployMode.Overtake && preShiftMode != ErsDeployMode.Overtake)
                    vehiclePhysics.SetErsDeployMode(preShiftMode);
            }
        }

        private void RefreshModeVisuals(bool force)
        {
            if (vehiclePhysics == null) return;

            ErsDeployMode mode = vehiclePhysics.ErsMode;
            float soc = Mathf.Clamp01(vehiclePhysics.BatterySoC);
            Color modeCol = GetModeColor(mode);

            if (force || mode != lastShownMode)
            {
                lastShownMode = mode;
                if (modeLabelText != null)
                {
                    modeLabelText.text = GetModeShortLabel(mode);
                    modeLabelText.color = modeCol;
                }
            }

            if (socPercentText != null)
            {
                int pct = Mathf.RoundToInt(soc * 100f);
                if (force || pct != lastShownSocPct)
                {
                    lastShownSocPct = pct;
                    socPercentText.text = $"{pct}%";
                    socPercentText.color = soc < 0.12f ? ColLowBatt : new Color(0.92f, 0.96f, 0.99f, 0.94f);
                }
            }

            if (socRingFillImage != null)
            {
                int fillQuant = Mathf.RoundToInt(soc * 200f);
                if (force || fillQuant != lastSocFillQuant)
                {
                    lastSocFillQuant = fillQuant;
                    socRingFillImage.fillAmount = soc;
                }

                bool lowSoc = soc < 0.10f;
                bool pulseActive = mode == ErsDeployMode.Overtake || lowSoc;
                int colorKey = (lowSoc ? 100 : (int)mode) * 1000 + (pulseActive ? Mathf.RoundToInt(Time.unscaledTime * 30f) : 0);
                if (force || colorKey != lastRingColorKey)
                {
                    lastRingColorKey = colorKey;
                    float pulse = mode == ErsDeployMode.Overtake
                        ? 0.72f + 0.28f * Mathf.Sin(Time.unscaledTime * 11f)
                        : (lowSoc ? 0.55f + 0.45f * Mathf.Sin(Time.unscaledTime * 9f) : 1f);
                    Color ringCol = lowSoc ? ColLowBatt : modeCol;
                    ringCol.a = pulse;
                    socRingFillImage.color = ringCol;
                }
            }

            if (buttonBaseImage != null)
            {
                bool isOvertake = mode == ErsDeployMode.Overtake;
                if (force || isOvertake || lastBtnWasOvertake)
                {
                    lastBtnWasOvertake = isOvertake;
                    buttonBaseImage.color = isOvertake
                        ? Color.Lerp(Color.white, new Color(1f, 0.78f, 0.82f, 1f), 0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * 11f))
                        : Color.white;
                }
            }
        }

        private static string GetModeShortLabel(ErsDeployMode mode)
        {
            return mode switch
            {
                ErsDeployMode.Harvest  => "HARVEST",
                ErsDeployMode.Balanced => "BALANCED",
                ErsDeployMode.Attack   => "DEPLOY",
                ErsDeployMode.Overtake => "OVERTAKE",
                ErsDeployMode.Quali    => "HOTLAP",
                _ => "BALANCED"
            };
        }

        private static Color GetModeColor(ErsDeployMode mode)
        {
            return mode switch
            {
                ErsDeployMode.Harvest  => ColHarvest,
                ErsDeployMode.Balanced => ColBalanced,
                ErsDeployMode.Attack   => ColDeploy,
                ErsDeployMode.Overtake => ColOvertake,
                ErsDeployMode.Quali    => ColQuali,
                _ => ColBalanced
            };
        }

        private void BindExistingBoostButton(GameObject existing)
        {
            buttonRect = existing.GetComponent<RectTransform>();
            buttonBaseImage = existing.GetComponent<Image>();
            Button btn = existing.GetComponent<Button>(); if (btn == null) btn = existing.AddComponent<Button>();
            btn.onClick.RemoveListener(OnBoostButtonPressed);
            btn.onClick.AddListener(OnBoostButtonPressed);

            // Add radial SoC ring + crisp mode/percentage overlay on top of user's custom sprite
            AttachOverlayElements(existing.transform);
        }

        private void BuildDefaultBoostButtonUi()
        {
            canvasGo = new GameObject("W17_BoostButtonCanvas");
            Canvas canvas = canvasGo.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 65; // Above CMRT HUD, below Pause Menu (120)

            CanvasScaler scaler = canvasGo.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;
            canvasGo.AddComponent<GraphicRaycaster>();

            GameObject safeRoot = new GameObject("SafeArea");
            safeRoot.transform.SetParent(canvasGo.transform, false);
            RectTransform safeRt = safeRoot.AddComponent<RectTransform>();
            Rect sa = Screen.safeArea;
            float sw = Mathf.Max(1f, Screen.width);
            float sh = Mathf.Max(1f, Screen.height);
            safeRt.anchorMin = new Vector2(sa.x / sw, sa.y / sh);
            safeRt.anchorMax = new Vector2((sa.x + sa.width) / sw, (sa.y + sa.height) / sh);
            safeRt.offsetMin = Vector2.zero;
            safeRt.offsetMax = Vector2.zero;

            GameObject btnGo = new GameObject("BoostButton");
            btnGo.transform.SetParent(safeRoot.transform, false);
            buttonRect = btnGo.AddComponent<RectTransform>();
            buttonRect.anchorMin = new Vector2(1f, 0f);
            buttonRect.anchorMax = new Vector2(1f, 0f);
            buttonRect.pivot = new Vector2(0.5f, 0.5f);
            buttonRect.anchoredPosition = buttonAnchoredPosition;
            buttonRect.sizeDelta = new Vector2(buttonDiameterPx, buttonDiameterPx);

            buttonBaseImage = btnGo.AddComponent<Image>();
            Sprite btnSprite = LoadSprite("W17_UI/w17_boost_button");
            if (btnSprite != null) buttonBaseImage.sprite = btnSprite;
            else buttonBaseImage.color = new Color(0.09f, 0.11f, 0.14f, 0.94f);
            buttonBaseImage.preserveAspect = true;

            Button btn = btnGo.AddComponent<Button>();
            btn.targetGraphic = buttonBaseImage;
            btn.transition = Selectable.Transition.None;
            btn.onClick.AddListener(OnBoostButtonPressed);

            AttachOverlayElements(btnGo.transform);
        }

        private void AttachOverlayElements(Transform parent)
        {
            Sprite ringSprite = LoadSprite("W17_UI/w17_boost_ring");
            Font bold = CmrtHudTheme.ArchivoBoldFont;

            if (ringSprite != null)
            {
                // Dark background ring track
                GameObject bgRingGo = new GameObject("SoC_RingBg");
                bgRingGo.transform.SetParent(parent, false);
                RectTransform bgrt = bgRingGo.AddComponent<RectTransform>();
                bgrt.anchorMin = Vector2.zero; bgrt.anchorMax = Vector2.one;
                bgrt.offsetMin = Vector2.zero; bgrt.offsetMax = Vector2.zero;
                socRingBgImage = bgRingGo.AddComponent<Image>();
                socRingBgImage.sprite = ringSprite;
                socRingBgImage.color = new Color(0.12f, 0.15f, 0.19f, 0.72f);
                socRingBgImage.raycastTarget = false;

                // Live radial 360 battery fill ring
                GameObject fillRingGo = new GameObject("SoC_RingFill");
                fillRingGo.transform.SetParent(parent, false);
                RectTransform frt = fillRingGo.AddComponent<RectTransform>();
                frt.anchorMin = Vector2.zero; frt.anchorMax = Vector2.one;
                frt.offsetMin = Vector2.zero; frt.offsetMax = Vector2.zero;
                socRingFillImage = fillRingGo.AddComponent<Image>();
                socRingFillImage.sprite = ringSprite;
                socRingFillImage.type = Image.Type.Filled;
                socRingFillImage.fillMethod = Image.FillMethod.Radial360;
                socRingFillImage.fillOrigin = (int)Image.Origin360.Top;
                socRingFillImage.fillClockwise = true;
                socRingFillImage.fillAmount = 0.85f;
                socRingFillImage.raycastTarget = false;
            }

            // Mode text pill near bottom of button
            GameObject modeGo = new GameObject("ModeLabel");
            modeGo.transform.SetParent(parent, false);
            RectTransform mrt = modeGo.AddComponent<RectTransform>();
            mrt.anchorMin = new Vector2(0.08f, 0.14f);
            mrt.anchorMax = new Vector2(0.92f, 0.34f);
            mrt.offsetMin = Vector2.zero; mrt.offsetMax = Vector2.zero;
            modeLabelText = modeGo.AddComponent<Text>();
            modeLabelText.font = bold;
            modeLabelText.fontSize = 19;
            modeLabelText.alignment = TextAnchor.MiddleCenter;
            modeLabelText.raycastTarget = false;
            Outline ol = modeGo.AddComponent<Outline>();
            ol.effectColor = new Color(0f, 0f, 0f, 0.9f);
            ol.effectDistance = new Vector2(1.5f, -1.5f);

            // Live battery % badge right below the button
            GameObject pctGo = new GameObject("SoC_Percent");
            pctGo.transform.SetParent(parent, false);
            RectTransform prt = pctGo.AddComponent<RectTransform>();
            prt.anchorMin = new Vector2(0.10f, -0.22f);
            prt.anchorMax = new Vector2(0.90f, -0.01f);
            prt.offsetMin = Vector2.zero; prt.offsetMax = Vector2.zero;
            socPercentText = pctGo.AddComponent<Text>();
            socPercentText.font = bold;
            socPercentText.fontSize = 20;
            socPercentText.alignment = TextAnchor.MiddleCenter;
            socPercentText.raycastTarget = false;
            Outline pol = pctGo.AddComponent<Outline>();
            pol.effectColor = new Color(0f, 0f, 0f, 0.9f);
            pol.effectDistance = new Vector2(1.5f, -1.5f);
        }

        private Sprite LoadSprite(string resourcePath)
        {
            Sprite sp = Resources.Load<Sprite>(resourcePath);
            if (sp != null) return sp;
            Texture2D tex = Resources.Load<Texture2D>(resourcePath);
            if (tex == null) return null;
            Sprite created = Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f), 100f);
            createdFallbackSprites.Add(created);
            return created;
        }

        private static GameObject FindCustomSceneBoostButton()
        {
            string[] names = { "BoostButton", "Boost_Button", "ErsButton", "ERS_Button", "OvertakeButton" };
            RectTransform[] all = FindObjectsByType<RectTransform>(FindObjectsSortMode.None);
            for (int i = 0; i < all.Length; i++)
            {
                string n = all[i].name.Trim();
                for (int k = 0; k < names.Length; k++)
                {
                    if (string.Equals(n, names[k], System.StringComparison.OrdinalIgnoreCase))
                        return all[i].gameObject;
                }
            }
            return null;
        }
    }
}
