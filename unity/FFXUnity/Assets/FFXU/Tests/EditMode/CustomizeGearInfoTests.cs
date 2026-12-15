// FFXU (lane B410, customize-gear-info): every Customize gear piece names its character (owner), marks worn pieces
// on both rows and the slot card, shows the shortened sell price, and reflects B391 sell/favourite marks.
#nullable enable
using System;
using System.IO;
using System.Text;
using FFXU.Api;
using FFXU.Interop;
using FFXU.Runtime.EquipmentMarks;
using FFXU.Runtime.UI.Battle;
using FFXU.Runtime.UI.FieldMenu;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Tests
{
    public sealed class CustomizeGearInfoTests
    {
        private sealed class FakeText : IExtraMenusText
        {
            public string Kernel(int id) => $"k{id:x4}";
            public string GearName(long record) => $"gear{record & 0xffff:x}";
            public string Member(int index) => index switch
            {
                0 => "Tidus",
                1 => "Yuna",
                2 => "Auron",
                3 => "Kimahri",
                4 => "Wakka",
                5 => "Lulu",
                6 => "Rikku",
                7 => "Seymour",
                8 => "Valefor",
                _ => $"#{index}",
            };
            public string Raw(byte[] bytes) => Encoding.UTF8.GetString(bytes);
        }

        private static Snapshot Snap()
        {
            var s = new Snapshot();
            s.Save.Valid = true;
            for (int i = 0; i < 8; i++)
                s.Save.Members.Add(new PartyMember { Index = (byte)i, Stats = new byte[8], Commands = new byte[12] });
            s.Menus.MainMask = 1u << ExtraMenusState.SlotCustomize;
            return s;
        }

        private static ExtraMenusState SyntheticGearState()
        {
            var st = new ExtraMenusState();
            st.Flags = ExtraMenusState.FlagOpen;
            st.Slot = ExtraMenusState.SlotCustomize;
            st.Focus = ExtraMenusState.FocusCustomizeGear;
            st.KaizouState = 2;
            st.Window[0] = new ExtraMenusWindow { Present = true, Rows = 4, Cursor = 0 };
            st.RowCount = 4;

            // Row 0: Auron's weapon, UNEQUIPPED, 3 slots (1 filled), sell price 2,500 G
            st.Rows[0] = new ExtraMenusRow
            {
                Id = 0x5000, Kind = 0, Flags = ExtraMenusRow.FlagGear, GearName = 0x40, GearCharacter = 2,
            };
            var r0 = ExtraMenusRowExt.Empty;
            r0.A0 = 0x8001; r0.Slots = 3; r0.OwnerChr = 2; r0.EquippedBy = 0xff; r0.SellPrice = 2_500;
            st.RowExt[0] = r0;

            // Row 1: Tidus's weapon, EQUIPPED by Tidus, 2 slots (1 filled), sell price 123,000 G -> "123k G"
            st.Rows[1] = new ExtraMenusRow
            {
                Id = 0x5001, Kind = 0, Flags = ExtraMenusRow.FlagGear, GearName = 0x41, GearCharacter = 0,
            };
            var r1 = ExtraMenusRowExt.Empty;
            r1.A0 = 0x8002; r1.Slots = 2; r1.OwnerChr = 0; r1.EquippedBy = 0; r1.SellPrice = 123_000;
            st.RowExt[1] = r1;

            // Row 2: Yuna's celestial weapon, UNEQUIPPED, unsellable (0 G)
            st.Rows[2] = new ExtraMenusRow
            {
                Id = 0x5002, Kind = 0, Flags = ExtraMenusRow.FlagGear, GearName = 0x42, GearCharacter = 1,
            };
            var r2 = ExtraMenusRowExt.Empty;
            r2.A0 = 0x8003; r2.Slots = 4; r2.GearFlags = 0x04; r2.OwnerChr = 1; r2.EquippedBy = 0xff; r2.SellPrice = 0;
            st.RowExt[2] = r2;

            // Row 3: Kimahri's armour, UNEQUIPPED, unknown sell price (SellUnknown)
            st.Rows[3] = new ExtraMenusRow
            {
                Id = 0x5003, Kind = 1, Flags = ExtraMenusRow.FlagGear, GearName = 0x43, GearCharacter = 3,
            };
            var r3 = ExtraMenusRowExt.Empty;
            r3.A0 = 0x8004; r3.Slots = 3; r3.OwnerChr = 3; r3.EquippedBy = 0xff; r3.SellPrice = ExtraMenusRowExt.SellUnknown;
            st.RowExt[3] = r3;

            st.GearValid = true; st.GearKind = 0; st.GearId = 0x5000; st.GearName = 0x40; st.GearCharacter = 2;
            st.GearExt = r0;
            return st;
        }

        [Test]
        public void WireV3RoundTripsOwnerEquippedAndSellPrice()
        {
            Assert.That(ExtraMenusState.WireVersion, Is.EqualTo(3));
            Assert.That(ExtraMenusState.WireBytes, Is.EqualTo(3300));
            Assert.That(FfxGame.ExtraMenusStateBytes, Is.EqualTo(ExtraMenusState.WireBytes));

            var st = SyntheticGearState();
            var buf = new byte[ExtraMenusState.WireBytes];
            st.Encode(buf);

            var back = new ExtraMenusState();
            Assert.That(back.Parse(buf, buf.Length), Is.True);
            Assert.That((back.RowExt[0].OwnerChr, back.RowExt[0].EquippedBy, back.RowExt[0].SellPrice),
                Is.EqualTo(((byte)2, (byte)0xff, 2_500u)));
            Assert.That((back.RowExt[1].OwnerChr, back.RowExt[1].EquippedBy, back.RowExt[1].SellPrice),
                Is.EqualTo(((byte)0, (byte)0, 123_000u)));
            Assert.That((back.RowExt[2].OwnerChr, back.RowExt[2].SellPrice, back.RowExt[2].SellKnown),
                Is.EqualTo(((byte)1, 0u, true)));
            Assert.That((back.RowExt[3].OwnerChr, back.RowExt[3].SellPrice, back.RowExt[3].SellKnown),
                Is.EqualTo(((byte)3, ExtraMenusRowExt.SellUnknown, false)));
            Assert.That((back.GearExt.OwnerChr, back.GearExt.EquippedBy, back.GearExt.SellPrice),
                Is.EqualTo(((byte)2, (byte)0xff, 2_500u)));

            // Version mismatch (v2) is rejected cleanly
            buf[4] = 2; buf[5] = 0;
            Assert.That(back.Parse(buf, buf.Length), Is.False);
        }

        [Test]
        public void UnequippedPieceNamesItsOwnerAndOnlyWornPieceShowsEquippedMark()
        {
            var st = SyntheticGearState();
            var root = new VisualElement();
            using var page = new CustomizePage(root, null);
            page.RenderStaged(st, Snap(), new FakeText(), classic: false);

            // Unequipped piece MUST still name its owner on both the row and the slot card
            Assert.That(page.Model.Gear[0].Badge, Is.EqualTo("Auron"), "unequipped gear row must still show owner name");
            Assert.That(page.Model.Gear[0].Equipped, Is.False);
            Assert.That(page.Model.PieceWearer, Is.EqualTo("Auron"), "unequipped slot card must still show owner name");
            Assert.That(page.Model.PieceEquipped, Is.False);
            Assert.That(page.GearList.RowElement(0).ClassListContains("equip-row-worn"), Is.False);
            var row0Eq = page.GearList.RowElement(0).Q<Label>(className: "equip-badge-equipped");
            Assert.That(row0Eq?.style.display.value, Is.EqualTo(DisplayStyle.None));
            var cardEq = page.Board.Q<Label>(className: "equip-badge-equipped");
            Assert.That(cardEq, Is.Not.Null);
            Assert.That(cardEq!.style.display.value, Is.EqualTo(DisplayStyle.None), "unequipped card must hide equipped pill");

            // Equipped piece MUST name its owner AND show the equipped mark on the row and slot card
            Assert.That(page.Model.Gear[1].Badge, Is.EqualTo("Tidus"));
            Assert.That(page.Model.Gear[1].Equipped, Is.True);
            Assert.That(page.GearList.RowElement(1).ClassListContains("equip-row-worn"), Is.True, "worn row uses Equip page worn class");
            var row1Eq = page.GearList.RowElement(1).Q<Label>(className: "equip-badge-equipped");
            Assert.That(row1Eq, Is.Not.Null, "worn row must have Equip-style equipped badge");
            Assert.That(row1Eq!.text, Is.EqualTo("Equipped"));
            Assert.That(row1Eq.style.display.value, Is.Not.EqualTo(DisplayStyle.None));

            // All other unequipped rows also name their respective owners
            Assert.That(page.Model.Gear[2].Badge, Is.EqualTo("Yuna"));
            Assert.That(page.Model.Gear[2].Equipped, Is.False);
            Assert.That(page.Model.Gear[3].Badge, Is.EqualTo("Kimahri"));
            Assert.That(page.Model.Gear[3].Equipped, Is.False);

            // Hovering the equipped piece updates the slot card with its equipped pill
            page.RenderStaged(st, Snap(), new FakeText(), classic: false, hover: 1);
            Assert.That(page.Model.PieceWearer, Is.EqualTo("Tidus"));
            Assert.That(page.Model.PieceEquipped, Is.True);
            Assert.That(cardEq.style.display.value, Is.Not.EqualTo(DisplayStyle.None));
            Assert.That(cardEq.text, Is.EqualTo("Equipped"));
        }

        [Test]
        public void SellPricesShowShortenedOnRowsAndExactOnSlotCard()
        {
            var st = SyntheticGearState();
            var root = new VisualElement();
            using var page = new CustomizePage(root, null);
            page.RenderStaged(st, Snap(), new FakeText(), classic: false);

            Assert.That(page.Model.Gear[0].Price, Is.EqualTo("2,500 G"));
            Assert.That(page.Model.Gear[1].Price, Is.EqualTo("123k G"));
            Assert.That(page.Model.Gear[2].Price, Is.Empty, "unsellable piece shows no row price");
            Assert.That(page.Model.Gear[3].Price, Is.Empty, "unknown price shows no row price");

            // Row price labels rendered in DOM
            Assert.That(page.GearList.RowElement(0).Q<Label>(className: "xm-row-price")!.text, Is.EqualTo("2,500 G"));
            Assert.That(page.GearList.RowElement(1).Q<Label>(className: "xm-row-price")!.text, Is.EqualTo("123k G"));
            Assert.That(page.GearList.RowElement(2).Q<Label>(className: "xm-row-price")!.style.display.value, Is.EqualTo(DisplayStyle.None));

            // Slot card exact price
            var cardPrice = page.Board.Q<Label>(className: "xm-board-price");
            Assert.That(cardPrice, Is.Not.Null);
            Assert.That(page.Model.PiecePrice, Is.EqualTo("Sells for 2,500 G"));
            Assert.That(cardPrice!.text, Is.EqualTo("Sells for 2,500 G"));

            page.RenderStaged(st, Snap(), new FakeText(), classic: false, hover: 1);
            Assert.That(page.Model.PiecePrice, Is.EqualTo("Sells for 123,000 G"));
            Assert.That(cardPrice.text, Is.EqualTo("Sells for 123,000 G"));

            page.RenderStaged(st, Snap(), new FakeText(), classic: false, hover: 2);
            Assert.That(page.Model.PiecePrice, Is.EqualTo("Cannot be sold"));
            Assert.That(cardPrice.text, Is.EqualTo("Cannot be sold"));

            page.RenderStaged(st, Snap(), new FakeText(), classic: false, hover: 3);
            Assert.That(page.Model.PiecePrice, Is.Empty);
            Assert.That(cardPrice.style.display.value, Is.EqualTo(DisplayStyle.None));
        }

        [Test]
        public void EquipmentMarksFromStoreShowOnCustomizeRowsAndSlotCard()
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "ffxu-b410-marks-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            try
            {
                var store = new EquipmentMarksStore(tempDir);
                store.SetSaveIdentity("devsave-test");

                var st = SyntheticGearState();
                var id0 = GearIdentity.FromExtraMenusGear(in st.Rows[0], in st.RowExt[0]);
                var id1 = GearIdentity.FromExtraMenusGear(in st.Rows[1], in st.RowExt[1]);
                Assert.That(id0.Valid && id1.Valid, Is.True);
                store.SetMark(in id0, EquipmentMark.ForSale);
                store.SetMark(in id1, EquipmentMark.Favourite);

                var root = new VisualElement();
                using var page = new CustomizePage(root, null);
                page.MarksOverride = store;
                page.RenderStaged(st, Snap(), new FakeText(), classic: false);

                Assert.That(page.Model.Gear[0].Mark, Is.EqualTo(EquipmentMark.ForSale));
                Assert.That(page.Model.Gear[1].Mark, Is.EqualTo(EquipmentMark.Favourite));
                Assert.That(page.Model.Gear[2].Mark, Is.EqualTo(EquipmentMark.None));
                Assert.That(page.Model.PieceMark, Is.EqualTo(EquipmentMark.ForSale));

                var m0 = page.GearList.RowElement(0).Q<Label>(className: "ui-gear-mark")!;
                var m1 = page.GearList.RowElement(1).Q<Label>(className: "ui-gear-mark")!;
                var m2 = page.GearList.RowElement(2).Q<Label>(className: "ui-gear-mark")!;
                Assert.That(m0.style.display.value, Is.Not.EqualTo(DisplayStyle.None));
                Assert.That(m0.text, Is.EqualTo(EquipmentMarkText.ForSaleGlyph));
                Assert.That(m0.ClassListContains("ui-gear-mark-sale"), Is.True);
                Assert.That(m1.style.display.value, Is.Not.EqualTo(DisplayStyle.None));
                Assert.That(m1.text, Is.EqualTo(EquipmentMarkText.FavouriteGlyph));
                Assert.That(m1.ClassListContains("ui-gear-mark-fav"), Is.True);
                Assert.That(m2.style.display.value, Is.EqualTo(DisplayStyle.None));

                var cardMark = page.Board.Q<Label>(className: "ui-gear-mark")!;
                Assert.That(cardMark.style.display.value, Is.Not.EqualTo(DisplayStyle.None));
                Assert.That(cardMark.text, Is.EqualTo(EquipmentMarkText.ForSaleGlyph));

                // Classic look applies cleanly without errors
                page.RenderStaged(st, Snap(), new FakeText(), classic: true, hover: 1);
                Assert.That(page.ClassicClassActive, Is.True);
                Assert.That(cardMark.text, Is.EqualTo(EquipmentMarkText.FavouriteGlyph));
                Assert.That(cardMark.ClassListContains("ui-gear-mark-fav"), Is.True);
            }
            finally
            {
                if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
            }
        }

        [TestCase(0, "0")]
        [TestCase(1, "1")]
        [TestCase(999, "999")]
        [TestCase(9_999, "9,999")]
        [TestCase(10_000, "10k")]
        [TestCase(10_499, "10k")]
        [TestCase(10_500, "11k")]
        [TestCase(123_000, "123k")]
        [TestCase(123_499, "123k")]
        [TestCase(123_500, "124k")]
        [TestCase(999_499, "999k")]
        [TestCase(999_500, "1M")]
        [TestCase(1_049_999, "1M")]
        [TestCase(1_050_000, "1.1M")]
        public void SharedSellValueFormatterHandlesBoundaries(long gil, string expected)
        {
            Assert.That(SellValue.Abbreviate(gil), Is.EqualTo(expected));
        }

        [Test]
        public void SharedSellValueRowAndCardHelpersHandleUnknownAndUnsellable()
        {
            Assert.That(SellValue.RowText(9_999, true), Is.EqualTo("9,999 G"));
            Assert.That(SellValue.RowText(10_000, true), Is.EqualTo("10k G"));
            Assert.That(SellValue.RowText(123_499, true), Is.EqualTo("123k G"));
            Assert.That(SellValue.RowText(0, true), Is.Empty);
            Assert.That(SellValue.RowText(12_500, false), Is.Empty);

            Assert.That(SellValue.CardText(123_499, true), Is.EqualTo("Sells for 123,499 G"));
            Assert.That(SellValue.CardText(0, true), Is.EqualTo("Cannot be sold"));
            Assert.That(SellValue.CardText(12_500, false), Is.Empty);
        }

        [Test]
        public void OutOfRangeOrUnownedOwnerShowsNoNameAndAeonOwnerShowsItsName()
        {
            var st = SyntheticGearState();
            // Row 0: out-of-range owner byte 18 (past the 18 party+aeon slots), unequipped
            st.Rows[0].GearCharacter = 18;
            var r0 = st.RowExt[0]; r0.OwnerChr = 18; r0.EquippedBy = 0xff; st.RowExt[0] = r0;
            st.GearCharacter = 18; st.GearExt = r0;
            // Row 1: out-of-range owner byte 0xfe, unequipped
            st.Rows[1].GearCharacter = 0xfe;
            var r1 = st.RowExt[1]; r1.OwnerChr = 0xfe; r1.EquippedBy = 0xff; st.RowExt[1] = r1;
            // Row 2: explicitly unowned (0xff)
            st.Rows[2].GearCharacter = 0xff;
            var r2 = st.RowExt[2]; r2.OwnerChr = 0xff; r2.EquippedBy = 0xff; st.RowExt[2] = r2;
            // Row 3: aeon-only piece (Valefor, index 8)
            st.Rows[3].GearCharacter = 8;
            var r3 = st.RowExt[3]; r3.OwnerChr = 8; r3.EquippedBy = 0xff; st.RowExt[3] = r3;

            var root = new VisualElement();
            using var page = new CustomizePage(root, null);
            page.RenderStaged(st, Snap(), new FakeText(), classic: false);

            Assert.That(page.Model.Gear[0].Badge, Is.Empty, "owner index 18 is out of range and must show no name");
            Assert.That(page.Model.PieceWearer, Is.Empty, "slot card must hide out-of-range owner index");
            Assert.That(page.Model.Gear[1].Badge, Is.Empty, "owner byte 0xfe must show no name");
            Assert.That(page.Model.Gear[2].Badge, Is.Empty, "unowned piece (0xff) must show no name");
            Assert.That(page.Model.Gear[3].Badge, Is.EqualTo("Valefor"), "aeon-only piece shows its aeon name");

            page.RenderStaged(st, Snap(), new FakeText(), classic: false, hover: 1);
            Assert.That(page.Model.PieceWearer, Is.Empty);
            page.RenderStaged(st, Snap(), new FakeText(), classic: false, hover: 2);
            Assert.That(page.Model.PieceWearer, Is.Empty);
            page.RenderStaged(st, Snap(), new FakeText(), classic: false, hover: 3);
            Assert.That(page.Model.PieceWearer, Is.EqualTo("Valefor"));
        }

        [Test]
        public void EquippedChangeUpdatesRowAndCardWithoutReopenAndChangesRebuildKey()
        {
            var st = SyntheticGearState();
            var snap = Snap();
            var bufBefore = new byte[ExtraMenusState.WireBytes];
            st.Encode(bufBefore);
            ulong keyBefore = ExtraStyledPage.Key(bufBefore, bufBefore.Length, snap, hover: -1, scroll: -1, classic: false, language: "en");

            var root = new VisualElement();
            using var page = new CustomizePage(root, null);
            page.RenderStaged(st, snap, new FakeText(), classic: false);
            var row0Eq = page.GearList.RowElement(0).Q<Label>(className: "equip-badge-equipped")!;
            var row1Eq = page.GearList.RowElement(1).Q<Label>(className: "equip-badge-equipped")!;
            var cardEq = page.Board.Q<Label>(className: "equip-badge-equipped")!;
            Assert.That(row0Eq.style.display.value, Is.EqualTo(DisplayStyle.None));
            Assert.That(row1Eq.style.display.value, Is.Not.EqualTo(DisplayStyle.None));
            Assert.That(cardEq.style.display.value, Is.EqualTo(DisplayStyle.None));

            // Equip row 0 on Auron (2) and unequip row 1 without closing Customize
            var r0 = st.RowExt[0]; r0.EquippedBy = 2; st.RowExt[0] = r0;
            var r1 = st.RowExt[1]; r1.EquippedBy = 0xff; st.RowExt[1] = r1;
            st.GearExt = r0;

            var bufAfter = new byte[ExtraMenusState.WireBytes];
            st.Encode(bufAfter);
            ulong keyAfter = ExtraStyledPage.Key(bufAfter, bufAfter.Length, snap, hover: -1, scroll: -1, classic: false, language: "en");
            Assert.That(keyAfter, Is.Not.EqualTo(keyBefore), "equip change in FXXM must invalidate rebuild key");

            page.RenderStaged(st, snap, new FakeText(), classic: false);
            Assert.That(page.Model.Gear[0].Equipped, Is.True);
            Assert.That(page.Model.Gear[1].Equipped, Is.False);
            Assert.That(page.Model.PieceEquipped, Is.True);
            Assert.That(page.GearList.RowElement(0).ClassListContains("equip-row-worn"), Is.True);
            Assert.That(page.GearList.RowElement(1).ClassListContains("equip-row-worn"), Is.False);
            Assert.That(row0Eq.style.display.value, Is.Not.EqualTo(DisplayStyle.None));
            Assert.That(row1Eq.style.display.value, Is.EqualTo(DisplayStyle.None));
            Assert.That(cardEq.style.display.value, Is.Not.EqualTo(DisplayStyle.None));
        }

        private sealed class JpText : IExtraMenusText
        {
            public string Kernel(int id) => $"k{id:x4}";
            public string GearName(long record) => $"gear{record & 0xffff:x}";
            public string Member(int index) => index switch
            {
                0 => "ティーダ",
                1 => "ユウナ",
                2 => "アーロン",
                3 => "キマリ",
                _ => $"#{index}",
            };
            public string Raw(byte[] bytes) => Encoding.UTF8.GetString(bytes);
        }

        [Test]
        public void OwnerNamesFollowGameLanguageAndInvalidateRebuildKey()
        {
            var st = SyntheticGearState();
            var snap = Snap();
            var buf = new byte[ExtraMenusState.WireBytes];
            st.Encode(buf);
            ulong keyEn = ExtraStyledPage.Key(buf, buf.Length, snap, hover: -1, scroll: -1, classic: false, language: "en");
            ulong keyJp = ExtraStyledPage.Key(buf, buf.Length, snap, hover: -1, scroll: -1, classic: false, language: "jp");
            Assert.That(keyJp, Is.Not.EqualTo(keyEn), "language change must invalidate rebuild key");

            var root = new VisualElement();
            using var page = new CustomizePage(root, null);
            page.RenderStaged(st, snap, new JpText(), classic: false);
            Assert.That(page.Model.Gear[0].Badge, Is.EqualTo("アーロン"));
            Assert.That(page.Model.Gear[1].Badge, Is.EqualTo("ティーダ"));
            Assert.That(page.Model.Gear[3].Badge, Is.EqualTo("キマリ"));
            Assert.That(page.Model.PieceWearer, Is.EqualTo("アーロン"));
        }

        [Test]
        public void StylesheetsImportWithoutErrors()
        {
            var aeonSheet = Resources.Load<StyleSheet>("ffxu-aeon-pages");
            var baseSheet = Resources.Load<StyleSheet>("ffxu");
            Assert.That(aeonSheet, Is.Not.Null);
            Assert.That(baseSheet, Is.Not.Null);
            Assert.That(aeonSheet!.importedWithErrors, Is.False);
            Assert.That(baseSheet!.importedWithErrors, Is.False);
        }
    }
}
