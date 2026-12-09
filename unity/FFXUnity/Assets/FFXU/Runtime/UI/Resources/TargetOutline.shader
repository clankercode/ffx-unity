// FFXU's outline round the battlers the game aims at (lane B28, BattleTargetOutline): pass 0 draws a battler's meshes
// into a mask (1 where its body is drawn; single-sampled, untested: a battler rarely stands before another), pass 1
// puts a soft ring round the mask on the picture, in the intent's colour (warm for a foe, cool for an ally).
Shader "Hidden/FFXU/UI/TargetOutline"
{
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            Name "Mask"
            Cull Off ZWrite Off ZTest Always
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma target 3.5
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            struct Attributes { float4 positionOS : POSITION; };
            struct Varyings { float4 positionCS : SV_POSITION; };
            Varyings Vert(Attributes v)
            {
                Varyings o;
                o.positionCS = TransformObjectToHClip(v.positionOS.xyz);
                return o;
            }
            half4 Frag(Varyings i) : SV_Target { return 1; }
            ENDHLSL
        }
        Pass
        {
            Name "Ring"
            Cull Off ZWrite Off ZTest Always
            Blend SrcAlpha OneMinusSrcAlpha
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma target 3.5
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            TEXTURE2D(_ToMask);
            float4 _ToTexel;    // xy: one pixel of the mask in UV, z: the ring's width in pixels
            float4 _ToColour;   // the ring (linear), a: its opacity
            struct Varyings { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; };
            Varyings Vert(uint vertexID : SV_VertexID)
            {
                Varyings o;
                o.positionCS = GetFullScreenTriangleVertexPosition(vertexID);
                o.uv = GetFullScreenTriangleTexCoord(vertexID);
                return o;
            }
            float Mask(float2 uv) { return SAMPLE_TEXTURE2D_LOD(_ToMask, sampler_LinearClamp, uv, 0).r; }
            float4 Frag(Varyings i) : SV_Target
            {
                float inside = Mask(i.uv);
                if (inside > .99) discard;
                // twelve taps on a ring of the width and eight at half of it: the share on the body is the coverage
                float w = _ToTexel.z, hits = 0;
                [unroll] for (int k = 0; k < 12; k++)
                {
                    float a = k * (6.2831853 / 12);
                    hits += Mask(i.uv + float2(cos(a), sin(a)) * w * _ToTexel.xy);
                }
                [unroll] for (int k = 0; k < 8; k++)
                {
                    float a = k * (6.2831853 / 8) + .3927;
                    hits += 1.5 * Mask(i.uv + float2(cos(a), sin(a)) * w * .5 * _ToTexel.xy);
                }
                float cover = saturate(hits / 4) * (1 - inside);
                if (cover <= .01) discard;
                return float4(_ToColour.rgb, _ToColour.a * cover);
            }
            ENDHLSL
        }
        Pass
        {
            Name "DualRing"
            Cull Off ZWrite Off ZTest Always
            Blend SrcAlpha OneMinusSrcAlpha
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma target 3.5
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            TEXTURE2D(_ToMask);
            float4 _ToTexel;       // xy: one pixel of the mask in UV, z: aimed ring width (px), w: hover ring width (px)
            float4 _ToColour;      // aimed ring (linear), a: opacity
            float4 _ToHoverColour; // hover ring (linear), a: opacity
            float4 _ToHoverFill;   // subtle body sheen on hover (linear), a: opacity
            float4 _ToWobble;      // x: amplitude, y: waves, z: speed, w: strength (matches UnderwaterLook)
            float _ToWobbleTime;
            struct Varyings { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; };
            Varyings Vert(uint vertexID : SV_VertexID)
            {
                Varyings o;
                o.positionCS = GetFullScreenTriangleVertexPosition(vertexID);
                o.uv = GetFullScreenTriangleTexCoord(vertexID);
                return o;
            }
            float2 MaskRG(float2 uv) { return SAMPLE_TEXTURE2D_LOD(_ToMask, sampler_LinearClamp, uv, 0).rg; }
            float2 WobbleUV(float2 uv, float2 pixel)
            {
                if (_ToWobble.w <= 0.0001 || _ToWobble.x <= 0.0001) return uv;
                float2 size = _ScaledScreenParams.xy;
                float t = _ToWobbleTime * _ToWobble.z;
                float k = 6.2831853 * _ToWobble.y / size.y;
                float2 bend = float2(sin(pixel.y * k + t) + .5 * sin(pixel.y * k * 2.3 - t * 1.3),
                                     sin(pixel.x * k * .8 + t * .9) + .5 * sin(pixel.x * k * 1.9 + t * 1.7));
                float2 at = clamp(pixel + bend * _ToWobble.x * size.y * _ToWobble.w, .5, size - .5);
                return at / size;
            }
            float4 Frag(Varyings i) : SV_Target
            {
                float2 uv = WobbleUV(i.uv, i.positionCS.xy);
                float2 inside = MaskRG(uv);
                float aimIn = inside.r, hovIn = inside.g;
                if (aimIn > .99 && _ToHoverColour.a <= .005) discard;
                if (aimIn > .99 && hovIn > .99)
                {
                    if (_ToHoverFill.a <= .005) discard;
                    return float4(_ToHoverFill.rgb, _ToHoverFill.a);
                }
                float w = _ToTexel.z;
                float2 hits = 0;
                [unroll] for (int k = 0; k < 12; k++)
                {
                    float a = k * (6.2831853 / 12);
                    hits += MaskRG(uv + float2(cos(a), sin(a)) * w * _ToTexel.xy);
                }
                [unroll] for (int k = 0; k < 8; k++)
                {
                    float a = k * (6.2831853 / 8) + .3927;
                    hits += 1.5 * MaskRG(uv + float2(cos(a), sin(a)) * (w * .5) * _ToTexel.xy);
                }
                // A hovered body in front hides an aimed body's ring behind it.
                float aimCover = saturate(hits.r / 4) * (1 - aimIn) * (1 - hovIn);
                float hovCover = saturate(hits.g / 4) * (1 - hovIn);
                float4 outCol = float4(0, 0, 0, 0);
                // Subtle hover sheen on the hovered body itself
                if (hovIn > .01 && _ToHoverFill.a > .005)
                {
                    outCol = float4(_ToHoverFill.rgb, _ToHoverFill.a * hovIn);
                }
                // Aimed outline (warm foe / cool ally)
                if (aimCover > .01 && _ToColour.a > .005)
                {
                    float a = _ToColour.a * aimCover;
                    outCol.rgb = lerp(outCol.rgb, _ToColour.rgb, a / max(a + outCol.a * (1 - a), 1e-4));
                    outCol.a = a + outCol.a * (1 - a);
                }
                // Distinct hover outline: bright ivory over non-aimed, bright inner highlight over aimed
                if (hovCover > .01 && _ToHoverColour.a > .005)
                {
                    float a = _ToHoverColour.a * hovCover * (aimCover > .05 ? .65 : 1.0);
                    outCol.rgb = lerp(outCol.rgb, _ToHoverColour.rgb, a / max(a + outCol.a * (1 - a), 1e-4));
                    outCol.a = a + outCol.a * (1 - a);
                }
                if (outCol.a <= .01) discard;
                return outCol;
            }
            ENDHLSL
        }
        Pass
        {
            Name "MaskDepth"
            Cull Off ZWrite Off ZTest LEqual
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma target 3.5
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            float4 _ffx_target_mask_value;
            struct Attributes { float4 positionOS : POSITION; };
            struct Varyings { float4 positionCS : SV_POSITION; };
            Varyings Vert(Attributes v)
            {
                Varyings o;
                o.positionCS = TransformObjectToHClip(v.positionOS.xyz);
                return o;
            }
            half4 Frag(Varyings i) : SV_Target { return half4(_ffx_target_mask_value); }
            ENDHLSL
        }
        Pass
        {
            Name "IdFallback"
            Cull Off ZWrite On ZTest LEqual
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma target 3.5
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            float4 _ffx_target_mask_value;
            struct Attributes { float4 positionOS : POSITION; };
            struct Varyings { float4 positionCS : SV_POSITION; };
            Varyings Vert(Attributes v)
            {
                Varyings o;
                o.positionCS = TransformObjectToHClip(v.positionOS.xyz);
                return o;
            }
            half4 Frag(Varyings i) : SV_Target { return half4(_ffx_target_mask_value); }
            ENDHLSL
        }
        Pass
        {
            Name "GridWarp"
            Cull Off ZWrite Off ZTest Always
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma target 3.5
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            TEXTURE2D(_ToWarpSrc);
            float4 _ToWarpWobble;
            float _ToWarpWobbleTime;
            struct Attributes { float3 p : POSITION; float4 c : COLOR; float2 uv : TEXCOORD0; };
            struct Varyings { float4 p : SV_POSITION; float2 uv : TEXCOORD0; };
            Varyings Vert(Attributes i)
            {
                // Matches ClassicScreenEffects.shader Grid pass identically so outlines and ID picking
                // follow the game's underwater distortion grid pixel-for-pixel on Vulkan and OpenGL.
                Varyings o;
                o.p = float4(i.p.x * 2 - 1, 1 - i.p.y * 2, 0, 1);
                o.uv = i.uv;
                #if !UNITY_UV_STARTS_AT_TOP
                    o.uv.y = 1 - o.uv.y;
                #endif
                return o;
            }
            float2 WobbleUV(float2 uv)
            {
                if (_ToWarpWobble.w <= 0.0001 || _ToWarpWobble.x <= 0.0001) return uv;
                float2 size = _ScaledScreenParams.xy;
                float2 pixel = uv * size;
                float t = _ToWarpWobbleTime * _ToWarpWobble.z;
                float k = 6.2831853 * _ToWarpWobble.y / size.y;
                float2 bend = float2(sin(pixel.y * k + t) + .5 * sin(pixel.y * k * 2.3 - t * 1.3),
                                     sin(pixel.x * k * .8 + t * .9) + .5 * sin(pixel.x * k * 1.9 + t * 1.7));
                float2 at = clamp(pixel + bend * _ToWarpWobble.x * size.y * _ToWarpWobble.w, .5, size - .5);
                return at / size;
            }
            float4 Frag(Varyings i) : SV_Target
            {
                return SAMPLE_TEXTURE2D_LOD(_ToWarpSrc, sampler_LinearClamp, WobbleUV(i.uv), 0);
            }
            ENDHLSL
        }
        Pass
        {
            Name "GridWarpPoint"
            Cull Off ZWrite Off ZTest Always
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma target 3.5
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            TEXTURE2D(_ToWarpSrc);
            float4 _ToWarpWobble;
            float _ToWarpWobbleTime;
            struct Attributes { float3 p : POSITION; float4 c : COLOR; float2 uv : TEXCOORD0; };
            struct Varyings { float4 p : SV_POSITION; float2 uv : TEXCOORD0; };
            Varyings Vert(Attributes i)
            {
                Varyings o;
                o.p = float4(i.p.x * 2 - 1, 1 - i.p.y * 2, 0, 1);
                o.uv = i.uv;
                #if !UNITY_UV_STARTS_AT_TOP
                    o.uv.y = 1 - o.uv.y;
                #endif
                return o;
            }
            float2 WobbleUV(float2 uv)
            {
                if (_ToWarpWobble.w <= 0.0001 || _ToWarpWobble.x <= 0.0001) return uv;
                float2 size = _ScaledScreenParams.xy;
                float2 pixel = uv * size;
                float t = _ToWarpWobbleTime * _ToWarpWobble.z;
                float k = 6.2831853 * _ToWarpWobble.y / size.y;
                float2 bend = float2(sin(pixel.y * k + t) + .5 * sin(pixel.y * k * 2.3 - t * 1.3),
                                     sin(pixel.x * k * .8 + t * .9) + .5 * sin(pixel.x * k * 1.9 + t * 1.7));
                float2 at = clamp(pixel + bend * _ToWarpWobble.x * size.y * _ToWarpWobble.w, .5, size - .5);
                return at / size;
            }
            float4 Frag(Varyings i) : SV_Target
            {
                return SAMPLE_TEXTURE2D_LOD(_ToWarpSrc, sampler_PointClamp, WobbleUV(i.uv), 0);
            }
            ENDHLSL
        }
    }
}
