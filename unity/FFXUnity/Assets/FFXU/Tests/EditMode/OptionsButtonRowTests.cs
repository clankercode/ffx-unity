using System;
using FFXU.Runtime;
using FFXU.Runtime.UI;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Tests
{
    /// <summary>
    /// Lane B318 (speed-16x): the Settings page's button row (<see cref="PcMenuChoiceRow"/>), its pick logic, and the Game
    /// speed row built from it (a button per speed of <see cref="UserSettings.Speeds"/>).
    /// </summary>
    public sealed class OptionsButtonRowTests
    {
        private GameObject _host;
        private PauseView _view;
        private double _speed;

        [SetUp]
        public void SetUp()
        {
            _speed = UserSettings.Current.Speed;
            _host = new GameObject("button row test");
            var ui = _host.AddComponent<Ui>(); // Awake does not run in EditMode: only the helpers are used
            _view = new PauseView(new VisualElement(), ui);
            _view.OpenForTest();
            _view.Options.SuppressSaveForTest = true;
        }

        [TearDown]
        public void TearDown()
        {
            UserSettings.Current.Speed = _speed;
            _view?.Dispose(); _view = null;
            if (_host != null) UnityEngine.Object.DestroyImmediate(_host);
        }

        [Test]
        public void AStepTakesTheNeighbourAndWrapsOrStaysAtTheEnds()
        {
            Assert.That(PcMenuChoiceRow.Step(2, 1, 4, true), Is.EqualTo(3));
            Assert.That(PcMenuChoiceRow.Step(3, 1, 4, true), Is.EqualTo(0), "Right at the last is the first");
            Assert.That(PcMenuChoiceRow.Step(0, -1, 4, true), Is.EqualTo(3), "Left at the first is the last");
            Assert.That(PcMenuChoiceRow.Step(3, 1, 4, false), Is.EqualTo(3), "or stays at the end");
            Assert.That(PcMenuChoiceRow.Step(0, -1, 4, false), Is.EqualTo(0));
            Assert.That(PcMenuChoiceRow.Step(2, 0, 4, true), Is.EqualTo(2), "no step");
            Assert.That(PcMenuChoiceRow.Step(2, 1, 1, true), Is.EqualTo(0), "one choice");
            Assert.That(PcMenuChoiceRow.Step(2, 1, 0, true), Is.EqualTo(0), "no choice");
            Assert.That(PcMenuChoiceRow.Keep(9, 4), Is.EqualTo(3), "an index past the choices is the last");
            Assert.That(PcMenuChoiceRow.Keep(-2, 4), Is.EqualTo(0));
            Assert.That(PcMenuChoiceRow.Keep(1, 0), Is.EqualTo(0));
        }

        [Test]
        public void AStepPicksAndAppliesTheNeighbourAndMarksIt()
        {
            int chosen = 1, writes = 0, last = -1;
            var parent = new VisualElement();
            var row = new PcMenuChoiceRow(parent, "Things", new[] { "a", "b", "c", "d" }, () => chosen, i => { chosen = i; writes++; last = i; }, -1, null, null, false);
            Assert.That(row.Count, Is.EqualTo(4));
            Assert.That(row.Chosen, Is.EqualTo(1));
            Assert.That(row.ValueText, Is.EqualTo("b"));
            Assert.That(row.Buttons[1].ClassListContains("pc-choice-on"), Is.True, "the chosen one is marked");
            Assert.That(row.Buttons[0].ClassListContains("pc-choice-on"), Is.False);
            row.Step(1);
            Assert.That((chosen, writes, last), Is.EqualTo((2, 1, 2)));
            Assert.That(row.ValueText, Is.EqualTo("c"));
            Assert.That(row.Buttons[2].ClassListContains("pc-choice-on"), Is.True);
            Assert.That(row.Buttons[1].ClassListContains("pc-choice-on"), Is.False, "only one is marked");
            row.Step(-1); row.Step(-1);
            Assert.That(chosen, Is.EqualTo(0));
            row.Step(-1);
            Assert.That(chosen, Is.EqualTo(0), "stays at the end");
            Assert.That(writes, Is.EqualTo(3), "a step that changes nothing applies nothing");
            row.Step(0);
            Assert.That(writes, Is.EqualTo(3));
            row.Pick(3);
            Assert.That((chosen, row.ValueText), Is.EqualTo((3, "d")));
            row.Pick(99);
            Assert.That(chosen, Is.EqualTo(3), "a pick past the choices is the last");
            // the value can change from elsewhere (the speed keys): the next refresh follows it
            chosen = 1;
            row.Refresh();
            Assert.That(row.Buttons[1].ClassListContains("pc-choice-on"), Is.True);
            Assert.That(row.Buttons[3].ClassListContains("pc-choice-on"), Is.False);
        }

        [Test]
        public void AClickGoesThroughThePageWhenItHasOne()
        {
            int chosen = 0, told = -1, toldCount = 0;
            var parent = new VisualElement();
            var row = new PcMenuChoiceRow(parent, "Things", new[] { "a", "b", "c" }, () => chosen, i => chosen = i, -1, null, i => { told = i; toldCount++; });
            row.ClickForTest(2);
            Assert.That((told, toldCount), Is.EqualTo((2, 1)), "the page is told, once");
            Assert.That(chosen, Is.EqualTo(0), "and applies it its own way (the page's cursor and save come with it)");
            var plain = new PcMenuChoiceRow(new VisualElement(), "Things", new[] { "a", "b", "c" }, () => chosen, i => chosen = i);
            plain.ClickForTest(1);
            Assert.That(plain.Chosen, Is.EqualTo(1), "without a page the click applies the pick itself");
        }

        [Test]
        public void AnUnavailableChoiceIsGreyedSkippedAndNeverPicked()
        {
            // Lane B439: Yuna's row (FFX / FFX-2 / Wedding dress) greys FFX-2 alone when FFX2_Data.vbf is missing.
            int chosen = 0, told = -1, toldCount = 0;
            bool middleOk = false;
            var row = new PcMenuChoiceRow(new VisualElement(), "Yuna", new[] { "FFX", "FFX-2", "Wedding dress" }, () => chosen,
                i => chosen = i, -1, null, i => { told = i; toldCount++; chosen = i; }, wrap: true);
            Assert.That(row.Buttons[1].ClassListContains("pc-choice-unavailable"), Is.False, "no availability: nothing greyed");
            row.ChoiceAvailable = i => i != 1 || middleOk;
            Assert.That(row.Buttons[1].ClassListContains("pc-choice-unavailable"), Is.True, "FFX-2 greyed");
            Assert.That(row.Buttons[0].ClassListContains("pc-choice-unavailable"), Is.False);
            Assert.That(row.Buttons[2].ClassListContains("pc-choice-unavailable"), Is.False, "wedding dress stays live");
            row.Step(1);
            Assert.That(chosen, Is.EqualTo(2), "Right from FFX passes over FFX-2");
            row.Step(1);
            Assert.That(chosen, Is.EqualTo(0), "and wraps back to FFX");
            row.Step(-1);
            Assert.That(chosen, Is.EqualTo(2), "Left from FFX wraps to the wedding dress");
            row.ClickForTest(1);
            Assert.That((chosen, toldCount), Is.EqualTo((2, 0)), "a click on the greyed button does nothing");
            row.Pick(1);
            Assert.That(chosen, Is.EqualTo(2), "nor does a pick");
            Assert.That(row.Wheel(1f), Is.True);
            Assert.That((told, chosen), Is.EqualTo((0, 0)), "the wheel passes over it too");
            middleOk = true;
            row.Refresh();
            Assert.That(row.Buttons[1].ClassListContains("pc-choice-unavailable"), Is.False, "archive back: FFX-2 live again");
            row.Step(1);
            Assert.That(chosen, Is.EqualTo(1));
            row.ChoiceAvailable = null;
            Assert.That(row.Buttons[1].ClassListContains("pc-choice-unavailable"), Is.False);
            // a row whose every other button is unavailable keeps its choice
            int only = 0;
            var lone = new PcMenuChoiceRow(new VisualElement(), "Lone", new[] { "a", "b", "c" }, () => only, i => only = i);
            lone.ChoiceAvailable = i => i == 0;
            lone.Step(1);
            lone.Step(-1);
            Assert.That(only, Is.EqualTo(0));
            // refreshing an unchanged row allocates nothing
            Allocations.None("PcMenuChoiceRow.Refresh with availability", () => lone.Refresh());
        }

        [Test]
        public void WheelRoutesThroughThePageHandlerAndRespectsWrap()
        {
            int chosen = 1, told = -1, toldCount = 0;
            var row = new PcMenuChoiceRow(new VisualElement(), "Things", new[] { "a", "b", "c" }, () => chosen, i => chosen = i, -1, null, i => { told = i; toldCount++; }, wrap: true);
            Assert.That(row.Wheel(0f), Is.False, "no vertical wheel delta is ignored");
            Assert.That(row.Wheel(-1f), Is.True, "wheel up steps forward");
            Assert.That((told, toldCount, chosen), Is.EqualTo((2, 1, 1)), "wheel up notifies the page handler instead of bypassing it");
            chosen = 0;
            Assert.That(row.Wheel(1f), Is.True, "wheel down at index 0 wraps to last");
            Assert.That((told, toldCount), Is.EqualTo((2, 2)));
            // non-wrapping row at an end consumes the wheel notch without calling the page handler
            int clampedChosen = 0, clampedTold = 0;
            var clamped = new PcMenuChoiceRow(new VisualElement(), "Clamped", new[] { "a", "b" }, () => clampedChosen, i => clampedChosen = i, -1, null, _ => clampedTold++, wrap: false);
            Assert.That(clamped.Wheel(1f), Is.True);
            Assert.That(clampedTold, Is.EqualTo(0));
            // on the live Game speed row, wheel updates speed and focuses the row through OptionsPanel.PickChoice
            var options = _view.Options;
            options.Show(null, null);
            options.SetSpeed(2);
            Assert.That(options.SpeedRowForTest.Wheel(-1f), Is.True);
            Assert.That(UserSettings.Current.Speed, Is.EqualTo(3.0));
            Assert.That(options.SpeedRowForTest.Root.ClassListContains("ui-row-selected"), Is.True, "wheel focuses the Game speed row through PickChoice");
        }

        [Test]
        public void TheGameSpeedRowHasAButtonPerSpeedAndStepsThroughTheList()
        {
            var options = _view.Options;
            options.Show(null, null);
            var row = options.SpeedRowForTest;
            Assert.That(row, Is.Not.Null);
            Assert.That(UserSettings.Speeds, Is.EqualTo(new[] { 0.25, 0.5, 1, 1.5, 2, 3, 4, 8, 12, 16 }));
            Assert.That(row.Count, Is.EqualTo(UserSettings.Speeds.Length));
            for (int i = 0; i < row.Count; i++)
                Assert.That(row.Buttons[i].text, Is.EqualTo(UserSettings.SpeedLabels[i]), "button " + i);
            options.SetSpeed(2); // a known start (the speed keys' way: stored, and the row follows)
            Assert.That(row.ValueText, Is.EqualTo("2×"));
            // Left/Right on the row (as the keyboard and the pad give them) pick and apply at once
            Assert.That(options.FocusAndStepRowForTest(OptionsPanel.GamePage, "Game speed", 1), Is.True);
            Assert.That(UserSettings.Current.Speed, Is.EqualTo(3.0), "Right from x2 is x3");
            Assert.That(row.ValueText, Is.EqualTo("3×"));
            Assert.That(options.TryRowTextForTest(OptionsPanel.GamePage, "Game speed", out string text), Is.True);
            Assert.That(text, Is.EqualTo("3×"), "the row's value is the chosen button");
            Assert.That(options.FocusAndStepRowForTest(OptionsPanel.GamePage, "Game speed", -1), Is.True);
            Assert.That(UserSettings.Current.Speed, Is.EqualTo(2.0));
            // confirm (Enter, the pad's South) is the next choice, as on every Settings row
            options.ConfirmRowForTest(OptionsPanel.GamePage, "Game speed");
            Assert.That(UserSettings.Current.Speed, Is.EqualTo(3.0));
            // a click picks that speed, at once
            row.ClickForTest(0);
            Assert.That((UserSettings.Current.Speed, row.Chosen, row.ValueText), Is.EqualTo((0.25, 0, "¼×")));
            row.ClickForTest(row.Count - 1);
            Assert.That((UserSettings.Current.Speed, row.ValueText), Is.EqualTo((16.0, "16×")));
            // from the list's ends: Right at x16 is x0.25 and Left at x0.25 is x16, as the other rows wrap
            options.FocusAndStepRowForTest(OptionsPanel.GamePage, "Game speed", 1);
            Assert.That(UserSettings.Current.Speed, Is.EqualTo(0.25));
            options.FocusAndStepRowForTest(OptionsPanel.GamePage, "Game speed", -1);
            Assert.That(UserSettings.Current.Speed, Is.EqualTo(16.0));
        }

        [Test]
        public void TheGameSpeedRowFollowsTheSpeedKeys()
        {
            var options = _view.Options;
            options.Show(null, null);
            var row = options.SpeedRowForTest;
            // the speed keys' step stores the speed and tells the page (PauseView.StepSpeed): the marked button follows
            options.SetSpeed(3);
            Assert.That(UserSettings.Current.Speed, Is.EqualTo(3.0));
            Assert.That(row.Chosen, Is.EqualTo(Array.IndexOf(UserSettings.Speeds, 3.0)));
            Assert.That(row.ValueText, Is.EqualTo("3×"));
            // a saved speed that is not one of the buttons is the nearest one on the page (as far from two: the slower)
            options.SetSpeed(6);
            Assert.That(row.ValueText, Is.EqualTo("4×"));
            options.SetSpeed(14);
            Assert.That(row.ValueText, Is.EqualTo("12×"));
        }

        [Test]
        public void StepsClicksAndRefreshesDoNotAllocate()
        {
            var parent = new VisualElement();
            int chosen = 2;
            var row = new PcMenuChoiceRow(parent, "Speed", UserSettings.SpeedLabels, () => chosen, i => chosen = i, 5);
            row.Step(1); row.Step(-1); row.Wheel(-1f); row.Wheel(1f); row.Refresh(); row.Select(true); row.Select(false);
            Assert.That(Allocations.Least(() =>
            {
                row.Step(1); row.Step(-1); row.Wheel(-1f); row.Wheel(1f); row.Pick(0); row.Pick(9); row.Refresh(); row.Select(true); row.Select(false);
            }), Is.Zero);
            Assert.That(row.Count, Is.EqualTo(10));
        }
    }
}
