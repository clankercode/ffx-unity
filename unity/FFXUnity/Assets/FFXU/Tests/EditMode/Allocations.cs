// FFXU (lane R1, fx-remaster): counting a test's own allocations.
using System;
using System.Threading;
using NUnit.Framework;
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
    /// <see cref="OnThisThread"/> reads the count before that call. That removes nearly all of it, not all: beside
    /// a thread that does nothing but allocate, an empty body still read 1 in 3 of 4500 measurements (why is not
    /// known). So a test asks for <see cref="Least"/>: what the body allocates every time it runs. A stray count
    /// does not come back three times in a row; the body's own allocation does.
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
            try { body(); }
            finally
            {
                recorder.enabled = false;
                // read while it is still this thread's count, then leave the recorder as others expect it
                count = recorder.sampleBlockCount;
                recorder.CollectFromAllThreads();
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

        /// <summary>Runs <paramref name="body"/> once (the first call of a method may allocate), then requires it to allocate nothing.</summary>
        public static void None(string what, Action body)
        {
            body();
            Assert.That(Least(body), Is.EqualTo(0), what + ": allocations on this thread, each time it runs");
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
    }
}
