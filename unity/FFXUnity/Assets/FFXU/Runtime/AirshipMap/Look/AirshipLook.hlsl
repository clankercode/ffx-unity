// FFXU (lane B463b, airship-map-design): shared pieces of the look shaders: the field texture (R display height,
// G signed coast distance in stage units, B baked sun, A contact shade), value noise for paper and ink wobble, a
// screen-space line coverage helper (lines stay one width in pixels at any distance) and the stage's light.
#ifndef FFXU_AIRSHIP_LOOK_INCLUDED
#define FFXU_AIRSHIP_LOOK_INCLUDED

TEXTURE2D(_Field);
SAMPLER(sampler_Field);

// The look's shared state: real globals (Shader.SetGlobal*, named _Airship* so nothing else reads them), set once per
// look by LookStage (the pixel scale and the pins every frame). Per-material values live in each shader's
// UnityPerMaterial block: the pipeline's SRP Batcher draws materials of one shader back to back and keeps only that
// block per material, so a material value declared out here takes another material's (round 1: the sea card drew as
// the table under the table's own box shadow).
float4 _AirshipFieldTexel;   // 1/N, 1/N, N, N
float4 _AirshipSunDir;       // world direction toward the sun (xyz)
float4 _AirshipKeyColour;    // linear rgb: the sun's tint
float4 _AirshipFillColour;   // linear rgb: the sky's (shadow side) tint
float _AirshipStageSize;
float _AirshipPxScale;       // screen height / 1080: line widths in 1080p pixels

float4 SampleField(float2 uv)
{
    return SAMPLE_TEXTURE2D_LOD(_Field, sampler_Field, uv, 0);
}

float2 StageToUv(float3 positionWS)
{
    return positionWS.xz / _AirshipStageSize + 0.5;
}

float Hash21(float2 p)
{
    p = frac(p * float2(123.34, 456.21));
    p += dot(p, p + 45.32);
    return frac(p.x * p.y);
}

float ValueNoise(float2 p)
{
    float2 i = floor(p), f = frac(p);
    float2 u = f * f * (3.0 - 2.0 * f);
    float a = Hash21(i), b = Hash21(i + float2(1, 0)), c = Hash21(i + float2(0, 1)), d = Hash21(i + float2(1, 1));
    return lerp(lerp(a, b, u.x), lerp(c, d, u.x), u.y);
}

float Fbm(float2 p)
{
    float v = 0.0, a = 0.5;
    for (int o = 0; o < 4; o++)
    {
        v += a * ValueNoise(p);
        p = p * 2.03 + float2(17.1, 9.7);
        a *= 0.5;
    }
    return v;
}

// Coverage of a line of half-width `halfPx` pixels centred where `d` (any smooth field) is 0.
float LineCover(float d, float halfPx)
{
    float w = max(fwidth(d), 1e-5);
    return saturate(halfPx + 0.5 - abs(d) / w);
}

// Coverage of lines repeating every 1 unit of the smooth field x (at its integers), `halfPx` pixels each side. The
// derivative is taken of x itself, never of frac(x), so the wrap draws no false line.
float PeriodicLine(float x, float halfPx)
{
    float d = abs(frac(x + 0.5) - 0.5);
    float w = max(fwidth(x), 1e-5);
    return saturate(halfPx + 0.5 - d / w);
}

// Coverage of the region d >= 0 with an anti-aliased edge one pixel wide.
float EdgeCover(float d)
{
    float w = max(fwidth(d), 1e-5);
    return saturate(d / w + 0.5);
}

// d in screen pixels (signed distance / its screen rate).
float InPixels(float d)
{
    return d / max(fwidth(d), 1e-5);
}

// Display height's slope normal in stage space, from the field texture (relief = stage units per unit of height).
float3 FieldNormal(float2 uv, float relief)
{
    float2 t = _AirshipFieldTexel.xy;
    float hl = SampleField(uv - float2(t.x, 0)).r, hr = SampleField(uv + float2(t.x, 0)).r;
    float hd = SampleField(uv - float2(0, t.y)).r, hu = SampleField(uv + float2(0, t.y)).r;
    float cell = _AirshipStageSize * t.x;
    float dx = (hr - hl) * relief / (2.0 * cell), dz = (hu - hd) * relief / (2.0 * cell);
    return normalize(float3(-dx, 1.0, -dz));
}

