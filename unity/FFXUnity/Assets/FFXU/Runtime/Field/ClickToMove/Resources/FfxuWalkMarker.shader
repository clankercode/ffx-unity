// FFXU (lane B70, click-to-move): ground destination ring for Classic and Remastered looks.
Shader "FFXU/Field/WalkMarker"
{
    Properties
    {
        _Tint("Tint", Color) = (0.48, 0.88, 1.0, 0.92)
        _Classic("Classic look", Float) = 0
        _Phase("Pulse phase", Float) = 0
    }
    SubShader
    {
        Tags
        {
            "RenderPipeline" = "UniversalPipeline"
            "Queue" = "Transparent+20"
            "RenderType" = "Transparent"
            "IgnoreProjector" = "True"
        }
        Pass
        {
            Name "WalkMarker"
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            ZTest LEqual
            Cull Off
            Offset -2, -2

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
            };

            CBUFFER_START(UnityPerMaterial)
                half4 _Tint;
                float _Classic;
                float _Phase;
            CBUFFER_END

            Varyings Vert(Attributes v)
            {
                Varyings o;
                o.positionCS = TransformObjectToHClip(v.positionOS.xyz);
                o.uv = v.uv * 2.0 - 1.0;
                return o;
            }

            half4 Frag(Varyings i) : SV_Target
            {
                float r = length(i.uv);
                if (r > 1.0) discard;
                float aa = max(fwidth(r) * 1.4, 0.02);

                if (_Classic > 0.5)
                {
                    // Classic look: crisp, restrained game-like marker ring + small centre pip.
                    float breathe = 0.03 * sin(_Phase * 4.0);
                    float outer = 1.0 - smoothstep(0.055, 0.055 + aa, abs(r - (0.64 + breathe)));
                    float rimDark = 1.0 - smoothstep(0.095, 0.095 + aa, abs(r - (0.64 + breathe)));
                    float dotPip = 1.0 - smoothstep(0.11, 0.11 + aa, r);
                    float alpha = saturate(max(rimDark * 0.45, max(outer, dotPip * 0.75))) * _Tint.a;
                    half3 col = lerp(half3(0.08, 0.07, 0.05), _Tint.rgb, saturate(outer + dotPip));
                    return half4(col, alpha);
                }
                else
                {
                    // Remastered look: luminous ring with subtle expanding ripple and soft core.
                    float pulse = frac(_Phase * 0.85);
                    float mainRing = 1.0 - smoothstep(0.045, 0.045 + aa * 1.6, abs(r - 0.56));
                    float halo = exp(-pow((r - 0.56) * 7.5, 2.0)) * 0.32;
                    float rippleR = lerp(0.28, 0.94, pulse);
                    float rippleFade = (1.0 - pulse) * (1.0 - pulse);
                    float ripple = (1.0 - smoothstep(0.028, 0.028 + aa * 1.6, abs(r - rippleR))) * rippleFade * 0.65;
                    float centerDot = (1.0 - smoothstep(0.10, 0.10 + aa * 1.5, r)) * 0.85;
                    float alpha = saturate(mainRing + halo + ripple + centerDot) * _Tint.a;
                    half3 bright = lerp(_Tint.rgb, half3(1.0, 0.99, 0.94), saturate(mainRing * 0.45 + centerDot * 0.5));
                    return half4(bright, alpha);
                }
            }
            ENDHLSL
        }
    }
}
