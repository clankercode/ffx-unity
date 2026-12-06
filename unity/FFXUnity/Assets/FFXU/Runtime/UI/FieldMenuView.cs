using System;
using System.Collections.Generic;
using FFXU.Api;
using FFXU.Interop;
using FFXU.Runtime.UI.Formation;
using UnityEngine.UIElements;

namespace FFXU.Runtime.UI
{
    internal sealed class FieldMenuView
    {
        private static readonly (int Bit, string Title)[] Sections =
        {
            (3,"Items"), (2,"Abilities"), (4,"Equipment"), (6,"Status"),
            (10,"Configuration"), (11,"Help"), (19,"Sphere Grid"), (21,"Overdrive")
        };
        private readonly VisualElement _party, _detail, _menu;
        private readonly Label _partyText, _footer, _detailTitle, _detailText;
        private readonly MenuList _choices, _rows;
        private readonly List<string> _names = new(), _values = new(), _members = new();
        private readonly List<bool> _enabled = new();
        private readonly List<int> _rowIcons = new();
        private readonly SphereGridView _grid;
        private readonly FormationView _formation;
        private uint _mask;
        private bool _main;
        private int _section;
        internal MenuList Choices => _choices;
        internal FormationView Formation => _formation;
        internal bool FormationOpen => _formation.Open;

        internal FieldMenuView(VisualElement root, Ui ui)
        {
            var safe = Ui.Safe(root); // lane B11
            _party = Ui.Panel(safe, "field-party", 545);
            _party.style.right = Length.Percent(5); _party.style.top = Length.Percent(8);
            Ui.Label(_party, "ui-title", "Party");
            _partyText = Ui.Label(_party); _footer = Ui.Label(_party);
            _menu = Ui.Panel(safe, "field-menu", 280);
            _menu.style.left = Length.Percent(6); _menu.style.bottom = Length.Percent(6);
            Ui.Label(_menu, "ui-title", "Menu"); _choices = ui.Menu(_menu, "field-choices");
            _detail = Ui.Panel(safe, "field-detail", 720);
            Ui.Center(_detail); _detailTitle = Ui.Label(_detail, "ui-title");
            _detailText = Ui.Label(_detail); _rows = ui.Menu(_detail, "field-detail-rows");
            _grid = new SphereGridView(root);
            _formation = new FormationView(root);
            Ui.Show(_detail, false); Ui.Show(_menu, false); Ui.Show(_party, false);
            // lane B29: a row drives the game only while the game's own menu is up (its mask), not whenever drawn
            _choices.GameMenuOpen = () => _main;
            _rows.GameMenuOpen = () => _section != 0;
        }

        internal void SyncLook() => _formation.SyncLook();

        internal void Pump(GameHost host, Snapshot s, bool blocked, double now) =>
            _formation.Pump(host, s, blocked, now);

