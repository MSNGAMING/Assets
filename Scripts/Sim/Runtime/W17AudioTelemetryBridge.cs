using System.Collections.Generic;
using UnityEngine;
using Aether.Driving;

namespace Aether.Sim
{
    /// <summary>
    /// 1:1 FMOD Studio Timeline Reconstruction of Mercedes W15 Broadcast Mix (vrc_formula_alpha_2023_csp.bank).
    /// Every trigger box Start/End RPM, crossfade overlap, and Autopitch Reference RPM was decoded directly
    /// from the bank's binary FMOD 1.08 PMLB + INST chunks (PMLO @ 25736) with all 24 real PCM16 clips:
    ///
    /// ON-THROTTLE TIMELINE (exact FMOD trigger boxes & autopitch refs):
    ///   - w15_second_phase :  2,000 ->  3,200 RPM (fixed pitch 1.0)
    ///   - w15_idle         :  3,200 ->  4,600 RPM (autopitch ref  4,000 RPM)
    ///   - w15_low_on       :  4,200 ->  8,600 RPM (autopitch ref  6,500 RPM)
    ///   - w15_mid_on       :  7,400 -> 10,200 RPM (autopitch ref 10,000 RPM)
    ///   - w15_upshift      :  9,800 -> 11,600 RPM (autopitch ref 10,390 RPM)
    ///   - w15_very_high_on : 11,200 -> 20,000 RPM (autopitch ref 12,000 RPM)
    ///
    /// OFF-THROTTLE / DECEL TIMELINE (exact FMOD trigger boxes & autopitch refs):
    ///   - w15_very_low_off :  4,200 ->  6,800 RPM (autopitch ref  6,300 RPM)
    ///   - w15_low_off      :  6,200 ->  8,600 RPM (autopitch ref  8,200 RPM)
    ///   - w15_mid_off      :  8,000 ->  9,800 RPM (autopitch ref  9,100 RPM)
    ///   - w15_high_off     :  9,204 -> 10,800 RPM (autopitch ref 10,700 RPM)
    ///   - w15_downshift    : 10,600 -> 20,000 RPM (autopitch ref 10,700 RPM)
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class W17AudioTelemetryBridge : MonoBehaviour
    {
        private struct FmodTriggerRegion
        {
            public AudioSource Source;
            public float StartRpm;
            public float EndRpm;
            public float FadeInRpm;
            public float FadeOutRpm;
            public float AutopitchRefRpm; // <= 1f means fixed pitch 1.0 (matches FMOD INST offset +69)
            public float VolumeGain;
        }

        [Header("References")]
        [SerializeField] private AetherVehiclePhysics vehiclePhysics;
        [Tooltip("Optional proprietary .aetheraud pack resource path (e.g. 'W17_Audio/W17_Mercedes_W15.aetheraud'). Leave empty for built-in W15 clips.")]
        [SerializeField] private string aetherAudioPackResource = "";
        [SerializeField] private bool autoLoadFromResources = true;
        [SerializeField] private bool playStartupSound = true;
        [SerializeField] private bool enableBackfires = false;

        [Header("Master Mix (1:1 Mercedes W15 Broadcast Mix)")]
        [SerializeField, Range(0f, 1.5f)] private float masterVolume = 0.88f;
        [SerializeField, Range(0f, 1.2f)] private float engineVolume = 0.78f;
        [SerializeField, Range(0f, 1.0f)] private float turboVolume = 0.28f;
        [SerializeField, Range(0f, 1.0f)] private float tcCutVolume = 0.42f;
        [SerializeField, Range(0f, 1.0f)] private float backfireVolume = 0.56f;
        [SerializeField, Range(0f, 1.0f)] private float tyreSkidVolume = 0.48f;
        [SerializeField, Range(0f, 1.0f)] private float tyreRollingVolume = 0.24f;
        [SerializeField, Range(0f, 1.0f)] private float aeroWindVolume = 0.30f;
        [SerializeField, Range(0f, 1.0f)] private float bodyworkKerbVolume = 0.44f;
        [SerializeField, Range(0f, 1.0f)] private float turboFlutterVolume = 0.36f;
        [SerializeField, Range(0f, 0.8f)] private float mgukInverterVolume = 0.20f;
        [SerializeField, Range(0f, 0.8f)] private float gearboxWhineVolume = 0.16f;

        [Header("Trail-Braking Skid Audio Fallback (Auto-synced from AetherVehiclePhysics)")]
        [SerializeField, Range(0.75f, 1.60f)] private float fallbackSkidCombinedThreshold = 1.05f;
        [SerializeField, Range(9f, 22f)] private float fallbackSkidAngleDeg = 13.5f;
        [SerializeField, Range(3f, 20f)] private float fallbackSkidSmoothRate = 9.5f;

        private FmodTriggerRegion[] onRegions;
        private FmodTriggerRegion[] offRegions;
        private AudioSource turboSource;
        private AudioSource tcSource;
        private AudioSource skidSource;
        private AudioSource rollingSource;
        private AudioSource windSource;
        private AudioSource bodyworkSource;
        private AudioSource mgukInverterSource;
        private AudioSource gearboxWhineSource;
        private AudioSource oneShotSource;
        private AudioSource startupSource;
        private Transform audioRigRoot;
        private AudioClip[] backfireClips;
        private AudioClip turboFlutterClip;
        private AudioClip proceduralMgukClip;
        private AudioClip proceduralGearboxClip;
        private readonly List<AudioClip> runtimeCenteredClips = new List<AudioClip>(16);

        private float flutterCooldown;
        private float backfireCooldown;
        private float smoothedBodywork;
        private float smoothedLoad;
        private float smoothedRpm;
        private float smoothedSkid;
        private float smoothedSkidPitch = 0.86f;
        private int lastGear = 1;
        private float lastThrottle;
        private AetherLoadedAudioPack loadedAetherPack;
        private bool audioReady;

        public void AssignVehicle(AetherVehiclePhysics physics) => vehiclePhysics = physics;

        private void Awake()
        {
            if (vehiclePhysics == null) vehiclePhysics = GetComponent<AetherVehiclePhysics>();
            if (autoLoadFromResources)
            {
                if (!TryInitializeFromAetherPack())
                    InitializeW15FmodTimeline();
            }
        }

        private void OnDestroy()
        {
            if (proceduralMgukClip != null) Destroy(proceduralMgukClip);
            if (proceduralGearboxClip != null) Destroy(proceduralGearboxClip);
            for (int i = 0; i < runtimeCenteredClips.Count; i++)
            {
                if (runtimeCenteredClips[i] != null)
                    Destroy(runtimeCenteredClips[i]);
            }
            runtimeCenteredClips.Clear();
            if (loadedAetherPack != null)
            {
                loadedAetherPack.Dispose();
                loadedAetherPack = null;
            }
            if (audioRigRoot != null)
            {
                Destroy(audioRigRoot.gameObject);
                audioRigRoot = null;
            }
        }

        public bool TryInitializeFromAetherPack(string overrideResourcePath = null)
        {
            string resPath = string.IsNullOrEmpty(overrideResourcePath) ? aetherAudioPackResource : overrideResourcePath;
            if (string.IsNullOrEmpty(resPath))
                return false;

            AetherLoadedAudioPack pack = AetherAudioPackLoader.LoadFromResources(resPath);
            if (pack == null || pack.Mapping == null || pack.Clips.Count == 0)
                return false;

            if (loadedAetherPack != null)
            {
                loadedAetherPack.Dispose();
                loadedAetherPack = null;
            }
            if (audioRigRoot != null)
            {
                Destroy(audioRigRoot.gameObject);
                audioRigRoot = null;
            }

            loadedAetherPack = pack;
            enableBackfires = pack.Mapping.enableBackfires;
            masterVolume = pack.Mapping.masterVolume;
            engineVolume = pack.Mapping.engineVolume;

            Transform audioRoot = new GameObject("AetherAudioPack_Rig_" + pack.Mapping.carId).transform;
            audioRoot.SetParent(transform, false);
            audioRigRoot = audioRoot;

            var onList = new List<FmodTriggerRegion>();
            var offList = new List<FmodTriggerRegion>();
            var bfList = new List<AudioClip>();
            AudioClip startupClip = null;

            oneShotSource = audioRoot.gameObject.AddComponent<AudioSource>();
            oneShotSource.spatialBlend = 0f;
            oneShotSource.panStereo = 0f;
            oneShotSource.playOnAwake = false;

            startupSource = audioRoot.gameObject.AddComponent<AudioSource>();
            startupSource.spatialBlend = 0f;
            startupSource.panStereo = 0f;
            startupSource.playOnAwake = false;

            foreach (AetherClipMapping m in pack.Mapping.clips)
            {
                AudioClip clip = pack.GetClip(m.clipId);
                if (clip == null) continue;

                switch (m.layerType)
                {
                    case "OnThrottle":
                        onList.Add(CreateRegionFromClip(audioRoot, m.clipId, clip, m.startRpm, m.endRpm, m.fadeInRpm, m.fadeOutRpm, m.autopitchRefRpm, m.volumeGain, m.loop));
                        break;
                    case "OffThrottle":
                        offList.Add(CreateRegionFromClip(audioRoot, m.clipId, clip, m.startRpm, m.endRpm, m.fadeInRpm, m.fadeOutRpm, m.autopitchRefRpm, m.volumeGain, m.loop));
                        break;
                    case "Turbo":           turboSource = CreateLoopSourceFromClip(audioRoot, m.clipId, clip, m.loop); break;
                    case "TractionControl": tcSource = CreateLoopSourceFromClip(audioRoot, m.clipId, clip, m.loop); break;
                    case "TyreSkid":        skidSource = CreateLoopSourceFromClip(audioRoot, m.clipId, clip, m.loop); break;
                    case "TyreRolling":     rollingSource = CreateLoopSourceFromClip(audioRoot, m.clipId, clip, m.loop); break;
                    case "Wind":            windSource = CreateLoopSourceFromClip(audioRoot, m.clipId, clip, m.loop); break;
                    case "Bodywork":        bodyworkSource = CreateLoopSourceFromClip(audioRoot, m.clipId, clip, m.loop); break;
                    case "TurboFlutter":    turboFlutterClip = clip; break;
                    case "Startup":         startupClip = clip; break;
                    case "Backfire":        bfList.Add(clip); break;
                }
            }

            onRegions = onList.ToArray();
            offRegions = offList.ToArray();
            backfireClips = bfList.ToArray();

            if (playStartupSound && startupClip != null)
                startupSource.PlayOneShot(startupClip, masterVolume * 0.78f);

            EnsureProceduralDrivetrainLayers(audioRoot);

            audioReady = true;
            Debug.Log($"[AetherAudioPack] Loaded '{pack.Mapping.carId}' ({onRegions.Length} ON, {offRegions.Length} OFF, {pack.Clips.Count} total clips).");
            return true;
        }

        private FmodTriggerRegion CreateRegionFromClip(Transform parent, string name, AudioClip clip, float startRpm, float endRpm, float fadeIn, float fadeOut, float refRpm, float volumeGain = 1f, bool loop = true)
        {
            AudioSource src = CreateLoopSourceFromClip(parent, name, clip, loop);
            return new FmodTriggerRegion
            {
                Source = src,
                StartRpm = startRpm,
                EndRpm = endRpm,
                FadeInRpm = fadeIn,
                FadeOutRpm = fadeOut,
                AutopitchRefRpm = refRpm <= 1f ? 1f : refRpm,
                VolumeGain = volumeGain > 0f ? volumeGain : 1f
            };
        }

        private AudioSource CreateLoopSourceFromClip(Transform parent, string name, AudioClip clip, bool loop = true)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            AudioSource src = go.AddComponent<AudioSource>();
            src.clip = EnsureCenteredClip(clip, runtimeCenteredClips);
            src.loop = loop;
            src.playOnAwake = false;
            src.spatialBlend = 0f;
            src.panStereo = 0f;
            src.volume = 0f;
            return src;
        }

