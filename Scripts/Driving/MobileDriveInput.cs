using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.InputSystem.UI;
#endif

namespace Aether.Driving
{
    [DisallowMultipleComponent]
    public sealed class MobileDriveInput : MonoBehaviour
    {
        public enum TiltAxis
        {
            DeviceX,
            DeviceY,
            Auto
        }

        [Header("Touch Pedals (Auto-Maps to AcceleratorButton & BrakeButton Sprites)")]
        [SerializeField] private RectTransform throttleArea;
        [SerializeField] private RectTransform brakeArea;
        [SerializeField] private PedalButton throttlePedalButton;
        [SerializeField] private PedalButton brakePedalButton;
        [Tooltip("When false (recommended), tapping anywhere on fallback pedal areas smoothly ramps to 100%. Enable for vertical slide modulation.")]
        [SerializeField] private bool progressiveSlidePedals = false;
        [SerializeField, Range(0.02f, 0.25f)] private float pedalDeadZoneBottom = 0.06f;
        [SerializeField, Range(0.70f, 0.98f)] private float pedalFullPressTop = 0.92f;
        [SerializeField, Min(1f)] private float pedalRampUpRatePerS = 5.2f;
        [SerializeField, Min(1f)] private float pedalReleaseRatePerS = 15f;
        [SerializeField] private bool hapticsOnPedalPress = false;

        [Header("2026 F1 Cockpit Touch Controls (Optional)")]
        [SerializeField] private RectTransform activeAeroButtonArea;
        [SerializeField] private RectTransform manualOverrideButtonArea;
        [SerializeField] private RectTransform tractionControlButtonArea;
        [SerializeField] private RectTransform ersModeButtonArea;
        [SerializeField] private RectTransform pitLimiterButtonArea;
        [SerializeField] private RectTransform calibrateTiltButtonArea;

        [Header("Smooth Tilt & Analog Steering (Synced to 360 Lock)")]
        [SerializeField] private TiltAxis tiltAxis = TiltAxis.Auto;
        [Tooltip("When false (default), tilt sensors only drive steering on mobile devices so desktop/laptop sensors never hijack keyboard steering.")]
        [SerializeField] private bool allowTiltOnDesktop = false;
        [Tooltip("Tilt angle in degrees required for full steering lock. 32-38 deg feels responsive yet forgiving.")]
        [SerializeField, Range(12f, 55f)] private float fullSteerTiltDegrees = 34.5f;

        public void SetTiltSensitivityScale(float sensitivityScale)
        {
            if (!IsFinite(sensitivityScale)) return;
            // Higher sensitivity -> smaller tilt angle needed for full lock (0.5x..1.8x -> 50 deg..19 deg)
            float clamped = Mathf.Clamp(sensitivityScale, 0.5f, 1.8f);
            fullSteerTiltDegrees = Mathf.Clamp(34.5f / clamped, 19f, 52f);
        }

        public void ApplyControlSetup(in W17CarSetupData setup)
        {
            SetTiltSensitivityScale(setup.tiltSensitivity);
            steeringDeadZone = Mathf.Clamp(setup.steeringDeadZone, 0f, 0.20f);
            steeringNonLinearityExpo = Mathf.Clamp(setup.steeringExpo, 0.8f, 2.8f);
            steeringResponse = Mathf.Clamp(setup.steeringResponse, 3f, 30f);
            pedalDeadZoneBottom = Mathf.Clamp(setup.throttleDeadZoneBottom, 0f, 0.25f);
            pedalFullPressTop = Mathf.Clamp(setup.throttleDeadZoneTop, 0.70f, 1.0f);

            PedalButton.PedalInputMode mode = (PedalButton.PedalInputMode)Mathf.Clamp(setup.pedalInputMode, 0, 2);
            if (throttlePedalButton != null)
            {
                throttlePedalButton.inputMode = mode;
                throttlePedalButton.responseGamma = Mathf.Clamp(setup.throttleGamma, 0.6f, 2.6f);
                throttlePedalButton.deadZoneBottom = Mathf.Clamp(setup.throttleDeadZoneBottom, 0f, 0.25f);
                throttlePedalButton.deadZoneTop = Mathf.Clamp(setup.throttleDeadZoneTop, 0.70f, 1.0f);
            }
            if (brakePedalButton != null)
            {
                brakePedalButton.inputMode = mode;
                brakePedalButton.responseGamma = Mathf.Clamp(setup.brakeGamma, 0.6f, 2.6f);
                brakePedalButton.deadZoneBottom = Mathf.Clamp(setup.brakeDeadZoneBottom, 0f, 0.25f);
                brakePedalButton.deadZoneTop = Mathf.Clamp(setup.brakeDeadZoneTop, 0.70f, 1.0f);
            }
        }
        [SerializeField, Range(0.25f, 2.5f)] private float steeringSensitivity = 1.0f;
        [SerializeField, Range(0f, 0.2f)] private float steeringDeadZone = 0.085f;
        [Tooltip("Higher expo = calmer center on straights & fast sweepers, smooth ramp to full 360 lock in hairpins.")]
        [SerializeField, Range(1f, 2.8f)] private float steeringNonLinearityExpo = 1.50f;
        [Tooltip("Low-pass cutoff (Hz) on raw phone gravity/accelerometer to remove hand micro-jitter and pedal-tap shake.")]
        [SerializeField, Range(3f, 30f)] private float tiltLowPassHz = 6.5f;
        [Tooltip("Final steering smoothing speed (1/s). 7.5-10 feels weighty, realistic, and forgiving on mobile.")]
        [SerializeField, Min(0f)] private float steeringResponse = 8.2f;
        [SerializeField] private bool autoInvertForLandscapeOrientation = true;
        [SerializeField] private bool rawAnalogSteeringForSimRig;
        [SerializeField] private bool invertSteering;

        [Header("Keyboard Progressive Steering (Editor / PC)")]
        [SerializeField] private bool enableGamepadInput = true;
        [SerializeField] private bool enableKeyboardFallback = true;
        [SerializeField, Min(0.5f)] private float keyboardSteerRatePerS = 2.20f;
        [SerializeField, Min(0.5f)] private float keyboardSteerReturnRatePerS = 6.8f;
        [SerializeField] private bool speedSensitiveKeyboardRate = true;

