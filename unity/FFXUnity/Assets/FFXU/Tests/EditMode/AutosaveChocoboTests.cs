using System;
using System.IO;
using FFXU.Runtime;
using FFXU.Runtime.UI;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Tests.EditMode
{
    public sealed class AutosaveChocoboTests
    {
        private string _dir;

        [SetUp]
        public void SetUp()
        {
            _dir = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "ffxu-autosave-" + Guid.NewGuid().ToString("N"))).FullName;
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(_dir)) Directory.Delete(_dir, true);
        }

        [Test]
        public void ShowHideAndFadeTimingFollowFixedClock()
        {
            var clock = new AutosaveIndicatorClock();

            // Hidden when no autosave is active.
            clock.Step(5.0, 0.0, true, out bool vis, out float alpha, out int frame);
            Assert.That(vis, Is.False);
            Assert.That(alpha, Is.EqualTo(0f));
            Assert.That(frame, Is.EqualTo(0));

            // Autosave begins at t = 10.0 for 3.0 s (until = 13.0).
            const double start = 10.0;
            const double until = 13.0;

            clock.Step(start, until, true, out vis, out alpha, out frame);
            Assert.That(vis, Is.True);
            Assert.That(alpha, Is.EqualTo(0f).Within(1e-4f));
            Assert.That(frame, Is.EqualTo(0));

            // Halfway through 0.2 s fade-in.
            clock.Step(start + 0.1, until, true, out vis, out alpha, out _);
            Assert.That(vis, Is.True);
            Assert.That(alpha, Is.EqualTo(0.5f).Within(1e-4f));

            // Fully visible after 0.2 s.
            clock.Step(start + 0.2, until, true, out vis, out alpha, out _);
            Assert.That(vis, Is.True);
            Assert.That(alpha, Is.EqualTo(1f).Within(1e-4f));

            // Steady plateau until 0.2 s before end.
            clock.Step(until - 0.2, until, true, out vis, out alpha, out _);
            Assert.That(vis, Is.True);
            Assert.That(alpha, Is.EqualTo(1f).Within(1e-4f));

            // Halfway through 0.2 s fade-out.
            clock.Step(until - 0.1, until, true, out vis, out alpha, out _);
            Assert.That(vis, Is.True);
            Assert.That(alpha, Is.EqualTo(0.5f).Within(1e-4f));

            // Hidden right at autosaveUntil.
            clock.Step(until, until, true, out vis, out alpha, out _);
            Assert.That(vis, Is.False);
            Assert.That(alpha, Is.EqualTo(0f));

            // Re-trigger during fade-out ramps smoothly back up instead of snapping to 1.
            clock.Step(20.0, 23.0, true, out _, out _, out _);
            clock.Step(22.9, 23.0, true, out vis, out alpha, out _);
            Assert.That(vis, Is.True);
            Assert.That(alpha, Is.EqualTo(0.5f).Within(1e-4f));
            clock.Step(22.92, 25.92, true, out vis, out alpha, out _);
            Assert.That(vis, Is.True);
            Assert.That(alpha, Is.LessThan(0.9f), "re-extension during fade-out ramps smoothly rather than popping to 1");
            clock.Step(23.15, 25.92, true, out vis, out alpha, out _);
            Assert.That(vis, Is.True);
            Assert.That(alpha, Is.EqualTo(1f).Within(1e-4f));

            // Disabling mid-show hides immediately.
            clock.Step(23.2, 25.92, false, out vis, out alpha, out _);
            Assert.That(vis, Is.False);
            Assert.That(alpha, Is.EqualTo(0f));
        }

        [Test]
        public void RunCycleFrameAdvancesFromRealTimeRegardlessOfFrameRate()
        {
            Assert.That(AutosaveIndicatorClock.FrameCount, Is.InRange(6, 10));
            Assert.That(AutosaveIndicatorClock.FrameAt(-1.0), Is.EqualTo(0));
            Assert.That(AutosaveIndicatorClock.FrameAt(double.NaN), Is.EqualTo(0));
            Assert.That(AutosaveIndicatorClock.FrameAt(double.PositiveInfinity), Is.EqualTo(0));

            double framePeriod = 1.0 / AutosaveIndicatorClock.FramesPerSecond;
            for (int expected = 0; expected < AutosaveIndicatorClock.FrameCount; expected++)
            {
                double t = (expected + 0.5) * framePeriod;
                Assert.That(AutosaveIndicatorClock.FrameAt(t), Is.EqualTo(expected), $"at t={t:F4}s");
            }

            // Wraps seamlessly after one full cycle.
            double cycleSeconds = AutosaveIndicatorClock.FrameCount / AutosaveIndicatorClock.FramesPerSecond;
            Assert.That(AutosaveIndicatorClock.FrameAt(cycleSeconds + 0.001), Is.EqualTo(0));

            // 30 fps vs 144 fps reach the exact same frame at the same real-time timestamp.
            var slowClock = new AutosaveIndicatorClock();
            var fastClock = new AutosaveIndicatorClock();
            const double t0 = 100.0;
            const double until = 103.0;
            const double target = 101.25;

            for (double t = t0; t <= target + 1e-9; t += 1.0 / 30.0)
                slowClock.Step(Math.Min(t, target), until, true, out _, out _, out _);
            for (double t = t0; t <= target + 1e-9; t += 1.0 / 144.0)
                fastClock.Step(Math.Min(t, target), until, true, out _, out _, out _);

            Assert.That(slowClock.Frame, Is.EqualTo(fastClock.Frame));
            Assert.That(slowClock.Frame, Is.EqualTo(AutosaveIndicatorClock.FrameAt(target - t0)));
        }

        [Test]
        public void SettingLoadsSavesClampsAndSupportsCommandLineOverride()
        {
            // Default is Chocobo (0).
            var fresh = UserSettings.Load(_dir);
            Assert.That(fresh.AutosaveIndicator, Is.EqualTo((int)AutosaveIndicatorMode.Chocobo));

            // Old settings.json without the field defaults to Chocobo.
            File.WriteAllText(Path.Combine(_dir, "settings.json"), "{\"Speed\":1}");
            Assert.That(UserSettings.Load(_dir).AutosaveIndicator, Is.EqualTo((int)AutosaveIndicatorMode.Chocobo));

            // Round-trip every valid mode.
            foreach (AutosaveIndicatorMode mode in new[] { AutosaveIndicatorMode.Chocobo, AutosaveIndicatorMode.Text, AutosaveIndicatorMode.Off })
            {
                var s = UserSettings.Load(_dir);
                s.AutosaveIndicator = (int)mode;
                s.Save(_dir);
                Assert.That(UserSettings.Load(_dir).AutosaveIndicator, Is.EqualTo((int)mode));
            }

            // Out-of-range values clamp back to Chocobo.
            File.WriteAllText(Path.Combine(_dir, "settings.json"), "{\"AutosaveIndicator\":99}");
            Assert.That(UserSettings.Load(_dir).AutosaveIndicator, Is.EqualTo((int)AutosaveIndicatorMode.Chocobo));
            File.WriteAllText(Path.Combine(_dir, "settings.json"), "{\"AutosaveIndicator\":-5}");
            Assert.That(UserSettings.Load(_dir).AutosaveIndicator, Is.EqualTo((int)AutosaveIndicatorMode.Chocobo));

            // Command-line override does not mutate saved settings.
            var saved = UserSettings.Load(_dir);
            saved.AutosaveIndicator = (int)AutosaveIndicatorMode.Chocobo;
            var textRun = saved.WithOverrides(name => name == "autosave-indicator" ? "text" : null, _ => false);
            var offRun = saved.WithOverrides(name => name == "autosave-indicator" ? "off" : null, _ => false);
            Assert.That(textRun.AutosaveIndicator, Is.EqualTo((int)AutosaveIndicatorMode.Text));
            Assert.That(offRun.AutosaveIndicator, Is.EqualTo((int)AutosaveIndicatorMode.Off));
            Assert.That(saved.AutosaveIndicator, Is.EqualTo((int)AutosaveIndicatorMode.Chocobo));
        }

        [Test]
        public void ModesSwitchCleanlyAndStayInsideSafeArea()
        {
            var root = new VisualElement();
            var safe = SafeArea.Create(root);
            using var indicator = new AutosaveChocobo(root);

            Assert.That(indicator.Root.parent, Is.SameAs(safe), "must stay inside Ui.Safe(root) like the old label");
            Assert.That(indicator.Root.style.display.value, Is.EqualTo(DisplayStyle.None));

            // Chocobo mode shows sprite row, hides text panel.
            AutosaveChocobo.ModeOverrideForTest = AutosaveIndicatorMode.Chocobo;
            indicator.Tick(10.0, 13.0);
            indicator.Tick(10.3, 13.0);
            Assert.That(indicator.Visible, Is.True);
            Assert.That(indicator.FullyVisible, Is.True);
            Assert.That(indicator.Root.style.display.value, Is.EqualTo(DisplayStyle.Flex));
            Assert.That(indicator.Root.Q("autosave-chocobo").style.display.value, Is.EqualTo(DisplayStyle.Flex));
            Assert.That(indicator.Root.Q("autosave-text").style.display.value, Is.EqualTo(DisplayStyle.None));

            // Text mode shows text panel ("Autosaving…"), hides chocobo row.
            AutosaveChocobo.ModeOverrideForTest = AutosaveIndicatorMode.Text;
            indicator.Tick(10.4, 13.0);
            Assert.That(indicator.Root.Q("autosave-chocobo").style.display.value, Is.EqualTo(DisplayStyle.None));
            Assert.That(indicator.Root.Q("autosave-text").style.display.value, Is.EqualTo(DisplayStyle.Flex));

            // Off mode hides host immediately.
            AutosaveChocobo.ModeOverrideForTest = AutosaveIndicatorMode.Off;
            indicator.Tick(10.5, 13.0);
            Assert.That(indicator.Visible, Is.False);
            Assert.That(indicator.Root.style.display.value, Is.EqualTo(DisplayStyle.None));
        }

        [Test]
        public void NextShowStartsTransparentAfterAHideAtFullOpacity()
        {
            // review: Off (or an end while the Esc menu held the tick) hides the indicator at full opacity; the next
            // autosave's first frame must be transparent, not one full-opacity frame before the fade-in.
            var root = new VisualElement();
            SafeArea.Create(root);
            using var indicator = new AutosaveChocobo(root);
            AutosaveChocobo.ModeOverrideForTest = AutosaveIndicatorMode.Chocobo;
            indicator.Tick(10.0, 13.0);
            indicator.Tick(10.5, 13.0);
            Assert.That(indicator.Root.style.opacity.value, Is.EqualTo(1f).Within(1e-4f));

            AutosaveChocobo.ModeOverrideForTest = AutosaveIndicatorMode.Off;
            indicator.Tick(10.6, 13.0);
            Assert.That(indicator.Root.style.display.value, Is.EqualTo(DisplayStyle.None));

            AutosaveChocobo.ModeOverrideForTest = AutosaveIndicatorMode.Chocobo;
            indicator.Tick(20.0, 23.0);
            Assert.That(indicator.Root.style.display.value, Is.EqualTo(DisplayStyle.Flex));
            Assert.That(indicator.Root.style.opacity.value, Is.EqualTo(0f).Within(1e-4f), "first frame of a new show");

            // The same after the window ends between ticks (Esc menu open, minimized) while fully shown.
            indicator.Tick(21.0, 23.0);
            Assert.That(indicator.Root.style.opacity.value, Is.EqualTo(1f).Within(1e-4f));
            indicator.Tick(30.0, 23.0);
            indicator.Tick(40.0, 43.0);
            Assert.That(indicator.Root.style.opacity.value, Is.EqualTo(0f).Within(1e-4f), "first frame after an unticked end");
        }

        [Test]
        public void ZeroGcPerFrameWhileHiddenAndWhileShown()
        {
            var root = new VisualElement();
            SafeArea.Create(root);
            using var indicator = new AutosaveChocobo(root);

            // Warm up all branches (hidden, chocobo fade/run, text, off).
            AutosaveChocobo.ModeOverrideForTest = AutosaveIndicatorMode.Chocobo;
            indicator.Tick(0.0, 0.0);
            indicator.Tick(1.0, 4.0);
            indicator.Tick(1.25, 4.0);
            indicator.Tick(3.9, 4.0);
            indicator.Tick(4.0, 4.0);
            AutosaveChocobo.ModeOverrideForTest = AutosaveIndicatorMode.Text;
            indicator.Tick(5.0, 8.0);
            indicator.Tick(8.0, 8.0);
            AutosaveChocobo.ModeOverrideForTest = AutosaveIndicatorMode.Off;
            indicator.Tick(9.0, 12.0);

            // 1. Measure hidden (Chocobo mode, inactive): 120 frames must allocate 0 B.
            AutosaveChocobo.ModeOverrideForTest = AutosaveIndicatorMode.Chocobo;
            long beforeHidden = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 120; i++)
                indicator.Tick(20.0 + i * (1.0 / 60.0), 0.0);
            long hiddenBytes = GC.GetAllocatedBytesForCurrentThread() - beforeHidden;
            Assert.That(hiddenBytes, Is.EqualTo(0L), "hidden indicator must allocate 0 B per frame");

            // 2. Measure hidden (Off mode, even while autosaveUntil is in the future): 0 B.
            AutosaveChocobo.ModeOverrideForTest = AutosaveIndicatorMode.Off;
            long beforeOff = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 120; i++)
                indicator.Tick(30.0 + i * (1.0 / 60.0), 35.0);
            long offBytes = GC.GetAllocatedBytesForCurrentThread() - beforeOff;
            Assert.That(offBytes, Is.EqualTo(0L), "Off mode must allocate 0 B per frame");

            // 3. Measure shown (Chocobo mode, full 3 s lifecycle: fade-in, animated stride, fade-out): 0 B.
            AutosaveChocobo.ModeOverrideForTest = AutosaveIndicatorMode.Chocobo;
            indicator.Tick(50.0, 53.0); // prime transition
            long beforeShown = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 1; i <= 185; i++)
                indicator.Tick(50.0 + i * (1.0 / 60.0), 53.0);
            long shownBytes = GC.GetAllocatedBytesForCurrentThread() - beforeShown;
            Assert.That(shownBytes, Is.EqualTo(0L), "shown chocobo indicator must allocate 0 B per frame");
        }

        [Test]
        public void SheetIsMadeOnFirstShowNotAtStartUpAndFreedOnDispose()
        {
            // review: the constructor (Ui start-up) only starts the worker; the texture comes with the first chocobo.
            var root = new VisualElement();
            SafeArea.Create(root);
            var indicator = new AutosaveChocobo(root);
            try
            {
                Assert.That(indicator.SheetForTest, Is.Null, "no texture at start-up");
                AutosaveChocobo.ModeOverrideForTest = AutosaveIndicatorMode.Text;
                indicator.Tick(1.0, 4.0);
                Assert.That(indicator.SheetForTest, Is.Null, "Text mode never builds the sheet");
                indicator.Tick(5.0, 4.0);
                AutosaveChocobo.ModeOverrideForTest = AutosaveIndicatorMode.Chocobo;
                indicator.Tick(10.0, 13.0);
                var sheet = indicator.SheetForTest;
                Assert.That(sheet, Is.Not.Null, "first chocobo frame makes the texture");
                // Crisp when drawn at 50x40..100x80 from 160x128 cells: mipmapped and trilinear, every level
                // keeping each frame on whole texels.
                Assert.That(sheet!.mipmapCount, Is.EqualTo(AutosaveChocoboSprite.MipCount));
                Assert.That(sheet.filterMode, Is.EqualTo(FilterMode.Trilinear));
                int shrink = 1 << (AutosaveChocoboSprite.MipCount - 1);
                Assert.That(AutosaveChocoboSprite.FrameWidth % shrink, Is.EqualTo(0));
                Assert.That(AutosaveChocoboSprite.FrameHeight % shrink, Is.EqualTo(0));
                indicator.Tick(10.5, 13.0);
                Assert.That(indicator.SheetForTest, Is.SameAs(sheet), "one texture for every show");
                indicator.Tick(20.0, 13.0);
                indicator.Tick(30.0, 33.0);
                Assert.That(indicator.SheetForTest, Is.SameAs(sheet));

                indicator.Dispose();
                Assert.That(indicator.SheetForTest, Is.Null);
                Assert.That(sheet == null, Is.True, "Dispose destroys the texture");
                indicator.Tick(40.0, 43.0); // ticks after Dispose do nothing
                Assert.That(indicator.SheetForTest, Is.Null);
            }
            finally { indicator.Dispose(); }
        }

        [Test]
        public void DesertRoomsShowACactuarElsewhereAChocobo()
        {
            // Lane B526 (owner 2026-12-17): in Sanubia (bika*) the autosave sprite is a little cactuar instead.
            var root = new VisualElement();
            SafeArea.Create(root);
            using var indicator = new AutosaveChocobo(root);
            AutosaveChocobo.ModeOverrideForTest = AutosaveIndicatorMode.Chocobo;
            indicator.SetRoomForTest("bika02");
            indicator.WaitForDesertPixelsForTest(); // review B555: the first show no longer waits for the worker
            indicator.Tick(10.0, 13.0);
            Assert.That(indicator.DesertForTest, Is.True, "bika02 is desert");
            Assert.That(indicator.SheetForTest, Is.Not.Null);
            Assert.That(indicator.SheetForTest!.name, Does.Contain("Cactuar"), "desert sheet is the cactuar");
            var desertSheet = indicator.SheetForTest;
            indicator.SetRoomForTest("azit03");
            indicator.Tick(20.0, 23.0);
            Assert.That(indicator.DesertForTest, Is.False);
            Assert.That(indicator.SheetForTest, Is.Not.SameAs(desertSheet), "field sheet differs");
            Assert.That(indicator.SheetForTest!.name, Does.Contain("Chocobo"));
            // Text mode unchanged in the desert
            AutosaveChocobo.ModeOverrideForTest = AutosaveIndicatorMode.Text;
            indicator.SetRoomForTest("bika01");
            indicator.Tick(30.0, 33.0);
            Assert.That(indicator.Root.Q("autosave-text").style.display.value, Is.EqualTo(DisplayStyle.Flex));
        }

        [Test]
        public void TheRoomPathPicksTheCactuarOnlyInBikaRoomsAndSameLevelWorksNothingTwice()
        {
            // Lane B526 review: the host feeds the level path each tick; only bika* rooms are desert, and a repeated
            // path does no work (no string made per tick).
            var root = new VisualElement();
            SafeArea.Create(root);
            using var indicator = new AutosaveChocobo(root);
            AutosaveChocobo.ModeOverrideForTest = AutosaveIndicatorMode.Chocobo;
            foreach (var (level, desert) in new[]
            {
                ("/map/bika/bika02/", true), ("/map/bika/bika02/", true), ("/map/kino/kino07/", false),
                ("/map/bika/bika01/", true), (null, false), ("", false), ("/map/besa/besa01/", false),
            })
            {
                indicator.SetLevel(level);
                Assert.That(indicator.DesertForTest, Is.EqualTo(desert), $"level '{level}'");
            }
            Assert.That(AutosaveChocobo.IsDesertRoom("bikaXX"), Is.True);
            Assert.That(AutosaveChocobo.IsDesertRoom("bkia01"), Is.False);
            Assert.That(AutosaveChocobo.IsDesertRoom(null), Is.False);
        }

        // Every cactuar look (B560: all of AutosaveCactuarSprite.Looks, so a new look is covered without a new case).
        static int[] AllCactuarLooks() => Array.ConvertAll(AutosaveCactuarSprite.Looks, l => (int)l);

        // Lane B555/B560: every look (Sprint as first shipped, B560's Button, Plush and Haniwa) is a full sheet of green,
        // outlined, animated frames that stay inside their cells; the shipped one is what BuildPixels() draws.
        [TestCaseSource(nameof(AllCactuarLooks))]
        public void CactuarSheetHasGreenAnimatedFramesWithDarkOutline(int lookIndex)
        {
            var look = (AutosaveCactuarSprite.Look)lookIndex;
            var pixels = AutosaveCactuarSprite.BuildPixels(look);
            Assert.That(pixels.Length, Is.EqualTo(AutosaveCactuarSprite.SheetWidth * AutosaveCactuarSprite.SheetHeight));
            Assert.That(AutosaveCactuarSprite.SheetWidth, Is.EqualTo(AutosaveCactuarSprite.FrameWidth * AutosaveCactuarSprite.FrameCount));
            Assert.That(AutosaveCactuarSprite.FrameCount, Is.EqualTo(AutosaveChocoboSprite.FrameCount), "same clock as the chocobo");
            const int margin = 3;
            for (int f = 0; f < AutosaveCactuarSprite.FrameCount; f++)
            {
                int xOff = f * AutosaveCactuarSprite.FrameWidth, green = 0, dark = 0, opaque = 0, diff = 0, edge = 0;
                for (int y = 0; y < AutosaveCactuarSprite.FrameHeight; y++)
                for (int x = 0; x < AutosaveCactuarSprite.FrameWidth; x++)
                {
                    var c = pixels[y * AutosaveCactuarSprite.SheetWidth + xOff + x];
                    if (c.a > 200) { opaque++; if (c.g > 100 && c.g > c.r + 20 && c.g > c.b + 20) green++; if (c.r < 70 && c.g < 70 && c.b < 50) dark++; }
                    if (c.a > 0 && (x < margin || y < margin || x >= AutosaveCactuarSprite.FrameWidth - margin || y >= AutosaveCactuarSprite.FrameHeight - margin)) edge++;
                    if (f > 0) { var p = pixels[y * AutosaveCactuarSprite.SheetWidth + (f - 1) * AutosaveCactuarSprite.FrameWidth + x]; if (Math.Abs(c.r - p.r) + Math.Abs(c.g - p.g) + Math.Abs(c.a - p.a) > 24) diff++; }
                }
                Assert.That(opaque, Is.GreaterThan(3500), $"{look} frame {f} silhouette");
                Assert.That(green, Is.GreaterThan(2000), $"{look} frame {f} green cactus");
                Assert.That(dark, Is.GreaterThan(900), $"{look} frame {f} outline");
                Assert.That(edge, Is.EqualTo(0), $"{look} frame {f} stays inside its cell (mips never bleed a neighbour)");
                if (f > 0) Assert.That(diff, Is.GreaterThan(1200), $"{look} frame {f} animates");
            }
            Assert.That(AutosaveCactuarSprite.BuildPixels(look), Is.EqualTo(pixels), $"{look} draws the same sheet every time");
            string preview = Environment.GetEnvironmentVariable("FFXU_CACTUAR_PREVIEW");
            if (!string.IsNullOrEmpty(preview) && look == AutosaveCactuarSprite.Shipped)
            {
                var tex = new Texture2D(AutosaveCactuarSprite.SheetWidth, AutosaveCactuarSprite.SheetHeight, TextureFormat.RGBA32, false);
                try { tex.SetPixels32(pixels); tex.Apply(false, false); Directory.CreateDirectory(Path.GetDirectoryName(preview)); File.WriteAllBytes(preview, tex.EncodeToPNG()); }
                finally { UnityEngine.Object.DestroyImmediate(tex); }
            }
        }

        [Test]
        public void CactuarSheetIsTheShippedLookAsAMippedTrilinearTexture()
        {
            var pixels = AutosaveCactuarSprite.BuildPixels();
            Assert.That(pixels, Is.EqualTo(AutosaveCactuarSprite.BuildPixels(AutosaveCactuarSprite.Shipped)));
            var tex = AutosaveCactuarSprite.CreateTexture(pixels);
            try
            {
                Assert.That(tex.width, Is.EqualTo(AutosaveCactuarSprite.SheetWidth));
                Assert.That(tex.height, Is.EqualTo(AutosaveCactuarSprite.SheetHeight));
                Assert.That(tex.mipmapCount, Is.EqualTo(AutosaveChocoboSprite.MipCount));
                Assert.That(tex.filterMode, Is.EqualTo(FilterMode.Trilinear));
                Assert.That(tex.wrapMode, Is.EqualTo(TextureWrapMode.Clamp));
                Assert.That(tex.name, Does.Contain("Cactuar"));
            }
            finally { UnityEngine.Object.DestroyImmediate(tex); }
        }

        // Review B560: the look switch is real and complete. Every look of the enum is in Looks (so the sheet tests
        // above cover it), the shipped one is among them, the game's sheet (BuildPixels()) is the shipped look's and no
        // other look's, and a cell keeps the chocobo's size and clock whoever draws it.
        [Test]
        public void CactuarLooksCoverTheEnumAndTheGameDrawsOnlyTheShippedOne()
        {
            var looks = AutosaveCactuarSprite.Looks;
            Assert.That(looks, Is.Unique);
            Assert.That(looks.Length, Is.EqualTo(Enum.GetValues(typeof(AutosaveCactuarSprite.Look)).Length),
                "a look missing from Looks gets no sheet test");
            Assert.That(looks, Does.Contain(AutosaveCactuarSprite.Shipped));
            Assert.That(AutosaveCactuarSprite.FrameWidth, Is.EqualTo(AutosaveChocoboSprite.FrameWidth), "same cell width");
            Assert.That(AutosaveCactuarSprite.FrameHeight, Is.EqualTo(AutosaveChocoboSprite.FrameHeight), "same cell height");
            Assert.That(AutosaveCactuarSprite.FrameCount, Is.EqualTo(AutosaveChocoboSprite.FrameCount), "same cycle");
            Assert.That(AutosaveCactuarSprite.StepFrames * 2, Is.EqualTo(AutosaveCactuarSprite.FrameCount), "two steps per cycle");

            var shipped = AutosaveCactuarSprite.BuildPixels();
            foreach (var look in looks)
            {
                var pixels = AutosaveCactuarSprite.BuildPixels(look);
                bool same = pixels.Length == shipped.Length;
                for (int i = 0; same && i < pixels.Length; i++)
                    same = pixels[i].r == shipped[i].r && pixels[i].g == shipped[i].g &&
                           pixels[i].b == shipped[i].b && pixels[i].a == shipped[i].a;
                Assert.That(same, Is.EqualTo(look == AutosaveCactuarSprite.Shipped),
                    $"{look}: BuildPixels() draws {(look == AutosaveCactuarSprite.Shipped ? "" : "not ")}this look");
            }
        }

        // Lane B555: in a desert room the cactuar runs through a whole autosave window with 0 B allocated per frame, as
        // the chocobo does (the sheet is drawn once, on a worker, when the room is entered).
        [Test]
        public void ZeroGcPerFrameWhileTheCactuarIsShown()
        {
            var root = new VisualElement();
            SafeArea.Create(root);
            using var indicator = new AutosaveChocobo(root);
            AutosaveChocobo.ModeOverrideForTest = AutosaveIndicatorMode.Chocobo;
            indicator.SetLevel("/map/bika/bika02/");
            indicator.WaitForDesertPixelsForTest();
            indicator.Tick(1.0, 4.0);
            indicator.Tick(1.25, 4.0);
            indicator.Tick(3.9, 4.0);
            indicator.Tick(4.0, 4.0);
            Assert.That(indicator.SheetForTest!.name, Does.Contain("Cactuar"));

            indicator.Tick(50.0, 53.0);
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 1; i <= 185; i++)
            {
                indicator.SetLevel("/map/bika/bika02/");
                indicator.Tick(50.0 + i * (1.0 / 60.0), 53.0);
            }
            long shown = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.That(shown, Is.EqualTo(0L), "shown cactuar indicator must allocate 0 B per frame");
        }

        // Lane B555 (owner: "the distinctive bent limbs (90deg joints)"): every elbow and knee of every look is a right
        // angle on every frame, and the two steps hold different poses (the swap is the run).
        [TestCaseSource(nameof(AllCactuarLooks))]
        public void CactuarElbowsAndKneesAreRightAnglesOnEveryFrame(int lookIndex)
        {
            var look = (AutosaveCactuarSprite.Look)lookIndex;
            for (int f = 0; f < AutosaveCactuarSprite.FrameCount; f++)
            {
                var turns = AutosaveCactuarSprite.JointTurnsForTest(look, f);
                for (int i = 0; i < 4; i++)
                    Assert.That(Mathf.Abs(turns[i]), Is.EqualTo(Mathf.PI * 0.5f).Within(1e-4f), $"{look} frame {f} limb {i}");
            }
            var a = AutosaveCactuarSprite.JointTurnsForTest(look, 0);
            var b = AutosaveCactuarSprite.JointTurnsForTest(look, AutosaveCactuarSprite.StepFrames);
            Assert.That(a, Is.Not.EqualTo(b), $"{look}: the second step holds the other pose");
        }

        // Review B555: the test above checks the pose numbers fed in; this one measures the limbs where the painter
        // puts them (after lean, squash and arm lift), so a transform that bends a drawn joint off 90° goes red, and
        // checks the sheet really is inked at every joint and hand/foot.
        [TestCaseSource(nameof(AllCactuarLooks))]
        public void DrawnElbowsAndKneesAreRightAnglesAndInkedOnEveryFrame(int lookIndex)
        {
            var look = (AutosaveCactuarSprite.Look)lookIndex;
            var pixels = AutosaveCactuarSprite.BuildPixels(look);
            for (int f = 0; f < AutosaveCactuarSprite.FrameCount; f++)
            {
                var pts = AutosaveCactuarSprite.DrawnLimbPointsForTest(look, f);
                for (int limb = 0; limb < 4; limb++)
                {
                    Vector2 root = pts[limb * 3], joint = pts[limb * 3 + 1], end = pts[limb * 3 + 2];
                    float deg = Vector2.Angle(joint - root, end - joint);
                    Assert.That(deg, Is.EqualTo(90f).Within(0.5f), $"{look} frame {f} limb {limb}: drawn joint angle");
                    foreach (var p in new[] { joint, end })
                    {
                        int x = Mathf.FloorToInt(p.x), y = Mathf.FloorToInt(p.y);
                        Assert.That(x >= 0 && y >= 0 && x < AutosaveCactuarSprite.FrameWidth && y < AutosaveCactuarSprite.FrameHeight,
                            Is.True, $"{look} frame {f} limb {limb}: point {p} inside the cell");
                        var c = pixels[y * AutosaveCactuarSprite.SheetWidth + f * AutosaveCactuarSprite.FrameWidth + x];
                        Assert.That(c.a, Is.GreaterThan(200), $"{look} frame {f} limb {limb}: inked at {p}");
                    }
                }
            }
        }

        // Review B555: the cactuar's pixels start on a worker when a desert room is entered, which is the moment the
        // game's room-change autosave fires. The first show must not wait on that worker on the main thread (the
        // chocobo's start-up worker has ~80 ms of head start; this one has none): it skips the sprite until the
        // pixels are ready (the fade-in starts at 0 alpha), then uploads them.
        [Test]
        public void FirstDesertShowNeverWaitsForTheCactuarWorker()
        {
            var root = new VisualElement();
            SafeArea.Create(root);
            using var indicator = new AutosaveChocobo(root);
            AutosaveChocobo.ModeOverrideForTest = AutosaveIndicatorMode.Chocobo;
            var gate = new System.Threading.Tasks.TaskCompletionSource<Color32[]>();
            indicator.SetDesertPixelsForTest(gate.Task);
            indicator.SetRoomForTest("bika02");
            var pixels = AutosaveCactuarSprite.BuildPixels();
            using var release = new System.Threading.Timer(_ => gate.TrySetResult(pixels), null, 400, System.Threading.Timeout.Infinite);

            var sw = System.Diagnostics.Stopwatch.StartNew();
            indicator.Tick(10.0, 13.0);
            indicator.Tick(10.02, 13.0);
            sw.Stop();
            Assert.That(sw.ElapsedMilliseconds, Is.LessThan(200), "the show waited for the cactuar worker");
            Assert.That(indicator.SheetForTest, Is.Null, "no sheet until the worker is done");
            Assert.That(indicator.Visible, Is.True, "the indicator still runs its clock");

            Assert.That(gate.Task.Wait(5000), Is.True);
            indicator.Tick(10.1, 13.0);
            Assert.That(indicator.SheetForTest, Is.Not.Null);
            Assert.That(indicator.SheetForTest!.name, Does.Contain("Cactuar"), "uploaded once the pixels are ready");
        }

        [Test]
        public void SpriteSheetHasOriginalAnimatedChibiFramesWithDarkOutlineAndWarmYellowFill()
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var pixelsBuilt = AutosaveChocoboSprite.BuildPixels();
            sw.Stop();
            var sheet = AutosaveChocoboSprite.CreateTexture(pixelsBuilt);
            try
            {
                Assert.That(sheet.width, Is.EqualTo(AutosaveChocoboSprite.SheetWidth));
                Assert.That(sheet.height, Is.EqualTo(AutosaveChocoboSprite.SheetHeight));
                var pixels = pixelsBuilt;

                int[] opaqueCounts = new int[AutosaveChocoboSprite.FrameCount];
                int[] diffFromPrev = new int[AutosaveChocoboSprite.FrameCount];

                for (int f = 0; f < AutosaveChocoboSprite.FrameCount; f++)
                {
                    int xOff = f * AutosaveChocoboSprite.FrameWidth;
                    int yellow = 0, darkOutline = 0, opaque = 0, diff = 0;
                    for (int y = 0; y < AutosaveChocoboSprite.FrameHeight; y++)
                    {
                        for (int x = 0; x < AutosaveChocoboSprite.FrameWidth; x++)
                        {
                            var c = pixels[y * sheet.width + xOff + x];
                            if (c.a > 200)
                            {
                                opaque++;
                                if (c.r > 200 && c.g > 150 && c.b < 140) yellow++;
                                if (c.r < 70 && c.g < 45 && c.b < 30) darkOutline++;
                            }
                            if (f > 0)
                            {
                                var prev = pixels[y * sheet.width + (f - 1) * AutosaveChocoboSprite.FrameWidth + x];
                                if (Math.Abs(c.r - prev.r) + Math.Abs(c.g - prev.g) + Math.Abs(c.b - prev.b) + Math.Abs(c.a - prev.a) > 24)
                                    diff++;
                            }
                        }
                    }
                    opaqueCounts[f] = opaque;
                    diffFromPrev[f] = diff;
                    Assert.That(opaque, Is.GreaterThan(2500), $"frame {f} should contain a substantial chibi silhouette");
                    Assert.That(yellow, Is.GreaterThan(1200), $"frame {f} should have warm yellow plumage");
                    Assert.That(darkOutline, Is.GreaterThan(250), $"frame {f} should have a dark outline");
                    if (f > 0) Assert.That(diff, Is.GreaterThan(150), $"frame {f} should animate relative to frame {f - 1}");
                }

                TestContext.Out.WriteLine($"AutosaveChocoboSprite.BuildPixels: {sheet.width}x{sheet.height} in {sw.ElapsedMilliseconds} ms (worker thread)");

                string previewPath = Environment.GetEnvironmentVariable("FFXU_CHOCOBO_PREVIEW");
                if (!string.IsNullOrEmpty(previewPath))
                {
                    WritePreviewComposite(sheet, previewPath);
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(sheet);
            }
        }

        private static void WritePreviewComposite(Texture2D sheet, string path)
        {
            // Composite all 10 frames twice: top row on dark charcoal, bottom row on bright sunlit sky/sand.
            int w = sheet.width;
            int h = sheet.height * 2;
            var src = AutosaveChocoboSprite.BuildPixels();
            var dst = new Color32[w * h];
            var bgLight = new Color32(238, 244, 248, 255);
            var bgDark = new Color32(22, 26, 34, 255);
            for (int y = 0; y < sheet.height; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    var s = src[y * w + x];
                    float a = s.a / 255f;
                    dst[y * w + x] = Blend(bgLight, s, a);
                    dst[(y + sheet.height) * w + x] = Blend(bgDark, s, a);
                }
            }
            var outTex = new Texture2D(w, h, TextureFormat.RGBA32, false, false);
            try
            {
                outTex.SetPixels32(dst);
                outTex.Apply(false, false);
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                File.WriteAllBytes(path, outTex.EncodeToPNG());
            }
            finally { UnityEngine.Object.DestroyImmediate(outTex); }
        }

        private static Color32 Blend(Color32 bg, Color32 fg, float a)
        {
            float ia = 1f - a;
            return new Color32(
                (byte)Mathf.RoundToInt(fg.r * a + bg.r * ia),
                (byte)Mathf.RoundToInt(fg.g * a + bg.g * ia),
                (byte)Mathf.RoundToInt(fg.b * a + bg.b * ia),
                255);
        }
    }
}
