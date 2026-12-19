// Ported from gd-ffx (https://github.com/yutamago/gd-ffx, commit dc64581), godot/src/ClassicMaterials.cs.
// Copyright (c) the gd-ffx contributors. Licensed under MIT OR Apache-2.0
// (see THIRD-PARTY-NOTICES.md). Changes for Unity: HLSL with shared URP material buffer.
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
#include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Color.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareOpaqueTexture.hlsl"
// lane R7: real-time shadows (Remastered only; constant 1 without FFXU_SHADOWS)
#include "Assets/FFXU/Runtime/Look/Shadows/Shadows.hlsl"
#include "SeeThrough.hlsl"
#if FFX_CHARACTER
#include "PetrifyStone.hlsl"
#endif
TEXTURE2D(_Tex); SAMPLER(sampler_Tex);
TEXTURE2D(_Tex1); SAMPLER(sampler_Tex1);
TEXTURE2D(_Normal1); SAMPLER(sampler_Normal1);
TEXTURE2D(_Normal2); SAMPLER(sampler_Normal2);
TEXTURECUBE(_Cube); SAMPLER(sampler_Cube);
#if FFX_CHARACTER && FFX_CHAR_CTA
TEXTURE2D(_CtaTex0); TEXTURE2D(_CtaTex1); TEXTURE2D(_CtaTex2);
TEXTURE2D(_CtaTex3); TEXTURE2D(_CtaTex4); TEXTURE2D(_CtaTex5);
#endif
CBUFFER_START(UnityPerMaterial)
float4 _MaterialColour, _VertexColour, _Emissiveness, _Scroll, _UvOffset;
float4 _UVSets, _ScrollTex0, _ScrollTex1, _ScrollN1, _ScrollN2, _SpecularColour;
float4 _SceneTan, _LayerRect, _LayerUV, _LayerTransform;
float4x4 _SceneView;
float _FogEffect, _AlphaThreshold, _UvMorphSet, _Morph, _HasCube, _Shininess, _MultiTexBlend, _MapPanY;
float _LayerAlpha, _LayerOverlay, _LayerOffsetX; // lane B164/B380: runtime 2D layer alpha (0..1), UI prerender overlay flag, and ultrawide NDC X offset
// review (B249): a 2D layer's own AlphaThreshold and the cut on its texture's alpha (the game's preTransparent pass)
float _LayerCut, _TexCut;
float _ShadowReceive; // lane R7: 1 on the surfaces that take real-time shadows (Look/Shadows)
float _ActorAlpha; // the game's actor fade (1: opaque; set on a character's own fade material)
// lane B249 (farplane-look): a faded character hides what stands behind its own nearest surface (ActorFadeDepth). The
// texture holds the eye depth of the nearest opaque fragment of the same actor at each pixel (far where it drew
// nothing); the forward pass reads it at the pixel's centre while _FaderDepthOn is 1.
TEXTURE2D(_FaderDepth); SAMPLER(sampler_FaderDepth); float _FaderDepthOn;
// lane B514 (walk-model-yuna): the eye depth of a painted 2D room's invisible walk floor (RoomUnderFloor), far where there
// is none; a character's or cloth's fragment behind it is under the floor and not drawn, while _FfxuUnderFloorOn is 1.
TEXTURE2D(_FfxuUnderFloor); float _FfxuUnderFloorOn;
// lane R11 (water, Remastered only, FFXU_WATER_CLEAR): x 1/clear length (per world unit), y most of the scene behind shown,
// z the path beyond which there is no floor (the game's look stays), w the game's blend (0 premultiplied, 1 by alpha, 2 other)
float4 _WaterClarity;
float _WaterOuterSea; // lane B164: 1 on outer open-sea cylinders/bowls surrounding a level water plane
// lane B558: the flora map shaders' own per-material vectors (FloraLakeMap x: level lake ice; FloraPathMap relief scale:
// normal, parallax, ao, spec). Every pass of those shaders includes this file, and the SRP Batcher takes a shader only
// when the Material properties it lists are declared in one UnityPerMaterial buffer: so they sit here; the other
// shaders on this file leave them unused.
float4 _FloraLakeMat, _PathReliefScale;
// lane B563: the other flora shaders' per-material floats (bush, cover, crystal, detail, hero, joint plant,
// underwater, vine, grass). They include this file, so a second UnityPerMaterial buffer is illegal, and the
// SRP Batcher skips a shader whose Properties floats sit outside this one. Instancing offsets, textures,
// structured buffers, and per-draw blocks that are not Properties stay outside.
float4 _SkinMean, _SkinGlow, _SkinLight;
float _MaxDistance, _Textured, _CrystalLook, _TexScale, _Tint, _Rim, _Glint, _Pale, _Core, _Ice, _UseGreenMask, _GrassCut;
#if FFX_CLOTH
float4 _ClothBase;
float _ClothUV;
#endif
#if FFX_CHARACTER
// lane B185 (hair): per-actor remastered party hair secondary-motion chain displacements (Remastered only; 0 in Classic)
float _FfxuHairActive;
float4 _FfxuHairDisp0, _FfxuHairDisp1, _FfxuHairDisp2, _FfxuHairDisp3, _FfxuHairHead;
// lane B193 (petrify-look): game HSVPass (h, s, v, w; active when w >= 0) and Remastered stone surface
// lane B326 (zombie-pulse): game Ch_DrawMain::shade RGB tint (Zombie/Berserk/Curse pulses & Ch_SetShadeCol tints)
float4 _FfxuHsvScale, _FfxuStoneParams, _FfxuActorTint;
// lane B324 (cid-tears): character texture animation overlay layers (up to 6 patches or 1 scrolling UV layer)
float4 _CtaRect0, _CtaRect1, _CtaRect2, _CtaRect3, _CtaRect4, _CtaRect5;
float4 _CtaWeights0, _CtaWeights1;
// lane B336: two-pass ordered character card split (>= _CardCoreCut drawn opaque in FFXU_CardCore; < _CardCoreCut blended in UniversalForward; 2 disables)
float _CardCoreCut;
#endif
CBUFFER_END
#if FFX_CHARACTER
// lane B305 (hanging-braids): per draw, the rigid transform of each hanging-strand segment (3 rows each, 8 strands x 5
// segments; HairStrandSet.Rows). A vertex's strand (1-based, 0 none) and arc fraction are UV4.zw. Outside the
// per-material buffer: arrays are not material properties, and only the rebuilt hair sheets' blocks set them.
#define FFXU_STRAND_SEGMENTS 5
#define FFXU_STRAND_ROWS 120
float4 _FfxuStrand[FFXU_STRAND_ROWS];
float _FfxuStrandCount;
float3 FfxuStrandRow(int r, float3 p) { float4 p4=float4(p,1); return float3(dot(_FfxuStrand[r],p4),dot(_FfxuStrand[r+1],p4),dot(_FfxuStrand[r+2],p4)); }
// review (B305): a direction (normal, tangent) turns with the segment's rotation only
float3 FfxuStrandDir(int r, float3 v) { return float3(dot(_FfxuStrand[r].xyz,v),dot(_FfxuStrand[r+1].xyz,v),dot(_FfxuStrand[r+2].xyz,v)); }
#endif
#if FFX_CLOTH
TEXTURE2D(_ffx_cloth);
float _ffx_cloth_alpha, _ffx_cloth_debug;
#endif
float3 _ffx_colour_scale, _ffx_fog_colour, _ffx_ambient;
float4 _ffx_fog, _ffx_light_dirs[3], _ffx_light_colours[3], _ffx_layer_window;
float _ffx_time, _ffx_linear_out, _ffx_layer_far, _ffx_layer_scale_x;
#if FFXU_TARGET_MASK || FFXU_TARGET_ID
float4 _ffx_target_mask_value;
#endif
#if FFXU_TARGET_ID
TEXTURE2D_X_FLOAT(_ffx_target_scene_depth);
float4 _ffx_target_id_scale; // xy: full-res / id-res, zw: full-res - 1
#endif
// (_FfxuWaterMirror is declared in RoomSceneryClip.hlsl, included via SeeThrough.hlsl)
struct Attributes { float3 p:POSITION; float3 n:NORMAL; float4 tangent:TANGENT; float2 uv:TEXCOORD0; float2 uv1:TEXCOORD1; float2 colourRG:TEXCOORD2; float2 colourBA:TEXCOORD3; float4 colour:COLOR;
#if FFX_CLOTH || FFX_CHARACTER
    float4 uv4:TEXCOORD4; float2 uv5:TEXCOORD5;
#endif
#if FFX_CLOTH
    float2 uv6:TEXCOORD6; float2 uv7:TEXCOORD7;
#endif
};
struct Varyings { float4 clip:SV_POSITION; float4 uv:TEXCOORD0; float3 world:TEXCOORD1; float3 normal:TEXCOORD2; float3 tangent:TEXCOORD3; float4 colour:COLOR;
#if FFX_CLOTH
    float2 cloth:TEXCOORD4;
#endif
#if FFX_CHARACTER
    float3 stonePos:TEXCOORD5;
#endif
};
float3 Curve(float3 x) { return min(x,.4)*2.1 + clamp(x,.4,.58)*1.08 - .47; }
float3 OutputColour(float3 c) { return _ffx_linear_out < .5 ? c : SRGBToLinear(saturate(c)); }
float3 Fog(float3 c, float depth) {
    float t = saturate((depth-_ffx_fog.x)/max(_ffx_fog.y-_ffx_fog.x,.01));
    return lerp(c, _ffx_fog_colour, min(pow(t,max(_ffx_fog.z,.001)),_ffx_fog.w)*_FogEffect);
}
float2 Scroll(float2 v) { return frac(v * _ffx_time); }
Varyings Vert(Attributes i) {
    Varyings o;
    o.world=TransformObjectToWorld(i.p);
    float3 nW=TransformObjectToWorldNormal(i.n), tW=TransformObjectToWorldDir(i.tangent.xyz);
#if FFX_CLOTH
    o.cloth=0;
    if (_ClothBase.y > .5) {
        float2 clothUv=_ClothUV<2.5 ? i.colourRG : _ClothUV<3.5 ? i.colourBA : _ClothUV<4.5 ? i.uv4.xy : _ClothUV<5.5 ? i.uv5 : _ClothUV<6.5 ? i.uv6 : i.uv7;
        int n=2*(int)(_ClothBase.x + round(clothUv.x));
        float4 a=LOAD_TEXTURE2D(_ffx_cloth,int2(n%512,n/512));
        float4 b=LOAD_TEXTURE2D(_ffx_cloth,int2((n+1)%512,(n+1)/512));
        float4 c=lerp(a,b,_ffx_cloth_alpha);
        if (_ClothBase.z > .5) {
            // lane B158/B185: world-space displacement transfer (e.g. Wakka c005 hair cloth onto c105 hair)
            float w=saturate(c.w)*saturate(clothUv.y);
            o.cloth=float2(w,length(c.xyz)*w);
            o.world+=c.xyz*w;
        } else {
            o.cloth=float2(saturate(c.w),length(o.world-c.xyz)*saturate(c.w));
            o.world=lerp(o.world,c.xyz,o.cloth.x);
        }
    }
#endif
#if FFX_CHARACTER
    // lane B185 (hair): Remastered party hair secondary motion (4 smooth per-vertex chain weights in UV4/UV5; Off in Classic)
    // lane B305: a hanging-strand vertex moves with its strand's segments instead (HairStrandSolver.Apply).
    int strand = (int)round(i.uv4.z) - 1;
    if (_FfxuHairActive > .5 && strand >= 0 && strand < (int)_FfxuStrandCount) {
        float c = saturate(i.uv4.w) * FFXU_STRAND_SEGMENTS - .5;
        int k0 = clamp((int)floor(c), 0, FFXU_STRAND_SEGMENTS - 1);
        int k1 = min(k0 + 1, FFXU_STRAND_SEGMENTS - 1);
        int ra = strand * FFXU_STRAND_SEGMENTS * 3 + k0 * 3, rb = ra + (k1 - k0) * 3;
        float3 a = FfxuStrandRow(ra, o.world), na = FfxuStrandDir(ra, nW), ta = FfxuStrandDir(ra, tW);
        // The root (u = 0) stays on the skin: from it to the first segment's centre, ease in from no move.
        // review (B305): the normal and tangent turn with the hair (lighting, shadow bias, SSAO normals)
        if (c < 0) {
            float w = saturate(1 + 2 * c);
            o.world = lerp(o.world, a, w); nW = lerp(nW, na, w); tW = lerp(tW, ta, w);
        } else {
            float w = saturate(c - k0);
            o.world = lerp(a, FfxuStrandRow(rb, o.world), w);
            nW = lerp(na, FfxuStrandDir(rb, nW), w); tW = lerp(ta, FfxuStrandDir(rb, tW), w);
        }
    }
    else if (_FfxuHairActive > .5) {
        float4 hw = float4(i.uv4.x, i.uv4.y, i.uv5.x, i.uv5.y);
        float wSum = hw.x + hw.y + hw.z + hw.w;
        if (wSum > 1e-4) {
            float3 hd = _FfxuHairDisp0.xyz * hw.x + _FfxuHairDisp1.xyz * hw.y
                      + _FfxuHairDisp2.xyz * hw.z + _FfxuHairDisp3.xyz * hw.w;
            #if FFX_CLOTH
            hd *= (1.0 - saturate(o.cloth.x));
            #endif
            float3 baseWorld = o.world;
            o.world += hd;
            float headR = _FfxuHairHead.w;
            if (headR > .01) {
                float3 baseRel = baseWorld - _FfxuHairHead.xyz;
                float minR = min(headR, length(baseRel));
                float3 rel = o.world - _FfxuHairHead.xyz;
                float d2 = dot(rel, rel);
                if (d2 > 1e-6 && d2 < minR * minR)
                    o.world = _FfxuHairHead.xyz + rel * (minR * rsqrt(d2));
            }
        }
    }
#endif
    o.clip=TransformWorldToHClip(o.world);
    o.normal=nW; o.tangent=tW;
    o.uv=float4(i.uv,i.uv1); o.colour=i.colour;
#if FFX_CHARACTER
    o.stonePos=i.p;
#endif
#if FFX_LAYER
    float scaleX=_ffx_layer_scale_x>0 ? _ffx_layer_scale_x : 1;
    float px=-i.p.x, py=i.p.y;
    if (_LayerTransform.x>1e-4 && _LayerTransform.y>1e-4) {
        px=px*_LayerTransform.x+_LayerTransform.z;
        py=py*_LayerTransform.y+_LayerTransform.w;
    }
    float x=(px-256)/256*scaleX+_ffx_layer_window.z+_LayerOffsetX;
    float y=(-(py-224)/224+_ffx_layer_window.w)*_ffx_layer_window.y+_ffx_layer_window.x;
    float zClip;
    if (_LayerOverlay>.5) zClip=.5;
    else { float4 d=mul(UNITY_MATRIX_P,float4(0,0,-min(10*i.p.z,_ffx_layer_far),1)); zClip=d.z/d.w; }
    o.clip=float4(x*sign(UNITY_MATRIX_P[0][0]),y*sign(UNITY_MATRIX_P[1][1]),zClip,1);
#endif
#if FFX_UV1
    o.uv.xy=i.uv1;
#endif
#if FFX_UV_MORPH
    o.uv.xy=lerp(o.uv.xy, lerp(i.uv,i.uv1,_UvMorphSet),_Morph);
#endif
#if FFX_COLOUR_MORPH
    // COLOR1 as the import writes it, TEXCOORD_2 (r, g) and TEXCOORD_3 (b, a); glTFast flips
    // every UV set's v (1 - v), so g and a come back flipped: undone here
    o.colour=lerp(o.colour,float4(i.colourRG.x,1-i.colourRG.y,i.colourBA.x,1-i.colourBA.y),_Morph);
#endif
#if FFX_UV_SCROLL
    o.uv.xy+=_UvOffset.xy;
#endif
#if FFXU_SHADOW_CASTER
    o.clip=FfxuShadowCasterClip(o.world,o.normal);
#endif
    return o;
}
#include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Packing.hlsl"
float4 FfxuEncodeDepthNormal(float3 world, float3 normal)
{
    float3 n = normal;
#if FFX_LAYER
    // a 2D layer faces the camera: the view's +z row in world space (GetViewForwardDir() is -V[2], into the scene)
    n = normalize(UNITY_MATRIX_V[2].xyz);
#else
    float3 viewDir = GetWorldSpaceNormalizeViewDir(world);
    // the triangle's own plane, turned to the camera (every drawn triangle faces it; the derivatives of one pixel quad
    // come from one triangle, so this is the plane even on a silhouette)
    float3 gn = cross(ddy(world), ddx(world));
    float gLenSq = dot(gn, gn);
    gn = gLenSq > 1e-12 ? gn * rsqrt(gLenSq) : viewDir;
    if (dot(gn, viewDir) < 0) gn = -gn;
    float nLenSq = dot(n, n);
    n = nLenSq > 1e-6 ? n * rsqrt(nLenSq) : gn;
    // lane B165 (shadows-outlines): the back of a double-sided sheet (Cull Off floors, leaves, cloth, hair cards) has
    // its normal on the far side of the triangle: turn it to the side that is seen. Only that: a smooth normal on a
    // silhouette leans away from the camera on the seen side too, and turning it round (the old rule tested it against
    // the view) pointed it into the body, so SSAO drew a dark line round every character ("line-art" halos).
    // A back faces away from the camera too: a fixed hint normal (the GPU grass passes straight up) on a blade that
    // leans towards the camera is behind the blade's plane but faces the camera, and must stay up (B165 review).
    if (dot(n, gn) < 0 && dot(n, viewDir) < 0) n = -n;
    // a silhouette's normal may still lean slightly away from the view: lay it in the view's plane instead
    float facing = dot(n, viewDir);
    if (facing < .05) n = normalize(n + viewDir * (.05 - facing));
#endif
#if defined(_GBUFFER_NORMALS_OCT)
    float2 octNormalWS = PackNormalOctQuadEncode(n);
    float2 remappedOctNormalWS = saturate(octNormalWS * 0.5 + 0.5);
    return float4(PackFloat2To888(remappedOctNormalWS), 0.0);
#else
    return float4(n, 0.0);
#endif
}
#if FFX_WATER && FFXU_WATER_CLEAR
// lane R11: the Remastered water (after Curve, Fog and Scroll, which it uses)
#include "Assets/FFXU/Runtime/Look/Water/Water.hlsl"
#endif
float4 Frag(Varyings i):SV_Target {
#if !FFX_LAYER && !FFX_PROJECTEDLAYER && !FFXU_SHADOW_CASTER && !FFX_CHARACTER && !FFXU_TARGET_MASK && !FFXU_TARGET_ID
    // lanes B41/B104/B85: scenery between the third-person camera and the leader (the colour and depth passes alike, so
    // the depth pass matches what is drawn; never the shadow caster, whose light sees the whole wall; never characters,
    // their cloth, or battle target mask/id passes)
    SeeThroughClip(i.world,i.normal,i.clip);
#endif
    float depth=-TransformWorldToView(i.world).z;
#if (FFX_CHARACTER || FFX_CLOTH) && !FFXU_SHADOW_CASTER && !FFXU_TARGET_ID
    // lane B514: under a painted 2D room's walk floor, as a real floor would hide it (the dress's train in hiku02); every
    // pass the camera draws the same, so depth, SSAO and the outline agree. Shadows still see the whole body.
    // The test is in height, not depth: the floor point on this pixel's ray (at the floor's eye depth) more than a sole's
    // thickness above the fragment hides it, whatever the camera's angle, so feet on the walk mesh always stay.
    if (_FfxuUnderFloorOn > .5) {
        float floorEye = LOAD_TEXTURE2D(_FfxuUnderFloor, int2(i.clip.xy)).r;
        if (floorEye < depth) {
            float3 cam = GetCameraPositionWS();
            float floorY = cam.y + (i.world.y - cam.y) * (floorEye / max(depth, 1e-4));
            clip(.4 - (floorY - i.world.y));
        }
    }
#endif
    float2 uv=i.uv.xy;
#if FFX_UV_ANIM
    uv+=Scroll(_Scroll.xy);
#endif
#if FFXU_TARGET_MASK || FFXU_TARGET_ID
    // lane B85: battle target outline mask and pixel-ID pick share the body's exact vertex path (including FFX_CLOTH),
    // alpha-tested texture cut and HiddenParts _AlphaThreshold cut (CutAll = 2).
    #if FFX_ALPHA_TEST || FFX_CHARACTER
    clip(SAMPLE_TEXTURE2D(_Tex,sampler_Tex,uv).a-_AlphaThreshold);
    #else
    clip(1.0-_AlphaThreshold);
    #endif
    #if FFXU_TARGET_ID
    if (_ffx_target_id_scale.x > 0.0)
    {
        int2 fullPx=clamp(int2(i.clip.xy*_ffx_target_id_scale.xy),int2(0,0),int2(_ffx_target_id_scale.zw));
        float sceneRaw=LOAD_TEXTURE2D_X(_ffx_target_scene_depth,fullPx).r;
        float sceneEye=LinearEyeDepth(sceneRaw,_ZBufferParams);
        float fragEye=LinearEyeDepth(i.clip.z,_ZBufferParams);
        clip(sceneEye+max(1.5,fragEye*0.02)-fragEye);
    }
    #endif
    return _ffx_target_mask_value;
#endif
#if FFXU_SHADOW_CASTER
    #if FFX_ALPHA_TEST || FFX_CHARACTER
    clip(SAMPLE_TEXTURE2D(_Tex,sampler_Tex,uv).a-_AlphaThreshold);
    #endif
    return 0;
#endif
#if FFXU_DEPTH_NORMALS
    #if FFX_PROJECTEDLAYER
    // lane R13: an empty _LayerRect takes the mesh's projective UVs (a rebuilt room's plane: TEXCOORD0 (u d, v d),
    // TEXCOORD1 (d, 0)); else the picture is projected from the scene camera by the layer's rectangle
    if (_LayerRect.z>_LayerRect.x) {
    float3 pv=mul(_SceneView,float4(i.world,1)).xyz;
    clip(-pv.z-.001);
    float2 pndc=pv.xy/(-pv.z*_SceneTan.xy); pndc.y-=_MapPanY;
    float2 ppx=float2(256+256*pndc.x,224-224*pndc.y);
    float2 pt=(ppx-_LayerRect.xy)/max(_LayerRect.zw-_LayerRect.xy,.001);
    clip(min(pt,1-pt)); uv=lerp(_LayerUV.xy,_LayerUV.zw,pt);
    } else uv=i.uv.xy/max(i.uv.z,1e-5); // (u d, v d) over d: perspective-correct, exact from the scene camera
    #endif
    #if FFX_LAYER || FFX_PROJECTEDLAYER
    if (_FfxuWaterMirror>.5) clip(-1);
    float4 lc=SAMPLE_TEXTURE2D(_Tex,sampler_Tex,uv);
    clip(lc.a-_TexCut);
    lc*=_MaterialColour;
    #if FFX_LAYER
    lc*=i.colour;
    lc.a*=_LayerAlpha;
    #else
    lc*=_VertexColour;
    #endif
    clip(lc.a-_AlphaThreshold);
    #elif FFXU_CARD_CORE
    // lane B438: a two-pass card's solid core (the pixels FFXU_CardCore draws) joins the prepass, so SSAO shades the
    // core by its own depth and normal like the opaque body beside it (Kimahri's beard showed a lighter U on his chin)
    float4 cc=SAMPLE_TEXTURE2D(_Tex,sampler_Tex,uv);
    clip(cc.a-_AlphaThreshold);
    clip(cc.a*_MaterialColour.a-_CardCoreCut);
    #elif FFX_ALPHA_TEST || FFX_CHARACTER
    clip(SAMPLE_TEXTURE2D(_Tex,sampler_Tex,uv).a-_AlphaThreshold);
    #endif
    return FfxuEncodeDepthNormal(i.world, i.normal);
#endif
#if FFX_PROJECTEDLAYER
    if (_LayerRect.z>_LayerRect.x) {
    float3 v=mul(_SceneView,float4(i.world,1)).xyz;
    clip(-v.z-.001);
    float2 ndc=v.xy/(-v.z*_SceneTan.xy); ndc.y-=_MapPanY;
    float2 px=float2(256+256*ndc.x,224-224*ndc.y);
    float2 t=(px-_LayerRect.xy)/max(_LayerRect.zw-_LayerRect.xy,.001);
    clip(min(t,1-t)); uv=lerp(_LayerUV.xy,_LayerUV.zw,t);
    } else uv=i.uv.xy/max(i.uv.z,1e-5);
#endif
#if FFX_CHARACTER || FFX_CLOTH
    // lane B249/B262: behind the actor's own nearest surface (a faded character's inner layers): not drawn.
    // Full-resolution depth matches the forward pass pixel-for-pixel, so only a tiny depth margin is needed
    // (no half-res slope slack and no dark double-blended silhouette specks).
    if (_FaderDepthOn > .5) {
        float2 fuv = (floor(i.clip.xy) + .5) / _ScreenParams.xy;
        clip(SAMPLE_TEXTURE2D_LOD(_FaderDepth, sampler_FaderDepth, fuv, 0).r + .005 + .0002 * depth - depth);
    }
#endif
    float4 c=SAMPLE_TEXTURE2D(_Tex,sampler_Tex,uv);
#if FFX_CHARACTER && FFX_CHAR_CTA
    // lane B324 (cid-tears): PhyreChrLitShader CHR_TEXTURE_ANIMATION / CHR_TEXTURE_ANIMATION_UV overlay layers.
    // All 6 layers (GAME patches, MAYA baked eye rect, and SetMaterialUV 2-layer vertical scroll) share the same
    // per-layer rect composite; sample inside the uniform weight branch so 2x2 quad derivatives stay exact.
    if (_CtaWeights0.x > .5) { float2 p = (uv - _CtaRect0.xy) / _CtaRect0.zw; float4 s = SAMPLE_TEXTURE2D(_CtaTex0, sampler_LinearClamp, p); c = lerp(c, s, step(.001, p.x) * step(p.x, .999) * step(.001, p.y) * step(p.y, .999)); }
    if (_CtaWeights0.y > .5) { float2 p = (uv - _CtaRect1.xy) / _CtaRect1.zw; float4 s = SAMPLE_TEXTURE2D(_CtaTex1, sampler_LinearClamp, p); c = lerp(c, s, step(.001, p.x) * step(p.x, .999) * step(.001, p.y) * step(p.y, .999)); }
    if (_CtaWeights0.z > .5) { float2 p = (uv - _CtaRect2.xy) / _CtaRect2.zw; float4 s = SAMPLE_TEXTURE2D(_CtaTex2, sampler_LinearClamp, p); c = lerp(c, s, step(.001, p.x) * step(p.x, .999) * step(.001, p.y) * step(p.y, .999)); }
    if (_CtaWeights0.w > .5) { float2 p = (uv - _CtaRect3.xy) / _CtaRect3.zw; float4 s = SAMPLE_TEXTURE2D(_CtaTex3, sampler_LinearClamp, p); c = lerp(c, s, step(.001, p.x) * step(p.x, .999) * step(.001, p.y) * step(p.y, .999)); }
    if (_CtaWeights1.x > .5) { float2 p = (uv - _CtaRect4.xy) / _CtaRect4.zw; float4 s = SAMPLE_TEXTURE2D(_CtaTex4, sampler_LinearClamp, p); c = lerp(c, s, step(.001, p.x) * step(p.x, .999) * step(.001, p.y) * step(p.y, .999)); }
    if (_CtaWeights1.y > .5) { float2 p = (uv - _CtaRect5.xy) / _CtaRect5.zw; float4 s = SAMPLE_TEXTURE2D(_CtaTex5, sampler_LinearClamp, p); c = lerp(c, s, step(.001, p.x) * step(p.x, .999) * step(.001, p.y) * step(p.y, .999)); }
#endif
#if FFXU_CARD_CORE
    clip(c.a-_AlphaThreshold);
    clip(c.a*_MaterialColour.a-_CardCoreCut);
#elif FFX_ALPHA_TEST || FFX_CHARACTER
    clip(c.a-_AlphaThreshold);
    #if FFX_CHARACTER && FFX_CHAR_GLASS
    // lane B336: FFXU_CardCore already drew opaque pixels >= _CardCoreCut with depth write; UniversalForward blends only the soft fringe with ZWrite Off.
    if (_CardCoreCut < 1.5 && c.a*_MaterialColour.a >= _CardCoreCut) clip(-1);
    #endif
#endif
#if FFX_CHARACTER
    // lane B193 (petrify-look): restore the game's own HSVPass colour transform (both Classic and Remastered)
    c.rgb = FfxuApplyGameHsv(c.rgb, _FfxuHsvScale);
    float3 n=normalize(i.normal);
    // lane B326 (zombie-pulse): multiply by the game's Ch_DrawMain::shade actor tint (1,1,1 when neutral)
    float3 albedo=(c*_VertexColour*_MaterialColour).rgb*_FfxuActorTint.rgb;
    float crackCavity=1.0;
    float stoneW=saturate(_FfxuStoneParams.x);
    if (stoneW > 1e-4) {
        float3 nStone;
        FfxuStoneSurface(i.stonePos, i.world, n, _FfxuStoneParams, albedo, nStone, crackCavity);
        n = nStone;
    }
    float3 light=_ffx_ambient;
    float key=_ShadowReceive>.5 ? FfxuKeyShadow(i.world, n) : 1;
    for(int k=0;k<3;k++) {float h=dot(_ffx_light_dirs[k].xyz,n)*.5+.5; light+=_ffx_light_colours[k].xyz*h*h*(k==0 ? key : 1);}
    light *= crackCavity;
    float3 lit=min(albedo*light,1);
    if (stoneW > 1e-4) {
        float3 viewDir = GetWorldSpaceNormalizeViewDir(i.world);
        float rim = pow(max(1.0 - saturate(dot(n, viewDir)), 1e-6), 3.2);
        lit = saturate(lit + float3(0.11, 0.115, 0.11) * (rim * stoneW));
    }
    lit=Fog(lit,depth);
    #if FFX_CLOTH
    if (_ffx_cloth_debug>.5) lit=lerp(lit,lerp(float3(0,1,0),float3(1,0,0),saturate((i.cloth.y-.25)/1.75)),i.cloth.x);
    #endif
    #if FFX_CHAR_GLASS
    // the game's Transparent pass of an ALPHA_ENABLED variant: alpha = texture a x MaterialColour a, blended over the
    // picture (SRC_ALPHA, INV_SRC_ALPHA) after the alpha test (lane B40: Rikku's goggle lenses, alpha .51..1); lane
    // B225: every character card, a coverage pass too (its alpha is the coverage, cut at ClassicMaterials.CoverageFloor)
    return float4(OutputColour(lit),saturate(c.a*_MaterialColour.a*_ActorAlpha));
    #else
    return float4(OutputColour(lit),_ActorAlpha);
    #endif
#elif FFX_LAYER || FFX_PROJECTEDLAYER
    if (_FfxuWaterMirror>.5) clip(-1); // lane R11: not in the water's mirrored view
    clip(c.a-_TexCut); // review (B249): the game's preTransparent discard, on the texture's own alpha
    c*=_MaterialColour;
    #if FFX_LAYER
    c*=i.colour;
    c.a*=_LayerAlpha;
    #else
    c*=_VertexColour;
    if (_ShadowReceive>.5) c.rgb*=FfxuMapShadow(c.rgb,i.world,i.normal); // lane R13: only where asked (not on backdrops)
    #endif
    clip(c.a-_AlphaThreshold); return float4(OutputColour(c.rgb),c.a);
#elif FFX_WATER && FFXU_WATER_CLEAR
    // lane R11: the Remastered water (Look/Water/Water.hlsl): the game's water as below, then real reflections and the
    // scene under the surface by depth
    if (_FfxuWaterMirror>.5) clip(-1);
    return FfxuWater(i.world,i.normal,i.tangent,i.uv,i.colour,i.clip,depth);
#elif FFX_WATER
    float3 n=normalize(i.normal), v=normalize(i.world-GetCameraPositionWS());
    float4 reflectN=float4(.56,.70,.80,1), reflectV=reflectN;
    if (_HasCube>.5) {
        float3 a=SAMPLE_TEXTURE2D(_Normal1,sampler_Normal1,lerp(i.uv.xy,i.uv.zw,_UVSets.z)+Scroll(_ScrollN1.xy)).rgb;
        float3 b=SAMPLE_TEXTURE2D(_Normal2,sampler_Normal2,lerp(i.uv.xy,i.uv.zw,_UVSets.w)+Scroll(_ScrollN2.xy)).rgb;
        float3 t=dot(i.tangent,i.tangent)<1e-6 ? float3(-1,0,0):normalize(i.tangent);
        float3 nt=normalize(a+b-1); n=normalize(nt.x*t-nt.y*cross(t,n)+nt.z*n);
        reflectN=SAMPLE_TEXTURECUBE(_Cube,sampler_Cube,n);
        reflectV=SAMPLE_TEXTURECUBE(_Cube,sampler_Cube,reflect(v,n));
    }
    float4 baseColour=float4(0,0,0,1);
    #if FFX_TEXTURE
    baseColour+=SAMPLE_TEXTURE2D(_Tex,sampler_Tex,lerp(i.uv.xy,i.uv.zw,_UVSets.x)+Scroll(_ScrollTex0.xy));
    baseColour+=SAMPLE_TEXTURE2D(_Tex1,sampler_Tex1,lerp(i.uv.xy,i.uv.zw,_UVSets.y)+Scroll(_ScrollTex1.xy));
    #endif
    c=(baseColour*_MultiTexBlend*_MaterialColour*reflectN+reflectV*_Shininess*float4(_SpecularColour.rgb,1))*i.colour;
    #if FFX_FOG
    c.rgb=Fog(c.rgb,depth);
    #endif
    c=saturate(c*float4(_ffx_colour_scale,1)); c.rgb=OutputColour(Curve(c.rgb));
    #if FFX_REFRACTION
    float2 screen=GetNormalizedScreenSpaceUV(i.clip);
    float2 nv=mul((float3x3)UNITY_MATRIX_V,normalize(n*float3(8,1,8))).xy;
    float2 offset=clamp(float2(-.0125*nv.x,.00625*dot(n,v)*nv.y)/max(depth,10),-.05,.05);
    c.rgb=c.a*c.rgb+(1-c.a)*(SampleSceneColor(screen+offset)-SampleSceneColor(screen));
    #endif
    return c;
#else
    c*=i.colour*_MaterialColour;
    c.rgb*=1+_Emissiveness.rgb;
    if (_ShadowReceive>.5) c.rgb*=FfxuMapShadow(c.rgb,i.world,i.normal);
    #if FFX_FOG
    c.rgb=Fog(c.rgb,depth);
    #endif
    c.rgb=Curve(c.rgb*_ffx_colour_scale);
    #if FFX_PREMUL
    if (_ffx_linear_out>.5) {float a=max(c.a,1e-4); c.rgb=OutputColour(c.rgb/a)*a;}
    #else
    c.rgb=OutputColour(c.rgb);
    #endif
    return saturate(c);
#endif
}

#if FFXU_FADE_DEPTH
// lane B249 (ActorFadeDepth): the actor fade's depth pre-pass. Each opaque-origin fragment of a faded character writes
// its eye depth, cut as the forward pass cuts it; the material's blend keeps the nearest. Nothing goes to the scene.
float FragFadeDepth(Varyings i):SV_Target {
    float2 uv=i.uv.xy;
#if FFX_UV_ANIM
    uv+=Scroll(_Scroll.xy);
#endif
    clip(SAMPLE_TEXTURE2D(_Tex,sampler_Tex,uv).a-_AlphaThreshold);
    return -TransformWorldToView(i.world).z;
}
#endif