        private Camera throttleCamera;
        private Camera brakeCamera;
        private Camera aeroCamera;
        private Camera overrideCamera;
        private Camera tractionControlCamera;
        private Camera ersModeCamera;
        private Camera pitLimiterCamera;
        private Camera calibrateCamera;

#if ENABLE_INPUT_SYSTEM
        private GravitySensor gravitySensor;
        private Accelerometer accelerometerSensor;
        private bool enabledGravityHere;
        private bool enabledAccelHere;
#endif
        private const int AutoCalibSampleCount = 16;
        private const float AutoCalibSettleSeconds = 0.45f;
        private float calibSettleTimer;
        private bool warnedAboutUnavailableSensor;
        private bool hasCalibration;
        private bool calibrationRequested;
        private int calibrationSamplesRemaining;
        private float calibrationSum;
        private float neutralGravityAxis;
        private float filteredGravityAxis;
        private bool hasFilteredGravity;
        private TiltAxis resolvedAutoAxis = TiltAxis.DeviceY;
        private bool hasScreenOrientation;
        private ScreenOrientation lastScreenOrientation;
        private ScreenOrientation pendingOrientation;
        private float orientDebounceTimer;

        private float keyboardSteeringState;
        private float linearThrottleRamp;
        private float linearBrakeRamp;
        private float currentVehicleSpeedMps;
        private bool wasThrottlePressed;
        private bool wasBrakePressed;
        private bool wasAeroButtonPressed;
        private bool wasTcButtonPressed;
        private bool wasErsButtonPressed;
        private bool wasPitLimiterButtonPressed;
        private bool wasCalibrateButtonPressed;
        private bool activeAeroToggleState;
        private bool manualOverrideExternalHold;
        private bool pendingTractionControlCycle;
        private bool pendingErsModeCycle;
        private bool pendingPitLimiterToggle;
        private int pendingShiftDelta;
        private float pendingBrakeBiasDelta;

        // Cached visuals for the 6 top-left cockpit touch buttons (zero-GC live feedback)
        private Image aeroBtnImg, overrideBtnImg, tcBtnImg, ersBtnImg, pitBtnImg, calBtnImg;
        private Text tcBtnTxt, ersBtnTxt, pitBtnTxt, aeroBtnTxt;
        private Color aeroBaseCol, overrideBaseCol, tcBaseCol, ersBaseCol, pitBaseCol, calBaseCol;
        private float tcFlashTimer, ersFlashTimer, calFlashTimer;
        private bool warnedNoTiltOnCalClick;
        private int lastVisualBtnHash = int.MinValue;
        private bool hasWarnedMissingBtn;

        public float Throttle { get; private set; }
        public float Brake { get; private set; }
        public float Steering { get; private set; }
        public bool ActiveAeroRequested => activeAeroToggleState;
        public bool ManualOverrideRequested { get; private set; }
        public float SteeringSensitivity => steeringSensitivity;
        public bool IsSteeringCalibrated => hasCalibration;
        public bool HasTiltSensorActive =>
#if ENABLE_INPUT_SYSTEM
            (gravitySensor != null && gravitySensor.enabled) ||
            (accelerometerSensor != null && accelerometerSensor.enabled) ||
#endif
            (Application.isMobilePlatform && SystemInfo.supportsAccelerometer);

        public void SetVehicleSpeedMps(float speedMps)
        {
            if (IsFinite(speedMps) && speedMps >= 0f)
            {
                currentVehicleSpeedMps = speedMps;
            }
        }

        public void AssignPedalButtons(PedalButton acceleratorBtn, PedalButton brakeBtn, bool useProgressiveSlide = false)
        {
            if (acceleratorBtn != null)
            {
                throttlePedalButton = acceleratorBtn;
                throttleArea = acceleratorBtn.GetComponent<RectTransform>();
            }
            if (brakeBtn != null)
            {
                brakePedalButton = brakeBtn;
                brakeArea = brakeBtn.GetComponent<RectTransform>();
            }
            progressiveSlidePedals = useProgressiveSlide;
            EnsurePedalRaycastable(throttlePedalButton, throttleArea);
            EnsurePedalRaycastable(brakePedalButton, brakeArea);
            CacheUiCameras();
        }

        public void AssignTouchControls(
            RectTransform throttle,
            RectTransform brake,
            RectTransform aero = null,
            RectTransform manualOverride = null,
            RectTransform tc = null,
            RectTransform ers = null,
            RectTransform pit = null,
            RectTransform calibrate = null)
        {
            if (throttle != null)
            {
                throttleArea = throttle;
                PedalButton pb = throttle.GetComponent<PedalButton>();
                if (pb != null) throttlePedalButton = pb;
            }
            if (brake != null)
            {
                brakeArea = brake;
                PedalButton pb = brake.GetComponent<PedalButton>();
                if (pb != null) brakePedalButton = pb;
            }
            activeAeroButtonArea = aero;
            manualOverrideButtonArea = manualOverride;
            tractionControlButtonArea = tc;
            ersModeButtonArea = ers;
            pitLimiterButtonArea = pit;
            calibrateTiltButtonArea = calibrate;
            EnsurePedalRaycastable(throttlePedalButton, throttleArea);
            EnsurePedalRaycastable(brakePedalButton, brakeArea);
            CacheCockpitButtonVisuals();
            CacheUiCameras();
        }

        public void AutoResolveAllTouchControls()
        {
            AutoResolveScenePedalSprites();
            EnsurePedalRaycastable(throttlePedalButton, throttleArea);
            EnsurePedalRaycastable(brakePedalButton, brakeArea);
            CacheCockpitButtonVisuals();
            CacheUiCameras();
        }

        private void Awake()
        {
            EnsureRuntimeEventSystem();
            AutoResolveAllTouchControls();
        }

        private void OnEnable()
        {
            EnsureRuntimeEventSystem();
            AutoResolveAllTouchControls();
            RefreshMotionSensors();
        }

        private static void EnsureRuntimeEventSystem()
        {
            EventSystem es = FindAnyObjectByType<EventSystem>(FindObjectsInactive.Include);
            if (es == null)
            {
                GameObject esGo = new GameObject("EventSystem");
                es = esGo.AddComponent<EventSystem>();
            }
            else if (!es.gameObject.activeSelf)
            {
                es.gameObject.SetActive(true);
            }
            es.enabled = true;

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
            if (legacyMod == null)
                legacyMod = es.gameObject.AddComponent<StandaloneInputModule>();
            legacyMod.enabled = true;
#endif
        }

        private static void EnsurePedalRaycastable(PedalButton pb, RectTransform area)
        {
            GameObject go = pb != null ? pb.gameObject : (area != null ? area.gameObject : null);
            if (go == null) return;
            Image img = go.GetComponent<Image>();
            if (img != null) img.raycastTarget = true;
            Canvas canvas = go.GetComponentInParent<Canvas>(true);
            if (canvas != null)
            {
                GraphicRaycaster gr = canvas.GetComponent<GraphicRaycaster>();
                if (gr == null) gr = canvas.gameObject.AddComponent<GraphicRaycaster>();
                gr.enabled = true;
            }
        }

