// FFXU (lane B61, background-power): what a focused, an unfocused and a minimized window cost, and that the game runs on.
#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Unity.Profiling;
using Unity.Profiling.LowLevel.Unsafe;
using UnityEngine;
using UnityEngine.Rendering;

namespace FFXU.Runtime.SelfTests
{
    /// <summary>
    /// <c>--selftest-background --devsave=7 --language=en --frame-limit=90 [--background=full|save]
    /// [--minimized=pause|run] [--unfocused-fps=N|unlimited] [--background-seconds=S] [--background-sim]</c>
    /// (a windowed run on test-box, without <c>--assume-focus</c> and without
    /// <c>--mute</c>: the run is silent anyway, as every self-check is, but the game's mix is still pulled, so the sound's
    /// pace can be measured). In the field it measures S seconds (30) each of: the window focused; unfocused but visible
    /// (the window's focus lost through GameHost as a window manager's would be, and the window system's word set to
    /// "another window is active", which a box with nobody at it can't give); and minimized. Minimized is the real thing
    /// where the window can be reached (X11 or XWayland): the player asks the window manager to iconify its own window, as
    /// <c>xdotool windowminimize</c> does, and the watch must see it hidden; elsewhere, or when the window manager doesn't
    /// iconify it within 5 s, the window system's word is set to "hidden" (the PASS line says which). Then it restores the
    /// window the same way.
    /// <para>Each phase logs (<c>ffx background:</c>) the process's CPU (utime + stime from <c>/proc/self/stat</c>, % of
    /// one core) and its busiest threads, Unity frames and drawn pictures a second, the main thread's work (its frame
    /// time less the frame limiter's sleep and the wait for present), the render thread's and GPU's time per drawn
    /// picture from the frame-timing counters or <see cref="FrameTimingManager"/> ("n/a" where the player gives none,
    /// as OpenGL gives no GPU time), the game's updates and clock, the game mix pulled a
    /// second (with heard frames and underruns), pause state, and what the game skipped while hidden (lane B69,
    /// <c>ffxu_hidden_state</c>: frames run hidden, particle fills, mesh draws and shadow passes skipped). With Save
    /// power it fails when an unfocused window runs above the configured unfocused limit (default 30, never above the
    /// player's limit), a hidden one above 10 frames or 1.5 pictures a second, when unfocused is ever paused, or when
    /// the first picture after the restore is not the next frame, at the player's pace, within one frame time plus a
    /// frame's work (the focused phase's p99) of it. With <c>--minimized=run</c> (the default), the game's update rate
    /// and clock must hold within 1% minimized (2% unfocused) and the mix within 2% with no underruns, and hidden skips
    /// must run on nearly every minimized update. With <c>--minimized=pause</c> (lane B81), the game's updates stop (at
    /// most 1 in flight) and the mix holds (no underruns, heard position frozen) while minimized, and both release on
    /// restore and resume promptly. With Full speed it only measures the frame pace, and nothing may be skipped.
    /// Wall-clock stamps on each phase line match <c>tools/test-box.sh (not published)</c>'s GPU log.</para>
    /// </summary>
    internal sealed class BackgroundTest : MonoBehaviour
    {
        private const double Settle = 3, StateWait = 5, Tolerance = 0.02, HiddenTolerance = 0.01;
        private double _seconds;
        private bool _sim;
        private readonly List<string> _failures = new();
        private string _restoreNote = "restore not measured";
        private ProfilerRecorder _mainRec, _waitFpsRec, _waitPresentRec, _renderRec, _gpuRec;
        private bool _prevDrawn;
        private readonly List<double> _mainWork = new(4096);
        private readonly FrameTiming[] _timings = new FrameTiming[1];
        private double _renderSum, _gpuSum;
        private int _renderN, _gpuN;
        private bool _sampling;
        private readonly SelfTestProgress _stall = new("Background");
        private string _stage = "boot", _stageWait = "the field with player control";
        private double _stageLimit = 60;
        private int _stageVersion;
        private bool _finished;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (GameSettings.Flag("selftest-background")) new GameObject("Background power check").AddComponent<BackgroundTest>();
        }

        private void Awake()
        {
            DontDestroyOnLoad(gameObject);
            _seconds = Math.Max(5, GameSettings.Int("background-seconds", 30));
            _sim = GameSettings.Flag("background-sim");
            _mainRec = Recorder(ProfilerCategory.Internal, "Main Thread");
            // the frame-timing counters (the anti-aliasing check's); B61's "Render Thread" (Internal) and "GPU Frame
            // Time" pair read 0 in this player
            _renderRec = Recorder(ProfilerCategory.Render, "CPU Render Thread Frame Time");
            _gpuRec = Recorder(ProfilerCategory.Render, "GPU Frame Time");
            _waitFpsRec = Marker("WaitForTargetFPS");
            _waitPresentRec = Marker("Gfx.WaitForPresentOnGfxThread");
        }

