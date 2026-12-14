// FFXU (lane B118, test-timing): EditMode timing tests for the shared self-test key/pad tap helper.
using System;
using System.Collections;
using System.Collections.Generic;
using FFXU.Runtime;
using FFXU.Runtime.Operations;
using FFXU.Runtime.UI;
using NUnit.Framework;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.UIElements;

namespace FFXU.Tests
{
    /// <summary>
    /// Verifies <see cref="SelfTestInput"/>'s real-time tap timing across frame rates (15 fps slow box through
    /// 300 fps fast box), modelling Unity InputSystem's next-frame state delivery.
    /// </summary>
    public sealed class SelfTestInputTests
    {
        private readonly struct KeySample
        {
            public readonly double Time;
            public readonly bool Pressed;
            public KeySample(double time, bool pressed) { Time = time; Pressed = pressed; }
        }

        /// <summary>
        /// Simulates Unity's player loop + InputSystem delivery for a coroutine that yields <c>null</c> once per frame.
        /// Any state queued on frame k takes effect at the start of frame k+1 (time t_{k+1}), before Update runs.
        /// </summary>
        private static (List<double> presses, List<double> releases, List<KeySample> edges) SimulateKey(
            Key watchKey, Func<SelfTestInput, IEnumerator> build, Func<int, double> dtForFrame, int maxFrames = 4000)
        {
            double now = 10.0;
            bool currentDown = false;
            bool? pendingDown = null;
            var presses = new List<double>();
            var releases = new List<double>();
            var edges = new List<KeySample>();

            var input = new SelfTestInput(keys =>
            {
                bool down = false;
                for (int i = 0; i < keys.Length; i++)
                    if (keys[i] == watchKey) { down = true; break; }
                pendingDown = down;
            }, () => now);

            var routine = build(input);
            bool running = routine.MoveNext(); // frame 0: initial work before first yield
            int frame = 0;
            while (running || pendingDown.HasValue)
            {
                frame++;
                Assert.That(frame, Is.LessThanOrEqualTo(maxFrames), "simulation exceeded max frames");
                now += dtForFrame(frame);

                // InputSystem.Update() at the start of frame k delivers what frame k-1 queued.
                if (pendingDown.HasValue)
                {
                    bool next = pendingDown.Value;
                    pendingDown = null;
                    if (next != currentDown)
                    {
                        currentDown = next;
                        edges.Add(new KeySample(now, next));
                        if (next) presses.Add(now);
                        else releases.Add(now);
                    }
                }

                if (running) running = routine.MoveNext();
            }
            return (presses, releases, edges);
        }

        [TestCase(12)]
        [TestCase(15)]
        [TestCase(17)]
        [TestCase(20)]
        [TestCase(30)]
        [TestCase(60)]
        [TestCase(120)]
        [TestCase(300)]
        public void DoubleTapLandsInsideDefaultWindowAtAnyFrameRate(int fps)
        {
            double dt = 1.0 / fps;
            var (presses, releases, _) = SimulateKey(Key.Backslash,
                input => input.DoubleTap(Key.Backslash), _ => dt);

            Assert.That(presses.Count, Is.EqualTo(2), $"at {fps} fps: two distinct presses");
            Assert.That(releases.Count, Is.EqualTo(2), $"at {fps} fps: two distinct releases");

            var detector = new DoubleTap();
            Assert.That(detector.Press(presses[0]), Is.False, "first press opens the window");
            Assert.That(detector.Press(presses[1]), Is.True,
                $"at {fps} fps: second press at +{presses[1] - presses[0]:F4} s must land inside {DoubleTap.DefaultWindow} s");

            // Each tap stayed down for at least DefaultHoldSeconds (or one full frame at low FPS), and released for
            // at least DefaultReleaseSeconds between the first release and the second press.
            for (int i = 0; i < 2; i++)
            {
                double held = releases[i] - presses[i];
                Assert.That(held, Is.GreaterThanOrEqualTo(SelfTestInput.DefaultHoldSeconds - 1e-6),
                    $"at {fps} fps: tap {i} held {held:F4} s");
            }
            double gap = presses[1] - releases[0];
            Assert.That(gap, Is.GreaterThanOrEqualTo(SelfTestInput.DefaultReleaseSeconds - 1e-6),
                $"at {fps} fps: release gap {gap:F4} s");
        }

