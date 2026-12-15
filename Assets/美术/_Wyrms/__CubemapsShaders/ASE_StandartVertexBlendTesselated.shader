Shader "ASE/ASE_StandartVertexBlendTesselated"
{
    Properties
    {
        [ASEBegin]_HeightMapR("HeightMapR-----", 2D) = "white" {}
        _AlbedoR("AlbedoR", 2D) = "white" {}
        _NormalMapR("NormalMapR", 2D) = "white" {}
        [Toggle]_SmoothRoughR("Smooth/RoughR", Float) = 0
        _SmoothStrR("SmoothStrR", Float) = 0.001
        _NormalDepthR("NormalDepthR", Float) = 0.001
        _BlendContrastR("BlendContrastR", Range( 0 , 20)) = 0.5
        _BlendFactorR("BlendFactorR", Range( -1 , 1)) = 0.5
        _TilingR("TilingR", Float) = 1
        _HeightMapG("HeightMapG-----", 2D) = "white" {}
        _AlbedoG("AlbedoG", 2D) = "white" {}
        _NormalMapG("NormalMapG", 2D) = "white" {}
        [Toggle]_SmoothRoughG("Smooth/RoughG", Float) = 0
        _NormalDepthG("NormalDepthG", Float) = 0.001
        _SmoothStrG("SmoothStrG", Float) = 0.001
        _BlendFactorG("BlendFactorG", Range( -1 , 1)) = 0.5
        _BlendContrastG("BlendContrastG", Range( 0 , 20)) = 0.5
        _TilingG("TilingG", Float) = 1
        _HeightMapB("HeightMapB----", 2D) = "white" {}
        _AlbedoB("AlbedoB", 2D) = "white" {}
        _NormalMapB("NormalMapB", 2D) = "white" {}
        [Toggle]_SmoothRoughB("Smooth/RoughB", Float) = 0
        _NormalDepthB("NormalDepthB", Float) = 0.001
        _SmoothStrB("SmoothStrB", Float) = 0.001
        _BlendFactorB("BlendFactorB", Range( -1 , 1)) = 0.5
        _BlendContrastB("BlendContrastB", Range( 0 , 20)) = 0.5
        _TilingB("TilingB", Float) = 1
        _Metall("Metall", Range( 0 , 1)) = 0.5
        _TilingBase("TilingBase", Float) = 1
        _NormalBase("NormalBase", 2D) = "bump" {}
        _AlbedoBase("AlbedoBase", 2D) = "white" {}
        _SmoothStrBase("SmoothStrBase", Float) = 0.001
        [ASEEnd]_NormalDepthBase("NormalDepthBase", Float) = 0.001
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

            TEXTURE2D(_AlbedoBase); SAMPLER(sampler_AlbedoBase);
            TEXTURE2D(_AlbedoR); SAMPLER(sampler_AlbedoR);
            TEXTURE2D(_AlbedoG); SAMPLER(sampler_AlbedoG);
            TEXTURE2D(_AlbedoB); SAMPLER(sampler_AlbedoB);
            TEXTURE2D(_NormalBase); SAMPLER(sampler_NormalBase);
            TEXTURE2D(_NormalMapR); SAMPLER(sampler_NormalMapR);
            TEXTURE2D(_NormalMapG); SAMPLER(sampler_NormalMapG);
            TEXTURE2D(_NormalMapB); SAMPLER(sampler_NormalMapB);
            TEXTURE2D(_HeightMapR); SAMPLER(sampler_HeightMapR);
            TEXTURE2D(_HeightMapG); SAMPLER(sampler_HeightMapG);
            TEXTURE2D(_HeightMapB); SAMPLER(sampler_HeightMapB);
            CBUFFER_START(UnityPerMaterial)
                float _TilingBase, _TilingR, _TilingG, _TilingB;
                half _NormalDepthBase, _NormalDepthR, _NormalDepthG, _NormalDepthB;
                half _BlendFactorR, _BlendFactorG, _BlendFactorB;
                half _BlendContrastR, _BlendContrastG, _BlendContrastB;
                half _SmoothStrBase, _SmoothStrR, _SmoothStrG, _SmoothStrB;
                half _SmoothRoughR, _SmoothRoughG, _SmoothRoughB, _Metall;
            CBUFFER_END

            half LayerWeight(half height, half vertexWeight, half bias, half contrast)
            {
                half adjusted = saturate(height + bias);
                half mask = saturate(pow(max((adjusted * 4 + 2) * vertexWeight, 1e-5h), max(contrast, 0.01h)));
                return saturate((mask - 0.5h) * contrast + 0.5h);
            }

            void EvaluateSurface(float2 uv, half4 vertexColor, inout SurfaceData surface)
            {
                float2 uvBase = uv * _TilingBase;
                float2 uvR = uv * _TilingR;
                float2 uvG = uv * _TilingG;
                float2 uvB = uv * _TilingB;
                half weightR = LayerWeight(SAMPLE_TEXTURE2D(_HeightMapR, sampler_HeightMapR, uvR).r, vertexColor.r, _BlendFactorR, _BlendContrastR);
                half weightG = LayerWeight(SAMPLE_TEXTURE2D(_HeightMapG, sampler_HeightMapG, uvG).r, vertexColor.g, _BlendFactorG, _BlendContrastG);
                half weightB = LayerWeight(SAMPLE_TEXTURE2D(_HeightMapB, sampler_HeightMapB, uvB).r, vertexColor.b, _BlendFactorB, _BlendContrastB);
                half4 layerR = SAMPLE_TEXTURE2D(_AlbedoR, sampler_AlbedoR, uvR);
                half4 layerG = SAMPLE_TEXTURE2D(_AlbedoG, sampler_AlbedoG, uvG);
                half4 layerB = SAMPLE_TEXTURE2D(_AlbedoB, sampler_AlbedoB, uvB);
                half3 color = lerp(SAMPLE_TEXTURE2D(_AlbedoBase, sampler_AlbedoBase, uvBase).rgb, layerR.rgb, weightR);
                color = lerp(color, layerG.rgb, weightG);
                surface.albedo = lerp(color, layerB.rgb, weightB);

                half3 normalBase = UnpackNormalScale(SAMPLE_TEXTURE2D(_NormalBase, sampler_NormalBase, uvBase), _NormalDepthBase);
                half3 normalR = UnpackNormalScale(SAMPLE_TEXTURE2D(_NormalMapR, sampler_NormalMapR, uvR), _NormalDepthR);
                half3 normalG = UnpackNormalScale(SAMPLE_TEXTURE2D(_NormalMapG, sampler_NormalMapG, uvG), _NormalDepthG);
                half3 normalB = UnpackNormalScale(SAMPLE_TEXTURE2D(_NormalMapB, sampler_NormalMapB, uvB), _NormalDepthB);
                half3 normalRG = lerp(lerp(normalBase, normalR, weightR), normalG, weightG);
                surface.normalTS = normalize(lerp(normalRG, normalB, weightB));

                half smoothR = lerp(layerR.a, 1 - layerR.a, saturate(_SmoothRoughR)) * _SmoothStrR;
                half smoothG = lerp(layerG.a, 1 - layerG.a, saturate(_SmoothRoughG)) * _SmoothStrG;
                half smoothB = lerp(layerB.a, 1 - layerB.a, saturate(_SmoothRoughB)) * _SmoothStrB;
                surface.smoothness = lerp(lerp(lerp(_SmoothStrBase, smoothR, weightR), smoothG, weightG), smoothB, weightB);
                surface.metallic = _Metall;
            }

            #include "Assets/代码/Rendering/URPOpaqueSurfaceForward.hlsl"
            ENDHLSL
        }

        UsePass "Universal Render Pipeline/Lit/ShadowCaster"
        UsePass "Universal Render Pipeline/Lit/DepthOnly"
        UsePass "Universal Render Pipeline/Lit/DepthNormals"
    }
}
