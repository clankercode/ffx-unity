// Lane B501 (map-fog-walls): the fog of war as a volume, not a screen veil. One top quad covers the room's
// bounding box at its highest point (the mask fades the reveal, so the B397 animation and both looks work
// unchanged), and MapFog.BuildVolumeWalls fills a mesh with vertical walls along every edge where a revealed
// cell meets an unrevealed one, down to the room's lowest point — so a tilted or side-on map hides the whole
// unrevealed column instead of showing cut-away geometry. Writes the fog to the aux target too (w = -1), so
// the composite draws no ink through it and the walk layer knows fog stands in front.
Shader "Hidden/FFXU/Map/Fog"
{
    Properties
    {
        _Side("0 top, 1 wall", Float) = 0
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" }
        HLSLINCLUDE
        #pragma target 3.5
        #define FFXU_MAP_FOG
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "../MapCommon.hlsl"
        CBUFFER_START(UnityPerMaterial)
        float _Side;
        CBUFFER_END
        struct Attributes { float3 p : POSITION; float3 n : NORMAL; float2 uv : TEXCOORD0; };
        struct Varyings { float4 clip : SV_POSITION; float3 world : TEXCOORD0; float3 normal : TEXCOORD1; float2 uv : TEXCOORD2; float4 colour : COLOR; float v : TEXCOORD3; };
        struct Targets { float4 colour : SV_Target0; float4 aux : SV_Target1; };
        Varyings Vert(Attributes i)
        {
            Varyings o;
            o.world = TransformObjectToWorld(i.p);
            o.clip = TransformWorldToHClip(o.world);
            o.normal = TransformObjectToWorldNormal(i.n);
            o.uv = i.uv;
            o.v = i.uv.y;
            o.colour = 1;
            return o;
        }
        Targets Frag(Varyings i)
        {
            float3 mist = MapLinear(float3(.036, .088, .114)), edge = MapLinear(float3(.110, .215, .240));
            Targets o;
            if (_Side < .5)
            {
                // the top: the same reveal mask as the old veil, so Classic stays crisp and Remastered feathers
                float reveal = MapFogReveal(i.world.xz);
                float fogVis = MapFogVisibility(reveal);
                if (fogVis > .98) discard;
                float noise = MapFogVeilNoise(i.world.xz);
                float3 tone = lerp(mist, edge, 4 * fogVis * (1 - fogVis) * (.14 + .12 * noise));
                o.colour = float4(tone, 1 - fogVis);
                o.aux = float4(MapOctEncode(normalize(i.normal)), i.clip.w, -1);
                return o;
            }
            // a wall: fully opaque mist, darker toward the bottom so the floor stays readable through the seam
            float noise = MapFogVeilNoise(i.world.xz + float3(0, i.world.y * .11, 0));
            float3 tone = lerp(mist, edge, .18 + .1 * noise) * lerp(.62, 1, i.v);
            o.colour = float4(tone, 1);
            o.aux = float4(MapOctEncode(normalize(i.normal)), i.clip.w, -1);
            return o;
        }
        ENDHLSL
        Pass
        {
            Cull Off ZTest LEqual ZWrite On
            Blend 0 SrcAlpha OneMinusSrcAlpha, One Zero
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            ENDHLSL
        }
    }
}
