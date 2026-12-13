// FFXU (lane B215, skip-nits): EditMode tests for GcPauseWatch, the collector's stops seen by a spinning thread.
using System.Threading;
using FFXU.Runtime.Allocation;
using NUnit.Framework;

namespace FFXU.Tests.EditMode
{
    public sealed class GcPauseWatchTests
    {
        // A Lowest-priority spinner on a busy box may not turn for a while after a collect (releases 164 and 169:
        // 0 seen after a fixed 50 ms under a full release's load). Every test waits for the count, at most 2 s,
        // never a fixed sleep.
        static (int Pauses, double TotalMs, double LongestMs, int OtherStalls) WaitForAPause()
        {
            var waited = System.Diagnostics.Stopwatch.StartNew();
            var seen = GcPauseWatch.Read();
            while (seen.Pauses < 1 && waited.ElapsedMilliseconds < 2000)
            {
                Thread.Sleep(10);
                seen = GcPauseWatch.Read();
            }
            return seen;
        }

        [Test]
        public void TheWatchSeesACollectionItRunsThrough()
        {
            GcPauseWatch.Start();
            try
            {
                Thread.Sleep(50); // the spinner is up
                System.GC.Collect(2, System.GCCollectionMode.Forced, blocking: true, compacting: true);
                var seen = WaitForAPause();
                Assert.That(seen.Pauses, Is.GreaterThanOrEqualTo(1), "GC.Collect suspends the spinner");
                Assert.That(seen.TotalMs, Is.GreaterThan(0));
                Assert.That(seen.LongestMs, Is.LessThanOrEqualTo(seen.TotalMs));
                Assert.That(seen.LongestMs, Is.LessThan(5000), "a stop, not a hang");
            }
            finally { GcPauseWatch.Stop(); }
        }

        [Test]
        public void StartWaitsForTheSpinnersFirstCount()
        {
            // a slow spinner (a busy box): without Start's wait, the collect comes before the first count and is missed
            GcPauseWatch.FirstCountDelayMsForTests = 300;
            try
            {
                GcPauseWatch.Start();
                System.GC.Collect(2, System.GCCollectionMode.Forced, blocking: true, compacting: true);
                // without Start's wait the collect comes before the first count and is never seen: this times out
                Assert.That(WaitForAPause().Pauses, Is.GreaterThanOrEqualTo(1),
                    "a collection right after Start is seen");
            }
            finally
            {
                GcPauseWatch.Stop();
                GcPauseWatch.FirstCountDelayMsForTests = 0;
            }
        }

        [Test]
        public void StartingAgainWhileItRunsKeepsTheCount()
        {
            GcPauseWatch.Start();
            try
            {
                Thread.Sleep(50);
                System.GC.Collect();
                Assume.That(WaitForAPause().Pauses, Is.GreaterThanOrEqualTo(1), "the first stop was seen");
                GcPauseWatch.Start(); // nothing while it runs: the stop it saw is still counted
                Assert.That(GcPauseWatch.Read().Pauses, Is.GreaterThanOrEqualTo(1));
            }
            finally { GcPauseWatch.Stop(); }
        }
    }
}
