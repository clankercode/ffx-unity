// Ported from gd-ffx (https://github.com/yutamago/gd-ffx, commit dc64581), godot/src/BenchTest.cs.
// Copyright (c) the gd-ffx contributors. Licensed under MIT OR Apache-2.0
// (see THIRD-PARTY-NOTICES.md). Changes for Unity: player lifecycle, profiler counters and JSON.
#nullable enable
using System;
using System.IO;
using System.Collections.Generic;
using System.Globalization;
using System.Diagnostics;
using UnityEngine.LowLevel;
using UnityEngine.PlayerLoop;
using Debug = UnityEngine.Debug;
using Unity.Profiling.LowLevel.Unsafe;
using FFXU.Interop;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.InputSystem;

namespace FFXU.Runtime
{
    [DefaultExecutionOrder(1000)]
    internal sealed class BenchTest : MonoBehaviour
    {
        private const double SettleSeconds = 4, WindowSeconds = 10;
        private string _scene = "", _level = "";
        private double _start, _ready = -1, _window = -1, _previous;
        private bool _battleRequested, _walking, _done;
        private FfxGame? _game;
        private BenchSamples? _samples;
        private int _gc0, _gc1, _gc2, _mainCount, _drawCount, _gpuCount;
        private double _mainSum, _drawSum, _gpuSum;
        private ProfilerRecorder _main, _draws, _gpu;
        private double _loadStart;
        private PlayerLoopSystem _originalLoop;
        private bool _loopInstalled;
        private readonly List<LoopTiming> _loopTimings = new();
        private sealed class LoopTiming
        {
            internal string Name = "";
            internal long Start, Ticks;
            internal int Samples;
        }
        private static readonly HashSet<Type> LoopTypes = new()
        {
            typeof(Update.ScriptRunBehaviourUpdate), typeof(PreLateUpdate.ScriptRunBehaviourLateUpdate),
            typeof(PreLateUpdate.UIElementsUpdatePanels), typeof(PostLateUpdate.FinishFrameRendering),
            typeof(PostLateUpdate.PresentAfterDraw), typeof(PostLateUpdate.UpdateAllRenderers),
            typeof(PostLateUpdate.UpdateAllSkinnedMeshes), typeof(PostLateUpdate.UpdateAudio),
        };

        private PlayerLoopSystem InstrumentLoop(PlayerLoopSystem root)
        {
            if (root.subSystemList is not { } systems) return root;
            var result = new List<PlayerLoopSystem>(systems.Length);
            foreach (var raw in systems)
            {
                var system = InstrumentLoop(raw);
                if (!LoopTypes.Contains(system.type)) { result.Add(system); continue; }
                var timing = new LoopTiming { Name = $"{system.type.DeclaringType?.Name}/{system.type.Name}" };
                _loopTimings.Add(timing);
                result.Add(new PlayerLoopSystem { type = typeof(BenchTest), updateDelegate = () => timing.Start = Stopwatch.GetTimestamp() });
                result.Add(system);
                result.Add(new PlayerLoopSystem { type = typeof(BenchTest), updateDelegate = () =>
                {
                    if (_window < 0 || _done) return;
                    timing.Ticks += Stopwatch.GetTimestamp() - timing.Start;
                    timing.Samples++;
                } });
            }
            root.subSystemList = result.ToArray();
            return root;
        }
        private readonly List<Timing> _timings = new();
        private static readonly HashSet<string> TimingNames = new(StringComparer.Ordinal)
        {
            "GC.Collect", "Gfx.WaitForPresentOnGfxThread",
        };

        private sealed class Timing
        {
            internal string Name = "";
            internal ProfilerRecorder Recorder;
            internal double Sum;
            internal int Samples;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (GameSettings.Arg("bench") is not { } scene) return;
            if (scene is not ("besaid" or "besaid-walk" or "luca" or "battle"))
            { Debug.LogError($"ffx bench: unknown scene '{scene}'"); Application.Quit(2); return; }
            var runner = new GameObject("Benchmark runner").AddComponent<BenchTest>();
            runner._scene = scene;
            // Scene Awake has bound the host, but its Start has not run yet.
            if (GameHost.Instance is not { } host || !host.Start(null, scene == "luca" ? 22 : 7))
                runner.Fail(GameHost.Instance?.Error ?? "game host not available");
        }

