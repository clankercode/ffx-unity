#nullable enable
using System.Text;
using FFXU.Api;
using FFXU.Runtime.UI.FieldMenu;
using NUnit.Framework;
using UnityEngine.UIElements;

namespace FFXU.Tests
{
    /// <summary>
    /// Lane B152 (abilities-page): the FXAB decoder, the page's rows and greying, the description lookup, and the
    /// taps a click on a row, tab, target or member sends.
    /// </summary>
    public sealed class AbilitiesPageTests
    {
        private sealed class FakeText : IAbilitiesText
        {
            public string Kernel(int id, string fallback) => id switch
            {
                AbilitiesModel.NameWhite => "White Magic",
                AbilitiesModel.NameBlack => "Black Magic",
                AbilitiesModel.NameSkill => "Skill",
                AbilitiesModel.NameSpecial => "Special",
                _ => $"k{id:x4}",
            };
            public string KernelHelp(int id) => id switch
            {
                Cure => "Restores HP.",
                Cheer => "Raises party Strength and Defense.",
                _ => "",
            };
            public string Raw(byte[] bytes, int length) => length <= 0 ? "" : Encoding.UTF8.GetString(bytes, 0, length);
            public string Member(int chr) => chr switch { 0 => "Tidus", 1 => "Yuna", 2 => "Auron", 8 => "Valefor", _ => $"#{chr}" };
        }

        private const ushort Cure = 0x3021, Esuna = 0x3025, Fire = 0x3011, Cheer = 0x302b, Steal = 0x3036;

        private static AbilitiesRow Row(ushort id, byte category, byte mp, bool usable, bool field) => new()
        {
            Id = id, Category = category, Mp = mp, Flags = usable ? AbilitiesRow.FlagUsable : (byte)0,
            CommandFlags = field ? AbilitiesRow.CommandParty : (byte)0,
        };

        /// <summary>Yuna's list: Cure (usable), Esuna (no one needs it), Fire (battle only), Cheer, Steal.</summary>
        private static AbilitiesState Yuna()
        {
            var s = new AbilitiesState
            {
                Update = 100, Flags = AbilitiesState.FlagOpen | AbilitiesState.FlagListReady, Chr = 1, Members = 3,
                Mp = 20, MaxMp = 40, CtrlState = AbilitiesState.CtrlList, CursorRow = 0, Column = 0, VisibleLines = 6,
                TopLine = 0, Lines = 3, PlayerPos = 1,
            };
            s.Players[0] = 0; s.Players[1] = 1; s.Players[2] = 2;
            s.Rows[0] = Row(Cure, AbilitiesState.CategoryWhite, 4, true, true);
            s.Rows[1] = Row(Esuna, AbilitiesState.CategoryWhite, 5, false, true);
            s.Rows[2] = Row(Fire, AbilitiesState.CategoryBlack, 4, false, false);
            s.Rows[3] = Row(Cheer, AbilitiesState.CategorySpecial, 2, false, false);
            s.Rows[4] = Row(Steal, AbilitiesState.CategorySkill, 0, false, false);
            s.RowCount = 5;
            return s;
        }

        private static Snapshot Snap()
        {
            var s = new Snapshot();
            s.Save.Valid = true;
            for (int i = 0; i < 9; i++)
                s.Save.Members.Add(new PartyMember { Index = (byte)i, Hp = 300, MaxHp = 300, Mp = 20, MaxMp = 40 });
            s.Save.Members[0].Hp = 120; // Tidus hurt
            return s;
        }

        // ---- decoder ----

