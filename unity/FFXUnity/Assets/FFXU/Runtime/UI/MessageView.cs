// Reference: gd-ffx godot/src/MessageView.cs (dc64581), MIT OR Apache-2.0.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using FFXU.Api;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Runtime.UI
{
    public sealed class MessageView
    {
        private static readonly string[] TitleEnglish = { "New Game", "Load" };
        private static readonly string[] TitleJapanese = { "ニューゲーム", "ロード" };
        private readonly Dictionary<int, Window> _windows = new();
        private readonly VisualElement _root;
        private readonly Ui _ui;
        private readonly VisualElement _title;
        private readonly MenuList _titleRows, _titleSettings;
        private static readonly string[] TitleSettings = { "Settings" };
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
            // FFXU's Settings on the title (lane B7): the PC menu opened on Settings; Esc and pad View do the same.
            _titleSettings = ui.Menu(_title, "title-settings");
            _titleSettings.Present(TitleSettings, -1, local: (_, click) => { if (click) Ui.Instance?.Pause.OpenSettings(); });
            Ui.Show(_title, false);
        }

        public static string LanguageCode(byte language) => language switch
        { 0 => "jp", 2 => "fr", 3 => "sp", 4 => "de", 5 => "it", 9 => "kr", 10 => "ch", _ => "us" };
        public static string Clean(string text) => new Markup(false).Format(text);

        public static (string Body, string[] Options, int Cursor) Layout(string text, int options, int choice)
        {
            var format = new Markup(true);
            if (choice < 0 || options <= 0) return (format.Format(text), Array.Empty<string>(), -1);
            var starts = new int[options];
            var ends = new int[options];
            int found = 0;
            for (int i = 0; found < options && i < text.Length; i++)
            {
                if (text[i] != '{') continue;
                if (i + 1 < text.Length && text[i + 1] == '{') { i++; continue; }
                if (i + 6 >= text.Length || text[i + 6] != '}' ||
                    !text.AsSpan(i + 1, 3).SequenceEqual("10:".AsSpan()) ||
                    !HexByte(text.AsSpan(i + 4, 2), out byte mark) || mark != 0x30 + found) continue;
                starts[found] = i;
                ends[found++] = i + 7;
            }
            var rows = new string[options];
            string body;
            if (found == options)
            {
                body = format.Format(text.Substring(0, starts[0]));
                for (int i = 0; i < options; i++)
                {
                    int end = i + 1 < options ? starts[i + 1] : text.Length;
                    rows[i] = format.Format(text.Substring(ends[i], end - ends[i]));
                }
            }
            else
            {
                // Some windows do not mark their rows; those put the options on the last lines.
                var lines = text.Trim('\r', '\n', ' ').Split('\n');
                if (options > lines.Length) return (format.Format(text), Array.Empty<string>(), -1);
                int first = lines.Length - options;
                body = format.Format(string.Join("\n", lines, 0, first));
                for (int i = 0; i < options; i++) rows[i] = format.Format(lines[first + i]);
            }
            return (body, rows, choice < options ? choice : -1);
        }

        private static bool HexByte(ReadOnlySpan<char> s, out byte value) =>
            byte.TryParse(s, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out value);

        // Low nibble of the TO pen (1 is default); use the corresponding FFXU theme colors.
        private static readonly string[] Palette = {
            null, "#8bb8ff", "#ff7777", "#85e7a6", "#ffe085", "#bd9aff", "#85e2ef", "#b6bdc9",
            "#95a5ff", "#ffc081", "#fba4d9", "#d9e8ff", "#ff9e83", "#c2eba4", "#ffffff"
        };
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        private static readonly HashSet<string> UnknownCodes = new();
        // Pen (07) arguments are logged once each, one flag per argument byte: no allocation once seen.
        private static readonly bool[] UnknownPen = new bool[256];
#endif
        /// <summary>Forgets which codes were logged, so a test's expected warning doesn't depend on test order.</summary>
        internal static void ResetUnknownLogForTest()
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            UnknownCodes.Clear();
            System.Array.Clear(UnknownPen, 0, UnknownPen.Length);
#endif
        }
        /// <summary>
        /// Logs an unhandled code once in the editor and development builds: by opcode, so a variable argument is
        /// not logged again for each value.
        /// </summary>
        private static void Unknown(ReadOnlySpan<char> token)
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            int colon = token.IndexOf(':');
            var key = colon < 0 ? token : token.Slice(0, colon);
            foreach (var known in UnknownCodes) if (key.SequenceEqual(known.AsSpan())) return;
            UnknownCodes.Add(key.ToString());
            Debug.LogWarning($"FFXU: unhandled game text code {{{token.ToString()}}}");
#endif
        }

        /// <summary>A pen code (07) whose argument is not drawn: logged once per argument (lane B16 slice 2).</summary>
        private static void UnknownPenArgument(byte arg)
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            if (UnknownPen[arg]) return;
            UnknownPen[arg] = true;
            Debug.LogWarning("FFXU: unhandled game text code {07:" + arg.ToString("x2", CultureInfo.InvariantCulture) + "}");
