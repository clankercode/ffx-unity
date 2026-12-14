// FFXU (lane B246, hair-cold-prep): what hair preparation costs the main thread, by step and by frame.
#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Threading;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.Profiling;

namespace FFXU.Runtime.Looks.Hair
{
    /// <summary>
    /// Lane B246: the time hair preparation takes, added by step (<see cref="Add"/>), with the main thread's work
    /// per frame (<see cref="Tick"/>, once a frame). A dev player logs every frame that spends at least
    /// <see cref="ReportMs"/> on it, so a hitch can be read from the log:
    /// <c>ffx hair prep: frame N main=.. ms (step=.. ms, ...) worker=.. | frame work .. ms, gc .. B</c>.
    /// A worker's steps are counted apart (<see cref="TakeWorker"/>): they are the job's time, not the main
    /// thread's, and end a frame's line as <c>worker=.. ms</c>.
    /// <para>
    /// Frame work is the profiler's main-thread frame time less its waits (the number the cost self-tests report).
    /// A recorder's value for a frame reaches <see cref="Tick"/> <see cref="WorkLag"/> Ticks after the frame
    /// closed (measured: a 176 ms frame's value appears at the fifth Tick after it, at +1 to +4 the frames
    /// before it), so each closed frame waits that long for its own number before its line is written.
    /// </para>
    /// </summary>
    internal static class HairPrepCost
    {
        internal const int WeightsRead = 0, WeightsSolve = 1, WeightsWrite = 2, WeightsClone = 3, WeightsUvs = 4,
            Draped = 5, DrapeClone = 6, DrapeRead = 7, DrapeCompute = 8, DrapeWrite = 9, DrapeBounds = 10, DispUvs = 11,
            Read = 12, ReadPoints = 13, ReadSnapshot = 14, Select = 15, Knots = 16, Refine = 17, Mesh = 18, Pins = 19,
            Apply = 20, Cast = 21, Displaced = 22, DisplacedRead = 23,
            // lane B246's worker path: the mesh reads before the worker, the mesh writes after it, the materials made once
            Capture = 24, Upload = 25, Materials = 26,
            // the garment hang (lane B247), on the worker between the drape and the hair weights
            Garment = 27,
            // the hanging strands found in the rebuilt hair sheets (lane B305), after the pins
            Strands = 28, Count = 29;

        private static readonly string[] Names =
        {
            "weightsRead", "weightsSolve", "weightsWrite", "weightsClone", "weightsUvs",
            "draped", "drapeClone", "drapeRead", "drapeCompute", "drapeWrite", "drapeBounds", "dispUvs",
            "read", "readPoints", "readSnapshot", "select", "knots", "refine", "mesh", "pins", "apply", "cast",
            "displaced", "displacedRead",
            "capture", "upload", "materials",
            "garment",
            "strands",
        };

        /// <summary>The steps a line names inside another: write holds clone and uvs, draped its five, read its two,
        /// displaced its read. They are timed apart to show where a step goes, and left out of the line's total.</summary>
        private static readonly bool[] Inner =
        {
            false, false, false, true, true,
            false, true, true, true, true, true, true,
            false, true, true, false, false, false, false, false, false, false,
            false, true,
            false, false, false,
            false,
            false,
        };

        /// <summary>A frame spending at least this much of the main thread on hair preparation is logged (dev players).</summary>
        internal const double ReportMs = 0.25;

        /// <summary>How many Ticks after a frame closed its profiler value arrives (see the class notes).</summary>
        internal const int WorkLag = 5;

        private static int _mainThread;
        private static int _frame = int.MinValue;
        private static double _frameMs;
        private static double _frameWorkerMs;
        private static readonly double[] _stepMs = new double[Count];
        /// <summary>The session's main-thread steps, summed over its frames (tests: a step the main thread must not take).</summary>
        private static readonly double[] _totalSteps = new double[Count];

        // The frame that ended last: its steps, for tests that read a step after the frame (StepMs).
        private static int _closedFrame = int.MinValue;
        private static readonly double[] _closedSteps = new double[Count];

