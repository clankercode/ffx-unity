// Ported from gd-ffx (https://github.com/yutamago/gd-ffx, commit dc64581), godot/src/EffectDrawView.cs.
// Copyright (c) the gd-ffx contributors. Licensed under MIT OR Apache-2.0
// (see THIRD-PARTY-NOTICES.md). Changes for Unity: HLSL and captured hardware blend states.
Shader "FFXU/Classic/Effect"
{
    Properties {
        _Tex("Texture", 2D) = "white" {}
        _Form("Colour form", Float) = 0
        _AddressU("Address U", Float) = 1
        _AddressV("Address V", Float) = 1
        [Enum(UnityEngine.Rendering.CullMode)] _Cull("Cull", Float) = 0
        [Enum(UnityEngine.Rendering.CompareFunction)] _ZTest("Depth test", Float) = 4
        [Toggle] _ZWrite("Depth write", Float) = 0
        [Enum(UnityEngine.Rendering.BlendMode)] _SrcBlend("Source", Float) = 5
        [Enum(UnityEngine.Rendering.BlendMode)] _DstBlend("Destination", Float) = 10
        [Enum(UnityEngine.Rendering.BlendOp)] _BlendOp("Operation", Float) = 0
        [Enum(UnityEngine.Rendering.BlendMode)] _SrcAlpha("Alpha source", Float) = 1
        [Enum(UnityEngine.Rendering.BlendMode)] _DstAlpha("Alpha destination", Float) = 10
        [Enum(UnityEngine.Rendering.BlendOp)] _AlphaOp("Alpha operation", Float) = 0
        _ColorMask("Write mask", Float) = 15
    }
    SubShader {
        Tags { "RenderPipeline"="UniversalPipeline" }
        Pass {
            Tags { "LightMode"="UniversalForward" }
            Cull [_Cull] ZTest [_ZTest] ZWrite [_ZWrite]
            Blend [_SrcBlend] [_DstBlend], [_SrcAlpha] [_DstAlpha]
            BlendOp [_BlendOp], [_AlphaOp]
            ColorMask [_ColorMask]
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma target 3.5
            #pragma multi_compile_local _ FFX_TEXTURE
            #pragma multi_compile_local _ FFX_FRAME_BUFFER
            #pragma multi_compile_local _ FFX_AFTER_POST
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Color.hlsl"
            TEXTURE2D(_Tex);
            TEXTURE2D_X(_ffx_effect_copy);
            // 1 when the copy's shader UV (0, 0) is the visual bottom (EffectRenderPasses).
            float _ffx_copy_bottom_left;
            CBUFFER_START(UnityPerMaterial)
            float _Form,_AddressU,_AddressV;
            CBUFFER_END
            struct Attributes { float3 p:POSITION; float4 c:COLOR; float2 uv:TEXCOORD0; };
            struct Varyings { float4 p:SV_POSITION; float4 c:COLOR; float2 uv:TEXCOORD0; };
            Varyings Vert(Attributes i) {
                Varyings o; o.p=TransformObjectToHClip(i.p); o.c=i.c; o.uv=i.uv; return o;
            }
            float Address(float v,float mode) {
                if (mode<1.5) return frac(v);
                if (mode<2.5) return 1-abs(frac(v*.5)*2-1);
                return saturate(mode>4.5 ? abs(v) : v);
            }
            float4 Frag(Varyings i):SV_Target {
                float4 t=1;
                #if FFX_FRAME_BUFFER
                    // The game's UVs are y-down: v = 0 is the top of the screen. The DTT copy's
                    // first row is the screen's top, and D3D samples that row at v = 0
                    // (effects-draw.md, "Texture coordinates"; kedtt store_uv). The copy is an
                    // intermediate texture, not the backbuffer. On every API that texture's
                    // shader UV (0, 0) is the visual bottom (OpenGL native; Vulkan, D3D and
                    // Metal store intermediate targets upside down). Flip only then, so v = 0
                    // reads the visual top. The old OpenGL-only gate left Vulkan unflipped.
                    float2 uv=i.uv;
                    if (_ffx_copy_bottom_left>0.5) uv.y=1-uv.y;
                    t=float4(SAMPLE_TEXTURE2D_X(_ffx_effect_copy,sampler_LinearClamp,uv).rgb,1);
                #elif FFX_TEXTURE
                    // The game uploads a file texture's stored rows (bottom first) and samples them at
                    // (u, v); the import gives upright rows (top first), which Unity places from v = 0
                    // up, so the same texel is at (u, 1 - v), as gd-ffx's flip_v (effects-draw.md,
                    // "Texture coordinates"). The address mode applies after the flip, as there.
                    float2 uv=float2(i.uv.x,1-i.uv.y);
                    if (_AddressU<1.5 && _AddressV<1.5) t=SAMPLE_TEXTURE2D(_Tex,sampler_TrilinearRepeat,uv);
                    else t=SAMPLE_TEXTURE2D(_Tex,sampler_TrilinearClamp,float2(Address(uv.x,_AddressU),Address(uv.y,_AddressV)));
                #endif
                float4 c=t*i.c*2;
                if (_Form==1) c.rgb=c.a*min(c.rgb,1);
                else if (_Form==2) c=float4(2*i.c.a*i.c.rgb,i.c.a);
                else if (_Form==3) c=float4(2*i.c.a*i.c.rgb,2*i.c.a);
                c=saturate(c);
                #if FFX_AFTER_POST
                    c.rgb=SRGBToLinear(c.rgb);
                #endif
                return c;
            }
            ENDHLSL
        }
    }
}
