using System;
using UnityEngine;
using UnityEngine.SceneManagement;
using TMPro;
using Aether.Driving;

public enum SectorSplitStatus
{
    None = 0,
    Yellow = 1,
    Green = 2,
    Purple = 3
}

/// <summary>
/// Production-grade Lap & Sector Timer wired directly to AetherVehiclePhysics and CMRT Essential HUD.
/// Fixes trigger rotation misses, missing Player tag, noisy speed delta, and sector color tracking.
/// </summary>
public class LapTimer : MonoBehaviour
{
    [Header("UI Reference (Optional Legacy TMP)")]
    public TMP_Text timerText;

    [Header("Track & Crossing Rules")]
    public string trackId = "W17_Circuit";
    [Tooltip("Minimum valid lap time in seconds (prevents accidental double triggers).")]
    public float minLapTime = 10f;
    [Tooltip("Cooldown after any start/finish crossing before another crossing can register.")]
    public float crossingCooldownS = 4.0f;
    [Tooltip("Keep false so crossing works even if the Start/Finish box collider is rotated 180 deg.")]
    public bool requireForwardDirection = false;
    [Tooltip("Approximate lap length in meters; auto-calibrates on your first completed lap.")]
    public float estimatedLapLengthM = 4411f;
    [Tooltip("If enabled, lap 1 starts automatically as soon as the car exceeds 5 km/h even before crossing the line.")]
    public bool autoStartOnDriveOff = true;

    public int CurrentLap => currentLap;
    public float CurrentLapTime => currentLapTime;
    public float LastLapTime => lastLapTime;
    public float BestLapTime => bestLapTime < float.MaxValue ? bestLapTime : 0f;
    public bool HasLastLap => lastLapTime > 0f;
    public bool HasBestLap => bestLapTime < float.MaxValue;
    public bool HasDeltaReference => hasBestLapReferenceBins;
    public bool UsingSessionFallbackRef => usingSessionFallbackRef;
    public bool RaceStarted => raceStarted;
    public bool ShowingLastLap => HasLastLap && (Time.unscaledTime - lastLapCompletedUnscaledTime) < 4.0f;
    public int CurrentSector => currentSector;
    public float CurrentSectorElapsedTime => raceStarted ? Mathf.Max(0f, currentLapTime - sectorStartLapTime) : 0f;
    public float LiveDeltaSeconds => liveDeltaSeconds;
    public float LiveSpeedDeltaKph => liveSpeedDeltaKph;
    public float LapProgressNormalized => lapProgressNormalized;
    public bool IsCurrentLapValid => currentLapValid;
    public string LastInvalidationReason => lastInvalidationReason;
    public event Action<string> OnLapInvalidated;

    private bool currentLapValid = true;
    private string lastInvalidationReason = "";

    public static string GetPbPrefsKey(string sceneName) => $"W17_PB_{sceneName}";

    public static float GetSavedBestLapForScene(string sceneName)
    {
        if (string.IsNullOrEmpty(sceneName)) return 0f;
        return PlayerPrefs.GetFloat(GetPbPrefsKey(sceneName), 0f);
    }

    public void InvalidateCurrentLap(string reason)
    {
        if (!currentLapValid) return;
        currentLapValid = false;
        lastInvalidationReason = reason ?? "TRACK LIMITS";
        OnLapInvalidated?.Invoke(lastInvalidationReason);
    }

    private int currentLap;
    private float currentLapTime;
    private float lastLapTime;
    private float bestLapTime = float.MaxValue;
    private bool raceStarted;
    private float lastCrossingUnscaledTime = -100f;
    private float lastLapCompletedUnscaledTime = -100f;

    private readonly float[] currentSectorTimes = new float[3];
    private readonly float[] lastSectorTimes = new float[3];
    private readonly float[] bestSectorTimes = { float.MaxValue, float.MaxValue, float.MaxValue };
    private readonly SectorSplitStatus[] currentSectorStatus = new SectorSplitStatus[3];
    private int currentSector;
    private float sectorStartLapTime;

