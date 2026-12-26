using System;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using Aether.Kernel;
using UnityEngine;

namespace Aether.Driving
{
    [DisallowMultipleComponent]
    [RequireComponent(typeof(AetherVehiclePhysics))]
    public sealed class AetherTelemetryRecorder : MonoBehaviour
    {
        private const string SchemaVersion = "1.0";
        private const int DefaultQueueCapacity = 4096;

        [Header("Session Identity")]
        [SerializeField] private string driverId = "unknown";
        [SerializeField] private string trackId = "unknown";
        [SerializeField] private string sessionLabel = "physics-validation";
        [SerializeField, TextArea(2, 4)] private string notes = "";

        [Header("Recorder")]
        [SerializeField, Range(256, 16384)] private int queueCapacity = DefaultQueueCapacity;

        private readonly object queueLock = new object();
        private AetherVehiclePhysics vehiclePhysics;
        private Rigidbody body;
        private TelemetrySample[] queue;
        private Thread writerThread;
        private int queueReadIndex;
        private int queueWriteIndex;
        private int queueCount;
        private bool stopRequested;
        private volatile string writerError;
        private long capturedSamples;
        private long writtenSamples;
        private long droppedSamples;
        private int lastQueuedConfigRevision = int.MinValue;
        private string sessionDirectory;
        private string metadataJson;
        private string stopReason;
        private bool applicationPaused;
        private bool resumeOnUnpause;

        public bool IsRecording { get; private set; }
        public string SessionDirectory => sessionDirectory;

        private void Awake()
        {
            vehiclePhysics = GetComponent<AetherVehiclePhysics>();
            body = GetComponent<Rigidbody>();
        }

        private void Update()
        {
            Thread thread = writerThread;
            if (thread != null)
            {
                if (!string.IsNullOrEmpty(writerError))
                    EndRecording("writer_error");
                else if (!IsRecording && !thread.IsAlive)
                    EndRecording(stopReason);
            }
            TryResumeAfterPause();
        }

        public void BeginRecording()
        {
#if !UNITY_EDITOR && !DEVELOPMENT_BUILD
            return;
#else
            if (vehiclePhysics == null)
                vehiclePhysics = GetComponent<AetherVehiclePhysics>();
            if (body == null)
                body = GetComponent<Rigidbody>();
            if (IsRecording)
                return;
            if (writerThread != null)
            {
                if (writerThread.IsAlive)
                {
                    Debug.LogError("Cannot start a new Aether telemetry session while the previous writer is still shutting down.", this);
                    return;
                }
                EndRecording(stopReason);
            }
            if (vehiclePhysics == null || body == null)
            {
                Debug.LogError("Aether telemetry recorder requires an initialized AetherVehiclePhysics and Rigidbody.", this);
                return;
            }

            try
            {
                int capacity = Mathf.Clamp(queueCapacity, 256, 16384);
                queue = new TelemetrySample[capacity];
                queueReadIndex = 0;
                queueWriteIndex = 0;
                queueCount = 0;
                capturedSamples = 0;
                writtenSamples = 0;
                droppedSamples = 0;
                lastQueuedConfigRevision = int.MinValue;
                writerError = null;
                stopRequested = false;
                stopReason = "manual_or_lifecycle";

                DateTime startedUtc = DateTime.UtcNow;
                string timestamp = startedUtc.ToString("yyyyMMdd'T'HHmmssfff'Z'", CultureInfo.InvariantCulture);
                string folderName = $"{timestamp}_{SanitizeFileName(sessionLabel)}_{Guid.NewGuid():N}";
                sessionDirectory = Path.Combine(Application.persistentDataPath, "AetherTelemetry", folderName);

                metadataJson = BuildSessionMetadata(startedUtc);
                writerThread = new Thread(WriterLoop)
                {
                    IsBackground = true,
                    Name = "Aether telemetry writer"
                };
                IsRecording = true;
                writerThread.Start();
                Debug.Log($"Aether telemetry recording started: {sessionDirectory}", this);
            }
            catch (Exception exception)
            {
                IsRecording = false;
                writerThread = null;
                Debug.LogError($"Could not start Aether telemetry recording: {exception}", this);
            }
#endif
        }

        public void EndRecording()
        {
            EndRecording("manual_or_lifecycle");
        }

        private void EndRecording(string reason)
        {
            Thread thread = writerThread;
            if (thread == null)
                return;

            IsRecording = false;
            stopReason = reason;
            lock (queueLock)
            {
                stopRequested = true;
                Monitor.PulseAll(queueLock);
            }

            if (!thread.Join(10000))
            {
                Debug.LogError($"Aether telemetry writer did not stop within 10 seconds; files may be incomplete: {sessionDirectory}", this);
                return;
            }

            writerThread = null;
            WriteSessionSummary();
            if (!string.IsNullOrEmpty(writerError))
                Debug.LogError($"Aether telemetry writer failed: {writerError}", this);
            else
                Debug.Log($"Aether telemetry recording saved ({writtenSamples} samples, {droppedSamples} dropped): {sessionDirectory}", this);
        }

