using System;
using UnityEngine;
using Aether.Driving;

namespace Aether.Sim
{
    /// <summary>
    /// God-Tier Zero-GC Sim-Grade F1 Driver IK & G-Force Dynamics Controller for Project Aether.
    ///
    /// Designed natively for Blender Rigify 'metarig' armatures (shoulder.L/R -> upper_arm.L/R ->
    /// forearm.L/R -> hand.L/R, spine.003..006) with zero external Animation Rigging package dependency:
    /// - Auto-creates & rest-pose-calibrates W17_Grip_L / W17_Grip_R targets under steering_wheel
    ///   (no Blender grip empties required).
    /// - Analytical Law-of-Cosines 2-Bone Arm IK with rest-pose aim-axis calibration so any Blender
    ///   bone roll works cleanly without flipped elbows or hyper-extension snaps.
    /// - Dynamic cockpit-aware elbow pole hints + natural clavicle/shoulder follow at high steering lock.
    /// - Optional forearm twist distribution (forearm.R.001 / forearm.L.001) to prevent sleeve pinching.
    /// - Critically damped spring-mass G-Force Helmet/Neck dynamics (Lateral G headrest lean,
    ///   5G braking nod, apex look-into-corner yaw, high-speed/kerb buffeting).
    /// - Crisp gear-shift paddle micro-twitch on right hand (upshift) and left hand (downshift).
    /// </summary>
    [DefaultExecutionOrder(115)]
    public class W17DriverIKController : MonoBehaviour
    {
        [Header("Core References (Auto-Wired)")]
        [SerializeField] private AetherVehiclePhysics vehiclePhysics;
        [SerializeField] private Transform steeringWheel;
        [SerializeField] private Transform driverRoot;

        [Header("Auto-Generated Wheel Grip Targets")]
        [SerializeField] private Transform leftGripTarget;
        [SerializeField] private Transform rightGripTarget;
        [SerializeField] private Vector3 leftGripLocalOffset = Vector3.zero;
        [SerializeField] private Vector3 rightGripLocalOffset = Vector3.zero;
        [SerializeField] private Vector3 leftHandRotationOffsetEuler = Vector3.zero;
        [SerializeField] private Vector3 rightHandRotationOffsetEuler = Vector3.zero;

        [Header("Left Arm Rigify Bones")]
        [SerializeField] private Transform leftShoulder;
        [SerializeField] private Transform leftUpperArm;
        [SerializeField] private Transform leftForearm;
        [SerializeField] private Transform leftForearmTwist;
        [SerializeField] private Transform leftHand;

        [Header("Right Arm Rigify Bones")]
        [SerializeField] private Transform rightShoulder;
        [SerializeField] private Transform rightUpperArm;
        [SerializeField] private Transform rightForearm;
        [SerializeField] private Transform rightForearmTwist;
        [SerializeField] private Transform rightHand;

        [Header("Spine, Neck & Helmet Bones")]
        [SerializeField] private Transform upperChestBone; // spine.003 / spine.004
        [SerializeField] private Transform neckBone;       // spine.005
        [SerializeField] private Transform headBone;       // spine.006

        [Header("Arm IK & Ergonomics Tuning")]
        [Range(0f, 1f)] [SerializeField] private float ikWeight = 1f;
        [Range(0f, 1f)] [SerializeField] private float handRotationWeight = 1f;
        [Range(0f, 15f)] [SerializeField] private float maxClavicleFollowDeg = 7.5f;
        [Range(0f, 1f)] [SerializeField] private float forearmTwistShare = 0.45f;
        [SerializeField] private Vector3 elbowPoleOutDownBack = new Vector3(0.36f, -0.26f, -0.22f);
        [Range(0.92f, 0.998f)] [SerializeField] private float maxArmExtensionRatio = 0.992f;

        [Header("Sim G-Force Head & Apex-Look Dynamics")]
        [SerializeField] private bool enableHeadDynamics = true;
        [Range(0f, 25f)] [SerializeField] private float maxApexLookYawDeg = 15f;
        [Range(0f, 16f)] [SerializeField] private float maxLateralGRollDeg = 10.5f;
        [Range(0f, 14f)] [SerializeField] private float maxLongitudinalGPitchDeg = 8.5f;
        [Range(0f, 6f)] [SerializeField] private float maxUpperTorsoRollDeg = 2.4f;
        [Range(4f, 24f)] [SerializeField] private float headSpringStiffness = 14f;
        [Range(0.4f, 1.4f)] [SerializeField] private float headSpringDampingRatio = 0.85f;
        [Range(0f, 2.5f)] [SerializeField] private float kerbAndAeroBuffetDeg = 0.9f;

