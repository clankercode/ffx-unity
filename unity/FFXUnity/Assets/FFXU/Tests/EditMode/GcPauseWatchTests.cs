// FFXU (lane B327): EditMode tests for GcPauseWatch, the collector's stops seen by a spinning thread.
// The rules are Step's, a pure function of one turn: these give it made-up stalls and counts, with no sleep and no
// wait on a thread (the flake of releases 141, 164, 169 and 173 was a Lowest-priority spinner nobody scheduled). The
// last one runs the real thread, and is skipped, never failed, when the spinner takes no long-stall turn after
// the collect (a busy box); one that takes a turn and sees no collection fails it.
using System.Threading;
using FFXU.Runtime.Allocation;
using NUnit.Framework;

namespace FFXU.Tests.EditMode
{
    public sealed class GcPauseWatchTests
    {
        // A made-up collection count, as if the process had collected that often before the watch looked.
        const int CollectionsBefore = 40;

        static long Ms(int milliseconds) => milliseconds * System.Diagnostics.Stopwatch.Frequency / 1000;

        static GcPauseWatch.State Fresh() => new GcPauseWatch.State { Collections = CollectionsBefore };

        static void AssertNothingCounted(GcPauseWatch.State s, string because)
        {
            Assert.That(s.Pauses, Is.Zero, because);
            Assert.That(s.PauseTicks, Is.Zero, because);
            Assert.That(s.LongestTicks, Is.Zero, because);
            Assert.That(s.OtherStalls, Is.Zero, because);
        }

        // What Read() gives against what the turns should have made (whole milliseconds; the sums are exact to well
        // under a microsecond).
        static void AssertSeen((int Pauses, double TotalMs, double LongestMs, int OtherStalls) seen,
            int pauses, int totalMs, int longestMs, int otherStalls, string step)
        {
            Assert.That(seen.Pauses, Is.EqualTo(pauses), step + ": the collections seen");
            Assert.That(seen.TotalMs, Is.EqualTo(totalMs).Within(0.001), step + ": their ms together");
            Assert.That(seen.LongestMs, Is.EqualTo(longestMs).Within(0.001), step + ": the longest");
            Assert.That(seen.OtherStalls, Is.EqualTo(otherStalls), step + ": the other stalls");
            Assert.That(seen.LongestMs, Is.LessThanOrEqualTo(seen.TotalMs), step + ": the longest is within the total");
        }

        [TearDown]
        public void NothingLeftRunning()
        {
            GcPauseWatch.Stop();
            GcPauseWatch.FirstCountDelayMsForTests = 0;
            GcPauseWatch.NoSpinnerForTests = false;
        }

        [Test]
        public void ACollectionIsSeen()
        {
            var s = Fresh();
            long stall = 3 * GcPauseWatch.MinStallTicks;
            Assert.That(GcPauseWatch.Step(stall, CollectionsBefore + 1, ref s), Is.EqualTo(GcPauseWatch.Verdict.Pause));
            Assert.That(s.Pauses, Is.EqualTo(1));
            Assert.That(s.PauseTicks, Is.EqualTo(stall), "the stall is the collection's time");
            Assert.That(s.LongestTicks, Is.EqualTo(stall));
            Assert.That(s.OtherStalls, Is.Zero);
            Assert.That(s.Collections, Is.EqualTo(CollectionsBefore + 1), "remembered, so it is not counted twice");
            Assert.That(GcPauseWatch.Step(stall, CollectionsBefore + 1, ref s),
                Is.EqualTo(GcPauseWatch.Verdict.OtherStall), "the same count again is not a second collection");
            Assert.That(s.Pauses, Is.EqualTo(1));
        }

        [Test]
        public void AShortStallIsIgnoredAndItsCollectionIsSeenByTheNextLongStall()
        {
            var s = Fresh();
            Assert.That(GcPauseWatch.Step(GcPauseWatch.MinStallTicks - 1, CollectionsBefore + 1, ref s),
                Is.EqualTo(GcPauseWatch.Verdict.Ignored), "a stop shorter than 0.2 ms");
            AssertNothingCounted(s, "a short stall");
            Assert.That(s.Collections, Is.EqualTo(CollectionsBefore), "a short stall doesn't look at the count");
            Assert.That(GcPauseWatch.Step(GcPauseWatch.MinStallTicks, CollectionsBefore + 1, ref s),
                Is.EqualTo(GcPauseWatch.Verdict.Pause), "0.2 ms exactly is long, and sees the collection");
            Assert.That(s.Pauses, Is.EqualTo(1));
            Assert.That(s.PauseTicks, Is.EqualTo(GcPauseWatch.MinStallTicks), "the long stall's time, not the short one's");
            Assert.That(s.LongestTicks, Is.EqualTo(GcPauseWatch.MinStallTicks));
        }