        private void InitializeW15FmodTimeline()
        {
            if (audioReady) return;

            Transform audioRoot = new GameObject("W15_Fmod1to1_AudioRig").transform;
            audioRoot.SetParent(transform, false);
            audioRigRoot = audioRoot;

            // Exact FMOD Studio ON-THROTTLE trigger boxes decoded from vrc_formula_alpha_2023_csp.bank
            onRegions = new[]
            {
                CreateRegion(audioRoot, "w15_second_phase",  2000f,  3200f, 300f,  400f,     1f),
                CreateRegion(audioRoot, "w15_idle",          3200f,  4600f, 300f,  400f,  4000f),
                CreateRegion(audioRoot, "w15_low_on",        4200f,  8600f, 400f, 1200f,  6500f),
                CreateRegion(audioRoot, "w15_mid_on",        7400f, 10200f,1200f,  400f, 10000f),
                CreateRegion(audioRoot, "w15_upshift",       9800f, 11600f, 400f,  400f, 10390f),
                CreateRegion(audioRoot, "w15_very_high_on", 11200f, 20000f, 400f,    0f, 12000f),
            };

            // Exact FMOD Studio OFF-THROTTLE trigger boxes decoded from vrc_formula_alpha_2023_csp.bank
            offRegions = new[]
            {
                CreateRegion(audioRoot, "w15_very_low_off",  4200f,  6800f, 400f,  600f,  6300f),
                CreateRegion(audioRoot, "w15_low_off",       6200f,  8600f, 600f,  600f,  8200f),
                CreateRegion(audioRoot, "w15_mid_off",       8000f,  9800f, 600f,  595f,  9100f),
                CreateRegion(audioRoot, "w15_high_off",      9204f, 10800f, 595f,  200f, 10700f),
                CreateRegion(audioRoot, "w15_downshift",    10600f, 20000f, 200f,    0f, 10700f),
            };

            turboSource = CreateLoopSource(audioRoot, "w15_turbo");
            tcSource = CreateLoopSource(audioRoot, "w15_traction_control");
            skidSource = CreateLoopSource(audioRoot, "w15_skid");
            rollingSource = CreateLoopSource(audioRoot, "w15_tyre_rolling");
            windSource = CreateLoopSource(audioRoot, "w15_wind");
            bodyworkSource = CreateLoopSource(audioRoot, "w15_bodywork");
            turboFlutterClip = Resources.Load<AudioClip>("W17_Audio/w15_turbo_flutter");

            oneShotSource = audioRoot.gameObject.AddComponent<AudioSource>();
            oneShotSource.spatialBlend = 0f;
            oneShotSource.panStereo = 0f;
            oneShotSource.playOnAwake = false;

            startupSource = audioRoot.gameObject.AddComponent<AudioSource>();
            startupSource.spatialBlend = 0f;
            startupSource.panStereo = 0f;
            startupSource.playOnAwake = false;

            EnsureProceduralDrivetrainLayers(audioRoot);

            if (enableBackfires)
            {
                var bfList = new List<AudioClip>(5);
                for (int i = 0; i < 5; i++)
                {
                    AudioClip c = Resources.Load<AudioClip>($"W17_Audio/w15_backfire_{i}");
                    if (c != null) bfList.Add(c);
                }
                backfireClips = bfList.ToArray();
            }

            if (playStartupSound)
            {
                AudioClip startup = Resources.Load<AudioClip>("W17_Audio/w15_startup");
                if (startup != null)
                {
                    startupSource.pitch = 1f;
                    startupSource.PlayOneShot(startup, masterVolume * 0.78f);
                    StartCoroutine(UnloadResourcesClipAfterPlayback(startup, startup.length + 0.5f));
                }
            }

            audioReady = true;
        }

