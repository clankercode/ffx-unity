// FFXU (lane mp-duel-engine): duels for a mod: calls of ffxu.battle_sync, beside those of API 61 (ModHost.Api61.cs), for the mod
// that holds the shared battle. The mod has the way from a challenge to the Start (the multiplayer mod's lib/duels.lua) and the
// messages; what is dangerous stays here: the player's save, the Start's save block and its random numbers.
//
//   duel_supported()                    true, or false and why
//   duel_party()                        { pool = { [character] = true }, front = { three characters, 0xFF for nobody } }
//   duel_extract_team(picks, bracket)   this player's team as Records carry it (bytes)
//   duel_playable(team)                 whether a battle can be fought with a team's bytes
//   duel_prepare_start(plan)            the challenger's Start (bytes): { battle, rules, challenger, accepter, block, team_a }
//   start_duel(body, agreed)            plays that Start, on both duelists' games: { challenger, accepter, block, team_a }
//   duel_dropped(from, reason)          a Dropped of its battle came, in the relay's order; duel_left(player): a member left
//   duel_forfeit()                      this player gives up
//   duel_state()                        the sides and how it stands, or nil
//
// After start_duel it is any shared battle: loaded, go, menu, local, turn, ended. A `duel` event says who won.
using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using FFXU.Interop;
using FFXU.Modding.Net;
using MoonSharp.Interpreter;

namespace FFXU.Modding
{
    public sealed partial class ModHost
    {
        /// <summary>The API from which a mod has the calls. No number of their own yet: the lane that wires the multiplayer mod to them
        /// (2D-Flow) gives them one with <see cref="ModManifest.CurrentApi"/>.</summary>
        internal const int DuelApi = 71;
        private const string DuelNotOwnSave = "the live save is another player's";

        /// <summary>Adds the duel's calls to the <c>ffxu.battle_sync</c> table before it is sealed.</summary>
        private void DuelBattle(Mod m, Table bs)
        {
            void Call(string name, int cost, Func<CallbackArguments, DynValue> run) =>
                bs.Set(name, DynValue.NewCallback((c, a) => { m.Budget.Charge(cost); return run(a); }, name));
            // for the owner alone, with the game there; what answers with a value (gives) says no with nil, why
            void Own(string name, int cost, bool gives, Func<CallbackArguments, IBattleSyncGame, DynValue> run) => Call(name, cost, a =>
            {
                var game = BattleGame;
                string refused = BattleOwnerRefusal(m) ?? (game is { Running: true } ? null : SharedBattle.NoGame);
                if (refused != null) return gives ? NilWith(refused) : Answer(refused);
                m.Budget.BeginHost(); // the saves and the teams are the host's work
                try { return run(a, game); }
                finally { m.Budget.EndHost(); }
            });
            Call("duel_supported", 8, a => Answer(BattleRefusal(m) ?? DuelMissing()));
            Call("duel_state", 16, a => DuelStateTable(m));
            Own("duel_party", 64, true, (a, game) => DuelParty(m, game));
            Own("duel_extract_team", 128, true, (a, game) =>
            {
                byte[] picks = DuelPicks(a.AsType(0, "duel_extract_team", DataType.Table).Table);
                uint bracket = BattleWhole(a, 1, "duel_extract_team", 255);
                var team = DuelFacts(game, out string why)?.Team(picks, (byte)bracket, out why);
                return DuelBytes(team?.Write(out why), why);
            });
            Call("duel_playable", 32, a =>
            {
                var team = OpponentTeam.Read(DuelBytes(a.AsType(0, "duel_playable", DataType.String).String), out string why);
                return Answer(team == null ? why : team.Playable());
            });
            Own("duel_prepare_start", 256, true, (a, game) =>
            {
                byte[] body = DuelPrepare(m, a.AsType(0, "duel_prepare_start", DataType.Table).Table, game, out string why);
                return DuelBytes(body, why);
            });
            Own("start_duel", 256, false, (a, game) =>
                Answer(DuelBegin(m, a.AsType(0, "start_duel", DataType.String).String, a.AsType(1, "start_duel", DataType.Table).Table, game)));
            Own("duel_forfeit", 8, false, (a, game) => Answer(_battle.Forfeit(game)));
            Own("duel_dropped", 8, false, (a, game) =>
                DynValue.NewBoolean(_battle.Dropped(game, BattleWhole(a, 0, "duel_dropped", uint.MaxValue), BattleWhole(a, 1, "duel_dropped", uint.MaxValue))));
            Own("duel_left", 8, false, (a, game) => DynValue.NewBoolean(_battle.Left(game, BattleWhole(a, 0, "duel_left", uint.MaxValue))));
        }

