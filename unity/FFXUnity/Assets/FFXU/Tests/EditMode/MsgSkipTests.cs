// FFXU (lane B98, msg-skip): EditMode tests for the message-skip setting and its OptionsPanel row. The lock rule
// itself is tested where it lives, once: native/ffx-unity-core/src/msg_skip.rs (lane B213 removed the C# copy).
using System;
using System.IO;
using FFXU.Runtime;
using FFXU.Runtime.SelfTests;
using FFXU.Runtime.UI;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Tests
{
    public sealed class MsgSkipTests
    {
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

        [Test]
        public void DoublePressDeliversTwoDistinctEdgesAcrossNormalAndBusyFrameRates()
        {
            const int confirmScan = 0x1c;
            // Test normal 60 fps (16.7 ms/frame) and busy-box 15 fps (66.7 ms/frame) and 10 fps (100 ms/frame).
            double[] framePeriods = { 1.0 / 60.0, 1.0 / 15.0, 1.0 / 10.0 };
            foreach (double dt in framePeriods)
            {
                using var input = new GameInput();
                var state = new MsgSkipTest.DoublePressState();
                state.Reset(firstPressAt: 0.050);

                bool prevDown = false;
                int risingEdges = 0;
                int maxHeldUpdates = 0;
                int currentHoldStart = -1;
                int minHeldUpdates = int.MaxValue;
                int lastReleaseUpdate = -1;
                int minGapUpdates = int.MaxValue;

                for (int f = 0; f < 40; f++)
                {
                    double now = f * dt;
                    long update = 100 + (long)Math.Floor(now * 30.0);

                    // Update(): GameInput.Poll steps paced taps and sends transitions.
                    bool down = input.StepPacedTap(confirmScan, update, now, focused: true, paused: false);
                    if (down && !prevDown)
                    {
                        risingEdges++;
                        currentHoldStart = (int)update;
                        if (lastReleaseUpdate >= 0)
                            minGapUpdates = Math.Min(minGapUpdates, (int)update - lastReleaseUpdate);
                    }
                    else if (!down && prevDown)
                    {
                        int held = (int)update - currentHoldStart;
                        minHeldUpdates = Math.Min(minHeldUpdates, held);
                        maxHeldUpdates = Math.Max(maxHeldUpdates, held);
                        lastReleaseUpdate = (int)update;
                    }
                    prevDown = down;

                    // LateUpdate(): MsgSkipTest drives the double-press state machine.
                    int queued = state.StepFrame(now, gapSeconds: 0.050, risingEdges, out _);
                    if (queued is 1 or 2)
                        input.TapUpdates(confirmScan, MsgSkipTest.DoublePressHoldUpdates);
                }

                Assert.That(risingEdges, Is.EqualTo(2),
                    $"dt={dt * 1000:F1}ms must deliver 2 distinct Confirm rising edges without merging or dropping");
                Assert.That(state.Step, Is.EqualTo(3), $"dt={dt * 1000:F1}ms must reach Step=3");
                Assert.That(state.SecondEdgeAt, Is.GreaterThan(0.0), $"dt={dt * 1000:F1}ms must stamp SecondEdgeAt");
                Assert.That(minHeldUpdates, Is.GreaterThanOrEqualTo(2),
                    $"dt={dt * 1000:F1}ms must hold each press for at least 2 updates");
                Assert.That(minGapUpdates, Is.GreaterThanOrEqualTo(2),
                    $"dt={dt * 1000:F1}ms must keep at least 2 updates between presses");
                Assert.That(maxHeldUpdates, Is.GreaterThanOrEqualTo(2));
            }
        }
    }
}
