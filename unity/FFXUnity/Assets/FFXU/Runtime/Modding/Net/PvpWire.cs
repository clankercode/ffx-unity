// FFXU (lane mp-duel-records): duels, the messages of channel 9, the rules byte of a duel's Start, and what a duel adds to
// the hash of a turn. Everything is little-endian. Every message is its kind u8 and its duel's id u32, and then:
//
//   1 Challenge: u32 to | u8 mode | u8 bracket | u8 flags | u8 starter | u16 recipe
//   2 Accept: u8 starter | u16 recipe        3 Decline: u8 reason        4 Pick: u8 seq | u8 chr (0xFF: a pass)
//   5 Records: u8 n | u32 length | a team of n in one raw deflate stream        6 Rematch, 7 Ready: nothing more
//
// Ported from the desktop multiplayer mod's PvpWire, which is in the public domain (CC0-1.0 OR Unlicense), and checked with
// its published vectors. The mod's lib/duels.lua has the same messages for its flow.
using System;

namespace FFXU.Modding.Net
{
    public static class DuelKind
    {
        public const byte Challenge = 1, Accept = 2, Decline = 3, Pick = 4, Records = 5, Rematch = 6, Ready = 7;
    }

    /// <summary>Why a duel was declined or called off. A reader takes any other number as Declined.</summary>
    public enum DeclineReason : byte
    {
        Declined = 0, Timeout = 1, Busy = 2, Left = 3, UnsupportedMode = 4,
        /// <summary>The player took the challenge back, or backed out before the battle.</summary>
        Withdrawn = 5,
        /// <summary>The records did not come, or no battle can be fought with them.</summary>
        BadRecords = 6,
        /// <summary>The player's save is another's just now (a shared battle's).</summary>
        SharedSave = 7,
        /// <summary>The challenger's game sends records of an older layout.</summary>
        UpdateNeeded = 8,
    }

    /// <summary>One message of channel 9; only the fields of its kind mean anything.</summary>
    public sealed class DuelMessage
    {
        /// <summary>The flag every Challenge carries: this game sends and reads teams of version 2.</summary>
        public const byte RecordsV2 = 1;

        public byte Kind;
        /// <summary>The challenger chooses it; with the challenger it names the duel.</summary>
        public uint Id;
        public uint To;
        public byte Mode, Bracket, Flags, Starter;
        public ushort Recipe;
        public DeclineReason Reason;
        public byte Seq, Chr;
        public OpponentTeam Team;
    }

    /// <summary>Reads and writes a <see cref="DuelMessage"/>. Neither ever throws for what is in it.</summary>
    public static class DuelWire
    {
        /// <summary>The most a team may take packed, and the longest message.</summary>
        public const int MaxPacked = 4096, MaxBytes = 10 + MaxPacked;

        /// <summary>The message in <paramref name="payload"/>, or null with <paramref name="why"/>.</summary>
        public static DuelMessage Read(byte[] payload, out string why)
        {
            if (payload == null || payload.Length == 0) { why = "the message is empty"; return null; }
            if (payload.Length > MaxBytes) { why = "the message is too long"; return null; }
            if (payload[0] < DuelKind.Challenge || payload[0] > DuelKind.Ready) { why = $"no such kind of message: {payload[0]}"; return null; }
            try
            {
                var r = new NetReader(payload);
                var m = new DuelMessage { Kind = payload[0], Id = r.U32() };
                switch (m.Kind)
                {
                    case DuelKind.Challenge:
                        m.To = r.U32(); m.Mode = r.U8(); m.Bracket = r.U8(); m.Flags = r.U8(); m.Starter = r.U8(); m.Recipe = r.U16();
                        break;
                    case DuelKind.Accept: m.Starter = r.U8(); m.Recipe = r.U16(); break;
                    case DuelKind.Decline: m.Reason = (DeclineReason)r.U8(); break;
                    case DuelKind.Pick: m.Seq = r.U8(); m.Chr = r.U8(); break;
                    case DuelKind.Records: m.Team = ReadTeam(ref r); break;
                }
                r.End();
                why = null;
                return m;
            }
            catch (NetFormatException e) { why = "the message is broken: " + e.Message; return null; }
        }

        private static OpponentTeam ReadTeam(ref NetReader r)
        {
            int n = r.U8();
            if (n < 1 || n > PvpTeams.MaxPerTeam) throw new NetFormatException($"records of {n} characters");
            uint length = r.U32();
            if (length > MaxPacked) throw new NetFormatException("the records are too long");
            byte[] raw = ModDeflate.Inflate(r.Raw((int)length), OpponentTeam.MaxBytesFor(n), out string why);
            if (raw == null) throw new NetFormatException("the records do not unpack: " + why);
            var team = OpponentTeam.Read(raw, out why) ?? throw new NetFormatException(why);
            if (team.Records.Count != n) throw new NetFormatException($"{team.Records.Count} records, not {n}");
            return team;
        }

