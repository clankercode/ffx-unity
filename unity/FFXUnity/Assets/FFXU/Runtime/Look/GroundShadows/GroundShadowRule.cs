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
    /// Rules and geometry for FFXU's cheap soft character ground shadows: shown in Classic (regardless of the Shadows
    /// setting) and in Remastered while Shadows is Off; hidden in Remastered when Shadows is Low or High (real-time
    /// shadows take over) and whenever characters are hidden (<c>--hide-actors</c>, the developer-save sweep).
    /// </summary>
    public static class GroundShadowRule
    {
        public const int MaxCasters = 24;
        public const float MaxDistance = 450f;
        public const float FadeStartDistance = 340f;
        public const float MinContactStrength = 0.26f;
        public const float MaxDirectionalStrength = 0.56f;

        /// <summary>
        /// Whether soft ground shadows should draw for a given look, Shadows setting and visibility flags.
        /// Classic always draws them (unless actors are hidden or explicitly disabled); Remastered draws them only
        /// while Shadows is Off.
        /// </summary>
        public static bool ShouldDraw(ShadowLevel setting, bool forceClassic, bool hideCharacters, bool forceDisabled = false)
        {
            if (hideCharacters || forceDisabled) return false;
            return ShadowSettings.Effective((int)setting, forceClassic) == ShadowLevel.Off;
        }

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

        private static bool IsFinite(Vector3 v) => float.IsFinite(v.x) && float.IsFinite(v.y) && float.IsFinite(v.z);
    }
}