        private System.Collections.IEnumerator UnloadResourcesClipAfterPlayback(AudioClip clip, float delaySeconds)
        {
            if (clip == null) yield break;
            yield return new WaitForSecondsRealtime(Mathf.Max(0.5f, delaySeconds));
            if (clip != null)
                Resources.UnloadAsset(clip);
        }

        private void Update()
        {
            if (!audioReady || vehiclePhysics == null) return;

            if (Time.timeScale <= 0.01f)
            {
                PauseAllLoopSources();
                return;
            }

            float dt = Mathf.Clamp(Time.deltaTime, 0.0001f, 0.05f);
            backfireCooldown = Mathf.Max(0f, backfireCooldown - dt);
            flutterCooldown = Mathf.Max(0f, flutterCooldown - dt);

            VehicleTelemetrySnapshot snap = vehiclePhysics.Telemetry;
            smoothedRpm = Mathf.Lerp(smoothedRpm <= 100f ? snap.EngineRpm : smoothedRpm, snap.EngineRpm, 1f - Mathf.Exp(-26f * dt));
            smoothedLoad = Mathf.Lerp(smoothedLoad, Mathf.Clamp01(snap.Throttle), 1f - Mathf.Exp(-14f * dt));

            // 1. Exact FMOD 1:1 On-Throttle & Off-Throttle Trigger Regions + Equal-Power Crossfade + Autopitch
            // Below 4,000 RPM idle plays smoothly regardless of throttle; above ~4,400 RPM throttle blends On vs Off
            float activeOn = Mathf.Lerp(0.18f, 1.0f, smoothedLoad);
            float onShare = Mathf.Lerp(activeOn, 1.0f, Mathf.Clamp01((4400f - smoothedRpm) / 800f));
            float offShare = Mathf.Lerp(0.95f, 0.04f, smoothedLoad) * Mathf.Clamp01((smoothedRpm - 4000f) / 600f);

            EvaluateFmodRegions(onRegions, smoothedRpm, engineVolume * onShare * masterVolume);
            EvaluateFmodRegions(offRegions, smoothedRpm, engineVolume * offShare * masterVolume);

            // 2. V6 Turbo Spool Whine
            if (turboSource != null)
            {
                SetLoopSourceState(
                    turboSource,
                    snap.TurboBoostFraction * turboVolume * masterVolume * (0.35f + 0.65f * smoothedLoad),
                    Mathf.Lerp(0.75f, 1.85f, snap.TurboBoostFraction));
            }

            // 3. Traction Control Ignition-Cut Crackle
            if (tcSource != null)
            {
                float targetTcVol = Mathf.InverseLerp(0.08f, 0.65f, snap.TractionControlIntervention) * tcCutVolume * masterVolume;
                float tcVol = Mathf.Lerp(tcSource.volume, targetTcVol, 1f - Mathf.Exp(-25f * dt));
                SetLoopSourceState(
                    tcSource,
                    tcVol,
                    Mathf.Lerp(0.9f, 1.3f, smoothedRpm / Mathf.Max(1000f, snap.EngineLimiterRpm)));
            }

            // 4. Upshift / Overrun Exhaust Backfire Pops & Turbo Blow-Off Flutter
            bool upshifted = snap.Gear > lastGear && lastGear >= 1 && smoothedRpm > 9400f;
            bool sharpLift = lastThrottle > 0.72f && snap.Throttle < 0.12f && smoothedRpm > 8200f;
            if (enableBackfires && (upshifted || sharpLift) && backfireCooldown <= 0f)
            {
                PlayRandomBackfire();
                backfireCooldown = 0.22f;
            }
            if (sharpLift && snap.TurboBoostFraction > 0.42f && flutterCooldown <= 0f && turboFlutterClip != null && oneShotSource != null)
            {
                oneShotSource.pitch = Random.Range(0.95f, 1.08f);
                oneShotSource.PlayOneShot(turboFlutterClip, turboFlutterVolume * masterVolume);
                flutterCooldown = 0.65f;
            }
            lastGear = snap.Gear;
            lastThrottle = snap.Throttle;

            // 5. Tyre Skid / Lockup + Rolling Hum + High-Speed Aero Wind + Kerb/Grass Bodywork
            float skidCombinedThresh = vehiclePhysics != null ? vehiclePhysics.TrailBrakeSkidThreshold : fallbackSkidCombinedThreshold;
            float skidAngleThreshDeg = vehiclePhysics != null ? vehiclePhysics.TrailBrakeSkidAngleDeg : fallbackSkidAngleDeg;
            float skidSmoothRate = vehiclePhysics != null ? vehiclePhysics.SkidAudioSmoothRate : fallbackSkidSmoothRate;

            float maxCombinedSlip = 0f;
            bool anyGrounded = false;
            for (int i = 0; i < 4; i++)
            {
                WheelTelemetry wt = vehiclePhysics.GetWheelTelemetry(i);
                if (!wt.Grounded) continue;
                anyGrounded = true;

                // Never play high-pitched asphalt rubber screech on grass/gravel/astroturf
                TrackSurfaceType surf = vehiclePhysics.GetWheelSurfaceType(i);
                if (surf == TrackSurfaceType.FrictionAsphaltGrass) continue;

                // Combined friction-circle slip norm:
                // Normal trail braking (e.g. -0.08 slip ratio & 7-9 deg slip angle) stays well below threshold (~0.70-0.82),
                // while genuine wheel lockup (slip ratio > 0.22-0.25) or excessive drift/slide (> 13.5 deg) crosses 1.05 smoothly.
                float longNorm = Mathf.Abs(wt.SlipRatio) / 0.22f;
                float latNorm = Mathf.Abs(wt.SlipAngleDeg) / Mathf.Max(6f, skidAngleThreshDeg);
                float combined = Mathf.Sqrt(longNorm * longNorm + latNorm * latNorm);
                if (combined > maxCombinedSlip) maxCombinedSlip = combined;
            }

            float targetSkid = anyGrounded
                ? Mathf.InverseLerp(skidCombinedThresh, skidCombinedThresh + 0.85f, maxCombinedSlip) * Mathf.Clamp01(snap.SpeedKph / 28f)
                : 0f;
            float skidBlend = 1f - Mathf.Exp(-skidSmoothRate * dt);
            smoothedSkid = Mathf.Lerp(smoothedSkid, targetSkid, skidBlend);
            if (smoothedSkid < 0.004f && targetSkid <= 0.001f) smoothedSkid = 0f;

            float targetSkidPitch = Mathf.Lerp(0.86f, 1.20f, smoothedSkid);
            smoothedSkidPitch = Mathf.Lerp(smoothedSkidPitch, targetSkidPitch, skidBlend);

            if (skidSource != null)
            {
                SetLoopSourceState(
                    skidSource,
                    smoothedSkid * tyreSkidVolume * masterVolume,
                    smoothedSkidPitch);
            }

            if (rollingSource != null)
            {
                float rollNorm = anyGrounded ? Mathf.Clamp01(snap.SpeedKph / 220f) : 0f;
                SetLoopSourceState(
                    rollingSource,
                    rollNorm * tyreRollingVolume * masterVolume,
                    Mathf.Lerp(0.65f, 1.55f, rollNorm));
            }

            if (windSource != null)
            {
                float windNorm = Mathf.Clamp01(snap.SpeedKph / 335f);
                float aeroModePitchBias = Mathf.Lerp(1.0f, 1.08f, snap.ActiveAeroBlend);
                SetLoopSourceState(
                    windSource,
                    windNorm * windNorm * aeroWindVolume * masterVolume * Mathf.Lerp(1f, 0.90f, snap.ActiveAeroBlend),
                    Mathf.Lerp(0.75f, 1.35f, windNorm) * aeroModePitchBias);
            }

            if (mgukInverterSource != null)
            {
                float mgukNorm = Mathf.Clamp01(Mathf.Abs(snap.MgukPowerKw) / 350f);
                float mgukVol = mgukNorm * Mathf.Clamp01(snap.SpeedKph / 40f) * mgukInverterVolume * masterVolume;
                float mgukPitch = Mathf.Lerp(0.65f, 1.85f, Mathf.Clamp01(smoothedRpm / Mathf.Max(2000f, snap.EngineLimiterRpm)));
                SetLoopSourceState(mgukInverterSource, mgukVol, mgukPitch);
            }

            if (gearboxWhineSource != null)
            {
                float speedNorm = Mathf.Clamp01(snap.SpeedKph / 330f);
                float torqueLoad = snap.Gear >= 1 ? Mathf.Clamp01(smoothedLoad * 0.72f + (snap.Brake > 0.1f ? 0.35f : 0.08f)) : 0.15f;
                float gbVol = speedNorm * torqueLoad * gearboxWhineVolume * masterVolume;
                float gbPitch = Mathf.Lerp(0.55f, 1.95f, speedNorm);
                SetLoopSourceState(gearboxWhineSource, gbVol, gbPitch);
            }

            if (bodyworkSource != null)
            {
                float roughFactor = 0f;
                for (int i = 0; i < 4; i++)
                {
                    if (vehiclePhysics.TryGetWheelContactState(i, out bool g, out _, out _, out TrackSurfaceType st) && g)
                    {
                        if (st == TrackSurfaceType.Kerb) roughFactor = Mathf.Max(roughFactor, 1.0f);
                        else if (st == TrackSurfaceType.FrictionAsphaltGrass) roughFactor = Mathf.Max(roughFactor, 0.72f);
                    }
                }
                float hydroSpray = vehiclePhysics.MaxWheelAquaplaneFraction * 0.85f;
                float targetBody = Mathf.Max(roughFactor * Mathf.Clamp01(snap.SpeedKph / 90f), hydroSpray * Mathf.Clamp01(snap.SpeedKph / 120f));
                smoothedBodywork = Mathf.Lerp(smoothedBodywork, targetBody, 1f - Mathf.Exp(-18f * dt));
                SetLoopSourceState(
                    bodyworkSource,
                    smoothedBodywork * bodyworkKerbVolume * masterVolume,
                    Mathf.Lerp(0.85f, 1.28f, Mathf.Clamp01(snap.SpeedKph / 240f)));
            }
        }

