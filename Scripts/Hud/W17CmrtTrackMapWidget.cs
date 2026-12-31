using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using Aether.Driving;
using Aether.Pipeline;

namespace Aether.Hud
{
    /// <summary>
    /// Background-Less Sim-Grade Track Minimap Widget for Project Aether Engine v3.2.
    /// Automatically loads the active track's Assetto Corsa map.png + data/map.ini projection from
    /// AetherContentRegistry (falling back to CMRT/track_map) and floats ONLY the crisp transparent
    /// track outline + live player marker dot with zero dark background box and zero runtime GC.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class W17CmrtTrackMapWidget : MonoBehaviour
    {
        [Header("Core References (Auto-wired)")]
        [SerializeField] private AetherVehiclePhysics vehiclePhysics;
        [SerializeField] private string fallbackMapResourcePath = "CMRT/track_map";

        [Header("HUD Placement (1920x1080 Reference)")]
        [SerializeField] private Vector2 anchoredPosition = new Vector2(145f, -245f);
        [SerializeField] private float mapSizePx = 228f;

        [Header("Car-Centered Zoomed Follow Mode")]
        [SerializeField] private bool followCarZoomed = true;
        [SerializeField, Range(80f, 800f)] private float zoomRadiusMeters = 280f;
        [SerializeField] private bool headingUp = true;
        [SerializeField] private bool allowTapToToggleFullMap = true;
        [SerializeField, Range(4f, 30f)] private float headingSmoothRate = 14f;

        [Header("World-to-Map Calibration (Auto-populated from AC data/map.ini or Track Bounds)")]
        [SerializeField] private bool autoBoundsFromMainAsphalt = true;
        [Tooltip("AetherKn5Reader negates AC X (+X Left -> +X Right) on import; keep true as default for KN5-imported tracks.")]
        [SerializeField] private bool invertAcMapX = true;
        [Tooltip("Auto-verifies all 8 axis symmetries (swapXZ, +/-X, +/-Z) against actual road mesh/collider bounds vs AC map.ini margins.")]
        [SerializeField] private bool autoCalibrateMapAxes = true;
        [Tooltip("When true (or automatically when map.ini is missing/mismatched), renders a 1:1 transparent minimap directly from the actual drivable road mesh geometry so dot alignment is mathematically exact.")]
        [SerializeField] private bool preferMeshGeneratedMinimap = false;
        [SerializeField, Range(0f, 120f)] private float maxAllowedMapIniFitErrorPx = 45f;
        [SerializeField] private Vector2 worldMinXZ = new Vector2(-1200f, -1200f);
        [SerializeField] private Vector2 worldMaxXZ = new Vector2(1200f, 1200f);
        [SerializeField] private bool swapXZ = false;
        [SerializeField] private bool invertX = false;
        [SerializeField] private bool invertZ = false;
        [SerializeField, Range(-180f, 180f)] private float mapRotationDeg = 0f;

        // Exact Kunos AC data/map.ini runtime projection
        private bool useAcMapIni;
        private bool useMeshGeneratedMap;
        private float acMapWidth = 512f;
        private float acMapHeight = 512f;
        private float acMapXOffset;
        private float acMapZOffset;
        private float acMapScaleFactor = 1f;
        private float acMapMargin = 20f;
        private float resolvedAcSignX = -1f;
        private float resolvedAcSignZ = 1f;
        private bool resolvedAcSwapXZ;
        private float meshUvPadX = 0.06f;
        private float meshUvPadY = 0.06f;
        private Transform trackRootTransform;
        private Texture2D generatedMapTex;
        private Sprite generatedMapSprite;

        // Rendered sprite display box size (preserving exact aspect ratio of map.png)
        private Vector2 renderedMapSizePx;
        private float followZoomScale = 1f;
        private bool zoomScaleComputed;
        private float smoothedPivotAngleDeg;
        private bool hasInitPivotAngle;

        // Tight non-transparent UV bounds fallback for default 512x512 track_map.png
        private static readonly Vector2 DefaultMapUvMin = new Vector2(60f / 512f, 53f / 512f);
        private static readonly Vector2 DefaultMapUvMax = new Vector2(457f / 512f, 459f / 512f);
        private bool usingCustomTrackMap;

        private static W17CmrtTrackMapWidget activeInstance;
        private bool isDuplicateInstance;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticState()
        {
            activeInstance = null;
        }

        private GameObject canvasGo;
        private RectTransform cardRect;
        private RectTransform maskViewportRect;
        private Mask circularMask;
        private Image maskImage;
        private CmrtArcGraphic borderRingGraphic;
        private RectTransform mapPivotRect;
        private RectTransform mapContainerRect;
        private RectTransform playerDotRect;
        private readonly System.Collections.Generic.List<Sprite> createdFallbackSprites = new System.Collections.Generic.List<Sprite>(4);

        public bool IsZoomedFollowMode => followCarZoomed;

        public void AssignVehicle(AetherVehiclePhysics physics) => vehiclePhysics = physics;

        public void ToggleMapViewMode()
        {
            followCarZoomed = !followCarZoomed;
            hasInitPivotAngle = false;
            ApplyViewModeChrome();
        }

        public void SetHudVisible(bool visible)
        {
            if (canvasGo != null) canvasGo.SetActive(visible);
        }

        private void Awake()
        {
            if (activeInstance != null && activeInstance != this && activeInstance.gameObject.scene.IsValid())
            {
                isDuplicateInstance = true;
                Debug.LogWarning($"[W17TrackMap] Duplicate W17CmrtTrackMapWidget detected on '{gameObject.name}' (active instance is on '{activeInstance.gameObject.name}'). Disabling duplicate to avoid double minimap canvas/texture allocation.");
                enabled = false;
                return;
            }
            activeInstance = this;

            if (vehiclePhysics == null)
                vehiclePhysics = GetComponent<AetherVehiclePhysics>(); if (vehiclePhysics == null) vehiclePhysics = FindAnyObjectByType<AetherVehiclePhysics>();
        }

        private void Start()
        {
            if (isDuplicateInstance) return;

            resolvedAcSignX = invertAcMapX ? -1f : 1f;
            resolvedAcSignZ = 1f;
            resolvedAcSwapXZ = swapXZ;
            trackRootTransform = ResolveTrackRootTransform();

            string resolvedResourcePath = ResolveActiveTrackMapMetadata();
            float mapIniFitErrPx = float.MaxValue;
            if (useAcMapIni && autoCalibrateMapAxes)
                mapIniFitErrPx = CalibrateAcMapIniAxesFromTrackBounds();

            bool needMeshFallback =
                preferMeshGeneratedMinimap ||
                !useAcMapIni ||
                (autoCalibrateMapAxes && mapIniFitErrPx > maxAllowedMapIniFitErrorPx);

            if (needMeshFallback && TryBuildMeshOutlineMinimap(out Sprite meshSprite))
            {
                useAcMapIni = false;
                useMeshGeneratedMap = true;
                generatedMapSprite = meshSprite;
                Debug.Log($"[W17TrackMap] Using 1:1 road-mesh minimap (root={(trackRootTransform != null ? trackRootTransform.name : "World")}, bounds=[{worldMinXZ.x:0},{worldMinXZ.y:0}]..[{worldMaxXZ.x:0},{worldMaxXZ.y:0}], prevMapIniErr={(mapIniFitErrPx < 1e8f ? mapIniFitErrPx.ToString("0.0") : "n/a")}px)");
            }
            else if (!useAcMapIni && autoBoundsFromMainAsphalt)
            {
                AutoComputeTrackBounds();
            }

            BuildMinimapUi(resolvedResourcePath);
        }

        private void OnDestroy()
        {
            if (activeInstance == this)
                activeInstance = null;

            if (generatedMapSprite != null) Destroy(generatedMapSprite);
            if (generatedMapTex != null) Destroy(generatedMapTex);
            for (int i = 0; i < createdFallbackSprites.Count; i++)
                if (createdFallbackSprites[i] != null) Destroy(createdFallbackSprites[i]);
            createdFallbackSprites.Clear();
            if (canvasGo != null) Destroy(canvasGo);
        }

        private string ResolveActiveTrackMapMetadata()
        {
            string sceneName = SceneManager.GetActiveScene().name;
            AetherContentRegistry reg = AetherContentRegistry.LoadRuntime();
            if (reg != null)
            {
                AetherRegisteredTrack trk = reg.FindTrackByScene(sceneName);
                if (trk != null)
                {
                    if (trk.hasMapIni && trk.mapWidth > 1f && trk.mapHeight > 1f)
                    {
                        useAcMapIni = true;
                        acMapWidth = trk.mapWidth;
                        acMapHeight = trk.mapHeight;
                        acMapXOffset = trk.mapXOffset;
                        acMapZOffset = trk.mapZOffset;
                        acMapScaleFactor = Mathf.Max(0.001f, trk.mapScaleFactor);
                        acMapMargin = Mathf.Clamp(trk.mapMargin, 0f, Mathf.Min(acMapWidth, acMapHeight) * 0.25f);
                    }
                    if (!string.IsNullOrEmpty(trk.mapResourcePath))
                    {
                        usingCustomTrackMap = true;
                        return trk.mapResourcePath;
                    }
                }
            }

            // Direct Resources convention check: Assets/Resources/AetherTracks/<SceneName>_map.png
            string directPath = $"AetherTracks/{sceneName}_map";
            if (Resources.Load<Texture2D>(directPath) != null || Resources.Load<Sprite>(directPath) != null)
            {
                usingCustomTrackMap = true;
                return directPath;
            }

            usingCustomTrackMap = false;
            return fallbackMapResourcePath;
        }

        private void LateUpdate()
        {
            if (vehiclePhysics == null || playerDotRect == null || mapContainerRect == null || mapPivotRect == null) return;

            if (!zoomScaleComputed)
                ComputeFollowZoomScale();

            Vector3 pos = vehiclePhysics.transform.position;
            Vector2 uvRaw = WorldToMapUv(pos, clamp01: false);
            Vector2 uvAhead = WorldToMapUv(pos + vehiclePhysics.transform.forward * 5f, clamp01: false);
            Vector2 dirPx = new Vector2(
                (uvAhead.x - uvRaw.x) * renderedMapSizePx.x,
                (uvAhead.y - uvRaw.y) * renderedMapSizePx.y);
            float headingAngleDeg = dirPx.sqrMagnitude > 1e-6f
                ? Mathf.Atan2(dirPx.y, dirPx.x) * Mathf.Rad2Deg
                : 90f;

            if (followCarZoomed)
            {
                // Keep the car locked dead-center while the track pans, zooms & rotates underneath
                float px = (uvRaw.x - 0.5f) * renderedMapSizePx.x;
                float py = (uvRaw.y - 0.5f) * renderedMapSizePx.y;
                mapContainerRect.anchoredPosition = new Vector2(-px, -py);

                float targetPivotAngle = headingUp ? (90f - headingAngleDeg) : mapRotationDeg;
                float dt = Mathf.Clamp(Time.unscaledDeltaTime, 0.0001f, 0.05f);
                if (!hasInitPivotAngle)
                {
                    smoothedPivotAngleDeg = targetPivotAngle;
                    hasInitPivotAngle = true;
                }
                else
                {
                    smoothedPivotAngleDeg = Mathf.LerpAngle(smoothedPivotAngleDeg, targetPivotAngle, 1f - Mathf.Exp(-headingSmoothRate * dt));
                }

                mapPivotRect.localRotation = Quaternion.Euler(0f, 0f, smoothedPivotAngleDeg);
                mapPivotRect.localScale = new Vector3(followZoomScale, followZoomScale, 1f);

                // PlayerMarker is parented directly to cardRect (never clipped or rotated by MapPivot)
                playerDotRect.anchoredPosition = Vector2.zero;
                // CMRT/arrow.png points right (+X, 0 deg) -> +90 deg points straight UP
                playerDotRect.localRotation = Quaternion.Euler(0f, 0f, headingUp ? 90f : (headingAngleDeg + mapRotationDeg));
            }
            else
            {
                // Stationary full-track overview mode
                Vector2 uv = new Vector2(Mathf.Clamp01(uvRaw.x), Mathf.Clamp01(uvRaw.y));
                float px = (uv.x - 0.5f) * renderedMapSizePx.x;
                float py = (uv.y - 0.5f) * renderedMapSizePx.y;

                mapContainerRect.anchoredPosition = Vector2.zero;
                Quaternion rot = Quaternion.Euler(0f, 0f, mapRotationDeg);
                mapPivotRect.localRotation = rot;
                mapPivotRect.localScale = Vector3.one;

                Vector3 rotatedPos = rot * new Vector3(px, py, 0f);
                playerDotRect.anchoredPosition = new Vector2(rotatedPos.x, rotatedPos.y);
                playerDotRect.localRotation = Quaternion.Euler(0f, 0f, headingAngleDeg + mapRotationDeg);
            }
        }

        private void ComputeFollowZoomScale()
        {
            if (renderedMapSizePx.x <= 1f || renderedMapSizePx.y <= 1f) return;
            Vector3 refPos = vehiclePhysics != null ? vehiclePhysics.transform.position : Vector3.zero;
            Vector2 uv0 = WorldToMapUv(refPos, clamp01: false);
            Vector2 uvX = WorldToMapUv(refPos + Vector3.right * 100f, clamp01: false);
            Vector2 uvZ = WorldToMapUv(refPos + Vector3.forward * 100f, clamp01: false);
            float dxPx = new Vector2((uvX.x - uv0.x) * renderedMapSizePx.x, (uvX.y - uv0.y) * renderedMapSizePx.y).magnitude;
            float dzPx = new Vector2((uvZ.x - uv0.x) * renderedMapSizePx.x, (uvZ.y - uv0.y) * renderedMapSizePx.y).magnitude;
            float pxPerMeter = 0.5f * (dxPx + dzPx) / 100f;
            float viewportRadiusPx = mapSizePx * 0.5f;
            float targetPxPerMeter = viewportRadiusPx / Mathf.Max(20f, zoomRadiusMeters);
            followZoomScale = pxPerMeter > 1e-4f
                ? Mathf.Clamp(targetPxPerMeter / pxPerMeter, 1.0f, 16.0f)
                : 2.5f;
            zoomScaleComputed = true;
        }

        private void ApplyViewModeChrome()
        {
            if (circularMask != null) circularMask.enabled = followCarZoomed;
            if (maskImage != null) maskImage.enabled = followCarZoomed;
            if (borderRingGraphic != null) borderRingGraphic.gameObject.SetActive(followCarZoomed);
        }

        private Vector2 WorldToMapUv(Vector3 worldPos, bool clamp01)
        {
            // Transform into track root local space so moved/rotated/scaled track roots never offset the minimap dot.
            Vector3 pos = trackRootTransform != null ? trackRootTransform.InverseTransformPoint(worldPos) : worldPos;
            float u, v;
            if (useMeshGeneratedMap)
            {
                float spanX = Mathf.Max(1f, worldMaxXZ.x - worldMinXZ.x);
                float spanZ = Mathf.Max(1f, worldMaxXZ.y - worldMinXZ.y);
                float nx = (pos.x - worldMinXZ.x) / spanX;
                float nz = (pos.z - worldMinXZ.y) / spanZ;
                if (clamp01) { nx = Mathf.Clamp01(nx); nz = Mathf.Clamp01(nz); }
                u = Mathf.LerpUnclamped(meshUvPadX, 1f - meshUvPadX, nx);
                v = Mathf.LerpUnclamped(meshUvPadY, 1f - meshUvPadY, nz);
            }
            else if (useAcMapIni)
            {
                float rawX = resolvedAcSwapXZ ? pos.z : pos.x;
                float rawZ = resolvedAcSwapXZ ? pos.x : pos.z;
                float acX = rawX * resolvedAcSignX;
                float acZ = rawZ * resolvedAcSignZ;
                float pxImg = (acX + acMapXOffset) / acMapScaleFactor;
                float pyImg = (acZ + acMapZOffset) / acMapScaleFactor;
                u = pxImg / acMapWidth;
                v = 1f - (pyImg / acMapHeight);
                if (clamp01)
                {
                    u = Mathf.Clamp01(u);
                    v = Mathf.Clamp01(v);
                }
            }
            else
            {
                float spanX = Mathf.Max(1f, worldMaxXZ.x - worldMinXZ.x);
                float spanZ = Mathf.Max(1f, worldMaxXZ.y - worldMinXZ.y);
                float nx = (pos.x - worldMinXZ.x) / spanX;
                float nz = (pos.z - worldMinXZ.y) / spanZ;
                if (clamp01)
                {
                    nx = Mathf.Clamp01(nx);
                    nz = Mathf.Clamp01(nz);
                }

                if (swapXZ) { float tmp = nx; nx = nz; nz = tmp; }
                if (invertX) nx = 1f - nx;
                if (invertZ) nz = 1f - nz;

                if (usingCustomTrackMap)
                {
                    u = Mathf.LerpUnclamped(0.06f, 0.94f, nx);
                    v = Mathf.LerpUnclamped(0.06f, 0.94f, nz);
                }
                else
                {
                    u = Mathf.LerpUnclamped(DefaultMapUvMin.x, DefaultMapUvMax.x, nx);
                    v = Mathf.LerpUnclamped(DefaultMapUvMin.y, DefaultMapUvMax.y, nz);
                }
            }

            return new Vector2(u, v);
        }

        private Transform ResolveTrackRootTransform()
        {
            if (AetherTrackSurfaceDatabase.Active != null)
                return AetherTrackSurfaceDatabase.Active.transform;

            MeshCollider[] cols = FindObjectsByType<MeshCollider>(FindObjectsSortMode.None);
            for (int i = 0; i < cols.Length; i++)
            {
                MeshCollider mc = cols[i];
                if (mc == null || !mc.enabled || mc.sharedMesh == null) continue;
                string n = mc.gameObject.name.Trim().ToLowerInvariant();
                if (n.Contains("main_asphalt") || n.Contains("1road") || n.Contains("1asphalt") || n.Contains("track_surface"))
                    return mc.transform.root;
            }

            MeshRenderer[] renderers = FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None);
            for (int i = 0; i < renderers.Length; i++)
            {
                MeshRenderer mr = renderers[i];
                if (mr == null || !mr.enabled) continue;
                string n = mr.gameObject.name.Trim().ToLowerInvariant();
                if (n.Contains("main_asphalt") || n.Contains("1road") || n.Contains("1asphalt") || n.Contains("track_surface"))
                    return mr.transform.root;
            }
            return null;
        }