        [Test]
        public void TheFloorIsAFifthOfAMillisecond()
        {
            // The other tests take MinStallTicks as a symbol, so a changed floor would not fail them, nor the smoke
            // test (the editor's collections last hundreds of milliseconds). The player's number, pinned.
            double floorMs = GcPauseWatch.MinStallTicks * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            Assert.That(floorMs, Is.EqualTo(0.2).Within(0.001), "the shortest stall that counts, in ms");
        }

        [Test]
        public void AStallWithoutANewCollectionIsAnotherStall()
        {
            var s = Fresh();
            long stall = 2 * GcPauseWatch.MinStallTicks;
            Assert.That(GcPauseWatch.Step(stall, CollectionsBefore, ref s),
                Is.EqualTo(GcPauseWatch.Verdict.OtherStall), "a busy box");
            Assert.That(s.OtherStalls, Is.EqualTo(1));
            Assert.That(s.Pauses, Is.Zero, "not a collection");
            Assert.That(s.PauseTicks, Is.Zero, "its time is not a collection's");
            Assert.That(s.LongestTicks, Is.Zero);
            Assert.That(s.Collections, Is.EqualTo(CollectionsBefore), "the count is not remembered");
            // so a collection that comes by later is still seen, by the next long stall
            Assert.That(GcPauseWatch.Step(stall, CollectionsBefore + 1, ref s), Is.EqualTo(GcPauseWatch.Verdict.Pause));
            Assert.That(s.Pauses, Is.EqualTo(1));
            Assert.That(s.PauseTicks, Is.EqualTo(stall), "the collection's stall, not the other stall's");
            Assert.That(s.LongestTicks, Is.EqualTo(stall));
            Assert.That(s.OtherStalls, Is.EqualTo(1));
        }

        [Test]
        public void TheLongestStaysWithinTheTotalOverManyTurns()
        {
            // 20 made-up runs of 2,000 turns: short and long stalls, a collection between some of them. What the
            // counters should be is kept here, by the rules as GcPauseWatch states them, not by its code.
            long min = GcPauseWatch.MinStallTicks;
            for (uint seed = 1; seed <= 20; seed++)
            {
                uint x = seed * 747796405u + 2891336453u;
                var s = new GcPauseWatch.State();
                int count = 0, looked = 0, pauses = 0, others = 0;
                long total = 0, longest = 0;
                for (int turn = 0; turn < 2000; turn++)
                {
                    x = x * 1664525u + 1013904223u;
                    long stall = ((x >> 31) & 1) == 0 ? (x >> 8) % min : (x >> 8) % (5 * min);
                    if (((x >> 24) & 7) == 0) count++; // a collection between the turns, now and then
                    var verdict = GcPauseWatch.Step(stall, count, ref s);
                    string where = $"run {seed}, turn {turn}: a stall of {stall} ticks, count {count}";
                    if (stall < min)
                    {
                        if (verdict != GcPauseWatch.Verdict.Ignored) Assert.Fail("a short stall was counted: " + where);
                    }
                    else if (count != looked)
                    {
                        if (verdict != GcPauseWatch.Verdict.Pause) Assert.Fail("a collection was not seen: " + where);
                        looked = count;
                        pauses++;
                        total += stall;
                        if (stall > longest) longest = stall;
                    }
                    else
                    {
                        if (verdict != GcPauseWatch.Verdict.OtherStall) Assert.Fail("a stall without a collection: " + where);
                        others++;
                    }
                    if (s.LongestTicks > s.PauseTicks) Assert.Fail("the longest passes the total: " + where);
                    if (s.PauseTicks != total || s.LongestTicks != longest) Assert.Fail("time kept wrong: " + where);
                }
                Assert.That(s.Pauses, Is.EqualTo(pauses), $"run {seed}: the collections seen");
                Assert.That(s.OtherStalls, Is.EqualTo(others), $"run {seed}: the other stalls");
                Assert.That(s.Collections, Is.EqualTo(looked), $"run {seed}: the count at the last collection");
                Assert.That(pauses, Is.GreaterThan(10), $"run {seed}: enough collections to mean something");
                Assert.That(others, Is.GreaterThan(10), $"run {seed}: enough other stalls to mean something");
            }
        }

        [Test]
        public void ReadGivesWhatWasCountedInMs()
        {
            // No spinner: the turns are the test's, through the watch's own counting, and read back as the player does
            GcPauseWatch.NoSpinnerForTests = true;
            GcPauseWatch.Start();
            AssertSeen(GcPauseWatch.Read(), 0, 0, 0, 0, "before a turn");
            GcPauseWatch.Count(Ms(5), 1); // a collection of 5 ms
            GcPauseWatch.Count(Ms(1), 1); // a stall without one
            GcPauseWatch.Count(GcPauseWatch.MinStallTicks - 1, 2); // too short: a collection over it is not counted yet
            AssertSeen(GcPauseWatch.Read(), 1, 5, 5, 1, "after a short stall");
            GcPauseWatch.Count(Ms(3), 2); // seen by this one, 3 ms: the longest stays the first one's
            AssertSeen(GcPauseWatch.Read(), 2, 8, 5, 1, "after the next long stall");
        }

