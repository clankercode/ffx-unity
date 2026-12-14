// FFXU (lane B315, float-sort-rest): the float sorts that left Mono's Array.Sort / List<float>.Sort() give the same
// values as before and allocate nothing.
using System;
using System.Collections.Generic;
using FFXU.Runtime;
using FFXU.Runtime.Allocation;
using FFXU.Runtime.Effects;
using FFXU.Runtime.Looks.Fire;
using NUnit.Framework;

namespace FFXU.Tests.EditMode
{
    public sealed class FloatSortTests
    {
        /// <summary>What <see cref="FireDetector.MedianInPlace"/> gave before lane B315: a copy sorted by Array.Sort.</summary>
        private static float Before(float[] values, int count)
        {
            if (count <= 0) return 0f; // as MedianInPlace answers for no value
            var sorted = (float[])values.Clone();
            Array.Sort(sorted, 0, count);
            int mid = count >> 1;
            return (count & 1) != 0 ? sorted[mid] : (sorted[mid - 1] + sorted[mid]) * 0.5f;
        }

        // AllocCounter reads Boehm's process-wide total, so a stray background allocation can land in one sample: the
        // least of a few fresh attempts is what the body itself allocates (as EffectAllocTests does).
        private static long LeastAllocatedBytes(Func<long> measureOnce, int attempts = 5)
        {
            Assert.That(AllocCounter.Available, Is.True, "EditMode requires a working AllocCounter source");
            long best = long.MaxValue;
            for (int i = 0; i < attempts && best > 0; i++)
            {
                long bytes = measureOnce();
                Assert.That(bytes, Is.GreaterThanOrEqualTo(0), "AllocCounter.Since must succeed");
                if (bytes < best) best = bytes;
            }
            return best;
        }

        // every count a fire's measure can meet (MaxMeasureTris is 2048), and the odd ones by the powers of two
        private static readonly int[] Counts = { 0, 1, 2, 3, 4, 5, 7, 8, 9, 64, 65, 1023, 2047, 2048 };

        private static float[] Values(int kind, int seed, int length)
        {
            var rng = new Random(seed);
            var values = new float[length];
            for (int i = 0; i < length; i++)
                values[i] = kind switch
                {
                    0 => (float)(rng.NextDouble() * 400 - 200),       // centres and distances of a room
                    1 => rng.Next(5),                                 // repeats: few distinct values
                    2 => -0.5f * rng.Next(3),                         // repeats below zero
                    3 => (float)Math.Round(rng.NextDouble() * 2 - 1, 3) + 0f, // no -0 (that is the next test's case)
                    _ => 7f,                                          // all one value
                };
            return values;
        }

        [Test]
        public void FireDetectorMedianIsWhatArraySortGave()
        {
            for (int kind = 0; kind < 5; kind++)
            foreach (int count in Counts)
            {
                float[] values = Values(kind, 315 + kind, 2048 + 5);
                var buf = (float[])values.Clone();
                float got = FireDetector.MedianInPlace(buf, count);
                string where = $"count {count}, values of kind {kind}";
                Assert.That(BitConverter.SingleToInt32Bits(got), Is.EqualTo(BitConverter.SingleToInt32Bits(Before(values, count))),
                    where + ": the same median, bit for bit");
                for (int i = 1; i < count; i++) Assert.That(buf[i - 1], Is.LessThanOrEqualTo(buf[i]), where + ": left sorted");
                // a count below the array's length: the rest is not the median's to touch
                for (int i = count; i < buf.Length; i++) Assert.That(buf[i], Is.EqualTo(values[i]), where + $" at {i}");
            }
        }

