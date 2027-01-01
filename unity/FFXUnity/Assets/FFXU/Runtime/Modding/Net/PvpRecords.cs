// FFXU (lane mp-duel-records): duels, the records that travel: a team as its owner's game sends it (layout version 2), and
// the opponent block of a duel's Start. Everything is little-endian.
//
//   team:   u8 2 (the version) | u8 n (1 to 3) | n records | the commands the party shares (32) | the bag: 112 u16, 112 u8
//   record: u8 chr | ply_save (148, stats already synced) | weapon worn (22) | armour worn (22), zeros for none
//           | abilities learnt (12) | name (20) | sums | u8 n, n weapons (22 each) | u8 n, n armours; 16 of a kind at most,
//           the one worn first
//   sums:   u32 hp | u32 mp | u8 stats[8]: the owner's grid, cut to the bracket; both words at most 0x7FFFFFFF
//   block:  u8 mode (0) | u8 bracket | u32 duel | u8 n | n x u8 chr (A's picks) | u8 flags (0) | n sums (A's) | team B
//
// Ported from the desktop multiplayer mod's PvpWire and PvpBag, which are in the public domain (CC0-1.0 OR Unlicense), and
// checked with its published vectors. The sender is a stranger: whatever is not exactly this is refused with a reason.
using System;
using System.Collections.Generic;
using System.Linq;

namespace FFXU.Modding.Net
{
    /// <summary>The items of a save: 112 ids and 112 counts, 336 bytes. The same bytes go into a duel's hash.</summary>
    public sealed class PvpBag
    {
        public const int Slots = 0x70, IdBytes = Slots * 2, Bytes = IdBytes + Slots;
        private readonly byte[] _bytes = new byte[Bytes];

        public static PvpBag Empty => new PvpBag();

        /// <summary>From a save's two tables: <paramref name="ids"/> (224 bytes) and <paramref name="counts"/> (112).</summary>
        public static PvpBag From(ReadOnlySpan<byte> ids, ReadOnlySpan<byte> counts)
        {
            if (ids.Length != IdBytes || counts.Length != Slots) throw new ArgumentException("a bag is 112 ids and 112 counts");
            var bag = new PvpBag();
            ids.CopyTo(bag._bytes);
            counts.CopyTo(bag._bytes.AsSpan(IdBytes));
            return bag;
        }

        public ushort Id(int slot) => (ushort)(_bytes[2 * slot] | _bytes[2 * slot + 1] << 8);
        public byte Count(int slot) => _bytes[IdBytes + slot];
        public byte[] ToBytes() => (byte[])_bytes.Clone();
        public bool Same(PvpBag o) => o != null && _bytes.AsSpan().SequenceEqual(o._bytes);
    }

    /// <summary>One character of a team as it travels.</summary>
    public sealed class OpponentRecord
    {
        public const int PlySaveBytes = 0x94, GearBytes = 0x16, AbilityBytes = 12, NameBytes = 0x14, SumsBytes = 16;
        /// <summary>The most weapons, and the most armours, a record carries.</summary>
        public const int GearCap = 16;
        public const int MinBytes = 1 + PlySaveBytes + 2 * GearBytes + AbilityBytes + NameBytes + SumsBytes + 2;
        public const int MaxBytes = MinBytes + 2 * GearCap * GearBytes;

        public byte Chr;
        /// <summary>The character's ply_save with the synced stats in it. Its two gear bytes name slots of the owner's save.</summary>
        public byte[] PlySave = new byte[PlySaveBytes];
        /// <summary>What is worn; zeros for none.</summary>
        public byte[] Weapon = new byte[GearBytes], Armour = new byte[GearBytes];
        public byte[] Abilities = new byte[AbilityBytes];
        /// <summary>In the game's own letters.</summary>
        public byte[] Name = new byte[NameBytes];
        public GridSums Sums = GridSums.Zero;
        /// <summary>What the battle's Weapon and Armor lists offer, the piece worn first.</summary>
        public List<byte[]> Weapons = new List<byte[]>(), Armours = new List<byte[]>();

