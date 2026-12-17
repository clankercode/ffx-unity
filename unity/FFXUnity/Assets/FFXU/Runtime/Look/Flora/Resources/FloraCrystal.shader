// FFXU (lane B404, macalania-flora): the Macalania set's faceted crystal pieces (leaf rosettes, sprays, luminous
// flowers, edge shards, drifting motes). Each piece takes one of the room's own texture colours and the baked light of
// the ground it stands on, so it sits in the room's light like the ground does; crystal facets catch the room's light
// direction as a slow glint, leaf tips, petals and motes carry a soft light of their own, and leaves sway in the room's
// wind. Drawn instanced from a structured buffer, grouped by kind.
Shader "Hidden/FFXU/Look/FloraCrystal"
{
    Properties
    {
        _FogEffect("Fog", Float) = 1
        _MaxDistance("Fade distance", Float) = 720
    }
    HLSLINCLUDE
    #include "Assets/FFXU/Runtime/Shaders/ClassicSurface.hlsl"
    #include "Assets/FFXU/Runtime/Look/Foliage/Foliage.hlsl"

    struct CrystalItem { float3 position; float seed; float4 colour; float scale; float kind; float2 extra; float4 light; };
    StructuredBuffer<CrystalItem> _CrystalItems;
    int _InstanceBase;
    float _MaxDistance;

    struct CrystalAttributes { float3 p : POSITION; float3 n : NORMAL; float4 c : COLOR; };
    struct CrystalVaryings
    {
        float4 clip : SV_POSITION;
        float3 world : TEXCOORD0;
        float3 colour : TEXCOORD1;
    };

    CrystalVaryings CrystalVert(CrystalAttributes i, uint svInstanceID : SV_InstanceID)
    {
        CrystalVaryings o;
        CrystalItem b = _CrystalItems[_InstanceBase + (int)svInstanceID];
        bool mote = b.kind > 3.5;
        bool shard = b.kind > 2.5 && !mote;
        float t = _FoliageWind.w;
        float ph = FoliageHash2(b.seed, 11.0) * 6.2831853;

        float3 centre = b.position;
        if (mote) // a slow wandering drift and bob; every rate a whole number of turns per clock wrap (1024 s)
        {
            centre += float3(
                sin(t * (37 * FOLIAGE_W) + ph) * b.extra.x + sin(t * (91 * FOLIAGE_W) + ph * 1.7) * b.extra.x * .3,
                sin(t * (53 * FOLIAGE_W) + ph * 1.3) * b.extra.y,
                cos(t * (31 * FOLIAGE_W) + ph * 1.1) * b.extra.x);
        }

        float far = length(centre - GetCameraPositionWS());
        float maxD = mote ? min(_MaxDistance, 260.0) : _MaxDistance;
        float fade = saturate((maxD - far) / (.28 * maxD));
        fade *= fade * (3.0 - 2.0 * fade);
        float size = mote ? 1.4 * b.scale : (b.kind < .5 ? 4.5 : (b.kind < 1.5 ? 10.0 : 5.0)) * b.scale;
        // The set thins out towards the camera: each rooted piece leaves at its own size on screen (12-24% of the view's
        // height), so the foreground keeps a few small pieces and none stands in front of the path. A mote never grows
        // past a small spark (about 1% of the view) and keeps 3-8 m clear of the lens.
        float share = FloraViewShare(centre, size);
        float off = saturate(_FloraViewFadeOff);
        if (mote)
            fade *= max(min(1.0, .009 / max(share, 1e-5)), off) * smoothstep(30.0, 80.0, far);
        else
        {
            float limit = lerp(.12, .24, FoliageHash2(b.seed, 23.0));
            fade *= max(1.0 - smoothstep(limit * .7, limit, share), off);
        }

        float sc = b.scale * fade;
        float ang = FoliageHash2(b.seed, 1.0) * 6.2831853 + (mote ? t * (160 * FOLIAGE_W) : 0);
        float ca = cos(ang), sa = sin(ang);
        float3 lp = float3(i.p.x * ca - i.p.z * sa, i.p.y, i.p.x * sa + i.p.z * ca) * sc;
        float3 n = normalize(float3(i.n.x * ca - i.n.z * sa, i.n.y, i.n.x * sa + i.n.z * ca));
        float3 world = centre + lp;
        float weight = i.c.r;
        if (!mote && !shard) // crystal leaves are stiff: a slow sway, never a flutter
            world += FoliageWindOffsetEx(world, weight * weight, b.seed, sc * (b.kind < .5 ? .35 : .55), .3);

        // the ground's baked light on the room's own colour, darker in the crowded base
        float3 rgb = b.colour.rgb * b.light.rgb * lerp(.55, 1.0, i.c.g);
        float3 L = normalize(_FoliageLight.xyz + float3(0, 1e-4, 0));
        float3 eye = normalize(world - GetCameraPositionWS());
        float facing = saturate(dot(n, L) * .5 + .5);
        rgb *= lerp(.72, 1.22, facing);
        if (!mote)
            rgb = FoliageShade(rgb, world, n, weight, b.seed, 1, shard ? .35 : .62, .45);
        // Every added light follows the light where the piece stands (the ground's baked colour, as the room's own
        // surfaces multiply it): a piece in a dark hollow glows as little as its ground is lit, never brighter than its place.
        float3 here = saturate(b.light.rgb);
        // a slow glint where a facet turns the room's light towards the eye, and a cool rim on the crystal's edges
        float glint = pow(saturate(dot(reflect(eye, n), L)), 24.0) * (.55 + .45 * sin(t * (180 * FOLIAGE_W) + ph * 3.0));
        float rim = pow(1 - abs(dot(n, eye)), 3.0);
        float level = saturate(_FoliageLight.w + .35);
        rgb += b.colour.rgb * here * (glint * (shard ? .8 : .6) + rim * .14) * level;
        // own light: leaf tips a little, petals most, breathing slowly; a mote is a faint spark in the room's own colour
        float breath = .8 + .2 * sin(t * (64 * FOLIAGE_W) + ph * 2.0);
        if (mote) rgb = b.colour.rgb * lerp(.22, .4, i.c.b * breath);
        else rgb += b.colour.rgb * here * i.c.b * .45 * breath;

        o.world = world;
        o.colour = rgb;
        o.clip = TransformWorldToHClip(world);
        if (sc <= 0) o.clip = float4(2, 2, 2, 1);
        return o;
    }

    float4 CrystalFrag(CrystalVaryings i) : SV_Target
    {
        RoomSceneryClip(i.clip);
        float depth = -TransformWorldToView(i.world).z;
        float3 c = i.colour;
        c *= FfxuMapShadow(c, i.world, float3(0, 1, 0));
        c = Fog(c, depth);
        c = Curve(c * _ffx_colour_scale);
        return saturate(float4(OutputColour(c), 1));
    }

    float4 CrystalDepthFrag(CrystalVaryings i) : SV_Target
    {
        RoomSceneryClip(i.clip);
        return 0;
    }
    float4 CrystalDepthNormalsFrag(CrystalVaryings i) : SV_Target
    {
        RoomSceneryClip(i.clip);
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
            #pragma vertex CrystalVert
            #pragma fragment CrystalFrag
            #pragma target 4.5
            #pragma multi_compile_fragment _ FFXU_SHADOWS
            ENDHLSL
        }
        Pass
        {
            Tags { "LightMode"="DepthOnly" }
            Cull Off
            ZWrite On
            ColorMask 0
            HLSLPROGRAM
            #pragma vertex CrystalVert
            #pragma fragment CrystalDepthFrag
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
            #pragma vertex CrystalVert
            #pragma fragment CrystalDepthNormalsFrag
            #pragma target 4.5
            #pragma multi_compile_fragment _ _GBUFFER_NORMALS_OCT
            ENDHLSL
        }
    }
}
