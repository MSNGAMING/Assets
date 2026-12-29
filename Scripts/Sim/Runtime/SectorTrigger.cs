using UnityEngine;
using Aether.Driving;

/// <summary>
/// Attached automatically by W17OneClickSetupTool to Sector1_Trigger and Sector2_Trigger
/// inside Track_Root/Timing_Triggers/ to record exact real-track S1 and S2 splits in LapTimer.
/// </summary>
[DisallowMultipleComponent]
public sealed class SectorTrigger : MonoBehaviour
{
    [Tooltip("0 = End of Sector 1, 1 = End of Sector 2 (Sector 3 closes at StartFinish_Trigger).")]
    [Range(0, 1)] public int sectorIndex = 0;
    public LapTimer lapTimer;
    [Min(1f)] public float crossingCooldownS = 5f;

    private float lastTriggerTime = -100f;
    private BoxCollider gateCollider;
    private Transform trackedPlayer;
    private AetherVehiclePhysics trackedPhysics;
    private Vector3 lastPlayerPos;
    private bool hasLastPlayerPos;

    private void Awake()
    {
        gateCollider = GetComponent<BoxCollider>();
        if (gateCollider != null && !gateCollider.isTrigger)
            gateCollider.isTrigger = true;
        if (lapTimer == null) lapTimer = LapTimer.SelectBestLapTimer();
        if (lapTimer != null) lapTimer.RegisterExternalSectorTrigger();
        ResolvePlayer();
    }

    private void ResolvePlayer()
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
        int trigLayer = LayerMask.NameToLayer("TrackTrigger");
        if (trigLayer >= 0 && trackedPlayer != null)
            Physics.IgnoreLayerCollision(trackedPlayer.gameObject.layer, trigLayer, false);
    }

    private void Update()
    {
        if (Time.timeScale <= 0.01f) return;
        if (trackedPlayer == null)
        {
            ResolvePlayer();
            return;
        }

        Vector3 curr = trackedPlayer.position;
        if (!hasLastPlayerPos)
        {
            lastPlayerPos = curr;
            hasLastPlayerPos = true;
            return;
        }
        Vector3 prev = lastPlayerPos;
        lastPlayerPos = curr;

        if (gateCollider == null || (curr - prev).sqrMagnitude > 1600f) return;

        Transform gt = gateCollider.transform;
        Vector3 p0 = gt.InverseTransformPoint(prev) - gateCollider.center;
        Vector3 p1 = gt.InverseTransformPoint(curr) - gateCollider.center;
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
                TryFireSector();
        }
    }

    private void OnTriggerEnter(Collider other)
    {
        if (Time.timeScale <= 0.01f) return;

        Transform root = other.attachedRigidbody ? other.attachedRigidbody.transform : other.transform;
        AetherVehiclePhysics vp = root.GetComponentInParent<AetherVehiclePhysics>();
        bool isPlayer = root.CompareTag("Player") || vp != null;
        if (!isPlayer) return;

        trackedPlayer = vp != null ? vp.transform : root;
        if (vp != null) trackedPhysics = vp;
        TryFireSector();
    }

    private void TryFireSector()
    {
        float now = Time.unscaledTime;
        if (now - lastTriggerTime < crossingCooldownS) return;

        if (lapTimer == null) lapTimer = LapTimer.SelectBestLapTimer();
        if (lapTimer != null && lapTimer.RaceStarted)
        {
            lastTriggerTime = now;
            lapTimer.RegisterExternalSectorTrigger();
            lapTimer.RecordSectorSplit(sectorIndex);
        }
    }
}