        public static bool IsWorn(byte slot) => slot != PvpSave.NoGear;

        /// <summary>Why the record does not travel, or null: one rule for writing and reading.</summary>
        internal string Problem()
        {
            if (!Is(PlySave, PlySaveBytes) || !Is(Weapon, GearBytes) || !Is(Armour, GearBytes) || !Is(Abilities, AbilityBytes) || !Is(Name, NameBytes))
                return "a part of a record has a wrong length";
            if (Sums == null || !Sums.Sound) return "a record's sums are wrong";
            return Listed(Weapons, Weapon, PlySave[PvpSave.WeaponWorn], "weapon") ?? Listed(Armours, Armour, PlySave[PvpSave.ArmourWorn], "armour");
        }

        private static bool Is(byte[] part, int length) => part != null && part.Length == length;

        private static string Listed(List<byte[]> owned, byte[] worn, byte slot, string what)
        {
            if (owned == null || owned.Count > GearCap || owned.Any(g => !Is(g, GearBytes)))
                return $"a record has at most {GearCap} pieces of a kind, {GearBytes} bytes each";
            return IsWorn(slot) && (owned.Count == 0 || !owned[0].AsSpan().SequenceEqual(worn)) ? $"the {what} worn is not the first {what} owned" : null;
        }

        /// <summary>
        /// Why no battle can be fought with the record, or null. The layout allows more than the game can load: a character
        /// without a weapon crashes the original's battle load (MsCDreadWeapon 0x00784120), and so does a weapon whose model is
        /// not one of the character's. So every piece has to be in use, not hidden, of its list's kind and the character's own.
        /// Ask it of the other player's records before anything is shown of them, and again of the Start.
        /// </summary>
        public string Playable()
        {
            if (Chr > PvpTeams.LastCharacter) return $"character {Chr} cannot duel";
            byte weapon = PlySave[PvpSave.WeaponWorn], armour = PlySave[PvpSave.ArmourWorn];
            if (!IsWorn(weapon)) return "no weapon is worn";
            if (weapon >= PvpSave.GearSlots) return $"weapon slot {weapon} is out of range";
            if (IsWorn(armour) && armour >= PvpSave.GearSlots) return $"armour slot {armour} is out of range";
            for (int i = 0; i < Weapons.Count; i++) if (PvpSave.GearProblem(Weapons[i], Chr, PvpSave.KindWeapon) is { } why) return $"weapon {i}: {why}";
            for (int i = 0; i < Armours.Count; i++) if (PvpSave.GearProblem(Armours[i], Chr, PvpSave.KindArmour) is { } why) return $"armour {i}: {why}";
            return null;
        }

        internal void Write(NetWriter w)
        {
            w.U8(Chr).Raw(PlySave).Raw(Weapon).Raw(Armour).Raw(Abilities).Raw(Name);
            WriteSums(w, Sums);
            foreach (var owned in new[] { Weapons, Armours })
            {
                w.U8((byte)owned.Count);
                foreach (byte[] piece in owned) w.Raw(piece);
            }
        }

        internal static OpponentRecord Read(ref NetReader r) => new OpponentRecord
        {
            Chr = r.U8(), PlySave = r.Raw(PlySaveBytes), Weapon = r.Raw(GearBytes), Armour = r.Raw(GearBytes), Abilities = r.Raw(AbilityBytes),
            Name = r.Raw(NameBytes), Sums = ReadSums(ref r), Weapons = ReadGear(ref r), Armours = ReadGear(ref r),
        };

        internal static void WriteSums(NetWriter w, GridSums sums) => w.U32((uint)sums.Hp).U32((uint)sums.Mp).Raw(sums.Stats);

        internal static GridSums ReadSums(ref NetReader r)
        {
            uint hp = r.U32(), mp = r.U32();
            if (hp > int.MaxValue || mp > int.MaxValue) throw new NetFormatException("a sum is above 0x7FFFFFFF");
            return new GridSums((int)hp, (int)mp, r.Raw(PvpSync.StatCount));
        }

