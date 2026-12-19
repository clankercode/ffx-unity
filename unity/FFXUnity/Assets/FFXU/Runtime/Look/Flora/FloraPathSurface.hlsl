// Lane R12 (kilika-woods): paved and overgrown path relief shader (normal map + 2-step parallax + crevice AO).
// Includes ClassicSurface.hlsl untouched (Vert, SeeThroughClip, FfxuMapShadow, Fog, Curve, OutputColour) and
// computes a screen-space cotangent frame so normal mapping aligns 1:1 with the painted paving stones even when
// map meshes have no vertex tangents.
#include "Assets/FFXU/Runtime/Shaders/ClassicSurface.hlsl"
#include "Assets/FFXU/Runtime/Look/Foliage/Foliage.hlsl"

TEXTURE2D(_PathRelief); SAMPLER(sampler_PathRelief);
// per material (_PathReliefScale, in ClassicSurface.hlsl's UnityPerMaterial for the SRP Batcher, lane B558): x normal
// strength, y parallax UV scale, z crevice AO strength, w specular sheen
// global: x path detail master toggle/strength (0 off .. 1 on), yzw unused
float4 _FloraPathParams;

Varyings PathVert(Attributes i)
{
    return Vert(i);
}

float4 PathDepthFrag(Varyings v) : SV_Target
{
    SeeThroughClip(v.world, v.clip);
    return 0;
}

// Screen-space tangent basis (T along +u, B along +v) invariant to Vulkan/GL Y-flip and mirrored UVs.
void PathTangentFrame(float3 worldPos, float3 N, float2 uv, out float3 T, out float3 B, out float valid)
{
    float3 dp1 = ddx(worldPos);
    float3 dp2 = ddy(worldPos);
    float2 duv1 = ddx(uv);
    float2 duv2 = ddy(uv);
    float det = duv1.x * duv2.y - duv1.y * duv2.x;
    valid = step(1e-10, abs(det));
    float invDet = valid > .5 ? rcp(det) : 0.0;
    float3 tRaw = (dp1 * duv2.y - dp2 * duv1.y) * invDet;
    float3 bRaw = (dp2 * duv1.x - dp1 * duv2.x) * invDet;
    tRaw -= N * dot(tRaw, N);
    bRaw -= N * dot(bRaw, N);
    float tSq = dot(tRaw, tRaw);
    float bSq = dot(bRaw, bRaw);
    valid *= step(1e-10, tSq) * step(1e-10, bSq);
    T = tSq > 1e-10 ? tRaw * rsqrt(tSq) : float3(1, 0, 0);
    B = bSq > 1e-10 ? bRaw * rsqrt(bSq) : float3(0, 0, 1);
}

