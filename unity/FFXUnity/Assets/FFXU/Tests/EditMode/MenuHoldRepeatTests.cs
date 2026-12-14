// FFXU (lane B359, hold-repeat): tests for shared menu hold-repeat pacing, acceleration, single-tap
// invariance, PauseView/Settings repeat, and Settings › Controls › Menu repeat speed button row.
using System;
using System.IO;
using FFXU.Runtime;
using FFXU.Runtime.UI;
using FFXU.Runtime.UI.FieldMenu;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.UIElements;

namespace FFXU.Tests
{
    public sealed class MenuHoldRepeatTests
    {
        private GameObject _host;
        private PauseView _view;

        [TearDown]
        public void TearDown()
        {
            _view?.Dispose();
            _view = null;
            if (_host != null) UnityEngine.Object.DestroyImmediate(_host);
        }

        private void BuildPauseView()
        {
            _host = new GameObject("MenuHoldRepeat test");
            var ui = _host.AddComponent<Ui>();
            var root = new VisualElement();
            _view = new PauseView(root, ui);
        }

        [Test]
        public void MenuLayoutNavRepeatMeetsX1RateAndAcceleratesOverTwoSecondsIn50RowList()
        {
            // Default Fast profile: hold Down for 2.0 s at 60 Hz in a 50-row list.
            var rep = default(MenuNavRepeat);
            int row = 0;
            const int maxRow = 49;
            double firstRepeatAt = -1;
            int firstSecondSteps = 0;
            int secondSecondSteps = 0;
            const int frames = 120;
            const double dt = 1.0 / 60.0;
            for (int f = 0; f < frames; f++)
            {
                double elapsed = f * dt;
                var dir = MenuLayoutNav.StepRepeat(ref rep, MenuNavDirection.Down, 10.0 + elapsed);
                if (dir == MenuNavDirection.Down)
                {
                    if (f > 0 && firstRepeatAt < 0) firstRepeatAt = elapsed;
                    if (row < maxRow) row++;
                    if (elapsed < 1.0) firstSecondSteps++;
                    else secondSecondSteps++;
                }
            }

            Assert.That(firstRepeatAt, Is.InRange(0.16, 0.25),
                $"first repeat delay ({firstRepeatAt:F3}s) should match the shared Fast profile (0.16..0.25s)");
            Assert.That(row, Is.GreaterThanOrEqualTo(32),
                $"holding Down 2.0s in a 50-row list moved only {row} rows (sec1={firstSecondSteps}, sec2={secondSecondSteps})");
            Assert.That(secondSecondSteps, Is.GreaterThan(firstSecondSteps + 8),
                $"long hold must accelerate in 2nd second (sec1={firstSecondSteps}, sec2={secondSecondSteps})");
        }

        [Test]
        public void AllPresetsShareOneRuleAndIncreaseMonotonically()
        {
            int[] rowsInTwoSeconds = new int[3];
            for (int p = 0; p < 3; p++)
            {
                MenuRepeat.Apply((MenuRepeatSpeed)p);
                var rep = default(MenuNavRepeat);
                var raw = default(MenuRepeatState);
                int navSteps = 0;
                int rawSteps = 0;
                for (int f = 0; f < 120; f++)
                {
                    double t = 10.0 + f * (1.0 / 60.0);
                    if (MenuLayoutNav.StepRepeat(ref rep, MenuNavDirection.Down, t) == MenuNavDirection.Down) navSteps++;
                    if (raw.Step(2, t)) rawSteps++;
                }
                Assert.That(navSteps, Is.EqualTo(rawSteps),
                    $"preset {(MenuRepeatSpeed)p}: MenuLayoutNav must share the exact same cadence as MenuRepeatState");
                rowsInTwoSeconds[p] = navSteps;
            }
            Assert.That(rowsInTwoSeconds[0], Is.InRange(24, 32), $"Normal 2.0s steps ({rowsInTwoSeconds[0]})");
            Assert.That(rowsInTwoSeconds[1], Is.InRange(35, 44), $"Fast 2.0s steps ({rowsInTwoSeconds[1]})");
            Assert.That(rowsInTwoSeconds[2], Is.InRange(45, 58), $"Fastest 2.0s steps ({rowsInTwoSeconds[2]})");
            Assert.That(rowsInTwoSeconds[1], Is.GreaterThan(rowsInTwoSeconds[0]));
            Assert.That(rowsInTwoSeconds[2], Is.GreaterThan(rowsInTwoSeconds[1]));
        }

