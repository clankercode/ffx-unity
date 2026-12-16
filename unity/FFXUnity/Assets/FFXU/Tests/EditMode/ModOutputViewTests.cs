// FFXU (lane B422, grant-party-window): the Mods page's output box: a mod's action results in a scrollable box of their own
// under the page's rows, whole (never cut with "…"), the newest last, the last few kept; the one-line note under the page
// gives way to it on the mod's page; and checkbox rows (ffxu.menu.toggle).
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using FFXU.Runtime;
using FFXU.Modding;
using FFXU.Runtime.UI;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Tests
{
    public sealed class ModOutputViewTests
    {
        private const string Mod = "grant-ap", ModName = "Grant AP & Spheres", Action = "Party +1,000 AP";
        private const string Description = "Every party member who has joined gets 1,000 AP.";

        // longer than a toast's 120 characters, as a seven-member grant's result is
        private const string LongResult =
            "Tidus S.Lv 3 → 5 (+1,000 AP); Yuna S.Lv 4 → 6 (+1,000 AP); Auron S.Lv 12 → 13 (+1,000 AP); Kimahri S.Lv 2 → 3 (+1,000 AP); "
            + "Wakka S.Lv 5 → 7 (+1,000 AP); Lulu S.Lv 6 → 8 (+1,000 AP); Rikku S.Lv 1 → 3 (+1,000 AP)";

        private GameObject _host;
        private PauseView _view;
        private int _runs;
        private bool _on;
        private string _toast, _answer;

        // NUnit shares one instance across a fixture's tests: each test starts with nothing run and nothing answered
        [SetUp]
        public void SetUp()
        {
            _runs = 0;
            _toast = null;
            _answer = null;
            _on = false;
        }

        private void Build(VisualElement root = null)
        {
            _host = new GameObject("Mods output test");
            var ui = _host.AddComponent<Ui>(); // Awake does not run in EditMode: only the helpers are used
            _view = new PauseView(root ?? new VisualElement(), ui);
            _view.OpenForTest();
        }

        [TearDown]
        public void TearDown()
        {
            _view?.Dispose(); _view = null;
            if (_host != null) Object.DestroyImmediate(_host);
            ModActions.ResetForTest();
            ModLogBook.ResetForTest();
        }

        private static PauseView.MenuKeys Keys(bool up = false, bool down = false, bool confirm = false, bool back = false) =>
            new PauseView.MenuKeys { Up = up, Down = down, Confirm = confirm, Back = back, Escape = back, Enter = confirm };

        // what the action did: toasted _toast (a mod's ffxu.ui.toast while the menu is open), then answered _answer (a refusal when not null)
        private string Ran()
        {
            _runs++;
            if (_toast != null) ModActions.AddOutput(Mod, _toast, false);
            return _answer;
        }

        // Confirm on the page, then the page's frame: the box is drawn in the view's tick after the action
        private void Confirm()
        {
            _view.HandleOpenInput(Keys(confirm: true));
            _view.TickOpen(null, false);
        }

        /// <summary>One mod with one action (a checkbox row when <paramref name="toggle"/>).</summary>
        private void Publish(bool toggle)
        {
            var g = new ModActionGroup { ModId = Mod, Name = ModName };
            var a = new ModAction { Id = "party", Label = Action, Description = Description, Run = Ran };
            if (toggle) { a.Toggle = true; a.Checked = _on; }
            g.Actions.Add(a);
            ModActions.Set(new List<ModActionGroup> { g });
        }

        private ModActionsView Page(bool toggle = false)
        {
            Publish(toggle);
            Build();
            _view.TickOpen(null, false);
            _view.SelectHome(PauseView.HomeRow.Mods);
            Assert.That(_view.Screen, Is.EqualTo("Mods"));
            return _view.ModsViewForTest;
        }

        [Test]
        public void TheOutputBoxKeepsALongResultWhole()
        {
            Assert.That(LongResult.Length, Is.GreaterThan(ModHost.ToastLength), "longer than a toast");
            _toast = LongResult;
            var page = Page();
            Assert.That(page.OutputShown, Is.False, "nothing ran yet: no box");
            Assert.That(page.NoteShownForTest, Is.True, "the page's note is there as before");
            Confirm();
            Assert.That(_runs, Is.EqualTo(1));
            Assert.That(page.OutputShown, Is.True, "the mod's page shows its output box");
            Assert.That(page.OutputLineCount, Is.EqualTo(1));
            Assert.That(page.OutputLineText(0), Is.EqualTo(LongResult), "whole, never cut with …");
            Assert.That(page.OutputLineIsError(0), Is.False);
            Assert.That(page.NoteShownForTest, Is.False, "the one-line note gives way to the box on the mod's page");

            // its own scroll box under the rows: the line wraps, the keyboard's focus never lands in it
            var box = page.OutputForTest;
            Assert.That(box.name, Is.EqualTo("pc-mod-output"));
            var scroll = box.Q<ScrollView>(className: "pc-mod-output-scroll");
            Assert.That(scroll, Is.Not.Null, "the box scrolls");
            Assert.That(scroll.focusable, Is.False);
            var line = (Label)scroll.contentContainer[0];
            Assert.That(line.ClassListContains("pc-mod-output-line"), Is.True);
            Assert.That(line.ClassListContains("pc-mod-output-error"), Is.False);
            Assert.That(line.text, Is.EqualTo(LongResult));
            Assert.That(line.enableRichText, Is.False, "a result is plain text");
            Assert.That(box.childCount, Is.GreaterThanOrEqualTo(2), "a head with the caption and Clear, then the scroll box");
            Assert.That(box.Q<Button>(name: "pc-mod-output-clear"), Is.Not.Null, "Clear");

            // the sheet: a fixed height it scrolls inside, lines that wrap, no ellipsis
            string uss = System.IO.File.ReadAllText("Assets/FFXU/Runtime/UI/Resources/pc-menu.uss");
            Assert.That(Regex.IsMatch(uss, @"\.pc-mod-output-scroll\s*\{[^}]*max-height\s*:"), Is.True, ".pc-mod-output-scroll has a max-height");
            Assert.That(Regex.IsMatch(uss, @"\.pc-mod-output-line\s*\{[^}]*white-space\s*:\s*normal"), Is.True, ".pc-mod-output-line wraps");
            string boxRules = string.Join("\n", Regex.Matches(uss, @"\.pc-mod-output[^{]*\{[^}]*\}").Cast<Match>().Select(m => m.Value));
            Assert.That(boxRules, Does.Not.Contain("text-overflow: ellipsis"), "nothing in the box cuts a line");
        }

        [Test]
        public void ARefusalGoesToTheBoxInItsErrorColour()
        {
            _answer = "Allow cheat mods is off";
            var page = Page();
            Confirm();
            Assert.That(page.OutputShown, Is.True);
            Assert.That(page.OutputLineCount, Is.EqualTo(1));
            Assert.That(page.OutputLineText(0), Is.EqualTo(Action + ": Allow cheat mods is off"), "what ran, then why not");
            Assert.That(page.OutputLineIsError(0), Is.True);
            Assert.That(page.OutputForTest.Q<Label>(className: "pc-mod-output-error"), Is.Not.Null, "drawn in the error colour");
            Assert.That(ModActions.Note, Is.EqualTo(ModName + ": " + Action + ": Allow cheat mods is off"), "the note as before");
        }

        // The mod said something (a toast) and then stopped: one line, the fuller reason.
        [Test]
        public void AnActionThatToastsThenFailsShowsOneLine()
        {
            _toast = "Tidus S.Lv 3 → 5";
            _answer = "Grant AP & Spheres stopped (its event budget)";
            var page = Page();
            Confirm();
            Assert.That(page.OutputLineCount, Is.EqualTo(1), "one line for the one action");
            Assert.That(page.OutputLineText(0), Is.EqualTo(Action + ": Grant AP & Spheres stopped (its event budget)"));
            Assert.That(page.OutputLineIsError(0), Is.True);
        }

        [Test]
        public void TheBoxKeepsTheLastFewLinesNewestLast()
        {
            var page = Page();
            for (int i = 1; i <= 10; i++)
            {
                _toast = "line " + i;
                Confirm();
            }
            Assert.That(_runs, Is.EqualTo(10));
            Assert.That(page.OutputLineCount, Is.EqualTo(ModActions.OutputLines), "the last few, not all");
            Assert.That(page.OutputLineText(0), Is.EqualTo("line 3"), "the oldest kept");
            Assert.That(page.OutputLineText(ModActions.OutputLines - 1), Is.EqualTo("line 10"), "the newest last");
            Assert.That(ModActions.OutputOf(Mod).Count, Is.EqualTo(ModActions.OutputLines));
        }

        [Test]
        public void ClearEmptiesTheBoxAndTheNoteReturns()
        {
            _toast = "first";
            var page = Page();
            Confirm();
            Assert.That(page.OutputShown, Is.True);
            page.OutputClearForTest();
            _view.TickOpen(null, false); // the box goes in the page's next frame
            Assert.That(page.OutputShown, Is.False, "Clear empties the box");
            Assert.That(page.NoteShownForTest, Is.True, "the note is back");
            Assert.That(ModActions.OutputOf(Mod), Is.Empty);
            Confirm();
            Assert.That(page.OutputShown, Is.True, "and the next result brings it back");
            Assert.That(page.OutputLineCount, Is.EqualTo(1));
            Assert.That(page.OutputLineText(0), Is.EqualTo("first"), "only the new line");
        }

        [Test]
        public void TheBoxIsOnlyOnTheModsOwnPage()
        {
            _toast = "kept";
            var page = Page();
            Confirm();
            Assert.That(page.OutputShown, Is.True);
            _view.HandleOpenInput(Keys(back: true));
            Assert.That(page.OutputShown, Is.False, "off the mod's page the box is not drawn");
            Assert.That(ModActions.OutputOf(Mod).Count, Is.EqualTo(1), "but its lines are kept");
            // Back closed the mod's page: the menu is on the mods list (one row, the mod), or off the Mods page
            // altogether (it opens on the mod's page again there: only one mod has actions)
            bool listed = _view.Screen == "Mods";
            if (!listed) _view.SelectHome(PauseView.HomeRow.Mods);
            else Confirm(); // the list's row: the mod's page opens again, and its frame draws the box
            Assert.That(_view.Screen, Is.EqualTo("Mods"));
            Assert.That(_view.ModsViewForTest.OutputShown, Is.True, "back on the mod's page, with what it said");
            Assert.That(_view.ModsViewForTest.OutputLineText(0), Is.EqualTo("kept"));
            Assert.That(_runs, Is.EqualTo(1), "the way back ran nothing: Confirm opened the page, not its row");
        }

        [Test]
        public void AToggleRowShowsItsStateAndConfirmFlipsIt()
        {
            var page = Page(toggle: true);
            Assert.That(page.RowCount, Is.EqualTo(1));
            Assert.That(page.RowText(0), Is.EqualTo("[ ] " + Action), "a checkbox row");
            var row = page.RowElementForTest(0);
            Assert.That(row.name, Is.EqualTo("mod-toggle-party"));
            Assert.That(row.ClassListContains("pc-mod-toggle"), Is.True);
            Assert.That(row.ClassListContains("pc-mod-toggle-on"), Is.False);
            Assert.That(row.Q(null, "pc-mod-toggle-mark").style.display.value, Is.EqualTo(DisplayStyle.None), "an empty box");
            Confirm();
            Assert.That(_runs, Is.EqualTo(1), "Confirm on the row runs it");
            Assert.That(page.Description, Is.EqualTo(Description));
            _on = true;
            Publish(toggle: true);
            _view.TickOpen(null, false);
            Assert.That(page.RowCount, Is.EqualTo(1));
            Assert.That(page.RowText(0), Is.EqualTo("[x] " + Action));
            row = page.RowElementForTest(0); // the page drew its rows again
            Assert.That(row.ClassListContains("pc-mod-toggle-on"), Is.True);
            Assert.That(row.Q(null, "pc-mod-toggle-mark").style.display.value, Is.EqualTo(DisplayStyle.Flex), "a tick");
        }
    }
}