        /// <summary>Why this game plays no duels, or null.</summary>
        private string DuelMissing() =>
            BattleGame is not { Running: true } game ? SharedBattle.NoGame : game is IBattleDuelGame duels && duels.TryDuel(out _) ? null : SharedBattle.NoDuels;

        /// <summary>The player's own save and tables, or null with why: never from a save that is borrowed.</summary>
        private static PvpFacts DuelFacts(IBattleSyncGame game, out string why)
        {
            why = game.Borrowed ? DuelNotOwnSave : null;
            if (why != null) return null;
            var facts = (game as IBattleDuelGame)?.DuelFacts();
            if (facts == null) why = SharedBattle.NoDuels;
            return facts;
        }

        private static DynValue DuelParty(Mod m, IBattleSyncGame game)
        {
            if (DuelFacts(game, out string why) is not { } facts) return NilWith(why);
            int who = PvpSave.Pool(facts.Save);
            Table pool = new Table(m.Script), front = new Table(m.Script), party = new Table(m.Script);
            for (int c = 0; c <= PvpTeams.LastCharacter; c++) if ((who >> c & 1) != 0) pool.Set(DynValue.NewNumber(c), DynValue.True);
            for (int i = 0; i < PvpSave.FrontCount; i++) front.Set(i + 1, DynValue.NewNumber(facts.Save[PvpSave.Front + i]));
            party.Set("pool", DynValue.NewTable(pool));
            party.Set("front", DynValue.NewTable(front));
            return DynValue.NewTable(party);
        }

        private static byte[] DuelPicks(Table t)
        {
            var picks = new List<byte>();
            for (int i = 1; i <= t.Length && i <= PvpTeams.MaxPerTeam + 1; i++)
                picks.Add(t.Get(i) is { Type: DataType.Number } v && v.Number >= 0 && v.Number <= PvpTeams.LastCharacter && Math.Floor(v.Number) == v.Number ? (byte)v.Number
                    : throw new ScriptRuntimeException("ffxu.battle_sync.duel_extract_team: picks must be a list of characters 0..6"));
            return picks.ToArray();
        }

        /// <summary>A team's or a block's bytes, or null for what is longer than any.</summary>
        private static byte[] DuelBytes(string text) => text.Length <= OpponentBlock.MaxBytes ? NetBytes.From(text) : null;
        private static DynValue DuelBytes(byte[] body, string why) => body != null ? DynValue.NewString(NetBytes.Text(body)) : NilWith(why);

        /// <summary>
        /// What both players agreed to: <c>challenger</c> and <c>accepter</c> (the players' ids), <c>block</c> (the opponent block's
        /// bytes, as this game made it from the draft and the records) and <c>team_a</c> (the challenger's team as Records had it).
        /// <paramref name="battle"/> and <paramref name="rules"/> only for a Start that is made here.
        /// </summary>
        private static DuelAgreement DuelAgreed(Table t, string call, bool makes, out uint battle, out uint rules, out string why)
        {
            uint challenger = 0, accepter = 0, number = 0, bits = 0;
            byte[] block = null, team = null;
            uint Whole(DynValue v, uint most, string what) =>
                v.Type == DataType.Number && v.Number >= 0 && v.Number <= most && Math.Floor(v.Number) == v.Number ? (uint)v.Number
                    : throw new ScriptRuntimeException($"ffxu.battle_sync.{call}: {what} must be a whole number 0..{most}");
            byte[] Raw(DynValue v, string what) =>
                v.Type == DataType.String ? DuelBytes(v.String) : throw new ScriptRuntimeException($"ffxu.battle_sync.{call}: {what} must be a string of bytes");
            foreach (var pair in t.Pairs)
                switch (pair.Key.Type == DataType.String ? pair.Key.String : "?")
                {
                    case "challenger": challenger = Whole(pair.Value, uint.MaxValue, "challenger"); break;
                    case "accepter": accepter = Whole(pair.Value, uint.MaxValue, "accepter"); break;
                    case "block": block = Raw(pair.Value, "block"); break;
                    case "team_a": team = Raw(pair.Value, "team_a"); break;
                    case "battle" when makes: number = Whole(pair.Value, uint.MaxValue, "battle"); break;
                    case "rules" when makes: bits = Whole(pair.Value, 255, "rules"); break;
                    default: throw new ScriptRuntimeException($"ffxu.battle_sync.{call}: takes {(makes ? "battle, rules, " : "")}challenger, accepter, block and team_a");
                }
            (battle, rules) = (number, bits);
            var agreed = OpponentBlock.Read(block, out why);
            if (agreed == null) return null;
            var teamA = OpponentTeam.Read(team, out why);
            if (teamA == null) return null;
            return new DuelAgreement { DuelId = agreed.DuelId, Challenger = challenger, Accepter = accepter, Bracket = agreed.Bracket, PicksA = agreed.TeamA,
                PicksB = agreed.TeamB.Characters, RecordsA = teamA, RecordsB = agreed.TeamB };
        }

