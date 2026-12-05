// FFXU (lane B51, room-aspect): extended, blurred and darkened edge-column fill beside 2D painted rooms on
// windows wider than the painting (16:9). Drawn in the game's gamma UNorm target at far-plane depth so 3D
// characters walking past the painting stay in front and ClassicPost glow, decode, fades and filters cover it.
Shader "Hidden/FFXU/RoomSideFill"
{
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            Name "RoomSideFill"
            Cull Off
            ZWrite Off
            ZTest LEqual

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D(_RoomSideFillTex);
            float4 _RoomSideFillTex_TexelSize;
            // (leftX, rightX, 0, 0) in logical NDC (-1 left .. +1 right).
            float4 _RoomSideFillBounds;

            struct Varyings
            {
                float4 clip : SV_POSITION;
                float2 ndc : TEXCOORD0;
                float sampleV : TEXCOORD1;
                float signX : TEXCOORD2;
            };

            Varyings Vert(uint id : SV_VertexID)
            {
                // Fullscreen triangle in logical NDC (-1..1), matched to ClassicSurface's FFX_LAYER signs.
                float2 ndc = float2((id == 1) ? 3.0 : -1.0, (id == 2) ? 3.0 : -1.0);
                float sx = UNITY_MATRIX_P[0][0] < 0 ? -1.0 : 1.0;
                float sy = UNITY_MATRIX_P[1][1] < 0 ? -1.0 : 1.0;
                Varyings o;
                o.clip = float4(ndc.x * sx, ndc.y * sy, UNITY_RAW_FAR_CLIP_VALUE, 1.0);
                o.ndc = ndc;
                // Capture RT and main RT share UNITY_MATRIX_P[1][1]'s sign, so v = 0.5 + 0.5 * ndc.y * sy
                // reads the matching row on both Vulkan and OpenGL.
                o.sampleV = 0.5 + 0.5 * ndc.y * sy;
                o.signX = sx;
                return o;
            }

            float4 Frag(Varyings i) : SV_Target
            {
                float leftX = _RoomSideFillBounds.x;
                float rightX = _RoomSideFillBounds.y;
                bool onLeft = i.ndc.x < leftX;
                bool onRight = i.ndc.x >= rightX;
                if (!onLeft && !onRight) discard;

                // Distance outside the painting (0 at painting edge .. 1 at outer window edge).
                float stripWidth = onLeft ? max(leftX - (-1.0), 1e-4) : max(1.0 - rightX, 1e-4);
                float dist = onLeft ? (leftX - i.ndc.x) : (i.ndc.x - rightX);
                float t = saturate(dist / stripWidth);

                // Sample a soft band just inside the painting's edge column so 1-2 px PS2 border padding does
                // not darken the fill, blurred vertically with a Gaussian that softens slightly outward.
                bool sampleLowU = onLeft ? (i.signX > 0) : (i.signX < 0);
                float baseU = sampleLowU ? 0.0 : 1.0;
                float dirU = sampleLowU ? 1.0 : -1.0;
                float v = saturate(i.sampleV);
                float stepV = _RoomSideFillTex_TexelSize.y * lerp(1.6, 3.8, t);

                static const float uOffsets[3] = { 0.014, 0.034, 0.062 };
                static const float uWeights[3] = { 0.45, 0.35, 0.20 };
                static const float vWeights[4] = { 0.28, 0.22, 0.10, 0.04 };

                float3 sum = 0;
                for (int ui = 0; ui < 3; ui++)
                {
                    float u = saturate(baseU + dirU * uOffsets[ui]);
                    float3 col = SAMPLE_TEXTURE2D_LOD(_RoomSideFillTex, sampler_LinearClamp, float2(u, v), 0).rgb * vWeights[0];
                    for (int vi = 1; vi < 4; vi++)
                    {
                        float dv = vi * stepV;
                        col += (SAMPLE_TEXTURE2D_LOD(_RoomSideFillTex, sampler_LinearClamp, float2(u, saturate(v + dv)), 0).rgb
                              + SAMPLE_TEXTURE2D_LOD(_RoomSideFillTex, sampler_LinearClamp, float2(u, saturate(v - dv)), 0).rgb) * vWeights[vi];
                    }
                    sum += col * uWeights[ui];
                }

                // Darken in gamma space: clearly recessed behind the crisp painting, never hard black.
                float darken = lerp(0.56, 0.30, smoothstep(0.0, 1.0, t));
                return float4(saturate(sum * darken), 1.0);
            }
            ENDHLSL
        }
    }
}
