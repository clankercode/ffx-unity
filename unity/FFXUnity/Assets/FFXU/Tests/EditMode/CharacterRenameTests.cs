#nullable enable
using System.Collections.Generic;
using System.Text;
using FFXU.Api;
using FFXU.Interop;
using FFXU.Runtime.UI;
using FFXU.Runtime.UI.FieldMenu;
using NUnit.Framework;
using UnityEngine.UIElements;

namespace FFXU.Tests.EditMode
{
    public sealed class CharacterRenameTests
    {
        private static CharRenameCatalog MakeCatalog(bool withAeons = true)
        {
            var chars = new List<string>();
            foreach (char c in "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789 !?'-.")
                chars.Add(c.ToString());
            var entries = new CharRenameEntry[18];
            for (int i = 0; i < 18; i++)
            {
                string def = CharacterRenameModel.CanonicalFallbackNames[i];
                bool inParty = i == 0 || i == 1 || i == 4; // Tidus, Yuna, Wakka
                bool hasJoined = inParty || i == 5 || (withAeons && (i == 8 || i == 9)); // + Lulu, Valefor, Ifrit
                entries[i] = new CharRenameEntry
                {
                    target = i,
                    current_name = def,
                    default_name = def,
                    is_default = true,
                    in_party = inParty,
                    has_joined = hasJoined,
                    is_aeon = i >= 8,
                };
            }
            return new CharRenameCatalog
            {
                seq = 1,
                save_valid = true,
                language = "us",
                max_chars = 8,
                max_bytes = 17,
                pages = new[] { new NameEntryPage { label = "ABC", chars = chars.ToArray() } },
                entries = entries,
            };
        }

        [Test]
        public void ModelFiltersJoinedVsAllAndGroupsPartyBeforeAeons()
        {
            var cat = MakeCatalog(withAeons: true);
            cat.entries[0].current_name = "Ace";
            cat.entries[0].is_default = false;
            cat.entries[8].current_name = "Skywing";
            cat.entries[8].is_default = false;

            var joined = CharacterRenameModel.Build(cat, showAll: false);
            Assert.That(joined.PartyCount, Is.EqualTo(4), "Tidus, Yuna, Wakka, Lulu");
            Assert.That(joined.AeonCount, Is.EqualTo(2), "Valefor, Ifrit");
            Assert.That(joined.Rows.Count, Is.EqualTo(6));
            Assert.That(joined.Rows[0].Target, Is.EqualTo(0));
            Assert.That(joined.Rows[0].CurrentName, Is.EqualTo("Ace"));
            Assert.That(joined.Rows[0].IsCustom, Is.True);
            Assert.That(joined.Rows[0].Subtitle, Is.EqualTo("Default: Tidus"));
            Assert.That(joined.Rows[4].Target, Is.EqualTo(8));
            Assert.That(joined.Rows[4].IsAeon, Is.True);
            Assert.That(joined.Rows[4].CurrentName, Is.EqualTo("Skywing"));
            Assert.That(joined.Rows[4].Subtitle, Is.EqualTo("Default: Valefor"));

            var all = CharacterRenameModel.Build(cat, showAll: true);
            Assert.That(all.PartyCount, Is.EqualTo(8), "0..=7 party + Seymour");
            Assert.That(all.AeonCount, Is.EqualTo(10), "8..=17 all 10 aeons");
            Assert.That(all.Rows.Count, Is.EqualTo(18));
            Assert.That(all.Rows[7].Target, Is.EqualTo(7));
            Assert.That(all.Rows[7].Badge, Is.EqualTo("Not joined"));
            Assert.That(all.Rows[17].Target, Is.EqualTo(17));
            Assert.That(all.Rows[17].DefaultName, Is.EqualTo("Mindy"));
            Assert.That(all.Rows[17].Badge, Is.EqualTo("Not unlocked"));
        }

