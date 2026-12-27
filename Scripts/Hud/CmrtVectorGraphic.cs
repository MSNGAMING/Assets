using UnityEngine;
using UnityEngine.UI;

namespace Aether.Hud
{
    /// <summary>
    /// High-resolution zero-GC GPU-rendered circular arc / ring graphic for CMRT Gearbox RPM ring
    /// and CMRT Pedals 360-degree steering wheel indicator.
    /// </summary>
    [RequireComponent(typeof(CanvasRenderer))]
    public sealed class CmrtArcGraphic : MaskableGraphic
    {
        [SerializeField, Range(0f, 360f)] private float startAngleDeg = 95f;
        [SerializeField, Range(-360f, 360f)] private float sweepAngleDeg = -349.2f;
        [SerializeField, Min(1f)] private float thickness = 6f;
        [SerializeField, Range(16, 128)] private int segments = 80;

        public void SetArc(float startDeg, float sweepDeg, float strokeThickness, Color arcColor, int segCount = 80)
        {
            bool changed =
                Mathf.Abs(startAngleDeg - startDeg) > 0.04f ||
                Mathf.Abs(sweepAngleDeg - sweepDeg) > 0.04f ||
                Mathf.Abs(thickness - strokeThickness) > 0.04f ||
                segments != segCount;

            startAngleDeg = startDeg;
            sweepAngleDeg = sweepDeg;
            thickness = Mathf.Max(1f, strokeThickness);
            segments = Mathf.Clamp(segCount, 12, 128);

            if (color != arcColor)
            {
                color = arcColor;
            }

            if (changed)
            {
                SetVerticesDirty();
            }
        }

        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            if (Mathf.Abs(sweepAngleDeg) < 0.1f) return;

            Rect rect = GetPixelAdjustedRect();
            float outerR = Mathf.Min(rect.width, rect.height) * 0.5f;
            float innerR = Mathf.Max(0.5f, outerR - thickness);
            Vector2 center = rect.center;
            Color32 col32 = color;

            int steps = Mathf.Max(6, Mathf.CeilToInt(segments * (Mathf.Abs(sweepAngleDeg) / 360f)));
            float startRad = startAngleDeg * Mathf.Deg2Rad;
            float stepRad = (sweepAngleDeg * Mathf.Deg2Rad) / steps;

            UIVertex v = UIVertex.simpleVert;
            v.color = col32;

            for (int i = 0; i <= steps; i++)
            {
                float a = startRad + stepRad * i;
                float cos = Mathf.Cos(a);
                float sin = Mathf.Sin(a);

                v.position = new Vector3(center.x + cos * innerR, center.y + sin * innerR, 0f);
                vh.AddVert(v);
                v.position = new Vector3(center.x + cos * outerR, center.y + sin * outerR, 0f);
                vh.AddVert(v);
            }