#endif
        }

        private sealed class Markup
        {
            private readonly bool _rich;
            private int _color;
            internal Markup(bool rich) => _rich = rich;

            internal string Format(string text)
            {
                var output = new StringBuilder();
                string color = null;
                bool align = false;
                text = text.Trim('\r', '\n', ' ');
                void Span()
                {
                    if (!_rich || color == Palette[_color]) return;
                    if (color != null) output.Append("</color>");
                    color = Palette[_color];
                    if (color != null) output.Append("<color=").Append(color).Append('>');
                }
                void EndLine()
                {
                    if (color != null) { output.Append("</color>"); color = null; }
                    if (align) { output.Append("</align>"); align = false; }
                }
                void Glyph(char c)
                {
                    if (c == '\r') return;
                    if (c == '\n') { EndLine(); output.Append(c); return; }
                    Span();
                    if (_rich && c == '<') output.Append("<noparse><</noparse>");
                    else output.Append(c);
                }
                for (int i = 0; i < text.Length; i++)
                {
                    char c = text[i];
                    if ((c == '{' || c == '}') && i + 1 < text.Length && text[i + 1] == c)
                    { Glyph(c); i++; continue; }
                    if (c != '{') { Glyph(c); continue; }
                    int end = text.IndexOf('}', i + 1);
                    if (end < 0) { Glyph(c); continue; }
                    var token = text.AsSpan(i + 1, end - i - 1);
                    i = end;
                    if ((token.Length != 2 && token.Length != 5) || !HexByte(token.Slice(0, 2), out byte code))
                    {
                        // Legacy display names (the native codec emits hex, not these aliases).
                        if (!token.SequenceEqual("COLOR".AsSpan()) && !token.SequenceEqual("END".AsSpan())) Unknown(token);
                        continue;
                    }
                    byte arg = 0;
                    if (token.Length == 5 && (token[2] != ':' || !HexByte(token.Slice(3), out arg)))
                    { Unknown(token); continue; }
                    switch (code)
                    {
                        case 0x07:
                            if (arg == 0x31 || arg == 0x38)
                            {
                                // Restarting a printed line resets its pen, not the entire message.
                                if (output.Length != 0 && output[output.Length - 1] != '\n') Glyph('\n');
                            }
                            else if (arg == 0x32)
                            {
                                // Right-aligns the rest of the line (plain text keeps it as it is).
                                if (_rich && !align) { EndLine(); output.Append("<align=right>"); align = true; }
                            }
                            else if (arg >= 0x40 && arg < 0xc0)
                            {
                                if (_rich) output.Append("<pos=").Append((arg - 0x40) * 4).Append("px>");
                                else output.Append('\t');
                            }
                            else if (arg > 0xe0 && arg < 0xf0)
                            {
                                if (_rich) output.Append("<space=").Append(arg - 0xe0).Append("px>");
                                else output.Append(' ');
                            }
                            else UnknownPenArgument(arg);
                            break;
                        case 0x0a:
                            if ((arg & 0xf) != 0) _color = (arg & 0xf) - 1;
                            break;
                        // Breaks/timers and choice markers are handled by the window; icon packets
                        // are not text. 08/0d are no-ops and the other group-4 bytes do not draw.
                        case 0x01: case 0x02: case 0x05: case 0x06: case 0x08: case 0x09:
                        case 0x0b: case 0x0c: case 0x0d: case 0x0e: case 0x0f: case 0x10: case 0x11:
                        case 0x14: case 0x15: case 0x18:
                        case 0x24: case 0x25: case 0x26: case 0x27: case 0x28: case 0x29: case 0x2a: case 0x2b:
                            break;
                        default:
                            Unknown(token);
#if UNITY_EDITOR || DEVELOPMENT_BUILD
                            // A name, number or dictionary entry (group 3) the core could not expand: show where it
                            // was in development, rather than leave a silent gap; release builds draw nothing.
                            if (code >= 0x12 && code <= 0x23)
                            {
                                Glyph('[');
                                foreach (char t in token) Glyph(t);
                                Glyph(']');
                            }
#endif
                            break;
                    }
                }
                EndLine();
                return output.ToString().Trim('\r', '\n', ' ');
            }
        }

        public static Vector2 Anchor(Vector2 view, Vector2 size, int x, int y) => new(
            Mathf.Clamp(x / 512f * view.x - size.x * 0.5f, 8, Mathf.Max(8, view.x - size.x - 8)),
            Mathf.Clamp(y / 448f * view.y - size.y - 16, 8, Mathf.Max(8, view.y - size.y - 8)));

        internal void Render(Snapshot snap, UiText text, uint hidden = 0)
        {
            Body = "";
            Choices = null;
            bool title = false;
            foreach (var w in _windows.Values) w.Seen = false;
            foreach (var m in snap.Messages)
            {
                if (m.State == 0) continue;
                // Lane B16: a chest's "Obtained X!" window the pickup toasts replace (closed by the core) is never drawn.
                if (m.Window < 32 && (hidden & (1u << m.Window)) != 0) continue;
                // test20's window 2 supplies the cursor; the visible labels are baked into the map art.
                if (snap.World.Map == 0x17 && m.Window == 2 && (m.Mode & 2) != 0 && m.Choice >= 0)
                {
                    title = true;
                    _titleRows.Present(snap.World.Language == 0 ? TitleJapanese : TitleEnglish, m.Choice, m.Window);
                    continue;
                }
                var decoded = text.Message(snap, m);
                if (decoded.Length == 0) continue;
                if (!_windows.TryGetValue(m.Window, out var w)) _windows[m.Window] = w = new Window(_root, _ui, m.Window);
                w.Seen = true;
                var layout = Layout(decoded, m.Flags >> 8, m.Choice);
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
                Body.enableRichText = true;
                Rows = ui.Menu(Panel, "choices");
                Rows.RichText = true;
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
