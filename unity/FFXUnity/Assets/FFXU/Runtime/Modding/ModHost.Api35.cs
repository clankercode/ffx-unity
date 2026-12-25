// FFXU (lane B422, grant-party-window): mod API 35: windows over FFXU's Esc menu (show = "pc_menu"), a window's [×]
// (closable, on_close) and its place remembered across closes (remember), the table item, the party's progress
// (ffxu.party.progress and the party_changed event) and checkbox rows (ffxu.menu.toggle). 34 is lane B445's (room-flags).
using System;
using System.Collections.Generic;
using System.Globalization;
using MoonSharp.Interpreter;

namespace FFXU.Modding
{
    /// <summary>
    /// One party member's progress as the game keeps it (mod API 35, lane B422): the host reads the game's own party data
    /// for <c>ffxu.party.progress()</c>; a mod never keeps any of it.
    /// </summary>
    public struct ModPartyProgress
    {
        /// <summary>FFX's party: seven members, indices 0..6.</summary>
        public const int Members = 7;
        public int Index;
        public string Name;
        /// <summary>In the party now (the save's own flag).</summary>
        public bool Joined;
        /// <summary>Sphere levels to spend now.</summary>
        public int Slv;
        /// <summary>Sphere levels spent on the grid (ever gained: Slv + SlvSpent).</summary>
        public int SlvSpent;
        /// <summary>The AP toward the next sphere level, and the AP that level needs (0 at the last one).</summary>
        public int Ap, ApNext;
    }

    /// <summary>
    /// What FFXU's runtime reads of the party for mods (mod API 35): the game's own party data, read when asked, never kept.
    /// </summary>
    public interface IModPartyProgress
    {
        /// <summary>
        /// Fills <paramref name="into"/> (at most <see cref="ModPartyProgress.Members"/> entries, index 0..6) with the loaded
        /// game's party; false when there is nothing to read.
        /// </summary>
        bool ReadPartyProgress(ModPartyProgress[] into);
    }

    public sealed partial class ModHost
    {
        public sealed partial class Mod
        {
            /// <summary>API 35 (lane B422): <c>ffxu.party.progress()</c>'s table (read-only to the mod) and its rows, refilled when the party changed.</summary>
            internal Table PartyTable;
            internal Table[] PartyRows;
            internal DynValue PartyValue;
        }
    }

    public sealed partial class ModHost
    {
        /// <summary>Lane B422: a table item's most columns, and its most rows.</summary>
        public const int MaxTableColumns = 8, MaxTableRows = 64;

        private readonly ModPartyProgress[] _party = new ModPartyProgress[ModPartyProgress.Members];
        /// <summary>Lane B422: what a window that remembers keeps while its mod runs, by mod and window id (API 50 added
        /// the size, lane B538 the fold). Each of the three is there only once the player gave it: a size alone once
        /// brought a place back at 0, 0, when one tuple held all three.</summary>
        private readonly Dictionary<(string Mod, string Id), Remembered> _remembered =
            new Dictionary<(string Mod, string Id), Remembered>();
        private readonly List<(string Mod, string Id)> _forgotten = new List<(string Mod, string Id)>();
        private bool _partyLoaded;
        private ulong _partyStamp;

        private void Api35(Mod m, Table ffxu)
        {
            var party = new Table(m.Script);
            party.Set("progress", DynValue.NewCallback((c, a) => PartyProgress(m), "progress"));
            ffxu.Set("party", ReadOnly(m, party, "ffxu.party"));
        }

        /// <summary><c>ffxu.party.progress()</c>: the party's progress from the game's own data (read-only rows, newest read), or nil and why.</summary>
        private DynValue PartyProgress(Mod m)
        {
            var reader = _services as IModPartyProgress;
            if (reader == null || !reader.ReadPartyProgress(_party))
                return DynValue.NewTuple(DynValue.Nil, DynValue.NewString("no game is loaded"));
            if (m.PartyTable == null)
            {
                var script = m.Script;
                m.PartyTable = new Table(script);
                m.PartyRows = new Table[ModPartyProgress.Members];
                for (int i = 0; i < m.PartyRows.Length; i++)
                {
                    m.PartyRows[i] = new Table(script);
                    m.PartyTable.Set(i + 1, ReadOnly(m, m.PartyRows[i], "ffxu.party.progress()[" + (i + 1) + "]"));
                }
                m.PartyValue = ReadOnly(m, m.PartyTable, "ffxu.party.progress()");
            }
            m.Budget.Charge(64);
            for (int i = 0; i < ModPartyProgress.Members; i++)
            {
                var p = _party[i];
                var row = m.PartyRows[i];
                row.Set("index", DynValue.NewNumber(p.Index));
                row.Set("name", DynValue.NewString(p.Name ?? ""));
                row.Set("joined", p.Joined ? DynValue.True : DynValue.False);
                row.Set("slv", DynValue.NewNumber(p.Slv));
                row.Set("slv_spent", DynValue.NewNumber(p.SlvSpent));
                row.Set("slv_total", DynValue.NewNumber(p.Slv + p.SlvSpent));
                row.Set("ap", DynValue.NewNumber(p.Ap));
                row.Set("ap_next", DynValue.NewNumber(p.ApNext));
            }
            return m.PartyValue;
        }

