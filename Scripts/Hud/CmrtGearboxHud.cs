using System;
using System.Globalization;
using UnityEngine;
using Aether.Driving;

namespace Aether.Hud
{
    // Adapted from CMRT Essential HUD v1.0.13 and the Madcar-Telemetry integration.
    // Upgraded with automatic AetherVehiclePhysics + LapTimer binding, full +-180 deg (360 lock) steering sync,
    // and automatic yield when CmrtEssentialHudController is active so you never see duplicate HUDs.
    [DisallowMultipleComponent]
    public sealed class CmrtGearboxHud : MonoBehaviour
    {
        [Serializable]
        public struct TelemetryFrame
        {
            public float SpeedKmh;
            public int Gear;
            public int Rpm;
            public int RpmLimiter;
            public float SteeringDegrees;
            public string TrackId;
            public int LapNumber;
            public bool HasLapTiming;
            public float CurrentLapSeconds;
            public bool HasLastLap;
            public float LastLapSeconds;
            public bool ShowingLastLap;
            public bool LapTimingFresh;
        }

        private const float DesignWidth = 365f;
        private const float DesignHeight = 113f;
        private const int RpmDotCount = 14;
        private const float LastLapHoldSeconds = 3.5f;
        private const float LapCrossfadeSeconds = 0.35f;
        private const float LapTimeStaleSeconds = 1f;
        private const int RingResolution = 96;

        [Header("Auto-Bind (Optional)")]
        [SerializeField] private AetherVehiclePhysics vehiclePhysics;
        [SerializeField] private LapTimer lapTimer;
        [SerializeField] private bool autoYieldToEssentialHudSuite = true;

        [Header("Placement")]
        [SerializeField, Range(0f, 1f)] private float horizontalAnchor = 0.5f;
        [SerializeField, Range(0f, 1f)] private float verticalAnchor = 0.04f;
        [SerializeField, Min(0.1f)] private float scaleMultiplier = 1f;

        private Texture2D gearboxTexture;
        private Texture2D rpmGradientTexture;
        private Texture2D bloomTexture;
        private Texture2D steeringTexture;
        private Texture2D circleTexture;
        private Texture2D ringTrackTexture;
        private Texture2D ringFillTexture;
        private Color32[] ringFillPixels;
        private float[] ringPixelAngles;
        private bool[] ringPixelMask;
        private Texture2D outerBorderTexture;
        private Texture2D lapBackgroundTexture;
        private Texture2D lapBorderTexture;
        private GUIStyle gearStyle;
        private GUIStyle valueStyle;
        private GUIStyle unitStyle;
        private GUIStyle lapLabelStyle;
        private GUIStyle lapValueStyle;
        private bool assetsReady;
        private bool loggedInvalidTelemetry;
        private bool yieldedToSuite;

        private int speed;
        private int rpm;
        private int gear;
        private int rpmLimiter = 13500;
        private float steeringAngle;
        private int ringStep = -1;
        private bool hasTelemetry;
        private string speedText = "0";
        private string rpmText = "0";
        private string gearText = "--";
        private int displayedCurrentMillisecond = -1;
        private int displayedLastMillisecond = -1;

        private string lapTrackId;
        private int lapNumber;
        private bool hasLapNumber;
        private bool previousShowingLastLap;
        private float currentLapSeconds;
        private bool hasCurrentLapTime;
        private float currentLapAnchorTime;
        private bool lapTimingFresh;
        private float lastLapSeconds;
        private bool hasDisplayedLastLap;
        private float lastLapUntil;
        private float lapCrossfadeStarted;
        private string currentLapText = "--:--.---";
        private string lastLapText = "--:--.---";

