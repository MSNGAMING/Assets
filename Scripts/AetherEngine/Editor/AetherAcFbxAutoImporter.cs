#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using Aether.Driving;
using Aether.Pipeline;
using Aether.Sim;

namespace Aether.EditorTools
{
    /// <summary>
    /// 1:1 Kunos Assetto Corsa (ksEditor / .kn5 -> FBX) Naming Convention Auto-Processor for Project Aether Engine v3.2.
    /// Automatically recognizes & wires every official Kunos AC track and car convention in one click:
    ///
    /// TRACK CONVENTIONS (Kunos ksEditor + surfaces.ini):
    ///   - Leading digit [1-9] = Physical collidable mesh (non-convex MeshCollider, TrackSurface/TrackBarrier layer)
    ///       1ROAD* / 1ASPHALT*     -> Main asphalt (FRICTION=0.98, IS_VALID_TRACK=1)
    ///       1PIT* / 1PITLANE*      -> Pitlane surface (FRICTION=0.95, IS_PITLANE=1)
    ///       1KERB* / 1CURB*        -> Kerb surface (FRICTION=0.92, VIBRATION_GAIN=0.12)
    ///       1ASTRO*                -> Astroturf verge (FRICTION=0.72, IS_VALID_TRACK=0)
    ///       1GRASS* / 1VERGE*      -> Grass runoff (FRICTION=0.60, DIRT=1.0, VIB=0.20)
    ///       1SAND* / 1GRAVEL*      -> Gravel trap (FRICTION=0.78, DAMPING=0.16, DIRT=1.0)
    ///       1CONCRETE* / 1RUNOFF*  -> Concrete/asphalt runoff
    ///       1WALL* / 1BARRIER*     -> Zero-friction TrackBarrier (1WALL* renderers auto-hidden per Kunos invisible wall spec)
    ///   - Leading digit '0' or non-digit = Pure visual mesh (no collider, BatchingStatic stripped for 90% frustum culling)
    ///   - AC_POBJECT_*             -> Dynamic knockable physics prop (brake boards, cones, bollards -> convex collider + sleeping RB)
    ///   - AC_TIME_0_L/R, 1_L/R...  -> Invisible BoxCollider timing gates (StartFinish_Trigger, Sector1_Trigger, Sector2_Trigger)
    ///   - AC_AB_START/FINISH_L/R   -> Point-to-point A-to-B stage start/finish timing triggers
    ///   - AC_START_*, AC_PIT_*, AC_HOTLAP_*, AC_CREW_*, AC_AUDIO_*, AC_OPEN_* -> Hidden non-collidable markers
    ///
    /// CAR CONVENTIONS (Kunos AC Car Pipeline):
    ///   - WHEEL_LF/RF/LR/RR        -> Spinning + steering wheel root
    ///   - RIM_LF/RF/LR/RR & RIM_BLUR_LF/RF/LR/RR -> High-RPM blurred rim swap (RIM_BLUR_* hidden at rest)
    ///   - SUSP_LF/RF/LR/RR, HUB_LF/RF/LR/RR, CALIPER_LF/RF/LR/RR -> Non-spinning steering/travel uprights
    ///   - DISC_LF/RF/LR/RR         -> Thermal brake discs
    ///   - STEER_HR & STEER_LR      -> Synced 1:1 steering wheel rotation
    ///   - COCKPIT_HR & COCKPIT_LR  -> Prevents double-cockpit z-fighting by disabling COCKPIT_LR when COCKPIT_HR is present
    ///   - COLLIDER / COLLIDER_MESH -> Kunos low-poly collision shell hidden from rendering
    ///   - Strips concave dynamic MeshColliders & StaticEditorFlags from all car children (zero Unity Rigidbody errors)
    /// </summary>
    public static class AetherAcFbxAutoImporter
    {
        public static bool IsAcHelperMarkerName(string upperName)
        {
            if (string.IsNullOrEmpty(upperName)) return false;
            return upperName.StartsWith("AC_START") || upperName.StartsWith("AC_PIT") ||
                   upperName.StartsWith("AC_HOTLAP") || upperName.StartsWith("AC_TIME") ||
                   upperName.StartsWith("AC_AB_") || upperName.StartsWith("AC_CREW") ||
                   upperName.StartsWith("AC_AUDIO") || upperName.StartsWith("AC_OPEN_") ||
                   upperName.StartsWith("STARTFINISH_TRIGGER") || upperName.StartsWith("SECTOR1_TRIGGER") ||
                   upperName.StartsWith("SECTOR2_TRIGGER") || upperName.StartsWith("SECTOR3_TRIGGER");
        }

