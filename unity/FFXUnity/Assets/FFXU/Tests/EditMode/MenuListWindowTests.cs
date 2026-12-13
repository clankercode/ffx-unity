#nullable enable
using System.Collections.Generic;
using FFXU.Api;
using FFXU.Runtime.UI.FieldMenu;
using NUnit.Framework;
using UnityEngine.UIElements;

namespace FFXU.Tests.EditMode
{
    public sealed class MenuListWindowTests
    {
        [Test]
        public void ComputeHandlesEmptyShortAndTwoColumnScroll()
        {
            var empty = ListWindow.Compute(0, 2, 6, 0, -1);
            Assert.That(empty.TotalLines, Is.EqualTo(0));
            Assert.That(empty.CanScroll, Is.False);
            Assert.That(empty.ItemCount, Is.EqualTo(0));
            Assert.That(empty.LineRangeText(), Is.EqualTo(""));
            Assert.That(empty.ItemRangeText(), Is.EqualTo(""));

            var fits = ListWindow.Compute(10, 2, 6, 0, 3);
            Assert.That(fits.TotalLines, Is.EqualTo(5));
            Assert.That(fits.CanScroll, Is.False);
            Assert.That(fits.FirstLine, Is.EqualTo(0));
            Assert.That(fits.ItemCount, Is.EqualTo(10));

            // 17 items in 2 columns = 9 lines; 4 visible lines; cursor on item 15 (line 7) shifts window to 4..7.
            var scrolled = ListWindow.Compute(17, 2, 4, 0, 15, pinCursor: true);
            Assert.That(scrolled.TotalLines, Is.EqualTo(9));
            Assert.That(scrolled.CanScroll, Is.True);
            Assert.That(scrolled.FirstLine, Is.EqualTo(4));
            Assert.That(scrolled.FirstItem, Is.EqualTo(8));
            Assert.That(scrolled.ItemCount, Is.EqualTo(8));
            Assert.That(scrolled.MaxFirstLine, Is.EqualTo(5));
            Assert.That(scrolled.LineRangeText(), Is.EqualTo("5–8 / 9"));
            Assert.That(scrolled.ItemRangeText(), Is.EqualTo("9–16 / 17"));

            // Cursor on last odd item 16 (line 8) shifts window to 5..8, leaving 7 items (10..16).
            var tail = ListWindow.Compute(17, 2, 4, 4, 16, pinCursor: true);
            Assert.That(tail.FirstLine, Is.EqualTo(5));
            Assert.That(tail.FirstItem, Is.EqualTo(10));
            Assert.That(tail.ItemCount, Is.EqualTo(7));
            Assert.That(tail.ScrollFraction, Is.EqualTo(1f).Within(1e-5f));

            // Manual scroll override (pinCursor: false) stays at preferredFirstLine even if cursor is outside.
            var overrideWin = ListWindow.Compute(17, 2, 4, 2, 16, pinCursor: false);
            Assert.That(overrideWin.FirstLine, Is.EqualTo(2));
            Assert.That(overrideWin.FirstItem, Is.EqualTo(4));
        }

        [Test]
        public void StepPointerAndFitLinesClampCleanly()
        {
            Assert.That(ListWindow.Step(0, -3, 10, 5), Is.EqualTo(0));
            Assert.That(ListWindow.Step(0, 3, 10, 5), Is.EqualTo(3));
            Assert.That(ListWindow.Step(3, 10, 10, 5), Is.EqualTo(5));

            Assert.That(ListWindow.LineFromPointerFraction(0f, 10, 5), Is.EqualTo(0));
            Assert.That(ListWindow.LineFromPointerFraction(0.5f, 10, 5), Is.EqualTo(2).Or.EqualTo(3));
            Assert.That(ListWindow.LineFromPointerFraction(1f, 10, 5), Is.EqualTo(5));
            Assert.That(ListWindow.LineFromPointerFraction(0.5f, 4, 5), Is.EqualTo(0));

            Assert.That(ListWindow.FitLines(260f, 52f, 1, 16), Is.EqualTo(5));
            Assert.That(ListWindow.FitLines(20f, 52f, 1, 16), Is.EqualTo(1));
            Assert.That(ListWindow.FitLines(2000f, 52f, 1, 10), Is.EqualTo(10));
            Assert.That(ListWindow.FitLines(float.NaN, 52f, 2, 10), Is.EqualTo(2));
        }