        private static ProfilerRecorder Recorder(ProfilerCategory category, string name)
        {
            try { return ProfilerRecorder.StartNew(category, name); }
            catch (ArgumentException) { return default; }
        }

        private static ProfilerRecorder Marker(string name)
        {
            var handles = new List<ProfilerRecorderHandle>();
            ProfilerRecorderHandle.GetAvailable(handles);
            foreach (var h in handles)
            {
                var d = ProfilerRecorderHandle.GetDescription(h);
                if (d.Name != name || d.UnitType != ProfilerMarkerDataUnit.TimeNanoseconds) continue;
                try { return ProfilerRecorder.StartNew(d.Category, d.Name, 1, ProfilerRecorderOptions.Default | ProfilerRecorderOptions.CollectOnlyOnCurrentThread); }
                catch (ArgumentException) { return default; }
            }
            return default;
        }

        private void OnDestroy()
        {
            _mainRec.Dispose(); _waitFpsRec.Dispose(); _waitPresentRec.Dispose(); _renderRec.Dispose(); _gpuRec.Dispose();
        }

        private void Stage(string stage, double limit, string waiting)
        {
            _stage = stage;
            _stageLimit = limit;
            _stageWait = waiting;
            _stageVersion++;
        }

        private IEnumerator Watch()
        {
            while (!_finished)
            {
                double now = Time.realtimeSinceStartupAsDouble;
                if (_stall.Check(now, _stage, _stageVersion, _stageLimit, _stageWait))
                { Finish(false, _stall.Message); yield break; }
                yield return null;
            }
        }

        private void Update()
        {
            bool prevDrawn = _prevDrawn;
            _prevDrawn = OnDemandRendering.willCurrentFrameRender;
            if (!_sampling) return;
            // the previous frame's values: the main thread's whole frame less its sleeps and waits
            double main = Ms(_mainRec), waits = Ms(_waitFpsRec) + Ms(_waitPresentRec);
            if (main > 0) _mainWork.Add(Math.Max(0, main - waits));
            // the render thread's and the GPU's time of the previous frame, when it was drawn (a frame not drawn while
            // minimized has none): per drawn picture, and a second on the phase line; the counters, else
            // FrameTimingManager's latest timing (glcore gives no GPU timer: "n/a")
            if (!prevDrawn) return;
            double render = Ms(_renderRec), gpu = Ms(_gpuRec);
            if (render <= 0 || gpu <= 0)
            {
                FrameTimingManager.CaptureFrameTimings();
                if (FrameTimingManager.GetLatestTimings(1, _timings) > 0)
                {
                    if (render <= 0) render = _timings[0].cpuRenderThreadFrameTime;
                    if (gpu <= 0) gpu = _timings[0].gpuFrameTime;
                }
            }
            if (render > 0) { _renderSum += render; _renderN++; }
            if (gpu > 0) { _gpuSum += gpu; _gpuN++; }
        }

        private static double Ms(ProfilerRecorder r) => r.Valid && r.Count > 0 ? r.LastValue / 1e6 : 0;

