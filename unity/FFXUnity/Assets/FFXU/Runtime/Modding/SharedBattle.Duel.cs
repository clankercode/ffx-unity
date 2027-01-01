// FFXU (lane mp-duel-engine): a duel as a shared battle: this player's three against another's, in both games. It is the
// guest's way through SharedBattle.cs on both sides. The challenger has no battle of its own to share either: both games
// borrow the player's save, are driven from the one Start, wait loaded for Go, and give the save back at the end. The
// challenger only makes the Start and says Go (PvpStart.Authority). What is a duel's alone is here: the two teams in one
// save block, how it ends, and that nobody wins or loses anything of their own by it.
//
// The rules of who has lost are the desktop multiplayer mod's (its PvpStart and PvpStartGame, in the public domain,
// CC0-1.0 OR Unlicense): both games have to decide alike. docs/multiplayer-duels.md.
using System;
using FFXU.Interop;
using FFXU.Modding.Net;
using FFXU.Runtime.UI.Battle;
using Refusal = FFXU.Interop.FfxGame.BattleSyncRefusal;
using Owner = FFXU.Interop.FfxGame.BattleSyncOwner;
using TapEvent = FFXU.Interop.FfxGame.BattleSyncEvent;

namespace FFXU.Modding
{
    /// <summary>What a duel asks of the game beside <see cref="IBattleSyncGame"/>. A game without it plays none.</summary>
    public interface IBattleDuelGame
    {
        /// <summary>As <see cref="IBattleSyncGame.Borrow"/>, for a save with both teams in it: the names in it stay.</summary>
        bool BorrowForDuel(byte[] save, out string why);
        /// <summary>As <see cref="IBattleSyncGame.Drive"/>, for a duel on a save with both teams in it.</summary>
        Refusal DriveDuel(in FfxGame.BattleSyncStart start, in FfxGame.BattleDuel duel, byte[] save);
        /// <summary>Where the duel stands; false when this game plays none.</summary>
        bool TryDuel(out FfxGame.BattleDuelStatus state);
        /// <summary>Ends the duel at the game's next look. The first word counts.</summary>
        bool ForfeitDuel(FfxGame.DuelLeaver who);
        /// <summary>The player's save and the tables a team is made with, or null.</summary>
        PvpFacts DuelFacts();
        /// <summary>The sides, for those who draw the battle.</summary>
        BattleDuelState DuelState { set; }
    }

    public sealed partial class SharedBattle
    {
        internal const string NoDuel = "no duel runs", NoDuels = "this game cannot play duels";

        private sealed class DuelRun
        {
            public BattleStart Start;
            public DuelAgreement Agreed;
            public DuelField Field;
            public DuelDrops Drops;
            public BattleDuelState State;
        }

        /// <summary>The duel that is shared.</summary>
        private DuelRun _duel;
        /// <summary>What was armed before the duel armed for itself. It is so again once the duel is over and the save is back.</summary>
        private (Roles Role, byte Rules, Owner[] Seats)? _resume;

        /// <summary>The sides of the duel, the last one's after it, null before the first. <see cref="BattleDuelState.Active"/> says
        /// whether its battle runs.</summary>
        public BattleDuelState Duel { get; private set; }

        /// <summary>
        /// Plays the duel <paramref name="agreed"/> from the Start <paramref name="s"/>, on the challenger's game and on the accepter's
        /// alike. It arms and seats by itself, borrows the save and then asks for the battle, which waits for <see cref="Go"/>.
        /// Null, or why not, with nothing changed.
        /// </summary>
        /// <param name="game">The running game.</param>
        /// <param name="s">The Start: the challenger's own (<see cref="PvpStart.Make"/>), or as it came.</param>
        /// <param name="agreed">What this player agreed to. The Start is held against it, whoever made it.</param>
        /// <param name="me">This player.</param>
        /// <param name="now">The time, in seconds.</param>
        public string PlayDuel(IBattleSyncGame game, BattleStart s, DuelAgreement agreed, uint me, double now)
        {
            if (game is not { Running: true }) return NoGame;
            if (game is not IBattleDuelGame duels || !duels.TryDuel(out _)) return NoDuels;
            if (Shared) return "a shared battle runs";
            if (Watching || game.Borrowed) return "the last shared battle is not over yet";
            int team = me == agreed.Challenger ? BattleDuelState.TeamA : me == agreed.Accepter ? BattleDuelState.TeamB : BattleDuelState.NoTeam;
            if (team == BattleDuelState.NoTeam || agreed.Challenger == agreed.Accepter) return "this player is not in the duel";
            string why = PvpStart.Problem(s, s.Opponent, agreed) ?? Unplayable(s, true);
            if (why != null) return why;
            var field = PvpApply.Field(s.Save, s.Opponent, out why);
            if (field == null) return why;

            var before = (Role, Rules, _seated ? (Owner[])_seats.Clone() : null);
            why = Arm(game, Roles.Guest, (uint)(s.Rules & ArmRules)) ?? Seat(game, Owners(s, me));
            if (why == null)
            {
                _duel = new DuelRun { Start = s, Agreed = agreed, Field = field, Drops = new DuelDrops(agreed.Challenger, agreed.Accepter),
                    State = new BattleDuelState(agreed.DuelId, Mask(agreed.PicksA), Mask(agreed.PicksB), team) };
                why = Apply(s, now);
            }
            if (why != null)
            {
                _duel = null;
                Rearm(game, before);
                return why;
            }
            _resume = before;
            duels.DuelState = Duel = _duel.State;
            return null;
        }

