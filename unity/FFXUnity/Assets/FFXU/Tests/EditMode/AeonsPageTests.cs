#nullable enable
using System.Text;
using FFXU.Api;
using FFXU.Runtime;
using FFXU.Runtime.SelfTests;
using FFXU.Runtime.UI.FieldMenu;
using NUnit.Framework;
using UnityEngine.UIElements;

namespace FFXU.Tests
{
    /// <summary>
    /// Lane B211 (aeon-pages): the styled Aeons and Customize pages draw a fixed record (rows, greyed stats, cost, the
    /// fallback tile, the compare pane, the yes/no), and the driver's taps walk the game's cursor to a clicked row, tab,
    /// aeon or answer, as the game's own input.
    /// </summary>
    public sealed class AeonsPageTests
    {
        internal sealed class Text : IExtraMenusText
        {
            public string Kernel(int id) => $"k{id:x4}";
            public string GearName(long record) => $"gear{record & 0xffff:x}";
            public string Member(int index) => index switch { 8 => "Valefor", 9 => "Ifrit", 1 => "Yuna", _ => $"#{index}" };
            public string Raw(byte[] bytes) => Encoding.UTF8.GetString(bytes);
        }

        private static Snapshot Snap(uint mask)
        {
            var s = new Snapshot();
            s.Save.Valid = true;
            for (int i = 0; i < 10; i++)
                s.Save.Members.Add(new PartyMember
                {
                    Index = (byte)i, Hp = 300, MaxHp = 400, Mp = 20, MaxMp = 30,
                    Stats = new byte[] { 11, 12, 13, 14, 15, 16, 17, 18 }, Commands = new byte[12],
                });
            s.Menus.MainMask = mask;
            return s;
        }

        private static ExtraMenusState AeonStats()
        {
            var st = new ExtraMenusState();
            st.Flags = ExtraMenusState.FlagOpen;
            st.Slot = ExtraMenusState.SlotAeons;
            st.Focus = ExtraMenusState.FocusAeonStats;
            st.Aeon = 8; st.AeonCount = 2; st.AeonPos = 0; st.Roster[0] = 8; st.Roster[1] = 9;
            st.CommandCount = 3; st.CommandKinds[0] = 0; st.CommandKinds[1] = 1; st.CommandKinds[2] = 2;
            st.Window[0] = new ExtraMenusWindow { Present = true, Rows = 3, Cursor = 2 };
            st.Window[3] = new ExtraMenusWindow { Present = true, Rows = 10, Cursor = 2, State = 2 };
            st.GrowMask = (1u << 2) | (1u << 3);
            for (int k = 0; k < ExtraMenusState.Stats; k++)
                st.StatInfo[k] = new ExtraMenusStat { Value = (uint)(10 + k), Limit = 255 };
            st.StatInfo[2] = new ExtraMenusStat
            {
                Value = 12, Limit = 255, Item = 0x2001, Need = 3, Rise = 1, Owned = 1,
                Flags = ExtraMenusStat.FlagGrows | ExtraMenusStat.FlagKnown,
            };
            st.AeonModel = 0; // no export: the tile falls back to the initial
            st.Ctrl = 0x1a; // TkMenuCtrlSummon waits on the stat list
            return st;
        }

        private static ExtraMenusState CustomizeList()
        {
            var st = new ExtraMenusState();
            st.Flags = ExtraMenusState.FlagOpen;
            st.Slot = ExtraMenusState.SlotCustomize;
            st.Focus = ExtraMenusState.FocusCustomizeList;
            st.KaizouState = 7;
            st.Window[2] = new ExtraMenusWindow { Present = true, Rows = 3, Cursor = 0 };
            st.RowCount = 3;
            st.Rows[0] = new ExtraMenusRow { Id = 0x8000, Kind = ExtraMenusRow.KaizouUsable, Item = 0x2010, Need = 4, Flags = ExtraMenusRow.FlagItem };
            st.Rows[1] = new ExtraMenusRow { Id = 0x8001, Kind = ExtraMenusRow.KaizouShort, Item = 0x2011, Need = 99, Flags = ExtraMenusRow.FlagItem };
            st.Rows[2] = new ExtraMenusRow { Id = 0x8002, Kind = ExtraMenusRow.KaizouUsable, Item = 0x2012, Need = 2, Flags = ExtraMenusRow.FlagItem };
            for (int i = 0; i < 3; i++) { var e = ExtraMenusRowExt.Empty; e.Owned = (byte)(i == 1 ? 5 : 9); st.RowExt[i] = e; }
            st.GearValid = true; st.GearKind = 0; st.GearId = 3; st.GearName = 0x41; st.GearCharacter = 1;
            var g = ExtraMenusRowExt.Empty; g.A0 = 0x8003; g.Slots = 2; g.EquippedBy = 1; st.GearExt = g;
            return st;
        }

        [Test]
        public void AeonsPageDrawsTheStatsViewWithGreyedStatsCostAndTheInitialWhenNoModel()
        {
            var root = new VisualElement();
            using var page = new AeonsPage(root, null);
            page.RenderStaged(AeonStats(), Snap(1u << 7), new Text(), classic: false);
            Assert.That(page.Open, Is.True);
            Assert.That(page.Model.AeonName, Is.EqualTo("Valefor"));
            Assert.That(page.TileKind, Is.EqualTo("initial"), "no model id: the aeon's initial");
            Assert.That(page.Preview, Is.Null, "no 3D preview made without a model");
            // the open view's ten rows with the game's cursor on Strength
            Assert.That(page.List.VisibleCount, Is.EqualTo(10));
            Assert.That(page.List.RowGameIndex(2), Is.EqualTo(2));
            Assert.That(page.List.RowElement(2).ClassListContains("equip-row-selected"), Is.True);
            // stats the GrowMask leaves off are greyed (HP bit 0 off, Strength bit 2 on)
            var values = page.Model.StatValues;
            Assert.That(values[2], Is.Not.Empty);
            var grid = root.Q(className: "equip-stats-grid");
            var cells = grid.Query<Label>(className: "equip-stat-value").ToList();
            Assert.That(cells[0].ClassListContains("xm-stat-fixed"), Is.True);
            Assert.That(cells[2].ClassListContains("xm-stat-fixed"), Is.False);
            // the highlighted stat's sphere, count and the party's stock (1 of 3: short)
            Assert.That(page.Model.CostLine, Does.Contain("k2001"));
            Assert.That(page.Model.CostShort, Is.True);
            // the tabs: three, the third (Attributes) active
            Assert.That(page.TabButton(2).ClassListContains("equip-member-pill-active"), Is.True);
            Assert.That(page.ClassicClassActive, Is.False);
            page.RenderStaged(AeonStats(), Snap(1u << 7), new Text(), classic: true);
            Assert.That(page.ClassicClassActive, Is.True, "both looks");
            Assert.That(page.Summary, Does.StartWith("Aeons / Valefor"));
        }

        [Test]
        public void AeonsRosterRowsAreTheGameOrderAndHoverOnlyHighlights()
        {
            var st = AeonStats();
            st.Focus = ExtraMenusState.FocusAeonList;
            st.AeonPos = 1;
            var root = new VisualElement();
            using var page = new AeonsPage(root, null);
            page.RenderStaged(st, Snap(1u << 7), new Text(), classic: false, hover: 0);
            Assert.That(page.List.VisibleCount, Is.EqualTo(2));
            Assert.That(page.List.RowGameIndex(0), Is.EqualTo(0));
            Assert.That(page.List.RowElement(0).ClassListContains("equip-row-hovered"), Is.True);
            Assert.That(page.List.RowElement(1).ClassListContains("equip-row-selected"), Is.True);
            Assert.That(page.Driver.Busy, Is.False, "hover never taps");
        }

        [Test]
        public void CustomizePageShowsTheAbilitiesCostAndComparePane()
        {
            var root = new VisualElement();
            using var page = new CustomizePage(root, null);
            page.RenderStaged(CustomizeList(), Snap(1u << 9), new Text(), classic: false);
            Assert.That(page.GearList.Root.style.display.value, Is.EqualTo(DisplayStyle.None), "the piece alone while its abilities are open");
            Assert.That(page.AbilityList.VisibleCount, Is.EqualTo(3));
            Assert.That(page.AbilityList.RowElement(1).ClassListContains("xm-row-disabled"), Is.True, "Short is greyed");
            Assert.That(page.AbilityList.RowElement(1).ClassListContains("xm-row-short"), Is.True);
            Assert.That(page.Model.CostHave, Does.Contain("enough"));
            Assert.That(page.Model.CostShort, Is.False);
            Assert.That(page.CompareShown, Is.True, "lane B80's compare pane");
            Assert.That(page.Model.CompareSelectedName, Does.Contain("k8000"));
            // the piece's cells: one ability, one empty slot
            Assert.That(page.Model.PieceCells[0], Is.EqualTo("k8003"));
            Assert.That(page.Model.PieceCells[1], Is.EqualTo("—"));
            Assert.That(page.Model.PieceWearer, Is.EqualTo("Yuna"));
        }

        [Test]
        public void TheGamesYesNoIsAModalWithYesOverNo()
        {
            var st = CustomizeList();
            st.SetDialog(Encoding.UTF8.GetBytes("Add it?"), Encoding.UTF8.GetBytes("Yes"), Encoding.UTF8.GetBytes("No"), 1);
            var root = new VisualElement();
            using var page = new CustomizePage(root, null);
            page.RenderStaged(st, Snap(1u << 9), new Text(), classic: false);
            Assert.That(page.DialogButton(true).text, Is.EqualTo("Yes"));
            Assert.That(page.DialogButton(false).ClassListContains("equip-dialog-btn-selected"), Is.True, "the game opens on No");
            Assert.That(page.DialogButton(true).ClassListContains("equip-dialog-btn-selected"), Is.False);
        }

