#nullable enable
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Text;
using FFXU.Runtime.UI.Shop;
using NUnit.Framework;
using UnityEngine.UIElements;

namespace FFXU.Tests
{
    /// <summary>Lane B102 (shop): FXSH binary decoder, ShopModel, ShopDriver, and ShopView staging tests.</summary>
    public sealed class ShopTests
    {
        internal sealed class FakeText : IShopTextResolver
        {
            private static readonly string[] Members = { "Tidus", "Yuna", "Auron", "Kimahri", "Wakka", "Lulu", "Rikku" };
            public readonly Dictionary<int, string> Kernels = new Dictionary<int, string>
            {
                { 0x2000, "Potion" },
                { 0x2001, "Hi-Potion" },
                { 0x2006, "Phoenix Down" },
                { 0x8001, "Strength +5%" },
                { 0x8002, "Sensor" },
                { 0x8003, "Firestrike" },
                { 0x8004, "Piercing" },
            };
            public readonly Dictionary<long, string> Gears = new Dictionary<long, string>
            {
                { 0x80000001L, "Brotherhood" },
                { 0x8000000CL, "Flame Saber" },
                { 0x80010005L, "Astral Rod" },
                { 0x80000020L, "Buckler" },
            };

            public string Kernel(int id) => Kernels.TryGetValue(id, out var s) ? s : $"0x{id:x4}";
            public string KernelHelp(int id) => id switch
            {
                0x2000 => "Restores 200 HP to one ally.",
                0x2001 => "Restores 1000 HP to one ally.",
                0x2006 => "Revives a KO'd ally.",
                _ => "",
            };
            public string GearName(long record) => Gears.TryGetValue(record, out var s) ? s : $"Gear#{record:x}";
            public string Member(int index) => index >= 0 && index < Members.Length ? Members[index] : $"#{index}";
            public string Raw(byte[] bytes) => bytes.Length == 0 ? "" : Encoding.UTF8.GetString(bytes);
        }

        private static byte[] EncodeFxsh(ShopState s)
        {
            int textBytes = 2 + s.Help.Length
                + 2 + s.CmdLabels[0].Length + 2 + s.CmdLabels[1].Length + 2 + s.CmdLabels[2].Length
                + 2 + s.DialogText.Length + 2 + s.DialogYes.Length + 2 + s.DialogNo.Length;
            int total = ShopState.HeaderBytes
                + ShopState.WornSlots * ShopState.WornBytes
                + textBytes
                + (s.Buy.Count + s.Sell.Count) * ShopState.EntryBytes;
            var buf = new byte[total];
            var span = buf.AsSpan();
            buf[0] = (byte)'F'; buf[1] = (byte)'X'; buf[2] = (byte)'S'; buf[3] = (byte)'H';
            BinaryPrimitives.WriteUInt16LittleEndian(span.Slice(4, 2), ShopState.WireVersion);
            BinaryPrimitives.WriteUInt16LittleEndian(span.Slice(6, 2), s.Flags);
            BinaryPrimitives.WriteUInt32LittleEndian(span.Slice(8, 4), s.Update);
            BinaryPrimitives.WriteUInt32LittleEndian(span.Slice(12, 4), s.ShopId);
            BinaryPrimitives.WriteInt32LittleEndian(span.Slice(16, 4), s.ShopRatio);
            BinaryPrimitives.WriteUInt32LittleEndian(span.Slice(20, 4), s.Gil);
            BinaryPrimitives.WriteUInt32LittleEndian(span.Slice(24, 4), s.CtrlState);
            buf[28] = (byte)s.Page;
            buf[29] = s.ActiveTab;
            buf[30] = unchecked((byte)s.CmdAnswer);
            buf[31] = s.ListColumns;
            BinaryPrimitives.WriteInt16LittleEndian(span.Slice(32, 2), s.CmdCursor);
            BinaryPrimitives.WriteInt16LittleEndian(span.Slice(34, 2), s.ListCursor);
            BinaryPrimitives.WriteInt16LittleEndian(span.Slice(36, 2), s.ListFirst);
            BinaryPrimitives.WriteUInt16LittleEndian(span.Slice(38, 2), s.ListVisible);
            BinaryPrimitives.WriteUInt16LittleEndian(span.Slice(40, 2), s.ListCount);
            BinaryPrimitives.WriteUInt16LittleEndian(span.Slice(42, 2), s.EquipUsed);
            BinaryPrimitives.WriteUInt16LittleEndian(span.Slice(44, 2), s.EquipMax);
            BinaryPrimitives.WriteUInt16LittleEndian(span.Slice(46, 2), s.DialogCursor);
            BinaryPrimitives.WriteInt16LittleEndian(span.Slice(48, 2), s.Qty);
            BinaryPrimitives.WriteInt16LittleEndian(span.Slice(50, 2), s.QtyMax);
            BinaryPrimitives.WriteUInt16LittleEndian(span.Slice(52, 2), s.QtyOwned);
            BinaryPrimitives.WriteUInt16LittleEndian(span.Slice(54, 2), s.QtyItemId);
            BinaryPrimitives.WriteInt32LittleEndian(span.Slice(56, 4), s.QtyUnitPrice);
            BinaryPrimitives.WriteInt32LittleEndian(span.Slice(60, 4), s.QtyTotal);
            BinaryPrimitives.WriteUInt32LittleEndian(span.Slice(64, 4), s.QtyGearNameRec);
            buf[68] = s.QtyOwnerChr;
            buf[69] = s.CompareChr;
            BinaryPrimitives.WriteUInt16LittleEndian(span.Slice(70, 2), (ushort)s.Buy.Count);
            BinaryPrimitives.WriteUInt16LittleEndian(span.Slice(72, 2), (ushort)s.Sell.Count);

            int off = ShopState.HeaderBytes;
            for (int i = 0; i < ShopState.WornSlots; i++)
            {
                var w = s.Worn[i];
                buf[off] = w.Valid ? (byte)1 : (byte)0;
                buf[off + 1] = w.JoinFlags;
                BinaryPrimitives.WriteUInt16LittleEndian(span.Slice(off + 2, 2), w.SlotId);
                BinaryPrimitives.WriteUInt32LittleEndian(span.Slice(off + 4, 4), w.GearNameRec);
                buf[off + 8] = w.Formula;
                buf[off + 9] = w.Power;
                buf[off + 10] = w.Crit;
                buf[off + 11] = w.Slots;
                BinaryPrimitives.WriteUInt16LittleEndian(span.Slice(off + 12, 2), w.Ability0);
                BinaryPrimitives.WriteUInt16LittleEndian(span.Slice(off + 14, 2), w.Ability1);
                BinaryPrimitives.WriteUInt16LittleEndian(span.Slice(off + 16, 2), w.Ability2);
                BinaryPrimitives.WriteUInt16LittleEndian(span.Slice(off + 18, 2), w.Ability3);
                off += ShopState.WornBytes;
            }

            WriteBytes(span, ref off, s.Help);
            for (int i = 0; i < 3; i++) WriteBytes(span, ref off, s.CmdLabels[i]);
            WriteBytes(span, ref off, s.DialogText);
            WriteBytes(span, ref off, s.DialogYes);
            WriteBytes(span, ref off, s.DialogNo);

            foreach (var e in s.Buy) WriteEntry(span, ref off, e);
            foreach (var e in s.Sell) WriteEntry(span, ref off, e);
            return buf;
        }

