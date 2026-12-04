// FFXU's caustics field: the light pattern under a rippling water surface, as a function of UV and time.
//
//   #include "Assets/FFXU/Runtime/Look/Caustics/Caustics.hlsl"
//   float light = Caustics(uv, _CausticsTone.w);   // 0..1, bright filaments over a darker field
//
// The surface is a sum of sine waves (two layers of three). Light refracted through it lands at
// p + focus * gradient(height); where neighbouring rays converge, that map folds and the light piles up. The
// brightness is the inverse of the map's area change (its Jacobian determinant), which is closed-form for sines:
// one sin per wave, no texture, no noise, no per-frame randomness. CausticsField.cs builds the wave table from
// CausticsSettings and sets the uniforms below (CausticsField.Apply); its Evaluate mirrors this file line for line.
#ifndef FFXU_CAUSTICS_INCLUDED
#define FFXU_CAUSTICS_INCLUDED

#define FFXU_CAUSTICS_WAVES 6

// xy: wave vector (radians per field unit), z: phase now (CausticsField.Apply puts its clock into it, wrapped to
// one turn, so the sines below get small arguments), w: angular speed (radians per second)
float4 _CausticsWaves[FFXU_CAUSTICS_WAVES];
// xy: the wave's unit direction, z: its curvature weight (amplitude x focus)
float4 _CausticsDirs[FFXU_CAUSTICS_WAVES];
// the slow domain warp's four waves, laid out as _CausticsWaves
float4 _CausticsWarp[4];
// x: warp amount (field units), y: filament width, z: aspect (field width over height)
float4 _CausticsShape;
// x: brightness, y: contrast, w: the time to give Caustics() for the field as it is now: 0 (the clock is in the phases)
float4 _CausticsTone;

float CausticsPhase(float4 wave, float2 p, float time)
{
    return dot(wave.xy, p) + wave.z + wave.w * time;
}

// The field before brightness and contrast, at a point in field units (V spans 0..1, U spans 0..aspect).
float CausticsRaw(float2 p, float time)
{
    float2 q = p;
    q.x += _CausticsShape.x * (sin(CausticsPhase(_CausticsWarp[0], p, time)) + .5 * sin(CausticsPhase(_CausticsWarp[1], p, time)));
    q.y += _CausticsShape.x * (sin(CausticsPhase(_CausticsWarp[2], p, time)) + .5 * sin(CausticsPhase(_CausticsWarp[3], p, time)));
    float hxx = 0, hyy = 0, hxy = 0;
    for (int i = 0; i < FFXU_CAUSTICS_WAVES; i++)
    {
        float3 d = _CausticsDirs[i].xyz;
        float s = d.z * sin(CausticsPhase(_CausticsWaves[i], q, time));
        hxx -= d.x * d.x * s;
        hyy -= d.y * d.y * s;
        hxy -= d.x * d.y * s;
    }
    float det = (1 + hxx) * (1 + hyy) - hxy * hxy;
    float width = _CausticsShape.y;
    return width * rsqrt(det * det + width * width);
}

// The caustics at a UV (0..1 across the field) and a time in seconds: 0..1, bright where the light gathers.
float Caustics(float2 uv, float time)
{
    float v = CausticsRaw(float2(uv.x * _CausticsShape.z, uv.y), time);
    // (v is in 0..1 by construction; the max keeps the compiler's negative-base warning away)
    return saturate(_CausticsTone.x * pow(max(v, 0), _CausticsTone.y));
}

#endif
