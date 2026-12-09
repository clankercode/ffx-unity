// FFXU (lane R11, water): the Remastered water, included by ClassicSurface.hlsl under FFX_WATER && FFXU_WATER_CLEAR
// (a local keyword WaterRuntime sets on the game's water materials in the Remastered look only; Classic keeps the
// game's water exactly). Nothing here reads the game's files: it shades with the textures the game's own water already
// has (its two textures, two normal maps and its reflection cube).
//
// What it adds to the game's water:
//   1. the game's water, as the classic path computes it (textures, scroll, normal maps, the cube, fog, colour curve);
//   2. real reflections, rippled by the game's own normal maps and strongest at grazing angles (Fresnel): the planar
//      mirror view of the room (_FfxuWaterReflection, drawn by WaterRuntime), or a short march over the depth buffer
//      (screen space). Where neither finds anything the game's cube stays;
//   3. the scene under the surface: the camera's depth and colour behind the water are read, and the floor shows
//      through by how much water the view ray crosses (Beer-Lambert, tinted by the game's own water colour) and by angle
//      (looking straight down shows most). Where nothing lies within reach (deep sea, the sky behind), the game's look
//      stays.
//
// The water keeps the game's draw order and blend (ClassicMaterials): _WaterClarity.w says which blend this material
// has, and the layer's colour and alpha are worked out so that the blend gives "the game's water, with the reflection
// laid over it, with the floor showing through": 0 premultiplied (REFRACTION_ENABLED: One, OneMinusSrcAlpha), 1 by
// alpha (SrcAlpha, OneMinusSrcAlpha), 2 any other (drawn opaque or added: reflections only). Every value stays in 0..1
// (a UNorm target clamps the output before blending), and with both terms at 0 the output is the classic one.
#ifndef FFXU_WATER_INCLUDED
#define FFXU_WATER_INCLUDED

// Opaque scene depth from URP's _CameraDepthTexture (copied once at AfterSkybox by URP's CopyDepthPass,
// shared with Remastered SSAO Source: Depth and populated whenever Remastered water is active; includes
// opaque map, wading characters, and AfterRenderingOpaques underwater flora).
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"

// the planar reflection (WaterRuntime): the room drawn mirrored about _FfxuWaterPlane.x, at reduced size, display values
TEXTURE2D(_FfxuWaterReflection); SAMPLER(sampler_FfxuWaterReflection);
// x: the mirror plane's height (world y); y: 1 while the planar reflection is drawn this frame; z: how close to the plane
// (world units) a surface must lie to use it; w: the reflections' strength (0..1)
float4 _FfxuWaterPlane;
// x: method (0 the game's cube only, 1 planar, 2 screen space); y: ripple (screen fraction per unit of normal tilt);
// z: reflectance looking straight down (Fresnel's F0); w: debug view (1 the floor's share, 2 the reflection's share)
float4 _FfxuWaterReflect;
// x: 1 to see into the water (Clear); y: how much the water's own colour tints what lies deeper (0..1)
float4 _FfxuWaterClear;
// lane B142 (water-3): open-sea reflection balance
// x: rough-water grazing Fresnel cap (0..1); y: planar distance fade start; z: distance fade end; w: far floor (0..1)
float4 _FfxuWaterSea;
// xy: feathered min XZ of level plane (-1e6 if open); zw: feathered max XZ (+1e6 if open)
float4 _FfxuWaterBounds;
// x: wave-normal weight in Fresnel (0..1); y: outer sheet-edge feather width (world units); zw: unused
float4 _FfxuWaterSeaExtra;

float FfxuFresnel(float cosView, float f0)
{
    float k = 1 - saturate(cosView);
    float k2 = k * k;
    return f0 + (1 - f0) * k2 * k2 * k;
}

float FfxuRoughFresnel(float cosView, float f0, float maxReflect)
{
    float k = 1 - saturate(cosView);
    float k2 = k * k;
    return f0 + max(maxReflect - f0, 0) * k2 * k2 * k;
}

// The eye depth of the opaque scene at a screen position (URP _CameraDepthTexture), and whether it is the sky.
float FfxuSceneEyeDepth(float2 uv, out bool sky)
{
    float raw = SampleSceneDepth(uv);
#if UNITY_REVERSED_Z
    sky = raw <= 1e-6;
#else
    sky = raw >= 1 - 1e-6;
#endif
    return LinearEyeDepth(raw, _ZBufferParams);
}

