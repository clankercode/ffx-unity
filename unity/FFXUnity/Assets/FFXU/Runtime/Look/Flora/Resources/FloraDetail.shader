// FFXU (lane R9, flora): near-camera wildflowers, golden grass seed heads, and fallen leaves near trees.
Shader "Hidden/FFXU/Look/FloraDetail"
{
    Properties
    {
        _Tex("Ground texture", 2D) = "white" {}
        _MaterialColour("Ground colour", Vector) = (1,1,1,1)
        _FogEffect("Fog", Float) = 1
        _MaxDistance("Fade distance", Float) = 175
        _UseGreenMask("Use green mask", Float) = 1
    }
    HLSLINCLUDE
    #include "Assets/FFXU/Runtime/Shaders/ClassicSurface.hlsl"
    #include "Assets/FFXU/Runtime/Look/Foliage/Foliage.hlsl"

    struct FloraDetailItem { float3 position; float seed; float2 uv; float scale; float kind; float4 colour; };
    StructuredBuffer<FloraDetailItem> _FloraDetail;
    int _InstanceBase;
    float _MaxDistance, _UseGreenMask;

    struct DetailAttributes { float3 p : POSITION; float4 c : COLOR; };
    struct DetailVaryings { float4 clip : SV_POSITION; float3 world : TEXCOORD0; float3 colour : TEXCOORD1; float nearKeep : TEXCOORD2; };

    float DetailGreenMask(float3 c)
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

    DetailVaryings DetailVert(DetailAttributes i, uint svInstanceID : SV_InstanceID)
    {
        DetailVaryings o;
        FloraDetailItem b = _FloraDetail[_InstanceBase + (int)svInstanceID];
        float h1 = FoliageHash2(b.seed, 5.0);
        float h2 = FoliageHash2(b.seed, 7.0);

        float alive = step(FoliageUnderwater(b.position), .5);
        float3 groundCol = float3(.45, .55, .28);
        if (_UseGreenMask > .5)
        {
            float4 g = SAMPLE_TEXTURE2D_LOD(_Tex, sampler_Tex, b.uv, 1);
            alive *= DetailGreenMask(g.rgb) > h1 * .80 + .08 ? 1.0 : 0.0;
            groundCol = g.rgb;
        }

        float far = length(b.position - GetCameraPositionWS());
        float fade = saturate((_MaxDistance - far) / (.30 * _MaxDistance));
        fade *= fade * (3.0 - 2.0 * fade);
        // Lane B531: no shrink near the camera; only a near-plane dither (placement keeps the path clear).
        float nearKeep = FloraNearKeep(b.position, 4.0 * b.scale);

        float sc = b.scale * fade * alive;
        float ang = FoliageHash2(b.seed, 1.0) * 6.2831853;
        float ca = cos(ang), sa = sin(ang);
        float3 lp = float3(i.p.x * ca - i.p.z * sa, i.p.y, i.p.x * sa + i.p.z * ca) * sc;
        float3 world = b.position + lp;
        float weight = i.c.r;

        if (b.kind < 1.5) // wildflower / seed head sways briskly with the grass
        {
            float amp = sc * (b.kind < .5 ? 1.3 : 1.7);
            world += FoliageWindOffsetEx(world, weight * weight, b.seed, amp, .04);
        }
        else // fallen leaf: tiny gust-triggered twitch
        {
            float gust = FoliageGustValue(b.position) * _FoliageWind.z;
            float twitch = max(0, gust - .55) * sin(_FoliageWind.w * (1600 * FOLIAGE_W) + FoliageHash2(b.seed, 13.0) * 6.2831853);
            world.y += abs(twitch) * .25 * weight;
            world.xz += _FoliageWind.xy * twitch * .35 * weight;
        }

        float3 lit = b.colour.rgb * _MaterialColour.rgb;
        float luma = clamp(dot(lit, float3(.299, .587, .114)), .22, .85);
        float3 rgb;
        if (b.kind < .5) // wildflower: muted delicate petals (never blown out by Curve)
        {
            float3 petal;
            if (h2 < .36) petal = float3(.68, .66, .58);       // soft warm daisy
            else if (h2 < .66) petal = float3(.72, .60, .22);  // soft buttercup yellow
            else if (h2 < .84) petal = float3(.52, .48, .72);  // wild lavender
            else petal = float3(.72, .40, .46);                // tropical pink blossom
            float3 center = float3(.68, .48, .14);
            float3 stem = groundCol * lit * float3(.82, 1.08, .72);
            float3 head = lerp(center, petal, saturate((i.c.b - .5) * 2.0)) * luma;
            rgb = lerp(stem, head, step(.25, i.c.b));
        }
        else if (b.kind < 1.5) // muted warm wheat-tan grass seed panicles
        {
            float3 stem = groundCol * lit * float3(.88, 1.02, .68);
            float3 plume = lerp(float3(.48, .46, .26), float3(.58, .54, .34), h2) * luma;
            rgb = lerp(stem, plume, step(.5, i.c.b));
        }
        else // fallen leaf near trees: warm olive, golden ochre, russet brown
        {
            float3 leafCol = h2 < .35 ? float3(.38, .44, .18) : (h2 < .70 ? float3(.54, .38, .16) : float3(.42, .26, .14));
            rgb = leafCol * luma * i.c.g;
        }

        o.world = world;
        o.nearKeep = nearKeep;
        o.colour = rgb;
        o.clip = TransformWorldToHClip(world);
        if (sc <= 0) o.clip = float4(2, 2, 2, 1);
        return o;
    }

    float4 DetailFrag(DetailVaryings i) : SV_Target
    {
        RoomSceneryClip(i.clip);
        FloraNearDitherClip(i.nearKeep, i.clip);
        float depth = -TransformWorldToView(i.world).z;
        float3 c = i.colour * FfxuMapShadow(i.colour, i.world, float3(0, 1, 0));
        c = Fog(c, depth);
        c = Curve(c * _ffx_colour_scale);
        return saturate(float4(OutputColour(c), 1));
    }

    float4 DetailDepthFrag(DetailVaryings i) : SV_Target { RoomSceneryClip(i.clip); FloraNearDitherClip(i.nearKeep, i.clip); return 0; }
    float4 DetailDepthNormalsFrag(DetailVaryings i) : SV_Target
    {
        RoomSceneryClip(i.clip);
        FloraNearDitherClip(i.nearKeep, i.clip);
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
            #pragma vertex DetailVert
            #pragma fragment DetailFrag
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
            #pragma vertex DetailVert
            #pragma fragment DetailDepthFrag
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
            #pragma vertex DetailVert
            #pragma fragment DetailDepthNormalsFrag
            #pragma target 4.5
            #pragma multi_compile_fragment _ _GBUFFER_NORMALS_OCT
            ENDHLSL
        }
    }
}
