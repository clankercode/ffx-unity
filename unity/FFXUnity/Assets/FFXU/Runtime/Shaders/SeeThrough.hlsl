// FFXU (lanes B41, B104, B115): scenery between the third-person camera and the leader goes mostly see-through.
// A screen-door fade: pixels inside a pixel-round on-screen circle centred on the leader's chest (sized in leader
// heights at the leader's depth and clamped on screen, round at every aspect ratio) are dropped in a 4x4 ordered
// pattern, keeping about a quarter of what is in the way, with soft edges. Upward-facing ground near or below the
// leader's feet stays whole, and the passes stay opaque (no sorting, depth still written). Off (radius 0) in every
// other camera, so Game mode draws exactly as before.
#ifndef FFXU_SEE_THROUGH
#define FFXU_SEE_THROUGH
#include "RoomSceneryClip.hlsl"
// xyz: camera eye in world space, w: on-screen circle radius in half-height units (1 = half viewport height; 0: off).
float4 _ffxu_see_from;
// xyz: camera right / tanY (height-normalized screen X basis), w: leader chest screen X.
float4 _ffxu_see_right;
// xyz: camera up / tanY (height-normalized screen Y basis), w: leader chest screen Y.
float4 _ffxu_see_up;
// xyz: camera forward (unit), w: depth stop along forward (leader chest depth minus margin).
float4 _ffxu_see_fwd;
// x: depth margin short of the chest, y: floor height ceiling (feet + slack), z: floor height blend band.
float4 _ffxu_see_depth;
// x: what is left of the scenery (0.25), y: soft edge's share of the radius, z..w: floor upward-normal smoothstep.
float4 _ffxu_see_params;

// The 4x4 Bayer threshold of a pixel, in (0, 1).
float SeeThroughBayer(float2 pixel)
{
    uint2 p = (uint2)pixel & 3;
    const float m[16] = { 0, 8, 2, 10, 12, 4, 14, 6, 3, 11, 1, 9, 15, 7, 13, 5 };
    return (m[p.y * 4 + p.x] + .5) / 16;
}

// How much of a pixel at world point w with surface normal n stays: 1 outside the on-screen circle, at or behind the
// leader less the margin, or on upward-facing floor near or below the leader's feet; down to _ffxu_see_params.x at the
// centre. Keeps the same arithmetic as ThirdPersonView.SeeThroughKeep.
float SeeThroughKeep(float3 w, float3 n)
{
    float radius = _ffxu_see_from.w;
    if (radius <= 0) return 1;
    float3 v = w - _ffxu_see_from.xyz;
    float z = dot(v, _ffxu_see_fwd.xyz);
    float stop = _ffxu_see_fwd.w;
    if (z <= 1e-3 || z >= stop) return 1;
    float2 screen = float2(dot(v, _ffxu_see_right.xyz), dot(v, _ffxu_see_up.xyz)) / z;
    float d = length(screen - float2(_ffxu_see_right.w, _ffxu_see_up.w));
    if (d >= radius) return 1;
    float edge = max(radius * _ffxu_see_params.y, 1e-3);
    float margin = max(_ffxu_see_depth.x, 1e-2);
    float inside = (1 - smoothstep(radius - edge, radius, d)) * saturate((stop - z) / margin);
    float nLenSq = dot(n, n);
    if (nLenSq > 1e-8)
    {
        float3 nn = n * rsqrt(nLenSq);
        if (dot(nn, -v) < 0) nn = -nn;
        float floorBand = max(_ffxu_see_depth.z, 1e-2);
        float floorKeep = smoothstep(_ffxu_see_params.z, _ffxu_see_params.w, nn.y)
            * (1 - smoothstep(_ffxu_see_depth.y, _ffxu_see_depth.y + floorBand, w.y));
        inside *= 1 - floorKeep;
    }
    return lerp(1, _ffxu_see_params.x, inside);
}

// Drops the pixel when the pattern says so (the one call each pass makes, early in its fragment).
void SeeThroughClip(float3 world, float3 normal, float4 positionCS)
{
    // lane B164: never let 3D map scenery or water draw over / occlude a 2D room's RoomSideFill
    RoomSceneryClip(positionCS);
    // off (Game mode, every other camera): nothing more per pixel. A uniform test, so the derivatives below stay in
    // uniform control flow.
    if (_ffxu_see_from.w <= 0) return;
    float3 gn = cross(ddx(world), ddy(world));
    float gnLenSq = dot(gn, gn);
    float3 n = gnLenSq > 1e-12 ? gn * rsqrt(gnLenSq) : normal;
    float keep = SeeThroughKeep(world, n);
    if (keep < 1) clip(keep - SeeThroughBayer(positionCS.xy));
}

void SeeThroughClip(float3 world, float4 positionCS)
{
    SeeThroughClip(world, float3(0, 0, 0), positionCS);
}
#endif
