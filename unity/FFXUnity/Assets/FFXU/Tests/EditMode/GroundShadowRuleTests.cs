// FFXU (lane B57, blob-shadows): draw rule, caster filtering, shape extraction and decal box tests.
using System.Collections.Generic;
using FFXU.Runtime.Looks;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests.EditMode
{
    public class GroundShadowRuleTests
    {
        [Test]
        public void DrawRuleMatchesLookAndShadowsSetting()
        {
            // Classic always draws soft ground shadows regardless of the Shadows setting.
            Assert.IsTrue(GroundShadowRule.ShouldDraw(ShadowLevel.Off, forceClassic: true, hideCharacters: false));
            Assert.IsTrue(GroundShadowRule.ShouldDraw(ShadowLevel.Low, forceClassic: true, hideCharacters: false));
            Assert.IsTrue(GroundShadowRule.ShouldDraw(ShadowLevel.High, forceClassic: true, hideCharacters: false));

            // Remastered draws soft ground shadows while Shadows is Off, or when real-time shadows request fallback.
            Assert.IsTrue(GroundShadowRule.ShouldDraw(ShadowLevel.Off, forceClassic: false, hideCharacters: false));
            Assert.IsFalse(GroundShadowRule.ShouldDraw(ShadowLevel.Low, forceClassic: false, hideCharacters: false));
            Assert.IsFalse(GroundShadowRule.ShouldDraw(ShadowLevel.High, forceClassic: false, hideCharacters: false));
            Assert.IsTrue(GroundShadowRule.ShouldDraw(ShadowLevel.Low, forceClassic: false, hideCharacters: false, forceDisabled: false, realtimeFallback: true));
            Assert.IsTrue(GroundShadowRule.ShouldDraw(ShadowLevel.High, forceClassic: false, hideCharacters: false, forceDisabled: false, realtimeFallback: true));
            Assert.IsFalse(GroundShadowRule.ShouldDraw(ShadowLevel.High, forceClassic: false, hideCharacters: true, forceDisabled: false, realtimeFallback: true));
            Assert.IsFalse(GroundShadowRule.ShouldDraw(ShadowLevel.High, forceClassic: false, hideCharacters: false, forceDisabled: true, realtimeFallback: true));

            // Hidden actors (--hide-actors, map-only sweep) and explicit disable suppress ground shadows in every look.
            Assert.IsFalse(GroundShadowRule.ShouldDraw(ShadowLevel.Off, forceClassic: true, hideCharacters: true));
            Assert.IsFalse(GroundShadowRule.ShouldDraw(ShadowLevel.Off, forceClassic: false, hideCharacters: true));
            Assert.IsFalse(GroundShadowRule.ShouldDraw(ShadowLevel.Off, forceClassic: true, hideCharacters: false, forceDisabled: true));
            Assert.IsFalse(GroundShadowRule.ShouldDraw(ShadowLevel.Off, forceClassic: false, hideCharacters: false, forceDisabled: true));
        }

        [Test]
        public void CasterEligibilityFiltersKindsVisibilityAndAttachments()
        {
            // Party (0), monster (1), NPC (2), aeon (3) are eligible when shown, visible, unattached with a model.
            for (byte kind = 0; kind <= 3; kind++)
                Assert.IsTrue(GroundShadowRule.ShouldCast(kind, shown: true, alpha: 1f, hidden: 0, parent: -1, model: "c001"));

            // Weapons (4), field objects (5), skeletons (6) are excluded.
            Assert.IsFalse(GroundShadowRule.ShouldCast(4, shown: true, alpha: 1f, hidden: 0, parent: -1, model: "w001"));
            Assert.IsFalse(GroundShadowRule.ShouldCast(5, shown: true, alpha: 1f, hidden: 0, parent: -1, model: "f001"));
            Assert.IsFalse(GroundShadowRule.ShouldCast(6, shown: true, alpha: 1f, hidden: 0, parent: -1, model: "k001"));

            // Attached actors, hidden, faded or unnamed models are excluded.
            Assert.IsFalse(GroundShadowRule.ShouldCast(0, shown: true, alpha: 1f, hidden: 0, parent: 2, model: "c001"));
            Assert.IsFalse(GroundShadowRule.ShouldCast(0, shown: false, alpha: 1f, hidden: 0, parent: -1, model: "c001"));
            Assert.IsFalse(GroundShadowRule.ShouldCast(0, shown: true, alpha: 0f, hidden: 0, parent: -1, model: "c001"));
            Assert.IsFalse(GroundShadowRule.ShouldCast(0, shown: true, alpha: 1f, hidden: 1, parent: -1, model: "c001"));
            Assert.IsFalse(GroundShadowRule.ShouldCast(0, shown: true, alpha: 1f, hidden: 0, parent: -1, model: ""));
            Assert.IsFalse(GroundShadowRule.ShouldCast(0, shown: true, alpha: 1f, hidden: 0, parent: -1, model: null));
        }

        [Test]
        public void ShapeExtractsAnimatedFeetAndBodyFromPosedBones()
        {
            var root = new Vector3(10f, 2f, 20f);
            // Walking pose: left foot forward & planted, right foot back & lifted slightly.
            var bones = new List<Vector3>
            {
                new Vector3(8.8f, 2.3f, 22.5f),   // left foot (planted, forward)
                new Vector3(11.3f, 3.6f, 18.2f),  // right foot (lifted, trailing)
                new Vector3(10.0f, 10.5f, 20.1f), // pelvis
                new Vector3(8.0f, 14.5f, 20.0f),  // left shoulder
                new Vector3(12.0f, 14.5f, 20.0f), // right shoulder
                new Vector3(10.0f, 18.5f, 20.2f), // head
                new Vector3(float.NaN, 0f, 0f),   // non-finite bone ignored
                new Vector3(500f, 500f, 500f),    // far outlier ignored
            };

            var shape = GroundShadowRule.BuildShape(root, Vector3.right, bones);
            Assert.That(shape.GroundY, Is.EqualTo(2f).Within(1e-4f));
            Assert.That(shape.Height, Is.EqualTo(16.5f).Within(1e-3f));
            Assert.That(Vector3.Distance(new Vector3(shape.FootL.x, shape.FootL.y, shape.FootL.z), bones[0]), Is.LessThan(1e-3f));
            Assert.That(Vector3.Distance(new Vector3(shape.FootR.x, shape.FootR.y, shape.FootR.z), bones[1]), Is.LessThan(1e-3f));
            Assert.That(shape.Torso.y, Is.GreaterThan(shape.Pelvis.y));
            Assert.That(shape.Head.y, Is.GreaterThan(shape.Torso.y));
            Assert.That(shape.Torso.w, Is.GreaterThan(1.5f));
        }

        [Test]
        public void ShapeFallsBackCleanlyWithoutBones()
        {
            var root = new Vector3(0f, 5f, 0f);
            var bounds = new Bounds(new Vector3(0f, 25f, 0f), new Vector3(14f, 40f, 14f));
            var shape = GroundShadowRule.BuildShape(root, Vector3.right, null, bounds);
            Assert.That(shape.Height, Is.EqualTo(40f).Within(1e-3f));
            Assert.That(shape.Torso.w, Is.GreaterThan(3f));
            Assert.That(shape.FootL.x, Is.LessThan(shape.FootR.x));
        }

        [Test]
        public void DecalBoxCoversFootprintAndCastShadowTipWithInvertibleMatrix()
        {
            var root = new Vector3(5f, 1f, -3f);
            var shape = GroundShadowRule.BuildShape(root, Vector3.right, null);
            var travel = ShadowRule.FromAngles(50f, 90f); // travelling +x and down
            var box = GroundShadowRule.BuildBox(shape, travel);

            Assert.That(box.Size.x, Is.GreaterThan(5f));
            Assert.That(box.Size.y, Is.GreaterThan(8f));
            Assert.That(box.Size.z, Is.GreaterThan(15f));

            // Both the feet and the projected head tip on the ground plane must lie inside [-0.5, 0.5]^3.
            Vector3 footLocal = box.WorldToBox.MultiplyPoint3x4(root);
            Assert.That(Mathf.Abs(footLocal.x), Is.LessThan(0.5f));
            Assert.That(Mathf.Abs(footLocal.y), Is.LessThan(0.5f));
            Assert.That(Mathf.Abs(footLocal.z), Is.LessThan(0.5f));

            float throwDist = shape.Height / Mathf.Tan(50f * Mathf.Deg2Rad);
            Vector3 tip = root + Vector3.right * throwDist;
            Vector3 tipLocal = box.WorldToBox.MultiplyPoint3x4(tip);
            Assert.That(Mathf.Abs(tipLocal.x), Is.LessThan(0.5f));
            Assert.That(Mathf.Abs(tipLocal.y), Is.LessThan(0.5f));
            Assert.That(Mathf.Abs(tipLocal.z), Is.LessThan(0.5f));
        }

        [Test]
        public void RoomStrengthsAndDistanceFadeStayBounded()
        {
            var sunny = new ShadowLight(ShadowRule.FromAngles(55f, 35f), ShadowRule.MaxStrength);
            GroundShadowRule.RoomStrengths(sunny, out float sunDir, out float sunContact);
            Assert.That(sunDir, Is.GreaterThan(0.45f));
            Assert.That(sunContact, Is.GreaterThan(0.35f));

            var dark = new ShadowLight(ShadowRule.FromAngles(45f, 0f), 0f);
            GroundShadowRule.RoomStrengths(dark, out float darkDir, out float darkContact);
            Assert.That(darkDir, Is.EqualTo(0f));
            Assert.That(darkContact, Is.EqualTo(GroundShadowRule.MinContactStrength).Within(1e-4f));

            Assert.That(GroundShadowRule.DistanceFade(0f), Is.EqualTo(1f));
            Assert.That(GroundShadowRule.DistanceFade(GroundShadowRule.FadeStartDistance), Is.EqualTo(1f));
            Assert.That(GroundShadowRule.DistanceFade((GroundShadowRule.FadeStartDistance + GroundShadowRule.MaxDistance) * 0.5f),
                Is.EqualTo(0.5f).Within(1e-3f));
            Assert.That(GroundShadowRule.DistanceFade(GroundShadowRule.MaxDistance), Is.EqualTo(0f));
            Assert.That(GroundShadowRule.DistanceFade(float.NaN), Is.EqualTo(0f));
        }

        [Test]
        public void RebuildRuleRebuildsOnUpdateOrMoveAndReusesOtherwise()
        {
            var pos = new Vector3(10f, 2f, 20f);
            var right = Vector3.right;
            var scale = Vector3.one;

            // Uncached always rebuilds.
            Assert.IsTrue(GroundShadowRule.ShouldRebuildShape(
                hasCachedShape: false, 5, 5, pos, pos, right, right, scale, scale));

            // Same update, same root pose: reuse cached shape.
            Assert.IsFalse(GroundShadowRule.ShouldRebuildShape(
                hasCachedShape: true, 5, 5, pos, pos, right, right, scale, scale));

            // Sub-millimetre jitter stays within epsilon: still reuses.
            Assert.IsFalse(GroundShadowRule.ShouldRebuildShape(
                hasCachedShape: true, 5, 5, pos, pos + new Vector3(0.002f, 0f, 0f), right, right, scale, scale));

            // New game update arrives: rebuild.
            Assert.IsTrue(GroundShadowRule.ShouldRebuildShape(
                hasCachedShape: true, 5, 6, pos, pos, right, right, scale, scale));

            // Same update, caster moved smoothly between 30 Hz updates: rebuild.
            Assert.IsTrue(GroundShadowRule.ShouldRebuildShape(
                hasCachedShape: true, 5, 5, pos, pos + new Vector3(0.15f, 0f, 0f), right, right, scale, scale));

            // Same update, caster turned smoothly (yaw or pitch around local right): rebuild.
            Assert.IsTrue(GroundShadowRule.ShouldRebuildShape(
                hasCachedShape: true, 5, 5, pos, pos, right, new Vector3(0.98f, 0f, 0.2f).normalized, Vector3.up, Vector3.up, scale, scale));
            Assert.IsTrue(GroundShadowRule.ShouldRebuildShape(
                hasCachedShape: true, 5, 5, pos, pos, right, right, Vector3.up, new Vector3(0f, 0.98f, 0.2f).normalized, scale, scale),
                "pitch rotation around local right must still trigger rebuild");

            // Same update, caster scaled or forced (ragdoll): rebuild.
            Assert.IsTrue(GroundShadowRule.ShouldRebuildShape(
                hasCachedShape: true, 5, 5, pos, pos, right, right, Vector3.up, Vector3.up, scale, Vector3.one * 1.1f));
            Assert.IsTrue(GroundShadowRule.ShouldRebuildShape(
                hasCachedShape: true, 5, 5, pos, pos, right, right, Vector3.up, Vector3.up, scale, scale, forceRebuild: true));

            // Decal box reuses when shape did not rebuild and light did not move; rebuilds when either changes.
            var light = ShadowRule.FromAngles(55f, 35f);
            var shiftedLight = ShadowRule.FromAngles(55f, 40f);
            Assert.IsFalse(GroundShadowRule.ShouldRebuildBox(hasCachedBox: true, shapeRebuilt: false, light, light));
            Assert.IsTrue(GroundShadowRule.ShouldRebuildBox(hasCachedBox: false, shapeRebuilt: false, light, light));
            Assert.IsTrue(GroundShadowRule.ShouldRebuildBox(hasCachedBox: true, shapeRebuilt: true, light, light));
            Assert.IsTrue(GroundShadowRule.ShouldRebuildBox(hasCachedBox: true, shapeRebuilt: false, light, shiftedLight));
        }

        [Test]
        public void SampledBonesMatchFullSkeletonAcrossDiverseBodyShapes()
        {
            static void AssertMatches(string label, Vector3 root, List<Vector3> bones, float posTol, float radTol)
            {
                var full = GroundShadowRule.BuildShape(root, Vector3.right, bones);
                var sel = GroundShadowRule.SelectSampledBones(root, Vector3.right, bones);
                Assert.IsTrue(sel.Valid, $"{label}: expected valid selection");

                bool ReadPair(int a, int b, out Vector3 p)
                {
                    if (a >= 0 && b >= 0) { p = (bones[a] + bones[b]) * 0.5f; return true; }
                    if (a >= 0) { p = bones[a]; return true; }
                    if (b >= 0) { p = bones[b]; return true; }
                    p = default;
                    return false;
                }

                bool hasPelvis = ReadPair(sel.PelvisA, sel.PelvisB, out var pelvis);
                bool hasTorso = ReadPair(sel.TorsoA, sel.TorsoB, out var torso);
                bool hasHead = ReadPair(sel.HeadA, sel.HeadB, out var head);
                var sampled = GroundShadowRule.BuildShapeFromSampled(
                    root, Vector3.right, sel,
                    sel.FootL >= 0, sel.FootL >= 0 ? bones[sel.FootL] : default,
                    sel.FootR >= 0, sel.FootR >= 0 ? bones[sel.FootR] : default,
                    hasPelvis, pelvis, hasTorso, torso, hasHead, head,
                    sel.Top >= 0, sel.Top >= 0 ? bones[sel.Top] : default);

                Assert.That(sampled.GroundY, Is.EqualTo(full.GroundY).Within(0.05f), $"{label}: GroundY");
                Assert.That(sampled.Height, Is.EqualTo(full.Height).Within(0.05f), $"{label}: Height");
                Assert.That(Vector3.Distance(sampled.FootL, full.FootL), Is.LessThan(posTol), $"{label}: FootL pos");
                Assert.That(Vector3.Distance(sampled.FootR, full.FootR), Is.LessThan(posTol), $"{label}: FootR pos");
                Assert.That(Vector3.Distance(sampled.Pelvis, full.Pelvis), Is.LessThan(posTol), $"{label}: Pelvis pos");
                Assert.That(Vector3.Distance(sampled.Torso, full.Torso), Is.LessThan(posTol), $"{label}: Torso pos");
                Assert.That(Vector3.Distance(sampled.Head, full.Head), Is.LessThan(posTol), $"{label}: Head pos");
                Assert.That(sampled.Pelvis.w, Is.EqualTo(full.Pelvis.w).Within(radTol), $"{label}: Pelvis radius");
                Assert.That(sampled.Torso.w, Is.EqualTo(full.Torso.w).Within(radTol), $"{label}: Torso radius");
                Assert.That(sampled.Head.w, Is.EqualTo(full.Head.w).Within(radTol), $"{label}: Head radius");
            }

            // Kimahri: tall humanoid (~22 u) with broad shoulders and trailing tail.
            AssertMatches("Kimahri", Vector3.zero, new List<Vector3>
            {
                new Vector3(-1.8f, 0.3f, 0.6f), new Vector3(1.8f, 0.3f, -0.4f), // feet
                new Vector3(-1.4f, 5.5f, 0.2f), new Vector3(1.4f, 5.5f, -0.2f), // knees
                new Vector3(0.0f, 10.5f, 0.0f), new Vector3(0.0f, 9.2f, -4.5f), // pelvis + tail
                new Vector3(-3.6f, 16.5f, 0.1f), new Vector3(3.6f, 16.5f, 0.1f), // broad shoulders
                new Vector3(0.0f, 16.0f, 0.2f), // chest midline
                new Vector3(0.0f, 20.5f, 0.3f), new Vector3(0.0f, 22.0f, 0.3f), // head + horn
            }, posTol: 2.5f, radTol: 0.05f);

            // Chocobo: tall biped (~28 u) with long horizontal body and forward neck/head.
            AssertMatches("Chocobo", Vector3.zero, new List<Vector3>
            {
                new Vector3(-2.1f, 0.3f, 0.2f), new Vector3(2.1f, 0.3f, -0.2f), // talons
                new Vector3(-2.0f, 6.5f, -1.0f), new Vector3(2.0f, 6.5f, -1.0f), // knees
                new Vector3(0.0f, 12.5f, 0.0f), new Vector3(0.0f, 13.0f, -6.0f), new Vector3(0.0f, 13.0f, 5.5f), // body + tail + breast
                new Vector3(-2.5f, 17.5f, 1.5f), new Vector3(2.5f, 17.5f, 1.5f), // folded wings
                new Vector3(0.0f, 21.5f, 5.0f), // neck
                new Vector3(0.0f, 26.5f, 6.5f), new Vector3(0.0f, 28.0f, 8.0f), // head + beak
            }, posTol: 2.5f, radTol: 0.05f);

            // Tall winged fiend / Aeon (Garuda / Valefor-like, ~52 u tall, wide wingspan).
            AssertMatches("Aeon/TallFiend", Vector3.zero, new List<Vector3>
            {
                new Vector3(-3.5f, 4.0f, 0.0f), new Vector3(3.5f, 4.0f, 0.0f), // claws
                new Vector3(0.0f, 22.0f, -1.0f), new Vector3(-8.0f, 24.0f, -4.0f), new Vector3(8.0f, 24.0f, -4.0f), // lower body/tail
                new Vector3(0.0f, 36.0f, 0.5f), new Vector3(-22.0f, 38.0f, -1.0f), new Vector3(22.0f, 38.0f, -1.0f), // chest + wings
                new Vector3(0.0f, 47.0f, 2.0f), new Vector3(0.0f, 52.0f, 2.5f), // head + crest
            }, posTol: 3.5f, radTol: 0.05f);

            // Wide vehicle / machina (4 corners + chassis + turret, ~14 u tall, wide horizontal spread).
            AssertMatches("Vehicle/Machina", Vector3.zero, new List<Vector3>
            {
                new Vector3(-5.5f, 0.5f, 6.0f), new Vector3(5.5f, 0.5f, 6.0f),
                new Vector3(-5.5f, 0.5f, -6.0f), new Vector3(5.5f, 0.5f, -6.0f),
                new Vector3(-4.0f, 6.5f, 0.0f), new Vector3(4.0f, 6.5f, 0.0f),
                new Vector3(-3.0f, 10.0f, 0.0f), new Vector3(3.0f, 10.0f, 0.0f),
                new Vector3(0.0f, 13.5f, 0.0f),
            }, posTol: 1.5f, radTol: 0.05f);
        }

        [Test]
        public void SampledBonesMatchFullSkeletonBuildShape()
        {
            var root = new Vector3(10f, 2f, 20f);
            var bones = new List<Vector3>
            {
                new Vector3(8.8f, 2.3f, 22.5f),   // 0: left foot
                new Vector3(11.3f, 3.6f, 18.2f),  // 1: right foot
                new Vector3(10.0f, 10.5f, 20.1f), // 2: pelvis
                new Vector3(8.0f, 14.5f, 20.0f),  // 3: left shoulder (torso band, off-center)
                new Vector3(12.0f, 14.5f, 20.0f), // 4: right shoulder (torso band, off-center)
                new Vector3(10.0f, 18.5f, 20.2f), // 5: head / crown
                new Vector3(float.NaN, 0f, 0f),   // 6: invalid bone ignored
                new Vector3(500f, 500f, 500f),    // 7: far outlier ignored
            };

            var full = GroundShadowRule.BuildShape(root, Vector3.right, bones);
            var sel = GroundShadowRule.SelectSampledBones(root, Vector3.right, bones);
            Assert.IsTrue(sel.Valid);
            Assert.That(sel.FootL, Is.EqualTo(0));
            Assert.That(sel.FootR, Is.EqualTo(1));
            Assert.That(sel.PelvisA, Is.EqualTo(2));
            Assert.That(sel.PelvisB, Is.EqualTo(-1), "midline pelvis uses one bone");
            Assert.That(sel.TorsoA, Is.EqualTo(3).Or.EqualTo(4));
            Assert.That(sel.TorsoB, Is.EqualTo(3).Or.EqualTo(4), "symmetric shoulders pair up to stay centered");
            Assert.That(sel.TorsoA, Is.Not.EqualTo(sel.TorsoB));
            Assert.That(sel.HeadA, Is.EqualTo(5));
            Assert.That(sel.Top, Is.EqualTo(5));

            Vector3 torso = (bones[sel.TorsoA] + bones[sel.TorsoB]) * 0.5f;
            var sampled = GroundShadowRule.BuildShapeFromSampled(
                root, Vector3.right, sel,
                true, bones[sel.FootL], true, bones[sel.FootR],
                true, bones[sel.PelvisA], true, torso,
                true, bones[sel.HeadA], true, bones[sel.Top]);

            Assert.That(sampled.GroundY, Is.EqualTo(full.GroundY).Within(1e-4f));
            Assert.That(sampled.Height, Is.EqualTo(full.Height).Within(1e-3f));
            Assert.That(Vector4.Distance(sampled.FootL, full.FootL), Is.LessThan(1e-3f));
            Assert.That(Vector4.Distance(sampled.FootR, full.FootR), Is.LessThan(1e-3f));
            Assert.That(Vector4.Distance(sampled.Pelvis, full.Pelvis), Is.LessThan(1e-3f));
            Assert.That(Vector4.Distance(sampled.Torso, full.Torso), Is.LessThan(1e-3f));
            Assert.That(Vector4.Distance(sampled.Head, full.Head), Is.LessThan(1e-3f));
        }

        [Test]
        public void GroundShadowShaderProvidesDirectRebuiltFloorPass()
        {
            // Lane B352: because rebuilt 2D rooms no longer write walk-mesh FloorDepth into activeDepthTexture,
            // GroundShadowView (Shadows Off / fallback) projects onto the walk-mesh floor directly via GroundShadowFloor.
            var shader = Resources.Load<Shader>("FfxuGroundShadow");
            Assert.That(shader, Is.Not.Null);
            var mat = new Material(shader);
            try
            {
                Assert.That(mat.FindPass("GroundShadow"), Is.EqualTo(0));
                Assert.That(mat.FindPass("GroundShadowNoStencil"), Is.EqualTo(1));
                Assert.That(mat.FindPass("GroundShadowFloor"), Is.EqualTo(2),
                    "GroundShadowFloor pass must exist for rebuilt 2D room walk-mesh projection");
            }
            finally { Object.DestroyImmediate(mat); }
        }

        [Test]
        public void ProjectionTargetsRouteRebuiltTwoDFloorsDirectlyWithoutActiveFloorDepth()
        {
            // Pure 3D room: depth-projected boxes only.
            GroundShadowRule.ProjectionTargets(rebuiltHasActiveFloor: false, has3DMap: true, out bool boxes, out bool floor);
            Assert.IsTrue(boxes);
            Assert.IsFalse(floor);

            // Classic flat 2D room: depth-projected boxes only (no active walk-mesh floor).
            GroundShadowRule.ProjectionTargets(rebuiltHasActiveFloor: false, has3DMap: false, out boxes, out floor);
            Assert.IsTrue(boxes);
            Assert.IsFalse(floor);

            // 2D-only rebuilt room (sins00, kami01, znkd12): direct walk-mesh floor pass only.
            GroundShadowRule.ProjectionTargets(rebuiltHasActiveFloor: true, has3DMap: false, out boxes, out floor);
            Assert.IsFalse(boxes);
            Assert.IsTrue(floor);

            // Hybrid 3D+2D rebuilt room (luca04, lchb10, slik04): boxes for 3D geometry + floor pass for painted areas.
            GroundShadowRule.ProjectionTargets(rebuiltHasActiveFloor: true, has3DMap: true, out boxes, out floor);
            Assert.IsTrue(boxes);
            Assert.IsTrue(floor);
        }

        [Test]
        public void GroundShadowFloorAndHybridPassesDeduplicateOverlapsWithoutTouchingFloorShadowOrCharacterBits()
        {
            // B352 review: walk-mesh floors have overlapping mitered boundary skirts (RoomGeometry.Floor), and hybrid
            // 3D+2D rooms draw both boxes and floor mesh. Both passes must deduplicate per caster in stencil bits 0..5
            // (ReadMask 191 = 128 | 63, WriteMask 63, Comp Greater, Pass Replace) so overlapping skirts and hybrid
            // coplanar/raised walk-mesh faces never double-darken blobs, character bit 128 stays rejected, and
            // FfxuRoomFloor's bit 64 is neither read nor modified.
            var shader = Resources.Load<Shader>("FfxuGroundShadow");
            Assert.That(shader, Is.Not.Null);
            var mat = new Material(shader);
            try
            {
                Assert.That(mat.FindPass("GroundShadowHybridBox"), Is.EqualTo(3),
                    "GroundShadowHybridBox pass must exist to stamp per-caster stencil slots on hybrid 3D+2D floors");
                Assert.That(mat.HasProperty("_GSStencilRef"), Is.True,
                    "FfxuGroundShadow must expose _GSStencilRef for per-caster stencil slot deduplication");
            }
            finally { Object.DestroyImmediate(mat); }

            string shaderPath = System.IO.Path.Combine(Application.dataPath, "FFXU", "Runtime", "Look", "GroundShadows", "Resources", "FfxuGroundShadow.shader");
            string text = System.IO.File.ReadAllText(shaderPath);
            Assert.That(text, Does.Contain("Ref [_GSStencilRef]"));
            Assert.That(text, Does.Contain("ReadMask 191"));
            Assert.That(text, Does.Contain("WriteMask 63"));
            Assert.That(text, Does.Contain("Comp Greater"));
            Assert.That(text, Does.Contain("Pass Replace"));
        }

        [Test]
        public void CasterStencilSlotsRejectCharactersAndSelfOverlapsWhileIgnoringFloorShadowBit()
        {
            Assert.That(GroundShadowRule.MaxCasters, Is.LessThanOrEqualTo(GroundShadowRule.StencilSlotMask));
            Assert.That(GroundShadowRule.StencilSlotMask, Is.EqualTo(63));
            Assert.That(GroundShadowRule.StencilReadMask, Is.EqualTo(191));

            for (int i = 0; i < GroundShadowRule.MaxCasters; i++)
            {
                int slot = GroundShadowRule.CasterStencilRef(i);
                Assert.That(slot, Is.EqualTo(i + 1));

                // Fresh floor pixel (0) and FloorShadow-marked pixel (64) both pass first draw.
                Assert.IsTrue(GroundShadowRule.StencilPasses(0, slot));
                Assert.IsTrue(GroundShadowRule.StencilPasses(64, slot));

                // Same caster's overlapping skirt or hybrid floor after box (slot or 64|slot) is rejected.
                Assert.IsFalse(GroundShadowRule.StencilPasses((byte)slot, slot));
                Assert.IsFalse(GroundShadowRule.StencilPasses((byte)(64 | slot), slot));

                // Character pixels (bit 128, with any lower bits) are always rejected.
                Assert.IsFalse(GroundShadowRule.StencilPasses(128, slot));
                Assert.IsFalse(GroundShadowRule.StencilPasses((byte)(128 | 64), slot));
                Assert.IsFalse(GroundShadowRule.StencilPasses((byte)(128 | (slot - 1)), slot));

                // Previous caster's pixel passes the next caster.
                if (i > 0)
                {
                    int prev = GroundShadowRule.CasterStencilRef(i - 1);
                    Assert.IsTrue(GroundShadowRule.StencilPasses((byte)prev, slot));
                    Assert.IsTrue(GroundShadowRule.StencilPasses((byte)(64 | prev), slot));
                }
            }
        }
    }
}
