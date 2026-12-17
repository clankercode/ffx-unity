// FFXU (lane R9, flora): alpha-cut volumetric 3D bush & fern clusters anchored around ground-level game plants.
// Uses FloraTextures.Atlas for crisp organic leaf/frond silhouettes, darker inner core AO, and plant-size wind sway.
Shader "Hidden/FFXU/Look/FloraBush"
{
    Properties
    {
        _FloraAtlas("Botanical atlas", 2D) = "white" {}
        _MaxDistance("Fade distance", Float) = 420
        [Toggle] _AlphaToMask("Alpha to coverage", Float) = 0
    }
    HLSLINCLUDE
    #include "Assets/FFXU/Runtime/Shaders/ClassicSurface.hlsl"
    #include "Assets/FFXU/Runtime/Look/Foliage/Foliage.hlsl"

    TEXTURE2D(_FloraAtlas); SAMPLER(sampler_FloraAtlas);
    struct FloraBushAnchor { float3 position; float seed; float3 scale; float kind; float4 colour; };
    StructuredBuffer<FloraBushAnchor> _FloraBushes;
    int _InstanceBase;
    float _MaxDistance;

    struct BushAttributes { float3 p : POSITION; float3 n : NORMAL; float2 uv : TEXCOORD0; float4 c : COLOR; };
    struct BushVaryings { float4 clip : SV_POSITION; float3 world : TEXCOORD0; float2 uv : TEXCOORD1; float3 colour : TEXCOORD2; float nearKeep : TEXCOORD3; };

    BushVaryings BushVert(BushAttributes i, uint svInstanceID : SV_InstanceID)
    {
        BushVaryings o;
        FloraBushAnchor b = _FloraBushes[_InstanceBase + (int)svInstanceID];
        float far = length(b.position - GetCameraPositionWS());
        float fade = saturate((_MaxDistance - far) / (.25 * _MaxDistance));
        fade *= fade * (3.0 - 2.0 * fade);
        // Lane B531: no shrink near the camera; only a near-plane dither (placement keeps the path clear).
        float nearKeep = FloraNearKeep(b.position, b.scale.y);

        float ang = FoliageHash2(b.seed, 1.0) * 6.2831853;
        float ca = cos(ang), sa = sin(ang);
        float3 scaled = float3(i.p.x * b.scale.x, i.p.y * b.scale.y, i.p.z * b.scale.x) * fade;
        float3 lp = float3(scaled.x * ca - scaled.z * sa, scaled.y, scaled.x * sa + scaled.z * ca);
        float3 ln = float3(i.n.x * ca - i.n.z * sa, i.n.y, i.n.x * sa + i.n.z * ca);
        float3 world = b.position + lp;

        bool isGrass = b.kind >= 1.5;
        float weight = pow(saturate(i.c.r), 1.4);
        float amp = isGrass ? clamp(b.scale.y * .16, .35, 1.65) : clamp(b.scale.y * .09, .3, 1.35);
        world += FoliageWindOffsetEx(world, weight, b.seed, amp, b.scale.z);

        float3 n = normalize(ln);
        float sunWrap = saturate(dot(n, _FoliageLight.xyz) * .45 + .65);
        float3 grassTint = isGrass ? lerp(float3(.86, 1.02, .72), float3(1.06, 1.04, .70), weight) : float3(1, 1, 1);
        float3 rgb = b.colour.rgb * grassTint * i.c.g * lerp(.76, 1.16, sunWrap);
        rgb = FoliageShade(rgb, world, n, weight, b.seed, 1, .58, .72);

        o.world = world;
        o.nearKeep = nearKeep;
        o.uv = isGrass ? float2(-1, 0) : i.uv;
        o.colour = rgb;
        o.clip = TransformWorldToHClip(world);
        if (fade <= 0) o.clip = float4(2, 2, 2, 1);
        return o;
    }

    float4 BushFrag(BushVaryings i) : SV_Target
    {
        RoomSceneryClip(i.clip);
        FloraNearDitherClip(i.nearKeep, i.clip);
        float3 atlasCol = float3(1, 1, 1);
        if (i.uv.x >= 0)
        {
            float4 t = SAMPLE_TEXTURE2D(_FloraAtlas, sampler_FloraAtlas, i.uv);
            clip(t.a - .42);
            atlasCol = t.rgb * 1.35;
        }
        float depth = -TransformWorldToView(i.world).z;
        // tint the procedural botanical leaf/vein shading by the anchor plant's own lighting & colour
        float3 c = i.colour * atlasCol;
        c *= FfxuMapShadow(c, i.world, float3(0, 1, 0));
        c = Fog(c, depth);
        c = Curve(c * _ffx_colour_scale);
        return saturate(float4(OutputColour(c), 1));
    }

    float4 BushDepthFrag(BushVaryings i) : SV_Target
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
    float4 BushDepthNormalsFrag(BushVaryings i) : SV_Target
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
            AlphaToMask [_AlphaToMask]
            HLSLPROGRAM
            #pragma vertex BushVert
            #pragma fragment BushFrag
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
            AlphaToMask [_AlphaToMask]
            HLSLPROGRAM
            #pragma vertex BushVert
            #pragma fragment BushDepthFrag
            #pragma target 4.5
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
            #pragma vertex BushVert
            #pragma fragment BushDepthNormalsFrag
            #pragma target 4.5
            #pragma multi_compile_fragment _ _GBUFFER_NORMALS_OCT
            ENDHLSL
        }
    }
}
