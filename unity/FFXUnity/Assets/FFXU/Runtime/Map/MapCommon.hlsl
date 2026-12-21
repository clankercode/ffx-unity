// Shared by the map's shaders. Every pass draws with the map's own view and projection (set on the command
// buffer, so the engine handles each graphics API's target orientation and winding) into a centred viewport
// of the map's targets. Screen-space reads use integer pixel loads, so nothing here
// depends on which way up a render target is stored.
#ifndef FFXU_MAP_COMMON
#define FFXU_MAP_COMMON
float3 _MapEye;
// the floor field (distance to the walkable floor, height of the nearest floor): corner x, z and 1 / size
float4 _MapFieldRect;
// reach beyond the floor, height where the fade begins and ends, height two-sided parts are cut at
float4 _MapFade;
// x: world units per pixel at clip w 1; y: how near the floor a two-sided part is cut above head height; z: time; w: 1 with a floor field
float4 _MapParams;
// the viewport in the target: corner and size, in pixels
float4 _MapViewport;
float4 _MapDark, _MapLight, _MapBack, _MapWater;
TEXTURE2D(_MapFieldTex);
TEXTURE2D(_MapSceneTex);
TEXTURE2D(_MapAuxTex);
float2 MapField(float3 world)
{
    if (_MapParams.w < .5) return float2(0, world.y);
    float2 uv = (world.xz - _MapFieldRect.xy) * _MapFieldRect.zw;
    return SAMPLE_TEXTURE2D_LOD(_MapFieldTex, sampler_LinearClamp, uv, 0).rg;
}
float3 MapLinear(float3 srgb) { return srgb * (srgb * (srgb * .305306011 + .682171111) + .012522878); }
float2 MapOctEncode(float3 n)
{
    n /= abs(n.x) + abs(n.y) + abs(n.z);
    return n.y >= 0 ? n.xz : (1 - abs(n.zx)) * float2(n.x >= 0 ? 1 : -1, n.z >= 0 ? 1 : -1);
}
float3 MapOctDecode(float2 e)
{
    float3 n = float3(e.x, 1 - abs(e.x) - abs(e.y), e.y);
    if (n.y < 0) n.xz = (1 - abs(n.zx)) * float2(n.x >= 0 ? 1 : -1, n.z >= 0 ? 1 : -1);
    return normalize(n);
}
float4 MapFullscreen(uint id) { return float4(float2((id << 1) & 2, id & 2) * 2 - 1, 0, 1); }
// The pixel's place in the frame, from the frame's centre, in pixels.
float2 MapFramePoint(float4 position) { return position.xy - _MapViewport.xy - _MapViewport.zw * .5; }
float MapRoundedBox(float2 p, float2 size, float radius)
{
    float2 q = abs(p) - (size * .5 - radius);
    return length(max(q, 0)) + min(max(q.x, q.y), 0) - radius;
}
#ifdef FFXU_MAP_FOG
// Lane B371 (map-fog): xy = (originX, originZ), z = 1 / (64 * cellSize), w = 1 when active
float4 _MapFogRect;
// x: 1 Remastered (soft blurred mask + slight mist veil), 0 Classic (crisp 40-unit cells)
float4 _MapFogStyle;
float4x4 _MapFogClipToPlane;
// Lane B501 census (--map-fog-walls, set by MapRenderer only while measuring): draw every fragment and mark the
// unrevealed ones magenta, so the census can count the unrevealed geometry the fog must hide. 0 in normal play.
float _MapFogCensus;
TEXTURE2D(_MapFogTex);
// The lookup clamps to the grid: geometry beyond it (a corridor poking past the grid's edge) follows the
// nearest edge cell's reveal, so it is drawn as unexplored relief until that edge cell is revealed.
float MapFogReveal(float2 worldXZ)
{
    float2 uv = float2(worldXZ.x - _MapFogRect.x, _MapFogRect.y - worldXZ.y) * _MapFogRect.z;
    float mask = _MapFogStyle.x >= .5
        ? SAMPLE_TEXTURE2D_LOD(_MapFogTex, sampler_LinearClamp, saturate(uv), 0).r
        : SAMPLE_TEXTURE2D_LOD(_MapFogTex, sampler_PointClamp, saturate(uv), 0).r;
    return mask;
}
// Lane B539: the reveal as surfaces see it. Remastered rounds the bitmap's 40-unit cell corners with four extra
// taps 22 units out (about half a cell; the plan view's staircase becomes a soft rounded edge); Classic keeps
// its crisp cells. Surfaces, slabs and the walk layer all read this, so their edges agree.
float MapFogRevealSoft(float2 worldXZ)
{
    float r = MapFogReveal(worldXZ);
    if (_MapFogStyle.x < .5) return r;
    const float o = 22.0;
    float ring = MapFogReveal(worldXZ + float2(o, o)) + MapFogReveal(worldXZ + float2(-o, o))
        + MapFogReveal(worldXZ + float2(o, -o)) + MapFogReveal(worldXZ + float2(-o, -o));
    return r * .4 + ring * .15;
}
// Lane B501: a fog wall fragment is dropped where its ground's visibility passes this (the reveal's half-way
// point: Classic's hard step sits exactly there, Remastered's soft edge crosses it once), so a wall stands only at
// the reveal edge and never over revealed ground. C# twin: MapFog.WallClearVisibility (the census's burial test).
#define MAP_FOG_WALL_CLEAR .5
float MapFogVisibility(float reveal)
{
    return _MapFogStyle.x >= .5 ? smoothstep(.02, .90, reveal) : step(.5, reveal);
}
// World-anchored sea-glass mist variation for Remastered unrevealed fog (zero texture lookups).
float MapFogVeilNoise(float2 p)
{
    float a = sin(p.x * .017 + sin(p.y * .013) * 1.4) * cos(p.y * .019 - cos(p.x * .011) * 1.2);
    float b = sin((p.x + p.y) * .029) * cos((p.x - p.y) * .023);
    return saturate(.5 + .32 * a + .18 * b);
}
// Lane B539 (map-fog-angles): unexplored space is no longer a box over the room. Its geometry stays drawn as a
// muted relief (shape only: no texture, no walk grid, no markers), under a mist that lies on the ground and
// follows it. The mist is a layer MAP_FOG_MIST_HEIGHT deep over the nearest walkable floor (the floor field), so
// it pools in hollows and thins up walls; its density is the unexplored share sampled along the view ray inside
// that layer, so an edge seen at an angle is a soft curtain over the terrain, never a cell wall. C# twins:
// MapFog.MistHeight / MistDensity / ShapePresence (the census and the tests).
#define MAP_FOG_MIST_HEIGHT 34.0
#define MAP_FOG_MIST_DENSITY .028
#define MAP_FOG_MIST_FLOOR .30
// the most of the mist that may lie over fully explored ground (a curtain of unexplored mist seen in front of it):
// explored ground always shows through, so the census's hidden direction (presence under half its mist-free
// value) cannot be met by design and catches any change that buries explored ground
#define MAP_FOG_MIST_REVEALED_CAP .80
// how much ink (silhouette lines) an unexplored surface keeps: never above .5 below the reveal's half-way point,
// so the census can tell a fogged shape from shown detail
float MapFogShapePresence(float fogVis) { return lerp(.30, 1, fogVis * fogVis); }
// the mist in front of a surface point: 0 clear, 1 thick; floorY is the nearest walkable floor's height
float MapFogMist(float3 world, float floorY, float fogVis)
{
    float3 toEye = _MapEye - world;
    float3 v = toEye / max(length(toEye), 1e-3);
    float sinE = max(abs(v.y), .14);
    float h = world.y - floorY;
    // the layer's path toward the eye: from this point up through the top of the layer (a point above it
    // still sees the layer edge-on if it is low, but the eye is always above, so only the rise counts)
    float rise = clamp(MAP_FOG_MIST_HEIGHT - max(h, 0), 0, MAP_FOG_MIST_HEIGHT);
    float path = rise / sinE;
    float hidden = 0;
    [unroll] for (int k = 0; k < 3; k++)
    {
        float2 p = world.xz + v.xz * (path * (k + .5) / 3);
        hidden += 1 - MapFogVisibility(MapFogReveal(p));
    }
    hidden /= 3;
    float drift = MapFogVeilNoise(world.xz * .7 + world.y * .3);
    float mist = 1 - exp(-MAP_FOG_MIST_DENSITY * path * hidden * lerp(.75, 1.25, drift));
    mist *= lerp(1, MAP_FOG_MIST_REVEALED_CAP, fogVis);
    // a floor of mist on every unexplored surface, so tall shapes above the layer still read as unexplored
    return saturate(max(mist, MAP_FOG_MIST_FLOOR * (1 - fogVis)));
}
// the mist's own colour: a pale cold haze, clearly lighter than the relief under it, so mist pooled on unexplored
// floors reads as a layer over the room's shape and not as paint; two octaves of world-anchored drift
float3 MapFogMistTone(float3 world)
{
    float n = MapFogVeilNoise(world.xz + world.y * .2) * .65 + MapFogVeilNoise(world.xz * 2.7 + 311) * .35;
    return lerp(float3(.150, .265, .285), float3(.255, .385, .395), n);
}
// Lane B593 (map-fog-strength): the veil. B539's relief kept every unexplored corridor readable from above: the
// relief is lit by its normal, the ink draws its edges, and the ground mist (thickest on the floor, paler than the
// relief) traced each unwalked corridor as a pale band. The veil lays one drifting haze over all three on
// unexplored ground, its tone depending on nothing but the world xz, so the map says "something is here" without
// the layout. Its outer edge is the map's own fade from the walkable floor (a soft blob a reach wide), never the
// floor's outline. It is gone by the reveal's half-way point, so explored ground and the frontier band on it never
// carry any. _MapFogStyle.y is the fog's strength (0: B539's look exactly, 1: the full veil).
// C# twins: MapFog.Veil / VeilInk / VeilMax / VeilInkFloor.
#define MAP_FOG_VEIL_MAX .94
#define MAP_FOG_VEIL_INK .20
float MapFogVeil(float fogVis) { return saturate(_MapFogStyle.y) * MAP_FOG_VEIL_MAX * (1 - smoothstep(0, .5, fogVis)); }
// the ink an unexplored surface keeps under the veil (its silhouette lines): MAP_FOG_VEIL_INK under the full veil
float MapFogVeilInk(float veil) { return 1 - (1 - MAP_FOG_VEIL_INK) * veil; }
// the veil's own tone: a deep sea-glass dark just above the map's backdrop (MapRenderer.BackColour .030/.078/.102),
// with two octaves of drift anchored to the world's xz only. A pale veil still drew the room's whole silhouette
// against the empty backdrop (the first B593 round: unexplored ground 35-40 luma levels over it), so the veil sits
// only a few levels above it: a faint drifting presence where the room is, its outline lost in the dark.
float3 MapFogVeilTone(float2 xz)
{
    float n = MapFogVeilNoise(xz) * .65 + MapFogVeilNoise(xz * 2.7 + 311) * .35;
    return lerp(float3(.036, .086, .110), float3(.054, .110, .134), n);
}
// Lane B593: the census pass marks unexplored fragments magenta and writes, in the aux w (float16, under the .5
// CensusMarked needs), where the fragment lies and how far into the reveal it is, so the legibility census can
// compare unwalked corridors with the ground beside them away from the reveal's feather: zone * .2 + .1 * fogVis,
// zone 0 on the walkable floor, 1 off it, 2 where the map fades the surface out (fogVis < .5 here, so < .05).
// C# twin: MapSelfTest.CensusZone / CensusZoneVisibility.
float MapFogCensusZone(float away, float heightAboveFloor, float fade, float fogVis)
{
    float zone = fade > .5 ? 2 : (away < 6 && abs(heightAboveFloor) < 8 ? 0 : 1);
    return zone * .2 + .1 * saturate(fogVis);
}
// Lane B539: the frontier, 1 on the reveal's edge and 0 a little way to either side. Remastered reads it from the
// rounded reveal; Classic from one bilinear tap of its own mask, so its band follows the crisp cell edges. Either
// way the edge of explored ground is a lit line on the surfaces themselves, seen from any angle.
float MapFogFrontier(float2 worldXZ, float reveal)
{
    float r = reveal;
    if (_MapFogStyle.x < .5)
    {
        float2 uv = float2(worldXZ.x - _MapFogRect.x, _MapFogRect.y - worldXZ.y) * _MapFogRect.z;
        r = SAMPLE_TEXTURE2D_LOD(_MapFogTex, sampler_LinearClamp, saturate(uv), 0).r;
    }
    float e = saturate(1 - abs(r - .5) * 3.0);
    return e * e * (3 - 2 * e);
}
// the frontier keeps to the ground: full on the floor field, gone by MAP_FOG_FRONTIER_RISE above or below it, so a
// wall standing at the edge gets a lit foot, never a lit face over its whole height (heightAboveFloor: world.y - floor)
#define MAP_FOG_FRONTIER_RISE 14.0
float MapFogFrontierGround(float heightAboveFloor) { return 1 - smoothstep(2, MAP_FOG_FRONTIER_RISE, abs(heightAboveFloor)); }
#define MAP_FOG_FRONTIER_TONE float3(.600, .940, .850)
// an unexplored surface's shape tone: lit by its normal only (no texture), a narrow cold range
float3 MapFogReliefTone(float3 n)
{
    float key = saturate(dot(n, normalize(float3(-.35, .9, .25))));
    float rim = saturate(1 - abs(n.y));
    return lerp(float3(.026, .060, .078), float3(.100, .178, .196), saturate(key * .85 + rim * .3));
}
#endif
#endif