        private void OnDisable()
        {
            resumeOnUnpause = false;
            EndRecording("component_disabled");
        }

        private void OnApplicationPause(bool paused)
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            applicationPaused = paused;
            if (paused)
            {
                if (IsRecording)
                {
                    resumeOnUnpause = true;
                    EndRecording("application_paused");
                }
            }
            else
            {
                TryResumeAfterPause();
            }
#endif
        }

        private void OnApplicationQuit()
        {
            resumeOnUnpause = false;
            EndRecording("application_quit");
        }

        private void TryResumeAfterPause()
        {
            if (!resumeOnUnpause || applicationPaused || writerThread != null || !isActiveAndEnabled)
                return;
            if (!string.IsNullOrEmpty(writerError))
            {
                resumeOnUnpause = false;
                Debug.LogError($"Aether telemetry was not resumed because the previous writer failed: {writerError}", this);
                return;
            }

            resumeOnUnpause = false;
            BeginRecording();
        }

        internal void CaptureSubstep(
            AetherVehiclePhysics source,
            in DriverControlInput controls,
            in Corner4<WheelContactSample> contacts,
            float fixedDeltaTime,
            float substepDeltaTime,
            int substepIndex,
            int substeps,
            double physicsCpuMicroseconds,
            Vec3 substepForceWorld,
            Vec3 substepTorqueWorld)
        {
            if (!IsRecording || queue == null || body == null)
                return;

            ref readonly AetherSimKernel sim = ref source.V3Kernel;
            int configRevision = source.PhysicsConfigurationRevision;
            bool configurationChanged = configRevision != lastQueuedConfigRevision;
            TelemetrySample sample = new TelemetrySample
            {
                Index = capturedSamples + droppedSamples,
                ConfigRevision = configRevision,
                ConfigSnapshotJson = configurationChanged ? source.PhysicsConfigurationSnapshotJson : null,
                SimTimeS = sim.SimTimeS,
                RealtimeS = Time.realtimeSinceStartupAsDouble,
                UnityFixedTimeS = Time.fixedTimeAsDouble,
                FrameCount = Time.frameCount,
                FixedDeltaTimeS = fixedDeltaTime,
                SubstepDeltaTimeS = substepDeltaTime,
                SubstepIndex = substepIndex,
                Substeps = substeps,
                PhysicsCpuMicroseconds = physicsCpuMicroseconds,
                TimeScale = Time.timeScale,
                Position = body.position,
                Rotation = body.rotation,
                LinearVelocity = body.linearVelocity,
                AngularVelocity = body.angularVelocity,
                RigidbodyMassKg = body.mass,
                RigidbodyCenterOfMass = body.centerOfMass,
                RigidbodyInertiaTensor = body.inertiaTensor,
                RigidbodyInertiaTensorRotation = body.inertiaTensorRotation,
                SubstepForceWorld = substepForceWorld,
                SubstepTorqueWorld = substepTorqueWorld,
                Controls = controls,
                KernelState = sim.State,
                EnvironmentConfiguration = sim.EnvConfig,
                EnvironmentState = sim.EnvState,
                TrackWetness01 = source.TrackWetness,
                RainIntensity01 = source.RainIntensity,
                LapHarvestedMj = source.ErsLapHarvestedMj,
                LapDeployedMj = source.ErsLapDeployedMj,
                Contacts = contacts
            };

            lock (queueLock)
            {
                if (!IsRecording || stopRequested)
                    return;
                if (queueCount == queue.Length)
                {
                    droppedSamples++;
                    return;
                }

                queue[queueWriteIndex] = sample;
                queueWriteIndex = (queueWriteIndex + 1) % queue.Length;
                queueCount++;
                capturedSamples++;
                if (configurationChanged)
                    lastQueuedConfigRevision = configRevision;
                Monitor.Pulse(queueLock);
            }
        }

