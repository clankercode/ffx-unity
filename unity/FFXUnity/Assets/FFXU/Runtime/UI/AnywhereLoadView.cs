#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Threading.Tasks;
using FFXU.Runtime.Saves;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Runtime.UI
{
    // Shared save-screen presentation. The host owns the game's open/close handshake.
    internal sealed class AnywhereLoadView : VisualElement
    {
        private const int PageSize = 24;
        private readonly Label _title = new() { style = { fontSize = 26 } };
        private readonly ListView _list = new() { fixedItemHeight = 62, virtualizationMethod = CollectionVirtualizationMethod.FixedHeight };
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
        private bool _book, _saving, _busy, _active;
        private int _generation;
        private Action? _confirm;
        internal event Action<SaveEntry>? Load;
        internal event Action<SaveEntry?>? Save;
        internal event Action? Closed;
        internal bool Confirming => _confirm != null;

        internal AnywhereLoadView()
        {
            Add(_title);
            var books = Bar(); Add(books);
            _anywhere = ActionButton(books, "Anywhere", () => SwitchBook(false));
            _classic = ActionButton(books, "Classic", () => SwitchBook(true));
            Add(_list);
            _list.style.height = 360;
            _list.style.flexShrink = 1;
            _list.style.minHeight = 0;
            _list.makeItem = MakeRow;
            _list.bindItem = BindRow;
            _list.unbindItem = (element, _) => ((Row)element).ClearPicture();
            _list.destroyItem = element => ((Row)element).ClearPicture();
            _list.selectionChanged += _ => UpdateActions();
            _list.itemsChosen += _ => Submit();
            var actions = Bar(); Add(actions);
            _primary = ActionButton(actions, "Load", Submit);
            _copy = ActionButton(actions, "Copy autosave to a new slot", Copy);
            _keep = ActionButton(actions, "Keep", () => ChangeManaged(false));
            _delete = ActionButton(actions, "Delete", () => ChangeManaged(true));
            ActionButton(actions, "Back", GoBack);
            Add(_status);
            _status.style.whiteSpace = WhiteSpace.Normal;
            Add(_confirmation);
            _prompt.style.whiteSpace = WhiteSpace.Normal;
            _confirmation.Add(_prompt);
            var confirmActions = Bar(); _confirmation.Add(confirmActions);
            _cancel = ActionButton(confirmActions, "Cancel", Cancel);
            _accept = ActionButton(confirmActions, "Confirm", Accept);
            _confirmation.style.display = DisplayStyle.None;
            RegisterCallback<NavigationCancelEvent>(e => { GoBack(); e.StopPropagation(); });
            RegisterCallback<KeyDownEvent>(e => { if (e.keyCode == KeyCode.Escape) { GoBack(); e.StopPropagation(); } });
            style.display = DisplayStyle.None;
        }

        private static VisualElement Bar() => new() { style = { flexDirection = FlexDirection.Row, flexWrap = Wrap.Wrap } };
        private static Button ActionButton(VisualElement parent, string text, Action action)
        {
            var button = new Button(action) { text = text, style = { minHeight = 44 } };
            parent.Add(button);
            return button;
        }

        internal void Open(SaveLibrary library, bool classic, bool saving)
        {
            _library = library;
            _thumbnail = null;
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
            _classic.SetEnabled(false); _anywhere.SetEnabled(false);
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
            if (!_active || _busy || Confirming || _library is not { } library) return;
            ResetRows();
            _book = classic;
            _classic.SetEnabled(!_saving && !classic);
            _anywhere.SetEnabled(!_saving && classic);
            _status.text = "Finding saves…";
            int generation = _generation;
            try
            {
                var data = await Task.Run(() => (Slots: library.IndexSlots(classic),
                    Quick: !classic && !_saving ? library.ReadManagedEntries() : null));
                if (generation != _generation) return;
                _slots.AddRange(data.Slots);
                if (data.Quick != null) _quick.AddRange(data.Quick);
                _status.text = _slots.Count + _quick.Count == 0 && !_saving ? "No saves in this book." : "";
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
            row.ClearPicture();
            var entry = Entry(index);
            if (_saving && index == 0) { row.Label.text = "New save"; return; }
            if (entry == null)
            {
                int slotIndex = index - Prefix;
                row.Label.text = _loadedPages.Contains(slotIndex / PageSize)
                    ? "Save unavailable" : $"Save {_slots[slotIndex]}";
                FetchPage(slotIndex / PageSize);
                return;
            }
            string book = entry.Classic ? "Classic" : "Anywhere";
            string time = entry.Header is { } h ? $"   {h.PlaySeconds / 3600:D2}:{h.PlaySeconds / 60 % 60:D2}:{h.PlaySeconds % 60:D2}" : "";
            row.Label.text = $"{entry.Label}\n{book}{time}";
            if (_thumbnail?.Invoke(entry) is { } image) row.Picture.image = image;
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
            if (_busy || !_active) return;
            if (Confirming) { if (_accept.focusController?.focusedElement == _accept) Accept(); else Cancel(); return; }
            var entry = Entry(_list.selectedIndex);
            if (_saving)
            {
                if (_list.selectedIndex == 0) Save?.Invoke(null);
                else if (entry != null && entry.Id != "0") Ask("Overwrite this save?", "Overwrite", () => Save?.Invoke(entry));
            }
            else if (entry != null) Ask("Load this save? Unsaved progress will be lost.", "Load save", () => Load?.Invoke(entry));
        }

        private async void Copy()
        {
            if (_busy || _library is not { } library) return;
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
            if (_busy || Confirming || Entry(_list.selectedIndex) is not { Stock: false } entry || _library == null) return;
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
            bool managed = !_saving && !_busy && !Confirming && _library != null && entry is { Stock: false };
            _keep.SetEnabled(managed && entry is { Kept: false });
            _delete.SetEnabled(managed);
            _primary.SetEnabled(!_busy && !Confirming && (_saving ? _list.selectedIndex == 0 || entry is { Id: not "0" } : entry != null));
            _copy.SetEnabled(!_busy && !Confirming && _entries.TryGetValue(0, out var first) && first.Id == "0");
        }

        private void Ask(string text, string verb, Action action)
        {
            _confirm = action; _prompt.text = text; _accept.text = verb;
            _confirmation.style.display = DisplayStyle.Flex;
            _list.SetEnabled(false); UpdateActions();
            _cancel.Focus();
        }
        private void Accept() { var action = _confirm; Cancel(); action?.Invoke(); }
        internal void Cancel()
        {
            bool wasConfirming = Confirming;
            _confirm = null;
            _confirmation.style.display = DisplayStyle.None;
            _list.SetEnabled(true);
            UpdateActions();
            if (wasConfirming) _list.Focus();
        }
        private void GoBack()
        {
            if (Confirming) Cancel();
            else if (!_busy) { Hide(); Closed?.Invoke(); }
        }
        internal void Hide()
        {
            _active = false; _busy = false; ResetRows();
            style.display = DisplayStyle.None;
        }

        private sealed class Row : VisualElement
        {
            internal readonly Image Picture = new() { scaleMode = ScaleMode.ScaleToFit };
            internal readonly Label Label = new();
            internal Row()
            {
                style.flexDirection = FlexDirection.Row;
                style.alignItems = Align.Center;
                style.height = 60;
                Picture.style.width = 96; Picture.style.height = 54; Picture.style.flexShrink = 0;
                Label.style.flexGrow = 1; Label.style.minWidth = 0; Label.style.overflow = Overflow.Hidden;
                Add(Picture); Add(Label);
            }
            internal void ClearPicture()
            {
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