    // 200-bin distance-indexed reference lap table for rock-solid CMRT Delta Bar
    private const int DeltaBins = 200;
    private readonly float[] currentLapBinTimes = new float[DeltaBins];
    private readonly float[] currentLapBinSpeeds = new float[DeltaBins];
    private readonly float[] bestLapBinTimes = new float[DeltaBins];
    private readonly float[] bestLapBinSpeeds = new float[DeltaBins];
    private bool hasBestLapReferenceBins;
    private bool usingSessionFallbackRef;
    private float fastestSessionRefLapTime = float.MaxValue;
    private int lastRecordedBin = -1;
    private bool startedFromStartLine;
    private bool sectorFallbackWarned;
    private float lapDistanceAccumulatedM;
    private float lapProgressNormalized;
    private float liveDeltaSeconds;
    private float liveSpeedDeltaKph;
    private Vector3 lastPlayerPos;
    private bool hasLastPlayerPos;
    private Transform trackedPlayer;
    private AetherVehiclePhysics trackedPhysics;
    private BoxCollider gateCollider;
    private bool hasExternalSectorTriggers;
    private bool hasSpawnStartPlane;
    private Vector3 spawnStartPos;
    private Vector3 spawnStartFwd = Vector3.forward;

    public void RegisterExternalSectorTrigger()
    {
        hasExternalSectorTriggers = true;
    }

    /// <summary>
    /// Resolves the authoritative LapTimer in a scene, preferring one attached to a StartFinish BoxCollider
    /// so duplicate manager/placeholder timers never steal HUD focus.
    /// </summary>
    public static LapTimer SelectBestLapTimer()
    {
        LapTimer[] all = FindObjectsByType<LapTimer>(FindObjectsSortMode.None);
        if (all == null || all.Length == 0) return null;
        if (all.Length == 1) return all[0];

        LapTimer best = all[0];
        int bestScore = int.MinValue;
        for (int i = 0; i < all.Length; i++)
        {
            LapTimer cand = all[i];
            if (cand == null) continue;
            int score = 0;
            BoxCollider bc = cand.GetComponent<BoxCollider>();
            if (bc != null) score += bc.isTrigger ? 20 : 10;
            string n = cand.gameObject.name;
            if (!string.IsNullOrEmpty(n) &&
                (n.IndexOf("StartFinish", StringComparison.OrdinalIgnoreCase) >= 0 ||
                 n.IndexOf("Start_Finish", StringComparison.OrdinalIgnoreCase) >= 0))
                score += 15;
            if (score > bestScore)
            {
                bestScore = score;
                best = cand;
            }
        }
        return best;
    }

    public event Action<int, float, bool> OnLapCompleted;
    public event Action<int, float, float> OnSectorCompleted;

    public float GetCurrentSectorTime(int index) => (index >= 0 && index < 3) ? currentSectorTimes[index] : 0f;
    public float GetLastSectorTime(int index) => (index >= 0 && index < 3) ? lastSectorTimes[index] : 0f;
    public float GetBestSectorTime(int index) => (index >= 0 && index < 3 && bestSectorTimes[index] < float.MaxValue) ? bestSectorTimes[index] : 0f;
    public SectorSplitStatus GetSectorStatus(int index) => (index >= 0 && index < 3) ? currentSectorStatus[index] : SectorSplitStatus.None;

    public void SetTrackedPlayer(Transform player)
    {
        trackedPlayer = player;
        trackedPhysics = player != null ? player.GetComponent<AetherVehiclePhysics>() : null;
        hasLastPlayerPos = false;
    }

    private void Awake()
    {
        gateCollider = GetComponent<BoxCollider>();
        if (gateCollider != null && !gateCollider.isTrigger &&
            (gameObject.name.IndexOf("StartFinish", StringComparison.OrdinalIgnoreCase) >= 0 ||
             gameObject.name.IndexOf("Trigger", StringComparison.OrdinalIgnoreCase) >= 0))
        {
            gateCollider.isTrigger = true;
        }
        ResolveTrackedVehicle();
    }

