// FFXU (lane B155, f11-movie-fill): EditMode tests for F11 fullscreen toggle, last windowed size/place, and Settings save/display.
using FFXU.Runtime;
using FFXU.Runtime.UI;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Tests
{
    public sealed class DisplayChoiceFullscreenTests
    {
        [Test]
        public void WindowedToFullscreenUsesMonitorSizeAndReturnsToLastWindowedSizeAndPlace()
        {
            var toggle = new FullscreenToggle();

            // Windowed at 1600x900 @ (140, 80) on a 2560x1080 monitor -> F11 -> Borderless at monitor size
            var toFs = toggle.Toggle(FullScreenMode.Windowed, 1600, 900, 2560, 1080,
                savedWidth: 1280, savedHeight: 720, hasPosition: true, posX: 140, posY: 80, now: 10.0);
            Assert.That(toFs.ScreenMode, Is.EqualTo(FullScreenMode.FullScreenWindow));
            Assert.That(toFs.WindowMode, Is.EqualTo(0), "Borderless");
            Assert.That(toFs.Width, Is.EqualTo(2560));
            Assert.That(toFs.Height, Is.EqualTo(1080));
            Assert.That(toggle.HasLastWindowed, Is.True);
            Assert.That(toggle.LastWindowedWidth, Is.EqualTo(1600));
            Assert.That(toggle.LastWindowedHeight, Is.EqualTo(900));

            // F11 again -> back to Windowed at 1600x900 @ (140, 80)
            var toWin = toggle.Toggle(FullScreenMode.FullScreenWindow, 2560, 1080, 2560, 1080,
                savedWidth: 1280, savedHeight: 720, hasPosition: false, posX: 0, posY: 0, now: 12.0);
            Assert.That(toWin.ScreenMode, Is.EqualTo(FullScreenMode.Windowed));
            Assert.That(toWin.WindowMode, Is.EqualTo(1), "Windowed");
            Assert.That(toWin.Width, Is.EqualTo(1600), "returns to live last windowed size, not stale saved size");
            Assert.That(toWin.Height, Is.EqualTo(900));
            Assert.That(toWin.RestorePosition, Is.True);
            Assert.That(toWin.RestoreX, Is.EqualTo(140));
            Assert.That(toWin.RestoreY, Is.EqualTo(80));

            // Position restore waits until apply finishes and window is Windowed
            Assert.That(toggle.ShouldRestorePosition(applyPending: true, FullScreenMode.FullScreenWindow, 12.1, out _, out _), Is.False);
            Assert.That(toggle.ShouldRestorePosition(applyPending: false, FullScreenMode.FullScreenWindow, 12.2, out _, out _), Is.False);
            Assert.That(toggle.ShouldRestorePosition(applyPending: false, FullScreenMode.Windowed, 12.3, out int rx, out int ry), Is.True);
            Assert.That(rx, Is.EqualTo(140));
            Assert.That(ry, Is.EqualTo(80));
            Assert.That(toggle.ShouldRestorePosition(applyPending: false, FullScreenMode.Windowed, 12.4, out _, out _), Is.False, "restores once");
        }

        [Test]
        public void QuickThirdPressDuringSwitchBackKeepsTheWindowedSizeAndPlace()
        {
            // Review (B155): windowed 1280x720 @ (140, 80) -> F11 borderless -> F11 back to windowed, and a third F11
            // before the compositor has answered. The window is still 2560x1080 fullscreen at (0, 0) then.
            var toggle = new FullscreenToggle();
            toggle.Toggle(FullScreenMode.Windowed, 1280, 720, 2560, 1080, 0, 0, true, 140, 80, 1.0);
            var back = toggle.Toggle(FullScreenMode.FullScreenWindow, 2560, 1080, 2560, 1080, 0, 0, false, 0, 0, 2.0);
            var apply = new WindowApply();
            Assert.That(apply.Request(back.Width, back.Height, (int)back.ScreenMode, 2560, 1080,
                (int)FullScreenMode.FullScreenWindow, 2.0), Is.True, "the switch back is on its way");

            OptionsPanel.ToggleSource(apply, FullScreenMode.FullScreenWindow, 2560, 1080,
                out var mode, out int w, out int h, out bool live);
            Assert.That(mode, Is.EqualTo(FullScreenMode.Windowed), "the pending request's mode");
            Assert.That((w, h), Is.EqualTo((1280, 720)), "the pending request's size, not the live fullscreen size");
            Assert.That(live, Is.False, "no live place read while the window is still fullscreen");

            var third = toggle.Toggle(mode, w, h, 2560, 1080, 0, 0, live, 0, 0, 2.05);
            Assert.That(third.ScreenMode, Is.EqualTo(FullScreenMode.FullScreenWindow));
            var fourth = toggle.Toggle(FullScreenMode.FullScreenWindow, 2560, 1080, 2560, 1080, 0, 0, false, 0, 0, 3.0);
            Assert.That((fourth.Width, fourth.Height), Is.EqualTo((1280, 720)), "not a monitor-sized window");
            Assert.That((fourth.RestoreX, fourth.RestoreY), Is.EqualTo((140, 80)), "not moved to the corner");

            OptionsPanel.ToggleSource(new WindowApply(), FullScreenMode.Windowed, 1600, 900,
                out mode, out w, out h, out live);
            Assert.That((mode, w, h, live), Is.EqualTo((FullScreenMode.Windowed, 1600, 900, true)), "settled: the live window");
        }

        [Test]
        public void StartingInFullscreenFallsBackToSavedSizeOrSafeDefault()
        {
            var toggle = new FullscreenToggle();

            // Started in exclusive fullscreen with saved 1440x810
            var withSaved = toggle.Toggle(FullScreenMode.ExclusiveFullScreen, 1920, 1080, 1920, 1080,
                savedWidth: 1440, savedHeight: 810, hasPosition: false, posX: 0, posY: 0, now: 1.0);
            Assert.That(withSaved.ScreenMode, Is.EqualTo(FullScreenMode.Windowed));
            Assert.That(withSaved.Width, Is.EqualTo(1440));
            Assert.That(withSaved.Height, Is.EqualTo(810));
            Assert.That(withSaved.RestorePosition, Is.False);

            // Started in borderless fullscreen with Current (0x0) on 1920x1080 -> defaults to 1280x720
            var fresh = new FullscreenToggle();
            var noSaved = fresh.Toggle(FullScreenMode.FullScreenWindow, 1920, 1080, 1920, 1080,
                savedWidth: 0, savedHeight: 0, hasPosition: false, posX: 0, posY: 0, now: 1.0);
            Assert.That(noSaved.Width, Is.EqualTo(1280));
            Assert.That(noSaved.Height, Is.EqualTo(720));

            // Small monitor (1024x768) clamps default below monitor bounds
            var smallMon = new FullscreenToggle();
            var clamped = smallMon.Toggle(FullScreenMode.FullScreenWindow, 1024, 768, 1024, 768,
                savedWidth: 0, savedHeight: 0, hasPosition: false, posX: 0, posY: 0, now: 1.0);
            Assert.That(clamped.Width, Is.EqualTo(768));
            Assert.That(clamped.Height, Is.EqualTo(576));
        }

        [Test]
        public void ToggleFullscreenSavesModeAndUpdatesOptionsPanelDisplayRow()
        {
            var prefs = UserSettings.Current;
            prefs.Width = 1280;
            prefs.Height = 720;
            prefs.WindowMode = 1; // Windowed
            prefs.Save(Paths.Data);

            var host = new GameObject("F11 OptionsPanel test");
            PauseView view = null;
            try
            {
                var ui = host.AddComponent<Ui>();
                view = new PauseView(new VisualElement(), ui);
                view.OpenForTest();
                var options = view.Options;
                options.Show(null, null);
                options.SetCategory(OptionsPanel.DisplayPage);

                Assert.That(options.TryRowTextForTest(OptionsPanel.DisplayPage, "Window mode", out string before), Is.True);
                Assert.That(before, Does.Contain("Windowed"));

                // F11: Windowed -> Borderless fullscreen
                var toFs = OptionsPanel.ToggleFullscreenCore(FullScreenMode.Windowed, 1280, 720, 2560, 1080,
                    hasPos: true, posX: 50, posY: 60, now: 5.0, applyScreen: false);
                Assert.That(toFs.WindowMode, Is.EqualTo(0));
                Assert.That(toFs.Width, Is.EqualTo(2560));
                Assert.That(toFs.Height, Is.EqualTo(1080));
                Assert.That(prefs.WindowMode, Is.EqualTo(0));
                Assert.That(UserSettings.Load(Paths.Data).WindowMode, Is.EqualTo(0), "persisted to settings.json");
                Assert.That(UserSettings.Load(Paths.Data).Width, Is.EqualTo(1280), "windowed width preserved");
                options.DisplayModeChanged();
                Assert.That(options.TryRowTextForTest(OptionsPanel.DisplayPage, "Window mode", out string afterFs), Is.True);
                Assert.That(afterFs, Does.Contain("Borderless"));

                // F11 again: Borderless -> Windowed at 1280x720
                var toWin = OptionsPanel.ToggleFullscreenCore(FullScreenMode.FullScreenWindow, 2560, 1080, 2560, 1080,
                    hasPos: false, posX: 0, posY: 0, now: 7.0, applyScreen: false);
                Assert.That(toWin.WindowMode, Is.EqualTo(1));
                Assert.That(toWin.Width, Is.EqualTo(1280));
                Assert.That(toWin.Height, Is.EqualTo(720));
                Assert.That(UserSettings.Load(Paths.Data).WindowMode, Is.EqualTo(1), "Windowed persisted to settings.json");
                options.DisplayModeChanged();
                Assert.That(options.TryRowTextForTest(OptionsPanel.DisplayPage, "Window mode", out string afterWin), Is.True);
                Assert.That(afterWin, Does.Contain("Windowed"));
            }
            finally
            {
                view?.Dispose();
                Object.DestroyImmediate(host);
            }
        }

        [Test]
        public void ACheckThatKeepsItsSettingsInMemoryLeavesUnitysScreenPrefsOnTheSavedChoice()
        {
            var start = DisplayChoice.FromSaved(0, 0, -1, -1);
            var changed = new UserSettings { Width = 1024, Height = 768, WindowMode = 1, Monitor = 1 };
            Assert.That(OptionsPanel.ScreenPrefsFor(changed, start).Width, Is.EqualTo(1024), "a player's own run follows the setting");
            UserSettings.HoldsFile = true;
            var kept = OptionsPanel.ScreenPrefsFor(changed, start);
            Assert.That((kept.Width, kept.Height, kept.WindowMode, kept.Monitor), Is.EqualTo((0, 0, -1, -1)));
        }

        [Test]
        public void CommandLineWindowModeStillTogglesLiveWithoutOverwritingSavedFile()
        {
            var prefs = UserSettings.Current;
            prefs.WindowMode = 1; // saved Windowed
            prefs.Save(Paths.Data);

            OptionsPanel.SetRunDisplayForTest(DisplayChoice.Resolve(1280, 720, 1, -1, new[] { "player", "-screen-fullscreen", "0" }));
            Assert.That(OptionsPanel.RunDisplay.ModeFromCommandLine, Is.True);

            var target = OptionsPanel.ToggleFullscreenCore(FullScreenMode.Windowed, 1280, 720, 1920, 1080,
                hasPos: false, posX: 0, posY: 0, now: 2.0, applyScreen: false);
            Assert.That(target.WindowMode, Is.EqualTo(0));
            Assert.That(OptionsPanel.RunDisplay.WindowMode, Is.EqualTo(0), "live RunDisplay updated");
            Assert.That(UserSettings.Load(Paths.Data).WindowMode, Is.EqualTo(1), "command-line run did not clobber saved choice");
        }
    }
}
