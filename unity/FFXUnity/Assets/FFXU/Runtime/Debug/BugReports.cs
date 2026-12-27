#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using FFXU.Api;
using FFXU.Interop;
using FFXU.Runtime.Allocation;
using FFXU.Runtime.Saves;
using FFXU.Runtime.UI;
using Unity.Profiling;
using Unity.Collections;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;
using UnityEngine.UIElements;
using Debug = UnityEngine.Debug; // with System.Diagnostics imported for Stopwatch
using KeptPng = FFXU.Runtime.UI.BugReportFiles.KeptPng; // a report's picture off the managed heap (lane B140)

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
        internal bool Shown => _state == State.Open && _shown;
        internal VisualElement? LayerForTest => _layer;
        internal string TypedText => _input?.text ?? "";
        /// <summary>The last report's folder ("" before the first one); <see cref="LastError"/> when a file could not be written.</summary>
        internal static bool AllowKeyForSelfTest;
        internal int ReportCount { get; private set; }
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
        private Task<KeptPng?>? _map;
        // Lane B129: map still read-back deferred to the frame after DrawStill (as ReadShots does), avoiding same-frame GPU flushes.
        private (int Frame, RenderTexture Texture, TaskCompletionSource<KeptPng?> Done)? _mapRead;
        internal static bool MapReadPending => Instance != null && Instance._mapRead.HasValue;
        /// <summary>Lane B129: an asynchronous GPU read-back is requested only on a frame after the target was drawn.</summary>
        internal static bool ReadyForReadback(int drawnFrame, int nowFrame) => nowFrame > drawnFrame;
        // pictures of the screen: each asked for in one frame (into a render texture) and read back in the next
        private readonly List<(int Frame, RenderTexture Texture, TaskCompletionSource<KeptPng?> Asked, bool Before, bool Warm)> _shots = new(2);
        /// <summary>Lane B140: whether this run's first picture, thrown away, was taken (<see cref="Capture"/>).</summary>
        private bool _shotWarmed;
        private Task<KeptPng?>? _shot, _boxShot;

        private VisualElement? _layer, _box, _titleRow, _note;
        private TextField? _input;

        // the self-check: --selftest-bug-report [--bug-report-when=field|battle|menu|cutscene] [--bug-report-text=...]
        private int _selfTest, _testStage;
        private bool _battleAsked;
        private int _testTaps;
        private string _testWhen = "field", _testText = SelfTestText;
        // the self-check's drag (lane B409): how far it asks the box to go, what it found, and the stills of the box while it
        // is dragged and once it has been moved
        private Vector2 _testDrag = new(120f, 60f), _testDragFrom, _testDragGot;
        private Rect _testBoxBefore, _testBoxAfter;
        private int _testPointer, _testMoves, _testIdleFrames, _testDragFrames, _testIdleFrom, _testDragFromFrame;
        private long _testMoveBytes, _testIdleAt, _testIdleBytes, _testDragAt, _testDragBytes;
        private int _testMoveAllocs, _testMoveAllocAt = -1, _testMoveAllocMax; // the moves that allocated: how many, the first, the most
        private float _testDimDragging = -1f, _testDimAfter = -1f;
        private bool _testCaptured, _testTyped, _testTypedBefore, _testFocusKept;
        private string _testTypeNote = ""; // where the focus is and where the check's own keys went, for the log
        private string _testBeforeNote = ""; // what the field read after the typing before anything was touched, when it did not take it
        private readonly List<string> _testDragProblems = new(4);
        private Task<KeptPng?>? _testDraggingShot, _testDraggedShot;
        /// <summary>Typed into the field right after the drag (then taken out again: the report keeps the check's own text).</summary>
        private const string TestTyped = " (typed after the drag)";
        /// <summary>Typed into the field before anything is touched: whether the check's own typing can reach the field at all.</summary>
        private const string TestBefore = " (typed before anything is touched)";
        private double _testAt, _startedAt, _beganAt, _battleAt, _nextTap, _fieldAt, _menuAt, _cutsceneAt;

        // the costs, for the checks: per frame, the main thread's time (less its waits and the box's hold on it), the render
        // thread and the GPU. Kept active while enabled so the bug report carries the last ~10 s of frame times (lane B231).
        private ProfilerRecorder _main, _presentWait, _present, _fps, _render, _gpu;
        private bool _recordersOpen, _skipNextFrameTime;
        private readonly FrameTimeRing _frameRing = new(FrameTimeRing.DefaultCapacity);
        private readonly FrameTimeSample[] _frameCopy = new FrameTimeSample[FrameTimeRing.DefaultCapacity];
        private bool _measuring;
        /// <summary>
        /// The trace is on (<c>--pc-menu-alloc-trace</c>, in a run with <see cref="UI.PcMenuMeasurements"/>: the PC-menu bench
        /// or <c>--pc-menu-metrics</c>): from the key to the toast, one line per frame of the report (<see cref="ReportTrace"/>).
        /// </summary>
        private readonly bool _trace = GameSettings.Flag("pc-menu-alloc-trace");
        /// <summary>One measured frame: the profiler's figures for it and the readings around it (<see cref="BoxHold"/>).</summary>
        internal struct FrameCost
        {
            /// <summary>The main thread's time in the frame as the profiler counts it (<c>Main Thread</c>), less its waits: the
            /// frame limiter's, the present wait's. The box's hold on it (<see cref="BoxHold"/>) is taken out in
            /// <see cref="MakeCosts"/>.</summary>
            internal double Work;
            /// <summary>
            /// Read at the frame's start and at the next frame's by <see cref="UI.PcMenuMeasurements"/> (the bench,
            /// <c>--pc-menu-metrics</c>): the frame's own bounds (<see cref="Bounded"/>). Lane B567: without them (a run
            /// with no <see cref="UI.PcMenuMeasurements"/>) the main thread's clock is read at each <see cref="Sample"/>,
            /// so its CPU time is known from one sample to the next (<see cref="CpuMs"/>) there too, from the frame after
            /// the key's on: the key's frame starts from <see cref="NoReading"/> (review of B567).
            /// </summary>
            internal BoxHold.Reading Start, End;
            /// <summary>
            /// Review of B140: a frame without bounds (a run without <see cref="UI.PcMenuMeasurements"/>: normal play, the
            /// report's own self-check) keeps its whole work. The readings a sample could take bound the next frame's head and
            /// this one's tail, not this frame: a hold read there may be another frame's, and taking it out would hide work.
            /// </summary>
            internal bool Bounded => Start.Known && End.Known && End.Frame == Start.Frame + 1;
            /// <summary>
            /// Lane B567: the main thread's own CPU time in the frame (ms), where the two readings bound one frame and the
            /// thread's clock was read (Linux); 0 else. The gate reads it (<see cref="OwnWork"/>): the profiler's figure also
            /// holds the time the thread waited for a worker, or was kept off its processor by the box.
            /// </summary>
            internal bool CpuKnown => End.Frame == Start.Frame + 1 && End.ThreadNs > Start.ThreadNs;
            internal double CpuMs => CpuKnown ? BoxHold.ThreadMs(Start, End) : 0;
            /// <summary>
            /// Lane B567: what else the frame was made of, for the line about a frame of the report when no trace is on (the
            /// release check runs the bench without <c>--pc-menu-alloc-trace</c>): the player loop's five phases as
            /// <see cref="UI.PcMenuMeasurements"/> timed the frame (0 where it does not), the collector's collections in the
            /// frame, and the bytes every thread allocated in it (-1 where no counter is there). FFXU's parts of the main
            /// thread's time are beside these, in <see cref="_parts"/>.
            /// </summary>
            internal double UpdateMs, LateUpdateMs, PanelsMs, RenderMs, PresentMs;
            internal int Collections;
            internal long Allocated;
        }
        private readonly List<FrameCost> _frames = new(256);
        // lane B567: the reading at the last sample, where the loop takes none (the main thread's clock between two samples)
        private BoxHold.Reading _lastReading;
        /// <summary>
        /// Review of B567: no reading. A report's key's frame starts from it (<see cref="StartMeasuring"/>). With the loop the
        /// samples read the loop's readings, which bound that frame too (<see cref="Sample"/>). Without one (normal play, the
        /// report's own self-check) the clock could be read only at the end of <see cref="Begin"/>, after the key's own work, and
        /// paired with the next sample's reading that left the key's work out of the frame and counted the next frame's head in
        /// it: x-left's key frame, 12.04 ms of work with 3.15 of the key's work before the reading, came out as 8.75 ms of the
        /// thread's own CPU, "the rest it waited". So that frame's CPU time is not known there (<see cref="FrameCost.CpuKnown"/>):
        /// the gate reads its whole work, as before the lane, and the frames after it are read from sample to sample.
        /// </summary>
        private static readonly BoxHold.Reading NoReading = new() { Frame = int.MinValue };
        // lane B567: the collector's count and every thread's allocated bytes at the last sample (a frame's own is the difference)
        private int _lastCollections;
        private long _lastAllocated;
        /// <summary>
        /// Lane B567: FFXU's parts of the main thread's time (<see cref="TelemetryProbe"/>: the host, the world, the effects,
        /// the UI, ...) for each measured frame, <see cref="TelemetryPartInfo.WorkPartCount"/> figures per frame, as far as
        /// the array holds. The probe is on for the report's frames only where the frame-telemetry collector is not reading
        /// it (<see cref="_probeBorrowed"/>).
        /// </summary>
        private static readonly float[] _parts = new float[TelemetryPartInfo.WorkPartCount * 256];
        private bool _probeBorrowed;
        private readonly List<double> _renderTimes = new(256), _gpuTimes = new(256);
        private const double HeavyMs = 20;
        private readonly List<string> _heavy = new(16), _stages = new(8);
        private int _keyFrame;
        private double _beginMs, _placeMs, _actorsMs, _holdMs, _stillMs;
        private void Stage(string what)
        {
            if (_measuring) _stages.Add(what + " +" + (Time.frameCount - _keyFrame));
        }
        /// <summary>
        /// Lane B140: the frames of the report that got their player-loop systems, for the per-frame lines
        /// (<see cref="ReportTrace"/>): the key's, the box's first and the map's, and any frame whose work is over
        /// <see cref="ReportTrace.HeavyMs"/>. <see cref="PcMenuMeasurements.SlowSystems"/> holds the previous frame's.
        /// </summary>
        private string? FrameSystems(double work)
        {
            if (!_trace || UI.PcMenuMeasurements.Current is not { } m) return null;
            int rel = Time.frameCount - 1 - _keyFrame;
            bool named = rel == 0 || (_shown && rel == _boxAt - _keyFrame) || (_mapAt >= 0 && rel == _mapAt - _keyFrame);
            return named || work > ReportTrace.HeavyMs ? m.SlowSystems("report frame +" + rel, 0.2) : null;
        }
        private double _gatherMs, _dumpMs, _boxMs, _submitMs, _doneMs, _keyFrameMs = -1, _longestMs, _doneRawMs;
        private int _longestAt;
        private bool _traceHooked;
        // Lane B140: the kernel's files are opened by the first reading, taken in no measured frame
        private bool _read;

        private const string SelfTestText = "Self-check of the bug report: nothing is wrong here. The dock flickers when the camera turns.";
        private const int TimeoutSeconds = 120;

        /// <summary>
        /// What filing the last report cost, in ms of the main thread's own work (not the gaps between frames: neither the
        /// profiler's waits nor the box's hold on a frame, <see cref="BoxHold"/>). Lane B567: where the main thread's clock is
        /// read around a frame (Linux) the work is the thread's own CPU time in it (<see cref="BoxHold.OwnWork"/>); the time
        /// it spent waiting in the frame, or off its processor, is the box's and is not counted, only said of the frame.
        /// </summary>
        internal readonly struct Costs
        {
            internal readonly double Gather, Dump, KeyFrame, Box, Submit, Done, Longest, Mean, P95, P99,
                RenderMean, RenderP95, RenderP99, RenderLongest, GpuMean, GpuP95, GpuP99, GpuLongest, Wall;
            /// <summary>The key's own work in its frame (gathering, the hold, the picture asked for), and what else was heavy: the
            /// frames over 20 ms of work and where the report's stages fell, counted in frames after the key.</summary>
            internal readonly double Begin;
            internal readonly string Heavy, Stages, Detail;
            internal readonly int Frames, RenderFrames, GpuFrames;
            internal readonly string GraphicsApi;
            /// <summary>
            /// Lane B140: the largest hold the box put on one frame of the report and which frame (counted from the key), with
            /// how many frames were held; and the profiler's figures before the holds were taken out: its longest frame, and the
            /// toast's own span. <see cref="Longest"/>, <see cref="Done"/>, the mean and the percentiles count without them.
            /// </summary>
            internal readonly double Held, RawLongest, DoneRaw;
            internal readonly int HeldAt, HeldFrames;
            /// <summary>
            /// Lane B567: the frame the gate reads (the longest; <see cref="LongestAt"/> is its place, in frames after the key)
            /// and the key's own frame: the main thread's CPU time in each, and what each was made of (<see cref="FrameLine"/>).
            /// So a failure of the gate names its frame without the trace (<c>--pc-menu-alloc-trace</c>), which the release
            /// check does not run with.
            /// </summary>
            internal readonly int LongestAt;
            internal readonly double LongestCpu, KeyCpu;
            internal readonly string LongestFrame, KeyFrameMadeOf, LongestByTheClock;

            internal Costs(double gather, double dump, double keyFrame, double box, double submit, double done,
                List<double> work, List<double> render, List<double> gpu, double wall, double begin, string heavy, string stages, string detail,
                double held, int heldAt, int heldFrames, double rawLongest, double doneRaw, string graphicsApi = "",
                int longestAt = 0, double longestCpu = 0, double keyCpu = 0, string longestFrame = "", string keyFrameMadeOf = "",
                string longestByTheClock = "")
            {
                Gather = gather; Dump = dump; KeyFrame = keyFrame; Box = box; Submit = submit; Done = done; Wall = wall;
                Begin = begin; Heavy = heavy; Stages = stages; Detail = detail;
                Held = held; HeldAt = heldAt; HeldFrames = heldFrames; RawLongest = rawLongest; DoneRaw = doneRaw;
                LongestAt = longestAt; LongestCpu = longestCpu; KeyCpu = keyCpu;
                LongestFrame = longestFrame ?? ""; KeyFrameMadeOf = keyFrameMadeOf ?? "";
                LongestByTheClock = longestByTheClock ?? "";
                Frames = work.Count;
                RenderFrames = render?.Count ?? 0;
                GpuFrames = gpu?.Count ?? 0;
                GraphicsApi = graphicsApi ?? "";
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
                "the submit frame {4:F2} ms, the toast's frame {5:F2} ms; over the {6} frames from the key to the toast: longest {7:F2} ms{14}, " +
                "mean {8:F3}, p95 {9:F3}, p99 {10:F3}; {11}; {12}; {13:F0} ms from the key to the toast",
                KeyFrame, Gather, Dump, Box, Submit, Done, Frames, Math.Max(Longest, Done), Mean, P95, P99,
                RenderFrames > 0
                    ? string.Format(CultureInfo.InvariantCulture, "render thread mean {0:F3}, p95 {1:F3}, p99 {2:F3}, longest {3:F2} ms", RenderMean, RenderP95, RenderP99, RenderLongest)
                    : "render thread unavailable",
                GpuFrames > 0
                    ? string.Format(CultureInfo.InvariantCulture, "GPU mean {0:F3}, p95 {1:F3}, p99 {2:F3}, longest {3:F2} ms", GpuMean, GpuP95, GpuP99, GpuLongest)
                    : "GPU " + FrameTimeSnapshot.GpuUnavailableLabel(GraphicsApi, FrameTimeSnapshot.OnLinux),
                Wall,
                Held < BoxHold.LeastMs ? "" : string.Format(CultureInfo.InvariantCulture,
                    " (the profiler's {0:F2} ms: the box's hold of up to {1:F2} ms taken out of {2} frame{3}{4})",
                    Math.Max(RawLongest, DoneRaw), Held, HeldFrames, HeldFrames == 1 ? "" : "s",
                    DoneRaw - Done >= BoxHold.LeastMs ? string.Format(CultureInfo.InvariantCulture, ", {0:F2} of it from the toast's", DoneRaw - Done) : ""))
                + string.Format(CultureInfo.InvariantCulture,
                    "; the key's own work in its frame {0:F2} ms ({3}); the stages, in frames after the key: {1}; frames over 20 ms of work (frame: ms): {2}",
                    Begin, Stages.Length == 0 ? "-" : Stages, Heavy.Length == 0 ? "none" : Heavy, Detail)
                // lane B567: what the gated frame and the key's frame were made of
                + (LongestFrame.Length == 0 ? "" : "; " + LongestFrame)
                + (KeyFrameMadeOf.Length == 0 ? "" : "; " + KeyFrameMadeOf)
                // lane B567: set when the frame with the most time to it by the clock is not the gated frame
                + (LongestByTheClock.Length == 0 ? "" : "; " + LongestByTheClock);
        }

        private void Awake()
        {
            Instance = this;
            _startedAt = Time.realtimeSinceStartupAsDouble;
            if (GameSettings.Flag("selftest-bug-report")) _selfTest = 1;
            _testWhen = GameSettings.Arg("bug-report-when") ?? "field";
            _testText = GameSettings.Arg("bug-report-text") ?? SelfTestText;
            _testDrag = SelfTestDragAsked(GameSettings.Arg("bug-report-drag"));
            Debug.Log(BuildInfo.Line());
        }

        private void OnEnable() => EnsureRecorders();

        private void Update()
        {
            if (!_read) { _read = true; BoxHold.Take(); }
            using (new ReportTrace.Span("report.update")) UpdateCore();
        }

        private void UpdateCore()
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
            // Lane B140: the first picture of a run is taken here, in the game's first frames (long anyway), and thrown
            // away. Taken first at the key instead, the engine waited in its graphics jobs three frames later on the windowed
            // test box: 5.3-10 ms of the report's fourth frame, with nothing of the report in it (<see cref="Capture"/>).
            if (!_shotWarmed) { _shotWarmed = true; _ = Capture(warm: true); }
            if (_state == State.Idle)
            {
                RecordFrameTime();
                if ((!SelfEnding || AllowKeyForSelfTest) && ReadKey(host))
                {
                    // while the game changes rooms or shows its title screens there is no picture of the game to keep (it is
                    // black, and the checks' read-backs of it come back black with the box too): the key is answered, not opened
                    if (!host.GameStopped && host.View.Current is { } view && NoPicture(view)) UI.Ui.Instance?.Notice("Bug report: not while the game changes rooms");
                    else Begin(host, game);
                }
                else if (_selfTest != 0 && _testStage == 0) SelfTest(host, game);
                return;
            }
            if (_state != State.Open) return;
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
                    Discard(_shot); // review of B140: the dark picture is not written; its bytes are freed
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
            DragHeld(); // lane B409: a drag whose release never came ends with its button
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

        /// <summary>The key, over any overlay (<see cref="FfxuKeys.BugReportKeyReady"/>): the window focused, no key being
        /// bound, and no visible text field focused (works with the enlarged room map, room graph, and menus open).</summary>
        private static bool ReadKey(GameHost host) =>
            (host.Error.Length == 0 || host.GameStopped) && FfxuKeys.BugReportKeyReady(host, Keyboard.current);

        private void OnDisable()
        {
            StopMeasuring();
            DisposeRecorders();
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
            DisposeRecorders();
            ReleasePendingShots();
            if (Instance == this) Instance = null;
        }

        private void ReleasePendingShots()
        {
            for (int i = _shots.Count - 1; i >= 0; i--)
            {
                var (_, texture, asked, _, _) = _shots[i];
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
            if (!_described)
            {
                _described = true;
                _ = Describe(game);
                // Lane B140: Mono compiles a method on its first call, and the report's are first called in its own frames: the
                // key's frame was 7.0-8.4 ms on the windowed test box before this, 5.1-5.4 after. They are compiled here,
                // without being called, in the game's first frames (long anyway); IL2CPP compiles ahead and needs none of it.
#if !ENABLE_IL2CPP
                long began = Stopwatch.GetTimestamp();
                int compiled = UI.PcMenuJit.CompileType(typeof(BugReports), null);
                compiled += UI.PcMenuJit.CompileType(typeof(FrameTimeRing), null);
                compiled += UI.PcMenuJit.CompileType(typeof(FrameTimeSnapshot), null);
                if (GameSettings.Flag("pc-menu-alloc-trace"))
                    Debug.Log($"ffx report trace: {compiled} of the report's methods precompiled in {Ms(Stopwatch.GetTimestamp() - began):F1} ms");
                _ = WarmWaits();
#endif
            }
            Instance?.WarmBox();
        }

#if !ENABLE_IL2CPP
        /// <summary>
        /// Lane B140: the report's waits (<see cref="Wait{T}"/>) are compiled for each type they are awaited with, and the first
        /// report of a run did that in its own frames: 6 ms of the frame after the submit for the quick save's entry alone
        /// on the windowed test box, and 3 more where its last save and its pictures were awaited. The three are awaited
        /// here once, with tasks that end a moment later (so the whole of a wait runs), in the game's first frames.
        /// </summary>
        private static async Task WarmWaits()
        {
            await Wait(Task.Run(() => { Thread.Sleep(2); return (SaveEntry?)null; }), 5);
            await Wait(Task.Run(() => { Thread.Sleep(2); return ((string File, string Thumbnail, string Text)?)null; }), 5);
            await Wait(Task.Run(() => { Thread.Sleep(2); return (KeptPng?)null; }), 5);
        }
#endif

        /// <summary>
        /// The box is built and its field focused here, while the game loads its first room, and not when the key first comes: a
        /// text field's first focus is the costly one on a desktop, where it starts the input method (56 ms in the UI Toolkit's
        /// panel update on x-left; 3 on the headless box), and building the box is most of the rest of a first open's work. The box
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
            _warmUntil = frame + 2; // set before Focus() so FfxuKeys' hidden-focus guard lets boot warm-up finish
            _input.Focus();
        }

        private void EndWarm()
        {
            _warmUntil = -1;
            if (_state != State.Idle) return; // the key came in the warm-up's two frames: the box has the field now
            var had = _warmFocus;
            _warmFocus = null;
            _input!.Blur();
            if (had is VisualElement { panel: not null }) had.Focus(); // still in its panel: it gets the focus back
        }

        /// <summary>Everything but the text, the snapshot (dumped across frames while paused) and the saves.</summary>
        private BugReportData Gather(GameHost host, FfxGame game)
        {
            _placeMs = _actorsMs = _dumpMs = 0;
            var ui = UI.Ui.Instance;
            var d = Describe(game);
            string modeText = CameraModeText();
            double capturedAt = _beganAt > 0 ? _beganAt : Time.realtimeSinceStartupAsDouble;
            int copied = _frameRing.CopyWindow(capturedAt, FrameTimeRing.DefaultWindowSeconds, _frameCopy, out bool ringCapped);
            d.FrameTimes = new FrameTimeSnapshot(_frameCopy, copied, capturedAt, FrameTimeRing.DefaultWindowSeconds, ringCapped,
                modeText, d.Look, d.Speed, SystemInfo.graphicsDeviceType.ToString());
            d.GameThread = FrameTelemetryCollector.Instance?.CaptureGameThreadSnapshot(capturedAt, FrameTimeRing.DefaultWindowSeconds, game);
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
            d.Mode = host.GameStopped ? $"the game stopped ({host.StoppedReason})"
                : battle ? "a battle"
                : s.Menus.MainMask != 0 || UI.SaveLoadView.MachineShowsScreen(s.Menus.SaveState) || s.SphereGrid.Open ? "a game menu"
                : Media.MovieView.Instance is { IsActive: true } ? "a movie"
                : SceneHold.PlayerControl(w) ? "the field (the player has control)"
                : w.PlayerControl ? "a cutscene the game plays through a hidden walker (a recorded sphere; the game has control)"
                : "a cutscene or an event (the game has control)";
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
            d.Camera = $"mode {modeText}; the camera drawn: {drawnText}; the game's camera channel: {channel}";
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
            d.Settings.Add($"look {(classic ? "Classic" : "Remastered")}; text language {(prefs.TextLanguage.Length == 0 ? "the game's default" : prefs.TextLanguage)}");
            d.Settings.Add($"UI scale {InterfaceScale.Percent(prefs.UiScale)} (panel {InterfaceScale.Panel(prefs.UiScale).ToString("0.00", CultureInfo.InvariantCulture)}), subtitle size {SubtitleScale.Percent(SubtitleScale.EffectiveSetting)}, render scale {prefs.RenderScale.ToString("0.00", CultureInfo.InvariantCulture)}, " +
                $"{DescribePicture()}; window {Screen.width}×{Screen.height}, {Screen.fullScreenMode}");
            d.Settings.Add($"camera mode {Cameras.CameraModes.Asked}; click to move {(prefs.ClickToMove ? "on" : "off")}");
            d.Settings.Add($"anywhere saves {(prefs.AnywhereSaves ? "on" : "off")} ({prefs.QuickSlots} quick slots); Lua mods {(prefs.Mods ? "on" : "off")}" +
                (prefs.EnabledMods.Length != 0 ? ": " + string.Join(", ", prefs.EnabledMods) : ""));
            d.Settings.Add($"{SystemInfo.graphicsDeviceName}; Unity {Application.unityVersion}; {Application.platform}");
            return d;
        }

        /// <summary>The upscaler and anti-aliasing this run draws with (the look, the command line and the device counted), by name.</summary>
        internal static string DescribePicture() => $"upscaler {Looks.Upscale.UpscalerRuntime.Effective.ShortName}, "
            + $"anti-aliasing {Looks.AntiAliasing.AntiAliasingSettings.NameOf(Looks.AntiAliasing.AntiAliasingRuntime.ActiveMode)}";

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
        /// A picture of the screen as this frame draws it, as PNG on a task (kept off the managed heap, lane B140:
        /// <see cref="KeptPng"/>): the frame is copied into a render texture at
        /// its end and read back from there in the next frame, then encoded on a worker. Unity's own CaptureScreenshot has
        /// the main thread wait for the picture (30 ms at 1920×1080 on the test box); this has it do nothing of that. The
        /// task ends with null when the graphics API gives no asynchronous read-back or the picture did not arrive.
        /// <paramref name="before"/>: the picture of the frame before the box, whose read-back says whether it is dark
        /// (<see cref="Blank"/>).
        /// </summary>
        /// <remarks>
        /// Lane B140: <paramref name="warm"/> is the first picture of a run, taken once the game is up and thrown away. It
        /// makes the engine's first full-screen capture and read-back (its first targets of the screen's size) ones that no
        /// report pays for. On the windowed test box the key's own first picture cost a wait of 5.3-10 ms three frames
        /// later, in the engine's graphics jobs (<c>PreLateUpdate.EndGraphicsJobsAfterScriptUpdate</c>), on the hidden box
        /// none; with the warm picture that wait did not come again (B140's runs).
        /// </remarks>
        private Task<KeptPng?> Capture(bool before = false, bool warm = false)
        {
            var asked = new TaskCompletionSource<KeptPng?>(TaskCreationOptions.RunContinuationsAsynchronously);
            if (!SystemInfo.supportsAsyncGPUReadback) { asked.SetResult(null); return asked.Task; }
            var texture = RenderTexture.GetTemporary(Screen.width, Screen.height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            ScreenCapture.CaptureScreenshotIntoRenderTexture(texture);
            _shots.Add((Time.frameCount, texture, asked, before, warm));
            return asked.Task;
        }

        /// <summary>The frame after a picture was asked for: it is in its render texture now, and is read back.</summary>
        private void ReadShots()
        {
            for (int i = _shots.Count - 1; i >= 0; i--)
            {
                var (frame, texture, asked, before, warm) = _shots[i];
                if (Time.frameCount <= frame) continue;
                _shots.RemoveAt(i);
                if (asked.Task.IsCompleted) { RenderTexture.ReleaseTemporary(texture); continue; } // dropped on the way (Esc)
                int width = texture.width, height = texture.height;
                bool flip = SystemInfo.graphicsUVStartsAtTop;
                AsyncGPUReadback.Request(texture, 0, TextureFormat.RGBA32, result =>
                {
                    ReportTrace.Mark("report: screenshot read back");
                    RenderTexture.ReleaseTemporary(texture);
                    // the warm picture is read back for the reading only: nothing is kept of it
                    if (warm) { asked.TrySetResult(null); return; }
                    bool current = before && asked.Task == _shot; // the picture of the frame before the box still waited for
                    if (result.hasError) { if (current) _shotRead = true; asked.TrySetResult(null); return; }
                    var data = result.GetData<byte>();
                    if (current) { _shotBlank = Blank(data); _shotRead = true; }
                    // Lane B129: copy into unmanaged NativeArray so a 1920x1080 capture (~8.3 MB) never allocates on
                    // the managed Boehm GC heap on the main thread (which could trigger a 15-25 ms stop-the-world pause).
                    var copy = new NativeArray<byte>(data.Length, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
                    NativeArray<byte>.Copy(data, copy);
                    ReportTrace.Mark("report: screenshot read back", end: true);
                    _ = Task.Run(() =>
                    {
                        KeptPng? png = null;
                        try { png = PrepareAndEncodePng(copy, width, height, flip); }
                        catch (Exception error) { Debug.LogWarning($"ffx: report: a picture was not encoded ({error.Message})"); }
                        finally { copy.Dispose(); }
                        ReportTrace.Mark(before ? "report: screenshot encoded" : "report: box picture encoded");
                        if (!asked.TrySetResult(png)) png?.Dispose(); // dropped on the way (Esc): nobody will write it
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
            Discard(_shot);
            _shot = null;
        }

        /// <summary>
        /// Lane B140: a picture that will not be written after all (the box went; it came too late): its bytes are freed
        /// when its task has ended, at once if it already has.
        /// </summary>
        private static void Discard(Task<KeptPng?>? picture)
        {
            if (picture == null) return;
            picture.ContinueWith((Task<KeptPng?> t) => t.Result?.Dispose(), CancellationToken.None,
                TaskContinuationOptions.OnlyOnRanToCompletion, TaskScheduler.Default);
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
        private Task<KeptPng?>? MapPicture()
        {
            // At the rail's own size when it is known (it is from the first frame on): the Esc menu's rail keeps the
            // still's targets at that size, so none are made here, and the rail's still is still where it was.
            // Lane B471: the still as its maker last made it. Asked for at another size (640x360 while the rail has none:
            // shut, or on a page that hides it), the room map frees the still the rail's picture shows, and Back on Home
            // found its box as it drew for: the owner's white box. A size is asked for only when there is none yet.
            var (across, down) = RoomMap.MapView.KeptStillSize;
            if (across < 8 || down < 8) (across, down) = RoomMap.MapView.StillSize?.Invoke() ?? (0, 0);
            if (across < 8 || down < 8) (across, down) = (MapWidth, MapWidth * 9 / 16);
            RoomMap.MapView? view = RoomMap.MapView.Instance;
            RenderTexture? map;
            using (new ReportTrace.Span("report: room map drawn"))
            {
                map = view?.DrawStill(across, down, UI.Ui.Instance?.PanelScale ?? 1f);
            }
            if (map == null) return null;
            var done = new TaskCompletionSource<KeptPng?>(TaskCreationOptions.RunContinuationsAsynchronously);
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
                ReportTrace.Mark("report: map read back");
                if (result.hasError) { done.TrySetResult(null); return; }
                var data = result.GetData<byte>();
                var copy = new NativeArray<byte>(data.Length, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
                NativeArray<byte>.Copy(data, copy);
                _ = Task.Run(() =>
                {
                    KeptPng? png = null;
                    try { png = PrepareAndEncodePng(copy, width, height, flip: false); }
                    catch (Exception error) { Debug.LogWarning($"ffx: report: the room map was not encoded ({error.Message})"); }
                    finally { copy.Dispose(); }
                    ReportTrace.Mark("report: map encoded");
                    if (!done.TrySetResult(png)) png?.Dispose(); // the box went: nobody will write it
                });
            });
        }

        /// <summary>
        /// Lane B129: flips rows in-place when <paramref name="flip"/> is true (Vulkan/D3D top-down capture vs PNG
        /// bottom-up), forces opaque alpha, and PNG-encodes from unmanaged memory on a worker thread without touching
        /// the managed GC heap for the full RGBA frame buffer.
        /// </summary>
        internal static KeptPng PrepareAndEncodePng(NativeArray<byte> pixels, int width, int height, bool flip)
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
            var encoded = ImageConversion.EncodeNativeArrayToPNG(
                pixels, UnityEngine.Experimental.Rendering.GraphicsFormat.R8G8B8A8_UNorm, (uint)width, (uint)height);
            // Lane B140: into an array that lasts until the report is written (the encoder's is a job's) and that is not the
            // managed heap: 3.8 MB at 1920×1080 there were the larger half of a report's allocations in its own frames
            try
            {
                var kept = new NativeArray<byte>(encoded.Length, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
                NativeArray<byte>.Copy(encoded, kept);
                return new KeptPng(kept);
            }
            finally { encoded.Dispose(); }
        }

        private void Show()
        {
            long t0 = Stopwatch.GetTimestamp();
            using var shown = new ReportTrace.Span("report: box shown");
            if (_box == null && !Build()) { Cancel(); return; }
            if (UI.Ui.Instance?.Pause?.Layer is { } menu) UI.UiOrder.Settle(menu);
            UI.UiOrder.Forward(_layer!); // lane B183: paint above every front-tier overlay (room graph, launcher, ops, menus)
            _shown = true;
            _boxAt = Time.frameCount;
            Stage("box");
            OptionsPanel.Move(_layer!, true);
            _layer!.pickingMode = PickingMode.Position;
            Place(); // lane B409: where the box was left in this run, if it was moved, else its own place
            _input!.SetValueWithoutNotify("");
            _input.Focus();
            _boxMs = Ms(Stopwatch.GetTimestamp() - t0);
        }

        private bool Build() => Build(UI.Ui.Instance?.OverlayRoot);

        /// <summary>For checks (lane B387): the box built on a test root (null when it could not be built).</summary>
        internal VisualElement? BuildForTest(VisualElement root) => Build(root) ? _box : null;

        /// <summary>
        /// For checks (lane B387): how often Save (Ctrl+Enter, or its button) and Cancel (Esc, or its button) were asked
        /// for, counted where both ways come together.
        /// </summary>
        internal int SaveAsked { get; private set; }
        internal int CancelAsked { get; private set; }

        private bool Build(VisualElement? root)
        {
            if (root == null) return false;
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
            // lane B409: the box is dragged by its title row (the whole row: the move cursor, and a grip beside the title), by
            // its note and by its own empty area. The field and the buttons keep what they do.
            _titleRow = new VisualElement { name = "pc-report-title-row", pickingMode = PickingMode.Position };
            _titleRow.AddToClassList("pc-report-title-row");
            _box.Add(_titleRow);
            Ui.Label(_titleRow, "pc-report-title", "Bug report");
            var grip = new VisualElement { name = "pc-report-grip", pickingMode = PickingMode.Ignore };
            grip.AddToClassList("pc-report-grip");
            _titleRow.Add(grip);
            _note = Ui.Label(_box, "pc-report-note", "What is wrong? The report keeps a screenshot of the game as it was, the room's map, the game state and your saves.");
            _note.pickingMode = PickingMode.Position;
            _input = UI.UiTextFields.ConfigureMultiline(new TextField { name = "pc-report-input", multiline = true, isDelayed = false });
            _input.AddToClassList("pc-report-input");
            _input.style.height = 116;
            _input.RegisterCallback<KeyDownEvent>(BoxKeys, TrickleDown.TrickleDown);
            _box.Add(_input);
            // lane B387: the help line, and beside it Save and Cancel for the mouse. Each button runs what its key runs
            // (Ctrl+Enter, Esc), and neither takes the focus: per lane B135 only the field may, so the field keeps every
            // key until the box goes.
            var actions = new VisualElement { name = "pc-report-actions", pickingMode = PickingMode.Ignore };
            actions.AddToClassList("pc-report-actions");
            _box.Add(actions);
            Ui.Label(actions, "pc-report-help", "[Ctrl+Enter] Save report      [Esc] Cancel");
            var save = new Button(Submit) { name = "pc-report-save", text = "Save", focusable = false };
            save.AddToClassList("pc-report-btn");
            actions.Add(save);
            var cancel = new Button(Cancel) { name = "pc-report-cancel", text = "Cancel", focusable = false };
            cancel.AddToClassList("pc-report-btn");
            actions.Add(cancel);
            // lane B409: the drag's events, and the window's changes (they put a box that is up back where it belongs). The
            // press is read on the way down (TrickleDown): before the panel's own rule for a press can touch the focus
            _box.RegisterCallback<PointerDownEvent>(BoxPressed, TrickleDown.TrickleDown);
            _box.RegisterCallback<PointerMoveEvent>(BoxMoved);
            _box.RegisterCallback<PointerUpEvent>(BoxReleased);
            _box.RegisterCallback<PointerCaptureOutEvent>(BoxCaptureLost);
            _box.RegisterCallback<PointerCancelEvent>(BoxCancelled);
            _box.RegisterCallback<GeometryChangedEvent>(BoxGeometry);
            _layer.RegisterCallback<GeometryChangedEvent>(BoxGeometry);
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

        // ---- lane B409: dragging the box ---------------------------------------------------------------------------------
        // The box is dragged by its title row, its note and its own empty area, never by the field or the buttons: the player
        // moves it aside to see the game as the report's screenshot keeps it (taken before the box came up, lane B140). While
        // it is dragged the layer's dim fades to clear, and once it has been moved it stays light until the box closes
        // (pc-menu.uss). Where it was left is where the next open of this run finds it, as far as the window allows.

        /// <summary>A press becomes a drag once the pointer has gone this far from where it pressed (panel units): a click does nothing.</summary>
        internal const float DragStart = 4f;
        /// <summary>
        /// No pointer is pressed on the box. A name of the box's own, not a negative number: -1 is the panel's own
        /// "no valid pointer" (<c>PointerId.invalidPointerId</c>), which an event made that way carries, and the mouse is 0.
        /// </summary>
        internal const int DragNoPointer = int.MinValue;
        private const string DraggingClass = "pc-report-dragging", MovedClass = "pc-report-moved";
        // The box is moved by its own translate (the layer's is the show and the hide). Unity's style setter takes no notice
        // of a translate that is the very object it already holds (InlineStyleAccess.SetInlineTranslate), so two are kept and
        // handed over in turn: nothing is allocated for a move, and every move is applied.
        private readonly Translate[] _moves = { new Translate(0, 0), new Translate(0, 0) };
        private int _move;                       // the one handed over last
        private Vector2 _shift;                  // the box's translate now: its corner less its layout's corner (the layer's units)
        private Vector2 _left = new(float.NaN, float.NaN); // where the box was left: its corner's place in the window's free width and height (0..1)
        private int _dragPointer = DragNoPointer; // the pointer pressed on the box (DragNoPointer: none)
        private bool _dragging, _dragMouse;
        private Vector2 _press, _grab;           // the layer's units: where the press was; where the pointer holds the box's corner

        /// <summary>True while the box follows the pointer.</summary>
        internal bool Dragging => _dragging;
        /// <summary>True once the box has been moved since it came up: the dim stays light until it closes.</summary>
        internal bool Moved { get; private set; }
        /// <summary>
        /// Checks and self-checks drive a drag with events that no mouse button holds: with this the drag does not end on
        /// that (<see cref="DragHeld"/>).
        /// </summary>
        internal bool DragHoldForTest { get; set; }

        /// <summary>A pointer's place, the panel's units, in the layer's own: where the box is moved and the window's limits are.</summary>
        private Vector2 ToLayer(Vector2 pointer)
        {
            var origin = _layer!.worldBound.position;
            return new Vector2(pointer.x - origin.x, pointer.y - origin.y);
        }

        /// <summary>
        /// The left button pressed on the title row, the note or the box's own area: the box takes the pointer and remembers
        /// where it holds the box. The drag itself begins with the first move (<see cref="DragStart"/>). The field's and the
        /// buttons' presses never come here (the buttons stop theirs; the field is not a handle).
        /// </summary>
        /// <remarks>
        /// Read on the way down (<see cref="TrickleDown.TrickleDown"/>): a press on what cannot take the focus takes it from
        /// what has it, by UI Toolkit's own rule for a press, unless the panel is told to leave the focus alone. So the field
        /// keeps the focus and its caret through a click and a drag on the box (lane B135: only the field has the focus here).
        /// </remarks>
        private void BoxPressed(PointerDownEvent e)
        {
            if (e.button != 0 || _dragPointer != DragNoPointer || _box == null || _box.layout.width <= 0) return;
            if (!ReferenceEquals(e.target, _box) && !ReferenceEquals(e.target, _titleRow) && !ReferenceEquals(e.target, _note)) return;
            var panel = _box.panel;
            if (panel == null) return;
            panel.focusController?.IgnoreEvent(e);
            _box.CapturePointer(e.pointerId);
            var local = ToLayer(e.position);
            _press = local;
            _grab = local - _box.layout.position - _shift;
            _dragMouse = e.pointerType == UnityEngine.UIElements.PointerType.mouse; // qualified: UnityEngine has a PointerType too
            _dragPointer = e.pointerId;
        }

        /// <summary>
        /// The held pointer moves: past <see cref="DragStart"/> the drag begins (the dim clears), and from then on the box's
        /// corner stays under where the pointer holds it. A move allocates nothing.
        /// </summary>
        private void BoxMoved(PointerMoveEvent e)
        {
            if (e.pointerId != _dragPointer) return;
            long before = _selfTest != 0 ? AllocCounter.TotalBytes() : 0; // the self-check measures the move
            var local = ToLayer(e.position);
            if (!_dragging)
            {
                float dx = local.x - _press.x, dy = local.y - _press.y;
                if (dx * dx + dy * dy < DragStart * DragStart) return;
                _dragging = true;
                Moved = true;
                _layer!.EnableInClassList(DraggingClass, true);
            }
            MoveTo(local - _grab);
            if (_selfTest != 0)
            {
                long bytes = Math.Max(0, AllocCounter.Since(before));
                _testMoves++; _testMoveBytes += bytes;
                if (bytes > 0)
                {
                    if (_testMoveAllocs++ == 0) _testMoveAllocAt = _testMoves; // the first move that allocated
                    if (bytes > _testMoveAllocMax) _testMoveAllocMax = (int)Math.Min(bytes, int.MaxValue);
                }
            }
        }

        /// <summary>The pointer is let go, wherever it is: the drag ends and the box stays.</summary>
        private void BoxReleased(PointerUpEvent e)
        {
            if (e.pointerId == _dragPointer) EndDrag();
        }

        /// <summary>The panel took the capture from the box (another view took the pointer, the window lost it): the drag ends.</summary>
        private void BoxCaptureLost(PointerCaptureOutEvent e)
        {
            if (e.pointerId == _dragPointer) EndDrag();
        }

        /// <summary>
        /// The pointer's interaction was cancelled (the system took a touch, the window lost it): the press or the drag
        /// ends as on a release, as Unity's own controls end theirs (<see cref="Clickable"/>'s press, a ScrollView's drag).
        /// </summary>
        private void BoxCancelled(PointerCancelEvent e)
        {
            if (e.pointerId == _dragPointer) EndDrag();
        }

        /// <summary>
        /// Each frame while the mouse is pressed on the box: a release the box never heard (the window lost the mouse, the
        /// button went up outside it) ends the press, as the scale row's drag ends (<see cref="PcMenuScaleRow"/>).
        /// </summary>
        private void DragHeld()
        {
            if (_dragPointer == DragNoPointer || !_dragMouse || DragHoldForTest) return;
            if (Mouse.current is { } mouse && !mouse.leftButton.isPressed) EndDrag();
        }

        /// <summary>
        /// The press or the drag ends where the box is: the pointer's capture is given back (its capture-out comes back to a
        /// box with no drag on), and a box that was dragged keeps the light dim until it closes.
        /// </summary>
        private void EndDrag()
        {
            if (_dragPointer == DragNoPointer) return;
            int pointer = _dragPointer;
            _dragPointer = DragNoPointer;
            if (_box!.panel != null && _box.HasPointerCapture(pointer)) _box.ReleasePointer(pointer);
            if (!_dragging) return;
            _dragging = false;
            _layer!.EnableInClassList(DraggingClass, false);
            _layer.EnableInClassList(MovedClass, true);
        }

        /// <summary>
        /// The box's corner goes to <paramref name="corner"/> (the layer's units) as far as the window allows: the box is never
        /// partly off it. Where a dragged box ends up is remembered for this run's next opens. Nothing in it allocates.
        /// </summary>
        private void MoveTo(in Vector2 corner)
        {
            var box = _box!.layout;
            var room = _layer!.layout;
            float farX = Mathf.Max(0f, room.width - box.width), farY = Mathf.Max(0f, room.height - box.height);
            float x = Mathf.Clamp(corner.x, 0f, farX), y = Mathf.Clamp(corner.y, 0f, farY);
            if (_dragging) _left = new Vector2(farX > 0f ? x / farX : 0.5f, farY > 0f ? y / farY : 0.5f);
            float dx = x - box.x, dy = y - box.y;
            if (Mathf.Approximately(dx, _shift.x) && Mathf.Approximately(dy, _shift.y)) return;
            _shift.Set(dx, dy);
            var move = _moves[_move ^ 1];
            move.x = new Length(dx, LengthUnit.Pixel);
            move.y = new Length(dy, LengthUnit.Pixel);
            _box.style.translate = move;
            _move ^= 1;
        }

        /// <summary>
        /// Where the box belongs now: where it was left, if it has been moved in this run, else its own place, each as far as
        /// the window allows. At every open (<see cref="Show"/>), and whenever the window or the box changes size while the box
        /// is up (<see cref="BoxGeometry"/>).
        /// </summary>
        private void Place()
        {
            if (_box == null || _layer == null || _box.layout.width <= 0) return;
            var box = _box.layout;
            var room = _layer.layout;
            var corner = box.position;
            if (!float.IsNaN(_left.x) && !float.IsNaN(_left.y))
                corner = new Vector2(_left.x * Mathf.Max(0f, room.width - box.width), _left.y * Mathf.Max(0f, room.height - box.height));
            MoveTo(corner);
        }

        /// <summary>
        /// The window changed size, or so did the box (a narrower window re-wraps its note): a box that is up is put back where
        /// it belongs, on screen. A closed box is not looked at.
        /// </summary>
        private void BoxGeometry(GeometryChangedEvent e)
        {
            if (!Shown) return;
            Place();
        }

        /// <summary>For checks (lane B409): one move of a drag that is on, the pointer at <paramref name="pointer"/> (the panel's units).</summary>
        internal void DragMoveForTest(Vector2 pointer) => MoveTo(ToLayer(pointer) - _grab);

        // ---- close --------------------------------------------------------------------------------------------------------

        /// <summary>Ctrl+Enter: the box goes, the game runs again, and the report is written on a worker.</summary>
        private void Submit()
        {
            SaveAsked++;
            long t0 = Stopwatch.GetTimestamp();
            var d = _data;
            if (_state != State.Open || d == null) return;
            using var submitted = new ReportTrace.Span("report: submit");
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
            CancelAsked++;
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
            Discard(_map);
            _map = null;
            Debug.Log("ffx: report: cancelled; nothing is kept");
        }

        private void Release()
        {
            EndDrag(); // lane B409: the drag ends with the box; where it was left is kept for the next open
            Moved = false;
            if (_layer != null)
            {
                OptionsPanel.Move(_layer, false);
                _layer.pickingMode = PickingMode.Ignore;
                _layer.EnableInClassList(DraggingClass, false);
                _layer.EnableInClassList(MovedClass, false);
            }
            _input?.Blur();
            if (GameHost.Instance is { } host)
            {
                if (_held) host.HoldPause(PauseOwner, false);
                host.Capture(this, false);
                // Keep Enter (from Ctrl+Enter) or Esc held at close from firing Confirm/Cancel in the game on the next frame.
                GameInput.BlockHeldInput();
                FfxuKeys.BlockHeld();
            }
            _held = false;
            _shieldUntil = Time.frameCount + 1;
        }

        private async Task FinishAsync()
        {
            var d = _data;
            if (d == null) return;
            string folder = await Task.Run(() => NewFolder(d)); // nothing is made until the report is written
            ReportTrace.Mark("report: folder named");
            string? error = null;
            KeptPng? map = null, shot = null; // written below, and freed in any case
            try
            {
                SaveEntry? quick = null;
                if (_quick != null)
                {
                    var (ok, entry) = await Wait(_quick, QuickSaveSeconds);
                    ReportTrace.Mark("report: quick save awaited");
                    quick = ok ? entry : null;
                    d.QuickSave = quick == null
                        ? "not made: the save was refused or did not finish (the game's own notice said why)"
                        : $"made: {SaveName(quick)} (a copy is in {BugReportFiles.QuickSaveFolderLabel})";
                }
                (string File, string Thumbnail, string Text)? last = null;
                if (_lastSave != null) { var (ok, value) = await Wait(_lastSave, FileSeconds); last = ok ? value : null; }
                ReportTrace.Mark("report: last save awaited");
                d.LastSave = last == null ? "none found in the data folder"
                    : last.Value.Text + $" (a copy is in {BugReportFiles.LastSaveFolderLabel})";
                if (_map != null)
                {
                    var (ok, png) = await Wait(_map, FileSeconds);
                    ReportTrace.Mark("report: map awaited");
                    map = ok ? png : null;
                    if (!ok) Discard(_map);
                    if (map == null) d.MapMissing = "the room has a map, but its picture did not arrive";
                }
                d.HasMap = map != null;
                if (folder.Length != 0 && _shot != null)
                {
                    var (ok, png) = await Wait(_shot, FileSeconds);
                    shot = ok ? png : null;
                    if (!ok) Discard(_shot);
                }
                else Discard(_shot); // review of B140: no folder, nothing written; its bytes are freed
                ReportTrace.Mark("report: screenshot awaited");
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
            ReportTrace.Mark("report: report text ready");
                error = await Task.Run(() =>
                {
                    ReportTrace.Mark("report: writing began");
                    string? failure = BugReportFiles.Write(folder, d, copies, shot, log, map);
                    ReportTrace.Mark("report: writing ended");
                    return failure;
                });
            }
            catch (Exception exception) { error = exception.Message; }
            finally { map?.Dispose(); shot?.Dispose(); }
            ReportTrace.Mark("report: files written");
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
            // Lane B140: the kernel's reading comes first. A quota's hold can land while it is taken (18.5 ms of one run's
            // toast frame): taken after the clock started, that hold was the toast's own time, with nothing to take out.
            var begun = BoxHold.Take();
            long t0 = Stopwatch.GetTimestamp();
            using var done = new ReportTrace.Span("report: toast");
            Stage("toast");
            LastFolder = folder;
            LastError = error ?? "";
            string shown = folder.Length == 0 ? "(no folder could be made)" : BugReportFiles.Shown(Paths.Data, folder);
            if (error == null)
            {
                ReportCount++;
                Debug.Log($"ffx: report: saved {shown} ({string.Join(", ", _data?.Files ?? new List<string>())})");
                UI.Ui.Instance?.Notice("Report saved: " + shown);
            }
            else
            {
                Debug.LogError($"ffx: report: {shown} could not be finished: {error}");
                UI.Ui.Instance?.Notice("The report could not be saved: " + error);
            }
            // the toast's own span: what the gate reads for a frame (<see cref="BoxHold.OwnWork"/>): the main thread's own CPU
            // time in it, else its time with the box's hold taken out (the span is not a whole frame)
            _doneRawMs = Ms(Stopwatch.GetTimestamp() - t0);
            var ended = BoxHold.Take();
            double held = BoxHold.HoldMs(begun, ended, _doneRawMs);
            _doneMs = BoxHold.OwnWork(_doneRawMs, held < BoxHold.LeastMs ? 0 : held, BoxHold.ThreadMs(begun, ended));
            StopMeasuring();
            _state = State.Idle;
            if (_trace) ReportTrace.Dump(_keyFrame); // the lines are written now, after the last frame was measured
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

        private static string CameraModeText()
        {
            var asked = Cameras.CameraModes.Asked;
            var drawn = Cameras.CameraModes.Instance is { } cm ? cm.Drawn : asked;
            return drawn == asked ? asked.ToString() : $"{asked} (drawing {drawn})";
        }

        // ---- the costs ----------------------------------------------------------------------------------------------------

        private static ProfilerRecorder TryRecorder(ProfilerCategory category, string name)
        {
            try { return ProfilerRecorder.StartNew(category, name); }
            catch (ArgumentException) { return default; }
        }

        private void EnsureRecorders()
        {
            if (_recordersOpen) return;
            _main = TryRecorder(ProfilerCategory.Internal, "Main Thread");
            _presentWait = TryRecorder(ProfilerCategory.Render, "CPU Main Thread Present Wait Time");
            _present = TryRecorder(ProfilerCategory.Render, "Gfx.WaitForPresentOnGfxThread");
            _fps = TryRecorder(ProfilerCategory.Internal, "WaitForTargetFPS");
            _render = TryRecorder(ProfilerCategory.Render, "CPU Render Thread Frame Time");
            _gpu = TryRecorder(ProfilerCategory.Render, "GPU Frame Time");
            _recordersOpen = true;
        }

        private void DisposeRecorders()
        {
            if (!_recordersOpen) return;
            _recordersOpen = false;
            if (_main.Valid) _main.Dispose();
            if (_presentWait.Valid) _presentWait.Dispose();
            if (_present.Valid) _present.Dispose();
            if (_fps.Valid) _fps.Dispose();
            if (_render.Valid) _render.Dispose();
            if (_gpu.Valid) _gpu.Dispose();
        }

        /// <summary>Lane B231: records the display frame that just ended into <see cref="_frameRing"/> with zero allocation.</summary>
        private void RecordFrameTime()
        {
            if (!_recordersOpen) EnsureRecorders();
            // Do not record throttled/non-rendered minimized ticks (B61/B81) or the single wake-up sleep frame.
            if (BackgroundPower.State == WindowState.Hidden || !OnDemandRendering.willCurrentFrameRender)
            {
                _skipNextFrameTime = true;
                return;
            }
            if (_skipNextFrameTime)
            {
                _skipNextFrameTime = false;
                return;
            }
            float gapMs = Time.unscaledDeltaTime * 1000f;
            float mainWork = -1f;
            if (_main.Valid && _main.LastValue > 0)
            {
                double wait = Math.Max(Ms(_presentWait), Ms(_present)) + Ms(_fps);
                mainWork = (float)Math.Max(0.0, _main.LastValue * 1e-6 - wait);
            }
            double render = Ms(_render);
            double gpu = Ms(_gpu);
            _frameRing.Add(Time.realtimeSinceStartupAsDouble, gapMs, mainWork,
                render > 0.0 ? (float)render : -1f,
                gpu > 0.0 ? (float)gpu : -1f);
        }

        private void StartMeasuring()
        {
            if (_measuring) StopMeasuring();
            _frames.Clear(); _renderTimes.Clear(); _gpuTimes.Clear(); _heavy.Clear(); _stages.Clear();
            _keyFrameMs = -1; _longestMs = 0; _longestAt = 0; _doneRawMs = 0;
            // lane B567: the key's frame is counted from here. With the loop (<see cref="UI.PcMenuMeasurements"/>) the samples
            // read its readings, which bound the key's frame; without it that frame starts from no reading (review of B567,
            // <see cref="NoReading"/>), and the samples after it read the clock from one to the next
            _lastReading = NoReading;
            _lastCollections = GC.CollectionCount(0);
            _lastAllocated = AllocCounter.TotalBytes();
            // lane B567: FFXU's parts of the main thread's time for these frames, where the frame-telemetry collector is not
            // reading the same probe (it resets the parts in its own LateUpdate)
            _probeBorrowed = !TelemetryProbe.Active && !FrameTelemetryCollector.Collecting;
            if (_probeBorrowed) { TelemetryProbe.Active = true; TelemetryProbe.ResetFrame(); }
            _keyFrame = Time.frameCount;
            if (_trace)
            {
                // before the first sample: the counters of the frames to come, read at each frame's start
                if (!_traceHooked) { UI.PcMenuMeasurements.FrameStarted += ReportTrace.FrameStart; _traceHooked = true; }
                ReportTrace.Begin(_keyFrame);
            }
            EnsureRecorders();
            _measuring = true;
        }

        /// <summary>One frame's figures (the profiler's are the last frame's): the main thread's time less its waits, and the
        /// readings around the frame for the box's hold on it (<see cref="MakeCosts"/>): those of the player loop's first step
        /// when the run has <see cref="UI.PcMenuMeasurements"/>, else those taken here. With the trace on
        /// (<see cref="ReportTrace"/>), the frame's systems are taken here for its line. Lane B567: also what the frame was
        /// made of (<see cref="FrameCost"/>, <see cref="_parts"/>), for the cost line's word on the key's frame and the
        /// longest, with or without the trace.</summary>
        private void Sample()
        {
            double present = Math.Max(Ms(_presentWait), Ms(_present)), fps = Ms(_fps), render = Ms(_render), gpu = Ms(_gpu);
            if (_main.Valid && _main.LastValue > 0)
            {
                double work = Math.Max(0, _main.LastValue * 1e-6 - present - fps);
                int rel = Time.frameCount - 1 - _keyFrame;
                UI.PcMenuMeasurements? loop = UI.PcMenuMeasurements.Current;
                int collections = GC.CollectionCount(0);
                long allocated = AllocCounter.TotalBytes();
                // the main thread's clock: the loop's reading of this frame's start, else one taken here
                BoxHold.Reading end = loop != null ? loop.NowHold : BoxHold.Take();
                _frames.Add(new FrameCost
                {
                    Work = work,
                    Start = loop != null ? loop.LastHold : _lastReading,
                    End = end,
                    UpdateMs = loop?.LastPhaseMs(0) ?? 0,
                    LateUpdateMs = loop?.LastPhaseMs(1) ?? 0,
                    PanelsMs = loop?.LastPhaseMs(2) ?? 0,
                    RenderMs = loop?.LastPhaseMs(3) ?? 0,
                    PresentMs = loop?.LastPhaseMs(4) ?? 0,
                    Collections = Math.Max(0, collections - _lastCollections),
                    Allocated = allocated < 0 || _lastAllocated < 0 ? -1 : Math.Max(0, allocated - _lastAllocated),
                });
                _lastReading = end;
                _lastCollections = collections;
                _lastAllocated = allocated;
                if (_probeBorrowed)
                {
                    int at = _frames.Count - 1;
                    if (at < 256)
                        for (int part = 0; part < TelemetryPartInfo.WorkPartCount; part++)
                            _parts[at * TelemetryPartInfo.WorkPartCount + part] = TelemetryProbe.ReadPartMs((TelemetryPart)part);
                    TelemetryProbe.ResetFrame();
                }
                if (work > _longestMs) { _longestMs = work; _longestAt = rel; }
                if (work > HeavyMs) _heavy.Add("+" + rel + ": " + work.ToString("F0", CultureInfo.InvariantCulture));
                if (_keyFrameMs < 0) _keyFrameMs = work;
                if (_trace) ReportTrace.Sample(work, present, fps, render, gpu, FrameSystems(work));
            }
            if (render > 0) _renderTimes.Add(render);
            if (gpu > 0) _gpuTimes.Add(gpu);
        }
        private static double Ms(ProfilerRecorder r) => r.Valid && r.LastValue > 0 ? r.LastValue * 1e-6 : 0;

        private void StopMeasuring()
        {
            if (!_measuring) return;
            _measuring = false;
            LastCosts = MakeCosts();
            // after the cost line read the probe's parts
            if (_probeBorrowed) { TelemetryProbe.Active = false; _probeBorrowed = false; }
        }

        /// <summary>
        /// The report's costs, once the last frame was measured: each frame's own work (<see cref="BoxHold.OwnWork"/>: the
        /// main thread's CPU time in it, else its time without the box's hold on it, <see cref="FrameCost"/>,
        /// <see cref="BoxHold.HoldMs"/>); the profiler's own figures are kept beside them. Lane B567: also which frame is the
        /// longest, and what it and the key's frame were made of (<see cref="FrameLine"/>).
        /// </summary>
        private Costs MakeCosts()
        {
            var work = new List<double>(_frames.Count);
            double held = 0, raw = 0, longest = -1, longestHold = 0;
            int heldAt = 0, heldFrames = 0, longestAt = 0, clockAt = 0;
            double clockHold = 0;
            for (int i = 0; i < _frames.Count; i++)
            {
                FrameCost f = _frames[i];
                double hold = f.Bounded ? BoxHold.HoldMs(f.Start, f.End, f.Work) : 0;
                if (f.Work > raw) { raw = f.Work; clockAt = i; clockHold = hold; }
                if (hold < BoxHold.LeastMs) hold = 0;
                else
                {
                    heldFrames++;
                    if (hold > held) { held = hold; heldAt = i; }
                }
                double own = BoxHold.OwnWork(f.Work, hold, f.CpuMs);
                if (own > longest) { longest = own; longestAt = i; longestHold = hold; }
                work.Add(own);
            }
            string longestFrame = "", keyFrame = "", clockFrame = "";
            double longestCpu = 0, keyCpu = 0;
            if (_frames.Count > 0)
            {
                // the longest is taken per frame, so two frames with one time name the first
                longestFrame = FrameLine("the longest frame +" + longestAt, longestAt, longestHold);
                longestCpu = _frames[longestAt].CpuMs;
                keyFrame = FrameLine("the key's frame", 0, 0);
                keyCpu = _frames[0].CpuMs;
                // lane B567: the frame with the most time to it by the clock, when the gate read another: it says whether
                // the report kept the main thread waiting (a read-back, a file) or the box did (it is raw_longest_ms's frame)
                if (clockAt != longestAt)
                    clockFrame = FrameLine("the longest by the clock +" + clockAt, clockAt, clockHold);
            }
            return new Costs(_gatherMs, _dumpMs, Math.Max(_keyFrameMs, 0), _boxMs, _submitMs, _doneMs, work, _renderTimes, _gpuTimes,
                (Time.realtimeSinceStartupAsDouble - _beganAt) * 1000, _beginMs, string.Join(", ", _heavy), string.Join(", ", _stages),
                string.Format(CultureInfo.InvariantCulture, "the place's name {0:F2}, the actors {1:F2}, the snapshot dump {2:F2}, the hold {3:F2}; the room's map, drawn once the box is up, {4:F2}; the longest frame +{5} ({6:F2} ms)",
                    _placeMs, _actorsMs, _dumpMs, _holdMs, _stillMs, _longestAt, _longestMs),
                held, heldAt, heldFrames, raw, _doneRawMs, SystemInfo.graphicsDeviceType.ToString(),
                longestAt, longestCpu, keyCpu, longestFrame, keyFrame, clockFrame);
        }

        /// <summary>
        /// Lane B567: one measured frame of the report for the cost line, named by what the figures say of it: its work as
        /// the profiler counted it (and the box's hold taken out of it, with that hold), the main thread's own CPU time in it
        /// (what the gate reads),
        /// the player loop's phases as <see cref="UI.PcMenuMeasurements"/> timed the frame, the collector's collections in
        /// it, the bytes every thread allocated in it, and FFXU's parts of the main thread's time, largest first.
        /// </summary>
        private string FrameLine(string name, int frame, double holdMs)
        {
            FrameCost f = _frames[frame];
            var c = CultureInfo.InvariantCulture;
            var b = new StringBuilder(360);
            b.Append(name).Append(": work ").Append(f.Work.ToString("F2", c)).Append(" ms");
            if (holdMs >= BoxHold.LeastMs) b.Append(", the box's hold ").Append(holdMs.ToString("F2", c)).Append(" ms of it taken out");
            // the gate reads the CPU time where it is known (<see cref="BoxHold.OwnWork"/>): what the profiler's figure has
            // besides it, the thread waited for, or was kept off its processor by the box
            if (f.CpuMs > 0)
                b.Append("; the main thread's own CPU ").Append(f.CpuMs.ToString("F2", c)).Append(" ms (the gate's figure; ")
                    .Append(f.Work - f.CpuMs >= BoxHold.LeastMs ? "the rest of the work it waited, or was kept off its processor" : "it worked")
                    .Append(')');
            else b.Append("; the main thread's own CPU not read (the gate read the work)");
            if (f.UpdateMs + f.LateUpdateMs + f.PanelsMs + f.RenderMs + f.PresentMs > 0)
                b.Append("; update ").Append(f.UpdateMs.ToString("F2", c)).Append(", late update ").Append(f.LateUpdateMs.ToString("F2", c))
                    .Append(", panels ").Append(f.PanelsMs.ToString("F2", c)).Append(", render ").Append(f.RenderMs.ToString("F2", c))
                    .Append(", present ").Append(f.PresentMs.ToString("F2", c)).Append(" ms");
            b.Append("; ").Append(f.Collections).Append(f.Collections == 1 ? " collection" : " collections");
            if (f.Allocated >= 0) b.Append(", ").Append((f.Allocated / 1024d).ToString("F0", c)).Append(" KB allocated");
            if (_probeBorrowed)
            {
                // largest first: at most four are named, a part under 0.05 ms is not
                var named = new List<int>(TelemetryPartInfo.WorkPartCount);
                for (int part = 0; part < TelemetryPartInfo.WorkPartCount; part++)
                    if (frame < 256 && _parts[frame * TelemetryPartInfo.WorkPartCount + part] >= 0.05f) named.Add(part);
                named.Sort((x, y) => _parts[frame * TelemetryPartInfo.WorkPartCount + y].CompareTo(_parts[frame * TelemetryPartInfo.WorkPartCount + x]));
                if (named.Count > 0)
                {
                    b.Append("; FFXU's parts ");
                    for (int i = 0; i < named.Count && i < 4; i++)
                    {
                        if (i > 0) b.Append(", ");
                        b.Append(TelemetryPartInfo.ShortNames[named[i]]).Append(' ').Append(_parts[frame * TelemetryPartInfo.WorkPartCount + named[i]].ToString("F2", c));
                    }
                }
            }
            return b.ToString();
        }

        // ---- the self-check -----------------------------------------------------------------------------------------------

        /// <summary>
        /// <c>--selftest-bug-report [--bug-report-when=field|battle|menu|cutscene] [--battle=F,G,N] [--bug-report-text=…]
        /// [--bug-report-drag=DX,DY]</c>: opens the box where asked, types the text, drags the box by DX,DY panel units (120,60
        /// by default; lane B409), files the report as the player would, and ends the run with PASS or FAIL.
        /// </summary>
        private void SelfTest(GameHost host, FfxGame game)
        {
            var s = host.View.Current;
            if (s == null) { if (TimedOut()) Fail("no game state"); return; }
            double now = Time.realtimeSinceStartupAsDouble;
            if (Field(s) && _fieldAt == 0) _fieldAt = now;
            if (_testWhen != "cutscene" && _fieldAt == 0)
            {
                // without a save the run stands at the title and the control never comes: the same 120 s as the other
                // waits end it (before B237's review it ran on until its runner's time was up)
                if (TimedOut()) Fail($"the field never came (the player's control {s.World.PlayerControl}, captured {host.Captured})");
                return;
            }
            if (_testWhen != "cutscene" && now - _fieldAt < SettleSeconds) return; // the look's set-up first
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

        /// <summary><c>--bug-report-drag=DX,DY</c>: how far, in panel units, the self-check drags the box; 120 right and 60 down
        /// when it is not given or does not read as two numbers.</summary>
        private static Vector2 SelfTestDragAsked(string? arg)
        {
            var asked = new Vector2(120f, 60f);
            if (arg == null) return asked;
            string[] parts = arg.Split(',');
            return parts.Length == 2 && float.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out float x)
                && float.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out float y) ? new Vector2(x, y) : asked;
        }

        /// <summary>The field with the player's control, out of a room change: where the game takes the menu key.</summary>
        private static bool Field(Snapshot s) =>
            s.World.PlayerControl && !s.World.Battle && !s.World.MapChange && !s.World.SceneLoading;

        private void SelfTestOpen()
        {
            double now = Time.realtimeSinceStartupAsDouble;
            if (_testStage == 1 && now >= _testAt)
            {
                _input!.SetValueWithoutNotify(_testText);
                _testStage = 2;
                _testAt = now + 0.4;
            }
            else if (_testStage == 2 && now >= _testAt)
            {
                // lane B409: the check's own typing before anything is touched, to know that it can reach the field at all (read at
                // the next step)
                _testTypeNote = SelfTestType(TestBefore);
                _testStage = 3;
                _testAt = now + 0.4;
            }
            else if (_testStage == 3 && now >= _testAt)
            {
                _testTypedBefore = SelfTestTyped(TestBefore, out _testBeforeNote);
                _testBeforeNote = _testTypedBefore ? "" : " (" + _testBeforeNote + ")"; // for the log
                _input!.SetValueWithoutNotify(_testText);
                Stage("box shot");
                _boxShot = Capture(); // the box as it comes up
                _testBoxBefore = _box!.worldBound;
                // lane B409: a click on the title row is no drag (read at the next step); the frames until then, with the box
                // up and nothing happening, are what the drag's frames are set against
                SelfTestClick();
                _testIdleAt = AllocCounter.TotalBytes();
                _testIdleFrom = Time.frameCount;
                _testStage = 4;
                _testAt = now + 0.3;
            }
            else if (_testStage == 4 && now >= _testAt)
            {
                SelfTestDragBegan();
                _testIdleBytes = AllocCounter.TotalBytes() - _testIdleAt;
                _testIdleFrames = Time.frameCount - _testIdleFrom;
                _testDragAt = AllocCounter.TotalBytes();
                _testDragFromFrame = Time.frameCount;
                _testStage = 5;
                _testAt = now + 0.35;
            }
            else if (_testStage == 5 && now >= _testAt)
            {
                // 0.3 s into the drag: the dim has faded (read for the log); the rest of the way, and a still while the box is
                // still dragged
                _testDimDragging = _layer!.resolvedStyle.backgroundColor.a;
                SelfTestDragMoved(1f);
                _testDraggingShot = Capture();
                _testStage = 6;
                _testAt = now + 0.4;
            }
            else if (_testStage == 6 && now >= _testAt)
            {
                SelfTestDragEnded();
                _testDragBytes = AllocCounter.TotalBytes() - _testDragAt;
                _testDragFrames = Time.frameCount - _testDragFromFrame;
                _testStage = 7;
                _testAt = now + 0.5;
            }
            else if (_testStage == 7 && now >= _testAt)
            {
                // 0.4 s after the release: the dim is light (read for the log); a still of the box where it was left; and typing
                // right after the drag (read at the next step)
                _testDimAfter = _layer!.resolvedStyle.backgroundColor.a;
                _testDraggedShot = Capture();
                _testTypeNote = SelfTestType(TestTyped);
                _testStage = 8;
                _testAt = now + 0.4;
            }
            else if (_testStage == 8 && now >= _testAt)
            {
                _testTyped = SelfTestTyped(TestTyped, out string note);
                if (_testTyped) { SelfTestTypedAfterDrag(); return; }
                // Not reached: with the focus asked for again, typing says whether the field or the check's own keys are at fault
                _testTypeNote += "; " + note + "; the focus " + (FieldHasFocus ? "still in the field" : "elsewhere")
                    + "; with the focus asked for again: ";
                _input!.Focus();
                SelfTestType(TestTyped);
                _testStage = 9;
                _testAt = now + 0.4;
            }
            else if (_testStage == 9 && now >= _testAt)
            {
                if (SelfTestTyped(TestTyped, out string again)) _testTypeNote += "typing reaches the field";
                else _testTypeNote += "typing still does not reach the field (" + again + ")";
                SelfTestTypedAfterDrag();
            }
        }

        /// <summary>
        /// The self-check's pointer (lane B409): a mouse event as the panel gives it to the box. The press goes to the title row,
        /// the moves and the release to the box, which has the pointer then. No mouse button is held, so the drag is kept by
        /// <see cref="DragHoldForTest"/>. Answers the pointer's id.
        /// </summary>
        private int SelfTestPointer(EventType type, Vector2 at)
        {
            var mouse = new UnityEngine.Event { type = type, button = 0, mousePosition = at };
            EventBase e;
            if (type == EventType.MouseDown) e = PointerDownEvent.GetPooled(mouse);
            else if (type == EventType.MouseUp) e = PointerUpEvent.GetPooled(mouse);
            else e = PointerMoveEvent.GetPooled(mouse);
            var to = type == EventType.MouseDown ? _titleRow! : _box!;
            using (e)
            {
                e.target = to;
                to.SendEvent(e);
                return (e as IPointerEvent)?.pointerId ?? -1;
            }
        }

        /// <summary>A click on the title row that is no drag: the press and its release at one place.</summary>
        private void SelfTestClick()
        {
            var on = _titleRow!.worldBound.center;
            SelfTestPointer(EventType.MouseDown, on);
            SelfTestPointer(EventType.MouseUp, on);
        }

        /// <summary>What the click did, then the drag's first half: the press on the title row and ten moves of the held pointer.</summary>
        private void SelfTestDragBegan()
        {
            if (Moved || Dragging || _box!.worldBound.min != _testBoxBefore.min)
                _testDragProblems.Add("a click on the title row moved the box");
            DragHoldForTest = true;
            _testDragFrom = _titleRow!.worldBound.center;
            _testMoves = 0; _testMoveBytes = 0;
            _testMoveAllocs = 0; _testMoveAllocAt = -1; _testMoveAllocMax = 0;
            _testPointer = SelfTestPointer(EventType.MouseDown, _testDragFrom);
            _testCaptured = _box.HasPointerCapture(_testPointer);
            SelfTestDragMoved(0.5f);
        }

        /// <summary>Part <paramref name="way"/> (0..1) of the drag's way, in ten moves of the held pointer.</summary>
        private void SelfTestDragMoved(float way)
        {
            for (int i = 1; i <= 10; i++) SelfTestPointer(EventType.MouseMove, _testDragFrom + _testDrag * (way * i / 10f));
        }

        /// <summary>
        /// The release, and what the drag did: the box went as far as the window allows and no further, it is wholly on screen,
        /// the drag ended with the release, and the field kept the focus and its text (lane B135).
        /// </summary>
        private void SelfTestDragEnded()
        {
            SelfTestPointer(EventType.MouseUp, _testDragFrom + _testDrag);
            DragHoldForTest = false;
            var box = _box!.worldBound;
            var panel = _layer!.worldBound;
            _testBoxAfter = box;
            _testDragGot = box.min - _testBoxBefore.min;
            Vector2 from = _testBoxBefore.min - panel.min; // the box's corner in the window, before
            Vector2 allowed = new(
                Mathf.Clamp(from.x + _testDrag.x, 0f, Mathf.Max(0f, panel.width - box.width)) - from.x,
                Mathf.Clamp(from.y + _testDrag.y, 0f, Mathf.Max(0f, panel.height - box.height)) - from.y);
            if (Mathf.Abs(_testDragGot.x - allowed.x) > 0.75f || Mathf.Abs(_testDragGot.y - allowed.y) > 0.75f)
                _testDragProblems.Add($"the box moved by ({_testDragGot.x:F1}, {_testDragGot.y:F1}), not by ({allowed.x:F1}, {allowed.y:F1})");
            if (box.xMin < panel.xMin - 0.75f || box.yMin < panel.yMin - 0.75f || box.xMax > panel.xMax + 0.75f || box.yMax > panel.yMax + 0.75f)
                _testDragProblems.Add("the box is not wholly on screen");
            if (!_testCaptured) _testDragProblems.Add("the box did not take the pointer");
            if (Dragging) _testDragProblems.Add("the drag did not end with the release");
            if (!Moved) _testDragProblems.Add("the box does not count as moved");
            _testFocusKept = FieldHasFocus;
            if (!_testFocusKept) _testDragProblems.Add("the field lost the focus in the drag");
            if (TypedText != _testText) _testDragProblems.Add("the field's text changed in the drag");
        }

        /// <summary>True while the panel's focus is the field's own: the panel answers the field itself, not the text inside it.</summary>
        private bool FieldHasFocus
        {
            get
            {
                var input = _input;
                if (input?.panel?.focusController.focusedElement is not VisualElement focused) return false;
                return ReferenceEquals(focused, input) || input.Contains(focused);
            }
        }

        /// <summary>Where the focus is and where the keys went: the note for the log.</summary>
        private string SelfTestTypeNote(VisualElement? focused, VisualElement? to)
        {
            string where = focused == null ? "nowhere" : "on " + focused.GetType().Name + "." + focused.name;
            string keys = to == null ? "nothing" : to.GetType().Name + "." + to.name;
            return "the focus " + where + ", the keys to " + keys + ", at most " + _input!.maxLength + " characters";
        }

        /// <summary>
        /// Types <paramref name="text"/> to the field, as the panel's own key events would: to the text element of what has the
        /// focus (lane B409). Whether the field took it is read later. Says where the focus is and where the keys went.
        /// </summary>
        private string SelfTestType(string text)
        {
            var focused = _input!.panel?.focusController.focusedElement as VisualElement;
            VisualElement? to = focused == null ? null : focused.Q<TextElement>() ?? focused; // nothing has the focus: nothing to type to
            foreach (char ch in text)
            {
                if (to == null) break;
                using var e = KeyDownEvent.GetPooled(new UnityEngine.Event { type = EventType.KeyDown, character = ch, keyCode = KeyCode.None });
                e.target = to;
                to.SendEvent(e);
            }
            return SelfTestTypeNote(focused, to);
        }

        /// <summary>
        /// Whether <paramref name="typed"/> got into the field and nothing else of <paramref name="was"/> changed: once, or again when
        /// the check typed twice. The check does not place the caret, so the text may sit anywhere: the check puts its own text into
        /// the field and the field keeps its old caret (lane B409: seen at index 35 in the headless player, after the check's earlier
        /// typing). A player types at their own caret, which the drag does not touch. Pure, for the EditMode tests.
        /// </summary>
        internal static bool SelfTestTookTyping(string text, string was, string typed) =>
            typed.Length > 0 && text.Length > was.Length && text.Replace(typed, "") == was;

        /// <summary>
        /// Lane B409: whether the check's typing got into the field (see <see cref="SelfTestTookTyping"/>); <paramref name="note"/>
        /// says what the field reads when it did not.
        /// </summary>
        private bool SelfTestTyped(string typed, out string note)
        {
            string text = TypedText;
            bool ok = SelfTestTookTyping(text, _testText, typed);
            note = ok ? "" : text == _testText ? "the field reads as before"
                : "the field reads " + text.Length + " characters, the typed text at " + text.IndexOf(typed);
            return ok;
        }

        /// <summary>
        /// The typed text reached the field right after the drag (lane B409). The report keeps the check's own text.
        /// </summary>
        private void SelfTestTypedAfterDrag()
        {
            if (!_testTyped) _testDragProblems.Add("typing did not reach the field right after the drag");
            _input!.SetValueWithoutNotify(_testText);
            Submit();
        }

        /// <summary>Lane B409: what the self-check's drag did, one line for the log: the box's rectangles (panel units, and pixels), the
        /// dim, the field, and what the moves allocated.</summary>
        private string SelfTestDragLine()
        {
            var panel = _layer!.worldBound;
            float px = panel.height > 0f ? Screen.height / panel.height : 0f; // pixels in a panel unit
            string Units(Rect r) => $"({r.xMin:F1}, {r.yMin:F1}, {r.width:F1} x {r.height:F1})";
            string Pixels(Rect r) => px > 0f ? $"({r.xMin * px:F0}, {r.yMin * px:F0}, {r.width * px:F0} x {r.height * px:F0})" : "-";
            float idle = _testIdleFrames > 0 ? _testIdleBytes / (float)_testIdleFrames : 0f, drag = _testDragFrames > 0 ? _testDragBytes / (float)_testDragFrames : 0f;
            bool clamped = Mathf.Abs(_testDragGot.x - _testDrag.x) > 0.75f || Mathf.Abs(_testDragGot.y - _testDrag.y) > 0.75f;
            string moves = _testMoveAllocs > 0 ? $" ({_testMoveAllocs} of them: the first is move {_testMoveAllocAt}, the most {_testMoveAllocMax} B)" : "";
            var ui = UI.Ui.Instance;
            return "ffx: selftest: bug report: drag:" +
                $" window {Screen.width}x{Screen.height}, panel {panel.width:F0}x{panel.height:F0} (x {px:F3} px a unit), UI scale {(ui != null ? ui.ScaleSetting : 0f):F2}" +
                $"; the box before {Units(_testBoxBefore)} px {Pixels(_testBoxBefore)}" +
                $", after {Units(_testBoxAfter)} px {Pixels(_testBoxAfter)}" +
                $"; asked ({_testDrag.x:F0}, {_testDrag.y:F0}), moved ({_testDragGot.x:F1}, {_testDragGot.y:F1})" + (clamped ? " (clamped at the window's edge)" : "") +
                $"; the dim {_testDimDragging:F2} while dragging, {_testDimAfter:F2} after" +
                $"; the field {(_testFocusKept ? "kept" : "lost")} the focus and its text; typing {(_testTyped ? "reached" : "did not reach")} the field right after the drag" +
                " (before anything was touched it " + (_testTypedBefore ? "reached" : "did not reach") + " the field" + _testBeforeNote +
                "; " + _testTypeNote + ")" +
                $"; {_testMoves} moves allocated {_testMoveBytes} B" + moves +
                $"; whole frames with the box up: {_testIdleFrames} idle {_testIdleBytes} B ({idle:F0} B a frame)" +
                $", {_testDragFrames} dragging {_testDragBytes} B ({drag:F0} B a frame)" +
                $"; stills bug-report-box-, bug-report-dragging-, bug-report-dragged-{_testWhen}.png";
        }

        private bool TimedOut() => Time.realtimeSinceStartupAsDouble - _startedAt > TimeoutSeconds;

        private void SelfTestDone()
        {
            SelfTestStill(_boxShot, $"bug-report-box-{_testWhen}.png");
            _boxShot = null;
            SelfTestStill(_testDraggingShot, $"bug-report-dragging-{_testWhen}.png"); // lane B409: while the box is dragged
            _testDraggingShot = null;
            SelfTestStill(_testDraggedShot, $"bug-report-dragged-{_testWhen}.png"); // and once it has been moved
            _testDraggedShot = null;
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
                // lane B231: the report carries recent frame times in report.md and snapshot.txt
                if (d.FrameTimes == null || d.FrameTimes.Count == 0) { ok = false; why += " (no frame-time samples captured)"; }
                else
                {
                    string md = File.ReadAllText(Path.Combine(LastFolder, BugReportFiles.MarkdownFile));
                    string snap = File.ReadAllText(Path.Combine(LastFolder, BugReportFiles.SnapshotFile));
                    if (!md.Contains("## Frame times", StringComparison.Ordinal)) { ok = false; why += " (report.md missing ## Frame times)"; }
                    if (!snap.Contains("== FrameTimes ==", StringComparison.Ordinal)) { ok = false; why += " (snapshot.txt missing == FrameTimes ==)"; }
                }
            }
            if (_testDragProblems.Count != 0) { ok = false; why += (why.Length == 0 ? "" : "; ") + "drag: " + string.Join("; ", _testDragProblems); }
            End:
            var lines = new List<string>();
            if (Directory.Exists(LastFolder)) List(LastFolder, LastFolder, lines);
            string report = $"ffx: selftest: bug report: {BugReportFiles.Shown(Paths.Data, LastFolder)}" +
                (d == null ? "" : $"; place {d.PlaceName}; {d.Mode}; quick save {d.QuickSave}; last save {d.LastSave}; the screenshot dark {d.ScreenshotBlank}, taken {1 + _shotTries} times") +
                $"; files: {(lines.Count == 0 ? "none" : string.Join(", ", lines))}; {LastCosts.Line()}";
            if (ok) Debug.Log(report); else Debug.LogError(report);
            Debug.Log(SelfTestDragLine()); // lane B409: the drag's rectangles and readings, for whoever looks at the stills
            string line = $"ffx selftest: {(ok ? "PASS" : "FAIL")} (selftest-bug-report: {why})";
            if (ok) Debug.Log(line); else Debug.LogError(line);
            _selfTest = 0;
            enabled = false;
            SelfTestExit.Quit(ok ? 0 : 1);
        }

        /// <summary>A still of the box from the self-check, written to the data folder if it arrived; its bytes are freed either way.</summary>
        private void SelfTestStill(Task<KeptPng?>? shot, string file)
        {
            if (shot is { IsCompletedSuccessfully: true } taken && taken.Result is { } picture)
            {
                try { picture.WriteTo(Path.Combine(Paths.Data, file)); }
                catch (IOException) { }
            }
            Discard(shot); // written or not, its bytes are freed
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
            SelfTestExit.Quit(1);
        }
    }

    /// <summary>
    /// Lane B140: what the box took from a frame: the time the player's threads were kept off the processors. A run the tools
    /// start sits in a control group with a CPU quota (400% on the hidden boxes), and the player asks for more (measured: 5-7
    /// cores while the Besaid field runs uncapped, 2-3 of them in the engine's job workers), so most quota periods end with the
    /// kernel holding every thread of the player until the next period begins, for 14-40 ms. Whichever frame is running then is
    /// that much longer with no work in it. That, not the report, was the 20 ms bug-report frame of release 089: its main thread
    /// had 1-4 ms of CPU time in a 17-24 ms frame, waiting for job workers that were held too.
    /// <para>Two readings bound a span, and the kernel's own account says how much of it was a hold. The group's
    /// <c>cpu.pressure</c> "full" line counts the time every runnable task of the group was kept off a processor at once, which
    /// is what a quota's hold is; the calling thread's clock (<c>CLOCK_THREAD_CPUTIME_ID</c>) counts how long the main thread
    /// itself ran. The hold on a span is that stall, never more than the main thread's own time off a processor
    /// (<see cref="HoldMs"/>): work is never taken below what the main thread ran, and a frame that worked (a collection, a
    /// blocking write) keeps all of it.</para>
    /// <para>Review of B140: not the "some" line. It counts time any one task of the group waited, also while the others ran:
    /// a main thread waiting for job workers that do real work on fewer processors than they want is "some" stall for the
    /// whole wait (measured on this kernel: frames of 16 ms of real job work, nothing held, came out at 1.3-2.4 ms with it,
    /// and at their 16 ms with "full"). Under a quota's hold both lines grow alike.</para>
    /// <para>Linux only, from the main thread only (one buffer), and the stall only in a control group with a CPU quota (its
    /// own <c>cpu.max</c> or a parent's): without one nothing can hold a frame that way, so no stall is read and the hold is
    /// exactly 0 (a player's own machine, Windows, macOS, a box without the files). Lane B567: the main thread's clock is read
    /// with or without a quota (one call, no file), for the CPU time of a frame. Nothing here allocates after the first
    /// reading, which finds the kernel's files: a reading is one clock call and, under a quota, one read of a sysfs file.</para>
    /// </summary>
    internal static class BoxHold
    {
        /// <summary>
        /// A reading: the group's stall time so far in microseconds (<c>cpu.pressure</c>, "full"; only under a CPU quota), the
        /// calling thread's CPU time so far in nanoseconds (Linux), and the frame it was taken in.
        /// </summary>
        internal struct Reading
        {
            internal long StallUs, ThreadNs;
            internal int Frame;
            /// <summary>The kernel's figures could be read (Linux, a CPU quota, control groups of version 2 with pressure
            /// accounting).</summary>
            internal bool Known;
            /// <summary>
            /// The time around the reading that is in no measured span (ms): the reading's own, and what its caller does next
            /// before its clock starts. A hold that lands there is in the stall's count and not in the span: it is not taken
            /// out of the span (<see cref="HoldMs"/>).
            /// </summary>
            internal double OutsideMs;
        }

        /// <summary>
        /// A hold under this many ms is left in a frame's work. Between a quota's holds the run's threads wait a few hundredths
        /// or tenths of a ms for a processor in any frame (measured: 0.00-0.29 ms), which the figures of a quiet box never had:
        /// they stay as they were, and only a real hold is taken out.
        /// </summary>
        internal const double LeastMs = 1;

        // Linux's struct timespec, and the clock of the calling thread's own CPU time (x86-64, aarch64)
        [StructLayout(LayoutKind.Sequential)]
        private struct Timespec
        {
            public long Seconds, Nanoseconds;
        }
        private const int ThreadClock = 3, ReadOnly = 0;
        [DllImport("libc.so.6", EntryPoint = "clock_gettime")]
        private static extern int ClockGetTime(int clock, out Timespec time);
        [DllImport("libc.so.6", EntryPoint = "open")]
        private static extern int OpenFile(string path, int flags);
        [DllImport("libc.so.6", EntryPoint = "read")]
        private static extern IntPtr ReadFile(int fd, byte[] buffer, IntPtr count);
        [DllImport("libc.so.6", EntryPoint = "close")]
        private static extern int CloseFile(int fd);

        private static string? _group; // the run's control group under /sys/fs/cgroup, or null when it cannot be read
        private static string? _pressure; // its cpu.pressure, when the group or a parent has a CPU quota; else null
        private static int _tried; // 0 not yet, 1 yes, -1 not on this platform
        private static readonly byte[] _text = new byte[512];

        /// <summary>
        /// The kernel's figures now. From the main thread only. The first reading finds the control group's files
        /// (<c>/proc/self/cgroup</c> names the group): it allocates a little, so it is taken before any frame is measured.
        /// Without a CPU quota on the group the stall is not read (nothing can hold a frame that way), and the reading is
        /// the calling thread's clock alone (lane B567: a frame's own CPU time is known on every Linux box).
        /// </summary>
        internal static Reading Take()
        {
            var reading = new Reading { Frame = Time.frameCount };
            if (_tried == 0) Open();
            if (_tried != 1) return reading;
            if (ClockGetTime(ThreadClock, out Timespec now) == 0)
                reading.ThreadNs = now.Seconds * 1_000_000_000L + now.Nanoseconds;
            if (_pressure == null) return reading;
            long began = Stopwatch.GetTimestamp();
            int n = Read(_pressure, _text);
            reading.OutsideMs = (Stopwatch.GetTimestamp() - began) * 1000d / Stopwatch.Frequency;
            long total = n < 0 ? -1 : FullTotal(_text, n);
            if (total < 0) return reading;
            reading.StallUs = total;
            reading.Known = true;
            return reading;
        }

        /// <summary>Lane B567: the main thread's CPU time between two readings (ms); 0 where its clock was not read.</summary>
        internal static double ThreadMs(Reading from, Reading to) =>
            to.ThreadNs > from.ThreadNs ? (to.ThreadNs - from.ThreadNs) / 1e6 : 0;

        /// <summary>
        /// Lane B567: what the gates read for one frame of a report: the main thread's own CPU time where its clock was read
        /// around the frame, else the profiler's figure less the box's hold on it (lane B140, under a CPU quota). The
        /// profiler's figure also holds the time the main thread waited for a worker of the job system, or was kept off its
        /// processor by a busy box, under a quota or without one. That is the box's time and not the report's: releases 261
        /// and 262 failed their check on it (26.4 and 18.3 ms), and the same stall measured in lane B567's runs is a frame of
        /// 18.3 ms whose main thread ran 5.6 of it. What the thread did wait for is still said of the frame
        /// (<see cref="FrameLine"/>).
        /// </summary>
        internal static double OwnWork(double profilerMs, double holdMs, double cpuMs) =>
            cpuMs > 0 ? cpuMs : Math.Max(0, profilerMs - holdMs);

        /// <summary>
        /// The "full" line's total in a <c>cpu.pressure</c> file's first <paramref name="n"/> bytes, in microseconds
        /// ("full avg10=0.00 avg60=0.00 avg300=0.00 total=123456"), or -1 when there is none.
        /// </summary>
        internal static long FullTotal(byte[] text, int n)
        {
            for (int i = 0; i < n;)
            {
                int end = i;
                while (end < n && text[end] != (byte)'\n') end++;
                if (Same(text, "full ", i, end))
                    for (int k = i; k < end; k++)
                        if (Same(text, "total=", k, end)) return Number(text, k + 6, end);
                i = end + 1;
            }
            return -1;
        }

        /// <summary>
        /// The hold on the span from <paramref name="from"/> to <paramref name="to"/> (ms): the stall between the two readings
        /// less the time around them that is in no span (<see cref="Reading.OutsideMs"/>: a hold that landed there is not the
        /// span's), and never more than the span's time (<paramref name="timeMs"/>, the main thread's work less its own waits)
        /// less the main thread's CPU time between the readings. 0 where the kernel's figures were not read.
        /// </summary>
        internal static double HoldMs(Reading from, Reading to, double timeMs)
        {
            if (!from.Known || !to.Known || to.StallUs < from.StallUs) return 0;
            double stall = (to.StallUs - from.StallUs) / 1000d - from.OutsideMs - to.OutsideMs;
            if (to.ThreadNs > from.ThreadNs) timeMs -= (to.ThreadNs - from.ThreadNs) / 1e6;
            return Math.Max(0, Math.Min(stall, timeMs));
        }

        /// <summary>
        /// The run's control group, <c>/sys/fs/cgroup/…</c> (control groups of version 2), or null: its <c>cpu.stat</c> and
        /// <c>cpu.pressure</c> are read for the kernel's account of the run.
        /// </summary>
        internal static string? Group() => _tried == 0 ? Open() : _tried == 1 ? _group : null;

        private static string? Open()
        {
            _tried = Application.platform is RuntimePlatform.LinuxPlayer or RuntimePlatform.LinuxEditor ? 1 : -1;
            if (_tried != 1) return null;
            try
            {
                // "0::/user.slice/…/run-1234.scope": the group's files are under /sys/fs/cgroup at that path
                foreach (string line in File.ReadAllLines("/proc/self/cgroup"))
                {
                    int at = line.IndexOf("::/", StringComparison.Ordinal);
                    if (at < 0) continue;
                    string group = "/sys/fs/cgroup" + line.Substring(at + 2);
                    if (!File.Exists(group + "/cpu.pressure")) continue;
                    _group = group;
                    if (Limited("/sys/fs/cgroup", line.Substring(at + 2))) _pressure = group + "/cpu.pressure";
                    return _group;
                }
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { }
            _tried = -1;
            return null;
        }

        /// <summary>
        /// Whether the group at <paramref name="path"/> under <paramref name="root"/>, or one of its parents, has a CPU quota:
        /// a <c>cpu.max</c> whose first figure is not "max".
        /// </summary>
        internal static bool Limited(string root, string path)
        {
            string relative = path.Trim('/');
            while (true)
            {
                string file = Path.Combine(root, relative, "cpu.max");
                if (File.Exists(file))
                {
                    string text = File.ReadAllText(file).Trim();
                    int space = text.IndexOf(' ');
                    string quota = space < 0 ? text : text.Substring(0, space);
                    if (quota.Length != 0 && quota != "max") return true;
                }
                if (relative.Length == 0) return false;
                int slash = relative.LastIndexOf('/');
                relative = slash < 0 ? "" : relative.Substring(0, slash);
            }
        }

        /// <summary>A small text file read whole (at most the buffer's size), its bytes, or -1. The buffer is the caller's, for
        /// the main thread only.</summary>
        internal static int Read(string path, byte[] into)
        {
            int fd = OpenFile(path, ReadOnly);
            if (fd < 0) return -1;
            try { return (int)ReadFile(fd, into, (IntPtr)into.Length); }
            finally { CloseFile(fd); }
        }

        /// <summary>Whether <paramref name="buffer"/> holds <paramref name="text"/> from <paramref name="at"/> on, before
        /// <paramref name="end"/>.</summary>
        private static bool Same(byte[] buffer, string text, int at, int end)
        {
            if (end - at < text.Length) return false;
            for (int i = 0; i < text.Length; i++) if (buffer[at + i] != text[i]) return false;
            return true;
        }
        /// <summary>The digits from <paramref name="at"/> up to <paramref name="end"/>: a negative number when there are none,
        /// or something else is among them.</summary>
        private static long Number(byte[] buffer, int at, int end)
        {
            if (at >= end) return -1;
            long value = 0;
            for (int k = at; k < end; k++)
            {
                int digit = buffer[k] - '0';
                if ((uint)digit > 9) return -1;
                value = value * 10 + digit;
            }
            return value;
        }
    }

    /// <summary>
    /// Lane B140 (diagnostic, <c>--pc-menu-alloc-trace</c>, in a run with <see cref="UI.PcMenuMeasurements"/>: the PC-menu bench
    /// or <c>--pc-menu-metrics</c>): what each frame of a bug report was made of, from the key to the toast. One line per frame,
    /// written once the toast is up: the main thread's work as the profiler counts it (<see cref="BugReports.Sample"/>) and, over
    /// the same frame, the main thread's own CPU time (<see cref="BoxHold"/>) with what it waited for or was denied
    /// (<c>getrusage</c> for the thread: voluntary and involuntary switches, page faults), the box's hold on it, the collector's
    /// figures (Boehm's count of collections and the time it spent in its full ones, the bytes allocated), the run's control
    /// group (its CPU time; with a CPU quota, how often the quota ran out) and FFXU's own marks (<see cref="Mark"/>): when each
    /// of the report's stages ran in the frame and how long it took. A frame of the report that was heavy (<see cref="HeavyMs"/>,
    /// and the key's, the box's first and the map's whatever their work) also lists the player loop's systems that took time in it.
    /// <para>So the line tells a frame that worked from one that was held: a long frame whose CPU time is as long did work (its
    /// systems say where), one with a collection in it paid the collector's pause, and one that is long with little CPU time and
    /// a box hold as long was kept off the processors (the kernel's CPU quota on the run's control group, or the box's load:
    /// what subtracting the profiler's waits cannot see).</para>
    /// <para>Nothing here allocates while frames are measured: the figures go into fixed arrays and are written by
    /// <see cref="Dump"/> after the toast. Off without the flag: <see cref="Mark"/> and <see cref="Span"/> then do nothing.</para>
    /// </summary>
    internal static class ReportTrace
    {
        /// <summary>A frame of the report whose work is over this gets the player loop's systems in its line.</summary>
        internal const double HeavyMs = 8;
        private const int MaxFrames = 1024, MaxMarks = 4096, RusageThread = 1;

        /// <summary>Read at each frame's start: a frame's figures are the difference to the frame before it.</summary>
        internal struct Counters
        {
            internal long Ticks;
            /// <summary>The kernel's account of the box (<see cref="BoxHold"/>): the main thread's own CPU time and the run's
            /// stall time so far.</summary>
            internal BoxHold.Reading Hold;
            /// <summary>Switches: voluntary (it waited for something) and involuntary (it was taken off the processor).</summary>
            internal int Vcsw, Ivcsw;
            internal long MinFlt, MajFlt;
            /// <summary>Boehm's number of collections so far, and the nanoseconds it spent in its full ones.</summary>
            internal ulong GcNo, GcNs;
            internal bool GcKnown;
            /// <summary>Every thread's managed allocations so far (<see cref="AllocCounter"/>).</summary>
            internal long Alloc;
            /// <summary>The whole player's CPU time so far (every thread), in microseconds.</summary>
            internal long AllCpuUs;
            /// <summary>The run's control group (a run started through the tools has a CPU quota): its CPU time so far, and the
            /// kernel's throttling of it: how often the quota ran out and for how long all of the player's threads were then held
            /// off the processors until the period ended.</summary>
            internal long GroupCpuUs, ThrottledUs;
            internal int Throttled, Periods;
            internal bool GroupKnown;
        }

        // Linux x86-64's struct rusage as the kernel fills it (the C library's has unused room after it)
        [StructLayout(LayoutKind.Sequential)]
        private struct RUsage
        {
            public long UtimeS, UtimeUs, StimeS, StimeUs, MaxRss, IxRss, IdRss, IsRss, MinFlt, MajFlt, NSwap, InBlock, OuBlock,
                MsgSnd, MsgRcv, NSignals, NVcsw, Nivcsw;
        }
        [DllImport("libc.so.6", EntryPoint = "getrusage")]
        private static extern int GetRUsage(int who, out RUsage usage);
        private const int RusageSelf = 0;
        private static string? _groupStat; // the control group's cpu.stat, or "" when it cannot be read
        private static readonly byte[] _statText = new byte[1024];
#if UNITY_EDITOR || !ENABLE_IL2CPP
        // The Mono player's and the editor's collector (AllocCounter reads the same library). IL2CPP's Boehm is inside its own
        // library: the collector's figures are not read there (the line says so).
        [DllImport("libmonobdwgc-2.0.so", EntryPoint = "GC_get_gc_no")]
        private static extern ulong GcNo();
        [DllImport("libmonobdwgc-2.0.so", EntryPoint = "GC_get_full_gc_total_time")]
        private static extern ulong GcFullNs();
        [DllImport("libmonobdwgc-2.0.so", EntryPoint = "GC_get_heap_size")]
        private static extern ulong GcHeapSize();
        [DllImport("libmonobdwgc-2.0.so", EntryPoint = "GC_get_bytes_since_gc")]
        private static extern ulong GcBytesSince();
        [DllImport("libmonobdwgc-2.0.so", EntryPoint = "GC_get_min_bytes_allocd")]
        private static extern ulong GcMinBytes();
#endif
        private static int _usage, _gc; // 0 not tried, 1 read, -1 not on this platform

        private static readonly Counters[] _counters = new Counters[MaxFrames];
        private static readonly double[] _work = new double[MaxFrames], _present = new double[MaxFrames], _fps = new double[MaxFrames],
            _render = new double[MaxFrames], _gpu = new double[MaxFrames];
        private static readonly string?[] _systems = new string?[MaxFrames];
        private static int _frames;
        private static int _active; // 1 from Begin to Dump: the only time marks and samples are kept
        private static int _mainThread, _frame;

        private struct TraceMark
        {
            internal long At;
            internal int Frame, Name; // Name: index * 2, +1 for a span's end
            internal bool Worker;
        }
        private static readonly TraceMark[] _marks = new TraceMark[MaxMarks];
        private static int _marksUsed;
        private static string[] _names = new string[64];
        private static int _nameCount;
        private static readonly object NameLock = new();

        /// <summary>
        /// A named point in the frame's work, with the time it came. Two with one name, <paramref name="end"/> false then true,
        /// are a span (<see cref="Span"/>). May be called from a worker: the line shows those with <c>[w]</c>.
        /// </summary>
        internal static void Mark(string what, bool end = false)
        {
            if (Volatile.Read(ref _active) != 1) return;
            int slot = Interlocked.Increment(ref _marksUsed) - 1;
            if (slot < 0 || slot >= MaxMarks) return;
            _marks[slot] = new TraceMark
            {
                At = Stopwatch.GetTimestamp(), Frame = Volatile.Read(ref _frame), Name = NameOf(what) * 2 + (end ? 1 : 0),
                Worker = Environment.CurrentManagedThreadId != Volatile.Read(ref _mainThread),
            };
        }

        /// <summary>The code it encloses, from its start to its end (<c>using (new ReportTrace.Span("name")) {...}</c>).</summary>
        internal readonly struct Span : IDisposable
        {
            private readonly string _name;
            internal Span(string name)
            {
                _name = name;
                Mark(name);
            }
            public void Dispose() => Mark(_name, true);
        }

        private static int NameOf(string what)
        {
            var names = _names;
            int n = Volatile.Read(ref _nameCount);
            for (int i = 0; i < n; i++) if (names[i] == what) return i;
            lock (NameLock)
            {
                n = _nameCount;
                for (int i = 0; i < n; i++) if (_names[i] == what) return i;
                if (n == _names.Length) { var bigger = new string[n * 2]; Array.Copy(_names, bigger, n); _names = bigger; }
                _names[n] = what;
                Volatile.Write(ref _nameCount, n + 1);
                return n;
            }
        }

        /// <summary>The key's frame: the report is being filed, and nothing is kept from before it. Lane B567: the counters
        /// at the key itself (<see cref="_atKey"/>), for the line of the key's own frame.</summary>
        internal static void Begin(int keyFrame)
        {
            _frames = 0; _marksUsed = 0;
            Array.Clear(_systems, 0, MaxFrames);
            _mainThread = Environment.CurrentManagedThreadId;
            _atKey = new Counters { Ticks = Stopwatch.GetTimestamp(), Hold = BoxHold.Take() };
            ReadGc(ref _atKey);
            if (AllocCounter.Available) _atKey.Alloc = AllocCounter.TotalBytes();
            Volatile.Write(ref _frame, keyFrame);
            Volatile.Write(ref _active, 1);
        }
        private static Counters _atKey;

        /// <summary>At each frame's start (the first step of the player loop, through <see cref="PcMenuMeasurements"/>).</summary>
        internal static void FrameStart()
        {
            if (Volatile.Read(ref _active) != 1 || _frames >= MaxFrames) return;
            // called from the loop's first step, right after PcMenuMeasurements took the frame's reading of the box
            var c = new Counters { Ticks = Stopwatch.GetTimestamp(), Hold = UI.PcMenuMeasurements.Current?.NowHold ?? default, Alloc = AllocCounter.TotalBytes() };
            ReadUsage(ref c);
            ReadGc(ref c);
            if (_usage == 1 && GetRUsage(RusageSelf, out RUsage all) == 0) c.AllCpuUs = (all.UtimeS + all.StimeS) * 1_000_000L + all.UtimeUs + all.StimeUs;
            ReadGroup(ref c);
            _counters[_frames++] = c;
        }

        /// <summary>The control group's figures, from its <c>cpu.stat</c> (<see cref="BoxHold.Group"/> names it).</summary>
        private static void ReadGroup(ref Counters c)
        {
            if (_groupStat == null)
            {
                _groupStat = "";
                string? group = BoxHold.Group();
                if (group != null && File.Exists(group + "/cpu.stat")) _groupStat = group + "/cpu.stat";
            }
            if (_groupStat.Length == 0) return;
            int n = BoxHold.Read(_groupStat, _statText);
            if (n < 0) return;
            long cpu = 0, throttledUs = 0;
            int throttled = 0, periods = 0;
            // usage_usec N, nr_periods N, nr_throttled N, throttled_usec N, then newer kernels' lines
            for (int i = 0; i < n;)
            {
                int end = i;
                while (end < n && _statText[end] != (byte)'\n') end++;
                int colon = i;
                while (colon < end && _statText[colon] != ' ') colon++;
                long value = 0;
                for (int k = colon + 1; k < end; k++)
                {
                    int digit = _statText[k] - '0';
                    if ((uint)digit > 9) { value = -1; break; }
                    value = value * 10 + digit;
                }
                if (value >= 0)
                {
                    if (Matches("usage_usec", i, colon)) cpu = value;
                    else if (Matches("nr_periods", i, colon)) periods = (int)value;
                    else if (Matches("nr_throttled", i, colon)) throttled = (int)value;
                    else if (Matches("throttled_usec", i, colon)) throttledUs = value;
                }
                i = end + 1;
            }
            c.GroupCpuUs = cpu; c.Throttled = throttled; c.ThrottledUs = throttledUs; c.Periods = periods; c.GroupKnown = true;
        }

        private static bool Matches(string name, int at, int end)
        {
            if (end - at != name.Length) return false;
            for (int i = 0; i < name.Length; i++) if (_statText[at + i] != name[i]) return false;
            return true;
        }

        /// <summary>The frame that just ended, as the profiler counted it (<see cref="BugReports.Sample"/>), with its systems.</summary>
        internal static void Sample(double work, double present, double fps, double render, double gpu, string? systems)
        {
            if (Volatile.Read(ref _active) != 1 || _frames == 0 || _frames >= MaxFrames) return;
            // Sample comes after FrameStart in the same frame: counters[i] end the frame that work[i - 1] describes
            int i = _frames - 1;
            _work[i] = work; _present[i] = present; _fps[i] = fps; _render[i] = render; _gpu[i] = gpu;
            _systems[i] = systems;
            Volatile.Write(ref _frame, Time.frameCount);
        }

        private static void ReadUsage(ref Counters c)
        {
            if (_usage == 0)
            {
                try
                {
                    _usage = Application.platform is RuntimePlatform.LinuxPlayer or RuntimePlatform.LinuxEditor && GetRUsage(RusageThread, out _) == 0 ? 1 : -1;
                }
                catch (Exception e) when (e is DllNotFoundException || e is EntryPointNotFoundException) { _usage = -1; }
            }
            if (_usage != 1) return;
            if (GetRUsage(RusageThread, out RUsage r) != 0) return;
            c.Vcsw = (int)r.NVcsw; c.Ivcsw = (int)r.Nivcsw;
            c.MinFlt = r.MinFlt; c.MajFlt = r.MajFlt;
        }

        private static void ReadGc(ref Counters c)
        {
            if (_gc == 0)
            {
#if UNITY_EDITOR || !ENABLE_IL2CPP
                try { GcNo(); GcFullNs(); _gc = 1; }
                catch (Exception e) when (e is DllNotFoundException || e is EntryPointNotFoundException) { _gc = -1; }
#else
                _gc = -1;
#endif
            }
            if (_gc != 1) return;
#if UNITY_EDITOR || !ENABLE_IL2CPP
            c.GcNo = GcNo(); c.GcNs = GcFullNs(); c.GcKnown = true;
#endif
        }

        /// <summary>
        /// The lines, after the last frame was measured: one for the collector's state at the key, one per frame of the report
        /// (the last: from its start to the toast), each with the marks that fell in it.
        /// </summary>
        internal static void Dump(int keyFrame)
        {
            Volatile.Write(ref _active, 0);
            int frames = _frames, marks = Math.Min(Volatile.Read(ref _marksUsed), MaxMarks);
            if (frames < 2) return;
            var c = CultureInfo.InvariantCulture;
            double tickMs = 1000d / Stopwatch.Frequency;
            var b = new StringBuilder(1600);
            b.Append("ffx report trace: key at frame ").Append(keyFrame).Append(", ").Append(frames - 1).Append(" frames to the toast;");
#if UNITY_EDITOR || !ENABLE_IL2CPP
            if (_gc == 1)
            {
                try
                {
                    b.Append(" at the key the collector's heap was ").Append(GcHeapSize() / 1024).Append(" KB, with ")
                        .Append(GcBytesSince() / 1024).Append(" KB allocated since its last collection and its next due after ")
                        .Append(GcMinBytes() / 1024).Append(" KB");
                }
                catch (Exception e) when (e is DllNotFoundException || e is EntryPointNotFoundException) { }
            }
#endif
            if (_counters[0].GroupKnown)
            {
                try
                {
                    string quota = File.ReadAllText(Path.Combine(Path.GetDirectoryName(_groupStat)!, "cpu.max")).Trim().Replace(' ', '/');
                    b.Append("; the run's control group ").Append(Path.GetFileName(Path.GetDirectoryName(_groupStat)))
                        .Append(": cpu.max ").Append(quota).Append(" (max/period, microseconds), ")
                        .Append("periods so far ").Append(_counters[0].Periods).Append(", throttled so far ").Append(_counters[0].Throttled)
                        .Append(" times for ").Append(F(_counters[0].ThrottledUs / 1000d, 0)).Append(" ms (the kernel sums it over its processors)");
                }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { }
            }
            Debug.Log(b.ToString());
            // the toast's frame has no whole-frame figures (it ends at the toast): its span and marks end there
            var end = new Counters { Ticks = Stopwatch.GetTimestamp(), Hold = BoxHold.Take() };
            ReadUsage(ref end); ReadGc(ref end);
            if (_usage == 1 && GetRUsage(RusageSelf, out RUsage allEnd) == 0)
                end.AllCpuUs = (allEnd.UtimeS + allEnd.StimeS) * 1_000_000L + allEnd.UtimeUs + allEnd.StimeUs;
            ReadGroup(ref end);
            if (AllocCounter.Available) end.Alloc = AllocCounter.TotalBytes();
            // by time: two threads' marks can come in out of order
            for (int i = 1; i < marks; i++)
            {
                TraceMark m = _marks[i]; int j = i - 1;
                while (j >= 0 && _marks[j].At > m.At) { _marks[j + 1] = _marks[j]; j--; }
                _marks[j + 1] = m;
            }
            int mark = 0;
            // lane B567: the key's own frame comes first. Its profiler figures and systems are the first sample's (taken in
            // the next frame's Update, about the frame that just ended); its counters begin at that frame's start, so its
            // span is from the key itself, and the marks before that start are its own.
            {
                Counters k = _counters[0];
                b.Clear();
                b.Append("ffx report frame +0 (the key's frame: the profiler's figures are the whole frame's, the span is from the key in its Update): work ")
                    .Append(F(_work[0], 2)).Append(" ms; from the key to the frame's end ").Append(F((k.Ticks - _atKey.Ticks) * tickMs, 2)).Append(" ms");
                if (k.Hold.ThreadNs > _atKey.Hold.ThreadNs)
                    b.Append(", the main thread's own CPU ").Append(F((k.Hold.ThreadNs - _atKey.Hold.ThreadNs) / 1e6, 2)).Append(" ms of it");
                if (k.GcKnown && _atKey.GcKnown)
                    b.Append("; collector: ").Append(k.GcNo - _atKey.GcNo).Append(" collections, ").Append(F((k.GcNs - _atKey.GcNs) / 1e6, 2)).Append(" ms in them");
                if (k.Alloc >= 0 && _atKey.Alloc >= 0) b.Append(", ").Append(F((k.Alloc - _atKey.Alloc) / 1024d, 1)).Append(" KB allocated");
                b.Append(';');
                if (_systems[0] is { } keySystems) b.Append(' ').Append(keySystems).Append(';');
                for (int i = 0; i < marks && _marks[i].At < k.Ticks; i++)
                {
                    TraceMark m = _marks[i];
                    b.Append(m.Worker ? " [w] " : " ").Append(_names[m.Name >> 1]).Append((m.Name & 1) != 0 ? " end" : "")
                        .Append('@').Append(F((m.At - _atKey.Ticks) * tickMs, 2));
                }
                Debug.Log(b.ToString());
            }
            for (int r = 1; r < frames; r++)
            {
                bool whole = r < frames - 1;
                Counters a = _counters[r - 1], x = whole ? _counters[r] : end;
                double span = (x.Ticks - a.Ticks) * tickMs;
                b.Clear();
                if (whole)
                    b.Append("ffx report frame +").Append(r).Append(": work ").Append(F(_work[r], 2)).Append(" ms (waits: present ")
                        .Append(F(_present[r], 2)).Append(", frame limit ").Append(F(_fps[r], 2)).Append("; render thread ")
                        .Append(F(_render[r], 2)).Append(", GPU ").Append(F(_gpu[r], 2)).Append("); span ");
                else b.Append("ffx report frame +").Append(r).Append(" (the toast's frame, to the toast; no whole-frame figures): span ");
                b.Append(F(span, 2)).Append(" ms");
                if (x.Hold.ThreadNs > a.Hold.ThreadNs)
                    b.Append(", main-thread CPU ").Append(F((x.Hold.ThreadNs - a.Hold.ThreadNs) / 1e6, 2))
                        .Append(", switches ").Append(x.Vcsw - a.Vcsw).Append(" voluntary, ").Append(x.Ivcsw - a.Ivcsw)
                        .Append(" involuntary, page faults +").Append(x.MinFlt - a.MinFlt).Append(" / +").Append(x.MajFlt - a.MajFlt);
                else b.Append(", main-thread CPU not read on this platform");
                if (x.Hold.Known && a.Hold.Known && x.Hold.StallUs >= a.Hold.StallUs)
                    b.Append("; the box's hold ").Append(F(BoxHold.HoldMs(a.Hold, x.Hold, whole ? _work[r] : span), 2))
                        .Append(" ms (the group's tasks stalled ").Append(F((x.Hold.StallUs - a.Hold.StallUs) / 1000d, 2))
                        .Append(" ms with nothing of it running)");
                if (x.GcKnown && a.GcKnown)
                    b.Append("; collector: ").Append(x.GcNo - a.GcNo).Append(" collections, ").Append(F((x.GcNs - a.GcNs) / 1e6, 2)).Append(" ms in them");
                else b.Append("; collector: not read");
                if (x.Alloc >= 0 && a.Alloc >= 0) b.Append(", ").Append(F((x.Alloc - a.Alloc) / 1024d, 1)).Append(" KB allocated");
                if (x.AllCpuUs >= a.AllCpuUs && span > 0)
                    b.Append("; every thread's CPU ").Append(F((x.AllCpuUs - a.AllCpuUs) / 1000d, 2)).Append(" ms = ").Append(F((x.AllCpuUs - a.AllCpuUs) / 1000d / span, 2)).Append(" cores");
                if (x.GroupKnown && a.GroupKnown)
                    b.Append("; the control group: ").Append(F((x.GroupCpuUs - a.GroupCpuUs) / 1000d, 2)).Append(" ms of CPU")
                        .Append(x.Periods != a.Periods ? " (a quota period ended in the frame)" : "").Append(", throttled ")
                        .Append(x.Throttled - a.Throttled).Append(" times for ").Append(F((x.ThrottledUs - a.ThrottledUs) / 1000d, 2)).Append(" ms");
                b.Append(';');
                if (whole && _systems[r] is { } systems) b.Append(' ').Append(systems).Append(';');
                while (mark < marks && _marks[mark].At < a.Ticks) mark++;
                double lastMain = -1;
                for (int i = mark; i < marks && _marks[i].At < x.Ticks; i++)
                {
                    TraceMark m = _marks[i];
                    double at = (m.At - a.Ticks) * tickMs;
                    b.Append(m.Worker ? " [w] " : " ").Append(_names[m.Name >> 1]).Append((m.Name & 1) != 0 ? " end" : "")
                        .Append('@').Append(F(at, 2));
                    if (!m.Worker) { if (lastMain >= 0) b.Append(" (+").Append(F(at - lastMain, 2)).Append(')'); lastMain = at; }
                }
                Debug.Log(b.ToString());
            }
        }

        private static string F(double value, int digits) => value.ToString("F" + digits, CultureInfo.InvariantCulture);
    }
}
