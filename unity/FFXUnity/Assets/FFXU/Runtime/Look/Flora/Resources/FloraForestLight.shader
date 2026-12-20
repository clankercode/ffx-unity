// FFXU (lane B549, macalania-forest): crystal light and living wood on the forest's own surfaces. FloraForest draws a
// world-space copy of the ground, roots and bark near the room's crystals (and all of its bark) with this shader after
// the room. For each pixel it rebuilds the room's own colour as ClassicSurface draws it (texel x vertex light x material
// colour, the room's shadow, fog and tone curve) twice, once as the game has it and once with the light added before
// the curve, and adds the difference: so the pools and the glow pass through the room's own curve and clip as its own
// lit texels do, and a surface no crystal reaches is left exactly as the game draws it.
//   Pools: each crystal (the game's and FloraForest's copies) lights the surfaces round it in its own colour, falling
//   off softly to its radius, more on the side that faces it.
//   Living wood: the bark texture's own grain (its high-pass: the texel above the blurred texel) glows in patches,
//   masked by world noise and fading up the trunk from the walk floor, breathing slowly.
// Remastered only; Classic never draws it. No depth or normals written (the room's surface already wrote them).
Shader "Hidden/FFXU/Look/FloraForestLight"
{
    Properties
    {
        _Tex("Room texture", 2D) = "white" {}
        _MaterialColour("Material colour", Vector) = (1,1,1,1)
        _Emissiveness("Emissiveness", Vector) = (0,0,0,0)
        _UvOffset("UV offset", Vector) = (0,0,0,0)
        _FogEffect("Fog", Float) = 1
        _ShadowReceive("Real-time shadows received", Float) = 0
        _AlphaThreshold("Cut", Float) = 0
    }
    HLSLINCLUDE
    #include "Assets/FFXU/Runtime/Shaders/ClassicSurface.hlsl"

    #define FOREST_MAX_LIGHTS 32
    float4 _ForestLights[FOREST_MAX_LIGHTS];       // xyz world position, w radius (world units)
    float4 _ForestLightColours[FOREST_MAX_LIGHTS]; // rgb the crystal's own colour at full value
    float _ForestLightCount;
    float4 _ForestParams;     // x pool gain, y wood gain, w air
    float4 _ForestWoodColour;
    float _ForestCut, _ForestWood; // per draw: the material cuts its texture; the surface is bark

    struct LightAttributes { float3 p : POSITION; float3 n : NORMAL; float2 uv : TEXCOORD0; float2 h : TEXCOORD1; float4 c : COLOR; };
    struct LightVaryings
    {
        float4 clip : SV_POSITION;
        float3 world : TEXCOORD0;
        float3 normal : TEXCOORD1;
        float2 uv : TEXCOORD2;
        float height : TEXCOORD3;
        float4 colour : COLOR;
    };

    LightVaryings LightVert(LightAttributes i)
    {
        LightVaryings o;
        o.world = i.p; // FloraForest bakes the room's surfaces into world space
        o.normal = i.n;
        o.uv = i.uv + _UvOffset.xy;
        o.height = i.h.x;
        o.colour = i.c;
        o.clip = TransformWorldToHClip(i.p);
        return o;
    }

    float ForestHash(float3 p)
    {
        p = frac(p * 0.3183099 + .1);
        p *= 17.0;
        return frac(p.x * p.y * p.z * (p.x + p.y + p.z));
    }

    float ForestNoise(float3 x)
    {
        float3 i = floor(x), f = frac(x);
        f = f * f * (3.0 - 2.0 * f);
        return lerp(lerp(lerp(ForestHash(i), ForestHash(i + float3(1, 0, 0)), f.x),
                         lerp(ForestHash(i + float3(0, 1, 0)), ForestHash(i + float3(1, 1, 0)), f.x), f.y),
                    lerp(lerp(ForestHash(i + float3(0, 0, 1)), ForestHash(i + float3(1, 0, 1)), f.x),
                         lerp(ForestHash(i + float3(0, 1, 1)), ForestHash(i + float3(1, 1, 1)), f.x), f.y), f.z);
    }

    // the room's colour from its pre-curve value, as ClassicSurface finishes a map pixel
    float3 ForestFinish(float3 c, float depth)
    {
        c = Fog(c, depth); // _FogEffect is 0 when the room's material has no fog
        return OutputColour(saturate(Curve(c * _ffx_colour_scale)));
    }

    float4 LightFrag(LightVaryings i, bool front : SV_IsFrontFace) : SV_Target
    {
        SeeThroughClip(i.world, i.normal, i.clip);
        float4 t = SAMPLE_TEXTURE2D(_Tex, sampler_Tex, i.uv);
        if (_ForestCut > .5) clip(t.a - _AlphaThreshold);
        float3 n = normalize(front ? i.normal : -i.normal);
        float3 albedo = t.rgb * _MaterialColour.rgb;

        // the crystals' light here
        float3 pool = 0;
        int count = (int)min(_ForestLightCount, FOREST_MAX_LIGHTS);
        [loop] for (int k = 0; k < count; k++)
        {
            float4 L = _ForestLights[k];
            float3 d = L.xyz - i.world;
            float dist2 = dot(d, d);
            if (dist2 >= L.w * L.w) continue;
            float dist = sqrt(dist2);
            float f = 1 - dist / L.w;
            f *= f;
            float facing = saturate(dot(n, d / max(dist, 1e-3)) * .6 + .4);
            pool += _ForestLightColours[k].rgb * f * facing;
        }

        // the bark's own grain, in patches, near the floor
        float wood = 0;
        [branch] if (_ForestWood > .5 && _ForestParams.y > 0)
        {
            float lum = dot(t.rgb, float3(.299, .587, .114));
            float blur = dot(SAMPLE_TEXTURE2D_BIAS(_Tex, sampler_Tex, i.uv, 3.0).rgb, float3(.299, .587, .114));
            float grain = saturate((lum - blur) * 7.0 - .03);
            // a few broad patches (about 4 m across, broken up at 1 m), not an even scatter of glints
            float patches = smoothstep(.55, .75, ForestNoise(i.world / 40.0) * .75 + ForestNoise(i.world / 11.0) * .25);
            float along = 1 - smoothstep(1.5, 6.5, i.height);
            float below = smoothstep(-8.0, -3.0, i.height);
            float breathe = .8 + .2 * sin(_ffx_time * .45 + ForestNoise(i.world / 40.0) * 6.2832);
            wood = grain * patches * along * below * breathe;
        }

        float3 add = (albedo * .8 + .1) * pool * _ForestParams.x + _ForestWoodColour.rgb * wood * _ForestParams.y;
        if (dot(add, add) < 1e-8) clip(-1);

        float3 c0 = albedo * i.colour.rgb * (1 + _Emissiveness.rgb);
        if (_ShadowReceive > .5) c0 *= FfxuMapShadow(c0, i.world, n);
        float depth = -TransformWorldToView(i.world).z;
        float3 was = ForestFinish(c0, depth);
        float3 now = ForestFinish(c0 + add, depth);
        return float4(max(now - was, 0), 1);
    }
    ENDHLSL

    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Transparent" "Queue"="Transparent" }
        Pass
        {
            Tags { "LightMode"="UniversalForward" }
            Cull Off
            ZWrite Off
            ZTest LEqual
            Offset -1, -1
            Blend One One
            HLSLPROGRAM
            #pragma vertex LightVert
            #pragma fragment LightFrag
            #pragma target 3.5
            #pragma multi_compile_fragment _ FFXU_SHADOWS
            #define FFX_MAP 1
            ENDHLSL
        }
    }
}
