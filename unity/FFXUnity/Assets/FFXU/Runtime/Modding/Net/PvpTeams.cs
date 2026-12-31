// FFXU (lane mp-duel-records): duels, the two teams: who fights for whom, how a duel ends, and the draft that makes the
// teams. No game memory here: a caller reads the actors and asks.
//
// Ported from the desktop multiplayer mod's pure duel rules (PvpTeams, PvpDraft), which are in the public domain
// (CC0-1.0 OR Unlicense). Every game has to come to the same answers, so change nothing here alone.
//
// A battle actor's number is its character's, so no two actors can be one character: the two players draft, and a pick
// takes that character from both. Team A is the challenger's, team B the accepter's.
using System;
using System.Collections.Generic;
using System.Linq;

namespace FFXU.Modding.Net
{
    /// <summary>Whom an actor fights for. The byte is on the wire (the forfeit byte of a duel's hash).</summary>
    public enum PvpTeam : byte
    {
        /// <summary>The challenger's.</summary>
        A = 0,
        /// <summary>The accepter's.</summary>
        B = 1,
        /// <summary>The stage's own monster, which never acts.</summary>
        Placeholder = 2,
        None = 3,
    }

    /// <summary>How a duel ended; None while both teams stand.</summary>
    public enum PvpResult : byte { None = 0, AWins = 1, BWins = 2, Draw = 3, AForfeits = 4, BForfeits = 5 }

    /// <summary>One battle actor as the rules read it.</summary>
    public readonly struct PvpActor
    {
        public readonly int Slot;
        public readonly uint Hp;
        /// <summary>In the battle (actor +0xDC8), both active bytes set (+0xDD2, +0xDD3), KO (+0xDCC), stone (+0xDCE), escaped (+0xDCD).</summary>
        public readonly bool InBattle, Active, Ko, Stone, Fled;

        public PvpActor(int slot, bool inBattle, bool active, uint hp, bool ko, bool stone, bool fled = false)
        {
            Slot = slot; InBattle = inBattle; Active = active; Hp = hp; Ko = ko; Stone = stone; Fled = fled;
        }

        /// <summary>Can fight on: the game's own test, asked for each team.</summary>
        public bool Able => InBattle && Active && Hp > 0 && !Ko && !Stone && !Fled;
        /// <summary>Can be aimed at (a stoned actor can).</summary>
        public bool Targetable => InBattle && !Ko;
    }

    /// <summary>The two teams of a duel, by character.</summary>
    public sealed class PvpTeams
    {
        public const int MaxPerTeam = 3;
        /// <summary>Characters 0 to 6 can duel: never Seymour (7) or an aeon.</summary>
        public const byte LastCharacter = 6;
        /// <summary>The actor slots of monsters.</summary>
        public const int FirstMonster = 0x14, LastMonster = 0x1B;

        private readonly byte[] _a, _b;

        public PvpTeams(IReadOnlyList<byte> a, IReadOnlyList<byte> b)
        {
            if (Problem(a, b) is { } why) throw new ArgumentException(why);
            _a = a.ToArray();
            _b = b.ToArray();
        }

        public IReadOnlyList<byte> A => _a;
        public IReadOnlyList<byte> B => _b;

        /// <summary>Why these are no two teams, or null.</summary>
        public static string Problem(IReadOnlyList<byte> a, IReadOnlyList<byte> b)
        {
            int seen = 0;
            foreach (var team in new[] { a, b })
            {
                if (team == null || team.Count < 1 || team.Count > MaxPerTeam) return "a team has one to three characters";
                foreach (byte c in team)
                {
                    if (c > LastCharacter) return $"character {c} cannot duel";
                    if ((seen & 1 << c) != 0) return $"character {c} is there twice";
                    seen |= 1 << c;
                }
            }
            return null;
        }

        public PvpTeam TeamOf(int actor)
        {
            if (actor >= FirstMonster && actor <= LastMonster) return PvpTeam.Placeholder;
            if (actor < 0 || actor > LastCharacter) return PvpTeam.None;
            return Array.IndexOf(_a, (byte)actor) >= 0 ? PvpTeam.A : Array.IndexOf(_b, (byte)actor) >= 0 ? PvpTeam.B : PvpTeam.None;
        }

        /// <summary>The team of a place in the battle's party: 0 to 2 are A's, 3 to 5 are B's.</summary>
        public static PvpTeam TeamOfPartySlot(int slot) =>
            slot >= 0 && slot <= 2 ? PvpTeam.A : slot >= 3 && slot <= 5 ? PvpTeam.B : PvpTeam.None;

        public static PvpTeam Other(PvpTeam team) => team == PvpTeam.A ? PvpTeam.B : team == PvpTeam.B ? PvpTeam.A : PvpTeam.None;

        /// <summary>Whom <paramref name="acting"/> can aim at, a bit for each actor: its own team as the party, the other team
        /// as the monsters. Nobody for an actor of no team.</summary>
        public (uint Own, uint Foes) SideMasks(int acting, IEnumerable<PvpActor> actors)
        {
            PvpTeam mine = TeamOf(acting);
            if (mine != PvpTeam.A && mine != PvpTeam.B) return (0, 0);
            uint own = 0, foes = 0;
            foreach (var x in actors)
            {
                if (!x.Targetable) continue;
                PvpTeam team = TeamOf(x.Slot);
                if (team == mine) own |= 1u << x.Slot;
                else if (team == Other(mine)) foes |= 1u << x.Slot;
            }
            return (own, foes);
        }