    private void ResolveTrackedVehicle()
    {
        if (trackedPhysics == null)
        {
            trackedPhysics = FindAnyObjectByType<AetherVehiclePhysics>();
            if (trackedPhysics != null) trackedPlayer = trackedPhysics.transform;
        }
        if (trackedPlayer == null)
        {
            GameObject p = GameObject.FindWithTag("Player");
            if (p != null) trackedPlayer = p.transform;
        }

        // Runtime guarantee that player car <-> TrackTrigger collisions are enabled even if ProjectSettings diverged
        int trigLayer = LayerMask.NameToLayer("TrackTrigger");
        if (trigLayer >= 0 && trackedPlayer != null)
        {
            Physics.IgnoreLayerCollision(trackedPlayer.gameObject.layer, trigLayer, false);
        }
    }

    void Update()
    {
        if (trackedPlayer == null) ResolveTrackedVehicle();

        if (!raceStarted && autoStartOnDriveOff && trackedPhysics != null && trackedPhysics.SpeedKph > 5f)
        {
            StartNewLap(1);
        }

        if (raceStarted)
        {
            float dt = Time.deltaTime;
            if (dt > 0f)
            {
                currentLapTime += dt;
                UpdateDistanceAndDelta(dt);
            }
        }

        UpdateUI();
    }

    private void UpdateDistanceAndDelta(float dt)
    {
        if (trackedPlayer == null) return;

        Vector3 pos = trackedPlayer.position;
        if (!hasLastPlayerPos)
        {
            lastPlayerPos = pos;
            hasLastPlayerPos = true;
            return;
        }

        Vector3 prevPos = lastPlayerPos;
        Vector3 planarDelta = pos - prevPos;
        planarDelta.y = 0f;
        float stepDist = planarDelta.magnitude;
        lastPlayerPos = pos;

        if (stepDist > 40f || stepDist < 0.0001f) return;

        lapDistanceAccumulatedM += stepDist;
        float speedKph = trackedPhysics != null ? trackedPhysics.SpeedKph : (stepDist / dt) * 3.6f;

        // Continuous swept plane-crossing fallback (prevents missed laps from thin triggers, tunneling, or missing trigger layers)
        TryDetectPlaneCrossingLap(prevPos, pos);

        float norm = Mathf.Clamp01(lapDistanceAccumulatedM / Mathf.Max(200f, estimatedLapLengthM));
        lapProgressNormalized = norm;

        int bin = Mathf.Clamp(Mathf.FloorToInt(norm * (DeltaBins - 1)), 0, DeltaBins - 1);
        if (lastRecordedBin >= 0 && bin > lastRecordedBin)
        {
            float prevT = currentLapBinTimes[lastRecordedBin];
            float prevV = currentLapBinSpeeds[lastRecordedBin];
            int span = bin - lastRecordedBin;
            for (int b = lastRecordedBin + 1; b <= bin; b++)
            {
                if (currentLapBinTimes[b] <= 0f)
                {
                    float frac = (float)(b - lastRecordedBin) / span;
                    currentLapBinTimes[b] = Mathf.Lerp(prevT, currentLapTime, frac);
                    currentLapBinSpeeds[b] = Mathf.Lerp(prevV, speedKph, frac);
                }
            }
            lastRecordedBin = bin;
        }
        else if (currentLapBinTimes[bin] <= 0f)
        {
            currentLapBinTimes[bin] = currentLapTime;
            currentLapBinSpeeds[bin] = speedKph;
            lastRecordedBin = bin;
        }

        // Pure distance sectors when no external triggers exist, plus hybrid safety fallback
        // if an external Sector1/Sector2 trigger is mispositioned or skipped during a lap.
        if (!hasExternalSectorTriggers)
        {
            int estimatedSector = Mathf.Clamp(Mathf.FloorToInt(norm * 3f), 0, 2);
            if (estimatedSector > currentSector)
            {
                RecordSectorSplit(currentSector);
                currentSector = estimatedSector;
            }
        }
        else if (startedFromStartLine || lapDistanceAccumulatedM >= 500f)
        {
            if (currentSector == 0 && norm >= 0.48f)
            {
                if (!sectorFallbackWarned)
                {
                    sectorFallbackWarned = true;
                    Debug.LogWarning("[LapTimer] External Sector1_Trigger did not fire before 48% lap distance — using distance fallback so CMRT sector timers keep running.");
                }
                RecordSectorSplit(0);
            }
            else if (currentSector == 1 && norm >= 0.80f)
            {
                if (!sectorFallbackWarned)
                {
                    sectorFallbackWarned = true;
                    Debug.LogWarning("[LapTimer] External Sector2_Trigger did not fire before 80% lap distance — using distance fallback so CMRT sector timers keep running.");
                }
                RecordSectorSplit(1);
            }
        }

        if (hasBestLapReferenceBins && bestLapBinTimes[bin] > 0f)
        {
            float targetDelta = currentLapTime - bestLapBinTimes[bin];
            liveDeltaSeconds = Mathf.Lerp(liveDeltaSeconds, targetDelta, 1f - Mathf.Exp(-10f * dt));
            float targetSpeedDelta = speedKph - bestLapBinSpeeds[bin];
            liveSpeedDeltaKph = Mathf.Lerp(liveSpeedDeltaKph, targetSpeedDelta, 1f - Mathf.Exp(-8f * dt));
        }
        else
        {
            liveDeltaSeconds = 0f;
            liveSpeedDeltaKph = 0f;
        }
    }

