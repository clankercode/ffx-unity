// FFXU (lane mp-duel-records): duels, the level sync: what a character fights with once both teams are cut to one sphere
// level (the bracket). Whole numbers only, the same in every game.
//
// Ported from the desktop multiplayer mod's PvpSync, which is in the public domain (CC0-1.0 OR Unlicense), and checked
// with its published vectors. What it follows in the game:
//   eiAbmParaGet 0x00A54860: every lit node of the sphere grid adds its amount to the stats its kind names. The eight
//     stats stop at 255 each; HP and MP are counted in node points.
//   MsGetChrAbilityMap 0x00785B60: a stat is the character's base and the grid's, HP points times 50, MP points times 5.
//   MsSetSaveParam 0x007860F0: the percents of what is worn are added up per stat and applied once, then the limits:
//     HP 9999 (99999 with Break HP Limit), MP 999 (9999 with Break MP Limit), stats 1 to 255, evasion 0 to 255.
//
// The sync cuts the grid's points, never the result: L is every sphere level a character has earned, C the bracket, and
// each sum x becomes floor(x * C / L) when L is above C. So a synced stat is always one the game itself could give.
using System;
using System.Collections.Generic;

namespace FFXU.Modding.Net
{
    /// <summary>The eight stats in the game's order.</summary>
    public enum PvpStat { Strength = 0, Defence = 1, Magic = 2, MagicDefence = 3, Agility = 4, Luck = 5, Evasion = 6, Accuracy = 7 }

    /// <summary>A kind of sphere grid node, as the game's table has it: the stats it raises (u16 +0x10: bits 0 to 7 the eight, 8
    /// HP, 9 MP) and by how much (u8 +0x14).</summary>
    public readonly struct NodeKind
    {
        public readonly ushort Mask;
        public readonly byte Amount;
        public NodeKind(ushort mask, byte amount) { Mask = mask; Amount = amount; }
    }

    /// <summary>What the sphere grid gives a character: HP and MP in node points, and the eight stats.</summary>
    public sealed class GridSums
    {
        public readonly int Hp, Mp;
        public readonly byte[] Stats;

        public GridSums(int hp, int mp, byte[] stats) { Hp = hp; Mp = mp; Stats = stats; }

        public static GridSums Zero => new GridSums(0, 0, new byte[PvpSync.StatCount]);
        internal bool Sound => Hp >= 0 && Mp >= 0 && Stats != null && Stats.Length == PvpSync.StatCount;
        public bool Same(GridSums o) => o != null && Hp == o.Hp && Mp == o.Mp && Stats.AsSpan().SequenceEqual(o.Stats);
    }

    /// <summary>A character without grid or gear (ply_save +0x04, +0x08, +0x0C).</summary>
    public readonly struct BaseStats
    {
        public readonly uint Hp, Mp;
        public readonly byte[] Stats;
        public BaseStats(uint hp, uint mp, byte[] stats) { Hp = hp; Mp = mp; Stats = stats; }
    }

    /// <summary>An auto-ability as the game's a_ability table has it: percent (u8 +0x55), the stats it raises (u16 +0x56, bits
    /// as a <see cref="NodeKind"/>'s) and flags (u16 +0x64).</summary>
    public readonly struct GearAbility
    {
        public readonly byte Percent;
        public readonly ushort Mask, Flags;
        public GearAbility(byte percent, ushort mask, ushort flags) { Percent = percent; Mask = mask; Flags = flags; }
    }

    /// <summary>What a weapon and an armour do together.</summary>
    public sealed class GearEffects
    {
        /// <summary>The flags of Break HP Limit and Break MP Limit.</summary>
        public const ushort BreakHp = 0x200, BreakMp = 0x400;
        /// <summary>Where HP and MP are in <see cref="Percent"/>, behind the eight stats.</summary>
        public const int Hp = 8, Mp = 9;

        public readonly int[] Percent = new int[10];
        public readonly bool BreaksHpLimit, BreaksMpLimit;

        /// <summary>The effects of every auto-ability on both pieces.</summary>
        public GearEffects(IEnumerable<GearAbility> abilities)
        {
            int flags = 0;
            foreach (var a in abilities)
            {
                for (int bit = 0; bit < Percent.Length; bit++) if ((a.Mask & 1 << bit) != 0) Percent[bit] += a.Percent;
                flags |= a.Flags;
            }
            BreaksHpLimit = (flags & BreakHp) != 0;
            BreaksMpLimit = (flags & BreakMp) != 0;
        }

        public static GearEffects None => new GearEffects(Array.Empty<GearAbility>());
    }

    /// <summary>What a character fights with.</summary>
    public sealed class SyncedStats
    {
        public readonly uint MaxHp, MaxMp, Hp, Mp;
        public readonly byte[] Stats;
        public SyncedStats(uint maxHp, uint maxMp, uint hp, uint mp, byte[] stats) { MaxHp = maxHp; MaxMp = maxMp; Hp = hp; Mp = mp; Stats = stats; }
    }

