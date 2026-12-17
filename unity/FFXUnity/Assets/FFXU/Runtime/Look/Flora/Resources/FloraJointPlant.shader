// FFXU (lane R12, kilika-woods): GPU-instanced small grass tufts, moss cushions and tiny ferns sprouting from
// paving stone joints and overgrown path edges. Follows room lighting, area wind (still in woods), R7 shadows & fog.
Shader "Hidden/FFXU/Look/FloraJointPlant"
{
    Properties
    {
        _Tex("Path texture", 2D) = "white" {}
        _FloraAtlas("Botanical atlas", 2D) = "white" {}
        _MaterialColour("Path colour", Vector) = (1,1,1,1)
        _FogEffect("Fog", Float) = 1
        _MaxDistance("Fade distance", Float) = 240
        [Toggle] _AlphaToMask("Alpha to coverage", Float) = 0
    }
    HLSLINCLUDE
    #include "Assets/FFXU/Runtime/Shaders/ClassicSurface.hlsl"
    #include "Assets/FFXU/Runtime/Look/Foliage/Foliage.hlsl"

    TEXTURE2D(_FloraAtlas); SAMPLER(sampler_FloraAtlas);
    struct JointPlantItem { float3 position; float seed; float2 uv; float scale; float kind; float4 colour; };
    StructuredBuffer<JointPlantItem> _FloraJointItems;
    int _InstanceBase;
    float _MaxDistance;

    struct JointAttributes { float3 p : POSITION; float3 n : NORMAL; float2 uv : TEXCOORD0; float4 c : COLOR; };
    struct JointVaryings { float4 clip : SV_POSITION; float3 world : TEXCOORD0; float2 uv : TEXCOORD1; float4 colour : TEXCOORD2; float nearKeep : TEXCOORD3; };

    JointVaryings JointVert(JointAttributes i, uint svInstanceID : SV_InstanceID)
    {
        JointVaryings o;
        JointPlantItem b = _FloraJointItems[_InstanceBase + (int)svInstanceID];
        float h1 = FoliageHash2(b.seed, 5.0);
        float h2 = FoliageHash2(b.seed, 7.0);

        float far = length(b.position - GetCameraPositionWS());
        float fade = saturate((_MaxDistance - far) / (.28 * _MaxDistance));
        fade *= fade * (3.0 - 2.0 * fade);
        // Lane B531: no shrink near the camera; only a near-plane dither (placement keeps the path clear).
        float nearKeep = FloraNearKeep(b.position, 1.2 * b.scale);
        float alive = step(FoliageUnderwater(b.position), .5);
        float sc = b.scale * fade * alive;

        float ang = FoliageHash2(b.seed, 1.0) * 6.2831853;
        float ca = cos(ang), sa = sin(ang);
        float3 lp = float3(i.p.x * ca - i.p.z * sa, i.p.y, i.p.x * sa + i.p.z * ca) * sc;
        float3 ln = float3(i.n.x * ca - i.n.z * sa, i.n.y, i.n.x * sa + i.n.z * ca);
        float3 world = b.position + lp;

        float weight = i.c.r;
        float amp = b.kind < .5 ? (sc * .32) : (b.kind < 1.5 ? (sc * .05) : (sc * .42));
        world += FoliageWindOffsetEx(world, weight * weight, b.seed, amp, .12);

        // Inherit the path's painted room lighting (vc * _MaterialColour) and match game mossy-edge reflectance before Curve()
        float4 g = SAMPLE_TEXTURE2D_LOD(_Tex, sampler_Tex, b.uv, 1);
        float3 lit = b.colour.rgb * _MaterialColour.rgb * (1.0 + _Emissiveness.rgb);
        float gShade = clamp(dot(g.rgb, float3(.299, .587, .114)) * 2.1 + .38, .65, 1.25);
        float3 tuftCol = lerp(float3(.22, .38, .12), float3(.33, .46, .16), h1);
        float3 mossCol = lerp(float3(.16, .30, .10), float3(.25, .38, .13), h2);
        float3 fernCol = lerp(float3(.20, .39, .14), float3(.31, .47, .17), h1);
        float3 plantBase = b.kind < .5 ? tuftCol : (b.kind < 1.5 ? mossCol : fernCol);
        float3 rgb = lerp(plantBase * gShade, g.rgb * float3(.82, 1.14, .72), .34) * lit * i.c.g;
        rgb = FoliageShade(rgb, world, normalize(ln), weight, b.seed, 2, .45, .55);

        o.world = world;
        o.nearKeep = nearKeep;
        o.uv = i.uv;
        o.colour = float4(rgb, i.c.b); // a = 1 for atlas alpha-cut (moss/fern), 0 for solid tuft blades
        o.clip = TransformWorldToHClip(world);
        if (sc <= .001) o.clip = float4(2, 2, 2, 1);
        return o;
    }

    float4 JointFrag(JointVaryings i) : SV_Target
    {
        RoomSceneryClip(i.clip);
        FloraNearDitherClip(i.nearKeep, i.clip);
        float3 c = i.colour.rgb;
        if (i.colour.a > .5)
        {
            float4 t = SAMPLE_TEXTURE2D(_FloraAtlas, sampler_FloraAtlas, i.uv);
            clip(t.a - .42);
            c *= t.rgb * 1.12;
        }
        float depth = -TransformWorldToView(i.world).z;
        c *= FfxuMapShadow(c, i.world, float3(0, 1, 0));
        c = Fog(c, depth);
        c = Curve(c * _ffx_colour_scale);
        return saturate(float4(OutputColour(c), 1));
    }

    float4 JointDepthFrag(JointVaryings i) : SV_Target
    {
        RoomSceneryClip(i.clip);
        FloraNearDitherClip(i.nearKeep, i.clip);
        if (i.colour.a > .5)
        {
            float4 t = SAMPLE_TEXTURE2D(_FloraAtlas, sampler_FloraAtlas, i.uv);
            clip(t.a - .42);
        }
        return 0;
    }
    float4 JointDepthNormalsFrag(JointVaryings i) : SV_Target
    {
        RoomSceneryClip(i.clip);
        FloraNearDitherClip(i.nearKeep, i.clip);
        if (i.colour.a > .5)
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
            #pragma vertex JointVert
            #pragma fragment JointFrag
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
            #pragma vertex JointVert
            #pragma fragment JointDepthFrag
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
            #pragma vertex JointVert
            #pragma fragment JointDepthNormalsFrag
            #pragma target 4.5
            #pragma multi_compile_fragment _ _GBUFFER_NORMALS_OCT
            ENDHLSL
        }
    }
}
