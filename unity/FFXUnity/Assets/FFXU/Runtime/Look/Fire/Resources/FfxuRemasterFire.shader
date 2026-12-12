// FFXU (lane B59, intro-fire): Remastered procedural fire (volumetric layered flame tongues, coal glow,
// rising embers) and depth-reconstructed warm local firelight on nearby characters and ground.
// Zero textures; driven purely by continuous game time (_FireTime) so 1x, 2x and 4x all stay smooth.
Shader "FFXU/Look/RemasterFire"
{
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Transparent" "RenderType"="Transparent" }

        // Pass 0: layered volumetric flames, ember bed glow, and rising sparks (hardware depth-tested)
        Pass
        {
            Name "RemasterFireFlames"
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

            float _FireTime;
            float _FireGamma;

            struct VIn
            {
                float3 pos : POSITION;
                // a: (u in -1..1, v in 0..1 for flame or -1..1 for ember/glow, seed, kind: 0=flame 1=ember 2=glow
                //     3/4=blade sheet outer/inner (lane B253; its own fields, see EvalSheet))
                float4 a : TEXCOORD0;
                // b: (intensity, speedScale, layerNorm/temp, tempScale)
                float4 b : TEXCOORD1;
                // c: (flickerAmp, flameTaper, turbulence, alpha)
                float4 c : TEXCOORD2;
                // d (lane B136): the game fire's measured hue (rgb, largest channel 1) and how far to take it on
                float4 d : TEXCOORD3;
            };

            struct VOut
            {
                float4 cs : SV_POSITION;
                float4 a : TEXCOORD0;
                float4 b : TEXCOORD1;
                float4 c : TEXCOORD2;
                float4 d : TEXCOORD3;
            };

            VOut Vert(VIn v)
            {
                VOut o;
                o.cs = TransformWorldToHClip(v.pos);
                o.a = v.a;
                o.b = v.b;
                o.c = v.c;
                o.d = v.d;
                return o;
            }

            // Lane B136: the flame's colour taken towards the game fire's hue by d.w, keeping its brightness (the
            // ramp's orange stays where d.w is 0, the default)
            float3 Tint(float3 col, float4 d)
            {
                if (d.w <= 0.0) return col;
                float lum = dot(col, float3(0.2126, 0.7152, 0.0722));
                float3 hue = max(d.rgb, 0.0);
                float hueLum = max(dot(hue, float3(0.2126, 0.7152, 0.0722)), 0.05);
                return lerp(col, hue * (lum / hueLum), saturate(d.w));
            }

            uint Hash3(uint3 p)
            {
                uint h = p.x * 1597334677u ^ p.y * 3812015801u ^ p.z * 2798796415u;
                h = (h ^ (h >> 15)) * 0x2c1b3c6du;
                h ^= h >> 12;
                h *= 0x297a2d39u;
                h ^= h >> 15;
                return h;
            }

            float3 Grad3(int3 c)
            {
                uint h = Hash3((uint3)c);
                return float3(h & 1023u, (h >> 10) & 1023u, (h >> 20) & 1023u) * (2.0 / 1023.0) - 1.0;
            }

            float Noise3(float3 p)
            {
                float3 i = floor(p);
                float3 f = p - i;
                int3 c = (int3)i;
                float3 u = f * f * f * (f * (f * 6.0 - 15.0) + 10.0);
                float n000 = dot(Grad3(c), f);
                float n100 = dot(Grad3(c + int3(1, 0, 0)), f - float3(1, 0, 0));
                float n010 = dot(Grad3(c + int3(0, 1, 0)), f - float3(0, 1, 0));
                float n110 = dot(Grad3(c + int3(1, 1, 0)), f - float3(1, 1, 0));
                float n001 = dot(Grad3(c + int3(0, 0, 1)), f - float3(0, 0, 1));
                float n101 = dot(Grad3(c + int3(1, 0, 1)), f - float3(1, 0, 1));
                float n011 = dot(Grad3(c + int3(0, 1, 1)), f - float3(0, 1, 1));
                float n111 = dot(Grad3(c + int3(1, 1, 1)), f - float3(1, 1, 1));
                float x0 = lerp(lerp(n000, n100, u.x), lerp(n010, n110, u.x), u.y);
                float x1 = lerp(lerp(n001, n101, u.x), lerp(n011, n111, u.x), u.y);
                return lerp(x0, x1, u.z);
            }

            float Fbm2(float3 p)
            {
                float s = 0.58 * Noise3(p);
                p = float3(0.80 * p.x - 0.60 * p.z, p.y * 1.12, 0.60 * p.x + 0.80 * p.z) * 2.05 + float3(7.3, 3.1, 11.7);
                s += 0.32 * Noise3(p);
                p = float3(0.80 * p.x - 0.60 * p.z, p.y * 1.15, 0.60 * p.x + 0.80 * p.z) * 2.07 + float3(2.9, 8.4, 5.1);
                s += 0.14 * Noise3(p);
                return s;
            }

            // Lane B161: rich physical fire colour ramp (deep ember crimson -> vivid blazing orange-amber -> golden core).
            // Kept low in blue so additive flames stay vivid orange-gold in bright daylight instead of washing out to beige.
            float3 FireRamp(float temp)
            {
                float t = saturate(temp);
                float3 c0 = float3(0.65, 0.04, 0.002);
                float3 c1 = float3(1.00, 0.22, 0.005);
                float3 c2 = float3(1.00, 0.56, 0.03);
                float3 c3 = float3(1.00, 0.90, 0.26);
                float3 col = lerp(c0, c1, smoothstep(0.0, 0.36, t));
                col = lerp(col, c2, smoothstep(0.30, 0.72, t));
                col = lerp(col, c3, smoothstep(0.68, 1.0, t));
                return col;
            }

            float3 EvalFlame(float4 a, float4 b, float4 c)
            {
                float u = a.x; // -1..1
                float v = a.y; // 0 (base) .. 1 (top)
                float seed = a.z;
                float intensity = b.x;
                float speed = b.y;
                float layer = b.z;
                float tempScale = b.w;
                float flickerAmp = c.x;
                float taper = saturate(c.y);
                float turb = c.z;
                float t = _FireTime * speed;

                // Strictly zero well before every quad edge so no rectangular card silhouette can ever appear.
                float edgeX = smoothstep(1.0, 0.32, abs(u));
                float edgeTop = smoothstep(1.0, 0.60, v);
                float edgeBot = smoothstep(0.0, 0.14, v);
                float window = edgeX * edgeTop * edgeBot;
                if (window <= 0.001) return 0;

                // Silhouette profile driven by archetype style (broad billowing wreckage vs slim calm candle).
                float baseW = lerp(0.96, 0.78, taper);
                float tipW = lerp(0.40, 0.18, taper);
                float baseWidth = lerp(baseW, tipW, pow(saturate(v), lerp(0.58, 0.88, taper)));
                // Gentle wind sway increasing with height and turbulence.
                float sway = (0.14 * sin(t * 2.1 + seed * 6.2832 + v * 2.6) + 0.07 * sin(t * 4.7 + seed * 13.1)) * v * v * turb;
                float x = (u - sway) / max(baseWidth, 0.08);

                // Upward-advected 3D domain warp for fluid licking tongues.
                float3 np = float3(u * 2.2 + seed * 17.3, v * 2.7 - t * 1.95, t * 0.65 + seed * 9.1);
                float warpX = Fbm2(np + float3(3.1, 0.0, 5.7)) * turb;
                float warpY = Fbm2(np * 1.15 + float3(8.4, 2.3, 1.9)) * turb;
                float tongue = Fbm2(float3((u + warpX * (0.28 + 0.42 * v)) * 2.8 + seed * 11.1,
                                           (v + warpY * 0.18) * 3.1 - t * 2.35,
                                           t * 0.78 + seed * 5.3));

                // Radial flame density sculpted by turbulent tongues.
                float r2 = x * x + pow(max(0.0, v - 0.14), 1.55) * 0.75;
                float shape = 1.0 - r2 + tongue * (0.55 + 0.65 * v) * lerp(0.65, 1.15, saturate(turb)) + warpX * 0.18 * (1.0 - v);

                // Soft volumetric density & hotter core near the lower center.
                float density = smoothstep(0.02, 0.68, shape);
                float core = exp(-(x * x * 2.4 + pow(saturate(v - 0.18), 2.0) * 5.0)) * (0.85 + 0.3 * tongue);
                float wisp = smoothstep(0.18, 0.78, shape + 0.15 * tongue) * smoothstep(0.25, 0.88, v) * 0.42;

                float temp = saturate((density * 0.72 + core * 0.65 - v * 0.42 + layer * 0.12) * tempScale);
                float3 col = FireRamp(temp) * (density * 0.95 + core * 0.85 + wisp);

                // Flicker amplitude follows the game's measured fire flicker.
                float flicker = (1.0 - flickerAmp) + flickerAmp * sin(t * 5.3 + seed * 19.0) * sin(t * 8.7 + seed * 7.0);
                return col * window * intensity * flicker;
            }

            float3 EvalEmber(float4 a, float4 b)
            {
                float r2 = dot(a.xy, a.xy);
                if (r2 >= 1.0) return 0;
                float r = sqrt(r2);
                float window = smoothstep(1.0, 0.35, r);
                float core = exp(-r2 * 10.0);
                float halo = exp(-r2 * 2.8) * 0.42;
                float temp = saturate(b.z); // cools from bright gold near fire to deep orange higher up
                float twinkle = 0.72 + 0.28 * sin(_FireTime * 11.0 + a.z * 37.0);
                float3 col = FireRamp(0.32 + 0.62 * temp) * (core * 1.9 + halo);
                return col * window * b.x * twinkle;
            }

            float3 EvalCoalGlow(float4 a, float4 b, float4 c)
            {
                float r2 = dot(a.xy, a.xy);
                if (r2 >= 1.0) return 0;
                float falloff = pow(saturate(1.0 - r2), 2.4);
                float fl = c.x;
                float flicker = (1.0 - fl) + fl * sin(_FireTime * 4.9 + a.z * 11.0) * cos(_FireTime * 7.6 + a.z * 5.0);
                float3 col = lerp(float3(0.98, 0.28, 0.01), float3(1.0, 0.66, 0.06), falloff * b.w);
                return col * falloff * b.x * flicker;
            }

            // Lane B253: where a point of the sheet's plane sits relative to the blade: q along the blade (clamped to
            // the run), h above it along the rise r, lat across the rise. Each point belongs to the edge point it rises
            // from, so the whole edge burns, not a few cones.
            void SheetFrame(float2 p, float2 bdir, float2 n, float2 rb, float2 r, float L,
                            out float q, out float h, out float lat, out float along)
            {
                float w = dot(p, n);
                along = dot(p, bdir) - (w / rb.y) * rb.x;
                q = clamp(along, -L, L);
                float2 dx = p - q * bdir;
                h = dot(dx, r);
                lat = dot(dx, float2(r.y, -r.x));
            }

            // Lane B253: a burning blade as one sheet of fire licking up from its whole edge (kind 3 outer, 4 inner).
            // a: (x, y in the billboard plane from the blade's middle, seed, kind); b: (intensity, tempScale, blade half
            // in the plane xy); c: (flickerAmp, flame height, tongue width, lean of the tops along the plane's x)
            float3 EvalSheet(float4 a, float4 b, float4 c, bool inner)
            {
                float2 p0 = a.xy;
                float seed = a.z;
                float intensity = b.x;
                float tempScale = b.y;
                float2 e = b.zw;
                float flickerAmp = c.x;
                float H = max(c.y, 0.05);
                float width0 = max(c.z, 0.05);
                float leanX = c.w;

                float L = length(e);
                float2 bdir = L > 1e-4 ? e / L : float2(1.0, 0.0);
                float2 n = float2(-bdir.y, bdir.x);
                if (n.y < 0.0) n = -n;
                // a steep blade's flames climb its own line: wider tongues so it burns as a column, not a thin strip
                float width = width0 * lerp(1.9, 1.0, saturate(n.y));
                // flames rise with world up, tilted off a steep blade so they never run down its own line
                float2 rb = normalize(float2(bdir.y, max(n.y, 0.35)));
                float2 r = rb.x * bdir + rb.y * n;
                float t = _FireTime * (0.9 + 0.3 * frac(seed * 7.13));

                // the tops trail the swing: shift by the lean, more the higher the point
                float q, h, lat, al;
                SheetFrame(p0, bdir, n, rb, r, L, q, h, lat, al);
                float hn0 = clamp(h / H, 0.0, 1.3);
                float2 p = p0 - float2(leanX, 0.0) * (hn0 * hn0);
                SheetFrame(p, bdir, n, rb, r, L, q, h, lat, al);

                float k = 0.9 / width;
                // tongue heights wander along the run and drop low towards its two ends (B253 review round 2: the
                // noise follows the unclamped position al, so past an end the flame keeps its tongues, never a
                // smooth frozen puff)
                float endT = saturate((L - abs(q)) / (width * 2.5));
                float hv = Noise3(float3(al * k * 0.35 + seed * 3.7, t * 0.35, seed * 2.1));
                float hLoc = H * (0.62 + 0.5 * saturate(0.5 + hv * 1.4)) * (0.35 + 0.65 * endT);
                float hn = h / hLoc;

                float3 np = float3(al * k * 0.8 + seed * 17.3, h * k * 0.55 - t * 2.3, t * 0.6 + seed * 9.1);
                float wx = Fbm2(np + float3(3.1, 0.0, 5.7)) * 1.15;
                float wy = Fbm2(np * 1.13 + float3(8.4, 2.3, 1.9)) * 1.15;
                float v = hn + wy * 0.14;
                float vs = saturate(v);
                // B253 review: separate tongues, not one band. Streaks advected up along the run part the sheet
                // into tongues higher up (dark gaps between them) while the base stays whole and continuous.
                float tq = al * k * 1.15 + wx * (0.35 + 0.9 * vs) + seed * 11.1;
                float tongue = Fbm2(float3(tq, v * 2.2 - t * 2.6, t * 0.75 + seed * 5.3));
                float streak = Fbm2(float3(tq * 1.7 + 4.2, h * k * 0.9 - t * 3.1, t * 0.9 + seed * 2.7));
                float latW = lat / width + wx * (0.25 + 1.2 * vs);
                float r2 = latW * latW * 0.6 + pow(max(0.0, v - 0.02), 1.35) * 1.05;
                float shape = 1.0 - r2 + tongue * (0.55 + 0.75 * vs) * 1.05 + streak * (0.35 + 1.25 * vs);
                float edgeBot = smoothstep(-0.22, 0.06, hn);
                // B253 review round 2: the flame always dies out with height (no dense top for the quad to cut) and
                // past the run's ends it thins out over about a tongue's width, ragged by the tongues
                float topFade = 1.0 - smoothstep(0.85, 1.45, v);
                float excess = max(abs(al) - L, 0.0);
                float cap = 1.0 - smoothstep(0.0, width * 1.1, excess + tongue * 0.3 * width);
                float density = smoothstep(0.10, 0.70, shape) * edgeBot * topFade * cap;
                // a soft, broken core low on the edge that follows the tongues, not a continuous hot line; none at
                // the ends, so a run's end fades in as low flame, not a hot puff
                float coreMask = smoothstep(-0.05, 0.35, tongue + 0.6 * streak);
                float core = exp(-(latW * latW * 3.5 + pow(max(v - 0.04, 0.0), 2.0) * 14.0)) * coreMask * 0.75 * edgeBot
                    * cap * endT;
                float wisp = smoothstep(0.18, 0.78, shape + 0.15 * tongue) * smoothstep(0.35, 0.95, v)
                    * (1.0 - smoothstep(1.0, 1.6, v)) * 0.30 * edgeBot * cap;
                // the campfires' ramp: yellow low in the tongues, orange body, red tips
                // review round 2: the run's two ends burn low and cool (orange-red), never a white-yellow puff
                float temp = saturate((0.14 + density * 0.50 + core * 0.6 - vs * 0.50 + (inner ? 0.08 : 0.0) + 0.04 * streak)
                    * tempScale * (0.6 + 0.4 * endT));

                // the blade itself glows where it burns
                float2 off = p0 - clamp(dot(p0, bdir), -L, L) * bdir;
                float hug = exp(-dot(off, off) / (width0 * width0) * 2.2) * 0.22;

                // B253 review round 2: a soft, ragged window well inside the quad (BuildBladeSheet's box, rebuilt
                // from the same numbers), so no straight quad edge can ever show, whatever the lean or blade angle
                float rise = H * 1.55;
                float lr = abs(leanX) * 1.7;
                float a0 = -L - width * 2.0 - lr - max(0.0, -rb.x) * rise;
                float a1 = L + width * 2.0 + lr + max(0.0, rb.x) * rise;
                float n0 = -width * 1.6 - lr;
                float n1 = rb.y * rise + width * 2.0 + lr;
                float pa = dot(p0, bdir), pn = dot(p0, n);
                float boxD = min(min(pa - a0, a1 - pa), min(pn - n0, n1 - pn));
                float fw = width0 * 1.2;
                float win = smoothstep(0.0, fw, boxD - fw * 0.15 + (tongue + 0.4 * streak) * fw * 0.35);

                float3 col = FireRamp(temp) * (density * 0.85 + core * 0.55 + wisp) * 1.4 * win * (0.4 + 0.6 * endT)
                    + FireRamp(0.55 * tempScale) * hug;
                float flicker = (1.0 - flickerAmp) + flickerAmp * sin(t * 5.3 + seed * 19.0) * sin(t * 8.7 + seed * 7.0);
                return col * intensity * flicker;
            }

            float4 Frag(VOut i) : SV_Target
            {
                RoomSceneryClip(i.cs);
                float kind = i.a.w;
                float3 col;
                [branch] if (kind < 0.5) col = EvalFlame(i.a, i.b, i.c);
                else if (kind < 1.5) col = EvalEmber(i.a, i.b);
                else if (kind < 2.5) col = EvalCoalGlow(i.a, i.b, i.c);
                else col = EvalSheet(i.a, i.b, i.c, kind > 3.5);
                col = Tint(col, i.d);
                // Soft-clip so overlapping additive tongues build rich glowing volume instead of hard flat white.
                col = 1.0 - exp(-col * 1.25);
                if (_FireGamma < 0.5) col = pow(max(col, 0.0), 2.2);
                return float4(col, 0.0);
            }
            ENDHLSL
        }

        // Pass 1: warm local firelight volume on nearby people, clothes, and rocks (depth-reconstructed)
        Pass
        {
            Name "RemasterFireLight"
            // out = src * dst + dst = dst * (1 + src): multiplies existing surface albedo, so black sky stays black.
            Blend DstColor One
            ColorMask RGB
            ZWrite Off
            ZTest Always
            Cull Front

            HLSLPROGRAM
            #pragma vertex VertLight
            #pragma fragment FragLight
            #pragma target 3.5
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Assets/FFXU/Runtime/Shaders/RoomSceneryClip.hlsl"

            TEXTURE2D_FLOAT(_FireSceneDepth);
            float _FireTime;
            float _FireGamma;

            // Per-fire light volume properties (via MaterialPropertyBlock)
            float4 _FireLightPosRadius;  // xyz = world pos, w = radius
            float _FireLightReach;       // lane B65: the pass's reach (<= radius); faded out over its last fifth
            float4 _FireLightColorPower; // rgb = warm tint, w = strength
            float _FireLightSeed;

            struct Attributes { float3 posOS : POSITION; };
            struct Varyings { float4 cs : SV_POSITION; float3 posWS : TEXCOORD0; };

            Varyings VertLight(Attributes v)
            {
                Varyings o;
                o.posWS = TransformObjectToWorld(v.posOS);
                o.cs = TransformWorldToHClip(o.posWS);
                return o;
            }

            float3 ReconstructScenePos(Varyings i, out float rawDepth)
            {
                rawDepth = LOAD_TEXTURE2D(_FireSceneDepth, int2(i.cs.xy)).r;
                float d = rawDepth;
            #if !UNITY_REVERSED_Z
                d = lerp(UNITY_NEAR_CLIP_VALUE, 1.0, d);
            #endif
                float3 eye = GetCameraPositionWS();
                float4 a = mul(UNITY_MATRIX_VP, float4(eye, 1.0));
                float4 b = mul(UNITY_MATRIX_VP, float4(i.posWS, 1.0));
                float dz = b.z - a.z;
                float dw = b.w - a.w;
                float denom = dz - d * dw;
                float t = abs(denom) > 1e-7 ? (d * a.w - a.z) / denom : 0.0;
                return eye + (i.posWS - eye) * t;
            }

            half4 FragLight(Varyings i) : SV_Target
            {
                RoomSceneryClip(i.cs);
                float rawDepth;
                float3 worldPos = ReconstructScenePos(i, rawDepth);
                // Ignore skybox / far plane pixels.
            #if UNITY_REVERSED_Z
                if (rawDepth <= 1e-5) return 0;
            #else
                if (rawDepth >= 0.99999) return 0;
            #endif

                float3 lightPos = _FireLightPosRadius.xyz;
                float radius = max(_FireLightPosRadius.w, 1.0);
                // Gentle animated wobble of the virtual light source so shadows/highlights dance subtly.
                float t = _FireTime;
                float s = _FireLightSeed;
                lightPos += float3(sin(t * 5.7 + s) * 0.45, sin(t * 7.9 + s * 2.3) * 0.35, cos(t * 6.3 + s * 1.7) * 0.45);

                float3 toLight = lightPos - worldPos;
                float dist = length(toLight);
                if (dist >= radius) return 0;

                // lane B65: the cube is only as wide as the reach; fade to nothing over its last fifth
                float reach = _FireLightReach > 0.0 ? min(_FireLightReach, radius) : radius;
                if (dist >= reach) return 0;
                float edge = saturate((reach - dist) / (0.2 * reach));
                float u = 1.0 - dist / radius;
                // Smooth quadratic-cubic falloff that reaches zero cleanly at the volume boundary.
                float atten = u * u * (0.45 + 0.55 * u) * edge;

                // Approximate surface normal via screen-space derivatives, oriented toward camera.
                float3 dpdx = ddx(worldPos);
                float3 dpdy = ddy(worldPos);
                float3 n = cross(dpdy, dpdx);
                float nLen2 = dot(n, n);
                float3 viewDir = normalize(GetCameraPositionWS() - worldPos);
                float3 normal = nLen2 > 1e-10 ? n * rsqrt(nLen2) : viewDir;
                if (dot(normal, viewDir) < 0.0) normal = -normal;

                float3 lightDir = toLight / max(dist, 1e-4);
                // Soft wrap diffuse so faces and clothes around the fire catch natural warm light without harsh facets.
                float ndl = saturate((dot(normal, lightDir) + 0.45) / 1.45);
                float flicker = 0.88 + 0.12 * sin(t * 6.8 + s * 9.0) * sin(t * 11.3 + s * 4.1);

                float3 boost = _FireLightColorPower.rgb * (_FireLightColorPower.w * atten * (0.30 + 0.70 * ndl) * flicker);
                if (_FireGamma < 0.5)
                    boost = pow(1.0 + boost, 2.2) - 1.0;
                return half4(boost, 0.0);
            }
            ENDHLSL
        }

        // Pass 2: soft alpha-blended dark soot/smoke wisps for smoky Classic fires (drawn before Pass 0 flames)
        Pass
        {
            Name "RemasterFireSmoke"
            Blend SrcAlpha OneMinusSrcAlpha
            ColorMask RGB
            ZWrite Off
            ZTest LEqual
            Cull Off

            HLSLPROGRAM
            #pragma vertex VertSmoke
            #pragma fragment FragSmoke
            #pragma target 3.5
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Assets/FFXU/Runtime/Shaders/RoomSceneryClip.hlsl"

            float _FireTime;
            float _FireGamma;

            struct VIn
            {
                float3 pos : POSITION;
                float4 a : TEXCOORD0;
                float4 b : TEXCOORD1;
                float4 c : TEXCOORD2;
            };

            struct VOut
            {
                float4 cs : SV_POSITION;
                float4 a : TEXCOORD0;
                float4 b : TEXCOORD1;
            };

            VOut VertSmoke(VIn v)
            {
                VOut o;
                o.cs = TransformWorldToHClip(v.pos);
                o.a = v.a;
                o.b = v.b;
                return o;
            }

            uint SmokeHash3(uint3 p)
            {
                uint h = p.x * 1597334677u ^ p.y * 3812015801u ^ p.z * 2798796415u;
                h = (h ^ (h >> 15)) * 0x2c1b3c6du;
                h ^= h >> 12;
                h *= 0x297a2d39u;
                h ^= h >> 15;
                return h;
            }

            float3 SmokeGrad3(int3 c)
            {
                uint h = SmokeHash3((uint3)c);
                return float3(h & 1023u, (h >> 10) & 1023u, (h >> 20) & 1023u) * (2.0 / 1023.0) - 1.0;
            }

            float SmokeNoise3(float3 p)
            {
                float3 i = floor(p);
                float3 f = p - i;
                int3 c = (int3)i;
                float3 u = f * f * f * (f * (f * 6.0 - 15.0) + 10.0);
                float n000 = dot(SmokeGrad3(c), f);
                float n100 = dot(SmokeGrad3(c + int3(1, 0, 0)), f - float3(1, 0, 0));
                float n010 = dot(SmokeGrad3(c + int3(0, 1, 0)), f - float3(0, 1, 0));
                float n110 = dot(SmokeGrad3(c + int3(1, 1, 0)), f - float3(1, 1, 0));
                float n001 = dot(SmokeGrad3(c + int3(0, 0, 1)), f - float3(0, 0, 1));
                float n101 = dot(SmokeGrad3(c + int3(1, 0, 1)), f - float3(1, 0, 1));
                float n011 = dot(SmokeGrad3(c + int3(0, 1, 1)), f - float3(0, 1, 1));
                float n111 = dot(SmokeGrad3(c + int3(1, 1, 1)), f - float3(1, 1, 1));
                float x0 = lerp(lerp(n000, n100, u.x), lerp(n010, n110, u.x), u.y);
                float x1 = lerp(lerp(n001, n101, u.x), lerp(n011, n111, u.x), u.y);
                return lerp(x0, x1, u.z);
            }

            float4 FragSmoke(VOut i) : SV_Target
            {
                RoomSceneryClip(i.cs);
                float u = i.a.x;
                float v = i.a.y;
                float seed = i.a.z;
                float smokeAlpha = i.b.x;
                float speed = i.b.y;
                float warmTint = i.b.z;
                float t = _FireTime * speed * 0.55;

                float edgeX = smoothstep(1.0, 0.25, abs(u));
                float edgeTop = smoothstep(1.0, 0.35, v);
                float edgeBot = smoothstep(0.0, 0.25, v);
                float win = edgeX * edgeTop * edgeBot;
                if (win <= 0.001) return 0;

                float sway = 0.16 * sin(t * 1.4 + seed * 6.2832 + v * 2.2) * v;
                float spread = lerp(0.55, 0.92, v);
                float x = (u - sway) / max(spread, 0.1);
                float radial = saturate(1.0 - x * x * 1.15);

                float3 np = float3(u * 1.8 + seed * 13.7, v * 2.1 - t * 1.15, t * 0.35 + seed * 5.9);
                float n = 0.65 * SmokeNoise3(np) + 0.35 * SmokeNoise3(np * 2.08 + float3(4.2, 7.1, 2.8));
                float puff = smoothstep(-0.18, 0.55, radial * 0.85 + n * 0.65 - 0.15);
                float alpha = saturate(puff * win * smokeAlpha);
                if (alpha <= 0.002) return 0;

                float underLit = (1.0 - smoothstep(0.0, 0.55, v)) * warmTint;
                float3 soot = float3(0.09, 0.08, 0.08);
                float3 lit = float3(0.30, 0.13, 0.04);
                float3 col = lerp(soot, lit, underLit);
                if (_FireGamma < 0.5) col = pow(max(col, 0.0), 2.2);
                return float4(col, alpha);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
