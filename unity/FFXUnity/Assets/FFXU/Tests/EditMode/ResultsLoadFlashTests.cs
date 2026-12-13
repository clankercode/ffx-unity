#nullable enable
using FFXU.Runtime.SelfTests;
using NUnit.Framework;

namespace FFXU.Tests
{
    public sealed class ResultsLoadFlashTests
    {
        [Test]
        public void WaitsForFoliageRevealOverOneSecondBeforeSettling()
        {
            var wait = new RevealSettleWait(capSeconds: 6.0, settleSeconds: 1.0);

            // Reveal holds past the old fixed 1.0 s window (e.g. mihn00 at 1,150 ms or a slow box at 1,800 ms).
            Assert.That(wait.Step(10.0, revealHolding: true, foliageReady: false, screenCovering: true), Is.False);
            Assert.That(wait.Step(11.0, revealHolding: true, foliageReady: false, screenCovering: true), Is.False,
                "must not finish at 1.0 s while foliage reveal still holds");
            Assert.That(wait.Step(11.5, revealHolding: true, foliageReady: false, screenCovering: true), Is.False);
            Assert.That(wait.RevealFinished, Is.False);

            // Foliage finishes, loading screen still fading out: keep waiting until screen clears.
            Assert.That(wait.Step(11.8, revealHolding: false, foliageReady: true, screenCovering: true), Is.False);
            Assert.That(wait.RevealFinished, Is.False);

            // Loading screen cleared: reveal phase is done, now run the 1.0 s post-reveal settle window.
            Assert.That(wait.Step(12.05, revealHolding: false, foliageReady: true, screenCovering: false), Is.False);
            Assert.That(wait.RevealFinished, Is.True);
            Assert.That(wait.TimedOut, Is.False);
            Assert.That(wait.RevealWaitMs, Is.EqualTo(2050).Within(0.01));

            Assert.That(wait.Step(13.04, revealHolding: false, foliageReady: true, screenCovering: false), Is.False);
            Assert.That(wait.Step(13.05, revealHolding: false, foliageReady: true, screenCovering: false), Is.True);
        }

        [Test]
        public void WaitsThroughVisibilityDeferralBeforeHoldStarts()
        {
            var wait = new RevealSettleWait(capSeconds: 6.0, settleSeconds: 1.0);

            // FoliageRuntime can defer setup while waiting for visible map parts (RevealHolding=false, Ready=false).
            Assert.That(wait.Step(5.0, revealHolding: false, foliageReady: false, screenCovering: false), Is.False);
            Assert.That(wait.RevealFinished, Is.False);

            // Hold begins and runs past 1.0 s.
            Assert.That(wait.Step(5.15, revealHolding: true, foliageReady: false, screenCovering: true), Is.False);
            Assert.That(wait.Step(6.2, revealHolding: true, foliageReady: false, screenCovering: true), Is.False);

            // Reveal completes at 6.35 s, settles 1.0 s later.
            Assert.That(wait.Step(6.35, revealHolding: false, foliageReady: true, screenCovering: false), Is.False);
            Assert.That(wait.RevealFinished, Is.True);
            Assert.That(wait.RevealWaitMs, Is.EqualTo(1350).Within(0.01));
            Assert.That(wait.Step(7.35, revealHolding: false, foliageReady: true, screenCovering: false), Is.True);
        }

        [Test]
        public void CapsStuckFoliageRevealAndStillFinishes()
        {
            var wait = new RevealSettleWait(capSeconds: 6.0, settleSeconds: 1.0);

            Assert.That(wait.Step(20.0, revealHolding: true, foliageReady: false, screenCovering: true), Is.False);
            Assert.That(wait.Step(25.99, revealHolding: true, foliageReady: false, screenCovering: true), Is.False);
            Assert.That(wait.TimedOut, Is.False);

            Assert.That(wait.Step(26.0, revealHolding: true, foliageReady: false, screenCovering: true), Is.True);
            Assert.That(wait.RevealFinished, Is.True);
            Assert.That(wait.TimedOut, Is.True);
            Assert.That(wait.RevealWaitMs, Is.EqualTo(6000).Within(0.01));
        }

        [Test]
        public void CappedWaitIsAFailureLineNotAPass()
        {
            // Review of B287: the self-test must fail when the wait ends on the cap, never read the frame and pass.
            var capped = new RevealSettleWait(capSeconds: 6.0, settleSeconds: 1.0);
            capped.Step(0.0, revealHolding: true, foliageReady: false);
            Assert.That(capped.Step(6.0, revealHolding: true, foliageReady: false), Is.True);
            Assert.That(capped.CapFailure("room a->b"), Does.StartWith("room a->b: foliage reveal").And.Contain("6.0 s cap"));

            var revealed = new RevealSettleWait(capSeconds: 6.0, settleSeconds: 0);
            Assert.That(revealed.Step(0.0, revealHolding: false, foliageReady: true), Is.True);
            Assert.That(revealed.CapFailure("room a->b"), Is.Null);
        }

        [Test]
        public void ImmediateRevealStillRunsPostRevealSettleWindow()
        {
            var wait = new RevealSettleWait(capSeconds: 6.0, settleSeconds: 1.0);

            Assert.That(wait.Step(100.0, revealHolding: false, foliageReady: true, screenCovering: false), Is.False);
            Assert.That(wait.RevealFinished, Is.True);
            Assert.That(wait.TimedOut, Is.False);
            Assert.That(wait.RevealWaitMs, Is.EqualTo(0).Within(0.01));
            Assert.That(wait.Step(100.99, revealHolding: false, foliageReady: true, screenCovering: false), Is.False);
            Assert.That(wait.Step(101.0, revealHolding: false, foliageReady: true, screenCovering: false), Is.True);
        }

        [Test]
        public void ResetClearsInProgressRevealAndSettleState()
        {
            var wait = new RevealSettleWait(capSeconds: 6.0, settleSeconds: 1.2);

            Assert.That(wait.Step(1.0, revealHolding: true, foliageReady: false), Is.False);
            Assert.That(wait.Step(2.5, revealHolding: false, foliageReady: true), Is.False);
            Assert.That(wait.RevealFinished, Is.True);

            wait.Reset();
            Assert.That(wait.RevealFinished, Is.False);
            Assert.That(wait.TimedOut, Is.False);
            Assert.That(wait.RevealWaitMs, Is.EqualTo(0));

            Assert.That(wait.Step(10.0, revealHolding: true, foliageReady: false), Is.False);
            Assert.That(wait.Step(11.4, revealHolding: false, foliageReady: true), Is.False);
            Assert.That(wait.Step(12.59, revealHolding: false, foliageReady: true), Is.False);
            Assert.That(wait.Step(12.601, revealHolding: false, foliageReady: true), Is.True);
            Assert.That(wait.RevealWaitMs, Is.EqualTo(1400).Within(0.01));
        }
    }
}