        public void SetTelemetry(TelemetryFrame frame)
        {
            if (!IsFinite(frame.SpeedKmh) || !IsFinite(frame.SteeringDegrees))
            {
                if (!loggedInvalidTelemetry)
                {
                    Debug.LogWarning("CMRT HUD ignored non-finite speed or steering telemetry.", this);
                    loggedInvalidTelemetry = true;
                }
                return;
            }

            int nextSpeed = Mathf.Max(0, Mathf.RoundToInt(frame.SpeedKmh));
            int nextRpm = Mathf.Max(0, frame.Rpm);
            if (speed != nextSpeed)
            {
                speed = nextSpeed;
                speedText = speed.ToString(CultureInfo.InvariantCulture);
            }

            if (rpm != nextRpm)
            {
                rpm = nextRpm;
                rpmText = rpm.ToString(CultureInfo.InvariantCulture);
            }

            if (gear != frame.Gear || !hasTelemetry)
            {
                gear = frame.Gear;
                gearText = gear < 0 ? "R" : gear == 0 ? "N" : gear.ToString(CultureInfo.InvariantCulture);
            }

            rpmLimiter = Mathf.Max(1, frame.RpmLimiter);
            // Full 360 lock-to-lock (+-180 deg) synced with cockpit wheel
            steeringAngle = Mathf.Clamp(frame.SteeringDegrees, -180f, 180f);
            hasTelemetry = true;

            UpdateLapState(frame);
        }

        private void Awake()
        {
            useGUILayout = false;

            if (autoYieldToEssentialHudSuite && FindAnyObjectByType<CmrtEssentialHudController>() != null)
            {
                yieldedToSuite = true;
                return;
            }

            if (vehiclePhysics == null) vehiclePhysics = FindAnyObjectByType<AetherVehiclePhysics>();
            if (lapTimer == null) lapTimer = FindAnyObjectByType<LapTimer>();

            gearboxTexture = LoadTexture("CMRT/GEARBOX") ?? LoadTexture("CMRT/gearbox");
            rpmGradientTexture = LoadTexture("CMRT/rpm_gauge_gradient");
            bloomTexture = LoadTexture("CMRT/bloom");
            steeringTexture = null; // CMRT/steering.png is not present in Resources/CMRT/

            Font gearFont = CmrtHudTheme.OptiEdgarFont;
            Font labelFont = CmrtHudTheme.ArchivoMediumFont;
            Font valueFont = CmrtHudTheme.ArchivoBoldFont;

            if (gearboxTexture == null || rpmGradientTexture == null || bloomTexture == null)
            {
                Debug.LogWarning("CMRT Gearbox legacy OnGUI textures missing in Resources/CMRT. Use CmrtEssentialHudController.", this);
                enabled = false;
                return;
            }

            circleTexture = CreateCircleTexture(64);
            CreateArcTextures();
            outerBorderTexture = CreateRoundedTexture(365, 100, 48f, 4f, true);
            lapBackgroundTexture = CreateRoundedTexture(263, 22, 11f, 0f, false);
            lapBorderTexture = CreateRoundedTexture(263, 22, 11f, 1.5f, true);
            CreateStyles(gearFont, labelFont, valueFont);
            assetsReady = true;
        }

        private void OnDestroy()
        {
            DestroyGeneratedTexture(circleTexture);
            DestroyGeneratedTexture(ringTrackTexture);
            DestroyGeneratedTexture(ringFillTexture);
            DestroyGeneratedTexture(outerBorderTexture);
            DestroyGeneratedTexture(lapBackgroundTexture);
            DestroyGeneratedTexture(lapBorderTexture);
        }

