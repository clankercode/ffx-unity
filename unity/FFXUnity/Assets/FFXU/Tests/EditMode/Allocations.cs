// FFXU (lane R1, fx-remaster): counting a test's own allocations.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using NUnit.Framework;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.Profiling;

namespace FFXU.Tests
{
    /// <summary>
    /// The GC allocations a piece of code makes on the thread that runs it, for "does not allocate" tests.
    /// <para>
    /// Unity's <c>Is.Not.AllocatingGCMemory()</c> is not that: it filters its recorder to the current thread and then
    /// calls <c>CollectFromAllThreads()</c> before it reads the count, so an allocation any other thread of the
    /// editor makes while the body runs is counted too. Measured here (2000 measurements each): an empty body, with
    /// a second thread allocating, was reported as allocating 13 and 51 times. A test that used the constraint
    /// failed now and then for that reason alone (2 runs in 4 on a busy machine).
    /// </para>
    /// <para>
    /// <see cref="OnThisThread"/> reads the count before that call. That used to remove nearly all of it, not all:
    /// beside a thread that does nothing but allocate, an empty body still read 1 in 3 of 4500 measurements. Lane
    /// B543 found why (lane R1 wrote "not known"): the count is the collector's doing. The per-thread sampler let one
    /// count of another thread's allocation through in 263 of 300,087 windows while this thread allocated nothing,
    /// at a low load and under one alike. The strays came in bursts, and a burst follows a stall of the collector
    /// (110 collections beside a thread allocating non-stop; which collection a stray belongs to was not captured).
    /// Two in a row, when collections come in quick succession, were judged this thread's own: that is release 244's
    /// <c>AllocationsTests</c> (56112 B) and boss-bar plate (117120 B) failures. So a measurement holds the editor's
    /// collector off (<see cref="Collector"/>) and a window in which a collection ran anyway is no measurement:
    /// held off, thousands of measurements beside such a thread under load read none (lane B543's after-run).
    /// </para>
    /// <para>
    /// That was not enough (lane B562). The byte count is still Boehm's process-wide total, and the gate is
    /// <c>Recorder.Get("GC.Alloc")</c>, one shared recorder. Under a full EditMode run its thread filter reports
    /// another thread's allocation as this thread's (two such counts in a row, or one the stray rule does not
    /// take back). The judge then answers the process-wide delta: release 244 and 258, and batch 228, read
    /// 56-133 KB for a window that allocated nothing. <c>GC.GetAllocatedBytesForCurrentThread</c> cannot replace
    /// the total: Unity's Mono leaves it at 0 (lane B133), so a planted allocation would pass. A measurement
    /// therefore also opens a private <see cref="ProfilerRecorder"/> for <c>GC.Alloc</c> on this thread only
    /// (<see cref="ThreadAlloc"/>). A window that recorder did not see is another thread's, whatever the shared
    /// recorder and the process-wide total say. A planted allocation still moves the private recorder, so it
    /// still fails.
    /// </para>
    /// </summary>
    public static class Allocations
    {
        /// <summary>One measurement: the allocations (blocks of GC memory, as the profiler counts them) while <paramref name="body"/> ran once.</summary>
        public static int OnThisThread(Action body)
        {
            var recorder = Recorder.Get("GC.Alloc");
            // off first: that drops what it counted before
            recorder.enabled = false;
            recorder.FilterToCurrentThread();
            recorder.enabled = true;
            int count;
            using (Collector.Held())
            {
                try { body(); }
                finally
                {
                    recorder.enabled = false;
                    // read while it is still this thread's count, then leave the recorder as others expect it
                    count = recorder.sampleBlockCount;
                    recorder.CollectFromAllThreads();
                }
            }
            return count;
        }

        /// <summary>
        /// The least of up to <paramref name="attempts"/> measurements of <paramref name="body"/> (it stops at the
        /// first that reads 0): what the body allocates each time. The body must do the same work each time it is
        /// run, and one that allocates only now and then (a list that grows) must loop often enough to do it
        /// every time.
        /// </summary>
        public static int Least(Action body, int attempts = 3)
        {
            int least = int.MaxValue;
            for (int i = 0; i < attempts && least > 0; i++) least = Math.Min(least, OnThisThread(body));
            return least;
        }

        /// <summary>
        /// The bytes a window of code allocates on this thread, for tests that read <c>AllocCounter</c>.
        /// <paramref name="measureOnce"/> opens the window (<c>AllocCounter.TotalBytes()</c>), runs the code and answers
        /// <c>AllocCounter.Since</c>. In the editor the counter is the whole process's (Boehm's running total, every
        /// thread), so a window also reads whatever another thread allocated meanwhile. Lane B367 found what that is:
        /// Mono's finalizer thread, when a collection ends (about 1.3 KB for the editor's own finalizers; 4048 B for each
        /// 4000-byte array a finalizer allocates, measured in its review), and now and then the timer scheduler or a
        /// thread-pool worker. <c>MessageViewBareTests.AMessageLineIsTheSameInBothLooksThroughF7</c> failed that way
        /// (1440 B).
        /// <para>
        /// Up to <paramref name="attempts"/> windows are read, by <see cref="Judge"/>, the collector held off while
        /// they are (lane B543): a window that read 0 ends the asking; a window in which the per-thread sampler
        /// (<see cref="OnThisThread"/>) saw this thread allocate is the answer, as one window always was, and is not
        /// dropped because a later window was clean (a lazy path first used inside the window allocates once); a window
        /// with bytes and nothing on this thread is another thread's and does not count. The sampler missed no
        /// allocation of the test's thread in 75,000 measurements of the B367 review (one object to fifteen arrays,
        /// after 72 MB of garbage in the frame, beside a thread allocating non-stop). A negative answer (the counter
        /// cannot be read) is passed on as it is.
        /// </para>
        /// <para>
        /// The gate covers the whole lambda, and the byte window only what follows its first read of the counter. So the
        /// lambda's first statement reads the counter: what it makes before that is this thread's allocation in the gate's
        /// eyes, and another thread's bytes inside the window are then answered as its own (lane B562 review:
        /// <c>EffectAllocTests</c> made its object first and failed 40 of 40 times beside four allocating threads). What a
        /// window needs before it opens goes in <see cref="LeastBytes(Action, Func{long}, int)"/>'s first argument.
        /// </para>
        /// </summary>
        public static long LeastBytes(Func<long> measureOnce, int attempts = 3) =>
            LeastBytes(() => { }, measureOnce, attempts);

        /// <summary>
        /// As <see cref="LeastBytes(Func{long}, int)"/>, with <paramref name="setup"/> run before each window and outside
        /// the gate (lane B562 review). A fresh object, two updates, whatever the measured code needs first: it belongs
        /// here, never inside <paramref name="measureOnce"/> before the counter is read.
        /// </summary>
        public static long LeastBytes(Action setup, Func<long> measureOnce, int attempts = 3)
        {
            using (ThreadAlloc.Open())
            using (Collector.Held())
                return Judge(() => { setup(); return OneWindow(measureOnce, ThreadAlloc.Active); }, attempts);
        }

        /// <summary>One window read as <see cref="LeastBytes"/> reads it, without the rule: the proof tests compare the
        /// gates.</summary>
        internal static Window Gate(Func<long> measureOnce, bool threadCounter) => OneWindow(measureOnce, threadCounter);

