Shader "Aether/Foliage_URP"
{
    Properties
    {
        _BaseMap ("Foliage Albedo (RGBA Cutout)", 2D) = "white" {}
        _BaseColor ("Tint", Color) = (1,1,1,1)
        _Cutoff ("Alpha Cutoff", Range(0.1, 0.9)) = 0.42
        _WindSpeed ("Wind Speed", Range(0, 4)) = 1.35
        _WindAmplitude ("Wind Sway Amplitude (m)", Range(0, 0.35)) = 0.08
        _Translucency ("Backlit Sunlight Translucency", Range(0, 0.8)) = 0.25
    }

    SubShader
    {
        Tags { "RenderType"="TransparentCutout" "RenderPipeline"="UniversalPipeline" "Queue"="AlphaTest" }
        LOD 200

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode"="UniversalForward" }
            Cull Off
            ZWrite On
            AlphaToMask On

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_fog
            #pragma multi_compile_instancing

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            TEXTURE2D(_BaseMap);
            SAMPLER(sampler_BaseMap);
            float _W17RainIntensity;
            float _W17TrackWetness;

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                float4 _BaseColor;
                float _Cutoff;
                float _WindSpeed;
                float _WindAmplitude;
                float _Translucency;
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

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_TRANSFER_INSTANCE_ID(IN, OUT);

                float rainW = saturate(_W17RainIntensity);
                float windSpd = _WindSpeed * (1.0 + rainW * 1.15);
                float windAmp = _WindAmplitude * (1.0 + rainW * 0.85);
                float3 posWS = TransformObjectToWorld(IN.positionOS.xyz);
                float phase = _Time.y * windSpd + posWS.x * 0.23 + posWS.z * 0.19;
                float sway = sin(phase) * windAmp * saturate(IN.uv.y);
                posWS.x += sway;
                posWS.z += sway * 0.65;

                OUT.positionWS = posWS;
                OUT.positionCS = TransformWorldToHClip(posWS);
                OUT.normalWS = TransformObjectToWorldNormal(IN.normalOS);
                OUT.uv = TRANSFORM_TEX(IN.uv, _BaseMap);
                OUT.fogFactor = ComputeFogFactor(OUT.positionCS.z);
                return OUT;
            }

            half4 frag(Varyings IN, FRONT_FACE_TYPE facing : FRONT_FACE_SEMANTIC) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(IN);
                half4 tex = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, IN.uv);
                half fw = max(fwidth(tex.a), 1e-4h);
                half alphaCov = saturate((tex.a - (half)_Cutoff) / fw + 0.5h);
                clip(tex.a - (half)_Cutoff);

                half rain = saturate((half)_W17RainIntensity);
                half wet = saturate((half)_W17TrackWetness);
                half3 albedo = tex.rgb * (half3)_BaseColor.rgb * lerp(1.0h, 0.72h, saturate(wet * 0.6h + rain * 0.4h));
                half faceSign = IS_FRONT_VFACE(facing, 1.0h, -1.0h);
                half3 nWS = normalize((half3)IN.normalWS) * faceSign;

                Light mainLight = GetMainLight(TransformWorldToShadowCoord(IN.positionWS));
                half atten = mainLight.shadowAttenuation;
                // Soft wrapped diffuse prevents trees from turning into harsh black silhouettes
                half ndotl = saturate(dot(nWS, (half3)mainLight.direction) * 0.78h + 0.22h);
                half backLit = saturate(dot(-nWS, (half3)mainLight.direction)) * (half)_Translucency * (1.0h - rain * 0.55h) * atten;
                half3 viewDir = (half3)GetWorldSpaceNormalizeViewDir(IN.positionWS);
                half3 halfVec = normalize((half3)mainLight.direction + viewDir + 1e-5h);
                half leafWetSpec = pow(max(saturate(dot(nWS, halfVec)), 1e-5h), 18.0h) * wet * 0.18h * atten;
                half3 direct = (ndotl * lerp(0.20h, 1.0h, atten) + backLit) * (half3)mainLight.color;
                half3 ambient = SampleSH(nWS);

                half3 col = albedo * (direct + ambient) + (half3)mainLight.color * leafWetSpec;
                col = MixFog(col, IN.fogFactor);
                return half4(col, alphaCov);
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
            Cull Off

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex ShadowVert
            #pragma fragment ShadowFrag
            #pragma multi_compile_instancing
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"

            TEXTURE2D(_BaseMap);
            SAMPLER(sampler_BaseMap);
            float _W17RainIntensity;

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                float4 _BaseColor;
                float _Cutoff;
                float _WindSpeed;
                float _WindAmplitude;
                float _Translucency;
            CBUFFER_END

            float3 _LightDirection;
            float3 _LightPosition;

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
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            Varyings ShadowVert(Attributes IN)
            {
                Varyings OUT;
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_TRANSFER_INSTANCE_ID(IN, OUT);
                float rainW = saturate(_W17RainIntensity);
                float windSpd = _WindSpeed * (1.0 + rainW * 1.15);
                float windAmp = _WindAmplitude * (1.0 + rainW * 0.85);
                float3 posWS = TransformObjectToWorld(IN.positionOS.xyz);
                float phase = _Time.y * windSpd + posWS.x * 0.23 + posWS.z * 0.19;
                float sway = sin(phase) * windAmp * saturate(IN.uv.y);
                posWS.x += sway;
                posWS.z += sway * 0.65;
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
                OUT.uv = TRANSFORM_TEX(IN.uv, _BaseMap);
                return OUT;
            }

            half4 ShadowFrag(Varyings IN) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(IN);
                half a = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, IN.uv).a;
                clip(a - (half)_Cutoff);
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
            Cull Off

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex DepthVert
            #pragma fragment DepthFrag
            #pragma multi_compile_instancing

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D(_BaseMap);
            SAMPLER(sampler_BaseMap);
            float _W17RainIntensity;

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                float4 _BaseColor;
                float _Cutoff;
                float _WindSpeed;
                float _WindAmplitude;
                float _Translucency;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv         : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv         : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            Varyings DepthVert(Attributes IN)
            {
                Varyings OUT;
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_TRANSFER_INSTANCE_ID(IN, OUT);
                float rainW = saturate(_W17RainIntensity);
                float windSpd = _WindSpeed * (1.0 + rainW * 1.15);
                float windAmp = _WindAmplitude * (1.0 + rainW * 0.85);
                float3 posWS = TransformObjectToWorld(IN.positionOS.xyz);
                float phase = _Time.y * windSpd + posWS.x * 0.23 + posWS.z * 0.19;
                float sway = sin(phase) * windAmp * saturate(IN.uv.y);
                posWS.x += sway;
                posWS.z += sway * 0.65;
                OUT.positionCS = TransformWorldToHClip(posWS);
                OUT.uv = TRANSFORM_TEX(IN.uv, _BaseMap);
                return OUT;
            }

            half DepthFrag(Varyings IN) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(IN);
                half a = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, IN.uv).a;
                clip(a - (half)_Cutoff);
                return IN.positionCS.z;
            }
            ENDHLSL
        }
    }
    FallBack "Universal Render Pipeline/Lit"
}