        [TestCase(15)]
        [TestCase(300)]
        public void TwoConsecutiveTapCallsAlsoLandInsideDoubleTapWindow(int fps)
        {
            double dt = 1.0 / fps;
            IEnumerator TwoTaps(SelfTestInput input)
            {
                var a = input.Tap(Key.Backslash);
                while (a.MoveNext()) yield return a.Current;
                var b = input.Tap(Key.Backslash);
                while (b.MoveNext()) yield return b.Current;
            }

            var (presses, _, _) = SimulateKey(Key.Backslash, TwoTaps, _ => dt);
            Assert.That(presses.Count, Is.EqualTo(2));
            var detector = new DoubleTap();
            Assert.That(detector.Press(presses[0]), Is.False);
            Assert.That(detector.Press(presses[1]), Is.True,
                $"at {fps} fps: +{presses[1] - presses[0]:F4} s must fit in {DoubleTap.DefaultWindow} s");
        }

        [Test]
        public void DoubleTapLandsUnderJitterySlowBoxFrames()
        {
            // Alternating slow (15 fps = 66.7 ms) and fast (120 fps = 8.3 ms) frames, with a 100 ms hitch.
            double[] pattern = { 1.0 / 15.0, 0.100, 1.0 / 120.0, 1.0 / 15.0, 1.0 / 60.0 };
            var (presses, releases, _) = SimulateKey(Key.Backslash,
                input => input.DoubleTap(Key.Backslash), frame => pattern[(frame - 1) % pattern.Length]);

            Assert.That(presses.Count, Is.EqualTo(2));
            Assert.That(releases.Count, Is.EqualTo(2));
            for (int i = 0; i < 2; i++)
                Assert.That(releases[i] - presses[i], Is.GreaterThanOrEqualTo(SelfTestInput.DefaultHoldSeconds - 1e-6),
                    $"jittery tap {i} hold must not collapse below DefaultHoldSeconds");
            Assert.That(presses[1] - releases[0], Is.GreaterThanOrEqualTo(SelfTestInput.DefaultReleaseSeconds - 1e-6),
                "jittery release gap must not collapse below DefaultReleaseSeconds");
            var detector = new DoubleTap();
            Assert.That(detector.Press(presses[0]), Is.False);
            Assert.That(detector.Press(presses[1]), Is.True,
                $"jittery slow box: +{presses[1] - presses[0]:F4} s must fit in {DoubleTap.DefaultWindow} s");
        }

        [Test]
        public void DeliveryFrameHitchDoesNotCollapseGameHoldAtHighFps()
        {
            // Frame 1 hitches 150 ms (GC/load) right on press delivery, followed by 300 fps frames (3.33 ms).
            // Measuring hold from delivery guarantees the key stays held >= GameHoldSeconds (0.12 s), never 3.33 ms.
            var (presses, releases, _) = SimulateKey(Key.V,
                input => input.Tap(Key.V, SelfTestInput.GameHoldSeconds),
                frame => frame == 1 ? 0.150 : 1.0 / 300.0);

            Assert.That(presses.Count, Is.EqualTo(1));
            Assert.That(releases.Count, Is.EqualTo(1));
            double held = releases[0] - presses[0];
            Assert.That(held, Is.GreaterThanOrEqualTo(SelfTestInput.GameHoldSeconds - 1e-6),
                $"after a 150 ms delivery hitch at 300 fps, Key.V stayed held {held:F4} s");
        }

        [TestCase(15)]
        [TestCase(300)]
        public void SingleTapPastWindowDoesNotTriggerDoubleTap(int fps)
        {
            double dt = 1.0 / fps;
            IEnumerator SpacedTaps(SelfTestInput input)
            {
                var a = input.Tap(Key.Backslash);
                while (a.MoveNext()) yield return a.Current;
                var pause = input.WaitSeconds(DoubleTap.DefaultWindow + 0.1);
                while (pause.MoveNext()) yield return pause.Current;
                var b = input.Tap(Key.Backslash);
                while (b.MoveNext()) yield return b.Current;
            }

            var (presses, _, _) = SimulateKey(Key.Backslash, SpacedTaps, _ => dt);
            Assert.That(presses.Count, Is.EqualTo(2));
            var detector = new DoubleTap();
            Assert.That(detector.Press(presses[0]), Is.False);
            Assert.That(detector.Press(presses[1]), Is.False,
                $"at {fps} fps: +{presses[1] - presses[0]:F4} s should be past the double-tap window");
        }

