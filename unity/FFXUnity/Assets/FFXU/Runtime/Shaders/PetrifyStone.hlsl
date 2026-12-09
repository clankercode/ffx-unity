// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B193, petrify-look): game HSVPass colour transform (both looks) and
// Remastered procedural rough/cracked stone surface for petrified fighters.

#ifndef FFXU_PETRIFY_STONE_HLSL
#define FFXU_PETRIFY_STONE_HLSL

// Exact HD game PhyreChrLitShader HSVPass colour transform on the sampled texture.
// Active when hsvScale.w >= 0 (game initializes/clears to (0, 0, 0, -1)).
float3 FfxuApplyGameHsv(float3 rgb, float4 hsvScale)
{
    if (hsvScale.w < 0.0) return rgb;
    float minC = min(rgb.r, min(rgb.g, rgb.b));
    float maxC = max(rgb.r, max(rgb.g, rgb.b));
    float v = maxC;
    float s = v > 1e-6 ? (v - minC) / v : 0.0;
    float newS = saturate(s + hsvScale.y * (1.0 / 256.0));
    float newV = saturate(v + hsvScale.z * (1.0 / 256.0));
    float sRatio = s > 1e-6 ? (newS / s) : 0.0;
    float3 outRgb = v > 1e-6 ? ((rgb - v) * sRatio + v) * (newV / v) : newV.xxx;
    return saturate(outRgb);
}

float3 FfxuStoneHash3(float3 p)
{
    p = frac(p * float3(0.1031, 0.1030, 0.0973));
    p += dot(p, p.yxz + 33.33);
    return frac((p.xxy + p.yxx) * p.zyx);
}

float FfxuStoneValueNoise(float3 p)
{
    float3 i = floor(p);
    float3 f = frac(p);
    f = f * f * (3.0 - 2.0 * f);

    float n000 = FfxuStoneHash3(i + float3(0, 0, 0)).x;
    float n100 = FfxuStoneHash3(i + float3(1, 0, 0)).x;
    float n010 = FfxuStoneHash3(i + float3(0, 1, 0)).x;
    float n110 = FfxuStoneHash3(i + float3(1, 1, 0)).x;
    float n001 = FfxuStoneHash3(i + float3(0, 0, 1)).x;
    float n101 = FfxuStoneHash3(i + float3(1, 0, 1)).x;
    float n011 = FfxuStoneHash3(i + float3(0, 1, 1)).x;
    float n111 = FfxuStoneHash3(i + float3(1, 1, 1)).x;

    float nx00 = lerp(n000, n100, f.x);
    float nx10 = lerp(n010, n110, f.x);
    float nx01 = lerp(n001, n101, f.x);
    float nx11 = lerp(n011, n111, f.x);
    float nxy0 = lerp(nx00, nx10, f.y);
    float nxy1 = lerp(nx01, nx11, f.y);
    return lerp(nxy0, nxy1, f.z);
}

// 3D Voronoi F2 - F1 edge distance for light organic stone cracks (19-tap local neighbourhood
// is overkill; standard 3x3x3 cell search is 27 hash evaluations only on petrified pixels).
float FfxuStoneCrackEdge(float3 p)
{
    float3 i = floor(p);
    float3 f = frac(p);
    float d1 = 8.0;
    float d2 = 8.0;
    [unroll]
    for (int z = -1; z <= 1; z++)
    {
        [unroll]
        for (int y = -1; y <= 1; y++)
        {
            [unroll]
            for (int x = -1; x <= 1; x++)
            {
                float3 cell = float3(x, y, z);
                float3 rnd = FfxuStoneHash3(i + cell);
                float3 diff = cell + (0.15 + 0.70 * rnd) - f;
                float d = dot(diff, diff);
                if (d < d1)
                {
                    d2 = d1;
                    d1 = d;
                }
                else if (d < d2)
                {
                    d2 = d;
                }
            }
        }
    }
    return sqrt(d2) - sqrt(d1);
}

// Remastered stone surface: computes perturbed stone normal, limestone albedo, and crack cavity factor.
// Only called when stoneParams.x > 1e-4 (always 0 in Classic and on non-petrified characters).
void FfxuStoneSurface(
    float3 localPos,
    float3 worldPos,
    float3 baseNormal,
    float4 stoneParams,
    inout float3 albedo,
    out float3 outNormal,
    out float crackCavity)
{
    float stoneW = saturate(stoneParams.x);
    float crackStrength = saturate(stoneParams.y);
    float invScale = max(stoneParams.z, 0.05);
    float seed = stoneParams.w;

    float3 sp = localPos * invScale + float3(seed * 7.13, seed * 3.71, seed * 5.29);

    // Multi-octave mineral grain: coarse limestone blotches + medium grit + fine sandstone pores.
    float coarse = FfxuStoneValueNoise(sp * 0.42);
    float medium = FfxuStoneValueNoise(sp * 1.65 + float3(11.3, 5.7, 2.9));
    float fine = FfxuStoneValueNoise(sp * 4.80 + float3(3.1, 17.4, 9.2));
    float grain = coarse * 0.45 + medium * 0.35 + fine * 0.20;

    // Lightly cracked surface: warp Voronoi slightly with coarse noise and mask cracks into natural patches.
    float crack = 0.0;
    if (crackStrength > 0.01)
    {
        float3 warp = float3(coarse - 0.5, medium - 0.5, fine - 0.5) * 0.38;
        float edge = FfxuStoneCrackEdge(sp * 0.58 + warp);
        float patchMask = smoothstep(0.28, 0.68, coarse);
        crack = smoothstep(0.056, 0.012, edge) * patchMask * crackStrength;
    }

    // Derivative bump mapping (Mikkelsen surface gradient) for rough chiseled stone + recessed cracks.
    float height = medium * 0.42 + fine * 0.38 - crack * 1.25;
    float3 dPdx = ddx(worldPos);
    float3 dPdy = ddy(worldPos);
    float dHdx = ddx(height);
    float dHdy = ddy(height);
    float3 r1 = cross(dPdy, baseNormal);
    float3 r2 = cross(baseNormal, dPdx);
    float det = dot(dPdx, r1);
    float absDet = abs(det);
    float3 nStone = baseNormal;
    if (absDet > 1e-6)
    {
        float3 surfGrad = (r1 * dHdx + r2 * dHdy) / (det >= 0.0 ? absDet : -absDet);
        float gLen = length(surfGrad);
        if (gLen > 2.2) surfGrad *= (2.2 / gLen);
        nStone = normalize(baseNormal - surfGrad * 0.38);
    }
    outNormal = normalize(lerp(baseNormal, nStone, stoneW));

    // Sculpted weathered limestone grey: preserve character facial/cloth luminance detail,
    // compress extremes into mineral range, add mottled mineral warmth/coolness, darken cracks.
    float luma = dot(albedo, float3(0.299, 0.587, 0.114));
    float stoneLuma = lerp(0.16, 0.78, pow(max(saturate(luma), 1e-6), 0.92));
    stoneLuma *= (0.84 + 0.32 * grain);
    stoneLuma *= lerp(1.0, 0.24, crack);
    float3 mineralTint = lerp(float3(0.84, 0.85, 0.83), float3(0.93, 0.92, 0.89), coarse);
    float3 stoneAlbedo = saturate(stoneLuma * mineralTint);

    albedo = lerp(albedo, stoneAlbedo, stoneW);
    crackCavity = lerp(1.0, 0.70, crack * stoneW);
}

#endif
