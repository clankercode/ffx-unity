using System;
using System.IO;
using FFXU.Runtime;
using FFXU.Runtime.Looks;
using FFXU.Runtime.Looks.FrameGen;
using FFXU.Runtime.UI;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Tests.EditMode
{
    public sealed class MovieFrameGenTests
    {
        [TearDown]
        public void TearDown()
        {
            LiveLook.ForgetForTest();
            MovieFrameGenRuntime.ResetForTest(null, false);
            MovieFrameGenResources.SetSupportedForTest(null);
        }

        [Test]
        public void CutRuleCatchesFirstFrameNonConsecutiveScdAndMad()
        {
            // Normal intra-shot consecutive pair: not a cut
            Assert.That(MovieFrameGenSettings.IsCut(10, 11, 0.08f, 0.03f), Is.False);
            Assert.That(MovieFrameGenSettings.IsCut(10, 11, MovieFrameGenSettings.DefaultScdThreshold, MovieFrameGenSettings.DefaultMadThreshold), Is.False);

            // First frame / missing history
            Assert.That(MovieFrameGenSettings.IsCut(-1, 0, 0.0f, 0.0f), Is.True);

            // Non-consecutive frames (seek forward, loop wrap, dropped frame, repeated frame)
            Assert.That(MovieFrameGenSettings.IsCut(10, 12, 0.01f, 0.01f), Is.True);
            Assert.That(MovieFrameGenSettings.IsCut(100, 0, 0.01f, 0.01f), Is.True);
            Assert.That(MovieFrameGenSettings.IsCut(10, 10, 0.0f, 0.0f), Is.True);

            // AMD SCD histogram divergence cut (requires non-trivial MAD so spray/white-bin flicker doesn't false-trigger)
            Assert.That(MovieFrameGenSettings.IsCut(24, 25, MovieFrameGenSettings.DefaultScdThreshold + 0.01f, MovieFrameGenSettings.DefaultScdMadMinThreshold + 0.02f), Is.True);
            Assert.That(MovieFrameGenSettings.IsCut(24, 25, 0.85f, 0.06f), Is.False, "histogram spike with tiny pixel MAD (e.g. ocean spray) is not a cut");

            // Same-brightness shot cut caught by standalone luma MAD guard
            Assert.That(MovieFrameGenSettings.IsCut(24, 25, 0.12f, MovieFrameGenSettings.DefaultMadThreshold + 0.01f), Is.True);

            // NaN values fail closed (treat as cut)
            Assert.That(MovieFrameGenSettings.IsCut(10, 11, float.NaN, 0.01f), Is.True);
            Assert.That(MovieFrameGenSettings.IsCut(10, 11, 0.01f, float.NaN), Is.True);
        }

        [Test]
        public void MidpointTimingAlternatesCleanlyAt60HzAndHandlesFirstAndLastFrames()
        {
            const double fps = 30000.0 / 1001.0;
            const double period = 1.0 / fps; // 33.3667 ms
            const double dt60 = 1.0 / 60.0;  // 16.6667 ms (0.017 ms shorter than period/2!)
            var sched = new MidpointSchedule();

            // Frame 0 (first frame): shown directly, not generated
            var d0 = sched.Update(0, fps, 0.0, dt60, atEnd: false, fgActive: true);
            Assert.That(d0.Slot, Is.EqualTo(MovieFrameSlot.Current));
            Assert.That(d0.SourceFrame, Is.EqualTo(0));
            Assert.That(d0.IsGenerated, Is.False);
            Assert.That(d0.NeedsMidpointCompute, Is.False);

            // Frame 1 arrives at t = 33.37 ms: first half shows prev (frame 0)
            double t1 = period;
            var d1a = sched.Update(1, fps, t1, dt60, atEnd: false, fgActive: true);
            Assert.That(d1a.Slot, Is.EqualTo(MovieFrameSlot.Previous));
            Assert.That(d1a.SourceFrame, Is.EqualTo(0));
            Assert.That(d1a.ShownMovieTime, Is.EqualTo(0.0).Within(1e-6));
            Assert.That(d1a.IsGenerated, Is.False);
            Assert.That(d1a.NeedsMidpointCompute, Is.False);

            // Next 60 Hz refresh (16.6667 ms later, slightly before 16.6833 ms): nearest-refresh flips cleanly to Midpoint!
            var d1b = sched.Update(1, fps, t1 + dt60, dt60, atEnd: false, fgActive: true);
            Assert.That(d1b.Slot, Is.EqualTo(MovieFrameSlot.Midpoint));
            Assert.That(d1b.SourceFrame, Is.EqualTo(0));
            Assert.That(d1b.ShownMovieTime, Is.EqualTo(0.5 / fps).Within(1e-6));
            Assert.That(d1b.IsGenerated, Is.True);
            Assert.That(d1b.NeedsMidpointCompute, Is.True);
            Assert.That(d1b.DisplayKey, Is.Not.EqualTo(d1a.DisplayKey));

            // A second refresh within the midpoint half (e.g. 120 Hz) reuses the already-computed midpoint
            var d1c = sched.Update(1, fps, t1 + dt60 + 0.008, 0.008, atEnd: false, fgActive: true);
            Assert.That(d1c.Slot, Is.EqualTo(MovieFrameSlot.Midpoint));
            Assert.That(d1c.NeedsMidpointCompute, Is.False);
            Assert.That(d1c.DisplayKey, Is.EqualTo(d1b.DisplayKey));

            // Last frame (frame 2, atEnd = true): plays prev (1) -> mid (1.5) -> then holds final frame (2) on exact 60 Hz cadence
            double t2 = 2.0 * period;
            var d2a = sched.Update(2, fps, t2, dt60, atEnd: true, fgActive: true);
            Assert.That(d2a.Slot, Is.EqualTo(MovieFrameSlot.Previous));
            Assert.That(d2a.SourceFrame, Is.EqualTo(1));

            var d2b = sched.Update(2, fps, t2 + dt60, dt60, atEnd: true, fgActive: true);
            Assert.That(d2b.Slot, Is.EqualTo(MovieFrameSlot.Midpoint));
            Assert.That(d2b.IsGenerated, Is.True);

            var d2c = sched.Update(2, fps, t2 + 2.0 * dt60, dt60, atEnd: true, fgActive: true);
            Assert.That(d2c.Slot, Is.EqualTo(MovieFrameSlot.Current));
            Assert.That(d2c.SourceFrame, Is.EqualTo(2));
            Assert.That(d2c.ShownMovieTime, Is.EqualTo(2.0 / fps).Within(1e-6));
            Assert.That(d2c.IsGenerated, Is.False);
        }

        [Test]
        public void MidpointScheduleResetsCleanlyOnSeekOrJump()
        {
            const double fps = 30000.0 / 1001.0;
            var sched = new MidpointSchedule();
            sched.Update(10, fps, 0.0, 0.016, false, true);
            sched.Update(11, fps, 0.033, 0.016, false, true);

            // Jump to frame 50 (seek): must not interpolate 11 -> 50
            var jumped = sched.Update(50, fps, 0.066, 0.016, false, true);
            Assert.That(jumped.Slot, Is.EqualTo(MovieFrameSlot.Current));
            Assert.That(jumped.IsGenerated, Is.False);
            Assert.That(jumped.SourceFrame, Is.EqualTo(50));
            Assert.That(jumped.IsConsecutivePair, Is.False);
        }

        [Test]
        public void FallbackRulesDisableAbove1xClassicPausedSeekingAndOverBudget()
        {
            // Remastered, Fsr3, 1x, playing, supported -> active
            Assert.That(MovieFrameGenSettings.ShouldGenerate(false, MovieFrameGenMode.Fsr3, 1.0, false, false, true, false), Is.True);

            // Above 1x (and below 1x): falls back to plain 30 fps
            Assert.That(MovieFrameGenSettings.ShouldGenerate(false, MovieFrameGenMode.Fsr3, 2.0, false, false, true, false), Is.False);
            Assert.That(MovieFrameGenSettings.ShouldGenerate(false, MovieFrameGenMode.Fsr3, 4.0, false, false, true, false), Is.False);
            Assert.That(MovieFrameGenSettings.ShouldGenerate(false, MovieFrameGenMode.Fsr3, 0.5, false, false, true, false), Is.False);

            // Classic look: always Off
            Assert.That(MovieFrameGenSettings.ShouldGenerate(true, MovieFrameGenMode.Fsr3, 1.0, false, false, true, false), Is.False);
            Assert.That(MovieFrameGenSettings.EffectiveMode(classicLook: true, savedEnabled: true, cliOverride: MovieFrameGenMode.Fsr3), Is.EqualTo(MovieFrameGenMode.Off));

            // Paused, seeking, unsupported GPU, budget exceeded, or already high-fps replacement movie
            Assert.That(MovieFrameGenSettings.ShouldGenerate(false, MovieFrameGenMode.Fsr3, 1.0, true, false, true, false), Is.False);
            Assert.That(MovieFrameGenSettings.ShouldGenerate(false, MovieFrameGenMode.Fsr3, 1.0, false, true, true, false), Is.False);
            Assert.That(MovieFrameGenSettings.ShouldGenerate(false, MovieFrameGenMode.Fsr3, 1.0, false, false, false, false), Is.False);
            Assert.That(MovieFrameGenSettings.ShouldGenerate(false, MovieFrameGenMode.Fsr3, 1.0, false, false, true, true), Is.False);
            Assert.That(MovieFrameGenSettings.ShouldGenerate(false, MovieFrameGenMode.Fsr3, 1.0, false, false, true, false, sourceFrameRate: 60.0), Is.False);
            Assert.That(MovieFrameGenSettings.ShouldGenerate(false, MovieFrameGenMode.Fsr3, 1.0, false, false, true, false, sourceFrameRate: 59.94), Is.False);
            Assert.That(MovieFrameGenSettings.ShouldGenerate(false, MovieFrameGenMode.Fsr3, 1.0, false, false, true, false, sourceFrameRate: 30000.0 / 1001.0), Is.True);

            // Decoder lead matches 1 source frame when active and 0 when off
            Assert.That(MovieFrameGenSettings.DecoderLeadSeconds(true, 30000.0 / 1001.0), Is.EqualTo(1001.0 / 30000.0).Within(1e-6));
            Assert.That(MovieFrameGenSettings.DecoderLeadSeconds(false, 30000.0 / 1001.0), Is.EqualTo(0.0));

            // Budget guard trips on sustained slow frames and recovers once fast again
            var guard = new FrameBudgetGuard();
            for (int i = 0; i < FrameBudgetGuard.TripCount; i++)
                guard.Observe(FrameBudgetGuard.OverBudgetMs + 2.0, false);
            Assert.That(guard.FallbackActive, Is.True);
            Assert.That(guard.TripEvents, Is.EqualTo(1));

            for (int i = 0; i < FrameBudgetGuard.RecoverCount; i++)
                guard.Observe(10.0, false);
            Assert.That(guard.FallbackActive, Is.False);
        }

        [Test]
        public void OldSettingsFileDefaultsToOnOnceAndCliOverridesWithoutMutatingSaved()
        {
            string dir = Path.Combine(Path.GetTempPath(), "ffxu-movie-fg-test-" + Guid.NewGuid().ToString("N"));
            try
            {
                Directory.CreateDirectory(dir);
                Assert.That(new UserSettings().MovieFrameGen, Is.True, "a fresh install plays 60 fps movies (owner, 2026-12-07)");

                // Simulate an older settings.json written before MovieFrameGen existed
                File.WriteAllText(Path.Combine(dir, "settings.json"), "{\"FrameLimit\":60,\"ClassicLook\":false}");
                var loaded = UserSettings.Load(dir);
                Assert.That(loaded.MovieFrameGen, Is.True, "old settings file gets the new default On");
                Assert.That(loaded.MovieFrameGenVersion, Is.EqualTo(1));

                // A file saved while the default was Off (field written, no version) also gets On once
                File.WriteAllText(Path.Combine(dir, "settings.json"), "{\"FrameLimit\":60,\"MovieFrameGen\":false}");
                Assert.That(UserSettings.Load(dir).MovieFrameGen, Is.True, "the old default Off was never a choice");

                // CLI --movie-fg=off turns it off for this run without changing the saved object
                var run = loaded.WithOverrides(k => k == "movie-fg" ? "off" : null, _ => false);
                Assert.That(run.MovieFrameGen, Is.False);
                Assert.That(loaded.MovieFrameGen, Is.True);

                // Off chosen after the change is kept across a save and load
                loaded.MovieFrameGen = false;
                loaded.Save(dir);
                var keptOff = UserSettings.Load(dir);
                Assert.That(keptOff.MovieFrameGen, Is.False, "a player's own Off survives a reload");
                var runOn = keptOff.WithOverrides(k => k == "movie-fg" ? "fsr3" : null, _ => false);
                Assert.That(runOn.MovieFrameGen, Is.True);
                Assert.That(keptOff.MovieFrameGen, Is.False);

                // Round-trip save when toggled On
                keptOff.MovieFrameGen = true;
                keptOff.Save(dir);
                var reloaded = UserSettings.Load(dir);
                Assert.That(reloaded.MovieFrameGen, Is.True);

                // CLI --movie-fg=off overrides saved On
                var runOff = reloaded.WithOverrides(k => k == "movie-fg" ? "off" : null, _ => false);
                Assert.That(runOff.MovieFrameGen, Is.False);

                // Settings label reflects Classic vs Remastered vs CLI
                LiveLook.ResetForTest(classic: false, pinned: false);
                MovieFrameGenRuntime.ResetForTest(cliOverride: null, savedEnabled: false);
                Assert.That(MovieFrameGenRuntime.Label(new UserSettings { MovieFrameGen = false }), Is.EqualTo("Off"));
                Assert.That(MovieFrameGenRuntime.Label(new UserSettings { MovieFrameGen = true }), Is.EqualTo("On"));

                MovieFrameGenRuntime.ResetForTest(cliOverride: MovieFrameGenMode.Fsr3, savedEnabled: false);
                Assert.That(MovieFrameGenRuntime.Label(new UserSettings { MovieFrameGen = false }), Is.EqualTo("On (this run)"));

                LiveLook.ResetForTest(classic: true, pinned: false);
                Assert.That(MovieFrameGenRuntime.Label(new UserSettings { MovieFrameGen = true }), Is.EqualTo("Off (classic look)"));

                LiveLook.ResetForTest(classic: false, pinned: false);
                Assert.That(MovieFrameGenRuntime.Label(new UserSettings { MovieFrameGen = true }, gpuSupported: false), Is.EqualTo("Off (unsupported)"));
            }
            finally
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
        }

        [Test]
        public void OptionsRowGreysOutWhenComputeUnsupportedAndInClassic()
        {
            var prefs = UserSettings.Current;
            bool savedClassic = prefs.ClassicLook;
            bool savedFg = prefs.MovieFrameGen;
            GameObject host = null;
            PauseView view = null;
            try
            {
                LiveLook.ResetForTest(classic: false, pinned: false);
                MovieFrameGenRuntime.ResetForTest(cliOverride: null, savedEnabled: false);
                MovieFrameGenResources.SetSupportedForTest(false);
                prefs.ClassicLook = false;
                prefs.MovieFrameGen = false;

                host = new GameObject("Movie FG options row test");
                var ui = host.AddComponent<Ui>();
                view = new PauseView(new VisualElement(), ui);
                view.OpenForTest();
                var options = view.Options;
                options.Show(null, null);
                options.SetCategory(OptionsPanel.GraphicsPage);

                // Compute unsupported: row is disabled, greyed out, shows "Off (unsupported)", and ignores input
                Assert.That(options.TryRowTextForTest(OptionsPanel.GraphicsPage, "60 fps movies", out string unsupText), Is.True);
                Assert.That(unsupText, Does.Contain("Off (unsupported)").And.Not.Contain("‹"));
                Assert.That(options.TryRowEnabledForTest(OptionsPanel.GraphicsPage, "60 fps movies", out bool en, out bool grey), Is.True);
                Assert.That(en, Is.False);
                Assert.That(grey, Is.True);
                Assert.That(options.FocusAndStepRowForTest(OptionsPanel.GraphicsPage, "60 fps movies", 1), Is.True);
                Assert.That(prefs.MovieFrameGen, Is.False);

                // Compute supported + Remastered: row enables and toggles cleanly
                MovieFrameGenResources.SetSupportedForTest(true);
                options.Show(null, null);
                Assert.That(options.TryRowEnabledForTest(OptionsPanel.GraphicsPage, "60 fps movies", out en, out grey), Is.True);
                Assert.That(en, Is.True);
                Assert.That(grey, Is.False);
                Assert.That(options.FocusAndStepRowForTest(OptionsPanel.GraphicsPage, "60 fps movies", 1), Is.True);
                Assert.That(prefs.MovieFrameGen, Is.True);

                // Classic look: row greys out and shows "Off (classic look)"
                LiveLook.Toggle("test");
                options.LookChanged(true);
                Assert.That(options.TryRowTextForTest(OptionsPanel.GraphicsPage, "60 fps movies", out string classicText), Is.True);
                Assert.That(classicText, Does.Contain("Off (classic look)").And.Not.Contain("‹"));
                Assert.That(options.TryRowEnabledForTest(OptionsPanel.GraphicsPage, "60 fps movies", out en, out grey), Is.True);
                Assert.That(en, Is.False);
                Assert.That(grey, Is.True);
            }
            finally
            {
                prefs.ClassicLook = savedClassic;
                prefs.MovieFrameGen = savedFg;
                view?.Dispose();
                if (host != null) UnityEngine.Object.DestroyImmediate(host);
            }
        }

        [Test]
        public void BudgetGuardBacksOffLatchesWithoutStutterLoopAndResetsOnNewMovie()
        {
            var guard = new FrameBudgetGuard();

            // Trip 1: recovers after RecoverCount clean frames
            for (int i = 0; i < FrameBudgetGuard.TripCount; i++)
                guard.Observe(FrameBudgetGuard.OverBudgetMs + 4.0, false);
            Assert.That(guard.FallbackActive, Is.True);
            Assert.That(guard.Latched, Is.False);
            Assert.That(guard.TripEvents, Is.EqualTo(1));

            for (int i = 0; i < FrameBudgetGuard.RecoverCount - 1; i++)
                guard.Observe(16.6, false, pairCompleted: false);
            Assert.That(guard.FallbackActive, Is.True);
            guard.Observe(16.6, false, pairCompleted: false);
            Assert.That(guard.FallbackActive, Is.False, "transient spike recovers after RecoverCount clean frames");

            // Trip 2: exponential backoff requires 2x RecoverCount clean frames
            for (int i = 0; i < FrameBudgetGuard.TripCount; i++)
                guard.Observe(FrameBudgetGuard.OverBudgetMs + 4.0, false);
            Assert.That(guard.FallbackActive, Is.True);
            Assert.That(guard.Latched, Is.False);
            for (int i = 0; i < FrameBudgetGuard.RecoverCount; i++)
                guard.Observe(16.6, false, pairCompleted: false);
            Assert.That(guard.FallbackActive, Is.True, "second trip doubles cooldown");
            for (int i = 0; i < FrameBudgetGuard.RecoverCount; i++)
                guard.Observe(16.6, false, pairCompleted: false);
            Assert.That(guard.FallbackActive, Is.False);

            // Trip 3: latches for the rest of the movie so a slow box never enters a stutter loop
            for (int i = 0; i < FrameBudgetGuard.TripCount; i++)
                guard.Observe(FrameBudgetGuard.OverBudgetMs + 4.0, false);
            Assert.That(guard.FallbackActive, Is.True);
            Assert.That(guard.Latched, Is.True);
            for (int i = 0; i < FrameBudgetGuard.RecoverCount * 10; i++)
                guard.Observe(10.0, false, pairCompleted: false);
            Assert.That(guard.FallbackActive, Is.True, "latched fallback stays off until movie closes");

            // Reset (movie close / new movie) clears the latch
            guard.Reset();
            Assert.That(guard.FallbackActive, Is.False);
            Assert.That(guard.Latched, Is.False);
            Assert.That(guard.TripEvents, Is.EqualTo(0));

            // Missed midpoint streak ignores intermediate refreshes (pairCompleted: false)
            for (int i = 0; i < FrameBudgetGuard.TripCount; i++)
            {
                guard.Observe(20.0, missedMidpoint: true, pairCompleted: true);
                guard.Observe(20.0, missedMidpoint: false, pairCompleted: false);
            }
            Assert.That(guard.FallbackActive, Is.True, "intermediate display ticks must not reset missed-midpoint streak");
        }

        [Test]
        public void SeekGateIsInFlightExpiresIfSeekNeverLands()
        {
            var gate = new FFXU.Runtime.Media.MovieView.SeekGate();
            Assert.That(gate.IsInFlight(0.0), Is.False);
            Assert.That(gate.Due(-5.0, 10.0, follow: true, paused: false, rate: 1.0), Is.True);
            Assert.That(gate.IsInFlight(10.2), Is.True);
            Assert.That(gate.IsInFlight(10.0 + FFXU.Runtime.Media.MovieView.SeekGate.InFlight + 0.01), Is.False,
                "a lost seekCompleted event must not leave FG disabled forever");
        }

        [Test]
        public void OpticalFlowDispatchCoversFullFlowBoundsAcrossOddAndStandardSizes()
        {
            var sizes = new[] { (1280, 720), (1920, 1080), (640, 480), (853, 481), (1281, 721), (1280, 540), (64, 64) };
            foreach (var (w, h) in sizes)
            {
                int ofW = (w + 7) / 8;
                int ofH = (h + 7) / 8;
                for (int level = 0; level < MovieFrameGenerator.PyramidLevels; level++)
                {
                    var (gx, gy) = MovieFrameGenerator.OpticalFlowDispatchGroups(ofW, ofH);
                    Assert.That(gx * 2, Is.GreaterThanOrEqualTo(ofW), $"{w}x{h} L{level} X coverage");
                    Assert.That(gy * 2, Is.GreaterThanOrEqualTo(ofH), $"{w}x{h} L{level} Y coverage");
                    ofW = Math.Max(1, (ofW + 1) / 2);
                    ofH = Math.Max(1, (ofH + 1) / 2);
                }
            }
        }
    }
}
