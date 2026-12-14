// FFXU (lane B57, blob-shadows): draw rule, character silhouette shape and decal box for soft ground shadows.
// Pure arithmetic (tested in EditMode).
#nullable enable
using System;
using System.Collections.Generic;
using UnityEngine;

namespace FFXU.Runtime.Looks
{
    /// <summary>
    /// Analytical soft-shadow body representation for one character: two animated feet (for grounded contact AO and
    /// leg capsules), pelvis, torso/shoulders, and head. All positions are in Unity world space; radii are in game
    /// units (a person is about 18 units tall).
    /// </summary>
    public readonly struct GroundShadowShape
    {
        public readonly Vector3 Root;
        public readonly float GroundY;
        public readonly float Height;
        public readonly Vector4 FootL;  // xyz = position, w = radius
        public readonly Vector4 FootR;  // xyz = position, w = radius
        public readonly Vector4 Pelvis; // xyz = position, w = radius
        public readonly Vector4 Torso;  // xyz = position, w = radius
        public readonly Vector4 Head;   // xyz = position, w = radius

        public GroundShadowShape(
            Vector3 root, float groundY, float height,
            Vector4 footL, Vector4 footR, Vector4 pelvis, Vector4 torso, Vector4 head)
        {
            Root = root;
            GroundY = groundY;
            Height = height;
            FootL = footL;
            FootR = footR;
            Pelvis = pelvis;
            Torso = torso;
            Head = head;
        }
    }

    /// <summary>An oriented decal volume box in world space and its inverse.</summary>
    public readonly struct GroundShadowBox
    {
        public readonly Matrix4x4 ToWorld;
        public readonly Matrix4x4 WorldToBox;
        public readonly Vector3 Center;
        public readonly Vector3 Size;

        public GroundShadowBox(Matrix4x4 toWorld, Matrix4x4 worldToBox, Vector3 center, Vector3 size)
        {
            ToWorld = toWorld;
            WorldToBox = worldToBox;
            Center = center;
            Size = size;
        }
    }

    /// <summary>
    /// Lane B83: indices into a character's skeleton for the small subset of bones that drive its ground shadow shape
    /// (feet, pelvis, torso, head, and crown), plus the body-width ratios measured once from the full skeleton.
    /// </summary>
    public readonly struct GroundShadowBoneSelection
    {
        public readonly bool Valid;
        public readonly int FootL;
        public readonly int FootR;
        public readonly int PelvisA, PelvisB;
        public readonly int TorsoA, TorsoB;
        public readonly int HeadA, HeadB;
        public readonly int Top;
        public readonly bool HasPelvisSpread;
        public readonly float PelvisRadiusRatio;
        public readonly bool HasTorsoSpread;
        public readonly float TorsoRadiusRatio;

        public GroundShadowBoneSelection(
            bool valid, int footL, int footR,
            int pelvisA, int pelvisB, int torsoA, int torsoB, int headA, int headB, int top,
            bool hasPelvisSpread, float pelvisRadiusRatio, bool hasTorsoSpread, float torsoRadiusRatio)
        {
            Valid = valid;
            FootL = footL;
            FootR = footR;
            PelvisA = pelvisA;
            PelvisB = pelvisB;
            TorsoA = torsoA;
            TorsoB = torsoB;
            HeadA = headA;
            HeadB = headB;
            Top = top;
            HasPelvisSpread = hasPelvisSpread;
            PelvisRadiusRatio = pelvisRadiusRatio;
            HasTorsoSpread = hasTorsoSpread;
            TorsoRadiusRatio = torsoRadiusRatio;
        }
    }

    /// <summary>
    /// Rules and geometry for FFXU's cheap soft character ground shadows: shown in Classic (regardless of the Shadows
    /// setting) and in Remastered while Shadows is Off; hidden in Remastered when Shadows is Low or High (real-time
    /// shadows take over) and whenever characters are hidden (<c>--hide-actors</c>, the developer-save sweep).
    /// </summary>
    public static class GroundShadowRule
    {
        public const int MaxCasters = 24;
        /// <summary>Stencil bits 0..5 reserved for per-caster floor/hybrid deduplication (1..63; 24 casters fit with headroom).</summary>
        public const int StencilSlotMask = 63;
        /// <summary>Stencil read mask for floor/hybrid deduplication: character bit 128 + slot bits 0..5, ignoring FfxuRoomFloor bit 64.</summary>
        public const int StencilReadMask = 128 | StencilSlotMask;
        public const float MaxDistance = 450f;
        public const float FadeStartDistance = 340f;
        public const float MinContactStrength = 0.26f;
        public const float MaxDirectionalStrength = 0.56f;
        public const float MoveRebuildEpsilonSq = 1e-4f;
        public const float TurnRebuildEpsilonSq = 1e-4f;
        public const float ScaleRebuildEpsilonSq = 1e-4f;
        public const float LightRebuildEpsilonSq = 1e-6f;

