// FFXU (lane mp-duel-records): duels, the save block: a player's team out of their own save, both teams in the block the
// duel is fought on, and the player's own save back after it. All of it works on copies of g_SaveData (0x68C0 bytes at
// 0x0112CA90); nothing here touches the game. A save block is a player's: never log one.
//
// Ported from the desktop multiplayer mod's PvpRecords and PvpApply, which are in the public domain (CC0-1.0 OR Unlicense).
// Both games build the duel's block from the same Start and have to get the same bytes: the order in which gear finds its
// slots is part of the protocol.
using System;
using System.Collections.Generic;
using System.Linq;

namespace FFXU.Modding.Net
{
    /// <summary>Where a save block keeps what a duel needs, and a team read out of it.</summary>
    public static class PvpSave
    {
        public const int Size = BattleStart.SaveSize;
        /// <summary>The sphere grid, the front line (3) and the reserve (17), the shared commands, the items, the gear, the
        /// characters and their names.</summary>
        public const int Grid = 0x21EC, Front = 0x3D58, Reserve = 0x3D5B, SharedCommands = 0x3D6C, ItemIds = 0x3ECC, ItemCounts = 0x40CC,
            Gear = 0x449C, Ply = 0x55CC, Names = 0x634C;
        public const int FrontCount = 3, ReserveCount = 17, GearSlots = 200;
        /// <summary>Nobody in a place of the party.</summary>
        public const byte Nobody = 0xFF;

        // in a character's ply_save
        public const int BaseHp = 0x04, BaseMp = 0x08, StatsBase = 0x0C, Hp = 0x1C, Mp = 0x20, MaxHp = 0x24, MaxMp = 0x28, JoinFlags = 0x2C,
            WeaponWorn = 0x2D, ArmourWorn = 0x2E, StatsNow = 0x2F, LevelsAvailable = 0x3B, LevelsSpent = 0x3C, Abilities = 0x3E;
        /// <summary>A gear byte of a ply_save that names no slot.</summary>
        public const byte NoGear = 0xFF;

        // in a piece of gear
        public const int InUse = 0x02, GearFlags = 0x03, Owner = 0x04, Kind = 0x05, Model = 0x0C, GearAbilities = 0x0E;
        public const byte Hidden = 0x02, KindWeapon = 0, KindArmour = 1, WeaponModelHigh = 0x40;

        // the last model of each character's weapons; the first is ten times the character, and one
        private static readonly byte[] LastModel = { 8, 16, 25, 36, 46, 56, 69 };

        public static ReadOnlySpan<byte> PlyOf(ReadOnlySpan<byte> save, int chr) => save.Slice(PlyAt(chr), OpponentRecord.PlySaveBytes);
        public static ReadOnlySpan<byte> NameOf(ReadOnlySpan<byte> save, int chr) => save.Slice(NameAt(chr), OpponentRecord.NameBytes);
        /// <summary>The piece in <paramref name="slot"/>; nothing for a slot there is not (<see cref="NoGear"/>).</summary>
        public static ReadOnlySpan<byte> GearOf(ReadOnlySpan<byte> save, int slot) =>
            slot >= 0 && slot < GearSlots ? save.Slice(GearAt(slot), OpponentRecord.GearBytes) : default;
        public static ReadOnlySpan<byte> SharedOf(ReadOnlySpan<byte> save) => save.Slice(SharedCommands, OpponentTeam.SharedBytes);
        public static PvpBag BagOf(ReadOnlySpan<byte> save) => PvpBag.From(save.Slice(ItemIds, PvpBag.IdBytes), save.Slice(ItemCounts, PvpBag.Slots));

        internal static int PlyAt(int chr) => Ply + chr * OpponentRecord.PlySaveBytes;
        internal static int NameAt(int chr) => Names + chr * OpponentRecord.NameBytes;
        internal static int GearAt(int slot) => Gear + slot * OpponentRecord.GearBytes;

        /// <summary>Whom this save may draft, a bit for each: those in the party now.</summary>
        public static int Pool(ReadOnlySpan<byte> save)
        {
            int pool = 0;
            for (int c = 0; c <= PvpTeams.LastCharacter; c++) if ((PlyOf(save, c)[JoinFlags] & PvpDraft.InParty) != 0) pool |= 1 << c;
            return pool;
        }