        private static int ClassifyRoadCandidate(string lowerName, bool onTrackSurfaceLayer)
        {
            if (string.IsNullOrEmpty(lowerName)) return 0;
            // Exclude runoff/friction grass/gravel/sand so map bounds tightly frame the actual racing line
            if (lowerName.Contains("runoff") || lowerName.Contains("friction") || lowerName.Contains("grass") ||
                lowerName.Contains("gravel") || lowerName.Contains("sand") || lowerName.Contains("verge") ||
                lowerName.Contains("dirt") || lowerName.Contains("wall") || lowerName.Contains("barrier") ||
                lowerName.Contains("fence") || lowerName.Contains("guard"))
                return 0;

            if (lowerName.Contains("main_asphalt") || lowerName.Contains("1road") ||
                lowerName.Contains("1asphalt") || lowerName.Contains("track_surface"))
                return 2;

            if (lowerName.Contains("road") || lowerName.Contains("asphalt") ||
                lowerName.Contains("tarmac") || lowerName.Contains("kerb") ||
                lowerName.Contains("curb") || (onTrackSurfaceLayer && lowerName.Contains("pit")))
                return 1;

            return 0;
        }

        private bool TryComputeLocalRoadBounds(out Vector2 minXZ, out Vector2 maxXZ)
        {
            Bounds primaryBounds = default;
            bool hasPrimary = false;
            Bounds fallbackBounds = default;
            bool hasFallback = false;
            int surfaceLayer = LayerMask.NameToLayer("TrackSurface");

            // Include MeshColliders first so hidden Kunos physics road meshes (1ROAD with renderer disabled) are counted!
            MeshCollider[] colliders = FindObjectsByType<MeshCollider>(FindObjectsSortMode.None);
            for (int i = 0; i < colliders.Length; i++)
            {
                MeshCollider mc = colliders[i];
                if (mc == null || !mc.enabled || !mc.gameObject.activeInHierarchy || mc.sharedMesh == null) continue;
                int cls = ClassifyRoadCandidate(mc.gameObject.name.Trim().ToLowerInvariant(), surfaceLayer >= 0 && mc.gameObject.layer == surfaceLayer);
                if (cls == 0) continue;

                Bounds b = trackRootTransform != null ? ComputeBoundsInSpace(mc.bounds, trackRootTransform) : mc.bounds;
                if (cls == 2) { if (!hasPrimary) { primaryBounds = b; hasPrimary = true; } else primaryBounds.Encapsulate(b); }
                else { if (!hasFallback) { fallbackBounds = b; hasFallback = true; } else fallbackBounds.Encapsulate(b); }
            }

            MeshRenderer[] renderers = FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None);
            for (int i = 0; i < renderers.Length; i++)
            {
                MeshRenderer mr = renderers[i];
                if (mr == null || !mr.enabled || !mr.gameObject.activeInHierarchy) continue;
                int cls = ClassifyRoadCandidate(mr.gameObject.name.Trim().ToLowerInvariant(), surfaceLayer >= 0 && mr.gameObject.layer == surfaceLayer);
                if (cls == 0) continue;

                Bounds b = trackRootTransform != null ? ComputeBoundsInSpace(mr.bounds, trackRootTransform) : mr.bounds;
                if (cls == 2) { if (!hasPrimary) { primaryBounds = b; hasPrimary = true; } else primaryBounds.Encapsulate(b); }
                else { if (!hasFallback) { fallbackBounds = b; hasFallback = true; } else fallbackBounds.Encapsulate(b); }
            }

