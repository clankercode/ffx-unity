#nullable enable
using System.Text;
using FFXU.Api;
using FFXU.Runtime.UI.FieldMenu;
using NUnit.Framework;
using UnityEngine.UIElements;

namespace FFXU.Tests
{
    /// <summary>
    /// Lane B151 (items-page): EditMode coverage for FXIT v1 wire decoding, <see cref="ItemsModel"/> row/bar/help/target
    /// building, Back's focus rule, <see cref="ItemsDriver"/> cursor walks and B29 guards, and <see cref="ItemsPage"/>
    /// staged rendering in both looks.
    /// </summary>
    public sealed class ItemsPageTests
    {
        private sealed class FakeText : IItemsTextResolver
        {
            public string Raw(byte[] bytes) => bytes.Length > 0 ? Encoding.UTF8.GetString(bytes) : "";
            public string Kernel(int id) => id switch
            {
                0x2000 => "Potion",
                0x2006 => "Phoenix Down",
                0x2018 => "Grenade",
                0xa000 => "Withered Bouquet",
                0xa001 => "Flint",
                0x8001 => "Sensor",
                _ => $"k{id:x4}",
            };
            public string KernelHelp(int id) => id switch
            {
                0x2000 => "Restores 200 HP to one ally.",
                0x2006 => "Revives a KO'd ally.",
                0xa000 => "A dried bouquet of flowers.",
                _ => "",
            };
            public string GearName(long record) => $"Gear{(record & 0xffff):x}";
            public string Member(int chrId) => chrId switch
            {
                0 => "Tidus",
                1 => "Yuna",
                2 => "Auron",
                8 => "Valefor",
                _ => $"#{chrId}",
            };
            public int IconOf(int itemId) => (itemId >> 12) == 2 ? (itemId & 0x0f) : -1;
        }

        private static ItemsState MakeUseState()
        {
            var s = new ItemsState
            {
                Update = 10,
                Flags = ItemsState.FlagOpen | ItemsState.FlagInputReady | ItemsState.FlagKeyItemsEnabled,
                Focus = ItemsFocus.ItemListUse,
                ListView = ItemsListView.Items,
                CtrlState = 6,
                BarCount = 4,
                BarCursor = 0,
                ListTotal = 4,
                ListRows = 2,
                ListTop = 0,
                ListVisibleRows = 10,
                ListCursor = 0,
                ListPicked = -1,
                ListColumns = 2,
                KeyItemCounter = 2,
                Help = Encoding.UTF8.GetBytes("Restores 200 HP to one ally."),
            };
            s.BarLabels[0] = Encoding.UTF8.GetBytes("Use");
            s.BarLabels[1] = Encoding.UTF8.GetBytes("Sort");
            s.BarLabels[2] = Encoding.UTF8.GetBytes("Sort Equipment");
            s.BarLabels[3] = Encoding.UTF8.GetBytes("Key Items");
            s.Items[0] = new ItemsListEntry { Id = 0x2000, Count = 5, Usable = 1 };
            s.Items[1] = new ItemsListEntry { Id = 0x2018, Count = 2, Usable = 0 };
            s.Items[2] = new ItemsListEntry { Id = 0x2006, Count = 3, Usable = 1 };
            s.Items[3] = default; // empty slot
            return s;
        }