        /// <summary>The payload of <paramref name="m"/>, or null with <paramref name="why"/>.</summary>
        public static byte[] Write(DuelMessage m, out string why)
        {
            why = null;
            var w = new NetWriter(m.Kind).U32(m.Id);
            switch (m.Kind)
            {
                case DuelKind.Challenge: w.U32(m.To).U8(m.Mode).U8(m.Bracket).U8(m.Flags).U8(m.Starter).U16(m.Recipe); break;
                case DuelKind.Accept: w.U8(m.Starter).U16(m.Recipe); break;
                case DuelKind.Decline: w.U8((byte)m.Reason); break;
                case DuelKind.Pick: w.U8(m.Seq).U8(m.Chr); break;
                case DuelKind.Rematch: case DuelKind.Ready: break;
                case DuelKind.Records:
                    if (m.Team == null) { why = "the records have no team"; return null; }
                    byte[] raw = m.Team.Write(out why);
                    if (raw == null) return null;
                    byte[] packed = ModDeflate.Deflate(raw);
                    if (packed.Length > MaxPacked) { why = "the records do not pack small enough"; return null; }
                    w.U8((byte)m.Team.Records.Count).U32((uint)packed.Length).Raw(packed);
                    break;
                default: why = $"no such kind of message: {m.Kind}"; return null;
            }
            return w.Body();
        }
    }

    /// <summary>The rules byte of a duel's Start.</summary>
    public static class PvpRules
    {
        /// <summary>What a game says in its Pose of what it can do: the two parity rules, duels, and beside that one that its
        /// player takes no challenges now.</summary>
        public const byte CapParity = 0x02, CapParityV2 = 0x04, CapDuels = 0x40, CapDuelsOff = 0x80;
        private const int Excluded = BattleStart.RallyCall | BattleStart.Pursuers | BattleStart.FullParty;

        public static bool IsDuel(byte rules) => (rules & BattleStart.Pvp) != 0;

        /// <summary>Why no Start may have these rules, or null: a duel goes with no Rally call, Pursuers or Full party.</summary>
        public static string Problem(byte rules) =>
            IsDuel(rules) && (rules & Excluded) != 0 ? "a duel cannot have a Rally call, Pursuers or a Full party" : null;

        /// <summary>The rules of a duel between games with these Pose capabilities. Without <see cref="BattleStart.ParityV1"/> in
        /// them there is no duel: the two games' random numbers would part. The room's other members do not count, but for
        /// <paramref name="allHashWithoutCues"/>: every member can read a Start with <see cref="BattleStart.HashNoCues"/>.</summary>
        public static byte For(byte mine, byte theirs, bool allHashWithoutCues)
        {
            int both = mine & theirs, rules = BattleStart.Pvp;
            if ((both & CapParity) != 0) rules |= BattleStart.ParityV1 | ((both & CapParityV2) != 0 ? BattleStart.ParityV2 : 0);
            return (byte)(allHashWithoutCues ? rules | BattleStart.HashNoCues : rules);
        }
    }

    /// <summary>
    /// What a duel adds to the hash of a turn, FNV-1a carried on from the battle's own: the eight stat bytes of every live
    /// actor in the order of their slots, bag A, bag B, and who has forfeited. The bags are the Start's and stay the same all
    /// battle: A's out of the Start's save, B's out of the opponent block.
    /// </summary>
    public static class PvpHash
    {
        /// <summary>The actor table: 31 of 0xF90 bytes; an actor whose byte at Live is not 0 counts, with the bytes at StatsAt.</summary>
        public const int Actors = BattleStart.SeatCount, ActorBytes = 0xF90, Live = 0xDD2, StatsAt = 0x5A8, StatBytes = PvpSync.StatCount;
        /// <summary>What comes after the stats, the same length every turn.</summary>
        public const int TailBytes = 2 * PvpBag.Bytes + 1;

        /// <summary>The stat bytes that count, one actor's behind the other's, out of the whole actor table.</summary>
        public static byte[] LiveStats(ReadOnlySpan<byte> actors)
        {
            if (actors.Length != Actors * ActorBytes) throw new ArgumentException("the whole actor table");
            var stats = new byte[Actors * StatBytes];
            int n = 0;
            for (int i = 0; i < Actors; i++)
            {
                var actor = actors.Slice(i * ActorBytes, ActorBytes);
                if (actor[Live] == 0) continue;
                actor.Slice(StatsAt, StatBytes).CopyTo(stats.AsSpan(n));
                n += StatBytes;
            }
            return stats.AsSpan(0, n).ToArray();
        }

        /// <summary>The rest of what is hashed: both bags and the forfeit (A 0, B 1, nobody 3).</summary>
        public static byte[] Tail(PvpBag a, PvpBag b, PvpTeam forfeit)
        {
            var tail = new byte[TailBytes];
            a.ToBytes().CopyTo(tail, 0);
            b.ToBytes().CopyTo(tail, PvpBag.Bytes);
            tail[TailBytes - 1] = (byte)forfeit;
            return tail;
        }

        /// <summary>The duel's hash of a turn from the battle's own.</summary>
        public static uint Extend(uint battle, ReadOnlySpan<byte> liveStats, PvpBag a, PvpBag b, PvpTeam forfeit)
        {
            if (liveStats.Length % StatBytes != 0) throw new ArgumentException("eight bytes for each actor");
            return Fnv(Fnv(battle, liveStats), Tail(a, b, forfeit));
        }

        private static uint Fnv(uint hash, ReadOnlySpan<byte> bytes)
        {
            foreach (byte b in bytes) hash = unchecked((hash ^ b) * 16777619u);
            return hash;
        }
    }
}