// Warm key and cool fill: lambert on the key, a sky term on the rest, the baked sun as the cast shadow.
float3 StageLight(float3 n, float sunVisible, float contact)
{
    float3 l = normalize(_AirshipSunDir.xyz);
    float key = saturate(dot(n, l)) * sunVisible;
    float sky = saturate(n.y * 0.5 + 0.5);
    return (_AirshipFillColour.rgb * (0.55 + 0.45 * sky) + _AirshipKeyColour.rgb * key) * contact;
}

// Map pins' cast shadows, worked out on the surface that receives them (a shadow quad would float over the terraced
// cards). Each pin is a needle from its foot to its head's centre; the part above the receiving point is projected along
// the sun onto the point's own height, a sphere at the head. Penumbra grows with the caster's height (the sun's size).
// 12 slots (LookDiorama.MaxPins): the world has 9 places.
float4 _AirshipPinFoot[12];       // xyz world
float4 _AirshipPinHead[12];       // xyz world: the head's centre
float _AirshipPinCount;
float4 _AirshipPinShadow;         // x needle radius, y head radius, z strength (of the key light taken away)

float SegmentDistance(float2 p, float2 a, float2 b, out float h)
{
    float2 pa = p - a, ba = b - a;
    h = saturate(dot(pa, ba) / max(dot(ba, ba), 1e-6));
    return length(pa - ba * h);
}

// 1 in the sun, lower in a pin's shadow (multiplies the baked sun visibility).
float PinShadow(float3 p)
{
    int n = (int)(_AirshipPinCount + 0.5);
    if (n <= 0) return 1.0;
    float3 l = normalize(_AirshipSunDir.xyz);
    float2 u = normalize(l.xz + float2(1e-5, 0.0));
    float2 v = float2(-u.y, u.x);
    float lit = 1.0;
    [loop] for (int i = 0; i < 12; i++)
    {
        if (i >= n) break;
        float3 f = _AirshipPinFoot[i].xyz, hd = _AirshipPinHead[i].xyz;
        if (hd.y <= p.y + 1e-3) continue;
        float t0 = saturate((p.y - f.y) / max(hd.y - f.y, 1e-4));
        float3 a3 = lerp(f, hd, t0);
        float2 a = a3.xz - l.xz * (a3.y - p.y) / l.y;
        float2 b = hd.xz - l.xz * (hd.y - p.y) / l.y;
        float h;
        float d = SegmentDistance(p.xz, a, b, h);
        float rise = lerp(a3.y, hd.y, h) - p.y;
        float pen = 0.02 + rise * 0.035;
        float needle = 1.0 - smoothstep(_AirshipPinShadow.x - pen, _AirshipPinShadow.x + pen, d);
        // the head's shadow: an ellipse stretched along the sun's way by 1 / sin(elevation)
        float2 q = p.xz - b;
        float dh = length(float2(dot(q, u) * l.y, dot(q, v)));
        float penH = 0.02 + (hd.y - p.y) * 0.035;
        float head = 1.0 - smoothstep(_AirshipPinShadow.y - penH, _AirshipPinShadow.y + penH, dh);
        lit *= 1.0 - _AirshipPinShadow.z * max(needle * 0.85, head);
    }
    return lit;
}

// Half an 8-bit step of noise, added in sRGB terms (the target's own steps), keeps gradients from banding without
// graining the darks (a linear-space step is many sRGB steps there).
float3 Dither(float3 c, float2 screenPx)
{
    float n = Hash21(screenPx) + Hash21(screenPx + 0.37) - 1.0;
    float3 s = pow(max(c, 0.0), 1.0 / 2.2) + n * (0.5 / 255.0);
    return pow(max(s, 0.0), 2.2);
}

#endif
