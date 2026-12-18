// Lane B548 (macalania-lake): Macalania's frozen lake, on the lake's own ice and snow (FFXU/Flora/LakeMap).
// Includes ClassicSurface.hlsl unchanged (Frag gives the game's colour) and adds, in world space, by what the texel is:
//  - deep ice on the dark blue lake ice: a broken network of fracture planes seen down into the ice (a thin bright line
//    at the top and a soft blue-green curtain hanging below it, where the refracted view ray meets the plane), a
//    network of smaller plates, frost feathering along the cracks, and a sky sheen at grazing angles;
//  - snow on the bright banks: fine sparkle, a cold lift in the shade, wind ripples across the wind;
//  - wind: thin snow snaking low over the ground along the room's wind in gusts, and a light streaky haze far off.
// Everything fades with the room's fog, so fogged ground keeps the game's colour. Remastered look only.
#include "Assets/FFXU/Runtime/Shaders/ClassicSurface.hlsl"
#include "Assets/FFXU/Runtime/Look/Foliage/Foliage.hlsl"

// x: master (0 off .. 1), y: deep ice, z: wind, w: snow (each 1 for the default look, 0..2)
float4 _FloraLakeParams;
// per material: x 1 on the level lake ice (deep cracks), 0 on banks, mounds and walls; yzw unused (the crack
// network is one world-space field for the whole room, so it runs on across material and mesh seams)
float4 _FloraLakeMat;

// world units (10 = 1 m)
#define LAKE_CELL 115.0
#define LAKE_PLATE 30.0

float LakeHash21(float2 p)
{
    float3 p3 = frac(p.xyx * .1031);
    p3 += dot(p3, p3.yzx + 33.33);
    return frac((p3.x + p3.y) * p3.z);
}

float2 LakeHash22(float2 p)
{
    float3 p3 = frac(p.xyx * float3(.1031, .1030, .0973));
    p3 += dot(p3, p3.yzx + 33.33);
    return frac((p3.xx + p3.yz) * p3.zy);
}

float LakeNoise(float2 p)
{
    float2 i = floor(p), f = p - i;
    f = f * f * (3 - 2 * f);
    float a = LakeHash21(i), b = LakeHash21(i + float2(1, 0));
    float c = LakeHash21(i + float2(0, 1)), d = LakeHash21(i + float2(1, 1));
    return lerp(lerp(a, b, f.x), lerp(c, d, f.x), f.y);
}

// Value noise repeating every `period` cells in x: patterns moving along x wrap with the 1024 s wind clock.
float LakeNoiseX(float2 p, float period)
{
    float2 i = floor(p), f = p - i;
    f = f * f * (3 - 2 * f);
    float i0 = i.x - period * floor(i.x / period);
    float i1 = i0 + 1;
    i1 -= period * step(period, i1);
    float a = LakeHash21(float2(i0, i.y)), b = LakeHash21(float2(i1, i.y));
    float c = LakeHash21(float2(i0, i.y + 1)), d = LakeHash21(float2(i1, i.y + 1));
    return lerp(lerp(a, b, f.x), lerp(c, d, f.x), f.y);
}

struct LakeEdgeHit
{
    float s;      // signed distance to the nearest edge (cells), negative on this cell's side
    float on;     // 1 where that edge is a crack (the rest leave plates joined: the network is broken)
    float2 n;     // the edge's normal (from this cell's point to the neighbour's)
    float cell;   // this cell's seed
};

// The nearest edge of a jittered cell grid: the bisector between the two nearest points.
LakeEdgeHit LakeEdge(float2 q, float keep)
{
    float2 i = floor(q), f = q - i;
    float f1 = 8, f2 = 8;
    float2 a = 0, b = 0, ca = 0, cb = 0;
    [unroll] for (int y = -1; y <= 1; y++)
    {
        [unroll] for (int x = -1; x <= 1; x++)
        {
            float2 g = float2(x, y);
            float2 o = g + .5 + (LakeHash22(i + g) - .5) * .92;
            float2 d = o - f;
            float dd = dot(d, d);
            bool first = dd < f1;
            bool second = !first && dd < f2;
            f2 = first ? f1 : (second ? dd : f2);
            b = first ? a : (second ? o : b);
            cb = first ? ca : (second ? i + g : cb);
            f1 = first ? dd : f1;
            a = first ? o : a;
            ca = first ? i + g : ca;
        }
    }
    LakeEdgeHit h;
    float2 n = b - a;
    n *= rsqrt(max(dot(n, n), 1e-6));
    h.s = dot(f - (a + b) * .5, n);
    h.n = n;
    float id = LakeHash21((ca + cb) * 1.37 + abs(ca - cb) * 7.11);
    h.on = smoothstep(1 - keep - .05, 1 - keep + .05, id);
    h.cell = LakeHash21(ca * .73 + 4.1);
    return h;
}

