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
#endif
