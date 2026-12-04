// FFXU (lane B23, screen-passes): the flashback ("dream") filter, in the game's gamma space.
// Pass 0 (Classic): the game's own quads, as its menu shaders and blend draw them (DreamPass.cs).
// Pass 1 (Remastered): FFXU's sepia grade, fine film grain and soft vignette.
Shader "Hidden/FFXU/DreamFilter"
{
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" }
        Cull Off ZWrite Off ZTest Always
        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"
        #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Color.hlsl"

        // Classic: up to eight quads, in the game's order. Rects in window units (0..1, y down); UVs (u0, v0, u1, v1),
        // v down; colours bytes / 255 as the game's vertices carry them; kind: the texture (0 none, 1-3 dirt, 4 noise,
        // 5 vignette).
        float4 _DreamRects[8], _DreamUvs[8], _DreamColours[8], _DreamKinds[8];
        int _DreamCount;
        TEXTURE2D(_DreamDirt1); TEXTURE2D(_DreamDirt2); TEXTURE2D(_DreamDirt3);
        TEXTURE2D(_DreamNoise); TEXTURE2D(_DreamVignette);

        // Remastered: 1 - the game's fade; the grain's frame and pixel scale; the window's aspect.
        float _DreamStrength, _DreamAspect;
        float4 _DreamGrain;

        // The picture's y, top down, from the blit's texcoord (on OpenGL a render target's v = 0 is the bottom).
        float2 ScreenUv(float2 uv)
        {
            #if !UNITY_UV_STARTS_AT_TOP
                uv.y = 1 - uv.y;
            #endif
            return uv;
        }

        float4 Sample(int kind, float2 uv)
        {
            // the import gives the rows top first: the game's v (down) samples them as it is
            if (kind == 1) return SAMPLE_TEXTURE2D(_DreamDirt1, sampler_LinearClamp, uv);
            if (kind == 2) return SAMPLE_TEXTURE2D(_DreamDirt2, sampler_LinearClamp, uv);
            if (kind == 3) return SAMPLE_TEXTURE2D(_DreamDirt3, sampler_LinearClamp, uv);
            if (kind == 4) return SAMPLE_TEXTURE2D(_DreamNoise, sampler_LinearRepeat, uv);
            return SAMPLE_TEXTURE2D(_DreamVignette, sampler_LinearClamp, uv);
        }

        float4 Classic(Varyings i) : SV_Target
        {
            float4 scene = SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_PointClamp, i.texcoord);
            float3 g = LinearToSRGB(saturate(scene.rgb));
            float2 p = ScreenUv(i.texcoord);
            for (int k = 0; k < _DreamCount; k++)
            {
                float4 r = _DreamRects[k];
                float2 t = (p - r.xy) / max(r.zw, 1e-6);
                if (any(t < 0) || any(t > 1)) continue;
                float4 v = _DreamColours[k];
                int kind = (int)_DreamKinds[k].x;
                float4 c = v;
                // MenuDefaultShader: c = 2 x texture x colour; MenuDefaultShaderNT: the colour
                if (kind != 0) c = 2 * Sample(kind, lerp(_DreamUvs[k].xy, _DreamUvs[k].zw, t)) * v;
                // out = (c.rgb c.a, c.a) into an 8-bit target (clamped), blended ONE / INV_SRC_ALPHA
                float4 o = saturate(float4(c.rgb * c.a, c.a));
                g = saturate(o.rgb + g * (1 - o.a));
            }
            return float4(SRGBToLinear(g), scene.a);
        }

        float Hash(float2 p)
        {
            float3 q = frac(float3(p.xyx) * 0.1031);
            q += dot(q, q.yzx + 33.33);
            return frac((q.x + q.y) * q.z);
        }

        // A soft, roughly gaussian grain value in -1..1: two hashes of the grain cell and the frame, bilinear between cells.
        float Grain(float2 pixel, float frame)
        {
            float2 cell = pixel / _DreamGrain.y;
            float2 i0 = floor(cell), f = frac(cell);
            f = f * f * (3 - 2 * f);
            float2 o = float2(frame * 17.0, frame * 31.0);
            float a = Hash(i0 + o) + Hash(i0 + o + 91.7);
            float b = Hash(i0 + float2(1, 0) + o) + Hash(i0 + float2(1, 0) + o + 91.7);
            float c = Hash(i0 + float2(0, 1) + o) + Hash(i0 + float2(0, 1) + o + 91.7);
            float d = Hash(i0 + float2(1, 1) + o) + Hash(i0 + float2(1, 1) + o + 91.7);
            return lerp(lerp(a, b, f.x), lerp(c, d, f.x), f.y) - 1;
        }

        float4 Remastered(Varyings i) : SV_Target
        {
            float4 scene = SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_PointClamp, i.texcoord);
            float3 g = LinearToSRGB(saturate(scene.rgb));
            float2 p = ScreenUv(i.texcoord);
            float lum = dot(g, float3(0.299, 0.587, 0.114));
            // a photographic sepia: a gentle S-curve on the light, mapped from a deep umber to a warm paper white
            float l = saturate(lum);
            l = l * l * (3 - 2 * l) * 0.35 + l * 0.65;
            float3 shadow = float3(0.13, 0.085, 0.05), mid = float3(0.62, 0.48, 0.30), light = float3(1.0, 0.94, 0.80);
            float3 sepia = l < 0.5 ? lerp(shadow, mid, l * 2) : lerp(mid, light, l * 2 - 1);
            float3 graded = lerp(g, sepia, 0.88);
            // the vignette: soft and wide, round on any window (its edges darken, the middle is untouched)
            float2 d = (p - 0.5) * float2(_DreamAspect, 1);
            float r = length(d) / length(float2(_DreamAspect, 1) * 0.5);
            graded *= 1 - 0.5 * smoothstep(0.35, 1.1, r);
            // fine grain, 12 changes a second, strongest in the mid-tones, never in the blacks or the whites
            float2 pixel = i.texcoord * _ScreenSize.xy;
            float n = Grain(pixel, _DreamGrain.x);
            graded += n * 0.028 * (4 * l * (1 - l) + 0.15);
            float3 o = lerp(g, saturate(graded), saturate(_DreamStrength));
            return float4(SRGBToLinear(o), scene.a);
        }
        ENDHLSL
        Pass
        {
            Name "Dream Classic"
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Classic
            ENDHLSL
        }
        Pass
        {
            Name "Dream Remastered"
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Remastered
            ENDHLSL
        }
    }
}