        /// <summary>A closed frame waiting for its own profiler value: what it spent, and the Ticks so far.</summary>
        private sealed class Pending
        {
            internal int Frame, Ticks;
            internal double Ms, WorkerMs, GcMs;
            internal double[] Steps = Array.Empty<double>();
        }
        private static readonly List<Pending> _pending = new(16);

        private static double _worstMs;
        private static int _worstFrame;
        private static int _hairFrames;
        private static double _totalMs;
        private static double _worstWorkMs = -1d;
        // The worst hair frame's own main-thread work as the profiler reported it (-1: not seen).
        private static double _worstFrameWorkMs = -1d;
        private static bool _firstSample = true;

        private static bool _recorders;
        private static ProfilerRecorder _mainRec, _presentRec, _gfxWaitRec, _gcRec;

        [ThreadStatic] private static double[]? _workerSteps;

        /// <summary>True in a dev player that is playing (tests and the editor stay quiet); set once, by the first Tick.</summary>
        private static bool _log;

        /// <summary>True in a dev player that is playing: the hair lines are written (tests and the editor stay quiet).</summary>
        internal static bool Logging => _log;

        // The profiler's garbage-collection time of a frame (all threads; -1: no profiler).
        private static Recorder _gcTime;
        private static double _worstFrameGcMs = -1d;

        private static double GcTime() => _gcTime != null && _gcTime.isValid ? _gcTime.elapsedNanoseconds / 1e6 : -1d;

        private static string GcText(double ms) =>
            ms >= 0 ? string.Format(CultureInfo.InvariantCulture, "{0:F2}", ms) : "n/a";

        /// <summary>
        /// The time a step took since <paramref name="from"/> (<see cref="Mark"/>). On the main thread it counts
        /// towards the frame; the first caller's thread is taken to be the main thread. A worker's steps go to its
        /// own bucket.
        /// </summary>
        internal static void Add(int step, long from)
        {
            double ms = (Stopwatch.GetTimestamp() - from) * 1000d / Stopwatch.Frequency;
            AddMilliseconds(step, ms);
        }

        internal static void AddMilliseconds(int step, double ms)
        {
            if (!BuildFlavor.IsDev) return;
            int thread = Environment.CurrentManagedThreadId;
            int main = _mainThread;
            if (main == 0)
            {
                Interlocked.CompareExchange(ref _mainThread, thread, 0);
                main = _mainThread;
            }
            if (thread == main)
            {
                if (Time.frameCount != _frame) CloseFrame();
                _stepMs[step] += ms;
                _totalSteps[step] += ms;
                _frameMs += ms;
                return;
            }
            (_workerSteps ??= new double[Count])[step] += ms;
        }

        /// <summary>A copy of this frame's steps so far: <see cref="Since"/> names what was added after it.</summary>
        internal static double[] Snapshot()
        {
            var copy = new double[Count];
            Array.Copy(_stepMs, copy, Count);
            return copy;
        }

        /// <summary>The steps added since <paramref name="from"/> (<see cref="Snapshot"/>), or "none".</summary>
        internal static string Since(double[] from)
        {
            var text = new StringBuilder();
            for (int i = 0; i < Count; i++)
            {
                double ms = _stepMs[i] - from[i];
                if (ms <= 0.0005) continue;
                if (text.Length > 0) text.Append(", ");
                text.Append(Names[i]).Append('=').Append(ms.ToString("F3", CultureInfo.InvariantCulture));
            }
            return text.Length > 0 ? text.ToString() : "none";
        }

        /// <summary>A worker, before it hands its result back: its own steps in milliseconds (null when it timed none).</summary>
        internal static double[]? TakeWorker()
        {
            var steps = _workerSteps;
            _workerSteps = null;
            return steps;
        }

        private static readonly double[] _workerTotal = new double[Count];

