using System;
using System.IO;
using NUnit.Framework;
using FFXU.Runtime;
using FFXU.Runtime.UI;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Tests
{
    public sealed class BackgroundPowerTests
    {
        private static readonly FramePace Player = new FramePace(90, 0, 1);

        [Test]
        public void FocusedKeepsThePlayersPace()
        {
            Assert.That(BackgroundPolicy.Plan(WindowState.Focused, true, Player), Is.EqualTo(Player));
            var vsync = new FramePace(-1, 1, 1);
            Assert.That(BackgroundPolicy.Plan(WindowState.Focused, true, vsync), Is.EqualTo(vsync));
        }

        [Test]
        public void FullSpeedNeverChangesAnything()
        {
            Assert.That(BackgroundPolicy.Plan(WindowState.Unfocused, false, Player), Is.EqualTo(Player));
            Assert.That(BackgroundPolicy.Plan(WindowState.Hidden, false, Player), Is.EqualTo(Player));
        }

        [Test]
        public void UnfocusedCapsAtThirtyWithoutVSync()
        {
            Assert.That(BackgroundPolicy.Plan(WindowState.Unfocused, true, Player), Is.EqualTo(new FramePace(30, 0, 1)));
            Assert.That(BackgroundPolicy.Plan(WindowState.Unfocused, true, new FramePace(-1, 1, 1)), Is.EqualTo(new FramePace(30, 0, 1)));
            // a lower limit of the player's own stays
            Assert.That(BackgroundPolicy.Plan(WindowState.Unfocused, true, new FramePace(30, 0, 1)).TargetFrameRate, Is.EqualTo(30));
        }

        [Test]
        public void HiddenRunsAtTenHertzAndDrawsOncePerSecond()
        {
            var hidden = BackgroundPolicy.Plan(WindowState.Hidden, true, Player);
            Assert.That(hidden, Is.EqualTo(new FramePace(10, 0, 10)));
            var movie = BackgroundPolicy.Plan(WindowState.Hidden, true, Player, movie: true);
            Assert.That(movie.TargetFrameRate, Is.EqualTo(30));
            Assert.That((double)movie.TargetFrameRate / movie.RenderInterval, Is.EqualTo(1));
        }

        [Test]
        public void HiddenWinsUnlessThereIsFreshEvidenceOfAReturn()
        {
            Assert.That(BackgroundPolicy.Classify(false, WindowProbe.Hidden, 0, double.PositiveInfinity), Is.EqualTo(WindowState.Hidden));
            // minimized without Unity ever reporting the focus lost (focus events aren't trusted on KDE): still hidden
            Assert.That(BackgroundPolicy.Classify(true, WindowProbe.Hidden, 0, double.PositiveInfinity, 30), Is.EqualTo(WindowState.Hidden));
            // a fresh "focus gained" or key restores at once, ahead of a window-system reading up to 100 ms old
            Assert.That(BackgroundPolicy.Classify(true, WindowProbe.Hidden, 0, double.PositiveInfinity, 0.05), Is.EqualTo(WindowState.Focused));
            Assert.That(BackgroundPolicy.Classify(false, WindowProbe.Hidden, 10, 0.1), Is.EqualTo(WindowState.Focused));
        }

        [Test]
        public void AFocusFlapDoesNotThrottle()
        {
            // a KDE "focus lost" with the window still active, or lost only for a moment, stays focused
            Assert.That(BackgroundPolicy.Classify(false, WindowProbe.Active, 10, double.PositiveInfinity), Is.EqualTo(WindowState.Focused));
            Assert.That(BackgroundPolicy.Classify(false, WindowProbe.Unknown, 0.2, double.PositiveInfinity), Is.EqualTo(WindowState.Focused));
            Assert.That(BackgroundPolicy.Classify(false, WindowProbe.Unknown, 0.6, double.PositiveInfinity), Is.EqualTo(WindowState.Unfocused));
            Assert.That(BackgroundPolicy.Classify(false, WindowProbe.Inactive, 0.6, double.PositiveInfinity), Is.EqualTo(WindowState.Unfocused));
            // keys still arriving (build 033's lost focus) keep it focused
            Assert.That(BackgroundPolicy.Classify(false, WindowProbe.Inactive, 5, 1), Is.EqualTo(WindowState.Focused));
        }

        [TestCase("full", true)]
        [TestCase("Full", true)]
        [TestCase("save", false)]
        [TestCase("save-power", false)]
        [TestCase("fast", null)]
        [TestCase(null, null)]
        public void TheCommandLineIsParsed(string value, bool? fullSpeed)
        {
            Assert.That(BackgroundPolicy.ParseFullSpeed(value), Is.EqualTo(fullSpeed));
        }

        [Test]
        public void SelfChecksAndAssumedFocusDoNotThrottleUnlessAsked()
        {
            Assert.That(BackgroundPolicy.Allowed(false, false, false, false, false), Is.True);
            Assert.That(BackgroundPolicy.Allowed(false, false, true, false, false), Is.False);
            Assert.That(BackgroundPolicy.Allowed(false, false, false, true, false), Is.False);
            Assert.That(BackgroundPolicy.Allowed(false, false, true, true, true), Is.True);
            Assert.That(BackgroundPolicy.Allowed(true, false, false, false, true), Is.False);
            Assert.That(BackgroundPolicy.Allowed(false, true, false, false, true), Is.False);
        }

        [TestCase("--look-bench=8", true)]
        [TestCase("--look-test=glass", true)]
        [TestCase("--map-bench=out.json", true)]
        [TestCase("--map-shots=DIR", true)]
        [TestCase("--screen-bench=out.json", true)]
        [TestCase("--fx-sandbox", true)]
        [TestCase("--selftest-background", true)]
        [TestCase("--bench=7", true)]
        [TestCase("--camera-cost=8", true)]
        [TestCase("--devsave=7", false)]
        [TestCase("--frame-limit=90", false)]
        public void BenchesAndPictureChecksCountAsCheckRuns(string arg, bool check)
        {
            Assert.That(BackgroundPolicy.IsCheckRun(new[] { "FFXUnity.x86_64", arg }), Is.EqualTo(check));
        }

        [Test]
        public void TheGamesPictureWorkStopsOnlyWhileHiddenWithSavePower()
        {
            // lane B69: ffxu_set_hidden follows the window, minimized only, and never under Full speed
            Assert.That(BackgroundPolicy.GameHidden(WindowState.Hidden, true), Is.True);
            Assert.That(BackgroundPolicy.GameHidden(WindowState.Hidden, false), Is.False);
            Assert.That(BackgroundPolicy.GameHidden(WindowState.Unfocused, true), Is.False);
            Assert.That(BackgroundPolicy.GameHidden(WindowState.Focused, true), Is.False);
        }

        [Test]
        public void AMinimizedSaveKeepsTheLastDrawnFieldPicture()
        {
            // shown: only the frame just before is good
            Assert.That(FFXU.Runtime.Saves.SaveThumbnail.Freezable(99, 100, 50, false), Is.True);
            Assert.That(FFXU.Runtime.Saves.SaveThumbnail.Freezable(95, 100, 50, false), Is.False);
            // minimized (one frame in 10 drawn): the last drawn picture of this stretch of field play, up to two pictures old
            Assert.That(FFXU.Runtime.Saves.SaveThumbnail.Freezable(91, 100, 50, true), Is.True);
            Assert.That(FFXU.Runtime.Saves.SaveThumbnail.Freezable(100 - FFXU.Runtime.Saves.SaveThumbnail.HiddenHold, 100, 50, true), Is.True);
            Assert.That(FFXU.Runtime.Saves.SaveThumbnail.Freezable(99 - FFXU.Runtime.Saves.SaveThumbnail.HiddenHold, 100, 50, true), Is.False);
            // a picture from before this stretch of field play (another room, a menu) is never used
            Assert.That(FFXU.Runtime.Saves.SaveThumbnail.Freezable(91, 100, 95, true), Is.False);
            Assert.That(FFXU.Runtime.Saves.SaveThumbnail.Freezable(-2, 1, int.MinValue, true), Is.False);
        }

        [Test]
        public void AMinimizedThumbnailNeverCrossesARoomChangeOrLoad()
        {
            var stamp = new FFXU.Runtime.Saves.SaveThumbnail.SceneStamp(0x46, 120, 0, "/map/bsil/bsil00/", "bs/bsil0000", 500);
            Assert.That(FFXU.Runtime.Saves.SaveThumbnail.SameStretch(stamp, 0x46, 120, 0, "/map/bsil/bsil00/", "bs/bsil0000", 500, false), Is.True);
            Assert.That(FFXU.Runtime.Saves.SaveThumbnail.SameStretch(stamp, 0x46, 120, 0, "/map/bsil/bsil00/", "bs/bsil0000", 560, false), Is.True);
            // another room (map, level, or event changed)
            Assert.That(FFXU.Runtime.Saves.SaveThumbnail.SameStretch(stamp, 0x47, 120, 0, "/map/bsil/bsil00/", "bs/bsil0000", 560, false), Is.False);
            Assert.That(FFXU.Runtime.Saves.SaveThumbnail.SameStretch(stamp, 0x46, 120, 0, "/map/bsil/bsil02/", "bs/bsil0000", 560, false), Is.False);
            Assert.That(FFXU.Runtime.Saves.SaveThumbnail.SameStretch(stamp, 0x46, 120, 0, "/map/bsil/bsil00/", "bs/bsil0200", 560, false), Is.False);
            // a save load into the same room resets EventFrame (or changes story/entrance)
            Assert.That(FFXU.Runtime.Saves.SaveThumbnail.SameStretch(stamp, 0x46, 120, 0, "/map/bsil/bsil00/", "bs/bsil0000", 12, false), Is.False);
            Assert.That(FFXU.Runtime.Saves.SaveThumbnail.SameStretch(stamp, 0x46, 110, 0, "/map/bsil/bsil00/", "bs/bsil0000", 560, false), Is.False);
            Assert.That(FFXU.Runtime.Saves.SaveThumbnail.SameStretch(stamp, 0x46, 120, 1, "/map/bsil/bsil00/", "bs/bsil0000", 560, false), Is.False);
            // loading or map change in progress, or no valid stamp
            Assert.That(FFXU.Runtime.Saves.SaveThumbnail.SameStretch(stamp, 0x46, 120, 0, "/map/bsil/bsil00/", "bs/bsil0000", 560, true), Is.False);
            Assert.That(FFXU.Runtime.Saves.SaveThumbnail.SameStretch(default, 0x46, 120, 0, "/map/bsil/bsil00/", "bs/bsil0000", 560, false), Is.False);
        }

        [Test]
        public void TheSettingDefaultsToSavePowerAndTheCommandLineWins()
        {
            var settings = new UserSettings();
            Assert.That(settings.BackgroundFullSpeed, Is.False);
            Assert.That(settings.WithOverrides(a => a == "background" ? "full" : null, _ => false).BackgroundFullSpeed, Is.True);
            settings.BackgroundFullSpeed = true;
            Assert.That(settings.WithOverrides(a => a == "background" ? "save" : null, _ => false).BackgroundFullSpeed, Is.False);
            Assert.That(settings.WithOverrides(_ => null, _ => false).BackgroundFullSpeed, Is.True);
        }

        // ---- lane B81 (min-pause): pause while minimized, unfocused FPS setting, shared sound hold ----

        [Test]
        public void GamePausedOnlyWhenHiddenAndOptionOnNeverWhenUnfocused()
        {
            Assert.That(BackgroundPolicy.GamePaused(WindowState.Hidden, true), Is.True);
            Assert.That(BackgroundPolicy.GamePaused(WindowState.Hidden, false), Is.False);
            Assert.That(BackgroundPolicy.GamePaused(WindowState.Unfocused, true), Is.False);
            Assert.That(BackgroundPolicy.GamePaused(WindowState.Unfocused, false), Is.False);
            Assert.That(BackgroundPolicy.GamePaused(WindowState.Focused, true), Is.False);
            Assert.That(BackgroundPolicy.GamePaused(WindowState.Focused, false), Is.False);

            // When paused while minimized, the game is parked at its update boundary rather than running hidden-draw frames.
            Assert.That(BackgroundPolicy.GameHidden(WindowState.Hidden, true, pauseWhenMinimized: true), Is.False);
            Assert.That(BackgroundPolicy.GameHidden(WindowState.Hidden, true, pauseWhenMinimized: false), Is.True);
            Assert.That(BackgroundPolicy.GameHidden(WindowState.Unfocused, true, pauseWhenMinimized: true), Is.False);

            // When minimized and paused during a movie, the decoder is paused too, so the loop stays at 10 Hz.
            Assert.That(BackgroundPolicy.Plan(WindowState.Hidden, true, Player, movie: true, pauseWhenMinimized: false),
                Is.EqualTo(new FramePace(30, 0, 30)));
            Assert.That(BackgroundPolicy.Plan(WindowState.Hidden, true, Player, movie: true, pauseWhenMinimized: true),
                Is.EqualTo(new FramePace(10, 0, 10)));
            // Full speed keeps Unity's frame pace even if Pause while minimized is on.
            Assert.That(BackgroundPolicy.Plan(WindowState.Hidden, false, Player, movie: false, pauseWhenMinimized: true),
                Is.EqualTo(Player));
        }

        [Test]
        public void UnfocusedCapFollowsSettingAndNeverExceedsPlayersLimit()
        {
            // Save power + Unfocused uses the configured unfocused cap.
            Assert.That(BackgroundPolicy.Plan(WindowState.Unfocused, true, Player, unfocusedCap: 15),
                Is.EqualTo(new FramePace(15, 0, 1)));
            Assert.That(BackgroundPolicy.Plan(WindowState.Unfocused, true, Player, unfocusedCap: 60),
                Is.EqualTo(new FramePace(60, 0, 1)));
            Assert.That(BackgroundPolicy.Plan(WindowState.Unfocused, true, Player, unfocusedCap: 90),
                Is.EqualTo(new FramePace(90, 0, 1)));
            // Never above the player's own limit.
            Assert.That(BackgroundPolicy.Plan(WindowState.Unfocused, true, new FramePace(30, 0, 1), unfocusedCap: 60),
                Is.EqualTo(new FramePace(30, 0, 1)));
            Assert.That(BackgroundPolicy.Plan(WindowState.Unfocused, true, new FramePace(60, 0, 1), unfocusedCap: 90),
                Is.EqualTo(new FramePace(60, 0, 1)));
            // Unlimited (-1) keeps the player's own limit and VSync (still never above player's limit).
            Assert.That(BackgroundPolicy.Plan(WindowState.Unfocused, true, new FramePace(90, 0, 1), unfocusedCap: -1),
                Is.EqualTo(new FramePace(90, 0, 1)));
            var vsyncUnlimited = new FramePace(-1, 1, 1);
            Assert.That(BackgroundPolicy.Plan(WindowState.Unfocused, true, vsyncUnlimited, unfocusedCap: -1),
                Is.EqualTo(vsyncUnlimited));
            Assert.That(BackgroundPolicy.Plan(WindowState.Unfocused, true, vsyncUnlimited, unfocusedCap: 15),
                Is.EqualTo(new FramePace(15, 0, 1)));
            // Full speed, Focused and Hidden ignore the unfocused cap.
            Assert.That(BackgroundPolicy.Plan(WindowState.Unfocused, false, Player, unfocusedCap: 15),
                Is.EqualTo(Player));
            Assert.That(BackgroundPolicy.Plan(WindowState.Focused, true, Player, unfocusedCap: 15),
                Is.EqualTo(Player));
            Assert.That(BackgroundPolicy.Plan(WindowState.Hidden, true, Player, unfocusedCap: 60),
                Is.EqualTo(new FramePace(10, 0, 10)));
        }

        [TestCase("pause", true)]
        [TestCase("Pause", true)]
        [TestCase("on", true)]
        [TestCase("run", false)]
        [TestCase("off", false)]
        [TestCase("maybe", null)]
        [TestCase(null, null)]
        public void MinimizedCommandLineIsParsed(string value, bool? pause)
        {
            Assert.That(BackgroundPolicy.ParsePauseMinimized(value), Is.EqualTo(pause));
        }

        [TestCase("15", 15)]
        [TestCase("30", 30)]
        [TestCase("60", 60)]
        [TestCase("90", 90)]
        [TestCase("unlimited", -1)]
        [TestCase("Unlimited", -1)]
        [TestCase("-1", -1)]
        [TestCase("none", -1)]
        [TestCase("0", null)]
        [TestCase("-5", null)]
        [TestCase("2000", null)]
        [TestCase("fast", null)]
        [TestCase(null, null)]
        public void UnfocusedFpsCommandLineIsParsed(string value, int? fps)
        {
            Assert.That(BackgroundPolicy.ParseUnfocusedFps(value), Is.EqualTo(fps));
        }

        [Test]
        public void UnfocusedCapStepsAndLabelsCleanly()
        {
            Assert.That(BackgroundPolicy.StepUnfocusedCap(30, 1), Is.EqualTo(60));
            Assert.That(BackgroundPolicy.StepUnfocusedCap(90, 1), Is.EqualTo(-1));
            Assert.That(BackgroundPolicy.StepUnfocusedCap(-1, 1), Is.EqualTo(15));
            Assert.That(BackgroundPolicy.StepUnfocusedCap(15, -1), Is.EqualTo(-1));
            Assert.That(BackgroundPolicy.StepUnfocusedCap(45, 1), Is.EqualTo(60)); // nearest (30) + 1
            Assert.That(BackgroundPolicy.UnfocusedLabel(15), Is.EqualTo("15 fps"));
            Assert.That(BackgroundPolicy.UnfocusedLabel(30), Is.EqualTo("30 fps"));
            Assert.That(BackgroundPolicy.UnfocusedLabel(-1), Is.EqualTo("Unlimited"));
        }

        [Test]
        public void SharedSoundHoldSurvivesEscOpenThenMinimizeThenRestore()
        {
            bool listener = false, native = false;
            int listenerFlips = 0, nativeCalls = 0;
            var holds = new AudioPauseHolds(
                on => { listener = on; listenerFlips++; },
                on => { native = on; nativeCalls++; return true; });
            var esc = new PauseHolds.Owner("the Esc menu");
            var min = new PauseHolds.Owner("Pause while minimized");

            // Esc opens -> holds both listener and native.
            Assert.That(holds.Hold(esc, true), Is.True);
            Assert.That(listener, Is.True);
            Assert.That(native, Is.True);
            Assert.That(holds.Count, Is.EqualTo(1));

            // Window minimizes -> adds second holder without flipping.
            Assert.That(holds.Hold(min, true), Is.True);
            Assert.That(holds.Count, Is.EqualTo(2));
            Assert.That(listenerFlips, Is.EqualTo(1));
            Assert.That(nativeCalls, Is.EqualTo(1));

            // Window restores -> releases minimize hold; Esc menu's hold stays active.
            Assert.That(holds.Hold(min, false), Is.True);
            Assert.That(listener, Is.True, "Esc menu still holds listener pause");
            Assert.That(native, Is.True, "Esc menu still holds native audio pause");
            Assert.That(holds.HeldBy(esc), Is.True);
            Assert.That(holds.HeldBy(min), Is.False);

            // Esc closes -> last release resumes both.
            Assert.That(holds.Hold(esc, false), Is.True);
            Assert.That(listener, Is.False);
            Assert.That(native, Is.False);
            Assert.That(holds.Held, Is.False);
            Assert.That(listenerFlips, Is.EqualTo(2));
            Assert.That(nativeCalls, Is.EqualTo(2));
        }

        [Test]
        public void SharedSoundHoldSurvivesMinimizeThenEscThenRestoreThenClose()
        {
            bool listener = false, native = false;
            var holds = new AudioPauseHolds(on => listener = on, on => { native = on; return true; });
            var esc = new PauseHolds.Owner("the Esc menu");
            var min = new PauseHolds.Owner("Pause while minimized");

            // Minimize holds sound.
            holds.Hold(min, true);
            Assert.That(listener, Is.True);
            Assert.That(native, Is.True);

            // Esc opens too.
            holds.Hold(esc, true);
            Assert.That(holds.Count, Is.EqualTo(2));

            // Restore releases minimize hold; Esc keeps both paused.
            holds.Hold(min, false);
            Assert.That(listener, Is.True);
            Assert.That(native, Is.True);

            // Esc closes -> releases both.
            holds.Hold(esc, false);
            Assert.That(listener, Is.False);
            Assert.That(native, Is.False);
            Assert.That(holds.Held, Is.False);

            // Extra release by non-holder does nothing.
            Assert.That(holds.Hold(min, false), Is.False);
        }

        [Test]
        public void SharedSoundHoldAppliesPendingNativeHoldOnceBridgeStarts()
        {
            bool bridgeReady = false, listener = false, native = false;
            var holds = new AudioPauseHolds(
                on => listener = on,
                on => { if (!bridgeReady) return false; native = on; return true; });
            var min = new PauseHolds.Owner("Pause while minimized");

            holds.Hold(min, true);
            Assert.That(listener, Is.True);
            Assert.That(native, Is.False);
            Assert.That(holds.NativeHeld, Is.False);

            bridgeReady = true;
            holds.SyncNative();
            Assert.That(native, Is.True, "native sound hold applied once bridge became ready");
            Assert.That(holds.NativeHeld, Is.True);

            holds.Hold(min, false);
            Assert.That(listener, Is.False);
            Assert.That(native, Is.False);
        }

        [Test]
        public void OldSettingsFilesLoadNewBackgroundDefaultsAndOverridesWin()
        {
            string dir = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"))).FullName;
            try
            {
                // An old settings.json saved before lane B81 has neither PauseWhileMinimized nor UnfocusedFrameLimit.
                File.WriteAllText(Path.Combine(dir, "settings.json"),
                    "{\"FrameLimit\":90,\"BackgroundFullSpeed\":false}");
                var loaded = UserSettings.Load(dir);
                Assert.That(loaded.PauseWhileMinimized, Is.False, "Pause while minimized defaults to Off");
                Assert.That(loaded.UnfocusedFrameLimit, Is.EqualTo(30), "Frame limit when unfocused defaults to 30");

                // Command-line overrides win without mutating the saved settings.
                var overridden = loaded.WithOverrides(
                    a => a == "minimized" ? "pause" : a == "unfocused-fps" ? "15" : null, _ => false);
                Assert.That(overridden.PauseWhileMinimized, Is.True);
                Assert.That(overridden.UnfocusedFrameLimit, Is.EqualTo(15));
                Assert.That(loaded.PauseWhileMinimized, Is.False);
                Assert.That(loaded.UnfocusedFrameLimit, Is.EqualTo(30));

                // Unlimited (-1) and PauseWhileMinimized persist cleanly across Save/Load.
                loaded.PauseWhileMinimized = true;
                loaded.UnfocusedFrameLimit = -1;
                loaded.Save(dir);
                var reloaded = UserSettings.Load(dir);
                Assert.That(reloaded.PauseWhileMinimized, Is.True);
                Assert.That(reloaded.UnfocusedFrameLimit, Is.EqualTo(-1));

                // Invalid / 0 unfocused frame limits clamp back to 30.
                File.WriteAllText(Path.Combine(dir, "settings.json"), "{\"UnfocusedFrameLimit\":0}");
                Assert.That(UserSettings.Load(dir).UnfocusedFrameLimit, Is.EqualTo(30));
                File.WriteAllText(Path.Combine(dir, "settings.json"), "{\"UnfocusedFrameLimit\":-5}");
                Assert.That(UserSettings.Load(dir).UnfocusedFrameLimit, Is.EqualTo(30));
            }
            finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
        }

        [Test]
        public void DisplayPageShowsNewRowsAndCommandLinePinsThem()
        {
            bool savedFullSpeed = UserSettings.Current.BackgroundFullSpeed;
            bool savedPause = UserSettings.Current.PauseWhileMinimized;
            int savedUnfocused = UserSettings.Current.UnfocusedFrameLimit;
            GameObject host = null;
            PauseView view = null;
            try
            {
                UserSettings.Current.BackgroundFullSpeed = false;
                UserSettings.Current.PauseWhileMinimized = false;
                UserSettings.Current.UnfocusedFrameLimit = 30;
                BackgroundPower.TestCommandLineFullSpeed = null;
                BackgroundPower.TestCommandLinePauseMinimized = null;
                BackgroundPower.TestCommandLineUnfocusedFps = null;

                host = new GameObject("Background options test");
                var ui = host.AddComponent<Ui>();
                view = new PauseView(new VisualElement(), ui);
                view.OpenForTest();
                var options = view.Options;
                options.Show(null, null);
                options.SetCategory(OptionsPanel.DisplayPage);

                Assert.That(options.TryRowTextForTest(OptionsPanel.DisplayPage, "Pause while minimized", out string pauseBefore), Is.True);
                Assert.That(pauseBefore, Does.Contain("Off"));
                Assert.That(options.TryRowTextForTest(OptionsPanel.DisplayPage, "Frame limit when unfocused", out string fpsBefore), Is.True);
                Assert.That(fpsBefore, Does.Contain("30 fps"));
                Assert.That(options.TryRowEnabledForTest(OptionsPanel.DisplayPage, "Frame limit when unfocused", out bool fpsEnabled, out bool fpsGreyed), Is.True);
                Assert.That(fpsEnabled, Is.True);
                Assert.That(fpsGreyed, Is.False);

                Assert.That(options.FocusAndStepRowForTest(OptionsPanel.DisplayPage, "Pause while minimized", 1), Is.True);
                Assert.That(UserSettings.Current.PauseWhileMinimized, Is.True);
                Assert.That(options.TryRowTextForTest(OptionsPanel.DisplayPage, "Pause while minimized", out string pauseAfter), Is.True);
                Assert.That(pauseAfter, Does.Contain("On"));

                Assert.That(options.FocusAndStepRowForTest(OptionsPanel.DisplayPage, "Frame limit when unfocused", -1), Is.True);
                Assert.That(UserSettings.Current.UnfocusedFrameLimit, Is.EqualTo(15));
                Assert.That(options.TryRowTextForTest(OptionsPanel.DisplayPage, "Frame limit when unfocused", out string fpsAfter), Is.True);
                Assert.That(fpsAfter, Does.Contain("15 fps"));

                // Switching "In the background" to Full speed greys out "Frame limit when unfocused" (Save power only).
                Assert.That(options.FocusAndStepRowForTest(OptionsPanel.DisplayPage, "In the background", 1), Is.True);
                Assert.That(options.TryRowEnabledForTest(OptionsPanel.DisplayPage, "Frame limit when unfocused", out bool fpsEnFull, out bool fpsGreyFull), Is.True);
                Assert.That(fpsEnFull, Is.False);
                Assert.That(fpsGreyFull, Is.True);
                // Switching back to Save power re-enables it.
                Assert.That(options.FocusAndStepRowForTest(OptionsPanel.DisplayPage, "In the background", 1), Is.True);
                Assert.That(options.TryRowEnabledForTest(OptionsPanel.DisplayPage, "Frame limit when unfocused", out bool fpsEnBack, out bool fpsGreyBack), Is.True);
                Assert.That(fpsEnBack, Is.True);
                Assert.That(fpsGreyBack, Is.False);

                view.Dispose();
                view = null;

                // Command-line pinning shows (command line), greys the row, and does not overwrite saved prefs.
                UserSettings.Current.PauseWhileMinimized = false;
                UserSettings.Current.UnfocusedFrameLimit = 30;
                BackgroundPower.TestCommandLinePauseMinimized = true;
                BackgroundPower.TestCommandLineUnfocusedFps = 15;
                view = new PauseView(new VisualElement(), ui);
                view.OpenForTest();
                options = view.Options;
                options.Show(null, null);
                options.SetCategory(OptionsPanel.DisplayPage);

                Assert.That(options.TryRowTextForTest(OptionsPanel.DisplayPage, "Pause while minimized", out string pinnedPause), Is.True);
                Assert.That(pinnedPause, Does.Contain("(command line)").And.Contain("On"));
                Assert.That(options.TryRowEnabledForTest(OptionsPanel.DisplayPage, "Pause while minimized", out _, out bool pausePinnedGrey), Is.True);
                Assert.That(pausePinnedGrey, Is.True);
                Assert.That(options.TryRowTextForTest(OptionsPanel.DisplayPage, "Frame limit when unfocused", out string pinnedFps), Is.True);
                Assert.That(pinnedFps, Does.Contain("(command line)").And.Contain("15 fps"));
                Assert.That(options.TryRowEnabledForTest(OptionsPanel.DisplayPage, "Frame limit when unfocused", out _, out bool fpsPinnedGrey), Is.True);
                Assert.That(fpsPinnedGrey, Is.True);

                options.FocusAndStepRowForTest(OptionsPanel.DisplayPage, "Pause while minimized", 1);
                options.FocusAndStepRowForTest(OptionsPanel.DisplayPage, "Frame limit when unfocused", 1);
                Assert.That(UserSettings.Current.PauseWhileMinimized, Is.False, "pinned row does not overwrite saved value");
                Assert.That(UserSettings.Current.UnfocusedFrameLimit, Is.EqualTo(30), "pinned row does not overwrite saved value");
            }
            finally
            {
                BackgroundPower.TestCommandLineFullSpeed = null;
                BackgroundPower.TestCommandLinePauseMinimized = null;
                BackgroundPower.TestCommandLineUnfocusedFps = null;
                UserSettings.Current.BackgroundFullSpeed = savedFullSpeed;
                UserSettings.Current.PauseWhileMinimized = savedPause;
                UserSettings.Current.UnfocusedFrameLimit = savedUnfocused;
                view?.Dispose();
                if (host != null) UnityEngine.Object.DestroyImmediate(host);
            }
        }
    }
}
