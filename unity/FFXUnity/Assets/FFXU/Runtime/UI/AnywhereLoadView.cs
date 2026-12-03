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
        private readonly VisualElement _confirmation = new();
        private readonly List<(VisualElement Row, VisualElement Preview, VisualElement Actions)> _layouts = new();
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
            _list.style.minHeight = 0;
            Add(_confirmation);
            _confirmation.Add(_prompt);
            _confirmation.Add(_actions);
            _confirmation.style.display = DisplayStyle.None;
            _prompt.style.whiteSpace = WhiteSpace.Normal;
            RegisterCallback<GeometryChangedEvent>(e => LayoutRows(e.newRect.width));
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
                    var preview = new VisualElement { style = { width = 96, height = 54, flexShrink = 0, marginRight = 4 } };
                    row.Add(preview);
                    if (thumbnail?.Invoke(entry) is Texture2D image)
                    {
                        _textures.Add(image);
                        preview.Add(new Image { image = image, scaleMode = ScaleMode.ScaleToFit, style = { width = 96, height = 54 } });
                    }
                    var caption = string.IsNullOrWhiteSpace(entry.Label) ? "Quick save" : entry.Label;
                    var details = Details(entry);
                    var detailLine = "";
                    if (details != null)
                    {
                        var place = placeName?.Invoke(details.place);
                        if (!string.IsNullOrWhiteSpace(place)) detailLine = place + "   ";
                        var seconds = Math.Max(0, details.playSeconds);
                        detailLine += $"{seconds / 3600:D2}:{seconds / 60 % 60:D2}:{seconds % 60:D2}";
                    }
                    Action loadEntry = () => Ask("Load this save? Unsaved progress will be lost.", "Load save", () => Load?.Invoke(entry));
                    var load = new Button(loadEntry)
                    {
                        text = caption + (entry.Kept ? " (kept)" : "") + "\n" + detailLine
                            + (DateTime.TryParse(entry.saved, out var date) ? $"   {date.ToLocalTime():g}" : ""),
                        style = { minHeight = 52, minWidth = 0, flexGrow = 1, overflow = Overflow.Hidden, textOverflow = TextOverflow.Ellipsis, unityTextAlign = TextAnchor.MiddleLeft }
                    };
                    AddTarget(load, loadEntry);
                    row.Add(load);
                    var actionBar = new VisualElement { style = { width = 144, flexShrink = 0, flexDirection = FlexDirection.Row, justifyContent = Justify.FlexEnd } };
                    row.Add(actionBar);
                    _layouts.Add((row, preview, actionBar));
                    if (!entry.Stock)
                    {
                        if (!entry.Kept) AddAction(actionBar, "Keep", () => Keep?.Invoke(entry));
                        AddAction(actionBar, "Delete", () => Ask("Delete this save?", "Delete save", () => Delete?.Invoke(entry)));
                    }
                    _list.Add(row);
                }
                if (!any) _list.Add(new Label("No saves in this book."));
            }
            LayoutRows(contentRect.width);
            Move(0);
        }

        private void LayoutRows(float width)
        {
            var compact = width > 0 && width < 470;
            foreach (var (row, preview, actions) in _layouts)
            {
                row.style.flexDirection = compact ? FlexDirection.Column : FlexDirection.Row;
                preview.style.display = compact ? DisplayStyle.None : DisplayStyle.Flex;
                actions.style.alignSelf = compact ? Align.FlexEnd : Align.Stretch;
                actions.style.display = compact && actions.childCount == 0 ? DisplayStyle.None : DisplayStyle.Flex;
            }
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
            _confirmation.style.display = DisplayStyle.None;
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
            _confirmation.style.display = DisplayStyle.Flex;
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
            _layouts.Clear();
            _list.Clear();
            foreach (var texture in _textures) UnityEngine.Object.Destroy(texture);
            _textures.Clear();
            _cursor = 0;
            Cancel();
        }

        private void display(bool visible) => style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;
    }
}
