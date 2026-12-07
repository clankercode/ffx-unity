// FFXU (lane B137, room-graph-3d): lightweight vertex-lit opaque URP shader for 3D Spira terrain, room nodes, and links.
Shader "FFXU/Debug/RoomGraph3DOpaque"
{
    Properties
    {
        _RimStrength("Rim Strength", Range(0, 1)) = 0.28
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
                half4  color      : COLOR;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 normalWS   : TEXCOORD0;
                float3 viewDirWS  : TEXCOORD1;
                half4  color      : COLOR;
            };

            CBUFFER_START(UnityPerMaterial)
                half _RimStrength;
            CBUFFER_END

            Varyings Vert(Attributes v)
            {
                Varyings o;
                float3 posWS = TransformObjectToWorld(v.positionOS.xyz);
                o.positionCS = TransformWorldToHClip(posWS);
                o.normalWS = TransformObjectToWorldNormal(v.normalOS);
                o.viewDirWS = GetWorldSpaceNormalizeViewDir(posWS);
                o.color = v.color;
                return o;
            }

            half4 Frag(Varyings i) : SV_Target
            {
                half3 n = normalize(half3(i.normalWS));
                half3 v = normalize(half3(i.viewDirWS));

                // Fixed studio key + fill + hemisphere lighting (independent of the game room's lights).
                half3 keyDir = normalize(half3(0.45, 0.82, -0.35));
                half3 fillDir = normalize(half3(-0.60, 0.35, 0.65));
                half keyDiff = saturate(dot(n, keyDir));
                half fillDiff = saturate(dot(n, fillDir));
                half hemi = n.y * 0.5h + 0.5h;

                half3 ambient = lerp(half3(0.34, 0.44, 0.52), half3(0.58, 0.66, 0.72), hemi);
                half3 light = ambient + keyDiff * half3(0.54, 0.52, 0.48) + fillDiff * half3(0.22, 0.28, 0.34);

                // Subtle specular + fresnel rim for crisp 3D crystal & ridge separation.
                half3 halfVec = normalize(keyDir + v);
                half spec = pow(saturate(dot(n, halfVec)), 28.0h) * 0.22h;
                half rim = pow(1.0h - saturate(dot(n, v)), 3.0h) * _RimStrength;

                half3 col = i.color.rgb * light + spec.xxx + rim * lerp(i.color.rgb, half3(0.75, 0.94, 0.96), 0.5h);
                return half4(col, 1.0h);
            }
            ENDHLSL
        }
    }
}
