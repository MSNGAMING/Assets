using UnityEngine;

namespace Aether.Hud
{
    /// <summary>
    /// Exact 1:1 color palette, typography, and HSV color math ported from
    /// CMRT Essential HUD v1.0.13 (common/settings.lua & tires/first.lua).
    /// </summary>
    public static class CmrtHudTheme
    {
        // Exact CMRT common/settings.lua colors
        public static readonly Color Transparent    = new Color(0f, 0f, 0f, 0f);
        public static readonly Color White          = Color.white;
        public static readonly Color Black          = Color.black;
        public static readonly Color Red            = new Color(255f / 255f, 31f / 255f, 31f / 255f, 1f);
        public static readonly Color Green          = new Color(9f / 255f, 207f / 255f, 46f / 255f, 1f);
        public static readonly Color LightGreen     = new Color(0f / 255f, 255f / 255f, 133f / 255f, 1f);
        public static readonly Color Yellow         = new Color(255f / 255f, 228f / 255f, 0f / 255f, 1f);
        public static readonly Color Blue           = new Color(33f / 255f, 77f / 255f, 203f / 255f, 1f);
        public static readonly Color LightBg        = new Color(0f, 0f, 0f, 0.45f);
        public static readonly Color Bg             = new Color(0f, 0f, 0f, 0.65f);
        public static readonly Color DarkBg         = new Color(0f, 0f, 0f, 0.75f);
        public static readonly Color DarkestBg      = new Color(0f, 0f, 0f, 0.90f);
        public static readonly Color LightGray      = new Color(142f / 255f, 142f / 255f, 142f / 255f, 0.65f);
        public static readonly Color Gray           = new Color(98f / 255f, 98f / 255f, 98f / 255f, 0.45f);
        public static readonly Color DarkGray       = new Color(27f / 255f, 27f / 255f, 27f / 255f, 1f);
        public static readonly Color TextLightGray  = new Color(1f, 1f, 1f, 0.40f);
        public static readonly Color TextGray       = new Color(209f / 255f, 209f / 255f, 209f / 255f, 1f);
        public static readonly Color TextYellow     = new Color(255f / 255f, 204f / 255f, 49f / 255f, 1f);
        public static readonly Color WarningRed     = new Color(237f / 255f, 58f / 255f, 39f / 255f, 1f);
        public static readonly Color Purple         = new Color(253f / 255f, 56f / 255f, 255f / 255f, 1f);
        public static readonly Color IndicatorYellow= new Color(254f / 255f, 204f / 255f, 55f / 255f, 1f);
        public static readonly Color IndicatorBlue  = new Color(13f / 255f, 157f / 255f, 253f / 255f, 1f);
        public static readonly Color DeltaRed       = new Color(228f / 255f, 43f / 255f, 43f / 255f, 1f);
        public static readonly Color PillBorder     = new Color(90f / 255f, 90f / 255f, 90f / 255f, 0.75f);

        // Exact CMRT tires/first.lua thermal colors
        public static readonly Color TyreRed        = new Color(203f / 255f, 33f / 255f, 33f / 255f, 1f);
        public static readonly Color TyreBlue       = new Color(33f / 255f, 81f / 255f, 203f / 255f, 1f);
        public static readonly Color TyreGreen      = new Color(33f / 255f, 203f / 255f, 41f / 255f, 1f);
        public static readonly Color TyreYellow     = new Color(203f / 255f, 201f / 255f, 33f / 255f, 1f);

        private static Font cachedOptiEdgar;
        private static Font cachedArchivoBold;
        private static Font cachedArchivoMedium;
        private static Font cachedArchivoBlack;
        private static Font cachedFallbackFont;

        public static Font OptiEdgarFont
        {
            get
            {
                if (cachedOptiEdgar == null)
                    cachedOptiEdgar = LoadFontOrFallback("CMRT/Fonts/OPTIEdgarBold-Extended");
                return cachedOptiEdgar;
            }
        }

        public static Font ArchivoBoldFont
        {
            get
            {
                if (cachedArchivoBold == null)
                    cachedArchivoBold = LoadFontOrFallback("CMRT/Fonts/Archivo-SemiExpanded-Bold");
                return cachedArchivoBold;
            }
        }

        public static Font ArchivoMediumFont
        {
            get
            {
                if (cachedArchivoMedium == null)
                    cachedArchivoMedium = LoadFontOrFallback("CMRT/Fonts/Archivo-SemiExpanded-Medium");
                return cachedArchivoMedium;
            }
        }

