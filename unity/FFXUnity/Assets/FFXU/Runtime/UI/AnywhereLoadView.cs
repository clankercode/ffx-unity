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
                    var load = new Button(() => Ask("Load this save? Unsaved progress will be lost.", "Load save", () => Load?.Invoke(entry)))
                    {
                        text = caption + (entry.Kept ? " (kept)" : "") + (DateTime.TryParse(entry.saved, out var date) ? $"\n{date.ToLocalTime():g}" : ""),
                        style = { minHeight = 44, flexGrow = 1, unityTextAlign = TextAnchor.MiddleLeft }
                    };
                    _rows.Add(load);
                    row.Add(load);
                    if (!entry.Stock)
                    {
                        if (!entry.Kept) row.Add(new Button(() => Keep?.Invoke(entry)) { text = "Keep", style = { minHeight = 44 } });
                        row.Add(new Button(() => Ask("Delete this save?", "Delete save", () => Delete?.Invoke(entry))) { text = "Delete", style = { minHeight = 44 } });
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

        internal void Move(int delta)
        {
            if (Confirming || _rows.Count == 0) return;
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
            _actions.Add(cancel);
            _actions.Add(new Button(() => { var confirm = _confirm; Cancel(); confirm?.Invoke(); }) { text = verb, style = { minHeight = 44 } });
            cancel.Focus();
        }

        private void ClearEntries()
        {
            _rows.Clear();
            _list.Clear();
            foreach (var texture in _textures) UnityEngine.Object.Destroy(texture);
            _textures.Clear();
            _cursor = 0;
            Cancel();
        }

        private void display(bool visible) => style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;
    }
}