        /// <summary>Whether the game would offer this piece to <paramref name="chr"/> in a battle's list of <paramref name="kind"/>.</summary>
        public static bool IsListed(ReadOnlySpan<byte> piece, byte chr, byte kind) =>
            piece.Length == OpponentRecord.GearBytes && piece[InUse] != 0 && piece[Owner] == chr && piece[Kind] == kind && (piece[GearFlags] & Hidden) == 0;

        /// <summary>Why no battle can have this piece as one of <paramref name="chr"/>'s, or null.</summary>
        internal static string GearProblem(ReadOnlySpan<byte> piece, byte chr, byte kind)
        {
            if (piece[InUse] != 1) return "not in use";
            if ((piece[GearFlags] & Hidden) != 0) return "hidden";
            if (piece[Kind] != kind) return "of the other kind";
            if (piece[Owner] != chr) return $"character {piece[Owner]}'s";
            if (kind != KindWeapon) return null;
            int model = piece[Model];
            return piece[Model + 1] != WeaponModelHigh || chr >= LastModel.Length || model <= 10 * chr || model > LastModel[chr]
                ? $"a model 0x{piece[Model + 1]:X2}{model:X2} that is not one of character {chr}'s" : null;
        }

        /// <summary>What a record carries for a battle's list: the piece worn, then the others in the order of their slots, as
        /// many as fit.</summary>
        internal static List<byte[]> Owned(ReadOnlySpan<byte> save, byte chr, byte kind, byte worn)
        {
            var list = new List<byte[]>();
            var first = GearOf(save, worn);
            if (first.Length != 0) list.Add(first.ToArray());
            for (int slot = 0; slot < GearSlots && list.Count < OpponentRecord.GearCap; slot++)
                if (slot != worn && IsListed(GearOf(save, slot), chr, kind)) list.Add(GearOf(save, slot).ToArray());
            return list;
        }

        /// <summary>One character's record under <paramref name="bracket"/>. The save is not changed: the synced stats go into the
        /// record's copy.</summary>
        /// <param name="save">The owner's save block.</param>
        /// <param name="chr">The character, 0 to 6.</param>
        /// <param name="bracket">The sphere level both teams are cut to; 0 for none.</param>
        /// <param name="sums">The character's own grid, not cut yet (<see cref="PvpSync.Sums"/>).</param>
        /// <param name="ability">Looks an auto-ability up in the player's own game, by the low 12 bits of its id.</param>
        public static OpponentRecord Record(ReadOnlySpan<byte> save, byte chr, int bracket, GridSums sums, Func<ushort, GearAbility?> ability)
        {
            Whole(save);
            var ply = PlyOf(save, chr);
            byte weapon = ply[WeaponWorn], armour = ply[ArmourWorn];
            var abilities = new List<GearAbility>();
            AddAbilities(abilities, GearOf(save, weapon), ability);
            AddAbilities(abilities, GearOf(save, armour), ability);
            var scaled = PvpSync.Scale(sums, PvpSync.TotalLevels(ply[LevelsAvailable], ply[LevelsSpent]), bracket);
            var from = new BaseStats(U32(ply, BaseHp), U32(ply, BaseMp), ply.Slice(StatsBase, PvpSync.StatCount).ToArray());
            var synced = PvpSync.Derive(from, scaled, new GearEffects(abilities), U32(ply, Hp), U32(ply, Mp));
            byte[] copy = ply.ToArray();
            PutU32(copy, MaxHp, synced.MaxHp);
            PutU32(copy, MaxMp, synced.MaxMp);
            PutU32(copy, Hp, synced.Hp);
            PutU32(copy, Mp, synced.Mp);
            synced.Stats.CopyTo(copy, StatsNow);
            return new OpponentRecord
            {
                Chr = chr, PlySave = copy, Weapon = OrZeros(GearOf(save, weapon)), Armour = OrZeros(GearOf(save, armour)),
                Abilities = ply.Slice(Abilities, OpponentRecord.AbilityBytes).ToArray(), Name = NameOf(save, chr).ToArray(), Sums = scaled,
                Weapons = Owned(save, chr, KindWeapon, weapon), Armours = Owned(save, chr, KindArmour, armour),
            };
        }

