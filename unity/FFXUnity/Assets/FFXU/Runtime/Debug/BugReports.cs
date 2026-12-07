#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using FFXU.Api;
using FFXU.Interop;
using FFXU.Runtime.Saves;
using FFXU.Runtime.UI;
using Unity.Profiling;
using Unity.Collections;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;
using UnityEngine.UIElements;
using Debug = UnityEngine.Debug; // with System.Diagnostics imported for Stopwatch

// In FFXU.Runtime, like StateOverlay: a FFXU.Runtime.Debug namespace would shadow UnityEngine's Debug for the whole runtime.
namespace FFXU.Runtime
{
    /// <summary>
    /// Lane B111 (pause-info): the in-game bug report. <see cref="FfxuAction.BugReport"/> (Insert; Settings › Controls) opens
    /// a small box over whatever is up: the field, a battle, a game menu, a cutscene, the Esc menu. The game is held and
    /// its input captured while the box is open. Ctrl+Enter files the report; Esc leaves nothing behind.
    /// <para>A report is one folder under the data folder, <c>reports/2026-12-06_1912_klyt01/</c> (<see cref="BugReportFiles"/>):
    /// <c>report.md</c>, a screenshot of the frame the box opened in, the room map as the Esc menu shows it, a quick save
    /// where the game allows one (else the report says why not), a copy of the last save, the end of the player log and
    /// the game-state snapshot. The main thread gathers the state in the frame of the key and writes no file: everything
    /// is written on a worker, and the toast comes when the last file is there. Nothing is sent anywhere.</para>
    /// </summary>
    internal sealed class BugReports : MonoBehaviour
    {
        private enum State { Idle, Open, Writing }

        /// <summary>The snapshot's sections are dumped as the F12 page shows them, with more lines each.</summary>
        private const int SnapshotLines = 500;
        /// <summary>The report's room map picture, in pixels across, when the Esc menu's rail has no size yet (else the
        /// picture has the rail's own size, whose targets are made already).</summary>
        private const int MapWidth = 640;
        private const double QuickSaveSeconds = 15, FileSeconds = 10;
        /// <summary>The self-check waits this long after the player first has control: a room's first seconds are the look's
        /// set-up (shader warm-up, foliage), and a report filed among them would measure that.</summary>
        private const double SettleSeconds = 4;
        private static readonly PauseHolds.Owner PauseOwner = new PauseHolds.Owner("the bug report box");
        private static readonly bool SelfEnding = Boot.IsSelfEnding(Environment.GetCommandLineArgs());

        internal static BugReports? Instance { get; private set; }
        /// <summary>
        /// The box is open, or was closed this frame: it owns the keys (Esc cancels it), so no other FFXU view acts on them.
        /// </summary>
        internal static bool Active => Instance != null && (Instance._state == State.Open || Time.frameCount <= Instance._shieldUntil);
        /// <summary>True during the two-frame boot warm-up that briefly focuses the off-screen text field.</summary>
        internal static bool Warming => Instance != null && Instance._warmUntil >= 0;

        internal bool Open => _state == State.Open;
        internal string TypedText => _input?.text ?? "";
        /// <summary>The last report's folder ("" before the first one); <see cref="LastError"/> when a file could not be written.</summary>
        internal string LastFolder { get; private set; } = "";
        internal string LastError { get; private set; } = "";
        internal Costs LastCosts { get; private set; }
        internal bool Busy => _state != State.Idle;
        internal bool BenchMapReady => _state == State.Open && _shown && _mapAsked && !_mapRead.HasValue;
        internal double LastStillMs => _stillMs;
        internal bool StartBenchReport(GameHost host, FfxGame game)
        {
            if (_state != State.Idle || host == null || game == null) return false;
            Begin(host, game);
            return true;
        }
        internal void SubmitBenchReport(string text)
        {
            if (_state != State.Open) return;
            _input?.SetValueWithoutNotify(text);
            Submit();
        }

        private State _state;
        private int _shieldUntil = -1, _showAt;
        private bool _held, _shown;
        private bool _mapAsked, _warmed;
        // the box's warm-up: the frame it began (it waits for the overlay), the frame its field loses the focus again, and what had it
        private int _warmBegan = -1, _warmUntil = -1;
        private Focusable? _warmFocus;
        private const int WarmFrames = 600;
        // the picture of the frame before the box: whether its read-back is in and came back dark, and how often it was taken again
        private bool _shotRead, _shotBlank;
        private int _shotTries, _boxAt = -1, _mapAt = -1;
        /// <summary>A dark read-back is taken again this often; one that does not come has the box up after this many frames.</summary>
        private const int ShotTries = 3, ShotFrames = 15;
        private BugReportData? _data;
        // Incremental snapshot dump while paused (1.5 ms/frame budget, completed synchronously on Submit if still pending).
        private StringBuilder? _dumpBuilder;
        private int _dumpIndex;
        private const double DumpBudgetMs = 1.5;
        private Task<SaveEntry?>? _quick;
        private Task<(string File, string Thumbnail, string Text)?>? _lastSave;
        private Task<byte[]?>? _map;
        // Lane B129: map still read-back deferred to the frame after DrawStill (as ReadShots does), avoiding same-frame GPU flushes.
        private (int Frame, RenderTexture Texture, TaskCompletionSource<byte[]?> Done)? _mapRead;
        internal static bool MapReadPending => Instance != null && Instance._mapRead.HasValue;
        /// <summary>Lane B129: an asynchronous GPU read-back is requested only on a frame after the target was drawn.</summary>
        internal static bool ReadyForReadback(int drawnFrame, int nowFrame) => nowFrame > drawnFrame;
        // pictures of the screen: each asked for in one frame (into a render texture) and read back in the next
        private readonly List<(int Frame, RenderTexture Texture, TaskCompletionSource<byte[]?> Asked, bool Before)> _shots = new(2);
        private Task<byte[]?>? _shot, _boxShot;

        private VisualElement? _layer, _box;
        private TextField? _input;

        // the self-check: --selftest-bug-report [--bug-report-when=field|battle|menu|cutscene] [--bug-report-text=...]
        private int _selfTest, _testStage;
        private bool _battleAsked;
        private int _testTaps;
        private string _testWhen = "field", _testText = SelfTestText;
        private double _testAt, _startedAt, _beganAt, _battleAt, _nextTap, _fieldAt, _menuAt, _cutsceneAt;

        // the costs, for the checks: per frame, the main thread's work (minus its waits), the render thread and the GPU
        private ProfilerRecorder _main, _present, _fps, _render, _gpu;
        private bool _measuring;
        /// <summary>
        /// The PC menu's trace is on (<c>--pc-menu-metrics --pc-menu-alloc-trace</c>): the frame after each of the report's own
        /// frames gets a line with the player loop's systems that were slow in it.
        /// </summary>
        private readonly bool _trace = GameSettings.Flag("pc-menu-alloc-trace");
        private readonly List<double> _work = new(256), _renderTimes = new(256), _gpuTimes = new(256);
        private const double HeavyMs = 20;
        private readonly List<string> _heavy = new(16), _stages = new(8);
        private int _keyFrame;
        private double _beginMs, _placeMs, _actorsMs, _holdMs, _stillMs;
        private void Stage(string what)
        {
            if (_measuring) _stages.Add(what + " +" + (Time.frameCount - _keyFrame));
        }
        /// <summary>
        /// The frame after the key's, the box's first and the map's: the player loop's systems that took more than 0.5 ms in it.
        /// <see cref="PcMenuMeasurements.SlowSystems"/> holds the previous frame's, and nothing (null) without the trace.
        /// </summary>
        private void TraceFrames()
        {
            int frame = Time.frameCount;
            if (frame == _keyFrame + 1) Trace("key");
            else if (_shown && frame == _boxAt + 1) Trace("box");
            else if (_mapAt >= 0 && frame == _mapAt + 1) Trace("map");
        }
        private void Trace(string what)
        {
            if (UI.PcMenuMeasurements.Current?.SlowSystems("report " + what) is { } line) Debug.Log(line);
        }
        private double _gatherMs, _dumpMs, _boxMs, _submitMs, _doneMs, _keyFrameMs = -1, _longestMs;
        private int _longestAt;