        private IEnumerator Start()
        {
            StartCoroutine(Watch());
            Stage("boot", 60, "the field with player control (use --devsave=7)");
            double deadline = Time.realtimeSinceStartupAsDouble + GameSettings.Int("selftest-timeout", 280);
            while (GameHost.Instance is not { Started: true } host || host.View.Current is not { } s || !s.World.PlayerControl)
            {
                if (Time.realtimeSinceStartupAsDouble > deadline) { Finish(false, "no field with the player's control (use --devsave=7)"); yield break; }
                yield return null;
            }
            var gameHost = GameHost.Instance!;
            var power = BackgroundPower.Instance;
            if (power == null) { Finish(false, "BackgroundPower is not running in this run"); yield break; }
            bool save = !BackgroundPower.FullSpeed;
            bool pauseMinimized = BackgroundPower.PauseWhileMinimized;
            int unfocusedFps = BackgroundPower.UnfocusedFps;
            Debug.Log($"ffx background: pid {System.Diagnostics.Process.GetCurrentProcess().Id}; {BackgroundPolicy.Label(!save)}; "
                + $"minimized {(pauseMinimized ? "pause" : "run")}; unfocused limit {BackgroundPolicy.UnfocusedLabel(unfocusedFps)}; "
                + $"player pace {BackgroundPower.Player}; window watch {power.WatchKind ?? "none"}; "
                + $"{SystemInfo.graphicsDeviceName} ({SystemInfo.graphicsDeviceType}); audio {(gameHost.TryGetComponent<GameAudio>(out _) ? "pulled" : "not attached")}");
            yield return new WaitForSecondsRealtime((float)Settle);

            // 1. focused
            BackgroundPower.TestUnityFocus = true;
            yield return WaitState(WindowState.Focused);
            var focused = new Phase("focused");
            yield return Measure(focused, gameHost);

            // 2. unfocused, visible: the focus lost through GameHost's real path; the window system says another window is active
            // pinned for the phase: the box's desktop may move its own focus meanwhile (other players open windows on it)
            gameHost.ForceFocusForTest(false);
            BackgroundPower.TestUnityFocus = false;
            BackgroundPower.TestProbe = WindowProbe.Inactive;
            bool reached = false;
            yield return WaitState(WindowState.Unfocused, ok => reached = ok);
            if (!reached && (save || pauseMinimized)) _failures.Add($"unfocused: the state stayed {BackgroundPower.State}");
            var unfocused = new Phase("unfocused");
            yield return Measure(unfocused, gameHost);

            // 3. minimized: the window manager asked to iconify the window, or the window system's word set to hidden
            BackgroundPower.TestProbe = null;
            string how = "simulated (--background-sim)";
            if (!_sim)
            {
                how = "simulated (no window to minimize)";
                if (power.WatchKind is { } kind && kind.StartsWith("X11", StringComparison.Ordinal) && power.Minimize())
                {
                    reached = false;
                    yield return WaitState(WindowState.Hidden, ok => reached = ok);
                    how = reached ? $"real (the window manager iconified the window; {power.WatchKind})" : "simulated (the window manager did not iconify the window within 5 s)";
                }
            }
            if (BackgroundPower.State != WindowState.Hidden)
            {
                gameHost.ForceFocusForTest(false);
                BackgroundPower.TestUnityFocus = false;
                BackgroundPower.TestProbe = WindowProbe.Hidden;
                reached = false;
                yield return WaitState(WindowState.Hidden, ok => reached = ok);
                if (!reached && (save || pauseMinimized)) _failures.Add($"minimized: the state stayed {BackgroundPower.State}");
            }
            Debug.Log($"ffx background: minimized: {how}");
            var hidden = new Phase("minimized");
            yield return Measure(hidden, gameHost);

            // Snapshot paused counters right before restore so we can verify both game updates and audio resume.
            var beforeRestoreState = gameHost.Game!.State;
            long pausedUpdates = beforeRestoreState.Updates;
            double pausedHeard = beforeRestoreState.AudioHeardFrames;
            long pausedPulled = gameHost.AudioFrames;

            // 4. restore: the window mapped and activated again (or the simulation ended), then the first frames
            Stage("restore", 30, "the window to restore");
            int restoreFrame = Time.frameCount;
            double restoreAt = Time.realtimeSinceStartupAsDouble;
            if (how.StartsWith("real", StringComparison.Ordinal)) power.Restore();
            else { BackgroundPower.TestProbe = null; BackgroundPower.TestUnityFocus = null; gameHost.ForceFocusForTest(true); }
            reached = false;
            yield return WaitState(WindowState.Focused, ok => reached = ok);
            if (!reached)
            {
                Debug.Log("ffx background: the window manager did not give the window back its focus within 5 s; focus set through GameHost");
                BackgroundPower.TestProbe = null;
                gameHost.ForceFocusForTest(true);
                reached = false;
                yield return WaitState(WindowState.Focused, ok => reached = ok);
                if (!reached) _failures.Add($"restore: the state stayed {BackgroundPower.State}");
            }
            BackgroundPower.TestUnityFocus = null;
            BackgroundPower.TestProbe = null;
            // the state changed in this frame's Update (BackgroundPower runs first); the next frame drawn is the first picture back
            double changedAt = BackgroundPower.ChangedAt;
            int changedFrame = BackgroundPower.ChangedFrame;
            var applied = BackgroundPower.Applied;
            long rendered = BackgroundPower.RenderedFrames;
            Stage("restore frames", 10, "the first frame and audio after restore");
            bool pauseReleasedOnChange = !BackgroundPower.GamePausedSent && !gameHost.Game!.IsPaused
                && !AudioPause.Held && !AudioListener.pause;
            if (pauseMinimized && !pauseReleasedOnChange)
                _failures.Add($"restore: pause still held on restore frame (sent={BackgroundPower.GamePausedSent}, game={gameHost.Game.IsPaused}, audio={AudioPause.Held}, listener={AudioListener.pause})");
            bool wantAudioResume = pauseMinimized && focused.Mix > 0;
            double firstAt = -1, updateResumedAt = -1, audioResumedAt = -1;
            int firstFrame = -1, updateResumedFrame = -1, audioResumedFrame = -1;
            double restoreWorkMs = -1, restoreRenderMs = -1, restoreGpuMs = -1;
            while (Time.realtimeSinceStartupAsDouble - changedAt < 2)
            {
                yield return null;
                if (restoreWorkMs < 0 && Time.frameCount == changedFrame + 1)
                {
                    double m = Ms(_mainRec), w = Ms(_waitFpsRec) + Ms(_waitPresentRec);
                    restoreWorkMs = m > 0 ? Math.Max(0, m - w) : 0;
                    restoreRenderMs = Ms(_renderRec);
                    restoreGpuMs = Ms(_gpuRec);
                }
                double t = Time.realtimeSinceStartupAsDouble;
                if (firstFrame < 0 && BackgroundPower.RenderedFrames > rendered) { firstAt = t; firstFrame = Time.frameCount; }
                if (pauseMinimized && updateResumedFrame < 0 && gameHost.Game!.State.Updates > pausedUpdates)
                {
                    updateResumedAt = t;
                    updateResumedFrame = Time.frameCount;
                }
                if (wantAudioResume && audioResumedFrame < 0 && gameHost.AudioFrames > pausedPulled && gameHost.Game!.State.AudioHeardFrames > pausedHeard)
                {
                    audioResumedAt = t;
                    audioResumedFrame = Time.frameCount;
                }
                if (firstFrame >= 0 && (!pauseMinimized || updateResumedFrame >= 0) && (!wantAudioResume || audioResumedFrame >= 0))
                    break;
            }
            var player = BackgroundPower.Player;
            double frameTime = player.TargetFrameRate > 0 ? 1.0 / player.TargetFrameRate : 1.0 / 60;
            double gap = firstAt < 0 ? double.PositiveInfinity : firstAt - changedAt;
            bool paceBack = applied.Equals(player) && Application.targetFrameRate == player.TargetFrameRate
                && QualitySettings.vSyncCount == player.VSyncCount && OnDemandRendering.renderFrameInterval == 1;
            Debug.Log(F("ffx background: restore: asked at frame {0}, back to Focused at frame {1} ({2:F0} ms after asking), first picture at frame {3}, "
                + "{4:F1} ms after the change (a frame at the limit is {5:F1} ms); restore frame main work {9:F2} ms, render {10:F2} ms, GPU {11:F2} ms; pace {6} (player's {7}): {8}",
                restoreFrame, changedFrame, (changedAt - restoreAt) * 1000, firstFrame, gap * 1000, frameTime * 1000, applied, player, paceBack ? "ok" : "WRONG",
                Math.Max(0, restoreWorkMs), Math.Max(0, restoreRenderMs), Math.Max(0, restoreGpuMs)));
            if (pauseMinimized)
            {
                double updateGapMs = updateResumedAt < 0 ? double.PositiveInfinity : (updateResumedAt - changedAt) * 1000;
                double audioGapMs = !wantAudioResume ? 0 : audioResumedAt < 0 ? double.PositiveInfinity : (audioResumedAt - changedAt) * 1000;
                Debug.Log(F("ffx background: restore resume: released on restore frame {0} ({1}); first game update at frame {2} (+{3:F1} ms), audio heard at frame {4} (+{5:F1} ms)",
                    changedFrame, pauseReleasedOnChange ? "ok" : "WRONG", updateResumedFrame, updateGapMs, audioResumedFrame, audioGapMs));
                if (updateResumedFrame < 0 || updateResumedAt - changedAt > 0.25)
                    _failures.Add(F("restore: game updates did not resume promptly ({0:F1} ms)", updateGapMs));
                if (wantAudioResume && (audioResumedFrame < 0 || audioResumedAt - changedAt > 0.25))
                    _failures.Add(F("restore: audio mix did not resume promptly ({0:F1} ms)", audioGapMs));
            }
            if (!paceBack) _failures.Add($"restore: pace {applied}, not the player's {player}");
            // the first picture is the very next frame (none waits for the hidden pace's 1-in-10 draw), within one
            // frame time of the change plus a frame's own work (the focused phase's p99, at least 5 ms: test-box glcore
            // 054638 drew it at 17.2 ms with the limit's 11.1 and a p99 of 12.8, which is not a late restore); a real
            // restore seen within 400 ms of asking (the watch's 100 ms poll plus one 10 Hz frame, twice over)
            if (firstFrame < 0 || firstFrame > changedFrame + 1)
                _failures.Add($"restore: first picture at frame {firstFrame}, not the next frame ({changedFrame + 1})");
            double slack = Math.Max(0.005, focused.MainP99 / 1000);
            if (gap > frameTime + slack)
                _failures.Add(F("restore: first picture {0:F1} ms after the change (allowed {1:F1})",
                    gap * 1000, (frameTime + slack) * 1000));
            if (how.StartsWith("real", StringComparison.Ordinal) && reached && changedAt - restoreAt > 0.4)
                _failures.Add(F("restore: seen {0:F0} ms after asking", (changedAt - restoreAt) * 1000));
            _restoreNote = F("restore seen {0:F0} ms after asking, first picture {1:F1} ms later", (changedAt - restoreAt) * 1000, gap * 1000);

            // 5. focused again, briefly: the pace holds (pinned, as above)
            BackgroundPower.TestUnityFocus = true;
            BackgroundPower.TestProbe = WindowProbe.Active;
            yield return WaitState(WindowState.Focused);
            var after = new Phase("focused again");
            yield return Measure(after, gameHost, Math.Min(_seconds, 10));

            Compare(save, pauseMinimized, unfocusedFps, focused, unfocused, hidden, after);
            Finish(_failures.Count == 0, (save ? "Save power" : "Full speed (measured only)")
                + $"; minimized {(pauseMinimized ? "pause" : "run")} ({how}); unfocused limit {BackgroundPolicy.UnfocusedLabel(unfocusedFps)}; {_restoreNote}"
                + (focused.Mix > 0 ? "; mix pace checked" : "; mix NOT checked (not pulled: --mute)")
                + F("; CPU % of a core focused {0:F1}, minimized {1:F1}; game picture work while minimized: {2}",
                    focused.Cpu, hidden.Cpu, HiddenLine(hidden))
                + (_failures.Count == 0 ? "" : "; " + string.Join("; ", _failures)));
        }