// Cracks wander and are jagged at foot scale, not grid-straight.
float2 LakeWarp(float2 w)
{
    float2 s = float2(sin(w.y * .021 + sin(w.x * .013) * 1.7), sin(w.x * .019 + sin(w.y * .017) * 1.9)) * 17;
    s += float2(sin(w.y * .23 + w.x * .07), sin(w.x * .21 - w.y * .05)) * 1.4;
    return w + s;
}

// A fracture plane seen through the ice: where the refracted view ray (`rd`, per world unit along the ray; `down`
// its depth per unit) meets the vertical plane under the edge. Returns the plane's light (0 none) for the edge `h`
// found at the surface, whose cells are `cell` world units, and the plane reaching `deepest` units down.
float LakeCurtain(LakeEdgeHit h, float3 rd, float down, float cell, float deepest, float falloff)
{
    float rate = dot(rd.xz, h.n) / cell;   // cells of approach per unit along the ray
    if (rate <= 1e-4 || h.s >= 0) return 0;
    float along = -h.s / rate;             // units along the ray to the plane
    float z = along * down;                // how deep it meets it
    return exp(-z / falloff) * (1 - smoothstep(deepest * .55, deepest, z));
}

Varyings LakeVert(Attributes i)
{
    return Vert(i);
}

float4 LakeDepthFrag(Varyings v) : SV_Target
{
    SeeThroughClip(v.world, v.normal, v.clip);
    return 0;
}

