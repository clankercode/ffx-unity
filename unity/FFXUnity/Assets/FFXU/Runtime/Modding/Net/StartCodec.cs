// FFXU (lane B611, mp-battle-api): the multiplayer protocol's battle Start, the one message too big and too dangerous
// for Lua: it carries the whole save block a guest plays on. Written from the protocol's design document (3.1, 3.10,
// 3.15, 3.16) and checked against its published vectors.
//
//   u8 1 | u32 battle | u32 label | u8 flags | seed: u32 brnd[68], u32 rnd, u32 rnd2, u16 rand_fixed
//   u32 raw length | u32 packed length | the save block, one raw deflate stream | u32 seats[31]
//   [Rally flag:  u8 front[3], u8 n <= 3, n x (u8 slot, u8 chr, u8 arrive)]
//   [u8 rules, left out when 0]
//   [Pursuers:    u8 n <= 7, n x (u8 slot, u16 id, u8 chr)]
//   [FullParty:   u8 n <= 3, n x (u8 chr, u8 place, u8 arrive), u8 scale]
//   [Pvp:         the opponent block (PvpRecords.cs), all that is left but for the last two bytes]
//   u8 a | u8 b
//
// Everything is little-endian. The sender is a stranger: whatever is not exactly this is refused with a reason.
using System;
using System.Collections.Generic;

namespace FFXU.Modding.Net
{
    /// <summary>What a battle starts from, the same in every game that plays it.</summary>
    public sealed class BattleStart
    {
        // the flags byte
        public const byte Random = 1, Scripted = 2, Preemptive = 4, Ambush = 8, FiendTouch = 16, TakeTurns = 32, Rally = 64, AwayTakeover = 128;
        // the rules byte
        public const byte ParityV1 = 1, ParityV2 = 2, RallyCall = 4, Pursuers = 8, FullParty = 16, Pvp = 32, NoGameOver = 64, HashNoCues = 128;
        /// <summary>The save block's size, the random words, the actor slots that have a seat.</summary>
        public const int SaveSize = 0x68C0, Words = 68, SeatCount = 31;

        public uint Battle;
        /// <summary>map &lt;&lt; 16 | formation.</summary>
        public uint Label;
        public byte Flags, Rules;
        public readonly uint[] Brnd = new uint[Words];
        public uint Rnd, Rnd2;
        public ushort RandFixed;
        /// <summary>The host's save block. It is a player's save: never log it.</summary>
        public byte[] Save = Array.Empty<byte>();
        /// <summary>The player who commands each actor slot; 0 nobody's.</summary>
        public readonly uint[] Seats = new uint[SeatCount];
        /// <summary>The two encounter bytes.</summary>
        public byte A, B;

        /// <summary>With the <see cref="Rally"/> flag: the front line and the members who come later.</summary>
        public byte[] Front = { 0xFF, 0xFF, 0xFF };
        public readonly List<LateMember> Late = new List<LateMember>();
        /// <summary>With the <see cref="Pursuers"/> rule.</summary>
        public readonly List<Pursuer> Chasers = new List<Pursuer>();
        /// <summary>With the <see cref="FullParty"/> rule: the members beyond three, and whether the monsters' HP grow.</summary>
        public readonly List<Extra> Extras = new List<Extra>();
        public byte Scale;
        /// <summary>With the <see cref="Pvp"/> rule: the duel it fights, and all of team B. Null without it.</summary>
        public OpponentBlock Opponent;

        /// <summary>-1 nobody's, 1 the party's, 2 the monsters': in the flags on the wire.</summary>
        public int FirstStrike
        {
            get => (Flags & Preemptive) != 0 ? 1 : (Flags & Ambush) != 0 ? 2 : -1;
            set => Flags = (byte)(Flags & ~(Preemptive | Ambush) | (value == 1 ? Preemptive : value == 2 ? Ambush : 0));
        }

        public readonly struct LateMember
        {
            public readonly byte Slot, Character, Arrive;
            public LateMember(byte slot, byte character, byte arrive) { Slot = slot; Character = character; Arrive = arrive; }
        }

        public readonly struct Pursuer
        {
            public readonly byte Slot, Character;
            public readonly ushort Monster;
            public Pursuer(byte slot, ushort monster, byte character) { Slot = slot; Monster = monster; Character = character; }
        }

        public readonly struct Extra
        {
            public readonly byte Character, Place, Arrive;
            public Extra(byte character, byte place, byte arrive) { Character = character; Place = place; Arrive = arrive; }
        }
    }

    /// <summary>Reads and writes a <see cref="BattleStart"/>. Neither ever throws for what is in it.</summary>
    public static class StartCodec
    {
        public const byte Kind = 1;
        /// <summary>The most a packed save block may take, as the protocol has it.</summary>
        public const int MaxPacked = 0x8000;
        private const int MaxLate = 3, MaxPursuers = 7, MaxPerCharacter = 3, MaxExtras = 3, Characters = 7;
        /// <summary>The longest Start there can be.</summary>
        public const int MaxBody = 300 + MaxPacked + 4 * BattleStart.SeatCount + 3 + 1 + 3 * MaxLate + 1
            + 1 + 4 * MaxPursuers + 1 + 3 * MaxExtras + 1 + OpponentBlock.MaxBytes + EncounterBytes;
        private const int EncounterBytes = 2;

