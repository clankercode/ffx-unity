using System;
using System.IO;
using FFXU.Runtime;
using FFXU.Runtime.UI;
using FFXU.Runtime.UI.Cloister;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests
{
    /// <summary>
    /// Lane B443 item 1 (the owner's bvyt11 report, build 202: "changing the game speed back made it like 0.25x or
    /// something super slow"). The Bevelle conveyor holds the game at ×1 (<see cref="MinigameSpeed"/>, reason 9); the
    /// speed keys stepped from that ×1 instead of the player's speed, so the player who pressed down from ×4 landed
    /// on ×0.5, and the hold forgot their pick or gave its old speed back over a ×1 they chose. A fake game plays the
    /// keys' rule: <see cref="PlayerSpeed"/>, one step, <see cref="MinigameSpeed.NoteHandSpeed"/>.
    /// </summary>
    public sealed class SpeedRestoreTests
    {
        private sealed class Fake
        {
            public readonly MinigameSpeed Rule = new MinigameSpeed();
            public double Speed = 1;
            public double Now;

            public void Frame(int reason, double dt = 1.0 / 60)
            {
                Now += dt;
                if (Rule.Tick(reason, Speed, Now, out double target) != MinigameSpeed.Action.None) Speed = target;
            }

            public void Quiet(double seconds)
            {
                for (double t = 0; t < seconds; t += 0.1) Frame(0, 0.1);
            }

            /// <summary>A speed key, as PauseView.StepSpeed / BuiltInRows.StepSpeed do it.</summary>
            public void Key(int step)
            {
                Speed = UserSettings.Speeds[UserSettings.StepSpeed(Rule.PlayerSpeed(Speed), step)];
                Rule.NoteHandSpeed();
            }

            /// <summary>The Game page's button, a mod's request, the developer panel: a speed set outright.</summary>
            public void Pick(double speed)
            {
                Speed = speed;
                Rule.NoteHandSpeed();
            }
        }

        private const int Conveyor = 9;

        [Test]
        public void ASpeedKeyDuringTheConveyorStepsFromThePlayersSpeedNotTheHeldX1()
        {
            var g = new Fake { Speed = 4 };
            g.Frame(Conveyor);
            Assert.AreEqual(1, g.Speed, "the conveyor runs at x1");
            Assert.AreEqual(4, g.Rule.PlayerSpeed(g.Speed), "the player's speed is still x4");
            g.Key(-1);
            Assert.AreEqual(3, g.Speed, "x4 one step down is x3, never x0.5");
            for (int i = 0; i < 60; i++) g.Frame(Conveyor);
            Assert.AreEqual(3, g.Speed, "a pick by hand is not dropped again while the conveyor runs");
            g.Quiet(MinigameSpeed.ReleaseSeconds + 0.3);
            Assert.AreEqual(3, g.Speed, "and nothing is given back over it");
        }

        [Test]
        public void TheOwnersBvyt11SequenceEndsAtTheSpeedTheyChose()
        {
            // the report's log: holds at x3, x2, x8, x3, x2, x4 with keys pressed between them and no "over" line for
            // several; replayed as hold, key, hold, so a step never starts from the hold's x1
            var g = new Fake { Speed = 3 };
            foreach (int step in new[] { -1, 1, 1, -1, -1, 1, 1 })
            {
                double before = g.Rule.Held ? g.Rule.PlayerSpeed(g.Speed) : g.Speed;
                g.Frame(Conveyor);
                g.Key(step);
                double expected = UserSettings.Speeds[UserSettings.StepSpeed(before, step)];
                Assert.AreEqual(expected, g.Speed, $"x{before} step {step}");
                g.Quiet(0.5); // between belts: a short gap keeps the hold
            }
            g.Quiet(MinigameSpeed.ReleaseSeconds + 0.3);
            Assert.GreaterOrEqual(g.Speed, 1, "never left below x1 by keys that only went back up to it");
            Assert.IsFalse(g.Rule.Held);
        }

        [Test]
        public void StepsDownToX1DuringAHoldStayAtX1()
        {
            // the hold used to give x4 back over a x1 the player chose (Restore only checked the game was at x1)
            var g = new Fake { Speed = 4 };
            g.Frame(MinigameSpeed.MenuReason);
            g.Pick(1);
            g.Quiet(1);
            Assert.AreEqual(1, g.Speed, "the player's x1 is kept");
            var m = new Fake { Speed = 2 };
            m.Frame(Conveyor);
            m.Key(-1); // x2 -> x1.5
            m.Key(-1); // x1.5 -> x1 (from the player's speed)
            Assert.AreEqual(1, m.Speed);
            m.Quiet(MinigameSpeed.ReleaseSeconds + 0.3);
            Assert.AreEqual(1, m.Speed);
        }

        [Test]
        public void WithoutAHandPickTheHoldStillGivesTheSpeedBack()
        {
            var g = new Fake { Speed = 8 };
            g.Frame(Conveyor);
            Assert.AreEqual(8, g.Rule.PlayerSpeed(g.Speed));
            g.Quiet(MinigameSpeed.ReleaseSeconds + 0.3);
            Assert.AreEqual(8, g.Speed);
            Assert.AreEqual(8, g.Rule.PlayerSpeed(g.Speed), "no hold: the game's speed is the player's");
        }

        [Test]
        public void PlayerSpeedIsTheGamesWhenNoHoldChangedIt()
        {
            var g = new Fake { Speed = 0.5 };
            g.Frame(Conveyor); // held, but x0.5 is left alone
            Assert.IsTrue(g.Rule.Held);
            Assert.AreEqual(0.5, g.Rule.PlayerSpeed(g.Speed));
            g.Key(1);
            Assert.AreEqual(1, g.Speed);
            Assert.IsFalse(g.Rule.NoteHandSpeed(), "nothing to give back, nothing taken back");
        }

        [Test]
        public void EverySpeedSetterStepsFromAndTellsThePlayersSpeed()
        {
            // the class: every path that sets a speed by hand starts from the player's speed (a step) and tells the
            // holds (NoteHandPickedSpeed), so no setter can leave a hold to give an old speed back over it
            string pause = Source("UI/PauseView.cs");
            string step = Between(pause, "private void StepSpeed(FfxGame game, int step)", "private void TickMinigame");
            StringAssert.Contains("UserSettings.StepSpeed(PlayerSpeed(game), step)", step);
            StringAssert.Contains("NoteHandPickedSpeed();", step);
            StringAssert.Contains("_minigame.NoteHandSpeed()", Between(pause, "internal void NoteHandPickedSpeed()", "internal double PlayerSpeed"));
            StringAssert.Contains("_options.HandPickedSpeed = NoteHandPickedSpeed;", pause);
            StringAssert.Contains("_skip.OnChord(host.View.Current, movieActive, _skipMovie, uiBlocked, PlayerSpeed(game)", pause);

            string rows = Source("Operations/BuiltInRows.cs");
            string rowStep = Between(rows, "private static void StepSpeed(int direction)", "internal static void SetPaused");
            StringAssert.Contains("pause.PlayerSpeed(game)", rowStep);
            StringAssert.Contains("NoteHandPickedSpeed()", rowStep);

            StringAssert.Contains("NoteHandPickedSpeed()", Between(Source("Modding/ModRuntime.cs"), "public string RequestSpeed(double speed)", "return null;"));
            StringAssert.Contains("NoteHandPickedSpeed()", Between(Source("Debug/StateOverlay.cs"), "Core speed (0.25", "Pause updates"));
            StringAssert.Contains("HandPickedSpeed?.Invoke()", Between(Source("UI/OptionsPanel.cs"), "_speed = ChoiceRow(GamePage, \"Game speed\"", "description:"));

            string cloister = Source("UI/Cloister/CloisterView.cs");
            Assert.AreEqual(2, Count(cloister, "_savedSpeed = PlayerSpeed("), "both cloister holds save the player's speed");
            // review of B443: every hold that gives a speed back hears of a hand pick, the cloister's ×8 too
            StringAssert.Contains("Cloister?.NoteHandSpeed()", Between(pause, "internal void NoteHandPickedSpeed()", "internal double PlayerSpeed"));
            StringAssert.Contains("CloisterRules.SpeedToGiveBack(game.Speed, _savedSpeed, _handPicked)", Between(cloister, "private void ReleaseSpeed(", "private void MoveCursor"));
        }

        [Test]
        public void TheCloisterSkipGivesBackOnlyItsOwnX8()
        {
            const double skip = CutsceneSkip.CloisterSkipSpeed;
            Assert.AreEqual(2, CloisterRules.SpeedToGiveBack(skip, 2, handPicked: false), "the skip's x8 goes back to x2");
            Assert.IsNull(CloisterRules.SpeedToGiveBack(3, 2, handPicked: false), "a speed that is not the skip's stays");
            // the review's case: x8 is also a speed on the player's list; picked by hand while the skip ran, it stays
            Assert.IsNull(CloisterRules.SpeedToGiveBack(skip, 2, handPicked: true), "a hand-picked x8 is kept");
            Assert.IsNull(CloisterRules.SpeedToGiveBack(4, 2, handPicked: true));
        }

        private static int Count(string text, string what)
        {
            int n = 0;
            for (int i = text.IndexOf(what, StringComparison.Ordinal); i >= 0; i = text.IndexOf(what, i + 1, StringComparison.Ordinal)) n++;
            return n;
        }

        private static string Source(string path) =>
            File.ReadAllText(Path.Combine(Application.dataPath, "FFXU/Runtime", path));

        private static string Between(string text, string from, string to)
        {
            int a = text.IndexOf(from, StringComparison.Ordinal);
            Assert.That(a, Is.GreaterThanOrEqualTo(0), from + " is in the source");
            int b = text.IndexOf(to, a + from.Length, StringComparison.Ordinal);
            Assert.That(b, Is.GreaterThan(a), to + " follows " + from);
            return text.Substring(a, b - a);
        }
    }
}
