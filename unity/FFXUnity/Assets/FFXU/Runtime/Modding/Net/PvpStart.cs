// FFXU (lane mp-duel-records): duels, the Start and the rules around it: who may challenge whom, who commands which actor,
// whose word counts, whether a Start is the duel both players agreed to, and what it means when somebody drops out.
//
// Ported from the desktop multiplayer mod's PvpStart, PvpGates and PvpFlow (its gate), which are in the public domain
// (CC0-1.0 OR Unlicense). The way from a challenge to the Start is the mod's lib/duels.lua.
using System;
using System.Collections.Generic;
using System.Linq;

namespace FFXU.Modding.Net
{
    /// <summary>What both players agreed to on channel 9: the draft, and the records each sent.</summary>
    public sealed class DuelAgreement
    {
        public uint DuelId, Challenger, Accepter;
        public byte Bracket;
        /// <summary>The opponent block's flags (<see cref="OpponentBlock.AutoLife"/>).</summary>
        public byte Flags;
        /// <summary>The picks in their order; the records are in the same order.</summary>
        public byte[] PicksA, PicksB;
        public OpponentTeam RecordsA, RecordsB;
    }

    /// <summary>What a duel's Start is made of, and whether one is the duel agreed to.</summary>
    public static class PvpStart
    {
        /// <summary>Where duels are fought, wherever the players are: the open plain of the Calm Lands, with one monster that
        /// never acts.</summary>
        public const uint StageLabel = 0x01A90005;
        /// <summary>The Start's flags and its two encounter bytes; no others.</summary>
        public const byte Flags = BattleStart.Scripted, EncounterA = 0, EncounterB = 0;

        /// <summary>Who commands each actor: team A the challenger, team B the accepter, and nobody all the others. A character that
        /// was not picked has no seat, which is right for a duel and wrong for any other battle.</summary>
        public static uint[] Seats(IReadOnlyList<byte> teamA, uint challenger, IReadOnlyList<byte> teamB, uint accepter)
        {
            if (PvpTeams.Problem(teamA, teamB) is { } why) throw new ArgumentException(why);
            var seats = new uint[BattleStart.SeatCount];
            foreach (byte c in teamA) seats[c] = challenger;
            foreach (byte c in teamB) seats[c] = accepter;
            return seats;
        }

        /// <summary>The Start's save: the challenger's with their team's records in it. <paramref name="save"/> is not changed.</summary>
        public static byte[] SaveFor(byte[] save, OpponentTeam mine)
        {
            PvpSave.Whole(save);
            var copy = (byte[])save.Clone();
            foreach (var r in mine.Records) r.PlySave.CopyTo(copy, PvpSave.PlyAt(r.Chr));
            return copy;
        }

        /// <summary>The Start's opponent block.</summary>
        public static OpponentBlock Block(DuelAgreement agreed) => new OpponentBlock
        {
            Bracket = agreed.Bracket, DuelId = agreed.DuelId, Flags = agreed.Flags, TeamA = (byte[])agreed.PicksA.Clone(),
            SumsA = agreed.RecordsA.Records.Select(r => r.Sums).ToArray(), TeamB = agreed.RecordsB,
        };

        /// <summary>
        /// The challenger's Start of the duel <paramref name="agreed"/>, or null with <paramref name="why"/>. It goes to the other game,
        /// and this one plays from it too: neither has a battle of its own to share.
        /// </summary>
        /// <param name="agreed">What both agreed to.</param>
        /// <param name="live">The challenger's own save as it is now. Not changed.</param>
        /// <param name="battle">The battle's number among the players.</param>
        /// <param name="rules">As <see cref="PvpRules.For"/> gives them.</param>
        /// <param name="random">Fills bytes for the random numbers both games begin with: any will do.</param>
        /// <param name="why">What is in the way; that the save has changed since the preview, say.</param>
        public static BattleStart Make(DuelAgreement agreed, byte[] live, uint battle, byte rules, Action<byte[]> random, out string why)
        {
            why = battle == 0 ? "the battle needs a number" : agreed.RecordsA.Problem() ?? agreed.RecordsB.Problem()
                ?? PvpTeams.Problem(agreed.PicksA, agreed.PicksB) ?? Changed(live, agreed.RecordsA);
            if (why != null) return null;
            var s = new BattleStart { Battle = battle, Label = StageLabel, Flags = Flags, Rules = rules, A = EncounterA, B = EncounterB,
                Save = SaveFor(live, agreed.RecordsA), Opponent = Block(agreed) };
            Seats(agreed.PicksA, agreed.Challenger, agreed.PicksB, agreed.Accepter).CopyTo(s.Seats, 0);
            var seed = new byte[4 * (BattleStart.Words + 2) + 2];
            random(seed);
            for (int i = 0; i < s.Brnd.Length; i++) s.Brnd[i] = BitConverter.ToUInt32(seed, 4 * i);
            s.Rnd = BitConverter.ToUInt32(seed, 4 * BattleStart.Words);
            s.Rnd2 = BitConverter.ToUInt32(seed, 4 * BattleStart.Words + 4);
            s.RandFixed = BitConverter.ToUInt16(seed, 4 * BattleStart.Words + 8);
            why = Problem(s, s.Opponent, agreed);
            return why == null ? s : null;
        }

