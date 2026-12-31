using UnityEngine;
using Aether.Hud;
using UnityEngine.UI;

namespace Aether.Driving
{
    /// <summary>
    /// FIA / Assetto Corsa 4-Wheel Track Limits & Valid-Lap Monitor.
    /// Monitors all 4 wheels via AetherVehiclePhysics.GetWheelSurfaceType():
    /// if all 4 grounded wheels leave MainAsphalt / Kerb onto RunoffAsphalt or Grass
    /// beyond the grace window, invalidates the current lap (and next lap if cutting the final corner)
    /// with a crisp CMRT-styled top-center notification banner.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class W17TrackLimitsMonitor : MonoBehaviour
    {
        public const string PrefsKeyTrackLimitsEnabled = "Aether_TrackLimitsEnabled";
        private const float DefaultPillOffsetBelowTopY = -96f; // CMRT_DeltaBar spans -44..-88 at hudScale=1.0 -> 8px gap
        private const float DeltaBarGapPx = 8f;

        [Header("Core References (Auto-wired)")]
        [SerializeField] private AetherVehiclePhysics vehiclePhysics;
        [SerializeField] private LapTimer lapTimer;

        [Header("FIA Track Limits Rules")]
        [SerializeField] private bool enforceTrackLimits = true;
        [SerializeField, Range(0.05f, 1.0f)] private float offTrackGraceSeconds = 0.28f;
        [SerializeField, Min(5f)] private float minimumCheckSpeedKph = 25f;
        [SerializeField, Range(0.80f, 0.99f)] private float finalCornerNextLapCutoff = 0.92f;
        [SerializeField, Min(1f)] private float bannerDisplaySeconds = 3.2f;

        private float offTrackAccumS;
        private bool invalidateNextLapQueued;
        private int lastObservedLap = -1;

        private GameObject canvasGo;
        private CanvasGroup bannerGroup;
        private Text bannerTitleText;
        private Text bannerSubText;
        private GameObject invalidPillGo;
        private RectTransform invalidPillRect;
        private RectTransform cmrtDeltaBarRect;
        private float lastPillOffsetY = float.NaN;
        private bool deltaBarSearchDone;
        private float bannerTimerS;

        private bool lapTimerSearchDone;

        public bool TrackLimitsEnabled => enforceTrackLimits;

        public static bool GetSavedTrackLimitsEnabled()
        {
            return PlayerPrefs.GetInt(PrefsKeyTrackLimitsEnabled, 1) != 0;
        }

        public static void SaveTrackLimitsEnabled(bool enabled)
        {
            PlayerPrefs.SetInt(PrefsKeyTrackLimitsEnabled, enabled ? 1 : 0);
            PlayerPrefs.Save();
        }

        public void SetTrackLimitsEnabled(bool enabled)
        {
            enforceTrackLimits = enabled;
            SaveTrackLimitsEnabled(enabled);

            if (!enabled)
            {
                offTrackAccumS = 0f;
                invalidateNextLapQueued = false;
                bannerTimerS = 0f;
                if (bannerGroup != null) bannerGroup.alpha = 0f;
                if (invalidPillGo != null && invalidPillGo.activeSelf)
                    invalidPillGo.SetActive(false);
            }
        }

        private void Awake()
        {
            enforceTrackLimits = GetSavedTrackLimitsEnabled();
            if (vehiclePhysics == null)
                vehiclePhysics = GetComponent<AetherVehiclePhysics>(); if (vehiclePhysics == null) vehiclePhysics = FindAnyObjectByType<AetherVehiclePhysics>();
            if (lapTimer == null)
                lapTimer = LapTimer.SelectBestLapTimer();
            lapTimerSearchDone = lapTimer != null;
        }

        private void Start()
        {
            if (lapTimer == null && !lapTimerSearchDone)
            {
                lapTimer = LapTimer.SelectBestLapTimer();
                lapTimerSearchDone = true;
            }
            BuildBannerUi();
        }

        private void OnDestroy()
        {
            if (canvasGo != null) Destroy(canvasGo);
        }

        private void Update()
        {
            if (Time.timeScale <= 0.01f) return;
            if (vehiclePhysics == null) return;

            float dt = Time.deltaTime;
            UpdateBannerFade(dt);

            if (!enforceTrackLimits || lapTimer == null)
            {
                if (invalidPillGo != null && invalidPillGo.activeSelf)
                    invalidPillGo.SetActive(false);
                return;
            }

            // Detect new lap transition to apply queued final-corner penalty if needed
            if (lapTimer.CurrentLap != lastObservedLap)
            {
                lastObservedLap = lapTimer.CurrentLap;
                if (invalidateNextLapQueued && lapTimer.RaceStarted)
                {
                    invalidateNextLapQueued = false;
                    lapTimer.InvalidateCurrentLap("NEXT LAP INVALIDATED — FINAL CORNER CUT");
                    ShowBanner("NEXT LAP INVALIDATED", "TRACK LIMITS EXCEEDED ON PREVIOUS FINAL CORNER");
                }
            }

            if (invalidPillGo != null)
            {
                bool showPill = lapTimer.RaceStarted && !lapTimer.IsCurrentLapValid;
                if (invalidPillGo.activeSelf != showPill)
                    invalidPillGo.SetActive(showPill);
                if (showPill)
                    UpdateInvalidPillPlacementBelowDeltaBar();
            }

            if (!lapTimer.RaceStarted || vehiclePhysics.SpeedKph < minimumCheckSpeedKph)
            {
                offTrackAccumS = 0f;
                return;
            }

            // FIA 4-wheel rule: at least 1 wheel must remain on MainAsphalt or Kerb
            int groundedCount = 0;
            int offTrackCount = 0;
            for (int i = 0; i < 4; i++)
            {
                WheelTelemetry wt = vehiclePhysics.GetWheelTelemetry(i);
                if (!wt.Grounded) continue;
                groundedCount++;
                TrackSurfaceType st = vehiclePhysics.GetWheelSurfaceType(i);
                if (st == TrackSurfaceType.RunoffAsphalt || st == TrackSurfaceType.FrictionAsphaltGrass)
                {
                    offTrackCount++;
                }
            }

            bool allWheelsOffTrack = groundedCount >= 3 && offTrackCount == groundedCount;
            if (allWheelsOffTrack)
            {
                offTrackAccumS += dt;
                if (offTrackAccumS >= offTrackGraceSeconds)
                {
                    if (lapTimer.IsCurrentLapValid)
                    {
                        lapTimer.InvalidateCurrentLap("ALL 4 WHEELS OFF TRACK");
                        bool inFinalCorner = lapTimer.LapProgressNormalized >= finalCornerNextLapCutoff;
                        if (inFinalCorner)
                        {
                            invalidateNextLapQueued = true;
                            ShowBanner("LAP & NEXT LAP INVALIDATED", "TRACK LIMITS EXCEEDED AT FINAL CORNER");
                        }
                        else
                        {
                            ShowBanner("LAP TIME INVALIDATED", "ALL 4 WHEELS OFF TRACK (TRACK LIMITS)");
                        }
                    }
                    offTrackAccumS = 0f;
                }
            }
            else
            {
                offTrackAccumS = Mathf.Max(0f, offTrackAccumS - dt * 2.5f);
            }
        }

        private void ShowBanner(string title, string subtitle)
        {
            // Big flash banner intentionally suppressed: show persistent INVALID LAP pill cleanly below CMRT_DeltaBar only.
            bannerTimerS = 0f;
            if (bannerGroup != null) bannerGroup.alpha = 0f;
        }

        private void UpdateInvalidPillPlacementBelowDeltaBar()
        {
            if (invalidPillRect == null) return;

            if (cmrtDeltaBarRect == null && !deltaBarSearchDone)
            {
                deltaBarSearchDone = true;
                CmrtEssentialHudController hud = FindAnyObjectByType<CmrtEssentialHudController>();
                if (hud != null)
                {
                    Transform del = hud.transform.Find("SafeArea/CMRT_DeltaBar");
                    if (del == null)
                    {
                        foreach (RectTransform rt in hud.GetComponentsInChildren<RectTransform>(true))
                        {
                            if (rt != null && rt.name == "CMRT_DeltaBar")
                            {
                                del = rt;
                                break;
                            }
                        }
                    }
                    if (del != null) cmrtDeltaBarRect = del as RectTransform;
                }
            }

            float targetY = DefaultPillOffsetBelowTopY;
            if (cmrtDeltaBarRect != null && cmrtDeltaBarRect.gameObject.activeInHierarchy)
            {
                float bottomY = cmrtDeltaBarRect.anchoredPosition.y - (cmrtDeltaBarRect.rect.height * cmrtDeltaBarRect.localScale.y);
                targetY = bottomY - DeltaBarGapPx;
            }

            if (float.IsNaN(lastPillOffsetY) || Mathf.Abs(targetY - lastPillOffsetY) > 0.5f)
            {
                lastPillOffsetY = targetY;
                invalidPillRect.anchoredPosition = new Vector2(0f, targetY);
            }
        }

        private void UpdateBannerFade(float dt)
        {
            if (bannerGroup != null && bannerGroup.alpha > 0f)
                bannerGroup.alpha = 0f;
            bannerTimerS = 0f;
        }

        private void BuildBannerUi()
        {
            canvasGo = new GameObject("W17_TrackLimitsCanvas");
            Canvas canvas = canvasGo.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 105;

            CanvasScaler scaler = canvasGo.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;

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

            Font bold = CmrtHudTheme.ArchivoBoldFont;

            // Persistent red INVALID LAP badge anchored directly below CMRT_DeltaBar (top-center, 8px gap)
            invalidPillGo = new GameObject("InvalidLapPill");
            invalidPillGo.transform.SetParent(safeRoot.transform, false);
            invalidPillRect = invalidPillGo.AddComponent<RectTransform>();
            invalidPillRect.anchorMin = new Vector2(0.5f, 1f);
            invalidPillRect.anchorMax = new Vector2(0.5f, 1f);
            invalidPillRect.pivot = new Vector2(0.5f, 1f);
            invalidPillRect.sizeDelta = new Vector2(176f, 30f);
            invalidPillRect.anchoredPosition = new Vector2(0f, DefaultPillOffsetBelowTopY);
            Image pbg = invalidPillGo.AddComponent<Image>();
            pbg.color = new Color(0.86f, 0.14f, 0.18f, 0.92f);
            pbg.raycastTarget = false;
            CreateBannerText(invalidPillGo.transform, "PillTxt", "INVALID LAP", bold, 15, Color.white, Vector2.zero, Vector2.one);
            invalidPillGo.SetActive(false);
        }

        private static Text CreateBannerText(Transform parent, string name, string txt, Font font, int size, Color col, Vector2 aMin, Vector2 aMax)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            RectTransform rt = go.AddComponent<RectTransform>();
            rt.anchorMin = aMin;
            rt.anchorMax = aMax;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
            Text t = go.AddComponent<Text>();
            t.text = txt;
            t.font = font;
            t.fontSize = size;
            t.color = col;
            t.alignment = TextAnchor.MiddleCenter;
            t.raycastTarget = false;
            return t;
        }
    }
}
