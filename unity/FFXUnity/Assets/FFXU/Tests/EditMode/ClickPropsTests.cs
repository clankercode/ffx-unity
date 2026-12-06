#nullable enable
using System.Collections.Generic;
using FFXU.Api;
using FFXU.Interop;
using FFXU.Runtime.Field.ClickToMove;
using NUnit.Framework;

namespace FFXU.Tests.EditMode
{
    /// <summary>Lane B99: a prop a character holds belongs to that character for hover and click.</summary>
    public sealed class ClickPropsTests
    {
        private static Actor A(ushort slot, short parent = -1, byte kind = 2) =>
            new Actor { Slot = slot, Parent = parent, Kind = kind, Model = $"m{slot}" };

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
            Assert.That(ClickToMoveMath.IsHeld(actors, 7), Is.True);
            Assert.That(ClickToMoveMath.IsHeld(actors, 3), Is.False);
        }

        [Test]
        public void HolderOf_StopsOnBrokenOrLoopingChains()
        {
            // the holder left the room: the prop stands for itself
            var gone = new List<Actor> { A(7, 3, 5) };
            Assert.That(ClickToMoveMath.HolderOf(gone, 7), Is.EqualTo(7));
            Assert.That(ClickToMoveMath.IsHeld(gone, 7), Is.False);
            // a loop (bad data) ends within the depth limit
            var loop = new List<Actor> { A(1, 2), A(2, 1) };
            int h = ClickToMoveMath.HolderOf(loop, 1);
            Assert.That(h == 1 || h == 2, Is.True);
            var self = new List<Actor> { A(5, 5) };
            Assert.That(ClickToMoveMath.HolderOf(self, 5), Is.EqualTo(5));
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
    }
}
