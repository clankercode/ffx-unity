// FFXU (review B315): a wall-clock cost in a test beside the machine's own speed at the same moment.
using System;
using System.Diagnostics;

namespace FFXU.Tests.EditMode
{
    /// <summary>
    /// A wall-clock cost in a test, beside the machine's speed at the same moment. The box is shared: another job's
    /// load can slow a thread several times over for as long as a test runs (lane B315's loaded EditMode run took the
    /// 40-surface cloth frame from 0.45 to 6.9 ms and a cut settle from 10.9 to 59.7 ms, against limits of 5 and
    /// 25 ms), so a fixed limit in ms measured the machine as much as the code. <see cref="Least"/> runs the work in
    /// blocks, measures a fixed float loop (<see cref="MachineMs"/>) beside each, and keeps the block that cost
    /// least against the machine: a stall that hits one block is dropped, and a load that slows everything slows the
    /// loop with the work. A test holds the ratio (the work's ms over the loop's) to a few times what an idle box
    /// gives: a slowdown of the code raises it as it is, a slowdown of the box does not.
    /// <para>What it does not cancel: work on more threads than the loop (a job over worker threads) is slowed by a
    /// starved box more than the loop, its threads waiting for one another's time slices. Measured with the editor on
    /// two cores shared with four busy loops: the loop 2.1x slower, a cloth cut settle 4.5x (its ratio 2.1x), a
    /// cloth frame 4.7x (its ratio 1.5x). Limits leave that room.</para>
    /// <para>Nor a thread that is kept off its processor for part of a block: the loop is a few ms and can fall whole into
    /// the thread's time slice while the longer work beside it cannot (release 294: a cloth frame at 0.51 against 0.50).
    /// Work that can run on the calling thread alone is timed with <see cref="LeastCpu"/>, which counts only the time the
    /// thread ran.</para>
    /// </summary>
    internal static class LoadFreeTiming
    {
        // the loop: 20 passes over 65536 numbers, about 3.7 ms on the dev box
        private const int ProbeCount = 1 << 16, ProbeRounds = 20;
        private static readonly float[] ProbeValues = MakeProbeValues();
        private static double _sink;

        /// <summary>A block's cost: its wall-clock ms, the machine loop's ms beside it, and their ratio.</summary>
        internal readonly struct Block
        {
            internal readonly double WorkMs;
            internal readonly double MachineMs;
            internal Block(double workMs, double machineMs) { WorkMs = workMs; MachineMs = machineMs; }
            /// <summary>The work's ms for each ms of the machine loop: what an idle box gives is the work's cost there.</summary>
            internal double Ratio => WorkMs / MachineMs;
        }

        /// <summary>
        /// As above, with each block made ready by <paramref name="prepare"/> just before it is timed. Work that
        /// cannot be run twice as it is (a turn changes the host it ran on) gets a fresh host a block there: the
        /// setup is outside the timed part and before the machine's reading of the block. The first use of a path is
        /// still warmed by a block of its own: that one costs most, and is not kept.
        /// </summary>
        internal static Block Least(Action prepare, Action work, int blocks = 5) =>
            Least(prepare, work, blocks, MachineMs);

        /// <summary>
        /// Runs <paramref name="work"/> <paramref name="blocks"/> times and returns the block with the least ratio.
        /// Warm the work up first (the first Burst compile, the first use of a path); the loop warms itself.
        /// </summary>
        internal static Block Least(Action work, int blocks = 5) => Least(null, work, blocks, MachineMs);

        /// <summary>
        /// As above, with the machine's reading given by <paramref name="machineNow"/> (<see cref="MachineMs"/> in a
        /// check's stead). A block's machine time is the faster of the loop just before the work and just after it:
        /// a stall in one reading of the loop alone then cannot make the work look cheap, while a stall in the work
        /// alone loses its block to a plainer one.
        /// </summary>
        internal static Block Least(Action work, int blocks, Func<double> machineNow) =>
            Least(null, work, blocks, machineNow);

        /// <summary>
        /// Both of the above at once, for a check: each block is made ready by <paramref name="prepare"/> (null for
        /// none), timed beside the machine's reading from <paramref name="machineNow"/>.
        /// </summary>
        internal static Block Least(Action prepare, Action work, int blocks, Func<double> machineNow) =>
            Least(prepare, work, blocks, machineNow, WallMs);

        /// <summary>
        /// As <see cref="Least(Action, int)"/>, with the work and the loop both in this thread's own CPU time: the time
        /// another job had the processor is in neither. All of the work has to run on the calling thread (a job through its
        /// <c>Run</c>, not scheduled): what other threads do for it is not counted. Main thread only; where the platform has
        /// no such clock (not Linux) it is the wall clock.
        /// </summary>
        internal static Block LeastCpu(Action work, int blocks = 5) =>
            Least(null, work, blocks, () => LoopMs(CpuMs), CpuMs);

        private static double WallMs() => Stopwatch.GetTimestamp() * 1000.0 / Stopwatch.Frequency;

        private static double CpuMs()
        {
            long ns = FFXU.Runtime.BoxHold.Take().ThreadNs;
            return ns > 0 ? ns / 1e6 : WallMs();
        }

        private static Block Least(Action prepare, Action work, int blocks, Func<double> machineNow, Func<double> clock)
        {
            machineNow();
            Block least = new Block(double.MaxValue, 1);
            for (int b = 0; b < blocks; b++)
            {
                prepare?.Invoke();
                double before = machineNow();
                double from = clock();
                work();
                double ms = clock() - from;
                double machine = Math.Min(before, machineNow());
                if (ms / machine < least.Ratio) least = new Block(ms, machine);
            }
            return least;
        }

        /// <summary>The machine's speed now: the ms of the fixed float loop on this thread.</summary>
        internal static double MachineMs() => LoopMs(WallMs);

        private static double LoopMs(Func<double> clock)
        {
            var values = ProbeValues;
            double sum = 0;
            double from = clock();
            for (int r = 0; r < ProbeRounds; r++)
                for (int i = 0; i < values.Length; i++)
                {
                    double v = values[i];
                    sum += v * v + Math.Sqrt(v + r);
                }
            _sink += sum;
            return clock() - from;
        }

        private static float[] MakeProbeValues()
        {
            var values = new float[ProbeCount];
            uint x = 0x9E3779B9u;
            for (int i = 0; i < values.Length; i++)
            {
                x ^= x << 13; x ^= x >> 17; x ^= x << 5;
                values[i] = (x & 0xFFFF) * (1f / 65536f) + (i & 7);
            }
            return values;
        }
    }
}