        [Test]
        public void TheWireRecordRoundTrips()
        {
            var s = Yuna();
            s.Flags |= AbilitiesState.FlagTargetOpen | AbilitiesState.FlagSingleTarget | AbilitiesState.FlagAeons;
            s.TargetCursor = 2; s.TargetMask = 0b101; s.TargetKind = 1; s.Command = Cure; s.TargetCount = 3;
            s.Summons[0] = 8; s.Summons[15] = 0x16;
            s.Help[0] = (byte)'H'; s.HelpLength = 1;
            var b = new byte[AbilitiesState.WireBytes];
            s.Encode(b);
            Assert.That(AbilitiesState.WireBytes, Is.EqualTo(1232));
            Assert.That(Encoding.ASCII.GetString(b, 0, 4), Is.EqualTo("FXAB"));
            Assert.That(b[80], Is.EqualTo((byte)'H'), "help starts at 80");
            Assert.That(b[208], Is.EqualTo((byte)(Cure & 0xff)), "rows start at 208");
            var d = new AbilitiesState();
            Assert.That(d.Parse(b, b.Length), Is.True);
            Assert.That(d.RowCount, Is.EqualTo(5));
            Assert.That(d.Rows[1].Id, Is.EqualTo(Esuna));
            Assert.That(d.Rows[1].Usable, Is.False);
            Assert.That(d.Rows[0].FieldUse, Is.True);
            Assert.That(d.TargetCursor, Is.EqualTo(2));
            Assert.That(d.TargetSingle && d.TargetAeons, Is.True);
            Assert.That(d.Summons[15], Is.EqualTo(0x16));
            Assert.That(d.Mp, Is.EqualTo(20));
            Assert.That(d.MaxMp, Is.EqualTo(40));
            Assert.That(d.PlayerPos, Is.EqualTo(1));
        }

        [Test]
        public void ForeignOrShortRecordsAreRefused()
        {
            var b = new byte[AbilitiesState.WireBytes];
            Yuna().Encode(b);
            var d = new AbilitiesState();
            Assert.That(d.Parse(b, 100), Is.False);
            b[3] = (byte)'X';
            Assert.That(d.Parse(b, b.Length), Is.False);
            Assert.That(d.Open, Is.False);
        }

        // ---- rows, greying, tabs, description ----

        [Test]
        public void RowsShowMpAndTheGamesGreying()
        {
            var m = new AbilitiesModel();
            m.Build(Yuna(), Snap(), new FakeText());
            Assert.That(m.Visible, Is.True);
            Assert.That(m.Cells.Count, Is.EqualTo(5));
            Assert.That(m.Cells[0].Name, Is.EqualTo("k3021"));
            Assert.That(m.Cells[0].MpText, Is.EqualTo("4"));
            Assert.That(m.Cells[0].Greyed, Is.False);
            Assert.That(m.Cells[0].Selected, Is.True);
            Assert.That(m.Cells[1].Greyed, Is.True, "Esuna: no one needs it");
            Assert.That(m.Cells[2].Greyed, Is.True, "Fire: battle only");
            Assert.That(m.Cells[4].MpText, Is.EqualTo(""), "no cost, no number");
            Assert.That(m.MemberName, Is.EqualTo("Yuna"));
            Assert.That(m.MemberMp, Is.EqualTo("MP 20/40"));
            Assert.That(m.CanSwitchMember, Is.True);
            Assert.That(m.MemberPosition, Is.EqualTo("2/3"));
        }

        [Test]
        public void TabsGroupTheListInTheGamesOrder()
        {
            var m = new AbilitiesModel();
            m.Build(Yuna(), Snap(), new FakeText());
            Assert.That(m.Tabs.Count, Is.EqualTo(4));
            Assert.That(m.Tabs[0].Label, Is.EqualTo("White Magic"));
            Assert.That(m.Tabs[0].Count, Is.EqualTo(2));
            Assert.That(m.Tabs[0].Active, Is.True);
            Assert.That(m.Tabs[1].Label, Is.EqualTo("Black Magic"));
            Assert.That(m.Tabs[1].First, Is.EqualTo(2));
            Assert.That(AbilitiesModel.FirstOfTab(Yuna(), AbilitiesState.CategorySkill), Is.EqualTo(4));
            Assert.That(AbilitiesModel.TabOf(4), Is.EqualTo(0), "overdrive-like commands fall under Other");
        }

        [Test]
        public void TheDescriptionIsTheGamesHelpForTheCursorRow()
        {
            var m = new AbilitiesModel();
            m.Build(Yuna(), Snap(), new FakeText());
            Assert.That(m.DetailName, Is.EqualTo("k3021"));
            Assert.That(m.Description, Is.EqualTo("Restores HP."));
            Assert.That(m.DetailMeta, Is.EqualTo("White Magic · MP 4"));
            Assert.That(m.DetailUse, Is.EqualTo("Can be used now"));

            // a row without a kernel help line falls back to the game's help window
            var s = Yuna();
            s.CursorRow = 1; s.Column = 0; // Fire
            var help = Encoding.UTF8.GetBytes("Fire damage to one enemy.");
            System.Array.Copy(help, s.Help, help.Length);
            s.HelpLength = (byte)help.Length;
            m.Build(s, Snap(), new FakeText());
            Assert.That(m.DetailName, Is.EqualTo("k3011"));
            Assert.That(m.Description, Is.EqualTo("Fire damage to one enemy."));
            Assert.That(m.DetailUse, Is.EqualTo("Battle only"));
        }

