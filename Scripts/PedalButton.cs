using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;

/// <summary>
/// Sim-Grade Analog Pedal Control for Project Aether Engine v3.2.
/// Supports true gradual throttle & load-cell brake modulation on mobile touchscreens:
/// - VerticalSlideAnalog: Full-scale pedal travel (bottom deadzone -> non-linear sim gamma -> top saturation lock)
/// - ProgressiveHoldRamp: Smooth S-curve pressure ramp when holding without sliding
/// - HybridSlideAndRamp: Instant position-based target with micro-smoothing & trail-brake feathering
/// Automatically hides child Text labels when using custom pedal sprites so ONLY your pedal art renders.
/// Multi-touch isolated by pointerId so simultaneous left-foot trail-braking + throttle feathering works cleanly.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(RectTransform))]
[RequireComponent(typeof(Image))]
public class PedalButton : MonoBehaviour, IPointerDownHandler, IDragHandler, IPointerUpHandler, IPointerExitHandler
{
    public enum PedalRole
    {
        Throttle,
        Brake
    }

    public enum PedalInputMode
    {
        VerticalSlideAnalog,
        ProgressiveHoldRamp,
        HybridSlideAndRamp
    }

    [Header("Sim-Grade Analog Pedal Configuration")]
    public PedalRole role = PedalRole.Throttle;
    public PedalInputMode inputMode = PedalInputMode.ProgressiveHoldRamp;

    [Tooltip("Bottom deadzone fraction (0.06 = bottom 6% of pedal sprite outputs 0% so resting thumb never drags).")]
    [Range(0f, 0.25f)] public float deadZoneBottom = 0.06f;

    [Tooltip("Top saturation fraction (0.92 = top 8% locks clean 100% full throttle/brake).")]
    [Range(0.70f, 1f)] public float deadZoneTop = 0.92f;

    [Tooltip("Non-linear sim curve gamma. Throttle ~1.25 gives surgical corner-exit modulation; Brake ~1.45 feels like a load cell.")]
    [Range(0.6f, 2.6f)] public float responseGamma = 1.25f;

    [Tooltip("Low-pass cutoff (Hz) to remove touchscreen digitizer micro-jitter while staying <10ms responsive.")]
    [Range(10f, 90f)] public float smoothingHz = 42f;

    [Tooltip("Used in ProgressiveHoldRamp mode (seconds from 0% to 100%).")]
    [Range(0.05f, 1.0f)] public float rampUpSeconds = 0.22f;

    [Tooltip("Release speed (1/s) when lifting thumb off pedal.")]
    [Range(4f, 30f)] public float releaseRatePerS = 18f;

    [Header("Custom Pedal Texture (No Text)")]
    [Tooltip("Automatically hides any child Text labels so only your full-scale pedal sprite renders.")]
    public bool hideChildTextLabels = true;
    [Tooltip("Preserves your pedal sprite's native proportions when a custom Source Image is assigned.")]
    public bool preserveSpriteAspect = true;

    [Header("Tactile & Visual Pedal Feedback")]
    public Color idleColor = new Color(1f, 1f, 1f, 0.88f);
    public Color fullPressColor = new Color(1f, 1f, 1f, 1f);
    [Range(0.85f, 1f)] public float fullPressScale = 0.94f;
    [Tooltip("Subtle 3D perspective depression tilt (degrees). Defaults to 0 so the UI touch hitbox never distorts while held.")]
    [Range(0f, 18f)] public float maxDepressionTiltDeg = 0f;
    public bool hapticsOnPress = false;

    public bool IsPressed => activePointerId != -1 || externalPressed;
    public float AnalogValue { get; private set; }
    public float RawSlideValue { get; private set; }

    private RectTransform rectTransform;
    private Image pedalImage;
    private Camera cachedEventCamera;
    private Vector3 defaultScale = Vector3.one;
    private Quaternion defaultLocalRotation = Quaternion.identity;
    private bool capturedRestTransform;
    private int activePointerId = -1;
    private bool externalPressed;
    private float targetAnalogValue;

