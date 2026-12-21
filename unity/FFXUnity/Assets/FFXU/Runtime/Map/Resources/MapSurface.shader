// The room's real geometry, restyled for the minimap and the room map: the map's own textures and baked
// vertex light reduced to a two-tone ramp with a little of their hue, faded out away from the walkable floor.
// Writes the colour and, to a second target, the normal, depth and ink strength the composite draws lines from.
// Single-sided parts keep the game's culling, so a room opens up when seen from above its ceiling. Two-sided
// parts are cut above head height where they hang over the walkable floor (a ceiling, an awning over the path),
// and kept beside it (the roof of a hut one cannot enter).
// Pass 0 draws the solid parts. Pass 1 draws the surfaces the game blends over them (ground mixes, planks,
// decals), in the game's order and with its depth test: each pixel covers what is below it by its alpha, cut
// under _Layer.x and full from _Layer.y (_Layer.z marks a layer's material), so a faint overlay (a light shaft, a shadow) draws nothing. The second
// target is never blended: where a layer draws at all, the lines are the layer's.
Shader "Hidden/FFXU/Map/Surface"
{
    Properties
    {
        _Tex("Texture", 2D) = "white" {}
        _Tint("Tint", Vector) = (1,1,1,1)
        _Cut("Alpha cut", Float) = 0
        _TwoSided("Two sided", Float) = 0
        _Flat("Water", Float) = 0
        _Uv1("Second UV set", Float) = 0
        _Layer("Layer: alpha cut, alpha full, is a layer", Vector) = (.5,.9,0,0)
        [Enum(UnityEngine.Rendering.CompareFunction)] _ZTest("Layer depth test", Float) = 4
        [Enum(UnityEngine.Rendering.CullMode)] _Cull("Cull", Float) = 2
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" }
        HLSLINCLUDE
        #pragma target 3.5
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "../MapCommon.hlsl"
        TEXTURE2D(_Tex); SAMPLER(sampler_Tex);
        CBUFFER_START(UnityPerMaterial)
        float4 _Tint;
        float4 _Layer;
        float _Cut, _TwoSided, _Flat, _Uv1, _Cull, _ZTest;
        CBUFFER_END
        // the room's colour scale, as the game's look sets it for the classic shaders
        float3 _ffx_colour_scale;
        struct Attributes { float3 p : POSITION; float3 n : NORMAL; float2 uv : TEXCOORD0; float2 uv1 : TEXCOORD1; float4 colour : COLOR; };
        struct Varyings { float4 clip : SV_POSITION; float3 world : TEXCOORD0; float3 normal : TEXCOORD1; float2 uv : TEXCOORD2; float4 colour : COLOR; float depth : TEXCOORD3; };
        struct Targets { float4 colour : SV_Target0; float4 aux : SV_Target1; };
        Varyings Vert(Attributes i)
        {
            Varyings o;
            o.world = TransformObjectToWorld(i.p);
            o.clip = TransformWorldToHClip(o.world);
            o.depth = o.clip.w;
            o.normal = TransformObjectToWorldNormal(i.n);
            o.uv = _Uv1 > .5 ? i.uv1 : i.uv;
            o.colour = i.colour;
            return o;
        }
        // the classic pipeline's tone curve (ClassicSurface.hlsl): the maps' colours are stored at half scale
        float3 Curve(float3 x) { return min(x, .4) * 2.1 + clamp(x, .4, .58) * 1.08 - .47; }
        Targets Frag(Varyings i)
        {
            // a mip lower than the screen asks for: the map wants the surface's tone, not its grain
            float4 c = SAMPLE_TEXTURE2D_BIAS(_Tex, sampler_Tex, i.uv, 1.5) * i.colour * _Tint;
            float2 field = MapField(i.world);
            float away = field.x, height = i.world.y - field.y;
            bool gone = away > _MapFade.x || height > _MapFade.z || (_TwoSided > .5 && height > _MapFade.w && away < _MapParams.y) || (_Cut > 0 && c.a < _Cut);
            float cover = 1;
            if (_Layer.z > .5)
            {
                cover = saturate((c.a - _Layer.x) / max(_Layer.y - _Layer.x, 1e-3));
                gone = gone || cover < .02;
            }
            if (gone) discard;
            #ifdef FFXU_MAP_FOG
            // lane B539: unexplored surfaces stay drawn (as relief under mist), so the room keeps its shape
            float reveal = MapFogRevealSoft(i.world.xz);
            float fogVis = MapFogVisibility(reveal);
            #endif
            float3 g = saturate(Curve(c.rgb * _ffx_colour_scale));
            float lum = dot(g, float3(.299, .587, .114));
            float3 ramp = lerp(_MapDark.rgb, _MapLight.rgb, smoothstep(.02, .85, lum));
            float3 hue = g / max(lum, .08);
            float3 col = lerp(ramp, saturate(ramp * hue), _MapLight.a);
            float3 n = normalize(i.normal + float3(0, 1e-4, 0));
            if (dot(n, _MapEye - i.world) < 0) n = -n; // two-sided parts: the side that faces the map's camera
            col *= .8 + .2 * saturate(n.y);
            if (_Flat > .5) col = _MapWater.rgb * (.9 + .2 * lum);
            float fade = max(smoothstep(_MapFade.x * .4, _MapFade.x, away), .9 * smoothstep(_MapFade.y, _MapFade.z, height));
            fade = max(fade, .9 * smoothstep(40, 220, -height));
            col = lerp(col, _MapBack.rgb, fade);
            #ifdef FFXU_MAP_FOG
            if (_MapFogCensus > .5)
            {
                if (fogVis < .5)
                {
                    // the census's baseline pass: every fragment drawn, unrevealed ones magenta (a colour no map
                    // surface reaches), so the picture holds exactly the unrevealed geometry that is visible —
                    // strict over the whole room, including geometry past the fog grid's edge
                    Targets o;
                    o.colour = float4(1, 0, 1, 1);
                    o.aux = float4(MapOctEncode(n), i.depth, MapFogCensusZone(away, height, fade, fogVis)); // lane B593: the zone
                    return o;
                }
            }
            // lane B539: explored keeps its look; unexplored keeps only its shape (a relief lit by the normal,
            // no texture and no hue), and the ground mist settles over it, thickest on unexplored floors
            float3 relief = lerp(MapFogReliefTone(n), _MapBack.rgb, fade);
            col = lerp(relief, col, fogVis);
            // geometry the map fades out (far, high or deep) takes the mist out with it, so faded unexplored
            // shapes never read brighter than faded explored ones
            float mist = MapFogMist(i.world, field.y, fogVis) * (1 - fade);
            col = lerp(col, MapFogMistTone(i.world), mist);
            // lane B593: the veil hides the layout under one xz haze (no normal, no floor band, little ink)
            float veil = MapFogVeil(fogVis);
            col = lerp(col, lerp(MapFogVeilTone(i.world.xz), _MapBack.rgb, fade), veil);
            // the frontier: a lit line where explored meets unexplored, on the ground and over the mist
            col = lerp(col, MAP_FOG_FRONTIER_TONE, MapFogFrontier(i.world.xz, reveal) * .62 * (1 - fade)
                * MapFogFrontierGround(i.world.y - field.y));
            #endif
            Targets o;
            o.colour = float4(MapLinear(col), cover);
            #ifdef FFXU_MAP_FOG
            // the census pass writes the mist-free presence, so the census can tell how much the mist took
            o.aux = float4(MapOctEncode(n), i.depth, (1 - fade) * MapFogShapePresence(fogVis)
                * (_MapFogCensus > .5 ? 1 : (1 - .55 * mist) * MapFogVeilInk(veil)));
            #else
            o.aux = float4(MapOctEncode(n), i.depth, 1 - fade);
            #endif
            return o;
        }
        ENDHLSL
        Pass
        {
            Cull [_Cull] ZTest LEqual ZWrite On
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile _ FFXU_MAP_FOG
            ENDHLSL
        }
        Pass
        {
            Cull [_Cull] ZTest [_ZTest] ZWrite On
            Blend 0 SrcAlpha OneMinusSrcAlpha, One OneMinusSrcAlpha
            Blend 1 One Zero
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile _ FFXU_MAP_FOG
            ENDHLSL
        }
    }
}