        private void Update()
        {
            if (yieldedToSuite || !assetsReady) return;

            if (vehiclePhysics != null)
            {
                var snap = vehiclePhysics.Telemetry;
                SetTelemetry(new TelemetryFrame
                {
                    SpeedKmh = snap.SpeedKph,
                    Gear = snap.Gear,
                    Rpm = Mathf.RoundToInt(snap.EngineRpm),
                    RpmLimiter = Mathf.RoundToInt(snap.EngineLimiterRpm),
                    SteeringDegrees = snap.SteeringWheelAngleDeg,
                    TrackId = lapTimer != null ? lapTimer.trackId : "W17",
                    LapNumber = lapTimer != null ? lapTimer.CurrentLap : 1,
                    HasLapTiming = lapTimer != null && lapTimer.RaceStarted,
                    CurrentLapSeconds = lapTimer != null ? lapTimer.CurrentLapTime : 0f,
                    HasLastLap = lapTimer != null && lapTimer.HasLastLap,
                    LastLapSeconds = lapTimer != null ? lapTimer.LastLapTime : 0f,
                    ShowingLastLap = lapTimer != null && lapTimer.ShowingLastLap,
                    LapTimingFresh = lapTimer != null && lapTimer.RaceStarted
                });
            }

            int nextStep = Mathf.RoundToInt(Mathf.Clamp01((float)rpm / rpmLimiter) * 100f);
            if (nextStep != ringStep)
            {
                ringStep = nextStep;
                UpdateArcTexture(ringFillTexture, ringStep / 100f, ringFillPixels, ringPixelAngles, ringPixelMask);
            }

            UpdateLapDisplay(Time.unscaledTime);
        }

        private void OnGUI()
        {
            if (Event.current == null || Event.current.type != EventType.Repaint) return;
            if (yieldedToSuite || !assetsReady || Screen.width <= 0 || Screen.height <= 0) return;

            Rect safe = Screen.safeArea;
            float scale = Mathf.Min(Screen.width / 1280f, Screen.height / 720f) * scaleMultiplier;
            scale = Mathf.Max(0.1f, scale);
            float width = DesignWidth * scale;
            float height = DesignHeight * scale;
            float x = safe.xMin + safe.width * horizontalAnchor - width * 0.5f;
            float topLimit = Screen.height - safe.yMax;
            float bottomLimit = Screen.height - safe.yMin - height;
            float y = topLimit + Mathf.Max(0f, bottomLimit - topLimit) * verticalAnchor;
            x = Mathf.Clamp(x, safe.xMin, Mathf.Max(safe.xMin, safe.xMax - width));
            y = Mathf.Clamp(y, topLimit, Mathf.Max(topLimit, bottomLimit));

            Matrix4x4 previousMatrix = GUI.matrix;
            Color previousColor = GUI.color;
            try
            {
                GUI.matrix = Matrix4x4.TRS(new Vector3(x, y, 0f), Quaternion.identity, Vector3.one * scale) * previousMatrix;
                DrawBackground();
                DrawRpmRing();
                DrawRpmDots();
                DrawReadouts();
                DrawLapTime();
                if (steeringTexture != null) DrawSteering();
            }
            finally
            {
                GUI.matrix = previousMatrix;
                GUI.color = previousColor;
            }
        }

        private void UpdateLapState(TelemetryFrame frame)
        {
            string nextTrackId = frame.TrackId ?? string.Empty;
            if (!string.IsNullOrEmpty(nextTrackId) &&
                !string.IsNullOrEmpty(lapTrackId) &&
                !string.Equals(nextTrackId, lapTrackId, StringComparison.Ordinal))
            {
                ClearLapDisplay();
                hasLapNumber = false;
            }

            if (!string.IsNullOrEmpty(nextTrackId)) lapTrackId = nextTrackId;

            bool lapChanged = hasLapNumber && frame.LapNumber > lapNumber;
            bool lapNumberReset = hasLapNumber && frame.LapNumber < lapNumber;
            bool finishJustReported = frame.ShowingLastLap && !previousShowingLastLap;

            if (lapNumberReset)
            {
                ClearLapDisplay();
            }
            else if (lapChanged || finishJustReported)
            {
                bool hasNewLastLap = frame.HasLastLap && IsFinite(frame.LastLapSeconds) && frame.LastLapSeconds >= 0f;
                if (hasNewLastLap)
                {
                    lastLapSeconds = Mathf.Max(0f, frame.LastLapSeconds);
                    hasDisplayedLastLap = true;
                }
                else if (hasCurrentLapTime)
                {
                    lastLapSeconds = currentLapSeconds;
                    hasDisplayedLastLap = true;
                }

                if (hasDisplayedLastLap)
                {
                    lastLapUntil = Time.unscaledTime + LastLapHoldSeconds;
                    lapCrossfadeStarted = 0f;
                }
            }

            lapNumber = frame.LapNumber;
            hasLapNumber = true;
            previousShowingLastLap = frame.ShowingLastLap;
            lapTimingFresh = frame.HasLapTiming && frame.LapTimingFresh;

            if (frame.HasLapTiming && IsFinite(frame.CurrentLapSeconds) && frame.CurrentLapSeconds >= 0f &&
                (!hasCurrentLapTime || Mathf.Abs(frame.CurrentLapSeconds - currentLapSeconds) > 0.0001f))
            {
                currentLapSeconds = frame.CurrentLapSeconds;
                currentLapAnchorTime = Time.unscaledTime;
                hasCurrentLapTime = true;
            }

            if (!frame.HasLapTiming && !frame.HasLastLap && !frame.ShowingLastLap) lapTimingFresh = false;
        }