    public void RecordSectorSplit(int sectorIndex)
    {
        if (!raceStarted || sectorIndex < 0 || sectorIndex >= 3) return;
        // Prevent duplicate firing when both OnTriggerEnter and swept plane crossing / fallback hit the same sector
        if (currentSectorTimes[sectorIndex] > 0.01f) return;

        float split = Mathf.Max(0.01f, currentLapTime - sectorStartLapTime);
        sectorStartLapTime = currentLapTime;
        currentSectorTimes[sectorIndex] = split;
        if (sectorIndex < 2)
            currentSector = Mathf.Max(currentSector, sectorIndex + 1);

        float prevBest = bestSectorTimes[sectorIndex];
        float delta = prevBest < float.MaxValue ? (split - prevBest) : 0f;
        if (currentLapValid && split < bestSectorTimes[sectorIndex])
        {
            bestSectorTimes[sectorIndex] = split;
            currentSectorStatus[sectorIndex] = SectorSplitStatus.Purple;
        }
        else if (lastSectorTimes[sectorIndex] > 0.01f && split < lastSectorTimes[sectorIndex])
        {
            currentSectorStatus[sectorIndex] = SectorSplitStatus.Green;
        }
        else
        {
            currentSectorStatus[sectorIndex] = SectorSplitStatus.Yellow;
        }

        OnSectorCompleted?.Invoke(sectorIndex, split, delta);
    }

    private void TryDetectPlaneCrossingLap(Vector3 prevWorld, Vector3 currWorld)
    {
        if (!raceStarted || Time.timeScale <= 0.01f || currentLapTime < minLapTime) return;
        float now = Time.unscaledTime;
        if (now - lastCrossingUnscaledTime < crossingCooldownS) return;

        if (gateCollider != null)
        {
            Transform gt = gateCollider.transform;
            Vector3 p0 = gt.InverseTransformPoint(prevWorld) - gateCollider.center;
            Vector3 p1 = gt.InverseTransformPoint(currWorld) - gateCollider.center;
            Vector3 sz = gateCollider.size;
            bool thinAlongZ = sz.z <= sz.x;
            float d0 = thinAlongZ ? p0.z : p0.x;
            float d1 = thinAlongZ ? p1.z : p1.x;

            if ((d0 < 0f && d1 >= 0f) || (d0 > 0f && d1 <= 0f))
            {
                float denom = d0 - d1;
                float t = Mathf.Abs(denom) > 1e-5f ? Mathf.Clamp01(d0 / denom) : 0.5f;
                Vector3 hitLocal = Vector3.Lerp(p0, p1, t);
                float halfWide = (thinAlongZ ? sz.x : sz.z) * 0.5f + 4.5f;
                float halfHigh = sz.y * 0.5f + 5.0f;
                float lat = thinAlongZ ? hitLocal.x : hitLocal.z;
                if (Mathf.Abs(lat) <= halfWide && Mathf.Abs(hitLocal.y) <= halfHigh)
                {
                    if (requireForwardDirection && trackedPlayer != null)
                    {
                        Vector3 gateAxis = thinAlongZ ? gt.forward : gt.right;
                        if (Vector3.Dot(trackedPlayer.forward, gateAxis) <= 0f) return;
                    }
                    CompleteLap(now);
                }
            }
            return;
        }

        // No BoxCollider trigger on this LapTimer: fall back to loop-closure across initial drive-off start plane
        if (hasSpawnStartPlane && lapDistanceAccumulatedM >= 350f)
        {
            Vector3 v0 = prevWorld - spawnStartPos;
            Vector3 v1 = currWorld - spawnStartPos;
            float d0 = Vector3.Dot(v0, spawnStartFwd);
            float d1 = Vector3.Dot(v1, spawnStartFwd);
            if (d0 < 0f && d1 >= 0f)
            {
                float t = Mathf.Clamp01(d0 / (d0 - d1));
                Vector3 hit = Vector3.Lerp(v0, v1, t);
                Vector3 right = Vector3.Cross(Vector3.up, spawnStartFwd).normalized;
                float lat = Mathf.Abs(Vector3.Dot(hit, right));
                if (lat <= 22f && Mathf.Abs(hit.y) <= 8f)
                {
                    CompleteLap(now);
                }
            }
        }
    }