        /// <summary>
        /// For the proof under load (lane B562 review): <paramref name="windows"/> empty windows read by each gate in
        /// turn, the collector held and the private recorder open, as a measurement holds both (<see cref="Gate"/> alone
        /// does not open it, and with no private recorder a window falls back to the shared one). Answers how many
        /// windows each gate counted another thread's allocation in.
        /// </summary>
        internal static (int Shared, int Private) GatesUnderLoad(AllocLoad load, int windows)
        {
            long target = 0;
            Func<long> empty = () =>
            {
                long deadline = Stopwatch.GetTimestamp() + Stopwatch.Frequency * 2;
                while (load.Made < target && Stopwatch.GetTimestamp() < deadline) { }
                return 0;
            };
            int shared = 0, privateGate = 0;
            using (ThreadAlloc.Open())
            using (Collector.Held())
            {
                for (int i = 0; i < windows; i++)
                {
                    target = load.Made + 40;
                    if (Gate(empty, false).Mine > 0) shared++;
                    target = load.Made + 40;
                    if (Gate(empty, true).Mine > 0) privateGate++;
                }
            }
            return (shared, privateGate);
        }

        /// <summary>
        /// The measurement before lane B562: the process-wide counter, gated only by the shared recorder.
        /// Proof tests compare it with <see cref="LeastBytes"/> under the same load. Not for new windows.
        /// </summary>
        internal static long LeastBytesShared(Func<long> measureOnce, int attempts = 3)
        {
            using (Collector.Held()) return Judge(() => OneWindow(measureOnce, false), attempts);
        }

        /// <summary>Whether a measurement can ignore other threads (the private recorder started and saw a planted allocation).</summary>
        internal static bool ThreadCounterOn => ThreadAlloc.Installed;

        /// <summary>Which construction the private recorder used (for the proof log).</summary>
        internal static string ThreadCounterHow => ThreadAlloc.How;

        /// <summary>One window's read: the counter's bytes, the sampler's blocks on this thread, and whether a collection ran while it was open.</summary>
        internal readonly struct Window
        {
            public readonly long Bytes;
            public readonly int Mine;
            public readonly bool Collected;

            public Window(long bytes, int mine, bool collected) { Bytes = bytes; Mine = mine; Collected = collected; }
        }

        /// <summary>
        /// One window: the counter's bytes (<paramref name="measureOnce"/> opens it, runs the code and answers
        /// <c>AllocCounter.Since</c>), and how many blocks the per-thread sampler counted on this thread meanwhile.
        /// The sampler's count is readable only once the recorder is disabled (measured in the B367 review).
        /// </summary>
        private static Window OneWindow(Func<long> measureOnce, bool threadCounter)
        {
            // A fresh private buffer per window: a later window must not inherit an earlier one's samples,
            // and a full buffer must not look like "nothing new" (Count stops growing once it wraps).
            if (threadCounter) ThreadAlloc.Restart();
            bool threadOn = threadCounter && ThreadAlloc.Active;
            ulong before = Collector.Count;
            var recorder = Recorder.Get("GC.Alloc");
            recorder.enabled = false;
            recorder.FilterToCurrentThread();
            recorder.enabled = true;
            // Shared-recorder setup can itself allocate. Those samples are not the body's: the private
            // count starts after it, and is read again before the shared recorder is torn down.
            int threadBefore = threadOn ? ThreadAlloc.Count : 0;
            long bytes;
            int mine;
            int threadAfter = threadBefore;
            try { bytes = measureOnce(); }
            finally
            {
                if (threadOn) threadAfter = ThreadAlloc.Count;
                recorder.enabled = false;
                mine = recorder.sampleBlockCount;
                recorder.CollectFromAllThreads();
            }
            if (threadOn)
            {
                int seen = threadAfter - threadBefore - ThreadAlloc.ReadBias;
                if (ThreadAlloc.Wrapped)
                    mine = Math.Max(mine, 1); // more samples than the buffer holds: this thread did allocate
                else if (seen <= 0)
                {
                    // Nothing of this thread's. Leave the process-wide bytes: Judge already ignores a window
                    // with bytes and mine 0, and a single stray sample is dropped when the next window is
                    // another thread's. Zeroing the bytes would make that next window look clean, and Judge
                    // would keep the stray (a 1376 B finalizer burst in the full suite).
                    mine = 0;
                }
                else
                    mine = seen;
            }
            return new Window(bytes, mine, Collector.Usable && Collector.Count != before);
        }

        /// <summary>The most windows in a row that a collection ran in and that are asked again, none of them
        /// judged.</summary>
        internal const int MostUnjudged = 3;

        /// <summary>
        /// The rule behind <see cref="LeastBytes"/>, over <paramref name="attempts"/> windows read from
        /// <paramref name="nextWindow"/> (each: the counter's bytes, the sampler's blocks on this thread, and whether a
        /// collection ran in it), and one window more when this thread allocated in the last of them.
        /// <list type="bullet">
        /// <item><description>A window that read 0 ends the asking: nothing was allocated at all.</description></item>
        /// <item><description>A window a collection ran in (<see cref="Window.Collected"/>) is no measurement, while
        /// fewer than <see cref="MostUnjudged"/> were: its counts may be the collector's (lane B543), so it is asked
        /// again and uses up no attempt. Should collections come with every window (an explicit <c>GC.Collect()</c>
        /// each time), the windows after those are judged like any other: counts that come every time
        /// stand.</description></item>
        /// <item><description>A window in which this thread allocated is the answer (the least of two in a row): one
        /// window always failed a test for it, and a later clean window must not hide a lazy path first used inside
        /// the window.</description></item>
        /// <item><description>A window with bytes and nothing on this thread is another thread's: it does not
        /// count.</description></item>
        /// <item><description>The sampler can still let one count of another thread's allocation through while that
        /// thread allocates, in a window a collection ran in although the collector was held off (one that was on its
        /// way, or another thread's explicit collect): the window is not judged. So the old rule for a single count
        /// stays as the backstop: it is taken back when the window after it shows another thread's allocation with
        /// nothing of this thread's; followed by a clean window, or by more of this thread's, it
        /// stands.</description></item>
        /// </list>
        /// </summary>
        internal static long Judge(Func<Window> nextWindow, int attempts)
        {
            long pending = -1, others = 0;
            int pendingMine = 0, otherWindows = 0, windows = 0, unjudged = 0;
            for (int i = 0; i <= attempts;)
            {
                bool extra = i == attempts; // the one window after this thread's allocation in the last ordinary window
                if (extra && pending < 0) break;
                Window window = nextWindow();
                windows++;
                if (window.Bytes < 0) return window.Bytes;
                if (window.Bytes == 0) break;
                long bytes = window.Bytes;
                int mine = window.Mine;
                if (window.Collected && unjudged < MostUnjudged)
                {
                    unjudged++;
                    TestContext.WriteLine("allocation window: " + bytes + " B while a collection ran (" + mine
                        + " count(s) on this thread): no measurement, asked again");
                    continue;
                }
                i++;
                if (mine == 0)
                {
                    others += bytes;
                    otherWindows++;
                    if (pending >= 0 && pendingMine <= 1)
                    {
                        TestContext.WriteLine("allocation window: " + pending + " B with a single count on this thread, then " + bytes
                            + " B with none: the sampler's stray count while another thread allocates; not counted");
                        pending = -1;
                    }
                    continue;
                }
                if (pending >= 0) return Math.Min(pending, bytes);
                pending = bytes;
                pendingMine = mine;
            }
            if (pending >= 0) return pending;
            if (otherWindows > 0)
                TestContext.WriteLine("allocation window: " + others + " B were allocated by other threads of the editor in "
                    + otherWindows + " of " + windows + " windows while this thread allocated nothing; not counted");
            return 0;
        }

