// FFXU (lane R7, shadows): the main light's real-time shadow for the classic shaders, Remastered look only.
// Under the global keyword FFXU_SHADOWS (ShadowSettings turns it on with Shadows Low or High, never in Classic);
// without it every function here is a constant 1 and the classic shaders draw exactly what they drew before.
#ifndef FFXU_SHADOWS_INCLUDED
#define FFXU_SHADOWS_INCLUDED
#if FFXU_SHADOW_CASTER
    // the ShadowCaster pass: the classic vertex (skinning, cloth, morphs) moved into the light's clip space with
    // URP's depth and normal biases (_LightDirection is set per light by URP's shadow pass)
    #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"
    float3 _LightDirection;
    float4 FfxuShadowCasterClip(float3 world, float3 normal)
    {
        float lenSq = dot(normal, normal);
        float3 n = lenSq > 1e-8 ? normal * rsqrt(lenSq) : _LightDirection;
        return ApplyShadowClamping(TransformWorldToHClip(ApplyShadowBias(world, n, _LightDirection)));
    }
    float3 FfxuMapShadow(float3 baked, float3 world, float3 normal) { return 1; }
    float FfxuKeyShadow(float3 world, float3 normal) { return 1; }
    float FfxuSunVisible(float3 world) { return 1; }
#elif FFXU_SHADOWS
    // URP's cascaded main-light shadow map, soft filtered (the asset's soft shadows are on in Low and High)
    #ifndef _MAIN_LIGHT_SHADOWS_CASCADE
    #define _MAIN_LIGHT_SHADOWS_CASCADE 1
    #endif
    #ifndef _SHADOWS_SOFT
    #define _SHADOWS_SOFT 1
    #endif
    #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"
    // x: the room's strength (0 none, 1 full), y: 1 while shadows are drawn
    float4 _FfxuShadow;
    // the light that casts: the direction towards it (world)
    float4 _FfxuShadowToLight;
    /// <summary>The shadow at a point: 1 lit, 0 in full shadow, faded out towards the shadow distance.</summary>
    float FfxuShadow(float3 world)
    {
        float s = MainLightRealtimeShadow(TransformWorldToShadowCoord(world));
        return lerp(s, 1, GetMainLightShadowFade(world));
    }
    /// <summary>
    /// The map's receive term: a factor for the baked colour. ClassicSurface applies Curve(x) ~= 2.1*x - 0.038 after
    /// this term, so pre-Curve luminance 0.04..0.26 spans dark indoor stone through daylight dirt while 0.45 is sunlit
    /// sand. Keeping a contact-shadow floor (0.55) ensures characters stay grounded on shaded, indoor and dusk floors
    /// without crushing near-black areas. Horizontal double-sided floors with inverted downward normals viewed from
    /// above (dot(n, view) < 0) flip upward to receive downward shadows, while ceilings, undersides viewed from below
    /// and vertical back-facing walls keep their baked shade.
    /// </summary>
    float3 FfxuMapShadow(float3 baked, float3 world, float3 normal)
    {
        if (_FfxuShadow.y < .5 || _FfxuShadow.x <= 0) return 1;
        float lum = dot(baked, float3(.299, .587, .114));
        float lit = lerp(.55, 1.0, smoothstep(.04, .26, lum));
        float3 n = dot(normal, normal) < 1e-8 ? _FfxuShadowToLight.xyz : normalize(normal);
        if (n.y < -.5 && dot(n, GetCameraPositionWS() - world) < 0) n = -n;
        float facing = saturate(dot(n, _FfxuShadowToLight.xyz) * 4 + .5);
        float k = _FfxuShadow.x * lit * facing * (1 - FfxuShadow(world));
        return 1 - k;
    }
    /// <summary>
    /// Lane B401: how much of the sun reaches a point (1 lit or shadows off, 0 in full shadow), without the room's
    /// strength: for light that only the sun gives (the glow through a backlit leaf), which a shadow puts out.
    /// </summary>
    float FfxuSunVisible(float3 world)
    {
        if (_FfxuShadow.y < .5 || _FfxuShadow.x <= 0) return 1;
        return FfxuShadow(world);
    }
    /// <summary>
    /// The characters' key light (light 0) under the shadow, by the room's strength. Lane B158: applies a
    /// receiver-side slope-scaled normal offset and grazing-angle fade so close-up high-detail faces do not
    /// self-shadow with diagonal shadow-map acne under B114's tight caster biases (0.14), without altering
    /// ground shadows cast onto maps.
    /// </summary>
    float FfxuKeyShadow(float3 world, float3 normal)
    {
        if (_FfxuShadow.y < .5 || _FfxuShadow.x <= 0) return 1;
        float3 n = dot(normal, normal) > 1e-8 ? normalize(normal) : _FfxuShadowToLight.xyz;
        float ndl = dot(n, _FfxuShadowToLight.xyz);
        float slope = sqrt(saturate(1 - ndl * ndl));
        float3 biased = world + n * (0.28 + 0.55 * slope) + _FfxuShadowToLight.xyz * 0.15;
        float facing = smoothstep(0.05, 0.35, ndl);
        return 1 - _FfxuShadow.x * facing * (1 - FfxuShadow(biased));
    }
#else
    float3 FfxuMapShadow(float3 baked, float3 world, float3 normal) { return 1; }
    float FfxuKeyShadow(float3 world, float3 normal) { return 1; }
    float FfxuSunVisible(float3 world) { return 1; }
#endif
#endif
