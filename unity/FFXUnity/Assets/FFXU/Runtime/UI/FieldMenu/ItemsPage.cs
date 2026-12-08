#nullable enable
using FFXU.Api;
using UnityEngine.UIElements;

namespace FFXU.Runtime.UI.FieldMenu
{
    /// <summary>Triangle › Items (<c>MainMask</c> bit 3): the inventory window's rows from its first shown slot.</summary>
    internal sealed class ItemsPage : FieldMenuPage
    {
        internal const int MaxRows = 11;
        public override int Bit => 3;
        public override string Title => "Items";

        internal ItemsPage(VisualElement safe, Ui? ui) : base(safe, ui) { }

        internal override void Build(Snapshot s, IFieldMenuText text, FieldMenuRows rows)
        {
            var window = ItemWindow(s);
            int first = window?.First ?? 0;
            foreach (var item in s.Save.Items)
            {
                if (item.Slot < first) continue;
                if (item.Slot == window?.Cursor) rows.Active = rows.Values.Count;
                rows.Values.Add($"{text.Kernel(item.Id)}    ×{item.Count}");
                rows.Icons.Add(ItemIcons.IconOf(item.Id));
                if (rows.Values.Count >= MaxRows) break;
            }
            if (rows.Values.Count == 0) rows.Text = "No items";
            rows.First = first;
        }

        /// <summary>The inventory's window: the biggest open list window (kind 0, 8 rows or more).</summary>
        internal static MenuWindow? ItemWindow(Snapshot s)
        {
            MenuWindow? window = null;
            foreach (var w in s.Menus.Windows)
                if (w.State != 0 && w.Kind == 0 && w.Rows >= 8 && (window == null || w.Rows > window.Rows)) window = w;
            return window;
        }
    }
}