        private static void WriteBytes(Span<byte> span, ref int off, byte[] b)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(span.Slice(off, 2), (ushort)b.Length);
            off += 2;
            b.CopyTo(span.Slice(off, b.Length));
            off += b.Length;
        }

        private static void WriteEntry(Span<byte> span, ref int off, in ShopEntry e)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(span.Slice(off, 2), e.Id);
            span[off + 2] = e.Flags;
            span[off + 3] = e.Held;
            BinaryPrimitives.WriteInt32LittleEndian(span.Slice(off + 4, 4), e.Price);
            BinaryPrimitives.WriteUInt32LittleEndian(span.Slice(off + 8, 4), e.GearNameRec);
            span[off + 12] = e.OwnerChr;
            span[off + 13] = e.EquippedBy;
            span[off + 14] = e.Formula;
            span[off + 15] = e.Power;
            span[off + 16] = e.Crit;
            span[off + 17] = e.Slots;
            BinaryPrimitives.WriteUInt16LittleEndian(span.Slice(off + 18, 2), e.EquipFlags);
            BinaryPrimitives.WriteUInt16LittleEndian(span.Slice(off + 20, 2), e.Ability0);
            BinaryPrimitives.WriteUInt16LittleEndian(span.Slice(off + 22, 2), e.Ability1);
            BinaryPrimitives.WriteUInt16LittleEndian(span.Slice(off + 24, 2), e.Ability2);
            BinaryPrimitives.WriteUInt16LittleEndian(span.Slice(off + 26, 2), e.Ability3);
            off += ShopState.EntryBytes;
        }

        private static ShopState SampleItemShop(ShopPage page = ShopPage.BuyList, byte activeTab = 0)
        {
            var s = new ShopState
            {
                Flags = ShopState.FlagOpen | ShopState.FlagReady | ShopState.FlagInputReady | ShopState.FlagFreeEquipSlot,
                Update = 100,
                ShopId = 3,
                ShopRatio = 70,
                Gil = 500,
                CtrlState = 0xa,
                Page = page,
                ActiveTab = activeTab,
                ListColumns = (byte)(activeTab == 1 ? 2 : 1),
                ListCursor = 0,
                ListFirst = 0,
                ListVisible = 10,
                ListCount = 3,
                Help = Encoding.UTF8.GetBytes("Restores 200 HP."),
            };
            s.CmdLabels[0] = Encoding.UTF8.GetBytes("Buy");
            s.CmdLabels[1] = Encoding.UTF8.GetBytes("Sell");
            s.CmdLabels[2] = Encoding.UTF8.GetBytes("Exit");
            s.Buy.Add(new ShopEntry { Id = 0x2000, Flags = ShopEntry.FlagCanBuy, Held = 3, Price = 35 });
            s.Buy.Add(new ShopEntry { Id = 0x2001, Flags = 0, Held = 1, Price = 700 });
            s.Buy.Add(new ShopEntry { Id = 0x2006, Flags = 0, Held = 99, Price = 70 });

            s.Sell.Add(new ShopEntry { Id = 0x2000, Flags = ShopEntry.FlagSellable, Held = 3, Price = 12 });
            s.Sell.Add(new ShopEntry { Id = 0x2006, Flags = ShopEntry.FlagSellable, Held = 5, Price = 25 });
            for (int i = 2; i < 20; i++)
                s.Sell.Add(new ShopEntry { Flags = ShopEntry.FlagEmpty });
            return s;
        }

        private static ShopState SampleWeaponShop(ShopPage page = ShopPage.BuyList, byte activeTab = 0)
        {
            var s = new ShopState
            {
                Flags = ShopState.FlagOpen | ShopState.FlagWeaponShop | ShopState.FlagReady
                    | ShopState.FlagInputReady | ShopState.FlagFreeEquipSlot,
                Update = 200,
                ShopId = 5,
                ShopRatio = 100,
                Gil = 2000,
                CtrlState = 0xc,
                Page = page,
                ActiveTab = activeTab,
                ListColumns = 1,
                ListCursor = 0,
                ListFirst = 0,
                ListVisible = 9,
                ListCount = 2,
                EquipUsed = 4,
                EquipMax = 200,
                Help = Encoding.UTF8.GetBytes("Fire-elemental sword."),
            };
            s.Worn[0] = new ShopWornGear
            {
                Valid = true,
                JoinFlags = 0x11,
                SlotId = 0x5000,
                GearNameRec = 0x80000001u,
                Formula = 1,
                Power = 14,
                Crit = 3,
                Slots = 2,
                Ability0 = 0x8001, // Strength +5%
                Ability1 = 0x8002, // Sensor
                Ability2 = 0xff,
                Ability3 = 0xff,
            };
            s.Buy.Add(new ShopEntry
            {
                Id = 12,
                Flags = ShopEntry.FlagIsGear | ShopEntry.FlagCanBuy,
                Price = 650,
                GearNameRec = 0x8000000Cu,
                OwnerChr = 0,
                EquippedBy = 0xff,
                Formula = 2, // Ignores defence
                Power = 18,
                Crit = 6,
                Slots = 3,
                Ability0 = 0x8001, // Same
                Ability1 = 0x8003, // Added
                Ability2 = 0xff,   // Empty
                Ability3 = 0xff,
            });
            s.Buy.Add(new ShopEntry
            {
                Id = 5,
                Flags = ShopEntry.FlagIsGear, // unaffordable
                Price = 5000,
                GearNameRec = 0x80010005u,
                OwnerChr = 1,
                EquippedBy = 0xff,
                Formula = 1,
                Power = 16,
                Crit = 3,
                Slots = 2,
                Ability0 = 0x8004,
                Ability1 = 0xff,
                Ability2 = 0xff,
                Ability3 = 0xff,
            });
            s.Sell.Add(new ShopEntry
            {
                Id = 0x5000,
                Flags = ShopEntry.FlagIsGear | ShopEntry.FlagEquipped,
                Price = 0,
                GearNameRec = 0x80000001u,
                OwnerChr = 0,
                EquippedBy = 0,
                Formula = 1,
                Power = 14,
                Crit = 3,
                Slots = 2,
                Ability0 = 0x8001,
                Ability1 = 0x8002,
                Ability2 = 0xff,
                Ability3 = 0xff,
            });
            return s;
        }

        [Test]
        public void ParseRoundTripsItemAndWeaponShopBuffersAndRejectsInvalid()
        {
            var src = SampleWeaponShop();
            byte[] bytes = EncodeFxsh(src);
            var dst = new ShopState();
            Assert.That(dst.Parse(bytes, bytes.Length), Is.True);
            Assert.That(dst.Open, Is.True);
            Assert.That(dst.IsWeaponShop, Is.True);
            Assert.That(dst.Gil, Is.EqualTo(2000u));
            Assert.That(dst.Buy.Count, Is.EqualTo(2));
            Assert.That(dst.Buy[0].Price, Is.EqualTo(650));
            Assert.That(dst.Buy[0].Ability1, Is.EqualTo(0x8003));
            Assert.That(dst.Worn[0].Valid, Is.True);
            Assert.That(dst.Worn[0].GearNameRec, Is.EqualTo(0x80000001u));
            Assert.That(Encoding.UTF8.GetString(dst.Help), Is.EqualTo("Fire-elemental sword."));

            // Reject bad magic, bad version, and truncated payload.
            var bad = (byte[])bytes.Clone();
            bad[0] = (byte)'X';
            Assert.That(dst.Parse(bad, bad.Length), Is.False);
            var badVer = (byte[])bytes.Clone();
            badVer[4] = 99;
            Assert.That(dst.Parse(badVer, badVer.Length), Is.False);
            Assert.That(dst.Parse(bytes, ShopState.HeaderBytes), Is.False);
            Assert.That(dst.Parse(bytes, bytes.Length - 1), Is.False);
            Assert.That(dst.Open, Is.False, "truncated parse must clear stale state");
        }

        [Test]
        public void ItemShopModelFormatsRatioGreying2ColTrimAndQtyTotals()
        {
            var text = new FakeText();
            var model = new ShopModel();

            // Buy list with O'aka 70% badge and 3 items (buyable, unaffordable, held 99).
            var s = SampleItemShop(ShopPage.BuyList, activeTab: 0);
            model.Build(s, text);
            Assert.That(model.Visible, Is.True);
            Assert.That(model.RatioBadge, Is.EqualTo("70% prices"));
            Assert.That(model.GilText, Is.EqualTo("500 Gil"));
            Assert.That(model.Columns, Is.EqualTo(1));
            Assert.That(model.Rows.Count, Is.EqualTo(3));
            Assert.That(model.RowGreyed[0], Is.False);
            Assert.That(model.RowGreyed[1], Is.True);
            Assert.That(model.RowGreyed[2], Is.True);
            Assert.That(model.CanConfirmSelected, Is.True);
            Assert.That(model.SelectedWarning, Is.EqualTo(""));

            // Selecting unaffordable item shows warning and disables confirm.
            s.ListCursor = 1;
            model.Build(s, text);
            Assert.That(model.CanConfirmSelected, Is.False);
            Assert.That(model.SelectedWarning, Does.Contain("Not enough gil"));

            // Selecting held-99 item shows max warning.
            s.ListCursor = 2;
            model.Build(s, text);
            Assert.That(model.CanConfirmSelected, Is.False);
            Assert.That(model.SelectedWarning, Does.Contain("99"));

            // 2-col sell list trims trailing completely-empty rows and does not count blank slots in BelowCount.
            var sell = SampleItemShop(ShopPage.SellList, activeTab: 1);
            model.Build(sell, text);
            Assert.That(model.Columns, Is.EqualTo(2));
            Assert.That(model.Rows.Count, Is.EqualTo(2), "2 non-empty slots in row 0, 18 trailing empty slots trimmed");
            Assert.That(model.AboveCount, Is.EqualTo(0));
            Assert.That(model.BelowCount, Is.EqualTo(0));
            Assert.That(model.RowLabels[0], Is.EqualTo("Potion"));
            Assert.That(model.RowLabels[1], Is.EqualTo("Phoenix Down"));

            // Quantity picker computes held-after and gil-after accurately.
            s.Page = ShopPage.BuyQty;
            s.ListCursor = 0;
            s.Qty = 4;
            s.QtyMax = 14;
            s.QtyOwned = 3;
            s.QtyItemId = 0x2000;
            s.QtyUnitPrice = 35;
            s.QtyTotal = 140;
            model.Build(s, text);
            Assert.That(model.QtyModalOpen, Is.True);
            Assert.That(model.QtyTitle, Is.EqualTo("Buy Potion"));
            Assert.That(model.QtyHeldText, Is.EqualTo("Held: ×3 → ×7"));
            Assert.That(model.QtyTotalText, Is.EqualTo("Total: 140 Gil"));
            Assert.That(model.QtyGilAfterText, Is.EqualTo("Gil: 500 → 360 Gil"));
            Assert.That(model.CanDecreaseQty, Is.True);
            Assert.That(model.CanIncreaseQty, Is.True);
        }

        [Test]
        public void WeaponShopModelComputesGearCompareAndConfirmSummaries()
        {
            var text = new FakeText();
            var model = new ShopModel();
            var s = SampleWeaponShop(ShopPage.BuyList, activeTab: 0);

            model.Build(s, text);
            Assert.That(model.Compare.Valid, Is.True);
            Assert.That(model.Compare.OwnerName, Is.EqualTo("Tidus"));
            Assert.That(model.Compare.WornName, Is.EqualTo("Brotherhood"));
            Assert.That(model.Compare.SelectedName, Is.EqualTo("Flame Saber"));
            Assert.That(model.Compare.SelectedPower, Is.EqualTo(18));
            Assert.That(model.Compare.WornPower, Is.EqualTo(14));
            Assert.That(model.Compare.SelectedFormulaText, Is.EqualTo("Ignores defence"));
            Assert.That(model.Compare.WornFormulaText, Is.Null);
            // Worn: [Strength +5% (Same), Sensor (Dropped), NoSlot, NoSlot]
            Assert.That(model.Compare.WornCells[0].Mark, Is.EqualTo(ShopAbilityMark.Same));
            Assert.That(model.Compare.WornCells[1].Mark, Is.EqualTo(ShopAbilityMark.Dropped));
            Assert.That(model.Compare.WornCells[2].Mark, Is.EqualTo(ShopAbilityMark.NoSlot));
            // Selected: [Strength +5% (Same), Firestrike (Added), (empty), NoSlot]
            Assert.That(model.Compare.SelectedCells[0].Mark, Is.EqualTo(ShopAbilityMark.Same));
            Assert.That(model.Compare.SelectedCells[1].Mark, Is.EqualTo(ShopAbilityMark.Added));
            Assert.That(model.Compare.SelectedCells[2].Mark, Is.EqualTo(ShopAbilityMark.EmptySlot));
            Assert.That(model.Compare.SelectedCells[3].Mark, Is.EqualTo(ShopAbilityMark.NoSlot));

            // Selling equipped weapon marks OnWorn and unsellable warning.
            s.Page = ShopPage.SellList;
            s.ActiveTab = 1;
            s.ListCursor = 0;
            model.Build(s, text);
            Assert.That(model.Compare.OnWorn, Is.True);
            Assert.That(model.Compare.WornCells[1].Mark, Is.EqualTo(ShopAbilityMark.Same));
            Assert.That(model.CanConfirmSelected, Is.False);
            Assert.That(model.SelectedWarning, Does.Contain("equipped"));

            // BuyConfirm modal displays game prompt and gil delta summary.
            s.Page = ShopPage.BuyConfirm;
            s.ActiveTab = 0;
            s.Flags |= ShopState.FlagDialogOpen | ShopState.FlagDialogYesNo;
            s.DialogCursor = 1;
            s.DialogText = Encoding.UTF8.GetBytes("Buy Flame Saber?");
            s.QtyGearNameRec = 0x8000000Cu;
            s.QtyTotal = 650;
            model.Build(s, text);
            Assert.That(model.DialogModalOpen, Is.True);
            Assert.That(model.DialogPrompt, Is.EqualTo("Buy Flame Saber?"));
            Assert.That(model.DialogSummary, Does.Contain("2,000 → 1,350"));
        }

        [Test]
        public void ChangeKeyIgnoresUpdateAndDetectsStateTransitions()
        {
            var text = new FakeText();
            var s = SampleItemShop();
            ulong k1 = ShopModel.ChangeKey(s);
            s.Update += 10;
            s.Flags ^= ShopState.FlagInputReady | ShopState.FlagListScrolling;
            Assert.That(ShopModel.ChangeKey(s), Is.EqualTo(k1), "Update counter and transient animation flags do not re-log");
            s.Gil = 465;
            Assert.That(ShopModel.ChangeKey(s), Is.Not.EqualTo(k1));
            Assert.That(ShopModel.DescribeChange(s, text), Does.Contain("gil=465"));
        }

        [Test]
        public void DriverEnforcesB29AndB85ClickSelectThenConfirm()
        {
            var d = new ShopDriver();
            var s = SampleItemShop(ShopPage.BuyList, activeTab: 0);
            s.ListCursor = 0;
            s.Update = 10;

            // First click on row 2 walks Down twice without confirming (B85).
            d.ClickRow(2, allowConfirm: true, s, now: 1.0);
            Assert.That(d.NextScan(s, shopMaskUp: true, blocked: false, playerActed: false, now: 1.0), Is.EqualTo(ShopDriver.ScanDown));
            // Pace guard: < 5 updates waits.
            s.Update = 13;
            Assert.That(d.NextScan(s, shopMaskUp: true, blocked: false, playerActed: false, now: 1.05), Is.EqualTo(0));
            s.Update = 16;
            s.ListCursor = 1;
            Assert.That(d.NextScan(s, shopMaskUp: true, blocked: false, playerActed: false, now: 1.1), Is.EqualTo(ShopDriver.ScanDown));
            s.Update = 22;
            s.ListCursor = 2;
            Assert.That(d.NextScan(s, shopMaskUp: true, blocked: false, playerActed: false, now: 1.2), Is.EqualTo(0), "stops on arrival without confirming");
            Assert.That(d.Busy, Is.False);

            // Second click on already-selected row 2 confirms.
            d.ClickRow(2, allowConfirm: true, s, now: 1.3);
            Assert.That(d.NextScan(s, shopMaskUp: true, blocked: false, playerActed: false, now: 1.3), Is.EqualTo(ShopDriver.ScanConfirm));
            Assert.That(d.Busy, Is.False);

            // B29: closed shop or blocked state immediately cancels and emits 0.
            d.ClickRow(0, allowConfirm: true, s, now: 2.0);
            Assert.That(d.NextScan(s, shopMaskUp: false, blocked: false, playerActed: false, now: 2.0), Is.EqualTo(0));
            Assert.That(d.Busy, Is.False);

            // Player input cancels an in-flight mouse walk immediately.
            d.ClickRow(0, allowConfirm: true, s, now: 2.5);
            Assert.That(d.NextScan(s, shopMaskUp: true, blocked: false, playerActed: true, now: 2.5), Is.EqualTo(0));
            Assert.That(d.Busy, Is.False);
        }
        [Test]
        public void DriverEnforcesB29AndB85ClickSelectThenConfirm_OneCursorSoundPerWalk()
        {
        var rule = new CursorSoundWalkRule();
            var d = new ShopDriver();
            var s = SampleItemShop(ShopPage.BuyList, activeTab: 0);
            s.ListCursor = 0;
            s.Update = 10;

            // First click on row 2 walks Down twice without confirming (B85).
            rule.Begin(); d.ClickRow(2, allowConfirm: true, s, now: 1.0);
            Assert.That(rule.Tap(d.NextScan(s, shopMaskUp: true, blocked: false, playerActed: false, now: 1.0, out bool q1), q1), Is.EqualTo(ShopDriver.ScanDown));
            // Pace guard: < 5 updates waits.
            s.Update = 13;
            Assert.That(rule.Tap(d.NextScan(s, shopMaskUp: true, blocked: false, playerActed: false, now: 1.05, out bool q2), q2), Is.EqualTo(0));
            s.Update = 16;
            s.ListCursor = 1;
            Assert.That(rule.Tap(d.NextScan(s, shopMaskUp: true, blocked: false, playerActed: false, now: 1.1, out bool q3), q3), Is.EqualTo(ShopDriver.ScanDown));
            s.Update = 22;
            s.ListCursor = 2;
            Assert.That(rule.Tap(d.NextScan(s, shopMaskUp: true, blocked: false, playerActed: false, now: 1.2, out bool q4), q4), Is.EqualTo(0), "stops on arrival without confirming");
            Assert.That(d.Busy, Is.False);

            // Second click on already-selected row 2 confirms.
            rule.Begin(); d.ClickRow(2, allowConfirm: true, s, now: 1.3);
            Assert.That(rule.Tap(d.NextScan(s, shopMaskUp: true, blocked: false, playerActed: false, now: 1.3, out bool q5), q5), Is.EqualTo(ShopDriver.ScanConfirm));
            Assert.That(d.Busy, Is.False);

            // B29: closed shop or blocked state immediately cancels and emits 0.
            rule.Begin(); d.ClickRow(0, allowConfirm: true, s, now: 2.0);
            Assert.That(rule.Tap(d.NextScan(s, shopMaskUp: false, blocked: false, playerActed: false, now: 2.0, out bool q6), q6), Is.EqualTo(0));
            Assert.That(d.Busy, Is.False);

            // Player input cancels an in-flight mouse walk immediately.
            rule.Begin(); d.ClickRow(0, allowConfirm: true, s, now: 2.5);
            Assert.That(rule.Tap(d.NextScan(s, shopMaskUp: true, blocked: false, playerActed: true, now: 2.5, out bool q7), q7), Is.EqualTo(0));
            Assert.That(d.Busy, Is.False);
            rule.AssertOneCursorSoundPerWalk("ShopTests.cs.DriverEnforcesB29AndB85ClickSelectThenConfirm");
        }


        [Test]
        public void DriverDoubleClickConfirmsOnce()
        {
            // Review: a double click on the selected row (or Yes, or the amount's Confirm) starts a second goal from a
            // snapshot that still shows the page the first Confirm is leaving. Its Confirm must wait until the game's
            // page or state moves, or the game takes it in the window the first opened (a second buy).
            var d = new ShopDriver();
            var s = SampleItemShop(ShopPage.BuyList, activeTab: 0);
            s.ListCursor = 1;
            s.CtrlState = 0xa;
            s.Update = 100;
            d.ClickRow(1, allowConfirm: true, s, now: 1.0);
            Assert.That(d.NextScan(s, true, false, false, 1.0), Is.EqualTo(ShopDriver.ScanConfirm));

            d.ClickRow(1, allowConfirm: true, s, now: 1.05);
            s.Update = 101;
            Assert.That(d.NextScan(s, true, false, false, 1.05), Is.EqualTo(0), "second click in the same snapshot");
            s.Update = 108;
            Assert.That(d.NextScan(s, true, false, false, 1.2), Is.EqualTo(0), "page unchanged: the first Confirm is still on its way");

            // The game opened the amount window: the stale goal ends without a tap.
            s.Page = ShopPage.BuyQty;
            s.CtrlState = 0x10;
            s.Update = 112;
            Assert.That(d.NextScan(s, true, false, false, 1.3), Is.EqualTo(0));
            Assert.That(d.Busy, Is.False);

            // Amount Confirm double click: one Confirm.
            d.TapOnPage(ShopDriver.ScanConfirm, s, now: 1.4);
            s.Update = 120;
            Assert.That(d.NextScan(s, true, false, false, 1.4), Is.EqualTo(ShopDriver.ScanConfirm));
            d.TapOnPage(ShopDriver.ScanConfirm, s, now: 1.45);
            s.Update = 126;
            Assert.That(d.NextScan(s, true, false, false, 1.45), Is.EqualTo(0));

            // A Confirm the game ignored (no page or state change) may be sent again after the hold.
            d.TapOnPage(ShopDriver.ScanConfirm, s, now: 1.4 + ShopDriver.CommitHold + 0.1);
            s.Update = 200;
            Assert.That(d.NextScan(s, true, false, false, 1.4 + ShopDriver.CommitHold + 0.1), Is.EqualTo(ShopDriver.ScanConfirm));

            // Two tab clicks on Sell from the list: one Cancel (a second would close the shop).
            var t = SampleItemShop(ShopPage.BuyList, activeTab: 0);
            t.CtrlState = 0xa;
            t.Update = 300;
            d.SwitchTab(1, t, now: 5.0);
            Assert.That(d.NextScan(t, true, false, false, 5.0), Is.EqualTo(ShopDriver.ScanCancel));
            d.SwitchTab(1, t, now: 5.05);
            t.Update = 306;
            Assert.That(d.NextScan(t, true, false, false, 5.05), Is.EqualTo(0));
        }

        [Test]
        public void DriverSwitchesTabsExitsAndNeverBleedsConfirmIntoEquipDialog()
        {
            var d = new ShopDriver();
            var s = SampleItemShop(ShopPage.BuyList, activeTab: 0);
            s.Update = 10;

            // Switch from BuyList to Sell tab: Cancel -> Command(0) -> Right -> Command(1) -> Confirm.
            d.SwitchTab(1, s, now: 1.0);
            Assert.That(d.NextScan(s, true, false, false, 1.0), Is.EqualTo(ShopDriver.ScanCancel));
            s.Update = 20; s.Page = ShopPage.Command; s.CmdCursor = 0;
            Assert.That(d.NextScan(s, true, false, false, 1.1), Is.EqualTo(ShopDriver.ScanRight));
            s.Update = 30; s.CmdCursor = 1;
            Assert.That(d.NextScan(s, true, false, false, 1.2), Is.EqualTo(ShopDriver.ScanConfirm));
            Assert.That(d.Busy, Is.False);

            // AnswerDialog Yes when cursor=1 (No): taps Up first, then Confirm on same dialog.
            var w = SampleWeaponShop(ShopPage.BuyConfirm, activeTab: 0);
            w.CtrlState = 0x12;
            w.Flags |= ShopState.FlagDialogOpen | ShopState.FlagDialogYesNo;
            w.DialogCursor = 1;
            w.Update = 50;
            d.AnswerDialog(yes: true, w, now: 2.0);
            Assert.That(d.NextScan(w, true, false, false, 2.0), Is.EqualTo(ShopDriver.ScanUp));
            // If dialog suddenly advances to EquipConfirm before next step, driver MUST abort cleanly.
            w.Update = 60;
            w.Page = ShopPage.EquipConfirm;
            w.CtrlState = 0x16;
            w.DialogCursor = 0;
            Assert.That(d.NextScan(w, true, false, false, 2.1), Is.EqualTo(0), "must never bleed BuyConfirm into EquipConfirm");
            Assert.That(d.Busy, Is.False);

            // ClickRow while on Command with CmdCursor=2 (Exit) steps to Buy (0) and confirms, then selects row.
            var c = SampleItemShop(ShopPage.Command, activeTab: 2);
            c.CmdCursor = 2;
            c.Update = 100;
            d.ClickRow(1, allowConfirm: true, c, now: 3.0);
            Assert.That(d.NextScan(c, true, false, false, 3.0), Is.EqualTo(ShopDriver.ScanRight)); // (0 - 2 + 3) % 3 == 1 => Right
            c.Update = 110; c.CmdCursor = 0;
            Assert.That(d.NextScan(c, true, false, false, 3.1), Is.EqualTo(ShopDriver.ScanConfirm));
            c.Update = 120; c.Page = ShopPage.BuyList; c.ListCursor = 0;
            Assert.That(d.NextScan(c, true, false, false, 3.2), Is.EqualTo(ShopDriver.ScanDown));
        }

        [Test]
        public void YesNoChoicesStackYesOverNoOnTheRightLikeTheGame()
        {
            // B163: TOMenuDrawYesNoWindow draws "Yes" (cursor 0) above "No" (cursor 1); the cursor moves up/down.
            var root = new VisualElement();
            var view = new ShopView(root, null);
            var text = new FakeText();
            var s = SampleWeaponShop(ShopPage.BuyConfirm, activeTab: 0);
            s.Flags |= ShopState.FlagDialogOpen | ShopState.FlagDialogYesNo;
            s.DialogText = Encoding.UTF8.GetBytes("Buy Flame Saber?");
            s.DialogCursor = 1;
            view.RenderStagedForTest(s, text, classic: false);
            Assert.That(view.Model.DialogModalOpen, Is.True);

            var yes = view.DialogButton(true);
            var no = view.DialogButton(false);
            Assert.That(yes.parent, Is.SameAs(no.parent));
            var row = yes.parent;
            Assert.That(row.IndexOf(yes), Is.LessThan(row.IndexOf(no)), "Yes above No");
            Assert.That(row.style.flexDirection.value, Is.EqualTo(FlexDirection.Column), "stacked, not side by side");
            Assert.That(row.style.alignItems.value, Is.EqualTo(Align.FlexEnd), "on the right of the card");

            Assert.That(no.ClassListContains("shop-modal-btn-selected"), Is.True, "game starts on No");
            Assert.That(yes.ClassListContains("shop-modal-btn-selected"), Is.False);
            s.DialogCursor = 0;
            view.RenderStagedForTest(s, text, classic: true);
            Assert.That(yes.ClassListContains("shop-modal-btn-selected"), Is.True);
            Assert.That(no.ClassListContains("shop-modal-btn-selected"), Is.False);
        }

        [Test]
        public void GameYesNoCursorMapping()
        {
            Assert.That(FFXU.Runtime.UI.GameYesNo.Selected(true, 0), Is.True);
            Assert.That(FFXU.Runtime.UI.GameYesNo.Selected(false, 0), Is.False);
            Assert.That(FFXU.Runtime.UI.GameYesNo.Selected(true, 1), Is.False);
            Assert.That(FFXU.Runtime.UI.GameYesNo.Selected(false, 1), Is.True);
        }

        [Test]
        public void ShopViewRendersStagedItemAndWeaponShopsInBothLooks()
        {
            var root = new VisualElement();
            var view = new ShopView(root, null);
            var text = new FakeText();

            Assert.That(view.Open, Is.False);
            Assert.That(view.RowList.HoverSelects, Is.False, "B70/B85: hover highlights only, never moves game cursor");

            var itemShop = SampleItemShop(ShopPage.BuyList, activeTab: 0);
            view.RenderStagedForTest(itemShop, text, classic: false);
            Assert.That(view.Open, Is.True);
            Assert.That(view.ClassicClassActive, Is.False);
            Assert.That(view.RowList.ShownRows, Is.EqualTo(3));
            Assert.That(view.RowList.RowText(0), Is.EqualTo("Potion"));
            Assert.That(view.RowList.RowGreyed(1), Is.True);

            var weaponShop = SampleWeaponShop(ShopPage.BuyList, activeTab: 0);
            view.RenderStagedForTest(weaponShop, text, classic: true);
            Assert.That(view.Open, Is.True);
            Assert.That(view.ClassicClassActive, Is.True);
            Assert.That(view.Model.Compare.Valid, Is.True);
            Assert.That(view.RowList.ShownRows, Is.EqualTo(2));

            weaponShop.Flags = 0;
            weaponShop.Page = ShopPage.Closed;
            view.RenderStagedForTest(weaponShop, text, classic: false);
            Assert.That(view.Open, Is.False);
        }

        [Test]
        public void HoverPreviewsItemDescriptionAndWeaponCompareWithoutMovingCursor()
        {
            var root = new VisualElement();
            var view = new ShopView(root, null);
            var text = new FakeText();

            var itemShop = SampleItemShop(ShopPage.BuyList, activeTab: 0);
            itemShop.Help = Encoding.UTF8.GetBytes("Restores 200 HP to one ally.");
            view.RenderStagedForTest(itemShop, text, classic: false);
            Assert.That(view.SelectedTitleLabelForTest.text, Is.EqualTo("Potion"));
            Assert.That(view.HelpLabelForTest.text, Is.EqualTo("Restores 200 HP to one ally."));

            // Hovering row 2 (Phoenix Down) updates detail title and help without moving cursor or triggering driver.
            view.SetHoverForTest(2);
            Assert.That(view.SelectedTitleLabelForTest.text, Is.EqualTo("Phoenix Down"));
            Assert.That(view.HelpLabelForTest.text, Is.EqualTo("Revives a KO'd ally."));
            Assert.That(view.Driver.Busy, Is.False);

            view.ClearHoverForTest();
            Assert.That(view.SelectedTitleLabelForTest.text, Is.EqualTo("Potion"));
            Assert.That(view.HelpLabelForTest.text, Is.EqualTo("Restores 200 HP to one ally."));

            // Weapon shop: hovering row 1 (Astral Rod) previews its comparison card; leaving returns to row 0 (Flame Saber).
            var weaponShop = SampleWeaponShop(ShopPage.BuyList, activeTab: 0);
            view.RenderStagedForTest(weaponShop, text, classic: false);
            string selectedTitle = view.SelectedTitleLabelForTest.text;
            Assert.That(selectedTitle, Is.EqualTo("Flame Saber"));

            view.SetHoverForTest(1);
            Assert.That(view.SelectedTitleLabelForTest.text, Is.EqualTo("Astral Rod"));
            Assert.That(view.Model.Compare.SelectedName, Is.EqualTo("Astral Rod"));
            Assert.That(view.Driver.Busy, Is.False);

            view.ClearHoverForTest();
            Assert.That(view.SelectedTitleLabelForTest.text, Is.EqualTo(selectedTitle));
            Assert.That(view.Model.Compare.SelectedName, Is.EqualTo(selectedTitle));
        }

        [Test]
        public void HoverOnCommandTabPreviewsRowZeroHelpAndCloseClearsHover()
        {
            var root = new VisualElement();
            var view = new ShopView(root, null);
            var text = new FakeText();

            var itemShop = SampleItemShop(ShopPage.Command, activeTab: 0);
            itemShop.ListCursor = 0;
            itemShop.Help = Encoding.UTF8.GetBytes("Buy items.");
            view.RenderStagedForTest(itemShop, text, classic: false);
            Assert.That(view.HelpLabelForTest.text, Is.EqualTo("Buy items."));

            // Hovering row 0 while Command tab is focused must show row 0's item help (not the command prompt).
            view.SetHoverForTest(0);
            Assert.That(view.HelpLabelForTest.text, Is.EqualTo("Restores 200 HP to one ally."));

            view.ClearHoverForTest();
            Assert.That(view.HelpLabelForTest.text, Is.EqualTo("Buy items."));

            // Closing the shop clears hover.
            view.SetHoverForTest(2);
            Assert.That(view.HoveredGameIndexForTest, Is.EqualTo(2));
            itemShop.Flags = 0;
            itemShop.Page = ShopPage.Closed;
            view.RenderStagedForTest(itemShop, text, classic: false);
            Assert.That(view.HoveredGameIndexForTest, Is.EqualTo(-1));
        }

        [Test]
        public void SellBatchDismissesTheSoldNoticeAndContinues()
        {
            var s = new ShopState
            {
                Flags = ShopState.FlagOpen | ShopState.FlagWeaponShop | ShopState.FlagReady | ShopState.FlagInputReady,
                Update = 10,
                Page = ShopPage.SellList,
                ActiveTab = 1,
                ListCursor = 0,
                ListCount = 2,
                ListColumns = 1,
                ListVisible = 9,
            };
            s.Sell.Add(new ShopEntry { Id = 0x5000, Flags = ShopEntry.FlagIsGear });
            s.Sell.Add(new ShopEntry { Id = 0x5001, Flags = ShopEntry.FlagIsGear });
            int next = 0;
            var d = new ShopDriver();
            Assert.That(d.StartSellBatch(_ => next, 2, s, 1.0), Is.True);

            s.Update = 20;
            Assert.That(d.NextScan(s, true, false, false, 1.0), Is.EqualTo(ShopDriver.ScanConfirm), "opens the sale");

            s.Page = ShopPage.SellConfirm;
            s.Flags |= ShopState.FlagDialogOpen | ShopState.FlagDialogYesNo;
            s.DialogCursor = 0;
            s.Update = 30;
            Assert.That(d.NextScan(s, true, false, false, 1.2), Is.EqualTo(ShopDriver.ScanConfirm), "answers Yes");

            s.Page = ShopPage.Notice;
            s.Flags = (ushort)(ShopState.FlagOpen | ShopState.FlagWeaponShop | ShopState.FlagReady
                | ShopState.FlagInputReady | ShopState.FlagDialogOpen);
            s.Update = 40;
            Assert.That(d.NextScan(s, true, false, false, 1.4), Is.EqualTo(ShopDriver.ScanConfirm),
                "dismisses the sold notice");
            Assert.That(d.SellingBatch, Is.True, "the notice must not clear the batch");
            Assert.That(d.BatchSoldCount, Is.EqualTo(0));

            next = 1;
            s.Page = ShopPage.SellList;
            s.Flags = (ushort)(ShopState.FlagOpen | ShopState.FlagWeaponShop | ShopState.FlagReady | ShopState.FlagInputReady);
            s.ListCursor = 0;
            s.Update = 50;
            Assert.That(d.NextScan(s, true, false, false, 1.6), Is.EqualTo(ShopDriver.ScanDown));
            Assert.That(d.BatchSoldCount, Is.EqualTo(1), "the sale counts once the list is back");
            Assert.That(d.SellingBatch, Is.True, "the next marked piece is still to sell");
        }
    }
}