        /// <summary>
        /// Why <paramref name="s"/> is not the duel that was agreed to, or null. The accepter's game asks before it takes anything
        /// from it: the challenger's game makes the Start from what both have seen, so an honest one always fits, and any other
        /// would put a stranger's save under the player's.
        /// </summary>
        public static string Problem(BattleStart s, OpponentBlock block, DuelAgreement agreed)
        {
            if (s.Label != StageLabel) return $"the battle is 0x{s.Label:X8}, not a duel's";
            if (s.A != EncounterA || s.B != EncounterB) return "the encounter bytes are not a duel's";
            if (s.Flags != Flags) return $"the flags are 0x{s.Flags:X2}, not a duel's";
            if (!PvpRules.IsDuel(s.Rules)) return "the rules are not a duel's";
            if (PvpRules.Problem(s.Rules) is { } rules) return rules;
            if ((s.Rules & BattleStart.ParityV1) == 0) return "the rules lack ParityV1, which a duel needs";
            if (s.Save == null || s.Save.Length != PvpSave.Size) return "the save block has a wrong length";
            uint[] seats = Seats(agreed.PicksA, agreed.Challenger, agreed.PicksB, agreed.Accepter);
            for (int i = 0; i < seats.Length; i++) if (s.Seats[i] != seats[i]) return $"seat {i} is not whose it was agreed to be";

            if (block == null) return "there is no opponent block";
            if (block.Problem() is { } broken) return broken;
            if (block.DuelId != agreed.DuelId) return "the block is another duel's";
            if (block.Bracket != agreed.Bracket) return $"the bracket is {block.Bracket}, not {agreed.Bracket}";
            if (block.Flags != agreed.Flags) return $"the block's flags are 0x{block.Flags:X2}, not 0x{agreed.Flags:X2}";
            if (!block.TeamA.AsSpan().SequenceEqual(agreed.PicksA)) return "team A is not the one picked";
            if (!block.TeamB.Write(out _).AsSpan().SequenceEqual(agreed.RecordsB.Write(out _))) return "team B is not the one its player sent";
            if (block.TeamB.Playable() is { } unplayable) return "team B: " + unplayable;
            return TeamAProblem(s.Save, block, agreed.RecordsA);
        }

        // team A is in the Start's save, where everything about it could be another than what was shown
        private static string TeamAProblem(byte[] save, OpponentBlock block, OpponentTeam shown)
        {
            if (!shown.Characters.AsSpan().SequenceEqual(block.TeamA)) return "team A's records are not those of its picks";
            for (int i = 0; i < shown.Records.Count; i++)
            {
                var r = shown.Records[i];
                if (!PvpSave.PlyOf(save, r.Chr).SequenceEqual(r.PlySave)) return $"character {r.Chr} is not as shown";
                if (!block.SumsA[i].Same(r.Sums)) return $"character {r.Chr}'s sums are not as shown";
                byte weapon = r.PlySave[PvpSave.WeaponWorn], armour = r.PlySave[PvpSave.ArmourWorn];
                if (!PvpSave.GearOf(save, weapon).SequenceEqual(r.Weapon)) return $"character {r.Chr}'s weapon is not as shown";
                if (OpponentRecord.IsWorn(armour) && !PvpSave.GearOf(save, armour).SequenceEqual(r.Armour)) return $"character {r.Chr}'s armour is not as shown";
            }
            // every piece the game would offer them, those behind a record's sixteen too
            for (int slot = 0; slot < PvpSave.GearSlots; slot++)
            {
                var piece = PvpSave.GearOf(save, slot);
                byte owner = piece[PvpSave.Owner], kind = piece[PvpSave.Kind];
                if (piece[PvpSave.InUse] == 0 || (piece[PvpSave.GearFlags] & PvpSave.Hidden) != 0 || !block.TeamA.Contains(owner)) continue;
                if (kind != PvpSave.KindWeapon && kind != PvpSave.KindArmour) return $"the gear in slot {slot} is of no kind";
                if (PvpSave.GearProblem(piece, owner, kind) is { } why) return $"the gear in slot {slot} is {why}";
            }
            return NotAsShown(save, shown);
        }