        private IEnumerator WaitState(WindowState want, Action<bool>? done = null)
        {
            Stage($"wait {want}", StateWait + 1, $"the window state {want}");
            double until = Time.realtimeSinceStartupAsDouble + StateWait;
            while (BackgroundPower.State != want && Time.realtimeSinceStartupAsDouble < until) yield return null;
            done?.Invoke(BackgroundPower.State == want);
        }

        private sealed class Phase
        {
            public readonly string Name;
            public double Seconds, Cpu, Fps, Pictures, Updates, GameClock, GameTimeDelta, Mix, Heard, HeardPerSecond, MainMean, MainP95, MainP99, MainPerSecond;
            /// <summary>Render thread and GPU: ms per drawn picture (mean) and ms a second; negative: no timings.</summary>
            public double RenderMean = -1, GpuMean = -1, RenderPerSecond, GpuPerSecond;
            public long Underruns, UpdateCount, EventFrameDelta;
            public int AppliedTargetFps;
            public string Threads = "", Window = "";
            /// <summary>The game's skips over the phase (lane B69) and its flag at the end.</summary>
            public HiddenCounts Skipped;
            public bool HiddenAsked, HiddenFrame, HiddenKnown, PausedAtEnd, AudioPausedAtEnd;
            public Phase(string name) { Name = name; }
        }

