Shader "Aether/BroadcastSky_URP"
{
    Properties
    {
        _ZenithColor ("Zenith Sky Color", Color) = (0.09, 0.26, 0.64, 1)
        _HorizonColor ("Horizon Haze Color", Color) = (0.70, 0.80, 0.92, 1)
        _GroundColor ("Ground Bounce Color", Color) = (0.18, 0.20, 0.22, 1)
        _SunColor ("Sun Halo Color", Color) = (1.0, 0.95, 0.84, 1)
        _SunSize ("Sun Disk Sharpness", Range(64, 1024)) = 650.0
        _MieStrength ("Sun Mie Halo Strength", Range(0, 2)) = 0.88
        _CloudCoverage ("Dry Cloud Coverage", Range(0, 1)) = 0.36
        _CloudSpeed ("Cloud Drift Speed", Range(0, 0.2)) = 0.015
        _Exposure ("Sky Exposure", Range(0.4, 2.5)) = 1.28
    }

    SubShader
    {
        Tags { "Queue"="Background" "RenderType"="Background" "PreviewType"="Skybox" "RenderPipeline"="UniversalPipeline" }
        Cull Off
        ZWrite Off

        Pass
        {
            Name "BroadcastSky"
            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex vert
            #pragma fragment frag

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            float _W17RainIntensity;
            float _AetherControlActive;
            float _AetherShaderTier;
            float4 _AetherFeatureMaskB; // w = BroadcastClouds
            float _AetherTodActive;
            float4 _AetherTodZenithColor;
            float4 _AetherTodHorizonColor;
            float4 _AetherTodGroundColor;
            float4 _AetherTodSunHaloColor;
            float _AetherNightFactor;
            float _AetherTodSkyExposure;

            CBUFFER_START(UnityPerMaterial)
                half4 _ZenithColor;
                half4 _HorizonColor;
                half4 _GroundColor;
                half4 _SunColor;
                half  _SunSize;
                half  _MieStrength;
                half  _CloudCoverage;
                half  _CloudSpeed;
                half  _Exposure;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 dirWS      : TEXCOORD0;
            };

            float SkyHash21(float2 p)
            {
                float3 p3 = frac(float3(p.xyx) * 0.1031);
                p3 += dot(p3, p3.yzx + 33.33);
                return frac((p3.x + p3.y) * p3.z);
            }

            half SkyHash(float2 p)
            {
                float2 i = floor(p);
                float2 f = frac(p);
                f = f * f * (3.0 - 2.0 * f);
                float h00 = SkyHash21(i);
                float h10 = SkyHash21(i + float2(1.0, 0.0));
                float h01 = SkyHash21(i + float2(0.0, 1.0));
                float h11 = SkyHash21(i + float2(1.0, 1.0));
                return (half)lerp(lerp(h00, h10, f.x), lerp(h01, h11, f.x), f.y);
            }

            half SkyFbm(float2 p)
            {
                half v = 0.0h;
                v += 0.54h * SkyHash(p);
                v += 0.28h * SkyHash(p * 2.13 + float2(5.2, 1.3));
                v += 0.18h * SkyHash(p * 4.41 + float2(9.7, 4.8));
                return v;
            }

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                OUT.positionCS = TransformObjectToHClip(IN.positionOS.xyz);
                OUT.dirWS = IN.positionOS.xyz;
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                float3 dirF = normalize(IN.dirWS);
                half3 dir = (half3)dirF;
                half rain = saturate((half)_W17RainIntensity);
                half up = dir.y;

                // 1. Rayleigh Sky Gradient (Dry vivid European cobalt <-> Dramatic overcast storm slate)
                half tod = _AetherTodActive > 0.5 ? 1.0h : 0.0h;
                half night = saturate((half)_AetherNightFactor * tod);
                half3 dryZenith = lerp(_ZenithColor.rgb, (half3)_AetherTodZenithColor.rgb, tod);
                half3 dryHorizon = lerp(_HorizonColor.rgb, (half3)_AetherTodHorizonColor.rgb, tod);
                half3 groundBase = lerp(_GroundColor.rgb, (half3)_AetherTodGroundColor.rgb, tod);
                half3 sunHaloBase = lerp(_SunColor.rgb, (half3)_AetherTodSunHaloColor.rgb, tod);
                half3 stormZenith = half3(0.13h, 0.17h, 0.23h);
                half3 stormHorizon = half3(0.52h, 0.58h, 0.66h);

                half3 zenithCol = lerp(dryZenith, stormZenith, rain);
                half3 horizonCol = lerp(dryHorizon, stormHorizon, rain);

                half horizonFactor = pow(max(1.0h - saturate(up), 1e-5h), 2.4h);
                half3 sky = lerp(zenithCol, horizonCol, horizonFactor);

                // Ground hemisphere bounce
                if (up < 0.0h)
                {
                    half gBlend = saturate(-up * 4.5h);
                    half3 gCol = lerp(groundBase, groundBase * 0.65h, rain);
                    sky = lerp(horizonCol, gCol, gBlend);
                }

                // 2. Mie Atmospheric Solar Aureole & Crisp Broadcast Sun Disk (float math prevents FP16 disk banding!)
                Light mainLight = GetMainLight();
                float sunLen = length(mainLight.direction);
                float3 sunDirF = sunLen > 1e-4 ? (mainLight.direction / sunLen) : float3(0.0, 1.0, 0.0);
                float sunDotF = max(saturate(dot(dirF, sunDirF)), 1e-5);
                half mieHalo = (half)(pow(sunDotF, 5.5) * (float)_MieStrength) * (1.0h - rain * 0.58h) * (1.0h - night * 0.85h);
                half sunCore = (half)(pow(sunDotF, (float)_SunSize) * 4.4) * (1.0h - rain * 0.92h) * (1.0h - night * 0.92h);
                half3 stormSunTint = lerp(sunHaloBase, half3(0.76h, 0.83h, 0.92h), rain * 0.72h);
                sky += stormSunTint * (mieHalo * 0.48h + sunCore) * saturate(up * 5.0h + 0.15h);

                // Subtle high-altitude night starfield (float3 dir prevents half precision grid snapping)
                if (night > 0.25h && dirF.y > 0.08 && rain < 0.75h)
                {
                    float2 starGrid = floor(dirF.xz / max(0.15, dirF.y) * 140.0);
                    float sHash = SkyHash21(starGrid);
                    half star = step(0.9965, sHash) * (half)((sHash - 0.9965) * 280.0);
                    sky += half3(0.85h, 0.90h, 1.0h) * star * night * (1.0h - rain) * smoothstep(0.08h, 0.35h, up);
                }

                // 3. Tier-scaled Procedural Motorsport Cloud Deck (wrapped time prevents precision drift)
                half tier = _AetherControlActive > 0.5 ? (half)_AetherShaderTier : 1.0h;
                half enableClouds = _AetherControlActive > 0.5 ? (half)_AetherFeatureMaskB.w : 1.0h;
                if (enableClouds > 0.5h && tier >= 0.5h && dirF.y > 0.015)
                {
                    float drift = fmod(_Time.y * (float)_CloudSpeed, 1024.0);
                    float2 cloudUv = dirF.xz / (max(0.06, dirF.y) + 0.14) * 1.15;
                    cloudUv += float2(drift, drift * 0.42);
                    half n1 = SkyFbm(cloudUv);
                    half cloudNoise = tier >= 1.5h
                        ? (n1 * 0.65h + SkyFbm(cloudUv * 1.9 + float2(3.4, -2.1)) * 0.35h)
                        : n1;

                    half cov = lerp(_CloudCoverage, 0.92h, rain);
                    half edgeLow = saturate(0.76h - cov * 0.62h);
                    half cloudMask = smoothstep(edgeLow, edgeLow + 0.34h, cloudNoise);
                    // Horizon atmospheric fade so clouds blend seamlessly into distance mist
                    cloudMask *= smoothstep(0.015h, 0.18h, up);

                    // Sun silver-lining on cloud edges + sculpted storm-cloud belly relief (Spa / Silverstone rain look)
                    half silverLine = (half)pow(sunDotF, 4.5) * (1.0h - cloudMask * 0.40h) * (1.0h - rain * 0.35h);
                    half3 litCloud = lerp(half3(0.97h, 0.98h, 1.00h), half3(0.58h, 0.64h, 0.72h), rain);
                    half3 darkBelly = lerp(half3(0.52h, 0.60h, 0.72h), half3(0.16h, 0.19h, 0.24h), rain);
                    litCloud *= lerp(1.0h, 0.14h, night);
                    darkBelly *= lerp(1.0h, 0.10h, night);
                    half cloudShade = smoothstep(0.25h, 0.85h, cloudNoise);
                    half3 cloudCol = lerp(darkBelly, litCloud, cloudShade) + stormSunTint * silverLine * 0.58h * (1.0h - night * 0.85h);

                    sky = lerp(sky, cloudCol, cloudMask * lerp(0.74h, 0.90h, rain));
                }

                half baseExp = lerp(_Exposure, max(0.4h, (half)_AetherTodSkyExposure), tod);
                half expScale = lerp(baseExp, baseExp * 0.86h, rain);
                return half4(sky * expScale, 1.0h);
            }
            ENDHLSL
        }
    }
    Fallback "Skybox/Procedural"
}