        /// <summary>
        /// Lane B83: whether a caster's shadow shape needs rebuilding this frame. Rebuilds on the first frame, on a
        /// new game update (<paramref name="currentDecoded"/>), when forced (e.g. a ragdoll override), or whenever the
        /// caster's root moved, turned, or scaled (keeping smooth 3D interpolation fluid between 30 Hz updates).
        /// Stationary casters on in-between frames reuse their cached shape with zero bone reads.
        /// </summary>
        public static bool ShouldRebuildShape(
            bool hasCachedShape,
            long cachedDecoded, long currentDecoded,
            Vector3 cachedRootPos, Vector3 currentRootPos,
            Vector3 cachedRootRight, Vector3 currentRootRight,
            Vector3 cachedRootScale, Vector3 currentRootScale,
            bool forceRebuild = false) =>
            ShouldRebuildShape(
                hasCachedShape, cachedDecoded, currentDecoded,
                cachedRootPos, currentRootPos,
                cachedRootRight, currentRootRight,
                Vector3.up, Vector3.up,
                cachedRootScale, currentRootScale,
                forceRebuild);

        /// <summary>
        /// Lane B83: full-orientation overload also checking <paramref name="currentRootUp"/> so pitch/roll rotations
        /// around local right (swimming, diving, flying fiends) still update smoothly between 30 Hz updates.
        /// </summary>
        public static bool ShouldRebuildShape(
            bool hasCachedShape,
            long cachedDecoded, long currentDecoded,
            Vector3 cachedRootPos, Vector3 currentRootPos,
            Vector3 cachedRootRight, Vector3 currentRootRight,
            Vector3 cachedRootUp, Vector3 currentRootUp,
            Vector3 cachedRootScale, Vector3 currentRootScale,
            bool forceRebuild = false)
        {
            if (!hasCachedShape || forceRebuild || cachedDecoded != currentDecoded) return true;
            if ((currentRootPos - cachedRootPos).sqrMagnitude > MoveRebuildEpsilonSq) return true;
            if ((currentRootRight - cachedRootRight).sqrMagnitude > TurnRebuildEpsilonSq) return true;
            if ((currentRootUp - cachedRootUp).sqrMagnitude > TurnRebuildEpsilonSq) return true;
            if ((currentRootScale - cachedRootScale).sqrMagnitude > ScaleRebuildEpsilonSq) return true;
            return false;
        }

        /// <summary>
        /// Lane B83: whether a caster's oriented decal volume box needs rebuilding this frame.
        /// </summary>
        public static bool ShouldRebuildBox(
            bool hasCachedBox, bool shapeRebuilt,
            Vector3 cachedLightTravel, Vector3 currentLightTravel)
        {
            if (!hasCachedBox || shapeRebuilt) return true;
            return (currentLightTravel - cachedLightTravel).sqrMagnitude > LightRebuildEpsilonSq;
        }

        /// <summary>
        /// Whether soft ground shadows should draw for a given look, Shadows setting and visibility flags.
        /// Classic always draws them (unless actors are hidden or explicitly disabled); Remastered draws them while
        /// Shadows is Off, or when real-time shadows request a fallback for a room without a clear key light.
        /// </summary>
        public static bool ShouldDraw(ShadowLevel setting, bool forceClassic, bool hideCharacters, bool forceDisabled = false) =>
            ShouldDraw(setting, forceClassic, hideCharacters, forceDisabled, realtimeFallback: false);

        /// <summary>
        /// Full overload including <paramref name="realtimeFallback"/> (lane B114: when Remastered real-time shadows
        /// cannot read well in a room, B57 soft ground shadows draw under characters in that room instead of nothing).
        /// </summary>
        public static bool ShouldDraw(
            ShadowLevel setting, bool forceClassic, bool hideCharacters, bool forceDisabled, bool realtimeFallback)
        {
            if (hideCharacters || forceDisabled) return false;
            if (ShadowSettings.Effective((int)setting, forceClassic) == ShadowLevel.Off) return true;
            return realtimeFallback;
        }