        private IEnumerator Measure(Phase p, GameHost host, double seconds = 0)
        {
            for (int attempt = 0; ; attempt++)
            {
                Stage($"{p.Name} attempt {attempt}", Math.Max(30, _seconds * 3 + 30), $"the {p.Name} measurement");
                var want = BackgroundPower.State;
                int changed = BackgroundPower.ChangedFrame;
                yield return MeasureOnce(p, host, seconds);
                if (BackgroundPower.ChangedFrame == changed && BackgroundPower.State == want) yield break;
                Debug.Log($"ffx background: phase {p.Name}: the window's state changed while it was measured (the box's desktop moved the focus); again");
                if (attempt >= 2) { _failures.Add($"{p.Name}: the state kept changing while measured"); yield break; }
                if (BackgroundPower.State != want) yield return WaitState(want);
            }
        }

        private IEnumerator MeasureOnce(Phase p, GameHost host, double seconds)
        {
            if (seconds <= 0) seconds = _seconds;
            yield return new WaitForSecondsRealtime((float)Settle);
            var game = host.Game!;
            var s0 = game.State;
            var h0 = HiddenCounts.Read(game.HiddenState);
            long cpu0 = ProcessTicks();
            var threads0 = ThreadTicks();
            long mix0 = host.AudioFrames, frames0 = Time.frameCount, pictures0 = BackgroundPower.RenderedFrames;
            double t0 = Time.realtimeSinceStartupAsDouble;
            string wall0 = DateTime.Now.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
            _mainWork.Clear(); _renderSum = 0; _gpuSum = 0; _renderN = 0; _gpuN = 0; _sampling = true;
            yield return new WaitForSecondsRealtime((float)seconds);
            _sampling = false;
            double t1 = Time.realtimeSinceStartupAsDouble, dt = t1 - t0;
            var s1 = game.State;
            var h1 = HiddenCounts.Read(game.HiddenState);
            long cpu1 = ProcessTicks();
            var threads1 = ThreadTicks();
            p.Seconds = dt;
            p.Window = wall0 + "-" + DateTime.Now.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
            p.Cpu = 100.0 * (cpu1 - cpu0) / ClockTicks / dt;
            p.Fps = (Time.frameCount - frames0) / dt;
            p.Pictures = (BackgroundPower.RenderedFrames - pictures0) / dt;
            p.UpdateCount = (long)(s1.Updates - s0.Updates);
            p.EventFrameDelta = s1.EventFrame - s0.EventFrame;
            p.Updates = p.UpdateCount / dt;
            p.GameTimeDelta = s1.GameTime - s0.GameTime;
            p.GameClock = p.GameTimeDelta / dt;
            p.Mix = (host.AudioFrames - mix0) / dt;
            p.Heard = s1.AudioHeardFrames - s0.AudioHeardFrames;
            p.HeardPerSecond = p.Heard / dt;
            p.Underruns = s1.AudioUnderruns - s0.AudioUnderruns;
            p.AppliedTargetFps = BackgroundPower.Applied.TargetFrameRate;
            p.PausedAtEnd = game.IsPaused;
            p.AudioPausedAtEnd = AudioPause.Held && AudioListener.pause;
            p.Threads = Busiest(threads0, threads1, dt);
            if (_mainWork.Count > 0)
            {
                double sum = 0; foreach (double v in _mainWork) sum += v;
                _mainWork.Sort();
                p.MainMean = sum / _mainWork.Count;
                p.MainP95 = _mainWork[Math.Min(_mainWork.Count - 1, (int)Math.Ceiling(.95 * _mainWork.Count) - 1)];
                p.MainP99 = _mainWork[Math.Min(_mainWork.Count - 1, (int)Math.Ceiling(.99 * _mainWork.Count) - 1)];
                p.MainPerSecond = sum / dt;
            }
            if (_renderN > 0) { p.RenderMean = _renderSum / _renderN; p.RenderPerSecond = _renderSum / dt; }
            if (_gpuN > 0) { p.GpuMean = _gpuSum / _gpuN; p.GpuPerSecond = _gpuSum / dt; }
            p.HiddenKnown = h0.Known && h1.Known;
            p.Skipped = h1 - h0;
            p.HiddenAsked = h1.Asked;
            p.HiddenFrame = h1.Frame;
            Debug.Log(F("ffx background: phase {0} [{1} wall] {2:F1} s: state {3}, pace {4}; CPU {5:F1}% of a core ({6}); "
                + "{7:F1} frames/s, {8:F2} pictures/s; main thread work {9:F2} ms/s (a frame: mean {10:F2}, p95 {11:F2}, p99 {12:F2} ms), "
                + "render thread {13}, GPU {14}; game {15:F2} updates/s ({16}, event +{17}), clock {18:F4} s/s, paused {19}; "
                + "mix {20:F0} frames/s, heard {21:F0} frames ({22:F0}/s), underruns {23}, audio held {24}; "
                + "game picture work {25}",
                p.Name, p.Window, dt, BackgroundPower.State, BackgroundPower.Applied, p.Cpu, p.Threads, p.Fps, p.Pictures,
                p.MainPerSecond, p.MainMean, p.MainP95, p.MainP99, Timing(p.RenderMean, p.RenderPerSecond), Timing(p.GpuMean, p.GpuPerSecond),
                p.Updates, p.UpdateCount, p.EventFrameDelta, p.GameClock, p.PausedAtEnd ? "yes" : "no", p.Mix, p.Heard, p.HeardPerSecond, p.Underruns,
                p.AudioPausedAtEnd ? "yes" : "no", HiddenLine(p)));
        }

