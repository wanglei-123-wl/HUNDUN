#ifndef HUNDUN_OPAQUE_SURFACE_FORWARD_INCLUDED
#define HUNDUN_OPAQUE_SURFACE_FORWARD_INCLUDED

struct SurfaceVertex
{
    float4 positionOS : POSITION;
    float3 normalOS : NORMAL;
    float4 tangentOS : TANGENT;
    float2 uv : TEXCOORD0;
    half4 color : COLOR;
    float2 staticLightmapUV : TEXCOORD1;
    float2 dynamicLightmapUV : TEXCOORD2;
    UNITY_VERTEX_INPUT_INSTANCE_ID
};

struct SurfaceVaryings
{
    float4 positionCS : SV_POSITION;
    float2 uv : TEXCOORD0;
    float3 positionWS : TEXCOORD1;
    half3 normalWS : TEXCOORD2;
    half4 tangentWS : TEXCOORD3;
    half4 fogAndVertexLight : TEXCOORD4;
    float4 shadowCoord : TEXCOORD5;
    half4 color : TEXCOORD8;
    DECLARE_LIGHTMAP_OR_SH(staticLightmapUV, vertexSH, 6);
#if defined(DYNAMICLIGHTMAP_ON)
    float2 dynamicLightmapUV : TEXCOORD7;
#endif
    UNITY_VERTEX_INPUT_INSTANCE_ID
    UNITY_VERTEX_OUTPUT_STEREO
};

SurfaceVaryings SurfaceVert(SurfaceVertex input)
{
    SurfaceVaryings output = (SurfaceVaryings)0;
    UNITY_SETUP_INSTANCE_ID(input);
    UNITY_TRANSFER_INSTANCE_ID(input, output);
    UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
    VertexPositionInputs position = GetVertexPositionInputs(input.positionOS.xyz);
    VertexNormalInputs normal = GetVertexNormalInputs(input.normalOS, input.tangentOS);
    output.positionCS = position.positionCS;
    output.positionWS = position.positionWS;
    output.uv = input.uv;
    output.color = input.color;
    output.normalWS = normal.normalWS;
    output.tangentWS = half4(normal.tangentWS, input.tangentOS.w * GetOddNegativeScale());
    output.fogAndVertexLight = half4(ComputeFogFactor(position.positionCS.z), VertexLighting(position.positionWS, normal.normalWS));
    output.shadowCoord = GetShadowCoord(position);
    OUTPUT_LIGHTMAP_UV(input.staticLightmapUV, unity_LightmapST, output.staticLightmapUV);
    OUTPUT_SH(output.normalWS, output.vertexSH);
#if defined(DYNAMICLIGHTMAP_ON)
    output.dynamicLightmapUV = input.dynamicLightmapUV * unity_DynamicLightmapST.xy + unity_DynamicLightmapST.zw;
#endif
    return output;
}

half4 SurfaceFrag(SurfaceVaryings input) : SV_Target
{
    UNITY_SETUP_INSTANCE_ID(input);
    UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
    SurfaceData surface = (SurfaceData)0;
    surface.normalTS = half3(0, 0, 1);
    surface.alpha = 1;
    surface.occlusion = 1;
    EvaluateSurface(input.uv, input.color, surface);

    InputData lighting = (InputData)0;
    lighting.positionWS = input.positionWS;
    half3 bitangent = input.tangentWS.w * cross(input.normalWS, input.tangentWS.xyz);
    lighting.normalWS = NormalizeNormalPerPixel(TransformTangentToWorld(surface.normalTS,
        half3x3(input.tangentWS.xyz, bitangent, input.normalWS)));
    lighting.viewDirectionWS = GetWorldSpaceNormalizeViewDir(input.positionWS);
    lighting.shadowCoord = input.shadowCoord;
    lighting.fogCoord = input.fogAndVertexLight.x;
    lighting.vertexLighting = input.fogAndVertexLight.yzw;
#if defined(DYNAMICLIGHTMAP_ON)
    lighting.bakedGI = SAMPLE_GI(input.staticLightmapUV, input.dynamicLightmapUV, input.vertexSH, lighting.normalWS);
#else
    lighting.bakedGI = SAMPLE_GI(input.staticLightmapUV, input.vertexSH, lighting.normalWS);
#endif
    lighting.shadowMask = SAMPLE_SHADOWMASK(input.staticLightmapUV);
    lighting.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(input.positionCS);
    half4 color = UniversalFragmentPBR(lighting, surface);
    color.rgb = MixFog(color.rgb, lighting.fogCoord);
    return color;
}

#endif