    private void OnTriggerEnter(Collider other)
    {
        if (Time.timeScale <= 0.01f) return;

        Transform root = other.attachedRigidbody ? other.attachedRigidbody.transform : other.transform;
        AetherVehiclePhysics vp = root.GetComponentInParent<AetherVehiclePhysics>();
        if (vp == null) vp = root.GetComponentInChildren<AetherVehiclePhysics>();
        bool isPlayer = root.CompareTag("Player") || vp != null || (trackedPlayer != null && root == trackedPlayer);
        if (!isPlayer) return;

        float now = Time.unscaledTime;
        if (now - lastCrossingUnscaledTime < crossingCooldownS) return;

        if (requireForwardDirection && Vector3.Dot(root.forward, transform.forward) <= 0f)
        {
            return;
        }

        trackedPlayer = vp != null ? vp.transform : root;
        if (vp != null) trackedPhysics = vp;

        if (!raceStarted)
        {
            lastCrossingUnscaledTime = now;
            StartNewLap(1, fromStartLine: true);
            return;
        }

        if (currentLapTime < minLapTime) return;
        CompleteLap(now);
    }

    private void CompleteLap(float now)
    {
        lastCrossingUnscaledTime = now;

        // Close final sector (S3)
        RecordSectorSplit(2);

        lastLapTime = currentLapTime;
        lastLapCompletedUnscaledTime = now;
        for (int i = 0; i < 3; i++) lastSectorTimes[i] = currentSectorTimes[i];

        // Only calibrate track length from a full lap started at the Start/Finish line (not a short partial out-lap)
        if (startedFromStartLine && lapDistanceAccumulatedM > 300f)
        {
            estimatedLapLengthM = lapDistanceAccumulatedM;
        }

        bool isNewBest = currentLapValid && lastLapTime < bestLapTime;
        if (isNewBest)
        {
            bestLapTime = lastLapTime;
            usingSessionFallbackRef = false;
            CopyCurrentBinsToBest();
            string scName = SceneManager.GetActiveScene().name;
            if (!string.IsNullOrEmpty(scName))
            {
                float prevSaved = PlayerPrefs.GetFloat(GetPbPrefsKey(scName), 0f);
                if (prevSaved <= 0f || bestLapTime < prevSaved)
                {
                    PlayerPrefs.SetFloat(GetPbPrefsKey(scName), bestLapTime);
                    PlayerPrefs.Save();
                }
            }
        }
        else if (!HasBestLap && lapDistanceAccumulatedM > 300f && lastLapTime < fastestSessionRefLapTime)
        {
            // Keep official BEST/PB strictly valid-only (FIA rule), while still seeding the Delta Bar
            // with the fastest completed session lap so testing remains comparable after a track-limits trip.
            fastestSessionRefLapTime = lastLapTime;
            usingSessionFallbackRef = true;
            CopyCurrentBinsToBest();
        }

        if (trackedPhysics != null) trackedPhysics.NotifyNewLapStarted();
        OnLapCompleted?.Invoke(currentLap, lastLapTime, isNewBest);
        StartNewLap(currentLap + 1, fromStartLine: true);
    }