        private string BuildSessionMetadata(DateTime startedUtc)
        {
            ref readonly AetherSimKernel sim = ref vehiclePhysics.V3Kernel;
            string activeSceneName = UnityEngine.SceneManagement.SceneManager.GetActiveScene().name;
            string resolvedTrackId = string.IsNullOrWhiteSpace(trackId) ||
                                     string.Equals(trackId, "unknown", StringComparison.OrdinalIgnoreCase)
                ? activeSceneName
                : trackId;
            SessionMetadata metadata = new SessionMetadata
            {
                schemaVersion = SchemaVersion,
                startedUtc = startedUtc.ToString("O", CultureInfo.InvariantCulture),
                samplingStage = "After each kernel substep and adapter velocity/contact update; before native PhysX solve.",
                physicsCpuScope = "Measured from immediately before AetherSimKernel.StepSubstep through adapter velocity/angular-velocity integration and propagated contact-distance update; excludes input/contact sampling, pre-substep auto-shift, native PhysX solve, force submission, and asynchronous serialization.",
                applicationVersion = Application.version,
                unityVersion = Application.unityVersion,
                sceneName = activeSceneName,
                platform = Application.platform.ToString(),
                deviceModel = SystemInfo.deviceModel,
                operatingSystem = SystemInfo.operatingSystem,
                processor = SystemInfo.processorType,
                processorCount = SystemInfo.processorCount,
                systemMemoryMb = SystemInfo.systemMemorySize,
                graphicsDevice = SystemInfo.graphicsDeviceName,
                graphicsMemoryMb = SystemInfo.graphicsMemorySize,
                driverId = driverId,
                trackId = resolvedTrackId,
                sessionLabel = sessionLabel,
                notes = notes,
                vehicleName = vehiclePhysics.gameObject.name,
                vehicleProfile = vehiclePhysics.PhysicsProfile.ToString(),
                handlingTier = vehiclePhysics.HandlingTier.ToString(),
                weatherPreset = vehiclePhysics.WeatherPreset.ToString(),
                activeCompound = vehiclePhysics.ActiveCompound.ToString(),
                tractionControl = vehiclePhysics.TractionControl.ToString(),
                ersMode = vehiclePhysics.ErsMode.ToString(),
                physicsSubstepsConfigured = vehiclePhysics.PhysicsSubSteps,
                recorderQueueCapacitySamples = Mathf.Clamp(queueCapacity, 256, 16384),
                absEnabled = vehiclePhysics.AbsEnabled,
                laserScanMicroBumpsEnabled = vehiclePhysics.LaserScanMicroBumpsEnabled,
                autoActiveAeroEnabled = vehiclePhysics.AutoActiveAeroEnabled,
                autoShiftEnabled = vehiclePhysics.AutoShiftEnabled,
                startsWithTyreBlankets = vehiclePhysics.StartsWithTyreBlankets,
                damageMultiplier = vehiclePhysics.DamageMultiplier,
                groundMask = vehiclePhysics.GroundMask.value,
                vehicleProfileAssetJson = vehiclePhysics.VehicleProfile != null
                    ? JsonUtility.ToJson(vehiclePhysics.VehicleProfile, false)
                    : "",
                frontTireThermalParametersJson = JsonUtility.ToJson(vehiclePhysics.FrontThermalParameters, false),
                rearTireThermalParametersJson = JsonUtility.ToJson(vehiclePhysics.RearThermalParameters, false),
                fixedDeltaTimeS = Time.fixedDeltaTime,
                targetFrameRate = Application.targetFrameRate,
                vSyncCount = QualitySettings.vSyncCount,
                physicsSolverIterations = Physics.defaultSolverIterations,
                physicsSolverVelocityIterations = Physics.defaultSolverVelocityIterations,
                kernelConfigJson = JsonUtility.ToJson(sim.Config, false),
                environmentConfigJson = JsonUtility.ToJson(sim.EnvConfig, false),
                initialKernelStateJson = JsonUtility.ToJson(sim.State, false),
                initialEnvironmentStateJson = JsonUtility.ToJson(sim.EnvState, false),
                physicsConfigurationRevision = vehiclePhysics.PhysicsConfigurationRevision,
                physicsConfigurationSnapshotJson = vehiclePhysics.PhysicsConfigurationSnapshotJson
            };
            return JsonUtility.ToJson(metadata, true);
        }