        [Test]
        public void CharacterRenameViewNavigatesTogglesAllAndRaisesRenameRequested()
        {
            var view = new CharacterRenameView();
            var cat = MakeCatalog(withAeons: true);
            CharRenameEntry? requested = null;
            bool closed = false;
            view.RenameRequested += (_, e) => requested = e;
            view.Closed += () => closed = true;

            view.Open(cat, pad: false, playStation: false);
            Assert.That(view.IsOpen, Is.True);
            Assert.That(view.RowsForTest.Count, Is.EqualTo(6));
            Assert.That(view.CursorForTest, Is.EqualTo(0));

            // Move down to Yuna (target 1) and confirm.
            view.Navigate(up: false, down: true, confirm: true, toggleAll: false);
            Assert.That(requested, Is.Not.Null);
            Assert.That(requested!.target, Is.EqualTo(1));

            // Toggle Show all -> cursor stays on target 1 (Yuna), all 18 rows shown.
            view.Navigate(up: false, down: false, confirm: false, toggleAll: true);
            Assert.That(view.ShowAllForTest, Is.True);
            Assert.That(view.RowsForTest.Count, Is.EqualTo(18));
            Assert.That(view.RowsForTest[view.CursorForTest].Target, Is.EqualTo(1));

            // Select an aeon (Mindy, index 17) directly.
            view.SelectRowForTest(17);
            Assert.That(requested!.target, Is.EqualTo(17));

            // Update catalog with notice preserves selection.
            cat.entries[17].current_name = "Mini";
            cat.entries[17].is_default = false;
            view.UpdateCatalog(cat, "Renamed Mindy to Mini.");
            Assert.That(view.NoticeForTest, Is.EqualTo("Renamed Mindy to Mini."));
            Assert.That(view.RowsForTest[17].CurrentName, Is.EqualTo("Mini"));

            view.GoBack();
            Assert.That(view.IsOpen, Is.False);
            Assert.That(closed, Is.True);
        }

        [Test]
        public void NameEntryManualModeSupportsCancelAndSubmitCallbacks()
        {
            var root = new VisualElement();
            var view = new NameEntryView(root);
            var cat = MakeCatalog();
            var session = cat.ToSession(cat.entries[8]); // Valefor

            string? submitted = null;
            int closedCount = 0;
            view.OpenManual(null, session, (uint _, string text, out string err) =>
            {
                submitted = text;
                err = "";
                return true;
            }, () => closedCount++);

            Assert.That(view.Open, Is.True);
            Assert.That(view.ManualOpen, Is.True);
            Assert.That(view.HasActionForTest(NameEntryRules.OskAction.Cancel), Is.True);
            Assert.That(view.HasActionForTest(NameEntryRules.OskAction.Default), Is.True);
            Assert.That(view.CurrentText, Is.EqualTo("Valefor"));

            // Cancel closes without submitting and keeps ManualBlocking true for the closing frame.
            view.RunActionForTest(NameEntryRules.OskAction.Cancel);
            Assert.That(view.Open, Is.False);
            Assert.That(view.ManualOpen, Is.False);
            Assert.That(view.ManualBlocking, Is.True, "same-frame close must block underlying menu from double-consuming Esc/Enter");
            Assert.That(submitted, Is.Null);
            Assert.That(closedCount, Is.EqualTo(1));

            // Re-open, type new name, submit -> invokes sink and closes.
            view.OpenManual(null, session, (uint _, string text, out string err) =>
            {
                submitted = text;
                err = "";
                return true;
            }, () => closedCount++);
            view.SetTextForTest("Zephyr");
            Assert.That(view.SubmitForTest(), Is.True);
            Assert.That(submitted, Is.EqualTo("Zephyr"));
            Assert.That(view.Open, Is.False);
            Assert.That(closedCount, Is.EqualTo(2));
        }

