// FFXU (lane B272, battle-info): lasting battle statuses decoded from the battle actor's status mask,
// and enemy overdrive gauge visibility rules matching FFX's TOBtlDrawEnemyLimit / MsGetChrLimitBarFlag.
#nullable enable
using System;
using System.Collections.Generic;

namespace FFXU.Runtime.UI.Battle
{
    /// <summary>Visual grouping for a battle status pill (controls its colour class in ffxu-battle.uss).</summary>
    public enum BattleStatusKind : byte
    {
        Buff = 0,
        NulFire = 1,
        NulWater = 2,
        NulLightning = 3,
        NulIce = 4,
        Stance = 5,
        Break = 6,
        Debuff = 7,
    }

    /// <summary>One lasting battle status backed by a bit of <see cref="BattlerInfo.StatusMask"/>.</summary>
    public readonly struct BattleStatusDef
    {
        public readonly int Bit;
        /// <summary>Canonical lowercase identifier for Lua (<c>ffxu.state.battlers[i].statuses</c>).</summary>
        public readonly string Id;
        /// <summary>Full short name shown in the aiming info strip.</summary>
        public readonly string Label;
        /// <summary>Compact tag shown beside a target's name in the target list.</summary>
        public readonly string ShortLabel;
        public readonly BattleStatusKind Kind;

        public BattleStatusDef(int bit, string id, string label, string shortLabel, BattleStatusKind kind)
        {
            Bit = bit;
            Id = id;
            Label = label;
            ShortLabel = shortLabel;
            Kind = kind;
        }

        public ulong Mask => 1UL << Bit;

        public string CssClass => Kind switch
        {
            BattleStatusKind.Buff => "status-pill-buff",
            BattleStatusKind.NulFire => "status-pill-nul-fire",
            BattleStatusKind.NulWater => "status-pill-nul-water",
            BattleStatusKind.NulLightning => "status-pill-nul-lightning",
            BattleStatusKind.NulIce => "status-pill-nul-ice",
            BattleStatusKind.Stance => "status-pill-stance",
            BattleStatusKind.Break => "status-pill-break",
            _ => "status-pill-debuff",
        };
    }

    /// <summary>
    /// Lane B272: every lasting battle status the game keeps on a battle actor (<c>+0x606</c> bits 0..11,
    /// <c>+0x608..+0x614</c> counters 0..12, <c>+0x616</c> bits 0..14; <c>upstream/ffx-rust/docs/formats/battle.md</c>),
    /// ordered for readable display (buffs, elemental Nuls, stances, breaks, ailments). Internal flags (Scan/Libra bit
    /// 25, unused move memory bit 29, Eject bit 33) are excluded from <see cref="All"/>.
    /// </summary>
    public static class BattleStatuses
    {
        // Bit indices in BattlerInfo.StatusMask (40 bits total, matching native battle.rs read_status_mask):
        //   0..11: +0x606 (0 KO, 1 Zombie, 2 Petrify, 3 Poison, 4 PowerBrk, 5 MagicBrk, 6 ArmorBrk, 7 MentalBrk,
        //                  8 Confuse, 9 Berserk, 10 Provoke, 11 Threaten)
        //  12..24: +0x608..+0x614 (12 Sleep, 13 Silence, 14 Darkness, 15 Shell, 16 Protect, 17 Reflect,
        //                          18 NulTide, 19 NulBlaze, 20 NulShock, 21 NulFrost, 22 Regen, 23 Haste, 24 Slow)
        //  25..39: +0x616 (25 Scan, 26 DistillPwr, 27 DistillMana, 28 DistillSpd, 29 unused, 30 DistillAbil,
        //                  31 Shield, 32 Boost, 33 Eject, 34 Auto-Life, 35 Curse, 36 Defend, 37 Guard, 38 Sentinel, 39 Doom)
        public const int BitKo = 0;
        public const int BitZombie = 1;
        public const int BitPetrify = 2;
        public const int BitPoison = 3;
        public const int BitPowerBreak = 4;
        public const int BitMagicBreak = 5;
        public const int BitArmorBreak = 6;
        public const int BitMentalBreak = 7;
        public const int BitConfuse = 8;
        public const int BitBerserk = 9;
        public const int BitProvoke = 10;
        public const int BitThreaten = 11;
        public const int BitSleep = 12;
        public const int BitSilence = 13;
        public const int BitDarkness = 14;
        public const int BitShell = 15;
        public const int BitProtect = 16;
        public const int BitReflect = 17;
        public const int BitNulTide = 18;
        public const int BitNulBlaze = 19;
        public const int BitNulShock = 20;
        public const int BitNulFrost = 21;
        public const int BitRegen = 22;
        public const int BitHaste = 23;
        public const int BitSlow = 24;
        public const int BitScan = 25;
        public const int BitDistillPower = 26;
        public const int BitDistillMana = 27;
        public const int BitDistillSpeed = 28;
        public const int BitDistillAbility = 30;
        public const int BitShield = 31;
        public const int BitBoost = 32;
        public const int BitEject = 33;
        public const int BitAutoLife = 34;
        public const int BitCurse = 35;
        public const int BitDefend = 36;
        public const int BitGuard = 37;
        public const int BitSentinel = 38;
        public const int BitDoom = 39;

