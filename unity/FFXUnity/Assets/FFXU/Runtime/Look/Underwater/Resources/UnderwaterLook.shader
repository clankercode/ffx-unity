// FFXU's underwater look (lane R8), drawn over the world after its geometry and before the game's own effects, so the
// game's bubbles and spells still draw on top as before. Nothing here reads the game's files: every pattern is
// computed (FFXU's caustics field, sines and hashes).
//
// Pass 0 (full screen): reads the world's colour and depth, rebuilds each pixel's world point, and adds
//   - caustics on every surface facing the light (map and characters alike), fading with depth below the surface;
//   - light shafts from the surface: a short march along the view ray through columns of light that run along the
//     light's direction;
//   - depth fog whose colour falls off over distance (red first, then green; blue carries furthest);
//   - a gentle colour (a multiply and a small lift, lane B93): a light blue-green, never a dark wash;
//   - a refraction wobble of the far water only (lane B93: none in a battle; beyond _UwWobble.w elsewhere, and a bent
//     pixel never takes a nearer pixel's colour, so the fighters, their outlines and the UI are never bent). With
//     _UwWobble.w at 0 it bends the whole picture, as lane R8 did.
// Pass 1 (instanced quads): drifting motes in a box around the camera, depth-tested against the world's depth.
//
// Every moving term is a function of _UwTime, the game's clock interpolated between updates (UnderwaterRuntime), so
// it is smooth at any frame rate and at every game speed, and still while the game is paused.
Shader "FFXU/Look/Underwater"
{
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" }
        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Color.hlsl"
        #include "Assets/FFXU/Runtime/Look/Caustics/Caustics.hlsl"

        TEXTURE2D_X(_UwSource);
        TEXTURE2D_X_FLOAT(_UwDepth);
        float _UwStrength;      // 0 off .. 1 on (eases in and out)
        float _UwTime;          // seconds on the game's clock
        float _UwGamma;         // 1: the target holds display (gamma) values
        float4 _UwFogColour;    // rgb: the water's colour (linear); a: how much of the fog colour a far pixel takes
        float4 _UwAbsorb;       // rgb: extinction per world unit for each channel; a: the fog's start distance
        float4 _UwSurface;      // x: the surface height (world y); y: 1 when known; z: light fade per unit below; w: sky fog
        float4 _UwLight;        // xyz: towards the light (world, unit); w: unused
        float4 _UwCaustic;      // x: field units per world unit; y: strength; z: tint mix; w: up-facing exponent
        float4 _UwShafts;       // x: strength; y: column scale (per world unit); z: march length (world); w: samples
        float4 _UwWobble;       // x: amplitude (fraction of the height); y: waves across the height; z: speed; w: start distance (0: everywhere)
        float4 _UwGrade;        // rgb: the colour's multiply (linear; 1 leaves it)
        float4 _UwLift;         // rgb: a small cool lift added after it (linear)
        float4 _UwLightColour;  // rgb: the light's colour (linear)
        float _UwDebug;         // 1: the world point (frac), 2: the normal, 3: the caustics alone
        float4 _UwGate;         // lane B381: x 1: held below _UwSurface.x (a dry room over a pool); y: the soft band (world)

        struct VaryingsQuad
        {
            float4 positionCS : SV_POSITION;
            nointerpolation float eyeUnder : TEXCOORD0;
        };
        VaryingsQuad VertQuad(uint id : SV_VertexID)
        {
            VaryingsQuad o;
            o.positionCS = GetFullScreenTriangleVertexPosition(id);
            o.eyeUnder = _UwGate.x < .5 ? 1
                : smoothstep(0, 1, saturate((_UwSurface.x + _UwGate.y - GetCameraPositionWS().y) / (2 * _UwGate.y)));
            return o;
        }

        float3 ToLinear(float3 c) { return _UwGamma > .5 ? SRGBToLinear(saturate(c)) : c; }
        float3 ToTarget(float3 c) { return _UwGamma > .5 ? LinearToSRGB(saturate(c)) : c; }

        // The scene's world point at a pixel (depth as stored); sky pixels return far along the ray.
        float3 WorldAt(float2 pixel, float raw)
        {
            float2 uv = pixel / _ScaledScreenParams.xy;
            float clipZ = raw;
        #if !UNITY_REVERSED_Z
            clipZ = lerp(UNITY_NEAR_CLIP_VALUE, 1.0, raw);
        #endif
            return ComputeWorldSpacePosition(uv, clipZ, UNITY_MATRIX_I_VP);
        }
        bool IsSky(float raw)
        {
        #if UNITY_REVERSED_Z
            return raw <= 1e-6;
        #else
            return raw >= 1 - 1e-6;
        #endif
        }
        // Finite depth just inside the far clip plane so sky rays stay finite even under infinite projections.
        float SkyRaw()
        {
        #if UNITY_REVERSED_Z
            return 1e-5;
        #else
            return 1 - 1e-5;
        #endif
        }

        // Columns of light along the light's direction: a pattern over the plane across it, slowly drifting.
        float Columns(float3 w)
        {
            float3 l = _UwLight.xyz;
            float2 p = (w.xz - w.y * l.xz / min(l.y, -.2)) * _UwShafts.y;
            float t = _UwTime;
            float a = sin(p.x * 1.00 + p.y * .31 + t * .21) + sin(p.x * -.43 + p.y * 1.13 - t * .17)
                    + .6 * sin(p.x * 2.31 - p.y * 1.71 + t * .37) + .4 * sin(p.x * .77 + p.y * 2.63 + t * .29);
            return pow(saturate(a * .30 + .35), 4);
        }
        // How much surface light reaches a point: 1 at the surface, falling off below it.
        float Reach(float3 w)
        {
            return _UwSurface.y > .5 ? exp(-max(_UwSurface.x - w.y, 0) * _UwSurface.z) : 1;
        }
        float Hash(float2 p) { return frac(sin(dot(p, float2(12.9898, 78.233))) * 43758.5453); }
        // Lane B381 (UnderwaterParams.Wet, the same): how much of the look a world point gets. Held (a dry room over a
        // pool): 1 below the surface, 0 above it, eased over the soft band; the eye under water sees it all, and the eye's
        // side is eased over the same band (a camera crossing the surface never switches the look at once); else 1.
        float WetAt(float3 w, float eyeUnder)
        {
            if (_UwGate.x < .5) return 1;
            float held = smoothstep(0, 1, saturate((_UwSurface.x + _UwGate.y - w.y) / (2 * _UwGate.y)));
            return held + (1 - held) * eyeUnder;
        }
        float Wet(float3 w)
        {
            if (_UwGate.x < .5) return 1;
            float under = smoothstep(0, 1, saturate((_UwSurface.x + _UwGate.y - GetCameraPositionWS().y) / (2 * _UwGate.y)));
            return WetAt(w, under);
        }

        float4 Frag(VaryingsQuad i) : SV_Target
        {
            float2 pixel = i.positionCS.xy;
            float2 size = _ScaledScreenParams.xy;
            float raw = LOAD_TEXTURE2D_X(_UwDepth, uint2(pixel)).r;
            bool sky = IsSky(raw);
            float3 eye = GetCameraPositionWS();
            float3 w = WorldAt(pixel, sky ? SkyRaw() : raw);
            // lane B381: nothing above a held surface is touched (not bent, not graded, no caustics).
            // Compute world-space derivatives before the non-uniform early return so quads straddling the waterline
            // keep valid caustic normals and fully dry waves can exit cleanly without helper lanes.
            float3 cr = cross(ddy(w), ddx(w));
            float wet = WetAt(w, i.eyeUnder);
            if (wet <= 0) return LOAD_TEXTURE2D_X(_UwSource, uint2(pixel));
            float2 at = pixel;
            bool wobbled = false;
            if (_UwWobble.x > 0)
            {
                // the wobble: a slow, gentle bend of the picture (pixels), the same on colour and depth
                float t = _UwTime * _UwWobble.z;
                float k = 6.2831853 * _UwWobble.y / size.y;
                float2 bend = float2(sin(pixel.y * k + t) + .5 * sin(pixel.y * k * 2.3 - t * 1.3),
                                     sin(pixel.x * k * .8 + t * .9) + .5 * sin(pixel.x * k * 1.9 + t * 1.7));
                float amount = 1;
                if (_UwWobble.w > 0)
                {
                    // far water only: a pixel nearer than the start is never bent, and the bend eases in over 10 m
                    float nearDist = sky ? 1e5 : length(w - eye);
                    amount = saturate((nearDist - _UwWobble.w) / 100);
                }
                if (amount > 0)
                {
                    float2 bent = clamp(pixel + bend * _UwWobble.x * size.y * _UwStrength * amount * wet, .5, size - .5);
                    float bentRaw = LOAD_TEXTURE2D_X(_UwDepth, uint2(bent)).r;
                    bool bentSky = IsSky(bentRaw);
                    float3 bentW = WorldAt(bent, bentSky ? SkyRaw() : bentRaw);
                    // never take a nearer pixel's colour or a dry above-water pixel
                    float bentDist = bentSky ? 1e5 : length(bentW - eye);
                    if ((_UwWobble.w <= 0 || bentDist >= _UwWobble.w) && WetAt(bentW, i.eyeUnder) > 0)
                    {
                        at = bent; raw = bentRaw; sky = bentSky; w = bentW; wobbled = true;
                    }
                }
            }
            float4 source = wobbled
                ? SAMPLE_TEXTURE2D_X_LOD(_UwSource, sampler_LinearClamp, at / size, 0)
                : LOAD_TEXTURE2D_X(_UwSource, uint2(pixel));
            float3 baseColour = ToLinear(source.rgb);
            float3 colour = baseColour;
            float3 ray = w - eye;
            float dist = sky ? 1e5 : length(ray);
            float3 dir = ray / max(length(ray), 1e-4);

            // caustics on surfaces that face the light, map and characters alike
            float3 n = dot(cr, cr) > 1e-12 ? normalize(cr) : float3(0, 1, 0);
            if (dot(n, -dir) < 0) n = -n;
            float facing = pow(saturate(dot(n, -_UwLight.xyz)), _UwCaustic.w);
            float3 l = _UwLight.xyz;
            float2 cuv = (w.xz - w.y * l.xz / min(l.y, -.2)) * _UwCaustic.x;
            float caustic = sky ? 0 : Caustics(cuv, _CausticsTone.w) * facing * Reach(w);
            if (_UwDebug > .5 && _UwDebug < 1.5) return float4(frac(w * .05), 1);
            if (_UwDebug > 1.5 && _UwDebug < 2.5) return float4(n * .5 + .5, 1);
            if (_UwDebug > 2.5) return float4(caustic.xxx, 1);
            float3 light = _UwLightColour.rgb;
            colour += colour * light * caustic * _UwCaustic.y + light * caustic * _UwCaustic.y * _UwCaustic.z * .15;
            // the water's gentle colour (lane B93): red a little down, a small cool lift; (1, 1, 1) and 0 leave it
            colour = colour * _UwGrade.rgb + _UwLift.rgb;

            // depth fog, each channel absorbed at its own rate; the far colour is the water's. Clear up to the fog's
            // start (a few metres: the fighters keep their warmth and contrast), then eased in over as much again
            float start = _UwAbsorb.a;
            float d = max(dist - start, 0);
            d *= smoothstep(0, 1, saturate(d / max(start, 1)));
            float3 through = exp(-d * _UwAbsorb.rgb);
            float3 fog = _UwFogColour.rgb * (sky ? _UwSurface.w : 1);
            colour = colour * through + fog * (1 - through) * _UwFogColour.a;

            // light shafts: a march from the eye along the ray (ordered offsets, no per-frame noise)
            int steps = (int)_UwShafts.w;
            float len = min(dist, _UwShafts.z);
            float jitter = Hash(floor(pixel)) / max(steps, 1);
            float shaft = 0;
            [loop] for (int s = 0; s < steps; s++)
            {
                float f = (s + .5) / steps + jitter - .5 / steps;
                float3 p = eye + dir * (len * f);
                // a sample further away is seen through more water
                shaft += Columns(p) * Reach(p) * exp(-len * f * _UwAbsorb.b * 1.5);
            }
            shaft *= len / max(_UwShafts.z, 1e-3) / max(steps, 1);
            colour += light * shaft * _UwShafts.x;

            float3 result = lerp(baseColour, colour, _UwStrength * wet);
            return float4(ToTarget(result), source.a);
        }

        // ---- motes ----
        float4 _UwMotes;        // x: the box's size (world); y: the mote's size (world); z: brightness; w: drift speed
        float4 _UwMoteColour;   // rgb (linear)

        struct VaryingsMote { float4 positionCS : SV_POSITION; float2 corner : TEXCOORD0; float fade : TEXCOORD1; float viewZ : TEXCOORD2; };
        float3 Hash3(float n) { return frac(sin(float3(n, n + 1.31, n + 2.77) * float3(127.1, 311.7, 74.7)) * 43758.5453); }
        VaryingsMote VertMote(uint vertex : SV_VertexID, uint instance : SV_InstanceID)
        {
            VaryingsMote o;
            uint corner = vertex % 6;
            float2 c = float2(corner == 1 || corner == 2 || corner == 4 ? 1 : -1, corner == 2 || corner == 4 || corner == 5 ? 1 : -1);
            float3 seed = Hash3(instance * 1.618 + .5);
            float3 eye = GetCameraPositionWS();
            float box = _UwMotes.x;
            float t = _UwTime * _UwMotes.w;
            // each mote drifts on its own slow path, upward overall, and wraps around a box that follows the camera
            float3 drift = float3(sin(t * (.21 + seed.x * .2) + seed.y * 6.28) * .04, (.35 + .3 * seed.z) * t * .06, cos(t * (.17 + seed.y * .2) + seed.x * 6.28) * .04) * box;
            float3 local = frac(seed + (drift - eye) / box) - .5;
            float3 pos = eye + local * box;
            float wet = Wet(pos);
            if (wet <= 0)
            {
                o.positionCS = 0;
                o.corner = 0;
                o.fade = 0;
                o.viewZ = 0;
                return o;
            }
            float edge = saturate((.5 - max(abs(local.x), max(abs(local.y), abs(local.z)))) * 8);
            float4 view = mul(UNITY_MATRIX_V, float4(pos, 1));
            float size = _UwMotes.y * (.5 + seed.x);
            view.xy += c * size;
            o.positionCS = mul(UNITY_MATRIX_P, view);
            o.corner = c;
            o.viewZ = -view.z;
            float twinkle = .6 + .4 * sin(_UwTime * (1.3 + seed.z * 2) + seed.y * 40);
            o.fade = edge * twinkle * saturate(o.viewZ / (box * .08)) * wet;
            return o;
        }
        float4 FragMote(VaryingsMote i) : SV_Target
        {
            // depth-tested by hand against the world (the depth is read as a texture, not bound)
            float scene = LOAD_TEXTURE2D_X(_UwDepth, uint2(i.positionCS.xy)).r;
        #if UNITY_REVERSED_Z
            clip(i.positionCS.z - scene);
        #else
            clip(scene - i.positionCS.z);
        #endif
            float r = dot(i.corner, i.corner);
            float a = saturate(1 - r);
            a *= a * i.fade * _UwStrength;
            // the water between the eye and the mote
            float3 through = exp(-i.viewZ * _UwAbsorb.rgb * .6);
            float3 c = _UwMoteColour.rgb * through * a * _UwMotes.z;
            return float4(_UwGamma > .5 ? c * .7 : c, 0);
        }
        ENDHLSL

        Pass
        {
            Name "Underwater"
            Cull Off ZTest Always ZWrite Off
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex VertQuad
            #pragma fragment Frag
            ENDHLSL
        }
        Pass
        {
            Name "Motes"
            Cull Off ZTest Always ZWrite Off
            Blend One One
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex VertMote
            #pragma fragment FragMote
            ENDHLSL
        }
    }
}
