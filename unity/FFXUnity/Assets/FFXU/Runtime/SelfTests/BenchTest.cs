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
using FFXU.Api;
using FFXU.Interop;
using FFXU.Runtime.UI.Battle;
using FFXU.Runtime.Allocation;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.InputSystem;

namespace FFXU.Runtime
{
    /// <summary>
    /// <c>--bench=SCENE</c>: settles 4 s in a ready scene, then records 10 s VSync-off and uncapped and writes JSON.
    /// Scenes: besaid, besaid-walk, luca, battle (save 7's 3,0,0), and (lane B71) field (the field of
    /// <c>--devsave=N</c>, as it stands; <c>--bench-map=M</c> to wait for one map) and summon (<c>--devsave=N
    /// --battle=F,G,N [--party=HEX]</c>, or <c>--loadpack=SAVE</c> for the devsave; <c>--bench-aeon=NAME</c> picks the aeon
    /// and <c>--bench-clip=DIR</c> records a 60 fps clip from its intro, lane B271: the window starts when the first aeon arrives; save 12, 34,0,0 and
    /// 01000405ff020306 give Yuna, Tidus and Wakka). Lane B71 adds the work, not the gap: the main thread's player
    /// loop less its frame-limit and present waits, the render thread and the GPU, each as mean and percentiles.
    /// Lane B76: <c>--battle=F,G,N</c> picks the battle scene's fight, and <c>--bench-auto-battle</c> lets the game's
    /// auto-battle fight it (effects in the window).
    /// </summary>
    [DefaultExecutionOrder(1000)]
    internal sealed class BenchTest : MonoBehaviour
    {
        private const double SettleSeconds = 4;
        private double _windowSeconds = 10;
        private string _scene = "", _level = "";
        private readonly SelfTestProgress _stall = new("Bench");
        private double _start, _ready = -1, _window = -1, _previous, _noControlSince = -1, _battleAskedAt = -1;
        private bool _battleRequested, _walking, _done, _explicitDevsave;
        private int _benchMap = -1, _warpMap = -1, _warpEntrance;
        private bool _warpRequested, _wantThird, _thirdAsked;
        private double _warpReadySince = -1;
        private float _thirdYaw, _thirdZoom = 2.2f;
        private FfxGame? _game;
        private BenchSamples? _samples;
        private int _gc0, _gc1, _gc2, _mainCount, _drawCount, _gpuCount;
        private double _mainSum, _drawSum, _gpuSum;
        private ProfilerRecorder _main, _draws, _gpu, _render, _presentWait;
        private double _loadStart;
        private PlayerLoopSystem _originalLoop;
        private bool _loopInstalled;
        private readonly List<LoopTiming> _loopTimings = new();
        // lane B71: the frame's work on the main thread: from the end of the wait for the last present (Unity's
        // frame-limit sleep and present wait are in TimeUpdate.WaitForLastPresentationAndUpdateTime) to the loop's end
        private long _workStart = -1;
        private readonly BenchSeries _work = new(BenchSamples.Capacity), _workLessPresent = new(BenchSamples.Capacity),
            _presentWaits = new(BenchSamples.Capacity), _renderMs = new(BenchSamples.Capacity), _gpuMs = new(BenchSamples.Capacity),
            _unityMain = new(BenchSamples.Capacity);
        private long _allocStart;
        private readonly BenchSeries _workUpdate = new(BenchSamples.Capacity), _workBetween = new(BenchSamples.Capacity);
        private long _decodedSeen = -1;
        private double _fxDraws, _fxVertices, _fxIndices;
        private int _fxFrames;
        // the slowest frames' work and what in them took the time (kept small: a fixed list, filled after the frame)
        private const int SlowKept = 8;
        private readonly List<(double Ms, string What)> _slowest = new();
        // the summon scene's driver
        private const int Confirm = 0x1c, Up = 0xc8, Down = 0xd0;
        private int _summonStep;
        private double _nextTap;
        private uint _tapAt;
        private string _menuSeen = "";
        // lane B271: --bench-aeon=NAME picks that aeon in the Summon list (default the first); --bench-clip=DIR records a
        // 60 fps clip (FrameClip) from the aeon's arrival, or from the first drawn model --bench-clip-model=M (Anima: m125)
        private static readonly string? BenchAeon = GameSettings.Arg("bench-aeon");
        private static readonly string? ClipDir = GameSettings.Arg("bench-clip");
        private static readonly string? ClipModel = GameSettings.Arg("bench-clip-model");
        private static readonly int ClipMagic = GameSettings.Int("bench-clip-magic", -1);
        private static readonly bool FullSummons = GameSettings.Flag("bench-full-summons");
        private UI.Battle.Overdrive.FrameClip? _clip;
        private bool _clipStarted, _aeonChosen, _summonOpened;