        private const string SelfTestText = "Self-check of the bug report: nothing is wrong here. The dock flickers when the camera turns.";
        private const int TimeoutSeconds = 120;

        /// <summary>What filing the last report cost, in ms of work (not the gaps between frames).</summary>
        internal readonly struct Costs
        {
            internal readonly double Gather, Dump, KeyFrame, Box, Submit, Done, Longest, Mean, P95, P99,
                RenderMean, RenderP95, RenderP99, RenderLongest, GpuMean, GpuP95, GpuP99, GpuLongest, Wall;
            /// <summary>The key's own work in its frame (gathering, the hold, the picture asked for), and what else was heavy: the
            /// frames over 20 ms of work and where the report's stages fell, counted in frames after the key.</summary>
            internal readonly double Begin;
            internal readonly string Heavy, Stages, Detail;
            internal readonly int Frames;

            internal Costs(double gather, double dump, double keyFrame, double box, double submit, double done,
                List<double> work, List<double> render, List<double> gpu, double wall, double begin, string heavy, string stages, string detail)
            {
                Gather = gather; Dump = dump; KeyFrame = keyFrame; Box = box; Submit = submit; Done = done; Wall = wall;
                Begin = begin; Heavy = heavy; Stages = stages; Detail = detail;
                Frames = work.Count;
                Percentiles(work, out Mean, out P95, out P99, out Longest);
                Percentiles(render, out RenderMean, out RenderP95, out RenderP99, out RenderLongest);
                Percentiles(gpu, out GpuMean, out GpuP95, out GpuP99, out GpuLongest);
            }

            internal static void Percentiles(List<double> values, out double mean, out double p95, out double p99, out double max)
            {
                mean = p95 = p99 = max = 0;
                if (values == null || values.Count == 0) return;
                values.Sort();
                for (int i = 0; i < values.Count; i++) mean += values[i];
                mean /= values.Count;
                int n = values.Count;
                max = values[n - 1];
                p95 = values[Math.Min(n - 1, (int)(.95 * n))];
                p99 = values[Math.Min(n - 1, (int)(.99 * n))];
            }

            internal string Line() => string.Format(CultureInfo.InvariantCulture,
                "main-thread work: the key's frame {0:F2} ms (gathering {1:F2}, the snapshot dump {2:F2}), the box's first frame {3:F2} ms, " +
                "the submit frame {4:F2} ms, the toast's frame {5:F2} ms; over the {6} frames from the key to the toast: longest {7:F2} ms, " +
                "mean {8:F3}, p95 {9:F3}, p99 {10:F3}; render thread mean {11:F3}, p95 {12:F3}, p99 {13:F3}, longest {14:F2} ms; " +
                "GPU mean {15:F3}, p95 {16:F3}, p99 {17:F3}, longest {18:F2} ms; {19:F0} ms from the key to the toast",
                KeyFrame, Gather, Dump, Box, Submit, Done, Frames, Math.Max(Longest, Done), Mean, P95, P99,
                RenderMean, RenderP95, RenderP99, RenderLongest, GpuMean, GpuP95, GpuP99, GpuLongest, Wall)
                + string.Format(CultureInfo.InvariantCulture,
                    "; the key's own work in its frame {0:F2} ms ({3}); the stages, in frames after the key: {1}; frames over 20 ms of work (frame: ms): {2}",
                    Begin, Stages.Length == 0 ? "-" : Stages, Heavy.Length == 0 ? "none" : Heavy, Detail);
        }

        private void Awake()
        {
            Instance = this;
            _startedAt = Time.realtimeSinceStartupAsDouble;
            if (GameSettings.Flag("selftest-bug-report")) _selfTest = 1;
            _testWhen = GameSettings.Arg("bug-report-when") ?? "field";
            _testText = GameSettings.Arg("bug-report-text") ?? SelfTestText;
            Debug.Log(BuildInfo.Line());
        }

        private void Update()
        {
            if (_measuring) Sample();
            if (_warmUntil >= 0 && Time.frameCount >= _warmUntil) EndWarm();
            if (_shots.Count != 0) ReadShots();
            if (_mapRead.HasValue) ReadMap();
            var host = GameHost.Instance;
            if (host == null || host.Game is not { } game)
            {
                if (_state == State.Open) Cancel();
                if (_selfTest != 0 && _testStage != 0) Fail("the game stopped");
                return;
            }
            if (!_warmed) Warm(game);
            if (_state == State.Idle)
            {
                if (!SelfEnding && ReadKey(host))
                {
                    // while the game changes rooms or shows its title screens there is no picture of the game to keep (it is
                    // black, and the checks' read-backs of it come back black with the box too): the key is answered, not opened
                    if (host.View.Current is { } view && NoPicture(view)) UI.Ui.Instance?.Notice("Bug report: not while the game changes rooms");
                    else Begin(host, game);
                }
                else if (_selfTest != 0 && _testStage == 0) SelfTest(host, game);
                return;
            }
            if (_state != State.Open) return;
            if (_trace) TraceFrames();
            if (!_shown)
            {
                // The box waits for its screenshot's read-back, to stay out of the picture of the frame before it. A read-back
                // can come back all black (seen on a hidden display, lane B64): a dark one is taken again with the box still
                // down, <see cref="ShotTries"/> times at most; then the screen was dark. One that does not come has the box
                // up after <see cref="ShotFrames"/> frames.
                if (!_shotRead)
                {
                    TickSnapshotDump(host);
                    if (Time.frameCount < _keyFrame + ShotFrames) return;
                }
                else if (_shotBlank && _shotTries < ShotTries)
                {
                    _shotRead = false; _shotTries++;
                    _shot = Capture(true);
                    Stage("shot again");
                    return;
                }
                if (Time.frameCount < _showAt) { TickSnapshotDump(host); return; }
                Show(); // the frame the box came up in: still the keys pressed before
                return;
            }
            // The room's map with the box up, in a frame of its own after the box's first, never in the key's: a still's
            // first draw at a size is that size's one-time cost. A battle has no room map, as in the Esc menu.
            if (!_mapAsked && Time.frameCount > _boxAt && Time.frameCount >= _keyFrame + 3)
            {
                _mapAsked = true;
                Stage("map");
                _mapAt = Time.frameCount;
                long h = Stopwatch.GetTimestamp();
                if (host.View.Current is not { World: { Battle: true } }) _map = MapPicture();
                else if (_data != null) _data.MapMissing = "a battle has no room map";
                _stillMs = Ms(Stopwatch.GetTimestamp() - h);
            }
            else if (Time.frameCount > _boxAt && Time.frameCount != _mapAt)
            {
                TickSnapshotDump(host);
            }
            if (_selfTest != 0) { SelfTestOpen(); return; }
            var k = Keyboard.current;
            if (k == null) return;
            if (k.escapeKey.wasPressedThisFrame) { Cancel(); return; }
            if ((k.enterKey.wasPressedThisFrame || k.numpadEnterKey.wasPressedThisFrame) && (k.leftCtrlKey.isPressed || k.rightCtrlKey.isPressed))
                Submit();
        }

