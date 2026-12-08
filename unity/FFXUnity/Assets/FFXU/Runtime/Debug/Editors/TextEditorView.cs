// FFXU (lane B138, kernel-text-editor): the Text window on the ~ launcher: every message table of the
// game (scene and battle messages, the menu text, the macro dictionary and the kernel's *_txt tables)
// for the player's language, with search across all of them, the other installed languages beside
// each line (read-only), control codes as readable tags ({01}, {0a:41}, {c:x}), Save into
// ffxu-editor, and Revert per line or per document.
#nullable enable
using System;
using System.Collections.Generic;
using System.Text;
using FFXU.Runtime.UI;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Runtime.DebugTools
{
    /// <summary>
    /// <c>~</c> › Text (dev builds). Scene and battle messages are read each time their scene or battle loads, so a saved
    /// edit shows at the next load; the menu text, the macro dictionary and the kernel text are read at the game's start
    /// and need a restart. The text the line holds is shown with its control codes as tags; an unchanged line saves its
    /// bytes as they were (round trips are byte-exact). Closed: no per-frame work (<see cref="GameEditorWindow"/>).
    /// </summary>
    [DefaultExecutionOrder(-1080)]
    public sealed class TextEditorView : GameEditorWindow
    {
        public static TextEditorView? Instance { get; private set; }
        public static bool Open => Instance != null && Instance.Active;

        private const int SearchLimit = 300;

        private readonly TextEditorState _state = new TextEditorState();
        private readonly List<TextDocInfo> _shownDocs = new List<TextDocInfo>();
        private readonly List<TextLine> _shownLines = new List<TextLine>();
        private readonly List<TextSearchHit> _shownHits = new List<TextSearchHit>();
        private bool _showHits;
        private string _otherLanguage = "all";

        private ListView? _docsList, _hitsList, _linesList;
        private TextField? _docFilter, _searchField, _lineFilter;
        private DropdownField? _kindPicker, _otherPicker;
        private Button? _onlyModBtn, _hitsBtn;
        private Label? _modBadge, _docTitle, _docNote, _languageLabel, _hitsLabel, _dirtyLabel;

        internal TextEditorState State => _state;

        protected override string LayerName => "text-editor-layer";
        protected override string LogName => "text-editor";

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (!BuildFlavor.IsDev || GameHost.Instance is not { } host || GameSettings.Flag("no-game")) return;
            if (host.GetComponent<TextEditorView>() == null) host.gameObject.AddComponent<TextEditorView>();
        }

        internal static void OpenFromLauncher()
        {
            if (GameHost.Instance is not { } host) return;
            if (Instance == null) host.gameObject.AddComponent<TextEditorView>();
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
            "Text edits save to <data>/mods/ffxu-editor/files/...: scenes and battles at their next load, menu, macro and kernel text after a restart.";

        protected override string OpenSummary() => $"(documents={_state.Documents.Count}, language={_state.Language})";

        // ---- Data -----------------------------------------------------------------------------------------------

        protected override void OnOpened()
        {
            string gameDir = GameDir, modsDir = ModsDir, lang = LanguageCode;
            string wantId = _state.Current?.Id ?? "";
            string kindFilter = _state.KindFilter, docFilter = _state.DocFilter;
            bool onlyMod = _state.OnlyModified;
            if (_docTitle != null && _state.Current == null) _docTitle.text = "Loading…";
            BeginAsyncLoad(() =>
            {
                var loaded = new TextEditorState { KindFilter = kindFilter, DocFilter = docFilter, OnlyModified = onlyMod };
                loaded.LoadDocumentsJson(Call(gameDir, modsDir, lang, new JObject { ["op"] = "text.documents" }));
                var filtered = loaded.FilterDocuments();
                string id = wantId.Length > 0 ? wantId
                    : filtered.Count > 0 ? filtered[0].Id
                    : loaded.Documents.Count > 0 ? loaded.Documents[0].Id : "";
                if (id.Length > 0)
                    loaded.LoadDocumentJson(Call(gameDir, modsDir, lang, new JObject { ["op"] = "text.document", ["id"] = id }));
                return () =>
                {
                    _state.ModId = loaded.ModId;
                    _state.ModFileCount = loaded.ModFileCount;
                    _state.Language = loaded.Language;
                    _state.Languages.Clear();
                    _state.Languages.AddRange(loaded.Languages);
                    _state.Documents.Clear();
                    _state.Documents.AddRange(loaded.Documents);
                    _state.Current = loaded.Current;
                    _state.LineFilter = "";
                    _lineFilter?.SetValueWithoutNotify("");
                    if (_modBadge != null) _modBadge.text = $"Mod: {_state.ModId} ({_state.ModFileCount} file{(_state.ModFileCount == 1 ? "" : "s")})";
                    if (_languageLabel != null) _languageLabel.text = $"Editing: {_state.Language} · shown beside: {string.Join(" ", OtherLanguages())}";
                    RefreshOtherPicker();
                    RefreshDocs();
                    RefreshDocHeader();
                    RefreshLines();
                    _docsList?.RefreshItems();
                    SetStatus(DefaultStatus);
                };
            });
        }

        internal void ReloadDocuments()
        {
            try
            {
                _state.LoadDocumentsJson(Call(new JObject { ["op"] = "text.documents" }));
                if (_modBadge != null) _modBadge.text = $"Mod: {_state.ModId} ({_state.ModFileCount} file{(_state.ModFileCount == 1 ? "" : "s")})";
                if (_languageLabel != null) _languageLabel.text = $"Editing: {_state.Language} · shown beside: {string.Join(" ", OtherLanguages())}";
                RefreshOtherPicker();
                RefreshDocs();
            }
            catch (Exception e) { SetStatus("Load documents failed: " + e.Message); }
        }

        private List<string> OtherLanguages()
        {
            var list = new List<string>();
            foreach (var l in _state.Languages) if (l != _state.Language) list.Add(l);
            return list;
        }

        /// <summary>Opens document <paramref name="id"/> (<c>scene:bsil0000</c>, <c>kernel:btl_txt</c> …); with
        /// <paramref name="key"/>, filters its lines to that line.</summary>
        internal bool OpenDocument(string id, string? key = null)
        {
            try
            {
                _state.LoadDocumentJson(Call(new JObject { ["op"] = "text.document", ["id"] = id }));
                _state.LineFilter = key ?? "";
                _lineFilter?.SetValueWithoutNotify(_state.LineFilter);
                RefreshDocHeader();
                RefreshLines();
                _docsList?.RefreshItems();
                return true;
            }
            catch (Exception e) { SetStatus($"Open {id} failed: " + e.Message); return false; }
        }

        internal void Search(string query)
        {
            try
            {
                var req = new JObject { ["op"] = "text.search", ["query"] = query, ["limit"] = SearchLimit };
                _state.LoadSearchJson(Call(req));
                _shownHits.Clear();
                _shownHits.AddRange(_state.Hits);
                _hitsList?.Rebuild();
                if (_hitsLabel != null)
                    _hitsLabel.text = query.Trim().Length == 0 ? "" : $"{_state.Hits.Count}{(_state.HitsMore ? "+" : "")} line(s) hold \"{query.Trim()}\"";
                SetHitsShown(query.Trim().Length > 0);
            }
            catch (Exception e) { SetStatus("Search failed: " + e.Message); }
        }

        /// <summary>Sets the open document's line <paramref name="key"/> as an unsaved edit (the self-test's way in).</summary>
        internal bool SetLineDraft(string key, string text)
        {
            if (_state.Current?.Line(key) == null) return false;
            _state.Current.SetDraft(key, text);
            _linesList?.RefreshItems();
            UpdateDirty();
            return true;
        }

        internal bool SaveCurrent()
        {
            var doc = _state.Current;
            if (doc == null) return false;
            if (!doc.IsDirty) { SetStatus("No unsaved changes."); return true; }
            try
            {
                var res = JObject.Parse(Call(new JObject { ["op"] = "text.save", ["id"] = doc.Id, ["changes"] = doc.BuildSaveChanges() }));
                bool written = res.Value<bool?>("written") ?? true;
                string note = written
                    ? $"Saved {doc.Draft.Count} line(s) of {doc.Label} to ffxu-editor/files/{res.Value<string>("saved")} — applies {res.Value<string>("applies")}."
                    : $"Saved {doc.Label}: it matches the archive again, so the mod's copy was removed.";
                AfterChange(doc.Id, note);
                return true;
            }
            catch (Exception e) { SetStatus("Save failed: " + e.Message); return false; }
        }

        /// <summary>Reverts line <paramref name="key"/> of the open document, or the whole document when null.</summary>
        internal bool Revert(string? key = null)
        {
            var doc = _state.Current;
            if (doc == null) return false;
            try
            {
                Call(new JObject { ["op"] = "text.revert", ["id"] = doc.Id, ["key"] = key ?? "" });
                AfterChange(doc.Id, key == null ? $"Reverted {doc.Label} to the archive's text." : $"Reverted line {key} of {doc.Label}.");
                return true;
            }
            catch (Exception e) { SetStatus("Revert failed: " + e.Message); return false; }
        }

        internal bool RevertWholeMod()
        {
            try
            {
                var res = JObject.Parse(Call(new JObject { ["op"] = "mod.revert_all" }));
                AfterChange(_state.Current?.Id,
                    $"Deleted the ffxu-editor mod ({res.Value<int?>("removed_files") ?? 0} file(s)); every editor's edits are gone.");
                return true;
            }
            catch (Exception e) { SetStatus("Revert mod failed: " + e.Message); return false; }
        }

        private void AfterChange(string? id, string note)
        {
            string filter = _state.LineFilter;
            ReloadDocuments();
            if (!string.IsNullOrEmpty(id)) OpenDocument(id!, filter);
            SetStatus(note);
            Debug.Log("ffx text-editor: " + note);
        }

        // ---- UI -------------------------------------------------------------------------------------------------

        protected override void BuildContent(VisualElement layer)
        {
            var bar = MakeTopBar("Text");
            layer.Add(bar);
            _languageLabel = EditorUi.MakeLabel("", 12, EditorUi.TextSub);
            _languageLabel.style.marginRight = 12;
            bar.Add(_languageLabel);
            _searchField = EditorUi.MakeTextField("Search every table (Enter)...", _ => { });
            _searchField.style.width = 300;
            _searchField.RegisterCallback<KeyDownEvent>(ev =>
            {
                if (ev.keyCode == KeyCode.Return || ev.keyCode == KeyCode.KeypadEnter) Search(_searchField!.value ?? "");
            });
            bar.Add(_searchField);
            var go = EditorUi.MakeButton("Search", () => Search(_searchField!.value ?? ""));
            go.style.marginLeft = 4;
            bar.Add(go);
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

            // Left: documents, or the search's hits
            var left = EditorUi.MakePanel("text-docs", 320);
            var tabs = EditorUi.MakeRow(Color.clear, 30);
            tabs.style.marginBottom = 6;
            var docsBtn = EditorUi.MakeButton("Documents", () => SetHitsShown(false));
            docsBtn.name = "docs-tab";
            _hitsBtn = EditorUi.MakeButton("Search hits", () => SetHitsShown(true));
            tabs.Add(docsBtn);
            tabs.Add(_hitsBtn);
            left.Add(tabs);

            var docsPane = new VisualElement { name = "docs-pane", style = { flexGrow = 1, minHeight = 0 } };
            var filterRow = EditorUi.MakeRow(Color.clear, 30);
            filterRow.style.marginBottom = 6;
            _kindPicker = new DropdownField(new List<string>(TextEditorState.Kinds), 0) { style = { width = 120, marginRight = 6 } };
            EditorUi.StyleDropdown(_kindPicker);
            _kindPicker.RegisterValueChangedCallback(ev => { _state.KindFilter = ev.newValue ?? "All"; RefreshDocs(); });
            filterRow.Add(_kindPicker);
            _onlyModBtn = EditorUi.MakeButton("Edited", () =>
            {
                _state.OnlyModified = !_state.OnlyModified;
                EditorUi.StyleToggleButton(_onlyModBtn!, _state.OnlyModified);
                RefreshDocs();
            });
            filterRow.Add(_onlyModBtn);
            docsPane.Add(filterRow);
            _docFilter = EditorUi.MakeTextField("Filter by name or first line...", v => { _state.DocFilter = v; RefreshDocs(); });
            _docFilter.style.marginBottom = 6;
            docsPane.Add(_docFilter);
            _docsList = new ListView(_shownDocs, 42, MakeDocRow, BindDocRow)
            {
                selectionType = SelectionType.Single,
                showAlternatingRowBackgrounds = AlternatingRowBackground.None,
            };
            _docsList.style.flexGrow = 1;
            _docsList.selectionChanged += sel =>
            {
                foreach (var o in sel)
                    if (o is TextDocInfo d) { OpenDocument(d.Id); break; }
            };
            docsPane.Add(_docsList);
            left.Add(docsPane);

            var hitsPane = new VisualElement { name = "hits-pane", style = { flexGrow = 1, minHeight = 0 } };
            _hitsLabel = EditorUi.MakeLabel("", 12, EditorUi.TextSub);
            _hitsLabel.style.marginBottom = 6;
            hitsPane.Add(_hitsLabel);
            _hitsList = new ListView(_shownHits, 42, MakeDocRow, BindHitRow)
            {
                selectionType = SelectionType.Single,
                showAlternatingRowBackgrounds = AlternatingRowBackground.None,
            };
            _hitsList.style.flexGrow = 1;
            _hitsList.selectionChanged += sel =>
            {
                foreach (var o in sel)
                    if (o is TextSearchHit h) { OpenDocument(h.Document, h.Key); break; }
            };
            hitsPane.Add(_hitsList);
            left.Add(hitsPane);
            body.Add(left);

            // Right: the open document's lines
            var right = EditorUi.MakePanel("text-lines");
            right.style.paddingLeft = 12; right.style.paddingRight = 12;
            var header = EditorUi.MakeRow(EditorUi.CardBg, 40);
            header.style.paddingLeft = 10; header.style.paddingRight = 10;
            header.style.marginBottom = 6;
            EditorUi.SetBorder(header, EditorUi.SubtleBorder);
            _docTitle = EditorUi.MakeLabel("", 16, EditorUi.TextGold, bold: true);
            _docTitle.style.marginRight = 10;
            header.Add(_docTitle);
            _dirtyLabel = EditorUi.MakeLabel("", 11, EditorUi.TextGold, bold: true);
            header.Add(_dirtyLabel);
            header.Add(new VisualElement { style = { flexGrow = 1 } });
            var save = EditorUi.MakeButton("Save", () => SaveCurrent(), EditorUi.ButtonActiveBg);
            save.style.marginRight = 6;
            header.Add(save);
            header.Add(EditorUi.MakeButton("Revert Document", () => Revert(), EditorUi.ButtonDangerBg));
            right.Add(header);
            _docNote = EditorUi.MakeLabel("", 11, EditorUi.TextDim);
            _docNote.style.whiteSpace = WhiteSpace.Normal;
            _docNote.style.marginBottom = 6;
            right.Add(_docNote);

            var lineBar = EditorUi.MakeRow(Color.clear, 30);
            lineBar.style.marginBottom = 6;
            _lineFilter = EditorUi.MakeTextField("Filter lines (text in any language, or a line's key)...", v => { _state.LineFilter = v; RefreshLines(); });
            _lineFilter.style.flexGrow = 1;
            _lineFilter.style.marginRight = 8;
            lineBar.Add(_lineFilter);
            lineBar.Add(EditorUi.MakeLabel("Beside:", 12, EditorUi.TextSub));
            _otherPicker = new DropdownField(new List<string> { "all" }, 0) { style = { width = 90, marginLeft = 4 } };
            EditorUi.StyleDropdown(_otherPicker);
            _otherPicker.RegisterValueChangedCallback(ev => { _otherLanguage = ev.newValue ?? "all"; _linesList?.RefreshItems(); });
            lineBar.Add(_otherPicker);
            right.Add(lineBar);

            _linesList = new ListView(_shownLines, 64, MakeLineRow, BindLineRow)
            {
                selectionType = SelectionType.None,
                showAlternatingRowBackgrounds = AlternatingRowBackground.None,
                virtualizationMethod = CollectionVirtualizationMethod.DynamicHeight,
            };
            _linesList.style.flexGrow = 1;
            right.Add(_linesList);
            body.Add(right);

            SetHitsShown(false);
        }

        private void SetHitsShown(bool hits)
        {
            _showHits = hits;
            if (Layer?.Q("docs-pane") is { } docs) { if (hits) BlurDescendant(docs); Ui.Show(docs, !hits); }
            if (Layer?.Q("hits-pane") is { } h) { if (!hits) BlurDescendant(h); Ui.Show(h, hits); }
            if (Layer?.Q<Button>("docs-tab") is { } d) EditorUi.StyleToggleButton(d, !hits);
            if (_hitsBtn != null) EditorUi.StyleToggleButton(_hitsBtn, hits);
        }

        private void RefreshOtherPicker()
        {
            if (_otherPicker == null) return;
            var choices = new List<string> { "all", "none" };
            choices.AddRange(OtherLanguages());
            _otherPicker.choices = choices;
            if (!choices.Contains(_otherLanguage)) _otherLanguage = "all";
            _otherPicker.SetValueWithoutNotify(_otherLanguage);
        }

        private void RefreshDocs()
        {
            _shownDocs.Clear();
            _shownDocs.AddRange(_state.FilterDocuments());
            _docsList?.Rebuild();
        }

        private void RefreshDocHeader()
        {
            var doc = _state.Current;
            if (doc == null) return;
            if (_docTitle != null) _docTitle.text = $"{doc.Kind} · {doc.Label}{(doc.Modified ? " *" : "")}";
            if (_docNote != null)
                _docNote.text = $"{doc.Path} · {doc.Lines.Count} lines · an edit applies {doc.Applies}"
                    + (doc.ReadOnly ? " · READ-ONLY: this file doesn't write back byte-exact, so it isn't edited here" : "")
                    + " · control codes show as tags: {01} new page, {0a:41} colour, {c:x} a name or value, {raw:xx} other bytes.";
            UpdateDirty();
        }

        private void RefreshLines()
        {
            _shownLines.Clear();
            _shownLines.AddRange(_state.FilterLines());
            _linesList?.Rebuild();
        }

        private void UpdateDirty()
        {
            if (_dirtyLabel == null) return;
            int n = _state.Current?.Draft.Count ?? 0;
            _dirtyLabel.text = n == 0 ? (_state.Current?.Modified == true ? "MODIFIED" : "ORIGINAL") : $"UNSAVED ({n})";
            _dirtyLabel.style.color = n > 0 ? EditorUi.TextGold : _state.Current?.Modified == true ? EditorUi.TextLit : EditorUi.TextDim;
        }

        private static VisualElement MakeDocRow()
        {
            var row = new VisualElement { style = { flexDirection = FlexDirection.Column, justifyContent = Justify.Center, paddingLeft = 8, paddingRight = 8, borderBottomWidth = 1, borderBottomColor = EditorUi.SubtleBorder } };
            var name = EditorUi.MakeLabel("", 13, EditorUi.TextCream, bold: true);
            name.name = "d-name";
            var sub = EditorUi.MakeLabel("", 11, EditorUi.TextSub);
            sub.name = "d-sub";
            sub.style.overflow = Overflow.Hidden;
            sub.style.textOverflow = TextOverflow.Ellipsis;
            row.Add(name);
            row.Add(sub);
            return row;
        }

        private void BindDocRow(VisualElement ve, int index)
        {
            if ((uint)index >= (uint)_shownDocs.Count) return;
            var d = _shownDocs[index];
            bool sel = _state.Current?.Id == d.Id;
            ve.style.backgroundColor = sel ? EditorUi.RowSelectedBg : d.Modified ? EditorUi.RowModBg : Color.clear;
            ve.Q<Label>("d-name").text = $"{d.Label}  ({d.Kind}, {d.Lines}){(d.Modified ? " *" : "")}{(d.ReadOnly ? " read-only" : "")}";
            ve.Q<Label>("d-sub").text = d.Preview;
        }

        private void BindHitRow(VisualElement ve, int index)
        {
            if ((uint)index >= (uint)_shownHits.Count) return;
            var h = _shownHits[index];
            ve.style.backgroundColor = Color.clear;
            ve.Q<Label>("d-name").text = $"{h.Document} · line {h.Key}";
            ve.Q<Label>("d-sub").text = h.Text;
        }

        private VisualElement MakeLineRow()
        {
            var row = new VisualElement { style = { flexDirection = FlexDirection.Row, paddingLeft = 6, paddingRight = 6, paddingTop = 4, paddingBottom = 4, borderBottomWidth = 1, borderBottomColor = EditorUi.SubtleBorder } };
            var key = EditorUi.MakeLabel("", 12, EditorUi.TextSub, bold: true);
            key.name = "l-key";
            key.style.width = 64;
            key.style.flexShrink = 0;
            row.Add(key);

            var mine = new VisualElement { style = { flexGrow = 1, flexBasis = 0, minWidth = 0, flexDirection = FlexDirection.Column, marginRight = 8 } };
            var tf = new TextField { multiline = true, name = "l-text" };
            EditorUi.StyleTextField(tf);
            tf.style.maxHeight = 160;
            tf.RegisterValueChangedCallback(ev =>
            {
                if (row.userData is TextLine line && _state.Current != null)
                {
                    _state.Current.SetDraft(line.Key, ev.newValue ?? "");
                    StyleLineRow(row, line);
                    UpdateDirty();
                }
            });
            mine.Add(tf);
            var orig = EditorUi.MakeLabel("", 11, EditorUi.TextGold);
            orig.name = "l-orig";
            orig.style.whiteSpace = WhiteSpace.Normal;
            mine.Add(orig);
            row.Add(mine);

            var others = EditorUi.MakeLabel("", 12, EditorUi.TextDim);
            others.name = "l-others";
            others.style.flexGrow = 1;
            others.style.flexBasis = 0;
            others.style.minWidth = 0;
            others.style.whiteSpace = WhiteSpace.Normal;
            row.Add(others);

            var rv = EditorUi.MakeButton("↺", () =>
            {
                if (row.userData is TextLine line && _state.Current != null)
                {
                    if (_state.Current.Draft.ContainsKey(line.Key) && !line.Modified) _state.Current.Draft.Remove(line.Key);
                    else if (line.Modified) { Revert(line.Key); return; }
                    _linesList?.RefreshItems();
                    UpdateDirty();
                }
            });
            rv.name = "l-revert";
            rv.tooltip = "Back to the archive's text";
            rv.style.width = 28;
            rv.style.marginLeft = 6;
            row.Add(rv);
            return row;
        }

        private void BindLineRow(VisualElement ve, int index)
        {
            if ((uint)index >= (uint)_shownLines.Count || _state.Current == null) return;
            var line = _shownLines[index];
            ve.userData = line;
            ve.Q<Label>("l-key").text = line.Key;
            var tf = ve.Q<TextField>("l-text");
            tf.SetValueWithoutNotify(_state.Current.Current(line));
            tf.isReadOnly = _state.Current.ReadOnly;
            ve.Q<Label>("l-others").text = OthersText(line);
            StyleLineRow(ve, line);
        }

        private void StyleLineRow(VisualElement row, TextLine line)
        {
            var doc = _state.Current;
            if (doc == null) return;
            bool changed = doc.IsChangedFromOriginal(line);
            bool drafted = doc.Draft.ContainsKey(line.Key);
            row.style.backgroundColor = drafted ? EditorUi.RowModBg : changed ? new Color(0.35f, 0.75f, 0.6f, 0.10f) : Color.clear;
            var orig = row.Q<Label>("l-orig");
            orig.text = changed ? "orig: " + (line.Original ?? "") : line.Lossy ? "(its readable form re-encodes differently: an edit rewrites its codes)" : "";
            Ui.Show(orig, orig.text.Length > 0);
            row.Q<Button>("l-revert").style.visibility = changed || drafted ? Visibility.Visible : Visibility.Hidden;
        }

        private string OthersText(TextLine line)
        {
            if (_otherLanguage == "none" || line.Others.Count == 0) return "";
            if (_otherLanguage != "all")
                return line.Others.TryGetValue(_otherLanguage, out var one) ? $"[{_otherLanguage}] {one}" : "";
            var sb = new StringBuilder();
            foreach (var kv in line.Others)
            {
                if (sb.Length > 0) sb.Append('\n');
                sb.Append('[').Append(kv.Key).Append("] ").Append(kv.Value);
            }
            return sb.ToString();
        }
    }
}
