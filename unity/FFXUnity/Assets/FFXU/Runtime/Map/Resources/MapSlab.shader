// A room that has no 3D geometry (the game's painted 2D rooms): its walkable floor as a lit slab with a
// grid, and the slab's sides. Writes the same two targets as the room's surfaces, so the composite inks it.
Shader "Hidden/FFXU/Map/Slab"
{
    Properties
    {
        _Colour("Top", Vector) = (1,1,1,1)
        _Colour2("Shade", Vector) = (0,0,0,1)
        _Grid("Grid cell", Float) = 20
        _Side("Side strip", Float) = 0
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            Cull Off ZTest LEqual ZWrite On
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma target 3.5
            #pragma multi_compile _ FFXU_MAP_FOG
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "../MapCommon.hlsl"
            CBUFFER_START(UnityPerMaterial)
            float4 _Colour, _Colour2;
            float _Grid, _Side;
            CBUFFER_END
            struct Attributes { float3 p : POSITION; float3 n : NORMAL; float2 uv : TEXCOORD0; float4 colour : COLOR; };
            struct Varyings { float4 clip : SV_POSITION; float3 world : TEXCOORD0; float2 uv : TEXCOORD1; float4 colour : COLOR; float2 pixel : TEXCOORD2; };
            struct Targets { float4 colour : SV_Target0; float4 aux : SV_Target1; };
            Varyings Vert(Attributes i)
            {
                Varyings o;
                float3 world = i.p;
                if (_Side > .5) world += i.n * i.uv.y;
                o.world = world;
                o.clip = TransformWorldToHClip(world);
                o.pixel = float2(max(o.clip.w, .001) * _MapParams.x, o.clip.w);
                o.uv = i.uv; o.colour = i.colour;
                return o;
            }
            Targets Frag(Varyings i)
            {
                if (_Side < .5 && i.colour.r > .5) discard; // the player cannot stand here
                #ifdef FFXU_MAP_FOG
                // lane B539: unexplored floor stays drawn as relief under the ground mist
                float reveal = MapFogRevealSoft(i.world.xz);
                float fogVis = MapFogVisibility(reveal);
                #endif
                float3 n = normalize(cross(ddx(i.world), ddy(i.world)) + float3(0, 1e-6, 0));
                if (_Side < .5 && n.y < 0) n = -n;
                float3 col;
                float shown = 1;
                if (_Side < .5)
                {
                    float light = saturate(dot(n, normalize(float3(-.35, .9, .25))));
                    float2 cell = abs(frac(i.world.xz / _Grid - .5) - .5) * _Grid / i.pixel.x;
                    float grid = 1 - smoothstep(.5, 1.5, min(cell.x, cell.y));
                    col = lerp(_Colour2.rgb, _Colour.rgb, .3 + .7 * light);
                    col = lerp(col, saturate(col * 1.35 + .03), grid * .5);
                }
                else
                {
                    float fall = saturate(i.uv.y);
                    col = lerp(_Colour2.rgb * .9, _MapBack.rgb, fall * fall);
                    shown = 1 - fall;
                }
                #ifdef FFXU_MAP_FOG
                col = lerp(MapFogReliefTone(n), col, fogVis);
                float floorY = MapField(i.world).y;
                float mist = MapFogMist(i.world, floorY, fogVis);
                col = lerp(col, MapFogMistTone(i.world), mist);
                // lane B593: the same veil as MapSurface
                float veil = MapFogVeil(fogVis);
                float sideFall = _Side < .5 ? 0 : saturate(i.uv.y); // a side keeps its fall to the background
                col = lerp(col, lerp(MapFogVeilTone(i.world.xz), _MapBack.rgb, sideFall * sideFall), veil);
                col = lerp(col, MAP_FOG_FRONTIER_TONE, MapFogFrontier(i.world.xz, reveal) * .62 * (_Side < .5 ? 1 : shown)
                    * MapFogFrontierGround(i.world.y - floorY));
                shown *= MapFogShapePresence(fogVis) * (_MapFogCensus > .5 ? 1 : (1 - .55 * mist) * MapFogVeilInk(veil));
                #endif
                Targets o;
                o.colour = float4(MapLinear(col), 1);
                o.aux = float4(MapOctEncode(n), i.pixel.y, shown);
                return o;
            }
            ENDHLSL
        }
    }
}
