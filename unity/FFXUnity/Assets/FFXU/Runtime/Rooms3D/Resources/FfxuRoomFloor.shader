// FFXU (lane R13, rooms-3d; lane B149, room-shadows): the walk-mesh floor of a painted 2D room rebuilt in 3D (Remastered
// only). It draws no picture of its own (the painted layers stay what the player sees). Drawn after the layer planes,
// inside the painting's screen bounds (B51's side fill draws outside them): first it multiplies the main light's real-time
// shadow into the painting where the floor is in view (with stencil deduplication across soft-faded boundary skirts and a
// slight back-offset so boots, foreground planes and coplanar 3D floors win depth), then writes depth for the core floor
// and inner collar so water and ground shadows read real floor depth without extending over open drop-offs.
Shader "FFXU/Rooms3D/Floor"
{
    Properties
    {
        _FloorPull("Pull towards the camera for the depth test (share of the distance)", Float) = 0
        _FloorLit("Shadow strength on the painted floor", Float) = .85
        _DepthCut("Minimum skirt alpha that writes floor depth", Float) = .85
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" }
        Pass
        {
            Name "FloorShadow"
            Tags { "LightMode"="SRPDefaultUnlit" }
            Blend DstColor Zero
            ZWrite Off
            ZTest LEqual
            Offset 1, 1
            Cull Off
            ColorMask RGB
            Stencil
            {
                Ref 64
                ReadMask 64
                WriteMask 64
                Comp NotEqual
                Pass Replace
            }
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma target 3.5
            #pragma multi_compile_fragment _ FFXU_SHADOWS
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Assets/FFXU/Runtime/Look/Shadows/Shadows.hlsl"
            CBUFFER_START(UnityPerMaterial)
            float _FloorPull, _FloorLit, _DepthCut;
            CBUFFER_END
            float _ffx_linear_out;
            #include "RoomFloorCommon.hlsl"
            float4 Frag(V i) : SV_Target
            {
                InPainting(i);
            #if FFXU_SHADOWS
                if (_FfxuShadow.y < .5 || _FfxuShadow.x <= 0) clip(-1);
                float edge = smoothstep(0.0, 1.0, i.edgeAlpha);
                if (edge <= .001) clip(-1);
                float3 n = normalize(i.normal);
                float facing = saturate(dot(n, _FfxuShadowToLight.xyz) * 4 + .5);
                float k = _FfxuShadow.x * _FloorLit * facing * edge * (1 - FfxuShadow(i.world));
                if (k <= .001) clip(-1);
                float f = 1 - k;
                // the target holds the classic shaders' output: gamma values, or linear ones when _ffx_linear_out is set
                if (_ffx_linear_out > .5) f = pow(max(f, 0.0), 2.2);
                return float4(f, f, f, 1);
            #else
                clip(-1);
                return 1;
            #endif
            }
            ENDHLSL
        }
        Pass
        {
            Name "FloorDepth"
            Tags { "LightMode"="UniversalForward" }
            ZWrite On
            ZTest LEqual
            Offset 1, 1
            Cull Off
            ColorMask 0
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma target 3.5
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            CBUFFER_START(UnityPerMaterial)
            float _FloorPull, _FloorLit, _DepthCut;
            CBUFFER_END
            #include "RoomFloorCommon.hlsl"
            half4 Frag(V i) : SV_Target { InPainting(i); clip(i.edgeAlpha - _DepthCut); return 0; }
            ENDHLSL
        }
        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode"="DepthOnly" }
            ZWrite On
            ZTest LEqual
            Offset 1, 1
            Cull Off
            ColorMask 0
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma target 3.5
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            CBUFFER_START(UnityPerMaterial)
            float _FloorPull, _FloorLit, _DepthCut;
            CBUFFER_END
            #include "RoomFloorCommon.hlsl"
            half4 Frag(V i) : SV_Target { InPainting(i); clip(i.edgeAlpha - _DepthCut); return 0; }
            ENDHLSL
        }
        Pass
        {
            Name "DepthNormals"
            Tags { "LightMode"="DepthNormals" }
            ZWrite On
            ZTest LEqual
            Offset 1, 1
            Cull Off
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma target 3.5
            #pragma multi_compile_fragment _ _GBUFFER_NORMALS_OCT
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Packing.hlsl"
            CBUFFER_START(UnityPerMaterial)
            float _FloorPull, _FloorLit, _DepthCut;
            CBUFFER_END
            #include "RoomFloorCommon.hlsl"
            float4 Frag(V i) : SV_Target
            {
                InPainting(i);
                clip(i.edgeAlpha - _DepthCut);
                float3 n = normalize(i.normal);
                if (dot(n, GetWorldSpaceNormalizeViewDir(i.world)) < 0) n = -n;
            #if defined(_GBUFFER_NORMALS_OCT)
                float2 oct = PackNormalOctQuadEncode(n);
                return float4(PackFloat2To888(saturate(oct * .5 + .5)), 0);
            #else
                return float4(n, 0);
            #endif
            }
            ENDHLSL
        }
    }
}
