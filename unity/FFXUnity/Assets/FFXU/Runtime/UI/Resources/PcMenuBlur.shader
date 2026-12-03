Shader "Hidden/FFXU/PC Menu Blur"
{
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" }
        Cull Off ZWrite Off ZTest Always
        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"
        half4 Smear(float2 uv, float2 stepUV)
        {
            half3 c = SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, uv).rgb * 0.227027;
            c += 0.316216 * (SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, uv + 1.384615 * stepUV).rgb
                            + SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, uv - 1.384615 * stepUV).rgb);
            c += 0.070270 * (SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, uv + 3.230769 * stepUV).rgb
                            + SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, uv - 3.230769 * stepUV).rgb);
            return half4(c, 1);
        }
        half4 Horizontal(Varyings i) : SV_Target { return Smear(i.texcoord, float2(4 * _BlitTexture_TexelSize.x, 0)); }
        half4 Vertical(Varyings i) : SV_Target { return Smear(i.texcoord, float2(0, _BlitTexture_TexelSize.y)); }
        ENDHLSL
        Pass
        {
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Horizontal
            ENDHLSL
        }
        Pass
        {
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Vertical
            ENDHLSL
        }
    }
}
