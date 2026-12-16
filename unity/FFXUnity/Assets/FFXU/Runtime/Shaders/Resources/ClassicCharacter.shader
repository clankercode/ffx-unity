// Ported from gd-ffx (https://github.com/yutamago/gd-ffx, commit dc64581), godot/src/ClassicMaterials.cs.
// Copyright (c) the gd-ffx contributors. Licensed under MIT OR Apache-2.0
// (see THIRD-PARTY-NOTICES.md). Changes for Unity: URP depth and forward passes;
// a blended character output (lane B40's glass lenses, lane B225's cards: hair, fringes).
Shader "FFXU/Classic/Character"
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
        _CardCoreCut("Two-pass card core cut (lane B336)", Float) = 2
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
        _ActorAlpha("Actor opacity", Range(0, 1)) = 1
        _FfxuHairActive("Remastered hair sway active (lane B185)", Float) = 0
        _FfxuHairDisp0("Remastered hair chain 0 disp", Vector) = (0,0,0,0)
        _FfxuHairDisp1("Remastered hair chain 1 disp", Vector) = (0,0,0,0)
        _FfxuHairDisp2("Remastered hair chain 2 disp", Vector) = (0,0,0,0)
        _FfxuHairDisp3("Remastered hair chain 3 disp", Vector) = (0,0,0,0)
        _FfxuHairHead("Remastered hair head sphere (xyz center, w radius)", Vector) = (0,0,0,0)
        _FfxuHsvScale("Game HSV pass scale (lane B193)", Vector) = (0,0,0,-1)
        _FfxuStoneParams("Remastered stone surface (lane B193)", Vector) = (0,0,0,0)
        _FfxuActorTint("Game actor shade colour (lane B326)", Vector) = (1,1,1,1)
        _CtaTex0("CTA Layer 0 (lane B324)", 2D) = "black" {}
        _CtaTex1("CTA Layer 1 (lane B324)", 2D) = "black" {}
        _CtaTex2("CTA Layer 2 (lane B324)", 2D) = "black" {}
        _CtaTex3("CTA Layer 3 (lane B324)", 2D) = "black" {}
        _CtaTex4("CTA Layer 4 (lane B324)", 2D) = "black" {}
        _CtaTex5("CTA Layer 5 (lane B324)", 2D) = "black" {}
        _CtaRect0("CTA Rect 0 (lane B324)", Vector) = (0,0,1,1)
        _CtaRect1("CTA Rect 1 (lane B324)", Vector) = (0,0,1,1)
        _CtaRect2("CTA Rect 2 (lane B324)", Vector) = (0,0,1,1)
        _CtaRect3("CTA Rect 3 (lane B324)", Vector) = (0,0,1,1)
        _CtaRect4("CTA Rect 4 (lane B324)", Vector) = (0,0,1,1)
        _CtaRect5("CTA Rect 5 (lane B324)", Vector) = (0,0,1,1)
        _CtaWeights0("CTA Weights 0..3 (lane B324)", Vector) = (0,0,0,0)
        _CtaWeights1("CTA Weights 4..5 (lane B324)", Vector) = (0,0,0,0)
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
            // review (B336): separate Porter-Duff alpha blend keeps interior coverage 1.0 across stacked ZWrite Off
            // card fringes and exact coverage over clear offscreen canvases (PartyPickerStage, BattlePortraits).
            Blend [_SrcBlend] [_DstBlend], One [_DstBlend]
            BlendOp [_BlendOp]
            AlphaToMask [_AlphaToMask]
            // lane B185: mark bit 128 on rendered character pixels so FfxuGroundShadow never projects
            // flat-triangle depth shadows onto swimming, crouched or uphill-overlapped character bodies.
            Stencil
            {
                Ref 128
                WriteMask 128
                Comp Always
                Pass Replace
            }
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma target 3.5
            #pragma multi_compile_fragment _ FFXU_SHADOWS // lane R7: real-time shadows (Remastered)

            // lane B225: a character card is blended with its own alpha (every blended pass: hair, fringes, and lane
            // B40's glass lenses, ALPHA_ENABLED with SPECULAR_SUGIMOTO; coverage passes emulated by blending)
            #pragma multi_compile_local _ FFX_CHAR_GLASS
            // lane B324: character texture animation overlay layers (CHR_TEXTURE_ANIMATION / CHR_TEXTURE_ANIMATION_UV)
            #pragma multi_compile_local_fragment _ FFX_CHAR_CTA
            #define FFX_CHARACTER 1
            #include "../ClassicSurface.hlsl"
            ENDHLSL
        }
        Pass
        {
            Tags { "LightMode"="DepthOnly" }
            Cull [_Cull]
            ZTest [_ZTest]
            ZWrite On
            ColorMask 0
            AlphaToMask [_AlphaToMask]
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma target 3.5

            #define FFX_CHARACTER 1
            #include "../ClassicSurface.hlsl"
            ENDHLSL
        }
        Pass
        {
            // lane B249: drawn only by ActorFadeDepth's own pass (its tag is in none of the pipeline's lists)
            Name "FFXU_FadeDepth"
            Tags { "LightMode"="FFXU_FadeDepth" }
            Cull [_Cull]
            ZTest Always
            ZWrite Off
            Blend One One
            BlendOp Min
            ColorMask R
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment FragFadeDepth
            #pragma target 3.5
            #define FFXU_FADE_DEPTH 1
            #define FFX_CHARACTER 1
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
            #define FFX_CHARACTER 1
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

            #define FFX_CHARACTER 1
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
            #define FFX_CHARACTER 1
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
            #define FFX_CHARACTER 1
            #include "../ClassicSurface.hlsl"
            ENDHLSL
        }
        Pass
        {
            // lane B336: solid core of ordered character cards (c.a * MaterialColour.a >= _CardCoreCut), drawn opaque
            // with ZWrite On at AfterRenderingOpaques (lane B438: before the AfterOpaque SSAO, which shades it like the
            // body) so overlapping hair/cloth layers sort by real depth before the soft non-depth-writing
            // UniversalForward fringe blends over them. Placed after pass 6 to preserve pass indices 0..6.
            Name "FFXU_CardCore"
            Tags { "LightMode"="FFXU_CardCore" }
            Cull [_Cull]
            ZTest [_ZTest]
            ZWrite On
            Blend One Zero
            Stencil
            {
                Ref 128
                WriteMask 128
                Comp Always
                Pass Replace
            }
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma target 3.5
            #pragma multi_compile_fragment _ FFXU_SHADOWS
            #pragma multi_compile_local_fragment _ FFX_CHAR_CTA
            #define FFXU_CARD_CORE 1
            #define FFX_CHARACTER 1
            #include "../ClassicSurface.hlsl"
            ENDHLSL
        }
        Pass
        {
            // lane B438: the card core's depth and normal in the SSAO prepass (ClassicPost draws it after URP's
            // depth-normals prepass while SSAO is on), so the core is shaded like the opaque body. Placed last.
            Name "FFXU_CardCoreDepthNormals"
            Tags { "LightMode"="FFXU_CardCoreDepthNormals" }
            Cull [_Cull]
            ZTest [_ZTest]
            ZWrite On
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma target 3.5
            #define FFXU_DEPTH_NORMALS 1
            #define FFXU_CARD_CORE 1
            #pragma multi_compile_fragment _ _GBUFFER_NORMALS_OCT
            #define FFX_CHARACTER 1
            #include "../ClassicSurface.hlsl"
            ENDHLSL
        }
    }
}
