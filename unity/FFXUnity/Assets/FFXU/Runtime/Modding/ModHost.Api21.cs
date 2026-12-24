// FFXU (lane B384, blitz-top-scorers): mod API version 21 — read-only blitzball league/tournament top scorers
// (ffxu.blitz.scorers, ffxu.blitz.scorers_version), BlitzCards intermission card section hook
// (ffxu.blitz.set_card_section, ffxu.blitz.clear_card_section), plus blitz window styling and row highlight.
using System;
using System.Collections.Generic;
using FFXU.Runtime.UI.Blitz;
using MoonSharp.Interpreter;

namespace FFXU.Modding
{
    /// <summary>
    /// API 21: blitzball competition scorers and half-time card section service. Kept apart from
    /// <see cref="IModServices"/> so older test fakes keep compiling unchanged. Main thread only.
    /// </summary>
    public interface IModBlitzScorers
    {
        BlitzScorers ReadBlitzScorers();
        string ResolveBlitzPlayerName(int playerId);
        string ResolveBlitzTeamName(int teamId);
        void SetBlitzCardSection(string modId, string sectionId, string title, string emptyText, bool standalone,
            IReadOnlyList<BlitzCardRow> rows);
        bool ClearBlitzCardSection(string modId, string sectionId);
    }

    public sealed partial class ModHost
    {
        public const int BlitzCardSectionIdMaxLength = 48;
        public const int BlitzCardSectionTitleMaxLength = 64;
        public const int BlitzCardSectionMaxRows = 12;
        public const int MaxBlitzCardSections = 4;

        private static readonly DynValue BlitzCompLeague = DynValue.NewString("league");
        private static readonly DynValue BlitzCompTournament = DynValue.NewString("tournament");
        private static readonly DynValue BlitzScorersZero = DynValue.NewNumber(0);

        public sealed partial class Mod
        {
            internal bool BlitzScorersCached;
            internal int BlitzScorersVersion;
            internal ulong BlitzScorersSignature;
            internal DynValue BlitzScorersValue;
            internal int BlitzScorersVersionNum;
            internal DynValue BlitzScorersVersionDyn;
            internal HashSet<string> BlitzCardSectionIds;
        }

        private readonly List<BlitzCardRow> _blitzCardRowScratch = new List<BlitzCardRow>(BlitzCardSectionMaxRows);

        /// <summary>Adds API 21 (<c>ffxu.blitz.scorers</c>, card-section hooks) to <c>ffxu.blitz</c> before lock.</summary>
        private void Api21Blitz(Mod m, Table blitz)
        {
            blitz.Set("scorers", DynValue.NewCallback((c, a) => BlitzScorersOf(m), "scorers"));
            blitz.Set("scorers_version", DynValue.NewCallback((c, a) => BlitzScorersVersionOf(m), "scorers_version"));
            blitz.Set("set_card_section", DynValue.NewCallback((c, a) => BlitzSetCardSectionCall(m, a), "set_card_section"));
            blitz.Set("clear_card_section", DynValue.NewCallback((c, a) => BlitzClearCardSectionCall(m, a), "clear_card_section"));
        }

        private void StopApi21(Mod m)
        {
            if (m.BlitzCardSectionIds != null && m.BlitzCardSectionIds.Count > 0 && _services is IModBlitzScorers svc)
                svc.ClearBlitzCardSection(m.Id, null);
            m.BlitzCardSectionIds?.Clear();
            m.BlitzScorersCached = false;
            m.BlitzScorersValue = null;
            m.BlitzScorersVersion = 0;
            m.BlitzScorersSignature = 0;
            m.BlitzScorersVersionNum = 0;
            m.BlitzScorersVersionDyn = null;
        }

        /// <summary>
        /// Cheap integer revision of the active competition scorers (0 outside league/tournament). Lets Lua mods skip
        /// table reads and UI rebuilds on steady-state frames with zero heap allocation.
        /// </summary>
        private DynValue BlitzScorersVersionOf(Mod m)
        {
            m.Budget.Charge(4);
            if (_services is not IModBlitzScorers svc) return BlitzScorersZero;
            var s = svc.ReadBlitzScorers();
            if (s == null || !s.Active) return BlitzScorersZero;
            int v = s.Version;
            if (v == 0) return BlitzScorersZero;
            if (m.BlitzScorersVersionDyn == null || m.BlitzScorersVersionNum != v)
            {
                m.BlitzScorersVersionNum = v;
                m.BlitzScorersVersionDyn = DynValue.NewNumber(v);
            }
            return m.BlitzScorersVersionDyn;
        }

