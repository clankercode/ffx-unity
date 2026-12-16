// FFXU (lane B290, mod-actions): the Esc menu's Mods row and page, and Settings › Mods' "Mod actions" and "Allow cheat
// mods" rows, on a standalone tree with no game.
using System.Collections.Generic;
using System.Reflection;
using FFXU.Runtime;
using FFXU.Runtime.UI;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Tests
{
    public sealed class ModActionsViewTests
    {
        private GameObject _host;
        private PauseView _view;
        private readonly List<string> _ran = new List<string>();

        private void Build(VisualElement root = null)
        {
            _host = new GameObject("Mods page test");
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
            _ran.Clear();
        }

        /// <summary><paramref name="mods"/> mods of <paramref name="each"/> actions, named so they sort as made.</summary>
        private void Publish(int mods, int each)
        {
            var groups = new List<ModActionGroup>();
            for (int m = 0; m < mods; m++)
            {
                var g = new ModActionGroup { ModId = "mod" + m.ToString("00"), Name = "Mod " + m.ToString("00") };
                for (int a = 0; a < each; a++)
                {
                    string tag = g.ModId + "/" + a;
                    g.Actions.Add(new ModAction
                    {
                        Id = a.ToString(), Label = "Action " + a, Description = "Does thing " + a + " of " + g.Name,
                        Run = () => { _ran.Add(tag); return null; },
                    });
                }
                groups.Add(g);
            }
            ModActions.Set(groups);
        }

        private static PauseView.MenuKeys Keys(bool up = false, bool down = false, bool confirm = false, bool back = false, bool toggle = false, bool left = false, bool right = false) =>
            new PauseView.MenuKeys { Up = up, Down = down, Left = left, Right = right, Confirm = confirm, Back = back, Escape = back, Toggle = toggle, Enter = confirm };

        [Test]
        public void HomeHasAModsRowBeforeQuitThatIsOffWithoutActions()
        {
            Assert.That((int)PauseView.HomeRow.Quit, Is.EqualTo((int)PauseView.HomeRow.Mods + 1), "Quit stays the last row");
            Build();
            _view.TickOpen(null, false);
            _view.SelectHome(PauseView.HomeRow.Mods);
            Assert.That(_view.Screen, Is.EqualTo("Home"), "no mod has an action: the row does nothing");
            Publish(1, 2);
            _view.TickOpen(null, false);
            _view.SelectHome(PauseView.HomeRow.Mods);
            Assert.That(_view.Screen, Is.EqualTo("Mods"));
        }

        [Test]
        public void OneModOpensStraightOnItsActionsAndConfirmRunsOne()
        {
            Publish(1, 3);
            Build();
            _view.TickOpen(null, false);
            _view.SelectHome(PauseView.HomeRow.Mods);
            var page = _view.ModsViewForTest;
            Assert.That(page.Current, Is.EqualTo(ModActionsView.Level.Actions));
            Assert.That(page.RowCount, Is.EqualTo(3));
            _view.HandleOpenInput(Keys(down: true));
            Assert.That(page.Description, Is.EqualTo("Does thing 1 of Mod 00"), "the selected action's description shows");
            _view.HandleOpenInput(Keys(confirm: true));
            Assert.That(_ran, Is.EqualTo(new[] { "mod00/1" }));
            Assert.That(ModActions.Note, Does.Contain("Action 1"));
        }

        [Test]
        public void ManyModsAreGroupedAndBackReturnsToTheModsThenHome()
        {
            Publish(30, 10);
            Build();
            _view.TickOpen(null, false);
            _view.SelectHome(PauseView.HomeRow.Mods);
            var page = _view.ModsViewForTest;
            Assert.That(page.Current, Is.EqualTo(ModActionsView.Level.Mods));
            Assert.That(page.RowCount, Is.EqualTo(30 + 1), "one row per mod, not 300, then Logs (B396)");
            Assert.That(page.FilterShown, Is.True, "a long list has a filter box");
            for (int i = 0; i < 29; i++) _view.HandleOpenInput(Keys(down: true));
            Assert.That(page.RowText(page.Cursor), Is.EqualTo("Mod 29"));
            _view.HandleOpenInput(Keys(down: true));
            Assert.That(page.RowText(page.Cursor), Is.EqualTo(ModActionsView.LogsRow), "the mods' log is the last row");
            int last = page.Cursor;
            _view.HandleOpenInput(Keys(down: true));
            Assert.That(page.OnNav, Is.True, "down from the last row goes to Back / Resume (lane B435)");
            Assert.That(page.NavFocused(0), Is.True, "on Back");
            Assert.That(page.Cursor, Is.EqualTo(last), "the list's cursor waits on its last row");
            _view.HandleOpenInput(Keys(up: true));
            Assert.That(page.OnNav, Is.False, "up from the bar returns to the last row");
            Assert.That(page.Cursor, Is.EqualTo(last), "up from the bar returns to the last row");
            _view.HandleOpenInput(Keys(up: true));
            _view.HandleOpenInput(Keys(confirm: true));
            Assert.That(page.Current, Is.EqualTo(ModActionsView.Level.Actions));
            Assert.That(page.Title, Is.EqualTo("Mod 29"));
            Assert.That(page.RowCount, Is.EqualTo(10));
            _view.HandleOpenInput(Keys(back: true));
            Assert.That(page.Current, Is.EqualTo(ModActionsView.Level.Mods));
            Assert.That(page.Cursor, Is.EqualTo(29), "back on the mod it came from");
            _view.HandleOpenInput(Keys(back: true));
            Assert.That(_view.Screen, Is.EqualTo("Home"));
            Assert.That(_view.Cursor, Is.EqualTo((int)PauseView.HomeRow.Mods));
        }

        [Test]
        public void TheFilterFindsActionsAcrossModsAndRunsTheChosenOne()
        {
            Publish(30, 10);
            Build();
            _view.TickOpen(null, false);
            _view.SelectHome(PauseView.HomeRow.Mods);
            var page = _view.ModsViewForTest;
            page.SetFilter("mod 17 thing 4");
            Assert.That(page.Current, Is.EqualTo(ModActionsView.Level.Filter));
            Assert.That(page.RowCount, Is.EqualTo(1));
            Assert.That(page.RowText(0), Is.EqualTo("Mod 17  ›  Action 4"));
            _view.HandleOpenInput(Keys(confirm: true));
            Assert.That(_ran, Is.EqualTo(new[] { "mod17/4" }));
            page.SetFilter("mod 05");
            Assert.That(page.RowCount, Is.EqualTo(10), "every action of the mod the words name");
            page.SetFilter("nothing-like-this");
            Assert.That(page.RowCount, Is.EqualTo(0));
            _view.HandleOpenInput(Keys(back: true));
            Assert.That(page.Current, Is.EqualTo(ModActionsView.Level.Mods), "back clears the filter");
            Assert.That(page.RowCount, Is.EqualTo(30 + 1));
        }

        [Test]
        public void AnActionsOwnWordStaysUnderTheList()
        {
            // a mod's toast while the Esc menu covers the toasts sets the note (ModRuntime.Toast); the page keeps it
            var g = new ModActionGroup { ModId = "say", Name = "Say" };
            g.Actions.Add(new ModAction { Id = "a", Label = "Refused one", Run = () => { ModActions.SetNote("Say: refused: in battle"); return null; } });
            g.Actions.Add(new ModAction { Id = "b", Label = "Quiet one", Run = () => null });
            ModActions.Set(new List<ModActionGroup> { g });
            Build();
            _view.TickOpen(null, false);
            _view.SelectHome(PauseView.HomeRow.Mods);
            _view.HandleOpenInput(Keys(confirm: true));
            Assert.That(ModActions.Note, Is.EqualTo("Say: refused: in battle"));
            _view.HandleOpenInput(Keys(down: true));
            _view.HandleOpenInput(Keys(confirm: true));
            Assert.That(ModActions.Note, Is.EqualTo("Say: Quiet one"), "an action with nothing to say: what ran");
        }

        [Test]
        public void TheFilterBoxTakesTheKeysOnlyWhenAsked()
        {
            // focusable while merely shown, UI Toolkit's navigation moved the focus into it and every arrow sent the
            // cursor back to the top (the live check, 2026-12-14)
            Publish(30, 10);
            Build();
            _view.TickOpen(null, false);
            _view.SelectHome(PauseView.HomeRow.Mods);
            var page = _view.ModsViewForTest;
            Assert.That(page.FilterShown, Is.True);
            Assert.That(page.FilterFocusable, Is.False, "shown, but no focus can land in it");
            _view.HandleOpenInput(Keys(toggle: true));
            Assert.That(page.FilterFocusable, Is.True, "Tab hands it the keys");
            Assert.That(page.FilterHasKeys, Is.True, "the keys go to the box from the Tab on, though it focuses a frame later");
            _view.HandleOpenInput(Keys(down: true));
            Assert.That(page.Cursor, Is.Zero, "Down leaves the box, not the list");
            Assert.That(page.FilterHasKeys, Is.False);
            _view.HandleOpenInput(Keys(toggle: true));
            _view.HandleOpenInput(Keys(back: true));
            Assert.That(page.FilterFocusable, Is.False, "leaving it takes them back");
            Assert.That(page.FilterHasKeys, Is.False, "Esc before the box focused still cancels it");
            Assert.That(_view.Screen, Is.EqualTo("Mods"), "and the page stays open");
        }

        [Test]
        public void UiToolkitNavigationStopsAtAnOnDemandField()
        {
            // the Tab that asks for the keys also comes as UI Toolkit's "next" move; with a focused window it took the
            // focus straight back out of the box (live, 2026-12-14)
            // (no panel in EditMode to dispatch through; the live check's Tab step is the end-to-end proof)
            var field = new TextField();
            FfxuKeys.FocusOnDemand(field);
            using (var e = NavigationMoveEvent.GetPooled(NavigationMoveEvent.Direction.Next))
            {
                e.target = field;
                FfxuKeys.StopNavigation(e);
                Assert.That(e.isPropagationStopped, Is.True, "a move stops at the field");
            }
            using (var tab = KeyDownEvent.GetPooled('\t', KeyCode.Tab, EventModifiers.None))
            {
                tab.target = field;
                FfxuKeys.StopTab(tab);
                Assert.That(tab.isImmediatePropagationStopped, Is.True, "the Tab that asked for the keys is not the field's");
            }
            using (var letter = KeyDownEvent.GetPooled('a', KeyCode.A, EventModifiers.None))
            {
                letter.target = field;
                FfxuKeys.StopTab(letter);
                Assert.That(letter.isPropagationStopped, Is.False, "letters are typed");
            }
        }

        [Test]
        public void AShortListHasNoFilterBox()
        {
            Publish(2, 3);
            Build();
            _view.TickOpen(null, false);
            _view.SelectHome(PauseView.HomeRow.Mods);
            Assert.That(_view.ModsViewForTest.FilterShown, Is.False);
        }

        [Test]
        public void ARepublishWhileOpenKeepsThePageAndDropsAGoneMod()
        {
            Publish(3, 2);
            Build();
            _view.TickOpen(null, false);
            _view.SelectHome(PauseView.HomeRow.Mods);
            var page = _view.ModsViewForTest;
            _view.HandleOpenInput(Keys(down: true));
            _view.HandleOpenInput(Keys(confirm: true));
            Assert.That(page.Title, Is.EqualTo("Mod 01"));
            Publish(1, 2); // mod 01 stopped
            _view.TickOpen(null, false);
            Assert.That(page.Current, Is.EqualTo(ModActionsView.Level.Mods), "its actions went: back to the mods");
            Assert.That(_view.Screen, Is.EqualTo("Mods"));
        }

        [Test]
        public void SettingsModsHasModActionsAndAllowCheatModsRows()
        {
            bool saved = UserSettings.Current.AllowCheatMods;
            try
            {
                UserSettings.Current.AllowCheatMods = false;
                Publish(2, 2);
                Build();
                var options = _view.Options;
                options.SuppressSaveForTest = true;
                options.Show(null, null);
                options.SetCategory(OptionsPanel.ModsPageIndex);
                Assert.That(options.TryRowTextForTest(OptionsPanel.ModsPageIndex, "Allow cheat mods", out string off), Is.True);
                Assert.That(off, Does.Contain("Off"), "off by default");
                Assert.That(options.FocusAndStepRowForTest(OptionsPanel.ModsPageIndex, "Allow cheat mods", 1), Is.True);
                Assert.That(UserSettings.Current.AllowCheatMods, Is.True);
                Assert.That(options.TryRowTextForTest(OptionsPanel.ModsPageIndex, "Mod actions", out string actions), Is.True);
                Assert.That(actions, Does.Contain("4 actions"));
                _view.OpenModsForTest(true);
                Assert.That(_view.Screen, Is.EqualTo("Mods"), "Settings › Mods › Mod actions opens the same page");
                _view.HandleOpenInput(Keys(back: true));
                Assert.That(_view.Screen, Is.EqualTo("Options"), "back returns to Settings");
                Assert.That(_view.SettingsCategory, Is.EqualTo(OptionsPanel.ModsPageIndex));
            }
            finally { UserSettings.Current.AllowCheatMods = saved; }
        }

        [Test]
        public void TheClosedMenuSpendsNothingOnTheModsPage()
        {
            Publish(30, 10);
            Build();
            _view.TickOpen(null, false);
            _view.SelectHome(PauseView.HomeRow.Mods);
            _view.Resume();
            var page = _view.ModsViewForTest;
            int rows = page.RowCount;
            Publish(5, 1); // a republish while shut is not rebuilt until the page opens
            page.Tick();
            Assert.That(page.RowCount, Is.EqualTo(rows), "nothing runs while the page is not shown");
        }

        private ModActionGroup MakeRichGroup()
        {
            var g = new ModActionGroup { ModId = "grant-ap", Name = "Grant AP & Spheres" };
            g.Sections.Add(new ModActionSection { Id = "party", Label = "Party AP", Description = "Whole party AP", Collapsed = false });
            g.Sections.Add(new ModActionSection { Id = "members", Label = "Party Members", Description = "Per member AP", Collapsed = true });
            var party = new ModAction { Id = "party-row", Label = "Party", Description = "Party fallback", SectionId = "party" };
            party.Buttons.Add(new ModActionButton { Id = "100", Label = "+100 AP", Description = "Party gets 100 AP", Run = () => { _ran.Add("party/100"); return null; } });
            party.Buttons.Add(new ModActionButton { Id = "1000", Label = "+1,000 AP", Description = "Party gets 1,000 AP", Run = () => { _ran.Add("party/1000"); return null; } });
            party.Buttons.Add(new ModActionButton { Id = "next", Label = "+1 S.Lv", Description = "Party gets next S.Lv", Run = () => { _ran.Add("party/next"); return null; } });
            g.Actions.Add(party);
            var tidus = new ModAction { Id = "m0", Label = "Tidus", SectionId = "members" };
            tidus.Buttons.Add(new ModActionButton { Id = "100", Label = "+100 AP", Description = "Tidus gets 100 AP", Run = () => { _ran.Add("tidus/100"); return null; } });
            tidus.Buttons.Add(new ModActionButton { Id = "next", Label = "+1 S.Lv", Description = "Tidus gets AP for the next S.Lv.", Run = () => { _ran.Add("tidus/next"); return null; } });
            g.Actions.Add(tidus);
            return g;
        }

        [Test]
        public void CollapsibleSectionsAndButtonRowsNavigateToggleAndPersist()
        {
            ModActions.Set(new[] { MakeRichGroup() });
            Build();
            _view.TickOpen(null, false);
            _view.SelectHome(PauseView.HomeRow.Mods);
            var page = _view.ModsViewForTest;

            Assert.That(page.IsRichActions, Is.True);
            Assert.That(ModActions.Count, Is.EqualTo(5), "counts every inline button");
            // Expanded 'party' (header + Party row) + collapsed 'members' (header only) = 3 visible rows
            Assert.That(page.RowCount, Is.EqualTo(3));
            Assert.That(page.RowText(0), Is.EqualTo("▾ Party AP"));
            Assert.That(page.RowText(1), Is.EqualTo("Party"));
            Assert.That(page.RowText(2), Is.EqualTo("▸ Party Members"));
            Assert.That(page.IsSectionCollapsed("party"), Is.False);
            Assert.That(page.IsSectionCollapsed("members"), Is.True);
            Assert.That(page.Description, Is.EqualTo("Whole party AP"));

            // Move to Party button row: Left/Right steps inline buttons & updates description, Enter runs focused button
            _view.HandleOpenInput(Keys(down: true));
            Assert.That(page.Cursor, Is.EqualTo(1));
            Assert.That(page.Description, Is.EqualTo("Party gets 100 AP"));
            _view.HandleOpenInput(Keys(right: true));
            Assert.That(page.ButtonCursor, Is.EqualTo(1));
            Assert.That(page.Description, Is.EqualTo("Party gets 1,000 AP"));
            _view.HandleOpenInput(Keys(confirm: true));
            Assert.That(_ran, Is.EqualTo(new[] { "party/1000" }));
            // Click a specific button directly
            Assert.That(page.ClickButtonForTest(1, 2), Is.True);
            Assert.That(_ran, Is.EqualTo(new[] { "party/1000", "party/next" }));

            // Move to collapsed 'Party Members' header: Right expands it; Left collapses; Enter toggles
            _view.HandleOpenInput(Keys(down: true));
            Assert.That(page.Cursor, Is.EqualTo(2));
            _view.HandleOpenInput(Keys(right: true));
            Assert.That(page.IsSectionCollapsed("members"), Is.False);
            Assert.That(page.RowCount, Is.EqualTo(4), "Tidus row now visible");
            Assert.That(page.RowText(3), Is.EqualTo("Tidus"));

            // Republish keeps user's expanded state
            ModActions.Set(new[] { MakeRichGroup() });
            _view.TickOpen(null, false);
            Assert.That(page.IsSectionCollapsed("members"), Is.False, "expanded state persists across republish");
            Assert.That(page.RowCount, Is.EqualTo(4));

            // Move down to Tidus row: button cursor clamps from 2 to 1 (+1 S.Lv), Enter runs it
            _view.HandleOpenInput(Keys(down: true));
            Assert.That(page.Cursor, Is.EqualTo(3));
            Assert.That(page.Description, Is.EqualTo("Tidus gets AP for the next S.Lv."));
            _view.HandleOpenInput(Keys(confirm: true));
            Assert.That(_ran, Is.EqualTo(new[] { "party/1000", "party/next", "tidus/next" }));

            // Collapse members with Left on its header
            _view.HandleOpenInput(Keys(up: true));
            _view.HandleOpenInput(Keys(left: true));
            Assert.That(page.IsSectionCollapsed("members"), Is.True);
            Assert.That(page.RowCount, Is.EqualTo(3));
        }

        [Test]
        public void FilterFindsInlineButtonsInsideCollapsedSectionsAndRunsThem()
        {
            ModActions.Set(new[] { MakeRichGroup() });
            Build();
            _view.TickOpen(null, false);
            _view.SelectHome(PauseView.HomeRow.Mods);
            var page = _view.ModsViewForTest;
            // Even though 'members' is collapsed, filtering finds Tidus's +1 S.Lv button directly
            page.SetFilter("tidus next");
            Assert.That(page.Current, Is.EqualTo(ModActionsView.Level.Filter));
            Assert.That(page.RowCount, Is.EqualTo(1));
            Assert.That(page.RowText(0), Is.EqualTo("Grant AP & Spheres  ›  Tidus: +1 S.Lv"));
            Assert.That(page.Description, Is.EqualTo("Tidus gets AP for the next S.Lv."));
            _view.HandleOpenInput(Keys(confirm: true));
            Assert.That(_ran, Is.EqualTo(new[] { "tidus/next" }));
        }

        [Test]
        public void ReopeningModsPageAfterHideResetsToModsListAndSkipsEmptySections()
        {
            var g1 = MakeRichGroup();
            g1.Sections.Add(new ModActionSection { Id = "empty-sec", Label = "Empty Section" });
            g1.Actions.Add(new ModAction { Id = "orphan", Label = "Orphan Action", SectionId = "missing-sec", Run = () => { _ran.Add("orphan"); return null; } });
            var g2 = new ModActionGroup { ModId = "other", Name = "Other Mod" };
            g2.Actions.Add(new ModAction { Id = "o1", Label = "Other 1", Run = () => null });
            ModActions.Set(new[] { g1, g2 });

            Build();
            _view.TickOpen(null, false);
            _view.SelectHome(PauseView.HomeRow.Mods);
            var page = _view.ModsViewForTest;
            Assert.That(page.Current, Is.EqualTo(ModActionsView.Level.Mods));
            // Open Grant AP & Spheres (sorted first)
            _view.HandleOpenInput(Keys(confirm: true));
            Assert.That(page.Current, Is.EqualTo(ModActionsView.Level.Actions));
            // Orphan action appears first (unsectioned), empty section is skipped: Orphan + Party header + Party row + Members header = 4
            Assert.That(page.RowCount, Is.EqualTo(4));
            Assert.That(page.RowText(0), Is.EqualTo("Orphan Action"));
            // Hide via Resume without pressing Back, then reopen: must start at Level.Mods (not stale Level.Actions)
            _view.Resume();
            _view.OpenForTest();
            _view.TickOpen(null, false);
            _view.SelectHome(PauseView.HomeRow.Mods);
            Assert.That(page.Current, Is.EqualTo(ModActionsView.Level.Mods), "reopening with multiple mods must start on the Mods list");
        }

        [Test]
        public void FilterFocusReleasesOnRichClickAndWhenFilterHides()
        {
            var g1 = MakeRichGroup();
            var g2 = new ModActionGroup { ModId = "other", Name = "Other Mod" };
            for (int i = 0; i < 10; i++)
                g2.Actions.Add(new ModAction { Id = "o" + i, Label = "Other " + i, Run = () => null });
            ModActions.Set(new[] { g1, g2 });

            Build();
            _view.TickOpen(null, false);
            _view.SelectHome(PauseView.HomeRow.Mods);
            var page = _view.ModsViewForTest;
            _view.HandleOpenInput(Keys(confirm: true)); // open Grant AP & Spheres
            Assert.That(page.IsRichActions, Is.True);
            Assert.That(page.FilterShown, Is.True);

            // Focus filter, then click an inline button: filter focus must release so arrows navigate the list
            _view.HandleOpenInput(Keys(toggle: true));
            Assert.That(page.FilterHasKeys, Is.True);
            Assert.That(page.FilterFocusable, Is.True);
            Assert.That(page.ClickButtonForTest(1, 0), Is.True);
            Assert.That(page.FilterHasKeys, Is.False, "clicking an inline button must release filter focus");
            Assert.That(page.FilterFocusable, Is.False, "filter must not stay focusable after clicking a button");
            _view.HandleOpenInput(Keys(down: true));
            Assert.That(page.Cursor, Is.EqualTo(2), "down arrow moves list cursor after clicking button");

            // Focus filter, then click a section header: filter focus must release
            _view.HandleOpenInput(Keys(toggle: true));
            Assert.That(page.FilterHasKeys, Is.True);
            page.Select(2, true);
            Assert.That(page.FilterHasKeys, Is.False, "clicking a section header must release filter focus");
            Assert.That(page.FilterFocusable, Is.False);

            // Focus filter, then shrink action count below FilterAt: hiding the filter must also blur and clear pending focus
            _view.HandleOpenInput(Keys(toggle: true));
            Assert.That(page.FilterFocusable, Is.True);
            Publish(1, 2);
            _view.TickOpen(null, false);
            page.TickFocusForTest();
            Assert.That(page.FilterShown, Is.False);
            Assert.That(page.FilterHasKeys, Is.False);
            Assert.That(page.FilterFocusable, Is.False, "hiding the filter must clear its focusable state");
        }

        // lane B415: a section a mod marked cheats = true reaches the page Locked while "Allow cheat mods" is off (the
        // loader sets it): it shows collapsed and greyed, its badge reads "Cheats off", and expanding is refused with
        // the reason on the status line (the rule B416 landed first; this lane's tests follow it)
        private static void LockSections(ModActionGroup g, params string[] ids)
        {
            foreach (var section in g.Sections) section.Locked = System.Array.IndexOf(ids, section.Id) >= 0;
        }

        /// <summary>What a section header's badge (the count's place) reads.</summary>
        private static string Badge(ModActionsView page, int row) =>
            page.RowElementForTest(row).Q<Label>(className: "pc-mod-section-count").text;

        [Test]
        public void ALockedCheatsSectionIsCollapsedGreyedAndRefusesToExpand()
        {
            var g = MakeRichGroup();
            LockSections(g, "party", "members");
            ModActions.Set(new[] { g });
            Build();
            _view.TickOpen(null, false);
            _view.SelectHome(PauseView.HomeRow.Mods);
            var page = _view.ModsViewForTest;
            _view.HandleOpenInput(Keys(confirm: true));
            Assert.That(page.Current, Is.EqualTo(ModActionsView.Level.Actions));

            Assert.That(page.IsRichActions, Is.True);
            Assert.That(page.IsSectionLocked("party"), Is.True);
            Assert.That(page.IsSectionLocked("members"), Is.True);
            Assert.That(page.IsSectionCollapsed("party"), Is.True, "locked: even the open-by-default section is collapsed");
            Assert.That(page.IsSectionCollapsed("members"), Is.True);
            Assert.That(page.RowCount, Is.EqualTo(2), "only the two headers show; the rows stay hidden");
            Assert.That(page.RowText(0), Is.EqualTo("▸ Party AP"));
            Assert.That(page.RowText(1), Is.EqualTo("▸ Party Members"));
            Assert.That(page.RowElementForTest(0).ClassListContains("pc-mod-section-locked"), Is.True, "the locked header is greyed (pc-menu.uss)");
            Assert.That(Badge(page, 0), Is.EqualTo("Cheats off"), "a locked header's badge says so where its count was");
            Assert.That(Badge(page, 1), Is.EqualTo("Cheats off"));

            // Right, Enter and a click on a locked header do not expand it; each says why once, on the status line
            const string why = "Grant AP & Spheres: Party AP: cheat mods are off";
            ModActions.SetNote("");
            _view.HandleOpenInput(Keys(right: true));
            Assert.That(page.IsSectionCollapsed("party"), Is.True, "Right on a locked header does not expand");
            Assert.That(page.RowCount, Is.EqualTo(2));
            Assert.That(ModActions.Note, Does.Contain(why), "the status line says why");
            Assert.That(page.Description, Is.EqualTo("Whole party AP"), "the description line stays the mod's own");
            _view.HandleOpenInput(Keys(confirm: true));
            Assert.That(page.IsSectionCollapsed("party"), Is.True, "Enter on a locked header does not expand");
            Assert.That(page.RowCount, Is.EqualTo(2));
            Assert.That(ModActions.Note, Does.Contain(why));
            page.Select(0, true);
            Assert.That(page.IsSectionCollapsed("party"), Is.True, "a click on a locked header does not expand");
            Assert.That(ModActions.Note, Does.Contain(why));

            // and the filter does not offer what a locked section holds
            page.TypeFilter("Tidus");
            Assert.That(page.Current, Is.EqualTo(ModActionsView.Level.Filter));
            Assert.That(page.RowCount, Is.Zero, "a locked section's rows are not offered by the filter");
        }

        // lane B415 (review): only the sections a mod marks lock. airship-helper and primer-helper ask for cheats and
        // still have rows that are none: beside a locked section their readout must expand and run with cheats off
        [Test]
        public void AnUnmarkedSectionOfAModStaysUsableBesideALockedOne()
        {
            var g = MakeRichGroup();
            LockSections(g, "party"); // "members" stands in for a mod's readout section
            ModActions.Set(new[] { g });
            Build();
            _view.TickOpen(null, false);
            _view.SelectHome(PauseView.HomeRow.Mods);
            var page = _view.ModsViewForTest;
            _view.HandleOpenInput(Keys(confirm: true));

            Assert.That(page.IsSectionLocked("party"), Is.True);
            Assert.That(page.IsSectionLocked("members"), Is.False);
            // the locked header, then the unlocked one in its own state (collapsed by default)
            Assert.That(page.RowCount, Is.EqualTo(2));
            Assert.That(page.RowText(0), Is.EqualTo("▸ Party AP"));
            Assert.That(page.RowText(1), Is.EqualTo("▸ Party Members"));
            Assert.That(page.RowElementForTest(1).ClassListContains("pc-mod-section-locked"), Is.False, "an unmarked header is not greyed");

            // Right on the unlocked header expands it, and its rows run
            _view.HandleOpenInput(Keys(down: true));
            Assert.That(page.Cursor, Is.EqualTo(1));
            Assert.That(page.Description, Is.EqualTo("Per member AP"), "the mod's own description, not the cheats-off note");
            _view.HandleOpenInput(Keys(right: true));
            Assert.That(page.IsSectionCollapsed("members"), Is.False);
            Assert.That(page.RowCount, Is.EqualTo(3));
            _view.HandleOpenInput(Keys(down: true));
            Assert.That(page.RowText(2), Is.EqualTo("Tidus"));
            _view.HandleOpenInput(Keys(confirm: true));
            Assert.That(_ran, Is.EqualTo(new[] { "tidus/100" }), "the readout section's rows run with cheats off");

            // the locked one above it still refuses, and says why on the status line
            _view.HandleOpenInput(Keys(up: true));
            _view.HandleOpenInput(Keys(up: true));
            Assert.That(page.Cursor, Is.EqualTo(0));
            Assert.That(page.Description, Is.EqualTo("Whole party AP"), "the description line is the mod's own");
            ModActions.SetNote("");
            _view.HandleOpenInput(Keys(confirm: true));
            Assert.That(page.IsSectionCollapsed("party"), Is.True);
            Assert.That(page.RowCount, Is.EqualTo(3));
            Assert.That(ModActions.Note, Does.Contain("Grant AP & Spheres: Party AP: cheat mods are off"));

            // the filter offers the unlocked section's buttons and none of the locked one's
            page.TypeFilter("AP");
            Assert.That(page.RowCount, Is.GreaterThan(0), "the unlocked section's buttons are offered");
            for (int i = 0; i < page.RowCount; i++)
            {
                Assert.That(page.RowText(i), Does.Contain("Tidus"), page.RowText(i));
                Assert.That(page.RowText(i), Does.Not.Contain("Party"), page.RowText(i));
            }
        }

        [Test]
        public void UnlockingCheatsRepublishesTheGroupUsableAgain()
        {
            var locked = MakeRichGroup();
            LockSections(locked, "party", "members");
            ModActions.Set(new[] { locked });
            Build();
            _view.TickOpen(null, false);
            _view.SelectHome(PauseView.HomeRow.Mods);
            var page = _view.ModsViewForTest;
            _view.HandleOpenInput(Keys(confirm: true));
            Assert.That(page.RowCount, Is.EqualTo(2), "locked: headers only");

            ModActions.Set(new[] { MakeRichGroup() }); // the loader's next publish: Locked false again (cheats turned on)
            _view.TickOpen(null, false);
            Assert.That(page.IsSectionLocked("party"), Is.False);
            Assert.That(page.IsSectionCollapsed("party"), Is.False, "unlocked republish: the section's own state rules");
            Assert.That(page.RowCount, Is.EqualTo(3));
            Assert.That(page.Description, Is.EqualTo("Whole party AP"), "the mod's own description is back");
            Assert.That(page.RowElementForTest(0).ClassListContains("pc-mod-section-locked"), Is.False, "the grey is gone");
            _view.HandleOpenInput(Keys(down: true));
            _view.HandleOpenInput(Keys(confirm: true));
            Assert.That(_ran, Is.EqualTo(new[] { "party/100" }), "buttons run again once unlocked");
        }

        // lane B415 (lead check on still 05d): a selected row — keys, filter or click — must land fully inside
        // the scroll viewport, even when Move ran before the fresh rows (section expand, filter) had a layout.
        [Test]
        public void SelectingARowScrollsItFullyIntoViewAfterAnExpand()
        {
            var g = new ModActionGroup { ModId = "scroll", Name = "Scroll Mod" };
            g.Sections.Add(new ModActionSection { Id = "long", Label = "Long Section", Collapsed = true });
            for (int a = 0; a < 30; a++)
            {
                var act = new ModAction
                {
                    Id = a.ToString(), Label = "Row " + a, Description = "desc " + a, SectionId = "long",
                    Run = () => null,
                };
                act.Buttons.Add(new ModActionButton { Id = a.ToString(), Label = "Go", Run = () => null });
                g.Actions.Add(act);
            }
            ModActions.Set(new[] { g });
            using var panel = new TestUiPanel(1600, 900);
            Build(panel.Root);
            panel.Root[0].style.height = 900; // the ui-dimmer layer (ffxu.uss) is not loaded here: give it its height
            _view.TickOpen(null, false);
            _view.SelectHome(PauseView.HomeRow.Mods);
            var page = _view.ModsViewForTest;
            _view.HandleOpenInput(Keys(confirm: true)); // open Scroll Mod
            Assert.That(page.IsRichActions, Is.True);
            // the pc-menu.uss rules (.pc-settings-scroll min-height:0, .pc-mods-scroll flex-basis:0) make a
            // plain style.height collapse to 0 in this theme-less panel, so pin the used sizes with min-height:
            // 31 × 20 px is deterministically taller than the 160 px viewport
            page.ScrollForTest.style.minHeight = 160;
            page.SetSectionCollapsedForTest("long", false);
            Assert.That(page.RowCount, Is.EqualTo(31), "header + 30 rows");
            page.ScrollForTest.contentViewport.style.minHeight = 160;
            for (int i = 0; i < page.RowCount; i++) page.RowElementForTest(i).style.minHeight = 20;
            panel.Layout();

            VisualElement viewport = page.ScrollForTest.contentViewport;
            Assert.That(viewport.worldBound.height, Is.GreaterThan(0),
                $"the viewport is laid out (scroll={page.ScrollForTest.worldBound}, viewport={viewport.worldBound}, " +
                $"resolved={page.ScrollForTest.resolvedStyle.height}/{viewport.resolvedStyle.height}, " +
                $"display={page.ScrollForTest.resolvedStyle.display}/{viewport.resolvedStyle.display}, " +
                $"panel={page.ScrollForTest.panel != null}, samePanel={page.ScrollForTest.panel == viewport.panel})");
            for (int i = 0; i < page.RowCount; i++)
            {
                page.Select(i, false); // Move: immediate ScrollTo (stale bounds) + the deferred re-scroll queued
                panel.Layout();        // the fresh rows' layout lands
                page.Tick();           // the deferred re-scroll, now with real bounds
                panel.Layout();        // apply the scroll offset
                VisualElement e = page.RowElementForTest(i);
                Assert.That(e, Is.Not.Null);
                Rect r = e.worldBound, v = viewport.worldBound;
                Assert.That(r.height, Is.GreaterThan(0), $"row {i} is laid out");
                Assert.That(r.yMin, Is.GreaterThanOrEqualTo(v.yMin - 1f), $"row {i} must start inside the viewport");
                Assert.That(r.yMax, Is.LessThanOrEqualTo(v.yMax + 1f),
                    $"row {i} must end inside the viewport (no half-clipped selected row)");
            }
        }

        // review of B454 (SafeScroll): a move keeps its row for the next Tick's re-scroll (rows built in the move's
        // frame have no layout yet). When the mods republish before that Tick, Tick rebuilds first and the kept row is
        // gone: the bare ScrollTo threw on it (the owner's build 208 log). Skipping it is not enough, the selected row
        // would stay out of view: the re-scroll follows the same row's new element, one Tick later, once it has a layout
        [Test]
        public void ARepublishBeforeTheReScrollStillScrollsTheSelectedRow()
        {
            ModActions.Set(new[] { ScrollMod() });
            using var panel = new TestUiPanel(1600, 900);
            Build(panel.Root);
            panel.Root[0].style.height = 900; // the ui-dimmer layer (ffxu.uss) is not loaded here: give it its height
            _view.TickOpen(null, false);
            _view.SelectHome(PauseView.HomeRow.Mods);
            var page = _view.ModsViewForTest;
            _view.HandleOpenInput(Keys(confirm: true)); // open Scroll Mod
            page.ScrollForTest.style.minHeight = 160;
            page.SetSectionCollapsedForTest("long", false); // 31 fresh rows, no layout yet
            Assert.That(page.RowCount, Is.EqualTo(31));
            page.ScrollForTest.contentViewport.style.minHeight = 160;
            page.Select(25, false); // Move: its first ScrollTo finds no bounds; the re-scroll is queued for the next Tick
            Assert.That(page.RescrollQueuedForTest, Is.True);
            ModActions.Set(new[] { ScrollMod() }); // a mod republishes in that same frame: the next Tick rebuilds
            panel.Layout();
            page.Tick(); // the rebuild replaced the rows, so the kept row is gone
            Assert.That(page.RowCount, Is.EqualTo(31), "the page shows the republished rows");
            bool kept = page.RescrollQueuedForTest; // read here: the next Tick runs it and drops it
            for (int i = 0; i < page.RowCount; i++) page.RowElementForTest(i).style.minHeight = 20; // as the stylesheet gives them
            panel.Layout();
            page.Tick(); // the re-scroll, now on a row with a layout
            Assert.That(page.RescrollQueuedForTest, Is.False, "once");
            panel.Layout(); // apply the scroll offset
            VisualElement viewport = page.ScrollForTest.contentViewport;
            Rect r = page.RowElementForTest(25).worldBound, v = viewport.worldBound;
            Assert.That(r.height, Is.GreaterThan(0), "row 25 is laid out");
            Assert.That(r.yMin, Is.GreaterThanOrEqualTo(v.yMin - 1f), "the selected row must start inside the viewport");
            Assert.That(r.yMax, Is.LessThanOrEqualTo(v.yMax + 1f), "the selected row must end inside the viewport");
            Assert.That(kept, Is.True, "the re-scroll follows the row's new element: kept, not dropped");
        }

        /// <summary>One mod with a long section, collapsed until opened (new objects each call, as each publish gives).</summary>
        private static ModActionGroup ScrollMod()
        {
            var g = new ModActionGroup { ModId = "scroll", Name = "Scroll Mod" };
            g.Sections.Add(new ModActionSection { Id = "long", Label = "Long Section", Collapsed = true });
            for (int a = 0; a < 30; a++)
            {
                var act = new ModAction
                {
                    Id = a.ToString(), Label = "Row " + a, Description = "desc " + a, SectionId = "long",
                    Run = () => null,
                };
                act.Buttons.Add(new ModActionButton { Id = a.ToString(), Label = "Go", Run = () => null });
                g.Actions.Add(act);
            }
            return g;
        }

        // lane B415 (review; lead check): nothing per frame. A shown page holding a locked section, in a real panel,
        // allocates nothing on an idle Tick; and the re-scroll a move queues runs on the next Tick and is cleared
        // there: once per move, not every frame
        [Test]
        public void AShownActionsPageWithALockedSectionSpendsNothingWhileIdle()
        {
            var g = MakeRichGroup();
            LockSections(g, "party");
            ModActions.Set(new[] { g });
            using var panel = new TestUiPanel(1600, 900);
            Build(panel.Root);
            panel.Root[0].style.height = 900; // the ui-dimmer layer (ffxu.uss) is not loaded here: give it its height
            _view.TickOpen(null, false);
            _view.SelectHome(PauseView.HomeRow.Mods);
            var page = _view.ModsViewForTest;
            _view.HandleOpenInput(Keys(confirm: true)); // open the mod
            Assert.That(page.RowCount, Is.EqualTo(2), "the locked header and the unlocked one");
            page.Tick(); // settles whatever the open queued
            Assert.That(page.RescrollQueuedForTest, Is.False);
            Assert.That(page.IsSectionLocked("party"), Is.True, "the cursor is on the locked header");
            Assert.That(page.Cursor, Is.Zero);
            Assert.That(Badge(page, 0), Is.EqualTo("Cheats off"));

            int blocks = Allocations.Least(() => { for (int i = 0; i < 100; i++) page.Tick(); });
            Assert.That(blocks, Is.Zero, "a shown page with no key and no new publish allocates nothing a Tick");

            // the deferred re-scroll: a move queues it, the next Tick runs it and drops it
            _view.HandleOpenInput(Keys(down: true));
            Assert.That(page.Cursor, Is.EqualTo(1));
            Assert.That(page.RescrollQueuedForTest, Is.True, "a move queues the re-scroll");
            page.Tick();
            Assert.That(page.RescrollQueuedForTest, Is.False, "the Tick after the move ran it: once, not every frame");
            Assert.That(Allocations.Least(() => { for (int i = 0; i < 100; i++) page.Tick(); }), Is.Zero,
                "the Ticks after it scroll no more");
        }

        // lane B415 (lead check on still 05b; review): a locked header reads as greyed, not just dimmed — muted
        // title/count colours like other disabled rows — and still shows the cursor: its hover/selected style must
        // differ from its plain one (the lane's first cut gave both the same colours, so on the locked page the cursor
        // was invisible, by keys and by mouse alike)
        [Test]
        public void LockedSectionsHaveMutedTextAndAVisibleCursorInTheStylesheet()
        {
            string uss = System.IO.File.ReadAllText("Assets/FFXU/Runtime/UI/Resources/pc-menu.uss");
            Assert.That(uss, Does.Contain(".pc-mod-section-locked .pc-mod-section-title { color: #9db2b3; }"),
                "locked section titles are muted");
            Assert.That(uss, Does.Contain(".pc-mod-section-locked .pc-mod-section-count { color: #7b9698; }"),
                "locked section counts are muted");
            string plain = UssRule(uss, ".pc-mod-section-locked"), selected = UssRule(uss, ".pc-mod-section-locked.ui-row-selected");
            Assert.That(plain, Is.Not.Null, "the locked header has its own rule");
            Assert.That(selected, Is.Not.Null, "the locked header has a hover/selected rule");
            foreach (string property in new[] { "background-color", "border-color", "border-left-color" })
                Assert.That(UssProperty(selected, property), Is.Not.Null.And.Not.EqualTo(UssProperty(plain, property)),
                    $"a selected locked header shows another {property} than an unselected one (the cursor must be seen)");
            // and it is not the gold of a live selection either
            Assert.That(UssProperty(selected, "border-color"), Is.Not.EqualTo(UssProperty(UssRule(uss, ".pc-mod-section.ui-row-selected"), "border-color")));
        }

        // lane B415 (review; the lead's decision): a mod's button labels may be the game's text in the player's
        // language, so they can be longer than English ones (the host cuts a button label at 32 characters). By these
        // rules a button keeps the width its label needs and its line wraps onto another one, never past the page,
        // and a long row name wraps inside its row. Checked as rules: this test panel loads no stylesheet
        [Test]
        public void LongButtonLabelsWrapInsideTheirRowInTheStylesheet()
        {
            string uss = System.IO.File.ReadAllText("Assets/FFXU/Runtime/UI/Resources/pc-menu.uss");
            foreach (string selector in new[] { ".pc-mod-btn-row", ".pc-mod-btn-line" })
                Assert.That(UssProperty(UssRule(uss, selector), "flex-wrap"), Is.EqualTo("wrap"), selector + " wraps");
            string name = UssRule(uss, ".pc-mod-btn-name");
            Assert.That(UssProperty(name, "white-space"), Is.EqualTo("normal"), "a long row name wraps");
            Assert.That(UssProperty(name, "max-width"), Is.EqualTo("100%"), "a long row name never passes its row");
            Assert.That(UssProperty(UssRule(uss, ".pc-mod-btn"), "flex-shrink"), Is.EqualTo("0"),
                "a button keeps the width its label needs: the line wraps under it instead of squeezing it");
        }

        /// <summary>The body of the first rule of <paramref name="uss"/> that counts <paramref name="selector"/> among
        /// its selectors; null when the sheet has none.</summary>
        private static string UssRule(string uss, string selector)
        {
            foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(uss, @"(?m)^([^{}\n]+)\{([^}]*)\}"))
                foreach (string s in m.Groups[1].Value.Split(','))
                    if (s.Trim() == selector) return m.Groups[2].Value;
            return null;
        }

        /// <summary>The value of <paramref name="property"/> in a rule body (<see cref="UssRule"/>), or null.</summary>
        private static string UssProperty(string rule, string property)
        {
            if (rule == null) return null;
            var m = System.Text.RegularExpressions.Regex.Match(rule, @"(?<![\w-])" + System.Text.RegularExpressions.Regex.Escape(property) + @"\s*:\s*([^;]+);");
            return m.Success ? m.Groups[1].Value.Trim() : null;
        }

        // A real editor panel so layout, worldBounds and ScrollView scrolling run in EditMode
        // (same reflection approach as HudAnimAvoidanceTests.TestUiPanel).
        private sealed class TestUiPanel : System.IDisposable
        {
            private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
            private readonly ScriptableObject _owner;
            private readonly object _panel;
            private readonly object _updater;
            private readonly System.Reflection.MethodInfo _updatePhase;
            private readonly object _phaseStyles, _phaseLayout, _phaseTransform;
            internal readonly VisualElement Root;

            internal TestUiPanel(int width, int height)
            {
                _owner = ScriptableObject.CreateInstance<PanelSettings>();
                var uiAsm = typeof(VisualElement).Assembly;
                var panelType = uiAsm.GetType("UnityEngine.UIElements.Panel");
                var create = panelType.GetMethod("CreateEditorPanel", Any, null, new[] { typeof(ScriptableObject) }, null);
                _panel = create.Invoke(null, new object[] { _owner });
                var panelAsm = _panel.GetType();
                var phaseType = uiAsm.GetType("UnityEngine.UIElements.VisualTreeUpdatePhase");
                _updater = panelAsm.GetField("m_VisualTreeUpdater", Any).GetValue(_panel);
                _updatePhase = _updater.GetType().GetMethod("UpdateVisualTreePhase", Any, null, new[] { phaseType }, null);
                _phaseStyles = System.Enum.Parse(phaseType, "Styles");
                _phaseLayout = System.Enum.Parse(phaseType, "Layout");
                _phaseTransform = System.Enum.Parse(phaseType, "TransformClip");
                Root = (VisualElement)panelAsm.GetProperty("visualTree", Any).GetValue(_panel);
                Root.style.width = width;
                Root.style.height = height;
            }

            internal void Layout()
            {
                for (int pass = 0; pass < 2; pass++)
                {
                    _updatePhase.Invoke(_updater, new[] { _phaseStyles });
                    _updatePhase.Invoke(_updater, new[] { _phaseLayout });
                    _updatePhase.Invoke(_updater, new[] { _phaseTransform });
                }
            }

            public void Dispose()
            {
                if (_panel is System.IDisposable d) d.Dispose();
                Object.DestroyImmediate(_owner);
            }
        }

        // lane B396 (primer-scan-budget): Esc › Mods › Logs
        private static void LogLines()
        {
            long t = new System.DateTime(2026, 12, 15, 21, 4, 5).Ticks;
            ModLogBook.Add("a", "Mod A", "hello", false, t);
            ModLogBook.Add("b", "Mod B", "took too long and was stopped; see Mods › Logs", true, t);
            ModLogBook.Add("a", "Mod A", "again", false, t);
        }

        [Test]
        public void TheModsLogIsTheLastRowAndOpensEvenWithoutActions()
        {
            LogLines();
            Build();
            _view.TickOpen(null, false);
            _view.SelectHome(PauseView.HomeRow.Mods);
            Assert.That(_view.Screen, Is.EqualTo("Mods"), "a stopped mod's lines are reachable though no mod has an action");
            var page = _view.ModsViewForTest;
            Assert.That(page.RowCount, Is.EqualTo(1));
            Assert.That(page.RowText(0), Is.EqualTo(ModActionsView.LogsRow));
            _view.HandleOpenInput(Keys(confirm: true));
            Assert.That(page.Current, Is.EqualTo(ModActionsView.Level.Logs));
            Assert.That(page.Title, Is.EqualTo("Mods › Logs"));
            var logs = page.LogsForTest;
            Assert.That(logs.LineCount, Is.EqualTo(3));
            Assert.That(logs.LineText(0), Is.EqualTo("21:04:05 · Mod A · hello"), "time · mod · text, oldest first");
            Assert.That(logs.LineText(2), Is.EqualTo("21:04:05 · Mod A · again"), "newest last");
            Assert.That(logs.LineIsError(1), Is.True, "errors in the error colour");
            Assert.That(logs.LineIsError(0), Is.False);

            // a line written while the page is shown comes on the next frame
            ModLogBook.Add("c", "Mod C", "late", false, 0);
            _view.TickOpen(null, false);
            Assert.That(logs.LineCount, Is.EqualTo(4));

            _view.HandleOpenInput(Keys(back: true));
            Assert.That(page.Current, Is.EqualTo(ModActionsView.Level.Mods));
            Assert.That(page.RowText(page.Cursor), Is.EqualTo(ModActionsView.LogsRow), "back on the Logs row");
            _view.HandleOpenInput(Keys(back: true));
            Assert.That(_view.Screen, Is.EqualTo("Home"));
        }

        [Test]
        public void TheLogsBarFiltersCopiesClearsAndOpensTheFolderByKeys()
        {
            Publish(2, 1);
            LogLines();
            Build();
            _view.TickOpen(null, false);
            _view.SelectHome(PauseView.HomeRow.Mods);
            var page = _view.ModsViewForTest;
            Assert.That(page.RowCount, Is.EqualTo(3), "two mods, then Logs");
            _view.HandleOpenInput(Keys(up: true));
            _view.HandleOpenInput(Keys(confirm: true));
            var logs = page.LogsForTest;
            string copied = null, opened = null;
            string folder = "/tmp/ffxu-logs-test";
            logs.CopyText = t => copied = t;
            logs.OpenFolder = f => opened = f;
            logs.LogFolder = () => folder;

            Assert.That(logs.BarCursor, Is.EqualTo(ModLogsView.Bar.Filter));
            Assert.That(logs.FilterLabel, Is.EqualTo("All mods"));
            _view.HandleOpenInput(Keys(confirm: true));
            Assert.That(logs.FilterLabel, Is.EqualTo("Mod: Mod A"));
            Assert.That(logs.LineCount, Is.EqualTo(2));
            _view.HandleOpenInput(Keys(confirm: true));
            Assert.That(logs.FilterLabel, Is.EqualTo("Mod: Mod B"));
            Assert.That(logs.LineCount, Is.EqualTo(1));
            Assert.That(logs.LineIsError(0), Is.True);
            _view.HandleOpenInput(Keys(confirm: true));
            Assert.That(logs.FilterLabel, Is.EqualTo("All mods"), "after the last mod, All again");

            // Down walks the lines, Up from the first goes back to the bar
            _view.HandleOpenInput(Keys(down: true));
            Assert.That(logs.LineCursor, Is.EqualTo(0));
            Assert.That(page.Description, Does.Contain("Up/Down"));
            _view.HandleOpenInput(Keys(up: true));
            Assert.That(logs.LineCursor, Is.EqualTo(-1));

            _view.HandleOpenInput(Keys(right: true));
            Assert.That(logs.BarCursor, Is.EqualTo(ModLogsView.Bar.Copy));
            _view.HandleOpenInput(Keys(confirm: true));
            Assert.That(copied, Is.EqualTo(ModLogBook.Text(null)));
            Assert.That(copied, Does.Contain("[error] 21:04:05 · Mod B · took too long"));
            Assert.That(ModActions.Note, Is.EqualTo("Copied 3 lines."));

            _view.HandleOpenInput(Keys(left: true));
            _view.HandleOpenInput(Keys(left: true));
            Assert.That(logs.BarCursor, Is.EqualTo(ModLogsView.Bar.Folder), "Left wraps along the bar");
            _view.HandleOpenInput(Keys(confirm: true));
            Assert.That(opened, Is.EqualTo(folder));
            folder = null; // not a desktop: nothing to open, said so
            opened = null;
            _view.HandleOpenInput(Keys(confirm: true));
            Assert.That(opened, Is.Null);
            Assert.That(ModActions.Note, Is.EqualTo("There is no log folder to open here."));

            logs.SelectBar(ModLogsView.Bar.Clear);
            _view.HandleOpenInput(Keys(confirm: true));
            Assert.That(ModLogBook.Count, Is.Zero);
            Assert.That(logs.LineCount, Is.Zero);
            Assert.That(page.Current, Is.EqualTo(ModActionsView.Level.Logs), "the page stays");
        }

        [Test]
        public void AShownLogsPageSpendsNothingWhileNoLineComes()
        {
            for (int i = 0; i < ModLogBook.Capacity; i++) ModLogBook.Add(i % 3 == 0 ? "a" : "b", "Mod", "line " + i, i % 5 == 0, i);
            Build();
            _view.TickOpen(null, false);
            _view.SelectHome(PauseView.HomeRow.Mods);
            var page = _view.ModsViewForTest;
            page.OpenLogs();
            Assert.That(page.LogsForTest.LineCount, Is.EqualTo(ModLogBook.Capacity));
            page.Tick();
            int blocks = Allocations.Least(() => { for (int i = 0; i < 100; i++) page.Tick(); });
            Assert.That(blocks, Is.Zero, "a shown page with no new line allocates nothing a frame");
        }

        // ---- lane B435 (the owner, 2026-12-16: "these menus need a way to navigate back with the mouse (and ultimately
        // resume the game)"): Back and Resume on every Mods page, by mouse, keys and pad ----

        private void OpenMods(int mods, int each)
        {
            Publish(mods, each);
            Build();
            _view.TickOpen(null, false);
            _view.SelectHome(PauseView.HomeRow.Mods);
            Assert.That(_view.Screen, Is.EqualTo("Mods"));
        }

        /// <summary>The pad's frame: the D-pad's steps and one button (4096 A, 8192 B, 32768 Y), as PauseView maps them.</summary>
        private static PauseView.MenuKeys Pad(bool down = false, bool up = false, bool left = false, bool right = false, int button = 0) =>
            new PauseView.MenuKeys
            {
                Down = down, Up = up, Left = left, Right = right, Pad = button,
                Confirm = button == 4096, Back = button == 8192, Toggle = button == 32768,
            };

        private void DownToTheBar(ModActionsView page)
        {
            for (int i = 0; i <= page.RowCount && !page.OnNav; i++) _view.HandleOpenInput(Keys(down: true));
            Assert.That(page.OnNav, Is.True, "Down past the last row reaches Back / Resume");
        }

        private void PadDownToTheBar(ModActionsView page)
        {
            // a pad step is a fresh press: the frame after it releases the D-pad
            for (int i = 0; i <= page.RowCount && !page.OnNav; i++)
            {
                _view.HandleOpenInput(Pad(down: true));
                _view.HandleOpenInput(new PauseView.MenuKeys());
            }
            Assert.That(page.OnNav, Is.True, "D-pad Down past the last row reaches Back / Resume");
        }

        [Test]
        public void EveryModsPageEndsInBackAndResumeForTheMouse()
        {
            OpenMods(2, 1);
            var page = _view.ModsViewForTest;
            var buttons = page.NavButtonsForTest;
            Assert.That(buttons.Count, Is.EqualTo(2), "Back and Resume");
            Assert.That(buttons[0].text, Is.EqualTo(ModActionsView.BackText));
            Assert.That(buttons[1].text, Is.EqualTo(ModActionsView.ResumeText));
            foreach (var b in buttons)
            {
                Assert.That(page.Root.Contains(b), Is.True, b.name + " is on the page");
                Assert.That(b.focusable, Is.False, "the keys reach it through the ring, never through Tab");
            }

            // a mod's actions: the pointer over Back takes the turn; Back returns to the mods list and the menu stays
            _view.HandleOpenInput(Keys(confirm: true));
            Assert.That(page.Current, Is.EqualTo(ModActionsView.Level.Actions));
            page.HoverNavForTest(0);
            Assert.That(page.OnNav, Is.True, "the pointer over Back takes the turn");
            Assert.That(page.NavFocused(0), Is.True);
            page.PressNavForTest(0);
            Assert.That(page.Current, Is.EqualTo(ModActionsView.Level.Mods), "Back on a mod's actions returns to the mods list");
            Assert.That(_view.Screen, Is.EqualTo("Mods"), "the menu stays open");

            // the filter's results
            page.SetFilter("Action");
            Assert.That(page.Current, Is.EqualTo(ModActionsView.Level.Filter));
            page.PressNavForTest(0);
            Assert.That(page.Current, Is.EqualTo(ModActionsView.Level.Mods), "Back on the filter's results returns to the mods list");

            // the logs
            LogLines();
            page.OpenLogs();
            Assert.That(page.Current, Is.EqualTo(ModActionsView.Level.Logs));
            Assert.That(page.LogsForTest.Shown, Is.True);
            page.HoverNavForTest(1);
            Assert.That(page.OnNav, Is.True, "the pointer over Resume takes the turn on the logs too");
            page.PressNavForTest(0);
            Assert.That(page.Current, Is.EqualTo(ModActionsView.Level.Mods), "Back on the logs returns to the mods list");
            Assert.That(page.LogsForTest.Shown, Is.False);

            // the mods list: Back is the menu's own Back (Home)
            page.PressNavForTest(0);
            Assert.That(_view.Screen, Is.EqualTo("Home"), "Back on the mods list goes back to the PC menu");

            // Resume closes the menu from the mods list
            _view.SelectHome(PauseView.HomeRow.Mods);
            Assert.That(_view.Screen, Is.EqualTo("Mods"));
            page.PressNavForTest(1);
            Assert.That(_view.Screen, Is.Empty, "Resume closes the menu");

            // and from a page further in
            _view.OpenForTest();
            _view.SelectHome(PauseView.HomeRow.Mods);
            Assert.That(page.Current, Is.EqualTo(ModActionsView.Level.Mods), "the page opens on the mods list again");
            _view.HandleOpenInput(Keys(confirm: true));
            Assert.That(page.Current, Is.EqualTo(ModActionsView.Level.Actions));
            page.PressNavForTest(1);
            Assert.That(_view.Screen, Is.Empty, "Resume on a mod's actions closes the menu too");
        }

        [Test]
        public void KeysReachBackAndResumePastTheLastRow()
        {
            OpenMods(2, 1);
            var page = _view.ModsViewForTest;
            int last = page.RowCount - 1; // Mod 00, Mod 01, then Logs
            for (int i = 0; i < last; i++) _view.HandleOpenInput(Keys(down: true));
            Assert.That(page.Cursor, Is.EqualTo(last));
            Assert.That(page.OnNav, Is.False, "the rows alone have the turn");
            _view.HandleOpenInput(Keys(down: true));
            Assert.That(page.OnNav, Is.True, "Down past the last row reaches the bar");
            Assert.That(page.NavCursor, Is.EqualTo(0), "on Back");
            Assert.That(page.NavFocused(0), Is.True);
            Assert.That(page.NavFocused(1), Is.False);
            Assert.That(page.Description, Does.Contain("PC menu"), "the line under the list says where Back goes");
            _view.HandleOpenInput(Keys(right: true));
            Assert.That(page.NavCursor, Is.EqualTo(1), "Right chooses Resume");
            Assert.That(page.NavFocused(1), Is.True);
            Assert.That(page.NavFocused(0), Is.False);
            Assert.That(page.Description, Does.Contain("Resume"));
            _view.HandleOpenInput(Keys(left: true));
            Assert.That(page.NavCursor, Is.EqualTo(0), "Left chooses Back again");
            _view.HandleOpenInput(Keys(down: true));
            Assert.That(page.OnNav, Is.False, "Down from the bar goes on to the first row");
            Assert.That(page.Cursor, Is.EqualTo(0));
            Assert.That(page.NavFocused(0), Is.False, "no button stays lit");
            _view.HandleOpenInput(Keys(up: true));
            Assert.That(page.Cursor, Is.EqualTo(last), "Up from the first row still wraps to the last");
            _view.HandleOpenInput(Keys(down: true));
            Assert.That(page.OnNav, Is.True);
            _view.HandleOpenInput(Keys(right: true));
            _view.HandleOpenInput(Keys(confirm: true));
            Assert.That(_view.Screen, Is.Empty, "Confirm on Resume closes the menu");

            // Confirm on Back: the menu goes back a page
            _view.OpenForTest();
            _view.SelectHome(PauseView.HomeRow.Mods);
            DownToTheBar(page);
            _view.HandleOpenInput(Keys(confirm: true));
            Assert.That(_view.Screen, Is.EqualTo("Home"), "Confirm on Back at the mods list goes back to the PC menu");

            // Esc is still Back everywhere on the page
            _view.SelectHome(PauseView.HomeRow.Mods);
            _view.HandleOpenInput(Keys(down: true));
            _view.HandleOpenInput(Keys(confirm: true));
            Assert.That(page.Current, Is.EqualTo(ModActionsView.Level.Actions));
            _view.HandleOpenInput(Keys(back: true));
            Assert.That(page.Current, Is.EqualTo(ModActionsView.Level.Mods), "Esc on a mod's actions returns to the mods list");
            _view.HandleOpenInput(Keys(down: true));
            _view.HandleOpenInput(Keys(back: true));
            Assert.That(page.OnNav, Is.False, "Esc leaves the bar");
            Assert.That(_view.Screen, Is.EqualTo("Home"), "Esc at the mods list goes back to the PC menu");
        }

        [Test]
        public void PadReachesBackAndResumePastTheLastRow()
        {
            OpenMods(2, 1);
            var page = _view.ModsViewForTest;
            PadDownToTheBar(page);
            _view.HandleOpenInput(Pad(right: true));
            Assert.That(page.NavCursor, Is.EqualTo(1), "D-pad Right chooses Resume");
            _view.HandleOpenInput(Pad(left: true));
            Assert.That(page.NavCursor, Is.EqualTo(0), "D-pad Left chooses Back");
            _view.HandleOpenInput(Pad(up: true));
            Assert.That(page.OnNav, Is.False, "D-pad Up returns to the last row");
            Assert.That(page.Cursor, Is.EqualTo(page.RowCount - 1));
            _view.HandleOpenInput(Pad(down: true));
            Assert.That(page.OnNav, Is.True);
            _view.HandleOpenInput(Pad(button: 4096));
            Assert.That(_view.Screen, Is.EqualTo("Home"), "A on Back at the mods list goes back to the PC menu");

            _view.SelectHome(PauseView.HomeRow.Mods);
            PadDownToTheBar(page);
            _view.HandleOpenInput(Pad(right: true));
            _view.HandleOpenInput(Pad(button: 4096));
            Assert.That(_view.Screen, Is.Empty, "A on Resume closes the menu");

            // B is the menu's Back on the bar too (Resume closed the menu: open it again, as Esc would)
            _view.OpenForTest();
            _view.SelectHome(PauseView.HomeRow.Mods);
            PadDownToTheBar(page);
            _view.HandleOpenInput(Pad(button: 8192));
            Assert.That(page.OnNav, Is.False, "B leaves the bar");
            Assert.That(_view.Screen, Is.EqualTo("Home"), "B at the mods list goes back to the PC menu");
        }

        [Test]
        public void TheMouseBackButtonLeavesEveryModsPage()
        {
            double now = 0;
            void MouseBack() { PcMenuRouting.PressMouseBackForTest(); _view.PollOpenKeysForTest(null, null, now += 0.5); }
            OpenMods(2, 1);
            var page = _view.ModsViewForTest;
            MouseBack();
            Assert.That(_view.Screen, Is.EqualTo("Home"), "button 4 on the mods list goes back to the PC menu");

            _view.SelectHome(PauseView.HomeRow.Mods);
            _view.HandleOpenInput(Keys(confirm: true));
            Assert.That(page.Current, Is.EqualTo(ModActionsView.Level.Actions));
            MouseBack();
            Assert.That(page.Current, Is.EqualTo(ModActionsView.Level.Mods), "button 4 on a mod's actions returns to the mods list");

            page.SetFilter("Action");
            Assert.That(page.Current, Is.EqualTo(ModActionsView.Level.Filter));
            MouseBack();
            Assert.That(page.Current, Is.EqualTo(ModActionsView.Level.Mods), "button 4 on the filter's results returns to the mods list");

            LogLines();
            page.OpenLogs();
            Assert.That(page.Current, Is.EqualTo(ModActionsView.Level.Logs));
            MouseBack();
            Assert.That(page.Current, Is.EqualTo(ModActionsView.Level.Mods), "button 4 on the logs returns to the mods list");
        }

        [Test]
        public void TheLogsPageHandsItsRingEndsToBackAndResume()
        {
            LogLines();
            OpenMods(0, 0);
            var page = _view.ModsViewForTest;
            var logs = page.LogsForTest;
            page.OpenLogs();
            Assert.That(logs.LineCount, Is.EqualTo(3));
            Assert.That(logs.OnBar, Is.True);
            Assert.That(logs.OnLastLine, Is.False, "three lines follow the bar");
            Assert.That(logs.BarFocused(ModLogsView.Bar.Filter), Is.True, "the bar's first button is lit");

            // Up off the bar reaches Back / Resume (the nearer end: Resume); nothing of the logs stays lit meanwhile
            _view.HandleOpenInput(Keys(up: true));
            Assert.That(page.OnNav, Is.True, "Up off the logs' bar reaches Back / Resume");
            Assert.That(page.NavCursor, Is.EqualTo(1), "on Resume");
            Assert.That(page.NavFocused(1), Is.True);
            Assert.That(logs.BarFocused(ModLogsView.Bar.Filter), Is.False, "the logs' own cursor is not lit while the bar has the turn");
            Assert.That(page.Description, Does.Contain("Resume"));
            _view.HandleOpenInput(Keys(down: true));
            Assert.That(page.OnNav, Is.False, "Down from the bar goes back to the logs' bar");
            Assert.That(logs.OnBar, Is.True);
            Assert.That(logs.BarFocused(ModLogsView.Bar.Filter), Is.True, "lit again");

            // Down: the bar, line, line, line, then the bar (its Back end), then the logs' bar again
            for (int i = 0; i < 3; i++) _view.HandleOpenInput(Keys(down: true));
            Assert.That(logs.LineCursor, Is.EqualTo(2), "the last line");
            Assert.That(logs.LineFocused(2), Is.True);
            Assert.That(logs.OnLastLine, Is.True);
            _view.HandleOpenInput(Keys(down: true));
            Assert.That(page.OnNav, Is.True, "Down off the last line reaches Back / Resume");
            Assert.That(page.NavCursor, Is.EqualTo(0), "on Back");
            Assert.That(logs.LineFocused(2), Is.False, "the line is not lit while the bar has the turn");
            _view.HandleOpenInput(Keys(up: true));
            Assert.That(page.OnNav, Is.False, "Up from the bar returns to the last line");
            Assert.That(logs.LineCursor, Is.EqualTo(2));
            Assert.That(logs.LineFocused(2), Is.True);
            _view.HandleOpenInput(Keys(down: true));
            Assert.That(page.OnNav, Is.True);
            _view.HandleOpenInput(Keys(down: true));
            Assert.That(page.OnNav, Is.False);
            Assert.That(logs.OnBar, Is.True, "round again: the logs' bar");

            // the bar works here too, and the logs light their own cursor again when they come back
            _view.HandleOpenInput(Keys(up: true));
            Assert.That(page.OnNav, Is.True, "Up off the logs' bar reaches the bar's Resume end");
            Assert.That(page.NavCursor, Is.EqualTo(1));
            _view.HandleOpenInput(Keys(left: true));
            _view.HandleOpenInput(Keys(confirm: true));
            Assert.That(page.Current, Is.EqualTo(ModActionsView.Level.Mods), "Back on the logs returns to the mods list");
            Assert.That(logs.OuterFocus, Is.False, "the logs' cursor will light again next time");
            page.OpenLogs();
            Assert.That(logs.BarFocused(ModLogsView.Bar.Filter), Is.True, "the logs open with their bar lit");
            page.PressNavForTest(1);
            Assert.That(_view.Screen, Is.Empty, "Resume on the logs closes the menu");
        }

        [Test]
        public void TheBackAndResumeBarIsInTheStyleSheetAndTheHelpLineNamesIt()
        {
            string uss = System.IO.File.ReadAllText("Assets/FFXU/Runtime/UI/Resources/pc-menu.uss");
            string bar = UssRule(uss, ".pc-mod-nav"), button = UssRule(uss, ".pc-mod-nav-btn");
            Assert.That(bar, Is.Not.Null, ".pc-mod-nav: the bar under the list");
            Assert.That(UssProperty(bar, "flex-direction"), Is.EqualTo("row"), "Back and Resume sit beside each other");
            Assert.That(UssProperty(bar, "flex-shrink"), Is.EqualTo("0"), "the list gives way, never the bar");
            Assert.That(button, Is.Not.Null, ".pc-mod-nav-btn sizes its buttons");
            Assert.That(UssProperty(button, "height"), Is.EqualTo("32px"), "a button the pointer can hit");
            Publish(2, 1);
            Build();
            _view.TickOpen(null, false);
            _view.SelectHome(PauseView.HomeRow.Mods);
            Assert.That(_view.Screen, Is.EqualTo("Mods"));
            _view.TickOpen(null, false);
            string help = _view.HelpTextForTest;
            Assert.That(help, Does.Contain("Back"), "the help line still names Back");
            Assert.That(help, Does.Contain("Resume"), "and the bar's Resume");
        }

        // ---- review of lane B435 ----

        [Test]
        public void TheModsPageHelpLineNamesDownOnceBeforeBackAndResume()
        {
            // the lead (2026-12-16): the legend's last item read "[↓]↓ Back · Resume"
            Publish(2, 1);
            Build();
            _view.TickOpen(null, false);
            _view.SelectHome(PauseView.HomeRow.Mods);
            _view.TickOpen(null, false);
            string help = _view.HelpTextForTest;
            Assert.That(help, Does.Contain("[↓] Back · Resume"), "one Down, in its cap, then the bar");
            Assert.That(help, Does.Not.Contain("↓↓"), "no second, bare arrow: " + help);
            Assert.That(help, Does.Not.Match(@"\][↓↑←→]"), "nothing bare follows a key cap: " + help);
        }


        [Test]
        public void ThePointerBackOnTheCursorRowTakesTheTurnFromTheBarOnAModsPage()
        {
            // a rich page's rows (a section header, a button row, an action row) skipped the rule the plain list's rows
            // keep: with the pointer back on the row that holds the cursor the bar stayed lit, and Enter pressed the bar
            var g = MakeRichGroup();
            g.Actions.Insert(1, new ModAction
            {
                Id = "plain", Label = "Plain", Description = "A plain action", SectionId = "party",
                Run = () => { _ran.Add("plain"); return null; },
            });
            ModActions.Set(new[] { g });
            Build();
            _view.TickOpen(null, false);
            _view.SelectHome(PauseView.HomeRow.Mods);
            var page = _view.ModsViewForTest;
            Assert.That(page.IsRichActions, Is.True);
            Assert.That(page.RowCount, Is.EqualTo(4), "a header, a button row, an action row, a header");
            int[] rows = { 0, 1, 2 };
            string[] lines = { "Whole party AP", "Party gets 100 AP", "A plain action" };
            for (int k = 0; k < rows.Length; k++)
            {
                if (k > 0) _view.HandleOpenInput(Keys(down: true));
                Assert.That(page.Cursor, Is.EqualTo(rows[k]));
                page.HoverNavForTest(0);
                Assert.That(page.OnNav, Is.True, "the pointer over Back takes the turn (row " + rows[k] + ")");
                page.HoverRowForTest(rows[k]);
                Assert.That(page.OnNav, Is.False, "back on the cursor's row " + rows[k] + ": the row takes the turn back");
                Assert.That(page.NavFocused(0), Is.False, "no button of the bar stays lit");
                Assert.That(page.Cursor, Is.EqualTo(rows[k]), "the cursor did not move");
                Assert.That(page.Description, Is.EqualTo(lines[k]), "the row's own line is back");
            }
            _view.HandleOpenInput(Keys(confirm: true));
            Assert.That(_ran, Is.EqualTo(new[] { "plain" }), "Enter runs the row the pointer is on, not the bar");
            Assert.That(_view.Screen, Is.EqualTo("Mods"), "the menu stays open");

            // the bar still takes the turn from any row, and its click works after the pointer went back and forth
            page.HoverNavForTest(1);
            page.HoverRowForTest(2);
            Assert.That(page.OnNav, Is.False);
            page.HoverNavForTest(1);
            Assert.That(page.OnNav, Is.True);
            page.PressNavForTest(1);
            Assert.That(_view.Screen, Is.Empty, "Resume closes the menu");
        }


        [Test]
        public void ThePointerOnTheLogsOwnControlsTakesTheTurnFromTheBarOnTheModsPage()
        {
            LogLines();
            OpenMods(0, 0);
            var page = _view.ModsViewForTest;
            var logs = page.LogsForTest;
            page.OpenLogs();
            Assert.That(logs.LineCount, Is.EqualTo(3));

            // the pointer on Resume, then on a button of the logs' own bar
            page.HoverNavForTest(1);
            Assert.That(page.OnNav, Is.True, "the pointer over Resume takes the turn");
            Assert.That(logs.BarFocused(ModLogsView.Bar.Filter), Is.False, "the logs' own cursor is dark meanwhile");
            logs.HoverBarForTest((int)ModLogsView.Bar.Copy);
            Assert.That(page.OnNav, Is.False, "a button of the logs' own bar takes the turn back");
            Assert.That(page.NavFocused(1), Is.False, "no button of the bar stays lit");
            Assert.That(logs.BarFocused(ModLogsView.Bar.Copy), Is.True, "and the button lights");
            Assert.That(logs.OuterFocus, Is.False);
            _view.HandleOpenInput(Keys(left: true));
            Assert.That(logs.BarFocused(ModLogsView.Bar.Filter), Is.True, "Left is the logs' again: All mods is left of Copy");
            Assert.That(logs.BarFocused(ModLogsView.Bar.Copy), Is.False);
            Assert.That(page.OnNav, Is.False);

            // the pointer on Back, then on a line
            page.HoverNavForTest(0);
            Assert.That(page.OnNav, Is.True);
            logs.PointLineForTest(1);
            Assert.That(page.OnNav, Is.False, "a line of the logs takes the turn back too");
            Assert.That(logs.LineFocused(1), Is.True, "and lights");
            Assert.That(logs.BarFocused(ModLogsView.Bar.Folder), Is.False, "the bar's button went dark");
            _view.HandleOpenInput(Keys(up: true));
            Assert.That(logs.LineFocused(0), Is.True, "Up is the logs' again");
            Assert.That(page.OnNav, Is.False, "not off the bar's end");
            logs.PointLineForTest(2);
            _view.HandleOpenInput(Keys(down: true));
            Assert.That(page.OnNav, Is.True, "Down off the line the pointer chose reaches the bar, as off the last line by keys");
            Assert.That(page.NavCursor, Is.EqualTo(0), "on Back");
        }


        [Test]
        public void AnEmptyModsPageReachesBackAndResumeToo()
        {
            // a filter that matches nothing leaves a page without a row: its ring is the bar alone
            OpenMods(30, 10);
            var page = _view.ModsViewForTest;
            page.SetFilter("nothing-like-this");
            Assert.That(page.Current, Is.EqualTo(ModActionsView.Level.Filter));
            Assert.That(page.RowCount, Is.Zero);
            _view.HandleOpenInput(Keys(down: true));
            Assert.That(page.OnNav, Is.True, "Down on an empty page reaches the bar");
            Assert.That(page.NavFocused(0), Is.True, "on Back");
            _view.HandleOpenInput(Keys(right: true));
            Assert.That(page.NavCursor, Is.EqualTo(1), "Right chooses Resume");
            _view.HandleOpenInput(Keys(up: true));
            Assert.That(page.OnNav, Is.False, "Up leaves the bar (there is no row to land on)");
            _view.HandleOpenInput(Keys(up: true));
            Assert.That(page.OnNav, Is.True, "Up on an empty page reaches the bar too");
            _view.HandleOpenInput(Keys(down: true));
            Assert.That(page.OnNav, Is.False);
            _view.HandleOpenInput(Keys(confirm: true));
            Assert.That(page.OnNav, Is.True, "Confirm on an empty page goes to the bar (nothing to run)");
            _view.HandleOpenInput(Keys(confirm: true));
            Assert.That(page.Current, Is.EqualTo(ModActionsView.Level.Mods), "Confirm again is Back: the mods list");
            Assert.That(page.RowCount, Is.EqualTo(30 + 1));

            // the pad: D-pad Down, then A
            page.SetFilter("nothing-like-this");
            _view.HandleOpenInput(Pad(down: true));
            Assert.That(page.OnNav, Is.True, "D-pad Down on an empty page reaches the bar");
            _view.HandleOpenInput(Pad(button: 4096));
            Assert.That(page.Current, Is.EqualTo(ModActionsView.Level.Mods), "A on Back: the mods list");
        }


        [Test]
        public void TheMouseBackButtonTakesTheKeysBackFromTheFilterBoxOnTheModsPage()
        {
            OpenMods(30, 10);
            var page = _view.ModsViewForTest;
            _view.HandleOpenInput(Keys(toggle: true));
            Assert.That(page.FilterHasKeys, Is.True, "Tab hands the box the keys");
            PcMenuRouting.PressMouseBackForTest();
            _view.PollOpenKeysForTest(null, null, 0.5);
            Assert.That(page.FilterHasKeys, Is.False, "button 4 takes the keys back from the box");
            Assert.That(page.FilterFocusable, Is.False);
            Assert.That(_view.Screen, Is.EqualTo("Mods"), "the page stays open");
        }

        // ---- lane B446 (the owner's build 203 reports, Remastered, Esc › Mods › Save Editor): "the description text at
        // the bottom changes from 2 lines to 1 and the main scrollable area gets bigger"; "when scrolling up/down using
        // arrow keys, the selection jumps when the scroll bar moves: 4x down presses went thrust kick -> stone breath ->
        // aqua breath -> doom -> stone breath" ----

        /// <summary>
        /// The test panel has no theme: its labels have no font, so they are 0 high and nothing wraps or scrolls. The
        /// editor's built-in font stands in for the game's (rows get a height, a long description wraps).
        /// </summary>
        private static readonly Font PanelFont = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");

        /// <summary>
        /// The Mods page on a real editor panel, in a box like the one it has in play: 700 wide (about the menu's
        /// content area at 1280 × 720) and <paramref name="height"/> tall. With one mod that has actions the menu opens
        /// straight on its page.
        /// </summary>
        private ModActionsView OpenOnPanel(TestUiPanel panel, int height = 520)
        {
            Build(panel.Root);
            if (PanelFont != null) panel.Root.style.unityFontDefinition = FontDefinition.FromFont(PanelFont);
            _view.TickOpen(null, false);
            _view.SelectHome(PauseView.HomeRow.Mods);
            var page = _view.ModsViewForTest;
            PageBox(page, height);
            Frames(panel, page);
            return page;
        }

        /// <summary>The Mods page opened on the list of <paramref name="groups"/> (two or more), in a box 700 × 420.</summary>
        private ModActionsView ModsOnPanel(TestUiPanel panel, params ModActionGroup[] groups)
        {
            ModActions.Set(groups);
            Build(panel.Root);
            if (PanelFont != null) panel.Root.style.unityFontDefinition = FontDefinition.FromFont(PanelFont);
            _view.TickOpen(null, false);
            _view.SelectHome(PauseView.HomeRow.Mods);
            var page = _view.ModsViewForTest;
            Assert.That(page.Current, Is.EqualTo(ModActionsView.Level.Mods), "several mods: the list of mods first");
            PageBox(page, 420);
            Frames(panel, page);
            return page;
        }

        /// <summary>The page's own box, in flow under the menu's (the menu's box around it is theme-less here).</summary>
        private static void PageBox(ModActionsView page, int height)
        {
            var s = page.Root.style;
            s.position = Position.Relative;
            s.width = 700;
            s.height = height;
            s.flexShrink = 0;
        }

        /// <summary>The frames after a key or a rebuild: the rows are laid out, the page's next Tick runs its scroll,
        /// the list takes the offset.</summary>
        private static void Frames(TestUiPanel panel, ModActionsView page, int count = 2)
        {
            for (int i = 0; i < count; i++)
            {
                PinRows(page);
                panel.Layout();
                page.Tick();
                panel.Layout();
            }
        }

        /// <summary>The plain list's rows take their height from ffxu.uss (<c>.ui-row</c>), which is not loaded here, so
        /// they would be a few pixels high: 20 px each, that the list is long enough to scroll. A row that names its own
        /// min-height in pc-menu.uss (the rich page's) keeps it.</summary>
        private static void PinRows(ModActionsView page)
        {
            for (int i = 0; i < page.RowCount; i++)
            {
                VisualElement row = page.RowElementForTest(i);
                if (row != null && row.resolvedStyle.minHeight.value <= 0f) row.style.minHeight = 20;
            }
        }

        /// <summary>The pointer itself moves onto <paramref name="element"/> at the panel point <paramref name="at"/>.</summary>
        private static void PointerMoves(VisualElement element, Vector2 at)
        {
            using var move = PointerMoveEvent.GetPooled(new Event { type = EventType.MouseMove, mousePosition = at });
            move.target = element;
            element.SendEvent(move);
        }

        /// <summary>
        /// The pointer enters <paramref name="element"/> without moving: what UI Toolkit sends when rows scroll under a
        /// pointer that stands still (to each element of the chain under it: a button, then its row).
        /// </summary>
        private static void PointerEnters(VisualElement element, Vector2 at)
        {
            using var enter = PointerEnterEvent.GetPooled(new Event { type = EventType.MouseMove, mousePosition = at });
            enter.target = element;
            element.SendEvent(enter);
        }

        /// <summary>The enters the panel sends after a scroll moved the rows under the pointer at <paramref name="at"/>.</summary>
        private static void RowsPassUnderPointer(ModActionsView page, Vector2 at)
        {
            for (int i = 0; i < page.RowCount; i++)
            {
                VisualElement row = page.RowElementForTest(i);
                if (row == null || !row.worldBound.Contains(at)) continue;
                foreach (var button in page.RowButtonsForTest(i))
                    if (button.worldBound.Contains(at)) PointerEnters(button, at);
                PointerEnters(row, at);
            }
        }

        private static Rect Viewport(ModActionsView page) => page.ScrollForTest.contentViewport.worldBound;

        /// <summary><paramref name="now"/> is the box <paramref name="was"/> (to a hundredth of a point).</summary>
        private static void AssertSameBox(Rect now, Rect was, string because)
        {
            Assert.That(now.xMin, Is.EqualTo(was.xMin).Within(0.01f), because);
            Assert.That(now.yMin, Is.EqualTo(was.yMin).Within(0.01f), because);
            Assert.That(now.width, Is.EqualTo(was.width).Within(0.01f), because);
            Assert.That(now.height, Is.EqualTo(was.height).Within(0.01f), because);
        }

        /// <summary><paramref name="now"/> is where <paramref name="was"/>: same top, same height (a nav button that takes
        /// the turn is set in bold and a few px wider).</summary>
        private static void AssertSamePlace(Rect now, Rect was, string because)
        {
            Assert.That(now.yMin, Is.EqualTo(was.yMin).Within(0.01f), because);
            Assert.That(now.height, Is.EqualTo(was.height).Within(0.01f), because);
        }

        /// <summary>The last row that lies whole inside the list's viewport.</summary>
        private static int LastRowInView(ModActionsView page)
        {
            Rect v = Viewport(page);
            int last = -1;
            for (int i = 0; i < page.RowCount; i++)
            {
                Rect r = page.RowElementForTest(i).worldBound;
                if (r.height > 0f && r.yMin >= v.yMin - 0.5f && r.yMax <= v.yMax + 0.5f) last = i;
            }
            return last;
        }

        private static void AssertInView(ModActionsView page, int row, string when)
        {
            Rect v = Viewport(page), r = page.RowElementForTest(row).worldBound;
            Assert.That(r.height, Is.GreaterThan(0f), when + $": row {row} is laid out");
            Assert.That(r.yMin, Is.GreaterThanOrEqualTo(v.yMin - 1f), when + $": row {row} starts inside the viewport (row {r}, viewport {v})");
            Assert.That(r.yMax, Is.LessThanOrEqualTo(v.yMax + 1f), when + $": row {row} ends inside the viewport (row {r}, viewport {v})");
        }

        /// <summary>A rich page like the Save Editor's: one open section whose rows each have a button (a cheat's
        /// <paramref name="rows"/>), with descriptions of every length.</summary>
        private static ModActionGroup Rages(int rows, bool buttons = true)
        {
            var g = new ModActionGroup { ModId = "save-editor", Name = "Save Editor" };
            g.Sections.Add(new ModActionSection { Id = "ronso", Label = "Kimahri: Ronso Rages", Description = "Whole party AP" });
            for (int a = 0; a < rows; a++)
            {
                var act = new ModAction
                {
                    Id = "r" + a, Label = "Rage " + a, SectionId = "ronso", Run = () => null,
                    Description = a % 3 == 0 ? "" : a % 3 == 1 ? "One line." : LongDescription,
                };
                if (buttons) act.Buttons.Add(new ModActionButton { Id = "unlock", Label = "Unlock", Description = "Unlock it", Run = () => null });
                g.Actions.Add(act);
            }
            return g;
        }

        /// <summary>Four lines in a 700 px page: longer than any bundled mod's text.</summary>
        private const string LongDescription =
            "A description that runs over three lines of the page's width, as a third-party mod's may: the list above it "
            + "must not give way to it, nor take room back when the pointer moves on to a row that says less. "
            + "The rest of this text is cut with an ellipsis by the stylesheet's rule for the description line. "
            + "It goes on a little longer still, to be sure of the third line.";

        /// <summary>The height <paramref name="text"/> takes in <paramref name="label"/> at its width.</summary>
        private static float TextHeight(Label label, string text) =>
            label.MeasureTextSize(text, label.layout.width, VisualElement.MeasureMode.Exactly, 0, VisualElement.MeasureMode.Undefined).y;

        [Test]
        public void TheListKeepsItsHeightWhateverTheDescriptionAndTheStatusLineSay()
        {
            ModActions.Set(new[] { Rages(24) });
            using var panel = new TestUiPanel(1600, 900);
            var page = OpenOnPanel(panel);
            Assert.That(page.IsRichActions, Is.True);
            Assert.That(page.RowCount, Is.EqualTo(25), "a section header, then 24 rows");
            // the long description really wraps in this panel: more than twice a one-line one
            var description = (Label)page.DescriptionElementForTest;
            float one = TextHeight(description, "One line."), three = TextHeight(description, LongDescription);
            Assert.That(three, Is.GreaterThan(one * 2f), $"the long description takes three lines or more ({one:F1} px each): {three:F1} px");
            Frames(panel, page);
            Rect list = Viewport(page), nav = page.NavButtonsForTest[0].worldBound;
            float note = page.NoteElementForTest.layout.height;
            Assert.That(list.height, Is.GreaterThan(100f), $"the list has room to lose: viewport {list}");
            Assert.That(nav.yMin, Is.GreaterThanOrEqualTo(list.yMax - 0.5f), "Back and Resume sit under the list");

            // every row: no description, one line, four lines; then the bar's own lines and a long status line
            for (int row = 0; row < page.RowCount; row++)
            {
                page.Select(row, false);
                Frames(panel, page, 1);
                AssertSameBox(Viewport(page), list, $"row {row} ('{page.Description}'): the list keeps its box");
                AssertSamePlace(page.NavButtonsForTest[0].worldBound, nav, $"row {row}: Back and Resume keep their place");
            }
            for (int which = 0; which < 2; which++)
            {
                page.HoverNavForTest(which);
                Frames(panel, page, 1);
                Assert.That(page.OnNav, Is.True, "the pointer is on Back / Resume");
                AssertSameBox(Viewport(page), list, $"the bar's line ('{page.Description}'): the list keeps its box");
                AssertSamePlace(page.NavButtonsForTest[0].worldBound, nav, "Back and Resume keep their place");
            }
            page.HoverRowForTest(4);
            Frames(panel, page, 1);
            ModActions.SetNote(LongDescription);
            Frames(panel, page, 1);
            Assert.That(page.NoteText, Is.EqualTo(LongDescription), "the status line shows what ran");
            Assert.That(page.NoteElementForTest.layout.height, Is.EqualTo(note).Within(0.01f), "the status line keeps its height");
            AssertSameBox(Viewport(page), list, "a long status line: the list keeps its box");
            AssertSamePlace(page.NavButtonsForTest[0].worldBound, nav, "Back and Resume keep their place");
        }

        private static float Px(string value)
        {
            string digits = (value ?? "").Trim();
            return digits.EndsWith("px", System.StringComparison.Ordinal)
                ? float.Parse(digits.Substring(0, digits.Length - 2), System.Globalization.CultureInfo.InvariantCulture)
                : -1f;
        }

        [Test]
        public void TheDescriptionAndStatusLinesKeepOneHeightInTheStyleSheet()
        {
            // checked as rules: the test panel has no theme, so its text is not the game's
            string uss = System.IO.File.ReadAllText("Assets/FFXU/Runtime/UI/Resources/pc-menu.uss");
            float rows = Px(UssProperty(UssRule(uss, ".pc-mod-action-label"), "font-size"));
            foreach (string selector in new[] { ".pc-mods-description", ".pc-mods-note" })
            {
                string rule = UssRule(uss, selector);
                Assert.That(rule, Is.Not.Null, selector + " has its rule");
                Assert.That(Px(UssProperty(rule, "height")), Is.GreaterThan(0f), selector + " keeps one height");
                Assert.That(UssProperty(rule, "overflow"), Is.EqualTo("hidden"), selector + " cuts what does not fit");
                Assert.That(UssProperty(rule, "text-overflow"), Is.EqualTo("ellipsis"), selector + " says so with an ellipsis");
                Assert.That(UssProperty(rule, "flex-shrink"), Is.EqualTo("0"), selector + " is never squeezed");
                float px = Px(UssProperty(rule, "font-size"));
                // a fixed height, not smaller text: 13 px read badly at 1280x720 (lead review)
                Assert.That(px, Is.GreaterThanOrEqualTo(15f), selector + " stays readable");
                Assert.That(px, Is.LessThanOrEqualTo(rows), selector + " is no bigger than the rows' type");
                Assert.That(Px(UssProperty(rule, "height")), Is.GreaterThanOrEqualTo(px * 1.3f), selector + " fits one line");
            }
            string description = UssRule(uss, ".pc-mods-description");
            Assert.That(UssProperty(description, "white-space"), Is.Not.Null.And.Not.EqualTo("nowrap"), "the description wraps");
            float d = Px(UssProperty(description, "font-size"));
            Assert.That(Px(UssProperty(description, "height")), Is.GreaterThanOrEqualTo(d * 2.6f), "the description holds two lines");
        }

        /// <summary>
        /// The owner's report: 4 Down presses from a row went "thrust kick -&gt; stone breath -&gt; aqua breath -&gt; doom
        /// -&gt; stone breath". The list scrolls at a press, its rows pass under the pointer that stands still on a row,
        /// and UI Toolkit sends the row that arrives there an enter: the cursor jumped back to the pointer's row.
        /// </summary>
        private void FourDownPressesWithThePointerOnTheList(bool rich)
        {
            var g = new ModActionGroup { ModId = "save-editor", Name = "Save Editor" };
            const string rages = "Fire Breath,Thrust Kick,Stone Breath,Aqua Breath,Doom,White Wind,Mighty Guard,Self-Destruct,Nova,"
                + "Jump,Fire Breath 2,Thrust Kick 2,Stone Breath 2,Aqua Breath 2,Doom 2,White Wind 2,Mighty Guard 2";
            if (rich) g.Sections.Add(new ModActionSection { Id = "ronso", Label = "Kimahri: Ronso Rages", Description = "All 12 Ronso Rages" });
            string[] names = rages.Split(',');
            int rows = rich ? names.Length : names.Length * 2; // a plain row is about half as high as a button row
            for (int a = 0; a < rows; a++)
            {
                var act = new ModAction
                {
                    Id = "r" + a, Label = names[a % names.Length] + (a < names.Length ? "" : " again"),
                    Description = (a % 2 == 0 ? "Two lines: " : "") + "learned via Lancet.",
                    SectionId = rich ? "ronso" : null, Run = () => null,
                };
                if (rich) act.Buttons.Add(new ModActionButton { Id = "unlock", Label = "Unlock", Description = "Unlock it", Run = () => null });
                g.Actions.Add(act);
            }
            ModActions.Set(new[] { g });
            using var panel = new TestUiPanel(1600, 900);
            var page = OpenOnPanel(panel, 420);
            Assert.That(page.IsRichActions, Is.EqualTo(rich));
            int first = rich ? 1 : 0; // the rich page starts with the section header
            int last = LastRowInView(page);
            Assert.That(last, Is.InRange(first + 1, page.RowCount - 6), $"rows {first}..{last} of {page.RowCount} are in view: the list scrolls");
            Assert.That(page.Cursor, Is.EqualTo(0), "the page opens on its first row");

            // the pointer comes to rest on the second row (Thrust Kick's place): a move onto a row selects it
            VisualElement rest = page.RowElementForTest(first + 1);
            Vector2 pointer = rest.worldBound.center;
            PointerMoves(rest, pointer);
            Assert.That(page.Cursor, Is.EqualTo(first + 1), "the pointer moving onto a row selects it");
            // the keys walk the cursor down to the last row in view: nothing scrolls, no row moves under the pointer
            for (int row = page.Cursor + 1; row <= last; row++) _view.HandleOpenInput(Keys(down: true));
            Assert.That(page.Cursor, Is.EqualTo(last), "the cursor is on the last row in view, the pointer still on the row it came to");

            // four Down presses, as the owner's: the list scrolls, the rows pass under the still pointer, and UI
            // Toolkit sends each row that arrives under it an enter
            float offset = page.ScrollForTest.scrollOffset.y;
            for (int press = 1; press <= 4; press++)
            {
                int expected = page.Cursor + 1;
                _view.HandleOpenInput(Keys(down: true));
                Frames(panel, page, 1);
                RowsPassUnderPointer(page, pointer);
                Assert.That(page.Cursor, Is.EqualTo(expected), $"Down press {press} of 4 moves one row");
                AssertInView(page, expected, $"Down press {press} of 4");
            }
            Assert.That(page.Cursor, Is.EqualTo(last + 4), "four Down presses land four rows on");
            Assert.That(page.ScrollForTest.scrollOffset.y, Is.GreaterThan(offset), "the list did scroll");

            // and Up takes it back one row at a time, the pointer still there
            for (int press = 1; press <= 4; press++)
            {
                _view.HandleOpenInput(Keys(up: true));
                Frames(panel, page, 1);
                RowsPassUnderPointer(page, pointer);
                Assert.That(page.Cursor, Is.EqualTo(last + 4 - press), $"Up press {press} of 4 moves one row");
            }

            // the pointer itself moving still picks the row it moves to
            VisualElement onto = page.RowElementForTest(first);
            PointerMoves(onto, onto.worldBound.center);
            Assert.That(page.Cursor, Is.EqualTo(first), "a move of the pointer onto a row selects it");
            if (rich)
            {
                var buttons = page.RowButtonsForTest(first + 2);
                PointerMoves(buttons[0], buttons[0].worldBound.center);
                Assert.That(page.Cursor, Is.EqualTo(first + 2), "a move of the pointer onto an inline button selects its row");
            }
        }

        [Test]
        public void FourDownPressesMoveFourRowsWithThePointerRestingOnARichPage()
        {
            // the Save Editor's page: sections and button rows
            FourDownPressesWithThePointerOnTheList(rich: true);
        }

        [Test]
        public void FourDownPressesMoveFourRowsWithThePointerRestingOnAPageOfPlainRows()
        {
            // a mod's plain list (no sections, no buttons): the plain list's own rows
            FourDownPressesWithThePointerOnTheList(rich: false);
        }

        /// <summary>A mod with two sections: "top" (four rows, collapsed unless <paramref name="topOpen"/>) and "long"
        /// (rows "Row 0".."Row 29").</summary>
        private static ModActionGroup LongMod(string id, string name, bool topOpen = false)
        {
            var g = new ModActionGroup { ModId = id, Name = name };
            g.Sections.Add(new ModActionSection { Id = "top", Label = "Top", Description = "Top section", Collapsed = !topOpen });
            g.Sections.Add(new ModActionSection { Id = "long", Label = "Long Section", Description = "Long section" });
            for (int a = 0; a < 4; a++)
                g.Actions.Add(new ModAction { Id = "t" + a, Label = "Top " + a, Description = "top " + a, SectionId = "top", Run = () => null });
            for (int a = 0; a < 30; a++)
                g.Actions.Add(new ModAction
                {
                    Id = "r" + a, Label = "Row " + a, Description = "row " + a, SectionId = "long", Run = () => null,
                });
            return g;
        }

        [Test]
        public void AListRebuiltWithItsCursorBackOnTheFirstRowStartsThere()
        {
            // the ScrollView keeps its offset through a rebuild: a list whose cursor went back to its first row (a
            // filter typed again, a page opened from a scrolled one) started in its middle, its selected row out of view
            var mods = new ModActionGroup[24];
            for (int i = 0; i < mods.Length; i++) mods[i] = LongMod(((char)('a' + i)).ToString(), "Mod " + (char)('A' + i));
            using var panel = new TestUiPanel(1600, 900);
            var page = ModsOnPanel(panel, mods);

            // a filter over all the mods, typed again while its list is scrolled to its end
            page.TypeFilter("Row 2"); // Row 2, Row 12 and Row 20..29 ("2" is in each), of every mod
            Assert.That(page.Current, Is.EqualTo(ModActionsView.Level.Filter));
            Assert.That(page.RowCount, Is.EqualTo(24 * 12));
            Frames(panel, page);
            Assert.That(page.Cursor, Is.Zero);
            AssertInView(page, 0, "the filter's first result");
            page.Select(page.RowCount - 1, false);
            Frames(panel, page, 1);
            Assert.That(page.ScrollForTest.scrollOffset.y, Is.GreaterThan(100f), "the list is scrolled down");
            page.TypeFilter("Row 2");
            Assert.That(page.Cursor, Is.Zero, "a new filter selects its first result");
            Frames(panel, page);
            AssertInView(page, 0, "a filter typed over a scrolled list");

            // a mod's page, opened from a mods list that is scrolled to its end
            Assert.That(page.Back(), Is.True);
            Assert.That(page.Current, Is.EqualTo(ModActionsView.Level.Mods));
            page.Select(mods.Length - 1, false);
            Frames(panel, page, 1);
            Assert.That(page.ScrollForTest.scrollOffset.y, Is.GreaterThan(100f), "the mods list is scrolled down");
            _view.HandleOpenInput(Keys(confirm: true));
            Assert.That(page.Current, Is.EqualTo(ModActionsView.Level.Actions), "the last mod's page, 32 rows");
            Frames(panel, page);
            Assert.That(page.Cursor, Is.Zero);
            AssertInView(page, 0, "a page opened over a scrolled list");
        }

        [Test]
        public void ARebuildKeepsTheSelectedRowInViewAndTheScrollStill()
        {
            // a republish that opens rows above the cursor keeps its index: the row there now is one that was above
            // it, and sits where the selected row sat. Nothing scrolls, with the pointer wherever it is
            using var panel = new TestUiPanel(1600, 900);
            var page = ModsOnPanel(panel, LongMod("a", "Mod A"), LongMod("b", "Mod B"));
            _view.HandleOpenInput(Keys(confirm: true)); // open Mod A: its 32 rows
            Frames(panel, page);
            Assert.That(page.RowCount, Is.EqualTo(32), "two section headers, then 30 rows");
            page.Select(4, false); // the third row of the long section, in view without scrolling
            Frames(panel, page, 1);
            Assert.That(page.RowText(page.Cursor), Is.EqualTo("Row 2"));
            AssertInView(page, 4, "selected");

            ModActions.Set(new[] { LongMod("a", "Mod A", topOpen: true), LongMod("b", "Mod B") });
            Frames(panel, page);
            Assert.That(page.RowCount, Is.EqualTo(2 + 4 + 30), "the republished page shows the opened section's rows");
            Assert.That(page.Cursor, Is.EqualTo(4), "the cursor keeps its index");
            Assert.That(page.RowText(page.Cursor), Is.EqualTo("Top 3"), "the row that came in above the selected one");
            AssertInView(page, 4, "after a rebuild with rows opened above");
            Assert.That(page.ScrollForTest.scrollOffset.y, Is.EqualTo(0f).Within(0.5f), "nothing scrolled");

            _view.HandleOpenInput(Keys(down: true));
            Frames(panel, page, 1);
            Assert.That(page.Cursor, Is.EqualTo(5), "Down moves one row");
        }
    }
}
