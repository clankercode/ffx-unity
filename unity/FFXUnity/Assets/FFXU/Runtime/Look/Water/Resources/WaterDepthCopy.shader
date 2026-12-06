// FFXU (lane R11, water): copies activeDepthTexture to a 1x R32_SFloat texture right before transparents so Clear
// water and screen-space reflections can sample real opaque scene depth (PC_Renderer's SSAO runs a DepthNormals
// prepass while FFXU's classic shaders implement DepthOnly only, leaving URP's _CameraDepthTexture empty).
Shader "FFXU/Look/WaterDepthCopy"
{
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" }
        ZTest Always
        ZWrite Off
        Cull Off

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

        struct VaryingsQuad
        {
            float4 positionCS : SV_POSITION;
        };

        VaryingsQuad VertQuad(uint id : SV_VertexID)
        {
            VaryingsQuad o;
            o.positionCS = GetFullScreenTriangleVertexPosition(id);
            return o;
        }

        #if UNITY_REVERSED_Z
            #define WATER_DEPTH_INIT 1.0
            #define WATER_DEPTH_OP min
        #else
            #define WATER_DEPTH_INIT 0.0
            #define WATER_DEPTH_OP max
        #endif
        ENDHLSL

        Pass // 0: 1x or hardware-resolved MSAA depth (bindTextureMS == false)
        {
            Name "WaterDepthCopy1x"
            HLSLPROGRAM
            #pragma vertex VertQuad
            #pragma fragment Frag1x
            #pragma target 3.5

            TEXTURE2D_X_FLOAT(_FfxuWaterDepthSrc);

            float Frag1x(VaryingsQuad i) : SV_Target
            {
                return LOAD_TEXTURE2D_X(_FfxuWaterDepthSrc, uint2(i.positionCS.xy)).r;
            }
            ENDHLSL
        }

        Pass // 1: MSAA 2x unresolved depth (bindTextureMS == true)
        {
            Name "WaterDepthCopy2x"
            HLSLPROGRAM
            #pragma vertex VertQuad
            #pragma fragment Frag2x
            #pragma target 4.5

            Texture2DMS<float, 2> _FfxuWaterDepthSrc;

            float Frag2x(VaryingsQuad i) : SV_Target
            {
                int2 px = int2(i.positionCS.xy);
                float d = WATER_DEPTH_INIT;
                UNITY_UNROLL
                for (int s = 0; s < 2; s++)
                    d = WATER_DEPTH_OP(LOAD_TEXTURE2D_MSAA(_FfxuWaterDepthSrc, px, s), d);
                return d;
            }
            ENDHLSL
        }

        Pass // 2: MSAA 4x unresolved depth (bindTextureMS == true)
        {
            Name "WaterDepthCopy4x"
            HLSLPROGRAM
            #pragma vertex VertQuad
            #pragma fragment Frag4x
            #pragma target 4.5

            Texture2DMS<float, 4> _FfxuWaterDepthSrc;

            float Frag4x(VaryingsQuad i) : SV_Target
            {
                int2 px = int2(i.positionCS.xy);
                float d = WATER_DEPTH_INIT;
                UNITY_UNROLL
                for (int s = 0; s < 4; s++)
                    d = WATER_DEPTH_OP(LOAD_TEXTURE2D_MSAA(_FfxuWaterDepthSrc, px, s), d);
                return d;
            }
            ENDHLSL
        }

        Pass // 3: MSAA 8x unresolved depth (bindTextureMS == true)
        {
            Name "WaterDepthCopy8x"
            HLSLPROGRAM
            #pragma vertex VertQuad
            #pragma fragment Frag8x
            #pragma target 4.5

            Texture2DMS<float, 8> _FfxuWaterDepthSrc;

            float Frag8x(VaryingsQuad i) : SV_Target
            {
                int2 px = int2(i.positionCS.xy);
                float d = WATER_DEPTH_INIT;
                UNITY_UNROLL
                for (int s = 0; s < 8; s++)
                    d = WATER_DEPTH_OP(LOAD_TEXTURE2D_MSAA(_FfxuWaterDepthSrc, px, s), d);
                return d;
            }
            ENDHLSL
        }
    }
}