    public void ApplySimPreset(PedalRole pedalRole)
    {
        role = pedalRole;
        inputMode = PedalInputMode.ProgressiveHoldRamp;
        deadZoneBottom = 0.06f;
        deadZoneTop = 0.92f;
        responseGamma = pedalRole == PedalRole.Brake ? 1.45f : 1.25f;
        smoothingHz = 42f;
        rampUpSeconds = pedalRole == PedalRole.Brake ? 0.16f : 0.22f;
        releaseRatePerS = pedalRole == PedalRole.Brake ? 20f : 18f;
        hideChildTextLabels = true;
        preserveSpriteAspect = true;
        maxDepressionTiltDeg = 0f;
        idleColor = new Color(1f, 1f, 1f, 0.88f);
        fullPressColor = Color.white;
        ApplyCustomTexturePolish();
    }

    private void Awake()
    {
        rectTransform = GetComponent<RectTransform>();
        pedalImage = GetComponent<Image>();
        CaptureRestTransform();
        CacheCanvasCamera();
        ApplyCustomTexturePolish();
        UpdateVisualFeedback(0f);
    }

    private void OnEnable()
    {
        if (rectTransform == null) rectTransform = GetComponent<RectTransform>();
        if (pedalImage == null) pedalImage = GetComponent<Image>();
        CaptureRestTransform();
        CacheCanvasCamera();
        ApplyCustomTexturePolish();
        ResetPedalState();
    }

    private void OnValidate()
    {
        if (deadZoneTop < deadZoneBottom + 0.10f)
            deadZoneTop = Mathf.Clamp01(deadZoneBottom + 0.10f);
        ApplyCustomTexturePolish();
    }

    private void OnDisable() => ResetPedalState();
    private void OnApplicationFocus(bool hasFocus) { if (!hasFocus) ResetPedalState(); }
    private void OnApplicationPause(bool pauseStatus) { if (pauseStatus) ResetPedalState(); }

    private void CaptureRestTransform()
    {
        if (capturedRestTransform) return;
        defaultScale = transform.localScale.sqrMagnitude > 0.0001f ? transform.localScale : Vector3.one;
        defaultLocalRotation = transform.localRotation;
        capturedRestTransform = true;
    }

    private void CacheCanvasCamera()
    {
        Canvas canvas = GetComponentInParent<Canvas>();
        cachedEventCamera = (canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay)
            ? canvas.worldCamera
            : null;
    }

    public void ApplyCustomTexturePolish()
    {
        if (pedalImage == null) pedalImage = GetComponent<Image>();
        if (pedalImage != null)
        {
            pedalImage.raycastTarget = true;
            if (pedalImage.sprite != null && preserveSpriteAspect)
                pedalImage.preserveAspect = true;
        }

        if (hideChildTextLabels)
        {
            Text[] texts = GetComponentsInChildren<Text>(true);
            for (int i = 0; i < texts.Length; i++)
            {
                if (texts[i] != null && texts[i].gameObject != gameObject)
                    texts[i].gameObject.SetActive(false);
            }
        }
    }

    public void OnPointerDown(PointerEventData eventData)
    {
        if (eventData == null) return;
        if (activePointerId != -1 && activePointerId != eventData.pointerId) return;

        activePointerId = eventData.pointerId;
        if (eventData.pressEventCamera != null) cachedEventCamera = eventData.pressEventCamera;

        if (inputMode == PedalInputMode.ProgressiveHoldRamp)
        {
            RawSlideValue = Mathf.Max(RawSlideValue, 0f);
            targetAnalogValue = 1f;
        }
        else
        {
            SamplePointerVerticalAxis(eventData.position);
            if (inputMode == PedalInputMode.HybridSlideAndRamp)
            {
                RawSlideValue = Mathf.Max(RawSlideValue, 0.35f);
                targetAnalogValue = Mathf.Pow(RawSlideValue, responseGamma);
            }
        }

        if (hapticsOnPress && Application.isMobilePlatform)
            Handheld.Vibrate();
    }

    public void OnDrag(PointerEventData eventData)
    {
        if (eventData == null || eventData.pointerId != activePointerId) return;
        if (inputMode == PedalInputMode.ProgressiveHoldRamp) return;

        SamplePointerVerticalAxis(eventData.position);
        if (inputMode == PedalInputMode.HybridSlideAndRamp)
        {
            RawSlideValue = Mathf.Max(RawSlideValue, 0.35f);
            targetAnalogValue = Mathf.Pow(RawSlideValue, responseGamma);
        }
    }

    public void OnPointerUp(PointerEventData eventData)
    {
        if (eventData == null || eventData.pointerId != activePointerId) return;
        activePointerId = -1;
        RawSlideValue = 0f;
        targetAnalogValue = 0f;
    }

