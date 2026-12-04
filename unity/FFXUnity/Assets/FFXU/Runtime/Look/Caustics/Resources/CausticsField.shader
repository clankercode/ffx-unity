// Draws FFXU's caustics field (../Caustics.hlsl) over a whole target: CausticsTexture's update, and the
// look test's full-screen view of the field.
Shader "Hidden/FFXU/Look/CausticsField"
{
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" }
        Cull Off ZWrite Off ZTest Always
        Pass
        {
            Name "Caustics field"
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "../Caustics.hlsl"
            struct Varyings { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; };
            Varyings Vert(uint vertexID : SV_VertexID)
            {
                Varyings o;
                o.positionCS = GetFullScreenTriangleVertexPosition(vertexID);
                o.uv = GetFullScreenTriangleTexCoord(vertexID);
                return o;
            }
            float4 Frag(Varyings i) : SV_Target
            {
                float v = Caustics(i.uv, _CausticsTone.w);
                return float4(v, v, v, 1);
            }
            ENDHLSL
        }
    }
}
