// FFXU (lane R13, rooms-3d; lane B149, room-shadows): the rebuilt floor's vertex, skirt coverage, and clip to painting bounds.
#ifndef FFXU_ROOM_FLOOR_COMMON
#define FFXU_ROOM_FLOOR_COMMON
// the painting's bounds in logical clip space (left x, right x, bottom y, top y), set by MapLayers (lanes B11, B51)
float4 _FfxuRoomPainting;
struct A { float3 p:POSITION; float3 n:NORMAL; float4 c:COLOR; };
struct V { float4 clip:SV_POSITION; float3 world:TEXCOORD0; float3 normal:TEXCOORD1; float3 ndcw:TEXCOORD2; float edgeAlpha:TEXCOORD3; };
V Vert(A i)
{
    V o;
    o.world = TransformObjectToWorld(i.p);
    o.normal = TransformObjectToWorldNormal(i.n);
    // lane B149: no pull towards the camera (_FloorPull defaults to 0; Offset 1, 1 pushes slightly back so characters'
    // boots, foreground occluder planes, and coplanar 3D map floors always win depth against the walk-mesh floor)
    o.clip = TransformWorldToHClip(lerp(o.world, GetCameraPositionWS(), _FloorPull));
    // logical clip space (the layers' signs, ClassicSurface's FFX_LAYER) for the painting's bounds
    o.ndcw = float3(o.clip.x * sign(UNITY_MATRIX_P[0][0]), o.clip.y * sign(UNITY_MATRIX_P[1][1]), o.clip.w);
    o.edgeAlpha = i.c.a;
    return o;
}
void InPainting(V i)
{
    float2 ndc = i.ndcw.xy / i.ndcw.z;
    clip(float4(ndc.x - _FfxuRoomPainting.x, _FfxuRoomPainting.y - ndc.x, ndc.y - _FfxuRoomPainting.z, _FfxuRoomPainting.w - ndc.y));
}
#endif
