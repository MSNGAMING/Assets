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
        private float bannerTimerS;

        private bool lapTimerSearchDone;

        private void Awake()
        {
            if (vehiclePhysics == null)
                vehiclePhysics = GetComponent<AetherVehiclePhysics>(); if (vehiclePhysics == null) vehiclePhysics = FindAnyObjectByType<AetherVehiclePhysics>();
            if (lapTimer == null)
                lapTimer = FindAnyObjectByType<LapTimer>();
            lapTimerSearchDone = lapTimer != null;
        }

        private void Start()
        {
            if (lapTimer == null && !lapTimerSearchDone)
            {
                lapTimer = FindAnyObjectByType<LapTimer>();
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
            if (bannerTitleText != null) bannerTitleText.text = title;
            if (bannerSubText != null) bannerSubText.text = subtitle;
            bannerTimerS = bannerDisplaySeconds;
        }

        private void UpdateBannerFade(float dt)
        {
            if (bannerGroup == null) return;
            if (bannerTimerS > 0f)
            {
                bannerTimerS -= dt;
                float alpha = bannerTimerS < 0.45f ? Mathf.Clamp01(bannerTimerS / 0.45f) : 1f;
                bannerGroup.alpha = alpha;
            }
            else if (bannerGroup.alpha > 0f)
            {
                bannerGroup.alpha = 0f;
            }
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
            Font med = CmrtHudTheme.ArchivoMediumFont;

            // Center-top warning banner
            GameObject bannerGo = new GameObject("TrackLimitsBanner");
            bannerGo.transform.SetParent(safeRoot.transform, false);
            RectTransform rt = bannerGo.AddComponent<RectTransform>();
            rt.anchorMin = new Vector2(0.32f, 0.865f);
            rt.anchorMax = new Vector2(0.68f, 0.945f);
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;

            Image bg = bannerGo.AddComponent<Image>();
            bg.color = new Color(0.08f, 0.04f, 0.05f, 0.90f);
            bg.raycastTarget = false;

            bannerGroup = bannerGo.AddComponent<CanvasGroup>();
            bannerGroup.alpha = 0f;
            bannerGroup.blocksRaycasts = false;
            bannerGroup.interactable = false;

            // Red top stripe
            GameObject stripe = new GameObject("RedStripe");
            stripe.transform.SetParent(bannerGo.transform, false);
            RectTransform srt = stripe.AddComponent<RectTransform>();
            srt.anchorMin = new Vector2(0f, 0.92f);
            srt.anchorMax = new Vector2(1f, 1f);
            srt.offsetMin = Vector2.zero;
            srt.offsetMax = Vector2.zero;
            Image simg = stripe.AddComponent<Image>();
            simg.color = new Color(0.95f, 0.20f, 0.24f, 1f);
            simg.raycastTarget = false;

            bannerTitleText = CreateBannerText(bannerGo.transform, "Title", "", bold, 24,
                new Color(1f, 0.28f, 0.30f, 1f), new Vector2(0.03f, 0.44f), new Vector2(0.97f, 0.90f));
            bannerSubText = CreateBannerText(bannerGo.transform, "Sub", "", med, 17,
                new Color(0.92f, 0.94f, 0.96f, 0.92f), new Vector2(0.03f, 0.08f), new Vector2(0.97f, 0.46f));

            // Small persistent red INVALID badge while on an invalidated lap (clear of notches/Dynamic Island)
            invalidPillGo = new GameObject("InvalidLapPill");
            invalidPillGo.transform.SetParent(safeRoot.transform, false);
            RectTransform prt = invalidPillGo.AddComponent<RectTransform>();
            prt.anchorMin = new Vector2(0.44f, 0.89f);
            prt.anchorMax = new Vector2(0.56f, 0.925f);
            prt.offsetMin = Vector2.zero;
            prt.offsetMax = Vector2.zero;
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
