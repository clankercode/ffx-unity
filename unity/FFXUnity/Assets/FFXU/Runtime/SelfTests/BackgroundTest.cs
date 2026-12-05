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
    /// [--background-seconds=S] [--background-sim]</c> (a windowed run on test-box, without <c>--assume-focus</c> and without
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
    /// time less the frame limiter's sleep and the wait for present) and the render thread's and GPU's time, the game's
    /// updates and clock, and the game mix pulled a second (with underruns). With Save power it fails when an unfocused
    /// window runs above 30 fps, a hidden one above 10 frames or 1.5 pictures a second, when the game's update rate or
    /// clock or the mix's pace moves by more than 2% from the focused phase, when underruns appear, or when the first
    /// picture after the restore is not the next frame, at the player's pace, within one frame time plus a frame's work
    /// (the focused phase's p99) of it. With Full speed it only measures (the "before"). Wall-clock stamps on each phase
    /// line match <c>tools/test-box.sh (not published)</c>'s GPU log.</para>
    /// </summary>
    internal sealed class BackgroundTest : MonoBehaviour
    {
        private const double Settle = 3, StateWait = 5, Tolerance = 0.02;
        private double _seconds;
        private bool _sim;
        private readonly List<string> _failures = new();
        private string _restoreNote = "restore not measured";
        private ProfilerRecorder _mainRec, _renderRec, _gpuRec, _waitFpsRec, _waitPresentRec;
        private readonly List<double> _mainWork = new(4096);
        private double _renderSum, _gpuSum;
        private bool _sampling;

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
            _renderRec = Recorder(ProfilerCategory.Internal, "Render Thread");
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
            _mainRec.Dispose(); _renderRec.Dispose(); _gpuRec.Dispose(); _waitFpsRec.Dispose(); _waitPresentRec.Dispose();
        }

        private void Update()
        {
            if (!_sampling) return;
            // the previous frame's values: the main thread's whole frame less its sleeps and waits
            double main = Ms(_mainRec), waits = Ms(_waitFpsRec) + Ms(_waitPresentRec);
            if (main > 0) _mainWork.Add(Math.Max(0, main - waits));
            _renderSum += Ms(_renderRec);
            _gpuSum += Ms(_gpuRec);
        }

        private static double Ms(ProfilerRecorder r) => r.Valid && r.Count > 0 ? r.LastValue / 1e6 : 0;

        private IEnumerator Start()
        {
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
            Debug.Log($"ffx background: pid {System.Diagnostics.Process.GetCurrentProcess().Id}; {BackgroundPolicy.Label(!save)}; player pace {BackgroundPower.Player}; window watch {power.WatchKind ?? "none"}; "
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
            if (!reached && save) _failures.Add($"unfocused: the state stayed {BackgroundPower.State}");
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
                if (!reached && save) _failures.Add($"minimized: the state stayed {BackgroundPower.State}");
            }
            Debug.Log($"ffx background: minimized: {how}");
            var hidden = new Phase("minimized");
            yield return Measure(hidden, gameHost);

            // 4. restore: the window mapped and activated again (or the simulation ended), then the first frames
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
            double firstAt = -1; int firstFrame = -1;
            while (Time.realtimeSinceStartupAsDouble - changedAt < 2)
            {
                yield return null;
                if (BackgroundPower.RenderedFrames > rendered) { firstAt = Time.realtimeSinceStartupAsDouble; firstFrame = Time.frameCount; break; }
            }
            var player = BackgroundPower.Player;
            double frameTime = player.TargetFrameRate > 0 ? 1.0 / player.TargetFrameRate : 1.0 / 60;
            double gap = firstAt < 0 ? double.PositiveInfinity : firstAt - changedAt;
            bool paceBack = applied.Equals(player) && Application.targetFrameRate == player.TargetFrameRate
                && QualitySettings.vSyncCount == player.VSyncCount && OnDemandRendering.renderFrameInterval == 1;
            Debug.Log(F("ffx background: restore: asked at frame {0}, back to Focused at frame {1} ({2:F0} ms after asking), first picture at frame {3}, "
                + "{4:F1} ms after the change (a frame at the limit is {5:F1} ms); pace {6} (player's {7}): {8}",
                restoreFrame, changedFrame, (changedAt - restoreAt) * 1000, firstFrame, gap * 1000, frameTime * 1000, applied, player, paceBack ? "ok" : "WRONG"));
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

            Compare(save, focused, unfocused, hidden, after);
            Finish(_failures.Count == 0, (save ? "Save power" : "Full speed (measured only)") + $"; minimized {how}; {_restoreNote}"
                + (focused.Mix > 0 ? "; mix pace checked" : "; mix NOT checked (not pulled: --mute)")
                + (_failures.Count == 0 ? "" : "; " + string.Join("; ", _failures)));
        }

        private IEnumerator WaitState(WindowState want, Action<bool>? done = null)
        {
            double until = Time.realtimeSinceStartupAsDouble + StateWait;
            while (BackgroundPower.State != want && Time.realtimeSinceStartupAsDouble < until) yield return null;
            done?.Invoke(BackgroundPower.State == want);
        }

        private sealed class Phase
        {
            public readonly string Name;
            public double Seconds, Cpu, Fps, Pictures, Updates, GameClock, Mix, MainMean, MainP95, MainP99, MainPerSecond, Render, Gpu;
            public long Underruns;
            public string Threads = "", Window = "";
            public Phase(string name) { Name = name; }
        }

        private IEnumerator Measure(Phase p, GameHost host, double seconds = 0)
        {
            for (int attempt = 0; ; attempt++)
            {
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
            long cpu0 = ProcessTicks();
            var threads0 = ThreadTicks();
            long mix0 = host.AudioFrames, frames0 = Time.frameCount, pictures0 = BackgroundPower.RenderedFrames;
            double t0 = Time.realtimeSinceStartupAsDouble;
            string wall0 = DateTime.Now.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
            _mainWork.Clear(); _renderSum = 0; _gpuSum = 0; _sampling = true;
            yield return new WaitForSecondsRealtime((float)seconds);
            _sampling = false;
            double t1 = Time.realtimeSinceStartupAsDouble, dt = t1 - t0;
            var s1 = game.State;
            long cpu1 = ProcessTicks();
            var threads1 = ThreadTicks();
            p.Seconds = dt;
            p.Window = wall0 + "-" + DateTime.Now.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
            p.Cpu = 100.0 * (cpu1 - cpu0) / ClockTicks / dt;
            p.Fps = (Time.frameCount - frames0) / dt;
            p.Pictures = (BackgroundPower.RenderedFrames - pictures0) / dt;
            p.Updates = (s1.Updates - s0.Updates) / dt;
            p.GameClock = (s1.GameTime - s0.GameTime) / dt;
            p.Mix = (host.AudioFrames - mix0) / dt;
            p.Underruns = s1.AudioUnderruns - s0.AudioUnderruns;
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
            p.Render = _renderSum / dt;
            p.Gpu = _gpuSum / dt;
            Debug.Log(F("ffx background: phase {0} [{1} wall] {2:F1} s: state {3}, pace {4}; CPU {5:F1}% of a core ({6}); "
                + "{7:F1} frames/s, {8:F2} pictures/s; main thread work {9:F2} ms/s (a frame: mean {10:F2}, p95 {11:F2}, p99 {12:F2} ms), "
                + "render thread {13:F2} ms/s, GPU {14:F2} ms/s; game {15:F2} updates/s, clock {16:F4} s/s; mix {17:F0} frames/s, underruns {18}",
                p.Name, p.Window, dt, BackgroundPower.State, BackgroundPower.Applied, p.Cpu, p.Threads, p.Fps, p.Pictures,
                p.MainPerSecond, p.MainMean, p.MainP95, p.MainP99, p.Render, p.Gpu, p.Updates, p.GameClock, p.Mix, p.Underruns));
        }

        private void Compare(bool save, Phase focused, Phase unfocused, Phase hidden, Phase after)
        {
            Debug.Log(F("ffx background: summary CPU % of a core: focused {0:F1}, unfocused {1:F1}, minimized {2:F1}, focused again {3:F1}; "
                + "frames/s {4:F1} / {5:F1} / {6:F1} / {7:F1}; pictures/s {8:F2} / {9:F2} / {10:F2} / {11:F2}",
                focused.Cpu, unfocused.Cpu, hidden.Cpu, after.Cpu, focused.Fps, unfocused.Fps, hidden.Fps, after.Fps,
                focused.Pictures, unfocused.Pictures, hidden.Pictures, after.Pictures));
            foreach (var p in new[] { unfocused, hidden })
            {
                Near(p, "game updates/s", p.Updates, focused.Updates);
                Near(p, "game clock", p.GameClock, focused.GameClock);
                if (focused.Mix > 0) Near(p, "mix frames/s", p.Mix, focused.Mix);
                if (p.Underruns > focused.Underruns) _failures.Add($"{p.Name}: {p.Underruns} underruns (focused {focused.Underruns})");
            }
            if (focused.Mix <= 0) Debug.Log("ffx background: the game's mix isn't pulled in this run (--mute?): its pace is not checked");
            if (!save) return;
            if (unfocused.Fps > BackgroundPolicy.UnfocusedCap * 1.1 + 1) _failures.Add(F("unfocused: {0:F1} frames/s", unfocused.Fps));
            if (hidden.Fps > BackgroundPolicy.HiddenLoopRate * 1.1 + 1) _failures.Add(F("minimized: {0:F1} frames/s", hidden.Fps));
            if (hidden.Pictures > 1.5) _failures.Add(F("minimized: {0:F2} pictures/s", hidden.Pictures));
            if (after.Fps < Math.Min(focused.Fps * 0.8, focused.Fps - 5)) _failures.Add(F("focused again: {0:F1} frames/s (before {1:F1})", after.Fps, focused.Fps));
        }

        private void Near(Phase p, string what, double value, double reference)
        {
            if (reference <= 0) return;
            if (Math.Abs(value / reference - 1) > Tolerance) _failures.Add(F("{0}: {1} {2:F3} against {3:F3} focused", p.Name, what, value, reference));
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
            for (int i = 0; i < rows.Count && i < 6; i++)
                sb.Append(i == 0 ? "" : ", ").Append(rows[i].Item1).Append(' ').Append(rows[i].Item2.ToString("F1", CultureInfo.InvariantCulture)).Append('%');
            return sb.Length == 0 ? "threads n/a" : sb.ToString();
        }

        private static string F(string format, params object[] args) => string.Format(CultureInfo.InvariantCulture, format, args);

        private void Finish(bool ok, string why)
        {
            BackgroundPower.TestUnityFocus = null;
            BackgroundPower.TestProbe = null;
            string line = $"ffx selftest: {(ok ? "PASS" : "FAIL")} (selftest-background: {why})";
            if (ok) Debug.Log(line); else Debug.LogError(line);
            Application.Quit(ok ? 0 : 1);
            enabled = false;
        }
    }
}