    public void OnPointerExit(PointerEventData eventData)
    {
        // Intentionally keep activePointerId locked until OnPointerUp / focus loss so
        // tiny thumb drift before EventSystem.pixelDragThreshold never drops throttle or brake.
    }

    /// <summary>
    /// Fallback input path used by MobileDriveInput when EventSystem raycasts are blocked or missing.
    /// Drives the exact same analog curves, smoothing, and visual press feedback as native pointer events.
    /// </summary>
    public void SetExternalScreenPoint(bool pressed, Vector2 screenPosition)
    {
        if (activePointerId != -1) return; // Native EventSystem pointer owns this pedal
        externalPressed = pressed;
        if (!pressed)
        {
            RawSlideValue = 0f;
            targetAnalogValue = 0f;
            return;
        }

        if (inputMode == PedalInputMode.ProgressiveHoldRamp)
        {
            RawSlideValue = Mathf.Max(RawSlideValue, 0f);
            targetAnalogValue = 1f;
        }
        else
        {
            SamplePointerVerticalAxis(screenPosition);
            if (inputMode == PedalInputMode.HybridSlideAndRamp)
            {
                RawSlideValue = Mathf.Max(RawSlideValue, 0.35f);
                targetAnalogValue = Mathf.Pow(RawSlideValue, responseGamma);
            }
        }
    }

    private void Update()
    {
        float dt = Mathf.Clamp(Time.unscaledDeltaTime, 0.0001f, 0.05f);

        if (activePointerId != -1 || externalPressed)
        {
            if (inputMode == PedalInputMode.ProgressiveHoldRamp)
            {
                float rate = 1f / Mathf.Max(0.05f, rampUpSeconds);
                RawSlideValue = Mathf.MoveTowards(RawSlideValue, 1f, rate * dt);
                float curved = Mathf.Pow(Mathf.Clamp01(RawSlideValue), responseGamma);
                AnalogValue = RawSlideValue >= 0.999f ? 1f : curved;
            }
            else
            {
                // Critically responsive low-pass filter to strip digitizer jitter without lag
                float alpha = 1f - Mathf.Exp(-smoothingHz * dt);
                AnalogValue = Mathf.Lerp(AnalogValue, targetAnalogValue, alpha);
                if (Mathf.Abs(AnalogValue - targetAnalogValue) < 0.001f)
                    AnalogValue = targetAnalogValue;
            }
        }
        else
        {
            AnalogValue = Mathf.MoveTowards(AnalogValue, 0f, releaseRatePerS * dt);
            RawSlideValue = 0f;
        }

        UpdateVisualFeedback(AnalogValue);
    }

    private void SamplePointerVerticalAxis(Vector2 screenPosition)
    {
        if (rectTransform == null) rectTransform = GetComponent<RectTransform>();
        if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(rectTransform, screenPosition, cachedEventCamera, out Vector2 localPt))
            return;

        Rect r = rectTransform.rect;
        if (r.height <= 1f)
        {
            RawSlideValue = 1f;
            targetAnalogValue = 1f;
            return;
        }

        float normalizedY = Mathf.InverseLerp(r.yMin, r.yMax, localPt.y);
        float deadzoned = Mathf.InverseLerp(deadZoneBottom, deadZoneTop, normalizedY);
        RawSlideValue = Mathf.Clamp01(deadzoned);
        targetAnalogValue = RawSlideValue <= 0f ? 0f : Mathf.Pow(RawSlideValue, responseGamma);
    }

    private void UpdateVisualFeedback(float amount)
    {
        float t = Mathf.Clamp01(amount);
        if (pedalImage != null)
            pedalImage.color = Color.Lerp(idleColor, fullPressColor, t);

        if (capturedRestTransform)
        {
            float s = Mathf.Lerp(1f, fullPressScale, t);
            transform.localScale = defaultScale * s;
            if (maxDepressionTiltDeg > 0.01f)
                transform.localRotation = defaultLocalRotation * Quaternion.Euler(maxDepressionTiltDeg * t, 0f, 0f);
            else
                transform.localRotation = defaultLocalRotation;
        }
    }

    private void ResetPedalState()
    {
        activePointerId = -1;
        externalPressed = false;
        RawSlideValue = 0f;
        targetAnalogValue = 0f;
        AnalogValue = 0f;
        UpdateVisualFeedback(0f);
    }
}
