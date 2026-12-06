// FFXU (lane B98, msg-skip): EditMode tests for the unvoiced message lock rule, exclusions, setting, and OptionsPanel row.
using System;
using System.IO;
using FFXU.Runtime;
using FFXU.Runtime.UI;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Tests
{
    public sealed class MsgSkipTests
    {
        [Test]
        public void FastLockCutsUnvoicedLockToOneTenthWithFloorAndSpeedScaling()
        {
            // Lock of N ticks -> ceil(N / 10) ticks in Fast mode.
            Assert.That(MessageSkip.EffectiveLockTicks(100, MessageSkip.WindowKind.UnvoicedDialogue, fastMode: true), Is.EqualTo(10));
            Assert.That(MessageSkip.EffectiveLockTicks(85, MessageSkip.WindowKind.UnvoicedDialogue, fastMode: true), Is.EqualTo(9));
            Assert.That(MessageSkip.EffectiveLockTicks(30, MessageSkip.WindowKind.UnvoicedDialogue, fastMode: true), Is.EqualTo(3));
            Assert.That(MessageSkip.EffectiveLockTicks(10, MessageSkip.WindowKind.UnvoicedDialogue, fastMode: true), Is.EqualTo(1));
            Assert.That(MessageSkip.EffectiveLockTicks(0, MessageSkip.WindowKind.UnvoicedDialogue, fastMode: true), Is.EqualTo(0));

            // Kilika map 46 line (85 ticks -> 9 ticks): scales with game speed (0.30 s at 1x, 0.15 s at 2x),
            // then clamped by the 0.15 s real-time floor at 4x.
            Assert.That(MessageSkip.EffectiveLockSeconds(85, MessageSkip.WindowKind.UnvoicedDialogue, fastMode: true, gameSpeed: 1.0),
                Is.EqualTo(0.30).Within(1e-6));
            Assert.That(MessageSkip.EffectiveLockSeconds(85, MessageSkip.WindowKind.UnvoicedDialogue, fastMode: true, gameSpeed: 2.0),
                Is.EqualTo(0.15).Within(1e-6));
            Assert.That(MessageSkip.EffectiveLockSeconds(85, MessageSkip.WindowKind.UnvoicedDialogue, fastMode: true, gameSpeed: 4.0),
                Is.EqualTo(MessageSkip.FloorSeconds).Within(1e-6));

            // Short line (30 ticks -> 3 ticks = 0.10 s at 1x) is held by the 0.15 s real-time floor.
            Assert.That(MessageSkip.EffectiveLockSeconds(30, MessageSkip.WindowKind.UnvoicedDialogue, fastMode: true, gameSpeed: 1.0),
                Is.EqualTo(MessageSkip.FloorSeconds).Within(1e-6));
        }

        [Test]
        public void PressInsideLockFinishesCrawlAndDoublePressClosesOnlyOneLine()
        {
            // Kilika line (85 ticks -> 9 ticks, 0.15 s floor): press before 9 ticks OR before 0.15 s holds.
            Assert.That(
                MessageSkip.DecidePress(85, elapsedTicks: 3, elapsedSeconds: 0.08, MessageSkip.WindowKind.UnvoicedDialogue, fastMode: true),
                Is.EqualTo(MessageSkip.PressOutcome.FinishCrawlAndHold));
            Assert.That(
                MessageSkip.DecidePress(85, elapsedTicks: 6, elapsedSeconds: 0.20, MessageSkip.WindowKind.UnvoicedDialogue, fastMode: true),
                Is.EqualTo(MessageSkip.PressOutcome.FinishCrawlAndHold),
                "still inside 9-tick lock at 1x");
            Assert.That(
                MessageSkip.DecidePress(85, elapsedTicks: 9, elapsedSeconds: 0.075, MessageSkip.WindowKind.UnvoicedDialogue, fastMode: true),
                Is.EqualTo(MessageSkip.PressOutcome.FinishCrawlAndHold),
                "still inside 0.15 s real-time floor at 4x");
            Assert.That(
                MessageSkip.DecidePress(85, elapsedTicks: 9, elapsedSeconds: 0.15, MessageSkip.WindowKind.UnvoicedDialogue, fastMode: true),
                Is.EqualTo(MessageSkip.PressOutcome.Dismiss));

            // Two consecutive unvoiced lines; double press 50 ms apart once Line 1 is unlocked.
            // Press 1 at t=0.30 s (9 ticks) dismisses Line 1; Line 2 opens ~17 ms later;
            // Press 2 at t=0.35 s lands only ~33 ms after Line 2 opened (< 0.15 s floor) -> held!
            Assert.That(
                MessageSkip.DecidePress(30, elapsedTicks: 9, elapsedSeconds: 0.30, MessageSkip.WindowKind.UnvoicedDialogue, fastMode: true),
                Is.EqualTo(MessageSkip.PressOutcome.Dismiss),
                "first press closes Line 1");
            Assert.That(
                MessageSkip.DecidePress(24, elapsedTicks: 3, elapsedSeconds: 0.033, MessageSkip.WindowKind.UnvoicedDialogue, fastMode: true),
                Is.EqualTo(MessageSkip.PressOutcome.FinishCrawlAndHold),
                "second press 50 ms later cannot close Line 2");
        }

        [Test]
        public void VoicedTimedCaptionChoiceNumberTutorialBattleAndClassicKeepOriginalLock()
        {
            const int n = 90;

            // Classic mode gives N unchanged.
            Assert.That(MessageSkip.EffectiveLockTicks(n, MessageSkip.WindowKind.UnvoicedDialogue, fastMode: false), Is.EqualTo(n));
            Assert.That(MessageSkip.DecidePress(n, elapsedTicks: 20, elapsedSeconds: 0.50, MessageSkip.WindowKind.UnvoicedDialogue, fastMode: false),
                Is.EqualTo(MessageSkip.PressOutcome.Untouched));

            // Voiced lines (whether flagged as VoicedDialogue or runtime voicePlaying) wait for the voice.
            Assert.That(MessageSkip.EffectiveLockTicks(n, MessageSkip.WindowKind.VoicedDialogue, fastMode: true), Is.EqualTo(n));
            Assert.That(MessageSkip.EffectiveLockTicks(n, MessageSkip.WindowKind.UnvoicedDialogue, fastMode: true, voicePlaying: true), Is.EqualTo(n));
            Assert.That(MessageSkip.DecidePress(n, elapsedTicks: 20, elapsedSeconds: 0.50, MessageSkip.WindowKind.VoicedDialogue, fastMode: true),
                Is.EqualTo(MessageSkip.PressOutcome.Untouched));
            Assert.That(MessageSkip.DecidePress(n, elapsedTicks: 20, elapsedSeconds: 0.50, MessageSkip.WindowKind.UnvoicedDialogue, fastMode: true, voicePlaying: true),
                Is.EqualTo(MessageSkip.PressOutcome.Untouched));

            // Timed auto-close captions, choice windows, number entry, tutorials, and battle messages stay untouched.
            foreach (var excluded in new[]
            {
                MessageSkip.WindowKind.TimedCaption,
                MessageSkip.WindowKind.Choice,
                MessageSkip.WindowKind.NumberEntry,
                MessageSkip.WindowKind.Tutorial,
                MessageSkip.WindowKind.Battle,
            })
            {
                Assert.That(MessageSkip.EffectiveLockTicks(n, excluded, fastMode: true), Is.EqualTo(n), excluded + " keeps N");
                Assert.That(MessageSkip.DecidePress(n, elapsedTicks: 20, elapsedSeconds: 0.50, excluded, fastMode: true),
                    Is.EqualTo(MessageSkip.PressOutcome.Untouched), excluded + " is untouched");
            }
        }

        [Test]
        public void SettingDefaultsFastPersistsAndRespectsCommandLineOverride()
        {
            var defaults = new UserSettings();
            Assert.That(defaults.ClassicMessageSkip, Is.False, "Message skip defaults to Fast (1/10)");
            Assert.That(MessageSkip.IsFast(defaults.ClassicMessageSkip, null), Is.True);
            Assert.That(MessageSkip.Label(true), Is.EqualTo("Fast (1/10)"));
            Assert.That(MessageSkip.Label(false), Is.EqualTo("Classic"));

            var cliClassic = defaults.WithOverrides(name => name == "message-skip" ? "classic" : null, _ => false);
            Assert.That(cliClassic.ClassicMessageSkip, Is.True, "--message-skip=classic overrides default Fast");

            var savedClassic = new UserSettings { ClassicMessageSkip = true };
            var cliFast = savedClassic.WithOverrides(name => name == "message-skip" ? "fast" : null, _ => false);
            Assert.That(cliFast.ClassicMessageSkip, Is.False, "--message-skip=fast overrides saved Classic");

            var cliInvalid = savedClassic.WithOverrides(name => name == "message-skip" ? "bogus" : null, _ => false);
            Assert.That(cliInvalid.ClassicMessageSkip, Is.True, "unknown --message-skip value keeps saved setting");

            string dir = Path.Combine(Path.GetTempPath(), "ffxu-msg-skip-test-" + Guid.NewGuid().ToString("N"));
            try
            {
                savedClassic.Save(dir);
                var loaded = UserSettings.Load(dir);
                Assert.That(loaded.ClassicMessageSkip, Is.True, "Classic preference persists through Save/Load");
            }
            finally
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
        }

        [Test]
        public void GamePageHasMessageSkipRowThatTogglesAndRespectsCommandLine()
        {
            bool savedBefore = UserSettings.Current.ClassicMessageSkip;
            GameObject host = null;
            PauseView view = null;
            try
            {
                UserSettings.Current.ClassicMessageSkip = false;
                OptionsPanel.MessageSkipArgForTest = null;
                host = new GameObject("Message skip options test");
                var ui = host.AddComponent<Ui>();
                view = new PauseView(new VisualElement(), ui);
                view.OpenForTest();
                var options = view.Options;
                options.Show(null, null);
                options.SetCategory(OptionsPanel.GamePage);

                Assert.That(options.TryRowTextForTest(OptionsPanel.GamePage, "Message skip", out string initial), Is.True,
                    "Settings › Game has the Message skip row");
                Assert.That(initial, Does.Contain("Fast (1/10)"));

                Assert.That(options.FocusAndStepRowForTest(OptionsPanel.GamePage, "Message skip", 1), Is.True);
                Assert.That(UserSettings.Current.ClassicMessageSkip, Is.True, "stepping switches saved setting to Classic");
                Assert.That(options.TryRowTextForTest(OptionsPanel.GamePage, "Message skip", out string afterClassic), Is.True);
                Assert.That(afterClassic, Does.Contain("Classic"));

                Assert.That(options.FocusAndStepRowForTest(OptionsPanel.GamePage, "Message skip", 1), Is.True);
                Assert.That(UserSettings.Current.ClassicMessageSkip, Is.False, "stepping again switches back to Fast (1/10)");
                Assert.That(options.TryRowTextForTest(OptionsPanel.GamePage, "Message skip", out string afterFast), Is.True);
                Assert.That(afterFast, Does.Contain("Fast (1/10)"));
            }
            finally
            {
                OptionsPanel.MessageSkipArgForTest = null;
                UserSettings.Current.ClassicMessageSkip = savedBefore;
                view?.Dispose();
                if (host != null) UnityEngine.Object.DestroyImmediate(host);
            }

            // Command-line override locks the row and shows "(command line)".
            host = null;
            view = null;
            try
            {
                UserSettings.Current.ClassicMessageSkip = false;
                OptionsPanel.MessageSkipArgForTest = "classic";
                host = new GameObject("Message skip cli options test");
                var ui = host.AddComponent<Ui>();
                view = new PauseView(new VisualElement(), ui);
                view.OpenForTest();
                var options = view.Options;
                options.Show(null, null);
                options.SetCategory(OptionsPanel.GamePage);

                Assert.That(options.TryRowTextForTest(OptionsPanel.GamePage, "Message skip", out string initial), Is.True);
                Assert.That(initial, Does.Contain("(command line)"));
                Assert.That(initial, Does.Contain("Classic"));

                Assert.That(options.FocusAndStepRowForTest(OptionsPanel.GamePage, "Message skip", 1), Is.True);
                Assert.That(UserSettings.Current.ClassicMessageSkip, Is.False, "CLI override prevents overwriting saved setting");
                Assert.That(options.TryRowTextForTest(OptionsPanel.GamePage, "Message skip", out string afterClick), Is.True);
                Assert.That(afterClick, Does.Contain("Classic"));
            }
            finally
            {
                OptionsPanel.MessageSkipArgForTest = null;
                UserSettings.Current.ClassicMessageSkip = savedBefore;
                view?.Dispose();
                if (host != null) UnityEngine.Object.DestroyImmediate(host);
            }
        }
    }
}
