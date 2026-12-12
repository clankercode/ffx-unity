// FFXU (lane B246, hair-cold-prep): what hair preparation costs the main thread, by step and by frame.
#nullable enable
using System;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Threading;
using Unity.Profiling;
using UnityEngine;

namespace FFXU.Runtime.Looks.Hair
{
    /// <summary>
    /// Lane B246: the time hair preparation takes, added by step (<see cref="Add"/>), with the main thread's work
    /// per frame (<see cref="Tick"/>, once a frame). A dev player logs every frame that spends at least
    /// <see cref="ReportMs"/> on it, so a hitch can be read from the log:
    /// <c>ffx hair prep: frame N main=.. ms (step=.. ms, ...) worker=.. | frame work .. ms, gc .. B</c>.
    /// A worker's steps are counted apart (<see cref="TakeWorker"/>): they are the job's time, not the main
    /// thread's, and end a frame's line as <c>worker=.. ms</c>. Frame work is the profiler's main-thread frame
    /// time less its waits (the same number the cost self-tests report), read one frame later.
    /// </summary>
    internal static class HairPrepCost
    {
        internal const int WeightsRead = 0, WeightsSolve = 1, WeightsWrite = 2, Draped = 3,
            Read = 4, Select = 5, Knots = 6, Refine = 7, Mesh = 8, Pins = 9, Apply = 10,
            Cast = 11, Displaced = 12, Count = 13;

        /// <summary>A frame spending at least this much of the main thread on hair preparation is logged (dev players).</summary>
        internal const double ReportMs = 0.25;

        private static readonly string[] Names =
        {
            "weightsRead", "weightsSolve", "weightsWrite", "draped",
            "read", "select", "knots", "refine", "mesh", "pins", "apply", "cast", "displaced",
        };

        private static int _mainThread;
        private static int _frame = int.MinValue;
        private static double _frameMs;
        private static double _frameWorkerMs;
        private static readonly double[] _stepMs = new double[Count];

        // The frame that ended last, kept until its line is written and the profiler has its work.
        private static int _closedFrame = int.MinValue, _reportedFrame = int.MinValue;
        private static double _closedMs, _closedWorkerMs;
        private static readonly double[] _closedSteps = new double[Count];
        private static bool _closedWorthALine;

        private static double _worstMs;
        private static int _worstFrame;
        private static int _hairFrames;
        private static double _totalMs;
        // The frame with the most main-thread work, and the most work among frames with hair preparation.
        private static double _worstWorkMs, _worstWorkHairMs, _worstHairWorkMs;
        private static int _worstWorkFrame;
        private static bool _worstHairWorkSeen;

        private static bool _recorders;
        private static ProfilerRecorder _mainRec, _presentRec, _gfxWaitRec, _gcRec;

        [ThreadStatic] private static double[]? _workerSteps;

        /// <summary>True in a dev player that is playing (tests and the editor stay quiet); set once, by the first Tick.</summary>
        private static bool _log;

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

        /// <summary>A worker's steps, added to the frame that receives them (the job's time, kept apart from the main thread's).</summary>
        internal static void AddWorker(double[]? steps)
        {
            if (!BuildFlavor.IsDev || steps == null) return;
            if (Time.frameCount != _frame) CloseFrame();
            for (int i = 0; i < Count; i++) _frameWorkerMs += steps[i];
        }

        /// <summary>Main thread, once a frame: closes the frame that ended and writes its line.</summary>
        internal static void Tick()
        {
            if (!BuildFlavor.IsDev) return;
            if (!_recorders) StartRecorders();
            if (Time.frameCount != _frame) CloseFrame();
            Report();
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
                _closedMs = _frameMs;
                _closedWorkerMs = _frameWorkerMs;
                _closedFrame = _frame;
                _closedWorthALine = _frameMs >= ReportMs;
                if (_frameMs > _worstMs)
                {
                    _worstMs = _frameMs;
                    _worstFrame = _frame;
                }
                if (_frameMs > 0)
                {
                    _hairFrames++;
                    _totalMs += _frameMs;
                }
            }
            _frame = Time.frameCount;
            _frameMs = 0;
            _frameWorkerMs = 0;
            Array.Clear(_stepMs, 0, Count);
        }

