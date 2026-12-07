using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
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
            double hold = BoxHold.HoldMs(After(1000, 500), After(1018, 504), 20.58);
            Assert.That(hold, Is.EqualTo(16.58).Within(1e-9), "the frame's time less what its main thread ran");
            Assert.That(20.58 - hold, Is.EqualTo(4).Within(1e-9), "what is left is what the main thread ran");
        }

        [Test]
        public void AFrameThatWorkedKeepsItsWork()
        {
            // 10 ms of real work: a collection's pause and layout, with no thread of the run waiting for a processor
            double hold = BoxHold.HoldMs(After(1000, 500), After(1000, 510), 10);
            Assert.That(hold, Is.EqualTo(0), "no stall, no hold");
            // the kernel's count ticks up a little in any frame: that is noise, under the floor that leaves it in the work
            double noise = BoxHold.HoldMs(After(1000, 500), After(1000.02, 510), 10);
            Assert.That(noise, Is.LessThan(BoxHold.LeastMs));
        }

        [Test]
        public void TheStallNeverTakesMoreThanTheTimeTheMainThreadWasOffAProcessor()
        {
            // the kernel sums its stall count over the processors (several held workers on several of them): 30 "ms" of it in a
            // 20 ms frame whose main thread ran 3 ms. Only the 17 ms the main thread did not run are the box's.
            double hold = BoxHold.HoldMs(After(1000, 500), After(1030, 503), 20);
            Assert.That(hold, Is.EqualTo(17).Within(1e-9));
        }

        [Test]
        public void TheMainThreadRunningIsNeverTakenAsTheBoxSDoing()
        {
            // the main thread ran the whole frame while other threads of the run waited for a processor: the frame worked
            double hold = BoxHold.HoldMs(After(1000, 500), After(1005, 503), 3);
            Assert.That(hold, Is.EqualTo(0), "nothing of the frame was the main thread's time off a processor");
        }

        [Test]
        public void WithoutTheKernelSFiguresThereIsNoHold()
        {
            var unknown = new BoxHold.Reading { Frame = 9 };
            Assert.That(BoxHold.HoldMs(unknown, After(1020, 504), 20.58), Is.EqualTo(0), "the start was not read");
            Assert.That(BoxHold.HoldMs(After(1000, 500), unknown, 20.58), Is.EqualTo(0), "the end was not read");
        }

        [Test]
        public void AClockThatWentBackwardsIsNotAHold()
        {
            Assert.That(BoxHold.HoldMs(After(1000, 500), After(990, 504), 20.58), Is.EqualTo(0), "the stall count went back");
            // the CPU clock alone going back: the stall is still bounded by the frame's whole time
            Assert.That(BoxHold.HoldMs(After(1000, 500), After(1010, 400), 8), Is.EqualTo(8).Within(1e-9));
        }

        [Test]
        public void AHoldWhileAReadingIsTakenIsNotTheSpan()
        {
            // review of B140: a quota's hold of 15 ms landed while the end reading was taken (it is in the stall's count, and
            // the span's clock had stopped before it): the span keeps its 6 ms of work
            var from = After(1000, 500);
            var to = After(1015, 501);
            to.OutsideMs = 15;
            Assert.That(BoxHold.HoldMs(from, to, 6), Is.EqualTo(0));
            // the same hold inside the span is taken out
            Assert.That(BoxHold.HoldMs(from, After(1015, 501), 20), Is.EqualTo(15).Within(1e-9));
        }

        [Test]
        public void JobWorkersWaitingForProcessorsAreNotAHold()
        {
            // review of B140: 4 job workers with 8 ms of real work each on 2 processors, the main thread waiting for them:
            // a 16 ms frame of real work. The group's "some" line counts the workers' wait for a processor (measured: 13.6-14.7
            // ms in such frames), the "full" line only time when nothing of the group ran (0.00-0.02 ms): the frame keeps it all
            byte[] file = Encoding.ASCII.GetBytes(
                "some avg10=40.00 avg60=10.00 avg300=2.00 total=1014710\nfull avg10=0.00 avg60=0.00 avg300=0.00 total=1000020\n");
            Assert.That(BoxHold.FullTotal(file, file.Length), Is.EqualTo(1000020), "the full line's total, not the some line's");
            double hold = BoxHold.HoldMs(After(1000, 500), After(1000.02, 500.01), 16.05);
            Assert.That(hold, Is.LessThan(BoxHold.LeastMs), "under the floor: the frame keeps its 16 ms");
        }

        [Test]
        public void APressureFileWithoutAFullLineIsNotRead()
        {
            byte[] file = Encoding.ASCII.GetBytes("some avg10=0.00 avg60=0.00 avg300=0.00 total=1234\n");
            Assert.That(BoxHold.FullTotal(file, file.Length), Is.EqualTo(-1));
            byte[] bad = Encoding.ASCII.GetBytes("full avg10=0.00 total=12x4\n");
            Assert.That(BoxHold.FullTotal(bad, bad.Length), Is.EqualTo(-1));
        }

        [Test]
        public void OnlyAGroupWithACpuQuotaIsRead()
        {
            // review of B140: without a quota on the run's group or a parent nothing can hold a frame that way, and nothing is read
            string root = Path.Combine(Path.GetTempPath(), "ffxu-boxhold-" + Guid.NewGuid().ToString("N"));
            try
            {
                Directory.CreateDirectory(Path.Combine(root, "a", "b", "c"));
                File.WriteAllText(Path.Combine(root, "a", "cpu.max"), "max 100000\n");
                File.WriteAllText(Path.Combine(root, "a", "b", "cpu.max"), "max 100000\n");
                Assert.That(BoxHold.Limited(root, "/a/b/c"), Is.False, "max all the way up");
                File.WriteAllText(Path.Combine(root, "a", "cpu.max"), "400000 100000\n");
                Assert.That(BoxHold.Limited(root, "/a/b/c"), Is.True, "a parent's 400%");
                Assert.That(BoxHold.Limited(root, "/x"), Is.False, "a group with no cpu.max anywhere");
            }
            finally { Directory.Delete(root, true); }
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