        [Header("Gear-Shift Paddle Impulse")]
        [SerializeField] private bool enablePaddleShiftTwitch = true;
        [Range(0f, 12f)] [SerializeField] private float paddleTwitchDeg = 5.5f;
        [Range(0.05f, 0.25f)] [SerializeField] private float paddleTwitchDuration = 0.11f;

        [Header("Debug Gizmos")]
        [SerializeField] private bool drawSceneGizmos = true;

        // Cached rest-pose geometry so IK works on ANY Blender Rigify bone roll
        private struct ArmCache
        {
            public bool Valid;
            public float UpperLen;
            public float LowerLen;
            public Quaternion ShoulderRestLocalRot;
            public Quaternion UpperRestLocalRot;
            public Quaternion LowerRestLocalRot;
            public Quaternion ForearmTwistRestLocalRot;
            public Quaternion HandRestLocalRot;

            // Local-space direction from bone pivot to child bone pivot in rest pose
            public Vector3 UpperAimAxisLocal;
            public Vector3 LowerAimAxisLocal;
            // Local-space bend-plane normal (perpendicular to aim axis) in rest pose
            public Vector3 UpperBendHintAxisLocal;
            public Vector3 LowerBendHintAxisLocal;

            // Hand-to-grip rest-pose rotation delta so curled fingers stay aligned with the wheel rim
            public Quaternion GripToHandLocalRot;
        }

        private ArmCache leftArm;
        private ArmCache rightArm;

        private Quaternion chestRestLocalRot;
        private Quaternion neckRestLocalRot;
        private Quaternion headRestLocalRot;
        private bool spineRestCaptured;

        // Critically damped 2nd-order spring state for head/helmet motion (Pitch, Yaw, Roll in deg)
        private Vector3 headAnglesDeg;
        private Vector3 headAnglesVel;

        // Gear shift twitch state
        private int lastGear = int.MinValue;
        private float leftShiftTimer;
        private float rightShiftTimer;
        private float buffetPhase;

        private bool isCalibrated;

        public bool IsRigReady => leftArm.Valid && rightArm.Valid && leftGripTarget != null && rightGripTarget != null;

        private void Awake()
        {
            if (vehiclePhysics == null)
                vehiclePhysics = GetComponentInParent<AetherVehiclePhysics>(); if (vehiclePhysics == null) vehiclePhysics = GetComponent<AetherVehiclePhysics>();

            if (steeringWheel == null)
                steeringWheel = FindTransformFuzzy(transform, new[] { "STEER_HR", "STEER_LR", "steering_wheel", "steer_wheel", "steeringwheel", "wheel_steering" });

            if (leftUpperArm == null || rightUpperArm == null || headBone == null)
                AutoDiscoverRigifyBones(transform);

            EnsureGripTargetsExist(calibrateFromCurrentPose: true);
            CalibrateRestPose();
        }

        private void LateUpdate()
        {
            if (!isCalibrated)
            {
                if (leftUpperArm != null && rightUpperArm != null)
                    CalibrateRestPose();
                else
                    return;
            }

            if (Time.timeScale <= 0.01f) return;
            float dt = Mathf.Clamp(Time.deltaTime, 0.0001f, 0.05f);

            // 1. Update gear-shift paddle twitch timers
            UpdatePaddleShiftState(dt);

            // 2. Solve G-Force Head, Neck & Upper Torso Dynamics FIRST (so shoulders sit at updated chest pose)
            if (enableHeadDynamics && spineRestCaptured)
            {
                SolveHeadAndTorsoDynamics(dt);
            }

            // 3. Solve Left & Right 2-Bone Arm IK to the rotating steering wheel grip targets
            if (ikWeight > 0.001f && steeringWheel != null)
            {
                float steerNorm = vehiclePhysics != null ? Mathf.Clamp(vehiclePhysics.Steering, -1f, 1f) : 0f;

                if (leftArm.Valid && leftGripTarget != null)
                {
                    SolveArmIK(
                        isLeft: true,
                        shoulder: leftShoulder,
                        upper: leftUpperArm,
                        lower: leftForearm,
                        twist: leftForearmTwist,
                        hand: leftHand,
                        gripTarget: leftGripTarget,
                        gripOffsetLocal: leftGripLocalOffset,
                        handRotOffsetEuler: leftHandRotationOffsetEuler,
                        shiftTwitchWeight: leftShiftTimer > 0f ? Mathf.Sin((leftShiftTimer / paddleTwitchDuration) * Mathf.PI) : 0f,
                        steerNorm: steerNorm,
                        cache: leftArm
                    );
                }

                if (rightArm.Valid && rightGripTarget != null)
                {
                    SolveArmIK(
                        isLeft: false,
                        shoulder: rightShoulder,
                        upper: rightUpperArm,
                        lower: rightForearm,
                        twist: rightForearmTwist,
                        hand: rightHand,
                        gripTarget: rightGripTarget,
                        gripOffsetLocal: rightGripLocalOffset,
                        handRotOffsetEuler: rightHandRotationOffsetEuler,
                        shiftTwitchWeight: rightShiftTimer > 0f ? Mathf.Sin((rightShiftTimer / paddleTwitchDuration) * Mathf.PI) : 0f,
                        steerNorm: steerNorm,
                        cache: rightArm
                    );
                }
            }
        }