        private static int HideHelperMarkerObject(Transform t)
        {
            int hidden = 0;
            foreach (Renderer r in t.GetComponentsInChildren<Renderer>(true))
            {
                if (r != null && r.enabled)
                {
                    Undo.RecordObject(r, "Hide AC Helper Cube");
                    r.enabled = false;
                    r.shadowCastingMode = ShadowCastingMode.Off;
                    hidden++;
                }
            }
            // Strip any non-trigger solid colliders on AC_START/AC_PIT/AC_TIME cubes so cars never collide with them
            foreach (Collider c in t.GetComponentsInChildren<Collider>(true))
            {
                if (c != null && !c.isTrigger)
                    Undo.DestroyObjectImmediate(c);
            }
            return hidden;
        }

        public static int HideAcHelperMarkerRenderersInActiveScene()
        {
            int hidden = 0;
            foreach (GameObject root in EditorSceneManager.GetActiveScene().GetRootGameObjects())
            {
                foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
                {
                    if (t == null) continue;
                    string u = t.name.Trim().ToUpperInvariant();
                    if (IsAcHelperMarkerName(u))
                        hidden += HideHelperMarkerObject(t);
                }
            }
            return hidden;
        }

        public static Transform FindAcTrackRootInActiveScene(Transform excludeCarRoot = null)
        {
            Transform best = null;
            int bestScore = 0;
            foreach (GameObject root in EditorSceneManager.GetActiveScene().GetRootGameObjects())
            {
                if (root == null) continue;
                if (excludeCarRoot != null && (root.transform == excludeCarRoot || excludeCarRoot.IsChildOf(root.transform)))
                    continue;
                if (root.GetComponent<Canvas>() != null || root.GetComponent<Camera>() != null || root.GetComponent<Light>() != null)
                    continue;

                int score = 0;
                foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
                {
                    string raw = t.name.Trim();
                    string u = raw.ToUpperInvariant();
                    if (raw.Length >= 2 && char.IsDigit(raw[0]) && raw[0] != '0' &&
                        (u.Contains("ROAD") || u.Contains("KERB") || u.Contains("GRASS") || u.Contains("WALL") || u.Contains("PIT") || u.Contains("SAND") || u.Contains("GRAVEL")))
                    {
                        score += 10;
                    }
                    else if (u.StartsWith("AC_START") || u.StartsWith("AC_TIME_") || u.StartsWith("AC_PIT_"))
                    {
                        score += 15;
                    }
                    else if (u.Contains("MAIN_ASPHALT") || u.Contains("TRACK_BARRIERS"))
                    {
                        score += 8;
                    }
                }

                if (score > bestScore)
                {
                    bestScore = score;
                    best = root.transform;
                }
            }
            return best;
        }

