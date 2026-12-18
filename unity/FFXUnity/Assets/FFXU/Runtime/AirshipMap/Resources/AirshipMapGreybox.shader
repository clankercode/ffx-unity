// FFXU (lane B463a, airship-world-map): the greybox stage's one shader, shipped from Resources so the player has it
// (URP's Lit/Unlit are stripped from players unless a scene uses them, so Shader.Find returns null there).
// Plain colour × (optional) fixed key + hemisphere light, independent of the game's lights. _Shade 0 = unlit
// (pins, route line), 1 = lit (terrain, sea). Every visual choice beyond plain grey belongs to the design lane.
Shader "FFXU/AirshipMap/Greybox"
{
    Properties
    {
        [MainColor] _BaseColor("Base Colour", Color) = (1, 1, 1, 1)
        _Shade("Shade (0 unlit, 1 lit)", Range(0, 1)) = 1
    }
    SubShader
    {
        Tags
        {
            "RenderPipeline" = "UniversalPipeline"
            "Queue" = "Geometry"
            "RenderType" = "Opaque"
            "IgnoreProjector" = "True"
        }
        Pass
        {
            Name "UniversalForward"
            Tags { "LightMode" = "UniversalForward" }
            ZWrite On
            ZTest LEqual
            Cull Back

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 normalWS   : TEXCOORD0;
            };

            CBUFFER_START(UnityPerMaterial)
                half4 _BaseColor;
                half _Shade;
            CBUFFER_END

            Varyings Vert(Attributes v)
            {
                Varyings o;
                o.positionCS = TransformObjectToHClip(v.positionOS.xyz);
                o.normalWS = TransformObjectToWorldNormal(v.normalOS);
                return o;
            }

            half4 Frag(Varyings i) : SV_Target
            {
                half3 n = normalize(half3(i.normalWS) + half3(0.0h, 0.0001h, 0.0h));
                half3 keyDir = normalize(half3(0.45h, 0.82h, -0.35h));
                half key = saturate(dot(n, keyDir));
                half hemi = n.y * 0.5h + 0.5h;
                half3 light = lerp(half3(0.42h, 0.45h, 0.50h), half3(0.62h, 0.64h, 0.66h), hemi) + key * half3(0.50h, 0.48h, 0.45h);
                half3 lit = lerp(half3(1.0h, 1.0h, 1.0h), light, _Shade);
                return half4(_BaseColor.rgb * lit, 1.0h);
            }
            ENDHLSL
        }
    }
}
