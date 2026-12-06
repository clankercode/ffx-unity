#nullable enable
using System;
using System.Collections.Generic;
using FFXU.Api;
using FFXU.Interop;
using FFXU.Runtime.Field.ClickToMove;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests.EditMode
{
    /// <summary>Lane B99: a prop a character holds belongs to that character for hover and click.</summary>
    public sealed class ClickPropsTests
    {
        private static Actor A(ushort slot, short parent = -1, byte kind = 2, bool player = false) =>
            new Actor { Slot = slot, Parent = parent, Kind = kind, Player = player, Model = $"m{slot}" };

        private static TalkTargetInfo Worker(ushort id, int slot) =>
            new TalkTargetInfo { WorkerId = id, WorkerType = 1, ActorSlot = slot, Reach = 18f, HeightBand = 20f, AngleTol = 1f };

        [Test]
        public void HolderOf_FollowsTheChainToTheCharacter()
        {
            // a worker (#3) holds a hammer (#7); a plank (#9) rides on the hammer
            var actors = new List<Actor> { A(3), A(7, 3, 5), A(9, 7, 5), A(4) };
            Assert.That(ClickToMoveMath.HolderOf(actors, 7), Is.EqualTo(3));
            Assert.That(ClickToMoveMath.HolderOf(actors, 9), Is.EqualTo(3));
            Assert.That(ClickToMoveMath.HolderOf(actors, 3), Is.EqualTo(3), "a character holds itself");
            Assert.That(ClickToMoveMath.HolderOf(actors, 4), Is.EqualTo(4));
            Assert.That(ClickToMoveMath.HolderOf(actors, 12), Is.EqualTo(-1), "not in the room");
            Assert.That(ClickToMoveMath.HolderOf(actors, -1), Is.EqualTo(-1), "negative slot");
            Assert.That(ClickToMoveMath.IsHeld(actors, 7), Is.True);
            Assert.That(ClickToMoveMath.IsHeld(actors, 3), Is.False);
        }

        [Test]
        public void HolderOf_StopsOnBrokenOrLoopingChains()
        {
            // the holder left the room or parent index is out of range: the prop stands for itself
            var gone = new List<Actor> { A(7, 3, 5), A(8, 999, 5), A(9, short.MaxValue, 5), A(10, short.MinValue, 5) };
            Assert.That(ClickToMoveMath.HolderOf(gone, 7), Is.EqualTo(7));
            Assert.That(ClickToMoveMath.IsHeld(gone, 7), Is.False);
            Assert.That(ClickToMoveMath.HolderOf(gone, 8), Is.EqualTo(8));
            Assert.That(ClickToMoveMath.HolderOf(gone, 9), Is.EqualTo(9));
            Assert.That(ClickToMoveMath.HolderOf(gone, 10), Is.EqualTo(10));
            // loops of any length return the queried slot symmetrically (neither member claims the other)
            var loop2 = new List<Actor> { A(1, 2), A(2, 1) };
            Assert.That(ClickToMoveMath.HolderOf(loop2, 1), Is.EqualTo(1));
            Assert.That(ClickToMoveMath.HolderOf(loop2, 2), Is.EqualTo(2));
            Assert.That(ClickToMoveMath.IsHeld(loop2, 1), Is.False);
            Assert.That(ClickToMoveMath.IsHeld(loop2, 2), Is.False);
            var loop3 = new List<Actor> { A(1, 2), A(2, 3), A(3, 1), A(9, 1, 5) };
            Assert.That(ClickToMoveMath.HolderOf(loop3, 1), Is.EqualTo(1));
            Assert.That(ClickToMoveMath.HolderOf(loop3, 9), Is.EqualTo(9), "lasso into a loop has no valid holder");
            var self = new List<Actor> { A(5, 5) };
            Assert.That(ClickToMoveMath.HolderOf(self, 5), Is.EqualTo(5));
        }

        [Test]
        public void HolderOf_RespectsExactMaxHoldDepth()
        {
            // 9-link chain: 9 -> 8 -> ... -> 0
            var chain = new List<Actor> { A(0) };
            for (ushort i = 1; i <= 9; i++) chain.Add(A(i, (short)(i - 1), 5));
            Assert.That(ClickToMoveMath.HolderOf(chain, 8), Is.EqualTo(0), "8 steps reaches root 0");
            Assert.That(ClickToMoveMath.HolderOf(chain, 9), Is.EqualTo(1), "capped at MaxHoldDepth (8) steps");
        }

        [Test]
        public void PropHeldByPartyLeader_IsNeverATalkTarget()
        {
            // Tidus (#0, Player=true) holds a sword (#6); neither the sword nor Tidus may be a talk target
            var actors = new List<Actor> { A(0, -1, 0, player: true), A(6, 0, 4), A(3, -1, 2) };
            var targets = new[] { Worker(10, 6), Worker(1, 0), Worker(3, 3) };
            Assert.That(ClickToMoveMath.HolderOf(actors, 6), Is.EqualTo(0));
            Assert.That(ClickToMoveMath.IsPropTarget(targets[0], actors), Is.True);
            Assert.That(ClickToMoveMath.TalkIndexForSlot(targets, targets.Length, actors, 6), Is.EqualTo(-1));
            Assert.That(ClickToMoveMath.TalkIndexForSlot(targets, targets.Length, actors, 0), Is.EqualTo(-1));
            Assert.That(ClickToMoveMath.TalkIndexForSlot(targets, targets.Length, actors, 3), Is.EqualTo(2));
        }

        [Test]
        public void StandaloneWorldProps_StayClickableTargets()
        {
            // Chest (f002, kind 5) and save sphere (f001, kind 5) have Parent = -1 and remain clickable
            var actors = new List<Actor> { A(0, -1, 0, player: true), A(11, -1, 5), A(13, -1, 5) };
            var targets = new[] { Worker(15, 11), Worker(18, 13) };
            Assert.That(ClickToMoveMath.IsPropTarget(targets[0], actors), Is.False);
            Assert.That(ClickToMoveMath.IsPropTarget(targets[1], actors), Is.False);
            Assert.That(ClickToMoveMath.TalkIndexForSlot(targets, targets.Length, actors, 11), Is.EqualTo(0));
            Assert.That(ClickToMoveMath.TalkIndexForSlot(targets, targets.Length, actors, 13), Is.EqualTo(1));
        }

        [Test]
        public void PropHit_ResolvesToItsHoldersTalkTarget()
        {
            // the hammer (#7) has a talkable worker of its own (id 20, its place where the prop was made); the holder
            // (#3) is worker 11: a click on the hammer talks to worker 11, never 20
            var actors = new List<Actor> { A(3), A(7, 3, 5), A(4) };
            var targets = new[] { Worker(20, 7), Worker(11, 3), Worker(12, 4) };
            int i = ClickToMoveMath.TalkIndexForSlot(targets, targets.Length, actors, 7);
            Assert.That(i, Is.EqualTo(1));
            Assert.That(targets[i].WorkerId, Is.EqualTo(11));
            Assert.That(ClickToMoveMath.IsPropTarget(targets[0], actors), Is.True, "the hammer's own worker is a prop target");
            Assert.That(ClickToMoveMath.IsPropTarget(targets[1], actors), Is.False);
            Assert.That(ClickToMoveMath.TalkIndexForSlot(targets, targets.Length, actors, 3), Is.EqualTo(1), "the body itself");
        }

        [Test]
        public void PropOfAnUntalkableHolder_GivesNoTarget()
        {
            // a guard (#3) nobody can talk to holds a spear (#7) with a worker of its own: no target, no walk
            var actors = new List<Actor> { A(3), A(7, 3, 4) };
            var targets = new[] { Worker(20, 7) };
            Assert.That(ClickToMoveMath.TalkIndexForSlot(targets, targets.Length, actors, 7), Is.EqualTo(-1));
            Assert.That(ClickToMoveMath.IsPropTarget(targets[0], actors), Is.True);
        }

        [Test]
        public void NonActorTriggersAreNeverProps()
        {
            var actors = new List<Actor> { A(3), A(7, 3, 5) };
            var box = new TalkTargetInfo { WorkerId = 30, WorkerType = 3, ActorSlot = -1, Reach = 8f };
            Assert.That(ClickToMoveMath.IsPropTarget(box, actors), Is.False);
        }

        [Test]
        public void CollectHeldSlots_TracksDropSwapAndMultiLevelProps()
        {
            // Worker #3 holds hammer #7 and plank #9 (on #7); worker #4 holds mallet #8
            var hammer = A(7, 3, 5);
            var plank = A(9, 7, 5);
            var mallet = A(8, 4, 5);
            var actors = new List<Actor> { A(3), A(4), hammer, plank, mallet };
            var held = new List<ushort>();

            ClickToMoveMath.CollectHeldSlots(actors, 3, held);
            Assert.That(held, Is.EquivalentTo(new ushort[] { 7, 9 }));

            // Worker #3 drops hammer #7: neither #7 nor #9 (still on #7) belongs to #3 anymore
            hammer.Parent = -1;
            held.Clear();
            ClickToMoveMath.CollectHeldSlots(actors, 3, held);
            Assert.That(held, Is.Empty);

            // Worker #3 swaps to mallet #8 (reparented from #4 to #3)
            mallet.Parent = 3;
            held.Clear();
            ClickToMoveMath.CollectHeldSlots(actors, 3, held);
            Assert.That(held, Is.EquivalentTo(new ushort[] { 8 }));
            held.Clear();
            ClickToMoveMath.CollectHeldSlots(actors, 4, held);
            Assert.That(held, Is.Empty);
        }

        [Test]
        public void TalkHoverOutline_SwitchesPaletteOnLookToggleAndClearsCleanly()
        {
            Assert.That(TalkHoverOutline.ColourFor(true), Is.Not.EqualTo(TalkHoverOutline.ColourFor(false)));
            using var outline = new TalkHoverOutline();
            outline.SetLook(false);
            Assert.That(outline.Colour, Is.EqualTo(TalkHoverOutline.ColourFor(false)));
            outline.SetLook(true);
            Assert.That(outline.Colour, Is.EqualTo(TalkHoverOutline.ColourFor(true)));
            outline.Clear();
            Assert.That(outline.HoveredSlot, Is.EqualTo(-1));
        }

        [Test]
        public void IntersectExpandedBounds_SeparateHolderAndPropAvoidsInflatedCorner()
        {
            var body = new Bounds(new Vector3(0f, 5f, 0f), new Vector3(4f, 10f, 4f));
            var spear = new Bounds(new Vector3(12f, 14f, 0f), new Vector3(2f, 2f, 2f));
            // Empty space at (12, 2, 0) would fall inside body.Encapsulate(spear), but misses both separate boxes
            var emptyRay = new Ray(new Vector3(12f, 2f, -20f), Vector3.forward);
            Assert.That(ClickToMoveMath.IntersectExpandedBounds(emptyRay, body, 2.5f, out _), Is.False);
            Assert.That(ClickToMoveMath.IntersectExpandedBounds(emptyRay, spear, 2.5f, out _), Is.False);

            // Ray straight at the spear hits with exact distance
            var spearRay = new Ray(new Vector3(12f, 14f, -20f), Vector3.forward);
            Assert.That(ClickToMoveMath.IntersectExpandedBounds(spearRay, spear, 2.5f, out float d), Is.True);
            Assert.That(d, Is.EqualTo(17.75f).Within(0.05f));
        }

        [Test]
        public void PropHelpers_AllocateZeroBytesPerCall()
        {
            var actors = new List<Actor> { A(0, -1, 0, player: true), A(3), A(7, 3, 5), A(9, 7, 5), A(4) };
            var targets = new[] { Worker(10, 7), Worker(3, 3), Worker(4, 4) };
            var held = new List<ushort>(8);
            // Warm up JIT
            ClickToMoveMath.HolderOf(actors, 9);
            ClickToMoveMath.IsPropTarget(targets[0], actors);
            ClickToMoveMath.TalkIndexForSlot(targets, targets.Length, actors, 9);
            ClickToMoveMath.CollectHeldSlots(actors, 3, held);

            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 64; i++)
            {
                ClickToMoveMath.HolderOf(actors, 9);
                ClickToMoveMath.IsHeld(actors, 9);
                ClickToMoveMath.IsPropTarget(targets[0], actors);
                ClickToMoveMath.TalkIndexForSlot(targets, targets.Length, actors, 9);
                held.Clear();
                ClickToMoveMath.CollectHeldSlots(actors, 3, held);
            }
            long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.That(bytes, Is.EqualTo(0), "hover/click prop math must allocate zero bytes per call");
        }
    }
}
