// Lane B548 (macalania-lake): Macalania's frozen lake, on the lake's own ice and snow (FFXU/Flora/LakeMap).
// Includes ClassicSurface.hlsl unchanged (Frag gives the game's colour) and adds, in world space, by what the texel is:
//  - deep ice on the dark blue lake ice: a broken network of fracture planes seen down into the ice (a thin bright line
//    at the top and a soft blue-green curtain hanging below it, where the refracted view ray meets the plane), a
//    network of smaller plates, frost feathering along the cracks, and a sky sheen at grazing angles;
//  - snow on the bright banks: a soft powder lift, broad gentle drifts (flatter on the walk floor), cool blue in the
//    shade and a fine soft sparkle (lane B559: no periodic ripples or noise-lattice grain);
//  - wind: powder streaming low over level ground in gusts (long thin wisps and finer threads moving downwind) and
//    climbing the windward snow faces (snow lifting off the drifts), and a light streaky haze far off.
// Everything fades with the room's fog, so fogged ground keeps the game's colour. Remastered look only.
#include "Assets/FFXU/Runtime/Shaders/ClassicSurface.hlsl"
#include "Assets/FFXU/Runtime/Look/Foliage/Foliage.hlsl"

// x: master (0 off .. 1), y: deep ice, z: wind, w: snow (each 1 for the default look, 0..2)
float4 _FloraLakeParams;
// per material (_FloraLakeMat, in ClassicSurface.hlsl's UnityPerMaterial for the SRP Batcher, lane B558): x 1 on the
// level lake ice (deep cracks), 0 on banks, mounds and walls; yzw unused (the crack network is one world-space field
// for the whole room, so it runs on across material and mesh seams)
// x: 1 draws the masks instead of the look (--flora-lake=masks: red ice, green snow, blue deep cracks); y: 1 when the
// room's walk-mesh floor field is uploaded (_FloraWalkField, shared with the moss); z: 1 draws the place view
// (--flora-lake=place: each deep-ice texel by its height above the floor, distance from it and tilt); w: 1 turns the
// lane B558 cost cuts off (--lake-cuts=off: the far long veil and the fine warp octaves drawn everywhere)
float4 _FloraLakeView;
// the room's walk-mesh floor field (FloraMoss uploads it): r distance to the floor, g the nearest floor's height
TEXTURE2D(_FloraWalkField); SAMPLER(sampler_FloraWalkField);
float4 _FloraWalkRect;

// Deep cracks lie in the lake's own level ice, at the height of the floor walked on or below it: ground above the nearest
// walk floor (a snow ridge across the lake, a mountain's faces, a raised bank, whose shaded faces paint the same dark blue as
// the ice) keeps the sheen, sparkle and wind but no cracks. And the further from the floor, the flatter the ice must lie: a
// frozen lake is level to a degree or two, a ridge's foot or a far drift is not, though both sit at the floor's height.
// World units (10 = 1 m): full cracks up to .5 m above the floor, none from 2 m; within 6 m of the floor ice tilted up to
// about 28 degrees (normal y .88) may crack, from 30 m only ice within about 10 degrees of level (.985). 1 when the room
// has no floor field.
#define LAKE_DEEP_ABOVE_FULL 5.0
#define LAKE_DEEP_ABOVE_NONE 20.0
#define LAKE_DEEP_FLAT_NEAR 60.0
#define LAKE_DEEP_FLAT_FAR 300.0
#define LAKE_DEEP_FLAT_NEAR_UP .88
#define LAKE_DEEP_FLAT_UP .985

// where a texel lies against the room's walk floor: x its height above the nearest floor, y its distance from the floor
// on the ground (world units); z 1 when the room's floor field is uploaded
float3 LakeFloorPlace(float3 world)
{
    if (_FloraLakeView.y < .5 || _FloraWalkRect.z <= 1 || _FloraWalkRect.w <= 1) return 0;
    float2 lo = _FloraWalkRect.xy, hi = _FloraWalkRect.xy + _FloraWalkRect.zw;
    float2 f = SAMPLE_TEXTURE2D_LOD(_FloraWalkField, sampler_FloraWalkField, saturate((world.xz - lo) / _FloraWalkRect.zw), 0).rg;
    // beyond the field's rectangle the distance keeps growing
    float away = f.r + length(max(0, max(lo - world.xz, world.xz - hi)));
    return float3(world.y - f.g, away, 1);
}

