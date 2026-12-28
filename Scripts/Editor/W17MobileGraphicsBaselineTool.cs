#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Aether.EditorTools
{
    /// <summary>
    /// Mobile URP Graphics, Material, Lighting & Post-Processing Baseline Auditor/Enforcer
    /// targeting locked 60 FPS on mid-range mobile devices (2026 Mercedes-AMG W17 + Nürburgring).
    ///
    /// Runs directly against the real local project's ProjectSettings, UniversalRenderPipelineAsset
    /// files, RendererFeatures, VolumeProfiles, Materials (.mat), Cameras, Sun, and ReflectionProbes.
    /// </summary>
    public static class W17MobileGraphicsBaselineTool
    {
        private const string MenuBase = "Tools/Aether/Mobile Graphics Baseline/";

        [MenuItem(MenuBase + "1. Audit Only (Console Report)", false, 10)]
        public static void AuditOnly()
        {
            RunInternal(applyFixes: false);
        }

        [MenuItem(MenuBase + "2. Audit & Enforce Mobile URP Baseline", false, 11)]
        public static void AuditAndEnforce()
        {
            RunInternal(applyFixes: true);
        }

        private static void RunInternal(bool applyFixes)
        {
            var report = new StringBuilder(2048);
            int issues = 0;
            int fixedCount = 0;

            report.AppendLine(applyFixes
                ? "=== Aether Mobile URP Baseline: ENFORCE ==="
                : "=== Aether Mobile URP Baseline: AUDIT ONLY ===");

            AuditColorSpace(applyFixes, report, ref issues, ref fixedCount);
            AuditUrpAssets(applyFixes, report, ref issues, ref fixedCount);
            AuditVolumeProfiles(applyFixes, report, ref issues, ref fixedCount);
            AuditMaterials(applyFixes, report, ref issues, ref fixedCount);
            AuditActiveScene(applyFixes, report, ref issues, ref fixedCount);

            if (applyFixes && fixedCount > 0)
            {
                AssetDatabase.SaveAssets();
                EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
            }

            report.AppendLine($"--- Summary: {issues} issue(s) found, {fixedCount} fixed. ---");
            if (issues > 0 && !applyFixes)
                Debug.LogWarning(report.ToString());
            else
                Debug.Log(report.ToString());

            EditorUtility.DisplayDialog(
                applyFixes ? "Mobile URP Baseline Enforced" : "Mobile URP Baseline Audit",
                $"Issues found: {issues}\nFixed: {fixedCount}\n\nSee Unity Console for exact asset and scene paths.",
                "OK");
        }

        private static void AuditColorSpace(bool applyFixes, StringBuilder report, ref int issues, ref int fixedCount)
        {
            if (PlayerSettings.colorSpace != ColorSpace.Linear)
            {
                issues++;
                report.AppendLine($"[CRITICAL] PlayerSettings.colorSpace is {PlayerSettings.colorSpace} (breaks PBR metallic/car-paint reflections). Expected: Linear.");
                if (applyFixes)
                {
                    PlayerSettings.colorSpace = ColorSpace.Linear;
                    fixedCount++;
                    report.AppendLine("  -> Fixed: Set PlayerSettings.colorSpace = ColorSpace.Linear");
                }
            }
        }

        private static void AuditUrpAssets(bool applyFixes, StringBuilder report, ref int issues, ref int fixedCount)
        {
            string[] guids = AssetDatabase.FindAssets("t:UniversalRenderPipelineAsset");
            if (guids.Length == 0)
            {
                report.AppendLine("[INFO] No UniversalRenderPipelineAsset files found in Assets/.");
                return;
            }

            for (int i = 0; i < guids.Length; i++)
            {
                string path = AssetDatabase.GUIDToAssetPath(guids[i]);
                UniversalRenderPipelineAsset urp = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(path);
                if (urp == null) continue;

                string low = urp.name.ToLowerInvariant();
                bool isLow = low.Contains("low") || low.Contains("battery") || low.Contains("performant");
                bool isUltra = low.Contains("ultra") || low.Contains("flagship");
                bool isHigh = isUltra || low.Contains("high");

                bool targetHdr = isHigh;
                int targetMsaa = isHigh ? 4 : 2;
                int targetCascades = isHigh ? 2 : 1;
                float targetShadowDist = isUltra ? 80f : (isHigh ? 70f : (isLow ? 45f : 55f));
                int targetShadowRes = isLow ? 1024 : 2048;

                SerializedObject so = new SerializedObject(urp);
                bool dirty = false;

                CheckAndSetBool(so, "m_UseSRPBatcher", true, path, "SRP Batcher", applyFixes, report, ref issues, ref fixedCount, ref dirty);
                CheckAndSetBool(so, "m_SupportsHDR", targetHdr, path, $"Tiered HDR ({targetHdr})", applyFixes, report, ref issues, ref fixedCount, ref dirty);
                CheckAndSetInt(so, "m_MSAA", targetMsaa, path, $"MSAA ({targetMsaa}x)", applyFixes, report, ref issues, ref fixedCount, ref dirty);
                CheckAndSetInt(so, "m_ShadowCascadeCount", targetCascades, path, $"Shadow Cascades ({targetCascades})", applyFixes, report, ref issues, ref fixedCount, ref dirty);
                CheckAndSetFloat(so, "m_ShadowDistance", targetShadowDist, 1f, path, $"Shadow Distance ({targetShadowDist:0}m)", applyFixes, report, ref issues, ref fixedCount, ref dirty);
                CheckAndSetInt(so, "m_MainLightShadowmapResolution", targetShadowRes, path, $"Shadow Resolution ({targetShadowRes})", applyFixes, report, ref issues, ref fixedCount, ref dirty);
                CheckAndSetBool(so, "m_RequireDepthTexture", false, path, "Depth Texture copy OFF", applyFixes, report, ref issues, ref fixedCount, ref dirty);
                CheckAndSetBool(so, "m_RequireOpaqueTexture", false, path, "Opaque Texture copy OFF", applyFixes, report, ref issues, ref fixedCount, ref dirty);

                // Audit renderer data features (disable expensive SSAO on mobile)
                SerializedProperty rendererList = so.FindProperty("m_RendererDataList");
                if (rendererList != null && rendererList.isArray)
                {
                    for (int r = 0; r < rendererList.arraySize; r++)
                    {
                        UnityEngine.Object rObj = rendererList.GetArrayElementAtIndex(r).objectReferenceValue;
                        if (rObj == null) continue;
                        SerializedObject rSo = new SerializedObject(rObj);
                        SerializedProperty feats = rSo.FindProperty("m_RendererFeatures");
                        bool rDirty = false;
                        if (feats != null && feats.isArray)
                        {
                            for (int f = 0; f < feats.arraySize; f++)
                            {
                                ScriptableRendererFeature feat = feats.GetArrayElementAtIndex(f).objectReferenceValue as ScriptableRendererFeature;
                                if (feat == null) continue;
                                string fType = feat.GetType().Name;
                                if ((fType.IndexOf("AmbientOcclusion", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                     fType.IndexOf("ScreenSpace", StringComparison.OrdinalIgnoreCase) >= 0) &&
                                    feat.isActive)
                                {
                                    issues++;
                                    report.AppendLine($"[HIGH] {AssetDatabase.GetAssetPath(rObj)}: Heavy renderer feature '{fType}' is active on mobile.");
                                    if (applyFixes)
                                    {
                                        feat.SetActive(false);
                                        EditorUtility.SetDirty(feat);
                                        rDirty = true;
                                        fixedCount++;
                                        report.AppendLine($"  -> Fixed: Disabled '{fType}'");
                                    }
                                }
                            }
                        }
                        if (rDirty)
                        {
                            rSo.ApplyModifiedPropertiesWithoutUndo();
                            EditorUtility.SetDirty(rObj);
                        }
                    }
                }

                if (dirty)
                {
                    so.ApplyModifiedPropertiesWithoutUndo();
                    EditorUtility.SetDirty(urp);
                }
            }
        }

        private static void AuditVolumeProfiles(bool applyFixes, StringBuilder report, ref int issues, ref int fixedCount)
        {
            string[] guids = AssetDatabase.FindAssets("t:VolumeProfile");
            for (int i = 0; i < guids.Length; i++)
            {
                string path = AssetDatabase.GUIDToAssetPath(guids[i]);
                VolumeProfile profile = AssetDatabase.LoadAssetAtPath<VolumeProfile>(path);
                if (profile == null) continue;
                bool dirty = false;

                if (profile.TryGet(out MotionBlur mb) && mb.active)
                {
                    issues++;
                    report.AppendLine($"[HIGH] {path}: MotionBlur active (mobile GPU cost).");
                    if (applyFixes) { mb.active = false; dirty = true; fixedCount++; }
                }
                if (profile.TryGet(out DepthOfField dof) && dof.active)
                {
                    issues++;
                    report.AppendLine($"[HIGH] {path}: DepthOfField active (mobile GPU cost).");
                    if (applyFixes) { dof.active = false; dirty = true; fixedCount++; }
                }
                if (profile.TryGet(out FilmGrain fg) && fg.active)
                {
                    issues++;
                    report.AppendLine($"[MEDIUM] {path}: FilmGrain active (unnecessary mobile fill-rate).");
                    if (applyFixes) { fg.active = false; dirty = true; fixedCount++; }
                }

                if (!profile.TryGet(out Tonemapping tone))
                {
                    issues++;
                    report.AppendLine($"[MEDIUM] {path}: Missing ACES Tonemapping override.");
                    if (applyFixes)
                    {
                        tone = profile.Add<Tonemapping>(true);
                        tone.active = true;
                        tone.mode.Override(TonemappingMode.ACES);
                        dirty = true;
                        fixedCount++;
                    }
                }
                else if (!tone.active || tone.mode.value != TonemappingMode.ACES)
                {
                    issues++;
                    report.AppendLine($"[MEDIUM] {path}: Tonemapping is not ACES Filmic.");
                    if (applyFixes)
                    {
                        tone.active = true;
                        tone.mode.Override(TonemappingMode.ACES);
                        dirty = true;
                        fixedCount++;
                    }
                }

                if (!profile.TryGet(out Bloom bloom))
                {
                    issues++;
                    report.AppendLine($"[MEDIUM] {path}: Missing subtle mobile Bloom (threshold 1.30).");
                    if (applyFixes)
                    {
                        bloom = profile.Add<Bloom>(true);
                        bloom.active = true;
                        bloom.threshold.Override(1.30f);
                        bloom.intensity.Override(0.18f);
                        bloom.scatter.Override(0.45f);
                        bloom.clamp.Override(4.0f);
                        bloom.highQualityFiltering.Override(false);
                        dirty = true;
                        fixedCount++;
                    }
                }
                else if (bloom.threshold.value < 1.25f || bloom.highQualityFiltering.value)
                {
                    issues++;
                    report.AppendLine($"[MEDIUM] {path}: Bloom threshold ({bloom.threshold.value:F2}) too low or highQualityFiltering enabled.");
                    if (applyFixes)
                    {
                        bloom.threshold.Override(Mathf.Max(bloom.threshold.value, 1.30f));
                        bloom.intensity.Override(Mathf.Min(bloom.intensity.value, 0.22f));
                        bloom.scatter.Override(0.45f);
                        bloom.highQualityFiltering.Override(false);
                        dirty = true;
                        fixedCount++;
                    }
                }

                if (dirty) EditorUtility.SetDirty(profile);
            }
        }

        private static void AuditMaterials(bool applyFixes, StringBuilder report, ref int issues, ref int fixedCount)
        {
            Shader urpLit = Shader.Find("Universal Render Pipeline/Lit");
            Shader urpSimple = Shader.Find("Universal Render Pipeline/Simple Lit");
            if (urpLit == null)
            {
                report.AppendLine("[CRITICAL] Shader 'Universal Render Pipeline/Lit' not found.");
                return;
            }

            string[] guids = AssetDatabase.FindAssets("t:Material");
            for (int i = 0; i < guids.Length; i++)
            {
                string path = AssetDatabase.GUIDToAssetPath(guids[i]);
                if (string.IsNullOrEmpty(path) ||
                    path.Contains("/Resources/CMRT/") ||
                    path.Contains("/Resources/W17_UI/") ||
                    path.Contains("/Resources/W17_Huds/"))
                    continue;

                Material mat = AssetDatabase.LoadAssetAtPath<Material>(path);
                if (mat == null || mat.shader == null) continue;

                string shName = mat.shader.name;
                string mn = mat.name.ToLowerInvariant();
                string pl = path.ToLowerInvariant();
                bool dirty = false;

                // 1. Replace Legacy Built-in Standard shaders with URP/Lit or Simple Lit
                if (shName == "Standard" || shName == "Standard (Specular setup)" || shName == "Legacy Shaders/Diffuse")
                {
                    issues++;
                    bool isDistantProp = mn.Contains("distant") || mn.Contains("background") || mn.Contains("crowd") || mn.Contains("tent") || mn.Contains("billboard");
                    Shader target = (isDistantProp && urpSimple != null) ? urpSimple : urpLit;
                    report.AppendLine($"[HIGH] {path}: Uses legacy Built-in shader '{shName}' (breaks SRP Batcher). Expected: '{target.name}'.");
                    if (applyFixes)
                    {
                        Texture mainTex = mat.HasProperty("_MainTex") ? mat.GetTexture("_MainTex") : null;
                        Vector2 scale = mat.HasProperty("_MainTex") ? mat.GetTextureScale("_MainTex") : Vector2.one;
                        Vector2 offset = mat.HasProperty("_MainTex") ? mat.GetTextureOffset("_MainTex") : Vector2.zero;
                        Color col = mat.HasProperty("_Color") ? mat.GetColor("_Color") : Color.white;
                        Texture bump = mat.HasProperty("_BumpMap") ? mat.GetTexture("_BumpMap") : null;
                        float gloss = mat.HasProperty("_Glossiness") ? mat.GetFloat("_Glossiness") : 0.4f;
                        float metal = mat.HasProperty("_Metallic") ? mat.GetFloat("_Metallic") : 0.0f;

                        mat.shader = target;
                        if (mainTex != null && mat.HasProperty("_BaseMap"))
                        {
                            mat.SetTexture("_BaseMap", mainTex);
                            mat.SetTextureScale("_BaseMap", scale);
                            mat.SetTextureOffset("_BaseMap", offset);
                        }
                        if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", col);
                        if (bump != null && mat.HasProperty("_BumpMap")) mat.SetTexture("_BumpMap", bump);
                        if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", gloss);
                        if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", metal);
                        dirty = true;
                        fixedCount++;
                    }
                }

                // 2. Enable GPU Instancing on repeated track props
                bool isRepeatedProp =
                    mn.Contains("barrier") || mn.Contains("armco") || mn.Contains("kerb") || mn.Contains("curb") ||
                    mn.Contains("tree") || mn.Contains("bush") || mn.Contains("grandstand") || mn.Contains("fence") ||
                    mn.Contains("prop") || mn.Contains("post") || mn.Contains("wall") || mn.Contains("cone");
                if (isRepeatedProp && !mat.enableInstancing)
                {
                    issues++;
                    report.AppendLine($"[MEDIUM] {path}: GPU Instancing disabled on repeated track prop material.");
                    if (applyFixes)
                    {
                        mat.enableInstancing = true;
                        dirty = true;
                        fixedCount++;
                    }
                }

                // 3. PBR range hygiene for W17 car & Nürburgring asphalt
                bool isCarMat = pl.Contains("w17") || pl.Contains("/cars/") || mn.Contains("w17");
                if (isCarMat && (mat.shader.name == "Universal Render Pipeline/Lit" || mat.shader.name == "Aether/CarLivery_URP"))
                {
                    if (mn.Contains("tyre") || mn.Contains("tire") || mn.Contains("rubber"))
                    {
                        dirty |= ClampMatFloat(mat, "_Smoothness", 0.18f, 0.28f, path, applyFixes, report, ref issues, ref fixedCount);
                        dirty |= ClampMatFloat(mat, "_Metallic", 0.0f, 0.0f, path, applyFixes, report, ref issues, ref fixedCount);
                    }
                    else if (mn.Contains("carbon") || mn.Contains("floor") || mn.Contains("diffuser"))
                    {
                        dirty |= ClampMatFloat(mat, "_Smoothness", 0.36f, 0.48f, path, applyFixes, report, ref issues, ref fixedCount);
                        dirty |= ClampMatFloat(mat, "_Metallic", 0.10f, 0.20f, path, applyFixes, report, ref issues, ref fixedCount);
                    }
                    else if (mn.Contains("disc") || mn.Contains("rotor"))
                    {
                        dirty |= ClampMatFloat(mat, "_Smoothness", 0.30f, 0.42f, path, applyFixes, report, ref issues, ref fixedCount);
                        dirty |= ClampMatFloat(mat, "_Metallic", 0.38f, 0.52f, path, applyFixes, report, ref issues, ref fixedCount);
                    }
                    else if (mn.Contains("visor") || mn.Contains("helmet"))
                    {
                        dirty |= ClampMatFloat(mat, "_Smoothness", 0.82f, 0.94f, path, applyFixes, report, ref issues, ref fixedCount);
                    }
                    else if (mn.Contains("susp") || mn.Contains("titanium"))
                    {
                        dirty |= ClampMatFloat(mat, "_Metallic", 0.72f, 0.92f, path, applyFixes, report, ref issues, ref fixedCount);
                        dirty |= ClampMatFloat(mat, "_Smoothness", 0.60f, 0.78f, path, applyFixes, report, ref issues, ref fixedCount);
                    }
                }
                else if ((mn.Contains("asphalt") || mn.Contains("tarmac") || mn.Contains("road")) &&
                         !mn.Contains("barrier") && !mn.Contains("wall") && !mn.Contains("gravel"))
                {
                    dirty |= ClampMatFloat(mat, "_Smoothness", 0.20f, 0.38f, path, applyFixes, report, ref issues, ref fixedCount);
                    dirty |= ClampMatFloat(mat, "_Metallic", 0.0f, 0.0f, path, applyFixes, report, ref issues, ref fixedCount);
                }

                if (dirty) EditorUtility.SetDirty(mat);
            }
        }

        private static void AuditActiveScene(bool applyFixes, StringBuilder report, ref int issues, ref int fixedCount)
        {
            Camera cam = Camera.main ?? UnityEngine.Object.FindAnyObjectByType<Camera>();
            if (cam != null)
            {
                if (cam.nearClipPlane < 0.10f || cam.nearClipPlane > 0.30f)
                {
                    issues++;
                    report.AppendLine($"[MEDIUM] Scene Camera '{cam.name}': nearClipPlane={cam.nearClipPlane:F3} (expected 0.10-0.30).");
                    if (applyFixes) { Undo.RecordObject(cam, "Tune Camera Near"); cam.nearClipPlane = 0.20f; EditorUtility.SetDirty(cam); fixedCount++; }
                }
                if (cam.farClipPlane < 600f || cam.farClipPlane > 1000f)
                {
                    issues++;
                    report.AppendLine($"[MEDIUM] Scene Camera '{cam.name}': farClipPlane={cam.farClipPlane:F0} (expected 600-1000m).");
                    if (applyFixes) { Undo.RecordObject(cam, "Tune Camera Far"); cam.farClipPlane = 900f; EditorUtility.SetDirty(cam); fixedCount++; }
                }
                UniversalAdditionalCameraData uac = cam.GetComponent<UniversalAdditionalCameraData>();
                if (uac != null && uac.antialiasing != AntialiasingMode.None)
                {
                    issues++;
                    report.AppendLine($"[MEDIUM] Scene Camera '{cam.name}': post-process antialiasing={uac.antialiasing} (prefer None + hardware 2x/4x MSAA on mobile).");
                    if (applyFixes) { Undo.RecordObject(uac, "Disable Camera AA"); uac.antialiasing = AntialiasingMode.None; EditorUtility.SetDirty(uac); fixedCount++; }
                }
            }

            foreach (Light l in UnityEngine.Object.FindObjectsByType<Light>(FindObjectsSortMode.None))
            {
                if (l.type != LightType.Directional) continue;
                if (l.intensity > 4.2f || l.intensity < 0.4f || Mathf.Abs(l.shadowBias - 0.04f) > 0.03f || l.shadowNearPlane < 0.1f)
                {
                    issues++;
                    report.AppendLine($"[MEDIUM] Directional Light '{l.name}': intensity={l.intensity:F2}, shadowBias={l.shadowBias:F3}, shadowNearPlane={l.shadowNearPlane:F2}.");
                    if (applyFixes)
                    {
                        Undo.RecordObject(l, "Tune Directional Sun");
                        l.intensity = Mathf.Clamp(l.intensity, 2.0f, 3.25f);
                        l.shadowBias = 0.04f;
                        l.shadowNormalBias = 0.35f;
                        l.shadowNearPlane = 0.10f;
                        EditorUtility.SetDirty(l);
                        fixedCount++;
                    }
                }
            }

            ReflectionProbe[] probes = UnityEngine.Object.FindObjectsByType<ReflectionProbe>(FindObjectsSortMode.None);
            if (probes.Length == 0)
            {
                issues++;
                report.AppendLine("[HIGH] Active scene has 0 ReflectionProbes (W17 livery/visor will look dull). Run W17SimLookDevSetup.");
            }
            for (int i = 0; i < probes.Length; i++)
            {
                ReflectionProbe p = probes[i];
                if (p.mode == ReflectionProbeMode.Realtime && p.timeSlicingMode == ReflectionProbeTimeSlicingMode.NoTimeSlicing)
                {
                    issues++;
                    report.AppendLine($"[MEDIUM] ReflectionProbe '{p.name}': NoTimeSlicing causes startup hitch; use IndividualFaces.");
                    if (applyFixes)
                    {
                        Undo.RecordObject(p, "Time-Slice Reflection Probe");
                        p.timeSlicingMode = ReflectionProbeTimeSlicingMode.IndividualFaces;
                        p.boxProjection = false;
                        EditorUtility.SetDirty(p);
                        fixedCount++;
                    }
                }
            }
        }

        private static bool ClampMatFloat(Material mat, string prop, float min, float max, string path, bool applyFixes, StringBuilder report, ref int issues, ref int fixedCount)
        {
            if (!mat.HasProperty(prop)) return false;
            float v = mat.GetFloat(prop);
            if (v >= min - 0.005f && v <= max + 0.005f) return false;

            issues++;
            float clamped = Mathf.Clamp(v, min, max);
            report.AppendLine($"[LOW] {path}: {prop}={v:F2} outside recommended [{min:F2}, {max:F2}].");
            if (applyFixes)
            {
                mat.SetFloat(prop, clamped);
                fixedCount++;
                return true;
            }
            return false;
        }

        private static void CheckAndSetBool(SerializedObject so, string propName, bool target, string path, string label, bool applyFixes, StringBuilder report, ref int issues, ref int fixedCount, ref bool dirty)
        {
            SerializedProperty p = so.FindProperty(propName);
            if (p == null || p.propertyType != SerializedPropertyType.Boolean || p.boolValue == target) return;
            issues++;
            report.AppendLine($"[HIGH] {path}: {label} is {p.boolValue}, expected {target}.");
            if (applyFixes) { p.boolValue = target; dirty = true; fixedCount++; }
        }

        private static void CheckAndSetInt(SerializedObject so, string propName, int target, string path, string label, bool applyFixes, StringBuilder report, ref int issues, ref int fixedCount, ref bool dirty)
        {
            SerializedProperty p = so.FindProperty(propName);
            if (p == null || (p.propertyType != SerializedPropertyType.Integer && p.propertyType != SerializedPropertyType.Enum) || p.intValue == target) return;
            issues++;
            report.AppendLine($"[MEDIUM] {path}: {label} is {p.intValue}, expected {target}.");
            if (applyFixes) { p.intValue = target; dirty = true; fixedCount++; }
        }

        private static void CheckAndSetFloat(SerializedObject so, string propName, float target, float tol, string path, string label, bool applyFixes, StringBuilder report, ref int issues, ref int fixedCount, ref bool dirty)
        {
            SerializedProperty p = so.FindProperty(propName);
            if (p == null || p.propertyType != SerializedPropertyType.Float || Mathf.Abs(p.floatValue - target) <= tol) return;
            issues++;
            report.AppendLine($"[MEDIUM] {path}: {label} is {p.floatValue:F1}, expected {target:F1}.");
            if (applyFixes) { p.floatValue = target; dirty = true; fixedCount++; }
        }
    }
}
#endif
