Shader "Aether/UI/Texture2DArrayHUD"
{
    Properties
    {
        [PerRendererData] _MainTex ("Fallback Sprite", 2D) = "white" {}
        _MainTexArray ("HUD Texture2DArray", 2DArray) = "" {}
        _Color ("Tint", Color) = (1,1,1,1)
        _Slice ("Fallback Slice Index", Float) = 0

        _StencilComp ("Stencil Comparison", Float) = 8
        _Stencil ("Stencil ID", Float) = 0
        _StencilOp ("Stencil Operation", Float) = 0
        _StencilWriteMask ("Stencil Write Mask", Float) = 255
        _StencilReadMask ("Stencil Read Mask", Float) = 255
        _ColorMask ("Color Mask", Float) = 15
    }

    SubShader
    {
        Tags
        {
            "Queue"="Transparent"
            "IgnoreProjector"="True"
            "RenderType"="Transparent"
            "PreviewType"="Plane"
            "CanUseSpriteAtlas"="False"
            "RenderPipeline"="UniversalPipeline"
        }

        Stencil
        {
            Ref [_Stencil]
            Comp [_StencilComp]
            Pass [_StencilOp]
            ReadMask [_StencilReadMask]
            WriteMask [_StencilWriteMask]
        }

        Cull Off
        Lighting Off
        ZWrite Off
        ZTest [unity_GUIZTestMode]
        Blend SrcAlpha OneMinusSrcAlpha
        ColorMask [_ColorMask]

        Pass
        {
            Name "HUDTextureArrayPass"
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.5
            #pragma multi_compile_local _ UNITY_UI_CLIP_RECT

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D_ARRAY(_MainTexArray);
            SAMPLER(sampler_MainTexArray);

            CBUFFER_START(UnityPerMaterial)
                float4 _Color;
                float _Slice;
                float4 _ClipRect;
                float _UIMaskSoftnessX;
                float _UIMaskSoftnessY;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                half4  color      : COLOR;
                float2 uv0        : TEXCOORD0;
                float2 uv1        : TEXCOORD1;
            };

            struct Varyings
            {
                float4 positionHCS : SV_POSITION;
                half4  color       : COLOR;
                float2 uv          : TEXCOORD0;
                nointerpolation float slice : TEXCOORD1;
                float4 mask        : TEXCOORD2;
            };

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                OUT.positionHCS = TransformObjectToHClip(IN.positionOS.xyz);
                OUT.uv = IN.uv0;
                OUT.color = IN.color * (half4)_Color;
                // uv1.x carries the per-layer slice index (>= 0) so all HUD layers share 1 material & 1 draw call.
                OUT.slice = IN.uv1.x >= 0.0 ? IN.uv1.x : _Slice;
                float2 pixelSize = OUT.positionHCS.w;
                pixelSize /= max(float2(1e-5, 1e-5), abs(mul((float2x2)UNITY_MATRIX_P, _ScreenParams.xy)));
                float4 clampedRect = clamp(_ClipRect, -2e10, 2e10);
                OUT.mask = float4(IN.positionOS.xy * 2.0 - clampedRect.xy - clampedRect.zw,
                    0.25 / (0.25 * float2(_UIMaskSoftnessX, _UIMaskSoftnessY) + abs(pixelSize.xy)));
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                int idx = max(0, (int)round(IN.slice));
                half4 texCol = SAMPLE_TEXTURE2D_ARRAY(_MainTexArray, sampler_MainTexArray, IN.uv, idx);
                half4 finalCol = texCol * IN.color;
                #ifdef UNITY_UI_CLIP_RECT
                    half2 m = saturate((_ClipRect.zw - _ClipRect.xy - abs(IN.mask.xy)) * IN.mask.zw);
                    finalCol.a *= m.x * m.y;
                #endif
                // Alpha blending handles alpha == 0 cleanly without clip(), preserving TBDR Early-Z on mobile GPUs.
                return finalCol;
            }
            ENDHLSL
        }
    }
    FallBack Off
}
