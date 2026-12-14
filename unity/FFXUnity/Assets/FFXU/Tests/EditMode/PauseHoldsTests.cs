using FFXU.Runtime;
using FFXU.Runtime.RoomMap;
using NUnit.Framework;

namespace FFXU.Tests
{
    /// <summary>
    /// Lane B31: the pause holds. The native pause is one shared flag; <see cref="PauseHolds"/> decides when it flips. A
    /// fake game here takes each flip, as <see cref="GameHost.HoldPause(object, bool)"/> applies them to the real one.
    /// </summary>
    public sealed class PauseHoldsTests
    {
        private sealed class FakeGame
        {
            public readonly PauseHolds Holds = new PauseHolds();
            public bool Paused;
            public int Flips;
            public bool Hold(object owner, bool on)
            {
                bool changed = Holds.Set(owner, on, out bool flip);
                if (flip) { Paused = on; Flips++; }
                return changed;
            }
        }

        private static readonly object FreeCamera = new object();
        private static readonly PauseHolds.Owner F12 = new PauseHolds.Owner("F12's Pause updates");
        private static readonly PauseHolds.Owner PauseRow = new PauseHolds.Owner("the Pause row");
        private static readonly PauseHolds.Owner Map = new PauseHolds.Owner("the room map");

        [Test]
        public void ClearLetsEveryOwnerGoAtOnce()
        {
            // lane B322 review: the host failed, so no view will let go of its auto-input hold; the host does for all
            var holds = new PauseHolds();
            holds.Set(FreeCamera, true, out _);
            holds.Set(F12, true, out _);
            Assert.That(holds.Clear(), Is.True, "something was held");
            Assert.That(holds.Held, Is.False);
            Assert.That(holds.Count, Is.Zero);
            Assert.That(holds.Others(null), Is.EqualTo(""), "the status line names nobody");
            Assert.That(holds.Clear(), Is.False, "nothing is left to let go");
            // a hold taken afterwards is the first again: it flips the flag
            Assert.That(holds.Set(Map, true, out bool flip), Is.True);
            Assert.That(flip, Is.True, "the first hold after a clear sets the flag again");
        }

        [Test]
        public void F12ReleasingDoesNotResumeTheFreeCamerasHold()
        {
            var game = new FakeGame();
            Assert.That(game.Hold(FreeCamera, true), Is.True);
            Assert.That(game.Paused, Is.True, "the Free camera holds the game");
            game.Hold(F12, true);
            game.Hold(F12, false);
            Assert.That(game.Paused, Is.True, "F12's release leaves the Free camera's hold");
            Assert.That(game.Holds.Others(F12), Is.EqualTo("another view"), "F12's status says the game is still held");
            Assert.That(game.Flips, Is.EqualTo(1), "the native flag was set once and never cleared");
            game.Hold(FreeCamera, false);
            Assert.That(game.Paused, Is.False, "the last release resumes it");
        }

        [Test]
        public void TheMapClosingDoesNotResumeThePauseRowsHold()
        {
            var game = new FakeGame();
            var claim = new MapPauseClaim();
            // the map opens on a running game and takes the pause, as MapView.Hold does
            Assert.That(claim.Update(true, false, game.Paused), Is.EqualTo(MapPauseClaim.Action.Pause));
            game.Hold(Map, true);
            // the operations menu's Pause row holds too
            game.Hold(PauseRow, true);
            Assert.That(game.Holds.Others(Map), Is.EqualTo("the Pause row"));
            // the map closes: its claim resumes, which only lets go of its own hold
            Assert.That(claim.Update(false, false, game.Paused), Is.EqualTo(MapPauseClaim.Action.Resume));
            game.Hold(Map, false);
            Assert.That(game.Paused, Is.True, "the Pause row still holds the game");
            game.Hold(PauseRow, false);
            Assert.That(game.Paused, Is.False);
        }

        [Test]
        public void TheMapOpenedOnAHeldGameNeitherHoldsNorResumes()
        {
            var game = new FakeGame();
            var claim = new MapPauseClaim();
            game.Hold(PauseRow, true);
            Assert.That(claim.Update(true, false, game.Paused), Is.EqualTo(MapPauseClaim.Action.None), "someone else holds it");
            Assert.That(claim.Update(false, false, game.Paused), Is.EqualTo(MapPauseClaim.Action.None));
            Assert.That(game.Paused, Is.True);
        }

        [Test]
        public void AHoldIsCountedOncePerOwner()
        {
            var game = new FakeGame();
            Assert.That(game.Hold(F12, true), Is.True);
            Assert.That(game.Hold(F12, true), Is.False, "a second hold by the same owner changes nothing");
            Assert.That(game.Hold(Map, false), Is.False, "a release by an owner that never held changes nothing");
            Assert.That(game.Paused, Is.True);
            game.Hold(F12, false);
            Assert.That(game.Paused, Is.False, "one release lets go of the owner's hold");
            Assert.That(game.Flips, Is.EqualTo(2));
        }

        [Test]
        public void OthersNamesTheNamedOwnersAndCountsTheRest()
        {
            var holds = new PauseHolds();
            Assert.That(holds.Others(null), Is.EqualTo(""));
            holds.Set(F12, true, out _);
            Assert.That(holds.Others(F12), Is.EqualTo(""), "only F12 holds");
            holds.Set(Map, true, out _);
            holds.Set(FreeCamera, true, out _);
            holds.Set(new object(), true, out _);
            Assert.That(holds.Others(F12), Is.EqualTo("the room map, 2 other views"));
            Assert.That(holds.HeldBy(Map), Is.True);
            Assert.That(holds.Count, Is.EqualTo(4));
        }
    }
}