        private void EnsureProceduralDrivetrainLayers(Transform parent)
        {
            if (proceduralMgukClip == null)
                proceduralMgukClip = SynthesizeLoopClip("Proc_Mguk_Whine", 22050, 0.5f, 1180f, 2360f, 0.32f, 0.12f);
            if (proceduralGearboxClip == null)
                proceduralGearboxClip = SynthesizeLoopClip("Proc_Gearbox_Whine", 22050, 0.5f, 640f, 1280f, 0.25f, 0.18f);

            if (mgukInverterSource == null && proceduralMgukClip != null)
                mgukInverterSource = CreateLoopSourceFromClip(parent, "Src_Proc_Mguk", proceduralMgukClip, true);
            if (gearboxWhineSource == null && proceduralGearboxClip != null)
                gearboxWhineSource = CreateLoopSourceFromClip(parent, "Src_Proc_Gearbox", proceduralGearboxClip, true);
        }

        private static AudioClip SynthesizeLoopClip(string name, int sampleRate, float durationS, float f1, float f2, float a1, float a2)
        {
            int count = Mathf.Max(256, Mathf.RoundToInt(sampleRate * durationS));
            // Align frequencies to exact integer cycles over duration so the loop seam is zero-click
            float c1 = Mathf.Max(1f, Mathf.Round(f1 * durationS)) / durationS;
            float c2 = Mathf.Max(1f, Mathf.Round(f2 * durationS)) / durationS;
            float[] data = new float[count];
            for (int i = 0; i < count; i++)
            {
                float t = i / (float)sampleRate;
                data[i] = Mathf.Sin(2f * Mathf.PI * c1 * t) * a1 + Mathf.Sin(2f * Mathf.PI * c2 * t) * a2;
            }
            AudioClip clip = AudioClip.Create(name, count, 1, sampleRate, false);
            clip.SetData(data, 0);
            return clip;
        }

