using FFXU.Runtime;
using FFXU.Runtime.Effects;
using NUnit.Framework;

namespace FFXU.Tests.EditMode
{
    // lane B503 decal-flicker: the probe's verdict rule. A flicker clip that records fewer frames than it
    // asked for (deadline eaten, camera-mode wait cut) must FAIL the run, never PASS over 1-frame numbers.
    public class DecalFlickerVerdictTests
    {
        [Test]
        public void AOneFrameClipFails()
        {
            var reason = DecalFlickerSelfTest.ShortClipVerdict(
                new System.Collections.Generic.Dictionary<string, int> { ["third"] = 360 },
                new System.Collections.Generic.Dictionary<string, int> { ["third"] = 1 },
                int.MaxValue, 0);
            Assert.That(reason, Does.Contain("third").And.Contain("1 of 360"));
        }

        [Test]
        public void AMissingClipFails()
        {
            var reason = DecalFlickerSelfTest.ShortClipVerdict(
                new System.Collections.Generic.Dictionary<string, int> { ["closeup7"] = 360, ["closeup15"] = 360 },
                new System.Collections.Generic.Dictionary<string, int> { ["closeup7"] = 360 },
                int.MaxValue, 0);
            Assert.That(reason, Does.Contain("closeup15").And.Contain("0 of 360"));
        }

        [Test]
        public void FullClipsPass()
        {
            Assert.IsNull(DecalFlickerSelfTest.ShortClipVerdict(
                new System.Collections.Generic.Dictionary<string, int> { ["third"] = 360, ["closeup27"] = 360 },
                new System.Collections.Generic.Dictionary<string, int> { ["third"] = 360, ["closeup27"] = 361 },
                int.MaxValue, 0));
        }

        [Test]
        public void AShortBoomSweepFails()
        {
            var reason = DecalFlickerSelfTest.ShortClipVerdict(
                new System.Collections.Generic.Dictionary<string, int>(),
                new System.Collections.Generic.Dictionary<string, int>(),
                720, 720);
            Assert.IsNull(reason);
            reason = DecalFlickerSelfTest.ShortClipVerdict(
                new System.Collections.Generic.Dictionary<string, int>(),
                new System.Collections.Generic.Dictionary<string, int>(),
                1, 720);
            Assert.That(reason, Does.Contain("boom").And.Contain("1 of 720"));
        }

        // review 2026-12-17: the probe's static hook is every EditMode test's to leak. This pair is order-bound
        // (name order, and Order): one leaves EffectDrawView.TestHide set, the next must find it clear, which only
        // RealDataIsolation.ResetRuntime can bring about. A leaked TestHide holds back every effect draw of every
        // later test, so their effects vanish for no visible reason.
        [Test, Order(1)]
        public void AALeaveTestHideSetForTheNextTest() => EffectDrawView.TestHide = true;

        [Test, Order(2)]
        public void ZZTestHideIsClearWhenTheNextTestStarts()
            => Assert.That(EffectDrawView.TestHide, Is.False, "RealDataIsolation.ResetRuntime must clear EffectDrawView.TestHide");
    }
}
