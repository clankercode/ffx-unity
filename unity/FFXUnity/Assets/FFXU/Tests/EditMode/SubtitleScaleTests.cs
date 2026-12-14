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
        public void TheDefaultIsOneFortyAndIsAMultiplierOnTopOfInterfaceScaleLikeAnyOtherSize()
        {
            // Lane B322: the default setting and 100% are no longer the same value.
            Assert.That(SubtitleScale.Default, Is.EqualTo(1.4f));
            Assert.That(new UserSettings().SubtitleScale, Is.EqualTo(1.4f), "new settings start at 140%");
            Assert.That(new UserSettings().SubtitleScaleVersion, Is.EqualTo(1));
            Assert.That(SubtitleScale.IsDefault(1.4f), Is.True);
            Assert.That(SubtitleScale.IsDefault(1f), Is.False, "100% is a size of its own now");
            Assert.That(SubtitleScale.IsUnscaled(1f), Is.True);
            Assert.That(SubtitleScale.IsUnscaled(1.4f), Is.False, "the default is a scaled size");
            Assert.That(SubtitleScale.IsDefault(float.NaN), Is.True, "an invalid value gives the default (Clamp)");
            Assert.That(SubtitleScale.IsUnscaled(float.NaN), Is.False);

            // The default takes the same path as any other size: Interface scale x 1.4, unclamped where that fits.
            foreach (var (w, h) in new[] { (1280, 720), (1920, 1080), (2560, 1080), (3440, 1440), (1024, 768), (3840, 2160) })
            {
                float panel = InterfaceScale.Panel(1f, w, h);
                Assert.That(SubtitleScale.Effective(1f, SubtitleScale.Default, w, h), Is.EqualTo(panel * 1.4f).Within(1e-5f), $"{w}x{h}");
                Assert.That(SubtitleScale.Multiplier(1f, SubtitleScale.Default, w, h), Is.EqualTo(1.4f).Within(1e-5f), $"{w}x{h}");
                Assert.That(SubtitleScale.Capped(1f, SubtitleScale.Default, w, h), Is.False, $"{w}x{h}: the default fits");
            }
            // At the largest Interface scale (162% -> panel 1.296) the default still fits under the 2.0 ceiling on 16:9.
            float topPanel = InterfaceScale.Panel(4f, 1920, 1080);
            Assert.That(topPanel * 1.4f, Is.LessThan(SubtitleScale.MaxCombinedScale));
            Assert.That(SubtitleScale.Effective(4f, SubtitleScale.Default, 1920, 1080), Is.EqualTo(topPanel * 1.4f).Within(1e-5f));
            Assert.That(SubtitleScale.Capped(4f, SubtitleScale.Default, 1920, 1080), Is.False);
            Assert.That(PcMenuSubtitleScaleRow.Label(SubtitleScale.Default, 4f, 1920, 1080), Is.EqualTo("140%"));

            // 100% chosen by hand is exactly what it was: the multiplier is 1 and nothing is capped.
            Assert.That(SubtitleScale.Multiplier(1f, SubtitleScale.Unscaled, 1920, 1080), Is.EqualTo(1f).Within(1e-6f));
            Assert.That(SubtitleScale.Multiplier(4f, SubtitleScale.Unscaled, 1080, 1920), Is.EqualTo(1f).Within(1e-6f));
            Assert.That(PcMenuSubtitleScaleRow.Label(SubtitleScale.Unscaled, 1f, 1920, 1080), Is.EqualTo("100%"));
        }

        [Test]
        public void TheDefaultSizesTheWindowThroughTheInlineStyleOnce()
        {
            // 140% is not 100%: it sizes the window through the inline style (written on a change, never per frame),
            // exactly as 150% or 200% do.
            SubtitleScale.ScreenSizeForTest = new Vector2Int(1920, 1080);
            _host = new GameObject("Subtitle default view test");
            var ui = _host.AddComponent<Ui>();
            var view = new MessageView(new VisualElement(), ui);
            UserSettings.ResetForTest(); // the saved setting is the default
            Assert.That(UserSettings.Current.SubtitleScale, Is.EqualTo(SubtitleScale.Default));
            UserSettings.Current.UiScale = 1f;
            view.ShowForTest("Sample subtitle line.", 256, 448, bare: true);
            Assert.That(view.IsSubtitleForTest(15), Is.True);
            Assert.That(view.HasInlineFontSizeForTest(15), Is.True, "the default overrides the USS size");
            // 1080p: 22 pt x 1.4 x 1.2 px/pt = 36.96 px, snapped to 37 px = 30.833 pt
            Assert.That(view.BodyFontSizeForTest(15), Is.EqualTo(37f / 1.2f).Within(1e-3f));
            Assert.That(view.FillFontSizeForTest(15), Is.EqualTo(view.BodyFontSizeForTest(15)).Within(1e-4f), "stroke and fill match");
            // the band's outset grows with the text: 40 x 1.4 = 56, 32 x 1.4 = 44.8 -> 45
            Assert.That(view.BandOutsetForTest(15), Is.EqualTo(new Vector2(56f, 45f)));

            // 100% picked from the row clears the inline style again: the USS defaults draw it, as before
            UserSettings.Current.SubtitleScale = SubtitleScale.Unscaled;
            view.SyncSubtitleScale();
            Assert.That(view.HasInlineFontSizeForTest(15), Is.False, "100% leaves USS untouched");
            Assert.That(view.BodyFontSizeForTest(15), Is.EqualTo(22f));
            Assert.That(view.BandOutsetForTest(15), Is.EqualTo(new Vector2(MessageView.BandOutsetX, MessageView.BandOutsetY)));
        }

        [Test]
        public void TheSubtitlesMultiplierIsWorkedOutWhenAnInputChangesAndOnlyComparedPerFrame()
        {
            // Lane B322: MessageView asks for the pair every frame and for every window the game updates; with the
            // default at 140% that pair comes from the fit clamp, so it is cached on its four inputs.
            SubtitleScale.ScreenSizeForTest = new Vector2Int(1920, 1080);
            _host = new GameObject("Subtitle multiplier cache test");
            var ui = _host.AddComponent<Ui>();
            var view = new MessageView(new VisualElement(), ui);
            var screens = new[] { new Vector2Int(1920, 1080), new Vector2Int(1024, 768), new Vector2Int(1080, 1920) };
            var layouts = new[] { UiLayout.FullWidth, UiLayout.Box21x9, UiLayout.Box16x9 };
            foreach (float uiScale in new[] { 1f, 1.25f, 4f })
            {
                UserSettings.Current.UiScale = uiScale;
                foreach (float setting in new[] { SubtitleScale.Default, SubtitleScale.Unscaled, 2f, 0.5f })
                {
                    UserSettings.Current.SubtitleScale = setting;
                    foreach (var screen in screens)
                    {
                        SubtitleScale.ScreenSizeForTest = screen;
                        foreach (var layout in layouts)
                        {
                            SafeArea.SetLayout(layout);
                            var now = view.SubtitleScaleNowForTest();
                            float panel = ui.CurrentPanelScale;
                            Assert.That(now.Multiplier,
                                Is.EqualTo(SubtitleScale.MultiplierForPanel(panel, setting, screen.x, screen.y)).Within(1e-6f),
                                $"ui={uiScale} sub={setting} {screen.x}x{screen.y} {layout}");
                            Assert.That(now.PxPerPt,
                                Is.EqualTo(SubtitleScale.PixelsPerPoint(panel, screen.x, screen.y)).Within(1e-6f));
                            // Nothing changed in between: the same pair comes back
                            Assert.That(view.SubtitleScaleNowForTest(), Is.EqualTo(now));
                        }
                    }
                }
            }
            SafeArea.SetLayout(UiLayout.FullWidth);
            // A command-line pin is an input like the others
            SubtitleScale.ScreenSizeForTest = screens[0];
            SubtitleScale.CliOverrideForTest = 1.6f;
            Assert.That(view.SubtitleScaleNowForTest().Multiplier,
                Is.EqualTo(SubtitleScale.MultiplierForPanel(ui.CurrentPanelScale, 1.6f, 1920, 1080)).Within(1e-6f));
        }

        [Test]
        public void ClampsAtFitCeilingPortraitWidthAndPhysicalFloor()
        {
            // Setting clamp: 50%-200%, invalid -> the default (lane B322: 140%, as any other setting falls back to its default)
            Assert.That(SubtitleScale.Clamp(0.2f), Is.EqualTo(0.5f).Within(1e-6f));
            Assert.That(SubtitleScale.Clamp(3.5f), Is.EqualTo(2f).Within(1e-6f));
            foreach (float bad in new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity, -1f, 0f })
                Assert.That(SubtitleScale.Clamp(bad), Is.EqualTo(SubtitleScale.Default), $"clamp of {bad}");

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
            // A settings file from before lane B282 (no SubtitleScale field) gets the default, 140% (lane B322)
            File.WriteAllText(Path.Combine(_dir, "settings.json"), "{\"UiScale\":1.0}");
            var loaded = UserSettings.Load(_dir);
            Assert.That(loaded.SubtitleScale, Is.EqualTo(SubtitleScale.Default).Within(1e-6f));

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
            // With no --subtitle-scale the run uses the saved size, the default for a new settings object
            Assert.That(new UserSettings().WithOverrides(_ => null, _ => false).SubtitleScale, Is.EqualTo(SubtitleScale.Default));
            Assert.That(SubtitleScale.Parse("140"), Is.EqualTo(1.4f), "--subtitle-scale=140 parses to the default");
        }

        [Test]
        public void SavedSettingsStillAtTheOldDefaultMoveToOneFortyOnce()
        {
            // Lane B322: every file saved since B282 holds 100% (the old default), so a file without the version
            // field that still holds it gets 140% once; a size the player picked stays; 100% chosen afterwards stays.
            string path = Path.Combine(_dir, "settings.json");
            File.WriteAllText(path, "{\"UiScale\":1.0,\"SubtitleScale\":1.0}");
            var moved = UserSettings.Load(_dir);
            Assert.That(moved.SubtitleScale, Is.EqualTo(SubtitleScale.Default).Within(1e-6f), "the old default moves once");
            Assert.That(moved.SubtitleScaleVersion, Is.EqualTo(1));

            // The move is saved with the settings (JsonUtility writes 1.4f as 1.399999976158142, which reads back as
            // 1.4f), and the saved file loads back without moving anything again
            moved.Save(_dir);
            string saved = File.ReadAllText(path);
            Assert.That(saved, Does.Contain("\"SubtitleScaleVersion\": 1"));
            Assert.That(JsonUtility.FromJson<UserSettings>(saved).SubtitleScale, Is.EqualTo(SubtitleScale.Default).Within(1e-6f));
            Assert.That(UserSettings.Load(_dir).SubtitleScale, Is.EqualTo(SubtitleScale.Default).Within(1e-6f));

            // 100% picked again after the move is the player's: it survives save and load (the file says version 1)
            var again = UserSettings.Load(_dir);
            again.SubtitleScale = SubtitleScale.Unscaled;
            again.Save(_dir);
            Assert.That(UserSettings.Load(_dir).SubtitleScale, Is.EqualTo(1f).Within(1e-6f), "100% chosen again stays");
            UserSettings.Load(_dir).Save(_dir);
            Assert.That(UserSettings.Load(_dir).SubtitleScale, Is.EqualTo(1f).Within(1e-6f), "and stays through the next save");

            // A file the current build writes at 100% (version 1) is never moved
            File.WriteAllText(path, "{\"SubtitleScale\":1.0,\"SubtitleScaleVersion\":1}");
            Assert.That(UserSettings.Load(_dir).SubtitleScale, Is.EqualTo(1f).Within(1e-6f));

            // Any other size in an old file was the player's pick and stays where it was
            foreach (float pick in new[] { 0.5f, 0.95f, 1.5f, 2f })
            {
                File.WriteAllText(path, "{\"SubtitleScale\":" + pick.ToString(System.Globalization.CultureInfo.InvariantCulture) + "}");
                var kept = UserSettings.Load(_dir);
                Assert.That(kept.SubtitleScale, Is.EqualTo(pick).Within(1e-6f), $"pick {pick}");
                Assert.That(kept.SubtitleScaleVersion, Is.EqualTo(1));
            }

            // The other one-time moves in the same load still run (a file from before B63 and the FSR 3 default)
            File.WriteAllText(path, "{\"SubtitleScale\":1.0,\"AntiAliasing\":0}");
            var all = UserSettings.Load(_dir);
            Assert.That(all.SubtitleScale, Is.EqualTo(SubtitleScale.Default).Within(1e-6f));
            Assert.That(all.AntiAliasingVersion, Is.EqualTo(1));
            Assert.That(all.MovieFrameGen, Is.True);
            Assert.That(all.MovieFrameGenVersion, Is.EqualTo(1));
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
        public void ANewSettingsFileShowsOneFortyOnTheRowWithAnIdleReset()
        {
            // Lane B322: a fresh install (no saved size) opens Settings on 140%; the slider's own stops lead there
            UserSettings.ResetForTest();
            Assert.That(Paths.IsTemporary(Paths.Data), Is.True, "the test runs on a temporary data folder");
            Assert.That(UserSettings.Current.SubtitleScale, Is.EqualTo(SubtitleScale.Default).Within(1e-6f));
            UserSettings.Current.UiScale = 1f;
            _host = new GameObject("Subtitle fresh settings row test");
            var ui = _host.AddComponent<Ui>();
            _pause = new PauseView(new VisualElement(), ui);
            _pause.OpenForTest();
            var options = _pause.Options;
            options.SuppressSaveForTest = true;
            options.Show(null, null);
            Assert.That(options.TryRowTextForTest(OptionsPanel.InterfacePage, "Subtitle size", out string text), Is.True);
            Assert.That(text, Is.EqualTo("140%"));
            Assert.That(options.SubtitleScaleRowForTest.ResetEnabledForTest, Is.False, "at the default Reset has nothing to do");

            // Left and Right step the same stops as before: 130% below the default, 150% two stops above
            Assert.That(options.FocusAndStepRowForTest(OptionsPanel.InterfacePage, "Subtitle size", -1), Is.True);
            Assert.That(UserSettings.Current.SubtitleScale, Is.EqualTo(1.3f).Within(1e-6f));
            Assert.That(options.SubtitleScaleRowForTest.ValueText, Is.EqualTo("130%"));
            Assert.That(options.SubtitleScaleRowForTest.ResetEnabledForTest, Is.True);
            Assert.That(options.FocusAndStepRowForTest(OptionsPanel.InterfacePage, "Subtitle size", 1), Is.True);
            Assert.That(UserSettings.Current.SubtitleScale, Is.EqualTo(SubtitleScale.Default).Within(1e-6f), "140% is a stop");
            Assert.That(options.SubtitleScaleRowForTest.ResetEnabledForTest, Is.False);
            Assert.That(options.FocusAndStepRowForTest(OptionsPanel.InterfacePage, "Subtitle size", 1), Is.True);
            Assert.That(UserSettings.Current.SubtitleScale, Is.EqualTo(1.5f).Within(1e-6f));
            Assert.That(options.SubtitleScaleRowForTest.ValueText, Is.EqualTo("150%"));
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
            Assert.That(row.ResetEnabledForTest, Is.True, "100% is no longer the default: Reset has work to do (lane B322)");

            // Step down and up
            Assert.That(options.FocusAndStepRowForTest(OptionsPanel.InterfacePage, "Subtitle size", -1), Is.True);
            Assert.That(UserSettings.Current.SubtitleScale, Is.EqualTo(0.95f).Within(1e-6f));
            Assert.That(row.ValueText, Is.EqualTo("95%"));
            row.Dragged(1f);
            Assert.That(UserSettings.Current.SubtitleScale, Is.EqualTo(2f).Within(1e-6f));
            Assert.That(row.ValueText, Is.EqualTo("200%"));

            // Reset returns to the default, 140% (lane B322; 100% before), where the button goes idle
            row.Reset();
            Assert.That(UserSettings.Current.SubtitleScale, Is.EqualTo(SubtitleScale.Default).Within(1e-6f));
            Assert.That(row.ValueText, Is.EqualTo("140%"));
            Assert.That(row.ResetEnabledForTest, Is.False, "nothing to reset at the default");

            // confirm on the row (Enter, the pad's South) resets to 140% as well (lane B280's Confirm dispatch)
            row.Dragged(1f);
            Assert.That(options.ConfirmRowForTest(OptionsPanel.InterfacePage, "Subtitle size"), Is.True);
            Assert.That(UserSettings.Current.SubtitleScale, Is.EqualTo(SubtitleScale.Default).Within(1e-6f), "confirm resets to the default");
            Assert.That(row.ValueText, Is.EqualTo("140%"));

            // 100% picked by hand is kept: the slider's exact middle, and Reset lights up again
            row.Dragged(SubtitleScale.ToPosition(SubtitleScale.Unscaled));
            Assert.That(UserSettings.Current.SubtitleScale, Is.EqualTo(1f).Within(1e-6f));
            Assert.That(row.ValueText, Is.EqualTo("100%"));
            Assert.That(row.ResetEnabledForTest, Is.True);
            row.Dragged(SubtitleScale.ToPosition(SubtitleScale.Default));
            Assert.That(UserSettings.Current.SubtitleScale, Is.EqualTo(SubtitleScale.Default).Within(1e-6f), "140% is a slider stop");
            Assert.That(row.ResetEnabledForTest, Is.False);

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
            // the default (140%, lane B322) included: a scaled size allocates no more per frame than 100%
            foreach (float scale in new[] { 0.5f, 1f, SubtitleScale.Default, 2f })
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