        private void UpdateLapDisplay(float now)
        {
            if (hasCurrentLapTime)
            {
                float runningFor = lapTimingFresh ? Mathf.Clamp(now - currentLapAnchorTime, 0f, LapTimeStaleSeconds) : 0f;
                int milliseconds = Mathf.RoundToInt((currentLapSeconds + runningFor) * 1000f);
                if (milliseconds != displayedCurrentMillisecond)
                {
                    displayedCurrentMillisecond = milliseconds;
                    currentLapText = FormatLapTime(milliseconds);
                }
            }
            else
            {
                currentLapText = "--:--.---";
                displayedCurrentMillisecond = -1;
            }

            if (hasDisplayedLastLap)
            {
                int milliseconds = Mathf.RoundToInt(lastLapSeconds * 1000f);
                if (milliseconds != displayedLastMillisecond)
                {
                    displayedLastMillisecond = milliseconds;
                    lastLapText = FormatLapTime(milliseconds);
                }
            }
            else
            {
                lastLapText = "--:--.---";
                displayedLastMillisecond = -1;
            }

            if (hasDisplayedLastLap && now >= lastLapUntil && lapCrossfadeStarted <= 0f)
            {
                lapCrossfadeStarted = now;
            }
        }

        private void DrawBackground()
        {
            Rect panel = new Rect(0f, 0f, DesignWidth, 100f);
            GUI.color = new Color(1f, 1f, 1f, 0.65f);
            GUI.DrawTexture(panel, gearboxTexture, ScaleMode.StretchToFill, true);
            GUI.color = Color.white;
            GUI.DrawTexture(panel, rpmGradientTexture, ScaleMode.StretchToFill, true);

            float warning = Mathf.Clamp01((rpm - (rpmLimiter - 1300f)) / 1000f);
            bool flashOff = rpm >= rpmLimiter - 300 && ((int)(Time.unscaledTime * 10f) & 1) != 0;
            if (warning > 0f && !flashOff)
            {
                GUI.color = new Color(0.93f, 0.23f, 0.15f, warning * 0.4f);
                GUI.DrawTexture(panel, gearboxTexture, ScaleMode.StretchToFill, true);
                GUI.color = Color.white;
            }

            if (!flashOff)
            {
                GUI.color = CmrtHudTheme.LightGreen;
                GUI.DrawTexture(new Rect(0f, 0f, DesignWidth, 100f), outerBorderTexture);
                GUI.color = Color.white;
            }
        }

        private void DrawRpmRing()
        {
            Color rpmColor = GetRpmColor();
            GUI.color = new Color(0.3f, 0.3f, 0.3f, 0.8f);
            GUI.DrawTexture(new Rect(2f, 2f, 96f, 96f), ringTrackTexture);
            GUI.color = rpmColor;
            GUI.DrawTexture(new Rect(2f, 2f, 96f, 96f), ringFillTexture);
            GUI.color = Color.white;
        }

