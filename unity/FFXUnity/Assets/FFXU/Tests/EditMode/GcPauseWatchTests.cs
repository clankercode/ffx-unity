// FFXU (lane B215, skip-nits): EditMode tests for GcPauseWatch, the collector's stops seen by a spinning thread.
using System.Threading;
using FFXU.Runtime.Allocation;
using NUnit.Framework;

namespace FFXU.Tests.EditMode
{
    public sealed class GcPauseWatchTests
    {
        [Test]
        public void TheWatchSeesACollectionItRunsThrough()
        {
            GcPauseWatch.Start();
            try
            {
                Thread.Sleep(50); // the spinner is up
                System.GC.Collect(2, System.GCCollectionMode.Forced, blocking: true, compacting: true);
                // a Lowest-priority spinner on a busy box may not turn for a while after the collect (release 164's
                // flake: 0 seen after a fixed 50 ms at load 16): wait for its count, at most 2 s
                var waited = System.Diagnostics.Stopwatch.StartNew();
                var seen = GcPauseWatch.Read();
                while (seen.Pauses < 1 && waited.ElapsedMilliseconds < 2000)
                {
                    Thread.Sleep(10);
                    seen = GcPauseWatch.Read();
                }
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
                Thread.Sleep(50); // it has turned since
                Assert.That(GcPauseWatch.Read().Pauses, Is.GreaterThanOrEqualTo(1),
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
                Thread.Sleep(50);
                GcPauseWatch.Start(); // nothing while it runs: the stop it saw is still counted
                Assert.That(GcPauseWatch.Read().Pauses, Is.GreaterThanOrEqualTo(1));
            }
            finally { GcPauseWatch.Stop(); }
        }
    }
}
