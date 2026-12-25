// FFXU (lane ui-api66-foundations): the mod UI's one theme table (mod API 66): what every colour, text size and measure of
// a mod's window is, with a column for each look. A mod names a role or a colour; it never sets a padding, a corner or a
// font. The numbers were typed into ModWindows before, where Classic changed the frame and nothing in it.
using System;
using System.Collections.Generic;
using FFXU.Runtime.Looks;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Modding
{
    /// <summary>What a colour is for. Each has one value in each look (<see cref="ModUiTheme.Table"/>, in this order).</summary>
    public enum ModUiColor
    {
        // surfaces, all opaque
        Window, Section, Control, ControlHover, Button, ButtonHover, ButtonPressed, Primary, PrimaryHover, PrimaryPressed,
        Danger, DangerHover, DangerPressed, Selected, Track,
        // words, and the marks that mean the same as a word of that colour
        Text, Title, Muted, Accent, Gold, Good, Warn, Bad, Hp, Mp, OnDanger, DisabledText,
        // edges
        Outline, ControlOutline, ButtonOutline, DangerOutline,
        // over the whole screen, behind a question
        Scrim,
        // cards and their chips, tabs, a table's head and every other row of it, and the line under a list's row
        Card, CardHighlight, CardSelected, CardOutline, Chip, ChipMuted, ChipOutline, ChipMutedOutline, Tab, TabActive, TabDisabled,
        TableHead, TableStripe, RowLine,
    }

    /// <summary>What a text or a button is for (<c>role</c>).</summary>
    public enum ModUiRole { None, Primary, Danger, Heading, Note, Good, Warn, Muted }

    /// <summary>What the player is doing with a control.</summary>
    public enum ModUiState { Normal, Hover, Pressed, Focus, Disabled }

    /// <summary>One row of the table: a colour (0xRRGGBBAA) in each look.</summary>
    public readonly struct ModUiThemeRow
    {
        public readonly ModUiColor Token;
        public readonly uint Remastered, Classic;
        public ModUiThemeRow(ModUiColor token, uint remastered, uint classic) { Token = token; Remastered = remastered; Classic = classic; }
    }

    /// <summary>One look's column of the table.</summary>
    public sealed class ModUiLook
    {
        private readonly Color[] _colors;
        public readonly bool IsClassic;
        /// <summary>The corner radius of a control and a button: the game's own look is square.</summary>
        public readonly float Corner;

        internal ModUiLook(bool classic, IReadOnlyList<ModUiThemeRow> table)
        {
            IsClassic = classic;
            Corner = classic ? 0f : 3f;
            _colors = new Color[table.Count];
            for (int i = 0; i < table.Count; i++) _colors[(int)table[i].Token] = ModUiTheme.Rgba(classic ? table[i].Classic : table[i].Remastered);
        }

        public Color this[ModUiColor token] => _colors[(int)token];

        /// <summary>The colour of a text with <paramref name="role"/>.</summary>
        public Color TextOf(ModUiRole role) => this[role switch
        {
            ModUiRole.Primary => ModUiColor.Accent,
            ModUiRole.Danger => ModUiColor.Bad,
            ModUiRole.Heading => ModUiColor.Title,
            ModUiRole.Note => ModUiColor.Muted,
            ModUiRole.Good => ModUiColor.Good,
            ModUiRole.Warn => ModUiColor.Warn,
            ModUiRole.Muted => ModUiColor.Muted,
            _ => ModUiColor.Text,
        }];

        /// <summary>
        /// A colour as a mod writes it: a name of <see cref="ModColors"/> has this look's value (so <c>gold</c> is the
        /// view's own gold, where <see cref="ModColors"/> keeps the older one for mods under API 66), and a hex colour is
        /// what it says. False when it is neither.
        /// </summary>
        public bool TryColor(string name, out Color color)
        {
            switch (name)
            {
                case "text": color = this[ModUiColor.Text]; return true;
                case "title": color = this[ModUiColor.Title]; return true;
                case "accent": color = this[ModUiColor.Accent]; return true;
                case "gold": color = this[ModUiColor.Gold]; return true;
                case "hp": color = this[ModUiColor.Hp]; return true;
                case "mp": color = this[ModUiColor.Mp]; return true;
                case "low": color = this[ModUiColor.Warn]; return true;
                case "bad": color = this[ModUiColor.Bad]; return true;
                case "good": color = this[ModUiColor.Good]; return true;
                case "muted": color = this[ModUiColor.Muted]; return true;
            }
            bool read = ModColors.TryParse(name, out uint rgba); // white, black and the hex colours: the same in both looks
            color = ModUiTheme.Rgba(rgba);
            return read;
        }

        /// <summary>A colour <see cref="ModUiTheme.TryPaint"/> kept, as this look has it.</summary>
        public Color Paint(uint kept)
        {
            uint at = kept >> 8;
            if ((kept & 0xff) != 0 || at == 0 || at > ModUiTheme.Named.Length) return ModUiTheme.Rgba(kept);
            TryColor(ModUiTheme.Named[at - 1], out var color);
            return color;
        }
    }

    /// <summary>
    /// The table, the measures, and the styles of the parts a mod's window is made of. A <em>field</em> (a label and its
    /// control) is a bare row with a sunk box at its right; a <em>command</em> is a raised, filled, bold button. Every
    /// method sets the whole of what it is about, so the same element can be styled again for another state or look, and
    /// none allocates.
    /// </summary>
    public static class ModUiTheme
    {
        private static readonly ModUiThemeRow[] Rows =
        {
            //                                         Remastered   Classic
            new ModUiThemeRow(ModUiColor.Window,         0x0d242dff, 0x000000ff),
            new ModUiThemeRow(ModUiColor.Section,        0x183640ff, 0x0a0e28ff),
            new ModUiThemeRow(ModUiColor.Control,        0x091f29ff, 0x0a0e28ff),
            new ModUiThemeRow(ModUiColor.ControlHover,   0x183f49ff, 0x1a2050ff),
            new ModUiThemeRow(ModUiColor.Button,         0x1e3e46ff, 0x1a2050ff),
            new ModUiThemeRow(ModUiColor.ButtonHover,    0x27535bff, 0x2a3478ff),
            new ModUiThemeRow(ModUiColor.ButtonPressed,  0x326069ff, 0x384494ff),
            new ModUiThemeRow(ModUiColor.Primary,        0x29626eff, 0x2f3c96ff),
            new ModUiThemeRow(ModUiColor.PrimaryHover,   0x32737fff, 0x3c4bb4ff),
            new ModUiThemeRow(ModUiColor.PrimaryPressed, 0x1d4a54ff, 0x232d74ff),
            new ModUiThemeRow(ModUiColor.Danger,         0x4d292dff, 0x4a1418ff),
            new ModUiThemeRow(ModUiColor.DangerHover,    0x6a3238ff, 0x6a1e24ff),
            new ModUiThemeRow(ModUiColor.DangerPressed,  0x3a1d21ff, 0x350e12ff),
            new ModUiThemeRow(ModUiColor.Selected,       0x21464dff, 0x2a3478ff),
            new ModUiThemeRow(ModUiColor.Track,          0x2a4a52ff, 0x2a2e50ff),

            new ModUiThemeRow(ModUiColor.Text,           0xf4f5ecff, 0xffffffff),
            new ModUiThemeRow(ModUiColor.Title,          0xb1dcccff, 0xe2e6ffff),
            new ModUiThemeRow(ModUiColor.Muted,          0xa3adaeff, 0xb4b8d0ff),
            new ModUiThemeRow(ModUiColor.Accent,         0x84c8baff, 0xc9cde8ff),
            new ModUiThemeRow(ModUiColor.Gold,           0xf3c787ff, 0xf3c787ff),
            new ModUiThemeRow(ModUiColor.Good,           0xa3ffb0ff, 0xa3ffb0ff),
            new ModUiThemeRow(ModUiColor.Warn,           0xffb378ff, 0xffb378ff),
            new ModUiThemeRow(ModUiColor.Bad,            0xff9d8aff, 0xff9d8aff),
            new ModUiThemeRow(ModUiColor.Hp,             0x84c8baff, 0x9be0c8ff),
            new ModUiThemeRow(ModUiColor.Mp,             0x7fb2e8ff, 0x9cc4f5ff),
            new ModUiThemeRow(ModUiColor.OnDanger,       0xffe4dfff, 0xffe4dfff),
            new ModUiThemeRow(ModUiColor.DisabledText,   0x7d9397ff, 0x8a8fa8ff),

            new ModUiThemeRow(ModUiColor.Outline,        0x426a70ff, 0xffffffa6),
            new ModUiThemeRow(ModUiColor.ControlOutline, 0x5b8d92ff, 0x8a8fb8ff),
            new ModUiThemeRow(ModUiColor.ButtonOutline,  0x6ea9a1ff, 0xc9cde8ff),
            new ModUiThemeRow(ModUiColor.DangerOutline,  0xe68c7eff, 0xff8a7aff),

            new ModUiThemeRow(ModUiColor.Scrim,          0x040e148f, 0x000000a0),

            // Remastered: what the windows below API 66 show of their see-through ones over the window, here opaque
            new ModUiThemeRow(ModUiColor.Card,             0x122e38ff, 0x0a0e28ff),
            new ModUiThemeRow(ModUiColor.CardHighlight,    0x224142ff, 0x1e2458ff),
            new ModUiThemeRow(ModUiColor.CardSelected,     0x20454cff, 0x2a3478ff),
            new ModUiThemeRow(ModUiColor.CardOutline,      0x32555eff, 0x5a5f8cff),
            new ModUiThemeRow(ModUiColor.Chip,             0x183943ff, 0x1a2050ff),
            new ModUiThemeRow(ModUiColor.ChipMuted,        0x132931ff, 0x0c0e1eff),
            new ModUiThemeRow(ModUiColor.ChipOutline,      0x488084ff, 0x8a8fb8ff),
            new ModUiThemeRow(ModUiColor.ChipMutedOutline, 0x34474fff, 0x4a4e70ff),
            new ModUiThemeRow(ModUiColor.Tab,              0x153038ff, 0x10143aff),
            new ModUiThemeRow(ModUiColor.TabActive,        0x265159ff, 0x2a3478ff),
            new ModUiThemeRow(ModUiColor.TabDisabled,      0x12232aff, 0x0c0e1eff),
            new ModUiThemeRow(ModUiColor.TableHead,        0x224142ff, 0x1a2050ff),
            new ModUiThemeRow(ModUiColor.TableStripe,      0x1a3039ff, 0x10132cff),
            new ModUiThemeRow(ModUiColor.RowLine,          0x345960ff, 0x3a3f66ff),
        };

        /// <summary>The table, a row a colour.</summary>
        public static readonly IReadOnlyList<ModUiThemeRow> Table = Array.AsReadOnly(Rows);
        public static readonly ModUiLook Remastered = new ModUiLook(false, Rows), Classic = new ModUiLook(true, Rows);

        public static ModUiLook For(bool classic) => classic ? Classic : Remastered;
        /// <summary>The look the game is drawn in now (F7).</summary>
        public static ModUiLook Current => For(LiveLook.Classic);

        // ---- text ----------------------------------------------------------------------------------------------------

        /// <summary>The smallest text, in real pixels on a 1280×720 screen at an interface scale of 100%.</summary>
        public const float MinRealPixels = 11f;
        /// <summary>
        /// The same in the units a style is written in. 100% draws at 0.8 of a unit (<see cref="FFXU.Runtime.UI.InterfaceScale.Base"/>),
        /// so it is 14 of them, not 11: the 11 units of a section's hint are about 9 pixels there.
        /// </summary>
        public const int MinText = 14;
        public const int NoteText = 14, BodyText = 15, HeadingText = 16, QuestionText = 19;

        /// <summary>The size to draw: what the mod asked for, or <paramref name="own"/> when it asked for none (0), and
        /// never under <see cref="MinText"/>.</summary>
        public static int TextSize(int asked, int own) => Math.Max(MinText, asked > 0 ? asked : own);

        /// <summary>The names a look has its own colour for (<see cref="ModUiLook.TryColor"/>).</summary>
        internal static readonly string[] Named = { "text", "title", "accent", "gold", "hp", "mp", "low", "bad", "good", "muted" };

        /// <summary>
        /// A colour a mod wrote, as an item keeps it: never 0 (that is none), and drawn with <see cref="ModUiLook.Paint"/>. A
        /// name stays a name (its place in <see cref="Named"/>, with an alpha of 0), so the look can change under it; a hex
        /// colour is its own value. False when it is neither.
        /// </summary>
        public static bool TryPaint(string name, out uint kept)
        {
            for (int i = 0; i < Named.Length; i++)
                if (string.Equals(Named[i], name, StringComparison.Ordinal)) { kept = (uint)(i + 1) << 8; return true; }
            if (!ModColors.TryParse(name, out kept)) return false;
            if ((kept & 0xff) == 0) kept = 0xffffff00; // one that is not seen: which one it is makes no difference
            return true;
        }

        public static bool TryRole(string name, out ModUiRole role)
        {
            role = name switch
            {
                "primary" => ModUiRole.Primary, "danger" => ModUiRole.Danger, "heading" => ModUiRole.Heading, "note" => ModUiRole.Note,
                "good" => ModUiRole.Good, "warn" => ModUiRole.Warn, "muted" => ModUiRole.Muted,
                _ => ModUiRole.None,
            };
            return role != ModUiRole.None;
        }

        // ---- measures ------------------------------------------------------------------------------------------------

        public const float RowHeight = 30f, ControlHeight = 26f, CheckboxSize = 18f, TickSize = 10f, TrackHeight = 6f;
        /// <summary>Between a label and its control; part of the label's column.</summary>
        public const float LabelGap = 12f;
        public const float LabelColumnMin = 64f;
        /// <summary>The most of a row its label takes: the control has the rest, and a longer label wraps.</summary>
        public const float LabelColumnShare = 0.45f;

        /// <summary>
        /// The width of the label column the rows of one section share, so their controls start at one x: the widest label
        /// and its gap in whole units, at least <see cref="LabelColumnMin"/> and at most <see cref="LabelColumnShare"/> of
        /// the section (which wins, in a narrow one). With no width yet (before the first layout) only the labels count.
        /// </summary>
        public static float LabelColumn(float widestLabel, float sectionWidth)
        {
            float column = widestLabel > 0f ? Mathf.Max(LabelColumnMin, Mathf.Ceil(widestLabel) + LabelGap) : LabelColumnMin;
            return sectionWidth > 0f ? Mathf.Min(column, sectionWidth * LabelColumnShare) : column;
        }

        public static Color Rgba(uint c) => new Color32((byte)(c >> 24), (byte)(c >> 16), (byte)(c >> 8), (byte)c);

        // ---- parts ---------------------------------------------------------------------------------------------------

        /// <summary>A line of text (<c>text</c>, a heading, a note).</summary>
        public static void StyleText(VisualElement e, ModUiLook look, ModUiRole role, ModUiState state = ModUiState.Normal)
        {
            var st = e.style;
            st.color = state == ModUiState.Disabled ? look[ModUiColor.DisabledText] : look.TextOf(role);
            st.fontSize = role == ModUiRole.Heading ? HeadingText : role == ModUiRole.Note ? NoteText : BodyText;
            st.unityFontStyleAndWeight = role == ModUiRole.Heading ? FontStyle.Bold : FontStyle.Normal;
        }

        /// <summary>A label-and-control row: no fill and no frame, so it does not read as something to press.</summary>
        public static void StyleRow(VisualElement e)
        {
            var st = e.style;
            st.flexDirection = FlexDirection.Row;
            st.alignItems = Align.Center;
            st.flexShrink = 0;
            st.minHeight = RowHeight;
            st.backgroundColor = Color.clear;
            Border(e, 0f, Color.clear, 0f);
            Padding(e, 0f, 2f);
        }

        /// <summary>The label of such a row, <paramref name="column"/> wide (<see cref="LabelColumn"/>).</summary>
        public static void StyleRowLabel(VisualElement e, ModUiLook look, float column, ModUiState state = ModUiState.Normal)
        {
            var st = e.style;
            st.width = column;
            st.flexShrink = 0; st.flexGrow = 0;
            st.marginLeft = 0; st.marginRight = 0; st.marginTop = 0; st.marginBottom = 0;
            st.paddingLeft = 0; st.paddingRight = LabelGap; st.paddingTop = 0; st.paddingBottom = 0;
            st.whiteSpace = WhiteSpace.Normal;
            st.unityTextAlign = TextAnchor.MiddleLeft;
            StyleText(e, look, ModUiRole.None, state);
        }

        /// <summary>The box of a control (a choice, a number's value, a text field): sunk, words at the left.</summary>
        public static void StyleControl(VisualElement e, ModUiLook look, ModUiState state = ModUiState.Normal)
        {
            var st = e.style;
            bool off = state == ModUiState.Disabled;
            st.backgroundColor = look[state == ModUiState.Hover || state == ModUiState.Pressed ? ModUiColor.ControlHover : ModUiColor.Control];
            st.color = look[off ? ModUiColor.DisabledText : ModUiColor.Text];
            st.fontSize = BodyText;
            st.unityFontStyleAndWeight = FontStyle.Normal;
            st.unityTextAlign = TextAnchor.MiddleLeft;
            st.minHeight = ControlHeight;
            st.minWidth = 0;
            Border(e, 1f, look[state == ModUiState.Focus ? ModUiColor.Gold : off ? ModUiColor.Outline : ModUiColor.ControlOutline], look.Corner);
            Padding(e, 8f, 2f);
        }

        /// <summary>A checkbox: its box, and the filled mark in it. The mark keeps its place when it is off.</summary>
        public static void StyleCheckbox(VisualElement box, VisualElement tick, ModUiLook look, bool on, ModUiState state = ModUiState.Normal)
        {
            StyleControl(box, look, state);
            Padding(box, 0f, 0f);
            var st = box.style;
            st.width = CheckboxSize; st.height = CheckboxSize; st.minHeight = CheckboxSize;
            st.flexShrink = 0; st.flexGrow = 0;
            st.alignItems = Align.Center; st.justifyContent = Justify.Center;
            var mark = tick.style;
            mark.width = TickSize; mark.height = TickSize;
            mark.backgroundColor = look[state == ModUiState.Disabled ? ModUiColor.DisabledText : ModUiColor.Gold];
            mark.visibility = on ? Visibility.Visible : Visibility.Hidden;
        }

        /// <summary>A command: raised, filled, framed on every side, its words bold and centred. Only
        /// <see cref="ModUiRole.Primary"/> and <see cref="ModUiRole.Danger"/> are roles of a button.</summary>
        public static void StyleButton(VisualElement e, ModUiLook look, ModUiRole role = ModUiRole.None, ModUiState state = ModUiState.Normal)
        {
            var st = e.style;
            bool danger = role == ModUiRole.Danger, primary = role == ModUiRole.Primary;
            ModUiColor fill = danger ? ModUiColor.Danger : primary ? ModUiColor.Primary : ModUiColor.Button;
            ModUiColor words = danger ? ModUiColor.OnDanger : ModUiColor.Text;
            ModUiColor edge = danger ? ModUiColor.DangerOutline : ModUiColor.ButtonOutline;
            switch (state)
            {
                case ModUiState.Hover:
                case ModUiState.Focus:
                    fill = danger ? ModUiColor.DangerHover : primary ? ModUiColor.PrimaryHover : ModUiColor.ButtonHover;
                    if (state == ModUiState.Focus) edge = ModUiColor.Gold;
                    break;
                case ModUiState.Pressed:
                    fill = danger ? ModUiColor.DangerPressed : primary ? ModUiColor.PrimaryPressed : ModUiColor.ButtonPressed;
                    break;
                case ModUiState.Disabled:
                    fill = ModUiColor.Section; words = ModUiColor.DisabledText; edge = ModUiColor.Outline;
                    break;
            }
            st.backgroundColor = look[fill];
            st.color = look[words];
            st.fontSize = BodyText;
            st.unityFontStyleAndWeight = FontStyle.Bold;
            st.unityTextAlign = TextAnchor.MiddleCenter;
            st.whiteSpace = WhiteSpace.Normal;
            st.minHeight = RowHeight;
            Border(e, 1f, look[edge], look.Corner);
            Padding(e, 14f, 4f);
        }

        /// <summary>A number's minus and plus: a square command as tall as the value between them.</summary>
        public static void StyleStep(VisualElement e, ModUiLook look, ModUiState state = ModUiState.Normal)
        {
            StyleButton(e, look, ModUiRole.None, state);
            Padding(e, 0f, 0f);
            var st = e.style;
            st.width = ControlHeight; st.minHeight = ControlHeight;
            st.flexShrink = 0; st.flexGrow = 0;
        }

        /// <summary>One option of an open choice, or a row of a list.</summary>
        public static void StyleOption(VisualElement e, ModUiLook look, bool picked, ModUiState state = ModUiState.Normal)
        {
            var st = e.style;
            bool off = state == ModUiState.Disabled;
            bool over = state == ModUiState.Hover || state == ModUiState.Pressed || state == ModUiState.Focus;
            st.backgroundColor = picked ? look[ModUiColor.Selected] : over ? look[ModUiColor.ControlHover] : Color.clear;
            st.color = look[off ? ModUiColor.DisabledText : picked ? ModUiColor.Gold : ModUiColor.Text];
            st.fontSize = BodyText;
            st.unityFontStyleAndWeight = FontStyle.Normal;
            st.unityTextAlign = TextAnchor.MiddleLeft;
            st.whiteSpace = WhiteSpace.Normal;
            st.minHeight = ControlHeight;
            // the frame is always there, so the cursor's does not push the words aside
            Border(e, 1f, state == ModUiState.Focus ? look[ModUiColor.Gold] : Color.clear, look.Corner);
            Padding(e, 8f, 2f);
        }

        /// <summary>A slider's track, filled to <paramref name="fraction"/> (0 to 1; anything else is held to that).</summary>
        public static void StyleTrack(VisualElement track, VisualElement fill, ModUiLook look, float fraction, ModUiState state = ModUiState.Normal)
        {
            var st = track.style;
            st.height = TrackHeight;
            st.backgroundColor = look[ModUiColor.Track];
            st.overflow = Overflow.Hidden;
            float radius = look.IsClassic ? 0f : TrackHeight * 0.5f;
            Border(track, 0f, Color.clear, radius);
            var f = fill.style;
            f.height = TrackHeight;
            f.width = Length.Percent(fraction > 0f ? Mathf.Min(fraction, 1f) * 100f : 0f);
            f.backgroundColor = look[state == ModUiState.Disabled ? ModUiColor.DisabledText : state == ModUiState.Focus ? ModUiColor.Gold : ModUiColor.Accent];
        }

        internal static void Border(VisualElement e, float width, Color color, float radius)
        {
            var st = e.style;
            st.borderLeftWidth = width; st.borderRightWidth = width; st.borderTopWidth = width; st.borderBottomWidth = width;
            st.borderLeftColor = color; st.borderRightColor = color; st.borderTopColor = color; st.borderBottomColor = color;
            st.borderTopLeftRadius = radius; st.borderTopRightRadius = radius; st.borderBottomLeftRadius = radius; st.borderBottomRightRadius = radius;
        }

        internal static void Padding(VisualElement e, float side, float top)
        {
            var st = e.style;
            st.paddingLeft = side; st.paddingRight = side; st.paddingTop = top; st.paddingBottom = top;
        }
    }
}