            if (hasPrimary)
            {
                minXZ = new Vector2(primaryBounds.min.x, primaryBounds.min.z);
                maxXZ = new Vector2(primaryBounds.max.x, primaryBounds.max.z);
                return true;
            }
            if (hasFallback)
            {
                minXZ = new Vector2(fallbackBounds.min.x, fallbackBounds.min.z);
                maxXZ = new Vector2(fallbackBounds.max.x, fallbackBounds.max.z);
                return true;
            }

            minXZ = default;
            maxXZ = default;
            return false;
        }

        /// <summary>
        /// Rasterizes an exact, background-less 1:1 top-down road silhouette directly from the scene's
        /// readable road MeshCollider / MeshFilter geometry once on Start() (0 ms/frame runtime).
        /// Guarantees mathematically zero offset, rotation, or mirror error between car dot and track outline.
        /// </summary>
        private bool TryBuildMeshOutlineMinimap(out Sprite outSprite)
        {
            outSprite = null;
            var sources = new System.Collections.Generic.List<(Transform t, Mesh mesh)>(8);
            var seenObjs = new System.Collections.Generic.HashSet<GameObject>();
            int surfaceLayer = LayerMask.NameToLayer("TrackSurface");

            void CollectFrom(bool primaryOnly)
            {
                MeshCollider[] cols = FindObjectsByType<MeshCollider>(FindObjectsSortMode.None);
                for (int i = 0; i < cols.Length; i++)
                {
                    MeshCollider mc = cols[i];
                    if (mc == null || !mc.enabled || !mc.gameObject.activeInHierarchy || mc.sharedMesh == null || !mc.sharedMesh.isReadable) continue;
                    int cls = ClassifyRoadCandidate(mc.gameObject.name.Trim().ToLowerInvariant(), surfaceLayer >= 0 && mc.gameObject.layer == surfaceLayer);
                    if ((primaryOnly && cls == 2) || (!primaryOnly && cls >= 1))
                        if (seenObjs.Add(mc.gameObject)) sources.Add((mc.transform, mc.sharedMesh));
                }

                MeshFilter[] filters = FindObjectsByType<MeshFilter>(FindObjectsSortMode.None);
                for (int i = 0; i < filters.Length; i++)
                {
                    MeshFilter mf = filters[i];
                    if (mf == null || !mf.gameObject.activeInHierarchy || mf.sharedMesh == null || !mf.sharedMesh.isReadable) continue;
                    MeshRenderer mr = mf.GetComponent<MeshRenderer>();
                    if (mr != null && !mr.enabled && mf.GetComponent<MeshCollider>() == null) continue;
                    int cls = ClassifyRoadCandidate(mf.gameObject.name.Trim().ToLowerInvariant(), surfaceLayer >= 0 && mf.gameObject.layer == surfaceLayer);
                    if ((primaryOnly && cls == 2) || (!primaryOnly && cls >= 1))
                        if (seenObjs.Add(mf.gameObject)) sources.Add((mf.transform, mf.sharedMesh));
                }
            }

            CollectFrom(primaryOnly: true);
            if (sources.Count == 0) CollectFrom(primaryOnly: false);
            if (sources.Count == 0) return false;

            float minX = float.MaxValue, maxX = float.MinValue;
            float minZ = float.MaxValue, maxZ = float.MinValue;
            int totalVerts = 0;

            for (int s = 0; s < sources.Count; s++)
            {
                var (t, mesh) = sources[s];
                Vector3[] verts = mesh.vertices;
                if (verts == null || verts.Length == 0) continue;
                int step = verts.Length > 25000 ? 2 : 1;
                for (int v = 0; v < verts.Length; v += step)
                {
                    Vector3 wp = t.TransformPoint(verts[v]);
                    Vector3 lp = trackRootTransform != null ? trackRootTransform.InverseTransformPoint(wp) : wp;
                    if (lp.x < minX) minX = lp.x;
                    if (lp.x > maxX) maxX = lp.x;
                    if (lp.z < minZ) minZ = lp.z;
                    if (lp.z > maxZ) maxZ = lp.z;
                    totalVerts++;
                }
            }

            float spanX = maxX - minX;
            float spanZ = maxZ - minZ;
            if (totalVerts < 12 || spanX < 15f || spanZ < 15f) return false;

            // Aspect-matched crisp minimap canvas (max 512px so zoomed 280m follow view stays sharp)
            const int maxRes = 512;
            const int padPx = 28;
            int innerW, innerH;
            if (spanX >= spanZ)
            {
                innerW = maxRes - padPx * 2;
                innerH = Mathf.Clamp(Mathf.RoundToInt(innerW * (spanZ / spanX)), 48, maxRes - padPx * 2);
            }
            else
            {
                innerH = maxRes - padPx * 2;
                innerW = Mathf.Clamp(Mathf.RoundToInt(innerH * (spanX / spanZ)), 48, maxRes - padPx * 2);
            }

            int texW = innerW + padPx * 2;
            int texH = innerH + padPx * 2;
            meshUvPadX = (float)padPx / texW;
            meshUvPadY = (float)padPx / texH;
            worldMinXZ = new Vector2(minX, minZ);
            worldMaxXZ = new Vector2(maxX, maxZ);

            var mask = new byte[texW * texH];
            for (int s = 0; s < sources.Count; s++)
            {
                var (t, mesh) = sources[s];
                Vector3[] verts = mesh.vertices;
                int[] tris = mesh.triangles;
                if (verts == null || tris == null || tris.Length < 3) continue;

                int triStride = tris.Length > 120000 ? 6 : 3;
                for (int ti = 0; ti + 2 < tris.Length; ti += triStride)
                {
                    Vector3 wp0 = t.TransformPoint(verts[tris[ti]]);
                    Vector3 wp1 = t.TransformPoint(verts[tris[ti + 1]]);
                    Vector3 wp2 = t.TransformPoint(verts[tris[ti + 2]]);
                    Vector3 p0 = trackRootTransform != null ? trackRootTransform.InverseTransformPoint(wp0) : wp0;
                    Vector3 p1 = trackRootTransform != null ? trackRootTransform.InverseTransformPoint(wp1) : wp1;
                    Vector3 p2 = trackRootTransform != null ? trackRootTransform.InverseTransformPoint(wp2) : wp2;

                    float x0 = padPx + ((p0.x - minX) / spanX) * (innerW - 1);
                    float y0 = padPx + ((p0.z - minZ) / spanZ) * (innerH - 1);
                    float x1 = padPx + ((p1.x - minX) / spanX) * (innerW - 1);
                    float y1 = padPx + ((p1.z - minZ) / spanZ) * (innerH - 1);
                    float x2 = padPx + ((p2.x - minX) / spanX) * (innerW - 1);
                    float y2 = padPx + ((p2.z - minZ) / spanZ) * (innerH - 1);

                    PlotThickLine(mask, texW, texH, x0, y0, x1, y1);
                    PlotThickLine(mask, texW, texH, x1, y1, x2, y2);
                    PlotThickLine(mask, texW, texH, x2, y2, x0, y0);
                }
            }

            // Dilate 1px dark contrast halo + clean crisp translucent white road stroke
            var pixels = new Color32[texW * texH];
            for (int y = 0; y < texH; y++)
            for (int x = 0; x < texW; x++)
            {
                int idx = y * texW + x;
                if (mask[idx] != 0)
                {
                    pixels[idx] = new Color32(246, 250, 255, 240);
                }
                else
                {
                    bool neighborHit = false;
                    for (int dy = -2; dy <= 2 && !neighborHit; dy++)
                    for (int dx = -2; dx <= 2; dx++)
                    {
                        int nx = x + dx; int ny = y + dy;
                        if (nx >= 0 && nx < texW && ny >= 0 && ny < texH && mask[ny * texW + nx] != 0)
                        {
                            neighborHit = true;
                            break;
                        }
                    }
                    pixels[idx] = neighborHit ? new Color32(8, 12, 18, 165) : new Color32(0, 0, 0, 0);
                }
            }

            generatedMapTex = new Texture2D(texW, texH, TextureFormat.RGBA32, mipChain: false)
            {
                name = "W17_GeneratedTrackMinimap",
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp
            };
            generatedMapTex.SetPixels32(pixels);
            generatedMapTex.Apply(updateMipmaps: false, makeNoLongerReadable: true);

            outSprite = Sprite.Create(generatedMapTex, new Rect(0, 0, texW, texH), new Vector2(0.5f, 0.5f), 100f);
            return true;
        }

        private static void PlotThickLine(byte[] mask, int w, int h, float x0, float y0, float x1, float y1)
        {
            float dx = x1 - x0;
            float dy = y1 - y0;
            int steps = Mathf.Max(1, Mathf.CeilToInt(Mathf.Max(Mathf.Abs(dx), Mathf.Abs(dy))));
            if (steps > w + h) steps = w + h;
            float sx = dx / steps;
            float sy = dy / steps;
            float x = x0;
            float y = y0;
            for (int i = 0; i <= steps; i++)
            {
                int ix = Mathf.RoundToInt(x);
                int iy = Mathf.RoundToInt(y);
                if (ix >= 0 && ix < w && iy >= 0 && iy < h)
                {
                    mask[iy * w + ix] = 1;
                    if (ix + 1 < w) mask[iy * w + ix + 1] = 1;
                    if (iy + 1 < h) mask[(iy + 1) * w + ix] = 1;
                }
                x += sx;
                y += sy;
            }
        }

        private static Bounds ComputeBoundsInSpace(Bounds worldBounds, Transform space)
        {
            Vector3 c = worldBounds.center;
            Vector3 e = worldBounds.extents;
            Vector3 min = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
            Vector3 max = new Vector3(float.MinValue, float.MinValue, float.MinValue);
            for (int sx = -1; sx <= 1; sx += 2)
            for (int sy = -1; sy <= 1; sy += 2)
            for (int sz = -1; sz <= 1; sz += 2)
            {
                Vector3 lp = space.InverseTransformPoint(c + new Vector3(e.x * sx, e.y * sy, e.z * sz));
                min = Vector3.Min(min, lp);
                max = Vector3.Max(max, lp);
            }
            Bounds result = new Bounds();
            result.SetMinMax(min, max);
            return result;
        }

        private float CalibrateAcMapIniAxesFromTrackBounds()
        {
            if (!TryComputeLocalRoadBounds(out Vector2 minXZ, out Vector2 maxXZ))
                return float.MaxValue;

            float defSignX = invertAcMapX ? -1f : 1f;
            float bestSignX = defSignX;
            float bestSignZ = 1f;
            bool bestSwap = false;
            float bestError = float.MaxValue;
            float bestTieAdjusted = float.MaxValue;
            float marginX = Mathf.Min(acMapMargin, acMapWidth * 0.25f);
            float marginY = Mathf.Min(acMapMargin, acMapHeight * 0.25f);
            float[] signs = { -1f, 1f };

            for (int sw = 0; sw < 2; sw++)
            for (int ix = 0; ix < 2; ix++)
            for (int iz = 0; iz < 2; iz++)
            {
                bool doSwap = sw == 1;
                float aMin = doSwap ? minXZ.y : minXZ.x;
                float aMax = doSwap ? maxXZ.y : maxXZ.x;
                float bMin = doSwap ? minXZ.x : minXZ.y;
                float bMax = doSwap ? maxXZ.x : maxXZ.y;

                float sx = signs[ix];
                float sz = signs[iz];
                float x0 = (Mathf.Min(sx * aMin, sx * aMax) + acMapXOffset) / acMapScaleFactor;
                float x1 = (Mathf.Max(sx * aMin, sx * aMax) + acMapXOffset) / acMapScaleFactor;
                float y0 = (Mathf.Min(sz * bMin, sz * bMax) + acMapZOffset) / acMapScaleFactor;
                float y1 = (Mathf.Max(sz * bMin, sz * bMax) + acMapZOffset) / acMapScaleFactor;

                // Compare projected road bounds against [margin .. W-margin] x [margin .. H-margin]
                float err = Mathf.Abs(x0 - marginX) + Mathf.Abs(x1 - (acMapWidth - marginX)) +
                            Mathf.Abs(y0 - marginY) + Mathf.Abs(y1 - (acMapHeight - marginY));
                float adjErr = err;
                if (!doSwap && Mathf.Approximately(sx, defSignX) && Mathf.Approximately(sz, 1f))
                    adjErr -= 1.5f; // Favor default KN5 reflection when symmetric tracks tie

                if (adjErr < bestTieAdjusted)
                {
                    bestTieAdjusted = adjErr;
                    bestError = err;
                    bestSwap = doSwap;
                    bestSignX = sx;
                    bestSignZ = sz;
                }
            }

            resolvedAcSwapXZ = bestSwap;
            resolvedAcSignX = bestSignX;
            resolvedAcSignZ = bestSignZ;
            Debug.Log($"[W17TrackMap] map.ini calibrated: swapXZ={resolvedAcSwapXZ}, signX={resolvedAcSignX:0}, signZ={resolvedAcSignZ:0}, fitErr={bestError:0.0}px, root={(trackRootTransform != null ? trackRootTransform.name : "World")}");
            return bestError;
        }

        private void AutoComputeTrackBounds()
        {
            if (TryComputeLocalRoadBounds(out Vector2 minXZ, out Vector2 maxXZ))
            {
                worldMinXZ = minXZ;
                worldMaxXZ = maxXZ;
            }
        }

        private void BuildMinimapUi(string mapPath)
        {
            Sprite mapSprite = useMeshGeneratedMap && generatedMapSprite != null
                ? generatedMapSprite
                : LoadSprite(mapPath);
            if (mapSprite == null) mapSprite = LoadSprite(fallbackMapResourcePath);
            if (mapSprite == null) return;

            // Preserve exact non-square aspect ratio of AC map.png so track outline & player dot never distort
            float sprW = Mathf.Max(1f, mapSprite.rect.width);
            float sprH = Mathf.Max(1f, mapSprite.rect.height);
            if (sprW >= sprH)
                renderedMapSizePx = new Vector2(mapSizePx, mapSizePx * (sprH / sprW));
            else
                renderedMapSizePx = new Vector2(mapSizePx * (sprW / sprH), mapSizePx);

            canvasGo = new GameObject("W17_CmrtTrackMapCanvas");
            Canvas canvas = canvasGo.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 45;

            CanvasScaler scaler = canvasGo.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;
            if (allowTapToToggleFullMap)
                canvasGo.AddComponent<GraphicRaycaster>();

            GameObject safeRoot = new GameObject("SafeArea", typeof(RectTransform));
            safeRoot.transform.SetParent(canvasGo.transform, false);
            RectTransform safeRt = safeRoot.GetComponent<RectTransform>();
            Rect sa = Screen.safeArea;
            float sw = Mathf.Max(1f, Screen.width);
            float sh = Mathf.Max(1f, Screen.height);
            safeRt.anchorMin = new Vector2(sa.x / sw, sa.y / sh);
            safeRt.anchorMax = new Vector2((sa.x + sa.width) / sw, (sa.y + sa.height) / sh);
            safeRt.offsetMin = Vector2.zero;
            safeRt.offsetMax = Vector2.zero;

            // Background-LESS square viewport container anchored top-left inside safe area
            GameObject cardGo = new GameObject("CMRT_TrackMap", typeof(RectTransform));
            cardGo.transform.SetParent(safeRoot.transform, false);
            cardRect = cardGo.GetComponent<RectTransform>();
            cardRect.anchorMin = new Vector2(0f, 1f);
            cardRect.anchorMax = new Vector2(0f, 1f);
            cardRect.pivot = new Vector2(0.5f, 0.5f);
            cardRect.anchoredPosition = anchoredPosition;
            cardRect.sizeDelta = new Vector2(mapSizePx, mapSizePx);

            if (allowTapToToggleFullMap)
            {
                Image hitImg = cardGo.AddComponent<Image>();
                hitImg.color = new Color(0f, 0f, 0f, 0f);
                hitImg.raycastTarget = true;
                Button toggleBtn = cardGo.AddComponent<Button>();
                toggleBtn.transition = Selectable.Transition.None;
                toggleBtn.targetGraphic = hitImg;
                toggleBtn.onClick.AddListener(ToggleMapViewMode);
            }

            // Borderless circular clipping mask (disabled automatically in Full Track Map mode)
            GameObject maskGo = new GameObject("MaskViewport", typeof(RectTransform));
            maskGo.transform.SetParent(cardGo.transform, false);
            maskViewportRect = maskGo.GetComponent<RectTransform>();
            maskViewportRect.anchorMin = new Vector2(0.5f, 0.5f);
            maskViewportRect.anchorMax = new Vector2(0.5f, 0.5f);
            maskViewportRect.pivot = new Vector2(0.5f, 0.5f);
            maskViewportRect.sizeDelta = new Vector2(mapSizePx, mapSizePx);

            maskImage = maskGo.AddComponent<Image>();
            Sprite circleMaskSp = LoadSprite("CMRT/cmrt_circle");
            if (circleMaskSp != null)
            {
                maskImage.sprite = circleMaskSp;
                maskImage.preserveAspect = true;
            }
            maskImage.color = Color.white;
            maskImage.raycastTarget = false;
            circularMask = maskGo.AddComponent<Mask>();
            circularMask.showMaskGraphic = false;

            // Rotatable & scalable pivot centered on the car (in follow mode) or track center (in full mode)
            GameObject pivotGo = new GameObject("MapPivot", typeof(RectTransform));
            pivotGo.transform.SetParent(maskGo.transform, false);
            mapPivotRect = pivotGo.GetComponent<RectTransform>();
            mapPivotRect.anchorMin = new Vector2(0.5f, 0.5f);
            mapPivotRect.anchorMax = new Vector2(0.5f, 0.5f);
            mapPivotRect.pivot = new Vector2(0.5f, 0.5f);
            mapPivotRect.sizeDelta = Vector2.zero;
            mapPivotRect.anchoredPosition = Vector2.zero;

            // Pure transparent track outline image inside MapPivot
            GameObject mapGo = new GameObject("TrackOutline", typeof(RectTransform));
            mapGo.transform.SetParent(pivotGo.transform, false);
            mapContainerRect = mapGo.GetComponent<RectTransform>();
            mapContainerRect.anchorMin = new Vector2(0.5f, 0.5f);
            mapContainerRect.anchorMax = new Vector2(0.5f, 0.5f);
            mapContainerRect.pivot = new Vector2(0.5f, 0.5f);
            mapContainerRect.sizeDelta = renderedMapSizePx;

            Image mapImg = mapGo.AddComponent<Image>();
            mapImg.sprite = mapSprite;
            mapImg.color = new Color(0.98f, 0.99f, 1f, 0.94f);
            mapImg.preserveAspect = true;
            mapImg.raycastTarget = false;

            // Subtle thin vector ring around circular viewport (only visible in Zoomed Follow mode)
            GameObject ringGo = new GameObject("BorderRing", typeof(RectTransform));
            ringGo.transform.SetParent(cardGo.transform, false);
            RectTransform ringRt = ringGo.GetComponent<RectTransform>();
            ringRt.anchorMin = new Vector2(0.5f, 0.5f);
            ringRt.anchorMax = new Vector2(0.5f, 0.5f);
            ringRt.pivot = new Vector2(0.5f, 0.5f);
            ringRt.sizeDelta = new Vector2(mapSizePx, mapSizePx);
            borderRingGraphic = ringGo.AddComponent<CmrtArcGraphic>();
            borderRingGraphic.raycastTarget = false;
            borderRingGraphic.SetArc(0f, 360f, 1.8f, new Color(1f, 1f, 1f, 0.24f), 96);

            // Live Player Heading Arrow (always on top of the outline, locked at center in Zoomed Follow mode)
            GameObject dotGo = new GameObject("PlayerMarker", typeof(RectTransform));
            dotGo.transform.SetParent(cardGo.transform, false);
            playerDotRect = dotGo.GetComponent<RectTransform>();
            playerDotRect.anchorMin = new Vector2(0.5f, 0.5f);
            playerDotRect.anchorMax = new Vector2(0.5f, 0.5f);
            playerDotRect.pivot = new Vector2(0.5f, 0.5f);
            playerDotRect.sizeDelta = new Vector2(18f, 18f);

            Image dotImg = dotGo.AddComponent<Image>();
            Sprite arrowSp = LoadSprite("CMRT/arrow");
            if (arrowSp != null)
            {
                dotImg.sprite = arrowSp;
                dotImg.preserveAspect = true;
            }
            else if (circleMaskSp != null)
            {
                dotImg.sprite = circleMaskSp;
            }
            dotImg.color = new Color(0.00f, 0.88f, 0.78f, 1f);
            dotImg.raycastTarget = false;
            Outline dotOutline = dotGo.AddComponent<Outline>();
            dotOutline.effectColor = new Color(0f, 0f, 0f, 0.85f);
            dotOutline.effectDistance = new Vector2(1.2f, -1.2f);

            zoomScaleComputed = false;
            hasInitPivotAngle = false;
            ApplyViewModeChrome();
        }

        private Sprite LoadSprite(string resourcePath)
        {
            if (string.IsNullOrEmpty(resourcePath)) return null;
            Sprite sp = Resources.Load<Sprite>(resourcePath);
            if (sp != null) return sp;
            Texture2D tex = Resources.Load<Texture2D>(resourcePath);
            if (tex == null) return null;
            Sprite created = Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f), 100f);
            createdFallbackSprites.Add(created);
            return created;
        }
    }
}
