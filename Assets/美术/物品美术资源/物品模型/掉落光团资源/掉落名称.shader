Shader "HUNDUN/Loot/Nameplate SDF"
{
    Properties
    {
        _MainTex ("Font Atlas", 2D) = "white" {}
        _FaceColor ("Face Color", Color) = (1,1,1,1)
        _FaceDilate ("Face Dilate", Range(-1,1)) = 0
        _OutlineColor ("Outline Color", Color) = (0,0,0,1)
        _OutlineWidth ("Outline Thickness", Range(0,1)) = 0
        _OutlineSoftness ("Outline Softness", Range(0,1)) = 0
        _WeightNormal ("Normal Weight", Float) = 0
        _WeightBold ("Bold Weight", Float) = 0.75
        _GradientScale ("Gradient Scale", Float) = 5
        _ScaleX ("Scale X", Float) = 1
        _ScaleY ("Scale Y", Float) = 1
        _ScaleRatioA ("Scale Ratio", Float) = 1
        _TextureWidth ("Atlas Width", Float) = 512
        _TextureHeight ("Atlas Height", Float) = 512
        [HideInInspector] _StencilComp ("Stencil Comparison", Float) = 8
        [HideInInspector] _Stencil ("Stencil ID", Float) = 0
        [HideInInspector] _StencilOp ("Stencil Operation", Float) = 0
        [HideInInspector] _StencilWriteMask ("Stencil Write Mask", Float) = 255
        [HideInInspector] _StencilReadMask ("Stencil Read Mask", Float) = 255
        [HideInInspector] _ColorMask ("Color Mask", Float) = 15
        [HideInInspector] _ClipRect ("Clip Rect", Vector) = (-32767,-32767,32767,32767)
    }

    SubShader
    {
        Tags { "Queue"="Transparent" "IgnoreProjector"="True" "RenderType"="Transparent" }
        Stencil
        {
            Ref [_Stencil]
            Comp [_StencilComp]
            Pass [_StencilOp]
            ReadMask [_StencilReadMask]
            WriteMask [_StencilWriteMask]
        }
        Cull Off
        ZWrite Off
        ZTest [unity_GUIZTestMode]
        Blend One OneMinusSrcAlpha
        ColorMask [_ColorMask]

        Pass
        {
            CGPROGRAM
            #pragma target 3.0
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_local _ UNITY_UI_CLIP_RECT
            #include "UnityCG.cginc"
            #include "UnityUI.cginc"
            #include "Assets/美术/TextMesh Pro/Shaders/TMPro_Properties.cginc"
            #include "Assets/美术/TextMesh Pro/Shaders/TMPro.cginc"

            struct Vertex
            {
                float4 position : POSITION;
                fixed4 color : COLOR;
                float2 atlas : TEXCOORD0;
                float2 glyph : TEXCOORD1;
            };

            struct Varyings
            {
                float4 position : SV_POSITION;
                fixed4 color : COLOR;
                float2 atlas : TEXCOORD0;
                float2 sdf : TEXCOORD1;
                float2 localPosition : TEXCOORD2;
            };

            Varyings Vert(Vertex input)
            {
                Varyings output;
                output.position = UnityObjectToClipPos(input.position);
                output.color = input.color;
                output.atlas = input.atlas;
                output.localPosition = input.position.xy;

                // TextMeshPro 3 stores the signed glyph scale and weight in UV2.y.
                float glyphScale = input.glyph.y;
                float2 pixelSize = output.position.w /
                    (float2(_ScaleX, _ScaleY) * abs(mul((float2x2)UNITY_MATRIX_P, _ScreenParams.xy)));
                float scale = max(0.001, abs(glyphScale) * _GradientScale * rsqrt(dot(pixelSize, pixelSize)));
                float weight = lerp(_WeightNormal, _WeightBold, step(glyphScale, 0)) / 4.0;
                weight = (weight + _FaceDilate) * _ScaleRatioA * 0.5;
                output.sdf = float2(scale, 0.5 - weight + 0.5 / scale);
                return output;
            }

            fixed4 Frag(Varyings input) : SV_Target
            {
                float atlasDistance = tex2D(_MainTex, input.atlas).a;
                float scale = input.sdf.x;
                float sdf = (input.sdf.y - atlasDistance) * scale;
                fixed4 face = _FaceColor;
                face.rgb *= input.color.rgb;
                fixed4 result = GetColor(sdf, face, _OutlineColor,
                    _OutlineWidth * _ScaleRatioA * scale, _OutlineSoftness * _ScaleRatioA * scale);
                #if defined(UNITY_UI_CLIP_RECT)
                    result *= UnityGet2DClipping(input.localPosition, _ClipRect);
                #endif
                return result * input.color.a;
            }
            ENDCG
        }
    }
}
