// The map's picture from the restyled room: ink lines where the depth breaks or the surface turns (pass 0),
// then, after the floor and the markers are drawn over it, the frame: a vignette and a ring (pass 1) and the
// frame's shape in the alpha channel (pass 2): a circle for the minimap, a rounded panel for the room map.
// Pass 3 carries the room's picture into the frame's view; pass 4 copies one mip of a texture (the tone probe).
Shader "Hidden/FFXU/Map/Composite"
{
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" }
        HLSLINCLUDE
        #pragma target 3.5
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "../MapCommon.hlsl"
        // the frame: corner radius and ring width in pixels, ring strength, vignette strength
        float4 _MapShape;
        // the ink: reach in pixels, the relative depth step that draws a line, strength
        float4 _MapInk;
        float4 _MapInkColour, _MapRingColour;
        float4 Vert(uint id : SV_VertexID) : SV_POSITION { return MapFullscreen(id); }
        float4 Aux(int2 at) { return LOAD_TEXTURE2D(_MapAuxTex, at); }
        float Shape(float4 position) { return MapRoundedBox(MapFramePoint(position), _MapViewport.zw, _MapShape.x); }
        ENDHLSL
        Pass
        {
            Cull Off ZTest Always ZWrite Off
            HLSLPROGRAM
            #pragma vertex VertInk
            #pragma fragment Frag
            #pragma multi_compile _ FFXU_MAP_FOG
            struct InkVert { float4 clip : SV_POSITION; float2 ndc : TEXCOORD0; };
            InkVert VertInk(uint id : SV_VertexID)
            {
                InkVert o;
                o.clip = MapFullscreen(id);
                o.ndc = o.clip.xy;
                return o;
            }
            float4 Frag(InkVert i) : SV_Target
            {
                int2 at = int2(i.clip.xy);
                int k = max(1, (int)_MapInk.x);
                float3 col = LOAD_TEXTURE2D(_MapSceneTex, at).rgb;
                float4 a = Aux(at), e = Aux(at + int2(k, 0)), w = Aux(at - int2(k, 0)), n = Aux(at + int2(0, k)), s = Aux(at - int2(0, k));
                // the second difference: a slope draws no line, a step does
                float bend = max(abs(e.z + w.z - 2 * a.z), abs(n.z + s.z - 2 * a.z)) / max(min(a.z, min(min(e.z, w.z), min(n.z, s.z))), 1);
                float3 normal = MapOctDecode(a.xy);
                float turn = 1 - min(min(dot(normal, MapOctDecode(e.xy)), dot(normal, MapOctDecode(w.xy))),
                    min(dot(normal, MapOctDecode(n.xy)), dot(normal, MapOctDecode(s.xy))));
                float shown = max(a.w, max(max(e.w, w.w), max(n.w, s.w)));
                float ink = saturate(max(smoothstep(_MapInk.y, _MapInk.y * 2.5, bend), smoothstep(.3, .8, turn) * .6)) * shown;
                col = lerp(col, MapLinear(_MapInkColour.rgb), ink * _MapInkColour.a * _MapInk.z);
                #ifdef FFXU_MAP_FOG
                if (_MapFogStyle.x >= .5)
                {
                    float3 wp = mul((float3x3)_MapFogClipToPlane, float3(i.ndc, 1));
                    float2 worldXZ = wp.xy / (abs(wp.z) > 1e-5 ? wp.z : 1e-5);
                    float fogVis = MapFogVisibility(MapFogReveal(worldXZ));
                    // Keep revealed 3D geometry clear even where its ground-plane ray hits an unrevealed cell.
                    float clearVis = saturate(max(a.w, fogVis));
                    float veil = 1 - clearVis;
                    float edgeMist = 4 * fogVis * (1 - fogVis);
                    float noise = MapFogVeilNoise(worldXZ);
                    float3 mistTone = MapLinear(lerp(float3(.036, .088, .114), float3(.088, .175, .205), noise));
                    float3 edgeTone = MapLinear(float3(.110, .215, .240));
                    col = lerp(col, mistTone, veil * .85);
                    col = lerp(col, edgeTone, edgeMist * (.14 + .12 * noise) * (1 - a.w * .5));
                }
                #endif
                return float4(col, 1);
            }
            ENDHLSL
        }
        Pass
        {
            Cull Off ZTest Always ZWrite Off
            Blend One SrcAlpha
            ColorMask RGB
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            float4 Frag(float4 position : SV_POSITION) : SV_Target
            {
                float sd = Shape(position);
                float inside = saturate(-sd / (min(_MapViewport.z, _MapViewport.w) * .5));
                float keep = lerp(1 - _MapShape.w, 1, smoothstep(0, .4, inside));
                float ring = saturate(1 - abs(sd + _MapShape.y * .5 + .5) / (_MapShape.y * .5 + .5)) * _MapShape.z;
                float glow = exp(sd / (_MapShape.y * 3 + 1)) * .16 * _MapShape.z * step(sd, 0);
                float cover = saturate(ring * _MapRingColour.a + glow);
                return float4(MapLinear(_MapRingColour.rgb) * cover, keep * (1 - cover));
            }
            ENDHLSL
        }
        Pass
        {
            Cull Off ZTest Always ZWrite Off
            ColorMask A
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            float4 Frag(float4 position : SV_POSITION) : SV_Target { return float4(0, 0, 0, saturate(.5 - Shape(position))); }
            ENDHLSL
        }
        Pass
        {
            // The room's picture carried into this frame's view. The picture is redrawn a few times a second
            // with a wider view; between redraws the ground plane is mapped exactly from that view to this
            // one (a homography), so the map glides at the full frame rate.
            Cull Off ZTest Always ZWrite Off
            HLSLPROGRAM
            #pragma vertex VertMove
            #pragma fragment FragMove
            TEXTURE2D(_MapBaseTex);
            float4x4 _MapHomography;
            // the picture's half size in its texture's uv, and one texel of it in clip units
            float4 _MapBaseUv;
            struct Move { float4 clip : SV_POSITION; float2 ndc : TEXCOORD0; };
            Move VertMove(float3 p : POSITION)
            {
                Move o;
                o.clip = TransformWorldToHClip(p);
                o.ndc = p.xy;
                return o;
            }
            float4 FragMove(Move i) : SV_Target
            {
                float3 q = mul((float3x3)_MapHomography, float3(i.ndc, 1));
                float2 b = q.xy / max(q.z, 1e-6);
                float inside = step(1e-5, q.z) * step(max(abs(b.x) + _MapBaseUv.z, abs(b.y) + _MapBaseUv.w), 1);
                float3 col = SAMPLE_TEXTURE2D_LOD(_MapBaseTex, sampler_LinearClamp, .5 + b * _MapBaseUv.xy, 0).rgb;
                return float4(lerp(MapLinear(_MapBack.rgb), col, inside), 1);
            }
            ENDHLSL
        }
        Pass
        {
            // A texture's tone: one of its mips copied whole into a small target, which MapRenderer reads back
            // once per texture to tell a flat film (a shadow, a glow) from a painted surface.
            Cull Off ZTest Always ZWrite Off
            HLSLPROGRAM
            #pragma vertex VertProbe
            #pragma fragment FragProbe
            TEXTURE2D(_MapProbeTex);
            float _MapProbeLod;
            struct Probe { float4 clip : SV_POSITION; float2 uv : TEXCOORD0; };
            Probe VertProbe(uint id : SV_VertexID)
            {
                Probe o;
                o.clip = MapFullscreen(id);
                o.uv = o.clip.xy * .5 + .5;
                return o;
            }
            float4 FragProbe(Probe i) : SV_Target { return SAMPLE_TEXTURE2D_LOD(_MapProbeTex, sampler_LinearClamp, i.uv, _MapProbeLod); }
            ENDHLSL
        }
    }
}