        [Test]
        public void MenuLayoutNavSingleTapMovesExactOneRowOnAllPresets()
        {
            foreach (MenuRepeatSpeed preset in new[] { MenuRepeatSpeed.Normal, MenuRepeatSpeed.Fast, MenuRepeatSpeed.Fastest })
            {
                MenuRepeat.Apply(preset);
                var rep = default(MenuNavRepeat);
                int moved = 0;
                // 100 ms tap at 60 Hz (6 frames held, then released)
                for (int f = 0; f < 6; f++)
                    if (MenuLayoutNav.StepRepeat(ref rep, MenuNavDirection.Down, 10.0 + f * (1.0 / 60.0)) == MenuNavDirection.Down)
                        moved++;
                MenuLayoutNav.StepRepeat(ref rep, MenuNavDirection.None, 10.12);
                Assert.That(moved, Is.EqualTo(1), $"{preset}: a 100 ms tap must move exact 1 row");
            }
        }

        [Test]
        public void ControlsPageHasMenuRepeatSpeedButtonRowWithDefaultFastAndAppliesLive()
        {
            BuildPauseView();
            var options = _view.Options;
            options.Show(null, null);
            options.SetCategory(OptionsPanel.ControlsPage);

            Assert.That(options.TryRowTextForTest(OptionsPanel.ControlsPage, "Menu repeat speed", out string text), Is.True,
                "Settings › Controls must contain a 'Menu repeat speed' row");
            Assert.That(text, Is.EqualTo("Fast"), "default Menu repeat speed must be Fast");
            var row = options.RepeatSpeedRowForTest;
            Assert.That(row, Is.Not.Null, "Menu repeat speed must be a PcMenuChoiceRow button group");
            Assert.That(row.Count, Is.EqualTo(3));
            Assert.That(row.Chosen, Is.EqualTo((int)MenuRepeatSpeed.Fast));
            Assert.That(MenuRepeat.Current, Is.EqualTo(MenuRepeatSpeed.Fast));

            // Stepping Right switches live to Fastest and updates UserSettings.
            Assert.That(options.FocusAndStepRowForTest(OptionsPanel.ControlsPage, "Menu repeat speed", 1), Is.True);
            Assert.That(UserSettings.Current.MenuRepeatSpeed, Is.EqualTo((int)MenuRepeatSpeed.Fastest));
            Assert.That(MenuRepeat.Current, Is.EqualTo(MenuRepeatSpeed.Fastest));
            Assert.That(row.ValueText, Is.EqualTo("Fastest"));

            // Clicking button 0 switches live to Normal.
            row.ClickForTest(0);
            Assert.That(UserSettings.Current.MenuRepeatSpeed, Is.EqualTo((int)MenuRepeatSpeed.Normal));
            Assert.That(MenuRepeat.Current, Is.EqualTo(MenuRepeatSpeed.Normal));
            Assert.That(row.ValueText, Is.EqualTo("Normal"));

            // Persists and reloads cleanly.
            UserSettings.Current.Save(Paths.Data);
            var reloaded = UserSettings.Load(Paths.Data);
            Assert.That(reloaded.MenuRepeatSpeed, Is.EqualTo((int)MenuRepeatSpeed.Normal));
        }

        [Test]
        public void MenuRepeatCliOverrideWinsOverSavedSetting()
        {
            var saved = new UserSettings { MenuRepeatSpeed = (int)MenuRepeatSpeed.Normal };
            var overridden = saved.WithOverrides(k => k == "menu-repeat" ? "fastest" : null, _ => false);
            Assert.That(overridden.MenuRepeatSpeed, Is.EqualTo((int)MenuRepeatSpeed.Fastest));

            var invalid = saved.WithOverrides(k => k == "menu-repeat" ? "bogus" : null, _ => false);
            Assert.That(invalid.MenuRepeatSpeed, Is.EqualTo((int)MenuRepeatSpeed.Normal));
        }

        [Test]
        public void PauseViewSettingsRepeatsWhenDirectionHeldAndDoesNotAllocate()
        {
            BuildPauseView();
            _view.WarmUp(null);
            _view.OpenForTest();
            _view.SelectHome(PauseView.HomeRow.Settings);
            var options = _view.Options;
            options.SetCategory(OptionsPanel.GraphicsPage);
            options.Navigate(false, false, false, true, false); // enter rows at index 0
            int startRow = options.SelectedRowForTest;
            int totalRows = options.RowCountForTest;
            Assert.That(totalRows, Is.GreaterThanOrEqualTo(10), "Graphics page must have enough rows to scroll");

            // Hold Down for 0.6 s at 60 Hz -> must advance multiple rows without wrapping prematurely.
            int steps = 0;
            int prev = startRow;
            for (int f = 0; f < 36; f++)
            {
                _view.StepHeldDirectionForTest(2, 10.0 + f * (1.0 / 60.0));
                int cur = options.SelectedRowForTest;
                if (cur != prev) { steps++; prev = cur; }
            }
            _view.StepHeldDirectionForTest(0, 10.7);
            Assert.That(steps, Is.GreaterThanOrEqualTo(5),
                $"holding Down 0.6s in Settings › Graphics should advance >= 5 rows (moved {steps})");

            // Zero allocation check for steady-state held/idle ticks.
            _view.StepHeldDirectionForTest(0, 20.0);
            Assert.That(Allocations.Least(() => _view.StepHeldDirectionForTest(0, 20.1)), Is.Zero);
        }