        /// <summary>A player's whole team, the records in the order of <paramref name="picks"/>.</summary>
        /// <param name="save">The player's own save block, never one that is borrowed.</param>
        /// <param name="picks">The characters they drafted.</param>
        /// <param name="bracket">The sphere level both teams are cut to; 0 for none.</param>
        /// <param name="sums">Each character's own grid, not cut yet.</param>
        /// <param name="ability">As for <see cref="Record"/>.</param>
        public static OpponentTeam Team(byte[] save, IEnumerable<byte> picks, int bracket, Func<byte, GridSums> sums, Func<ushort, GearAbility?> ability)
        {
            Whole(save);
            return new OpponentTeam
            {
                Records = picks.Select(chr => Record(save, chr, bracket, sums(chr), ability)).ToList(),
                Shared = SharedOf(save).ToArray(), Bag = BagOf(save),
            };
        }

        internal static void Whole(ReadOnlySpan<byte> save)
        {
            if (save.Length != Size) throw new ArgumentException($"a whole save block has {Size} bytes, not {save.Length}");
        }

        private static void AddAbilities(List<GearAbility> to, ReadOnlySpan<byte> piece, Func<ushort, GearAbility?> ability)
        {
            for (int at = GearAbilities; at < GearAbilities + 8 && piece.Length != 0; at += 2)
            {
                int id = piece[at] | piece[at + 1] << 8;
                if (id != 0 && id != 0xFF && ability((ushort)(id & 0xFFF)) is { } a) to.Add(a);
            }
        }

        private static byte[] OrZeros(ReadOnlySpan<byte> piece) => piece.Length == 0 ? new byte[OpponentRecord.GearBytes] : piece.ToArray();
        private static uint U32(ReadOnlySpan<byte> b, int at) => (uint)(b[at] | b[at + 1] << 8 | b[at + 2] << 16 | b[at + 3] << 24);
        internal static void PutU32(byte[] b, int at, uint v)
        {
            b[at] = (byte)v; b[at + 1] = (byte)(v >> 8); b[at + 2] = (byte)(v >> 16); b[at + 3] = (byte)(v >> 24);
        }
    }

    /// <summary>The block a duel is fought on, and what the battle needs beside it.</summary>
    public sealed class DuelField
    {
        /// <summary>One piece of team B's gear: the how-manieth of its character's list, and the slot it got.</summary>
        public readonly struct Placement
        {
            public readonly byte Chr, Kind;
            public readonly int Piece, Slot;
            public Placement(byte chr, byte kind, int piece, int slot) { Chr = chr; Kind = kind; Piece = piece; Slot = slot; }
            public override string ToString() => $"character {Chr} kind {Kind} piece {Piece} in slot {Slot}";
        }

        /// <summary>The save block with both teams in it.</summary>
        public byte[] Save;
        public List<Placement> Placed = new List<Placement>();
        /// <summary>Pieces of team B's that found no slot, none of them worn.</summary>
        public int LeftOut;
        /// <summary>Each duelist's record of the game's ability table (g_BtlAbilityMap 0x01135E00, 28 bytes a character). The game
        /// works stats out from it when gear is changed in the battle, so it has to hold the synced sums, not the save's grid.</summary>
        public Dictionary<byte, byte[]> AbilityTable = new Dictionary<byte, byte[]>();
    }

    public static class PvpApply
    {
        /// <summary>A record of the game's ability table: i32 HP and i32 MP points, eight stats, the abilities learnt.</summary>
        public const int AbilityRecordBytes = 0x1C;