        private static byte Mask(byte[] characters)
        {
            int mask = 0;
            foreach (byte c in characters) mask |= 1 << c;
            return (byte)mask;
        }

        private static Owner[] Owners(BattleStart s, uint me)
        {
            var owners = new Owner[FfxGame.BattleSyncSeats];
            for (int i = 0; i < owners.Length; i++) owners[i] = s.Seats[i] == 0 ? Owner.Game : s.Seats[i] == me ? Owner.Local : Owner.Remote;
            return owners;
        }

        private void Rearm(IBattleSyncGame game, (Roles Role, byte Rules, Owner[] Seats) before)
        {
            if (before.Role == Roles.None) { End(game, null); return; }
            // the duel's seats are nobody's in a battle beside each other
            _seated = before.Seats != null;
            if (_seated) before.Seats.CopyTo(_seats, 0);
            else Array.Clear(_seats, 0, _seats.Length);
            Arm(game, before.Role, before.Rules);
        }

        /// <summary>What the native side needs beside the Start and the block.</summary>
        internal static FfxGame.BattleDuel Native(OpponentBlock block, DuelField field)
        {
            byte[] Team(byte[] of)
            {
                var team = new byte[FfxGame.DuelTeamSize];
                for (int i = 0; i < team.Length; i++) team[i] = i < of.Length ? of[i] : FfxGame.DuelNobody;
                return team;
            }
            var duel = new FfxGame.BattleDuel
            {
                Flags = (block.Flags & OpponentBlock.AutoLife) != 0 ? FfxGame.DuelAutoLife : (byte)0,
                TeamA = Team(block.TeamA), TeamB = Team(block.TeamB.Characters), SharedB = (byte[])block.TeamB.Shared.Clone(), BagB = block.TeamB.Bag.ToBytes(),
                Abilities = new byte[FfxGame.DuelCharacters * FfxGame.DuelAbilityBytes],
            };
            foreach (var record in field.AbilityTable)
            {
                duel.Given |= (byte)(1 << record.Key);
                record.Value.CopyTo(duel.Abilities, record.Key * FfxGame.DuelAbilityBytes);
            }
            return duel;
        }

        // ---- the start's way through SharedBattle.cs ----

        private bool Lend(IBattleSyncGame game, out string why) =>
            _duel != null ? ((IBattleDuelGame)game).BorrowForDuel(_duel.Field.Save, out why) : game.Borrow(_start.Save, out why);

        private Refusal Ask(IBattleSyncGame game, in FfxGame.BattleSyncStart start)
        {
            if (_duel == null) return game.Drive(in start, _start.Save);
            // given up while the game was not ready for it: it is not asked for again
            if (_duel.State.Decided) return Refusal.Replaced;
            var duel = Native(_duel.Start.Opponent, _duel.Field);
            return ((IBattleDuelGame)game).DriveDuel(in start, in duel, _duel.Field.Save);
        }

        // ---- the end ----

        /// <summary>The first result is the game's, and it stays: from the deciding blow on, seconds before the battle's end is told,
        /// whoever leaves has not lost by it. So the game is asked before anybody's leaving counts. (Before the battle starts it
        /// may still have the last duel's result.)</summary>
        private void HearResult(IBattleSyncGame game)
        {
            if (_duel == null || _duel.State.Decided || Phase < Phases.Loading) return;
            // (a draw whose six never stood is this game's alone: it could not load the duel)
            if (game is IBattleDuelGame duels && duels.TryDuel(out var s) && s.Result != 0 && s.Hidden != 0) Settle((PvpResult)s.Result, false);
        }

        /// <summary>This player gives the duel up: lost after Go, called off before it. The other game has to be told (the
        /// <c>duel</c> event says so).</summary>
        public string Forfeit(IBattleSyncGame game)
        {
            if (_duel == null) return NoDuel;
            HearResult(game);
            if (_duel.State.Decided) return "the duel is decided";
            Leave(game, Own(), true);
            return null;
        }