        /// <summary>
        /// Applies 1:1 Kunos AC Car Pipeline hierarchy rules to any converted .kn5 / FBX car prefab in the scene.
        /// </summary>
        public static string AutoConfigureAcCarInScene(Transform carRoot)
        {
            if (carRoot == null) return "No car root";

            int blurHidden = 0, colliderShellsHidden = 0, concaveStripped = 0, cockpitLrHidden = 0;
            bool hasCockpitHr = false;

            foreach (Transform t in carRoot.GetComponentsInChildren<Transform>(true))
            {
                if (t == null) continue;
                string u = t.name.Trim().ToUpperInvariant();
                if (u == "COCKPIT_HR") hasCockpitHr = true;
            }

            foreach (Transform t in carRoot.GetComponentsInChildren<Transform>(true))
            {
                if (t == null) continue;
                // 1. Strip StaticEditorFlags from car root & all moving car children (prevents Unity 6 Play Mode batching loss!)
                if (GameObjectUtility.GetStaticEditorFlags(t.gameObject) != 0)
                    GameObjectUtility.SetStaticEditorFlags(t.gameObject, 0);
                if (t == carRoot) continue;
                string u = t.name.Trim().ToUpperInvariant();

                // 2. Strip non-convex MeshColliders under dynamic Rigidbody car (eliminates Unity concave collider errors)
                MeshCollider mc = t.GetComponent<MeshCollider>();
                if (mc != null && !mc.convex)
                {
                    Undo.DestroyObjectImmediate(mc);
                    concaveStripped++;
                }

                // 3. Hide Kunos low-poly collision shell meshes (COLLIDER, COLLIDER_MESH, 1COLLIDER)
                if (u == "COLLIDER" || u == "COLLIDER_MESH" || u == "1COLLIDER" || u.StartsWith("COLLIDER_BODY"))
                {
                    foreach (Renderer r in t.GetComponentsInChildren<Renderer>(true))
                    {
                        if (r != null && r.enabled)
                        {
                            Undo.RecordObject(r, "Hide AC Car Collider Shell");
                            r.enabled = false;
                            colliderShellsHidden++;
                        }
                    }
                }

                // 4. Hide RIM_BLUR_* at rest (AetherVehiclePhysics swaps them in automatically above 42 rad/s)
                if (u.StartsWith("RIM_BLUR"))
                {
                    foreach (Renderer r in t.GetComponentsInChildren<Renderer>(true))
                    {
                        if (r != null && r.enabled)
                        {
                            Undo.RecordObject(r, "Hide RIM_BLUR at rest");
                            r.enabled = false;
                            blurHidden++;
                        }
                    }
                }

                // 5. Prevent COCKPIT_HR / COCKPIT_LR double-interior z-fighting
                if (hasCockpitHr && u == "COCKPIT_LR")
                {
                    foreach (Renderer r in t.GetComponentsInChildren<Renderer>(true))
                    {
                        if (r != null && r.enabled)
                        {
                            Undo.RecordObject(r, "Disable COCKPIT_LR when COCKPIT_HR active");
                            r.enabled = false;
                            cockpitLrHidden++;
                        }
                    }
                }
            }

            return $"AC Car Hierarchy Wired (hid {blurHidden} RIM_BLUR, {colliderShellsHidden} collider shells, {cockpitLrHidden} COCKPIT_LR, stripped {concaveStripped} concave MeshColliders)";
        }

