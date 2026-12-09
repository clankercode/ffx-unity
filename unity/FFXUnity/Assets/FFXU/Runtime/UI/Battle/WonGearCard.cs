#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;

namespace FFXU.Runtime.UI.Battle
{
    /// <summary>
    /// Lane B182 (owner report 2026-12-09 22:00): what the results screen's card says about a piece of gear won, from
    /// the native record <c>ffxu_battle_end_gear</c> writes (20 bytes: <c>u16</c> id, <c>u16</c> name, <c>u8</c>
    /// character, <c>u8</c> kind (1 armour), <c>u8</c> formula, <c>u8</c> power, <c>u8</c> crit, <c>u8</c> slots, four
    /// <c>u16</c> abilities, <c>u16</c> spare). The ability names are the game's (the caller names the ids).
    /// </summary>
    public static class WonGearCard
    {
        public const int RecordBytes = 20;
        public const int Rows = 4;

        public struct Record
        {
            public ushort Id, Name;
            public byte Character, Formula, Power, Crit, Slots;
            public bool Armor;
            public int Ability0, Ability1, Ability2, Ability3;

            public int Ability(int i) => i switch { 0 => Ability0, 1 => Ability1, 2 => Ability2, _ => Ability3 };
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
            && a.Ability0 == b.Ability0 && a.Ability1 == b.Ability1 && a.Ability2 == b.Ability2 && a.Ability3 == b.Ability3;

        /// <summary>"Weapon" or "Armour", and whom it is for (empty name: the kind alone).</summary>
        public static string KindLine(in Record r, string? owner) =>
            (r.Armor ? "Armour" : "Weapon") + (!string.IsNullOrEmpty(owner) ? " · for " + owner : "");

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
            int filled = 0;
            for (int i = 0; i < Rows; i++) if (!GearPiece.Empty(r.Ability(i))) filled = i + 1;
            int slots = Math.Min(Rows, Math.Max(r.Slots, filled));
            for (int i = 0; i < slots; i++)
            {
                int a = r.Ability(i);
                into.Add(GearPiece.Empty(a) ? "· empty slot" : name(a));
            }
            if (into.Count == 0) into.Add("No ability slots");
        }

        private static ushort U16(byte[] b, int o) => (ushort)(b[o] | b[o + 1] << 8);
    }
}
