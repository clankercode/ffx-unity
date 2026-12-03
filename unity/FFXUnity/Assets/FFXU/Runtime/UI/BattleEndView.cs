using System;
using System.Collections.Generic;
using FFXU.Api;
using UnityEngine.UIElements;

namespace FFXU.Runtime.UI
{
    internal sealed class BattleEndView
    {
        private readonly VisualElement _panel;
        private readonly Label _ap, _gil, _spoils;
        private readonly MenuList _gear;
        private readonly List<string> _rows = new();

        internal BattleEndView(VisualElement root, Ui ui)
        {
            _panel = Ui.Panel(root, "battle-end", 610);
            Ui.Center(_panel); Ui.Show(_panel, false);
            Ui.Label(_panel, "ui-title", "Battle results");
            _ap = Ui.Label(_panel); _gil = Ui.Label(_panel); _spoils = Ui.Label(_panel);
            _gear = ui.Menu(_panel, "spoils-gear");
        }

        internal void Render(Snapshot s, UiText text)
        {
            var e = s.Menus.BattleEnd;
            bool open = e.Open && (s.Menus.MainMask & 0x20000) != 0;
            Ui.Show(_panel, open);
            if (!open) return;
            _rows.Clear();
            foreach (var r in e.Rows)
            {
                int c = r.Character;
                if (r.Kind is 0 or 5 || c < 0) continue;
                uint ap = 4 * c + 4 <= e.Ap.Length ? BitConverter.ToUInt32(e.Ap, 4 * c) : 0;
                int levels = c < s.Save.Members.Count ? s.Save.Members[c].SphereLevels : 0;
                _rows.Add($"{text.Member(s, c)}    AP {ap}    S.Lv {levels}" + (r.Flash > 0 ? "    Level up!" : ""));
            }
            Ui.Text(_ap, string.Join("\n", _rows));
            Ui.Text(_gil, $"Gil {e.GilWon - Math.Min(e.GilWon, e.GilLeft):N0} / {e.GilWon:N0}   (party {s.Save.Gil:N0})");
            _rows.Clear();
            foreach (var item in e.Items) _rows.Add($"{text.Kernel(item.Id)} ×{item.Count}");
            Ui.Text(_spoils, _rows.Count == 0 ? "No item spoils" : string.Join(", ", _rows));
            _rows.Clear();
            foreach (var item in e.GearSpoils) if (item.Used) _rows.Add(text.Gear(item));
            _gear.Present(_rows, e.CursorWon, (int)e.State);
        }
    }
}