        /// <summary>The Start in <paramref name="body"/>, or null with <paramref name="why"/>.</summary>
        public static BattleStart Read(byte[] body, out string why) => Read(body, false, out why);

        /// <summary>The same; <paramref name="emptySave"/> also takes a Start without a save block, as the published
        /// vectors are. No battle can be started from one.</summary>
        internal static BattleStart Read(byte[] body, bool emptySave, out string why)
        {
            if (body == null || body.Length == 0 || body[0] != Kind) { why = "it is no battle start"; return null; }
            if (body.Length > MaxBody) { why = "the battle start is too long"; return null; }
            try
            {
                var s = Decode(body, emptySave);
                why = Bad(s, emptySave);
                return why == null ? s : null;
            }
            catch (NetFormatException e) { why = "the battle start is broken: " + e.Message; return null; }
        }

        private static BattleStart Decode(byte[] body, bool emptySave)
        {
            var r = new NetReader(body);
            var s = new BattleStart { Battle = r.U32(), Label = r.U32(), Flags = r.U8() };
            for (int i = 0; i < s.Brnd.Length; i++) s.Brnd[i] = r.U32();
            s.Rnd = r.U32();
            s.Rnd2 = r.U32();
            s.RandFixed = r.U16();
            s.Save = SaveBlock(ref r, emptySave);
            for (int i = 0; i < s.Seats.Length; i++) s.Seats[i] = r.U32();
            if ((s.Flags & BattleStart.Rally) != 0)
            {
                s.Front = r.Raw(3);
                for (int n = Count(r.U8(), MaxLate, "late members"); n > 0; n--) s.Late.Add(new BattleStart.LateMember(r.U8(), r.U8(), r.U8()));
            }
            // the two encounter bytes come last: more than those are the rules and what they bring
            if (r.Left > 2)
            {
                s.Rules = r.U8();
                if (s.Rules == 0) throw new NetFormatException("a rules byte of 0 is left out");
            }
            // before the blocks the rules bring: without its plan a block is read from the wrong bytes
            if (BadRules(s) is { } bad) throw new NetFormatException(bad);
            if ((s.Rules & BattleStart.Pursuers) != 0)
                for (int n = Count(r.U8(), MaxPursuers, "pursuers"); n > 0; n--) s.Chasers.Add(new BattleStart.Pursuer(r.U8(), r.U16(), r.U8()));
            if ((s.Rules & BattleStart.FullParty) != 0)
            {
                for (int n = Count(r.U8(), MaxExtras, "extra members"); n > 0; n--) s.Extras.Add(new BattleStart.Extra(r.U8(), r.U8(), r.U8()));
                s.Scale = r.U8();
            }
            if (PvpRules.IsDuel(s.Rules))
                s.Opponent = OpponentBlock.Read(r.Raw(Math.Max(0, r.Left - EncounterBytes)), out string why)
                    ?? throw new NetFormatException("the opponent block: " + why);
            s.A = r.U8();
            s.B = r.U8();
            r.End();
            return s;
        }

        private static int Count(byte n, int most, string what) =>
            n <= most ? n : throw new NetFormatException($"{n} {what}, at most {most}");

        private static byte[] SaveBlock(ref NetReader r, bool emptySave)
        {
            uint raw = r.U32(), packed = r.U32();
            if (emptySave && raw == 0 && packed == 0) return Array.Empty<byte>();
            if (raw != BattleStart.SaveSize) throw new NetFormatException($"the save block has {raw} bytes, not {BattleStart.SaveSize}");
            if (packed > MaxPacked) throw new NetFormatException($"the packed save block has {packed} bytes, at most {MaxPacked}");
            byte[] save = ModDeflate.Inflate(r.Raw((int)packed), BattleStart.SaveSize, out string why);
            if (save == null) throw new NetFormatException("the save block does not unpack: " + why);
            if (save.Length != BattleStart.SaveSize) throw new NetFormatException($"the save block unpacks to {save.Length} bytes, not {BattleStart.SaveSize}");
            return save;
        }

        /// <summary>The body of <paramref name="s"/>, or null with <paramref name="why"/>.</summary>
        public static byte[] Write(BattleStart s, out string why) => Write(s, false, out why);