        /// <summary>
        /// The game has no picture to keep now: a room load hold or the game itself is changing rooms (the screen is
        /// black until the next room is in, and a box over it would keep the load waiting), or it shows one of its title
        /// screens (<c>/map/titl/</c>; the developer saves' first seconds).
        /// </summary>
        internal static bool NoPicture(Snapshot s) =>
            StateView3D.Instance is { LoadHeld: true } || s.World.MapChange || s.World.MapLoading || s.World.SceneLoading
            || s.World.Level.StartsWith("/map/titl/", StringComparison.Ordinal);

        /// <summary>The key, wherever FFXU's hotkeys may fire with the Esc menu open (<see cref="FfxuKeys.PressedFree"/>): the
        /// window focused, no other view holding the input, no key being bound, no name entry, no text field focused.</summary>
        private static bool ReadKey(GameHost host) =>
            host.Error.Length == 0 && FfxuKeys.PressedFree(host, FfxuAction.BugReport, allowPcMenu: true);

        private void OnDisable()
        {
            StopMeasuring();
            ReleasePendingShots();
            if (!_held && _box == null) return;
            Release();
            _state = State.Idle;
            _dumpBuilder = null;
            _dumpIndex = 0;
        }

        private void OnDestroy()
        {
            StopMeasuring();
            ReleasePendingShots();
            if (Instance == this) Instance = null;
        }

        private void ReleasePendingShots()
        {
            for (int i = _shots.Count - 1; i >= 0; i--)
            {
                var (_, texture, asked, _) = _shots[i];
                asked.TrySetResult(null);
                RenderTexture.ReleaseTemporary(texture);
            }
            _shots.Clear();
            DropMapRead();
        }

        private void DropMapRead()
        {
            if (!_mapRead.HasValue) return;
            _mapRead.Value.Done.TrySetResult(null);
            _mapRead = null;
        }

        // ---- open ---------------------------------------------------------------------------------------------------------

        /// <summary>
        /// The key: everything the report knows is read now, in this frame; the game is held; the box comes up two or three
        /// frames later, once the picture of this frame has been read back (<see cref="Update"/>). Nothing else waits for the
        /// key: the folder's name is chosen and the files written on a worker, and the room's map is drawn with the box up.
        /// </summary>
        private void Begin(GameHost host, FfxGame game)
        {
            long t0 = Stopwatch.GetTimestamp(), began = t0;
            _beganAt = Time.realtimeSinceStartupAsDouble;
            _data = Gather(host, game);
            _gatherMs = Ms(Stopwatch.GetTimestamp() - t0);
            _dumpBuilder = host.View.Current != null && GetComponent<StateOverlay>() != null ? new StringBuilder(64 * 1024) : null;
            _dumpIndex = 0;
            _quick = null;
            _map = null;
            _mapAsked = false;
            // the game as it is drawn in this frame: the picture is taken at the frame's end, and the box waits for its
            // read-back, so it is not in it
            _shotRead = false; _shotBlank = false; _shotTries = 0;
            _shot = Capture(true);
            long h = Stopwatch.GetTimestamp();
            _held = host.HoldPause(PauseOwner, true, out _);
            host.Capture(this, true);
            _holdMs = Ms(Stopwatch.GetTimestamp() - h);
            _state = State.Open;
            _showAt = Time.frameCount + 1;
            _shown = false;
            _stillMs = 0;
            var ui = UI.Ui.Instance;
            _lastSave = ui != null ? Task.Run(() => NewestSave(ui.SaveLibrary)) : null;
            StartMeasuring();
            _beginMs = Ms(Stopwatch.GetTimestamp() - began);
            Debug.Log($"ffx: report: opened from {_data!.Mode} ({_gatherMs:F2} ms of main-thread work: the place's name {_placeMs:F2}, " +
                $"the actors {_actorsMs:F2}, the snapshot dump {_dumpMs:F2}; the hold {_holdMs:F2})");
        }

        /// <summary>Once the game is up: the report's settings lines are made once, in the game's first frames (which are
        /// long anyway), so the key's frame does not compile them (<see cref="Describe"/>).</summary>
        private static bool _described;
        private static void Warm(FfxGame game)
        {
            if (!_described) { _described = true; _ = Describe(game); }
            Instance?.WarmBox();
        }

        /// <summary>
        /// The box is built and its field focused here, while the game loads its first room, and not when the key first comes: a
        /// text field's first focus is the costly one on a desktop, where it starts the input method (56 ms in the UI Toolkit's
        /// panel update on test-box; 3 on the headless box), and building the box is most of the rest of a first open's work. The box
        /// stays off screen (it is moved by translate, so it is laid out); the field has the focus for two panel updates, and what
        /// had it gets it back. Until the overlay is there this is asked again each frame; after <see cref="WarmFrames"/> frames
        /// without one the box is built at the key, as before.
        /// </summary>
        private void WarmBox()
        {
            int frame = Time.frameCount;
            if (_warmBegan < 0) _warmBegan = frame;
            if (_box == null && !Build())
            {
                if (frame - _warmBegan >= WarmFrames) _warmed = true;
                return;
            }
            _warmed = true;
            _warmFocus = _input!.panel.focusController.focusedElement;
            SetInputFocusable(true);
            _input.Focus();
            _warmUntil = frame + 2;
        }

        private void EndWarm()
        {
            _warmUntil = -1;
            if (_state != State.Idle) return; // the key came in the warm-up's two frames: the box has the field now
            var had = _warmFocus;
            _warmFocus = null;
            _input!.Blur();
            SetInputFocusable(false);
            if (had is VisualElement { panel: not null }) had.Focus(); // still in its panel: it gets the focus back
        }

        /// <summary>
        /// The box stays built off screen between reports (moved by translate, so still laid out and focusable). Its
        /// field takes focus only while the box warms up or is open: otherwise an arrow key's navigation moved the focus
        /// into the hidden field, where it stayed, and every FFXU hotkey and click-to-move's hover and click were refused
        /// as typing (<see cref="FfxuKeys.TextFieldFocused"/>) until a click blurred it.
        /// </summary>
        private void SetInputFocusable(bool focusable) => FfxuKeys.SetInputFocusable(_input, focusable);

