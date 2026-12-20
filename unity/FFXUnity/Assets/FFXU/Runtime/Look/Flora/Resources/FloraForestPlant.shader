// FFXU (lane B549, macalania-forest): a copy of the game's own crystal plants, placed by FloraForest. The room's plant
// material drawn as the foliage runtime draws the game's own plants (FoliageSurface.hlsl over ClassicSurface.hlsl,
// both unchanged: the same texture, colour, fog, tone curve and sway), plus the near-camera dither every generated
// flora piece has, so a copy never fills the screen in front of the camera. Remastered only; Classic never draws it.
Shader "Hidden/FFXU/Look/FloraForestPlant"
{
    Properties
    {
        _Tex("Texture", 2D) = "white" {}
        _MaterialColour("Colour", Vector) = (1,1,1,1)
        _VertexColour("Vertex colour", Vector) = (1,1,1,1)
        _Emissiveness("Emissiveness", Vector) = (0,0,0,0)
        _FogEffect("Fog", Float) = 1
        _AlphaThreshold("Cut", Float) = 0
        _Scroll("Scroll", Vector) = (0,0,0,0)
        _UvMorphSet("Morph set", Float) = 1
        _Morph("Weight", Float) = 0
        _UvOffset("Offset", Vector) = (0,0,0,0)
        _ShadowReceive("Real-time shadows received", Float) = 0
        [Enum(UnityEngine.Rendering.CullMode)] _Cull("Cull", Float) = 2
        [Enum(UnityEngine.Rendering.CompareFunction)] _ZTest("Depth test", Float) = 4
        [Toggle] _ZWrite("Depth write", Float) = 1
        [Enum(UnityEngine.Rendering.BlendMode)] _SrcBlend("Src blend", Float) = 1
        [Enum(UnityEngine.Rendering.BlendMode)] _DstBlend("Dst blend", Float) = 0
        [Enum(UnityEngine.Rendering.BlendOp)] _BlendOp("Blend op", Float) = 0
    }
    HLSLINCLUDE
    // the near dither on top of the foliage look (FoliageFrag does the rest)
    #define FFXU_FOREST_PLANT 1
    ENDHLSL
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
            Stencil
            {
                Ref 0
                WriteMask 128
                Comp Always
                Pass Replace
            }
            HLSLPROGRAM
            #pragma vertex FoliageVert
            #pragma fragment ForestPlantFrag
            #pragma target 3.5
            #pragma multi_compile_fragment _ FFXU_SHADOWS
            #pragma multi_compile_local _ FFX_FOG
            #pragma multi_compile_local _ FFX_ALPHA_TEST
            #pragma multi_compile_local _ FFX_PREMUL
            #pragma multi_compile_local _ FFX_UV_ANIM
            #pragma multi_compile_local _ FFX_UV1
            #pragma multi_compile_local _ FFX_UV_SCROLL
            #define FFX_MAP 1
            #include "Assets/FFXU/Runtime/Look/Foliage/FoliageSurface.hlsl"
            float4 ForestPlantFrag(FoliageVaryings v) : SV_Target
            {
                // a copy never stands in front of the camera: it thins out from 5 m in to gone at 2.5 m (10 units a metre)
                float camDist = length(v.world - GetCameraPositionWS());
                float keep = min(FloraNearKeep(v.world, 0), max(saturate((camDist - 25.0) / 25.0), saturate(_FloraViewFadeOff)));
                FloraNearDitherClip(keep, v.clip);
                return FoliageFrag(v);
            }
            ENDHLSL
        }
        Pass
        {
            Name "DepthNormals"
            Tags { "LightMode"="DepthNormals" }
            Cull [_Cull]
            ZTest [_ZTest]
            ZWrite [_ZWrite]
            HLSLPROGRAM
            #pragma vertex FoliageVert
            #pragma fragment ForestPlantDepthNormals
            #pragma target 3.5
            #define FFXU_DEPTH_NORMALS 1
            #pragma multi_compile_fragment _ _GBUFFER_NORMALS_OCT
            #pragma multi_compile_local _ FFX_ALPHA_TEST
            #pragma multi_compile_local _ FFX_UV_ANIM
            #pragma multi_compile_local _ FFX_UV1
            #pragma multi_compile_local _ FFX_UV_SCROLL
            #define FFX_MAP 1
            #include "Assets/FFXU/Runtime/Look/Foliage/FoliageSurface.hlsl"
            float4 ForestPlantDepthNormals(FoliageVaryings v) : SV_Target
            {
                // review: the same keep as the colour pass, so SSAO never shades a copy the camera has thinned out
                float camDist = length(v.world - GetCameraPositionWS());
                float keep = min(FloraNearKeep(v.world, 0), max(saturate((camDist - 25.0) / 25.0), saturate(_FloraViewFadeOff)));
                FloraNearDitherClip(keep, v.clip);
                return FoliageFrag(v);
            }
            ENDHLSL
        }
    }
}