        [Test]
        public void WireFormatRoundTripsItemsTargetsAndStrings()
        {
            var src = MakeUseState();
            src.Flags |= ItemsState.FlagTargetOpen | ItemsState.FlagTargetSingle;
            src.Focus = ItemsFocus.TargetSelect;
            src.CtrlState = 13;
            src.TargetCount = 2;
            src.TargetCursor = 1;
            src.TargetMask = 0b0010;
            src.TargetItemId = 0x2000;
            src.Targets[0] = new ItemsTargetRow { ChrId = 0, Hp = 520, MaxHp = 520, Mp = 12, MaxMp = 12 };
            src.Targets[1] = new ItemsTargetRow { ChrId = 1, Hp = 200, MaxHp = 475, Mp = 84, MaxMp = 84 };

            byte[] encoded = src.Encode();
            var dst = new ItemsState();
            Assert.That(dst.Parse(encoded, encoded.Length), Is.True);
            Assert.That(dst.Update, Is.EqualTo(src.Update));
            Assert.That(dst.Focus, Is.EqualTo(ItemsFocus.TargetSelect));
            Assert.That(dst.ListTotal, Is.EqualTo(4));
            Assert.That(dst.Items[0].Id, Is.EqualTo(0x2000));
            Assert.That(dst.Items[1].Usable, Is.EqualTo(0));
            Assert.That(dst.TargetCount, Is.EqualTo(2));
            Assert.That(dst.TargetCursor, Is.EqualTo(1));
            Assert.That(dst.IsTargetValid(0), Is.False);
            Assert.That(dst.IsTargetValid(1), Is.True);
            Assert.That(dst.Targets[1].Hp, Is.EqualTo(200u));
            Assert.That(Encoding.UTF8.GetString(dst.BarLabels[2]), Is.EqualTo("Sort Equipment"));
            Assert.That(Encoding.UTF8.GetString(dst.Help), Is.EqualTo("Restores 200 HP to one ally."));
        }

        [Test]
        public void WireFormatRejectsShortOrCorruptRecords()
        {
            byte[] good = MakeUseState().Encode();
            var dst = new ItemsState();
            Assert.That(dst.Parse(good, good.Length), Is.True);
            // Every truncation fails cleanly (header, entries or strings cut short).
            for (int n = 0; n < good.Length; n++)
                Assert.That(new ItemsState().Parse(good, n), Is.False, $"length {n}");
            Assert.That(dst.Parse(good, good.Length + 1), Is.False, "length past the buffer");
            Assert.That(dst.Parse(null!, 64), Is.False);

            var bad = (byte[])good.Clone();
            bad[0] = (byte)'X';
            Assert.That(dst.Parse(bad, bad.Length), Is.False, "magic");
            bad = (byte[])good.Clone();
            bad[4] = 2;
            Assert.That(dst.Parse(bad, bad.Length), Is.False, "version");
            bad = (byte[])good.Clone();
            bad[24] = 0xff; bad[25] = 0xff; // entry count 65535: entries run past the end
            Assert.That(dst.Parse(bad, bad.Length), Is.False, "entry count");
            bad = (byte[])good.Clone();
            bad[38] = 200; // target count clamps to 10, whose rows run past the end of this record
            Assert.That(new ItemsState().Parse(bad, bad.Length), Is.False, "target count");
        }

        [Test]
        public void ModelBuildsBarListGreyingIconsAndHelpLine()
        {
            var s = MakeUseState();
            var m = new ItemsModel();
            m.Build(s, null, new FakeText());

            Assert.That(m.Visible, Is.True);
            Assert.That(m.BarFocused, Is.False);
            Assert.That(m.ListFocused, Is.True);
            Assert.That(m.BarTabs.Count, Is.EqualTo(4));
            Assert.That(m.BarTabs[0].Label, Is.EqualTo("Use"));
            Assert.That(m.BarTabs[3].Enabled, Is.True);

            Assert.That(m.GridCells.Count, Is.EqualTo(4));
            Assert.That(m.GridCells[0].Name, Is.EqualTo("Potion"));
            Assert.That(m.GridCells[0].CountText, Is.EqualTo("×5"));
            Assert.That(m.GridCells[0].IconIndex, Is.EqualTo(0));
            Assert.That(m.GridCells[0].Greyed, Is.False);
            Assert.That(m.GridCells[0].Selected, Is.True);

            Assert.That(m.GridCells[1].Name, Is.EqualTo("Grenade"));
            Assert.That(m.GridCells[1].Greyed, Is.True);
            Assert.That(m.GridCells[3].Empty, Is.True);
            Assert.That(m.HelpLine, Is.EqualTo("Restores 200 HP to one ally."));
        }

