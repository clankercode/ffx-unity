#nullable enable
using System;
using System.Collections.Generic;
using FFXU.Runtime.Saves;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Runtime.UI
{
    // A standalone child of the pause page; owns only presentation and selection.
    internal sealed class AnywhereLoadView : VisualElement
    {
        private readonly ScrollView _list = new();
        private readonly Label _prompt = new();
        private readonly VisualElement _actions = new();
        private readonly List<Button> _rows = new();
        private readonly List<Action> _activate = new();
        private readonly List<Button> _confirmationButtons = new();
        private int _confirmationCursor;
        private readonly List<Texture2D> _textures = new();
        private int _cursor;
        private Action? _confirm;
        internal event Action<SaveEntry>? Load;
        internal event Action<SaveEntry>? Delete;
        internal event Action<SaveEntry>? Keep;
        internal bool Confirming => _confirm != null;

        internal AnywhereLoadView()
        {
            Add(new Label("Load a save") { style = { fontSize = 26 } });
            Add(_list);
            _list.style.maxHeight = 370;
            _list.style.flexShrink = 1;
            Add(_prompt);
            Add(_actions);
            _actions.style.flexDirection = FlexDirection.Row;
            display(false);
        }

        internal void Present(IReadOnlyList<SaveEntry> rows, Func<SaveEntry, Texture2D?>? thumbnail = null,
            Func<int, string>? placeName = null)
        {
            ClearEntries();
            display(true);
            foreach (var classic in new[] { false, true })
            {
                _list.Add(new Label(classic ? "Classic" : "Anywhere") { style = { fontSize = 20, marginTop = 10 } });
                bool any = false;
                foreach (var entry in rows)
                {
                    if (entry.Classic != classic) continue;
                    any = true;
                    var row = new VisualElement { style = { flexDirection = FlexDirection.Row } };
                    if (thumbnail?.Invoke(entry) is Texture2D image)
                    {
                        _textures.Add(image);
                        row.Add(new Image { image = image, scaleMode = ScaleMode.ScaleToFit, style = { width = 96, height = 54 } });
                    }
                    var caption = string.IsNullOrWhiteSpace(entry.Label) ? "Quick save" : entry.Label;
                    var details = Details(entry);
                    if (details != null)
                    {
                        var place = placeName?.Invoke(details.place);
                        if (!string.IsNullOrWhiteSpace(place)) caption += $"  |  {place}";
                        var seconds = Math.Max(0, details.playSeconds);
                        caption += $"  |  {seconds / 3600:D2}:{seconds / 60 % 60:D2}:{seconds % 60:D2}";
                    }
                    Action loadEntry = () => Ask("Load this save? Unsaved progress will be lost.", "Load save", () => Load?.Invoke(entry));
                    var load = new Button(loadEntry)
                    {
                        text = caption + (entry.Kept ? " (kept)" : "") + (DateTime.TryParse(entry.saved, out var date) ? $"\n{date.ToLocalTime():g}" : ""),
                        style = { minHeight = 44, flexGrow = 1, unityTextAlign = TextAnchor.MiddleLeft }
                    };
                    AddTarget(load, loadEntry);
                    row.Add(load);
                    if (!entry.Stock)
                    {
                        if (!entry.Kept) AddAction(row, "Keep", () => Keep?.Invoke(entry));
                        AddAction(row, "Delete", () => Ask("Delete this save?", "Delete save", () => Delete?.Invoke(entry)));
                    }
                    _list.Add(row);
                }
                if (!any) _list.Add(new Label("No saves in this book."));
            }
            Move(0);
        }

        private static SaveDetails? Details(SaveEntry entry)
        {
            if (string.IsNullOrEmpty(entry.metadata)) return null;
            try { return JsonUtility.FromJson<SaveDetails>(entry.metadata); }
            catch (ArgumentException) { return null; }
        }

        private void AddTarget(Button button, Action action)
        {
            var index = _rows.Count;
            _rows.Add(button);
            _activate.Add(action);
            button.RegisterCallback<FocusInEvent>(_ => _cursor = index);
        }

        private void AddAction(VisualElement row, string label, Action action)
        {
            var button = new Button(action) { text = label, style = { minHeight = 44 } };
            AddTarget(button, action);
            row.Add(button);
        }

        internal void Submit()
        {
            if (Confirming)
            {
                var confirm = _confirm;
                var accepted = _confirmationCursor == 1;
                Cancel();
                if (accepted) confirm?.Invoke();
            }
            else if (_cursor < _activate.Count) _activate[_cursor]();
        }

        internal void Move(int delta)
        {
            if (Confirming)
            {
                _confirmationCursor = Mathf.Clamp(_confirmationCursor + delta, 0, 1);
                _confirmationButtons[_confirmationCursor].Focus();
                return;
            }
            if (_rows.Count == 0) return;
            _cursor = Mathf.Clamp(_cursor + delta, 0, _rows.Count - 1);
            _rows[_cursor].Focus();
            _list.ScrollTo(_rows[_cursor]);
        }

        internal void Hide()
        {
            ClearEntries();
            display(false);
        }

        internal void Cancel()
        {
            _confirm = null;
            _prompt.text = "";
            _actions.Clear();
            _confirmationButtons.Clear();
            _confirmationCursor = 0;
            _list.SetEnabled(true);
            Move(0);
        }

        private void Ask(string copy, string verb, Action action)
        {
            _confirm = action;
            _prompt.text = copy;
            _actions.Clear();
            _list.SetEnabled(false);
            var cancel = new Button(Cancel) { text = "Cancel", style = { minHeight = 44 } };
            var accept = new Button(() => { var confirm = _confirm; Cancel(); confirm?.Invoke(); }) { text = verb, style = { minHeight = 44 } };
            _confirmationButtons.Add(cancel);
            _confirmationButtons.Add(accept);
            cancel.RegisterCallback<FocusInEvent>(_ => _confirmationCursor = 0);
            accept.RegisterCallback<FocusInEvent>(_ => _confirmationCursor = 1);
            _actions.Add(cancel);
            _actions.Add(accept);
            cancel.Focus();
        }

        private void ClearEntries()
        {
            _rows.Clear();
            _activate.Clear();
            _list.Clear();
            foreach (var texture in _textures) UnityEngine.Object.Destroy(texture);
            _textures.Clear();
            _cursor = 0;
            Cancel();
        }

        private void display(bool visible) => style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;
    }
}