        [Test]
        public void NotEnoughMpIsSaid()
        {
            var s = Yuna();
            s.Mp = 3;
            s.Rows[0].Flags = 0; // the game greys it
            var m = new AbilitiesModel();
            m.Build(s, Snap(), new FakeText());
            Assert.That(m.Cells[0].Greyed, Is.True);
            Assert.That(m.DetailNotEnoughMp, Is.True);
            Assert.That(m.DetailUse, Is.EqualTo("Not enough MP"));
        }

        [Test]
        public void AMemberWithNoAbilitiesSaysSo()
        {
            var s = Yuna();
            s.RowCount = 0; s.CursorRow = -1; s.Chr = 0; s.PlayerPos = 0;
            var m = new AbilitiesModel();
            m.Build(s, Snap(), new FakeText());
            Assert.That(m.Cells, Is.Empty);
            Assert.That(m.Tabs, Is.Empty);
            Assert.That(m.EmptyMessage, Is.EqualTo("Tidus has no abilities yet."));
            Assert.That(m.Description, Is.EqualTo(""));
        }

        [Test]
        public void ALongListScrollsWithTheCursor()
        {
            var s = Yuna();
            for (int i = 0; i < 60; i++) s.Rows[i] = Row((ushort)(0x3000 + i), AbilitiesState.CategorySkill, 3, true, false);
            s.RowCount = 60; s.VisibleLines = 6; s.TopLine = 0; s.CursorRow = 20; s.Column = 1;
            var m = new AbilitiesModel();
            m.Build(s, Snap(), new FakeText());
            Assert.That(m.TotalLines, Is.EqualTo(30));
            Assert.That(m.ShowScrollBar, Is.True);
            Assert.That(m.FirstLine, Is.EqualTo(15), "the cursor's line stays in view while the game's top lags");
            Assert.That(m.Cells.Count, Is.EqualTo(12));
            Assert.That(m.Cells[0].Index, Is.EqualTo(30));
            Assert.That(m.Cells.Exists(c => c.Selected && c.Index == 41), Is.True);
        }

        [Test]
        public void AShortWindowDrawsFewerLinesAroundTheCursor()
        {
            // 4:3 with B150's strip on top: the game shows 9 lines, the page has room for 4
            var s = Yuna();
            for (int i = 0; i < 18; i++) s.Rows[i] = Row((ushort)(0x3000 + i), AbilitiesState.CategorySkill, 3, true, false);
            s.RowCount = 18; s.VisibleLines = 9; s.TopLine = 0; s.CursorRow = 6; s.Column = 0;
            var m = new AbilitiesModel { FitLines = 4 };
            m.Build(s, Snap(), new FakeText());
            Assert.That(m.VisibleLines, Is.EqualTo(4));
            Assert.That(m.Cells.Count, Is.EqualTo(8));
            Assert.That(m.FirstLine, Is.EqualTo(3), "the cursor's line is the last one drawn");
            Assert.That(m.Cells.Exists(c => c.Selected && c.Index == 12), Is.True);
            Assert.That(m.ShowScrollBar, Is.True);
        }

        [Test]
        public void TargetsShowTheGamesMaskOnHurtAndFullMembers()
        {
            var s = Yuna();
            s.Flags = AbilitiesState.FlagOpen | AbilitiesState.FlagTargetOpen | AbilitiesState.FlagTargetReady
                | AbilitiesState.FlagSingleTarget;
            s.CtrlState = 0xb; s.Command = Cure; s.TargetCount = 3; s.TargetCursor = 0; s.TargetMask = 0b001;
            var m = new AbilitiesModel();
            m.Build(s, Snap(), new FakeText());
            Assert.That(m.TargetOpen, Is.True);
            Assert.That(m.Targets.Count, Is.EqualTo(3));
            Assert.That(m.Targets[0].Name, Is.EqualTo("Tidus"));
            Assert.That(m.Targets[0].Valid, Is.True, "hurt: the game allows it");
            Assert.That(m.Targets[0].Hp, Is.EqualTo(120u));
            Assert.That(m.Targets[1].Valid, Is.False, "full HP: refused");
            Assert.That(m.DetailName, Is.EqualTo("k3021"), "the description stays on the spell being cast");
            Assert.That(m.Prompt, Is.EqualTo("Select a target"));
        }

