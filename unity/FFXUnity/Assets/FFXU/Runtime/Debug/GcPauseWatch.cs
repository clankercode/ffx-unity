#nullable enable
namespace FFXU.Runtime.Allocation
{
    /// <summary>
    /// Lane B215: how long the garbage collector stops the process. A stop suspends every thread, so a thread that
    /// only spins sees the stop as a stall of its own loop; a stall counts as a collection when GC.CollectionCount
    /// went up over it, and apart when it did not (a busy box). Dev builds only, and only while a foliage set-up runs
    /// (<c>--foliage-gc-watch</c>): the spinner takes a core.
    /// </summary>
    internal static class GcPauseWatch
    {
        private static System.Threading.Thread? _thread;
        private static volatile bool _running;
        private static long _pauses, _pauseTicks, _longestTicks, _otherStalls;

        /// <summary>Starts the spinner (nothing while it runs); the counts start again.</summary>
        public static void Start()
        {
            if (_running) return;
            // a stopped spinner may still be turning: one spinner at a time, or two would count a stop twice
            System.Threading.Thread? old = _thread;
            if (old != null && old.IsAlive) old.Join();
            _pauses = _pauseTicks = _longestTicks = _otherStalls = 0;
            _running = true;
            _thread = new System.Threading.Thread(Loop)
            {
                IsBackground = true,
                Name = "FFXU gc pause watch",
                Priority = System.Threading.ThreadPriority.Lowest,
            };
            _thread.Start();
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

        private static void Loop()
        {
            // 0.2 ms: a stop shorter than that is not worth a line
            long minStall = System.Diagnostics.Stopwatch.Frequency / 5000;
            int collections = System.GC.CollectionCount(0);
            while (_running)
            {
                long began = System.Diagnostics.Stopwatch.GetTimestamp();
                System.Threading.Thread.SpinWait(64);
                long stall = System.Diagnostics.Stopwatch.GetTimestamp() - began;
                if (stall < minStall) continue;
                int now = System.GC.CollectionCount(0);
                if (now == collections)
                {
                    System.Threading.Interlocked.Increment(ref _otherStalls);
                    continue;
                }
                collections = now;
                System.Threading.Interlocked.Increment(ref _pauses);
                System.Threading.Interlocked.Add(ref _pauseTicks, stall);
                long longest = System.Threading.Interlocked.Read(ref _longestTicks);
                while (stall > longest)
                {
                    long seen = System.Threading.Interlocked.CompareExchange(ref _longestTicks, stall, longest);
                    if (seen == longest) break;
                    longest = seen;
                }
            }
        }
    }
}
