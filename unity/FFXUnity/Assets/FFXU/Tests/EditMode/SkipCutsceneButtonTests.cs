// FFXU (lane B344, cutscene-skip-fast): the "Skip cutscene" button's rules (owner report 1542).
using FFXU.Api;
using FFXU.Runtime;
using FFXU.Runtime.UI;
using NUnit.Framework;

namespace FFXU.Tests
{
    public sealed class SkipCutsceneButtonTests
    {
        private static SkipCutsceneButton.Controller Ctl() => new SkipCutsceneButton.Controller();

        /// <summary>Runs a cutscene from t=0 to <paramref name="until"/> in 0.1 s frames with no mouse movement.</summary>
        private static void Run(SkipCutsceneButton.Controller c, double from, double until, bool cutscene = true)
        {
            for (double t = from; t < until; t += 0.1) c.Tick(cutscene, true, false, false, false, t);
        }

        [Test]
        public void HiddenBeforeTheCutsceneHasRunFourSecondsEvenWithTheMouseMoving()
        {
            var c = Ctl();
            for (double t = 0; t < 3.95; t += 0.1)
                Assert.That(c.Tick(true, true, false, false, true, t), Is.False, $"t={t:F1}");
            Assert.That(c.Tick(true, true, false, false, true, 4.0), Is.True, "shown at 4 s while the mouse moves");
        }

        [Test]
        public void ShownOnlyWhileTheMouseMovesAndHiddenAfterTheSameIdleDelayAsSkipFmv()
        {
            var c = Ctl();
            Run(c, 0, 5);
            Assert.That(c.Tick(true, true, false, false, false, 5.0), Is.False, "no mouse movement: hidden");
            Assert.That(c.Tick(true, true, false, false, true, 5.1), Is.True, "the mouse moves: shown");
            double idle = SkipCutsceneButton.Controller.IdleHideSeconds;
            Assert.That(idle, Is.EqualTo(SkipFmvButton.Controller.IdleHideSeconds));
            Run(c, 5.2, 5.1 + idle - 0.1); // frames go on with the mouse still
            Assert.That(c.Tick(true, true, false, false, false, 5.1 + idle - 0.05), Is.True);
            Assert.That(c.Tick(true, true, false, false, false, 5.1 + idle + 0.05), Is.False, "hidden after sitting still");
        }

        [Test]
        public void AMoveBeforeTheFourSecondsShowsItWhenTheyAreUpIfStillRecent()
        {
            var c = Ctl();
            Run(c, 0, 2.5);
            c.Tick(true, true, false, false, true, 2.5);
            Run(c, 2.6, 4.0);
            Assert.That(c.Tick(true, true, false, false, false, 4.0), Is.True, "moved 1.5 s ago, within the idle delay");
        }

        [Test]
        public void ANewCutsceneStartsItsOwnFourSecondClock()
        {
            var c = Ctl();
            Run(c, 0, 5);
            Assert.That(c.Tick(true, true, false, false, true, 5.0), Is.True);
            Run(c, 5.1, 6.5, cutscene: false); // control back: the scene ended
            Assert.That(c.Visible, Is.False);
            Assert.That(c.Tick(true, true, false, false, true, 6.5), Is.False, "the next scene has run 0 s");
            Run(c, 6.6, 10.5);
            Assert.That(c.Tick(true, true, false, false, true, 10.6), Is.True);
        }

        [Test]
        public void ABlinkShorterThanTheGapIsTheSameCutscene()
        {
            var c = Ctl();
            Run(c, 0, 3.0);
            c.Tick(false, true, false, false, false, 3.0); // one frame of control, a choice closing
            Run(c, 3.1, 4.1);
            Assert.That(c.Tick(true, true, false, false, true, 4.1), Is.True, "the clock went on through the blink");
        }

        [Test]
        public void NeverBesideSkipFmvOrSkipTutorialNorWhileASkipRunsNorSwitchedOff()
        {
            var c = Ctl();
            Run(c, 0, 5);
            Assert.That(c.Tick(true, true, otherSkipShown: true, skipping: false, pointerMoved: true, now: 5.0), Is.False, "Skip FMV / tutorial up");
            Assert.That(c.Tick(true, true, false, skipping: true, pointerMoved: true, now: 5.1), Is.False, "a skip runs");
            Assert.That(c.Tick(true, settingEnabled: false, otherSkipShown: false, skipping: false, pointerMoved: true, now: 5.2), Is.False, "setting off");
            Assert.That(c.Tick(true, true, false, false, true, 5.3), Is.True);
        }

        [Test]
        public void AClickStartsTheSkipOnlyWhileShown()
        {
            var c = Ctl();
            int starts = 0;
            Run(c, 0, 5);
            Assert.That(c.Click(true, true, false, false, 5.0, () => { starts++; return true; }), Is.False, "hidden: no start");
            c.Tick(true, true, false, false, true, 5.0);
            Assert.That(c.Click(true, true, false, false, 5.05, () => { starts++; return true; }), Is.True);
            Assert.That(starts, Is.EqualTo(1));
            Assert.That(c.Click(true, true, false, skipping: true, now: 5.1, skip: () => { starts++; return true; }), Is.False, "never cancels a running skip");
            Assert.That(starts, Is.EqualTo(1));
        }

        [Test]
        public void ItShowsOnlyOverACutsceneTheSkipCouldStartOn()
        {
            var scene = new Snapshot { Update = 10, World = new World { Map = 17 } };
            Assert.That(SkipCutsceneButton.InEngineCutscene(scene, false, false), Is.True);
            Assert.That(SkipCutsceneButton.InEngineCutscene(scene, movieActive: true, uiBlocked: false), Is.False, "a movie: Skip FMV's");
            Assert.That(SkipCutsceneButton.InEngineCutscene(scene, false, uiBlocked: true), Is.False);
            var control = new Snapshot { Update = 10, World = new World { Map = 17, PlayerControl = true } };
            Assert.That(SkipCutsceneButton.InEngineCutscene(control, false, false), Is.False, "the player walks: no cutscene");
            var choice = new Snapshot { Update = 10, World = new World { Map = 17 } };
            choice.Messages.Add(new Message { Window = 0, State = 2, Mode = 0x22, Choice = 0, Flags = 0x0200, Text = new byte[] { 1 } });
            Assert.That(SkipCutsceneButton.InEngineCutscene(choice, false, false), Is.False, "a choice is the player's");
            var tutorial = new Snapshot { Update = 10, World = new World { Map = 17 } };
            tutorial.Menus.MainMask = CutsceneSkip.TutorialMenuMask;
            Assert.That(SkipCutsceneButton.InEngineCutscene(tutorial, false, false), Is.False, "the tutorial has its own button");
            var loading = new Snapshot { Update = 10, World = new World { Map = 17, SceneLoading = true } };
            Assert.That(SkipCutsceneButton.InEngineCutscene(loading, false, false), Is.False);
            Assert.That(SkipCutsceneButton.InEngineCutscene(null, false, false), Is.False);
        }

        [Test]
        public void TheSettingDefaultsOnAndTheCommandLineWins()
        {
            Assert.That(new UserSettings().SkipCutsceneButton, Is.True);
            Assert.That(SkipCutsceneButton.SettingEnabled(true, "off"), Is.False);
            Assert.That(SkipCutsceneButton.SettingEnabled(false, "on"), Is.True);
            Assert.That(SkipCutsceneButton.SettingEnabled(false, null), Is.False);
        }
    }
}