        /// <summary>Lane B375: one of the 13 status duration counters at actor <c>+0x608..+0x614</c>.</summary>
        public readonly struct CountedStatusDef
        {
            public readonly int Slot;
            public readonly int Bit;
            public readonly string Id;
            public readonly string ShortTag;
            /// <summary>True when FFX's <c>STATUS_COUNT_EFFECTS</c> table (<c>0x00c42464</c>) counts this status down by turns
            /// (flags bit 0 before-turn or bit 2 after-turn); false for the four Nul elements (flags 0x00, hit-absorbed).</summary>
            public readonly bool TurnCounted;
            public readonly BattleStatusKind Kind;

            public CountedStatusDef(int slot, int bit, string id, string shortTag, bool turnCounted, BattleStatusKind kind)
            {
                Slot = slot;
                Bit = bit;
                Id = id;
                ShortTag = shortTag;
                TurnCounted = turnCounted;
                Kind = kind;
            }
        }

        /// <summary>Lane B375: max finite counter value in <c>+0x608..+0x614</c> (0 = off, 1..253 = finite turns, 254/255 = forever).</summary>
        public const int FiniteCounterMax = 0xfd;

        /// <summary>Lane B375: true when a raw <c>+0x608..+0x614</c> byte represents a finite countdown (<c>1..253</c>).</summary>
        public static bool IsFiniteCounter(int raw) => raw >= 1 && raw <= FiniteCounterMax;

        /// <summary>
        /// Lane B375: all 13 status counter slots (<c>+0x608..+0x614</c>) in actor-memory order, with their
        /// <c>STATUS_COUNT_EFFECTS</c> (<c>0x00c42464</c>) turn-countdown classification.
        /// </summary>
        public static readonly CountedStatusDef[] Counted =
        {
            new CountedStatusDef(0, BitSleep, "sleep", "SLP", true, BattleStatusKind.Debuff),
            new CountedStatusDef(1, BitSilence, "silence", "SIL", true, BattleStatusKind.Debuff),
            new CountedStatusDef(2, BitDarkness, "darkness", "DRK", true, BattleStatusKind.Debuff),
            new CountedStatusDef(3, BitShell, "shell", "SHL", true, BattleStatusKind.Buff),
            new CountedStatusDef(4, BitProtect, "protect", "PRO", true, BattleStatusKind.Buff),
            new CountedStatusDef(5, BitReflect, "reflect", "REF", true, BattleStatusKind.Buff),
            new CountedStatusDef(6, BitNulTide, "nul_tide", "N·WTR", false, BattleStatusKind.NulWater),
            new CountedStatusDef(7, BitNulBlaze, "nul_blaze", "N·FIR", false, BattleStatusKind.NulFire),
            new CountedStatusDef(8, BitNulShock, "nul_shock", "N·LTN", false, BattleStatusKind.NulLightning),
            new CountedStatusDef(9, BitNulFrost, "nul_frost", "N·ICE", false, BattleStatusKind.NulIce),
            new CountedStatusDef(10, BitRegen, "regen", "RGN", true, BattleStatusKind.Buff),
            new CountedStatusDef(11, BitHaste, "haste", "HST", true, BattleStatusKind.Buff),
            new CountedStatusDef(12, BitSlow, "slow", "SLW", true, BattleStatusKind.Debuff),
        };

