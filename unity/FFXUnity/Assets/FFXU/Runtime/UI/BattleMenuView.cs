using System;
using System.Collections.Generic;
using FFXU.Api;
using FFXU.Runtime.UI.Battle;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Runtime.UI
{
    /// <summary>
    /// The battle's command window and target selection (the game's cursors, driven through <see cref="MenuList"/>),
    /// the target marks over the battlers, and the results screen. A target can be picked from the list, from its
    /// mark in the world, or from its row in the turn order bar.
    /// </summary>
    internal sealed class BattleMenuView
    {
        private readonly VisualElement _root, _panel;
        private readonly Label _who, _title, _target, _help;
        private readonly MenuList _commands, _targets;
        private readonly List<string> _rows = new(), _targetNames = new();
        private readonly List<int> _targetIds = new();
        private readonly List<(VisualElement Mark, Vector3 Point)> _hands = new();
        private readonly BattleEndView _end;
        private int _handsOpen;
        internal MenuList Commands => _commands;
        /// <summary>Who the game aims at: a battler's name, or the side when the command takes all of it.</summary>
        internal string Target { get; private set; } = "";
        internal bool TargetOpen => _handsOpen > 0;
        internal bool PanelOpen { get; private set; }
        internal BattleEndView End => _end;

        internal BattleMenuView(VisualElement root, Ui ui)
        {
            _root = root;
            var safe = BattleLayout.Container(root);
            _panel = Ui.Panel(safe, "battle-command", 310);
            _panel.style.left = BattleLayout.Margin; _panel.style.bottom = BattleLayout.Margin;
            _who = Ui.Label(_panel, "battle-who");
            _title = Ui.Label(_panel, "ui-title"); _commands = ui.Menu(_panel, "commands");
            _target = Ui.Label(_panel, "battle-target"); _targets = ui.Menu(_panel, "targets");
            _help = Ui.Label(_panel, "battle-help");
            _end = new BattleEndView(root, ui);
            Ui.Show(_panel, false);
            BattleData.Shared.PickTarget = (actor, confirm) =>
            {
                int row = _targetIds.IndexOf(actor);
                if (row >= 0 && _handsOpen > 0) _targets.Select(row, confirm);
            };
        }

        internal void Render(Snapshot s, UiText text)
        {
            _end.Render(s, text);
            var m = s.Menus;
            var target = m.BattleTarget;
            bool targeting = target.Open && !s.Boosters.AutoBattle;
            bool open = s.World.Battle && !m.EscMenu && !m.BattleEnd.Open && (targeting || m.BattleWindow != 0 && m.BattleDepth >= 0 && m.BattleIds.Length >= 2);
            // while a command runs the game's windows are shut (its target record stays set until the next turn)
            if (BattleData.Shared.View.ActingActor != BattleView.NoActor) open = false;
            PanelOpen = open;
            Ui.Show(_panel, open);
            _handsOpen = 0;
            if (!open) return;
            string who = m.BattleCharacter < 0 ? "" : BattleHudView.Name(s, text, m.BattleCharacter);
            Ui.Show(_who, who.Length > 0);
            Ui.Text(_who, who);
            Ui.Text(_title, targeting ? "Target" : m.BattleDepth == 0 ? "Commands" : m.BattleDepth == 1 ? "Choose" : "Choose (level " + m.BattleDepth + ")");
            _rows.Clear();
            for (int i = 0; i + 1 < m.BattleIds.Length; i += 2)
                _rows.Add(text.Kernel(m.BattleIds[i] | m.BattleIds[i + 1] << 8));
            _commands.Present(_rows, targeting ? -1 : m.BattleCursor, m.BattleDepth * 32 + m.BattleCharacter);
            Ui.Show(_target, targeting); Ui.Show(_targets.Root, targeting);
            // the game's help line for the command under its cursor (empty while the game shows none). For a target
            // the game's line only names it again ("A: Piranha"), which the list already does.
            string help = targeting ? "" : text.BattleHelp(s);
            Ui.Show(_help, help.Length > 0);
            Ui.Text(_help, help);
            if (!targeting) return;
            _targetNames.Clear(); _targetIds.Clear();
            int active = -1;
            foreach (var b in s.Battlers)
            {
                if (!b.Exists || b.Dead || (b.Index >= BattleHudView.FirstMonster) != (target.Side == 1)) continue;
                if (b.Index == target.Character) active = _targetNames.Count;
                _targetIds.Add(b.Index); _targetNames.Add(BattleHudView.Name(s, text, b.Index));
            }
            _targets.Present(_targetNames, active, target.Side);
            // The heading says "Target" and the list marks the one aimed at. A command that takes a whole side says
            // so in a line of its own (the list can mark only one row).
            int aimed = 0;
            for (uint mask = target.Mask; mask != 0; mask &= mask - 1) aimed++;
            Target = aimed > 1 ? target.Side == 1 ? "All enemies" : "All allies" : BattleHudView.Name(s, text, target.Character);
            Ui.Show(_target, aimed > 1);
            Ui.Text(_target, aimed > 1 ? Target : "");
            for (int i = 0; i < 28; i++)
            {
                if ((target.Mask & (1u << i)) == 0 || BattleHudView.ActorOf(s, i) is not { } a) continue;
                if (_handsOpen == _hands.Count)
                {
                    var mark = new VisualElement { pickingMode = PickingMode.Position };
                    mark.AddToClassList("target-mark");
                    _root.Add(mark);
                    mark.RegisterCallback<ClickEvent>(e =>
                    {
                        int row = _targetIds.IndexOf((int)mark.userData);
                        if (row >= 0) { _targets.Select(row, true); e.StopPropagation(); }
                    });
                    _hands.Add((mark, Vector3.zero));
                }
                var hand = _hands[_handsOpen].Mark;
                hand.userData = i; hand.EnableInClassList("target-mark-on", i == target.Character);
                _hands[_handsOpen++] = (hand, GameStateView.FieldPoint(a.Position) + 16 * Vector3.up);
            }
        }

        internal void Place()
        {
            _end.Tick(Time.unscaledDeltaTime);
            var camera = Ui.Camera;
            for (int i = 0; i < _hands.Count; i++)
            {
                var hand = _hands[i];
                if (i >= _handsOpen || camera == null) { Ui.Show(hand.Mark, false); continue; }
                var at = camera.WorldToViewportPoint(hand.Point);
                Ui.Show(hand.Mark, at.z > 0);
                hand.Mark.style.left = at.x * _root.layout.width - 11;
                hand.Mark.style.top = (1 - at.y) * _root.layout.height - 30;
            }
        }
    }
}
