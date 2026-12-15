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

        // The tab and view are the enums' values (0 Fps/Rate, 1 Ticks/Time): the enums are internal.
        [TestCase("ticks,time", 1, 1)]
        [TestCase("ticks", 1, 0)]
        [TestCase("time", 0, 1)]
        [TestCase(" TICKS , TIME ", 1, 1)]
        public void APresetNamesTheTabAndThenItsView(string value, int tab, int view)
        {
            FpsHud.ResetChoices();
            FpsHud.ApplyPreset(value);
            Assert.That((int)FpsHud.Tab, Is.EqualTo(tab));
            Assert.That((int)FpsHud.ViewOf(FpsHud.Tab), Is.EqualTo(view));
        }

        [Test]
        public void TheLastPresetWinsAndTheOtherTabKeepsItsView()
        {
            FpsHud.ResetChoices();
            Assert.That(FpsHud.ApplyPreset(new[] { "player", "--fps-card=ticks,time", "--fps-card=time" }), Is.True);
            Assert.That(FpsHud.Tab, Is.EqualTo(FpsHud.HudTab.Fps), "the last preset names no tab");
            Assert.That(FpsHud.ViewOf(FpsHud.HudTab.Fps), Is.EqualTo(FpsHud.HudView.Time));
            Assert.That(FpsHud.ViewOf(FpsHud.HudTab.Ticks), Is.EqualTo(FpsHud.HudView.Rate), "only the named tab's view");
            FpsHud.ResetChoices();
            Assert.That(FpsHud.ApplyPreset(new[] { "player", "--fps-card=bogus", "--fps" }), Is.True);
            Assert.That(FpsHud.Tab, Is.EqualTo(FpsHud.HudTab.Fps));
            Assert.That(FpsHud.ViewOf(FpsHud.HudTab.Fps), Is.EqualTo(FpsHud.HudView.Rate));
            Assert.That(FpsHud.ApplyPreset(new[] { "player", "--fps", "--devsave=7" }), Is.False);
        }

        [Test]
        public void APresetShowsTheCardUnlessNoFps()
        {
            // The flag is for screenshots, so it shows the card like a dev build does; --no-fps still wins.
            FpsHud.ResetChoices();
            Assert.That(FpsHud.WantsCard(false, new[] { "player", "--fps-card=ticks" }), Is.True);
            Assert.That(FpsHud.WantsCard(false, new[] { "player", "--no-fps", "--fps-card=ticks" }), Is.False);
            Assert.That(FpsHud.WantsCard(false, new[] { "player" }), Is.False, "a release build without a preset");
            Assert.That(FpsHud.IsAutomated(new[] { "player", "--fps-card=ticks" }), Is.False, "not an automation run");
        }

        [Test]
        public void APresetAppliesInADevBuildToo()
        {
            // lane B408 review: `dev || ApplyPreset(args)` never read the preset in a dev build, which is every
            // development player, so a screenshot that asked for the ticks tab was taken on the FPS tab.
            FpsHud.ResetChoices();
            Assert.That(FpsHud.WantsCard(true, new[] { "player", "--fps-card=ticks,time" }), Is.True);
            Assert.That(FpsHud.Tab, Is.EqualTo(FpsHud.HudTab.Ticks));
            Assert.That(FpsHud.ViewOf(FpsHud.HudTab.Ticks), Is.EqualTo(FpsHud.HudView.Time));
            Assert.That(FpsHud.WantsCard(true, new[] { "player", "--no-fps", "--fps-card=ticks" }), Is.False,
                "--no-fps still wins");
            FpsHud.ResetChoices();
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
