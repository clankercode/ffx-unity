// FFXU (lane B282, subtitle-scale): Subtitle size rule, effective-size clamp, CLI override, Settings row and MessageView sizing.
using System;
using System.IO;
using FFXU.Interop;
using FFXU.Runtime;
using FFXU.Runtime.Allocation;
using FFXU.Runtime.UI;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Tests
{
    public sealed class SubtitleScaleTests
    {
        private string _dir;
        private GameObject _host;
        private PauseView _pause;

        [SetUp]
        public void SetUp() =>
            _dir = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"))).FullName;

        [TearDown]
        public void TearDown()
        {
            _pause?.Dispose(); _pause = null;
            if (_host != null) UnityEngine.Object.DestroyImmediate(_host);
            if (Directory.Exists(_dir)) Directory.Delete(_dir, true);
        }

        [Test]
        public void HundredPercentMatchesTodaysSizesExactlyAcrossScalesAndAspects()
        {
            var windows = new[] { (1280, 720), (1920, 1080), (2560, 1080), (3440, 1440), (3840, 2160), (1024, 768), (1080, 1920) };
            var uiScales = new[] { 0.5f, 1f, 1.25f, 1.62f, 4f };
            foreach (var (w, h) in windows)
            {
                foreach (float ui in uiScales)
                {
                    float panel = InterfaceScale.Panel(ui, w, h);
                    Assert.That(SubtitleScale.Effective(ui, 1f, w, h), Is.EqualTo(panel).Within(1e-6f), $"{w}x{h} ui={ui}");
                    Assert.That(SubtitleScale.Multiplier(ui, 1f, w, h), Is.EqualTo(1f).Within(1e-6f), $"{w}x{h} ui={ui}");
                    Assert.That(SubtitleScale.Capped(ui, 1f, w, h), Is.False, $"{w}x{h} ui={ui}");
                }
            }
            Assert.That(SubtitleScale.CrispFontSize(22f, 1f, 1.2f), Is.EqualTo(22f));
        }

        [Test]
        public void MultipliesOnTopOfInterfaceScaleWithinFitLimit()
        {
            // Interface 100% -> panel 0.8: 50% -> 0.4, 100% -> 0.8, 200% -> 1.6 (all unclamped at 16:9 / 21:9)
            Assert.That(SubtitleScale.Effective(1f, 0.5f, 1920, 1080), Is.EqualTo(0.4f).Within(1e-5f));
            Assert.That(SubtitleScale.Effective(1f, 2f, 1920, 1080), Is.EqualTo(1.6f).Within(1e-5f));
            Assert.That(SubtitleScale.Multiplier(1f, 0.5f, 1920, 1080), Is.EqualTo(0.5f).Within(1e-5f));
            Assert.That(SubtitleScale.Multiplier(1f, 2f, 1920, 1080), Is.EqualTo(2f).Within(1e-5f));
            Assert.That(SubtitleScale.Effective(1f, 2f, 2560, 1080), Is.EqualTo(1.6f).Within(1e-5f));
            // Interface 125% -> panel 1.0: 150% -> 1.5, 200% -> 2.0 (right at MaxCombinedScale)
            Assert.That(SubtitleScale.Effective(1.25f, 1.5f, 1920, 1080), Is.EqualTo(1.5f).Within(1e-5f));
            Assert.That(SubtitleScale.Effective(1.25f, 2f, 1920, 1080), Is.EqualTo(2f).Within(1e-5f));
            Assert.That(SubtitleScale.Capped(1.25f, 2f, 1920, 1080), Is.False);
        }

        [Test]
        public void ClampsAtFitCeilingPortraitWidthAndPhysicalFloor()
        {
            // Setting clamp: 50%-200%, invalid -> 100%
            Assert.That(SubtitleScale.Clamp(0.2f), Is.EqualTo(0.5f).Within(1e-6f));
            Assert.That(SubtitleScale.Clamp(3.5f), Is.EqualTo(2f).Within(1e-6f));
            Assert.That(SubtitleScale.Clamp(float.NaN), Is.EqualTo(1f));
            Assert.That(SubtitleScale.Clamp(float.PositiveInfinity), Is.EqualTo(1f));
            Assert.That(SubtitleScale.Clamp(-1f), Is.EqualTo(1f));
            Assert.That(SubtitleScale.Clamp(0f), Is.EqualTo(1f));

            // Interface at its largest (lane B280: the window's top stop, 162% -> panel 1.296 at 16:9) + Subtitle 200%
            // (unclamped 2.59) clamps to MaxCombinedScale (2.0)
            float topPanel = InterfaceScale.Panel(4f, 1920, 1080);
            Assert.That(topPanel, Is.EqualTo(InterfaceScale.Base * 1.62f).Within(1e-4f));
            float maxEff = SubtitleScale.Effective(4f, 2f, 1920, 1080);
            Assert.That(maxEff, Is.EqualTo(SubtitleScale.MaxCombinedScale).Within(1e-4f));
            Assert.That(SubtitleScale.Multiplier(4f, 2f, 1920, 1080),
                Is.EqualTo(SubtitleScale.MaxCombinedScale / topPanel).Within(1e-4f));
            Assert.That(SubtitleScale.Capped(4f, 2f, 1920, 1080), Is.True);
            int shown = SubtitleScale.LargestShownPercent(4f, 1920, 1080);
            Assert.That(shown, Is.EqualTo(154));
            Assert.That(PcMenuSubtitleScaleRow.Label(2f, 4f, 1920, 1080), Is.EqualTo("200% (fits at 154%)"));

            // Portrait width constraint keeps >= MinCharsAcross em-widths
            float portraitCap = SubtitleScale.MaxCombined(1080, 1920);
            Assert.That(portraitCap, Is.LessThan(SubtitleScale.MaxCombinedScale));
            Assert.That(SubtitleScale.Effective(4f, 2f, 1080, 1920), Is.EqualTo(portraitCap).Within(1e-4f));

            // Readability floor: very small panel scale (0.24) + 50% subtitle at 720p keeps >= 8 physical px
            float lowEff = SubtitleScale.EffectiveForPanel(0.24f, 0.5f, 1280, 720);
            Assert.That(lowEff * SubtitleScale.BaseBodyFontSize,
                Is.GreaterThanOrEqualTo(SubtitleScale.MinPhysicalFontPx - 1e-3f));
        }

        [Test]
        public void SmallAndScaledFontSizesSnapToWholePhysicalPixels()
        {
            float pxPerPt = SubtitleScale.PixelsPerPoint(0.8f, 1920, 1080); // 1.2 px/pt
            float smallPt = SubtitleScale.CrispFontSize(22f, 0.5f, pxPerPt);
            float smallPhys = smallPt * pxPerPt;
            Assert.That(smallPhys, Is.EqualTo(Mathf.Round(smallPhys)).Within(1e-4f), "exact whole physical pixels");
            Assert.That(smallPhys, Is.EqualTo(13f).Within(1e-4f));
            float bigPt = SubtitleScale.CrispFontSize(22f, 2f, pxPerPt);
            Assert.That(bigPt * pxPerPt, Is.EqualTo(Mathf.Round(bigPt * pxPerPt)).Within(1e-4f));
            float snapped = SubtitleScale.SnapToPixel(123.37f, pxPerPt);
            Assert.That(snapped * pxPerPt, Is.EqualTo(Mathf.Round(snapped * pxPerPt)).Within(1e-4f));
        }

        [Test]
        public void SliderMappingStopsAndStepsAreSymmetricAroundHundredPercent()
        {
            Assert.That(SubtitleScale.ToPosition(0.5f), Is.EqualTo(0f).Within(1e-5f));
            Assert.That(SubtitleScale.ToPosition(1f), Is.EqualTo(0.5f).Within(1e-5f), "100% sits at the exact middle");
            Assert.That(SubtitleScale.ToPosition(2f), Is.EqualTo(1f).Within(1e-5f));
            foreach (float stop in SubtitleScale.Stops)
                Assert.That(SubtitleScale.SnapPosition(SubtitleScale.ToPosition(stop)), Is.EqualTo(stop).Within(1e-6f));
            Assert.That(SubtitleScale.Step(1f, -1), Is.EqualTo(0.95f).Within(1e-6f));
            Assert.That(SubtitleScale.Step(1f, 1), Is.EqualTo(1.1f).Within(1e-6f));
            Assert.That(SubtitleScale.Step(0.5f, -1), Is.EqualTo(0.5f).Within(1e-6f));
            Assert.That(SubtitleScale.Step(2f, 1), Is.EqualTo(2f).Within(1e-6f));
        }

        [TestCase("50", 0.5f)]
        [TestCase("50%", 0.5f)]
        [TestCase("100", 1f)]
        [TestCase("150", 1.5f)]
        [TestCase("150%", 1.5f)]
        [TestCase("1.5", 1.5f)]
        [TestCase("200%", 2f)]
        [TestCase("300", 2f)]
        [TestCase("10", 0.5f)]
        public void ParsesCommandLinePercentOrFactor(string text, float expected) =>
            Assert.That(SubtitleScale.Parse(text), Is.EqualTo(expected).Within(1e-6f));

        [Test]
        public void SettingsPersistenceAndCommandLineOverrideWork()
        {
            // Old settings file without SubtitleScale defaults to 100%
            File.WriteAllText(Path.Combine(_dir, "settings.json"), "{\"UiScale\":1.0}");
            var loaded = UserSettings.Load(_dir);
            Assert.That(loaded.SubtitleScale, Is.EqualTo(1f).Within(1e-6f));

            // Save and reload 150%
            loaded.SubtitleScale = 1.5f;
            loaded.Save(_dir);
            Assert.That(UserSettings.Load(_dir).SubtitleScale, Is.EqualTo(1.5f).Within(1e-6f));

            // Out-of-range JSON values clamp on load
            File.WriteAllText(Path.Combine(_dir, "settings.json"), "{\"SubtitleScale\":9.0}");
            Assert.That(UserSettings.Load(_dir).SubtitleScale, Is.EqualTo(2f).Within(1e-6f));
            File.WriteAllText(Path.Combine(_dir, "settings.json"), "{\"SubtitleScale\":0.1}");
            Assert.That(UserSettings.Load(_dir).SubtitleScale, Is.EqualTo(0.5f).Within(1e-6f));

            // WithOverrides applies --subtitle-scale without mutating the saved settings object
            var saved = new UserSettings { SubtitleScale = 1f };
            var run = saved.WithOverrides(k => k == "subtitle-scale" ? "160" : null, _ => false);
            Assert.That(run.SubtitleScale, Is.EqualTo(1.6f).Within(1e-6f));
            Assert.That(saved.SubtitleScale, Is.EqualTo(1f).Within(1e-6f));
        }

        [Test]
        public void SubtitleWindowRuleMatchesOnlySubtitlesAndExcludesBoxesAnd2DAlignedLabels()
        {
            // Field/cutscene subtitle (bare, !pitched, !blitz, !borderless)
            Assert.That(MessageView.IsSubtitleWindow(bare: true, pitched: false, blitz: false, pointAnchor: -1, borderless: false), Is.True);
            // Battle subtitle (bare, !pitched, !blitz, !borderless)
            Assert.That(MessageView.IsSubtitleWindow(bare: true, pitched: false, blitz: false, pointAnchor: -1, borderless: false), Is.True);
            // Movie subtitle (even if borderless would fire on window > 0)
            Assert.That(MessageView.IsSubtitleWindow(bare: true, pitched: false, blitz: false, pointAnchor: -1, borderless: true, movie: true), Is.True);
            // Plated dialogue box, choices, tutorials, scout list: not bare -> not scaled
            Assert.That(MessageView.IsSubtitleWindow(bare: false, pitched: false, blitz: false, pointAnchor: -1, borderless: false), Is.False);
            // Blitzball pitched encounter log -> not scaled
            Assert.That(MessageView.IsSubtitleWindow(bare: true, pitched: true, blitz: true, pointAnchor: 4, borderless: false), Is.False);
            // Blitzball stat-row corner-anchored name tags -> not scaled
            Assert.That(MessageView.IsSubtitleWindow(bare: true, pitched: false, blitz: true, pointAnchor: 3, borderless: false), Is.False);
            // Non-movie route-map borderless label -> not scaled
            Assert.That(MessageView.IsSubtitleWindow(bare: true, pitched: false, blitz: false, pointAnchor: -1, borderless: true, movie: false), Is.False);
        }

        [Test]
        public void MessageViewScalesBareSubtitlesLiveAndLeavesNonSubtitleWindowsUnchanged()
        {
            SubtitleScale.ScreenSizeForTest = new Vector2Int(1920, 1080);
            _host = new GameObject("Subtitle scale view test");
            var ui = _host.AddComponent<Ui>();
            var view = new MessageView(new VisualElement(), ui);

            // At 100%: no inline font override, exact USS defaults
            UserSettings.Current.UiScale = 1f;
            UserSettings.Current.SubtitleScale = 1f;
            view.ShowForTest("Sample subtitle line.", 256, 448, bare: true);
            Assert.That(view.IsSubtitleForTest(15), Is.True);
            Assert.That(view.HasInlineFontSizeForTest(15), Is.False, "100% leaves USS untouched");
            Assert.That(view.BodyFontSizeForTest(15), Is.EqualTo(22f));
            Assert.That(view.FillFontSizeForTest(15), Is.EqualTo(22f));
            Assert.That(view.BandOutsetForTest(15), Is.EqualTo(new Vector2(MessageView.BandOutsetX, MessageView.BandOutsetY)));

            // Live change to 200%: body, fill, speaker and band all grow without reload (1080p: 53 px / 1.2 = 44.167 pt)
            UserSettings.Current.SubtitleScale = 2f;
            view.SyncSubtitleScale();
            Assert.That(view.HasInlineFontSizeForTest(15), Is.True);
            Assert.That(view.BodyFontSizeForTest(15), Is.EqualTo(53f / 1.2f).Within(1e-3f));
            Assert.That(view.FillFontSizeForTest(15), Is.EqualTo(view.BodyFontSizeForTest(15)).Within(1e-4f), "stroke and fill match");
            Assert.That(view.SpeakerFontSizeForTest(15), Is.EqualTo(38f / 1.2f).Within(1e-3f));
            Assert.That(view.BandOutsetForTest(15), Is.EqualTo(new Vector2(80f, 64f)));

            // Live change to 50% via Tick(): shrinks cleanly (1080p: 13 px / 1.2 = 10.833 pt) and band stays >= BandFeather
            UserSettings.Current.SubtitleScale = 0.5f;
            view.Tick(1f / 60f);
            Assert.That(view.BodyFontSizeForTest(15), Is.EqualTo(13f / 1.2f).Within(1e-3f));
            Assert.That(view.FillFontSizeForTest(15), Is.EqualTo(view.BodyFontSizeForTest(15)).Within(1e-4f));
            Assert.That(view.BandOutsetForTest(15).x, Is.GreaterThanOrEqualTo(MessageView.BandFeather));
            Assert.That(view.BandOutsetForTest(15).y, Is.GreaterThanOrEqualTo(MessageView.BandFeather));

            // Non-subtitle plated window (reusing window 15) must NOT scale and must reset inline overrides
            UserSettings.Current.SubtitleScale = 2f;
            view.ShowForTest("A framed choice or tutorial box.", 256, 448, bare: false);
            Assert.That(view.IsSubtitleForTest(15), Is.False);
            Assert.That(view.HasInlineFontSizeForTest(15), Is.False, "non-subtitle keeps default size");
            Assert.That(view.BodyFontSizeForTest(15), Is.EqualTo(22f));
            Assert.That(view.BandOutsetForTest(15), Is.EqualTo(new Vector2(MessageView.BandOutsetX, MessageView.BandOutsetY)));
        }

        [Test]
        public void ClearLeftObstacleKeepsSubtitlesOffSkipFmvButton()
        {
            var view = new Vector2(985f, 554f);
            var skipFmv = new Rect(24f, 490f, 120f, 40f);
            // Centered subtitle that already clears Skip FMV stays centered
            var centered = new Vector2(180f, 470f);
            var untouched = MessageView.ClearLeftObstacle(view, new Vector2(600f, 60f), centered, skipFmv, out float maxUn);
            Assert.That(untouched, Is.EqualTo(centered));
            Assert.That(float.IsPositiveInfinity(maxUn), Is.True);
            // Wide/left subtitle overlapping Skip FMV shifts right of skipFmv.xMax + gap and wraps inside remaining room
            var overlapping = new Vector2(60f, 470f);
            var cleared = MessageView.ClearLeftObstacle(view, new Vector2(860f, 60f), overlapping, skipFmv, out float maxCleared);
            Assert.That(cleared.x, Is.GreaterThanOrEqualTo(skipFmv.xMax + MessageView.PartyClearanceGap - 0.01f));
            Assert.That(maxCleared, Is.EqualTo(view.x - MessageView.EdgeMargin - (skipFmv.xMax + MessageView.PartyClearanceGap)).Within(0.01f));
        }

        [Test]
        public void SettingsRowStepsDragsResetsAndLocksOnCommandLineOverride()
        {
            UserSettings.Current.UiScale = 1f;
            UserSettings.Current.SubtitleScale = 1f;
            _host = new GameObject("Subtitle settings row test");
            var ui = _host.AddComponent<Ui>();
            _pause = new PauseView(new VisualElement(), ui);
            _pause.OpenForTest();
            var options = _pause.Options;
            options.SuppressSaveForTest = true;
            options.Show(null, null);

            var row = options.SubtitleScaleRowForTest;
            Assert.That(row, Is.Not.Null);
            Assert.That(row.Root.Q<Slider>(), Is.Not.Null);
            Assert.That(options.TryRowTextForTest(OptionsPanel.InterfacePage, "Subtitle size", out string text), Is.True);
            Assert.That(text, Is.EqualTo("100%"));
            Assert.That(options.TryRowEnabledForTest(OptionsPanel.InterfacePage, "Subtitle size", out bool enabled, out bool greyed), Is.True);
            Assert.That(enabled, Is.True);
            Assert.That(greyed, Is.False);

            // Step down and up
            Assert.That(options.FocusAndStepRowForTest(OptionsPanel.InterfacePage, "Subtitle size", -1), Is.True);
            Assert.That(UserSettings.Current.SubtitleScale, Is.EqualTo(0.95f).Within(1e-6f));
            Assert.That(row.ValueText, Is.EqualTo("95%"));
            row.Dragged(1f);
            Assert.That(UserSettings.Current.SubtitleScale, Is.EqualTo(2f).Within(1e-6f));
            Assert.That(row.ValueText, Is.EqualTo("200%"));

            // Reset returns to 100%
            row.Reset();
            Assert.That(UserSettings.Current.SubtitleScale, Is.EqualTo(1f).Within(1e-6f));
            Assert.That(row.ValueText, Is.EqualTo("100%"));

            // confirm on the row (Enter, the pad's South) resets to 100% as well (lane B280's Confirm dispatch)
            row.Dragged(1f);
            Assert.That(options.ConfirmRowForTest(OptionsPanel.InterfacePage, "Subtitle size"), Is.True);
            Assert.That(UserSettings.Current.SubtitleScale, Is.EqualTo(1f).Within(1e-6f), "confirm resets to 100%");
            Assert.That(row.ValueText, Is.EqualTo("100%"));

            // Command-line override greys and locks the row and leaves saved setting untouched
            _pause.Dispose(); _pause = null;
            UserSettings.Current.SubtitleScale = 1f;
            SubtitleScale.CliOverrideForTest = 1.5f;
            _pause = new PauseView(new VisualElement(), ui);
            _pause.OpenForTest();
            options = _pause.Options;
            options.SuppressSaveForTest = true;
            options.Show(null, null);

            Assert.That(options.TryRowTextForTest(OptionsPanel.InterfacePage, "Subtitle size", out string pinnedText), Is.True);
            Assert.That(pinnedText, Does.Contain("150%").And.Contain("(command line)"));
            Assert.That(options.TryRowEnabledForTest(OptionsPanel.InterfacePage, "Subtitle size", out bool pinnedEn, out bool pinnedGrey), Is.True);
            Assert.That(pinnedEn, Is.False);
            Assert.That(pinnedGrey, Is.True);
            options.SubtitleScaleRowForTest.Step(1);
            options.SubtitleScaleRowForTest.Dragged(0f);
            options.SubtitleScaleRowForTest.Reset();
            Assert.That(UserSettings.Current.SubtitleScale, Is.EqualTo(1f).Within(1e-6f), "CLI override never mutates saved setting");
        }

        [Test]
        public void SteadyFramesWithScaledSubtitlesAllocateZeroBytes()
        {
            long before = AllocCounter.TotalBytes();
            if (before < 0) Assert.Ignore(AllocCounter.NotMeasurable);
            _host = new GameObject("Subtitle scale alloc test");
            var ui = _host.AddComponent<Ui>();
            var view = new MessageView(new VisualElement(), ui);
            view.ShowForTest("Sample subtitle line.", 256, 448, bare: true);
            foreach (float scale in new[] { 0.5f, 1f, 2f })
            {
                UserSettings.Current.SubtitleScale = scale;
                for (int i = 0; i < 4; i++) view.Tick(1f / 60f); // settle
                long best = long.MaxValue;
                for (int attempt = 0; attempt < 2 && best > 0; attempt++)
                {
                    before = AllocCounter.TotalBytes();
                    for (int i = 0; i < 240; i++) view.Tick(1f / 60f);
                    best = Math.Min(best, AllocCounter.Since(before));
                }
                Assert.That(best, Is.EqualTo(0L), $"scale {scale}: 240 steady frames");
            }
        }
    }
}
