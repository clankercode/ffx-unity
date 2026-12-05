// FFXU (lane B59, intro-fire): PhyreScene_DrawUI2DVFX (Pass::Ui2d) orthographic overlay pass.
// Renders the game's 2D VFX overlays (opening black cover, title-card credits, movie fades) using the
// embedded 1920x1080 ortho camera ([-960, 960] x [-540, 540]) onto the linear post-processing target.
Shader "FFXU/Look/Ui2dOverlay"
{
    Properties
    {
        _Tex("Texture", 2D) = "white" {}
        _Form("Colour form", Float) = 0
        _AddressU("Address U", Float) = 1
        _AddressV("Address V", Float) = 1
        [Enum(UnityEngine.Rendering.BlendMode)] _SrcBlend("Source", Float) = 1
        [Enum(UnityEngine.Rendering.BlendMode)] _DstBlend("Destination", Float) = 10
        [Enum(UnityEngine.Rendering.BlendOp)] _BlendOp("Operation", Float) = 0
        [Enum(UnityEngine.Rendering.BlendMode)] _SrcAlpha("Alpha source", Float) = 1
        [Enum(UnityEngine.Rendering.BlendMode)] _DstAlpha("Alpha destination", Float) = 10
        [Enum(UnityEngine.Rendering.BlendOp)] _AlphaOp("Alpha operation", Float) = 0
        _ColorMask("Write mask", Float) = 15
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            Name "Ui2dOverlay"
            Cull Off
            ZTest Always
            ZWrite Off
            Blend [_SrcBlend] [_DstBlend], [_SrcAlpha] [_DstAlpha]
            BlendOp [_BlendOp], [_AlphaOp]
            ColorMask [_ColorMask]

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma target 3.5
            #pragma multi_compile_local _ FFX_TEXTURE
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Color.hlsl"

            TEXTURE2D(_Tex);
            float4x4 _Ui2dProj;

            CBUFFER_START(UnityPerMaterial)
            float _Form, _AddressU, _AddressV;
            CBUFFER_END

            struct Attributes
            {
                float3 p : POSITION;
                float4 c : COLOR;
                float2 uv : TEXCOORD0;
            };

            struct Varyings
            {
                float4 p : SV_POSITION;
                float4 c : COLOR;
                float2 uv : TEXCOORD0;
            };

            Varyings Vert(Attributes i)
            {
                Varyings o;
                o.p = mul(_Ui2dProj, float4(i.p.x, i.p.y, 0.0, 1.0));
                o.c = i.c;
                o.uv = i.uv;
                return o;
            }

            float Address(float v, float mode)
            {
                if (mode < 1.5) return frac(v);
                if (mode < 2.5) return 1.0 - abs(frac(v * 0.5) * 2.0 - 1.0);
                return saturate(mode > 4.5 ? abs(v) : v);
            }

            float4 Frag(Varyings i) : SV_Target
            {
                float4 t = 1.0;
                #if FFX_TEXTURE
                    float2 uv = float2(i.uv.x, 1.0 - i.uv.y);
                    if (_AddressU < 1.5 && _AddressV < 1.5)
                        t = SAMPLE_TEXTURE2D(_Tex, sampler_TrilinearRepeat, uv);
                    else
                        t = SAMPLE_TEXTURE2D(_Tex, sampler_TrilinearClamp, float2(Address(uv.x, _AddressU), Address(uv.y, _AddressV)));
                #endif
                float4 c = t * i.c * 2.0;
                if (_Form == 1.0)
                {
                    float a = saturate(c.a);
                    float3 rgb = SRGBToLinear(saturate(c.rgb));
                    return float4(rgb * a, a);
                }
                if (_Form == 2.0) c = float4(2.0 * i.c.a * i.c.rgb, i.c.a);
                else if (_Form == 3.0) c = float4(2.0 * i.c.a * i.c.rgb, 2.0 * i.c.a);
                c = saturate(c);
                c.rgb = SRGBToLinear(c.rgb);
                return c;
            }
            ENDHLSL
        }
    }
}
