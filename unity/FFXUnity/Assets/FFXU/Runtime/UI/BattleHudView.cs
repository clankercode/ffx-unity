using System.Collections.Generic;
using FFXU.Api;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Runtime.UI
{
    internal sealed class BattleHudView
    {
        internal const int FirstMonster = 20;
        private readonly VisualElement _root, _party, _next;
        private readonly Label _order;
        private readonly List<Gauge> _gauges = new();
        private readonly List<Pop> _pops = new();
        private readonly List<Battler> _turns = new();
        private readonly List<string> _turnNames = new();
        private int _popCount;
        internal int VisibleNumbers => _popCount;

        internal BattleHudView(VisualElement root)
        {
            _root = root;
            _party = Ui.Panel(root, "battle-party", 390);
            _party.style.right = Length.Percent(4); _party.style.bottom = Length.Percent(5);
            _next = Ui.Panel(root, "turn-order");
            _next.style.right = Length.Percent(4); _next.style.top = Length.Percent(4);
            _next.style.maxWidth = Length.Percent(67);
            _order = Ui.Label(_next);
            Ui.Show(_party, false); Ui.Show(_next, false);
        }

        internal void Render(Snapshot s, UiText text)
        {
            bool battle = s.World.Battle && !s.Menus.BattleEnd.Open && !s.Menus.EscMenu;
            _turns.Clear(); int count = 0;
            if (battle)
                foreach (var b in s.Battlers)
                {
                    if (!b.Exists) continue;
                    if (!b.Dead) _turns.Add(b);
                    if (b.Index >= FirstMonster) continue;
                    if (count == _gauges.Count) _gauges.Add(new Gauge(_party));
                    _gauges[count++].Show(Name(s, text, b.Index), b);
                }
            for (int i = count; i < _gauges.Count; i++) Ui.Show(_gauges[i].Root, false);
            Ui.Show(_party, count > 0);
            _turns.Sort(CompareTurn);
            _turnNames.Clear();
            for (int i = 0; i < _turns.Count && i < 8; i++)
            {
                var b = _turns[i]; var name = Name(s, text, b.Index);
                _turnNames.Add(b.Index < FirstMonster ? name : $"[{name}]");
            }
            Ui.Show(_next, _turnNames.Count > 0);
            if (_turnNames.Count > 0) Ui.Text(_order, "Next: " + string.Join(" › ", _turnNames));
            _popCount = 0;
            if (battle)
                foreach (var n in s.Effects.Numbers)
                {
                    if (n.Age < 1 || n.Age >= n.Life || ActorOf(s, n.Battler) is not { } a) continue;
                    if (_popCount == _pops.Count) _pops.Add(new Pop(Ui.Label(_root, "ui-pop")));
                    _pops[_popCount++].Update(a, n);
                }
            for (int i = _popCount; i < _pops.Count; i++) Ui.Show(_pops[i].Label, false);
        }

        internal void Place()
        {
            if (_popCount == 0 || Ui.Camera == null) return;
            for (int i = 0; i < _popCount; i++)
            {
                var p = _pops[i];
                var at = Ui.Camera.WorldToViewportPoint(p.At);
                Ui.Show(p.Label, at.z > 0);
                p.Label.style.left = at.x * _root.layout.width - 20;
                p.Label.style.top = (1 - at.y) * _root.layout.height - p.Rise;
            }
        }

        private static int CompareTurn(Battler a, Battler b) => a.Ctb != b.Ctb ? a.Ctb.CompareTo(b.Ctb) : a.Index.CompareTo(b.Index);
        internal static string Name(Snapshot s, UiText text, int index) => index < FirstMonster && index < s.Save.Members.Count
            ? text.Member(s, index) : ActorOf(s, index) is { Model: { Length: > 0 } } a ? a.Model : $"#{index:x}";
        internal static Actor ActorOf(Snapshot s, int index)
        {
            int monster = index - FirstMonster;
            foreach (var a in s.Actors)
                if (index < FirstMonster ? a.Kind == 0 && a.Id == index + 1 : a.Kind == 1 && monster-- == 0) return a;
            return null;
        }

        private sealed class Gauge
        {
            internal readonly VisualElement Root;
            private readonly Label _label;
            private readonly VisualElement _fill;
            internal Gauge(VisualElement parent)
            {
                Root = new VisualElement { pickingMode = PickingMode.Ignore }; parent.Add(Root);
                _label = Ui.Label(Root);
                var meter = new VisualElement { pickingMode = PickingMode.Ignore }; Root.Add(meter); meter.AddToClassList("ui-gauge");
                _fill = new VisualElement { pickingMode = PickingMode.Ignore }; meter.Add(_fill); _fill.AddToClassList("ui-gauge-fill");
            }
            internal void Show(string name, Battler b)
            {
                Ui.Show(Root, true);
                float ratio = b.MaxHp == 0 ? 0 : Mathf.Clamp01((float)b.Hp / b.MaxHp);
                Ui.Text(_label, $"{name}    HP {b.Hp}/{b.MaxHp}    MP {b.Mp}/{b.MaxMp}" + (b.Dead ? "    KO" : ""));
                _fill.style.width = Length.Percent(ratio * 100);
                _fill.style.backgroundColor = ratio <= .25f ? new Color(1f, .70f, .47f) : new Color(.52f, .78f, .73f);
            }
        }

        private sealed class Pop
        {
            internal readonly Label Label;
            internal Vector3 At;
            internal float Rise;
            internal Pop(Label label) => Label = label;
            internal void Update(Actor a, BattleNumber n)
            {
                string word = n.Word switch { 0x3a => "MP", 0x3b => "Miss", 0x3c => "Immune", 0x3d => "Overkill", _ => "" };
                Ui.Text(Label, n.Digits == 0 ? word : word.Length == 0 ? n.Value.ToString() : $"{n.Value} {word}");
                At = GameStateView.FieldPoint(a.Position) + 14f * Vector3.up;
                Rise = n.Age * 1.2f;
                Label.style.opacity = Mathf.Clamp01((n.Life - n.Age) / 5f);
                Label.style.color = n.Colour == 1 ? new Color(.64f, 1f, .69f) : new Color(1f, .93f, .80f);
            }
        }
    }
}