        /// <summary>The editor's collector's switches are there (the Linux editor's Boehm library; elsewhere none).</summary>
        internal static bool CollectorUsable => Collector.Usable;

        /// <summary>How many collections the editor's collector ran (0 where it cannot be read).</summary>
        internal static ulong Collections => Collector.Count;

        /// <summary>Test seam: the collector held off for as long as the caller's scope lasts, as a measurement holds it.</summary>
        internal static IDisposable CollectorHeld() => Collector.Held();

        /// <summary>
        /// The editor's collector (Boehm, <c>libmonobdwgc-2.0.so</c>), held off while a measurement is open (lane
        /// B543). Its automatic collections are what put another thread's allocation into this thread's count (the
        /// class's words), and nothing else of theirs is needed for the measurement's length: memory grows by what the
        /// other threads allocate meanwhile and is collected at the next collection. A collection that runs while a
        /// window is open anyway (one on its way, or an explicit <c>GC.Collect()</c> of another thread, should the hold
        /// let it) marks the window (<see cref="Window.Collected"/>), and that window is not judged. Where the library
        /// or its switches are not there (another editor platform) nothing is held and no window is marked.
        /// </summary>
        private static class Collector
        {
            [DllImport("libmonobdwgc-2.0.so", EntryPoint = "GC_set_disable_automatic_collection")]
            private static extern void SetAutomatic(int value);

            [DllImport("libmonobdwgc-2.0.so", EntryPoint = "GC_get_gc_no")]
            private static extern ulong Number();

            internal static readonly bool Usable = Probe();
            // A reference count, taken with Interlocked: a hold taken on one thread and released on another (an
            // async caller) must not race a plain count into the wrong switch state. The decrement is floored at
            // zero (compare-exchange): a Hold disposed twice cannot drive it negative, which would leave the next
            // hold never disabling anything. Hold stays a struct: it is created inside every measurement window,
            // and a class would be one allocation of this thread's in every window (review, lane B543).
            private static int _holds;

            internal static ulong Count => Usable ? Number() : 0;

            private static bool Probe()
            {
                try { SetAutomatic(0); return true; }
                catch (Exception e) when (e is DllNotFoundException || e is EntryPointNotFoundException) { return false; }
            }

            internal static Hold Held()
            {
                if (Usable && Interlocked.Increment(ref _holds) == 1) SetAutomatic(1);
                return new Hold();
            }

            /// <summary>Gives the collector back when the scope that asked for it ends; measurements do not nest in practice.</summary>
            internal readonly struct Hold : IDisposable
            {
                public void Dispose()
                {
                    if (!Usable) return;
                    while (true)
                    {
                        int holds = Volatile.Read(ref _holds);
                        if (holds <= 0) return;
                        if (Interlocked.CompareExchange(ref _holds, holds - 1, holds) == holds)
                        {
                            if (holds - 1 == 0) SetAutomatic(0);
                            return;
                        }
                    }
                }
            }
        }

        /// <summary>Runs <paramref name="body"/> once (the first call of a method may allocate), then requires it to allocate nothing.</summary>
        public static void None(string what, Action body)
        {
            body();
            Assert.That(Least(body), Is.EqualTo(0), what + ": allocations on this thread, each time it runs");
        }

        /// <summary>
        /// A private <c>GC.Alloc</c> recorder for the thread that opened it (lane B562). Unlike
        /// <c>Recorder.Get</c>, which is one recorder for the whole editor, this one collects only on the
        /// thread that started it, so another thread's allocation cannot land in its count.
        /// </summary>
        private static class ThreadAlloc
        {
            const int Capacity = 256;
            // Not SumAllSamplesInFrame: an EditMode window does not end a frame, so that sum would stay 0.
            const ProfilerRecorderOptions Options =
                ProfilerRecorderOptions.CollectOnlyOnCurrentThread
                | ProfilerRecorderOptions.WrapAroundWhenCapacityReached
                | ProfilerRecorderOptions.StartImmediately;

            const int KindName = 1;
            const int KindMemory = 2;
            const int KindMarker = 3;

            [ThreadStatic] static ProfilerRecorder _recorder;
            [ThreadStatic] static int _depth;
            [ThreadStatic] static int _bias;
            [ThreadStatic] static bool _installed;
            static bool _works; // survives the session: a later test can see that the recorder started
            static int _kind; // which construction saw a planted allocation; -1 none of them did

            internal static bool Installed => _installed || _works;

            internal static string How
            {
                get
                {
                    switch (_kind)
                    {
                        case KindName: return "GC.Alloc by name";
                        case KindMemory: return "Memory/GC.Alloc";
                        case KindMarker: return "ProfilerMarker GC.Alloc";
                        case -1: return "none (shared recorder only)";
                        default: return "not opened";
                    }
                }
            }

            internal static bool Active => _depth > 0 && _recorder.Valid;

            internal static int Count => _recorder.Valid ? _recorder.Count : 0;

            internal static bool Wrapped => _recorder.Valid && _recorder.WrappedAround;

            /// <summary>Samples one read of <see cref="Count"/> itself adds, subtracted from a window.</summary>
            internal static int ReadBias => _bias;

            internal readonly struct Hold : IDisposable
            {
                public void Dispose()
                {
                    if (--_depth > 0) return;
                    if (_recorder.Valid) _recorder.Dispose();
                    _recorder = default;
                    _installed = false;
                }
            }

            internal static Hold Open()
            {
                if (_depth++ == 0)
                {
                    _recorder = OpenRecorder();
                    _installed = _recorder.Valid;
                    if (_installed) { _works = true; _bias = 0; } // Restart calibrates before the first window
                }
                return new Hold();
            }

            /// <summary>
            /// A recorder that sees a planted allocation on this thread. The string constructor finds a
            /// counter or a marker by name; <c>GC.Alloc</c> is the marker <c>Recorder.Get</c> uses, and a
            /// name lookup may not find a marker. <c>new ProfilerMarker("GC.Alloc")</c> returns the existing
            /// marker when that name is already registered. A recorder that stays at 0 for a planted byte
            /// is not used: answering 0 from it would hide a real allocation.
            /// </summary>
            static ProfilerRecorder OpenRecorder()
            {
                // A miss is this call only. Latching "none" for the session would put every later
                // window back on the shared recorder, which is the flake the full suite still hit.
                if (_kind > 0)
                {
                    if (TryKind(_kind, out ProfilerRecorder known)) return known;
                    _kind = 0; // that construction stopped seeing allocations; try the others again
                }
                for (int kind = KindName; kind <= KindMarker; kind++)
                {
                    if (TryKind(kind, out ProfilerRecorder rec))
                    {
                        _kind = kind;
                        return rec;
                    }
                }
                _kind = -1; // none saw the plant: this call is on the shared recorder alone
                return default;
            }