        // ---- taps ----

        private static int Drive(AbilitiesDriver d, AbilitiesState s, ref double now)
        {
            s.Update += AbilitiesDriver.SettleUpdates;
            now += 0.2;
            return d.NextScan(s, menuOpen: true, blocked: false, playerActed: false, now);
        }

        private static int Drive(AbilitiesDriver d, AbilitiesState s, ref double now, out bool quiet)
        {
            s.Update += AbilitiesDriver.SettleUpdates;
            now += 0.2;
            return d.NextScan(s, menuOpen: true, blocked: false, playerActed: false, now, out quiet);
        }

        [Test]
        public void AClickedRowWalk_OneCursorSoundPerWalk()
        {
            // Lane B476: one click is one move of the player's, however many taps the walk needs.
            var s = Yuna();
            s.Rows[3] = Row(Cheer, AbilitiesState.CategoryWhite, 2, true, true);
            var d = new AbilitiesDriver();
            var rule = new CursorSoundWalkRule();
            double now = 1;
            rule.Begin();
            Assert.That(d.ClickCell(3, s, now), Is.True);
            Assert.That(rule.Tap(Drive(d, s, ref now, out bool q1), q1), Is.EqualTo(AbilitiesDriver.ScanRight));
            s.Column = 1;
            Assert.That(rule.Tap(Drive(d, s, ref now, out bool q2), q2), Is.EqualTo(AbilitiesDriver.ScanDown));
            s.CursorRow = 1;
            Assert.That(rule.Tap(Drive(d, s, ref now, out bool q3), q3), Is.EqualTo(AbilitiesDriver.ScanConfirm));
            Assert.That(d.Busy, Is.False);
            rule.AssertOneCursorSoundPerWalk("AbilitiesPageTests.AClickedRowWalk_OneCursorSoundPerWalk");
        }

        [Test]
        public void AClickedUsableRowWalksThereThenConfirms()
        {
            var s = Yuna();
            s.Rows[3] = Row(Cheer, AbilitiesState.CategoryWhite, 2, true, true);
            var d = new AbilitiesDriver();
            double now = 1;
            Assert.That(d.ClickCell(3, s, now), Is.True);
            Assert.That(Drive(d, s, ref now), Is.EqualTo(AbilitiesDriver.ScanRight));
            s.Column = 1;
            Assert.That(Drive(d, s, ref now), Is.EqualTo(AbilitiesDriver.ScanDown));
            s.CursorRow = 1;
            Assert.That(Drive(d, s, ref now), Is.EqualTo(AbilitiesDriver.ScanConfirm));
            Assert.That(d.Busy, Is.False);
        }

        [Test]
        public void AClickedGreyedRowOnlyMovesTheCursor()
        {
            var s = Yuna();
            var d = new AbilitiesDriver();
            double now = 1;
            Assert.That(d.ClickCell(1, s, now), Is.True);
            Assert.That(Drive(d, s, ref now), Is.EqualTo(AbilitiesDriver.ScanRight));
            s.Column = 1;
            Assert.That(Drive(d, s, ref now), Is.EqualTo(0), "Esuna is greyed: no Confirm");
            Assert.That(d.Busy, Is.False);
        }

        [Test]
        public void ATabClickWalksToItsFirstRowWithoutConfirming()
        {
            var s = Yuna();
            var d = new AbilitiesDriver();
            double now = 1;
            Assert.That(d.ClickTab(AbilitiesState.CategorySkill, s, now), Is.True);
            Assert.That(Drive(d, s, ref now), Is.EqualTo(AbilitiesDriver.ScanDown));
            s.CursorRow = 1;
            Assert.That(Drive(d, s, ref now), Is.EqualTo(AbilitiesDriver.ScanDown));
            s.CursorRow = 2;
            Assert.That(Drive(d, s, ref now), Is.EqualTo(0));
            Assert.That(d.ClickTab(99, s, now), Is.False, "no such tab");
        }