        private void AutoResolveScenePedalSprites()
        {
            if (throttleArea == null && throttlePedalButton == null)
            {
                GameObject accelObj = FindObjectByNames("AcceleratorButton", "Accelerator_Button", "ThrottleButton", "ThrottlePedalZone");
                if (accelObj != null)
                {
                    throttleArea = accelObj.GetComponent<RectTransform>();
                    throttlePedalButton = accelObj.GetComponent<PedalButton>();
                }
            }
            else if (throttleArea != null && throttlePedalButton == null)
            {
                throttlePedalButton = throttleArea.GetComponent<PedalButton>();
            }

            if (throttlePedalButton != null && throttleArea == null)
                throttleArea = throttlePedalButton.GetComponent<RectTransform>();

            if (brakeArea == null && brakePedalButton == null)
            {
                GameObject brakeObj = FindObjectByNames("BrakeButton", "Brake_Button", "BrakePedalZone");
                if (brakeObj != null)
                {
                    brakeArea = brakeObj.GetComponent<RectTransform>();
                    brakePedalButton = brakeObj.GetComponent<PedalButton>();
                }
            }
            else if (brakeArea != null && brakePedalButton == null)
            {
                brakePedalButton = brakeArea.GetComponent<PedalButton>();
            }

            if (brakePedalButton != null && brakeArea == null)
                brakeArea = brakePedalButton.GetComponent<RectTransform>();

            // Auto-resolve all 6 top-left cockpit buttons so dynamic car spawns or lost Inspector refs never break them
            if (activeAeroButtonArea == null)
                activeAeroButtonArea = FindRectByNames("Btn_ActiveAero", "ActiveAeroButton", "X_AERO", "AeroButton");
            if (manualOverrideButtonArea == null)
                manualOverrideButtonArea = FindRectByNames("Btn_ManualOverride", "ManualOverrideButton", "OvertakeButton", "Btn_Overtake");
            if (tractionControlButtonArea == null)
                tractionControlButtonArea = FindRectByNames("Btn_TC", "TCButton", "TractionControlButton");
            if (ersModeButtonArea == null)
                ersModeButtonArea = FindRectByNames("Btn_ERS", "ERSButton", "ErsButton");
            if (pitLimiterButtonArea == null)
                pitLimiterButtonArea = FindRectByNames("Btn_Pit", "PitButton", "PitLimiterButton");
            if (calibrateTiltButtonArea == null)
                calibrateTiltButtonArea = FindRectByNames("Btn_CalibrateTilt", "CalibrateTiltButton", "CalTiltButton");

            if (!hasWarnedMissingBtn &&
                activeAeroButtonArea == null && manualOverrideButtonArea == null &&
                tractionControlButtonArea == null && ersModeButtonArea == null &&
                pitLimiterButtonArea == null && calibrateTiltButtonArea == null)
            {
                hasWarnedMissingBtn = true;
            }
        }

        private void CacheCockpitButtonVisuals()
        {
            BindCockpitButtonVisual(activeAeroButtonArea, ref aeroBtnImg, ref aeroBtnTxt, ref aeroBaseCol);
            Text unusedOvrTxt = null;
            BindCockpitButtonVisual(manualOverrideButtonArea, ref overrideBtnImg, ref unusedOvrTxt, ref overrideBaseCol);
            BindCockpitButtonVisual(tractionControlButtonArea, ref tcBtnImg, ref tcBtnTxt, ref tcBaseCol);
            BindCockpitButtonVisual(ersModeButtonArea, ref ersBtnImg, ref ersBtnTxt, ref ersBaseCol);
            BindCockpitButtonVisual(pitLimiterButtonArea, ref pitBtnImg, ref pitBtnTxt, ref pitBaseCol);
            Text unusedCalTxt = null;
            BindCockpitButtonVisual(calibrateTiltButtonArea, ref calBtnImg, ref unusedCalTxt, ref calBaseCol);
            lastVisualBtnHash = int.MinValue;
        }

        private static void BindCockpitButtonVisual(RectTransform rt, ref Image img, ref Text txt, ref Color baseCol)
        {
            if (rt == null)
            {
                img = null;
                txt = null;
                return;
            }
            EnsurePedalRaycastable(null, rt);
            Image foundImg = rt.GetComponent<Image>();
            if (foundImg != null && foundImg != img)
            {
                img = foundImg;
                baseCol = foundImg.color;
                img.raycastTarget = true;
            }
            txt = rt.GetComponentInChildren<Text>(true);
            if (txt != null) txt.raycastTarget = false;
        }

        private static RectTransform FindRectByNames(params string[] names)
        {
            GameObject go = FindObjectByNames(names);
            return go != null ? go.GetComponent<RectTransform>() : null;
        }

        private static GameObject FindObjectByNames(params string[] names)
        {
            RectTransform[] allRects = FindObjectsByType<RectTransform>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            for (int i = 0; i < allRects.Length; i++)
            {
                string n = allRects[i].name;
                for (int k = 0; k < names.Length; k++)
                {
                    if (string.Equals(n, names[k], StringComparison.OrdinalIgnoreCase))
                    {
                        return allRects[i].gameObject;
                    }
                }
            }
            return null;
        }

        private void OnDisable()
        {
#if ENABLE_INPUT_SYSTEM
            if (enabledGravityHere && gravitySensor != null && gravitySensor.enabled)
                InputSystem.DisableDevice(gravitySensor);
            if (enabledAccelHere && accelerometerSensor != null && accelerometerSensor.enabled)
                InputSystem.DisableDevice(accelerometerSensor);

            enabledGravityHere = false;
            enabledAccelHere = false;
#endif
            Throttle = 0f;
            Brake = 0f;
            Steering = 0f;
            keyboardSteeringState = 0f;
            hasFilteredGravity = false;
            ManualOverrideRequested = false;
            activeAeroToggleState = false;
            manualOverrideExternalHold = false;
            wasThrottlePressed = false;
            wasBrakePressed = false;
            wasAeroButtonPressed = false;
            wasTcButtonPressed = false;
            wasErsButtonPressed = false;
            wasPitLimiterButtonPressed = false;
            wasCalibrateButtonPressed = false;
            pendingTractionControlCycle = false;
            pendingErsModeCycle = false;
            pendingPitLimiterToggle = false;
            calibrationRequested = false;
            calibrationSamplesRemaining = 0;
            calibrationSum = 0f;
            hasCalibration = false;
            hasScreenOrientation = false;
            lastScreenOrientation = default;
            pendingOrientation = default;
            orientDebounceTimer = 0f;
            calibSettleTimer = 0f;
            pendingShiftDelta = 0;
            pendingBrakeBiasDelta = 0f;
        }

