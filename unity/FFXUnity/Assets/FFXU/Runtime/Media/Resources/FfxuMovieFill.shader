// FFXU (lane B155, f11-movie-fill): smooth, banding-free ambient fill behind movie pillar/letterboxes.
// Pass 0: 5-tap Dual-Kawase 1/2 downsample (linear half-float working targets).
// Pass 1/2: 13-tap separable Gaussian blur (7 bilinear taps per axis).
// Pass 3: 4-tap cubic B-spline upsample + ambient darkening tint + subtle fixed spatial dither.
Shader "Hidden/FFXU/MovieFill"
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

        TEXTURE2D(_FillSource);
        float4 _FillSourceSize;   // xy: source width/height, zw: 1/width, 1/height
        float4 _FillBlurStep;     // xy: horizontal/vertical UV step per Gaussian texel
        float4 _FillTint;         // rgb: display sRGB multiplier (0.30), a: dither amplitude in sRGB LSBs
        float _FillDecodeSrgb;    // 1 when _FillSource is UNorm holding sRGB-encoded values
        float _FillEncodeSrgb;    // 1 when target RT is UNorm (shader writes sRGB directly); 0 when target RT is sRGB

        struct Varyings
        {
            float4 positionCS : SV_POSITION;
            float2 uv : TEXCOORD0;
        };

        Varyings Vert(uint vertexID : SV_VertexID)
        {
            Varyings o;
            o.positionCS = GetFullScreenTriangleVertexPosition(vertexID);
            o.uv = GetFullScreenTriangleTexCoord(vertexID);
            return o;
        }

        float3 ReadSource(float2 uv)
        {
            float3 c = SAMPLE_TEXTURE2D_LOD(_FillSource, sampler_LinearClamp, uv, 0).rgb;
            if (_FillDecodeSrgb > 0.5)
                c = SRGBToLinear(saturate(c));
            return max(c, 0.0);
        }

        // Pass 0: Dual-Kawase 5-tap 1/2 downsample (anti-aliased, zero temporal shimmer).
        float4 FragDown(Varyings i) : SV_Target
        {
            float2 t = _FillSourceSize.zw;
            float3 c = ReadSource(i.uv) * 4.0;
            c += ReadSource(i.uv - t);
            c += ReadSource(i.uv + t);
            c += ReadSource(i.uv + float2(t.x, -t.y));
            c += ReadSource(i.uv - float2(t.x, -t.y));
            return float4(c * 0.125, 1.0);
        }

        // 13-tap Gaussian (sigma = 3.0 texels) collapsed into 7 hardware bilinear taps.
        float4 Gaussian1D(float2 uv, float2 stepUV)
        {
            float3 c = SAMPLE_TEXTURE2D_LOD(_FillSource, sampler_LinearClamp, uv, 0).rgb * 0.137023;
            c += 0.239337 * (SAMPLE_TEXTURE2D_LOD(_FillSource, sampler_LinearClamp, uv + 1.458435 * stepUV, 0).rgb
                           + SAMPLE_TEXTURE2D_LOD(_FillSource, sampler_LinearClamp, uv - 1.458435 * stepUV, 0).rgb);
            c += 0.139440 * (SAMPLE_TEXTURE2D_LOD(_FillSource, sampler_LinearClamp, uv + 3.403985 * stepUV, 0).rgb
                           + SAMPLE_TEXTURE2D_LOD(_FillSource, sampler_LinearClamp, uv - 3.403985 * stepUV, 0).rgb);
            c += 0.052711 * (SAMPLE_TEXTURE2D_LOD(_FillSource, sampler_LinearClamp, uv + 5.351806 * stepUV, 0).rgb
                           + SAMPLE_TEXTURE2D_LOD(_FillSource, sampler_LinearClamp, uv - 5.351806 * stepUV, 0).rgb);
            return float4(c, 1.0);
        }

        // Pass 1: Horizontal Gaussian
        float4 FragBlurH(Varyings i) : SV_Target
        {
            return Gaussian1D(i.uv, float2(_FillBlurStep.x, 0.0));
        }

        // Pass 2: Vertical Gaussian
        float4 FragBlurV(Varyings i) : SV_Target
        {
            return Gaussian1D(i.uv, float2(0.0, _FillBlurStep.y));
        }

        // 4-tap cubic B-spline reconstruction: C2 smooth when magnified over wide bars.
        float3 SampleCubicBSpline(float2 uv, float4 size)
        {
            float2 p = uv * size.xy - 0.5;
            float2 idx = floor(p);
            float2 f = p - idx;
            float2 f2 = f * f;
            float2 f3 = f2 * f;
            float2 w0 = (1.0 - 3.0 * f + 3.0 * f2 - f3) / 6.0;
            float2 w1 = (4.0 - 6.0 * f2 + 3.0 * f3) / 6.0;
            float2 w3 = f3 / 6.0;
            float2 w2 = 1.0 - w0 - w1 - w3;
            float2 g0 = w0 + w1;
            float2 g1 = w2 + w3;
            float2 a = (idx - 0.5 + w1 / g0) * size.zw;
            float2 b = (idx + 1.5 + w3 / g1) * size.zw;
            return g0.y * (g0.x * SAMPLE_TEXTURE2D_LOD(_FillSource, sampler_LinearClamp, a, 0).rgb
                         + g1.x * SAMPLE_TEXTURE2D_LOD(_FillSource, sampler_LinearClamp, float2(b.x, a.y), 0).rgb)
                 + g1.y * (g0.x * SAMPLE_TEXTURE2D_LOD(_FillSource, sampler_LinearClamp, float2(a.x, b.y), 0).rgb
                         + g1.x * SAMPLE_TEXTURE2D_LOD(_FillSource, sampler_LinearClamp, b, 0).rgb);
        }

        // Pass 3: Smooth cubic upsample + ambient tint + fixed pixel dither to eliminate 8-bit banding.
        float4 FragFinish(Varyings i) : SV_Target
        {
            float3 lin = max(SampleCubicBSpline(i.uv, _FillSourceSize), 0.0);
            float3 srgb = LinearToSRGB(saturate(lin)) * _FillTint.rgb;
            if (_FillTint.a > 0.0)
            {
                float n = (InterleavedGradientNoise(i.positionCS.xy, 0) - 0.5) * (2.0 * _FillTint.a / 255.0);
                srgb = saturate(srgb + n);
            }
            float3 outRgb = _FillEncodeSrgb > 0.5 ? srgb : SRGBToLinear(srgb);
            return float4(outRgb, 1.0);
        }
        ENDHLSL

        Pass
        {
            Name "MovieFillDown"
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment FragDown
            ENDHLSL
        }
        Pass
        {
            Name "MovieFillBlurH"
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment FragBlurH
            ENDHLSL
        }
        Pass
        {
            Name "MovieFillBlurV"
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment FragBlurV
            ENDHLSL
        }
        Pass
        {
            Name "MovieFillFinish"
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment FragFinish
            ENDHLSL
        }
    }
}
