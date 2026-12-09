// FFXU (lane R1, fx-remaster): a footprint pressed into sand. Remaster/Footprints draws one box per print after the
// world's geometry; each pixel of the box finds the ground behind it from the scene's depth and shades the print
// there. The shape, its grain and its fading are computed here: no texture.
//   _FfxuWorldToPrint  world to the print's box (-0.5..0.5: x across, y up, z along the foot, toes at +z)
//   _FfxuPrint         x: -1 a left foot, 1 a right foot; y: seed 0..1; z: the effect time it was made at; w: its life
//   _FfxuPrintDepth    how hard the foot came down, 0..1
// _FfxuFxTime is the game's effect clock (Remaster/EffectClock): a paused game freezes the fading.
Shader "FFXU/Remaster/Footprint"
{
    Properties
    {
        _Shade("Shadowed sand: what it tends to (rgb), how far (a)", Color) = (0.52, 0.40, 0.27, 0.62)
        _Lit("Lit wall: tint (rgb), strength (a)", Color) = (1.0, 0.93, 0.78, 0.20)
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Transparent" }
        Pass
        {
            Name "Footprint"
            // out = dst * (src.rgb + src.a): the print multiplies the ground, down and (a little) up
            Blend DstColor SrcAlpha
            // the box's far faces, whatever is in front: the ground is found from the depth, and a box the camera
            // is inside still draws
            Cull Front
            ZTest Always
            ZWrite Off
            ColorMask RGB

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma target 3.5
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Assets/FFXU/Runtime/Shaders/RoomSceneryClip.hlsl"

            CBUFFER_START(UnityPerMaterial)
            half4 _Shade;
            half4 _Lit;
            CBUFFER_END
            // per print (a property block)
            float4x4 _FfxuWorldToPrint;
            float4 _FfxuPrint;
            float _FfxuPrintDepth;
            // per frame
            float _FfxuFxTime;
            float3 _FfxuFootLight; // towards the light, world space
            float _FfxuFxGamma;    // 1: the target holds display values (the classic path); 0: linear
            float _FfxuFootDebug;  // --fx-footprint-debug: 1 the boxes, 2 the boxes' ground
            TEXTURE2D_FLOAT(_FfxuSceneDepth); // the depth of the target being drawn to, same pixels

            struct Attributes { float3 positionOS : POSITION; };
            struct Varyings { float4 positionCS : SV_POSITION; float3 positionWS : TEXCOORD0; };

            Varyings Vert(Attributes v)
            {
                Varyings o;
                o.positionWS = TransformObjectToWorld(v.positionOS);
                o.positionCS = TransformWorldToHClip(o.positionWS);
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

            // The scene's point behind this pixel: on the camera's ray through the box's far face, where the ray's
            // depth is the scene's. Uses only the depth rows of the view-projection, so no screen flip matters.
            float3 ScenePoint(Varyings i)
            {
                float depth = LOAD_TEXTURE2D(_FfxuSceneDepth, int2(i.positionCS.xy)).r;
            #if !UNITY_REVERSED_Z
                depth = lerp(UNITY_NEAR_CLIP_VALUE, 1, depth);
            #endif
                float3 eye = GetCameraPositionWS();
                float4 a = mul(UNITY_MATRIX_VP, float4(eye, 1.0)), b = mul(UNITY_MATRIX_VP, float4(i.positionWS, 1.0));
                float dz = b.z - a.z, dw = b.w - a.w;
                float t = (depth * a.w - a.z) / (dz - depth * dw);
                return eye + (i.positionWS - eye) * t;
            }

            half4 Frag(Varyings i) : SV_Target
            {
                RoomSceneryClip(i.positionCS);
                if (_FfxuFootDebug > 0.5 && _FfxuFootDebug < 1.5) return half4(1, 0, 1, 1);
                float3 positionWS = ScenePoint(i);
                float3 positionDS = mul(_FfxuWorldToPrint, float4(positionWS, 1.0)).xyz;
                clip(0.5 - Max3(abs(positionDS).x, abs(positionDS).y, abs(positionDS).z));
                if (_FfxuFootDebug > 1.5) return half4(positionDS.x + 0.5, positionDS.z + 0.5, 1, 1);

                float side = _FfxuPrint.x < 0.0 ? -1.0 : 1.0;
                float seed = _FfxuPrint.y, born = _FfxuPrint.z, life = max(_FfxuPrint.w, 0.01);
                float age = _FfxuFxTime - born, t = saturate(age / life);
                // appears as the foot lifts, lasts, then the sand settles: the edge crumbles and it fades
                float fade = smoothstep(0.02, 0.22, age) * (1.0 - smoothstep(0.50, 1.0, t)) * _FfxuPrintDepth;
                clip(fade - 0.004);
                float worn = smoothstep(0.25, 1.0, t);

                float2 p = positionDS.xz * 2.0;
                p.x *= -side; // a left foot's big toe is on its right, a right foot's on its left
                float d = Sole(p, seed, worn);
                const float e = 0.035;
                float2 grad = float2(Sole(p + float2(e, 0), seed, worn) - Sole(p - float2(e, 0), seed, worn),
                                     Sole(p + float2(0, e), seed, worn) - Sole(p - float2(0, e), seed, worn));
                grad = grad / max(length(grad), 1e-4);
                // the light in the print's plane
                float3 lightDS = mul((float3x3)_FfxuWorldToPrint, _FfxuFootLight);
                float2 light = float2(lightDS.x * -side, lightDS.z);
                light = light / max(length(light), 1e-4);
                float towards = dot(grad, light);

                // A dent, not a bump: grad points out of the print, so where it points at the light the wall slopes
                // away from the light (its own shadow), and the wall across the print faces the light.
                float inside = smoothstep(0.05, -0.10, d);
                float wall = exp(-(d * d) / (0.11 * 0.11));
                float ridge = exp(-((d - 0.17) * (d - 0.17)) / (0.09 * 0.09));
                float grain = 0.75 + 0.5 * Noise(p * 23.0 + seed * 7.0);
                float shadow = wall * saturate(towards) + inside * 0.30 * grain + ridge * 0.22 * saturate(-towards);
                float lit = wall * saturate(-towards) * (1.0 - 0.5 * worn) + ridge * 0.45 * saturate(towards);
                // fade the box's own edges so nothing is cut square
                float edge = saturate((1.0 - max(abs(p.x), abs(p.y))) * 6.0);
                float k = saturate(shadow * _Shade.a) * fade * edge, b = saturate(lit * _Lit.a) * fade * edge;
                // The print multiplies what is there, so it keeps the ground's own texture and lighting: shadowed
                // sand goes darker and warmer, a lit wall a little brighter.
                float3 m = 1.0 - k * (1.0 - _Shade.rgb) + b * _Lit.rgb;
                // a linear target: the same step on the display is a larger step in light
                if (_FfxuFxGamma < 0.5) m = pow(abs(m), 2.2);
                // out = src * dst + dst * a = dst * (src + a): a carries what goes above 1
                float over = max(Max3(m.r, m.g, m.b) - 1.0, 0.0);
                return half4(saturate(m - over), over);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