        private static string Timing(double mean, double perSecond) =>
            mean < 0 ? "n/a" : F("{0:F2} ms/s ({1:F2} ms a picture)", perSecond, mean);

        private static string HiddenLine(Phase p) => !p.HiddenKnown ? "n/a (no ffxu_hidden_state)"
            : F("{0} (flag {1}, frame {2}): {3} frames hidden, skipped {4} fills, {5} mesh draws, {6} shadow passes",
                p.Skipped.Frames == 0 ? "runs" : "skipped", p.HiddenAsked ? "on" : "off", p.HiddenFrame ? "hidden" : "shown",
                p.Skipped.Frames, p.Skipped.Fills, p.Skipped.Meshes, p.Skipped.Shadows);

        /// <summary><c>ffxu_hidden_state</c>'s counters (lane B69).</summary>
        internal readonly struct HiddenCounts
        {
            public readonly bool Known, Asked, Frame;
            public readonly long Frames, Fills, Meshes, Shadows;
            public HiddenCounts(bool known, bool asked, bool frame, long frames, long fills, long meshes, long shadows)
            {
                Known = known; Asked = asked; Frame = frame; Frames = frames; Fills = fills; Meshes = meshes; Shadows = shadows;
            }
            public static HiddenCounts operator -(HiddenCounts a, HiddenCounts b) =>
                new(a.Known && b.Known, a.Asked, a.Frame, a.Frames - b.Frames, a.Fills - b.Fills, a.Meshes - b.Meshes, a.Shadows - b.Shadows);

            [Serializable]
            private sealed class Json { public bool asked, frame; public long frames, fills, meshes, shadows; }

            internal static HiddenCounts Read(string json)
            {
                if (string.IsNullOrEmpty(json)) return default;
                try
                {
                    var j = JsonUtility.FromJson<Json>(json);
                    return j == null ? default : new HiddenCounts(true, j.asked, j.frame, j.frames, j.fills, j.meshes, j.shadows);
                }
                catch (ArgumentException) { return default; }
            }
        }

