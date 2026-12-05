// FFXU GPU upscaler: 4x4 Lanczos-2 with local neighborhood anti-ringing clamp.
// Works in perceptual (gamma 2.0) space when input/output are linear, avoiding dark halos on sharp CG edges.
Shader "Hidden/FFXU/Look/UpscaleLanczos"
{
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" }
        Cull Off ZWrite Off ZTest Always

        Pass
        {
            Name "Lanczos2"
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma target 3.5

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D(_UpscaleSource);
            SAMPLER(sampler_UpscaleSource);
            float4 _UpscaleSourceSize; // xy: src width/height, zw: 1/src width/height
            float _InputIsLinear;
            float _OutputIsLinear;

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

            float Lanczos2Weight(float x)
            {
                float ax = abs(x);
                if (ax < 1e-5) return 1.0;
                if (ax >= 2.0) return 0.0;
                const float pi = 3.14159265359;
                float px = pi * ax;
                float px2 = 0.5 * px;
                return (sin(px) / px) * (sin(px2) / px2);
            }

            float3 ReadPerceptual(float2 texelCoord)
            {
                float2 uv = (clamp(texelCoord, float2(0.0, 0.0), _UpscaleSourceSize.xy - 1.0) + 0.5) * _UpscaleSourceSize.zw;
                float3 c = SAMPLE_TEXTURE2D_LOD(_UpscaleSource, sampler_PointClamp, uv, 0).rgb;
                if (_InputIsLinear > 0.5)
                    c = sqrt(max(c, 0.0));
                return c;
            }

            float4 Frag(Varyings i) : SV_Target
            {
                float2 srcPos = i.uv * _UpscaleSourceSize.xy - 0.5;
                float2 baseIdx = floor(srcPos);
                float2 fracPos = srcPos - baseIdx;

                float wx[4];
                float wy[4];
                [unroll]
                for (int k = 0; k < 4; k++)
                {
                    float offset = (float)(k - 1);
                    wx[k] = Lanczos2Weight(fracPos.x - offset);
                    wy[k] = Lanczos2Weight(fracPos.y - offset);
                }

                float3 sum = float3(0.0, 0.0, 0.0);
                float weightSum = 0.0;
                float3 minNbr = float3(1e9, 1e9, 1e9);
                float3 maxNbr = float3(-1e9, -1e9, -1e9);

                [unroll]
                for (int y = 0; y < 4; y++)
                {
                    float3 rowSum = float3(0.0, 0.0, 0.0);
                    float rowW = 0.0;
                    [unroll]
                    for (int x = 0; x < 4; x++)
                    {
                        float3 s = ReadPerceptual(baseIdx + float2((float)(x - 1), (float)(y - 1)));
                        if (x >= 1 && x <= 2 && y >= 1 && y <= 2)
                        {
                            minNbr = min(minNbr, s);
                            maxNbr = max(maxNbr, s);
                        }
                        rowSum += s * wx[x];
                        rowW += wx[x];
                    }
                    sum += rowSum * wy[y];
                    weightSum += rowW * wy[y];
                }

                float3 color = sum / max(weightSum, 1e-5);
                // Anti-ringing: clamp overshoot to the 2x2 immediate neighborhood bounds.
                color = clamp(color, minNbr, maxNbr);
                color = saturate(color);

                if (_OutputIsLinear > 0.5)
                    color = color * color;

                return float4(color, 1.0);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
