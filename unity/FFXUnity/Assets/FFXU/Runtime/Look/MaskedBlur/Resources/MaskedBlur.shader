// FFXU's blur-from-mask (MaskedBlur.cs): a blur whose radius varies per pixel with a mask texture.
// Pass 0 halves a picture (the dual-Kawase down filter); MaskedBlur.Record chains it into a pyramid.
// Pass 1 reads, per pixel, the two pyramid levels around the radius the mask asks for and blends them.
Shader "Hidden/FFXU/Look/MaskedBlur"
{
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" }
        Cull Off ZWrite Off ZTest Always
        HLSLINCLUDE
        #pragma target 3.5
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Color.hlsl"
        #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Random.hlsl"

        #define MB_LEVELS 7
        TEXTURE2D(_MbSource);
        TEXTURE2D(_MbMask); SAMPLER(sampler_MbMask);
        TEXTURE2D(_MbLevel1); TEXTURE2D(_MbLevel2); TEXTURE2D(_MbLevel3); TEXTURE2D(_MbLevel4);
        TEXTURE2D(_MbLevel5); TEXTURE2D(_MbLevel6); TEXTURE2D(_MbLevel7);
        // [0] is the source, [k] is pyramid level k. xy: size in pixels, zw: one pixel in UV
        float4 _MbLevelSize[MB_LEVELS + 1];
        float4 _MbSourceTexel;  // the down pass: one pixel of its source in UV
        float4 _MbDither;       // x: dither amplitude (in display values), y: 1 when the target is sRGB-encoded,
                                // z: 1 when the result is opaque (alpha 1, not the source's; lane B429)
        float4 _MbMaskST;       // xy: scale, zw: offset
        float4 _MbMaskChannel;  // weights of the mask's channels
        float4 _MbMaskTone;     // x: contrast, y: bias, z: 1 when bright is blurred, w: 1 when there is a mask
        float4 _MbMaskStep;     // xy: the gradient's step in mask UV (a fixed distance on the picture)
        float4 _MbBlur;         // x: minimum sigma, y: maximum sigma (source pixels), z: level count, w: debug view
        float4 _MbOptics;       // xy: refraction in UV per unit of mask gradient, zw: the same for the chromatic split
        float4 _MbTint;         // rgb: tint x brightness, a: saturation
        float4 _MbLight;        // rgb: light added where the mask is bright

        struct Varyings { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; };
        Varyings Vert(uint vertexID : SV_VertexID)
        {
            Varyings o;
            o.positionCS = GetFullScreenTriangleVertexPosition(vertexID);
            o.uv = GetFullScreenTriangleTexCoord(vertexID);
            return o;
        }

        // Halves _MbSource: the centre and four diagonal neighbours, each a bilinear tap (dual Kawase).
        float4 Down(Varyings i) : SV_Target
        {
            float2 t = _MbSourceTexel.xy;
            float4 c = SAMPLE_TEXTURE2D_LOD(_MbSource, sampler_LinearClamp, i.uv, 0) * 4;
            c += SAMPLE_TEXTURE2D_LOD(_MbSource, sampler_LinearClamp, i.uv - t, 0);
            c += SAMPLE_TEXTURE2D_LOD(_MbSource, sampler_LinearClamp, i.uv + t, 0);
            c += SAMPLE_TEXTURE2D_LOD(_MbSource, sampler_LinearClamp, i.uv + float2(t.x, -t.y), 0);
            c += SAMPLE_TEXTURE2D_LOD(_MbSource, sampler_LinearClamp, i.uv - float2(t.x, -t.y), 0);
            return c * .125;
        }

        // A cubic B-spline read of a small level (four bilinear taps): the level's pixels never show as squares
        // or diamonds, however far it is magnified.
        float3 Smooth(TEXTURE2D_PARAM(tex, smp), float2 uv, float4 size)
        {
            float2 p = uv * size.xy - .5;
            float2 i = floor(p), f = p - i, f2 = f * f, f3 = f2 * f;
            float2 w0 = (1 - 3 * f + 3 * f2 - f3) / 6;
            float2 w1 = (4 - 6 * f2 + 3 * f3) / 6;
            float2 w3 = f3 / 6;
            float2 w2 = 1 - w0 - w1 - w3;
            float2 g0 = w0 + w1, g1 = w2 + w3;
            float2 a = (i - .5 + w1 / g0) * size.zw;
            float2 b = (i + 1.5 + w3 / g1) * size.zw;
            return g0.y * (g0.x * SAMPLE_TEXTURE2D_LOD(tex, smp, a, 0).rgb + g1.x * SAMPLE_TEXTURE2D_LOD(tex, smp, float2(b.x, a.y), 0).rgb)
                 + g1.y * (g0.x * SAMPLE_TEXTURE2D_LOD(tex, smp, float2(a.x, b.y), 0).rgb + g1.x * SAMPLE_TEXTURE2D_LOD(tex, smp, b, 0).rgb);
        }

        float3 Level(int k, float2 uv)
        {
            // real branches: only the level asked for is read
            float4 size = _MbLevelSize[max(k, 0)];
            float3 c;
            UNITY_BRANCH if (k <= 0) c = SAMPLE_TEXTURE2D_LOD(_MbSource, sampler_LinearClamp, uv, 0).rgb;
            else UNITY_BRANCH if (k == 1) c = Smooth(TEXTURE2D_ARGS(_MbLevel1, sampler_LinearClamp), uv, size);
            else UNITY_BRANCH if (k == 2) c = Smooth(TEXTURE2D_ARGS(_MbLevel2, sampler_LinearClamp), uv, size);
            else UNITY_BRANCH if (k == 3) c = Smooth(TEXTURE2D_ARGS(_MbLevel3, sampler_LinearClamp), uv, size);
            else UNITY_BRANCH if (k == 4) c = Smooth(TEXTURE2D_ARGS(_MbLevel4, sampler_LinearClamp), uv, size);
            else UNITY_BRANCH if (k == 5) c = Smooth(TEXTURE2D_ARGS(_MbLevel5, sampler_LinearClamp), uv, size);
            else UNITY_BRANCH if (k == 6) c = Smooth(TEXTURE2D_ARGS(_MbLevel6, sampler_LinearClamp), uv, size);
            else c = Smooth(TEXTURE2D_ARGS(_MbLevel7, sampler_LinearClamp), uv, size);
            return c;
        }

        // Level k, read smoothly, is the source blurred by a Gaussian of about 1.5 * 2^(k-1) source pixels.
        // Two neighbouring levels are mixed so that the variance, not the level number, follows the sigma asked
        // for: the blur then grows evenly with the mask and shows no step where one level hands over to the next.
        #define MB_SIGMA1 1.5
        float3 Blurred(float2 uv, float sigma)
        {
            int count = (int)_MbBlur.z;
            int lo; float mix;
            if (sigma <= MB_SIGMA1)
            {
                float r = sigma / MB_SIGMA1;
                lo = 0; mix = r * r;
            }
            else
            {
                float l = log2(sigma / MB_SIGMA1);
                float whole = floor(l);
                lo = 1 + (int)whole;
                mix = (exp2(2 * (l - whole)) - 1) / 3;
            }
            if (lo >= count) { lo = count; mix = 0; }
            float3 c = Level(lo, uv);
            UNITY_BRANCH if (mix > 0) c = lerp(c, Level(lo + 1, uv), mix);
            return c;
        }

        float MaskAt(float2 uv)
        {
            float m = dot(SAMPLE_TEXTURE2D_LOD(_MbMask, sampler_MbMask, uv, 0), _MbMaskChannel);
            return saturate((m - .5) * _MbMaskTone.x + .5 + _MbMaskTone.y);
        }

        float4 Composite(Varyings i) : SV_Target
        {
            float2 uv = i.uv;
            float m = 1, amount = 1;
            float2 bend = 0;
            if (_MbMaskTone.w > 0)
            {
                float2 mu = uv * _MbMaskST.xy + _MbMaskST.zw;
                m = MaskAt(mu);
                amount = _MbMaskTone.z > 0 ? m : 1 - m;
                if (any(_MbOptics != 0))
                {
                    // the mask's slope bends the view, as a ripple on glass does
                    float2 e = _MbMaskStep.xy;
                    bend = float2(MaskAt(mu + float2(e.x, 0)) - MaskAt(mu - float2(e.x, 0)),
                                  MaskAt(mu + float2(0, e.y)) - MaskAt(mu - float2(0, e.y)));
                }
            }
            float sigma = lerp(_MbBlur.x, _MbBlur.y, amount);
            float2 at = uv + bend * _MbOptics.xy;
            float3 c;
            if (any(_MbOptics.zw != 0))
            {
                // red and blue bend a little more and a little less than green
                float2 split = bend * _MbOptics.zw;
                c.r = Blurred(at + split, sigma).r;
                c.g = Blurred(at, sigma).g;
                c.b = Blurred(at - split, sigma).b;
            }
            else c = Blurred(at, sigma);
            float luma = dot(c, float3(.2126, .7152, .0722));
            c = lerp(luma.xxx, c, _MbTint.a) * _MbTint.rgb + _MbLight.rgb * m;
            c = max(c, 0);
            // the tuning view: the blur amount as a display value
            if (_MbBlur.w > 0) c = _MbDither.y > 0 ? SRGBToLinear(amount.xxx) : amount.xxx;
            // A soft gradient in 8 bits shows steps: a pixel-fixed dither of half a display step hides them
            // (fixed, so a still picture stays still). Off when nothing is blurred: the source passes through.
            if (_MbDither.x > 0)
            {
                float n = (InterleavedGradientNoise(i.positionCS.xy, 0) - .5) * 2 * _MbDither.x;
                if (_MbDither.y > 0) c = SRGBToLinear(saturate(LinearToSRGB(c) + n));
                else c = saturate(c + n);
            }
            float alpha = SAMPLE_TEXTURE2D_LOD(_MbSource, sampler_LinearClamp, uv, 0).a;
            return float4(c, _MbDither.z > 0 ? 1 : alpha);
        }
        ENDHLSL
        Pass
        {
            Name "Masked blur down"
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Down
            ENDHLSL
        }
        Pass
        {
            Name "Masked blur composite"
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Composite
            ENDHLSL
        }
    }
}
