// FFXU (lane R1b, pyreflies): PyreSmoke, the Smoke pyreflies (Runtime/Effects/Remaster/PyreSmoke.cs). One mesh,
// three kinds of primitive, told apart by TEXCOORD0.w:
//   0 smoke: a ribbon through a pyrefly's trail. A slice through swirling smoke that stays where it was left: its
//     pattern is keyed to the moment each part was made (the fly's age then), not to the distance from the light, so
//     it does not slide with the light. Lit as a laser lights a smoke sheet: thin bright filaments where the slice
//     cuts the smoke's iso-surfaces (anti-aliased to a pixel or two whatever the size), a softer body, and a hard
//     bright line just behind the light where it has just passed. Thin-film colours: cyan, blue, violet, pink and
//     sea green, shifting along and across the smoke and over time.
//   1 light: the pyrefly itself, a white heart in its own hue with a soft halo, faint cross streaks and a broken
//     rainbow ring (the lens flare); it pulses. Everything fades to nothing before the quad's edge.
//   2 flash: the death's bloom at the body's centre.
// Colours are display values, as the classic target holds; _PyreGamma 0 (a linear target) converts them.
// Everything is computed here: gradient noise from an integer hash, no texture.
Shader "FFXU/Remaster/PyreSmoke"
{
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Transparent" "RenderType"="Transparent" }
        Pass
        {
            Name "PyreSmoke"
            Blend One One
            ColorMask RGB
            ZWrite Off
            ZTest LEqual
            Cull Off

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma target 3.5
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Assets/FFXU/Runtime/Shaders/RoomSceneryClip.hlsl"

            float _PyreGamma, _PyreTime;

            struct VIn { float3 pos : POSITION; float4 a : TEXCOORD0; float4 b : TEXCOORD1; float2 c : TEXCOORD2; };
            // fp: smoke only, how far a pixel reaches in the smoke's noise coordinates (along, across), smooth over the
            // ribbon (screen derivatives are constant over 2x2 pixels and made the smoke step in pairs of pixels)
            struct VOut { float4 cs : SV_POSITION; float4 a : TEXCOORD0; float4 b : TEXCOORD1; float2 fp : TEXCOORD2; };

            VOut Vert(VIn v)
            {
                VOut o;
                o.cs = TransformWorldToHClip(v.pos);
                o.a = v.a; o.b = v.b;
                // world units a pixel spans at this depth
                // abs: on Vulkan/D3D an intermediate target's projection is flipped and m11 is negative (ClassicSurface.hlsl:69)
                float wpp = 2.0 * o.cs.w / (abs(UNITY_MATRIX_P[1][1]) * _ScreenParams.y);
                o.fp = float2(3.1 * v.c.x * wpp, 1.6 * wpp / max(v.b.w, 1e-4));
                return o;
            }

            // ---- noise: 3D value noise from an integer hash (trilinear quintic, C2 smooth) ----
            uint Hash(uint3 p)
            {
                uint h = p.x * 1597334677u ^ p.y * 3812015801u ^ p.z * 2798796415u;
                h = (h ^ (h >> 15)) * 0x2c1b3c6du;
                h ^= h >> 12; h *= 0x297a2d39u; h ^= h >> 15;
                return h;
            }
            float Val(int3 c) { return (Hash((uint3)c) & 65535u) * (2.0 / 65535.0) - 1.0; }
            float2 Val2(int3 c)
            {
                uint h = Hash((uint3)c);
                return float2(h & 65535u, h >> 16) * (2.0 / 65535.0) - 1.0;
            }
            float ValNoise(float3 p)
            {
                float3 i = floor(p), f = p - i;
                int3 c = (int3)i;
                float3 u = f * f * f * (f * (f * 6 - 15) + 10);
                float x0 = lerp(lerp(Val(c), Val(c + int3(1, 0, 0)), u.x),
                                lerp(Val(c + int3(0, 1, 0)), Val(c + int3(1, 1, 0)), u.x), u.y);
                float x1 = lerp(lerp(Val(c + int3(0, 0, 1)), Val(c + int3(1, 0, 1)), u.x),
                                lerp(Val(c + int3(0, 1, 1)), Val(c + int3(1, 1, 1)), u.x), u.y);
                return lerp(x0, x1, u.z);
            }
            // Dual-channel 3D value noise: both warp axes from one hash per corner (half the hashes of two noises).
            float2 ValNoise2(float3 p)
            {
                float3 i = floor(p), f = p - i;
                int3 c = (int3)i;
                float3 u = f * f * f * (f * (f * 6 - 15) + 10);
                float2 x0 = lerp(lerp(Val2(c), Val2(c + int3(1, 0, 0)), u.x),
                                 lerp(Val2(c + int3(0, 1, 0)), Val2(c + int3(1, 1, 0)), u.x), u.y);
                float2 x1 = lerp(lerp(Val2(c + int3(0, 0, 1)), Val2(c + int3(1, 0, 1)), u.x),
                                 lerp(Val2(c + int3(0, 1, 1)), Val2(c + int3(1, 1, 1)), u.x), u.y);
                return lerp(x0, x1, u.z);
            }
            // 2-octave fbm band-limited by the pixel's footprint fp (noise units a pixel spans): an octave finer
            // than about two pixels fades out instead of aliasing into speckle.
            float ValFbm2(float3 p, float fp)
            {
                float keep0 = saturate(1.6 - fp * 3.0);
                if (keep0 <= 0) return 0;
                float s = 0.5 * ValNoise(p) * keep0;
                float keep1 = saturate(1.6 - fp * 6.09);
                [branch] if (keep1 > 0)
                {
                    p = float3(0.80 * p.x - 0.60 * p.z, p.y, 0.60 * p.x + 0.80 * p.z) * 2.03 + float3(5.1, 1.7, 9.3);
                    s += 0.25 * ValNoise(p) * keep1;
                }
                return s;
            }

            float Sqr(float x) { return x * x; }
            // the thin-film palette: cyan, blue, violet, pink, sea green, round and round
            float3 Pal(float t)
            {
                float s = 0.5 + 0.5 * sin(6.2832 * t);
                float u = 0.5 + 0.5 * sin(6.2832 * (t * 0.63 + 0.2));
                float3 a = float3(0.0, 0.85, 1.0), b = float3(0.3, 0.35, 1.0), c = float3(0.95, 0.3, 1.0), d = float3(0.15, 1.0, 0.7);
                float3 cool = lerp(lerp(a, b, s), lerp(c, d, s), u);
                // now and then the warm end of a thin film: rose and pale gold, as a soap film shows between its blues
                // narrow bands, fully saturated (a blend toward pale went grey-pink)
                float g = smoothstep(0.82, 0.97, 0.5 + 0.5 * sin(6.2832 * (t * 0.41 + 0.55)));
                float3 warm = lerp(float3(1.0, 0.2, 0.55), float3(1.0, 0.62, 0.12), 0.5 + 0.5 * sin(6.2832 * t * 1.3));
                return lerp(cool, warm, g);
            }
            // a line's strength at a distance of d pixels from it, w pixels wide: about one pixel or more, never aliased
            float Line(float d, float w) { return exp(-Sqr(d / max(w, 0.7))); }

            float3 Smoke(float4 a, float4 b, float2 fpv)
            {
                // across comes times the half-width (b.w), both interpolated: a ribbon piece is a trapezoid, and across
                // interpolated alone kinked at the triangles' diagonal
                float across = clamp(a.x / max(b.w, 1e-6), -1, 1), share = a.y, made = a.z;
                float hue = b.x, seed = b.y, lit = b.z;
                float t = _PyreTime;
                // what a pixel spans: across units (fpv.y / 1.6) and seconds of the fly's age along the trail (fpv.x / 3.1)
                float fa = max(fpv.y / 1.6, 1e-4), fm = max(fpv.x / 3.1, 1e-6);
                // strong by the light, gone at the tail; the ribbon's own edges never show
                float fade = pow(saturate(1 - share), 0.95) * saturate(share * 40 + 0.25) * lit;
                float edges = Sqr(smoothstep(1.0, 0.25, abs(across)));
                if (fade * edges < 0.004) return 0;

                // the smoke's own coordinates: when it was made (along), across, and time
                float3 p = float3(made * 3.1 + seed * 41.0, across * (1.1 + 0.6 * share), t * 0.42 + seed * 17.0);
                float fp = max(fpv.x, fpv.y);
                // the warp: both axes from a single dual-channel noise lookup
                float keep0 = saturate(1.6 - fp * 3.0);
                float2 w = keep0 > 0 ? ValNoise2(p * 0.8 + float3(3.2, 7.1, 0)) * (0.55 * keep0) : 0;

                // the strands: four threads of light braided round the trail, one at the light, unwinding and
                // curling as the smoke ages. Each is a line about a pixel wide where it is new (the laser's cut),
                // softer and dimmer as it spreads; the one turned toward the camera is the brighter.
                float3 col = 0;
                float spread = 0.6 * pow(share, 0.6);
                float wpx = 0.8 + 1.2 * share;
                float norm = 1.0 / (0.5 + 0.5 * wpx);
                float invFa = 1.0 / fa;
                float wxOff = w.x * (0.25 + 0.6 * share);
                [unroll] for (int j = 0; j < 4; j++)
                {
                    float sj = frac(seed * 7.13 + j * 0.618034);
                    float rate = 5.0 + 5.0 * frac(sj * 3.7);
                    float ang = 6.2832 * sj + rate * made
                        + (2.0 + 2.5 * frac(sj * 9.1)) * share * ((j & 1) ? -1.0 : 1.0);
                    // where the trail is foreshortened the twist turns faster than a pixel can show (it sawed back
                    // and forth): there the strand's swing gives way to a wider, softer band over the same span
                    float keep = saturate(1.3 - rate * fm * 2.5);
                    float off = spread * (0.8 * cos(ang) * keep + wxOff);
                    float d = abs(across - off) * invFa;
                    float wj = wpx + (1 - keep) * 0.8 * spread * invFa;
                    // most of a wide ribbon is far from any one strand: skip exp() and palette where it cannot show
                    [branch] if (d < wj * 6.5 + 5.5)
                    {
                        float facing = lerp(0.75, 0.55 + 0.45 * sin(ang), keep);
                        float strand = (exp(-Sqr(d / wj)) + 0.18 * exp(-d / (2.5 * wj))) * (wpx / wj) + 0.08 * exp(-Sqr(d / (wj * 2.5 + 2.0)));
                        if (strand > 0.004)
                            col += Pal(hue + 0.17 * j + share * 1.1 + t * 0.05 + w.y * 0.45) * strand * norm * facing;
                    }
                }
                // the light's energy running back along its smoke: slow waves of brightness, made at the light and
                // carried down the trail as the smoke ages
                float wave = 0.7 + 0.6 * pow(0.5 + 0.5 * sin(6.2832 * (share * 2.2 - t * 0.9) + seed * 20.0), 3.0);
                col *= 0.75 * wave;

                // the smoke the strands leave, sliced by the light: faint caustic lines of the warped noise, growing
                // as the smoke spreads, broken where the smoke is thin
                float sheet = exp(-Sqr(across) * 3.2) * smoothstep(0.0, 0.25, share);
                [branch] if (sheet > 0.01 && keep0 > 0)
                {
                    float3 q = p + (0.35 + 1.5 * share) * float3(w.x, w.y, 0.4 * w.x);
                    // the body first: it is nothing over about half the smoke, and there the finer noise is not paid for
                    float body = saturate((0.55 * ValNoise(q * 0.55 + float3(11, 5, 2)) * keep0 - 0.02) * 3.6);
                    [branch] if (body * sheet > 0.01)
                    {
                        float n = ValFbm2(q, fp) * 1.15 + 0.5;
                        float sharp = saturate(1.25 - fp * 2.2);
                        float sig = 0.018 + 0.03 * share + 0.06 * fp;
                        float fil = (exp(-Sqr((n - 0.5) / sig)) + 0.45 * exp(-Sqr((n - 0.35) / (sig * 1.3)))) * body * sharp;
                        // where the lines are too fine for the pixels they fade, and what they would have lit goes into the
                        // body instead (a far fiend's smoke keeps its glow, not just hair-lines)
                        float haze = lerp(smoothstep(0.4, 0.9, n), smoothstep(0.15, 0.85, n), 1 - sharp) * body * (0.22 + 1.0 * (1 - sharp));
                        col += Pal(hue + n * 1.1 + share * 0.45 + across * 0.25 + t * 0.06 + w.x * 0.6) * (fil * 8.0 + haze * 3.0) * sheet;
                    }
                }

                // motes: now and then a glint caught in the smoke, twinkling
                float cell = floor(made * 12.0);
                uint hm = Hash(uint3((int)cell + 4096, (uint)(seed * 65536.0), 7u));
                float hr = (hm & 1023u) / 1023.0;
                [branch] if (hr > 0.72)
                {
                    float mc = (cell + 0.3 + 0.4 * ((hm >> 10) & 255u) / 255.0) / 12.0;
                    float ac = spread * (((hm >> 18) & 255u) / 127.5 - 1.0);
                    float dm = (made - mc) / fm, da = (across - ac) * invFa;
                    float d2 = dm * dm + da * da;
                    [branch] if (d2 < 12.0)
                    {
                        float tw = pow(saturate(sin(t * (3.0 + 5.0 * hr) + hr * 60.0)), 3.0) * saturate(share * 4);
                        col += exp(-d2 / 1.6) * tw * 2.2 * lerp(Pal(hue + hr), 1, 0.5);
                    }
                }

                // the light's own wake: the strands meet in a bright thread just behind it
                float3 outCol = col * (fade * edges);
                [branch] if (share < 0.55)
                {
                    float wake = exp(-Sqr(across / max(0.12, fa * 1.2))) * exp(-share * 14.0) * lit;
                    [branch] if (wake > 0.002)
                        outCol += wake * 0.8 * lerp(Pal(hue + t * 0.05), 1, 0.5);
                }
                return outCol;
            }

            float3 Light(float4 a, float4 b)
            {
                float hue = b.x, seed = b.y, lit = b.z, extent = b.w;   // extent: the quad's half-width in pixels of 540
                float2 xy = a.xy;
                float rn = length(xy);
                float window = smoothstep(1.0, 0.8, rn);
                if (window <= 0.001 || lit <= 0.001) return 0;
                float t = _PyreTime;
                // each breathes in its own time, like something alive
                float breath = 0.5 + 0.5 * sin(t * (2.4 + 2.2 * seed) + seed * 40);
                float pulse = 0.7 + 0.3 * breath + 0.06 * sin(t * 13.7 + seed * 13);
                float2 px = xy * extent;
                float r = rn * extent / (0.85 + 0.25 * breath);
                float3 tint = Pal(hue + 0.1 * sin(t * 0.7 + seed * 9.0));
                float3 col = 0;
                col += exp(-Sqr(r / 1.5)) * 3.2 * lerp(tint, 1, 0.6);                              // the white heart, small
                col += exp(-Sqr(r / 4.5)) * 1.6 * tint;                       // its glow, in its own colour
                col += exp(-r / 6.0) * 0.18 * tint;                            // the corona
                // a far light (a small quad) keeps a soft halo, so it reads as a spirit, not a point
                float far = saturate((23.0 - extent) / 11.0);
                col += exp(-Sqr(r / 12.0)) * (0.06 + 0.26 * far) * tint;                     // the halo, gone well before the quad's edge
                // a faint level streak, as a lens draws from a bright point
                col += exp(-Sqr(px.y / 0.7)) * exp(-abs(px.x) / (6.0 + 8.0 * breath)) * 0.08 * breath * lerp(tint, 1, 0.3);
                // a broken rainbow ring, very faint: arcs, not a plain circle
                float ring = exp(-Sqr((length(px) - 22.0) / 1.6));
                [branch] if (ring > 0.001)
                {
                    float ang = atan2(px.y, px.x + 1e-5);   // atan2(0, 0) is undefined on GL
                    float arcs = saturate(0.5 + 0.8 * sin(ang * 3.0 + seed * 30 + t * 0.7));
                    col += ring * pow(arcs, 6.0) * 0.02 * Pal(ang * 0.16 + hue);
                }
                return col * lit * pulse * window;
            }

            // the death: the fiend's light let go at once, a hard white-violet core, soft rays and a thin ring going out
            float3 Flash(float4 a, float4 b)
            {
                float k = saturate(a.z / 0.6);
                float2 xy = a.xy;
                float rn = length(xy);
                float window = smoothstep(1.0, 0.8, rn);
                // a soft bloom in (no hard pop), then a slow fade
                float fade = Sqr(1 - k) * smoothstep(0.0, 0.16, a.z);
                float3 warm = float3(0.95, 0.75, 1.0);
                float3 col = exp(-Sqr(rn / (0.05 + 0.08 * k))) * 1.8 * lerp(warm, 1, 0.4);
                col += exp(-Sqr(rn / 0.3)) * 0.25 * warm;
                // rays: eight, uneven, turning a little as they fade
                float ang = atan2(xy.y, xy.x + 1e-5) + k * 0.3;
                float rays = pow(saturate(0.5 + 0.5 * cos(ang * 8.0 + b.x * 6.28)), 18.0) * (0.6 + 0.4 * sin(ang * 3.0 + b.y * 9.0));
                col += rays * exp(-rn / (0.12 + 0.2 * k)) * 0.9 * lerp(warm, 1, 0.5);
                // a soft halo let go, growing and gone in about a third of a second (no ring: it read as a sticker)
                float hk = saturate(a.z / 0.3);
                col += exp(-Sqr(rn / (0.12 + 0.35 * hk))) * 0.35 * Sqr(1 - hk) * lerp(Pal(b.x), 1, 0.4);
                return col * fade * window;
            }

            float4 Frag(VOut i) : SV_Target
            {
                RoomSceneryClip(i.cs);
                float kind = i.a.w;
                float3 col = kind < 0.5 ? Smoke(i.a, i.b, i.fp) : kind < 1.5 ? Light(i.a, i.b) : Flash(i.a, i.b);
                // soft-clipped per primitive, so piled light adds up without a hard clip in the 8-bit classic target
                col = 1 - exp(-col * 1.1);
                if (_PyreGamma < 0.5) col = pow(max(col, 0), 2.2);
                return float4(col, 0);
            }
            ENDHLSL
        }
    }
}
