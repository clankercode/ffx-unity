#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using FFXU.Api;
using FFXU.Interop;
using FFXU.Runtime;
using FFXU.Runtime.EquipmentMarks;
using FFXU.Runtime.UI;
using FFXU.Runtime.UI.Battle;
using FFXU.Runtime.UI.FieldMenu;
using FFXU.Runtime.UI.Shop;
using NUnit.Framework;
using UnityEngine;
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

        /// <summary>
        /// Owner report 2026-12-16 18:40 (build 214): Z after favourite must clear the mark. Checks the STORED mark
        /// after each press, not only the return value, for every mark, by hand and through Cycle (lane
        /// mark-cycle-fav: auto-sale-marks had kept a favourite entry when it was set to none).
        /// </summary>
        [Test]
        public void EveryMarkSetToNoneIsClearedInTheStore()
        {
            string dir = Path.Combine(Path.GetTempPath(), "ffxu-marks-" + Guid.NewGuid().ToString("N"));
            try
            {
                var store = new EquipmentMarksStore(dir);
                store.SetSaveIdentity("classic-ffx_001");
                var sword = Id(3, 101, 0, false, 2, 0x8001, 0xffff);

                var expected = new[] { EquipmentMark.ForSale, EquipmentMark.Favourite, EquipmentMark.None,
                                       EquipmentMark.ForSale, EquipmentMark.Favourite, EquipmentMark.None };
                for (int i = 0; i < expected.Length; i++)
                {
                    Assert.That(store.CycleMark(in sword), Is.EqualTo(expected[i]), $"press {i + 1} returns");
                    Assert.That(store.GetMark(in sword), Is.EqualTo(expected[i]), $"press {i + 1} is stored");
                }

                foreach (var m in new[] { EquipmentMark.ForSale, EquipmentMark.Favourite })
                {
                    store.SetMark(in sword, m);
                    store.SetMark(in sword, EquipmentMark.None);
                    Assert.That(store.GetMark(in sword), Is.EqualTo(EquipmentMark.None), $"{m} set to none is cleared");
                }

                // Reload from disk: nothing comes back.
                store.SetMark(in sword, EquipmentMark.Favourite);
                store.SetMark(in sword, EquipmentMark.None);
                var reloaded = new EquipmentMarksStore(dir);
                reloaded.SetSaveIdentity("classic-ffx_001");
                Assert.That(reloaded.GetMark(in sword), Is.EqualTo(EquipmentMark.None), "cleared favourite stays cleared on reload");
            }
            finally
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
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

        [Test]
        public void SellFavouriteWithIdenticalDuplicateSellsOnlyOneConfirmedPiece()
        {
            var store = EquipmentMarksStore.Current;
            store.SetSaveIdentity("test-fav-dup-sale");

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
                EquipUsed = 3,
                EquipMax = 200,
            };
            // Two identical Favourite swords in slots 0 and 1, plus one unmarked sword in slot 2.
            s.Sell.Add(MakeShopGear(0, 101, 0, false, 500, sellable: true, equipped: false, 2, 0x8001));
            s.Sell.Add(MakeShopGear(1, 101, 0, false, 500, sellable: true, equipped: false, 2, 0x8001));
            s.Sell.Add(MakeShopGear(2, 102, 0, false, 300, sellable: true, equipped: false, 1, 0x8002));
            s.ListCount = (ushort)s.Sell.Count;

            store.SetMark(GearIdentity.FromShopEntry(s.Sell[0]), EquipmentMark.Favourite);
            store.SetMark(GearIdentity.FromShopEntry(s.Sell[1]), EquipmentMark.Favourite);

            var view = new ShopView(new VisualElement(), null);
            var text = new FakeShopText();
            view.RenderStagedForTest(s, text, classic: false);
            view.ClickActionForTest();
            Assert.That(view.OwnModalOpen, Is.True);
            view.ConfirmOwnModalForTest(true);
            Assert.That(view.Driver.SellingBatch, Is.True);

            double now = 1.0;
            var soldSlots = new List<ushort>();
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
                        s.DialogCursor = 1;
                    }
                }
                else if (s.Page == ShopPage.SellConfirm)
                {
                    if (scan == ShopDriver.ScanUp) s.DialogCursor = 0;
                    else if (scan == ShopDriver.ScanConfirm && s.DialogCursor == 0)
                    {
                        var sold = s.Sell[s.ListCursor];
                        soldSlots.Add(GearIdentity.NormalizeSlot(sold.Id));
                        s.Gil += (uint)sold.Price;
                        s.EquipUsed--;
                        // Real FFX leaves an empty slot in s.Sell rather than shrinking s.Sell.Count.
                        s.Sell[s.ListCursor] = new ShopEntry { Flags = ShopEntry.FlagEmpty };
                        s.Page = ShopPage.SellList;
                        s.Flags = (ushort)(s.Flags & ~(ShopState.FlagDialogOpen | ShopState.FlagDialogYesNo));
                    }
                }
            }

            Assert.That(view.Driver.Busy, Is.False);
            Assert.That(soldSlots, Is.EqualTo(new ushort[] { 0 }),
                "confirming sale of one favourite must never also sell a second identical favourite");
            Assert.That(s.Gil, Is.EqualTo(1500u));
            Assert.That(s.Sell[1].IsEmpty, Is.False, "second identical favourite must remain owned");
        }

        [Test]
        public void RemoveExactDoesNotDeleteMarkedDuplicateWhenUnmarkedDuplicateIsSold()
        {
            var store = EquipmentMarksStore.Current;
            store.SetSaveIdentity("test-unmarked-dup-sale");

            var favSword = Id(5, 100, 0, false, 2, 0x8001);
            var unmarkedSword = Id(8, 100, 0, false, 2, 0x8001); // identical fingerprint, unmarked
            store.SetMark(in favSword, EquipmentMark.Favourite);

            // Selling the unmarked duplicate in slot 8 must NOT remove slot 5's Favourite mark.
            Assert.That(store.RemoveExact(in unmarkedSword), Is.False,
                "unmarked slot 8 has no mark to remove");
            Assert.That(store.GetMark(in favSword), Is.EqualTo(EquipmentMark.Favourite),
                "selling an unmarked duplicate must preserve the Favourite mark on slot 5");
        }

        [Test]
        public void SellAllAtMaxGilRemovesSoldMarkWithoutTransferringToDuplicate()
        {
            var store = EquipmentMarksStore.Current;
            store.SetSaveIdentity("test-max-gil-dup");

            var s = new ShopState
            {
                Flags = ShopState.FlagOpen | ShopState.FlagWeaponShop | ShopState.FlagReady | ShopState.FlagInputReady,
                Update = 10,
                Page = ShopPage.SellConfirm,
                ActiveTab = 1,
                ListCursor = 0,
                ListVisible = 9,
                ListColumns = 1,
                Gil = 999_999_999u, // max gil: selling does not increase Gil
                EquipUsed = 2,
                EquipMax = 200,
            };
            var marked = MakeShopGear(5, 100, 0, false, 500, sellable: true, equipped: false, 2, 0x8001);
            var dupUnmarked = MakeShopGear(8, 100, 0, false, 500, sellable: true, equipped: false, 2, 0x8001);
            s.Sell.Add(marked);
            s.Sell.Add(dupUnmarked);
            s.ListCount = 2;

            var markedId = GearIdentity.FromShopEntry(in marked);
            var dupId = GearIdentity.FromShopEntry(in dupUnmarked);
            store.SetMark(in markedId, EquipmentMark.ForSale);

            var view = new ShopView(new VisualElement(), null);
            var text = new FakeShopText();
            // Frame 1: in SellConfirm for slot 5 at max gil.
            view.RenderStagedForTest(s, text, classic: false);

            // Frame 2: sale completes -> slot 5 becomes empty, EquipUsed drops 2 -> 1, Gil stays 999,999,999, Sell.Count stays 2.
            s.Page = ShopPage.SellList;
            s.EquipUsed = 1;
            s.Sell[0] = new ShopEntry { Flags = ShopEntry.FlagEmpty };
            view.RenderStagedForTest(s, text, classic: false);

            Assert.That(store.GetMark(in dupId), Is.EqualTo(EquipmentMark.None),
                "at max gil with fixed Sell list slots, sold item's mark must be removed and never migrate to an identical unmarked duplicate");
        }

        [Test]
        public void SellBatchStopsCleanlyOnInterruptsAndNeverConfirmsWrongRow()
        {
            var store = EquipmentMarksStore.Current;
            store.SetSaveIdentity("test-batch-interrupt");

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
                EquipUsed = 4,
                EquipMax = 200,
            };
            s.Sell.Add(MakeShopGear(0, 100, 0, false, 200, sellable: true, equipped: false, 2, 0x8001)); // unmarked
            s.Sell.Add(MakeShopGear(1, 101, 0, false, 500, sellable: true, equipped: false, 2, 0x8002)); // ForSale
            s.Sell.Add(MakeShopGear(2, 102, 0, false, 900, sellable: true, equipped: false, 2, 0x8003)); // Favourite
            s.Sell.Add(MakeShopGear(3, 103, 0, false, 400, sellable: true, equipped: false, 2, 0x8004)); // ForSale
            s.ListCount = 4;

            store.SetMark(GearIdentity.FromShopEntry(s.Sell[1]), EquipmentMark.ForSale);
            store.SetMark(GearIdentity.FromShopEntry(s.Sell[2]), EquipmentMark.Favourite);
            store.SetMark(GearIdentity.FromShopEntry(s.Sell[3]), EquipmentMark.ForSale);

            var view = new ShopView(new VisualElement(), null);
            var text = new FakeShopText();
            view.RenderStagedForTest(s, text, classic: false);
            view.ClickSellMarkedForTest();
            view.ConfirmOwnModalForTest(true);
            Assert.That(view.Driver.SellingBatch, Is.True);

            // Step 1: moves cursor toward slot 1.
            s.Update += 6;
            int scan1 = view.Driver.NextScan(s, shopMaskUp: true, blocked: false, playerActed: false, now: 1.0);
            Assert.That(scan1, Is.EqualTo(ShopDriver.ScanDown));

            // Simulate stray game cursor landing on Favourite (row 2) while SellConfirm unexpectedly opens:
            // SellBatch must NOT confirm Yes on a non-target row (must cancel/abort instead)!
            s.ListCursor = 2;
            s.Page = ShopPage.SellConfirm;
            s.Flags |= ShopState.FlagDialogOpen | ShopState.FlagDialogYesNo;
            s.DialogCursor = 0; // even if cursor were already on Yes!
            s.Update += 6;
            int scanOnWrongRow = view.Driver.NextScan(s, shopMaskUp: true, blocked: false, playerActed: false, now: 1.1);
            Assert.That(scanOnWrongRow, Is.Not.EqualTo(ShopDriver.ScanConfirm),
                "SellBatch must never send Confirm on SellConfirm when cursor is on a Favourite / non-target row");
            Assert.That(view.Driver.SellingBatch, Is.False, "SellBatch aborts cleanly on mismatch");

            // Restart batch and verify playerActed (Esc/MouseBack) stops cleanly mid-batch.
            s.Page = ShopPage.SellList;
            s.Flags = (ushort)(s.Flags & ~(ShopState.FlagDialogOpen | ShopState.FlagDialogYesNo));
            s.ListCursor = 0;
            view.RenderStagedForTest(s, text, classic: false);
            view.ClickSellMarkedForTest();
            view.ConfirmOwnModalForTest(true);
            Assert.That(view.Driver.SellingBatch, Is.True);
            s.Update += 6;
            int scanInterrupt = view.Driver.NextScan(s, shopMaskUp: true, blocked: false, playerActed: true, now: 2.0);
            Assert.That(scanInterrupt, Is.EqualTo(0));
            Assert.That(view.Driver.SellingBatch, Is.False);
        }

        [Test]
        public void BattleGearListWalkToPinnedFavouritePastMaxRowsDoesNotAbortOnScroll()
        {
            var store = EquipmentMarksStore.Current;
            store.SetSaveIdentity("test-battle-walk-scroll");

            var go = new GameObject("BattleGearWalkTest");
            go.SetActive(false);
            var ui = go.AddComponent<Ui>();
            var root = new VisualElement();
            var view = new BattleMenuView(root, ui);
            var game = new FfxGame(false);
            try
            {
                const int total = 12;
                const int favIdx = 11;
                var favId = Id((ushort)(10 + favIdx), (ushort)(300 + favIdx), 0, false, 4, 0x8001);
                store.SetMark(in favId, EquipmentMark.Favourite);

                var s = new Snapshot { Update = 100 };
                s.World.Battle = true;
                s.Menus.BattleWindow = 1;
                s.Menus.BattleDepth = 2;
                s.Menus.BattleCharacter = 0;
                s.Menus.BattleIds = new byte[total * 2];

                var bd = BattleData.Shared.View;
                bd.BattleActive = true;
                bd.ActingActor = BattleView.NoActor;
                bd.Compare.Open = false;
                bd.List.Open = true;
                bd.List.Depth = 2;
                bd.List.Window = 0x20;
                bd.List.Columns = 1;
                bd.List.Count = total;
                bd.List.Cursor = 0;
                for (int i = 0; i < total; i++)
                    bd.List.Cells[i] = new ListCell { Id = 0x5000 + 10 + i, Gear = (long)(300 + i) | (0L << 16) };

                var text = new UiText();
                text.Bind(game, 1);
                var helpField = typeof(UiText).GetField("_help", BindingFlags.Instance | BindingFlags.NonPublic)!;
                object boxed = helpField.GetValue(text)!;
                var perUpdate = boxed.GetType();
                perUpdate.GetField("_read", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(boxed, true);
                perUpdate.GetField("_update", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(boxed, 100u);
                perUpdate.GetField("_glyphs", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(boxed, FFXU.Runtime.UI.Text.ButtonGlyphs.Version);
                perUpdate.GetField("_language", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(boxed, text.Language);
                perUpdate.GetField("_text", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(boxed, "");
                helpField.SetValue(text, boxed);

                view.Render(s, text);
                Assert.That(view.GearListActive, Is.True);
                Assert.That(view.GearRowMarks[0], Is.EqualTo(EquipmentMark.Favourite), "favourite pinned to display row 0");

                // Click display row 0 (which maps to game index 11, past MaxRows=6) to select and confirm!
                view.Commands.Select(0, true);
                Assert.That(view.Commands.Pending, Is.EqualTo(favIdx), "click on display row 0 targets game index 11");

                // Simulate game cursor stepping from 0 -> 11 across MaxRows=6 while Render runs each frame.
                for (int step = 1; step <= favIdx; step++)
                {
                    bd.List.Cursor = step;
                    s.Update++;
                    perUpdate.GetField("_update", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(boxed, s.Update);
                    helpField.SetValue(text, boxed);
                    view.Render(s, text);
                    Assert.That(view.Commands.Pending, Is.EqualTo(favIdx),
                        $"walk to pinned favourite (game idx {favIdx}) must not abort when cursor reaches intermediate row {step}");
                    Assert.That(view.GearRowMarks[0], Is.EqualTo(EquipmentMark.Favourite),
                        "display window must remain anchored on pinned favourite during walk");
                }
            }
            finally
            {
                BattleData.Shared.View.List.Open = false;
                BattleData.Shared.View.List.Count = 0;
                BattleData.Shared.View.BattleActive = false;
                game.Dispose();
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void MenuListLongWalkDoesNotTimeOutWhileMakingProgress()
        {
            var root = new VisualElement();
            var list = new MenuList(root, "gear", false);
            list.SetColumns(1);
            list.Total = 40;
            list.Base = 0;
            list.AbsoluteCursor = 0;
            list.SelectGameRow(39, confirm: true, now: 1.0);

            uint update = 10;
            double now = 1.0;
            bool confirmed = false;
            for (int tick = 0; tick < 100 && list.Pending >= 0; tick++)
            {
                update += 6;
                now += 0.18; // > 7 s total wall time for 39 rows (exceeds 4 s stall timeout)
                int scan = list.NextPumpScan(update, now, blocked: false);
                if (scan == 0xd0) list.AbsoluteCursor++;
                else if (scan == 0x1c) confirmed = true;
            }
            Assert.That(list.AbsoluteCursor, Is.EqualTo(39), "reached row 39 without timing out at 4 s");
            Assert.That(confirmed, Is.True, "confirmed target row 39 upon arrival");
        }

        [Test]
        public void ShopModelReorderedWalkKeepsHighlightAnchoredOnPendingTarget()
        {
            var store = EquipmentMarksStore.Current;
            store.SetSaveIdentity("test-shop-walk-anchor");

            var s = new ShopState
            {
                Flags = ShopState.FlagOpen | ShopState.FlagWeaponShop | ShopState.FlagReady | ShopState.FlagInputReady,
                Page = ShopPage.SellList,
                ActiveTab = 1,
                ListCursor = 20, // intermediate game cursor mid-walk
                ListVisible = 9,
                ListColumns = 1,
                Gil = 1000,
                EquipUsed = 60,
                EquipMax = 200,
            };
            for (int i = 0; i < 60; i++)
                s.Sell.Add(MakeShopGear((ushort)i, (ushort)(100 + i), 0, false, 200, sellable: true, equipped: false, 2, 0x8001));
            s.ListCount = 60;
            store.SetMark(GearIdentity.FromShopEntry(s.Sell[50]), EquipmentMark.Favourite);

            var model = new ShopModel();
            model.Build(s, new FakeShopText(), hoveredIndex: -1, marks: store, pendingRowTarget: 50);

            Assert.That(model.IsReordered, Is.True);
            Assert.That(model.DisplayToGame[0], Is.EqualTo(50));
            Assert.That(model.WindowBase, Is.EqualTo(0), "window stays anchored on display row 0 while walking to pinned favourite");
            Assert.That(model.WindowCursor, Is.EqualTo(0), "highlight stays on display row 0 while walking to pinned favourite");
        }

        [Test]
        public void ClassicLoadCancelDoesNotSwitchSaveIdentityAndUsesTrueFileSlot()
        {
            var store = EquipmentMarksStore.Current;
            store.SetSaveIdentity("classic-ffx_005");
            var sword = Id(3, 101, 0, false, 2, 0x8001);
            store.SetMark(in sword, EquipmentMark.Favourite);

            var go = new GameObject("SaveLoadViewTest");
            go.SetActive(false);
            var ui = go.AddComponent<Ui>();
            var root = new VisualElement();
            var view = new SaveLoadView(root, ui);
            try
            {
                var flash = new FlashScreens();
                var call = JsonUtility.FromJson<FlashCall>(
                    "{\"movie\":\"saveload\",\"function\":\"addSaveLoadItem\",\"args\":[\"6\",\"012\",\"Besaid\",\"1:23\",\"Tidus\",\"Yuna\",\"\",\"\",\"\",\"\",\"\",\"\"]}");
                flash.Items[6] = new FlashScreens.SaveItem(call);
                var autoCall = JsonUtility.FromJson<FlashCall>(
                    "{\"movie\":\"saveload\",\"function\":\"addSaveLoadItem\",\"args\":[\"0\",\"\",\"Besaid\",\"1:23\",\"Tidus\",\"Yuna\",\"\",\"\",\"\",\"\",\"Auto-Save\",\"\"]}");
                flash.Items[0] = new FlashScreens.SaveItem(autoCall);
                flash.Focus = 6;

                var s = new Snapshot();
                // 1. Open load list at SaveTop=5, SaveCursor=1 (row 6 -> file 012), open Yes/No prompt (0x0d), then CANCEL (0x0c -> 0x11 -> 0x0a).
                s.Menus.SaveTop = 5;
                s.Menus.SaveCursor = 1;
                s.Menus.SaveState = 0x0c; view.Render(s, flash);
                s.Menus.SaveState = 0x0d; view.Render(s, flash); // Yes/No prompt
                s.Menus.SaveState = 0x0c; view.Render(s, flash); // Player chose No
                s.Menus.SaveState = 0x11; view.Render(s, flash); // Back out
                s.Menus.SaveState = 0x0a; view.Render(s, flash); // Closed without loading

                Assert.That(store.SaveKey, Is.EqualTo("classic-ffx_005"),
                    "cancelling Classic Load Yes/No prompt must not switch save identity");
                Assert.That(store.GetMark(in sword), Is.EqualTo(EquipmentMark.Favourite));

                // 2. Now actually confirm Load (0x0c -> 0x0d -> 0x0e -> 0x0f -> 0x11 -> 0x0a) on row 6 (file 012).
                s.Menus.SaveState = 0x0c; view.Render(s, flash);
                s.Menus.SaveState = 0x0d; view.Render(s, flash);
                s.Menus.SaveState = 0x0e; view.Render(s, flash); // Player chose Yes!
                s.Menus.SaveState = 0x0f; view.Render(s, flash); // CRC check ok
                s.Menus.SaveState = 0x11; view.Render(s, flash);
                s.Menus.SaveState = 0x0a; view.Render(s, flash);

                Assert.That(store.SaveKey, Is.EqualTo("classic-ffx_012"),
                    "confirmed Classic Load must use the true file slot (012), not the 0..4 screen SaveCursor (1)");

                // 3. Loading autosave row (arg10="Auto-Save") resolves slot 0 (classic-ffx_000).
                flash.Focus = 0;
                s.Menus.SaveTop = 0;
                s.Menus.SaveCursor = 0;
                s.Menus.SaveState = 0x0c; view.Render(s, flash);
                s.Menus.SaveState = 0x0e; view.Render(s, flash);
                s.Menus.SaveState = 0x0f; view.Render(s, flash);
                s.Menus.SaveState = 0x0a; view.Render(s, flash);
                Assert.That(store.SaveKey, Is.EqualTo("classic-ffx_000"),
                    "confirmed autosave load must resolve to slot 000");

                // 4. --loadpack keys distinguish identical filenames in different directories.
                Assert.That(
                    EquipmentMarksStore.SaveKeyForLoadPack("/tmp/run-a/save.bin"),
                    Is.Not.EqualTo(EquipmentMarksStore.SaveKeyForLoadPack("/tmp/run-b/save.bin")));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void NewGameDoesNotPersistOrReloadSharedSessionFile()
        {
            var store = EquipmentMarksStore.Current;
            store.ClearMemory();
            Assert.That(store.SaveKey, Is.EqualTo(""));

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

            // New Game 1: mark weapon in memory without saving to any slot.
            page.RenderStagedForTest(st, text, classic: false);
            Assert.That(page.CycleMarkAt(0), Is.EqualTo(EquipmentMark.ForSale));
            Assert.That(store.SaveKey, Is.EqualTo(""),
                "unsaved New Game must keep marks in memory rather than binding a shared session file on disk");
            Assert.That(File.Exists(store.FilePathForKey("session-default")), Is.False);

            // Simulate returning to Title Screen and starting New Game 2.
            store.ClearMemory();
            page.RenderStagedForTest(st, text, classic: false);
            Assert.That(store.Count, Is.EqualTo(0), "a new game must never inherit marks from a previous unsaved new game");
        }

        [Test]
        public void EditorRealDataGuardRejectsWritesOutsideTempFolder()
        {
            Assert.That(UserSettings.RealDataGuard, Is.True, "RealDataIsolation enables RealDataGuard in EditMode");
            var badStore = new EquipmentMarksStore(Paths.RealData);
            badStore.SetSaveIdentity("guard-should-throw");
            var sword = Id(1, 101, 0, false, 2, 0x8001);
            Assert.Throws<InvalidOperationException>(() => badStore.SetMark(in sword, EquipmentMark.ForSale),
                "editor-only write guard must refuse writes targeting real player data");
        }

        [Test]
        public void ReconcileUnchangedAllocatesZeroBytes()
        {
            var store = EquipmentMarksStore.Current;
            store.SetSaveIdentity("test-zero-alloc-reconcile");
            var list = new List<GearIdentity>
            {
                Id(1, 101, 0, false, 2, 0x8001),
                Id(4, 102, 0, false, 3, 0x8002, 0x8003),
                Id(9, 201, 1, true, 2, 0x8004),
            };
            store.SetMark(list[0], EquipmentMark.ForSale);
            store.SetMark(list[1], EquipmentMark.Favourite);

            // Warm up once, then prove steady-state unchanged Reconcile allocates 0 B.
            Assert.That(store.Reconcile(list, fullInventory: true), Is.False);
            long bytes = Allocations.LeastBytes(() =>
            {
                long before = FFXU.Runtime.Allocation.AllocCounter.TotalBytes();
                for (int i = 0; i < 16; i++)
                    store.Reconcile(list, fullInventory: true);
                return FFXU.Runtime.Allocation.AllocCounter.Since(before);
            });
            Assert.That(bytes, Is.EqualTo(0), "unchanged Reconcile must allocate 0 bytes/frame");
        }

        [Test]
        public void EquipMarkConflictAllowsSquareDefaultButRejectsMenuNavigationKeys()
        {
            var prefs = new UserSettings();
            Assert.That(FfxuKeys.Conflict(prefs, FfxuAction.EquipMark, Key.Z), Is.Null, "default Z (Square) is free in Equip/Shop");
            Assert.That(FfxuKeys.Conflict(prefs, FfxuAction.EquipMark, Key.K), Is.Null, "unbound K is free");
            Assert.That(FfxuKeys.Conflict(prefs, FfxuAction.EquipMark, Key.C), Is.Not.Null, "Confirm (C) must conflict in EquipMenu scope");
            Assert.That(FfxuKeys.Conflict(prefs, FfxuAction.EquipMark, Key.X), Is.Not.Null, "Cancel (X) must conflict in EquipMenu scope");
            Assert.That(FfxuKeys.Conflict(prefs, FfxuAction.EquipMark, Key.Enter), Is.Not.Null, "Enter must conflict in EquipMenu scope");
            Assert.That(FfxuKeys.Conflict(prefs, FfxuAction.EquipMark, Key.UpArrow), Is.Not.Null, "Up must conflict in EquipMenu scope");
            Assert.That(FfxuKeys.Conflict(prefs, FfxuAction.EquipMark, Key.DownArrow), Is.Not.Null, "Down must conflict in EquipMenu scope");
            Assert.That(FfxuKeys.Conflict(prefs, FfxuAction.EquipMark, Key.S), Is.Not.Null, "L1 (S) must conflict in EquipMenu scope");
            Assert.That(FfxuKeys.Conflict(prefs, FfxuAction.EquipMark, Key.D), Is.Not.Null, "R1 (D) must conflict in EquipMenu scope");
        }

        [Test]
        public void CustomizingAMarkedWeaponKeepsTheMarkAndDoesNotOverwriteFavourite()
        {
            string dir = Path.Combine(Path.GetTempPath(), "ffxu-marks-customize-" + Guid.NewGuid().ToString("N"));
            try
            {
                var store = new EquipmentMarksStore(dir);
                store.SetSaveIdentity("customize-mark");
                var sword = Id(5, 100, 0, false, 2, 0x8001);
                var customized = Id(5, 100, 0, false, 2, 0x8001, 0x8002);
                store.SetMark(in sword, EquipmentMark.Favourite);

                // Before reconcile, Equipment/Customize (GetMark) and battle (slot+name+owner) already agree.
                Assert.That(store.GetMark(in customized), Is.EqualTo(EquipmentMark.Favourite));
                Assert.That(store.GetMarkBySlotAndName(5, 100, 0), Is.EqualTo(EquipmentMark.Favourite));
                var press = new EquipmentMarksStore(dir);
                press.SetSaveIdentity("customize-press");
                press.SetMark(in sword, EquipmentMark.Favourite);
                Assert.That(press.CycleMark(in customized), Is.EqualTo(EquipmentMark.None),
                    "a press cycles the hidden favourite, it does not overwrite it with For Sale");
                Assert.That(press.IsRemembered(in customized.Fingerprint), Is.False);

                Assert.That(store.Reconcile(new[] { customized }, fullInventory: false, filterOwner: 0, filterArmor: 0), Is.True);
                Assert.That(store.GetMark(in customized), Is.EqualTo(EquipmentMark.Favourite), "the mark follows the live build");
                Assert.That(store.GetMarkBySlotAndName(5, 100, 0), Is.EqualTo(EquipmentMark.Favourite));
                string json = File.ReadAllText(store.FilePathForKey(store.SaveKey));
                Assert.That(json, Does.Contain("32770"), "the stored fingerprint is the customized build");

                // A press cycles from Favourite, not from a hidden None (which would write For Sale and remember it).
                Assert.That(store.CycleMark(in customized), Is.EqualTo(EquipmentMark.None));
                Assert.That(store.GetMark(in customized), Is.EqualTo(EquipmentMark.None));
                Assert.That(store.IsRemembered(in customized.Fingerprint), Is.False);
            }
            finally
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
        }

        [Test]
        public void ACustomizedPieceDoesNotStealAMarkWhoseOldBuildStillExists()
        {
            string dir = Path.Combine(Path.GetTempPath(), "ffxu-marks-twin-" + Guid.NewGuid().ToString("N"));
            try
            {
                var store = new EquipmentMarksStore(dir);
                store.SetSaveIdentity("customize-twin");
                var sword = Id(5, 100, 0, false, 2, 0x8001);
                var customized = Id(5, 100, 0, false, 2, 0x8001, 0x8002);
                var twin = Id(8, 100, 0, false, 2, 0x8001);
                store.SetMark(in sword, EquipmentMark.Favourite);

                Assert.That(store.Reconcile(new[] { customized, twin }, fullInventory: true), Is.True);
                Assert.That(store.GetMark(in customized), Is.EqualTo(EquipmentMark.None),
                    "the customized slot does not keep a mark whose old build still exists");
                Assert.That(store.GetMark(in twin), Is.EqualTo(EquipmentMark.Favourite),
                    "the mark follows the fingerprint that is still in the inventory");
            }
            finally
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
        }
    }
}
