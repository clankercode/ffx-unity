// FFXU (lane R12, kilika-woods): alpha-cut hanging & climbing vines shader with distance fade,
// area-matched wind drift (slow calm breath in Kilika/Macalania woods), translucency and R7 shadows.
Shader "Hidden/FFXU/Look/FloraVine"
{
    Properties
    {
        _FloraVineAtlas("Vine leaf atlas", 2D) = "white" {}
        _MaxDistance("Fade distance", Float) = 380
        [Toggle] _AlphaToMask("Alpha to coverage", Float) = 0
    }
    HLSLINCLUDE
    #include "Assets/FFXU/Runtime/Shaders/ClassicSurface.hlsl"
    #include "Assets/FFXU/Runtime/Look/Foliage/Foliage.hlsl"

    TEXTURE2D(_FloraVineAtlas); SAMPLER(sampler_FloraVineAtlas);
    float _MaxDistance;
    // lane B404: a region's restyle (Macalania: crystal strands in the room's own crystal colour); w 0 = off
    float4 _VineTint;
    float3 VineTintHue() { return _VineTint.rgb / max(max(_VineTint.r, max(_VineTint.g, _VineTint.b)), 1e-3); }
    static const float3 VineLuma = float3(.299, .587, .114);
    // round 4: the restyled strands wear the room's leading crystal texture (_Tex from its material, the window of it
    // they take, its colour and emissiveness) and its brightest colour shines through them (_VineGlow)
    float4 _VineWindow, _VineGlow;
    float _VineTextured;
    // Restyled leaves are crystal blades: the atlas leaf (one half of the atlas each, centred on u .25 / .75) drawn
    // 1.5 times narrower across the same card; what falls outside the narrowed leaf is cut.
    float2 VineLeafUv(float2 uv)
    {
        if (_VineTint.w <= .5) return uv;
        float centre = uv.x < .5 ? .25 : .75;
        float du = (uv.x - centre) * 1.5;
        clip(.235 - abs(du));
        return float2(centre + du, uv.y);
    }
    // The room texel a restyled strand shows at a card spot (each atlas half spans the whole window)
    float3 VineRoomTexel(float2 uv)
    {
        if (_VineTextured < .5) return _VineTint.rgb;
        float2 local = float2(frac(uv.x * 2.0), uv.y);
        return SAMPLE_TEXTURE2D(_Tex, sampler_Tex, _VineWindow.xy + local * _VineWindow.zw).rgb * _MaterialColour.rgb
            * (1 + _Emissiveness.rgb);
    }

    struct VineAttributes
    {
        float3 p : POSITION;
        float3 n : NORMAL;
        float2 uv : TEXCOORD0;
        float4 wind : TEXCOORD1; // x bendWeight, y seed, z amplitude, w isStem (1 stem, 0 leaf)
        float4 c : COLOR;        // rgb room lighting colour, a AO
    };

    struct VineVaryings
    {
        float4 clip : SV_POSITION;
        float3 world : TEXCOORD0;
        float2 uv : TEXCOORD1;
        float4 colour : TEXCOORD2; // rgb lit colour, a isStem
        float fade : TEXCOORD3;
        float nearKeep : TEXCOORD4;
    };

    VineVaryings VineVert(VineAttributes i)
    {
        VineVaryings o;
        float3 world = i.p;
        float far = length(world - GetCameraPositionWS());
        float fade = saturate((_MaxDistance - far) / (.28 * _MaxDistance));
        fade *= fade * (3.0 - 2.0 * fade);
        // Lane B531: a restyled strand never shrinks near the camera; it only dithers out at the near plane
        // (leaf cards <= 4.6 long). Kilika's vines keep their look (no near dither either).
        float nearKeep = _VineTint.w > .5 ? FloraNearKeep(world, 4.0) : 1.0;

        // Hanging vines & catenary arcs sway slowly (stiffness 0.72); in Kilika woods (_FoliageWind.z=0.10, calm=1)
        // this produces a subtle, serene sheltered-canopy drift with zero flutter.
        world += FoliageWindOffsetEx(world, i.wind.x, i.wind.y, i.wind.z, .72);

        float3 n = normalize(i.n);
        float sunWrap = saturate(dot(n, _FoliageLight.xyz) * .45 + .64);
        float isStem = i.wind.w;
        float3 baseRgb = i.c.rgb * i.c.a * lerp(.78, 1.16, sunWrap);
        if (isStem < .5)
            baseRgb = FoliageShade(baseRgb, world, n, i.wind.x, i.wind.y, 1, .52, .65);
        else if (_VineTint.w > .5)
            baseRgb = dot(baseRgb, VineLuma) * VineTintHue() * .95; // lane B404: a crystal strand in the room's own colour
        else
            baseRgb *= float3(.36, .42, .20); // dark olive-woody vine stem

        o.world = world;
        o.uv = i.uv;
        o.colour = float4(baseRgb, isStem);
        o.fade = fade;
        o.nearKeep = nearKeep;
        o.clip = TransformWorldToHClip(world);
        if (fade <= .01) o.clip = float4(2, 2, 2, 1);
        return o;
    }

    float4 VineFrag(VineVaryings i) : SV_Target
    {
        SeeThroughClip(i.world, i.clip);
        FloraNearDitherClip(i.nearKeep, i.clip);
        float3 c = i.colour.rgb;
        if (i.colour.a < .5)
        {
            float4 t = SAMPLE_TEXTURE2D(_FloraVineAtlas, sampler_FloraVineAtlas, VineLeafUv(i.uv));
            clip(t.a * i.fade - .40);
            if (_VineTint.w > .5)
            {
                // lane B404 round 4: the leaf's light on the room's own crystal texture, never green; the atlas gives
                // only the shape and a soft vein shading; the crystal's brightest colour shines through toward the tip
                float3 room = VineRoomTexel(i.uv);
                float vein = lerp(.82, 1.12, saturate(dot(t.rgb, VineLuma) * 2.2));
                c = c * room * vein * 1.3 + _VineGlow.rgb * (.10 + .22 * i.uv.y) * saturate(dot(room, VineLuma) * 1.6 + .3);
            }
            else
                c *= t.rgb * 1.24;
        }
        else
        {
            clip(i.fade - .15);
            if (_VineTint.w > .5) c += _VineGlow.rgb * .08; // the crystal strand's faint inner light
        }
        float depth = -TransformWorldToView(i.world).z;
        c *= FfxuMapShadow(c, i.world, float3(0, 1, 0));
        c = Fog(c, depth);
        c = Curve(c * _ffx_colour_scale);
        return saturate(float4(OutputColour(c), 1));
    }

    float4 VineDepthFrag(VineVaryings i) : SV_Target
    {
        SeeThroughClip(i.world, i.clip);
        FloraNearDitherClip(i.nearKeep, i.clip);
        if (i.colour.a < .5)
        {
            float4 t = SAMPLE_TEXTURE2D(_FloraVineAtlas, sampler_FloraVineAtlas, VineLeafUv(i.uv));
            clip(t.a * i.fade - .40);
        }
        else
        {
            clip(i.fade - .15);
        }
        return 0;
    }
    float4 VineDepthNormalsFrag(VineVaryings i) : SV_Target
    {
        SeeThroughClip(i.world, i.clip);
        FloraNearDitherClip(i.nearKeep, i.clip);
        if (i.colour.a < .5)
        {
            float4 t = SAMPLE_TEXTURE2D(_FloraVineAtlas, sampler_FloraVineAtlas, VineLeafUv(i.uv));
            clip(t.a * i.fade - .40);
        }
        else
        {
            clip(i.fade - .15);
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
            AlphaToMask [_AlphaToMask]
            HLSLPROGRAM
            #pragma vertex VineVert
            #pragma fragment VineFrag
            #pragma target 3.5
            #pragma multi_compile_fragment _ FFXU_SHADOWS // lane R7: real-time shadows (Remastered)
            ENDHLSL
        }
        Pass
        {
            Tags { "LightMode"="DepthOnly" }
            Cull Off
            ZWrite On
            ColorMask 0
            AlphaToMask [_AlphaToMask]
            HLSLPROGRAM
            #pragma vertex VineVert
            #pragma fragment VineDepthFrag
            #pragma target 3.5
            ENDHLSL
        }
        Pass
        {
            Name "DepthNormals"
            Tags { "LightMode"="DepthNormals" }
            Cull Off
            ZWrite On
            AlphaToMask [_AlphaToMask]
            HLSLPROGRAM
            #pragma vertex VineVert
            #pragma fragment VineDepthNormalsFrag
            #pragma target 3.5
            #pragma multi_compile_fragment _ _GBUFFER_NORMALS_OCT
            ENDHLSL
        }
    }
}
