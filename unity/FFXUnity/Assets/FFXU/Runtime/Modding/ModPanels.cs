// FFXU (lane B62, lua-mods): the mods' overlay panels.
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Modding
{
    /// <summary>
    /// One small panel per mod (<c>ffxu.ui.panel</c>): a title and up to 16 lines (and one that says how many more
    /// there were), stacked down the left side under the booster badges, in the mods' load order. Its own UI document (sorted under the menus), hidden with the other
    /// overlays while a menu, the map, a movie or a save screen is up. Labels are rebuilt only when their text changed.
    /// </summary>
    internal sealed class ModPanels
    {
        private const float Left = 30, Top = 140, Width = 300;
        private static readonly Color Back = new Color32(10, 26, 38, 200), Edge = new Color32(132, 200, 186, 255),
            TitleColor = new Color32(170, 228, 214, 255), TextColor = new Color32(240, 242, 232, 255);

        private sealed class Panel
        {
            internal VisualElement Root;
            internal Label Title;
            internal readonly List<Label> Lines = new List<Label>();
            internal int Shown;
        }

        private readonly Dictionary<string, Panel> _panels = new Dictionary<string, Panel>();
        private readonly List<string> _order = new List<string>();
        private VisualElement _column;
        private GameObject _host;
        private PanelSettings _settings;
        private bool _hidden;

        /// <summary>How many panels are up (for the self-test).</summary>
        internal int Count => _panels.Count;

        /// <summary>The text of a mod's panel (title, then lines), or null: for the self-test.</summary>
        internal string Text(string id)
        {
            if (!_panels.TryGetValue(id, out var p)) return null;
            var b = new System.Text.StringBuilder(p.Title.text);
            for (int i = 0; i < p.Shown; i++) b.Append('\n').Append(p.Lines[i].text);
            return b.ToString();
        }

        internal void Set(string id, string title, IReadOnlyList<string> lines, IReadOnlyList<string> order)
        {
            if (title == null) { Remove(id); return; }
            if (_column == null) Build();
            if (!_panels.TryGetValue(id, out var p))
            {
                p = new Panel { Root = new VisualElement { pickingMode = PickingMode.Ignore } };
                var s = p.Root.style;
                s.backgroundColor = Back;
                s.borderLeftWidth = 3; s.borderLeftColor = Edge;
                s.borderTopRightRadius = s.borderBottomRightRadius = 6;
                s.paddingLeft = 10; s.paddingRight = 10; s.paddingTop = 6; s.paddingBottom = 7;
                s.marginBottom = 6;
                s.width = Width;
                p.Title = NewLabel(p.Root, 15, TitleColor, FontStyle.Bold);
                _panels[id] = p;
                Place(order);
            }
            if (p.Title.text != title) p.Title.text = title;
            int n = lines?.Count ?? 0;
            for (int i = 0; i < n; i++)
            {
                if (i >= p.Lines.Count) p.Lines.Add(NewLabel(p.Root, 14, TextColor, FontStyle.Normal));
                var label = p.Lines[i];
                if (label.text != lines[i]) label.text = lines[i];
                if (i >= p.Shown) label.style.display = DisplayStyle.Flex;
            }
            for (int i = n; i < p.Shown; i++) p.Lines[i].style.display = DisplayStyle.None;
            p.Shown = n;
        }

        private static Label NewLabel(VisualElement parent, int size, Color color, FontStyle weight)
        {
            var l = new Label { pickingMode = PickingMode.Ignore, enableRichText = false };
            l.style.fontSize = size;
            l.style.color = color;
            l.style.unityFontStyleAndWeight = weight;
            l.style.whiteSpace = WhiteSpace.Normal;
            l.style.marginLeft = l.style.marginRight = l.style.marginTop = l.style.marginBottom = 0;
            l.style.paddingLeft = l.style.paddingRight = l.style.paddingTop = l.style.paddingBottom = 0;
            parent.Add(l);
            return l;
        }

        private void Remove(string id)
        {
            if (!_panels.TryGetValue(id, out var p)) return;
            p.Root.RemoveFromHierarchy();
            _panels.Remove(id);
        }

        /// <summary>The panels in the mods' load order.</summary>
        private void Place(IReadOnlyList<string> order)
        {
            _order.Clear();
            foreach (var id in order) if (_panels.ContainsKey(id)) _order.Add(id);
            foreach (var id in _panels.Keys) if (!_order.Contains(id)) _order.Add(id);
            foreach (var id in _order) _column.Add(_panels[id].Root); // Add moves an element already there to the end
        }

        internal void Hide(bool hidden)
        {
            _hidden = hidden;
            if (_column == null) return;
            var want = hidden ? DisplayStyle.None : DisplayStyle.Flex;
            if (_column.style.display != want) _column.style.display = want;
        }

        private void Build()
        {
            _settings = ScriptableObject.CreateInstance<PanelSettings>();
            _settings.scaleMode = PanelScaleMode.ScaleWithScreenSize;
            _settings.referenceResolution = new Vector2Int(1280, 720);
            _settings.screenMatchMode = PanelScreenMatchMode.Expand;
            _settings.sortingOrder = FFXU.Runtime.UI.PanelSortOrder.ModPanels; // over the world and airship UI, under FFXU's game UI and menus
            _settings.themeStyleSheet = Resources.Load<ThemeStyleSheet>("StateOverlayTheme");
            _host = new GameObject("FFXU mod panels");
            Object.DontDestroyOnLoad(_host);
            var doc = _host.AddComponent<UIDocument>();
            doc.panelSettings = _settings;
            var root = doc.rootVisualElement;
            root.pickingMode = PickingMode.Ignore;
            _column = new VisualElement { pickingMode = PickingMode.Ignore };
            _column.style.position = Position.Absolute;
            _column.style.left = Left;
            _column.style.top = Top;
            _column.style.flexDirection = FlexDirection.Column;
            if (_hidden) _column.style.display = DisplayStyle.None;
            root.Add(_column);
        }

        internal void Dispose()
        {
            _panels.Clear();
            if (_host != null) Object.Destroy(_host);
            if (_settings != null) Object.Destroy(_settings);
            _host = null;
            _settings = null;
            _column = null;
        }
    }
}
