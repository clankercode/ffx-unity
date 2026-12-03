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
        private readonly Button _classic, _anywhere, _primary, _copy, _keep, _delete;
        private readonly VisualElement _confirmation = new();
        private readonly Label _prompt = new();
        private readonly Button _cancel, _accept;
        private readonly Dictionary<int, SaveEntry> _entries = new();
        private readonly HashSet<int> _pages = new(), _loadedPages = new();
        private readonly List<int> _slots = new();
        private readonly List<SaveEntry> _quick = new();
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

        internal AnywhereLoadView()
        {
            AddToClassList("ui-dimmer");
            style.justifyContent = Justify.Center;
            style.alignItems = Align.Center;
            _panel = Ui.Panel(this, "save-screen", 990);
            _panel.style.position = Position.Relative;
            _panel.style.maxHeight = Length.Percent(95);
            _title = Ui.Label(_panel, "ui-title");
            _title.style.fontSize = 26;
            var books = Bar(); _panel.Add(books);
            _anywhere = ActionButton(books, "Anywhere", () => SwitchBook(false));
            _classic = ActionButton(books, "Classic", () => SwitchBook(true));
            _classic.AddToClassList("save-tab"); _anywhere.AddToClassList("save-tab");
            _body = new VisualElement(); _body.AddToClassList("save-body"); _panel.Add(_body);
            _body.Add(_list); _list.AddToClassList("save-list");
            var details = new ScrollView(); details.AddToClassList("save-details"); _body.Add(details);
            _picture.AddToClassList("save-picture"); details.Add(_picture);
            _picture.style.display = DisplayStyle.None;
            _details = Ui.Label(details, "ui-copy");
            _party = Ui.Label(details, "ui-copy");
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
                UpdateActions();
            };
            _list.itemsChosen += _ => Submit();
            var actions = Bar(); _panel.Add(actions);
            _primary = ActionButton(actions, "Load", Submit);
            _copy = ActionButton(actions, "Copy autosave to a new slot", Copy);
            _keep = ActionButton(actions, "Protect from rotation", () => ChangeManaged(false));
            _delete = ActionButton(actions, "Delete", () => ChangeManaged(true));
            ActionButton(actions, "Back", GoBack);
            _panel.Add(_status);
            _status.style.whiteSpace = WhiteSpace.Normal;
            _panel.Add(_confirmation);
            _prompt.style.whiteSpace = WhiteSpace.Normal;
            _confirmation.Add(_prompt);
            var confirmActions = Bar(); _confirmation.Add(confirmActions);
            _cancel = ActionButton(confirmActions, "Cancel", Cancel);
            _accept = ActionButton(confirmActions, "Confirm", Accept);
            _confirmation.style.display = DisplayStyle.None;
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
            _list.RegisterCallback<KeyDownEvent>(e =>
            {
                if (e.keyCode is KeyCode.UpArrow or KeyCode.DownArrow or KeyCode.LeftArrow or KeyCode.RightArrow)
                    e.StopPropagation();
            }, TrickleDown.TrickleDown);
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
            Reveal();
            SwitchBook(classic);
        }

        // Synthetic fixtures use the same recycled rows without filesystem IO.
        internal void Present(IReadOnlyList<SaveEntry> rows, Func<SaveEntry, Texture2D?>? thumbnail = null)
        {
            _library = null;
            _thumbnail = thumbnail;
            _saving = false;
            _book = false;
            ResetRows();
            Reveal();
            UpdateTabs();
            _quick.AddRange(rows);
            RefreshIndex();
        }

        private void Reveal()
        {
            _active = true;
            style.display = DisplayStyle.Flex;
            _title.text = _saving ? "Save game" : "Load a save";
            _primary.text = _saving ? "Save" : "Load";
            _copy.style.display = _saving ? DisplayStyle.None : DisplayStyle.Flex;
            _status.text = "";
        }

        private async void SwitchBook(bool classic, int? select = null)
        {
            if (!_active || _externalBusy || _busy || Confirming || _library is not { } library) return;
            ResetRows();
            _book = classic;
            UpdateTabs();
            _status.text = "Finding saves…";
            int generation = _generation;
            try
            {
                // an empty or short slot gets its last good copy back before the list is made
                var data = await Task.Run(() => (Repairs: library.Repair(), Slots: library.IndexSlotsNewestFirst(classic),
                    Quick: !classic && !_saving ? library.ReadManagedEntries() : null));
                if (data.Repairs.Count > 0) Repaired?.Invoke(data.Repairs);
                if (generation != _generation) return;
                _slots.AddRange(data.Slots);
                if (data.Quick != null) _quick.AddRange(data.Quick);
                _status.text = _slots.Count + _quick.Count == 0 && !_saving ? "No saves in this book." : "";
                if (data.Repairs.Exists(repair => repair.Restored))
                    _status.text = SaveRepair.Describe(data.Repairs.FindAll(repair => repair.Restored));
                RefreshIndex(select);
            }
            catch (Exception e) { if (generation == _generation) _status.text = e.Message; }
        }

        private int Prefix => _quick.Count + (_saving ? 1 : 0);
        private void RefreshIndex(int? select = null)
        {
            _list.itemsSource = new RowIndices(Prefix + _slots.Count);
            int index = select.HasValue ? _slots.IndexOf(select.Value) : -1;
            _list.selectedIndex = index >= 0 ? Prefix + index : _list.itemsSource.Count > 0 ? 0 : -1;
            if (_list.selectedIndex >= 0) _list.ScrollToItem(_list.selectedIndex);
            _list.Focus();
            UpdateActions();
        }

        private void ResetRows()
        {
            ++_generation;
            _slots.Clear(); _quick.Clear(); _entries.Clear(); _pages.Clear(); _loadedPages.Clear();
            _list.itemsSource = null;
            Cancel();
        }

        private SaveEntry? Entry(int index) => index < 0 ? null
            : index < Prefix ? (_saving && index == 0 ? null : _quick[index - (_saving ? 1 : 0)])
            : _entries.TryGetValue(index - Prefix, out var entry) ? entry : null;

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
                int slotIndex = index - Prefix;
                row.Heading.text = _loadedPages.Contains(slotIndex / PageSize)
                    ? "Save unavailable" : $"Save {_slots[slotIndex]}";
                FetchPage(slotIndex / PageSize);
                return;
            }
            if (entry.Damaged)
            {
                row.Heading.text = $"{entry.Label}  ·  Damaged";
                row.Subtitle.text = $"Cannot be loaded  ·  {SavedAt(entry)}";
                return;
            }
            row.Heading.text = $"{entry.Label}  ·  {Location(entry)}";
            row.Subtitle.text = $"{PlayTime(entry)}  ·  {SavedAt(entry)}";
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
            if (Confirming) { if (_accept.focusController?.focusedElement == _accept) Accept(); else Cancel(); return; }
            var entry = Entry(_list.selectedIndex);
            if (_saving)
            {
                if (_list.selectedIndex == 0) Save?.Invoke(null);
                else if (entry != null && entry.Id != "0") Ask("Overwrite this save?", "Overwrite", () => Save?.Invoke(entry));
            }
            else if (entry is { Damaged: true }) _status.text = DamagedText + ". It cannot be loaded.";
            else if (entry != null) Ask("Load this save? Unsaved progress will be lost.", "Load save", () => Load?.Invoke(entry));
        }

        internal const string DamagedText = "The file is empty or cut short, and there is no backup";
        /// <summary>Self-checks: whether the highlighted row is a damaged slot.</summary>
        internal bool SelectedDamaged => Entry(_list.selectedIndex) is { Damaged: true };
        internal string Status => _status.text;

        private async void Copy()
        {
            if (_externalBusy || _busy || _library is not { } library) return;
            _busy = true; UpdateActions();
            int generation = _generation;
            try
            {
                var copy = await Task.Run(() => library.CopyAutosave(_book));
                if (generation != _generation) return;
                _busy = false;
                SwitchBook(copy.Classic, int.Parse(copy.Id));
            }
            catch (Exception e) { if (generation == _generation) { _busy = false; _status.text = e.Message; UpdateActions(); } }
        }

        private void ChangeManaged(bool delete)
        {
            if (_externalBusy || _busy || Confirming || Entry(_list.selectedIndex) is not { Stock: false } entry || _library == null) return;
            if (delete) Ask("Delete this save?", "Delete save", () => WriteManaged(entry, true));
            else WriteManaged(entry, false);
        }

        private async void WriteManaged(SaveEntry entry, bool delete)
        {
            if (_library is not { } library) return;
            int generation = _generation;
            _busy = true; UpdateActions();
            try
            {
                await Task.Run(() => { if (delete) library.Delete(entry); else library.Keep(entry, entry.Label); });
                if (generation != _generation) return;
                _busy = false;
                SwitchBook(_book);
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
            bool managed = !_saving && !_externalBusy && !_busy && !Confirming && _library != null && entry is { Stock: false };
            _keep.SetEnabled(managed && entry is { Kept: false });
            _delete.SetEnabled(managed);
            _primary.SetEnabled(!_externalBusy && !_busy && !Confirming && (_saving ? _list.selectedIndex == 0 || entry is { Id: not "0" } : entry is { Damaged: false }));
            _copy.SetEnabled(!_externalBusy && !_busy && !Confirming && _entries.TryGetValue(0, out var first) && first.Id == "0");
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
                index = id.Length == 0 ? (_quick.Count > 0 ? 0 : -1) : _quick.FindIndex(entry => entry.Id == id);
                if (index >= 0 && _saving) ++index;
            }
            else
            {
                if (!int.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out int slot)) return false;
                index = _slots.IndexOf(slot);
                if (index < 0) return false;
                if (!_entries.ContainsKey(index)) { FetchPage(index / PageSize); return false; }
                index += Prefix;
            }
            if (index < 0) return false;
            _list.selectedIndex = index;
            _list.ScrollToItem(index);
            return Entry(index) != null;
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
            _classic.SetEnabled(!_saving && _library != null);
            _anywhere.SetEnabled(!_saving && _library != null);
        }

        private string Location(SaveEntry entry)
        {
            int? place = entry.Header?.Place;
            if (!place.HasValue) return "Unknown location";
            var name = _placeName?.Invoke(place.Value);
            return string.IsNullOrWhiteSpace(name) ? $"Location {place}" : name;
        }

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
                _details.text = $"{entry.Label}\n{(entry.Classic ? "Classic" : "Anywhere")} · {SavedAt(entry)}\n{DamagedText}."
                    + (entry.Id == "0" ? "\nThe game writes a new autosave when you enter the next area." : "\nSaving over it replaces it.");
                return;
            }
            if (_thumbnail?.Invoke(entry) is { } image)
            {
                _picture.image = image;
                _picture.style.display = DisplayStyle.Flex;
            }
            _details.text = $"{Location(entry)}\n{(entry.Classic ? "Classic" : "Anywhere")} · {SavedAt(entry)}\nPlay time: {PlayTime(entry)}    Gil: {entry.Header?.Gil.ToString("N0") ?? "—"}";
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

        private void Ask(string text, string verb, Action action)
        {
            _confirm = action; _prompt.text = text; _accept.text = verb;
            _confirmation.style.display = DisplayStyle.Flex;
            _list.SetEnabled(false); UpdateActions();
            _cancel.Focus();
        }
        internal void Accept() { var action = _confirm; Cancel(); action?.Invoke(); }
        internal void Cancel()
        {
            bool wasConfirming = Confirming;
            _confirm = null;
            _confirmation.style.display = DisplayStyle.None;
            _list.SetEnabled(true);
            UpdateActions();
            if (wasConfirming) _list.Focus();
        }
        internal void Operation(bool busy, string? status = null)
        {
            _externalBusy = busy;
            if (status != null) _status.text = status;
            UpdateActions();
        }

        /// <summary>The game's controls on this screen (the owner, 2026-12-04: "I would like to be able to press 'c'
        /// (confirm)"): Up and Down move through the saves, Left and Right switch the book (loading only), Confirm
        /// chooses (the highlighted save, or "New save"), and a confirmation takes Left/Right to pick Cancel or the
        /// action. Back stays with the caller. Called once a frame by the screen's owner with that frame's presses.</summary>
        internal void Navigate(bool up, bool down, bool left, bool right, bool confirm)
        {
            if (!_active || _externalBusy || _busy) return;
            if (Confirming)
            {
                if (left) _cancel.Focus();
                else if (right) _accept.Focus();
                else if (confirm) Submit();
                return;
            }
            int count = _list.itemsSource?.Count ?? 0;
            if ((up || down) && count > 0)
            {
                int index = _list.selectedIndex < 0 ? 0 : Math.Clamp(_list.selectedIndex + (down ? 1 : -1), 0, count - 1);
                if (index != _list.selectedIndex) { _list.selectedIndex = index; _list.ScrollToItem(index); }
                _list.Focus();
            }
            else if ((left || right) && !_saving && _book != left) SwitchBook(left ? false : true);
            else if (confirm && _list.selectedIndex >= 0) Submit();
        }

        internal void GoBack()
        {
            if (Confirming) Cancel();
            else if (!_externalBusy && !_busy) { if (Closed == null) Hide(); else Closed(); }
        }
        internal void Hide()
        {
            _active = false; _busy = false; _externalBusy = false; ResetRows();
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