        private void Compare(bool save, bool pauseMinimized, int unfocusedFps, Phase focused, Phase unfocused, Phase hidden, Phase after)
        {
            Debug.Log(F("ffx background: summary CPU % of a core: focused {0:F1}, unfocused {1:F1}, minimized {2:F1}, focused again {3:F1}; "
                + "frames/s {4:F1} / {5:F1} / {6:F1} / {7:F1}; pictures/s {8:F2} / {9:F2} / {10:F2} / {11:F2}",
                focused.Cpu, unfocused.Cpu, hidden.Cpu, after.Cpu, focused.Fps, unfocused.Fps, hidden.Fps, after.Fps,
                focused.Pictures, unfocused.Pictures, hidden.Pictures, after.Pictures));
            // Unfocused (visible) is NEVER paused, even with --minimized=pause.
            if (unfocused.PausedAtEnd || unfocused.AudioPausedAtEnd)
                _failures.Add("unfocused: game or sound was paused while visible");
            Near(unfocused, "game updates/s", unfocused.Updates, focused.Updates, Tolerance);
            Near(unfocused, "game clock", unfocused.GameClock, focused.GameClock, Tolerance);
            if (focused.Mix > 0) Near(unfocused, "mix frames/s", unfocused.Mix, focused.Mix);
            if (unfocused.Underruns > focused.Underruns) _failures.Add($"{unfocused.Name}: {unfocused.Underruns} underruns (focused {focused.Underruns})");

            if (pauseMinimized)
            {
                if (!hidden.PausedAtEnd) _failures.Add("minimized with pause: game was not paused");
                if (!hidden.AudioPausedAtEnd) _failures.Add("minimized with pause: sound hold was not active");
                if (hidden.UpdateCount > 1) _failures.Add($"minimized with pause: {hidden.UpdateCount} game updates ran (allowed at most 1 in flight)");
                if (hidden.EventFrameDelta > 1) _failures.Add($"minimized with pause: event frame moved by {hidden.EventFrameDelta}");
                if (hidden.Underruns > 0) _failures.Add($"minimized with pause: {hidden.Underruns} underruns");
                if (focused.Mix > 0)
                {
                    if (Math.Abs(hidden.Heard) > 480) _failures.Add(F("minimized with pause: heard position moved {0:F0} frames", hidden.Heard));
                    if (hidden.Mix > 100) _failures.Add(F("minimized with pause: mix still pulled {0:F0} frames/s", hidden.Mix));
                }
                if (after.PausedAtEnd || after.AudioPausedAtEnd) _failures.Add("focused again: pause still held after restore");
                Near(after, "game updates/s", after.Updates, focused.Updates, Tolerance);
                Near(after, "game clock", after.GameClock, focused.GameClock, Tolerance);
                if (focused.Mix > 0) Near(after, "mix frames/s", after.Mix, focused.Mix);
                if (after.Underruns > focused.Underruns) _failures.Add($"{after.Name}: {after.Underruns} underruns (focused {focused.Underruns})");
            }
            else
            {
                // minimized, the game's own work is cut too (lane B69): its updates and clock must hold within 1%
                Near(hidden, "game updates/s", hidden.Updates, focused.Updates, HiddenTolerance);
                Near(hidden, "game clock", hidden.GameClock, focused.GameClock, HiddenTolerance);
                if (focused.Mix > 0) Near(hidden, "mix frames/s", hidden.Mix, focused.Mix);
                if (hidden.Underruns > focused.Underruns) _failures.Add($"{hidden.Name}: {hidden.Underruns} underruns (focused {focused.Underruns})");
            }
            if (focused.Mix <= 0) Debug.Log("ffx background: the game's mix isn't pulled in this run (--mute?): its pace is not checked");
            CheckHidden(save, pauseMinimized, focused, unfocused, hidden, after);
            if (!save) return;
            int unfocusedLimit = BackgroundPolicy.Plan(WindowState.Unfocused, true, BackgroundPower.Player, unfocusedCap: unfocusedFps).TargetFrameRate;
            if (unfocusedLimit > 0 && unfocused.AppliedTargetFps != unfocusedLimit)
                _failures.Add(F("unfocused: applied limit {0}, expected {1}", unfocused.AppliedTargetFps, unfocusedLimit));
            if (unfocusedLimit > 0 && unfocused.Fps > unfocusedLimit * 1.1 + 1)
                _failures.Add(F("unfocused: {0:F1} frames/s (limit {1})", unfocused.Fps, unfocusedLimit));
            if (hidden.Fps > BackgroundPolicy.HiddenLoopRate * 1.1 + 1) _failures.Add(F("minimized: {0:F1} frames/s", hidden.Fps));
            if (hidden.Pictures > 1.5) _failures.Add(F("minimized: {0:F2} pictures/s", hidden.Pictures));
            if (after.Fps < Math.Min(focused.Fps * 0.8, focused.Fps - 5)) _failures.Add(F("focused again: {0:F1} frames/s (before {1:F1})", after.Fps, focused.Fps));
        }