        /// <summary>A worker's steps, added to the frame that receives them (the job's time, kept apart from the main thread's).</summary>
        internal static void AddWorker(double[]? steps)
        {
            if (!BuildFlavor.IsDev || steps == null) return;
            if (Time.frameCount != _frame) CloseFrame();
            for (int i = 0; i < Count; i++)
            {
                _frameWorkerMs += steps[i];
                _workerTotal[i] += steps[i];
            }
        }

        /// <summary>What the workers spent on one step over the session (tests: the solve ran off the main thread).</summary>
        internal static double WorkerMs(int step) => _workerTotal[step];

        /// <summary>Main thread, once a frame: closes the frame that ended and writes its line.</summary>
        internal static void Tick()
        {
            if (!BuildFlavor.IsDev) return;
            if (_mainThread == 0) _mainThread = Environment.CurrentManagedThreadId;
            if (!_recorders) StartRecorders();
            if (Time.frameCount != _frame) CloseFrame();
            Report();
            WatchGc();
        }

        // Review B246 (dev builds, --hair-gc-watch): the collector's stops, measured from outside the main thread
        // (Runtime/Debug/GcPauseWatch.cs, lane B215), one line per frame that held one, with the heap's size then. The
        // profiler's GC marker read 0.00 in every frame of the lane's runs, so the blame on collections was not proven.
        private static readonly bool GcWatch = BuildFlavor.IsDev && GameSettings.Flag("hair-gc-watch");
        private static bool _gcWatchStarted;
        private static int _gcPausesSeen, _gcStallsSeen;
        private static double _gcMsSeen;

        [System.Runtime.InteropServices.DllImport("libmonobdwgc-2.0.so", EntryPoint = "GC_get_time_limit")]
        private static extern UIntPtr BoehmGetTimeLimit();
        [System.Runtime.InteropServices.DllImport("libmonobdwgc-2.0.so", EntryPoint = "GC_set_time_limit")]
        private static extern void BoehmSetTimeLimit(UIntPtr ms);

