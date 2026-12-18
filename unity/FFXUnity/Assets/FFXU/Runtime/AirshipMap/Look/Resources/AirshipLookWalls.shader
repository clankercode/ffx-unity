// FFXU (lane B463b, airship-map-design): the cut walls of the paper look's cards. The wall's normal comes from the card
// field's slope at the wall (smooth along the outline, where the mesh's per-segment normals would facet). Shade: the
// card's tint darkened as a cut edge is, a little darker at the foot, lit by the key and the sky.
Shader "FFXU/AirshipLook/Walls"
{
    Properties
    {
        _Field("Field", 2D) = "black" {}
        _EdgeTone("Edge tone", Float) = 0.8
    }
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" "RenderType" = "Opaque" "IgnoreProjector" = "True" }
        Pass
        {
            Name "UniversalForward"
            Tags { "LightMode" = "UniversalForward" }
            ZWrite On
            ZTest LEqual
            Cull Off

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Assets/FFXU/Runtime/AirshipMap/Look/AirshipLook.hlsl"

            float4 _AirshipCardInfo[16];
            float4 _AirshipCardColour[16];
            float _AirshipSignedGain;

            CBUFFER_START(UnityPerMaterial)
                float4 _Field_ST;
                float _EdgeTone;
            CBUFFER_END

            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; float2 uv : TEXCOORD0; float2 card : TEXCOORD1; };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                float3 positionWS : TEXCOORD1;
                float3 normalWS : TEXCOORD2;
                nointerpolation float card : TEXCOORD3;
            };

            Varyings Vert(Attributes v)
            {
                Varyings o;
                o.positionWS = TransformObjectToWorld(v.positionOS.xyz);
                o.positionCS = TransformWorldToHClip(o.positionWS);
                o.normalWS = TransformObjectToWorldNormal(v.normalOS);
                o.uv = v.uv;
                o.card = v.card.x;
                return o;
            }

            float CardField(float2 uv, float4 info)
            {
                float4 fld = SampleField(uv);
                return min(fld.r - info.x, -(fld.g - info.y) * _AirshipSignedGain);
            }

            half4 Frag(Varyings i, bool front : SV_IsFrontFace) : SV_Target
            {
                int k = (int)(i.card + 0.5);
                float4 info = _AirshipCardInfo[k];
                float2 uv = StageToUv(i.positionWS);
                float2 t = _AirshipFieldTexel.xy;
                float gx = CardField(uv + float2(t.x, 0), info) - CardField(uv - float2(t.x, 0), info);
                float gz = CardField(uv + float2(0, t.y), info) - CardField(uv - float2(0, t.y), info);
                float2 outward = -float2(gx, gz) / max(length(float2(gx, gz)), 1e-6);
                float3 n = normalize(float3(outward.x, 0.0, outward.y));
                float3 fallback = normalize(i.normalWS);
                n = length(float2(gx, gz)) > 1e-6 ? n : fallback;

                float3 albedo = _AirshipCardColour[k].rgb * _EdgeTone;
                albedo *= 0.94 + 0.12 * ValueNoise(i.positionWS.xz * 0.09 + info.w * 7.31);
                albedo *= lerp(0.8, 1.0, saturate(i.uv.y));
                float sun = SampleField(uv + outward * t * 1.5).b;
                float3 c = albedo * StageLight(n, lerp(0.35, 1.0, sun), 1.0);
                return half4(Dither(c, i.positionCS.xy), 1.0);
            }
            ENDHLSL
        }
    }
}
