Shader "Aether/VolumetricVFX_URP"
{
    Properties
    {
        _BaseMap ("Volumetric Noise Texture", 2D) = "white" {}
        _BaseColor ("Tint Color", Color) = (1,1,1,1)
        _WrapLight ("Half-Lambert Light Wrap", Range(0.1, 1.0)) = 0.65
        _ForwardScatter ("Sun Forward Scattering", Range(0.0, 1.5)) = 0.55
        _NearFadeDist ("Camera Near Fade Distance", Range(0.2, 4.0)) = 1.35
        _CurlSpeed ("Procedural Billow Speed", Range(0.0, 2.0)) = 0.35
    }

    SubShader
    {
        Tags
        {
            "RenderType"="Transparent"
            "Queue"="Transparent"
            "RenderPipeline"="UniversalPipeline"
            "IgnoreProjector"="True"
        }

        Pass
        {
            Name "VolumetricVFX"
            Tags { "LightMode"="UniversalForward" }
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            Cull Off

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_fog
            #pragma multi_compile_instancing

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            TEXTURE2D(_BaseMap);
            SAMPLER(sampler_BaseMap);

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                half4 _BaseColor;
                half _WrapLight;
                half _ForwardScatter;
                half _NearFadeDist;
                half _CurlSpeed;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                half4  color      : COLOR;
                float2 uv         : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                half4  color      : COLOR;
                float2 uv         : TEXCOORD0;
                float3 positionWS : TEXCOORD1;
                float  fogFactor  : TEXCOORD2;
                half   nearFade   : TEXCOORD3;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_TRANSFER_INSTANCE_ID(IN, OUT);
                VertexPositionInputs posInputs = GetVertexPositionInputs(IN.positionOS.xyz);
                OUT.positionCS = posInputs.positionCS;
                OUT.positionWS = posInputs.positionWS;
                OUT.uv = TRANSFORM_TEX(IN.uv, _BaseMap);
                OUT.color = IN.color * _BaseColor;
                OUT.fogFactor = ComputeFogFactor(posInputs.positionCS.z);

                // Smooth near-camera fade so smoke/spray never pops or clips harshly across T-cam/cockpit
                float camDist = length(_WorldSpaceCameraPos - posInputs.positionWS);
                OUT.nearFade = (half)saturate((camDist - 0.55) / max(0.25, (float)_NearFadeDist));
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(IN);
                // Subtle edge-attenuated UV billow warp so smoke/spray churns without smearing borders
                float2 centered = IN.uv - 0.5;
                float edgeFade = saturate(1.0 - dot(centered * 2.0, centered * 2.0));
                float t = fmod(_Time.y * (float)_CurlSpeed, 1024.0);
                float2 curlOffset = float2(
                    sin(centered.y * 6.2831 + t * 2.1),
                    cos(centered.x * 6.2831 - t * 1.7)
                ) * (0.032 * edgeFade);

                half4 tex = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, saturate(IN.uv + curlOffset));
                half alpha = tex.a * IN.color.a * IN.nearFade;
                // Avoid discard on transparent particles to preserve mobile TBDR Early-Z.

                // Approximate spherical billow normal from particle UV for real 3D volumetric shading
                half2 nXY = (half2)(centered * 2.0);
                half nZ = sqrt(saturate(1.0h - dot(nXY, nXY)));
                half3 viewDirWS = (half3)GetWorldSpaceNormalizeViewDir(IN.positionWS);
                half3 camRight = (half3)UNITY_MATRIX_V[0].xyz;
                half3 camUp = (half3)UNITY_MATRIX_V[1].xyz;
                half3 camBack = -(half3)UNITY_MATRIX_V[2].xyz;
                half3 billowNormalWS = normalize(camRight * nXY.x + camUp * nXY.y + camBack * nZ + 1e-5h);

                // Half-Lambert wrapped main directional light + sky/ambient SH + sun forward scattering!
                Light mainLight = GetMainLight();
                half ndl = dot(billowNormalWS, (half3)mainLight.direction);
                half wrappedDiff = saturate((ndl + _WrapLight) / (1.0h + _WrapLight));

                // Henyey-Greenstein-like forward scattering when looking through backlit smoke/water spray toward sun
                half backLit = pow(max(saturate(dot(-viewDirWS, (half3)mainLight.direction)), 1e-5h), 3.5h) * _ForwardScatter;

                half3 ambient = SampleSH(billowNormalWS);
                half3 litColor = IN.color.rgb * tex.rgb * (ambient * 0.85h + (half3)mainLight.color * (wrappedDiff * 0.72h + backLit));

                litColor = MixFog(litColor, IN.fogFactor);
                return half4(litColor, alpha);
            }
            ENDHLSL
        }
    }
    FallBack "Universal Render Pipeline/Particles/Unlit"
}
