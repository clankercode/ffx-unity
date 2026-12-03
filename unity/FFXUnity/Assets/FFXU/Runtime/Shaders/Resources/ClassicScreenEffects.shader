// Ported from gd-ffx (https://github.com/yutamago/gd-ffx, commit dc64581), godot/src/DistortionView.cs.
// Copyright (c) the gd-ffx contributors. Licensed under MIT OR Apache-2.0
// (see THIRD-PARTY-NOTICES.md). Changes for Unity: URP clip-space mesh and fade/filter passes.
Shader "FFXU/Classic/ScreenEffects"
{
    SubShader {
        Tags { "RenderPipeline"="UniversalPipeline" }
        Cull Off ZTest Always ZWrite Off
        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Color.hlsl"
        TEXTURE2D_X(_ffx_effect_copy);
        float4 _ffx_overlay_colour;
        float4 Quad(uint id:SV_VertexID):SV_POSITION { return GetFullScreenTriangleVertexPosition(id); }
        float4 Colour():SV_Target { return float4(SRGBToLinear(_ffx_overlay_colour.rgb), _ffx_overlay_colour.a); }
        struct Attributes { float3 p:POSITION; float4 c:COLOR; float2 uv:TEXCOORD0; };
        struct Varyings { float4 p:SV_POSITION; float4 c:COLOR; float2 uv:TEXCOORD0; };
        Varyings Grid(Attributes i) {
            Varyings o; o.p=float4(i.p.x*2-1,1-i.p.y*2,0,1); o.uv=i.uv; o.c=i.c;
            #if !UNITY_UV_STARTS_AT_TOP
                o.uv.y=1-o.uv.y;
            #endif
            return o;
        }
        float4 Ripple(Varyings i):SV_Target {
            return float4(SAMPLE_TEXTURE2D_X(_ffx_effect_copy,sampler_LinearClamp,i.uv).rgb * SRGBToLinear(saturate(i.c.rgb)),1);
        }
        ENDHLSL
        Pass {
            Blend SrcAlpha OneMinusSrcAlpha, One OneMinusSrcAlpha
            HLSLPROGRAM
            #pragma vertex Quad
            #pragma fragment Colour
            ENDHLSL
        }
        Pass {
            Blend SrcAlpha One, One OneMinusSrcAlpha
            HLSLPROGRAM
            #pragma vertex Quad
            #pragma fragment Colour
            ENDHLSL
        }
        Pass {
            Blend SrcAlpha One, One OneMinusSrcAlpha
            BlendOp RevSub, Add
            HLSLPROGRAM
            #pragma vertex Quad
            #pragma fragment Colour
            ENDHLSL
        }
        Pass {
            HLSLPROGRAM
            #pragma vertex Grid
            #pragma fragment Ripple
            ENDHLSL
        }
    }
}
