// FFXU (lane B463b, airship-map-design): the drawn looks' one sheet, a grid lifted by the field's height in the vertex
// stage and drawn by style in the fragment stage. Every line is a screen-space band on a smooth field (the coast's
// signed distance, the height), so it stays one width in pixels at any distance and never stair-steps.
//   _Style 0, Cartographer's Vellum: parchment, a watercolour wash along the coast, water-lines, an inked coast, slope
//            hatching (one direction, a second on the darkest slopes), faint form lines, a deckled and aged sheet edge.
//   _Style 1, Fahrenheit Chart Table: a slate relief lit by the stage's key, a shoal glow, depth lines at sea, a
//            graticule, fine contours (every fifth stronger) and a bright coast line.
Shader "FFXU/AirshipLook/Sheet"
{
    Properties
    {
        _Field("Field", 2D) = "black" {}
        _Style("Style", Float) = 0
        _Relief("Relief", Float) = 1
        _Paper("Paper", Vector) = (0.5, 0.5, 0.5, 1)
        _Sea("Sea", Vector) = (0.5, 0.5, 0.5, 1)
        _Shoal("Shoal", Vector) = (0.5, 0.5, 0.5, 1)
        _Land("Land", Vector) = (0.5, 0.5, 0.5, 1)
        _Peak("Peak", Vector) = (0.5, 0.5, 0.5, 1)
        _Ink("Ink", Vector) = (0.5, 0.5, 0.5, 1)
        _Line("Line", Vector) = (0.5, 0.5, 0.5, 1)
        _Accent("Accent", Vector) = (0.5, 0.5, 0.5, 1)
    }
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "Queue" = "AlphaTest" "RenderType" = "TransparentCutout" "IgnoreProjector" = "True" }
        Pass
        {
            Name "UniversalForward"
            Tags { "LightMode" = "UniversalForward" }
            ZWrite On
            ZTest LEqual
            Cull Back
            AlphaToMask On
            ColorMask RGB

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Assets/FFXU/Runtime/AirshipMap/Look/AirshipLook.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float4 _Field_ST;
                float4 _Paper, _Sea, _Shoal, _Land, _Peak, _Ink, _Line, _Accent; // linear rgb
                float _Style;
                float _Relief;       // stage units per unit of display height
            CBUFFER_END

            struct Attributes { float4 positionOS : POSITION; float2 uv : TEXCOORD0; };
            struct Varyings { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; float3 positionWS : TEXCOORD1; };

            Varyings Vert(Attributes v)
            {
                Varyings o;
                float4 fld = SampleField(v.uv);
                float lift = max(fld.r, 0.0) * _Relief * saturate(-fld.g * 0.6 + 0.5);
                float3 p = v.positionOS.xyz + float3(0, lift, 0);
                o.positionWS = TransformObjectToWorld(p);
                o.positionCS = TransformWorldToHClip(o.positionWS);
                o.uv = v.uv;
                return o;
            }

            float Px(float px) { return px * _AirshipPxScale; }

            half4 Vellum(Varyings i, float4 fld)
            {
                float2 p = i.positionWS.xz;
                // the hand: a slow wobble on every inked line
                float s = fld.g + (Fbm(p * 0.33 + 4.1) - 0.5) * 0.45;
                float edge = min(min(i.uv.x, 1.0 - i.uv.x), min(i.uv.y, 1.0 - i.uv.y)) * _AirshipStageSize;
                float deckle = edge - 0.35 - 0.55 * Fbm(p * 1.3 + 9.0);
                float cover = EdgeCover(deckle); // Frag clips on it (vellum only)

                float fibre = 0.955 + 0.06 * Fbm(p * float2(1.9, 0.7) + 2.0) + 0.03 * (ValueNoise(p * 7.0) - 0.5);
                float stain = 1.0 - 0.07 * smoothstep(0.55, 0.9, Fbm(p * 0.045 + 13.0));
                float age = 1.0 - 0.22 * exp(-edge / 3.0);
                float3 paper = _Paper.rgb * fibre * stain * age;

                float3 c;
                if (s > 0.0)
                {
                    // sea: a wash laid along the coast, then water-lines drawn outward, each fainter
                    float wash = 0.16 + 0.58 * exp(-s / 3.2);
                    c = lerp(paper, paper * _Sea.rgb * 1.25, wash);
                    float lines = 0.0;
                    lines = max(lines, 0.58 * LineCover(s - 0.75, Px(0.45)));
                    lines = max(lines, 0.42 * LineCover(s - 1.75, Px(0.42)));
                    lines = max(lines, 0.28 * LineCover(s - 3.05, Px(0.4)));
                    lines = max(lines, 0.16 * LineCover(s - 4.7, Px(0.38)));
                    c = lerp(c, _Line.rgb, lines);
                }
                else
                {
                    // land: the slope's light from the north-west, hatched where it falls away from it
                    // hachures only where the ground falls away from the light: measured against flat ground's own
                    // light (round 2 measured against a fixed 0.93 and hatched every flat field)
                    float3 n = FieldNormal(i.uv, 14.0);
                    float3 hl = normalize(float3(-0.55, 0.75, 0.38));
                    float lit = saturate(dot(n, hl));
                    float dark = saturate((hl.y - lit) * 3.2) * saturate(-s * 0.9);
                    float h1 = (p.x + p.y) * 1.55, h2 = (p.x - p.y) * 1.55;
                    float hatch = PeriodicLine(h1, Px(0.32) + dark * Px(0.9)) * smoothstep(0.08, 0.16, dark);
                    hatch = max(hatch, PeriodicLine(h2, Px(0.32)) * smoothstep(0.5, 0.6, dark));
                    float3 land = _Land.rgb * fibre * stain * age;
                    c = lerp(land, _Line.rgb, hatch * 0.5);
                    // form lines: the height in seven steps, faint
                    float form = PeriodicLine(fld.r * 7.0, Px(0.35)) * smoothstep(0.03, 0.12, fld.r);
                    c = lerp(c, _Line.rgb, form * 0.22);
                    // a hand-tinted edge just inside the coast
                    c = lerp(c, c * float3(0.93, 0.88, 0.8), exp(s / 0.9) * 0.6);
                }
                // the coast itself, inked
                c = lerp(c, _Ink.rgb, LineCover(s, Px(0.85)));
                c *= StageLight(float3(0, 1, 0), 1.0, 1.0);
                return half4(Dither(c, i.positionCS.xy), cover);
            }

            half4 Chart(Varyings i, float4 fld)
            {
                float2 p = i.positionWS.xz;
                float s = fld.g;
                float3 c;
                if (s > 0.0)
                {
                    float shoal = exp(-s / 2.6);
                    c = lerp(_Sea.rgb, _Shoal.rgb, shoal);
                    float depth = 0.0;
                    depth = max(depth, 0.35 * LineCover(s - 2.0, Px(0.4)));
                    depth = max(depth, 0.25 * LineCover(s - 5.0, Px(0.4)));
                    depth = max(depth, 0.16 * LineCover(s - 9.5, Px(0.4)));
                    c = lerp(c, _Line.rgb * 0.7, depth);
                }
                else
                {
                    float3 n = FieldNormal(i.uv, _Relief);
                    float3 albedo = lerp(_Land.rgb, _Peak.rgb, smoothstep(0.1, 0.9, fld.r));
                    c = albedo * StageLight(n, lerp(0.4, 1.0, fld.b), fld.a);
                    float h10 = fld.r * 10.0;
                    float contour = PeriodicLine(h10, Px(0.35)) * 0.3;
                    float major = PeriodicLine(fld.r * 2.0, Px(0.55)) * 0.55;
                    c = lerp(c, _Line.rgb, max(contour, major) * smoothstep(0.02, 0.08, fld.r));
                }
                // graticule every 10 units, stronger every 50
                float gx = PeriodicLine(p.x / 10.0, Px(0.35)), gz = PeriodicLine(p.y / 10.0, Px(0.35));
                float grid = max(gx, gz) * (s > 0.0 ? 0.12 : 0.06);
                c = lerp(c, _Line.rgb, grid);
                c = lerp(c, _Line.rgb * 1.15, LineCover(s, Px(0.7)) * 0.85);
                return half4(Dither(c, i.positionCS.xy), 1.0);
            }

            half4 Frag(Varyings i) : SV_Target
            {
                float4 fld = SampleField(i.uv);
                // one style per pixel, a real branch on the material's uniform: HLSL's ?: runs both sides, which ran a
                // clip() inside Vellum for the chart too (round 3: its glass edge was cut) and drew both styles for every
                // pixel (the stage-1 cost run). The deckle clip is the vellum's alone.
                [branch] if (_Style < 0.5)
                {
                    half4 vellum = Vellum(i, fld);
                    clip(vellum.a - 0.001);
                    return vellum;
                }
                return Chart(i, fld);
            }
            ENDHLSL
        }
    }
}
