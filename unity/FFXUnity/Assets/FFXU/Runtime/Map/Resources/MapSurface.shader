// The room's real geometry, restyled for the minimap and the room map: the map's own textures and baked
// vertex light reduced to a two-tone ramp with a little of their hue, faded out away from the walkable floor.
// Writes the colour and, to a second target, the normal, depth and ink strength the composite draws lines from.
// Single-sided parts keep the game's culling, so a room opens up when seen from above its ceiling.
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
        [Enum(UnityEngine.Rendering.CullMode)] _Cull("Cull", Float) = 2
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            Cull [_Cull] ZTest LEqual ZWrite On
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma target 3.5
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "../MapCommon.hlsl"
            TEXTURE2D(_Tex); SAMPLER(sampler_Tex);
            CBUFFER_START(UnityPerMaterial)
            float4 _Tint;
            float _Cut, _TwoSided, _Flat, _Uv1, _Cull;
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
                bool gone = away > _MapFade.x || height > _MapFade.z || (_TwoSided > .5 && height > _MapFade.w) || (_Cut > 0 && c.a < _Cut);
                if (gone) discard;
                float3 g = saturate(Curve(c.rgb * _ffx_colour_scale));
                float lum = dot(g, float3(.299, .587, .114));
                float3 ramp = lerp(_MapDark.rgb, _MapLight.rgb, smoothstep(.02, .85, lum));
                float3 hue = g / max(lum, .08);
                float3 col = lerp(ramp, saturate(ramp * hue), _MapLight.a);
                float3 n = normalize(i.normal + float3(0, 1e-4, 0));
                if (dot(n, _MapEye - i.world) < 0) n = -n; // two-sided parts: the side that faces the map's camera
                col *= .8 + .2 * saturate(n.y);
                if (_Flat > .5) col = _MapWater.rgb * (.9 + .2 * lum);
                float fade = max(smoothstep(_MapFade.x * .25, _MapFade.x, away), .9 * smoothstep(_MapFade.y, _MapFade.z, height));
                fade = max(fade, .9 * smoothstep(40, 220, -height));
                col = lerp(col, _MapBack.rgb, fade);
                Targets o;
                o.colour = float4(MapLinear(col), 1);
                o.aux = float4(MapOctEncode(n), i.depth, 1 - fade);
                return o;
            }
            ENDHLSL
        }
    }
}
