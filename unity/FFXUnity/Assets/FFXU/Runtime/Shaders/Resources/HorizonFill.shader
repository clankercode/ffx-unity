// FFXU (lane B120, clear-gaps): fills empty below-horizon depth in FFXU's own cameras (Third, First, Free) with the
// room's fog colour (or dark neutral fallback when fog is off), never the camera clear colour. Drawn at far-plane
// depth before transparents so opaques and opaque far-scenery skirts reject it via hardware depth test and transparent
// water, sky fades, and effects composite cleanly over it.
Shader "Hidden/FFXU/HorizonFill"
{
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            Name "HorizonFill"
            Cull Off
            ZWrite Off
            ZTest LEqual
            Blend SrcAlpha OneMinusSrcAlpha

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Color.hlsl"

            float4 _HorizonFwd;
            float4 _HorizonRight;
            float4 _HorizonUp;
            float4 _HorizonFallback;
            float3 _ffx_colour_scale;
            float3 _ffx_fog_colour;
            float4 _ffx_fog;
            float _ffx_linear_out;

            struct Varyings
            {
                float4 clip : SV_POSITION;
                float2 ndc : TEXCOORD0;
            };

            float3 Curve(float3 x) { return min(x, 0.4) * 2.1 + clamp(x, 0.4, 0.58) * 1.08 - 0.47; }
            float3 OutputColour(float3 c) { return _ffx_linear_out < 0.5 ? c : SRGBToLinear(saturate(c)); }

            Varyings Vert(uint id : SV_VertexID)
            {
                // Fullscreen triangle in logical NDC (-1..+1), matched to RoomSideFill / ClassicSurface signs so
                // ndc=(-1,-1) is always bottom-left and (+1,+1) is always top-right across Vulkan and OpenGL.
                float2 ndc = float2((id == 1) ? 3.0 : -1.0, (id == 2) ? 3.0 : -1.0);
                float sx = UNITY_MATRIX_P[0][0] < 0 ? -1.0 : 1.0;
                float sy = UNITY_MATRIX_P[1][1] < 0 ? -1.0 : 1.0;
                Varyings o;
                o.clip = float4(ndc.x * sx, ndc.y * sy, UNITY_RAW_FAR_CLIP_VALUE, 1.0);
                o.ndc = ndc;
                return o;
            }

            float4 Frag(Varyings i) : SV_Target
            {
                float3 ray = normalize(_HorizonFwd.xyz + i.ndc.x * _HorizonRight.xyz + i.ndc.y * _HorizonUp.xyz);
                float below = smoothstep(0.004, -0.014, ray.y);
                if (below <= 0.001) discard;

                float fogMax = max(_ffx_fog_colour.r, max(_ffx_fog_colour.g, _ffx_fog_colour.b));
                float fogOn = step(0.01, _ffx_fog.w) * step(0.005, fogMax);
                float3 fogCurved = saturate(Curve(_ffx_fog_colour * _ffx_colour_scale));
                float3 baseCol = lerp(_HorizonFallback.rgb, fogCurved, fogOn);
                float shade = lerp(1.0, 0.78, saturate(-ray.y * 2.0));
                return float4(OutputColour(baseCol * shade), below);
            }
            ENDHLSL
        }
    }
}