        [TestCase(15)]
        [TestCase(300)]
        public void GameHoldSecondsCoversMultipleNative30HzUpdates(int fps)
        {
            double dt = 1.0 / fps;
            var (presses, releases, _) = SimulateKey(Key.V,
                input => input.Tap(Key.V, SelfTestInput.GameHoldSeconds), _ => dt);

            Assert.That(presses.Count, Is.EqualTo(1));
            Assert.That(releases.Count, Is.EqualTo(1));
            double held = releases[0] - presses[0];
            Assert.That(held, Is.GreaterThanOrEqualTo(SelfTestInput.GameHoldSeconds - 1e-6),
                $"at {fps} fps: held {held:F4} s");
        }

        [TestCase(15)]
        [TestCase(300)]
        public void TapPadDeliversTimedPressAndRelease(int fps)
        {
            double dt = 1.0 / fps;
            double now = 5.0;
            bool currentDown = false;
            bool? pendingDown = null;
            double pressAt = -1, releaseAt = -1;

            var input = new SelfTestInput(_ => { }, () => now, state =>
            {
                pendingDown = (state.buttons & (1u << (int)GamepadButton.South)) != 0;
            });

            var routine = input.TapPad(GamepadButton.South);
            bool running = routine.MoveNext();
            int guard = 0;
            while (running || pendingDown.HasValue)
            {
                Assert.That(++guard, Is.LessThan(1000));
                now += dt;
                if (pendingDown.HasValue)
                {
                    bool next = pendingDown.Value;
                    pendingDown = null;
                    if (next != currentDown)
                    {
                        currentDown = next;
                        if (next) pressAt = now; else releaseAt = now;
                    }
                }
                if (running) running = routine.MoveNext();
            }

            Assert.That(pressAt, Is.GreaterThan(5.0));
            Assert.That(releaseAt - pressAt, Is.GreaterThanOrEqualTo(SelfTestInput.DefaultHoldSeconds - 1e-6));
        }

        [TestCase(15)]
        [TestCase(300)]
        public void WaitUntilHonoursConditionAndRealTimeTimeout(int fps)
        {
            double dt = 1.0 / fps;
            double now = 0;
            var input = new SelfTestInput(_ => { }, () => now);

            // Already true -> zero frames waited
            int frames = 0;
            var immediate = input.WaitUntil(() => true, 1.0, () => frames++);
            while (immediate.MoveNext()) now += dt;
            Assert.That(frames, Is.EqualTo(0));

            // Becomes true at 0.2 s -> stops right after 0.2 s
            now = 0;
            double readyAt = 0.2;
            var arrives = input.WaitUntil(() => now >= readyAt, 1.0);
            while (arrives.MoveNext()) now += dt;
            Assert.That(now, Is.GreaterThanOrEqualTo(readyAt).And.LessThan(readyAt + dt + 1e-6));

            // Never true -> stops at the 0.3 s timeout regardless of frame rate
            now = 0;
            var timesOut = input.WaitUntil(() => false, 0.3);
            while (timesOut.MoveNext()) now += dt;
            Assert.That(now, Is.GreaterThanOrEqualTo(0.3 - 1e-6).And.LessThan(0.3 + dt + 1e-6));
        }

        [TestCase(15, 0.140)]
        [TestCase(60, 0.180)]
        [TestCase(300, 0.220)]
        public void DoubleTapLandsWithSingleHitchInMiddle(int fps, double hitchSeconds)
        {
            // A single long frame right in the middle of a double tap (frame 2, during the first hold, and frame 3,
            // on the first release) must still land both presses inside DoubleTap.DefaultWindow without collapsing holds.
            double dt = 1.0 / fps;
            foreach (int hitchFrame in new[] { 2, 3 })
            {
                var (presses, releases, _) = SimulateKey(Key.Backslash,
                    input => input.DoubleTap(Key.Backslash),
                    frame => frame == hitchFrame ? hitchSeconds : dt);

                Assert.That(presses.Count, Is.EqualTo(2), $"fps={fps} hitchFrame={hitchFrame}");
                Assert.That(releases.Count, Is.EqualTo(2), $"fps={fps} hitchFrame={hitchFrame}");
                for (int i = 0; i < 2; i++)
                    Assert.That(releases[i] - presses[i], Is.GreaterThanOrEqualTo(SelfTestInput.DefaultHoldSeconds - 1e-6),
                        $"fps={fps} hitchFrame={hitchFrame}: tap {i} hold collapsed");
                Assert.That(presses[1] - releases[0], Is.GreaterThanOrEqualTo(SelfTestInput.DefaultReleaseSeconds - 1e-6),
                    $"fps={fps} hitchFrame={hitchFrame}: release gap collapsed");
                var detector = new DoubleTap();
                Assert.That(detector.Press(presses[0]), Is.False);
                Assert.That(detector.Press(presses[1]), Is.True,
                    $"fps={fps} hitchFrame={hitchFrame} hitch={hitchSeconds:F3}s: +{presses[1] - presses[0]:F4} s exceeded {DoubleTap.DefaultWindow} s");
            }
        }

