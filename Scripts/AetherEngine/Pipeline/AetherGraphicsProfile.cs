using System;
using UnityEngine;

namespace Aether.Pipeline
{
    /// <summary>
    /// 6-tier mobile hardware classification modeled for locked 60/90/120 Hz pacing
    /// across budget Android, mid-range, flagship, and 20:9+ ultrawide displays.
    /// </summary>
    public enum AetherHardwareTier
    {
        Auto = 0,
        MobileLow = 1,
        MobileMid = 2,
        MobileMidPlus = 3,
        MobileHigh = 4,
        MobileUltra = 5,
        MobileUltraWide = 6
    }

    public enum AetherReflectionMode
    {
        HemisphereAnalytical = 0,
        BakedProbe = 1,
        RealtimeProbe = 2
    }

    /// <summary>
    /// Granular bitmask controlling every rendering and optimization feature independently.
    /// Every flag maps directly to URP, runtime subsystems, or SRP-Batcher-safe global shader uniforms.
    /// </summary>
    [Flags]
    public enum AetherGraphicsFeatures
    {
        None = 0,
        ClearcoatPaint = 1 << 0,
        MetallicFlakes = 1 << 1,
        BodyworkRainBeads = 1 << 2,
        AsphaltQuartzGlint = 1 << 3,
        TrackPuddles = 1 << 4,
        PuddleRipples = 1 << 5,
        PuddleMirrorReflections = 1 << 6,
        HemisphereReflectionFallback = 1 << 7,
        RealTimeMirrors = 1 << 8,
        UnderbodyContactShadow = 1 << 9,
        VolumetricSprayAndSmoke = 1 << 10,
        HdrPlankSparks = 1 << 11,
        BroadcastClouds = 1 << 12,
        PostProcessBloom = 1 << 13,
        PostProcessTonemapping = 1 << 14,
        SphericalLayerCulling = 1 << 15,

        All = ClearcoatPaint | MetallicFlakes | BodyworkRainBeads | AsphaltQuartzGlint |
              TrackPuddles | PuddleRipples | PuddleMirrorReflections | HemisphereReflectionFallback |
              RealTimeMirrors | UnderbodyContactShadow | VolumetricSprayAndSmoke | HdrPlankSparks |
              BroadcastClouds | PostProcessBloom | PostProcessTonemapping | SphericalLayerCulling
    }

    /// <summary>
    /// Complete serializable graphics & optimization configuration for Aether Engine v3.2.
    /// Can be switched via hardware tier presets, modified live per-parameter, or exported/imported as JSON.
    /// </summary>
    [Serializable]
    public sealed class AetherGraphicsSettings
    {
        [Header("Tier & Pacing")]
        public AetherHardwareTier Tier = AetherHardwareTier.Auto;
        [Range(30, 120)] public int TargetFps = 60;
        [Range(0.50f, 1.25f)] public float RenderScale = 0.90f;
        [Range(0.55f, 1.00f)] public float DynamicResMinScale = 0.72f;
        public bool EnableDynamicThermalScaler = true;
        [Range(2, 8)] public int PhysicsSubSteps = 5;

        [Header("Shadows & Anti-Aliasing")]
        [Range(0f, 200f)] public float ShadowDistanceM = 80f;
        [Range(1, 4)] public int ShadowCascades = 2;
        [Range(1, 4)] public int MsaaSamples = 2;
        [Range(0f, 1f)] public float UnderbodyContactShadowOpacity = 0.78f;

        [Header("Geometry, Textures & Spherical Culling")]
        [Range(0.50f, 2.00f)] public float LodBias = 1.05f;
        [Range(0, 2)] public int TextureMipmapLimit = 0;
        public AnisotropicFiltering AnisoMode = AnisotropicFiltering.ForceEnable;
        [Range(600f, 3500f)] public float FarClipM = 2400f;
        [Range(150f, 1600f)] public float FoliageCullDistanceM = 900f;
        [Range(100f, 1000f)] public float PropsCullDistanceM = 450f;

        [Header("Reflections & Real-Time Mirrors")]
        public AetherReflectionMode ReflectionMode = AetherReflectionMode.BakedProbe;
        [Range(64, 512)] public int MirrorResolution = 256;
        [Range(15, 60)] public int MirrorRefreshHz = 30;
        [Range(80f, 600f)] public float MirrorCullDistanceM = 280f;
        [Range(0f, 1.5f)] public float PuddleReflectionIntensity = 1.0f;
        [Range(0f, 1.5f)] public float HemisphereReflectStrength = 0.65f;

        [Header("Shader Tier & VFX Budgets")]
        [Range(0, 3)] public int ShaderQualityTier = 2; // 0=Low, 1=Mid, 2=High, 3=Ultra
        [Range(0.25f, 1.50f)] public float ParticleBudgetScale = 1.0f;
        public AetherGraphicsFeatures Features = AetherGraphicsFeatures.All;

