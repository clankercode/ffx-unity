// FFXU (lane R12, kilika-woods): runtime GPU normal + height + joint map baker from the game's own path texture.
// Pass 0 computes per-texel height (stones raised, dark joints & moss sunk) and moss mask;
// Pass 1 applies a 3x3 smooth + multi-scale Sobel to emit RGBA8 (normal.xy, height, jointMask).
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

    float3 SampleWrap(float2 uv)
    {
        return SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, frac(uv)).rgb;
    }

    // Pass 0: local-contrast stone height (R) + moss dominance (G)
    float4 FragHeight(Varyings i) : SV_Target
    {
        float2 uv = i.uv;
        float2 ts = _MainTex_TexelSize.xy;
        float3 c0 = SampleWrap(uv);
        float l0 = Luma(c0);
        float moss = MossDom(c0);

        // 8-tap ring at r ~ 5% of tile + 8-tap broad ring at r ~ 12% of tile (scale-invariant across 256..1024px)
        float2 r1 = max(ts * 4.0, float2(.032, .032));
        float2 r2 = max(ts * 10.0, float2(.085, .085));
        float localSum = l0;
        localSum += Luma(SampleWrap(uv + float2( r1.x,  0.0)));
        localSum += Luma(SampleWrap(uv + float2(-r1.x,  0.0)));
        localSum += Luma(SampleWrap(uv + float2( 0.0,  r1.y)));
        localSum += Luma(SampleWrap(uv + float2( 0.0, -r1.y)));
        localSum += Luma(SampleWrap(uv + float2( r1.x,  r1.y) * .707));
        localSum += Luma(SampleWrap(uv + float2(-r1.x,  r1.y) * .707));
        localSum += Luma(SampleWrap(uv + float2( r1.x, -r1.y) * .707));
        localSum += Luma(SampleWrap(uv + float2(-r1.x, -r1.y) * .707));
        float meanLocal = localSum * (1.0 / 9.0);

        float broadSum = l0;
        broadSum += Luma(SampleWrap(uv + float2( r2.x,  0.0)));
        broadSum += Luma(SampleWrap(uv + float2(-r2.x,  0.0)));
        broadSum += Luma(SampleWrap(uv + float2( 0.0,  r2.y)));
        broadSum += Luma(SampleWrap(uv + float2( 0.0, -r2.y)));
        broadSum += Luma(SampleWrap(uv + float2( r2.x,  r2.y) * .707));
        broadSum += Luma(SampleWrap(uv + float2(-r2.x,  r2.y) * .707));
        broadSum += Luma(SampleWrap(uv + float2( r2.x, -r2.y) * .707));
        broadSum += Luma(SampleWrap(uv + float2(-r2.x, -r2.y) * .707));
        float meanBroad = broadSum * (1.0 / 9.0);

        float rel = (l0 - meanLocal) * 2.4 + (l0 - meanBroad) * 1.1;
        float h = saturate(.50 + rel + (l0 - .35) * .55 - moss * .32);
        return float4(h, moss, 0.0, 1.0);
    }

    float SampleH(float2 uv)
    {
        return SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, frac(uv)).r;
    }

    // Pass 1: smoothed height + multi-scale Sobel normal (RG) + height (B) + jointMask (A)
    float4 FragRelief(Varyings i) : SV_Target
    {
        float2 uv = i.uv;
        float2 d1 = _MainTex_TexelSize.xy;
        float2 d2 = d1 * 2.5;
        float2 d3 = d1 * 5.0;

        float hC = SampleH(uv);
        float hL = SampleH(uv + float2(-d1.x, 0));
        float hR = SampleH(uv + float2( d1.x, 0));
        float hD = SampleH(uv + float2(0, -d1.y));
        float hU = SampleH(uv + float2(0,  d1.y));
        float hLD = SampleH(uv + float2(-d1.x, -d1.y));
        float hRD = SampleH(uv + float2( d1.x, -d1.y));
        float hLU = SampleH(uv + float2(-d1.x,  d1.y));
        float hRU = SampleH(uv + float2( d1.x,  d1.y));

        float hSmooth = (hC * 4.0 + (hL + hR + hD + hU) * 2.0 + hLD + hRD + hLU + hRU) * (1.0 / 16.0);
        float moss = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, frac(uv)).g;

        // Multi-scale height gradient: fine stone bevel + medium block edge + broad slab slope
        float gx1 = (hRU + 2.0 * hR + hRD) - (hLU + 2.0 * hL + hLD);
        float gy1 = (hLU + 2.0 * hU + hRU) - (hLD + 2.0 * hD + hRD);
        float gx2 = SampleH(uv + float2( d2.x, 0)) - SampleH(uv + float2(-d2.x, 0));
        float gy2 = SampleH(uv + float2(0,  d2.y)) - SampleH(uv + float2(0, -d2.y));
        float gx3 = SampleH(uv + float2( d3.x, 0)) - SampleH(uv + float2(-d3.x, 0));
        float gy3 = SampleH(uv + float2(0,  d3.y)) - SampleH(uv + float2(0, -d3.y));

        float nx = -(gx1 * .65 + gx2 * 1.45 + gx3 * .95);
        float ny = -(gy1 * .65 + gy2 * 1.45 + gy3 * .95);
        float invLen = rsqrt(nx * nx + ny * ny + 1.0);
        float2 nxy = float2(nx, ny) * invLen;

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