        /// <summary>
        /// nil outside an active league or tournament, else a cached read-only table built only when the competition
        /// scorers snapshot changes (zero allocation on steady-state frames).
        /// </summary>
        private DynValue BlitzScorersOf(Mod m)
        {
            m.Budget.Charge(64);
            if (_services is not IModBlitzScorers svc) return DynValue.Nil;
            var s = svc.ReadBlitzScorers();
            if (s == null || !s.Active)
            {
                m.BlitzScorersCached = false;
                m.BlitzScorersValue = null;
                return DynValue.Nil;
            }
            if (m.BlitzScorersCached && m.BlitzScorersVersion == s.Version && m.BlitzScorersSignature == s.ContentSignature
                && m.BlitzScorersValue != null)
            {
                return m.BlitzScorersValue;
            }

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
            bool allNamesResolved = true;
            for (int i = 0; i < count; i++)
            {
                var r = s.Rows[i];
                var row = new Table(m.Script);
                string playerName = svc.ResolveBlitzPlayerName(r.Player);
                if (string.IsNullOrEmpty(playerName) || playerName[0] == '#')
                {
                    allNamesResolved = false;
                    if (string.IsNullOrEmpty(playerName)) playerName = "#" + r.Player;
                }
                string teamName = svc.ResolveBlitzTeamName(r.Team) ?? "";
                if (teamName.Length == 0) allNamesResolved = false;
                row.Set("rank", DynValue.NewNumber(r.Rank));
                row.Set("player", DynValue.NewNumber(r.Player));
                row.Set("name", DynValue.NewString(playerName));
                row.Set("team_id", DynValue.NewNumber(r.Team == BlitzScorers.FreeAgentTeam ? -1 : r.Team));
                row.Set("team", DynValue.NewString(teamName));
                row.Set("goals", DynValue.NewNumber(r.Goals));
                row.Set("match_goals", DynValue.NewNumber(r.MatchGoals));
                row.Set("ours", DynValue.NewBoolean(r.Ours));
                rows.Set(i + 1, ReadOnly(m, row, "ffxu.blitz.scorers().rows[" + (i + 1) + "]"));
            }
            t.Set("rows", ReadOnly(m, rows, "ffxu.blitz.scorers().rows"));

            var ro = ReadOnly(m, t, "ffxu.blitz.scorers()");
            m.BlitzScorersCached = allNamesResolved;
            m.BlitzScorersVersion = s.Version;
            m.BlitzScorersSignature = s.ContentSignature;
            m.BlitzScorersValue = allNamesResolved ? ro : null;
            return ro;
        }

        private DynValue BlitzSetCardSectionCall(Mod m, CallbackArguments a)
        {
            UiCall(m, "blitz.set_card_section");
            if (a.Count < 2)
                throw new ScriptRuntimeException("ffxu.blitz.set_card_section: expected (id, spec)");
            string id = ValidateBlitzSectionId(a.AsType(0, "set_card_section", DataType.String).String, "ffxu.blitz.set_card_section");
            var spec = a.AsType(1, "set_card_section", DataType.Table).Table;

            string title = Clip(Text(spec, "title", ""), BlitzCardSectionTitleMaxLength);
            string empty = Clip(Text(spec, "empty", ""), ItemTextLength);
            bool standalone = spec.Get("standalone").CastToBool();

            _blitzCardRowScratch.Clear();
            var rowsVal = spec.Get("rows");
            if (!rowsVal.IsNil())
            {
                if (rowsVal.Type != DataType.Table)
                    throw new ScriptRuntimeException("ffxu.blitz.set_card_section: 'rows' must be a table");
                int n = Math.Min(rowsVal.Table.Length, BlitzCardSectionMaxRows);
                for (int i = 0; i < n; i++)
                {
                    var rv = rowsVal.Table.Get(i + 1);
                    if (rv.Type != DataType.Table)
                        throw new ScriptRuntimeException($"ffxu.blitz.set_card_section: row {i + 1} must be a table");
                    var rt = rv.Table;
                    string label = Clip(Text(rt, "label", rt.Get(1).Type == DataType.String ? rt.Get(1).String : ""), ItemTextLength);
                    string val = Clip(Text(rt, "value", rt.Get(2).IsNil() ? "" : rt.Get(2).ToPrintString()), ItemTextLength);
                    bool hi = rt.Get("highlight").CastToBool();
                    _blitzCardRowScratch.Add(new BlitzCardRow(label, val, hi));
                }
                if (rowsVal.Table.Length > n) // lane B610: a cap says what it left out
                    _blitzCardRowScratch.Add(new BlitzCardRow(
                        CutNote(rowsVal.Table.Length - n, "row", "a section keeps its first " + BlitzCardSectionMaxRows), "", false));
            }

            m.BlitzCardSectionIds ??= new HashSet<string>(StringComparer.Ordinal);
            if (!m.BlitzCardSectionIds.Contains(id) && m.BlitzCardSectionIds.Count >= MaxBlitzCardSections)
                throw new ScriptRuntimeException($"ffxu.blitz.set_card_section: at most {MaxBlitzCardSections} sections per mod");

            if (_services is IModBlitzScorers svc)
            {
                svc.SetBlitzCardSection(m.Id, id, title, empty, standalone, _blitzCardRowScratch);
                m.BlitzCardSectionIds.Add(id);
            }
            return DynValue.True;
        }

        private DynValue BlitzClearCardSectionCall(Mod m, CallbackArguments a)
        {
            UiCall(m, "blitz.clear_card_section");
            string id = null;
            if (a.Count > 0 && !a[0].IsNil())
                id = ValidateBlitzSectionId(a.AsType(0, "clear_card_section", DataType.String).String, "ffxu.blitz.clear_card_section");
            if (id == null) m.BlitzCardSectionIds?.Clear();
            else m.BlitzCardSectionIds?.Remove(id);
            if (_services is IModBlitzScorers svc)
                return DynValue.NewBoolean(svc.ClearBlitzCardSection(m.Id, id));
            return DynValue.False;
        }

        private static string ValidateBlitzSectionId(string id, string fn)
        {
            if (string.IsNullOrEmpty(id) || id.Length > BlitzCardSectionIdMaxLength)
                throw new ScriptRuntimeException($"{fn}: id must be 1 to {BlitzCardSectionIdMaxLength} letters, digits, '_' or '-'");
            for (int i = 0; i < id.Length; i++)
            {
                char c = id[i];
                bool ok = (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '_' || c == '-';
                if (!ok)
                    throw new ScriptRuntimeException($"{fn}: id '{id}' must contain only letters, digits, '_' or '-'");
            }
            return id;
        }
    }
}