        private void DrawRpmDots()
        {
            float activeDots = Mathf.Clamp01((float)rpm / rpmLimiter) * RpmDotCount;
            for (int i = 0; i < RpmDotCount; i++)
            {
                float progress = Mathf.Clamp01(activeDots - i);
                float x = 101.5f + 14f * i;
                float y = 20f;
                GUI.color = Color.Lerp(new Color(0.21f, 0.21f, 0.21f), GetRpmColor(), SmoothStep(progress));
                GUI.DrawTexture(new Rect(x - 4.5f, y - 4.5f, 9f, 9f), circleTexture);

                if (progress > 0.05f)
                {
                    GUI.color = new Color(1f, 1f, 1f, progress * 0.37f);
                    GUI.DrawTexture(new Rect(x - 10f, y - 10f, 20f, 20f), bloomTexture);
                }
            }
            GUI.color = Color.white;
        }

        private void DrawReadouts()
        {
            DrawLabel(gearText, new Rect(20f, 28f, 60f, 44f), gearStyle, Color.white);
            DrawLabel(hasTelemetry ? speedText : "--", new Rect(92f, 46f, 50f, 25f), valueStyle, Color.white);
            DrawLabel(hasTelemetry ? rpmText : "--", new Rect(160f, 46f, 55f, 25f), valueStyle, Color.white);
            DrawLabel("KMH", new Rect(92f, 31f, 40f, 17f), unitStyle, CmrtHudTheme.TextGray);
            DrawLabel("RPM", new Rect(164f, 31f, 40f, 17f), unitStyle, CmrtHudTheme.TextGray);
        }

        private void DrawLapTime()
        {
            Rect bar = new Rect(69f, 89f, 263f, 22f);
            GUI.color = CmrtHudTheme.Bg;
            GUI.DrawTexture(bar, lapBackgroundTexture);
            GUI.color = CmrtHudTheme.PillBorder;
            GUI.DrawTexture(bar, lapBorderTexture);
            GUI.color = Color.white;
            GUI.DrawTexture(new Rect(76f, 95f, 10f, 10f), circleTexture);

            float now = Time.unscaledTime;
            bool showingLast = hasDisplayedLastLap && now < lastLapUntil;
            float transition = hasDisplayedLastLap && lapCrossfadeStarted > 0f
                ? Mathf.Clamp01((now - lapCrossfadeStarted) / LapCrossfadeSeconds)
                : 0f;
            float lastAlpha = showingLast ? 1f : hasDisplayedLastLap ? 1f - SmoothStep(Mathf.Clamp01(transition * 2f)) : 0f;
            float currentAlpha = hasDisplayedLastLap ? SmoothStep(Mathf.Clamp01((transition - 0.5f) * 2f)) : 1f;
            bool lastLabel = hasDisplayedLastLap && (showingLast || transition < 0.5f);
            DrawLabel(lastLabel ? "LAST LAP" : "CURRENT LAP", new Rect(96f, 91f, 120f, 18f), lapLabelStyle,
                new Color(0.82f, 0.82f, 0.82f, lastLabel ? lastAlpha : currentAlpha));

            if (lastAlpha > 0f) DrawLabel(lastLapText, new Rect(215f, 91f, 103f, 18f), lapValueStyle, new Color(1f, 1f, 1f, lastAlpha));
            if (currentAlpha > 0f) DrawLabel(currentLapText, new Rect(215f, 91f, 103f, 18f), lapValueStyle, new Color(1f, 1f, 1f, currentAlpha));
        }