        [Test]
        public void ModelHandlesEmptyInventoryAndEmptyKeyItems()
        {
            var s = MakeUseState();
            s.Flags &= unchecked((ushort)~ItemsState.FlagKeyItemsEnabled);
            s.KeyItemCounter = 0;
            for (int i = 0; i < 4; i++) s.Items[i] = default;

            var m = new ItemsModel();
            m.Build(s, null, new FakeText());
            Assert.That(m.EmptyMessage, Is.EqualTo("No items"));
            Assert.That(m.GridCells, Is.Empty);
            Assert.That(m.BarTabs[3].Enabled, Is.False);

            s.ListView = ItemsListView.KeyItems;
            s.Focus = ItemsFocus.KeyItems;
            s.ListTotal = 0;
            m.Build(s, null, new FakeText());
            Assert.That(m.EmptyMessage, Is.EqualTo("No key items"));
        }

        [Test]
        public void ModelBuildsKeyItemsWithDescriptionsAndFallbackHelp()
        {
            var s = MakeUseState();
            s.Focus = ItemsFocus.KeyItems;
            s.ListView = ItemsListView.KeyItems;
            s.ListTotal = 2;
            s.ListRows = 1;
            s.ListCursor = 0;
            s.Help = System.Array.Empty<byte>(); // exercise KernelHelp fallback
            s.Items[0] = new ItemsListEntry { Id = 0xa000, Count = 1, Usable = 1 };
            s.Items[1] = new ItemsListEntry { Id = 0xa001, Count = 1, Usable = 1 };

            var m = new ItemsModel();
            m.Build(s, null, new FakeText());
            Assert.That(m.GridCells.Count, Is.EqualTo(2));
            Assert.That(m.GridCells[0].Name, Is.EqualTo("Withered Bouquet"));
            Assert.That(m.GridCells[0].CountText, Is.EqualTo(""));
            Assert.That(m.GridCells[0].IconIndex, Is.EqualTo(-1));
            Assert.That(m.HelpLine, Is.EqualTo("A dried bouquet of flowers."));
        }

        [Test]
        public void ModelShowsScrollSliceForFullInventory()
        {
            var s = MakeUseState();
            s.ListTotal = 112;
            s.ListRows = 56;
            s.ListTop = 46; // last 10 row pairs (slots 92..111)
            s.ListVisibleRows = 10;
            s.ListCursor = 111;
            for (int i = 0; i < 112; i++)
                s.Items[i] = new ItemsListEntry { Id = 0x2000, Count = (byte)((i % 99) + 1), Usable = 1 };

            var m = new ItemsModel();
            m.Build(s, null, new FakeText());
            Assert.That(m.GridCells.Count, Is.EqualTo(20));
            Assert.That(m.GridCells[0].FlatIndex, Is.EqualTo(92));
            Assert.That(m.GridCells[19].FlatIndex, Is.EqualTo(111));
            Assert.That(m.GridCells[19].Selected, Is.True);
            Assert.That(m.ShowScrollBar, Is.True);
            Assert.That(m.ScrollFraction, Is.EqualTo(1f).Within(0.001f));
        }

        [Test]
        public void ModelBuildsTargetSelectWithKoAndGreying()
        {
            var s = MakeUseState();
            s.Flags |= ItemsState.FlagTargetOpen | ItemsState.FlagTargetSingle;
            s.Focus = ItemsFocus.TargetSelect;
            s.CtrlState = 13;
            s.TargetItemId = 0x2006; // Phoenix Down
            s.TargetCount = 2;
            s.TargetCursor = 1;
            s.TargetMask = 0b0010; // only row 1 (KO'd) valid
            s.Targets[0] = new ItemsTargetRow { ChrId = 0, Hp = 520, MaxHp = 520, Mp = 12, MaxMp = 12 };
            s.Targets[1] = new ItemsTargetRow { ChrId = 1, Hp = 0, MaxHp = 475, Mp = 84, MaxMp = 84 };

            var m = new ItemsModel();
            m.Build(s, null, new FakeText());
            Assert.That(m.TargetOpen, Is.True);
            Assert.That(m.TargetFocused, Is.True);
            Assert.That(m.TargetItemName, Is.EqualTo("Phoenix Down"));
            Assert.That(m.Targets.Count, Is.EqualTo(2));
            Assert.That(m.Targets[0].Valid, Is.False);
            Assert.That(m.Targets[0].Ko, Is.False);
            Assert.That(m.Targets[1].Valid, Is.True);
            Assert.That(m.Targets[1].Ko, Is.True);
            Assert.That(m.Targets[1].Selected, Is.True);
        }

