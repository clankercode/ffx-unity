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
// x: the room's water surface height (world), y: 1 when the room has water, z: the current's strength, w: unused
float4 _FoliageWater;
// the water surface's extent over the ground: x, z min, then x, z max (world)
float4 _FoliageWaterArea;
// xyz: towards the main light (world, unit), w: the room's light level for translucency (0..1)
float4 _FoliageLight;

#define FOLIAGE_W (6.28318530718 / 1024.0)

float FoliageHash(float n) { return frac(sin(n * 12.9898) * 43758.5453); }

// The wind's push on a point: slow gusts that travel along the wind over the room, and a quick per-plant flutter.
// weight: 0 at the anchored base .. 1 at the free tips (and more for tall plants); amplitude: world units at weight 1.
float3 FoliageWindOffset(float3 world, float weight, float seed, float amplitude)
{
    float t = _FoliageWind.w;
    float2 dir = _FoliageWind.xy;
    float along = dot(world.xz, dir);
    // a gust front about 50 m long (1 unit is 10 cm), moving at about 2 m/s
    float front = sin(along * .012 - t * (212 * FOLIAGE_W)) * .5 + .5;
    float gust = front * front * (.65 + .35 * sin(along * .031 - t * (342 * FOLIAGE_W) + 1.7));
    float strength = _FoliageWind.z;
    float bend = (.3 + gust) * strength;
    float phase = seed * 6.2831853 + dot(world.xz, float2(.071, .053));
    float flutter = sin(t * (863 * FOLIAGE_W) + phase) * .6 + sin(t * (1450 * FOLIAGE_W) + phase * 1.7) * .25;
    flutter *= (.35 + gust) * strength;
    float2 side = float2(-dir.y, dir.x);
    float3 offset;
    offset.xz = dir * (bend + flutter * .35) + side * flutter * .3;
    // a bent stem is shorter
    offset.y = -bend * bend * .25;
    return offset * (weight * amplitude);
}

// Under water: a slow, wide sway with the swell, no gusts.
float3 FoliageCurrentOffset(float3 world, float weight, float seed, float amplitude)
{
    float t = _FoliageWind.w;
    float phase = seed * 6.2831853 + dot(world.xz, float2(.018, .013));
    float2 swell = float2(sin(t * (150 * FOLIAGE_W) + phase), sin(t * (113 * FOLIAGE_W) + phase * 1.3 + 1.1));
    float ripple = sin(t * (530 * FOLIAGE_W) + phase * 2.3) * .2;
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
    float3 air = FoliageWindOffset(world, weight, seed, amplitude);
    float3 water = FoliageCurrentOffset(world, weight, seed, amplitude);
    return lerp(air, water, under);
}

float3 FoliageMotionScaled(float3 world, float weight, float seed, float amplitude, float windScale, float currentScale)
{
    float under = FoliageUnderwater(world);
    float3 air = FoliageWindOffset(world, weight, seed, amplitude) * windScale;
    float3 water = FoliageCurrentOffset(world, weight, seed, amplitude) * currentScale;
    return lerp(air, water, under);
}

// The game's plants are lit by their vertex colours (the light is painted in). The look adds what a painted light
// cannot: light through the leaves (thin-leaf subsurface wrap + backlit sun glow + sky-lit tips), a darker base
// where blades and bush cores crowd, and variety from plant to plant so a field of copies reads as many plants.
// kind: 1 leaf, 2 grass, 3 frond, 5 sea plant; translucency 0..1; variation 0..1.
float3 FoliageShade(float3 rgb, float3 world, float3 normal, float weight, float seed, float kind, float translucency, float variation)
{
    float h = FoliageHash(seed * 91.7 + 3.1);
    float h2 = FoliageHash(seed * 37.3 + 11.9);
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