        /// <summary>
        /// Lane B422, each frame: reads the party's progress once (only while some mod handles <c>party_changed</c>) and
        /// fires the event when it changed, or when a game was loaded. Nothing runs otherwise.
        /// </summary>
        public void PollParty()
        {
            if (!Handles(ModEvent.PartyChanged)) { _partyLoaded = false; return; }
            var reader = _services as IModPartyProgress;
            bool loaded = reader != null && reader.ReadPartyProgress(_party);
            ulong stamp = loaded ? PartyStamp(_party) : 0;
            if (loaded == _partyLoaded && stamp == _partyStamp) return;
            _partyLoaded = loaded;
            _partyStamp = stamp;
            if (loaded) Fire(ModEvent.PartyChanged);
        }

        private static ulong PartyStamp(ModPartyProgress[] p)
        {
            ulong h = 1469598103934665603UL;
            for (int i = 0; i < p.Length; i++)
            {
                h = Mix(h, (uint)p[i].Index);
                h = Mix(h, p[i].Joined ? 1u : 0u);
                h = Mix(h, (uint)p[i].Slv);
                h = Mix(h, (uint)p[i].SlvSpent);
                h = Mix(h, (uint)p[i].Ap);
                h = Mix(h, (uint)p[i].ApNext);
                h = Mix(h, (uint)(p[i].Name?.GetHashCode() ?? 0));
            }
            return h;
        }

        private static ulong Mix(ulong h, uint v) => (h ^ v) * 1099511628211UL;

        // ---- checkbox rows (ffxu.menu.toggle) ----------------------------------------------------------------------

        private void Api35Menu(Mod m, Table menu) => menu.Set("toggle", DynValue.NewCallback((c, a) => MenuToggle(m, a), "toggle"));

        /// <summary>
        /// <c>ffxu.menu.toggle(id, label, fn[, description or opts])</c>: a checkbox row on the mod's page. Confirm runs
        /// <paramref name="fn"/>; its answer (true or false) is the row's new state, without one the state flips. In opts,
        /// <c>checked</c> sets the state as it is registered (the mod's own), beside <c>description</c> and <c>section</c>.
        /// </summary>
        private DynValue MenuToggle(Mod m, CallbackArguments a)
        {
            string id = a.AsType(0, "toggle", DataType.String).String;
            string label = a.AsType(1, "toggle", DataType.String).String;
            var fn = a[2];
            if (fn.Type != DataType.Function && fn.Type != DataType.ClrFunction)
                throw new ScriptRuntimeException("ffxu.menu.toggle: the handler must be a function");
            string description = "", sectionId = "";
            bool hasChecked = false, isChecked = false;
            if (a.Count > 3 && !a[3].IsNil())
            {
                if (a[3].Type == DataType.Table)
                {
                    ReadMenuEntryOpts(a[3].Table, "ffxu.menu.toggle", out description, out sectionId);
                    var cv = a[3].Table.Get("checked");
                    if (!cv.IsNil())
                    {
                        if (cv.Type != DataType.Boolean) throw new ScriptRuntimeException("ffxu.menu.toggle: checked must be true or false");
                        hasChecked = true;
                        isChecked = cv.Boolean;
                    }
                }
                else description = a.AsType(3, "toggle", DataType.String).String;
            }
            if (id.Length == 0 || id.Length > ActionIdLength) throw new ScriptRuntimeException($"ffxu.menu.toggle: the id must be 1 to {ActionIdLength} characters");
            if (label.Trim().Length == 0) throw new ScriptRuntimeException("ffxu.menu.toggle: the label is empty");
            label = Clip(OneLine(label), ActionLabelLength);
            description = Clip(OneLine(description), ActionDescriptionLength);
            foreach (var old in m.MenuActions)
                if (old.Id == id)
                {
                    old.Label = label; old.Description = description; old.SectionId = sectionId; old.Fn = fn;
                    old.Buttons.Clear();
                    old.Toggle = true;
                    if (hasChecked) old.Checked = isChecked;
                    ActionsVersion++;
                    return DynValue.True;
                }
            if (m.MenuActions.Count >= MaxActions) throw new ScriptRuntimeException($"ffxu.menu.toggle: a mod may add {MaxActions} actions at most");
            m.MenuActions.Add(new ModMenuAction
            {
                Id = id, Label = label, Description = description, SectionId = sectionId, Fn = fn,
                Toggle = true, Checked = hasChecked && isChecked,
            });
            ActionsVersion++;
            return DynValue.True;
        }