        public static string AutoConfigureAcTrackInScene(Transform trackRoot)
        {
            if (trackRoot == null) return "No track root found.";

            int layerSurface = EnsureLayer("TrackSurface");
            int layerBarrier = EnsureLayer("TrackBarrier");
            int layerTrigger = EnsureLayer("TrackTrigger");
            EnsureLayer("Foliage");
            EnsureLayer("Props");
            EnsureLayer("VFX");
            PhysicsMaterial zeroFric = EnsureZeroFrictionBarrierMat();

            // Guarantee Kunos surfaces.ini runtime lookup table exists on the track root
            AetherTrackSurfaceDatabase surfDb = trackRoot.GetComponent<AetherTrackSurfaceDatabase>();
            if (surfDb == null) surfDb = Undo.AddComponent<AetherTrackSurfaceDatabase>(trackRoot.gameObject);
            surfDb.EnsureDefaultKunosSurfaces();
            EditorUtility.SetDirty(surfDb);

            int roadCols = 0, pitCols = 0, kerbCols = 0, grassCols = 0, gravelCols = 0, wallCols = 0, dynamicProps = 0, visualChunks = 0;
            var timeGates = new Dictionary<int, List<Transform>>();
            var abStart = new List<Transform>();
            var abFinish = new List<Transform>();

            foreach (Transform t in trackRoot.GetComponentsInChildren<Transform>(true))
            {
                if (t == null || t == trackRoot) continue;
                string raw = t.name.Trim();
                string upper = raw.ToUpperInvariant();

                // 1. Detect Kunos AC timing gate & spawn/pit/helper empties (NEVER render helper cubes on track!)
                if (IsAcHelperMarkerName(upper))
                {
                    HideHelperMarkerObject(t);
                    if (upper.StartsWith("AC_TIME_"))
                    {
                        string[] parts = upper.Split('_');
                        if (parts.Length >= 3 && int.TryParse(parts[2], out int gateIdx))
                        {
                            if (!timeGates.TryGetValue(gateIdx, out var list))
                            {
                                list = new List<Transform>();
                                timeGates[gateIdx] = list;
                            }
                            list.Add(t);
                        }
                    }
                    else if (upper.StartsWith("AC_AB_START"))
                    {
                        abStart.Add(t);
                    }
                    else if (upper.StartsWith("AC_AB_FINISH"))
                    {
                        abFinish.Add(t);
                    }
                    continue;
                }

                // 2. Kunos Dynamic Physics Objects (AC_POBJECT_* = cones, brake marker boards, bollards)
                if (upper.StartsWith("AC_POBJECT"))
                {
                    if (t.GetComponent<MeshFilter>() != null)
                    {
                        GameObjectUtility.SetStaticEditorFlags(t.gameObject, 0);
                        MeshCollider oldMc = t.GetComponent<MeshCollider>();
                        if (oldMc != null && !oldMc.convex) Undo.DestroyObjectImmediate(oldMc);
                        BoxCollider bc = t.GetComponent<BoxCollider>();
                        if (bc == null) bc = Undo.AddComponent<BoxCollider>(t.gameObject);
                        Rigidbody propRb = t.GetComponent<Rigidbody>();
                        if (propRb == null) propRb = Undo.AddComponent<Rigidbody>(t.gameObject);
                        if (propRb != null)
                        {
                            propRb.mass = 3.5f;
                            propRb.linearDamping = 0.6f;
                            propRb.angularDamping = 0.8f;
                            propRb.sleepThreshold = 0.25f;
                        }
                        if (layerBarrier >= 0) t.gameObject.layer = layerBarrier;
                        dynamicProps++;
                    }
                    continue;
                }

                MeshFilter mf = t.GetComponent<MeshFilter>();
                MeshRenderer mr = t.GetComponent<MeshRenderer>();
                if (mr != null)
                {
                    // NEVER set BatchingStatic on track meshes (prevents UInt32 vertex explosion in Unity 6 URP/DX12)
                    StaticEditorFlags flags = GameObjectUtility.GetStaticEditorFlags(t.gameObject);
                    Undo.RecordObject(t.gameObject, "Clear BatchingStatic on track mesh");
                    GameObjectUtility.SetStaticEditorFlags(t.gameObject, (flags & ~StaticEditorFlags.BatchingStatic) | StaticEditorFlags.OccludeeStatic);
                    mr.lightProbeUsage = LightProbeUsage.Off;
                    mr.reflectionProbeUsage = ReflectionProbeUsage.Simple;
                }

                if (mf == null || mf.sharedMesh == null) continue;

                // Kunos AC physics prefix check: leading integer != 0 (e.g. 1ROAD, 01ROAD, 10WALL) is collidable; bare '0' prefix (0TREE) is visual-only
                int digitLen = 0;
                while (digitLen < upper.Length && char.IsDigit(upper[digitLen])) digitLen++;
                string strippedUpper = digitLen > 0 ? upper.Substring(digitLen) : upper;
                int prefixVal = 0;
                bool hasLeadingDigits = digitLen > 0 && int.TryParse(upper.Substring(0, digitLen), out prefixVal);
                bool hasKunosPhysicsDigit = hasLeadingDigits && prefixVal > 0;
                bool isExplicitZeroVisual = hasLeadingDigits && prefixVal == 0;
                bool isSurfacesChild = t.parent != null && string.Equals(t.parent.name.Trim(), "Surfaces", StringComparison.OrdinalIgnoreCase);
                bool isWall = upper.Contains("WALL") || upper.Contains("BARRIER") || upper.Contains("GUARDRAIL") ||
                              upper.Contains("ARMCO") || upper.Contains("TYREWALL") || upper.Contains("TECPRO") ||
                              upper.Contains("SAFER") || upper.Contains("CATCHFENCE");
                bool isGravel = upper.Contains("SAND") || upper.Contains("GRAVEL");
                bool isGrass = upper.Contains("GRASS") || upper.Contains("ASTRO") || upper.Contains("FRICTION_ASPHALT") || upper.Contains("FRICTION ASPHALT") || upper.Contains("VERGE");
                bool isRunoff = upper.Contains("RUNOFF") || (!isWall && upper.Contains("CONCRETE"));
                bool isKerb = upper.Contains("KERB") || upper.Contains("CURB");
                bool isPit = upper.Contains("PITLANE") || (hasKunosPhysicsDigit && upper.Contains("PIT"));
                bool isRoad = upper.Contains("MAIN_ASPHALT") || upper.Contains("TRACK_SURFACE") || upper.Contains("TRACK_MAIN") ||
                              strippedUpper.StartsWith("ROAD") || strippedUpper.StartsWith("ASPHALT") ||
                              upper.Contains("ROAD_") || upper.Contains("_ROAD") || upper.Contains("TARMAC");
                bool alreadyTrackSurfaceLayer = layerSurface >= 0 && t.gameObject.layer == layerSurface;

                if (isExplicitZeroVisual)
                {
                    Collider c = t.GetComponent<Collider>();
                    if (c != null) Undo.DestroyObjectImmediate(c);
                    visualChunks++;
                    continue;
                }

                if ((hasKunosPhysicsDigit && isWall) || (hasKunosPhysicsDigit && strippedUpper.StartsWith("WALL")) || upper.Contains("TRACK_BARRIERS"))
                {
                    if (layerBarrier >= 0) t.gameObject.layer = layerBarrier;
                    MeshCollider mc = t.GetComponent<MeshCollider>();
                    if (mc == null) mc = Undo.AddComponent<MeshCollider>(t.gameObject);
                    if (mc == null) continue;
                    mc.enabled = true;
                    if (mc.sharedMesh == null) mc.sharedMesh = mf.sharedMesh;
                    mc.convex = false;
                    mc.sharedMaterial = zeroFric;
                    // Invisible Kunos physics-only walls (1WALL_*, 2WALL_*, 10WALL_*, etc.) shouldn't render
                    if (hasKunosPhysicsDigit && strippedUpper.StartsWith("WALL") && mr != null)
                        mr.enabled = false;
                    wallCols++;
                }
                else if (hasKunosPhysicsDigit || isRoad || isRunoff || isGrass || isGravel || isPit || isKerb || isSurfacesChild || alreadyTrackSurfaceLayer)
                {
                    if (layerSurface >= 0) t.gameObject.layer = layerSurface;
                    MeshCollider mc = t.GetComponent<MeshCollider>();
                    if (mc == null) mc = Undo.AddComponent<MeshCollider>(t.gameObject);
                    if (mc == null) continue;
                    mc.enabled = true;
                    if (mc.sharedMesh == null) mc.sharedMesh = mf.sharedMesh;
                    mc.convex = false;
                    if (mr != null) mr.shadowCastingMode = ShadowCastingMode.Off;

                    if (isGravel) gravelCols++;
                    else if (isGrass) grassCols++;
                    else if (isKerb) kerbCols++;
                    else if (isPit) pitCols++;
                    else roadCols++;
                }
                else
                {
                    // Pure visual chunk: strip any accidental collider and keep spatially chunked for frustum culling!
                    Collider c = t.GetComponent<Collider>();
                    if (c != null) Undo.DestroyObjectImmediate(c);
                    visualChunks++;
                }
            }

            // 3. Auto-generate StartFinish_Trigger & Sector1/2_Trigger from AC_TIME_*_L/R (or AC_AB_START/FINISH) pairs
            if (timeGates.Count == 0 && abStart.Count >= 2)
                timeGates[0] = abStart;
            if (abFinish.Count >= 2 && !timeGates.ContainsKey(1))
                timeGates[1] = abFinish;

            int triggersBuilt = BuildTimingTriggersFromAcGates(trackRoot, timeGates, layerTrigger);

            // 4. Upgrade foliage renderers to Aether/Foliage_URP
            int foliageUpgraded = UpgradeAcFoliage(trackRoot);

            EditorSceneManager.MarkSceneDirty(trackRoot.gameObject.scene);
            return $"AC Track Wired (1:1 Kunos): {roadCols} road, {pitCols} pit, {kerbCols} kerb, {grassCols} grass, {gravelCols} gravel, {wallCols} walls, {dynamicProps} AC_POBJECT props, {visualChunks} frustum-culled visual chunks, {triggersBuilt} AC timing gates, {foliageUpgraded} foliage mats";
        }