        /// <summary>
        /// Review B246 (dev logging): the calling thread's time waiting for a processor so far, in ns (Linux
        /// <c>/proc/thread-self/schedstat</c>, second field), or -1. A slow step whose own CPU time is small and whose run
        /// queue time is large was a busy box, not the step.
        /// </summary>
        internal static long RunQueueNs()
        {
            try
            {
                string text = System.IO.File.ReadAllText("/proc/thread-self/schedstat");
                var fields = text.Split(' ');
                return fields.Length >= 2 && long.TryParse(fields[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out long ns) ? ns : -1;
            }
            catch (Exception) { return -1; }
        }

        private static void WatchGc()
        {
            if (!GcWatch || !Application.isPlaying) return;
            if (!_gcWatchStarted)
            {
                _gcWatchStarted = true;
                Allocation.GcPauseWatch.Start();
                string? limit = GameSettings.Arg("gc-time-limit");
                try
                {
                    if (limit != null && ulong.TryParse(limit, NumberStyles.Integer, CultureInfo.InvariantCulture, out ulong ms))
                        BoehmSetTimeLimit(new UIntPtr(ms));
                    UnityEngine.Debug.Log(string.Format(CultureInfo.InvariantCulture,
                        "ffx hair gc: Boehm time limit {0} ms, incremental {1}, Unity slice {2:F2} ms",
                        BoehmGetTimeLimit().ToUInt64(), UnityEngine.Scripting.GarbageCollector.isIncremental,
                        UnityEngine.Scripting.GarbageCollector.incrementalTimeSliceNanoseconds / 1e6));
                }
                catch (Exception e) when (e is DllNotFoundException || e is EntryPointNotFoundException)
                {
                    UnityEngine.Debug.Log("ffx hair gc: no Boehm time limit here (" + e.GetType().Name + ")");
                }
                return;
            }
            var (pauses, totalMs, longestMs, stalls) = Allocation.GcPauseWatch.Read();
            if (pauses == _gcPausesSeen && stalls == _gcStallsSeen) return;
            UnityEngine.Debug.Log(string.Format(CultureInfo.InvariantCulture,
                "ffx hair gc: before frame {0}: {1} stop(s), {2:F2} ms (longest so far {3:F2} ms), {7} other stall(s) of the watcher; heap {4:F0} MB used of {5:F0} MB; hair steps this frame {6:F3} ms",
                Time.frameCount, pauses - _gcPausesSeen, totalMs - _gcMsSeen, longestMs,
                Profiler.GetMonoUsedSizeLong() / 1048576.0, Profiler.GetMonoHeapSizeLong() / 1048576.0, _frameMs, stalls - _gcStallsSeen));
            _gcPausesSeen = pauses;
            _gcStallsSeen = stalls;
            _gcMsSeen = totalMs;
        }

        private static void StartRecorders()
        {
            _recorders = true;
            if (!BuildFlavor.IsDev || !Application.isPlaying) return;
            try
            {
                _mainRec = ProfilerRecorder.StartNew(ProfilerCategory.Render, "CPU Main Thread Frame Time", 1);
                _presentRec = ProfilerRecorder.StartNew(ProfilerCategory.Render, "CPU Main Thread Present Wait Time", 1);
                _gfxWaitRec = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Gfx.WaitForPresentOnGfxThread", 1);
                _gcRec = ProfilerRecorder.StartNew(ProfilerCategory.Memory, "GC Allocated In Frame", 1);
                _gcTime = Recorder.Get("GarbageCollector.CollectGarbage");
                _gcTime.enabled = true;
                Application.quitting += () => UnityEngine.Debug.Log(Summary());
                _log = true;
            }
            catch
            {
                // No profiler in this player: the steps are still counted, the frame work is not.
            }
        }

        private static void CloseFrame()
        {
            if (_frame != int.MinValue)
            {
                Array.Copy(_stepMs, _closedSteps, Count);
                _closedFrame = _frame;
                if (_frameMs > _worstMs)
                {
                    _worstMs = _frameMs;
                    _worstFrame = _frame;
                    _worstFrameGcMs = GcTime();
                }
                if (_frameMs > 0)
                {
                    _hairFrames++;
                    _totalMs += _frameMs;
                }
                // The line is written when the profiler has this frame's number (WorkLag Ticks from now).
                if (_log && _mainRec.Valid && _frameMs >= ReportMs)
                    _pending.Add(new Pending { Frame = _frame, Ms = _frameMs, WorkerMs = _frameWorkerMs, GcMs = GcTime(), Steps = (double[])_stepMs.Clone() });
            }
            _frame = Time.frameCount;
            _frameMs = 0;
            _frameWorkerMs = 0;
            Array.Clear(_stepMs, 0, Count);
        }

        /// <summary>The profiler's numbers as they stand: main-thread work less waits in milliseconds (-1: none).</summary>
        private static double WorkNow(out long gc)
        {
            double main = _mainRec.Valid && _mainRec.Count > 0 ? _mainRec.LastValue : 0;
            double present = _presentRec.Valid && _presentRec.Count > 0 ? _presentRec.LastValue : 0;
            double gfx = _gfxWaitRec.Valid && _gfxWaitRec.Count > 0 ? _gfxWaitRec.LastValue : 0;
            gc = _gcRec.Valid && _gcRec.Count > 0 ? _gcRec.LastValue : 0;
            return main > 0 ? Math.Max(0d, (main - Math.Max(present, gfx)) * 1e-6) : -1d;
        }

        /// <summary>
        /// Every closed frame on the list gets this Tick's profiler value; the one that has waited
        /// <see cref="WorkLag"/> Ticks writes its line with its own.
        /// </summary>
        private static void Report()
        {
            if (!_mainRec.Valid) return;
            long gc;
            double work = WorkNow(out gc);
            if (work >= 0)
            {
                if (_firstSample) _firstSample = false;
                else if (work > _worstWorkMs) _worstWorkMs = work;
            }
            for (int i = 0; i < _pending.Count; i++)
            {
                var frame = _pending[i];
                frame.Ticks++;
                if (frame.Ticks < WorkLag) continue;
                _pending.RemoveAt(i);
                i--;
                if (frame.Frame == _worstFrame) _worstFrameWorkMs = work;
                if (!_log) continue;
                UnityEngine.Debug.Log(string.Format(CultureInfo.InvariantCulture,
                    "ffx hair prep: frame {0} main={1:F3} ms ({2}){3} | frame work {4}, gc {5} B, GC time {6} ms",
                    frame.Frame, frame.Ms, Describe(frame.Steps), Worker(frame.WorkerMs),
                    work >= 0 ? string.Format(CultureInfo.InvariantCulture, "{0:F3} ms", work) : "n/a", gc, GcText(frame.GcMs)));
            }
        }

        private static string Worker(double ms) => ms > 0.0005 ? FormattableString.Invariant($" worker={ms:F3}") : "";

        /// <summary>The main-thread hair time of one step in the frame being measured (tests).</summary>
        internal static double StepMs(int step) => _stepMs[step] + _closedSteps[step];

        /// <summary>Tests: what the main thread spent on one step since <see cref="ResetForTest"/>, whatever the frame.</summary>
        internal static double SessionMs(int step) => _totalSteps[step];

        /// <summary>The main thread's hair time of all top-level steps this frame and last (tests).</summary>
        internal static double MainMs
        {
            get
            {
                double ms = _frameMs;
                for (int i = 0; i < Count; i++) if (Inner[i]) ms -= _stepMs[i];
                return Math.Max(0d, ms);
            }
        }

        /// <summary>The session so far: the worst hair frame with its own frame work, and the most frame work seen.</summary>
        internal static string Summary() =>
            string.Format(CultureInfo.InvariantCulture,
                "ffx hair prep: worst hair frame {0} main={1:F3} ms (frame work {2}; GC {6} ms); most frame work seen {3} ms; {4} hair frames, {5:F1} ms",
                _worstFrame, _worstMs, Work(_worstFrameWorkMs), Work(_worstWorkMs), _hairFrames, _totalMs, GcText(_worstFrameGcMs));

        private static string Work(double ms) => ms >= 0 ? string.Format(CultureInfo.InvariantCulture, "{0:F3} ms", ms) : "n/a";

        internal static double WorstMs => _worstMs;
        internal static int WorstFrame => _worstFrame;

        internal static long Mark() => Stopwatch.GetTimestamp();

        /// <summary>Milliseconds since <paramref name="from"/> (<see cref="Mark"/>).</summary>
        internal static double MsSince(long from) => (Stopwatch.GetTimestamp() - from) * 1000d / Stopwatch.Frequency;

        private static string Describe(double[] steps)
        {
            var text = new StringBuilder();
            for (int i = 0; i < Count; i++)
            {
                if (steps[i] <= 0.0005) continue;
                if (text.Length > 0) text.Append(", ");
                text.Append(Names[i]).Append('=').Append(steps[i].ToString("F3", CultureInfo.InvariantCulture));
            }
            return text.Length > 0 ? text.ToString() : "none";
        }

        /// <summary>Tests: forget the session's frames.</summary>
        internal static void ResetForTest()
        {
            _frame = int.MinValue;
            _closedFrame = int.MinValue;
            _frameMs = 0;
            _frameWorkerMs = 0;
            _worstMs = 0;
            _worstFrame = 0;
            _hairFrames = 0;
            _totalMs = 0;
            _worstWorkMs = -1d;
            _worstFrameWorkMs = -1d;
            _worstFrameGcMs = -1d;
            _firstSample = true;
            _pending.Clear();
            Array.Clear(_workerTotal, 0, Count);
            Array.Clear(_stepMs, 0, Count);
            Array.Clear(_closedSteps, 0, Count);
            Array.Clear(_totalSteps, 0, Count);
            // The caller is the main thread, whatever a test before this one left running.
            _mainThread = Environment.CurrentManagedThreadId;
        }
    }
}
