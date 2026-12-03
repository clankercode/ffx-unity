// Ported from gd-ffx (https://github.com/yutamago/gd-ffx, commit dc64581), godot/src/ClassicPost.cs.
// Copyright (c) the gd-ffx contributors. Licensed under MIT OR Apache-2.0
// (see THIRD-PARTY-NOTICES.md). Changes for Unity: half-resolution raster URP blits.
Shader "Hidden/FFXU/Classic/Post"
{
    Properties
    {
        // The PC menu's brightness; 1 leaves the decode unchanged (ClassicPost sets it on every decode pass too).
        [HideInInspector] _PcBrightness ("PC brightness", Float) = 1
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" }
        Cull Off ZWrite Off ZTest Always
        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"
        TEXTURE2D_X(_ffx_glow_texture);
        float4 _ffx_glow;
        float _PcBrightness;
        float3 Glow(float3 c)
        {
            c=saturate(c);
            float d=_ffx_glow.y-_ffx_glow.x;
            float lum=dot(c,float3(.3,.5,.2))-min(_ffx_glow.x,_ffx_glow.y);
            float t=d!=0?saturate(lum/d+(d<0?1:0)):step(0,lum);
            return saturate(t*c/max(max(c.r,max(c.g,c.b)),1e-6));
        }
        float4 Extract(Varyings i):SV_Target
        {
            float2 uv=i.texcoord, h=_BlitTexture_TexelSize.xy*.5;
            float3 c=0;
            for(int y=-1;y<=1;y+=2) for(int x=-1;x<=1;x+=2)
                c+=Glow(SAMPLE_TEXTURE2D_X(_BlitTexture,sampler_PointClamp,uv+float2(x,y)*h).rgb);
            return float4(c*.25,1);
        }
        static const float weights[4]={.33333334,.19047619,.0952381,.04761905};
        float3 Blur(TEXTURE2D_X_PARAM(tex,samp),float2 uv,float2 d)
        {
            float3 g=weights[0]*SAMPLE_TEXTURE2D_X(tex,samp,uv).rgb;
            for(int k=1;k<4;k++) g+=weights[k]*(SAMPLE_TEXTURE2D_X(tex,samp,uv+k*d).rgb+SAMPLE_TEXTURE2D_X(tex,samp,uv-k*d).rgb);
            return g;
        }
        float4 Horizontal(Varyings i):SV_Target { return float4(saturate(Blur(TEXTURE2D_X_ARGS(_BlitTexture,sampler_PointClamp),i.texcoord,float2(_BlitTexture_TexelSize.x,0))*(_ffx_glow.w+1)),1); }
        float4 Vertical(Varyings i):SV_Target { return float4(saturate(Blur(TEXTURE2D_X_ARGS(_BlitTexture,sampler_PointClamp),i.texcoord,float2(0,_BlitTexture_TexelSize.y))*(_ffx_glow.w+1)),1); }
        // the up pass's horizontal blur (gd-ffx's pass 2 at scale 1)
        float4 UpHorizontal(Varyings i):SV_Target { return float4(saturate(Blur(TEXTURE2D_X_ARGS(_BlitTexture,sampler_PointClamp),i.texcoord,float2(_BlitTexture_TexelSize.x,0))),1); }
        float4 WithGlow(Varyings i):SV_Target
        {
            float4 c=SAMPLE_TEXTURE2D_X(_BlitTexture,sampler_PointClamp,i.texcoord);
            float3 g=Blur(TEXTURE2D_X_ARGS(_ffx_glow_texture,sampler_LinearClamp),i.texcoord,float2(0,2*_BlitTexture_TexelSize.y));
            return float4(SRGBToLinear(saturate((c.rgb+saturate(g*_ffx_glow.z))*_PcBrightness)),c.a);
        }
        float4 Decode(Varyings i):SV_Target
        {
            float4 c=SAMPLE_TEXTURE2D_X(_BlitTexture,sampler_PointClamp,i.texcoord);
            return float4(SRGBToLinear(saturate(c.rgb*_PcBrightness)),c.a);
        }
        ENDHLSL
        Pass
        {
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Extract
            ENDHLSL
        }
        Pass
        {
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Horizontal
            ENDHLSL
        }
        Pass
        {
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Vertical
            ENDHLSL
        }
        Pass
        {
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment WithGlow
            ENDHLSL
        }
        Pass
        {
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Decode
            ENDHLSL
        }
        Pass
        {
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment UpHorizontal
            ENDHLSL
        }
    }
}