        private void WriterLoop()
        {
            try
            {
                Directory.CreateDirectory(sessionDirectory);
                using (StreamWriter metadataWriter = new StreamWriter(Path.Combine(sessionDirectory, "session.json"), false, new UTF8Encoding(false)))
                    metadataWriter.WriteLine(metadataJson);

                using (StreamWriter writer = new StreamWriter(Path.Combine(sessionDirectory, "telemetry.csv"), false, new UTF8Encoding(false), 65536))
                using (StreamWriter configWriter = new StreamWriter(Path.Combine(sessionDirectory, "physics_configurations.jsonl"), false, new UTF8Encoding(false), 8192))
                {
                    writer.WriteLine(BuildCsvHeader());
                    StringBuilder rowBuffer = new StringBuilder(8192);
                    char[] writeChunk = new char[8192];
                    int sinceFlush = 0;
                    while (true)
                    {
                        TelemetrySample sample;
                        lock (queueLock)
                        {
                            while (queueCount == 0 && !stopRequested)
                                Monitor.Wait(queueLock);
                            if (queueCount == 0 && stopRequested)
                                break;

                            sample = queue[queueReadIndex];
                            queueReadIndex = (queueReadIndex + 1) % queue.Length;
                            queueCount--;
                        }

                        FormatCsvRow(rowBuffer, in sample);
                        WriteStringBuilderLine(writer, rowBuffer, writeChunk);
                        if (!string.IsNullOrEmpty(sample.ConfigSnapshotJson))
                            WriteConfigurationSnapshot(configWriter, in sample);
                        writtenSamples++;
                        if (++sinceFlush >= 256)
                        {
                            writer.Flush();
                            sinceFlush = 0;
                        }
                    }
                    writer.Flush();
                    configWriter.Flush();
                }
            }

            catch (Exception exception)
            {
                writerError = exception.ToString();
            }
        }

        private static void WriteConfigurationSnapshot(StreamWriter writer, in TelemetrySample sample)
        {
            writer.Write("{\"revision\":");
            writer.Write(sample.ConfigRevision.ToString(CultureInfo.InvariantCulture));
            writer.Write(",\"simTimeS\":");
            writer.Write(sample.SimTimeS.ToString("R", CultureInfo.InvariantCulture));
            writer.Write(",\"config\":");
            writer.Write(sample.ConfigSnapshotJson);
            writer.WriteLine("}");
            writer.Flush();
        }

