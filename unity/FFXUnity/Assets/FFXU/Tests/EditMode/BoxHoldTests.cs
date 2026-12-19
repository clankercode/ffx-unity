using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using FFXU.Runtime;
using NUnit.Framework;
using UnityEngine;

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

        /// <summary>A reading after <paramref name="cpuNs"/> of the main thread's CPU time, taken in frame <paramref name="frame"/>.</summary>
        private static BoxHold.Reading At(long cpuNs, int frame) => new BoxHold.Reading { ThreadNs = cpuNs, Frame = frame, Known = true };

        [Test]
        public void AFrameTheBoxStalledInCountsAsTheTimeTheMainThreadRan()
        {
            // lane B567: release 262's failure, measured in the lane's runs: 18.3 ms of frame, the main thread running 5.6 of it
            Assert.That(BoxHold.OwnWork(18.32, 0, 5.58), Is.EqualTo(5.58).Within(1e-9));
            // test-box, a quiet box: the main thread waited 7 ms for the job system's workers in a 13.3 ms frame
            Assert.That(BoxHold.OwnWork(13.30, 0, 3.9), Is.EqualTo(3.9).Within(1e-9));
        }

        [Test]
        public void WithoutTheThreadsClockTheProfilersFigureLessTheBoxsHoldStands()
        {
            // B140's frame: 20.58 ms, the box's hold 16.58 of it (Windows, macOS: no thread clock is read)
            Assert.That(BoxHold.OwnWork(20.58, 16.58, 0), Is.EqualTo(4).Within(1e-9));
            Assert.That(BoxHold.OwnWork(10, 0, 0), Is.EqualTo(10).Within(1e-9));
            Assert.That(BoxHold.OwnWork(3, 5, 0), Is.EqualTo(0), "never less than nothing");
        }

        [Test]
        public void AFramesCpuTimeIsReadFromReadingsOneFrameApartOnly()
        {
            var frame = new BugReports.FrameCost { Start = At(500_000_000, 10), End = At(505_580_000, 11) };
            Assert.That(frame.CpuKnown, Is.True);
            Assert.That(frame.CpuMs, Is.EqualTo(5.58).Within(1e-6), "the thread's clock at the frame's two ends");
            // a sample a frame late spans two frames: not one frame's time, so the gate reads the profiler's figure there
            var skipped = new BugReports.FrameCost { Start = At(500_000_000, 10), End = At(505_580_000, 12) };
            Assert.That(skipped.CpuKnown, Is.False);
            Assert.That(skipped.CpuMs, Is.EqualTo(0));
            // the clock not read
            Assert.That(new BugReports.FrameCost { Start = At(0, 10), End = At(0, 11) }.CpuKnown, Is.False);
            // the toast's own span reads the same clock
            Assert.That(BoxHold.ThreadMs(At(500_000_000, 10), At(501_250_000, 10)), Is.EqualTo(1.25).Within(1e-6));
            Assert.That(BoxHold.ThreadMs(At(0, 10), At(0, 10)), Is.EqualTo(0), "not read: nothing");
        }

        private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

        /// <summary>One of the report's own private methods, on a box built as the editor builds one (<see cref="NewReport"/>).</summary>
        private static void Call(BugReports report, string method)
        {
            var call = typeof(BugReports).GetMethod(method, Private);
            Assert.That(call, Is.Not.Null, "BugReports." + method);
            call.Invoke(report, null);
        }

        /// <summary>A bug report on a plain host: Awake does not run in EditMode, so nothing of a game is behind it.</summary>
        private static BugReports NewReport(out GameObject host) => (host = new GameObject("bug report key frame test")).AddComponent<BugReports>();

        [Test]
        public void AReportWithoutTheLoopDoesNotCountTheKeyFrameFromAfterTheKeysWork()
        {
            // review of B567: the lane read the main thread's clock at the end of Begin(), after the key's own work, and the
            // first sample paired that reading with the next frame's. test-box's key frame, 12.04 ms of work with 3.15 of the
            // key's work before the reading, came out as 8.75 ms of the thread's own CPU, "the rest it waited".
            Assert.That(FFXU.Runtime.UI.PcMenuMeasurements.Current, Is.Null, "a run with no loop: normal play, the report's own self-check");
            BugReports report = NewReport(out var host);
            bool probe = TelemetryProbe.Active;
            try
            {
                Call(report, "StartMeasuring");
                int keyFrame = (int)typeof(BugReports).GetField("_keyFrame", Private).GetValue(report);
                var start = (BoxHold.Reading)typeof(BugReports).GetField("_lastReading", Private).GetValue(report);
                // the first sample comes in the frame after the key's: its reading is a frame later than the key was pressed in
                var key = new BugReports.FrameCost { Work = 12.04, Start = start, End = At(start.ThreadNs + 8_750_000, keyFrame + 1) };
                Assert.That(key.CpuKnown, Is.False, "nothing bounds the start of the key's frame without the loop: its CPU time is not read");
                Assert.That(key.Bounded, Is.False, "and no hold is taken out of it");
                Assert.That(BoxHold.OwnWork(key.Work, 0, key.CpuMs), Is.EqualTo(12.04).Within(1e-9),
                    "the gate reads the key's frame's whole work, as before the lane");
            }
            finally
            {
                Call(report, "StopMeasuring");
                Call(report, "DisposeRecorders");
                TelemetryProbe.Active = probe;
                UnityEngine.Object.DestroyImmediate(host);
            }
        }

        [Test]
        public void TheCostsLineEndsWithWhatTheGatedFrameAndTheKeysFrameWereMadeOf()
        {
            var work = new List<double> { 5, 18, 6 };
            var none = new List<double>();
            var costs = new BugReports.Costs(0, 0, 5, 0, 0, 0, work, none, none, 0, 0, "", "", "", 0, 0, 0, 18, 0,
                longestAt: 1, longestCpu: 5.58, keyCpu: 4.6, longestFrame: "the longest frame +1: work 18.32 ms", keyFrameMadeOf: "the key's frame: work 5 ms");
            Assert.That(costs.LongestAt, Is.EqualTo(1));
            StringAssert.EndsWith("; the longest frame +1: work 18.32 ms; the key's frame: work 5 ms", costs.Line());
            Assert.That(costs.LongestByTheClock, Is.Empty, "the gate read the frame with the most time to it: nothing more to say");
        }

        [Test]
        public void TheLineNamesTheFrameWithTheMostTimeWhenTheGateReadAnother()
        {
            // lane B567: the lead's question of a CPU-time gate: a frame that waited is still named, after the key's frame
            var work = new List<double> { 5, 13, 22.83, 6 };
            var none = new List<double>();
            var costs = new BugReports.Costs(0, 0, 5, 0, 0, 0, work, none, none, 0, 0, "", "", "", 0, 0, 0, 22.83, 0,
                longestAt: 1, longestCpu: 12.97, keyCpu: 4.6, longestFrame: "the longest frame +1: work 19.38 ms",
                keyFrameMadeOf: "the key's frame: work 5 ms", longestByTheClock: "the longest by the clock +2: work 22.83 ms");
            StringAssert.EndsWith(
                "; the longest frame +1: work 19.38 ms; the key's frame: work 5 ms; the longest by the clock +2: work 22.83 ms",
                costs.Line());
        }

        [Test]
        public void ABugReportsQuickSaveIsToldByTheReportAlone()
        {
            var entry = new FFXU.Runtime.Saves.SaveEntry { sequence = 3 };
            Assert.That(entry.ShortName, Is.EqualTo("Q-3"));
            // a quick save the player made: its toast, and its picture
            Assert.That(FFXU.Runtime.Saves.SaveController.SavedNotice(numbered: false, quiet: false, entry),
                Is.EqualTo(FFXU.Runtime.Saves.SaveRules.QuickSavedNotice(entry)));
            Assert.That(FFXU.Runtime.Saves.SaveController.HasPicture(numbered: false, quiet: false), Is.True);
            // a bug report's quick save: nothing of its own (the report's toast says it), and no picture
            Assert.That(FFXU.Runtime.Saves.SaveController.SavedNotice(numbered: false, quiet: true, entry), Is.Null);
            Assert.That(FFXU.Runtime.Saves.SaveController.HasPicture(numbered: false, quiet: true), Is.False);
            // a numbered save has no picture and is never quiet
            Assert.That(FFXU.Runtime.Saves.SaveController.SavedNotice(numbered: true, quiet: true, entry), Is.EqualTo("Game saved."));
            Assert.That(FFXU.Runtime.Saves.SaveController.HasPicture(numbered: true, quiet: false), Is.False);
        }
    }
}
