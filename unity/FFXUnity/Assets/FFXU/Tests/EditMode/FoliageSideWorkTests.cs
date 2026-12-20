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
            work.Start(CancellationToken.None);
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

        [Test]
        public void StartThenJoinAtOnceRunsTheWorkOnce()
        {
            for (int i = 0; i < 50; i++)
            {
                int runs = 0;
                var work = new FoliageRuntime.SideWork<Box>(() => { Interlocked.Increment(ref runs); return new Box { Value = i }; });
                work.Start(CancellationToken.None);
                Assert.AreEqual(i, work.Join()!.Value);
                Thread.Sleep(1);
                Assert.AreEqual(1, Volatile.Read(ref runs), "run " + i);
            }
        }

        [Test]
        public void ACancelledRoomNeverStartsTheWorkBeside()
        {
            int runs = 0;
            using var cts = new CancellationTokenSource();
            cts.Cancel();
            var work = new FoliageRuntime.SideWork<Box>(() => { Interlocked.Increment(ref runs); return new Box { Value = 5 }; });
            work.Start(cts.Token);
            Thread.Sleep(50);
            Assert.AreEqual(0, Volatile.Read(ref runs), "no frame worker ran the cancelled work");
            Assert.AreEqual(5, work.Join()!.Value);
            Assert.IsFalse(work.RanBeside);
        }

        [Test]
        public void AnExceptionOnTheWorkerThreadReachesTheJoin()
        {
            using var started = new ManualResetEventSlim(false);
            var work = new FoliageRuntime.SideWork<Box>(() => { started.Set(); Thread.Sleep(20); throw new InvalidOperationException("beside"); });
            work.Start(CancellationToken.None);
            Assert.IsTrue(started.Wait(5000), "a frame worker took the side work");
            var e = Assert.Throws<InvalidOperationException>(() => work.Join());
            Assert.AreEqual("beside", e!.Message);
            Assert.IsTrue(work.RanBeside);
        }
    }
}
