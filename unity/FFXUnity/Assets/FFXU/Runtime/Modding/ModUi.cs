// FFXU (lane B91, lua-api-2): what a mod's windows hold (ffxu.ui.window), as plain data the view draws.
using System;
using System.Collections.Generic;
using MoonSharp.Interpreter;

namespace FFXU.Modding
{
    /// <summary>Where a window sits: a corner, an edge's middle or the centre of its area.</summary>
    /// <summary><see cref="UnderMinimap"/> (API 9): at FFXU's minimap's left edge, under its bottom edge, each frame.</summary>
    public enum ModAnchor { TopLeft, Top, TopRight, Left, Center, Right, BottomLeft, Bottom, BottomRight, UnderMinimap }

    /// <summary>The kinds of element a window lays out, top to bottom.</summary>
    /// <summary>The last five are mod API 66's (lane ui-api66-wire).</summary>
    public enum ModItemKind { Text, Row, Bar, Image, Button, List, Space, Tabs, Section, Cards, Table, Flow, TextInput, Checkbox, Choice, Number, Line, Columns }

    /// <summary>API 28 (lane B421): one tab/pill entry inside a <see cref="ModItemKind.Tabs"/> strip.</summary>
    public struct ModTabEntry
    {
        public string Id, Label;
        public bool Active, Disabled;
        public uint Color;

        public bool SameAs(in ModTabEntry o) =>
            Id == o.Id && Label == o.Label && Active == o.Active && Disabled == o.Disabled && Color == o.Color;
    }

    /// <summary>API 28 (lane B421): one compact chip (e.g. ingredient + count) inside a <see cref="ModCardRow"/>.</summary>
    public struct ModCardChip
    {
        public string Text;
        public uint Color;
        public bool Muted;

        public bool SameAs(in ModCardChip o) => Text == o.Text && Color == o.Color && Muted == o.Muted;
    }

    /// <summary>API 28 (lane B421): one compact structured row inside a scrollable <see cref="ModItemKind.Cards"/> list.</summary>
    public sealed class ModCardRow
    {
        public string Badge = "", Title = "", Mark = "", Sub = "";
        public uint BadgeColor, BadgeTextColor, MarkColor;
        public bool Muted, Highlight;
        public readonly List<ModCardChip> Chips = new List<ModCardChip>(4);
        /// <summary>Lane B610: the chips past the cap (<see cref="ModHost.MaxCardChips"/>); the row ends "+N" for them.</summary>
        public int CutChips;
    }

    /// <summary>API 35 (lane B422): one column of a <see cref="ModItemKind.Table"/> item.</summary>
    public sealed class ModTableColumn
    {
        public string Label = "";
        /// <summary>0 left, 1 centre, 2 right (numbers go right).</summary>
        public int Align;
        /// <summary>Its width in px; 0: as wide as its widest text, or what the table has left for its first column.</summary>
        public int Width;
        /// <summary>API 66: its share of the width the table has left; 0 with none of its own.</summary>
        public float Grow;

        public bool SameAs(ModTableColumn o) => Label == o.Label && Align == o.Align && Width == o.Width && Grow == o.Grow;
    }

    /// <summary>API 35 (lane B422): one cell of a <see cref="ModItemKind.Table"/> row.</summary>
    public struct ModTableCell
    {
        public string Text;
        /// <summary>RGBA (0xRRGGBBAA); 0 for the row's colour.</summary>
        public uint Color;
        /// <summary>True: a bar under the text, filled to <see cref="Fill"/> (0..1).</summary>
        public bool HasBar;
        public double Fill;

        public bool SameAs(in ModTableCell o) => Text == o.Text && Color == o.Color && HasBar == o.HasBar && Fill == o.Fill;
    }

    /// <summary>API 35 (lane B422): one row of a <see cref="ModItemKind.Table"/> item.</summary>
    public sealed class ModTableRow
    {
        public readonly List<ModTableCell> Cells = new List<ModTableCell>(4);
        /// <summary>The row's text colour (0 for the style's own).</summary>
        public uint Color;
        /// <summary>Drawn dim (a member who has not joined).</summary>
        public bool Muted;
        /// <summary>A tinted row.</summary>
        public bool Highlight;
    }