        [Test]
        public void BackRuleMatchesGameFocusDepthAndLabels()
        {
            var s = MakeUseState();
            s.Focus = ItemsFocus.Bar;
            Assert.That(ItemsModel.BackPressesToClose(s), Is.EqualTo(1));
            Assert.That(ItemsModel.BackButtonLabel(s), Is.EqualTo("Close"));

            s.Focus = ItemsFocus.ItemListUse;
            Assert.That(ItemsModel.BackPressesToClose(s), Is.EqualTo(2));
            Assert.That(ItemsModel.BackButtonLabel(s), Is.EqualTo("Top Bar"));

            s.Focus = ItemsFocus.SortMenu;
            Assert.That(ItemsModel.BackPressesToClose(s), Is.EqualTo(2));
            Assert.That(ItemsModel.BackButtonLabel(s), Is.EqualTo("Top Bar"));

            s.Focus = ItemsFocus.TargetSelect;
            Assert.That(ItemsModel.BackPressesToClose(s), Is.EqualTo(3));
            Assert.That(ItemsModel.BackButtonLabel(s), Is.EqualTo("Cancel"));

            s.Focus = ItemsFocus.ItemListSort;
            s.PickCount = 0;
            Assert.That(ItemsModel.BackPressesToClose(s), Is.EqualTo(3));
            Assert.That(ItemsModel.BackButtonLabel(s), Is.EqualTo("Sort Menu"));

            s.PickCount = 1;
            Assert.That(ItemsModel.BackPressesToClose(s), Is.EqualTo(4));
            Assert.That(ItemsModel.BackButtonLabel(s), Is.EqualTo("Drop Pick"));
        }

