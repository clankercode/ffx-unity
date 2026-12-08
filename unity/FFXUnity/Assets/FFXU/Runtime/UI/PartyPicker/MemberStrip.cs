#nullable enable
using System;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Runtime.UI.PartyPicker
{
    /// <summary>
    /// Lane B150: a compact member strip a member page embeds (Status first): the member the game shows large, the
    /// others small, each its posed 3D model from the shared <see cref="PartyPickerStage"/>. A click on another member
    /// switches to them through the game's own L1/R1 (<see cref="PartyPickerDriver"/>); the strip never writes the
    /// game's choice itself. A page hosts it by returning an element from <c>IFieldMenuPage.StripHost</c>.
    /// </summary>
    internal sealed class MemberStrip
    {
        private readonly VisualElement _root;
        private readonly Item[] _items = new Item[PartyPickerState.MaxRows];
        private readonly Action<int> _click;
        private VisualElement? _host;

        internal VisualElement Root => _root;
        internal bool Attached => _host != null;
        /// <summary>The game's row each item shows (-1 hidden), for the checks.</summary>
        internal int RowOf(int item) => (uint)item < _items.Length ? _items[item].Row : -1;
        internal VisualElement? ItemElement(int item) => (uint)item < _items.Length ? _items[item].Root : null;

        internal MemberStrip(PartyPickerStage stage, Action<int> click)
        {
            _click = click;
            _root = new VisualElement { name = "picker-strip", pickingMode = PickingMode.Ignore };
            _root.AddToClassList("picker-strip");
            for (int i = 0; i < _items.Length; i++)
            {
                var item = new Item(_root, stage, i);
                var it = item;
                item.Root.RegisterCallback<ClickEvent>(e =>
                {
                    if (e.button != 0) return;
                    if (e.clickCount <= 1 && it.Row >= 0 && !it.Current) _click(it.Row);
                    e.StopPropagation();
                });
                _items[i] = item;
            }
        }

        internal void Attach(VisualElement host)
        {
            if (ReferenceEquals(_host, host)) return;
            _root.RemoveFromHierarchy();
            host.Insert(0, _root);
            _host = host;
            Ui.Show(_root, true);
        }

        internal void Detach()
        {
            if (_host == null) return;
            _root.RemoveFromHierarchy();
            _host = null;
        }

        /// <summary>The members a page steps through (the selectable rows), the shown one large.</summary>
        internal void Present(PartyPickerModel model)
        {
            int shown = 0;
            for (int i = 0; i < model.Rows.Count && shown < _items.Length; i++)
            {
                var row = model.Rows[i];
                if (row.Greyed) continue;
                _items[shown++].Bind(row, i);
            }
            for (int i = shown; i < _items.Length; i++) _items[i].Hide();
        }

        internal void Refresh()
        {
            for (int i = 0; i < _items.Length; i++) if (_items[i].Row >= 0) _items[i].Model.Refresh();
        }

        private sealed class Item
        {
            internal readonly VisualElement Root;
            internal readonly PickerModelElement Model;
            private readonly Label _name;
            internal int Row = -1;
            internal bool Current;

            internal Item(VisualElement parent, PartyPickerStage stage, int index)
            {
                Root = new VisualElement { name = "picker-strip-item-" + index, pickingMode = PickingMode.Position };
                Root.AddToClassList("picker-strip-item");
                parent.Add(Root);
                Model = new PickerModelElement(stage, index);
                Model.AddToClassList("picker-strip-model");
                Root.Add(Model);
                _name = Ui.Label(Root, "picker-strip-name", "");
                Ui.Show(Root, false);
            }

            internal void Bind(PickerRow row, int cell)
            {
                Row = row.Row;
                Current = row.IsCursor;
                Ui.Show(Root, true);
                Root.EnableInClassList("picker-strip-current", Current);
                Ui.Text(_name, row.Name);
                Model.Sync(cell);
            }

            internal void Hide()
            {
                Row = -1;
                Current = false;
                Ui.Show(Root, false);
            }
        }
    }
}