    /// <summary>API 21 (lane B384): window chrome style (<c>style</c> on <c>ffxu.ui.window</c>).</summary>
    public enum ModWindowStyle { Default = 0, Blitz = 1 }

    /// <summary>
    /// When a window shows (<c>show</c>): in the field, in a battle, while one of the game's own menus is open, or
    /// (API 17) beside the airship password screen (<see cref="Password"/>), or (API 18) on the compilation sphere's own
    /// screen (<see cref="Sphere"/>; nothing else shows there), or (API 35, lane B422) over FFXU's Esc menu
    /// (<see cref="PcMenu"/>: then, alone, with none of the others up). Every other window hides under the Esc menu,
    /// in movies, and while the map, the developer panel, a save screen or character/aeon name entry is up; a
    /// <see cref="PcMenu"/> window hides there too, except under the Esc menu.
    /// </summary>
    [Flags]
    public enum ModShow { None = 0, Field = 1, Battle = 2, Menus = 4, Password = 8, Sphere = 16, PcMenu = 32, Always = Field | Battle | Menus }

    /// <summary>One element of a window. Fields that don't apply to its kind stay at their defaults.</summary>
    public sealed class ModItem
    {
        public ModItemKind Kind;
        /// <summary>The mod's name for it (<c>id</c>), for <c>ffxu.ui.set</c>; "" for none.</summary>
        public string Id = "";
        /// <summary>Text: the line. Row: the label. Bar: the label (left). Button: the label. Image: the file as given.</summary>
        public string Text = "";
        /// <summary>Row: the value (right). Bar: the text on the right ("" none).</summary>
        public string Value = "";
        /// <summary>Bar: the fill, 0..1. Space: the height.</summary>
        public double Number;
        /// <summary>RGBA (0xRRGGBBAA); 0 for the style's own colour.</summary>
        public uint Color;
        /// <summary>Text: the font size (0 for the default). Image, bar: the height (0 for the default).</summary>
        public int Size;
        /// <summary>Image: the width (0 for the picture's own, scaled to <see cref="Size"/>).</summary>
        public int Width;
        public bool Bold;
        /// <summary>API 21 (lane B384): Row accent highlight (left stripe and tinted row, e.g. player's team).</summary>
        public bool Highlight;
        /// <summary>Text: 0 left, 1 centre, 2 right.</summary>
        public int Align;
        /// <summary>Image: the file's full path, checked to be inside the mod's folder ("" none or refused).</summary>
        public string ImagePath = "";
        /// <summary>List: the rows. Selected is 1-based (0 none).</summary>
        public readonly List<string> Rows = new List<string>();
        public int Selected;
        /// <summary>API 28: Section collapsed/disabled/hint; Cards max height &amp; scroll delta; Tabs/Cards storage.</summary>
        public bool Collapsed, Disabled;
        public string Hint = "";
        public int MaxHeight;
        public int ScrollVersion;
        public float ScrollDelta;
        public readonly List<ModTabEntry> Tabs = new List<ModTabEntry>();
        public readonly List<ModCardRow> Cards = new List<ModCardRow>();
        /// <summary>API 35 (lane B422): Table columns and rows (Size is its font size, 0 for 13; MaxHeight scrolls it).</summary>
        public readonly List<ModTableColumn> Columns = new List<ModTableColumn>(4);
        public readonly List<ModTableRow> Table = new List<ModTableRow>(8);
        /// <summary>Lane B610: how many rows (a list's, a table's, cards, tabs) and table columns the mod gave past the
        /// host's cap. They are not kept; the view says how many are missing.</summary>
        public int Cut, CutColumns;
        /// <summary>API 48 (lane B464): the flow graph and its canvas size; <see cref="FlowPath"/> is the live route
        /// through it (node ids, in order). Null until a flow item is read.</summary>
        public FlowGraph Flow;
        public int FlowWidth, FlowHeight;
        /// <summary>Lane B610: the canvas height the mod asked for, 0 for what the graph needs; <c>ffxu.ui.set</c> keeps it.</summary>
        internal int FlowAskedHeight;
        public string[] FlowPath = Array.Empty<string>();
        /// <summary>API 58 (lane B597): the text field of a <see cref="ModItemKind.TextInput"/> item (null for the others). Its
        /// text and focus belong to its id, not to this place in the window (<see cref="ModWindow.Inputs"/>).</summary>
        public ModTextInput Input;
        /// <summary>Button: on_click. List/Cards: on_select(i). Tabs: on_click(id). Section: on_toggle(collapsed).</summary>
        internal DynValue Handler;
        /// <summary>Changed since the view last drew it.</summary>
        public bool Dirty = true;