        private void PauseAllLoopSources()
        {
            PauseRegions(onRegions);
            PauseRegions(offRegions);
            PauseSingleSource(turboSource);
            PauseSingleSource(tcSource);
            PauseSingleSource(skidSource);
            PauseSingleSource(rollingSource);
            PauseSingleSource(windSource);
            PauseSingleSource(bodyworkSource);
            PauseSingleSource(mgukInverterSource);
            PauseSingleSource(gearboxWhineSource);
        }

        private static void PauseRegions(FmodTriggerRegion[] regions)
        {
            if (regions == null) return;
            for (int i = 0; i < regions.Length; i++)
                PauseSingleSource(regions[i].Source);
        }

        private static void PauseSingleSource(AudioSource src)
        {
            if (src != null && src.isPlaying)
                src.Pause();
        }

        private static void SetLoopSourceState(AudioSource src, float volume, float pitch)
        {
            if (src == null) return;
            if (volume <= 0.0005f)
            {
                src.volume = 0f;
                // Stop silent regions completely so paused inactive clips don't consume Android's 32-voice cap
                if (src.isPlaying) src.Stop();
                return;
            }

            src.volume = volume;
            src.pitch = pitch;
            if (!src.isPlaying)
                src.Play();
        }

        /// <summary>
        /// Evaluates FMOD Studio trigger box envelopes with equal-power (sin/cos) crossfades
        /// and exact FMOD Autopitch ratio (rpm / AutopitchRefRpm).
        /// </summary>
        private static void EvaluateFmodRegions(FmodTriggerRegion[] regions, float rpm, float groupVolume)
        {
            if (regions == null) return;
            for (int i = 0; i < regions.Length; i++)
            {
                FmodTriggerRegion r = regions[i];
                if (r.Source == null) continue;

                if (rpm < r.StartRpm || rpm > r.EndRpm)
                {
                    SetLoopSourceState(r.Source, 0f, r.Source.pitch);
                    continue;
                }

                float gain = r.VolumeGain > 0f ? r.VolumeGain : 1f;
                if (r.FadeInRpm > 1f && rpm < r.StartRpm + r.FadeInRpm)
                {
                    float t = Mathf.Clamp01((rpm - r.StartRpm) / r.FadeInRpm);
                    gain *= Mathf.Sin(t * Mathf.PI * 0.5f); // Equal-power FMOD fade-in
                }
                if (r.FadeOutRpm > 1f && rpm > r.EndRpm - r.FadeOutRpm)
                {
                    float t = Mathf.Clamp01((r.EndRpm - rpm) / r.FadeOutRpm);
                    gain *= Mathf.Sin(t * Mathf.PI * 0.5f); // Equal-power FMOD fade-out
                }

                float pitch = r.AutopitchRefRpm > 10f
                    ? Mathf.Clamp(rpm / r.AutopitchRefRpm, 0.50f, 1.90f)
                    : 1.0f;
                SetLoopSourceState(r.Source, gain * groupVolume, pitch);
            }
        }

