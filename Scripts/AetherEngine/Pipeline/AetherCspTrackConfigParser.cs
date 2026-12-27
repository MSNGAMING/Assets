using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Aether.Pipeline
{
    /// <summary>
    /// Universal Assetto Corsa / CSP ext_config.ini Parser & Track Night-Lighting Automation Utility.
    /// Supports real-world CSP syntax across tracks (Melbourne, Yas Marina, Bahrain, Singapore, Spa):
    /// - [LIGHTING] LIT_MULT
    /// - [LIGHT_SERIES_*] (MESHES, MATERIALS, COLOR, RANGE, SPOT, OFFSET, DIRECTION)
    /// - [LIGHT_*] (POSITION, COLOR, RANGE, SPOT)
    /// - [MATERIAL_ADJUSTMENT_*] (MATERIALS, MESHES, ksEmissive)
    /// - Wildcard matching ('*' and '?') + ';' comments + '...' auto-indexed sections.
    /// </summary>
    public sealed class AetherCspTrackLightConfig
    {
        public float LitMultiplier = 1f;
        public readonly List<LightSeriesRule> LightSeries = new List<LightSeriesRule>();
        public readonly List<PointLightRule> ExplicitLights = new List<PointLightRule>();
        public readonly List<EmissiveRule> EmissiveRules = new List<EmissiveRule>();

        public struct LightSeriesRule
        {
            public string[] MeshPatterns;
            public string[] MaterialPatterns;
            public Color Color;
            public float RangeM;
            public float SpotAngleDeg;
            public Vector3 Offset;
            public Vector3 Direction;
        }

        public struct PointLightRule
        {
            public Vector3 Position;
            public Color Color;
            public float RangeM;
            public float SpotAngleDeg;
            public Vector3 Direction;
        }

        public struct EmissiveRule
        {
            public string[] MeshPatterns;
            public string[] MaterialPatterns;
            public Color EmissiveColor;
        }

        public static AetherCspTrackLightConfig Parse(string iniText)
        {
            var cfg = new AetherCspTrackLightConfig();
            if (string.IsNullOrWhiteSpace(iniText)) return cfg;

            string currentSection = string.Empty;
            var kv = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            void FlushSection()
            {
                if (string.IsNullOrEmpty(currentSection) || kv.Count == 0) return;
                if (kv.TryGetValue("ACTIVE", out string act) && act.Trim() == "0") return;

                string up = currentSection.ToUpperInvariant();
                if (up == "LIGHTING")
                {
                    if (kv.TryGetValue("LIT_MULT", out string lm) && TryParseFloat(lm, out float f))
                        cfg.LitMultiplier = Mathf.Clamp(f, 0.25f, 3.0f);
                }
                else if (up.StartsWith("LIGHT_SERIES"))
                {
                    cfg.LightSeries.Add(new LightSeriesRule
                    {
                        MeshPatterns = SplitPatterns(GetVal(kv, "MESHES")),
                        MaterialPatterns = SplitPatterns(GetVal(kv, "MATERIALS")),
                        Color = ParseCspColor(GetVal(kv, "COLOR"), new Color(1.0f, 0.94f, 0.84f)),
                        RangeM = ParseFloatOr(GetVal(kv, "RANGE"), 42f),
                        SpotAngleDeg = ParseFloatOr(GetVal(kv, "SPOT"), 110f),
                        Offset = ParseVec3(GetVal(kv, "OFFSET"), new Vector3(0f, -0.5f, 0f)),
                        Direction = ParseVec3(GetVal(kv, "DIRECTION"), Vector3.down)
                    });
                }
                else if (up.StartsWith("LIGHT_") && !up.StartsWith("LIGHT_SERIES"))
                {
                    string posRaw = GetVal(kv, "POSITION");
                    if (!string.IsNullOrEmpty(posRaw))
                    {
                        cfg.ExplicitLights.Add(new PointLightRule
                        {
                            Position = ParseVec3(posRaw, Vector3.zero),
                            Color = ParseCspColor(GetVal(kv, "COLOR"), new Color(1.0f, 0.94f, 0.84f)),
                            RangeM = ParseFloatOr(GetVal(kv, "RANGE"), 38f),
                            SpotAngleDeg = ParseFloatOr(GetVal(kv, "SPOT"), 105f),
                            Direction = ParseVec3(GetVal(kv, "DIRECTION"), Vector3.down)
                        });
                    }
                }
                else if (up.StartsWith("MATERIAL_ADJUSTMENT"))
                {
                    string key0 = GetVal(kv, "KEY_0");
                    if (key0.IndexOf("ksEmissive", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        Color em = ParseCspColor(
                            GetVal(kv, "VALUE_0"),
                            new Color(2.4f, 2.2f, 1.8f),
                            normalizeByteColor: true);
                        float peak = Mathf.Max(em.r, Mathf.Max(em.g, em.b));
                        if (peak > 6.0f)
                        {
                            float s = 6.0f / peak;
                            em = new Color(em.r * s, em.g * s, em.b * s, 1f);
                        }
                        cfg.EmissiveRules.Add(new EmissiveRule
                        {
                            MeshPatterns = SplitPatterns(GetVal(kv, "MESHES")),
                            MaterialPatterns = SplitPatterns(GetVal(kv, "MATERIALS")),
                            EmissiveColor = em
                        });
                    }
                }
            }

            string[] lines = iniText.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i];
                int comment = line.IndexOf(';');
                if (comment >= 0) line = line.Substring(0, comment);
                line = line.Trim();
                if (line.Length == 0) continue;

                if (line.StartsWith("[") && line.EndsWith("]"))
                {
                    FlushSection();
                    currentSection = line.Substring(1, line.Length - 2).Trim();
                    kv.Clear();
                    continue;
                }

                int eq = line.IndexOf('=');
                if (eq > 0)
                {
                    string k = line.Substring(0, eq).Trim();
                    string v = line.Substring(eq + 1).Trim();
                    kv[k] = v;
                }
            }
            FlushSection();
            return cfg;
        }

        public static bool MatchesAnyWildcard(string text, string[] patterns)
        {
            if (string.IsNullOrEmpty(text) || patterns == null || patterns.Length == 0) return false;
            for (int i = 0; i < patterns.Length; i++)
            {
                string p = patterns[i];
                if (string.IsNullOrEmpty(p)) continue;
                if (WildcardMatches(text, p))
                    return true;
            }
            return false;
        }

        private static bool WildcardMatches(string text, string pattern)
        {
            int textIndex = 0;
            int patternIndex = 0;
            int lastStar = -1;
            int starMatch = 0;

            while (textIndex < text.Length)
            {
                if (patternIndex < pattern.Length &&
                    (pattern[patternIndex] == '?' ||
                     char.ToUpperInvariant(pattern[patternIndex]) == char.ToUpperInvariant(text[textIndex])))
                {
                    patternIndex++;
                    textIndex++;
                }
                else if (patternIndex < pattern.Length && pattern[patternIndex] == '*')
                {
                    lastStar = patternIndex++;
                    starMatch = textIndex;
                }
                else if (lastStar >= 0)
                {
                    patternIndex = lastStar + 1;
                    textIndex = ++starMatch;
                }
                else
                {
                    return false;
                }
            }

            while (patternIndex < pattern.Length && pattern[patternIndex] == '*')
                patternIndex++;
            return patternIndex == pattern.Length;
        }

        private static string GetVal(Dictionary<string, string> kv, string key) =>
            kv.TryGetValue(key, out string v) ? v : string.Empty;

        private static string[] SplitPatterns(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return Array.Empty<string>();
            string[] parts = raw.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < parts.Length; i++) parts[i] = parts[i].Trim();
            return parts;
        }

        private static bool TryParseFloat(string s, out float v)
        {
            if (float.TryParse(s.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out v) &&
                !float.IsNaN(v) && !float.IsInfinity(v))
                return true;

            v = 0f;
            return false;
        }

        private static float ParseFloatOr(string s, float fallback) =>
            TryParseFloat(s, out float v) ? v : fallback;

        private static Vector3 ParseVec3(string raw, Vector3 fallback)
        {
            if (string.IsNullOrWhiteSpace(raw)) return fallback;
            string[] p = raw.Split(',');
            if (p.Length < 3) return fallback;
            // Convert AC right-handed space into Unity left-handed space (negate X axis).
            if (TryParseFloat(p[0], out float x) && TryParseFloat(p[1], out float y) && TryParseFloat(p[2], out float z))
                return new Vector3(-x, y, z);
            return fallback;
        }

        private static Color ParseCspColor(string raw, Color fallback, bool normalizeByteColor = true)
        {
            if (string.IsNullOrWhiteSpace(raw)) return fallback;
            string[] p = raw.Split(',');
            if (p.Length < 3) return fallback;
            if (!TryParseFloat(p[0], out float r) || !TryParseFloat(p[1], out float g) || !TryParseFloat(p[2], out float b))
                return fallback;
            float mult = (p.Length >= 4 && TryParseFloat(p[3], out float m)) ? m : 1f;
            // Byte-encoded colors are well above normal HDR emission ranges.
            if (normalizeByteColor && (r > 10f || g > 10f || b > 10f)) { r /= 255f; g /= 255f; b /= 255f; }
            return new Color(r * mult, g * mult, b * mult, 1f);
        }
    }
}
