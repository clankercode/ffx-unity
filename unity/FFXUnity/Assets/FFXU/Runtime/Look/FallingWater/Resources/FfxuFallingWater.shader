// FFXU's falling water (lane R10): the game's own falls, smoothed, in the Remastered look, drawn on the shapes of its
// fall draws held still (FallingWaterShapes) with the texture the game itself gave those draws (never read from its
// files). Every moving term is a function of _FwTime, the water's clock (the game's, interpolated between updates;
// FallingWaterRuntime), so it is smooth at any frame rate and holds still while the game is paused.
//
// Pass 0: the game's texture on the fall, scrolled smoothly (no 30 Hz steps, no swapped UV states), its flipbooks as
//   a steady blend of their frames, soft foam where it lands.
// Pass 1: soft mist and foam puffs where the sheets land (camera-facing quads).
Shader "FFXU/Look/FallingWater"
{
    Properties { _FwTex("Texture", 2D) = "white" {} }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Transparent" }
        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

        float _FwTime;          // seconds of the water's flow

        TEXTURE2D(_FwTex);
        // as ClassicEffect: 1 wraps, 2 mirrors, more clamps (5: by its size)
        float Address(float v, float mode)
        {
            if (mode < 1.5) return frac(v);
            if (mode < 2.5) return 1 - abs(frac(v * .5) * 2 - 1);
            return saturate(mode > 4.5 ? abs(v) : v);
        }
        // the game's texture for a draw at a smoothly scrolled uv (the game samples (u, 1 - v))
        float4 GameTexture(float4 uv, float4 address)
        {
            float2 at = uv.xy + uv.zw * _FwTime;
            at = float2(at.x, 1 - at.y);
            if (address.x < 1.5 && address.y < 1.5) return SAMPLE_TEXTURE2D(_FwTex, sampler_TrilinearRepeat, at);
            return SAMPLE_TEXTURE2D(_FwTex, sampler_TrilinearClamp, float2(Address(at.x, address.x), Address(at.y, address.y)));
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
        ENDHLSL

        // ---- pass 0: the game's texture, scrolled smoothly ----
        Pass
        {
            Name "Sheet"
            Cull Off ZWrite Off ZTest LEqual
            Blend One OneMinusSrcAlpha
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma target 3.5
            // uv: the game's uv, the scroll (texture units a second); fall: across, down, down 0..1, seed;
            // kind: part (0 sheet, 1 strip, 2 splash), blend (0 by alpha, 1 added by alpha, 2 added), form;
            // address: the game's u and v address modes, the draw's share (a flipbook frame's 1/8)
            struct A { float3 p : POSITION; float4 c : COLOR; float4 uv : TEXCOORD0; float4 fall : TEXCOORD1;
                float4 kind : TEXCOORD2; float4 address : TEXCOORD3; };
            struct V { float4 p : SV_POSITION; float4 c : COLOR; float4 uv : TEXCOORD0; float4 fall : TEXCOORD1;
                float4 kind : TEXCOORD2; float4 address : TEXCOORD3; };
            V Vert(A i)
            {
                V o; o.p = TransformWorldToHClip(i.p); o.c = i.c; o.uv = i.uv; o.fall = i.fall; o.kind = i.kind;
                o.address = i.address; return o;
            }
            float4 Frag(V i) : SV_Target
            {
                float4 t = GameTexture(i.uv, i.address);
                float4 c = saturate(t * i.c * 2);
                // a clamped fall holds its picture still: a soft shimmer runs down it instead
                bool still = i.address.x > 2.5 || i.address.y > 2.5;
                if (still && i.kind.x < 1.5)
                    c *= .8 + .4 * Noise2(float2(i.fall.x * .08 + i.fall.w * 9, (i.fall.y - _FwTime * 160) * .025));
                float part = i.kind.x, form = i.kind.z;
                if (form > .5 && form < 1.5) c.rgb = c.a * min(c.rgb, 1);
                // a splash breathes a little instead of holding one picture
                if (part > 1.5) c *= .75 + .25 * sin(_FwTime * 3.1 + i.fall.w * 6.2831);
                // soft foam where a sheet or a strip lands
                float down = i.fall.z;
                float foam = part < 1.5 ? smoothstep(.82, 1, down) * Noise2(float2(i.fall.x * .06, i.fall.y * .05 - _FwTime * 2.2)) : 0;
                c.rgb = lerp(c.rgb, float3(.95, .97, 1), foam * .6);
                c.a = saturate(c.a + foam * .25);
                // the game's blend, as one premultiplied blend (0 SrcAlpha/InvSrcAlpha, 1 SrcAlpha/One,
                // 2 One/One, 3 One/InvSrcAlpha, 4 One/Zero): added draws put no alpha into the target
                float b = i.kind.y;
                bool byAlpha = b < 1.5;
                float3 rgb = byAlpha ? c.rgb * c.a : c.rgb;
                float outA = (b > .5 && b < 2.5) ? 0 : (b > 3.5 ? 1 : c.a);
                // a flipbook frame's share of the steady blend
                return float4(rgb, outA) * i.address.z;
            }
            ENDHLSL
        }

        // ---- pass 1: mist and foam puffs where the sheets land ----
        Pass
        {
            Name "Mist"
            Cull Off ZWrite Off ZTest LEqual
            Blend One OneMinusSrcAlpha
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma target 3.5
            // a: corner xy, kind (0 mist, 2 foam), seed; b: size
            struct A { float3 p : POSITION; float4 a : TEXCOORD0; float4 b : TEXCOORD1; };
            struct V { float4 p : SV_POSITION; float2 corner : TEXCOORD0; float4 look : TEXCOORD1; };
            V Vert(A i)
            {
                float kind = i.a.z, seed = i.a.w, size = i.b.x;
                float r1 = Hash1(seed * 13.7), r2 = Hash1(seed * 7.3 + 1.1);
                float2 dir = float2(cos(r1 * 6.2831), sin(r1 * 6.2831));
                float3 at = i.p;
                float scale, alpha;
                if (kind < .5)
                {   // soft mist: a slow rise and spread
                    float life = 3.5 + r2 * 1.5, age = frac(_FwTime / life + seed);
                    at += float3(dir.x, 0, dir.y) * age * size * .5 + float3(0, age * size * .7, 0);
                    scale = size * (.6 + .9 * age); alpha = .20 * sin(3.14159 * age);
                }
                else
                {   // a foam puff where the water lands
                    float life = 1.4 + r2, age = frac(_FwTime / life + seed);
                    at += float3(dir.x, 0, dir.y) * age * size * .35 + float3(0, age * size * .3, 0);
                    scale = size * (.5 + .8 * age); alpha = .50 * sin(3.14159 * age);
                }
                float3 right = UNITY_MATRIX_V[0].xyz, upv = UNITY_MATRIX_V[1].xyz;
                at += (right * i.a.x + upv * i.a.y) * scale;
                V o; o.p = TransformWorldToHClip(at); o.corner = i.a.xy; o.look = float4(alpha, kind, seed, 0); return o;
            }
            float4 Frag(V i) : SV_Target
            {
                float r = length(i.corner);
                float soft = pow(saturate(1 - r), 1.6);
                // broken up by a slowly turning noise
                float n = .55 + .65 * Noise2(i.corner * 2.2 + i.look.z * 31 + _FwTime * .15);
                float a = saturate(soft * n * i.look.x);
                float3 colour = float3(.92, .96, 1) * lerp(.85, 1, saturate(i.corner.y * .5 + .5));
                return float4(colour * a, a);
            }
            ENDHLSL
        }
    }
}
