// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B193, petrify-look): GPU-instanced faceted stone chunks for Remastered petrify shatter.
Shader "FFXU/Remaster/StoneChunk"
{
    Properties
    {
        _BaseColor("Base colour", Color) = (0.58, 0.59, 0.56, 1)
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" "Queue"="Geometry+5" }
        Pass
        {
            Name "UniversalForward"
            Tags { "LightMode"="UniversalForward" }
            Cull Back
            ZTest LEqual
            ZWrite On

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma target 3.5
            #pragma multi_compile_instancing

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Color.hlsl"

            float3 _ffx_fog_colour, _ffx_ambient;
            float4 _ffx_fog, _ffx_light_dirs[3], _ffx_light_colours[3];
            float _ffx_linear_out;

            CBUFFER_START(UnityPerMaterial)
            float4 _BaseColor;
            CBUFFER_END

            UNITY_INSTANCING_BUFFER_START(Props)
                UNITY_DEFINE_INSTANCED_PROP(float4, _ChunkColor)
            UNITY_INSTANCING_BUFFER_END(Props)

            struct Attributes
            {
                float3 positionOS : POSITION;
                float3 normalOS : NORMAL;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS : TEXCOORD1;
                float3 localPos : TEXCOORD2;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            Varyings Vert(Attributes i)
            {
                Varyings o;
                UNITY_SETUP_INSTANCE_ID(i);
                UNITY_TRANSFER_INSTANCE_ID(i, o);
                o.positionWS = TransformObjectToWorld(i.positionOS);
                o.positionCS = TransformWorldToHClip(o.positionWS);
                o.normalWS = TransformObjectToWorldNormal(i.normalOS);
                o.localPos = i.positionOS;
                return o;
            }

            float Hash31(float3 p)
            {
                p = frac(p * float3(0.1031, 0.1030, 0.0973));
                p += dot(p, p.yxz + 33.33);
                return frac((p.x + p.y) * p.z);
            }

            float3 OutputColour(float3 c)
            {
                return _ffx_linear_out < 0.5 ? c : SRGBToLinear(saturate(c));
            }

            float4 Frag(Varyings i) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(i);
                float4 tint = UNITY_ACCESS_INSTANCED_PROP(Props, _ChunkColor);
                float3 n = normalize(i.normalWS);

                // Subtle mineral grain across the fractured stone facet.
                float3 gp = floor(i.localPos * 9.0 + tint.w * 13.0);
                float grain = 0.88 + 0.24 * Hash31(gp);
                float3 albedo = saturate(_BaseColor.rgb * tint.rgb * grain);

                float3 light = _ffx_ambient;
                [unroll]
                for (int k = 0; k < 3; k++)
                {
                    float h = dot(_ffx_light_dirs[k].xyz, n) * 0.5 + 0.5;
                    light += _ffx_light_colours[k].xyz * (h * h);
                }
                float3 lit = min(albedo * light, 1.0);

                float3 viewDir = GetWorldSpaceNormalizeViewDir(i.positionWS);
                float rim = pow(max(1.0 - saturate(dot(n, viewDir)), 1e-6), 3.0);
                lit = saturate(lit + float3(0.09, 0.095, 0.09) * rim);

                float depth = -TransformWorldToView(i.positionWS).z;
                float t = saturate((depth - _ffx_fog.x) / max(_ffx_fog.y - _ffx_fog.x, 0.01));
                lit = lerp(lit, _ffx_fog_colour, min(pow(max(t, 1e-6), max(_ffx_fog.z, 0.001)), _ffx_fog.w));

                return float4(OutputColour(lit), 1.0);
            }
            ENDHLSL
        }
    }
}
