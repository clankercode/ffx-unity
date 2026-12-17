// FFXU's generated grass (lane R6, foliage): FoliageGrass.cs draws one clump per instance (three tapered blades of
// its generated mesh), placed from a structured buffer. Each clump takes its colour from the ground texture under it
// and goes through the classic map's own fog, curve and colour scale (ClassicSurface.hlsl), so it reads as part of
// the ground. Clumps on texels that aren't green or yellow-green, under the room's water, or beyond the fade
// distance collapse to nothing. Nothing here comes from the game's files.
Shader "Hidden/FFXU/Look/FoliageGrass"
{
    Properties
    {
        _Tex("Ground texture", 2D) = "white" {}
        _MaterialColour("Ground colour", Vector) = (1,1,1,1)
        _FogEffect("Fog", Float) = 1
        _UvOffset("Ground UV offset", Vector) = (0,0,0,0)
        _GrassCut("Ground alpha cut (-1 none)", Float) = -1
        _MaxDistance("Fade distance", Float) = 400
    }
    HLSLINCLUDE
    #include "Assets/FFXU/Runtime/Shaders/ClassicSurface.hlsl"
    #include "Assets/FFXU/Runtime/Look/Foliage/Foliage.hlsl"
    // Graphics.RenderMeshPrimitives: the instance index through Unity's indirect arguments (Vulkan's SV_InstanceID
    // counts from the draw's first instance)

    // FoliageGrass.Blade (48 bytes)
    struct GrassBlade { float3 position; float seed; float2 uv; uint material; float edge; float4 colour; };
    StructuredBuffer<GrassBlade> _Blades;
    int _InstanceBase;
    float _MaxDistance, _GrassCut;
    float _FoliageGrassDebug; // global: 1 draws every clump, magenta (--foliage-grass-debug)

    struct GrassAttributes { float3 p:POSITION; };
    struct GrassVaryings { float4 clip:SV_POSITION; float3 world:TEXCOORD0; float3 colour:TEXCOORD1; float nearKeep:TEXCOORD2; };

    // 1 on green and yellow-green vegetation (hue 56-118 deg, soft ramp 46-56 & 118-128, sat > ~.18), 0 on dirt/sand/cyan.
    // Keep in step with FoliageGrass.GreenMask.
    float GrassMask(float3 c)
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

    GrassVaryings GrassVert(GrassAttributes i, uint svInstanceID : SV_InstanceID)
    {
        GrassVaryings o;
        GrassBlade b = _Blades[_InstanceBase + (int)svInstanceID];
        float k = i.p.z, y = i.p.y;
        float seed = FoliageHash2(b.seed, 3.0 + k * 7.0);
        float h1 = FoliageHash2(seed, 5.0), h2 = FoliageHash2(seed, 7.0);
        float h3 = FoliageHash2(seed, 9.0), h4 = FoliageHash2(b.seed, 13.0);

        // the ground under the clump: its colour, and whether grass grows there
        float4 g = SAMPLE_TEXTURE2D_LOD(_Tex, sampler_Tex, b.uv + _UvOffset.xy, 1);
        float alive = GrassMask(g.rgb) > h4 * .98 + .01 ? 1 : 0;
        if (_GrassCut >= 0) alive *= step(_GrassCut, g.a);
        alive *= step(FoliageUnderwater(b.position), .5);
        if (_FoliageGrassDebug > .5) alive = 1;
        // distance fade: the last quarter of the distance shrinks the clump to nothing
        float far = length(b.position - GetCameraPositionWS());
        float fade = saturate((_MaxDistance - far) / (.25 * _MaxDistance));
        fade *= fade * (3 - 2 * fade);
        // Lane B531: no shrink near the camera; only a near-plane dither (placement keeps the path clear).
        float nearKeep = FloraNearKeep(b.position, 6.0);

        // the blade: 1.5-4.5 units tall (15-45 cm), taller along path edges and rocks (edge boost), 3-6 cm wide
        float edgeScale = 1 + saturate(b.edge) * .62;
        float height = lerp(1.5, 4.5, h1 * h1) * edgeScale * fade * alive;
        float halfWidth = lerp(.15, .3, h2) * (1 - .8 * pow(y, 1.5));
        float angle = FoliageHash2(b.seed, 1.0) * 6.2831853 + k * 2.0944 + (h3 - .5) * 1.1;
        float2 across = float2(cos(angle), sin(angle));
        float2 facing = float2(-across.y, across.x);
        float2 rootOffset = facing * (h2 - .5) * .5 + across * (h3 - .5) * .4;
        float lean = lerp(.1, .5, h3) * height;
        float3 world = b.position;
        world.xz += (rootOffset + across * (i.p.x * halfWidth)) * fade + facing * lean * y * y;
        world.y += height * y * (1 - .15 * (lean / max(height, 1e-3)) * y);
        world += FoliageMotion(world, pow(y, 1.5), seed, height * .35);

        // colour: the ground's texel and painted light, darker at the root, lighter at the tip, with travelling gust sheen
        float3 normal = normalize(float3(facing.x, .35, facing.y));
        float3 rgb = g.rgb * b.colour.rgb * _MaterialColour.rgb * (1 + _Emissiveness.rgb);
        rgb = FoliageShade(rgb, world, normal, y, seed, 2, .45, .6);
        float gustSheen = FoliageGustValue(b.position) * _FoliageWind.z * saturate(1 - _FoliageWindCalm.y) * y * .16;
        rgb *= lerp(1, 1.18, y) * (1 + gustSheen);
        if (_FoliageGrassDebug > .5) rgb = float3(1, 0, 1);

        o.world = world;
        o.nearKeep = nearKeep;
        o.colour = rgb;
        o.clip = TransformWorldToHClip(world);
        // a collapsed clump: outside the clip volume, so nothing rasterises
        if (height <= 0) o.clip = float4(2, 2, 2, 1);
        return o;
    }

    float4 GrassFrag(GrassVaryings i) : SV_Target
    {
        RoomSceneryClip(i.clip);
        FloraNearDitherClip(i.nearKeep, i.clip);
        float depth = -TransformWorldToView(i.world).z;
        float3 c = i.colour * FfxuMapShadow(i.colour, i.world, float3(0, 1, 0));
        c = Fog(c, depth);
        c = Curve(c * _ffx_colour_scale);
        return saturate(float4(OutputColour(c), 1));
    }

    float4 GrassDepthFrag(GrassVaryings i) : SV_Target { RoomSceneryClip(i.clip); FloraNearDitherClip(i.nearKeep, i.clip); return 0; }
    float4 GrassDepthNormalsFrag(GrassVaryings i) : SV_Target
    {
        RoomSceneryClip(i.clip);
        FloraNearDitherClip(i.nearKeep, i.clip);
        return FfxuEncodeDepthNormal(i.world, float3(0, 1, 0));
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
            #pragma vertex GrassVert
            #pragma fragment GrassFrag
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
            #pragma vertex GrassVert
            #pragma fragment GrassDepthFrag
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
            #pragma vertex GrassVert
            #pragma fragment GrassDepthNormalsFrag
            #pragma target 4.5
            #pragma multi_compile_fragment _ _GBUFFER_NORMALS_OCT
            ENDHLSL
        }
    }
}