        [Test]
        public void FireDetectorMedianOfSignedZerosIsTheSameNumber()
        {
            // -0 and +0 compare equal, and Mono's own sorts leave them in no fixed order either: with both around the
            // middle of an even count the median is a zero whose sign depends on the sort. The median is the same
            // number, and no caller reads a zero's sign (each uses it in arithmetic, where -0 and +0 are one value).
            var rng = new Random(51);
            for (int round = 0; round < 500; round++)
            {
                int count = 1 + rng.Next(64);
                var values = new float[2048];
                for (int i = 0; i < count; i++) values[i] = rng.Next(4) switch { 0 => -0f, 1 => 0f, 2 => -1f, _ => 1f };
                float got = FireDetector.MedianInPlace((float[])values.Clone(), count);
                Assert.That(got, Is.EqualTo(Before(values, count)), $"round {round}, count {count}");
            }
        }

        // values for the sorts' own checks: negatives, repeats and small decimals, but no -0 (the case above). A
        // decimal is a whole number of hundredths or thousandths: rounding a tiny negative would make -0 (test run 4
        // did, twice)
        private static float AnyValue(Random rng) => rng.Next(10) switch
        {
            0 => 0f,
            1 => 1f,
            2 => -1f,
            3 => rng.Next(-1000, 1001) * 0.001f,
            _ => rng.Next(-20000, 20001) * 0.01f,
        };

        private static readonly int[] Lengths = { 0, 1, 2, 3, 7, 16, 17, 64, 65, 1024, 2048, 4097 };

        private static void SameBits(float[] got, float[] want, string where)
        {
            Assert.That(got.Length, Is.EqualTo(want.Length), where);
            for (int i = 0; i < got.Length; i++)
                Assert.That(BitConverter.SingleToInt32Bits(got[i]), Is.EqualTo(BitConverter.SingleToInt32Bits(want[i])), where + $" at {i}");
        }

        [Test]
        public void FloatSortSortsAnArrayAsArraySortDoes()
        {
            // what every sort moved here relies on: the same floats in the same order, bit for bit, and nothing
            // past the sorted prefix touched
            var rng = new Random(315);
            foreach (int n in Lengths)
            for (int round = 0; round < 12; round++)
            {
                var values = new float[n + 3];
                for (int i = 0; i < values.Length; i++) values[i] = AnyValue(rng);
                var got = (float[])values.Clone();
                var want = (float[])values.Clone();
                FloatSort.Sort(got, n);
                Array.Sort(want, 0, n);
                SameBits(got, want, $"{n} values, round {round}");
            }
        }

        [Test]
        public void FloatSortSortsAListAsListSortDoes()
        {
            var rng = new Random(316);
            foreach (int n in Lengths)
            for (int round = 0; round < 12; round++)
            {
                var got = new List<float>(n);
                var want = new List<float>(n);
                for (int i = 0; i < n; i++) { float v = AnyValue(rng); got.Add(v); want.Add(v); }
                FloatSort.Sort(got);
                want.Sort();
                SameBits(got.ToArray(), want.ToArray(), $"{n} values, round {round}");
            }
        }

        [Test]
        public void FloatSortOfSignedZerosGivesArraySortsNumbers()
        {
            // -0 and +0 in one array: every place holds the same number as Array.Sort's (which of the two zeros sits
            // where is no sort's to say), the order never falls, and every zero keeps its own sign
            var rng = new Random(317);
            foreach (int n in Lengths)
            for (int round = 0; round < 12; round++)
            {
                var values = new float[n + 3];
                for (int i = 0; i < values.Length; i++)
                    values[i] = rng.Next(4) switch { 0 => -0f, 1 => 0f, 2 => (float)Math.Round(-rng.NextDouble() * 0.002, 3), _ => AnyValue(rng) };
                var got = (float[])values.Clone();
                var want = (float[])values.Clone();
                FloatSort.Sort(got, n);
                Array.Sort(want, 0, n);
                string where = $"{n} values, round {round}";
                for (int i = 0; i < n; i++)
                {
                    Assert.That(got[i], Is.EqualTo(want[i]), where + $" at {i}");
                    if (i > 0) Assert.That(got[i - 1], Is.LessThanOrEqualTo(got[i]), where + $" at {i - 1}");
                }
                for (int i = n; i < got.Length; i++)
                    Assert.That(BitConverter.SingleToInt32Bits(got[i]), Is.EqualTo(BitConverter.SingleToInt32Bits(values[i])), where + $" at {i}: past the sorted prefix");
                var bits = new List<int>();
                for (int i = 0; i < n; i++) bits.Add(BitConverter.SingleToInt32Bits(got[i]));
                var were = new List<int>();
                for (int i = 0; i < n; i++) were.Add(BitConverter.SingleToInt32Bits(values[i]));
                bits.Sort(); were.Sort();
                Assert.That(bits, Is.EqualTo(were), where + ": the same floats, signs included");
            }
        }