// The screen position (the same convention as GetNormalizedScreenSpaceUV) of a world point; false when behind the eye.
bool FfxuScreenOf(float3 p, out float2 uv, out float eye)
{
    float4 clip = TransformWorldToHClip(p);
    eye = clip.w;
    uv = 0;
    if (clip.w <= 1e-3) return false;
    uv = clip.xy / clip.w * .5 + .5;
#if UNITY_UV_STARTS_AT_TOP
    uv.y = 1 - uv.y;
#endif
    TransformNormalizedScreenUV(uv);
    return all(uv >= 0) && all(uv <= 1);
}

// Screen-space reflections: a march over the depth buffer along the reflected ray. Returns the colour found and how
// sure (a, faded at the screen's edges and with distance).
float4 FfxuScreenReflect(float3 world, float3 r)
{
    float3 p = world;
    float stepLen = 4;
    [loop] for (int k = 0; k < 20; k++)
    {
        p += r * stepLen;
        stepLen *= 1.22;
        float2 uv; float eye;
        if (!FfxuScreenOf(p, uv, eye)) break;
        bool sky;
        float scene = FfxuSceneEyeDepth(uv, sky);
        if (!sky && eye > scene + .25 && eye < scene + stepLen * 2)
        {
            float2 edge = saturate(min(uv, 1 - uv) * 10);
            return float4(SampleSceneColor(uv), edge.x * edge.y * saturate(1.25 - k / 20.0));
        }
    }
    return 0;
}