            /// <summary>
            /// One construction, or nothing. A constructor the editor rejects is the same as a recorder
            /// that stays at 0: not a measurement, so the next construction is tried. Answering 0 from a
            /// throw would hide a real allocation.
            /// </summary>
            static bool TryKind(int kind, out ProfilerRecorder rec)
            {
                rec = default;
                try
                {
                    rec = Make(kind);
                    if (SeesPlanted(ref rec)) return true;
                }
                catch (Exception)
                {
                    // rejected construction: fall through and dispose whatever came back
                }
                if (rec.Valid) rec.Dispose();
                rec = default;
                return false;
            }

            static ProfilerRecorder Make(int kind)
            {
                if (kind == KindMemory)
                    return new ProfilerRecorder(ProfilerCategory.Memory, "GC.Alloc", Capacity, Options);
                if (kind == KindMarker)
                    return new ProfilerRecorder(new ProfilerMarker("GC.Alloc"), Capacity, Options);
                return new ProfilerRecorder("GC.Alloc", Capacity, Options);
            }

            /// <summary>
            /// True when one allocation on this thread moves the recorder by more than a count-read does.
            /// The recorder is left stopped and empty: the first window must not inherit the probe's sample.
            /// </summary>
            static bool SeesPlanted(ref ProfilerRecorder rec)
            {
                if (!rec.Valid) return false;
                rec.Reset();
                rec.Start();
                int a = rec.Count;
                int b = rec.Count;
                int bias = b - a;
                if (bias < 0) bias = 0;
                int before = rec.Count;
                byte[] sink = new byte[24];
                int after = rec.Count;
                GC.KeepAlive(sink);
                bool saw = after - before > bias;
                rec.Reset(); // stop and drop the probe's sample
                return saw;
            }

            /// <summary>Drops samples from the window before this one, and starts collecting again.</summary>
            internal static void Restart()
            {
                if (!_recorder.Valid) return;
                _recorder.Reset();
                _recorder.Start();
                _bias = Calibrate();
            }

            /// <summary>How many samples reading the count adds. Two reads, nothing else between them.</summary>
            static int Calibrate()
            {
                int a = _recorder.Count;
                int b = _recorder.Count;
                int bias = b - a;
                return bias < 0 ? 0 : bias;
            }
        }
    }

    /// <summary>
    /// Threads that allocate for as long as the caller holds this, for a zero-allocation window's proof
    /// under load (lane B562). Managed allocations only: no Unity API, so a background thread may run it.
    /// </summary>
    public sealed class AllocLoad : IDisposable
    {
        readonly Thread[] _threads;
        readonly bool[] _stop;
        long _made;

        AllocLoad(int threads)
        {
            _stop = new bool[threads];
            _threads = new Thread[threads];
            for (int i = 0; i < threads; i++)
            {
                int id = i;
                _threads[i] = new Thread(() => Run(id)) { IsBackground = true, Name = "alloc-load" };
                _threads[i].Start();
            }
        }

        /// <summary>Starts <paramref name="threads"/> background allocators. Dispose joins them.</summary>
        public static AllocLoad Start(int threads)
        {
            if (threads < 1) threads = 1;
            return new AllocLoad(threads);
        }

        public long Made => Interlocked.Read(ref _made);

        void Run(int id)
        {
            object sink = null;
            while (!Volatile.Read(ref _stop[id]))
            {
                sink = new byte[64];
                Interlocked.Increment(ref _made);
            }
            GC.KeepAlive(sink);
        }

        public void Dispose()
        {
            for (int i = 0; i < _stop.Length; i++) Volatile.Write(ref _stop[i], true);
            for (int i = 0; i < _threads.Length; i++) _threads[i].Join();
        }
    }

    public sealed class AllocationsTests
    {
        [Test]
        public void ItCountsTheBodysOwnAllocations()
        {
            object sink = null;
            Action ten = () => { for (int i = 0; i < 10; i++) sink = new byte[64]; };
            ten();
            Assert.That(Allocations.OnThisThread(ten), Is.EqualTo(10));
            Assert.That(Allocations.Least(ten), Is.EqualTo(10), "what a body allocates every time is not hidden by asking again");
            Assert.That(Allocations.Least(() => { }), Is.EqualTo(0));
            Assert.That(sink, Is.Not.Null);
        }

        [Test]
        public void AnAllocationOnlyTheFirstTimeIsNotTheBodysOwn()
        {
            // what Least is for: one stray count among the attempts (here the body's own, once) does not fail a test
            object sink = null;
            int runs = 0;
            Action once = () => { if (runs++ == 0) sink = new byte[64]; };
            Assert.That(Allocations.Least(once), Is.EqualTo(0));
            Assert.That(runs, Is.EqualTo(2), "it stops at the first measurement that reads 0");
            Assert.That(sink, Is.Not.Null);
        }

        [Test]
        public void LeastBytesCountsTheBodysOwnAllocation()
        {
            byte[] sink = null;
            long bytes = Allocations.LeastBytes(() =>
            {
                long before = FFXU.Runtime.Allocation.AllocCounter.TotalBytes();
                sink = new byte[65536];
                return FFXU.Runtime.Allocation.AllocCounter.Since(before);
            });
            GC.KeepAlive(sink);
            Assert.That(bytes, Is.GreaterThanOrEqualTo(65536), "a window that allocates is not answered 0, however often it is asked");
        }

        [Test]
        public void LeastBytesAnswersOneBytePerCallAsAllocating()
        {
            // Review (lane B543): a real per-call allocation must still go red under the held collector and the
            // collected-window re-ask. One byte a call, beside a thread allocating all the while, is the smallest
            // such allocation: the judge must not explain it away as another thread's, collection's, or a stray.
            bool stop = false;
            object other = null;
            var thread = new Thread(() => { while (!Volatile.Read(ref stop)) other = new byte[64]; }) { IsBackground = true };
            thread.Start();
            try
            {
                byte[] sink = null;
                long bytes = Allocations.LeastBytes(() =>
                {
                    long before = FFXU.Runtime.Allocation.AllocCounter.TotalBytes();
                    sink = new byte[1];
                    return FFXU.Runtime.Allocation.AllocCounter.Since(before);
                });
                GC.KeepAlive(sink);
                Assert.That(bytes, Is.GreaterThan(0), "one byte a call is this thread's allocation, however the windows are asked");
            }
            finally { Volatile.Write(ref stop, true); thread.Join(); GC.KeepAlive(other); }
        }

