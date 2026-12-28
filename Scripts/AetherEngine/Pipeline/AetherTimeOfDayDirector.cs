using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using Aether.Driving;

namespace Aether.Pipeline
{
    public enum AetherTimeOfDayPreset
    {
        Morning = 0,
        Noon = 1,
        Afternoon = 2,
        Sunset = 3,
        Night = 4
    }

    /// <summary>
    /// Broadcast 5-State Time-of-Day Lighting, Sky Atmosphere & Night Floodlight Director.
    /// Instantly switches between Morning, Noon, Afternoon, Sunset, and Night circuits—driving
    /// sun elevation/azimuth/Kelvin, trilight ambient bounce, distance haze, Aether_BroadcastSky_URP
    /// Rayleigh/Mie uniforms, URP ACES color grading, and automatic Night floodlight groups.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class AetherTimeOfDayDirector : MonoBehaviour
    {
        private static readonly int TodActiveId = Shader.PropertyToID("_AetherTodActive");
        private static readonly int ZenithColorId = Shader.PropertyToID("_AetherTodZenithColor");
        private static readonly int HorizonColorId = Shader.PropertyToID("_AetherTodHorizonColor");
        private static readonly int GroundColorId = Shader.PropertyToID("_AetherTodGroundColor");
        private static readonly int SunHaloColorId = Shader.PropertyToID("_AetherTodSunHaloColor");
        private static readonly int NightFactorId = Shader.PropertyToID("_AetherNightFactor");
        private static readonly int SkyExposureId = Shader.PropertyToID("_AetherTodSkyExposure");

        public static AetherTimeOfDayDirector Instance { get; private set; }

        [Header("Time of Day Preset")]
        [SerializeField] private AetherTimeOfDayPreset activePreset = AetherTimeOfDayPreset.Afternoon;
        [SerializeField] private bool applyOnAwake = true;

        [Header("Scene Rig References (Auto-Resolved if Null)")]
        [SerializeField] private Light sunLight;
        [SerializeField] private Volume globalPostVolume;
        [SerializeField] private GameObject[] nightFloodlightGroups;

        [Header("Automatic AC / CSP Night Lighting (Zero-Config + ext_config.ini)")]
        [SerializeField] private TextAsset cspExtConfigAsset;
        [SerializeField] private bool autoDiscoverTrackFloodlights = true;
        [SerializeField, Range(0, 24)] private int maxMobileDynamicFloodlights = 12;

        private readonly List<Light> spawnedNightLights = new List<Light>(16);
        private readonly List<(Material mat, Color originalEmission, Color nightEmission, bool emissionKeyword)> nightEmissiveMats =
            new List<(Material, Color, Color, bool)>(32);
        private readonly List<Material> suppressedUnlitMaterialInstances = new List<Material>(8);
        private readonly List<(Renderer rend, Material[] origMats)> suppressedUnlitRendererBackups =
            new List<(Renderer, Material[])>(16);
        private GameObject nightRigRoot;
        private bool nightRigScanned;
        private bool forcedUnlitSuppressed;
        private UnityEngine.Rendering.VolumeProfile runtimeVolumeProfileClone;

        public AetherTimeOfDayPreset ActivePreset => activePreset;
        public bool IsNightMode => activePreset == AetherTimeOfDayPreset.Night;

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(this);
                return;
            }
            Instance = this;