        /// <summary>Everything but the text, the snapshot (dumped across frames while paused) and the saves.</summary>
        private BugReportData Gather(GameHost host, FfxGame game)
        {
            _placeMs = _actorsMs = _dumpMs = 0;
            var ui = UI.Ui.Instance;
            var d = Describe(game);
            if (host.View.Current is not { } s)
            {
                d.Mode = "no game state yet";
                d.Battle = "unknown";
                return d;
            }
            var w = s.World;
            var minimap = UserSettings.Current.Minimap;
            bool battle = w.Battle;
            long n0 = Stopwatch.GetTimestamp();
            string place = ui?.PlaceNow(game, s) ?? "";
            _placeMs = Ms(Stopwatch.GetTimestamp() - n0);
            if (place.Length == 0 && RoomMap.MapView.Instance is { } map) place = map.CatalogueName;
            d.Level = w.Level ?? "";
            d.Map = w.Map;
            d.PlaceIndex = game.SavePlace;
            d.Named = place.Length != 0;
            SetPlace(d, place);
            d.Mode = battle ? "a battle"
                : s.Menus.MainMask != 0 || s.Menus.SaveState != 0 || s.SphereGrid.Open ? "a game menu"
                : Media.MovieView.Instance is { IsActive: true } ? "a movie"
                : w.PlayerControl ? "the field (the player has control)" : "a cutscene or an event (the game has control)";
            d.Settings.Add($"minimap {(minimap.Enabled ? "on" : "off")}, its markers {(minimap.Markers ? "on" : "off")}; speed level {s.Boosters.SpeedLevel}, " +
                $"supercharge {(s.Boosters.Powerup ? "on" : "off")}, auto battle {(s.Boosters.AutoBattle ? "on" : "off")}");
            long a0 = Stopwatch.GetTimestamp();
            var actors = host.View.Actors();
            _actorsMs = Ms(Stopwatch.GetTimestamp() - a0);
            for (int i = 0; i < actors.Count; i++)
            {
                var a = actors[i].Actor;
                if (!a.Player) continue;
                var p = GameStateView.FieldPoint(actors[i].Root.Origin);
                d.Leader = $"{a.Model} at ({F(p.x)}, {F(p.y)}, {F(p.z)}) in field space, facing {F(a.Yaw * Mathf.Rad2Deg)}°";
                break;
            }
            var drawn = StateView3D.ClassicCamera;
            string drawnText = drawn != null
                ? $"at ({F(drawn.transform.position.x)}, {F(drawn.transform.position.y)}, {F(drawn.transform.position.z)}) in scene space, turned " +
                  $"({F(drawn.transform.eulerAngles.x)}, {F(drawn.transform.eulerAngles.y)}, {F(drawn.transform.eulerAngles.z)})°"
                : "none";
            string channel = "unknown";
            if (s.Camera is { } cam)
                channel = $"eye ({F(cam.Eye.x)}, {F(cam.Eye.y)}, {F(cam.Eye.z)}), looking at ({F(cam.Target.x)}, {F(cam.Target.y)}, {F(cam.Target.z)}) in field space, " +
                    $"a vertical field of view of {F(cam.FovY * Mathf.Rad2Deg)}°";
            d.Camera = $"mode {Cameras.CameraModes.Asked}; the camera drawn: {drawnText}; the game's camera channel: {channel}";
            d.Battle = battle ? BattleText(s) : "none";
            if (d.Leader.Length == 0) d.Leader = "none found in the snapshot";
            return d;
        }

        private void TickSnapshotDump(GameHost host, double budgetMs = DumpBudgetMs)
        {
            if (_dumpBuilder == null || _data == null || host.View.Current is not { } s) return;
            var overlay = GetComponent<StateOverlay>();
            if (overlay == null) { _dumpBuilder = null; return; }
            var sections = StateOverlay.SnapshotSections;
            long began = Stopwatch.GetTimestamp();
            while (_dumpIndex < sections.Length)
            {
                overlay.DumpSection(_dumpBuilder, s, sections[_dumpIndex++], SnapshotLines);
                if (budgetMs > 0 && Ms(Stopwatch.GetTimestamp() - began) >= budgetMs) break;
            }
            _dumpMs += Ms(Stopwatch.GetTimestamp() - began);
            if (_dumpIndex >= sections.Length)
            {
                _data.Snapshot = _dumpBuilder.ToString();
                _dumpBuilder = null;
            }
        }

