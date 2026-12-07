// FFXU (lane R13, rooms-3d): the rebuilt floor's vertex and its clip to the painting's screen bounds.
#ifndef FFXU_ROOM_FLOOR_COMMON
#define FFXU_ROOM_FLOOR_COMMON
// the painting's bounds in logical clip space (left x, right x, bottom y, top y), set by MapLayers (lanes B11, B51)
float4 _FfxuRoomPainting;
struct A { float3 p:POSITION; float3 n:NORMAL; };
struct V { float4 clip:SV_POSITION; float3 world:TEXCOORD0; float3 normal:TEXCOORD1; float3 ndcw:TEXCOORD2; };
V Vert(A i)
{
    V o;
    o.world = TransformObjectToWorld(i.p);
    o.normal = TransformObjectToWorldNormal(i.n);
    // the walk mesh and the painted floor's planes coincide: the floor is tested a step nearer the camera
    o.clip = TransformWorldToHClip(lerp(o.world, GetCameraPositionWS(), _FloorPull));
    // logical clip space (the layers' signs, ClassicSurface's FFX_LAYER) for the painting's bounds
    o.ndcw = float3(o.clip.x * sign(UNITY_MATRIX_P[0][0]), o.clip.y * sign(UNITY_MATRIX_P[1][1]), o.clip.w);
    return o;
}
void InPainting(V i)
{
    float2 ndc = i.ndcw.xy / i.ndcw.z;
    clip(float4(ndc.x - _FfxuRoomPainting.x, _FfxuRoomPainting.y - ndc.x, ndc.y - _FfxuRoomPainting.z, _FfxuRoomPainting.w - ndc.y));
}
#endif