float4 PathFrag(Varyings v) : SV_Target
{
    SeeThroughClip(v.world, v.clip);
    float master = _FloraPathParams.x;
    if (master <= .001) return Frag(v);

    float depth = -TransformWorldToView(v.world).z;
    float2 uv = v.uv.xy;
#if FFX_UV_ANIM
    uv += Scroll(_Scroll.xy);
#endif

    // Distance fade so distant ground blends seamlessly into the horizon without shimmering
    float distFade = 1.0 - smoothstep(140.0, 260.0, depth);
    float parallaxFade = 1.0 - smoothstep(95.0, 185.0, depth);
    float3 N = normalize(v.normal);
    // Keep relief on up-facing path surfaces (steep side curbs fade gently)
    float upFade = smoothstep(.35, .72, N.y);
    float effect = master * distFade * upFade;

    float3 T, B;
    float frameValid;
    PathTangentFrame(v.world, N, uv, T, B, frameValid);
    effect *= frameValid;

    float2 uvFinal = uv;
    float4 rel = SAMPLE_TEXTURE2D(_PathRelief, sampler_PathRelief, uv);

    // 2-step height parallax offset (raised stones shift toward camera, sunk joints recede)
    float pScale = _PathReliefScale.y * parallaxFade * effect;
    if (pScale > .0002)
    {
        float3 V = normalize(GetCameraPositionWS() - v.world);
        float3 vT = float3(dot(V, T), dot(V, B), dot(V, N));
        float2 viewSlope = vT.xy / max(abs(vT.z), .42);
        // Clamp grazing offset so steep views never stretch a tile
        float slopeLen = length(viewSlope);
        if (slopeLen > 1.8) viewSlope *= (1.8 / slopeLen);
        float2 uv1 = uv + viewSlope * ((rel.b - .50) * pScale);
        float h1 = SAMPLE_TEXTURE2D(_PathRelief, sampler_PathRelief, uv1).b;
        uvFinal = lerp(uv, uv1, .5) + viewSlope * ((h1 - .50) * pScale * .5);
        rel = SAMPLE_TEXTURE2D(_PathRelief, sampler_PathRelief, uvFinal);
    }

    float4 c = SAMPLE_TEXTURE2D(_Tex, sampler_Tex, uvFinal);
#if FFX_ALPHA_TEST
    clip(c.a - _AlphaThreshold);
#endif
    c *= v.colour * _MaterialColour;
    c.rgb *= 1.0 + _Emissiveness.rgb;

    float3 Nw = N;
    if (effect > .001)
    {
        float2 nxy = (rel.rg * 2.0 - 1.0) * (_PathReliefScale.x * effect);
        Nw = normalize(T * nxy.x + B * nxy.y + N);

        float height = rel.b;
        float joint = rel.a;

        // Scene key light direction (prefer R7 shadow light when shadows are active, else room's key light)
        float3 L = _FoliageLight.xyz;
#if FFXU_SHADOWS
        float shadowVis = (_FfxuShadow.y > .5 && _FfxuShadow.x > 0) ? FfxuShadow(v.world) : 1.0;
        if (_FfxuShadow.y > .5 && dot(_FfxuShadowToLight.xyz, _FfxuShadowToLight.xyz) > .1)
            L = normalize(_FfxuShadowToLight.xyz);
#else
        float shadowVis = 1.0;
#endif
        L = normalize(L);

        // Relative Lambertian bevel relief around flat N.L so painted lighting brightness stays faithful. The bumped
        // N.L is taken from the unnormalised perturbation (flat N.L plus the slope terms): it is linear in the relief's
        // zero-mean slopes, so the path's average brightness stays the painted one. The normalised normal's N.L
        // shrinks by 1/sqrt(1 + slope^2) everywhere and darkened every paved texel by ~10% (review, klyt00 -18%).
        float ndlFlat = max(dot(N, L), .18);
        float ndlBump = max(ndlFlat + nxy.x * dot(T, L) + nxy.y * dot(B, L), .02);
        float reliefRatio = clamp(ndlBump / ndlFlat, .54, 1.48);
        // Damp direct sunlit bevel catch inside real-time shadows while retaining soft ambient shaping
        float litRelief = lerp(1.0, reliefRatio, (.28 + .72 * shadowVis) * effect);

        // Sunk mortar joint & stone-edge crevice ambient occlusion
        float creviceMask = smoothstep(.50, .14, height) * (.45 + .55 * joint);
        float creviceAO = lerp(1.0, 1.0 - _PathReliefScale.z, creviceMask * effect);

        c.rgb *= litRelief * creviceAO;

        // Subtle damp-stone bevel highlight on raised stone faces (never inside joints or deep shadow)
        float3 V = normalize(GetCameraPositionWS() - v.world);
        float3 H = normalize(L + V);
        float spec = pow(saturate(dot(Nw, H)), 24.0) * smoothstep(.46, .80, height) * (1.0 - joint)
            * shadowVis * _PathReliefScale.w * _FoliageLight.w * effect;
        float luma = dot(c.rgb, float3(.299, .587, .114));
        c.rgb += float3(1.02, 1.00, .94) * (spec * saturate(luma * 2.0 + .15));
    }

    if (_ShadowReceive > .5) c.rgb *= FfxuMapShadow(c.rgb, v.world, Nw);
#if FFX_FOG
    c.rgb = Fog(c.rgb, depth);
#endif
    c.rgb = Curve(c.rgb * _ffx_colour_scale);
#if FFX_PREMUL
    if (_ffx_linear_out > .5) { float a = max(c.a, 1e-4); c.rgb = OutputColour(c.rgb / a) * a; }
#else
    c.rgb = OutputColour(c.rgb);
#endif
    return saturate(c);
}