    public static class PvpSync
    {
        public const int StatCount = 8;
        /// <summary>The sphere grid in a save: 0x400 nodes, a kind and a bit for each character who lit it.</summary>
        public const int GridNodes = 0x400, GridBytes = GridNodes * 2;
        private const int HpUnit = 50, MpUnit = 5;

        /// <summary>The brackets a challenge offers; 0 is no sync. Any byte is a bracket on the wire.</summary>
        public static IReadOnlyList<byte> Brackets { get; } = Array.AsReadOnly(new byte[] { 0, 30, 50, 70, 100 });
        public const byte DefaultBracket = 50;

        /// <summary>What <paramref name="grid"/> gives character <paramref name="chr"/>. <paramref name="kinds"/> looks a node's
        /// kind up in the player's own game; one it does not have adds nothing.</summary>
        public static GridSums Sums(ReadOnlySpan<byte> grid, int chr, Func<byte, NodeKind?> kinds)
        {
            if (chr < 0 || chr > PvpTeams.LastCharacter) throw new ArgumentOutOfRangeException(nameof(chr));
            int hp = 0, mp = 0;
            var sums = new int[StatCount];
            int nodes = Math.Min(GridNodes, grid.Length / 2);
            for (int i = 0; i < nodes; i++)
            {
                if ((grid[2 * i + 1] & 1 << chr) == 0 || !(kinds(grid[2 * i]) is { } kind)) continue;
                for (int s = 0; s < StatCount; s++) if ((kind.Mask & 1 << s) != 0) sums[s] += kind.Amount;
                if ((kind.Mask & 0x100) != 0) hp += kind.Amount;
                if ((kind.Mask & 0x200) != 0) mp += kind.Amount;
            }
            var stats = new byte[StatCount];
            for (int s = 0; s < StatCount; s++) stats[s] = (byte)Math.Min(sums[s], 0xFF);
            return new GridSums(hp, mp, stats);
        }

        /// <summary>Every sphere level earned (ply_save +0x3B, not spent yet, and +0x3C). Those spent alone stop counting at 101.</summary>
        public static int TotalLevels(byte available, byte spent) => available + spent;

        /// <summary>Whether <paramref name="bracket"/> changes a character of this many levels at all.</summary>
        public static bool Changes(int levels, int bracket) => bracket > 0 && levels > bracket;

        private static int Scale(int points, int levels, int bracket) =>
            points > 0 && Changes(levels, bracket) ? (int)((long)points * bracket / levels) : points;

        /// <summary>What a character of <paramref name="levels"/> keeps of the grid under <paramref name="bracket"/>.</summary>
        public static GridSums Scale(GridSums sums, int levels, int bracket)
        {
            var stats = new byte[StatCount];
            for (int s = 0; s < StatCount; s++) stats[s] = (byte)Scale(sums.Stats[s], levels, bracket);
            return new GridSums(Scale(sums.Hp, levels, bracket), Scale(sums.Mp, levels, bracket), stats);
        }

        /// <summary>The game's own sum of base, grid and gear, and <paramref name="hp"/> and <paramref name="mp"/> cut to the new
        /// most. Asked again with the same <paramref name="sums"/> (already scaled) when gear is changed in the battle.</summary>
        public static SyncedStats Derive(BaseStats from, GridSums sums, GearEffects gear, uint hp, uint mp)
        {
            long maxHp = Math.Clamp(Raised(from.Hp + (long)HpUnit * sums.Hp, gear.Percent[GearEffects.Hp]), 0, gear.BreaksHpLimit ? 99999 : 9999);
            long maxMp = Math.Clamp(Raised(from.Mp + (long)MpUnit * sums.Mp, gear.Percent[GearEffects.Mp]), 0, gear.BreaksMpLimit ? 9999 : 999);
            var stats = new byte[StatCount];
            for (int s = 0; s < StatCount; s++)
                stats[s] = (byte)Math.Clamp(Raised(from.Stats[s] + sums.Stats[s], gear.Percent[s]), s == (int)PvpStat.Evasion ? 0 : 1, 255);
            return new SyncedStats((uint)maxHp, (uint)maxMp, (uint)Math.Min(hp, maxHp), (uint)Math.Min(mp, maxMp), stats);
        }

        // the division first, as the game does it: 9 raised by 5% stays 9
        private static long Raised(long v, int percent) => v * percent / 100 + v;

        /// <summary>A character's stats in a duel: its grid cut to <paramref name="bracket"/>, then <see cref="Derive"/>.</summary>
        public static SyncedStats Sync(BaseStats from, GridSums own, int levels, int bracket, GearEffects gear, uint hp, uint mp) =>
            Derive(from, Scale(own, levels, bracket), gear, hp, mp);
    }
}