float4 FfxuWater(float3 world, float3 normal, float3 tangent, float4 uvs, float4 colour, float4 clipPos, float depth)
{
    // ---- 1. the game's water, exactly as the classic path draws it --------------------------------------------------
    float3 flatN = normalize(normal), n = flatN, v = normalize(world - GetCameraPositionWS());
    float3 nt = float3(0, 0, 1);
    float4 reflectN = float4(.56, .70, .80, 1), reflectV = reflectN;
    if (_HasCube > .5)
    {
        float3 a = SAMPLE_TEXTURE2D(_Normal1, sampler_Normal1, lerp(uvs.xy, uvs.zw, _UVSets.z) + Scroll(_ScrollN1.xy)).rgb;
        float3 b = SAMPLE_TEXTURE2D(_Normal2, sampler_Normal2, lerp(uvs.xy, uvs.zw, _UVSets.w) + Scroll(_ScrollN2.xy)).rgb;
        float3 t = dot(tangent, tangent) < 1e-6 ? float3(-1, 0, 0) : normalize(tangent);
        nt = normalize(a + b - 1); n = normalize(nt.x * t - nt.y * cross(t, n) + nt.z * n);
        reflectN = SAMPLE_TEXTURECUBE(_Cube, sampler_Cube, n);
        reflectV = SAMPLE_TEXTURECUBE(_Cube, sampler_Cube, reflect(v, n));
    }
    float4 baseColour = float4(0, 0, 0, 1);
#if FFX_TEXTURE
    baseColour += SAMPLE_TEXTURE2D(_Tex, sampler_Tex, lerp(uvs.xy, uvs.zw, _UVSets.x) + Scroll(_ScrollTex0.xy));
    baseColour += SAMPLE_TEXTURE2D(_Tex1, sampler_Tex1, lerp(uvs.xy, uvs.zw, _UVSets.y) + Scroll(_ScrollTex1.xy));
#endif
    float4 bodyRaw = baseColour * _MultiTexBlend * _MaterialColour * reflectN;
    float4 c = (bodyRaw + reflectV * _Shininess * float4(_SpecularColour.rgb, 1)) * colour;
    // the body alone, through the same fog and curve: what the water looks like under a reflection of our own
    float3 body = (bodyRaw * colour).rgb;
    float fogT = 0;
#if FFX_FOG
    c.rgb = Fog(c.rgb, depth);
    body = Fog(body, depth);
    {
        float ft = saturate((depth - _ffx_fog.x) / max(_ffx_fog.y - _ffx_fog.x, .01));
        fogT = min(pow(ft, max(_ffx_fog.z, .001)), _ffx_fog.w) * _FogEffect;
    }
#endif
    c = saturate(c * float4(_ffx_colour_scale, 1)); c.rgb = OutputColour(Curve(c.rgb));
    body = OutputColour(Curve(saturate(body * _ffx_colour_scale)));
    float2 screen = GetNormalizedScreenSpaceUV(clipPos);
    float mode = _WaterClarity.w;
    // the layer as premultiplied colour P and coverage a (what the blend lays over the scene)
    float3 P; float a = c.a;
#if FFX_REFRACTION
    float2 nv = mul((float3x3)UNITY_MATRIX_V, normalize(n * float3(8, 1, 8))).xy;
    float2 offset = clamp(float2(-.0125 * nv.x, .00625 * dot(n, v) * nv.y) / max(depth, 10), -.05, .05);
    float3 refractDiff = SampleSceneColor(screen + offset) - SampleSceneColor(screen);
    P = c.a * c.rgb + (1 - c.a) * refractDiff;
#else
    P = mode < .5 ? c.rgb : c.rgb * c.a;
#endif
    // feathered shoreline edges (vertex alpha fading to 0) keep their soft border without a hard mirror or clear step.
    // mode 0 (refraction) has low c.a across the body so feathers over 0..0.18; mode 1 (alpha-blended seas such as
    // Besaid cliff over its turquoise shoal) uses c.a directly as sheet opacity, so scaling linearly avoids a seam.
    float edgeAlpha = mode < .5 ? smoothstep(0, .18, c.a) : mode < 1.5 ? saturate(c.a) : 1;

    // ---- 2. reflections -----------------------------------------------------------------------------------------------
    // lane B164: outer open-sea cylinders/bowls (swin02, slik00, bsil00, lchb01/02, ptkl*, cdsp02, bsil05_a) sit
    // around and below the level sea plane with vertical cylinder normals; evaluate Fresnel, wave ripple and distance
    // fade on the virtual horizontal sea plane at y = _FfxuWaterPlane.x so reflections stay C∞ continuous to the horizon.
    bool outerSea = _WaterOuterSea > .5;
    float eyeAbove = GetCameraPositionWS().y - _FfxuWaterPlane.x;
    float3 effFlatN = flatN;
    float3 effN = n;
    float effDepth = depth;
    if (outerSea)
    {
        effFlatN = float3(0, 1, 0);
        if (_HasCube > .5)
        {
            float3 ht = float3(tangent.x, 0, tangent.z);
            float htSq = dot(ht, ht);
            ht = htSq < 1e-6 ? float3(-1, 0, 0) : ht * rsqrt(htSq);
            effN = normalize(nt.x * ht - nt.y * cross(ht, effFlatN) + nt.z * effFlatN);
        }
        else effN = effFlatN;
        effDepth = (eyeAbove > 0 && v.y < -1e-5)
            ? (eyeAbove / max(-v.y, 1e-4)) * max(dot(v, GetViewForwardDir()), .05)
            : 1e6;
    }
    float flatFacing = saturate(dot(-v, effFlatN));
    float normalWeight = _FfxuWaterSeaExtra.x;
    float3 fresN = normalize(lerp(effFlatN, effN, normalWeight));
    float facing = saturate(dot(-v, fresN));
    float maxReflect = _FfxuWaterSea.x > 0 ? _FfxuWaterSea.x : 1;
    float fres = FfxuRoughFresnel(facing, _FfxuWaterReflect.z, maxReflect);
    float clearFres = FfxuFresnel(flatFacing, _FfxuWaterReflect.z);
    // camera-aligned wave ripple (invariant to camera yaw), stretched vertically at grazing open-sea distances so
    // sky and clouds break up into shimmering wave reflections instead of blurry static smears
    float2 rippleTilt = mul((float3x3)UNITY_MATRIX_V, effN - effFlatN).xy;
    float farWave = smoothstep(200.0, 900.0, effDepth);
    float verticalBoost = lerp(1.0, lerp(1.2, 2.6, 1 - flatFacing), farWave);
    float2 ripple = float2(rippleTilt.x, rippleTilt.y * verticalBoost) * _FfxuWaterReflect.y;
    float4 mirror = 0;
    float method = _FfxuWaterReflect.x;
    if (method > .5 && method < 1.5)
    {
        float dist = abs(world.y - _FfxuWaterPlane.x);
        bool onMirror = outerSea ? (eyeAbove > 0 && v.y < 0) : (dist < _FfxuWaterPlane.z);
        if (_FfxuWaterPlane.y > .5 && onMirror)
        {
            float planeFade = outerSea
                ? smoothstep(0.0, 0.004, -v.y)
                : saturate((_FfxuWaterPlane.z - dist) / max(_FfxuWaterPlane.z * .25, 1e-3));
            float distFade = 1;
            if (_FfxuWaterSea.z > _FfxuWaterSea.y)
            {
                float dt = saturate((effDepth - _FfxuWaterSea.y) / (_FfxuWaterSea.z - _FfxuWaterSea.y));
                dt = dt * dt * (3 - 2 * dt);
                distFade = lerp(1, _FfxuWaterSea.w, dt);
            }
            float sheetEdge = 1;
            if (!outerSea && _FfxuWaterSeaExtra.y > 0)
            {
                float edgeDist = min(min(world.x - _FfxuWaterBounds.x, _FfxuWaterBounds.z - world.x),
                                     min(world.z - _FfxuWaterBounds.y, _FfxuWaterBounds.w - world.z));
                float ef = saturate(edgeDist / _FfxuWaterSeaExtra.y);
                ef = ef * ef * (3 - 2 * ef);
                // keep near-camera shore/dock reflections full strength; feather only distant outer sheet boundaries
                sheetEdge = lerp(1, ef, smoothstep(350.0, 650.0, effDepth));
            }
            mirror = float4(SAMPLE_TEXTURE2D(_FfxuWaterReflection, sampler_FfxuWaterReflection, saturate(screen + ripple)).rgb,
                planeFade * distFade * sheetEdge);
        }
    }
    else if (method > 1.5)
        mirror = FfxuScreenReflect(world, reflect(v, effN));
    // Rbase: surface reflection share, attenuated by room fog so foggy horizons stay seamless
    float Rbase = saturate(fres * _FfxuWaterPlane.w * mirror.a * (1 - fogT));
    float R = Rbase * edgeAlpha;

    // ---- 3. the scene under the surface -------------------------------------------------------------------------------
    float s = 0;
    float3 below = 0;
    if (!outerSea && _FfxuWaterClear.x > .5 && mode < 1.5 && _WaterClarity.y > 0 && edgeAlpha > 0)
    {
        bool sky;
        float2 refr = saturate(screen + ripple * .5);
        float scene = FfxuSceneEyeDepth(refr, sky);
        // a bent sample that lands on the sky or in front of the water is the wrong pixel: take the straight one
        if (sky || scene < depth) { refr = screen; scene = FfxuSceneEyeDepth(refr, sky); }
        // v and GetViewForwardDir() both point along the view (from camera into the scene)
        float rayPerDepth = 1 / max(dot(v, GetViewForwardDir()), .05);
        float path = (scene - depth) * rayPerDepth;
        if (!sky && path > 0 && path < _WaterClarity.z)
        {
            float through = exp(-path * _WaterClarity.x);
            float edge = saturate((_WaterClarity.z - path) / (_WaterClarity.z * .2));
            s = _WaterClarity.y * through * (1 - clearFres) * edge * edgeAlpha;
            below = SampleSceneColor(refr);
            // what lies deeper takes the water's own colour (its hue at full brightness); untextured refraction
            // sheets (e.g. Besaid's lagoon) have black bodyRaw and carry their colour in c.rgb
            float3 bodyPos = max(body, 0);
            float bodyPeak = max(bodyPos.r, max(bodyPos.g, bodyPos.b));
            float3 cPos = max(c.rgb, 0);
            float cPeak = max(cPos.r, max(cPos.g, cPos.b));
            float3 hue = bodyPeak > .02 ? saturate(bodyPos / bodyPeak)
                : cPeak > .02 ? saturate(cPos / cPeak) : 1;
            below *= lerp(1, lerp(hue, 1, through), _FfxuWaterClear.y);
        }
    }
    if (_FfxuWaterReflect.w > .5)
    {
        bool refView = _FfxuWaterReflect.w > 1.5;
        if (refView && mode > .5 && mode < 1.5) return float4(Rbase.xxx, a);
        return float4(refView ? R.xxx : s.xxx, 1);
    }

    // Clear applies to the water body under the surface reflection (so shallow water keeps its Fresnel reflection
    // rather than attenuating R by 1 - s); total weights R + (1 - R)*sIn + (1 - R)*(1 - sIn) = 1.
    // Keep the game's wave surface P intact under the reflection (rather than stripping it down to near-black body
    // on seas whose MaterialColour is near zero, such as Besaid cliff and Besaid lagoon).
    if (s > 0)
    {
        float sIn = saturate(s / max(1 - R, 1e-4));
        P = (1 - sIn) * P + sIn * below;
        a = 1 - (1 - sIn) * (1 - a);
    }
    if (Rbase > 0)
    {
        if (mode < .5)
        {
            P = R * mirror.rgb + (1 - R) * P;
            a = R + (1 - R) * a;
        }
        else if (mode < 1.5)
        {
            // lane B164: SrcAlpha/OneMinusSrcAlpha layers blend Rbase inside the layer while keeping alpha = a, so
            // overlapping inner/outer sea sheets conserve energy (sum = 1) with zero seam or halo at any alpha.
            P = Rbase * a * mirror.rgb + (1 - Rbase) * P;
        }
        else
        {
            P = R * mirror.rgb + (1 - R) * P;
        }
    }
    if (mode > 1.5) return float4(P, c.a);
    if (mode > .5) return float4(P / max(a, 1e-4), a);
    return float4(P, a);
}
#endif
