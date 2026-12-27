using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif
using Aether.Driving;

namespace Aether.Sim
{
    /// <summary>
    /// Phase 2 Engineering Telemetry & Performance Benchmark Overlay (toggle with F3).
    /// Measures real-time 0-100 kph, 0-200 kph, peak lateral G, peak braking G, aero balance,
    /// ride heights, 2026 PU kW, and 4-corner wheel loads/slips/temps for sim validation.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class W17SimTelemetryDebugger : MonoBehaviour
    {
        [SerializeField] private AetherVehiclePhysics vehiclePhysics;
        [SerializeField] private bool showOverlay = false;
#if ENABLE_INPUT_SYSTEM
        [SerializeField] private Key toggleKey = Key.F3;
#endif
        [SerializeField] private KeyCode legacyToggleKey = KeyCode.F3;

        private float peakLatG;
        private float peakBrakeG;
        private float peakSpeedKph;

        // Live acceleration benchmark timers (0-100 & 0-200 kph)
        private bool accelTimingActive;
        private float accelStartTime;
        private float zeroTo100S;
        private float zeroTo200S;

        private GUIStyle boxStyle;
        private GUIStyle textStyle;

        public void AssignVehicle(AetherVehiclePhysics physics) => vehiclePhysics = physics;

        private void Awake()
        {
            useGUILayout = false;
            if (vehiclePhysics == null) vehiclePhysics = GetComponent<AetherVehiclePhysics>();
        }

        private void Update()
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
#if ENABLE_INPUT_SYSTEM
            Keyboard kb = Keyboard.current;
            if (kb != null && kb[toggleKey].wasPressedThisFrame)
            {
                showOverlay = !showOverlay;
            }
#endif
#if ENABLE_LEGACY_INPUT_MANAGER
            if (Input.GetKeyDown(legacyToggleKey))
            {
                showOverlay = !showOverlay;
            }
#endif

            if (vehiclePhysics == null || Time.timeScale <= 0.01f) return;

            VehicleTelemetrySnapshot t = vehiclePhysics.Telemetry;

            // Live 0-100 / 0-200 kph run timer
            if (t.SpeedKph < 2f && t.Throttle > 0.3f)
            {
                accelTimingActive = true;
                accelStartTime = Time.time;
                zeroTo100S = 0f;
                zeroTo200S = 0f;
            }
            else if (accelTimingActive)
            {
                float elapsed = Time.time - accelStartTime;
                if (zeroTo100S <= 0f && t.SpeedKph >= 100f) zeroTo100S = elapsed;
                if (zeroTo200S <= 0f && t.SpeedKph >= 200f)
                {
                    zeroTo200S = elapsed;
                    accelTimingActive = false;
                }
                if (elapsed > 15f) accelTimingActive = false;
            }

            if (!showOverlay) return;

            float absLat = Mathf.Abs(t.LateralG);
            if (absLat > peakLatG) peakLatG = absLat;
            if (-t.LongitudinalG > peakBrakeG) peakBrakeG = -t.LongitudinalG;
            if (t.SpeedKph > peakSpeedKph) peakSpeedKph = t.SpeedKph;
#endif
        }

        private void OnGUI()
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            if (!showOverlay || vehiclePhysics == null) return;

            if (boxStyle == null)
            {
                boxStyle = new GUIStyle(GUI.skin.box);
                textStyle = new GUIStyle(GUI.skin.label) { fontSize = 13, richText = true };
                textStyle.normal.textColor = Color.white;
            }

            VehicleTelemetrySnapshot t = vehiclePhysics.Telemetry;
            WheelTelemetry fl = vehiclePhysics.GetWheelTelemetry(0);
            WheelTelemetry fr = vehiclePhysics.GetWheelTelemetry(1);
            WheelTelemetry rl = vehiclePhysics.GetWheelTelemetry(2);
            WheelTelemetry rr = vehiclePhysics.GetWheelTelemetry(3);

