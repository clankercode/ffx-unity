// Reference: gd-ffx godot/src/MessageView.cs (dc64581), MIT OR Apache-2.0.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using FFXU.Api;
using FFXU.Runtime.UI.Text;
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
        private VisualElement _party;
        private readonly Func<Rect> _partyRect;
        private static readonly string[] TitleSettings = { "Settings" };
        internal MenuList Choices { get; private set; }
        internal MenuList TitleChoices => _titleRows;
        internal string Body { get; private set; } = "";
        /// <summary>For the checks: the opacity window <paramref name="id"/> is drawn at (-1 when not shown).</summary>
        internal float OpacityForTest(int id) =>
            _windows.TryGetValue(id, out var w) && w.Shown ? w.Panel.resolvedStyle.opacity : -1;
        /// <summary>For the checks: how far the game has opened window <paramref name="id"/> (0..1; -1 unknown).</summary>
        internal float OpennessForTest(int id) => _windows.TryGetValue(id, out var w) && w.Shown ? w.Openness : -1;
        /// <summary>For the checks: the drawn panel box and viewport size for window <paramref name="id"/>.</summary>
        internal bool BoundsForTest(int id, out Rect panel, out Vector2 view)
        {
            if (_windows.TryGetValue(id, out var w) && w.Shown)
            {
                panel = w.Panel.layout;
                view = w.Root.layout.size;
                return true;
            }
            panel = default; view = default;
            return false;
        }

        internal MessageView(VisualElement root, Ui ui)
        {
            root = Ui.Safe(root); // lane B11: the title menu and the game's message windows map into the safe area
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
            _partyRect = PartyRect;
            _party = root.Q("battle-party");
            if (_party != null)
                _party.RegisterCallback<GeometryChangedEvent>(_ => PlaceShown());
        }

        private Rect PartyRect()
        {
            if (_party == null) _party = _root.Q("battle-party");
            if (_party == null || _party.style.display.value == DisplayStyle.None) return default;
            var r = _party.layout;
            if (!float.IsFinite(r.x + r.y + r.width + r.height) || r.width <= 0 || r.height <= 0) return default;
            if (_party.parent != null && _party.parent != _root)
            {
                var p = _party.parent.layout;
                if (float.IsFinite(p.x + p.y)) { r.x += p.x; r.y += p.y; }
            }
            return r;
        }

        private void PlaceShown()
        {
            foreach (var w in _windows.Values)
                if (w.Shown && w.UseFrameRect) w.Place();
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
        // Index 6 (code low nibble 7, pen 0x56): the game's own text uses it only around each Al Bhed Primer letter
        // ("{0a:97}X{0a:41}" in the event texts), and its Al Bhed windows draw known letters and names in it, so FFXU
        // draws it pink (lane B47; cyan before, which no game text needed).
        private static readonly string[] Palette = {
            null, "#8bb8ff", "#ff7777", "#85e7a6", "#ffe085", "#bd9aff", "#ff8be0", "#b6bdc9",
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
                bool digitCursor = false;
                text = text.Trim('\r', '\n', ' ');
                void Span()
                {
                    if (!_rich || digitCursor || color == Palette[_color]) return;
                    if (color != null) output.Append("</color>");
                    color = Palette[_color];
                    if (color != null) output.Append("<color=").Append(color).Append('>');
                }
                void BeginDigitCursor()
                {
                    if (!_rich || digitCursor) return;
                    if (color != null) { output.Append("</color>"); color = null; }
                    // Lane B47 (step 6): match the game's teal digit highlight box (0x80008080) in FFXU's palette
                    output.Append("<mark=#2bb6c966 padding=\"4,4,1,1\"><color=#ffe085><b><u>");
                    digitCursor = true;
                }
                void EndDigitCursor()
                {
                    if (!digitCursor) return;
                    output.Append("</u></b></color></mark>");
                    digitCursor = false;
                }
                void EndLine()
                {
                    EndDigitCursor();
                    if (color != null) { output.Append("</color>"); color = null; }
                    if (align) { output.Append("</align>"); align = false; }
                }
                // A button's label: boxed and in the text's own size (rich), or in brackets (plain).
                void Button(string label)
                {
                    Span();
                    if (_rich) output.Append("<mark=#ffffff26 padding=\"4,4,0,0\"><b>").Append(label).Append("</b></mark>");
                    else output.Append('[').Append(label).Append(']');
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
                        case 0x0b:
                            // lane B29: a button icon, as the key or pad button the player has for it
                            if (FFXU.Runtime.UI.Text.ButtonCodes.Label(arg) is { } label) Button(label);
                            else Unknown(token);
                            break;
                        case 0x10:
                            // Lane B47 (step 6): selected digit in a number-entry window ({10:5e}D{10:5f})
                            if (arg == 0x5e) BeginDigitCursor();
                            else if (arg == 0x5f) EndDigitCursor();
                            break;
                        // Breaks/timers and choice markers are handled by the window; icon packets
                        // are not text. 08/0d are no-ops and the other group-4 bytes do not draw.
                        case 0x01: case 0x02: case 0x05: case 0x06: case 0x08: case 0x09:
                        case 0x0c: case 0x0d: case 0x0e: case 0x0f: case 0x11:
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

        /// <summary>
        /// Lane B164 (water-edges): true for borderless floating text windows (FFX's <c>yiWindowDrawPop</c>, Kind 1 or
        /// 2, drawn with no plate/box — e.g. place names on S.S. Winno / S.S. Liki travel route maps). Excludes Window 0
        /// bottom cutscene subtitles, battle windows, and interactive choice menus.
        /// </summary>
        internal static bool IsBorderlessLabel(bool battle, int window, FFXU.Interop.MessageWindowFrame frame, int optionCount) =>
            !battle && optionCount == 0 && frame.Known && (frame.Kind == 1 || frame.Kind == 2)
            && (window > 0 || frame.Anchor != 4);

        /// <summary>
        /// Lane B164 (water-edges): places a borderless PS2 field label at <c>(x, y)</c> in 512x448 coordinates mapped
        /// into the 16:9 painting rectangle inside <paramref name="view"/> (so route-map place names stay aligned to
        /// the 16:9 2D map overlay at 21:9 and narrower aspects) using the game's <paramref name="anchor"/> (0 TL,
        /// 1 BL, 2 TR, 3 BR, 4 centre).
        /// </summary>
        internal static Vector2 AnchorBorderless(Vector2 view, Vector2 size, int x, int y, ushort anchor, float windowAspect)
        {
            float scaleX = Mathf.Min(1f, MapLayers.HorizontalScale(windowAspect));
            float paintW = view.x * scaleX;
            float paintLeft = (view.x - paintW) * 0.5f;
            float scaleY = Viewport.LayerScaleY(Viewport.For(windowAspect));
            float paintH = view.y * scaleY;
            float paintTop = (view.y - paintH) * 0.5f;
            float px = paintLeft + x / 512f * paintW;
            float py = paintTop + y / 448f * paintH;
            float left, top;
            switch (anchor)
            {
                case 1: left = px; top = py - size.y; break;
                case 2: left = px - size.x; top = py; break;
                case 3: left = px - size.x; top = py - size.y; break;
                case 4: left = px - size.x * 0.5f; top = py - size.y * 0.5f; break;
                default: left = px; top = py; break;
            }
            return new Vector2(
                Mathf.Clamp(left, 8, Mathf.Max(8, view.x - size.x - 8)),
                Mathf.Clamp(top, 8, Mathf.Max(8, view.y - size.y - 8)));
        }

        /// <summary>
        /// Lane B47: maps a TO message window's placed rectangle (<c>g_Windows[i] +0x28..+0x34</c>, in the game's
        /// 512x416 PS2 UI coordinates) into <paramref name="view"/>, aligning the corner or centre chosen by
        /// <paramref name="anchor"/> (0 top-left, 1 bottom-left, 2 top-right, 3 bottom-right, 4 centre). Used for
        /// battle message windows (<c>TODrawAMES*</c>), which never write to <c>g_AtelMsgWindows</c>.
        /// </summary>
        public static Vector2 AnchorFrame(Vector2 view, Vector2 size, float x0, float y0, float x1, float y1, ushort anchor)
        {
            float sx = view.x / 512f, sy = view.y / 416f;
            float left, top;
            switch (anchor)
            {
                case 1: left = x0 * sx; top = y1 * sy - size.y; break;
                case 2: left = x1 * sx - size.x; top = y0 * sy; break;
                case 3: left = x1 * sx - size.x; top = y1 * sy - size.y; break;
                case 4: left = (x0 + x1) * 0.5f * sx - size.x * 0.5f; top = (y0 + y1) * 0.5f * sy - size.y * 0.5f; break;
                default: left = x0 * sx; top = y0 * sy; break;
            }
            return new Vector2(
                Mathf.Clamp(left, 8, Mathf.Max(8, view.x - size.x - 8)),
                Mathf.Clamp(top, 8, Mathf.Max(8, view.y - size.y - 8)));
        }

        internal const float EdgeMargin = 8f;
        internal const float PartyClearanceGap = 12f;
        private const float DefaultMinWidth = 280f;

        /// <summary>
        /// Keeps a battle message window placed by <see cref="AnchorFrame"/> clear of a bottom-right obstacle (FFXU's
        /// battle party panel, <c>#battle-party</c>). Leaves the window at its game-placed position when it does not
        /// overlap the obstacle vertically or already fits to its left (e.g. wide aspects); otherwise insets its right
        /// edge to <c>obstacle.xMin - gap</c> and reports <paramref name="maxWidth"/> so wider text wraps inside
        /// <c>[EdgeMargin, obstacle.xMin - gap]</c> without spilling onto the obstacle.
        /// </summary>
        internal static Vector2 ClearObstacle(
            Vector2 view, Vector2 size, Vector2 at, Rect obstacle, out float maxWidth, float gap = PartyClearanceGap)
        {
            maxWidth = float.PositiveInfinity;
            if (obstacle.width <= 0 || obstacle.height <= 0) return at;
            if (at.y + size.y <= obstacle.yMin || at.y >= obstacle.yMax) return at;
            float rightLimit = obstacle.xMin - gap;
            float room = rightLimit - EdgeMargin;
            if (room < 120f) return at;
            maxWidth = room;
            if (at.x + size.x > rightLimit)
            {
                float width = Mathf.Min(size.x, room);
                at.x = Mathf.Clamp(rightLimit - width, EdgeMargin, Mathf.Max(EdgeMargin, view.x - width - EdgeMargin));
            }
            return at;
        }

        internal enum FramePlace { Point, Rect, Keep }

        /// <summary>
        /// Lane B47: where a window goes this update. Outside battle (or with <c>--old-message-place</c>) always at the
        /// script's point (<see cref="Anchor"/>). In battle at the game's TO rectangle when this update's frame has one
        /// (<see cref="FFXU.Interop.MessageWindowFrame.HasRect"/>: the TO record is in use now, so a rect left from an
        /// earlier window at the same index is never read); a closing window (state 3) that has lost its frame keeps
        /// the place it had, so it does not jump to the top left while it fades; otherwise at the point.
        /// </summary>
        internal static FramePlace FramePlacement(bool battle, FFXU.Interop.MessageWindowFrame frame, int state) =>
            !battle ? FramePlace.Point
            : frame.HasRect ? FramePlace.Rect
            : state == 3 ? FramePlace.Keep
            : FramePlace.Point;

        private readonly FFXU.Interop.MessageWindows _frames = new();
        /// <summary>
        /// <c>--message-fade=step</c>: the windows drawn as before lane B29 (full when open, 0.65 while the game opens
        /// or closes them, gone at once), for the before-and-after clips.
        /// </summary>
        private static readonly bool OldStep = GameSettings.Arg("message-fade") == "step";
        /// <summary>
        /// <c>--old-message-place</c>: ignore the TO window rectangle in battle (before lane B47), for comparison runs.
        /// </summary>
        private static readonly bool OldPlace = GameSettings.Flag("old-message-place");
        private double _lastRender = -1;

        internal void Render(Snapshot snap, UiText text, uint hidden = 0)
        {
            Body = "";
            Choices = null;
            bool title = false;
            // lane B29: the game's own open and close progress of each window, at this update
            bool frames = text.Game != null && text.Game.ReadMessageWindows(snap.Update, _frames);
            double now = Time.realtimeSinceStartupAsDouble;
            double update = _lastRender < 0 ? 1.0 / 30 : Math.Clamp(now - _lastRender, 1.0 / 240, 0.25);
            _lastRender = now;
            foreach (var w in _windows.Values) w.Seen = false;
            foreach (var m in snap.Messages)
            {
                if (m.State == 0) continue;
                // Lane B16: a chest's "Obtained X!" window the pickup toasts replace (closed by the core) is never drawn.
                if (m.Window < 32 && (hidden & (1u << m.Window)) != 0)
                {
                    if (_windows.TryGetValue(m.Window, out var gone)) gone.HideNow();
                    continue;
                }
                // test20's window 2 supplies the cursor; the visible labels are baked into the map art.
                if (snap.World.Map == 0x17 && m.Window == 2 && (m.Mode & 2) != 0 && m.Choice >= 0)
                {
                    title = true;
                    _titleRows.Present(snap.World.Language == 0 ? TitleJapanese : TitleEnglish, m.Choice, m.Window);
                    continue;
                }
                var decoded = text.Message(snap, m);
                if (decoded.Length == 0) continue;
                if (!_windows.TryGetValue(m.Window, out var w)) _windows[m.Window] = w = new Window(_root, _ui, m.Window, _partyRect);
                w.Seen = true;
                var layout = Layout(decoded, m.Flags >> 8, m.Choice);
                Ui.Text(w.Body, layout.Body);
                Ui.Show(w.Body, layout.Body.Length != 0);
                Ui.Show(w.Rows.Root, layout.Options.Length > 0);
                w.Options = layout.Options;
                w.Rows.Present(layout.Options, layout.Cursor, m.Window);
                Ui.Show(w.Panel, true);
                var frame = frames && m.Window < FFXU.Interop.MessageWindows.Count ? _frames.Frames[m.Window] : default;
                w.Openness = frame.Known ? frame.Openness : -1;
                w.State = m.State;
                w.Fade.Update(m.State, w.Openness, update);
                bool borderless = IsBorderlessLabel(snap.World.Battle, m.Window, frame, layout.Options.Length);
                w.SetBorderless(borderless);
                w.Draw();
                w.X = m.X; w.Y = m.Y;
                if (borderless)
                {
                    w.UseFrameRect = false;
                    w.FrameAnchor = frame.Anchor;
                }
                else
                {
                    switch (FramePlacement(snap.World.Battle && !OldPlace, frame, m.State))
                    {
                        case FramePlace.Rect:
                            w.UseFrameRect = true;
                            w.FrameX0 = frame.RectX0; w.FrameY0 = frame.RectY0;
                            w.FrameX1 = frame.RectX1; w.FrameY1 = frame.RectY1;
                            w.FrameAnchor = frame.Anchor;
                            break;
                        case FramePlace.Point:
                            w.UseFrameRect = false;
                            break;
                    }
                }
                w.Place();
                Body = layout.Body;
                if (layout.Options.Length > 0) Choices = w.Rows;
            }
            Ui.Show(_title, title);
            if (!title) _titleRows.Present(Array.Empty<string>(), -1);
            if (_testLine != null) DrawTestLine();
            foreach (var w in _windows.Values)
            {
                if (w.Seen || !w.Shown) continue;
                // gone from the game: it fades out from where it is drawn, its rows no longer the game's to pick
                if (w.Openness != -2)
                {
                    w.Openness = -2;
                    w.Rows.Present(w.Options, -1, w.Id);
                }
                w.State = 0;
                w.Fade.Update(0, -1, update);
                if (!w.Fade.Visible || OldStep) w.HideNow();
            }
        }

        /// <summary>
        /// For the checks: a line drawn in a window of FFXU's own (id 15, which the game never uses) as the game's would
        /// be, through the same layout and markup, at a place on the PS2 screen; null hides it.
        /// </summary>
        /// <summary>What FFXU draws for window <paramref name="id"/> (checks): "no" or the opacity and the first words.</summary>
        internal string DrawnForTest(int id)
        {
            if (!_windows.TryGetValue(id, out var w) || !w.Shown) return "no";
            string body = (w.Body.text ?? "").Replace('\n', ' ');
            return $"{w.Fade.Opacity:F2} \"{(body.Length > 40 ? body.Substring(0, 40) : body)}\"";
        }

        internal void ShowForTest(string text, int x, int y)
        {
            _testLine = text; _testX = x; _testY = y;
            DrawTestLine();
        }
        private string _testLine;
        private int _testX, _testY;

        // (each render, so the line stays up and takes a change of device or bindings as the game's lines do)
        private void DrawTestLine()
        {
            if (_testLine == null && !_windows.ContainsKey(15)) return;
            if (!_windows.TryGetValue(15, out var w)) _windows[15] = w = new Window(_root, _ui, 15, _partyRect);
            if (_testLine == null) { w.HideNow(); w.Seen = false; return; }
            var layout = Layout(_testLine, 0, -1);
            Ui.Text(w.Body, layout.Body);
            Ui.Show(w.Body, true);
            Ui.Show(w.Rows.Root, false);
            Ui.Show(w.Panel, true);
            w.Seen = true; w.State = 2; w.Openness = 1;
            w.Fade.Update(2, 1, 1 / 30.0);
            w.Draw();
            w.X = _testX; w.Y = _testY; w.Place();
        }

        /// <summary>
        /// One drawn frame: each window's opacity moves on toward the game's (lane B29). Between the game's updates
        /// (30 a second) this keeps a fade from stepping at the update rate.
        /// </summary>
        internal void Tick(float seconds)
        {
            foreach (var w in _windows.Values)
            {
                if (!w.Shown) continue;
                w.Fade.Advance(seconds);
                w.Draw();
                if (!w.Seen && !w.Fade.Visible) w.HideNow();
            }
        }

        private sealed class Window
        {
            internal readonly VisualElement Panel, Root;
            internal readonly Label Body;
            internal readonly MenuList Rows;
            internal readonly WindowFade Fade = new();
            internal readonly int Id;
            private readonly Func<Rect> _partyRect;
            internal string[] Options = Array.Empty<string>();
            internal int X, Y;
            internal bool UseFrameRect, Borderless;
            internal float FrameX0, FrameY0, FrameX1, FrameY1;
            internal ushort FrameAnchor;
            internal bool Seen, Shown;
            /// <summary>The game's openness at the last update (0..1); -1 unknown; -2 gone from the game.</summary>
            internal float Openness = -1;
            internal int State;
            private float _drawn = -1;
            private float _maxWidth = -1;
            private static readonly TextShadow LabelShadow = new()
            {
                offset = new Vector2(1.5f, 1.5f),
                blurRadius = 3f,
                color = new Color(0f, 0f, 0f, 0.95f),
            };
            internal Window(VisualElement root, Ui ui, int id, Func<Rect> partyRect)
            {
                Root = root;
                Id = id;
                _partyRect = partyRect;
                Panel = Ui.Panel(root, "message-" + id);
                Panel.style.minWidth = DefaultMinWidth;
                Panel.style.maxWidth = Length.Percent(68);
                // lane B29: its opacity changes every frame of a fade: a colour update, not a re-tessellation
                Panel.usageHints = UsageHints.DynamicColor;
                Body = Ui.Label(Panel);
                Body.enableRichText = true;
                Rows = ui.Menu(Panel, "choices");
                Rows.RichText = true;
                // lane B29: the rows drive the game only while it holds this window open on its choice
                Rows.GameMenuOpen = () => Seen && State == 2 && Openness != -2;
                Panel.RegisterCallback<GeometryChangedEvent>(_ => Place());
                Root.RegisterCallback<GeometryChangedEvent>(_ => Place());
            }

            /// <summary>The opacity of the fade, set only when it changed (no style churn on a still window).</summary>
            internal void Draw()
            {
                Shown = true;
                float opacity = OldStep ? (State == 2 ? 1 : State == 0 ? 0 : 0.65f) : Fade.Opacity;
                if (opacity == _drawn) return;
                _drawn = opacity;
                Panel.style.opacity = opacity;
            }

            internal void SetBorderless(bool borderless)
            {
                if (Borderless == borderless) return;
                Borderless = borderless;
                Panel.EnableInClassList("ui-panel", !borderless);
                if (borderless)
                {
                    Panel.style.position = Position.Absolute;
                    Panel.style.backgroundColor = Color.clear;
                    Panel.style.minWidth = StyleKeyword.Auto;
                    Panel.style.paddingLeft = 4f;
                    Panel.style.paddingRight = 4f;
                    Panel.style.paddingTop = 2f;
                    Panel.style.paddingBottom = 2f;
                    Body.style.textShadow = LabelShadow;
                    Body.style.color = Color.white;
                }
                else
                {
                    Panel.style.position = StyleKeyword.Null;
                    Panel.style.backgroundColor = StyleKeyword.Null;
                    Panel.style.minWidth = _maxWidth >= 0 ? Mathf.Min(DefaultMinWidth, _maxWidth) : DefaultMinWidth;
                    Panel.style.paddingLeft = StyleKeyword.Null;
                    Panel.style.paddingRight = StyleKeyword.Null;
                    Panel.style.paddingTop = StyleKeyword.Null;
                    Panel.style.paddingBottom = StyleKeyword.Null;
                    Body.style.textShadow = StyleKeyword.Null;
                    Body.style.color = StyleKeyword.Null;
                }
            }

            internal void HideNow()
            {
                Ui.Show(Panel, false);
                Fade.Reset();
                Shown = false;
                UseFrameRect = false;
                SetBorderless(false);
                Openness = -1;
                _drawn = -1;
                ResetWidthLimit();
            }

            private void ResetWidthLimit()
            {
                if (_maxWidth < 0) return;
                _maxWidth = -1;
                Panel.style.maxWidth = Length.Percent(68);
                Panel.style.minWidth = DefaultMinWidth;
            }

            private void ApplyWidthLimit(Vector2 view, float maxWidth)
            {
                float defaultMax = view.x * 0.68f;
                if (float.IsFinite(maxWidth) && maxWidth < defaultMax)
                {
                    if (_maxWidth < 0 || Mathf.Abs(maxWidth - _maxWidth) > 0.5f)
                    {
                        _maxWidth = maxWidth;
                        Panel.style.maxWidth = maxWidth;
                        Panel.style.minWidth = Mathf.Min(DefaultMinWidth, maxWidth);
                    }
                }
                else ResetWidthLimit();
            }

            internal void Place()
            {
                var size = Panel.layout.size;
                var view = Root.layout.size;
                if (!Seen || !float.IsFinite(size.x + size.y + view.x + view.y)) return;
                float windowAspect = Screen.height > 0 ? Screen.width / (float)Screen.height : MapLayers.PaintingAspect;
                if (StateView3D.ClassicCamera is { } cam && cam.pixelHeight > 0) windowAspect = cam.aspect;
                var at = Borderless
                    ? AnchorBorderless(view, size, X, Y, FrameAnchor, windowAspect)
                    : UseFrameRect
                        ? AnchorFrame(view, size, FrameX0, FrameY0, FrameX1, FrameY1, FrameAnchor)
                        : Anchor(view, size, X, Y);
                float maxWidth = float.PositiveInfinity;
                if (UseFrameRect && _partyRect != null)
                    at = ClearObstacle(view, size, at, _partyRect(), out maxWidth);
                if (!Borderless) ApplyWidthLimit(view, maxWidth);
                if (Panel.style.left.keyword != StyleKeyword.Undefined || Mathf.Abs(Panel.style.left.value.value - at.x) > 0.05f)
                    Panel.style.left = at.x;
                if (Panel.style.top.keyword != StyleKeyword.Undefined || Mathf.Abs(Panel.style.top.value.value - at.y) > 0.05f)
                    Panel.style.top = at.y;
            }
        }
    }
}