        /// <summary>A report with its build, its look, the game speed and the settings it names. It is made once more when
        /// the game is up (<see cref="Warm"/>): Mono compiles all of this at the first call (8 ms on the test machine),
        /// and that is not to be the key's frame's.</summary>
        private static BugReportData Describe(FfxGame game)
        {
            var prefs = UserSettings.Current;
            bool classic = Looks.LiveLook.Classic;
            var d = new BugReportData { Time = DateTime.Now, Build = BuildInfo.Describe(), Look = classic ? "Classic" : "Remastered" };
            d.Speed = game.Speed.ToString("G", CultureInfo.InvariantCulture) + "×";
            d.Settings.Add($"look {(classic ? "Classic" : "Remastered")}; text language {(prefs.TextLanguage.Length == 0 ? "the game's default" : prefs.TextLanguage)}, " +
                $"voice language {(prefs.VoiceLanguage.Length == 0 ? "the game's default" : prefs.VoiceLanguage)}");
            d.Settings.Add($"UI scale {prefs.UiScale.ToString("0.00", CultureInfo.InvariantCulture)}, render scale {prefs.RenderScale.ToString("0.00", CultureInfo.InvariantCulture)}, " +
                $"upscaler {prefs.Upscaler}, anti-aliasing {prefs.AntiAliasingVersion}; window {Screen.width}×{Screen.height}, {Screen.fullScreenMode}");
            d.Settings.Add($"camera mode {Cameras.CameraModes.Asked}; click to move {(prefs.ClickToMove ? "on" : "off")}");
            d.Settings.Add($"anywhere saves {(prefs.AnywhereSaves ? "on" : "off")} ({prefs.QuickSlots} quick slots); Lua mods {(prefs.Mods ? "on" : "off")}" +
                (prefs.EnabledMods.Length != 0 ? ": " + string.Join(", ", prefs.EnabledMods) : ""));
            d.Settings.Add($"{SystemInfo.graphicsDeviceName}; Unity {Application.unityVersion}; {Application.platform}");
            return d;
        }

        /// <summary>
        /// Where the player was in the key's frame, in the report's two forms: its one line, and where that comes from.
        /// Always the room of that frame (<see cref="BugReportData.Map"/>, <see cref="BugReportData.Level"/>): the game
        /// can leave a room while the box is up (an event's jump that was in flight), and a name that was still being
        /// read is read for the place of that frame.
        /// </summary>
        private static void SetPlace(BugReportData d, string place)
        {
            d.PlaceName = PauseInfo.Where(place, d.Map, d.Level);
            d.PlaceDetail = PauseInfo.Detail(place, d.Level);
        }

        /// <summary>
        /// A picture of the screen as this frame draws it, as PNG on a task: the frame is copied into a render texture at
        /// its end and read back from there in the next frame, then encoded on a worker. Unity's own CaptureScreenshot has
        /// the main thread wait for the picture (30 ms at 1920×1080 on the test box); this has it do nothing of that. The
        /// task ends with null when the graphics API gives no asynchronous read-back or the picture did not arrive.
        /// <paramref name="before"/>: the picture of the frame before the box, whose read-back says whether it is dark
        /// (<see cref="Blank"/>).
        /// </summary>
        private Task<byte[]?> Capture(bool before = false)
        {
            var asked = new TaskCompletionSource<byte[]?>(TaskCreationOptions.RunContinuationsAsynchronously);
            if (!SystemInfo.supportsAsyncGPUReadback) { asked.SetResult(null); return asked.Task; }
            var texture = RenderTexture.GetTemporary(Screen.width, Screen.height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            ScreenCapture.CaptureScreenshotIntoRenderTexture(texture);
            _shots.Add((Time.frameCount, texture, asked, before));
            return asked.Task;
        }

        /// <summary>The frame after a picture was asked for: it is in its render texture now, and is read back.</summary>
        private void ReadShots()
        {
            for (int i = _shots.Count - 1; i >= 0; i--)
            {
                var (frame, texture, asked, before) = _shots[i];
                if (Time.frameCount <= frame) continue;
                _shots.RemoveAt(i);
                if (asked.Task.IsCompleted) { RenderTexture.ReleaseTemporary(texture); continue; } // dropped on the way (Esc)
                int width = texture.width, height = texture.height;
                bool flip = SystemInfo.graphicsUVStartsAtTop;
                AsyncGPUReadback.Request(texture, 0, TextureFormat.RGBA32, result =>
                {
                    RenderTexture.ReleaseTemporary(texture);
                    bool current = before && asked.Task == _shot; // the picture of the frame before the box still waited for
                    if (result.hasError) { if (current) _shotRead = true; asked.TrySetResult(null); return; }
                    var data = result.GetData<byte>();
                    if (current) { _shotBlank = Blank(data); _shotRead = true; }
                    // Lane B129: copy into unmanaged NativeArray so a 1920x1080 capture (~8.3 MB) never allocates on
                    // the managed Boehm GC heap on the main thread (which could trigger a 15-25 ms stop-the-world pause).
                    var copy = new NativeArray<byte>(data.Length, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
                    NativeArray<byte>.Copy(data, copy);
                    _ = Task.Run(() =>
                    {
                        byte[]? png = null;
                        try { png = PrepareAndEncodePng(copy, width, height, flip); }
                        catch (Exception error) { Debug.LogWarning($"ffx: report: a picture was not encoded ({error.Message})"); }
                        finally { copy.Dispose(); }
                        asked.TrySetResult(png);
                    });
                });
            }
        }

        /// <summary>
        /// Whether a picture that was read back is all dark: the mean of its red, green and blue over about 4096 samples is
        /// under 4 (of 255). A read-back does come back all black where nothing on screen is (lane B64, a hidden display).
        /// </summary>
        internal static bool Blank(NativeArray<byte> rgba)
        {
            int step = Math.Max(4, rgba.Length / 4096 / 4 * 4);
            long sum = 0; int n = 0;
            for (int i = 0; i + 2 < rgba.Length; i += step) { sum += rgba[i] + rgba[i + 1] + rgba[i + 2]; n++; }
            return n == 0 || sum < 12L * n;
        }

        /// <summary>The report's picture, asked for and not wanted after all (Esc): it is not read back.</summary>
        private void DropShot()
        {
            foreach (var shot in _shots) if (shot.Asked.Task == _shot) shot.Asked.TrySetResult(null);
            _shot = null;
        }

        /// <summary>The monsters, the party, whose command window is open (whose turn it is) and every battler's turn counter.</summary>
        private static string BattleText(Snapshot s)
        {
            var monsters = new StringBuilder();
            var party = new StringBuilder();
            var b = s.Battlers;
            for (int i = 0; i < b.Count; i++)
            {
                var x = b[i];
                if (!x.Exists && !x.Dead) continue;
                string one = $"#{x.Index} {x.Hp}/{x.MaxHp} HP" + (x.Dead ? " (KO)" : "");
                var into = x.Index >= 0x14 ? monsters : party;
                if (into.Length != 0) into.Append(", ");
                into.Append(one);
            }
            string turn = s.Menus.BattleWindow != 0
                ? $"battler #{s.Menus.BattleCharacter}'s turn: its command window is open (depth {s.Menus.BattleDepth}, {s.Menus.BattleIds.Length / 2} rows)"
                : "no command window is open (an animation, or a monster's turn)";
            return $"up; monsters [{monsters}], party [{party}]; {turn}";
        }

        private static string F(float v) => v.ToString("F1", CultureInfo.InvariantCulture);
        private static double Ms(long ticks) => ticks * 1000d / Stopwatch.Frequency;

        /// <summary>
        /// The room map still, drawn now and queued for asynchronous GPU read-back on the next frame (<see cref="ReadMap"/>),
        /// then encoded as PNG on a worker; null (the task, and its result) when the room has no map (a 2D room, a battle).
        /// </summary>
        private Task<byte[]?>? MapPicture()
        {
            // At the rail's own size when it is known (it is from the first frame on): the Esc menu's rail keeps the
            // still's targets at that size, so none are made here, and the rail's still is still where it was.
            var (across, down) = RoomMap.MapView.StillSize?.Invoke() ?? (0, 0);
            if (across < 8 || down < 8) (across, down) = (MapWidth, MapWidth * 9 / 16);
            var map = RoomMap.MapView.Instance?.DrawStill(across, down, UI.Ui.Instance?.PanelScale ?? 1f);
            if (map == null) return null;
            var done = new TaskCompletionSource<byte[]?>(TaskCreationOptions.RunContinuationsAsynchronously);
            if (!SystemInfo.supportsAsyncGPUReadback) { done.SetResult(null); return done.Task; }
            DropMapRead();
            _mapRead = (Time.frameCount, map, done);
            return done.Task;
        }

        /// <summary>Lane B129: the frame after <see cref="MapPicture"/> drew the room map still, requests its GPU read-back.</summary>
        private void ReadMap()
        {
            if (!_mapRead.HasValue) return;
            var (frame, map, done) = _mapRead.Value;
            if (!ReadyForReadback(frame, Time.frameCount)) return;
            _mapRead = null;
            if (done.Task.IsCompleted || map == null || !map.IsCreated())
            {
                done.TrySetResult(null);
                return;
            }
            int width = map.width, height = map.height;
            AsyncGPUReadback.Request(map, 0, TextureFormat.RGBA32, result =>
            {
                if (result.hasError) { done.TrySetResult(null); return; }
                var data = result.GetData<byte>();
                var copy = new NativeArray<byte>(data.Length, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
                NativeArray<byte>.Copy(data, copy);
                _ = Task.Run(() =>
                {
                    byte[]? png = null;
                    try { png = PrepareAndEncodePng(copy, width, height, flip: false); }
                    catch (Exception error) { Debug.LogWarning($"ffx: report: the room map was not encoded ({error.Message})"); }
                    finally { copy.Dispose(); }
                    done.TrySetResult(png);
                });
            });
        }

        /// <summary>
        /// Lane B129: flips rows in-place when <paramref name="flip"/> is true (Vulkan/D3D top-down capture vs PNG
        /// bottom-up), forces opaque alpha, and PNG-encodes from unmanaged memory on a worker thread without touching
        /// the managed GC heap for the full RGBA frame buffer.
        /// </summary>
        internal static byte[] PrepareAndEncodePng(NativeArray<byte> pixels, int width, int height, bool flip)
        {
            if (flip && height > 1)
            {
                int row = width * 4;
                var scratch = new byte[row];
                int half = height / 2;
                for (int y = 0; y < half; y++)
                {
                    int top = y * row;
                    int bottom = (height - 1 - y) * row;
                    NativeArray<byte>.Copy(pixels, top, scratch, 0, row);
                    NativeArray<byte>.Copy(pixels, bottom, pixels, top, row);
                    NativeArray<byte>.Copy(scratch, 0, pixels, bottom, row);
                }
            }
            for (int j = 3; j < pixels.Length; j += 4) pixels[j] = 255;
            using var encoded = ImageConversion.EncodeNativeArrayToPNG(
                pixels, UnityEngine.Experimental.Rendering.GraphicsFormat.R8G8B8A8_UNorm, (uint)width, (uint)height);
            return encoded.ToArray();
        }

        private void Show()
        {
            long t0 = Stopwatch.GetTimestamp();
            if (_box == null && !Build()) { Cancel(); return; }
            if (UI.Ui.Instance?.Pause?.Layer is { } menu) UI.UiOrder.Settle(menu);
            _shown = true;
            _boxAt = Time.frameCount;
            Stage("box");
            OptionsPanel.Move(_layer!, true);
            _layer!.pickingMode = PickingMode.Position;
            _input!.SetValueWithoutNotify("");
            SetInputFocusable(true);
            _input.Focus();
            _boxMs = Ms(Stopwatch.GetTimestamp() - t0);
        }

        private bool Build()
        {
            var ui = UI.Ui.Instance;
            if (ui == null || ui.OverlayRoot is not { } root) return false;
            var style = Resources.Load<StyleSheet>("pc-menu");
            _layer = new VisualElement { name = "pc-report-layer", pickingMode = PickingMode.Ignore };
            _layer.AddToClassList("pc-report-layer");
            if (style != null) _layer.styleSheets.Add(style);
            _layer.usageHints = UsageHints.DynamicTransform;
            UI.UiOrder.AddFront(root, _layer); // lane B123: a front layer, never moved behind
            _box = Ui.Panel(_layer, "pc-report", 540);
            _box.AddToClassList("pc-report");
            _box.pickingMode = PickingMode.Position;
            _box.usageHints = UsageHints.DynamicTransform;
            Ui.Label(_box, "pc-report-title", "Bug report");
            Ui.Label(_box, "pc-report-note", "What is wrong? The report keeps a screenshot of the game as it was, the room's map, the game state and your saves.");
            _input = new TextField { name = "pc-report-input", multiline = true, isDelayed = false };
            _input.AddToClassList("pc-report-input");
            _input.style.height = 116;
            _input.RegisterCallback<KeyDownEvent>(BoxKeys, TrickleDown.TrickleDown);
            _box.Add(_input);
            SetInputFocusable(false);
            Ui.Label(_box, "pc-report-help", "[Ctrl+Enter] Save report      [Esc] Cancel");
            OptionsPanel.Move(_layer, false);
            return true;
        }

        /// <summary>In the box's own field: Ctrl+Enter files the report and is not typed (Enter alone is a new line), and Esc
        /// cancels. The box also reads the keys itself each frame (<see cref="Update"/>), for when the field lost its focus.</summary>
        private void BoxKeys(KeyDownEvent e)
        {
            if (e.keyCode == KeyCode.Return || e.keyCode == KeyCode.KeypadEnter)
            {
                if (!e.ctrlKey && !e.commandKey) return;
                e.PreventDefault(); e.StopPropagation();
                Submit();
            }
            else if (e.keyCode == KeyCode.Escape) { e.PreventDefault(); e.StopPropagation(); Cancel(); }
        }

        // ---- close --------------------------------------------------------------------------------------------------------

        /// <summary>Ctrl+Enter: the box goes, the game runs again, and the report is written on a worker.</summary>
        private void Submit()
        {
            long t0 = Stopwatch.GetTimestamp();
            var d = _data;
            if (_state != State.Open || d == null) return;
            d.Text = _input?.text.Trim() ?? "";
            if (GameHost.Instance is { } dumpHost) TickSnapshotDump(dumpHost, 0);
            Stage("submit");
            Release();
            var ui = UI.Ui.Instance;
            var game = GameHost.Instance?.Game;
            if (ui == null || game == null) d.QuickSave = "not made: the game stopped";
            else if (ui.QuickSaveForReport(game, out string reason) is { } quick) { _quick = quick; d.QuickSave = "made"; }
            else d.QuickSave = "not made: " + reason;
            _submitMs = Ms(Stopwatch.GetTimestamp() - t0);
            _state = State.Writing;
            _ = FinishAsync();
        }

        /// <summary>Esc: the box goes, the game runs again, and the folder of this report (its screenshot) is removed.</summary>
        private void Cancel()
        {
            if (_state != State.Open) return;
            Release();
            StopMeasuring();
            _state = State.Idle;
            _data = null;
            _dumpBuilder = null;
            _dumpIndex = 0;
            if (_selfTest != 0) { Fail("the box was cancelled"); return; }
            DropShot(); // the folder is made only when the report is written: nothing is on disk yet
            DropMapRead();
            Debug.Log("ffx: report: cancelled; nothing is kept");
        }

        private void Release()
        {
            if (_layer != null)
            {
                OptionsPanel.Move(_layer, false);
                _layer.pickingMode = PickingMode.Ignore;
            }
            _input?.Blur();
            SetInputFocusable(false);
            if (GameHost.Instance is { } host)
            {
                if (_held) host.HoldPause(PauseOwner, false);
                host.Capture(this, false);
                // Keep Enter (from Ctrl+Enter) or Esc held at close from firing Confirm/Cancel in the game on the next frame.
                GameInput.BlockHeldInput();
            }
            _held = false;
            _shieldUntil = Time.frameCount + 1;
        }

        private async Task FinishAsync()
        {
            var d = _data;
            if (d == null) return;
            string folder = await Task.Run(() => NewFolder(d)); // nothing is made until the report is written
            string? error = null;
            try
            {
                SaveEntry? quick = null;
                if (_quick != null)
                {
                    var (ok, entry) = await Wait(_quick, QuickSaveSeconds);
                    quick = ok ? entry : null;
                    d.QuickSave = quick == null
                        ? "not made: the save was refused or did not finish (the game's own notice said why)"
                        : $"made: {SaveName(quick)} (a copy is in {BugReportFiles.QuickSaveFolderLabel})";
                }
                (string File, string Thumbnail, string Text)? last = null;
                if (_lastSave != null) { var (ok, value) = await Wait(_lastSave, FileSeconds); last = ok ? value : null; }
                d.LastSave = last == null ? "none found in the data folder"
                    : last.Value.Text + $" (a copy is in {BugReportFiles.LastSaveFolderLabel})";
                byte[]? map = null;
                if (_map != null)
                {
                    var (ok, png) = await Wait(_map, FileSeconds);
                    map = ok ? png : null;
                    if (map == null) d.MapMissing = "the room has a map, but its picture did not arrive";
                }
                d.HasMap = map != null;
                byte[]? shot = null;
                if (folder.Length != 0 && _shot != null) { var (ok, png) = await Wait(_shot, FileSeconds); shot = ok ? png : null; }
                d.HasScreenshot = shot != null;
                d.ScreenshotBlank = shot != null && _shotBlank;
                if (!d.Named && GameHost.Instance is { Game: { } again, View: { Current: { } now } } && UI.Ui.Instance is { } ui)
                {
                    // the place's name was still being read in the key's frame: it has come by now, and is read for the
                    // place of that frame, not for the room the game may be in now
                    string place = ui.PlaceName(again, d.PlaceIndex, MessageView.LanguageCode(now.World.Language));
                    if (place.Length != 0) { d.Named = true; SetPlace(d, place); }
                }
                var copies = new List<(string Subfolder, string Path)>(6);
                if (quick != null) AddSave(copies, BugReportFiles.QuickSaveFolder, quick.File, quick.Thumbnail);
                if (last != null) AddSave(copies, BugReportFiles.LastSaveFolder, last.Value.File, last.Value.Thumbnail);
                string log = Application.consoleLogPath;
                error = await Task.Run(() => BugReportFiles.Write(folder, d, copies, shot, log, map));
            }
            catch (Exception exception) { error = exception.Message; }
            Done(folder, error);
        }

        /// <summary>The report's folder under the data folder; "" when its name could not be chosen.</summary>
        private static string NewFolder(BugReportData d)
        {
            try { return BugReportFiles.NewFolder(Paths.Data, d.Time, d.Level); }
            catch (IOException) { return ""; }
            catch (UnauthorizedAccessException) { return ""; }
        }

        private void Done(string folder, string? error)
        {
            long t0 = Stopwatch.GetTimestamp();
            Stage("toast");
            LastFolder = folder;
            LastError = error ?? "";
            string shown = folder.Length == 0 ? "(no folder could be made)" : BugReportFiles.Shown(Paths.Data, folder);
            if (error == null)
            {
                Debug.Log($"ffx: report: saved {shown} ({string.Join(", ", _data?.Files ?? new List<string>())})");
                UI.Ui.Instance?.Notice("Report saved: " + shown);
            }
            else
            {
                Debug.LogError($"ffx: report: {shown} could not be finished: {error}");
                UI.Ui.Instance?.Notice("The report could not be saved: " + error);
            }
            _doneMs = Ms(Stopwatch.GetTimestamp() - t0);
            StopMeasuring();
            _state = State.Idle;
            if (_selfTest != 0) SelfTestDone();
        }

        private static void AddSave(List<(string Subfolder, string Path)> copies, string subfolder, string file, string thumbnail)
        {
            if (string.IsNullOrEmpty(file)) return;
            copies.Add((subfolder, file));
            copies.Add((subfolder, file + ".json"));
            // Quick saves keep their JSON sidecar as save.json beside ffx_001 rather than ffx_001.json.
            if (Path.GetDirectoryName(file) is { Length: > 0 } dir) copies.Add((subfolder, Path.Combine(dir, "save.json")));
            if (!string.IsNullOrEmpty(thumbnail)) copies.Add((subfolder, thumbnail));
        }

        private static string SaveName(SaveEntry entry) =>
            entry.ShortName.Length != 0 ? entry.ShortName : entry.Label.Length != 0 ? entry.Label : Path.GetFileName(entry.File);

        /// <summary>
        /// The save file in the data folder that was written last (the autosaves, the numbered slots and the quick saves of
        /// both books). On a worker, before the report's own quick save is made.
        /// </summary>
        private static (string File, string Thumbnail, string Text)? NewestSave(SaveLibrary library)
        {
            try
            {
                (string, string, string)? best = null;
                long bestTicks = 0;
                var now = DateTime.UtcNow;
                foreach (var entry in library.Read())
                {
                    if (entry.Damaged || string.IsNullOrEmpty(entry.File) || !File.Exists(entry.File)) continue;
                    long ticks = File.GetLastWriteTimeUtc(entry.File).Ticks;
                    if (best != null && ticks <= bestTicks) continue;
                    bestTicks = ticks;
                    string label = entry.ShortName.Length != 0 ? $" {entry.ShortName}" : entry.Label.Length != 0 ? $" \"{entry.Label}\"" : "";
                    best = (entry.File, entry.Thumbnail,
                        $"{Path.GetFileName(entry.File)}{label} in the {(entry.Classic ? "classic" : "Anywhere")} book, written {Ago(now - new DateTime(ticks, DateTimeKind.Utc))}");
                }
                return best;
            }
            catch (Exception exception)
            {
                Debug.LogWarning($"ffx: report: the last save was not found ({exception.Message})");
                return null;
            }
        }

        private static string Ago(TimeSpan age)
        {
            if (age.TotalMinutes < 1) return "under a minute ago";
                if (age.TotalMinutes < 90) return $"{(int)age.TotalMinutes} min ago";
                if (age.TotalHours < 48) return $"{(int)age.TotalHours} h ago";
                return $"{(int)age.TotalDays} days ago";
        }

        private static async Task<(bool Ok, T Value)> Wait<T>(Task<T> task, double seconds)
        {
            var finished = await Task.WhenAny(task, Task.Delay(TimeSpan.FromSeconds(seconds)));
            return ReferenceEquals(finished, task) ? (true, await task) : (false, default!);
        }

        // ---- the costs ----------------------------------------------------------------------------------------------------

        private void StartMeasuring()
        {
            if (_measuring) StopMeasuring();
            _work.Clear(); _renderTimes.Clear(); _gpuTimes.Clear(); _heavy.Clear(); _stages.Clear();
            _keyFrameMs = -1; _longestMs = 0; _longestAt = 0;
            _keyFrame = Time.frameCount;
            _main = ProfilerRecorder.StartNew(ProfilerCategory.Internal, "Main Thread");
            _present = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Gfx.WaitForPresentOnGfxThread");
            _fps = ProfilerRecorder.StartNew(ProfilerCategory.Internal, "WaitForTargetFPS");
            _render = ProfilerRecorder.StartNew(ProfilerCategory.Render, "CPU Render Thread Frame Time");
            _gpu = ProfilerRecorder.StartNew(ProfilerCategory.Render, "GPU Frame Time");
            _measuring = true;
        }

        /// <summary>One frame's figures (the profiler's are the last frame's): the main thread's work without its waits.</summary>
        private void Sample()
        {
            if (_main.Valid && _main.LastValue > 0)
            {
                double work = _main.LastValue * 1e-6;
                if (_present.Valid && _present.LastValue > 0) work -= _present.LastValue * 1e-6;
                if (_fps.Valid && _fps.LastValue > 0) work -= _fps.LastValue * 1e-6;
                work = Math.Max(0, work);
                _work.Add(work);
                if (work > _longestMs) { _longestMs = work; _longestAt = Time.frameCount - 1 - _keyFrame; }
                if (work > HeavyMs) _heavy.Add("+" + (Time.frameCount - 1 - _keyFrame) + ": " + work.ToString("F0", CultureInfo.InvariantCulture));
                if (_keyFrameMs < 0) _keyFrameMs = work;
            }
            if (_render.Valid && _render.LastValue > 0) _renderTimes.Add(_render.LastValue * 1e-6);
            if (_gpu.Valid && _gpu.LastValue > 0) _gpuTimes.Add(_gpu.LastValue * 1e-6);
        }

        private void StopMeasuring()
        {
            if (!_measuring) return;
            _measuring = false;
            _main.Dispose(); _present.Dispose(); _fps.Dispose(); _render.Dispose(); _gpu.Dispose();
            LastCosts = new Costs(_gatherMs, _dumpMs, Math.Max(_keyFrameMs, 0), _boxMs, _submitMs, _doneMs,
                _work, _renderTimes, _gpuTimes, (Time.realtimeSinceStartupAsDouble - _beganAt) * 1000, _beginMs,
                string.Join(", ", _heavy), string.Join(", ", _stages),
                string.Format(CultureInfo.InvariantCulture, "the place's name {0:F2}, the actors {1:F2}, the snapshot dump {2:F2}, the hold {3:F2}; the room's map, drawn once the box is up, {4:F2}; the longest frame +{5} ({6:F2} ms)",
                    _placeMs, _actorsMs, _dumpMs, _holdMs, _stillMs, _longestAt, _longestMs));
        }

        // ---- the self-check -----------------------------------------------------------------------------------------------

        /// <summary>
        /// <c>--selftest-bug-report [--bug-report-when=field|battle|menu|cutscene] [--battle=F,G,N] [--bug-report-text=…]</c>: opens the box
        /// where asked, types the text, files the report as the player would, and ends the run with PASS or FAIL.
        /// </summary>
        private void SelfTest(GameHost host, FfxGame game)
        {
            var s = host.View.Current;
            if (s == null) { if (TimedOut()) Fail("no game state"); return; }
            double now = Time.realtimeSinceStartupAsDouble;
            if (Field(s) && _fieldAt == 0) _fieldAt = now;
            if (_testWhen != "cutscene" && (_fieldAt == 0 || now - _fieldAt < SettleSeconds)) return; // the look's set-up first
            // the field's report keeps the room's map, and an automated run reads the room only when asked
            // the field's report keeps the room's map, and the cutscene's key waits for the room: both read the room only when asked
            var map = RoomMap.MapView.Instance;
            bool room = map == null || map.RoomReady || (_testWhen != "field" && _testWhen != "cutscene" && _testWhen != "menu");
            if (!room) map!.WantRoom();
            bool ready = room;
            switch (_testWhen)
            {
                case "battle":
                    // asked for as the other self-checks do (--battle=FIELD,GROUP,FORMATION; the default is Besaid's
                    // ordinary battle, 3,0,0: 8,0,4 is Yuna's scripted one, whose command window waits on its intro);
                    // the report waits for the command menu
                    if (s.World.Battle)
                    {
                        if (_battleAt == 0) _battleAt = now;
                        ready &= s.Menus.BattleIds.Length >= 2 && now - _battleAt > 2;
                    }
                    else
                    {
                        ready = false;
                        if (!_battleAsked && s.World.PlayerControl && !s.World.MapChange && !s.World.SceneLoading)
                        {
                            _battleAsked = true;
                            string[] parts = (GameSettings.Arg("battle") ?? "3,0,0").Split(',');
                            if (parts.Length != 3 || !int.TryParse(parts[0], out int f) || !int.TryParse(parts[1], out int g)
                                || !int.TryParse(parts[2], out int n) || !game.RequestBattle(f, g, n))
                            { Fail("the battle could not be asked for (use --battle=FIELD,GROUP,FORMATION)"); return; }
                            Debug.Log($"ffx: selftest: bug report: battle {f},{g},{n} asked for");
                        }
                    }
                    break;
                case "menu":
                    ready &= s.Menus.MainMask != 0;
                    // half a second after the game said the menu is open: it is drawn then, as it is when a player presses
                    // the key (the key's picture is of the frame before the box, the menu in it)
                    if (s.Menus.MainMask != 0)
                    {
                        if (_menuAt == 0) _menuAt = now;
                        ready &= now - _menuAt > .5;
                    }
                    // the game's field menu (Triangle), asked for once the field has the player's control (a tap before is
                    // dropped), and again two seconds later while it has not come
                    if (s.Menus.MainMask == 0 && _testTaps < 4 && now >= _nextTap && Field(s) && !host.Captured)
                    {
                        host.TapUpdates(GameInput.TriangleAction, 2);
                        _testTaps++;
                        _nextTap = now + 2;
                    }
                    if (!ready && TimedOut())
                        Fail($"the menu never came ({_testTaps} taps, the player's control {s.World.PlayerControl}, captured {host.Captured})");
                    break;
                case "cutscene":
                    // a cutscene a player watches and could report: not while the game changes rooms or shows its title screens
                    // (the developer saves' first seconds), and two seconds after the room's map is in (the first second of a
                    // cutscene's room can be black: a report's picture came back all dark then)
                    ready &= !s.World.PlayerControl && !s.World.Battle && !NoPicture(s) && s.World.Level.Length > 0
                        && Time.realtimeSinceStartupAsDouble - _startedAt > 3;
                    if (ready && _cutsceneAt == 0) _cutsceneAt = now;
                    ready &= _cutsceneAt != 0 && now - _cutsceneAt > 2;
                    break;
                default:
                    ready &= s.World.PlayerControl && !s.World.Battle && !s.World.MapChange && !s.World.SceneLoading;
                    break;
            }
            if (!ready) { if (TimedOut()) Fail($"the {_testWhen} never came (battle {s.World.Battle}, the player's control {s.World.PlayerControl}, captured {host.Captured})"); return; }
            Debug.Log($"ffx: selftest: bug report: filing from {_testWhen} at map {s.World.Map} {s.World.Level}");
            Begin(host, game);
            _testStage = 1;
            _testAt = Time.realtimeSinceStartupAsDouble + .7;
        }

        /// <summary>The field with the player's control, out of a room change: where the game takes the menu key.</summary>
        private static bool Field(Snapshot s) =>
            s.World.PlayerControl && !s.World.Battle && !s.World.MapChange && !s.World.SceneLoading;

        private void SelfTestOpen()
        {
            double now = Time.realtimeSinceStartupAsDouble;
            if (_testStage == 1 && now >= _testAt)
            {
                Stage("box shot");
                _boxShot = Capture();
                _input!.SetValueWithoutNotify(_testText);
                _testStage = 2;
                _testAt = now + 1.2;
            }
            else if (_testStage == 2 && now >= _testAt) Submit();
        }

        private bool TimedOut() => Time.realtimeSinceStartupAsDouble - _startedAt > TimeoutSeconds;

        private void SelfTestDone()
        {
            if (_boxShot is { IsCompletedSuccessfully: true } box && box.Result != null)
            {
                try { File.WriteAllBytes(Path.Combine(Paths.Data, $"bug-report-box-{_testWhen}.png"), box.Result); }
                catch (IOException) { }
            }
            _boxShot = null;
            var d = _data;
            bool ok = LastError.Length == 0 && d != null && d.HasScreenshot;
            string why = "";
            if (!ok) why = LastError.Length != 0 ? LastError : "a file is missing";
            else
            {
                string[] wanted = { BugReportFiles.MarkdownFile, BugReportFiles.ScreenshotFile, BugReportFiles.SnapshotFile };
                foreach (string file in wanted)
                    if (!File.Exists(Path.Combine(LastFolder, file))) { ok = false; why = $"{file} was not written"; goto End; }
                why = $"a report from {_testWhen} in {BugReportFiles.Shown(Paths.Data, LastFolder)}";
                // the field's room has its map (save 7 is a 3D room) and a battle has none; a cutscene's room may or may not
                // the field and the game's field menu have their room's map (save 7 is a 3D room), a battle has none; a cutscene's may not
                if (_testWhen != "cutscene" && d.HasMap != (_testWhen == "field" || _testWhen == "menu")) { ok = false; why += $" (map.png {(d.HasMap ? "there" : "missing")})"; }
                if (d.Text != _testText.Trim()) { ok = false; why += " (the text typed did not reach the report)"; }
                // the report names the room of the key's frame, whatever the game did while the box was up
                string room = PauseInfo.RoomCode(d.Map, d.Level);
                if (room.Length != 0 && !d.PlaceName.Contains(room)) { ok = false; why += $" (the place line names another room: {d.PlaceName})"; }
                // the field, a battle and a game menu are never a dark screen (a cutscene's fade can be)
                if (d.ScreenshotBlank && _testWhen != "cutscene") { ok = false; why += $" (the screenshot came back dark, taken {1 + _shotTries} times)"; }
            }
            End:
            var lines = new List<string>();
            if (Directory.Exists(LastFolder)) List(LastFolder, LastFolder, lines);
            string report = $"ffx: selftest: bug report: {BugReportFiles.Shown(Paths.Data, LastFolder)}" +
                (d == null ? "" : $"; place {d.PlaceName}; {d.Mode}; quick save {d.QuickSave}; last save {d.LastSave}; the screenshot dark {d.ScreenshotBlank}, taken {1 + _shotTries} times") +
                $"; files: {(lines.Count == 0 ? "none" : string.Join(", ", lines))}; {LastCosts.Line()}";
            if (ok) Debug.Log(report); else Debug.LogError(report);
            string line = $"ffx selftest: {(ok ? "PASS" : "FAIL")} (selftest-bug-report: {why})";
            if (ok) Debug.Log(line); else Debug.LogError(line);
            _selfTest = 0;
            enabled = false;
            Application.Quit(ok ? 0 : 1);
        }

        private static void List(string root, string folder, List<string> into)
        {
            foreach (var file in Directory.GetFiles(folder)) into.Add(Path.GetRelativePath(root, file).Replace('\\', '/'));
            foreach (var sub in Directory.GetDirectories(folder)) List(root, sub, into);
        }

        private void Fail(string why)
        {
            _selfTest = 0;
            Debug.LogError($"ffx selftest: FAIL (selftest-bug-report: {why})");
            enabled = false;
            Application.Quit(1);
        }
    }
}