        // ---- mod API 66 (lane ui-api66-wire): such an item goes with its id, not with its place, so what the player changed is in it ----

        /// <summary>The place in <see cref="ModWindow.Items"/> of the section, line or columns that holds it; -1 for none.</summary>
        public int Parent = -1;
        /// <summary><see cref="Disabled"/>, or in something that is.</summary>
        public bool Dim;
        public string Help = "";
        public ModUiRole Role;
        /// <summary>Text: one line, and an ellipsis where it ends too early.</summary>
        public bool NoWrap;
        /// <summary>Tabs: drawn as chips.</summary>
        public bool Chips;
        /// <summary>Tabs: the mod marks them itself (<c>active</c>), so a press moves no highlight.</summary>
        public bool ByFlags;
        /// <summary>Section: it stays at its end while the player is there; its share of the width beside the others of its columns.</summary>
        public bool StickToEnd;
        public float Grow;
        /// <summary>The ids of the rows (cards, options, a table's rows), null for one without; and which of them are no press.</summary>
        public readonly List<string> RowIds = new List<string>();
        public readonly List<bool> RowOff = new List<bool>();
        public bool Checked;
        /// <summary>Choice: its options are on show.</summary>
        public bool Open;
        /// <summary>Number: its ends (infinite for none) and its step. <see cref="Number"/> is what it shows, <see cref="Value"/> that in words.</summary>
        public double Min = double.NegativeInfinity, Max = double.PositiveInfinity, Step = 1;
        public bool Slider;
        public string Format = "";
        /// <summary>Number: the player has hold of it, and what it was before.</summary>
        internal bool Editing;
        internal double EditFrom;
        /// <summary>Number: it has one value to take, so there is nothing to press.</summary>
        internal bool Fixed => Min >= Max;
        internal ModUiAskState<bool> FlagState;
        internal ModUiAskState<double> NumberState;
        internal ModUiAskState<ModUiPick> PickState;

        internal void Reset(ModItemKind kind)
        {
            Kind = kind; Id = ""; Text = ""; Value = ""; Number = 0; Color = 0; Size = 0; Width = 0; Bold = false; Highlight = false; Align = 0;
            ImagePath = ""; Rows.Clear(); Selected = 0; Collapsed = false; Disabled = false; Hint = ""; MaxHeight = 0;
            ScrollVersion = 0; ScrollDelta = 0f; Tabs.Clear(); Cards.Clear(); Columns.Clear(); Table.Clear(); Handler = null; Dirty = true;
            Parent = -1;
            Input = null; Cut = 0; CutColumns = 0; Flow = null; FlowWidth = 0; FlowHeight = 0; FlowAskedHeight = 0; FlowPath = Array.Empty<string>();
        }
    }

    /// <summary>API 66: a picked row: by its id, or by its number where it has none (0: no row).</summary>
    public readonly struct ModUiPick : IEquatable<ModUiPick>
    {
        public readonly string Id;
        public readonly int Row;
        public ModUiPick(string id) { Id = id; Row = 0; }
        public ModUiPick(int row) { Id = null; Row = row; }
        public bool Equals(ModUiPick o) => Row == o.Row && string.Equals(Id, o.Id, StringComparison.Ordinal);
        public override bool Equals(object o) => o is ModUiPick p && Equals(p);
        public override int GetHashCode() => Id != null ? Id.GetHashCode() : Row;
    }

    /// <summary>API 66: whether a window is under the battle's HUD or over it (<c>layer</c>); without the word the host says.</summary>
    public enum ModWindowLayer { Host, Under, Over }

