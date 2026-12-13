// FFXU (lane B273, ui-scale): the Interface scale's base size, range, slider mapping and Settings row.
using System;
using System.IO;
using FFXU.Runtime;
using FFXU.Runtime.UI;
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

        [SetUp] public void SetUp() => _dir = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"))).FullName;

        [TearDown]
        public void TearDown()
        {
            _view?.Dispose(); _view = null;
            if (_host != null) UnityEngine.Object.DestroyImmediate(_host);
            Directory.Delete(_dir, true);
        }

        [Test]
        public void HundredPercentDrawsAtEightTenthsOfTheOldSize()
        {
            Assert.That(InterfaceScale.Panel(1f), Is.EqualTo(0.8f).Within(1e-6f));
            Assert.That(InterfaceScale.Panel(0.5f), Is.EqualTo(0.4f).Within(1e-6f));
            Assert.That(InterfaceScale.Panel(0.3f), Is.EqualTo(0.24f).Within(1e-6f));
        }

        [Test]
        public void AnOldSettingsFileWithUiScaleOneGetsTheSmallerSizeAndStillReads100()
        {
            File.WriteAllText(Path.Combine(_dir, "settings.json"), "{\"UiScale\":1.0,\"Master\":0.7}");
            var settings = UserSettings.Load(_dir);
            Assert.That(settings.UiScale, Is.EqualTo(1f));
            Assert.That(InterfaceScale.Percent(settings.UiScale), Is.EqualTo("100%"));
            Assert.That(InterfaceScale.Panel(settings.UiScale), Is.EqualTo(0.8f).Within(1e-6f));
        }

        [TestCase(0.25f, 0.3f)]
        [TestCase(0.3f, 0.3f)]
        [TestCase(0.5f, 0.5f)]
        [TestCase(4f, 4f)]
        [TestCase(9f, 4f)]
        [TestCase(float.NaN, 1f)]
        [TestCase(float.PositiveInfinity, 1f)]
        [TestCase(-1f, 1f)]
        [TestCase(0f, 1f)]
        public void ClampsToThirtyToFourHundredPercent(float stored, float expected) =>
            Assert.That(InterfaceScale.Clamp(stored), Is.EqualTo(expected).Within(1e-6f));

        [Test]
        public void TheSettingsFileKeepsValuesBelowTheOldEightyPercentFloor()
        {
            File.WriteAllText(Path.Combine(_dir, "settings.json"), "{\"UiScale\":0.4}");
            Assert.That(UserSettings.Load(_dir).UiScale, Is.EqualTo(0.4f).Within(1e-6f));
            File.WriteAllText(Path.Combine(_dir, "settings.json"), "{\"UiScale\":3.5}");
            Assert.That(UserSettings.Load(_dir).UiScale, Is.EqualTo(3.5f).Within(1e-6f));
            File.WriteAllText(Path.Combine(_dir, "settings.json"), "{\"UiScale\":12}");
            Assert.That(UserSettings.Load(_dir).UiScale, Is.EqualTo(4f).Within(1e-6f));
            File.WriteAllText(Path.Combine(_dir, "settings.json"), "{\"UiScale\":0.1}");
            Assert.That(UserSettings.Load(_dir).UiScale, Is.EqualTo(0.3f).Within(1e-6f));
        }

        [Test]
        public void SliderEndsAndHundredPercentSitNearTheMiddle()
        {
            Assert.That(InterfaceScale.ToPosition(0.3f), Is.EqualTo(0f).Within(1e-5f));
            Assert.That(InterfaceScale.ToPosition(4f), Is.EqualTo(1f).Within(1e-5f));
            float hundred = InterfaceScale.ToPosition(1f);
            Assert.That(hundred, Is.InRange(0.4f, 0.6f), "100% sits near the middle of a log slider over 30%-400%");
            Assert.That(InterfaceScale.SnapPosition(0f), Is.EqualTo(0.3f).Within(1e-6f));
            Assert.That(InterfaceScale.SnapPosition(1f), Is.EqualTo(4f).Within(1e-6f));
            Assert.That(InterfaceScale.SnapPosition(hundred), Is.EqualTo(1f).Within(1e-6f));
        }

        [Test]
        public void SliderMappingIsMonotonicAndRoundTripsEveryStop()
        {
            float last = 0;
            for (int i = 0; i <= 1000; i++)
            {
                float v = InterfaceScale.SnapPosition(i / 1000f);
                Assert.That(v, Is.GreaterThanOrEqualTo(last), $"position {i / 1000f}");
                last = v;
            }
            foreach (float stop in InterfaceScale.Stops)
                Assert.That(InterfaceScale.SnapPosition(InterfaceScale.ToPosition(stop)), Is.EqualTo(stop).Within(1e-6f));
        }

        [Test]
        public void StopsAreRoundFivesBelowHundredTensToTwoHundredQuartersAbove()
        {
            var stops = InterfaceScale.Stops;
            Assert.That(stops[0], Is.EqualTo(0.3f).Within(1e-6f));
            Assert.That(stops[stops.Length - 1], Is.EqualTo(4f).Within(1e-6f));
            for (int i = 1; i < stops.Length; i++)
            {
                int a = Mathf.RoundToInt(stops[i - 1] * 100), b = Mathf.RoundToInt(stops[i] * 100);
                int want = a < 100 ? 5 : a < 200 ? 10 : 25;
                Assert.That(b - a, Is.EqualTo(want), $"{a}% -> {b}%");
            }
            Assert.That(Array.IndexOf(stops, 1f), Is.GreaterThan(0), "100% is a stop");
            // a drag lands on a stop, never between
            Assert.That(InterfaceScale.Snap(0.83f), Is.EqualTo(0.85f).Within(1e-6f));
            Assert.That(InterfaceScale.Snap(2.6f), Is.EqualTo(2.5f).Within(1e-6f));
        }

        [Test]
        public void StepsMoveOneStopAndHoldAtTheEnds()
        {
            Assert.That(InterfaceScale.Step(1f, -1), Is.EqualTo(0.95f).Within(1e-6f));
            Assert.That(InterfaceScale.Step(1f, 1), Is.EqualTo(1.1f).Within(1e-6f));
            Assert.That(InterfaceScale.Step(2f, 1), Is.EqualTo(2.25f).Within(1e-6f));
            Assert.That(InterfaceScale.Step(0.3f, -1), Is.EqualTo(0.3f).Within(1e-6f));
            Assert.That(InterfaceScale.Step(4f, 1), Is.EqualTo(4f).Within(1e-6f));
            Assert.That(InterfaceScale.Step(1.15f, 1), Is.EqualTo(1.2f).Within(1e-6f), "an old 115% goes to the next stop up");
            Assert.That(InterfaceScale.Step(1.15f, -1), Is.EqualTo(1.1f).Within(1e-6f));
        }

        [Test]
        public void LargeSettingsAreDrawnAtMostTheLargestCheckedSize()
        {
            Assert.That(InterfaceScale.Panel(4f), Is.EqualTo(InterfaceScale.MaxPanelScale).Within(1e-6f));
            Assert.That(InterfaceScale.Capped(4f), Is.True);
            Assert.That(InterfaceScale.Capped(1.5f), Is.False);
            Assert.That(PcMenuScaleRow.Label(4f), Does.StartWith("400% (fits at"));
            Assert.That(PcMenuScaleRow.Label(1f), Is.EqualTo("100%"));
        }

        [TestCase("150", 1.5f)]
        [TestCase("150%", 1.5f)]
        [TestCase("1.5", 1.5f)]
        [TestCase("30", 0.3f)]
        [TestCase("4", 4f)]
        [TestCase("1000", 4f)]
        public void ParsesPercentOrFactor(string text, float expected) =>
            Assert.That(InterfaceScale.Parse(text), Is.EqualTo(expected).Within(1e-6f));

        [Test]
        public void TheSettingsRowIsASliderThatStepsAndDrags()
        {
            float saved = UserSettings.Current.UiScale;
            try
            {
                UserSettings.Current.UiScale = 1f;
                _host = new GameObject("Interface scale test");
                var ui = _host.AddComponent<Ui>();
                _view = new PauseView(new VisualElement(), ui);
                _view.OpenForTest();
                var options = _view.Options;
                options.SuppressSaveForTest = true;
                options.Show(null, null);
                var row = options.ScaleRowForTest;
                Assert.That(row, Is.Not.Null);
                Assert.That(row.Root.Q<Slider>(), Is.Not.Null, "the row is a slider");
                Assert.That(options.TryRowTextForTest(OptionsPanel.InterfacePage, "Interface scale", out string text), Is.True);
                Assert.That(text, Is.EqualTo("100%"));
                Assert.That(row.Position, Is.EqualTo(InterfaceScale.ToPosition(1f)).Within(1e-5f));
                // Left/Right (and the pad) step a stop
                Assert.That(options.FocusAndStepRowForTest(OptionsPanel.InterfacePage, "Interface scale", -1), Is.True);
                Assert.That(UserSettings.Current.UiScale, Is.EqualTo(0.95f).Within(1e-6f));
                Assert.That(row.ValueText, Is.EqualTo("95%"));
                for (int i = 0; i < 40; i++) options.FocusAndStepRowForTest(OptionsPanel.InterfacePage, "Interface scale", -1);
                Assert.That(UserSettings.Current.UiScale, Is.EqualTo(0.3f).Within(1e-6f), "below the old 80% floor");
                // a drag (no held pointer here: applies at once) snaps to a stop
                row.Dragged(1f);
                Assert.That(UserSettings.Current.UiScale, Is.EqualTo(4f).Within(1e-6f));
                Assert.That(row.ValueText, Does.StartWith("400%"));
                row.Dragged(InterfaceScale.ToPosition(1.02f));
                Assert.That(UserSettings.Current.UiScale, Is.EqualTo(1f).Within(1e-6f));
                // above 106% (panel scale 0.85) the Esc menu's box takes nearly the whole window, so its rows fit
                _view.FitShell();
                Assert.That(_view.LargeShellForTest, Is.False, "100%");
                options.FocusAndStepRowForTest(OptionsPanel.InterfacePage, "Interface scale", 1);
                for (int i = 0; i < 4; i++) options.FocusAndStepRowForTest(OptionsPanel.InterfacePage, "Interface scale", 1);
                Assert.That(UserSettings.Current.UiScale, Is.EqualTo(1.5f).Within(1e-6f));
                _view.FitShell();
                Assert.That(_view.LargeShellForTest, Is.True, "150%");
            }
            finally { UserSettings.Current.UiScale = saved; }
        }
    }
}