        /// <summary>A Dropped of the duel's battle came, this game's own too, in the relay's order (<see cref="DuelDrops"/>). Go is the
        /// line, so <see cref="Go"/> has to be called when the relay brings that, not when it is sent. True when it ended the duel.</summary>
        public bool Dropped(IBattleSyncGame game, uint from, uint reason) => _duel != null && Out(game, _duel.Drops.Dropped(from, reason, _go));

        /// <summary>A member left the room. True when it ended the duel.</summary>
        public bool Left(IBattleSyncGame game, uint player) => _duel != null && Out(game, _duel.Drops.Left(player, _go));

        private bool Out(IBattleSyncGame game, DuelVerdict verdict)
        {
            HearResult(game);
            if (!verdict.Over || _duel.State.Decided) return false;
            Leave(game, verdict, false);
            return true;
        }

        /// <summary>What it is when this player is out of the duel now.</summary>
        private DuelVerdict Own() => _go ? DuelVerdict.Lost((PvpTeam)_duel.State.LocalTeam) : DuelVerdict.Off;

        private void Leave(IBattleSyncGame game, DuelVerdict verdict, bool tell)
        {
            Decide(game, verdict, tell);
            if (!_driven) Drop(game, "it was called off before its battle began");
            else if (!_go)
            {
                // the battle waits at the barrier, or will: it ends as soon as it begins
                _go = true;
                game.Go();
            }
        }

        private void Decide(IBattleSyncGame game, DuelVerdict verdict, bool tell)
        {
            var who = verdict.CalledOff ? FfxGame.DuelLeaver.CalledOff : (FfxGame.DuelLeaver)verdict.Forfeit;
            // refused: the game runs beside this, and may have decided it since it was asked
            if (game is IBattleDuelGame duels && !duels.ForfeitDuel(who)) HearResult(game);
            Settle(ResultOf(verdict), tell);
        }

        /// <summary>The duel has ended so on this game, told once. No result: it is called off.</summary>
        private void Settle(PvpResult result, bool tell)
        {
            var state = _duel.State;
            if (state.Decided) return;
            (state.Result, state.CalledOff) = ((uint)result, result == PvpResult.None);
            Push(new SharedBattleEvent { Kind = "duel", Battle = Battle, Turn = Turn, Duel = state, Tell = tell });
        }

        /// <summary>The sharing ends before the duel did (the mod, its link, the player, the save): this player is out of it. The
        /// native battle ends at its next look, and is no fight of six that goes on alone. The duel's sides, or null for no duel.</summary>
        private BattleDuelState OutOfDuel(IBattleSyncGame game)
        {
            if (_duel == null) return null;
            HearResult(game);
            if (!_duel.State.Decided) Decide(game, Own(), true);
            // its battle never started, or is gone with the game: the battle's screens wait for its sides no longer
            if (game == null || Phase < Phases.Loading) BattleSides.Withdraw();
            if (game == null) _duel.State.Active = false;
            return _duel.State;
        }

        /// <summary>The battle's end as the tap tells it. The game's word is "won" for everybody; who has won is the duel's.</summary>
        private void ReadDuelsEnd(IBattleSyncGame game, in TapEvent e)
        {
            if (Phase < Phases.Loading || e.Battle != _native || e.Kind != TapEvent.End && e.Kind != TapEvent.Abandoned) return;
            HearResult(game);
            // left without an answer: a load, the title, a soft reset. The other game waits for this player's turns
            Settle(ResultOf(Own()), true);
            BattleSides.Withdraw(); // thrown away while it loaded, it never came on screen; one that did stays there
        }

        private static PvpResult ResultOf(DuelVerdict verdict) =>
            verdict.CalledOff ? PvpResult.None : verdict.Forfeit == PvpTeam.A ? PvpResult.AForfeits : PvpResult.BForfeits;

        /// <summary>The battle is loaded. One whose six could not be put in place ends undecided at its first look, so it is called
        /// off before anybody says Go.</summary>
        private void DuelLoaded(IBattleSyncGame game)
        {
            if (!_duel.State.Decided && ((IBattleDuelGame)game).TryDuel(out var s) && s.Hidden == 0) Leave(game, Own(), true);
        }

        /// <summary>Every frame, also when the sharing is over: who has won, whether the battle of six still runs, and what was armed
        /// before it.</summary>
        private void WatchDuel(IBattleSyncGame game)
        {
            HearResult(game);
            if (Duel != null)
                Duel.Active = (Shared || Watching) && game is IBattleDuelGame duels && duels.TryDuel(out var s)
                    && (s.Stage == FfxGame.DuelStage.Loading || s.Stage == FfxGame.DuelStage.Fighting);
            if (_resume is not { } before || Shared || Watching) return;
            _resume = null;
            Rearm(game, before);
        }
    }
}