        [Test]
        public void DriverWalksTwoColumnGridAndRespectsGreying()
        {
            var s = MakeUseState();
            s.ListCursor = 0; // row 0, col 0
            var d = new ItemsDriver();

            // Click usable item at flat 2 (row 1, col 0): Down, then stop. Confirm is a second click on that cell.
            Assert.That(d.ClickGridCell(2, s, 1.0), Is.True);
            Assert.That(d.NextScan(s, true, false, false, 1.0), Is.EqualTo(ItemsDriver.ScanDown));
            s.Update += ItemsDriver.SettleUpdates;
            s.ListCursor = 2;
            Assert.That(d.NextScan(s, true, false, false, 1.1), Is.EqualTo(0));
            Assert.That(d.Busy, Is.False);

            // Click greyed Grenade at flat 1 (row 0, col 1): Up -> Right -> stops (no Confirm!).
            s.Update += ItemsDriver.SettleUpdates;
            s.CtrlState = 6;
            s.ListCursor = 2;
            Assert.That(d.ClickGridCell(1, s, 2.5), Is.True);
            Assert.That(d.NextScan(s, true, false, false, 2.5), Is.EqualTo(ItemsDriver.ScanUp));
            s.Update += ItemsDriver.SettleUpdates;
            s.ListCursor = 0;
            Assert.That(d.NextScan(s, true, false, false, 2.6), Is.EqualTo(ItemsDriver.ScanRight));
            s.Update += ItemsDriver.SettleUpdates;
            s.ListCursor = 1;
            Assert.That(d.NextScan(s, true, false, false, 2.7), Is.EqualTo(0));
            Assert.That(d.Busy, Is.False);
        }
        [Test]
        public void DriverWalksTwoColumnGridAndRespectsGreying_OneCursorSoundPerWalk()
        {
        var rule = new CursorSoundWalkRule();
            var s = MakeUseState();
            s.ListCursor = 0; // row 0, col 0
            var d = new ItemsDriver();

            // Click usable item at flat 2 (row 1, col 0): Down, then stop. Confirm is a second click on that cell.
            Assert.That(d.ClickGridCell(2, s, 1.0), Is.True);
            Assert.That(rule.Tap(d.NextScan(s, true, false, false, 1.0, out bool q1), q1), Is.EqualTo(ItemsDriver.ScanDown));
            s.Update += ItemsDriver.SettleUpdates;
            s.ListCursor = 2;
            Assert.That(rule.Tap(d.NextScan(s, true, false, false, 1.1, out bool q2), q2), Is.EqualTo(0));
            Assert.That(d.Busy, Is.False);

            // Click greyed Grenade at flat 1 (row 0, col 1): Up -> Right -> stops (no Confirm!).
            s.Update += ItemsDriver.SettleUpdates;
            s.CtrlState = 6;
            s.ListCursor = 2;
            rule.Begin();
            Assert.That(d.ClickGridCell(1, s, 2.5), Is.True);
            Assert.That(rule.Tap(d.NextScan(s, true, false, false, 2.5, out bool q3), q3), Is.EqualTo(ItemsDriver.ScanUp));
            s.Update += ItemsDriver.SettleUpdates;
            s.ListCursor = 0;
            Assert.That(rule.Tap(d.NextScan(s, true, false, false, 2.6, out bool q4), q4), Is.EqualTo(ItemsDriver.ScanRight));
            s.Update += ItemsDriver.SettleUpdates;
            s.ListCursor = 1;
            Assert.That(rule.Tap(d.NextScan(s, true, false, false, 2.7, out bool q5), q5), Is.EqualTo(0));
            Assert.That(d.Busy, Is.False);
            rule.AssertOneCursorSoundPerWalk("ItemsPageTests.cs.DriverWalksTwoColumnGridAndRespectsGreying");
        }


        [Test]
        public void DriverPopsFromListToBarWhenClickingBarTab()
        {
            var s = MakeUseState();
            s.Focus = ItemsFocus.ItemListUse;
            s.BarCursor = 0;
            var d = new ItemsDriver();

            // Click Key Items (tab 3) from Use list: Cancel to bar, then Left (wrap 0 -> 3), then Confirm.
            Assert.That(d.ClickBarTab(3, s, 1.0), Is.True);
            Assert.That(d.NextScan(s, true, false, false, 1.0), Is.EqualTo(ItemsDriver.ScanCancel));
            s.Update += ItemsDriver.SettleUpdates;
            s.Focus = ItemsFocus.Bar;
            s.CtrlState = 53;
            Assert.That(d.NextScan(s, true, false, false, 1.2), Is.EqualTo(ItemsDriver.ScanLeft));
            s.Update += ItemsDriver.SettleUpdates;
            s.BarCursor = 3;
            Assert.That(d.NextScan(s, true, false, false, 1.3), Is.EqualTo(ItemsDriver.ScanConfirm));
            Assert.That(d.Busy, Is.False);
        }

        [Test]
        public void DriverEnforcesB29OpenAndBlockedGuards()
        {
            var s = MakeUseState();
            var d = new ItemsDriver();
            Assert.That(d.ClickGridCell(2, s, 1.0), Is.True);
            Assert.That(d.NextScan(s, itemsMenuOpen: false, blocked: false, playerActed: false, 1.0), Is.EqualTo(0));
            Assert.That(d.Busy, Is.False);

            Assert.That(d.ClickGridCell(2, s, 1.0), Is.True);
            Assert.That(d.NextScan(s, itemsMenuOpen: true, blocked: true, playerActed: false, 1.0), Is.EqualTo(0));
            Assert.That(d.Busy, Is.False);
        }

