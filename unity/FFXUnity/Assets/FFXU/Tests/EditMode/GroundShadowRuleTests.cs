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

            // Remastered draws soft ground shadows ONLY while Shadows is Off.
            Assert.IsTrue(GroundShadowRule.ShouldDraw(ShadowLevel.Off, forceClassic: false, hideCharacters: false));
            Assert.IsFalse(GroundShadowRule.ShouldDraw(ShadowLevel.Low, forceClassic: false, hideCharacters: false));
            Assert.IsFalse(GroundShadowRule.ShouldDraw(ShadowLevel.High, forceClassic: false, hideCharacters: false));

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
    }
}