        [Test]
        public void AbilitiesModelWindowsTenAeonTargetsAroundCursor()
        {
            var state = new AbilitiesState
            {
                Flags = AbilitiesState.FlagOpen | AbilitiesState.FlagTargetOpen
                    | AbilitiesState.FlagSingleTarget | AbilitiesState.FlagAeons,
                Chr = 1,
                TargetCount = 10,
                TargetMask = 0x3ff,
                TargetCursor = 0,
            };
            for (int i = 0; i < 10; i++) state.Summons[i] = (byte)(8 + i);

            var model = new AbilitiesModel { TargetFitLines = 5 };
            var text = new FakeAbilitiesText();

            // Cursor at 0 -> targets 0..4 visible.
            model.Build(state, null, text);
            Assert.That(model.TargetTotal, Is.EqualTo(10));
            Assert.That(model.TargetWindow.CanScroll, Is.True);
            Assert.That(model.Targets.Count, Is.EqualTo(5));
            Assert.That(model.Targets[0].Row, Is.EqualTo(0));
            Assert.That(model.Targets[4].Row, Is.EqualTo(4));
            Assert.That(model.TargetScrollText, Is.EqualTo("1–5 / 10"));

            // Cursor moves down to aeon 7 (past 5!) -> window slides to 3..7.
            state.TargetCursor = 7;
            model.Build(state, null, text);
            Assert.That(model.Targets.Count, Is.EqualTo(5));
            Assert.That(model.Targets[0].Row, Is.EqualTo(3));
            Assert.That(model.Targets[4].Row, Is.EqualTo(7));
            Assert.That(model.Targets[4].Selected, Is.True);
            Assert.That(model.TargetScrollText, Is.EqualTo("4–8 / 10"));

            // Cursor reaches aeon 9 (last) -> window shows 5..9.
            state.TargetCursor = 9;
            model.Build(state, null, text);
            Assert.That(model.Targets[0].Row, Is.EqualTo(5));
            Assert.That(model.Targets[4].Row, Is.EqualTo(9));
            Assert.That(model.Targets[4].Selected, Is.True);
            Assert.That(model.TargetScrollText, Is.EqualTo("6–10 / 10"));

            // Scrollbar seek override to top shows 0..4 even while cursor stays at 9.
            model.Build(state, null, text, targetScrollOverride: 0);
            Assert.That(model.Targets[0].Row, Is.EqualTo(0));
            Assert.That(model.Targets[4].Row, Is.EqualTo(4));
        }

        [Test]
        public void ItemsModelWindowsTenAeonTargetsAndTwoColGrid()
        {
            var state = new ItemsState
            {
                Flags = ItemsState.FlagOpen | ItemsState.FlagInputReady | ItemsState.FlagTargetOpen
                    | ItemsState.FlagTargetSingle | ItemsState.FlagTargetAeons,
                Focus = ItemsFocus.TargetSelect,
                ListView = ItemsListView.Items,
                ListTotal = 24,
                ListRows = 12,
                ListTop = 0,
                ListVisibleRows = 10,
                ListCursor = 0,
                TargetCount = 10,
                TargetMask = 0x3ff,
                TargetCursor = 8,
            };
            for (int i = 0; i < 24; i++)
                state.Items[i] = new ItemsListEntry { Id = (ushort)(0x2000 + i), Count = 3, Usable = 1 };
            for (int i = 0; i < 10; i++)
                state.Targets[i] = new ItemsTargetRow { ChrId = (byte)(8 + i), Hp = 1000, MaxHp = 1000, Mp = 100, MaxMp = 100 };

            var model = new ItemsModel { TargetFitLines = 5, FitTwoColLines = 6 };
            var text = new FakeItemsText();
            model.Build(state, null, text);

            Assert.That(model.TargetTotal, Is.EqualTo(10));
            Assert.That(model.TargetWindow.CanScroll, Is.True);
            Assert.That(model.Targets.Count, Is.EqualTo(5));
            Assert.That(model.Targets[0].RowIndex, Is.EqualTo(4));
            Assert.That(model.Targets[4].RowIndex, Is.EqualTo(8));
            Assert.That(model.Targets[4].Selected, Is.True);
            Assert.That(model.TargetScrollText, Is.EqualTo("5–9 / 10"));
            Assert.That(model.GridCells.Count, Is.EqualTo(12));
            Assert.That(model.ShowScrollBar, Is.True);

            // Multi-target aeons list supports manual scroll override.
            state.Flags = (ushort)(state.Flags & ~ItemsState.FlagTargetSingle);
            model.Build(state, null, text, targetScrollOverride: 5);
            Assert.That(model.Targets[0].RowIndex, Is.EqualTo(5));
            Assert.That(model.Targets[4].RowIndex, Is.EqualTo(9));
        }