        [Test]
        public void PauseViewRenameRowEnablesOnLiveSaveAndReturnsCursorOnClose()
        {
            var root = new VisualElement();
            var ui = new UnityEngine.GameObject("test-ui").AddComponent<Ui>();
            try
            {
                var pause = new PauseView(root, ui);
                bool pageOpened = false;
                bool modalOpen = false;
                pause.RenamePage = on => { pageOpened = on; return true; };
                pause.RenameModalOpen = () => modalOpen;

                var titleSnap = new Snapshot { World = new World { Map = PcMenuRouting.TitleMap, Story = 0 }, Save = new Save { Valid = true } };
                var preSaveSnap = new Snapshot { World = new World { Map = 70, Story = 0 }, Save = new Save { Valid = true } };
                var playSnap = new Snapshot { World = new World { Map = 70, Story = 10 }, Save = new Save { Valid = true } };

                pause.OpenForTest();
                // On title screen or pre-save opening (Story == 0): Rename row is disabled and does not open.
                pause.TickOpen(titleSnap, false);
                pause.SelectHome(PauseView.HomeRow.Rename);
                Assert.That(pageOpened, Is.False);
                Assert.That(pause.Screen, Is.EqualTo("Home"));

                pause.TickOpen(preSaveSnap, false);
                pause.SelectHome(PauseView.HomeRow.Rename);
                Assert.That(pageOpened, Is.False);
                Assert.That(pause.Screen, Is.EqualTo("Home"));

                // On live save (Story != 0): Rename row enables and opens Page.Rename.
                pause.TickOpen(playSnap, false);
                pause.SelectHome(PauseView.HomeRow.Rename);
                Assert.That(pageOpened, Is.True);
                Assert.That(pause.Screen, Is.EqualTo("Rename"));

                // Closing returns to Home with cursor back on HomeRow.Rename.
                pause.CloseRename();
                Assert.That(pageOpened, Is.False);
                Assert.That(pause.Screen, Is.EqualTo("Home"));
                Assert.That(pause.Cursor, Is.EqualTo((int)PauseView.HomeRow.Rename));
                pause.Dispose();
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(ui.gameObject);
            }
        }

        [Test]
        public void StatusPageShowsRenameButtonOnMainViewAndDetectsSameLengthRenameInChangeKey()
        {
            var root = new VisualElement();
            var page = new StatusPage(root, null);
            byte? renamedChr = null;
            page.RenameRequested = chr => renamedChr = chr;

            var state = new StatusPageState
            {
                Update = 10,
                Flags = StatusPageState.FlagOpen | StatusPageState.FlagInputReady,
                ChrId = 0,
                SubPage = -1,
                MainMask = 0x42,
                Hp = 500, MaxHp = 500, BaseMaxHp = 500,
                Mp = 20, MaxMp = 20, BaseMaxMp = 20,
            };
            var snap = new Snapshot { Save = new Save { Valid = true } };
            snap.Save.Members.Add(new PartyMember { Index = 0, Name = Encoding.UTF8.GetBytes("Tidus") });

            var fakeText = new FakeStatusText();
            page.RenderStagedForTest(state, snap, fakeText, classic: false);
            Assert.That(page.RenameButton.style.display.value, Is.Not.EqualTo(DisplayStyle.None));
            Assert.That(page.ClickRenameForTest(), Is.True);
            Assert.That(renamedChr, Is.EqualTo((byte)0));

            // Same-length rename ("Tidus" -> "Cloud") must change StatusPageModel.ChangeKey.
            ulong before = StatusPageModel.ChangeKey(state, snap, classic: false, compact: false);
            snap.Save.Members[0].Name = Encoding.UTF8.GetBytes("Cloud");
            ulong after = StatusPageModel.ChangeKey(state, snap, classic: false, compact: false);
            Assert.That(after, Is.Not.EqualTo(before), "same-length rename must invalidate StatusPage ChangeKey");

            // Sub-page hides the Rename button.
            state.Flags |= StatusPageState.FlagInSubPage;
            state.SubPage = 0;
            page.RenderStagedForTest(state, snap, fakeText, classic: false);
            Assert.That(page.RenameButton.style.display.value, Is.EqualTo(DisplayStyle.None));
            Assert.That(page.ClickRenameForTest(), Is.False);
        }

