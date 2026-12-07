// FFXU (lane B138, kernel-text-editor): the Kernel tables window on the ~ launcher: every kernel
// table (ffx_kernel SCHEMAS) in ffx-studio's groups, a table's rows with search, and the open record
// in the shared record view (EditorUi.AddFields): fields with their game meaning, references picked
// by name, the original beside an edited value, Save into ffxu-editor, and the restart note.
#nullable enable
using System;
using System.Collections.Generic;
using FFXU.Runtime.UI;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Runtime.DebugTools
{
    /// <summary>
    /// <c>~</c> › Kernel tables (dev builds): items, abilities, equipment, treasure, shops, characters, sphere grid and the
    /// menu/battle text tables. Every kernel table is read once at the game's start (<c>MsBattleInit</c>), so a saved edit
    /// shows after a restart; the window says so. Closed: no per-frame work (<see cref="GameEditorWindow"/>).
    /// </summary>
    [DefaultExecutionOrder(-1081)]
    public sealed class KernelEditorView : GameEditorWindow
    {
        public static KernelEditorView? Instance { get; private set; }
        public static bool Open => Instance != null && Instance.Active;

        private readonly KernelEditorState _state = new KernelEditorState();
        private readonly List<KernelTableInfo> _shownTables = new List<KernelTableInfo>();
        private readonly List<KernelRow> _shownRows = new List<KernelRow>();
        private string _fieldGroup = "All";

        private ListView? _tablesList, _rowsList;
        private TextField? _tableSearch, _rowSearch;
        private Button? _onlyModBtn, _advancedBtn;
        private Label? _modBadge, _restartNote, _tableTitle, _statusPill;
        private VisualElement? _detailHost;
        private string _tableFilter = "";

        internal KernelEditorState State => _state;

        protected override string LayerName => "kernel-editor-layer";
        protected override string LogName => "kernel-editor";

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (!BuildFlavor.IsDev || GameHost.Instance is not { } host || GameSettings.Flag("no-game")) return;
            if (host.GetComponent<KernelEditorView>() == null) host.gameObject.AddComponent<KernelEditorView>();
        }

        internal static void OpenFromLauncher()
        {
            if (GameHost.Instance is not { } host) return;
            if (Instance == null) host.gameObject.AddComponent<KernelEditorView>();
            Instance?.Show(host);
        }

        protected override void Awake()
        {
            Instance = this;
            base.Awake();
        }

        protected override void OnDestroy()
        {
            if (Instance == this) Instance = null;
            base.OnDestroy();
        }

        protected override string DefaultStatus =>
            "Kernel edits save to <data>/mods/ffxu-editor/files/... and apply after a restart (the game reads the kernel once at start).";

        protected override string OpenSummary() => $"(tables={_state.Tables.Count}, rows={_state.Rows.Count})";

        // ---- Data -----------------------------------------------------------------------------------------------

        protected override void OnOpened()
        {
            string gameDir = GameDir, modsDir = ModsDir, lang = LanguageCode;
            string wantTable = _state.CurrentTable;
            long? wantId = _state.Current?.Table == wantTable ? _state.Current.Id : (long?)null;
            if (_detailHost != null && _state.Current == null)
            {
                _detailHost.Clear();
                _detailHost.Add(EditorUi.MakeLabel("Loading…", 14, EditorUi.TextSub));
            }
            BeginAsyncLoad(() =>
            {
                var loaded = new KernelEditorState();
                loaded.LoadTablesJson(Call(gameDir, modsDir, lang, new JObject { ["op"] = "kernel.tables" }));
                string table = wantTable.Length > 0 && loaded.Table(wantTable) != null
                    ? wantTable
                    : loaded.Tables.Count > 0 ? loaded.Tables[0].Table : "";
                if (table.Length > 0)
                {
                    loaded.CurrentTable = table;
                    loaded.LoadRowsJson(Call(gameDir, modsDir, lang, new JObject { ["op"] = "kernel.rows", ["table"] = table }));
                    long target = (wantTable == table && wantId.HasValue)
                        ? wantId.Value
                        : loaded.Rows.Count > 0 ? loaded.Rows[0].Id : -1;
                    if (target >= 0)
                        loaded.LoadRecordJson(Call(gameDir, modsDir, lang, new JObject { ["op"] = "kernel.record", ["table"] = table, ["id"] = target }));
                }
                return () =>
                {
                    _state.ModId = loaded.ModId;
                    _state.ModFileCount = loaded.ModFileCount;
                    _state.RestartNote = loaded.RestartNote;
                    _state.Tables.Clear();
                    _state.Tables.AddRange(loaded.Tables);
                    _state.CurrentTable = loaded.CurrentTable;
                    _state.Rows.Clear();
                    _state.Rows.AddRange(loaded.Rows);
                    _state.Current = loaded.Current;
                    if (_modBadge != null) _modBadge.text = $"Mod: {_state.ModId} ({_state.ModFileCount} file{(_state.ModFileCount == 1 ? "" : "s")})";
                    if (_restartNote != null) _restartNote.text = _state.RestartNote;
                    RefreshTables();
                    var info = _state.Table(_state.CurrentTable);
                    if (_tableTitle != null) _tableTitle.text = info == null ? _state.CurrentTable : $"{info.Title}  ({info.Table}, {info.Records} records)";
                    RefreshRows();
                    for (int i = 0; i < _shownTables.Count; i++)
                        if (_shownTables[i].Table == _state.CurrentTable) { _tablesList?.SetSelectionWithoutNotify(new[] { i }); break; }
                    if (_state.Current != null)
                        for (int i = 0; i < _shownRows.Count; i++)
                            if (_shownRows[i].Id == _state.Current.Id) { _rowsList?.SetSelectionWithoutNotify(new[] { i }); _rowsList?.ScrollToItem(i); break; }
                    RebuildDetail();
                    SetStatus(DefaultStatus);
                };
            });
        }

        internal void ReloadTables()
        {
            try
            {
                _state.LoadTablesJson(Call(new JObject { ["op"] = "kernel.tables" }));
                if (_modBadge != null) _modBadge.text = $"Mod: {_state.ModId} ({_state.ModFileCount} file{(_state.ModFileCount == 1 ? "" : "s")})";
                if (_restartNote != null) _restartNote.text = _state.RestartNote;
                RefreshTables();
            }
            catch (Exception e) { SetStatus("Load tables failed: " + e.Message); }
        }

        /// <summary>Opens table <paramref name="table"/>'s rows and record <paramref name="id"/> (else its first row).</summary>
        internal bool SelectTable(string table, long? id = null)
        {
            try
            {
                _state.CurrentTable = table;
                _state.LoadRowsJson(Call(new JObject { ["op"] = "kernel.rows", ["table"] = table }));
                var info = _state.Table(table);
                if (_tableTitle != null) _tableTitle.text = info == null ? table : $"{info.Title}  ({info.Table}, {info.Records} records)";
                RefreshRows();
                for (int i = 0; i < _shownTables.Count; i++)
                    if (_shownTables[i].Table == table) { _tablesList?.SetSelectionWithoutNotify(new[] { i }); break; }
                long target = id ?? (_shownRows.Count > 0 ? _shownRows[0].Id : -1);
                if (target >= 0) return SelectRecord(target);
                return true;
            }
            catch (Exception e) { SetStatus($"Load {table} failed: " + e.Message); return false; }
        }

        internal bool SelectRecord(long id)
        {
            try
            {
                _state.LoadRecordJson(Call(new JObject { ["op"] = "kernel.record", ["table"] = _state.CurrentTable, ["id"] = id }));
                for (int i = 0; i < _shownRows.Count; i++)
                    if (_shownRows[i].Id == id) { _rowsList?.SetSelectionWithoutNotify(new[] { i }); _rowsList?.ScrollToItem(i); break; }
                _rowsList?.RefreshItems();
                RebuildDetail();
                return true;
            }
            catch (Exception e) { SetStatus($"Load record {id} failed: " + e.Message); return false; }
        }

        internal bool SaveCurrent()
        {
            var rec = _state.Current;
            if (rec == null) return false;
            if (!rec.IsDirty) { SetStatus("No unsaved changes."); return true; }
            try
            {
                var changes = JObject.Parse(rec.BuildSaveChangesJson());
                var res = JObject.Parse(Call(new JObject { ["op"] = "kernel.save", ["table"] = rec.Table, ["id"] = rec.Id, ["changes"] = changes }));
                bool written = res.Value<bool?>("written") ?? true;
                string note = written
                    ? $"Saved {rec.Table} #{rec.Id} {rec.Label} to ffxu-editor/files/{res.Value<string>("saved")} — applies after a restart."
                    : $"Saved {rec.Table} #{rec.Id}: the table matches the archive again, so the mod's copy was removed.";
                AfterChange(rec.Table, rec.Id, note);
                return true;
            }
            catch (Exception e) { SetStatus("Save failed: " + e.Message); return false; }
        }

        internal bool RevertCurrent()
        {
            var rec = _state.Current;
            if (rec == null) return false;
            try
            {
                Call(new JObject { ["op"] = "kernel.revert", ["table"] = rec.Table, ["id"] = rec.Id });
                AfterChange(rec.Table, rec.Id, $"Reverted {rec.Table} #{rec.Id} {rec.Label} to the archive's values (after a restart).");
                return true;
            }
            catch (Exception e) { SetStatus("Revert failed: " + e.Message); return false; }
        }

        internal bool RevertTable()
        {
            string table = _state.CurrentTable;
            if (table.Length == 0) return false;
            try
            {
                Call(new JObject { ["op"] = "kernel.revert_table", ["table"] = table });
                AfterChange(table, _state.Current?.Id, $"Reverted the whole {table} table.");
                return true;
            }
            catch (Exception e) { SetStatus("Revert table failed: " + e.Message); return false; }
        }

        internal bool RevertWholeMod()
        {
            try
            {
                var res = JObject.Parse(Call(new JObject { ["op"] = "mod.revert_all" }));
                AfterChange(_state.CurrentTable, _state.Current?.Id,
                    $"Deleted the ffxu-editor mod ({res.Value<int?>("removed_files") ?? 0} file(s)); every editor's edits are gone.");
                return true;
            }
            catch (Exception e) { SetStatus("Revert mod failed: " + e.Message); return false; }
        }

        private void AfterChange(string table, long? id, string note)
        {
            ReloadTables();
            if (table.Length > 0) SelectTable(table, id);
            SetStatus(note);
            Debug.Log("ffx kernel-editor: " + note);
        }

        // ---- UI -------------------------------------------------------------------------------------------------

        protected override void BuildContent(VisualElement layer)
        {
            var bar = MakeTopBar("Kernel Tables");
            layer.Add(bar);
            _restartNote = EditorUi.MakeLabel("", 12, EditorUi.TextLit);
            _restartNote.style.flexShrink = 1;
            _restartNote.style.whiteSpace = WhiteSpace.Normal;
            bar.Add(_restartNote);
            bar.Add(new VisualElement { style = { flexGrow = 1 } });
            _modBadge = EditorUi.MakeLabel("Mod: ffxu-editor (0 files)", 13, EditorUi.TextSub);
            _modBadge.style.marginRight = 10;
            bar.Add(_modBadge);
            var revertMod = EditorUi.MakeButton("Revert Whole Mod", () => RevertWholeMod(), EditorUi.ButtonDangerBg);
            revertMod.style.marginRight = 8;
            bar.Add(revertMod);
            bar.Add(MakeCloseButton());

            var body = new VisualElement { style = { flexGrow = 1, flexDirection = FlexDirection.Row, minHeight = 0 } };
            layer.Add(body);

            // Tables, by group
            var tables = EditorUi.MakePanel("kernel-tables", 250);
            _tableSearch = EditorUi.MakeTextField("Filter tables...", v => { _tableFilter = v; RefreshTables(); });
            _tableSearch.style.marginBottom = 6;
            tables.Add(_tableSearch);
            _tablesList = new ListView(_shownTables, 40, MakeTableRow, BindTableRow)
            {
                selectionType = SelectionType.Single,
                showAlternatingRowBackgrounds = AlternatingRowBackground.None,
            };
            _tablesList.style.flexGrow = 1;
            _tablesList.selectionChanged += sel =>
            {
                foreach (var o in sel)
                    if (o is KernelTableInfo t) { SelectTable(t.Table); break; }
            };
            tables.Add(_tablesList);
            body.Add(tables);

            // Rows of the open table
            var rows = EditorUi.MakePanel("kernel-rows", 300);
            _tableTitle = EditorUi.MakeLabel("", 13, EditorUi.TextGold, bold: true);
            _tableTitle.style.marginBottom = 6;
            rows.Add(_tableTitle);
            var filterRow = EditorUi.MakeRow(Color.clear, 30);
            filterRow.style.marginBottom = 6;
            _rowSearch = EditorUi.MakeTextField("Search id, name, text...", v => { _state.Search = v; RefreshRows(); });
            _rowSearch.style.flexGrow = 1;
            _rowSearch.style.flexShrink = 1;
            _rowSearch.style.minWidth = 0;
            _rowSearch.style.marginRight = 6;
            filterRow.Add(_rowSearch);
            _onlyModBtn = EditorUi.MakeButton("Edited", () =>
            {
                _state.OnlyModified = !_state.OnlyModified;
                EditorUi.StyleToggleButton(_onlyModBtn!, _state.OnlyModified);
                RefreshRows();
            });
            _onlyModBtn.style.flexShrink = 0;
            filterRow.Add(_onlyModBtn);
            rows.Add(filterRow);
            _rowsList = new ListView(_shownRows, 40, MakeRecordRow, BindRecordRow)
            {
                selectionType = SelectionType.Single,
                showAlternatingRowBackgrounds = AlternatingRowBackground.None,
            };
            _rowsList.style.flexGrow = 1;
            _rowsList.selectionChanged += sel =>
            {
                foreach (var o in sel)
                    if (o is KernelRow r) { SelectRecord(r.Id); break; }
            };
            rows.Add(_rowsList);
            body.Add(rows);

            _detailHost = EditorUi.MakePanel("kernel-detail");
            _detailHost.style.paddingLeft = 12; _detailHost.style.paddingRight = 12;
            body.Add(_detailHost);
        }

        private void RefreshTables()
        {
            _shownTables.Clear();
            string q = (_tableFilter ?? "").Trim();
            foreach (var t in _state.Tables)
                if (q.Length == 0
                    || t.Table.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0
                    || t.Title.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0
                    || t.Group.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0)
                    _shownTables.Add(t);
            _tablesList?.Rebuild();
        }

        private void RefreshRows()
        {
            _shownRows.Clear();
            _shownRows.AddRange(_state.FilterRows());
            _rowsList?.Rebuild();
        }

        private static VisualElement MakeTableRow()
        {
            var row = new VisualElement { style = { flexDirection = FlexDirection.Column, justifyContent = Justify.Center, paddingLeft = 8, paddingRight = 8, borderBottomWidth = 1, borderBottomColor = EditorUi.SubtleBorder } };
            var name = EditorUi.MakeLabel("", 13, EditorUi.TextCream, bold: true);
            name.name = "t-name";
            var sub = EditorUi.MakeLabel("", 11, EditorUi.TextSub);
            sub.name = "t-sub";
            row.Add(name);
            row.Add(sub);
            return row;
        }

        private void BindTableRow(VisualElement ve, int index)
        {
            if ((uint)index >= (uint)_shownTables.Count) return;
            var t = _shownTables[index];
            bool sel = t.Table == _state.CurrentTable;
            ve.style.backgroundColor = sel ? EditorUi.RowSelectedBg : t.Modified ? EditorUi.RowModBg : Color.clear;
            ve.Q<Label>("t-name").text = t.Title + (t.Modified ? " *" : "");
            ve.Q<Label>("t-sub").text = $"{t.Group} · {t.Table} · {t.Records}";
        }

        private static VisualElement MakeRecordRow()
        {
            var row = new VisualElement { style = { flexDirection = FlexDirection.Column, justifyContent = Justify.Center, paddingLeft = 8, paddingRight = 8, borderBottomWidth = 1, borderBottomColor = EditorUi.SubtleBorder } };
            var name = EditorUi.MakeLabel("", 13, EditorUi.TextCream, bold: true);
            name.name = "r-name";
            var sub = EditorUi.MakeLabel("", 11, EditorUi.TextSub);
            sub.name = "r-sub";
            row.Add(name);
            row.Add(sub);
            return row;
        }

        private void BindRecordRow(VisualElement ve, int index)
        {
            if ((uint)index >= (uint)_shownRows.Count) return;
            var r = _shownRows[index];
            bool sel = _state.Current != null && _state.Current.Table == _state.CurrentTable && _state.Current.Id == r.Id;
            ve.style.backgroundColor = sel ? EditorUi.RowSelectedBg : r.Modified ? EditorUi.RowModBg : Color.clear;
            ve.Q<Label>("r-name").text = $"#{r.Id}  {r.Label}{(r.Modified ? " *" : "")}";
            ve.Q<Label>("r-sub").text = r.Detail;
        }

        private void RebuildDetail()
        {
            if (_detailHost == null) return;
            _detailHost.Clear();
            var rec = _state.Current;
            if (rec == null)
            {
                _detailHost.Add(EditorUi.MakeLabel("Pick a table and a record.", 14, EditorUi.TextSub));
                return;
            }

            var header = EditorUi.MakeRow(EditorUi.CardBg, 40);
            header.style.paddingLeft = 10; header.style.paddingRight = 10;
            header.style.marginBottom = 6;
            EditorUi.SetBorder(header, EditorUi.SubtleBorder);
            var title = EditorUi.MakeLabel($"{rec.Table} #{rec.Id} · {rec.Label}", 16, EditorUi.TextGold, bold: true);
            title.style.marginRight = 10;
            header.Add(title);
            _statusPill = EditorUi.MakeLabel("", 11, EditorUi.TextDim, bold: true);
            UpdatePill();
            header.Add(_statusPill);
            header.Add(new VisualElement { style = { flexGrow = 1 } });
            var save = EditorUi.MakeButton("Save", () => SaveCurrent(), EditorUi.ButtonActiveBg);
            save.style.marginRight = 6;
            header.Add(save);
            var revert = EditorUi.MakeButton("Revert Record", () => RevertCurrent(), EditorUi.ButtonDangerBg);
            revert.style.marginRight = 6;
            header.Add(revert);
            header.Add(EditorUi.MakeButton("Revert Table", () => RevertTable(), EditorUi.ButtonDangerBg));
            _detailHost.Add(header);

            var note = EditorUi.MakeLabel($"{rec.Path} · restart to apply: the game reads this table once at start.", 11, EditorUi.TextDim);
            note.style.marginBottom = 6;
            _detailHost.Add(note);

            // field groups as tabs, plus "advanced" for the fields nobody knows yet
            var groups = EditorUi.MakeRow(Color.clear, 30);
            groups.style.flexWrap = Wrap.Wrap;
            groups.style.marginBottom = 4;
            var all = _state.FieldGroups();
            if (!all.Contains(_fieldGroup)) _fieldGroup = "All";
            foreach (var g in all)
            {
                string group = g;
                var b = EditorUi.MakeButton(g, () => { _fieldGroup = group; RebuildDetail(); });
                EditorUi.StyleToggleButton(b, g == _fieldGroup);
                groups.Add(b);
            }
            groups.Add(new VisualElement { style = { flexGrow = 1 } });
            _advancedBtn = EditorUi.MakeButton("Unknown bytes", () => { _state.Advanced = !_state.Advanced; RebuildDetail(); });
            EditorUi.StyleToggleButton(_advancedBtn, _state.Advanced);
            groups.Add(_advancedBtn);
            _detailHost.Add(groups);

            var scroll = new ScrollView(ScrollViewMode.Vertical) { style = { flexGrow = 1 } };
            int shown = EditorUi.AddFields(scroll.contentContainer, rec, _fieldGroup, _state.Advanced, UpdatePill, RebuildDetail);
            if (shown == 0) scroll.Add(EditorUi.MakeLabel("No fields in this group.", 13, EditorUi.TextSub));
            _detailHost.Add(scroll);
        }

        private void UpdatePill()
        {
            if (_statusPill == null || _state.Current == null) return;
            var (text, color) = EditorUi.StatusPill(_state.Current);
            _statusPill.text = text;
            _statusPill.style.color = color;
        }
    }
}
