#nullable enable
namespace FFXU.Runtime.Allocation
{
    /// <summary>
    /// Lane B215: how long the garbage collector stops the process. A stop suspends every thread, so a thread that
    /// only spins sees the stop as a stall of its own loop; a stall counts as a collection when GC.CollectionCount
    /// went up over it, and apart when it did not (a busy box). Dev builds only, and only while a foliage set-up runs
    /// (<c>--foliage-gc-watch</c>): the spinner takes a core.
    /// The rules are <see cref="Step"/>'s, apart from the thread (lane B327): the spinner measures one turn of its
    /// loop and hands the two numbers to it.
    /// </summary>
    internal static class GcPauseWatch
    {
        /// <summary>What one turn was: too short to count, a stall without a collection, or a collection.</summary>
        internal enum Verdict { Ignored, OtherStall, Pause }

        /// <summary>
        /// The spinner's memory: the collection count it saw last, and its counters since <see cref="Start"/> (time
        /// in ticks). One writer at a time (the spinner, or a test with no spinner).
        /// </summary>
        internal struct State
        {
            /// <summary>GC.CollectionCount(0) at the last long stall that counted a collection.</summary>
            public int Collections;
            public long Pauses, PauseTicks, LongestTicks, OtherStalls;
        }

        private static System.Threading.Thread? _thread;
        private static volatile bool _running;
        private static long _pauses, _pauseTicks, _longestTicks, _otherStalls;
        private static State _state;
        private static readonly System.Threading.ManualResetEventSlim _ready =
            new System.Threading.ManualResetEventSlim();

        /// <summary>Tests only: the spinner sleeps this long before its first count (a busy box, made sure).</summary>
        internal static int FirstCountDelayMsForTests;

        /// <summary>
        /// Tests only: with it set, <see cref="Start"/> resets the counters and starts no spinner (and doesn't wait),
        /// so a test can count turns itself (<see cref="Count"/>) with no thread to wait for.
        /// </summary>
        internal static bool NoSpinnerForTests;

        /// <summary>How long <see cref="Start"/> waits for the spinner's first count before it gives up.</summary>
        internal const int ReadyWaitMs = 2000;

        /// <summary>0.2 ms: a stop shorter than that is not worth a line.</summary>
        internal static readonly long MinStallTicks = System.Diagnostics.Stopwatch.Frequency / 5000;

        /// <summary>
        /// Starts the spinner (nothing while it runs); the counts start again. Returns once the spinner has taken its
        /// first collection count (at most <see cref="ReadyWaitMs"/>), so a collection right after Start is seen: a
        /// Lowest-priority thread on a busy box may not run for a while, and a first count taken after the collection
        /// would miss it (release 141's flake).
        /// </summary>
        public static void Start()
        {
            if (_running) return;
            // a stopped spinner may still be turning: one spinner at a time, or two would count a stop twice
            System.Threading.Thread? old = _thread;
            if (old != null && old.IsAlive) old.Join();
            _state = default;
            _pauses = _pauseTicks = _longestTicks = _otherStalls = 0;
            _ready.Reset();
            _running = true;
            if (NoSpinnerForTests) return;
            _thread = new System.Threading.Thread(Loop)
            {
                IsBackground = true,
                Name = "FFXU gc pause watch",
                Priority = System.Threading.ThreadPriority.Lowest,
            };
            _thread.Start();
            _ready.Wait(ReadyWaitMs);
        }

        /// <summary>Ends the spinner (it may turn a few more times).</summary>
        public static void Stop() => _running = false;

        /// <summary>Since <see cref="Start"/>: the collections seen, their ms together, the longest, and the other stalls.</summary>
        public static (int Pauses, double TotalMs, double LongestMs, int OtherStalls) Read()
        {
            long frequency = System.Diagnostics.Stopwatch.Frequency;
            return ((int)System.Threading.Interlocked.Read(ref _pauses),
                System.Threading.Interlocked.Read(ref _pauseTicks) * 1000.0 / frequency,
                System.Threading.Interlocked.Read(ref _longestTicks) * 1000.0 / frequency,
                (int)System.Threading.Interlocked.Read(ref _otherStalls));
        }

        /// <summary>
        /// One turn of the spinner, with everything it needs given: <paramref name="stallTicks"/> is how long its own
        /// loop took, <paramref name="collectionCountNow"/> the collection count at the end of it. No thread, clock
        /// or collector is touched, so a test can hand it made-up numbers.
        /// </summary>
        /// <remarks>
        /// A stall shorter than <see cref="MinStallTicks"/> is ignored, and the count with it: a collection over a
        /// short stall is seen by the next long one. A long stall whose count rose is a collection (counted, its time
        /// kept, the longest kept); one whose count did not is another stall (a busy box), and the count is left as it
        /// was, so a collection that comes later is still seen.
        /// </remarks>
        internal static Verdict Step(long stallTicks, int collectionCountNow, ref State s)
        {
            if (stallTicks < MinStallTicks) return Verdict.Ignored;
            if (collectionCountNow == s.Collections)
            {
                s.OtherStalls++;
                return Verdict.OtherStall;
            }
            s.Collections = collectionCountNow;
            s.Pauses++;
            s.PauseTicks += stallTicks;
            if (stallTicks > s.LongestTicks) s.LongestTicks = stallTicks;
            return Verdict.Pause;
        }

        /// <summary>
        /// The spinner's turn (a test's too, with made-up numbers): <see cref="Step"/> on the spinner's memory, then
        /// the counters <see cref="Read"/> gives brought up to it.
        /// </summary>
        internal static void Count(long stallTicks, int collectionCountNow)
        {
            if (Step(stallTicks, collectionCountNow, ref _state) == Verdict.Ignored) return;
            System.Threading.Interlocked.Exchange(ref _pauses, _state.Pauses);
            System.Threading.Interlocked.Exchange(ref _pauseTicks, _state.PauseTicks);
            System.Threading.Interlocked.Exchange(ref _longestTicks, _state.LongestTicks);
            System.Threading.Interlocked.Exchange(ref _otherStalls, _state.OtherStalls);
        }

        private static void Loop()
        {
            if (FirstCountDelayMsForTests > 0) System.Threading.Thread.Sleep(FirstCountDelayMsForTests);
            // the count before the first turn: a collection before it is not this run's
            _state.Collections = System.GC.CollectionCount(0);
            _ready.Set();
            while (_running)
            {
                long began = System.Diagnostics.Stopwatch.GetTimestamp();
                System.Threading.Thread.SpinWait(64);
                long stall = System.Diagnostics.Stopwatch.GetTimestamp() - began;
                // not worth a count read (Step would drop it too)
                if (stall < MinStallTicks) continue;
                Count(stall, System.GC.CollectionCount(0));
            }
        }
    }
}
