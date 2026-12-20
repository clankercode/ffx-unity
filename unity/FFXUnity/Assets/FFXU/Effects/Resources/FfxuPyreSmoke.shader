// FFXU (lane R1b, pyreflies; B210, pyre-gpu): PyreSmoke, the Smoke pyreflies (Runtime/Effects/Remaster/PyreSmoke.cs).
// One mesh, three submeshes / specialised passes drawn in one render pass:
//   Pass 0 (PyreSmokeRibbon): a ribbon through a pyrefly's trail — swirling smoke filaments, braided strands, motes, wake.
//   Pass 1 (PyreSmokeLight):  the pyrefly itself — white heart, coloured halo, faint cross streak, broken rainbow ring.
//   Pass 2 (PyreSmokeFlash):  the death's bloom at the body's centre.
// Separating the passes keeps Light/Flash free of Smoke's VGPR footprint and branch divergence.
// Colours are display values, as the classic target holds; _PyreGamma 0 (a linear target) converts them.
// 3D value noise from _PyreNoiseTex (the integer hash's exact 16-bit values, baked once on the CPU; corners read
// and blended in float) and the palette from _PyrePalTex (8192x1 half floats) replace the per-pixel integer hashes
// and 4-sin palette evaluations.
Shader "FFXU/Remaster/PyreSmoke"
{
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Transparent" "RenderType"="Transparent" }

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "Assets/FFXU/Runtime/Shaders/RoomSceneryClip.hlsl"

        float _PyreGamma, _PyreTime;
        float4 _PyreNoiseInvSize; // (1/128, 1/16, 1/128, 0)
        float4 _PyrePalScaleOff;  // (palScale, palOff, 0, 0)

        TEXTURE3D(_PyreNoiseTex);
        SAMPLER(sampler_PyreNoiseTex);
        TEXTURE2D(_PyrePalTex);
        SAMPLER(sampler_PyrePalTex);

        struct VIn { float3 pos : POSITION; float4 a : TEXCOORD0; float4 b : TEXCOORD1; float2 c : TEXCOORD2; };

        float Sqr(float x) { return x * x; }

        // 1D thin-film palette on t in [-2, 66] (PyreSmoke.EvalPalette, baked)
        float3 Pal(float t)
        {
            float u = t * _PyrePalScaleOff.x + _PyrePalScaleOff.y;
            return SAMPLE_TEXTURE2D_LOD(_PyrePalTex, sampler_PyrePalTex, float2(u, 0.5), 0).rgb;
        }

        // lane B262: far placed pyreflies warm toward the game's golden-green pyrefly hue at matching luminance;
        // near flies and death bursts pass warm = 0 and keep Pal(t) unchanged.
        float3 PalFar(float t, float warm)
        {
            float3 p = Pal(t);
            return warm > 0.0 ? lerp(p, float3(0.76, 0.72, 0.24), warm) : p;
        }

        // Soft-clipped per primitive so piled light adds up without a hard clip in the 8-bit classic target.
        float4 FinishCol(float3 col)
        {
            col = 1.0 - exp2(-col * 1.58696454); // 1 - exp(-col * 1.1)
            if (_PyreGamma < 0.5) col = pow(max(col, 0.0), 2.2);
            return float4(col, 0.0);
        }
        ENDHLSL

        // ---- Pass 0: Smoke ribbons ---------------------------------------------------------------------------------
        Pass
        {
            Name "PyreSmokeRibbon"
            Blend One One
            ColorMask RGB
            ZWrite Off
            ZTest LEqual
            Cull Off

            HLSLPROGRAM
            #pragma vertex VertSmoke
            #pragma fragment FragSmoke
            #pragma target 3.5

            // fp: how far a pixel reaches in the smoke's noise coordinates (along, across), smooth over the ribbon.
            // Review of B210: fade's pow(1 - share, 0.95) and spread's pow(share, 0.6) stay per pixel, as before; made
            // per vertex they were interpolated linearly across a segment and moved the strands (up to ~200/255 at a
            // strand's core near the light).
            struct VOutSmoke { float4 cs : SV_POSITION; float4 a : TEXCOORD0; float4 b : TEXCOORD1; float3 fp : TEXCOORD2; };

            VOutSmoke VertSmoke(VIn v)
            {
                VOutSmoke o;
                o.cs = TransformWorldToHClip(v.pos);
                o.a = v.a; o.b = v.b;
                // world units a pixel spans at this depth
                // abs: on Vulkan/D3D an intermediate target's projection is flipped and m11 is negative (ClassicSurface.hlsl:69)
                float wpp = 2.0 * o.cs.w / (abs(UNITY_MATRIX_P[1][1]) * _ScreenParams.y);
                o.fp = float3(3.1 * v.c.x * wpp, 1.6 * wpp / max(v.b.w, 1e-4), v.c.y);
                return o;
            }

            // C2 quintic 3D value noise: the 8 corner values fetched exactly (R16G16_UNorm, the hash's own 16-bit halves)
            // and blended here in float, as the old integer-hash ValNoise did. Review of B210: a hardware-filtered
            // sample (8-bit filter weights, R8 values) stepped the thin caustic filaments, which sit on iso-lines of
            // this noise, into visible stairs and grain.
            float2 Corner2(int3 c) { return LOAD_TEXTURE3D(_PyreNoiseTex, int3(c.x & 127, c.y & 15, c.z & 127)).rg * 2.0 - 1.0; }
            float Corner(int3 c) { return LOAD_TEXTURE3D(_PyreNoiseTex, int3(c.x & 127, c.y & 15, c.z & 127)).r * 2.0 - 1.0; }

            float2 ValNoise2(float3 p)
            {
                float3 i = floor(p), f = p - i;
                int3 c = (int3)i;
                float3 u = f * f * f * (f * (f * 6.0 - 15.0) + 10.0);
                float2 x0 = lerp(lerp(Corner2(c), Corner2(c + int3(1, 0, 0)), u.x),
                                 lerp(Corner2(c + int3(0, 1, 0)), Corner2(c + int3(1, 1, 0)), u.x), u.y);
                float2 x1 = lerp(lerp(Corner2(c + int3(0, 0, 1)), Corner2(c + int3(1, 0, 1)), u.x),
                                 lerp(Corner2(c + int3(0, 1, 1)), Corner2(c + int3(1, 1, 1)), u.x), u.y);
                return lerp(x0, x1, u.z);
            }

            float ValNoise(float3 p)
            {
                float3 i = floor(p), f = p - i;
                int3 c = (int3)i;
                float3 u = f * f * f * (f * (f * 6.0 - 15.0) + 10.0);
                float x0 = lerp(lerp(Corner(c), Corner(c + int3(1, 0, 0)), u.x),
                                lerp(Corner(c + int3(0, 1, 0)), Corner(c + int3(1, 1, 0)), u.x), u.y);
                float x1 = lerp(lerp(Corner(c + int3(0, 0, 1)), Corner(c + int3(1, 0, 1)), u.x),
                                lerp(Corner(c + int3(0, 1, 1)), Corner(c + int3(1, 1, 1)), u.x), u.y);
                return lerp(x0, x1, u.z);
            }

            // 2-octave fbm band-limited by the pixel footprint fp (review of B210: no visibility gate on octave 1; the
            // filaments are iso-lines of n, so dropping it where they are faint moved them and left a seam)
            float ValFbm2(float3 p, float fp, float keep0)
            {
                float s = 0.5 * ValNoise(p) * keep0;
                float keep1 = saturate(1.6 - fp * 6.09);
                [branch] if (keep1 > 0.0)
                {
                    p = float3(0.80 * p.x - 0.60 * p.z, p.y, 0.60 * p.x + 0.80 * p.z) * 2.03 + float3(5.1, 1.7, 9.3);
                    s += 0.25 * ValNoise(p) * keep1;
                }
                return s;
            }

            void EvalStrand(int j, float seed713, float made, float share, float acrossWarp, float spread08,
                float spread08InvFa, float invFa, float fm, float wpx, float norm, float palBase, float farWarm,
                float cut, float add, float fe, inout float3 col)
            {
                float sj = frac(seed713 + j * 0.618034);
                float rate = 5.0 + 5.0 * frac(sj * 3.7);
                float keep = saturate(1.3 - rate * fm * 2.5);
                float ang = 0.0;
                float cosA = 0.0;
                if (keep > 0.0)
                {
                    ang = 6.2832 * sj + rate * made
                        + (2.0 + 2.5 * frac(sj * 9.1)) * share * ((j & 1) ? -1.0 : 1.0);
                    cosA = cos(ang);
                }
                float d = abs(acrossWarp - spread08 * cosA * keep) * invFa;
                float wj = wpx + (1.0 - keep) * spread08InvFa;
                [branch] if (d < wj * cut + add)
                {
                    float invWj = 1.0 / wj;
                    float dw = d * invWj;
                    float facing = keep > 0.0 ? lerp(0.75, 0.55 + 0.45 * sin(ang), keep) : 0.75;
                    float strand = (exp2(-1.44269504 * dw * dw) + 0.18 * exp2(-0.57707802 * dw)) * (wpx * invWj);
                    float dw3 = d / (wj * 2.5 + 2.0);
                    if (dw3 < 2.6) strand += 0.08 * exp2(-1.44269504 * dw3 * dw3);
                    if (strand > 0.004)
                        col += PalFar(palBase + 0.17 * j, farWarm) * (strand * norm * facing);
                }
            }

            // Single-point integer hash for the sparse twinkling motes.
            uint HashMote(uint3 p)
            {
                uint h = p.x * 1597334677u ^ p.y * 3812015801u ^ p.z * 2798796415u;
                h = (h ^ (h >> 15)) * 0x2c1b3c6du;
                h ^= h >> 12; h *= 0x297a2d39u; h ^= h >> 15;
                return h;
            }

            float4 FragSmoke(VOutSmoke i) : SV_Target
            {
                RoomSceneryClip(i.cs);
                float4 a = i.a, b = i.b;
                float across = clamp(a.x / max(b.w, 1e-6), -1.0, 1.0), share = a.y, made = a.z;
                float hue = b.x, seed = b.y, lit = b.z;
                float t = _PyreTime;

                float fade = pow(saturate(1.0 - share), 0.95) * saturate(share * 40.0 + 0.25) * lit;
                float edges = Sqr(smoothstep(1.0, 0.25, abs(across)));
                float fe = fade * edges;
                if (fe < 0.004) return 0;

                float2 fpv = i.fp.xy;
                float farWarm = i.fp.z;
                float spread = 0.6 * pow(share, 0.6);
                float fa = max(fpv.y * (1.0 / 1.6), 1e-4), fm = max(fpv.x * (1.0 / 3.1), 1e-6);
                float invFa = 1.0 / fa;
                float3 p = float3(made * 3.1 + seed * 41.0, across * (1.1 + 0.6 * share), t * 0.42 + seed * 17.0);
                float fp = max(fpv.x, fpv.y);
                float keep0 = saturate(1.6 - fp * 3.0);
                float2 w = 0.0;
                // review of B210: the warp everywhere it was before (a gate on fe moved strands and smoke at its contour)
                [branch] if (keep0 > 0.0)
                    w = ValNoise2(p * 0.8 + float3(3.2, 7.1, 0.0)) * (0.55 * keep0);

                // Four braided light strands (review of B210: always all four; a 2-strand LOD on faint tails changed
                // the pattern at its contour)
                float3 col = 0.0;
                float wpx = 0.8 + 1.2 * share;
                float spread08 = 0.8 * spread;
                float spread08InvFa = spread08 * invFa;
                float acrossWarp = across - spread * (w.x * (0.25 + 0.6 * share));
                // review of B210: ffxu-dev's reach (6.5 wj + 5.5 px); the lane's 3.5/2 on faint ribbons cut the strands'
                // soft tails at ~1-2/255
                const float cut = 6.5, add = 5.5;
                float minKeep = saturate(1.3 - 25.0 * fm);
                float maxWj = wpx + (1.0 - minKeep) * spread08InvFa;
                [branch] if ((abs(acrossWarp) - spread08) * invFa < maxWj * cut + add)
                {
                    float norm = 1.0 / (0.5 + 0.5 * wpx);
                    float palBase = hue + share * 1.1 + t * 0.05 + w.y * 0.45;
                    float seed713 = seed * 7.13;
                    EvalStrand(0, seed713, made, share, acrossWarp, spread08, spread08InvFa, invFa, fm, wpx, norm, palBase, farWarm, cut, add, fe, col);
                    EvalStrand(1, seed713, made, share, acrossWarp, spread08, spread08InvFa, invFa, fm, wpx, norm, palBase, farWarm, cut, add, fe, col);
                    EvalStrand(2, seed713, made, share, acrossWarp, spread08, spread08InvFa, invFa, fm, wpx, norm, palBase, farWarm, cut, add, fe, col);
                    EvalStrand(3, seed713, made, share, acrossWarp, spread08, spread08InvFa, invFa, fm, wpx, norm, palBase, farWarm, cut, add, fe, col);
                    float sw = 0.5 + 0.5 * sin(6.2832 * (share * 2.2 - t * 0.9) + seed * 20.0);
                    col *= 0.75 * (0.7 + 0.6 * (sw * sw * sw));
                }

                // Swirling caustic smoke sheet. Review of B210: the old gates only (sheet, body); fe-weighted gates cut
                // filaments that reach ~15x before the fe multiply, a visible edge of up to ~15/255.
                float smShare = smoothstep(0.0, 0.25, share);
                [branch] if (smShare > 0.01 && keep0 > 0.0)
                {
                    float sheet = exp2(-4.61662413 * Sqr(across)) * smShare;
                    [branch] if (sheet > 0.01)
                    {
                        float3 q = p + (0.35 + 1.5 * share) * float3(w.x, w.y, 0.4 * w.x);
                        float body = saturate((0.55 * ValNoise(q * 0.55 + float3(11.0, 5.0, 2.0)) * keep0 - 0.02) * 3.6);
                        [branch] if (body * sheet > 0.01)
                        {
                            float n = ValFbm2(q, fp, keep0) * 1.15 + 0.5;
                            float sharp = saturate(1.25 - fp * 2.2);
                            float sig = 0.018 + 0.03 * share + 0.06 * fp;
                            float invSig = 1.0 / sig;
                            float d0 = (n - 0.5) * invSig;
                            float d1 = (n - 0.35) * (invSig * (1.0 / 1.3));
                            float fil = (exp2(-1.44269504 * d0 * d0) + 0.45 * exp2(-1.44269504 * d1 * d1)) * body * sharp;
                            float haze = lerp(smoothstep(0.4, 0.9, n), smoothstep(0.15, 0.85, n), 1.0 - sharp) * body * (0.22 + 1.0 * (1.0 - sharp));
                            col += PalFar(hue + n * 1.1 + share * 0.45 + across * 0.25 + t * 0.06 + w.x * 0.6, farWarm) * ((fil * 8.0 + haze * 3.0) * sheet);
                        }
                    }
                }

                // Motes, gated only to the band where one can reach (|across - ac| < sqrt(12) fa, |ac| <= spread). Review
                // of B210: no fe or share gate; a mote is up to 2.2 before the fe multiply.
                [branch] if (abs(across) < spread + 3.5 * fa)
                {
                    float cell = floor(made * 12.0);
                    uint hm = HashMote(uint3((int)cell + 4096, (uint)(seed * 65536.0), 7u));
                    float hr = (hm & 1023u) * (1.0 / 1023.0);
                    [branch] if (hr > 0.72)
                    {
                        float mc = (cell + 0.3 + 0.4 * ((hm >> 10) & 255u) * (1.0 / 255.0)) * (1.0 / 12.0);
                        float ac = spread * (((hm >> 18) & 255u) * (1.0 / 127.5) - 1.0);
                        float dm = (made - mc) / fm, da = (across - ac) * invFa;
                        float d2 = dm * dm + da * da;
                        [branch] if (d2 < 12.0)
                        {
                            float tws = saturate(sin(t * (3.0 + 5.0 * hr) + hr * 60.0));
                            float tw = (tws * tws * tws) * saturate(share * 4.0);
                            col += exp2(-0.9016844 * d2) * tw * 2.2 * lerp(PalFar(hue + hr, farWarm), 1.0, 0.5);
                        }
                    }
                }

                // Bright wake just behind the light
                float3 outCol = col * fe;
                [branch] if (share < 0.55)
                {
                    float aw = across / max(0.12, fa * 1.2);
                    float wake = exp2(-1.44269504 * aw * aw - 20.1977306 * share) * lit;
                    [branch] if (wake > 0.002)
                        outCol += wake * 0.8 * lerp(PalFar(hue + t * 0.05, farWarm), 1.0, 0.5);
                }
                if (dot(outCol, 1.0) <= 1e-4) return 0;
                return FinishCol(outCol);
            }
            ENDHLSL
        }

        // ---- Pass 1: Pyrefly light cores ---------------------------------------------------------------------------
        Pass
        {
            Name "PyreSmokeLight"
            Blend One One
            ColorMask RGB
            ZWrite Off
            ZTest LEqual
            Cull Off

            HLSLPROGRAM
            #pragma vertex VertQuad
            #pragma fragment FragLight
            #pragma target 3.5

            struct VOutQuad { float4 cs : SV_POSITION; float4 a : TEXCOORD0; float4 b : TEXCOORD1; float warm : TEXCOORD2; };

            VOutQuad VertQuad(VIn v)
            {
                VOutQuad o;
                o.cs = TransformWorldToHClip(v.pos);
                o.a = v.a; o.b = v.b; o.warm = v.c.y;
                return o;
            }

            float4 FragLight(VOutQuad i) : SV_Target
            {
                RoomSceneryClip(i.cs);
                float hue = i.b.x, seed = i.b.y, lit = i.b.z, extent = i.b.w;
                float2 xy = i.a.xy;
                float rn = length(xy);
                // lane B249: a far field fly's glow (its quad's kind in a.w, 1.25) is narrower than a pixel: it is
                // spread over the pixel (its radius is measured from a little way off centre) and dimmed by the area
                // that costs, so it fades with distance as the game's own card does instead of sparkling
                float ppu = 1.0 / max(max(length(ddx(i.a.xy)), length(ddy(i.a.xy))), 1e-5);
                float lp = i.a.w > 1.1 ? 0.06 * extent * extent / (ppu * ppu) : 0.0;
                rn = sqrt(rn * rn + lp);
                float window = smoothstep(1.0, 0.8, rn);
                if (window <= 0.001 || lit <= 0.001) return 0;
                float t = _PyreTime;
                float breath = 0.5 + 0.5 * sin(t * (2.4 + 2.2 * seed) + seed * 40.0);
                float pulse = 0.7 + 0.3 * breath + 0.06 * sin(t * 13.7 + seed * 13.0);
                float2 px = xy * extent;
                float r = rn * extent / (0.85 + 0.25 * breath);
                float3 tint = PalFar(hue + 0.1 * sin(t * 0.7 + seed * 9.0), i.warm);
                float3 col = 0.0;
                col += exp2(-0.6411978 * r * r) * 3.2 * lerp(tint, 1.0, 0.6);
                col += exp2(-0.0712442 * r * r) * 1.6 * tint;
                col += exp2(-0.24044917 * r) * 0.18 * tint;
                float far = saturate((23.0 - extent) * (1.0 / 11.0));
                col += exp2(-0.01001872 * r * r) * (0.06 + 0.26 * far) * tint;
                col += exp2(-2.9442756 * px.y * px.y - 1.44269504 * abs(px.x) / (6.0 + 8.0 * breath)) * 0.08 * breath * lerp(tint, 1.0, 0.3);
                float ringD = (rn * extent - 22.0) * (1.0 / 1.6);
                float ring = exp2(-1.44269504 * ringD * ringD);
                [branch] if (ring > 0.001)
                {
                    float ang = atan2(px.y, px.x + 1e-5);
                    float arcs = saturate(0.5 + 0.8 * sin(ang * 3.0 + seed * 30.0 + t * 0.7));
                    float a2 = arcs * arcs;
                    col += ring * (a2 * a2 * a2) * 0.02 * PalFar(ang * 0.16 + hue, i.warm);
                }
                return FinishCol(col * (lit * pulse * window / (1.0 + lp)));
            }
            ENDHLSL
        }

        // ---- Pass 2: Death flash bloom -----------------------------------------------------------------------------
        Pass
        {
            Name "PyreSmokeFlash"
            Blend One One
            ColorMask RGB
            ZWrite Off
            ZTest LEqual
            Cull Off

            HLSLPROGRAM
            #pragma vertex VertFlash
            #pragma fragment FragFlash
            #pragma target 3.5

            struct VOutQuad { float4 cs : SV_POSITION; float4 a : TEXCOORD0; float4 b : TEXCOORD1; };

            VOutQuad VertFlash(VIn v)
            {
                VOutQuad o;
                o.cs = TransformWorldToHClip(v.pos);
                o.a = v.a; o.b = v.b;
                return o;
            }

            float4 FragFlash(VOutQuad i) : SV_Target
            {
                RoomSceneryClip(i.cs);
                float4 a = i.a, b = i.b;
                float k = saturate(a.z * (1.0 / 0.6));
                float2 xy = a.xy;
                float rn = length(xy);
                float window = smoothstep(1.0, 0.8, rn);
                if (window <= 0.001) return 0;
                float fade = Sqr(1.0 - k) * smoothstep(0.0, 0.16, a.z);
                float3 warm = float3(0.95, 0.75, 1.0);
                float3 col = exp(-Sqr(rn / (0.05 + 0.08 * k))) * 1.8 * lerp(warm, 1.0, 0.4);
                col += exp(-Sqr(rn * (1.0 / 0.3))) * 0.25 * warm;
                float ang = atan2(xy.y, xy.x + 1e-5) + k * 0.3;
                float rays = pow(saturate(0.5 + 0.5 * cos(ang * 8.0 + b.x * 6.28)), 18.0) * (0.6 + 0.4 * sin(ang * 3.0 + b.y * 9.0));
                col += rays * exp(-rn / (0.12 + 0.2 * k)) * 0.9 * lerp(warm, 1.0, 0.5);
                float hk = saturate(a.z * (1.0 / 0.3));
                col += exp(-Sqr(rn / (0.12 + 0.35 * hk))) * 0.35 * Sqr(1.0 - hk) * lerp(Pal(b.x), 1.0, 0.4);
                // lane B581: b.z is the flash's light (1, less when its size was capped near the camera)
                return FinishCol(col * (fade * window * b.z));
            }
            ENDHLSL
        }
    }
}
