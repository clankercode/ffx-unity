// FFXU (lane R13, rooms-3d; lane B149, room-shadows; lane B352, sin-water): the walk-mesh floor of a painted 2D room
// rebuilt in 3D (Remastered only). It draws no picture of its own (the painted layers stay what the player sees). Drawn
// after the layer planes, inside the painting's screen bounds (B51's side fill draws outside them): it multiplies the
// main light's real-time shadow into the painting where the floor is in view (with stencil deduplication across
// soft-faded boundary skirts and a slight back-offset so boots, foreground planes and coplanar 3D floors win depth).
// It intentionally never writes into activeDepthTexture (no UniversalForward/DepthOnly floor depth pass), so 3D FXDR
// floor effects (water, clouds, caustics, floor glow in sins00, mtgz03, znkd12, znkd13, bvyt03, guad03, bsvr06, etc.)
// keep Classic's depth buffer and never clip to the walk-mesh polygon; GroundShadowView projects onto the floor mesh
// directly when Shadows are Off or falling back.
Shader "FFXU/Rooms3D/Floor"
{
    Properties
    {
        _FloorPull("Pull towards the camera for the depth test (share of the distance)", Float) = 0
        _FloorLit("Shadow strength on the painted floor", Float) = .85
        _DepthCut("Minimum skirt alpha that writes depth normals", Float) = .85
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
        Pass
        {
            // lane B514: drawn only by RoomUnderFloor into its private texture (its tag is in none of the pipeline's
            // lists): the floor's eye depth, nearest kept. Characters and cloth behind it are not drawn (ClassicSurface).
            // The walk mesh and its inner collar count (lane B577), inside the painting's bounds.
            Name "UnderFloorDepth"
            Tags { "LightMode"="FFXU_UnderFloorDepth" }
            ZTest Always
            ZWrite Off
            Cull Off
            Blend One One
            BlendOp Min
            ColorMask R
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma target 3.5
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            CBUFFER_START(UnityPerMaterial)
            float _FloorPull, _FloorLit, _DepthCut;
            CBUFFER_END
            #include "RoomFloorCommon.hlsl"
            float Frag(V i) : SV_Target
            {
                InPainting(i);
                // lane B577: only the walk mesh and its inner collar (alpha 1 down to RoomGeometry.FloorInnerAlpha, 3.5
                // units out) hide. The fade ring beyond slopes up to 0.35 and reaches 9 units out: a train swinging over the
                // walk mesh's edge was cut by it there one frame and not the next (maca01, B514 follow-up 1).
                clip(i.edgeAlpha - .849);
                return -TransformWorldToView(i.world).z;
            }
            ENDHLSL
        }
    }
}