        private void Update()
        {
            if (Time.timeScale <= 0.01f)
            {
                if (throttlePedalButton != null) throttlePedalButton.SetExternalScreenPoint(false, Vector2.zero);
                if (brakePedalButton != null) brakePedalButton.SetExternalScreenPoint(false, Vector2.zero);
                Throttle = 0f;
                Brake = 0f;
                Steering = 0f;
                ManualOverrideRequested = false;
                manualOverrideExternalHold = false;
                wasThrottlePressed = false;
                wasBrakePressed = false;
                wasAeroButtonPressed = false;
                wasTcButtonPressed = false;
                wasErsButtonPressed = false;
                wasPitLimiterButtonPressed = false;
                wasCalibrateButtonPressed = false;
                return;
            }

            float dt = Mathf.Clamp(Time.unscaledDeltaTime, 0.0001f, 0.05f);
            RefreshMotionSensors();
            UpdateInputs(dt);
        }

        public void SetSteeringSensitivity(float value)
        {
            if (IsFinite(value)) steeringSensitivity = Mathf.Clamp(value, 0.25f, 2.5f);
        }

        public void CalibrateSteering()
        {
            if (!HasTiltSensorActive) return;
            calibrationRequested = true;
            calibrationSamplesRemaining = AutoCalibSampleCount;
            calibrationSum = 0f;
        }

        public void SetPedalHaptics(bool enabled) => hapticsOnPedalPress = enabled;

        public void SetCockpitButtonVisualState(bool aeroActive, bool overtakeActive, bool pitActive, string tcLabel, string ersLabel)
        {
            float dt = Time.unscaledDeltaTime;
            if (tcFlashTimer > 0f) tcFlashTimer = Mathf.Max(0f, tcFlashTimer - dt);
            if (ersFlashTimer > 0f) ersFlashTimer = Mathf.Max(0f, ersFlashTimer - dt);
            if (calFlashTimer > 0f) calFlashTimer = Mathf.Max(0f, calFlashTimer - dt);

            bool tcFlashing = tcFlashTimer > 0f;
            bool ersFlashing = ersFlashTimer > 0f;
            bool calFlashing = calFlashTimer > 0f;

            int hash = (aeroActive ? 1 : 0) |
                       (overtakeActive ? 2 : 0) |
                       (pitActive ? 4 : 0) |
                       (tcFlashing ? 8 : 0) |
                       (ersFlashing ? 16 : 0) |
                       (calFlashing ? 32 : 0) |
                       ((tcLabel != null ? tcLabel.GetHashCode() : 0) << 6) ^
                       ((ersLabel != null ? ersLabel.GetHashCode() : 0) << 12);

            if (hash == lastVisualBtnHash) return;
            lastVisualBtnHash = hash;

            if (aeroBtnImg != null)
                aeroBtnImg.color = aeroActive ? new Color(0.05f, 0.92f, 0.45f, 0.88f) : aeroBaseCol;
            if (aeroBtnTxt != null)
                aeroBtnTxt.text = aeroActive ? "X-AERO ON" : "X-AERO";

            if (overrideBtnImg != null)
                overrideBtnImg.color = overtakeActive ? new Color(0.85f, 0.25f, 1.0f, 0.90f) : overrideBaseCol;

            if (tcBtnImg != null)
                tcBtnImg.color = tcFlashing ? new Color(1f, 0.85f, 0.18f, 0.90f) : tcBaseCol;
            if (tcBtnTxt != null && !string.IsNullOrEmpty(tcLabel))
                tcBtnTxt.text = $"TC:{tcLabel}";

            if (ersBtnImg != null)
                ersBtnImg.color = ersFlashing ? new Color(0.20f, 0.72f, 1.0f, 0.90f) : ersBaseCol;
            if (ersBtnTxt != null && !string.IsNullOrEmpty(ersLabel))
                ersBtnTxt.text = $"ERS:{ersLabel}";

            if (pitBtnImg != null)
                pitBtnImg.color = pitActive ? new Color(0.95f, 0.65f, 0.12f, 0.92f) : pitBaseCol;
            if (pitBtnTxt != null)
                pitBtnTxt.text = pitActive ? "PIT ON" : "PIT";

            if (calBtnImg != null)
                calBtnImg.color = calFlashing ? new Color(0.35f, 0.90f, 0.65f, 0.88f) : calBaseCol;
        }
        public void ToggleActiveAero() => activeAeroToggleState = !activeAeroToggleState;
        public void ForceCloseActiveAero() => activeAeroToggleState = false;
        public void SetManualOverrideHold(bool active) => manualOverrideExternalHold = active;
        public void RequestTractionControlCycle() => pendingTractionControlCycle = true;
        public void RequestErsModeCycle() => pendingErsModeCycle = true;
        public void RequestPitLimiterToggle() => pendingPitLimiterToggle = true;
        public void RequestUpshift() => pendingShiftDelta = 1;
        public void RequestDownshift() => pendingShiftDelta = -1;
        public void AdjustBrakeBias(float deltaPercent) => pendingBrakeBiasDelta += deltaPercent;

        public bool ConsumeTractionControlCycleRequest()
        {
            if (!pendingTractionControlCycle) return false;
            pendingTractionControlCycle = false;
            return true;
        }

        public bool ConsumeErsModeCycleRequest()
        {
            if (!pendingErsModeCycle) return false;
            pendingErsModeCycle = false;
            return true;
        }

        public bool ConsumePitLimiterToggleRequest()
        {
            if (!pendingPitLimiterToggle) return false;
            pendingPitLimiterToggle = false;
            return true;
        }

        public int ConsumeShiftRequest()
        {
            int delta = pendingShiftDelta;
            pendingShiftDelta = 0;
            return delta;
        }

        public float ConsumeBrakeBiasDelta()
        {
            float delta = pendingBrakeBiasDelta;
            pendingBrakeBiasDelta = 0f;
            return delta;
        }

        private void CacheUiCameras()
        {
            throttleCamera = ResolveEventCamera(throttleArea);
            brakeCamera = ResolveEventCamera(brakeArea);
            aeroCamera = ResolveEventCamera(activeAeroButtonArea);
            overrideCamera = ResolveEventCamera(manualOverrideButtonArea);
            tractionControlCamera = ResolveEventCamera(tractionControlButtonArea);
            ersModeCamera = ResolveEventCamera(ersModeButtonArea);
            pitLimiterCamera = ResolveEventCamera(pitLimiterButtonArea);
            calibrateCamera = ResolveEventCamera(calibrateTiltButtonArea);
        }

        private static Camera ResolveEventCamera(RectTransform area)
        {
            if (area == null) return null;
            Canvas canvas = area.GetComponentInParent<Canvas>();
            return canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay
                ? canvas.worldCamera
                : null;
        }

