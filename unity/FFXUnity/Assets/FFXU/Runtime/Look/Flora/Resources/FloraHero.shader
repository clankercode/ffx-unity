// FFXU (lane B550, macalania-hero-meshes): a large authored piece (a frozen fall, a pressure ridge of lake ice, a crystal
// growth round a root), drawn in the FloraCrystal family. The piece wears one of the room's own textures (the draw's _Tex,
// the source material's colour, UV scroll and emissiveness), mapped in world space over three axes so a mesh of our own
// takes the room's grain at the room's scale, lit by the light the room bakes into that material's own surfaces.
// Ice takes the B548 crystals' palette: the thick core the texture's hue made deeper and more saturated, rising to the
// texture's brightest colour where the ice thins. Over that, in the seen colour (as the lake adds its sky), the room's sky
// light: a bright rim where the eye grazes a thin edge, light through the thin ice (most when looking toward the room's
// light), a gloss on the lit side, and a pale tip. Each pulls toward the sky's colour and never past it; all fade with the
// room's fog and follow the light where the piece hangs. Pass the room's light and colours only: no fixed tint.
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
        _FogEffect("Fog", Float) = 1
    }
    HLSLINCLUDE
    #include "Assets/FFXU/Runtime/Shaders/ClassicSurface.hlsl"
    #include "Assets/FFXU/Runtime/Look/Foliage/Foliage.hlsl"

    float4x4 _HeroToWorld;
    float4 _SkinMean, _SkinGlow, _SkinLight;
    float _Textured, _TexScale, _Tint, _Rim, _Glint, _Pale, _Core;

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

        // the body, as the B548 crystals colour theirs: the texture's hue made deeper and more saturated in the thick
        // core, rising to the texture's brightest colour where the ice thins (_Core 0: no deeper core)
        float3 hue = texel * _MaterialColour.rgb * (1 + _Emissiveness.rgb);
        float3 glowHue = max(lerp(dot(_SkinGlow.rgb, lumW).xxx, _SkinGlow.rgb, 1.6), 0);
        float3 tipColour = lerp(hue, max(glowHue, hue), .6);
        float3 deep = max(lerp(dot(hue, lumW).xxx, hue, 2.0), 0) * .5;
        float rise = smoothstep(.1, 1.0, thin);
        float3 body = lerp(lerp(tipColour, deep, saturate(_Core)), tipColour, rise);
        // lit by the room's light as the material's own surfaces take it, a little less where the piece closes in on
        // itself, and only a soft turn to the room's light (the room bakes its light almost flat)
        float softFacing = saturate(dot(n, L) * .3 + .7);
        float3 c = body * _SkinLight.rgb * _Tint * lerp(.8, 1.0, open) * softFacing;
        c *= FfxuMapShadow(c, i.world, n);
        c = Fog(c, depth);
        c = saturate(Curve(c * _ffx_colour_scale));

        // the room's sky light on the ice, in the seen colour (as the B548 lake adds its sky): each term pulls the colour
        // toward the sky's and never past it, fades with the room's fog, and follows the light where the piece hangs
        float3 sky = lerp(float3(.82, .87, .98), saturate(Curve(_ffx_fog_colour * _ffx_colour_scale)), .3);
        float fogT = saturate((depth - _ffx_fog.x) / max(_ffx_fog.y - _ffx_fog.x, .01));
        float vis = 1 - min(pow(fogT, max(_ffx_fog.z, .001)), _ffx_fog.w) * _FogEffect;
        float here = saturate(dot(_SkinLight.rgb, lumW) * _Tint * 2.4) * saturate(_FoliageLight.w + .35);
        // |dot| of two unit vectors can round past 1, and pow of a negative is NaN (review B404)
        float edge = pow(saturate(1 - abs(dot(n, eye))), 2.4);   // the eye grazing a rod's or a sheet's thin edge
        float3 H = normalize(L - eye);
        float gloss = pow(saturate(dot(n, H)), 36.0);              // the lit side's gloss
        float back = pow(saturate(dot(eye, L)), 2.0);              // looking toward the room's light, through the ice
        float rimK = edge * (.4 + .6 * thin) * open * _Rim;
        float throughK = thin * thin * (.3 + .7 * back) * _Glint;
        float glossK = gloss * (.5 + .5 * thin) * _Glint;
        float k = saturate((rimK * .6 + throughK * .35 + glossK * .9) * here * bright) * vis;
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
