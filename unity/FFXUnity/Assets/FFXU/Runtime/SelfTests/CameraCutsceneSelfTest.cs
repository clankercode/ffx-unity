// FFXU (lane B221, fp-cutscene-lag): what a scene costs in each camera mode: the game's camera against FFXU's own.
#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using FFXU.Runtime.Cameras;
using FFXU.Runtime.Effects;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.Rendering;

namespace FFXU.Runtime
{
    /// <summary>
    /// <c>--selftest-camera-cutscene</c> (lane B221): plays the scene of the save a run starts with (<c>--loadpack=</c> or
    /// <c>--devsave=N</c>) and times it once per camera mode, the modes taking turns: one window of
    /// <c>--camera-cutscene-window</c> seconds (2) each, in the order of <c>--camera-cutscene-modes</c>
    /// (<c>game,first</c>), until <c>--camera-cutscene-seconds</c> seconds (40) are measured or the game hands the
    /// control back. In turn, every mode sees the whole scene, so what the scene itself changes (the shot, who is on
    /// screen) costs each of them the same.
    /// <list type="bullet">
    /// <item>Confirm is tapped while the game has the control (the talking) every <c>--camera-cutscene-tap</c> seconds
    /// (0.45; a long scene goes faster at 0.2), unless <c>--camera-cutscene-no-tap</c>;
    /// <c>--camera-cutscene-walk=MS</c> walks into the scene once the load's hold ends: up, right, down and left in
    /// turn, each for MS milliseconds, until the game takes the control. When the control comes back between two
    /// parts of the scene the walk starts again (four walks at most).</item>
    /// <item><c>--camera-cutscene-lock</c> keeps the camera lock on (Tab) from the start: the own cameras stay through
    /// the scene, as the owner had it (build 119, guad06). Without it they give way to the game's camera as soon as the
    /// game takes the control, and the windows say so.</item>
    /// <item>Each window logs the game's updates a second, Unity's main-thread work minus its waits (mean, p95, p99),
    /// the render thread's and the GPU's time, the time between frames, the game's own main thread (<c>--host-cost</c>
    /// for it) and BenchProbe's spans; one line per mode sums them up. A frame counts for the camera drawn in it.</item>
    /// <item><c>--camera-cutscene-pause=S</c> holds the game paused for S seconds (<c>--camera-cutscene-pause-at=T</c>
    /// seconds into the scene, 10), the bug report's hold: the windows before and after it show what a pause changes.</item>
    /// <item>The rule (lane B221): the scene's frames (the game has the control) in an own camera cost the Game
    /// camera's main-thread work within <c>--camera-cutscene-limit-ms</c> (1.0); the run's last line says PASS or
    /// FAIL. The frames in which the player walks are not the rule's: they are summed apart.</item>
    /// </list>
    /// </summary>
    internal sealed class CameraCutsceneSelfTest : MonoBehaviour
    {
        private const int Confirm = 0x1c;

        /// <summary>The arrows' scan codes, the walk's order: up, right, down, left.</summary>
        private static readonly int[] Directions = { 0xc8, 0xcd, 0xd0, 0xcb };
        private static readonly string[] DirectionNames = { "up", "right", "down", "left" };
        private const int MaxWalks = 8;

        /// <summary>One drawn camera's frames, and one asked mode's windows.</summary>
        private sealed class Sum
        {
            /// <summary>Every frame's main-thread work minus its waits.</summary>
            internal readonly List<double> Work = new(4096);
            /// <summary>The frames in which the game had the control (the scene): the rule's frames.</summary>
            internal readonly List<double> SceneWork = new(4096);
            internal readonly List<double> Render = new(4096), Gpu = new(4096), Gap = new(4096), UpdateMs = new(512), UpdatesPerSecond = new(64);
            internal int Windows, Frames, NoControl;
            internal long Updates, Ticks;
            internal double Seconds, GameSeconds;
        }