        private void RefreshMotionSensors()
        {
#if ENABLE_INPUT_SYSTEM
            GravitySensor currentGrav = GravitySensor.current;
            if (currentGrav != gravitySensor)
            {
                if (enabledGravityHere && gravitySensor != null && gravitySensor.enabled)
                    InputSystem.DisableDevice(gravitySensor);

                gravitySensor = currentGrav;
                enabledGravityHere = false;
                hasCalibration = false;
                hasFilteredGravity = false;
                calibrationRequested = false;
            }

            if (gravitySensor != null && !gravitySensor.enabled)
            {
                InputSystem.EnableDevice(gravitySensor);
                enabledGravityHere = gravitySensor.enabled;
            }

            if (gravitySensor == null || !gravitySensor.enabled)
            {
                Accelerometer currentAccel = Accelerometer.current;
                if (currentAccel != accelerometerSensor)
                {
                    if (enabledAccelHere && accelerometerSensor != null && accelerometerSensor.enabled)
                        InputSystem.DisableDevice(accelerometerSensor);

                    accelerometerSensor = currentAccel;
                    enabledAccelHere = false;
                    hasCalibration = false;
                    hasFilteredGravity = false;
                    calibrationRequested = false;
                }

                if (accelerometerSensor != null && !accelerometerSensor.enabled)
                {
                    InputSystem.EnableDevice(accelerometerSensor);
                    enabledAccelHere = accelerometerSensor.enabled;
                }
            }
#endif

            if (HasTiltSensorActive)
            {
                warnedAboutUnavailableSensor = false;
            }
            else if (Application.isMobilePlatform && !warnedAboutUnavailableSensor)
            {
                Debug.LogWarning(
                    "Tilt steering unavailable: neither GravitySensor nor Accelerometer enabled. " +
                    "Verify Project Settings > Player > Active Input Handling is set to Input System Package (New) or Both.",
                    this);
                warnedAboutUnavailableSensor = true;
            }
        }

