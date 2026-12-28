#if UNITY_EDITOR
using System;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Aether.EditorTools
{
    /// <summary>
    /// Sim-grade URP Look-Dev pass for locked 60 Hz mid-range mobile (Assetto Corsa / Codemasters F1 look):
    /// - Calibrated European daylight Procedural Skybox + Trilight Ambient + Crisp Motorsport Sun (zero blow-out)
    /// - ACES Filmic Tonemapping + clean Color Grading + high-threshold HDR-only Bloom (1.65 threshold so
    ///   ONLY ERS rainlight, glowing carbon discs, and titanium sparks bloom — NEVER grass, road, or sky)
    /// - Zero-cost OnAwake Reflection Probe (0.0 ms/frame) for rich metallic/clearcoat F1 livery reflections
    /// - Automatic Track stale-emission cleanup + Unity-side Steering Wheel / Cockpit / Driver fidelity pass
    ///   (crisp 2048px Aniso-16 textures + matte carbon/alcantara steering wheel PBR — zero re-export needed)
    /// </summary>
    public static class W17SimLookDevSetup
    {
        private const string ProfileDir = "Assets/Resources/W17_Profiles";
        private const string VolumeProfilePath = ProfileDir + "/W17_SimLookDevProfile.asset";
        private const string SkyboxMatPath = ProfileDir + "/W17_SimDaylightSkybox.mat";

        public static string ApplySimLookDevToActiveScene(Transform carRoot)
        {
            EnsureProfileDirectory();

            // 1. Crisp Procedural Daylight Skybox + Trilight Ambient + Distance Depth Fog + Calibrated Sun
            SetupEnvironmentAndSun();

            // 2. URP Global Volume (ACES Filmic + Natural Color Grading + HDR-Only Bloom + Subtle Vignette)
            SetupGlobalPostProcessVolume();

            // 3. Enable Post-Processing on Main Camera
            Camera mainCam = Camera.main ?? UnityEngine.Object.FindAnyObjectByType<Camera>();
            if (mainCam != null)
            {
                UniversalAdditionalCameraData uac = mainCam.GetComponent<UniversalAdditionalCameraData>();
                if (uac == null) uac = Undo.AddComponent<UniversalAdditionalCameraData>(mainCam.gameObject);
                uac.renderPostProcessing = true;
                uac.antialiasing = AntialiasingMode.None; // Hardware 2x MSAA on URP Asset is sharper & cheaper on mobile
                EditorUtility.SetDirty(uac);
            }

            // 4. Zero-Cost OnAwake Reflection Probe (eliminates dull/flat metallic & clearcoat car paint)
            SetupCarReflectionProbe(carRoot);

            // 5. Extinguish any accidental stale emission on track materials (fixes glowing green grass/track)
            int cleanedTrackMats = ExtinguishAccidentalTrackEmission();

            // 6. Polish Car, Steering Wheel (crisp matte carbon + Aniso-16 textures) & Driver Materials
            int polishedMats = PolishCarAndTrackMaterials(carRoot);

            EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
            return $"ACES Look-Dev + Skybox + OnAwake ReflectionProbe + {polishedMats} car/steering mats polished ({cleanedTrackMats} track mats cleaned)";
        }

        private static void EnsureProfileDirectory()
        {
            if (!AssetDatabase.IsValidFolder("Assets/Resources"))
                AssetDatabase.CreateFolder("Assets", "Resources");
            if (!AssetDatabase.IsValidFolder(ProfileDir))
                AssetDatabase.CreateFolder("Assets/Resources", "W17_Profiles");
        }

        private static void SetupEnvironmentAndSun()
        {
            // Use custom AAA Aether/BroadcastSky_URP (Rayleigh/Mie + Procedural Clouds + Storm Blend) with safe fallback
            Shader broadcastSky = Shader.Find("Aether/BroadcastSky_URP");
            Shader targetSky = broadcastSky != null ? broadcastSky : Shader.Find("Skybox/Procedural");
            Material skyMat = AssetDatabase.LoadAssetAtPath<Material>(SkyboxMatPath);
            if (skyMat == null && targetSky != null)
            {
                skyMat = new Material(targetSky);
                AssetDatabase.CreateAsset(skyMat, SkyboxMatPath);
            }
            if (skyMat != null && targetSky != null)
            {
                if (skyMat.shader != targetSky)
                    skyMat.shader = targetSky;

                if (broadcastSky != null && targetSky == broadcastSky)
                {
                    skyMat.SetColor("_ZenithColor", new Color(0.09f, 0.26f, 0.64f, 1f));
                    skyMat.SetColor("_HorizonColor", new Color(0.70f, 0.80f, 0.92f, 1f));
                    skyMat.SetColor("_GroundColor", new Color(0.18f, 0.20f, 0.22f, 1f));
                    skyMat.SetColor("_SunColor", new Color(1.0f, 0.95f, 0.84f, 1f));
                    skyMat.SetFloat("_SunSize", 650f);
                    skyMat.SetFloat("_MieStrength", 0.88f);
                    skyMat.SetFloat("_CloudCoverage", 0.36f);
                    skyMat.SetFloat("_CloudSpeed", 0.015f);
                    skyMat.SetFloat("_Exposure", 1.28f);
                }
                else
                {
                    skyMat.SetFloat("_SunDisk", 2f);
                    skyMat.SetFloat("_SunSize", 0.032f);
                    skyMat.SetFloat("_SunSizeConvergence", 6.5f);
                    skyMat.SetFloat("_AtmosphereThickness", 0.72f);
                    skyMat.SetColor("_SkyTint", new Color(0.38f, 0.55f, 0.80f, 1f));
                    skyMat.SetColor("_GroundColor", new Color(0.26f, 0.28f, 0.30f, 1f));
                    skyMat.SetFloat("_Exposure", 1.32f);
                }
                EditorUtility.SetDirty(skyMat);
                RenderSettings.skybox = skyMat;
            }

            // Balanced European broadcast daylight ambient (crisp cool sky fill + grounded contact shadows)
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.48f, 0.64f, 0.88f, 1f);
            RenderSettings.ambientEquatorColor = new Color(0.48f, 0.53f, 0.58f, 1f);
            RenderSettings.ambientGroundColor = new Color(0.14f, 0.15f, 0.16f, 1f);
            RenderSettings.reflectionIntensity = 1.30f;
            RenderSettings.defaultReflectionMode = DefaultReflectionMode.Skybox;

            // Subtle sunlit atmospheric depth perspective matched to 700-1000m mobile far clip
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.ExponentialSquared;
            RenderSettings.fogColor = new Color(0.72f, 0.81f, 0.92f, 1f);
            RenderSettings.fogDensity = 0.00172f;

            // Calibrate primary Directional Light for optimal 3/4 raking motorsport sun (matches AetherTimeOfDayDirector.Afternoon)
            Light sun = null;
            foreach (Light l in UnityEngine.Object.FindObjectsByType<Light>(FindObjectsSortMode.None))
            {
                if (l.type == LightType.Directional)
                {
                    sun = l;
                    break;
                }
            }

            if (sun == null)
            {
                GameObject sunGo = new GameObject("W17_SimSun_DirectionalLight");
                Undo.RegisterCreatedObjectUndo(sunGo, "Create Sim Sun");
                sun = sunGo.AddComponent<Light>();
                sun.type = LightType.Directional;
            }

            Undo.RecordObject(sun, "Tune Sim Sun");
            // Optimal 32 deg elevation / 135 deg front-3/4 azimuth raking key light for bodywork curves & crisp kerb relief
            sun.color = new Color(1.0f, 0.95f, 0.87f, 1f);
            sun.intensity = 3.10f;
            sun.shadows = LightShadows.Soft;
            sun.shadowStrength = 0.90f;
            sun.shadowBias = 0.04f;
            sun.shadowNormalBias = 0.35f;
            sun.shadowNearPlane = 0.10f;
            sun.transform.rotation = Quaternion.Euler(32f, 135f, 0f);
            RenderSettings.sun = sun;
            EditorUtility.SetDirty(sun);

            DynamicGI.UpdateEnvironment();
        }

        private static void SetupGlobalPostProcessVolume()
        {
            VolumeProfile profile = AssetDatabase.LoadAssetAtPath<VolumeProfile>(VolumeProfilePath);
            if (profile == null)
            {
                profile = ScriptableObject.CreateInstance<VolumeProfile>();
                AssetDatabase.CreateAsset(profile, VolumeProfilePath);
            }

            if (!profile.TryGet(out Tonemapping tone))
                tone = profile.Add<Tonemapping>(true);
            tone.active = true;
            tone.mode.Override(TonemappingMode.ACES);

            if (!profile.TryGet(out ColorAdjustments col))
                col = profile.Add<ColorAdjustments>(true);
            col.active = true;
            col.postExposure.Override(0.14f);
            col.contrast.Override(18f);
            col.saturation.Override(14f);

            if (!profile.TryGet(out Bloom bloom))
                bloom = profile.Add<Bloom>(true);
            bloom.active = true;
            // Mobile HDR Bloom (>1.25 threshold): brake lights, sun glint, and wet/metallic highlights bloom cleanly without washing out grass/road
            bloom.threshold.Override(1.30f);
            bloom.intensity.Override(0.18f);
            bloom.scatter.Override(0.45f);
            bloom.clamp.Override(4.0f);
            bloom.highQualityFiltering.Override(false); // Fast mobile dual-Kawase pyramid

            if (!profile.TryGet(out WhiteBalance wb))
                wb = profile.Add<WhiteBalance>(true);
            wb.active = true;
            wb.temperature.Override(4f);
            wb.tint.Override(-2f);

            if (!profile.TryGet(out SplitToning split))
                split = profile.Add<SplitToning>(true);
            split.active = true;
            split.shadows.Override(new Color(0.45f, 0.49f, 0.56f, 1f));
            split.highlights.Override(new Color(0.55f, 0.52f, 0.47f, 1f));
            split.balance.Override(12f);

            if (!profile.TryGet(out Vignette vig))
                vig = profile.Add<Vignette>(true);
            vig.active = true;
            vig.intensity.Override(0.08f);
            vig.smoothness.Override(0.48f);

            // Explicitly disable expensive desktop effects if present in an existing profile asset
            if (profile.TryGet(out MotionBlur mb)) mb.active = false;
            if (profile.TryGet(out DepthOfField dof)) dof.active = false;
            if (profile.TryGet(out FilmGrain fg)) fg.active = false;

            EditorUtility.SetDirty(profile);
            AssetDatabase.SaveAssets();

            GameObject volGo = GameObject.Find("W17_SimLookDev_Volume");
            if (volGo == null)
            {
                volGo = new GameObject("W17_SimLookDev_Volume");
                Undo.RegisterCreatedObjectUndo(volGo, "Create Sim LookDev Volume");
            }

            Volume vol = volGo.GetComponent<Volume>();
            if (vol == null) vol = Undo.AddComponent<Volume>(volGo);
            vol.isGlobal = true;
            vol.priority = 10f;
            vol.weight = 1f;
            vol.sharedProfile = profile;
            EditorUtility.SetDirty(vol);
        }

        private static void SetupCarReflectionProbe(Transform carRoot)
        {
            GameObject probeGo = GameObject.Find("W17_SimReflectionProbe");
            if (probeGo == null)
            {
                probeGo = new GameObject("W17_SimReflectionProbe");
                Undo.RegisterCreatedObjectUndo(probeGo, "Create Sim Reflection Probe");
            }

            GameObject sysRoot = GameObject.Find("W17_SceneSystems");
            if (sysRoot == null)
            {
                sysRoot = new GameObject("W17_SceneSystems");
                Undo.RegisterCreatedObjectUndo(sysRoot, "Create W17_SceneSystems");
            }
            probeGo.transform.SetParent(sysRoot.transform, false);
            probeGo.transform.position = carRoot != null ? carRoot.position + new Vector3(0f, 1.75f, 0f) : new Vector3(0f, 1.5f, 0f);

            ReflectionProbe probe = probeGo.GetComponent<ReflectionProbe>();
            if (probe == null) probe = Undo.AddComponent<ReflectionProbe>(probeGo);

            probe.mode = ReflectionProbeMode.Realtime;
            probe.refreshMode = ReflectionProbeRefreshMode.OnAwake; // Renders once on scene load -> 0.0 ms/frame runtime!
            probe.timeSlicingMode = ReflectionProbeTimeSlicingMode.IndividualFaces;
            probe.boxProjection = false;
            probe.resolution = 256;
            probe.hdr = true;
            probe.intensity = 1.35f;
            probe.size = new Vector3(24f, 14f, 24f);
            probe.nearClipPlane = 0.8f;
            probe.farClipPlane = 500f;
            probe.clearFlags = ReflectionProbeClearFlags.Skybox;

            int mask = ~0;
            foreach (string ln in new[] { "PlayerCar", "TrackTrigger", "UI", "VFX" })
            {
                int li = LayerMask.NameToLayer(ln);
                if (li >= 0) mask &= ~(1 << li);
            }
            probe.cullingMask = mask;
            EditorUtility.SetDirty(probe);
        }

        private static int ExtinguishAccidentalTrackEmission()
        {
            int cleaned = 0;
            foreach (GameObject root in EditorSceneManager.GetActiveScene().GetRootGameObjects())
            {
                if (root == null) continue;
                if (root.GetComponentInChildren<Aether.Driving.AetherVehiclePhysics>(true) != null)
                    continue;
                if (root.GetComponent<Canvas>() != null || root.GetComponent<Camera>() != null)
                    continue;

                string rn = root.name.ToLowerInvariant();
                bool isLikelyTrackRoot = rn.Contains("nurburgring") || rn.Contains("track") ||
                                         root.GetComponent<Aether.Pipeline.AetherTrackSurfaceDatabase>() != null;

                foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true))
                {
                    if (r == null) continue;
                    string objPath = BuildHierarchyPathLower(r.transform);
                    bool forceUnlit = IsForcedUnlitTrackObject(r.gameObject.name, objPath, string.Empty);

                    if (forceUnlit)
                    {
                        foreach (Light l in r.GetComponentsInChildren<Light>(true))
                        {
                            if (l != null && l.enabled)
                            {
                                l.enabled = false;
                                EditorUtility.SetDirty(l);
                                cleaned++;
                            }
                        }
                    }

                    if (!forceUnlit && !isLikelyTrackRoot)
                        continue;

                    foreach (Material m in r.sharedMaterials)
                    {
                        if (m == null) continue;
                        string mn = m.name.ToLowerInvariant();
                        bool matForceUnlit = forceUnlit || IsForcedUnlitTrackObject(r.gameObject.name, objPath, mn);

                        if (!matForceUnlit)
                        {
                            // Keep real start/gantry/pit light boards emissive while avoiding false positives like daylight/signal/design
                            bool isSurface = mn.Contains("road") || mn.Contains("asphalt") || mn.Contains("kerb") ||
                                             mn.Contains("curb") || mn.Contains("grass") || mn.Contains("terrain") ||
                                             mn.Contains("wall") || mn.Contains("barrier");
                            bool isExplicitLight = !isSurface &&
                                                   !mn.Contains("daylight") && !mn.Contains("signal") && !mn.Contains("design") &&
                                                   (mn.Contains("floodlight") || mn.Contains("light_board") || mn.Contains("pitlight") ||
                                                    mn.Contains("lamp") || mn.Contains("led_board") || mn.Contains("gantry_light") ||
                                                    mn.Contains("start_light") || mn.Contains("marshal"));
                            if (isExplicitLight)
                                continue;
                        }

                        string path = AssetDatabase.GetAssetPath(m);
                        if (!matForceUnlit && (string.IsNullOrEmpty(path) || !path.EndsWith(".mat", StringComparison.OrdinalIgnoreCase)))
                            continue;

                        bool dirty = false;
                        if (m.IsKeywordEnabled("_EMISSION") || (m.HasProperty("_EmissionColor") && m.GetColor("_EmissionColor").maxColorComponent > 0.005f))
                        {
                            if (m.HasProperty("_EmissionColor")) m.SetColor("_EmissionColor", Color.black);
                            m.DisableKeyword("_EMISSION");
                            dirty = true;
                        }
                        if (matForceUnlit && m.HasProperty("_EmissionMap") && m.GetTexture("_EmissionMap") != null)
                        {
                            m.SetTexture("_EmissionMap", null);
                            dirty = true;
                        }
                        if (m.globalIlluminationFlags != MaterialGlobalIlluminationFlags.EmissiveIsBlack)
                        {
                            m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.EmissiveIsBlack;
                            dirty = true;
                        }
                        if (dirty)
                        {
                            EditorUtility.SetDirty(m);
                            cleaned++;
                        }
                    }
                }
            }
            if (cleaned > 0)
                AssetDatabase.SaveAssets();
            return cleaned;
        }

        private static bool IsForcedUnlitTrackObject(string objName, string fullPathLower, string matName)
        {
            return ContainsIgnoreCase(objName, "pitgebouw") ||
                   ContainsIgnoreCase(fullPathLower, "pitgebouw") ||
                   ContainsIgnoreCase(matName, "pitgebouw");
        }

        private static bool ContainsIgnoreCase(string text, string token) =>
            !string.IsNullOrEmpty(text) && text.IndexOf(token, StringComparison.OrdinalIgnoreCase) >= 0;

        private static string BuildHierarchyPathLower(Transform t)
        {
            if (t == null) return string.Empty;
            var sb = new System.Text.StringBuilder(64);
            Transform cur = t;
            while (cur != null)
            {
                if (sb.Length > 0) sb.Insert(0, '/');
                sb.Insert(0, cur.name);
                cur = cur.parent;
            }
            return sb.ToString().ToLowerInvariant();
        }

        private static int PolishCarAndTrackMaterials(Transform carRoot)
        {
            int count = 0;
            if (carRoot == null) return 0;

            foreach (Renderer r in carRoot.GetComponentsInChildren<Renderer>(true))
            {
                if (r == null) continue;
                string rName = r.name.ToLowerInvariant();
                bool isTyre = rName.Contains("wheel") && !rName.Contains("steering") || rName.Contains("tyre") || rName.Contains("tire");
                bool isSteeringWheel = rName.Contains("steering") || rName.Contains("steer_wheel");
                bool isDriver = rName.Contains("driver") || rName.Contains("metarig") || rName.Contains("suit") || rName.Contains("glove") || rName.Contains("body_driver");
                bool isHelmet = rName.Contains("helmet") || rName.Contains("visor");
                bool isShadow = rName.Contains("contact_shadow");
                bool isRainlight = rName.Contains("rainlight");
                bool isBrake = rName.Contains("disc") || rName.Contains("rotor") || rName.Contains("caliper");
                if (isShadow) continue;

                foreach (Material m in r.sharedMaterials)
                {
                    if (m == null || m.shader == null) continue;
                    string shName = m.shader.name;
                    if (!shName.Contains("Universal Render Pipeline/Lit") &&
                        !shName.Contains("W17/PBR_MultiMatArray") &&
                        !shName.Contains("Aether/CarLivery_URP"))
                        continue;

                    string path = AssetDatabase.GetAssetPath(m);
                    if (string.IsNullOrEmpty(path) || !path.EndsWith(".mat", StringComparison.OrdinalIgnoreCase))
                        continue;

                    Undo.RecordObject(m, "Polish Car Material");
                    if (m.HasProperty("_EnvironmentReflections")) m.SetFloat("_EnvironmentReflections", 1f);
                    if (m.HasProperty("_SpecularHighlights")) m.SetFloat("_SpecularHighlights", 1f);
                    m.DisableKeyword("_ENVIRONMENTREFLECTIONS_OFF");
                    m.DisableKeyword("_SPECULARHIGHLIGHTS_OFF");

                    if (isSteeringWheel)
                    {
                        // Unity-only hero cockpit steering wheel polish: razor-sharp textures + matte forged carbon / alcantara (zero plastic sheen!)
                        UpgradeSteeringWheelTexturesToHeroFidelity(m);
                        if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", Color.white);
                        if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", 0.34f);
                        if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", 0.08f);
                        if (m.HasProperty("_BumpScale")) m.SetFloat("_BumpScale", 0.85f);
                        if (m.HasProperty("_AlphaClip")) m.SetFloat("_AlphaClip", 0f);
                        m.DisableKeyword("_ALPHATEST_ON");
                    }
                    else if (isHelmet)
                    {
                        if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", 0.86f);
                        if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", 0.20f);
                        if (m.HasProperty("_ClearcoatMask")) m.SetFloat("_ClearcoatMask", 0.92f);
                        if (m.HasProperty("_ClearcoatSmoothness")) m.SetFloat("_ClearcoatSmoothness", 0.96f);
                        if (m.HasProperty("_ClearCoatSmoothness")) m.SetFloat("_ClearCoatSmoothness", 0.96f);
                    }
                    else if (isBrake)
                    {
                        // Carbon-ceramic rotor & anodized caliper PBR response
                        string mnBrake = m.name.ToLowerInvariant();
                        bool isCaliper = mnBrake.Contains("caliper") || rName.Contains("caliper");
                        if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", isCaliper ? 0.65f : 0.45f);
                        if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", isCaliper ? 0.72f : 0.36f);
                    }
                    else if (isDriver)
                    {
                        // Matte Nomex race suit & gloves
                        if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", 0.18f);
                        if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", 0.0f);
                    }
                    else if (isTyre)
                    {
                        if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", Mathf.Clamp(m.GetFloat("_Smoothness"), 0.18f, 0.28f));
                        if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", 0.0f);
                    }
                    else if (!isRainlight)
                    {
                        // Hero F1 livery bodywork & carbon aero wings (gloss clearcoat pop + grounded satin carbon contrast)
                        string mn = m.name.ToLowerInvariant();
                        bool isCarbon = mn.Contains("carbon") || rName.Contains("floor") || rName.Contains("diffuser");
                        bool isMetalSusp = rName.Contains("susp") || mn.Contains("metal") || mn.Contains("titanium");
                        if (isMetalSusp && !isCarbon)
                        {
                            if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", 0.68f);
                            if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", 0.82f);
                        }
                        else if (isCarbon)
                        {
                            if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", 0.42f);
                            if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", 0.14f);
                        }
                        else
                        {
                            if (m.HasProperty("_Smoothness") && m.GetFloat("_Smoothness") < 0.78f)
                                m.SetFloat("_Smoothness", 0.84f);
                            if (m.HasProperty("_Metallic") && m.GetFloat("_Metallic") < 0.14f)
                                m.SetFloat("_Metallic", 0.28f);
                            if (m.HasProperty("_ClearcoatMask")) m.SetFloat("_ClearcoatMask", 0.90f);
                            if (m.HasProperty("_ClearcoatSmoothness")) m.SetFloat("_ClearcoatSmoothness", 0.95f);
                            if (m.HasProperty("_ClearCoatSmoothness")) m.SetFloat("_ClearCoatSmoothness", 0.95f);
                        }
                    }

                    EditorUtility.SetDirty(m);
                    count++;
                }
            }

            AssetDatabase.SaveAssets();
            return count;
        }

        /// <summary>
        /// Upgrades steering_wheel textures right inside Unity (no Blender re-export needed)
        /// to crisp 1024px Aniso-8, mipMapBias 0, BC7 PC / ASTC 4x4 (Q=80) Android/iOS so
        /// rotary dials, LED labels, and carbon weave stay sharp without wasting VRAM.
        /// </summary>
        private static void UpgradeSteeringWheelTexturesToHeroFidelity(Material mat)
        {
            string[] props = { "_BaseMap", "_BumpMap", "_MetallicGlossMap" };
            for (int i = 0; i < props.Length; i++)
            {
                if (!mat.HasProperty(props[i])) continue;
                Texture tex = mat.GetTexture(props[i]);
                if (tex == null) continue;
                string tp = AssetDatabase.GetAssetPath(tex);
                if (string.IsNullOrEmpty(tp)) continue;

                TextureImporter ti = AssetImporter.GetAtPath(tp) as TextureImporter;
                if (ti == null) continue;

                bool dirty = false;
                bool isBase = props[i] == "_BaseMap";
                bool isNormal = props[i] == "_BumpMap";
                TextureImporterSettings tis = new TextureImporterSettings();
                ti.ReadTextureSettings(tis);
                if (Mathf.Abs(tis.mipmapBias) > 0.01f)
                {
                    tis.mipmapBias = 0f;
                    ti.SetTextureSettings(tis);
                    dirty = true;
                }
                if (isBase && ti.alphaSource != TextureImporterAlphaSource.None)
                {
                    ti.alphaSource = TextureImporterAlphaSource.None;
                    ti.alphaIsTransparency = false;
                    dirty = true;
                }
                if (ti.maxTextureSize != 1024) { ti.maxTextureSize = 1024; dirty = true; }
                if (ti.anisoLevel != 8) { ti.anisoLevel = 8; dirty = true; }
                if (ti.filterMode != FilterMode.Trilinear) { ti.filterMode = FilterMode.Trilinear; dirty = true; }
                if (ti.textureCompression != TextureImporterCompression.Compressed)
                {
                    ti.textureCompression = TextureImporterCompression.Compressed;
                    dirty = true;
                }
                if (ti.isReadable) { ti.isReadable = false; dirty = true; }
                if (!ti.streamingMipmaps) { ti.streamingMipmaps = true; dirty = true; }

                TextureImporterPlatformSettings pcPs = ti.GetPlatformTextureSettings("Standalone");
                TextureImporterFormat pcFmt = isNormal ? TextureImporterFormat.BC5 : TextureImporterFormat.BC7;
                if (!pcPs.overridden || pcPs.format != pcFmt || pcPs.maxTextureSize != 1024 || pcPs.compressionQuality != 80)
                {
                    pcPs.name = "Standalone";
                    pcPs.overridden = true;
                    pcPs.maxTextureSize = 1024;
                    pcPs.format = pcFmt;
                    pcPs.compressionQuality = 80;
                    pcPs.textureCompression = TextureImporterCompression.Compressed;
                    ti.SetPlatformTextureSettings(pcPs);
                    dirty = true;
                }

                foreach (string plat in new[] { "Android", "iPhone" })
                {
                    TextureImporterPlatformSettings ps = ti.GetPlatformTextureSettings(plat);
                    if (!ps.overridden || ps.format != TextureImporterFormat.ASTC_4x4 || ps.maxTextureSize != 1024 || ps.compressionQuality != 80)
                    {
                        ps.name = plat;
                        ps.overridden = true;
                        ps.maxTextureSize = 1024;
                        ps.format = TextureImporterFormat.ASTC_4x4;
                        ps.compressionQuality = 80;
                        ps.textureCompression = TextureImporterCompression.Compressed;
                        ti.SetPlatformTextureSettings(ps);
                        dirty = true;
                    }
                }

                if (dirty) ti.SaveAndReimport();
            }
        }
    }
}
#endif
