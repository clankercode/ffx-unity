// FFXU (lane B485, jecht-sphere-ten): API 42's "list" row of ffxu.ui.settings. A mod's Settings › Mods card gets a
// read-only checklist: the row's label, a short summary at its right, and one line a row (a text, found or not). The
// rows come from the mod when its card is made and each time the page syncs the card (it opens, a mod's state changes
// on it), under its event budget and with the failures that stop its other handlers; with no game the mod gives no
// rows and the card shows the row's own line for that. Review B485: the page does not poll, and the mod is asked only
// once its own code ran since the last ask (Mod.Runs); the same lines give the same rows, so a card at rest builds
// nothing for them.
using System;
using FFXU.Runtime.UI;
using MoonSharp.Interpreter;

namespace FFXU.Modding
{
    /// <summary>Review B485: what a <c>list</c> row last gave, and at which run of its mod (<c>Mod.Runs</c>).</summary>
    internal sealed class ModListCache
    {
        /// <summary>The mod's runs when <see cref="Shown"/> was asked for; -1 when the mod must be asked again.
        /// </summary>
        internal long Runs = -1;
        internal ModsPage.ModSettingList Shown;
    }

    public partial class ModHost
    {
        /// <summary>Lane B485: the most lines one list row shows (a longer list is cut after them).</summary>
        public const int MaxModListRows = 16;

        private static readonly ModsPage.ModSettingRow[] NoRows = new ModsPage.ModSettingRow[0];
        private const string ListRow = "{ text = \"...\", found = true }";

        private ModSettingDef ListDef(Mod m, string key)
        {
            if (m == null) return null;
            for (int i = 0; i < m.SettingDefs.Count; i++) if (m.SettingDefs[i].Key == key) return m.SettingDefs[i];
            return null;
        }

        /// <summary>
        /// Lane B485 (mod API 42): a <c>list</c> row of Settings › Mods as its mod last said. <c>summary</c> and <c>rows</c>
        /// are read together. With no lines <see cref="ModsPage.ModSettingList.Rows"/> is empty and
        /// <see cref="ModsPage.ModSettingList.Note"/> says why: the row's own <c>empty</c> line when the mod gives none
        /// (a mod that is not running gives none), the reason when its answer is not a list of <c>{ text, found }</c>.
        /// <para>Review B485: the mod is asked when its own code ran since the last ask (<see cref="Mod.Runs"/>), never
        /// between: a read cannot change what the mod would answer. After an ask whose lines are the same as the ones
        /// shown it gives the rows the card already has (the same array and strings), so a card that is synced again at
        /// rest builds nothing for them.</para>
        /// </summary>
        public ModsPage.ModSettingList ReadModSettingList(string modId, string key)
        {
            var m = Find(modId);
            var def = ListDef(m, key);
            if (def == null || def.Kind != ModSettingKind.List) return new ModsPage.ModSettingList { Rows = NoRows, Note = "no such list" };
            if (!m.Running || def.Rows == null) return new ModsPage.ModSettingList { Rows = NoRows, Note = def.EmptyText ?? "" };
            var cache = def.ListCache ??= new ModListCache();
            if (cache.Runs == m.Runs) return cache.Shown;
            var answer = AskModSettingList(m, def, key);
            if (!m.Running)
            {
                cache.Runs = -1; // it stopped on the way: a read after it runs again asks
                return answer;
            }
            cache.Runs = m.Runs;
            if (cache.Shown.SameLinesAs(answer)) return cache.Shown; // the same lines: the rows the card already has
            cache.Shown = answer;
            return answer;
        }

        /// <summary>
        /// Review B485: the ask itself (the lane's read). Its calls do not count as the mod running: they only ask.
        /// </summary>
        private ModsPage.ModSettingList AskModSettingList(Mod m, ModSettingDef def, string key)
        {
            string why = $"settings list '{key}'";
            var answer = new ModsPage.ModSettingList { Rows = NoRows, Note = "" };
            PushState(m);
            DynValue rows = Ask(m, def.Rows, m.Args0, EventBudgetMs, why, counts: false);
            if (!m.Running) { answer.Note = Clip(m.Error ?? "the mod stopped", 160); return answer; }
            if (def.Summary != null)
            {
                DynValue summary = Ask(m, def.Summary, m.Args0, EventBudgetMs, $"settings summary '{key}'",
                    counts: false);
                if (m.Running && summary != null && summary.Type == DataType.String) answer.Summary = Clip(OneLine(summary.String), 32);
            }
            if (!m.Running) { answer.Note = Clip(m.Error ?? "the mod stopped", 160); return answer; }
            if (rows == null || rows.IsNil()) { answer.Rows = NoRows; answer.Note = def.EmptyText ?? ""; return answer; }
            if (rows.Type != DataType.Table)
            {
                Fail(m, $"{why}: rows must be a table of {ListRow}, or nil");
                answer.Note = Clip(m.Error ?? "the mod stopped", 160);
                return answer;
            }
            var t = rows.Table;
            int n = Math.Min(t.Length, MaxModListRows);
            answer.Rows = new ModsPage.ModSettingRow[n];
            if (t.Length > n) answer.Note = CutNote(t.Length - n, "row", "a list here keeps its first " + MaxModListRows); // lane B610
            for (int i = 1; i <= n; i++)
            {
                var r = t.Get(i);
                var found = r.Type == DataType.Table ? r.Table.Get("found") : DynValue.Nil;
                if (r.Type != DataType.Table || (found.Type != DataType.Boolean && !found.IsNil()))
                {
                    Fail(m, $"{why}: row {i} must be {ListRow}");
                    answer.Rows = NoRows;
                    answer.Note = Clip(m.Error ?? "the mod stopped", 160);
                    return answer;
                }
                answer.Rows[i - 1] = new ModsPage.ModSettingRow
                {
                    Text = Clip(OneLine(Text(r.Table, "text", "")), 48),
                    Found = found.Type == DataType.Boolean && found.Boolean,
                };
            }
            return answer;
        }
    }
}
