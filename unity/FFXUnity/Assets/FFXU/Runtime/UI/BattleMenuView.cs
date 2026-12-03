using System;
using System.Collections.Generic;
using FFXU.Api;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Runtime.UI
{
    internal sealed class BattleMenuView
    {
        private readonly VisualElement _root, _panel;
        private readonly Label _title, _target;
        private readonly MenuList _commands, _targets;
        private readonly List<string> _rows = new(), _targetNames = new();
        private readonly List<int> _targetIds = new();
        private readonly List<(Label Mark, Vector3 Point)> _hands = new();
        private readonly BattleEndView _end;
        private int _handsOpen;
        internal MenuList Commands => _commands;
        internal string Target => _target.text;
        internal bool TargetOpen => _handsOpen > 0;

        internal BattleMenuView(VisualElement root, Ui ui)
        {
            _root = root;
            _panel = Ui.Panel(root, "battle-command", 310);
            _panel.style.left = Length.Percent(6); _panel.style.bottom = Length.Percent(6);
            _title = Ui.Label(_panel, "ui-title"); _commands = ui.Menu(_panel, "commands");
            _target = Ui.Label(_panel); _targets = ui.Menu(_panel, "targets", true);
            _end = new BattleEndView(root, ui);
            Ui.Show(_panel, false);
        }

        internal void Render(Snapshot s, UiText text)
        {
            _end.Render(s, text);
            var m = s.Menus;
            var target = m.BattleTarget;
            bool targeting = target.Open && !s.Boosters.AutoBattle;
            bool open = s.World.Battle && !m.EscMenu && !m.BattleEnd.Open && (targeting || m.BattleWindow != 0 && m.BattleDepth >= 0 && m.BattleIds.Length >= 2);
            Ui.Show(_panel, open);
            _handsOpen = 0;
            if (!open) return;
            string who = m.BattleCharacter < 0 ? "" : BattleHudView.Name(s, text, m.BattleCharacter);
            Ui.Text(_title, (targeting ? "Target" : m.BattleDepth == 0 ? "Commands" : $"Level {m.BattleDepth}") + (who.Length > 0 ? $" / {who}" : ""));
            _rows.Clear();
            for (int i = 0; i + 1 < m.BattleIds.Length; i += 2)
                _rows.Add(text.Kernel(m.BattleIds[i] | m.BattleIds[i + 1] << 8));
            _commands.Present(_rows, targeting ? -1 : m.BattleCursor, m.BattleDepth * 32 + m.BattleCharacter);
            Ui.Show(_target, targeting); Ui.Show(_targets.Root, targeting);
            if (!targeting) return;
            _targetNames.Clear(); _targetIds.Clear();
            int active = -1;
            foreach (var b in s.Battlers)
            {
                if (!b.Exists || b.Dead || (b.Index >= 20) != (target.Side == 1)) continue;
                if (b.Index == target.Character) active = _targetNames.Count;
                _targetIds.Add(b.Index); _targetNames.Add(BattleHudView.Name(s, text, b.Index));
            }
            _targets.Present(_targetNames, active, target.Side);
            string side = target.Side == 1 ? "enemies" : "party";
            Ui.Text(_target, $"Target: {BattleHudView.Name(s, text, target.Character)} ({side}" + (target.Count > 1 ? $", {target.Cursor + 1}/{target.Count})" : ")"));
            for (int i = 0; i < 28; i++)
            {
                if ((target.Mask & (1u << i)) == 0 || BattleHudView.ActorOf(s, i) is not { } a) continue;
                if (_handsOpen == _hands.Count)
                {
                    var mark = Ui.Label(_root, "ui-pop", "▼");
                    mark.pickingMode = PickingMode.Position;
                    mark.RegisterCallback<ClickEvent>(_ => { int row = _targetIds.IndexOf((int)mark.userData); if (row >= 0) _targets.Select(row, true); });
                    _hands.Add((mark, Vector3.zero));
                }
                var label = _hands[_handsOpen].Mark;
                label.userData = i; label.style.opacity = i == target.Character ? 1 : .55f;
                _hands[_handsOpen++] = (label, GameStateView.FieldPoint(a.Position) + 16 * Vector3.up);
            }
        }

        internal void Place()
        {
            var camera = Ui.Camera;
            for (int i = 0; i < _hands.Count; i++)
            {
                var hand = _hands[i];
                if (i >= _handsOpen || camera == null) { Ui.Show(hand.Mark, false); continue; }
                var at = camera.WorldToViewportPoint(hand.Point);
                Ui.Show(hand.Mark, at.z > 0);
                hand.Mark.style.left = at.x * _root.layout.width - 11;
                hand.Mark.style.top = (1 - at.y) * _root.layout.height - 26;
            }
        }
    }
}
