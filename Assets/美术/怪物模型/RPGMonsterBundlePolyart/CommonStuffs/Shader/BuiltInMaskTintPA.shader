Shader "RPGMonsterBundlePolyart/BuiltInMaskTintPA"
{
    Properties
    {
        _Albedo ("Albedo", 2D) = "white" {}
        _Mask01 ("Mask 01", 2D) = "black" {}
        _Mask02 ("Mask 02", 2D) = "black" {}
        _Mask03 ("Mask 03", 2D) = "black" {}
        _Emission ("Emission", 2D) = "black" {}

        _Color01 ("Color 01", Color) = (1, 1, 1, 0)
        _Color02 ("Color 02", Color) = (1, 1, 1, 0)
        _Color03 ("Color 03", Color) = (1, 1, 1, 0)
        _Color04 ("Color 04", Color) = (1, 1, 1, 0)
        _Color05 ("Color 05", Color) = (1, 1, 1, 0)
        _Color06 ("Color 06", Color) = (1, 1, 1, 0)
        _Color07 ("Color 07", Color) = (1, 1, 1, 0)
        _Color08 ("Color 08", Color) = (1, 1, 1, 0)
        _Color09_Skin ("Color 09 Skin", Color) = (1, 1, 1, 0)

        _Color01Power ("Color 01 Power", Float) = 1
        _Color02Power ("Color 02 Power", Float) = 1
        _Color03Power ("Color 03 Power", Float) = 1
        _Color04Power ("Color 04 Power", Float) = 1
        _Color05Power ("Color 05 Power", Float) = 1
        _Color06Power ("Color 06 Power", Float) = 1
        _Color07Power ("Color 07 Power", Float) = 1
        _Color08Power ("Color 08 Power", Float) = 1
        _Color09Power ("Color 09 Power", Float) = 1
        [HDR] Color_df356a6b29d64aee805a61f7bcdc2368 ("Emission Color", Color) = (0, 0, 0, 0)
        [HideInInspector] _Cull ("Cull", Float) = 2
    }

    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" "Queue"="Geometry" }
        Cull [_Cull]

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode"="UniversalForwardOnly" }

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex SurfaceVert
            #pragma fragment SurfaceFrag
            #pragma multi_compile_instancing
            #pragma multi_compile_fog
            #pragma multi_compile _ LIGHTMAP_ON
            #pragma multi_compile _ DYNAMICLIGHTMAP_ON
            #pragma multi_compile _ DIRLIGHTMAP_COMBINED
            #pragma multi_compile _ LIGHTMAP_SHADOW_MIXING
            #pragma multi_compile _ SHADOWS_SHADOWMASK
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            TEXTURE2D(_Albedo); SAMPLER(sampler_Albedo);
            TEXTURE2D(_Mask01); SAMPLER(sampler_Mask01);
            TEXTURE2D(_Mask02); SAMPLER(sampler_Mask02);
            TEXTURE2D(_Mask03); SAMPLER(sampler_Mask03);
            TEXTURE2D(_Emission); SAMPLER(sampler_Emission);

            CBUFFER_START(UnityPerMaterial)
                float4 _Albedo_ST;
                half4 _Color01, _Color02, _Color03, _Color04, _Color05;
                half4 _Color06, _Color07, _Color08, _Color09_Skin;
                half _Color01Power, _Color02Power, _Color03Power;
                half _Color04Power, _Color05Power, _Color06Power;
                half _Color07Power, _Color08Power, _Color09Power;
                half4 Color_df356a6b29d64aee805a61f7bcdc2368;
            CBUFFER_END

            void EvaluateSurface(float2 meshUV, half4 vertexColor, inout SurfaceData surface)
            {
                float2 uv = TRANSFORM_TEX(meshUV, _Albedo);
                half3 mask01 = SAMPLE_TEXTURE2D(_Mask01, sampler_Mask01, uv).rgb;
                half3 mask02 = SAMPLE_TEXTURE2D(_Mask02, sampler_Mask02, uv).rgb;
                half3 mask03 = SAMPLE_TEXTURE2D(_Mask03, sampler_Mask03, uv).rgb;
                half3 baseColor = SAMPLE_TEXTURE2D(_Albedo, sampler_Albedo, uv).rgb;
                half3 tinted =
                    min(mask01.r, _Color01.rgb) * _Color01Power +
                    min(mask01.g, _Color02.rgb) * _Color02Power +
                    min(mask01.b, _Color03.rgb) * _Color03Power +
                    min(mask02.r, _Color04.rgb) * _Color04Power +
                    min(mask02.g, _Color05.rgb) * _Color05Power +
                    min(mask02.b, _Color06.rgb) * _Color06Power +
                    min(mask03.r, _Color07.rgb) * _Color07Power +
                    min(mask03.g, _Color08.rgb) * _Color08Power +
                    min(mask03.b, _Color09_Skin.rgb) * _Color09Power;
                half coverage = dot(mask01 + mask02 + mask03, half3(1, 1, 1));
                surface.albedo = lerp(baseColor, baseColor * tinted, coverage);
                surface.smoothness = 0.3h;

                half3 emission = SAMPLE_TEXTURE2D(_Emission, sampler_Emission, uv).rgb;
                half3 color = Color_df356a6b29d64aee805a61f7bcdc2368.rgb;
                half3 dark = 2 * emission * color;
                half3 light = 1 - 2 * (1 - emission) * (1 - color);
                surface.emission = lerp(light, dark, step(emission, 0.5h));
            }

            #include "Assets/代码/Rendering/URPOpaqueSurfaceForward.hlsl"
            ENDHLSL
        }

        UsePass "Universal Render Pipeline/Lit/ShadowCaster"
        UsePass "Universal Render Pipeline/Lit/DepthOnly"
        UsePass "Universal Render Pipeline/Lit/DepthNormals"
    }
}
