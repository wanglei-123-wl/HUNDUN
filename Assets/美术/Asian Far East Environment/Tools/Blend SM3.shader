    Shader "Enviro/BumpedDiffuseOverlaySM3" {
    //
    // Tomasz Stobierski 2012
    //
    Properties {
        _Color ("Main Color", Color) = (1,1,1,1)
        _Opacity ("Color over opacity", Range (0, 1)) = 1
        _MainTex ("Color over (RGBA)", 2D) = "white" {}
        _BumpMap ("Normalmap over", 2D) = "bump" {}
        _MainTex2 ("Color under (RGBA)", 2D) = "white" {}
        _BumpMap2 ("Normalmap under", 2D) = "bump" {}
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

            TEXTURE2D(_MainTex); SAMPLER(sampler_MainTex);
            TEXTURE2D(_MainTex2); SAMPLER(sampler_MainTex2);
            TEXTURE2D(_BumpMap); SAMPLER(sampler_BumpMap);
            TEXTURE2D(_BumpMap2); SAMPLER(sampler_BumpMap2);

            CBUFFER_START(UnityPerMaterial)
                float4 _MainTex_ST;
                float4 _MainTex2_ST;
                float4 _BumpMap_ST;
                float4 _BumpMap2_ST;
                half4 _Color;
                half _Opacity;
            CBUFFER_END

            half4 Overlay(half4 over, half4 under)
            {
                half4 dark = 2 * over * under;
                half4 light = 1 - 2 * (1 - over) * (1 - under);
                return lerp(dark, light, step(0.5h, under));
            }

            void EvaluateSurface(float2 uv, half4 vertexColor, inout SurfaceData surface)
            {
                half4 over = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, TRANSFORM_TEX(uv, _MainTex));
                half4 under = SAMPLE_TEXTURE2D(_MainTex2, sampler_MainTex2, TRANSFORM_TEX(uv, _MainTex2));
                half opacity = _Opacity * over.a;
                surface.albedo = lerp(under.rgb, Overlay(over, under).rgb, opacity) * _Color.rgb;

                half4 normalOver = SAMPLE_TEXTURE2D(_BumpMap, sampler_BumpMap, TRANSFORM_TEX(uv, _BumpMap));
                half4 normalUnder = SAMPLE_TEXTURE2D(_BumpMap2, sampler_BumpMap2, TRANSFORM_TEX(uv, _BumpMap2));
                surface.normalTS = UnpackNormal(lerp(normalUnder, Overlay(normalOver, normalUnder), opacity));
            }

            #include "Assets/代码/Rendering/URPOpaqueSurfaceForward.hlsl"
            ENDHLSL
        }

        UsePass "Universal Render Pipeline/Lit/ShadowCaster"
        UsePass "Universal Render Pipeline/Lit/DepthOnly"
        UsePass "Universal Render Pipeline/Lit/DepthNormals"
    }
}