        /// <summary>What of a team in <paramref name="save"/> is not what its records showed, or null: the gear offered, the names, the
        /// bag, the shared commands.</summary>
        private static string NotAsShown(byte[] save, OpponentTeam shown)
        {
            foreach (var r in shown.Records)
            {
                if (!SameGear(PvpSave.Owned(save, r.Chr, PvpSave.KindWeapon, r.PlySave[PvpSave.WeaponWorn]), r.Weapons))
                    return $"character {r.Chr}'s weapons are not as shown";
                if (!SameGear(PvpSave.Owned(save, r.Chr, PvpSave.KindArmour, r.PlySave[PvpSave.ArmourWorn]), r.Armours))
                    return $"character {r.Chr}'s armours are not as shown";
                if (!PvpSave.NameOf(save, r.Chr).SequenceEqual(r.Name)) return $"character {r.Chr}'s name is not as shown";
            }
            if (!PvpSave.BagOf(save).Same(shown.Bag)) return "the bag is not as shown";
            return PvpSave.SharedOf(save).SequenceEqual(shown.Shared) ? null : "the shared commands are not as shown";
        }

        private static bool SameGear(List<byte[]> a, List<byte[]> b) => a.Count == b.Count && a.Zip(b, (x, y) => x.AsSpan().SequenceEqual(y)).All(same => same);

        /// <summary>Why the challenger's own save no longer fits the records they sent, or null: an item used, gear changed or a name
        /// given while the preview was open. The duel is called off then (<see cref="DeclineReason.Withdrawn"/>), for the accepter's
        /// game would refuse the Start.</summary>
        public static string Changed(byte[] live, OpponentTeam mine)
        {
            PvpSave.Whole(live);
            foreach (var r in mine.Records)
            {
                byte weapon = r.PlySave[PvpSave.WeaponWorn], armour = r.PlySave[PvpSave.ArmourWorn];
                var ply = PvpSave.PlyOf(live, r.Chr);
                if (ply[PvpSave.WeaponWorn] != weapon || !PvpSave.GearOf(live, weapon).SequenceEqual(r.Weapon)) return $"character {r.Chr} has another weapon now";
                if (ply[PvpSave.ArmourWorn] != armour || OpponentRecord.IsWorn(armour) && !PvpSave.GearOf(live, armour).SequenceEqual(r.Armour))
                    return $"character {r.Chr} has another armour now";
            }
            return NotAsShown(live, mine);
        }

        /// <summary>Whether the challenger's game may ask for the duel's battle in this update.</summary>
        /// <param name="due">Both said Ready and the countdown is over.</param>
        /// <param name="noBattle">No shared battle runs or is on its way.</param>
        /// <param name="saveFree">No duel's block is in the place of the player's save.</param>
        /// <param name="ownSave">The live save is the player's own, not a host's.</param>
        /// <param name="freeField">The player stands on the field, with no battle asked for.</param>
        public static bool MayStart(bool due, bool noBattle, bool saveFree, bool ownSave, bool freeField) =>
            due && noBattle && saveFree && ownSave && freeField;

        /// <summary>Why a Start whose battle was asked for comes to nothing, or null while it still stands. Asked every update until
        /// the battle has begun to load: till then the opponent's records are in the live save, and nothing else would put the
        /// player's own back.</summary>
        /// <param name="armed">The duel is still the one both said Ready to.</param>
        /// <param name="sameRequest">The game still has this duel's request for a battle.</param>
        /// <param name="battleStatus">The battle's status, 0 for none.</param>
        public static string StartLost(bool armed, bool sameRequest, int battleStatus)
        {
            if (!armed) return "the duel was called off before its battle began";
            return battleStatus == 0 && !sameRequest ? "the game dropped the duel's battle" : null;
        }

