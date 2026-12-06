// FFXU's turn-bar avatar outline (lanes B28, B37, B87; BattlePortraits.Outline): resolves each drawn slot from the
// supersampled 4x MSAA offscreen canvas into the single-sampled opaque portrait atlas and composites a soft outline
// behind the model using its real draw-coverage alpha (cleared to 0, written by the model's own draw; no colour key).
Shader "Hidden/FFXU/UI/PortraitOutline"
{
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" }
        Cull Off ZWrite Off ZTest Always
        Blend Off

        Pass
        {
            Name "Outline"
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma target 3.5
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D(_PoSource);
            float4 _PoRect;    // slot UV in _PoSource: xy offset, zw size
            float4 _PoTexel;   // xy: 1 / output slot pixels, z: outline width in output pixels, w: 0.5 / canvas slot pixels (clamp pad)
            float4 _PoBack;    // slot backdrop (linear RGB)
            float4 _PoColour;  // outline (linear RGB), a: opacity (0 = resolve/copy only; < -0.5 = diagnostic copy preserving alpha)
            float4 _PoParams;  // x: ring coverage boost, y: interior coverage divisor, z: 1 when renderSize > 2 * outputSize (4-tap box)

            struct Varyings { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; };
            Varyings Vert(uint vertexID : SV_VertexID)
            {
                Varyings o;
                o.positionCS = GetFullScreenTriangleVertexPosition(vertexID);
                o.uv = GetFullScreenTriangleTexCoord(vertexID);
                return o;
            }

            float4 SampleTap(float2 uv)
            {
                float pad = _PoTexel.w;
                uv = clamp(uv, pad, 1.0 - pad);
                return SAMPLE_TEXTURE2D_LOD(_PoSource, sampler_LinearClamp, _PoRect.xy + uv * _PoRect.zw, 0);
            }

            // Box-filtered colour + draw coverage (a) of the slot at output UV: 1 bilinear tap for <=2x, 4 bilinear taps for >2x.
            float4 SampleSlot(float2 uv)
            {
                if (_PoParams.z > 0.5)
                {
                    float2 q = _PoTexel.xy * 0.25;
                    return 0.25 * (
                        SampleTap(uv + float2(-q.x, -q.y)) +
                        SampleTap(uv + float2( q.x, -q.y)) +
                        SampleTap(uv + float2(-q.x,  q.y)) +
                        SampleTap(uv + float2( q.x,  q.y)));
                }
                return SampleTap(clamp(uv, _PoTexel.xy * 0.5, 1.0 - _PoTexel.xy * 0.5));
            }

            float4 Frag(Varyings i) : SV_Target
            {
                float4 src = SampleSlot(i.uv);
                if (_PoColour.a < -0.5)
                    return src;
                if (_PoColour.a <= 0)
                    return float4(src.rgb, 1);

                float inside = saturate(src.a / max(_PoParams.y, 1e-4));
                if (inside >= 0.999)
                    return float4(src.rgb, 1);

                // twelve taps on a ring of the outline's width and four at half of it: the covered share on the model
                // gives the outline's coverage (a soft edge, not a staircase)
                float w = _PoTexel.z, boost = _PoParams.x, hits = 0;
                [unroll] for (int k = 0; k < 12; k++)
                {
                    float a = k * (6.2831853 / 12);
                    hits += saturate(SampleSlot(i.uv + float2(cos(a), sin(a)) * w * _PoTexel.xy).a * boost);
                }
                [unroll] for (int k = 0; k < 4; k++)
                {
                    float a = k * (6.2831853 / 4) + .785398;
                    hits += 2 * saturate(SampleSlot(i.uv + float2(cos(a), sin(a)) * w * .5 * _PoTexel.xy).a * boost);
                }
                float cover = saturate(hits / 4);
                float outAlpha = _PoColour.a * cover;
                if (outAlpha <= 0)
                    return float4(src.rgb, 1);

                // Composite the outline behind the anti-aliased model onto the backdrop share (1 - inside):
                // at inside = 0 this equals lerp(back, outline, outAlpha); at inside = 1 the model is untouched.
                float3 rgb = max(0, src.rgb + (1 - inside) * outAlpha * (_PoColour.rgb - _PoBack.rgb));
                return float4(rgb, 1);
            }
            ENDHLSL
        }
    }
}