        [Test]
        public void EquipmentModelUsesSharedListWindowWithFitRows()
        {
            var state = new EquipmentState
            {
                Flags = EquipmentState.FlagOpen | EquipmentState.FlagListOpen,
                CurrentPlayer = 0,
                PlayerCount = 1,
                AltMode = 0,
                ListCursor = 9,
                ListFirst = 0,
                ListCount = 12,
            };
            state.Players[0] = 0;
            for (int i = 0; i < 12; i++)
                state.Entries.Add(new EquipmentGear { SlotId = (ushort)i, EntryFlags = EquipmentGear.FlagValid });

            var model = new EquipmentModel { FitRows = 5 };
            model.Build(state, new FakeEquipText());
            Assert.That(model.ListWindow.CanScroll, Is.True);
            Assert.That(model.VisibleRows.Count, Is.EqualTo(5));
            Assert.That(model.WindowBase, Is.EqualTo(5));
            Assert.That(model.VisibleRows[4].GameIndex, Is.EqualTo(9));
            Assert.That(model.VisibleRows[4].IsCursor, Is.True);
            Assert.That(model.AboveCount, Is.EqualTo(5));
            Assert.That(model.BelowCount, Is.EqualTo(2));

            // Scrollbar / wheel override to line 1 shows rows 1..5.
            model.Build(state, new FakeEquipText(), scrollOffset: 1);
            Assert.That(model.WindowBase, Is.EqualTo(1));
            Assert.That(model.VisibleRows[0].GameIndex, Is.EqualTo(1));
            Assert.That(model.VisibleRows[4].GameIndex, Is.EqualTo(5));
        }

        [Test]
        public void OverdriveAndStatusSubPageUseSharedWindowing()
        {
            var root = new VisualElement();
            var od = new OverdrivePage(root, null);
            od.SetFitLinesForTest(modeLines: 4, techLines: 4);

            var odState = new OverdriveMenuState
            {
                Flags = OverdriveMenuState.FlagOpen | OverdriveMenuState.FlagInputReady,
                ChrId = 0,
                Focus = OverdriveFocus.ModesList,
                BarCursor = 1,
                ModeCount = 17,
                LearnedModeCount = 17,
                ListCursor = 16,
            };
            for (int i = 0; i < 17; i++)
                odState.Modes[i] = new OverdriveModeRecord { ModeId = (byte)i, Flags = OverdriveModeRecord.FlagLearned, GameListIndex = (sbyte)i };

            var text = new FakeSoText();
            od.RenderStagedForTest(odState, null, text, classic: false);
            Assert.That(od.WindowForTest.CanScroll, Is.True);
            Assert.That(od.WindowForTest.FirstLine, Is.EqualTo(5), "cursor on mode 16 (line 8) pins 4-line window to 5..8");
            Assert.That(od.WindowForTest.ItemCount, Is.EqualTo(7));

            od.SeekForTest(0);
            od.RenderStagedForTest(odState, null, text, classic: false);
            Assert.That(od.WindowForTest.FirstLine, Is.EqualTo(0));

            // Status Learned Abilities sub-page: 20 commands, 4 visible lines (8 cells).
            var st = new StatusPage(root, null);
            st.SetSubFitLinesForTest(4);
            var stState = new StatusPageState
            {
                Flags = StatusPageState.FlagOpen | StatusPageState.FlagInputReady | StatusPageState.FlagInSubPage,
                ChrId = 0,
                SubPage = 0,
                SubCommandCount = 20,
            };
            for (int i = 0; i < 20; i++) stState.SubCommands[i] = (ushort)(0x3000 + i);
            st.RenderStagedForTest(stState, null, text, classic: false);
            Assert.That(st.SubWindowForTest.CanScroll, Is.True);
            Assert.That(st.SubWindowForTest.FirstLine, Is.EqualTo(0));
            Assert.That(st.SubWindowForTest.ItemCount, Is.EqualTo(8));

            st.ScrollSubForTest(3);
            st.RenderStagedForTest(stState, null, text, classic: false);
            Assert.That(st.SubWindowForTest.FirstLine, Is.EqualTo(3));
            Assert.That(st.SubWindowForTest.FirstItem, Is.EqualTo(6));
        }

