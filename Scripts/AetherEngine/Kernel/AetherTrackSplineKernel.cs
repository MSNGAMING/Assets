using System;

namespace Aether.Kernel
{
    public struct AetherSplineNode
    {
        public Vec3 Position;
        public Vec3 Tangent;
        public Vec3 Right;
        public float DistanceM;
        public float CurvatureRadPerM;
        public float HalfWidthLeftM;
        public float HalfWidthRightM;
        public float BankingRad;
        public float TargetSpeedMps;
        public float BrakingZone01;
    }

    public struct AetherSplineSample
    {
        public int NodeIndex;
        public float DistanceAlongLapM;
        public float NormalizedLap01;
        public float LateralOffsetM;
        public float HeadingErrorRad;
        public float TargetSpeedMps;
        public float CurvatureRadPerM;
        public float BrakingZone01;
        public Vec3 ClosestPoint;
        public Vec3 Tangent;
    }

    /// <summary>
    /// Pure headless (zero UnityEngine, zero GC) closed-loop Circuit Spline & Physics-Solved AI Racing Line Kernel.
    /// Computes arc-length parameterization, signed horizontal curvature, and a forward-backward
    /// integrated cornering/braking/acceleration speed profile (like iRacing / ACC lap-time solvers).
    /// </summary>
    public sealed class AetherTrackSplineKernel
    {
        private AetherSplineNode[] nodes = Array.Empty<AetherSplineNode>();
        private float totalLengthM;

        public int NodeCount => nodes.Length;
        public float TotalLengthM => totalLengthM;
        public bool IsValid => nodes.Length >= 4 && totalLengthM > 10f;

        private static readonly AetherSplineNode EmptyNode = default;

        public ref readonly AetherSplineNode GetNode(int index)
        {
            if (nodes == null || nodes.Length == 0) return ref EmptyNode;
            if (index < 0) index = 0;
            else if (index >= nodes.Length) index = nodes.Length - 1;
            return ref nodes[index];
        }

        public void BuildClosedLoop(
            Vec3[] centerPoints,
            float defaultHalfWidthM = 6.5f,
            float maxLateralG = 3.8f,
            float maxBrakingG = 4.2f,
            float maxAccelG = 1.45f,
            float topSpeedMps = 94f)
        {
            if (centerPoints == null || centerPoints.Length < 4)
            {
                nodes = Array.Empty<AetherSplineNode>();
                totalLengthM = 0f;
                return;
            }

            int n = centerPoints.Length;
            nodes = new AetherSplineNode[n];

            // 1. Arc-length & tangents
            float accumDist = 0f;
            for (int i = 0; i < n; i++)
            {
                Vec3 prev = centerPoints[(i - 1 + n) % n];
                Vec3 curr = centerPoints[i];
                Vec3 next = centerPoints[(i + 1) % n];

                if (i > 0)
                    accumDist += Vec3.Distance(prev, curr);

                Vec3 tan = (next - prev).Normalized;
                if (tan.SqrMagnitude < 1e-6f) tan = new Vec3(0f, 0f, 1f);
                Vec3 right = Vec3.Cross(new Vec3(0f, 1f, 0f), tan).Normalized;

                nodes[i] = new AetherSplineNode
                {
                    Position = curr,
                    Tangent = tan,
                    Right = right,
                    DistanceM = accumDist,
                    HalfWidthLeftM = defaultHalfWidthM,
                    HalfWidthRightM = defaultHalfWidthM,
                    BankingRad = 0f,
                    TargetSpeedMps = topSpeedMps
                };
            }
            totalLengthM = accumDist + Vec3.Distance(centerPoints[n - 1], centerPoints[0]);

            // 2. Signed horizontal curvature kappa = dTheta / ds
            for (int i = 0; i < n; i++)
            {
                int iPrev = (i - 1 + n) % n;
                int iNext = (i + 1) % n;
                Vec3 t0 = nodes[iPrev].Tangent;
                Vec3 t1 = nodes[iNext].Tangent;
                float crossY = t0.Z * t1.X - t0.X * t1.Z;
                float dotXZ = AetherMath.Clamp(t0.X * t1.X + t0.Z * t1.Z, -1f, 1f);
                float dTheta = (float)Math.Atan2(crossY, dotXZ);

                float ds = Vec3.Distance(nodes[iPrev].Position, nodes[i].Position) +
                           Vec3.Distance(nodes[i].Position, nodes[iNext].Position);
                nodes[i].CurvatureRadPerM = ds > 0.25f ? dTheta / ds : 0f;
            }

            SolveSpeedProfile(maxLateralG, maxBrakingG, maxAccelG, topSpeedMps);
        }

