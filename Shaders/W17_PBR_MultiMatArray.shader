Shader "W17/PBR_MultiMatArray"
{
    Properties
    {
        _AlbedoArray ("Albedo Texture2DArray", 2DArray) = "" {}
        _NormalArray ("Normal Texture2DArray", 2DArray) = "" {}
        _BaseColor ("Global Tint (Wet Darkening)", Color) = (1,1,1,1)
        _Smoothness ("Global Smoothness Override", Range(0, 1)) = 0.0
        _SmoothnessOverrideWeight ("Smoothness Override Weight", Range(0, 1)) = 0.0
        _AlphaClip ("Alpha Clipping", Float) = 0.0
        _Cutoff ("Alpha Cutoff", Range(0, 1)) = 0.45
        _Cull ("Cull Mode (2=Back, 0=DoubleSided)", Float) = 2.0
    }

    SubShader
    {
        Tags { "RenderType"="Opaque" "RenderPipeline"="UniversalPipeline" "Queue"="Geometry" }
        LOD 250

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode"="UniversalForward" }
            Cull [_Cull]

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma shader_feature_local_fragment _ALPHATEST_ON
            #pragma multi_compile_fog
            #pragma multi_compile_instancing

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            TEXTURE2D_ARRAY(_AlbedoArray);
            SAMPLER(sampler_AlbedoArray);
            TEXTURE2D_ARRAY(_NormalArray);
            SAMPLER(sampler_NormalArray);
            float _W17TrackWetness;
            float _W17RainIntensity;

            float W17Hash21(float2 p)
            {
                float3 p3 = frac(float3(p.xyx) * 0.1031);
                p3 += dot(p3, p3.yzx + 33.33);
                return frac((p3.x + p3.y) * p3.z);
            }

            half W17ValueNoise2D(float2 p)
            {
                float2 i = floor(p);
                float2 f = frac(p);
                f = f * f * (3.0 - 2.0 * f);
                float h00 = W17Hash21(i);
                float h10 = W17Hash21(i + float2(1.0, 0.0));
                float h01 = W17Hash21(i + float2(0.0, 1.0));
                float h11 = W17Hash21(i + float2(1.0, 1.0));
                return (half)lerp(lerp(h00, h10, f.x), lerp(h01, h11, f.x), f.y);
            }

            half2 W17AsphaltAggregateNormal(float2 worldXZ, half fade)
            {
                half h0 = W17ValueNoise2D(worldXZ * 2.15);
                half hx = W17ValueNoise2D((worldXZ + float2(0.08, 0.0)) * 2.15);
                half hz = W17ValueNoise2D((worldXZ + float2(0.0, 0.08)) * 2.15);
                half f0 = W17ValueNoise2D(worldXZ * 11.5);
                half fx = W17ValueNoise2D((worldXZ + float2(0.025, 0.0)) * 11.5);
                half fz = W17ValueNoise2D((worldXZ + float2(0.0, 0.025)) * 11.5);
                return half2((h0 - hx) * 1.15h + (f0 - fx) * 1.65h,
                             (h0 - hz) * 1.15h + (f0 - fz) * 1.65h) * fade;
            }

            half2 W17RainRippleLayer(float2 uv, float time)
            {
                float2 cell = floor(uv);
                float2 f = frac(uv) - 0.5;
                float h1 = W17Hash21(cell);
                float h2 = W17Hash21(cell + float2(19.19, 47.73));
                float2 d = f - float2(h1 - 0.5, h2 - 0.5) * 0.45;
                float dist = length(d) + 1e-4;
                float phase = frac(time * 1.45 + h1 * 6.2831);
                float ringDelta = dist - phase * 0.48;
                float wave = sin(ringDelta * 48.0) * (1.0 - phase) * exp(-ringDelta * ringDelta * 140.0);
                return (half2)((d / dist) * wave);
            }

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseColor;
                float _Smoothness;
                float _SmoothnessOverrideWeight;
                float _AlphaClip;
                float _Cutoff;
                float4 _SliceColors[64];
                float4 _SlicePbr[64];     // x = smoothness, y = metallic, z = bumpScale, w = hasNormal
                float4 _SliceST[64];     // xy = tiling, zw = offset
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float4 tangentOS  : TANGENT;
                float2 uv0        : TEXCOORD0;
                float2 uv2        : TEXCOORD2; // x = material slice index (0..63)
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS  : SV_POSITION;
                float2 uv          : TEXCOORD0;
                nointerpolation float sliceIdx : TEXCOORD1;
                float3 positionWS  : TEXCOORD2;
                float3 normalWS    : TEXCOORD3;
                float4 tangentWS   : TEXCOORD4;
                float  fogFactor   : TEXCOORD5;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_TRANSFER_INSTANCE_ID(IN, OUT);

                int idx = clamp((int)round(IN.uv2.x), 0, 63);
                OUT.sliceIdx = idx;

                float4 st = _SliceST[idx];
                OUT.uv = IN.uv0 * st.xy + st.zw;

                VertexPositionInputs posInputs = GetVertexPositionInputs(IN.positionOS.xyz);
                VertexNormalInputs normInputs = GetVertexNormalInputs(IN.normalOS, IN.tangentOS);

                OUT.positionCS = posInputs.positionCS;
                OUT.positionWS = posInputs.positionWS;
                OUT.normalWS = normInputs.normalWS;
                OUT.tangentWS = float4(normInputs.tangentWS, IN.tangentOS.w);
                OUT.fogFactor = ComputeFogFactor(posInputs.positionCS.z);
                return OUT;
            }

            half4 frag(Varyings IN, FRONT_FACE_TYPE facing : FRONT_FACE_SEMANTIC) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(IN);
                int idx = clamp((int)round(IN.sliceIdx), 0, 63);

                half4 albedoSample = SAMPLE_TEXTURE2D_ARRAY(_AlbedoArray, sampler_AlbedoArray, IN.uv, idx);
                half4 sliceCol = _SliceColors[idx];
                half4 albedo = albedoSample * sliceCol;

                #ifdef _ALPHATEST_ON
                if (_AlphaClip > 0.5h)
                {
                    clip(albedo.a - _Cutoff);
                }
                #endif

                albedo.rgb *= _BaseColor.rgb;

                half4 pbr = _SlicePbr[idx];
                half smoothness = lerp(pbr.x, _Smoothness, _SmoothnessOverrideWeight);
                half metallic = pbr.y;

                // World normal (with double-sided facing flip + optional per-slice normal map)
                float3 N = normalize(IN.normalWS) * IS_FRONT_VFACE(facing, 1.0, -1.0);
                if (pbr.w > 0.5h)
                {
                    half4 nSample = SAMPLE_TEXTURE2D_ARRAY(_NormalArray, sampler_NormalArray, IN.uv, idx);
                    float3 nTS = UnpackNormalScale(nSample, pbr.z);
                    float3 T = normalize(IN.tangentWS.xyz);
                    float3 B = cross(N, T) * IN.tangentWS.w;
                    N = normalize(T * nTS.x + B * nTS.y + N * nTS.z);
                }

                // Detect flat, neutral-toned tarmac/asphalt slices (leaves grass, sand, walls & bright kerbs clean!)
                half luma = dot(albedo.rgb, half3(0.299h, 0.587h, 0.114h));
                half chroma = max(albedo.r, max(albedo.g, albedo.b)) - min(albedo.r, min(albedo.g, albedo.b));
                half isRoadAsphalt = (N.y > 0.80 && metallic < 0.12h && luma < 0.34h && chroma < 0.10h) ? 1.0h : 0.0h;
                float camDist = length(_WorldSpaceCameraPos - IN.positionWS);
                half detailFade = (half)(1.0 - smoothstep(10.0, 95.0, camDist));
                half microAO = 1.0h;

                // Dynamic wet asphalt darkening & 1:1 world-space puddle pooling + rain ripples (matches AetherEnvironmentKernel)
                half wet = (half)saturate(_W17TrackWetness);
                half rain = (half)saturate(_W17RainIntensity);
                half puddle = 0.0h;

                if (isRoadAsphalt > 0.5h)
                {
                    half aggMacro = W17ValueNoise2D(IN.positionWS.xz * 0.34);
                    half aggGrain = W17ValueNoise2D(IN.positionWS.xz * 5.6);
                    albedo.rgb *= lerp(0.90h, 1.08h, aggMacro) * lerp(0.93h, 1.05h, aggGrain * detailFade);
                    microAO = lerp(1.0h, lerp(0.84h, 1.0h, aggGrain), detailFade);
                    half2 aggN = W17AsphaltAggregateNormal(IN.positionWS.xz, detailFade * (1.0h - wet * 0.35h));
                    N = normalize(N + float3(aggN.x * 0.32, 0.0, aggN.y * 0.32));
                    smoothness = max(smoothness, lerp(0.24h, 0.38h, aggMacro) * lerp(0.88h, 1.08h, aggGrain));
                }

                if (wet > 0.01h && isRoadAsphalt > 0.5h)
                {
                    half basin = W17ValueNoise2D(IN.positionWS.xz * 0.055);
                    half med = W17ValueNoise2D(IN.positionWS.xz * 0.19 + float2(7.3, 13.1));
                    half micro = W17ValueNoise2D(IN.positionWS.xz * 0.62);
                    half puddleHeight = basin * 0.56h + med * 0.30h + micro * 0.14h;
                    half wetRim = smoothstep(0.30h, 0.52h, puddleHeight + wet * 0.18h) * wet;
                    puddle = smoothstep(0.47h, 0.66h, puddleHeight + wet * 0.14h) * wet;

                    half wetDarken = lerp(1.0h, 0.56h, saturate(wet * 0.58h + wetRim * 0.42h));
                    albedo.rgb *= wetDarken;
                    smoothness = max(smoothness, lerp(0.56h * wet, 0.985h, puddle));
                    N = normalize(lerp(N, float3(0.0, 1.0, 0.0), puddle * 0.90h));
                    if (rain > 0.05h && puddle > 0.12h)
                    {
                        half2 rip = W17RainRippleLayer(IN.positionWS.xz * 1.85, _Time.y) * (0.24h * puddle * rain);
                        N = normalize(N + float3(rip.x, 0.0, rip.y));
                    }
                }

                float3 V = normalize(GetWorldSpaceViewDir(IN.positionWS));
                float4 shadowCoord = TransformWorldToShadowCoord(IN.positionWS);
                Light mainLight = GetMainLight(shadowCoord);

                // Energy-Conserving Smith-GGX PBR Direct + Skybox Reflection Probe Specular (float D prevents FP16 clamp)
                float3 L = normalize(mainLight.direction);
                float3 H = normalize(L + V + 1e-5);
                half NdotL = saturate(dot(N, L));
                half NdotV = max(saturate(dot(N, V)), 1e-4h);
                float NdotH = saturate(dot(N, H));
                half LdotH = saturate(dot(L, H));

                half perceptualRough = max(0.05h, 1.0h - smoothness);
                float roughness = (float)perceptualRough * (float)perceptualRough;
                float rough2 = max(1e-4, roughness * roughness);
                float dDenom = (NdotH * rough2 - NdotH) * NdotH + 1.0;
                half D = (half)(rough2 / max(1e-7, 3.14159265 * dDenom * dDenom));

                half k = (perceptualRough + 1.0h);
                k = (k * k) * 0.125h;
                half gV = NdotV * (1.0h - k) + k;
                half gL = NdotL * (1.0h - k) + k;
                half Vis = 0.25h / max(0.001h, gV * gL);

                half fresnel = pow(max(1.0h - NdotV, 1e-5h), 5.0h);
                half fresnelH = pow(max(1.0h - LdotH, 1e-5h), 5.0h);
                half3 F0 = lerp(half3(0.04h, 0.04h, 0.04h), albedo.rgb, metallic);
                half3 Fspec = F0 + (1.0h - F0) * fresnelH;
                half3 Fenv = F0 + (max((half3)smoothness, F0) - F0) * fresnel;

                half3 kd = (1.0h - Fspec) * (1.0h - metallic);
                half3 directDiffuse = kd * albedo.rgb * mainLight.color * (NdotL * mainLight.shadowAttenuation);
                half3 directSpec = min(half3(8.0h, 8.0h, 8.0h), Fspec * (D * Vis * 3.14159h)) * mainLight.color * (NdotL * mainLight.shadowAttenuation);

                // Ambient SH + reflection probe / analytical storm-sky Fresnel reflection fallback
                half3 ambient = SampleSH(N) * albedo.rgb * microAO * (1.0h - metallic * 0.5h);
                half3 reflDir = reflect(-V, N);
                half3 probeRefl = GlossyEnvironmentReflection(reflDir, IN.positionWS, perceptualRough, 1.0h, GetNormalizedScreenSpaceUV(IN.positionCS));
                half3 skyZen = lerp(half3(0.11h, 0.28h, 0.64h), half3(0.14h, 0.18h, 0.24h), rain);
                half3 skyHor = lerp(half3(0.68h, 0.79h, 0.92h), half3(0.50h, 0.56h, 0.64h), rain);
                half3 anaSky = lerp(skyHor, skyZen, pow(max(saturate(reflDir.y), 1e-5h), 0.7h));
                half3 envReflect = lerp(probeRefl, anaSky, puddle > 0.04h ? 0.42h : 0.20h) * Fenv;

                half3 finalRgb = directDiffuse + directSpec + ambient + envReflect;
                if (isRoadAsphalt > 0.5h && puddle < 0.35h)
                {
                    half dryFres = pow(max(1.0h - NdotV, 1e-5h), 4.2h) * 0.24h * (1.0h - wet * 0.65h);
                    half sunSheen = pow(max(saturate(dot(reflDir, L)), 1e-5h), 14.0h) * mainLight.shadowAttenuation;
                    half grainHash = W17ValueNoise2D(IN.positionWS.xz * 24.0);
                    half glint = smoothstep(0.83h, 0.99h, grainHash) * pow(max((half)NdotH, 1e-5h), 24.0h) * (1.0h - rain * 0.70h) * detailFade * mainLight.shadowAttenuation;
                    finalRgb += (half3(0.42h, 0.52h, 0.68h) * 0.30h + mainLight.color * sunSheen * 0.45h) * dryFres + mainLight.color * glint * 0.50h;
                }
                if (puddle > 0.04h)
                {
                    half pudFres = (0.08h + 0.92h * pow(max(1.0h - NdotV, 1e-5h), 3.2h)) * puddle * 0.82h;
                    half3 pudCol = lerp(probeRefl, anaSky, 0.42h);
                    finalRgb = lerp(finalRgb, pudCol, saturate(pudFres) * (0.45h + 0.55h * mainLight.shadowAttenuation));
                }
                finalRgb = MixFog(finalRgb, IN.fogFactor);
                return half4(finalRgb, 1.0h);
            }
            ENDHLSL
        }

        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode"="ShadowCaster" }
            ZWrite On
            ZTest LEqual
            ColorMask 0
            Cull [_Cull]

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex ShadowVert
            #pragma fragment ShadowFrag
            #pragma shader_feature_local_fragment _ALPHATEST_ON
            #pragma multi_compile_instancing
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"

            TEXTURE2D_ARRAY(_AlbedoArray);
            SAMPLER(sampler_AlbedoArray);

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseColor;
                float _Smoothness;
                float _SmoothnessOverrideWeight;
                float _AlphaClip;
                float _Cutoff;
                float4 _SliceColors[64];
                float4 _SlicePbr[64];
                float4 _SliceST[64];
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float2 uv0        : TEXCOORD0;
                float2 uv2        : TEXCOORD2;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv         : TEXCOORD0;
                nointerpolation float sliceIdx : TEXCOORD1;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            float3 _LightDirection;
            float3 _LightPosition;

            Varyings ShadowVert(Attributes IN)
            {
                Varyings OUT;
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_TRANSFER_INSTANCE_ID(IN, OUT);
                int idx = clamp((int)round(IN.uv2.x), 0, 63);
                OUT.sliceIdx = idx;
                OUT.uv = IN.uv0 * _SliceST[idx].xy + _SliceST[idx].zw;
                float3 posWS = TransformObjectToWorld(IN.positionOS.xyz);
                float3 normWS = TransformObjectToWorldNormal(IN.normalOS);
                #if _CASTING_PUNCTUAL_LIGHT_SHADOW
                    float3 lightDirWS = normalize(_LightPosition - posWS);
                #else
                    float3 lightDirWS = _LightDirection;
                #endif
                float4 positionCS = TransformWorldToHClip(ApplyShadowBias(posWS, normWS, lightDirWS));
                #if UNITY_REVERSED_Z
                    positionCS.z = min(positionCS.z, positionCS.w * UNITY_NEAR_CLIP_VALUE);
                #else
                    positionCS.z = max(positionCS.z, positionCS.w * UNITY_NEAR_CLIP_VALUE);
                #endif
                OUT.positionCS = positionCS;
                return OUT;
            }

            half4 ShadowFrag(Varyings IN) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(IN);
                #ifdef _ALPHATEST_ON
                if (_AlphaClip > 0.5)
                {
                    int idx = clamp((int)round(IN.sliceIdx), 0, 63);
                    half a = SAMPLE_TEXTURE2D_ARRAY(_AlbedoArray, sampler_AlbedoArray, IN.uv, idx).a * (half)_SliceColors[idx].a;
                    clip(a - (half)_Cutoff);
                }
                #endif
                return 0;
            }
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode"="DepthOnly" }
            ZWrite On
            ColorMask R
            Cull [_Cull]

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex DepthVert
            #pragma fragment DepthFrag
            #pragma shader_feature_local_fragment _ALPHATEST_ON
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D_ARRAY(_AlbedoArray);
            SAMPLER(sampler_AlbedoArray);

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseColor;
                float _Smoothness;
                float _SmoothnessOverrideWeight;
                float _AlphaClip;
                float _Cutoff;
                float4 _SliceColors[64];
                float4 _SlicePbr[64];
                float4 _SliceST[64];
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv0        : TEXCOORD0;
                float2 uv2        : TEXCOORD2;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv         : TEXCOORD0;
                nointerpolation float sliceIdx : TEXCOORD1;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            Varyings DepthVert(Attributes IN)
            {
                Varyings OUT;
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_TRANSFER_INSTANCE_ID(IN, OUT);
                int idx = clamp((int)round(IN.uv2.x), 0, 63);
                OUT.sliceIdx = idx;
                OUT.uv = IN.uv0 * _SliceST[idx].xy + _SliceST[idx].zw;
                OUT.positionCS = TransformObjectToHClip(IN.positionOS.xyz);
                return OUT;
            }

            half DepthFrag(Varyings IN) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(IN);
                #ifdef _ALPHATEST_ON
                if (_AlphaClip > 0.5)
                {
                    int idx = clamp((int)round(IN.sliceIdx), 0, 63);
                    half a = SAMPLE_TEXTURE2D_ARRAY(_AlbedoArray, sampler_AlbedoArray, IN.uv, idx).a * (half)_SliceColors[idx].a;
                    clip(a - (half)_Cutoff);
                }
                #endif
                return IN.positionCS.z;
            }
            ENDHLSL
        }
    }
    FallBack "Universal Render Pipeline/Lit"
}
