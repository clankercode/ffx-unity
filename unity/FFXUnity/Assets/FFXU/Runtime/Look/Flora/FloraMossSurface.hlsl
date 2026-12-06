// Lane R9 (flora): procedural moss and lichen overlay on rocks, cliffs, walls, tree trunks and roofs.
// Includes ClassicSurface.hlsl unchanged (Vert & Frag run verbatim) and blends procedural moss & lichen over
// non-walkable surfaces driven by slope, height above ground, shade, and room wetness.
#include "Assets/FFXU/Runtime/Shaders/ClassicSurface.hlsl"
#include "Assets/FFXU/Runtime/Look/Foliage/Foliage.hlsl"

TEXTURE2D(_FloraWalkField); SAMPLER(sampler_FloraWalkField);
// xy: walk field min (x, z), zw: walk field size (w, d)
float4 _FloraWalkRect;
// x: room wetness (0..1), y: moss strength (0 off .. 1 high), z: 1 when walk field is valid, w: unused
float4 _FloraMossParams;

float FloraHash3(float3 p)
{
    p = frac(p * float3(.1031, .1030, .0973));
    p += dot(p, p.yxz + 33.33);
    return frac((p.x + p.y) * p.z);
}

float FloraNoise3(float3 p)
{
    float3 i = floor(p);
    float3 f = frac(p);
    f = f * f * (3.0 - 2.0 * f);
    float n000 = FloraHash3(i + float3(0, 0, 0));
    float n100 = FloraHash3(i + float3(1, 0, 0));
    float n010 = FloraHash3(i + float3(0, 1, 0));
    float n110 = FloraHash3(i + float3(1, 1, 0));
    float n001 = FloraHash3(i + float3(0, 0, 1));
    float n101 = FloraHash3(i + float3(1, 0, 1));
    float n011 = FloraHash3(i + float3(0, 1, 1));
    float n111 = FloraHash3(i + float3(1, 1, 1));
    float nx00 = lerp(n000, n100, f.x), nx10 = lerp(n010, n110, f.x);
    float nx01 = lerp(n001, n101, f.x), nx11 = lerp(n011, n111, f.x);
    return lerp(lerp(nx00, nx10, f.y), lerp(nx01, nx11, f.y), f.z);
}

float FloraFbm(float3 p)
{
    float v = FloraNoise3(p) * .58;
    v += FloraNoise3(p * 2.13 + 7.3) * .28;
    v += FloraNoise3(p * 4.51 + 19.1) * .14;
    return v;
}

Varyings MossVert(Attributes i)
{
    return Vert(i);
}

float4 MossDepthFrag(Varyings v) : SV_Target
{
    SeeThroughClip(v.world, v.normal, v.clip);
    return 0;
}

