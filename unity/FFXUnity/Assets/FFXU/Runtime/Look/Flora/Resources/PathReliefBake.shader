// FFXU (lane R12, kilika-woods; lane B113, relief-strength): runtime GPU normal + height + joint map baker
// from the game's own path texture.
// Pass 0 pre-smooths the luminance to reject high-frequency colour speckle, computes band-pass structural height (B)
// free of slow colour gradients, plus stone-vs-joint height (R) and moss dominance (G).
// Pass 1 computes a coherent multi-scale gradient on the band-pass height with a soft noise-floor dead-zone so
// smooth speckled tiles flatten out while tile joints and embossed reliefs keep crisp normals, emitting RGBA8
// (normal.xy, height, jointMask).
Shader "Hidden/FFXU/Look/PathReliefBake"
{
    Properties
    {
        _MainTex("Source", 2D) = "white" {}
    }
    HLSLINCLUDE
    #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

    TEXTURE2D(_MainTex);
    SAMPLER(sampler_MainTex);
    float4 _MainTex_TexelSize;

    struct Attributes
    {
        float4 positionOS : POSITION;
        float2 uv : TEXCOORD0;
    };

    struct Varyings
    {
        float4 positionCS : SV_POSITION;
        float2 uv : TEXCOORD0;
    };

    Varyings Vert(Attributes i)
    {
        Varyings o;
        o.positionCS = TransformObjectToHClip(i.positionOS.xyz);
        o.uv = i.uv;
        return o;
    }

    float Luma(float3 c) { return dot(c, float3(.299, .587, .114)); }

    float MossDom(float3 c)
    {
        float mx = max(c.r, max(c.g, c.b));
        float mn = min(c.r, min(c.g, c.b));
        float sat = (mx - mn) / max(mx, 1e-4);
        return saturate((c.g - max(c.r * .92, c.b * 1.05)) * 7.0) * saturate((sat - .14) / .18);
    }

    float3 SampleWrapGrad(float2 uv, float2 duvdx, float2 duvdy)
    {
        return SAMPLE_TEXTURE2D_GRAD(_MainTex, sampler_MainTex, frac(uv), duvdx, duvdy).rgb;
    }

    // Pass 0: stone/joint height (R), moss dominance (G), band-pass structural height (B)
    float4 FragHeight(Varyings i) : SV_Target
    {
        float2 uv = i.uv;
        // Continuous unwrapped derivatives prevent frac(uv) wrap discontinuities from selecting top mip levels
        // on mipmapped map textures (ClassicLibrary imports maps with GenerateMipMaps = true).
        float2 duvdx = ddx(uv);
        float2 duvdy = ddy(uv);
        float2 ts = _MainTex_TexelSize.xy;
        float3 c0 = SampleWrapGrad(uv, duvdx, duvdy);
        float l0 = Luma(c0);
        float moss = MossDom(c0);

        // Scale-invariant 9-tap bilinear pre-smooth (r0 ~ 0.65% of tile) to suppress painted grain / colour speckle
        // while keeping tile joints and embossed reliefs sharp across 128..1024px textures.
        float2 r0 = max(ts * 1.5, float2(.0065, .0065));
        float lFine = l0 * .24;
        lFine += (Luma(SampleWrapGrad(uv + float2( r0.x,  r0.y), duvdx, duvdy))
                + Luma(SampleWrapGrad(uv + float2(-r0.x,  r0.y), duvdx, duvdy))
                + Luma(SampleWrapGrad(uv + float2( r0.x, -r0.y), duvdx, duvdy))
                + Luma(SampleWrapGrad(uv + float2(-r0.x, -r0.y), duvdx, duvdy))) * .12;
        lFine += (Luma(SampleWrapGrad(uv + float2( r0.x * 1.4, 0.0), duvdx, duvdy))
                + Luma(SampleWrapGrad(uv + float2(-r0.x * 1.4, 0.0), duvdx, duvdy))
                + Luma(SampleWrapGrad(uv + float2( 0.0,  r0.y * 1.4), duvdx, duvdy))
                + Luma(SampleWrapGrad(uv + float2( 0.0, -r0.y * 1.4), duvdx, duvdy))) * .07;

        // 8-tap local ring (r ~ 3.2% of tile) + 8-tap broad ring (r ~ 8.5% of tile)
        float2 r1 = max(ts * 4.0, float2(.032, .032));
        float2 r2 = max(ts * 10.0, float2(.085, .085));
        float localSum = lFine;
        localSum += Luma(SampleWrapGrad(uv + float2( r1.x,  0.0), duvdx, duvdy));
        localSum += Luma(SampleWrapGrad(uv + float2(-r1.x,  0.0), duvdx, duvdy));
        localSum += Luma(SampleWrapGrad(uv + float2( 0.0,  r1.y), duvdx, duvdy));
        localSum += Luma(SampleWrapGrad(uv + float2( 0.0, -r1.y), duvdx, duvdy));
        localSum += Luma(SampleWrapGrad(uv + float2( r1.x,  r1.y) * .707, duvdx, duvdy));
        localSum += Luma(SampleWrapGrad(uv + float2(-r1.x,  r1.y) * .707, duvdx, duvdy));
        localSum += Luma(SampleWrapGrad(uv + float2( r1.x, -r1.y) * .707, duvdx, duvdy));
        localSum += Luma(SampleWrapGrad(uv + float2(-r1.x, -r1.y) * .707, duvdx, duvdy));
        float meanLocal = localSum * (1.0 / 9.0);

        float broadSum = lFine;
        broadSum += Luma(SampleWrapGrad(uv + float2( r2.x,  0.0), duvdx, duvdy));
        broadSum += Luma(SampleWrapGrad(uv + float2(-r2.x,  0.0), duvdx, duvdy));
        broadSum += Luma(SampleWrapGrad(uv + float2( 0.0,  r2.y), duvdx, duvdy));
        broadSum += Luma(SampleWrapGrad(uv + float2( 0.0, -r2.y), duvdx, duvdy));
        broadSum += Luma(SampleWrapGrad(uv + float2( r2.x,  r2.y) * .707, duvdx, duvdy));
        broadSum += Luma(SampleWrapGrad(uv + float2(-r2.x,  r2.y) * .707, duvdx, duvdy));
        broadSum += Luma(SampleWrapGrad(uv + float2( r2.x, -r2.y) * .707, duvdx, duvdy));
        broadSum += Luma(SampleWrapGrad(uv + float2(-r2.x, -r2.y) * .707, duvdx, duvdy));
        float meanBroad = broadSum * (1.0 / 9.0);

        float dLocal = lFine - meanLocal;
        float dBroad = lFine - meanBroad;
        // Joint/stone height (R): separates raised stone faces from dark/mossy mortar seams
        float hJoint = saturate(.50 + dLocal * 2.2 + dBroad * 1.0 + (lFine - .35) * .45 - moss * .32);
        // Band-pass structural height (B): rejects both fine speckle and slow luminance gradients
        float hStruct = saturate(.50 + dLocal * 1.35 + dBroad * .70 - moss * .16);
        return float4(hJoint, moss, hStruct, 1.0);
    }

    float SampleStruct(float2 uv)
    {
        return SAMPLE_TEXTURE2D_LOD(_MainTex, sampler_MainTex, frac(uv), 0).b;
    }

    float SampleJointH(float2 uv)
    {
        return SAMPLE_TEXTURE2D_LOD(_MainTex, sampler_MainTex, frac(uv), 0).r;
    }

    // Pass 1: coherent gradient on band-pass height with soft noise-floor dead-zone -> normal (RG), height (B), jointMask (A)
    float4 FragRelief(Varyings i) : SV_Target
    {
        float2 uv = i.uv;
        float2 ts = _MainTex_TexelSize.xy;
        float2 d1 = max(ts * 1.5, float2(.0055, .0055));
        float2 d2 = max(ts * 3.5, float2(.013, .013));

        float sL = SampleStruct(uv + float2(-d1.x, 0));
        float sR = SampleStruct(uv + float2( d1.x, 0));
        float sD = SampleStruct(uv + float2(0, -d1.y));
        float sU = SampleStruct(uv + float2(0,  d1.y));
        float sLD = SampleStruct(uv + float2(-d1.x, -d1.y));
        float sRD = SampleStruct(uv + float2( d1.x, -d1.y));
        float sLU = SampleStruct(uv + float2(-d1.x,  d1.y));
        float sRU = SampleStruct(uv + float2( d1.x,  d1.y));

        // Normalised Sobel at d1 + broad central difference at d2 (real joints/embossing add coherently; noise cancels)
        float gx1 = ((sRU + 2.0 * sR + sRD) - (sLU + 2.0 * sL + sLD)) * .125;
        float gy1 = ((sLU + 2.0 * sU + sRU) - (sLD + 2.0 * sD + sRD)) * .125;
        float gx2 = (SampleStruct(uv + float2( d2.x, 0)) - SampleStruct(uv + float2(-d2.x, 0))) * .5;
        float gy2 = (SampleStruct(uv + float2(0,  d2.y)) - SampleStruct(uv + float2(0, -d2.y))) * .5;

        float2 g = float2(gx1 * .60 + gx2 * .40, gy1 * .60 + gy2 * .40);
        float gMag = length(g);
        // Soft noise-floor dead-zone: subtle mottled stone grain (< 0.028) flattens smoothly to 0, while crisp
        // tile joints and embossed/carved shapes (> 0.06) keep clean directional bevels.
        float excess = max(0.0, gMag - .028);
        float gate = smoothstep(.028, .11, gMag);
        float slopeMag = (excess * 4.8) * gate;
        float2 nSlope = gMag > 1e-5 ? (-g * (slopeMag / gMag)) : float2(0.0, 0.0);
        float invLen = rsqrt(dot(nSlope, nSlope) + 1.0);
        float2 nxy = nSlope * invLen;

        // 5-tap smoothed joint height for crevice AO and joint mask
        float4 center = SAMPLE_TEXTURE2D_LOD(_MainTex, sampler_MainTex, frac(uv), 0);
        float hSmooth = (center.r * 4.0
            + SampleJointH(uv + float2(-ts.x, 0)) + SampleJointH(uv + float2(ts.x, 0))
            + SampleJointH(uv + float2(0, -ts.y)) + SampleJointH(uv + float2(0, ts.y))) * .125;
        float moss = center.g;

        float crevice = saturate((.44 - hSmooth) / .24);
        float notStoneTop = 1.0 - saturate((hSmooth - .52) / .14);
        float jointMask = max(crevice, moss * .85) * notStoneTop;

        return float4(nxy.x * .5 + .5, nxy.y * .5 + .5, hSmooth, jointMask);
    }
    ENDHLSL

    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" }
        Cull Off
        ZTest Always
        ZWrite Off
        Pass
        {
            Name "PathHeight"
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment FragHeight
            #pragma target 3.5
            ENDHLSL
        }
        Pass
        {
            Name "PathRelief"
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment FragRelief
            #pragma target 3.5
            ENDHLSL
        }
    }
}