        /// <summary>
        /// Builds a closed-loop spline from Assetto Corsa AI spline data with per-node left/right
        /// track half-widths and road camber/banking radians, then runs the physics speed solver once.
        /// </summary>
        public void BuildFromAcSpline(
            Vec3[] centerPoints,
            float[] leftWidthsM,
            float[] rightWidthsM,
            float[] bankingRad,
            float maxLateralG = 3.8f,
            float maxBrakingG = 4.2f,
            float maxAccelG = 1.45f,
            float topSpeedMps = 94f)
        {
            if (centerPoints == null || centerPoints.Length < 4)
            {
                nodes = Array.Empty<AetherSplineNode>();
                totalLengthM = 0f;
                return;
            }

            int n = centerPoints.Length;
            nodes = new AetherSplineNode[n];

            // 1. Arc-length, tangents, per-node track widths, and banking
            float accumDist = 0f;
            for (int i = 0; i < n; i++)
            {
                Vec3 prev = centerPoints[(i - 1 + n) % n];
                Vec3 curr = centerPoints[i];
                Vec3 next = centerPoints[(i + 1) % n];

                if (i > 0)
                    accumDist += Vec3.Distance(prev, curr);

                Vec3 tan = (next - prev).Normalized;
                if (tan.SqrMagnitude < 1e-6f) tan = new Vec3(0f, 0f, 1f);
                Vec3 right = Vec3.Cross(new Vec3(0f, 1f, 0f), tan).Normalized;

                float lw = (leftWidthsM != null && i < leftWidthsM.Length && float.IsFinite(leftWidthsM[i]) && leftWidthsM[i] > 0.5f)
                    ? AetherMath.Clamp(leftWidthsM[i], 0.5f, 80f)
                    : 6.5f;
                float rw = (rightWidthsM != null && i < rightWidthsM.Length && float.IsFinite(rightWidthsM[i]) && rightWidthsM[i] > 0.5f)
                    ? AetherMath.Clamp(rightWidthsM[i], 0.5f, 80f)
                    : 6.5f;
                float bank = (bankingRad != null && i < bankingRad.Length && float.IsFinite(bankingRad[i]))
                    ? AetherMath.Clamp(bankingRad[i], -0.7f, 0.7f)
                    : 0f;

                nodes[i] = new AetherSplineNode
                {
                    Position = curr,
                    Tangent = tan,
                    Right = right,
                    DistanceM = accumDist,
                    HalfWidthLeftM = lw,
                    HalfWidthRightM = rw,
                    BankingRad = bank,
                    TargetSpeedMps = topSpeedMps
                };
            }
            totalLengthM = accumDist + Vec3.Distance(centerPoints[n - 1], centerPoints[0]);

            // 2. Signed horizontal curvature kappa = dTheta / ds
            for (int i = 0; i < n; i++)
            {
                int iPrev = (i - 1 + n) % n;
                int iNext = (i + 1) % n;
                Vec3 t0 = nodes[iPrev].Tangent;
                Vec3 t1 = nodes[iNext].Tangent;
                float crossY = t0.Z * t1.X - t0.X * t1.Z;
                float dotXZ = AetherMath.Clamp(t0.X * t1.X + t0.Z * t1.Z, -1f, 1f);
                float dTheta = (float)Math.Atan2(crossY, dotXZ);

                float ds = Vec3.Distance(nodes[iPrev].Position, nodes[i].Position) +
                           Vec3.Distance(nodes[i].Position, nodes[iNext].Position);
                nodes[i].CurvatureRadPerM = ds > 0.25f ? dTheta / ds : 0f;
            }

            SolveSpeedProfile(maxLateralG, maxBrakingG, maxAccelG, topSpeedMps);
        }

        /// <summary>
        /// Forward-backward physics lap-time solver:
        /// 1. Grip ceiling: v_max = sqrt(a_lat_max / |kappa|)
        /// 2. Backward braking pass: v_i = min(v_i, sqrt(v_{i+1}^2 + 2 * a_brake * ds))
        /// 3. Forward acceleration pass: v_{i+1} = min(v_{i+1}, sqrt(v_i^2 + 2 * a_accel * ds))
        /// </summary>
        public void SolveSpeedProfile(float maxLateralG, float maxBrakingG, float maxAccelG, float topSpeedMps)
        {
            int n = nodes.Length;
            if (n < 4) return;

            const float g = 9.80665f;
            float aLat = AetherMath.Max(4f, maxLateralG * g);
            float aBrake = AetherMath.Max(4f, maxBrakingG * g);
            float aAccel = AetherMath.Max(2f, maxAccelG * g);

            // Pass 1: Lateral cornering limit
            for (int i = 0; i < n; i++)
            {
                float absK = AetherMath.Abs(nodes[i].CurvatureRadPerM);
                float vCorner = absK > 1e-4f ? (float)Math.Sqrt(aLat / absK) : topSpeedMps;
                nodes[i].TargetSpeedMps = AetherMath.Clamp(vCorner, 12f, topSpeedMps);
                nodes[i].BrakingZone01 = 0f;
            }

            // Pass 2: Backward braking integration (2 laps to close loop boundary cleanly)
            for (int pass = 0; pass < 2; pass++)
            {
                for (int i = n - 1; i >= 0; i--)
                {
                    int next = (i + 1) % n;
                    float ds = Vec3.Distance(nodes[i].Position, nodes[next].Position);
                    float vNext = nodes[next].TargetSpeedMps;
                    float vBrakeCap = (float)Math.Sqrt(vNext * vNext + 2f * aBrake * ds);
                    if (vBrakeCap < nodes[i].TargetSpeedMps)
                    {
                        nodes[i].TargetSpeedMps = vBrakeCap;
                        nodes[i].BrakingZone01 = 1f;
                    }
                }
            }

            // Pass 3: Forward acceleration integration (2 laps to close loop boundary cleanly)
            for (int pass = 0; pass < 2; pass++)
            {
                for (int i = 0; i < n; i++)
                {
                    int next = (i + 1) % n;
                    float ds = Vec3.Distance(nodes[i].Position, nodes[next].Position);
                    float vCurr = nodes[i].TargetSpeedMps;
                    float vAccelCap = (float)Math.Sqrt(vCurr * vCurr + 2f * aAccel * ds);
                    if (vAccelCap < nodes[next].TargetSpeedMps)
                        nodes[next].TargetSpeedMps = vAccelCap;
                }
            }
        }

