Shader "HUNDUN/Loot/OrbEffect"
{
    Properties
    {
        [HDR] _Tint ("Emission Color", Color) = (1, 1, 1, 1)
        _Intensity ("Brightness", Float) = 1
        _Opacity ("Opacity", Range(0, 1)) = 1
        [HideInInspector] _BaseColor ("Loot Quality", Color) = (1, 1, 1, 1)
        _Radius ("Sphere Radius", Float) = 0.204
        _BoundsCenter ("Mesh Center", Vector) = (0, 0, 0, 0)
        _BoundsExtents ("Mesh Extents", Vector) = (0.2, 0.2, 0.2, 0)
        _BeamAxis ("Beam Up Axis", Vector) = (0, 1, 0, 0)
        [Enum(UnityEngine.Rendering.CullMode)] _Cull ("Cull", Float) = 2
    }
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "IgnoreProjector"="True" }
        Pass
        {
            ZWrite Off
            Blend One OneMinusSrcAlpha
            Cull [_Cull]
            CGPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma target 3.0
            #pragma shader_feature_local_fragment _ _ORB_SHELL _ORB_CLOUD _ORB_HEART _ORB_BEAM
            #include "UnityCG.cginc"

            float4 _Tint, _BaseColor;
            float _Intensity, _Opacity, _Radius;
            float4 _BoundsCenter, _BoundsExtents, _BeamAxis;

            struct Varyings
            {
                float4 clip : SV_POSITION;
                float3 positionOS : TEXCOORD0;
            };

            Varyings Vert(appdata_base vertex)
            {
                Varyings output;
                output.clip = UnityObjectToClipPos(vertex.vertex);
                output.positionOS = vertex.vertex.xyz;
                return output;
            }

            float Hash(float3 position)
            {
                position = frac(position * 0.1031);
                position += dot(position, position.yzx + 33.33);
                return frac((position.x + position.y) * position.z);
            }

            float Noise(float3 position)
            {
                float3 cell = floor(position);
                float3 blend = frac(position);
                blend = blend * blend * (3.0 - 2.0 * blend);
                float low = lerp(
                    lerp(Hash(cell), Hash(cell + float3(1,0,0)), blend.x),
                    lerp(Hash(cell + float3(0,1,0)), Hash(cell + float3(1,1,0)), blend.x), blend.y);
                float high = lerp(
                    lerp(Hash(cell + float3(0,0,1)), Hash(cell + float3(1,0,1)), blend.x),
                    lerp(Hash(cell + float3(0,1,1)), Hash(cell + float3(1,1,1)), blend.x), blend.y);
                return lerp(low, high, blend.z);
            }

            float3 ViewDirection(float3 positionOS)
            {
                float3 viewerOS = mul(unity_WorldToObject, float4(_WorldSpaceCameraPos, 1)).xyz;
                float3 orthoDirectionOS = mul((float3x3)unity_WorldToObject, UNITY_MATRIX_V[2].xyz);
                return normalize(lerp(viewerOS - positionOS, orthoDirectionOS, unity_OrthoParams.w));
            }

            float4 Frag(Varyings input) : SV_Target
            {
                float3 tint = _Tint.rgb;
                float alpha = _Opacity;
                #if defined(_ORB_SHELL)
                    // Intersect the viewing ray with the sphere contained in the low-poly mesh.
                    float3 view = ViewDirection(input.positionOS);
                    float3 position = (input.positionOS - _BoundsCenter.xyz) / _Radius;
                    float depth = dot(position, view);
                    float3 closest = position - depth * view;
                    float distSquared = dot(closest, closest);
                    float chord = sqrt(saturate(1.0 - distSquared));
                    float3 hit = closest + sign(depth) * chord * view;
                    float veil = Noise(hit * 3.4 + 6.1) * 0.66 + Noise(hit * 9.7 - 2.0) * 0.34;
                    float rim = pow(1.0 - chord, 2.25);
                    tint *= lerp(float3(0.18, 0.46, 0.70), float3(0.68, 1.0, 0.89), smoothstep(0.18, 0.82, veil));
                    float edgeWidth = max(fwidth(distSquared), 0.002);
                    float edgeFade = 1.0 - smoothstep(1.0 - edgeWidth, 1.0, distSquared);
                    alpha *= edgeFade * (0.028 + rim * lerp(0.20, 0.74, veil));
                #elif defined(_ORB_CLOUD) || defined(_ORB_HEART)
                    float3 scale = max(_BoundsExtents.xyz, 0.0001);
                    float3 position = (input.positionOS - _BoundsCenter.xyz) / scale;
                    float3 view = normalize(ViewDirection(input.positionOS) / scale);
                    float3 closest = position - dot(position, view) * view;
                    float depth = sqrt(saturate(1.0 - dot(closest,closest)));
                    #if defined(_ORB_CLOUD)
                        float3 drift = float3(0.12, 0.37, -0.22);
                        float vapor = Noise(closest * 2.9 + drift + depth * view * 0.4) * 0.70
                                    + Noise(closest * 6.3 - drift) * 0.30;
                        float flecks = smoothstep(0.22, 0.82, vapor);
                        tint = lerp(tint, float3(0.58, 0.43, 0.17), smoothstep(0.50, 0.87, vapor));
                        alpha *= depth * depth * lerp(0.12, 0.47, flecks);
                    #else
                        float profile = pow(depth, 6.5);
                        alpha *= profile * (0.77 + 0.23 * Noise(closest * 3.6));
                    #endif
                #elif defined(_ORB_BEAM)
                    float3 view = ViewDirection(input.positionOS);
                    float3 position = input.positionOS - _BoundsCenter.xyz;
                    float3 axis = _BeamAxis.xyz;
                    float3 radial = position - axis * dot(position, axis);
                    float3 flatView = view - axis * dot(view, axis);
                    float along = dot(radial, flatView) / max(dot(flatView, flatView), 0.035);
                    float3 samplePoint = position - view * along;
                    float h = dot(samplePoint, axis) / max(dot(_BoundsExtents.xyz, abs(axis)), 0.0001);
                    float r = length(samplePoint - axis * dot(samplePoint, axis));
                    float width = lerp(1.0, 0.18, saturate(h * 0.5 + 0.5)) * _Radius;
                    float taper = 1.0 - smoothstep(0.0, 1.0, r / max(width, 0.0001));
                    float heightFade = smoothstep(-1.0, -0.73, h) * (1.0 - smoothstep(0.18, 1.0, h));
                    alpha *= taper * heightFade;
                #endif
                // WorldLootView supplies this color per instance on the beam and ground rings.
                float3 quality = _BaseColor.rgb;
                float brightest = max(quality.r, max(quality.g, quality.b));
                float darkest = min(quality.r, min(quality.g, quality.b));
                float hueWeight = 0.82 * smoothstep(0.05, 0.25, brightest - darkest);
                float tintPeak = max(tint.r, max(tint.g, tint.b));
                tint = lerp(tint, quality * (tintPeak / max(brightest, 0.001)), hueWeight);
                return float4(tint * (_Intensity * alpha), alpha);
            }
            ENDCG
        }
    }
    Fallback Off
}