        internal void Render(Snapshot s, FfxGame game, UiText text)
        {
            _mask = s.Menus.MainMask;
            bool field = s.Save.Valid && !s.World.Battle && !s.World.MapLoading && !s.World.MapChange
                && !SaveLoadView.MachineShowsScreen(s.Menus.SaveState) && !s.Menus.EscMenu;
            bool main = field && (_mask & 2) != 0;
            int bit = 0;
            string title = "";
            if (field)
                foreach (var section in Sections)
                    if ((_mask & (1u << section.Bit)) != 0) { bit = section.Bit; title = section.Title; break; }
            _grid.Render(s, text, bit == 19);
            bool formationOpen = _formation.Render(s, game, text, main && bit == 0);
            Ui.Show(_party, main && bit == 0 && !formationOpen);
            Ui.Show(_menu, main && bit == 0 && !formationOpen);
            Ui.Show(_detail, bit != 0 && bit != 19);
            _main = main && bit == 0 && !formationOpen;
            _section = bit != 19 ? bit : 0;
            if (!main && bit == 0 || bit == 19 || formationOpen) return;
            _members.Clear();
            Span<bool> seen = stackalloc bool[256]; seen.Clear();
            foreach (byte id in s.Save.Frontline) AddMember(s, text, seen, id);
            foreach (byte id in s.Save.Backline) AddMember(s, text, seen, id);
            if (bit == 0)
            {
                _names.Clear(); _enabled.Clear();
                foreach (var o in s.Menus.MainOptionList)
                { _names.Add(o.Name.Length > 0 ? text.Raw(o.Name) : text.Kernel(o.Id)); _enabled.Add(o.Enabled); }
                int cursor = s.Menus.MainCursor;
                _choices.Present(_names, cursor, 2, _enabled);
                Ui.Text(_partyText, string.Join("\n", _members));
                Ui.Text(_footer, $"Gil {s.Save.Gil:N0}    Time {s.Save.PlayTime / 3600}:{s.Save.PlayTime / 60 % 60:00}");
                return;
            }
            _values.Clear(); _enabled.Clear(); _rowIcons.Clear();
            int active = -1, first = 0;
            Ui.Text(_detailTitle, title); Ui.Text(_detailText, "");
            if (bit == 3)
            {
                MenuWindow window = null;
                foreach (var w in s.Menus.Windows)
                    if (w.State != 0 && w.Kind == 0 && w.Rows >= 8 && (window == null || w.Rows > window.Rows)) window = w;
                foreach (var item in s.Save.Items)
                {
                    if (item.Slot < (window?.First ?? 0)) continue;
                    if (item.Slot == window?.Cursor) active = _values.Count;
                    _values.Add($"{text.Kernel(item.Id)}    ×{item.Count}");
                    _rowIcons.Add(ItemIcons.IconOf(item.Id));
                    if (_values.Count >= 11) break;
                }
                if (_values.Count == 0) Ui.Text(_detailText, "No items");
                first = window?.First ?? 0;
            }
            else if (bit == 10)
            {
                var cfg = s.Menus.Config;
                active = cfg.Cursor;
                foreach (var row in cfg.Rows)
                {
                    var raw = text.Raw(row.Title);
                    var name = raw.Length > 0 ? raw : text.TkLoc(row.TitleId, row.TitleId == 0x1cd ? "Music" : "");
                    var value = row.Value < row.Options.Count ? row.Options[(int)row.Value] : null;
                    var desc = value == null ? "" : text.Raw(value.Text);
                    if (value != null && desc.Length == 0) desc = text.TkLoc(value.Id, "");
                    _values.Add($"{name}    {desc}"); _enabled.Add(row.Enabled);
                }
            }
            else if (bit == 11)
                Ui.Text(_detailText, "Select a menu item to see its help.");
            else
            {
                byte id = s.Menus.CurrentPlayer;
                if (id < s.Save.Members.Count)
                {
                    var m = s.Save.Members[id];
                    Ui.Text(_detailTitle, $"{title} / {text.Member(s, id)}");
                    if (bit == 2)
                    {
                        AddCommands(text, m.Commands, 0x3000, 96);
                        AddCommands(text, s.Save.SharedCommands, 0x3060, s.Save.SharedCommands.Length * 8);
                    }
                    else if (bit == 21) _values.Add($"Charge {m.LimitCharge}/{m.LimitChargeMax}    Mode {m.OverdriveMode}");
                    else if (bit == 4)
                    { _values.Add($"Weapon  {text.Gear(m.WeaponGear)}"); _values.Add($"Armour  #{m.Armour}"); }
                    else if (bit == 6)
                    {
                        _values.Add($"HP {m.Hp}/{m.MaxHp}    MP {m.Mp}/{m.MaxMp}");
                        string[] names = { "Strength", "Defence", "Magic", "Magic def.", "Agility", "Luck", "Evasion", "Accuracy" };
                        for (int i = 0; i < names.Length && i < m.Stats.Length; i++) _values.Add($"{names[i]}    {m.Stats[i]}");
                        _values.Add($"AP {m.Ap}    S.Lv {m.SphereLevels}    Overdrive {m.LimitCharge}/{m.LimitChargeMax}");
                    }
                }
            }
            _rows.Present(_values, active, bit * 512 + first, _enabled.Count == _values.Count ? _enabled : null, null, null, null,
                bit == 3 && _rowIcons.Count == _values.Count ? _rowIcons : null);
        }

        private void AddMember(Snapshot s, UiText t, Span<bool> seen, byte id)
        {
            if (id == 255 || id >= s.Save.Members.Count || seen[id]) return;
            seen[id] = true;
            var m = s.Save.Members[id];
            _members.Add($"{t.Member(s, id)}    HP {m.Hp}/{m.MaxHp}    MP {m.Mp}/{m.MaxMp}    S.Lv {m.SphereLevels}");
        }

        private void AddCommands(UiText text, byte[] bits, int start, int limit)
        {
            for (int i = 0; i < limit && i < bits.Length * 8 && _values.Count < 12; i++)
                if ((bits[i / 8] & (1 << (i % 8))) != 0) _values.Add(text.Kernel(start + i));
        }
    }
}
