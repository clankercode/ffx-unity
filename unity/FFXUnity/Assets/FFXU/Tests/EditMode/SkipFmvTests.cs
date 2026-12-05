using System.IO;
using FFXU.Runtime;
using FFXU.Runtime.UI;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Tests
{
    /// <summary>Lane B60 (skip-fmv): lower-left "Skip FMV" button visibility, setting, and click rules.</summary>
    public sealed class SkipFmvTests
    {
        [Test]
        public void HiddenUntilMouseMoves()
        {
            var c = new SkipFmvButton.Controller();
            Assert.That(c.Tick(movieActive: false, settingEnabled: true, uiBlocked: false, pointerMoved: true, now: 1.0), Is.False,
                "never shown without an active movie");
            Assert.That(c.Tick(movieActive: true, settingEnabled: true, uiBlocked: false, pointerMoved: false, now: 2.0), Is.False,
                "movie starts hidden until the mouse moves");
            Assert.That(c.Tick(movieActive: true, settingEnabled: true, uiBlocked: false, pointerMoved: false, now: 5.0), Is.False,
                "stays hidden while the mouse stays still");
        }

        [Test]
        public void ShowsOnMouseMoveAndHidesAfterIdle()
        {
            var c = new SkipFmvButton.Controller();
            Assert.That(c.Tick(movieActive: true, settingEnabled: true, uiBlocked: false, pointerMoved: false, now: 10.0), Is.False);
            Assert.That(c.Tick(movieActive: true, settingEnabled: true, uiBlocked: false, pointerMoved: true, now: 11.0), Is.True,
                "mouse movement reveals the button");
            Assert.That(c.Tick(movieActive: true, settingEnabled: true, uiBlocked: false, pointerMoved: false, now: 11.0 + SkipFmvButton.Controller.IdleHideSeconds - 0.1), Is.True,
                "stays visible before the idle hide threshold");
            Assert.That(c.Tick(movieActive: true, settingEnabled: true, uiBlocked: false, pointerMoved: false, now: 11.0 + SkipFmvButton.Controller.IdleHideSeconds), Is.False,
                "hides again once the mouse sits still");
            Assert.That(c.Tick(movieActive: true, settingEnabled: true, uiBlocked: false, pointerMoved: true, now: 20.0), Is.True,
                "moving the mouse again shows the button again");
        }

        [Test]
        public void HiddenWhenSettingIsOff()
        {
            var c = new SkipFmvButton.Controller();
            Assert.That(c.Tick(movieActive: true, settingEnabled: false, uiBlocked: false, pointerMoved: true, now: 1.0), Is.False,
                "setting off keeps button hidden even when mouse moves");

            // Turning the setting off while the button is visible hides it immediately.
            Assert.That(c.Tick(movieActive: true, settingEnabled: true, uiBlocked: false, pointerMoved: true, now: 2.0), Is.True);
            Assert.That(c.Tick(movieActive: true, settingEnabled: false, uiBlocked: false, pointerMoved: false, now: 2.1), Is.False);
        }

        [Test]
        public void SettingDefaultsOnAndCommandLineOverrides()
        {
            var defaults = new UserSettings();
            Assert.That(defaults.SkipFmvButton, Is.True, "setting is on by default");

            var off = defaults.WithOverrides(name => name == "skip-fmv" ? "off" : null, _ => false);
            Assert.That(off.SkipFmvButton, Is.False, "--skip-fmv=off hides it");

            var savedOff = new UserSettings { SkipFmvButton = false };
            var forcedOn = savedOff.WithOverrides(name => name == "skip-fmv" ? "on" : null, _ => false);
            Assert.That(forcedOn.SkipFmvButton, Is.True, "--skip-fmv=on overrides saved off");

            Assert.That(SkipFmvButton.SettingEnabled(saved: true, arg: null), Is.True);
            Assert.That(SkipFmvButton.SettingEnabled(saved: true, arg: "off"), Is.False);
            Assert.That(SkipFmvButton.SettingEnabled(saved: false, arg: "on"), Is.True);
            Assert.That(SkipFmvButton.SettingEnabled(saved: false, arg: null), Is.False);

            // Persists cleanly through Save/Load.
            string dir = Path.Combine(Path.GetTempPath(), "ffxu-skip-fmv-test-" + System.Guid.NewGuid().ToString("N"));
            try
            {
                savedOff.Save(dir);
                var loaded = UserSettings.Load(dir);
                Assert.That(loaded.SkipFmvButton, Is.False);
            }
            finally
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
        }

        [Test]
        public void ClickCallsSkipWhenVisibleAndMovieActive()
        {
            var c = new SkipFmvButton.Controller();
            int skipCalls = 0;
            bool movieActive = true;

            c.Tick(movieActive, settingEnabled: true, uiBlocked: false, pointerMoved: true, now: 5.0);
            Assert.That(c.Visible, Is.True);

            bool accepted = c.Click(movieActive, settingEnabled: true, uiBlocked: false, now: 5.2, () =>
            {
                skipCalls++;
                movieActive = false;
                return true;
            });

            Assert.That(accepted, Is.True);
            Assert.That(skipCalls, Is.EqualTo(1));
            Assert.That(movieActive, Is.False);
            Assert.That(c.Tick(movieActive, settingEnabled: true, uiBlocked: false, pointerMoved: false, now: 5.3), Is.False,
                "button hides once the movie ends");
        }

        [Test]
        public void ClickIgnoredWhenHidden()
        {
            var c = new SkipFmvButton.Controller();
            int skipCalls = 0;

            c.Tick(movieActive: true, settingEnabled: true, uiBlocked: false, pointerMoved: false, now: 5.0);
            Assert.That(c.Visible, Is.False);

            bool accepted = c.Click(movieActive: true, settingEnabled: true, uiBlocked: false, now: 5.1, () =>
            {
                skipCalls++;
                return true;
            });

            Assert.That(accepted, Is.False);
            Assert.That(skipCalls, Is.EqualTo(0));
        }

        [Test]
        public void RefusedSkipLeavesButtonAndMovieUp()
        {
            var c = new SkipFmvButton.Controller();
            int skipCalls = 0;
            bool movieActive = true;

            c.Tick(movieActive, settingEnabled: true, uiBlocked: false, pointerMoved: true, now: 10.0);
            Assert.That(c.Visible, Is.True);

            bool accepted = c.Click(movieActive, settingEnabled: true, uiBlocked: false, now: 11.0, () =>
            {
                skipCalls++;
                return false; // game refuses to skip this movie
            });

            Assert.That(accepted, Is.False);
            Assert.That(skipCalls, Is.EqualTo(1));
            Assert.That(movieActive, Is.True, "refused skip leaves the movie active");
            Assert.That(c.Visible, Is.True, "refused skip leaves the button visible");
            Assert.That(c.Tick(movieActive, settingEnabled: true, uiBlocked: false, pointerMoved: false, now: 11.5), Is.True,
                "button remains visible on subsequent frames after a refused skip");
            Assert.That(c.Tick(movieActive, settingEnabled: true, uiBlocked: false, pointerMoved: false, now: 11.0 + SkipFmvButton.Controller.IdleHideSeconds), Is.False,
                "button still hides after the mouse sits still");
        }

        [Test]
        public void NewMovieStartsHiddenUntilMouseMovesAgain()
        {
            var c = new SkipFmvButton.Controller();
            Assert.That(c.Tick(movieActive: true, settingEnabled: true, uiBlocked: false, pointerMoved: true, now: 1.0), Is.True);
            Assert.That(c.Tick(movieActive: false, settingEnabled: true, uiBlocked: false, pointerMoved: false, now: 1.2), Is.False);
            Assert.That(c.Tick(movieActive: true, settingEnabled: true, uiBlocked: false, pointerMoved: false, now: 1.3), Is.False,
                "a second movie starts hidden even within the previous movie's idle window");
        }

        [Test]
        public void HiddenWhileUiBlocked()
        {
            var c = new SkipFmvButton.Controller();
            Assert.That(c.Tick(movieActive: true, settingEnabled: true, uiBlocked: false, pointerMoved: true, now: 1.0), Is.True);
            Assert.That(c.Tick(movieActive: true, settingEnabled: true, uiBlocked: true, pointerMoved: true, now: 1.1), Is.False,
                "hides while Esc menu or another modal is open");
            Assert.That(c.Tick(movieActive: true, settingEnabled: true, uiBlocked: false, pointerMoved: false, now: 1.2), Is.False,
                "stays hidden after modal closes until mouse moves again");
            Assert.That(c.Tick(movieActive: true, settingEnabled: true, uiBlocked: false, pointerMoved: true, now: 1.3), Is.True);
        }

        [Test]
        public void GraphicsPageHasSkipFmvRowThatTogglesSavedSetting()
        {
            bool savedBefore = UserSettings.Current.SkipFmvButton;
            GameObject host = null;
            PauseView view = null;
            try
            {
                UserSettings.Current.SkipFmvButton = true;
                OptionsPanel.SkipFmvArgForTest = null;
                host = new GameObject("Skip FMV options test");
                var ui = host.AddComponent<Ui>();
                view = new PauseView(new VisualElement(), ui);
                view.OpenForTest();
                var options = view.Options;
                options.Show(null, null);
                options.SetCategory(OptionsPanel.GraphicsPage);

                Assert.That(options.TryRowTextForTest(OptionsPanel.GraphicsPage, "Skip FMV button", out string initial), Is.True,
                    "Graphics page has the Skip FMV button row");
                Assert.That(initial, Does.Contain("On"));

                Assert.That(options.FocusAndStepRowForTest(OptionsPanel.GraphicsPage, "Skip FMV button", 1), Is.True);
                Assert.That(UserSettings.Current.SkipFmvButton, Is.False, "stepping toggles the saved setting off");
                Assert.That(options.TryRowTextForTest(OptionsPanel.GraphicsPage, "Skip FMV button", out string afterOff), Is.True);
                Assert.That(afterOff, Does.Contain("Off"));

                Assert.That(options.FocusAndStepRowForTest(OptionsPanel.GraphicsPage, "Skip FMV button", 1), Is.True);
                Assert.That(UserSettings.Current.SkipFmvButton, Is.True, "stepping again toggles it back on");
                Assert.That(options.TryRowTextForTest(OptionsPanel.GraphicsPage, "Skip FMV button", out string afterOn), Is.True);
                Assert.That(afterOn, Does.Contain("On"));
            }
            finally
            {
                OptionsPanel.SkipFmvArgForTest = null;
                UserSettings.Current.SkipFmvButton = savedBefore;
                view?.Dispose();
                if (host != null) Object.DestroyImmediate(host);
            }
        }

        [Test]
        public void CommandLineSkipFmvOffShowsOffAndIsNotOverwrittenByClick()
        {
            bool savedBefore = UserSettings.Current.SkipFmvButton;
            GameObject host = null;
            PauseView view = null;
            try
            {
                UserSettings.Current.SkipFmvButton = true;
                OptionsPanel.SkipFmvArgForTest = "off";
                host = new GameObject("Skip FMV cli options test");
                var ui = host.AddComponent<Ui>();
                view = new PauseView(new VisualElement(), ui);
                view.OpenForTest();
                var options = view.Options;
                options.Show(null, null);
                options.SetCategory(OptionsPanel.GraphicsPage);

                Assert.That(options.TryRowTextForTest(OptionsPanel.GraphicsPage, "Skip FMV button", out string initial), Is.True);
                Assert.That(initial, Does.Contain("(command line)"));
                Assert.That(initial, Does.Contain("Off"));

                Assert.That(options.FocusAndStepRowForTest(OptionsPanel.GraphicsPage, "Skip FMV button", 1), Is.True);
                Assert.That(UserSettings.Current.SkipFmvButton, Is.True, "command-line override prevents click from overwriting saved value");
                Assert.That(options.TryRowTextForTest(OptionsPanel.GraphicsPage, "Skip FMV button", out string afterClick), Is.True);
                Assert.That(afterClick, Does.Contain("Off"), "displayed value stays Off");
            }
            finally
            {
                OptionsPanel.SkipFmvArgForTest = null;
                UserSettings.Current.SkipFmvButton = savedBefore;
                view?.Dispose();
                if (host != null) Object.DestroyImmediate(host);
            }
        }
    }
}