        private string RunToggle(Mod m, ModMenuAction action, string actionId)
        {
            PushState(m);
            var answer = Ask(m, action.Fn, m.Args0, EventBudgetMs, "menu toggle '" + actionId + "'", byPlayer: true);
            if (!m.Running) return m.Error;
            action.Checked = answer.Type == DataType.Boolean ? answer.Boolean : !action.Checked;
            ActionsVersion++; // the page lists the row with its new state
            return null;
        }

        // ---- the table item ------------------------------------------------------------------------------------------

        private bool ReadTableItem(Mod m, ModItem item, Table t, Where where)
        {
            var cols = t.Get(2);
            bool changed;
            if (cols.Type != DataType.Table)
                throw new ScriptRuntimeException($"{where.Format()}: a table's second value must be its columns, a table");
            changed = ReadTableColumns(m, item, cols.Table, where);
            changed |= ReadTableRows(m, item, t.Get(3), where, item.Columns.Count);
            int mh = (int)Clamp(Number(t, "max_height", 0), 0, 900);
            if (mh != item.MaxHeight) { item.MaxHeight = mh; changed = true; }
            return changed;
        }

        private static bool ReadTableColumns(Mod m, ModItem item, Table cols, Where where)
        {
            int n = Math.Min(cols.Length, MaxTableColumns);
            if (n == 0) throw new ScriptRuntimeException($"{where.Format()}: a table needs a column");
            m.Budget.Charge(n * 8L);
            bool changed = n != item.Columns.Count | LeftOut(ref item.CutColumns, cols.Length - n);
            for (int i = 0; i < n; i++)
            {
                var v = cols.Get(i + 1);
                ModTableColumn col;
                if (v.Type == DataType.String)
                {
                    if (v.String.Trim().Length == 0) throw new ScriptRuntimeException($"{where.Format()}: column {i + 1} has no label");
                    col = new ModTableColumn { Label = Clip(OneLine(v.String), ItemTextLength) };
                }
                else if (v.Type == DataType.Table)
                {
                    var ct = v.Table;
                    var label = ct.Get("label");
                    string text = label.Type == DataType.String ? label.String : label.Type == DataType.Number ? NumberText(label.Number) : "";
                    if (text.Trim().Length == 0) throw new ScriptRuntimeException($"{where.Format()}: column {i + 1} has no label");
                    col = new ModTableColumn
                    {
                        Label = Clip(OneLine(text), ItemTextLength),
                        Align = Choice(ct, "align", AlignNames, 0, where),
                        Width = (int)Clamp(Number(ct, "width", 0), 0, 1024),
                    };
                }
                else throw new ScriptRuntimeException($"{where.Format()}: column {i + 1} must be its label, or a table like {{label =, align =, width =}}");
                if (i < item.Columns.Count)
                {
                    if (!item.Columns[i].SameAs(col)) { item.Columns[i] = col; changed = true; }
                }
                else { item.Columns.Add(col); changed = true; }
            }
            if (item.Columns.Count > n) { item.Columns.RemoveRange(n, item.Columns.Count - n); changed = true; }
            return changed;
        }