        [Test]
        public void ATargetClickConfirmsOnlyWhereTheGameAllows()
        {
            var s = Yuna();
            s.Flags = AbilitiesState.FlagOpen | AbilitiesState.FlagTargetOpen | AbilitiesState.FlagTargetReady
                | AbilitiesState.FlagSingleTarget;
            s.CtrlState = 0xb; s.TargetCount = 3; s.TargetCursor = 0; s.TargetMask = 0b100;
            var d = new AbilitiesDriver();
            double now = 1;
            Assert.That(d.ClickTarget(1, s, now), Is.True);
            Assert.That(Drive(d, s, ref now), Is.EqualTo(AbilitiesDriver.ScanDown));
            s.TargetCursor = 1;
            Assert.That(Drive(d, s, ref now), Is.EqualTo(0), "full HP: never confirmed");

            Assert.That(d.ClickTarget(2, s, now), Is.True);
            Assert.That(Drive(d, s, ref now), Is.EqualTo(AbilitiesDriver.ScanDown));
            s.TargetCursor = 2;
            Assert.That(Drive(d, s, ref now), Is.EqualTo(AbilitiesDriver.ScanConfirm));

            // the target window wraps: from 0 to 2 of 3 is one Up
            Assert.That(AbilitiesDriver.StepWrap(0, 2, 3, AbilitiesDriver.ScanDown, AbilitiesDriver.ScanUp),
                Is.EqualTo(AbilitiesDriver.ScanUp));
        }

        [Test]
        public void AMemberClickTapsL1OrR1()
        {
            var s = Yuna();
            var d = new AbilitiesDriver();
            double now = 1;
            Assert.That(d.ClickMember(2, s, now), Is.True);
            Assert.That(Drive(d, s, ref now), Is.EqualTo(AbilitiesDriver.ScanR1));
            s.PlayerPos = 2; s.Chr = 2;
            Assert.That(Drive(d, s, ref now), Is.EqualTo(0));
            Assert.That(d.ClickMember(0, s, now), Is.True);
            Assert.That(Drive(d, s, ref now), Is.EqualTo(AbilitiesDriver.ScanR1), "wraps: 2 → 0 is one R1");
        }

        [Test]
        public void ADoubleConfirmIsHeldUntilTheGameMoves()
        {
            var s = Yuna();
            var d = new AbilitiesDriver();
            double now = 1;
            d.ClickCell(0, s, now);
            Assert.That(Drive(d, s, ref now), Is.EqualTo(AbilitiesDriver.ScanConfirm));
            Assert.That(d.ClickCell(0, s, now), Is.False, "post-commit hold refuses a second click");
            Assert.That(Drive(d, s, ref now), Is.EqualTo(0), "the game hasn't moved: no second Confirm yet");
        }

        [Test]
        public void DoubleClickOrInFlightClickOnTargetNeverCastsTwice()
        {
            var s = Yuna();
            s.Flags = AbilitiesState.FlagOpen | AbilitiesState.FlagTargetOpen | AbilitiesState.FlagTargetReady
                | AbilitiesState.FlagSingleTarget;
            s.CtrlState = 0xb; s.Command = Cure; s.TargetCount = 3; s.TargetCursor = 0; s.TargetMask = 0b001;
            var d = new AbilitiesDriver();
            double now = 1;
            Assert.That(d.ClickTarget(0, s, now), Is.True);
            Assert.That(Drive(d, s, ref now), Is.EqualTo(AbilitiesDriver.ScanConfirm));
            // rapid second click before the game leaves 0xb must be refused
            Assert.That(d.ClickTarget(0, s, now + 0.05), Is.False);
            // cast runs (0xb -> 0xc -> 0xb) while TargetOpen stays true
            s.CtrlState = 0xc; s.Flags &= unchecked((ushort)~AbilitiesState.FlagTargetReady);
            Assert.That(d.ClickTarget(0, s, now + 0.1), Is.False, "cast in flight refuses clicks");
            Assert.That(Drive(d, s, ref now), Is.EqualTo(0));
            s.CtrlState = 0xb; s.Flags |= AbilitiesState.FlagTargetReady;
            Assert.That(Drive(d, s, ref now), Is.EqualTo(0), "returning to 0xb must not fire a second cast");
        }