        /// <summary>Whose word counts in a battle: the room's host's, and in a duel the challenger's, host or not. Ask it each time: the
        /// host can change, the challenger never does.</summary>
        public static uint Authority(bool duel, uint challenger, uint host) => duel ? challenger : host;

        /// <summary>Whether a Start from <paramref name="from"/> may be looked into: an ordinary one from the host, a duel's from the
        /// challenger of the duel this game's player accepted and both said Ready to. <paramref name="armed"/> is that one, or null.
        /// Any other duel is refused with <see cref="DuelDrops.Refused"/> before anything is taken from it.</summary>
        public static bool TakesStart(uint from, uint me, uint host, byte rules, uint duelId, DuelAgreement armed) =>
            PvpRules.IsDuel(rules)
                ? armed != null && duelId != 0 && duelId == armed.DuelId && from == armed.Challenger && me == armed.Accepter
                : from == host;
    }

    /// <summary>What a duel is after somebody dropped out: the same in both games.</summary>
    public readonly struct DuelVerdict
    {
        /// <summary>It is over without a result: the fight had not begun.</summary>
        public readonly bool CalledOff;
        /// <summary>The team that loses it, or None.</summary>
        public readonly PvpTeam Forfeit;

        private DuelVerdict(bool calledOff, PvpTeam forfeit) { CalledOff = calledOff; Forfeit = forfeit; }

        internal static readonly DuelVerdict GoesOn = new DuelVerdict(false, PvpTeam.None), Off = new DuelVerdict(true, PvpTeam.None);
        internal static DuelVerdict Lost(PvpTeam team) => new DuelVerdict(false, team);
        /// <summary>Whether the duel is over.</summary>
        public bool Over => CalledOff || Forfeit == PvpTeam.A || Forfeit == PvpTeam.B;
    }

    /// <summary>
    /// Leaving, dropping out and falling silent in one duel's battle. Both games hand it the same messages in the relay's order,
    /// their own among them, and the first that decides decides for both. Go is the line: before it a duel is called off, after it
    /// whoever is out has lost.
    /// </summary>
    public sealed class DuelDrops
    {
        /// <summary>Reasons of the battle channel's Dropped: a timeout only proposed, which a Go the relay ordered first makes void; a
        /// duel's Start refused; the sender's opponent has fallen silent.</summary>
        public const uint Proposed = 8, Refused = 10, Silent = 11;

        private readonly uint _challenger, _accepter;
        private readonly HashSet<uint> _dropped = new HashSet<uint>();
        private bool _told;

        public DuelDrops(uint challenger, uint accepter) { _challenger = challenger; _accepter = accepter; }

        /// <summary>What was decided.</summary>
        public DuelVerdict Verdict { get; private set; } = DuelVerdict.GoesOn;

        public PvpTeam TeamOf(uint player) => player == _challenger ? PvpTeam.A : player == _accepter ? PvpTeam.B : PvpTeam.None;
        /// <summary>The other of the two, 0 for anybody else.</summary>
        public uint Other(uint player) => player == _challenger ? _accepter : player == _accepter ? _challenger : 0;

        /// <summary>A Dropped of the duel's battle was read; <paramref name="go"/>: a Go came before it.</summary>
        public DuelVerdict Dropped(uint from, uint reason, bool go)
        {
            // no honest game reports a silence before Go, and only a sender's first word counts
            if (Verdict.Over || reason == Silent && !go || reason == Proposed && go || !_dropped.Add(from)) return DuelVerdict.GoesOn;
            return Out(reason == Silent ? Other(from) : from, go);
        }

        /// <summary>A member left the room.</summary>
        public DuelVerdict Left(uint player, bool go) => Verdict.Over ? DuelVerdict.GoesOn : Out(player, go);

        private DuelVerdict Out(uint player, bool go)
        {
            PvpTeam team = TeamOf(player);
            if (team == PvpTeam.None) return DuelVerdict.GoesOn;
            return Verdict = go ? DuelVerdict.Lost(team) : DuelVerdict.Off;
        }

        /// <summary>Whether to report the opponent's silence (<see cref="Silent"/>, to everyone) now: once a battle. It decides
        /// nothing until it comes back, since both can report each other.</summary>
        public bool ReportSilence(bool opponentSilent)
        {
            if (!opponentSilent || _told || Verdict.Over) return false;
            return _told = true;
        }