        [Test]
        public void StartingAgainWhileItRunsKeepsTheCount()
        {
            GcPauseWatch.NoSpinnerForTests = true;
            GcPauseWatch.Start();
            GcPauseWatch.Count(Ms(4), 1);
            GcPauseWatch.Count(Ms(1), 1);
            GcPauseWatch.Count(Ms(2), 2);
            GcPauseWatch.Start(); // nothing while it runs: what it saw is still counted
            AssertSeen(GcPauseWatch.Read(), 2, 6, 4, 1, "after Start while it runs");
        }

        [Test]
        public void StopThenStartCountsAgain()
        {
            GcPauseWatch.NoSpinnerForTests = true;
            GcPauseWatch.Start();
            GcPauseWatch.Count(Ms(4), 1);
            GcPauseWatch.Count(Ms(1), 1);
            GcPauseWatch.Count(Ms(2), 2);
            AssertSeen(GcPauseWatch.Read(), 2, 6, 4, 1, "the first run");
            GcPauseWatch.Stop();
            GcPauseWatch.Start();
            AssertSeen(GcPauseWatch.Read(), 0, 0, 0, 0, "the restart");
            GcPauseWatch.Count(Ms(1), 1);
            AssertSeen(GcPauseWatch.Read(), 1, 1, 1, 0, "the first turn of the new run: the old run's count is forgotten");
        }

        [Test, Category("Timing")]
        public void TheSpinnerSeesACollectionItRunsThrough()
        {
            // The one test on the real thread. The spinner is Lowest-priority: on a busy box it may not turn for the
            // whole wait (releases 141, 164, 169 and 173), which says nothing about the watch. So a spinner that took
            // no long-stall turn after the collect is skipped with the reason, never failed; what the rules count is
            // the Step tests' business. One that took a turn after the collect and counted no collection fails it:
            // with the rules right, the first long-stall turn after a collection sees its count.
            const int delayMs = 300, waitMs = 2000;
            // the spinner's first count comes 300 ms late: Start returns only once it is taken, so the collect
            // right after Start is seen (without that wait it came before the first count, release 141's flake)
            GcPauseWatch.FirstCountDelayMsForTests = delayMs;
            var watch = System.Diagnostics.Stopwatch.StartNew();
            GcPauseWatch.Start();
            long startMs = watch.ElapsedMilliseconds;
            try
            {
                if (startMs >= GcPauseWatch.ReadyWaitMs)
                {
                    Assert.Ignore("Start waited {0} ms and the spinner took no first count: not scheduled in time (a busy box)",
                        startMs);
                }
                Assert.That(startMs, Is.GreaterThanOrEqualTo(delayMs / 2), "Start waits for the spinner's first count");
                var before = GcPauseWatch.Read();
                System.GC.Collect(2, System.GCCollectionMode.Forced, blocking: true, compacting: true);
                // The collector stops the spinner a few milliseconds after this: a stall of its own in that time is
                // an other stall seen before the collector's count moved, not after. What it counted by the end of
                // the collect is left out below; from then on a long-stall turn of the spinner is a collection.
                var collected = GcPauseWatch.Read();
                var seen = WaitForAPause(waitMs, before.Pauses);
                if (seen.Pauses == before.Pauses && seen.OtherStalls == collected.OtherStalls)
                {
                    // What was seen, not a conclusion: nothing since the collect means the spinner took no
                    // long-stall turn in the wait. Not scheduled (a busy box), or the collector's stop fell
                    // between two of its turns, which Step can't see either.
                    Assert.Ignore(
                        "no long-stall turn in {1} ms after the collect (first count {0} ms after Start): "
                        + "the Lowest-priority spinner was not scheduled, a busy box, "
                        + "or the stop fell between two of its turns",
                        startMs, waitMs);
                }
                Assert.That(seen.Pauses, Is.GreaterThan(before.Pauses),
                    "the spinner took {0} long-stall turn(s) after the collect and counted no collection "
                    + "(first count {1} ms after Start)",
                    seen.OtherStalls - collected.OtherStalls, startMs);
                Assert.That(seen.TotalMs, Is.GreaterThan(0));
                Assert.That(seen.LongestMs, Is.LessThanOrEqualTo(seen.TotalMs));
                Assert.That(seen.LongestMs, Is.LessThan(5000), "a stop, not a hang");
            }
            finally { GcPauseWatch.Stop(); }
        }

        static (int Pauses, double TotalMs, double LongestMs, int OtherStalls) WaitForAPause(int waitMs, int pausesSoFar)
        {
            var waited = System.Diagnostics.Stopwatch.StartNew();
            var seen = GcPauseWatch.Read();
            while (seen.Pauses <= pausesSoFar && waited.ElapsedMilliseconds < waitMs)
            {
                Thread.Sleep(10);
                seen = GcPauseWatch.Read();
            }
            return seen;
        }
    }
}
