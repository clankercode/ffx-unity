// FFXU (lane B550, macalania-hero-meshes): a large authored piece (a frozen fall, a pressure ridge of lake ice, a crystal
// growth round a root), drawn in the FloraCrystal family. The piece wears one of the room's own textures (the draw's _Tex,
// the source material's colour, UV scroll and emissiveness), mapped in world space over three axes so a mesh of our own
// takes the room's grain at the room's scale, lit by the light the room bakes into that material's own surfaces. Ice takes
// its colour from its depth: the thick core is the texture's hue made deeper, the thin edges and the drip tips hold a
// little light, and a soft rim of light runs where the eye looks through the thinnest ice (the texture's brightest colour,
// as the room's own ice shows it). No added glow beyond the room's: brightness comes from the room's light, never emission.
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
        _Rim("Light through thin ice", Float) = 1
        _FogEffect("Fog", Float) = 1
    }
    HLSLINCLUDE
    #include "Assets/FFXU/Runtime/Shaders/ClassicSurface.hlsl"
    #include "Assets/FFXU/Runtime/Look/Foliage/Foliage.hlsl"

    float4x4 _HeroToWorld;
    float4 _SkinMean, _SkinGlow, _SkinLight;
    float _Textured, _TexScale, _Tint, _Rim;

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

        // the room's light as the material's own surfaces take it, a little darker where the piece closes in on itself,
        // and only a slight turn to the room's light: the room bakes its light almost flat (a rock lip's underside is as
        // light as its face), so a piece's underside darker than the rock round it reads as a hole, not as ice
        float softFacing = saturate(dot(n, L) * .1 + .9);
        float3 light = _SkinLight.rgb * _Tint * lerp(.72, 1.0, open) * softFacing;
        // ice colour from its depth: the thick core a deeper, more saturated hue of the texture, the thin parts its own
        float3 deep = max(lerp(dot(texel, lumW).xxx, texel, 1.6), 0) * .78;
        float3 body = lerp(deep, texel, saturate(thin * 1.2));
        float3 c = body * _MaterialColour.rgb * (1 + _Emissiveness.rgb) * light;

        // light through the ice: a rim where the eye looks through the thinnest edge, a soft sheen where a face turns the
        // room's light to the eye, and the thin drips holding a little of it; all in the texture's brightest colour and
        // never brighter than the light where the piece stands
        float3 glowHue = max(lerp(dot(_SkinGlow.rgb, lumW).xxx, _SkinGlow.rgb, 1.3), 0);
        float3 here = saturate(_SkinLight.rgb * _Tint * 1.6);
        float level = saturate(_FoliageLight.w + .35);
        float rim = pow(saturate(1 - abs(dot(n, eye))), 2.2);
        float sheen = pow(saturate(dot(reflect(eye, n), L)), 18.0) * .3;
        float held = thin * thin * .22 + i.colour.b * .3;
        c += glowHue * here * level * _Rim * (rim * (.35 + .45 * thin) * open + sheen + held) * bright;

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
