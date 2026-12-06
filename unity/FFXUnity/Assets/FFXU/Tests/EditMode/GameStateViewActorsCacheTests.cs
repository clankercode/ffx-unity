// FFXU (lane B83, frame-leftovers): GameStateView.Actors() per-frame cache and read-only view tests.
using System.Collections.Generic;
using FFXU.Api;
using FFXU.Runtime;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests.EditMode
{
    public sealed class GameStateViewActorsCacheTests
    {
        private static Actor MakeActor(ushort slot, ushort id, float x, float y, float z)
        {
            return new Actor
            {
                Slot = slot,
                Id = id,
                Kind = (byte)(id >> 12),
                Model = "c001",
                Drawn = true,
                Hidden = 0,
                Alpha = 1f,
                World = new float[]
                {
                    0.001f, 0f, 0f, 0f,
                    0f, 0.001f, 0f, 0f,
                    0f, 0f, 0.001f, 0f,
                    x, y, z, 1f,
                },
            };
        }

        private static Snapshot MakeSnapshot(uint update, params Actor[] actors)
        {
            var s = new Snapshot { Update = update };
            foreach (var a in actors) s.Actors.Add(a);
            return s;
        }

        [Test]
        public void SameListWithinAFrameAndNewListNextFrame()
        {
            var view = new GameStateView { FrameOverride = 10 };
            var prev = MakeSnapshot(1, MakeActor(0, 0x0001, 0f, 0f, 0f), MakeActor(1, 0x2001, 20f, 0f, 5f));
            var cur = MakeSnapshot(2, MakeActor(0, 0x0001, 10f, 0f, 0f), MakeActor(1, 0x2001, 20f, 0f, 5f));
            view.SetStateForTest(prev, cur, alpha: 0.25f, decoded: 1);

            var a = view.Actors();
            var b = view.Actors();
            Assert.AreSame(a, b, "multiple callers in the same frame share one list");
            Assert.That(view.ActorsRebuildCount, Is.EqualTo(1), "built once for the frame");
            Assert.That(a.Count, Is.EqualTo(2));

            // Next frame: new list instance and updated interpolation.
            view.FrameOverride = 11;
            view.SetStateForTest(prev, cur, alpha: 0.75f, decoded: 1);
            var c = view.Actors();
            var d = view.Actors();
            Assert.AreNotSame(a, c, "next frame returns a new list instance");
            Assert.AreSame(c, d, "callers in the next frame share its list");
            Assert.That(view.ActorsRebuildCount, Is.EqualTo(2));

            // Frame 10's view still holds frame 10's interpolated position while frame 11 holds frame 11's.
            Assert.That(a[0].Alpha, Is.EqualTo(0.25f).Within(1e-5f));
            Assert.That(c[0].Alpha, Is.EqualTo(0.75f).Within(1e-5f));
            Assert.That(Vector3.Distance(a[0].Root.Origin, c[0].Root.Origin), Is.GreaterThan(1f));
            // Static actor keeps exact position across frames.
            Assert.That(Vector3.Distance(a[1].Root.Origin, c[1].Root.Origin), Is.LessThan(1e-5f));
        }

        [Test]
        public void SameFrameRebuildsIfSnapshotOrAlphaChanges()
        {
            var view = new GameStateView { FrameOverride = 5 };
            var s1 = MakeSnapshot(1, MakeActor(0, 0x0001, 0f, 0f, 0f));
            var s2 = MakeSnapshot(2, MakeActor(0, 0x0001, 4f, 0f, 0f));
            view.SetStateForTest(s1, s2, alpha: 0.5f, decoded: 1);
            var first = view.Actors();
            Assert.That(view.ActorsRebuildCount, Is.EqualTo(1));

            // New snapshot decoded in the same frame invalidates cache.
            var s3 = MakeSnapshot(3, MakeActor(0, 0x0001, 8f, 0f, 0f));
            view.SetStateForTest(s2, s3, alpha: 0.5f, decoded: 2);
            var second = view.Actors();
            Assert.AreNotSame(first, second);
            Assert.That(view.ActorsRebuildCount, Is.EqualTo(2));

            // Alpha change (e.g. HoldAtCurrent) invalidates cache even on same frame and snapshot.
            view.HoldAtCurrent();
            GameStateView.Frozen = false;
            var third = view.Actors();
            Assert.AreNotSame(second, third);
            Assert.That(third[0].Alpha, Is.EqualTo(1f).Within(1e-5f));
            Assert.That(view.ActorsRebuildCount, Is.EqualTo(3));
        }

        [Test]
        public void ReturnedViewIsStrictlyReadOnly()
        {
            var view = new GameStateView { FrameOverride = 1 };
            var empty = view.Actors();
            Assert.That(empty.Count, Is.EqualTo(0));
            Assert.IsInstanceOf<IReadOnlyList<GameStateView.ActorFrame>>(empty);
            Assert.IsFalse(empty is IList<GameStateView.ActorFrame>, "empty view cannot be cast to a mutable IList");
            Assert.IsFalse(empty is ICollection<GameStateView.ActorFrame>, "empty view cannot be cast to a mutable ICollection");

            var s = MakeSnapshot(1, MakeActor(0, 0x0001, 1f, 2f, 3f));
            view.SetStateForTest(null, s, alpha: 1f, decoded: 1);
            var actors = view.Actors();
            Assert.IsInstanceOf<IReadOnlyList<GameStateView.ActorFrame>>(actors);
            Assert.IsFalse(actors is IList<GameStateView.ActorFrame>, "view cannot be cast to a mutable IList");
            Assert.IsFalse(actors is ICollection<GameStateView.ActorFrame>, "view cannot be cast to a mutable ICollection");
            Assert.IsFalse(actors is List<GameStateView.ActorFrame>, "view does not expose backing List");

            int iterated = 0;
            foreach (var f in actors)
            {
                Assert.That(f.Actor.Slot, Is.EqualTo(0));
                iterated++;
            }
            Assert.That(iterated, Is.EqualTo(1));
        }

        [Test]
        public void CachedInterpolationMatchesUnpairedAndInterpolatedTransforms()
        {
            var view = new GameStateView { FrameOverride = 2 };
            var prev = MakeSnapshot(1, MakeActor(0, 0x0001, 0f, 0f, 0f));
            var cur = MakeSnapshot(2, MakeActor(0, 0x0001, 10f, -4f, 6f));
            view.SetStateForTest(prev, cur, alpha: 0.4f, decoded: 1);

            var actors = view.Actors();
            var expected = GameStateView.FieldTransform(prev.Actors[0].World)
                .InterpolateWith(GameStateView.FieldTransform(cur.Actors[0].World), 0.4f);
            Assert.That(Vector3.Distance(actors[0].Root.Origin, expected.Origin), Is.LessThan(1e-4f));
            Assert.That(Quaternion.Angle(actors[0].Root.Rotation, expected.Rotation), Is.LessThan(1e-3f));
        }
    }
}
