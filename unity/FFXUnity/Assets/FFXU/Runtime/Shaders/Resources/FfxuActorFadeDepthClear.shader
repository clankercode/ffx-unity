// FFXU (lane B249 farplane-look): fills ActorFadeDepth's private depth texture with "nothing of the actor here".
// One full-screen triangle; drawn only by that pass (its tag is in none of the pipeline's lists).
Shader "FFXU/ActorFadeDepthClear"
{
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            Name "Clear"
            Tags { "LightMode"="FFXU_FadeDepthClear" }
            Cull Off
            ZTest Always
            ZWrite Off
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma target 3.5
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            float _FaderDepthClear;
            struct Attributes { uint id:SV_VertexID; };
            struct Varyings { float4 pos:SV_POSITION; };
            Varyings Vert(Attributes i)
            {
                Varyings o;
                float2 xy = float2((i.id << 1) & 2, i.id & 2);
                o.pos = float4(xy * 2 - 1, 1, 1);
                return o;
            }
            float Frag(Varyings i):SV_Target { return _FaderDepthClear; }
            ENDHLSL
        }
    }
}
