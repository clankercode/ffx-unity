// FFXU (lane B453, esc-menu-shell): the window shell's parts on their own: key badges as text and the crumbs' links.
#nullable enable
using FFXU.Runtime;
using FFXU.Runtime.UI;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Tests.EditMode
{
    public sealed class EscShellTests
    {
        [Test]
        public void KeyBadgesReadAsTheOldTextLineAndWordsOnlyHintsHaveNoBrackets()
        {
            var hints = new[]
            {
                new KeyHint(KeyBadgeRow.Esc, "Back"), new KeyHint(KeyBadgeRow.UpDown, "Select"),
                new KeyHint("", "Blank uses default"),
            };
            Assert.That(KeyBadgeRow.Format(hints), Is.EqualTo("[Esc] Back    [↑↓] Select    Blank uses default"));
            Assert.That(KeyBadgeRow.Format(null), Is.Empty);
            Assert.That(KeyBadgeRow.PadEast(false), Is.EqualTo("B"));
            Assert.That(KeyBadgeRow.PadEast(true), Is.EqualTo("○"));
            Assert.That(KeyBadgeRow.PadStart(false), Is.EqualTo("Menu"));
            Assert.That(KeyBadgeRow.PadStart(true), Is.EqualTo("Options"));
        }

        [Test]
        public void ABadgeRowShowsOnlyItsHintsAndOnlyActionsTakeClicks()
        {
            var parent = new VisualElement();
            var row = new KeyBadgeRow(parent, "test-keys", 4);
            int backs = 0;
            row.Show(new[] { new KeyHint(KeyBadgeRow.Esc, "Back", () => backs++), new KeyHint(KeyBadgeRow.UpDown, "Select") });
            Assert.That(row.Count, Is.EqualTo(2));
            Assert.That(row.Text, Is.EqualTo("[Esc] Back    [↑↓] Select"));
            Assert.That(row.Item(2).style.display.value, Is.EqualTo(DisplayStyle.None), "unused badges are hidden");
            Assert.That(row.ClickForTest(0), Is.True);
            Assert.That(backs, Is.EqualTo(1));
            Assert.That(row.ClickForTest(1), Is.False, "a hint without an action is not a button");
            Assert.That(row.Item(1).pickingMode, Is.EqualTo(PickingMode.Ignore));
            Assert.That(row.ClickForTest(3), Is.False);
        }

        [Test]
        public void CrumbsLinkOnlyTheLevelsAboveThePage()
        {
            var crumbs = new VisualElement();
            var buttons = new VisualElement();
            var shell = new ShellHeader(crumbs, buttons);
            int clicked = -1, closes = 0;
            shell.CrumbClicked = i => clicked = i;
            shell.Close = () => closes++;
            shell.Crumbs(2, "Settings", "Display");
            Assert.That(shell.Text, Is.EqualTo("FFX|U › Settings › Display"));
            Assert.That(shell.CrumbCount, Is.EqualTo(3));
            Assert.That(shell.Crumb(1).ClassListContains("shell-crumb-link"), Is.True);
            Assert.That(shell.Crumb(2).ClassListContains("shell-crumb-link"), Is.False);
            Assert.That(shell.Crumb(2).ClassListContains("shell-crumb-current"), Is.True);
            Assert.That(shell.ClickCrumbForTest(2), Is.False);
            Assert.That(shell.ClickCrumbForTest(1), Is.True);
            Assert.That(clicked, Is.EqualTo(1));
            shell.Crumbs(0);
            Assert.That(shell.Text, Is.EqualTo("FFX|Unity"));
            Assert.That(shell.Crumb(1).style.display.value, Is.EqualTo(DisplayStyle.None));
            Assert.That(shell.CloseButton.focusable, Is.False, "the shell's buttons never take Tab's focus");
            Assert.That(shell.CloseButton.text, Is.EqualTo("×"));
        }
        // ---- review: the shell's Back and the Settings crumb during a Controls key capture ----

        private GameObject? _host;
        private PauseView? _view;

        [TearDown]
        public void TearDown()
        {
            _view?.Dispose(); _view = null;
            if (_host != null) UnityEngine.Object.DestroyImmediate(_host);
            _host = null;
        }

        [Test]
        public void TheHomeCrumbIsTheLongFormAloneAndTheShortFormWithMoreCrumbs()
        {
            _host = new GameObject("Esc shell brand test");
            var ui = _host.AddComponent<Ui>();
            _view = new PauseView(new VisualElement(), ui);
            _view.OpenForTest();
            _view.TickOpen(null, false);
            var shell = _view.HeaderForTest;
            Assert.That(shell.Text, Is.EqualTo("FFX|Unity"), "the root page wears the long form alone");

            _view.SelectHome(PauseView.HomeRow.Settings);
            _view.SetCategoryForTest(OptionsPanel.GraphicsPage);
            _view.TickOpen(null, false);
            Assert.That(shell.Text, Is.EqualTo("FFX|U › Settings › Graphics"), "more crumbs: the short form");

            Assert.That(shell.ClickCrumbForTest(0), Is.True, "the home crumb goes back to the root page");
            _view.TickOpen(null, false);
            Assert.That(_view.Screen, Is.EqualTo("Home"));
            Assert.That(shell.Text, Is.EqualTo("FFX|Unity"), "back at the root page the long form is back");
        }

        private OptionsPanel CapturingAKey()
        {
            _host = new GameObject("Esc shell capture test");
            var ui = _host.AddComponent<Ui>();
            _view = new PauseView(new VisualElement(), ui);
            _view.OpenForTest();
            _view.TickOpen(null, false);
            _view.SelectHome(PauseView.HomeRow.Settings);
            Assert.That(_view.Screen, Is.EqualTo("Options"));
            var options = _view.Options;
            options.SetCategory(OptionsPanel.ControlsPage);
            options.BeginFfxuBindingForTest(FfxuAction.FpsHud);
            Assert.That(options.Editing, Is.True, "a key capture is on");
            return options;
        }

        [Test]
        public void TheShellsBackDuringAKeyCaptureStopsTheCaptureAsEscDoes()
        {
            var options = CapturingAKey();
            _view!.HeaderForTest.Back();
            Assert.That(options.Editing, Is.False, "Back stops the capture, as Esc does; keys no longer go to the row");
            Assert.That(_view.Screen, Is.EqualTo("Options"), "the page stays");
            Assert.That(options.SelectedRowForTest, Is.GreaterThanOrEqualTo(0), "the cursor stays on the row it was binding");
        }

        [Test]
        public void TheSettingsCrumbDuringAKeyCaptureStopsTheCapture()
        {
            var options = CapturingAKey();
            _view!.TickOpen(null, false);
            Assert.That(_view.HeaderForTest.ClickCrumbForTest(1), Is.True, "Settings is a link on a category");
            Assert.That(options.Editing, Is.False, "the category list never keeps a capture running");
            Assert.That(options.SelectedRowForTest, Is.EqualTo(-1), "on the category list");
        }
    }
}
