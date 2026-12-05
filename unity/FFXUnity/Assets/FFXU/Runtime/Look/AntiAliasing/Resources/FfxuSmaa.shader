// FFXU (lane B63, anti-aliasing): standalone SMAA 1x High full-screen pass on LookPasses.
// Includes Enhanced Subpixel Morphological Antialiasing (Copyright (C) 2013 Jorge Jimenez, Jose I. Echevarria,
// Belen Masia, Fernando Navarro, Diego Gutierrez; MIT License) shipped in Unity's com.unity.render-pipelines.universal
// package (see THIRD-PARTY-NOTICES.md).
Shader "Hidden/FFXU/Look/AntiAliasingSmaa"
{
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" }
        Cull Off ZWrite Off ZTest Always

        HLSLINCLUDE
        #pragma target 4.5

        #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Common.hlsl"
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

        TEXTURE2D_X(_AaSource);
        TEXTURE2D_X(_AaBlendTex);
        TEXTURE2D(_AaAreaTex);
        TEXTURE2D(_AaSearchTex);
        float4 _AaMetrics; // xy: 1/width, 1/height; zw: width, height

        #define SMAA_HLSL_4_1
        #define SMAA_PRESET_HIGH
        #define SMAA_RT_METRICS _AaMetrics
        #define SMAA_AREATEX_SELECT(s) s.rg
        #define SMAA_SEARCHTEX_SELECT(s) s.a
        #define LinearSampler sampler_LinearClamp
        #define PointSampler sampler_PointClamp

        #if UNITY_COLORSPACE_GAMMA
            #define GAMMA_FOR_EDGE_DETECTION (1.0)
        #else
            #define GAMMA_FOR_EDGE_DETECTION (1.0 / 2.2)
        #endif

        #include "Packages/com.unity.render-pipelines.universal/Shaders/PostProcessing/SubpixelMorphologicalAntialiasing.hlsl"
        ENDHLSL

        // Pass 0: Color edge detection (writes stencil 64 on detected edge pixels).
        Pass
        {
            Name "FFXU_SMAA_EdgeDetection"
            Stencil
            {
                WriteMask 64
                Ref 64
                Comp Always
                Pass Replace
            }

            HLSLPROGRAM
            #pragma vertex VertEdge
            #pragma fragment FragEdge

            struct VaryingsEdge
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                float4 offsets[3] : TEXCOORD1;
            };

            VaryingsEdge VertEdge(uint vertexID : SV_VertexID)
            {
                VaryingsEdge o;
                o.positionCS = GetFullScreenTriangleVertexPosition(vertexID);
                o.uv = GetFullScreenTriangleTexCoord(vertexID);
                SMAAEdgeDetectionVS(o.uv, o.offsets);
                return o;
            }

            float4 FragEdge(VaryingsEdge i) : SV_Target
            {
                return float4(SMAAColorEdgeDetectionPS(i.uv, i.offsets, _AaSource), 0.0, 0.0);
            }
            ENDHLSL
        }

        // Pass 1: Blending weight calculation (stencil == 64 skips non-edge pixels).
        Pass
        {
            Name "FFXU_SMAA_BlendWeights"
            Stencil
            {
                ReadMask 64
                WriteMask 64
                Ref 64
                Comp Equal
                Pass Keep
            }

            HLSLPROGRAM
            #pragma vertex VertBlend
            #pragma fragment FragBlend

            struct VaryingsBlend
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                float2 pixcoord : TEXCOORD1;
                float4 offsets[3] : TEXCOORD2;
            };

            VaryingsBlend VertBlend(uint vertexID : SV_VertexID)
            {
                VaryingsBlend o;
                o.positionCS = GetFullScreenTriangleVertexPosition(vertexID);
                o.uv = GetFullScreenTriangleTexCoord(vertexID);
                SMAABlendingWeightCalculationVS(o.uv, o.pixcoord, o.offsets);
                return o;
            }

            float4 FragBlend(VaryingsBlend i) : SV_Target
            {
                return SMAABlendingWeightCalculationPS(i.uv, i.pixcoord, i.offsets, _AaSource, _AaAreaTex, _AaSearchTex, 0);
            }
            ENDHLSL
        }

        // Pass 2: Neighborhood blending.
        Pass
        {
            Name "FFXU_SMAA_NeighborhoodBlend"

            HLSLPROGRAM
            #pragma vertex VertNeighbor
            #pragma fragment FragNeighbor

            struct VaryingsNeighbor
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                float4 offset : TEXCOORD1;
            };

            VaryingsNeighbor VertNeighbor(uint vertexID : SV_VertexID)
            {
                VaryingsNeighbor o;
                o.positionCS = GetFullScreenTriangleVertexPosition(vertexID);
                o.uv = GetFullScreenTriangleTexCoord(vertexID);
                SMAANeighborhoodBlendingVS(o.uv, o.offset);
                return o;
            }

            float4 FragNeighbor(VaryingsNeighbor i) : SV_Target
            {
                return SMAANeighborhoodBlendingPS(i.uv, i.offset, _AaSource, _AaBlendTex);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
