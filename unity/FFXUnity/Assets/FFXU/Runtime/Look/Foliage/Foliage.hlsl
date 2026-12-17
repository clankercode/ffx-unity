// FFXU's foliage look (lane R6): wind, an underwater current and leaf shading for the game's own plants, and for
// the generated grass. Nothing here comes from the game's files: every motion is computed.
//
//   #include "Assets/FFXU/Runtime/Look/Foliage/Foliage.hlsl"
//   world += FoliageMotion(world, weight, seed, amplitude);     // in the vertex function, in world space
//   rgb = FoliageShade(rgb, world, normal, weight, seed, kind, translucency, variation);
//
// FoliageRuntime sets the globals once a frame. The clock is the game's (it stops with the game and runs faster
// at x2), drawn between updates, so the motion is smooth at any game speed and frame rate. Every angular speed is
// a whole multiple of 2 pi / 1024 s and the clock wraps every 1024 s, so the wrap is seamless.
#ifndef FFXU_FOLIAGE_INCLUDED
#define FFXU_FOLIAGE_INCLUDED

// xy: the wind's direction over the ground (world xz, unit), z: its strength (0 calm .. 1 a stiff breeze),
// w: the clock (seconds, wrapped at 1024)
float4 _FoliageWind;
// lane R12 (still air): x flutter suppression (0 full flutter .. 1 no flutter), y gust suppression (0 full gusts .. 1 calm drift)
float4 _FoliageWindCalm;
// x: the room's water surface height (world), y: 1 when the room has water, z: the current's strength, w: unused
float4 _FoliageWater;
// the water surface's extent over the ground: x, z min, then x, z max (world)
float4 _FoliageWaterArea;
// xyz: towards the main light (world, unit), w: the room's light level for translucency (0..1)
float4 _FoliageLight;

#define FOLIAGE_W (6.28318530718 / 1024.0)

float FoliageHash(float n)
{
    float p = frac(n * .1031);
    p *= p + 33.33;
    p *= p + p;
    return frac(p);
}

// Domain-separated per-attribute hash (lane B394): produces independent [0, 1) values for yaw, height, tint and
// sway phase from one per-instance seed without sin() precision drift or cross-channel correlation.
float FoliageHash2(float seed, float channel)
{
    float3 p = frac(float3(
        seed * 127.1 + channel * 311.7,
        seed * 269.5 + channel * 183.3,
        seed * 419.2 + channel * 371.9) * float3(.1031, .1030, .0973));
    p += dot(p, p.yzx + 33.33);
    return frac((p.x + p.y) * p.z);
}

#include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Random.hlsl"

// Lane B531 (supersedes the B295 view-share shrink): a piece never scales down as the camera approaches — on the
// lake the crystals visibly melted away as the Free camera neared, which reads as a bug, not a fade. The path and
// the lens are kept clear by placement (the bake thins pieces near the walk path and the room's camera path), and
// for Free/Third cameras that go anywhere a piece only dithers out (screen-door, no size change) when it would
// cross the near plane. `size` is the piece's own extent in world units; `far - size` is the depth of its nearest
// point and _ProjectionParams.y is the drawing camera's near plane, so the fade runs over about three near-plane
// depths — a few frames at walking speed, never a shrink. Returns 1 (fully kept) everywhere beyond that band.
float _FloraViewFadeOff; // 1 turns the near dither off (dev --flora-legacy-b295, before/after checks)
float FloraNearKeep(float3 position, float size)
{
    float far = length(position - GetCameraPositionWS());
    float near = max(_ProjectionParams.y, 1e-3);
    float depth = max(far - size, 0.0);
    float keep = saturate((depth - near * 1.4) / (near * 3.0));
    return max(keep, saturate(_FloraViewFadeOff));
}
// Screen-door cut for the near band: keeps a `keep` share of the piece's fragments (interleaved gradient noise on
// the pixel position), discarding the rest. No size change at any distance. `clipPos` is the SV_POSITION varying.
void FloraNearDitherClip(float keep, float4 clipPos)
{
    if (keep < .999)
        clip(keep - InterleavedGradientNoise(clipPos.xy, 0));
}