        private void DrawSteering()
        {
            const float centerX = 322f;
            const float centerY = 50f;
            GUI.color = CmrtHudTheme.DarkBg;
            GUI.DrawTexture(new Rect(centerX - 36f, centerY - 36f, 72f, 72f), circleTexture);
            GUI.color = CmrtHudTheme.IndicatorBlue;
            DrawCircleOutline(centerX, centerY, 33f, 5f);

            Matrix4x4 previousMatrix = GUI.matrix;
            GUIUtility.RotateAroundPivot(steeringAngle, new Vector2(centerX, centerY));
            GUI.color = Color.white;
            GUI.DrawTexture(new Rect(centerX - 24f, centerY - 14.4f, 48f, 28.8f), steeringTexture);
            GUI.matrix = previousMatrix;
            GUI.color = Color.white;
        }

        private void DrawCircleOutline(float centerX, float centerY, float radius, float thickness)
        {
            Rect outer = new Rect(centerX - radius, centerY - radius, radius * 2f, radius * 2f);
            GUI.DrawTexture(outer, circleTexture);
            GUI.color = CmrtHudTheme.DarkBg;
            float innerRadius = radius - thickness;
            GUI.DrawTexture(new Rect(centerX - innerRadius, centerY - innerRadius, innerRadius * 2f, innerRadius * 2f), circleTexture);
            GUI.color = CmrtHudTheme.IndicatorBlue;
        }

        private void DrawLabel(string text, Rect rect, GUIStyle style, Color color)
        {
            Color previous = GUI.color;
            GUI.color = color;
            GUI.Label(rect, text, style);
            GUI.color = previous;
        }