        [Test]
        public void FallbackStateWithoutNativeRecordNeverDrivesTheGame()
        {
            // Lane B29 (review): with no FXIT record the page draws the save's inventory, but it knows neither the
            // game's focus nor its cursor, so no click, wheel or Back may send a key (a Confirm would use whatever item
            // the game's real cursor is on).
            var snap = new Snapshot();
            snap.Save.Valid = true;
            snap.Save.Items.Add(new ItemStack { Slot = 0, Id = 0x2000, Count = 5 });
            snap.Save.Items.Add(new ItemStack { Slot = 3, Id = 0x2006, Count = 2 });
            var s = new ItemsState();
            ItemsPage.PopulateFallback(snap, s);
            Assert.That(s.Open, Is.True);
            Assert.That(s.InputReady, Is.False);
            Assert.That(s.Focus, Is.EqualTo(ItemsFocus.Transition));
            Assert.That(s.ListCursor, Is.EqualTo(-1));
            Assert.That(s.ListTotal, Is.EqualTo(4));

            var d = new ItemsDriver();
            Assert.That(d.ClickGridCell(0, s, 1.0), Is.False);
            Assert.That(d.ClickGridCell(3, s, 1.0), Is.False);
            for (int i = 0; i < 20; i++)
            {
                d.ClickBarTab(1, s, 1.0 + i * 0.1);
                d.RequestCancel(s, 1.0 + i * 0.1);
                d.TapOnFocus(ItemsDriver.ScanDown, s, 1.0 + i * 0.1);
                s.Update += ItemsDriver.SettleUpdates;
                Assert.That(d.NextScan(s, true, false, false, 1.0 + i * 0.1), Is.EqualTo(0));
            }

            var model = new ItemsModel();
            model.Build(s, snap, new FakeText());
            Assert.That(model.Visible, Is.True);
            Assert.That(model.ListFocused, Is.False);
            Assert.That(model.GridCells.Count, Is.EqualTo(4));
            foreach (var c in model.GridCells) Assert.That(c.Selected, Is.False);
        }

        [Test]
        public void PageRendersStagedInBothLooks()
        {
            var root = new VisualElement();
            var page = new ItemsPage(root, null);
            var s = MakeUseState();
            s.Focus = ItemsFocus.Bar;
            s.CtrlState = 53;

            page.RenderStagedForTest(s, null, new FakeText(), classic: false);
            Assert.That(page.Open, Is.True);
            Assert.That(page.ClassicClassActive, Is.False);
            Assert.That(page.BackButton.text, Is.EqualTo("Close"));
            Assert.That(page.BarButton(0).text, Is.EqualTo("▸ Use"));

            page.RenderStagedForTest(s, null, new FakeText(), classic: true);
            Assert.That(page.ClassicClassActive, Is.True);
        }

        [Test]
        public void HoverShowsItemDescriptionAndLeavingReturnsToSelected()
        {
            var root = new VisualElement();
            var page = new ItemsPage(root, null);
            var s = MakeUseState(); // slot 0 = Potion (selected), slot 2 = Phoenix Down
            page.RenderStagedForTest(s, null, new FakeText(), classic: false);

            Assert.That(page.HelpLabelForTest.text, Is.EqualTo("Restores 200 HP to one ally."));

            page.SetHoverItemForTest(2);
            Assert.That(page.HelpLabelForTest.text, Is.EqualTo("Revives a KO'd ally."));
            Assert.That(page.Driver.Busy, Is.False);

            page.ClearHoverItemForTest();
            Assert.That(page.HelpLabelForTest.text, Is.EqualTo("Restores 200 HP to one ally."));
        }