        // ---- the driver: taps from a cursor to a clicked row ----

        /// <summary>Plays the driver against a cursor that moves as the game's would, until it stops tapping.</summary>
        private static string Walk(ExtraMenusDriver d, ExtraSituation s, System.Func<ExtraSituation, int, ExtraSituation> game, int max = 40)
        {
            var taps = new StringBuilder();
            for (int i = 0; i < max && d.Busy; i++)
            {
                int scan = d.Plan(s);
                if (scan == 0) break;
                taps.Append(Name(scan)).Append(' ');
                s = game(s, scan);
            }
            return taps.ToString().TrimEnd();
        }

        private static string Name(int scan) => scan switch
        {
            ExtraMenusDriver.ScanUp => "Up", ExtraMenusDriver.ScanDown => "Down",
            ExtraMenusDriver.ScanLeft => "Left", ExtraMenusDriver.ScanRight => "Right",
            ExtraMenusDriver.ScanL1 => "L1", ExtraMenusDriver.ScanR1 => "R1",
            ExtraMenusDriver.ScanConfirm => "Confirm", ExtraMenusDriver.ScanCancel => "Cancel", _ => scan.ToString(),
        };

        private static ExtraSituation List(ExtraWhere where, int cursor, int count) =>
            new ExtraSituation { Where = where, Ready = true, ListCursor = cursor, ListCount = count };

        private static ExtraSituation MoveList(ExtraSituation s, int scan)
        {
            if (scan == ExtraMenusDriver.ScanDown) s.ListCursor++;
            else if (scan == ExtraMenusDriver.ScanUp) s.ListCursor--;
            return s;
        }

        [Test]
        public void ARowClickWalksTheGamesCursorThenConfirms()
        {
            var d = new ExtraMenusDriver();
            var s = List(ExtraWhere.Abilities, 1, 12);
            Assert.That(d.ClickRow(4, s, 0), Is.True);
            Assert.That(Walk(d, s, MoveList), Is.EqualTo("Down Down Down Confirm"));
            Assert.That(d.Busy, Is.False);
            Assert.That(d.ClickRow(0, List(ExtraWhere.Growth, 3, 8), 0), Is.True);
            Assert.That(Walk(d, List(ExtraWhere.Growth, 3, 8), MoveList), Is.EqualTo("Up Up Up Confirm"));
            Assert.That(d.ClickRow(2, List(ExtraWhere.Stats, 2, 10), 0), Is.True);
            Assert.That(Walk(d, List(ExtraWhere.Stats, 2, 10), MoveList), Is.EqualTo("Confirm"), "on the row: confirm only");
            Assert.That(d.ClickRow(12, List(ExtraWhere.Gear, 0, 12), 0), Is.False, "outside the list");
            Assert.That(d.ClickRow(1, new ExtraSituation { Where = ExtraWhere.Tabs, Ready = true }, 0), Is.False);
        }

        [Test]
        public void ARowWalkStopsWhenTheGameGoesTheWrongWay()
        {
            var d = new ExtraMenusDriver();
            var s = List(ExtraWhere.Gear, 2, 10);
            d.ClickRow(6, s, 0);
            // a game that moves the other way: the driver gives up instead of tapping on
            string taps = Walk(d, s, (x, scan) => { x.ListCursor -= scan == ExtraMenusDriver.ScanDown ? 1 : 0; return x; });
            Assert.That(taps, Is.EqualTo("Down"));
            Assert.That(d.Busy, Is.False);
            Assert.That(d.WrongWays, Is.EqualTo(1));
        }

        [Test]
        public void ATabClickBacksOutWalksTheTabsAndOpensTheView()
        {
            var d = new ExtraMenusDriver();
            var s = new ExtraSituation { Where = ExtraWhere.Status, Ready = true, TabCursor = 0, TabCount = 3, AeonCount = 2 };
            Assert.That(d.ClickTab(2, s, 0), Is.True);
            ExtraSituation Game(ExtraSituation x, int scan)
            {
                switch (scan)
                {
                    case ExtraMenusDriver.ScanCancel: x.Where = ExtraWhere.Tabs; break;
                    case ExtraMenusDriver.ScanRight: x.TabCursor = (x.TabCursor + 1) % x.TabCount; break;
                    case ExtraMenusDriver.ScanLeft: x.TabCursor = (x.TabCursor + x.TabCount - 1) % x.TabCount; break;
                    case ExtraMenusDriver.ScanConfirm:
                        x.Where = x.Where == ExtraWhere.Tabs ? ExtraWhere.AeonList : ExtraWhere.Stats;
                        break;
                }
                return x;
            }
            // Status → Cancel to the tabs → Left (0 → 2 wraps) → Confirm (aeon list) → Confirm (Attributes)
            Assert.That(Walk(d, s, Game), Is.EqualTo("Cancel Left Confirm Confirm"));
        }

        [Test]
        public void ATabClickConfirmsAgainWhenTheGameDropsTheConfirm()
        {
            var d = new ExtraMenusDriver();
            var s = new ExtraSituation { Where = ExtraWhere.AeonList, Ready = true, TabCursor = 1, TabCount = 3, AeonCount = 2 };
            Assert.That(d.ClickTab(1, s, 0), Is.True);
            Assert.That(d.NextScan(s, true, false, false, 0.0), Is.EqualTo(ExtraMenusDriver.ScanConfirm));
            // the game dropped it: still on the aeon list, ten updates later and past the commit hold
            s.Update += 10;
            Assert.That(d.NextScan(s, true, false, false, 0.5), Is.EqualTo(0), "never twice within the commit hold");
            Assert.That(d.Busy, Is.True, "the goal stays until the view opens");
            Assert.That(d.NextScan(s, true, false, false, 1.2), Is.EqualTo(ExtraMenusDriver.ScanConfirm));
            s.Where = ExtraWhere.Growth; s.Update += 10;
            Assert.That(d.NextScan(s, true, false, false, 2.5), Is.EqualTo(0));
            Assert.That(d.Busy, Is.False, "open: done");
        }

        [Test]
        public void ATabConfirmGivesUpAfterAFewWhenTheGameNeverOpens()
        {
            var d = new ExtraMenusDriver();
            // Tab 1 (Abilities) opens via Confirm; if the game never answers, it gives up after MaxConfirms.
            var s = new ExtraSituation { Where = ExtraWhere.AeonList, Ready = true, TabCursor = 1, TabCount = 3, AeonCount = 2, Aeon = 8 };
            d.ClickTab(1, s, 0);
            Assert.That(Walk(d, s, (x, _) => x), Is.EqualTo("Confirm Confirm Confirm"));
            Assert.That(d.Busy, Is.False);
            // Status tab (0) maps to AeonList (never dead 0xf): already on AeonList sends zero taps.
            d.ClickTab(0, s, 0);
            Assert.That(Walk(d, s, (x, _) => x), Is.EqualTo(""));
            Assert.That(d.Busy, Is.False);
            // a row click stays one Confirm: a refused row would otherwise buzz again
            d.ClickRow(2, List(ExtraWhere.Stats, 2, 10), 0);
            Assert.That(Walk(d, List(ExtraWhere.Stats, 2, 10), (x, _) => x), Is.EqualTo("Confirm"));
        }

        [Test]
        public void AbilitiesTabForRefusedAeonShowsMessageWithoutBuzzingGame()
        {
            // the game refuses the growth row for an aeon past id 13 (Yojimbo 14, the Magus Sisters 15-17)
            Assert.That(ExtraMenusState.CommandRefused(ExtraMenusState.CommandGrowth, 13), Is.False);
            Assert.That(ExtraMenusState.CommandRefused(ExtraMenusState.CommandGrowth, 14), Is.True);
            Assert.That(ExtraMenusState.CommandRefused(ExtraMenusState.CommandStats, 17), Is.False);
            Assert.That(ExtraMenusState.CommandRefused(ExtraMenusState.CommandGrowth, 0xff), Is.False);

            var st = AeonStats();
            st.Aeon = 17; st.Roster[0] = 17;
            var root = new VisualElement();
            using var page = new AeonsPage(root, null);
            page.RenderStaged(st, Snap(1u << 7), new Text(), classic: false);
            Assert.That(page.Model.TabRefused[1], Is.True, "Abilities (kind 1) flagged refused for aeon 17");
            Assert.That(page.Model.TabRefused[0] || page.Model.TabRefused[2], Is.False);
            var tabs = root.Query<Button>(className: "xm-tab-refused").ToList();
            Assert.That(tabs.Count, Is.EqualTo(1), "one tab carries refused style");

            // The driver itself still never sends a refused Confirm for Abilities to the game.
            var d = new ExtraMenusDriver();
            var s = new ExtraSituation { Where = ExtraWhere.AeonList, Ready = true, TabCursor = 0, TabCount = 3, AeonCount = 2, Aeon = 17 };
            Assert.That(d.ClickTab(1, s, 0), Is.False, "no Confirm the game would refuse");
            Assert.That(d.Busy, Is.False);
            Assert.That(d.ClickTab(2, s, 0), Is.True, "Attributes still opens");
            s.Aeon = 8;
            Assert.That(d.ClickTab(1, s, 0), Is.True, "Valefor can learn");

            // On the page itself, clicking Abilities for aeon 17 switches cleanly to the local message view and backs out of Attributes.
            page.ClickTabForTest(1);
            Assert.That(page.RefusedAbilitiesShown, Is.False, "before re-render");
            st.Focus = ExtraMenusState.FocusAeonList; st.Ctrl = 0xd; st.Window[3] = default;
            page.RenderStaged(st, Snap(1u << 7), new Text(), classic: false);
            Assert.That(page.RefusedAbilitiesShown, Is.True, "Abilities tab reachable for Magus Sisters too");
            Assert.That(page.Model.EmptyMessage, Does.Contain("can't learn abilities"));
        }

