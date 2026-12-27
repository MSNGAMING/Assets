#if UNITY_EDITOR
using System;
using UnityEditor;
using UnityEngine;

namespace Aether.EditorTools
{
    /// <summary>
    /// Enforces mobile-safe import settings automatically when .meta files are missing or freshly generated
    /// for Resources/CMRT/, Resources/W17_UI/, and Resources/W17_Audio/.
    /// Prevents uncompressed RGBA32 HUD bloat, unwanted mipmaps/NPOT blur, and PCM RAM bloat on Android/iOS.
    /// </summary>
    public sealed class W17AssetImportPolicyPostprocessor : AssetPostprocessor
    {
        private void OnPreprocessTexture()
        {
            if (string.IsNullOrEmpty(assetPath))
                return;

            string norm = assetPath.Replace('\\', '/');
            bool isUiSprite =
                norm.IndexOf("/Resources/CMRT/", StringComparison.OrdinalIgnoreCase) >= 0 ||
                norm.IndexOf("/Resources/W17_UI/", StringComparison.OrdinalIgnoreCase) >= 0;

            if (!isUiSprite)
                return;

            TextureImporter ti = assetImporter as TextureImporter;
            if (ti == null)
                return;

            const int targetMaxSize = 1024;
            ti.textureType = TextureImporterType.Sprite;
            ti.spriteImportMode = SpriteImportMode.Single;
            ti.mipmapEnabled = false;
            ti.npotScale = TextureImporterNPOTScale.None;
            ti.filterMode = FilterMode.Bilinear;
            ti.textureCompression = TextureImporterCompression.Compressed;
            ti.alphaIsTransparency = true;
            ti.isReadable = false;
            ti.maxTextureSize = targetMaxSize;

            ti.SetPlatformTextureSettings(new TextureImporterPlatformSettings
            {
                name = "Standalone",
                overridden = true,
                maxTextureSize = targetMaxSize,
                format = TextureImporterFormat.BC7,
                compressionQuality = 80,
                textureCompression = TextureImporterCompression.Compressed
            });

            ti.SetPlatformTextureSettings(new TextureImporterPlatformSettings
            {
                name = "Android",
                overridden = true,
                maxTextureSize = targetMaxSize,
                format = TextureImporterFormat.ASTC_4x4,
                compressionQuality = 60,
                textureCompression = TextureImporterCompression.Compressed
            });

            ti.SetPlatformTextureSettings(new TextureImporterPlatformSettings
            {
                name = "iPhone",
                overridden = true,
                maxTextureSize = targetMaxSize,
                format = TextureImporterFormat.ASTC_4x4,
                compressionQuality = 60,
                textureCompression = TextureImporterCompression.Compressed
            });
        }

        private void OnPreprocessAudio()
        {
            if (string.IsNullOrEmpty(assetPath))
                return;

            string norm = assetPath.Replace('\\', '/');
            if (norm.IndexOf("/Resources/W17_Audio/", StringComparison.OrdinalIgnoreCase) < 0)
                return;

            AudioImporter ai = assetImporter as AudioImporter;
            if (ai == null)
                return;

            bool isBackfire = norm.IndexOf("w15_backfire_", StringComparison.OrdinalIgnoreCase) >= 0;
            bool isStartup = norm.IndexOf("w15_startup", StringComparison.OrdinalIgnoreCase) >= 0;

            ai.forceToMono = isBackfire;
            ai.loadInBackground = isStartup;

            AudioImporterSampleSettings s = ai.defaultSampleSettings;
            s.compressionFormat = AudioCompressionFormat.Vorbis;
            s.quality = 0.55f;
            s.loadType = isStartup ? AudioClipLoadType.Streaming : AudioClipLoadType.CompressedInMemory;
            s.preloadAudioData = !isStartup;
            ai.defaultSampleSettings = s;

            ai.SetOverrideSampleSettings("Android", s);
            ai.SetOverrideSampleSettings("iPhone", s);
        }
    }
}
#endif
