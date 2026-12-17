// FFXU (lane B404, macalania-flora): the Macalania set's faceted crystal pieces (leaf rosettes, sprays, luminous
// flowers, edge shards, drifting motes). Each piece wears a window of one of the room's own crystal textures (the
// draw's _Tex, the source material's own colour, UV scroll and emissiveness) lit by the room's baked light, as the
// room's own surfaces draw it: leaves and sprays take the light the room gives its crystal cards, so they sit in the
// blue light and never as silhouettes. Light through the crystal (a translucent rim, a slow glint where a facet turns
// the room's light to the eye, and the leaf tips' own soft light) takes the texture's brightest colour. Leaves sway in
// the room's wind. Drawn instanced from a structured buffer, one draw per kind and texture.
Shader "Hidden/FFXU/Look/FloraCrystal"
{
    Properties
    {
        _Tex("Room texture", 2D) = "white" {}
        _MaterialColour("Material colour", Vector) = (1,1,1,1)
        _UvOffset("UV offset", Vector) = (0,0,0,0)
        _SkinMean("Texture mean colour", Vector) = (1,1,1,1)
        _SkinGlow("Texture glow colour", Vector) = (1,1,1,1)
        _Textured("Textured", Float) = 0
        _CrystalLook("Look (0 windows, 1 frost, 2 rooted, 3 accents)", Float) = 0
        _FogEffect("Fog", Float) = 1
        _MaxDistance("Fade distance", Float) = 720
    }
    HLSLINCLUDE
    #include "Assets/FFXU/Runtime/Shaders/ClassicSurface.hlsl"
    #include "Assets/FFXU/Runtime/Look/Foliage/Foliage.hlsl"

    struct CrystalItem { float3 position; float seed; float4 colour; float scale; float kind; float2 extra; float4 light; float4 window; };
    StructuredBuffer<CrystalItem> _CrystalItems;
    int _InstanceBase;
    float _MaxDistance;
    float4 _SkinMean, _SkinGlow;
    float _Textured;
    float _CrystalLook;

    struct CrystalAttributes { float3 p : POSITION; float3 n : NORMAL; float4 c : COLOR; float2 uv : TEXCOORD0; };
    struct CrystalVaryings
    {
        float4 clip : SV_POSITION;
        float3 world : TEXCOORD0;
        float3 shade : TEXCOORD1; // multiplies the texel (the room's light on the piece)
        float3 add : TEXCOORD2;   // light through the crystal, scaled by the texel's brightness
        float2 uv : TEXCOORD3;
        float nearKeep : TEXCOORD4;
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
        // Lane B531: no piece shrinks as the camera nears (the old per-piece screen-share limits melted the lake's
        // crystals on approach). Placement keeps the path clear; a piece only dithers out at the near plane.
        float nearKeep = FloraNearKeep(centre, size);

        float sc = b.scale * fade;
        float ang = FoliageHash2(b.seed, 1.0) * 6.2831853 + (mote ? t * (160 * FOLIAGE_W) : 0);
        float ca = cos(ang), sa = sin(ang);
        float3 lp = float3(i.p.x * ca - i.p.z * sa, i.p.y, i.p.x * sa + i.p.z * ca) * sc;
        float3 n = normalize(float3(i.n.x * ca - i.n.z * sa, i.n.y, i.n.x * sa + i.n.z * ca));
        float3 world = centre + lp;
        float weight = i.c.r;
        if (!mote && !shard) // crystal leaves are stiff: a slow sway, never a flutter
            world += FoliageWindOffsetEx(world, weight * weight, b.seed, sc * (b.kind < .5 ? .35 : .55), .3);

        // the piece's own shade of its texture: its colour over the texture's mean (hue kept), the texture alone when
        // the room's texture is not to hand
        bool textured = _Textured > .5;
        // the piece's colour as a ratio to the mean of the windows it wears: on average it shows its room colour
        float3 tone = textured ? clamp(b.colour.rgb / max(_SkinMean.rgb, .03), .2, 1.8) : b.colour.rgb;
        float3 L = normalize(_FoliageLight.xyz + float3(0, 1e-4, 0));
        float3 eye = normalize(world - GetCameraPositionWS());
        float facing = saturate(dot(n, L) * .5 + .5);
        // the room's baked light, as its own surfaces take it; a little darker in the crowded base
        float3 shade = tone * b.light.rgb * lerp(.62, 1.0, i.c.g) * lerp(.80, 1.16, facing);
        // Every added light follows the light where the piece stands: a piece in a dark hollow glows as little as its
        // ground is lit, never brighter than its place.
        float3 here = saturate(b.light.rgb);
        float level = saturate(_FoliageLight.w + .35);
        float glint = pow(saturate(dot(reflect(eye, n), L)), 24.0) * (.55 + .45 * sin(t * (180 * FOLIAGE_W) + ph * 3.0));
        // |dot| of two unit vectors can round past 1, and pow of a negative is NaN (review B404)
        float rim = pow(saturate(1 - abs(dot(n, eye))), 2.5);
        float back = pow(saturate(dot(eye, L)), 3.0) * 1.2 + pow(saturate(dot(eye, L) * .55 + .45), 2.0) * .35;
        float breath = .8 + .2 * sin(t * (64 * FOLIAGE_W) + ph * 2.0);
        float3 glowColour = _SkinGlow.rgb * (textured ? 1.0 : tone / max(_SkinMean.rgb, .03));
        // light through the crystal (translucent rim, back light), the facet glint and the tips' own soft light
        float through = shard ? (rim * .22 + glint * .8) : (rim * .34 + back * (.18 + .3 * weight) + glint * .55);
        through += i.c.b * (shard ? .25 : .45) * breath;
        float3 add = glowColour * here * through * level;
        // Lane B532: the frosted looks (no texture). Each piece is smooth ice: its normal leans to the piece's own round
        // shape (no flat paper facets). Ice takes its colour from its depth, so the body is the room's hue made deeper
        // and more saturated at the root, rising to a pale lit tip that holds a little light; a soft rim of light runs
        // round its edge where the eye looks through the thinnest ice. No speckle, no bands: there is no texture.
        if (_CrystalLook > .5 && !mote)
        {
            float3 lumW = float3(.299, .587, .114);
            float3 round = normalize(float3(lp.x, 0, lp.z) + float3(0, length(lp.xz) * .6 + 1e-3, 0));
            float3 ns = normalize(lerp(n, round, .55));
            float rise = shard ? saturate(i.p.y / 4.0) : saturate(weight);
            rise = rise * rise * (3.0 - 2.0 * rise);
            float3 hue = b.colour.rgb;
            float3 deep = max(lerp(dot(hue, lumW).xxx, hue, 2.0), 0) * .5;
            float3 glowHue = max(lerp(dot(_SkinGlow.rgb, lumW).xxx, _SkinGlow.rgb, 1.6), 0);
            float3 tipColour = lerp(hue, max(glowHue, hue), .6);
            float3 body = lerp(deep, tipColour, rise);
            float softFacing = saturate(dot(ns, L) * .3 + .7);
            shade = body * b.light.rgb * lerp(.8, 1.0, i.c.g) * softFacing;
            float frostRim = pow(saturate(1 - abs(dot(ns, eye))), 2.2);
            float sheen = pow(saturate(dot(reflect(eye, ns), L)), 16.0) * .35;
            float held = rise * rise * .3 * breath;
            add = tipColour * here * level * (frostRim * .7 + sheen + held + i.c.b * .2 * breath);
        }
        if (mote) { shade = 0; add = b.colour.rgb * lerp(.22, .4, i.c.b * breath); }

        float2 uv = i.uv;
        if (FoliageHash2(b.seed, 31.0) > .5) uv.x = 1 - uv.x;
        o.uv = b.window.xy + uv * b.window.zw + _UvOffset.xy;
        o.nearKeep = nearKeep;
        o.world = world;
        o.shade = shade;
        o.add = add;
        o.clip = TransformWorldToHClip(world);
        if (sc <= 0) o.clip = float4(2, 2, 2, 1);
        return o;
    }

    float4 CrystalFrag(CrystalVaryings i) : SV_Target
    {
        RoomSceneryClip(i.clip);
        FloraNearDitherClip(i.nearKeep, i.clip);
        float depth = -TransformWorldToView(i.world).z;
        float3 texel = 1;
        float bright = 1;
        if (_Textured > .5)
        {
            float4 t = SAMPLE_TEXTURE2D(_Tex, sampler_Tex, i.uv);
            // a cut-out texel (a leaf card's gap) takes the texture's mean, so the facet stays whole
            texel = lerp(_SkinMean.rgb / max(_MaterialColour.rgb, .03), t.rgb, saturate(t.a * 2.0));
            bright = saturate(dot(texel, float3(.299, .587, .114)) * 1.6 + .25);
        }
        float3 c = texel * _MaterialColour.rgb * (1 + _Emissiveness.rgb) * i.shade + i.add * bright;
        c *= FfxuMapShadow(c, i.world, float3(0, 1, 0));
        c = Fog(c, depth);
        c = Curve(c * _ffx_colour_scale);
        return saturate(float4(OutputColour(c), 1));
    }

    float4 CrystalDepthFrag(CrystalVaryings i) : SV_Target
    {
        RoomSceneryClip(i.clip);
        FloraNearDitherClip(i.nearKeep, i.clip);
        return 0;
    }
    float4 CrystalDepthNormalsFrag(CrystalVaryings i) : SV_Target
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