        /// <summary>
        /// The profiler's numbers for the frame that ended (<see cref="_closedFrame"/>): they arrive one frame
        /// after it, so the frame is reported at the Tick after the one that closed it.
        /// </summary>
        private static void Report()
        {
            if (_closedFrame == _reportedFrame || !_mainRec.Valid) return;
            // A second frame ended before this one was reported (no Tick between them): its work is gone, keep the line.
            double main = _mainRec.Count > 0 ? _mainRec.LastValue : 0;
            double present = _presentRec.Valid && _presentRec.Count > 0 ? _presentRec.LastValue : 0;
            double gfx = _gfxWaitRec.Valid && _gfxWaitRec.Count > 0 ? _gfxWaitRec.LastValue : 0;
            double work = main > 0 ? Math.Max(0d, (main - Math.Max(present, gfx)) * 1e-6) : -1d;
            long gc = _gcRec.Valid && _gcRec.Count > 0 ? _gcRec.LastValue : 0;
            _reportedFrame = _closedFrame;

            // The first frames have no sample yet.
            bool first = !_worstHairWorkSeen;
            _worstHairWorkSeen = true;
            if (work >= 0 && !first)
            {
                if (_closedMs > 0 && work > _worstHairWorkMs) _worstHairWorkMs = work;
                if (work > _worstWorkMs)
                {
                    _worstWorkMs = work;
                    _worstWorkFrame = _closedFrame;
                    _worstWorkHairMs = _closedMs;
                }
            }
            if (_log && _closedWorthALine)
                UnityEngine.Debug.Log(string.Format(CultureInfo.InvariantCulture,
                    "ffx hair prep: frame {0} main={1:F3} ms ({2}){3}{4} | gc {5} B",
                    _closedFrame, _closedMs, Describe(_closedSteps), Worker(_closedWorkerMs),
                    work >= 0 ? string.Format(CultureInfo.InvariantCulture, " | frame work {0:F3} ms", work) : " | frame work n/a",
                    gc));
        }

        private static string Worker(double ms) => ms > 0.0005 ? FormattableString.Invariant($" worker={ms:F3}") : "";

        /// <summary>The main-thread hair time of one step in the frame being measured (tests).</summary>
        internal static double StepMs(int step) => _stepMs[step] + _closedSteps[step];

        /// <summary>The session so far: the worst hair frame, and the frames with the most main-thread work.</summary>
        internal static string Summary() =>
            string.Format(CultureInfo.InvariantCulture,
                "ffx hair prep: worst hair frame {0} main={1:F3} ms (frame work {2:F3} ms); "
                + "worst frame work {3:F3} ms at frame {4} (hair {5:F3} ms); {6} hair frames, {7:F1} ms",
                _worstFrame, _worstMs, _worstHairWorkMs, _worstWorkMs, _worstWorkFrame, _worstWorkHairMs, _hairFrames, _totalMs);

        internal static double WorstMs => _worstMs;
        internal static int WorstFrame => _worstFrame;

        internal static long Mark() => Stopwatch.GetTimestamp();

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
            _reportedFrame = int.MinValue;
            _frameMs = 0;
            _frameWorkerMs = 0;
            _closedMs = 0;
            _closedWorkerMs = 0;
            _worstMs = 0;
            _worstFrame = 0;
            _hairFrames = 0;
            _totalMs = 0;
            _worstWorkMs = 0;
            _worstWorkHairMs = 0;
            _worstHairWorkMs = 0;
            _worstWorkFrame = 0;
            _worstHairWorkSeen = false;
            Array.Clear(_stepMs, 0, Count);
            Array.Clear(_closedSteps, 0, Count);
        }
    }
}
