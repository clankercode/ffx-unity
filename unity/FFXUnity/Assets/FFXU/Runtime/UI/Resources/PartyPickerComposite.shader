// FFXU: transparent E33-style offscreen composite shader for PartyPickerStage.
// Resolves each cell from the 4x MSAA linear HDR canvas (cleared to RGBA 0) into a single-sampled
// straight-alpha RGBA atlas, adding a subtle ground contact shadow under the feet, a painterly
// backlit halo and refined silhouette rim on the focused/hovered companion, and tonal depth grading
// for unselected or greyed members. Zero rectangular cutout box: uncovered pixels stay alpha = 0.
Shader "Hidden/FFXU/UI/PartyPickerComposite"
{
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" }
        Cull Off ZWrite Off ZTest Always
        Blend Off

        Pass
        {
            Name "Composite"
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma target 3.5
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D(_PoSource);
            float4 _PoRect;    // cell UV in _PoSource: xy offset, zw size
            float4 _PoTexel;   // xy: 1 / output cell pixels, z: rim width in output pixels, w: gutter clamp pad
            float4 _PoColour;  // rim / halo tint (linear RGB), a: rim opacity (0 = no rim)
            float4 _PoParams;  // x: ring coverage boost, y: interior coverage divisor, z: 4-tap box offset, w: body U centre (0 => 0.5)
            float4 _PoState;   // x: focus (0..1), y: brightness/dim multiplier, z: desaturate (0..1), w: shadow strength (0..1)
            float4 _PoFloor;   // x: floor V (feet height in 0..1), y: shadow radius X, z: shadow radius Y, w: aura strength (0..1)
            float _PoBodyScale; // 1 / gearScale (1.0 at default framing; < 1 when camera pulls back for long gear)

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

            float RimCover(float2 uv, float w, float boost)
            {
                float hits = 0;
                [unroll] for (int k = 0; k < 12; k++)
                {
                    float a = k * (6.2831853 / 12.0);
                    hits += saturate(SampleSlot(uv + float2(cos(a), sin(a)) * w * _PoTexel.xy).a * boost);
                }
                [unroll] for (int k = 0; k < 6; k++)
                {
                    float a = k * (6.2831853 / 6.0) + 0.5235988;
                    hits += 2.0 * saturate(SampleSlot(uv + float2(cos(a), sin(a)) * w * 0.5 * _PoTexel.xy).a * boost);
                }
                return saturate(hits / 4.2);
            }

            // Porter-Duff source-over in premultiplied linear space: src over dst.
            float4 OverPremul(float4 src, float4 dst)
            {
                return float4(src.rgb + dst.rgb * (1.0 - src.a), src.a + dst.a * (1.0 - src.a));
            }

            float4 Frag(Varyings i) : SV_Target
            {
                float2 uv = i.uv;
                float4 src = SampleSlot(uv);
                float rawCov = saturate(src.a);
                float inside = saturate(rawCov / max(_PoParams.y, 1e-4));

                // Unpremultiply MSAA-resolved linear RGB cleanly (canvas cleared to RGBA 0).
                float3 modelRgb = rawCov > 1e-4 ? max(0.0, src.rgb / rawCov) : 0.0;

                // Tonal grading: hero stands luminous; unselected companions recede gently; greyed desaturates.
                float focus = saturate(_PoState.x);
                float dim = _PoState.y;
                float desat = saturate(_PoState.z);
                float luma = dot(modelRgb, float3(0.2126, 0.7152, 0.0722));
                // Subtle cool slate shift when desaturated/unselected (chiaroscuro atmosphere).
                float3 muted = float3(luma, luma, luma) * float3(0.88, 0.92, 1.00);
                modelRgb = lerp(modelRgb, muted, desat);
                // Gentle vertical key-light gradient: head/shoulders subtly brighter than ankles.
                float vGrad = lerp(0.92, 1.05, smoothstep(0.08, 0.85, uv.y));
                modelRgb *= dim * vGrad;

                // Smooth fade to zero near cell borders so aura & shadow never show a rectangular edge.
                float edgeFade =
                    smoothstep(0.0, 0.10, uv.x) * smoothstep(1.0, 0.90, uv.x) *
                    smoothstep(0.0, 0.05, uv.y) * smoothstep(1.0, 0.92, uv.y);

                // 1. Soft ground contact shadow ellipse beneath feet (in premultiplied linear space).
                float bodyU = _PoParams.w > 0.001 ? _PoParams.w : 0.5;
                float4 bg = float4(0, 0, 0, 0);
                float shStr = _PoState.w;
                if (shStr > 1e-3)
                {
                    float2 sd = (uv - float2(bodyU, _PoFloor.x)) / max(float2(_PoFloor.y, _PoFloor.z), 1e-3);
                    float sh = exp(-dot(sd, sd) * 2.6) * shStr * edgeFade;
                    float3 shRgb = float3(0.008, 0.012, 0.022);
                    bg = float4(shRgb * sh, sh);
                }

                // 2. Painterly backlit champagne-gold halo behind the focused/hovered companion.
                float auraStr = _PoFloor.w;
                if (auraStr > 1e-3)
                {
                    float bodyScale = _PoBodyScale > 0.001 ? _PoBodyScale : 1.0;
                    float auraRx = max(_PoFloor.y * 1.2, 1e-3);
                    float2 ad = (uv - float2(bodyU, 0.48 * bodyScale)) / float2(auraRx, max(0.42 * bodyScale, 1e-3));
                    float aura = exp(-dot(ad, ad) * 2.1) * auraStr * edgeFade;
                    float4 auraLayer = float4(_PoColour.rgb * aura, aura);
                    bg = OverPremul(auraLayer, bg);
                }

                // 3. Refined luminous silhouette rim (subtle warm gold for cursor, cool pearl for hover).
                if (_PoColour.a > 1e-3 && inside < 0.999)
                {
                    float cover = RimCover(uv, _PoTexel.z, _PoParams.x);
                    float rimA = saturate(_PoColour.a * cover);
                    if (rimA > 1e-4)
                    {
                        float4 rimLayer = float4(_PoColour.rgb * rimA, rimA);
                        bg = OverPremul(rimLayer, bg);
                    }
                }

                // 4. Composite unpremultiplied model over background using exact MSAA coverage.
                float4 fg = float4(modelRgb * rawCov, rawCov);
                float4 composed = OverPremul(fg, bg);

                // Convert back to straight alpha for Unity UI Toolkit (SrcAlpha OneMinusSrcAlpha).
                float outA = saturate(composed.a);
                float3 outRgb = outA > 1e-4 ? composed.rgb / outA : 0.0;
                return float4(max(0.0, outRgb), outA);
            }
            ENDHLSL
        }
    }
}
