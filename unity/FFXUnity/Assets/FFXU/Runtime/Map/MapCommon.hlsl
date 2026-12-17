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
// nearest edge cell's reveal, and the fog volume grown to the room's bounds hides it while unexplored.
float MapFogReveal(float2 worldXZ)
{
    float2 uv = float2(worldXZ.x - _MapFogRect.x, _MapFogRect.y - worldXZ.y) * _MapFogRect.z;
    float mask = _MapFogStyle.x >= .5
        ? SAMPLE_TEXTURE2D_LOD(_MapFogTex, sampler_LinearClamp, saturate(uv), 0).r
        : SAMPLE_TEXTURE2D_LOD(_MapFogTex, sampler_PointClamp, saturate(uv), 0).r;
    return mask;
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
#endif
#endif