        [Test]
        public void ScrollingOrStaleRowsAndTargetsNeverConfirm()
        {
            // clicking while the list is scrolling (!ListReady) is refused
            var s = Yuna();
            s.Flags = AbilitiesState.FlagOpen;
            var d = new AbilitiesDriver();
            Assert.That(d.ClickCell(0, s, 1), Is.False);
            Assert.That(d.Tap(AbilitiesDriver.ScanDown, s, 1), Is.False);

            // walking to row 0, then the list changes row 0 to a different command: aborts instead of confirming
            s = Yuna();
            s.CursorRow = 1; s.Column = 0;
            double now = 1;
            Assert.That(d.ClickCell(0, s, now), Is.True);
            Assert.That(Drive(d, s, ref now), Is.EqualTo(AbilitiesDriver.ScanUp));
            s.CursorRow = 0;
            s.Rows[0] = Row(Esuna, AbilitiesState.CategoryWhite, 5, true, true);
            Assert.That(Drive(d, s, ref now), Is.EqualTo(0), "command id changed at target row: abort");
            Assert.That(d.Busy, Is.False);

            // Cancel requested in the target window must not spill into the list once the target window closes
            s = Yuna();
            s.Flags = AbilitiesState.FlagOpen | AbilitiesState.FlagTargetOpen | AbilitiesState.FlagTargetReady;
            s.CtrlState = 0xb;
            Assert.That(d.RequestCancel(s, now), Is.True);
            s.Flags = AbilitiesState.FlagOpen | AbilitiesState.FlagListReady;
            s.CtrlState = AbilitiesState.CtrlList;
            Assert.That(Drive(d, s, ref now), Is.EqualTo(0), "target window already closed: do not cancel the list");
            Assert.That(d.Busy, Is.False);
        }

        [Test]
        public void ThePlayerActingStopsTheWalk()
        {
            var s = Yuna();
            var d = new AbilitiesDriver();
            d.ClickCell(4, s, 1);
            s.Update += 10;
            Assert.That(d.NextScan(s, true, false, playerActed: true, 1.5), Is.EqualTo(0));
            Assert.That(d.Busy, Is.False);
        }

        // ---- the page draws in both looks ----

        [Test]
        public void ThePageDrawsAStagedStateInBothLooks()
        {
            var root = new VisualElement();
            var page = new AbilitiesPage(root, null);
            page.RenderStagedForTest(Yuna(), Snap(), new FakeText(), classic: false);
            Assert.That(page.Open, Is.True);
            Assert.That(page.ClassicClassActive, Is.False);
            Assert.That(page.CellIndex(0), Is.EqualTo(0));
            Assert.That(page.CellElement(1).ClassListContains("abilities-cell-greyed"), Is.True);
            Assert.That(page.CellElement(0).ClassListContains("abilities-cell-selected"), Is.True);
            Assert.That(page.TabButton(0).text, Does.StartWith("White Magic"));
            page.RenderStagedForTest(Yuna(), Snap(), new FakeText(), classic: true);
            Assert.That(page.ClassicClassActive, Is.True);
            var shut = new AbilitiesState();
            page.RenderStagedForTest(shut, Snap(), new FakeText(), classic: false);
            Assert.That(page.Open, Is.False);
        }

        /// <summary>Lane B182 (owner 2026-12-09): a member with no abilities keeps the page's size: the message lies
        /// over the list's own area and the tab row keeps its height (hidden, not removed).</summary>
        [Test]
        public void AnEmptyListKeepsThePageSize()
        {
            var root = new VisualElement();
            var page = new AbilitiesPage(root, null);
            var empty = Yuna();
            empty.RowCount = 0;
            page.RenderStagedForTest(empty, Snap(), new FakeText(), classic: false);
            var label = root.Q<Label>(className: "abilities-empty");
            Assert.That(label, Is.Not.Null);
            Assert.That(label.style.display.value, Is.Not.EqualTo(DisplayStyle.None), "the message shows");
            Assert.That(label.parent.ClassListContains("abilities-list-content"),
                Is.True, "the message sits in the list's area, not above it");
            var tabs = root.Q(className: "abilities-tabs");
            Assert.That(tabs.style.display.value, Is.Not.EqualTo(DisplayStyle.None), "the tab row keeps its height");
            Assert.That(tabs.style.visibility.value, Is.EqualTo(Visibility.Hidden));
            Assert.That(page.TabButton(0).style.display.value, Is.Not.EqualTo(DisplayStyle.None));
            page.RenderStagedForTest(Yuna(), Snap(), new FakeText(), classic: false);
            Assert.That(tabs.style.visibility.value, Is.EqualTo(Visibility.Visible));
            Assert.That(label.style.display.value, Is.EqualTo(DisplayStyle.None));
        }