            string z100 = zeroTo100S > 0f ? $"{zeroTo100S:F2}s" : "--";
            string z200 = zeroTo200S > 0f ? $"{zeroTo200S:F2}s" : "--";

            Matrix4x4 prevMatrix = GUI.matrix;
            float uiScale = Mathf.Clamp(Screen.height / 720f, 0.85f, 2.2f);
            GUI.matrix = Matrix4x4.Scale(new Vector3(uiScale, uiScale, 1f));

            GUILayout.BeginArea(new Rect(16f, 92f, 495f, 352f), boxStyle);
            GUILayout.Label("<b>W17 SIM VALIDATION TELEMETRY (F3 to hide)</b>", textStyle);
            GUILayout.Label($"Speed: <b>{t.SpeedKph:F1} kph</b> (Peak {peakSpeedKph:F1}) | 0-100: <b>{z100}</b> | 0-200: <b>{z200}</b>", textStyle);
            GUILayout.Label($"G-Force: Lat <b>{t.LateralG:+0.00;-0.00}G</b> (Peak {peakLatG:F2}G) | Long <b>{t.LongitudinalG:+0.00;-0.00}G</b> (MaxBrk {peakBrakeG:F2}G)", textStyle);
            GUILayout.Label($"2026 PU: ICE <b>{t.IcePowerKw:F0} kW</b> | MGU-K <b>{t.MgukPowerKw:+0;-0;0} kW</b> | Net <b>{t.IcePowerKw + t.MgukPowerKw:F0} kW</b> | Clutch Slip {t.Clutch * 100f:F0}%", textStyle);
            GUILayout.Label($"ERS: SoC <b>{t.BatterySoC * 100f:F1}%</b> | Temp {vehiclePhysics.ErsBatteryTempC:F1}°C | H/D {vehiclePhysics.ErsLapHarvestedMj:F2}/{vehiclePhysics.ErsLapDeployedMj:F2} MJ", textStyle);
            GUILayout.Label($"Aero ({t.AeroMode}): DF <b>{t.TotalDownforceN:F0} N</b> ({t.AeroBalanceFrontPercent:F1}%F) | Drag {t.TotalDragN:F0} N | Stall={t.IsAeroStalled}", textStyle);
            GUILayout.Label($"Ride Height: F <b>{t.FrontRideHeightMm:F1} mm</b> / R <b>{t.RearRideHeightMm:F1} mm</b> | PlankWear {vehiclePhysics.PlankWearMm:F2}mm | Hydro {vehiclePhysics.MaxWheelAquaplaneFraction * 100f:F0}%", textStyle);
            GUILayout.Label($"FL: {fl.NormalLoadN:F0}N  SA:{fl.SlipAngleDeg:+0.0;-0.0}°  SR:{fl.SlipRatio:+0.00;-0.00}  T:{fl.CarcassTempC:F0}°C  Brk:{fl.BrakeDiscTempC:F0}°C", textStyle);
            GUILayout.Label($"FR: {fr.NormalLoadN:F0}N  SA:{fr.SlipAngleDeg:+0.0;-0.0}°  SR:{fr.SlipRatio:+0.00;-0.00}  T:{fr.CarcassTempC:F0}°C  Brk:{fr.BrakeDiscTempC:F0}°C", textStyle);
            GUILayout.Label($"RL: {rl.NormalLoadN:F0}N  SA:{rl.SlipAngleDeg:+0.0;-0.0}°  SR:{rl.SlipRatio:+0.00;-0.00}  T:{rl.CarcassTempC:F0}°C  Brk:{rl.BrakeDiscTempC:F0}°C", textStyle);
            GUILayout.Label($"RR: {rr.NormalLoadN:F0}N  SA:{rr.SlipAngleDeg:+0.0;-0.0}°  SR:{rr.SlipRatio:+0.00;-0.00}  T:{rr.CarcassTempC:F0}°C  Brk:{rr.BrakeDiscTempC:F0}°C", textStyle);
            GUILayout.EndArea();
            GUI.matrix = prevMatrix;
#endif
        }
    }
}
