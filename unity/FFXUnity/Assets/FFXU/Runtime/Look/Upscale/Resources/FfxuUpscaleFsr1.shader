// FFXU GPU upscaler: AMD FidelityFX Super Resolution 1 (EASU + RCAS).
// Includes AMD's ffx_a.hlsl and ffx_fsr1.hlsl (v1.20210629, MIT License, Copyright (c) 2021 Advanced Micro Devices, Inc.)
// shipped in Unity's com.unity.render-pipelines.core package (see THIRD-PARTY-NOTICES.md).
Shader "Hidden/FFXU/Look/UpscaleFsr1"
{
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" }
        Cull Off ZWrite Off ZTest Always

        HLSLINCLUDE
        #pragma target 4.5
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

        #define A_GPU 1
        #define A_HLSL 1
        // Always use 32-bit float FSR path to avoid known FP16 approximation issues on D3D11 drivers.
        #define FSR_EASU_F 1
        #define FSR_RCAS_F 1

        #include "Packages/com.unity.render-pipelines.core/Runtime/PostProcessing/Shaders/ffx/ffx_a.hlsl"
        #include "Packages/com.unity.render-pipelines.core/Runtime/PostProcessing/Shaders/ffx/ffx_fsr1.hlsl"

        TEXTURE2D(_UpscaleSource);
        float4 _UpscaleDstSize;   // xy: dst width/height, zw: 1/dst width/height
        float4 _FsrEasuCon0;
        float4 _FsrEasuCon1;
        float4 _FsrEasuCon2;
        float4 _FsrEasuCon3;
        float4 _FsrRcasCon;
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

        // EASU expects perceptual (gamma 2.0) samples in [0, 1].
        AF4 FsrEasuRF(AF2 p)
        {
            AF4 v = GATHER_RED_TEXTURE2D(_UpscaleSource, sampler_LinearClamp, p);
            return _InputIsLinear > 0.5 ? sqrt(max(v, 0.0)) : v;
        }
        AF4 FsrEasuGF(AF2 p)
        {
            AF4 v = GATHER_GREEN_TEXTURE2D(_UpscaleSource, sampler_LinearClamp, p);
            return _InputIsLinear > 0.5 ? sqrt(max(v, 0.0)) : v;
        }
        AF4 FsrEasuBF(AF2 p)
        {
            AF4 v = GATHER_BLUE_TEXTURE2D(_UpscaleSource, sampler_LinearClamp, p);
            return _InputIsLinear > 0.5 ? sqrt(max(v, 0.0)) : v;
        }
        void FsrEasuProcessInput(inout AF4 r, inout AF4 g, inout AF4 b) { }

        // RCAS uses point-sampled normalized UVs so coordinate orientation stays identical on Vulkan, D3D11 and OpenGL.
        AF4 FsrRcasLoadF(ASU2 p)
        {
            float2 uv = (float2(p) + 0.5) * _UpscaleDstSize.zw;
            return SAMPLE_TEXTURE2D_LOD(_UpscaleSource, sampler_PointClamp, uv, 0);
        }
        void FsrRcasInputF(inout AF1 r, inout AF1 g, inout AF1 b) { }
        ENDHLSL

        Pass
        {
            Name "FSR1_EASU"
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment FragEasu

            float4 FragEasu(Varyings i) : SV_Target
            {
                uint2 ip = uint2(i.uv * _UpscaleDstSize.xy);
                AF3 color;
                FsrEasuF(color, ip, asuint(_FsrEasuCon0), asuint(_FsrEasuCon1), asuint(_FsrEasuCon2), asuint(_FsrEasuCon3));
                color = saturate(color);
                if (_OutputIsLinear > 0.5)
                    color = color * color;
                return float4(color, 1.0);
            }
            ENDHLSL
        }

        Pass
        {
            Name "FSR1_RCAS"
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment FragRcas

            float4 FragRcas(Varyings i) : SV_Target
            {
                uint2 ip = uint2(i.uv * _UpscaleDstSize.xy);
                AF1 r, g, b;
                FsrRcasF(r, g, b, ip, asuint(_FsrRcasCon));
                return float4(saturate(float3(r, g, b)), 1.0);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
