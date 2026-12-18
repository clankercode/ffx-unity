// FFXU (lane B550, macalania-hero-meshes): a large authored piece (a frozen fall, a pressure ridge of lake ice, a crystal
// growth round a root), drawn in the FloraCrystal family. The piece wears one of the room's own textures (the draw's _Tex,
// the source material's colour, UV scroll and emissiveness), mapped in world space over three axes so a mesh of our own
// takes the room's grain at the room's scale, lit by the light the room bakes into that material's own surfaces.
// Ice takes the B548 crystals' rule for its colour: the room's own ice hue (so it keeps the room's blue and grain),
// more saturated in the thick core, but at the level of the room's sky rather than its rock (the rock is far darker than
// ice): about two thirds of the sky's brightness in the core, rising to the sky's where the ice thins (_Ice 0: the room's
// own lit material instead). Over that, in the seen colour, the room's sky light: a bright rim where the eye grazes a thin
// edge, light through the thin ice (most when looking toward the room's light), a gloss and a broad lift on the lit side,
// and a pale tip. Each pulls toward the sky's colour and never past it; all fade with the room's fog and follow the light
// where the piece hangs. Pass the room's light and colours only: no fixed tint.
// One non-instanced draw per piece; the vertex shader places it by _HeroToWorld (the draw itself uses an identity matrix).
Shader "Hidden/FFXU/Look/FloraHero"
{
    Properties
    {
        _Tex("Room texture", 2D) = "white" {}
        _MaterialColour("Material colour", Vector) = (1,1,1,1)
        _UvOffset("UV offset", Vector) = (0,0,0,0)
        _SkinMean("Texture mean colour", Vector) = (1,1,1,1)
        _SkinGlow("Texture glow colour", Vector) = (1,1,1,1)
        _SkinLight("Room light on the material", Vector) = (.5,.5,.5,1)
        _Textured("Textured", Float) = 0
        _TexScale("World units per texture repeat", Float) = 80
        _Tint("Light share", Float) = 1
        _Rim("Sky rim on thin edges", Float) = 1
        _Glint("Light through the ice and gloss", Float) = 1
        _Pale("Pale tips", Float) = 1
        _Core("Deep core", Float) = 1
        _Ice("Ice colour share", Float) = 1
        _FogEffect("Fog", Float) = 1
    }
    HLSLINCLUDE
    #include "Assets/FFXU/Runtime/Shaders/ClassicSurface.hlsl"
    #include "Assets/FFXU/Runtime/Look/Foliage/Foliage.hlsl"

    float4x4 _HeroToWorld;
    float4 _SkinMean, _SkinGlow, _SkinLight;
    float _Textured, _TexScale, _Tint, _Rim, _Glint, _Pale, _Core, _Ice;

    struct HeroAttributes { float3 p : POSITION; float3 n : NORMAL; float4 c : COLOR; };
    struct HeroVaryings
    {
        float4 clip : SV_POSITION;
        float3 world : TEXCOORD0;
        float3 normal : TEXCOORD1;
        float4 colour : TEXCOORD2; // r thin ice, g open (ambient occlusion), b own light, a near keep
    };

    HeroVaryings HeroVert(HeroAttributes i)
    {
        HeroVaryings o;
        float3 world = mul(_HeroToWorld, float4(i.p, 1)).xyz;
        // the matrix scales evenly (a placement is position, turn and one scale), so its 3x3 turns normals too
        float3 n = mul((float3x3)_HeroToWorld, i.n);
        o.normal = n * rsqrt(max(dot(n, n), 1e-12));
        o.world = world;
        o.colour = float4(saturate(i.c.rgb), FloraNearKeep(world, 0));
        o.clip = TransformWorldToHClip(world);
        return o;
    }

    // The room's texture over three world axes, each weighted by how squarely the surface faces it (a sharp blend, so
    // the grain reads as one surface, not three crossed). x and z planes run the texture's v down the world's y.
    float3 HeroTexel(float3 world, float3 n, out float bright)
    {
        bright = 1;
        if (_Textured < .5) return 1;
        float3 w = pow(abs(n), 4.0);
        w /= max(w.x + w.y + w.z, 1e-4);
        float3 p = world / max(_TexScale, 1e-3);
        float4 tx = SAMPLE_TEXTURE2D(_Tex, sampler_Tex, float2(p.z, -p.y) + _UvOffset.xy);
        float4 ty = SAMPLE_TEXTURE2D(_Tex, sampler_Tex, p.xz + _UvOffset.xy);
        float4 tz = SAMPLE_TEXTURE2D(_Tex, sampler_Tex, float2(p.x, -p.y) + _UvOffset.xy);
        float4 t = tx * w.x + ty * w.y + tz * w.z;
        // a cut-out texel (a card's gap) takes the texture's mean, so the surface stays whole
        float3 texel = lerp(_SkinMean.rgb / max(_MaterialColour.rgb, .03), t.rgb, saturate(t.a * 2.0));
        bright = saturate(dot(texel, float3(.299, .587, .114)) * 1.6 + .25);
        return texel;
    }

    float4 HeroFrag(HeroVaryings i, bool front : SV_IsFrontFace) : SV_Target
    {
        RoomSceneryClip(i.clip);
        FloraNearDitherClip(i.colour.a, i.clip);
        float depth = -TransformWorldToView(i.world).z;
        float3 n = normalize(front ? i.normal : -i.normal);
        float3 eye = normalize(i.world - GetCameraPositionWS());
        float3 L = normalize(_FoliageLight.xyz + float3(0, 1e-4, 0));
        float bright;
        float3 texel = HeroTexel(i.world, n, bright);
        float3 lumW = float3(.299, .587, .114);
        float thin = i.colour.r, open = i.colour.g;

        float rise = smoothstep(.1, 1.0, thin);
        float softFacing = saturate(dot(n, L) * .3 + .7);
        float shadeK = lerp(.8, 1.0, open) * softFacing;

        // the room's own lit material on the piece (its grain, its light), as the room's surfaces draw it
        float3 room = texel * _MaterialColour.rgb * (1 + _Emissiveness.rgb) * _SkinLight.rgb * _Tint * shadeK;
        float3 roomLit = saturate(Curve(room * _ffx_colour_scale));
        float3 roomSeen = saturate(Curve(Fog(room * FfxuMapShadow(room, i.world, n), depth) * _ffx_colour_scale));

        // the room's sky in the seen colour (as the B548 lake takes it), the fog over it, and the light where the piece
        // hangs (each added light follows it, so a piece in a dark hollow glows as little as its rock)
        float3 fogSeen = saturate(Curve(_ffx_fog_colour * _ffx_colour_scale));
        float3 sky = lerp(float3(.82, .87, .98), fogSeen, .3);
        float fogT = saturate((depth - _ffx_fog.x) / max(_ffx_fog.y - _ffx_fog.x, .01));
        float fogK = min(pow(fogT, max(_ffx_fog.z, .001)), _ffx_fog.w) * _FogEffect;
        float vis = 1 - fogK;
        float here = saturate(dot(_SkinLight.rgb, lumW) * _Tint * 2.4) * saturate(_FoliageLight.w + .35);

        // ice takes its colour from its depth, as the B548 crystals take theirs: the room's own ice hue (its lit colour
        // at unit brightness, so the piece keeps the room's blue and grain), more saturated in the thick core, at the
        // level of the room's sky rather than its rock (the rock is far darker than ice): about two thirds of the sky's
        // brightness in the core, rising to the sky's where the ice thins, and paling toward the sky's own colour there
        // (_Core 0: no deeper, more saturated core). The hue is mostly the texture's mean colour lit by the room, which
        // is steady; a texel adds a little of its own, and a dark texel (whose colour is mostly noise) almost none.
        float roomLum = max(dot(roomLit, lumW), .02);
        float3 meanLit = saturate(Curve(_SkinMean.rgb * (1 + _Emissiveness.rgb) * _SkinLight.rgb * _Tint
            * _ffx_colour_scale));
        float3 meanHue = meanLit / max(dot(meanLit, lumW), .02);
        float3 hueN = lerp(meanHue, roomLit / roomLum, .3 * saturate(roomLum / .08));
        float meanLum = max(dot(_SkinMean.rgb / max(_MaterialColour.rgb, .03), lumW), .03);
        float grain = _Textured > .5 ? clamp(dot(texel, lumW) / meanLum, .7, 1.3) : 1;
        float skyLum = dot(sky, lumW);
        float core = saturate(_Core) * (1 - rise);
        float3 hueC = max(lerp(1, hueN, 1 + .3 * core), 0);
        float level = skyLum * lerp(lerp(.8, .68, saturate(_Core)), .98, rise);
        float3 ice = lerp(hueC * level, sky * .9, rise * .35);
        ice *= lerp(1, grain, .45) * shadeK * lerp(.62, 1.0, here);
        ice *= FfxuMapShadow((ice + .04) / 2.1, i.world, n);
        ice = lerp(saturate(ice), fogSeen, fogK);
        float3 c = lerp(roomSeen, ice, saturate(_Ice));

        // the room's sky light on the ice: each term pulls the colour toward the sky's and never past it, fades with
        // the room's fog, and follows the light where the piece hangs
        // |dot| of two unit vectors can round past 1, and pow of a negative is NaN (review B404)
        float edge = pow(saturate(1 - abs(dot(n, eye))), 2.4);   // the eye grazing a rod's or a sheet's thin edge
        float3 H = normalize(L - eye);
        float gloss = pow(saturate(dot(n, H)), 36.0);              // the lit side's gloss: a streak down each rod
        float lit = saturate(dot(n, L));                           // the lit side, broad
        float back = pow(saturate(dot(eye, L)), 2.0);              // looking toward the room's light, through the ice
        float rimK = edge * (.4 + .6 * thin) * open * _Rim;
        float throughK = thin * thin * (.3 + .7 * back) * _Glint;
        float glossK = (gloss * .9 + lit * lit * .22) * (.5 + .5 * thin) * _Glint;
        float k = saturate((rimK * .6 + throughK * .35 + glossK) * here * bright) * vis;
        c += (sky - c) * k;
        // the thin tips pale toward the sky's colour
        c = lerp(c, sky, saturate(smoothstep(.72, 1.0, thin) * _Pale * .55 * here) * vis);
        return saturate(float4(OutputColour(c), 1));
    }

    float4 HeroDepthFrag(HeroVaryings i) : SV_Target
    {
        RoomSceneryClip(i.clip);
        FloraNearDitherClip(i.colour.a, i.clip);
        return 0;
    }
    float4 HeroDepthNormalsFrag(HeroVaryings i, bool front : SV_IsFrontFace) : SV_Target
    {
        RoomSceneryClip(i.clip);
        FloraNearDitherClip(i.colour.a, i.clip);
        return FfxuEncodeDepthNormal(i.world, normalize(front ? i.normal : -i.normal));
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
            #pragma vertex HeroVert
            #pragma fragment HeroFrag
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
            #pragma vertex HeroVert
            #pragma fragment HeroDepthFrag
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
            #pragma vertex HeroVert
            #pragma fragment HeroDepthNormalsFrag
            #pragma target 4.5
            #pragma multi_compile_fragment _ _GBUFFER_NORMALS_OCT
            ENDHLSL
        }
    }
}