        private void Start()
        {
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = -1;
            _start = Time.realtimeSinceStartupAsDouble;
            _samples = new BenchSamples();
            _main = Recorder(ProfilerCategory.Internal, "Main Thread");
            _draws = Recorder(ProfilerCategory.Render, "Draw Calls Count");
            _gpu = Recorder(ProfilerCategory.Render, "GPU Frame Time");
            _originalLoop = PlayerLoop.GetCurrentPlayerLoop();
            PlayerLoop.SetPlayerLoop(InstrumentLoop(_originalLoop));
            _loopInstalled = true;
            var handles = new List<ProfilerRecorderHandle>();
            ProfilerRecorderHandle.GetAvailable(handles);
            foreach (var handle in handles)
            {
                var desc = ProfilerRecorderHandle.GetDescription(handle);
                if (desc.UnitType != ProfilerMarkerDataUnit.TimeNanoseconds || !TimingNames.Contains(desc.Name)) continue;
                var options = ProfilerRecorderOptions.Default | ProfilerRecorderOptions.CollectOnlyOnCurrentThread;
                var recorder = ProfilerRecorder.StartNew(desc.Category, desc.Name, 1, options);
                if (recorder.Valid) _timings.Add(new Timing { Name = desc.Name, Recorder = recorder });
            }
            Debug.Log($"ffx bench: {_scene}, {SystemInfo.graphicsDeviceName} ({SystemInfo.graphicsDeviceType})");
        }

        private static ProfilerRecorder Recorder(ProfilerCategory category, string name)
        {
            try { return ProfilerRecorder.StartNew(category, name); }
            catch (ArgumentException) { return default; }
        }

        private void LateUpdate()
        {
            if (_done) return;
            double now = Time.realtimeSinceStartupAsDouble;
            var host = GameHost.Instance;
            if (host == null || host.Error.Length != 0) { Fail(host?.Error ?? "game host lost"); return; }
            if (_window < 0 && now - _start > 100) { Fail($"scene did not become ready: {host.View.Current?.World.Level}"); return; }
            if (host.Game is not { } game || host.View.Current is not { } state || StateView3D.Instance is not { } world) return;
            bool battle = _scene == "battle";
            bool fieldReady = state.World.Map == (_scene == "luca" ? 267 : 70);
            if (battle && !_battleRequested && fieldReady && state.World.PlayerControl)
            {
                _battleRequested = game.RequestBattle(3, 0, 0);
                if (!_battleRequested) Fail(game.LastError);
                return;
            }
            if (_window < 0)
            {
                bool ready = world.MapLevel == state.World.Level && world.ModelsPending == 0 && world.Posed.Models > 0
                    && (battle ? _battleRequested && state.World.Battle && world.MapLevel.StartsWith("/btlmap/", StringComparison.Ordinal)
                               : fieldReady && !state.World.Battle && (_scene == "luca" || state.World.PlayerControl));
                if (!ready || state.World.Level != _level)
                {
                    _ready = ready ? now : -1;
                    _level = ready ? state.World.Level : "";
                    return;
                }
                if (now - _ready < SettleSeconds) return;
                // The UI applies a saved frame limit once the game starts (after this runner's Start): uncap again.
                QualitySettings.vSyncCount = 0;
                Application.targetFrameRate = -1;
                _loadStart = LoadAverage();
                _window = _previous = Time.realtimeSinceStartupAsDouble;
                _gc0 = GC.CollectionCount(0); _gc1 = GC.CollectionCount(1); _gc2 = GC.CollectionCount(2);
                if (_scene == "besaid-walk")
                {
                    host.Capture(this, true);
                    _game = game;
                    Walk(true);
                }
                return;
            }
            if (!_samples!.Add((float)(now - _previous))) { Fail("sample buffer filled before the window ended"); return; }
            _previous = now;
            Read(_main, ref _mainSum, ref _mainCount);
            Read(_draws, ref _drawSum, ref _drawCount);
            Read(_gpu, ref _gpuSum, ref _gpuCount);
            foreach (var timing in _timings)
            {
                Read(timing.Recorder, ref timing.Sum, ref timing.Samples);
                if (timing.Recorder.Valid) timing.Recorder.Reset();
            }
            if (now - _window >= WindowSeconds) Finish(now - _window);
        }