        [Test]
        public void APieceTheGameWontCustomiseIsGreyed()
        {
            var e = ExtraMenusRowExt.Empty;
            e.Slots = 2; e.A0 = 0x8000;
            Assert.That(e.CustomizeRefused, Is.False, "one of two slots free");
            foreach (byte f in new byte[] { 2, 4, 8 })
            {
                e.GearFlags = f;
                Assert.That(e.CustomizeRefused, Is.True, $"record flag {f}: MenuEquip_IsSelectable(id, 0) refuses it");
            }
            e.GearFlags = 0; e.A1 = 0x8001;
            Assert.That(e.CustomizeRefused, Is.True, "no empty slot");
        }

        private static ExtraMenusState CustomizeGear()
        {
            var st = new ExtraMenusState();
            st.Flags = ExtraMenusState.FlagOpen;
            st.Slot = ExtraMenusState.SlotCustomize;
            st.Focus = ExtraMenusState.FocusCustomizeGear;
            st.KaizouState = 2;
            st.Window[0] = new ExtraMenusWindow { Present = true, Rows = 3, Cursor = 2 };
            st.RowCount = 3;
            for (int i = 0; i < 3; i++)
                st.Rows[i] = new ExtraMenusRow { Id = (ushort)(10 + i), Kind = 1, Flags = ExtraMenusRow.FlagGear, GearName = (ushort)(0x40 + i) };
            var e = ExtraMenusRowExt.Empty; // a celestial weapon
            e.A0 = 0x8000; e.Slots = 4; e.GearFlags = 4; e.EquippedBy = 1;
            st.RowExt[0] = e;
            e = ExtraMenusRowExt.Empty; // both of its two slots are taken
            e.A0 = 0x8001; e.A1 = 0x8002; e.Slots = 2;
            st.RowExt[1] = e;
            e = ExtraMenusRowExt.Empty; // one of four taken
            e.A0 = 0x8003; e.Slots = 4;
            st.RowExt[2] = e;
            // the game's piece is the cursor row's (the native reader reads the cursor row's record into it)
            st.GearValid = true; st.GearKind = 0; st.GearId = 12; st.GearName = 0x42; st.GearExt = e;
            return st;
        }

        [Test]
        public void APieceTheGameWontCustomiseIsGreyedAndStillTakesItsClick()
        {
            var root = new VisualElement();
            using var page = new CustomizePage(root, null);
            page.RenderStaged(CustomizeGear(), Snap(1u << 9), new Text(), classic: false);
            var gear = page.Model.Gear;
            Assert.That(gear.Count, Is.EqualTo(3));
            Assert.That(gear.TrueForAll(r => r.Enabled), Is.True, "greyed gear still takes its click: the game answers with its notice");
            Assert.That(new[] { gear[0].Greyed, gear[1].Greyed, gear[2].Greyed },
                Is.EqualTo(new[] { true, true, false }), "a celestial weapon and a piece with no empty slot");
            for (int i = 0; i < 3; i++)
                Assert.That(page.GearList.RowElement(i).ClassListContains("xm-row-disabled"), Is.EqualTo(gear[i].Greyed));
            Assert.That(page.Driver.Busy, Is.False);
            Assert.That(page.Driver.ClickRow(gear[0].GameIndex, page.Situation, 0), Is.True, "the row's click reaches the game's cursor");

            // a row the game would only buzz (an ability the party is short of) is greyed and doesn't confirm
            using var abilities = new CustomizePage(new VisualElement(), null);
            abilities.RenderStaged(CustomizeList(), Snap(1u << 9), new Text(), classic: false);
            var rows = abilities.Model.Abilities;
            Assert.That(new[] { rows[0].Greyed, rows[1].Greyed, rows[2].Greyed }, Is.EqualTo(new[] { false, true, false }));
            Assert.That(new[] { rows[0].Enabled, rows[1].Enabled, rows[2].Enabled }, Is.EqualTo(new[] { true, false, true }));
        }

        [Test]
        public void TheGearListPageFillsItsOtherColumnWithTheSelectedPieceSlots()
        {
            var st = CustomizeGear();
            var root = new VisualElement();
            using var page = new CustomizePage(root, null);
            page.RenderStaged(st, Snap(1u << 9), new Text(), classic: false);
            // the game's cursor is on the third piece: the gear list on the left, its slots on the right
            Assert.That(page.GearList.Root.style.display.value, Is.Not.EqualTo(DisplayStyle.None));
            Assert.That(page.Board.parent, Is.Not.EqualTo(page.GearList.Root.parent), "the slots are in the other column");
            Assert.That(page.Model.PieceName, Is.EqualTo("gear42"));
            Assert.That(page.Model.PieceKind, Is.EqualTo("WEAPON"));
            Assert.That(page.Model.PieceCells, Is.EqualTo(new[] { "k8003", "—", "—", "—" }));
            Assert.That(page.SlotRowsShown, Is.EqualTo(4));
            Assert.That(page.Model.PieceStatus, Is.EqualTo("3 of 4 slots empty"));

            // hover previews the hovered row's piece and says why the game refuses it; it never taps
            page.RenderStaged(st, Snap(1u << 9), new Text(), classic: false, hover: 0);
            Assert.That(page.Model.PieceName, Is.EqualTo("gear40"));
            Assert.That(page.Model.PieceKind, Is.EqualTo("PREVIEW"));
            Assert.That(page.Model.PieceStatus, Does.Contain("celestial"));
            page.RenderStaged(st, Snap(1u << 9), new Text(), classic: false, hover: 1);
            Assert.That(page.Model.PieceName, Is.EqualTo("gear41"));
            Assert.That(page.SlotRowsShown, Is.EqualTo(2), "a piece with two slots shows two lines");
            Assert.That(page.Model.PieceStatus, Does.Contain("Every slot is taken"));
            Assert.That(page.Driver.Busy, Is.False);
            page.RenderStaged(st, Snap(1u << 9), new Text(), classic: false, hover: 2);
            Assert.That(page.Model.PieceKind, Is.EqualTo("WEAPON"), "the cursor's own row is the game's piece");

            // the abilities open: the slots sit beside them, for the piece the list is for
            using var open = new CustomizePage(new VisualElement(), null);
            open.RenderStaged(CustomizeList(), Snap(1u << 9), new Text(), classic: false);
            Assert.That(open.GearList.Root.style.display.value, Is.EqualTo(DisplayStyle.None));
            Assert.That(open.Board.parent, Is.SameAs(open.GearList.Root.parent), "the slots took the gear list's column");
            Assert.That(open.Model.PieceName, Is.EqualTo("gear41"));
            Assert.That(open.SlotRowsShown, Is.EqualTo(2));
            Assert.That(open.Model.PieceStatus, Is.EqualTo("1 of 2 slots empty"));
        }

        [Test]
        public void TheCompareNamesShareARowSoTheAfterNameWrapsInsteadOfTruncating()
        {
            var sheet = UnityEngine.Resources.Load<StyleSheet>("ffxu-aeon-pages");
            Assert.That(sheet, Is.Not.Null);
            Assert.That(sheet.importedWithErrors, Is.False, "ffxu-aeon-pages.uss has import errors");
            var root = new VisualElement();
            using var page = new CustomizePage(root, null);
            page.RenderStaged(CustomizeList(), Snap(1u << 9), new Text(), classic: false);
            Assert.That(page.Model.CompareSelectedName, Is.EqualTo("gear41 + k8000"), "the piece and the ability added to it");
            var names = page.CompareNames.Query<Label>(className: "equip-cmp-name").ToList();
            Assert.That(names.Count, Is.EqualTo(2));
            Assert.That(names[0].text, Is.EqualTo("gear41"));
            Assert.That(names[1].text, Is.EqualTo("gear41 + k8000"));
            Assert.That(names[0].parent, Is.Not.SameAs(names[1].parent), "one name in each column");
            Assert.That(names[0].parent.parent, Is.SameAs(names[1].parent.parent), "the columns share one row");
            Assert.That(page.CompareNames.ClassListContains("xm-cmp-names"), Is.True);
            // the lane's sheet lets the names wrap and grow, where the equipment page's fixes them to one line
            string uss = System.IO.File.ReadAllText(System.IO.Path.Combine(
                UnityEngine.Application.dataPath, "FFXU/Runtime/UI/Resources/ffxu-aeon-pages.uss"));
            var rule = System.Text.RegularExpressions.Regex.Match(uss, @"\.xm-cmp-names \.equip-cmp-name \{([^}]*)\}");
            Assert.That(rule.Success, Is.True, ".xm-cmp-names .equip-cmp-name");
            Assert.That(rule.Groups[1].Value, Does.Contain("white-space: normal"));
            Assert.That(rule.Groups[1].Value, Does.Contain("height: auto"));
        }