        private void WriteSessionSummary()
        {
            if (string.IsNullOrEmpty(sessionDirectory) || !Directory.Exists(sessionDirectory))
                return;

            try
            {
                SessionSummary summary = new SessionSummary
                {
                    schemaVersion = SchemaVersion,
                    stoppedUtc = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture),
                    stopReason = stopReason,
                    capturedSamples = capturedSamples,
                    writtenSamples = writtenSamples,
                    droppedSamples = droppedSamples,
                    csvFileBytes = GetFileLength(Path.Combine(sessionDirectory, "telemetry.csv")),
                    metadataFileBytes = GetFileLength(Path.Combine(sessionDirectory, "session.json")),
                    physicsConfigurationFileBytes = GetFileLength(Path.Combine(sessionDirectory, "physics_configurations.jsonl")),
                    writerError = writerError ?? ""
                };
                File.WriteAllText(
                    Path.Combine(sessionDirectory, "session_summary.json"),
                    JsonUtility.ToJson(summary, true),
                    new UTF8Encoding(false));
            }
            catch (Exception exception)
            {
                Debug.LogError($"Could not write Aether telemetry summary: {exception}", this);
            }
        }

        private static long GetFileLength(string path)
        {
            return File.Exists(path) ? new FileInfo(path).Length : 0L;
        }

        private static string BuildCsvHeader()
        {
            StringBuilder row = new StringBuilder(8192);
            AddHeader(row,
                "sample_index", "config_revision", "sim_time_s", "realtime_s", "unity_fixed_time_s", "frame_count",
                "fixed_delta_time_s", "substep_delta_time_s", "substep_index", "physics_substeps",
                "substep_cpu_us", "time_scale");
            AddVectorHeader(row, "rigidbody_position_world_m");
            AddQuaternionHeader(row, "rigidbody_rotation_world");
            AddVectorHeader(row, "rigidbody_linear_velocity_world_mps");
            AddVectorHeader(row, "rigidbody_angular_velocity_world_radps");
            AddHeader(row, "rigidbody_mass_kg");
            AddVectorHeader(row, "rigidbody_center_of_mass_local_m");
            AddVectorHeader(row, "rigidbody_inertia_tensor_kgm2");
            AddQuaternionHeader(row, "rigidbody_inertia_tensor_rotation");
            AddVectorHeader(row, "kernel_substep_force_world_n");
            AddVectorHeader(row, "kernel_substep_torque_world_nm");

            AddHeader(row,
                "input_steering_norm", "input_throttle_01", "input_brake_01", "input_clutch_01",
                "input_upshift", "input_downshift", "input_manual_override", "input_pit_limiter",
                "input_aero_mode", "input_ers_mode", "input_tc_mode", "input_abs_enabled");
            AddHeader(row,
                "track_wetness_01", "rain_intensity_01", "lap_harvested_mj", "lap_deployed_mj",
                "env_air_density_kgm3", "env_air_density_ratio", "env_track_temperature_c",
                "env_rubber_groove_01");
            AddVectorHeader(row, "env_live_wind_world_mps");
            AddHeader(row, "env_config_altitude_m", "env_config_ambient_temp_c",
                "env_config_relative_humidity_01", "env_config_solar_load_01",
                "env_config_rain_intensity_01", "env_config_track_wetness_01",
                "env_config_base_rubber_groove_01");
            AddVectorHeader(row, "env_config_base_wind_world_mps");
            AddHeader(row, "env_config_wind_gust_mps");

            AddKernelStateHeader(row);
            for (int i = 0; i < 4; i++)
                AddWheelHeader(row, i);
            return row.ToString();
        }

        private static void AddKernelStateHeader(StringBuilder row)
        {
            AddVectorHeader(row, "kernel_position_world_m");
            AddQuaternionHeader(row, "kernel_rotation_world");
            AddVectorHeader(row, "kernel_linear_velocity_world_mps");
            AddVectorHeader(row, "kernel_angular_velocity_world_radps");
            AddVectorHeader(row, "kernel_acceleration_local_mps2");
            AddHeader(row,
                "kernel_front_ride_height_m", "kernel_rear_ride_height_m", "kernel_pitch_deg", "kernel_roll_deg",
                "kernel_yaw_slip_deg", "kernel_active_aero_blend", "kernel_downforce_front_n", "kernel_downforce_rear_n",
                "kernel_drag_n", "kernel_aero_side_force_n", "kernel_aero_pitch_torque_nm", "kernel_aero_yaw_torque_nm",
                "kernel_aero_balance_front_pct", "kernel_floor_stall_blend", "kernel_aero_stalled",
                "kernel_dirty_air_factor", "kernel_live_air_density_kgm3");
            AddVectorHeader(row, "kernel_live_wind_world_mps");
            AddHeader(row,
                "kernel_gear", "kernel_engine_rpm", "kernel_shift_timer_s", "kernel_clutch_engagement",
                "kernel_ice_power_kw", "kernel_turbo_boost", "kernel_mguk_power_kw", "kernel_battery_soc",
                "kernel_lap_harvested_mj", "kernel_clipping", "kernel_manual_override", "kernel_fuel_kg",
                "kernel_filtered_rear_hydraulic_brake_nm", "kernel_live_brake_bias_front",
                "kernel_tc_intervention", "kernel_abs_intervention", "kernel_steering_rack_torque_nm",
                "kernel_counter_steer_assist_deg",
                "damage_front_wing_left", "damage_front_wing_right", "damage_rear_wing", "damage_floor_plank",
                "damage_plank_wear_mm");
            for (int i = 0; i < 4; i++)
                AddHeader(row, $"damage_suspension_{i}", $"damage_tyre_puncture_{i}");
        }

        private static void AddWheelHeader(StringBuilder row, int index)
        {
            string p = $"wheel_{index}_";
            AddHeader(row, p + "contact", p + "contact_surface");
            AddVectorHeader(row, p + "contact_point_world_m");
            AddVectorHeader(row, p + "contact_normal_world");
            AddHeader(row, p + "hit_distance_m", p + "contact_grip_scale", p + "rolling_drag_scale",
                p + "water_depth_mm", p + "rubber_groove_01", p + "track_temperature_c",
                p + "hub_x_m", p + "hub_y_m", p + "hub_z_m", p + "compression_m",
                p + "compression_velocity_mps", p + "steer_angle_rad", p + "dynamic_camber_deg",
                p + "toe_deg", p + "normal_load_n", p + "tyre_deflection_m", p + "effective_radius_m",
                p + "vertical_stiffness_npm", p + "angular_velocity_radps", p + "spin_angle_rad",
                p + "slip_ratio_raw", p + "slip_angle_raw_rad", p + "slip_ratio_relaxed",
                p + "slip_angle_relaxed_rad", p + "slip_velocity_mps", p + "force_longitudinal_n",
                p + "force_lateral_n", p + "self_aligning_torque_nm", p + "combined_utilization",
                p + "temp_inner_c", p + "temp_center_c", p + "temp_outer_c", p + "temp_carcass_c",
                p + "rim_gas_temp_c", p + "pressure_bar", p + "pressure_grip_mult",
                p + "thermal_carcass_mult", p + "thermal_tread_mult", p + "wear_01", p + "graining_01",
                p + "blistering_01", p + "flat_spot_01", p + "dirt_contamination_01",
                p + "marble_contamination_01", p + "hydroplane_01", p + "thermal_grip_mult",
                p + "brake_disc_temp_c", p + "applied_brake_torque_nm",
                p + "kernel_grounded", p + "kernel_contact_surface");
        }

        private static void WriteStringBuilderLine(StreamWriter writer, StringBuilder buffer, char[] chunk)
        {
            int total = buffer.Length;
            int offset = 0;
            while (offset < total)
            {
                int count = Math.Min(total - offset, chunk.Length);
                buffer.CopyTo(offset, chunk, 0, count);
                writer.Write(chunk, 0, count);
                offset += count;
            }
            writer.WriteLine();
        }

        private static void FormatCsvRow(StringBuilder row, in TelemetrySample s)
        {
            row.Clear();
            Add(row, s.Index);
            Add(row, s.ConfigRevision);
            Add(row, s.SimTimeS);
            Add(row, s.RealtimeS);
            Add(row, s.UnityFixedTimeS);
            Add(row, s.FrameCount);
            Add(row, s.FixedDeltaTimeS);
            Add(row, s.SubstepDeltaTimeS);
            Add(row, s.SubstepIndex);
            Add(row, s.Substeps);
            Add(row, s.PhysicsCpuMicroseconds);
            Add(row, s.TimeScale);
            Add(row, s.Position);
            Add(row, s.Rotation);
            Add(row, s.LinearVelocity);
            Add(row, s.AngularVelocity);
            Add(row, s.RigidbodyMassKg);
            Add(row, s.RigidbodyCenterOfMass);
            Add(row, s.RigidbodyInertiaTensor);
            Add(row, s.RigidbodyInertiaTensorRotation);
            Add(row, s.SubstepForceWorld.X); Add(row, s.SubstepForceWorld.Y); Add(row, s.SubstepForceWorld.Z);
            Add(row, s.SubstepTorqueWorld.X); Add(row, s.SubstepTorqueWorld.Y); Add(row, s.SubstepTorqueWorld.Z);

            DriverControlInput input = s.Controls;
            Add(row, input.SteeringNorm);
            Add(row, input.Throttle01);
            Add(row, input.Brake01);
            Add(row, input.Clutch01);
            Add(row, input.UpshiftRequest);
            Add(row, input.DownshiftRequest);
            Add(row, input.ManualOverrideMom);
            Add(row, input.PitLimiterActive);
            Add(row, (int)input.RequestedAeroMode);
            Add(row, (int)input.ErsMode);
            Add(row, (int)input.TcMode);
            Add(row, input.AbsEnabled);
            Add(row, s.TrackWetness01);
            Add(row, s.RainIntensity01);
            Add(row, s.LapHarvestedMj);
            Add(row, s.LapDeployedMj);
            Add(row, s.EnvironmentState.AirDensityKgM3);
            Add(row, s.EnvironmentState.AirDensityRatio);
            Add(row, s.EnvironmentState.LiveTrackTempC);
            Add(row, s.EnvironmentState.LiveRubberGroove01);
            Add(row, s.EnvironmentState.LiveWindWorldMps);
            EnvironmentConfig environment = s.EnvironmentConfiguration;
            Add(row, environment.AltitudeM); Add(row, environment.AmbientTempC);
            Add(row, environment.RelativeHumidity01); Add(row, environment.SolarLoad01);
            Add(row, environment.RainIntensity01); Add(row, environment.TrackWetness01);
            Add(row, environment.BaseRubberGroove01); Add(row, environment.BaseWindWorldMps);
            Add(row, environment.WindGustMps);

            AppendKernelState(row, in s.KernelState);
            for (int i = 0; i < 4; i++)
            {
                WheelSimState wheel = s.KernelState.Wheels[i];
                WheelContactSample contact = s.Contacts[i];
                AppendWheel(row, in wheel, in contact);
            }
        }

        private static void AppendKernelState(StringBuilder row, in ChassisSimState s)
        {
            Add(row, s.PositionWorld);
            Add(row, s.RotationWorld.X); Add(row, s.RotationWorld.Y); Add(row, s.RotationWorld.Z); Add(row, s.RotationWorld.W);
            Add(row, s.LinearVelWorld);
            Add(row, s.AngularVelWorld);
            Add(row, s.AccelLocalMps2);
            Add(row, s.FrontRideHeightM); Add(row, s.RearRideHeightM); Add(row, s.PitchDeg);
            Add(row, s.RollDeg); Add(row, s.YawSlipDeg); Add(row, s.ActiveAeroBlend01);
            Add(row, s.DownforceFrontN); Add(row, s.DownforceRearN); Add(row, s.TotalDragN);
            Add(row, s.AeroSideForceN); Add(row, s.AeroPitchTorqueNm); Add(row, s.AeroYawTorqueNm);
            Add(row, s.AeroBalanceFrontPct); Add(row, s.FloorStallBlend01); Add(row, s.IsAeroStalled);
            Add(row, s.DirtyAirFactor01); Add(row, s.LiveAirDensityKgM3);
            Add(row, s.LiveWindWorldMps);
            Add(row, s.Gear); Add(row, s.EngineRpm); Add(row, s.ShiftTimerS);
            Add(row, s.ClutchEngagement01); Add(row, s.IcePowerKw); Add(row, s.TurboBoost01);
            Add(row, s.MgukPowerKw); Add(row, s.BatterySoc01); Add(row, s.LapHarvestedMj);
            Add(row, s.IsClipping); Add(row, s.ManualOverrideActive); Add(row, s.FuelKg);
            Add(row, s.FilteredRearHydBrakeNm); Add(row, s.LiveBrakeBiasFront01);
            Add(row, s.TcIntervention01); Add(row, s.AbsIntervention01);
            Add(row, s.SteeringRackTorqueNm); Add(row, s.CounterSteerAssistDeg);
            Add(row, s.Damage.FrontWingLeft01); Add(row, s.Damage.FrontWingRight01);
            Add(row, s.Damage.RearWing01); Add(row, s.Damage.FloorPlank01); Add(row, s.Damage.PlankWearMm);
            for (int i = 0; i < 4; i++)
            {
                Add(row, s.Damage.SuspensionDamage01[i]);
                Add(row, s.Damage.TyrePuncture01[i]);
            }
        }

        private static void AppendWheel(
            StringBuilder row,
            in WheelSimState w,
            in WheelContactSample c)
        {
            Add(row, c.HasContact);
            Add(row, (int)c.Surface);
            Add(row, c.ContactPointWorld);
            Add(row, c.SurfaceNormalWorld);
            Add(row, c.HitDistanceM, c.GripScale, c.RollingDragScale, c.WaterDepthMm,
                c.RubberGroove01, c.TrackTempC);
            Add(row, w.HubLocalM.X); Add(row, w.HubLocalM.Y); Add(row, w.HubLocalM.Z);
            Add(row, w.CompressionM); Add(row, w.CompressionVelMps); Add(row, w.SteerAngleRad);
            Add(row, w.DynamicCamberDeg); Add(row, w.ToeDeg); Add(row, w.NormalLoadN);
            Add(row, w.TyreDeflectionM); Add(row, w.EffectiveRadiusM); Add(row, w.DynamicVerticalStiffnessNPerM);
            Add(row, w.AngularVelRadS); Add(row, w.SpinAngleRad); Add(row, w.SlipRatioRaw);
            Add(row, w.SlipAngleRawRad); Add(row, w.SlipRatioRelaxed); Add(row, w.SlipAngleRelaxedRad);
            Add(row, w.SlipVelocityMps); Add(row, w.ForceLongN); Add(row, w.ForceLatN);
            Add(row, w.SelfAligningTorqueNm); Add(row, w.CombinedUtilization);
            Add(row, w.TempInnerC); Add(row, w.TempCenterC); Add(row, w.TempOuterC);
            Add(row, w.TempCarcassC); Add(row, w.RimGasTempC); Add(row, w.PressureBar);
            Add(row, w.PressureGripMult); Add(row, w.ThermalCarcassMult); Add(row, w.ThermalTreadMult);
            Add(row, w.Wear01); Add(row, w.Graining01); Add(row, w.Blistering01); Add(row, w.FlatSpot01);
            Add(row, w.DirtContamination01); Add(row, w.MarbleContamination01); Add(row, w.Hydroplane01);
            Add(row, w.ThermalGripMult); Add(row, w.BrakeDiscTempC); Add(row, w.AppliedBrakeTorqueNm);
            Add(row, w.Grounded);
            Add(row, (int)w.ContactSurface);
        }

        private static void AddHeader(StringBuilder row, params string[] columns)
        {
            for (int i = 0; i < columns.Length; i++)
            {
                if (row.Length > 0) row.Append(',');
                row.Append(columns[i]);
            }
        }

        private static void AddVectorHeader(StringBuilder row, string prefix) =>
            AddHeader(row, prefix + "_x", prefix + "_y", prefix + "_z");

        private static void AddQuaternionHeader(StringBuilder row, string prefix) =>
            AddHeader(row, prefix + "_x", prefix + "_y", prefix + "_z", prefix + "_w");

        private static void Add(StringBuilder row, bool value) => AddRaw(row, value ? "1" : "0");
        private static void Add(StringBuilder row, int value) => AddRaw(row, value.ToString(CultureInfo.InvariantCulture));
        private static void Add(StringBuilder row, long value) => AddRaw(row, value.ToString(CultureInfo.InvariantCulture));
        private static void Add(StringBuilder row, float value) => AddRaw(row, value.ToString("R", CultureInfo.InvariantCulture));
        private static void Add(StringBuilder row, double value) => AddRaw(row, value.ToString("R", CultureInfo.InvariantCulture));

        private static void Add(StringBuilder row, Vector3 value)
        {
            Add(row, value.x); Add(row, value.y); Add(row, value.z);
        }

        private static void Add(StringBuilder row, Vec3 value)
        {
            Add(row, value.X); Add(row, value.Y); Add(row, value.Z);
        }

        private static void Add(StringBuilder row, Quaternion value)
        {
            Add(row, value.x); Add(row, value.y); Add(row, value.z); Add(row, value.w);
        }

        private static void Add(StringBuilder row, float a, float b, float c, float d, float e, float f)
        {
            Add(row, a); Add(row, b); Add(row, c); Add(row, d); Add(row, e); Add(row, f);
        }

        private static void AddRaw(StringBuilder row, string value)
        {
            if (row.Length > 0) row.Append(',');
            row.Append(value);
        }

        private static string SanitizeFileName(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
                return "session";
            char[] invalid = Path.GetInvalidFileNameChars();
            StringBuilder result = new StringBuilder(value.Length);
            for (int i = 0; i < value.Length; i++)
            {
                char c = value[i];
                bool isInvalid = false;
                for (int j = 0; j < invalid.Length; j++)
                {
                    if (c == invalid[j])
                    {
                        isInvalid = true;
                        break;
                    }
                }
                result.Append(isInvalid || char.IsWhiteSpace(c) ? '_' : c);
            }
            return result.ToString();
        }

        [Serializable]
        private sealed class SessionMetadata
        {
            public string schemaVersion;
            public string startedUtc;
            public string samplingStage;
            public string physicsCpuScope;
            public string applicationVersion;
            public string unityVersion;
            public string sceneName;
            public string platform;
            public string deviceModel;
            public string operatingSystem;
            public string processor;
            public int processorCount;
            public int systemMemoryMb;
            public string graphicsDevice;
            public int graphicsMemoryMb;
            public string driverId;
            public string trackId;
            public string sessionLabel;
            public string notes;
            public string vehicleName;
            public string vehicleProfile;
            public string handlingTier;
            public string weatherPreset;
            public string activeCompound;
            public string tractionControl;
            public string ersMode;
            public int physicsSubstepsConfigured;
            public int recorderQueueCapacitySamples;
            public bool absEnabled;
            public bool laserScanMicroBumpsEnabled;
            public bool autoActiveAeroEnabled;
            public bool autoShiftEnabled;
            public bool startsWithTyreBlankets;
            public float damageMultiplier;
            public int groundMask;
            public string vehicleProfileAssetJson;
            public string frontTireThermalParametersJson;
            public string rearTireThermalParametersJson;
            public float fixedDeltaTimeS;
            public int targetFrameRate;
            public int vSyncCount;
            public int physicsSolverIterations;
            public int physicsSolverVelocityIterations;
            public string kernelConfigJson;
            public string environmentConfigJson;
            public string initialKernelStateJson;
            public string initialEnvironmentStateJson;
            public int physicsConfigurationRevision;
            public string physicsConfigurationSnapshotJson;
        }

        [Serializable]
        private sealed class SessionSummary
        {
            public string schemaVersion;
            public string stoppedUtc;
            public string stopReason;
            public long capturedSamples;
            public long writtenSamples;
            public long droppedSamples;
            public long csvFileBytes;
            public long metadataFileBytes;
            public long physicsConfigurationFileBytes;
            public string writerError;
        }

        private struct TelemetrySample
        {
            public long Index;
            public int ConfigRevision;
            public string ConfigSnapshotJson;
            public double SimTimeS;
            public double RealtimeS;
            public double UnityFixedTimeS;
            public int FrameCount;
            public float FixedDeltaTimeS;
            public float SubstepDeltaTimeS;
            public int SubstepIndex;
            public int Substeps;
            public double PhysicsCpuMicroseconds;
            public float TimeScale;
            public Vector3 Position;
            public Quaternion Rotation;
            public Vector3 LinearVelocity;
            public Vector3 AngularVelocity;
            public float RigidbodyMassKg;
            public Vector3 RigidbodyCenterOfMass;
            public Vector3 RigidbodyInertiaTensor;
            public Quaternion RigidbodyInertiaTensorRotation;
            public Vec3 SubstepForceWorld;
            public Vec3 SubstepTorqueWorld;
            public DriverControlInput Controls;
            public ChassisSimState KernelState;
            public EnvironmentConfig EnvironmentConfiguration;
            public EnvironmentSimState EnvironmentState;
            public float TrackWetness01;
            public float RainIntensity01;
            public float LapHarvestedMj;
            public float LapDeployedMj;
            public Corner4<WheelContactSample> Contacts;
        }
    }
}