            for (int i = 0; i < steps; i++)
            {
                int idx = i * 2;
                vh.AddTriangle(idx, idx + 1, idx + 3);
                vh.AddTriangle(idx, idx + 3, idx + 2);
            }
        }
    }

    /// <summary>
    /// High-resolution zero-GC GPU-rendered rounded rectangle / pillola graphic for CMRT Gearbox pill,
    /// Delta Bar, Sector badges, and Tyre blocks.
    /// </summary>
    [RequireComponent(typeof(CanvasRenderer))]
    public sealed class CmrtPillGraphic : MaskableGraphic
    {
        [SerializeField, Min(0f)] private float cornerRadius = 10f;
        [SerializeField] private bool outlineOnly;
        [SerializeField, Min(0.5f)] private float outlineWidth = 2f;
        [SerializeField, Range(4, 16)] private int cornerSegments = 12;

        public void Configure(float radius, Color fillColor, bool isOutline = false, float strokeWidth = 2f)
        {
            cornerRadius = Mathf.Max(0f, radius);
            outlineOnly = isOutline;
            outlineWidth = Mathf.Max(0.5f, strokeWidth);
            color = fillColor;
            SetVerticesDirty();
        }

        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            Rect r = GetPixelAdjustedRect();
            if (r.width <= 1f || r.height <= 1f) return;

            float rad = Mathf.Min(cornerRadius, Mathf.Min(r.width, r.height) * 0.5f);
            Color32 col32 = color;
            int seg = Mathf.Clamp(cornerSegments, 4, 16);

            if (!outlineOnly)
                PopulateFilledPill(vh, r, rad, seg, col32);
            else
                PopulateOutlinePill(vh, r, rad, seg, outlineWidth, col32);
        }

        private static void PopulateFilledPill(VertexHelper vh, Rect r, float rad, int seg, Color32 col)
        {
            UIVertex v = UIVertex.simpleVert;
            v.color = col;
            v.position = new Vector3(r.center.x, r.center.y, 0f);
            vh.AddVert(v);

            int ringCount = AddPerimeterPoints(vh, r, rad, seg, col);
            for (int i = 0; i < ringCount; i++)
            {
                int next = (i + 1) % ringCount;
                vh.AddTriangle(0, 1 + i, 1 + next);
            }
        }

        private static void PopulateOutlinePill(VertexHelper vh, Rect r, float rad, int seg, float w, Color32 col)
        {
            w = Mathf.Min(w, Mathf.Min(r.width, r.height) * 0.45f);
            Rect inner = new Rect(r.x + w, r.y + w, Mathf.Max(1f, r.width - w * 2f), Mathf.Max(1f, r.height - w * 2f));
            float innerRad = Mathf.Max(0f, Mathf.Min(rad - w, Mathf.Min(inner.width, inner.height) * 0.5f));

            int outerStart = 0;
            int count = AddPerimeterPoints(vh, r, rad, seg, col);
            int innerStart = count;
            AddPerimeterPoints(vh, inner, innerRad, seg, col);

            for (int i = 0; i < count; i++)
            {
                int next = (i + 1) % count;
                vh.AddTriangle(outerStart + i, outerStart + next, innerStart + next);
                vh.AddTriangle(outerStart + i, innerStart + next, innerStart + i);
            }
        }

        private static readonly float[] CornerStartAnglesRad = { 0f, Mathf.PI * 0.5f, Mathf.PI, Mathf.PI * 1.5f };

        private static int AddPerimeterPoints(VertexHelper vh, Rect r, float rad, int seg, Color32 col)
        {
            UIVertex v = UIVertex.simpleVert;
            v.color = col;
            int added = 0;

            for (int c = 0; c < 4; c++)
            {
                float cx = (c == 0 || c == 3) ? (r.xMax - rad) : (r.xMin + rad);
                float cy = (c == 0 || c == 1) ? (r.yMax - rad) : (r.yMin + rad);
                float a0 = CornerStartAnglesRad[c];
                for (int s = 0; s <= seg; s++)
                {
                    float a = a0 + (Mathf.PI * 0.5f) * (s / (float)seg);
                    v.position = new Vector3(
                        cx + Mathf.Cos(a) * rad,
                        cy + Mathf.Sin(a) * rad,
                        0f);
                    vh.AddVert(v);
                    added++;
                }
            }
            return added;
        }
    }

    /// <summary>
    /// High-resolution zero-GC GPU-rendered 5-second live telemetry trace graph (CMRT Pedals widget).
    /// </summary>
    [RequireComponent(typeof(CanvasRenderer))]
    public sealed class CmrtTelemetryGraphGraphic : MaskableGraphic
    {
        private const int MaxSamples = 250;
        private readonly float[] gasSamples = new float[MaxSamples];
        private readonly float[] brakeSamples = new float[MaxSamples];
        private readonly float[] clutchSamples = new float[MaxSamples];
        private readonly float[] ffbSamples = new float[MaxSamples];

        private int writeIndex;
        private int sampleCount;
        private float lineThickness = 2.2f;
        private float sampleTimer;

        public void PushSample(float gas, float brake, float clutch, float ffbAbs, float dt)
        {
            float samplePeriod = Application.isMobilePlatform ? (1f / 30f) : (1f / 50f);
            sampleTimer += dt;
            if (sampleTimer < samplePeriod) return;
            sampleTimer -= samplePeriod;
            if (sampleTimer > samplePeriod) sampleTimer = 0f;

            gasSamples[writeIndex] = Mathf.Clamp01(gas);
            brakeSamples[writeIndex] = Mathf.Clamp01(brake);
            clutchSamples[writeIndex] = Mathf.Clamp01(clutch);
            ffbSamples[writeIndex] = Mathf.Clamp01(ffbAbs);

            writeIndex = (writeIndex + 1) % MaxSamples;
            int maxCap = Application.isMobilePlatform ? 150 : MaxSamples;
            if (sampleCount < maxCap) sampleCount++;

            SetVerticesDirty();
        }

        public void ClearGraph()
        {
            writeIndex = 0;
            sampleCount = 0;
            SetVerticesDirty();
        }

        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            if (sampleCount < 2) return;

            Rect r = GetPixelAdjustedRect();
            if (r.width <= 2f || r.height <= 2f) return;

            DrawSeries(vh, r, ffbSamples, CmrtHudTheme.LightGray);
            DrawSeries(vh, r, clutchSamples, CmrtHudTheme.Blue);
            DrawSeries(vh, r, gasSamples, CmrtHudTheme.Green);
            DrawSeries(vh, r, brakeSamples, CmrtHudTheme.Red);
        }

        private void DrawSeries(VertexHelper vh, Rect r, float[] data, Color lineColor)
        {
            Color32 c32 = lineColor;
            float halfW = lineThickness * 0.5f;
            int startIdx = sampleCount < MaxSamples ? 0 : writeIndex;
            float invSpan = 1f / (MaxSamples - 1);

            UIVertex v0 = UIVertex.simpleVert; v0.color = c32;
            UIVertex v1 = UIVertex.simpleVert; v1.color = c32;
            UIVertex v2 = UIVertex.simpleVert; v2.color = c32;
            UIVertex v3 = UIVertex.simpleVert; v3.color = c32;

            int xOffset = MaxSamples - sampleCount;

            Vector2 prev = Vector2.zero;
            for (int i = 0; i < sampleCount; i++)
            {
                int dataIdx = (startIdx + i) % MaxSamples;
                float nx = (xOffset + i) * invSpan;
                float ny = data[dataIdx];
                Vector2 curr = new Vector2(r.xMin + nx * r.width, r.yMin + ny * r.height);

                if (i > 0)
                {
                    Vector2 dir = curr - prev;
                    float len = dir.magnitude;
                    if (len > 0.001f)
                    {
                        Vector2 normal = new Vector2(-dir.y / len, dir.x / len) * halfW;
                        int baseIdx = vh.currentVertCount;
                        v0.position = prev - normal;
                        v1.position = prev + normal;
                        v2.position = curr + normal;
                        v3.position = curr - normal;
                        vh.AddVert(v0);
                        vh.AddVert(v1);
                        vh.AddVert(v2);
                        vh.AddVert(v3);
                        vh.AddTriangle(baseIdx, baseIdx + 1, baseIdx + 2);
                        vh.AddTriangle(baseIdx, baseIdx + 2, baseIdx + 3);
                    }
                }
                prev = curr;
            }
        }
    }
}
