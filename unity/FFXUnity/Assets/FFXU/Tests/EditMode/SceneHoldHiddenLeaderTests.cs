// FFXU (lane mp-scene-actors): a leader a mod hides (API 69) right after a room change is no recorded scene.
using System.Collections.Generic;
using FFXU.Api;
using FFXU.Runtime;
using NUnit.Framework;

namespace FFXU.Tests.EditMode
{
    /// <summary>
    /// <see cref="SceneHold"/> takes a room with control, a refused menu and no leader drawn for a scene the game plays
    /// through a hidden walker, and keeps the player's directions from it. One only a mod hides is a leader all the same.
    /// </summary>
    public sealed class SceneHoldHiddenLeaderTests
    {
        [SetUp, TearDown]
        public void Reset()
        {
            SceneHold.Clear();
            LeaderVeil.Clear();
        }

        private static Actor Leader(byte hidden, bool drawn, float y)
        {
            var a = new Actor
            {
                Slot = 0, Id = 1, Kind = 0, Model = "c001", Player = true, Hidden = hidden, Alpha = 1, Drawn = drawn,
                Flags = 1165823489, World = new float[] { 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 24.16f, y, -233.82f, 1 },
            };
            a.Bones = new List<Bone> { new Bone() };
            return a;
        }

        /// <summary>A recorded sphere: the walker, hidden and lifted (<see cref="SpherePlaybackControlTests"/>).</summary>
        private static Snapshot Sphere(uint update)
        {
            var s = new Snapshot { Update = update };
            s.World.Map = 381;
            s.World.Level = "/map/mihn/mihn01/";
            s.World.Event = "is/isho0000";
            s.World.PlayerControl = true;
            s.Actors.Add(Leader(8, false, 47.43f));
            return s;
        }

        /// <summary>A field room: the same leader, drawn.</summary>
        private static Snapshot Field(uint update, bool drawn = true, byte hidden = 0)
        {
            var s = Sphere(update);
            s.World.Event = "mi/mihn0100";
            s.Actors[0] = Leader(hidden, drawn, -2.57f);
            return s;
        }

        private static void Run(System.Func<uint, Snapshot> at, uint from, uint to, int save)
        {
            for (uint u = from; u <= to; u++) SceneHold.Tick(at(u), save);
        }

        [Test]
        public void ALeaderAModHidesRightAfterARoomChangeIsNoScene()
        {
            // the room's first updates, its menu refused, and a multiplayer mod that already hides the leader again
            for (uint u = 100; u <= 300; u++) SceneHold.Tick(Field(u, drawn: false, hidden: 1), SceneHold.SaveBlocked, true);
            Assert.That(SceneHold.Holds, Is.False, "the game would draw him: a field");
            // seen again, and then behind FFXU's own camera: still the field he was the leader of
            Run(u => Field(u, drawn: false, hidden: GameStateView.FrustumHideBit), 301, 500, SceneHold.SaveBlocked);
            Assert.That(SceneHold.Holds, Is.False);
        }

        [Test]
        public void ASceneStaysASceneWhileAModWantsTheLeaderHidden()
        {
            // the walker is the game's own to hide: the native side says "only the mod" for a leader the game would show
            Run(u => Sphere(u), 100, 200, SceneHold.SaveBlocked);
            Assert.That(SceneHold.Holds, Is.True);
            for (uint u = 201; u <= 300; u++) SceneHold.Tick(Field(u, drawn: false, hidden: 1), SceneHold.SaveBlocked, false);
            Assert.That(SceneHold.Holds, Is.True);
            // hidden by the mod alone for a few updates only (the script hides him a moment later): not a field yet
            SceneHold.Clear();
            for (uint u = 100; u < 100 + SceneHold.SeenUpdates - 1; u++) SceneHold.Tick(Field(u, drawn: false, hidden: 1), SceneHold.SaveBlocked, true);
            Run(u => Field(u, drawn: false, hidden: 1), 100 + SceneHold.SeenUpdates - 1, 300, SceneHold.SaveBlocked);
            Assert.That(SceneHold.Holds, Is.True);
        }

        [Test]
        public void ARecordedSpheresWalkerIsNoFieldEvenWhenAModHidesHim()
        {
            // the script only lifts him out of the picture: that it is the mod that hides him is true, and he is no leader yet
            for (uint u = 100; u <= 300; u++)
            {
                var s = Sphere(u);
                s.Actors[0].Hidden = LeaderVeil.EventHideBit;
                SceneHold.Tick(s, SceneHold.SaveBlocked, true);
            }
            Assert.That(SceneHold.Holds, Is.True);
        }

        [Test]
        public void ALeaderShownAgainIsNotLostForAnUpdate()
        {
            // the native side says "shown" at once, the picture of that moment still has him hidden (an own camera that lost
            // him would show the game's camera for half a second)
            LeaderVeil.Clear();
            Assert.That(LeaderVeil.Tick(Field(99), false), Is.False);
            Assert.That(LeaderVeil.Tick(Field(100), true), Is.True);
            for (int frame = 0; frame < 5; frame++) Assert.That(LeaderVeil.Tick(Field(100), false), Is.True, "the same update, many frames");
            Assert.That(LeaderVeil.Tick(Field(100 + LeaderVeil.Tail), false), Is.True);
            Assert.That(LeaderVeil.Tick(Field(101 + LeaderVeil.Tail), false), Is.False);
            Assert.That(LeaderVeil.Tick(Field(200), true), Is.True);
            Assert.That(LeaderVeil.Tick(null, true), Is.False, "no game");
            Assert.That(LeaderVeil.Tick(Field(200), false), Is.False);
            LeaderVeil.Tick(Field(500), true);
            Assert.That(LeaderVeil.Tick(Field(20), false), Is.False, "another game's updates");
            LeaderVeil.Clear();
        }

        [Test]
        public void ARoomWithNoLeaderAtAllIsNotAModsDoing()
        {
            for (uint u = 100; u <= 200; u++)
            {
                var s = Sphere(u);
                s.Actors.Clear();
                SceneHold.Tick(s, SceneHold.SaveBlocked, true);
            }
            Assert.That(SceneHold.Holds, Is.True, "nobody to hide");
        }
    }
}