        /// <summary>The result as the actors stand. A player who left comes first (<paramref name="forfeit"/>), then an actor
        /// who escaped (its team forfeits), then a team with nobody able loses; both at once is a draw.</summary>
        /// <param name="actors">Every actor of the battle; those of no team count for nothing.</param>
        /// <param name="forfeit">The team whose player is out of the duel.</param>
        /// <param name="fleeBy">The actor whose Flee ran in this update, or -1. The game marks every party actor of both teams
        /// as escaped then, and only this tells whose forfeit it is. Without one, both teams escaping is a draw.</param>
        public PvpResult Result(IEnumerable<PvpActor> actors, PvpTeam forfeit = PvpTeam.None, int fleeBy = -1)
        {
            if (forfeit == PvpTeam.A || forfeit == PvpTeam.B) return Forfeits(forfeit);
            bool aAble = false, bAble = false, aFled = false, bFled = false;
            foreach (var x in actors)
            {
                PvpTeam team = TeamOf(x.Slot);
                if (team == PvpTeam.A) { aFled |= x.Fled; aAble |= x.Able; }
                else if (team == PvpTeam.B) { bFled |= x.Fled; bAble |= x.Able; }
            }
            if (aFled && bFled) return Forfeits(TeamOf(fleeBy));
            if (aFled || bFled) return Forfeits(aFled ? PvpTeam.A : PvpTeam.B);
            return aAble ? bAble ? PvpResult.None : PvpResult.AWins : bAble ? PvpResult.BWins : PvpResult.Draw;
        }

        private static PvpResult Forfeits(PvpTeam team) =>
            team == PvpTeam.A ? PvpResult.AForfeits : team == PvpTeam.B ? PvpResult.BForfeits : PvpResult.Draw;

        /// <summary>What the game is told of the battle's end: 2, the way of a won battle and the same in every game, once there
        /// is a result; 0 while it goes on.</summary>
        public static int EndStatus(PvpResult result) => result == PvpResult.None ? 0 : 2;

        /// <summary>The team that won, None for a draw or no result.</summary>
        public static PvpTeam Winner(PvpResult result) => result switch
        {
            PvpResult.AWins or PvpResult.BForfeits => PvpTeam.A,
            PvpResult.BWins or PvpResult.AForfeits => PvpTeam.B,
            _ => PvpTeam.None,
        };
    }

    /// <summary>What came of a pick.</summary>
    public enum PickVerdict : byte { Accepted, Done, WrongSeq, NotYourTurn, BadCharacter, Struck }

    /// <summary>The draft: six picks in the order A, B, B, A, A, B. Every game applies the picks in the relay's order, so all
    /// hold one list.</summary>
    public sealed class PvpDraft
    {
        /// <summary>The pick of a player with nobody left to choose: that team fights short.</summary>
        public const byte Pass = 0xFF;
        /// <summary>ply_save +0x2C bit 0: the character is in the party now. (Bit 4, "has ever joined", stays set for one who left.)</summary>
        public const byte InParty = 0x01;

        private static readonly PvpTeam[] Turns = { PvpTeam.A, PvpTeam.B, PvpTeam.B, PvpTeam.A, PvpTeam.A, PvpTeam.B };
        private readonly List<byte> _a = new List<byte>(3), _b = new List<byte>(3);
        private int _struck;

        /// <summary>Whose turn each pick is.</summary>
        public static IReadOnlyList<PvpTeam> Order => Turns;

        /// <summary>The number of the next pick, from 0.</summary>
        public int Seq { get; private set; }
        public bool Done => Seq >= Turns.Length;
        /// <summary>Whose pick it is, None once done.</summary>
        public PvpTeam Turn => Done ? PvpTeam.None : Turns[Seq];
        public IReadOnlyList<byte> PicksA => _a;
        public IReadOnlyList<byte> PicksB => _b;
        /// <summary>It is over and a team has nobody: there is no duel.</summary>
        public bool Failed => Done && (_a.Count == 0 || _b.Count == 0);

        /// <summary>Applies one pick. A refused one changes nothing.</summary>
        public PickVerdict Apply(PvpTeam from, int seq, byte chr)
        {
            if (Done) return PickVerdict.Done;
            if (seq != Seq) return PickVerdict.WrongSeq;
            if (from != Turns[Seq]) return PickVerdict.NotYourTurn;
            if (chr != Pass)
            {
                if (chr > PvpTeams.LastCharacter) return PickVerdict.BadCharacter;
                if ((_struck & 1 << chr) != 0) return PickVerdict.Struck;
                _struck |= 1 << chr;
                (from == PvpTeam.A ? _a : _b).Add(chr);
            }
            Seq++;
            return PickVerdict.Accepted;
        }

        /// <summary>Whether a player whose characters are <paramref name="pool"/> (a bit each) may pick <paramref name="chr"/> now.</summary>
        public bool CanPick(int pool, int chr) => chr >= 0 && chr <= PvpTeams.LastCharacter && (pool & ~_struck & 1 << chr) != 0;

        /// <summary>Whether that player has anybody left to pick; one who has not passes.</summary>
        public bool HasChoice(int pool) => (pool & ~_struck & 0x7F) != 0;

        /// <summary>The pick of a player who made none in time: the first of <paramref name="front"/> (their front line) who is
        /// free, then the lowest character, else a pass.</summary>
        public byte AutoPick(int pool, ReadOnlySpan<byte> front)
        {
            foreach (byte c in front) if (CanPick(pool, c)) return c;
            for (byte c = 0; c <= PvpTeams.LastCharacter; c++) if (CanPick(pool, c)) return c;
            return Pass;
        }
    }
}