        [Test]
        public void HoverClearsOnClickAndCloseRestoringSelectedHelp()
        {
            var root = new VisualElement();
            var page = new ItemsPage(root, null);
            var s = MakeUseState(); // slot 0 = Potion (selected), slot 2 = Phoenix Down
            page.RenderStagedForTest(s, null, new FakeText(), classic: false);

            page.SetHoverItemForTest(2);
            Assert.That(page.HelpLabelForTest.text, Is.EqualTo("Revives a KO'd ally."));

            page.ClickGridCellForTest(0);
            Assert.That(page.HoveredFlatIndexForTest, Is.EqualTo(-1), "clicking an item cell must clear hover");
            Assert.That(page.HelpLabelForTest.text, Is.EqualTo("Restores 200 HP to one ally."));

            page.SetHoverItemForTest(2);
            page.ClickBarTabForTest(0);
            Assert.That(page.HoveredFlatIndexForTest, Is.EqualTo(-1), "clicking a bar tab must clear hover");
            Assert.That(page.HelpLabelForTest.text, Is.EqualTo("Restores 200 HP to one ally."));

            page.SetHoverItemForTest(2);
            page.Show(false);
            Assert.That(page.HoveredFlatIndexForTest, Is.EqualTo(-1), "closing Items page must clear hover");
        }
    }

    /// <summary>AMF audit UI-5: a grid or sort click confirms only the cell the cursor is already on.</summary>
    public sealed class ItemsDriverTests
    {
        private static ItemsState Open(ItemsFocus focus, int cursor)
        {
            var s = new ItemsState
            {
                Update = 10,
                Flags = ItemsState.FlagOpen | ItemsState.FlagInputReady,
                Focus = focus,
                ListTotal = 4,
                ListCursor = cursor,
                ListColumns = 2,
                ListVisibleRows = 10,
            };
            s.Items[0] = new ItemsListEntry { Id = 0x2000, Count = 1, Usable = 1 };
            s.Items[1] = new ItemsListEntry { Id = 0x2006, Count = 1, Usable = 1 };
            s.Items[2] = new ItemsListEntry { Id = 0x2001, Count = 1, Usable = 1 };
            return s;
        }

        [Test]
        public void AClickOnAnotherCellMovesAndASecondClickConfirms()
        {
            var s = Open(ItemsFocus.ItemListUse, 0);
            var d = new ItemsDriver();
            Assert.That(d.ClickGridCell(2, s, 1.0), Is.True);
            Assert.That(d.NextScan(s, true, false, false, 1.0), Is.EqualTo(ItemsDriver.ScanDown));
            s.Update += ItemsDriver.SettleUpdates;
            s.ListCursor = 2;
            Assert.That(d.NextScan(s, true, false, false, 1.1), Is.EqualTo(0), "arrival does not use the item");
            Assert.That(d.Busy, Is.False);

            Assert.That(d.ClickGridCell(2, s, 1.3), Is.True);
            s.Update += ItemsDriver.SettleUpdates;
            Assert.That(d.NextScan(s, true, false, false, 1.3), Is.EqualTo(ItemsDriver.ScanConfirm));
        }

        [Test]
        public void ASortClickOnAnotherCellDoesNotStartASwap()
        {
            var s = Open(ItemsFocus.ItemListSort, 0);
            var d = new ItemsDriver();
            Assert.That(d.ClickGridCell(1, s, 1.0), Is.True);
            int step = d.NextScan(s, true, false, false, 1.0);
            Assert.That(step, Is.Not.EqualTo(ItemsDriver.ScanConfirm));
            Assert.That(step, Is.Not.EqualTo(0));
            s.Update += ItemsDriver.SettleUpdates;
            s.ListCursor = 1;
            Assert.That(d.NextScan(s, true, false, false, 1.1), Is.EqualTo(0));
            Assert.That(d.Busy, Is.False);

            var gear = Open(ItemsFocus.GearListSort, 0);
            var gearDriver = new ItemsDriver();
            Assert.That(gearDriver.ClickGearRow(2, gear, 2.0), Is.True);
            Assert.That(gearDriver.NextScan(gear, true, false, false, 2.0), Is.Not.EqualTo(ItemsDriver.ScanConfirm));
            gear.Update += ItemsDriver.SettleUpdates;
            gear.ListCursor = 2;
            Assert.That(gearDriver.NextScan(gear, true, false, false, 2.1), Is.EqualTo(0),
                "gear sort arrival does not pick the piece up");
        }
    }
}
