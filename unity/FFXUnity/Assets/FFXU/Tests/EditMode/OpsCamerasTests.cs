using FFXU.Runtime;
using FFXU.Runtime.Cameras;
using FFXU.Runtime.Operations;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests
{
    /// <summary>Lane B26 / B343: the operations menu's key and rows, and the camera modes' arithmetic.</summary>
    public sealed class OpsCamerasTests
    {
        private const string Section = "OpsCamerasTests";

        [TearDown]
        public void RemoveRows() { OperationRows.Remove(Section); OperationRows.Remove(Section + " 2"); }

        // ---- the \ key ----

        [Test]
        public void BackslashIsOneOfFfxusOwnKeysSoNoTapReachesTheGame()
        {
            Assert.That(OperationsMenu.BackslashWithheld, Is.True, "\\ is withheld from the game as DIK 0x2b");
        }

        [Test]
        public void ABackslashBelongsToAnotherScreenThatHoldsTheInput()
        {
            Assert.That(OperationsMenu.TapCounts(false, false, false, false, false, false), Is.True, "in play a tap counts");
            Assert.That(OperationsMenu.TapCounts(false, true, false, false, false, false), Is.False, "another captor (a save screen, F12)");
            Assert.That(OperationsMenu.TapCounts(false, false, true, false, false, false), Is.False, "name entry: a \\ types into the name");
            Assert.That(OperationsMenu.TapCounts(false, false, false, true, false, false), Is.False, "a screen claimed Escape");
            Assert.That(OperationsMenu.TapCounts(false, false, false, false, true, false), Is.False, "the Esc menu");
            Assert.That(OperationsMenu.TapCounts(false, false, false, false, false, true), Is.False, "the room map");
            Assert.That(OperationsMenu.TapCounts(true, true, false, true, false, false), Is.True, "the open menu (its own capture and claim) still closes on a tap");
        }

        // ---- the rows ----

        [Test]
        public void RowsAreAddedWithOneCallAndStayTogetherBySection()
        {
            int version = OperationRows.Version;
            bool on = false;
            OperationRows.Toggle(Section, "First", () => on, v => on = v);
            OperationRows.Button(Section + " 2", "Other", "Go", () => { });
            float n = 1;
            OperationRows.Number(Section, "Second", () => n, v => n = v, 0, 2, .5f);
            Assert.That(OperationRows.Version, Is.GreaterThan(version));
            int first = -1, second = -1, other = -1;
            for (int i = 0; i < OperationRows.Rows.Count; i++)
            {
                var r = OperationRows.Rows[i];
                if (r.Section == Section && r.Name == "First") first = i;
                if (r.Section == Section && r.Name == "Second") second = i;
                if (r.Section == Section + " 2") other = i;
            }
            Assert.That(second, Is.EqualTo(first + 1), "a section's rows stay together whatever the order of the calls");
            Assert.That(other, Is.Not.EqualTo(first + 1));
            OperationRows.Rows[first].Change(1);
            Assert.That(on, Is.True);
            OperationRows.Rows[second].Change(1); OperationRows.Rows[second].Change(1);
            Assert.That(n, Is.EqualTo(2), "a number stops at its end");
            Assert.That(OperationRows.Rows[second].Read(), Is.EqualTo("2"));
        }

        [Test]
        public void ARowCanSayWhatHappened()
        {
            int seq = OperationRows.SaidSeq;
            OperationRows.Say("Done.");
            Assert.That(OperationRows.Said, Is.EqualTo("Done."));
            Assert.That(OperationRows.SaidSeq, Is.EqualTo(seq + 1));
        }

        [Test]
        public void ChoicesComeRound()
        {
            int at = 0;
            OperationRows.Choice(Section, "Pick", new[] { "A", "B", "C" }, () => at, v => at = v);
            var row = OperationRows.Rows[OperationRows.Rows.Count - 1];
            row.Change(-1);
            Assert.That(at, Is.EqualTo(2));
            Assert.That(row.Read(), Is.EqualTo("C"));
        }

        // ---- the suspend rules ----

        private static CameraMath.Scene Field() => new CameraMath.Scene { PlayerControl = true, Scene3d = true, Leader = true };

        [Test]
        public void TheFollowingModesRunInTheFieldWithTheControl()
        {
            var s = Field();
            Assert.That(CameraMath.Effective(CameraMode.Third, s), Is.EqualTo(CameraMode.Third));
            Assert.That(CameraMath.Effective(CameraMode.First, s), Is.EqualTo(CameraMode.First));
        }

        [Test]
        public void TheGamesCameraWinsInBattlesScenesMoviesMenus2DRoomsAndRoomChanges()
        {
            foreach (var mode in new[] { CameraMode.Third, CameraMode.First })
            {
                var s = Field(); s.Battle = true;
                Assert.That(CameraMath.Effective(mode, s), Is.EqualTo(CameraMode.Game), "battle");
                s = Field(); s.PlayerControl = false;
                Assert.That(CameraMath.Effective(mode, s), Is.EqualTo(CameraMode.Game), "a cutscene");
                s = Field(); s.Movie = true;
                Assert.That(CameraMath.Effective(mode, s), Is.EqualTo(CameraMode.Game), "a movie");
                s = Field(); s.Menu = true;
                Assert.That(CameraMath.Effective(mode, s), Is.EqualTo(CameraMode.Game), "a menu");
                s = Field(); s.Scene3d = false;
                Assert.That(CameraMath.Effective(mode, s), Is.EqualTo(CameraMode.Game), "a 2D room");
                s = Field(); s.Loading = true;
                Assert.That(CameraMath.Effective(mode, s), Is.EqualTo(CameraMode.Game), "a room change");
                s = Field(); s.Leader = false;
                Assert.That(CameraMath.Effective(mode, s), Is.EqualTo(CameraMode.Game), "no leader");
            }
        }

        [Test]
        public void FreeStaysAsAskedAndGameIsGame()
        {
            var s = new CameraMath.Scene { Battle = true, Movie = true, Menu = true };
            Assert.That(CameraMath.Effective(CameraMode.Free, s), Is.EqualTo(CameraMode.Free), "the game is paused anyway");
            Assert.That(CameraMath.Effective(CameraMode.Game, Field()), Is.EqualTo(CameraMode.Game));
        }

        [Test]
        public void SuspendingIsImmediateAndComingBackWaitsForTheSceneToSettle()
        {
            double since = -1;
            Assert.That(CameraMath.Settled(CameraMode.Third, CameraMode.Third, 0, .5, ref since), Is.EqualTo(CameraMode.Game), "the first clear frame waits");
            Assert.That(CameraMath.Settled(CameraMode.Third, CameraMode.Third, .49, .5, ref since), Is.EqualTo(CameraMode.Game));
            Assert.That(CameraMath.Settled(CameraMode.Third, CameraMode.Third, .5, .5, ref since), Is.EqualTo(CameraMode.Third), "back after the settle");
            Assert.That(CameraMath.Settled(CameraMode.Third, CameraMode.Game, .6, .5, ref since), Is.EqualTo(CameraMode.Game), "a battle: at once");
            Assert.That(since, Is.EqualTo(-1));
            Assert.That(CameraMath.Settled(CameraMode.Third, CameraMode.Third, .7, .5, ref since), Is.EqualTo(CameraMode.Game), "a control that flickers back for a frame doesn't bring it back");
            Assert.That(CameraMath.Settled(CameraMode.Free, CameraMode.Free, .7, .5, ref since), Is.EqualTo(CameraMode.Free), "Free never waits");
        }

        // ---- the input turn ----

        [Test]
        public void TheSameViewTurnsNothing()
        {
            var t = CameraMath.TurnFor(new Vector2(0, 1), new Vector2(0, 1));
            Assert.That(t.x, Is.EqualTo(1).Within(1e-5)); Assert.That(t.w, Is.EqualTo(1).Within(1e-5));
            Assert.That(t.y, Is.EqualTo(0).Within(1e-5)); Assert.That(t.z, Is.EqualTo(0).Within(1e-5));
            Assert.That(CameraMath.TurnDirections(1, t), Is.EqualTo(1));
        }

        /// <summary>
        /// The view looks east (+x) while the game's camera looks north (+z): forward on the screen must reach the game as
        /// right (the game camera's frame), so the leader walks east, away from the view.
        /// </summary>
        [Test]
        public void ForwardInATurnedViewWalksAwayFromThatView()
        {
            Vector2 view = new Vector2(1, 0), game = new Vector2(0, 1);
            var t = CameraMath.TurnFor(view, game);
            var pressed = CameraMath.Apply(t, new Vector2(0, 1));
            Assert.That(pressed.x, Is.EqualTo(1).Within(1e-5), "forward in the view is right in the game camera's frame");
            Assert.That(pressed.y, Is.EqualTo(0).Within(1e-5));
            // the game moves along its right for "right": (game.y, -game.x) = east, the view's forward
            var gameRight = new Vector2(game.y, -game.x);
            var walked = game * pressed.y + gameRight * pressed.x;
            Assert.That(Vector2.Angle(walked, view), Is.LessThan(1e-3));
            Assert.That(CameraMath.TurnDirections(1, t), Is.EqualTo(8), "the up arrow becomes the right arrow");
            Assert.That(CameraMath.TurnDirections(4, t), Is.EqualTo(1), "left becomes up");
        }

        [Test]
        public void EveryViewMapsEachArrowToWithin22AndAHalfDegrees()
        {
            var game = new Vector2(0, 1);
            var gameRight = new Vector2(game.y, -game.x);
            for (int degrees = 0; degrees < 360; degrees += 5)
            {
                float r = degrees * Mathf.Deg2Rad;
                var view = new Vector2(Mathf.Sin(r), Mathf.Cos(r));
                var viewRight = new Vector2(view.y, -view.x);
                var t = CameraMath.TurnFor(view, game);
                foreach (var (bits, wanted) in new[] { (1, view), (2, -view), (8, viewRight), (4, -viewRight), (9, (view + viewRight).normalized) })
                {
                    int sent = CameraMath.TurnDirections(bits, t);
                    var d = new Vector2(((sent & 8) != 0 ? 1 : 0) - ((sent & 4) != 0 ? 1 : 0), ((sent & 1) != 0 ? 1 : 0) - ((sent & 2) != 0 ? 1 : 0));
                    var walked = game * d.y + gameRight * d.x;
                    Assert.That(Vector2.Angle(walked, wanted), Is.LessThanOrEqualTo(22.5f + 1e-3f), $"view {degrees}°, bits {bits} sent {sent}");
                }
            }
        }

        [Test]
        public void OppositeArrowsCancelAndNothingPressedStaysNothing()
        {
            var t = CameraMath.TurnFor(new Vector2(1, 0), new Vector2(0, 1));
            Assert.That(CameraMath.TurnDirections(0, t), Is.EqualTo(0));
            Assert.That(CameraMath.TurnDirections(1 | 2, t), Is.EqualTo(3), "up and down together stay as the game would read them");
        }

        [Test]
        public void TheStickTurnsExactlyAndKeepsItsLength()
        {
            var t = CameraMath.TurnFor(new Vector2(1, 0), new Vector2(0, 1));
            short x = 0, y = 32767;
            CameraMath.TurnStick(ref x, ref y, t);
            Assert.That(x, Is.EqualTo(32767)); Assert.That(y, Is.EqualTo(0));
            var t45 = CameraMath.TurnFor(new Vector2(Mathf.Sqrt(.5f), Mathf.Sqrt(.5f)), new Vector2(0, 1));
            x = 0; y = 20000;
            CameraMath.TurnStick(ref x, ref y, t45);
            Assert.That(new Vector2(x, y).magnitude, Is.EqualTo(20000).Within(2));
            Assert.That(Vector2.Angle(new Vector2(x, y), new Vector2(1, 1)), Is.LessThan(.1f));
            short zx = 0, zy = 0;
            CameraMath.TurnStick(ref zx, ref zy, t45);
            Assert.That(zx, Is.EqualTo(0)); Assert.That(zy, Is.EqualTo(0));
        }

        [Test]
        public void TheWalkAngleIsOnTheGround()
        {
            Assert.That(CameraMath.WalkAngle(new Vector3(0, 5, 10), new Vector3(0, -3, 1)), Is.EqualTo(0).Within(1e-3));
            Assert.That(CameraMath.WalkAngle(new Vector3(10, 0, 0), new Vector3(0, 0, 1)), Is.EqualTo(90).Within(1e-3));
            Assert.That(CameraMath.WalkAngle(Vector3.zero, Vector3.forward), Is.EqualTo(180), "no walk is no pass");
        }

        // ---- the third-person camera's wall clamp ----

        /// <summary>A floor that is the square |x|, |z| ≤ 50 at height 0: outside it the distance to its edge.</summary>
        private static Vector2 Square(float x, float z)
        {
            float dx = Mathf.Max(0, Mathf.Abs(x) - 50), dz = Mathf.Max(0, Mathf.Abs(z) - 50);
            return new Vector2(Mathf.Sqrt(dx * dx + dz * dz), 0);
        }

        [Test]
        public void TheBoomStaysWholeInTheOpen()
        {
            var at = CameraMath.ClampBoom(new Vector3(0, 15, 0), new Vector3(0, 30, -40), Square, 6, 3, 10);
            Assert.That(at.z, Is.EqualTo(-40).Within(1e-3)); Assert.That(at.y, Is.EqualTo(30).Within(1e-3));
        }

        [Test]
        public void TheBoomIsPulledInAtAWall()
        {
            // the leader near the south wall; the boom would reach 60 units past it
            var at = CameraMath.ClampBoom(new Vector3(0, 15, -40), new Vector3(0, 30, -110), Square, 6, 3, 10);
            Assert.That(Square(at.x, at.z).x, Is.LessThanOrEqualTo(6 + 1e-3f), "no further past the floor's edge than the margin");
            Assert.That(at.z, Is.GreaterThan(-57).And.LessThan(-44), "pulled in to the wall, not to the leader");
        }

        [Test]
        public void TheBoomKeepsItsShortestLengthAndClearsTheFloor()
        {
            // the leader at the wall itself: the boom is all outside, so it keeps its least length
            var at = CameraMath.ClampBoom(new Vector3(0, 15, -50), new Vector3(0, 15, -100), Square, 0, 3, 10);
            Assert.That((at - new Vector3(0, 15, -50)).magnitude, Is.EqualTo(10).Within(1e-3));
            // a boom that dips under the floor is lifted above it
            var low = CameraMath.ClampBoom(new Vector3(0, 5, 0), new Vector3(0, -20, -20), Square, 6, 3, 10);
            Assert.That(low.y, Is.GreaterThanOrEqualTo(3 - 1e-3f));
        }

        [Test]
        public void TheOrbitSitsBehindAndAboveThePivot()
        {
            var at = CameraMath.Orbit(Vector3.zero, 0, 30, 10);
            Assert.That(at.z, Is.LessThan(0), "behind, for a view looking +z");
            Assert.That(at.y, Is.EqualTo(5).Within(1e-3), "above by sin 30° of the distance");
            Assert.That(at.magnitude, Is.EqualTo(10).Within(1e-3));
        }

        [Test]
        public void FollowingIsFramerateIndependent()
        {
            float one = CameraMath.Follow(.02f, .1f);
            float two = 1 - (1 - CameraMath.Follow(.01f, .1f)) * (1 - CameraMath.Follow(.01f, .1f));
            Assert.That(two, Is.EqualTo(one).Within(1e-5));
            Assert.That(CameraMath.Follow(.02f, 0), Is.EqualTo(1));
        }

        [Test]
        public void VfxCullBypassIsOnOnlyForOwnCamerasUnlessDisabled()
        {
            Assert.That(CameraMath.BypassVfxCull(CameraMode.Game, false), Is.False, "Game camera keeps the game's exact cull");
            Assert.That(CameraMath.BypassVfxCull(CameraMode.Third, false), Is.True, "Third person bypasses game camera VFX cull");
            Assert.That(CameraMath.BypassVfxCull(CameraMode.First, false), Is.True, "First person bypasses game camera VFX cull");
            Assert.That(CameraMath.BypassVfxCull(CameraMode.Free, false), Is.True, "Free camera bypasses game camera VFX cull");
            Assert.That(CameraMath.BypassVfxCull(CameraMode.Third, true), Is.False, "disabled flag restores game camera cull");
            Assert.That(CameraMath.BypassVfxCull(CameraMode.First, true), Is.False);
            Assert.That(CameraMath.BypassVfxCull(CameraMode.Free, true), Is.False);
        }
    }

    /// <summary>UBC-1 and UBC-2: a refused pause is not a pause, and a capped speed is not saved.</summary>
    public sealed class BuiltInRowsTests
    {
        [Test]
        public void ARefusedPauseIsNotPausedAndStepWaitsForARealHold()
        {
            var refused = BuiltInRows.PauseDecisionOf(true, refused: true, "Not during a shared multiplayer battle.");
            Assert.That(refused.Paused, Is.False, "the row must not read Paused while the battle keeps running");
            Assert.That(refused.Said, Is.EqualTo("Not during a shared multiplayer battle."));
            Assert.That(BuiltInRows.PauseDecisionOf(true, true, "").Said, Is.EqualTo("The game would not pause."));
            Assert.That(BuiltInRows.PauseDecisionOf(true, true, null).Said, Is.EqualTo("The game would not pause."));

            var held = BuiltInRows.PauseDecisionOf(true, false, null);
            Assert.That(held.Paused, Is.True);
            Assert.That(held.Said, Does.Contain("paused"));
            var running = BuiltInRows.PauseDecisionOf(false, false, null);
            Assert.That(running.Paused, Is.False);
            Assert.That(running.Said, Is.EqualTo("The game runs."));

            Assert.That(BuiltInRows.StepAllowed(false, false), Is.False, "a refused pause leaves nothing held");
            Assert.That(BuiltInRows.StepAllowed(true, false), Is.True, "the game is parked");
            Assert.That(BuiltInRows.StepAllowed(false, true), Is.True, "a hold is in force before the park lands");
        }

        [Test]
        public void AClampedSpeedIsShownFromTheClockAndIsNotSaved()
        {
            Assert.That(BuiltInRows.SpeedRowText(4, 1), Is.EqualTo("×1"), "the row shows the clock, not the stored ask");
            Assert.That(BuiltInRows.SpeedRowText(4, 4), Is.EqualTo("×4"));
            Assert.That(BuiltInRows.SpeedRowText(4, 2), Is.EqualTo("×2"), "a movie cap is what the row shows");
            Assert.That(BuiltInRows.SpeedStepBase(4, 1, playerBase: 4, hasPlayer: true), Is.EqualTo(1),
                "a shared battle steps from the clock, not the stored ask");
            Assert.That(BuiltInRows.SpeedStepBase(1, 1, playerBase: 4, hasPlayer: true), Is.EqualTo(4),
                "a mini-game's ×1 is not a cap: the step still starts from the player's speed");

            // native set_speed returns the ask and stores it, while the clock stays at ×1
            double before = 4;
            double baseSpeed = BuiltInRows.SpeedStepBase(before, 1, 4, true);
            var shared = BuiltInRows.DecideSpeedPress(before, baseSpeed, direction: 1, setReturn: 1.5, storedAfter: 1.5, runningAfter: 1);
            Assert.That(shared.Persist, Is.False, "a rejected speed is not written to settings");
            Assert.That(shared.Restore, Is.True, "the stored ask is put back so the battle's end does not jump");
            Assert.That(shared.Said, Is.EqualTo("Shared battles run at ×1."));

            var movie = BuiltInRows.DecideSpeedPress(4, BuiltInRows.SpeedStepBase(4, 2, 4, true), 1, setReturn: 3, storedAfter: 3, runningAfter: 2);
            Assert.That(movie.Persist, Is.False);
            Assert.That(movie.Restore, Is.True);
            Assert.That(movie.Said, Is.EqualTo("A movie runs at most at ×2."));

            // the return itself can be the clock (it is not, today): still not saved
            var returnedClock = BuiltInRows.DecideSpeedPress(1, 1, 1, setReturn: 1, storedAfter: 1.5, runningAfter: 1);
            Assert.That(returnedClock.Persist, Is.False);
            Assert.That(returnedClock.Restore, Is.True);

            var taken = BuiltInRows.DecideSpeedPress(1, BuiltInRows.SpeedStepBase(1, 1, 1, false), 1, setReturn: 1.5, storedAfter: 1.5, runningAfter: 1.5);
            Assert.That(taken.Persist, Is.True);
            Assert.That(taken.Restore, Is.False);
            Assert.That(taken.Said, Is.EqualTo("Game speed ×1.5."));
        }
    }
}
