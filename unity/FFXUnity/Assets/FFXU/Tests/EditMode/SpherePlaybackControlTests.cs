// FFXU (lane B444, sphere-playback-control): the rule that decides "the game holds the scene" while its control flag is on.
using System.Collections.Generic;
using FFXU.Api;
using FFXU.Runtime;
using FFXU.Runtime.Cameras;
using NUnit.Framework;

namespace FFXU.Tests.EditMode
{
    /// <summary>
    /// Yuna's sphere at the Mi'ihen agency (map 381 <c>mihn01</c>, <c>is/isho0000</c>) gives control to an invisible
    /// walker with the menu off. The values below are the owner's report snapshot (build 203, 2026-12-16 06:58): the
    /// control flag on, the leader <c>c001</c> the player, hidden for the game's camera (8), not drawn, its matrix 50 units
    /// above its place (y 47.43 against -2.57), the game refusing its menu (save availability 2).
    /// </summary>
    public sealed class SpherePlaybackControlTests
    {
        private const ushort Map = 381;
        private const string Level = "/map/mihn/mihn01/";

        [SetUp, TearDown]
        public void Reset() => SceneHold.Clear();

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

        /// <summary>The owner's snapshot: the walker, hidden and lifted, the player's.</summary>
        private static Snapshot Sphere(uint update, ushort map = Map, string level = Level)
        {
            var s = new Snapshot { Update = update };
            s.World.Map = map;
            s.World.Level = level;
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
        public void TheSpherePlaybackIsACutscene()
        {
            Run(u => Sphere(u), 100, 100 + SceneHold.SettleUpdates, SceneHold.SaveBlocked);
            Assert.That(SceneHold.Holds, Is.True, "the owner's snapshot: control on, the walker hidden and lifted, the menu refused");
            var s = Sphere(200);
            Assert.That(SceneHold.PlayerControl(s.World), Is.False, "FFXU gives the player no control");
            // the cameras give way to the game's camera, as in any scene without the player's control
            var scene = new CameraMath.Scene { PlayerControl = SceneHold.PlayerControl(s.World), Scene3d = true, Leader = true };
            Assert.That(CameraMath.Effective(CameraMode.Third, scene), Is.EqualTo(CameraMode.Game));
            Assert.That(CameraMath.Effective(CameraMode.First, scene), Is.EqualTo(CameraMode.Game));
            // and the viewport frames it as a cutscene
            Assert.That(Viewport.IsCutscene(SceneHold.PlayerControl(s.World), false, false, false), Is.True);
        }

        [Test]
        public void TheWalkerDrawnOnTheRoomsFirstFramesStillHolds()
        {
            // live (local-box, devsave 93): the game draws the walker on the room's first update, before its script hides
            // and lifts it; a draw that short is not a leader the player walks
            Run(u => Field(u), 100, 100 + SceneHold.SeenUpdates - 2, SceneHold.SaveBlocked);
            Run(u => Sphere(u), 100 + SceneHold.SeenUpdates - 1, 300, SceneHold.SaveBlocked);
            Assert.That(SceneHold.Holds, Is.True);
        }

        [Test]
        public void ManyFramesOfOneUpdateAreOneDraw()
        {
            // Tick runs once a Unity frame: at 60-240 fps, or while the game is held (a room's load hold, a pause), many
            // frames show the same update. The walker drawn on the room's first update is one update's draw, however many
            // frames show it (review B444: frames were counted as updates, so a fast player latched "field" here)
            for (int frame = 0; frame < 4 * (int)SceneHold.SeenUpdates; frame++) SceneHold.Tick(Field(100), SceneHold.SaveBlocked);
            Run(u => Sphere(u), 101, 300, SceneHold.SaveBlocked);
            Assert.That(SceneHold.Holds, Is.True);
        }

        [Test]
        public void AFieldLeaderDrawnLongEnoughKeepsTheField()
        {
            Run(u => Field(u), 100, 100 + SceneHold.SeenUpdates - 1, SceneHold.SaveBlocked);
            Run(u => Sphere(u), 100 + SceneHold.SeenUpdates, 400, SceneHold.SaveBlocked);
            Assert.That(SceneHold.Holds, Is.False, "the leader was the player's for a while: a field");
        }

        [Test]
        public void ALeaderDrawnNowBreaksTheHold()
        {
            Run(u => Sphere(u), 100, 200, SceneHold.SaveBlocked);
            Assert.That(SceneHold.Holds, Is.True);
            SceneHold.Tick(Field(201), SceneHold.SaveBlocked);
            Assert.That(SceneHold.Holds, Is.False, "a drawn leader is never held, however short the draw");
        }

        [Test]
        public void ARoomsFirstSecondIsNotHeld()
        {
            Run(u => Sphere(u), 100, 100 + SceneHold.SettleUpdates - 1, SceneHold.SaveBlocked);
            Assert.That(SceneHold.Holds, Is.False, "before the leader has had time to be drawn");
        }

        [Test]
        public void AFieldWithItsLeaderDrawnIsNeverHeld()
        {
            Run(u => Field(u), 100, 200, SceneHold.SaveBlocked);
            Assert.That(SceneHold.Holds, Is.False, "the menu off alone (76 shipped scripts turn it off) is not a held scene");
            Assert.That(SceneHold.PlayerControl(Field(201).World), Is.True);
        }

        [Test]
        public void ALeaderCulledAfterItWasDrawnKeepsTheField()
        {
            // FFXU's own cameras turn away from the game's: the game culls its leader (hide bit 8) while the player walks
            Run(u => Field(u), 100, 100 + SceneHold.SeenUpdates - 1, SceneHold.SaveBlocked);
            Run(u => Field(u, drawn: false, hidden: GameStateView.FrustumHideBit), 100 + SceneHold.SeenUpdates, 300,
                SceneHold.SaveBlocked);
            Assert.That(SceneHold.Holds, Is.False);
        }

        // ---- lane mp-scene-actors: a mod hides the leader (API 69) ----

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

        [Test]
        public void AFreeMenuIsNotHeld()
        {
            Run(u => Sphere(u), 100, 300, 1);
            Assert.That(SceneHold.Holds, Is.False, "the game would open its menu here: the field");
            Run(u => Sphere(u), 301, 500, 0);
            Assert.That(SceneHold.Holds, Is.False, "availability unknown");
        }

        [Test]
        public void NoControlBattleOrRoomChangeIsNotThisRule()
        {
            Assert.That(SceneHold.Rule(false, false, false, false, SceneHold.SaveBlocked, false), Is.False, "already a cutscene by the flag");
            Assert.That(SceneHold.Rule(true, true, false, false, SceneHold.SaveBlocked, false), Is.False);
            Assert.That(SceneHold.Rule(true, false, true, false, SceneHold.SaveBlocked, false), Is.False);
            Assert.That(SceneHold.Rule(true, false, false, true, SceneHold.SaveBlocked, false), Is.False, "a game menu is open");
            Assert.That(SceneHold.Rule(true, false, false, false, SceneHold.SaveBlocked, true), Is.False, "the leader was drawn");
            Assert.That(SceneHold.Rule(true, false, false, false, SceneHold.SaveBlocked, false), Is.True);
        }

        [Test]
        public void ACutsceneSaveCodeIsHeldLikeABlockedOne()
        {
            // lane B546: code 7 (a cutscene in a playable room) carries the same no-control refusal as code 2, so a
            // hidden-walker scene answering 7 is held the same way; free control (1) and unknown (0) never are
            Assert.That(SceneHold.Rule(true, false, false, false, SceneHold.SaveScene, false), Is.True, "code 7 settles like code 2");
            Assert.That(SceneHold.Rule(true, false, false, false, SceneHold.SaveScene, true), Is.False, "a drawn leader is the field");
            Assert.That(SceneHold.Rule(true, false, false, true, SceneHold.SaveScene, false), Is.False, "a game menu is open");
            Assert.That(SceneHold.Rule(true, false, false, false, 1, false), Is.False, "free control is the field");
            Assert.That(SceneHold.Rule(true, false, false, false, 0, false), Is.False, "unknown is not held");
        }

        [Test]
        public void AGameMenuWithNoLeaderIsNotHeld()
        {
            // owner snapshots (zkrn02, sins04, mtgz01...): control on, no player actor in the list, the main menu open;
            // the menu's cursor needs the directions
            Run(u =>
            {
                var s = Sphere(u);
                s.World.Event = "zk/zkrn0200";
                s.Actors.Clear();
                s.Menus.MainMask = 131072;
                return s;
            }, 100, 300, SceneHold.SaveBlocked);
            Assert.That(SceneHold.Holds, Is.False);
        }

        [Test]
        public void TheHoldEndsWithTheRoomAndWithControl()
        {
            Run(u => Sphere(u), 100, 200, SceneHold.SaveBlocked);
            Assert.That(SceneHold.Holds, Is.True);
            // the scene ends: the game takes control back (ControlDisable) before its map jump
            var off = Sphere(201);
            off.World.PlayerControl = false;
            SceneHold.Tick(off, SceneHold.SaveBlocked);
            Assert.That(SceneHold.Holds, Is.False);
            Run(u => Sphere(u), 202, 300, SceneHold.SaveBlocked);
            Assert.That(SceneHold.Holds, Is.True, "the same room, its leader still never drawn");
            // the next room: its leader drawn, never held
            Run(u => { var f = Field(u); f.World.Map = 311; f.World.Level = "/map/mihn/mihn00/"; return f; }, 301, 400, SceneHold.SaveBlocked);
            Assert.That(SceneHold.Holds, Is.False);
        }
    }
}