        private void UpdateInputs(float deltaTime)
        {
            bool tiltAllowed = Application.isMobilePlatform || allowTiltOnDesktop;
            float analogSteering = tiltAllowed ? ReadTiltSteering(deltaTime) : 0f;
            bool hasAnalogSteer = tiltAllowed && HasTiltSensorActive && (hasCalibration && (Mathf.Abs(analogSteering) > 0.0005f || Application.isMobilePlatform));
            bool directAnalogPedals = false;

            bool hasTouchThrottle = false;
            float touchThrottle = 0f;
            bool throttleFromAnalogPedal = false;
            RectTransform effectiveThrottleRect = throttleArea != null ? throttleArea : (throttlePedalButton != null ? throttlePedalButton.GetComponent<RectTransform>() : null);
            bool directThrottleHit = TrySamplePedalArea(effectiveThrottleRect, throttleCamera, false, out float rectThrottle, out Vector2 throttleScreenPt);
            if (throttlePedalButton != null)
            {
                throttlePedalButton.SetExternalScreenPoint(directThrottleHit, throttleScreenPt);
                float analogVal = throttlePedalButton.AnalogValue;
                if (analogVal > 0.001f || throttlePedalButton.IsPressed)
                {
                    hasTouchThrottle = true;
                    touchThrottle = analogVal;
                    throttleFromAnalogPedal = true;
                }
            }
            else if (directThrottleHit)
            {
                hasTouchThrottle = true;
                touchThrottle = rectThrottle;
                throttleFromAnalogPedal = progressiveSlidePedals;
            }

            bool hasTouchBrake = false;
            float touchBrake = 0f;
            bool brakeFromAnalogPedal = false;
            RectTransform effectiveBrakeRect = brakeArea != null ? brakeArea : (brakePedalButton != null ? brakePedalButton.GetComponent<RectTransform>() : null);
            bool directBrakeHit = TrySamplePedalArea(effectiveBrakeRect, brakeCamera, false, out float rectBrake, out Vector2 brakeScreenPt);
            if (brakePedalButton != null)
            {
                brakePedalButton.SetExternalScreenPoint(directBrakeHit, brakeScreenPt);
                float analogVal = brakePedalButton.AnalogValue;
                if (analogVal > 0.001f || brakePedalButton.IsPressed)
                {
                    hasTouchBrake = true;
                    touchBrake = analogVal;
                    brakeFromAnalogPedal = true;
                }
            }
            else if (directBrakeHit)
            {
                hasTouchBrake = true;
                touchBrake = rectBrake;
                brakeFromAnalogPedal = progressiveSlidePedals;
            }

            float targetThrottle = hasTouchThrottle ? touchThrottle : 0f;
            float targetBrake = hasTouchBrake ? touchBrake : 0f;

            bool aeroButtonPressed = TrySamplePedalArea(activeAeroButtonArea, aeroCamera, true, out _, allowMouseAlongsideTouch: true);
            if (aeroButtonPressed && !wasAeroButtonPressed) activeAeroToggleState = !activeAeroToggleState;
            wasAeroButtonPressed = aeroButtonPressed;

            bool tcButtonPressed = TrySamplePedalArea(tractionControlButtonArea, tractionControlCamera, true, out _, allowMouseAlongsideTouch: true);
            if (tcButtonPressed && !wasTcButtonPressed)
            {
                pendingTractionControlCycle = true;
                tcFlashTimer = 0.20f;
            }
            wasTcButtonPressed = tcButtonPressed;

            bool ersButtonPressed = TrySamplePedalArea(ersModeButtonArea, ersModeCamera, true, out _, allowMouseAlongsideTouch: true);
            if (ersButtonPressed && !wasErsButtonPressed)
            {
                pendingErsModeCycle = true;
                ersFlashTimer = 0.20f;
            }
            wasErsButtonPressed = ersButtonPressed;

            bool pitButtonPressed = TrySamplePedalArea(pitLimiterButtonArea, pitLimiterCamera, true, out _, allowMouseAlongsideTouch: true);
            if (pitButtonPressed && !wasPitLimiterButtonPressed) pendingPitLimiterToggle = true;
            wasPitLimiterButtonPressed = pitButtonPressed;

            bool calButtonPressed = TrySamplePedalArea(calibrateTiltButtonArea, calibrateCamera, true, out _, allowMouseAlongsideTouch: true);
            if (calButtonPressed && !wasCalibrateButtonPressed)
            {
                calFlashTimer = 0.25f;
                if (!HasTiltSensorActive && !warnedNoTiltOnCalClick)
                {
                    warnedNoTiltOnCalClick = true;
                    Debug.Log("[MobileDriveInput] CAL TILT pressed, but no mobile tilt/gravity sensor is active on this device.");
                }
                CalibrateSteering();
            }
            wasCalibrateButtonPressed = calButtonPressed;

            bool touchOverride = TrySamplePedalArea(manualOverrideButtonArea, overrideCamera, false, out _, allowMouseAlongsideTouch: true);
            bool overrideActive = manualOverrideExternalHold || touchOverride;

#if ENABLE_INPUT_SYSTEM
            if (enableGamepadInput)
            {
                Gamepad pad = Gamepad.current;
                if (pad != null)
                {
                    float padThrottle = pad.rightTrigger.ReadValue();
                    float padBrake = pad.leftTrigger.ReadValue();
                    float padSteer = pad.leftStick.x.ReadValue();

                    if (padThrottle > targetThrottle) { targetThrottle = padThrottle; throttleFromAnalogPedal = false; directAnalogPedals = true; }
                    if (padBrake > targetBrake) { targetBrake = padBrake; brakeFromAnalogPedal = false; directAnalogPedals = true; }
                    if (Mathf.Abs(padSteer) > 0.10f)
                    {
                        analogSteering = rawAnalogSteeringForSimRig
                            ? Mathf.Clamp(padSteer, -1f, 1f)
                            : ApplySteeringCurve(padSteer);
                        hasAnalogSteer = true;
                    }

                    if (pad.buttonNorth.wasPressedThisFrame) activeAeroToggleState = !activeAeroToggleState;
                    if (pad.buttonWest.wasPressedThisFrame) pendingTractionControlCycle = true;
                    if (pad.buttonEast.isPressed) overrideActive = true;
                    if (pad.rightShoulder.wasPressedThisFrame) pendingShiftDelta = 1;
                    if (pad.leftShoulder.wasPressedThisFrame) pendingShiftDelta = -1;
                    if (pad.dpad.up.wasPressedThisFrame) pendingBrakeBiasDelta += 0.5f;
                    if (pad.dpad.down.wasPressedThisFrame) pendingBrakeBiasDelta -= 0.5f;
                    if (pad.dpad.right.wasPressedThisFrame) pendingErsModeCycle = true;
                    if (pad.dpad.left.wasPressedThisFrame) pendingPitLimiterToggle = true;
                }
            }

            float keySteerTarget = 0f;
            bool keySteerActive = false;
            if (enableKeyboardFallback)
            {
                Keyboard kb = Keyboard.current;
                if (kb != null)
                {
                    if (kb.wKey.isPressed || kb.upArrowKey.isPressed) { targetThrottle = 1f; throttleFromAnalogPedal = false; directAnalogPedals = false; }
                    if (kb.sKey.isPressed || kb.downArrowKey.isPressed) { targetBrake = 1f; brakeFromAnalogPedal = false; directAnalogPedals = false; }

                    keySteerTarget = ((kb.dKey.isPressed || kb.rightArrowKey.isPressed) ? 1f : 0f) -
                                     ((kb.aKey.isPressed || kb.leftArrowKey.isPressed) ? 1f : 0f);
                    keySteerActive = Mathf.Abs(keySteerTarget) > 0.01f;

                    if (kb.xKey.wasPressedThisFrame) activeAeroToggleState = !activeAeroToggleState;
                    if (kb.tKey.wasPressedThisFrame) pendingTractionControlCycle = true;
                    // 'E' & 'LeftShift' are handled by W17BoostButtonController, 'R' by W17WeatherVisualController, 'P' by Pause UI
                    if (kb.lKey.wasPressedThisFrame) pendingPitLimiterToggle = true;
                    if (kb.cKey.wasPressedThisFrame) CalibrateSteering();
                    if (kb.spaceKey.isPressed) overrideActive = true;
                    if (kb.fKey.wasPressedThisFrame) pendingShiftDelta = 1;
                    if (kb.qKey.wasPressedThisFrame) pendingShiftDelta = -1;
                    if (kb.equalsKey.wasPressedThisFrame) pendingBrakeBiasDelta += 0.5f;
                    if (kb.minusKey.wasPressedThisFrame) pendingBrakeBiasDelta -= 0.5f;
                }
            }
#else
            float keySteerTarget = 0f;
            bool keySteerActive = false;
#if ENABLE_LEGACY_INPUT_MANAGER
            if (enableKeyboardFallback)
            {
                if (Input.GetKey(KeyCode.W) || Input.GetKey(KeyCode.UpArrow)) { targetThrottle = 1f; throttleFromAnalogPedal = false; directAnalogPedals = false; }
                if (Input.GetKey(KeyCode.S) || Input.GetKey(KeyCode.DownArrow)) { targetBrake = 1f; brakeFromAnalogPedal = false; directAnalogPedals = false; }
                keySteerTarget = ((Input.GetKey(KeyCode.D) || Input.GetKey(KeyCode.RightArrow)) ? 1f : 0f) -
                                 ((Input.GetKey(KeyCode.A) || Input.GetKey(KeyCode.LeftArrow)) ? 1f : 0f);
                keySteerActive = Mathf.Abs(keySteerTarget) > 0.01f;
                if (Input.GetKeyDown(KeyCode.X)) activeAeroToggleState = !activeAeroToggleState;
                if (Input.GetKeyDown(KeyCode.T)) pendingTractionControlCycle = true;
                if (Input.GetKeyDown(KeyCode.L)) pendingPitLimiterToggle = true;
                if (Input.GetKeyDown(KeyCode.C)) CalibrateSteering();
                if (Input.GetKey(KeyCode.Space)) overrideActive = true;
                if (Input.GetKeyDown(KeyCode.F)) pendingShiftDelta = 1;
                if (Input.GetKeyDown(KeyCode.Q)) pendingShiftDelta = -1;
            }
#endif
#endif

            float hiSpeedT = Mathf.Clamp01(currentVehicleSpeedMps / 85f);
            float hiSpeedSmooth = hiSpeedT * hiSpeedT * (3f - 2f * hiSpeedT);
            float speedRateScale = speedSensitiveKeyboardRate
                ? Mathf.Lerp(1.0f, 0.45f, hiSpeedSmooth)
                : 1.0f;
            float speedMaxSteerCap = speedSensitiveKeyboardRate
                ? Mathf.Lerp(1.0f, 0.80f, hiSpeedSmooth)
                : 1.0f;

            if (keySteerActive)
            {
                bool reversingDirection = keyboardSteeringState * keySteerTarget < 0f;
                float clampedTarget = keySteerTarget * speedMaxSteerCap;
                float rate = reversingDirection ? keyboardSteerReturnRatePerS : keyboardSteerRatePerS * speedRateScale;
                keyboardSteeringState = Mathf.MoveTowards(keyboardSteeringState, clampedTarget, rate * deltaTime);
            }
            else
            {
                keyboardSteeringState = Mathf.MoveTowards(keyboardSteeringState, 0f, keyboardSteerReturnRatePerS * deltaTime);
            }

            if (keySteerActive || (!hasAnalogSteer && Mathf.Abs(keyboardSteeringState) > 0.0001f))
            {
                float steerBlend = steeringResponse > 0f ? (1f - Mathf.Exp(-steeringResponse * deltaTime)) : 1f;
                Steering = Mathf.Clamp(Mathf.Lerp(Steering, keyboardSteeringState, steerBlend), -1f, 1f);
            }
            else if (hasAnalogSteer)
            {
                if (rawAnalogSteeringForSimRig || steeringResponse <= 0f)
                {
                    Steering = Mathf.Clamp(analogSteering, -1f, 1f);
                }
                else
                {
                    float steerBlend = 1f - Mathf.Exp(-steeringResponse * deltaTime);
                    Steering = Mathf.Clamp(Mathf.Lerp(Steering, analogSteering, steerBlend), -1f, 1f);
                }
            }
            else
            {
                float steerBlend = 1f - Mathf.Exp(-Mathf.Max(6f, steeringResponse) * deltaTime);
                Steering = Mathf.Lerp(Steering, 0f, steerBlend);
                if (Mathf.Abs(Steering) < 0.0005f) Steering = 0f;
            }

            if (throttleFromAnalogPedal || (directAnalogPedals && rawAnalogSteeringForSimRig))
            {
                linearThrottleRamp = Mathf.Clamp01(targetThrottle);
                Throttle = linearThrottleRamp;
            }
            else
            {
                linearThrottleRamp = MovePedal(linearThrottleRamp, targetThrottle, deltaTime);
                // Smooth progressive gamma curve on digital/area pedals (reaches 1.00 cleanly with zero feedback stall)
                Throttle = linearThrottleRamp > 0.001f ? Mathf.Pow(linearThrottleRamp, 1.28f) : 0f;
            }

            if (brakeFromAnalogPedal || (directAnalogPedals && rawAnalogSteeringForSimRig))
            {
                linearBrakeRamp = Mathf.Clamp01(targetBrake);
                Brake = linearBrakeRamp;
            }
            else
            {
                linearBrakeRamp = MovePedal(linearBrakeRamp, targetBrake, deltaTime);
                Brake = linearBrakeRamp > 0.001f ? Mathf.Pow(linearBrakeRamp, 1.22f) : 0f;
            }

            ManualOverrideRequested = overrideActive;

            if (Brake > 0.08f) activeAeroToggleState = false;

            bool throttlePressed = targetThrottle > 0.02f;
            bool brakePressed = targetBrake > 0.02f;
            if (hapticsOnPedalPress && Application.isMobilePlatform &&
                ((throttlePressed && !wasThrottlePressed) || (brakePressed && !wasBrakePressed)))
            {
                Handheld.Vibrate();
            }

            wasThrottlePressed = throttlePressed;
            wasBrakePressed = brakePressed;
        }