        public bool HasFeature(AetherGraphicsFeatures flag) => (Features & flag) == flag;

        public void SetFeature(AetherGraphicsFeatures flag, bool enabled)
        {
            if (enabled) Features |= flag;
            else Features &= ~flag;
        }

        public AetherGraphicsSettings Clone()
        {
            return (AetherGraphicsSettings)MemberwiseClone();
        }

        public string ToJson(bool prettyPrint = true) => JsonUtility.ToJson(this, prettyPrint);

        public static AetherGraphicsSettings FromJson(string json)
        {
            if (string.IsNullOrWhiteSpace(json)) return CreatePreset(AetherHardwareTier.MobileHigh);
            AetherGraphicsSettings parsed = JsonUtility.FromJson<AetherGraphicsSettings>(json);
            return parsed ?? CreatePreset(AetherHardwareTier.MobileHigh);
        }

        public static AetherGraphicsSettings CreatePreset(AetherHardwareTier tier)
        {
            switch (tier)
            {
                case AetherHardwareTier.MobileLow:
                    return new AetherGraphicsSettings
                    {
                        Tier = AetherHardwareTier.MobileLow,
                        TargetFps = 60,
                        RenderScale = 0.72f,
                        DynamicResMinScale = 0.60f,
                        EnableDynamicThermalScaler = true,
                        PhysicsSubSteps = 3,
                        ShadowDistanceM = 32f,
                        ShadowCascades = 1,
                        MsaaSamples = 1,
                        UnderbodyContactShadowOpacity = 0.88f,
                        LodBias = 0.72f,
                        TextureMipmapLimit = 1,
                        AnisoMode = AnisotropicFiltering.Enable,
                        FarClipM = 1200f,
                        FoliageCullDistanceM = 400f,
                        PropsCullDistanceM = 200f,
                        ReflectionMode = AetherReflectionMode.HemisphereAnalytical,
                        MirrorResolution = 128,
                        MirrorRefreshHz = 20,
                        MirrorCullDistanceM = 120f,
                        PuddleReflectionIntensity = 0.55f,
                        HemisphereReflectStrength = 0.85f,
                        ShaderQualityTier = 0,
                        ParticleBudgetScale = 0.40f,
                        Features =
                            AetherGraphicsFeatures.TrackPuddles |
                            AetherGraphicsFeatures.HemisphereReflectionFallback |
                            AetherGraphicsFeatures.UnderbodyContactShadow |
                            AetherGraphicsFeatures.PostProcessTonemapping |
                            AetherGraphicsFeatures.SphericalLayerCulling
                    };

                case AetherHardwareTier.MobileMid:
                    return new AetherGraphicsSettings
                    {
                        Tier = AetherHardwareTier.MobileMid,
                        TargetFps = 60,
                        RenderScale = 0.90f,
                        DynamicResMinScale = 0.76f,
                        EnableDynamicThermalScaler = true,
                        PhysicsSubSteps = 4,
                        ShadowDistanceM = 72f,
                        ShadowCascades = 2,
                        MsaaSamples = 2,
                        UnderbodyContactShadowOpacity = 0.82f,
                        LodBias = 0.90f,
                        TextureMipmapLimit = 0,
                        AnisoMode = AnisotropicFiltering.ForceEnable,
                        FarClipM = 1800f,
                        FoliageCullDistanceM = 680f,
                        PropsCullDistanceM = 320f,
                        ReflectionMode = AetherReflectionMode.BakedProbe,
                        MirrorResolution = 192,
                        MirrorRefreshHz = 30,
                        MirrorCullDistanceM = 200f,
                        PuddleReflectionIntensity = 0.80f,
                        HemisphereReflectStrength = 0.55f,
                        ShaderQualityTier = 1,
                        ParticleBudgetScale = 0.65f,
                        Features =
                            AetherGraphicsFeatures.ClearcoatPaint |
                            AetherGraphicsFeatures.MetallicFlakes |
                            AetherGraphicsFeatures.AsphaltQuartzGlint |
                            AetherGraphicsFeatures.TrackPuddles |
                            AetherGraphicsFeatures.PuddleMirrorReflections |
                            AetherGraphicsFeatures.HemisphereReflectionFallback |
                            AetherGraphicsFeatures.UnderbodyContactShadow |
                            AetherGraphicsFeatures.VolumetricSprayAndSmoke |
                            AetherGraphicsFeatures.HdrPlankSparks |
                            AetherGraphicsFeatures.BroadcastClouds |
                            AetherGraphicsFeatures.PostProcessTonemapping |
                            AetherGraphicsFeatures.SphericalLayerCulling
                    };

                case AetherHardwareTier.MobileMidPlus:
                    return new AetherGraphicsSettings
                    {
                        Tier = AetherHardwareTier.MobileMidPlus,
                        TargetFps = 60,
                        RenderScale = 0.95f,
                        DynamicResMinScale = 0.80f,
                        EnableDynamicThermalScaler = true,
                        PhysicsSubSteps = 5,
                        ShadowDistanceM = 95f,
                        ShadowCascades = 2,
                        MsaaSamples = 2,
                        UnderbodyContactShadowOpacity = 0.78f,
                        LodBias = 1.05f,
                        TextureMipmapLimit = 0,
                        AnisoMode = AnisotropicFiltering.ForceEnable,
                        FarClipM = 2200f,
                        FoliageCullDistanceM = 860f,
                        PropsCullDistanceM = 420f,
                        ReflectionMode = AetherReflectionMode.BakedProbe,
                        MirrorResolution = 256,
                        MirrorRefreshHz = 30,
                        MirrorCullDistanceM = 260f,
                        PuddleReflectionIntensity = 0.95f,
                        HemisphereReflectStrength = 0.45f,
                        ShaderQualityTier = 2,
                        ParticleBudgetScale = 0.85f,
                        Features =
                            AetherGraphicsFeatures.All & ~AetherGraphicsFeatures.RealTimeMirrors
                    };

                case AetherHardwareTier.MobileHigh:
                    return new AetherGraphicsSettings
                    {
                        Tier = AetherHardwareTier.MobileHigh,
                        TargetFps = 90,
                        RenderScale = 1.00f,
                        DynamicResMinScale = 0.82f,
                        EnableDynamicThermalScaler = true,
                        PhysicsSubSteps = 6,
                        ShadowDistanceM = 115f,
                        ShadowCascades = 3,
                        MsaaSamples = 4,
                        UnderbodyContactShadowOpacity = 0.75f,
                        LodBias = 1.20f,
                        TextureMipmapLimit = 0,
                        AnisoMode = AnisotropicFiltering.ForceEnable,
                        FarClipM = 2600f,
                        FoliageCullDistanceM = 1100f,
                        PropsCullDistanceM = 560f,
                        ReflectionMode = AetherReflectionMode.BakedProbe,
                        MirrorResolution = 256,
                        MirrorRefreshHz = 45,
                        MirrorCullDistanceM = 340f,
                        PuddleReflectionIntensity = 1.05f,
                        HemisphereReflectStrength = 0.35f,
                        ShaderQualityTier = 2,
                        ParticleBudgetScale = 1.0f,
                        Features = AetherGraphicsFeatures.All
                    };

                case AetherHardwareTier.MobileUltraWide:
                    return new AetherGraphicsSettings
                    {
                        Tier = AetherHardwareTier.MobileUltraWide,
                        TargetFps = 90,
                        RenderScale = 0.92f, // Compensates for 20:9 / 21:9 extra horizontal pixel fill
                        DynamicResMinScale = 0.76f,
                        EnableDynamicThermalScaler = true,
                        PhysicsSubSteps = 6,
                        ShadowDistanceM = 115f,
                        ShadowCascades = 3,
                        MsaaSamples = 4,
                        UnderbodyContactShadowOpacity = 0.75f,
                        LodBias = 1.25f,
                        TextureMipmapLimit = 0,
                        AnisoMode = AnisotropicFiltering.ForceEnable,
                        FarClipM = 2800f,
                        FoliageCullDistanceM = 1150f,
                        PropsCullDistanceM = 580f,
                        ReflectionMode = AetherReflectionMode.BakedProbe,
                        MirrorResolution = 256,
                        MirrorRefreshHz = 45,
                        MirrorCullDistanceM = 360f,
                        PuddleReflectionIntensity = 1.10f,
                        HemisphereReflectStrength = 0.35f,
                        ShaderQualityTier = 3,
                        ParticleBudgetScale = 1.05f,
                        Features = AetherGraphicsFeatures.All
                    };

                case AetherHardwareTier.MobileUltra:
                default:
                    return new AetherGraphicsSettings
                    {
                        Tier = AetherHardwareTier.MobileUltra,
                        TargetFps = 120,
                        RenderScale = 1.00f,
                        DynamicResMinScale = 0.82f,
                        EnableDynamicThermalScaler = true,
                        PhysicsSubSteps = 6,
                        ShadowDistanceM = 135f,
                        ShadowCascades = 4,
                        MsaaSamples = 4,
                        UnderbodyContactShadowOpacity = 0.72f,
                        LodBias = 1.40f,
                        TextureMipmapLimit = 0,
                        AnisoMode = AnisotropicFiltering.ForceEnable,
                        FarClipM = 3200f,
                        FoliageCullDistanceM = 1350f,
                        PropsCullDistanceM = 700f,
                        ReflectionMode = AetherReflectionMode.BakedProbe,
                        MirrorResolution = 384,
                        MirrorRefreshHz = 60,
                        MirrorCullDistanceM = 450f,
                        PuddleReflectionIntensity = 1.15f,
                        HemisphereReflectStrength = 0.30f,
                        ShaderQualityTier = 3,
                        ParticleBudgetScale = 1.25f,
                        Features = AetherGraphicsFeatures.All
                    };
            }
        }
    }
}