        private static readonly string[] SmallNumbers = BuildSmallNumbers();
        private static readonly string[] DoomBadgeLabels = BuildPrefixedLabels("DOOM ");
        private static readonly string[][] CountedBadgeLabels = BuildCountedBadgeLabels();
        private static readonly string[] DoomChipLabels = BuildDoomChipLabels();

        private static string[] BuildSmallNumbers()
        {
            var a = new string[256];
            for (int i = 0; i < a.Length; i++) a[i] = i.ToString(System.Globalization.CultureInfo.InvariantCulture);
            return a;
        }

        private static string[] BuildPrefixedLabels(string prefix)
        {
            var a = new string[256];
            for (int i = 0; i < a.Length; i++) a[i] = prefix + SmallNumbers[i];
            return a;
        }

        private static string[][] BuildCountedBadgeLabels()
        {
            var t = new string[Counted.Length][];
            for (int k = 0; k < Counted.Length; k++)
                t[k] = BuildPrefixedLabels(Counted[k].ShortTag + " ");
            return t;
        }

        /// <summary>Lane B387: the Doom chip's texts, <c>"Doom (N)"</c> for every count a byte can hold.</summary>
        private static string[] BuildDoomChipLabels()
        {
            var a = new string[256];
            for (int i = 0; i < a.Length; i++) a[i] = "Doom (" + SmallNumbers[i] + ")";
            return a;
        }

        /// <summary>Zero-allocation decimal string for a byte counter (<c>0..255</c>).</summary>
        public static string CachedCount(int value) =>
            (uint)value < (uint)SmallNumbers.Length ? SmallNumbers[value] : value.ToString(System.Globalization.CultureInfo.InvariantCulture);

        /// <summary>
        /// Lane B387: the countdown a status chip shows with Doom: <see cref="BattlerInfo.DoomCounter"/> (<c>+0x5c8</c>),
        /// the count B375's over-head badge reads; 0 when the battler has no Doom or its view carries no counters.
        /// </summary>
        public static int DoomChipCount(BattlerInfo? b) => b is { HasDoom: true, HasStatusCounters: true } ? b.DoomCounter : 0;

        /// <summary>Lane B387: zero-allocation Doom chip text, <c>"Doom (N)"</c>.</summary>
        public static string FormatDoomChip(int count)
        {
            int c = count < 0 ? 0 : count > 255 ? 255 : count;
            return DoomChipLabels[c];
        }

        /// <summary>
        /// Lane B387: the text of a status chip for <paramref name="def"/>: its own <paramref name="label"/> (long or short),
        /// or the Doom chip with its countdown where the status is Doom and a count is known (<c>0</c>: the plain label,
        /// as before). Zero-allocation.
        /// </summary>
        public static string ChipText(in BattleStatusDef def, string label, int doomCount) =>
            def.Bit == BitDoom && doomCount > 0 ? FormatDoomChip(doomCount) : label;

        /// <summary>
        /// Lane B424: full status name for hover tooltips (unabbreviated Breaks/Distills, and <c>"Doom (N)"</c>
        /// when Doom has a live countdown). Zero-allocation.
        /// </summary>
        public static string TooltipName(in BattleStatusDef def, int doomCount)
        {
            if (def.Bit == BitDoom && doomCount > 0) return FormatDoomChip(doomCount);
            return def.Bit switch
            {
                BitDistillPower => "Distill Power",
                BitDistillMana => "Distill Mana",
                BitDistillSpeed => "Distill Speed",
                BitDistillAbility => "Distill Ability",
                BitPowerBreak => "Power Break",
                BitMagicBreak => "Magic Break",
                BitArmorBreak => "Armor Break",
                BitMentalBreak => "Mental Break",
                _ => def.Label,
            };
        }

        /// <summary>Zero-allocation badge text for Doom (<c>"DOOM N"</c>, or bare <c>"N"</c> in Classic).</summary>
        public static string FormatDoomBadge(int count, bool classic)
        {
            int c = count < 0 ? 0 : count > 255 ? 255 : count;
            return classic ? SmallNumbers[c] : DoomBadgeLabels[c];
        }

        /// <summary>Zero-allocation badge text for a finite counted status slot (<c>0..12</c>).</summary>
        public static string FormatCountedBadge(int slot, int count)
        {
            if ((uint)slot >= (uint)CountedBadgeLabels.Length) return CachedCount(count);
            int c = count < 0 ? 0 : count > 255 ? 255 : count;
            return CountedBadgeLabels[slot][c];
        }

