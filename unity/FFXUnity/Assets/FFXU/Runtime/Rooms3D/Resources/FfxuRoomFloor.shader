// FFXU (lane R13, rooms-3d): the walk-mesh floor of a painted 2D room rebuilt in 3D (Remastered only). It draws no
// picture of its own (the painted layers stay what the player sees). Drawn after the layer planes, inside the painting's
// screen bounds (B51's side fill draws outside them): first it multiplies the main light's real-time shadow into the
// painting where the floor is the surface in view (Look/Shadows, FFXU_SHADOWS; nothing without it), then it writes its
// depth (the scene depth SSAO, water and the ground shadows read), and its depth and normal in the prepasses.
Shader "FFXU/Rooms3D/Floor"
{
    Properties
    {
        _FloorPull("Pull towards the camera for the depth test (share of the distance)", Float) = .003
        _FloorLit("Shadow strength on the painted floor", Float) = .85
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
            Cull Off
            ColorMask RGB
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma target 3.5
            #pragma multi_compile_fragment _ FFXU_SHADOWS
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Assets/FFXU/Runtime/Look/Shadows/Shadows.hlsl"
            CBUFFER_START(UnityPerMaterial)
            float _FloorPull, _FloorLit;
            CBUFFER_END
            float _ffx_linear_out;
            #include "RoomFloorCommon.hlsl"
            float4 Frag(V i) : SV_Target
            {
                InPainting(i);
            #if FFXU_SHADOWS
                if (_FfxuShadow.y < .5 || _FfxuShadow.x <= 0) clip(-1);
                float3 n = normalize(i.normal);
                float facing = saturate(dot(n, _FfxuShadowToLight.xyz) * 4 + .5);
                float k = _FfxuShadow.x * _FloorLit * facing * (1 - FfxuShadow(i.world));
                if (k <= .001) clip(-1);
                float f = 1 - k;
                // the target holds the classic shaders' output: gamma values, or linear ones when _ffx_linear_out is set
                if (_ffx_linear_out > .5) f = pow(f, 2.2);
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
            Cull Off
            ColorMask 0
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma target 3.5
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            CBUFFER_START(UnityPerMaterial)
            float _FloorPull, _FloorLit;
            CBUFFER_END
            #include "RoomFloorCommon.hlsl"
            half4 Frag(V i) : SV_Target { InPainting(i); return 0; }
            ENDHLSL
        }
        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode"="DepthOnly" }
            ZWrite On
            ZTest LEqual
            Cull Off
            ColorMask 0
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma target 3.5
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            CBUFFER_START(UnityPerMaterial)
            float _FloorPull, _FloorLit;
            CBUFFER_END
            #include "RoomFloorCommon.hlsl"
            half4 Frag(V i) : SV_Target { InPainting(i); return 0; }
            ENDHLSL
        }
        Pass
        {
            Name "DepthNormals"
            Tags { "LightMode"="DepthNormals" }
            ZWrite On
            ZTest LEqual
            Cull Off
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma target 3.5
            #pragma multi_compile_fragment _ _GBUFFER_NORMALS_OCT
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Packing.hlsl"
            CBUFFER_START(UnityPerMaterial)
            float _FloorPull, _FloorLit;
            CBUFFER_END
            #include "RoomFloorCommon.hlsl"
            float4 Frag(V i) : SV_Target
            {
                InPainting(i);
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
