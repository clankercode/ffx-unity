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
            float4 _PoTexel;   // xy: 1 / output slot pixels, z: outline width in output pixels, w: gutter-safe clamp pad (0.501 / canvas slot pixels)
            float4 _PoBack;    // slot backdrop (linear RGB)
            float4 _PoColour;  // outline (linear RGB), a: opacity (0 = resolve/copy only; < -0.5 = diagnostic copy preserving alpha)
            float4 _PoParams;  // x: ring coverage boost, y: interior coverage divisor, z: 4-tap box UV half-offset (0 for 1-tap <= 2x)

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

            // Box-filtered colour + draw coverage (a) of the slot at output UV: 1 bilinear tap for <=2x, area-matched 4 bilinear taps for >2x.
            float4 SampleSlot(float2 uv)
            {
                float q = _PoParams.z;
                if (q > 0)
                {
                    return 0.25 * (
                        SampleTap(uv + float2(-q, -q)) +
                        SampleTap(uv + float2( q, -q)) +
                        SampleTap(uv + float2(-q,  q)) +
                        SampleTap(uv + float2( q,  q)));
                }
                return SampleTap(clamp(uv, _PoTexel.xy * 0.5, 1.0 - _PoTexel.xy * 0.5));
            }

            float RingMax(float2 uv, float r, float2 texel, float boost, int count, float phase)
            {
                float m = 0;
                float stepA = 6.2831853 / count;
                for (int k = 0; k < count; k++)
                {
                    float a = k * stepA + phase;
                    m = max(m, saturate(SampleSlot(uv + float2(cos(a), sin(a)) * r * texel).a * boost));
                }
                return m;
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

                float w = _PoTexel.z, boost = _PoParams.x, cover = 0;
                if (w <= 2.5)
                {
                    // 720p / 1080p: twelve taps on the outline's outer ring and six at half width for a soft, gap-free rim
                    float hits = 0;
                    [unroll] for (int k = 0; k < 12; k++)
                    {
                        float a = k * (6.2831853 / 12);
                        hits += saturate(SampleSlot(i.uv + float2(cos(a), sin(a)) * w * _PoTexel.xy).a * boost);
                    }
                    [unroll] for (int k = 0; k < 6; k++)
                    {
                        float a = k * (6.2831853 / 6) + .5235988;
                        hits += 2 * saturate(SampleSlot(i.uv + float2(cos(a), sin(a)) * w * .5 * _PoTexel.xy).a * boost);
                    }
                    cover = saturate(hits / 4);
                }
                else
                {
                    // High-res / high UI-scale (w > 2.5 px, e.g. 1440p, 2160p, 130% scale): outer 20-tap AA ring plus
                    // concentric solid-fill rings spaced every 1.1 px inward so thin parts never split into a double outline.
                    float outer = 0;
                    [unroll] for (int k = 0; k < 20; k++)
                    {
                        float a = k * (6.2831853 / 20);
                        outer += saturate(SampleSlot(i.uv + float2(cos(a), sin(a)) * w * _PoTexel.xy).a * boost);
                    }
                    float inner = 0;
                    for (int ring = 0; ring < 10; ring++)
                    {
                        float r = w - 0.95 - ring * 1.1;
                        if (r <= 0.5) break;
                        int count = r > 4.5 ? 20 : (r > 3.5 ? 16 : (r > 2.0 ? 12 : (r > 1.0 ? 8 : 6)));
                        inner = max(inner, RingMax(i.uv, r, _PoTexel.xy, boost, count, ring * 0.2617994));
                    }
                    cover = max(inner, saturate(outer / 3));
                }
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