        public AetherSplineSample ProjectPoint(Vec3 worldPos, Vec3 vehicleForward, int hintNodeIndex = -1)
        {
            AetherSplineSample result = default;
            int n = nodes.Length;
            if (n < 4) return result;

            int bestIdx = 0;
            float bestDistSq = float.MaxValue;

            if (hintNodeIndex >= 0 && hintNodeIndex < n)
            {
                // Fast local window search around previous frame's node (O(1) amortized!)
                const int window = 14;
                for (int offset = -window; offset <= window; offset++)
                {
                    int idx = (hintNodeIndex + offset + n) % n;
                    Vec3 d = worldPos - nodes[idx].Position;
                    float dSq = d.X * d.X + d.Z * d.Z;
                    if (dSq < bestDistSq)
                    {
                        bestDistSq = dSq;
                        bestIdx = idx;
                    }
                }
            }

            // Fallback full scan if vehicle jumped far from hint
            if (bestDistSq > 900f || hintNodeIndex < 0)
            {
                bestDistSq = float.MaxValue;
                for (int i = 0; i < n; i++)
                {
                    Vec3 d = worldPos - nodes[i].Position;
                    float dSq = d.X * d.X + d.Z * d.Z;
                    if (dSq < bestDistSq)
                    {
                        bestDistSq = dSq;
                        bestIdx = i;
                    }
                }
            }

            AetherSplineNode node = nodes[bestIdx];
            Vec3 rel = worldPos - node.Position;
            float latOffset = Vec3.Dot(rel, node.Right);
            float crossY = vehicleForward.Z * node.Tangent.X - vehicleForward.X * node.Tangent.Z;
            float dotXZ = AetherMath.Clamp(vehicleForward.X * node.Tangent.X + vehicleForward.Z * node.Tangent.Z, -1f, 1f);

            result.NodeIndex = bestIdx;
            result.DistanceAlongLapM = node.DistanceM;
            result.NormalizedLap01 = totalLengthM > 1f ? AetherMath.Clamp01(node.DistanceM / totalLengthM) : 0f;
            result.LateralOffsetM = latOffset;
            result.HeadingErrorRad = (float)Math.Atan2(crossY, dotXZ);
            result.TargetSpeedMps = node.TargetSpeedMps;
            result.CurvatureRadPerM = node.CurvatureRadPerM;
            result.BrakingZone01 = node.BrakingZone01;
            result.ClosestPoint = node.Position;
            result.Tangent = node.Tangent;
            return result;
        }

        public Vec3 GetLookAheadPoint(int currentNodeIndex, float lookAheadDistanceM, float laneOffsetM = 0f)
        {
            int n = nodes.Length;
            if (n < 4) return Vec3.Zero;

            int idx = ((currentNodeIndex % n) + n) % n;
            float remaining = AetherMath.Max(1f, lookAheadDistanceM);
            int guard = 0;

            while (remaining > 0f && guard < n)
            {
                int next = (idx + 1) % n;
                float seg = Vec3.Distance(nodes[idx].Position, nodes[next].Position);
                if (seg >= remaining && seg > 1e-4f)
                {
                    float t = remaining / seg;
                    Vec3 p = Vec3.Lerp(nodes[idx].Position, nodes[next].Position, t);
                    Vec3 r = Vec3.Lerp(nodes[idx].Right, nodes[next].Right, t).Normalized;
                    float clampedOffset = AetherMath.Clamp(laneOffsetM, -nodes[idx].HalfWidthLeftM + 1.2f, nodes[idx].HalfWidthRightM - 1.2f);
                    return p + r * clampedOffset;
                }
                remaining -= seg;
                idx = next;
                guard++;
            }

            return nodes[idx].Position;
        }
    }
}