    /// <summary>One window of a mod (<c>ffxu.ui.window(id, spec)</c>).</summary>
    public sealed class ModWindow
    {
        public string ModId = "", Id = "";
        /// <summary>The order windows were opened in (stacks windows that share an anchor).</summary>
        public long Order;
        public ModAnchor Anchor;
        /// <summary>True: placed in the full window; false: in FFXU's safe area (the box the menus and HUD use).</summary>
        public bool Full;
        public float X, Y, Width, Height;
        public ModShow Show = ModShow.Field | ModShow.Battle;
        /// <summary>The battler the window floats over (0..31), or -1.</summary>
        public int Follow = -1;
        /// <summary>
        /// Lane B349: whether this window smoothly shifts away from standing HUD keep-outs. Defaults to false for
        /// screen-anchored windows (so fixed-anchor user mods stay exactly where they asked) and true for
        /// battler-following windows; mods opt in or out via <c>avoid_hud = true|false</c>.
        /// </summary>
        public bool AvoidHud;
        /// <summary>API 10 (lane B270): draw without panel chrome (transparent background, no border/padding), for floating icons.</summary>
        public bool Bare;
        /// <summary>API 21 (lane B384): visual style (<see cref="ModWindowStyle.Blitz"/> matches blitz cards in Remastered and game windows in Classic).</summary>
        public ModWindowStyle Style;
        public string Title = "";
        /// <summary>Lane B395: the title bar folds the body. A click overrides <see cref="Collapsed"/> until the mod
        /// passes a different value. Ignored when the window is bare or has no title.</summary>
        public bool Collapsible;
        /// <summary>Lane B395: the body is hidden. The title stays, with a fold mark. Lane B538: the window is then its
        /// title bar alone as drawn (its height comes back when it expands), and a window that remembers keeps the
        /// player's fold across closes, as it keeps the place and the size.</summary>
        public bool Collapsed;
        /// <summary>The <c>collapsed</c> value last passed by the mod. A player click holds until this changes.</summary>
        internal bool CollapsedAsked;
        /// <summary>False until the mod has passed <c>collapsed</c> once, so the first ask is always taken.</summary>
        internal bool CollapsedSeen;
        /// <summary>API 28 (lane B421): title bar drags the window inside its layer and clamps to viewport.</summary>
        public bool Draggable;
        /// <summary>API 28: active top-left position in layer-local UI pixels when dragged or restored from store.</summary>
        public bool HasDragPos;
        public float DragX, DragY;
        internal bool HasDragPosAsked;
        internal float DragPosAskedX, DragPosAskedY;
        /// <summary>API 28: optional maximum window height (clamped to viewport). API 50: a resizable window's
        /// maximum height too (the grip stops there), so the one field keeps one meaning.</summary>
        public float MaxHeight;
        /// <summary>
        /// API 50 (lane B506): a grip at the lower right corner resizes the window by drag (a mouse tool; keyboard and
        /// pad players keep the spec's size). Needs a title, a window that is not bare and one that does not follow a
        /// battler. Its minimum and maximum are <see cref="MinWidth"/>/<see cref="MinHeight"/> and
        /// <see cref="MaxWidth"/>/<see cref="MaxHeight"/>.
        /// </summary>
        public bool Resizable;
        public float MinWidth, MinHeight, MaxWidth;
        /// <summary>API 50: the player has resized the window; its size in layer-local UI pixels is here.</summary>
        public bool HasSize;
        public float SizeW, SizeH;
        /// <summary>The window's current width/height in layer-local UI pixels: the player's size when it has
        /// one, else the spec's ask. Fix B506: a resize keeps the spec fields (a redraw re-asserts them), so
        /// readers of the drawn size must come here — the frame painter and the drag clamp read the stale
        /// spec width after a resize.</summary>
        public float CurrentWidth => HasSize ? SizeW : Width;
        public float CurrentHeight => HasSize ? SizeH : Height;
        internal bool HasSizeAsked;
        internal float SizeAskedW, SizeAskedH;
        /// <summary>API 58 (lane B597): the window's text fields, one for each id its items name.</summary>
        internal readonly List<ModTextInput> Inputs = new List<ModTextInput>();
        internal DynValue OnMove;
        /// <summary>API 35 (lane B422): an [×] at the right end of the title bar closes the window (as <c>ffxu.ui.close</c>
        /// does) and then calls <see cref="OnClose"/>. Needs a title; never on a bare window.</summary>
        public bool Closable;
        /// <summary>API 35: called after the player closed the window with its [×].</summary>
        internal DynValue OnClose;
        /// <summary>
        /// API 41 (review B473): the key of one of the mod's own bool settings (<c>ffxu.ui.settings</c>). The [×] turns it
        /// off before <see cref="OnClose"/> runs, as Settings › Mods would, so the card shows the window's setting as off.
        /// Null when the window's [×] only closes it.
        /// </summary>
        public string CloseSetting;
        /// <summary>
        /// API 35: the host keeps where the player last dropped the window, by its id, for as long as the mod runs, and
        /// opens it there in place of its anchor and of an unchanged <c>drag_x</c>/<c>drag_y</c>. Needs <see cref="Draggable"/>.
        /// </summary>
        public bool Remember;
        /// <summary>The elements; the first <see cref="Count"/> are in use (the rest are kept to be reused).</summary>
        public readonly List<ModItem> Items = new List<ModItem>();
        public int Count;
        /// <summary>The place, size, title or the kinds of its elements changed (the view re-lays it out).</summary>
        public bool LayoutDirty = true;
        /// <summary>Some element's content changed (each says which with <see cref="ModItem.Dirty"/>).</summary>
        public bool Dirty = true;
        /// <summary>API 66: its mod is at that API, so its items go with their ids and it is drawn from the theme table.</summary>
        public bool Modern;
        public ModWindowLayer Layer;
        /// <summary>API 66: the stamp its spec was built for (<c>ffxu.ui.window(id, stamp, build)</c>): a text, or a number, or none.</summary>
        internal bool Stamped;
        internal string StampText;
        internal double StampNumber;
        /// <summary>API 66: the keys the window names (<c>keys</c>), each with its handler.</summary>
        internal readonly Dictionary<UnityEngine.InputSystem.Key, DynValue> NamedKeys = new Dictionary<UnityEngine.InputSystem.Key, DynValue>();
        internal DynValue OnKey;
        /// <summary>API 27: called with the new state when the player folds or unfolds the window by its title.</summary>
        internal DynValue OnFold;
        /// <summary>The window wants on_key (the view watches the keyboard while the pointer is over it).</summary>
        public bool WantsKeys => OnKey != null || NamedKeys.Count > 0;
        /// <summary>Whether a button or list makes it take the pointer.</summary>
        public bool Interactive;
    }