// Travelling gust wave (0 calm trough .. 1 gust crest) rolling visibly across a field along _FoliageWind.xy.
float FoliageGustValue(float3 world)
{
    float t = _FoliageWind.w;
    float2 dir = _FoliageWind.xy;
    float2 side = float2(-dir.y, dir.x);
    float along = dot(world.xz, dir);
    float across = dot(world.xz, side);
    float warp = sin(across * .018 + t * (64 * FOLIAGE_W)) * 1.4;
    // primary gust (~22 m wavelength) + faster ripple (~9 m wavelength)
    float g1 = sin(along * .028 + warp - t * (320 * FOLIAGE_W)) * .5 + .5;
    float g2 = sin(along * .068 - warp * .5 - t * (512 * FOLIAGE_W) + 1.3) * .5 + .5;
    return g1 * g1 * .72 + g2 * g2 * .28;
}

// The wind's push on a point, matched to the plant's size via stiffness (0 small grass .. 1 tall tree).
// Small plants flutter briskly and roll with travelling gusts; tall trees sway slowly and calmly at the crown.
// All angular speeds are exact integer multiples of FOLIAGE_W so the 1024 s clock wrap is seamless.
float3 FoliageWindOffsetEx(float3 world, float weight, float seed, float amplitude, float stiffness)
{
    float t = _FoliageWind.w;
    float2 dir = _FoliageWind.xy;
    float2 side = float2(-dir.y, dir.x);
    float along = dot(world.xz, dir);
    float strength = _FoliageWind.z;
    float stiff = smoothstep(.05, .88, saturate(stiffness));

    // fast grass/herb gust + brisk per-tuft flutter (suppressed in sheltered still-air canopies)
    float flutterKeep = saturate(1.0 - _FoliageWindCalm.x);
    float gustKeep = saturate(1.0 - _FoliageWindCalm.y);
    float gust = lerp(.22, FoliageGustValue(world), gustKeep);
    // lane B394: derive independent hashed phases per blade/plant (decorrelated from yaw and free of linear world ramps)
    float phFlut1 = FoliageHash2(seed, 11.0) * 6.2831853;
    float phFlut2 = FoliageHash2(seed, 17.0) * 6.2831853;
    float phSlow1 = FoliageHash2(seed, 23.0) * 6.2831853;
    float phSlow2 = FoliageHash2(seed, 29.0) * 6.2831853;
    float fastFlutter = sin(t * (1120 * FOLIAGE_W) + phFlut1) * .62 + sin(t * (1840 * FOLIAGE_W) + phFlut2) * .30;
    float slowWave = sin(along * .009 - t * (144 * FOLIAGE_W) + phSlow1 * .5) * .5 + .5;
    float slowSway = sin(t * (144 * FOLIAGE_W) + phSlow1) * .72 + sin(t * (232 * FOLIAGE_W) + phSlow2) * .28;

    float grassBend = (.18 + gust * 1.15) * strength;
    float grassFlut = fastFlutter * (.30 + gust * .95) * strength * flutterKeep;
    float grassStillDrift = slowSway * .35 * strength * (1.0 - flutterKeep);
    float2 grassXZ = dir * (grassBend + grassFlut * .38 + grassStillDrift * .55) + side * (grassFlut * .32 + grassStillDrift * .45);

    // slow stately tree/palm sway (period ~7 s, tiny leaf-edge rustle, muted lean)
    float treeBend = (.10 + slowWave * .38) * strength;
    float treeSway = slowSway * (.40 + slowWave * .35) * strength;
    float leafRustle = fastFlutter * .09 * strength * flutterKeep;
    float2 treeXZ = dir * (treeBend + treeSway * .55 + leafRustle) + side * (treeSway * .42 + leafRustle * .6);

    float3 offset;
    offset.xz = lerp(grassXZ, treeXZ, stiff);
    float bendMag = lerp(grassBend, treeBend, stiff);
    offset.y = -bendMag * bendMag * lerp(.28, .08, stiff);
    return offset * (weight * amplitude);
}

float3 FoliageWindOffset(float3 world, float weight, float seed, float amplitude)
{
    return FoliageWindOffsetEx(world, weight, seed, amplitude, 0);
}

