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
        public bool EnableHdr = false;
        [Range(2, 8)] public int PhysicsSubSteps = 5;

        [Header("Shadows & Anti-Aliasing")]
        [Range(0f, 80f)] public float ShadowDistanceM = 55f;
        [Range(1, 2)] public int ShadowCascades = 1;
        [Range(2, 4)] public int MsaaSamples = 2;
        [Range(0f, 1f)] public float UnderbodyContactShadowOpacity = 0.78f;

        [Header("Geometry, Textures & Spherical Culling")]
        [Range(0.50f, 2.00f)] public float LodBias = 1.05f;
        [Range(0, 2)] public int TextureMipmapLimit = 0;
        public AnisotropicFiltering AnisoMode = AnisotropicFiltering.ForceEnable;
        [Range(0.10f, 0.30f)] public float NearClipM = 0.20f;
        [Range(600f, 1000f)] public float FarClipM = 850f;
        [Range(150f, 900f)] public float FoliageCullDistanceM = 520f;
        [Range(100f, 550f)] public float PropsCullDistanceM = 260f;

        [Header("Reflections & Real-Time Mirrors")]
        public AetherReflectionMode ReflectionMode = AetherReflectionMode.BakedProbe;
        [Range(64, 512)] public int MirrorResolution = 256;
        [Range(15, 60)] public int MirrorRefreshHz = 30;
        [Range(80f, 500f)] public float MirrorCullDistanceM = 260f;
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
                        EnableHdr = false,
                        PhysicsSubSteps = 3,
                        ShadowDistanceM = 45f,
                        ShadowCascades = 1,
                        MsaaSamples = 2,
                        UnderbodyContactShadowOpacity = 0.88f,
                        LodBias = 0.75f,
                        TextureMipmapLimit = 1,
                        AnisoMode = AnisotropicFiltering.Enable,
                        NearClipM = 0.20f,
                        FarClipM = 700f,
                        FoliageCullDistanceM = 360f,
                        PropsCullDistanceM = 180f,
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
                            AetherGraphicsFeatures.SphericalLayerCulling
                    };

                case AetherHardwareTier.MobileMid:
                    return new AetherGraphicsSettings
                    {
                        Tier = AetherHardwareTier.MobileMid,
                        TargetFps = 60,
                        RenderScale = 0.88f,
                        DynamicResMinScale = 0.75f,
                        EnableDynamicThermalScaler = true,
                        EnableHdr = false,
                        PhysicsSubSteps = 4,
                        ShadowDistanceM = 55f,
                        ShadowCascades = 1,
                        MsaaSamples = 2,
                        UnderbodyContactShadowOpacity = 0.82f,
                        LodBias = 0.92f,
                        TextureMipmapLimit = 0,
                        AnisoMode = AnisotropicFiltering.ForceEnable,
                        NearClipM = 0.20f,
                        FarClipM = 850f,
                        FoliageCullDistanceM = 520f,
                        PropsCullDistanceM = 260f,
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
                            AetherGraphicsFeatures.BroadcastClouds |
                            AetherGraphicsFeatures.SphericalLayerCulling
                    };

                case AetherHardwareTier.MobileMidPlus:
                    return new AetherGraphicsSettings
                    {
                        Tier = AetherHardwareTier.MobileMidPlus,
                        TargetFps = 60,
                        RenderScale = 0.94f,
                        DynamicResMinScale = 0.78f,
                        EnableDynamicThermalScaler = true,
                        EnableHdr = false,
                        PhysicsSubSteps = 5,
                        ShadowDistanceM = 65f,
                        ShadowCascades = 2,
                        MsaaSamples = 2,
                        UnderbodyContactShadowOpacity = 0.78f,
                        LodBias = 1.05f,
                        TextureMipmapLimit = 0,
                        AnisoMode = AnisotropicFiltering.ForceEnable,
                        NearClipM = 0.20f,
                        FarClipM = 900f,
                        FoliageCullDistanceM = 620f,
                        PropsCullDistanceM = 320f,
                        ReflectionMode = AetherReflectionMode.BakedProbe,
                        MirrorResolution = 256,
                        MirrorRefreshHz = 30,
                        MirrorCullDistanceM = 240f,
                        PuddleReflectionIntensity = 0.95f,
                        HemisphereReflectStrength = 0.45f,
                        ShaderQualityTier = 2,
                        ParticleBudgetScale = 0.85f,
                        Features =
                            AetherGraphicsFeatures.All &
                            ~(AetherGraphicsFeatures.RealTimeMirrors | AetherGraphicsFeatures.PostProcessBloom | AetherGraphicsFeatures.HdrPlankSparks)
                    };

                case AetherHardwareTier.MobileHigh:
                    return new AetherGraphicsSettings
                    {
                        Tier = AetherHardwareTier.MobileHigh,
                        TargetFps = 60,
                        RenderScale = 1.00f,
                        DynamicResMinScale = 0.82f,
                        EnableDynamicThermalScaler = true,
                        EnableHdr = true,
                        PhysicsSubSteps = 6,
                        ShadowDistanceM = 70f,
                        ShadowCascades = 2,
                        MsaaSamples = 4,
                        UnderbodyContactShadowOpacity = 0.75f,
                        LodBias = 1.15f,
                        TextureMipmapLimit = 0,
                        AnisoMode = AnisotropicFiltering.ForceEnable,
                        NearClipM = 0.20f,
                        FarClipM = 1000f,
                        FoliageCullDistanceM = 720f,
                        PropsCullDistanceM = 380f,
                        ReflectionMode = AetherReflectionMode.BakedProbe,
                        MirrorResolution = 256,
                        MirrorRefreshHz = 30,
                        MirrorCullDistanceM = 300f,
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
                        TargetFps = 60,
                        RenderScale = 0.92f, // Compensates for 20:9 / 21:9 extra horizontal pixel fill
                        DynamicResMinScale = 0.76f,
                        EnableDynamicThermalScaler = true,
                        EnableHdr = true,
                        PhysicsSubSteps = 6,
                        ShadowDistanceM = 75f,
                        ShadowCascades = 2,
                        MsaaSamples = 4,
                        UnderbodyContactShadowOpacity = 0.75f,
                        LodBias = 1.20f,
                        TextureMipmapLimit = 0,
                        AnisoMode = AnisotropicFiltering.ForceEnable,
                        NearClipM = 0.20f,
                        FarClipM = 1000f,
                        FoliageCullDistanceM = 760f,
                        PropsCullDistanceM = 400f,
                        ReflectionMode = AetherReflectionMode.BakedProbe,
                        MirrorResolution = 256,
                        MirrorRefreshHz = 30,
                        MirrorCullDistanceM = 320f,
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
                        TargetFps = 90,
                        RenderScale = 1.00f,
                        DynamicResMinScale = 0.82f,
                        EnableDynamicThermalScaler = true,
                        EnableHdr = true,
                        PhysicsSubSteps = 6,
                        ShadowDistanceM = 80f,
                        ShadowCascades = 2,
                        MsaaSamples = 4,
                        UnderbodyContactShadowOpacity = 0.72f,
                        LodBias = 1.30f,
                        TextureMipmapLimit = 0,
                        AnisoMode = AnisotropicFiltering.ForceEnable,
                        NearClipM = 0.20f,
                        FarClipM = 1000f,
                        FoliageCullDistanceM = 820f,
                        PropsCullDistanceM = 420f,
                        ReflectionMode = AetherReflectionMode.BakedProbe,
                        MirrorResolution = 256,
                        MirrorRefreshHz = 45,
                        MirrorCullDistanceM = 360f,
                        PuddleReflectionIntensity = 1.15f,
                        HemisphereReflectStrength = 0.30f,
                        ShaderQualityTier = 3,
                        ParticleBudgetScale = 1.15f,
                        Features = AetherGraphicsFeatures.All
                    };
            }
        }
    }
}
