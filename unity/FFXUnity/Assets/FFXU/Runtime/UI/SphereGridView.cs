using System.Collections.Generic;
using FFXU.Api;
using FFXU.Runtime;
using FFXU.Runtime.UI.SphereGrid;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Runtime.UI
{
    /// <summary>
    /// The sphere grid screen: the game runs it (its PS2 screen), FFXU draws it. The grid is drawn around the node
    /// under the game's cursor at the game's zoom level, eased between the game's updates; the open list panel and
    /// the node's help line come from the native panel record (lane B32). Plain and readable first; a polish lane
    /// adds the game's art.
    /// </summary>
    internal sealed class SphereGridView
    {
        /// <summary>Pixels per game coordinate unit at zoom 1 (the game's zoom scale is 1, 0.5, 0.25, 0.125).</summary>
        internal const float BaseScale = 1f;
        /// <summary>Seconds of the view's ease toward the cursor and the zoom level (about 0.25 s to settle).</summary>
        internal const float EaseTime = 0.075f;
        private const int MaxRows = 16;

        private readonly VisualElement _surface;
        private readonly Label _title, _help;
        private readonly VisualElement _panelBox;
        private readonly List<PanelRow> _rows = new();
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
        private ulong _panelKey;
        private bool _hasPanelKey;
        private readonly byte[] _helpShown = new byte[SphereGridPanel.HelpBytes];
        private int _helpShownLength = -1;
        private int _titleMember = int.MinValue, _titleKind = int.MinValue;
        private int _shownRows;
        private int _firstRow;
        private int _rowCursor = int.MinValue;
        private int _rowIconAtlasVersion = -1;
        private readonly List<string> _rowNames = new();
        private readonly List<int> _rowIcons = new();
        private string _panelHelp = "";
        private readonly bool _cost;
        private long _costTicks;
        private int _costFrames;
        private double _costMs;

        internal SphereGridView(VisualElement root)
        {
            _surface = new VisualElement { name = "sphere-grid", pickingMode = PickingMode.Ignore };
            _surface.AddToClassList("ui-dimmer");
            _surface.generateVisualContent += Draw;
            root.Add(_surface);
            var box = Ui.Panel(_surface, "sphere-title", 760);
            box.style.left = 30; box.style.top = 24;
            _title = Ui.Label(box, "ui-title");
            _help = Ui.Label(box);
            _help.style.fontSize = 18;
            _help.style.whiteSpace = WhiteSpace.Normal;
            _panelBox = Ui.Panel(_surface, "sphere-panel", 380);
            _panelBox.style.right = 24; _panelBox.style.top = 110; _panelBox.style.maxHeight = 560;
            Ui.Show(_panelBox, false);
            Ui.Show(_surface, false);
            _cost = GameSettings.Flag("sphere-grid-cost");
        }

        /// <summary>For the checks: the panel record read (the view's own copy).</summary>
        internal SphereGridPanel Panel => _panel;
        /// <summary>For the checks: the drawn centre in game coordinates and the pixels per game unit.</summary>
        internal Vector2 ViewCenter => _center;
        internal float ViewScale => _scale;
        /// <summary>For the checks: whether the opt-in render-cost measurement is on (zero overhead when off).</summary>
        internal bool CostMeasuring => _cost;
        internal double LastCostMs => _costMs;

        internal void Render(Snapshot s, UiText text, bool open)
        {
            if (!_cost) { RenderInner(s, text, open); return; }
            long start = System.Diagnostics.Stopwatch.GetTimestamp();
            RenderInner(s, text, open);
            _costTicks += System.Diagnostics.Stopwatch.GetTimestamp() - start;
            if (++_costFrames < 300) return;
            _costMs = _costTicks * 1000.0 / (System.Diagnostics.Stopwatch.Frequency * _costFrames);
            Debug.Log($"ffx sphere grid: render+draw cost mean {_costMs:F3} ms over {_costFrames} frames");
            _costTicks = 0;
            _costFrames = 0;
        }

        private void RenderInner(Snapshot s, UiText text, bool open)
        {
            var g = s.SphereGrid;
            bool show = open && g.Open;
            Ui.Show(_surface, show);
            if (!show)
            {
                _viewValid = false;
                _hasPanelKey = false;
                _helpShownLength = -1;
                _titleMember = _titleKind = int.MinValue;
                Ui.Show(_panelBox, false);
                return;
            }

            var game = text.Game;
            int bytes = game == null ? 0 : game.SphereGridPanel(_record);
            bool panelRead = bytes >= SphereGridPanel.Bytes && _panel.Parse(_record, bytes);
            if (!panelRead || !_panel.Open)
            {
                _panel.Close();
                Ui.Show(_panelBox, false);
            }

            CopyGeometry(s);
            _cursor = g.Cursor;
            _member = g.Current;
            _chrNode = panelRead ? _panel.ChrNode : -1;

            var node = g.Cursor < g.Nodes.Count ? g.Nodes[g.Cursor] : null;
            int kind = node == null ? 0xffff : node.Kind;
            if (g.Current != _titleMember || kind != _titleKind)
            {
                // The title is built only when the character or the node's kind changes (no string a frame).
                _titleMember = g.Current;
                _titleKind = kind;
                var named = kind == 0xffff ? "" : text.Grid(kind);
                Ui.Text(_title, $"Sphere Grid / {text.Member(s, g.Current)}" + (named.Length == 0 ? "" : $"   ▸ {named}"));
            }

            Vector2 target = _cursor >= 0 && _cursor < _xy.Count ? _xy[_cursor] : _center;
            float zoom = panelRead && _panel.Open ? SphereGridPanel.ZoomScale(_panel.Zoom) : 1f;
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

            if (panelRead)
            {
                if (_panel.Open) RenderPanel(text);
                // Decoded only when the game's help bytes change, not every update (a decode allocates).
                if (!SameHelp())
                {
                    _helpShownLength = _panel.HelpLength;
                    System.Array.Copy(_panel.Help, _helpShown, _panel.HelpLength);
                    _panelHelp = _panel.HelpLength > 0 ? Decode(text, _panel.Help, _panel.HelpLength) : "";
                }
                Ui.Text(_help, _panelHelp);
            }
            else Ui.Text(_help, "");

            _surface.MarkDirtyRepaint();
        }

        private static string Decode(UiText text, byte[] bytes, int length)
        {
            var copy = new byte[length];
            System.Array.Copy(bytes, copy, length);
            return text.Raw(copy);
        }

        private bool SameHelp()
        {
            if (_helpShownLength != _panel.HelpLength) return false;
            for (int i = 0; i < _helpShownLength; i++)
                if (_helpShown[i] != _panel.Help[i]) return false;
            return true;
        }

        private static ulong Mix(ulong h, ulong v) => unchecked((h ^ v) * 1099511628211UL);

        /// <summary>
        /// What the panel's rows show (not the update counter, the cursor or the scroll animation): the rows are
        /// rebuilt, and their names decoded, only when this changes.
        /// </summary>
        internal static ulong PanelKey(SphereGridPanel p)
        {
            ulong h = 14695981039346656037UL;
            h = Mix(h, (ulong)(ushort)p.Panel);
            h = Mix(h, (ulong)(ushort)p.First);
            h = Mix(h, (ulong)(ushort)p.Count);
            h = Mix(h, (ulong)(ushort)p.Rows);
            h = Mix(h, p.Columns);
            h = Mix(h, (ulong)p.EntryCount);
            for (int i = 0; i < p.EntryCount; i++)
            {
                var e = p.Entries[i];
                h = Mix(h, e.A);
                h = Mix(h, e.B);
                h = Mix(h, e.Locked ? 1UL : 0UL);
                h = Mix(h, (ulong)e.NameLength);
                for (int k = 0; k < e.NameLength; k++) h = Mix(h, e.Name[k]);
            }
            return h;
        }

        /// <summary>
        /// A panel row's name from the source the game uses for that panel: menu text 9 on panels 6/7/9/10/11, the
        /// item id B on panel 8 and the command id A on panels 2..5. No name is guessed: a missing one reads as the
        /// row's id, blank for the game's empty ids.
        /// </summary>
        internal static string RowName(int panel, uint a, uint b, string nativeName, string abilityName, string itemName)
        {
            string name;
            uint id;
            if (SphereGridPanel.MenuTextPanel(panel)) { name = nativeName; id = b; }
            else if (panel == SphereGridPanel.ItemsPanel) { name = itemName; id = b; }
            else if (SphereGridPanel.AbilityPanel(panel)) { name = abilityName; id = a; }
            else { name = ""; id = b; }
            if (name.Length > 0) return name;
            return id == 0 || UiText.Empty((int)id) ? "" : $"#{id}";
        }

        private void RenderPanel(UiText text)
        {
            ulong key = PanelKey(_panel);
            if (!_hasPanelKey || key != _panelKey || (_panel.Panel == SphereGridPanel.ItemsPanel && _rowIconAtlasVersion != ItemIcons.AtlasVersion))
            {
                _panelKey = key;
                _hasPanelKey = true;
                _rowIconAtlasVersion = ItemIcons.AtlasVersion;
                _rowCursor = int.MinValue;
                int page = Mathf.Max(1, (int)_panel.Rows) * Mathf.Max(1, (int)_panel.Columns);
                _firstRow = Mathf.Clamp(_panel.First, 0, Mathf.Max(0, _panel.EntryCount - 1));
                _shownRows = Mathf.Clamp(Mathf.Min(page, _panel.EntryCount - _firstRow), 0, MaxRows);
                while (_rows.Count < _shownRows) _rows.Add(new PanelRow(_panelBox));
                _rowNames.Clear();
                _rowIcons.Clear();
                for (int i = 0; i < _shownRows; i++)
                {
                    int index = _firstRow + i;
                    var entry = _panel.Entries[index];
                    string nativeName = entry.NameLength > 0 ? Decode(text, entry.Name, entry.NameLength) : "";
                    string abilityName = SphereGridPanel.AbilityPanel(_panel.Panel) && entry.A != 0
                        ? text.Kernel((int)entry.A) : "";
                    string itemName = _panel.Panel == SphereGridPanel.ItemsPanel && entry.B != 0
                        ? text.Kernel((int)entry.B) : "";
                    _rowNames.Add(RowName(_panel.Panel, entry.A, entry.B, nativeName, abilityName, itemName));
                    _rowIcons.Add(_panel.Panel == SphereGridPanel.ItemsPanel && entry.B != 0
                        ? ItemIcons.IconOf((int)entry.B) : -1);
                }
                for (int i = 0; i < _rows.Count; i++)
                {
                    var row = _rows[i];
                    Ui.Show(row.Root, i < _shownRows);
                    if (i >= _shownRows) continue;
                    row.Icon.SetIcon(_rowIcons[i]);
                }
            }
            if (_rowCursor != _panel.Cursor)
            {
                _rowCursor = _panel.Cursor;
                for (int i = 0; i < _shownRows; i++)
                {
                    int index = _firstRow + i;
                    var entry = _panel.Entries[index];
                    bool cursor = index == _panel.Cursor;
                    var row = _rows[i];
                    row.Mark.text = cursor ? "▸" : "";
                    row.Label.text = _rowNames[i];
                    row.Root.style.backgroundColor = cursor ? new Color(0.18f, 0.35f, 0.38f) : new Color(0, 0, 0, 0);
                    var fg = entry.Locked ? new Color(0.55f, 0.6f, 0.6f) : new Color(0.95f, 0.96f, 0.92f);
                    row.Mark.style.color = fg;
                    row.Label.style.color = fg;
                }
            }
            Ui.Show(_panelBox, _panel.Shown && _panel.EntryCount > 0);
        }

        private sealed class PanelRow
        {
            internal readonly VisualElement Root;
            internal readonly Label Mark, Label;
            internal readonly ItemIconElement Icon;

            internal PanelRow(VisualElement parent)
            {
                Root = new VisualElement { pickingMode = PickingMode.Ignore };
                Root.style.flexDirection = FlexDirection.Row;
                Root.style.alignItems = Align.Center;
                Root.style.paddingTop = 3; Root.style.paddingBottom = 3;
                Root.style.paddingLeft = 8; Root.style.paddingRight = 8;
                Mark = Ui.Label(Root);
                Mark.style.width = 18;
                Mark.style.flexShrink = 0;
                Mark.style.marginTop = 0; Mark.style.marginBottom = 0;
                Mark.style.paddingTop = 0; Mark.style.paddingBottom = 0;
                Icon = new ItemIconElement();
                Root.Add(Icon);
                Label = Ui.Label(Root);
                Label.style.flexGrow = 1;
                Label.style.flexShrink = 1;
                Label.style.marginTop = 0; Label.style.marginBottom = 0;
                Label.style.paddingTop = 0; Label.style.paddingBottom = 0;
                Label.style.whiteSpace = WhiteSpace.Normal;
                parent.Add(Root);
            }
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
            // The cost seam counts the drawing too (the Painter2D paths are this view's main cost).
            if (!_cost) { DrawInner(context); return; }
            long start = System.Diagnostics.Stopwatch.GetTimestamp();
            DrawInner(context);
            _costTicks += System.Diagnostics.Stopwatch.GetTimestamp() - start;
        }

        private void DrawInner(MeshGenerationContext context)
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