        /// <summary>
        /// Lane B352: chooses how soft ground shadows project onto the floor for the current room.
        /// Normal 3D rooms (and Classic flat 2D rooms) draw depth-projected volume boxes (<paramref name="drawBoxes"/>).
        /// Rebuilt 2D rooms intentionally do not write their walk-mesh floor into <c>activeDepthTexture</c> (which would
        /// depth-clip 3D FXDR floor/water/cloud effects such as <c>sins00</c>, <c>mtgz03</c>, <c>znkd12</c>), so
        /// <see cref="GroundShadowView"/> draws onto the active walk-mesh floor directly (<paramref name="drawFloorMesh"/>),
        /// alongside volume boxes for any 3D map geometry in hybrid 3D+2D rooms.
        /// </summary>
        public static void ProjectionTargets(bool rebuiltHasActiveFloor, bool has3DMap, out bool drawBoxes, out bool drawFloorMesh)
        {
            drawFloorMesh = rebuiltHasActiveFloor;
            drawBoxes = !rebuiltHasActiveFloor || has3DMap;
        }

        /// <summary>
        /// B352 review: per-caster stencil slot reference (1..63) used with <c>ReadMask 191</c>, <c>WriteMask 63</c>,
        /// <c>Comp Greater</c>, <c>Pass Replace</c> so overlapping walk-mesh skirts and hybrid 3D+2D box+floor pairs
        /// shade each pixel at most once per caster while always rejecting characters (bit 128) and never touching
        /// <c>FfxuRoomFloor</c>'s bit 64.
        /// </summary>
        public static int CasterStencilRef(int casterIndex)
        {
            int slot = casterIndex + 1;
            if (slot < 1) return 1;
            if (slot > StencilSlotMask) return StencilSlotMask;
            return slot;
        }

        /// <summary>
        /// Evaluates the GPU stencil test <c>(casterRef &amp; StencilReadMask) &gt; (existingStencil &amp; StencilReadMask)</c>
        /// used by <c>GroundShadowHybridBox</c> and <c>GroundShadowFloor</c>.
        /// </summary>
        public static bool StencilPasses(byte existingStencil, int casterRef) =>
            (casterRef & StencilReadMask) > (existingStencil & StencilReadMask);

        /// <summary>
        /// Whether a snapshot actor is an independent ground-shadow caster: party (0), monster (1), NPC (2), or
        /// aeon (3), shown, visible, unattached (not a weapon bound to a holder's bone), and carrying a model.
        /// </summary>
        public static bool ShouldCast(byte actorKind, bool shown, float alpha, byte hidden, short parent, string? model) =>
            shown && alpha > 0.01f && hidden == 0 && parent < 0 && actorKind <= 3 && !string.IsNullOrEmpty(model);

        /// <summary>
        /// Directional cast-shadow strength and ambient foot-contact strength from the room's <see cref="ShadowLight"/>.
        /// Bright outdoor rooms get a clear directional shadow; dim interiors and night rooms soften the cast shadow
        /// while keeping a subtle contact shadow under the feet so characters never look detached from the floor.
        /// </summary>
        public static void RoomStrengths(ShadowLight light, out float directional, out float contact)
        {
            float s = float.IsFinite(light.Strength) ? Mathf.Clamp01(light.Strength) : 0f;
            directional = Mathf.Clamp(s, 0f, MaxDirectionalStrength);
            contact = Mathf.Clamp(Mathf.Max(s * 0.88f, MinContactStrength), 0f, 0.52f);
        }

        /// <summary>Distance fade (1 near the camera, smoothly 0 at <see cref="MaxDistance"/>).</summary>
        public static float DistanceFade(float distance)
        {
            if (!float.IsFinite(distance) || distance >= MaxDistance) return 0f;
            if (distance <= FadeStartDistance) return 1f;
            float t = (distance - FadeStartDistance) / (MaxDistance - FadeStartDistance);
            return 1f - t * t * (3f - 2f * t);
        }