        private readonly List<CameraMode> _modes = new();
        private readonly Dictionary<CameraMode, Sum> _sums = new();
        private readonly FrameTiming[] _timings = new FrameTiming[1];
        private readonly SelfTestProgress _stall = new("CameraCutscene");
        private string _stage = "camera-cutscene start", _stageWait = "the camera-cutscene setup";
        private double _stageLimit = SelfTestProgress.BootStallSeconds;
        private int _stageVersion;
        private bool _finished, _lock, _tap = true, _probes;
        private float _window = 2f, _settle = .5f, _seconds = 40f, _walkMs, _pauseSeconds, _pauseAt = 10f, _controlWait = 30f, _tapEvery = .45f;
        private double _limitMs = 1.0, _sceneBegan = -1;
        private int _fps = 60, _windows, _walks;
        private double _lastTap;
        private readonly StringBuilder _file = new();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (!GameSettings.Flag("selftest-camera-cutscene") || GameHost.Instance == null) return;
            var go = new GameObject("Camera cutscene check");
            DontDestroyOnLoad(go);
            go.AddComponent<CameraCutsceneSelfTest>().ReadArgs();
        }

        private void ReadArgs()
        {
            foreach (var name in (GameSettings.Arg("camera-cutscene-modes") ?? "game,first").Split(','))
            {
                if (CameraMath.ParseMode(name) is { } mode && !_modes.Contains(mode)) _modes.Add(mode);
                else Debug.LogWarning($"ffx camera-cutscene: unknown camera mode '{name}'");
            }
            if (_modes.Count == 0) _modes.Add(CameraMode.Game);
            _window = Mathf.Max(.2f, GameSettings.Float("camera-cutscene-window", _window));
            _settle = Mathf.Max(0f, GameSettings.Float("camera-cutscene-settle", _settle));
            _seconds = Mathf.Max(_window, GameSettings.Float("camera-cutscene-seconds", _seconds));
            _limitMs = Math.Max(0, GameSettings.Float("camera-cutscene-limit-ms", (float)_limitMs));
            _walkMs = Mathf.Max(0, GameSettings.Float("camera-cutscene-walk", 0));
            _controlWait = Mathf.Max(1f, GameSettings.Float("camera-cutscene-control-wait", _controlWait));
            _pauseSeconds = Mathf.Max(0, GameSettings.Float("camera-cutscene-pause", 0));
            _pauseAt = Mathf.Max(0, GameSettings.Float("camera-cutscene-pause-at", _pauseAt));
            _fps = GameSettings.Int("camera-cutscene-fps", _fps);
            _tapEvery = Mathf.Max(.05f, GameSettings.Float("camera-cutscene-tap", _tapEvery));
            _lock = GameSettings.Flag("camera-cutscene-lock");
            _tap = !GameSettings.Flag("camera-cutscene-no-tap");
            _probes = !GameSettings.Flag("camera-cutscene-no-probes");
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
                if (_stall.Check(Time.realtimeSinceStartupAsDouble, _stage, _stageVersion, _stageLimit, _stageWait))
                {
                    Finish(false, _stall.Message);
                    yield break;
                }
                yield return null;
            }
        }

        private void Update()
        {
            if (_finished || GameHost.Instance is not { Started: true } host) return;
            enabled = false;
            StartCoroutine(Run(host));
        }

        private static bool MapSettled(GameHost host) =>
            host.View.Current is { } s && !s.World.MapChange && !s.World.SceneLoading && !s.World.MapLoading
            && s.World.Level.Length > 0 && !s.World.Level.Contains("/titl/")
            && StateView3D.Instance is { } world && world.MapLevel == s.World.Level && world.ModelsPending == 0;

        private static bool HasControl(GameHost host) =>
            GameHost.Instance is { View: { Current: { World: { PlayerControl: true } } } };

        private IEnumerator Run(GameHost host)
        {
            StartCoroutine(Watch());
            foreach (var overlay in FindObjectsByType<StateOverlay>(FindObjectsSortMode.None)) overlay.enabled = false;
            foreach (var overlay in FindObjectsByType<FpsOverlay>(FindObjectsSortMode.None)) overlay.enabled = false;
            var modes = CameraModes.Instance;
            if (modes == null) { Finish(false, "the scene has no CameraModes"); yield break; }
            Directory.CreateDirectory(Paths.Data);
            double deadline = Time.realtimeSinceStartupAsDouble + GameSettings.Int("selftest-timeout", 420);

            Stage("the save's room", SelfTestProgress.BootStallSeconds, "the save's room to load");
            while (!MapSettled(host))
            {
                if (Time.realtimeSinceStartupAsDouble > deadline) { Finish(false, "the save's room never settled"); yield break; }
                yield return null;
            }
            yield return Wait(1.0);
            var s0 = host.View.Current!;
            Log($"ffx camera-cutscene: {s0.World.Level} (map {s0.World.Map:x}, story {s0.World.Story}, event {s0.World.Event}), control {s0.World.PlayerControl}, speed {GameSettings.Arg("speed") ?? "setting"}: modes {string.Join(",", _modes)}, lock {(_lock ? "on" : "off")}, windows of {_window:0.##} s");

            // the camera lock from the start, before the game takes the control: the leader followed is kept through the scene
            CameraModes.CameraLocked = _lock;
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = _fps > 0 ? _fps : -1;
            _sceneBegan = Time.realtimeSinceStartupAsDouble;

            if (_walkMs > 0)
            {
                // a load's hold (the game keeps the control while the room comes up) ends first
                Stage("waiting for the control", _controlWait + 10, "the control after the load");
                double until = Time.realtimeSinceStartupAsDouble + _controlWait;
                while (!HasControl(host) && Time.realtimeSinceStartupAsDouble < until) yield return null;
                var s1 = host.View.Current;
                Log($"ffx camera-cutscene: {(HasControl(host) ? "the control" : "no control")} {Time.realtimeSinceStartupAsDouble - _sceneBegan:F1} s in (event {s1?.World.Event} frame {s1?.World.EventFrame}); walking up to {_walkMs:0} ms a direction");
                yield return Walk(host);
            }

            Stage("the scene", _seconds + 60, "the scene's windows");
            BenchProbe.Reset();
            BenchProbe.On = _probes;
            _sceneBegan = Time.realtimeSinceStartupAsDouble;
            bool paused = _pauseSeconds <= 0;
            int index = 0;
            while (Time.realtimeSinceStartupAsDouble - _sceneBegan < _seconds)
            {
                var mode = _modes[index++ % _modes.Count];
                // entering an own mode waits for the scene to be clear for half a second (CameraMath.Settled)
                if (CameraModes.Asked != mode)
                {
                    modes.Ask(mode);
                    double until = Time.realtimeSinceStartupAsDouble + 2.5;
                    while (modes.Drawn != mode && Time.realtimeSinceStartupAsDouble < until) { Tap(host); yield return null; }
                }
                yield return Measure(host, mode, _settle, false);
                if (!paused && Time.realtimeSinceStartupAsDouble - _sceneBegan >= _pauseAt)
                {
                    paused = true;
                    yield return Hold(host, _pauseSeconds);
                }
                yield return Measure(host, mode, _window, true);
                if (!StillInScene(host))
                {
                    // the scene ended (or a save that starts in the field met nothing): walk into the next part
                    if (_walkMs <= 0 || _walks >= MaxWalks) break;
                    yield return Walk(host);
                    if (!StillInScene(host)) break;
                    Stage("the scene", _seconds + 60, "the scene's windows");
                }
                if (Time.realtimeSinceStartupAsDouble > deadline) { Finish(false, "timed out in the scene"); yield break; }
            }
            BenchProbe.On = false;
            modes.Ask(CameraMode.Game);
            Summarize();
        }

        private Sum SumOf(CameraMode mode)
        {
            if (!_sums.TryGetValue(mode, out var sum)) _sums[mode] = sum = new Sum();
            return sum;
        }

        /// <summary>Walks into the scene: up, right, down and left in turn, each for <c>--camera-cutscene-walk</c>
        /// milliseconds with Confirm tapped, until the game takes the control.</summary>
        private IEnumerator Walk(GameHost host)
        {
            var game = host.Game!;
            _walks++;
            Stage("walking", Directions.Length * _walkMs / 1000 + 10, "the walk into the scene");
            double began = Time.realtimeSinceStartupAsDouble;
            for (int d = 0; d < Directions.Length; d++)
            {
                game.ScanInput(Directions[d], true);
                double until = Time.realtimeSinceStartupAsDouble + _walkMs / 1000;
                bool took = false;
                while (Time.realtimeSinceStartupAsDouble < until)
                {
                    if (!HasControl(host)) { took = true; break; }
                    Tap(host);
                    yield return null;
                }
                game.ScanInput(Directions[d], false);
                if (!took) continue;
                yield return Wait(.5);
                var s = host.View.Current;
                Log($"ffx camera-cutscene: walk {_walks}: {Time.realtimeSinceStartupAsDouble - began:F1} s, {DirectionNames[d]} took the game the control (event {s?.World.Event} frame {s?.World.EventFrame}, drawn {CameraModes.Instance?.Drawn}, asked {CameraModes.Asked})");
                yield break;
            }
            var last = host.View.Current;
            Log($"ffx camera-cutscene: walk {_walks}: {Time.realtimeSinceStartupAsDouble - began:F1} s, four directions, still in control (event {last?.World.Event} frame {last?.World.EventFrame})");
        }

        /// <summary>The scene still runs: until the game has had the control once nothing ends the run (a save that starts in
        /// the field); after it, the control back for good (two and a half seconds) does.</summary>
        private bool StillInScene(GameHost host)
        {
            if (GameHost.Instance is not { View: { Current: { } s } }) return false;
            if (!s.World.PlayerControl) { _sawScene = true; _controlBack = -1; return true; }
            if (!_sawScene) return true;
            if (_controlBack < 0) _controlBack = Time.realtimeSinceStartupAsDouble;
            return Time.realtimeSinceStartupAsDouble - _controlBack < 2.5;
        }
        private double _controlBack = -1;
        private bool _sawScene;

        private static IEnumerator Wait(double seconds)
        {
            for (double t = Time.realtimeSinceStartupAsDouble; Time.realtimeSinceStartupAsDouble - t < seconds;) yield return null;
        }

        private void Tap(GameHost host)
        {
            if (!_tap) return;
            double every = _tapEvery;
            double now = Time.realtimeSinceStartupAsDouble;
            if (now - _lastTap < every) return;
            _lastTap = now;
            host.TapUpdates(Confirm, 2);
        }

        /// <summary>The bug report's hold: the game parked at its frame boundary for <paramref name="seconds"/>.</summary>
        private IEnumerator Hold(GameHost host, float seconds)
        {
            var modes = CameraModes.Instance;
            string before = $"asked {CameraModes.Asked}, drawn {modes?.Drawn} ({modes?.Suspended})";
            host.HoldPause(this, true);
            Log($"ffx camera-cutscene: hold for {seconds:0.#} s at {Time.realtimeSinceStartupAsDouble - _sceneBegan:F1} s into the scene ({before}; the bug report's hold)");
            yield return Wait(seconds);
            host.HoldPause(this, false);
            yield return Wait(.5);
            Log($"ffx camera-cutscene: released at {Time.realtimeSinceStartupAsDouble - _sceneBegan:F1} s (drawn {modes?.Drawn}, asked {CameraModes.Asked}, suspended '{modes?.Suspended}')");
        }

        /// <summary>Times <paramref name="seconds"/> of frames with <paramref name="mode"/> asked; <paramref name="count"/>
        /// adds them to the sums, each frame to the camera drawn in it.</summary>
        private IEnumerator Measure(GameHost host, CameraMode mode, float seconds, bool count)
        {
            var game = host.Game!;
            using var recMain = ProfilerRecorder.StartNew(ProfilerCategory.Internal, "Main Thread");
            using var recPresent = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Gfx.WaitForPresentOnGfxThread");
            using var recFps = ProfilerRecorder.StartNew(ProfilerCategory.Internal, "WaitForTargetFPS");
            using var recRender = ProfilerRecorder.StartNew(ProfilerCategory.Render, "CPU Render Thread Frame Time");
            using var recGpu = ProfilerRecorder.StartNew(ProfilerCategory.Render, "GPU Frame Time");
            var work = new List<double>(512);
            var sceneWork = new List<double>(512);
            var render = new List<double>(512);
            var gpu = new List<double>(512);
            var gap = new List<double>(512);
            var endOfFrame = new WaitForEndOfFrame();
            game.HostCost(); // the window starts here
            game.Timing();
            long updates0 = host.View.Current?.Update ?? 0;
            double ticks0 = LastTicks(game), gameTime0 = host.View.Current?.GameTime ?? 0;
            ulong bypassed0 = game.FxCullBypassed;
            int frames = 0, noControl = 0, fxDraws = 0, fxUpdate = 0, shown = 0, running = 0;
            double poseMs = 0;
            var drawnNames = new Dictionary<string, int>();
            string why = "";
            double started = Time.realtimeSinceStartupAsDouble;
            if (count) BenchProbe.ClearSamples();
            while (Time.realtimeSinceStartupAsDouble - started < seconds)
            {
                Tap(host);
                yield return endOfFrame;
                BenchProbe.EndFrame();
                if (GameHost.Instance is not { View: { Current: { } s } }) continue;
                frames++;
                bool control = s.World.PlayerControl;
                if (!control) noControl++;
                var drawnNow = CameraModes.Instance?.Drawn ?? CameraMode.Game;
                string drawnName = CameraMath.Names[(int)drawnNow];
                drawnNames[drawnName] = drawnNames.TryGetValue(drawnName, out int times) ? times + 1 : 1;
                Sum? sum = count ? SumOf(drawnNow) : null;
                if (sum != null)
                {
                    sum.Frames++;
                    if (!control) { sum.NoControl++; _sawScene = true; }
                }
                fxDraws = Math.Max(fxDraws, EffectsRuntime.Instance?.Draw?.Capture?.Draws.Count ?? 0);
                fxUpdate = (int)Math.Max(fxUpdate, EffectsRuntime.Instance?.Draw?.Capture?.Update ?? 0L);
                running = Math.Max(running, s.Effects.Running.Count);
                why = CameraModes.Instance?.Suspended ?? "";
                poseMs = StateView3D.Instance?.PoseMs ?? 0;
                shown = 0;
                foreach (var f in host.View.Actors()) if (f.Shown) shown++;
                double presentMs = Ms(recPresent), fpsWaitMs = Ms(recFps);
                double mainMs = Ms(recMain);
                if (mainMs > 0)
                {
                    double w = Math.Max(0, mainMs - presentMs - fpsWaitMs);
                    work.Add(w);
                    if (!control) sceneWork.Add(w);
                    if (sum != null)
                    {
                        sum.Work.Add(w);
                        if (!control) sum.SceneWork.Add(w);
                    }
                }
                double renderMs = Ms(recRender), gpuMs = Ms(recGpu);
                if (renderMs <= 0 || gpuMs <= 0)
                {
                    FrameTimingManager.CaptureFrameTimings();
                    if (FrameTimingManager.GetLatestTimings(1, _timings) > 0)
                    {
                        if (renderMs <= 0 && _timings[0].cpuRenderThreadFrameTime > 0) renderMs = _timings[0].cpuRenderThreadFrameTime;
                        if (gpuMs <= 0 && _timings[0].gpuFrameTime > 0) gpuMs = _timings[0].gpuFrameTime;
                    }
                }
                if (renderMs > 0) render.Add(renderMs);
                if (gpuMs > 0) gpu.Add(gpuMs);
                double gapMs = Time.unscaledDeltaTime * 1000.0;
                gap.Add(gapMs);
                if (sum != null)
                {
                    if (renderMs > 0) sum.Render.Add(renderMs);
                    if (gpuMs > 0) sum.Gpu.Add(gpuMs);
                    sum.Gap.Add(gapMs);
                }
            }
            double elapsed = Time.realtimeSinceStartupAsDouble - started;
            string hostLine = game.HostCost($"{CameraMath.Names[(int)mode]}-{_windows}");
            string timing = game.Timing();
            long updates = Math.Max(0, (host.View.Current?.Update ?? 0) - updates0);
            double ticks = Math.Max(0, LastTicks(game) - ticks0);
            double gameSeconds = Math.Max(0, (host.View.Current?.GameTime ?? 0) - gameTime0);
            var probes = new List<BenchCost>();
            if (_probes)
            {
                BenchProbe.Report(probes, Math.Max(frames, 1));
                probes.Sort((a, b) => b.ms_per_frame.CompareTo(a.ms_per_frame));
            }
            double hostUpdateMs = HostCostTest.Field(timing, "update_ms") ?? -1;
            if (count && frames > 0)
            {
                // the window's game time and the game's own update cost: the asked mode's (the camera does not change them)
                var asked = SumOf(mode);
                asked.Updates += updates; asked.Ticks += (long)ticks; asked.Seconds += elapsed; asked.GameSeconds += gameSeconds; asked.Windows++;
                if (hostUpdateMs >= 0) asked.UpdateMs.Add(hostUpdateMs);
                if (updates > 0) asked.UpdatesPerSecond.Add(updates / elapsed);
            }
            var (wMean, wP95, wP99, wMax) = Stats(work);
            var (sMean, sP95, sP99, _) = Stats(sceneWork);
            var (rMean, rP95, rP99, _) = Stats(render);
            var (gMean, gP95, gP99, _) = Stats(gpu);
            var (dMean, dP95, dP99, _) = Stats(gap);
            var probeText = new StringBuilder();
            if (_probes)
                for (int i = 0; i < probes.Count && i < 10; i++)
                {
                    if (probes[i].ms_per_frame < .01) break;
                    probeText.Append(i == 0 ? " | probes: " : ", ").Append(probes[i].marker.Substring(6)).Append(' ').Append(F(probes[i].ms_per_frame));
                }
            string at = $"{Time.realtimeSinceStartupAsDouble - _sceneBegan:F1}";
            var drawnText = new StringBuilder();
            foreach (var pair in drawnNames) drawnText.Append(drawnText.Length > 0 ? "/" : "").Append(pair.Key);
            Log(string.Format(CultureInfo.InvariantCulture,
                "ffx camera-cutscene: {0} {1} asked {2} drawn {3}{4} at {5} s, control {6}, event frame {7}: {8}f {9:F1} fps, game {10:F1} upd/s {11:F1} ticks/s ({12:F2}x) | " +
                "work {13}/{14}/{15}/max {16:F1} ms render {17}/{18}/{19} gpu {20}/{21}/{22} gap {23}/{24}/{25} | " +
                "shown {26} fx draws {27} update {28} running {29} bypassed +{30} pose {31:F2} | scene {32}f work {33}/{34}/{35}{36}{37}",
                count ? "window" : "settle", _windows, CameraMath.Names[(int)mode], drawnText,
                why.Length > 0 ? $" ({why})" : "", at, noControl * 100 / Math.Max(frames, 1),
                (long)(host.View.Current?.World.EventFrame ?? 0), frames, frames / Math.Max(elapsed, 1e-3),
                updates / Math.Max(elapsed, 1e-3), ticks / Math.Max(elapsed, 1e-3), gameSeconds / Math.Max(elapsed, 1e-3),
                F(wMean), F(wP95), F(wP99), wMax, F(rMean), F(rP95), F(rP99), F(gMean), F(gP95), F(gP99), F(dMean), F(dP95), F(dP99),
                shown, fxDraws, fxUpdate, running, game.FxCullBypassed - bypassed0, poseMs,
                sceneWork.Count, F(sMean), F(sP95), F(sP99), probeText,
                hostLine.Length > 0 ? " | host: " + hostLine : ""));
            if (count) _windows++;
        }

        private static double Ms(ProfilerRecorder r) => r.Valid && r.LastValue > 0 ? r.LastValue * 1e-6 : 0.0;

        private static double LastTicks(Interop.FfxGame game)
        {
            var t = game.State.SnapshotTicks;
            return t is { Length: > 0 } ? t[t.Length - 1] : 0;
        }

        private static string F(double v) => v.ToString("0.00", CultureInfo.InvariantCulture);

        private static (double Mean, double P95, double P99, double Max) Stats(List<double> xs)
        {
            if (xs.Count == 0) return (0, 0, 0, 0);
            xs.Sort();
            double sum = 0;
            foreach (var x in xs) sum += x;
            return (sum / xs.Count, xs[Math.Min(xs.Count - 1, (int)(xs.Count * .95))], xs[Math.Min(xs.Count - 1, (int)(xs.Count * .99))], xs[xs.Count - 1]);
        }

        private void Summarize()
        {
            Sum? game = null;
            if (_sums.TryGetValue(CameraMode.Game, out var g) && g.SceneWork.Count > 0) game = g;
            var summary = new StringBuilder();
            bool pass = game != null;
            foreach (var pair in _sums)
            {
                var sum = pair.Value;
                if (sum.Windows == 0 && sum.Frames == 0) continue;
                var (wMean, wP95, wP99, _) = Stats(new List<double>(sum.Work));
                var (sMean, sP95, sP99, sMax) = Stats(new List<double>(sum.SceneWork));
                var (rMean, _, _, _) = Stats(new List<double>(sum.Render));
                var (gMean, gP95, _, _) = Stats(new List<double>(sum.Gpu));
                var (dMean, dP95, dP99, _) = Stats(new List<double>(sum.Gap));
                var (uMean, _, _, uMax) = Stats(new List<double>(sum.UpdateMs));
                var (upsMean, _, _, _) = Stats(new List<double>(sum.UpdatesPerSecond));
                string line = string.Format(CultureInfo.InvariantCulture,
                    "mode {0}: {1} frames ({2} in the scene), the game {3:F1} upd/s, its update {4:F2} ms (max {5:F1}) | " +
                    "scene work {6}/{7}/{8}/max {9:F1} ms render {10:F2} gpu {11:F2}/{12:F2} gap {13:F2}/{14:F2}/{15:F2} | all frames work {16:F2}/{17:F2}/{18:F2}",
                    CameraMath.Names[(int)pair.Key], sum.Frames, sum.SceneWork.Count, upsMean, uMean, uMax,
                    F(sMean), F(sP95), F(sP99), sMax, rMean, gMean, F(gP95), F(dMean), F(dP95), F(dP99), F(wMean), F(wP95), F(wP99));
                Log($"ffx camera-cutscene: {line}");
                summary.Append(line).Append(" | ");
            }
            // the rule: every own mode asked is held to it, also one that gave way the whole scene (then it drew nothing of its own)
            foreach (var askedMode in _modes)
            {
                if (askedMode == CameraMode.Game) continue;
                string name = CameraMath.Names[(int)askedMode];
                _sums.TryGetValue(askedMode, out var own);
                int ownFrames = own?.SceneWork.Count ?? 0;
                if (game == null || ownFrames < 30)
                {
                    pass = false;
                    Log($"ffx camera-cutscene: rule: {name} drew {ownFrames} scene frames of its own against the Game camera's {(game?.SceneWork.Count ?? 0)}: not checked (a scene needs 30 frames in both)");
                    continue;
                }
                double gameMean = Mean(game.SceneWork), ownMean = Mean(own!.SceneWork);
                double delta = ownMean - gameMean;
                bool ok = Math.Abs(delta) <= _limitMs;
                pass &= ok;
                Log(string.Format(CultureInfo.InvariantCulture,
                    "ffx camera-cutscene: rule: the scene in {0} ({1} frames) costs {2:F2} ms of main-thread work a frame against the Game camera's {3:F2} ms ({4} frames): {5:+0.00;-0.00} ms (limit {6:F2}) {7}",
                    name, ownFrames, ownMean, gameMean, game.SceneWork.Count, delta, _limitMs, ok ? "within" : "OVER"));
            }
            if (game == null) Log("ffx camera-cutscene: rule: the Game camera drew no scene frame: not checked");
            File.WriteAllText(Path.Combine(Paths.Data, "camera-cutscene.txt"), _file.ToString());
            Finish(pass, summary.ToString());
        }

        private static double Mean(List<double> xs)
        {
            if (xs.Count == 0) return 0;
            double sum = 0;
            foreach (var x in xs) sum += x;
            return sum / xs.Count;
        }

        private void Log(string line)
        {
            Debug.Log(line);
            _file.Append(line).Append('\n');
        }

        private void Finish(bool pass, string why)
        {
            _finished = true;
            BenchProbe.On = false;
            Debug.Log($"ffx selftest: {(pass ? "PASS" : "FAIL")} (camera-cutscene: {why})");
            Application.Quit(pass ? 0 : 1);
        }
    }
}
