// FFXU (lane B512, battle-entry-effect): the story battles' entry effect on the world camera's picture (EntryPass.cs).
// Pass 0 (Trail): one step of the game's zoom blur: to = lerp(live, zoom(from), weight), the zoom about the middle as
// the game's BlurEffectEx_blur takes it. Pass 1 (Over): the trail over the picture, by its share. Pass 2 (Lines): the
// game's radial lines, as its packet blends them: the line's colour by its alpha over the picture.
Shader "Hidden/FFXU/BattleEntry"
{
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" }
        Cull Off ZWrite Off ZTest Always

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

        TEXTURE2D(_EntryFrom);
        TEXTURE2D(_EntryLive);
        float _EntryWeight, _EntryAlpha, _EntrySoft, _EntryShare;
        float4 _EntryZoom, _EntrySize;

        // A full-screen triangle (its vertex id) and the texcoord of a picture the same size as the target, as Core
        // RP's GetFullScreenTriangleVertexPosition and GetFullScreenTriangleTexCoord have them (its blits write the
        // buffers sampled here). On the screen p runs 0..1: it is the texcoord (v turned over on platforms that start
        // their UVs at the top, where v = 0 is the top of a picture). Nothing is to be taken off p: halving it took
        // the picture's bottom-left quarter and stretched it over the target, so every step zoomed the trail into its
        // own corner.
        void Screen(uint id, out float4 position, out float2 uv)
        {
            float2 p = float2((id << 1) & 2, id & 2);
            position = float4(p * 2.0 - 1.0, 0.0, 1.0);
            #if UNITY_UV_STARTS_AT_TOP
                uv = float2(p.x, 1.0 - p.y);
            #else
                uv = p;
            #endif
        }

        struct ScreenA { uint id : SV_VertexID; };
        struct ScreenV
        {
            float4 positionCS : SV_POSITION;
            float2 uv : TEXCOORD0;
        };

        ScreenV ScreenVert(ScreenA a)
        {
            ScreenV o;
            Screen(a.id, o.positionCS, o.uv);
            return o;
        }
        ENDHLSL

        Pass
        {
            Name "Trail"
            HLSLPROGRAM
            #pragma vertex ScreenVert
            #pragma fragment TrailFrag

            float4 TrailFrag(ScreenV i) : SV_Target
            {
                // param50 = (1 / a, 1 / b, (1 - 1 / a) u, (1 - 1 / b) v): zoom a, b about (u, v)
                float2 inv = rcp(_EntryZoom.xy);
                float2 zoomed = i.uv * inv + (1.0 - inv) * 0.5;
                float4 from = SAMPLE_TEXTURE2D(_EntryFrom, sampler_LinearClamp, zoomed);
                float4 live = SAMPLE_TEXTURE2D(_EntryLive, sampler_LinearClamp, i.uv);
                return lerp(live, from, _EntryWeight);
            }
            ENDHLSL
        }

        Pass
        {
            Name "Over"
            Blend SrcAlpha OneMinusSrcAlpha
            HLSLPROGRAM
            #pragma vertex ScreenVert
            #pragma fragment OverFrag

            float4 OverFrag(ScreenV i) : SV_Target
            {
                return float4(SAMPLE_TEXTURE2D(_EntryFrom, sampler_LinearClamp, i.uv).rgb, _EntryAlpha);
            }
            ENDHLSL
        }

        Pass
        {
            Name "Lines"
            Blend SrcAlpha OneMinusSrcAlpha
            HLSLPROGRAM
            #pragma vertex LineVert
            #pragma fragment LineFrag

            struct LineA
            {
                float4 positionOS : POSITION;
                float2 uv : TEXCOORD0;
                float4 colour : COLOR;
            };
            struct LineV
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                float4 colour : COLOR;
            };

            // window pixels, y down, to clip space, and the picture's texcoord there
            LineV LineVert(LineA a)
            {
                LineV o;
                float2 p = a.positionOS.xy / _EntrySize.xy;
                o.positionCS = float4(p.x * 2.0 - 1.0, 1.0 - p.y * 2.0, 0.0, 1.0);
                o.uv = a.uv;
                o.colour = a.colour;
                return o;
            }

            float4 LineFrag(LineV i) : SV_Target
            {
                // across: 1 in the middle of the line, 0 at its edge; Classic is flat to the edge, Remastered falls off
                float across = 1.0 - i.uv.x * i.uv.x;
                float shape = lerp(1.0, across * across, _EntrySoft);
                return float4(i.colour.rgb, i.colour.a * shape);
            }
            ENDHLSL
        }
    }
}