        [Test]
        public void LeastBytesStaysZeroWhileOtherThreadsAllocate()
        {
            // Lane B562. The process-wide counter moves (that is what release 244 and 258 answered). The
            // shared-recorder measurement (LeastBytes before this lane) is run beside it and its hits are
            // logged: under a full suite that gate accepted the process-wide delta; here it may or may not,
            // and the new measurement must not. A planted byte in the same load must still be seen.
            using (AllocLoad load = AllocLoad.Start(4))
            {
                long rawSum = 0;
                int sharedHits = 0, answered = 0;
                const int windows = 80;
                for (int i = 0; i < windows; i++)
                {
                    long raw = 0;
                    long neu = Allocations.LeastBytes(() =>
                    {
                        long before = FFXU.Runtime.Allocation.AllocCounter.TotalBytes();
                        long target = load.Made + 200;
                        long deadline = Stopwatch.GetTimestamp() + Stopwatch.Frequency * 2;
                        while (load.Made < target && Stopwatch.GetTimestamp() < deadline) Thread.Yield();
                        raw = FFXU.Runtime.Allocation.AllocCounter.Since(before);
                        return raw;
                    });
                    long old = Allocations.LeastBytesShared(() =>
                    {
                        long before = FFXU.Runtime.Allocation.AllocCounter.TotalBytes();
                        long target = load.Made + 200;
                        long deadline = Stopwatch.GetTimestamp() + Stopwatch.Frequency * 2;
                        while (load.Made < target && Stopwatch.GetTimestamp() < deadline) Thread.Yield();
                        return FFXU.Runtime.Allocation.AllocCounter.Since(before);
                    });
                    rawSum += raw;
                    if (neu != 0) answered++;
                    if (old != 0) sharedHits++;
                }
                TestContext.WriteLine("alloc-load: process-wide " + rawSum + " B over " + windows
                    + " windows; shared-recorder hits " + sharedHits + "; private-recorder hits " + answered
                    + "; made " + load.Made + "; recorder " + Allocations.ThreadCounterHow);
                Assert.That(Allocations.ThreadCounterOn, Is.True, "the private GC.Alloc recorder started");
                Assert.That(rawSum, Is.GreaterThan(0), "the process-wide counter still reads the other threads");
                Assert.That(answered, Is.EqualTo(0), windows + " windows beside four allocating threads");

                // Review: the gates themselves, over empty windows, the collector held and the private recorder open, as
                // a measurement holds both (Gate alone does not open it: with no private recorder a window is the shared
                // recorder's). The shared recorder's thread filter lets another thread's allocation through as this
                // thread's in about 3 of 1,000 such windows; the private recorder must let none through. A window with
                // bytes and a count of this thread's is answered as this thread's allocation, so one that comes twice
                // in a row, or one the stray rule keeps, fails a test that allocated nothing.
                var gates = Allocations.GatesUnderLoad(load, 20000);
                TestContext.WriteLine("alloc-load gates: another thread's allocation counted as this thread's in " + gates.Shared
                    + " of 20000 empty windows by the shared recorder, in " + gates.Private + " by the private one");
                Assert.That(gates.Private, Is.EqualTo(0), "20000 empty windows beside four allocating threads: the private recorder"
                    + " counts nothing of another thread's");

                byte[] sink = null;
                long planted = Allocations.LeastBytes(() =>
                {
                    long before = FFXU.Runtime.Allocation.AllocCounter.TotalBytes();
                    sink = new byte[1];
                    return FFXU.Runtime.Allocation.AllocCounter.Since(before);
                });
                GC.KeepAlive(sink);
                Assert.That(planted, Is.GreaterThan(0), "one byte a call is still this thread's, beside the same load");
            }
        }

        [Test]
        public void ACollectorHoldDisposedTwiceReleasesOnce()
        {
            // Review (lane B543): a Hold disposed twice must not drive the count negative (the next hold would then
            // never disable automatic collection, silently un-holding every later measurement). Proof by effect:
            // after the double dispose, a fresh hold still holds the collector off while a thread allocates.
            Assert.That(Allocations.CollectorUsable, Is.True, "the Linux editor's collector is Boehm, whose switches this uses");
            IDisposable held = Allocations.CollectorHeld();
            held.Dispose();
            held.Dispose();
            bool stop = false;
            object sink = null;
            var other = new Thread(() =>
            {
                while (!Volatile.Read(ref stop)) sink = new byte[64];
                GC.KeepAlive(sink);
            }) { IsBackground = true };
            other.Start();
            try
            {
                var watch = Stopwatch.StartNew();
                ulong first = Allocations.Collections;
                while (Allocations.Collections == first && watch.Elapsed.TotalSeconds < 3) { }
                double alone = watch.Elapsed.TotalSeconds;
                Assert.That(Allocations.Collections, Is.GreaterThan(first), "left alone, the collector ran within 3 s");
                double span = Math.Min(alone, 0.3);
                first = Allocations.Collections;
                watch.Restart();
                using (Allocations.CollectorHeld())
                    while (watch.Elapsed.TotalSeconds < span) { }
                Assert.That(Allocations.Collections, Is.EqualTo(first),
                    "a hold after a double dispose still holds for as long as a collection took to come");
            }
            finally { Volatile.Write(ref stop, true); other.Join(); }
        }

        [Test]
        public void LeastBytesIsNotMovedByAnotherThreadsAllocations()
        {
            bool stop = false;
            long made = 0;
            object sink = null;
            var other = new Thread(() =>
            {
                while (!Volatile.Read(ref stop)) { sink = new byte[64]; made++; }
                GC.KeepAlive(sink);
            }) { IsBackground = true };
            other.Start();
            try
            {
                long raw = 0, answered = 0;
                const int windows = 50;
                // The first call is no measurement (lane B543). In an editor where nothing has warmed this path (the
                // test run on its own), the test's own first calls allocate on this thread inside its first window,
                // and the judge is right to count them: run alone, the test failed on them, while the class's earlier
                // tests warm the path when the class runs whole. So call 0's answer is not counted; its window still
                // shows the editor's counter reading the other thread's allocations.
                for (int i = 0; i <= windows; i++)
                {
                    int call = i;
                    long answer = Allocations.LeastBytes(() =>
                    {
                        long before = FFXU.Runtime.Allocation.AllocCounter.TotalBytes();
                        long target = Volatile.Read(ref made) + 500;
                        while (Volatile.Read(ref made) < target) { }
                        long bytes = FFXU.Runtime.Allocation.AllocCounter.Since(before);
                        if (call == 0) raw = bytes;
                        return bytes;
                    });
                    if (call > 0) answered += answer;
                }
                Assert.That(raw, Is.GreaterThan(0), "the editor's counter does read the other thread's allocations inside a window");
                Assert.That(answered, Is.EqualTo(0), windows + " windows beside a thread that allocates all the while");
            }
            finally { Volatile.Write(ref stop, true); other.Join(); }
            Assert.That(made, Is.GreaterThan(1000));
        }

        [Test]
        public void AMeasurementHoldsTheCollectorOff()
        {
            // lane B543: the cause of the stray count. A thread that allocates non-stop brings a collection within
            // seconds when the collector is left alone, and none in as long again while a measurement holds it.
            Assert.That(Allocations.CollectorUsable, Is.True, "the Linux editor's collector is Boehm, whose switches this uses");
            bool stop = false;
            object sink = null;
            var other = new Thread(() =>
            {
                while (!Volatile.Read(ref stop)) { sink = new byte[64]; }
                GC.KeepAlive(sink);
            }) { IsBackground = true };
            other.Start();
            try
            {
                var watch = Stopwatch.StartNew();
                ulong first = Allocations.Collections;
                while (Allocations.Collections == first && watch.Elapsed.TotalSeconds < 3) { }
                double alone = watch.Elapsed.TotalSeconds;
                Assert.That(Allocations.Collections, Is.GreaterThan(first), "left alone, the collector ran within 3 s");
                double held = Math.Min(alone, 0.3);
                first = Allocations.Collections;
                watch.Restart();
                using (Allocations.CollectorHeld())
                    while (watch.Elapsed.TotalSeconds < held) { }
                Assert.That(Allocations.Collections, Is.EqualTo(first), held.ToString("0.00") + " s held, as long as the collection took to come");
            }
            finally { Volatile.Write(ref stop, true); other.Join(); }
        }