        private void Near(Phase p, string what, double value, double reference, double tolerance = Tolerance)
        {
            if (reference <= 0) return;
            if (Math.Abs(value / reference - 1) > tolerance) _failures.Add(F("{0}: {1} {2:F4} against {3:F4} focused", p.Name, what, value, reference));
        }

        /// <summary>Lane B69/B81: the game skips its picture work on the minimized phase's updates (Save power with
        /// Pause off) and on no shown one; with Full speed or Pause on, no hidden-draw frames run; the flag is off
        /// again after the restore.</summary>
        private void CheckHidden(bool save, bool pauseMinimized, Phase focused, Phase unfocused, Phase hidden, Phase after)
        {
            if (!hidden.HiddenKnown) { _failures.Add("the game's hidden state can't be read (ffxu_hidden_state)"); return; }
            foreach (var p in new[] { focused, unfocused, after })
                if (p.Skipped.Frames != 0 || p.Skipped.Meshes != 0 || p.Skipped.Fills != 0 || p.Skipped.Shadows != 0)
                    _failures.Add($"{p.Name}: the game skipped picture work while shown ({HiddenLine(p)})");
            if (after.HiddenAsked || after.HiddenFrame) _failures.Add("focused again: the game's hidden flag is still on");
            if (!save || pauseMinimized)
            {
                if (hidden.Skipped.Frames != 0)
                    _failures.Add($"minimized with {(!save ? "Full speed" : "pause")}: the game ran hidden-draw frames ({HiddenLine(hidden)})");
                return;
            }
            // the frame boundary runs once an update; a few at each end of the phase may fall outside the counters' reads
            if (hidden.Skipped.Frames < hidden.UpdateCount * 0.98 || hidden.Skipped.Frames > hidden.UpdateCount + 2)
                _failures.Add($"minimized: {hidden.Skipped.Frames} frames hidden over {hidden.UpdateCount} updates");
            if (hidden.Skipped.Meshes == 0) _failures.Add("minimized: no mesh draw was skipped");
            if (hidden.Skipped.Shadows == 0) _failures.Add("minimized: no shadow pass was skipped");
        }

        private const double ClockTicks = 100; // USER_HZ on Linux

        /// <summary>utime + stime of this process (clock ticks), or 0 where /proc isn't there.</summary>
        private static long ProcessTicks()
        {
            try { return Ticks(File.ReadAllText("/proc/self/stat")); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return 0; }
        }

        private static long Ticks(string stat)
        {
            // after the command's closing parenthesis: state is field 3, utime 14, stime 15
            int close = stat.LastIndexOf(')');
            var f = stat.Substring(close + 2).Split(' ');
            return long.Parse(f[11], CultureInfo.InvariantCulture) + long.Parse(f[12], CultureInfo.InvariantCulture);
        }

        /// <summary>CPU ticks per thread name (threads of one name summed).</summary>
        private static Dictionary<string, long> ThreadTicks()
        {
            var result = new Dictionary<string, long>(StringComparer.Ordinal);
            try
            {
                foreach (var dir in Directory.GetDirectories("/proc/self/task"))
                {
                    try
                    {
                        string stat = File.ReadAllText(Path.Combine(dir, "stat"));
                        int open = stat.IndexOf('('), close = stat.LastIndexOf(')');
                        string name = stat.Substring(open + 1, close - open - 1);
                        result[name] = (result.TryGetValue(name, out long v) ? v : 0) + Ticks(stat);
                    }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException or FormatException) { }
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            return result;
        }

        private static string Busiest(Dictionary<string, long> a, Dictionary<string, long> b, double dt)
        {
            var rows = new List<(string, double)>();
            foreach (var kv in b)
            {
                long d = kv.Value - (a.TryGetValue(kv.Key, out long v) ? v : 0);
                if (d > 0) rows.Add((kv.Key, 100.0 * d / ClockTicks / dt));
            }
            rows.Sort((x, y) => y.Item2.CompareTo(x.Item2));
            var sb = new StringBuilder();
            for (int i = 0; i < rows.Count && i < 8; i++)
                sb.Append(i == 0 ? "" : ", ").Append(rows[i].Item1).Append(' ').Append(rows[i].Item2.ToString("F1", CultureInfo.InvariantCulture)).Append('%');
            return sb.Length == 0 ? "threads n/a" : sb.ToString();
        }

        private static string F(string format, params object[] args) => string.Format(CultureInfo.InvariantCulture, format, args);

        private void Finish(bool ok, string why)
        {
            _finished = true;
            BackgroundPower.TestUnityFocus = null;
            BackgroundPower.TestProbe = null;
            string line = $"ffx selftest: {(ok ? "PASS" : "FAIL")} (selftest-background: {why})";
            if (ok) Debug.Log(line); else Debug.LogError(line);
            SelfTestExit.Quit(ok ? 0 : 1);
            enabled = false;
        }
    }
}
