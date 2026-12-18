// The walkable floor drawn over the restyled room: its tint and grid, the glowing rim along its open edges
// and the gates on the exits. Behind the room's geometry it still shows, dimmer, so the floor's shape reads
// through anything standing on it.
Shader "Hidden/FFXU/Map/Walk"
{
    Properties
    {
        _Colour("Colour", Vector) = (1,1,1,1)
        _Colour2("Second colour", Vector) = (1,1,1,1)
        _Width("Width scale, least pixel width, strength when hidden", Vector) = (1,3,.45,0)
        _Kind("0 floor, 1 rim, 2 gate", Float) = 0
        _Grid("Grid cell", Float) = 50
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            Cull Off ZTest Always ZWrite Off
            Blend SrcAlpha OneMinusSrcAlpha
            ColorMask RGB
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma target 3.5
            #pragma multi_compile _ FFXU_MAP_FOG
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "../MapCommon.hlsl"
            CBUFFER_START(UnityPerMaterial)
            float4 _Colour, _Colour2, _Width;
            float _Kind, _Grid;
            CBUFFER_END
            struct Attributes { float3 p : POSITION; float3 n : NORMAL; float4 colour : COLOR; float2 uv : TEXCOORD0; };
            struct Varyings { float4 clip : SV_POSITION; float3 world : TEXCOORD0; float2 uv : TEXCOORD1; float4 colour : COLOR; float2 pixel : TEXCOORD2; };
            Varyings Vert(Attributes i)
            {
                Varyings o;
                float3 world = i.p;
                float4 at = TransformWorldToHClip(world);
                o.pixel.x = max(at.w, .001) * _MapParams.x;
                // strips: the far side (uv.y 1) moves out along the normal, never thinner than a few pixels
                float reach = length(i.n);
                if (_Kind > .5 && reach > 1e-5)
                    world += i.n / reach * max(reach * _Width.x, _Width.y * o.pixel.x) * i.uv.y;
                o.world = world;
                o.clip = TransformWorldToHClip(world);
                o.pixel.y = o.clip.w;
                o.uv = i.uv;
                o.colour = i.colour;
                return o;
            }
            float4 Frag(Varyings i) : SV_Target
            {
                #ifdef FFXU_MAP_FOG
                float fogVis = MapFogVisibility(MapFogRevealSoft(i.world.xz));
                if (fogVis < .01) discard;
                #endif
                float4 c = _Colour;
                if (_Kind < .5)
                {
                    if (i.colour.r > .5) discard; // the player cannot stand here
                    float2 cell = abs(frac(i.world.xz / _Grid - .5) - .5) * _Grid / i.pixel.x;
                    float grid = 1 - smoothstep(.5, 1.5, min(cell.x, cell.y));
                    c.rgb = lerp(_Colour.rgb, _Colour2.rgb, grid);
                    c.a = lerp(_Colour.a, _Colour2.a, grid);
                }
                else if (_Kind < 1.5)
                {
                    float falloff = pow(saturate(1 - i.uv.y), 2.2);
                    c.rgb = lerp(_Colour.rgb, _Colour2.rgb, falloff * falloff);
                    c.a = _Colour.a * falloff * i.colour.a;
                }
                else
                {
                    float rise = saturate(1 - i.uv.y);
                    c.rgb = lerp(_Colour.rgb, _Colour2.rgb, rise * rise);
                    c.a = _Colour.a * (pow(rise, 1.5) * .85 + step(i.uv.y, .08) * .15);
                }
                float4 aux = LOAD_TEXTURE2D(_MapAuxTex, int2(i.clip.xy));
                float behind = step(aux.z * 1.03 + 3, i.pixel.y);
                c.a *= lerp(1, _Width.z, behind);
                #ifdef FFXU_MAP_FOG
                // lane B501: where the fog volume stands in front of this floor/rim/gate pixel, it must not
                // ghost through the wall — the aux w = negative mist strength marks fog, and its depth (aux z) covers this pixel
                if (aux.w < -.5 && aux.z * 1.03 + 3 < i.pixel.y) discard;
                c.a *= fogVis;
                #endif
                c.rgb = MapLinear(c.rgb);
                return c;
            }
            ENDHLSL
        }
    }
}
