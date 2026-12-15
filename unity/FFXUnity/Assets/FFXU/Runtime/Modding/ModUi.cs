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
    public enum ModItemKind { Text, Row, Bar, Image, Button, List, Space }

    /// <summary>API 21 (lane B384): window chrome style (<c>style</c> on <c>ffxu.ui.window</c>).</summary>
    public enum ModWindowStyle { Default = 0, Blitz = 1 }

    /// <summary>
    /// When a window shows (<c>show</c>): in the field, in a battle, while one of the game's own menus is open, or
    /// (API 17) beside the airship password screen (<see cref="Password"/>), or (API 18) on the compilation sphere's own
    /// screen (<see cref="Sphere"/>; nothing else shows there). Every window hides under the Esc menu,
    /// in movies, and while the map, the developer panel, a save screen or character/aeon name entry is up.
    /// </summary>
    [Flags]
    public enum ModShow { None = 0, Field = 1, Battle = 2, Menus = 4, Password = 8, Sphere = 16, Always = Field | Battle | Menus }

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
        /// <summary>Button: on_click. List: on_select(i). Kept with the mod's Lua state.</summary>
        internal DynValue Handler;
        /// <summary>Changed since the view last drew it.</summary>
        public bool Dirty = true;

        internal void Reset(ModItemKind kind)
        {
            Kind = kind; Id = ""; Text = ""; Value = ""; Number = 0; Color = 0; Size = 0; Width = 0; Bold = false; Highlight = false; Align = 0;
            ImagePath = ""; Rows.Clear(); Selected = 0; Handler = null; Dirty = true;
        }
    }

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
        /// <summary>Lane B395: the body is hidden. The title stays, with a fold mark.</summary>
        public bool Collapsed;
        /// <summary>The <c>collapsed</c> value last passed by the mod. A player click holds until this changes.</summary>
        internal bool CollapsedAsked;
        /// <summary>False until the mod has passed <c>collapsed</c> once, so the first ask is always taken.</summary>
        internal bool CollapsedSeen;
        /// <summary>The elements; the first <see cref="Count"/> are in use (the rest are kept to be reused).</summary>
        public readonly List<ModItem> Items = new List<ModItem>();
        public int Count;
        /// <summary>The place, size, title or the kinds of its elements changed (the view re-lays it out).</summary>
        public bool LayoutDirty = true;
        /// <summary>Some element's content changed (each says which with <see cref="ModItem.Dirty"/>).</summary>
        public bool Dirty = true;
        internal DynValue OnKey;
        /// <summary>API 27: called with the new state when the player folds or unfolds the window by its title.</summary>
        internal DynValue OnFold;
        /// <summary>API 31 (lane B432): the title bar drags the window across the viewport (ignored on bare/untitled windows).</summary>
        public bool Draggable;
        /// <summary>API 31: current drag offset in layer coordinates, kept across redraws and reported to <see cref="OnMove"/>.</summary>
        public float DragX, DragY;
        /// <summary>API 31: true once the player or mod has set a drag offset (suppresses auto HUD-avoidance fight).</summary>
        public bool DragMoved;
        internal float DragXAsked, DragYAsked;
        internal bool DragPosSeen;
        /// <summary>API 31: called with <c>(x, y)</c> when the player finishes dragging the window.</summary>
        internal DynValue OnMove;
        /// <summary>The window wants on_key (the view watches the keyboard while the pointer is over it).</summary>
        public bool WantsKeys => OnKey != null;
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
