// FFXU (lane B57, blob-shadows): soft depth-projected character ground shadows for Classic and Remastered (Shadows Off).
// One oriented volume box per visible nearby character, drawn before transparents into the active colour target while
// reading the scene depth buffer to conform seamlessly to sloped/uneven ground. Analytical multi-capsule projection
// along the room's key light plus animated foot-contact AO: no extra render targets, no shadow-map pass, no grey disc.
Shader "FFXU/Look/GroundShadow"
{
    Properties
    {
        [HideInInspector] _GSStencilRef("Caster stencil ref (bits 0..5)", Float) = 1
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Transparent" }
        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

        // Per-character (MaterialPropertyBlock)
        float4x4 _GSWorldToBox;
        float4 _GSRoot;   // xyz = character root/ground point, w = groundY
        float4 _GSFootL;  // xyz = left foot world pos, w = radius
        float4 _GSFootR;  // xyz = right foot world pos, w = radius
        float4 _GSPelvis; // xyz = pelvis world pos, w = radius
        float4 _GSTorso;  // xyz = torso/shoulders world pos, w = radius
        float4 _GSHead;   // xyz = head world pos, w = radius
        float4 _GSParams; // x = directionalStrength, y = contactStrength, z = actorFade, w = height

        // Per-frame globals
        float4 _GSToLight;        // xyz = unit vector pointing UP towards the room's key light
        float4 _FfxuRoomPainting; // logical clip-space painting bounds for rebuilt 2D room floor projection (lane B352)
        float _ffx_linear_out;    // 0: ClassicPost gamma UNorm target; 1: linear target
        TEXTURE2D_FLOAT(_FfxuSceneDepth);

        struct Attributes { float3 positionOS : POSITION; };
        struct Varyings { float4 positionCS : SV_POSITION; float3 positionWS : TEXCOORD0; };

        struct FloorAttributes { float3 positionOS : POSITION; float3 normalOS : NORMAL; float4 color : COLOR; };
        struct FloorVaryings
        {
            float4 positionCS : SV_POSITION;
            float3 positionWS : TEXCOORD0;
            float3 positionDS : TEXCOORD1;
            float3 normalWS : TEXCOORD2;
            float3 ndcw : TEXCOORD3;
            float edgeAlpha : TEXCOORD4;
        };

        Varyings Vert(Attributes v)
        {
            Varyings o;
            o.positionWS = TransformObjectToWorld(v.positionOS);
            o.positionCS = TransformWorldToHClip(o.positionWS);
            return o;
        }

        FloorVaryings VertFloor(FloorAttributes v)
        {
            FloorVaryings o;
            o.positionWS = TransformObjectToWorld(v.positionOS);
            o.positionDS = mul(_GSWorldToBox, float4(o.positionWS, 1.0)).xyz;
            o.normalWS = TransformObjectToWorldNormal(v.normalOS);
            o.positionCS = TransformWorldToHClip(o.positionWS);
            o.ndcw = float3(o.positionCS.x * sign(UNITY_MATRIX_P[0][0]), o.positionCS.y * sign(UNITY_MATRIX_P[1][1]), o.positionCS.w);
            o.edgeAlpha = v.color.a;
            return o;
        }

        // Reconstruct the opaque scene point behind this pixel using only the depth rows of UNITY_MATRIX_VP
        // (matches FfxuFootprint.shader: immune to platform Y-flip differences between Vulkan and OpenGL).
        float3 ScenePoint(Varyings i, out bool valid)
        {
            float depth = LOAD_TEXTURE2D(_FfxuSceneDepth, int2(i.positionCS.xy)).r;
        #if UNITY_REVERSED_Z
            valid = depth > 1e-6;
        #else
            valid = depth < (1.0 - 1e-6);
            depth = lerp(UNITY_NEAR_CLIP_VALUE, 1.0, depth);
        #endif
            float3 eye = GetCameraPositionWS();
            float4 a = mul(UNITY_MATRIX_VP, float4(eye, 1.0));
            float4 b = mul(UNITY_MATRIX_VP, float4(i.positionWS, 1.0));
            float denom = (b.z - a.z) - depth * (b.w - a.w);
            if (abs(denom) < 1e-7)
            {
                valid = false;
                return eye;
            }
            float t = (depth * a.w - a.z) / denom;
            if (t <= 0.0) valid = false;
            return eye + (i.positionWS - eye) * t;
        }

        // Analytical soft shadow from a tapered capsule (A, rA) -> (B, rB) cast along unit ray L (pointing to light).
        // Penumbra widens naturally with height t along the ray, giving tight shadows near the ankles and soft
        // feathered edges further out from the torso and head.
        float CapsuleShadow(float3 P, float3 L, float3 A, float3 B, float rA, float rB, float sunTan)
        {
            float3 ab = B - A;
            float3 pa = A - P;
            float abDotAb = max(dot(ab, ab), 1e-5);
            float lDotAb = dot(L, ab);
            float paDotL = dot(pa, L);
            float paDotAb = dot(pa, ab);
            float denom = max(abDotAb - lDotAb * lDotAb, 1e-5);
            float s = clamp((lDotAb * paDotL - paDotAb) / denom, 0.0, 1.0);
            float3 q = A + ab * s;
            float t = dot(q - P, L);
            if (t <= 0.20) return 0.0;

            float3 perp = (q - P) - L * t;
            float dist = length(perp);
            float radius = lerp(rA, rB, s);
            float penumbra = 0.55 + t * sunTan;
            float occ = 1.0 - smoothstep(radius - penumbra * 0.45, radius + penumbra * 0.90, dist);
            float above = smoothstep(0.20, 1.05, t);
            float atten = 1.0 / (1.0 + t * 0.020);
            return occ * above * atten;
        }

        // Analytical soft shadow from a sphere (C, r) cast along unit ray L (used for the head).
        float SphereShadow(float3 P, float3 L, float3 C, float r, float sunTan)
        {
            float3 pc = C - P;
            float t = dot(pc, L);
            if (t <= 0.25) return 0.0;
            float3 perp = pc - L * t;
            float dist = length(perp);
            float penumbra = 0.60 + t * sunTan;
            float occ = 1.0 - smoothstep(r - penumbra * 0.40, r + penumbra * 0.95, dist);
            float above = smoothstep(0.25, 1.20, t);
            float atten = 1.0 / (1.0 + t * 0.022);
            return occ * above * atten;
        }

        // Grounded contact ambient occlusion directly beneath each foot: tight and crisp when planted, softly
        // spreading and lightening as the foot lifts during a stride.
        float FootContact(float3 P, float4 foot, float groundY)
        {
            float2 d = P.xz - foot.xz;
            float lift = max(foot.y - groundY, 0.0);
            float rad = foot.w * (0.95 + lift * 0.14);
            float fall = exp(-dot(d, d) / max(rad * rad, 0.35));
            float liftFade = 1.0 / (1.0 + lift * 0.28);
            float yFade = 1.0 - smoothstep(1.0, 3.0, abs(P.y - groundY));
            return fall * liftFade * yFade;
        }

        half4 ShadeGroundShadow(float3 positionWS, float3 positionDS, float upFacing, float extraMask)
        {
            clip(0.5 - Max3(abs(positionDS.x), abs(positionDS.y), abs(positionDS.z)));

            float groundY = _GSRoot.w;
            // Slope-aware body-rejection cone: right at the character's feet, anything >0.45 units above groundY
            // is the character's own boot/leg (rejected); further away, uphill ground slopes up to ~33 deg still pass.
            float distRootXZ = length(positionWS.xz - _GSRoot.xz);
            float maxGroundY = groundY + 0.45 + distRootXZ * 0.65;
            float bodyReject = 1.0 - smoothstep(maxGroundY, maxGroundY + 0.65, positionWS.y);

            float mask = upFacing * bodyReject * _GSParams.z * extraMask;
            // Softly fade near the decal box walls so no hard rectangular clip ever shows.
            float edgeFade = saturate((0.5 - Max3(abs(positionDS.x), abs(positionDS.y), abs(positionDS.z))) * 10.0);
            mask *= edgeFade;
            clip(mask - 0.002);

            float3 L = _GSToLight.xyz;
            const float sunTan = 0.125;

            // Two legs + torso + head: max-combine avoids joint double-darkening while preserving a real humanoid silhouette.
            float legL = CapsuleShadow(positionWS, L, _GSFootL.xyz, _GSPelvis.xyz, _GSFootL.w * 0.62, _GSPelvis.w * 0.80, sunTan);
            float legR = CapsuleShadow(positionWS, L, _GSFootR.xyz, _GSPelvis.xyz, _GSFootR.w * 0.62, _GSPelvis.w * 0.80, sunTan);
            float torso = CapsuleShadow(positionWS, L, _GSPelvis.xyz, _GSTorso.xyz, _GSPelvis.w * 0.92, _GSTorso.w, sunTan);
            float head = SphereShadow(positionWS, L, _GSHead.xyz, _GSHead.w, sunTan);
            float body = max(max(legL, legR), max(torso, head));

            // Grounded contact AO under both boots + a soft central stance fill between the feet.
            float contactL = FootContact(positionWS, _GSFootL, groundY);
            float contactR = FootContact(positionWS, _GSFootR, groundY);
            float contact = max(contactL, contactR);

            // Combine directional cast shadow with subtle deeper contact darkening right under the soles.
            float dirTerm = body * _GSParams.x;
            float contactTerm = contact * _GSParams.y;
            float shadow = saturate(max(dirTerm, contactTerm) + min(dirTerm, contactTerm) * 0.22) * mask;
            clip(shadow - 0.002);

            // Subtle cool-ambient shadow tint so sunlit sand stays warm and shaded rather than flat grey.
            float3 shadowTint = float3(0.05, 0.07, 0.12);
            float3 mult = 1.0 - shadow * (1.0 - shadowTint);
            if (_ffx_linear_out > 0.5) mult = pow(max(mult, 0.0), 2.2);
            return half4(mult, 1.0);
        }

        half4 Frag(Varyings i) : SV_Target
        {
            bool valid;
            float3 positionWS = ScenePoint(i, valid);

            // Compute screen-space surface normal BEFORE any clip/discard so 2x2 quad derivatives stay clean.
            float3 dpdx = ddx(positionWS);
            float3 dpdy = ddy(positionWS);
            float3 crossN = cross(dpdy, dpdx);
            float crossLen = length(crossN);
            // Reject vertical surfaces (legs, boots, walls, cliffs) while keeping flat & sloped floors up to ~55 deg.
            float upFacing = crossLen > 1e-7 ? smoothstep(0.30, 0.62, abs(crossN.y) / crossLen) : 1.0;

            if (!valid) discard;
            float3 positionDS = mul(_GSWorldToBox, float4(positionWS, 1.0)).xyz;
            return ShadeGroundShadow(positionWS, positionDS, upFacing, 1.0);
        }

        half4 FragFloor(FloorVaryings i) : SV_Target
        {
            // Early-out outside the caster's decal box before painting bounds, skirt fade, and normal math.
            clip(0.5 - Max3(abs(i.positionDS.x), abs(i.positionDS.y), abs(i.positionDS.z)));
            float2 ndc = i.ndcw.xy / i.ndcw.z;
            clip(float4(ndc.x - _FfxuRoomPainting.x, _FfxuRoomPainting.y - ndc.x, ndc.y - _FfxuRoomPainting.z, _FfxuRoomPainting.w - ndc.y));
            float skirt = smoothstep(0.0, 1.0, i.edgeAlpha);
            clip(skirt - 0.001);
            float3 n = normalize(i.normalWS);
            float upFacing = smoothstep(0.30, 0.62, abs(n.y));
            return ShadeGroundShadow(i.positionWS, i.positionDS, upFacing, skirt);
        }
        ENDHLSL

        Pass
        {
            Name "GroundShadow"
            // Multiplicative darkening: out = dst * src. Preserves the ground's texture and warmth while shading naturally.
            Blend Zero SrcColor
            // Render back faces so the shadow stays visible even when the camera is inside the volume box.
            Cull Front
            ZTest Always
            ZWrite Off
            ColorMask RGB
            // lane B185: reject pixels marked as character geometry (stencil bit 128 from ClassicCharacter / ClassicCloth)
            // so ground shadows never bleed onto swimming, crouched or uphill-overlapped character bodies.
            Stencil
            {
                Ref 0
                ReadMask 128
                Comp Equal
            }

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma target 3.5
            ENDHLSL
        }

        Pass
        {
            Name "GroundShadowNoStencil"
            // Fallback pass when URP does not provide a separate _CameraDepthTexture alongside activeDepthTexture.
            Blend Zero SrcColor
            Cull Front
            ZTest Always
            ZWrite Off
            ColorMask RGB

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma target 3.5
            ENDHLSL
        }

        Pass
        {
            Name "GroundShadowFloor"
            // Lane B352 + review: direct walk-mesh floor projection for rebuilt 2D rooms so FfxuRoomFloor never writes
            // depth into activeDepthTexture (preserving 3D FXDR water/cloud/caustic effects). Matches FfxuRoomFloor's
            // Offset 1, 1 so character boots, foreground planes, and coplanar 3D map floors win depth.
            // Per-caster stencil deduplication in bits 0..5 (1..24) rejects overlapping walk-mesh skirts and pixels
            // already shaded by GroundShadowHybridBox, always rejects characters (bit 128), and ignores bit 64.
            Blend Zero SrcColor
            Cull Off
            ZTest LEqual
            ZWrite Off
            Offset 1, 1
            ColorMask RGB
            Stencil
            {
                Ref [_GSStencilRef]
                ReadMask 191
                WriteMask 63
                Comp Greater
                Pass Replace
            }

            HLSLPROGRAM
            #pragma vertex VertFloor
            #pragma fragment FragFloor
            #pragma target 3.5
            ENDHLSL
        }

        Pass
        {
            Name "GroundShadowHybridBox"
            // B352 review: depth-projected box pass for hybrid 3D+2D rebuilt rooms. Stamps the caster's stencil slot
            // (bits 0..5) on shaded 3D-map pixels so the following GroundShadowFloor pass never double-darkens where
            // a coarse walk-mesh sits above coplanar 3D map geometry.
            Blend Zero SrcColor
            Cull Front
            ZTest Always
            ZWrite Off
            ColorMask RGB
            Stencil
            {
                Ref [_GSStencilRef]
                ReadMask 191
                WriteMask 63
                Comp Greater
                Pass Replace
            }

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma target 3.5
            ENDHLSL
        }
    }
    Fallback Off
}