        /// <summary>
        /// Extracts an analytical 5-part body shape from a character's posed bone positions in world space.
        /// Falls back cleanly to <paramref name="fallbackBounds"/> (or standard humanoid proportions) when the
        /// character has no skeleton or too few valid bones.
        /// </summary>
        public static GroundShadowShape BuildShape(
            Vector3 rootPos, Vector3 rootRight, IReadOnlyList<Vector3>? bonePositions, Bounds? fallbackBounds = null)
        {
            float groundY = rootPos.y;
            Vector3 right = new Vector3(rootRight.x, 0f, rootRight.z);
            right = right.sqrMagnitude > 1e-6f ? right.normalized : Vector3.right;

            float maxY = groundY;
            float minBoneY = float.PositiveInfinity;
            int validBones = 0;

            if (bonePositions != null)
            {
                for (int i = 0; i < bonePositions.Count; i++)
                {
                    var p = bonePositions[i];
                    if (!IsFinite(p)) continue;
                    // Ignore distant unposed/outlier bones far away from the actor's root.
                    if ((p - rootPos).sqrMagnitude > 80f * 80f) continue;
                    if (p.y > maxY) maxY = p.y;
                    if (p.y < minBoneY) minBoneY = p.y;
                    validBones++;
                }
            }

            float height;
            if (validBones >= 4 && maxY > groundY + 1.5f)
            {
                height = Mathf.Clamp(maxY - groundY, 4f, 80f);
            }
            else if (fallbackBounds is { } b && b.size.y > 0.5f && IsFinite(b.center) && IsFinite(b.size))
            {
                height = Mathf.Clamp(b.max.y - groundY, 4f, 80f);
                if (height < 4f) height = Mathf.Clamp(b.size.y, 4f, 80f);
            }
            else
            {
                height = 17.5f;
            }

            // If all valid bones sit slightly below rootPos.y (e.g. a crouch or sloped-floor offset), lower groundY slightly.
            if (validBones >= 4 && minBoneY < groundY && minBoneY > groundY - 2.5f)
                groundY = minBoneY;

            // Default proportions (used when a slice has no bones).
            float footSpread = Mathf.Clamp(height * 0.085f, 0.8f, 3.5f);
            Vector3 footLPos = new Vector3(rootPos.x - right.x * footSpread, groundY + 0.4f, rootPos.z - right.z * footSpread);
            Vector3 footRPos = new Vector3(rootPos.x + right.x * footSpread, groundY + 0.4f, rootPos.z + right.z * footSpread);
            Vector3 pelvisPos = new Vector3(rootPos.x, groundY + height * 0.48f, rootPos.z);
            Vector3 torsoPos = new Vector3(rootPos.x, groundY + height * 0.74f, rootPos.z);
            Vector3 headPos = new Vector3(rootPos.x, groundY + height * 0.90f, rootPos.z);

            float rFoot = Mathf.Clamp(height * 0.105f, 1.15f, 4.5f);
            float rPelvis = Mathf.Clamp(height * 0.125f, 1.35f, 6.0f);
            float rTorso = Mathf.Clamp(height * 0.145f, 1.6f, 7.5f);
            float rHead = Mathf.Clamp(height * 0.085f, 0.95f, 4.0f);

            if (validBones >= 4 && bonePositions != null)
            {
                float footCutY = groundY + height * 0.28f;
                float pelvisLo = groundY + height * 0.34f, pelvisHi = groundY + height * 0.58f;
                float torsoLo = groundY + height * 0.58f, torsoHi = groundY + height * 0.84f;
                float headLo = groundY + height * 0.84f;

                bool hasL = false, hasR = false;
                float bestLY = float.PositiveInfinity, bestRY = float.PositiveInfinity;
                Vector3 bestL = footLPos, bestR = footRPos;

                Vector3 pelvisSum = Vector3.zero, torsoSum = Vector3.zero, headSum = Vector3.zero;
                int pelvisCount = 0, torsoCount = 0, headCount = 0;
                float pelvisSpreadSq = 0f, torsoSpreadSq = 0f;

                for (int i = 0; i < bonePositions.Count; i++)
                {
                    var p = bonePositions[i];
                    if (!IsFinite(p) || (p - rootPos).sqrMagnitude > 80f * 80f) continue;

                    if (p.y <= footCutY)
                    {
                        float side = (p.x - rootPos.x) * right.x + (p.z - rootPos.z) * right.z;
                        if (side < 0f)
                        {
                            if (p.y < bestLY) { bestLY = p.y; bestL = p; hasL = true; }
                        }
                        else
                        {
                            if (p.y < bestRY) { bestRY = p.y; bestR = p; hasR = true; }
                        }
                    }

                    if (p.y >= pelvisLo && p.y <= pelvisHi)
                    {
                        pelvisSum += p;
                        pelvisCount++;
                    }
                    else if (p.y > torsoLo && p.y <= torsoHi)
                    {
                        torsoSum += p;
                        torsoCount++;
                    }
                    else if (p.y > headLo)
                    {
                        headSum += p;
                        headCount++;
                    }
                }

                if (hasL) footLPos = bestL;
                if (hasR) footRPos = bestR;
                if (hasL && !hasR) footRPos = new Vector3(2f * rootPos.x - bestL.x, bestL.y, 2f * rootPos.z - bestL.z);
                else if (hasR && !hasL) footLPos = new Vector3(2f * rootPos.x - bestR.x, bestR.y, 2f * rootPos.z - bestR.z);

                if (pelvisCount > 0) pelvisPos = pelvisSum / pelvisCount;
                if (torsoCount > 0) torsoPos = torsoSum / torsoCount;
                if (headCount > 0) headPos = headSum / headCount;

                // Measure horizontal spread around pelvis and torso so wider characters/monsters get wider shadows.
                for (int i = 0; i < bonePositions.Count; i++)
                {
                    var p = bonePositions[i];
                    if (!IsFinite(p) || (p - rootPos).sqrMagnitude > 80f * 80f) continue;
                    if (p.y >= pelvisLo && p.y <= pelvisHi)
                    {
                        float dx = p.x - pelvisPos.x, dz = p.z - pelvisPos.z;
                        float d2 = dx * dx + dz * dz;
                        if (d2 > pelvisSpreadSq) pelvisSpreadSq = d2;
                    }
                    else if (p.y > torsoLo && p.y <= torsoHi)
                    {
                        float dx = p.x - torsoPos.x, dz = p.z - torsoPos.z;
                        float d2 = dx * dx + dz * dz;
                        if (d2 > torsoSpreadSq) torsoSpreadSq = d2;
                    }
                }

                if (pelvisSpreadSq > 0.25f)
                    rPelvis = Mathf.Clamp(Mathf.Sqrt(pelvisSpreadSq) * 0.55f, height * 0.105f, height * 0.26f);
                if (torsoSpreadSq > 0.25f)
                    rTorso = Mathf.Clamp(Mathf.Sqrt(torsoSpreadSq) * 0.52f, height * 0.125f, height * 0.30f);
            }
            else if (fallbackBounds is { } b && IsFinite(b.size) && b.size.x > 0.2f && b.size.z > 0.2f)
            {
                float rHoriz = Mathf.Clamp(Mathf.Max(b.extents.x, b.extents.z) * 0.65f, 1.2f, height * 0.35f);
                rPelvis = rHoriz * 0.9f;
                rTorso = rHoriz;
                rFoot = Mathf.Clamp(rHoriz * 0.7f, 1.1f, 4.5f);
            }

            return new GroundShadowShape(
                rootPos, groundY, height,
                new Vector4(footLPos.x, footLPos.y, footLPos.z, rFoot),
                new Vector4(footRPos.x, footRPos.y, footRPos.z, rFoot),
                new Vector4(pelvisPos.x, pelvisPos.y, pelvisPos.z, rPelvis),
                new Vector4(torsoPos.x, torsoPos.y, torsoPos.z, rTorso),
                new Vector4(headPos.x, headPos.y, headPos.z, rHead));
        }