        /// <summary>Displayed lasting statuses in UI/Lua order.</summary>
        public static readonly BattleStatusDef[] All =
        {
            // Defensive & speed buffs
            new BattleStatusDef(BitProtect, "protect", "Protect", "Pro", BattleStatusKind.Buff),
            new BattleStatusDef(BitShell, "shell", "Shell", "Shl", BattleStatusKind.Buff),
            new BattleStatusDef(BitReflect, "reflect", "Reflect", "Ref", BattleStatusKind.Buff),
            new BattleStatusDef(BitHaste, "haste", "Haste", "Hst", BattleStatusKind.Buff),
            new BattleStatusDef(BitRegen, "regen", "Regen", "Rgn", BattleStatusKind.Buff),
            new BattleStatusDef(BitAutoLife, "auto_life", "Auto-Life", "ALife", BattleStatusKind.Buff),
            // Elemental Nuls
            new BattleStatusDef(BitNulBlaze, "nul_blaze", "NulBlaze", "N·Fir", BattleStatusKind.NulFire),
            new BattleStatusDef(BitNulTide, "nul_tide", "NulTide", "N·Wtr", BattleStatusKind.NulWater),
            new BattleStatusDef(BitNulShock, "nul_shock", "NulShock", "N·Ltn", BattleStatusKind.NulLightning),
            new BattleStatusDef(BitNulFrost, "nul_frost", "NulFrost", "N·Ice", BattleStatusKind.NulIce),
            // Stances & Distills
            new BattleStatusDef(BitShield, "shield", "Shield", "Shld", BattleStatusKind.Stance),
            new BattleStatusDef(BitBoost, "boost", "Boost", "Bst", BattleStatusKind.Stance),
            new BattleStatusDef(BitDefend, "defend", "Defend", "Def", BattleStatusKind.Stance),
            new BattleStatusDef(BitGuard, "guard", "Guard", "Grd", BattleStatusKind.Stance),
            new BattleStatusDef(BitSentinel, "sentinel", "Sentinel", "Snt", BattleStatusKind.Stance),
            new BattleStatusDef(BitDistillPower, "distill_power", "Distill Pwr", "D·Pwr", BattleStatusKind.Stance),
            new BattleStatusDef(BitDistillMana, "distill_mana", "Distill Mana", "D·Mna", BattleStatusKind.Stance),
            new BattleStatusDef(BitDistillSpeed, "distill_speed", "Distill Spd", "D·Spd", BattleStatusKind.Stance),
            new BattleStatusDef(BitDistillAbility, "distill_ability", "Distill Abil", "D·Abl", BattleStatusKind.Stance),
            // Breaks
            new BattleStatusDef(BitPowerBreak, "power_break", "Power Brk", "P·Brk", BattleStatusKind.Break),
            new BattleStatusDef(BitMagicBreak, "magic_break", "Magic Brk", "M·Brk", BattleStatusKind.Break),
            new BattleStatusDef(BitArmorBreak, "armor_break", "Armor Brk", "A·Brk", BattleStatusKind.Break),
            new BattleStatusDef(BitMentalBreak, "mental_break", "Mental Brk", "Mn·Brk", BattleStatusKind.Break),
            // Ailments & debuffs
            new BattleStatusDef(BitKo, "ko", "KO", "KO", BattleStatusKind.Debuff),
            new BattleStatusDef(BitPetrify, "petrify", "Petrify", "Stone", BattleStatusKind.Debuff),
            new BattleStatusDef(BitPoison, "poison", "Poison", "Psn", BattleStatusKind.Debuff),
            new BattleStatusDef(BitZombie, "zombie", "Zombie", "Zmb", BattleStatusKind.Debuff),
            new BattleStatusDef(BitSleep, "sleep", "Sleep", "Slp", BattleStatusKind.Debuff),
            new BattleStatusDef(BitSilence, "silence", "Silence", "Sil", BattleStatusKind.Debuff),
            new BattleStatusDef(BitDarkness, "darkness", "Darkness", "Drk", BattleStatusKind.Debuff),
            new BattleStatusDef(BitSlow, "slow", "Slow", "Slw", BattleStatusKind.Debuff),
            new BattleStatusDef(BitConfuse, "confuse", "Confuse", "Cnf", BattleStatusKind.Debuff),
            new BattleStatusDef(BitBerserk, "berserk", "Berserk", "Bsk", BattleStatusKind.Debuff),
            new BattleStatusDef(BitProvoke, "provoke", "Provoke", "Prv", BattleStatusKind.Debuff),
            new BattleStatusDef(BitThreaten, "threaten", "Threaten", "Thr", BattleStatusKind.Debuff),
            new BattleStatusDef(BitCurse, "curse", "Curse", "Crs", BattleStatusKind.Debuff),
            new BattleStatusDef(BitDoom, "doom", "Doom", "Doom", BattleStatusKind.Debuff),
        };