        /// <summary>A table's rows (its third value, or what <c>ffxu.ui.set</c> gives the item): an array of rows, each an array of cells (a string, a number, or a table <c>{text =, color =, bar =}</c>), with <c>color</c>, <c>muted</c> and <c>highlight</c> of the row's own.</summary>
        private bool ReadTableRows(Mod m, ModItem item, DynValue rowsValue, Where where, int columns)
        {
            if (rowsValue.Type != DataType.Table)
                throw new ScriptRuntimeException($"{where.Format()}: a table's rows must be a table of rows");
            var rows = rowsValue.Table;
            int n = Math.Min(rows.Length, MaxTableRows);
            m.Budget.Charge(n * 16L);
            m.Budget.BeginHost();
            try
            {
                bool changed = n != item.Table.Count | LeftOut(ref item.Cut, rows.Length - n);
                for (int i = 0; i < n; i++)
                {
                    var rowValue = rows.Get(i + 1);
                    if (rowValue.Type != DataType.Table)
                        throw new ScriptRuntimeException($"{where.Format()}: row {i + 1} must be a table");
                    var rt = rowValue.Table;
                    int cells = Math.Min(rt.Length, columns);
                    while (item.Table.Count <= i) item.Table.Add(new ModTableRow());
                    var row = item.Table[i];
                    if (row.Cells.Count != cells) changed = true;
                    for (int c = 0; c < cells; c++)
                    {
                        var cell = ReadTableCell(rt.Get(c + 1), where, i + 1, c + 1);
                        if (c < row.Cells.Count)
                        {
                            if (!row.Cells[c].SameAs(cell)) { row.Cells[c] = cell; changed = true; }
                        }
                        else row.Cells.Add(cell);
                    }
                    if (row.Cells.Count > cells) row.Cells.RemoveRange(cells, row.Cells.Count - cells);
                    uint color = Color(rt, "color", where);
                    bool muted = rt.Get("muted").CastToBool(), highlight = rt.Get("highlight").CastToBool();
                    if (row.Color != color || row.Muted != muted || row.Highlight != highlight)
                    {
                        row.Color = color; row.Muted = muted; row.Highlight = highlight;
                        changed = true;
                    }
                }
                if (item.Table.Count > n) { item.Table.RemoveRange(n, item.Table.Count - n); changed = true; }
                return changed;
            }
            finally { m.Budget.EndHost(); }
        }

        private static ModTableCell ReadTableCell(DynValue v, Where where, int row, int cell)
        {
            if (v.Type == DataType.String) return new ModTableCell { Text = Clip(OneLine(v.String), ItemTextLength) };
            if (v.Type == DataType.Number) return new ModTableCell { Text = NumberText(v.Number) };
            if (v.Type != DataType.Table)
                throw new ScriptRuntimeException($"{where.Format()}: row {row}, cell {cell} must be a string, a number or a table like {{text =, color =, bar =}}");
            var ct = v.Table;
            var text = ct.Get("text");
            string label = text.Type == DataType.String ? Clip(OneLine(text.String), ItemTextLength)
                : text.Type == DataType.Number ? NumberText(text.Number)
                : text.IsNil() ? ""
                : throw new ScriptRuntimeException($"{where.Format()}: row {row}, cell {cell}: text must be a string or a number");
            uint color = Color(ct, "color", where);
            var bar = ct.Get("bar");
            if (bar.IsNil()) return new ModTableCell { Text = label, Color = color };
            if (bar.Type != DataType.Number)
                throw new ScriptRuntimeException($"{where.Format()}: row {row}, cell {cell}: bar must be a number from 0 to 1");
            return new ModTableCell { Text = label, Color = color, HasBar = true, Fill = Clamp(bar.Number, 0, 1) };
        }

        /// <summary>A number as a mod's table shows it: whole ones plain, the rest with up to two decimals, never in a locale's format.</summary>
        private static string NumberText(double d) =>
            double.IsNaN(d) || double.IsInfinity(d) ? "0"
            : d == Math.Floor(d) && Math.Abs(d) < 1e15 ? ((long)d).ToString(CultureInfo.InvariantCulture)
            : d.ToString("0.##", CultureInfo.InvariantCulture);

        // ---- the [×] and the remembered place --------------------------------------------------------------------------

        /// <summary>
        /// Lane B422: the player clicked the window's [×]: it closes, then the mod's <c>on_close</c> runs under the event
        /// budget. Review B473 (API 41): a window with <c>close_setting</c> first has that setting turned off, as
        /// Settings › Mods does it (saved; <c>ffxu.settings</c> follows; its <c>on_change</c> runs), so the card shows it.
        /// </summary>
        public void CloseByPlayer(ModWindow w)
        {
            var m = Find(w.ModId);
            if (m == null || !m.Running || !m.Windows.Contains(w) || !w.Closable) return;
            var onClose = w.OnClose;
            string closeSetting = w.CloseSetting;
            Close(m, w.Id);
            if (closeSetting != null) TurnSettingOff(m, closeSetting, w.Id);
            if (onClose == null || !m.Running) return; // a setting's on_change may have stopped the mod
            PushState(m);
            InvokeByPlayer(m, onClose, m.Args0, "on_close");
        }