        /// <summary>
        /// Called by W17OneClickSetupTool (Step 1) or from the Inspector context menu to discover
        /// the Rigify metarig bones and auto-create calibrated W17_Grip_L / W17_Grip_R wheel targets.
        /// </summary>
        [ContextMenu("Auto-Wire Rigify Bones & Wheel Grips")]
        public string AutoWireFromCarHierarchy(Transform carRoot = null, AetherVehiclePhysics physics = null, Transform steerWheel = null)
        {
            Transform root = carRoot != null ? carRoot : transform;
            if (physics != null) vehiclePhysics = physics;
            else if (vehiclePhysics == null) { vehiclePhysics = root.GetComponentInParent<AetherVehiclePhysics>(); if (vehiclePhysics == null) vehiclePhysics = root.GetComponent<AetherVehiclePhysics>(); }

            if (steerWheel != null) steeringWheel = steerWheel;
            else if (steeringWheel == null) steeringWheel = FindTransformFuzzy(root, new[] { "STEER_HR", "STEER_LR", "steering_wheel", "steer_wheel", "steeringwheel" });

            AutoDiscoverRigifyBones(root);
            EnsureGripTargetsExist(calibrateFromCurrentPose: true);
            CalibrateRestPose();

            int foundBones = 0;
            if (leftUpperArm != null) foundBones++;
            if (leftForearm != null) foundBones++;
            if (leftHand != null) foundBones++;
            if (rightUpperArm != null) foundBones++;
            if (rightForearm != null) foundBones++;
            if (rightHand != null) foundBones++;
            if (neckBone != null) foundBones++;
            if (headBone != null) foundBones++;

            if (foundBones == 0)
                return "No driver metarig bones found yet (auto-binds once rigged driver is placed under car)";

            return $"Wired {foundBones}/8 core Rigify bones + auto-calibrated W17_Grip_L/R on {(steeringWheel != null ? steeringWheel.name : "missing wheel")}";
        }

        /// <summary>
        /// Hides or shows the driver's head/helmet renderers (useful for inside-visor helmet cam).
        /// </summary>
        public void SetHelmetVisible(bool visible)
        {
            if (headBone == null) return;
            Renderer[] rends = headBone.GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < rends.Length; i++)
            {
                if (rends[i] != null) rends[i].enabled = visible;
            }
        }

        private void AutoDiscoverRigifyBones(Transform root)
        {
            driverRoot = FindTransformFuzzy(root, new[] { "metarig", "driver_rig", "driver_armature", "driver" });
            Transform searchRoot = driverRoot != null ? driverRoot : root;

            leftShoulder = FindBoneExactOrFuzzy(searchRoot, new[] { "shoulder.L", "clavicle.L", "LeftShoulder" });
            leftUpperArm = FindBoneExactOrFuzzy(searchRoot, new[] { "upper_arm.L", "upperarm.L", "LeftArm", "LeftUpperArm" });
            leftForearm = FindBoneExactOrFuzzy(searchRoot, new[] { "forearm.L", "lower_arm.L", "LeftForeArm" });
            leftForearmTwist = FindBoneExactOrFuzzy(searchRoot, new[] { "forearm.L.001", "forearm_twist.L" });
            leftHand = FindBoneExactOrFuzzy(searchRoot, new[] { "hand.L", "wrist.L", "LeftHand" });

            rightShoulder = FindBoneExactOrFuzzy(searchRoot, new[] { "shoulder.R", "clavicle.R", "RightShoulder" });
            rightUpperArm = FindBoneExactOrFuzzy(searchRoot, new[] { "upper_arm.R", "upperarm.R", "RightArm", "RightUpperArm" });
            rightForearm = FindBoneExactOrFuzzy(searchRoot, new[] { "forearm.R", "lower_arm.R", "RightForeArm" });
            rightForearmTwist = FindBoneExactOrFuzzy(searchRoot, new[] { "forearm.R.001", "forearm_twist.R" });
            rightHand = FindBoneExactOrFuzzy(searchRoot, new[] { "hand.R", "wrist.R", "RightHand" });

            upperChestBone = FindBoneExactOrFuzzy(searchRoot, new[] { "spine.003", "spine.004", "UpperChest", "Chest" });
            neckBone = FindBoneExactOrFuzzy(searchRoot, new[] { "spine.005", "neck", "Neck" });
            headBone = FindBoneExactOrFuzzy(searchRoot, new[] { "spine.006", "head", "Head" });
        }

