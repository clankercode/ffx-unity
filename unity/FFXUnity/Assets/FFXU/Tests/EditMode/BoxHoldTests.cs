using System;
using System.Collections.Generic;
using FFXU.Runtime;
using NUnit.Framework;

namespace FFXU.Tests.EditMode
{
    /// <summary>
    /// Lane B140 (bugreport-frame): the box's hold on a frame (<see cref="BoxHold"/>), from the kernel's figures at the frame's
    /// two ends. A frame the kernel held (the run's CPU quota ran out, or the box was too busy to run the player) is let off for
    /// the time it was held, a frame that worked keeps its work, and what is left is never less than the main thread ran.
    /// </summary>
    public sealed class BoxHoldTests
    {
        /// <summary>A reading after <paramref name="stallMs"/> of stall and <paramref name="cpuMs"/> of the main thread's CPU
        /// time, both counted since the run began.</summary>
        private static BoxHold.Reading After(double stallMs, double cpuMs, int frame = 0) =>
            new BoxHold.Reading { StallUs = (long)Math.Round(stallMs * 1000), ThreadNs = (long)Math.Round(cpuMs * 1_000_000L), Frame = frame, Known = true };

        [Test]
        public void AHeldFrameIsLetOffForWhatTheMainThreadDidNotRun()
        {
            // release 089's frame, as the trace measured such a one: 20.58 ms long, the main thread running 4 ms of it, the rest
            // the kernel's hold on the run
            double hold = BoxHold.HoldMs(After(1000, 500), After(1018, 504), default, 20.58);
            Assert.That(hold, Is.EqualTo(16.58).Within(1e-9), "the frame's time less what its main thread ran");
            Assert.That(20.58 - hold, Is.EqualTo(4).Within(1e-9), "what is left is what the main thread ran");
        }

        [Test]
        public void AFrameThatWorkedKeepsItsWork()
        {
            // 10 ms of real work: a collection's pause and layout, with no thread of the run waiting for a processor
            double hold = BoxHold.HoldMs(After(1000, 500), After(1000, 510), default, 10);
            Assert.That(hold, Is.EqualTo(0), "no stall, no hold");
            // the kernel's count ticks up a little in any frame: that is noise, under the floor that leaves it in the work
            double noise = BoxHold.HoldMs(After(1000, 500), After(1000.02, 510), default, 10);
            Assert.That(noise, Is.LessThan(BoxHold.LeastMs));
        }

        [Test]
        public void TheStallNeverTakesMoreThanTheTimeTheMainThreadWasOffAProcessor()
        {
            // the kernel sums its stall count over the processors (several held workers on several of them): 30 "ms" of it in a
            // 20 ms frame whose main thread ran 3 ms. Only the 17 ms the main thread did not run are the box's.
            double hold = BoxHold.HoldMs(After(1000, 500), After(1030, 503), default, 20);
            Assert.That(hold, Is.EqualTo(17).Within(1e-9));
        }

        [Test]
        public void TheMainThreadRunningIsNeverTakenAsTheBoxSDoing()
        {
            // the main thread ran the whole frame while other threads of the run waited for a processor: the frame worked
            double hold = BoxHold.HoldMs(After(1000, 500), After(1005, 503), default, 3);
            Assert.That(hold, Is.EqualTo(0), "nothing of the frame was the main thread's time off a processor");
        }

        [Test]
        public void WithoutTheKernelSFiguresThereIsNoHold()
        {
            var unknown = new BoxHold.Reading { Frame = 9 };
            Assert.That(BoxHold.HoldMs(unknown, After(1020, 504), default, 20.58), Is.EqualTo(0), "the start was not read");
            Assert.That(BoxHold.HoldMs(After(1000, 500), unknown, default, 20.58), Is.EqualTo(0), "the end was not read");
            Assert.That(BoxHold.HoldMs(After(1000, 500), After(1000, 504), unknown, 20.58), Is.EqualTo(0), "a next reading that was not read adds nothing");
        }

        [Test]
        public void AClockThatWentBackwardsIsNotAHold()
        {
            Assert.That(BoxHold.HoldMs(After(1000, 500), After(990, 504), default, 20.58), Is.EqualTo(0), "the stall count went back");
            // the CPU clock alone going back: the stall is still bounded by the frame's whole time
            Assert.That(BoxHold.HoldMs(After(1000, 500), After(1010, 400), default, 8), Is.EqualTo(8).Within(1e-9));
        }

        [Test]
        public void AFrameWithoutBoundsTakesItsStallFromItsOwnSpanOrTheNextOne()
        {
            // readings at the samples, not at the frames' starts: the hold fell in the next span (the frame's tail, after the
            // sample that reported it)
            double next = BoxHold.HoldMs(After(1000, 500), After(1000.5, 502), After(1019, 503), 20);
            Assert.That(next, Is.EqualTo(18).Within(1e-9), "the larger of the two spans' stalls, less the main thread's 2 ms");
            // and here in its own: the next span's stall is not added to it
            double own = BoxHold.HoldMs(After(1000, 500), After(1018, 503), After(1018.5, 504), 20);
            Assert.That(own, Is.EqualTo(17).Within(1e-9));
        }

        [Test]
        public void TheCostsLineNamesTheHoldAndKeepsTheProfilerSFigure()
        {
            var work = new List<double> { 5, 4, 6 };
            var none = new List<double>();
            var held = new BugReports.Costs(0, 0, 5, 0, 0, 0, work, none, none, 0, 0, "", "", "", 16.58, 25, 1, 20.58, 0);
            Assert.That(held.Longest, Is.EqualTo(6), "the longest frame without the hold");
            Assert.That(held.RawLongest, Is.EqualTo(20.58), "and the profiler's own figure beside it");
            StringAssert.Contains("the profiler's 20.58 ms: the box's hold of up to 16.58 ms taken out of 1 frame", held.Line());

            var quiet = new BugReports.Costs(0, 0, 5, 0, 0, 0, work, none, none, 0, 0, "", "", "", 0, 0, 0, 6, 0);
            StringAssert.DoesNotContain("box's hold", quiet.Line(), "a quiet box's line is as it was");
        }
    }
}