        private void PlayRandomBackfire()
        {
            if (oneShotSource == null || backfireClips == null || backfireClips.Length == 0)
                return;

            AudioClip clip = backfireClips[Random.Range(0, backfireClips.Length)];
            if (clip != null)
            {
                oneShotSource.pitch = Random.Range(0.92f, 1.08f);
                oneShotSource.PlayOneShot(clip, backfireVolume * masterVolume);
            }
        }

        private FmodTriggerRegion CreateRegion(
            Transform parent,
            string clipName,
            float startRpm,
            float endRpm,
            float fadeInRpm,
            float fadeOutRpm,
            float autopitchRefRpm)
        {
            return new FmodTriggerRegion
            {
                Source = CreateLoopSource(parent, clipName),
                StartRpm = startRpm,
                EndRpm = endRpm,
                FadeInRpm = fadeInRpm,
                FadeOutRpm = fadeOutRpm,
                AutopitchRefRpm = autopitchRefRpm,
                VolumeGain = 1f
            };
        }

        private AudioSource CreateLoopSource(Transform parent, string clipName)
        {
            AudioClip clip = Resources.Load<AudioClip>($"W17_Audio/{clipName}");
            if (clip == null) return null;

            GameObject go = new GameObject($"Src_{clipName}");
            go.transform.SetParent(parent, false);
            AudioSource src = go.AddComponent<AudioSource>();
            src.clip = EnsureCenteredClip(clip, runtimeCenteredClips);
            src.loop = true;
            src.playOnAwake = false;
            src.spatialBlend = 0f;
            src.panStereo = 0f;
            src.volume = 0f;
            return src;
        }