        [Test]
        public void AnAeonClickFlipsWithTheShoulders()
        {
            var d = new ExtraMenusDriver();
            var s = new ExtraSituation { Where = ExtraWhere.Tabs, Ready = true, AeonPos = 0, AeonCount = 5, TabCount = 3 };
            Assert.That(d.ClickAeon(4, s, 0), Is.True);
            ExtraSituation Game(ExtraSituation x, int scan)
            {
                if (scan == ExtraMenusDriver.ScanR1) x.AeonPos = (x.AeonPos + 1) % x.AeonCount;
                if (scan == ExtraMenusDriver.ScanL1) x.AeonPos = (x.AeonPos + x.AeonCount - 1) % x.AeonCount;
                return x;
            }
            Assert.That(Walk(d, s, Game), Is.EqualTo("L1"), "the short way round");
            Assert.That(d.ClickAeon(0, new ExtraSituation { Where = ExtraWhere.Tabs, AeonPos = 0, AeonCount = 5 }, 0), Is.False,
                "already shown");
        }

        [Test]
        public void TheYesNoAnswersAsTheGameAndBackIsOneCancel()
        {
            var d = new ExtraMenusDriver();
            var s = new ExtraSituation { Where = ExtraWhere.Dialog, Ready = true, DialogChoices = true, DialogCursor = 1 };
            d.Answer(true, s, 0);
            Assert.That(Walk(d, s, (x, scan) => { if (scan == ExtraMenusDriver.ScanUp) x.DialogCursor = 0; return x; }),
                Is.EqualTo("Up Confirm"), "opens on No: Up, then Confirm");
            d.Answer(false, s, 0);
            Assert.That(Walk(d, s, (x, _) => x), Is.EqualTo("Cancel"));
            d.Back(List(ExtraWhere.Abilities, 0, 3), 0);
            Assert.That(Walk(d, List(ExtraWhere.Abilities, 0, 3), (x, _) => x), Is.EqualTo("Cancel"));
        }

        [Test]
        public void TheDriverWaitsForTheGameAndDropsItsGoalWhenThePlayerActs()
        {
            var d = new ExtraMenusDriver();
            var s = List(ExtraWhere.Abilities, 0, 5);
            s.Update = 100;
            d.ClickRow(3, s, 0);
            Assert.That(d.NextScan(s, open: true, blocked: false, playerActed: false, now: 0), Is.EqualTo(ExtraMenusDriver.ScanDown));
            s.Update = 101; s.ListCursor = 1;
            Assert.That(d.NextScan(s, true, false, false, 0.01), Is.EqualTo(0), "settles a few updates between taps");
            s.Update = 100 + ExtraMenusDriver.SettleUpdates;
            Assert.That(d.NextScan(s, true, false, false, 0.1), Is.EqualTo(ExtraMenusDriver.ScanDown));
            s.Update += ExtraMenusDriver.SettleUpdates; s.ListCursor = 2;
            Assert.That(d.NextScan(s, true, false, playerActed: true, now: 0.2), Is.EqualTo(0));
            Assert.That(d.Busy, Is.False, "the player's own key wins");
            var notReady = List(ExtraWhere.Abilities, 0, 5); notReady.Ready = false;
            d.ClickRow(2, notReady, 0);
            Assert.That(d.NextScan(notReady, true, false, false, 0), Is.EqualTo(0), "waits while the game takes no input");
            Assert.That(d.Busy, Is.True);
        }
        [Test]
        public void TheDriverWaitsForTheGameAndDropsItsGoalWhenThePlayerActs_OneCursorSoundPerWalk()
        {
        var rule = new CursorSoundWalkRule();
            var d = new ExtraMenusDriver();
            var s = List(ExtraWhere.Abilities, 0, 5);
            s.Update = 100;
            rule.Begin(); d.ClickRow(3, s, 0);
            Assert.That(rule.Tap(d.NextScan(s, open: true, blocked: false, playerActed: false, now: 0, out bool q1), q1), Is.EqualTo(ExtraMenusDriver.ScanDown));
            s.Update = 101; s.ListCursor = 1;
            Assert.That(rule.Tap(d.NextScan(s, true, false, false, 0.01, out bool q2), q2), Is.EqualTo(0), "settles a few updates between taps");
            s.Update = 100 + ExtraMenusDriver.SettleUpdates;
            Assert.That(rule.Tap(d.NextScan(s, true, false, false, 0.1, out bool q3), q3), Is.EqualTo(ExtraMenusDriver.ScanDown));
            s.Update += ExtraMenusDriver.SettleUpdates; s.ListCursor = 2;
            Assert.That(rule.Tap(d.NextScan(s, true, false, playerActed: true, now: 0.2, out bool q4), q4), Is.EqualTo(0));
            Assert.That(d.Busy, Is.False, "the player's own key wins");
            var notReady = List(ExtraWhere.Abilities, 0, 5); notReady.Ready = false;
            rule.Begin(); d.ClickRow(2, notReady, 0);
            Assert.That(rule.Tap(d.NextScan(notReady, true, false, false, 0, out bool q5), q5), Is.EqualTo(0), "waits while the game takes no input");
            Assert.That(d.Busy, Is.True);
            rule.AssertOneCursorSoundPerWalk("AeonsPageTests.cs.TheDriverWaitsForTheGameAndDropsItsGoalWhenThePlayerActs");
        }


        [Test]
        public void TheSituationComesFromTheRecord()
        {
            var st = CustomizeList();
            var s = ExtraSituation.From(st);
            Assert.That(s.Where, Is.EqualTo(ExtraWhere.Abilities));
            Assert.That(s.Ready, Is.True);
            Assert.That(s.ListCount, Is.EqualTo(3));
            st.KaizouState = 0xc;
            Assert.That(ExtraSituation.From(st).Ready, Is.False);
            st.SetDialog(new byte[] { 0x41 }, new byte[] { 0x42 }, new byte[] { 0x43 }, 1);
            st.DialogState = 1;
            s = ExtraSituation.From(st);
            Assert.That(s.Where, Is.EqualTo(ExtraWhere.Dialog));
            Assert.That(s.Ready, Is.True, "choices ready at state 1");
            var a = AeonStats();
            s = ExtraSituation.From(a);
            Assert.That(s.Where, Is.EqualTo(ExtraWhere.Stats));
            Assert.That(s.ListCursor, Is.EqualTo(2));
            Assert.That(s.TabCount, Is.EqualTo(3));
        }

        [Test]
        public void TheAeonPlacesTakeInputOnlyAtTheGamesWaitStates()
        {
            // lane B373 (owner report 2251): the record's focus comes from which windows are up, and they lag
            // TkMenuCtrlSummon by a few updates. A place is ready only in the state the game waits for it in.
            var st = AeonStats();
            Assert.That(ExtraSituation.From(st).Ready, Is.True, "the stat list at 0x1a");
            foreach (uint c in new uint[] { 0x18, 0x1b, 9, 0xb, 0xc })
            {
                st.Ctrl = c;
                Assert.That(ExtraSituation.From(st).Ready, Is.False, $"stat window still up at ctrl {c:x}");
            }
            st.Focus = ExtraMenusState.FocusAeonList;
            st.Window[3] = default;
            foreach (uint c in new uint[] { 9, 0xb, 0xc, 0x10, 0x18, 0x22, 3 })
            {
                st.Ctrl = c;
                Assert.That(ExtraSituation.From(st).Ready, Is.False, $"aeon list at ctrl {c:x}");
            }
            st.Ctrl = 0xd;
            Assert.That(ExtraSituation.From(st).Ready, Is.True, "the aeon list at 0xd");
            st.Focus = ExtraMenusState.FocusAeonCommands;
            st.Window[0] = new ExtraMenusWindow { Present = true, Rows = 3, Cursor = 2, State = 5 };
            foreach (uint c in new uint[] { 6, 0xd })
            {
                st.Ctrl = c;
                Assert.That(ExtraSituation.From(st).Ready, Is.True, $"the tab bar at {c:x}");
            }
            st.Ctrl = 3;
            Assert.That(ExtraSituation.From(st).Ready, Is.False, "the tab bar while the list reopens (3)");
            st.Focus = ExtraMenusState.FocusAeonStatus;
            st.Ctrl = 0xf;
            Assert.That(ExtraSituation.From(st).Ready, Is.True, "the status view at 0xf");
            st.Ctrl = 0xe;
            Assert.That(ExtraSituation.From(st).Ready, Is.False, "the status view opening (0xe)");
            // the tutorial drives its own steps: its readiness is the windows', as before
            st.Flags |= ExtraMenusState.FlagTutorial;
            Assert.That(ExtraSituation.From(st).Ready, Is.True);
        }

        /// <summary>
        /// A scripted TkMenuCtrlSummon (ffx-menu tk.rs): each update steps the control state as the game does, and
        /// the windows the record reads follow <paramref name="lag"/> updates behind, as live.
        /// </summary>
        private sealed class SummonGame
        {
            private readonly int _lag;
            private readonly System.Collections.Generic.List<(uint ctrl, byte focus)> _shown = new();
            public uint Ctrl = 0x1a;
            public int ListCursor;
            public int TabCursor = 2;
            public uint Update = 1000;
            public readonly StringBuilder Log = new();
            public int StrayConfirms, StrayCancels, StrayMoves, MainMenuExits, NotEnough;
            /// <summary>Confirm on a stat the aeon can grow and the party can afford: the game asks (0x1d); else "not enough".</summary>
            public bool AsksOnStat;
            /// <summary>Confirm on a usable ability: the game asks (0x15); else its notice (0x14).</summary>
            public bool AsksOnGrowth;

            public SummonGame(int lag) { _lag = lag; }

            private static byte FocusOf(uint ctrl) => ctrl switch
            {
                0xf or 0xe => ExtraMenusState.FocusAeonStatus,
                0x10 or 0x11 or 0x12 or 0x13 or 0x14 or 0x15 or 0x16 or 0x17 => ExtraMenusState.FocusAeonGrowth,
                0x18 or 0x19 or 0x1a or 0x1b or 0x1c or 0x1d or 0x1e or 0x1f => ExtraMenusState.FocusAeonStats,
                9 or 0xa or 0xb or 0xc or 0xd => ExtraMenusState.FocusAeonList, // the summon list (re)opens
                _ => ExtraMenusState.FocusAeonCommands, // 3-6: the tab bar
            };

