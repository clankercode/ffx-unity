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

        /// <summary>
        /// The bytes a window of code allocates each time it runs, for tests that read <c>AllocCounter</c>: the least
        /// of up to <paramref name="attempts"/> windows. <paramref name="measureOnce"/> opens the window
        /// (<c>AllocCounter.TotalBytes()</c>), runs the code and answers <c>AllocCounter.Since</c>. A window counts
        /// only when this thread allocated: in the editor the counter is the whole process's (Boehm's running total,
        /// every thread), so one window also reads whatever another thread allocated meanwhile. Lane B367 measured
        /// what that is: Mono's finalizer thread allocates about 15 small objects (1.3 to 1.4 KB) each time a
        /// collection begins, a collection begins inside whichever allocation crosses the heap's limit (the test's
        /// own set-up included), and the burst lands up to 100 us later. Under collection pressure 95 of 9000 such
        /// windows read 192 to 5280 B while the test's thread's sampler saw nothing, and
        /// <c>MessageViewBareTests.AMessageLineIsTheSameInBothLooksThroughF7</c> failed that way (1440 B).
        /// <para>
        /// A window during which the per-thread sampler (<see cref="OnThisThread"/>) saw nothing is this thread's 0
        /// whatever the counter read; the test's output then says how much was other threads'. A window that read 0
        /// ends the asking, and a negative answer (the counter cannot be read) is passed on as it is.
        /// </para>
        /// </summary>
        public static long LeastBytes(Func<long> measureOnce, int attempts = 3)
        {
            long least = long.MaxValue;
            for (int i = 0; i < attempts && least > 0; i++)
            {
                var recorder = Recorder.Get("GC.Alloc");
                recorder.enabled = false;
                recorder.FilterToCurrentThread();
                recorder.enabled = true;
                long bytes;
                int mine;
                try { bytes = measureOnce(); }
                finally
                {
                    recorder.enabled = false;
                    mine = recorder.sampleBlockCount;
                    recorder.CollectFromAllThreads();
                }
                if (bytes > 0 && mine == 0)
                {
                    // this thread allocated nothing, so the bytes are another thread's
                    TestContext.WriteLine("allocation window: " + bytes
                        + " B were allocated by other threads of the editor while this thread allocated nothing; not counted");
                    return 0;
                }
                // 0, this thread's bytes, or (below 0) that the counter could not be read
                if (bytes < least) least = bytes;
            }
            return least == long.MaxValue ? 0 : least;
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
        public void LeastBytesCountsTheBodysOwnAllocation()
        {
            byte[] sink = null;
            long bytes = Allocations.LeastBytes(() =>
            {
                long before = FFXU.Runtime.Allocation.AllocCounter.TotalBytes();
                sink = new byte[65536];
                return FFXU.Runtime.Allocation.AllocCounter.Since(before);
            });
            GC.KeepAlive(sink);
            Assert.That(bytes, Is.GreaterThanOrEqualTo(65536), "a window that allocates is not answered 0, however often it is asked");
        }

        [Test]
        public void LeastBytesIsNotMovedByAnotherThreadsAllocations()
        {
            bool stop = false;
            long made = 0;
            object sink = null;
            var other = new Thread(() =>
            {
                while (!Volatile.Read(ref stop)) { sink = new byte[64]; made++; }
                GC.KeepAlive(sink);
            }) { IsBackground = true };
            other.Start();
            try
            {
                long raw = 0, answered = 0;
                const int windows = 50;
                for (int i = 0; i < windows; i++)
                {
                    int window = i;
                    answered += Allocations.LeastBytes(() =>
                    {
                        long before = FFXU.Runtime.Allocation.AllocCounter.TotalBytes();
                        long target = Volatile.Read(ref made) + 500;
                        while (Volatile.Read(ref made) < target) { }
                        long bytes = FFXU.Runtime.Allocation.AllocCounter.Since(before);
                        if (window == 0) raw = bytes;
                        return bytes;
                    });
                }
                Assert.That(raw, Is.GreaterThan(0), "the editor's counter does read the other thread's allocations inside a window");
                Assert.That(answered, Is.EqualTo(0), windows + " windows beside a thread that allocates all the while");
            }
            finally { Volatile.Write(ref stop, true); other.Join(); }
            Assert.That(made, Is.GreaterThan(1000));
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