        private static List<byte[]> ReadGear(ref NetReader r)
        {
            int n = r.U8();
            if (n > GearCap) throw new NetFormatException($"{n} pieces of a kind, at most {GearCap}");
            var gear = new List<byte[]>(n);
            while (n-- > 0) gear.Add(r.Raw(GearBytes));
            return gear;
        }
    }

    /// <summary>A whole team: the records in the order of the picks, and what the party shares.</summary>
    public sealed class OpponentTeam
    {
        /// <summary>The layout's version, a team's first byte. No other is read.</summary>
        public const byte Version = 2;
        public const int SharedBytes = 0x20;
        /// <summary>The longest team of <paramref name="n"/> characters.</summary>
        public static int MaxBytesFor(int n) => 2 + n * OpponentRecord.MaxBytes + SharedBytes + PvpBag.Bytes;
        /// <summary>The longest team there can be.</summary>
        public const int MaxBytes = 2 + PvpTeams.MaxPerTeam * OpponentRecord.MaxBytes + SharedBytes + PvpBag.Bytes;

        public List<OpponentRecord> Records = new List<OpponentRecord>();
        /// <summary>g_SaveSharedCommands: the commands the whole party has.</summary>
        public byte[] Shared = new byte[SharedBytes];
        public PvpBag Bag = PvpBag.Empty;

        public byte[] Characters => Records.Select(r => r.Chr).ToArray();

        internal string Problem()
        {
            if (Records == null || Records.Count < 1 || Records.Count > PvpTeams.MaxPerTeam) return "a team has one to three characters";
            int seen = 0;
            foreach (var record in Records)
            {
                if (record == null) return "a record is missing";
                if (record.Chr > PvpTeams.LastCharacter) return $"character {record.Chr} cannot duel";
                if ((seen & 1 << record.Chr) != 0) return $"character {record.Chr} is there twice";
                seen |= 1 << record.Chr;
                if (record.Problem() is { } why) return why;
            }
            if (Shared == null || Shared.Length != SharedBytes) return "the shared commands have a wrong length";
            return Bag == null ? "the bag is missing" : null;
        }

        /// <summary>Why no battle can be fought with the team, or null (<see cref="OpponentRecord.Playable"/>).</summary>
        public string Playable()
        {
            foreach (var record in Records) if (record.Playable() is { } why) return $"character {record.Chr}: {why}";
            return null;
        }

        /// <summary>The team's bytes, or null with <paramref name="why"/>.</summary>
        public byte[] Write(out string why)
        {
            why = Problem();
            if (why != null) return null;
            // (a writer starts with a message's type: here the version is in that place)
            var w = new NetWriter(Version).U8((byte)Records.Count);
            foreach (var record in Records) record.Write(w);
            return w.Raw(Shared).Raw(Bag.ToBytes()).Body();
        }

        /// <summary>The team in <paramref name="raw"/>, or null with <paramref name="why"/>. Never throws for what is in it.</summary>
        public static OpponentTeam Read(byte[] raw, out string why)
        {
            if (raw == null || raw.Length == 0) { why = "the team is empty"; return null; }
            if (raw.Length > MaxBytes) { why = "the team is too long"; return null; }
            if (raw[0] != Version) { why = $"a team of version {raw[0]}"; return null; }
            try
            {
                var r = new NetReader(raw);
                int n = r.U8();
                if (n < 1 || n > PvpTeams.MaxPerTeam) { why = "a team has one to three characters"; return null; }
                var team = new OpponentTeam();
                while (n-- > 0) team.Records.Add(OpponentRecord.Read(ref r));
                team.Shared = r.Raw(SharedBytes);
                team.Bag = PvpBag.From(r.Raw(PvpBag.IdBytes), r.Raw(PvpBag.Slots));
                r.End();
                why = team.Problem();
                return why == null ? team : null;
            }
            catch (NetFormatException e) { why = "the team is broken: " + e.Message; return null; }
        }
    }