        private static int BuildTimingTriggersFromAcGates(
            Transform trackRoot,
            Dictionary<int, List<Transform>> timeGates,
            int layerTrigger)
        {
            if (timeGates.Count == 0) return 0;

            Transform parent = trackRoot.Find("Timing_Triggers");
            if (parent == null)
            {
                GameObject pGo = new GameObject("Timing_Triggers");
                Undo.RegisterCreatedObjectUndo(pGo, "Create AC Timing_Triggers");
                parent = pGo.transform;
                parent.SetParent(trackRoot, false);
            }

            int built = 0;
            LapTimer lapTimer = UnityEngine.Object.FindAnyObjectByType<LapTimer>();

            // Sort gate indices (0 = StartFinish first) so Sector triggers always bind the newly created/resolved LapTimer
            var sortedKeys = new List<int>(timeGates.Keys);
            sortedKeys.Sort();

            for (int ki = 0; ki < sortedKeys.Count; ki++)
            {
                int gateKey = sortedKeys[ki];
                List<Transform> gatePoints = timeGates[gateKey];
                if (gatePoints.Count < 2) continue;
                Transform a = gatePoints[0];
                Transform b = gatePoints[1];
                Vector3 center = 0.5f * (a.position + b.position) + Vector3.up * 2.5f;
                Vector3 span = b.position - a.position;
                Vector3 spanXZ = new Vector3(span.x, 0f, span.z);
                float width = Mathf.Max(14f, span.magnitude + 4f);
                Vector3 forward = spanXZ.sqrMagnitude > 0.01f
                    ? Vector3.Cross(spanXZ.normalized, Vector3.up)
                    : Vector3.forward;
                Quaternion rot = forward.sqrMagnitude > 0.001f
                    ? Quaternion.LookRotation(forward, Vector3.up)
                    : Quaternion.identity;

                string trigName = gateKey == 0 ? "StartFinish_Trigger" : $"Sector{gateKey}_Trigger";
                Transform existing = parent.Find(trigName);
                GameObject go = existing != null ? existing.gameObject : new GameObject(trigName);
                if (existing == null) Undo.RegisterCreatedObjectUndo(go, "Create AC Timing Trigger");
                go.transform.SetParent(parent, true);
                go.transform.SetPositionAndRotation(center, rot);
                if (layerTrigger >= 0) go.layer = layerTrigger;

                BoxCollider bc = go.GetComponent<BoxCollider>();
                if (bc == null) bc = Undo.AddComponent<BoxCollider>(go);
                if (bc != null)
                {
                    bc.isTrigger = true;
                    bc.size = new Vector3(width, 8f, 6.0f);
                }

                if (gateKey == 0)
                {
                    lapTimer = go.GetComponent<LapTimer>();
                    if (lapTimer == null) lapTimer = Undo.AddComponent<LapTimer>(go);
                }
                else
                {
                    SectorTrigger st = go.GetComponent<SectorTrigger>();
                    if (st == null) st = Undo.AddComponent<SectorTrigger>(go);
                    if (st != null)
                    {
                        st.sectorIndex = gateKey - 1;
                        st.lapTimer = lapTimer;
                    }
                }
                built++;
            }
            return built;
        }

