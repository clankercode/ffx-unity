// FFXU (API 23, blitz-scorers-cheat): on-demand blitzball competition top scorers reader
// (ffxu.blitz.competition_scorers) and cheat-gated goal editor (ffxu.cheats.set_blitz_goals).
using System;
using FFXU.Interop;
using FFXU.Runtime.UI.Blitz;
using MoonSharp.Interpreter;
using Newtonsoft.Json.Linq;

namespace FFXU.Modding
{
    /// <summary>
    /// API 23: on-demand competition top-scorers read (including stadium menu and field) and cheat-gated
    /// saved-goals edit (<c>ffxu.blitz.competition_scorers</c>, <c>ffxu.cheats.set_blitz_goals</c>).
    /// Kept apart from <see cref="IModServices"/> so existing test fakes compile unchanged. Main thread only.
    /// </summary>
    public interface IModBlitzScorersCheats
    {
        /// <summary>
        /// Reads the save's competition top scorers on demand (<c>0</c> auto, <c>1</c> league, <c>2</c> tournament).
        /// Returns null when no playable post-Luca game is loaded or the requested competition is inactive/empty.
        /// </summary>
        BlitzScorers ReadBlitzCompetitionScorers(byte competition);
        /// <summary>Queues setting <paramref name="player"/> (0..59)'s saved goals in <paramref name="competition"/> (1 league, 2 tournament) to <paramref name="goals"/> (0..9999).</summary>
        long SetBlitzGoals(uint competition, uint player, uint goals, out string error);
        /// <summary>The ticket's answer: 0 pending, 1 done (<paramref name="json"/> is native JSON), -1 unknown.</summary>
        int SetBlitzGoalsResult(long ticket, out string json);
    }

    public sealed partial class ModHost
    {
        /// <summary>Adds API 23 (<c>ffxu.blitz.competition_scorers</c>) to <c>ffxu.blitz</c> before lock.</summary>
        private void Api23Blitz(Mod m, Table blitz)
        {
            blitz.Set("competition_scorers", DynValue.NewCallback((c, a) => BlitzCompetitionScorersOf(m, a), "competition_scorers"));
        }

        /// <summary>Adds API 23 (<c>ffxu.cheats.set_blitz_goals</c>) to <c>ffxu.cheats</c> before lock.</summary>
        private void Api23Cheats(Mod m, Table cheats)
        {
            cheats.Set("set_blitz_goals", DynValue.NewCallback((c, a) => SetBlitzGoals(m, a), "set_blitz_goals"));
        }

        private DynValue BlitzCompetitionScorersOf(Mod m, CallbackArguments a)
        {
            m.Budget.Charge(64);
            byte comp = FfxGame.BlitzCompAuto;
            if (a.Count > 0 && !a[0].IsNil())
            {
                if (a[0].Type != DataType.String)
                    throw new ScriptRuntimeException("ffxu.blitz.competition_scorers: competition must be 'auto', 'league', or 'tournament'");
                string arg = a[0].String;
                if (string.Equals(arg, "auto", StringComparison.OrdinalIgnoreCase)) comp = FfxGame.BlitzCompAuto;
                else if (string.Equals(arg, "league", StringComparison.OrdinalIgnoreCase)) comp = FfxGame.BlitzCompLeague;
                else if (string.Equals(arg, "tournament", StringComparison.OrdinalIgnoreCase)) comp = FfxGame.BlitzCompTournament;
                else throw new ScriptRuntimeException($"ffxu.blitz.competition_scorers: unknown competition '{arg}' (expected 'auto', 'league', or 'tournament')");
            }
            if (_services is not IModBlitzScorersCheats svc) return DynValue.Nil;
            var s = svc.ReadBlitzCompetitionScorers(comp);
            if (s == null || !s.Active) return DynValue.Nil;

            var nameSvc = _services as IModBlitzScorers;
            var t = new Table(m.Script);
            t.Set("competition", s.Competition == BlitzScorers.CompLeague ? BlitzCompLeague : BlitzCompTournament);
            t.Set("round", DynValue.NewNumber(s.Round));
            t.Set("in_match", DynValue.NewBoolean(s.InMatch));
            t.Set("in_setup", DynValue.NewBoolean(s.InSetup));
            t.Set("half_time", DynValue.NewBoolean(s.HalfTime));
            t.Set("live_goals_included", DynValue.NewBoolean(s.LiveGoalsIncluded));
            t.Set("update", DynValue.NewNumber(s.Update));

            var rows = new Table(m.Script);
            int count = Math.Min((int)s.Count, BlitzScorers.MaxRows);
            for (int i = 0; i < count; i++)
            {
                var r = s.Rows[i];
                var row = new Table(m.Script);
                string playerName = nameSvc?.ResolveBlitzPlayerName(r.Player);
                if (string.IsNullOrEmpty(playerName)) playerName = "#" + r.Player;
                string teamName = nameSvc?.ResolveBlitzTeamName(r.Team) ?? "";
                int savedGoals = Math.Max(0, r.Goals - r.MatchGoals);
                row.Set("rank", DynValue.NewNumber(r.Rank));
                row.Set("player", DynValue.NewNumber(r.Player));
                row.Set("name", DynValue.NewString(playerName));
                row.Set("team_id", DynValue.NewNumber(r.Team == BlitzScorers.FreeAgentTeam ? -1 : r.Team));
                row.Set("team", DynValue.NewString(teamName));
                row.Set("goals", DynValue.NewNumber(r.Goals));
                row.Set("saved_goals", DynValue.NewNumber(savedGoals));
                row.Set("match_goals", DynValue.NewNumber(r.MatchGoals));
                row.Set("ours", DynValue.NewBoolean(r.Ours));
                rows.Set(i + 1, ReadOnly(m, row, "ffxu.blitz.competition_scorers().rows[" + (i + 1) + "]"));
            }
            t.Set("rows", ReadOnly(m, rows, "ffxu.blitz.competition_scorers().rows"));
            return ReadOnly(m, t, "ffxu.blitz.competition_scorers()");
        }

