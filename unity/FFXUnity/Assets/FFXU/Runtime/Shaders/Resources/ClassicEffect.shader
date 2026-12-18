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
        _TexRenderTarget("Texture is a render target (RWTT)", Float) = 0
        _AlphaClip("Alpha clip threshold", Float) = 0
        _OverlayPull("Overlay depth pull (share of the distance to the camera)", Float) = 0
        _OverlayPullScale("Overlay depth pull (steps of a 24-bit depth buffer)", Float) = 0
        _OverlayPullFloor("Overlay depth pull floor (world units)", Float) = 0
        _OverlayPullCap("Overlay depth pull cap (share of the distance)", Float) = 0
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
            // Lane B186 / B383: FrameBuffer viewport/camera/origin mapping bound by EffectRenderPasses.FrameBufferSample.
            float4x4 _ffx_game_vp;
            float4 _ffx_fb_params; // x: LayerScaleX, y: LayerScaleY, z: mode (0 direct, 1 game camera, 2 own camera), w: copyBottomLeft (+1 BottomLeft, -1 TopLeft)
            float4 _ffx_fb_texel;  // xy: half-texel min UV, zw: 1 - half-texel max UV
            CBUFFER_START(UnityPerMaterial)
            float _Form,_AddressU,_AddressV,_TexSrgb,_TexRenderTarget,_AlphaClip,_OverlayPull,_OverlayPullScale,_OverlayPullFloor,_OverlayPullCap;
            CBUFFER_END
            // Lane B27: above 1x the effects move between the game's updates on the GPU. Each vertex carries where its
            // blend starts (TEXCOORD1, TEXCOORD2: the capture before's position and colour, or its own when it has no
            // match) and _ffx_fx_t is how far along this drawn frame is. At 1 (1x, or no blend) the capture is drawn as
            // it is, exactly: the branch takes it whole rather than a lerp's rounding.
            float _ffx_fx_t;
            struct Attributes { float3 p:POSITION; float4 c:COLOR; float2 uv:TEXCOORD0; float3 p0:TEXCOORD1; float4 c0:TEXCOORD2; };
            struct Varyings {
                float4 p:SV_POSITION; float4 c:COLOR; float2 uv:TEXCOORD0; float worldY:TEXCOORD2;
                #if FFX_FRAME_BUFFER
                    float4 gameClip:TEXCOORD1;
                #endif
            };
            Varyings Vert(Attributes i) {
                float3 p=i.p; float4 c=i.c;
                if (_ffx_fx_t<1 && _Form!=5 && _Form!=6 && _Form!=7 && _Form!=9 && _Form!=10) { p=lerp(i.p0,i.p,_ffx_fx_t); c=lerp(i.c0,i.c,_ffx_fx_t); }
                Varyings o;
                if (_Form==6) {
                    // Lane B354: VfxPersZClearShader (0x10000000): project world mesh, force far-plane depth (z = w in D3D11).
                    o.p=TransformObjectToHClip(p);
                    #if UNITY_REVERSED_Z
                        o.p.z=0;
                    #else
                        o.p.z=o.p.w;
                    #endif
                } else if (_Form==7 || _Form==9 || _Form==10) {
                    // Lane B354: clip-space VFX shaders (VfxZClearShader 0x40000000, VfxNoiseBlur* 0x20000000/0x08000000,
                    // VfxScreenFilterShader 0x10000): undo Gd.Space.Point's X mirror, match active RT/backbuffer Y via
                    // _ProjectionParams.x, and map D3D11 NDC [0..1] depth.
                    float clipY=p.y*_ProjectionParams.x;
                    float d=saturate(p.z);
                    #if UNITY_REVERSED_Z
                        float clipZ=1-d;
                    #else
                        float clipZ=d*2-1;
                    #endif
                    o.p=float4(-p.x,clipY,clipZ,1);
                } else {
                    o.p=TransformObjectToHClip(p);
                    // Lane B552: a depth-tested overlay without depth write (a lit card laid on a wall or door) is
                    // drawn nearer the camera, so that it wins the depth tie with the surface it lies on. The vertex
                    // slides along its own line to the camera, by a share of its distance, so the card does not move
                    // on screen. The share is the larger of two: a few steps of the depth buffer (one step of a
                    // 24-bit buffer is dist * dist / (2^23 * |P[2][3]|) of world distance at dist, P[2][3] being
                    // about -near), which is what the surface's own raster noise costs; and a fixed world distance,
                    // which is what the surface lying a hair in front of the card costs when the camera is close and
                    // a depth step has shrunk to nothing. The steps share is also capped (the rule caps it at a
                    // tenth of a percent of the distance, EffectOverlay.MaxShare), because the steps a surface's
                    // noise costs are a fixed handful at any distance while the steps term grows with the distance
                    // squared, so uncapped it would reach 12.5 % of the distance at the 65536 far plane and draw
                    // through anything thousands of units in front. The cap binds on the steps term only: the
                    // fixed share and the world floor pass through it. All four are zero for every other draw,
                    // which then takes the line above unchanged.
                    if (_OverlayPull>0 || _OverlayPullScale>0 || _OverlayPullFloor>0 || _OverlayPullCap>0) {
                        float3 wp=TransformObjectToWorld(p);
                        float3 toCam=_WorldSpaceCameraPos-wp;
                        float dist=max(length(toCam),1e-4);
                        float p23=abs(UNITY_MATRIX_P._m23);
                        float steps=p23>1e-6 ? _OverlayPullScale*dist/(8388608.0*p23) : 0.0;
                        steps=_OverlayPullCap>0 ? min(steps,_OverlayPullCap) : steps;
                        wp+=toCam*max(_OverlayPull,max(steps,_OverlayPullFloor/dist));
                        o.p=TransformWorldToHClip(wp);
                    }
                }
                o.c=c; o.uv=i.uv; o.worldY=p.y;
                #if FFX_FRAME_BUFFER
                    // Project the un-blended capture vertex i.p (which matches i.uv) with the game's 16:9 camera.
                    o.gameClip=mul(_ffx_game_vp,float4(i.p,1.0));
                #endif
                return o;
            }
            float Address(float v,float mode) {
                if (mode<1.5) return frac(v);
                if (mode<2.5) return 1-abs(frac(v*.5)*2-1);
                return saturate(mode>4.5 ? abs(v) : v);
            }
            float4 Frag(Varyings i):SV_Target {
                RoomSceneryClip(i.p);
                // Lane B354: depth-only Z-clear passes (ColorMask 0; VfxPersZClearShader / VfxZClearShader).
                if (_Form==6 || _Form==7) return 0;
                float4 t=1;
                #if FFX_FRAME_BUFFER
                    // Lane B186 / B383: FFX FrameBuffer draws use two distinct UV conventions:
                    //  - VSP_DTT_SPECIAL (_Form == 11, KeDttSpr/KeDttMdl, PassMain or PassDtt): y-up screen-space
                    //    distortion around the vertex's 16:9 projected position (v = 0 bottom, v = 1 top).
                    //  - VSP_NOISE_BLUR* (_Form == 9): y-up 1:1 clip-space UVs.
                    //  - VSP_SCREEN_FILTER (_Form == 10): y-down 1:1 clip-space UVs.
                    //  - Model-segment FrameBuffer reflections (h4_m8 0xd00/0x1a00, e.g. Shiva's ice shards _Form == 0,
                    //    flags 0x208): direct authored y-down 16:9 framebuffer UVs (v = 0 visual top, v = 1 visual bottom).
                    // _ffx_fb_params.w carries RenderGraph GetTextureUVOrigin(copy) == BottomLeft (+1 on OpenGL and on
                    // Vulkan/D3D11/Metal intermediate RTs where projection Y-flip puts visual top at v = 1; -1 on TopLeft).
                    float2 scale=_ffx_fb_params.x>1e-4 && _ffx_fb_params.y>1e-4 ? _ffx_fb_params.xy : float2(1,1);
                    bool copyBottomLeft=_ffx_fb_params.w>=-0.5;
                    float2 uv;
                    if (_Form==11) {
                        float mode=_ffx_fb_params.z;
                        float2 screenUv=GetNormalizedScreenSpaceUV(i.p);
                        if (!copyBottomLeft) screenUv.y=1-screenUv.y;
                        if (mode>0.5) {
                            if (i.gameClip.w>1e-2) {
                                float2 expectedUp=(i.gameClip.xy/i.gameClip.w)*0.5+0.5;
                                float2 deltaUp=i.uv-expectedUp;
                                if (!(abs(deltaUp.x)<=1.5 && abs(deltaUp.y)<=1.5)) {
                                    deltaUp=0;
                                } else if (mode>1.5) {
                                    if (abs(deltaUp.x)>0.5 || abs(deltaUp.y)>0.5) deltaUp=0;
                                    else deltaUp=clamp(deltaUp,-0.25,0.25);
                                }
                                float vSign=copyBottomLeft ? 1.0 : -1.0;
                                float2 deltaScreen=float2(deltaUp.x*scale.x,deltaUp.y*scale.y*vSign);
                                uv=screenUv+deltaScreen;
                            } else {
                                // Behind or at the game camera's plane: local passthrough instead of sampling an invalid point.
                                uv=screenUv;
                            }
                        } else {
                            uv=0.5+(i.uv-0.5)*scale;
                            if (!copyBottomLeft) uv.y=1-uv.y;
                        }
                    } else if (_Form==9) {
                        uv=i.uv;
                        if (!copyBottomLeft) uv.y=1-uv.y;
                    } else if (_Form==10) {
                        uv=i.uv;
                        if (copyBottomLeft) uv.y=1-uv.y;
                    } else {
                        // Model-segment FrameBuffer reflections (0xd00/0x1a00): direct y-down 16:9 coordinates.
                        uv=0.5+(i.uv-0.5)*scale;
                        if (copyBottomLeft) uv.y=1-uv.y;
                    }
                    if (_ffx_fb_texel.z>_ffx_fb_texel.x && _ffx_fb_texel.w>_ffx_fb_texel.y)
                        uv=clamp(uv,_ffx_fb_texel.xy,_ffx_fb_texel.zw);
                    else
                        uv=saturate(uv);
                    t=float4(SAMPLE_TEXTURE2D_X(_ffx_effect_copy,sampler_LinearClamp,uv).rgb,1);
                #elif FFX_TEXTURE
                    // File textures are imported upright (top first), which Unity places from v = 0 up, so the
                    // same texel is at (u, 1 - v). Render-target textures (RWTT) already match D3D11 top-origin
                    // on UNITY_UV_STARTS_AT_TOP APIs and need V-flip only on OpenGL.
                    if (_Form!=5 || abs(i.worldY)>0.1) {
                        float2 uv;
                        if (_TexRenderTarget>0.5) {
                            uv=i.uv;
                            #if !UNITY_UV_STARTS_AT_TOP
                                uv.y=1-uv.y;
                            #endif
                        } else {
                            uv=float2(i.uv.x,1-i.uv.y);
                        }
                        if (_TexRenderTarget>0.5) t=SAMPLE_TEXTURE2D(_Tex,sampler_LinearClamp,saturate(uv));
                        else if (_AddressU<1.5 && _AddressV<1.5) t=SAMPLE_TEXTURE2D(_Tex,sampler_TrilinearRepeat,uv);
                        else t=SAMPLE_TEXTURE2D(_Tex,sampler_TrilinearClamp,float2(Address(uv.x,_AddressU),Address(uv.y,_AddressV)));
                        // lane B163: a movie picture (the texture videos) is an sRGB texture, read back as linear values;
                        // the file textures are raw bytes, which this pass blends as they are
                        if (_TexSrgb>.5) t.rgb=LinearToSRGB(t.rgb);
                    }
                #endif
                // Lane B354: VfxGroundSpecialShader (0x80000000): RWTT where |worldY| > 0.1, scene colour copy otherwise.
                if (_Form==5) {
                    bool raised=abs(i.worldY)>0.1;
                    float2 gUv=GetNormalizedScreenSpaceUV(i.p);
                    if (_ffx_fb_params.w<-0.5) gUv.y=1-gUv.y;
                    float3 rgb=raised ? t.rgb
                        : SAMPLE_TEXTURE2D_X(_ffx_effect_copy,sampler_LinearClamp,gUv).rgb;
                    float4 gc=float4(saturate(rgb),1);
                    #if FFX_AFTER_POST
                        if (raised) gc.rgb=SRGBToLinear(gc.rgb);
                    #endif
                    return gc;
                }
                float4 c=t*i.c*2;
                if (_AlphaClip>0 && c.a<_AlphaClip) discard;
                // lane B163: a texture video (vfxtexturevideo.fx): the movie's colour, tinted by the vertex colour, opaque
                if (_Form==4) c=float4(t.rgb*saturate(i.c.rgb),1);
                else if (_Form==8) {
                    // Lane B354: VfxGrayScaleShader (0x4000): (r + g + b) / 3, keeping alpha.
                    float g=(c.r+c.g+c.b)*(1.0/3.0);
                    c=float4(g,g,g,c.a);
                }
                else if (_Form==10) c=t*i.c;
                else if (_Form==11) {
                    // Lane B354 / B383: VfxDttSpecialShader (0x1000): premultiplied (2*t.rgb*i.c.rgb)*a with a=saturate(2*i.c.a).
                    // D3D11 splits 2*a<=1 and 2*a>1 across two complementary passes; in a single pass, discarding 2*a>1
                    // punches holes through full-opacity PS2 0x80 vertices (128/255 = 0.50196 -> 2*a = 1.0039).
                    float a=saturate(i.c.a*2.0);
                    c=float4(t.rgb*i.c.rgb*(a*2.0),a);
                }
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