        // values with what Mono's sorts order and a heapsort's "<" does not: NaN, infinities and both zeros among numbers
        private static float SpecialValue(System.Random rng) => rng.Next(6) switch
        {
            0 => float.NaN,
            1 => float.PositiveInfinity,
            2 => float.NegativeInfinity,
            3 => rng.Next(2) == 0 ? -0f : 0f,
            4 => rng.Next(-3, 4),
            _ => AnyValue(rng),
        };

        [Test]
        public void FloatSortOrdersNaNAsMonoSortsDo()
        {
            // Review B315: Mono's comparer puts a NaN before every number; a heapsort's "<" leaves it anywhere (one NaN
            // of nine came out at a median's place in 236 of 2000 arrays, where Mono's never did). With a NaN in the
            // range FloatSort gives Mono's own order, bit for bit (a signed zero's place included), so every caller
            // reads what it read before. The NaN is put inside the sorted range: outside it the range takes the heap's
            // own path, where a -0 beside a +0 may stand in either order (the test above)
            var rng = new Random(318);
            foreach (int n in Lengths)
            for (int round = 0; round < 12; round++)
            {
                var values = new float[n + 3];
                for (int i = 0; i < values.Length; i++) values[i] = SpecialValue(rng);
                if (n > 0) values[rng.Next(n)] = float.NaN;
                var got = (float[])values.Clone();
                var want = (float[])values.Clone();
                FloatSort.Sort(got, n);
                Array.Sort(want, 0, n);
                SameBits(got, want, $"{n} values with NaN, round {round}");
            }

            foreach (int n in Lengths)
            for (int round = 0; round < 12; round++)
            {
                var got = new List<float>(n);
                var want = new List<float>(n);
                for (int i = 0; i < n; i++) { float v = SpecialValue(rng); got.Add(v); want.Add(v); }
                if (n > 0) { int at = rng.Next(n); got[at] = float.NaN; want[at] = float.NaN; }
                FloatSort.Sort(got);
                want.Sort();
                SameBits(got.ToArray(), want.ToArray(), $"{n} list values with NaN, round {round}");
            }

            // infinities and repeats, no NaN and no -0: the heap's own path, the floats where Array.Sort puts them
            foreach (int n in Lengths)
            for (int round = 0; round < 12; round++)
            {
                var values = new float[n + 3];
                for (int i = 0; i < values.Length; i++)
                    values[i] = rng.Next(5) switch { 0 => float.PositiveInfinity, 1 => float.NegativeInfinity, 2 => 7f, _ => AnyValue(rng) };
                var got = (float[])values.Clone();
                var want = (float[])values.Clone();
                FloatSort.Sort(got, n);
                Array.Sort(want, 0, n);
                SameBits(got, want, $"{n} values with infinities, round {round}");
            }
        }