        private sealed class LoopTiming
        {
            internal string Name = "";
            internal long Start, Ticks;
            internal int Samples;
            internal BenchSeries? Series;
        }
        private static readonly HashSet<Type> LoopTypes = new()
        {
            typeof(Update.ScriptRunBehaviourUpdate), typeof(PreLateUpdate.ScriptRunBehaviourLateUpdate),
            typeof(PreLateUpdate.UIElementsUpdatePanels), typeof(PostLateUpdate.FinishFrameRendering),
            typeof(PostLateUpdate.PresentAfterDraw), typeof(PostLateUpdate.UpdateAllRenderers),
            typeof(PostLateUpdate.UpdateAllSkinnedMeshes), typeof(PostLateUpdate.UpdateAudio),
            // lane B71: the rest of a frame that can cost, and the wait itself (to see what it hides)
            typeof(TimeUpdate.WaitForLastPresentationAndUpdateTime), typeof(EarlyUpdate.UpdateInputManager),
            typeof(PreUpdate.NewInputUpdate), typeof(FixedUpdate.PhysicsFixedUpdate), typeof(FixedUpdate.ScriptRunBehaviourFixedUpdate),
            typeof(PreLateUpdate.DirectorUpdateAnimationBegin), typeof(PreLateUpdate.DirectorUpdateAnimationEnd),
            typeof(Update.ScriptRunDelayedDynamicFrameRate), typeof(PostLateUpdate.UpdateCustomRenderTextures),
            typeof(PostLateUpdate.PlayerUpdateCanvases), typeof(PostLateUpdate.PlayerEmitCanvasGeometry),
            typeof(PostLateUpdate.UpdateVideo), typeof(PostLateUpdate.ParticleSystemEndUpdateAll),
            typeof(PreLateUpdate.ParticleSystemBeginUpdateAll), typeof(PostLateUpdate.UpdateResolution),
            typeof(PostLateUpdate.UpdateRectTransform),
        };

        private PlayerLoopSystem InstrumentLoop(PlayerLoopSystem root, bool top)
        {
            if (root.subSystemList is not { } systems) return root;
            var result = new List<PlayerLoopSystem>(systems.Length + 2);
            foreach (var raw in systems)
            {
                var system = InstrumentLoop(raw, false);
                bool wait = system.type == typeof(TimeUpdate.WaitForLastPresentationAndUpdateTime);
                if (LoopTypes.Contains(system.type))
                {
                    var timing = new LoopTiming { Name = $"{system.type.DeclaringType?.Name}/{system.type.Name}",
                        Series = new BenchSeries(BenchSamples.Capacity) };
                    _loopTimings.Add(timing);
                    result.Add(new PlayerLoopSystem { type = typeof(BenchTest), updateDelegate = () => timing.Start = Stopwatch.GetTimestamp() });
                    result.Add(system);
                    result.Add(new PlayerLoopSystem { type = typeof(BenchTest), updateDelegate = () =>
                    {
                        long end = Stopwatch.GetTimestamp();
                        if (wait) _workStart = end;
                        if (_window < 0 || _done) return;
                        timing.Ticks += end - timing.Start;
                        timing.Samples++;
                        timing.Series!.Add((end - timing.Start) * 1000.0 / Stopwatch.Frequency);
                    } });
                }
                else result.Add(system);
                // the frame's work ends after the last phase of the loop (PostLateUpdate)
                if (top && system.type == typeof(PostLateUpdate))
                    result.Add(new PlayerLoopSystem { type = typeof(BenchTest), updateDelegate = EndOfFrame });
            }
            root.subSystemList = result.ToArray();
            return root;
        }

        private void EndOfFrame()
        {
            if (_workStart < 0 || _window < 0 || _done) return;
            double ms = (Stopwatch.GetTimestamp() - _workStart) * 1000.0 / Stopwatch.Frequency;
            _work.Add(ms);
            // the present wait on the main thread (ProfilerRecorder.LastValue lags by a frame or two, so single-frame
            // present stalls remain in max and slowest_frames while mean/p95/p99 reflect steady-state work)
            double wait = _presentWait.Valid && _presentWait.Count > 0 ? Math.Max(0, _presentWait.LastValue * 1e-6) : 0;
            _presentWaits.Add(wait);
            double work = Math.Max(0, ms - wait);
            _workLessPresent.Add(work);
            _workStart = -1;
            long decoded = GameHost.Instance?.View.Decoded ?? -1;
            bool update = decoded != _decodedSeen;
            _decodedSeen = decoded;
            (update ? _workUpdate : _workBetween).Add(work);
            if (_slowest.Count < SlowKept || work > _slowest[_slowest.Count - 1].Ms) NoteSlow(work, update);
            BenchProbe.EndFrame(update);
            // lane B76: the effects capture's size, so runs of one scene can be compared
            if (Effects.EffectsRuntime.Instance?.Draw is { } fx)
            {
                _fxDraws += fx.Capture.Draws.Count; _fxVertices += fx.Capture.VertexCount; _fxIndices += fx.Capture.IndexCount;
                _fxFrames++;
            }
        }

