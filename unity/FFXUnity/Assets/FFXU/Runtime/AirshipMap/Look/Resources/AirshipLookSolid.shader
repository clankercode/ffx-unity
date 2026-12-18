// FFXU (lane B463b, airship-map-design): solid pieces of a look (map pins, the board's thick edge): one colour lit by
// the stage's key and sky, a small lacquer highlight (_Gloss), and optional layer lines up the side (_Layers, for the
// greyboard edge of the paper look's base).
Shader "FFXU/AirshipLook/Solid"
{
    Properties
    {
        _Colour("Colour", Vector) = (1, 1, 1, 1)
        _Gloss("Gloss", Float) = 0
        _Layers("Layers", Float) = 0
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
                float4 _Colour;   // linear rgb
                float _Gloss;
                float _Layers;    // layer lines per unit of uv.y (0: none)
            CBUFFER_END

            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; float2 uv : TEXCOORD0; };
            struct Varyings { float4 positionCS : SV_POSITION; float3 positionWS : TEXCOORD0; float3 normalWS : TEXCOORD1; float2 uv : TEXCOORD2; };

            Varyings Vert(Attributes v)
            {
                Varyings o;
                o.positionWS = TransformObjectToWorld(v.positionOS.xyz);
                o.positionCS = TransformWorldToHClip(o.positionWS);
                o.normalWS = TransformObjectToWorldNormal(v.normalOS);
                o.uv = v.uv;
                return o;
            }

            half4 Frag(Varyings i) : SV_Target
            {
                float3 n = normalize(i.normalWS);
                float3 albedo = _Colour.rgb;
                if (_Layers > 0.0)
                {
                    float y = i.uv.y * _Layers;
                    float seam = PeriodicLine(y, 0.45);
                    albedo *= 1.0 - 0.12 * seam;
                    albedo *= 0.96 + 0.08 * ValueNoise(float2(i.uv.x * 0.6, floor(y)));
                }
                float3 c = albedo * StageLight(n, 1.0, 1.0);
                if (_Gloss > 0.0)
                {
                    float3 v = normalize(_WorldSpaceCameraPos - i.positionWS);
                    float3 h = normalize(v + normalize(_AirshipSunDir.xyz));
                    c += _AirshipKeyColour.rgb * pow(saturate(dot(n, h)), 48.0) * _Gloss;
                }
                return half4(Dither(c, i.positionCS.xy), 1.0);
            }
            ENDHLSL
        }
    }
}