        /// <summary>
        /// Computes a tight world-space oriented bounding box enclosing the character's footprint and its projected
        /// directional shadow along <paramref name="lightTravel"/> (unit vector pointing down along the light).
        /// </summary>
        public static GroundShadowBox BuildBox(GroundShadowShape shape, Vector3 lightTravel)
        {
            Vector3 travel = lightTravel.sqrMagnitude > 1e-8f && IsFinite(lightTravel)
                ? lightTravel.normalized
                : ShadowRule.FromAngles(ShadowRule.DefaultElevation, ShadowRule.DefaultBearing);
            if (travel.y > -0.25f) travel = ShadowRule.FromAngles(ShadowRule.DefaultElevation, ShadowRule.DefaultBearing);

            float downY = Mathf.Max(-travel.y, 0.35f);
            Vector3 horiz = new Vector3(travel.x, 0f, travel.z);
            float horizLen = horiz.magnitude;
            Vector3 castDir = horizLen > 1e-4f ? horiz / horizLen : Vector3.forward;

            // Horizontal shadow throw of the character's top plus slope allowance.
            float throwLen = shape.Height * (horizLen / downY);
            float maxRadius = Mathf.Max(Mathf.Max(shape.Torso.w, shape.Pelvis.w), Mathf.Max(shape.FootL.w, shape.FootR.w));
            float penumbraMargin = 2.0f + shape.Height * 0.22f;

            float backMargin = maxRadius + 3.2f;
            float frontMargin = throwLen + maxRadius + penumbraMargin;
            float length = backMargin + frontMargin;
            float width = 2f * (maxRadius + penumbraMargin + 1.5f);

            float reachDown = Mathf.Max(shape.Height * 0.45f, 7.5f);
            float reachUp = Mathf.Max(shape.Height * 0.24f, 4.5f);
            float boxHeight = reachDown + reachUp;

            float forwardShift = (frontMargin - backMargin) * 0.5f;
            float centerY = shape.GroundY + (reachUp - reachDown) * 0.5f;
            Vector3 center = new Vector3(
                shape.Root.x + castDir.x * forwardShift,
                centerY,
                shape.Root.z + castDir.z * forwardShift);
            Vector3 size = new Vector3(width, boxHeight, length);

            Quaternion rot = Quaternion.LookRotation(castDir, Vector3.up);
            Matrix4x4 toWorld = Matrix4x4.TRS(center, rot, size);
            return new GroundShadowBox(toWorld, toWorld.inverse, center, size);
        }