        /// <summary>Bitmask of all statuses shown in UI and exposed in Lua (excludes Scan/Libra, unused, Eject).</summary>
        public static readonly ulong DisplayMask = ComputeDisplayMask();

        private static ulong ComputeDisplayMask()
        {
            ulong m = 0;
            for (int i = 0; i < All.Length; i++) m |= All[i].Mask;
            return m;
        }

        /// <summary>All CSS colour classes used on status pills, for toggling without allocation.</summary>
        public static readonly string[] AllCssClasses =
        {
            "status-pill-buff",
            "status-pill-nul-fire",
            "status-pill-nul-water",
            "status-pill-nul-lightning",
            "status-pill-nul-ice",
            "status-pill-stance",
            "status-pill-break",
            "status-pill-debuff",
        };

        /// <summary>Collects the definitions set in <paramref name="mask"/> into <paramref name="into"/> (allocation-free).</summary>
        public static int Collect(ulong mask, List<BattleStatusDef> into)
        {
            into.Clear();
            ulong shown = mask & DisplayMask;
            if (shown == 0) return 0;
            for (int i = 0; i < All.Length; i++)
            {
                if ((shown & All[i].Mask) != 0) into.Add(All[i]);
            }
            return into.Count;
        }

        /// <summary>Formats active displayed status labels separated by <c>" · "</c>, or <c>""</c> when none.</summary>
        public static string FormatLabels(ulong mask)
        {
            ulong shown = mask & DisplayMask;
            if (shown == 0) return "";
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < All.Length; i++)
            {
                if ((shown & All[i].Mask) == 0) continue;
                if (sb.Length > 0) sb.Append("  ·  ");
                sb.Append(All[i].Label);
            }
            return sb.ToString();
        }
    }

    /// <summary>
    /// Lane B272: whether an enemy's Overdrive gauge should be shown, matching FFX's <c>TOBtlDrawEnemyLimit</c>
    /// (<c>0x008933c0</c>) and <c>MsGetChrLimitBarFlag</c> (<c>0x00795250</c>).
    /// </summary>
    public static class EnemyLimitRules
    {
        /// <summary>The two magic files during which <c>MsGetChrLimitBarFlag</c> hides all overdrive bars.</summary>
        public const int NoBarMagic1 = 0x130;
        public const int NoBarMagic2 = 0x254;

        /// <summary>
        /// True when <paramref name="b"/> is a living monster whose game limit-bar flag (<c>+0x718</c>
        /// <c>STAT_LIMIT_BAR_FLAG</c>, <c>+0x719</c> <c>STAT_LIMIT_BAR_FLAG_CAM</c>, <c>+0x15</c>, <c>+0x40 != 0</c>)
        /// is set, its gauge has a positive max, combat is active, and neither no-bar magic file is playing.
        /// </summary>
        public static bool ShouldShow(BattlerInfo? b, bool battleActive, int magicId)
        {
            if (b == null || !battleActive || !b.Monster || b.Dead || b.NotTarget || !b.LimitBar || b.LimitMax <= 0)
                return false;
            return magicId != NoBarMagic1 && magicId != NoBarMagic2;
        }

        /// <summary>Fill ratio in <c>[0..1]</c> for an enemy's overdrive gauge.</summary>
        public static float Fill(BattlerInfo? b)
        {
            if (b == null || b.LimitMax <= 0) return 0f;
            float r = (float)b.Limit / b.LimitMax;
            return r < 0f ? 0f : r > 1f ? 1f : r;
        }
    }
}