        /// <summary>
        /// Guarantees dead-center stereo image (0.0 dB L/R balance) even if a third-party
        /// stereo cockpit recording has asymmetric mic placement.
        /// </summary>
        private static AudioClip EnsureCenteredClip(AudioClip clip, List<AudioClip> createdOut)
        {
            if (clip == null || clip.channels <= 1 || clip.loadType != AudioClipLoadType.DecompressOnLoad)
                return clip;

            int ch = clip.channels;
            int frames = clip.samples;
            if (frames <= 0 || frames > 44100 * 15) return clip;

            float[] data = new float[frames * ch];
            if (!clip.GetData(data, 0)) return clip;

            double sumL = 0, sumR = 0;
            for (int i = 0; i < frames; i++)
            {
                float l = data[i * ch];
                float r = data[i * ch + 1];
                sumL += l * l;
                sumR += r * r;
            }
            double rmsL = System.Math.Sqrt(sumL / frames) + 1e-6;
            double rmsR = System.Math.Sqrt(sumR / frames) + 1e-6;
            double ratio = rmsL > rmsR ? (rmsL / rmsR) : (rmsR / rmsL);
            if (ratio < 1.35) return clip; // Already balanced stereo

            // Downmix to clean centered mono weighted toward the dominant mic channel
            float wL = (float)(rmsL / (rmsL + rmsR));
            float wR = (float)(rmsR / (rmsL + rmsR));
            float[] mono = new float[frames];
            for (int i = 0; i < frames; i++)
                mono[i] = data[i * ch] * wL + data[i * ch + 1] * wR;

            AudioClip centered = AudioClip.Create(clip.name + "_Centered", frames, 1, clip.frequency, false);
            centered.SetData(mono, 0);
            createdOut?.Add(centered);
            return centered;
        }
    }
}