        [Test]
        public void AnotherThreadsAllocationsAreNotTheBodys()
        {
            bool stop = false;
            long made = 0;
            var other = new Thread(() =>
            {
                object o = null;
                while (!Volatile.Read(ref stop)) { o = new byte[256]; made++; if ((made & 1023) == 0) Thread.Yield(); }
                GC.KeepAlive(o);
            }) { IsBackground = true };
            other.Start();
            try
            {
                // let it get going, then measure a body that allocates nothing, many times
                while (Volatile.Read(ref made) < 1000) Thread.Yield();
                int seen = 0;
                Action nothing = () => { };
                for (int i = 0; i < 500; i++) seen += Allocations.Least(nothing);
                Assert.That(seen, Is.EqualTo(0), "500 answers beside a thread that allocates all the while");
            }
            finally { Volatile.Write(ref stop, true); other.Join(); }
            Assert.That(made, Is.GreaterThan(1000));
        }

        [Test]
        public void ALazyPathFirstUsedInsideTheWindowIsNotHiddenByTheNextWindow()
        {
            // The body allocates once, the first time it runs: a lazy path the warm-up did not cover. One window fails
            // a test for it, so the next windows being clean must not turn that into 0.
            byte[] sink = null;
            int runs = 0;
            long bytes = Allocations.LeastBytes(() =>
            {
                long before = FFXU.Runtime.Allocation.AllocCounter.TotalBytes();
                if (runs++ == 0) sink = new byte[80];
                return FFXU.Runtime.Allocation.AllocCounter.Since(before);
            });
            GC.KeepAlive(sink);
            Assert.That(bytes, Is.GreaterThan(0), "an allocation in the first window only is this thread's");
        }

        [Test]
        public void WhatAWindowNeedsBeforeItOpensIsNotTheBodysOwn()
        {
            // Review (lane B562). EffectAllocTests made its object inside the measured lambda, before reading the counter.
            // The gate covers the whole lambda, so that was this thread's allocation in every window, and beside four
            // allocating threads the judge answered their bytes. In LeastBytes(setup, measure) the setup is outside the
            // gate; a byte allocated inside the window is still seen.
            using (AllocLoad load = AllocLoad.Start(4))
            {
                object sink = null;
                long target = 0, spins = 0;
                Action prepare = () => { sink = new object(); target = load.Made + 200; };
                // The rule reads `new` and member calls before the counter, so this proof (a bare local call) is not
                // flagged: it is the shape that failed, kept to show why the setup argument exists.
                long inside = Allocations.LeastBytes(() =>
                {
                    prepare(); // this thread's work, before the window opens
                    long before = FFXU.Runtime.Allocation.AllocCounter.TotalBytes();
                    while (load.Made < target && ++spins < 400000000) { }
                    return FFXU.Runtime.Allocation.AllocCounter.Since(before);
                });
                long outside = Allocations.LeastBytes(prepare, () =>
                {
                    long before = FFXU.Runtime.Allocation.AllocCounter.TotalBytes();
                    while (load.Made < target && ++spins < 400000000) { }
                    return FFXU.Runtime.Allocation.AllocCounter.Since(before);
                });
                long planted = Allocations.LeastBytes(prepare, () =>
                {
                    long before = FFXU.Runtime.Allocation.AllocCounter.TotalBytes();
                    sink = new byte[1];
                    return FFXU.Runtime.Allocation.AllocCounter.Since(before);
                });
                GC.KeepAlive(sink);
                TestContext.WriteLine("alloc-load setup: made inside the lambda, before the window opens, " + inside
                    + " B answered; in the setup argument, " + outside + " B; a byte inside the window, " + planted + " B");
                Assert.That(inside, Is.GreaterThan(0), "work before the window opens, inside the lambda, is this thread's in the gate's eyes");
                Assert.That(outside, Is.EqualTo(0), "the same work in the setup argument is not the window's");
                Assert.That(planted, Is.GreaterThan(0), "a byte inside the window is still this thread's");
            }
        }

        [Test]
        public void ABurstLargerThanTheRecordersBufferIsStillThisThreads()
        {
            // Review (lane B562): the private recorder holds 256 samples, and its count turns over past that (300
            // allocations read as 44). A window with more than the buffer holds must not read as nothing of this thread's.
            var sink = new byte[1000][];
            long bytes = Allocations.LeastBytes(() =>
            {
                long before = FFXU.Runtime.Allocation.AllocCounter.TotalBytes();
                for (int i = 0; i < sink.Length; i++) sink[i] = new byte[8];
                return FFXU.Runtime.Allocation.AllocCounter.Since(before);
            });
            GC.KeepAlive(sink);
            Assert.That(bytes, Is.GreaterThan(0), "1000 allocations in a window are this thread's, past the recorder's 256 samples");
        }

        [Test]
        public void AnAllocationInTwoWindowsOfThreeIsNotAnsweredByTheCleanOne()
        {
            byte[] sink = null;
            int runs = 0;
            long bytes = Allocations.LeastBytes(() =>
            {
                long before = FFXU.Runtime.Allocation.AllocCounter.TotalBytes();
                if (runs++ != 1) sink = new byte[80]; // the first and the third window, not the second
                return FFXU.Runtime.Allocation.AllocCounter.Since(before);
            });
            GC.KeepAlive(sink);
            Assert.That(bytes, Is.GreaterThan(0), "a clean window between two that allocated is not the answer");
        }

        private static long JudgeOf(params (long bytes, int mine)[] windows)
        {
            int i = 0;
            return Allocations.Judge(() => From(windows[Math.Min(i++, windows.Length - 1)]), 3);
        }

        private static long JudgeOf(params (long bytes, int mine, bool collected)[] windows)
        {
            int i = 0;
            return Allocations.Judge(() => From(windows[Math.Min(i++, windows.Length - 1)]), 3);
        }

        private static Allocations.Window From((long bytes, int mine) window) => new Allocations.Window(window.bytes, window.mine, false);

        private static Allocations.Window From((long bytes, int mine, bool collected) window) =>
            new Allocations.Window(window.bytes, window.mine, window.collected);

