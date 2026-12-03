using System.Collections.Generic;
using FFXU.Api;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Runtime.UI
{
    internal sealed class SphereGridView
    {
        private readonly VisualElement _surface;
        private SphereGrid _state;
        private readonly Label _title;
        private readonly List<Vector2> _xy = new();
        private int _cursor = -1, _member = -1;
        private Vector2 _min, _max;

        internal SphereGridView(VisualElement root)
        {
            _surface = new VisualElement { name = "sphere-grid", pickingMode = PickingMode.Ignore };
            _surface.AddToClassList("ui-dimmer");
            _surface.generateVisualContent += Draw;
            root.Add(_surface);
            var box = Ui.Panel(_surface, "sphere-title", 440);
            box.style.left = 30; box.style.top = 24;
            _title = Ui.Label(box, "ui-title");
            Ui.Show(_surface, false);
        }

        internal void Render(Snapshot s, UiText text, bool open)
        {
            var g = s.SphereGrid;
            Ui.Show(_surface, open && g.Open);
            if (!open || !g.Open) { _state = null; return; }
            var node = g.Cursor < g.Nodes.Count ? g.Nodes[g.Cursor] : null;
            var named = node == null || node.Kind == 0xffff ? "" : text.Grid(node.Kind);
            Ui.Text(_title, $"Sphere Grid / {text.Member(s, g.Current)}" + (named.Length == 0 ? "" : $"   ▸ {named}"));
            // Snapshot buffers are reused. Copy just the geometry while producing render data.
            _xy.Clear();
            _min = Vector2.one * float.MaxValue; _max = Vector2.one * float.MinValue;
            foreach (var n in g.Nodes)
            {
                var v = new Vector2(n.X, n.Y);
                _xy.Add(v); _min = Vector2.Min(_min, v); _max = Vector2.Max(_max, v);
            }
            _state = g; _cursor = g.Cursor; _member = g.Current;
            _surface.MarkDirtyRepaint();
        }

        private void Draw(MeshGenerationContext context)
        {
            if (_state == null || _xy.Count == 0) return;
            var area = _surface.contentRect;
            var extent = Vector2.Max(Vector2.one, _max - _min);
            var scale = Mathf.Min((area.width - 80) / extent.x, (area.height - 110) / extent.y);
            if (scale <= 0) return;
            Vector2 At(int i) => new Vector2(area.center.x, area.center.y + 22) + (_xy[i] - (_min + _max) / 2) * scale;
            var pencil = context.painter2D;
            pencil.strokeColor = new Color(0.35f, 0.63f, 0.60f, 0.8f);
            pencil.lineWidth = 1;
            foreach (var link in _state.Links)
            {
                if (link.A >= _xy.Count || link.B >= _xy.Count) continue;
                pencil.BeginPath(); pencil.MoveTo(At(link.A)); pencil.LineTo(At(link.B)); pencil.Stroke();
            }
            for (int i = 0; i < _xy.Count; i++)
            {
                bool lit = _member < 8 && (_state.Nodes[i].Flags & (1 << (8 + _member))) != 0;
                pencil.fillColor = i == _cursor ? new Color(1, .82f, .54f) : lit ? new Color(.56f, .91f, .80f) : new Color(.30f, .52f, .59f);
                pencil.BeginPath(); pencil.Arc(At(i), i == _cursor ? 6 : 2.7f, 0, 360); pencil.Fill();
            }
        }
    }
}
