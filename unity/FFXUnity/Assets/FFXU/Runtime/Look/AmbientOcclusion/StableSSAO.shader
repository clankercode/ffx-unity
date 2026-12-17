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
            // Stratify each 2x2 quad, but scramble its phase independently per quad and
            // tap. No screen-wide ramp and no frame seed (we don't accumulate with TAA).
            float FfxuAoPhase(float2 positionSS, int tap)
            {
                uint2 pixel = uint2(positionSS);
                uint quadrant = (pixel.x & 1u) | ((pixel.y & 1u) << 1u);
                uint seed = JenkinsHash(uint3(pixel >> 1u, (uint)tap));
                uint stratum = quadrant ^ (seed >> 30u);
                return (stratum + ConstructFloat(seed)) * 0.25;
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