float4 LakeFrag(Varyings v) : SV_Target
{
    float4 colour = Frag(v);
    float master = _FloraLakeParams.x;
    if (master <= .001) return colour;

    // fog: far fogged ground keeps the game's colour
    float depth = -TransformWorldToView(v.world).z;
    float fogT = saturate((depth - _ffx_fog.x) / max(_ffx_fog.y - _ffx_fog.x, .01));
    float fogVis = 1.0 - min(pow(fogT, max(_ffx_fog.z, .001)), _ffx_fog.w) * _FogEffect;
    if (fogVis <= .02) return colour;

    // what the texel is, from the game's own colour (texture, material colour and baked light; no shadow, no fog)
    float2 uv = v.uv.xy;
#if FFX_UV_ANIM
    uv += Scroll(_Scroll.xy);
#endif
    float3 lit = saturate(Curve(SAMPLE_TEXTURE2D(_Tex, sampler_Tex, uv).rgb * v.colour.rgb * _MaterialColour.rgb * _ffx_colour_scale));
    float cMax = max(lit.r, max(lit.g, lit.b)), cMin = min(lit.r, min(lit.g, lit.b));
    float sat = (cMax - cMin) / max(cMax, 1e-3);
    float luma = dot(lit, float3(.299, .587, .114));
    float cool = smoothstep(-.02, .06, lit.b - lit.r); // blue and lilac only: never soil, roots or wood
    float iceW = smoothstep(.26, .44, sat) * (1 - smoothstep(.50, .70, luma)) * cool;
    float snowW = smoothstep(.46, .66, luma) * (1 - smoothstep(.44, .64, sat)) * cool;
    if (iceW + snowW <= .01) return colour;

    float3 base = _ffx_linear_out > .5 ? LinearToSRGB(colour.rgb) : colour.rgb;
    float3 N = normalize(v.normal);
    float3 cam = GetCameraPositionWS();
    float3 V = normalize(cam - v.world);
    float3 L = normalize(_FoliageLight.xyz);
    float sun = 1;
#if FFXU_SHADOWS
    if (_FfxuShadow.y > .5 && dot(_FfxuShadowToLight.xyz, _FfxuShadowToLight.xyz) > .1) L = normalize(_FfxuShadowToLight.xyz);
    sun = FfxuSunVisible(v.world);
#endif
    float2 xz = v.world.xz;
    float px = max(length(ddx(v.world)), length(ddy(v.world))); // the pixel's size on the ground (world units)
    float level = smoothstep(.55, .85, N.y);
    float bright = saturate(luma * 1.5 + .2);                     // the room's light on this texel
    float3 sky = lerp(float3(.82, .87, .98), saturate(Curve(_ffx_fog_colour * _ffx_colour_scale)), .3);
    float fade = fogVis * master;
    float3 result = base;

    // ---- deep ice ------------------------------------------------------------------------------------------------
    float iceK = iceW * fade;
    float deepK = iceK * level * _FloraLakeMat.x;
    float deepS = _FloraLakeParams.y;
    UNITY_BRANCH
    if (deepK * deepS > .005)
    {
        float3 rd = refract(-V, N, 1 / 1.31);
        float down = max(-dot(rd, N), .18);
        float2 wq = LakeWarp(xz);

        // the big fracture planes: a thin bright line on top, the plane seen below it
        LakeEdgeHit big = LakeEdge(wq / LAKE_CELL, .62);
        float runs = smoothstep(.30, .58, LakeNoise(xz * .0095 + 5.1));
        float onBig = big.on * runs;
        float dBig = abs(big.s) * LAKE_CELL;
        float lineW = max(.45, px * 1.1);
        float crack = onBig * (1 - smoothstep(lineW * .3, lineW, dBig)) * saturate(.45 / lineW * 1.6);
        float curtain = onBig * LakeCurtain(big, rd, down, LAKE_CELL, 38, 15);
        // the curtain's folds: brighter and darker sheets down the plane
        float folds = LakeNoise(float2(dot(wq, float2(-big.n.y, big.n.x)) * .045, dBig * .06) + big.cell * 13);
        curtain *= .55 + .9 * folds;

        // the smaller plates: hairline cracks with a shallow plane, each plate a touch lighter or darker
        float near = 1 - smoothstep(180, 420, depth);
        float plate = 0, plateCurtain = 0, plateTone = 0, feather = 0;
        UNITY_BRANCH
        if (near > .01)
        {
            LakeEdgeHit small = LakeEdge(wq / LAKE_PLATE + 17.3, .42);
            float onSmall = small.on * smoothstep(.25, .6, LakeNoise(xz * .03 + 9.7));
            float dSmall = abs(small.s) * LAKE_PLATE;
            float hairW = max(.28, px * 1.1);
            plate = onSmall * (1 - smoothstep(hairW * .3, hairW, dSmall)) * saturate(.28 / hairW * 1.6) * near;
            plateCurtain = onSmall * LakeCurtain(small, rd, down, LAKE_PLATE, 9, 4) * near;
            plateTone = (small.cell - .5) * near;

            // frost feathering along the big cracks: short fronds across the crack
            float2 t = float2(-big.n.y, big.n.x);
            float fr = LakeNoise(float2(dot(wq, t) * .6, dBig * .11 + big.cell * 31));
            float featherW = 6.5;
            float closeTo = 1 - smoothstep(.0, featherW, dBig);
            feather = onBig * smoothstep(.48, .78, fr) * closeTo * closeTo * near * (1 - smoothstep(.7, 1.6, px));
        }

        // deep mottling: soft light and dark under the surface, sliding with the view (reads as depth)
        float3 deepAt = v.world + rd * (34 / down);
        float mottle = LakeNoise(deepAt.xz * .011 + 2.3) - .5;

        float3 ice = base * (1 + mottle * .16 + plateTone * .07);
        float3 teal = float3(.60, .94, .96);
        float3 curtainCol = ice * float3(.86, 1.12, 1.12) + teal * (.16 + .2 * bright);
        ice = lerp(ice, curtainCol, saturate((curtain * .8 + plateCurtain * .35) * deepS));
        float3 lineCol = lerp(sky, float3(1, 1, 1), .45) * (.6 + .4 * bright);
        ice = lerp(ice, lineCol, saturate((crack * .92 + plate * .45) * deepS));
        ice = lerp(ice, lineCol, saturate(feather * .5 * deepS));
        result = lerp(result, ice, deepK);
    }

    // ---- the ice's sky sheen (every ice texel, level or not) ---------------------------------------------------------
    UNITY_BRANCH
    if (iceK > .005)
    {
        float3 Nb = normalize(N + float3(sin(xz.x * .07 + sin(xz.y * .05) * 2), 0, sin(xz.y * .06 + sin(xz.x * .045) * 2)) * .03);
        float fres = pow(1 - saturate(dot(Nb, V)), 4);
        float spec = pow(saturate(dot(Nb, normalize(L + V))), 140) * sun * _FoliageLight.w;
        result += (sky * fres * .34 * bright + spec * .55 * sky) * iceK * saturate(_FloraLakeParams.y);
    }

    // ---- snow ------------------------------------------------------------------------------------------------------
    float snowK = snowW * fade * _FloraLakeParams.w;
    float2 wdir = _FoliageWind.xy;
    UNITY_BRANCH
    if (snowK > .005)
    {
        float3 snow = result;
        // wind ripples (sastrugi): crests across the wind, a relative light so the painted brightness stays
        float along = dot(xz, wdir);
        float phase = along * 1.7 + LakeNoise(xz * .05) * 7;
        float amp = .32 * smoothstep(.3, .75, LakeNoise(xz * .021 + 3.3)) * (1 - smoothstep(.5, 1.2, px));
        float3 Nr = normalize(N - float3(wdir.x, 0, wdir.y) * cos(phase) * amp);
        float ndl = max(dot(N, L), .15);
        float ratio = clamp(max(dot(Nr, L), .02) / ndl, .78, 1.22);
        snow *= lerp(1, ratio, .5 + .5 * sun);
        // the cold lift: snow in shade or turned from the light scatters blue
        float away = 1 - saturate(dot(N, L) * sun);
        snow += float3(.020, .034, .062) * away * (.6 + .4 * bright);
        // fine sparkle: a few grains catch the light (one plane per surface, by its facing)
        float3 an = abs(N);
        float2 sp = an.y >= max(an.x, an.z) ? v.world.xz : (an.x > an.z ? v.world.zy : v.world.xy);
        float grain = .85;
        float2 cg = sp / grain, ci = floor(cg), cf = cg - ci;
        float2 h2 = LakeHash22(ci + 3.7);
        float rare = step(.92, LakeHash21(ci + 11.1));
        float dotMask = 1 - smoothstep(.09, .2, length(cf - (.2 + .6 * h2)));
        float3 facet = normalize(N + (float3(h2.x, frac(h2.y * 7.1), h2.y) - .5) * 1.5);
        float glint = pow(saturate(dot(facet, normalize(L + V))), 48) * rare * dotMask;
        glint *= (1 - smoothstep(grain * .22, grain * .55, px)) * sun * _FoliageLight.w;
        snow += glint * 1.6 * lerp(float3(1, 1, 1), float3(.85, .95, 1.1), h2.x);
        result = lerp(result, snow, saturate(snowK));
    }

    // ---- wind: snow snaking low over the ground in gusts, a light streaky haze far off -----------------------------
    float windK = (iceW + snowW * .55) * fade * _FloraLakeParams.z * (.35 + .65 * level);
    UNITY_BRANCH
    if (windK > .005)
    {
        float2 side = float2(-wdir.y, wdir.x);
        float a = dot(xz, wdir), c = dot(xz, side);
        float t = _FoliageWind.w;
        float gust = FoliageGustValue(v.world);
        // meandering lanes across the wind; each lane runs in segments downwind (64 cells of 22 units repeat, and
        // the clock's 1024 s moves 24 of those periods, so the wrap is seamless)
        float cm = c + sin(a * .017 + sin(c * .009) * 2.3) * 10 + sin(a * .043 - t * (192 * FOLIAGE_W)) * 3;
        float laneSize = 12;
        float lane = cm / laneSize;
        float li = floor(lane);
        float lf = frac(lane) - .5;
        float lh = LakeHash21(float2(li, 7.3)), lw = LakeHash21(float2(li, 19.1));
        float halfW = lerp(.45, 1.5, lw);
        float halfE = max(halfW, px * .9);
        float ribbon = (1 - smoothstep(halfE * .3, halfE, abs(lf - (lh - .5) * .5) * laneSize)) * (halfW / halfE);
        float sx = a / 22 - t * (24.0 * 64.0 / 1024.0) + lh * 64;
        float seg = smoothstep(.5, .82, LakeNoiseX(float2(sx, li * 3.1), 64));
        float snake = ribbon * seg * smoothstep(.22, .72, gust);
        // a soft trail of dust beside and behind each snake
        float dust = (1 - smoothstep(0, laneSize * .35, abs(lf - (lh - .5) * .5) * laneSize)) * seg * smoothstep(.3, .85, gust);
        float near = 1 - smoothstep(380, 900, depth);
        float3 snowCol = lerp(sky, float3(1, 1, 1), .55) * (.62 + .38 * bright);
        result = lerp(result, snowCol, saturate((snake * .6 + dust * .1) * near * windK));

        // far off: blowing snow as a thin streaky haze, drifting downwind (16 cells of 160 units, 4 periods a clock)
        float hz = LakeNoiseX(float2(a / 160 - t * (4.0 * 16.0 / 1024.0), c / 55), 16);
        float haze = smoothstep(140, 700, depth) * smoothstep(.25, .85, hz) * (.55 + .45 * gust);
        result = lerp(result, sky, saturate(haze * .2 * windK));
    }

    result = saturate(result);
    return float4(_ffx_linear_out > .5 ? SRGBToLinear(result) : result, colour.a);
}
