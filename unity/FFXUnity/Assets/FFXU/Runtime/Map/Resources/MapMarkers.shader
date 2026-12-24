// The map's markers: one quad each, placed and turned on the CPU (pixels from the picture's centre), drawn
// as signed-distance shapes with a dark outline so they read over anything. uv runs -1..1 across the quad,
// which is the shape's radius times PAD; the second coordinate set is the shape, its radius in pixels, a
// variant and a pulse. Pass 0 blends onto the map; pass 1 writes sprites with alpha (the UI's icons).
Shader "Hidden/FFXU/Map/Markers"
{
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" }
        HLSLINCLUDE
        #pragma target 3.5
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "../MapCommon.hlsl"
        #define PAD 2.2
        struct Attributes { float3 p : POSITION; float4 colour : COLOR; float4 uv : TEXCOORD0; float4 data : TEXCOORD1; };
        struct Varyings { float4 clip : SV_POSITION; float2 uv : TEXCOORD0; float4 data : TEXCOORD1; float4 colour : COLOR; };
        Varyings Vert(Attributes i)
        {
            Varyings o;
            o.clip = TransformWorldToHClip(i.p);
            o.uv = i.uv.xy; o.data = i.data; o.colour = i.colour;
            return o;
        }
        float Box(float2 p, float2 half, float r) { float2 q = abs(p) - half + r; return length(max(q, 0)) + min(max(q.x, q.y), 0) - r; }
        float Segment(float2 p, float2 a, float2 b) { float2 pa = p - a, ba = b - a; return length(pa - ba * saturate(dot(pa, ba) / dot(ba, ba))); }
        float Cross2(float2 a, float2 b) { return a.x * b.y - a.y * b.x; }
        float Wedge(float2 p, float2 a, float2 b, float2 c)
        {
            // either winding: inside when the point is on the triangle's own side of all three edges
            float side = Cross2(b - a, c - a) < 0 ? -1.0 : 1.0;
            float inside = min(min(Cross2(b - a, p - a) * side, Cross2(c - b, p - b) * side), Cross2(a - c, p - c) * side);
            float edge = min(min(Segment(p, a, b), Segment(p, b, c)), Segment(p, c, a));
            return inside > 0 ? -edge : edge;
        }
        // the player's arrow: a dart, its point along +y (two wedges that share the notch)
        float Dart(float2 p)
        {
            return min(Wedge(p, float2(0, 1.2), float2(.86, -.92), float2(0, -.4)), Wedge(p, float2(0, 1.2), float2(0, -.4), float2(-.86, -.92)));
        }
        // rgb and coverage, straight alpha
        float4 Marker(Varyings i)
        {
            float radius = max(i.data.y, 1);
            float2 p = i.uv * PAD;  // in radii
            float px = 1 / radius;  // one pixel, in radii
            int shape = (int)(i.data.x + .5);
            float variant = i.data.z, pulse = i.data.w;
            float3 fill = i.colour.rgb;
            float aa = px * .75;
            if (shape == 6)
            {
                // a ring that spreads and fades; with variant 1 (a mod's ping, lane B602) it starts at the
                // dot's edge, with a thicker line, and fades evenly: the small ring would not be seen otherwise
                float ring = abs(length(p) - lerp(lerp(.7, 1.35, variant), 2.05, pulse)) - lerp(.07, .2, variant);
                return float4(fill, saturate(.5 - ring / (2 * aa)) * lerp((1 - pulse) * (1 - pulse), 1 - pulse, variant) * i.colour.a);
            }
            float sd, detail = 0;
            if (shape == 1) sd = Dart(p);
            else if (shape == 2)
            {
                // a save sphere: an orb in its ring
                sd = min(length(p) - .66, abs(length(p) - 1.2) - .11);
                detail = saturate(1 - length(p - float2(-.2, .24)) / .46) * .75;
            }
            else if (shape == 3)
            {
                // a chest: a box, its lid's line and clasp; opened, only its outline
                sd = Box(p, float2(1.02, .8), .2);
                if (variant > .5) sd = abs(sd + .14) - .15;
                else detail = -saturate(max(1 - abs(p.y - .14) / .09, 1 - Box(p - float2(0, .06), float2(.17, .22), .04) / .07)) * step(sd, -.12);
            }
            else if (shape == 4)
            {
                // an exit: a diamond with a bright core
                float d = abs(p.x) + abs(p.y);
                sd = (d - 1.1) * .7071;
                detail = saturate(1 - d / .5) * .55;
            }
            else if (shape == 5) sd = Wedge(p, float2(0, 1.05), float2(.9, -.65), float2(-.9, -.65)); // a pointer on the rim
            else if (shape == 7)
            {
                // an Al Bhed primer: an open book, two pages and the spine between them
                sd = Box(p, float2(1.05, .78), .14);
                detail = -saturate(1 - abs(p.x) / .08) * step(abs(p.y), .62) * .9;
                detail += saturate(1 - length(p - float2(-.5, .3)) / .35) * .45;
            }
            else if (shape == 8)
            {
                // a mod's marker: a five-point star, outer points at 1.08 and inner at .5, as ten triangles from
                // the centre (lane B436)
                sd = 1e9;
                [unroll] for (int k = 0; k < 5; k++)
                {
                    float a = 1.5707963 + k * 1.2566371;
                    float2 o = 1.08 * float2(cos(a), sin(a)), n = .5 * float2(cos(a + .6283185), sin(a + .6283185));
                    sd = min(sd, Wedge(p, float2(0, 0), o, n));
                    sd = min(sd, Wedge(p, float2(0, 0), n, 1.08 * float2(cos(a + 1.2566371), sin(a + 1.2566371))));
                }
            }
            else if (shape == 9)
            {
                // a waypoint's pin (lane B602): a round head with a hole, its tip 1.15 below the middle (MapMarkers.PinTip)
                float2 head = p - float2(0, .42);
                sd = min(length(head) - .74, Wedge(p, float2(0, -1.15), float2(.68, .13), float2(-.68, .13)));
                detail = -saturate(1.5 - length(head) / .24);
            }
            else if (shape == 10) sd = abs(length(p) - .8) - .26; // another player without a heading: a ring (lane B602)
            else if (shape == 11) sd = min(length(p) - .8, abs(length(p) - 1.28) - .1); // the legend's ping: a dot, its dark outline, a thin ring
            else sd = length(p) - 1;
            float outline = .26 + px;
            float body = saturate(.5 - sd / (2 * aa));
            float edge = saturate(.5 - (sd - outline) / (2 * aa));
            float shadow = saturate(1 - (sd - outline) / .7);
            float3 lit = saturate(fill * (1 + .22 * saturate(p.y)) + (detail > 0 ? detail : detail * .6));
            float3 dark = float3(.015, .06, .08);
            float3 col = lerp(dark, lit, body);
            float alpha = max(edge, shadow * shadow * .4);
            return float4(col, alpha * i.colour.a);
        }
        ENDHLSL
        Pass
        {
            Cull Off ZTest Always ZWrite Off
            Blend SrcAlpha OneMinusSrcAlpha
            ColorMask RGB
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            float4 Frag(Varyings i) : SV_Target { float4 c = Marker(i); return float4(MapLinear(c.rgb), c.a); }
            ENDHLSL
        }
        Pass
        {
            Cull Off ZTest Always ZWrite Off
            Blend One Zero
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            float4 Frag(Varyings i) : SV_Target { float4 c = Marker(i); return float4(MapLinear(c.rgb), c.a); }
            ENDHLSL
        }
    }
}
