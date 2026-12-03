Shader "Hidden/FFXU/SetupSea"
{
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            Cull Off ZTest Always ZWrite Off
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            // _SeaTime: the sea's own clock (seconds), set by SetupFlow; the stills are this shader at _SeaTime 0
            float _Aspect, _SeaTime;
            struct Attributes { float4 position : POSITION; float2 uv : TEXCOORD0; };
            struct Varyings { float4 position : SV_POSITION; float2 uv : TEXCOORD0; };
            Varyings Vert(Attributes v)
            {
                Varyings o;
                o.position = TransformObjectToHClip(v.position.xyz);
                o.uv = v.uv;
                return o;
            }
            float hash(float2 a) { return frac(sin(dot(a, float2(127.1, 311.7))) * 43758.5453); }
            half4 Frag(Varyings i) : SV_Target
            {
                const float horizon = .42;
                float t = _SeaTime;
                float x = i.uv.x, y = i.uv.y;
                float2 aspect = float2(_Aspect, 1);
                float2 d = (i.uv - float2(.35, horizon + .07)) * aspect;
                float glow = exp(-dot(d, d) * 9);
                float skyAmt = saturate((y - horizon) * 2.1);
                float3 sky = lerp(float3(.32,.21,.24), float3(.018,.059,.12), skyAmt);
                sky += glow * float3(.39,.16,.085);
                float wisps = sin(x * 23 + y * 18 + t * .025) * sin(y * 200 + sin(x * 11) * 3);
                sky += max(0, wisps - .55) * glow * float3(.08,.055,.046) * smoothstep(.43,.48,y);
                float depth = max(.001, horizon - y);
                float z = rcp(.075 + depth);
                float waves = sin(z * 8 + x * 7 + t * .38) * sin(z * 14 - x * 29 + t * .49);
                float fleck = pow(saturate(waves), 5) * exp(-abs(x - .35) * (7 + z * 1.6));
                float3 water = lerp(float3(.075,.19,.23), float3(.01,.045,.078), smoothstep(0,.33, depth));
                water += glow * .11 + fleck * float3(.42,.25,.12);
                water += waves * .025 * smoothstep(0,.02, depth);
                float3 color = lerp(water, sky, smoothstep(horizon-.002,horizon+.003,y));
                float2 p = i.uv * aspect * 17 + float2(t * .055, -t * .11);
                float2 cell = floor(p);
                float r = hash(cell);
                float2 spot = frac(p) - lerp(.18,.82,float2(r,hash(cell + 17)));
                float mote = exp(-dot(spot,spot)*900) * (.6 + .4 * sin(t *.85 + r * 40));
                color += mote * step(.79,r) * float3(.49,.66,.5) * (1 - y * .66);
                return half4(color, 1);
            }
            ENDHLSL
        }
    }
}