float LakeFloorFade(float3 world, float up)
{
    float3 place = LakeFloorPlace(world);
    if (place.z < .5) return 1;
    float height = 1 - smoothstep(LAKE_DEEP_ABOVE_FULL, LAKE_DEEP_ABOVE_NONE, place.x);
    float need = lerp(LAKE_DEEP_FLAT_NEAR_UP, LAKE_DEEP_FLAT_UP, smoothstep(LAKE_DEEP_FLAT_NEAR, LAKE_DEEP_FLAT_FAR, place.y));
    return height * smoothstep(need - .02, need + .005, up);
}

// world units (10 = 1 m): the fracture network's plates (about 8 m), the long cracks crossing it (about 19 m apart,
// on their own axes) and the small plates (about 2.6 m)
#define LAKE_CELL 80.0
#define LAKE_LONG 190.0
#define LAKE_PLATE 26.0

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

float2 LakeNoise2(float2 p)
{
    return float2(LakeNoise(p), LakeNoise(p + float2(31.7, 17.3)));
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

// Cracks wander, bend, kink and are jagged at hand scale, never grid-straight or smoothly curved: four octaves of
// value-noise warp (about 9 m wander, 3 m bends, 1 m kinks, 18 cm jags). The kinks stay small beside the bends so a
// crack seen close reads as a wandering line, not a zigzag. Lane B558: the two fine octaves fade out where a pixel
// (`px`, world units on the ground) is too big to show them (jags by .6, kinks by 4), and are skipped beyond.
float2 LakeWarp(float2 w, float px)
{
    px *= 1 - _FloraLakeView.w; // --lake-cuts=off: every octave at every distance
    w += (LakeNoise2(w * .011) - .5) * 40;
    w += (LakeNoise2(w * .032 + 1.7) - .5) * 15;
    float kinkK = 1 - smoothstep(2, 4, px);
    UNITY_BRANCH
    if (kinkK > 0)
    {
        w += (LakeNoise2(w * .09 + 7.1) - .5) * 2.0 * kinkK;
        float jagK = 1 - smoothstep(.25, .6, px);
        UNITY_BRANCH
        if (jagK > 0) w += (LakeNoise2(w * .55 + 3.3) - .5) * .5 * jagK;
    }
    return w;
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

// the game's own depth, as ClassicMap's depth pass: Frag makes the see-through cut and the texture's alpha cut of the
// lake's soft-edged sheets (the lake changes colour only)
float4 LakeDepthFrag(Varyings v) : SV_Target
{
    Frag(v);
    return 0;
}

float4 LakeFrag(Varyings v) : SV_Target
{
    float4 colour = Frag(v);
    float master = _FloraLakeParams.x;
    if (master <= .001) return colour;
    bool masks = _FloraLakeView.x > .5;

    // fog: far fogged ground keeps the game's colour
    float depth = -TransformWorldToView(v.world).z;
    float fogT = saturate((depth - _ffx_fog.x) / max(_ffx_fog.y - _ffx_fog.x, .01));
    float fogVis = 1.0 - min(pow(fogT, max(_ffx_fog.z, .001)), _ffx_fog.w) * _FogEffect;
    if (fogVis <= .02 && !masks) return colour;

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
    // the lake's ice is its dark, saturated blue; snow and the banks are the lighter, greyer lilac and white
    // (measured on Classic frames of maca00-04: ice luma .1-.3 at saturation .55-.9, snow luma .3-.8 under .55)
    float iceW = smoothstep(.50, .66, sat) * (1 - smoothstep(.30, .46, luma)) * cool;
    float snowW = smoothstep(.26, .42, luma) * (1 - smoothstep(.56, .70, sat)) * cool;

    float3 N = normalize(v.normal);
    // level ground (the lake, the drifts' tops); walls and steep banks 0. Every term below that needs a surface
    // direction uses the ice's up, never the mesh's facets, so flat-shaded banks keep one smooth tone.
    float level = smoothstep(.6, .95, N.y);
    // where deep cracks may go: this material's level lake ice, not far above the floor walked on
    float crackable = level * _FloraLakeMat.x;
    UNITY_BRANCH
    if (crackable * iceW > .001) crackable *= LakeFloorFade(v.world, N.y);
    UNITY_BRANCH
    if (_FloraLakeView.z > .5)
    {
        // --flora-lake=place: on the texels deep cracks may reach (this material's level ice), red the height above the
        // walk floor (0-5 m), green the distance from it (0-40 m), blue the tilt from level (0 flat, 1 at 37 degrees);
        // the rest grey, and yellow where the room has no floor field
        float3 m = luma * .3;
        if (level * _FloraLakeMat.x * iceW > .05)
        {
            float3 place = LakeFloorPlace(v.world);
            m = place.z < .5 ? float3(1, 1, 0) : float3(saturate(place.x / 50), saturate(place.y / 400), saturate((1 - N.y) / .2));
        }
        return float4(_ffx_linear_out > .5 ? SRGBToLinear(m) : m, colour.a);
    }
    UNITY_BRANCH
    if (masks)
    {
        // --flora-lake=masks: red the ice, green the snow, blue where deep cracks go (the census pictures)
        float3 m = saturate(float3(iceW, snowW, iceW * crackable) * .85 + luma * .15);
        return float4(_ffx_linear_out > .5 ? SRGBToLinear(m) : m, colour.a);
    }
    if (iceW + snowW <= .01) return colour;

#if FFX_PREMUL
    // review: the game's premultiplied sheets (src One, dst OneMinusSrcAlpha; ClassicMaterials sets FFX_PREMUL): Frag's
    // colour is premultiplied by its alpha. The lake works on the straight colour and premultiplies again at the end,
    // so its sheen, sparkle and wind never brighten a sheet's clear fringe (an unpremultiplied add there is drawn whole)
    float3 straight = colour.rgb / max(colour.a, 1e-4);
#else
    float3 straight = colour.rgb;
#endif
    float3 base = _ffx_linear_out > .5 ? LinearToSRGB(straight) : straight;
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
    float bright = saturate(luma * 1.5 + .2);                     // the room's light on this texel
    float3 sky = lerp(float3(.82, .87, .98), saturate(Curve(_ffx_fog_colour * _ffx_colour_scale)), .3);
    float fade = fogVis * master;
    float3 up = float3(0, 1, 0);
    float3 result = base;

    // ---- deep ice ------------------------------------------------------------------------------------------------
    float iceK = iceW * fade;
    float deepK = iceK * crackable;
    float deepS = _FloraLakeParams.y;
    UNITY_BRANCH
    if (deepK * deepS > .005)
    {
        float3 rd = refract(-V, up, 1 / 1.31);
        float down = max(-rd.y, .18);
        float2 wq = LakeWarp(xz, px);
        float farF = 1 - smoothstep(350, 1000, depth);   // far cracks thin to a faint trace
        float near = 1 - smoothstep(200, 480, depth);

        // the big fracture planes: a long, mostly joined network (plates of about 10 m), each crack a thin bright hairline
        // with a soft halo, and its plane's veil hanging under it, seen down through the ice
        LakeEdgeHit big = LakeEdge(wq / LAKE_CELL, .74);
        float runs = smoothstep(.12, .42, LakeNoise(xz * .009 + 5.1));
        float2 t = float2(-big.n.y, big.n.x);
        float alongBig = dot(wq, t);
        // brighter and fainter stretches along a crack (a crack never reads as a painted line)
        float vary = .5 + .5 * smoothstep(.2, .7, LakeNoise(float2(alongBig * .05, big.cell * 37)));
        float onBig = big.on * runs;
        float dBig = abs(big.s) * LAKE_CELL;
        float lineW = max(.12, px * .65);
        float core = (1 - smoothstep(lineW * .35, lineW, dBig)) * saturate(.12 / lineW * 1.6) * vary;
        float glow = exp(-dBig / (2.2 + px * 1.2)) * .24 * vary;
        float crack = onBig * (core + glow) * (.4 + .6 * farF);
        float curtain = onBig * LakeCurtain(big, rd, down, LAKE_CELL, 14, 5) * (1 - smoothstep(220, 650, depth));
        float folds = LakeNoise(float2(alongBig * .07, dBig * .2) + big.cell * 13);
        curtain *= .5 + .8 * folds;

        // the long cracks: a sparser network on its own turned axes, running across the plates for tens of metres (so
        // the big network never reads as one tiling), brighter, with a deeper curtain
        const float2x2 turn = float2x2(.8, -.6, .6, .8);
        float2 wl = mul(turn, wq) + 913.7;
        LakeEdgeHit lng = LakeEdge(wl / LAKE_LONG, .62);
        float2 tl = float2(-lng.n.y, lng.n.x);
        float dLong = abs(lng.s) * LAKE_LONG;
        float varyL = .55 + .45 * smoothstep(.15, .7, LakeNoise(float2(dot(wl, tl) * .03, lng.cell * 41)));
        float onLong = lng.on * smoothstep(.1, .35, LakeNoise(xz * .006 + 2.9));
        float lineL = max(.15, px * .7);
        crack += onLong * ((1 - smoothstep(lineL * .35, lineL, dLong)) * saturate(.15 / lineL * 1.6) * .8 + exp(-dLong / (3 + px * 1.2)) * .24)
            * varyL * (.45 + .55 * farF);
        // the long plane's veil, seen down through the ice (refraction: the ray meets it below and beside the line)
        // (lane B558: its fade reaches 0 at depth 700, so farther pixels skip it: the picture is the same)
        UNITY_BRANCH
        if ((depth < 700 && onLong > 0) || _FloraLakeView.w > .5)
        {
            LakeEdgeHit lngR = lng;
            lngR.n = mul(lng.n, turn); // back to world axes (the turn's transpose)
            curtain = max(curtain, onLong * LakeCurtain(lngR, rd, down, LAKE_LONG, 22, 8) * varyL * (1 - smoothstep(260, 700, depth)));
        }

        // the smaller plates: hairline cracks with a shallow plane, each plate a touch lighter or darker; and frost
        // feathering: fine slanted fronds growing off both lips of a big crack (a herringbone), short and thin
        float plate = 0, plateCurtain = 0, plateTone = 0, feather = 0;
        UNITY_BRANCH
        if (near > .01)
        {
            LakeEdgeHit small = LakeEdge(wq / LAKE_PLATE + 17.3, .55);
            float onSmall = small.on * smoothstep(.2, .55, LakeNoise(xz * .03 + 9.7));
            float dSmall = abs(small.s) * LAKE_PLATE;
            float hairW = max(.08, px * .55);
            plate = onSmall * (1 - smoothstep(hairW * .3, hairW, dSmall)) * saturate(.08 / hairW * 1.5) * near;
            plateCurtain = onSmall * LakeCurtain(small, rd, down, LAKE_PLATE, 5, 2) * near;
            plateTone = (small.cell - .5) * near;

            // frost grows in stretches along a crack, not along all of it
            float frosted = smoothstep(.5, .75, LakeNoise(float2(alongBig * .06, big.cell * 23 + 3.1)));
            float fp = (alongBig + dBig * 1.1) / .85;
            float fi = floor(fp);
            float fw = max(.04, px * .4);
            float fx = abs(frac(fp) - .5) * .7;
            float flen = (.25 + .75 * LakeHash21(float2(fi, big.cell * 17))) * 1.5;
            float taper = 1 - smoothstep(0, flen, dBig);   // each frond fades out from the crack
            float frond = (1 - smoothstep(fw * .4, fw, fx)) * saturate(.04 / fw * 1.4) * taper * taper;
            feather = onBig * frosted * frond * step(.35, LakeHash21(float2(fi + 3.7, big.cell * 5.3))) * near
                * (1 - smoothstep(.3, .8, px));
        }

        // deep mottling: soft light and dark under the surface, sliding with the view (reads as depth)
        float3 deepAt = v.world + rd * (30 / down);
        float mottle = LakeNoise(deepAt.xz * .012 + 2.3) - .5;

        float3 ice = base * (1 + mottle * .16 + plateTone * .07);
        // the planes' veil: a cold blue-green light hanging in the ice
        float3 veil = lerp(base * float3(1.0, 1.14, 1.12), float3(.6, .88, .9) * (.45 + .55 * bright), .55);
        ice = lerp(ice, veil, saturate((curtain * 1.05 + plateCurtain * .4) * deepS));
        float3 lineCol = lerp(sky, float3(.95, .98, 1), .6) * (.7 + .35 * bright);
        ice = lerp(ice, lineCol, saturate((crack + plate * .5 + feather * .3) * deepS) * .88);
        result = lerp(result, ice, deepK);
    }

    // ---- the ice's sky sheen: level ice, by the ice's up with a slow swell (never the mesh's facets) -----------------
    float sheenK = iceK * level;
    UNITY_BRANCH
    if (sheenK > .005)
    {
        float3 Nb = normalize(up + float3(sin(xz.x * .07 + sin(xz.y * .05) * 2), 0, sin(xz.y * .06 + sin(xz.x * .045) * 2)) * .025);
        float fres = pow(1 - saturate(dot(Nb, V)), 5);
        float spec = pow(saturate(dot(Nb, normalize(L + V))), 160) * sun * _FoliageLight.w;
        result += (sky * fres * .3 * bright + spec * .35 * sky) * sheenK * min(deepS, 1.5);
    }

    // ---- snow (lane B559): soft, bright powder. A powder lift that evens out the painted grey (darker texels lift
    // most), broad gentle drifts, cool blue in the shade and a fine soft sparkle, each relative to the painted colour.
    // B548's sastrugi (a pure sine ~.7 m apart) and its grain normal (finite differences of value noise, which show the
    // noise's square lattice) drew regular ridges across the snowy walk paths of every lake room; neither is kept. The
    // drifts are non-periodic (rotated value-noise octaves, metres across), and lie flatter on the floor walked on.
    float snowK = snowW * fade * _FloraLakeParams.w;
    float2 wdir = _FoliageWind.xy;
    UNITY_BRANCH
    if (snowK > .005)
    {
        float3 snow = result;
        float sl = dot(snow, float3(.299, .587, .114));
        // powder: lift toward a soft, cool white, more where the paint is darker (grey noise evens out), less in shade
        float litK = .55 + .45 * sun;
        float target = lerp(sl, .86 * (.75 + .25 * bright), .45) * litK + sl * (1 - litK);
        snow *= max(target, 1e-3) / max(sl, 1e-3);
        snow = lerp(snow, dot(snow, float3(.299, .587, .114)) * float3(.97, .99, 1.04), .25);
        // drifts: broad and gentle on level snow, rotated octaves (3-12 m) so no lattice or period shows; flatter on
        // the walk floor (the paths walked on are packed, not drifted)
        const float2x2 rot = float2x2(.8, -.6, .6, .8);
        float2 dq = mul(rot, xz);
        float drift = LakeNoise(dq * .009 + 4.7) * .6 + LakeNoise(mul(rot, dq) * .026 + 1.3) * .4 - .5;
        float3 walk = LakeFloorPlace(v.world);
        float onWalk = walk.z > .5 ? (1 - smoothstep(8, 30, walk.y)) * (1 - smoothstep(6, 20, abs(walk.x))) : 0;
        snow *= 1 + drift * .09 * level * (1 - .7 * onWalk);
        // the cold lift: snow in shade scatters blue (by the painted shade and the shadow map, never per facet)
        float shade = (1 - smoothstep(.32, .64, luma)) * .55 + (1 - sun) * .45;
        snow = lerp(snow, snow * float3(.9, .96, 1.08) + float3(.012, .026, .055), saturate(shade));
        // fine sparkle: a few small grains catch the light (one plane per surface, by its facing), soft and rare
        float fineK = 1 - smoothstep(.2, .6, px);
        UNITY_BRANCH
        if (fineK > .01)
        {
            float3 an = abs(N);
            bool onFlat = an.y >= max(an.x, an.z);
            float2 sp = onFlat ? v.world.xz : (an.x > an.z ? v.world.zy : v.world.xy);
            float grain = .55;
            float2 cg = mul(rot, sp) / grain, ci = floor(cg), cf = cg - ci;
            float2 h2 = LakeHash22(ci + 3.7);
            float rare = step(.94, LakeHash21(ci + 11.1));
            float dotMask = 1 - smoothstep(.05, .13, length(cf - (.2 + .6 * h2)));
            float3 facet = normalize(N + (float3(h2.x, frac(h2.y * 7.1), h2.y) - .5) * 1.5);
            float glint = pow(saturate(dot(facet, normalize(L + V))), 40) * rare * dotMask;
            glint *= (1 - smoothstep(grain * .22, grain * .55, px)) * sun * _FoliageLight.w * fineK;
            snow += glint * 1.1 * lerp(float3(1, 1, 1), float3(.88, .95, 1.08), h2.x);
        }
        result = lerp(result, snow, saturate(snowK));
    }

    // ---- wind: powder streaming low over level ground in gusts, lifting up the windward snow faces, a light streaky
    // haze far off. Long thin wisps and finer threads, all moving downwind together; soft and low (never a bar) -------
    float windK = (iceW + snowW * .7) * fade * _FloraLakeParams.z;
    UNITY_BRANCH
    if (windK > .005)
    {
        float2 side = float2(-wdir.y, wdir.x);
        float a = dot(xz, wdir) + v.world.y * .8, c = dot(xz, side);   // up a windward face, downwind climbs
        float t = _FoliageWind.w;
        float gust = FoliageGustValue(v.world);
        float onLevel = smoothstep(.9, .985, N.y);                     // streams lie on level ground only
        float2 nh = N.xz / max(length(N.xz), 1e-3);
        float slope = 1 - N.y;
        float windward = smoothstep(0, .6, -dot(nh, wdir)) * smoothstep(.12, .4, slope) * (1 - smoothstep(.8, .97, slope));
        float where = max(onLevel, windward * snowW * 1.4);
        float near = 1 - smoothstep(380, 900, depth);
        UNITY_BRANCH
        if (where * near > .01)
        {
            // the streams meander gently across the wind
            float cm = c + sin(a * .011 + sin(c * .007) * 2.1) * 14 + sin(a * .037 - t * (192 * FOLIAGE_W)) * 2.5;
            // where powder is moving: broad bands drifting downwind (16 cells of 90 units, 12 periods a clock)
            float band = smoothstep(.3, .78, LakeNoiseX(float2(a / 90 - t * (12.0 * 16.0 / 1024.0), cm / 70), 16));
            float move = band * smoothstep(.15, .7, gust);
            // wisps 4 m by 15 cm and threads 1.8 m by 6 cm, both at about 6 m/s (64 cells repeat; 24 and 53 periods
            // a clock)
            float w1 = LakeNoiseX(float2(a / 40 - t * (24.0 * 64.0 / 1024.0), cm / 1.5), 64);
            float w2 = LakeNoiseX(float2(a / 18 - t * (53.0 * 64.0 / 1024.0) + 7.3, cm / .6 + 31.1), 64);
            float wispOk = 1 - smoothstep(.35, 1.1, px);
            float threadOk = 1 - smoothstep(.15, .45, px);
            float wisp = smoothstep(.58, .92, w1) * (.55 + .45 * smoothstep(.3, .8, w2)) * wispOk;
            float thread = smoothstep(.72, .95, w2) * threadOk;
            // far off the wisps average to a faint moving sheen
            float powder = wisp * .7 + thread * .35 + (1 - wispOk) * .1;
            float3 snowCol = lerp(sky, float3(1, 1, 1), .6) * (.7 + .3 * bright);
            result = lerp(result, snowCol, saturate(powder * move * near * where * windK * .34));
        }

        // far off: blowing snow as a thin streaky haze, drifting downwind (16 cells of 160 units, 4 periods a clock);
        // streaks on the ground, an even veil on walls
        float hz = LakeNoiseX(float2(a / 160 - t * (4.0 * 16.0 / 1024.0), c / 55), 16);
        float haze = smoothstep(140, 700, depth) * lerp(.55, smoothstep(.25, .85, hz), level) * (.55 + .45 * gust);
        result = lerp(result, sky, saturate(haze * .18 * windK));
    }

    result = saturate(result);
    float3 rgb = _ffx_linear_out > .5 ? SRGBToLinear(result) : result;
#if FFX_PREMUL
    rgb *= colour.a;
#endif
    return float4(rgb, colour.a);
}
