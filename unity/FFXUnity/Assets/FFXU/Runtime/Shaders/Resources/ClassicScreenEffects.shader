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
        float4 Composite(float4 p, int mode) {
            float4 scene = LOAD_TEXTURE2D_X(_ffx_effect_copy, uint2(p.xy));
            float3 gamma = LinearToSRGB(scene.rgb);
            float4 over = _ffx_overlay_colour;
            if (mode == 0) gamma = lerp(gamma, over.rgb, over.a);
            else gamma += over.rgb * (mode == 1 ? over.a : -over.a);
            return float4(SRGBToLinear(saturate(gamma)), over.a + scene.a * (1 - over.a));
        }
        float4 Mix(float4 p:SV_POSITION):SV_Target { return Composite(p, 0); }
        float4 Add(float4 p:SV_POSITION):SV_Target { return Composite(p, 1); }
        float4 Subtract(float4 p:SV_POSITION):SV_Target { return Composite(p, 2); }
        struct Attributes { float3 p:POSITION; float4 c:COLOR; float2 uv:TEXCOORD0; };
        struct Varyings { float4 p:SV_POSITION; float4 c:COLOR; float2 uv:TEXCOORD0; };
        Varyings Grid(Attributes i) {
            // Captured UVs are already y-down (ffx-host applies the shader's 1-v).
            // Flip only on OpenGL. On Vulkan the copy's v = 0 is the visual top:
            // flipping there inverts the screen (save 4, cdsp07, held update 373).
            Varyings o; o.p=float4(i.p.x*2-1,1-i.p.y*2,0,1); o.uv=i.uv; o.c=i.c;
            #if !UNITY_UV_STARTS_AT_TOP
                o.uv.y=1-o.uv.y;
            #endif
            return o;
        }
        float4 Ripple(Varyings i):SV_Target {
            return float4(SAMPLE_TEXTURE2D_X(_ffx_effect_copy,sampler_LinearClamp,i.uv).rgb * SRGBToLinear(saturate(i.c.rgb)),1);
        }
        TEXTURE2D_X_FLOAT(_ffx_depth_src);
        float CopyDepthFrag(float4 p:SV_POSITION):SV_Depth {
            return LOAD_TEXTURE2D_X(_ffx_depth_src, uint2(p.xy)).r;
        }
        // Lane B552 (dev depth dump): the same value as colour, into a 32-bit float target.
        float4 DepthToColourFrag(float4 p:SV_POSITION):SV_Target {
            return LOAD_TEXTURE2D_X(_ffx_depth_src, uint2(p.xy)).r;
        }
        ENDHLSL
        Pass {
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Quad
            #pragma fragment Mix
            ENDHLSL
        }
        Pass {
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Quad
            #pragma fragment Add
            ENDHLSL
        }
        Pass {
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Quad
            #pragma fragment Subtract
            ENDHLSL
        }
        Pass {
            HLSLPROGRAM
            #pragma vertex Grid
            #pragma fragment Ripple
            ENDHLSL
        }
        Pass {
            Name "CopyDepth"
            ColorMask 0
            ZTest Always
            ZWrite On
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Quad
            #pragma fragment CopyDepthFrag
            ENDHLSL
        }
        Pass {
            Name "DepthToColour"
            ZTest Always
            ZWrite Off
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Quad
            #pragma fragment DepthToColourFrag
            ENDHLSL
        }
    }
}
