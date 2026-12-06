using NUnit.Framework;
using FFXU.Runtime;

namespace FFXU.Tests
{
    public sealed class SelfTestProgressTests
    {
        [Test]
        public void MovingStepAndMotionRestartTheWindow()
        {
            var progress = new SelfTestProgress("moving", 5);
            Assert.That(progress.Check(0, 1, 0, "the menu"), Is.False);
            Assert.That(progress.Check(4.9, 1, 0, "the menu"), Is.False);
            Assert.That(progress.Check(5.0, 2, 0, "the menu"), Is.False, "a step change is progress");
            Assert.That(progress.Check(9.9, 2, 1, "the menu"), Is.False, "motion is progress");
            Assert.That(progress.Check(14.89, 2, 1, "the menu"), Is.False);
            Assert.That(progress.Check(14.9, 2, 1, "the menu"), Is.True);
        }

        [Test]
        public void StallNamesTheStepAndWait()
        {
            var progress = new SelfTestProgress("stalled", 5);
            Assert.That(progress.Check(10, 4, 0, "the target window"), Is.False);
            Assert.That(progress.Check(15, 4, 0, "the target window"), Is.True);
            Assert.That(progress.Stalled, Is.True);
            Assert.That(progress.Step, Is.EqualTo("4"));
            Assert.That(progress.Waiting, Is.EqualTo("the target window"));
            Assert.That(progress.Message, Does.Contain("stalled"));
            Assert.That(progress.Message, Does.Contain("step 4"));
            Assert.That(progress.Message, Does.Contain("the target window"));
        }

        [Test]
        public void ALongWaitStepUsesItsOwnLimit()
        {
            var progress = new SelfTestProgress("long-wait", 5);
            Assert.That(progress.Check(0, 1, 0, 30, "the room load"), Is.False);
            Assert.That(progress.Check(5, 1, 0, 30, "the room load"), Is.False);
            Assert.That(progress.Check(29.9, 1, 0, 30, "the room load"), Is.False);
            Assert.That(progress.Check(30, 1, 0, 30, "the room load"), Is.True);
            Assert.That(progress.Message, Does.Contain("30 s"));
            Assert.That(progress.Message, Does.Contain("the room load"));
        }

        [Test]
        public void APerStepElapsedClockKeepsItsOwnLimit()
        {
            var progress = new SelfTestProgress("step-clock", 5);
            Assert.That(progress.CheckElapsed(4.9, 7, 8, "the save write"), Is.False);
            Assert.That(progress.CheckElapsed(8, 7, 8, "the save write"), Is.True);
            Assert.That(progress.Message, Does.Contain("step 7"));
            Assert.That(progress.Message, Does.Contain("the save write"));
        }

        [Test]
        public void StallFiresBeforeTheOverallTimeoutWhichRemainsTheLastResort()
        {
            const double overallTimeout = 100;
            var progress = new SelfTestProgress("timeout-last", 5);
            double started = 0;
            bool stalled = false;
            double now = 0;
            for (; now <= overallTimeout; now += 1)
            {
                stalled = progress.Check(now, 1, 0, "a condition that never comes");
                if (stalled) break;
            }

            Assert.That(stalled, Is.True);
            Assert.That(now, Is.EqualTo(5).Within(1e-9), "the stall rule fails the test first");
            Assert.That(now < started + overallTimeout, Is.True, "the overall timeout remains available to every test");
        }

        [TestCase(null, 5.0)]
        [TestCase("", 5.0)]
        [TestCase("0", 5.0)]
        [TestCase("-1", 5.0)]
        [TestCase("nonsense", 5.0)]
        [TestCase("2.5", 2.5)]
        public void ParsesTheStallFlag(string? raw, double expected)
        {
            Assert.That(SelfTestProgress.ParseStallSeconds(raw), Is.EqualTo(expected).Within(1e-9));
        }
    }
}