        private void EnsureGripTargetsExist(bool calibrateFromCurrentPose)
        {
            if (steeringWheel == null) return;

            if (leftGripTarget == null)
            {
                Transform existingL = steeringWheel.Find("W17_Grip_L");
                if (existingL != null)
                {
                    leftGripTarget = existingL;
                }
                else
                {
                    GameObject goL = new GameObject("W17_Grip_L");
                    goL.transform.SetParent(steeringWheel, false);
                    leftGripTarget = goL.transform;
                    PlaceGripTargetIntelligently(leftGripTarget, leftHand, isLeft: true, calibrateFromCurrentPose);
                }
            }

            if (rightGripTarget == null)
            {
                Transform existingR = steeringWheel.Find("W17_Grip_R");
                if (existingR != null)
                {
                    rightGripTarget = existingR;
                }
                else
                {
                    GameObject goR = new GameObject("W17_Grip_R");
                    goR.transform.SetParent(steeringWheel, false);
                    rightGripTarget = goR.transform;
                    PlaceGripTargetIntelligently(rightGripTarget, rightHand, isLeft: false, calibrateFromCurrentPose);
                }
            }
        }

        private void PlaceGripTargetIntelligently(Transform grip, Transform handBone, bool isLeft, bool calibrateFromCurrentPose)
        {
            // If the Blender driver is ALREADY seated with hands gripping the steering wheel (within 38 cm of wheel center),
            // capture the exact millimeter rest-pose hand transform in steering_wheel local space!
            if (calibrateFromCurrentPose && handBone != null)
            {
                float distToWheel = Vector3.Distance(handBone.position, steeringWheel.position);
                if (distToWheel < 0.38f)
                {
                    grip.position = handBone.position;
                    grip.rotation = handBone.rotation;
                    return;
                }
            }

            // Fallback for T-pose / unposed driver: compute F1 butterfly wheel rim grip point (~280mm diameter -> ±0.135m X)
            float halfWidth = 0.135f;
            Renderer wheelRend = steeringWheel.GetComponentInChildren<Renderer>();
            if (wheelRend != null)
            {
                // Measure wheel half-width in car-right direction cleanly
                Vector3 localExtents = steeringWheel.InverseTransformVector(wheelRend.bounds.extents);
                float estHalf = Mathf.Abs(localExtents.x) * 0.86f;
                if (estHalf > 0.08f && estHalf < 0.22f)
                    halfWidth = estHalf;
            }

            grip.localPosition = new Vector3(isLeft ? -halfWidth : halfWidth, 0.0f, -0.018f);
            grip.localRotation = Quaternion.Euler(0f, isLeft ? 12f : -12f, isLeft ? -8f : 8f);
        }

        private void CalibrateRestPose()
        {
            leftArm = BuildArmCache(leftShoulder, leftUpperArm, leftForearm, leftForearmTwist, leftHand, leftGripTarget);
            rightArm = BuildArmCache(rightShoulder, rightUpperArm, rightForearm, rightForearmTwist, rightHand, rightGripTarget);

            if (upperChestBone != null) chestRestLocalRot = upperChestBone.localRotation;
            if (neckBone != null) neckRestLocalRot = neckBone.localRotation;
            if (headBone != null) headRestLocalRot = headBone.localRotation;
            spineRestCaptured = (neckBone != null || headBone != null);

            isCalibrated = leftArm.Valid || rightArm.Valid || spineRestCaptured;
        }

