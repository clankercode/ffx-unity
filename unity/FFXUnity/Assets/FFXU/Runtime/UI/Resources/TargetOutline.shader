// FFXU's outline round the battlers the game aims at (lane B28, BattleTargetOutline): pass 0 draws a battler's meshes
// into a mask (1 where its body is drawn; single-sampled, untested: a battler rarely stands before another), pass 1
// puts a soft ring round the mask on the picture, in the intent's colour (warm for a foe, cool for an ally).
Shader "Hidden/FFXU/UI/TargetOutline"
{
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            Name "Mask"
            Cull Off ZWrite Off ZTest Always
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma target 3.5
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            struct Attributes { float4 positionOS : POSITION; };
            struct Varyings { float4 positionCS : SV_POSITION; };
            Varyings Vert(Attributes v)
            {
                Varyings o;
                o.positionCS = TransformObjectToHClip(v.positionOS.xyz);
                return o;
            }
            half4 Frag(Varyings i) : SV_Target { return 1; }
            ENDHLSL
        }
        Pass
        {
            Name "Ring"
            Cull Off ZWrite Off ZTest Always
            Blend SrcAlpha OneMinusSrcAlpha
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma target 3.5
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            TEXTURE2D(_ToMask);
            float4 _ToTexel;    // xy: one pixel of the mask in UV, z: the ring's width in pixels
            float4 _ToColour;   // the ring (linear), a: its opacity
            struct Varyings { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; };
            Varyings Vert(uint vertexID : SV_VertexID)
            {
                Varyings o;
                o.positionCS = GetFullScreenTriangleVertexPosition(vertexID);
                o.uv = GetFullScreenTriangleTexCoord(vertexID);
                return o;
            }
            float Mask(float2 uv) { return SAMPLE_TEXTURE2D_LOD(_ToMask, sampler_LinearClamp, uv, 0).r; }
            float4 Frag(Varyings i) : SV_Target
            {
                float inside = Mask(i.uv);
                if (inside > .99) discard;
                // twelve taps on a ring of the width and eight at half of it: the share on the body is the coverage
                float w = _ToTexel.z, hits = 0;
                [unroll] for (int k = 0; k < 12; k++)
                {
                    float a = k * (6.2831853 / 12);
                    hits += Mask(i.uv + float2(cos(a), sin(a)) * w * _ToTexel.xy);
                }
                [unroll] for (int k = 0; k < 8; k++)
                {
                    float a = k * (6.2831853 / 8) + .3927;
                    hits += 1.5 * Mask(i.uv + float2(cos(a), sin(a)) * w * .5 * _ToTexel.xy);
                }
                float cover = saturate(hits / 4) * (1 - inside);
                if (cover <= .01) discard;
                return float4(_ToColour.rgb, _ToColour.a * cover);
            }
            ENDHLSL
        }
    }
}