        /// <summary>How long an opponent may say nothing, in milliseconds: twice the room's time for a turn, 20 s at least, and 90 s
        /// where a turn has no limit.</summary>
        public static int SilenceMs(int turnSeconds) => turnSeconds > 0 ? Math.Max(2000 * turnSeconds, 20000) : 90000;
    }

    /// <summary>The kinds of room, by their number on the wire.</summary>
    public enum RoomMode : byte { Coop = 1, FiendMaster = 2, Hunt = 3, Wander = 4 }

    /// <summary>Why a player cannot be challenged now.</summary>
    public enum ChallengeBlock : byte
    {
        None, NoRoom, Self, Spectator, HuntMode, CoopGuests, FiendBattle, SharedSave, NotSupported, DuelsOff, InBattle, ThemInBattle, NotHere, Busy, NotFree, ThemNotFree,
    }

    /// <summary>What decides whether <see cref="Me"/> may challenge <see cref="Them"/>.</summary>
    public struct ChallengeFacts
    {
        public bool InRoom;
        public RoomMode Mode;
        public uint Me, Them, Host;
        public bool MeSpectator, ThemSpectator;
        /// <summary>A shared battle runs in the room.</summary>
        public bool SharedBattle;
        /// <summary>This game's save is another player's just now.</summary>
        public bool MeSharedSave;
        /// <summary>What the other's Pose says (<see cref="PvpRules"/>).</summary>
        public byte TheirCapabilities;
        public bool MeInBattle, ThemInBattle, SameArea;
        /// <summary>In a duel already, or answering a challenge.</summary>
        public bool MeBusy;
        /// <summary>On the field with nothing open.</summary>
        public bool MeFree, ThemFree;
    }

    /// <summary>Who may duel: anybody in Wander and, outside its battles, in Fiend Master; in Co-op only when one of the
    /// two is the host; nobody in Hunt.</summary>
    public static class PvpGate
    {
        /// <summary>The first thing in the way of a challenge, or None.</summary>
        public static ChallengeBlock Check(in ChallengeFacts f)
        {
            if (!f.InRoom) return ChallengeBlock.NoRoom;
            if (f.Them == f.Me) return ChallengeBlock.Self;
            if (f.MeSpectator || f.ThemSpectator) return ChallengeBlock.Spectator;
            if (f.Mode == RoomMode.Hunt) return ChallengeBlock.HuntMode;
            if (f.Mode == RoomMode.Coop && f.Me != f.Host && f.Them != f.Host) return ChallengeBlock.CoopGuests;
            if (f.Mode == RoomMode.FiendMaster && f.SharedBattle) return ChallengeBlock.FiendBattle;
            if (f.MeSharedSave) return ChallengeBlock.SharedSave;
            const int able = PvpRules.CapDuels | PvpRules.CapParity;
            if ((f.TheirCapabilities & able) != able) return ChallengeBlock.NotSupported;
            if ((f.TheirCapabilities & PvpRules.CapDuelsOff) != 0) return ChallengeBlock.DuelsOff;
            if (f.MeInBattle) return ChallengeBlock.InBattle;
            if (f.ThemInBattle) return ChallengeBlock.ThemInBattle;
            if (!f.SameArea) return ChallengeBlock.NotHere;
            if (f.MeBusy) return ChallengeBlock.Busy;
            if (!f.MeFree) return ChallengeBlock.NotFree;
            return f.ThemFree ? ChallengeBlock.None : ChallengeBlock.ThemNotFree;
        }

        /// <summary>Whether the room lets a challenge from <paramref name="from"/> reach the player at all: the challenger's own game asked
        /// the same, but its word is a stranger's. One it does not is declined with <see cref="DeclineReason.UnsupportedMode"/>.</summary>
        /// <param name="mode">The room's.</param>
        /// <param name="me">This game's player.</param>
        /// <param name="from">The challenger.</param>
        /// <param name="host">The room's host.</param>
        /// <param name="meSpectator">This game's player only watches.</param>
        /// <param name="fromPlays">The challenger is a member of the room, and no spectator.</param>
        public static bool RoomAllows(RoomMode mode, uint me, uint from, uint host, bool meSpectator, bool fromPlays) =>
            mode != RoomMode.Hunt && !meSpectator && fromPlays && (mode != RoomMode.Coop || me == host || from == host);
    }
}
