// FFXU (lane B146, follow-smooth): the followers' point is where the battler is drawn, not the game's newest update.
using System;
using FFXU.Api;
using FFXU.Runtime;
using FFXU.Runtime.UI;
using FFXU.Runtime.UI.Battle;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests.EditMode
{
    public sealed class BattlerPointsTests
    {
        private const int Head = 3;

        [SetUp]
        public void SetUp() => BattlerPoints.ResetForTest();

        [TearDown]
        public void TearDown() => BattlerPoints.ResetForTest();

        /// <summary>A character at field (x, 0, z) whose element <see cref="Head"/> sits 20 field units over its root.</summary>
        private static Actor Make(float x, float z, float headUp = -20f, float scale = 1f, float boneYawDeg = 0f, ushort slot = 7, ushort id = 0x1001, string model = "m009")
        {
            float s = 0.001f * scale;
            var a = new Actor
            {
                Slot = slot, Id = id, Model = model, Drawn = true, Alpha = 1f, Position = new Vector3(x, 0, z),
                World = new float[] { s, 0, 0, 0, 0, s, 0, 0, 0, 0, s, 0, x, 0, z, 1 },
            };
            for (int i = 0; i <= Head; i++) a.Bones.Add(new Bone());
            float rad = boneYawDeg * Mathf.Deg2Rad;
            float c = Mathf.Cos(rad), sn = Mathf.Sin(rad);
            // the bone's matrix: yaw rotation around Y, translation in model units (BonePoint scales by 1000 × 0.001)
            a.Bones[Head].Matrix = new float[] { c, 0, sn, 0, 0, 1, 0, 0, -sn, 0, c, 0, 0, headUp, 0, 1 };
            return a;
        }

        private static Vector3 BoneOf(Actor a) => GameStateView.BonePoint(a.World, a.Bones[Head].Matrix);

        private static Vector3 HeadAtLocal(Actor a, Vector3 localOffset)
        {
            Assert.IsTrue(BattlerPoints.TryBoneBasis(a.World, a.Bones[Head].Matrix, out var basis));
            return BoneOf(a) + basis.MultiplyVector(localOffset);
        }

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
        public void MismatchedFutureBattleViewUpdateDoesNotJumpOrPoisonCache()
        {
            var spec = new BattlerPoints.HeadSpec(Head, 1);
            var local = new Vector3(3f, 2f, 1f);
            var u10 = Make(0, 0, boneYawDeg: 0f);
            var u11 = Make(20, 0, boneYawDeg: 15f);
            var u12 = Make(40, 0, boneYawDeg: 30f);

            // Matched update 10 caches the bone-local offset.
            var head10 = HeadAtLocal(u10, local);
            var at10 = BattlerPoints.ResolveHead(u10, null, 10, 0, 1f, spec, head10, 10, index: 20, drawn: false, default, default);
            Assert.That(Vector3.Distance(at10, head10), Is.LessThan(1e-4f));

            // At x2/x4 the live battle view can race ahead to update 12 while the drawn snapshot is still 10 -> 11.
            var head12 = HeadAtLocal(u12, local);
            var atMid = BattlerPoints.ResolveHead(u11, u10, 11, 10, 0.5f, spec, head12, 12, index: 20, drawn: false, default, default);
            var expectedMid = Vector3.Lerp(BoneOf(u10), BoneOf(u11), 0.5f)
                + BattlerPoints.BlendOffset(head10 - BoneOf(u10), HeadAtLocal(u11, local) - BoneOf(u11), 0.5f);
            Assert.That(Vector3.Distance(atMid, expectedMid), Is.LessThan(1e-4f), "future battle view update must not bake bone motion into offset");

            // Next snapshot (11 -> 12) matches update 12 and must not carry any poisoned offset from the race.
            var at12 = BattlerPoints.ResolveHead(u12, u11, 12, 11, 1f, spec, head12, 12, index: 20, drawn: false, default, default);
            Assert.That(Vector3.Distance(at12, head12), Is.LessThan(1e-4f));
        }

        [Test]
        public void SkippedUpdateStillBlendsRotatingHeadOffsetSmoothly()
        {
            var spec = new BattlerPoints.HeadSpec(Head, 1);
            var local = new Vector3(5f, 0f, 0f);
            var u10 = Make(0, 0, boneYawDeg: 0f);
            var u12 = Make(10, 0, boneYawDeg: 60f); // update 11 was skipped between Unity frames
            var u13 = Make(15, 0, boneYawDeg: 90f);

            // Only update 10 was seen before, now snapshot pair is (u12 -> u13) with head at 13.
            BattlerPoints.ResolveHead(u10, null, 10, 0, 1f, spec, HeadAtLocal(u10, local), 10, index: 21, drawn: false, default, default);

            var head13 = HeadAtLocal(u13, local);
            var at0 = BattlerPoints.ResolveHead(u13, u12, 13, 12, 0f, spec, head13, 13, index: 21, drawn: false, default, default);
            var atHalf = BattlerPoints.ResolveHead(u13, u12, 13, 12, 0.5f, spec, head13, 13, index: 21, drawn: false, default, default);
            var at1 = BattlerPoints.ResolveHead(u13, u12, 13, 12, 1f, spec, head13, 13, index: 21, drawn: false, default, default);

            Assert.That(Vector3.Distance(at0, HeadAtLocal(u12, local)), Is.LessThan(1e-4f), "alpha 0 matches skipped prev update's exact rotated head");
            Assert.That(Vector3.Distance(at1, head13), Is.LessThan(1e-4f), "alpha 1 matches current update's exact rotated head");
            // Halfway along the 30-degree swing preserves the offset radius (5 units) instead of shrinking chordally.
            var midBone = Vector3.Lerp(BoneOf(u12), BoneOf(u13), 0.5f);
            Assert.That(Vector3.Distance(atHalf, midBone), Is.EqualTo(5f).Within(1e-3f));
        }

        [Test]
        public void ScaledAeonBoneBasisPreservesLocalOffset()
        {
            var spec = new BattlerPoints.HeadSpec(Head, 1);
            var local = new Vector3(2f, 3f, -1f);
            var valefor0 = Make(0, 0, headUp: -20f, scale: 4f, boneYawDeg: 0f, slot: 12, id: 0x3001, model: "s001");
            var valefor1 = Make(40, 10, headUp: -20f, scale: 4f, boneYawDeg: 90f, slot: 12, id: 0x3001, model: "s001");

            // Calibrate at update 1, then test update 2 even when battle view is ahead (update 3).
            BattlerPoints.ResolveHead(valefor0, null, 1, 0, 1f, spec, HeadAtLocal(valefor0, local), 1, index: 8, drawn: false, default, default);
            var at = BattlerPoints.ResolveHead(valefor1, valefor0, 2, 1, 1f, spec, Vector3.zero, 3, index: 8, drawn: false, default, default);
            Assert.That(Vector3.Distance(at, HeadAtLocal(valefor1, local)), Is.LessThan(1e-3f));
        }

        [Test]
        public void RespawnedOrSwappedActorAtSameIndexDropsStaleOffset()
        {
            var spec = new BattlerPoints.HeadSpec(Head, 1);
            var monsterA = Make(0, 0, slot: 10, id: 0x2001, model: "m010");
            var monsterB = Make(50, 0, slot: 14, id: 0x2002, model: "m020");

            // Cache a large offset for monster A at battler index 20.
            BattlerPoints.ResolveHead(monsterA, null, 10, 0, 1f, spec, HeadAtLocal(monsterA, new Vector3(0, 25, 0)), 10, index: 20, drawn: false, default, default);

            // Monster B spawns at index 20 with kind 2 (bone origin) and a raced battle view update.
            var specKind2 = new BattlerPoints.HeadSpec(Head, 2);
            var at = BattlerPoints.ResolveHead(monsterB, null, 11, 10, 1f, specKind2, Vector3.zero, 12, index: 20, drawn: false, default, default);
            Assert.That(Vector3.Distance(at, BoneOf(monsterB)), Is.LessThan(1e-4f), "must not inherit previous monster's offset");
        }

        [Test]
        public void PosedRejectsIdentityZeroAndNaN()
        {
            Assert.IsFalse(BattlerPoints.Posed(new float[] { 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1 }));
            Assert.IsFalse(BattlerPoints.Posed(new float[] { 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 5, 5, 5, 1 }));
            Assert.IsFalse(BattlerPoints.Posed(new float[] { float.NaN, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, -20, 0, 1 }));
            Assert.IsFalse(BattlerPoints.Posed(new float[4]));
            Assert.IsTrue(BattlerPoints.Posed(new float[] { 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, -20, 0, 1 }));
        }

        [Test]
        public void HeadElementDoesNotCacheNegativeOneWithoutGame()
        {
            Assert.AreEqual(-1, BattlerPoints.HeadElement("m999"));
            BattlerPoints.SetHeadElementForTest("m999", 5, 1);
            Assert.AreEqual(5, BattlerPoints.HeadElement("m999"));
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

        [Test]
        public void PerFrameHeadResolutionAllocatesZeroBytesForTenBattlers()
        {
            var spec = new BattlerPoints.HeadSpec(Head, 1);
            var prevs = new Actor[10];
            var curs = new Actor[10];
            var heads = new Vector3[10];
            var view = new GameStateView { FrameOverride = 1 };
            var snapPrev = new Snapshot { Update = 100 };
            var snapCur = new Snapshot { Update = 101 };
            for (int i = 0; i < 10; i++)
            {
                prevs[i] = Make(i * 10, 0, boneYawDeg: 10f, slot: (ushort)(i + 1), id: (ushort)(0x1000 + i));
                curs[i] = Make(i * 10 + 5, 2, boneYawDeg: 25f, slot: (ushort)(i + 1), id: (ushort)(0x1000 + i));
                heads[i] = HeadAtLocal(curs[i], new Vector3(1f, 2f, 0.5f));
                snapPrev.Actors.Add(prevs[i]);
                snapCur.Actors.Add(curs[i]);
                // Warm dictionary entries on first frame.
                BattlerPoints.ResolveHead(curs[i], prevs[i], 101, 100, 0.5f, spec, heads[i], 101, index: 20 + i, drawn: true, BoneOf(curs[i]), default);
            }
            view.SetStateForTest(snapPrev, snapCur, alpha: 0.5f, decoded: 1);
            view.FrameOf(curs[0], out _); // warm Actors() cache

            long before = GC.GetAllocatedBytesForCurrentThread();
            Vector3 sink = default;
            for (int frame = 0; frame < 100; frame++)
            {
                float alpha = (frame % 3) * 0.5f;
                for (int i = 0; i < 10; i++)
                {
                    view.FrameOf(curs[i], out var f);
                    sink += BattlerPoints.ResolveHead(curs[i], f.Previous, 101, 100, alpha, spec, heads[i], 101, index: 20 + i, drawn: true, BoneOf(curs[i]), default);
                }
            }
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.IsTrue(BattlerPoints.Finite(sink));
            Assert.AreEqual(0L, allocated, "10 battlers x 100 frames must allocate 0 bytes");
        }

        [Test]
        public void DamageNumberAgeBlendsSmoothlyBetweenUpdates()
        {
            Assert.That(BattleHudView.BlendedPopAge(4, 5, 0.25f, cut: false, legacy: false), Is.EqualTo(4.25f).Within(1e-4f));
            Assert.That(BattleHudView.BlendedPopAge(4, 6, 0.5f, cut: false, legacy: false), Is.EqualTo(5f).Within(1e-4f), "x2 two-tick update");
            Assert.That(BattleHudView.BlendedPopAge(4, 5, 0.25f, cut: true, legacy: false), Is.EqualTo(5f).Within(1e-4f), "cut does not blend");
            Assert.That(BattleHudView.BlendedPopAge(4, 5, 0.25f, cut: false, legacy: true), Is.EqualTo(5f).Within(1e-4f), "legacy steps");
            Assert.That(BattleHudView.BlendedPopAge(5, 5, 0.25f, cut: false, legacy: false), Is.EqualTo(5f).Within(1e-4f), "first frame of a number");
        }

        [Test]
        public void TargetHandProjectionRejectsBehindOffscreenAndNaN()
        {
            Assert.IsTrue(BattleMenuView.ProjectHand(new Vector3(0.5f, 0.5f, 10f), 1280f, 720f, out float left, out float top));
            Assert.That(left, Is.EqualTo(640f - 11f).Within(1e-3f));
            Assert.That(top, Is.EqualTo(360f - 30f).Within(1e-3f));

            Assert.IsFalse(BattleMenuView.ProjectHand(new Vector3(0.5f, 0.5f, -1f), 1280f, 720f, out _, out _), "behind camera");
            Assert.IsFalse(BattleMenuView.ProjectHand(new Vector3(1.5f, 0.5f, 10f), 1280f, 720f, out _, out _), "off screen");
            Assert.IsFalse(BattleMenuView.ProjectHand(new Vector3(float.NaN, 0.5f, 10f), 1280f, 720f, out _, out _), "NaN viewport");
            Assert.IsFalse(BattleMenuView.ProjectHand(new Vector3(0.5f, 0.5f, 10f), float.NaN, 720f, out _, out _), "unlaid-out root");
            Assert.IsFalse(BattleMenuView.ProjectHand(new Vector3(0.5f, 0.5f, 10f), 0f, 720f, out _, out _), "zero-width root");
        }
    }
}