// Under water: a slow, wide sway with the swell, no gusts.
float3 FoliageCurrentOffset(float3 world, float weight, float seed, float amplitude)
{
    float t = _FoliageWind.w;
    // lane B394: coherent warped macro current surge with gentle per-blade phase lag (never lockstep or linear
    // diagonal phase ramps) plus independent secondary drift/ripple so beds flow together as a field.
    float hX = FoliageHash2(seed, 31.0);
    float hZ = FoliageHash2(seed, 37.0);
    float hR = FoliageHash2(seed, 43.0);
    float warpX = sin(world.z * .013 + cos(world.x * .007) * 1.1) * 1.15;
    float warpZ = cos(world.x * .011 + sin(world.z * .008) * 1.1) * 1.15;
    float fieldX = world.x * .007 + warpX;
    float fieldZ = world.z * .006 + warpZ;
    float2 fieldSwell = float2(
        sin(t * (150 * FOLIAGE_W) + fieldX + (hX - .5) * 1.25),
        sin(t * (113 * FOLIAGE_W) + fieldZ + (hZ - .5) * 1.25));
    float phInd = hR * 6.2831853;
    float2 indSwell = float2(
        sin(t * (197 * FOLIAGE_W) + phInd),
        sin(t * (163 * FOLIAGE_W) + phInd * 1.7 + 1.1));
    float2 swell = fieldSwell * .76 + indSwell * .28;
    float ripple = sin(t * (530 * FOLIAGE_W) + phInd * 2.3) * .18;
    float3 offset = float3(swell.x + ripple, ripple * .5, swell.y);
    return offset * (weight * amplitude * 1.8 * _FoliageWater.z);
}

// How far under the room's water a point is, 0 above (or beside it) .. 1 from a little under it.
float FoliageUnderwater(float3 world)
{
    // under the surface and within its extent: a pond above a village floor leaves the village's plants in the wind
    float2 inside = step(_FoliageWaterArea.xy, world.xz) * step(world.xz, _FoliageWaterArea.zw);
    return _FoliageWater.y > .5 ? saturate((_FoliageWater.x - world.y) * .5) * inside.x * inside.y : 0;
}

float3 FoliageMotion(float3 world, float weight, float seed, float amplitude)
{
    float under = FoliageUnderwater(world);
    float3 air = FoliageWindOffsetEx(world, weight, seed, amplitude, 0);
    float3 water = FoliageCurrentOffset(world, weight, seed, amplitude);
    return lerp(air, water, under);
}

float3 FoliageMotionScaled(float3 world, float weight, float seed, float amplitude, float stiffness, float windScale, float currentScale)
{
    float under = FoliageUnderwater(world);
    float3 air = FoliageWindOffsetEx(world, weight, seed, amplitude, stiffness) * windScale;
    float3 water = FoliageCurrentOffset(world, weight, seed, amplitude) * currentScale;
    return lerp(air, water, under);
}

// The game's plants are lit by their vertex colours (the light is painted in). The look adds what a painted light
// cannot: light through the leaves (thin-leaf subsurface wrap + backlit sun glow + sky-lit tips), a darker base
// where blades and bush cores crowd, and variety from plant to plant so a field of copies reads as many plants.
// kind: 1 leaf, 2 grass, 3 frond, 5 sea plant; translucency 0..1; variation 0..1.
float3 FoliageShade(float3 rgb, float3 world, float3 normal, float weight, float seed, float kind, float translucency, float variation)
{
    float h = FoliageHash2(seed, 53.0);
    float h2 = FoliageHash2(seed, 59.0);
    // variety: brightness and a shift between a yellower and a bluer green
    float3 tint = float3(1 + (h2 - .5) * .16, 1, 1 - (h2 - .5) * .22) * (1 + (h - .5) * .22);
    rgb *= lerp(float3(1, 1, 1), tint, variation);
    // the crowded base of grass and inner core of bushes is darker (gated by variation so off/isolated checks stay clean)
    float baseDark = (kind > 1.5 && kind < 2.5) ? lerp(.70, 1, saturate(weight * 1.6)) : lerp(.84, 1, saturate(weight * 2.2));
    rgb *= lerp(1, baseDark, variation);
    // light through the leaf: thin-leaf wrap scatter + backlit sun transmission + upper tip glow
    float3 eye = normalize(world - GetCameraPositionWS());
    float3 n = normalize(normal);
    float viewLight = dot(eye, _FoliageLight.xyz);
    float backCone = pow(saturate(viewLight), 3.0);
    float wrapScatter = pow(saturate(viewLight * .55 + .45), 2.0) * .45;
    float skyLift = saturate(n.y * .45 + .55) * saturate(.25 + weight * .9) * .30;
    float edge = 1 - abs(dot(n, -eye));
    float under = FoliageUnderwater(world);
    float glow = translucency * _FoliageLight.w * ((backCone * 1.35 + wrapScatter) * (.55 + .45 * edge) + skyLift) * saturate(.35 + weight);
    float luma = dot(rgb, float3(.299, .587, .114));
    float3 saturated = max(rgb + (rgb - luma) * .65, 0);
    float3 scatterTint = lerp(float3(1.12, 1.08, .72), float3(.68, 1.08, 1.15), under);
    return rgb + saturated * scatterTint * glow * .85;
}

#endif
