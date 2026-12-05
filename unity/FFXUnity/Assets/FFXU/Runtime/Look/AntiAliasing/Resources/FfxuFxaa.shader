// FFXU (lane B63, anti-aliasing): standalone FXAA 3.11 full-screen pass on LookPasses.
// Includes NVIDIA FXAA 3.11 (Copyright (c) 2014-2015 NVIDIA CORPORATION, BSD 3-Clause License)
// shipped in Unity's com.unity.render-pipelines.universal package (see THIRD-PARTY-NOTICES.md).
Shader "Hidden/FFXU/Look/AntiAliasingFxaa"
{
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" }
        Cull Off ZWrite Off ZTest Always

        Pass
        {
            Name "FFXU_FXAA"
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment Frag

            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Common.hlsl"
            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Color.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D_X(_AaSource);
            float4 _AaSourceSize; // xy: width/height, zw: 1/width, 1/height
            float _AaInputLinear; // 1 when sampling _AaSource returns linear light (sRGB/float RT)

            // FXAA 3.11 Quality PC preset 29 (high quality, low dither).
            // Route FxaaLuma through LinearToSRGB when sampling a linear/sRGB render target so dark edges
            // receive full perceptual contrast detection while color blending stays in linear space.
            #define FXAA_PC 1
            #define FXAA_HLSL_5 1
            #define FXAA_GREEN_AS_LUMA 0
            #define FXAA_QUALITY__PRESET 29
            #define FXAA_GATHER4_ALPHA 0
            #define FXAA_PC_CONSOLE 0
            #define HDR_INPUT 1
            #define FastTonemap(c) (_AaInputLinear > 0.5 ? LinearToSRGB(saturate(c)) : saturate(c))

            #include "Packages/com.unity.render-pipelines.universal/Shaders/PostProcessing/FXAA3_11.hlsl"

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

            float4 Frag(Varyings i) : SV_Target
            {
                float2 uv = i.uv;
                float4 center = SAMPLE_TEXTURE2D_X_LOD(_AaSource, sampler_LinearClamp, uv, 0.0);

                FxaaTex tex = { sampler_LinearClamp, _AaSource };
                FxaaFloat4 zero4 = FxaaFloat4(0.0, 0.0, 0.0, 0.0);
                FxaaFloat2 unitPaperWhite = FxaaFloat2(1.0, 1.0);

                float4 filtered = FxaaPixelShader(
                    uv,
                    center,
                    zero4,
                    tex,
                    tex,
                    tex,
                    _AaSourceSize.zw,
                    zero4,
                    zero4,
                    zero4,
                    0.65,   // subpixel blend amount (balanced sharpness)
                    0.125,  // relative contrast threshold (FXAA 3.11 high quality)
                    0.0312, // absolute contrast threshold for dark edges
                    0.0,
                    0.0,
                    0.0,
                    zero4,
                    unitPaperWhite
                );

                return float4(filtered.rgb, center.a);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