        public static Font ArchivoBlackFont
        {
            get
            {
                if (cachedArchivoBlack == null)
                    cachedArchivoBlack = LoadFontOrFallback("CMRT/Fonts/Archivo-SemiExpanded-Black");
                return cachedArchivoBlack;
            }
        }

        private static readonly System.Collections.Generic.Dictionary<string, Sprite> CachedFallbackSprites =
            new System.Collections.Generic.Dictionary<string, Sprite>();
        private static readonly System.Collections.Generic.List<Sprite> RuntimeCreatedSprites =
            new System.Collections.Generic.List<Sprite>();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        public static void ClearSpriteCache()
        {
            for (int i = 0; i < RuntimeCreatedSprites.Count; i++)
            {
                if (RuntimeCreatedSprites[i] != null)
                    Object.Destroy(RuntimeCreatedSprites[i]);
            }
            RuntimeCreatedSprites.Clear();
            CachedFallbackSprites.Clear();
            cachedFallbackFont = null;
        }

        public static Sprite LoadSprite(string resourceName)
        {
            if (string.IsNullOrEmpty(resourceName)) return null;
            if (CachedFallbackSprites.TryGetValue(resourceName, out Sprite cached) && cached != null)
                return cached;

            Sprite sp = Resources.Load<Sprite>($"CMRT/{resourceName}");
            if (sp != null)
            {
                CachedFallbackSprites[resourceName] = sp;
                return sp;
            }

            Texture2D tex = Resources.Load<Texture2D>($"CMRT/{resourceName}");
            if (tex == null) return null;

            Sprite created = Sprite.Create(
                tex,
                new Rect(0f, 0f, tex.width, tex.height),
                new Vector2(0.5f, 0.5f),
                100f);
            RuntimeCreatedSprites.Add(created);
            CachedFallbackSprites[resourceName] = created;
            return created;
        }

        public static Texture2D LoadTexture(string resourceName)
        {
            return Resources.Load<Texture2D>($"CMRT/{resourceName}");
        }

        /// <summary>
        /// Exact HSV color interpolation from CMRT common/settings.lua (settings.color_lerp_hsv).
        /// </summary>
        public static Color LerpHsv(Color c1, Color c2, float t)
        {
            t = Mathf.Clamp01(t);
            Color.RGBToHSV(c1, out float h1, out float s1, out float v1);
            Color.RGBToHSV(c2, out float h2, out float s2, out float v2);

            float h = Mathf.Repeat(Mathf.Lerp(h1, h2, t), 1f);
            float s = Mathf.Lerp(s1, s2, t);
            float v = Mathf.Lerp(v1, v2, t);
            Color rgb = Color.HSVToRGB(h, s, v);
            rgb.a = Mathf.Lerp(c1.a, c2.a, t);
            return rgb;
        }

        /// <summary>
        /// Evaluates the exact CMRT tyres color gradient (Cold Blue -> Optimal Green -> Overheated Red).
        /// </summary>
        public static Color EvaluateTyreTempColor(float tempC, float minOptC, float maxOptC, bool brightTextBlue = false)
        {
            Color cold = brightTextBlue ? IndicatorBlue : TyreBlue;
            if (tempC >= minOptC && tempC <= maxOptC)
            {
                return TyreGreen;
            }

            if (tempC > maxOptC)
            {
                float t = Mathf.Clamp01(1f - (tempC - maxOptC) / 30f);
                return LerpHsv(TyreRed, TyreGreen, t);
            }
            else
            {
                float t = Mathf.Clamp01(1f - (minOptC - tempC) / 36f);
                return LerpHsv(cold, TyreGreen, t);
            }
        }

        public static Color EvaluateBrakeTempColor(float discTempC)
        {
            if (discTempC < 250f) return IndicatorBlue;
            if (discTempC < 450f) return Color.Lerp(IndicatorBlue, TyreGreen, (discTempC - 250f) / 200f);
            if (discTempC < 780f) return Color.Lerp(TyreGreen, Yellow, (discTempC - 450f) / 330f);
            return Color.Lerp(Yellow, Red, Mathf.Clamp01((discTempC - 780f) / 260f));
        }

        private static Font LoadFontOrFallback(string path)
        {
            Font f = Resources.Load<Font>(path);
            if (f != null) return f;

            if (cachedFallbackFont == null)
            {
                cachedFallbackFont = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            }
            return cachedFallbackFont;
        }
    }
}
