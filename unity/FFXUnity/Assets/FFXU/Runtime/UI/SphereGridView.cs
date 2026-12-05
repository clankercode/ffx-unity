using System.Collections.Generic;
using FFXU.Api;
using FFXU.Runtime.UI.SphereGrid;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Runtime.UI
{
    /// <summary>
    /// The sphere grid screen: the game runs it (its PS2 screen), FFXU draws it. The grid is drawn around the node
    /// under the game's cursor at the game's zoom level, eased between the game's updates. Plain and readable first;
    /// a polish lane adds the game's art.
    /// </summary>
    internal sealed class SphereGridView
    {
        /// <summary>Pixels per game coordinate unit at zoom 1 (the game's zoom scale is 1, 0.5, 0.25, 0.125).</summary>
        internal const float BaseScale = 1f;
        /// <summary>Seconds of the view's ease toward the cursor and the zoom level (about 0.25 s to settle).</summary>
        internal const float EaseTime = 0.075f;

        private readonly VisualElement _surface;
        private readonly Label _title;
        private readonly SphereGridPanel _panel = new();
        private readonly byte[] _record = new byte[SphereGridPanel.Bytes];
        private readonly List<Vector2> _xy = new();
        private readonly List<ushort> _kind = new(), _flags = new();
        private readonly List<int> _links = new();
        private int _cursor = -1, _member = -1, _chrNode = -1;
        private uint _copiedUpdate = uint.MaxValue;
        private int _copiedNodes = -1;
        private bool _viewValid;
        private Vector2 _center;
        private float _scale = BaseScale;

        internal SphereGridView(VisualElement root)
        {
            _surface = new VisualElement { name = "sphere-grid", pickingMode = PickingMode.Ignore };
            _surface.AddToClassList("ui-dimmer");
            _surface.generateVisualContent += Draw;
            root.Add(_surface);
            var box = Ui.Panel(_surface, "sphere-title", 760);
            box.style.left = 30; box.style.top = 24;
            _title = Ui.Label(box, "ui-title");
            Ui.Show(_surface, false);
        }

        /// <summary>For the checks: the panel record read (the view's own copy).</summary>
        internal SphereGridPanel Panel => _panel;
        /// <summary>For the checks: the drawn centre in game coordinates and the pixels per game unit.</summary>
        internal Vector2 ViewCenter => _center;
        internal float ViewScale => _scale;

        internal void Render(Snapshot s, UiText text, bool open)
        {
            var g = s.SphereGrid;
            bool show = open && g.Open;
            Ui.Show(_surface, show);
            if (!show)
            {
                _viewValid = false;
                return;
            }

            var game = text.Game;
            int bytes = game == null ? 0 : game.SphereGridPanel(_record);
            bool stateRead = bytes >= SphereGridPanel.Bytes && _panel.Parse(_record, bytes);
            _chrNode = stateRead ? _panel.ChrNode : -1;

            CopyGeometry(s);
            _cursor = g.Cursor;
            _member = g.Current;
            var node = g.Cursor < g.Nodes.Count ? g.Nodes[g.Cursor] : null;
            var named = node == null || node.Kind == 0xffff ? "" : text.Grid(node.Kind);
            Ui.Text(_title, $"Sphere Grid / {text.Member(s, g.Current)}" + (named.Length == 0 ? "" : $"   ▸ {named}"));

            Vector2 target = _cursor >= 0 && _cursor < _xy.Count ? _xy[_cursor] : _center;
            float zoom = stateRead && _panel.Open ? SphereGridPanel.ZoomScale(_panel.Zoom) : 1f;
            float targetScale = BaseScale * zoom;
            float dt = Time.unscaledDeltaTime;
            if (!_viewValid)
            {
                _center = target;
                _scale = targetScale;
                _viewValid = true;
            }
            else
            {
                float k = 1f - Mathf.Exp(-dt / EaseTime);
                _center = Vector2.Lerp(_center, target, k);
                _scale = Mathf.Lerp(_scale, targetScale, k);
            }
            _surface.MarkDirtyRepaint();
        }

        private void CopyGeometry(Snapshot s)
        {
            var g = s.SphereGrid;
            if (_copiedUpdate == s.Update && _copiedNodes == g.Nodes.Count && _xy.Count == g.Nodes.Count) return;
            _copiedUpdate = s.Update;
            _copiedNodes = g.Nodes.Count;
            _xy.Clear(); _kind.Clear(); _flags.Clear(); _links.Clear();
            foreach (var n in g.Nodes)
            {
                _xy.Add(new Vector2(n.X, n.Y));
                _kind.Add(n.Kind);
                _flags.Add(n.Flags);
            }
            foreach (var link in g.Links)
            {
                if (link.A < _xy.Count && link.B < _xy.Count) { _links.Add(link.A); _links.Add(link.B); }
            }
        }

        private static Color KindColor(ushort kind)
        {
            if (kind == 0xffff) return new Color(0.20f, 0.25f, 0.28f);
            float hue = Mathf.Repeat(kind * 0.61803398875f, 1f);
            return Color.HSVToRGB(hue, 0.55f, 0.9f);
        }

        /// <summary>A game node's point on the surface: the origin, plus its offset from the view centre at the
        /// view's scale (pixels per game coordinate unit).</summary>
        internal static Vector2 Map(Vector2 node, Vector2 center, float scale, Vector2 origin) =>
            origin + (node - center) * scale;

        private void Draw(MeshGenerationContext context)
        {
            if (_xy.Count == 0) return;
            var area = _surface.contentRect;
            if (area.width <= 1 || area.height <= 1) return;
            Vector2 origin = area.center + new Vector2(0, 20);
            Vector2 At(int i) => Map(_xy[i], _center, _scale, origin);
            var pencil = context.painter2D;

            pencil.lineWidth = 1;
            pencil.strokeColor = new Color(0.35f, 0.63f, 0.60f, 0.8f);
            for (int i = 0; i + 1 < _links.Count; i += 2)
            {
                var a = At(_links[i]);
                var b = At(_links[i + 1]);
                if (Mathf.Max(a.x, b.x) < 0 || Mathf.Min(a.x, b.x) > area.width
                    || Mathf.Max(a.y, b.y) < 0 || Mathf.Min(a.y, b.y) > area.height) continue;
                pencil.BeginPath(); pencil.MoveTo(a); pencil.LineTo(b); pencil.Stroke();
            }

            for (int i = 0; i < _xy.Count; i++)
            {
                var at = At(i);
                if (at.x < -16 || at.x > area.width + 16 || at.y < -16 || at.y > area.height + 16) continue;
                bool lit = _member >= 0 && _member < 8 && (_flags[i] & (1 << (8 + _member))) != 0;
                var color = KindColor(_kind[i]);
                color = lit ? Color.Lerp(color, Color.white, 0.45f) : color * 0.55f;
                color.a = 1f;
                pencil.fillColor = color;
                pencil.BeginPath(); pencil.Arc(at, i == _cursor ? 6f : 4f, 0, 360); pencil.Fill();
            }

            if (_chrNode >= 0 && _chrNode < _xy.Count)
            {
                pencil.strokeColor = new Color(0.55f, 1f, 0.65f, 0.95f);
                pencil.lineWidth = 2;
                pencil.BeginPath(); pencil.Arc(At(_chrNode), 10f, 0, 360); pencil.Stroke();
            }
            if (_cursor >= 0 && _cursor < _xy.Count)
            {
                pencil.strokeColor = new Color(1f, 0.85f, 0.45f, 1f);
                pencil.lineWidth = 2;
                pencil.BeginPath(); pencil.Arc(At(_cursor), 9f, 0, 360); pencil.Stroke();
            }
        }
    }
}