// Lane R6: the classic map surface with the foliage look around it. ClassicSurface.hlsl is included unchanged (its
// Vert and Frag do all of the game's own work: UVs, morphs, fog, the tone curve); this file moves the vertex after
// it and shades the pixel after it. Per-vertex motion data comes from a vertex stream the foliage runtime adds to
// its copy of the plant's mesh (TEXCOORD7: x bend weight, y seed, z sway in world units, w kind).
#include "Assets/FFXU/Runtime/Shaders/ClassicSurface.hlsl"
#include "Assets/FFXU/Runtime/Look/Foliage/Foliage.hlsl"

// x: wind motion scale (0 still .. 1), y: translucency, z: variation, w: current motion scale (set once a frame by FoliageRuntime)
float4 _FoliageLook;

struct FoliageAttributes
{
    float3 p : POSITION; float3 n : NORMAL; float4 tangent : TANGENT; float2 uv : TEXCOORD0; float2 uv1 : TEXCOORD1;
    float2 colourRG : TEXCOORD2; float2 colourBA : TEXCOORD3; float4 colour : COLOR;
    float4 foliage : TEXCOORD7;
};

struct FoliageVaryings
{
    float4 clip : SV_POSITION; float4 uv : TEXCOORD0; float3 world : TEXCOORD1; float3 normal : TEXCOORD2;
    float3 tangent : TEXCOORD3; float4 colour : COLOR;
    float4 foliage : TEXCOORD5;
};

FoliageVaryings FoliageVert(FoliageAttributes i)
{
    Attributes a;
    a.p = i.p; a.n = i.n; a.tangent = i.tangent; a.uv = i.uv; a.uv1 = i.uv1;
    a.colourRG = i.colourRG; a.colourBA = i.colourBA; a.colour = i.colour;
    Varyings c = Vert(a);
    FoliageVaryings o;
    float kind = floor(i.foliage.w + 1e-4);
    float stiffness = saturate(i.foliage.w - kind);
    float3 world = c.world + FoliageMotionScaled(c.world, i.foliage.x, i.foliage.y, i.foliage.z, stiffness, _FoliageLook.x, _FoliageLook.w);
    o.world = world;
#if FFXU_SHADOW_CASTER
    // lane B401: the plant's shadow sways with it (the light's clip space, URP's biases);
    // Cull Off cards whose normal faces away from _LightDirection flip it toward the light so URP's negative normal
    // bias always insets away from the sun rather than cancelling depth bias and causing back-face self-shadow acne.
    float3 casterNormal = dot(c.normal, _LightDirection) < 0 ? -c.normal : c.normal;
    o.clip = FfxuShadowCasterClip(world, casterNormal);
#else
    o.clip = TransformWorldToHClip(world);
#endif
    o.uv = c.uv; o.normal = c.normal; o.tangent = c.tangent; o.colour = c.colour;
    o.foliage = float4(i.foliage.x, i.foliage.y, kind, stiffness);
    return o;
}

float4 FoliageFrag(FoliageVaryings v) : SV_Target
{
    Varyings c;
    c.clip = v.clip; c.uv = v.uv; c.world = v.world; c.normal = v.normal; c.tangent = v.tangent; c.colour = v.colour;
#if !FFXU_DEPTH_NORMALS
    // lane B401: a plant card takes the shadow as the ground under it does (up, like the generated grass and flora):
    // by its own normal half a tuft's blades faced away from the sun and stayed lit inside a character's shadow
    c.normal = float3(0, 1, 0);
#endif
    float4 colour = Frag(c);
#if FFXU_DEPTH_NORMALS
    return colour;
#else
    // attenuate leaf shading by the classic map's own fog factor so distant fogged trees don't glow through fog
    float depth = -TransformWorldToView(v.world).z;
    float fogT = saturate((depth - _ffx_fog.x) / max(_ffx_fog.y - _ffx_fog.x, .01));
    float fogVis = 1 - min(pow(fogT, max(_ffx_fog.z, .001)), _ffx_fog.w) * _FogEffect;
    // lane B401: the sun's glow through the leaf goes out where its light is blocked (a shadow keeps the sky's lift)
    float sun = _ShadowReceive > .5 ? lerp(.3, 1, FfxuSunVisible(v.world)) : 1;
    colour.rgb = FoliageShade(colour.rgb, v.world, v.normal, v.foliage.x, v.foliage.y, v.foliage.z, _FoliageLook.y * fogVis * sun, _FoliageLook.z * fogVis);
    return colour;
#endif
}

#if FFXU_SHADOW_CASTER
// Lane B401: the plant copy's shadow caster: the swayed vertex, the classic cut (Frag returns after the clip).
float4 FoliageCasterFrag(FoliageVaryings v) : SV_Target
{
    Varyings c;
    c.clip = v.clip; c.uv = v.uv; c.world = v.world; c.normal = v.normal; c.tangent = v.tangent; c.colour = v.colour;
    return Frag(c);
}
#endif