        /// <summary>
        /// The block a duel is fought on: <paramref name="start"/>, the Start's save (the challenger's, with team A's records in
        /// it), and team B put into it. <paramref name="start"/> is not changed. Null with <paramref name="why"/> when team B's worn
        /// gear finds no room; the duel is called off then, for a character without a weapon crashes the battle's load.
        /// </summary>
        public static DuelField Field(byte[] start, OpponentBlock block, out string why)
        {
            if (start == null || start.Length != PvpSave.Size) { why = "the save block has a wrong length"; return null; }
            why = block.Problem();
            if (why != null) return null;
            var teamB = block.TeamB.Records;
            var field = new DuelField { Save = (byte[])start.Clone() };
            byte[] save = field.Save;

            // Team B's gear goes into the free slots first, then into those of the challenger's gear for B's characters: nobody
            // wears that here. Never into a slot team A wears, whatever the piece in it says.
            var worn = new HashSet<int>();
            foreach (byte chr in block.TeamA) { worn.Add(save[PvpSave.PlyAt(chr) + PvpSave.WeaponWorn]); worn.Add(save[PvpSave.PlyAt(chr) + PvpSave.ArmourWorn]); }
            var free = new List<int>();
            var taken = new List<int>();
            for (int slot = 0; slot < PvpSave.GearSlots; slot++)
            {
                if (worn.Contains(slot)) continue;
                int at = PvpSave.GearAt(slot);
                if (save[at + PvpSave.InUse] == 0) free.Add(slot);
                else if (teamB.Any(r => r.Chr == save[at + PvpSave.Owner])) taken.Add(slot);
            }

            // Every weapon worn, every armour worn, then the rest in the order of the records. The rest begins at the second piece
            // even for a character who wears none of a kind: their first one is left behind. The desktop mod does it so, and both
            // games have to build the same block.
            var pieces = new List<(OpponentRecord Record, byte Kind, int Piece)>();
            foreach (var r in teamB) if (OpponentRecord.IsWorn(r.PlySave[PvpSave.WeaponWorn])) pieces.Add((r, PvpSave.KindWeapon, 0));
            foreach (var r in teamB) if (OpponentRecord.IsWorn(r.PlySave[PvpSave.ArmourWorn])) pieces.Add((r, PvpSave.KindArmour, 0));
            if (pieces.Count > free.Count + taken.Count)
            {
                why = $"team B wears {pieces.Count} pieces, and the challenger's save has room for {free.Count + taken.Count}";
                return null;
            }
            foreach (var r in teamB)
            {
                for (int i = 1; i < r.Weapons.Count; i++) pieces.Add((r, PvpSave.KindWeapon, i));
                for (int i = 1; i < r.Armours.Count; i++) pieces.Add((r, PvpSave.KindArmour, i));
            }

            foreach (int slot in taken) save[PvpSave.GearAt(slot) + PvpSave.GearFlags] |= PvpSave.Hidden;
            free.AddRange(taken);
            // team A's lists end where a record's do, so that both players see what the preview showed
            foreach (byte chr in block.TeamA)
            {
                HideOverflow(save, chr, PvpSave.KindWeapon, save[PvpSave.PlyAt(chr) + PvpSave.WeaponWorn]);
                HideOverflow(save, chr, PvpSave.KindArmour, save[PvpSave.PlyAt(chr) + PvpSave.ArmourWorn]);
            }

            foreach (var r in teamB)
            {
                r.PlySave.CopyTo(save, PvpSave.PlyAt(r.Chr));
                save[PvpSave.PlyAt(r.Chr) + PvpSave.WeaponWorn] = save[PvpSave.PlyAt(r.Chr) + PvpSave.ArmourWorn] = PvpSave.NoGear;
                r.Name.CopyTo(save, PvpSave.NameAt(r.Chr));
            }
            for (int i = 0; i < pieces.Count && i < free.Count; i++)
            {
                var (r, kind, piece) = pieces[i];
                bool weapon = kind == PvpSave.KindWeapon;
                (weapon ? r.Weapons : r.Armours)[piece].CopyTo(save, PvpSave.GearAt(free[i]));
                if (piece == 0) save[PvpSave.PlyAt(r.Chr) + (weapon ? PvpSave.WeaponWorn : PvpSave.ArmourWorn)] = (byte)free[i];
                field.Placed.Add(new DuelField.Placement(r.Chr, kind, piece, free[i]));
            }
            field.LeftOut = pieces.Count - field.Placed.Count;

            PutParty(save, block);
            for (int i = 0; i < block.TeamA.Length; i++)
                field.AbilityTable[block.TeamA[i]] = AbilityRecord(block.SumsA[i],
                    PvpSave.PlyOf(save, block.TeamA[i]).Slice(PvpSave.Abilities, OpponentRecord.AbilityBytes));
            foreach (var r in teamB) field.AbilityTable[r.Chr] = AbilityRecord(r.Sums, r.Abilities);
            return field;
        }

