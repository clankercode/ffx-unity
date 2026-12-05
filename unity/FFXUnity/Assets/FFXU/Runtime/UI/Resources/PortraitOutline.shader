// FFXU's fiend outline in the turn bar's avatars (lane B28, BattlePortraits.Outline): drawn over one slot after the
// fiend, it paints the backdrop's pixels that lie within a few pixels of the fiend's in the outline colour. The fiend
// is told from its backdrop by colour: the slot's ground is one flat colour, cleared by FFXU, which no fiend matches
// (it is chosen away from the fiend's own). The picture is read from a resolved copy of the avatars' texture.
Shader "Hidden/FFXU/UI/PortraitOutline"
{
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" }
        Cull Off ZWrite Off ZTest Always
        Blend SrcAlpha OneMinusSrcAlpha
        Pass
        {
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma target 3.5
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D(_PoSource);
            float4 _PoRect;     // the slot in the copy's UV: xy offset, zw size
            float4 _PoTexel;    // xy: one pixel of the slot in the slot's own UV, z: the outline's width in pixels
            float4 _PoBack;     // the slot's backdrop (linear)
            float4 _PoColour;   // the outline (linear), a: its opacity

            struct Varyings { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; };
            Varyings Vert(uint vertexID : SV_VertexID)
            {
                Varyings o;
                o.positionCS = GetFullScreenTriangleVertexPosition(vertexID);
                o.uv = GetFullScreenTriangleTexCoord(vertexID);
                return o;
            }

            // 1 where the slot's picture at uv (the slot's own UV, kept inside it) is the fiend, 0 where it is the ground
            float Fiend(float2 uv)
            {
                uv = clamp(uv, _PoTexel.xy * .5, 1 - _PoTexel.xy * .5);
                float3 c = SAMPLE_TEXTURE2D_LOD(_PoSource, sampler_PointClamp, _PoRect.xy + uv * _PoRect.zw, 0).rgb;
                float3 d = abs(c - _PoBack.rgb);
                return step(.004 + .06 * max(max(_PoBack.r, _PoBack.g), _PoBack.b), d.r + d.g + d.b);
            }

            float4 Frag(Varyings i) : SV_Target
            {
                if (Fiend(i.uv) > .5) discard;
                // twelve taps on a ring of the outline's width and four at half of it: the share that falls on the
                // fiend gives the outline's coverage (a soft edge, not a staircase)
                float w = _PoTexel.z, hits = 0;
                [unroll] for (int k = 0; k < 12; k++)
                {
                    float a = k * (6.2831853 / 12);
                    hits += Fiend(i.uv + float2(cos(a), sin(a)) * w * _PoTexel.xy);
                }
                [unroll] for (int k = 0; k < 4; k++)
                {
                    float a = k * (6.2831853 / 4) + .785398;
                    hits += 2 * Fiend(i.uv + float2(cos(a), sin(a)) * w * .5 * _PoTexel.xy);
                }
                float cover = saturate(hits / 4);
                if (cover <= 0) discard;
                return float4(_PoColour.rgb, _PoColour.a * cover);
            }
            ENDHLSL
        }
    }
}
