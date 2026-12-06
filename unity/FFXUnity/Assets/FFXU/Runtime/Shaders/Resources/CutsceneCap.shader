// FFXU (lane B11, viewport): the cutscene width cap. Outside the capped picture, the frame is blurred and darkened,
// more toward the window's outer edge; inside it, copied as it is.
Shader "Hidden/FFXU/CutsceneCap"
{
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" }
        Cull Off ZWrite Off ZTest Always
        Pass
        {
            Name "CutsceneCap"
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"

            // (left, right) edges of the capped picture in UV, strength 0..1, one texel's width in UV
            float4 _CapBounds;

            half4 Frag(Varyings i) : SV_Target
            {
                float2 uv = i.texcoord;
                half4 c = SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, uv);
                float outside = max(_CapBounds.x - uv.x, uv.x - _CapBounds.y);
                if (outside <= 0 || _CapBounds.z <= 0) return c;
                // 0 at the cap's edge, 1 at the window's
                float strip = max(_CapBounds.x, 1 - _CapBounds.y);
                float t = saturate(outside / max(strip, 1e-4));
                // a wide horizontal smear, wider outward (9 taps), then a vertical one
                float spread = lerp(6, 48, t) * _CapBounds.w;
                half3 sum = 0;
                [unroll] for (int k = -4; k <= 4; k++)
                {
                    float2 at = uv + float2(k * spread, 0);
                    half3 s = SAMPLE_TEXTURE2D_X_LOD(_BlitTexture, sampler_LinearClamp, at, 0).rgb;
                    s += SAMPLE_TEXTURE2D_X_LOD(_BlitTexture, sampler_LinearClamp, at + float2(0, spread * 0.6), 0).rgb;
                    s += SAMPLE_TEXTURE2D_X_LOD(_BlitTexture, sampler_LinearClamp, at - float2(0, spread * 0.6), 0).rgb;
                    sum += s / 3;
                }
                half3 soft = sum / 9;
                // darker outward: never hard black
                half dim = lerp(0.55, 0.28, smoothstep(0, 1, t));
                // a soft 1% edge at the cap so the picture's border isn't a hard line
                half edge = saturate(outside / 0.01);
                half3 outsideColour = soft * dim;
                return half4(lerp(c.rgb, outsideColour, edge * _CapBounds.z), c.a);
            }
            ENDHLSL
        }
    }
}