        [Test]
        public void FieldMenuPageWindowsLongConfigListAndKeepsBaseInSync()
        {
            var root = new VisualElement();
            var page = new TestLongPage(root);
            page.Show(true);
            page.SetFitLinesForTest(5);

            page.Built.Clear("Configuration");
            for (int i = 0; i < 14; i++)
            {
                page.Built.Values.Add($"Option {i}");
                page.Built.Enabled.Add(true);
            }
            page.Built.Active = 11;
            page.PresentBuilt();

            Assert.That(page.WindowForTest.CanScroll, Is.True);
            Assert.That(page.WindowForTest.FirstLine, Is.EqualTo(7));
            Assert.That(page.Rows!.ShownRows, Is.EqualTo(5));
            Assert.That(page.Rows.Base, Is.EqualTo(7));
            Assert.That(page.Rows.RowText(0), Is.EqualTo("Option 7"));
            Assert.That(page.Rows.RowText(4), Is.EqualTo("Option 11"));

            // Scroll visually to top: Base becomes 0, AbsoluteCursor stays 11 so clicking row 2 still walks from 11 -> 2.
            page.SeekForTest(0);
            Assert.That(page.WindowForTest.FirstLine, Is.EqualTo(0));
            Assert.That(page.Rows.Base, Is.EqualTo(0));
            Assert.That(page.Rows.RowText(2), Is.EqualTo("Option 2"));
            page.Rows.Select(2, confirm: true);
            Assert.That(page.Rows.Pending, Is.EqualTo(2));
        }

        [Test]
        public void MenuLayoutNavFollowsVisualTwoColGridAndSparseColumns()
        {
            // Exact owner bug report 2026-12-13_1745_bika01:
            // Stoic (row 0, col 0, game 0), Comrade (row 1, col 0, game 1), Slayer (row 4, col 0, game 2).
            MenuNavSlot[] bika =
            {
                new MenuNavSlot(0, 0f, 0f), // Stoic
                new MenuNavSlot(1, 0f, 1f), // Comrade
                new MenuNavSlot(2, 0f, 4f), // Slayer
            };
            Assert.That(MenuLayoutNav.FindTarget(bika, 0, MenuNavDirection.Down), Is.EqualTo(1), "Stoic Down -> Comrade");
            Assert.That(MenuLayoutNav.FindTarget(bika, 1, MenuNavDirection.Down), Is.EqualTo(2), "Comrade Down -> Slayer");
            Assert.That(MenuLayoutNav.FindTarget(bika, 2, MenuNavDirection.Down), Is.EqualTo(-1), "Slayer Down -> none");
            Assert.That(MenuLayoutNav.FindTarget(bika, 2, MenuNavDirection.Up), Is.EqualTo(1), "Slayer Up -> Comrade");
            Assert.That(MenuLayoutNav.FindTarget(bika, 1, MenuNavDirection.Up), Is.EqualTo(0), "Comrade Up -> Stoic");
            Assert.That(MenuLayoutNav.FindTarget(bika, 0, MenuNavDirection.Right), Is.EqualTo(-1), "Stoic Right -> none in right column");
            Assert.That(MenuLayoutNav.FindTarget(bika, 0, MenuNavDirection.Left), Is.EqualTo(-1), "Stoic Left -> none");

            // Sparse two-column layout with learned entries in both columns:
            // Col 0: Stoic (0,0)->g0, Comrade (0,1)->g1, Slayer (0,4)->g3, Loner (0,8)->g5
            // Col 1: Healer (1,1)->g2, Victor (1,5)->g4
            MenuNavSlot[] sparse =
            {
                new MenuNavSlot(0, 0f, 0f),
                new MenuNavSlot(1, 0f, 1f),
                new MenuNavSlot(2, 1f, 1f),
                new MenuNavSlot(3, 0f, 4f),
                new MenuNavSlot(4, 1f, 5f),
                new MenuNavSlot(5, 0f, 8f),
            };
            // Vertical traversal stays in its own column when a same-column entry exists.
            Assert.That(MenuLayoutNav.FindTarget(sparse, 1, MenuNavDirection.Down), Is.EqualTo(3), "Comrade Down -> Slayer (same col)");
            Assert.That(MenuLayoutNav.FindTarget(sparse, 3, MenuNavDirection.Down), Is.EqualTo(5), "Slayer Down -> Loner (same col, skips col 1 Victor)");
            Assert.That(MenuLayoutNav.FindTarget(sparse, 2, MenuNavDirection.Down), Is.EqualTo(4), "Healer Down -> Victor (same col)");
            // When nothing lies below in the same column, Down falls back to the nearest entry below.
            Assert.That(MenuLayoutNav.FindTarget(sparse, 4, MenuNavDirection.Down), Is.EqualTo(5), "Victor Down -> Loner (fallback)");
            // Horizontal traversal hops cleanly into the adjacent column, preferring same row then nearest row.
            Assert.That(MenuLayoutNav.FindTarget(sparse, 1, MenuNavDirection.Right), Is.EqualTo(2), "Comrade Right -> Healer (same row)");
            Assert.That(MenuLayoutNav.FindTarget(sparse, 0, MenuNavDirection.Right), Is.EqualTo(2), "Stoic Right -> Healer (nearest in right col)");
            Assert.That(MenuLayoutNav.FindTarget(sparse, 3, MenuNavDirection.Right), Is.EqualTo(4), "Slayer Right -> Victor (nearest in right col)");
            Assert.That(MenuLayoutNav.FindTarget(sparse, 4, MenuNavDirection.Left), Is.EqualTo(3), "Victor Left -> Slayer (nearest in left col)");
        }

