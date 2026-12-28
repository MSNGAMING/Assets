Shader "Aether/CarLivery_URP"
{
    Properties
    {
        _BaseMap ("Base Livery Albedo", 2D) = "white" {}
        _BaseColor ("Base Tint", Color) = (1,1,1,1)
        _BumpMap ("Normal Map", 2D) = "bump" {}
        _BumpScale ("Normal Scale", Range(0, 2)) = 1.0
        _MetallicGlossMap ("Metallic (R) Smoothness (A)", 2D) = "white" {}
        _Metallic ("Metallic", Range(0, 1)) = 0.34
        _Smoothness ("Base Coat Smoothness", Range(0, 1)) = 0.84
        _ClearcoatMask ("Clearcoat Weight", Range(0, 1)) = 0.90
        _ClearcoatSmoothness ("Clearcoat Gloss", Range(0.5, 0.99)) = 0.95
        _FlakeStrength ("Metallic Flake Sparkle", Range(0, 0.35)) = 0.12
        _FlakeScale ("Flake Density", Float) = 210.0
        _FresnelRimBoost ("Grazing Clearcoat Fresnel", Range(0, 0.5)) = 0.18
        _DirtAmount ("Dynamic Track Grime", Range(0, 1)) = 0.0
        _DirtColor ("Track Grime Color", Color) = (0.14, 0.13, 0.12, 1)
        [HDR] _EmissionColor ("Emission Color", Color) = (0,0,0,1)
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
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #pragma shader_feature_local_fragment _EMISSION
            #define _CLEARCOAT 1

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            TEXTURE2D(_BaseMap);          SAMPLER(sampler_BaseMap);
            TEXTURE2D(_BumpMap);          SAMPLER(sampler_BumpMap);
            TEXTURE2D(_MetallicGlossMap); SAMPLER(sampler_MetallicGlossMap);

            float _W17TrackWetness;
            float _W17RainIntensity;
            float _W17CarSpeed01;
            float _AetherControlActive;
            float _AetherShaderTier;
            float4 _AetherFeatureMaskA; // x=Flakes, y=BodyRainBeads, z=QuartzGlint, w=PuddleRipples
            float4 _AetherFeatureMaskB; // x=PuddleMirror, y=HemiReflectFallback, z=Clearcoat, w=Clouds
            float _AetherHemiReflectStrength;

            // Broadcast studio/daylight sky + crisp horizon light-band + asphalt bounce fallback for rich F1 clearcoat reflections
            half3 AetherHemisphereEnv(half3 reflDir, half roughness, half rain, Light mainLight)
            {
                half3 skyZenith = lerp(half3(0.08h, 0.24h, 0.62h), half3(0.13h, 0.17h, 0.23h), rain);
                half3 skyHorizon = lerp(half3(0.84h, 0.91h, 1.00h), half3(0.54h, 0.60h, 0.68h), rain);
                half3 groundBounce = half3(0.08h, 0.09h, 0.10h);
                half3 hemi = reflDir.y >= 0.0h
                    ? lerp(skyHorizon, skyZenith, pow(max(saturate(reflDir.y), 1e-5h), 0.58h))
                    : lerp(skyHorizon * 0.40h, groundBounce, saturate(-reflDir.y * 3.0h));
                // Crisp horizon specular band (simulates bright open horizon wrapping smoothly over curved F1 sidepods & nose)
                half horBand = exp(-reflDir.y * reflDir.y * 18.0h) * lerp(0.55h, 0.25h, roughness);
                hemi += skyHorizon * horBand * (1.0h - rain * 0.45h);
                float sunAlign = max(saturate(dot((float3)reflDir, mainLight.direction)), 1e-5);
                half broadGlint = (half)(pow(sunAlign, lerp(24.0, 6.0, (float)roughness)) * 0.45);
                half sharpGlint = (half)(pow(sunAlign, lerp(140.0, 18.0, (float)roughness)) * 1.65);
                return hemi + (half3)mainLight.color * ((broadGlint + sharpGlint) * mainLight.shadowAttenuation) * (1.0h - rain * 0.55h);
            }

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                float4 _BaseColor;
                float4 _DirtColor;
                float4 _EmissionColor;
                float _BumpScale;
                float _Metallic;
                float _Smoothness;
                float _ClearcoatMask;
                float _ClearcoatSmoothness;
                float _FlakeStrength;
                float _FlakeScale;
                float _FresnelRimBoost;
                float _DirtAmount;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float4 tangentOS  : TANGENT;
                float2 uv         : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv         : TEXCOORD0;
                float3 positionWS : TEXCOORD1;
                float3 positionOS : TEXCOORD2;
                float3 normalWS   : TEXCOORD3;
                float4 tangentWS  : TEXCOORD4;
                float  fogFactor  : TEXCOORD5;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            // Analytical airflow-driven raindrop beads streaking backward along bodywork (zero textures!)
            half2 AetherBodyRainBeads(float3 posOS, float speed01, float time)
            {
                float2 flowUv = float2(posOS.x * 16.0, posOS.z * 9.0 + time * (1.2 + speed01 * 7.5));
                float2 cell = floor(flowUv);
                float2 f = frac(flowUv) - 0.5;
                float h = frac(sin(dot(cell, float2(127.1, 311.7))) * 43758.5453);
                float2 d = f - float2((h - 0.5) * 0.4, 0.0);
                // Stretch droplets longitudinally as speed rises
                d.y /= (1.0 + speed01 * 2.4);
                float r2 = dot(d, d);
                float bead = (1.0 - smoothstep(0.015, 0.085, r2)) * step(0.42, h);
                return (half2)(d * bead * 4.5);
            }

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_TRANSFER_INSTANCE_ID(IN, OUT);
                VertexPositionInputs pi = GetVertexPositionInputs(IN.positionOS.xyz);
                VertexNormalInputs ni = GetVertexNormalInputs(IN.normalOS, IN.tangentOS);
                OUT.positionCS = pi.positionCS;
                OUT.positionWS = pi.positionWS;
                OUT.positionOS = IN.positionOS.xyz;
                OUT.normalWS = ni.normalWS;
                OUT.tangentWS = float4(ni.tangentWS, IN.tangentOS.w);
                OUT.uv = TRANSFORM_TEX(IN.uv, _BaseMap);
                OUT.fogFactor = ComputeFogFactor(pi.positionCS.z);
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(IN);

                half4 baseSample = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, IN.uv);
                half3 albedo = baseSample.rgb * (half3)_BaseColor.rgb;
                half4 mg = SAMPLE_TEXTURE2D(_MetallicGlossMap, sampler_MetallicGlossMap, IN.uv);

                half3 nTS = UnpackNormalScale(SAMPLE_TEXTURE2D(_BumpMap, sampler_BumpMap, IN.uv), (half)_BumpScale);
                half3 nWS = normalize((half3)IN.normalWS);
                half3 tWS = normalize((half3)IN.tangentWS.xyz);
                half3 bWS = cross(nWS, tWS) * (half)IN.tangentWS.w;

                half wet = saturate((half)_W17TrackWetness);
                half rain = saturate((half)_W17RainIntensity);
                half upFacing = saturate(nWS.y * 0.7h + 0.3h);

                half ctrl = _AetherControlActive > 0.5 ? 1.0h : 0.0h;
                half enableFlakes = lerp(1.0h, (half)_AetherFeatureMaskA.x, ctrl);
                half enableRainBeads = lerp(1.0h, (half)_AetherFeatureMaskA.y, ctrl);
                half enableHemiRefl = lerp(1.0h, (half)_AetherFeatureMaskB.y, ctrl);
                half enableClearcoat = lerp(1.0h, (half)_AetherFeatureMaskB.z, ctrl);

                // Animated airflow rain beads on wet bodywork
                if (enableRainBeads > 0.5h && rain > 0.05h && upFacing > 0.15h)
                {
                    half2 beadN = AetherBodyRainBeads(IN.positionOS, saturate(_W17CarSpeed01), _Time.y);
                    nTS = normalize(half3(nTS.xy + beadN * (0.42h * rain * upFacing), nTS.z));
                }

                half3 finalN = normalize(nTS.x * tWS + nTS.y * bWS + nTS.z * nWS);
                half3 viewDirWS = (half3)GetWorldSpaceNormalizeViewDir(IN.positionWS);

                // Dual-frequency metallic paint flake sparkle faded by distance and base metallic mask so matte decals stay clean
                float camDist = length(_WorldSpaceCameraPos - IN.positionWS);
                half flakeFade = (half)(1.0 - smoothstep(10.0, 48.0, camDist));
                half baseMetallic = saturate((half)_Metallic * mg.r);
                half flakeMask = saturate(baseMetallic * 4.0h) * flakeFade * enableFlakes;
                half flakeGlint = 0.0h;
                if (flakeMask > 0.01h)
                {
                    half flakeHash = frac(sin(dot(floor(IN.uv * _FlakeScale), float2(12.9898, 78.233))) * 43758.5453);
                    half flakeFine = frac(sin(dot(floor(IN.uv * _FlakeScale * 1.85), float2(39.346, 11.135))) * 24634.6345);
                    half ndvFlake = saturate(dot(finalN, viewDirWS));
                    flakeGlint = ((flakeHash * 0.6h + flakeFine * 0.4h) - 0.5h) * (half)_FlakeStrength * 1.35h * (0.45h + 0.55h * ndvFlake) * flakeMask;
                }
                half ndv = saturate(dot(finalN, viewDirWS));
                half metallic = saturate(baseMetallic + flakeGlint);
                half smoothness = saturate((half)_Smoothness * mg.a);

                // Grounded lower-body contact AO + dynamic track grime & rubber dust
                half heightMask = 1.0h - smoothstep(0.08h, 0.55h, (half)IN.positionOS.y);
                half lowerAo = lerp(1.0h, 0.68h, 1.0h - smoothstep(0.04h, 0.32h, (half)IN.positionOS.y));
                half dirt = saturate((half)_DirtAmount * heightMask);
                albedo = lerp(albedo, (half3)_DirtColor.rgb, dirt * 0.72h);
                smoothness = lerp(smoothness, 0.18h, dirt);

                // Wet raincoat darkening & mirror-gloss clearcoat boost
                half wetFilm = saturate(wet * 0.55h + rain * 0.45h) * upFacing;
                albedo *= lerp(1.0h, 0.86h, wetFilm * 0.65h);
                half clearcoatMask = saturate(max((half)_ClearcoatMask * (1.0h - dirt), wetFilm * 0.96h)) * enableClearcoat;
                half clearcoatGloss = saturate(lerp((half)_ClearcoatSmoothness, 0.985h, wetFilm));

                InputData inputData = (InputData)0;
                inputData.positionCS = IN.positionCS;
                inputData.positionWS = IN.positionWS;
                inputData.normalWS = finalN;
                inputData.viewDirectionWS = viewDirWS;
                inputData.shadowCoord = TransformWorldToShadowCoord(IN.positionWS);
                inputData.shadowMask = half4(1.0h, 1.0h, 1.0h, 1.0h);
                inputData.fogCoord = IN.fogFactor;
                inputData.bakedGI = SampleSH(finalN);
                inputData.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(IN.positionCS);

                Light cachedMainLight = GetMainLight(inputData.shadowCoord);

                SurfaceData surfaceData = (SurfaceData)0;
                surfaceData.albedo = albedo;
                surfaceData.metallic = metallic;
                surfaceData.smoothness = smoothness;
                surfaceData.occlusion = lowerAo;
                #ifdef _EMISSION
                    surfaceData.emission = (half3)_EmissionColor.rgb;
                #else
                    surfaceData.emission = half3(0.0h, 0.0h, 0.0h);
                #endif
                surfaceData.alpha = 1.0h;
                surfaceData.clearCoatMask = clearcoatMask;
                surfaceData.clearCoatSmoothness = clearcoatGloss;

                half4 col = UniversalFragmentPBR(inputData, surfaceData);

                // Clearcoat Fresnel rim reflection (gated on clearcoat, reuses cachedMainLight & Forward+ probe UV)
                half coatWeight = max(clearcoatMask, enableHemiRefl * enableClearcoat * 0.42h);
                if (coatWeight > 0.01h)
                {
                    half fresnel = (0.05h + 0.95h * pow(max(1.0h - ndv, 1e-5h), 3.6h)) * ((half)_FresnelRimBoost + 0.10h + wetFilm * 0.30h);
                    half3 reflDir = reflect(-viewDirWS, finalN);
                    half3 envSpec;
                    half hemiStr = lerp(0.75h, max(0.50h, (half)_AetherHemiReflectStrength), ctrl);
                    half coatRough = 1.0h - clearcoatGloss;
                    if (enableHemiRefl > 0.5h && ctrl > 0.5h && _AetherShaderTier < 0.5)
                    {
                        envSpec = AetherHemisphereEnv(reflDir, coatRough, rain, cachedMainLight) * hemiStr;
                    }
                    else if (enableHemiRefl > 0.5h)
                    {
                        half3 probeSpec = GlossyEnvironmentReflection(reflDir, IN.positionWS, coatRough, lowerAo, inputData.normalizedScreenSpaceUV);
                        half3 hemiSpec = AetherHemisphereEnv(reflDir, coatRough, rain, cachedMainLight) * hemiStr;
                        envSpec = lerp(probeSpec, hemiSpec, 0.45h);
                    }
                    else
                    {
                        envSpec = GlossyEnvironmentReflection(reflDir, IN.positionWS, coatRough, lowerAo, inputData.normalizedScreenSpaceUV);
                    }
                    col.rgb += envSpec * fresnel * coatWeight;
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
            #pragma target 3.0
            #pragma vertex ShadowPassVertex
            #pragma fragment ShadowPassFragment
            #pragma multi_compile_instancing
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"

            // Exact matching UnityPerMaterial CBUFFER preserves SRP Batcher compatibility across all passes
            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                float4 _BaseColor;
                float4 _DirtColor;
                float4 _EmissionColor;
                float _BumpScale;
                float _Metallic;
                float _Smoothness;
                float _ClearcoatMask;
                float _ClearcoatSmoothness;
                float _FlakeStrength;
                float _FlakeScale;
                float _FresnelRimBoost;
                float _DirtAmount;
            CBUFFER_END

            float3 _LightDirection;
            float3 _LightPosition;

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            Varyings ShadowPassVertex(Attributes IN)
            {
                Varyings OUT;
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_TRANSFER_INSTANCE_ID(IN, OUT);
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

            half4 ShadowPassFragment(Varyings IN) : SV_Target
            {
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
            #pragma target 3.0
            #pragma vertex DepthOnlyVertex
            #pragma fragment DepthOnlyFragment
            #pragma multi_compile_instancing

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                float4 _BaseColor;
                float4 _DirtColor;
                float4 _EmissionColor;
                float _BumpScale;
                float _Metallic;
                float _Smoothness;
                float _ClearcoatMask;
                float _ClearcoatSmoothness;
                float _FlakeStrength;
                float _FlakeScale;
                float _FresnelRimBoost;
                float _DirtAmount;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            Varyings DepthOnlyVertex(Attributes IN)
            {
                Varyings OUT;
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_TRANSFER_INSTANCE_ID(IN, OUT);
                OUT.positionCS = TransformObjectToHClip(IN.positionOS.xyz);
                return OUT;
            }

            half DepthOnlyFragment(Varyings IN) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(IN);
                return IN.positionCS.z;
            }
            ENDHLSL
        }
    }
    FallBack "Universal Render Pipeline/Lit"
}