        private static void Read(ProfilerRecorder recorder, ref double sum, ref int n)
        {
            if (!recorder.Valid || recorder.Count == 0 || recorder.LastValue <= 0) return;
            sum += recorder.LastValue;
            n++;
        }

        private static double LoadAverage()
        {
            if (Application.platform != RuntimePlatform.LinuxPlayer) return -1;
            try
            {
                using var stream = File.OpenText("/proc/loadavg");
                var fields = stream.ReadLine()?.Split(' ');
                if (fields is { Length: > 0 } && double.TryParse(fields[0], NumberStyles.Float,
                    CultureInfo.InvariantCulture, out var load)) return load;
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            return -1;
        }

        private void Walk(bool on)
        {
            _game?.ScanInput(ScanCode.Of(Key.DownArrow)!.Value, on);
            _game?.ScanInput(ScanCode.Of(Key.LeftArrow)!.Value, on);
            _walking = on;
            if (!on) GameHost.Instance?.Capture(this, false);
        }

        private void Finish(double seconds)
        {
            if (_walking) Walk(false);
            if (QualitySettings.vSyncCount != 0 || Application.targetFrameRate > 0)
            { Fail($"frame rate capped during the window (vSync {QualitySettings.vSyncCount}, target {Application.targetFrameRate})"); return; }
            var report = _samples!.Report;
            report.scene = _scene; report.level = _level; report.seconds = seconds;
            report.gpu = SystemInfo.graphicsDeviceName; report.graphics_api = SystemInfo.graphicsDeviceType.ToString();
            report.width = Screen.width; report.height = Screen.height;
            report.logical_cpus = Environment.ProcessorCount;
            report.load_1m_start = _loadStart;
            report.load_1m_end = LoadAverage();
            var costs = new List<BenchCost>();
            foreach (var timing in _timings)
                if (timing.Samples > 0) costs.Add(new BenchCost { marker = timing.Name,
                    ms_per_frame = timing.Sum / report.frames * 1e-6, sampled_frames = timing.Samples });
            foreach (var timing in _loopTimings)
                if (timing.Samples > 0) costs.Add(new BenchCost { marker = timing.Name,
                    ms_per_frame = (double)timing.Ticks / Stopwatch.Frequency * 1000 / report.frames,
                    sampled_frames = timing.Samples });
            costs.Sort((a, b) => b.ms_per_frame.CompareTo(a.ms_per_frame));
            report.main_thread_costs = costs.ToArray();
            report.gc_gen0 = GC.CollectionCount(0) - _gc0;
            report.gc_gen1 = GC.CollectionCount(1) - _gc1;
            report.gc_gen2 = GC.CollectionCount(2) - _gc2;
            if (_mainCount > 0) report.main_thread_ms = _mainSum / _mainCount * 1e-6;
            if (_gpuCount > 0) report.gpu_ms = _gpuSum / _gpuCount * 1e-6;
            if (_drawCount > 0) report.draw_calls = _drawSum / _drawCount;
            try
            {
                string path = Path.GetFullPath(GameSettings.Arg("bench-json") ?? Path.Combine(Paths.Data, $"bench-{_scene}.json"));
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllText(path, JsonUtility.ToJson(report, true) + Environment.NewLine);
                _done = true;
                Debug.Log($"ffx bench: PASS ({report.fps:F1} fps, p99 {report.p99_ms:F2} ms)");
                Application.Quit(0);
            }
            catch (Exception e) { Fail(e.Message); }
        }

        private void Fail(string detail)
        {
            _done = true;
            if (_walking) Walk(false);
            Debug.LogError($"ffx bench: FAIL ({detail})");
            Application.Quit(1);
        }

        private void OnDestroy()
        {
            if (_walking) Walk(false);
            if (_loopInstalled) PlayerLoop.SetPlayerLoop(_originalLoop);
            _main.Dispose(); _draws.Dispose(); _gpu.Dispose();
            foreach (var timing in _timings) timing.Recorder.Dispose();
        }
    }
}
