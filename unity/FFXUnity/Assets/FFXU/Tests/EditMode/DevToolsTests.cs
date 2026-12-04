using FFXU.Runtime;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests
{
    public sealed class DevToolsTests
    {
        [Test]
        public void GraphKeepsOnlyLatest240SamplesInOrder()
        {
            var history = new FrameHistory();
            for (int i = 1; i <= 242; i++) history.Add(i * .001f);
            history.Add(float.NaN);
            Assert.That(history.Stats.Count, Is.EqualTo(240));
            Assert.That(history[0], Is.EqualTo(3).Within(.001));
            Assert.That(history[239], Is.EqualTo(242).Within(.001));
            Assert.That(history.Stats.P50, Is.EqualTo(122).Within(.001));
        }

        [Test]
        public void BenchmarkReportCountsStrictlyOverBudgetAndRoundTrips()
        {
            var samples = new BenchSamples();
            samples.Add(.00625f);
            samples.Add(.010f);
            samples.Add(.020f);
            var result = JsonUtility.FromJson<BenchReport>(JsonUtility.ToJson(samples.Report));
            Assert.That(result.frames, Is.EqualTo(3));
            Assert.That(result.over_6_25_ms, Is.EqualTo(2));
            Assert.That(result.over_10_ms, Is.EqualTo(1));
            Assert.That(result.over_16_7_ms, Is.EqualTo(1));
            Assert.That(result.p99_ms, Is.EqualTo(20).Within(.001));
        }

        [Test]
        public void TheDeveloperPanelClosesOnlyForABattleThatStarted()
        {
            // the native library's own answers (ffx-host requests.rs)
            Assert.That(StateOverlay.BattleStarted("battle field 5 group 0 formation 0 started at frame 10849 (asked 1 times)"));
            Assert.That(StateOverlay.BattleStarted("err no battle after 600 updates (asked 20 times)"), Is.False);
            Assert.That(StateOverlay.BattleStarted("err a battle is running"), Is.False);
            Assert.That(StateOverlay.BattleStarted(""), Is.False);
            Assert.That(StateOverlay.BattleStarted(null), Is.False);
        }

        [Test]
        public void ARequestWithoutAnAnswerSaysWhetherTheGameMoved()
        {
            Assert.That(StateOverlay.NoResult(1200, 1200), Does.Contain("not updating"));
            Assert.That(StateOverlay.NoResult(-1, -1), Does.Contain("not updating"));
            Assert.That(StateOverlay.NoResult(1200, 1500), Is.EqualTo("No request result before timeout."));
        }
    }
}