        [Test]
        public void PauseViewTapOnOtherAxisWhileHoldingDirectionIsNotSwallowed()
        {
            var prevBg = InputSystem.settings.backgroundBehavior;
            InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            var kb = InputSystem.AddDevice<Keyboard>("HoldRepeatAxisTestKb");
            kb.MakeCurrent();
            try
            {
                BuildPauseView();
                _view.WarmUp(null);
                _view.OpenForTest();
                _view.SelectHome(PauseView.HomeRow.Settings);
                var options = _view.Options;
                options.SetCategory(OptionsPanel.GraphicsPage);
                Assert.That(options.SelectedRowForTest, Is.EqualTo(-1), "starts on category column");

                // Frame 0: idle
                InputSystem.QueueStateEvent(kb, new KeyboardState());
                InputSystem.Update();
                _view.PollOpenKeysForTest(kb, null, 10.00);

                // Frame 1: press and hold Down (moves category column down one)
                InputSystem.QueueStateEvent(kb, new KeyboardState(Key.DownArrow));
                InputSystem.Update();
                _view.PollOpenKeysForTest(kb, null, 10.02);
                Assert.That(options.SelectedRowForTest, Is.EqualTo(-1), "Down stays in category column");

                // Frame 2: while STILL holding Down, tap Right to enter rows -> must NOT be swallowed!
                InputSystem.QueueStateEvent(kb, new KeyboardState(Key.DownArrow, Key.RightArrow));
                InputSystem.Update();
                _view.PollOpenKeysForTest(kb, null, 10.04);
                Assert.That(options.SelectedRowForTest, Is.GreaterThanOrEqualTo(0),
                    "tapping Right while Down is still held must enter the rows instead of being swallowed");

                // Frame 3: release Right while Down is still held -> must NOT synthesize a spurious Down step!
                int rowBeforeRelease = options.SelectedRowForTest;
                InputSystem.QueueStateEvent(kb, new KeyboardState(Key.DownArrow));
                InputSystem.Update();
                _view.PollOpenKeysForTest(kb, null, 10.08);
                Assert.That(options.SelectedRowForTest, Is.EqualTo(rowBeforeRelease),
                    "releasing Right while Down stays held must not synthesize a premature Down step");
            }
            finally
            {
                if (kb != null && kb.added) InputSystem.RemoveDevice(kb);
                InputSystem.settings.backgroundBehavior = prevBg;
            }
        }

        [Test]
        public void MenuRepeatDirectionsHandlesSameFrameReleaseRepressAndZeroAlloc()
        {
            var dirs = default(MenuRepeatDirections);
            // Press Down at t=10.00 -> fires once.
            Assert.That(dirs.StepMask(2, 2, 10.00), Is.EqualTo(2));
            // Held at t=10.05 -> waiting for initial delay (200 ms).
            Assert.That(dirs.StepMask(2, 0, 10.05), Is.EqualTo(0));
            // Release+repress of Down inside a single poll at t=10.08 -> held=2, fresh=2 -> fires immediately!
            Assert.That(dirs.StepMask(2, 2, 10.08), Is.EqualTo(2));
            // Initial delay restarted at 10.08, so t=10.22 (140 ms later) must NOT fire yet.
            Assert.That(dirs.StepMask(2, 0, 10.22), Is.EqualTo(0));
            // Fires at t=10.28 (200 ms after 10.08).
            Assert.That(dirs.StepMask(2, 0, 10.28), Is.EqualTo(2));
            // Same-frame press+release tap on Right while Down is held -> emits Right without disturbing Down.
            Assert.That(dirs.StepMask(2, 8, 10.30), Is.EqualTo(8));
            // Zero allocation check on active repeating & held ticks.
            double t = 10.40;
            Assert.That(Allocations.Least(() =>
            {
                t += 0.016;
                dirs.StepMask(2, 0, t);
            }), Is.Zero);
        }

        [Test]
        public void OldSettingsJsonWithoutMenuRepeatSpeedDefaultsToFast()
        {
            string oldJson = "{\n  \"Speed\": 2.0,\n  \"ClickToMove\": true\n}\n";
            File.WriteAllText(Path.Combine(Paths.Data, "settings.json"), oldJson);
            var loaded = UserSettings.Load(Paths.Data);
            Assert.That(loaded.MenuRepeatSpeed, Is.EqualTo((int)MenuRepeatSpeed.Fast),
                "an old settings.json missing MenuRepeatSpeed must default to Fast");
        }
    }
}