        private ArmCache BuildArmCache(
            Transform shoulder,
            Transform upper,
            Transform lower,
            Transform twist,
            Transform hand,
            Transform gripTarget)
        {
            var c = new ArmCache();
            if (upper == null || lower == null || hand == null)
                return c;

            Vector3 pUpper = upper.position;
            Vector3 pLower = lower.position;
            Vector3 pHand = hand.position;

            c.UpperLen = Vector3.Distance(pUpper, pLower);
            c.LowerLen = Vector3.Distance(pLower, pHand);
            if (c.UpperLen < 0.02f || c.LowerLen < 0.02f)
                return c;

            if (shoulder != null) c.ShoulderRestLocalRot = shoulder.localRotation;
            c.UpperRestLocalRot = upper.localRotation;
            c.LowerRestLocalRot = lower.localRotation;
            if (twist != null) c.ForearmTwistRestLocalRot = twist.localRotation;
            c.HandRestLocalRot = hand.localRotation;

            // Exact local-space direction toward child joint (handles Rigify Y-up or any custom bone roll)
            Vector3 uDirWorld = (pLower - pUpper).normalized;
            Vector3 lDirWorld = (pHand - pLower).normalized;
            c.UpperAimAxisLocal = (Quaternion.Inverse(upper.rotation) * uDirWorld).normalized;
            c.LowerAimAxisLocal = (Quaternion.Inverse(lower.rotation) * lDirWorld).normalized;

            // Compute a stable rest-pose bend-plane hint axis orthogonal to the bone aim axis
            Vector3 bendPlaneNormal = Vector3.Cross(uDirWorld, lDirWorld);
            if (bendPlaneNormal.sqrMagnitude < 1e-4f)
            {
                // Straight rest arm fallback: use car-up cross aim
                bendPlaneNormal = Vector3.Cross(uDirWorld, transform.up);
                if (bendPlaneNormal.sqrMagnitude < 1e-4f)
                    bendPlaneNormal = Vector3.Cross(uDirWorld, transform.forward);
            }
            bendPlaneNormal.Normalize();

            Vector3 upperHintWorld = Vector3.Cross(bendPlaneNormal, uDirWorld).normalized;
            Vector3 lowerHintWorld = Vector3.Cross(bendPlaneNormal, lDirWorld).normalized;
            c.UpperBendHintAxisLocal = (Quaternion.Inverse(upper.rotation) * upperHintWorld).normalized;
            c.LowerBendHintAxisLocal = (Quaternion.Inverse(lower.rotation) * lowerHintWorld).normalized;

            // Preserve the exact rest-pose relative rotation between grip target and hand bone
            c.GripToHandLocalRot = gripTarget != null
                ? Quaternion.Inverse(gripTarget.rotation) * hand.rotation
                : Quaternion.identity;

            c.Valid = true;
            return c;
        }

