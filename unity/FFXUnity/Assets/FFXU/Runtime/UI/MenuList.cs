using System;
using System.Collections.Generic;
using UnityEngine.UIElements;

namespace FFXU.Runtime.UI
{
    public sealed class CursorIntent
    {
        private int _target = -1;
        private bool _confirm;
        public void Set(int row, bool confirm) { _target = row; _confirm = confirm; }
        public void Clear() => _target = -1;
        internal bool ConfirmPending => _target >= 0 && _confirm;
        public int Next(int current, bool horizontal = false)
        {
            if (_target < 0 || current < 0) return 0;
            if (current > _target) return horizontal ? 0xcb : 0xc8;
            if (current < _target) return horizontal ? 0xcd : 0xd0;
            _target = -1;
            return _confirm ? 0x1c : 0;
        }
    }

    internal sealed class MenuList
    {
        private readonly List<Row> _rows = new();
        private readonly CursorIntent _intent = new();
        private readonly bool _horizontal;
        private int _cursor = -1, _scope, _attempts, _shownRows;
        private double _lastRequest;
        private uint _sentAt;
        private bool _waiting;
        private Action<int, bool> _local;
        internal VisualElement Root { get; }
        internal int Cursor => _cursor;
        internal bool RichText { get; set; }

        internal MenuList(VisualElement parent, string name, bool horizontal)
        {
            Root = new VisualElement { name = name, pickingMode = PickingMode.Ignore };
            _horizontal = horizontal;
            if (horizontal) Root.style.flexDirection = FlexDirection.Row;
            parent.Add(Root);
        }

        internal void Present(IReadOnlyList<string> text, int cursor, int scope = 0, IReadOnlyList<bool> enabled = null, Action<int, bool> local = null)
        {
            if (_scope != scope || cursor < 0) _intent.Clear();
            _scope = scope;
            _cursor = cursor;
            _local = local;
            _shownRows = text.Count;
            while (_rows.Count < text.Count)
            {
                int i = _rows.Count;
                var row = new Row(Root, i);
                row.Text.enableRichText = RichText;
                row.Element.RegisterCallback<PointerEnterEvent>(e =>
                {
                    if (e.pointerType == PointerType.mouse && e.target == row.Element) Select(i, false);
                });
                row.Element.RegisterCallback<PointerDownEvent>(e =>
                {
                    if (e.pointerType == PointerType.touch && row.Touch < 0) row.Touch = e.pointerId;
                });
                row.Element.RegisterCallback<PointerCancelEvent>(_ => row.Touch = -1);
                row.Element.RegisterCallback<PointerLeaveEvent>(e => { if (row.Touch == e.pointerId) row.Touch = -1; });
                row.Element.RegisterCallback<PointerUpEvent>(e =>
                {
                    if (row.Touch < 0 || e.pointerId != row.Touch) return;
                    row.Touch = -1;
                    Select(i, true);
                    e.StopPropagation();
                });
                row.Element.RegisterCallback<ClickEvent>(e =>
                {
                    if (e.pointerType == PointerType.mouse && e.button == 0) { Select(i, true); e.StopPropagation(); }
                });
                _rows.Add(row);
            }
            for (int i = 0; i < _rows.Count; i++)
            {
                Row row = _rows[i];
                bool shown = i < text.Count;
                Ui.Show(row.Element, shown);
                if (!shown) { row.Active = false; continue; }
                row.Active = enabled == null || enabled[i];
                Ui.Text(row.Text, text[i]);
                Ui.Text(row.Mark, i == cursor ? "▸" : "");
                row.Element.EnableInClassList("ui-row-selected", i == cursor);
                row.Element.EnableInClassList("ui-row-disabled", !row.Active);
            }
        }

        internal void Select(int row, bool confirm)
        {
            if ((uint)row >= _rows.Count || !_rows[row].Active) return;
            if (_local != null) { _local(row, confirm); return; }
            if (_cursor < 0 || !confirm && _intent.ConfirmPending) return;
            _attempts = 0;
            _lastRequest = UnityEngine.Time.realtimeSinceStartupAsDouble;
            _intent.Set(row, confirm);
        }

        /// <summary>Whether the list is on screen with a row to click (the cursor shows while one is: <see cref="CursorPolicy"/>).</summary>
        internal bool Shown
        {
            get
            {
                if (_shownRows == 0 || !Root.visible || Root.panel == null) return false;
                for (var ancestor = Root; ancestor != null; ancestor = ancestor.parent)
                    if (ancestor.style.display.value == DisplayStyle.None || !ancestor.visible) return false;
                // The Esc menu hides by moving its layer off screen (PauseView.Shown), not by display: a list whose box
                // is outside the panel isn't shown either (the test-box UX check, 2026-12-04).
                return OnScreen(Root.worldBound, Root.panel.visualTree.worldBound);
            }
        }

        /// <summary>Whether a list's box overlaps the panel's (a box moved off screen, or an empty one, doesn't).</summary>
        internal static bool OnScreen(UnityEngine.Rect box, UnityEngine.Rect panel) =>
            box.width > 0 && box.height > 0 && box.Overlaps(panel);

        internal void Pump(GameHost host, double now, bool blocked)
        {
            if (blocked || !Root.visible || Root.panel == null || now - _lastRequest > 2 || _attempts > 16)
            { _intent.Clear(); return; }
            for (var ancestor = Root; ancestor != null; ancestor = ancestor.parent)
                if (ancestor.style.display.value == DisplayStyle.None) { _intent.Clear(); return; }
            if (host.View.Current is not { } state) return;
            // Wait for the press and its release to be sampled before calculating another
            // step from the authoritative cursor. Do not enqueue duplicate moves on a slow frame.
            if (_waiting && unchecked(state.Update - _sentAt) < 5) return;
            _waiting = false;
            int scan = _intent.Next(_cursor, _horizontal);
            if (scan == 0) return;
            _attempts++;
            host.TapUpdates(scan);
            _sentAt = state.Update;
            _waiting = true;
        }

        private sealed class Row
        {
            internal readonly VisualElement Element;
            internal readonly Label Mark, Text;
            internal bool Active;
            internal int Touch = -1;
            internal Row(VisualElement parent, int index)
            {
                Element = new VisualElement { name = "row-" + index };
                Element.AddToClassList("ui-row");
                parent.Add(Element);
                Mark = Ui.Label(Element, "ui-cursor");
                Text = Ui.Label(Element);
            }
        }
    }
}
