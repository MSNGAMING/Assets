using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Aether.Pipeline
{
    /// <summary>
    /// 8-step aggressive distance LOD & shadow-casting optimizer for 20-car mobile grids.
    /// Keeps the hero/player vehicle at full Ultra fidelity while progressively culling small
    /// trim meshes, dynamic shadow casting, and high-frequency decals on distant pack cars
    /// with zero per-frame GC allocations.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class AetherVehicleLodOptimizer : MonoBehaviour
    {
        [Header("Vehicle Role")]
        [SerializeField] private bool isHeroPlayerVehicle = true;
        [SerializeField] private Transform viewerCamera;

        [Header("Distance Thresholds (Meters, Scaled by QualitySettings.lodBias)")]
        [SerializeField] private float fullDetailMaxM = 28f;
        [SerializeField] private float disableMinorTrimM = 60f;
        [SerializeField] private float disableRealTimeShadowsM = 85f;
        [SerializeField] private float cullNonEssentialM = 180f;
        [SerializeField] private float fullCullM = 450f;

        private readonly List<Renderer> primaryBodyRenderers = new List<Renderer>(16);
        private readonly List<Renderer> silhouetteMidRenderers = new List<Renderer>(16);
        private readonly List<Renderer> minorTrimRenderers = new List<Renderer>(32);
        private readonly List<Renderer> allRenderers = new List<Renderer>(48);
        private int currentLodStep = -1;

        public int CurrentLodStep => currentLodStep;

        private void Awake()
        {
            if (GetComponentInParent<Aether.Driving.AetherVehiclePhysics>() != null ||
                GetComponentInChildren<Aether.Driving.AetherVehiclePhysics>(true) != null)
            {
                isHeroPlayerVehicle = true;
            }
            CacheRenderers();
        }

        private static bool IsExcludedManagedRenderer(string lowerName)
        {
            return lowerName.Contains("collider") ||
                   lowerName.StartsWith("rim_blur") ||
                   lowerName.Contains("_blur") ||
                   lowerName.Contains("w17_mirrorglass") ||
                   lowerName.Contains("cockpit_lr");
        }

        public void CacheRenderers()
        {
            primaryBodyRenderers.Clear();
            silhouetteMidRenderers.Clear();
            minorTrimRenderers.Clear();
            allRenderers.Clear();

            Renderer[] found = GetComponentsInChildren<Renderer>(includeInactive: true);
            bool hasCockpitHr = false;
            for (int i = 0; i < found.Length; i++)
            {
                if (found[i] != null && found[i].gameObject.name.Equals("COCKPIT_HR", System.StringComparison.OrdinalIgnoreCase))
                {
                    hasCockpitHr = true;
                    break;
                }
            }

            for (int i = 0; i < found.Length; i++)
            {
                Renderer r = found[i];
                if (r == null) continue;
                if (r is ParticleSystemRenderer || r is TrailRenderer) continue;

                // Never re-enable intentionally disabled renderers (collider shells, blurred rims, COCKPIT_LR when COCKPIT_HR exists, mirror quads)
                string low = r.gameObject.name.ToLowerInvariant();
                if (!r.enabled || low.Contains("collider") || low.Contains("rim_blur") || low.Contains("w17_mirrorglass") || (hasCockpitHr && low == "cockpit_lr"))
                    continue;

                allRenderers.Add(r);
                float radius = r.bounds.extents.magnitude;
                bool isSilhouetteMid = low.Contains("driver") || low.Contains("helmet") || low.Contains("halo") || low.Contains("wing");
                bool isMinor = !isSilhouetteMid && (
                               radius < 0.24f ||
                               low.Contains("bolt") || low.Contains("screw") || low.Contains("caliper") ||
                               low.Contains("disc") || low.Contains("mirror") || low.Contains("antenna") ||
                               low.Contains("pitot") || low.Contains("decal") || low.Contains("cockpit") ||
                               low.Contains("steering"));

                if (isSilhouetteMid) silhouetteMidRenderers.Add(r);
                else if (isMinor) minorTrimRenderers.Add(r);
                else primaryBodyRenderers.Add(r);
            }

            currentLodStep = -1;
        }

        private void LateUpdate()
        {
            if (isHeroPlayerVehicle)
            {
                if (currentLodStep != 0) ApplyLodStep(0);
                return;
            }

            if (viewerCamera == null)
            {
                if (Camera.main == null) return;
                viewerCamera = Camera.main.transform;
            }

            float lodBias = Mathf.Max(1.0f, QualitySettings.lodBias);
            float distM = Vector3.Distance(transform.position, viewerCamera.position) / lodBias;

            int step;
            if (distM <= fullDetailMaxM) step = 0;
            else if (distM <= disableMinorTrimM) step = 1;
            else if (distM <= disableRealTimeShadowsM) step = 2;
            else if (distM <= cullNonEssentialM) step = 3;
            else if (distM <= fullCullM) step = 4;
            else step = 5;

            if (step != currentLodStep)
                ApplyLodStep(step);
        }

        private void ApplyLodStep(int step)
        {
            currentLodStep = step;

            bool showPrimary = step <= 4;
            bool showSilhouetteMid = step <= 3;
            bool showMinor = step <= 1;
            ShadowCastingMode primaryShadow = step <= 2 ? ShadowCastingMode.On : ShadowCastingMode.Off;
            ShadowCastingMode midShadow = step <= 1 ? ShadowCastingMode.On : ShadowCastingMode.Off;
            ShadowCastingMode minorShadow = step == 0 ? ShadowCastingMode.On : ShadowCastingMode.Off;

            for (int i = 0; i < primaryBodyRenderers.Count; i++)
            {
                Renderer r = primaryBodyRenderers[i];
                if (r == null || IsExcludedManagedRenderer(r.gameObject.name.ToLowerInvariant())) continue;
                r.enabled = showPrimary;
                r.shadowCastingMode = primaryShadow;
            }

            for (int i = 0; i < silhouetteMidRenderers.Count; i++)
            {
                Renderer r = silhouetteMidRenderers[i];
                if (r == null || IsExcludedManagedRenderer(r.gameObject.name.ToLowerInvariant())) continue;
                r.enabled = showSilhouetteMid;
                r.shadowCastingMode = midShadow;
            }

            for (int i = 0; i < minorTrimRenderers.Count; i++)
            {
                Renderer r = minorTrimRenderers[i];
                if (r == null || IsExcludedManagedRenderer(r.gameObject.name.ToLowerInvariant())) continue;
                r.enabled = showMinor;
                r.shadowCastingMode = minorShadow;
            }
        }
    }

    /// <summary>
    /// Data-driven vehicle hardpoint & attachment locator registry (car-name-agnostic).
    /// Auto-discovers exhausts, titanium plank spark emitters, rain lights, headlights,
    /// driver eye, mirrors, and wheel hubs once on Awake for zero-GC runtime queries.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class AetherHardpointRegistry : MonoBehaviour
    {
        public Transform ExhaustLeft { get; private set; }
        public Transform ExhaustRight { get; private set; }
        public Transform PlankSparkAnchor { get; private set; }
        public Transform RainLightAnchor { get; private set; }
        public Transform HeadlightLeft { get; private set; }
        public Transform HeadlightRight { get; private set; }
        public Transform DriverEyeAnchor { get; private set; }
        public Transform MirrorLeft { get; private set; }
        public Transform MirrorRight { get; private set; }

        private void Awake()
        {
            ResolveHardpoints();
        }

        public void ResolveHardpoints()
        {
            Transform[] children = GetComponentsInChildren<Transform>(includeInactive: true);
            for (int i = 0; i < children.Length; i++)
            {
                Transform t = children[i];
                string n = t.name.ToLowerInvariant();

                if (ExhaustLeft == null && (n.Contains("exhaust_l") || n.Contains("exhaustl") || n == "exhaust"))
                    ExhaustLeft = t;
                else if (ExhaustRight == null && (n.Contains("exhaust_r") || n.Contains("exhaustr")))
                    ExhaustRight = t;
                else if (PlankSparkAnchor == null && (n.Contains("plank") || n.Contains("spark") || n.Contains("skidblock")))
                    PlankSparkAnchor = t;
                else if (RainLightAnchor == null && (n.Contains("rainlight") || n.Contains("rain_light") || n.Contains("rear_light")))
                    RainLightAnchor = t;
                else if (HeadlightLeft == null && (n.Contains("headlight_l") || n.Contains("headlightl")))
                    HeadlightLeft = t;
                else if (HeadlightRight == null && (n.Contains("headlight_r") || n.Contains("headlightr")))
                    HeadlightRight = t;
                else if (DriverEyeAnchor == null && (n.Contains("drivereye") || n.Contains("cockpit_cam") || n.Contains("helmet")))
                    DriverEyeAnchor = t;
                else if (MirrorLeft == null && (n.Contains("mirror_l") || n.Contains("mirrorl")))
                    MirrorLeft = t;
                else if (MirrorRight == null && (n.Contains("mirror_r") || n.Contains("mirrorr")))
                    MirrorRight = t;
            }
        }

        public Vector3 GetWorldExhaustPosition(bool rightSide = false)
        {
            Transform target = rightSide ? (ExhaustRight ?? ExhaustLeft) : (ExhaustLeft ?? ExhaustRight);
            if (target != null) return target.position;
            return transform.TransformPoint(new Vector3(rightSide ? 0.14f : -0.14f, 0.34f, -2.35f));
        }

        public Vector3 GetWorldPlankSparkPosition()
        {
            if (PlankSparkAnchor != null) return PlankSparkAnchor.position;
            return transform.TransformPoint(new Vector3(0f, 0.04f, -1.15f));
        }
    }
}