        [Test]
        public void AllowsFpsCapRestrictsToNonBenchmarkSelfTests()
        {
            Assert.That(SelfTestInput.AllowsFpsCap(new[] { "FFXUnity", "--selftest-ops-cameras=quick", "--devsave=7", "--fps-cap=15" }), Is.True);
            Assert.That(SelfTestInput.AllowsFpsCap(new[] { "FFXUnity", "--selftest", "--fps-cap=15" }), Is.True);
            Assert.That(SelfTestInput.AllowsFpsCap(new[] { "FFXUnity", "--selftest-controls", "--selftest-timeout=60", "--fps-cap=15" }), Is.True);

            // Normal player runs and modifier-only runs must never be capped.
            Assert.That(SelfTestInput.AllowsFpsCap(new[] { "FFXUnity", "--fps-cap=15" }), Is.False);
            Assert.That(SelfTestInput.AllowsFpsCap(new[] { "FFXUnity", "--devsave=7", "--fps-cap=15" }), Is.False);
            Assert.That(SelfTestInput.AllowsFpsCap(new[] { "FFXUnity", "--selftest-timeout=60", "--fps-cap=15" }), Is.False);

            // Benchmarks, cost runs, and background-power checks must never be capped.
            Assert.That(SelfTestInput.AllowsFpsCap(new[] { "FFXUnity", "--bench=10", "--fps-cap=15" }), Is.False);
            Assert.That(SelfTestInput.AllowsFpsCap(new[] { "FFXUnity", "--screen-bench=out.json", "--fps-cap=15" }), Is.False);
            Assert.That(SelfTestInput.AllowsFpsCap(new[] { "FFXUnity", "--look-test", "--fps-cap=15" }), Is.False);
            Assert.That(SelfTestInput.AllowsFpsCap(new[] { "FFXUnity", "--world-frame-times=out.csv", "--fps-cap=15" }), Is.False);
            Assert.That(SelfTestInput.AllowsFpsCap(new[] { "FFXUnity", "--selftest-pc-menu-bench", "--fps-cap=15" }), Is.False);
            Assert.That(SelfTestInput.AllowsFpsCap(new[] { "FFXUnity", "--selftest-mods=bench", "--fps-cap=15" }), Is.False);
            Assert.That(SelfTestInput.AllowsFpsCap(new[] { "FFXUnity", "--selftest-live-look=bench", "--fps-cap=15" }), Is.False);
            Assert.That(SelfTestInput.AllowsFpsCap(new[] { "FFXUnity", "--selftest-shop=cost", "--fps-cap=15" }), Is.False);
            Assert.That(SelfTestInput.AllowsFpsCap(new[] { "FFXUnity", "--selftest-ops-cameras", "--ops-cost=10", "--fps-cap=15" }), Is.False);
            Assert.That(SelfTestInput.AllowsFpsCap(new[] { "FFXUnity", "--selftest-background", "--fps-cap=15" }), Is.False);
        }

        [Test]
        public void ParseFpsCapAcceptsValidRangeAndRejectsInvalid()
        {
            Assert.That(SelfTestInput.ParseFpsCap("15"), Is.EqualTo(15));
            Assert.That(SelfTestInput.ParseFpsCap("60"), Is.EqualTo(60));
            Assert.That(SelfTestInput.ParseFpsCap("1"), Is.EqualTo(1));
            Assert.That(SelfTestInput.ParseFpsCap("1000"), Is.EqualTo(1000));
            Assert.That(SelfTestInput.ParseFpsCap(null), Is.Null);
            Assert.That(SelfTestInput.ParseFpsCap(""), Is.Null);
            Assert.That(SelfTestInput.ParseFpsCap("0"), Is.Null);
            Assert.That(SelfTestInput.ParseFpsCap("-1"), Is.Null);
            Assert.That(SelfTestInput.ParseFpsCap("1001"), Is.Null);
            Assert.That(SelfTestInput.ParseFpsCap("fast"), Is.Null);
        }

        [Test]
        public void ShouldKeepWaitingStopsWhenClockGoesBackwards()
        {
            Assert.That(SelfTestInput.ShouldKeepWaiting(10.0, 9.9, 0.5), Is.False);
            Assert.That(SelfTestInput.ShouldKeepWaiting(10.0, 10.0, 0.0), Is.False);
            Assert.That(SelfTestInput.ShouldKeepWaiting(10.0, 10.05, 0.05), Is.False);
            Assert.That(SelfTestInput.ShouldKeepWaiting(10.0, 10.04, 0.05), Is.True);
        }

