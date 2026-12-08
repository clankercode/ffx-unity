#nullable enable
using FFXU.Api;
using UnityEngine.UIElements;

namespace FFXU.Runtime.UI.FieldMenu
{
    /// <summary>Triangle › Configuration (<c>MainMask</c> bit 10): the game's config rows, each with its chosen value.</summary>
    internal sealed class ConfigPage : FieldMenuPage
    {
        public override int Bit => 10;
        public override string Title => "Configuration";

        internal ConfigPage(VisualElement safe, Ui? ui) : base(safe, ui) { }

        internal override void Build(Snapshot s, IFieldMenuText text, FieldMenuRows rows)
        {
            var cfg = s.Menus.Config;
            rows.Active = cfg.Cursor;
            foreach (var row in cfg.Rows)
            {
                var raw = text.Raw(row.Title);
                var name = raw.Length > 0 ? raw : text.TkLoc(row.TitleId, row.TitleId == 0x1cd ? "Music" : "");
                var value = row.Value < row.Options.Count ? row.Options[(int)row.Value] : null;
                var desc = value == null ? "" : text.Raw(value.Text);
                if (value != null && desc.Length == 0) desc = text.TkLoc(value.Id, "");
                rows.Values.Add($"{name}    {desc}"); rows.Enabled.Add(row.Enabled);
            }
        }
    }
}
