// FFXU (lane B146, follow-smooth): the followers' point is where the battler is drawn, not the game's newest update.
using FFXU.Api;
using FFXU.Runtime;
using FFXU.Runtime.UI.Battle;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests.EditMode
{
    public sealed class BattlerPointsTests
    {
        private const int Head = 3;

        /// <summary>A character at field (x, 0, z) whose element <see cref="Head"/> sits 20 field units over its root.</summary>
        private static Actor Make(float x, float z, float headUp = -20f)
        {
            var a = new Actor
            {
                Slot = 7, Id = 0x1001, Model = "m009", Drawn = true, Alpha = 1f, Position = new Vector3(x, 0, z),
                World = new float[] { 0.001f, 0, 0, 0, 0, 0.001f, 0, 0, 0, 0, 0.001f, 0, x, 0, z, 1 },
            };
            for (int i = 0; i <= Head; i++) a.Bones.Add(new Bone());
            // the bone's matrix: identity rotation, translation in model units (BonePoint scales by 1000 × 0.001)
            a.Bones[Head].Matrix = new float[] { 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, headUp, 0, 1 };
            return a;
        }

        private static Vector3 BoneOf(Actor a) => GameStateView.BonePoint(a.World, a.Bones[Head].Matrix);

        [Test]
        public void BlendedBoneCarriesTheGamePointBetweenUpdates()
        {
            var before = Make(0, 0);
            var now = Make(30, 0);
            var head = BoneOf(now) + new Vector3(0, 2, 0); // the game's point, 2 over the bone this update
            var at = BattlerPoints.Carry(now, before, .25f, Head, head, atBefore: false, drawn: false, default, default);
            var expected = Vector3.Lerp(BoneOf(before), BoneOf(now), .25f) + new Vector3(0, 2, 0);
            Assert.That(Vector3.Distance(at, expected), Is.LessThan(1e-4f), "a quarter of the way from the last update's bone");
            Assert.That(Vector3.Distance(at, head), Is.GreaterThan(1f), "not the newest update's point (the old, stepped follower)");
        }

        [Test]
        public void DrawnBoneWinsOverTheBlend()
        {
            var before = Make(0, 0);
            var now = Make(30, 0);
            var head = BoneOf(now) + new Vector3(0, 2, 0);
            var drawnBone = new Vector3(-3, 7, 11); // e.g. a ragdoll's or a retargeted model's own place
            var at = BattlerPoints.Carry(now, before, .25f, Head, head, false, drawn: true, drawnBone, default);
            Assert.That(Vector3.Distance(at, drawnBone + new Vector3(0, 2, 0)), Is.LessThan(1e-4f));
        }

        [Test]
        public void PointReadAtTheUpdateBeforeKeepsItsOffsetFromThatBone()
        {
            var before = Make(0, 0);
            var now = Make(30, 0);
            var head = BoneOf(before) + new Vector3(0, 2, 0); // the battle view read at the update before
            var at = BattlerPoints.Carry(now, before, 1f, Head, head, atBefore: true, drawn: false, default, default);
            Assert.That(Vector3.Distance(at, BoneOf(now) + new Vector3(0, 2, 0)), Is.LessThan(1e-4f), "alpha 1: on the newest bone");
        }

        [Test]
        public void NoPreviousUpdateIsTheGamePoint()
        {
            var now = Make(30, 0);
            var head = BoneOf(now) + new Vector3(0, 2, 0);
            var at = BattlerPoints.Carry(now, null, .5f, Head, head, false, false, default, default);
            Assert.That(Vector3.Distance(at, head), Is.LessThan(1e-4f), "a cut or a new character: nothing blended");
        }

        [Test]
        public void UnposedBoneFallsBackToTheDrawnBody()
        {
            var before = Make(0, 0);
            var now = Make(30, 0);
            now.Bones[Head].Matrix = new float[] { 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1 }; // identity: unposed
            var head = new Vector3(5, 30, 5);
            var body = GameStateView.FieldPoint(Vector3.Lerp(before.Position, now.Position, .5f));
            var at = BattlerPoints.Carry(now, before, .5f, Head, head, false, false, default, body);
            var expected = head + (body - GameStateView.FieldPoint(now.Position));
            Assert.That(Vector3.Distance(at, expected), Is.LessThan(1e-4f));
        }

        [Test]
        public void HeadOffsetFromItsBoneBlendsBetweenUpdates()
        {
            var before = Make(0, 0);
            var now = Make(30, 0);
            var head = BoneOf(now) + new Vector3(0, 2, 0); // this update: 2 over the bone
            var prior = new Vector3(4, 0, 0);               // the update before: 4 beside it (the head swung)
            var at = BattlerPoints.Carry(now, before, .25f, Head, head, false, false, default, default, prior);
            var expected = Vector3.Lerp(BoneOf(before), BoneOf(now), .25f) + Vector3.Lerp(prior, new Vector3(0, 2, 0), .25f);
            Assert.That(Vector3.Distance(at, expected), Is.LessThan(1e-4f), "the offset turns with the drawn bone");
            var atBefore = BattlerPoints.Carry(now, before, .25f, Head, BoneOf(before) + prior, true, false, default, default, new Vector3(9, 9, 9));
            Assert.That(Vector3.Distance(atBefore, Vector3.Lerp(BoneOf(before), BoneOf(now), .25f) + prior), Is.LessThan(1e-4f),
                "read at the update before: no older offset to blend from");
        }

        [Test]
        public void PosedRejectsIdentityAndZero()
        {
            Assert.IsFalse(BattlerPoints.Posed(new float[] { 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1 }));
            Assert.IsFalse(BattlerPoints.Posed(new float[] { 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 5, 5, 5, 1 }));
            Assert.IsFalse(BattlerPoints.Posed(new float[4]));
            Assert.IsTrue(BattlerPoints.Posed(new float[] { 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, -20, 0, 1 }));
        }

        [Test]
        public void DrawnPositionBlendsAtTheViewsAlpha()
        {
            var view = new GameStateView { FrameOverride = 3 };
            var before = Make(0, 0);
            var now = Make(24, 12);
            var prev = new Snapshot { Update = 1 }; prev.Actors.Add(before);
            var cur = new Snapshot { Update = 2 }; cur.Actors.Add(now);
            view.SetStateForTest(prev, cur, alpha: .5f, decoded: 1);
            Assert.IsTrue(view.FrameOf(now, out var f));
            Assert.That(Vector3.Distance(view.DrawnPosition(now), new Vector3(12, 0, 6)), Is.LessThan(1e-4f));
            Assert.AreSame(before, f.Previous);
        }
    }
}
