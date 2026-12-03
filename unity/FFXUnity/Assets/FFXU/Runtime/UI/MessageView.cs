// Reference: gd-ffx godot/src/MessageView.cs (dc64581), MIT OR Apache-2.0.
using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using FFXU.Api;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Runtime.UI
{
    public sealed class MessageView
    {
        private static readonly Regex ControlCode = new(@"\{[^}]*\}");
        private static readonly string[] TitleEnglish = { "New Game", "Load" };
        private static readonly string[] TitleJapanese = { "ニューゲーム", "ロード" };
        private readonly Dictionary<int, Window> _windows = new();
        private readonly VisualElement _root;
        private readonly Ui _ui;
        private readonly VisualElement _title;
        private readonly MenuList _titleRows;
        internal MenuList Choices { get; private set; }
        internal MenuList TitleChoices => _titleRows;
        internal string Body { get; private set; } = "";

        internal MessageView(VisualElement root, Ui ui)
        {
            _root = root;
            _ui = ui;
            _title = Ui.Panel(root, "title-menu", 390);
            // The classic title backdrop contains the old labels baked into its right side.
            _title.style.right = 0;
            _title.style.bottom = Length.Percent(33);
            _title.style.minHeight = 120;
            _title.style.backgroundColor = (Color)new Color32(12, 26, 48, 255);
            _titleRows = ui.Menu(_title, "title-choices");
            Ui.Show(_title, false);
        }

        public static string LanguageCode(byte language) => language switch
        { 0 => "jp", 2 => "fr", 3 => "sp", 4 => "de", 5 => "it", 9 => "kr", 10 => "ch", _ => "us" };
        public static string Clean(string text) => ControlCode.Replace(text, "").Trim('\n', ' ');

        public static (string Body, string[] Options, int Cursor) Layout(string text, int options, int choice)
        {
            text = Clean(text);
            var lines = text.Split('\n');
            if (choice < 0 || options <= 0 || options > lines.Length) return (text, Array.Empty<string>(), -1);
            int first = lines.Length - options;
            var rows = new string[options];
            for (int i = 0; i < options; i++) rows[i] = lines[first + i].Trim();
            return (string.Join("\n", lines, 0, first).TrimEnd('\n', ' '), rows, choice < options ? choice : -1);
        }

        public static Vector2 Anchor(Vector2 view, Vector2 size, int x, int y) => new(
            Mathf.Clamp(x / 512f * view.x - size.x * 0.5f, 8, Mathf.Max(8, view.x - size.x - 8)),
            Mathf.Clamp(y / 448f * view.y - size.y - 16, 8, Mathf.Max(8, view.y - size.y - 8)));

        internal void Render(Snapshot snap, UiText text)
        {
            Body = "";
            Choices = null;
            bool title = false;
            foreach (var w in _windows.Values) w.Seen = false;
            foreach (var m in snap.Messages)
            {
                if (m.State == 0) continue;
                // test20's window 2 supplies the cursor; the visible labels are baked into the map art.
                if (snap.World.Map == 0x17 && m.Window == 2 && (m.Mode & 2) != 0 && m.Choice >= 0)
                {
                    title = true;
                    _titleRows.Present(snap.World.Language == 0 ? TitleJapanese : TitleEnglish, m.Choice, m.Window);
                    continue;
                }
                if (m.Text.Length == 0) continue;
                if (!_windows.TryGetValue(m.Window, out var w)) _windows[m.Window] = w = new Window(_root, _ui, m.Window);
                w.Seen = true;
                var layout = Layout(text.Raw(m.Text), m.Flags >> 8, m.Choice);
                Ui.Text(w.Body, layout.Body);
                Ui.Show(w.Body, layout.Body.Length != 0);
                Ui.Show(w.Rows.Root, layout.Options.Length > 0);
                w.Rows.Present(layout.Options, layout.Cursor, m.Window);
                Ui.Show(w.Panel, true);
                w.Panel.style.opacity = m.State == 2 ? 1 : 0.65f;
                w.X = m.X; w.Y = m.Y; w.Place();
                Body = layout.Body;
                if (layout.Options.Length > 0) Choices = w.Rows;
            }
            Ui.Show(_title, title);
            if (!title) _titleRows.Present(Array.Empty<string>(), -1);
            foreach (var w in _windows.Values) if (!w.Seen) Ui.Show(w.Panel, false);
        }

        private sealed class Window
        {
            internal readonly VisualElement Panel, Root;
            internal readonly Label Body;
            internal readonly MenuList Rows;
            internal int X, Y;
            internal bool Seen;
            internal Window(VisualElement root, Ui ui, int id)
            {
                Root = root;
                Panel = Ui.Panel(root, "message-" + id);
                Panel.style.minWidth = 280;
                Panel.style.maxWidth = Length.Percent(68);
                Body = Ui.Label(Panel);
                Rows = ui.Menu(Panel, "choices");
                Panel.RegisterCallback<GeometryChangedEvent>(_ => Place());
                Root.RegisterCallback<GeometryChangedEvent>(_ => Place());
            }
            internal void Place()
            {
                var size = Panel.layout.size;
                var view = Root.layout.size;
                if (!Seen || !float.IsFinite(size.x + size.y + view.x + view.y)) return;
                var at = Anchor(view, size, X, Y);
                Panel.style.left = at.x;
                Panel.style.top = at.y;
            }
        }
    }
}
