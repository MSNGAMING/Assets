Shader "Aether/CockpitInterior_URP"
{
    Properties
    {
        _BaseMap ("Cockpit Albedo", 2D) = "white" {}
        _BaseColor ("Base Tint", Color) = (0.14, 0.14, 0.15, 1)
        _OcclusionMap ("Baked Cockpit AO (G)", 2D) = "white" {}
        _OcclusionStrength ("Cockpit AO Depth", Range(0, 1)) = 0.85
        _CarbonMask ("Carbon Fiber Weight", Range(0, 1)) = 0.78
        _CarbonScale ("Carbon 2x2 Twill Scale", Float) = 95.0
        _Smoothness ("Clear Carbon Smoothness", Range(0, 1)) = 0.68
        _AlcantaraRoughness ("Alcantara Grip Roughness", Range(0.5, 1.0)) = 0.92
        [HDR] _EmissionColor ("Dash / Shift-LED Emission", Color) = (0, 0, 0, 1)
        _EmissionMap ("Dash / LED Emission Mask", 2D) = "black" {}
    }

    SubShader
    {
        Tags { "RenderType"="Opaque" "RenderPipeline"="UniversalPipeline" "Queue"="Geometry" }
        LOD 250

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode"="UniversalForward" }
            Cull Back
            ZWrite On

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #pragma shader_feature_local_fragment _EMISSION

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            TEXTURE2D(_BaseMap);      SAMPLER(sampler_BaseMap);
            TEXTURE2D(_OcclusionMap); SAMPLER(sampler_OcclusionMap);
            TEXTURE2D(_EmissionMap);  SAMPLER(sampler_EmissionMap);

            float _AetherControlActive;
            float _AetherShaderTier;

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                float4 _BaseColor;
                float4 _EmissionColor;
                float _OcclusionStrength;
                float _CarbonMask;
                float _CarbonScale;
                float _Smoothness;
                float _AlcantaraRoughness;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float2 uv         : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv         : TEXCOORD0;
                float3 positionWS : TEXCOORD1;
                float3 normalWS   : TEXCOORD2;
                float  fogFactor  : TEXCOORD3;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            // Zero-texture analytical 2x2 diagonal twill carbon-fiber weave pattern (safe for negative UVs + fwidth AA)
            half AetherCarbonTwill(float2 uv, float scale)
            {
                float2 p = uv * scale;
                float fw = max(fwidth(p.x), fwidth(p.y));
                float fade = 1.0 - smoothstep(0.25, 0.90, fw);
                float2 cell = floor(p);
                float2 f = frac(p);
                float s = cell.x + cell.y;
                float diag = s - 4.0 * floor(s * 0.25);
                float warp = step(diag, 1.5);
                float strand = warp > 0.5 ? sin(f.x * 3.14159) : sin(f.y * 3.14159);
                float twill = 0.78 + 0.22 * strand * (warp > 0.5 ? 1.0 : -0.45);
                return (half)lerp(1.0, twill, fade);
            }

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_TRANSFER_INSTANCE_ID(IN, OUT);
                VertexPositionInputs pi = GetVertexPositionInputs(IN.positionOS.xyz);
                OUT.positionCS = pi.positionCS;
                OUT.positionWS = pi.positionWS;
                OUT.normalWS = TransformObjectToWorldNormal(IN.normalOS);
                OUT.uv = TRANSFORM_TEX(IN.uv, _BaseMap);
                OUT.fogFactor = ComputeFogFactor(pi.positionCS.z);
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(IN);

                half4 baseSample = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, IN.uv);
                half3 albedo = baseSample.rgb * (half3)_BaseColor.rgb;
                half aoSample = SAMPLE_TEXTURE2D(_OcclusionMap, sampler_OcclusionMap, IN.uv).g;
                half ao = lerp(1.0h, aoSample, (half)_OcclusionStrength);

                half tier = _AetherControlActive > 0.5 ? (half)_AetherShaderTier : 2.0h;
                half carbonW = (half)_CarbonMask;

                // Apply analytical 2x2 carbon twill weave on Mid/High/Ultra tiers (zero extra texture fetch!)
                half twill = tier >= 1.0h ? AetherCarbonTwill(IN.uv, _CarbonScale) : 1.0h;
                albedo *= lerp(1.0h, twill, carbonW * 0.55h);

                half smoothness = lerp(1.0h - (half)_AlcantaraRoughness, (half)_Smoothness * saturate(twill), carbonW);
                #ifdef _EMISSION
                    half3 emissive = SAMPLE_TEXTURE2D(_EmissionMap, sampler_EmissionMap, IN.uv).rgb * (half3)_EmissionColor.rgb;
                #else
                    half3 emissive = half3(0.0h, 0.0h, 0.0h);
                #endif

                InputData inputData = (InputData)0;
                inputData.positionCS = IN.positionCS;
                inputData.positionWS = IN.positionWS;
                inputData.normalWS = normalize((half3)IN.normalWS);
                inputData.viewDirectionWS = (half3)GetWorldSpaceNormalizeViewDir(IN.positionWS);
                inputData.shadowCoord = TransformWorldToShadowCoord(IN.positionWS);
                inputData.shadowMask = half4(1.0h, 1.0h, 1.0h, 1.0h);
                inputData.fogCoord = IN.fogFactor;
                inputData.bakedGI = SampleSH(inputData.normalWS);
                inputData.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(IN.positionCS);

                SurfaceData surfaceData = (SurfaceData)0;
                surfaceData.albedo = albedo;
                surfaceData.metallic = carbonW * 0.14h;
                surfaceData.smoothness = saturate(smoothness);
                surfaceData.occlusion = ao;
                surfaceData.emission = emissive;
                surfaceData.alpha = 1.0h;

                half4 col = UniversalFragmentPBR(inputData, surfaceData);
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
            #pragma vertex ShadowVert
            #pragma fragment ShadowFrag
            #pragma multi_compile_instancing
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                float4 _BaseColor;
                float4 _EmissionColor;
                float _OcclusionStrength;
                float _CarbonMask;
                float _CarbonScale;
                float _Smoothness;
                float _AlcantaraRoughness;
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

            Varyings ShadowVert(Attributes IN)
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

            half4 ShadowFrag(Varyings IN) : SV_Target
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
                float4 _EmissionColor;
                float _OcclusionStrength;
                float _CarbonMask;
                float _CarbonScale;
                float _Smoothness;
                float _AlcantaraRoughness;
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
