// Lane B501 (map-fog-walls): the fog of war as a volume, not a screen veil. One top quad covers the room's
// bounding box at its highest point (the mask fades the reveal, so the B397 animation and both looks work
// unchanged), and MapFog.BuildVolumeWalls fills a mesh with vertical walls along every edge where a revealed
// cell meets an unrevealed one, down to the room's lowest point — so a tilted or side-on map hides the whole
// unrevealed column instead of showing cut-away geometry. Writes the fog to the aux target too: w = NEGATIVE
// mist strength (top: -(1-fogVis)·.85, walls: -1 = opaque), so the composite fades the ink by the mist, the
// walk layer knows fog stands in front, and the census can tell "fog covers at more than half strength"
// (w < -.5) from thin mist or nearer room geometry (w > -.5), which must not count as a hidden corridor.
// Round 2: both the top and the walls mask by the pixel's point on the GROUND plane (NDC unprojected through
// _MapFogClipToPlane, as the old B371/B397 screen veil did), never by the fragment's own world xz — the walls
// span the room's full height, so from an oblique or top pose (omeg00, omeg01) their faces sit over revealed
// ground far away in xz and painted right over the revealed corridor. The top also keeps the veil's everywhere
// noise (no flat slab) at the veil's .85 strength, and the walls carry the same noisy fog shading, fading down.
// Round 3: that ground-plane point comes from the pixel's NDC. Interpolating the NDC perspective-correctly
// buried the corridor at every oblique pose, and deriving it from TransformWorldToHClip was also wrong: the
// offscreen pass sets the RAW projection as UNITY_MATRIX_VP while the rasterizer places pixels with the GPU
// projection (a y flip apart on render targets), so the interpolated ndc came out y-mirrored against the
// pixel it actually covered — right at top-down pitch by symmetry, tens of metres off at oblique pitches.
// The fix (see Frag): the ndc comes from SV_POSITION and the shared _MapViewport, exactly as the census
// self-test computes it, so shader and census can never disagree about where a pixel's ground is.
Shader "Hidden/FFXU/Map/Fog"
{
    Properties
    {
        _Side("0 top, 1 wall", Float) = 0
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" }
        HLSLINCLUDE
        #pragma target 3.5
        #define FFXU_MAP_FOG
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "../MapCommon.hlsl"
        CBUFFER_START(UnityPerMaterial)
        float _Side;
        CBUFFER_END
        // lane B501 census diagnosis (--map-fog-walls=...-diag): a global, not a material property — 1 makes the
        // volume draw without its discards, tinting every fragment by what its own ground lookup saw
        float _MapFogDiag;
        struct Attributes { float3 p : POSITION; float3 n : NORMAL; float2 uv : TEXCOORD0; };
        // the ground point needs no vertex-side varying: the fragment reconstructs its own ndc from
        // SV_POSITION (the pixel's screen position) and the shared viewport, so it matches the census
        // self-test's pixel formula exactly and never depends on a projection convention
        struct Varyings { float4 clip : SV_POSITION; float3 world : TEXCOORD0; float3 normal : TEXCOORD1; float2 uv : TEXCOORD2; float4 colour : COLOR; float v : TEXCOORD3; };
        struct Targets { float4 colour : SV_Target0; float4 aux : SV_Target1; };
        Varyings Vert(Attributes i)
        {
            Varyings o;
            o.world = TransformObjectToWorld(i.p);
            o.clip = TransformWorldToHClip(o.world);
            o.normal = TransformObjectToWorldNormal(i.n);
            o.uv = i.uv;
            o.v = i.uv.y;
            o.colour = 1;
            return o;
        }
        Targets Frag(Varyings i)
        {
            float3 mist = MapLinear(float3(.036, .088, .114)), edge = MapLinear(float3(.110, .215, .240));
            Targets o;
            // the pixel's ndc, computed exactly the way the census self-test computes it (SV_POSITION is the
            // pixel's own screen position; _MapViewport is the same rect both sides sample) — not from
            // TransformWorldToHClip, whose raw projection is y-mirrored against the GPU projection the
            // rasterizer actually places pixels with on render targets
            float2 ndc = float2(2 * (i.clip.x - _MapViewport.x) / _MapViewport.z - 1,
                                2 * (i.clip.y - _MapViewport.y) / _MapViewport.w - 1);
            float3 gwp = mul((float3x3)_MapFogClipToPlane, float3(ndc, 1));
            float2 groundXZ = gwp.xy / (abs(gwp.z) > 1e-5 ? gwp.z : 1e-5);
            float reveal = MapFogReveal(groundXZ);
            float fogVis = MapFogVisibility(reveal);
            if (_MapFogDiag > .5)
            {
                // diagnosis 4 (EditMode tests run -nographics, no MRT): the ndc proof rides on the colour
                // target alone — R/G = the shader's own ndc, B = clip.w (a covered pixel has B > 0)
                if (_MapFogDiag > 1.5)
                {
                    o.colour = float4(ndc, i.clip.w, 1);
                    o.aux = float4(0, 0, 0, 0);
                    return o;
                }
                // census diagnosis: never discard. R = the shader's own reveal sample at the pixel's ground
                // point (grey = revealed, dark = unrevealed), G/B = the grid-cell fracs of that ground xz
                // (40-unit banding, so a displaced lookup shows as shifted bands); the census still runs so
                // the leak mask's green (census-revealed ground under fog) can be compared pixel for pixel
                o.colour = float4(saturate(reveal), frac(groundXZ.x / 40), frac(-groundXZ.y / 40), 1);
                // diagnosis 3: the aux carries the shader's own interpolated ndc (raw, no clamp — the aux target
                // is half float) plus clip.w; the census unprojects both through the SAME _MapFogClipToPlane it
                // builds itself, so a shader/census ground disagreement is now attributable to the ndc alone
                o.aux = float4(ndc, i.clip.w, _Side < .5 ? -(1 - fogVis) * .85 : -1);
                return o;
            }
            if (_Side < .5)
            {
                // the top: the ground's reveal mask, so Classic stays crisp and Remastered feathers, and the
                // corridor under YOU is never covered at any pose; the veil's everywhere noise at its .85 strength
                if (fogVis > .98) discard;
                float noise = MapFogVeilNoise(groundXZ);
                float3 tone = MapLinear(lerp(float3(.036, .088, .114), float3(.088, .175, .205), noise));
                tone = lerp(tone, edge, 4 * fogVis * (1 - fogVis) * (.14 + .12 * noise));
                o.colour = float4(tone, (1 - fogVis) * .85);
                o.aux = float4(MapOctEncode(normalize(i.normal)), i.clip.w, -(1 - fogVis) * .85);
                return o;
            }
            // a wall: the same noisy fog shading, fading toward the bottom; gone wherever the ground beneath is
            // revealed, so its face can never bury the corridor from a tilted or side-on view
            if (fogVis > MAP_FOG_WALL_CLEAR) discard;
            float noise = MapFogVeilNoise(groundXZ + float2(0, i.world.y * .11));
            float3 tone = MapLinear(lerp(float3(.036, .088, .114), float3(.088, .175, .205), noise)) * lerp(.62, 1, i.v);
            o.colour = float4(tone, 1);
            o.aux = float4(MapOctEncode(normalize(i.normal)), i.clip.w, -1);
            return o;
        }
        ENDHLSL
        Pass
        {
            Cull Off ZTest LEqual ZWrite On
            Blend 0 SrcAlpha OneMinusSrcAlpha, One Zero
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            ENDHLSL
        }
    }
}
