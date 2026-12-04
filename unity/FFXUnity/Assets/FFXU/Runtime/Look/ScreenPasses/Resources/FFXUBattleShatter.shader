// FFXU (lane B23, screen-passes): the battle-entry transition, the game's pieces over a copy of the last field frame.
// Pass 0: the background (the game's frame quad, darkened by the opacity). Pass 1: the pieces' first halves (the
// frame at their UVs, lit). Pass 2: their second halves (the glints). Positions arrive as the game left them, in its
// clip space (x right, y up). Each vertex's colour is the game's vertex colour times the colour the game drew that half
// with (setColour's, its shader's cb0[2]), as the game's PhyreBrokenScreen pixel shaders take them: the first half
// saturate(float4(frame, 1) * colour), the second saturate(colour). A piece that has finished has vertex alpha 0, so
// it is not seen. ShatterPass.cs.
Shader "Hidden/FFXU/BattleShatter"
{
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" }
        Cull Off ZWrite Off ZTest Always
        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

        TEXTURE2D(_ShatterFrame);
        float _ShatterOpacity, _ShatterRemaster;
        float4 _ShatterUvScale;

        struct Attributes { float3 position : POSITION; float2 uv : TEXCOORD0; float4 colour : COLOR; uint id : SV_VertexID; };
        struct Varyings { float4 position : SV_POSITION; float2 uv : TEXCOORD0; float4 colour : COLOR; };

        // the game's clip space (y up) into this target's (flipped where Unity renders textures upside down)
        float4 Clip(float2 p)
        {
            return float4(p.x, p.y * _ProjectionParams.x, 0.5, 1);
        }

        // the game's UVs rise with its clip space's y, as a Unity texture's v does (about 0.5 + 0.57 x, 0.5 + 0.42 y
        // at rest, measured on test-box); scaled about the middle by _ShatterUvScale so the resting glass is 0.5 + p / 2
        float2 FrameUv(float2 uv)
        {
            return 0.5 + (uv - 0.5) * _ShatterUvScale.xy;
        }

        Varyings VertBackground(uint id : SV_VertexID)
        {
            Varyings o;
            float2 p = float2((id << 1) & 2, id & 2);
            o.position = float4(p * 2 - 1, 0.5, 1);
            o.uv = float2(p.x, 1 - p.y);
            #if UNITY_UV_STARTS_AT_TOP
                o.uv.y = p.y;
            #endif
            o.colour = 1;
            return o;
        }

        float4 FragBackground(Varyings i) : SV_Target
        {
            // the game's frame quad with OutputScale (0, 0, 0, opacity): black, as opaque as the glass is whole;
            // remastered eases it
            float k = _ShatterRemaster > 0.5 ? smoothstep(0, 1, _ShatterOpacity) * 0.85 : _ShatterOpacity;
            return float4(0, 0, 0, k);
        }

        Varyings VertPiece(Attributes v)
        {
            Varyings o;
            o.position = Clip(v.position.xy);
            o.uv = v.uv;
            o.colour = v.colour;
            return o;
        }

        float4 FragFirst(Varyings i) : SV_Target
        {
            float3 frame = SAMPLE_TEXTURE2D(_ShatterFrame, sampler_LinearClamp, FrameUv(i.uv)).rgb;
            return saturate(float4(frame, 1) * i.colour);
        }

        float4 FragSecond(Varyings i) : SV_Target
        {
            // the glints, added by their alpha; remastered keeps them softer and a touch warm
            float4 c = saturate(i.colour);
            float3 g = c.rgb * c.a;
            if (_ShatterRemaster > 0.5) g *= float3(0.6, 0.57, 0.5);
            return float4(g, 0);
        }
        ENDHLSL
        Pass
        {
            Name "Shatter Background"
            Blend SrcAlpha OneMinusSrcAlpha
            HLSLPROGRAM
            #pragma vertex VertBackground
            #pragma fragment FragBackground
            ENDHLSL
        }
        Pass
        {
            Name "Shatter First"
            Blend SrcAlpha OneMinusSrcAlpha
            HLSLPROGRAM
            #pragma vertex VertPiece
            #pragma fragment FragFirst
            ENDHLSL
        }
        Pass
        {
            Name "Shatter Second"
            Blend One One
            HLSLPROGRAM
            #pragma vertex VertPiece
            #pragma fragment FragSecond
            ENDHLSL
        }
    }
}
