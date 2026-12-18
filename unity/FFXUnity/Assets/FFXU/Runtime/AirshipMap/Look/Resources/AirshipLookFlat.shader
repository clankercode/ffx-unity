// FFXU (lane B463b, airship-map-design): flat sheets of the looks. _Mode 0: the paper look's sea card (deeper away from
// the coast, the cards' cast shadows on it, paper fibre). _Mode 1: the table the board or chart lies on (a woven or
// grained surface with the board's soft shadow, offset away from the sun).
Shader "FFXU/AirshipLook/Flat"
{
    Properties
    {
        _Field("Field", 2D) = "black" {}
        _Mode("Mode", Float) = 1
        _Colour("Colour", Vector) = (0.5, 0.5, 0.5, 1)
        _Colour2("Colour 2", Vector) = (0.5, 0.5, 0.5, 1)
        _ShadowRect("Shadow rect", Vector) = (0, 0, 1, 1)
        _ShadowParams("Shadow params", Vector) = (1, 0, 0, 0)
        _Grain("Grain", Float) = 0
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
            Cull Back

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Assets/FFXU/Runtime/AirshipMap/Look/AirshipLook.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float4 _Field_ST;
                float4 _Colour;       // linear rgb
                float4 _Colour2;      // linear rgb: the sea's deep tone, or the table's grain
                float4 _ShadowRect;   // xy centre, zw half size (stage units)
                float4 _ShadowParams; // x softness, y strength, zw offset
                float _Mode;
                float _Grain;         // table texture: 0 woven linen, 1 wood grain
            CBUFFER_END

            struct Attributes { float4 positionOS : POSITION; float2 uv : TEXCOORD0; };
            struct Varyings { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; float3 positionWS : TEXCOORD1; };

            Varyings Vert(Attributes v)
            {
                Varyings o;
                o.positionWS = TransformObjectToWorld(v.positionOS.xyz);
                o.positionCS = TransformWorldToHClip(o.positionWS);
                o.uv = v.uv;
                return o;
            }

            float BoxShadow(float2 p)
            {
                float2 q = abs(p - _ShadowRect.xy - _ShadowParams.zw) - _ShadowRect.zw;
                float d = length(max(q, 0.0)) + min(max(q.x, q.y), 0.0);
                return 1.0 - _ShadowParams.y * (1.0 - smoothstep(-_ShadowParams.x * 0.5, _ShadowParams.x, d));
            }

            half4 Frag(Varyings i) : SV_Target
            {
                float3 c;
                if (_Mode < 0.5)
                {
                    float4 fld = SampleField(i.uv);
                    float deep = saturate(fld.g / 22.0);
                    float3 albedo = lerp(_Colour.rgb, _Colour2.rgb, deep * deep * (3.0 - 2.0 * deep));
                    albedo *= 0.975 + 0.05 * Fbm(i.positionWS.xz * float2(2.6, 1.1) + 11.0);
                    albedo *= 0.96 + 0.08 * ValueNoise(i.positionWS.xz * 0.07 + 3.0);
                    c = albedo * StageLight(float3(0, 1, 0), fld.b * PinShadow(i.positionWS), fld.a);
                }
                else
                {
                    float3 albedo = _Colour.rgb;
                    float2 p = i.positionWS.xz;
                    if (_Grain < 0.5)
                    {
                        float weave = 0.5 + 0.25 * (sin(p.x * 9.0) + sin(p.y * 9.0));
                        albedo *= 0.97 + 0.04 * weave + 0.04 * (ValueNoise(p * 1.7) - 0.5);
                    }
                    else
                    {
                        float grain = Fbm(float2(p.x * 0.12, p.y * 1.6) + Fbm(p * 0.05) * 2.0);
                        albedo = lerp(albedo, _Colour2.rgb, smoothstep(0.35, 0.75, grain) * 0.6);
                    }
                    c = albedo * BoxShadow(p) * (_AirshipFillColour.rgb * 1.0 + _AirshipKeyColour.rgb * saturate(normalize(_AirshipSunDir.xyz).y));
                }
                return half4(Dither(c, i.positionCS.xy), 1.0);
            }
            ENDHLSL
        }
    }
}