    public void ResetSession()
    {
        raceStarted = false;
        currentLap = 0;
        currentLapTime = 0f;
        lastLapTime = 0f;
        bestLapTime = float.MaxValue;
        currentLapValid = true;
        lastInvalidationReason = "";
        lastCrossingUnscaledTime = -100f;
        lastLapCompletedUnscaledTime = -100f;
        sectorStartLapTime = 0f;
        currentSector = 0;
        hasBestLapReferenceBins = false;
        usingSessionFallbackRef = false;
        fastestSessionRefLapTime = float.MaxValue;
        lastRecordedBin = -1;
        startedFromStartLine = false;
        sectorFallbackWarned = false;
        hasLastPlayerPos = false;
        hasSpawnStartPlane = false;
        lapDistanceAccumulatedM = 0f;
        lapProgressNormalized = 0f;
        liveDeltaSeconds = 0f;
        liveSpeedDeltaKph = 0f;
        Array.Clear(currentLapBinTimes, 0, currentLapBinTimes.Length);
        Array.Clear(currentLapBinSpeeds, 0, currentLapBinSpeeds.Length);
        Array.Clear(bestLapBinTimes, 0, bestLapBinTimes.Length);
        Array.Clear(bestLapBinSpeeds, 0, bestLapBinSpeeds.Length);
        for (int i = 0; i < 3; i++)
        {
            currentSectorTimes[i] = 0f;
            lastSectorTimes[i] = 0f;
            bestSectorTimes[i] = float.MaxValue;
            currentSectorStatus[i] = SectorSplitStatus.None;
        }
    }

    private void StartNewLap(int lapNumber, bool fromStartLine = false)
    {
        if (!raceStarted && trackedPlayer != null && !hasSpawnStartPlane)
        {
            spawnStartPos = trackedPlayer.position;
            Vector3 fwd = Vector3.ProjectOnPlane(trackedPlayer.forward, Vector3.up);
            spawnStartFwd = fwd.sqrMagnitude > 0.01f ? fwd.normalized : Vector3.forward;
            hasSpawnStartPlane = true;
        }
        currentLapValid = true;
        lastInvalidationReason = "";
        raceStarted = true;
        startedFromStartLine = fromStartLine;
        currentLap = lapNumber;
        currentLapTime = 0f;
        sectorStartLapTime = 0f;
        currentSector = 0;
        lastRecordedBin = -1;
        lapDistanceAccumulatedM = 0f;
        lapProgressNormalized = 0f;
        Array.Clear(currentSectorTimes, 0, currentSectorTimes.Length);
        Array.Clear(currentSectorStatus, 0, currentSectorStatus.Length);
        Array.Clear(currentLapBinTimes, 0, currentLapBinTimes.Length);
        Array.Clear(currentLapBinSpeeds, 0, currentLapBinSpeeds.Length);
    }

    private void CopyCurrentBinsToBest()
    {
        float lastValidT = 0f;
        float lastValidV = 0f;
        for (int i = 0; i < DeltaBins; i++)
        {
            if (currentLapBinTimes[i] > 0f)
            {
                lastValidT = currentLapBinTimes[i];
                lastValidV = currentLapBinSpeeds[i];
            }
            bestLapBinTimes[i] = lastValidT;
            bestLapBinSpeeds[i] = lastValidV;
        }
        hasBestLapReferenceBins = true;
    }

    private void UpdateUI()
    {
        if (timerText == null) return;

        string bestStr = bestLapTime < float.MaxValue ? FormatTime(bestLapTime) : "--:--.---";
        string lastStr = lastLapTime > 0f ? FormatTime(lastLapTime) : "--:--.---";

        timerText.text = $"Lap: {currentLap}\n" +
                         $"Time: {FormatTime(currentLapTime)}\n" +
                         $"Last: {lastStr}\n" +
                         $"Best: {bestStr}";
    }

    public static string FormatTime(float t)
    {
        if (float.IsNaN(t) || float.IsInfinity(t) || t < 0f) t = 0f;
        int totalMs = Mathf.FloorToInt(t * 1000f);
        int minutes = totalMs / 60000;
        int seconds = (totalMs / 1000) % 60;
        int ms = totalMs % 1000;
        return $"{minutes:00}:{seconds:00}.{ms:000}";
    }
}
