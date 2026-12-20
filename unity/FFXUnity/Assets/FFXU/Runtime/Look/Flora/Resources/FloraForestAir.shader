// FFXU (lane B549, macalania-forest): the forest's air. A few slow motes drift by the crystal plants in their colour,
// and faint shafts stand where the canopy opens over the path. Camera-facing quads, added faintly over the room;
// both fade with the room's fog and near the camera. Remastered only; Classic never draws it.
// Each quad: POSITION its anchor, TEXCOORD0 its corner (-1..1), TEXCOORD1 (size, seed, kind 0 mote / 1 shaft, length).
Shader "Hidden/FFXU/Look/FloraForestAir"
{
    Properties { }
    HLSLINCLUDE
    #include "Assets/FFXU/Runtime/Shaders/ClassicSurface.hlsl"
    #include "Assets/FFXU/Runtime/Look/Foliage/Foliage.hlsl"

    float4 _ForestParams; // w: air strength

    struct AirAttributes { float3 p : POSITION; float2 corner : TEXCOORD0; float4 item : TEXCOORD1; float4 c : COLOR; };
    struct AirVaryings
    {
        float4 clip : SV_POSITION;
        float2 corner : TEXCOORD0;
        float3 world : TEXCOORD1;
        float4 item : TEXCOORD2;
        float4 colour : COLOR;
    };

    AirVaryings AirVert(AirAttributes i)
    {
        AirVaryings o;
        float size = i.item.x, seed = i.item.y, len = i.item.w;
        float3 cam = GetCameraPositionWS();
        float3 world;
        if (i.item.z < .5)
        {
            // a mote: a slow wandering loop round its anchor, facing the camera
            float t = _ffx_time * .18 + seed * 40.0;
            float3 drift = float3(sin(t * 1.3 + seed * 6.3), sin(t * .9 + seed * 2.1) * .6, cos(t * 1.1 + seed * 4.7)) * 6.0;
            float3 at = i.p + drift;
            float3 right = normalize(cross(float3(0, 1, 0), at - cam) + float3(1e-4, 0, 0));
            float3 up = normalize(cross(at - cam, right));
            world = at + (right * i.corner.x + up * i.corner.y) * size;
        }
        else
        {
            // a shaft: a tall quad turned about its own upright axis toward the camera, leaning a little with the light
            float3 toCam = cam - i.p; toCam.y = 0;
            float3 right = normalize(cross(float3(0, 1, 0), toCam + float3(1e-4, 0, 0)));
            float h = (i.corner.y * .5 + .5) * len;
            float3 lean = float3(_FoliageLight.x, 0, _FoliageLight.z) * -.25 * h;
            world = i.p + float3(0, h, 0) + lean + right * i.corner.x * size * (1 + .5 * i.corner.y * .5 + .25);
        }
        o.world = world;
        o.corner = i.corner;
        o.item = i.item;
        o.colour = i.c;
        o.clip = TransformWorldToHClip(world);
        return o;
    }

    float4 AirFrag(AirVaryings i) : SV_Target
    {
        float k = saturate(_ForestParams.w * .5) * 2.0;
        float depth = -TransformWorldToView(i.world).z;
        float fogT = saturate((depth - _ffx_fog.x) / max(_ffx_fog.y - _ffx_fog.x, .01));
        float fogVis = 1 - min(pow(fogT, max(_ffx_fog.z, .001)), _ffx_fog.w);
        float near = FloraNearKeep(i.world, 0);
        float a;
        if (i.item.z < .5)
        {
            float r = length(i.corner);
            float twinkle = .65 + .35 * sin(_ffx_time * (1.1 + i.item.y) + i.item.y * 30.0);
            a = pow(saturate(1 - r), 2.2) * .55 * twinkle;
        }
        else
        {
            float across = 1 - abs(i.corner.x);
            float along = i.corner.y * .5 + .5;
            a = across * across * smoothstep(0, .25, along) * (1 - smoothstep(.55, 1, along)) * .05;
            a *= .8 + .2 * sin(_ffx_time * .3 + i.item.y * 9.0 + along * 3.0);
            // a shaft is sunlight: it goes out where the room's sun shadow falls (motes are the crystals' own light)
            a *= FfxuSunVisible(i.world);
        }
        a *= k * fogVis * near;
        clip(a - 1e-4);
        return float4(OutputColour(saturate(i.colour.rgb * a)), 0);
    }
    ENDHLSL

    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Transparent" "Queue"="Transparent" }
        Pass
        {
            Tags { "LightMode"="UniversalForward" }
            Cull Off
            ZWrite Off
            ZTest LEqual
            Blend One One
            HLSLPROGRAM
            #pragma vertex AirVert
            #pragma fragment AirFrag
            #pragma target 3.5
            #pragma multi_compile_fragment _ FFXU_SHADOWS
            #define FFX_MAP 1
            ENDHLSL
        }
    }
}