        /// <summary>
        /// Lane B83: picks the small subset of skeleton bone indices (feet, pelvis, torso, head, crown) and horizontal
        /// body-width ratios once per character model so subsequent frames only read 5-8 transforms.
        /// </summary>
        public static GroundShadowBoneSelection SelectSampledBones(
            Vector3 rootPos, Vector3 rootRight, IReadOnlyList<Vector3>? bonePositions)
        {
            if (bonePositions == null || bonePositions.Count < 4) return default;

            float groundY = rootPos.y;
            Vector3 right = new Vector3(rootRight.x, 0f, rootRight.z);
            right = right.sqrMagnitude > 1e-6f ? right.normalized : Vector3.right;

            float maxY = groundY;
            float minBoneY = float.PositiveInfinity;
            int topIdx = -1;
            int validBones = 0;

            for (int i = 0; i < bonePositions.Count; i++)
            {
                var p = bonePositions[i];
                if (!IsValidBone(rootPos, p)) continue;
                if (p.y > maxY) { maxY = p.y; topIdx = i; }
                if (p.y < minBoneY) minBoneY = p.y;
                validBones++;
            }

            if (validBones < 4 || maxY <= groundY + 1.5f) return default;

            float height = Mathf.Clamp(maxY - groundY, 4f, 80f);
            if (minBoneY < groundY && minBoneY > groundY - 2.5f)
                groundY = minBoneY;

            float footCutY = groundY + height * 0.28f;
            float pelvisLo = groundY + height * 0.34f, pelvisHi = groundY + height * 0.58f;
            float torsoLo = groundY + height * 0.58f, torsoHi = groundY + height * 0.84f;
            float headLo = groundY + height * 0.84f;

            int footLIdx = -1, footRIdx = -1;
            float bestLY = float.PositiveInfinity, bestRY = float.PositiveInfinity;

            Vector3 pelvisSum = Vector3.zero, torsoSum = Vector3.zero, headSum = Vector3.zero;
            int pelvisCount = 0, torsoCount = 0, headCount = 0;

            for (int i = 0; i < bonePositions.Count; i++)
            {
                var p = bonePositions[i];
                if (!IsValidBone(rootPos, p)) continue;

                if (p.y <= footCutY)
                {
                    float side = (p.x - rootPos.x) * right.x + (p.z - rootPos.z) * right.z;
                    if (side < 0f)
                    {
                        if (p.y < bestLY) { bestLY = p.y; footLIdx = i; }
                    }
                    else
                    {
                        if (p.y < bestRY) { bestRY = p.y; footRIdx = i; }
                    }
                }

                if (p.y >= pelvisLo && p.y <= pelvisHi) { pelvisSum += p; pelvisCount++; }
                else if (p.y > torsoLo && p.y <= torsoHi) { torsoSum += p; torsoCount++; }
                else if (p.y > headLo) { headSum += p; headCount++; }
            }

            Vector3 pelvisPos = pelvisCount > 0 ? pelvisSum / pelvisCount : new Vector3(rootPos.x, groundY + height * 0.48f, rootPos.z);
            Vector3 torsoPos = torsoCount > 0 ? torsoSum / torsoCount : new Vector3(rootPos.x, groundY + height * 0.74f, rootPos.z);
            Vector3 headPos = headCount > 0 ? headSum / headCount : new Vector3(rootPos.x, groundY + height * 0.90f, rootPos.z);

            float pelvisSpreadSq = 0f, torsoSpreadSq = 0f;
            int pelvisA = -1, torsoA = -1, headA = -1;
            float pelvisBestD2 = float.PositiveInfinity, torsoBestD2 = float.PositiveInfinity, headBestD2 = float.PositiveInfinity;

            for (int i = 0; i < bonePositions.Count; i++)
            {
                var p = bonePositions[i];
                if (!IsValidBone(rootPos, p)) continue;

                if (p.y >= pelvisLo && p.y <= pelvisHi)
                {
                    float dx = p.x - pelvisPos.x, dz = p.z - pelvisPos.z;
                    float h2 = dx * dx + dz * dz;
                    if (h2 > pelvisSpreadSq) pelvisSpreadSq = h2;
                    float d2 = (p - pelvisPos).sqrMagnitude;
                    if (d2 < pelvisBestD2) { pelvisBestD2 = d2; pelvisA = i; }
                }
                else if (p.y > torsoLo && p.y <= torsoHi)
                {
                    float dx = p.x - torsoPos.x, dz = p.z - torsoPos.z;
                    float h2 = dx * dx + dz * dz;
                    if (h2 > torsoSpreadSq) torsoSpreadSq = h2;
                    float d2 = (p - torsoPos).sqrMagnitude;
                    if (d2 < torsoBestD2) { torsoBestD2 = d2; torsoA = i; }
                }
                else if (p.y > headLo)
                {
                    float d2 = (p - headPos).sqrMagnitude;
                    if (d2 < headBestD2) { headBestD2 = d2; headA = i; }
                }
            }

            // If the closest single bone sits off-center (e.g. left/right shoulder with no midline spine bone in band),
            // pair it with a second bone in the same band whose midpoint matches the centroid.
            int pelvisB = PickBalanceBone(rootPos, bonePositions, pelvisLo, pelvisHi, true, pelvisA, pelvisPos, pelvisBestD2);
            int torsoB = PickBalanceBone(rootPos, bonePositions, torsoLo, torsoHi, false, torsoA, torsoPos, torsoBestD2);
            int headB = PickBalanceBone(rootPos, bonePositions, headLo, float.PositiveInfinity, false, headA, headPos, headBestD2);

            bool hasPelvisSpread = pelvisSpreadSq > 0.25f;
            bool hasTorsoSpread = torsoSpreadSq > 0.25f;
            float pelvisRatio = hasPelvisSpread ? Mathf.Clamp(Mathf.Sqrt(pelvisSpreadSq) * 0.55f, height * 0.105f, height * 0.26f) / height : 0f;
            float torsoRatio = hasTorsoSpread ? Mathf.Clamp(Mathf.Sqrt(torsoSpreadSq) * 0.52f, height * 0.125f, height * 0.30f) / height : 0f;

            return new GroundShadowBoneSelection(
                valid: true, footLIdx, footRIdx,
                pelvisA, pelvisB, torsoA, torsoB, headA, headB, topIdx,
                hasPelvisSpread, pelvisRatio, hasTorsoSpread, torsoRatio);
        }

