// FFXU (lane B59, intro-fire): cross-fades two consecutive frames of a map texture animation above 1x
// so sped-up animated textures stay smooth instead of flashing across skipped frames.
Shader "FFXU/Look/TexAnimBlend"
{
    Properties
    {
        _MainTex("Frame A", 2D) = "white" {}
        _TexB("Frame B", 2D) = "white" {}
        _Blend("Blend", Range(0, 1)) = 0
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" }
        Cull Off
        ZTest Always
        ZWrite Off
        Pass
        {
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma target 3.5
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D(_MainTex);
            SAMPLER(sampler_MainTex);
            TEXTURE2D(_TexB);
            SAMPLER(sampler_TexB);
            float _Blend;

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
            };

            Varyings Vert(Attributes i)
            {
                Varyings o;
                o.positionCS = TransformObjectToHClip(i.positionOS.xyz);
                o.uv = i.uv;
                return o;
            }

            float4 Frag(Varyings i) : SV_Target
            {
                float4 a = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, i.uv);
                float4 b = SAMPLE_TEXTURE2D(_TexB, sampler_TexB, i.uv);
                return lerp(a, b, saturate(_Blend));
            }
            ENDHLSL
        }
    }
}
