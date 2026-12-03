// FFXU (lane R1, fx-remaster): a footprint pressed into sand, drawn by URP's DecalProjector (screen space technique).
// The shape, its grain and its fading are computed here: no texture. Each print's own values ride in the projector's
// per-decal matrix (_NormalToWorld, as URP's decal draw system fills it):
//   [0][3] fade factor  -> the print's depth (0..1)
//   [3][0] uv scale x   -> -1 a left foot, 1 a right foot
//   [3][1] uv scale y   -> the print's seed (0..1)
//   [3][2] uv bias x    -> the effect time it was made at, seconds
//   [3][3] uv bias y    -> its life, seconds
// _FfxuFxTime is the game's effect clock (Remaster/EffectClock): a paused game freezes the fading.
Shader "FFXU/Remaster/Footprint"
{
    Properties
    {
        _DrawOrder("Draw order", Int) = 0
        _Shade("Pressed sand shade (rgb), depth (a)", Color) = (0.42, 0.33, 0.24, 0.26)
        _Lit("Lit wall (rgb), strength (a)", Color) = (1.0, 0.95, 0.84, 0.20)
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Geometry" "PreviewType"="Plane" }
        Pass
        {
            Name "DecalScreenSpaceProjector"
            Tags { "LightMode"="DecalScreenSpaceProjector" }
            // premultiplied: the pressed floor darkens what is there, the lit wall adds a little
            Blend One OneMinusSrcAlpha
            Cull Front
            ZTest Greater
            ZWrite Off
            ColorMask RGB

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma target 3.5
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"

            CBUFFER_START(UnityPerMaterial)
            half4 _Shade;
            half4 _Lit;
            float _DrawOrder;
            CBUFFER_END
            // per decal (a property block: not in the material's buffer)
            float4x4 _NormalToWorld;
            float _FfxuFxTime;
            float3 _FfxuFootLight; // towards the light, world space
            float _FfxuFxGamma;    // 1: the target holds display values (the classic path); 0: linear

            struct Attributes { float3 positionOS : POSITION; };
            struct Varyings { float4 positionCS : SV_POSITION; };

            Varyings Vert(Attributes v)
            {
                Varyings o;
                o.positionCS = TransformObjectToHClip(v.positionOS);
                return o;
            }

            float Hash(float2 p)
            {
                float3 q = frac(float3(p.xyx) * 0.1031);
                q += dot(q, q.yzx + 33.33);
                return frac((q.x + q.y) * q.z);
            }
            float Noise(float2 p)
            {
                float2 i = floor(p), f = frac(p);
                f = f * f * (3.0 - 2.0 * f);
                return lerp(lerp(Hash(i), Hash(i + float2(1, 0)), f.x), lerp(Hash(i + float2(0, 1)), Hash(i + float2(1, 1)), f.x), f.y);
            }
            float Ellipse(float2 p, float2 c, float2 r)
            {
                float2 q = (p - c) / r;
                return (length(q) - 1.0) * min(r.x, r.y);
            }
            // The sole's edge: below 0 inside. p: x across (the big toe's side at +x), y along (the toes at +y), -1..1.
            float Sole(float2 p, float seed, float worn)
            {
                float ball = Ellipse(p, float2(0.05, 0.36), float2(0.60, 0.56));
                float heel = Ellipse(p, float2(-0.05, -0.56), float2(0.44, 0.38));
                float arch = Ellipse(p, float2(-0.16, -0.10), float2(0.30, 0.50));
                float k = 0.22, h = saturate(0.5 + 0.5 * (heel - ball) / k);
                float d = lerp(heel, ball, h) - k * h * (1.0 - h);
                h = saturate(0.5 + 0.5 * (arch - d) / k);
                d = lerp(arch, d, h) - k * h * (1.0 - h);
                float grain = Noise(p * 7.0 + seed * 61.0) * 0.6 + Noise(p * 19.0 + seed * 17.0) * 0.4 - 0.5;
                return d + grain * (0.10 + 0.22 * worn) + worn * 0.20;
            }

            half4 Frag(Varyings i) : SV_Target
            {
                float2 pixel = i.positionCS.xy;
                TransformScreenUV(pixel, _ScreenSize.y);
            #if UNITY_REVERSED_Z
                float depth = LoadSceneDepth(pixel);
            #else
                float depth = lerp(UNITY_NEAR_CLIP_VALUE, 1, LoadSceneDepth(pixel));
            #endif
                float3 positionWS = ComputeWorldSpacePosition(i.positionCS.xy * _ScreenSize.zw, depth, UNITY_MATRIX_I_VP);
                float3 positionDS = TransformWorldToObject(positionWS) * float3(1.0, -1.0, 1.0);
                clip(0.5 - Max3(abs(positionDS).x, abs(positionDS).y, abs(positionDS).z));

                float side = _NormalToWorld[3][0] < 0.0 ? -1.0 : 1.0;
                float seed = _NormalToWorld[3][1], born = _NormalToWorld[3][2], life = max(_NormalToWorld[3][3], 0.01);
                float age = _FfxuFxTime - born, t = saturate(age / life);
                // appears as the foot lifts, lasts, then the sand settles: the edge crumbles and it fades
                float fade = smoothstep(0.02, 0.22, age) * (1.0 - smoothstep(0.50, 1.0, t)) * _NormalToWorld[0][3];
                clip(fade - 0.004);
                float worn = smoothstep(0.25, 1.0, t);

                float2 p = positionDS.xz * 2.0;
                p.x *= -side; // a right foot's big toe is on its left
                float d = Sole(p, seed, worn);
                const float e = 0.035;
                float2 grad = float2(Sole(p + float2(e, 0), seed, worn) - Sole(p - float2(e, 0), seed, worn),
                                     Sole(p + float2(0, e), seed, worn) - Sole(p - float2(0, e), seed, worn));
                grad = grad / max(length(grad), 1e-4);
                // the light in the print's plane (decal space: x across, z along)
                float3 lightDS = TransformWorldToObjectDir(_FfxuFootLight, false) * float3(1.0, -1.0, 1.0);
                float2 light = float2(lightDS.x * -side, lightDS.z);
                light = light / max(length(light), 1e-4);
                float towards = dot(grad, light);

                float inside = smoothstep(0.03, -0.14, d);
                float wall = exp(-(d * d) / (0.085 * 0.085));
                float ridge = exp(-((d - 0.13) * (d - 0.13)) / (0.07 * 0.07));
                // a wall on the light's far side faces the light; the near wall lies in its own shadow
                float lit = wall * saturate(towards) + ridge * (0.25 + 0.35 * saturate(-towards));
                float shadow = wall * saturate(-towards) * 0.9 + inside * (0.75 + 0.25 * Noise(p * 23.0 + seed * 7.0));
                // fade the box's own edges so nothing is cut square
                float edge = saturate((1.0 - max(abs(p.x), abs(p.y))) * 6.0);
                half dark = saturate(shadow * _Shade.a) * fade * edge;
                half bright = saturate(lit * _Lit.a) * fade * edge;
                half3 shade = _Shade.rgb, glow = _Lit.rgb;
                if (_FfxuFxGamma < 0.5)
                {
                    // linear target: the same step on the display needs a larger step in light
                    dark = 1.0 - pow(1.0 - dark, 2.2);
                    shade = pow(shade, 2.2); glow = pow(glow, 2.2); bright = bright * 0.6;
                }
                // out = rgb + dst * (1 - a): the floor moves towards a darker, warmer version of itself
                return half4(shade * dark * 0.35 + glow * bright, dark);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