        private float MovePedal(float current, float target, float deltaTime)
        {
            float rate = target > current ? pedalRampUpRatePerS : pedalReleaseRatePerS;
            return Mathf.MoveTowards(current, Mathf.Clamp01(target), rate * deltaTime);
        }

        private float ReadTiltSteering(float deltaTime)
        {
            Vector3 gravityG = Vector3.zero;
            bool hasSensor = false;
            bool usingRawAccelerometer = false;
#if ENABLE_INPUT_SYSTEM
            if (gravitySensor != null && gravitySensor.enabled)
            {
                // GravitySensor reports in m/s^2 (~9.81); convert to g (~1.0) to match Accelerometer & sin(tiltDeg)
                gravityG = gravitySensor.gravity.ReadValue() / 9.80665f;
                hasSensor = true;
            }
            else if (accelerometerSensor != null && accelerometerSensor.enabled)
            {
                gravityG = accelerometerSensor.acceleration.ReadValue();
                hasSensor = true;
                usingRawAccelerometer = true;
            }
#endif
#if ENABLE_LEGACY_INPUT_MANAGER
            if (!hasSensor && Application.isMobilePlatform && SystemInfo.supportsAccelerometer)
            {
                gravityG = Input.acceleration;
                hasSensor = true;
                usingRawAccelerometer = true;
            }
#endif
            if (!hasSensor)
                return 0f;

            ScreenOrientation orient = Screen.orientation;
            if (!hasScreenOrientation)
            {
                hasScreenOrientation = true;
                lastScreenOrientation = orient;
                pendingOrientation = orient;
                orientDebounceTimer = 0f;
            }
            else if (orient != lastScreenOrientation)
            {
                // Ignore transient orientation blips so mid-corner sensor wobble never re-zeros steering randomly
                if (orient != pendingOrientation)
                {
                    pendingOrientation = orient;
                    orientDebounceTimer = 0f;
                }
                orientDebounceTimer += deltaTime;
                if (orientDebounceTimer >= 0.35f)
                {
                    lastScreenOrientation = orient;
                    orientDebounceTimer = 0f;
                    hasCalibration = false;
                    hasFilteredGravity = false;
                    calibrationRequested = true;
                    calibrationSamplesRemaining = AutoCalibSampleCount;
                    calibrationSum = 0f;
                }
            }
            else
            {
                pendingOrientation = orient;
                orientDebounceTimer = 0f;
            }

            TiltAxis activeAxis = tiltAxis;
            if (activeAxis == TiltAxis.Auto)
            {
                if (!hasCalibration)
                {
                    // Pick the axis closer to 0g at neutral posture (DeviceY on portrait-native phones in landscape, DeviceX on landscape-native tablets)
                    bool landscape = Screen.width >= Screen.height;
                    if (Mathf.Abs(gravityG.x) > 0.25f || Mathf.Abs(gravityG.y) > 0.25f)
                        resolvedAutoAxis = Mathf.Abs(gravityG.x) > Mathf.Abs(gravityG.y) ? TiltAxis.DeviceY : TiltAxis.DeviceX;
                    else
                        resolvedAutoAxis = landscape ? TiltAxis.DeviceY : TiltAxis.DeviceX;
                }
                activeAxis = resolvedAutoAxis;
            }

            float rawComponent = activeAxis == TiltAxis.DeviceX ? gravityG.x : gravityG.y;
            if (!IsFinite(rawComponent)) return 0f;

            // Reject linear shake/haptic vibration spikes when falling back to raw Accelerometer
            if (usingRawAccelerometer && hasFilteredGravity)
            {
                float magSq = gravityG.sqrMagnitude;
                if (magSq < 0.65f || magSq > 1.45f)
                    rawComponent = filteredGravityAxis;
            }

            float rc = 1f / (2f * Mathf.PI * Mathf.Max(2f, tiltLowPassHz));
            float alpha = deltaTime / (rc + deltaTime);
            if (!hasFilteredGravity)
            {
                filteredGravityAxis = rawComponent;
                hasFilteredGravity = true;
            }
            else
            {
                filteredGravityAxis = Mathf.Lerp(filteredGravityAxis, rawComponent, alpha);
            }

            float component = filteredGravityAxis;

            // Wait briefly for grip & screen orientation to settle before auto-calibrating neutral tilt
            if (!hasCalibration && !calibrationRequested)
            {
                calibSettleTimer += deltaTime;
                if (calibSettleTimer < AutoCalibSettleSeconds)
                    return 0f;
                calibrationRequested = true;
                calibrationSamplesRemaining = AutoCalibSampleCount;
                calibrationSum = 0f;
            }

            if (calibrationRequested)
            {
                calibrationSum += component;
                calibrationSamplesRemaining--;
                if (calibrationSamplesRemaining <= 0)
                {
                    neutralGravityAxis = calibrationSum / AutoCalibSampleCount;
                    hasCalibration = true;
                    calibrationRequested = false;
                }
                if (!hasCalibration)
                    return 0f;
            }

            float maxTilt = Mathf.Sin(fullSteerTiltDegrees * Mathf.Deg2Rad);
            float normalizedTilt = (component - neutralGravityAxis) / Mathf.Max(0.08f, maxTilt);

            if (autoInvertForLandscapeOrientation && lastScreenOrientation == ScreenOrientation.LandscapeRight)
                normalizedTilt = -normalizedTilt;

            if (invertSteering)
                normalizedTilt = -normalizedTilt;

            // Gentle high-speed damping for mobile stability without reducing low-speed hairpin lock
            float speedAtten = Mathf.Lerp(1.0f, 0.65f, Mathf.Clamp01((currentVehicleSpeedMps - 35f) / 55f));
            return ApplySteeringCurve(normalizedTilt * steeringSensitivity * speedAtten);
        }

