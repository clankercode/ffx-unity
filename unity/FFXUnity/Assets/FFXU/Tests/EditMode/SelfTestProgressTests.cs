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

        [Test]
        public void ARoomLoadHoldIsNotAStallButAHangAfterItIs()
        {
            // Lane B95's room-load hold parks the game update for up to 15 s; a test whose motion is the game update
            // must not fail inside it, and must still fail once the hold has let go and nothing moves.
            bool held = true;
            var progress = new SelfTestProgress("held", 5) { Held = () => held };
            Assert.That(progress.Check(0, "field", 100, "the room"), Is.False);
            Assert.That(progress.Check(5, "field", 100, "the room"), Is.False, "held at the limit: the window restarts");
            Assert.That(progress.Check(14.9, "field", 100, () => "the room"), Is.False, "still held (the lazy-wait form)");
            held = false;
            Assert.That(progress.Check(19.8, "field", 100, "the room"), Is.False, "the restarted window runs from 14.9 s");
            Assert.That(progress.Check(20.0, "field", 100, "the room"), Is.True);
            Assert.That(progress.Message, Does.Contain("step field"));
        }

        [Test]
        public void ALoadThatNeverEndsStillFails()
        {
            var progress = new SelfTestProgress("stuck-load", 5) { Held = () => true };
            double now = 0;
            bool stalled = false;
            for (; now <= 200 && !stalled; now += 0.5) stalled = progress.Check(now, "field", 7, "the room");
            Assert.That(stalled, Is.True, "a hold excuses at most MaxHeldSeconds");
            Assert.That(now, Is.LessThanOrEqualTo(SelfTestProgress.MaxHeldSeconds + 5 + 1));
            Assert.That(now, Is.GreaterThanOrEqualTo(SelfTestProgress.MaxHeldSeconds));
        }

        [Test]
        public void TheDefaultHoldProbeIsFalseWithoutAWorld()
        {
            var progress = new SelfTestProgress("no-world", 5);
            Assert.That(progress.Check(0, 1, 0, "x"), Is.False);
            Assert.That(progress.Check(5, 1, 0, "x"), Is.True, "no StateView3D in EditMode: no hold, the plain rule");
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