// FFXU (lane B98, msg-skip): EditMode tests for the message-skip setting and its OptionsPanel row. The lock rule
// itself is tested where it lives, once: native/ffx-unity-core/src/msg_skip.rs (lane B213 removed the C# copy).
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