    /// <summary>Colours by name (FFXU's UI palette) and in #rgb, #rrggbb or #rrggbbaa.</summary>
    public static class ModColors
    {
        private static readonly (string Name, uint Rgba)[] Named =
        {
            ("text", 0xf4f5ecff), ("title", 0xb1dcccff), ("accent", 0x84c8baff), ("gold", 0xffe1aaff),
            ("hp", 0x84c8baff), ("mp", 0x7fb2e8ff), ("low", 0xffb378ff), ("bad", 0xff9d8aff), ("good", 0xa3ffb0ff),
            ("muted", 0xa3adaeff), ("white", 0xffffffff), ("black", 0x000000ff),
        };

        /// <summary>The names, for the error message.</summary>
        public static string Names
        {
            get
            {
                var b = new System.Text.StringBuilder();
                foreach (var (n, _) in Named) { if (b.Length > 0) b.Append(", "); b.Append(n); }
                return b.ToString();
            }
        }

        /// <summary>Reads a colour; false when it is neither a name nor a hex colour.</summary>
        public static bool TryParse(string s, out uint rgba)
        {
            rgba = 0;
            if (string.IsNullOrEmpty(s)) return false;
            if (s[0] == '#')
            {
                int n = s.Length - 1;
                if (n != 3 && n != 6 && n != 8) return false;
                uint v = 0;
                for (int i = 1; i < s.Length; i++)
                {
                    int d = Hex(s[i]);
                    if (d < 0) return false;
                    v = v << 4 | (uint)d;
                }
                if (n == 3) v = (v >> 8 & 0xf) * 0x11u << 24 | (v >> 4 & 0xf) * 0x11u << 16 | (v & 0xf) * 0x11u << 8 | 0xff;
                else if (n == 6) v = v << 8 | 0xff;
                rgba = v;
                return true;
            }
            foreach (var (name, value) in Named)
                if (string.Equals(name, s, StringComparison.Ordinal)) { rgba = value; return true; }
            return false;
        }

        private static int Hex(char c) => c >= '0' && c <= '9' ? c - '0' : c >= 'a' && c <= 'f' ? c - 'a' + 10 : c >= 'A' && c <= 'F' ? c - 'A' + 10 : -1;
    }
}