        [Test]
        public void TheRuleOnPaper()
        {
            // bytes of the whole process, the sampler's blocks on this thread, and whether a collection ran in the window
            Assert.That(JudgeOf((0, 0)), Is.EqualTo(0), "a clean window");
            Assert.That(JudgeOf((1344, 0), (218624, 0), (60032, 0)), Is.EqualTo(0),
                "another thread's bytes in every window");
            Assert.That(JudgeOf((1344, 0), (0, 0)), Is.EqualTo(0), "another thread's, then a clean one");
            Assert.That(JudgeOf((1440, 15)), Is.EqualTo(1440), "this thread allocated: once is enough");
            Assert.That(JudgeOf((1440, 15), (0, 0)), Is.EqualTo(1440),
                "once, then a clean window: a lazy path first used inside the window");
            Assert.That(JudgeOf((65584, 1), (65584, 1)), Is.EqualTo(65584), "twice in a row: the least, as before");
            Assert.That(JudgeOf((60000, 1), (218624, 0)), Is.EqualTo(0),
                "a stray count: one count, and the next window shows another thread's bytes and none of this thread's");
            Assert.That(JudgeOf((218624, 0), (218624, 1), (218624, 0)), Is.EqualTo(0),
                "a stray count after a noisy window");
            Assert.That(JudgeOf((218624, 1), (0, 0)), Is.EqualTo(218624),
                "a single count followed by a clean window stands");
            Assert.That(JudgeOf((1440, 15), (218624, 0)), Is.EqualTo(1440), "fifteen counts are not a stray");
            Assert.That(JudgeOf((1344, 0), (1344, 0), (4096, 5)), Is.EqualTo(4096),
                "this thread allocated in the last window");
            Assert.That(JudgeOf((1344, 0), (1344, 0), (4096, 5), (0, 0)), Is.EqualTo(4096),
                "in the last window, then a clean one");
            Assert.That(JudgeOf((1344, 0), (1344, 0), (218624, 1), (218624, 0)), Is.EqualTo(0),
                "a stray count in the last window, judged by one more");
            Assert.That(JudgeOf((-1, 0)), Is.EqualTo(-1), "not measurable");

            // a collection ran in the window (lane B543): the count in it may be the collector's
            Assert.That(JudgeOf((218624, 1, true), (218624, 0, false)), Is.EqualTo(0),
                "a count in a window a collection ran in is no measurement: the next window is another thread's");
            Assert.That(JudgeOf((218624, 0, true), (0, 0, false)), Is.EqualTo(0), "nothing on this thread either way");
            Assert.That(JudgeOf((1344, 0, false), (1344, 0, false), (4096, 5, true), (0, 0, false)), Is.EqualTo(0),
                "the last ordinary window's allocation, when a collection ran in it too, is asked again: a clean window answers");
            Assert.That(JudgeOf((60000, 1, true), (60000, 1, true), (60000, 1, true), (60000, 1, true)), Is.EqualTo(60000),
                "a collection in every window: after three, the windows are judged like any other, and counts that come every time stand");
            Assert.That(JudgeOf((60000, 1, true), (60000, 1, true), (60000, 1, true), (60000, 0, false)), Is.EqualTo(0),
                "after three unjudged, one with nothing of this thread's is another thread's");
        }
    }

    /// <summary>
    /// Lane B367 review: a window of an EditMode test that must allocate nothing reads the counter through
    /// <see cref="Allocations.LeastBytes"/>. Read raw, the window is the whole editor's: a finalizer burst (1.3 KB or
    /// more, each time a collection ends) fails it now and then. Every raw read that is allowed is listed here, with why.
    /// <para>
    /// Lane B562 review adds two rules. A window's lambda opens its byte window first: whatever it does before it reads
    /// the counter is this thread's allocation in the gate's eyes, and another thread's bytes inside the window are then
    /// answered as its own; the work a window needs first goes in <c>LeastBytes(setup, measure)</c>. And
    /// <c>LeastBytesShared</c>, the shared-recorder gate those bytes came through, stays a comparison in Allocations.cs.
    /// And nothing in a window asserts: an assert that passes allocates (432 B for <c>Assert.That</c>), which is this
    /// thread's in the gate's eyes, so another thread's bytes in the window are answered as its own. Checks are made
    /// after the window.
    /// </para>
    /// </summary>
    public sealed class AllocationWindowsRuleTests
    {
        // file name -> raw reads allowed outside a LeastBytes window, and why
        private static readonly Dictionary<string, (int reads, string why)> Allowed =
            new Dictionary<string, (int, string)>
            {
                ["AllocCounterTests.cs"] = (3, "the counter's own tests: forced sources and a planted allocation"),
                ["BlitzTests.cs"] = (2, "an availability probe and a planted allocation"),
                ["BattlePopLingerTests.cs"] = (1, "a planted allocation beside a zero-allocation check"),
                ["WarpWaitTests.cs"] = (3, "two availability probes and one planted allocation"),
                ["AutoInputRunTests.cs"] = (1, "an availability probe before the windows"),
                ["CharacterPoseTests.cs"] = (1, "an availability probe before the windows"),
                ["IntroSkipHintTests.cs"] = (1, "an availability probe before the windows"),
                ["SubtitleScaleTests.cs"] = (1, "an availability probe before the windows"),
                ["StatusTintTests.cs"] = (1, "an availability probe before the windows"),
            };

        [Test]
        public void EveryZeroAllocationWindowGoesThroughLeastBytes()
        {
            string root = Path.Combine(Application.dataPath, "FFXU", "Tests", "EditMode");
            string needle = "AllocCounter." + "TotalBytes()";
            // what a lambda must not do before it reads the counter: make an object, or call a member
            var workFirst = new Regex(@"\bnew\b|[\w\]\)]\s*\.\s*\w+\s*\(");
            var raw = new SortedDictionary<string, List<int>>();
            var late = new SortedDictionary<string, List<int>>();
            var asserting = new SortedDictionary<string, List<int>>();
            // an assert that passes allocates: 432 B for Assert.That. Assert.Fail only ever throws, which fails the test itself.
            var assertInside = new Regex(@"\bAssert\s*\.\s*(?!Fail\b)\w+");
            var shared = new List<string>();
            int files = 0, windows = 0, reads = 0;
            foreach (string file in Directory.GetFiles(root, "*.cs"))
            {
                files++;
                string code = Strip(File.ReadAllText(file));
                string name = Path.GetFileName(file);
                HashSet<int> opens = WindowOpens(code);
                windows += opens.Count;
                if (code.Contains("LeastBytesShared(") && name != "Allocations.cs") shared.Add(name);
                // blocks on the way to the current position, innermost last; true for a window's lambda.
                var blocks = new List<bool>();
                int inside = 0;
                for (int i = 0; i < code.Length; i++)
                {
                    char c = code[i];
                    if (c == '{')
                    {
                        bool window = opens.Contains(i);
                        blocks.Add(window);
                        if (window) inside++;
                    }
                    else if (c == '}' && blocks.Count > 0)
                    {
                        if (blocks[blocks.Count - 1]) inside--;
                        blocks.RemoveAt(blocks.Count - 1);
                    }
                    else if (c == 'A' && inside == 0 && string.CompareOrdinal(code, i, needle, 0, needle.Length) == 0)
                    {
                        reads++;
                        string rawName = name;
                        if (!raw.TryGetValue(rawName, out List<int> lines)) raw[rawName] = lines = new List<int>();
                        int line = 1;
                        for (int k = 0; k < i; k++) if (code[k] == '\n') line++;
                        lines.Add(line);
                    }
                }
                foreach (int open in opens)
                {
                    int read = code.IndexOf(needle, open + 1, StringComparison.Ordinal);
                    int close = CloseOf(code, open);
                    // a lambda that does not read the counter itself is left alone: there is no byte window to open first
                    if (read < 0 || close < 0 || read > close) continue;
                    string head = code.Substring(open + 1, read - open - 1);
                    Match work = workFirst.Match(head);
                    if (work.Success)
                    {
                        if (!late.TryGetValue(name, out List<int> lateLines)) late[name] = lateLines = new List<int>();
                        int at = open + 1 + work.Index, line = 1;
                        for (int k = 0; k < at; k++) if (code[k] == '\n') line++;
                        lateLines.Add(line);
                    }
                    Match assert = assertInside.Match(code, open + 1, close - open - 1);
                    if (assert.Success)
                    {
                        if (!asserting.TryGetValue(name, out List<int> assertLines)) asserting[name] = assertLines = new List<int>();
                        int at = assert.Index, line = 1;
                        for (int k = 0; k < at; k++) if (code[k] == '\n') line++;
                        assertLines.Add(line);
                    }
                }
            }

            Assert.That(files, Is.GreaterThan(150), "the EditMode test sources were read");
            Assert.That(windows, Is.GreaterThan(30), "the LeastBytes windows were recognised");
            var problems = new List<string>();
            foreach (var pair in raw)
            {
                if (Allowed.TryGetValue(pair.Key, out var allowed) && allowed.reads == pair.Value.Count) continue;
                string why = Allowed.TryGetValue(pair.Key, out var a) ? a.why : "none";
                problems.Add(pair.Key + " reads the process-wide counter raw at line" + (pair.Value.Count == 1 ? " " : "s ")
                    + string.Join(", ", pair.Value) + " (allowed: " + why + ")");
            }
            foreach (var pair in Allowed)
                if (!raw.TryGetValue(pair.Key, out var lines) || lines.Count != pair.Value.reads)
                    problems.Add(pair.Key + ": the allow-list says " + pair.Value.reads + " raw read(s), found "
                        + (lines == null ? 0 : lines.Count) + "; update it");
            foreach (var pair in late)
                problems.Add(pair.Key + " does work before a LeastBytes window reads the counter at line"
                    + (pair.Value.Count == 1 ? " " : "s ") + string.Join(", ", pair.Value)
                    + ": that is this thread's allocation in the gate's eyes, and another thread's bytes in the window are"
                    + " then answered as its own. The lambda's first statement reads the counter; what it needs first goes in"
                    + " LeastBytes(setup, measure)'s first argument");
            foreach (var pair in asserting)
                problems.Add(pair.Key + " asserts inside a LeastBytes window at line" + (pair.Value.Count == 1 ? " " : "s ")
                    + string.Join(", ", pair.Value) + ": an assert that passes allocates (432 B), which is this thread's in the gate's"
                    + " eyes, and another thread's bytes in the window are then answered as its own. Check after the window;"
                    + " Assert.Fail is the one allowed, it only throws");
            foreach (string name in shared)
                problems.Add(name + " uses LeastBytesShared, the shared-recorder gate another thread's allocation came"
                    + " through as this thread's (release 244 and 258): it is a comparison in Allocations.cs, windows go"
                    + " through LeastBytes");
            Assert.That(problems, Is.Empty,
                "a window that must allocate nothing goes through Allocations.LeastBytes, opens its byte window first and asserts"
                + " nothing inside it\n"
                + string.Join("\n", problems));
        }

