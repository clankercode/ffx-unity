// FFXU (lane B463b, airship-map-design): the tops of the paper look's cut cards. Each card is a flat quad set cut along
// its own field's zero line (the same line the walls stand on), anti-aliased by alpha-to-coverage under the stage's
// MSAA. Paper: per-card tone wander and fibre, the baked sun and contact shade, and a hairline where the cut edge
// catches the light (lighter facing the sun, a touch darker away from it).
Shader "FFXU/AirshipLook/Cards"
{
    Properties
    {
        _Field("Field", 2D) = "black" {}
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
            // coverage comes from alpha; the picture's own alpha stays the table's 1 (a cut edge would show what is
            // under the stage's panel through it)
            ColorMask RGB

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Assets/FFXU/Runtime/AirshipMap/Look/AirshipLook.hlsl"

            // the card bands are the look's (globals, shared with the walls): x height threshold, y signed threshold,
            // z top, w tone seed; colours linear rgb
            float4 _AirshipCardInfo[16];
            float4 _AirshipCardColour[16];
            float _AirshipSignedGain;

            CBUFFER_START(UnityPerMaterial)
                float4 _Field_ST;
            CBUFFER_END

            struct Attributes { float4 positionOS : POSITION; float2 uv : TEXCOORD0; float2 card : TEXCOORD1; };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                float3 positionWS : TEXCOORD1;
                nointerpolation float card : TEXCOORD2;
            };

            Varyings Vert(Attributes v)
            {
                Varyings o;
                o.positionWS = TransformObjectToWorld(v.positionOS.xyz);
                o.positionCS = TransformWorldToHClip(o.positionWS);
                o.uv = v.uv;
                o.card = v.card.x;
                return o;
            }

            float CardField(float4 fld, float4 info)
            {
                return min(fld.r - info.x, -(fld.g - info.y) * _AirshipSignedGain);
            }

            half4 Frag(Varyings i) : SV_Target
            {
                int k = (int)(i.card + 0.5);
                float4 info = _AirshipCardInfo[k];
                float4 fld = SampleField(i.uv);
                float f = CardField(fld, info);
                float cover = EdgeCover(f);
                clip(cover - 0.001);

                float3 albedo = _AirshipCardColour[k].rgb;
                float wander = 0.94 + 0.12 * ValueNoise(i.positionWS.xz * 0.09 + info.w * 7.31);
                float fibre = 0.975 + 0.05 * Fbm(i.positionWS.xz * float2(2.6, 1.1) + info.w * 3.7);
                albedo *= wander * fibre;

                // the cut edge's outward direction on the ground, from f's screen derivatives
                float2 dx = ddx(i.positionWS.xz), dy = ddy(i.positionWS.xz);
                float det = dx.x * dy.y - dx.y * dy.x;
                det = abs(det) > 1e-9 ? det : 1e-9;
                float fdx = ddx(f), fdy = ddy(f);
                float2 g = float2(fdx * dy.y - fdy * dx.y, fdy * dx.x - fdx * dy.x) / det;
                float2 outward = -g / max(length(g), 1e-6);
                float face = dot(outward, normalize(_AirshipSunDir.xz + 1e-5));
                float rim = saturate(1.0 - abs(InPixels(f) - 1.5) / (0.6 + 0.9 * _AirshipPxScale));
                albedo *= 1.0 + rim * (0.14 * saturate(face) - 0.10 * saturate(-face));

                float3 c = albedo * StageLight(float3(0, 1, 0), fld.b * PinShadow(i.positionWS), fld.a);
                return half4(Dither(c, i.positionCS.xy), cover);
            }
            ENDHLSL
        }
    }
}