        /// <summary>
        /// Review B473: the <c>close_setting</c> of a window the player closed (<paramref name="windowId"/>, for the log)
        /// is turned off through <see cref="SetModSetting"/>, only when it names one of the mod's declared bool settings:
        /// the key's shape was checked when the window was made, but a mod may declare its settings after that, so a key
        /// that is not one is said in the log and left. The click still closed the window: a late mistake in a spec does
        /// not stop a mod.
        /// </summary>
        private void TurnSettingOff(Mod m, string key, string windowId)
        {
            ModSettingDef def = null;
            for (int i = 0; i < m.SettingDefs.Count; i++) if (m.SettingDefs[i].Key == key) { def = m.SettingDefs[i]; break; }
            if (def == null || def.Kind != ModSettingKind.Bool)
            {
                _services.Log(m.Id, $"window '{windowId}': close_setting '{key}' is not one of the mod's bool settings (ffxu.ui.settings); it was left as it was", true);
                return;
            }
            SetModSetting(m, def, false);
        }

        /// <summary>Lane B422, B506 and B538: one remembering window's state. The place is where the player dragged it, the
        /// size what they dragged the grip to, the fold whether they left it folded with the mod's ask it was folded
        /// against (the same ask holds the fold, a changed one wins, as for a place). None is there until the player
        /// gives it.</summary>
        private struct Remembered
        {
            public bool HasPlace, HasSize, HasFold;
            public float X, Y, W, H;
            public bool Ask, Folded;
        }

        private void RememberPlace(string modId, string id, float x, float y)
        {
            var key = (modId, id);
            _remembered.TryGetValue(key, out var was);
            if (was.HasPlace && Math.Abs(was.X - x) < 0.01f && Math.Abs(was.Y - y) < 0.01f) return;
            was.HasPlace = true;
            was.X = x;
            was.Y = y; // the size and the fold stay; only the place moved (lane B506)
            _remembered[key] = was;
        }

        private bool RememberedPlace(string modId, string id, out float x, out float y)
        {
            if (_remembered.TryGetValue((modId, id), out var was) && was.HasPlace) { x = was.X; y = was.Y; return true; }
            x = 0f;
            y = 0f;
            return false;
        }

        /// <summary>Lane B506 (API 50): a resizable window's remembered size, beside its remembered place.</summary>
        private void RememberSize(string modId, string id, float w, float h)
        {
            var key = (modId, id);
            _remembered.TryGetValue(key, out var was);
            if (was.HasSize && Math.Abs(was.W - w) < 0.01f && Math.Abs(was.H - h) < 0.01f) return;
            was.HasSize = true;
            was.W = w;
            was.H = h; // the place and the fold stay; only the size moved
            _remembered[key] = was;
        }

        private bool RememberedSize(string modId, string id, out float w, out float h)
        {
            if (_remembered.TryGetValue((modId, id), out var was) && was.HasSize && was.W > 0f && was.H > 0f)
            {
                w = was.W;
                h = was.H;
                return true;
            }
            w = 0f;
            h = 0f;
            return false;
        }

        /// <summary>Lane B538: the player folded or unfolded a collapsible window that remembers; <paramref name="ask"/> is
        /// the mod's <c>collapsed</c> value at the time, so a reopen can tell the same ask from a changed one.</summary>
        private void RememberFold(string modId, string id, bool ask, bool folded)
        {
            var key = (modId, id);
            _remembered.TryGetValue(key, out var was);
            if (was.HasFold && was.Ask == ask && was.Folded == folded) return;
            was.HasFold = true;
            was.Ask = ask;
            was.Folded = folded; // the place and the size stay
            _remembered[key] = was;
        }

        private bool RememberedFold(string modId, string id, out bool ask, out bool folded)
        {
            if (_remembered.TryGetValue((modId, id), out var was) && was.HasFold)
            {
                ask = was.Ask;
                folded = was.Folded;
                return true;
            }
            ask = false;
            folded = false;
            return false;
        }

        /// <summary>Lane B538: the window is no longer collapsible (which unfolds it): its remembered fold goes with that.</summary>
        private void ForgetFold(string modId, string id)
        {
            var key = (modId, id);
            if (!_remembered.TryGetValue(key, out var was) || !was.HasFold) return;
            was.HasFold = false;
            was.Ask = was.Folded = false;
            _remembered[key] = was;
        }

        /// <summary>The window stopped remembering (<c>remember = false</c> on a window that had it): everything it kept goes.</summary>
        private void ForgetPlace(string modId, string id) => _remembered.Remove((modId, id));

        /// <summary>The mod stopped (or reloads): its windows' remembered places, sizes and folds go, and its party table.</summary>
        private void StopApi35(Mod m)
        {
            if (_remembered.Count > 0)
            {
                _forgotten.Clear();
                foreach (var key in _remembered.Keys) if (key.Mod == m.Id) _forgotten.Add(key);
                foreach (var key in _forgotten) _remembered.Remove(key);
            }
            m.PartyTable = null;
            m.PartyRows = null;
            m.PartyValue = null;
        }
    }
}
