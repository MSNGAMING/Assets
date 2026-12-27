Shader "Aether/TrackSurface_URP"
{
    Properties
    {
        _BaseColor ("Base Color", Color) = (1,1,1,1)
        _AlbedoArray ("Albedo Texture2DArray", 2DArray) = "" {}
        _NormalArray ("Normal Texture2DArray", 2DArray) = "" {}
        _DetailNormalMap ("Micro-Tarmac Detail Normal", 2D) = "bump" {}
        _DetailTiling ("Detail Normal Tiling", Float) = 28.0
        _DetailScale ("Detail Normal Strength", Range(0, 1.5)) = 0.45
        _Smoothness ("Global Smoothness Boost", Range(0, 1)) = 0.0
        _AlphaClip ("Alpha Clip", Float) = 0.0
        _Cutoff ("Alpha Cutoff", Range(0, 1)) = 0.45
    }

    SubShader
    {
        Tags { "RenderType"="Opaque" "RenderPipeline"="UniversalPipeline" "Queue"="Geometry" }
        LOD 300

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode"="UniversalForward" }
            Cull Back
            ZWrite On

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma shader_feature_local_fragment _ALPHATEST_ON
            #pragma shader_feature_local_fragment _DETAIL_NORMALMAP
            #pragma multi_compile_fog
            #pragma multi_compile_instancing

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            TEXTURE2D_ARRAY(_AlbedoArray);
            SAMPLER(sampler_AlbedoArray);
            TEXTURE2D_ARRAY(_NormalArray);
            SAMPLER(sampler_NormalArray);
            TEXTURE2D(_DetailNormalMap);
            SAMPLER(sampler_DetailNormalMap);

            float _W17TrackWetness;
            float _W17RainIntensity;
            float _W17RubberGroove;
            float _AetherControlActive;
            float _AetherShaderTier;
            float4 _AetherFeatureMaskA; // x=Flakes, y=BodyRainBeads, z=QuartzGlint, w=PuddleRipples
            float4 _AetherFeatureMaskB; // x=PuddleMirror, y=HemiReflectFallback, z=Clearcoat, w=Clouds
            float _AetherPuddleReflectBoost;

            // 100% SRP-Batcher compliant: zero non-serialized Material arrays!
            // Per-slice color is baked into _AlbedoArray pixels, tiling into uv0,
            // slice index in uv1.x, smoothness in uv1.y, isAsphalt in uv2.x, hasNormal in uv2.y.
            CBUFFER_START(UnityPerMaterial)
                float4 _BaseColor;
                float _DetailTiling;
                float _DetailScale;
                float _Smoothness;
                float _AlphaClip;
                float _Cutoff;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float4 tangentOS  : TANGENT;
                float2 uv0        : TEXCOORD0;
                float2 uv1        : TEXCOORD1; // x = slice index, y = smoothness
                float2 uv2        : TEXCOORD2; // x = isAsphalt, y = hasNormal
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv         : TEXCOORD0;
                nointerpolation float4 sliceMeta : TEXCOORD1; // x=slice, y=smoothness, z=isAsphalt, w=hasNormal
                float3 positionWS : TEXCOORD2;
                float3 normalWS   : TEXCOORD3;
                float4 tangentWS  : TEXCOORD4;
                float  fogFactor  : TEXCOORD5;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            float AetherHash21(float2 p)
            {
                float3 p3 = frac(float3(p.xyx) * 0.1031);
                p3 += dot(p3, p3.yzx + 33.33);
                return frac((p3.x + p3.y) * p3.z);
            }

            half AetherHashNoise(float2 p)
            {
                float2 i = floor(p);
                float2 f = frac(p);
                f = f * f * (3.0 - 2.0 * f);
                float h00 = AetherHash21(i);
                float h10 = AetherHash21(i + float2(1.0, 0.0));
                float h01 = AetherHash21(i + float2(0.0, 1.0));
                float h11 = AetherHash21(i + float2(1.0, 1.0));
                return (half)lerp(lerp(h00, h10, f.x), lerp(h01, h11, f.x), f.y);
            }

            // Zero-texture multi-octave asphalt micro-aggregate normal (crisp chip-seal relief up close, zero far shimmer)
            half2 AetherAsphaltAggregateNormal(float2 worldXZ, half fade)
            {
                half h0 = AetherHashNoise(worldXZ * 2.15);
                half hx = AetherHashNoise((worldXZ + float2(0.08, 0.0)) * 2.15);
                half hz = AetherHashNoise((worldXZ + float2(0.0, 0.08)) * 2.15);
                half f0 = AetherHashNoise(worldXZ * 11.5);
                half fx = AetherHashNoise((worldXZ + float2(0.025, 0.0)) * 11.5);
                half fz = AetherHashNoise((worldXZ + float2(0.0, 0.025)) * 11.5);
                half2 grad = half2((h0 - hx) * 1.15h + (f0 - fx) * 1.65h,
                                   (h0 - hz) * 1.15h + (f0 - fz) * 1.65h);
                return grad * fade;
            }

            // Analytical zero-texture dual-grid raindrop ripple normal perturbation (mobile half-ALU fast!)
            half2 AetherRainRippleLayer(float2 uv, float time)
            {
                float2 cell = floor(uv);
                float2 f = frac(uv) - 0.5;
                float h1 = AetherHash21(cell);
                float h2 = AetherHash21(cell + float2(19.19, 47.73));
                float2 center = float2(h1 - 0.5, h2 - 0.5) * 0.45;
                float2 d = f - center;
                float dist = length(d) + 1e-4;
                float phase = frac(time * 1.45 + h1 * 6.2831);
                float radius = phase * 0.48;
                float ringDelta = dist - radius;
                float envelope = (1.0 - phase) * exp(-ringDelta * ringDelta * 140.0);
                float wave = sin(ringDelta * 48.0) * envelope;
                return (half2)((d / dist) * wave);
            }

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_TRANSFER_INSTANCE_ID(IN, OUT);

                VertexPositionInputs posInputs = GetVertexPositionInputs(IN.positionOS.xyz);
                VertexNormalInputs nrmInputs = GetVertexNormalInputs(IN.normalOS, IN.tangentOS);

                OUT.positionCS = posInputs.positionCS;
                OUT.positionWS = posInputs.positionWS;
                OUT.normalWS = nrmInputs.normalWS;
                OUT.tangentWS = float4(nrmInputs.tangentWS, IN.tangentOS.w);
                OUT.uv = IN.uv0;
                OUT.sliceMeta = float4(IN.uv1.x, IN.uv1.y, IN.uv2.x, IN.uv2.y);
                OUT.fogFactor = ComputeFogFactor(posInputs.positionCS.z);
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(IN);

                int idx = max(0, (int)round(IN.sliceMeta.x));
                half4 albedoSample = SAMPLE_TEXTURE2D_ARRAY(_AlbedoArray, sampler_AlbedoArray, IN.uv, idx);
                #ifdef _ALPHATEST_ON
                if (_AlphaClip > 0.5)
                    clip(albedoSample.a - (half)_Cutoff);
                #endif

                half3 baseCol = albedoSample.rgb * (half3)_BaseColor.rgb;
                half smoothness = saturate(max((half)IN.sliceMeta.y, (half)_Smoothness));
                half isAsphalt = (half)IN.sliceMeta.z;
                half hasNormal = (half)IN.sliceMeta.w;

                half3 nWS = normalize((half3)IN.normalWS);
                half3 tWS = normalize((half3)IN.tangentWS.xyz);
                half3 bWS = cross(nWS, tWS) * (half)IN.tangentWS.w;

                half3 nTS = half3(0, 0, 1);
                if (hasNormal > 0.5h)
                {
                    nTS = UnpackNormal(SAMPLE_TEXTURE2D_ARRAY(_NormalArray, sampler_NormalArray, IN.uv, idx));
                }

                #ifdef _DETAIL_NORMALMAP
                if (isAsphalt > 0.5h && _DetailScale > 0.01)
                {
                    float2 detailUv = IN.positionWS.xz * (_DetailTiling * 0.12);
                    half3 dN = UnpackNormalScale(SAMPLE_TEXTURE2D(_DetailNormalMap, sampler_DetailNormalMap, detailUv), (half)_DetailScale);
                    nTS = normalize(half3(nTS.xy + dN.xy, nTS.z * dN.z));
                }
                #endif

                half ctrl = _AetherControlActive > 0.5 ? 1.0h : 0.0h;
                half enableQuartz = lerp(1.0h, (half)_AetherFeatureMaskA.z, ctrl);
                half enableRipples = lerp(1.0h, (half)_AetherFeatureMaskA.w, ctrl);
                half enablePuddleMirror = lerp(1.0h, (half)_AetherFeatureMaskB.x, ctrl);
                half puddleBoost = lerp(1.0h, max(0.1h, (half)_AetherPuddleReflectBoost), ctrl);

                half shaderTier = ctrl > 0.5h ? (half)_AetherShaderTier : 2.0h;
                half wet = saturate((half)_W17TrackWetness);
                half rain = saturate((half)_W17RainIntensity);
                half puddleMask = 0.0h;
                half microAO = 1.0h;
                half groove = 0.0h;
                float camDist = length(_WorldSpaceCameraPos - IN.positionWS);
                half detailFade = (half)(1.0 - smoothstep(10.0, 95.0, camDist));

                if (isAsphalt > 0.5h)
                {
                    // Multi-scale aggregate breakup + micro-cavity AO keeps main asphalt textured & tactile (never flat grey clay)
                    half aggMacro = AetherHashNoise(IN.positionWS.xz * 0.34);
                    half aggGrain = shaderTier >= 0.5h ? AetherHashNoise(IN.positionWS.xz * 5.6) : 0.5h;
                    baseCol *= lerp(0.90h, 1.08h, aggMacro) * lerp(0.93h, 1.05h, aggGrain * detailFade);
                    if (shaderTier >= 0.5h)
                    {
                        microAO = lerp(1.0h, lerp(0.84h, 1.0h, aggGrain), detailFade);
                        // Procedural chip-seal tarmac normal relief even when _DetailNormalMap is unassigned!
                        half2 procAggN = AetherAsphaltAggregateNormal(IN.positionWS.xz, detailFade * (1.0h - wet * 0.35h));
                        nTS = normalize(half3(nTS.xy + procAggN * 0.52h, nTS.z));
                    }

                    // Realistic dry asphalt calibrated smoothness (micro-grain aggregate + polished rubbered line)
                    half drySmooth = lerp(0.24h, 0.38h, aggMacro);
                    smoothness = max(smoothness, drySmooth * lerp(0.88h, 1.08h, aggGrain));

                    half grooveNoise = AetherHashNoise(IN.positionWS.xz * 0.065);
                    groove = saturate((half)_W17RubberGroove) * grooveNoise * 0.18h;
                    baseCol *= (1.0h - groove);
                    smoothness = saturate(smoothness + groove * 0.52h);

                    if (wet > 0.02h)
                    {
                        // Multi-scale world-space spatial drainage basins + asphalt undulations
                        half basin = AetherHashNoise(IN.positionWS.xz * 0.055);
                        half med = AetherHashNoise(IN.positionWS.xz * 0.19 + float2(7.3, 13.1));
                        half micro = shaderTier >= 0.5h ? AetherHashNoise(IN.positionWS.xz * 0.62) : 0.5h;
                        half puddleHeight = basin * 0.56h + med * 0.30h + micro * 0.14h;

                        // Wet capillary rim around puddles + mirror-flat standing water core
                        half wetRim = smoothstep(0.30h, 0.52h, puddleHeight + wet * 0.18h) * wet;
                        puddleMask = smoothstep(0.47h, 0.66h, puddleHeight + wet * 0.14h) * wet;

                        // Balanced wet asphalt porosity (rich deep tarmac without crushing into black mud)
                        half porosityDarken = lerp(1.0h, 0.56h, saturate(wet * 0.58h + wetRim * 0.42h));
                        baseCol *= porosityDarken;

                        // Standing water flattens tarmac micro-roughness into mirror sheet
                        smoothness = max(smoothness, lerp(0.58h * wet, 0.985h, puddleMask));
                        nTS = normalize(lerp(nTS, half3(0, 0, 1), puddleMask * 0.94h));

                        // Real-time animated raindrop ripple rings inside spatial puddles (Mid/High/Ultra only)!
                        if (shaderTier >= 0.5h && enableRipples > 0.5h && rain > 0.05h && puddleMask > 0.12h)
                        {
                            half2 rip1 = AetherRainRippleLayer(IN.positionWS.xz * 1.85, _Time.y);
                            half2 rip2 = shaderTier >= 1.5h ? AetherRainRippleLayer(IN.positionWS.xz * 2.75 + float2(3.7, 8.2), _Time.y * 1.13 + 0.41) : half2(0.0h, 0.0h);
                            half2 rippleN = (rip1 + rip2) * (0.28h * puddleMask * rain);
                            nTS = normalize(half3(nTS.xy + rippleN, nTS.z));
                        }
                    }
                }

                half3 finalNormalWS = normalize(nTS.x * tWS + nTS.y * bWS + nTS.z * nWS);
                half3 viewDirWS = (half3)GetWorldSpaceNormalizeViewDir(IN.positionWS);

                InputData inputData = (InputData)0;
                inputData.positionCS = IN.positionCS;
                inputData.positionWS = IN.positionWS;
                inputData.normalWS = finalNormalWS;
                inputData.viewDirectionWS = viewDirWS;
                inputData.shadowCoord = TransformWorldToShadowCoord(IN.positionWS);
                inputData.shadowMask = half4(1.0h, 1.0h, 1.0h, 1.0h);
                inputData.fogCoord = IN.fogFactor;
                inputData.bakedGI = SampleSH(finalNormalWS);
                inputData.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(IN.positionCS);

                Light cachedMainLight = GetMainLight(inputData.shadowCoord);

                SurfaceData surfaceData = (SurfaceData)0;
                surfaceData.albedo = baseCol;
                surfaceData.metallic = 0.0h; // Pure dielectric water & asphalt (keeps Fresnel sky reflections crisp & un-tinted!)
                surfaceData.smoothness = smoothness;
                surfaceData.occlusion = microAO;
                surfaceData.alpha = 1.0h;

                half4 col = UniversalFragmentPBR(inputData, surfaceData);

                // Subtle dry sunlit bitumen grazing sheen (gives broadcast tarmac crisp depth toward the sun)
                if (isAsphalt > 0.5h && puddleMask < 0.35h)
                {
                    half ndvDry = saturate(dot(finalNormalWS, viewDirWS));
                    half dryFres = pow(max(1.0h - ndvDry, 1e-5h), 4.2h) * (0.22h + groove * 0.85h) * (1.0h - wet * 0.65h);
                    half3 reflDirDry = reflect(-viewDirWS, finalNormalWS);
                    half sunSheen = pow(max(saturate(dot(reflDirDry, (half3)cachedMainLight.direction)), 1e-5h), 14.0h) * cachedMainLight.shadowAttenuation;
                    half3 skySheenCol = half3(0.42h, 0.52h, 0.68h) * (1.0h - rain * 0.45h);
                    col.rgb += (skySheenCol * 0.35h + (half3)cachedMainLight.color * sunSheen * 0.48h) * dryFres;
                }

                // Subtle sun-raking micro-aggregate asphalt quartz glint (reuse cachedMainLight & shadowAttenuation)
                if (enableQuartz > 0.5h && isAsphalt > 0.5h && puddleMask < 0.35h)
                {
                    half3 halfVec = normalize((half3)cachedMainLight.direction + viewDirWS + 1e-5h);
                    half ndh = saturate(dot(finalNormalWS, halfVec));
                    half grain = AetherHashNoise(IN.positionWS.xz * 24.0);
                    half glint = smoothstep(0.82h, 0.99h, grain) * pow(max(ndh, 1e-5h), 24.0h) * (1.0h - puddleMask * 2.5h) * (1.0h - rain * 0.70h) * detailFade * cachedMainLight.shadowAttenuation;
                    col.rgb += (half3)cachedMainLight.color * glint * 0.58h;
                }

                // Schlick Fresnel sky/horizon mirror reflection on damp tarmac & standing puddles (Forward+ probe UV + storm-sky fallback)
                if (enablePuddleMirror > 0.5h && isAsphalt > 0.5h && (puddleMask > 0.03h || wet > 0.15h))
                {
                    half ndv = saturate(dot(finalNormalWS, viewDirWS));
                    half fresnel = 0.08h + 0.92h * pow(max(1.0h - ndv, 1e-5h), 3.2h);
                    half3 reflDir = reflect(-viewDirWS, finalNormalWS);
                    half reflRough = lerp(0.32h, 0.03h, puddleMask);
                    half3 probeRefl = shaderTier < 0.5h
                        ? half3(0.0h, 0.0h, 0.0h)
                        : GlossyEnvironmentReflection(reflDir, IN.positionWS, reflRough, 1.0h, inputData.normalizedScreenSpaceUV);

                    // Analytical storm/daylight sky horizon fallback guarantees crisp mirror sheen even on zero-probe mobile tiers
                    half3 skyZen = lerp(half3(0.11h, 0.28h, 0.64h), half3(0.14h, 0.18h, 0.24h), rain);
                    half3 skyHor = lerp(half3(0.68h, 0.79h, 0.92h), half3(0.50h, 0.56h, 0.64h), rain);
                    half3 anaSky = lerp(skyHor, skyZen, pow(max(saturate(reflDir.y), 1e-5h), 0.7h));
                    float sunDotF = max(saturate(dot((float3)reflDir, cachedMainLight.direction)), 1e-5);
                    half sunGlow = (half)pow(sunDotF, lerp(24.0, 96.0, (float)puddleMask)) * cachedMainLight.shadowAttenuation;
                    anaSky += (half3)cachedMainLight.color * sunGlow * lerp(0.55h, 0.95h, puddleMask) * (1.0h - rain * 0.45h);

                    half3 reflCol = shaderTier < 0.5h ? anaSky : lerp(probeRefl, anaSky, 0.42h);
                    half reflAmt = saturate(fresnel * max(puddleMask * 0.88h, wet * 0.28h) * puddleBoost);
                    col.rgb = lerp(col.rgb, reflCol, reflAmt * (0.45h + 0.55h * cachedMainLight.shadowAttenuation));
                }

                col.rgb = MixFog(col.rgb, inputData.fogCoord);
                return col;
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
            Cull Back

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
                float _DetailTiling;
                float _DetailScale;
                float _Smoothness;
                float _AlphaClip;
                float _Cutoff;
            CBUFFER_END

            float3 _LightDirection;
            float3 _LightPosition;

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float2 uv0        : TEXCOORD0;
                float2 uv1        : TEXCOORD1;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv         : TEXCOORD0;
                nointerpolation float sliceIdx : TEXCOORD1;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            Varyings ShadowVert(Attributes IN)
            {
                Varyings OUT;
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_TRANSFER_INSTANCE_ID(IN, OUT);
                OUT.uv = IN.uv0;
                OUT.sliceIdx = IN.uv1.x;
                float3 posWS = TransformObjectToWorld(IN.positionOS.xyz);
                float3 nrmWS = TransformObjectToWorldNormal(IN.normalOS);
                #if _CASTING_PUNCTUAL_LIGHT_SHADOW
                    float3 lightDirWS = normalize(_LightPosition - posWS);
                #else
                    float3 lightDirWS = _LightDirection;
                #endif
                float4 positionCS = TransformWorldToHClip(ApplyShadowBias(posWS, nrmWS, lightDirWS));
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
                    int idx = max(0, (int)round(IN.sliceIdx));
                    half a = SAMPLE_TEXTURE2D_ARRAY(_AlbedoArray, sampler_AlbedoArray, IN.uv, idx).a;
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
            Cull Back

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
                float _DetailTiling;
                float _DetailScale;
                float _Smoothness;
                float _AlphaClip;
                float _Cutoff;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv0        : TEXCOORD0;
                float2 uv1        : TEXCOORD1;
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
                OUT.uv = IN.uv0;
                OUT.sliceIdx = IN.uv1.x;
                OUT.positionCS = TransformObjectToHClip(IN.positionOS.xyz);
                return OUT;
            }

            half DepthFrag(Varyings IN) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(IN);
                #ifdef _ALPHATEST_ON
                if (_AlphaClip > 0.5)
                {
                    int idx = max(0, (int)round(IN.sliceIdx));
                    half a = SAMPLE_TEXTURE2D_ARRAY(_AlbedoArray, sampler_AlbedoArray, IN.uv, idx).a;
                    clip(a - (half)_Cutoff);
                }
                #endif
                return IN.positionCS.z;
            }
            ENDHLSL
        }
    }

    // Lightweight mobile fallback SubShader (skips procedural puddle noise, rain ripples, quartz glint, and extra cubemap fetch)
    SubShader
    {
        Tags { "RenderType"="Opaque" "RenderPipeline"="UniversalPipeline" "Queue"="Geometry" }
        LOD 150

        Pass
        {
            Name "ForwardLitMobile"
            Tags { "LightMode"="UniversalForward" }
            Cull Back
            ZWrite On

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex vertMob
            #pragma fragment fragMob
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma shader_feature_local_fragment _ALPHATEST_ON
            #pragma multi_compile_fog
            #pragma multi_compile_instancing

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            TEXTURE2D_ARRAY(_AlbedoArray);
            SAMPLER(sampler_AlbedoArray);
            float _W17TrackWetness;

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseColor;
                float _DetailTiling;
                float _DetailScale;
                float _Smoothness;
                float _AlphaClip;
                float _Cutoff;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float2 uv0        : TEXCOORD0;
                float2 uv1        : TEXCOORD1;
                float2 uv2        : TEXCOORD2; // x = isAsphalt
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv         : TEXCOORD0;
                nointerpolation float2 sliceMeta : TEXCOORD1; // x = slice, y = isAsphalt
                float3 positionWS : TEXCOORD2;
                float3 normalWS   : TEXCOORD3;
                float  fogFactor  : TEXCOORD4;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            Varyings vertMob(Attributes IN)
            {
                Varyings OUT;
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_TRANSFER_INSTANCE_ID(IN, OUT);
                VertexPositionInputs pi = GetVertexPositionInputs(IN.positionOS.xyz);
                OUT.positionCS = pi.positionCS;
                OUT.positionWS = pi.positionWS;
                OUT.normalWS = TransformObjectToWorldNormal(IN.normalOS);
                OUT.uv = IN.uv0;
                OUT.sliceMeta = float2(IN.uv1.x, IN.uv2.x);
                OUT.fogFactor = ComputeFogFactor(pi.positionCS.z);
                return OUT;
            }

            half4 fragMob(Varyings IN) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(IN);
                int idx = max(0, (int)round(IN.sliceMeta.x));
                half4 albedoSample = SAMPLE_TEXTURE2D_ARRAY(_AlbedoArray, sampler_AlbedoArray, IN.uv, idx);
                #ifdef _ALPHATEST_ON
                if (_AlphaClip > 0.5)
                    clip(albedoSample.a - (half)_Cutoff);
                #endif
                half3 albedo = albedoSample.rgb * (half3)_BaseColor.rgb;
                half3 nWS = normalize((half3)IN.normalWS);
                half isAsphalt = (half)IN.sliceMeta.y * saturate(nWS.y);
                half wet = saturate((half)_W17TrackWetness) * isAsphalt;
                albedo *= lerp(1.0h, 0.62h, wet);
                Light mainLight = GetMainLight(TransformWorldToShadowCoord(IN.positionWS));
                half ndotl = saturate(dot(nWS, (half3)mainLight.direction));
                half3 viewDir = (half3)GetWorldSpaceNormalizeViewDir(IN.positionWS);
                half3 halfVec = normalize((half3)mainLight.direction + viewDir + 1e-5h);
                half ndh = max(saturate(dot(nWS, halfVec)), 1e-5h);
                half drySheen = pow(ndh, 14.0h) * (1.0h - wet) * isAsphalt * 0.14h * mainLight.shadowAttenuation;
                half wetSpec = pow(ndh, 36.0h) * wet * 0.45h;
                half3 col = albedo * (SampleSH(nWS) + (half3)mainLight.color * (ndotl * mainLight.shadowAttenuation)) + (half3)mainLight.color * (wetSpec + drySheen);
                return half4(MixFog(col, IN.fogFactor), 1.0h);
            }
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode"="DepthOnly" }
            ZWrite On
            ColorMask R
            Cull Back

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex DepthVertMob
            #pragma fragment DepthFragMob
            #pragma shader_feature_local_fragment _ALPHATEST_ON
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D_ARRAY(_AlbedoArray);
            SAMPLER(sampler_AlbedoArray);

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseColor;
                float _DetailTiling;
                float _DetailScale;
                float _Smoothness;
                float _AlphaClip;
                float _Cutoff;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv0        : TEXCOORD0;
                float2 uv1        : TEXCOORD1;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv         : TEXCOORD0;
                nointerpolation float sliceIdx : TEXCOORD1;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            Varyings DepthVertMob(Attributes IN)
            {
                Varyings OUT;
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_TRANSFER_INSTANCE_ID(IN, OUT);
                OUT.uv = IN.uv0;
                OUT.sliceIdx = IN.uv1.x;
                OUT.positionCS = TransformObjectToHClip(IN.positionOS.xyz);
                return OUT;
            }

            half DepthFragMob(Varyings IN) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(IN);
                #ifdef _ALPHATEST_ON
                if (_AlphaClip > 0.5)
                {
                    int idx = max(0, (int)round(IN.sliceIdx));
                    half a = SAMPLE_TEXTURE2D_ARRAY(_AlbedoArray, sampler_AlbedoArray, IN.uv, idx).a;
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