        [Test]
        public void FireDetectorMedianOfNaNIsWhatArraySortGave()
        {
            // the detector's measure and the fire sizes' rolling median sort samples; with a NaN among them the median
            // is what Array.Sort gave before (a number while fewer than half are NaN), never the NaN by the heap's chance
            var rng = new Random(319);
            for (int round = 0; round < 1000; round++)
            {
                int count = 1 + rng.Next(64);
                var values = new float[2048];
                for (int i = 0; i < count; i++) values[i] = rng.Next(5) == 0 ? float.NaN : AnyValue(rng);
                float got = FireDetector.MedianInPlace((float[])values.Clone(), count);
                Assert.That(BitConverter.SingleToInt32Bits(got), Is.EqualTo(BitConverter.SingleToInt32Bits(Before(values, count))),
                    $"round {round}, count {count}");
            }
        }

        [Test]
        public void FireDetectorMedianAllocatesNothing()
        {
            var source = new float[2048];
            for (int i = 0; i < source.Length; i++) source[i] = ((i * 7919) & 2047) * 0.5f - 500f;
            var buf = new float[2048];
            foreach (int count in Counts) FireDetector.MedianInPlace((float[])source.Clone(), count); // warm

            long allocated = LeastAllocatedBytes(() =>
            {
                long before = AllocCounter.TotalBytes();
                foreach (int count in Counts)
                {
                    Array.Copy(source, 0, buf, 0, count); // unsorted again
                    FireDetector.MedianInPlace(buf, count);
                }
                return AllocCounter.Since(before);
            });

            Assert.That(allocated, Is.EqualTo(0), "FireDetector.MedianInPlace must not allocate (it sorted with a comparer a call)");
        }

        [Test]
        public void FrameStatsPercentilesAreWhatArraySortGave()
        {
            // FrameStats sorted its copy with Array.Sort too: the same percentiles, bit for bit, for a part-filled ring,
            // a full one and one that has begun to drop its oldest samples
            var stats = new FrameStats(240);
            var rng = new Random(9);
            var seconds = new float[600];
            for (int i = 0; i < seconds.Length; i++) seconds[i] = (float)(rng.NextDouble() * 20 + 2) / 1000f;
            foreach (int at in new[] { 1, 2, 3, 100, 239, 240, 241, 400, 600 })
            {
                stats.Clear();
                for (int i = 0; i < at; i++) stats.Add(seconds[i]);
                int n = Math.Min(at, 240);
                var stored = new float[n]; // what FrameStats.Add kept of the last n samples
                for (int i = 0; i < n; i++) stored[i] = seconds[at - n + i] * 1000;
                Array.Sort(stored);
                string where = $"after {at} samples";
                Assert.That(stats.Count, Is.EqualTo(n), where);
                Assert.That(stats.P50, Is.EqualTo(stored[(int)Math.Ceiling(.50 * n) - 1]), where + ": p50");
                Assert.That(stats.P99, Is.EqualTo(stored[(int)Math.Ceiling(.99 * n) - 1]), where + ": p99");
                Assert.That(stats.Max, Is.EqualTo(stored[n - 1]), where + ": max");
            }
        }

        [Test]
        public void FrameStatsPercentilesAllocateNothing()
        {
            // its contract: "no allocations after construction"
            var stats = new FrameStats(240);
            var seconds = new float[240];
            for (int i = 0; i < seconds.Length; i++) seconds[i] = (float)(2 + i * 0.07) / 1000f;
            float sink = 0;
            foreach (int at in new[] { 1, 100, 240 }) { stats.Clear(); for (int i = 0; i < at; i++) stats.Add(seconds[i]); sink += stats.P50 + stats.P99 + stats.Max; }

            long allocated = LeastAllocatedBytes(() =>
            {
                long before = AllocCounter.TotalBytes();
                for (int i = 0; i < 30; i++)
                {
                    stats.Add(seconds[i]); // the ring turns: the sorted copy is out of date again
                    sink += stats.P50 + stats.P99 + stats.Max;
                }
                return AllocCounter.Since(before);
            });
            Assert.That(sink, Is.GreaterThan(0f));
            Assert.That(allocated, Is.EqualTo(0), "FrameStats percentiles must not allocate after construction");
        }
    }
}
