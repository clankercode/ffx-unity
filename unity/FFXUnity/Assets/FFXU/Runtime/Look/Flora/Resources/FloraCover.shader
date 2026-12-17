// FFXU (lane R9, flora): alpha-cut shader for generated small pinnate ferns and 3-lobed clover ground cover.
// Samples the ground texture for placement & lighting plus FloraTextures.Atlas for crisp organic leaf silhouettes.
Shader "Hidden/FFXU/Look/FloraCover"
{
    Properties
    {
        _Tex("Ground texture", 2D) = "white" {}
        _FloraAtlas("Botanical atlas", 2D) = "white" {}
        _MaterialColour("Ground colour", Vector) = (1,1,1,1)
        _FogEffect("Fog", Float) = 1
        _UvOffset("Ground UV offset", Vector) = (0,0,0,0)
        _MaxDistance("Fade distance", Float) = 300
    }
    HLSLINCLUDE
    #include "Assets/FFXU/Runtime/Shaders/ClassicSurface.hlsl"
    #include "Assets/FFXU/Runtime/Look/Foliage/Foliage.hlsl"

    TEXTURE2D(_FloraAtlas); SAMPLER(sampler_FloraAtlas);
    struct FloraCoverItem { float3 position; float seed; float2 uv; float scale; float kind; float4 colour; };
    StructuredBuffer<FloraCoverItem> _FloraItems;
    int _InstanceBase;
    float _MaxDistance;

    struct CoverAttributes { float3 p : POSITION; float3 n : NORMAL; float2 uv : TEXCOORD0; float4 c : COLOR; };
    struct CoverVaryings { float4 clip : SV_POSITION; float3 world : TEXCOORD0; float2 uv : TEXCOORD1; float3 colour : TEXCOORD2; float nearKeep : TEXCOORD3; };

    float CoverGreenMask(float3 c)
    {
        float mx = max(c.r, max(c.g, c.b)), mn = min(c.r, min(c.g, c.b)), d = mx - mn;
        float sat = d / max(mx, 1e-4);
        float hue;
        if (d < 1e-5) hue = 0;
        else if (mx == c.r) hue = 60 * fmod((c.g - c.b) / d + 6, 6);
        else if (mx == c.g) hue = 60 * ((c.b - c.r) / d + 2);
        else hue = 60 * ((c.r - c.g) / d + 4);
        return smoothstep(.16, .22, sat) * smoothstep(46, 56, hue) * (1 - smoothstep(118, 128, hue)) * smoothstep(.04, .09, mx);
    }

    CoverVaryings CoverVert(CoverAttributes i, uint svInstanceID : SV_InstanceID)
    {
        CoverVaryings o;
        FloraCoverItem b = _FloraItems[_InstanceBase + (int)svInstanceID];
        float h1 = FoliageHash2(b.seed, 5.0);
        float h2 = FoliageHash2(b.seed, 7.0);

        float4 g = SAMPLE_TEXTURE2D_LOD(_Tex, sampler_Tex, b.uv + _UvOffset.xy, 1);
        float alive = CoverGreenMask(g.rgb) > h1 * .85 + .05 ? 1.0 : 0.0;
        alive *= step(FoliageUnderwater(b.position), .5);

        float far = length(b.position - GetCameraPositionWS());
        float fade = saturate((_MaxDistance - far) / (.28 * _MaxDistance));
        fade *= fade * (3.0 - 2.0 * fade);
        // Lane B531: no shrink near the camera; only a near-plane dither (placement keeps the path clear).
        float nearKeep = FloraNearKeep(b.position, 5.0 * b.scale);

        float sc = b.scale * fade * alive;
        float ang = FoliageHash2(b.seed, 1.0) * 6.2831853;
        float ca = cos(ang), sa = sin(ang);
        float3 lp = float3(i.p.x * ca - i.p.z * sa, i.p.y, i.p.x * sa + i.p.z * ca) * sc;
        float3 ln = float3(i.n.x * ca - i.n.z * sa, i.n.y, i.n.x * sa + i.n.z * ca);
        float3 world = b.position + lp;
        float weight = i.c.r;
        bool isTuft = b.kind >= 1.5;
        float amp = isTuft ? (sc * 1.10) : (b.kind < .5 ? (sc * .60) : (sc * .20));
        float stiff = isTuft ? .05 : (b.kind < .5 ? .14 : .08);
        world += FoliageWindOffsetEx(world, weight * weight, b.seed, amp, stiff);

        float3 baseRgb = g.rgb * b.colour.rgb * _MaterialColour.rgb * (1 + _Emissiveness.rgb);
        float3 botanical = isTuft
            ? lerp(float3(.88, 1.08, .68), float3(1.08, 1.05, .64), h2)
            : (b.kind < .5 ? lerp(float3(.82, 1.18, .76), float3(.96, 1.12, .72), h2)
                           : lerp(float3(.80, 1.15, .82), float3(.92, 1.12, .74), h2));
        float3 rgb = baseRgb * botanical * i.c.g;
        rgb = FoliageShade(rgb, world, normalize(ln), weight, b.seed, 1, .52, .62);

        o.world = world;
        o.nearKeep = nearKeep;
        o.uv = isTuft ? float2(-1, 0) : i.uv;
        o.colour = rgb;
        o.clip = TransformWorldToHClip(world);
        if (sc <= 0) o.clip = float4(2, 2, 2, 1);
        return o;
    }

    float4 CoverFrag(CoverVaryings i) : SV_Target
    {
        RoomSceneryClip(i.clip);
        FloraNearDitherClip(i.nearKeep, i.clip);
        float3 atlasCol = float3(1, 1, 1);
        if (i.uv.x >= 0)
        {
            float4 t = SAMPLE_TEXTURE2D(_FloraAtlas, sampler_FloraAtlas, i.uv);
            clip(t.a - .42);
            atlasCol = t.rgb * 1.32;
        }
        float depth = -TransformWorldToView(i.world).z;
        float3 c = i.colour * atlasCol;
        c *= FfxuMapShadow(c, i.world, float3(0, 1, 0));
        c = Fog(c, depth);
        c = Curve(c * _ffx_colour_scale);
        return saturate(float4(OutputColour(c), 1));
    }

    float4 CoverDepthFrag(CoverVaryings i) : SV_Target
    {
        RoomSceneryClip(i.clip);
        FloraNearDitherClip(i.nearKeep, i.clip);
        if (i.uv.x >= 0)
        {
            float4 t = SAMPLE_TEXTURE2D(_FloraAtlas, sampler_FloraAtlas, i.uv);
            clip(t.a - .42);
        }
        return 0;
    }
    float4 CoverDepthNormalsFrag(CoverVaryings i) : SV_Target
    {
        RoomSceneryClip(i.clip);
        FloraNearDitherClip(i.nearKeep, i.clip);
        if (i.uv.x >= 0)
        {
            float4 t = SAMPLE_TEXTURE2D(_FloraAtlas, sampler_FloraAtlas, i.uv);
            clip(t.a - .42);
        }
        return FfxuEncodeDepthNormal(i.world, float3(0, 0, 0));
    }
    ENDHLSL

    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" "Queue"="Geometry" }
        Pass
        {
            Tags { "LightMode"="UniversalForward" }
            Cull Off
            ZWrite On
            HLSLPROGRAM
            #pragma vertex CoverVert
            #pragma fragment CoverFrag
            #pragma target 4.5
            #pragma multi_compile_fragment _ FFXU_SHADOWS // lane R7: real-time shadows (Remastered)
            ENDHLSL
        }
        Pass
        {
            Tags { "LightMode"="DepthOnly" }
            Cull Off
            ZWrite On
            ColorMask 0
            HLSLPROGRAM
            #pragma vertex CoverVert
            #pragma fragment CoverDepthFrag
            #pragma target 4.5
            ENDHLSL
        }
        Pass
        {
            Name "DepthNormals"
            Tags { "LightMode"="DepthNormals" }
            Cull Off
            ZWrite On
            HLSLPROGRAM
            #pragma vertex CoverVert
            #pragma fragment CoverDepthNormalsFrag
            #pragma target 4.5
            #pragma multi_compile_fragment _ _GBUFFER_NORMALS_OCT
            ENDHLSL
        }
    }
}
