// FFXU (lane R9, flora): swaying sea grass meadows, tall billowing kelp ribbons, lacy alpha-cut branching corals,
// and drifting underwater plant matter. Driven by the game clock's underwater current and classic underwater fog/curve.
Shader "Hidden/FFXU/Look/FloraUnderwater"
{
    Properties
    {
        _FloraAtlas("Botanical atlas", 2D) = "white" {}
        _MaxDistance("Fade distance", Float) = 460
    }
    HLSLINCLUDE
    #include "Assets/FFXU/Runtime/Shaders/ClassicSurface.hlsl"
    #include "Assets/FFXU/Runtime/Look/Foliage/Foliage.hlsl"

    TEXTURE2D(_FloraAtlas); SAMPLER(sampler_FloraAtlas);
    struct FloraSeaItem { float3 position; float seed; float3 scale; float kind; float4 colour; };
    StructuredBuffer<FloraSeaItem> _FloraSea;
    int _InstanceBase;
    float _MaxDistance;

    struct SeaAttributes { float3 p : POSITION; float3 n : NORMAL; float2 uv : TEXCOORD0; float4 c : COLOR; };
    struct SeaVaryings { float4 clip : SV_POSITION; float3 world : TEXCOORD0; float4 uvKind : TEXCOORD1; float3 colour : TEXCOORD2; float nearKeep : TEXCOORD3; };

    SeaVaryings SeaVert(SeaAttributes i, uint svInstanceID : SV_InstanceID)
    {
        SeaVaryings o;
        FloraSeaItem b = _FloraSea[_InstanceBase + (int)svInstanceID];
        float t = _FoliageWind.w;
        float bladeId = floor(i.c.b * 4.0 + .5);
        float bladeSeed = b.kind < 1.5 ? FoliageHash2(b.seed, 3.0 + bladeId * 7.0) : b.seed;
        float h1 = FoliageHash2(bladeSeed, 5.0);
        float h2 = FoliageHash2(b.seed, 7.0);

        float far = length(b.position - GetCameraPositionWS());
        float maxD = b.kind > 2.5 ? min(_MaxDistance, 220.0) : _MaxDistance;
        float fade = saturate((maxD - far) / (.28 * maxD));
        fade *= fade * (3.0 - 2.0 * fade);
        // Lane B531: no shrink near the camera (motes and kelp keep their size too); a piece only dithers out when
        // it would cross the drawing camera's near plane, for any camera that goes anywhere. Placement keeps the
        // room's own camera paths clear.
        float nearKeep = FloraNearKeep(b.position, b.scale.y);

        float ang = FoliageHash2(b.seed, 1.0) * 6.2831853 + (b.kind > 2.5 ? t * (280 * FOLIAGE_W) : 0);
        float ca = cos(ang), sa = sin(ang);
        float bladeH = b.kind < .5 ? lerp(.84, 1.16, FoliageHash2(bladeSeed, 9.0)) : 1.0;
        float3 scaled = float3(i.p.x * b.scale.x, i.p.y * b.scale.y * bladeH, i.p.z * b.scale.x) * fade;
        float3 lp = float3(scaled.x * ca - scaled.z * sa, scaled.y, scaled.x * sa + scaled.z * ca);
        float3 ln = float3(i.n.x * ca - i.n.z * sa, i.n.y, i.n.x * sa + i.n.z * ca);
        float3 world = b.position + lp;

        float weight = i.c.r;
        if (b.kind < .5) // sea grass: fluid S-wave sway in the current
        {
            float amp = clamp(b.scale.y * .26, .6, 2.4);
            float3 sway = FoliageCurrentOffset(world, pow(weight, 1.35), bladeSeed, amp);
            float wPhase = FoliageHash2(bladeSeed, 13.0) * 6.2831853;
            float wAng = FoliageHash2(bladeSeed, 19.0) * 6.2831853;
            float wave = sin(t * (380 * FOLIAGE_W) + wPhase - weight * 3.2) * weight * b.scale.y * .07;
            world += sway + float3(cos(wAng) * wave, 0, sin(wAng) * wave);
        }
        else if (b.kind < 1.5) // tall kelp ribbon: slow broad billow + undulating ribbon wave
        {
            float amp = clamp(b.scale.y * .22, 1.2, 4.2);
            float3 sway = FoliageCurrentOffset(world, pow(weight, 1.25), bladeSeed, amp);
            float uPhase = FoliageHash2(bladeSeed, 13.0) * 6.2831853;
            float uAng = FoliageHash2(bladeSeed, 19.0) * 6.2831853;
            float undulate = sin(t * (260 * FOLIAGE_W) + uPhase - weight * 4.5) * weight * b.scale.y * .09;
            world += sway + float3(cos(uAng) * undulate, 0, sin(uAng) * undulate);
        }
        else if (b.kind < 2.5) // lacy branching coral: stiff base, gentle tip flex
        {
            world += FoliageCurrentOffset(world, weight * weight, b.seed, .20);
        }
        else // drifting underwater plant matter
        {
            float ph = FoliageHash2(b.seed, 13.0) * 6.2831853;
            float3 drift = float3(
                sin(t * (112 * FOLIAGE_W) + ph) * 8.0 + sin(t * (288 * FOLIAGE_W) + ph * 1.7) * 2.5,
                sin(t * (144 * FOLIAGE_W) + ph * 1.3 + .7) * 3.5,
                cos(t * (96 * FOLIAGE_W) + ph * 1.1) * 7.5
            );
            world += drift;
            // lane B110: b.scale.z holds headroom from b.position.y to the local water surface above this spot
            world.y = min(world.y, b.position.y + max(0.0, b.scale.z - 3.5));
        }

        // natural underwater palette blended with seabed lighting
        float3 palette;
        if (b.kind < .5)
            palette = lerp(float3(.14, .40, .22), float3(.24, .54, .34), h1);
        else if (b.kind < 1.5)
            palette = lerp(float3(.18, .36, .16), float3(.34, .46, .20), h1);
        else if (b.kind < 2.5) // muted natural coral hues so they blend into underwater ambiance
        {
            if (h1 < .40) palette = lerp(float3(.60, .24, .30), float3(.68, .34, .28), h2);
            else if (h1 < .72) palette = lerp(float3(.52, .26, .48), float3(.42, .32, .58), h2);
            else palette = lerp(float3(.56, .44, .22), float3(.22, .50, .48), h2);
        }
        else
            palette = lerp(float3(.34, .52, .44), float3(.52, .62, .48), h1);

        float3 rgb = palette * b.colour.rgb * i.c.g;
        if (b.kind < 2.5)
            rgb = FoliageShade(rgb, world, normalize(ln), weight, bladeSeed, 5, .52, .58);
        else
            rgb *= 1.05;

        o.world = world;
        o.nearKeep = nearKeep;
        o.uvKind = float4(i.uv.x, i.uv.y, b.kind, bladeSeed);
        o.colour = rgb;
        o.clip = TransformWorldToHClip(world);
        if (fade <= 0) o.clip = float4(2, 2, 2, 1);
        return o;
    }

    float4 SeaFrag(SeaVaryings i) : SV_Target
    {
        RoomSceneryClip(i.clip);
        FloraNearDitherClip(i.nearKeep, i.clip);
        float3 col = i.colour;
        // coral (kind ~ 2): alpha-cut lacy branching coral texture from Quadrant 3
        if (i.uvKind.z > 1.5 && i.uvKind.z < 2.5)
        {
            float4 t = SAMPLE_TEXTURE2D(_FloraAtlas, sampler_FloraAtlas, i.uvKind.xy);
            clip(t.a - .40);
            col *= t.rgb * 1.15;
        }
        else if (i.uvKind.z < 1.5)
        {
            // lane B394: subtle blade-local longitudinal midrib and vein ribs in UV space (never world space)
            float u = i.uvKind.x;
            float v = i.uvKind.y;
            float midrib = exp(-pow((u - .5) * 4.2, 2.0)) * .07;
            float ridgeFreq = lerp(4.5, 8.5, FoliageHash2(i.uvKind.w, 61.0));
            float ridgePhase = FoliageHash2(i.uvKind.w, 67.0) * 6.2831853;
            float veins = sin((u - .5) * ridgeFreq * 3.14159265 + ridgePhase) * .035 * (1.0 - v * .35);
            col *= (.96 + midrib + veins);
        }
        float depth = -TransformWorldToView(i.world).z;
        // lane B401: takes the room's real-time shadow like every other plant kind (up, as the sea floor under it)
        col *= FfxuMapShadow(col, i.world, float3(0, 1, 0));
        float3 c = Fog(col, depth);
        c = Curve(c * _ffx_colour_scale);
        return saturate(float4(OutputColour(c), 1));
    }

    float4 SeaDepthFrag(SeaVaryings i) : SV_Target
    {
        RoomSceneryClip(i.clip);
        FloraNearDitherClip(i.nearKeep, i.clip);
        if (i.uvKind.z > 1.5 && i.uvKind.z < 2.5)
        {
            float4 t = SAMPLE_TEXTURE2D(_FloraAtlas, sampler_FloraAtlas, i.uvKind.xy);
            clip(t.a - .40);
        }
        return 0;
    }
    float4 SeaDepthNormalsFrag(SeaVaryings i) : SV_Target
    {
        RoomSceneryClip(i.clip);
        FloraNearDitherClip(i.nearKeep, i.clip);
        if (i.uvKind.z > 1.5 && i.uvKind.z < 2.5)
        {
            float4 t = SAMPLE_TEXTURE2D(_FloraAtlas, sampler_FloraAtlas, i.uvKind.xy);
            clip(t.a - .40);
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
            HLSLPROGRAM
            #pragma vertex SeaVert
            #pragma fragment SeaFrag
            #pragma target 4.5
            #pragma multi_compile_fragment _ FFXU_SHADOWS // lane B401: real-time shadows (Remastered)
            ENDHLSL
        }
        Pass
        {
            Tags { "LightMode"="DepthOnly" }
            Cull Off
            ZWrite On
            ColorMask 0
            HLSLPROGRAM
            #pragma vertex SeaVert
            #pragma fragment SeaDepthFrag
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
            #pragma vertex SeaVert
            #pragma fragment SeaDepthNormalsFrag
            #pragma target 4.5
            #pragma multi_compile_fragment _ _GBUFFER_NORMALS_OCT
            ENDHLSL
        }
    }
}
