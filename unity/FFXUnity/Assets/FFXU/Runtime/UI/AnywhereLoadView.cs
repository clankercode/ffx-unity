#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Threading.Tasks;
using FFXU.Runtime.Saves;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Runtime.UI
{
    // Shared save-screen presentation. The host owns the game's open/close handshake.
    //
    // Three uses: the game's Load screen (the title's Load), its Save screen (a save sphere), and the Esc menu's
    // Saves page (OpenMenu: "menu mode"). In menu mode the page has an action bar above the list (Quick save, Load
    // the latest quick save, when the game was last saved) and per-save actions below it (Load, Keep as a save,
    // Rename, Pin, Delete), and every key and pad press comes from the owner through Navigate: nothing on the page
    // takes UI Toolkit's focus, so one press never acts twice.
    internal sealed class AnywhereLoadView : VisualElement
    {
        private const int PageSize = 24, RowHeight = 68;
        private readonly Label _title;
        private readonly VisualElement _panel, _body;
        private readonly Image _picture = new() { scaleMode = ScaleMode.ScaleToFit };
        private readonly Label _details, _party;
        private Func<int, string>? _placeName;
        private Func<SavedPartyMember, string>? _decode;
        private SaveEntry? _shown;
        private readonly ListView _list = new() { fixedItemHeight = RowHeight, virtualizationMethod = CollectionVirtualizationMethod.FixedHeight };
        private readonly Label _status = new();
        private readonly Button _classic, _anywhere, _primary, _copy, _keep, _delete, _back;
        private readonly VisualElement _confirmation = new();
        private readonly Label _prompt = new();
        private readonly Button _cancel, _accept;
        private readonly Dictionary<int, SaveEntry> _entries = new();
        private readonly HashSet<int> _pages = new(), _loadedPages = new();
        private readonly List<int> _slots = new();
        private readonly List<SaveEntry> _quick = new();
        /// <summary>The list's rows after the "New save" row, newest first (lane B187, <see cref="SaveRules.NewestFirst"/>):
        /// <c>~q</c> for <see cref="_quick"/>[q], <c>i</c> for <see cref="_slots"/>[i].</summary>
        private readonly List<int> _order = new();
        private SaveLibrary? _library;
        private Func<SaveEntry, Texture2D?>? _thumbnail;
        private bool _book, _saving, _busy, _active, _externalBusy, _japanese;
        private int _generation;
        private Action? _confirm;
        internal event Action<SaveEntry>? Load;
        internal event Action<SaveEntry?>? Save;
        internal event Action? Closed;
        /// <summary>Slots found empty or short when the list was read: restored from their backups, or damaged.</summary>
        internal event Action<IReadOnlyList<SaveRepair>>? Repaired;
        internal bool Confirming => _confirm != null;

        // ---- Menu mode (the Esc menu's Saves page) ----
        private enum Zone { List, Bar, Actions }
        private readonly VisualElement _menuBar, _actionBar;
        private readonly Button _quickSave, _loadLatest, _keepAs, _rename;
        private readonly Label _lastSaved, _hint;
        private readonly TextField _name = new() { maxLength = SaveLibrary.MaxLabel, isDelayed = false };
        private readonly List<(Button Button, Action Press)> _barItems = new(), _actionItems = new();
        private bool _menu, _anywhereOn = true, _confirmAccept, _renaming;
        private string _loadReason = "", _saveReason = "", _afterReload = "";
        private Zone _zone;
        private int _zoneIndex;
        private SaveEntry? _latest;
        /// <summary>The page's Quick save button (menu mode).</summary>
        internal event Action? QuickSave;
        /// <summary>The load confirmation's text for a save (menu mode: it says whether the progress is kept).</summary>
        internal Func<SaveEntry, string>? LoadPrompt;
        internal bool MenuMode => _menu;
        /// <summary>The page's panel on screen (the Saves page's own toast is placed in its title row).</summary>
        internal Rect PanelBounds => _panel.worldBound;
        /// <summary>The rename box is open: letters belong to it, not to the page's controls.</summary>
        internal bool Renaming => _renaming;

        internal AnywhereLoadView()
        {
            name = "saves-layer";
            AddToClassList("ui-dimmer");
            var area = SafeArea.Create(this, SafeAreaRole.Menu); // lane B11 / B84
            area.style.justifyContent = Justify.Center;
            area.style.alignItems = Align.Center;
            _panel = Ui.Panel(area, "save-screen", 990);
            _panel.style.position = Position.Relative;
            _panel.style.maxHeight = Length.Percent(95);
            _title = Ui.Label(_panel, "ui-title");
            _title.style.fontSize = 26;
            _menuBar = Bar(); _menuBar.AddToClassList("save-menu-bar"); _panel.Add(_menuBar);
            Action quickSave = () => { if (Idle) QuickSave?.Invoke(); };
            Action loadLatest = () => { if (Idle && _latest != null) TryLoad(_latest); };
            _quickSave = ActionButton(_menuBar, "Quick save", quickSave);
            _loadLatest = ActionButton(_menuBar, "Load the latest quick save", loadLatest);
            _barItems.Add((_quickSave, quickSave));
            _barItems.Add((_loadLatest, loadLatest));
            _lastSaved = Ui.Label(_menuBar, "save-last");
            var books = Bar(); _panel.Add(books);
            _anywhere = ActionButton(books, "Anywhere", () => { if (_book) SwitchBook(false); });
            _classic = ActionButton(books, "Classic", () => { if (!_book) SwitchBook(true); });
            _classic.AddToClassList("save-tab"); _anywhere.AddToClassList("save-tab");
            _body = new VisualElement(); _body.AddToClassList("save-body"); _panel.Add(_body);
            _body.Add(_list); _list.AddToClassList("save-list");
            var details = new ScrollView(); details.AddToClassList("save-details"); _body.Add(details);
            // no key or pad moves this column: where a question shortens it, it clips rather than show a dead scroll bar
            details.verticalScrollerVisibility = ScrollerVisibility.Hidden;
            FfxuKeys.DisableFocusRecursive(details);
            _picture.AddToClassList("save-picture"); details.Add(_picture);
            _picture.style.display = DisplayStyle.None;
            _details = Ui.Label(details, "ui-copy");
            _party = Ui.Label(details, "ui-copy");
            _party.AddToClassList("save-party");
            _panel.RegisterCallback<GeometryChangedEvent>(e =>
                _body.EnableInClassList("save-body-narrow", e.newRect.width < 600));
            _list.style.flexShrink = 1;
            _list.focusable = true;
            _list.style.minHeight = 0;
            _list.makeItem = MakeRow;
            _list.bindItem = BindRow;
            _list.unbindItem = (element, _) => ((Row)element).Unbind();
            _list.destroyItem = element => ((Row)element).ClearPicture();
            _list.selectionChanged += _ =>
            {
                _list.Query<Row>().ForEach(row => row.SetSelected(_list.selectedIndex));
                if (_menu && _zone == Zone.Actions) SetZone(Zone.List, 0);
                UpdateActions();
            };
            _list.itemsChosen += _ => Submit();
            var actions = _actionBar = Bar(); _panel.Add(actions);
            Action load = () => { if (_menu) TryLoad(Entry(_list.selectedIndex)); else Submit(); };
            Action pin = () => ChangeManaged(false), delete = () => ChangeManaged(true);
            _primary = ActionButton(actions, "Load", load);
            _copy = ActionButton(actions, "Copy autosave to a new slot", Copy);
            _keepAs = ActionButton(actions, "Keep as a save", KeepSelected);
            _rename = ActionButton(actions, "Rename", RenameSelected);
            _keep = ActionButton(actions, "Pin", pin);
            _delete = ActionButton(actions, "Delete", delete);
            _back = ActionButton(actions, "Back", CloseOrCancel);
            _actionItems.Add((_primary, load));
            _actionItems.Add((_keepAs, KeepSelected));
            _actionItems.Add((_rename, RenameSelected));
            _actionItems.Add((_keep, pin));
            _actionItems.Add((_delete, delete));
            // one line is always kept for the status, so the list does not jump as messages come and go
            _panel.Add(_status); _status.AddToClassList("save-status");
            _panel.Add(_confirmation);
            _prompt.AddToClassList("save-prompt");
            _confirmation.Add(_prompt);
            _name.AddToClassList("save-name"); _confirmation.Add(_name);
            _name.style.display = DisplayStyle.None;
            FfxuKeys.SetInputFocusable(_name, false);
            var confirmActions = Bar(); _confirmation.Add(confirmActions);
            _cancel = ActionButton(confirmActions, "Cancel", Cancel);
            _accept = ActionButton(confirmActions, "Confirm", Accept);
            _confirmation.style.display = DisplayStyle.None;
            _hint = Ui.Label(_panel, "save-hint", KeyHints[0]);
            // The owner consumes Back independently of UI Toolkit focus.
            RegisterCallback<NavigationCancelEvent>(e => e.StopPropagation());
            // Moves come from Navigate (the game's controls, read by the owner), so UI Toolkit's own arrow and stick
            // navigation must not move the list a second step. Tab still moves between the buttons.
            RegisterCallback<NavigationMoveEvent>(e =>
            {
                if (e.direction is NavigationMoveEvent.Direction.Up or NavigationMoveEvent.Direction.Down
                    or NavigationMoveEvent.Direction.Left or NavigationMoveEvent.Direction.Right)
                    e.StopPropagation();
            }, TrickleDown.TrickleDown);
            // In menu mode the owner's Confirm is the only submit (the rename box takes Enter through the owner too).
            RegisterCallback<NavigationSubmitEvent>(e => { if (_menu) e.StopPropagation(); }, TrickleDown.TrickleDown);
            _list.RegisterCallback<KeyDownEvent>(e =>
            {
                if (e.keyCode is KeyCode.UpArrow or KeyCode.DownArrow or KeyCode.LeftArrow or KeyCode.RightArrow)
                    e.StopPropagation();
            }, TrickleDown.TrickleDown);
            FfxuKeys.DisableFocusRecursive(_list); // keeps the list's focus delegate: Enter and South still choose a row
            foreach (var button in this.Query<Button>().ToList()) button.focusable = false;
            style.display = DisplayStyle.None;
        }

        private static VisualElement Bar() => new() { style = { flexDirection = FlexDirection.Row, flexWrap = Wrap.Wrap } };
        private static Button ActionButton(VisualElement parent, string text, Action action)
        {
            var button = new Button(action) { text = text, style = { minHeight = 44 } };
            button.AddToClassList("ui-row");
            button.AddToClassList("save-button");
            parent.Add(button);
            return button;
        }

        internal void Open(SaveLibrary library, bool classic, bool saving, Func<int, string>? placeName = null,
            Func<SavedPartyMember, string>? decode = null, bool japanese = false)
        {
            _library = library;
            _thumbnail = null; _placeName = placeName; _decode = decode; _japanese = japanese;
            _saving = saving;
            _menu = false;
            Reveal();
            SwitchBook(classic);
        }

        /// <summary>The Esc menu's Saves page: the save list with its action bar and per-save actions.</summary>
        internal void OpenMenu(SaveLibrary library, bool classic, Func<int, string>? placeName = null,
            Func<SavedPartyMember, string>? decode = null, bool japanese = false)
        {
            _library = library;
            _thumbnail = null; _placeName = placeName; _decode = decode; _japanese = japanese;
            _saving = false;
            _menu = true;
            _zone = Zone.List; _zoneIndex = 0;
            Reveal();
            SwitchBook(classic);
        }

        // Synthetic fixtures use the same recycled rows without filesystem IO.
        internal void Present(IReadOnlyList<SaveEntry> rows, Func<SaveEntry, Texture2D?>? thumbnail = null, bool menu = false)
        {
            _library = null;
            _thumbnail = thumbnail;
            _saving = false;
            _book = false;
            _menu = menu;
            _zone = Zone.List; _zoneIndex = 0;
            ResetRows();
            Reveal();
            UpdateTabs();
            _quick.AddRange(rows);
            for (int q = 0; q < _quick.Count; q++) _order.Add(~q); // a fixture keeps the order it is given
            _latest = _quick.Find(entry => !entry.Stock);
            RefreshIndex();
        }

        private void Reveal()
        {
            _active = true;
            style.display = DisplayStyle.Flex;
            // The Esc menu's dim and blurred backdrop are already up behind the Saves page.
            style.backgroundColor = _menu ? new StyleColor(Color.clear) : new StyleColor(StyleKeyword.Null);
            _title.text = _menu ? "Saves" : _saving ? "Save game" : "Load a save";
            _primary.text = _saving ? "Save" : "Load";
            Show(_menuBar, _menu); Show(_hint, _menu);
            Show(_copy, !_saving && !_menu);
            Show(_keepAs, _menu); Show(_rename, _menu);
            // Menu mode: nothing takes UI Toolkit's focus (the owner sends every press); the rename box is the exception.
            _list.focusable = !_menu;
            foreach (var button in this.Query<Button>().ToList()) button.focusable = !_menu;
            _status.text = "";
        }

        private static void Show(VisualElement element, bool show)
        {
            var display = show ? DisplayStyle.Flex : DisplayStyle.None;
            if (element.style.display.value != display) element.style.display = display;
        }
        private static void Text(Button button, string text) { if (button.text != text) button.text = text; }

        /// <summary>Menu mode, every frame: why loading or saving is off here (empty: allowed), whether Anywhere saves
        /// are on (off hides Quick save and Keep as a save), and the "Last saved" line.</summary>
        internal void SetPlace(string loadReason, string saveReason, bool anywhereOn, string lastSaved)
        {
            if (_lastSaved.text != lastSaved) _lastSaved.text = lastSaved;
            if (loadReason == _loadReason && saveReason == _saveReason && anywhereOn == _anywhereOn) return;
            _loadReason = loadReason; _saveReason = saveReason; _anywhereOn = anywhereOn;
            UpdateActions();
        }

        private bool Idle => _active && !_externalBusy && !_busy && !Confirming;

        private async void SwitchBook(bool classic, int? select = null, string? selectQuick = null)
        {
            if (!_active || _externalBusy || _busy || Confirming || _library is not { } library) return;
            ResetRows();
            _book = classic;
            UpdateTabs();
            _status.text = "Finding saves…";
            int generation = _generation;
            bool menu = _menu, saving = _saving;
            try
            {
                // an empty or short slot gets its last good copy back before the list is made
                var data = await Task.Run(() => (Repairs: library.Repair(), Slots: library.IndexSlotsNewestFirstTimed(classic),
                    Quick: (menu || !classic) && !saving ? library.ReadManagedEntries() : null));
                if (data.Repairs.Count > 0) Repaired?.Invoke(data.Repairs);
                if (generation != _generation) return;
                foreach (var (slot, _) in data.Slots) _slots.Add(slot);
                if (data.Quick != null && !classic) _quick.AddRange(data.Quick);
                // one order for the whole book: quick saves and numbered saves mixed by when they were written
                _order.AddRange(SaveRules.NewestFirst(_quick, data.Slots));
                _latest = data.Quick is { Count: > 0 } ? data.Quick[0] : null;
                _status.text = _slots.Count + _quick.Count == 0 && !_saving ? "No saves in this book." : "";
                if (data.Repairs.Exists(repair => repair.Restored))
                    _status.text = SaveRepair.Describe(data.Repairs.FindAll(repair => repair.Restored));
                if (_afterReload.Length != 0) { _status.text = _afterReload; _afterReload = ""; }
                RefreshIndex(select, selectQuick);
            }
            catch (Exception e) { if (generation == _generation) _status.text = e.Message; }
        }

        /// <summary>Menu mode: shows the Anywhere book with one quick save highlighted (the one just made).</summary>
        internal void ShowQuick(string id, string status)
        {
            if (!Idle) return;
            _afterReload = status;
            SwitchBook(false, null, id);
        }

        private static readonly string[] KeyHints =
        {
            "[↑↓] Select a save    [←→] Book    [C / Enter] Actions    [X / Esc] Back",
            "[←→] Select    [C / Enter] Choose    [↑↓] Back to the list    [X / Esc] Back",
            "[←→] Select    [C / Enter] Choose    [X / Esc] Cancel",
            "[Enter] Rename    [Esc] Cancel",
        };
        private static readonly string[] PadHints =
        {
            "[D-pad] Select a save or book    [A] Actions    [B] Back",
            "[D-pad] Select    [A] Choose    [B] Back to the list",
            "[D-pad] Select    [A] Choose    [B] Cancel",
            "[A] Rename    [B] Cancel",
        };
        private bool _pad;
        /// <summary>Menu mode: whether the last press came from a pad (the hint line names its buttons).</summary>
        internal void SetPad(bool pad) { if (_pad != pad) { _pad = pad; Highlight(); } }

        /// <summary>Rows before the saves: the save screen's "New save".</summary>
        private int Head => _saving ? 1 : 0;
        /// <summary>The list row of a numbered save (its index in <see cref="_slots"/>), or -1.</summary>
        private int SlotRow(int slotIndex) { int at = slotIndex < 0 ? -1 : _order.IndexOf(slotIndex); return at < 0 ? -1 : Head + at; }
        /// <summary>The list row of a quick save (its index in <see cref="_quick"/>), or -1.</summary>
        private int QuickRow(int quickIndex) { int at = quickIndex < 0 ? -1 : _order.IndexOf(~quickIndex); return at < 0 ? -1 : Head + at; }
        private void RefreshIndex(int? select = null, string? selectQuick = null)
        {
            _list.itemsSource = new RowIndices(Head + _order.Count);
            int index = select.HasValue ? SlotRow(_slots.IndexOf(select.Value)) : -1;
            int quick = selectQuick != null ? QuickRow(_quick.FindIndex(entry => entry.Id == selectQuick)) : -1;
            _list.selectedIndex = quick >= 0 ? quick : index >= 0 ? index
                : _list.itemsSource.Count > 0 ? 0 : -1;
            if (_list.selectedIndex >= 0) _list.ScrollToItem(_list.selectedIndex);
            if (!_menu) _list.Focus();
            SetZone(Zone.List, 0);
            UpdateActions();
        }

        private void ResetRows()
        {
            ++_generation;
            _slots.Clear(); _quick.Clear(); _order.Clear(); _entries.Clear(); _pages.Clear(); _loadedPages.Clear();
            _latest = null;
            _list.itemsSource = null;
            Cancel();
        }

        /// <summary>What a list row shows: <c>~q</c> a quick save, <c>i</c> a numbered slot, or null for "New save" and
        /// rows outside the list.</summary>
        private int? RowAt(int index) => index < Head || index - Head >= _order.Count ? null : _order[index - Head];
        private SaveEntry? Entry(int index) => RowAt(index) is not { } row ? null
            : row < 0 ? _quick[~row]
            : _entries.TryGetValue(row, out var entry) ? entry : null;

        private static VisualElement MakeRow() => new Row();
        private void BindRow(VisualElement element, int index)
        {
            var row = (Row)element;
            row.Unbind();
            row.Index = index;
            row.SetSelected(_list.selectedIndex);
            var entry = Entry(index);
            if (_saving && index == 0) { row.Heading.text = "New save"; return; }
            if (entry == null)
            {
                if (RowAt(index) is not { } slotIndex || slotIndex < 0) return;
                row.Heading.text = _loadedPages.Contains(slotIndex / PageSize)
                    ? "Save unavailable" : $"Save {_slots[slotIndex]}";
                FetchPage(slotIndex / PageSize);
                return;
            }
            if (entry.Damaged)
            {
                row.Heading.text = SaveRules.RowHeading(entry, "");
                row.Subtitle.text = $"Cannot be loaded  ·  {SavedAt(entry)}";
                return;
            }
            row.Heading.text = SaveRules.RowHeading(entry, Location(entry));
            // a renamed numbered save (or a legacy quick save with no Q number) still says what it is
            string kind = SaveRules.RowKindPrefix(entry);
            row.Subtitle.text = $"{kind}{PlayTime(entry)}  ·  {SavedAt(entry)}{(entry is { Stock: false, Kept: true } ? "  ·  Pinned" : "")}";
            if (_thumbnail?.Invoke(entry) is { } image) row.Picture.image = image;
            else if (_library != null) FillRowPicture(row, entry);

        }

        private async void FillRowPicture(Row row, SaveEntry entry)
        {
            if (entry.Damaged) return;
            int binding = row.Binding;
            var bytes = await PictureBytes(entry);
            if (row.Binding == binding) row.Picture.image = DecodePicture(bytes);
        }

        private async Task<byte[]> PictureBytes(SaveEntry entry)
        {
            if (_library is not { } library) return Array.Empty<byte>();
            bool japanese = _japanese;
            try { return await Task.Run(() => library.ReadPicture(entry, japanese)); }
            catch (Exception) { return Array.Empty<byte>(); }
        }

        private static Texture2D? DecodePicture(byte[] bytes)
        {
            if (bytes.Length == 0) return null;
            var texture = new Texture2D(2, 2);
            if (ImageConversion.LoadImage(texture, bytes, true)) return texture;
            UnityEngine.Object.Destroy(texture);
            return null;
        }

        private async void FillSelectedPicture(SaveEntry entry)
        {
            int generation = _generation;
            var bytes = await PictureBytes(entry);
            if (generation != _generation || !ReferenceEquals(entry, _shown)) return;
            if (DecodePicture(bytes) is not { } image) return;
            if (_picture.image != null) UnityEngine.Object.Destroy(_picture.image);
            _picture.image = image;
            _picture.style.display = DisplayStyle.Flex;
        }

        private async void FetchPage(int page)
        {
            if (_library is not { } library || !_pages.Add(page)) return;
            int generation = _generation, start = page * PageSize;
            bool classic = _book;
            var slots = _slots.GetRange(start, Math.Min(PageSize, _slots.Count - start));
            try
            {
                var results = await Task.Run(() => library.ReadSlotPage(classic, slots, 0, slots.Count));
                if (generation != _generation) return;
                foreach (var entry in results)
                    if (int.TryParse(entry.Id, out int slot)) _entries[start + slots.IndexOf(slot)] = entry;
                _loadedPages.Add(page);
                _list.RefreshItems();
                UpdateActions();
            }
            catch (Exception e) { if (generation == _generation) _status.text = e.Message; }
        }

        internal void Submit()
        {
            if (_externalBusy || _busy || !_active) return;
            if (Confirming)
            {
                // Tab moves focus without the Left/Right choice. C follows whichever button has focus.
                bool accept = _confirmAccept;
                if (!_menu && _accept.focusController?.focusedElement == _cancel) accept = false;
                else if (!_menu && _accept.focusController?.focusedElement == _accept) accept = true;
                if (accept) Accept(); else Cancel();
                return;
            }
            var entry = Entry(_list.selectedIndex);
            if (_saving)
            {
                if (_list.selectedIndex == 0) Save?.Invoke(null);
                else if (entry != null && entry.Id != "0") Ask("Overwrite this save?", "Overwrite", () => Save?.Invoke(entry));
            }
            else TryLoad(entry);
        }

        private void TryLoad(SaveEntry? entry)
        {
            if (entry == null || !Idle) return;
            if (entry.Damaged) { _status.text = DamagedText + ". It cannot be loaded."; return; }
            if (_menu && _loadReason.Length != 0) { _status.text = SaveRules.Refusal("Loading", _loadReason); return; }
            string prompt = _menu && LoadPrompt != null ? LoadPrompt(entry)
                : entry.ShortName.Length != 0 ? $"Load {SaveRules.DisplayName(entry)}? Unsaved progress will be lost."
                : "Load this save? Unsaved progress will be lost.";
            Ask(prompt, "Load", () => Load?.Invoke(entry), acceptFirst: true);
        }

        internal const string DamagedText = "The file is empty or cut short, and there is no backup";
        /// <summary>Self-checks: whether the highlighted row is a damaged slot.</summary>
        internal bool SelectedDamaged => Entry(_list.selectedIndex) is { Damaged: true };
        internal string Status => _status.text;

        private void Copy()
        {
            if (!Idle || _library == null) return;
            KeepAs(new SaveEntry { id = "0", Stock = true, Classic = _book });
        }

        /// <summary>"Keep as a save": the highlighted autosave or quick save, copied to the next free numbered slot of
        /// its own book and highlighted there.</summary>
        private void KeepSelected()
        {
            if (!Idle || !_anywhereOn || !CanKeep(Entry(_list.selectedIndex))) return;
            KeepAs(Entry(_list.selectedIndex)!);
        }

        private static bool CanKeep(SaveEntry? entry) => entry is { Damaged: false } && (!entry.Stock || entry.Id == "0");
        private static void Apply(Button button, SaveRules.ActionState state, bool available)
        {
            Text(button, state.Text);
            Show(button, state.Shown);
            button.SetEnabled(state.Enabled && available);
        }

        private async void KeepAs(SaveEntry entry)
        {
            if (_library is not { } library) return;
            _busy = true; UpdateActions();
            int generation = _generation;
            try
            {
                var copy = await Task.Run(() => library.KeepAsSave(entry));
                if (generation != _generation) return;
                _busy = false;
                string sourceName = entry.ShortName.Length != 0 ? entry.ShortName + " " : "";
                _afterReload = $"Kept {sourceName}as {(copy.Classic ? "Classic" : "Anywhere")} save {copy.Id}.";
                SwitchBook(copy.Classic, int.Parse(copy.Id, CultureInfo.InvariantCulture));
            }
            catch (Exception e) { if (generation == _generation) { _busy = false; _status.text = e.Message; UpdateActions(); } }
        }

        private static bool CanRename(SaveEntry? entry) => entry is { Damaged: false } && (!entry.Stock || entry.Id != "0");
        private static bool CanDelete(SaveEntry? entry) => entry != null && (!entry.Stock || entry.Id != "0");

        private void RenameSelected()
        {
            if (!Idle || _library == null || Entry(_list.selectedIndex) is not { } entry || !CanRename(entry)) return;
            string target = SaveRules.DisplayName(entry);
            string done = entry.ShortName.Length != 0 ? $"Renamed {entry.ShortName}." : "Renamed.";
            Ask($"A new name for {target}:", "Rename", () =>
            {
                string name = _name.value; // read here, on the main thread: the write runs on a worker
                Write(entry, library => library.Rename(entry, name), done);
            });
            _renaming = true; Highlight();
            _name.SetValueWithoutNotify(entry.Stock && !entry.Named || entry.Label == SaveLibrary.QuickLabel ? "" : entry.Label);
            _name.style.display = DisplayStyle.Flex;
            FfxuKeys.SetInputFocusable(_name, true);
            // a moment later: the key that chose Rename (C) must not be typed into the box as its first letter
            _name.schedule.Execute(() => { if (_renaming) _name.Focus(); }).StartingIn(80);
        }
        /// <summary>Self-checks: what the rename box holds.</summary>
        internal void RenameForTest(string name) => _name.SetValueWithoutNotify(name);

        private void ChangeManaged(bool delete)
        {
            if (!Idle || _library == null || Entry(_list.selectedIndex) is not { } entry) return;
            if (delete)
            {
                if (!CanDelete(entry) || entry.Stock && !_menu) return;
                string target = SaveRules.DisplayName(entry);
                string deleted = entry.ShortName.Length != 0 ? $"Deleted {entry.ShortName}." : "Deleted.";
                if (entry.Stock) Ask($"Delete {target}? It is removed from the list.", "Delete save",
                    () => Write(entry, library => library.DeleteNumbered(entry), deleted));
                else Ask($"Delete {target}?", "Delete save", () => Write(entry, library => library.Delete(entry), deleted));
            }
            else if (!entry.Stock)
            {
                bool pin = !entry.Kept;
                if (!pin && !_menu) return;
                string tag = entry.ShortName.Length != 0 ? " " + entry.ShortName : "";
                Write(entry, library => library.SetKept(entry, pin),
                    pin ? $"Pinned{tag}: it no longer rotates." : $"Unpinned{tag}: it rotates with the other quick saves.");
            }
        }

        private async void Write(SaveEntry entry, Action<SaveLibrary> change, string done)
        {
            if (_library is not { } library) return;
            int generation = _generation;
            _busy = true; UpdateActions();
            try
            {
                await Task.Run(() => change(library));
                if (generation != _generation) return;
                _busy = false;
                _afterReload = done;
                if (entry.Stock) SwitchBook(_book, int.TryParse(entry.Id, NumberStyles.None, CultureInfo.InvariantCulture, out int slot) ? slot : null);
                else SwitchBook(_book, null, entry.Id);
            }
            catch (Exception e)
            {
                if (generation == _generation) { _busy = false; _status.text = e.Message; UpdateActions(); }
            }
        }

        private void UpdateActions()
        {
            var entry = Entry(_list.selectedIndex);
            ShowDetails(entry);
            bool idle = !_externalBusy && !_busy && !Confirming;
            UpdateTabs();
            bool managed = !_saving && idle && _library != null && entry is { Stock: false };
            if (_menu)
            {
                // the rules are SaveRules.Actions; file actions also need the library (a fixture has none)
                var rules = SaveRules.Actions(entry, _latest != null, _loadReason, _saveReason, _anywhereOn);
                bool files = idle && _library != null;
                Apply(_primary, rules.Load, idle);
                Apply(_keepAs, rules.Keep, files);
                Apply(_rename, rules.Rename, files);
                Apply(_keep, rules.Pin, files);
                Apply(_delete, rules.Delete, files);
                Apply(_quickSave, rules.QuickSave, idle);
                Apply(_loadLatest, rules.LoadLatest, idle);
                Highlight();
                return;
            }
            Text(_keep, entry is { Stock: false, Kept: true } ? "Pinned" : "Pin");
            _keep.SetEnabled(managed && entry is { Kept: false });
            _delete.SetEnabled(managed);
            _primary.SetEnabled(idle && (_saving ? _list.selectedIndex == 0 || entry is { Id: not "0" } : entry is { Damaged: false }));
            _copy.SetEnabled(idle && CanCopyAutosave(_slots, _entries));
        }

        /// <summary>Whether the book has a usable autosave (slot 0 can sit anywhere in <see cref="_slots"/> once
        /// slots are ordered newest first).</summary>
        internal static bool CanCopyAutosave(IReadOnlyList<int> slots, IReadOnlyDictionary<int, SaveEntry> entries)
        {
            int index = -1;
            for (int i = 0; i < slots.Count; i++) if (slots[i] == 0) { index = i; break; }
            return index >= 0 && (!entries.TryGetValue(index, out var entry) || entry is { Id: "0", Damaged: false });
        }

        /// <summary>Self-checks: shows a book and highlights one of its saves (a numbered slot by its number, or the
        /// newest quick save for an empty <paramref name="id"/>). False until that row is listed with its header read.</summary>
        internal bool SelectForTest(bool classic, bool stock, string id)
        {
            if (!_active || _externalBusy || _busy || Confirming || _library == null) return false;
            if (_book != classic) { SwitchBook(classic); return false; }
            if (_list.itemsSource == null) return false;
            int index;
            if (!stock)
            {
                index = QuickRow(id.Length == 0 ? (_quick.Count > 0 ? 0 : -1) : _quick.FindIndex(entry => entry.Id == id));
            }
            else
            {
                if (!int.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out int slot)) return false;
                int slotIndex = _slots.IndexOf(slot);
                if (slotIndex < 0) return false;
                if (!_entries.ContainsKey(slotIndex)) { FetchPage(slotIndex / PageSize); return false; }
                index = SlotRow(slotIndex);
            }
            if (index < 0) return false;
            _list.selectedIndex = index;
            _list.ScrollToItem(index);
            return Entry(index) != null;
        }

        // ---- Self-checks and tests: what the page shows ----
        internal SaveEntry? Selected => Entry(_list.selectedIndex);
        /// <summary>Self-checks (lane B187): each listed save in list order, as "Q-n", "Save n" or "Autosave", with
        /// when it was written (UTC ticks: a quick save's own time, a numbered slot's file time).</summary>
        internal List<(string Name, long Ticks)> RowsForTest(IReadOnlyList<(int Slot, long Ticks)> slotTimes)
        {
            var rows = new List<(string, long)>(_order.Count);
            foreach (int row in _order)
            {
                if (row < 0) { rows.Add((_quick[~row].ShortName, SaveLibrary.SavedTicks(_quick[~row]))); continue; }
                int slot = _slots[row];
                long ticks = 0;
                foreach (var t in slotTimes) if (t.Slot == slot) ticks = t.Ticks;
                rows.Add((slot == 0 ? "Autosave" : "Save " + slot.ToString(CultureInfo.InvariantCulture), ticks));
            }
            return rows;
        }
        internal bool Listed => _active && !_busy && !_externalBusy && _list.itemsSource != null;
        internal bool ClassicBook => _book;
        internal bool TabsEnabled => _anywhere.enabledSelf && _classic.enabledSelf;
        internal int QuickCount => _quick.Count;
        internal int SlotCount => _slots.Count;
        internal string Prompt => _prompt.text;
        /// <summary>The confirmation's selected button is the action (Load), not Cancel.</summary>
        internal bool ConfirmAccepts => _confirmAccept;
        internal string ConfirmVerb => _accept.text;
        internal string ZoneName => _zone.ToString();
        internal string LastSavedText => _lastSaved.text;
        /// <summary>A button by its place: 0 Load, 1 Keep as a save, 2 Rename, 3 Pin, 4 Delete, 5 Quick save, 6 Load the
        /// latest quick save: its text, whether it is shown, and whether it can be pressed.</summary>
        internal (string Text, bool Shown, bool Enabled) ButtonState(int which)
        {
            var button = which < 5 ? _actionItems[which].Button : _barItems[which - 5].Button;
            return (button.text, button.style.display.value != DisplayStyle.None, button.enabledSelf);
        }
        /// <summary>Presses a button as a click does (see <see cref="ButtonState"/> for the numbers).</summary>
        internal void PressForTest(int which)
        {
            var (button, press) = which < 5 ? _actionItems[which] : _barItems[which - 5];
            if (Usable(button)) press();
        }

        internal (int Pages, int Headers, int Rows, int Pictures) PagingCounts()
        {
            int rows = 0, pictures = 0;
            _list.Query<Row>().ForEach(row =>
            {
                if (row.Index < 0) return;
                ++rows;
                if (row.Picture.image != null) ++pictures;
            });
            return (_loadedPages.Count, _entries.Count, rows, pictures);
        }

        private void UpdateTabs()
        {
            _classic.EnableInClassList("save-tab-selected", _book);
            _anywhere.EnableInClassList("save-tab-selected", !_book);
            bool canSwitch = _library != null && !_externalBusy && !_busy && !Confirming;
            _classic.SetEnabled(canSwitch);
            _anywhere.SetEnabled(canSwitch);
            if (_saving) _title.text = _book ? "Save game · Classic book" : "Save game · Anywhere book";
        }

        private string Location(SaveEntry entry)
        {
            int? place = entry.Header?.Place;
            if (!place.HasValue) return "Unknown location";
            var name = _placeName?.Invoke(place.Value);
            return string.IsNullOrWhiteSpace(name) ? $"Location {place}" : name;
        }

        /// <summary>"Anywhere quick save Q-23", "Classic autosave", "Anywhere save 2".</summary>
        private static string Kind(SaveEntry entry) => SaveRules.DetailKind(entry);

        private static string SavedAt(SaveEntry entry) => DateTimeOffset.TryParse(entry.saved, CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal, out var date) ? date.LocalDateTime.ToString("g") : "Unknown date";

        private static string PlayTime(SaveEntry entry) => entry.Header is { } h
            ? $"{h.PlaySeconds / 3600:D2}:{h.PlaySeconds / 60 % 60:D2}:{h.PlaySeconds % 60:D2}" : "—";

        private async void ShowDetails(SaveEntry? entry)
        {
            if (ReferenceEquals(entry, _shown)) return;
            _shown = entry;
            if (_picture.image != null) UnityEngine.Object.Destroy(_picture.image);
            _picture.image = null;
            _picture.style.display = DisplayStyle.None;
            _party.text = "";
            if (entry == null) { _details.text = ""; return; }
            if (entry.Damaged)
            {
                _details.text = $"{SaveRules.DisplayName(entry)}\n{(entry.Classic ? "Classic" : "Anywhere")} · {SavedAt(entry)}\n{DamagedText}."
                    + (entry.Id == "0" ? "\nThe game writes a new autosave when you enter the next area." : "\nSaving over it replaces it.");
                return;
            }
            if (_thumbnail?.Invoke(entry) is { } image)
            {
                _picture.image = image;
                _picture.style.display = DisplayStyle.Flex;
            }
            _details.text = $"{Location(entry)}\n{Kind(entry)} · {SavedAt(entry)}\nPlay time: {PlayTime(entry)}    Gil: {entry.Header?.Gil.ToString("N0") ?? "—"}";
            if (!entry.Classic) _details.text += "\nLoads at the room’s entrance.";
            if (_library is not { } library) return;
            FillSelectedPicture(entry);
            int generation = _generation;
            try
            {
                var party = await Task.Run(() => library.ReadParty(entry));
                if (generation != _generation || !ReferenceEquals(entry, _shown)) return;
                var lines = new List<string>(party.Count);
                foreach (var member in party)
                {
                    var name = _decode?.Invoke(member);
                    if (string.IsNullOrEmpty(name)) name = $"Party member {member.Id + 1}";
                    lines.Add($"{name}   S.Lv {member.SphereLevels}   HP {member.Hp:N0}/{member.MaxHp:N0}");
                }
                _party.text = string.Join("\n", lines);
            }
            catch (Exception e)
            {
                if (generation == _generation && ReferenceEquals(entry, _shown)) _party.text = $"Party details unavailable: {e.Message}";
            }
        }

        private void Ask(string text, string verb, Action action, bool acceptFirst = false)
        {
            _confirm = action; _prompt.text = text; _accept.text = verb;
            // A load starts on Load, on keyboard, mouse and pad. Delete, overwrite and rename stay on Cancel.
            _confirmAccept = acceptFirst;
            _confirmation.style.display = DisplayStyle.Flex;
            // on the Saves page the question takes the place of the save's actions and the status line
            if (_menu) { Show(_actionBar, false); Show(_status, false); }
            _list.SetEnabled(false); UpdateActions();
            if (!_menu) (_confirmAccept ? _accept : _cancel).Focus();
            // A click on the selected button does what it says. The list's own double-click never reaches these.
            _cancel.clickable = new Clickable(Cancel);
            _accept.clickable = new Clickable(Accept);
            Highlight();
        }
        internal void Accept() { var action = _confirm; Cancel(); action?.Invoke(); }
        internal void Cancel()
        {
            bool wasConfirming = Confirming;
            _confirm = null;
            _confirmation.style.display = DisplayStyle.None;
            _cancel.clickable = null;
            _accept.clickable = null;
            if (_renaming) { _renaming = false; _name.style.display = DisplayStyle.None; FfxuKeys.SetInputFocusable(_name, false); }
            Show(_actionBar, true); Show(_status, true);
            _list.SetEnabled(true);
            UpdateActions();
            if (wasConfirming && !_menu) _list.Focus();
        }
        internal void Operation(bool busy, string? status = null)
        {
            _externalBusy = busy;
            if (status != null) _status.text = status;
            // Lane B140: a view that is down has no actions to refresh (1.6-1.7 ms on every quick save's toast, the
            // frame's largest cost after the picture); it refreshes them when it comes up (Open, OpenMenu)
            if (_active) UpdateActions();
        }

        /// <summary>The game's controls on this screen (the owner, 2026-12-04: "I would like to be able to press 'c'
        /// (confirm)"): Up and Down move through the saves, Left and Right switch the book, Confirm
        /// chooses (the highlighted save, or "New save"), and a confirmation takes Left/Right to pick Cancel or the
        /// action. Back stays with the caller. Called once a frame by the screen's owner with that frame's presses.
        /// In menu mode (the Esc menu's Saves page) Up from the first save reaches the action bar, and Confirm on a
        /// save reaches its actions; Left and Right pick one there, Confirm presses it.</summary>
        internal void Navigate(bool up, bool down, bool left, bool right, bool confirm)
        {
            if (!_active || _externalBusy || _busy) return;
            if (Confirming)
            {
                if (_renaming) return; // the owner sends Enter as Accept and Escape as Cancel
                if (left || right)
                {
                    _confirmAccept = right;
                    if (!_menu) (_confirmAccept ? _accept : _cancel).Focus();
                    Highlight();
                }
                else if (confirm) Submit();
                return;
            }
            if (_menu && _zone != Zone.List) { NavigateZone(up, down, left, right, confirm); return; }
            int count = _list.itemsSource?.Count ?? 0;
            if (_menu && up && (count == 0 || _list.selectedIndex <= 0))
            {
                int first = Step(_barItems, -1, 1);
                if (first >= 0) SetZone(Zone.Bar, first);
            }
            else if ((up || down) && count > 0)
            {
                int index = _list.selectedIndex < 0 ? 0 : Math.Clamp(_list.selectedIndex + (down ? 1 : -1), 0, count - 1);
                if (index != _list.selectedIndex) { _list.selectedIndex = index; _list.ScrollToItem(index); }
                if (!_menu) _list.Focus();
            }
            // lane B187: the save screen switches books too, so a sphere can save to either book after any load
            // Left: the Anywhere tab, Right: the Classic tab (their order on screen); only a change reads the list again
            else if (left != right && _book != right) SwitchBook(right);
            else if (confirm && _menu)
            {
                if (Entry(_list.selectedIndex) == null) return;
                int first = Step(_actionItems, -1, 1);
                if (first >= 0) SetZone(Zone.Actions, first);
            }
            else if (confirm && _list.selectedIndex >= 0) Submit();
        }

        private void NavigateZone(bool up, bool down, bool left, bool right, bool confirm)
        {
            var items = _zone == Zone.Bar ? _barItems : _actionItems;
            if (!Usable(items[_zoneIndex].Button))
            {
                int next = Step(items, -1, 1);
                if (next < 0) { SetZone(Zone.List, 0); return; }
                SetZone(_zone, next);
            }
            if (left || right)
            {
                int next = Step(items, _zoneIndex, right ? 1 : -1);
                if (next >= 0) SetZone(_zone, next);
            }
            else if (_zone == Zone.Bar ? down : up) SetZone(Zone.List, 0);
            else if (confirm) items[_zoneIndex].Press();
        }

        private static bool Usable(Button button) => button.enabledSelf && button.style.display.value != DisplayStyle.None;
        /// <summary>The next usable button from <paramref name="from"/> (-1: the first), or -1 when there is none.</summary>
        private static int Step(List<(Button Button, Action Press)> items, int from, int direction)
        {
            for (int i = from + direction; i >= 0 && i < items.Count; i += direction)
                if (Usable(items[i].Button)) return i;
            return -1;
        }

        private void SetZone(Zone zone, int index)
        {
            _zone = _menu ? zone : Zone.List; _zoneIndex = index;
            Highlight();
        }

        private void Highlight()
        {
            for (int i = 0; i < _barItems.Count; i++)
                _barItems[i].Button.EnableInClassList("save-button-selected", _menu && !Confirming && _zone == Zone.Bar && i == _zoneIndex);
            for (int i = 0; i < _actionItems.Count; i++)
                _actionItems[i].Button.EnableInClassList("save-button-selected", _menu && !Confirming && _zone == Zone.Actions && i == _zoneIndex);
            _cancel.EnableInClassList("save-button-selected", Confirming && !_renaming && !_confirmAccept);
            _accept.EnableInClassList("save-button-selected", Confirming && !_renaming && _confirmAccept);
            string hint = (_pad ? PadHints : KeyHints)[_renaming ? 3 : Confirming ? 2 : _zone == Zone.List ? 0 : 1];
            if (_hint.text != hint) _hint.text = hint;
        }

        /// <summary>The Back button: a confirmation is cancelled, otherwise the screen closes.</summary>
        private void CloseOrCancel()
        {
            if (Confirming) Cancel();
            else if (!_externalBusy && !_busy) { if (Closed == null) Hide(); else Closed(); }
        }

        internal void GoBack()
        {
            if (Confirming) Cancel();
            else if (_menu && _zone != Zone.List) SetZone(Zone.List, 0);
            else if (!_externalBusy && !_busy) { if (Closed == null) Hide(); else Closed(); }
        }
        internal void Hide()
        {
            _active = false; _busy = false; _externalBusy = false; ResetRows();
            _afterReload = "";
            if (panel?.focusController?.focusedElement is VisualElement focused && (focused == this || Contains(focused)))
                focused.Blur();
            _list.focusable = false;
            FfxuKeys.SetInputFocusable(_name, false);
            foreach (var button in this.Query<Button>().ToList()) button.focusable = false;
            style.display = DisplayStyle.None;
        }

        private sealed class Row : VisualElement
        {
            internal readonly Image Picture = new() { scaleMode = ScaleMode.ScaleToFit };
            internal readonly Label Heading, Subtitle;
            internal int Index = -1;
            internal int Binding;
            internal Row()
            {
                AddToClassList("ui-row");
                AddToClassList("save-row");
                style.height = RowHeight - 2;
                Picture.style.width = 96; Picture.style.height = 54; Picture.style.flexShrink = 0;
                Add(Picture);
                var text = new VisualElement { pickingMode = PickingMode.Ignore };
                text.AddToClassList("save-row-text");
                Add(text);
                Heading = Ui.Label(text, "save-row-heading");
                Subtitle = Ui.Label(text, "save-row-subtitle");
            }
            internal void SetSelected(int selected) => EnableInClassList("save-row-selected", Index >= 0 && Index == selected);
            internal void Unbind()
            {
                Index = -1;
                SetSelected(-1);
                ClearPicture();
                Heading.text = Subtitle.text = "";
            }
            internal void ClearPicture()
            {
                ++Binding;
                if (Picture.image is Texture2D image) UnityEngine.Object.Destroy(image);
                Picture.image = null;
            }
        }

        // ListView needs IList; rows use indices, not one allocated object per slot.
        private sealed class RowIndices : IList
        {
            public int Count { get; }
            internal RowIndices(int count) => Count = count;
            public object this[int index] { get => index; set => throw new NotSupportedException(); }
            public bool IsFixedSize => true;
            public bool IsReadOnly => true;
            public bool IsSynchronized => false;
            public object SyncRoot => this;
            public int IndexOf(object value) => value is int i && i >= 0 && i < Count ? i : -1;
            public bool Contains(object value) => IndexOf(value) >= 0;
            public void CopyTo(Array array, int index) { for (int i = 0; i < Count; ++i) array.SetValue(i, index + i); }
            public IEnumerator GetEnumerator() { for (int i = 0; i < Count; ++i) yield return i; }
            public int Add(object value) => throw new NotSupportedException();
            public void Clear() => throw new NotSupportedException();
            public void Insert(int index, object value) => throw new NotSupportedException();
            public void Remove(object value) => throw new NotSupportedException();
            public void RemoveAt(int index) => throw new NotSupportedException();
        }
    }
}