        [Test]
        public void ThePageHostsTheMemberStripAtopItsPanel()
        {
            // lane B150's picker attaches its member strip to IFieldMenuPage.StripHost while the game shows the page
            var root = new VisualElement();
            var page = new AbilitiesPage(root, null);
            Assert.That(page.StripHost, Is.Not.Null);
            Assert.That(page.StripHost!.parent, Is.Not.Null);
            Assert.That(page.StripHost.parent.IndexOf(page.StripHost), Is.EqualTo(0), "strip host first in the panel");
            Assert.That(page.StripHost.childCount, Is.EqualTo(0), "empty until the picker attaches");
        }

        [Test]
        public void ChangeKeyReflectsLanguageAndButtonGlyphChanges()
        {
            var s = Yuna();
            var snap = Snap();
            ulong us = AbilitiesModel.ChangeKey(s, snap, false, "us", 1);
            ulong jp = AbilitiesModel.ChangeKey(s, snap, false, "jp", 1);
            ulong g2 = AbilitiesModel.ChangeKey(s, snap, false, "us", 2);
            Assert.That(jp, Is.Not.EqualTo(us));
            Assert.That(g2, Is.Not.EqualTo(us));
        }

        [Test]
        public void WithoutThePickerThePageDrawsItsOwnTargetList()
        {
            // no picker (EditMode, or aeon targets the picker draws no cards for): the page's own list shows
            var root = new VisualElement();
            var page = new AbilitiesPage(root, null);
            var s = Yuna();
            s.Flags |= AbilitiesState.FlagTargetOpen | AbilitiesState.FlagTargetReady | AbilitiesState.FlagSingleTarget;
            s.TargetCount = 3; s.TargetCursor = 0; s.TargetMask = 0b010;
            page.RenderStagedForTest(s, Snap(), new FakeText(), classic: false);
            Assert.That(page.PickerCards, Is.False);
            Assert.That(page.OwnTargetsShown, Is.True);
        }

        [Test]
        public void HoverShowsAbilityDetailAndLeavingReturnsToSelected()
        {
            var root = new VisualElement();
            var page = new AbilitiesPage(root, null);
            var s = Yuna(); // row 0 = Cure (selected), row 3 = Cheer
            page.RenderStagedForTest(s, Snap(), new FakeText(), classic: false);

            Assert.That(page.DetailNameLabelForTest.text, Is.EqualTo("k3021"));
            Assert.That(page.DescriptionLabelForTest.text, Is.EqualTo("Restores HP."));

            page.SetHoverAbilityForTest(3);
            Assert.That(page.DetailNameLabelForTest.text, Is.EqualTo("k302b"));
            Assert.That(page.DescriptionLabelForTest.text, Is.EqualTo("Raises party Strength and Defense."));
            Assert.That(page.Driver.Busy, Is.False);

            page.ClearHoverAbilityForTest();
            Assert.That(page.DetailNameLabelForTest.text, Is.EqualTo("k3021"));
            Assert.That(page.DescriptionLabelForTest.text, Is.EqualTo("Restores HP."));
        }

        [Test]
        public void HoverClearsOnClickAndCloseRestoringSelectedDetail()
        {
            var root = new VisualElement();
            var page = new AbilitiesPage(root, null);
            var s = Yuna(); // row 0 = Cure (selected), row 3 = Cheer
            page.RenderStagedForTest(s, Snap(), new FakeText(), classic: false);

            page.SetHoverAbilityForTest(3);
            Assert.That(page.DescriptionLabelForTest.text, Is.EqualTo("Raises party Strength and Defense."));

            page.ClickCellForTest(0);
            Assert.That(page.HoveredIndexForTest, Is.EqualTo(-1), "clicking an ability cell must clear hover");
            Assert.That(page.DescriptionLabelForTest.text, Is.EqualTo("Restores HP."));

            page.SetHoverAbilityForTest(3);
            page.ClickTabForTest(0);
            Assert.That(page.HoveredIndexForTest, Is.EqualTo(-1), "clicking an ability tab must clear hover");
            Assert.That(page.DescriptionLabelForTest.text, Is.EqualTo("Restores HP."));

            page.SetHoverAbilityForTest(3);
            page.Show(false);
            Assert.That(page.HoveredIndexForTest, Is.EqualTo(-1), "closing Abilities page must clear hover");
        }
    }
}