    /// <summary>What a duel's Start carries beside the challenger's save: who fights, and all of team B.</summary>
    public sealed class OpponentBlock
    {
        /// <summary>Party against party: the only mode there is. 1 (one against one) and 2 (fiends) are kept free.</summary>
        public const byte PartyVsParty = 0;
        /// <summary>The longest block there can be.</summary>
        public const int MaxBytes = 8 + PvpTeams.MaxPerTeam * (1 + OpponentRecord.SumsBytes) + OpponentTeam.MaxBytes;

        public byte Mode = PartyVsParty, Bracket;
        /// <summary>The duel of channel 9 that this Start fights; never 0.</summary>
        public uint DuelId;
        /// <summary>
        /// FFXU's own flag: a character whom Auto-Life brings back is not out, so a team whose last one falls with it fights on.
        /// The other clients have decided the duel by then, refuse a block with any flag, and so never get one: the challenger sets
        /// it only for a player whose FFXU has announced "duel_auto_life" (the mod's <c>lib/duels.lua</c>).
        /// </summary>
        public const byte AutoLife = 0x80;
        /// <summary>0 or <see cref="AutoLife"/>. Bit 0 is kept for aeons.</summary>
        public byte Flags;
        /// <summary>The challenger's picks in their order, whose records are in the Start's save, and their synced sums.</summary>
        public byte[] TeamA = Array.Empty<byte>();
        public GridSums[] SumsA = Array.Empty<GridSums>();
        public OpponentTeam TeamB = new OpponentTeam();

        internal string Problem()
        {
            if (Mode != PartyVsParty) return $"no such mode of a duel: {Mode}";
            if ((Flags & ~AutoLife) != 0) return "the duel has flags of a later version";
            if (DuelId == 0) return "the id is no duel's";
            if (TeamB == null) return "team B is missing";
            if (TeamB.Problem() is { } bad) return bad;
            if (PvpTeams.Problem(TeamA, TeamB.Characters) is { } teams) return teams;
            return SumsA == null || SumsA.Length != TeamA.Length || SumsA.Any(s => s == null || !s.Sound) ? "team A needs sums for each of its characters" : null;
        }

        /// <summary>The block's bytes, or null with <paramref name="why"/>.</summary>
        public byte[] Write(out string why)
        {
            why = Problem();
            if (why != null) return null;
            var w = new NetWriter(Mode).U8(Bracket).U32(DuelId).U8((byte)TeamA.Length).Raw(TeamA).U8(Flags);
            foreach (var sums in SumsA) OpponentRecord.WriteSums(w, sums);
            return w.Raw(TeamB.Write(out why)).Body();
        }

        /// <summary>The block in <paramref name="raw"/>, or null with <paramref name="why"/>. <paramref name="raw"/> is the block
        /// alone: a Start has its two encounter bytes behind it. Never throws for what is in it.</summary>
        public static OpponentBlock Read(byte[] raw, out string why)
        {
            if (raw == null || raw.Length == 0) { why = "the block is empty"; return null; }
            if (raw.Length > MaxBytes) { why = "the block is too long"; return null; }
            if (raw[0] != PartyVsParty) { why = $"no such mode of a duel: {raw[0]}"; return null; }
            try
            {
                var r = new NetReader(raw);
                var block = new OpponentBlock { Bracket = r.U8(), DuelId = r.U32() };
                int n = r.U8();
                if (n < 1 || n > PvpTeams.MaxPerTeam) { why = "a team has one to three characters"; return null; }
                block.TeamA = r.Raw(n);
                block.Flags = r.U8();
                block.SumsA = new GridSums[n];
                for (int i = 0; i < n; i++) block.SumsA[i] = OpponentRecord.ReadSums(ref r);
                block.TeamB = OpponentTeam.Read(r.Raw(r.Left), out why);
                if (block.TeamB == null) return null;
                why = block.Problem();
                return why == null ? block : null;
            }
            catch (NetFormatException e) { why = "the block is broken: " + e.Message; return null; }
        }
    }
}