            public ExtraMenusState Record()
            {
                var st = AeonStats();
                st.Update = Update;
                st.Ctrl = Ctrl;
                // the windows show where the game was `_lag` updates ago
                byte focus = _shown.Count > _lag ? _shown[_shown.Count - 1 - _lag].focus : FocusOf(Ctrl);
                st.Focus = focus;
                st.Window[0] = new ExtraMenusWindow { Present = true, Rows = 3, Cursor = (short)TabCursor, State = 5 };
                st.Window[2] = focus == ExtraMenusState.FocusAeonGrowth
                    ? new ExtraMenusWindow { Present = true, Rows = 8, Cursor = (short)ListCursor, State = 2 } : default;
                st.Window[3] = focus == ExtraMenusState.FocusAeonStats
                    ? new ExtraMenusWindow { Present = true, Rows = 10, Cursor = (short)ListCursor, State = 2 } : default;
                return st;
            }

            /// <summary>One game update with the tapped scan (0 none).</summary>
            public void Step(int scan)
            {
                _shown.Add((Ctrl, FocusOf(Ctrl)));
                Update++;
                uint before = Ctrl;
                bool confirm = scan == ExtraMenusDriver.ScanConfirm, cancel = scan == ExtraMenusDriver.ScanCancel;
                bool waits = Ctrl is 6 or 0xd or 0xf or 0x12 or 0x1a or 0x14 or 0x15 or 0x1c or 0x1d;
                if (scan != 0 && !waits) { if (confirm) StrayConfirms++; else if (cancel) StrayCancels++; else StrayMoves++; }
                switch (Ctrl)
                {
                    case 0xf: case 0x12: case 0x1a:
                        if (cancel) Ctrl = 9;
                        else if (confirm && Ctrl == 0x1a) { Ctrl = 0x1b; NotEnough++; } // a pick: one update at 0x1b
                        else if (confirm && Ctrl == 0x12) Ctrl = AsksOnGrowth ? 0x15u : 0x13u; // 0x13 passes in the same update
                        else if (scan == ExtraMenusDriver.ScanDown) ListCursor++;
                        else if (scan == ExtraMenusDriver.ScanUp) ListCursor--;
                        break;
                    case 9: case 0xa: Ctrl = 0xb; break;
                    case 0xb: Ctrl = 0xc; break;
                    case 0xc: Ctrl = 0xd; break;
                    case 0xd:
                        if (cancel) Ctrl = 3; // more than one tab: back to the tab bar
                        else if (confirm) Ctrl = TabCursor switch { 0 => 0xeu, 1 => 0x10u, _ => 0x18u };
                        break;
                    case 3: Ctrl = 4; break;
                    case 4: Ctrl = 5; break;
                    case 5: Ctrl = 6; break;
                    case 6:
                        if (cancel) { Ctrl = 0x22; MainMenuExits++; } // Aeons closes: the main Triangle menu
                        else if (confirm) Ctrl = 0xa;
                        else if (scan == ExtraMenusDriver.ScanRight) TabCursor = (TabCursor + 1) % 3;
                        else if (scan == ExtraMenusDriver.ScanLeft) TabCursor = (TabCursor + 2) % 3;
                        break;
                    case 0xe: Ctrl = 0xf; ListCursor = 0; break;
                    case 0x10: case 0x11: Ctrl = 0x12; ListCursor = 0; break;
                    case 0x18: case 0x19: Ctrl = 0x1a; ListCursor = 0; break;
                    case 0x1b: Ctrl = AsksOnStat ? 0x1du : 0x1cu; break;
                    case 0x1c: if (confirm || cancel) Ctrl = 0x19; break;
                    case 0x15: case 0x1d: if (cancel) Ctrl = Ctrl == 0x15 ? 0x11u : 0x19u; break; // No: back to the list
                    case 0x13: Ctrl = 0x14; break;
                    case 0x14: if (confirm || cancel) Ctrl = 0x11; break;
                }
                if (scan != 0) Log.Append($"[{before:x}>{Ctrl:x} {Name(scan)}] ");
            }
        }

        [Test]
        public void TheStormCheckSeesAPickOnAListAtEveryGameSpeed([Values(1, 2, 3)] int speed)
        {
            // review of lane B373: the live tab storm (AeonPagesSelfTest) fails the run when a pick in a list reached
            // the game, by the control state it reads once a frame. 0x13 and 0x1b last one game update, so at ×2/×3
            // only what follows them is read: the yes/no of an affordable stat (0x1d) or ability (0x15), which stays
            // up until answered.
            var stat = new SummonGame(0) { Ctrl = 0x1a, AsksOnStat = true };
            var growth = new SummonGame(0) { Ctrl = 0x12, AsksOnGrowth = true };
            var refused = new SummonGame(0) { Ctrl = 0x1a };
            for (int u = 0; u < speed; u++) // one frame at this speed: the Confirm, then the game's other updates
            {
                int scan = u == 0 ? ExtraMenusDriver.ScanConfirm : 0;
                stat.Step(scan);
                growth.Step(scan);
                refused.Step(scan);
            }
            TestContext.WriteLine($"x{speed}: stat pick 0x{stat.Ctrl:x}, ability pick 0x{growth.Ctrl:x}, refused stat 0x{refused.Ctrl:x}");
            Assert.That(stat.Ctrl, Is.EqualTo(speed == 1 ? 0x1bu : 0x1du), "a stat pick: 0x1b for one update, then its yes/no");
            Assert.That(growth.Ctrl, Is.EqualTo(0x15u), "an ability pick: its yes/no in the same update");
            Assert.That(AeonPagesSelfTest.AfterPick(stat.Ctrl), Is.True, $"x{speed}: the stat pick's yes/no (0x{stat.Ctrl:x})");
            Assert.That(AeonPagesSelfTest.AfterPick(growth.Ctrl), Is.True, $"x{speed}: the ability pick's yes/no (0x{growth.Ctrl:x})");
            Assert.That(AeonPagesSelfTest.AfterPick(refused.Ctrl), Is.True, $"x{speed}: the 'not enough' notice (0x{refused.Ctrl:x})");
            // every state the storm moves between is not a pick, and nothing after a pick is left out
            foreach (uint c in new uint[] { 3, 4, 5, 6, 9, 0xa, 0xb, 0xc, 0xd, 0xe, 0xf, 0x10, 0x11, 0x12, 0x18, 0x19, 0x1a })
                Assert.That(AeonPagesSelfTest.AfterPick(c), Is.False, $"0x{c:x} is a place of the section, not a pick");
            foreach (uint c in new uint[] { 0x13, 0x14, 0x16, 0x17, 0x1b, 0x1e, 0x1f })
                Assert.That(AeonPagesSelfTest.AfterPick(c), Is.True, $"0x{c:x} comes only after a pick");
        }

        [Test]
        public void TheStormCheckFailsWhileTheGamesYesNoOrNoticeIsUp()
        {
            // review of lane B373: a tab click never answers a list row, so the game's yes/no or notice window up
            // while the storm clicks tabs means a stray Confirm got through, whatever state the control reads
            Assert.That(AeonPagesSelfTest.PickFault(0x1a, dialog: true, choices: true), Is.Not.Null, "a yes/no over the stat list");
            Assert.That(AeonPagesSelfTest.PickFault(0xd, dialog: true, choices: false), Is.Not.Null, "a notice over the roster");
            Assert.That(AeonPagesSelfTest.PickFault(0x12, dialog: false, choices: false), Is.Null, "the ability list waits");
            Assert.That(AeonPagesSelfTest.PickFault(0xd, dialog: false, choices: false), Is.Null, "the roster waits");
            Assert.That(AeonPagesSelfTest.PickFault(0x15, dialog: false, choices: false), Is.Not.Null, "a pick's state counts alone");
        }

        [Test]
        public void TwentyFastTabSwitchesSendNoInputTheGameDoesntWaitFor([Values(0, 3, 6)] int lag, [Values(1, 3)] int speed)
        {
            // lane B373 (owner report 2251, ×3): Abilities ↔ Attributes clicked 20 times as fast as a mouse goes. Every
            // tap the driver sends must land where TkMenuCtrlSummon waits for it: no Confirm on a stat list that just
            // opened (HP: "not enough"), no Cancel on the tab bar (Aeons closes to the main menu), nothing in between.
            // The page runs once a frame (60 fps), the game `speed` updates a frame; the record's windows lag `lag`.
            var game = new SummonGame(lag);
            var d = new ExtraMenusDriver();
            double now = 0;
            int clicks = 0, sent = 0;
            for (int f = 0; f < 900; f++)
            {
                now += 1.0 / 60;
                var s = ExtraSituation.From(game.Record());
                if (f % 12 == 0 && clicks < 20) // a click every 0.2 s: faster than a view closes and opens
                {
                    int tab = clicks % 2 == 0 ? 1 : 2;
                    if (d.ClickTab(tab, s, now)) clicks++;
                }
                int scan = d.NextScan(s, open: true, blocked: false, playerActed: false, now);
                if (scan != 0) sent++;
                game.Step(scan);
                for (int k = 1; k < speed; k++) game.Step(0);
            }
            TestContext.WriteLine($"lag {lag} x{speed}: {clicks} clicks, {sent} taps, end {game.Ctrl:x}: {game.Log}");
            Assert.That(clicks, Is.EqualTo(20));
            Assert.That(game.NotEnough, Is.EqualTo(0), "a Confirm reached the stat list (HP: not enough)");
            Assert.That(game.MainMenuExits, Is.EqualTo(0), "a Cancel at the tab bar closed Aeons");
            Assert.That(game.StrayConfirms + game.StrayCancels + game.StrayMoves, Is.EqualTo(0), "a tap in a state that reads none");
            Assert.That(game.Ctrl, Is.EqualTo(0x1au), "the last click (Attributes) is open");
        }