        private void SolveArmIK(
            bool isLeft,
            Transform shoulder,
            Transform upper,
            Transform lower,
            Transform twist,
            Transform hand,
            Transform gripTarget,
            Vector3 gripOffsetLocal,
            Vector3 handRotOffsetEuler,
            float shiftTwitchWeight,
            float steerNorm,
            ArmCache cache)
        {
            // 1. Reset clavicle to rest, then apply subtle natural protraction/elevation when reaching across top of wheel
            if (shoulder != null)
            {
                shoulder.localRotation = cache.ShoulderRestLocalRot;
                // Left arm reaches across when steering right (steerNorm > 0), right arm when steering left (steerNorm < 0)
                float reachFactor = isLeft ? Mathf.Clamp(steerNorm, -0.5f, 1f) : Mathf.Clamp(-steerNorm, -0.5f, 1f);
                if (Mathf.Abs(reachFactor) > 0.01f && maxClavicleFollowDeg > 0.01f)
                {
                    float clavYaw = reachFactor * maxClavicleFollowDeg * (isLeft ? 1f : -1f);
                    float clavLift = Mathf.Max(0f, reachFactor) * (maxClavicleFollowDeg * 0.55f) * (isLeft ? -1f : 1f);
                    Quaternion worldDelta = Quaternion.AngleAxis(clavYaw, transform.up) * Quaternion.AngleAxis(clavLift, transform.forward);
                    shoulder.rotation = worldDelta * shoulder.rotation;
                }
            }

            // 2. Target hand position & orientation on the rotating steering wheel
            Vector3 targetPos = gripTarget.TransformPoint(gripOffsetLocal);
            Quaternion targetHandWorldRot = gripTarget.rotation * cache.GripToHandLocalRot * Quaternion.Euler(handRotOffsetEuler);

            // Subtle gear-shift paddle flick around local wrist pitch axis
            if (enablePaddleShiftTwitch && shiftTwitchWeight > 0.001f)
            {
                targetHandWorldRot *= Quaternion.AngleAxis(-paddleTwitchDeg * shiftTwitchWeight, Vector3.right);
            }

            // 3. Analytical 2-Bone Law-of-Cosines IK
            Vector3 rootPos = upper.position;
            Vector3 toTarget = targetPos - rootPos;
            float dist = toTarget.magnitude;
            if (dist < 0.001f) return;

            float l1 = cache.UpperLen;
            float l2 = cache.LowerLen;
            float minReach = Mathf.Abs(l1 - l2) + 0.005f;
            float maxReach = (l1 + l2) * maxArmExtensionRatio;
            float clampedDist = Mathf.Clamp(dist, minReach, maxReach);
            Vector3 dirToTarget = toTarget / dist;

            // Dynamic cockpit-aware elbow pole target (flares slightly outward at high steering lock so elbows clear coaming)
            float sideSign = isLeft ? -1f : 1f;
            float lockFlare = Mathf.Abs(steerNorm) * 0.08f;
            Vector3 polePos = rootPos
                + transform.right * (sideSign * (elbowPoleOutDownBack.x + lockFlare))
                + transform.up * elbowPoleOutDownBack.y
                + transform.forward * elbowPoleOutDownBack.z;

            // Project pole vector perpendicular to shoulder->target axis to define the exact arm bend plane
            Vector3 toPole = polePos - rootPos;
            Vector3 bendDir = toPole - Vector3.Dot(toPole, dirToTarget) * dirToTarget;
            if (bendDir.sqrMagnitude < 1e-5f)
                bendDir = (transform.right * sideSign - transform.up * 0.5f).normalized;
            else
                bendDir.Normalize();

            // Law of cosines for shoulder angle alpha
            float cosAlpha = Mathf.Clamp((l1 * l1 + clampedDist * clampedDist - l2 * l2) / (2f * l1 * clampedDist), -1f, 1f);
            float sinAlpha = Mathf.Sqrt(Mathf.Max(0f, 1f - cosAlpha * cosAlpha));

            Vector3 elbowPos = rootPos + (dirToTarget * (cosAlpha * l1)) + (bendDir * (sinAlpha * l1));

            // 4. Orient Upper Arm & Forearm using exact rest-pose aim & bend-hint basis (roll-invariant!)
            Vector3 desiredUpperDir = (elbowPos - rootPos).normalized;
            Vector3 desiredLowerDir = (targetPos - elbowPos).normalized;

            // Bend-plane normal perpendicular to both arm segments
            Vector3 planeNormal = Vector3.Cross(desiredUpperDir, desiredLowerDir);
            if (planeNormal.sqrMagnitude < 1e-5f)
                planeNormal = Vector3.Cross(dirToTarget, bendDir);
            planeNormal.Normalize();

            Vector3 upperHintWorld = Vector3.Cross(planeNormal, desiredUpperDir).normalized;
            Vector3 lowerHintWorld = Vector3.Cross(planeNormal, desiredLowerDir).normalized;

            Quaternion solvedUpperRot = SolveBasisRotation(cache.UpperAimAxisLocal, cache.UpperBendHintAxisLocal, desiredUpperDir, upperHintWorld);
            Quaternion solvedLowerRot = SolveBasisRotation(cache.LowerAimAxisLocal, cache.LowerBendHintAxisLocal, desiredLowerDir, lowerHintWorld);

            if (ikWeight >= 0.999f)
            {
                upper.rotation = solvedUpperRot;
                lower.rotation = solvedLowerRot;
            }
            else
            {
                upper.rotation = Quaternion.Slerp(upper.parent != null ? upper.parent.rotation * cache.UpperRestLocalRot : cache.UpperRestLocalRot, solvedUpperRot, ikWeight);
                lower.rotation = Quaternion.Slerp(upper.rotation * cache.LowerRestLocalRot, solvedLowerRot, ikWeight);
            }

            // 5. Optional Forearm Twist distribution (e.g. forearm.R.001) to eliminate wrist candy-wrapper pinching
            if (twist != null && forearmTwistShare > 0.01f)
            {
                twist.localRotation = cache.ForearmTwistRestLocalRot;
                Quaternion relWrist = Quaternion.Inverse(lower.rotation) * targetHandWorldRot;
                // Extract twist component around lower bone's local aim axis
                Vector3 axis = cache.LowerAimAxisLocal;
                Vector3 proj = Vector3.Project(new Vector3(relWrist.x, relWrist.y, relWrist.z), axis);
                Quaternion twistOnly = new Quaternion(proj.x, proj.y, proj.z, relWrist.w);
                float mag = Mathf.Sqrt(twistOnly.x * twistOnly.x + twistOnly.y * twistOnly.y + twistOnly.z * twistOnly.z + twistOnly.w * twistOnly.w);
                if (mag > 1e-4f)
                {
                    twistOnly.x /= mag; twistOnly.y /= mag; twistOnly.z /= mag; twistOnly.w /= mag;
                    twist.localRotation = cache.ForearmTwistRestLocalRot * Quaternion.Slerp(Quaternion.identity, twistOnly, forearmTwistShare);
                }
            }

            // 6. Lock Hand Rotation cleanly to the steering wheel rim
            if (handRotationWeight >= 0.999f && ikWeight >= 0.999f)
            {
                hand.rotation = targetHandWorldRot;
            }
            else
            {
                Quaternion restHandWorld = lower.rotation * cache.HandRestLocalRot;
                hand.rotation = Quaternion.Slerp(restHandWorld, targetHandWorldRot, ikWeight * handRotationWeight);
            }
        }