        private static readonly Action<byte[]> DuelRandom = bytes => RandomNumberGenerator.Fill(bytes);

        private byte[] DuelPrepare(Mod m, Table plan, IBattleSyncGame game, out string why)
        {
            var agreed = DuelAgreed(plan, "duel_prepare_start", true, out uint battle, out uint rules, out why);
            if (agreed == null) return null;
            string busy = PlayerBusy();
            why = !InSession(m) ? BattleNoLink : agreed.Challenger != m.NetLink.Info.PlayerId ? "only the challenger makes a duel's start" : BattleConflict()
                ?? (PvpStart.MayStart(due: true, noBattle: !_battle.Shared, saveFree: !game.Borrowed, ownSave: !game.Borrowed, freeField: busy == null)
                    ? null : busy ?? "a shared battle is not over yet");
            if (why != null || DuelFacts(game, out why) is not { } facts) return null;
            var start = PvpStart.Make(agreed, facts.Save, battle, (byte)rules, DuelRandom, out why);
            return start == null ? null : StartCodec.Write(start, out why);
        }

        private string DuelBegin(Mod m, string body, Table agreement, IBattleSyncGame game)
        {
            var agreed = DuelAgreed(agreement, "start_duel", false, out _, out _, out string why);
            if (agreed == null) return why;
            if (!InSession(m)) return BattleNoLink;
            byte[] raw = body.Length <= StartCodec.MaxBody ? NetBytes.From(body) : null;
            var start = StartCodec.Read(raw, out why);
            if (start == null) return why;
            why = BattleConflict() ?? _battle.PlayDuel(game, start, agreed, m.NetLink.Info.PlayerId, _clock());
            if (why == null) _battleSession = m.NetLink.Info.Session;
            SyncAutoBattleAside(); // the other team is party members, whom an auto-battle takes for friends
            return why;
        }

        /// <summary>What a duel's Start says beside the others: <c>opponent</c>, its opponent block's bytes, for the mod to hold against
        /// the one it agreed to.</summary>
        private static void DuelStart(Mod m, Table t, BattleStart s)
        {
            if (s.Opponent?.Write(out _) is not { } block) return;
            m.Budget.Charge(block.Length >> 4);
            t.Set("opponent", DynValue.NewString(NetBytes.Text(block)));
        }

        private static readonly string[] DuelResults = { null, "a_wins", "b_wins", "draw", "a_forfeits", "b_forfeits" };
        private static readonly string[] DuelTeamNames = { "a", "b" };
        private static DynValue DuelTeam(int team) => team >= 0 ? DynValue.NewString(DuelTeamNames[team]) : DynValue.Nil;

        /// <summary><c>result</c> and <c>winner</c>, nil while there is none.</summary>
        private static void DuelEnd(Table t, BattleDuelState s)
        {
            string result = s.CalledOff ? "called_off" : s.Result < DuelResults.Length ? DuelResults[s.Result] : null;
            if (result != null) t.Set("result", DynValue.NewString(result));
            t.Set("winner", DuelTeam(s.Winner));
        }

        private DynValue DuelStateTable(Mod m)
        {
            if (_battle.Duel is not { } s) return DynValue.Nil;
            DynValue Members(byte mask)
            {
                var list = new Table(m.Script);
                int n = 0;
                for (int c = 0; c <= PvpTeams.LastCharacter; c++) if ((mask >> c & 1) != 0) list.Set(++n, DynValue.NewNumber(c));
                return DynValue.NewTable(list);
            }
            var t = new Table(m.Script);
            t.Set("id", DynValue.NewNumber(s.Id));
            t.Set("active", DynValue.NewBoolean(s.Active));
            t.Set("team", DuelTeam(s.LocalTeam));
            t.Set("a", Members(s.TeamA_Mask));
            t.Set("b", Members(s.TeamB_Mask));
            DuelEnd(t, s);
            return DynValue.NewTable(t);
        }
    }
}