        [Test]
        public void TheAeonsPageKeepsItsLastFrameWhileTheGameMovesBetweenPlaces()
        {
            // lane B373: the view (rows + cost) and the roster are different layouts; a state between two places
            // keeps the frame drawn last instead of drawing one that lasts an update
            var root = new VisualElement();
            using var page = new AeonsPage(root, null);
            var st = AeonStats();
            page.RenderStaged(st, Snap(1u << 7), new Text(), classic: false);
            Assert.That(page.List.VisibleCount, Is.EqualTo(10), "the stat list");
            st.Ctrl = 9; st.Focus = ExtraMenusState.FocusAeonCommands; st.Window[3] = default;
            page.RenderStaged(st, Snap(1u << 7), new Text(), classic: false);
            Assert.That(page.List.VisibleCount, Is.EqualTo(10), "ctrl 9: still the stat list");
            st.Ctrl = 0xd; st.Focus = ExtraMenusState.FocusAeonList;
            page.RenderStaged(st, Snap(1u << 7), new Text(), classic: false);
            Assert.That(page.List.VisibleCount, Is.EqualTo(2), "the roster at 0xd");
            // a yes/no draws at once
            st.Ctrl = 0x1c; st.SetDialog(Encoding.UTF8.GetBytes("Not enough."), new byte[0], new byte[0], 0);
            page.RenderStaged(st, Snap(1u << 7), new Text(), classic: false);
            Assert.That(page.Summary, Is.Not.Empty);
        }

        [Test]
        public void TheV2RecordRoundTripsTheAeonAndGearExtensions()
        {
            var st = AeonStats();
            st.AeonModel = 0x1234; st.CommandIdCount = 2; st.CommandIds[1] = 0x3002; st.OverdriveIdCount = 1; st.OverdriveIds[0] = 0x3100;
            st.GearValid = true; st.GearKind = 1; st.GearId = 9;
            var g = ExtraMenusRowExt.Empty; g.A2 = 0x8005; g.Slots = 4; g.EquippedBy = 3; st.GearExt = g;
            var b = new byte[ExtraMenusState.WireBytes];
            st.Encode(b);
            var back = new ExtraMenusState();
            Assert.That(back.Parse(b, b.Length), Is.True);
            Assert.That(back.AeonModel, Is.EqualTo(0x1234));
            Assert.That(back.Roster[1], Is.EqualTo(9));
            Assert.That(back.StatInfo[2].Need, Is.EqualTo(3));
            Assert.That(back.StatInfo[2].Enough, Is.False);
            Assert.That(back.GrowMask, Is.EqualTo(st.GrowMask));
            Assert.That(back.CommandIds[1], Is.EqualTo(0x3002));
            Assert.That(back.OverdriveIds[0], Is.EqualTo(0x3100));
            Assert.That(back.GearExt.A2, Is.EqualTo(0x8005));
            Assert.That(back.GearExt.Slots, Is.EqualTo(4));
            Assert.That(back.GearExt.EquippedBy, Is.EqualTo(3));
            Assert.That(back.Parse(b, b.Length - 1), Is.False, "a short record clears");
            Assert.That(back.Open, Is.False);
        }

        [Test]
        public void TheRebuildKeyIgnoresTheUpdateCounterButNotTheRecord()
        {
            var st = AeonStats();
            var b = new byte[ExtraMenusState.WireBytes];
            st.Encode(b);
            ulong k1 = ExtraStyledPage.Key(b, b.Length, null, -1, 0, false, "en");
            st.Update = 999;
            st.Encode(b);
            Assert.That(ExtraStyledPage.Key(b, b.Length, null, -1, 0, false, "en"), Is.EqualTo(k1));
            Assert.That(ExtraStyledPage.Key(b, b.Length, null, 2, 0, false, "en"), Is.Not.EqualTo(k1), "hover redraws");
            Assert.That(ExtraStyledPage.Key(b, b.Length, null, -1, 0, true, "en"), Is.Not.EqualTo(k1), "look redraws");
            Assert.That(ExtraStyledPage.Key(b, b.Length, null, -1, 0, false, "jp"), Is.Not.EqualTo(k1), "language redraws");
            st.Window[3] = new ExtraMenusWindow { Present = true, Rows = 10, Cursor = 3, State = 2 };
            st.Encode(b);
            Assert.That(ExtraStyledPage.Key(b, b.Length, null, -1, 0, false, "en"), Is.Not.EqualTo(k1), "the game's cursor redraws");
        }

        // ---- lane B392 (aeons-page-ux): one-Back, no letter while loading, Yojimbo abilities, tab highlight ----

        [Test]
        public void OneBackFromRosterOrStatusLeavesAeonsCompletely()
        {
            // From AeonList (0xd) with 3 tabs: one Back must tap through the useless intermediate Tabs (6) state and exit Aeons.
            foreach (uint startCtrl in new uint[] { 0xd, 0xf, 6 })
            {
                var game = new SummonGame(lag: 2) { Ctrl = startCtrl, TabCursor = 0 };
                var d = new ExtraMenusDriver();
                double now = 0;
                var initial = ExtraSituation.From(game.Record());
                Assert.That(d.Back(initial, now), Is.True, $"Back accepted at ctrl 0x{startCtrl:x}");
                for (int f = 0; f < 240 && game.MainMenuExits == 0; f++)
                {
                    now += 1.0 / 60;
                    var s = ExtraSituation.From(game.Record());
                    int scan = d.NextScan(s, open: true, blocked: false, playerActed: false, now);
                    game.Step(scan);
                }
                Assert.That(game.MainMenuExits, Is.EqualTo(1), $"one Back from 0x{startCtrl:x} leaves Aeons ({game.Log})");
                Assert.That(game.Ctrl, Is.EqualTo(0x22u), $"ctrl reached exit from 0x{startCtrl:x}");
                Assert.That(game.StrayConfirms + game.StrayCancels + game.StrayMoves, Is.EqualTo(0), $"no stray taps from 0x{startCtrl:x}");
            }

            // From Attributes (0x1a) or Abilities (0x12): one Back returns to Roster (0xd, visible change), not out of Aeons.
            foreach (uint viewCtrl in new uint[] { 0x12, 0x1a })
            {
                var game = new SummonGame(lag: 2) { Ctrl = viewCtrl, TabCursor = viewCtrl == 0x12 ? 1 : 2 };
                var d = new ExtraMenusDriver();
                double now = 0;
                Assert.That(d.Back(ExtraSituation.From(game.Record()), now), Is.True);
                for (int f = 0; f < 120; f++)
                {
                    now += 1.0 / 60;
                    var s = ExtraSituation.From(game.Record());
                    int scan = d.NextScan(s, open: true, blocked: false, playerActed: false, now);
                    game.Step(scan);
                }
                Assert.That(game.MainMenuExits, Is.EqualTo(0), $"Back from view 0x{viewCtrl:x} stays in Aeons");
                Assert.That(game.Ctrl, Is.EqualTo(0xdu), $"Back from view 0x{viewCtrl:x} returns to Roster (0xd)");
            }
        }

        [Test]
        public void LetterIsNeverShownWhileLoadingAndOnlyShownOnFailure()
        {
            var st = AeonStats();
            st.Focus = ExtraMenusState.FocusAeonList;
            st.Ctrl = 0xd;
            st.AeonModel = 0x3001; // Valefor (s001): loading, not failed
            var root = new VisualElement();
            using var page = new AeonsPage(root, null);
            page.RenderStaged(st, Snap(1u << 7), new Text(), classic: false);
            var initialLabel = root.Q<Label>(className: "xm-initial");
            Assert.That(page.TileKind, Is.Not.EqualTo("initial"), "never draw the letter while a model is loading");
            Assert.That(initialLabel.style.display.value, Is.EqualTo(DisplayStyle.None), "initial label hidden while loading");

            // When no model id exists (or load fails), the letter is allowed
            st.AeonModel = 0;
            page.RenderStaged(st, Snap(1u << 7), new Text(), classic: false);
            Assert.That(page.TileKind, Is.EqualTo("initial"), "letter shown when model is missing/failed");
            Assert.That(initialLabel.style.display.value, Is.Not.EqualTo(DisplayStyle.None));
        }

