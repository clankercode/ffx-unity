// Ported from gd-ffx (https://github.com/yutamago/gd-ffx, commit dc64581), godot/src/EffectDrawView.cs.
// Copyright (c) the gd-ffx contributors. Licensed under MIT OR Apache-2.0
// (see THIRD-PARTY-NOTICES.md). Changes for Unity: HLSL and captured hardware blend states; the blend between
// updates above 1x (lane B27); texture videos (lane B163).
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
        _TexSrgb("Texture is sRGB (a movie picture)", Float) = 0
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
            #include "../RoomSceneryClip.hlsl"
            TEXTURE2D(_Tex);
            TEXTURE2D_X(_ffx_effect_copy);
            CBUFFER_START(UnityPerMaterial)
            float _Form,_AddressU,_AddressV,_TexSrgb;
            CBUFFER_END
            // Lane B27: above 1x the effects move between the game's updates on the GPU. Each vertex carries where its
            // blend starts (TEXCOORD1, TEXCOORD2: the capture before's position and colour, or its own when it has no
            // match) and _ffx_fx_t is how far along this drawn frame is. At 1 (1x, or no blend) the capture is drawn as
            // it is, exactly: the branch takes it whole rather than a lerp's rounding.
            float _ffx_fx_t;
            struct Attributes { float3 p:POSITION; float4 c:COLOR; float2 uv:TEXCOORD0; float3 p0:TEXCOORD1; float4 c0:TEXCOORD2; };
            struct Varyings { float4 p:SV_POSITION; float4 c:COLOR; float2 uv:TEXCOORD0; };
            Varyings Vert(Attributes i) {
                float3 p=i.p; float4 c=i.c;
                if (_ffx_fx_t<1) { p=lerp(i.p0,i.p,_ffx_fx_t); c=lerp(i.c0,i.c,_ffx_fx_t); }
                Varyings o; o.p=TransformObjectToHClip(p); o.c=c; o.uv=i.uv; return o;
            }
            float Address(float v,float mode) {
                if (mode<1.5) return frac(v);
                if (mode<2.5) return 1-abs(frac(v*.5)*2-1);
                return saturate(mode>4.5 ? abs(v) : v);
            }
            float4 Frag(Varyings i):SV_Target {
                RoomSceneryClip(i.p);
                float4 t=1;
                #if FFX_FRAME_BUFFER
                    // Same copy as the distortion grid, and the same y-down UVs (v = 0 is the
                    // top of the screen: the DTT copy's first row is the screen's top). Flip
                    // only where that copy's v = 0 is the visual bottom. Vulkan's copy reads
                    // v = 0 at the visual top: the grid flip proved that (save 4 inverted).
                    float2 uv=i.uv;
                    #if !UNITY_UV_STARTS_AT_TOP
                        uv.y=1-uv.y;
                    #endif
                    t=float4(SAMPLE_TEXTURE2D_X(_ffx_effect_copy,sampler_LinearClamp,uv).rgb,1);
                #elif FFX_TEXTURE
                    // The game uploads a file texture's stored rows (bottom first) and samples them at
                    // (u, v); the import gives upright rows (top first), which Unity places from v = 0
                    // up, so the same texel is at (u, 1 - v), as gd-ffx's flip_v (effects-draw.md,
                    // "Texture coordinates"). The address mode applies after the flip, as there.
                    float2 uv=float2(i.uv.x,1-i.uv.y);
                    if (_AddressU<1.5 && _AddressV<1.5) t=SAMPLE_TEXTURE2D(_Tex,sampler_TrilinearRepeat,uv);
                    else t=SAMPLE_TEXTURE2D(_Tex,sampler_TrilinearClamp,float2(Address(uv.x,_AddressU),Address(uv.y,_AddressV)));
                    // lane B163: a movie picture (the texture videos) is an sRGB texture, read back as linear values;
                    // the file textures are raw bytes, which this pass blends as they are
                    if (_TexSrgb>.5) t.rgb=LinearToSRGB(t.rgb);
                #endif
                float4 c=t*i.c*2;
                // lane B163: a texture video (vfxtexturevideo.fx): the movie's colour, tinted by the vertex colour, opaque
                if (_Form==4) c=float4(t.rgb*saturate(i.c.rgb),1);
                else if (_Form==1) c.rgb=c.a*min(c.rgb,1);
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
