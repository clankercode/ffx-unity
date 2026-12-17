// Keep URP's occlusion estimator and filters. Only the phase of each tap changes (B513).
Shader "Hidden/FFXU/Look/StableSSAO"
{
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "RenderType" = "Opaque" }
        Cull Off ZWrite Off ZTest Always

        Pass
        {
            Name "SSAO_Occlusion"
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment SSAO
            #pragma multi_compile_fragment _ _GBUFFER_NORMALS_OCT
            #pragma multi_compile_local_fragment _INTERLEAVED_GRADIENT _BLUE_NOISE
            #pragma multi_compile_local_fragment _SOURCE_DEPTH_LOW _SOURCE_DEPTH_MEDIUM _SOURCE_DEPTH_HIGH _SOURCE_DEPTH_NORMALS
            #pragma multi_compile_local_fragment _ _ORTHOGRAPHIC
            #pragma multi_compile_local_fragment _SAMPLE_COUNT_LOW _SAMPLE_COUNT_MEDIUM _SAMPLE_COUNT_HIGH
            #include_with_pragmas "Packages/com.unity.render-pipelines.core/ShaderLibrary/FoveatedRenderingKeywords.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"
            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Random.hlsl"

            // URP's linear ramp leaves a 9.69-pixel diagonal even after bilateral blur.
            // Every sliding 4x4 covers all 16 strata: y selects a residue mod 4,
            // x walks the four values in it. Steps 4,7 keep every non-DC harmonic
            // at >= 1/4 cycle/pixel on at least one axis for URP's bilateral blur.
            // Rotate per tap, never per frame (we don't accumulate with TAA).
            float FfxuAoPhase(float2 positionSS, int tap)
            {
                uint2 pixel = uint2(positionSS);
                uint stratum = (4u * pixel.x + 7u * pixel.y) & 15u;
                return frac(stratum * (1.0 / 16.0) + ConstructFloat(JenkinsHash((uint)tap)));
            }

            // PickSamplePoint passes its tap index, not the frame number. Scope the
            // substitution to the URP header, after Core's own definition above.
            #define InterleavedGradientNoise FfxuAoPhase
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/SSAO.hlsl"
            #undef InterleavedGradientNoise
            ENDHLSL
        }

        // ScreenSpaceAmbientOcclusionPass dispatches the filters by numeric index.
        UsePass "Hidden/Universal Render Pipeline/ScreenSpaceAmbientOcclusion/SSAO_BILATERAL_HORIZONTALBLUR"
        UsePass "Hidden/Universal Render Pipeline/ScreenSpaceAmbientOcclusion/SSAO_BILATERAL_VERTICALBLUR"
        UsePass "Hidden/Universal Render Pipeline/ScreenSpaceAmbientOcclusion/SSAO_BILATERAL_FINALBLUR"
        UsePass "Hidden/Universal Render Pipeline/ScreenSpaceAmbientOcclusion/SSAO_BILATERAL_FINALBLUR_AFTEROPAQUE"
        UsePass "Hidden/Universal Render Pipeline/ScreenSpaceAmbientOcclusion/SSAO_GAUSSIAN_HORIZONTALBLUR"
        UsePass "Hidden/Universal Render Pipeline/ScreenSpaceAmbientOcclusion/SSAO_GAUSSIAN_VERTICALBLUR"
        UsePass "Hidden/Universal Render Pipeline/ScreenSpaceAmbientOcclusion/SSAO_GAUSSIAN_VERTICALBLUR_AFTEROPAQUE"
        UsePass "Hidden/Universal Render Pipeline/ScreenSpaceAmbientOcclusion/SSAO_KAWASE"
        UsePass "Hidden/Universal Render Pipeline/ScreenSpaceAmbientOcclusion/SSAO_KAWASE_AFTEROPAQUE"
    }
}