        [Test]
        public void UiOrderPlaceAfterKeepsManualNameEntryAboveRenameAndBelowHigherFrontLayers()
        {
            var root = new VisualElement();
            var nameEntry = new VisualElement { name = "name-entry-layer" };
            var pause = UiOrder.MarkFront(new VisualElement { name = "pause-layer" });
            var rename = UiOrder.MarkFront(new VisualElement { name = "char-rename-layer" });
            var report = UiOrder.MarkFront(new VisualElement { name = "pc-report-layer" });
            root.Add(nameEntry);
            root.Add(pause);
            root.Add(rename);
            root.Add(report);

            Assert.That(UiOrder.PlaceAfter(nameEntry, rename), Is.True);
            Assert.That(root.IndexOf(pause), Is.EqualTo(0));
            Assert.That(root.IndexOf(rename), Is.EqualTo(1));
            Assert.That(root.IndexOf(nameEntry), Is.EqualTo(2));
            Assert.That(root.IndexOf(report), Is.EqualTo(3), "higher front layers stay above manual NameEntry");
            Assert.That(UiOrder.PlaceAfter(nameEntry, rename), Is.False, "already ordered is a no-op");

            Assert.That(UiOrder.PlaceUnderFront(nameEntry), Is.True);
            Assert.That(root.IndexOf(nameEntry), Is.LessThan(root.IndexOf(pause)), "closed manual modal returns behind Pause");
        }

        private sealed class FakeStatusText : IStatusOverdriveText
        {
            public string Raw(byte[] bytes) => bytes != null && bytes.Length > 0 ? Encoding.UTF8.GetString(bytes) : "";
            public string KernelName(int id) => "";
            public string KernelHelp(int id) => "";
            public string Member(Snapshot? s, int index) =>
                s != null && index >= 0 && index < s.Save.Members.Count
                    ? Encoding.UTF8.GetString(s.Save.Members[index].Name)
                    : $"#{index}";
            public string GearName(uint gearNameRec) => "";
        }

        [Test]
        public void TheRenamePageWearsTheShellAndItsBadgesTakeClicks()
        {
            var view = new CharacterRenameView();
            bool closed = false;
            int all = 0;
            view.Closed += () => closed = true;
            view.Open(MakeCatalog(withAeons: false), pad: false, playStation: false);

            Assert.That(view.HeaderForTest.Text, Is.EqualTo("FFX Unity › Rename characters"));
            Assert.That(view.HeaderForTest.LinkCount, Is.EqualTo(1));
            Assert.That(view.HelpTextForTest, Does.StartWith("[Esc] Back"), view.HelpTextForTest);
            Assert.That(view.HelpTextForTest, Does.Contain("[Enter] Rename"));
            Assert.That(view.HelpTextForTest, Does.Not.Contain("Esc]  "), "no doubled spaces in the badges");

            view.SetPad(true, playStation: false);
            Assert.That(view.HelpTextForTest, Does.StartWith("[B] Back"), view.HelpTextForTest);
            view.SetPad(true, playStation: true);
            Assert.That(view.HelpTextForTest, Does.StartWith("[○] Back"), view.HelpTextForTest);

            // × closes the whole menu where the owner wired it, and leaves the page itself otherwise.
            view.CloseAll = () => all++;
            view.HeaderForTest.Close();
            Assert.That(all, Is.EqualTo(1));
            view.CloseAll = null;

            Assert.That(view.KeysForTest.ClickForTest(0), Is.True, "the Back badge takes a click");
            Assert.That(closed, Is.True);
            Assert.That(view.IsOpen, Is.False);
        }
    }
}
