// FFXU (lanes B550, B561): a large authored piece (a frozen fall, a pressure ridge of lake ice, a crystal growth round a
// root), drawn in the FloraCrystal family. The piece wears one of the room's own textures (the draw's _Tex, the source
// material's colour, UV scroll and emissiveness), mapped in world space over three axes at the room's own texel density
// (the C# side measures it), and is drawn the way the room draws that material: texel x colour x the light the room
// bakes into that material's own surfaces, the room's shadow, its fog and its colour curve. So the piece keeps the
// room's palette, its painted strokes at full contrast and its value range (lane B561: the B550 rule painted a flat,
// sky-level ice colour and squeezed the texture to +-13%, which read pale, grey and smooth beside the room's art).
// Ice (_Ice 1) is the same material lit as the room lights its ice: brighter than its rock (about 1.5x the material's
// light in the thick body, 2.1x where it thins; with _Core, off by default, the thick core deeper and more saturated),
// its hue taken from the lit colour before the curve (never from a clamped one), and the light through it the texture's own brightest colour,
// added before the curve as the crystals add theirs, so a thin edge, a tip and the gloss clip to the room's cyan-white:
// a rim where the eye grazes a thin edge, light through thin ice (most when looking toward the room's light), a gloss on
// the lit side and pale tips. Each follows the light where the piece hangs and fades with the room's fog. _Ice 0 draws
// the room's own lit material and nothing else. Pass the room's light and colours only: no fixed tint.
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
        _Rim("Light on thin edges", Float) = 1
        _Glint("Light through the ice and gloss", Float) = 1
        _Pale("Pale tips", Float) = 1
        _Core("Deep core", Float) = 0
        _Ice("Ice share (0 the room's own lit material)", Float) = 1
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
        float iceK = saturate(_Ice);

        // the room's light on the piece as its material's own surfaces take it, a little darker in the crowded hollows
        // and on the side turned from the room's light (the baked light the room's own surfaces carry varies as much)
        float facing = saturate(dot(n, L) * .5 + .5);
        float3 light = _SkinLight.rgb * _Tint * lerp(.62, 1.0, open) * lerp(.80, 1.16, facing);
        // the room's own material, unclamped (texel x colour x emissiveness x light, as ClassicSurface draws it)
        float3 c = texel * _MaterialColour.rgb * (1 + _Emissiveness.rgb) * light;

        // Ice: the same material lit as the room lights its ice. A uniform branch: an _Ice 0 piece (a rock or wall
        // piece) draws the room's own surface path above and computes nothing here (review B550 (b)).
        [branch] if (iceK > 0)
        {
            float rise = smoothstep(.1, 1.0, thin);
            float core = saturate(_Core) * (1 - rise);
            // brighter than its rock, most where it thins; with _Core the thick core deeper and more saturated (off by
            // default: at equal value the room's own ice is no more saturated than the lit texel, B561 measured). The hue
            // is the lit colour's own, before the curve: a bright skin keeps its colour (review B550 (a): a hue read from
            // the clamped seen colour went grey)
            c *= lerp(1, lerp(1.5, 2.1, rise) * lerp(1, .82, core), iceK);
            c = max(lerp(dot(c, lumW).xxx, c, 1 + .45 * core * iceK), 0);

            // light through the ice: the texture's brightest colour, following the light where the piece hangs, added
            // before the curve as the crystals add theirs, so it clips to the room's cyan-white on a thin edge
            // |dot| of two unit vectors can round past 1, and pow of a negative is NaN (review B404)
            float3 here = saturate(_SkinLight.rgb * _Tint) * saturate(_FoliageLight.w + .35);
            float rim = pow(saturate(1 - abs(dot(n, eye))), 2.5) * open;
            float toLight = saturate(dot(eye, L));
            float back = pow(toLight, 3.0) * 1.2 + pow(saturate(dot(eye, L) * .55 + .45), 2.0) * .35;
            float gloss = pow(saturate(dot(reflect(eye, n), L)), 24.0);
            float through = rim * (.25 + .35 * thin) * _Rim
                + (back * (.18 + .3 * thin) * thin + gloss * .55 * (.5 + .5 * thin)) * _Glint
                + smoothstep(.72, 1.0, thin) * .3 * _Pale
                + i.colour.b * .45;
            c += _SkinGlow.rgb * here * through * bright * iceK;
        }

        c *= FfxuMapShadow(c, i.world, n);
        c = Fog(c, depth);
        c = Curve(c * _ffx_colour_scale);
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