        private float ApplySteeringCurve(float rawInput)
        {
            float clamped = Mathf.Clamp(rawInput, -1f, 1f);
            float mag = Mathf.Abs(clamped);
            if (mag <= steeringDeadZone) return 0f;

            float rescaled = (mag - steeringDeadZone) / (1f - steeringDeadZone);
            float curved = Mathf.Pow(rescaled, steeringNonLinearityExpo);
            return Mathf.Sign(clamped) * curved;
        }

        private bool TrySamplePedalArea(RectTransform area, Camera eventCamera, bool requireNewTouch, out float value, bool allowMouseAlongsideTouch = false) =>
            TrySamplePedalArea(area, eventCamera, requireNewTouch, out value, out _, allowMouseAlongsideTouch);

        private bool TrySamplePedalArea(RectTransform area, Camera eventCamera, bool requireNewTouch, out float value, out Vector2 hitScreenPoint, bool allowMouseAlongsideTouch = false)
        {
            value = 0f;
            hitScreenPoint = Vector2.zero;
            if (area == null || !area.gameObject.activeInHierarchy) return false;

            bool hasActiveTouch = false;
            bool polledInputSystem = false;
#if ENABLE_INPUT_SYSTEM
            Touchscreen touchscreen = Touchscreen.current;
            if (touchscreen != null)
            {
                polledInputSystem = true;
                var touches = touchscreen.touches;
                int count = touches.Count;
                for (int i = 0; i < count; i++)
                {
                    var touch = touches[i];
                    bool pressed = requireNewTouch ? touch.press.wasPressedThisFrame : touch.press.isPressed;
                    if (touch.press.isPressed) hasActiveTouch = true;
                    if (!pressed) continue;

                    Vector2 pos = touch.position.ReadValue();
                    if (RectTransformUtility.RectangleContainsScreenPoint(area, pos, eventCamera))
                    {
                        hitScreenPoint = pos;
                        value = ComputeVerticalPedalValue(area, pos, eventCamera);
                        return true;
                    }
                }
            }

            if (!hasActiveTouch || allowMouseAlongsideTouch)
            {
                Mouse mouse = Mouse.current;
                if (mouse != null)
                {
                    polledInputSystem = true;
                    bool pressed = requireNewTouch ? mouse.leftButton.wasPressedThisFrame : mouse.leftButton.isPressed;
                    if (pressed)
                    {
                        Vector2 pos = mouse.position.ReadValue();
                        if (RectTransformUtility.RectangleContainsScreenPoint(area, pos, eventCamera))
                        {
                            hitScreenPoint = pos;
                            value = ComputeVerticalPedalValue(area, pos, eventCamera);
                            return true;
                        }
                    }
                }
            }
#endif
#if ENABLE_LEGACY_INPUT_MANAGER
            if (!polledInputSystem)
            {
                int tc = Input.touchCount;
                for (int i = 0; i < tc; i++)
                {
                    Touch t = Input.GetTouch(i);
                    hasActiveTouch = true;
                    bool pressed = requireNewTouch
                        ? t.phase == UnityEngine.TouchPhase.Began
                        : (t.phase != UnityEngine.TouchPhase.Ended && t.phase != UnityEngine.TouchPhase.Canceled);
                    if (!pressed) continue;

                    if (RectTransformUtility.RectangleContainsScreenPoint(area, t.position, eventCamera))
                    {
                        hitScreenPoint = t.position;
                        value = ComputeVerticalPedalValue(area, t.position, eventCamera);
                        return true;
                    }
                }
                if (!hasActiveTouch || allowMouseAlongsideTouch)
                {
                    bool pressed = requireNewTouch ? Input.GetMouseButtonDown(0) : Input.GetMouseButton(0);
                    if (pressed && RectTransformUtility.RectangleContainsScreenPoint(area, Input.mousePosition, eventCamera))
                    {
                        hitScreenPoint = Input.mousePosition;
                        value = ComputeVerticalPedalValue(area, Input.mousePosition, eventCamera);
                        return true;
                    }
                }
            }
#endif

            return false;
        }

        private float ComputeVerticalPedalValue(RectTransform area, Vector2 screenPoint, Camera eventCamera)
        {
            if (!progressiveSlidePedals) return 1f;

            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(area, screenPoint, eventCamera, out Vector2 localPoint))
                return 1f;

            Rect rect = area.rect;
            if (rect.height <= 1f) return 1f;

            float normalizedY = Mathf.InverseLerp(rect.yMin, rect.yMax, localPoint.y);
            float mapped = Mathf.Clamp01(Mathf.InverseLerp(pedalDeadZoneBottom, pedalFullPressTop, normalizedY));
            return mapped <= 0f ? 0f : Mathf.Pow(mapped, 1.40f);
        }

        private static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
    }
}
