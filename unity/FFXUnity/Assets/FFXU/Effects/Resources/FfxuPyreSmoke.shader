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

            float _PyreGamma, _PyreTime;

            struct VIn { float3 pos : POSITION; float4 a : TEXCOORD0; float4 b : TEXCOORD1; };
            struct VOut { float4 cs : SV_POSITION; float4 a : TEXCOORD0; float4 b : TEXCOORD1; };

            VOut Vert(VIn v)
            {
                VOut o;
                o.cs = TransformWorldToHClip(v.pos);
                o.a = v.a; o.b = v.b;
                return o;
            }

            // ---- noise: 3D gradient noise from an integer hash ----
            uint Hash(uint3 p)
            {
                uint h = p.x * 1597334677u ^ p.y * 3812015801u ^ p.z * 2798796415u;
                h = (h ^ (h >> 15)) * 0x2c1b3c6du;
                h ^= h >> 12; h *= 0x297a2d39u; h ^= h >> 15;
                return h;
            }
            float3 Grad(int3 c)
            {
                uint h = Hash((uint3)c);
                return float3(h & 1023u, (h >> 10) & 1023u, (h >> 20) & 1023u) * (2.0 / 1023.0) - 1.0;
            }
            float Noise(float3 p)
            {
                float3 i = floor(p), f = p - i;
                int3 c = (int3)i;
                float3 u = f * f * f * (f * (f * 6 - 15) + 10);
                float n000 = dot(Grad(c), f), n100 = dot(Grad(c + int3(1, 0, 0)), f - float3(1, 0, 0));
                float n010 = dot(Grad(c + int3(0, 1, 0)), f - float3(0, 1, 0)), n110 = dot(Grad(c + int3(1, 1, 0)), f - float3(1, 1, 0));
                float n001 = dot(Grad(c + int3(0, 0, 1)), f - float3(0, 0, 1)), n101 = dot(Grad(c + int3(1, 0, 1)), f - float3(1, 0, 1));
                float n011 = dot(Grad(c + int3(0, 1, 1)), f - float3(0, 1, 1)), n111 = dot(Grad(c + int3(1, 1, 1)), f - float3(1, 1, 1));
                float x0 = lerp(lerp(n000, n100, u.x), lerp(n010, n110, u.x), u.y);
                float x1 = lerp(lerp(n001, n101, u.x), lerp(n011, n111, u.x), u.y);
                return lerp(x0, x1, u.z);   // about -0.9..0.9
            }
            float Fbm(float3 p, int octaves)
            {
                float s = 0, a = 0.5;
                for (int i = 0; i < octaves; i++)
                {
                    s += a * Noise(p);
                    // a turn between octaves, so no axis shows
                    p = float3(0.80 * p.x - 0.60 * p.z, p.y, 0.60 * p.x + 0.80 * p.z) * 2.03 + float3(5.1, 1.7, 9.3);
                    a *= 0.5;
                }
                return s;
            }

            float Sqr(float x) { return x * x; }
            // the thin-film palette: cyan, blue, violet, pink, sea green, round and round
            float3 Pal(float t)
            {
                float s = 0.5 + 0.5 * sin(6.2832 * t);
                float u = 0.5 + 0.5 * sin(6.2832 * (t * 0.63 + 0.2));
                float3 a = float3(0.05, 0.8, 1.0), b = float3(0.35, 0.25, 1.0), c = float3(1.0, 0.25, 0.75), d = float3(0.1, 1.0, 0.65);
                return lerp(lerp(a, b, s), lerp(c, d, s), u);
            }
            // a line's strength at a distance of d pixels from it, w pixels wide: about one pixel or more, never aliased
            float Line(float d, float w) { return exp(-Sqr(d / max(w, 0.7))); }

            float3 Smoke(float4 a, float4 b)
            {
                float across = a.x, share = a.y, made = a.z;
                float hue = b.x, seed = b.y, lit = b.z;
                float t = _PyreTime;
                // the envelope: full along the middle, nothing at the ribbon's edges, the head end opening and the tail
                // fading as the smoke thins out
                float ax = abs(across);
                float env = exp(-ax * ax * 2.2) * smoothstep(1.0, 0.72, ax);
                env *= pow(saturate(1 - share), 1.35) * saturate(share * 30 + 0.15);
                if (env * lit < 0.002) return 0;

                // the smoke's own coordinates: when it was made (along), across, and time; it curls more as it ages
                float3 p = float3(made * 3.1 + seed * 41.0, across * (1.1 + 0.6 * share), t * 0.42 + seed * 17.0);
                float curl = 0.35 + 1.5 * share;
                float3 w = float3(Fbm(p * 0.8 + float3(3.2, 7.1, 0), 2), Fbm(p * 0.8 + float3(9.4, 1.3, 4.7), 2), 0);
                float3 q = p + curl * float3(w.x, w.y, 0.4 * w.x);
                float n = Fbm(q, 4) * 1.15 + 0.5;                       // about 0..1
                float body = saturate((Fbm(q * 0.55 + float3(11, 5, 2), 2) + 0.15) * 2.2);

                // filaments: the slice through the smoke's iso-surfaces, at three levels, a pixel or two wide
                float fw = max(fwidth(n), 1e-5);
                float width = 0.9 + 2.6 * share;
                float f1 = Line(abs(n - 0.50) / fw, width);
                float f2 = Line(abs(n - 0.34) / fw, width * 1.3) * 0.55;
                float f3 = Line(abs(n - 0.66) / fw, width * 1.3) * 0.45;
                float fil = (f1 + f2 + f3) * body;
                // the smoke's soft body between them, faint
                float haze = smoothstep(0.3, 0.75, n) * body * 0.22;

                // the laser line: where the light has just passed, a hard bright line through the smoke's density
                float fa = max(fwidth(across), 1e-5);
                float wob = 0.12 * Fbm(float3(made * 5.0 + seed * 7.0, t * 0.5, 3.0), 2);
                float laser = Line(abs(across - wob) / fa, 1.1) * Sqr(saturate(1 - share * 3.2)) * (0.35 + 0.9 * smoothstep(0.35, 0.65, n));

                float h = hue + n * 1.1 + share * 0.45 + across * 0.25 + t * 0.06 + w.x * 0.6;
                float3 film = Pal(h);
                float3 col = film * (fil * 2.6 + haze) + lerp(film, 1, 0.55) * laser * 2.4;
                // the filaments' hearts go a little toward white, as a bright laser line does
                col += f1 * body * 0.35 * saturate(1 - share * 1.5);
                return col * env * lit;
            }

            float3 Light(float4 a, float4 b)
            {
                float hue = b.x, seed = b.y, lit = b.z, extent = b.w;   // extent: the quad's half-width in pixels of 540
                float2 xy = a.xy;
                float rn = length(xy);
                float window = smoothstep(1.0, 0.7, rn);
                if (window <= 0) return 0;
                float2 px = xy * extent;
                float r = rn * extent;
                float t = _PyreTime;
                float pulse = 0.82 + 0.12 * sin(t * 7.3 + seed * 40) + 0.06 * sin(t * 19.1 + seed * 13);
                float3 tint = lerp(Pal(hue + t * 0.05), 1, 0.35);
                float3 col = 0;
                col += exp(-Sqr(r / 3.2)) * 5.0;                            // the white heart
                col += exp(-Sqr(r / 9.0)) * 0.9 * tint;                       // its glow
                col += exp(-r / 16.0) * 0.35 * tint;                          // the halo
                // faint cross streaks, the horizontal one longer
                col += (exp(-Sqr(px.y / 1.1)) * exp(-abs(px.x) / 26.0) * 0.45 + exp(-Sqr(px.x / 1.0)) * exp(-abs(px.y) / 13.0) * 0.2) * lerp(tint, 1, 0.4);
                // a broken rainbow ring, faint: arcs, not a plain circle
                float ang = atan2(px.y, px.x);
                float arcs = saturate(0.5 + 0.8 * sin(ang * 3.0 + seed * 30 + t * 0.7));
                col += exp(-Sqr((r - 30.0) / 2.2)) * arcs * 0.08 * Pal(ang * 0.16 + hue);
                return col * lit * pulse * window;
            }

            float3 Flash(float4 a, float4 b)
            {
                float k = saturate(a.z / 0.6);
                float rn = length(a.xy);
                float window = smoothstep(1.0, 0.75, rn);
                float fade = Sqr(1 - k) * saturate(a.z * 20);
                float3 warm = float3(1.0, 0.55, 0.85);
                float3 col = exp(-Sqr(rn / (0.18 + 0.2 * k))) * 1.6 * lerp(warm, 1, 0.4);
                col += exp(-rn / 0.35) * 0.35 * warm;
                // a thin iridescent ring going out
                col += exp(-Sqr((rn - 0.25 - 0.6 * k) / 0.03)) * 0.4 * Pal(b.x + rn);
                return col * fade * window;
            }

            float4 Frag(VOut i) : SV_Target
            {
                float kind = i.a.w;
                float3 col = kind < 0.5 ? Smoke(i.a, i.b) : kind < 1.5 ? Light(i.a, i.b) : Flash(i.a, i.b);
                // soft-clipped per primitive, so piled light adds up without a hard clip in the 8-bit classic target
                col = 1 - exp(-col * 1.1);
                if (_PyreGamma < 0.5) col = pow(max(col, 0), 2.2);
                return float4(col, 0);
            }
            ENDHLSL
        }
    }
}