        // Team A in front, and nobody in a place it leaves: the game would put an old front member there, one of B's or one that
        // nobody commands. Team B first in the reserve, then the rest of the challenger's party.
        private static void PutParty(byte[] save, OpponentBlock block)
        {
            var reserve = block.TeamB.Records.Select(r => r.Chr).ToList();
            foreach (byte c in save.Skip(PvpSave.Reserve).Take(PvpSave.ReserveCount).Concat(save.Skip(PvpSave.Front).Take(PvpSave.FrontCount)).ToArray())
                if (c <= PvpTeams.LastCharacter && !block.TeamA.Contains(c) && !reserve.Contains(c)) reserve.Add(c);
            for (int i = 0; i < PvpSave.FrontCount; i++) save[PvpSave.Front + i] = i < block.TeamA.Length ? block.TeamA[i] : PvpSave.Nobody;
            for (int i = 0; i < PvpSave.ReserveCount; i++) save[PvpSave.Reserve + i] = i < reserve.Count ? reserve[i] : PvpSave.Nobody;
        }

        private static void HideOverflow(byte[] save, byte chr, byte kind, byte worn)
        {
            int listed = worn < PvpSave.GearSlots ? 1 : 0;
            for (int slot = 0; slot < PvpSave.GearSlots; slot++)
                if (slot != worn && PvpSave.IsListed(PvpSave.GearOf(save, slot), chr, kind) && ++listed > OpponentRecord.GearCap)
                    save[PvpSave.GearAt(slot) + PvpSave.GearFlags] |= PvpSave.Hidden;
        }

        internal static byte[] AbilityRecord(GridSums sums, ReadOnlySpan<byte> abilities)
        {
            var record = new byte[AbilityRecordBytes];
            PvpSave.PutU32(record, 0, (uint)sums.Hp);
            PvpSave.PutU32(record, 4, (uint)sums.Mp);
            sums.Stats.CopyTo(record, 8);
            abilities.CopyTo(record.AsSpan(8 + PvpSync.StatCount));
            return record;
        }
    }

    /// <summary>
    /// A player's own save while a duel's block is in its place. It goes back byte for byte, on both sides and however the duel
    /// ended: nothing is won, spent or lost in a duel. It has to go back after the game has written the battle's outcome into the
    /// live save (MsSetSaveData, at the battle's very end), or that would be written into the player's own.
    /// </summary>
    public sealed class DuelSave
    {
        private readonly byte[] _own;
        private bool _began, _ran, _due, _left;

        /// <summary>Keeps a copy of <paramref name="own"/>, the live save before the duel's block goes in.</summary>
        public DuelSave(byte[] own)
        {
            PvpSave.Whole(own);
            _own = (byte[])own.Clone();
        }

        public ReadOnlySpan<byte> Own => _own;

        /// <summary>The game has begun to load the duel. What the battle's status was before says nothing.</summary>
        public void Began() => _began = true;

        /// <summary>Every update, with the battle's status (g_BtlStatus): true once, when the battle ran and is over.</summary>
        public bool Due(int battleStatus)
        {
            if (!_began || _due) return false;
            if (battleStatus != 0) { _ran = true; return false; }
            return _due = _ran;
        }

        /// <summary>Whether to tell the other game now that this one is out of the duel: the save goes back while the duel is still
        /// shared (<paramref name="shared"/>), and the battle ended without an answer to who won (a load, a soft reset). True once.
        /// The other game would wait for this player's turns for good.</summary>
        /// <param name="shared">The two games still share this duel.</param>
        /// <param name="answered">Its result was told, or it was called off.</param>
        public bool Leave(bool shared, bool answered)
        {
            if (!shared || answered || _left) return false;
            return _left = true;
        }

        /// <summary>Puts the player's save back into <paramref name="live"/>, and it is not <see cref="Due"/> any more: what the player
        /// does after an early way out stays. <paramref name="rebuild"/> makes the game work out again
        /// what it derives from a save; it writes into the save too, so the save goes in once more behind it. What it threw is
        /// returned; the save is back either way.</summary>
        public Exception Restore(Span<byte> live, Action rebuild)
        {
            PvpSave.Whole(live);
            _due = true;
            _own.CopyTo(live);
            Exception failed = null;
            try { rebuild(); }
            catch (Exception e) { failed = e; }
            _own.CopyTo(live);
            return failed;
        }
    }
}