        /// <summary>Keeps the slowest frames with the loop systems and probes over 0.25 ms in them (rare: allocates).</summary>
        private void NoteSlow(double work, bool update)
        {
            var what = new System.Text.StringBuilder();
            what.Append(work.ToString("F2", CultureInfo.InvariantCulture)).Append(" ms").Append(update ? " (update)" : "").Append(':');
            foreach (var t in _loopTimings)
                if (t.Series is { Count: > 0 } series && series.Last >= 0.25)
                    what.Append(' ').Append(t.Name).Append(' ').Append(series.Last.ToString("F2", CultureInfo.InvariantCulture));
            BenchProbe.Describe(what, 0.25);
            _slowest.Add((work, what.ToString()));
            _slowest.Sort((a, b) => b.Ms.CompareTo(a.Ms));
            if (_slowest.Count > SlowKept) _slowest.RemoveAt(SlowKept);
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

        internal static int ResolveDevSave(string scene, int explicitDevsave) => scene switch
        {
            "luca" => 22,
            "field" or "summon" => explicitDevsave,
            "battle" => explicitDevsave > 0 ? explicitDevsave : 7,
            _ => 7,
        };

        internal static int ResolveWantMap(string scene, bool explicitDevsave, int benchMap) => scene switch
        {
            "luca" => 267,
            "field" or "summon" => benchMap,
            "battle" when explicitDevsave => benchMap,
            _ => 70,
        };

        /// <summary>
        /// True when a requested battle scene has finished loading and posing its models. Does not require a
        /// <c>/btlmap/</c> path: field-map boss battles such as Sinspawn Echuilles (<c>9,1,0</c> on <c>/map/slik/slik11/</c>)
        /// fight on <c>/map/</c> levels while <c>World.Battle</c> is true.
        /// </summary>
        internal static bool IsBattleSceneReady(
            bool battleRequested, bool inBattle, bool mapChange, bool mapLoading, bool sceneLoading, bool loadHolding,
            string worldMapLevel, string stateLevel, int modelsPending, int posedModels) =>
            battleRequested && inBattle && !mapChange && !mapLoading && !sceneLoading && !loadHolding
            && !string.IsNullOrEmpty(stateLevel)
            && string.Equals(worldMapLevel, stateLevel, StringComparison.Ordinal)
            && modelsPending == 0 && posedModels > 0;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (GameSettings.Arg("bench") is not { } scene) return;
            if (scene is not ("besaid" or "besaid-walk" or "luca" or "battle" or "field" or "summon"))
            { Debug.LogError($"ffx bench: unknown scene '{scene}'"); SelfTestExit.Quit(2); return; }
            var runner = new GameObject("Benchmark runner").AddComponent<BenchTest>();
            runner._scene = scene;
            int explicitDevsave = GameSettings.Int("devsave", 0);
            runner._explicitDevsave = explicitDevsave > 0;
            int devsave = ResolveDevSave(scene, explicitDevsave);
            // lane B271: field and summon may start from --loadpack=SAVE instead (an owner save's own party and aeons)
            bool pack = scene is "field" or "summon" && GameSettings.Arg("loadpack") != null;
            if (pack) devsave = 0;
            else if (devsave <= 0) { runner.Fail($"--bench={scene} needs --devsave=N or --loadpack=SAVE"); return; }
            if (scene == "summon" && GameSettings.Arg("battle") == null) { runner.Fail("--bench=summon needs --battle=F,G,N"); return; }
            // Scene Awake has bound the host, but its Start has not run yet.
            if (GameHost.Instance is not { } host || !host.Start(null, devsave))
                runner.Fail(GameHost.Instance?.Error ?? "game host not available");
        }