            ResolveSceneReferences();
            SuppressForcedUnlitObjectsInScene(suppressedUnlitMaterialInstances, suppressedUnlitRendererBackups);
            forcedUnlitSuppressed = true;
            if (applyOnAwake)
                ApplyPreset(activePreset);
        }

        private void OnDestroy()
        {
            for (int i = 0; i < nightEmissiveMats.Count; i++)
            {
                var entry = nightEmissiveMats[i];
                if (entry.mat == null || !entry.mat.HasProperty("_EmissionColor")) continue;
                entry.mat.SetColor("_EmissionColor", entry.originalEmission);
                if (entry.emissionKeyword) entry.mat.EnableKeyword("_EMISSION");
                else entry.mat.DisableKeyword("_EMISSION");
            }
            for (int i = 0; i < suppressedUnlitRendererBackups.Count; i++)
            {
                var rb = suppressedUnlitRendererBackups[i];
                if (rb.rend != null && rb.origMats != null)
                    rb.rend.sharedMaterials = rb.origMats;
            }
            suppressedUnlitRendererBackups.Clear();
            for (int i = 0; i < suppressedUnlitMaterialInstances.Count; i++)
            {
                if (suppressedUnlitMaterialInstances[i] != null)
                    Destroy(suppressedUnlitMaterialInstances[i]);
            }
            suppressedUnlitMaterialInstances.Clear();
            if (runtimeVolumeProfileClone != null)
            {
                Destroy(runtimeVolumeProfileClone);
                runtimeVolumeProfileClone = null;
            }
            if (nightRigRoot != null)
                Destroy(nightRigRoot);
            if (Instance == this) Instance = null;
        }

        public void CyclePreset()
        {
            int next = ((int)activePreset + 1) % 5;
            ApplyPreset((AetherTimeOfDayPreset)next);
        }

        public void ApplyPreset(AetherTimeOfDayPreset preset)
        {
            activePreset = preset;
            ResolveSceneReferences();

            Vector3 sunEuler;
            Color sunColor;
            float sunIntensity;
            Color skyAmbient, equatorAmbient, groundAmbient;
            Color fogColor;
            float fogDensity;
            Color skyZenith, skyHorizon, skyGround, sunHalo;
            float nightFactor;
            float skyExposure;
            float postExposure;
            float contrast;
            float saturation;

            switch (preset)
            {
                case AetherTimeOfDayPreset.Morning:
                    sunEuler = new Vector3(21f, 68f, 0f);
                    sunColor = new Color(1.00f, 0.91f, 0.80f);
                    sunIntensity = 2.25f;
                    skyAmbient = new Color(0.50f, 0.62f, 0.78f);
                    equatorAmbient = new Color(0.56f, 0.54f, 0.50f);
                    groundAmbient = new Color(0.18f, 0.17f, 0.16f);
                    fogColor = new Color(0.76f, 0.80f, 0.86f);
                    fogDensity = 0.00040f;
                    skyZenith = new Color(0.14f, 0.34f, 0.70f);
                    skyHorizon = new Color(0.84f, 0.82f, 0.80f);
                    skyGround = new Color(0.20f, 0.21f, 0.22f);
                    sunHalo = new Color(1.00f, 0.86f, 0.64f);
                    nightFactor = 0.0f;
                    skyExposure = 1.24f;
                    postExposure = 0.10f;
                    contrast = 12f;
                    saturation = 8f;
                    break;

                case AetherTimeOfDayPreset.Noon:
                    sunEuler = new Vector3(42f, 132f, 0f);
                    sunColor = new Color(1.00f, 0.97f, 0.92f);
                    sunIntensity = 3.25f;
                    skyAmbient = new Color(0.50f, 0.66f, 0.90f);
                    equatorAmbient = new Color(0.50f, 0.55f, 0.60f);
                    groundAmbient = new Color(0.16f, 0.17f, 0.18f);
                    fogColor = new Color(0.72f, 0.82f, 0.93f);
                    fogDensity = 0.00022f;
                    skyZenith = new Color(0.08f, 0.26f, 0.66f);
                    skyHorizon = new Color(0.68f, 0.82f, 0.95f);
                    skyGround = new Color(0.22f, 0.23f, 0.24f);
                    sunHalo = new Color(1.00f, 0.97f, 0.90f);
                    nightFactor = 0.0f;
                    skyExposure = 1.32f;
                    postExposure = 0.12f;
                    contrast = 18f;
                    saturation = 12f;
                    break;

                case AetherTimeOfDayPreset.Sunset:
                    sunEuler = new Vector3(13f, 248f, 0f);
                    sunColor = new Color(1.00f, 0.64f, 0.36f);
                    sunIntensity = 2.10f;
                    skyAmbient = new Color(0.46f, 0.38f, 0.52f);
                    equatorAmbient = new Color(0.68f, 0.44f, 0.34f);
                    groundAmbient = new Color(0.16f, 0.12f, 0.11f);
                    fogColor = new Color(0.76f, 0.50f, 0.38f);
                    fogDensity = 0.00058f;
                    skyZenith = new Color(0.14f, 0.20f, 0.46f);
                    skyHorizon = new Color(0.96f, 0.52f, 0.28f);
                    skyGround = new Color(0.14f, 0.11f, 0.10f);
                    sunHalo = new Color(1.00f, 0.54f, 0.20f);
                    nightFactor = 0.15f;
                    skyExposure = 1.18f;
                    postExposure = 0.05f;
                    contrast = 16f;
                    saturation = 12f;
                    break;

                case AetherTimeOfDayPreset.Night:
                    // Yas Marina / Singapore floodlit Grand Prix atmosphere
                    sunEuler = new Vector3(32f, 210f, 0f);
                    sunColor = new Color(0.68f, 0.78f, 1.00f);
                    sunIntensity = 0.72f;
                    skyAmbient = new Color(0.08f, 0.12f, 0.22f);
                    equatorAmbient = new Color(0.14f, 0.16f, 0.22f);
                    groundAmbient = new Color(0.05f, 0.06f, 0.08f);
                    fogColor = new Color(0.06f, 0.08f, 0.14f);
                    fogDensity = 0.00068f;
                    skyZenith = new Color(0.015f, 0.025f, 0.065f);
                    skyHorizon = new Color(0.08f, 0.11f, 0.18f);
                    skyGround = new Color(0.02f, 0.025f, 0.035f);
                    sunHalo = new Color(0.55f, 0.68f, 0.95f);
                    nightFactor = 1.0f;
                    skyExposure = 1.05f;
                    postExposure = 0.22f;
                    contrast = 18f;
                    saturation = 10f;
                    break;

                case AetherTimeOfDayPreset.Afternoon:
                default:
                    // Optimal broadcast 3/4 raking motorsport sun (matches W17SimLookDevSetup.cs 1:1)
                    sunEuler = new Vector3(32f, 135f, 0f);
                    sunColor = new Color(1.00f, 0.95f, 0.87f);
                    sunIntensity = 3.10f;
                    skyAmbient = new Color(0.48f, 0.64f, 0.88f);
                    equatorAmbient = new Color(0.48f, 0.53f, 0.58f);
                    groundAmbient = new Color(0.14f, 0.15f, 0.16f);
                    fogColor = new Color(0.72f, 0.81f, 0.92f);
                    fogDensity = 0.00024f;
                    skyZenith = new Color(0.09f, 0.26f, 0.64f);
                    skyHorizon = new Color(0.70f, 0.80f, 0.92f);
                    skyGround = new Color(0.18f, 0.20f, 0.22f);
                    sunHalo = new Color(1.00f, 0.95f, 0.84f);
                    nightFactor = 0.0f;
                    skyExposure = 1.28f;
                    postExposure = 0.14f;
                    contrast = 18f;
                    saturation = 14f;
                    break;
            }

            if (sunLight != null)
            {
                sunLight.transform.rotation = Quaternion.Euler(sunEuler);
                sunLight.color = sunColor;
                sunLight.intensity = sunIntensity;
                sunLight.shadows = LightShadows.Soft;
                sunLight.shadowStrength = preset == AetherTimeOfDayPreset.Night ? 0.65f : 0.90f;
                sunLight.shadowBias = 0.04f;
                sunLight.shadowNormalBias = 0.35f;
                sunLight.shadowNearPlane = 0.10f;
                RenderSettings.sun = sunLight;
            }

            Camera mainCam = Camera.main;
            float activeFarClip = mainCam != null ? Mathf.Clamp(mainCam.farClipPlane, 600f, 1000f) : 900f;
            float minHorizonFog = 1.55f / activeFarClip;

            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = skyAmbient;
            RenderSettings.ambientEquatorColor = equatorAmbient;
            RenderSettings.ambientGroundColor = groundAmbient;
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.ExponentialSquared;
            RenderSettings.fogColor = fogColor;
            RenderSettings.fogDensity = Mathf.Max(fogDensity, minHorizonFog);

            // Push live atmospheric uniforms to Aether_BroadcastSky_URP
            Shader.SetGlobalFloat(TodActiveId, 1f);
            Shader.SetGlobalColor(ZenithColorId, skyZenith);
            Shader.SetGlobalColor(HorizonColorId, skyHorizon);
            Shader.SetGlobalColor(GroundColorId, skyGround);
            Shader.SetGlobalColor(SunHaloColorId, sunHalo);
            Shader.SetGlobalFloat(NightFactorId, nightFactor);
            Shader.SetGlobalFloat(SkyExposureId, skyExposure);

            // Keep live air/track/tyre thermal simulation matched to Time-of-Day lighting
            AetherVehiclePhysics vp = FindAnyObjectByType<AetherVehiclePhysics>();
            if (vp != null)
            {
                float todSolar = preset switch
                {
                    AetherTimeOfDayPreset.Morning => 0.48f,
                    AetherTimeOfDayPreset.Noon => 1.00f,
                    AetherTimeOfDayPreset.Sunset => 0.25f,
                    AetherTimeOfDayPreset.Night => 0.00f,
                    _ => 0.78f
                };
                float todAmbOffset = preset switch
                {
                    AetherTimeOfDayPreset.Morning => -3f,
                    AetherTimeOfDayPreset.Noon => 4f,
                    AetherTimeOfDayPreset.Sunset => -4f,
                    AetherTimeOfDayPreset.Night => -7f,
                    _ => 0f
                };
                vp.SetTimeOfDayConditions(todSolar, todAmbOffset);
            }

            // Refresh weather controller's dry lighting baseline & environment reflections after TOD switch
            W17WeatherVisualController wxCtrl = FindAnyObjectByType<W17WeatherVisualController>();
            if (wxCtrl != null) wxCtrl.SyncDryBaselineFromScene();
            DynamicGI.UpdateEnvironment();
            RefreshSceneReflectionProbes();

            if (!forcedUnlitSuppressed)
            {
                SuppressForcedUnlitObjectsInScene(suppressedUnlitMaterialInstances, suppressedUnlitRendererBackups);
                forcedUnlitSuppressed = true;
            }
            if (!nightRigScanned && (autoDiscoverTrackFloodlights || cspExtConfigAsset != null))
                BuildAutomaticNightLightingRig();

            // Toggle circuit night floodlight groups automatically on Sunset/Night
            bool floodlightsOn = preset == AetherTimeOfDayPreset.Night || preset == AetherTimeOfDayPreset.Sunset;
            if (nightFloodlightGroups != null)
            {
                for (int i = 0; i < nightFloodlightGroups.Length; i++)
                {
                    if (nightFloodlightGroups[i] != null)
                        nightFloodlightGroups[i].SetActive(floodlightsOn);
                }
            }

            // Toggle auto-discovered & CSP-parsed floodlights + HDR night emissive lamp materials
            float nightEmissiveBoost = preset == AetherTimeOfDayPreset.Night ? 3.2f : (preset == AetherTimeOfDayPreset.Sunset ? 1.5f : 0f);
            for (int i = 0; i < spawnedNightLights.Count; i++)
            {
                if (spawnedNightLights[i] != null)
                    spawnedNightLights[i].enabled = floodlightsOn;
            }
            for (int i = 0; i < nightEmissiveMats.Count; i++)
            {
                var entry = nightEmissiveMats[i];
                if (entry.mat == null || !entry.mat.HasProperty("_EmissionColor")) continue;
                if (nightEmissiveBoost > 0.01f)
                {
                    entry.mat.EnableKeyword("_EMISSION");
                    entry.mat.SetColor("_EmissionColor", entry.nightEmission * nightEmissiveBoost);
                }
                else
                {
                    entry.mat.SetColor("_EmissionColor", entry.originalEmission);
                    if (entry.emissionKeyword) entry.mat.EnableKeyword("_EMISSION");
                    else entry.mat.DisableKeyword("_EMISSION");
                }
            }

            // Update URP Global Volume color grading via owned runtime clone (never mutates shared VolumeProfile asset)
            if (globalPostVolume != null && globalPostVolume.sharedProfile != null)
            {
                if (runtimeVolumeProfileClone == null)
                {
                    runtimeVolumeProfileClone = Instantiate(globalPostVolume.sharedProfile);
                    runtimeVolumeProfileClone.name = globalPostVolume.sharedProfile.name + "_TodRuntimeClone";
                    globalPostVolume.profile = runtimeVolumeProfileClone;
                }
                if (runtimeVolumeProfileClone.TryGet(out ColorAdjustments adj))
                {
                    adj.postExposure.Override(postExposure);
                    adj.contrast.Override(contrast);
                    adj.saturation.Override(saturation);
                }
            }
        }

        private static readonly string[] AcFloodlightKeywords =
        {
            "flood", "floodlight", "light_tower", "stadium_light", "lamp", "streetlight",
            "lightpole", "pitlight", "gantry_light", "night_light", "bulb", "neon", "led_board", "marshal"
        };

        private void BuildAutomaticNightLightingRig()
        {
            nightRigScanned = true;
            spawnedNightLights.Clear();
            nightEmissiveMats.Clear();

            int lightBudget = maxMobileDynamicFloodlights;
            if (AetherGraphicsControlHub.Instance != null && AetherGraphicsControlHub.Instance.ActiveSettings.ShaderQualityTier == 0)
                lightBudget = 0; // MobileLow uses pure zero-cost HDR emissive bloom for lamps

            AetherCspTrackLightConfig csp = cspExtConfigAsset != null
                ? AetherCspTrackLightConfig.Parse(cspExtConfigAsset.text)
                : null;

            nightRigRoot = new GameObject("Aether_AutoNightFloodlights");
            nightRigRoot.transform.SetParent(transform, false);

            var seenMats = new HashSet<Material>();
            var polePositions = new List<(Vector3 pos, Color col, float range, float spot, Vector3 direction)>(32);

            // 1. Explicit [LIGHT_*] entries from ext_config.ini
            if (csp != null)
            {
                for (int i = 0; i < csp.ExplicitLights.Count; i++)
                {
                    var lr = csp.ExplicitLights[i];
                    polePositions.Add((lr.Position, lr.Color, lr.RangeM, lr.SpotAngleDeg, lr.Direction));
                }
            }

            // 2. Scan scene renderers for CSP [LIGHT_SERIES_*] / [MATERIAL_ADJUSTMENT_*] + AC floodlight naming conventions
            var sharedMatsBuffer = new List<Material>(8);
            Renderer[] allRenderers = FindObjectsByType<Renderer>(FindObjectsSortMode.None);
            for (int i = 0; i < allRenderers.Length; i++)
            {
                Renderer r = allRenderers[i];
                if (r == null || r is ParticleSystemRenderer || r is TrailRenderer) continue;
                if (r.GetComponentInParent<AetherVehiclePhysics>() != null) continue;

                string objName = r.gameObject.name;
                string lowName = objName.ToLowerInvariant();
                string parentName = r.transform.parent != null ? r.transform.parent.name.ToLowerInvariant() : string.Empty;
                if (IsForcedUnlitTrackObject(r.transform, string.Empty)) continue;
                if (lowName.Contains("w17_") || lowName.Contains("mirror") ||
                    parentName.Contains("w17_") || parentName.Contains("mirror") ||
                    lowName.Contains("vehicle") || parentName.Contains("vehicle")) continue;

                sharedMatsBuffer.Clear();
                r.GetSharedMaterials(sharedMatsBuffer);
                bool matchedEmissive = false;
                bool matchedPole = false;
                Color poleColor = new Color(1.0f, 0.94f, 0.84f);
                float poleRange = 45f;
                float poleSpot = 110f;
                Vector3 poleOffset = new Vector3(0f, -0.5f, 0f);
                Vector3 poleDirection = Vector3.down;
                Color configuredEmission = default;
                bool hasConfiguredEmission = false;

                // Check CSP ext_config.ini rules first
                if (csp != null)
                {
                    for (int s = 0; s < csp.LightSeries.Count; s++)
                    {
                        var rule = csp.LightSeries[s];
                        if (AetherCspTrackLightConfig.MatchesAnyWildcard(objName, rule.MeshPatterns) ||
                            AnyMaterialMatches(sharedMatsBuffer, rule.MaterialPatterns))
                        {
                            matchedPole = true;
                            matchedEmissive = true;
                            poleColor = rule.Color;
                            poleRange = rule.RangeM;
                            poleSpot = rule.SpotAngleDeg;
                            poleOffset = rule.Offset;
                            poleDirection = rule.Direction;
                            break;
                        }
                    }

                    for (int e = 0; e < csp.EmissiveRules.Count; e++)
                    {
                        var er = csp.EmissiveRules[e];
                        if (AetherCspTrackLightConfig.MatchesAnyWildcard(objName, er.MeshPatterns) ||
                            AnyMaterialMatches(sharedMatsBuffer, er.MaterialPatterns))
                        {
                            matchedEmissive = true;
                            configuredEmission = er.EmissiveColor;
                            hasConfiguredEmission = true;
                            break;
                        }
                    }
                }

                // Fallback: automatic AC/CSP mesh & material naming convention detection
                if (!matchedEmissive && autoDiscoverTrackFloodlights)
                {
                    for (int k = 0; k < AcFloodlightKeywords.Length; k++)
                    {
                        if (lowName.Contains(AcFloodlightKeywords[k]))
                        {
                            matchedEmissive = true;
                            if (r.bounds.max.y > 4.5f) matchedPole = true;
                            break;
                        }
                    }
                }

                if (matchedEmissive && sharedMatsBuffer.Count > 0)
                {
                    for (int m = 0; m < sharedMatsBuffer.Count; m++)
                    {
                        Material mat = sharedMatsBuffer[m];
                        if (mat == null || !mat.HasProperty("_EmissionColor") || !seenMats.Add(mat)) continue;
                        if (IsForcedUnlitTrackObject(r.transform, mat.name)) continue;
                        Color originalEmission = mat.GetColor("_EmissionColor");
                        Color nightEmission = hasConfiguredEmission && configuredEmission.maxColorComponent > 0.05f
                            ? configuredEmission
                            : (originalEmission.maxColorComponent > 0.05f ? originalEmission : new Color(1f, 0.92f, 0.78f));
                        nightEmissiveMats.Add((mat, originalEmission, nightEmission, mat.IsKeywordEnabled("_EMISSION")));
                    }
                }

                if (matchedPole)
                {
                    Vector3 anchor = new Vector3(r.bounds.center.x, r.bounds.max.y, r.bounds.center.z) + poleOffset;
                    polePositions.Add((anchor, poleColor, poleRange, poleSpot, poleDirection));
                }
            }

            // 3. Spawn evenly spaced mobile-budgeted URP floodlights (no shadows -> ultra-fast on mobile!)
            if (lightBudget > 0 && polePositions.Count > 0)
            {
                int stride = Mathf.Max(1, polePositions.Count / lightBudget);
                for (int i = 0; i < polePositions.Count && spawnedNightLights.Count < lightBudget; i += stride)
                {
                    var p = polePositions[i];
                    GameObject lgo = new GameObject($"Floodlight_{spawnedNightLights.Count:00}");
                    lgo.transform.SetParent(nightRigRoot.transform, false);
                    lgo.transform.position = p.pos;
                    Vector3 direction = p.direction.sqrMagnitude > 1e-6f ? p.direction.normalized : Vector3.down;
                    Vector3 up = Mathf.Abs(Vector3.Dot(direction, Vector3.up)) > 0.98f ? Vector3.forward : Vector3.up;
                    lgo.transform.rotation = Quaternion.LookRotation(direction, up);

                    Light l = lgo.AddComponent<Light>();
                    l.type = LightType.Spot;
                    l.color = p.col;
                    l.intensity = 18f * (csp != null ? csp.LitMultiplier : 1f);
                    l.range = Mathf.Clamp(p.range, 20f, 90f);
                    l.spotAngle = Mathf.Clamp(p.spot, 65f, 140f);
                    l.shadows = LightShadows.None;
                    l.enabled = false;
                    spawnedNightLights.Add(l);
                }
            }
        }

        private static bool AnyMaterialMatches(List<Material> mats, string[] patterns)
        {
            if (mats == null || patterns == null || patterns.Length == 0) return false;
            for (int i = 0; i < mats.Count; i++)
            {
                if (mats[i] != null && AetherCspTrackLightConfig.MatchesAnyWildcard(mats[i].name, patterns))
                    return true;
            }
            return false;
        }

        private static readonly string[] ForcedUnlitTokens = { "pitgebouw" };

        public static bool IsForcedUnlitTrackObject(Transform t, string matName)
        {
            if (!string.IsNullOrEmpty(matName))
            {
                for (int i = 0; i < ForcedUnlitTokens.Length; i++)
                {
                    if (matName.IndexOf(ForcedUnlitTokens[i], System.StringComparison.OrdinalIgnoreCase) >= 0)
                        return true;
                }
            }
            Transform cur = t;
            while (cur != null)
            {
                string n = cur.name;
                if (!string.IsNullOrEmpty(n))
                {
                    for (int i = 0; i < ForcedUnlitTokens.Length; i++)
                    {
                        if (n.IndexOf(ForcedUnlitTokens[i], System.StringComparison.OrdinalIgnoreCase) >= 0)
                            return true;
                    }
                }
                cur = cur.parent;
            }
            return false;
        }

        /// <summary>
        /// Unconditionally disables emission, emissive maps, baked GI emission flags, and any Light
        /// components on forced-unlit track architecture (such as pitgebouw:Layer1) in all times of day.
        /// </summary>
        public static int SuppressForcedUnlitObjectsInScene(
            List<Material> ownedMaterialInstances = null,
            List<(Renderer rend, Material[] origMats)> rendererBackups = null)
        {
            int suppressed = 0;
            var matCache = new Dictionary<Material, Material>();

            Light[] allLights = FindObjectsByType<Light>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            for (int i = 0; i < allLights.Length; i++)
            {
                Light l = allLights[i];
                if (l == null || l.type == LightType.Directional) continue;
                if (IsForcedUnlitTrackObject(l.transform, string.Empty) && l.enabled)
                {
                    l.enabled = false;
                    suppressed++;
                }
            }

            Renderer[] allRenderers = FindObjectsByType<Renderer>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            for (int i = 0; i < allRenderers.Length; i++)
            {
                Renderer r = allRenderers[i];
                if (r == null || r is ParticleSystemRenderer || r is TrailRenderer) continue;
                if (r.GetComponentInParent<AetherVehiclePhysics>() != null) continue;

                bool objMatched = IsForcedUnlitTrackObject(r.transform, string.Empty);
                Material[] mats = r.sharedMaterials;
                if (mats == null || mats.Length == 0) continue;

                Material[] origSnapshot = null;
                bool replacedAny = false;
                for (int m = 0; m < mats.Length; m++)
                {
                    Material src = mats[m];
                    if (src == null) continue;
                    if (!objMatched && !IsForcedUnlitTrackObject(null, src.name)) continue;

                    if (rendererBackups != null && origSnapshot == null)
                        origSnapshot = (Material[])mats.Clone();

                    if (!matCache.TryGetValue(src, out Material clone))
                    {
                        clone = new Material(src) { name = src.name + "_UnlitSuppressed" };
                        if (clone.HasProperty("_EmissionColor")) clone.SetColor("_EmissionColor", Color.black);
                        if (clone.HasProperty("_EmissionMap")) clone.SetTexture("_EmissionMap", null);
                        if (clone.HasProperty("_EmissionStrength")) clone.SetFloat("_EmissionStrength", 0f);
                        if (clone.HasProperty("_EmissiveIntensity")) clone.SetFloat("_EmissiveIntensity", 0f);
                        clone.DisableKeyword("_EMISSION");
                        clone.globalIlluminationFlags = MaterialGlobalIlluminationFlags.EmissiveIsBlack;
                        matCache[src] = clone;
                        ownedMaterialInstances?.Add(clone);
                    }

                    mats[m] = clone;
                    replacedAny = true;
                    suppressed++;
                }

                if (replacedAny)
                {
                    if (rendererBackups != null && origSnapshot != null)
                        rendererBackups.Add((r, origSnapshot));
                    r.sharedMaterials = mats;
                }
            }
            return suppressed;
        }

        private void ResolveSceneReferences()
        {
            if (sunLight == null)
            {
                Light[] lights = FindObjectsByType<Light>(FindObjectsSortMode.None);
                for (int i = 0; i < lights.Length; i++)
                {
                    if (lights[i].type == LightType.Directional)
                    {
                        sunLight = lights[i];
                        break;
                    }
                }
            }

            if (globalPostVolume == null)
            {
                Volume[] vols = FindObjectsByType<Volume>(FindObjectsSortMode.None);
                for (int i = 0; i < vols.Length; i++)
                {
                    if (vols[i].isGlobal)
                    {
                        globalPostVolume = vols[i];
                        break;
                    }
                }
            }
        }

        private static void RefreshSceneReflectionProbes()
        {
            ReflectionProbe[] probes = FindObjectsByType<ReflectionProbe>(FindObjectsSortMode.None);
            for (int i = 0; i < probes.Length; i++)
            {
                ReflectionProbe p = probes[i];
                if (p == null || !p.enabled || p.mode != ReflectionProbeMode.Realtime) continue;
                p.RenderProbe();
            }
        }
    }
}