        private void CreateStyles(Font gearFont, Font labelFont, Font valueFont)
        {
            gearStyle = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter, font = gearFont, fontSize = 30, clipping = TextClipping.Clip };
            valueStyle = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter, font = valueFont, fontSize = 16, clipping = TextClipping.Clip };
            unitStyle = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter, font = labelFont, fontSize = 10, clipping = TextClipping.Clip };
            lapLabelStyle = new GUIStyle(unitStyle) { alignment = TextAnchor.MiddleLeft, fontSize = 10 };
            lapValueStyle = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleRight, font = valueFont, fontSize = 10, clipping = TextClipping.Clip };
        }

        private static Texture2D LoadTexture(string path) => Resources.Load<Texture2D>(path);

        private static Texture2D CreateCircleTexture(int size)
        {
            var texture = CreateTexture(size, size, "CMRT HUD circle");
            var pixels = new Color32[size * size];
            float center = (size - 1) * 0.5f;
            float radius = size * 0.5f - 1f;
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float distance = Vector2.Distance(new Vector2(x, y), new Vector2(center, center));
                    byte alpha = (byte)Mathf.RoundToInt(Mathf.Clamp01(radius + 0.5f - distance) * 255f);
                    pixels[y * size + x] = new Color32(255, 255, 255, alpha);
                }
            }
            texture.SetPixels32(pixels);
            texture.Apply(false, false);
            return texture;
        }

        private void CreateArcTextures()
        {
            int pixelCount = RingResolution * RingResolution;
            var trackPixels = new Color32[pixelCount];
            ringFillPixels = new Color32[pixelCount];
            ringPixelAngles = new float[pixelCount];
            ringPixelMask = new bool[pixelCount];

            float center = (RingResolution - 1) * 0.5f;
            for (int y = 0; y < RingResolution; y++)
            {
                for (int x = 0; x < RingResolution; x++)
                {
                    int index = y * RingResolution + x;
                    float dx = x - center;
                    float dy = y - center;
                    float distance = Mathf.Sqrt(dx * dx + dy * dy);
                    if (Mathf.Abs(distance - 38f) > 3f) continue;

                    ringPixelMask[index] = true;
                    ringPixelAngles[index] = Mathf.Repeat(Mathf.Atan2(dy, dx) * Mathf.Rad2Deg - 5.4f, 360f);
                    trackPixels[index] = new Color32(255, 255, 255, 255);
                }
            }

            ringTrackTexture = CreateTexture(RingResolution, RingResolution, "CMRT HUD RPM track");
            ringTrackTexture.SetPixels32(trackPixels);
            ringTrackTexture.Apply(false, false);
            ringFillTexture = CreateTexture(RingResolution, RingResolution, "CMRT HUD RPM fill");
            UpdateArcTexture(ringFillTexture, 0f, ringFillPixels, ringPixelAngles, ringPixelMask);
        }

        private static void UpdateArcTexture(Texture2D texture, float progress, Color32[] pixels, float[] pixelAngles, bool[] pixelMask)
        {
            float endAngle = 349.2f * Mathf.Clamp01(progress);
            for (int i = 0; i < pixels.Length; i++)
            {
                pixels[i] = pixelMask[i] && pixelAngles[i] <= endAngle
                    ? new Color32(255, 255, 255, 255)
                    : new Color32(0, 0, 0, 0);
            }
            texture.SetPixels32(pixels);
            texture.Apply(false, false);
        }

        private static Texture2D CreateRoundedTexture(int width, int height, float radius, float outlineWidth, bool outlineOnly)
        {
            var texture = CreateTexture(width, height, "CMRT HUD rounded shape");
            var pixels = new Color32[width * height];
            float halfWidth = (width - 1) * 0.5f;
            float halfHeight = (height - 1) * 0.5f;
            float innerRadius = Mathf.Max(0f, radius - outlineWidth);
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    float outerDistance = RoundedBoxDistance(x - halfWidth, y - halfHeight, halfWidth, halfHeight, radius);
                    float coverage = Mathf.Clamp01(0.5f - outerDistance);
                    if (outlineOnly)
                    {
                        float innerDistance = RoundedBoxDistance(x - halfWidth, y - halfHeight, halfWidth - outlineWidth, halfHeight - outlineWidth, innerRadius);
                        coverage *= Mathf.Clamp01(innerDistance + 0.5f);
                    }
                    pixels[y * width + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(coverage * 255f));
                }
            }
            texture.SetPixels32(pixels);
            texture.Apply(false, false);
            return texture;
        }

        private static float RoundedBoxDistance(float x, float y, float halfWidth, float halfHeight, float radius)
        {
            float qx = Mathf.Abs(x) - (halfWidth - radius);
            float qy = Mathf.Abs(y) - (halfHeight - radius);
            return Mathf.Sqrt(Mathf.Max(qx, 0f) * Mathf.Max(qx, 0f) + Mathf.Max(qy, 0f) * Mathf.Max(qy, 0f)) +
                   Mathf.Min(Mathf.Max(qx, qy), 0f) - radius;
        }

        private static Texture2D CreateTexture(int width, int height, string objectName) => new Texture2D(width, height, TextureFormat.RGBA32, false, true)
        {
            name = objectName,
            filterMode = FilterMode.Bilinear,
            wrapMode = TextureWrapMode.Clamp,
            hideFlags = HideFlags.DontSave
        };

        private void ClearLapDisplay()
        {
            hasCurrentLapTime = false;
            hasDisplayedLastLap = false;
            lapTimingFresh = false;
            lastLapUntil = 0f;
            lapCrossfadeStarted = 0f;
        }

        private void DestroyGeneratedTexture(Texture2D texture) { if (texture != null) Destroy(texture); }

        private static string FormatLapTime(int totalMilliseconds)
        {
            totalMilliseconds = Mathf.Max(0, totalMilliseconds);
            return string.Format(CultureInfo.InvariantCulture, "{0}:{1:00}.{2:000}",
                totalMilliseconds / 60000, (totalMilliseconds / 1000) % 60, totalMilliseconds % 1000);
        }

        private Color GetRpmColor()
        {
            if (rpm >= rpmLimiter - 300) return CmrtHudTheme.Red;
            if (rpm >= rpmLimiter * (12f / RpmDotCount)) return CmrtHudTheme.Yellow;
            return CmrtHudTheme.LightGreen;
        }

        private static float SmoothStep(float value)
        {
            value = Mathf.Clamp01(value);
            return value * value * (3f - 2f * value);
        }

        private static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
    }
}