        [Test]
        public void YojimboAbilitiesTabIsReachableShowsMessageAndLeavesCleanly()
        {
            var st = AeonStats();
            st.Focus = ExtraMenusState.FocusAeonList;
            st.Ctrl = 0xd;
            st.Aeon = 14; // Yojimbo
            st.Roster[0] = 14;
            st.Window[0] = new ExtraMenusWindow { Present = true, Rows = 3, Cursor = 0, State = 5 };
            var root = new VisualElement();
            using var page = new AeonsPage(root, null);
            page.RenderStaged(st, Snap(1u << 7), new Text(), classic: false);

            // Clicking Abilities on Yojimbo reaches the tab without sending a refused Confirm to the game
            page.ClickTabForTest(1);
            page.RenderStaged(st, Snap(1u << 7), new Text(), classic: false);
            Assert.That(page.Driver.Busy, Is.False, "no refused Confirm sent to the game");
            Assert.That(page.TabButton(1).ClassListContains("equip-member-pill-active"), Is.True, "Abilities tab active");
            Assert.That(page.List.VisibleCount, Is.EqualTo(0), "no ability rows for Yojimbo");
            var emptyLabel = root.Q<Label>(className: "equip-empty");
            Assert.That(emptyLabel.style.display.value, Is.Not.EqualTo(DisplayStyle.None), "message shown in place of empty list");
            Assert.That(emptyLabel.text, Does.Contain("can't learn abilities").IgnoreCase);

            // Back leaves the refused-abilities view cleanly back to Roster
            page.BackForTest();
            page.RenderStaged(st, Snap(1u << 7), new Text(), classic: false);
            Assert.That(page.Driver.Busy, Is.False, "no stray Cancel sent to leave local refused view");
            Assert.That(page.TabButton(0).ClassListContains("equip-member-pill-active"), Is.True, "back to Status/Roster");
            Assert.That(page.List.VisibleCount, Is.EqualTo(2), "roster visible again");
        }

        [Test]
        public void RosterViewHighlightsStatusTabNotStaleTabCursor()
        {
            var st = AeonStats();
            st.Focus = ExtraMenusState.FocusAeonList;
            st.Ctrl = 0xd;
            st.Window[0] = new ExtraMenusWindow { Present = true, Rows = 3, Cursor = 1, State = 5 }; // stale Abilities cursor
            var root = new VisualElement();
            using var page = new AeonsPage(root, null);
            page.RenderStaged(st, Snap(1u << 7), new Text(), classic: false);
            Assert.That(page.TabButton(0).ClassListContains("equip-member-pill-active"), Is.True, "Status tab active when roster is shown");
            Assert.That(page.TabButton(1).ClassListContains("equip-member-pill-active"), Is.False, "stale Abilities cursor must not light Abilities tab");
        }

        [Test]
        public void PreloadedAeonModelsShowZeroLetterFramesOnFastScroll()
        {
            Assert.That(FFXU.Runtime.DebugTools.AeonModelCache.AllModels,
                Is.EqualTo(new[] { "s001", "s002", "s003", "s004", "s006", "s007", "s008", "s009", "s010", "s011" }),
                "all ten playable aeons preloaded");

            var shader = UnityEngine.Shader.Find("Universal Render Pipeline/Unlit") ?? UnityEngine.Shader.Find("Sprites/Default");
            var mat = new UnityEngine.Material(shader);
            var mesh = new UnityEngine.Mesh
            {
                vertices = new[] { new UnityEngine.Vector3(-0.5f, 0, 0), new UnityEngine.Vector3(0.5f, 0, 0), new UnityEngine.Vector3(0, 1, 0) },
                triangles = new[] { 0, 1, 2 },
            };
            mesh.RecalculateBounds();

            ClassicLibrary.Instance MakeSynth(string name)
            {
                var go = new UnityEngine.GameObject(name);
                var mf = go.AddComponent<UnityEngine.MeshFilter>();
                mf.sharedMesh = mesh;
                var mr = go.AddComponent<UnityEngine.MeshRenderer>();
                mr.sharedMaterial = mat;
                var inst = new ClassicLibrary.Instance(go);
                inst.Parts.Add(new ClassicLibrary.Part(mr, mesh, default, 0, 0));
                return inst;
            }

            try
            {
                Assert.That(FFXU.Runtime.DebugTools.AeonModelCache.RegisterForTest("s001", MakeSynth("s001")), Is.True);
                Assert.That(FFXU.Runtime.DebugTools.AeonModelCache.RegisterForTest("s002", MakeSynth("s002")), Is.True);

                var st = AeonStats();
                st.Focus = ExtraMenusState.FocusAeonList;
                st.Ctrl = 0xd;
                var root = new VisualElement();
                using var page = new AeonsPage(root, null);
                var initialLabel = root.Q<Label>(className: "xm-initial");
                int letterFrames = 0;
                for (int k = 0; k < 20; k++)
                {
                    bool first = (k & 1) == 0;
                    st.AeonPos = (byte)(first ? 0 : 1);
                    st.Aeon = (byte)(first ? 8 : 9);
                    st.AeonModel = (ushort)(first ? 0x3001 : 0x3002);
                    page.RenderStaged(st, Snap(1u << 7), new Text(), classic: false);
                    if (page.TileKind == "initial" || initialLabel.style.display.value != DisplayStyle.None)
                        letterFrames++;
                    Assert.That(page.TileKind, Is.EqualTo("model"), $"switch {k}: model ready immediately");
                }
                Assert.That(letterFrames, Is.EqualTo(0), "zero letter frames across 20 fast aeon switches");
            }
            finally
            {
                FFXU.Runtime.DebugTools.AeonModelCache.ResetForTests();
                UnityEngine.Object.DestroyImmediate(mat);
                UnityEngine.Object.DestroyImmediate(mesh);
            }
        }

        [Test]
        public void DeviceParityCensusCoversPadKeyboardAndMouse()
        {
            // Census verification: every action on AeonsPage is reachable via mouse, keyboard, and gamepad paths.
            var st = AeonStats();
            st.Focus = ExtraMenusState.FocusAeonList;
            st.Ctrl = 0xd;
            st.Aeon = 8; st.AeonPos = 0; st.AeonCount = 3;
            st.Roster[0] = 8; st.Roster[1] = 9; st.Roster[2] = 14; // Valefor, Ifrit, Yojimbo
            st.Window[0] = new ExtraMenusWindow { Present = true, Rows = 3, Cursor = 0, State = 5 };
            var root = new VisualElement();
            using var page = new AeonsPage(root, null);
            page.RenderStaged(st, Snap(1u << 7), new Text(), classic: false);

            // 1. Prev/Next mouse buttons visible when AeonCount > 1
            Assert.That(page.PrevAeonButton.style.display.value, Is.Not.EqualTo(DisplayStyle.None));
            Assert.That(page.NextAeonButton.style.display.value, Is.Not.EqualTo(DisplayStyle.None));

            // 2. Pad/Keyboard Left/Right tab stepping from Roster: Status (0) -> Right -> Abilities (1)
            page.StepTabForTest(+1);
            Assert.That(page.Driver.Busy, Is.True, "Right from Status starts opening Abilities");
            page.Driver.Clear();

            // 3. Pad/Keyboard Left from Status (0) wraps to Attributes (2)
            page.StepTabForTest(-1);
            Assert.That(page.Driver.Busy, Is.True, "Left from Status wraps to Attributes");
            page.Driver.Clear();

            // 4. Switching aeon while inside Attributes keeps Attributes tab (reopens Attributes after R1)
            var attr = AeonStats();
            attr.Aeon = 8; attr.AeonPos = 0; attr.AeonCount = 3;
            attr.Roster[0] = 8; attr.Roster[1] = 9; attr.Roster[2] = 14;
            page.RenderStaged(attr, Snap(1u << 7), new Text(), classic: false);
            page.StepAeonForTest(+1);
            var sim = new ExtraSituation { Where = ExtraWhere.Stats, Ready = true, TabCursor = 2, TabCount = 3, AeonPos = 0, AeonCount = 3, Aeon = 8 };
            string seq = Walk(page.Driver, sim, (x, scan) =>
            {
                if (scan == ExtraMenusDriver.ScanCancel) x.Where = ExtraWhere.AeonList;
                else if (scan == ExtraMenusDriver.ScanR1) { x.AeonPos = (x.AeonPos + 1) % x.AeonCount; x.Aeon = 9; }
                else if (scan == ExtraMenusDriver.ScanConfirm) x.Where = ExtraWhere.Stats;
                return x;
            });
            Assert.That(seq, Is.EqualTo("Cancel R1 Confirm"), "switching aeon inside Attributes cancels, flips aeon, and reopens Attributes");

            // 5. Switching from Valefor's Abilities to Yojimbo (pos 2, id 14) shows Yojimbo's refused-abilities message cleanly
            var grow = AeonStats();
            grow.Focus = ExtraMenusState.FocusAeonGrowth;
            grow.Ctrl = 0x12;
            grow.Window[0] = new ExtraMenusWindow { Present = true, Rows = 3, Cursor = 1, State = 5 };
            grow.Window[2] = new ExtraMenusWindow { Present = true, Rows = 4, Cursor = 0, State = 2 };
            grow.Aeon = 8; grow.AeonPos = 0; grow.AeonCount = 3;
            grow.Roster[0] = 8; grow.Roster[1] = 9; grow.Roster[2] = 14;
            page.RenderStaged(grow, Snap(1u << 7), new Text(), classic: false);
            page.StepAeonForTest(-1); // wraps 0 -> 2 (Yojimbo)
            // Intermediate frame while still in FocusAeonGrowth and Driver.Busy: must keep _pendingRefusedAeon intact!
            page.RenderStaged(grow, Snap(1u << 7), new Text(), classic: false);
            var simG = new ExtraSituation { Where = ExtraWhere.Growth, Ready = true, TabCursor = 1, TabCount = 3, AeonPos = 0, AeonCount = 3, Aeon = 8 };
            string seqG = Walk(page.Driver, simG, (x, scan) =>
            {
                if (scan == ExtraMenusDriver.ScanCancel) x.Where = ExtraWhere.AeonList;
                else if (scan == ExtraMenusDriver.ScanL1) { x.AeonPos = 2; x.Aeon = 14; }
                return x;
            });
            Assert.That(seqG, Is.EqualTo("Cancel L1"), "no refused Confirm sent for Yojimbo");
            grow.Focus = ExtraMenusState.FocusAeonList; grow.Ctrl = 0xd; grow.AeonPos = 2; grow.Aeon = 14; grow.Window[2] = default;
            page.RenderStaged(grow, Snap(1u << 7), new Text(), classic: false);
            Assert.That(page.RefusedAbilitiesShown, Is.True, "Yojimbo automatically shows can't-learn-abilities view");
            Assert.That(page.TabButton(1).ClassListContains("equip-member-pill-active"), Is.True);
        }

