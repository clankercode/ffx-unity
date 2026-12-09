// FFXU (lane B164, water-edges): clips 3D map scenery, water, flora and effects outside a 2D room's painting
// rectangle while RoomSideFill is active (e.g. 21:9 side strips or Vert- portrait bars). Characters (FFX_CHARACTER),
// 2D layers (FFX_LAYER / FFX_PROJECTEDLAYER), shadow casters, and the water mirror camera (_FfxuWaterMirror) are never
// clipped so characters can still walk over the fill while scenery/water never draw over or occlude it.
//
// _FfxuSceneryBounds holds (leftX, rightX, bottomY, topY) in logical NDC (-1..+1). Default (0,0,0,0) has rightX <= leftX
// so an unset or cleared global exits immediately in uniform control flow without clipping anything.
#ifndef FFXU_ROOM_SCENERY_CLIP
#define FFXU_ROOM_SCENERY_CLIP

float4 _FfxuSceneryBounds;
float _FfxuWaterMirror;

void RoomSceneryClip(float4 positionCS)
{
    if (_FfxuWaterMirror > 0.5) return;
    if (_FfxuSceneryBounds.y <= _FfxuSceneryBounds.x || _FfxuSceneryBounds.w <= _FfxuSceneryBounds.z) return;
    float2 uv = GetNormalizedScreenSpaceUV(positionCS);
#if UNITY_UV_STARTS_AT_TOP
    float2 ndc = float2(uv.x * 2.0 - 1.0, 1.0 - uv.y * 2.0);
#else
    float2 ndc = uv * 2.0 - 1.0;
#endif
    clip(float4(
        ndc.x - _FfxuSceneryBounds.x,
        _FfxuSceneryBounds.y - ndc.x,
        ndc.y - _FfxuSceneryBounds.z,
        _FfxuSceneryBounds.w - ndc.y));
}

#endif
