Shader "Aether/ContactShadow_URP"
{
    Properties
    {
        _ShadowColor ("Contact Shadow Color", Color) = (0.02, 0.025, 0.035, 1)
        _Opacity ("Base Opacity", Range(0, 1)) = 0.80
        _CoreSoftness ("Core Penumbra Softness", Range(0.05, 0.85)) = 0.38
        _AspectWeight ("Longitudinal vs Lateral Shape", Vector) = (1.15, 0.92, 0, 0)
        _GroundFadeHeight ("Ride Height Fade (m)", Range(0.05, 1.5)) = 0.45
    }

    SubShader
    {
        Tags { "RenderType"="Transparent" "RenderPipeline"="UniversalPipeline" "Queue"="Transparent-50" }
        LOD 100

        Pass
        {
            Name "ContactShadow"
            Tags { "LightMode"="UniversalForward" }
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            Cull Back
            Offset -1, -1

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_fog
            #pragma multi_compile_instancing

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            float _AetherControlActive;
            float _AetherContactShadowOpacity;
            float _W17TrackWetness;

            CBUFFER_START(UnityPerMaterial)
                float4 _ShadowColor;
                float4 _AspectWeight;
                float _Opacity;
                float _CoreSoftness;
                float _GroundFadeHeight;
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
                float  fogFactor  : TEXCOORD1;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_TRANSFER_INSTANCE_ID(IN, OUT);
                VertexPositionInputs pi = GetVertexPositionInputs(IN.positionOS.xyz);
                OUT.positionCS = pi.positionCS;
                OUT.uv = IN.uv;
                OUT.fogFactor = ComputeFogFactor(pi.positionCS.z);
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(IN);

                // Analytical super-ellipse underbody AO footprint (matches F1/GT3 floor + diffuser silhouette)
                half2 p = ((half2)IN.uv - 0.5h) * 2.0h;
                p *= (half2)_AspectWeight.xy;

                // Super-ellipse norm (n = 2.6) gives rounded-rectangle chassis floor contour instead of a blurry circle
                half2 ap = max(abs(p), 1e-4h);
                half sumPow = pow(ap.x, 2.6h) + pow(ap.y, 2.6h);
                half dist = pow(max(sumPow, 1e-5h), 1.0h / 2.6h);

                half soft = max((half)_CoreSoftness, 0.05h);
                half umbra = 1.0h - smoothstep(1.0h - soft, 1.0h, dist);
                half penumbra = (1.0h - smoothstep(0.35h, 1.05h, dist)) * 0.42h;
                half mask = saturate(umbra * 0.78h + penumbra);

                // Gate default 1.0h on _AetherControlActive so pushing 0f actually hides the contact shadow
                half globalOp = _AetherControlActive > 0.5 ? saturate((half)_AetherContactShadowOpacity) : 1.0h;
                // Slightly softer ambient shadow on wet reflective tracks
                half wetDamp = lerp(1.0h, 0.84h, saturate((half)_W17TrackWetness));
                half fogFade = saturate((half)ComputeFogIntensity(IN.fogFactor));

                half alpha = saturate(mask * (half)_Opacity * globalOp * wetDamp * fogFade);
                return half4((half3)_ShadowColor.rgb, alpha);
            }
            ENDHLSL
        }
    }
    FallBack Off
}
