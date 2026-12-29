using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using Aether.Pipeline;

namespace Aether.Driving
{
    /// <summary>
    /// Universal Unity 6 URP Real-Time Rear-View Mirror System (car-name-agnostic for AC .kn5 / FBX / W17 / RB22 / GT3).
    /// Fixes all common mobile/URP mirror failure modes:
    /// 1. 3-pass auto-discovery: exact/fuzzy mesh names (MIRROR_L, mirror_left, retrovisor_l), material-name scan
    ///    split by local X (<0 Left, >0 Right), and combined single-mesh mirror support.
    /// 2. Dedicated Resources-loaded Aether_MirrorGlass_URP shader (never stripped on Android IL2CPP builds!).
    /// 3. Direct binding for single-material glass meshes AND multi-material housings, plus flush rear-aperture quad fallback.
    /// 4. Immediate frame-1 render for both mirrors + alternating-frame URP RenderGraph staggering synced with AetherGraphicsControlHub.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class W17RealTimeMirrorsController : MonoBehaviour
    {
        [Header("Mirror Mesh References (Auto-Discovered if Empty)")]
        [SerializeField] private Renderer leftMirrorRenderer;
        [SerializeField] private Renderer rightMirrorRenderer;

        [Header("Mirror Optical Settings")]
        [SerializeField] private bool mirrorsEnabled = true;
        [SerializeField, Range(30f, 80f)] private float mirrorFovDeg = 54f;
        [SerializeField, Range(0f, 25f)] private float outwardYawDeg = 12f;
        [SerializeField, Range(-10f, 10f)] private float pitchOffsetDeg = 1.0f;
        [SerializeField, Min(50f)] private float renderDistanceM = 240f;
        [SerializeField] private bool flipHorizontal = true;
        [SerializeField] private bool flipVertical = false;
        [Tooltip("Automatically builds upright car-local planar [0..1] UVs on dedicated mirror glass meshes (or flips V if vertices are shared) so mirrors are never upside-down, rotated, or cropped.")]
        [SerializeField] private bool autoNormalizeGlassUvs = true;
        [SerializeField] private bool renderFoliageInMirrors = true;
        [SerializeField] private Color mirrorGlassTint = new Color(0.95f, 0.97f, 1.00f, 1f);

        private Camera leftCam;
        private Camera rightCam;
        private RenderTexture leftRt;
        private RenderTexture rightRt;
        private Material leftMat;
        private Material rightMat;
        private Material[] leftOriginalMaterials;
        private Material[] rightOriginalMaterials;
        private MeshFilter leftMeshFilter;
        private MeshFilter rightMeshFilter;
        private Mesh leftOriginalMesh;
        private Mesh rightOriginalMesh;
        private Mesh leftClonedMesh;
        private Mesh rightClonedMesh;
        private GameObject leftGlassQuad;
        private GameObject rightGlassQuad;
        private Renderer leftGlassQuadRenderer;
        private Renderer rightGlassQuadRenderer;

        private int frameCounter;
        private int updateIntervalFrames = 2; // Alternating frames: Left even, Right odd -> 1 lightweight pass/frame
        private int currentWidth = 384;
        private int currentHeight = 192;
        private bool initialized;

        public void AutoWireFromCarHierarchy(Transform carRoot)
        {
            if (carRoot == null) carRoot = transform;

            Renderer[] allRenderers = carRoot.GetComponentsInChildren<Renderer>(true);
            if (allRenderers == null || allRenderers.Length == 0) return;

            var mirrorCandidates = new List<(Renderer rend, Bounds localBounds, int score)>(8);

            for (int i = 0; i < allRenderers.Length; i++)
            {
                Renderer r = allRenderers[i];
                if (r == null || r is ParticleSystemRenderer || r is TrailRenderer) continue;

                string objName = r.gameObject.name.ToLowerInvariant();
                string parentName = r.transform.parent != null ? r.transform.parent.name.ToLowerInvariant() : string.Empty;
                bool nameHasMirror = objName.Contains("mirror") || objName.Contains("retrovisor") || parentName.Contains("mirror");
                bool matHasMirror = HasMirrorMaterial(r);

                if (!nameHasMirror && !matHasMirror) continue;
                if (objName.Contains("w17_mirrorglass")) continue;

                Bounds lb = ComputeLocalBounds(r, carRoot);
                int score = (matHasMirror ? 4 : 0) + (objName.Contains("glass") || objName.Contains("lens") ? 3 : 0) + (nameHasMirror ? 2 : 0);
                mirrorCandidates.Add((r, lb, score));
            }

            // Pick best Left (local X < -0.05) and best Right (local X > 0.05)
            bool leftWasPreset = leftMirrorRenderer != null;
            bool rightWasPreset = rightMirrorRenderer != null;
            int bestLeftScore = -1;
            int bestRightScore = -1;
            Renderer combinedMirrorFallback = null;
            int combinedScore = -1;

            for (int i = 0; i < mirrorCandidates.Count; i++)
            {
                var c = mirrorCandidates[i];
                string n = c.rend.gameObject.name.ToLowerInvariant();
                bool explicitLeft = n.EndsWith("_l") || n.Contains("left") || n.Contains("_l_") || n.EndsWith(".l");
                bool explicitRight = n.EndsWith("_r") || n.Contains("right") || n.Contains("_r_") || n.EndsWith(".r");
                if (explicitLeft && explicitRight) continue;

                // Combined single mesh containing both left and right mirrors
                if (!explicitLeft && !explicitRight && c.localBounds.size.x > 0.65f)
                {
                    if (c.score > combinedScore)
                    {
                        combinedScore = c.score;
                        combinedMirrorFallback = c.rend;
                    }
                    continue;
                }
                if ((leftWasPreset && c.rend == leftMirrorRenderer) ||
                    (rightWasPreset && c.rend == rightMirrorRenderer))
                    continue;

                bool belongsLeft = explicitLeft || (!explicitRight && c.localBounds.center.x < -0.04f);
                bool belongsRight = explicitRight || (!explicitLeft && c.localBounds.center.x > 0.04f);
                if (!leftWasPreset && belongsLeft)
                {
                    if (c.score > bestLeftScore)
                    {
                        bestLeftScore = c.score;
                        leftMirrorRenderer = c.rend;
                    }
                }
                if (!rightWasPreset && belongsRight)
                {
                    if (c.score > bestRightScore)
                    {
                        bestRightScore = c.score;
                        rightMirrorRenderer = c.rend;
                    }
                }
            }

            if (combinedMirrorFallback != null && leftMirrorRenderer == null && rightMirrorRenderer == null)
            {
                leftMirrorRenderer = combinedMirrorFallback;
                rightMirrorRenderer = combinedMirrorFallback;
            }
            else if (combinedMirrorFallback != null && leftMirrorRenderer == combinedMirrorFallback && rightMirrorRenderer == null)
                rightMirrorRenderer = combinedMirrorFallback;
            else if (combinedMirrorFallback != null && rightMirrorRenderer == combinedMirrorFallback && leftMirrorRenderer == null)
                leftMirrorRenderer = combinedMirrorFallback;
        }

        public void ApplyGraphicsTier(W17GraphicsTier tier)
        {
            switch (tier)
            {
                case W17GraphicsTier.Battery60Fps:
                    mirrorsEnabled = false;
                    currentWidth = 256; currentHeight = 128; updateIntervalFrames = 3;
                    break;
                case W17GraphicsTier.BalancedHigh60Fps:
                    mirrorsEnabled = true;
                    currentWidth = 384; currentHeight = 192; updateIntervalFrames = 2;
                    break;
                case W17GraphicsTier.Xiaomi13ProUltra:
                default:
                    mirrorsEnabled = true;
                    currentWidth = 512; currentHeight = 256; updateIntervalFrames = 2;
                    break;
            }

            if (initialized)
                RebuildMirrorTextures();
        }

        public void ApplyControlHubSettings(AetherGraphicsSettings settings)
        {
            if (settings == null) return;
            mirrorsEnabled = settings.HasFeature(AetherGraphicsFeatures.RealTimeMirrors);
            renderDistanceM = Mathf.Clamp(settings.MirrorCullDistanceM, 80f, 600f);

            int targetW = Mathf.Clamp(settings.MirrorResolution, 128, 512);
            int targetH = Mathf.Max(64, targetW / 2);
            int targetInterval = settings.MirrorRefreshHz >= 45 ? 2 : 3;

            bool needsRtRebuild = targetW != currentWidth || targetH != currentHeight;
            currentWidth = targetW;
            currentHeight = targetH;
            updateIntervalFrames = targetInterval;

            if (leftCam != null) leftCam.farClipPlane = renderDistanceM;
            if (rightCam != null) rightCam.farClipPlane = renderDistanceM;

            if (initialized && needsRtRebuild)
                RebuildMirrorTextures();
        }

        private void Start()
        {
            if (leftMirrorRenderer == null || rightMirrorRenderer == null)
                AutoWireFromCarHierarchy(transform);

            if (AetherGraphicsControlHub.Instance != null)
            {
                ApplyControlHubSettings(AetherGraphicsControlHub.Instance.ActiveSettings);
                AetherGraphicsControlHub.Instance.OnSettingsApplied += ApplyControlHubSettings;
            }
            else if (W17GameSessionManager.Instance != null)
            {
                ApplyGraphicsTier(W17GameSessionManager.Instance.selectedGraphicsTier);
            }

            if (leftMirrorRenderer == null && rightMirrorRenderer == null)
            {
                Debug.LogWarning($"[W17RealTimeMirrorsController] No mirror meshes found under '{name}'. Name mirror meshes/materials with 'mirror' or assign Left/Right Mirror Renderer in Inspector.");
                return;
            }

            SetupMirrors();
        }

        private void OnDestroy()
        {
            if (AetherGraphicsControlHub.Instance != null)
                AetherGraphicsControlHub.Instance.OnSettingsApplied -= ApplyControlHubSettings;
            CleanupMirrors();
        }

        private void LateUpdate()
        {
            if (!initialized || !mirrorsEnabled || Time.timeScale <= 0.01f)
            {
                if (leftCam != null) leftCam.enabled = false;
                if (rightCam != null) rightCam.enabled = false;
                return;
            }

            frameCounter++;
            // Render both cameras on frame 1-2 so mirrors are immediately populated (never black!)
            if (frameCounter <= 2)
            {
                if (leftCam != null) leftCam.enabled = true;
                if (rightCam != null) rightCam.enabled = true;
                return;
            }

            // Native Unity 6 URP RenderGraph staggering: enable at most ONE visible mirror camera per frame
            int cycle = Mathf.Max(2, updateIntervalFrames);
            int mod = frameCounter % cycle;
            bool leftVis = (leftGlassQuadRenderer != null && leftGlassQuadRenderer.isVisible) || (leftMirrorRenderer != null && leftMirrorRenderer.isVisible);
            bool rightVis = (rightGlassQuadRenderer != null && rightGlassQuadRenderer.isVisible) || (rightMirrorRenderer != null && rightMirrorRenderer.isVisible);
            if (leftCam != null)
                leftCam.enabled = leftVis && (mod == 0);
            if (rightCam != null)
                rightCam.enabled = rightVis && (mod == 1);
        }

        private void SetupMirrors()
        {
            CleanupMirrors();

            int cullingMask = ~0;
            int triggerLayer = LayerMask.NameToLayer("TrackTrigger");
            int uiLayer = LayerMask.NameToLayer("UI");
            int playerLayer = LayerMask.NameToLayer("PlayerCar");
            int foliageLayer = LayerMask.NameToLayer("Foliage");
            int vfxLayer = LayerMask.NameToLayer("VFX");
            if (triggerLayer >= 0) cullingMask &= ~(1 << triggerLayer);
            if (uiLayer >= 0) cullingMask &= ~(1 << uiLayer);
            if (playerLayer >= 0) cullingMask &= ~(1 << playerLayer);
            if (!renderFoliageInMirrors && foliageLayer >= 0) cullingMask &= ~(1 << foliageLayer);
            if (vfxLayer >= 0) cullingMask &= ~(1 << vfxLayer);

            bool isCombinedMesh = leftMirrorRenderer != null && leftMirrorRenderer == rightMirrorRenderer;

            if (leftMirrorRenderer != null)
            {
                leftRt = CreateMirrorRT("W17_MirrorRT_Left", currentWidth, currentHeight);
                leftCam = CreateMirrorCamera("MirrorCam_Left", leftMirrorRenderer, isLeft: true, isCombinedMesh, outwardYawDeg, cullingMask, leftRt);
                if (!isCombinedMesh) leftOriginalMaterials = leftMirrorRenderer.sharedMaterials;
                leftMat = BindMirrorSurface(leftMirrorRenderer, leftRt, "W17_MirrorMat_Left", isLeft: true, forceQuadMount: isCombinedMesh, out leftGlassQuad, out leftMeshFilter, out leftOriginalMesh, out leftClonedMesh);
                leftGlassQuadRenderer = leftGlassQuad != null ? leftGlassQuad.GetComponent<Renderer>() : null;
            }

            if (rightMirrorRenderer != null)
            {
                rightRt = CreateMirrorRT("W17_MirrorRT_Right", currentWidth, currentHeight);
                rightCam = CreateMirrorCamera("MirrorCam_Right", rightMirrorRenderer, isLeft: false, isCombinedMesh, -outwardYawDeg, cullingMask, rightRt);
                if (!isCombinedMesh) rightOriginalMaterials = rightMirrorRenderer.sharedMaterials;
                rightMat = BindMirrorSurface(rightMirrorRenderer, rightRt, "W17_MirrorMat_Right", isLeft: false, forceQuadMount: isCombinedMesh, out rightGlassQuad, out rightMeshFilter, out rightOriginalMesh, out rightClonedMesh);
                rightGlassQuadRenderer = rightGlassQuad != null ? rightGlassQuad.GetComponent<Renderer>() : null;
            }

            frameCounter = 0;
            initialized = true;
        }

        private void RebuildMirrorTextures()
        {
            if (leftCam != null && leftMirrorRenderer != null)
            {
                if (leftRt != null) { leftRt.Release(); Destroy(leftRt); }
                leftRt = CreateMirrorRT("W17_MirrorRT_Left", currentWidth, currentHeight);
                leftCam.targetTexture = leftRt;
                if (leftMat != null) SetMaterialTexture(leftMat, leftRt);
            }
            if (rightCam != null && rightMirrorRenderer != null)
            {
                if (rightRt != null) { rightRt.Release(); Destroy(rightRt); }
                rightRt = CreateMirrorRT("W17_MirrorRT_Right", currentWidth, currentHeight);
                rightCam.targetTexture = rightRt;
                if (rightMat != null) SetMaterialTexture(rightMat, rightRt);
            }
        }

        private void CleanupMirrors()
        {
            RestoreBoundMaterials(leftMirrorRenderer, leftMat, leftOriginalMaterials);
            RestoreBoundMaterials(rightMirrorRenderer, rightMat, rightOriginalMaterials);
            leftOriginalMaterials = null;
            rightOriginalMaterials = null;
            if (leftMeshFilter != null && leftOriginalMesh != null && leftMeshFilter.sharedMesh == leftClonedMesh)
                leftMeshFilter.sharedMesh = leftOriginalMesh;
            if (rightMeshFilter != null && rightOriginalMesh != null && rightMeshFilter.sharedMesh == rightClonedMesh)
                rightMeshFilter.sharedMesh = rightOriginalMesh;
            leftMeshFilter = null; rightMeshFilter = null;
            leftOriginalMesh = null; rightOriginalMesh = null;
            if (leftClonedMesh != null) { Destroy(leftClonedMesh); leftClonedMesh = null; }
            if (rightClonedMesh != null) { Destroy(rightClonedMesh); rightClonedMesh = null; }
            if (leftCam != null) { leftCam.targetTexture = null; Destroy(leftCam.gameObject); leftCam = null; }
            if (rightCam != null) { rightCam.targetTexture = null; Destroy(rightCam.gameObject); rightCam = null; }
            if (leftGlassQuad != null) { Destroy(leftGlassQuad); leftGlassQuad = null; }
            if (rightGlassQuad != null) { Destroy(rightGlassQuad); rightGlassQuad = null; }
            leftGlassQuadRenderer = null;
            rightGlassQuadRenderer = null;
            if (leftRt != null) { leftRt.Release(); Destroy(leftRt); leftRt = null; }
            if (rightRt != null) { rightRt.Release(); Destroy(rightRt); rightRt = null; }
            if (leftMat != null) { Destroy(leftMat); leftMat = null; }
            if (rightMat != null) { Destroy(rightMat); rightMat = null; }
            initialized = false;
        }

        private Camera CreateMirrorCamera(string camName, Renderer mirrorRenderer, bool isLeft, bool isCombinedMesh, float yawOffsetDeg, int cullingMask, RenderTexture rt)
        {
            GameObject go = new GameObject(camName);
            go.transform.SetParent(transform, false);

            Bounds localBounds = ComputeLocalBounds(mirrorRenderer, transform);
            float sideSign = isLeft ? -1f : 1f;
            float anchorX = isCombinedMesh
                ? (isLeft ? localBounds.min.x + 0.08f : localBounds.max.x - 0.08f)
                : localBounds.center.x;

            Vector3 camLocalPos = new Vector3(
                anchorX + sideSign * 0.04f,
                localBounds.center.y + 0.01f,
                localBounds.min.z - 0.12f);

            go.transform.localPosition = camLocalPos;
            go.transform.localRotation = Quaternion.Euler(pitchOffsetDeg, 180f + yawOffsetDeg, 0f);

            Camera cam = go.AddComponent<Camera>();
            cam.enabled = true;
            cam.targetTexture = rt;
            cam.fieldOfView = mirrorFovDeg;
            cam.nearClipPlane = 0.15f;
            cam.farClipPlane = renderDistanceM;
            cam.cullingMask = cullingMask;
            cam.allowHDR = false;
            cam.allowMSAA = false;
            cam.depth = -10f;
            cam.clearFlags = CameraClearFlags.Skybox;

            UniversalAdditionalCameraData uac = go.GetComponent<UniversalAdditionalCameraData>();
            if (uac == null) uac = go.AddComponent<UniversalAdditionalCameraData>();
            uac.renderType = CameraRenderType.Base;
            uac.renderShadows = false;
            uac.renderPostProcessing = false;
            uac.antialiasing = AntialiasingMode.None;
            uac.requiresColorOption = CameraOverrideOption.Off;
            uac.requiresDepthOption = CameraOverrideOption.Off;
            uac.stopNaN = false;

            return cam;
        }

        private Material BindMirrorSurface(
            Renderer rend,
            RenderTexture rt,
            string matName,
            bool isLeft,
            bool forceQuadMount,
            out GameObject spawnedQuad,
            out MeshFilter modifiedMeshFilter,
            out Mesh originalMesh,
            out Mesh clonedMesh)
        {
            spawnedQuad = null;
            modifiedMeshFilter = null;
            originalMesh = null;
            clonedMesh = null;

            // Load dedicated Resources shader first (guaranteed never stripped on Android IL2CPP builds!)
            Shader sh = Resources.Load<Shader>("W17_Shaders/Aether_MirrorGlass_URP") ??
                        Shader.Find("Aether/MirrorGlass_URP") ??
                        Shader.Find("Universal Render Pipeline/Unlit") ??
                        Shader.Find("Sprites/Default") ??
                        Shader.Find("Unlit/Texture");
            if (sh == null)
            {
                Debug.LogError("[W17RealTimeMirrorsController] No compatible mirror shader is available.", this);
                return null;
            }

            Material mat = new Material(sh) { name = matName };
            SetMaterialTexture(mat, rt);

            bool effectiveFlipY = flipVertical;

            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", mirrorGlassTint);
            if (mat.HasProperty("_Color")) mat.SetColor("_Color", mirrorGlassTint);

            // 1. Direct binding: works for BOTH single-material dedicated glass meshes AND multi-material housings!
            if (!forceQuadMount)
            {
                Material[] mats = rend.sharedMaterials;
                int dedicatedGlassSlot = -1;
                string rendName = rend.gameObject.name.ToLowerInvariant();
                bool isDedicatedGlassObj = mats.Length == 1 && (rendName.Contains("glass") || rendName.Contains("lens") || HasMirrorMaterial(rend));

                if (isDedicatedGlassObj)
                {
                    dedicatedGlassSlot = 0;
                }
                else
                {
                    for (int i = 0; i < mats.Length; i++)
                    {
                        if (mats[i] == null) continue;
                        string mn = mats[i].name.ToLowerInvariant();
                        if (mn.Contains("mirror") || mn.Contains("glass") || mn.Contains("reflect") || mn.Contains("lens") || mn.Contains("retrovisor"))
                        {
                            dedicatedGlassSlot = i;
                            break;
                        }
                    }
                }

                if (dedicatedGlassSlot >= 0)
                {
                    if (autoNormalizeGlassUvs)
                    {
                        NormalizeOrOrientGlassSubmeshUvs(
                            rend,
                            dedicatedGlassSlot,
                            transform,
                            ref effectiveFlipY,
                            out modifiedMeshFilter,
                            out originalMesh,
                            out clonedMesh);
                    }
                    ApplyMirrorUvOrientation(mat, flipHorizontal, effectiveFlipY);
                    mats[dedicatedGlassSlot] = mat;
                    rend.sharedMaterials = mats;
                    return mat;
                }
            }

            ApplyMirrorUvOrientation(mat, flipHorizontal, effectiveFlipY);

            // 2. Fallback: preserve carbon fiber housing untouched and mount a precision-fitted glass quad
            Bounds lb = ComputeLocalBounds(rend, transform);
            float quadW = forceQuadMount ? 0.145f : Mathf.Clamp(lb.size.x * 0.80f, 0.10f, 0.22f);
            float quadH = Mathf.Clamp(lb.size.y * 0.68f, 0.045f, 0.11f);
            float sideSign = isLeft ? -1f : 1f;
            float centerX = forceQuadMount ? (isLeft ? lb.min.x + quadW * 0.55f : lb.max.x - quadW * 0.55f) : lb.center.x;

            GameObject quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
            quad.name = isLeft ? "W17_MirrorGlass_L" : "W17_MirrorGlass_R";
            Collider col = quad.GetComponent<Collider>();
            if (col != null)
            {
                col.enabled = false;
                Destroy(col);
            }

            quad.transform.SetParent(transform, false);
            quad.transform.localPosition = new Vector3(centerX, lb.center.y, lb.min.z - 0.014f);
            quad.transform.localRotation = Quaternion.Euler(0f, sideSign * 8f, 0f);
            quad.transform.localScale = new Vector3(quadW, quadH, 1f);

            MeshRenderer qr = quad.GetComponent<MeshRenderer>();
            qr.sharedMaterial = mat;
            qr.shadowCastingMode = ShadowCastingMode.Off;
            qr.receiveShadows = false;
            spawnedQuad = quad;
            return mat;
        }

        private static void RestoreBoundMaterials(Renderer renderer, Material boundMaterial, Material[] originalMaterials)
        {
            if (renderer == null || boundMaterial == null || originalMaterials == null) return;
            Material[] currentMaterials = renderer.sharedMaterials;
            int count = Mathf.Min(currentMaterials.Length, originalMaterials.Length);
            bool changed = false;
            for (int i = 0; i < count; i++)
            {
                if (currentMaterials[i] != boundMaterial) continue;
                currentMaterials[i] = originalMaterials[i];
                changed = true;
            }
            if (changed)
                renderer.sharedMaterials = currentMaterials;
        }

        private static bool HasMirrorMaterial(Renderer r)
        {
            Material[] mats = r.sharedMaterials;
            if (mats == null) return false;
            for (int i = 0; i < mats.Length; i++)
            {
                if (mats[i] == null) continue;
                string mn = mats[i].name.ToLowerInvariant();
                if (mn.Contains("mirror") || mn.Contains("retrovisor"))
                    return true;
            }
            return false;
        }

        private static Bounds ComputeLocalBounds(Renderer rend, Transform targetSpace)
        {
            Bounds wb = rend.bounds;
            Vector3 c = wb.center;
            Vector3 e = wb.extents;
            Vector3 min = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
            Vector3 max = new Vector3(float.MinValue, float.MinValue, float.MinValue);

            for (int sx = -1; sx <= 1; sx += 2)
            for (int sy = -1; sy <= 1; sy += 2)
            for (int sz = -1; sz <= 1; sz += 2)
            {
                Vector3 cornerWorld = c + new Vector3(e.x * sx, e.y * sy, e.z * sz);
                Vector3 cornerLocal = targetSpace.InverseTransformPoint(cornerWorld);
                min = Vector3.Min(min, cornerLocal);
                max = Vector3.Max(max, cornerLocal);
            }

            Bounds lb = new Bounds();
            lb.SetMinMax(min, max);
            return lb;
        }

        private static void SetMaterialTexture(Material mat, RenderTexture rt)
        {
            if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", rt);
            if (mat.HasProperty("_MainTex")) mat.SetTexture("_MainTex", rt);
            mat.mainTexture = rt;
        }

        private static void ApplyMirrorUvOrientation(Material mat, bool flipX, bool flipY)
        {
            if (mat == null) return;
            if (mat.HasProperty("_FlipX"))
            {
                mat.SetFloat("_FlipX", flipX ? 1f : 0f);
                if (mat.HasProperty("_FlipY"))
                    mat.SetFloat("_FlipY", flipY ? 1f : 0f);
            }
            else
            {
                Vector2 scale = new Vector2(flipX ? -1f : 1f, flipY ? -1f : 1f);
                Vector2 offset = new Vector2(flipX ? 1f : 0f, flipY ? 1f : 0f);
                if (mat.HasProperty("_BaseMap")) { mat.SetTextureScale("_BaseMap", scale); mat.SetTextureOffset("_BaseMap", offset); }
                if (mat.HasProperty("_MainTex")) { mat.SetTextureScale("_MainTex", scale); mat.SetTextureOffset("_MainTex", offset); }
            }
        }

        /// <summary>
        /// Projects the mirror glass submesh vertices into car-local (+X Right, +Y Up) space to build
        /// guaranteed upright [0..1]x[0..1] planar UVs on a runtime clone (fixes upside-down, rotated,
        /// and atlas-cropped FBX/KN5 mirror glass UVs without mutating source assets).
        /// If any glass vertex is shared with another submesh, falls back to flipping _FlipY based on
        /// the vertical correlation between car-local Y and UV.y.
        /// </summary>
        private static void NormalizeOrOrientGlassSubmeshUvs(
            Renderer rend,
            int glassSubmesh,
            Transform carRoot,
            ref bool flipY,
            out MeshFilter modifiedMeshFilter,
            out Mesh originalMesh,
            out Mesh clonedMesh)
        {
            modifiedMeshFilter = null;
            originalMesh = null;
            clonedMesh = null;

            MeshFilter mf = rend.GetComponent<MeshFilter>();
            if (mf == null || mf.sharedMesh == null) return;
            Mesh src = mf.sharedMesh;
            if (!src.isReadable || glassSubmesh < 0 || glassSubmesh >= src.subMeshCount) return;

            Vector3[] verts = src.vertices;
            int[] glassTris = src.GetTriangles(glassSubmesh);
            if (verts == null || verts.Length == 0 || glassTris == null || glassTris.Length < 3) return;

            var glassVertSet = new HashSet<int>();
            for (int i = 0; i < glassTris.Length; i++) glassVertSet.Add(glassTris[i]);

            bool sharedWithOtherSubmesh = false;
            for (int s = 0; s < src.subMeshCount && !sharedWithOtherSubmesh; s++)
            {
                if (s == glassSubmesh) continue;
                int[] otherTris = src.GetTriangles(s);
                for (int i = 0; i < otherTris.Length; i++)
                {
                    if (glassVertSet.Contains(otherTris[i]))
                    {
                        sharedWithOtherSubmesh = true;
                        break;
                    }
                }
            }

            float minX = float.MaxValue, maxX = float.MinValue;
            float minY = float.MaxValue, maxY = float.MinValue;
            Transform meshT = rend.transform;
            var localPts = new Dictionary<int, Vector3>(glassVertSet.Count);

            foreach (int idx in glassVertSet)
            {
                Vector3 lp = carRoot.InverseTransformPoint(meshT.TransformPoint(verts[idx]));
                localPts[idx] = lp;
                if (lp.x < minX) minX = lp.x;
                if (lp.x > maxX) maxX = lp.x;
                if (lp.y < minY) minY = lp.y;
                if (lp.y > maxY) maxY = lp.y;
            }

            float spanX = maxX - minX;
            float spanY = maxY - minY;
            if (spanX < 0.01f || spanY < 0.01f) return;

            if (sharedWithOtherSubmesh)
            {
                Vector2[] existingUv = src.uv;
                if (existingUv != null && existingUv.Length == verts.Length && glassVertSet.Count > 1)
                {
                    double sumY = 0.0, sumV = 0.0;
                    foreach (int idx in glassVertSet) { sumY += localPts[idx].y; sumV += existingUv[idx].y; }
                    double meanY = sumY / glassVertSet.Count;
                    double meanV = sumV / glassVertSet.Count;
                    double cov = 0.0;
                    foreach (int idx in glassVertSet) cov += (localPts[idx].y - meanY) * (existingUv[idx].y - meanV);
                    if (cov < -1e-6) flipY = !flipY;
                }
                return;
            }

            Mesh clone = Instantiate(src);
            clone.name = src.name + "_MirrorUV";
            Vector2[] uvs = clone.uv;
            if (uvs == null || uvs.Length != verts.Length)
                uvs = new Vector2[verts.Length];

            foreach (var kv in localPts)
            {
                float u = Mathf.Clamp01((kv.Value.x - minX) / spanX);
                float v = Mathf.Clamp01((kv.Value.y - minY) / spanY);
                uvs[kv.Key] = new Vector2(u, v);
            }

            clone.uv = uvs;
            originalMesh = src;
            clonedMesh = clone;
            modifiedMeshFilter = mf;
            mf.sharedMesh = clone;
        }

        private static RenderTexture CreateMirrorRT(string rtName, int w, int h)
        {
            // Default/ARGB32 avoids RGB565+sRGB black/corrupted targets on Vulkan/GLES3/Unity 6 URP RenderGraph.
            RenderTextureFormat rtFmt = SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.Default)
                ? RenderTextureFormat.Default
                : RenderTextureFormat.ARGB32;
            RenderTextureDescriptor desc = new RenderTextureDescriptor(w, h, rtFmt, 16)
            {
                sRGB = QualitySettings.activeColorSpace == ColorSpace.Linear,
                msaaSamples = 1,
                useMipMap = false,
                autoGenerateMips = false
            };
            RenderTexture rt = new RenderTexture(desc)
            {
                name = rtName,
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp
            };
            rt.Create();
            return rt;
        }
    }
}