        private DynValue SetBlitzGoals(Mod m, CallbackArguments a)
        {
            if (a.Count < 3)
                throw new ScriptRuntimeException("ffxu.cheats.set_blitz_goals: expected (competition, player, goals[, done])");

            var compVal = a.AsType(0, "set_blitz_goals", DataType.String).String;
            uint comp;
            string compLabel;
            if (string.Equals(compVal, "league", StringComparison.OrdinalIgnoreCase))
            {
                comp = FfxGame.BlitzCompLeague;
                compLabel = "league";
            }
            else if (string.Equals(compVal, "tournament", StringComparison.OrdinalIgnoreCase))
            {
                comp = FfxGame.BlitzCompTournament;
                compLabel = "tournament";
            }
            else
            {
                throw new ScriptRuntimeException($"ffxu.cheats.set_blitz_goals: unknown competition '{compVal}' (expected 'league' or 'tournament')");
            }

            int player = ReadStrictInt(a[1], "ffxu.cheats.set_blitz_goals", "player", 0, (int)FfxGame.BlitzPlayerCount - 1);
            int goals = ReadStrictInt(a[2], "ffxu.cheats.set_blitz_goals", "goals", 0, (int)FfxGame.BlitzGoalMax);
            DynValue done = a.Count > 3 ? a[3] : DynValue.Nil;
            if (!done.IsNil() && done.Type != DataType.Function && done.Type != DataType.ClrFunction)
                throw new ScriptRuntimeException("ffxu.cheats.set_blitz_goals: the fourth argument must be a function");

            string pname = (_services as IModBlitzScorers)?.ResolveBlitzPlayerName(player);
            if (string.IsNullOrEmpty(pname)) pname = "#" + player;
            string what = $"set {pname} {compLabel} goals to {goals}";

            string refused = CheatGate(m);
            if (refused == null && _services is not IModBlitzScorersCheats)
                refused = "blitz cheats are not available in this FFXU";
            if (refused == null && _state.Battle)
                refused = "not in battle";
            if (refused == null)
            {
                int waiting = 0;
                foreach (var g in _grants) if (g.Mod == m) waiting++;
                if (waiting >= MaxPendingGrants) refused = $"{MaxPendingGrants} grants are already waiting for the game";
            }
            long ticket = 0;
            if (refused == null)
            {
                ticket = ((IModBlitzScorersCheats)_services).SetBlitzGoals(comp, (uint)player, (uint)goals, out string error);
                if (ticket <= 0) refused = string.IsNullOrEmpty(error) ? "the game refused" : error;
            }
            if (refused != null)
            {
                RefuseCheat(m, what, refused);
                return Answer(refused);
            }
            _grants.Add(new PendingGrant { Mod = m, Ticket = ticket, Done = done.IsNil() ? null : done, IsBlitzGoals = true });
            return DynValue.True;
        }

        private static int ReadStrictInt(DynValue v, string fn, string name, int min, int max)
        {
            if (v.Type != DataType.Number || double.IsNaN(v.Number) || double.IsInfinity(v.Number))
                throw new ScriptRuntimeException($"{fn}: {name} must be an integer ({min}..{max})");
            double d = v.Number;
            if (Math.Floor(d) != d || d < min || d > max)
                throw new ScriptRuntimeException($"{fn}: {name} must be an integer from {min} to {max}");
            return (int)d;
        }

        private void AnsweredBlitzGoals(PendingGrant g, string json)
        {
            var m = g.Mod;
            JObject result = null;
            try { if (json != null) result = JObject.Parse(json); }
            catch (Newtonsoft.Json.JsonException) { result = null; }
            bool ok = result != null && (bool?)result["ok"] == true;
            string error = result == null ? DroppedRequest : (string)result["error"] ?? "";
            string comp = (string)result?["competition"] ?? "";
            int player = (int?)result?["player"] ?? -1;
            int before = (int?)result?["goals_before"] ?? 0;
            int after = (int?)result?["goals_after"] ?? 0;

            string pname = player >= 0 ? (_services as IModBlitzScorers)?.ResolveBlitzPlayerName(player) : null;
            if (string.IsNullOrEmpty(pname)) pname = player >= 0 ? "#" + player : "?";
            string toastSummary = ok ? $"{pname}: {before} → {after} goals" : "refused: " + error;
            string logSummary = ok
                ? $"({comp}) {pname} (#{player}) {before} -> {after}"
                : "refused: " + error;

            _services.Log(m.Id, "cheat set blitz goals: " + logSummary, !ok);
            AnswerToast(m, ok, toastSummary, error);

            if (g.Done == null || !m.Running) return;
            var t = new Table(m.Script);
            t.Set("ok", DynValue.NewBoolean(ok));
            if (!ok) t.Set("error", DynValue.NewString(error));
            if (comp.Length > 0) t.Set("competition", DynValue.NewString(comp));
            if (player >= 0)
            {
                t.Set("player", DynValue.NewNumber(player));
                t.Set("name", DynValue.NewString(pname));
            }
            t.Set("goals_before", DynValue.NewNumber(before));
            t.Set("goals_after", DynValue.NewNumber(after));
            m.Args1[0] = DynValue.NewTable(t);
            PushState(m);
            Invoke(m, g.Done, m.Args1, EventBudgetMs, "set_blitz_goals callback");
        }
    }
}