        [Test]
        public void GoalLeaveAtX1AndX4WithFastDoublePressAndCtrl0xdTabsLagLeavesCleanly(
            [Values(1, 4)] int speed, [Values(0, 2, 4)] int lag)
        {
            // Lane B392 review: Goal.Leave at x1 and x4 with a fast double-press of Back mid-leave must exit Aeons
            // cleanly with zero stray taps and never enter a dialog or sub-menu.
            foreach (uint startCtrl in new uint[] { 0xd, 0xf, 6 })
            {
                var game = new SummonGame(lag) { Ctrl = startCtrl, TabCursor = 1 };
                var d = new ExtraMenusDriver();
                double now = 0;
                Assert.That(d.Back(ExtraSituation.From(game.Record()), now), Is.True);
                for (int f = 0; f < 240 && game.MainMenuExits == 0; f++)
                {
                    now += 1.0 / 60;
                    var s = ExtraSituation.From(game.Record());
                    if (f == 3) d.Back(s, now); // fast double-press mid-leave
                    int scan = d.NextScan(s, open: true, blocked: false, playerActed: false, now);
                    game.Step(scan);
                    for (int k = 1; k < speed; k++) game.Step(0);
                }
                Assert.That(game.MainMenuExits, Is.EqualTo(1), $"speed x{speed} lag {lag} start 0x{startCtrl:x}: {game.Log}");
                Assert.That(game.Ctrl, Is.EqualTo(0x22u));
                Assert.That(game.NotEnough, Is.EqualTo(0));
                Assert.That(game.StrayConfirms + game.StrayCancels + game.StrayMoves, Is.EqualTo(0),
                    $"no stray taps at x{speed} lag {lag}: {game.Log}");
            }

            // If FocusAeonCommands (Where.Tabs) lags into ctrl 0xd with 3 tabs, PlanLeave must NOT clear after the
            // first Cancel (which only steps 0xd -> 6); it must stay in Goal.Leave to cancel 6 -> 0x22 too.
            var dLag = new ExtraMenusDriver();
            var sit0xd = new ExtraSituation { Where = ExtraWhere.Tabs, Ready = true, TabCount = 3, Ctrl = 0xd, Update = 10 };
            Assert.That(dLag.Back(sit0xd, 0.0), Is.True);
            Assert.That(dLag.NextScan(sit0xd, open: true, blocked: false, playerActed: false, 0.0),
                Is.EqualTo(ExtraMenusDriver.ScanCancel));
            Assert.That(dLag.Leaving, Is.True, "Cancel at ctrl 0xd with 3 tabs only steps to 6; Goal.Leave must continue");
        }

        [Test]
        public void BackClearsPendingNavTapsBeforeStartingLeave()
        {
            // Lane B392 review: if an in-flight tab/row goal queued ScanConfirm and the player immediately presses Back,
            // Back must clear pending nav taps so the stale Confirm cannot fire into FFX during Goal.Leave.
            var st = AeonStats();
            st.Focus = ExtraMenusState.FocusAeonList;
            st.Ctrl = 0xd;
            var root = new VisualElement();
            using var page = new AeonsPage(root, null);
            page.RenderStaged(st, Snap(1u << 7), new Text(), classic: false);

            var cleared = new System.Collections.Generic.List<int>();
            page.ClearTapForTest = scan => cleared.Add(scan);
            page.RecordOwnedScanForTest(ExtraMenusDriver.ScanConfirm);
            page.RecordOwnedScanForTest(ExtraMenusDriver.ScanCancel);
            page.BackForTest();

            Assert.That(cleared, Has.Member(ExtraMenusDriver.ScanConfirm),
                "Back must clear any pending ScanConfirm tap from an interrupted goal");
            Assert.That(cleared, Has.No.Member(ExtraMenusDriver.ScanCancel),
                "Back must not clear Cancel taps");
        }

        [Test]
        public void AeonPreloadYieldsDuringCharacterLoadsAndLoadHold()
        {
            var settled = new Snapshot { World = new World { Level = "/map/sins/sins02/", CharactersLoading = 0 } };
            Assert.That(FFXU.Runtime.DebugTools.AeonModelCache.ShouldYield(settled, "/map/sins/sins02/", loadHoldActive: false),
                Is.False, "settled room allows preload");

            var charLoading = new Snapshot { World = new World { Level = "/map/titl/titl02/", CharactersLoading = 5 } };
            Assert.That(FFXU.Runtime.DebugTools.AeonModelCache.ShouldYield(charLoading, "/map/titl/titl02/", loadHoldActive: false),
                Is.True, "must yield while native is loading room characters");

            Assert.That(FFXU.Runtime.DebugTools.AeonModelCache.ShouldYield(settled, "/map/sins/sins02/", loadHoldActive: true),
                Is.True, "must yield while StateView3D room load hold is active");
        }

        [Test]
        public void TryAttachCachedCleansUpPendingFallbackInstantiate()
        {
            var shader = UnityEngine.Shader.Find("Universal Render Pipeline/Unlit") ?? UnityEngine.Shader.Find("Sprites/Default");
            var mat = new UnityEngine.Material(shader);
            var mesh = new UnityEngine.Mesh
            {
                vertices = new[] { new UnityEngine.Vector3(-0.5f, 0, 0), new UnityEngine.Vector3(0.5f, 0, 0), new UnityEngine.Vector3(0, 1, 0) },
                triangles = new[] { 0, 1, 2 },
            };
            mesh.RecalculateBounds();
            try
            {
                var go = new UnityEngine.GameObject("s001");
                go.AddComponent<UnityEngine.MeshFilter>().sharedMesh = mesh;
                var mr = go.AddComponent<UnityEngine.MeshRenderer>();
                mr.sharedMaterial = mat;
                var inst = new ClassicLibrary.Instance(go);
                inst.Parts.Add(new ClassicLibrary.Part(mr, mesh, default, 0, 0));
                Assert.That(FFXU.Runtime.DebugTools.AeonModelCache.RegisterForTest("s001", inst), Is.True);

                using var preview = new FFXU.Runtime.DebugTools.EnemyModelPreview(64, idle: true);
                var pending = new System.Threading.Tasks.TaskCompletionSource<ClassicLibrary.Instance?>();
                preview.SetPendingInstantiateForTest(pending.Task);
                Assert.That(preview.HasPendingInstantiateForTest, Is.True);

                Assert.That(preview.TryAttachCachedForTest("s001"), Is.True);
                Assert.That(preview.HasPendingInstantiateForTest, Is.False,
                    "borrowing a cached entry must detach any in-flight fallback instantiation task");
                pending.SetResult(null);
            }
            finally
            {
                FFXU.Runtime.DebugTools.AeonModelCache.ResetForTests();
                UnityEngine.Object.DestroyImmediate(mat);
                UnityEngine.Object.DestroyImmediate(mesh);
            }
        }

        [Test]
        public void AeonPreloadSlicesIdleFramingAcrossMultipleFrames()
        {
            // Lane B392 review: running all 8 BakeMesh framing samples in one frame caused a 42-63 ms main-thread
            // stall during startup preload. Framing an aeon with an idle clip must spread across >= IdleSamples ticks.
            var shader = UnityEngine.Shader.Find("Universal Render Pipeline/Unlit") ?? UnityEngine.Shader.Find("Sprites/Default");
            var mat = new UnityEngine.Material(shader);
            var mesh = new UnityEngine.Mesh
            {
                vertices = new[] { new UnityEngine.Vector3(-0.5f, 0, 0), new UnityEngine.Vector3(0.5f, 0, 0), new UnityEngine.Vector3(0, 1, 0) },
                triangles = new[] { 0, 1, 2 },
            };
            mesh.RecalculateBounds();
            try
            {
                var go = new UnityEngine.GameObject("s001");
                go.AddComponent<UnityEngine.MeshFilter>().sharedMesh = mesh;
                var mr = go.AddComponent<UnityEngine.MeshRenderer>();
                mr.sharedMaterial = mat;
                var inst = new ClassicLibrary.Instance(go);
                inst.Parts.Add(new ClassicLibrary.Part(mr, mesh, default, 0, 0));
                var clip = new ReserveIdle.Clip(frames: 8, bones: 0, fps: 30f, values: System.Array.Empty<float>());

                FFXU.Runtime.DebugTools.AeonModelCache.BeginBuildForTest("s001", inst, clip);
                int ticks = 0;
                while (ticks < 32)
                {
                    ticks++;
                    if (FFXU.Runtime.DebugTools.AeonModelCache.StepBuildForTest()) break;
                }
                Assert.That(FFXU.Runtime.DebugTools.AeonModelCache.HasReady("s001"), Is.True, "model staged cleanly");
                Assert.That(ticks, Is.GreaterThanOrEqualTo(FFXU.Runtime.DebugTools.EnemyModelPreview.IdleSamples + 1),
                    "idle framing must be sliced across separate frames (1 sample per tick), not run synchronously in 1 frame");
            }
            finally
            {
                FFXU.Runtime.DebugTools.AeonModelCache.ResetForTests();
                UnityEngine.Object.DestroyImmediate(mat);
                UnityEngine.Object.DestroyImmediate(mesh);
            }
        }
    }
}
