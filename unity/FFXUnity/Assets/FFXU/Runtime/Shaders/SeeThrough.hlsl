// FFXU (lane B41, third-person-view): scenery between the third-person camera and the leader goes mostly see-through.
// A screen-door fade: pixels inside a cone from the camera to the leader's chest are dropped in a 4x4 ordered
// pattern, so what is in the way shows about a quarter of itself, with soft edges, and the passes stay opaque (no
// sorting, depth still written). Off (radius 0) in every other camera, so Game mode draws exactly as before.
#ifndef FFXU_SEE_THROUGH
#define FFXU_SEE_THROUGH
// xyz: the camera's end of the cone, w: its radius at the leader (0: off). The other end, xyz: the leader's chest, w: how far
// short of it the fade stops (the leader's own body stays whole).
float4 _ffxu_see_from, _ffxu_see_to;
// x: what is left of the scenery (0.25), y: the soft edge's share of the radius.
float4 _ffxu_see_params;

// The 4x4 Bayer threshold of a pixel, in (0, 1).
float SeeThroughBayer(float2 pixel)
{
    uint2 p = (uint2)pixel & 3;
    const float m[16] = { 0, 8, 2, 10, 12, 4, 14, 6, 3, 11, 1, 9, 15, 7, 13, 5 };
    return (m[p.y * 4 + p.x] + .5) / 16;
}

// How much of a pixel at world point w stays: 1 outside the cone from the camera to the leader's chest, down to
// _ffxu_see_params.x on its axis. The cone is what can hide the leader: narrow at the camera (so the ground under a
// low camera is left alone), as wide as the radius at the leader, easing out over the margin before the chest.
float SeeThroughKeep(float3 w)
{
    float radius = _ffxu_see_from.w;
    if (radius <= 0) return 1;
    float3 a = _ffxu_see_from.xyz, ab = _ffxu_see_to.xyz - a;
    float len = max(length(ab), 1e-2), margin = max(_ffxu_see_to.w, 1e-2);
    float t = dot(w - a, ab) / (len * len);
    float stop = 1 - margin / len;
    if (t < 0 || t > stop) return 1;
    float d = length(a + ab * t - w);
    float r = radius * lerp(.25, 1, saturate(t / max(stop, 1e-3)));
    float edge = max(r * _ffxu_see_params.y, 1e-3);
    float inside = (1 - smoothstep(r - edge, r, d)) * saturate((stop - t) * len / margin);
    return lerp(1, _ffxu_see_params.x, inside);
}

// Drops the pixel when the pattern says so (the one call each pass makes, early in its fragment).
void SeeThroughClip(float3 world, float4 positionCS)
{
    float keep = SeeThroughKeep(world);
    if (keep < 1) clip(keep - SeeThroughBayer(positionCS.xy));
}
#endif