        internal static byte[] Write(BattleStart s, bool emptySave, out string why)
        {
            why = Bad(s, emptySave);
            if (why != null) return null;
            byte[] packed = s.Save.Length == 0 ? s.Save : ModDeflate.Deflate(s.Save);
            if (packed.Length > MaxPacked) { why = "the save block does not pack small enough"; return null; }
            var w = new NetWriter(Kind).U32(s.Battle).U32(s.Label).U8(s.Flags);
            foreach (uint word in s.Brnd) w.U32(word);
            w.U32(s.Rnd).U32(s.Rnd2).U16(s.RandFixed).U32((uint)s.Save.Length).U32((uint)packed.Length).Raw(packed);
            foreach (uint seat in s.Seats) w.U32(seat);
            if ((s.Flags & BattleStart.Rally) != 0)
            {
                w.Raw(s.Front).U8((byte)s.Late.Count);
                foreach (var m in s.Late) w.U8(m.Slot).U8(m.Character).U8(m.Arrive);
            }
            if (s.Rules != 0) w.U8(s.Rules);
            if ((s.Rules & BattleStart.Pursuers) != 0)
            {
                w.U8((byte)s.Chasers.Count);
                foreach (var p in s.Chasers) w.U8(p.Slot).U16(p.Monster).U8(p.Character);
            }
            if ((s.Rules & BattleStart.FullParty) != 0)
            {
                w.U8((byte)s.Extras.Count);
                foreach (var x in s.Extras) w.U8(x.Character).U8(x.Place).U8(x.Arrive);
                w.U8(s.Scale);
            }
            if (s.Opponent != null)
            {
                byte[] block = s.Opponent.Write(out why);
                if (block == null) return null;
                w.Raw(block);
            }
            return w.U8(s.A).U8(s.B).Body();
        }

        /// <summary>What is wrong with <paramref name="s"/>, or null: the same rules for reading and writing.</summary>
        private static string Bad(BattleStart s, bool emptySave)
        {
            if (s.Label == 0) return "the label names no battle";
            if (s.Save.Length != BattleStart.SaveSize && !(emptySave && s.Save.Length == 0)) return $"the save block has {s.Save.Length} bytes, not {BattleStart.SaveSize}";
            if ((s.Flags & BattleStart.Preemptive) != 0 && (s.Flags & BattleStart.Ambush) != 0) return "both sides have the first strike";
            return BadRules(s)
                ?? ((s.Flags & BattleStart.Rally) != 0 ? BadRally(s) : null)
                ?? ((s.Rules & BattleStart.Pursuers) != 0 ? BadPursuers(s) : null)
                ?? ((s.Rules & BattleStart.FullParty) != 0 ? BadExtras(s) : null)
                ?? BadDuel(s);
        }

        private static string BadDuel(BattleStart s)
        {
            if (!PvpRules.IsDuel(s.Rules)) return s.Opponent == null ? null : "there is an opponent block and no duel";
            return s.Opponent == null ? "the duel has no opponent block" : s.Opponent.Problem();
        }

        private static string BadRules(BattleStart s)
        {
            if (PvpRules.Problem(s.Rules) is { } duel) return duel;
            // without the seed put back at the load barrier the two games part at the first turn
            if (PvpRules.IsDuel(s.Rules) && (s.Rules & BattleStart.ParityV1) == 0) return "a duel needs ParityV1";
            if ((s.Rules & BattleStart.ParityV2) != 0 && (s.Rules & BattleStart.ParityV1) == 0) return "the rules have ParityV2 without ParityV1";
            const int plan = BattleStart.RallyCall | BattleStart.Pursuers | BattleStart.FullParty;
            return (s.Flags & BattleStart.Rally) == 0 && (s.Rules & plan) != 0 ? "the rules need a Rally plan, and there is none" : null;
        }

        private static string BadRally(BattleStart s)
        {
            if (s.Front.Length != 3 || s.Late.Count > MaxLate) return "the Rally plan has a wrong count";
            int slots = 0, characters = 0;
            foreach (var m in s.Late)
                if (m.Slot > 2 || m.Character >= Characters || !Once(ref slots, m.Slot) || !Once(ref characters, m.Character)) return "a late member's slot or character is wrong";
            return null;
        }

        private static string BadPursuers(BattleStart s)
        {
            if (s.Chasers.Count > MaxPursuers) return "there are too many pursuers";
            int slots = 0;
            for (int i = 0; i < s.Chasers.Count; i++)
            {
                var p = s.Chasers[i];
                bool late = false;
                foreach (var m in s.Late) late |= m.Character == p.Character;
                int same = 0;
                for (int k = 0; k < i; k++)
                {
                    if (s.Chasers[k].Monster == p.Monster) return "a pursuer is there twice";
                    if (s.Chasers[k].Character == p.Character) same++;
                }
                if (p.Slot > 7 || !Once(ref slots, p.Slot) || p.Monster < 0x1000 || p.Monster > 0x11FF || !late || same >= MaxPerCharacter)
                    return "a pursuer's slot, monster or character is wrong";
            }
            return null;
        }

        private static string BadExtras(BattleStart s)
        {
            if (s.Extras.Count > MaxExtras) return "there are too many extra members";
            if (s.Scale > 1) return "the extra members' scale is wrong";
            int places = 0, characters = 0;
            foreach (byte c in s.Front) if (c < Characters) characters |= 1 << c;
            foreach (var x in s.Extras)
                if (x.Character >= Characters || !Once(ref characters, x.Character) || x.Place < 3 || x.Place > 5 || !Once(ref places, x.Place))
                    return "an extra member's character or place is wrong";
            return null;
        }

        private static bool Once(ref int seen, int bit)
        {
            if ((seen >> bit & 1) != 0) return false;
            seen |= 1 << bit;
            return true;
        }
    }
}
