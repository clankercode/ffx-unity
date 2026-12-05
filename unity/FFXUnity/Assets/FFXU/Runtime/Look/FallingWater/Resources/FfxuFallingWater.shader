// FFXU's falling water (lane R10), drawn in the Remastered look on the shapes of the game's falls (their effect
// draws, kept still: FallingWaterShapes). Nothing here reads the game's files except style A, which samples the
// texture the game itself gave those draws. Every moving term is a function of _FwTime, the game's clock interpolated
// between updates (FallingWaterRuntime), so it is smooth at any frame rate, follows the game speed and holds still
// while the game is paused.
//
// Pass 0, style A: the game's own texture on the fall, scrolled smoothly (no 30 Hz steps, no swapped UV states),
//   soft foam where it lands.
// Pass 1, styles B and C: FFXU's water sheet: streaks flowing down, the scene behind refracted through it, foam at
//   the lip and where it lands.
// Pass 2: mist, spray and foam puffs (camera-facing quads; each style builds its own set).
// Pass 3, style C: light shafts through the mist (additive).
// Pass 4, style C: wet rocks around the falls (full screen, from the scene's depth): darker, glints, trickles.
Shader "FFXU/Look/FallingWater"
{
    Properties { _FwTex("Texture", 2D) = "white" {} }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Transparent" }
        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

        float _FwTime;          // seconds on the game's clock
        float _FwStyle;         // 1 A, 2 B, 3 C

        TEXTURE2D(_FwTex);
        // as ClassicEffect: 1 wraps, 2 mirrors, more clamps (5: by its size)
        float Address(float v, float mode)
        {
            if (mode < 1.5) return frac(v);
            if (mode < 2.5) return 1 - abs(frac(v * .5) * 2 - 1);
            return saturate(mode > 4.5 ? abs(v) : v);
        }
        // the game's texture for a draw at a smoothly scrolled uv (the game samples (u, 1 - v)); bias softens it
        float4 GameTexture(float4 uv, float4 address, float bias)
        {
            float2 at = uv.xy + uv.zw * _FwTime;
            at = float2(at.x, 1 - at.y);
            if (address.x < 1.5 && address.y < 1.5) return SAMPLE_TEXTURE2D_BIAS(_FwTex, sampler_TrilinearRepeat, at, bias);
            return SAMPLE_TEXTURE2D_BIAS(_FwTex, sampler_TrilinearClamp,
                float2(Address(at.x, address.x), Address(at.y, address.y)), bias);
        }
        float Hash1(float n) { return frac(sin(n) * 43758.5453); }
        float Hash2(float2 p) { return frac(sin(dot(p, float2(12.9898, 78.233))) * 43758.5453); }
        float Noise2(float2 p)
        {
            float2 i = floor(p), f = frac(p);
            float2 u = f * f * (3 - 2 * f);
            float a = Hash2(i), b = Hash2(i + float2(1, 0)), c = Hash2(i + float2(0, 1)), d = Hash2(i + float2(1, 1));
            return lerp(lerp(a, b, u.x), lerp(c, d, u.x), u.y);
        }
        float Fbm(float2 p)
        {
            return .5 * Noise2(p) + .25 * Noise2(p * 2.03 + 17.1) + .125 * Noise2(p * 4.01 + 31.7);
        }
        ENDHLSL

        // ---- pass 0: style A, the game's texture scrolled smoothly ----
        Pass
        {
            Name "SheetA"
            Cull Off ZWrite Off ZTest LEqual
            Blend One OneMinusSrcAlpha
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma target 3.5
            struct A { float3 p : POSITION; float4 c : COLOR; float4 uv : TEXCOORD0; float4 fall : TEXCOORD1; float4 kind : TEXCOORD2;
                float4 address : TEXCOORD3; };
            struct V { float4 p : SV_POSITION; float4 c : COLOR; float4 uv : TEXCOORD0; float4 fall : TEXCOORD1; float4 kind : TEXCOORD2;
                float4 address : TEXCOORD3; };
            V Vert(A i)
            {
                V o; o.p = TransformWorldToHClip(i.p); o.c = i.c; o.uv = i.uv; o.fall = i.fall; o.kind = i.kind;
                o.address = i.address; return o;
            }
            float4 Frag(V i) : SV_Target
            {
                // uv.zw: the scroll, texture units a second (the game's own speed, or the fall's at a steady rate;
                // none for a clamped texture)
                float4 t = GameTexture(i.uv, i.address, 0);
                // the vertex alpha came in at a flipbook frame's share (address.z); the game's own colour is at full
                float share = max(i.address.z, 1e-3);
                float4 vc = float4(i.c.rgb, i.c.a / share);
                float4 c = saturate(t * vc * 2);
                // a clamped fall holds its picture still: a soft shimmer runs down it instead
                bool still = i.address.x > 2.5 || i.address.y > 2.5;
                if (still && i.kind.x < 1.5)
                    c *= .8 + .4 * Noise2(float2(i.fall.x * .08 + i.fall.w * 9, (i.fall.y - _FwTime * 160) * .025));
                float part = i.kind.x, form = i.kind.z;
                if (form > .5 && form < 1.5) c.rgb = c.a * min(c.rgb, 1);
                // a splash breathes instead of stepping through the game's frames
                if (part > 1.5) c *= .75 + .25 * sin(_FwTime * 3.1 + i.fall.w * 6.2831);
                // soft foam where the sheet lands
                float down = i.fall.z;
                float foam = part < 1.5 ? smoothstep(.82, 1, down) * Noise2(float2(i.fall.x * .06, i.fall.y * .05 - _FwTime * 2.2)) : 0;
                c.rgb = lerp(c.rgb, float3(.95, .97, 1), foam * .6);
                c.a = saturate(c.a + foam * .25);
                // the game's blend: additive (no alpha into the target) or by alpha, as one premultiplied blend
                bool additive = i.kind.y > .5;
                bool byAlpha = i.kind.y < 1.5;
                float3 rgb = byAlpha ? c.rgb * c.a : c.rgb;
                return float4(rgb, additive ? 0 : c.a) * share;
            }
            ENDHLSL
        }

        // ---- pass 1: styles B and C, FFXU's water sheet ----
        Pass
        {
            Name "SheetB"
            Cull Off ZWrite Off ZTest LEqual
            Blend One OneMinusSrcAlpha
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma target 3.5
            TEXTURE2D_X(_FwSource);
            struct A { float3 p : POSITION; float4 c : COLOR; float4 uv : TEXCOORD0; float4 fall : TEXCOORD1; float4 kind : TEXCOORD2;
                float4 address : TEXCOORD3; };
            struct V { float4 p : SV_POSITION; float4 c : COLOR; float4 uv : TEXCOORD0; float4 fall : TEXCOORD1; float4 kind : TEXCOORD2;
                float4 address : TEXCOORD3; };
            V Vert(A i)
            {
                V o; o.p = TransformWorldToHClip(i.p); o.c = i.c; o.uv = i.uv; o.fall = i.fall; o.kind = i.kind;
                o.address = i.address; return o;
            }
            float4 Frag(V i) : SV_Target
            {
                float across = i.fall.x, down = i.fall.y, down01 = i.fall.z, seed = i.fall.w;
                float part = i.kind.x, across01 = i.kind.w;
                float t = _FwTime;
                bool strip = part > .5;
                // streaks: fine across, long down, each layer falling at its own speed (the water speeds up a little
                // as it falls)
                float fine = strip ? 1.7 : 1;
                float fallen = down * (1 + .35 * down01);
                float s1 = Fbm(float2(across * .05 * fine + seed * 7, (fallen - t * 190) * .0045));
                float s2 = Fbm(float2(across * .11 * fine + seed * 3, (fallen - t * 240) * .009));
                float s3 = Noise2(float2(across * .35 * fine, (fallen - t * 300) * .03));
                float streak = saturate(s1 * .9 + s2 * .7 + s3 * .25 - .35);
                // refraction: the scene behind, bent by the streaks
                float2 size = _ScaledScreenParams.xy;
                float2 bend = float2(s2 - .5, s1 - .5) * float2(18, 10);
                float2 at = clamp(i.p.xy + bend, .5, size - .5) / size;
                float3 behind = SAMPLE_TEXTURE2D_X(_FwSource, sampler_LinearClamp, at).rgb;
                float3 deep = float3(.50, .66, .74), light = float3(.93, .97, 1);
                float3 water = lerp(deep, light, streak);
                // foam: a lip at the top, churning white where it lands
                float churn = Fbm(float2(across * .07 + seed, down * .06 - t * 2.6)) ;
                float foam = smoothstep(.08, 0, down01) * (.5 + .5 * churn) + smoothstep(.70, 1, down01) * (.45 + .75 * churn);
                foam = saturate(foam);
                // where the water is: the game's own picture of it (its texture's light, softened, scrolled smoothly,
                // times the draw's strength), so the fall keeps the game's shape and its soft outline; the water
                // itself is FFXU's
                float4 g = GameTexture(i.uv, i.address, 1.5);
                float shape = max(max(g.r, g.g), g.b) * g.a * i.c.a * 4;
                float strength = smoothstep(.02, strip ? .30 : .38, shape);
                float opacity = saturate(.30 + .55 * streak + foam);
                float3 colour = lerp(behind * float3(.86, .94, .97), water, opacity);
                colour = lerp(colour, float3(1, 1, 1), foam * .85);
                // soft, broken edges across and at both ends
                float edge = saturate(.75 + (s1 - .5) * 1.2) * smoothstep(1, .96, down01);
                float cover = saturate(edge * strength);
                return float4(colour * cover, cover);
            }
            ENDHLSL
        }

        // ---- pass 2: mist, spray and foam puffs ----
        Pass
        {
            Name "Particles"
            Cull Off ZWrite Off ZTest LEqual
            Blend One OneMinusSrcAlpha
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma target 3.5
            // a: corner xy, kind, seed; b: size, the fall's height, wind x, wind z
            struct A { float3 p : POSITION; float4 a : TEXCOORD0; float4 b : TEXCOORD1; };
            struct V { float4 p : SV_POSITION; float2 corner : TEXCOORD0; float4 look : TEXCOORD1; };
            V Vert(A i)
            {
                float kind = i.a.z, seed = i.a.w, size = i.b.x, height = i.b.y;
                float2 wind = i.b.zw;
                float r1 = Hash1(seed * 13.7), r2 = Hash1(seed * 7.3 + 1.1), r3 = Hash1(seed * 3.1 + 2.7);
                float2 dir = float2(cos(r1 * 6.2831), sin(r1 * 6.2831));
                float3 at = i.p;
                float scale = size, alpha = 0, lit = 1;
                if (kind < .5)
                {   // soft mist (A): slow rise and spread
                    float life = 3.5 + r2 * 1.5, age = frac(_FwTime / life + seed);
                    at += float3(dir.x, 0, dir.y) * age * size * .5 + float3(0, age * size * .7, 0);
                    scale = size * (.6 + .9 * age); alpha = .20 * sin(3.14159 * age);
                }
                else if (kind < 1.5)
                {   // a drop of spray: thrown out and up, falls back
                    float life = .8 + r2 * .5, age = frac(_FwTime / life + seed), a = age * life;
                    // thrown in proportion to the fall: a 400-unit fall throws spray about 70 units up
                    float k = clamp(height / 400, .3, 1.5);
                    float thrown = (30 + 70 * r3) * k, up = (50 + 90 * r2) * k;
                    at += float3(dir.x * thrown * a, up * a - 140 * k * a * a, dir.y * thrown * a);
                    scale = size * (.7 + .6 * r3); alpha = .75 * (1 - age) * smoothstep(0, .08, age);
                }
                else if (kind < 2.5)
                {   // a foam puff where the water lands
                    float life = 1.4 + r2, age = frac(_FwTime / life + seed);
                    at += float3(dir.x, 0, dir.y) * age * size * .35 + float3(0, age * size * .3, 0);
                    scale = size * (.5 + .8 * age); alpha = .50 * sin(3.14159 * age);
                }
                else
                {   // drifting mist (C): big, slow, carried by the wind, lit from above
                    float life = 6 + r2 * 4, age = frac(_FwTime / life + seed);
                    at += float3(wind.x, 0, wind.y) * age * height * .35 + float3(dir.x, 0, dir.y) * age * size * .4
                        + float3(0, age * height * .18, 0);
                    scale = size * (1 + 1.4 * age); alpha = .10 * sin(3.14159 * age); lit = 1.15;
                }
                float3 right = UNITY_MATRIX_V[0].xyz, upv = UNITY_MATRIX_V[1].xyz;
                at += (right * i.a.x + upv * i.a.y) * scale;
                V o; o.p = TransformWorldToHClip(at); o.corner = i.a.xy; o.look = float4(alpha, kind, seed, lit); return o;
            }
            float4 Frag(V i) : SV_Target
            {
                float r = length(i.corner);
                float kind = i.look.y;
                float soft = kind > .5 && kind < 1.5 ? smoothstep(1, .3, r) : pow(saturate(1 - r), 1.6);
                // puffs are broken up by a slowly turning noise; drops are round
                float n = kind > .5 && kind < 1.5 ? 1 : .55 + .65 * Noise2(i.corner * 2.2 + i.look.z * 31 + _FwTime * .15);
                float a = saturate(soft * n * i.look.x);
                float3 colour = float3(.92, .96, 1) * lerp(.85, i.look.w, saturate(i.corner.y * .5 + .5));
                return float4(colour * a, a);
            }
            ENDHLSL
        }

        // ---- pass 3: style C, light shafts ----
        Pass
        {
            Name "Shafts"
            Cull Off ZWrite Off ZTest LEqual
            Blend One One
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma target 3.5
            // p: the shaft's start; a: side, along, seed, width; b: the shaft's end
            struct A { float3 p : POSITION; float4 a : TEXCOORD0; float4 b : TEXCOORD1; };
            struct V { float4 p : SV_POSITION; float4 a : TEXCOORD0; };
            V Vert(A i)
            {
                float side = i.a.x, along = i.a.y, width = i.a.w;
                float3 s = i.p, e = i.b.xyz;
                float3 at = lerp(s, e, along);
                float3 axis = normalize(e - s);
                float3 toEye = normalize(GetCameraPositionWS() - at);
                float3 across = normalize(cross(axis, toEye));
                at += across * side * width * lerp(.55, 1.25, along);
                V o; o.p = TransformWorldToHClip(at); o.a = i.a; return o;
            }
            float4 Frag(V i) : SV_Target
            {
                float side = i.a.x, along = i.a.y, seed = i.a.z;
                float beam = pow(saturate(1 - abs(side)), 1.8) * smoothstep(0, .25, along) * smoothstep(1, .55, along);
                float drift = .65 + .35 * sin(_FwTime * .37 + seed * 6.2831) * sin(_FwTime * .23 + seed * 2.1);
                float dust = .75 + .25 * Noise2(float2(side * 3 + seed * 11, along * 6 - _FwTime * .3));
                float k = beam * drift * dust * .11;
                return float4(float3(1, .96, .84) * k, 0);
            }
            ENDHLSL
        }

        // ---- pass 4: style C, wet rocks around the falls ----
        Pass
        {
            Name "Wet"
            Cull Off ZWrite Off ZTest Always
            Blend One OneMinusSrcAlpha
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma target 3.5
            TEXTURE2D_X_FLOAT(_FwDepth);
            #define WET_MAX 8
            float4 _FwWetA[WET_MAX];    // the fall's footprint across: x0, z0, x1, z1
            float4 _FwWetB[WET_MAX];    // bottom y, top y, reach, 0
            float _FwWetCount;
            struct V { float4 p : SV_POSITION; };
            V Vert(uint id : SV_VertexID) { V o; o.p = GetFullScreenTriangleVertexPosition(id); return o; }
            float4 Frag(V i) : SV_Target
            {
                float raw = LOAD_TEXTURE2D_X(_FwDepth, uint2(i.p.xy)).r;
            #if UNITY_REVERSED_Z
                if (raw <= 1e-6) return 0;
            #else
                if (raw >= 1 - 1e-6) return 0;
            #endif
                float2 uv = i.p.xy / _ScaledScreenParams.xy;
                float3 w = ComputeWorldSpacePosition(uv, raw, UNITY_MATRIX_I_VP);
                float wet = 0;
                [loop] for (int k = 0; k < (int)_FwWetCount; k++)
                {
                    float2 a = _FwWetA[k].xy, b = _FwWetA[k].zw;
                    float2 ab = b - a;
                    float h = saturate(dot(w.xz - a, ab) / max(dot(ab, ab), 1e-3));
                    float d = length(w.xz - (a + ab * h));
                    float reach = _FwWetB[k].z;
                    float bottom = _FwWetB[k].x, top = _FwWetB[k].y;
                    float inY = smoothstep(bottom - reach * .05, bottom + reach * .25, w.y) * smoothstep(top + 10, top - 20, w.y);
                    wet = max(wet, smoothstep(reach, reach * .35, d) * inY);
                }
                // rock faces only: a flat sea or floor below the fall stays as it is (the slope from the depth)
                float3 n = normalize(cross(ddy(w), ddx(w)));
                wet *= smoothstep(.75, .45, abs(n.y));
                if (wet <= 0) return 0;
                // glints: a few bright points that twinkle; trickles running down
                float2 cell = floor(w.xz * .35 + w.y * .2);
                float g = Hash2(cell + floor(w.y * .35));
                float glint = step(.992, g) * (.5 + .5 * sin(_FwTime * 4 + g * 40));
                float trickle = smoothstep(.72, .95, Noise2(float2((w.x + w.z) * .25, w.y * .02 + _FwTime * .9)));
                float3 sheen = float3(.85, .92, 1) * (glint * .55 + trickle * .10) * wet;
                return float4(sheen, .22 * wet);
            }
            ENDHLSL
        }
    }
}