        [Test]
        public void MenuLayoutNavRepeatFiresOnPressRepeatsAfterDelayAndResetsOnRelease()
        {
            var rep = default(MenuNavRepeat);
            Assert.That(MenuLayoutNav.StepRepeat(ref rep, MenuNavDirection.Down, 1.0), Is.EqualTo(MenuNavDirection.Down));
            Assert.That(MenuLayoutNav.StepRepeat(ref rep, MenuNavDirection.Down, 1.1), Is.EqualTo(MenuNavDirection.None));
            Assert.That(MenuLayoutNav.StepRepeat(ref rep, MenuNavDirection.Down, 1.31), Is.EqualTo(MenuNavDirection.Down));
            Assert.That(MenuLayoutNav.StepRepeat(ref rep, MenuNavDirection.Down, 1.35), Is.EqualTo(MenuNavDirection.None));
            Assert.That(MenuLayoutNav.StepRepeat(ref rep, MenuNavDirection.Down, 1.43), Is.EqualTo(MenuNavDirection.Down));
            // Direction change fires immediately.
            Assert.That(MenuLayoutNav.StepRepeat(ref rep, MenuNavDirection.Up, 1.44), Is.EqualTo(MenuNavDirection.Up));
            // Release resets so the next press fires immediately.
            Assert.That(MenuLayoutNav.StepRepeat(ref rep, MenuNavDirection.None, 1.45), Is.EqualTo(MenuNavDirection.None));
            Assert.That(MenuLayoutNav.StepRepeat(ref rep, MenuNavDirection.Up, 1.46), Is.EqualTo(MenuNavDirection.Up));
        }

        private sealed class TestLongPage : FieldMenuPage
        {
            public override int Bit => 10;
            public override string Title => "Configuration";
            internal TestLongPage(VisualElement safe) : base(safe, null) { }
            internal override void Build(Snapshot s, IFieldMenuText text, FieldMenuRows rows) { }
        }

        private sealed class FakeAbilitiesText : IAbilitiesText
        {
            public string Kernel(int id, string fallback) => fallback;
            public string KernelHelp(int id) => "";
            public string Raw(byte[] bytes, int length) => "";
            public string Member(int chr) => $"Aeon{chr}";
        }

        private sealed class FakeItemsText : IItemsTextResolver
        {
            public string Raw(byte[] bytes) => "";
            public string Kernel(int id) => $"Item{id:x}";
            public string KernelHelp(int id) => "";
            public string GearName(long record) => $"Gear{record}";
            public string Member(int chrId) => $"Aeon{chrId}";
            public int IconOf(int itemId) => -1;
        }

        private sealed class FakeEquipText : IEquipmentTextResolver
        {
            public string Kernel(int id) => $"Ab{id:x}";
            public string GearName(long record) => $"Gear{record}";
            public string Member(int index) => $"Chr{index}";
            public string Raw(byte[] bytes) => "";
        }

        private sealed class FakeSoText : IStatusOverdriveText
        {
            public string Raw(byte[] bytes) => "";
            public string KernelName(int id) => $"Cmd{id:x}";
            public string KernelHelp(int id) => "";
            public string Member(Snapshot? s, int index) => $"Chr{index}";
            public string GearName(uint gearNameRec) => "";
        }
    }
}
