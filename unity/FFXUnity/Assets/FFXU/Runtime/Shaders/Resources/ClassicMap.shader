// Ported from gd-ffx (https://github.com/yutamago/gd-ffx, commit dc64581), godot/src/ClassicMaterials.cs.
// Copyright (c) the gd-ffx contributors. Licensed under MIT OR Apache-2.0
// (see THIRD-PARTY-NOTICES.md). Changes for Unity: URP depth and forward passes.
Shader "FFXU/Classic/Map"
{
    Properties
    {
        _Tex("Texture", 2D) = "white" {}
        _Tex1("Water texture 1", 2D) = "black" {}
        _Normal1("Water normal 1", 2D) = "bump" {}
        _Normal2("Water normal 2", 2D) = "bump" {}
        _Cube("Reflection", Cube) = "black" {}
        _MaterialColour("Colour", Vector) = (1,1,1,1)
        _VertexColour("Vertex colour", Vector) = (1,1,1,1)
        _Emissiveness("Emissiveness", Vector) = (0,0,0,0)
        _FogEffect("Fog", Float) = 1
        _AlphaThreshold("Cut", Float) = 0
        _Scroll("Scroll", Vector) = (0,0,0,0)
        _UvMorphSet("Morph set", Float) = 1
        _Morph("Weight", Float) = 0
        _UvOffset("Offset", Vector) = (0,0,0,0)
        _UVSets("Water UVs", Vector) = (0,0,0,1)
        _ScrollTex0("Water scroll 0", Vector) = (0,0,0,0)
        _ScrollTex1("Water scroll 1", Vector) = (0,0,0,0)
        _ScrollN1("Normal scroll 0", Vector) = (0,0,0,0)
        _ScrollN2("Normal scroll 1", Vector) = (0,0,0,0)
        _SpecularColour("Specular", Vector) = (.65,.65,.65,1)
        _Shininess("Shininess", Float) = .59
        _MultiTexBlend("Water texture blend", Float) = .128
        _HasCube("Has cube", Float) = 0
        _SceneTan("Projection half tangents", Vector) = (.5,.375,0,0)
        _LayerRect("Layer pixel rectangle", Vector) = (0,0,512,448)
        _LayerUV("Layer UV rectangle", Vector) = (0,0,1,1)
        _MapPanY("Layer camera pan", Float) = 0
        _ShadowReceive("Real-time shadows received (lane R7)", Float) = 0
        [Enum(UnityEngine.Rendering.CullMode)] _Cull("Cull", Float) = 2
        [Enum(UnityEngine.Rendering.CompareFunction)] _ZTest("Depth test", Float) = 4
        [Toggle] _ZWrite("Depth write", Float) = 1
        [Enum(UnityEngine.Rendering.BlendMode)] _SrcBlend("Src blend", Float) = 1
        [Enum(UnityEngine.Rendering.BlendMode)] _DstBlend("Dst blend", Float) = 0
        [Enum(UnityEngine.Rendering.BlendOp)] _BlendOp("Blend op", Float) = 0
        [Toggle] _AlphaToMask("Alpha to coverage", Float) = 0
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            Tags { "LightMode"="UniversalForward" }
            Cull [_Cull]
            ZTest [_ZTest]
            ZWrite [_ZWrite]
            Blend [_SrcBlend] [_DstBlend]
            BlendOp [_BlendOp]
            AlphaToMask [_AlphaToMask]
            // lane B185: clear bit 128 on closer opaque map pixels that overwrite a character behind them,
            // leaving all other stencil bits (such as bit 64 on FfxuRoomFloor) untouched.
            Stencil
            {
                Ref 0
                WriteMask 128
                Comp Always
                Pass Replace
            }
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma target 3.5
            #pragma multi_compile_fragment _ FFXU_SHADOWS // lane R7: real-time shadows (Remastered)
            #pragma multi_compile_local _ FFX_FOG
            #pragma multi_compile_local _ FFX_ALPHA_TEST
            #pragma multi_compile_local _ FFX_PREMUL
            #pragma multi_compile_local _ FFX_UV_ANIM
            #pragma multi_compile_local _ FFX_UV1
            #pragma multi_compile_local _ FFX_UV_MORPH
            #pragma multi_compile_local _ FFX_UV_SCROLL
            #pragma multi_compile_local _ FFX_COLOUR_MORPH
            #define FFX_MAP 1
            #include "../ClassicSurface.hlsl"
            ENDHLSL
        }
        Pass
        {
            Tags { "LightMode"="DepthOnly" }
            Cull [_Cull]
            ZTest [_ZTest]
            ZWrite [_ZWrite]
            ColorMask 0
            AlphaToMask [_AlphaToMask]
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma target 3.5
            #pragma multi_compile_local _ FFX_FOG
            #pragma multi_compile_local _ FFX_ALPHA_TEST
            #pragma multi_compile_local _ FFX_PREMUL
            #pragma multi_compile_local _ FFX_UV_ANIM
            #pragma multi_compile_local _ FFX_UV1
            #pragma multi_compile_local _ FFX_UV_MORPH
            #pragma multi_compile_local _ FFX_UV_SCROLL
            #pragma multi_compile_local _ FFX_COLOUR_MORPH
            #define FFX_MAP 1
            #include "../ClassicSurface.hlsl"
            ENDHLSL
        }
        Pass
        {
            Name "DepthNormals"
            Tags { "LightMode"="DepthNormals" }
            Cull [_Cull]
            ZTest [_ZTest]
            ZWrite [_ZWrite]
            AlphaToMask [_AlphaToMask]
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma target 3.5
            #define FFXU_DEPTH_NORMALS 1
            #pragma multi_compile_fragment _ _GBUFFER_NORMALS_OCT
            #pragma multi_compile_local _ FFX_ALPHA_TEST
            #pragma multi_compile_local _ FFX_UV_ANIM
            #pragma multi_compile_local _ FFX_UV1
            #pragma multi_compile_local _ FFX_UV_MORPH
            #pragma multi_compile_local _ FFX_UV_SCROLL
            #define FFX_MAP 1
            #include "../ClassicSurface.hlsl"
            ENDHLSL
        }
        Pass
        {
            Tags { "LightMode"="ShadowCaster" }
            Cull [_Cull]
            ZTest LEqual
            ZWrite On
            ColorMask 0
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma target 3.5
            #define FFXU_SHADOW_CASTER 1 // lane R7: casts the main light's real-time shadow (Remastered)
            #pragma multi_compile_local _ FFX_ALPHA_TEST
            #pragma multi_compile_local _ FFX_UV_ANIM
            #pragma multi_compile_local _ FFX_UV1
            #pragma multi_compile_local _ FFX_UV_MORPH
            #pragma multi_compile_local _ FFX_UV_SCROLL
            #define FFX_MAP 1
            #include "../ClassicSurface.hlsl"
            ENDHLSL
        }
        Pass
        {
            Name "TargetMask"
            Tags { "LightMode"="FFXU_TargetMask" }
            Cull [_Cull]
            ZTest LEqual
            ZWrite Off
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma target 3.5
            #define FFXU_TARGET_MASK 1
            #pragma multi_compile_local _ FFX_ALPHA_TEST
            #pragma multi_compile_local _ FFX_UV_ANIM
            #pragma multi_compile_local _ FFX_UV1
            #pragma multi_compile_local _ FFX_UV_MORPH
            #pragma multi_compile_local _ FFX_UV_SCROLL
            #define FFX_MAP 1
            #include "../ClassicSurface.hlsl"
            ENDHLSL
        }
        Pass
        {
            Name "TargetId"
            Tags { "LightMode"="FFXU_TargetId" }
            Cull [_Cull]
            ZTest LEqual
            ZWrite On
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma target 3.5
            #define FFXU_TARGET_ID 1
            #pragma multi_compile_local _ FFX_ALPHA_TEST
            #pragma multi_compile_local _ FFX_UV_ANIM
            #pragma multi_compile_local _ FFX_UV1
            #pragma multi_compile_local _ FFX_UV_MORPH
            #pragma multi_compile_local _ FFX_UV_SCROLL
            #define FFX_MAP 1
            #include "../ClassicSurface.hlsl"
            ENDHLSL
        }
    }
}
