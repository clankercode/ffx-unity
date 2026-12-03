using NUnit.Framework;
using UnityEngine;
using FFXU.Runtime;

namespace FFXU.Tests
{
    public sealed class FpsHudTests
    {
        [Test]
        public void EditorIsDev()
        {
            Assert.That(BuildFlavor.IsRelease, Is.False);
            Assert.That(BuildFlavor.IsDev, Is.True);
        }

        [TestCase(false, false)]
        [TestCase(true, true)]
        public void UsesBuildFlavorByDefault(bool dev, bool expected)
        {
            Assert.That(FpsHud.InitialVisibility(dev, new[] { "player" }), Is.EqualTo(expected));
        }

        [Test]
        public void LastOverrideWins()
        {
            Assert.That(FpsHud.InitialVisibility(false, new[] { "player", "--fps" }), Is.True);
            Assert.That(FpsHud.InitialVisibility(true, new[] { "player", "--fps", "--no-fps" }), Is.False);
        }

        [TestCase("--shot")]
        [TestCase("--shot=file.png")]
        [TestCase("--shot-dir=dir")]
        [TestCase("--bench=beach")]
        [TestCase("--bench-log=frames.csv")]
        [TestCase("--bench-json=bench.json")]
        [TestCase("--ux-shots=dir")]
        [TestCase("--world-frame-times=dir")]
        [TestCase("--selftest")]
        [TestCase("--selftest-future=case")]
        [TestCase("-batchmode")]
        public void AutomationWinsOverVisibilityOverrides(string flag)
        {
            Assert.That(FpsHud.IsAutomated(new[] { "player", flag }), Is.True);
            Assert.That(FpsHud.InitialVisibility(true, new[] { "player", flag, "--fps" }), Is.False);
            Assert.That(FpsHud.InitialVisibility(true, new[] { "player", "--fps", flag }), Is.False);
        }

        [TestCase("--fps")]
        [TestCase("--fps-hud-measure")]
        [TestCase("--devsave=7")]
        public void PlayerFlagsAreNotAnAutomationRun(string flag)
        {
            Assert.That(FpsHud.IsAutomated(new[] { "player", flag }), Is.False);
        }

        [TestCase(-1, "0")]
        [TestCase(0, "0")]
        [TestCase(160, "160")]
        [TestCase(999, "999")]
        [TestCase(1000, "999")]
        public void FpsTextIsClampedAndReusesTheSameString(int fps, string expected)
        {
            string text = FpsHud.FpsText(fps);
            Assert.That(text, Is.EqualTo(expected));
            Assert.That(FpsHud.FpsText(fps), Is.SameAs(text));
        }

        [TestCase(6.25f, 'g')]
        [TestCase(6.251f, 'a')]
        [TestCase(10f, 'a')]
        [TestCase(10.001f, 'r')]
        public void BarsChangeColourAtTheGuideLines(float ms, char band)
        {
            Color32 color = FpsHud.BarColor(ms);
            if (band == 'g') Assert.That(color.g, Is.GreaterThan(color.r));
            else if (band == 'a') Assert.That(color.r, Is.GreaterThanOrEqualTo(color.g).And.GreaterThan(180));
            else Assert.That(color.r - color.g, Is.GreaterThan(75));
        }

        [Test]
        public void FpsUsesOnlyTheLatestHalfSecond()
        {
            var history = new FrameHistory();
            for (int i = 0; i < 60; i++) history.Add(.02f);
            for (int i = 0; i < 50; i++) history.Add(.01f);
            Assert.That(history.FpsOver(.5f), Is.EqualTo(100f).Within(.01f));
        }
    }
}