        private static int UpgradeAcFoliage(Transform trackRoot)
        {
            Shader foliageShader = Shader.Find("Aether/Foliage_URP");
            if (foliageShader == null) return 0;

            int count = 0;
            foreach (MeshRenderer mr in trackRoot.GetComponentsInChildren<MeshRenderer>(true))
            {
                if (mr == null) continue;
                string n = mr.gameObject.name.ToLowerInvariant();
                if (!n.Contains("tree") && !n.Contains("foliage") && !n.Contains("bush") && !n.Contains("leaf"))
                    continue;
                foreach (Material m in mr.sharedMaterials)
                {
                    if (m == null || m.shader == foliageShader) continue;
                    string path = AssetDatabase.GetAssetPath(m);
                    if (string.IsNullOrEmpty(path) || !path.EndsWith(".mat", StringComparison.OrdinalIgnoreCase)) continue;
                    Texture tex = m.HasProperty("_BaseMap") ? m.GetTexture("_BaseMap") : m.mainTexture;
                    Undo.RecordObject(m, "Upgrade AC Foliage Material");
                    m.shader = foliageShader;
                    if (tex != null) m.SetTexture("_BaseMap", tex);
                    EditorUtility.SetDirty(m);
                    count++;
                }
            }
            if (count > 0) AssetDatabase.SaveAssets();
            return count;
        }