        /// <summary>
        /// The braces that open a window's lambda: the last lambda at the top level of a <c>LeastBytes(</c> or
        /// <c>LeastBytesShared(</c> call's parentheses. With <c>LeastBytes(setup, measure)</c> the first lambda is the
        /// setup and runs outside the gate, so it is not a window.
        /// </summary>
        private static HashSet<int> WindowOpens(string code)
        {
            var opens = new HashSet<int>();
            foreach (string token in new[] { "LeastBytes(", "LeastBytesShared(" })
            {
                int at = 0;
                while ((at = code.IndexOf(token, at, StringComparison.Ordinal)) >= 0)
                {
                    at += token.Length;
                    int i = at, depth = 1, commas = 0, last = -1;
                    while (i < code.Length && depth > 0)
                    {
                        char c = code[i];
                        if (c == '(' || c == '[') depth++;
                        else if (c == ')' || c == ']') depth--;
                        else if (c == ',' && depth == 1) commas++;
                        else if (c == '=' && depth == 1 && i + 1 < code.Length && code[i + 1] == '>')
                        {
                            int brace = i + 2;
                            while (brace < code.Length && char.IsWhiteSpace(code[brace])) brace++;
                            if (brace < code.Length && code[brace] == '{')
                            {
                                last = brace;
                                int close = CloseOf(code, brace);
                                if (close < 0) break;
                                i = close; // the loop's step moves past the lambda, so lambdas nested in it are not this call's
                            }
                        }
                        i++;
                    }
                    if (last >= 0) opens.Add(last);
                }
            }
            return opens;
        }

        /// <summary>The brace that closes the block the brace at <paramref name="open"/> opens; -1 when the text is cut.</summary>
        private static int CloseOf(string code, int open)
        {
            int depth = 0;
            for (int i = open; i < code.Length; i++)
            {
                if (code[i] == '{') depth++;
                else if (code[i] == '}' && --depth == 0) return i;
            }
            return -1;
        }

        /// <summary>Comments and the contents of strings and characters blanked; line breaks kept.</summary>
        private static string Strip(string source)
        {
            var text = new StringBuilder(source.Length);
            int i = 0;
            while (i < source.Length)
            {
                char c = source[i];
                char d = i + 1 < source.Length ? source[i + 1] : '\0';
                if (c == '/' && d == '/')
                {
                    while (i < source.Length && source[i] != '\n') { text.Append(' '); i++; }
                }
                else if (c == '/' && d == '*')
                {
                    int end = source.IndexOf("*/", i + 2);
                    end = end < 0 ? source.Length : end + 2;
                    for (; i < end; i++) text.Append(source[i] == '\n' ? '\n' : ' ');
                }
                else if (c == '"')
                {
                    // the two characters before the quote say what kind of string opens here: @"..." or $"...
                    string kind = source.Substring(Math.Max(0, i - 2), Math.Min(2, i));
                    bool verbatim = kind.IndexOf('@') >= 0;
                    bool interpolated = kind.IndexOf('$') >= 0;
                    int depth = 0; // holes of an interpolated string, where a quote may appear
                    text.Append(c);
                    for (i++; i < source.Length; i++)
                    {
                        char e = source[i];
                        if (verbatim)
                        {
                            if (e == '"' && i + 1 < source.Length && source[i + 1] == '"') { text.Append("  "); i++; continue; }
                            if (e == '"') { text.Append('"'); i++; break; }
                        }
                        else
                        {
                            if (e == '\\' && i + 1 < source.Length) { text.Append("  "); i++; continue; }
                            bool doubled = i + 1 < source.Length && source[i + 1] == e; // {{ and }} outside a hole
                            bool escaped = interpolated && depth == 0 && doubled && (e == '{' || e == '}');
                            if (escaped) { text.Append("  "); i++; continue; }
                            if (interpolated && e == '{') depth++;
                            if (interpolated && e == '}' && depth > 0) depth--;
                            if (e == '"' && depth == 0) { text.Append('"'); i++; break; }
                        }
                        text.Append(e == '\n' ? '\n' : ' ');
                    }
                    continue;
                }
                else if (c == '\'')
                {
                    text.Append(c);
                    for (i++; i < source.Length; i++)
                    {
                        char e = source[i];
                        text.Append(e == '\n' ? '\n' : (e == '\'' ? '\'' : ' '));
                        if (e == '\\' && i + 1 < source.Length) { i++; text.Append(' '); continue; }
                        i++;
                        break;
                    }
                    continue;
                }
                else { text.Append(c); i++; }
            }
            return text.ToString();
        }
    }
}