        private void SolveHeadAndTorsoDynamics(float dt)
        {
            float latG = 0f;
            float longG = 0f;
            float vertG = 0f;
            float steer = 0f;
            float speedKph = 0f;

            if (vehiclePhysics != null)
            {
                VehicleTelemetrySnapshot t = vehiclePhysics.Telemetry;
                latG = Mathf.Clamp(t.LateralG, -6f, 6f);
                longG = Mathf.Clamp(t.LongitudinalG, -6f, 3f);
                vertG = Mathf.Clamp(t.VerticalG, -4f, 4f);
                steer = Mathf.Clamp(t.Steering, -1f, 1f);
                speedKph = t.SpeedKph;
            }

            // High-speed aero & kerb micro-buffeting (220+ km/h or sharp vertical G spikes)
            float speedFactor = Mathf.Clamp01((speedKph - 160f) / 170f);
            float kerbJolt = Mathf.Clamp01(Mathf.Abs(vertG) * 0.45f);
            buffetPhase += dt * (28f + speedFactor * 24f);
            float buffetPitch = Mathf.Sin(buffetPhase) * kerbAndAeroBuffetDeg * (speedFactor * 0.45f + kerbJolt);
            float buffetRoll = Mathf.Cos(buffetPhase * 1.37f) * kerbAndAeroBuffetDeg * (speedFactor * 0.30f + kerbJolt * 0.7f);

            // Target head angles (degrees):
            // Pitch (+ = nod forward under heavy braking, where longG < 0)
            float targetPitch = Mathf.Clamp(-longG * 1.75f, -maxLongitudinalGPitchDeg * 0.45f, maxLongitudinalGPitchDeg) + buffetPitch;
            // Yaw (+ = look right into right-hand apex)
            float speedLookScale = Mathf.Lerp(0.45f, 1.0f, Mathf.Clamp01(speedKph / 90f));
            float targetYaw = steer * maxApexLookYawDeg * speedLookScale;
            // Roll (+ = tilt left in Unity Z-roll, so positive latG pushes helmet toward outside of corner)
            float targetRoll = Mathf.Clamp(latG * 2.25f, -maxLateralGRollDeg, maxLateralGRollDeg) + buffetRoll;

            Vector3 targetAngles = new Vector3(targetPitch, targetYaw, targetRoll);

            // Critically damped 2nd-order spring integration (sub-stepped for stability at low mobile FPS)
            int subSteps = dt > 0.02f ? 2 : 1;
            float subDt = dt / subSteps;
            float omega = headSpringStiffness;
            float damping = 2f * headSpringDampingRatio * omega;
            for (int s = 0; s < subSteps; s++)
            {
                Vector3 accel = (targetAngles - headAnglesDeg) * (omega * omega) - headAnglesVel * damping;
                headAnglesVel += accel * subDt;
                headAnglesDeg += headAnglesVel * subDt;
            }

            // Apply subtle upper torso G-lean (chest stays belted in 6-point harness, tiny realistic shift)
            if (upperChestBone != null)
            {
                float torsoRoll = Mathf.Clamp(headAnglesDeg.z * 0.22f, -maxUpperTorsoRollDeg, maxUpperTorsoRollDeg);
                float torsoPitch = Mathf.Clamp(headAnglesDeg.x * 0.16f, -1.5f, 2.0f);
                ApplyCarSpaceEulerDelta(upperChestBone, chestRestLocalRot, torsoPitch, 0f, torsoRoll);
            }

            // Split rotation organically: 38% neck (spine.005) + 62% head/helmet (spine.006)
            if (neckBone != null)
            {
                ApplyCarSpaceEulerDelta(neckBone, neckRestLocalRot, headAnglesDeg.x * 0.38f, headAnglesDeg.y * 0.38f, headAnglesDeg.z * 0.42f);
            }

            if (headBone != null)
            {
                float headShare = neckBone != null ? 0.62f : 1.0f;
                float rollShare = neckBone != null ? 0.58f : 1.0f;
                ApplyCarSpaceEulerDelta(headBone, headRestLocalRot, headAnglesDeg.x * headShare, headAnglesDeg.y * headShare, headAnglesDeg.z * rollShare);
            }
        }

