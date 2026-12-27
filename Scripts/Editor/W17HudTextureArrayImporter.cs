#if UNITY_EDITOR
using System;
using UnityEditor;
using UnityEngine;

namespace Aether.EditorTools
{
    /// <summary>
    /// Automatically imports the 4 packed Ákos Fődi HUD flipbook PNGs under Assets/Resources/W17_Huds/
    /// as native hardware-compressed Unity Texture2DArray assets (ASTC_6x6 on Android, DXT5 on Desktop)
    /// so all 1,240+ animation frames render from 1 Texture2DArray bind per HUD with zero texture swaps.
    /// Uses OnPreprocessTexture (never calls SaveAndReimport during OnPostprocessAllAssets -> zero import loops).
    /// </summary>
    public sealed class W17HudTextureArrayImporter : AssetPostprocessor
    {
        private readonly struct HudArraySpec
        {
            public readonly string FileName;
            public readonly int Columns;
            public readonly int Rows;

            public HudArraySpec(string fileName, int cols, int rows)
            {
                FileName = fileName;
                Columns = cols;
                Rows = rows;
            }
        }

        private static readonly HudArraySpec[] ArraySpecs =
        {
            new HudArraySpec("W17_HUD_F1_2004_08.png", 21, 14),
            new HudArraySpec("W17_HUD_F1_2016.png",    13, 13),
            new HudArraySpec("W17_HUD_WEC_2016.png",    8, 61),
            new HudArraySpec("W17_HUD_F1_2019_21.png", 17, 18),
        };

        private const string DigitsAtlasName = "W17_HUD_F1_2016_Digits.png";

        private void OnPreprocessTexture()
        {
            if (string.IsNullOrEmpty(assetPath))
                return;

            string norm = assetPath.Replace('\\', '/');
            if (!norm.Contains("/W17_Huds/"))
                return;

            TextureImporter importer = assetImporter as TextureImporter;
            if (importer == null)
                return;

            foreach (HudArraySpec spec in ArraySpecs)
            {
                if (norm.EndsWith("/" + spec.FileName, StringComparison.OrdinalIgnoreCase))
                {
                    ConfigureArrayImporter(importer, spec.Columns, spec.Rows);
                    return;
                }
            }

            if (norm.EndsWith("/" + DigitsAtlasName, StringComparison.OrdinalIgnoreCase))
            {
                ConfigureDigitsAtlasImporter(importer);
            }
        }

        private static bool ConfigureArrayImporter(TextureImporter importer, int cols, int rows)
        {
            bool changed = false;
            TextureImporterSettings settings = new TextureImporterSettings();
            importer.ReadTextureSettings(settings);

            if (settings.textureType != TextureImporterType.Default) { settings.textureType = TextureImporterType.Default; changed = true; }
            if (settings.textureShape != TextureImporterShape.Texture2DArray) { settings.textureShape = TextureImporterShape.Texture2DArray; changed = true; }
            if (settings.flipbookColumns != cols) { settings.flipbookColumns = cols; changed = true; }
            if (settings.flipbookRows != rows) { settings.flipbookRows = rows; changed = true; }
            if (settings.mipmapEnabled) { settings.mipmapEnabled = false; changed = true; }
            if (!settings.sRGBTexture) { settings.sRGBTexture = true; changed = true; }
            if (settings.alphaSource != TextureImporterAlphaSource.FromInput) { settings.alphaSource = TextureImporterAlphaSource.FromInput; changed = true; }
            if (!settings.alphaIsTransparency) { settings.alphaIsTransparency = true; changed = true; }
            if (settings.npotScale != TextureImporterNPOTScale.None) { settings.npotScale = TextureImporterNPOTScale.None; changed = true; }
            if (settings.wrapMode != TextureWrapMode.Clamp) { settings.wrapMode = TextureWrapMode.Clamp; changed = true; }
            if (settings.filterMode != FilterMode.Bilinear) { settings.filterMode = FilterMode.Bilinear; changed = true; }
            if (settings.readable) { settings.readable = false; changed = true; }

            int sliceCount = cols * rows;
            if (sliceCount > 256)
            {
                Debug.LogWarning($"[W17HudTextureArrayImporter] '{importer.assetPath}' has {sliceCount} slices (>256 GLES 3.0 minimum GL_MAX_ARRAY_TEXTURE_LAYERS). Split or decimate to <=256 slices for broad mobile compatibility.");
            }

            if (changed)
                importer.SetTextureSettings(settings);

            if (importer.maxTextureSize > 4096 && (EditorUserBuildSettings.activeBuildTarget == BuildTarget.Android || EditorUserBuildSettings.activeBuildTarget == BuildTarget.iOS))
            {
                importer.maxTextureSize = 4096;
                changed = true;
            }
            else if (importer.maxTextureSize < 4096)
            {
                importer.maxTextureSize = 4096;
                changed = true;
            }

            // Cap Texture2DArray size at 4096px (GLES 3.0 / mid-tier Android safe ceiling; avoids 127+ MiB Standalone DXT5@8K bloat).
            changed |= SetPlatformSettings(importer, "Android", 4096, TextureImporterFormat.ASTC_6x6);
            changed |= SetPlatformSettings(importer, "iPhone", 4096, TextureImporterFormat.ASTC_6x6);
            changed |= SetPlatformSettings(importer, "Standalone", 4096, TextureImporterFormat.DXT5);
            return changed;
        }

