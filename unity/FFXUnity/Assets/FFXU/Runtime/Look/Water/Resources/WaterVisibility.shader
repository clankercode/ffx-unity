// FFXU (lane B127, water-2): is the room's water seen at all? A coarse grid of the view (WaterRuntime's visibility
// test, about 128x72 cells): each cell reads the opaque scene's depth at its centre and marks 1 where the view ray meets
// the water plane, inside one of the room's level water sheets, before it meets the scene (a deck, a floor, a wall in
// front of the water hides it). WaterRuntime reads the grid back a frame or two late and skips the planar mirror while
// almost no cell sees water (WaterRules.NextVisibility; the same test per ray: WaterRules.WaterSeen).
Shader "FFXU/Look/WaterVisibility"
{
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" }
        ZTest Always
        ZWrite Off
        Cull Off

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

        // xy: each sheet's min corner (world x, z); zw: its max corner
        float4 _FfxuVisAreas[32];
        // x: the plane's height; y: the number of sheets; z: how far above the plane a scene point still counts as the
        // water's own (world units); w: unused
        float4 _FfxuVisParams;
        // xy: the grid's size in cells
        float4 _FfxuVisGrid;

        struct VaryingsQuad { float4 positionCS : SV_POSITION; };
        VaryingsQuad VertQuad(uint id : SV_VertexID)
        {
            VaryingsQuad o;
            o.positionCS = GetFullScreenTriangleVertexPosition(id);
            return o;
        }

        bool FfxuVisSky(float raw)
        {
        #if UNITY_REVERSED_Z
            return raw <= 1e-6;
        #else
            return raw >= 1 - 1e-6;
        #endif
        }

        float2 FfxuVisUv(float4 positionCS) { return positionCS.xy / _FfxuVisGrid.xy; }
        uint2 FfxuVisPixel(float2 uv)
        {
            float2 size = _ScaledScreenParams.xy;
            return uint2(clamp(uv * size, 0, size - 1));
        }

        // 1 where the view ray meets the water plane, inside a sheet, before the scene (the sky hides nothing)
        float FfxuVisSeen(float2 uv, float raw)
        {
            float h = _FfxuVisParams.x;
            float3 eye = _WorldSpaceCameraPos;
            float clipZ = raw;
        #if !UNITY_REVERSED_Z
            clipZ = lerp(UNITY_NEAR_CLIP_VALUE, 1.0, raw);
        #endif
            float3 world = ComputeWorldSpacePosition(uv, clipZ, UNITY_MATRIX_I_VP);
            float3 dir = world - eye;
            if (eye.y <= h || dir.y >= 0) return 0;
            if (!FfxuVisSky(raw) && world.y > h + _FfxuVisParams.z) return 0;
            float2 p = eye.xz + dir.xz * ((h - eye.y) / dir.y);
            int n = (int)_FfxuVisParams.y;
            [loop] for (int i = 0; i < n; i++)
            {
                float4 a = _FfxuVisAreas[i];
                if (all(p >= a.xy) && all(p <= a.zw)) return 1;
            }
            return 0;
        }
        ENDHLSL

        Pass // 0: 1x or hardware-resolved depth
        {
            Name "WaterVisibility1x"
            HLSLPROGRAM
            #pragma vertex VertQuad
            #pragma fragment Frag
            #pragma target 3.5
            TEXTURE2D_X_FLOAT(_FfxuVisDepth);
            float Frag(VaryingsQuad i) : SV_Target
            {
                float2 uv = FfxuVisUv(i.positionCS);
                return FfxuVisSeen(uv, LOAD_TEXTURE2D_X(_FfxuVisDepth, FfxuVisPixel(uv)).r);
            }
            ENDHLSL
        }

        Pass // 1: MSAA 2x unresolved depth (sample 0)
        {
            Name "WaterVisibility2x"
            HLSLPROGRAM
            #pragma vertex VertQuad
            #pragma fragment Frag
            #pragma target 4.5
            Texture2DMS<float, 2> _FfxuVisDepth;
            float Frag(VaryingsQuad i) : SV_Target
            {
                float2 uv = FfxuVisUv(i.positionCS);
                return FfxuVisSeen(uv, LOAD_TEXTURE2D_MSAA(_FfxuVisDepth, int2(FfxuVisPixel(uv)), 0).r);
            }
            ENDHLSL
        }

        Pass // 2: MSAA 4x unresolved depth (sample 0)
        {
            Name "WaterVisibility4x"
            HLSLPROGRAM
            #pragma vertex VertQuad
            #pragma fragment Frag
            #pragma target 4.5
            Texture2DMS<float, 4> _FfxuVisDepth;
            float Frag(VaryingsQuad i) : SV_Target
            {
                float2 uv = FfxuVisUv(i.positionCS);
                return FfxuVisSeen(uv, LOAD_TEXTURE2D_MSAA(_FfxuVisDepth, int2(FfxuVisPixel(uv)), 0).r);
            }
            ENDHLSL
        }

        Pass // 3: MSAA 8x unresolved depth (sample 0)
        {
            Name "WaterVisibility8x"
            HLSLPROGRAM
            #pragma vertex VertQuad
            #pragma fragment Frag
            #pragma target 4.5
            Texture2DMS<float, 8> _FfxuVisDepth;
            float Frag(VaryingsQuad i) : SV_Target
            {
                float2 uv = FfxuVisUv(i.positionCS);
                return FfxuVisSeen(uv, LOAD_TEXTURE2D_MSAA(_FfxuVisDepth, int2(FfxuVisPixel(uv)), 0).r);
            }
            ENDHLSL
        }

        Pass // 4: lane B204 dev-only probe of URP per-camera globals active during MirrorPass (4x1 RGBAFloat)
        {
            Name "MirrorGlobalsProbe"
            HLSLPROGRAM
            #pragma vertex VertQuad
            #pragma fragment Frag
            #pragma target 3.5
            float4 Frag(VaryingsQuad i) : SV_Target
            {
                int px = (int)i.positionCS.x;
                if (px == 0) return _ScaledScreenParams;
                if (px == 1) return _ScreenParams;
                if (px == 2) return float4(_ProjectionParams.x, _ProjectionParams.y, _GlobalMipBias.x, unity_OrthoParams.w);
                return float4(_Time.y, _ZBufferParams.z, _ZBufferParams.w, _GlobalMipBias.y);
            }
            ENDHLSL
        }
    }
}
