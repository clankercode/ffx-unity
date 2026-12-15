#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using FFXU.Runtime.UI.FieldMenu;

namespace FFXU.Runtime.UI.Battle
{
    /// <summary>
    /// Lane B182 (owner report 2026-12-09 22:00): what the results screen's card says about a piece of gear won, from
    /// the native record <c>ffxu_battle_end_gear</c> writes (24 bytes: <c>u16</c> id, <c>u16</c> name, <c>u8</c>
    /// character, <c>u8</c> kind (1 armour), <c>u8</c> formula, <c>u8</c> power, <c>u8</c> crit, <c>u8</c> slots, four
    /// <c>u16</c> abilities, <c>u16</c> spare, <c>u32</c> sell price). The ability names are the game's (the caller
    /// names the ids). Lane B360 (owner report 2026-12-14 10:08) added the price, the slot dots of a row and the value.
    /// </summary>
    public static class WonGearCard
    {
        public const int RecordBytes = 24;
        public const int Rows = 4;
        /// <summary>
        /// The price word of a record written when no ability price table (`arms_rate.bin` or weapon shop) was loaded:
        /// no value can be given for the piece.
        /// </summary>
        public const uint SellUnknown = 0xffff_ffff;

        public struct Record
        {
            public ushort Id, Name;
            public byte Character, Formula, Power, Crit, Slots;
            public bool Armor;
            public int Ability0, Ability1, Ability2, Ability3;
            /// <summary>What the game's shop pays for the piece (<see cref="SellUnknown"/> until it knows).</summary>
            public uint Sell;

            public int Ability(int i) => i switch { 0 => Ability0, 1 => Ability1, 2 => Ability2, _ => Ability3 };
            public bool SellKnown => Sell != SellUnknown;
        }

        public static Record Read(byte[] buffer, int index)
        {
            int o = index * RecordBytes;
            return new Record
            {
                Id = U16(buffer, o),
                Name = U16(buffer, o + 2),
                Character = buffer[o + 4],
                Armor = buffer[o + 5] != 0,
                Formula = buffer[o + 6],
                Power = buffer[o + 7],
                Crit = buffer[o + 8],
                Slots = buffer[o + 9],
                Ability0 = U16(buffer, o + 10),
                Ability1 = U16(buffer, o + 12),
                Ability2 = U16(buffer, o + 14),
                Ability3 = U16(buffer, o + 16),
                Sell = (uint)(buffer[o + 20] | buffer[o + 21] << 8 | buffer[o + 22] << 16 | buffer[o + 23] << 24),
            };
        }

        /// <summary>The record for the piece listed as <paramref name="id"/> among <paramref name="count"/>, or -1.</summary>
        public static int Find(byte[]? buffer, int count, ushort id)
        {
            if (buffer == null || count <= 0) return -1;
            for (int i = 0; i < count && (i + 1) * RecordBytes <= buffer.Length; i++)
                if (U16(buffer, i * RecordBytes) == id) return i;
            return -1;
        }

        /// <summary>True when two records match in every field (no hash collisions on swap or language change).</summary>
        public static bool Same(in Record a, in Record b) =>
            a.Id == b.Id && a.Name == b.Name && a.Character == b.Character && a.Armor == b.Armor
            && a.Formula == b.Formula && a.Power == b.Power && a.Crit == b.Crit && a.Slots == b.Slots
            && a.Ability0 == b.Ability0 && a.Ability1 == b.Ability1 && a.Ability2 == b.Ability2 && a.Ability3 == b.Ability3
            && a.Sell == b.Sell;

        /// <summary>How many of the four ability places hold an ability.</summary>
        public static int FilledAbilities(in Record r)
        {
            int filled = 0;
            for (int i = 0; i < Rows; i++) if (!GearPiece.Empty(r.Ability(i))) filled++;
            return filled;
        }

        /// <summary>
        /// The slots the piece has for its dots: its slot count, or up to its last ability when the record holds more
        /// (the field menu's rule, <c>EquipmentGear.EffectiveSlots</c>), at most four.
        /// </summary>
        public static int SlotCount(in Record r)
        {
            int last = 0;
            for (int i = 0; i < Rows; i++) if (!GearPiece.Empty(r.Ability(i))) last = i + 1;
            int slots = Math.Max(r.Slots, last);
            return slots > Rows ? Rows : slots;
        }

        /// <summary>
        /// The piece's slots as the field menu's equipment list draws them (<see cref="EquipmentModel.SlotDots"/>): one
        /// dot a slot, filled for an ability and hollow for a free slot, none for a piece without slots.
        /// </summary>
        public static string SlotDots(in Record r) => EquipmentModel.SlotDots(SlotCount(in r), FilledAbilities(in r));

        /// <summary>"Weapon" or "Armour", and whom it is for (empty name: the kind alone).</summary>
        public static string KindLine(in Record r, string? owner) =>
            (r.Armor ? "Armour" : "Weapon") + (!string.IsNullOrEmpty(owner) ? " · for " + owner : "");