float4 MossFrag(Varyings v) : SV_Target
{
    float4 colour = Frag(v);
    float strength = _FloraMossParams.y;
    if (strength <= .001) return colour;

    // fog visibility: don't paint moss over distant fogged horizon
    float depth = -TransformWorldToView(v.world).z;
    float fogT = saturate((depth - _ffx_fog.x) / max(_ffx_fog.y - _ffx_fog.x, .01));
    float fogVis = 1.0 - min(pow(fogT, max(_ffx_fog.z, .001)), _ffx_fog.w) * _FogEffect;
    if (fogVis <= .02) return colour;

    // walk-mesh exclusion: NEVER grow moss or lichen on walkable paths and floors
    float walkExclude = 1.0;
    float heightAboveFloor = 25.0;
    if (_FloraMossParams.z > .5 && _FloraWalkRect.z > 1.0 && _FloraWalkRect.w > 1.0)
    {
        float2 uv = (v.world.xz - _FloraWalkRect.xy) / _FloraWalkRect.zw;
        float2 clamped = saturate(uv);
        float2 outside = max(float2(0, 0), max(_FloraWalkRect.xy - v.world.xz, v.world.xz - (_FloraWalkRect.xy + _FloraWalkRect.zw)));
        float2 wf = SAMPLE_TEXTURE2D(_FloraWalkField, sampler_FloraWalkField, clamped).rg;
        float dist = wf.r + length(outside);
        float dy = abs(v.world.y - wf.g);
        heightAboveFloor = v.world.y - wf.g;
        // flat walkable floor within 7.5 world units horizontally and 5.5 vertically stays clean
        float onPath = (1.0 - smoothstep(2.0, 9.5, dist)) * (1.0 - smoothstep(3.0, 7.0, dy));
        walkExclude = 1.0 - onPath;
    }
    if (walkExclude <= .01) return colour;

    float3 n = normalize(v.normal);
    float up = n.y;
    float wetness = _FloraMossParams.x;
    float under = FoliageUnderwater(v.world);
    // near water line (splash zone) boosts moss richness
    float nearWater = _FoliageWater.y > .5 ? (1.0 - smoothstep(0.0, 42.0, abs(v.world.y - _FoliageWater.x))) : 0.0;
    float damp = saturate(wetness * .72 + nearWater * .45 + under * .55);

    // suppress moss on bright dry warm sand (beach sand & sandy shore banks above water)
    // and strongly coloured cloth, painted signs and banners (blue/cyan/purple or vivid red/orange)
    float luma = dot(colour.rgb, float3(.299, .587, .114));
    float warmSand = saturate((colour.r - colour.b) * 3.8) * smoothstep(.30, .54, luma) * smoothstep(.42, .82, up) * (1.0 - under);
    float lowBeachSand = _FoliageWater.y > .5 ? smoothstep(.45, .85, up) * (1.0 - smoothstep(4.0, 22.0, v.world.y - _FoliageWater.x)) * (1.0 - under) * smoothstep(.28, .48, luma) : 0.0;
    float cMax = max(colour.r, max(colour.g, colour.b));
    float cMin = min(colour.r, min(colour.g, colour.b));
    float cSat = (cMax - cMin) / max(cMax, 1e-4);
    float blueSign = smoothstep(.06, .16, colour.b - colour.g) * smoothstep(.20, .38, cSat);
    float vividRed = smoothstep(.14, .28, colour.r - colour.g) * smoothstep(.42, .62, cSat);
    float paintKeep = 1.0 - saturate(max(blueSign, vividRed)) * (1.0 - under);
    float sandKeep = (1.0 - saturate(max(warmSand, lowBeachSand))) * paintKeep;

    // shade factor: faces turned away from the main light gather damper moss and lichen
    float shade = saturate(.55 - dot(n, _FoliageLight.xyz) * .55);

    // multi-scale organic noise (world units: 10 units = 1 metre)
    float macro = FloraFbm(v.world * .038);
    float detail = FloraNoise3(v.world * .24 + macro * 2.2);
    float micro = FloraNoise3(v.world * .95);
    float heightFactor = lerp(1.0, 1.0 - smoothstep(12.0, 160.0, max(heightAboveFloor, 0.0)) * .55, _FloraMossParams.z);

    // 1. Velvety moss on up-facing rocks, ledges, roofs, and damp bases (and wet sea-moss under water)
    float slopeMoss = smoothstep(.22, .72, up) + smoothstep(-.08, .35, up) * shade * .45;
    float mossField = macro * .72 + detail * .28 + damp * .18 + heightFactor * .10 - .52;
    float mossMask = smoothstep(.02, .26, mossField) * saturate(slopeMoss) * walkExclude * sandKeep;
    mossMask = saturate(mossMask * lerp(.75, 1.05, damp) * (1.0 + under * .35));

    // 2. Crusty pale lichen colonies on steep rock faces, cliffs, stone masonry, and tree bark (above water)
    float slopeLichen = smoothstep(-.18, .12, up) * (1.0 - smoothstep(.52, .86, up));
    float spots = FloraNoise3(v.world * .13 + 31.7) * .62 + FloraNoise3(v.world * .48 + 11.3) * .38;
    float lichenMask = smoothstep(.56, .73, spots + shade * .10 + macro * .08) * slopeLichen * (1.0 - under) * walkExclude * sandKeep * (1.0 - mossMask * .82);

    // natural moss & lichen colours respecting the room's painted lighting (luma)
    float lit = clamp(luma * 1.15 + .07, .05, 1.15);
    float3 dryMossCol = lerp(float3(.18, .33, .10), float3(.32, .45, .14), detail * .7 + micro * .3);
    float3 wetMossCol = lerp(float3(.08, .26, .14), float3(.16, .38, .20), detail * .6 + micro * .4);
    float3 mossCol = lerp(dryMossCol, wetMossCol, saturate(under * .85 + nearWater * .45)) * lit * (.82 + .32 * micro);
    // pale sage-green / warm yellow-grey crustose lichen
    float3 lichenCol = lerp(float3(.54, .60, .44), float3(.68, .66, .42), detail) * lit * (.88 + .22 * micro);

    // subtle darkened damp halo just outside moss edges (crevice grounding)
    float dampEdge = smoothstep(-.06, .08, mossField) * (1.0 - mossMask) * saturate(slopeMoss) * walkExclude * sandKeep * .18;
    float3 result = colour.rgb * (1.0 - dampEdge);
    result = lerp(result, mossCol, mossMask * .72 * strength * fogVis);
    result = lerp(result, lichenCol, lichenMask * .62 * strength * fogVis);
    return float4(saturate(result), colour.a);
}
