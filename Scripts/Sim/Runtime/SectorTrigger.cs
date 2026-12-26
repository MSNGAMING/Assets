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

    private void Awake()
    {
        if (lapTimer == null) lapTimer = LapTimer.SelectBestLapTimer();
        if (lapTimer != null) lapTimer.RegisterExternalSectorTrigger();
    }

    private void OnTriggerEnter(Collider other)
    {
        if (Time.timeScale <= 0.01f) return;

        Transform root = other.attachedRigidbody ? other.attachedRigidbody.transform : other.transform;
        AetherVehiclePhysics vp = root.GetComponentInParent<AetherVehiclePhysics>();
        bool isPlayer = root.CompareTag("Player") || vp != null;
        if (!isPlayer) return;

        float now = Time.unscaledTime;
        if (now - lastTriggerTime < crossingCooldownS) return;
        lastTriggerTime = now;

        if (lapTimer == null) lapTimer = LapTimer.SelectBestLapTimer();
        if (lapTimer != null && lapTimer.RaceStarted)
        {
            lapTimer.RegisterExternalSectorTrigger();
            lapTimer.RecordSectorSplit(sectorIndex);
        }
    }
}