        private static bool ConfigureDigitsAtlasImporter(TextureImporter importer)
        {
            bool changed = false;
            TextureImporterSettings settings = new TextureImporterSettings();
            importer.ReadTextureSettings(settings);

            if (settings.textureType != TextureImporterType.Default) { settings.textureType = TextureImporterType.Default; changed = true; }
            if (settings.textureShape != TextureImporterShape.Texture2D) { settings.textureShape = TextureImporterShape.Texture2D; changed = true; }
            if (settings.mipmapEnabled) { settings.mipmapEnabled = false; changed = true; }
            if (!settings.sRGBTexture) { settings.sRGBTexture = true; changed = true; }
            if (settings.alphaSource != TextureImporterAlphaSource.FromInput) { settings.alphaSource = TextureImporterAlphaSource.FromInput; changed = true; }
            if (!settings.alphaIsTransparency) { settings.alphaIsTransparency = true; changed = true; }
            if (settings.npotScale != TextureImporterNPOTScale.None) { settings.npotScale = TextureImporterNPOTScale.None; changed = true; }
            if (settings.wrapMode != TextureWrapMode.Clamp) { settings.wrapMode = TextureWrapMode.Clamp; changed = true; }
            if (settings.filterMode != FilterMode.Bilinear) { settings.filterMode = FilterMode.Bilinear; changed = true; }
            if (settings.readable) { settings.readable = false; changed = true; }

            if (changed)
                importer.SetTextureSettings(settings);

            changed |= SetPlatformSettings(importer, "Android", 1024, TextureImporterFormat.ASTC_4x4);
            changed |= SetPlatformSettings(importer, "iPhone", 1024, TextureImporterFormat.ASTC_4x4);
            changed |= SetPlatformSettings(importer, "Standalone", 1024, TextureImporterFormat.DXT5);
            return changed;
        }

        private static bool SetPlatformSettings(TextureImporter importer, string platform, int maxSize, TextureImporterFormat fmt)
        {
            TextureImporterPlatformSettings ps = importer.GetPlatformTextureSettings(platform);
            if (ps.overridden && ps.maxTextureSize == maxSize && ps.format == fmt && ps.compressionQuality == 50)
                return false;

            ps.overridden = true;
            ps.maxTextureSize = maxSize;
            ps.format = fmt;
            ps.compressionQuality = 50;
            importer.SetPlatformTextureSettings(ps);
            return true;
        }

        /// <summary>
        /// Called once by 1. ONE-CLICK FULL AUTO-SETUP to guarantee all HUD Texture2DArrays are configured
        /// even if the PNGs were imported before C# scripts compiled.
        /// </summary>
        public static int EnsureAllHudArraysConfigured(bool logSummary = true)
        {
            int reimported = 0;
            string root = "Assets/Resources/W17_Huds/";

            foreach (HudArraySpec spec in ArraySpecs)
            {
                string path = root + spec.FileName;
                TextureImporter importer = AssetImporter.GetAtPath(path) as TextureImporter;
                if (importer == null) continue;

                if (ConfigureArrayImporter(importer, spec.Columns, spec.Rows))
                {
                    importer.SaveAndReimport();
                    reimported++;
                }

                int slices = spec.Columns * spec.Rows;
                if (slices > 256)
                {
                    Debug.LogWarning(
                        $"[W17 HUD Arrays] '{spec.FileName}' has {slices} Texture2DArray slices (> 256 GLES 3.0 guaranteed minimum). " +
                        "Split/decimate frames or replace with procedural vector UI before shipping to budget Android GPUs.");
                }
            }

            string digitsPath = root + DigitsAtlasName;
            TextureImporter digitsImp = AssetImporter.GetAtPath(digitsPath) as TextureImporter;
            if (digitsImp != null && ConfigureDigitsAtlasImporter(digitsImp))
            {
                digitsImp.SaveAndReimport();
                reimported++;
            }

            if (logSummary)
                Debug.Log($"[W17 HUD Arrays] Verified 4 Texture2DArray HUDs + F1 2016 Digits Atlas ({reimported} updated).");

            return reimported;
        }
    }
}
#endif
