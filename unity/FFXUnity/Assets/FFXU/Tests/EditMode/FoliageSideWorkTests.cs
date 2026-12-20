using System;
using System.Threading;
using FFXU.Runtime.Looks.Foliage;
using NUnit.Framework;

namespace FFXU.Tests.EditMode
{
    /// <summary>Lane B578: the foliage worker's side work (the Moonflow's copies) runs once, beside or at the join.</summary>
    public sealed class FoliageSideWorkTests
    {
        private sealed class Box { public int Value; }

        [Test]
        public void JoinRunsTheWorkItselfWhenNoWorkerTookIt()
        {
            int runs = 0;
            var work = new FoliageRuntime.SideWork<Box>(() => { Interlocked.Increment(ref runs); return new Box { Value = 7 }; });
            Assert.AreEqual(7, work.Join()!.Value);
            Assert.AreEqual(1, runs);
            Assert.IsFalse(work.RanBeside);
        }

        [Test]
        public void StartedWorkRunsOnceAndJoinWaitsForIt()
        {
            int runs = 0;
            using var started = new ManualResetEventSlim(false);
            var work = new FoliageRuntime.SideWork<Box>(() =>
            {
                started.Set();
                Thread.Sleep(30);
                Interlocked.Increment(ref runs);
                return new Box { Value = 3 };
            });
            work.Start();
            Assert.IsTrue(started.Wait(5000), "a frame worker took the side work");
            Assert.AreEqual(3, work.Join()!.Value);
            Assert.AreEqual(1, runs);
            Assert.IsTrue(work.RanBeside);
        }

        [Test]
        public void TheWorksExceptionReachesTheJoin()
        {
            var work = new FoliageRuntime.SideWork<Box>(() => throw new InvalidOperationException("planted"));
            var e = Assert.Throws<InvalidOperationException>(() => work.Join());
            Assert.AreEqual("planted", e!.Message);
        }
    }
}