        private void Start()
        {
            if (_done) return;
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = -1;
            _start = Time.realtimeSinceStartupAsDouble;
            _samples = new BenchSamples();
            _benchMap = GameSettings.Int("bench-map", -1);
            if (GameSettings.Arg("bench-warp") is { Length: > 0 } warpArg)
            {
                var wp = warpArg.Split(',');
                if (wp.Length >= 1 && int.TryParse(wp[0], out int wm))
                {
                    _warpMap = wm;
                    _warpEntrance = wp.Length >= 2 && int.TryParse(wp[1], out int we) ? we : 0;
                    _benchMap = wm;
                }
            }
            if (GameSettings.Arg("bench-third") is { Length: > 0 } thirdArg)
            {
                var tp = thirdArg.Split(',');
                _wantThird = true;
                if (tp.Length >= 1 && float.TryParse(tp[0], NumberStyles.Float, CultureInfo.InvariantCulture, out float ty)) _thirdYaw = ty;
                if (tp.Length >= 2 && float.TryParse(tp[1], NumberStyles.Float, CultureInfo.InvariantCulture, out float tz) && tz > 0) _thirdZoom = tz;
            }
            if (double.TryParse(GameSettings.Arg("bench-seconds"), NumberStyles.Float, CultureInfo.InvariantCulture, out double s) && s > 0)
                _windowSeconds = Math.Min(s, 60);
            _main = Recorder(ProfilerCategory.Internal, "Main Thread");
            _draws = Recorder(ProfilerCategory.Render, "Draw Calls Count");
            _gpu = Recorder(ProfilerCategory.Render, "GPU Frame Time");
            _render = Recorder(ProfilerCategory.Render, "CPU Render Thread Frame Time");
            _presentWait = Recorder(ProfilerCategory.Render, "Gfx.WaitForPresentOnGfxThread");
            _originalLoop = PlayerLoop.GetCurrentPlayerLoop();
            PlayerLoop.SetPlayerLoop(InstrumentLoop(_originalLoop, true));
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
            // `frame timing stats`: the setting in ProjectSettings (off), which a bench log shows a run was taken with.
            // It gates nothing here: with it off, FrameTimingManager still gives these same counters' numbers, never
            // a second source (B239's probe), so no measure falls back to it.
            Debug.Log($"ffx bench: {_scene}, {SystemInfo.graphicsDeviceName} ({SystemInfo.graphicsDeviceType}), " +
                $"recorders main {_main.Valid}, render {_render.Valid}, gpu {_gpu.Valid}, present wait {_presentWait.Valid}, " +
                $"frame timing stats {FrameTimingManager.IsFeatureEnabled()}");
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
            if (_window < 0 && now - _start > (_scene == "summon" ? GameSettings.Float("bench-summon-wait", 200f) : 100)) { Fail($"scene did not become ready: {host.View.Current?.World.Level}"); return; }
            if (host.Game is not { } game || host.View.Current is not { } state || StateView3D.Instance is not { } world) return;
            if (_stall.Check(now, _scene, state.Update, 30, "the benchmark scene to keep updating"))
            { Fail(_stall.Message); return; }
            bool battle = _scene is "battle" or "summon";
            if (battle && AutoBattle && state.World.Battle && (_scene != "summon" || _window >= 0)) Fight(host, state, now);
            if (ClipDir != null && !_clipStarted && state.World.Battle && ClipWanted(state)) StartClip(state);
            int wantMap = ResolveWantMap(_scene, _explicitDevsave, _benchMap);
            if (_warpMap >= 0 && !_warpRequested && !state.World.Battle && state.World.PlayerControl && !state.World.MapChange
                && !game.IsPaused && !world.LoadHolding && world.MapLevel == state.World.Level)
            {
                if (state.World.Map != _warpMap)
                {
                    if (_warpReadySince < 0) _warpReadySince = now;
                    // Wait for the initial room's fade-in to clear (map_jump refuses while fade_active is set).
                    if (now - _warpReadySince < 2.0) return;
                    if (!game.RequestMapJump(_warpMap, _warpEntrance)) { Fail($"bench warp to {_warpMap} refused: {game.LastError}"); return; }
                    Debug.Log($"ffx bench: requested warp to map {_warpMap} entrance {_warpEntrance}");
                    _warpRequested = true;
                    return;
                }
                _warpRequested = true;
            }
            bool fieldReady = !state.World.Battle && !host.StartupPackPending
                && (wantMap < 0 ? !SelfTestProgress.IsTitleOrOpeningMap(state.World.Map) : state.World.Map == wantMap)
                && state.World.Level.Length > 0;
            if (fieldReady && _wantThird && state.World.PlayerControl && Cameras.CameraModes.Instance is { } camModes)
            {
                if (!_thirdAsked) { camModes.Ask(Cameras.CameraMode.Third); _thirdAsked = true; }
                camModes.OrbitYaw = _thirdYaw;
                camModes.Zoom = _thirdZoom;
                if (camModes.Drawn != Cameras.CameraMode.Third) return;
            }
            if (battle && !_battleRequested && fieldReady)
            {
                if (state.World.PlayerControl)
                {
                    _noControlSince = -1;
                    _battleRequested = RequestBattle(game);
                    _battleAskedAt = now;
                    if (!_battleRequested) Fail(game.LastError);
                    return;
                }
                bool settledNoControl = !state.World.MapChange && !world.LoadHolding
                    && world.MapLevel == state.World.Level && world.ModelsPending == 0 && world.Posed.Models > 0
                    && Media.MovieView.Instance is not { IsActive: true }
                    && SelfTestProgress.WaitsForPlayer(state); // a cutscene still playing hands control back by itself
                if (!settledNoControl) _noControlSince = -1;
                else if (_noControlSince < 0) _noControlSince = now;
                else if (now - _noControlSince >= 8.0)
                {
                    Fail($"dialogue waits for a press in {state.World.Level} (map {state.World.Map}) with no player control for 8 s; cannot start {_scene} benchmark (use a save with field control)");
                    return;
                }
            }
            if (battle && _battleRequested && !state.World.Battle && _battleAskedAt >= 0 && now - _battleAskedAt >= 30.0)
            {
                Fail($"requested battle did not start within 30 s from {state.World.Level}");
                return;
            }
            if (_window < 0)
            {
                bool ready = battle
                    ? IsBattleSceneReady(_battleRequested, state.World.Battle, state.World.MapChange,
                        state.World.MapLoading, state.World.SceneLoading, world.LoadHolding,
                        world.MapLevel, state.World.Level, world.ModelsPending, world.Posed.Models)
                    : world.MapLevel == state.World.Level && world.ModelsPending == 0 && world.Posed.Models > 0
                        && fieldReady && (_warpMap >= 0
                            ? WarpWait.IsReady(host, _warpMap, requireControl: _scene is not ("luca" or "field"))
                            : (_scene is "luca" or "field" || state.World.PlayerControl));
                if (ready && _scene == "summon") ready = Summon(host, state, now);
                if (ready && WaitPetrify) ready = WaitForPetrify(host, state, world, now);
                if (!ready || state.World.Level != _level)
                {
                    _ready = ready ? now : -1;
                    _level = ready ? state.World.Level : "";
                    // warm probe span buffers during settle so their backing arrays are not allocated inside the window
                    if (ready) { BenchProbe.Reset(); BenchProbe.On = true; }
                    else BenchProbe.On = false;
                    return;
                }
                if (now - _ready < (_scene == "summon" ? 0.5 : WaitPetrify ? 1.5 : SettleSeconds)) return;
                // The UI applies a saved frame limit once the game starts (after this runner's Start): uncap again.
                QualitySettings.vSyncCount = 0;
                Application.targetFrameRate = -1;
                _loadStart = LoadAverage();
                _window = _previous = Time.realtimeSinceStartupAsDouble;
                BenchProbe.ClearSamples();
                BenchProbe.On = true;
                _gc0 = GC.CollectionCount(0); _gc1 = GC.CollectionCount(1); _gc2 = GC.CollectionCount(2);
                _allocStart = AllocCounter.TotalBytes();
                _decodedSeen = host.View.Decoded;
                Debug.Log($"ffx bench: window starts in {state.World.Level} (map {state.World.Map}) at update {state.Update}");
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
            if (_main.Valid && _main.Count > 0 && _main.LastValue > 0) _unityMain.Add(_main.LastValue * 1e-6);
            // the render thread and the GPU: the profiler counters (-1 where the player gives none, as Linux OpenGL
            // gives no GPU time; FrameTimingManager gives these same counters' numbers, so it is no fallback, B239)
            double render = _render.Valid && _render.Count > 0 && _render.LastValue > 0 ? _render.LastValue * 1e-6 : -1;
            double gpu = _gpu.Valid && _gpu.Count > 0 && _gpu.LastValue > 0 ? _gpu.LastValue * 1e-6 : -1;
            if (render > 0) _renderMs.Add(render);
            if (gpu > 0) _gpuMs.Add(gpu);
            foreach (var timing in _timings)
            {
                Read(timing.Recorder, ref timing.Sum, ref timing.Samples);
                if (timing.Recorder.Valid) timing.Recorder.Reset();
            }
            if (now - _window >= _windowSeconds) Finish(now - _window);
        }

        private bool RequestBattle(FfxGame game)
        {
            // lane B76: --battle=F,G,N picks the battle scene's fight too (default 3,0,0)
            if (_scene == "battle" && GameSettings.Arg("battle") == null) return game.RequestBattle(3, 0, 0);
            string[] parts = (GameSettings.Arg("battle") ?? "").Split(',');
            if (parts.Length != 3 || !int.TryParse(parts[0], out int field) || !int.TryParse(parts[1], out int group)
                || !int.TryParse(parts[2], out int formation)) { Fail("use --battle=FIELD,GROUP,FORMATION"); return false; }
            if (GameSettings.Arg("party") is { Length: 16 } party)
            {
                var bytes = new byte[8];
                for (int i = 0; i < 8; i++) bytes[i] = Convert.ToByte(party.Substring(2 * i, 2), 16);
                if (!game.SetBattleParty(bytes)) Debug.Log("ffx bench: --party not written");
            }
            if (FullSummons && !game.SelfCheckFullSummons()) Debug.Log("ffx bench: --bench-full-summons refused");
            return game.RequestBattle(field, group, formation);
        }

        /// <summary>
        /// The summon scene: on Yuna's turn the Summon row, then the first aeon (one short press at a time, a row
        /// confirmed once the cursor has been seen on it twice, as the pose check does); other fighters attack. True
        /// once the aeon is drawn: the window then measures its arrival and the fight that follows.
        /// </summary>
        private bool Summon(GameHost host, Snapshot s, double now)
        {
            // lane B271: with --bench-aeon the window waits for that aeon (a foe's aeon, Seymour's Anima, is Kind 3 too)
            if (BenchAeon is not { Length: > 0 } || _aeonChosen)
                foreach (var a in s.Actors) if (a.Kind == 3 && GameStateView.Drawn(a)) return true;
            if (_summonStep == 0) { _summonStep = 1; _nextTap = now + 3; }
            if (!_summonAllowed && SummonAfter is { Length: > 0 } after)
                foreach (var a in s.Actors)
                    if (a.Model == after && GameStateView.Drawn(a)) { _summonAllowed = true; Debug.Log($"ffx bench: {after} drawn at update {s.Update}"); }
            PaceSummon(host, s);
            if (now < _nextTap || unchecked(s.Update - _tapAt) < 10) return false;
            var m = s.Menus;
            int press = 0;
            if (m.BattleTarget.Open) press = Confirm;
            else if (m.BattleWindow != 0 && m.BattleIds.Length >= 2 && BattleData.Shared.View.ActingActor == BattleView.NoActor)
            {
                // before --bench-summon-after's model is drawn every fighter attacks (row 0), Yuna too
                int row = m.BattleDepth == 0 ? (SummonAllowed ? Math.Max(0, Row(m, "Summon")) : 0)
                    : BenchAeon is { Length: > 0 } aeon ? Math.Max(0, AeonRow(m, aeon)) : 0;
                press = m.BattleCursor == row ? Confirm : m.BattleCursor < row ? Down : Up;
                // a row number past the list's visible rows: the cursor field is the visible row and stops while the
                // list scrolls, so count the presses down from the top instead (the list opens on its first row)
                if (m.BattleDepth > 0 && _summonOpened && BenchAeon is { Length: > 0 } a2
                    && int.TryParse(a2, NumberStyles.None, CultureInfo.InvariantCulture, out int want))
                    press = _aeonDowns < want ? Down : Confirm;
            }
            if (press == 0) return false;
            string seen = $"{m.BattleCharacter}/{m.BattleDepth}/{m.BattleCursor}/{m.BattleTarget.Open}";
            bool settled = seen == _menuSeen;
            _menuSeen = seen;
            _nextTap = now + 0.7;
            if (press == Confirm && !settled) return false;
            host.TapUpdates(press, 1);
            _tapAt = s.Update;
            if (ClipDir != null) Debug.Log($"ffx bench: summon press {press} at {seen} (update {s.Update}, rows {m.BattleIds.Length / 2}: {BitConverter.ToString(m.BattleIds)})");
            if (press == Down && m.BattleDepth > 0 && _summonOpened) _aeonDowns++;
            // the aeon list's confirm: its intro starts now (the clip's start without --bench-clip-model). Only the list
            // the Summon row opened counts: another fighter's target window is a confirm at depth 1 too (lane B271)
            if (press == Confirm && m.BattleDepth == 0)
            {
                _summonOpened = !m.BattleTarget.Open && Row(m, "Summon") is >= 0 and var r && m.BattleCursor == r;
                _aeonDowns = 0;
            }
            else if (press == Confirm && _summonOpened && !m.BattleTarget.Open) _aeonChosen = true;
            return false;
        }

        /// <summary>
        /// Lane B271: <c>--bench-fast-speed=S</c> plays the fight before the summon at S (a boss's first phase), and gives
        /// the run's own speed back once Yuna's Summon row is offered or the clip's model is drawn.
        /// </summary>
        private void PaceSummon(GameHost host, Snapshot s)
        {
            if (FastSpeed <= 0 || host.Game is not { } game) return;
            bool slow = _clipStarted || _aeonChosen || ClipWanted(s) || (SummonAllowed
                && s.Menus.BattleWindow != 0 && s.Menus.BattleDepth == 0 && Row(s.Menus, "Summon") >= 0);
            if (_runSpeed <= 0) _runSpeed = game.Speed; // the run's own speed (--speed or the user's setting)
            double want = slow ? _runSpeed : FastSpeed;
            if (Math.Abs(game.Speed - want) > 1e-3) { game.SetSpeed(want); Debug.Log($"ffx bench: speed {want:0.##}"); }
        }

        /// <summary>Lane B271: <c>--bench-summon-after=MODEL</c>: Yuna summons only once that model is drawn (Seymour's Anima, m125).</summary>
        private static readonly string? SummonAfter = GameSettings.Arg("bench-summon-after");
        private bool _summonAllowed;
        private int _aeonDowns;
        private double _runSpeed;
        private bool SummonAllowed => _summonAllowed || SummonAfter is not { Length: > 0 };

        private static readonly double FastSpeed = GameSettings.Float("bench-fast-speed", 0f);

        /// <summary>Lane B271: the clip starts once the aeon is chosen (its intro), or with <c>--bench-clip-model=M</c> once that model is drawn.</summary>
        private bool ClipWanted(Snapshot s)
        {
            if (ClipMagic >= 0) return s.Effects.Magic == ClipMagic;
            if (_aeonChosen && ClipModel is not { Length: > 0 }) return true;
            foreach (var a in s.Actors)
            {
                if (!GameStateView.Drawn(a)) continue;
                if (ClipModel is { Length: > 0 } m ? a.Model == m : a.Kind == 3) return true;
            }
            return false;
        }

        private void StartClip(Snapshot s)
        {
            _clipStarted = true;
            string dir = Path.IsPathRooted(ClipDir!) ? ClipDir! : Path.Combine(Paths.Data, ClipDir!);
            _clip = new UI.Battle.Overdrive.FrameClip(dir, Math.Max(60, GameSettings.Int("bench-clip-frames", 600)));
            Debug.Log($"ffx bench: clip starts at update {s.Update} into {dir}");
            StartCoroutine(RecordClip());
        }

        /// <summary>
        /// Lane B271 diagnostic: <c>--bench-fx-census=FROM-TO</c> writes every effect draw of the capture shown at clip
        /// frames FROM..TO (<see cref="Effects.EffectDrawView.CensusDraws"/>) to fx-census.txt beside the clip, so a
        /// draw that changes every update (its size, texture, blend match) can be read off frame by frame.
        /// </summary>
        private void CensusFrame(int frame)
        {
            if (CensusRange is not { } r || frame < r.From || frame > r.To) return;
            var view = Effects.EffectsRuntime.Instance?.Draw;
            if (view == null) return;
            _census ??= new System.Text.StringBuilder(1 << 20);
            _censusDir ??= Path.IsPathRooted(ClipDir!) ? ClipDir! : Path.Combine(Paths.Data, ClipDir!);
            _census.Append("frame ").Append(frame).Append(" game ").Append(GameHost.Instance?.View.Current?.Update ?? 0)
                .Append(" cursor ").Append(view.Cursor.Drawn).Append('/').Append(view.Cursor.Newest)
                .Append(" weight ").Append(view.BlendWeight.ToString("F3", System.Globalization.CultureInfo.InvariantCulture)).Append('\n');
            view.CensusDraws(l => _census.Append(l).Append('\n'), CensusVertices);
        }

        /// <summary>Lane B271 diagnostic: while the clip records, logs the speed asked and the clock's whenever either changes.</summary>
        private void NoteSpeed()
        {
            if (GameHost.Instance?.Game is not { } game) return;
            double asked = game.Speed, running = game.RunningSpeed;
            if (Math.Abs(asked - _notedAsked) < 1e-6 && Math.Abs(running - _notedRunning) < 1e-6) return;
            _notedAsked = asked; _notedRunning = running;
            Debug.Log($"ffx bench: clip frame {_clip?.Frames ?? 0} update {GameHost.Instance?.View.Current?.Update ?? 0}: speed asked {asked:0.##}, running {running:0.##}");
        }
        private double _notedAsked = -1, _notedRunning = -1;

        private static readonly (int From, int To)? CensusRange = ParseRange(GameSettings.Arg("bench-fx-census"));
        /// <summary>Lane B271: <c>--bench-fx-census-verts</c> lists every vertex of every draw, not only the large or odd ones.</summary>
        private static readonly bool CensusVertices = GameSettings.Flag("bench-fx-census-verts");
        private System.Text.StringBuilder? _census;
        private string? _censusDir;

        private static (int, int)? ParseRange(string? s)
        {
            if (s is not { Length: > 0 }) return null;
            var p = s.Split('-');
            return p.Length == 2 && int.TryParse(p[0], out int a) && int.TryParse(p[1], out int b) ? (a, b) : null;
        }

        private System.Collections.IEnumerator RecordClip()
        {
            var eof = new WaitForEndOfFrame();
            while (_clip != null && _clip.Frames < GameSettings.Int("bench-clip-frames", 600) && !_done)
            {
                yield return eof;
                // the clip's frames are 16.7 ms apart (60 fps), so the window's figures are not uncapped while it runs
                Application.targetFrameRate = 60;
                _clip?.Frame(GameHost.Instance?.View.Current?.Update ?? 0);
                CensusFrame(_clip?.Frames ?? 0);
                NoteSpeed();
            }
            if (_census != null) { File.WriteAllText(Path.Combine(_censusDir!, "fx-census.txt"), _census.ToString()); _census = null; }
            double deadline = Time.realtimeSinceStartupAsDouble + 15;
            while (_clip != null && _clip.Pending > 0 && Time.realtimeSinceStartupAsDouble < deadline) yield return null;
            if (_clip != null) Debug.Log($"ffx bench: clip done, {_clip.Frames} frame(s), {_clip.Skipped} skipped");
            _clip?.Close();
            _clip = null;
            Application.targetFrameRate = -1;
        }

        /// <summary>
        /// Lane B76: <c>--bench-auto-battle</c>: the game's auto-battle fights the battle scene, so the window holds
        /// attacks and their effects rather than a turn menu waiting (as the host-cost check's fight).
        /// </summary>
        private static readonly bool AutoBattle = GameSettings.Flag("bench-auto-battle");
        private static readonly bool WaitPetrify = GameSettings.Flag("bench-wait-petrify");
        private double _lastFightInput;

        private bool WaitForPetrify(GameHost host, Snapshot s, StateView3D world, double now)
        {
            if (world.StoneLook.HasRawStone)
                return true;
            if (s.Menus.BattleWindow != 0 && BattleData.Shared.View.ActingActor == BattleView.NoActor && now >= _nextTap
                && SelfTestInput.TapIfIdle(host, 0x2f, 1)) // Triangle: defend so Basilisk casts Stone Gaze promptly
            {
                _nextTap = now + 0.35;
            }
            return false;
        }
        private void Fight(GameHost host, Snapshot s, double now)
        {
            if (now - _lastFightInput < .55) return;
            _lastFightInput = now;
            if (!s.Boosters.AutoBattle) host.Tap(0x3e); // F4
            else if (s.Menus.BattleCursor >= 0) host.Tap(0x1c);
        }

        /// <summary>Lane B271: <c>--bench-aeon=NAME</c>, or a row number (0 = the first) for a save whose aeons the player renamed.</summary>
        private static int AeonRow(Menus m, string aeon) =>
            int.TryParse(aeon, NumberStyles.None, CultureInfo.InvariantCulture, out int row) ? row : Row(m, aeon);

        private static int Row(Menus m, string name)
        {
            if (BattleData.Shared.Text is not { } text) return -1;
            for (int i = 0; 2 * i + 1 < m.BattleIds.Length; i++)
                if (string.Equals(text.Kernel(m.BattleIds[2 * i] | m.BattleIds[2 * i + 1] << 8), name, StringComparison.OrdinalIgnoreCase)) return i;
            return -1;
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
            // lane B271: a --bench-clip run holds 60 fps while it records; its figures are pictures' timing, not cost
            if (!_clipStarted && (QualitySettings.vSyncCount != 0 || Application.targetFrameRate > 0))
            { Fail($"frame rate capped during the window (vSync {QualitySettings.vSyncCount}, target {Application.targetFrameRate})"); return; }
            var report = _samples!.Report;
            report.scene = _scene; report.level = _level; report.seconds = seconds;
            report.look = Looks.LiveLook.Classic ? "classic" : "remastered";
            report.args = string.Join(" ", Array.FindAll(Environment.GetCommandLineArgs(), a => a.StartsWith("--", StringComparison.Ordinal)
                && !a.StartsWith("--data-dir", StringComparison.Ordinal) && !a.StartsWith("--documents", StringComparison.Ordinal)
                && !a.StartsWith("--game-dir", StringComparison.Ordinal) && !a.StartsWith("--bench-json", StringComparison.Ordinal)));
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
                if (timing.Samples > 0)
                {
                    var dist = timing.Series!.Dist();
                    costs.Add(new BenchCost { marker = timing.Name,
                        ms_per_frame = (double)timing.Ticks / Stopwatch.Frequency * 1000 / report.frames,
                        sampled_frames = timing.Samples, p95_ms = dist.p95, p99_ms = dist.p99 });
                }
            BenchProbe.On = false;
            BenchProbe.Report(costs, report.frames);
            BenchProbe.Reset();
            costs.Sort((a, b) => b.ms_per_frame.CompareTo(a.ms_per_frame));
            report.main_thread_costs = costs.ToArray();
            report.gc_gen0 = GC.CollectionCount(0) - _gc0;
            report.gc_gen1 = GC.CollectionCount(1) - _gc1;
            report.gc_gen2 = GC.CollectionCount(2) - _gc2;
            report.gc_per_second = (report.gc_gen0 + report.gc_gen1 + report.gc_gen2) / Math.Max(seconds, 1e-6);
            if (_mainCount > 0) report.main_thread_ms = _mainSum / _mainCount * 1e-6;
            if (_gpuCount > 0) report.gpu_ms = _gpuSum / _gpuCount * 1e-6;
            else if (_gpuMs.Count > 0) report.gpu_ms = _gpuMs.Dist().mean;
            if (_drawCount > 0) report.draw_calls = _drawSum / _drawCount;
            // The shared cumulative counter (B133): Boehm in the player, the editor's own in the editor. -1 where
            // this build cannot count, so the report says so instead of a fake 0 KB.
            long allocated = AllocCounter.Since(_allocStart);
            if (allocated >= 0 && report.frames > 0)
                report.gc_alloc_kb_per_frame = allocated / 1024.0 / report.frames;
            report.frame_gap = new BenchDist { samples = report.frames, mean = report.mean_ms, p50 = report.p50_ms, p99 = report.p99_ms, max = report.max_ms };
            report.main_work = _work.Dist();
            report.main_work_minus_present_wait = _workLessPresent.Dist();
            report.main_present_wait = _presentWaits.Dist();
            report.render_thread = _renderMs.Dist();
            report.gpu_frame = _gpuMs.Dist();
            report.unity_main_thread = _unityMain.Dist();
            report.work_update_frames = _workUpdate.Dist();
            report.work_between_frames = _workBetween.Dist();
            report.slowest_frames = _slowest.ConvertAll(x => x.What).ToArray();
            if (_fxFrames > 0)
            {
                report.fx_draws_mean = _fxDraws / _fxFrames; report.fx_vertices_mean = _fxVertices / _fxFrames;
                report.fx_indices_mean = _fxIndices / _fxFrames;
            }
            try
            {
                string path = Path.GetFullPath(GameSettings.Arg("bench-json") ?? Path.Combine(Paths.Data, $"bench-{_scene}.json"));
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllText(path, JsonUtility.ToJson(report, true) + Environment.NewLine);
                _done = true;
                string gpuSummary = report.gpu_frame.samples > 0
                    ? string.Format(CultureInfo.InvariantCulture, "gpu {0:F2}/{1:F2}/{2:F2}", report.gpu_frame.mean, report.gpu_frame.p95, report.gpu_frame.p99)
                    : "gpu " + FrameTimeSnapshot.GpuUnavailableLabel(SystemInfo.graphicsDeviceType);
                Debug.Log(string.Format(CultureInfo.InvariantCulture,
                    "ffx bench: PASS ({0:F1} fps, p99 {1:F2} ms; work {2:F2}/{3:F2}/{4:F2} ms, render {5:F2}/{6:F2}/{7:F2}, " +
                    "{8} (mean/p95/p99); {9:F0} draws, {10}) {11}x{12} {13}",
                    report.fps, report.p99_ms, report.main_work_minus_present_wait.mean, report.main_work_minus_present_wait.p95,
                    report.main_work_minus_present_wait.p99, report.render_thread.mean, report.render_thread.p95, report.render_thread.p99,
                    gpuSummary, report.draw_calls,
                    report.gc_alloc_kb_per_frame >= 0
                        ? string.Format(CultureInfo.InvariantCulture, "{0:F1} KB GC a frame", report.gc_alloc_kb_per_frame)
                        : AllocCounter.NotMeasurable,
                    report.width, report.height, report.look));
                SelfTestExit.Quit(0);
            }
            catch (Exception e) { Fail(e.Message); }
        }

        private void Fail(string detail)
        {
            _done = true;
            BenchProbe.On = false;
            BenchProbe.Reset();
            if (_walking) Walk(false);
            Debug.LogError($"ffx bench: FAIL ({detail})");
            SelfTestExit.Quit(1);
        }

        private void OnDestroy()
        {
            if (_walking) Walk(false);
            BenchProbe.On = false;
            BenchProbe.Reset();
            if (_loopInstalled) PlayerLoop.SetPlayerLoop(_originalLoop);
            _main.Dispose(); _draws.Dispose(); _gpu.Dispose(); _render.Dispose(); _presentWait.Dispose();
            foreach (var timing in _timings) timing.Recorder.Dispose();
        }
    }
}
