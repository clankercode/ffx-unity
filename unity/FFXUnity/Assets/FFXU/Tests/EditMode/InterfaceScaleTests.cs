// FFXU (lane B273 ui-scale, lane B280 ui-scale-2): the Interface scale's base size, the window's range, the step table,
// the slider (keys, drag, reset) and the boxes that follow the scale.
using System;
using System.IO;
using FFXU.Runtime;
using FFXU.Runtime.UI;
using FFXU.Runtime.UI.Battle;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Tests
{
    public sealed class InterfaceScaleTests
    {
        private string _dir;
        private GameObject _host;
        private PauseView _view;

        [SetUp]
        public void SetUp()
        {
            _dir = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"))).FullName;
            InterfaceScale.WindowForTest = new Vector2Int(1920, 1080);
        }

        [TearDown]
        public void TearDown()
        {
            InterfaceScale.WindowForTest = Vector2Int.zero;
            _view?.Dispose(); _view = null;
            if (_host != null) UnityEngine.Object.DestroyImmediate(_host);
            Directory.Delete(_dir, true);
        }

        [Test]
        public void HundredPercentDrawsAtEightTenthsOfTheOldSize()
        {
            Assert.That(InterfaceScale.Panel(1f, 1920, 1080), Is.EqualTo(0.8f).Within(1e-6f));
            Assert.That(InterfaceScale.Panel(0.5f, 1920, 1080), Is.EqualTo(0.4f).Within(1e-6f));
            Assert.That(InterfaceScale.Panel(0.3f, 1920, 1080), Is.EqualTo(0.24f).Within(1e-6f));
        }

        [Test]
        public void AnOldSettingsFileWithUiScaleOneGetsTheSmallerSizeAndStillReads100()
        {
            File.WriteAllText(Path.Combine(_dir, "settings.json"), "{\"UiScale\":1.0,\"Master\":0.7}");
            var settings = UserSettings.Load(_dir);
            Assert.That(settings.UiScale, Is.EqualTo(1f));
            Assert.That(InterfaceScale.Percent(settings.UiScale), Is.EqualTo("100%"));
            Assert.That(InterfaceScale.Panel(settings.UiScale, 3440, 1440), Is.EqualTo(0.8f).Within(1e-6f));
        }

        // ---- lane B280: the range is real at both ends, and depends on the window ----

        // The floor: body text (22 panel units) at 7 physical pixels. A bigger window has more pixels per unit, so it
        // goes smaller. The top: what fits (the checked 1280×720 layout at panel scale 1.3), 162% on every landscape
        // window.
        [TestCase(1280, 720, 40, 162)]
        [TestCase(1920, 1080, 27, 162)]
        [TestCase(2560, 1440, 20, 162)]
        [TestCase(3440, 1440, 20, 162)]
        [TestCase(3840, 2160, 14, 162)]
        [TestCase(7680, 4320, 7, 162)]
        [TestCase(1024, 768, 50, 162)]
        [TestCase(1080, 1920, 36, 121)]
        public void TheRangeIsTheWindowsFloorAndTop(int width, int height, int floor, int top)
        {
            Assert.That(InterfaceScale.FloorPercent(width, height), Is.EqualTo(floor), "floor");
            Assert.That(InterfaceScale.TopPercent(width, height), Is.EqualTo(top), "top");
            // at the floor, body text is 7-8 physical pixels; one step below it would be under 7
            float atFloor = InterfaceScale.BodyPixels(floor / 100f, width, height);
            Assert.That(atFloor, Is.InRange(InterfaceScale.MinBodyPixels, 8f), "body text at the floor");
            // (by the rule itself: BodyPixels holds a setting to the floor, so the unclamped size is checked)
            if (floor > 5)
                Assert.That(InterfaceScale.BodyTextUnits * InterfaceScale.Base * (floor - 1) / 100f
                            * InterfaceScale.PixelsPerUnit(width, height), Is.LessThan(InterfaceScale.MinBodyPixels));
            // nothing outside the range is drawn: a setting below the floor draws at the floor, above the top at the
            // top
            Assert.That(InterfaceScale.Shown(0.05f, width, height), Is.EqualTo(floor / 100f).Within(1e-6f));
            Assert.That(InterfaceScale.Shown(1.62f, width, height), Is.EqualTo(top / 100f).Within(1e-6f));
            // the slider's ends are the window's ends, and the label is what is drawn (never "400% (fits at …)")
            Assert.That(InterfaceScale.SnapPosition(0f, width, height), Is.EqualTo(floor / 100f).Within(1e-6f));
            Assert.That(InterfaceScale.SnapPosition(1f, width, height), Is.EqualTo(top / 100f).Within(1e-6f));
            Assert.That(PcMenuScaleRow.Label(4f, width, height), Is.EqualTo(top + "%"));
            Assert.That(PcMenuScaleRow.Label(0.01f, width, height), Is.EqualTo(floor + "%"));
            Assert.That(PcMenuScaleRow.Label(1f, width, height), Is.EqualTo("100%"));
        }

        [Test]
        public void A4kWindowGoesSmallerThan720pAndTheSamePercentHasTheSameTextAtBoth()
        {
            Assert.That(InterfaceScale.FloorPercent(3840, 2160), Is.LessThan(InterfaceScale.FloorPercent(1280, 720)));
            // the panel scales with the screen: 100% has the same share of a 720p and a 4K window
            Assert.That(InterfaceScale.BodyPixels(1f, 3840, 2160) / 2160f,
                Is.EqualTo(InterfaceScale.BodyPixels(1f, 1280, 720) / 720f).Within(1e-5f));
        }

        // Saved settings: clamped once on load to the stored range (5%-162%: the smallest floor any window has and the
        // landscape top), kept as the user's choice inside it even when this window's range is narrower.
        [TestCase(0.25f, 0.25f)]
        [TestCase(0.1f, 0.1f)]
        [TestCase(0.01f, 0.05f)]
        [TestCase(1.5f, 1.5f)]
        [TestCase(4f, 1.62f)]
        [TestCase(9f, 1.62f)]
        [TestCase(float.NaN, 1f)]
        [TestCase(float.PositiveInfinity, 1f)]
        [TestCase(-1f, 1f)]
        [TestCase(0f, 1f)]
        public void StoredSettingsClampToFiveTo162Percent(float stored, float expected) =>
            Assert.That(InterfaceScale.Clamp(stored), Is.EqualTo(expected).Within(1e-6f));

        [Test]
        public void TheSettingsFileKeepsTheUsersChoiceAndClampsOldValuesOnce()
        {
            File.WriteAllText(Path.Combine(_dir, "settings.json"), "{\"UiScale\":0.1}");
            var small = UserSettings.Load(_dir);
            Assert.That(small.UiScale, Is.EqualTo(0.1f).Within(1e-6f), "10% is kept for a 4K window");
            Assert.That(InterfaceScale.Shown(small.UiScale, 1280, 720), Is.EqualTo(0.4f).Within(1e-6f),
                "720p draws its floor");
            Assert.That(InterfaceScale.Shown(small.UiScale, 3840, 2160), Is.EqualTo(0.14f).Within(1e-6f),
                "4K draws its floor");
            // B273 allowed 400%: it loads as the new top, and the file then keeps 162%
            File.WriteAllText(Path.Combine(_dir, "settings.json"), "{\"UiScale\":3.5}");
            var big = UserSettings.Load(_dir);
            Assert.That(big.UiScale, Is.EqualTo(1.62f).Within(1e-6f));
            Assert.That(InterfaceScale.Shown(big.UiScale, 1080, 1920), Is.EqualTo(1.21f).Within(1e-6f),
                "portrait draws its top");
        }

        // ---- the step table ----

        [Test]
        public void TheStepTableIsOneTwoFiveAndTenPercent()
        {
            // 1% below 20, 2% to 50, 5% to 100, 10% above: each step 4-10% of the size
            Assert.That(InterfaceScale.Step(0.14f, 1, 3840, 2160), Is.EqualTo(0.15f).Within(1e-6f));
            Assert.That(InterfaceScale.Step(0.19f, 1, 3840, 2160), Is.EqualTo(0.20f).Within(1e-6f));
            Assert.That(InterfaceScale.Step(0.20f, 1, 3840, 2160), Is.EqualTo(0.22f).Within(1e-6f));
            Assert.That(InterfaceScale.Step(0.48f, 1, 3840, 2160), Is.EqualTo(0.50f).Within(1e-6f));
            Assert.That(InterfaceScale.Step(0.50f, 1, 3840, 2160), Is.EqualTo(0.55f).Within(1e-6f));
            Assert.That(InterfaceScale.Step(1f, 1, 1920, 1080), Is.EqualTo(1.1f).Within(1e-6f));
            Assert.That(InterfaceScale.Step(1f, -1, 1920, 1080), Is.EqualTo(0.95f).Within(1e-6f));
            Assert.That(InterfaceScale.Step(0.5f, -1, 1920, 1080), Is.EqualTo(0.48f).Within(1e-6f));
            Assert.That(InterfaceScale.Step(0.2f, -1, 3840, 2160), Is.EqualTo(0.19f).Within(1e-6f));
            // the ends are the window's: 162% and the floor hold, the last step up lands on the top
            Assert.That(InterfaceScale.Step(1.6f, 1, 1920, 1080), Is.EqualTo(1.62f).Within(1e-6f));
            Assert.That(InterfaceScale.Step(1.62f, 1, 1920, 1080), Is.EqualTo(1.62f).Within(1e-6f));
            Assert.That(InterfaceScale.Step(0.27f, -1, 1920, 1080), Is.EqualTo(0.27f).Within(1e-6f));
            Assert.That(InterfaceScale.Step(0.27f, 1, 1920, 1080), Is.EqualTo(0.28f).Within(1e-6f),
                "off the grid: next stop");
            Assert.That(InterfaceScale.Step(1.15f, 1, 1920, 1080), Is.EqualTo(1.2f).Within(1e-6f),
                "an old 115% steps on");
            Assert.That(InterfaceScale.Step(1.15f, -1, 1920, 1080), Is.EqualTo(1.1f).Within(1e-6f));
            // a stored setting below this window's floor steps from what is drawn
            Assert.That(InterfaceScale.Step(0.1f, 1, 1280, 720), Is.EqualTo(0.42f).Within(1e-6f));
        }

        [TestCase(1280, 720)]
        [TestCase(1920, 1080)]
        [TestCase(3840, 2160)]
        [TestCase(1080, 1920)]
        public void StepsWalkTheWholeRangeEachSmallAndTheSliderLandsOnThem(int width, int height)
        {
            int lo = InterfaceScale.FloorPercent(width, height), hi = InterfaceScale.TopPercent(width, height);
            float v = lo / 100f;
            int steps = 0;
            while (v < hi / 100f - 1e-6f)
            {
                float next = InterfaceScale.Step(v, 1, width, height);
                Assert.That(next, Is.GreaterThan(v));
                Assert.That(next / v, Is.LessThanOrEqualTo(1.11f), $"{v} -> {next}: each step at most ~10%");
                Assert.That(InterfaceScale.Step(next, -1, width, height), Is.EqualTo(v).Within(1e-6f),
                    "down undoes up");
                // every stop is where the slider lands
                Assert.That(InterfaceScale.SnapPosition(InterfaceScale.ToPosition(next, width, height), width, height),
                    Is.EqualTo(next).Within(1e-6f));
                v = next;
                Assert.That(++steps, Is.LessThan(80));
            }
            Assert.That(steps, Is.InRange(10, 60), "a usable number of stops");
            // a drag is monotonic and never lands between stops
            float last = 0;
            for (int i = 0; i <= 1000; i++)
            {
                float s = InterfaceScale.SnapPosition(i / 1000f, width, height);
                Assert.That(s, Is.GreaterThanOrEqualTo(last));
                last = s;
            }
        }

        [Test]
        public void HundredPercentSitsInsideTheSliderAndSnapsToItself()
        {
            float hundred = InterfaceScale.ToPosition(1f, 1920, 1080);
            Assert.That(hundred, Is.InRange(0.5f, 0.85f), "27%..162% log: 100% is past the middle");
            Assert.That(InterfaceScale.SnapPosition(hundred, 1920, 1080), Is.EqualTo(1f).Within(1e-6f));
            Assert.That(InterfaceScale.Snap(0.83f, 1920, 1080), Is.EqualTo(0.85f).Within(1e-6f));
            Assert.That(InterfaceScale.Snap(0.307f, 1920, 1080), Is.EqualTo(0.30f).Within(1e-6f));
            Assert.That(InterfaceScale.Snap(0.315f, 1920, 1080), Is.EqualTo(0.32f).Within(1e-6f), "nearest by ratio");
        }

        [TestCase("150", 1.5f)]
        [TestCase("150%", 1.5f)]
        [TestCase("1.5", 1.5f)]
        [TestCase("30", 0.3f)]
        [TestCase("4", 1.62f)]
        [TestCase("1000", 1.62f)]
        [TestCase("10%", 0.1f)]
        [TestCase("min", 0.05f)]
        [TestCase("max", 1.62f)]
        public void ParsesPercentFactorOrEnd(string text, float expected) =>
            Assert.That(InterfaceScale.Parse(text), Is.EqualTo(expected).Within(1e-6f));

        [Test]
        public void AnEmptyWindowDoesNotShrinkThePanel()
        {
            Assert.That(InterfaceScale.FitPanel(0, 0), Is.EqualTo(InterfaceScale.MaxPanelScale));
            Assert.That(InterfaceScale.FloorPercent(0, 0), Is.EqualTo(5));
        }

        // ---- the boxes that follow the scale (the class fix, ScaledBox) ----

        [Test]
        public void BoxesKeepTheirHundredPercentLayoutBelowAndGrowToTheWindowAbove()
        {
            // the Esc menu's shell: at 100% it is the old .pc-shell
            var at100 = PauseView.Shell(false, 1f);
            Assert.That(at100.width, Is.EqualTo(0.84f).Within(1e-5f));
            Assert.That(at100.height, Is.EqualTo(0.76f).Within(1e-5f));
            // at the smallest size it keeps its 100% size in panel units: its window share scales with the panel
            float grow = ScaledBox.Grow(0.27f, 1920, 1080);
            Assert.That(grow, Is.EqualTo(0.27f).Within(1e-5f));
            var small = PauseView.Shell(false, grow);
            Assert.That(small.width / grow, Is.EqualTo(at100.width).Within(1e-4f),
                "same width in panel units as at 100%");
            Assert.That(small.height / grow, Is.EqualTo(at100.height).Within(1e-4f));
            Assert.That(small.center.x, Is.EqualTo(0.5f).Within(1e-4f), "centred");
            Assert.That(small.center.y, Is.EqualTo(at100.center.y).Within(1e-4f));
            // above 100% it grows until the window holds it (B273's large box), and never past the window
            var big = PauseView.Shell(false, ScaledBox.Grow(1.62f, 1920, 1080));
            Assert.That(big.width, Is.EqualTo(PauseView.ShellMax.x).Within(1e-4f));
            Assert.That(big.height, Is.EqualTo(PauseView.ShellMax.y).Within(1e-4f));
            Assert.That(big.xMin, Is.GreaterThanOrEqualTo(0f)); Assert.That(big.yMax, Is.LessThanOrEqualTo(1f));
            // the compact (Home) box too
            var compact = PauseView.Shell(true, 0.5f);
            Assert.That(compact.width, Is.EqualTo(0.35f).Within(1e-4f));
            // the battle status line and the dialogue box's width
            Assert.That(ScaledBox.Share(BattleStatusLine.WidthAt100, 0.4f, BattleStatusLine.MaxWidth),
                Is.EqualTo(0.16f).Within(1e-5f));
            Assert.That(MessageView.DefaultShare(0.4f), Is.EqualTo(0.272f).Within(1e-5f));
            Assert.That(MessageView.DefaultShare(1.5f), Is.EqualTo(MessageView.DefaultMaxShare).Within(1e-5f),
                "never wider than 68%");
        }

        // Portrait: B273's fixed switch (panel scale above 0.85) knew nothing of the window's shape. The box now grows
        // with the setting up to the window on every shape: the 9:16 window's top (121%) fills it, its 100% does not.
        [Test]
        public void TheLargeBoxWorksInPortraitToo()
        {
            float top = InterfaceScale.TopPercent(1080, 1920) / 100f;
            var atTop = PauseView.Shell(false, ScaledBox.Grow(top, 1080, 1920));
            Assert.That(atTop.width, Is.EqualTo(PauseView.ShellMax.x).Within(1e-4f),
                "the portrait top fills the window");
            var at100 = PauseView.Shell(false, ScaledBox.Grow(1f, 1080, 1920));
            Assert.That(at100.width, Is.EqualTo(0.84f).Within(1e-4f));
            var at110 = PauseView.Shell(false, ScaledBox.Grow(1.1f, 1080, 1920));
            Assert.That(at110.width, Is.GreaterThan(at100.width).And.LessThan(atTop.width + 1e-4f), "grows between");
        }

        // ---- the Settings row: keys, drag (live), reset, and the menu at the smallest size ----

        private OptionsPanel OpenOptions()
        {
            _host = new GameObject("Interface scale test");
            var ui = _host.AddComponent<Ui>();
            _view = new PauseView(new VisualElement(), ui);
            _view.OpenForTest();
            var options = _view.Options;
            options.SuppressSaveForTest = true;
            options.Show(null, null);
            return options;
        }

        [Test]
        public void TheSettingsRowStepsResetsAndShowsWhatIsDrawn()
        {
            float saved = UserSettings.Current.UiScale;
            try
            {
                UserSettings.Current.UiScale = 1f;
                var options = OpenOptions();
                var row = options.ScaleRowForTest;
                Assert.That(row.Root.Q<PcMenuSlider>(), Is.Not.Null, "the row is the shared slider");
                Assert.That(row.ResetButton, Is.Not.Null, "with a 100% button");
                Assert.That(row.ResetButton.enabledSelf, Is.False, "nothing to reset at 100%");
                Assert.That(options.TryRowTextForTest(OptionsPanel.InterfacePage, "Interface scale", out string text),
                    Is.True);
                Assert.That(text, Is.EqualTo("100%"));
                Assert.That(options.FocusAndStepRowForTest(OptionsPanel.InterfacePage, "Interface scale", -1), Is.True);
                Assert.That(UserSettings.Current.UiScale, Is.EqualTo(0.95f).Within(1e-6f));
                Assert.That(row.ValueText, Is.EqualTo("95%"));
                Assert.That(row.ResetButton.enabledSelf, Is.True);
                for (int i = 0; i < 80; i++)
                    options.FocusAndStepRowForTest(OptionsPanel.InterfacePage, "Interface scale", -1);
                Assert.That(UserSettings.Current.UiScale, Is.EqualTo(0.27f).Within(1e-6f), "down to the 1080p floor");
                Assert.That(row.Position, Is.EqualTo(0f).Within(1e-5f));
                // confirm on the row (Enter, the pad's South) resets to 100%, as the button does
                Assert.That(options.ConfirmRowForTest(OptionsPanel.InterfacePage, "Interface scale"), Is.True);
                Assert.That(UserSettings.Current.UiScale, Is.EqualTo(1f).Within(1e-6f));
                Assert.That(row.ValueText, Is.EqualTo("100%"));
                for (int i = 0; i < 80; i++)
                    options.FocusAndStepRowForTest(OptionsPanel.InterfacePage, "Interface scale", 1);
                Assert.That(UserSettings.Current.UiScale, Is.EqualTo(1.62f).Within(1e-6f), "up to the top");
                Assert.That(row.ValueText, Is.EqualTo("162%"));
                row.Reset();
                Assert.That(UserSettings.Current.UiScale, Is.EqualTo(1f).Within(1e-6f));
                // a stored value outside this window's range reads as what is drawn
                InterfaceScale.WindowForTest = new Vector2Int(1280, 720);
                UserSettings.Current.UiScale = 0.1f;
                row.Refresh();
                Assert.That(row.ValueText, Is.EqualTo("40%"));
            }
            finally { UserSettings.Current.UiScale = saved; }
        }

        // Lane B280: a new size relayouts the whole panel (about 34 ms of UI Toolkit work at 1080p, measured), so a
        // held drag shows each stop on the row (knob, value) and the UI takes it when the drag ends: never a relayout
        // per stop passed. Moves within the stop shown cost nothing and allocate nothing.
        // Lane B395 (owner report 2026-12-15_1801): not at a rest either. The relayout a rest applied moved and
        // resized the track under the pointer, so the next move took another stop and the next rest applied that:
        // the scale changed from under the mouse twice or more in one drag.
        [Test]
        public void AHeldDragAppliesItsStopOnTheReleaseOnlyNeverOnARest()
        {
            float saved = UserSettings.Current.UiScale;
            try
            {
                UserSettings.Current.UiScale = 1f;
                var options = OpenOptions();
                var row = options.ScaleRowForTest;
                row.PressForTest();
                float hundred = InterfaceScale.ToPosition(1f);
                float sixty = InterfaceScale.ToPosition(0.6f);
                for (int i = 0; i <= 40; i++)
                {
                    row.Dragged(Mathf.Lerp(hundred, sixty, i / 40f));
                    Assert.That(row.Dragging, Is.True, "still held");
                    Assert.That(UserSettings.Current.UiScale, Is.EqualTo(1f).Within(1e-6f),
                        "the size waits while it moves");
                    row.Tick(true, i * 0.016); // held and moving
                }
                Assert.That(row.ValueText, Is.EqualTo("60%"), "the row shows the stop under the pointer");
                Assert.That(row.Position, Is.EqualTo(sixty).Within(1e-5f), "the knob sits on it");
                Assert.That(row.Pending, Is.True);
                // within the stop shown: no change, no allocation (warm once, then measure)
                row.Dragged(sixty + 1e-4f);
                long before = GC.GetAllocatedBytesForCurrentThread();
                for (int i = 0; i < 100; i++) row.Dragged(sixty + (i % 3) * 1e-4f);
                long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
                Assert.That(bytes, Is.EqualTo(0), "holding the slider within a stop allocates nothing");
                // lane B395: a rest on the stop applies nothing, however long (ten seconds of held ticks)
                for (int i = 0; i < 600; i++)
                {
                    row.Tick(true, 0.64 + i * 0.016);
                    Assert.That(UserSettings.Current.UiScale, Is.EqualTo(1f).Within(1e-6f),
                        $"a held drag applies nothing on a rest (tick {i})");
                }
                Assert.That(row.Pending, Is.True, "the stop is still only shown");
                Assert.That(row.Dragging, Is.True, "and the drag goes on");
                // the pointer jitters a pixel either side of the same stop, held between: still nothing
                for (int i = 0; i < 60; i++)
                {
                    row.Dragged(sixty + ((i % 3) - 1) * 1e-4f);
                    row.Tick(true, 20 + i * 0.1);
                }
                Assert.That(UserSettings.Current.UiScale, Is.EqualTo(1f).Within(1e-6f), "jitter on a stop applies nothing");
                // a further move, then the release applies where it ended
                row.Dragged(InterfaceScale.ToPosition(0.5f));
                Assert.That(UserSettings.Current.UiScale, Is.EqualTo(1f).Within(1e-6f), "still held: nothing yet");
                row.Release();
                Assert.That(row.Dragging, Is.False);
                Assert.That(UserSettings.Current.UiScale, Is.EqualTo(0.5f).Within(1e-6f),
                    "the release applies the last stop");
                Assert.That(row.Position, Is.EqualTo(InterfaceScale.ToPosition(0.5f)).Within(1e-5f),
                    "the knob stays on it");
                Assert.That(row.ValueText, Is.EqualTo("50%"));
            }
            finally { UserSettings.Current.UiScale = saved; }
        }

        // The release the slider never sees (the pointer let go outside the window, or a touch/pen ended): the open
        // menu's tick ends the drag on the button's state and the UI takes the stop; a closed menu ends it too.
        [Test]
        public void ALostReleaseStillEndsTheDragOnItsStop()
        {
            float saved = UserSettings.Current.UiScale;
            try
            {
                UserSettings.Current.UiScale = 1f;
                var options = OpenOptions();
                var row = options.ScaleRowForTest;
                row.PressForTest();
                row.Dragged(InterfaceScale.ToPosition(0.8f));
                row.Tick(true, 0);
                Assert.That(row.Dragging, Is.True);
                row.Tick(false, 0.01); // the button is up, no PointerUp came
                Assert.That(row.Dragging, Is.False, "the tick ends the drag");
                Assert.That(UserSettings.Current.UiScale, Is.EqualTo(0.8f).Within(1e-6f), "on the stop it showed");
                // the bench's held press is not ended by the tick
                row.PressForTest(); row.HoldForTest = true;
                row.Dragged(InterfaceScale.ToPosition(0.7f));
                row.Tick(false, 1);
                Assert.That(row.Dragging, Is.True, "a held test press stays held");
                options.Tick(false, 2); // the menu closed mid-drag
                Assert.That(row.Dragging, Is.False);
                Assert.That(UserSettings.Current.UiScale, Is.EqualTo(0.7f).Within(1e-6f),
                    "a closed menu keeps the stop");
            }
            finally { UserSettings.Current.UiScale = saved; }
        }

        [Test]
        public void TheTrackIsReadInScreenPixelsSoANewSizeDoesNotMoveTheStop()
        {
            // the track's place is taken on the press, in screen pixels: a relayout that moves it does not move the
            // stop
            Assert.That(PcMenuScaleRow.TrackPosition(600f, 400f, 400f), Is.EqualTo(0.5f).Within(1e-6f));
            Assert.That(PcMenuScaleRow.TrackPosition(300f, 400f, 400f), Is.EqualTo(0f), "left of the track: the floor");
            Assert.That(PcMenuScaleRow.TrackPosition(900f, 400f, 400f), Is.EqualTo(1f), "right of it: the top");
            // a move reads the pointer device's screen x, not the event's panel units (which a new size changes)
            Assert.That(PcMenuScaleRow.ScreenX(100f, 1.5f, true, 640f), Is.EqualTo(640f), "the device's x");
            Assert.That(PcMenuScaleRow.ScreenX(100f, 1.5f, false, 640f), Is.EqualTo(150f),
                "the event's, without a device");
        }

        // The loading screen's list box is window percent and holds its rows up to panel scale 1: its text follows
        // the setting below that and stops there above (the slider's top would clip its list).
        [Test]
        public void TheLoadingScreenFollowsTheScaleUpToWhatItsListHolds()
        {
            float saved = UserSettings.Current.UiScale;
            try
            {
                UserSettings.Current.UiScale = 0.5f;
                Assert.That(FFXU.Runtime.Setup.LoadingScreen.Scale, Is.EqualTo(0.4f).Within(1e-5f), "follows below");
                UserSettings.Current.UiScale = 1.62f;
                Assert.That(FFXU.Runtime.Setup.LoadingScreen.Scale, Is.EqualTo(1f).Within(1e-5f),
                    "held at its fit above");
            }
            finally { UserSettings.Current.UiScale = saved; }
        }

        // The Esc menu's box follows the setting on every open frame: at the smallest size it is its 100% size in panel
        // units (no huge box with tiny rows), at the top it fills the window.
        // Review of lane B280: a self-test scales the panel with Ui.SetScale without saving; boxes follow what the
        // panel draws, not the saved setting.
        [Test]
        public void BoxesFollowTheScaleTheUiDrawsNotOnlyTheSavedOne()
        {
            float saved = UserSettings.Current.UiScale;
            var host = new GameObject("Interface scale draw test");
            try
            {
                UserSettings.Current.UiScale = 1f;
                var ui = host.AddComponent<Ui>();
                Assert.That(ScaledBox.Setting(ui), Is.EqualTo(1f).Within(1e-6f), "unset: the saved setting");
                ui.SetScale(0.5f);
                Assert.That(ScaledBox.Setting(ui), Is.EqualTo(0.5f).Within(1e-6f), "the scale the panel is drawn at");
                Assert.That(UserSettings.Current.UiScale, Is.EqualTo(1f).Within(1e-6f), "not saved");
                Assert.That(ScaledBox.Setting(null), Is.EqualTo(1f).Within(1e-6f), "no UI: the saved setting");
            }
            finally
            {
                UserSettings.Current.UiScale = saved;
                UnityEngine.Object.DestroyImmediate(host);
            }
        }

        [Test]
        public void TheEscMenusBoxFollowsTheSetting()
        {
            float saved = UserSettings.Current.UiScale;
            try
            {
                UserSettings.Current.UiScale = 1f;
                OpenOptions();
                _view.FitShell();
                Assert.That(_view.ShellForTest.width, Is.EqualTo(0.84f).Within(1e-4f));
                var box = _view.BoxForTest;
                Assert.That(box.style.left.value.value, Is.EqualTo(8f).Within(0.01f));
                UserSettings.Current.UiScale = 0.27f;
                _view.FitShell();
                Assert.That(box.style.left.value.value, Is.EqualTo(50f - 84f * 0.27f / 2f).Within(0.01f),
                    "shrinks with the setting");
                UserSettings.Current.UiScale = 1.62f;
                _view.FitShell();
                Assert.That(box.style.left.value.value, Is.EqualTo(2f).Within(0.01f), "fills the window at the top");
            }
            finally { UserSettings.Current.UiScale = saved; }
        }

        // Lane B395: the class, not the one slider. A slider whose change rescales the layout it sits in applies on
        // release. Audio does not rescale the layout, so it may apply live. Subtitle size resizes the subtitle
        // windows, not this panel, so it may apply live. The census is the rows this panel builds.
        [Test]
        public void ASliderThatRescalesItsOwnLayoutAppliesOnRelease()
        {
            var options = OpenOptions();
            var scale = options.ScaleRowForTest;
            Assert.That(scale, Is.Not.Null, "the panel builds an Interface scale row");
            float saved = UserSettings.Current.UiScale;
            try
            {
                UserSettings.Current.UiScale = 1f;
                scale.PressForTest();
                scale.Dragged(InterfaceScale.ToPosition(0.55f));
                for (int i = 0; i < 40; i++) scale.Tick(true, i);
                Assert.That(UserSettings.Current.UiScale, Is.EqualTo(1f).Within(1e-6f),
                    "Interface scale rescales this panel, so a held drag writes nothing");
                scale.Release();
                Assert.That(UserSettings.Current.UiScale, Is.EqualTo(0.55f).Within(1e-4f));
            }
            finally { UserSettings.Current.UiScale = saved; }

            var sub = options.SubtitleScaleRowForTest;
            Assert.That(sub, Is.Not.Null, "the panel builds a Subtitle size row");
            // Subtitle size does not move this panel. Its live apply is the other half of the rule.
            float savedSub = UserSettings.Current.SubtitleScale;
            try
            {
                UserSettings.Current.SubtitleScale = 1f;
                sub.Dragged(FFXU.Runtime.UI.SubtitleScale.ToPosition(1.5f));
                Assert.That(UserSettings.Current.SubtitleScale, Is.EqualTo(1.5f).Within(1e-3f),
                    "Subtitle size does not rescale this panel, so it applies as it moves");
            }
            finally { UserSettings.Current.SubtitleScale = savedSub; }
        }

    }
}
