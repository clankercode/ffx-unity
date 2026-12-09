#nullable enable
using FFXU.Api;
using UnityEngine.UIElements;

namespace FFXU.Runtime.UI.FieldMenu
{
    /// <summary>Triangle › Help (<c>MainMask</c> bit 11): a line only, no rows yet.</summary>
    internal sealed class HelpPage : FieldMenuPage
    {
        public override int Bit => 11;
        public override string Title => "Help";

        internal HelpPage(VisualElement safe, Ui? ui) : base(safe, ui) { }

        internal override void Build(Snapshot s, IFieldMenuText text, FieldMenuRows rows) =>
            rows.Text = "Select a menu item to see its help.";
    }
}