        [Test]
        public void PacedTapSurvivesGameThreadHitchWithoutDroppingPress()
        {
            using var input = new GameInput();
            input.TapUpdates(0xd0, 3);

            // Frame 0 at update 100: tap starts.
            Assert.That(input.StepPacedTap(0xd0, 100, 10.0, focused: true, paused: false), Is.True);
            // Game thread hitches 0.60 s (longer than HoldCapBase + 3*HoldCapPerUpdate = 0.40 s) at the same update:
            // tap MUST remain held so the game still samples it down when the hitch ends.
            Assert.That(input.StepPacedTap(0xd0, 100, 10.60, focused: true, paused: false), Is.True);
            // Once the game resumes and steps 3 updates, the tap releases cleanly.
            Assert.That(input.StepPacedTap(0xd0, 101, 10.65, focused: true, paused: false), Is.True);
            Assert.That(input.StepPacedTap(0xd0, 103, 10.70, focused: true, paused: false), Is.False);
        }

        [Test]
        public void PacedTapReleasesPromptlyWhenGameIsPaused()
        {
            using var input = new GameInput();
            input.TapUpdates(0x30, 3);

            Assert.That(input.StepPacedTap(0x30, 100, 10.0, focused: true, paused: true), Is.True);
            Assert.That(input.StepPacedTap(0x30, 100, 10.20, focused: true, paused: true), Is.True);
            // After HoldCapBase (0.25 s) while paused, release even though update did not move.
            Assert.That(input.StepPacedTap(0x30, 100, 10.26, focused: true, paused: true), Is.False);
        }

        [Test]
        public void PacedTapPreservesReleaseGapAcrossHitchBetweenTwoQueuedPresses()
        {
            using var input = new GameInput();
            input.TapUpdates(0xd0, 2);
            input.TapUpdates(0xd0, 2);

            Assert.That(input.StepPacedTap(0xd0, 50, 1.0, focused: true, paused: false), Is.True);
            Assert.That(input.StepPacedTap(0xd0, 52, 1.05, focused: true, paused: false), Is.False);
            // Hitch 0.25 s (> UpCap = 0.1 s) at update 52: second press MUST NOT start before game sees release.
            Assert.That(input.StepPacedTap(0xd0, 52, 1.30, focused: true, paused: false), Is.False);
            // Once update advances past _upUntil (54), second press starts cleanly.
            Assert.That(input.StepPacedTap(0xd0, 54, 1.35, focused: true, paused: false), Is.True);
        }

        [Test]
        public void ScanTapRetryPacesByUpdatesAndRealTimeAndRetriesWhilePaused()
        {
            var retry = new SelfTestInput.ScanTapRetry();

            // First call in step 2 fires immediately.
            Assert.That(retry.ShouldFire(2, 0xd0, 100, 10.0), Is.True);
            // Fast 60 Hz menu: enough updates (15) but too little real time (0.25 s < 0.35 s) -> wait.
            Assert.That(retry.ShouldFire(2, 0xd0, 115, 10.25), Is.False);
            // Slow 18 Hz box: enough real time (0.40 s) but too few updates (7 < 12) -> wait.
            Assert.That(retry.ShouldFire(2, 0xd0, 107, 10.40), Is.False);
            // Both satisfied -> retry fires.
            Assert.That(retry.ShouldFire(2, 0xd0, 112, 10.40), Is.True);
            // New step fires immediately without waiting.
            Assert.That(retry.ShouldFire(3, 0x1c, 113, 10.42), Is.True);
            // Paused game (update unchanged): retries after PausedRetrySeconds.
            Assert.That(retry.ShouldFire(3, 0x1c, 113, 10.80), Is.False);
            Assert.That(retry.ShouldFire(3, 0x1c, 113, 11.05), Is.True);
        }

        [Test]
        public void CreateHoverEventProducesMousePointerMoveEvent()
        {
            using var evt = SelfTestInput.CreateHoverEvent(new UnityEngine.Vector2(120f, 240f));
            Assert.That(evt, Is.InstanceOf<PointerMoveEvent>());
            Assert.That(evt.pointerType, Is.EqualTo(UnityEngine.UIElements.PointerType.mouse));
            Assert.That(evt.position.x, Is.EqualTo(120f).Within(1e-3f));
            Assert.That(evt.position.y, Is.EqualTo(240f).Within(1e-3f));
        }
    }
}