        private static int PickBalanceBone(
            Vector3 rootPos, IReadOnlyList<Vector3> bonePositions,
            float loY, float hiY, bool inclusiveLo, int primaryIdx, Vector3 centroid, float primaryDistSq)
        {
            if (primaryIdx < 0 || primaryDistSq <= 0.25f) return -1;
            var primary = bonePositions[primaryIdx];
            int bestIdx = -1;
            float bestMidSq = primaryDistSq * 0.75f;
            for (int i = 0; i < bonePositions.Count; i++)
            {
                if (i == primaryIdx) continue;
                var p = bonePositions[i];
                if (!IsValidBone(rootPos, p)) continue;
                bool inBand = inclusiveLo ? (p.y >= loY && p.y <= hiY) : (p.y > loY && p.y <= hiY);
                if (!inBand) continue;
                var mid = (primary + p) * 0.5f;
                float d2 = (mid - centroid).sqrMagnitude;
                if (d2 < bestMidSq) { bestMidSq = d2; bestIdx = i; }
            }
            return bestIdx;
        }

        /// <summary>
        /// Lane B83: builds the analytical 5-part body shape directly from the small set of sampled bone world positions
        /// selected by <see cref="SelectSampledBones"/> (O(1) arithmetic, zero list allocations).
        /// </summary>
        public static GroundShadowShape BuildShapeFromSampled(
            Vector3 rootPos, Vector3 rootRight,
            in GroundShadowBoneSelection selection,
            bool hasFootL, Vector3 footL,
            bool hasFootR, Vector3 footR,
            bool hasPelvis, Vector3 pelvis,
            bool hasTorso, Vector3 torso,
            bool hasHead, Vector3 head,
            bool hasTop, Vector3 top)
        {
            float groundY = rootPos.y;
            Vector3 right = new Vector3(rootRight.x, 0f, rootRight.z);
            right = right.sqrMagnitude > 1e-6f ? right.normalized : Vector3.right;

            hasFootL = hasFootL && IsValidBone(rootPos, footL);
            hasFootR = hasFootR && IsValidBone(rootPos, footR);
            hasPelvis = hasPelvis && IsValidBone(rootPos, pelvis);
            hasTorso = hasTorso && IsValidBone(rootPos, torso);
            hasHead = hasHead && IsValidBone(rootPos, head);
            hasTop = hasTop && IsValidBone(rootPos, top);

            float maxY = groundY;
            float minBoneY = float.PositiveInfinity;
            if (hasFootL) { if (footL.y > maxY) maxY = footL.y; if (footL.y < minBoneY) minBoneY = footL.y; }
            if (hasFootR) { if (footR.y > maxY) maxY = footR.y; if (footR.y < minBoneY) minBoneY = footR.y; }
            if (hasPelvis) { if (pelvis.y > maxY) maxY = pelvis.y; if (pelvis.y < minBoneY) minBoneY = pelvis.y; }
            if (hasTorso) { if (torso.y > maxY) maxY = torso.y; if (torso.y < minBoneY) minBoneY = torso.y; }
            if (hasHead) { if (head.y > maxY) maxY = head.y; if (head.y < minBoneY) minBoneY = head.y; }
            if (hasTop) { if (top.y > maxY) maxY = top.y; if (top.y < minBoneY) minBoneY = top.y; }

            float height = maxY > groundY + 1.5f ? Mathf.Clamp(maxY - groundY, 4f, 80f) : 17.5f;
            if (minBoneY < groundY && minBoneY > groundY - 2.5f)
                groundY = minBoneY;

            float footSpread = Mathf.Clamp(height * 0.085f, 0.8f, 3.5f);
            Vector3 footLPos = new Vector3(rootPos.x - right.x * footSpread, groundY + 0.4f, rootPos.z - right.z * footSpread);
            Vector3 footRPos = new Vector3(rootPos.x + right.x * footSpread, groundY + 0.4f, rootPos.z + right.z * footSpread);
            Vector3 pelvisPos = hasPelvis ? pelvis : new Vector3(rootPos.x, groundY + height * 0.48f, rootPos.z);
            Vector3 torsoPos = hasTorso ? torso : new Vector3(rootPos.x, groundY + height * 0.74f, rootPos.z);
            Vector3 headPos = hasHead ? head : new Vector3(rootPos.x, groundY + height * 0.90f, rootPos.z);

            if (hasFootL) footLPos = footL;
            if (hasFootR) footRPos = footR;
            if (hasFootL && !hasFootR) footRPos = new Vector3(2f * rootPos.x - footL.x, footL.y, 2f * rootPos.z - footL.z);
            else if (hasFootR && !hasFootL) footLPos = new Vector3(2f * rootPos.x - footR.x, footR.y, 2f * rootPos.z - footR.z);

            float rFoot = Mathf.Clamp(height * 0.105f, 1.15f, 4.5f);
            float rPelvis = selection.HasPelvisSpread
                ? Mathf.Clamp(height * selection.PelvisRadiusRatio, height * 0.105f, height * 0.26f)
                : Mathf.Clamp(height * 0.125f, 1.35f, 6.0f);
            float rTorso = selection.HasTorsoSpread
                ? Mathf.Clamp(height * selection.TorsoRadiusRatio, height * 0.125f, height * 0.30f)
                : Mathf.Clamp(height * 0.145f, 1.6f, 7.5f);
            float rHead = Mathf.Clamp(height * 0.085f, 0.95f, 4.0f);

            return new GroundShadowShape(
                rootPos, groundY, height,
                new Vector4(footLPos.x, footLPos.y, footLPos.z, rFoot),
                new Vector4(footRPos.x, footRPos.y, footRPos.z, rFoot),
                new Vector4(pelvisPos.x, pelvisPos.y, pelvisPos.z, rPelvis),
                new Vector4(torsoPos.x, torsoPos.y, torsoPos.z, rTorso),
                new Vector4(headPos.x, headPos.y, headPos.z, rHead));
        }

        internal static bool IsValidBone(Vector3 rootPos, Vector3 p) => IsFinite(p) && (p - rootPos).sqrMagnitude <= 80f * 80f;

        private static bool IsFinite(Vector3 v) => float.IsFinite(v.x) && float.IsFinite(v.y) && float.IsFinite(v.z);
    }
}