        private static PhysicsMaterial EnsureZeroFrictionBarrierMat()
        {
            const string folder = "Assets/Aether_PhysicsMaterials";
            const string path = folder + "/W17_ZeroFrictionBarrier.physicsMaterial";
            const string legacyPath = "Assets/Resources/W17_ZeroFrictionBarrier.physicMaterial";
            PhysicsMaterial mat = AssetDatabase.LoadAssetAtPath<PhysicsMaterial>(path) ??
                                  AssetDatabase.LoadAssetAtPath<PhysicsMaterial>(legacyPath);
            if (mat != null) return mat;

            if (!AssetDatabase.IsValidFolder(folder))
                AssetDatabase.CreateFolder("Assets", "Aether_PhysicsMaterials");

            mat = new PhysicsMaterial("W17_ZeroFrictionBarrier")
            {
                dynamicFriction = 0f,
                staticFriction = 0f,
                bounciness = 0.05f,
                frictionCombine = PhysicsMaterialCombine.Minimum,
                bounceCombine = PhysicsMaterialCombine.Minimum
            };
            AssetDatabase.CreateAsset(mat, path);
            return mat;
        }

        private static int EnsureLayer(string name)
        {
            int existing = LayerMask.NameToLayer(name);
            if (existing >= 0) return existing;

            UnityEngine.Object[] assets = AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/TagManager.asset");
            if (assets == null || assets.Length == 0)
            {
                Debug.LogWarning($"[AetherAcFbxAutoImporter] Unable to load TagManager.asset to create layer '{name}'.");
                return -1;
            }

            SerializedObject tagManager = new SerializedObject(assets[0]);
            SerializedProperty layersProp = tagManager.FindProperty("layers");
            if (layersProp == null || !layersProp.isArray) return -1;

            // User layers live in indices 8..31
            for (int i = 8; i < layersProp.arraySize; i++)
            {
                SerializedProperty sp = layersProp.GetArrayElementAtIndex(i);
                if (sp != null && string.IsNullOrEmpty(sp.stringValue))
                {
                    sp.stringValue = name;
                    tagManager.ApplyModifiedPropertiesWithoutUndo();
                    AssetDatabase.SaveAssetIfDirty(assets[0]);
                    return i;
                }
            }

            Debug.LogWarning($"[AetherAcFbxAutoImporter] No empty layer slot available in TagManager for '{name}'.");
            return -1;
        }
    }
}
#endif