        private void ApplyCarSpaceEulerDelta(Transform bone, Quaternion restLocalRot, float pitchDeg, float yawDeg, float rollDeg)
        {
            bone.localRotation = restLocalRot;
            Quaternion carSpaceDelta =
                Quaternion.AngleAxis(yawDeg, transform.up) *
                Quaternion.AngleAxis(pitchDeg, transform.right) *
                Quaternion.AngleAxis(rollDeg, transform.forward);
            bone.rotation = carSpaceDelta * bone.rotation;
        }

        private void UpdatePaddleShiftState(float dt)
        {
            if (leftShiftTimer > 0f) leftShiftTimer = Mathf.Max(0f, leftShiftTimer - dt);
            if (rightShiftTimer > 0f) rightShiftTimer = Mathf.Max(0f, rightShiftTimer - dt);

            if (!enablePaddleShiftTwitch || vehiclePhysics == null) return;

            int gear = vehiclePhysics.Gear;
            if (lastGear != int.MinValue && gear != lastGear)
            {
                if (gear > lastGear && gear >= 1)
                    rightShiftTimer = paddleTwitchDuration; // Upshift paddle (right hand)
                else if (gear < lastGear && gear >= 1)
                    leftShiftTimer = paddleTwitchDuration;  // Downshift paddle (left hand)
            }
            lastGear = gear;
        }

        /// <summary>
        /// Computes the world rotation R such that R * localAim == worldAim and R * localHint == worldHint.
        /// Works identically regardless of Blender bone roll conventions.
        /// </summary>
        private static Quaternion SolveBasisRotation(Vector3 localAim, Vector3 localHint, Vector3 worldAim, Vector3 worldHint)
        {
            Quaternion localBasis = Quaternion.LookRotation(localAim, localHint);
            Quaternion worldBasis = Quaternion.LookRotation(worldAim, worldHint);
            return worldBasis * Quaternion.Inverse(localBasis);
        }

        private static Transform FindBoneExactOrFuzzy(Transform root, string[] names)
        {
            if (root == null) return null;
            Transform[] all = root.GetComponentsInChildren<Transform>(true);

            // Pass 1: exact case-insensitive match
            for (int n = 0; n < names.Length; n++)
            {
                for (int i = 0; i < all.Length; i++)
                {
                    if (all[i].name.Equals(names[n], StringComparison.OrdinalIgnoreCase))
                        return all[i];
                }
            }

            // Pass 2: suffix match (handles namespaces like mixamorig:LeftArm or DEF-upper_arm.L)
            for (int n = 0; n < names.Length; n++)
            {
                for (int i = 0; i < all.Length; i++)
                {
                    if (all[i].name.EndsWith(names[n], StringComparison.OrdinalIgnoreCase))
                        return all[i];
                }
            }
            return null;
        }

        private static Transform FindTransformFuzzy(Transform root, string[] tokens)
        {
            if (root == null) return null;
            Transform[] all = root.GetComponentsInChildren<Transform>(true);
            for (int t = 0; t < tokens.Length; t++)
            {
                for (int i = 0; i < all.Length; i++)
                {
                    if (all[i].name.IndexOf(tokens[t], StringComparison.OrdinalIgnoreCase) >= 0)
                        return all[i];
                }
            }
            return null;
        }

#if UNITY_EDITOR
        private void OnDrawGizmosSelected()
        {
            if (!drawSceneGizmos) return;

            if (leftGripTarget != null)
            {
                Gizmos.color = new Color(0.1f, 0.9f, 1f, 0.95f);
                Gizmos.DrawWireSphere(leftGripTarget.TransformPoint(leftGripLocalOffset), 0.024f);
            }
            if (rightGripTarget != null)
            {
                Gizmos.color = new Color(1f, 0.4f, 0.1f, 0.95f);
                Gizmos.DrawWireSphere(rightGripTarget.TransformPoint(rightGripLocalOffset), 0.024f);
            }
            if (leftUpperArm != null && leftForearm != null && leftHand != null)
            {
                Gizmos.color = Color.cyan;
                Gizmos.DrawLine(leftUpperArm.position, leftForearm.position);
                Gizmos.DrawLine(leftForearm.position, leftHand.position);
            }
            if (rightUpperArm != null && rightForearm != null && rightHand != null)
            {
                Gizmos.color = new Color(1f, 0.55f, 0.1f);
                Gizmos.DrawLine(rightUpperArm.position, rightForearm.position);
                Gizmos.DrawLine(rightForearm.position, rightHand.position);
            }
        }
#endif
    }
}