        /// <summary>Lane B386: as <see cref="KindLine(in Record, string?)"/>, noting who currently wears a held piece.</summary>
        public static string KindLine(in Record r, string? owner, string? wornBy) =>
            !string.IsNullOrEmpty(wornBy)
                ? (r.Armor ? "Armour" : "Weapon") + " · worn by " + wornBy
                : KindLine(in r, owner);

        /// <summary>
        /// A weapon's power and crit bonus as the Equipment page says them ("Power 16 · Crit +3%"); armour shows
        /// a crit bonus only when it has one. Empty when there is nothing to say.
        /// </summary>
        public static string StatsLine(in Record r)
        {
            if (r.Armor) return r.Crit > 0 ? "Crit +" + r.Crit.ToString(CultureInfo.InvariantCulture) + "%" : "";
            return "Power " + r.Power.ToString(CultureInfo.InvariantCulture)
                + " · Crit +" + r.Crit.ToString(CultureInfo.InvariantCulture) + "%";
        }

        /// <summary>A weapon's unusual damage formula in words (empty for the usual one and for armour).</summary>
        public static string FormulaLine(in Record r) =>
            r.Armor || !GearCompareModel.Unusual(r.Formula) ? "" : GearCompareModel.FormulaWords(r.Formula) ?? "";

        /// <summary>
        /// The piece's slots in order: an ability's name (<paramref name="name"/> names the <c>0x8000 +</c> id), an
        /// empty slot as "· empty slot", and nothing past the slot count. "No ability slots" when it has none.
        /// </summary>
        public static void AbilityLines(in Record r, Func<int, string> name, List<string> into)
        {
            into.Clear();
            int slots = SlotCount(in r);
            for (int i = 0; i < slots; i++)
            {
                int a = r.Ability(i);
                into.Add(GearPiece.Empty(a) ? "· empty slot" : name(a));
            }
            if (into.Count == 0) into.Add("No ability slots");
        }

        private static ushort U16(byte[] b, int o) => (ushort)(b[o] | b[o + 1] << 8);
    }

    /// <summary>
    /// Lane B360 (owner report 2026-12-14 10:08): what a piece of gear won would sell for, as the results screen says
    /// it: the game's own sell price (<c>MenuShop_WeaponSellPrice</c>, what the weapon shop's Sell list shows),
    /// abbreviated from 10,000 gil. Whole numbers in integers, rounded half up:
    /// <list type="bullet">
    /// <item>under 10,000: the whole number with the game's digit groups (<c>9,999</c>);</item>
    /// <item>from 10,000: thousands (<c>10k</c> for 10,000 and 10,499, <c>11k</c> for 10,500, <c>123k</c> for
    /// 123,000, <c>999k</c> for 999,499);</item>
    /// <item>from 999,500, which rounds to a thousand thousands: millions with one decimal, a plain <c>.0</c> dropped
    /// (<c>1M</c> for 999,500 up to 1,049,999, <c>1.1M</c> for 1,050,000, <c>1.2M</c> for 1,150,000).</item>
    /// </list>
    /// </summary>
    public static class SellValue
    {
        /// <summary>After a value, as the shop's lists write a price ("9,999 G").</summary>
        public const string Unit = " G";
        private const long Most = 1_000_000_000_000;

        public static string Abbreviate(long gil)
        {
            if (gil < 0) gil = 0;
            else if (gil > Most) gil = Most;
            if (gil < 10_000) return gil.ToString("N0", CultureInfo.InvariantCulture);
            if (gil + 500 < 1_000_000) return ((gil + 500) / 1000).ToString(CultureInfo.InvariantCulture) + "k";
            long tenths = (gil + 50_000) / 100_000;
            return (tenths / 10).ToString(CultureInfo.InvariantCulture)
                + (tenths % 10 == 0 ? "" : "." + (tenths % 10).ToString(CultureInfo.InvariantCulture)) + "M";
        }

        /// <summary>
        /// A gear row's value: the abbreviated price and the unit; nothing for a piece that cannot be sold or whose
        /// price the game has not loaded yet.
        /// </summary>
        public static string RowText(uint sell, bool known) =>
            known && sell > 0 ? Abbreviate(sell) + Unit : "";

        /// <summary>
        /// A gear row's value: the abbreviated price and the unit; nothing for a piece that cannot be sold or whose
        /// price the game has not loaded yet.
        /// </summary>
        public static string RowText(in WonGearCard.Record r) => RowText(r.Sell, r.SellKnown);

        /// <summary>The card's line: the exact price ("Sells for 12,500 G"); nothing while the price is not known.</summary>
        public static string CardText(uint sell, bool known) =>
            !known ? "" : sell == 0 ? "Cannot be sold" : "Sells for " + sell.ToString("N0", CultureInfo.InvariantCulture) + Unit;

        /// <summary>The card's line: the exact price ("Sells for 12,500 G"); nothing while the price is not known.</summary>
        public static string CardText(in WonGearCard.Record r) => CardText(r.Sell, r.SellKnown);
    }
}
