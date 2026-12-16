// FFXU (lane B485, jecht-sphere-ten): API 42's "list" row of ffxu.ui.settings. A mod's Settings › Mods card gets a
// read-only checklist: the row's label, a short summary at its right, and one line a row (a text, found or not). The
// rows come from the mod when the card shows, at most twice a second, under its event budget and with the failures that
// stop its other handlers; with no game the mod gives no rows and the card shows the row's own line for that.
using System;
using FFXU.Runtime.UI;
using MoonSharp.Interpreter;

namespace FFXU.Modding
{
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
        /// </summary>
        public ModsPage.ModSettingList ReadModSettingList(string modId, string key)
        {
            var m = Find(modId);
            var def = ListDef(m, key);
            if (def == null || def.Kind != ModSettingKind.List) return new ModsPage.ModSettingList { Rows = NoRows, Note = "no such list" };
            if (!m.Running || def.Rows == null) return new ModsPage.ModSettingList { Rows = NoRows, Note = def.EmptyText ?? "" };
            string why = $"settings list '{key}'";
            var answer = new ModsPage.ModSettingList { Rows = NoRows, Note = "" };
            PushState(m);
            DynValue rows = Ask(m, def.Rows, m.Args0, EventBudgetMs, why);
            if (!m.Running) { answer.Note = Clip(m.Error ?? "the mod stopped", 160); return answer; }
            if (def.Summary != null)
            {
                DynValue summary = Ask(m, def.Summary, m.Args0, EventBudgetMs, $"settings summary '{key}'");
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
