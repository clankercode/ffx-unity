#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using FFXU.Runtime;
using FFXU.Runtime.EquipmentMarks;
using FFXU.Runtime.UI;
using FFXU.Runtime.UI.Battle;
using FFXU.Runtime.UI.FieldMenu;
using FFXU.Runtime.UI.Shop;
using NUnit.Framework;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace FFXU.Tests
{
    /// <summary>
    /// Lane B391 (equip-marks): EditMode tests covering:
    /// - mark cycling (none -> for sale -> favourite -> none)
    /// - persistence across save/reload and save isolation
    /// - list re-order survival (including duplicate identical pieces)
    /// - EquipmentPage row toggle &amp; footer hint
    /// - Shop Sell All Marked (skips worn, unsellable, unmarked, and favourites; sells one by one via game inputs)
    /// - Shop Favourite protection (asks first, sends zero inputs on No, sells via driver on Yes)
    /// - Shop &amp; Battle Weapon/Armour favourites-first ordering with game-cursor mapping
    /// - Battle Results GearRowParts mark glyphs
    /// - FfxuKeys rebindable EquipMark (default Z, pad West, no conflict with Gameplay Square)
    /// </summary>
    public sealed class EquipmentMarksTests
    {
        private sealed class FakeEquipText : IEquipmentTextResolver
        {
            public string Kernel(int id) => $"Ability {id:x4}";
            public string GearName(long record) => $"Gear {record & 0xffff}";
            public string Member(int index) => index switch { 0 => "Tidus", 1 => "Yuna", 2 => "Auron", _ => $"M{index}" };
            public string Raw(byte[] bytes) => Encoding.UTF8.GetString(bytes);
        }

        private sealed class FakeShopText : IShopTextResolver
        {
            public string Kernel(int id) => $"Item {id:x4}";
            public string KernelHelp(int id) => $"Help {id:x4}";
            public string GearName(long record) => $"Gear {record & 0xffff}";
            public string Member(int index) => index switch { 0 => "Tidus", 1 => "Yuna", 2 => "Auron", _ => $"M{index}" };
            public string Raw(byte[] bytes) => Encoding.UTF8.GetString(bytes);
        }

        private static GearIdentity Id(ushort slot, ushort nameId, byte owner, bool armor, byte slots,
            ushort a0 = 0xffff, ushort a1 = 0xffff, ushort a2 = 0xffff, ushort a3 = 0xffff) =>
            new GearIdentity(slot, new GearFingerprint(nameId, owner, armor, slots, a0, a1, a2, a3));

        private static ShopEntry MakeShopGear(ushort slot, ushort nameId, byte owner, bool armor, int price,
            bool sellable, bool equipped, byte slots, ushort a0 = 0xffff, ushort a1 = 0xffff)
        {
            byte flags = ShopEntry.FlagIsGear;
            if (armor) flags |= ShopEntry.FlagIsArmor;
            if (sellable) flags |= ShopEntry.FlagSellable;
            if (equipped) flags |= ShopEntry.FlagEquipped;
            return new ShopEntry
            {
                Id = (ushort)(0x5000 + slot),
                Flags = flags,
                Price = price,
                GearNameRec = nameId | ((uint)owner << 16) | 0x8000_0000u,
                OwnerChr = owner,
                EquippedBy = equipped ? owner : (byte)0xff,
                Slots = slots,
                Ability0 = a0,
                Ability1 = a1,
                Ability2 = 0xff,
                Ability3 = 0xff,
            };
        }

        [Test]
        public void MarksCyclePersistAcrossReloadAndIsolatePerSave()
        {
            string dir = Path.Combine(Path.GetTempPath(), "ffxu-marks-" + Guid.NewGuid().ToString("N"));
            try
            {
                var store = new EquipmentMarksStore(dir);
                store.SetSaveIdentity("classic-ffx_001");

                var sword = Id(3, 101, 0, false, 2, 0x8001, 0xffff);
                var shield = Id(7, 202, 0, true, 3, 0x8002, 0x8003);

                Assert.That(store.GetMark(in sword), Is.EqualTo(EquipmentMark.None));
                Assert.That(store.CycleMark(in sword), Is.EqualTo(EquipmentMark.ForSale));
                Assert.That(store.CycleMark(in sword), Is.EqualTo(EquipmentMark.Favourite));
                Assert.That(store.CycleMark(in sword), Is.EqualTo(EquipmentMark.None));

                Assert.That(store.SetMark(in sword, EquipmentMark.ForSale), Is.EqualTo(EquipmentMark.ForSale));
                Assert.That(store.SetMark(in shield, EquipmentMark.Favourite), Is.EqualTo(EquipmentMark.Favourite));
                Assert.That(File.Exists(store.FilePathForKey("classic-ffx_001")), Is.True, "marks persisted beside saves");

                // Simulate full restart / reload with a fresh store instance.
                var reloaded = new EquipmentMarksStore(dir);
                reloaded.SetSaveIdentity("classic-ffx_001");
                Assert.That(reloaded.GetMark(in sword), Is.EqualTo(EquipmentMark.ForSale), "ForSale survives reload");
                Assert.That(reloaded.GetMark(in shield), Is.EqualTo(EquipmentMark.Favourite), "Favourite survives reload");

                // Different save key is completely isolated.
                reloaded.SetSaveIdentity("classic-ffx_002");
                Assert.That(reloaded.GetMark(in sword), Is.EqualTo(EquipmentMark.None), "other save has no marks");
                Assert.That(reloaded.GetMark(in shield), Is.EqualTo(EquipmentMark.None));

                // SaveCopyTo copies marks to a newly written quick save.
                reloaded.SetSaveIdentity("classic-ffx_001");
                reloaded.SaveCopyTo("quick-abc123", switchActive: false);
                var quick = new EquipmentMarksStore(dir);
                quick.SetSaveIdentity("quick-abc123");
                Assert.That(quick.GetMark(in sword), Is.EqualTo(EquipmentMark.ForSale));
                Assert.That(quick.GetMark(in shield), Is.EqualTo(EquipmentMark.Favourite));
            }
            finally
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
        }

        [Test]
        public void MarksSurviveListReorderAndDuplicateIdenticalPieces()
        {
            string dir = Path.Combine(Path.GetTempPath(), "ffxu-marks-reorder-" + Guid.NewGuid().ToString("N"));
            try
            {
                var store = new EquipmentMarksStore(dir);
                store.SetSaveIdentity("dev-15");

                // Two identical Longswords (slots 4 and 9) + one distinct Capture blade (slot 6).
                var dupA = Id(4, 105, 0, false, 2, 0x8001);
                var cap = Id(6, 108, 0, false, 3, 0x8010, 0x8011);
                var dupB = Id(9, 105, 0, false, 2, 0x8001);

                store.SetMark(in dupA, EquipmentMark.ForSale);
                store.SetMark(in cap, EquipmentMark.Favourite);

                // Earlier slots 0..2 sold -> remaining pieces shift down to slots 1, 3, 6 (order also shuffled).
                var reordered = new List<GearIdentity>
                {
                    Id(1, 105, 0, false, 2, 0x8001), // shifted dupA
                    Id(3, 108, 0, false, 3, 0x8010, 0x8011), // shifted cap
                    Id(6, 105, 0, false, 2, 0x8001), // shifted dupB
                };

                Assert.That(store.Reconcile(reordered, fullInventory: true), Is.True, "reconcile migrates shifted slots");
                Assert.That(store.GetMark(reordered[1]), Is.EqualTo(EquipmentMark.Favourite), "favourite migrated to slot 3");
                // Exactly one of the two identical Longswords keeps the ForSale mark (closest to original slot 4 -> slot 6 or 1; distance |6-4|=2 < |1-4|=3).
                int saleCount = (store.GetMark(reordered[0]) == EquipmentMark.ForSale ? 1 : 0)
                    + (store.GetMark(reordered[2]) == EquipmentMark.ForSale ? 1 : 0);
                Assert.That(saleCount, Is.EqualTo(1), "duplicate identical gear keeps exactly one ForSale mark");

                // Reload from disk verifies migrated slots were persisted.
                var fresh = new EquipmentMarksStore(dir);
                fresh.SetSaveIdentity("dev-15");
                Assert.That(fresh.GetMark(reordered[1]), Is.EqualTo(EquipmentMark.Favourite));

                // Removing cap from full inventory prunes its mark cleanly.
                reordered.RemoveAt(1);
                Assert.That(fresh.Reconcile(reordered, fullInventory: true), Is.True);
                fresh.CountMarks(out int sale, out int fav);
                Assert.That(sale, Is.EqualTo(1));
                Assert.That(fav, Is.EqualTo(0), "sold favourite pruned on full inventory reconcile");
            }
            finally
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
        }

        [Test]
        public void SellAllMarkedSkipsWornUnsellableAndFavouritesAndDrivesGameInputs()
        {
            var store = EquipmentMarksStore.Current;
            store.SetSaveIdentity("test-shop-sellall");

            // Build a weapon shop Sell list with 5 pieces:
            // 0: Worn weapon marked ForSale -> MUST BE SKIPPED (worn)
            // 1: Eligible ForSale weapon (price 500) -> MUST BE SOLD
            // 2: Favourite weapon (price 2000) -> MUST BE SKIPPED (favourite)
            // 3: Unmarked weapon (price 300) -> MUST BE SKIPPED (unmarked)
            // 4: Eligible ForSale armour (price 750) -> MUST BE SOLD
            // 5: Unsellable celestial marked ForSale (price 0, sellable=false) -> MUST BE SKIPPED
            var s = new ShopState
            {
                Flags = ShopState.FlagOpen | ShopState.FlagWeaponShop | ShopState.FlagReady | ShopState.FlagInputReady,
                Update = 10,
                Page = ShopPage.SellList,
                ActiveTab = 1,
                ListCursor = 0,
                ListVisible = 9,
                ListColumns = 1,
                Gil = 1000,
                EquipUsed = 6,
                EquipMax = 200,
            };
            s.Sell.Add(MakeShopGear(0, 100, 0, false, 400, sellable: false, equipped: true, 2, 0x8001));
            s.Sell.Add(MakeShopGear(1, 101, 0, false, 500, sellable: true, equipped: false, 2, 0x8002));
            s.Sell.Add(MakeShopGear(2, 102, 0, false, 2000, sellable: true, equipped: false, 4, 0x8003, 0x8004));
            s.Sell.Add(MakeShopGear(3, 103, 0, false, 300, sellable: true, equipped: false, 1, 0x8005));
            s.Sell.Add(MakeShopGear(4, 204, 0, true, 750, sellable: true, equipped: false, 3, 0x8006));
            s.Sell.Add(MakeShopGear(5, 105, 0, false, 0, sellable: false, equipped: false, 4, 0x8007));
            s.ListCount = (ushort)s.Sell.Count;

            store.SetMark(GearIdentity.FromShopEntry(s.Sell[0]), EquipmentMark.ForSale);
            store.SetMark(GearIdentity.FromShopEntry(s.Sell[1]), EquipmentMark.ForSale);
            store.SetMark(GearIdentity.FromShopEntry(s.Sell[2]), EquipmentMark.Favourite);
            store.SetMark(GearIdentity.FromShopEntry(s.Sell[4]), EquipmentMark.ForSale);
            store.SetMark(GearIdentity.FromShopEntry(s.Sell[5]), EquipmentMark.ForSale);

            var model = new ShopModel();
            var text = new FakeShopText();
            model.Build(s, text, hoveredIndex: -1, marks: store);

            Assert.That(model.SellMarkedCount, Is.EqualTo(2), "skips worn, unsellable, unmarked, and favourite");
            Assert.That(model.SellMarkedGil, Is.EqualTo(1250), "500 + 750 gil");

            // Favourites pinned to the top of the Sell list!
            Assert.That(model.IsReordered, Is.True);
            Assert.That(model.DisplayToGame[0], Is.EqualTo(2), "favourite (game idx 2) pinned to display row 0");
            Assert.That(model.RowMarks[0], Is.EqualTo(EquipmentMark.Favourite));

            // Test ShopView confirmation modal & favourite guard.
            var root = new VisualElement();
            var view = new ShopView(root, null);
            view.RenderStagedForTest(s, text, classic: false);

            // Attempt to sell Favourite directly: must open Favourite confirmation popup, NOT drive Confirm!
            s.ListCursor = 2; // cursor on Favourite
            view.RenderStagedForTest(s, text, classic: false);
            view.ClickActionForTest();
            Assert.That(view.OwnModalOpen, Is.True, "selling a favourite opens confirmation modal first");
            Assert.That(view.OwnModalPromptForTest, Does.Contain("favourite").IgnoreCase);
            Assert.That(view.Driver.Busy, Is.False, "no game input sent before player confirms favourite sale");
            view.ConfirmOwnModalForTest(false);
            Assert.That(view.OwnModalOpen, Is.False);
            Assert.That(view.Driver.Busy, Is.False, "answering No sends zero game inputs");

            // Trigger Sell All Marked popup: names count (2) and gil (1,250).
            view.ClickSellMarkedForTest();
            Assert.That(view.OwnModalOpen, Is.True);
            Assert.That(view.OwnModalPromptForTest, Does.Contain("2"));
            Assert.That(view.OwnModalSummaryForTest, Does.Contain("1,250"));

            // Confirm Yes -> driver runs SellBatch through game inputs one by one!
            view.ConfirmOwnModalForTest(true);
            Assert.That(view.Driver.SellingBatch, Is.True);

            double now = 1.0;
            var soldNames = new List<ushort>();
            for (int tick = 0; tick < 200 && view.Driver.Busy; tick++)
            {
                s.Update += 6;
                now += 0.05;
                int scan = view.Driver.NextScan(s, shopMaskUp: true, blocked: false, playerActed: false, now);
                if (scan == 0) continue;
                if (s.Page == ShopPage.SellList)
                {
                    if (scan == ShopDriver.ScanDown && s.ListCursor + 1 < s.Sell.Count) s.ListCursor++;
                    else if (scan == ShopDriver.ScanUp && s.ListCursor > 0) s.ListCursor--;
                    else if (scan == ShopDriver.ScanConfirm)
                    {
                        s.Page = ShopPage.SellConfirm;
                        s.Flags |= ShopState.FlagDialogOpen | ShopState.FlagDialogYesNo;
                        s.DialogCursor = 1; // FFX defaults to No
                    }
                }
                else if (s.Page == ShopPage.SellConfirm)
                {
                    if (scan == ShopDriver.ScanUp) s.DialogCursor = 0;
                    else if (scan == ShopDriver.ScanConfirm && s.DialogCursor == 0)
                    {
                        var sold = s.Sell[s.ListCursor];
                        soldNames.Add((ushort)(sold.GearNameRec & 0xffff));
                        s.Gil += (uint)sold.Price;
                        s.Sell.RemoveAt(s.ListCursor);
                        s.ListCount = (ushort)s.Sell.Count;
                        if (s.ListCursor >= s.Sell.Count) s.ListCursor = (short)Math.Max(0, s.Sell.Count - 1);
                        s.Page = ShopPage.SellList;
                        s.Flags = (ushort)(s.Flags & ~(ShopState.FlagDialogOpen | ShopState.FlagDialogYesNo));
                    }
                }
            }

            Assert.That(view.Driver.Busy, Is.False, "batch completed");
            Assert.That(soldNames, Is.EquivalentTo(new ushort[] { 101, 204 }), "sold ONLY the two eligible ForSale items");
            Assert.That(s.Gil, Is.EqualTo(2250u), "exact gil earned (1000 + 500 + 750)");
            Assert.That(s.Sell.Count, Is.EqualTo(4), "worn, favourite, unmarked, and unsellable all kept");
        }

        [Test]
        public void RemoveExactPreventsMarkTransferToIdenticalDuplicateOnSale()
        {
            var store = EquipmentMarksStore.Current;
            store.SetSaveIdentity("test-dup-sale");

            var swordA = Id(5, 100, 0, false, 2, 0x8001);
            var swordB = Id(8, 100, 0, false, 2, 0x8001); // identical fingerprint, unmarked
            store.SetMark(in swordA, EquipmentMark.ForSale);

            // Simulate selling swordA: RemoveExact removes slot 5 BEFORE reconciling the remaining inventory.
            Assert.That(store.RemoveExact(in swordA), Is.True);
            store.Reconcile(new[] { swordB }, fullInventory: true);

            Assert.That(store.GetMark(in swordB), Is.EqualTo(EquipmentMark.None),
                "unmarked duplicate must not inherit the sold piece's ForSale mark");
            Assert.That(store.Count, Is.EqualTo(0));
        }

        [Test]
        public void ShopDriverLongWalkToPinnedFavouriteDoesNotTimeOutWhileProgressing()
        {
            var s = new ShopState
            {
                Flags = ShopState.FlagOpen | ShopState.FlagWeaponShop | ShopState.FlagReady | ShopState.FlagInputReady,
                Update = 10,
                Page = ShopPage.SellList,
                ActiveTab = 1,
                ListCursor = 0,
                ListCount = 80,
                ListColumns = 1,
            };
            var d = new ShopDriver();
            d.ClickRow(60, allowConfirm: false, s, now: 1.0);
            double now = 1.0;
            for (int tick = 0; tick < 120 && d.Busy; tick++)
            {
                s.Update += 6;
                now += 0.18; // > 10 s total wall time for 60 rows
                int scan = d.NextScan(s, shopMaskUp: true, blocked: false, playerActed: false, now);
                if (scan == ShopDriver.ScanDown) s.ListCursor++;
            }
            Assert.That(d.Busy, Is.False);
            Assert.That(s.ListCursor, Is.EqualTo(60), "reached row 60 without timing out");
        }

        [Test]
        public void BattleGearListPinsFavouritesFirstAndKeepsCursorMapping()
        {
            var store = EquipmentMarksStore.Current;
            store.SetSaveIdentity("test-battle-order");

            var fav = Id(12, 305, 0, false, 4, 0x8001);
            var sale = Id(10, 301, 0, false, 2, 0x8002);
            store.SetMark(in fav, EquipmentMark.Favourite);
            store.SetMark(in sale, EquipmentMark.ForSale);

            var list = new CommandList { Open = true, Count = 4, Columns = 1, Cursor = 2 };
            list.Cells[0] = new ListCell { Id = 0x5000 + 10, Gear = 301L | (0L << 16) };
            list.Cells[1] = new ListCell { Id = 0x5000 + 11, Gear = 302L | (0L << 16) };
            list.Cells[2] = new ListCell { Id = 0x5000 + 12, Gear = 305L | (0L << 16) }; // favourite!
            list.Cells[3] = new ListCell { Id = 0x5000 + 13, Gear = 306L | (0L << 16) };

            var d2g = new List<int>();
            var g2d = new List<int>();
            bool reordered = BattleMenuView.OrderGearList(list, 4, store, d2g, g2d);

            Assert.That(reordered, Is.True);
            Assert.That(d2g, Is.EqualTo(new[] { 2, 0, 1, 3 }), "favourite pinned first, rest preserve game order");
            Assert.That(g2d[2], Is.EqualTo(0), "game cursor 2 maps to display row 0");
            Assert.That(BattleMenuView.GearCellMark(list.Cells[0], store), Is.EqualTo(EquipmentMark.ForSale));
            Assert.That(BattleMenuView.GearCellMark(list.Cells[2], store), Is.EqualTo(EquipmentMark.Favourite));
        }

        [Test]
        public void EquipmentPageRowToggleCyclesMarksAndFfxuKeyIsRebindable()
        {
            var prefs = new UserSettings();
            Assert.That(FfxuKeys.KeyOf(prefs, FfxuAction.EquipMark), Is.EqualTo(Key.Z));
            Assert.That(FfxuKeys.Info(FfxuAction.EquipMark).Pad, Is.EqualTo("West"));
            Assert.That(FfxuKeys.Conflict(prefs, FfxuAction.EquipMark, Key.Z), Is.Null, "default Z does not conflict with Gameplay Square");
            Assert.That(FfxuKeys.Bind(prefs, FfxuAction.EquipMark, Key.K, out string? conflict), Is.True, conflict);
            Assert.That(FfxuKeys.KeyOf(prefs, FfxuAction.EquipMark), Is.EqualTo(Key.K));

            var root = new VisualElement();
            using var page = new EquipmentPage(root, null);
            var text = new FakeEquipText();
            var st = new EquipmentState
            {
                Flags = EquipmentState.FlagOpen | EquipmentState.FlagListOpen | EquipmentState.FlagInputReady,
                CurrentPlayer = 0,
                PlayerCount = 1,
                AltMode = 0,
                ListCursor = 0,
                ListCount = 1,
                WeaponCount = 1,
            };
            st.Players[0] = 0;
            st.Entries.Add(new EquipmentGear
            {
                SlotId = 0x5004,
                EntryFlags = EquipmentGear.FlagValid,
                GearNameRec = 101 | 0x8000_0000u,
                OwnerChr = 0,
                EquippedBy = 0xff,
                Slots = 2,
                Ability0 = 0x8001,
                Ability1 = 0xff,
                Ability2 = 0xff,
                Ability3 = 0xff,
            });
            page.RenderStagedForTest(st, text, classic: false);

            Assert.That(page.CycleMarkAt(0), Is.EqualTo(EquipmentMark.ForSale));
            Assert.That(page.RowMarkToggle(0).text, Is.EqualTo(EquipmentMarkText.ForSaleGlyph));
            Assert.That(page.CycleMarkAt(0), Is.EqualTo(EquipmentMark.Favourite));
            Assert.That(page.RowMarkToggle(0).text, Is.EqualTo(EquipmentMarkText.FavouriteGlyph));
            Assert.That(page.CycleMarkAt(0), Is.EqualTo(EquipmentMark.None));
        }

        [Test]
        public void ResultsGearRowPartsShowsMarkGlyphsCleanly()
        {
            var root = new VisualElement();
            var list = new MenuList(root, "held-gear", false);
            var parts = new GearRowParts(list);
            list.Present(new[] { "Brotherhood", "Muted Steel", "Yellow Shield" }, -1, 0, null, null, new[] { "Tidus", "Tidus", "Tidus" }, null);
            parts.Sync(
                new[] { "●●●●", "●●", "●○" },
                new[] { "", "500 G", "300 G" },
                new[] { EquipmentMark.Favourite, EquipmentMark.ForSale, EquipmentMark.None });

            var favMark = list.RowElement(0).Q<Label>(className: GearRowParts.MarkClass)!;
            var saleMark = list.RowElement(1).Q<Label>(className: GearRowParts.MarkClass)!;
            var noneMark = list.RowElement(2).Q<Label>(className: GearRowParts.MarkClass)!;

            Assert.That(favMark.text, Is.EqualTo(EquipmentMarkText.FavouriteGlyph));
            Assert.That(favMark.style.display.value, Is.Not.EqualTo(DisplayStyle.None));
            Assert.That(saleMark.text, Is.EqualTo(EquipmentMarkText.ForSaleGlyph));
            Assert.That(saleMark.style.display.value, Is.Not.EqualTo(DisplayStyle.None));
            Assert.That(noneMark.style.display.value, Is.EqualTo(DisplayStyle.None));
        }
    }
}
