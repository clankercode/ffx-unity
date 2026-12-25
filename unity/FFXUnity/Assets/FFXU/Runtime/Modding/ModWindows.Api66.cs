// FFXU (lane ui-api66-wire): the windows of mods at API 66 as they are drawn: every colour, size and corner from the theme table
// (ModUiTheme.cs) in the look the game has now, items inside sections, lines and columns, and the checkbox, the choice and the
// number with the mouse, the keyboard and the pad. An item's elements go with the item, not with its place. The windows of older
// mods are drawn in ModWindows.cs, as they were.
using System;
using System.Collections.Generic;
using FFXU.Runtime;
using FFXU.Runtime.UI;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace FFXU.Modding
{
    public sealed partial class ModWindows
    {
        /// <summary>The elements of one item.</summary>
        private sealed class Part
        {
            internal ModItem Item;
            internal VisualElement Root;
            /// <summary>The label of a control, in the column its section shares.</summary>
            internal Label Label;
            /// <summary>Where the items it holds go, and the scroll area that is in (a section with a max_height).</summary>
            internal VisualElement Holder;
            internal ScrollView Scroll;
            internal FlowView Flow;
            /// <summary>Its own parts, by kind (see <see cref="Make66"/>).</summary>
            internal VisualElement A, B, C, D, E;
            /// <summary>The element of it the pointer is on, and the one it is down on.</summary>
            internal VisualElement Hot, Down;
            /// <summary>The item that holds it (null: the window), and its place there.</summary>
            internal ModItem In;
            internal int At, Next, Pass;
            internal float Column = ModUiTheme.LabelColumnMin;
            /// <summary>The picked row that was last brought into view.</summary>
            internal int Revealed = -1;
            /// <summary>How far down a section's scroll area went when it was last laid out.</summary>
            internal float End;
            /// <summary>What a number or a choice has beside its label, and whether that stands under the label.</summary>
            internal VisualElement Group;
            internal bool Over;
            /// <summary>How much of it went for want of room. 1: a number's track, a choice's two step buttons. Then a number alone, 2: the
            /// padding of its value; 3: the place beside it, so its buttons stand over and under it.</summary>
            internal int Squeeze;
            /// <summary>What the value's words need, without their box.</summary>
            internal float Words;
            internal bool InLine => In != null && In.Kind == ModItemKind.Line;
        }

        private static readonly Vector2 NoPlace = new Vector2(float.NaN, float.NaN);
        private const float LineGap = 8f, ColumnGap = 12f, SectionInset = 8f, OptionsHeight = 214f, TipWidth = 320f;
        /// <summary>A number's value, its slider's track and a choice's box: as wide as they like to be, and the least they are of use at.
        /// Beside its label a slider has at least <see cref="TrackShort"/>; with less it goes under it.</summary>
        private const float NumberWidth = 72f, NumberLeast = 56f, StepGap = 4f, TrackWidth = 60f, TrackShort = 40f, TrackLeast = 30f, TrackGap = 6f, ChoiceLeast = 64f, FieldWidth = 120f;
        /// <summary>What a value's box has beside its words, padding and frame: as every control, and squeezed.</summary>
        private const float ValueEdge = 18f, ValueEdgeLeast = 4f;
        /// <summary>What a section's scrollbar takes of its rows while it shows: its own width (ffxu.uss) and the gap to it.</summary>
        internal const float ScrollbarRoom = 10f + ScrollbarGap;

        /// <summary>The colour of a part every window has: the theme's at API 66, <paramref name="older"/> below.</summary>
        private static Color Of(View v, ModUiColor token, Color older) => v.Look != null ? v.Look[token] : older;

        /// <summary>The scroll area of an item, or null: the item itself, or what a section holds.</summary>
        private static ScrollView ScrollAt(View v, int i) => v.Items[i] as ScrollView ?? (i < v.Parts.Count ? v.Parts[i].Scroll : null);
        private static bool Nested(View v, int i) => i < v.Parts.Count && v.Parts[i].In != null;

        // ---- each frame ----------------------------------------------------------------------------------------------------------

        /// <summary>Before a window is laid out: the player may have changed the look (F7).</summary>
        private void Look66(View v)
        {
            if (!v.Window.Modern) return;
            // its columns stand by this: another screen, or the player gave the window a width
            float room = v.Window.CurrentWidth <= 0f && LayerFor(v.Window) is { } layer && layer.layout.width > 1f ? layer.layout.width : 0f;
            if (Mathf.Abs(v.FreeRoom - room) > 0.5f) { v.FreeRoom = room; v.Window.LayoutDirty = true; }
            var look = ModUiTheme.For(_classic);
            if (ReferenceEquals(v.Look, look)) return;
            v.Look = look;
            Title66(v);
            if (v.Close != null) StyleClose(v, v.Close);
            ApplyFold(v);
            var w = v.Window;
            for (int i = 0; i < w.Count; i++) w.Items[i].Dirty = true;
            w.Dirty = true;
        }

        /// <summary>The title's words; a blitz card's have their own colours in both looks (ffxu.uss).</summary>
        private static void Title66(View v) =>
            v.Title.style.color = v.Window.Style == ModWindowStyle.Default ? v.Look[ModUiColor.Title] : new StyleColor(StyleKeyword.Null);

        /// <summary>After it was drawn: the label columns, and the picked rows that are new.</summary>
        private void Settle66(View v)
        {
            var w = v.Window;
            if (w.LayoutDirty || w.Dirty) return;
            if (v.MeasureLabels > 0) { v.MeasureLabels--; Labels66(v); Fit66(v); }
            if (v.Reveals.Count == 0 || v.RevealIn-- > 0) return;
            foreach (var part in v.Reveals) RevealRow(part.Item.Kind == ModItemKind.Choice ? (ScrollView)part.E : (ScrollView)part.Root, part.Item.Selected);
            v.Reveals.Clear();
        }

        private static void Touch(View v, ModItem item) { item.Dirty = true; v.Window.Dirty = true; }

        // ---- the elements, and where they stand ------------------------------------------------------------------------------------

        private void Items66(View v)
        {
            var w = v.Window;
            int pass = ++v.Pass, top = 0;
            Title66(v); // its style may be another now
            v.Items.Clear();
            v.Kinds.Clear();
            v.CardScrollVersions.Clear();
            v.FlowViews.Clear();
            v.Parts.Clear();
            for (int i = 0; i < w.Count; i++)
            {
                var item = w.Items[i];
                if (!v.PartOf.TryGetValue(item, out var part))
                {
                    v.PartOf[item] = part = Make66(v, item);
                    Touch(v, item);
                }
                part.Pass = pass;
                part.Next = 0;
                v.Items.Add(part.Root);
                v.Kinds.Add(item.Kind);
                v.CardScrollVersions.Add(item.ScrollDelta != 0f ? item.ScrollVersion - 1 : item.ScrollVersion); // one not drawn yet is still to come
                v.FlowViews.Add(part.Flow);
                v.Parts.Add(part);
                if (item.Kind == ModItemKind.Section) SectionArea(v, part);
                var holder = item.Parent < 0 ? null : v.Parts[item.Parent];
                var into = holder?.Holder ?? v.Body;
                int at = holder != null ? holder.Next++ : top++;
                if (at >= into.childCount || into[at] != part.Root) into.Insert(at, part.Root);
                bool was = part.InLine;
                part.In = holder?.Item;
                part.At = at;
                Stand(v, part, was);
            }
            _gone66.Clear();
            foreach (var pair in v.PartOf) if (pair.Value.Pass != pass) _gone66.Add(pair.Key);
            foreach (var item in _gone66)
            {
                var part = v.PartOf[item];
                if (_held == part) _held = null;
                if (v.Over == part) v.Over = null;
                v.Reveals.Remove(part);
                // (what it held may stand elsewhere by now)
                part.Root.RemoveFromHierarchy();
                v.PartOf.Remove(item);
            }
            _gone66.Clear();
            v.MeasureLabels = 2;
        }

        /// <summary>What an item's place asks of its box: side by side in a line and in columns, one under the other elsewhere.</summary>
        private void Stand(View v, Part part, bool wasInLine)
        {
            var st = part.Root.style;
            var item = part.Item;
            bool line = part.InLine, column = part.In != null && part.In.Kind == ModItemKind.Columns;
            st.marginLeft = part.At == 0 ? 0f : line ? LineGap : column ? ColumnGap : 0f;
            if (item.Kind == ModItemKind.Section)
            {
                st.width = item.Width > 0 ? new StyleLength(item.Width) : new StyleLength(StyleKeyword.Auto);
                st.flexGrow = !column ? 0f : item.Grow > 0f ? item.Grow : item.Width > 0 ? 0f : 1f;
                st.flexShrink = column && item.Width == 0 ? 1f : 0f;
                // columns share the width of their window; one as wide as what it holds has none to share, so there each asks for its own
                st.flexBasis = column && item.Width == 0 && v.Window.CurrentWidth > 0f ? new StyleLength(0f) : new StyleLength(StyleKeyword.Auto);
                st.minWidth = 0f;
                st.maxWidth = column && item.Width == 0 && v.FreeRoom > 0f ? new StyleLength(FreeShare(v, item)) : new StyleLength(StyleKeyword.None);
                return;
            }
            if (line)
            {
                bool wide = item.Kind is ModItemKind.Row or ModItemKind.Bar or ModItemKind.List or ModItemKind.Cards or ModItemKind.Table or ModItemKind.Flow
                    || item.Kind == ModItemKind.TextInput && item.Width == 0;
                st.flexGrow = wide ? 1f : 0f;
                st.flexShrink = item.Kind == ModItemKind.Image || item.Kind == ModItemKind.Space ? 0f : 1f;
            }
            else
            {
                // what does not scroll itself keeps its height: squeezed, it would be drawn over the next one
                st.flexShrink = item.Kind is ModItemKind.List or ModItemKind.Cards or ModItemKind.Flow ? 1f : 0f;
                if (!wasInLine) return;
                st.flexGrow = new StyleFloat(StyleKeyword.Null);
                if (item.Kind == ModItemKind.TextInput) st.minWidth = new StyleLength(StyleKeyword.Null); // (Labels66)
                Touch(v, item); // its label had no column
            }
        }

        /// <summary>The most a window as wide as what it holds has inside: its max-width, less its padding and frame (ModWindowFrame,
        /// and ffxu.uss for a blitz card's).</summary>
        private static float FreeMost(View v)
        {
            var w = v.Window;
            if (w.Bare) return v.FreeRoom * 0.92f;
            return w.Style == ModWindowStyle.Blitz ? Mathf.Min(420f, v.FreeRoom) - 22f : v.FreeRoom * 0.92f - 30f;
        }

        /// <summary>The most one of several columns takes in a window as wide as what it holds: its share of the widest the window
        /// gets. Without it the layout works the window's height out from texts that have not wrapped yet, and cuts the rest off.</summary>
        private static float FreeShare(View v, ModItem column)
        {
            var w = v.Window;
            float room = FreeMost(v) + ColumnGap;
            int share = 0;
            for (int i = 0; i < w.Count; i++)
            {
                if (w.Items[i].Parent != column.Parent) continue;
                room -= ColumnGap + w.Items[i].Width;
                if (w.Items[i].Width == 0) share++;
            }
            return Mathf.Max(80f, room / Mathf.Max(1, share));
        }

        private static VisualElement Box(string name, FlexDirection way = FlexDirection.Column)
        {
            var e = new VisualElement { name = name, pickingMode = PickingMode.Ignore };
            e.style.flexDirection = way;
            return e;
        }

        private static Button Press(string name, string text = "")
        {
            var b = new Button { name = name, text = text, focusable = false };
            b.style.marginLeft = 0; b.style.marginRight = 0; b.style.marginTop = 0; b.style.marginBottom = 0;
            return b;
        }

        /// <summary>The label of a control, at the start of its row.</summary>
        private static Label RowLabel(Part part, VisualElement row)
        {
            part.Label = TextLabel(ModUiTheme.BodyText, Color.white);
            part.Label.name = "mod-label";
            row.Add(part.Label);
            return part.Label;
        }

        /// <summary>What a control has beside its label, as one: it may go under it (<see cref="Arrange"/>).</summary>
        private static VisualElement Group(string name, VisualElement row)
        {
            var group = Box(name, FlexDirection.Row);
            group.style.alignItems = Align.Center;
            group.style.flexShrink = 1;
            row.Add(group);
            return group;
        }

        /// <summary>A control whose width changed is fitted into it again (<see cref="Fit66"/>).</summary>
        private static void FitsAgain(View v, VisualElement root) =>
            root.RegisterCallback<GeometryChangedEvent>(e => { if (e.oldRect.width != e.newRect.width && v.MeasureLabels == 0) v.MeasureLabels = 1; });

        /// <summary>A scroll area without the keyboard's focus: UI Toolkit's own navigation gave it to the scrollbars, so an arrow the
        /// player walks with scrolled a window as well. Asked while the area is empty: a text field in it has a focus of its own.</summary>
        private static T Unfocused<T>(T scroll) where T : VisualElement
        {
            FfxuKeys.DisableFocusRecursive(scroll);
            return scroll;
        }

        private Part Make66(View v, ModItem item)
        {
            var w = v.Window;
            var part = new Part { Item = item };
            int Index() => w.Items.IndexOf(item);
            switch (item.Kind)
            {
                case ModItemKind.Row: case ModItemKind.Bar: case ModItemKind.Image: case ModItemKind.Space: case ModItemKind.Tabs:
                case ModItemKind.List: case ModItemKind.Cards: case ModItemKind.Table:
                    part.Root = Unfocused(Make(v, -1, item.Kind));
                    break;
                case ModItemKind.Button:
                {
                    var b = Press("mod-button");
                    b.style.marginTop = 3; b.style.marginBottom = 3;
                    b.clicked += () => Pressed(() => _host.Click(w, Index()));
                    Hot(v, part, b);
                    part.Root = b;
                    break;
                }
                case ModItemKind.Flow:
                {
                    var scroll = Unfocused(MakeScroll());
                    scroll.name = "mod-flow-scroll";
                    scroll.horizontalScrollerVisibility = ScrollerVisibility.Auto;
                    scroll.style.marginTop = 2; scroll.style.marginBottom = 2;
                    scroll.style.flexGrow = 0;
                    part.Flow = new FlowView(node => Pressed(() => _host.ClickNode(w, Index(), node)));
                    part.Root = scroll;
                    break;
                }
                case ModItemKind.Section:
                {
                    // A: the head, B: its hint
                    var root = Box("mod-section");
                    root.style.marginTop = 2; root.style.marginBottom = 2;
                    var head = Box("mod-section-head", FlexDirection.Row);
                    head.pickingMode = PickingMode.Position;
                    head.style.justifyContent = Justify.SpaceBetween;
                    head.style.alignItems = Align.Center;
                    head.style.marginTop = 2; head.style.marginBottom = 3;
                    ModUiTheme.Padding(head, 8f, 4f);
                    var words = TextLabel(ModUiTheme.BodyText, Color.white);
                    words.style.unityFontStyleAndWeight = FontStyle.Bold;
                    words.style.flexShrink = 1;
                    FoldMark.Attach(words, SectionFoldBox);
                    var hint = TextLabel(ModUiTheme.NoteText, Color.white);
                    hint.style.marginLeft = 8;
                    hint.style.unityTextAlign = TextAnchor.MiddleRight;
                    head.Add(words);
                    head.Add(hint);
                    OnClick(head, () => _host.ToggleSection(w, Index()));
                    Hot(v, part, head);
                    root.Add(head);
                    part.Root = root;
                    part.A = head;
                    part.B = hint;
                    break;
                }
                case ModItemKind.Line:
                {
                    var line = Box("mod-line", FlexDirection.Row);
                    line.style.alignItems = Align.Center;
                    line.style.flexWrap = Wrap.Wrap;
                    part.Root = part.Holder = line;
                    break;
                }
                case ModItemKind.Columns:
                {
                    var columns = Box("mod-columns", FlexDirection.Row);
                    columns.style.alignItems = Align.FlexStart;
                    part.Root = part.Holder = columns;
                    break;
                }
                case ModItemKind.TextInput:
                {
                    // A: the place of the field
                    var row = Box("mod-field", FlexDirection.Row);
                    RowLabel(part, row);
                    part.A = Make(v, -1, ModItemKind.TextInput);
                    part.A.style.flexShrink = 1;
                    row.Add(part.A);
                    FitsAgain(v, row);
                    part.Root = row;
                    break;
                }
                case ModItemKind.Checkbox:
                {
                    // A: the box, B: its mark
                    var row = Box("mod-check", FlexDirection.Row);
                    RowLabel(part, row);
                    part.A = Box("mod-check-box");
                    part.B = Box("mod-check-mark");
                    part.A.Add(part.B);
                    row.Add(part.A);
                    FitsAgain(v, row);
                    OnClick(row, () => _host.Toggle(w, Index()));
                    Hot(v, part, row);
                    part.Root = row;
                    break;
                }
                case ModItemKind.Choice:
                {
                    // A: the box, B and C: one back and one on, D: the row, E: the options, shown under it
                    var root = Box("mod-choice");
                    var row = Box("mod-choice-row", FlexDirection.Row);
                    RowLabel(part, row);
                    var back = Press("mod-choice-prev", "‹");
                    var box = Press("mod-choice-box");
                    var on = Press("mod-choice-next", "›");
                    back.clicked += () => Pressed(() => _host.StepChoice(w, Index(), -1));
                    on.clicked += () => Pressed(() => _host.StepChoice(w, Index(), 1));
                    box.clicked += () => Pressed(() => _host.OpenChoice(w, Index(), !item.Open));
                    FoldMark.Attach(box, ListFoldBox);
                    part.Group = Group("mod-choice-parts", row);
                    part.Group.Add(back); part.Group.Add(box); part.Group.Add(on);
                    Hot(v, part, back); Hot(v, part, box); Hot(v, part, on);
                    var list = Unfocused(MakeScroll());
                    list.name = "mod-choice-list";
                    list.style.flexGrow = 0; list.style.flexShrink = 0;
                    list.style.maxHeight = OptionsHeight;
                    list.contentViewport.style.flexShrink = 1;
                    list.contentViewport.style.minHeight = 0;
                    root.Add(row);
                    root.Add(list);
                    part.Root = root;
                    part.A = box; part.B = back; part.C = on; part.D = row; part.E = list;
                    FitsAgain(v, root);
                    break;
                }
                case ModItemKind.Number:
                {
                    // A: the value, B: minus, C: plus, D: the slider, E: its fill
                    var row = Box("mod-number", FlexDirection.Row);
                    RowLabel(part, row);
                    var minus = Press("mod-number-minus", "−");
                    var plus = Press("mod-number-plus", "+");
                    var value = TextLabel(ModUiTheme.BodyText, Color.white);
                    value.name = "mod-number-value";
                    part.D = Box("mod-number-track");
                    part.D.pickingMode = PickingMode.Position;
                    part.D.style.justifyContent = Justify.Center;
                    part.D.style.flexGrow = 1; part.D.style.flexShrink = 1; part.D.style.flexBasis = TrackWidth;
                    part.D.style.minWidth = TrackLeast;
                    part.D.style.height = ModUiTheme.ControlHeight;
                    part.D.style.marginLeft = TrackGap; part.D.style.marginRight = TrackGap;
                    var track = Box("mod-number-bar");
                    part.E = Box("mod-number-fill");
                    track.Add(part.E);
                    part.D.Add(track);
                    part.Group = Group("mod-number-parts", row);
                    part.Group.Add(minus); part.Group.Add(part.D); part.Group.Add(value); part.Group.Add(plus);
                    FitsAgain(v, row);
                    part.A = value; part.B = minus; part.C = plus;
                    // the drawn state first: the step's own handler keeps the press from everything after it
                    Hot(v, part, minus); Hot(v, part, plus); Hot(v, part, part.D);
                    HoldStep(w, part, minus, -1);
                    HoldStep(w, part, plus, 1);
                    Slide(w, part, part.D);
                    part.Root = row;
                    break;
                }
                default:
                    part.Root = TextLabel(ModUiTheme.BodyText, Color.white);
                    break;
            }
            return part;
        }

        /// <summary>A press runs its handler, and the password screen has its keys again.</summary>
        private void Pressed(Action act)
        {
            act();
            KeepNameEntryKeys();
        }

        /// <summary>The pointer on an element, and the button down on it, are drawn.</summary>
        private static void Hot(View v, Part part, VisualElement e)
        {
            void Set(ref VisualElement field, VisualElement to)
            {
                if (field == to) return;
                field = to;
                Touch(v, part.Item);
            }
            e.RegisterCallback<PointerEnterEvent>(_ => Set(ref part.Hot, e));
            e.RegisterCallback<PointerLeaveEvent>(_ => { if (part.Hot == e) Set(ref part.Hot, null); });
            e.RegisterCallback<PointerDownEvent>(d => { if (d.button == 0) Set(ref part.Down, e); }, TrickleDown.TrickleDown);
            e.RegisterCallback<PointerUpEvent>(_ => { if (part.Down == e) Set(ref part.Down, null); }, TrickleDown.TrickleDown);
            e.RegisterCallback<PointerCaptureOutEvent>(_ => { if (part.Down == e) Set(ref part.Down, null); }, TrickleDown.TrickleDown);
        }

        private ModUiState StateOf(Part part, VisualElement e) => part.Item.Dim ? ModUiState.Disabled : part.Down == e ? ModUiState.Pressed
            : part.Hot == e ? ModUiState.Hover : ModUiState.Normal;

        /// <summary>The state of a control's box: the one the keys go to has the gold frame.</summary>
        private ModUiState BoxState(Part part, VisualElement e) => !part.Item.Dim && _marked == part ? ModUiState.Focus : StateOf(part, e);

        /// <summary>A section with a max_height scrolls what it holds; without one it is a plain box.</summary>
        private void SectionArea(View v, Part part)
        {
            bool scrolls = part.Item.MaxHeight > 0;
            if (part.Holder != null && scrolls == (part.Scroll != null)) return;
            var old = (VisualElement)part.Scroll ?? part.Holder;
            if (scrolls)
            {
                var scroll = Unfocused(MakeScroll());
                scroll.name = "mod-section-scroll";
                scroll.style.flexGrow = 0; scroll.style.flexShrink = 0;
                scroll.contentViewport.style.flexShrink = 1;
                scroll.contentViewport.style.minHeight = 0;
                scroll.contentContainer.RegisterCallback<GeometryChangedEvent>(ListGeometry);
                scroll.contentContainer.RegisterCallback<GeometryChangedEvent>(_ => Stick(part));
                scroll.contentViewport.RegisterCallback<GeometryChangedEvent>(_ => Stick(part));
                part.Scroll = scroll;
                part.Holder = scroll.contentContainer;
                part.End = 0f;
                part.Root.Add(scroll);
            }
            else
            {
                part.Scroll = null;
                part.Holder = Box("mod-section-body");
                part.Root.Add(part.Holder);
            }
            if (old != null)
            {
                // what it held is moved by the layout; the rest goes with the old box
                var from = old is ScrollView s ? s.contentContainer : old;
                while (from.childCount > 0) part.Holder.Add(from[0]);
                old.RemoveFromHierarchy();
            }
            Touch(v, part.Item);
        }

        /// <summary><c>stick_to_end</c>: what is added comes into view while the player is at the end, and not while an older line is read.</summary>
        private static void Stick(Part part)
        {
            if (!(part.Scroll is { } scroll)) return;
            float end = Mathf.Max(0f, MoreToShow(scroll));
            if (float.IsNaN(end)) return;
            bool was = scroll.scrollOffset.y >= part.End - 2f;
            part.End = end;
            if (part.Item.StickToEnd && was) scroll.scrollOffset = new Vector2(scroll.scrollOffset.x, end);
        }

        // ---- content ---------------------------------------------------------------------------------------------------------------

        private void Content66(View v)
        {
            var w = v.Window;
            w.Dirty = false;
            for (int i = 0; i < w.Count && i < v.Parts.Count; i++)
            {
                var item = w.Items[i];
                if (!item.Dirty) continue;
                item.Dirty = false;
                Draw66(v, i, item, v.Parts[i], v.Look);
                if (v.Parts[i].Label != null) v.MeasureLabels = 2; // now, and once its style is resolved
            }
        }

        private void Draw66(View v, int i, ModItem item, Part part, ModUiLook look)
        {
            var e = part.Root;
            var w = v.Window;
            bool dim = item.Dim, helps = item.Help.Length > 0;
            switch (item.Kind)
            {
                case ModItemKind.Text:
                {
                    var l = (Label)e;
                    l.text = item.Text;
                    ModUiTheme.StyleText(l, look, item.Role, dim ? ModUiState.Disabled : ModUiState.Normal);
                    if (item.Size > 0) l.style.fontSize = ModUiTheme.TextSize(item.Size, ModUiTheme.BodyText);
                    if (item.Color != 0 && !dim) l.style.color = look.Paint(item.Color);
                    if (item.Bold) l.style.unityFontStyleAndWeight = FontStyle.Bold;
                    l.style.unityTextAlign = item.Align == 1 ? TextAnchor.UpperCenter : item.Align == 2 ? TextAnchor.UpperRight : TextAnchor.UpperLeft;
                    l.style.whiteSpace = item.NoWrap ? WhiteSpace.NoWrap : WhiteSpace.Normal;
                    l.style.textOverflow = item.NoWrap ? TextOverflow.Ellipsis : TextOverflow.Clip;
                    l.style.overflow = item.NoWrap ? Overflow.Hidden : Overflow.Visible;
                    break;
                }
                case ModItemKind.Row:
                {
                    var label = (Label)e[0];
                    var value = (Label)e[1];
                    label.text = item.Text;
                    value.text = item.Value;
                    label.style.fontSize = value.style.fontSize = ModUiTheme.TextSize(item.Size, ModUiTheme.BodyText);
                    label.style.color = look[dim ? ModUiColor.DisabledText : item.Highlight ? ModUiColor.Gold : ModUiColor.Muted];
                    value.style.color = dim ? look[ModUiColor.DisabledText] : item.Color != 0 ? look.Paint(item.Color) : look[ModUiColor.Text];
                    label.style.unityFontStyleAndWeight = item.Highlight ? FontStyle.Bold : FontStyle.Normal;
                    value.style.unityFontStyleAndWeight = item.Bold || item.Highlight ? FontStyle.Bold : FontStyle.Normal;
                    e.style.backgroundColor = item.Highlight ? look[ModUiColor.Selected] : Color.clear;
                    e.style.borderLeftWidth = item.Highlight ? 3f : 0f;
                    e.style.borderLeftColor = look[ModUiColor.Gold];
                    e.style.paddingLeft = item.Highlight ? 5f : 0f;
                    e.style.paddingRight = item.Highlight ? 5f : 0f;
                    break;
                }
                case ModItemKind.Bar:
                {
                    var head = e[0];
                    var label = (Label)head[0];
                    var value = (Label)head[1];
                    label.text = item.Text;
                    value.text = item.Value;
                    label.style.fontSize = value.style.fontSize = ModUiTheme.NoteText;
                    label.style.color = look[dim ? ModUiColor.DisabledText : ModUiColor.Accent];
                    value.style.color = look[dim ? ModUiColor.DisabledText : ModUiColor.Text];
                    head.style.display = item.Text.Length > 0 || item.Value.Length > 0 ? DisplayStyle.Flex : DisplayStyle.None;
                    var track = e[1];
                    track.style.height = item.Size > 0 ? item.Size : 5;
                    track.style.backgroundColor = look[ModUiColor.Track];
                    Round(track, look.IsClassic ? 0f : 2f);
                    var fill = track[0];
                    Round(fill, look.IsClassic ? 0f : 2f);
                    fill.style.width = Length.Percent((float)(item.Number * 100));
                    fill.style.backgroundColor = dim ? look[ModUiColor.DisabledText] : item.Color != 0 ? look.Paint(item.Color) : look[ModUiColor.Accent];
                    break;
                }
                case ModItemKind.Image:
                {
                    var image = (Image)e;
                    var tex = Picture(item.ImagePath);
                    image.image = tex;
                    float h = item.Size > 0 ? item.Size : tex != null ? Mathf.Min(tex.height, 128) : 0;
                    image.style.height = h;
                    image.style.width = item.Width > 0 ? item.Width : tex != null && tex.height > 0 ? h * tex.width / tex.height : 0;
                    image.style.marginTop = image.style.marginBottom = w.Bare ? 0f : 3f;
                    image.style.opacity = dim ? 0.5f : 1f;
                    break;
                }
                case ModItemKind.Button:
                {
                    var b = (Button)e;
                    b.text = item.Text;
                    ModUiTheme.StyleButton(b, look, item.Role, StateOf(part, b));
                    if (item.Color != 0 && !dim) { b.style.borderLeftWidth = 3f; b.style.borderLeftColor = look.Paint(item.Color); }
                    break;
                }
                case ModItemKind.Space: e.style.height = (float)item.Number; break;
                case ModItemKind.List: List66(v, part, (ScrollView)e, item, look); break;
                case ModItemKind.Tabs: Tabs66(v, part, e, item, look); break;
                case ModItemKind.Cards: Cards66(v, i, part, (ScrollView)e, item, look); break;
                case ModItemKind.Table: Table66(v, part, (ScrollView)e, item, look); break;
                case ModItemKind.Flow:
                {
                    var scroll = (ScrollView)e;
                    scroll.style.maxHeight = part.In != null ? HalfScreen(w) : new StyleLength(StyleKeyword.None);
                    part.Flow.Look = look;
                    var canvas = part.Flow.Element(item);
                    if (canvas.parent != scroll.contentContainer) { scroll.contentContainer.Clear(); scroll.contentContainer.Add(canvas); }
                    scroll.style.opacity = dim ? 0.5f : 1f;
                    break;
                }
                case ModItemKind.Section: Section66(v, part, item, look); break;
                case ModItemKind.Line:
                    e.style.justifyContent = item.Align == 1 ? Justify.Center : item.Align == 2 ? Justify.FlexEnd : Justify.FlexStart;
                    break;
                case ModItemKind.TextInput:
                    Label66(v, part, item, look);
                    part.A.style.flexGrow = item.Width > 0 ? 0f : 1f;
                    part.A.style.flexBasis = item.Width > 0 ? new StyleLength(StyleKeyword.Auto) : new StyleLength(FieldWidth);
                    _texts.Place(w, item, part.A);
                    break;
                case ModItemKind.Checkbox:
                    Label66(v, part, item, look);
                    ModUiTheme.StyleCheckbox(part.A, part.B, look, item.Checked, BoxState(part, e));
                    break;
                case ModItemKind.Choice: Choice66(v, part, item, look); break;
                case ModItemKind.Number: Number66(v, part, item, look); break;
            }
            // a line of words takes the pointer only for its help; what is pressed, and what scrolls, always does
            // (a control as a whole: the keys are its own over its label and its value too)
            if (item.Kind is ModItemKind.Checkbox or ModItemKind.Choice or ModItemKind.Number) e.pickingMode = PickingMode.Position;
            else if (!(e is ScrollView || e is Button)) e.pickingMode = helps ? PickingMode.Position : PickingMode.Ignore;
        }

        /// <summary>The row of a control, and its label in the column (<see cref="Labels66"/>).</summary>
        private static void Label66(View v, Part part, ModItem item, ModUiLook look)
        {
            ModUiTheme.StyleRow(part.D != null && item.Kind == ModItemKind.Choice ? part.D : part.Root);
            var label = part.Label;
            if (label.text != item.Text) label.text = item.Text;
            ModUiTheme.StyleRowLabel(label, look, part.Column, item.Dim ? ModUiState.Disabled : ModUiState.Normal);
            label.style.display = item.Text.Length > 0 ? DisplayStyle.Flex : DisplayStyle.None;
            if (!part.InLine)
            {
                label.style.maxWidth = new StyleLength(StyleKeyword.None);
                return;
            }
            // beside others it gives up width, or what it has at its end would be past the window; its label wraps then (a number's
            // and a choice's goes over it instead: Fit66)
            part.Root.style.flexShrink = 1f;
            label.style.width = new StyleLength(StyleKeyword.Auto);
            label.style.flexShrink = part.Group == null ? 1f : 0f;
        }

        /// <summary>The controls of one section (or of the window itself) start at one x: the widest of their labels says where.</summary>
        private static void Labels66(View v)
        {
            for (int i = 0; i < v.Parts.Count; i++)
            {
                var first = v.Parts[i];
                if (first.Label != null && first.InLine)
                {
                    float line = RoomOf(v, first, out bool given), most = line * ModUiTheme.LabelColumnShare;
                    bool typed = first.Item.Kind == ModItemKind.TextInput;
                    float field = first.Item.Width > 0 ? first.Item.Width : FieldWidth;
                    // in a line of a known width a long label may have all but a text field's place; the other controls keep theirs
                    if (given) most = typed ? Mathf.Max(most, line - field) : 0f;
                    first.Label.style.maxWidth = line > 0f && most > 0f ? new StyleLength(most) : new StyleLength(StyleKeyword.None);
                    // with less than this left beside the others a field goes to a row of its own: the line would squeeze it to nothing
                    if (typed)
                    {
                        float label = first.Item.Text.Length == 0 ? 0f : Mathf.Min(most, TextWidth(first.Label, first.Item.Text) + Slack(first.Label) + ModUiTheme.LabelGap);
                        first.Root.style.minWidth = line > 0f ? Mathf.Min(line, label + field) : 0f;
                    }
                }
                if (!InColumn(first)) continue;
                bool seen = false;
                for (int k = 0; k < i && !seen; k++) seen = InColumn(v.Parts[k]) && v.Parts[k].In == first.In;
                if (seen) continue;
                float widest = 0f;
                for (int k = i; k < v.Parts.Count; k++)
                    if (InColumn(v.Parts[k]) && v.Parts[k].In == first.In) widest = Mathf.Max(widest, TextWidth(v.Parts[k].Label, v.Parts[k].Item.Text));
                // the layout stands on whole screen pixels, which may take one of them from the column: never the last letter's room
                if (widest > 0f) widest += Slack(first.Label);
                float column = ModUiTheme.LabelColumn(widest, RoomOf(v, first, out _));
                for (int k = i; k < v.Parts.Count; k++)
                {
                    var part = v.Parts[k];
                    if (!InColumn(part) || part.In != first.In || Mathf.Abs(part.Column - column) < 0.5f && (part.Over || Mathf.Abs(part.Label.style.width.value.value - column) < 0.5f)) continue;
                    part.Column = column;
                    if (part.Over) continue;
                    part.Label.style.width = column;
                    if (part.Item.Kind == ModItemKind.Choice) part.E.style.marginLeft = column;
                }
            }
        }

        /// <summary>One screen pixel and a little, in units: two of them at the least.</summary>
        private static float Slack(VisualElement e)
        {
            float px = e.panel != null ? e.scaledPixelsPerPoint : 1f;
            return px > 0f ? Mathf.Max(2f, 1f / px + 0.5f) : 2f;
        }

        /// <summary>The width an item has where it stands: of what holds it, where a mod or the player gave one; else the most it can get,
        /// which is not what it has now (taking a share of that would change it again). 0 before the first layout. A section that may
        /// scroll counts as if its scrollbar were up: the bar comes and goes with how the controls stand, so that must not follow the
        /// bar, or the window goes from one to the other on every frame.</summary>
        private static float RoomOf(View v, Part part, out bool given)
        {
            var section = part.InLine ? v.PartOf[part.In].In : part.In;
            var holder = section != null ? v.PartOf[section] : null;
            given = v.Window.CurrentWidth > 0f || section != null && section.Width > 0;
            float width;
            if (given) width = holder?.Scroll != null ? holder.Scroll.contentRect.width : part.Root.parent != null ? part.Root.parent.contentRect.width : 0f;
            else if (v.FreeRoom <= 0f) return 0f;
            else width = (holder?.In != null ? FreeShare(v, section) : FreeMost(v)) - (section != null && section.Text.Length > 0 ? SectionInset : 0f);
            if (holder?.Scroll != null) width -= ScrollbarRoom;
            if (part.InLine && part.At > 0) width -= LineGap; // (it has that before it on a row of its own too)
            return width > 1f ? width : 0f; // (NaN is not)
        }

        private static bool InColumn(Part part) => part.Label != null && part.Item.Text.Length > 0 && !part.InLine;

        /// <summary>The last line of an item's rows, about those its cap left out.</summary>
        private static void Note66(VisualElement rows, ModUiLook look)
        {
            if (rows.childCount == 0 || rows[rows.childCount - 1].name != CutName) return;
            var note = rows[rows.childCount - 1];
            note.style.fontSize = ModUiTheme.NoteText;
            note.style.color = look[ModUiColor.Muted];
        }

        /// <summary>The most of the screen a list inside a section takes: past it, it scrolls.</summary>
        private float HalfScreen(ModWindow w)
        {
            var layer = LayerFor(w);
            return layer != null && layer.layout.height > 120f ? Mathf.Max(120f, layer.layout.height * 0.52f) : 360f;
        }

        // ---- the older kinds, in the theme's colours ---------------------------------------------------------------------------------

        private void List66(View v, Part part, ScrollView scroll, ModItem item, ModUiLook look)
        {
            var list = scroll.contentContainer;
            scroll.style.maxHeight = part.In != null ? HalfScreen(v.Window) : new StyleLength(StyleKeyword.None);
            DropCut(list);
            Options66(v, part, list, item, look, "mod-list-row", row => _host.Click(v.Window, v.Window.Items.IndexOf(item), row));
            for (int i = 0; i < item.Rows.Count; i++)
                if (part.Hot != list[i] || item.Dim) list[i].style.borderBottomColor = look[ModUiColor.RowLine];
            if (item.Cut > 0) SayCut(list, ModHost.CutNote(item.Cut, "row", "a list keeps its first " + ModHost.MaxListRows));
            Note66(list, look);
            Reveal(v, part, true);
        }

        /// <summary>A button a row, the picked one filled and gold; a row that starts with a fold mark has a drawn one, as in every list.</summary>
        private void Options66(View v, Part part, VisualElement list, ModItem item, ModUiLook look, string name, Action<int> pick)
        {
            while (list.childCount > item.Rows.Count) list.RemoveAt(list.childCount - 1);
            while (list.childCount < item.Rows.Count)
            {
                int row = list.childCount + 1;
                var b = Press(name);
                b.clicked += () => Pressed(() => pick(row));
                FoldMark.Attach(b, ListFoldBox);
                Hot(v, part, b);
                list.Add(b);
            }
            for (int i = 0; i < item.Rows.Count; i++)
            {
                var b = (Button)list[i];
                string text = item.Rows[i];
                bool folds = FoldMark.Split(text, out bool open, out string rest);
                if (folds) text = rest;
                if (b.text != text) b.text = text;
                ModUiTheme.StyleOption(b, look, item.Selected == i + 1, item.RowOff[i] ? ModUiState.Disabled : StateOf(part, b));
                FoldMark.Set(FoldMark.Of(b), folds, open, ListPad);
            }
        }

        /// <summary>A picked row that is new is brought into view, once it is laid out.</summary>
        private static void Reveal(View v, Part part, bool shown)
        {
            int row = shown ? part.Item.Selected : -1;
            if (part.Revealed == row) return;
            part.Revealed = row;
            if (row < 1) return;
            if (!v.Reveals.Contains(part)) v.Reveals.Add(part);
            v.RevealIn = 1;
        }

        private void Tabs66(View v, Part part, VisualElement host, ModItem item, ModUiLook look)
        {
            var w = v.Window;
            DropCut(host);
            while (host.childCount > item.Tabs.Count) host.RemoveAt(host.childCount - 1);
            while (host.childCount < item.Tabs.Count)
            {
                int at = host.childCount;
                var b = Press("mod-tab");
                b.style.marginRight = 4; b.style.marginTop = 1; b.style.marginBottom = 2;
                // one too long for the window is on more lines, not cut
                b.style.whiteSpace = WhiteSpace.Normal;
                b.style.maxWidth = Length.Percent(100f);
                b.style.flexShrink = 1;
                b.clicked += () => Pressed(() => { if (at < item.Tabs.Count) _host.ClickTab(w, w.Items.IndexOf(item), item.Tabs[at].Id); });
                Hot(v, part, b);
                host.Add(b);
            }
            for (int i = 0; i < item.Tabs.Count; i++)
            {
                var tab = item.Tabs[i];
                var b = (Button)host[i];
                if (b.text != tab.Label) b.text = tab.Label;
                bool active = item.ByFlags ? tab.Active : item.Selected == i + 1, off = tab.Disabled || item.Dim, over = !off && (part.Hot == b || part.Down == b);
                Color own = tab.Color != 0 ? look.Paint(tab.Color) : look[ModUiColor.Gold];
                Color edge = off ? look[ModUiColor.ChipMutedOutline] : active ? own : look[item.Chips ? ModUiColor.ChipOutline : ModUiColor.Outline];
                ModUiTheme.Border(b, 1f, edge, item.Chips && !look.IsClassic ? 10f : look.Corner);
                ModUiTheme.Padding(b, item.Chips ? 10f : 8f, item.Chips ? 1f : 3f);
                if (!item.Chips) b.style.borderBottomWidth = 2f;
                b.style.backgroundColor = look[off ? ModUiColor.TabDisabled : active ? ModUiColor.TabActive : over ? ModUiColor.ControlHover
                    : item.Chips ? ModUiColor.Chip : ModUiColor.Tab];
                b.style.color = off ? look[ModUiColor.DisabledText] : active ? look[ModUiColor.Gold] : tab.Color != 0 ? own : look[ModUiColor.Text];
                b.style.fontSize = ModUiTheme.NoteText;
                b.style.unityFontStyleAndWeight = active ? FontStyle.Bold : FontStyle.Normal;
            }
            if (item.Cut > 0) SayCut(host, "+" + item.Cut);
            Note66(host, look);
        }

        private void Section66(View v, Part part, ModItem item, ModUiLook look)
        {
            var head = part.A;
            var words = (Label)head[0];
            var hint = (Label)part.B;
            bool labelled = item.Text.Length > 0;
            head.style.display = labelled ? DisplayStyle.Flex : DisplayStyle.None;
            if (words.text != item.Text) words.text = item.Text;
            Color own = item.Dim ? look[ModUiColor.DisabledText] : item.Color != 0 ? look.Paint(item.Color) : look[ModUiColor.Title];
            var mark = FoldMark.Of(words);
            FoldMark.Set(mark, true, !item.Collapsed);
            FoldMark.Tint(mark, own);
            words.style.color = own;
            hint.text = item.Hint;
            hint.style.color = look[item.Dim ? ModUiColor.DisabledText : ModUiColor.Muted];
            hint.style.display = item.Hint.Length > 0 ? DisplayStyle.Flex : DisplayStyle.None;
            head.style.backgroundColor = look[!item.Dim && (part.Hot == head || part.Down == head) ? ModUiColor.ControlHover : ModUiColor.Section];
            head.style.borderLeftWidth = 3f;
            head.style.borderLeftColor = item.Dim ? look[ModUiColor.ChipMutedOutline] : item.Color != 0 ? own : look[ModUiColor.Accent];
            Round(head, look.Corner);
            var area = (VisualElement)part.Scroll ?? part.Holder;
            area.style.display = item.Collapsed ? DisplayStyle.None : DisplayStyle.Flex;
            area.style.marginLeft = labelled ? SectionInset : 0f;
            if (part.Scroll != null) part.Scroll.style.maxHeight = item.MaxHeight;
            Stand(v, part, false);
        }

        private void Cards66(View v, int index, Part part, ScrollView scroll, ModItem item, ModUiLook look)
        {
            RenderCards(v, index, scroll, item); // the elements and their words; then every colour and size of them
            if (item.MaxHeight == 0 && part.In != null) scroll.style.maxHeight = HalfScreen(v.Window);
            var content = scroll.contentContainer;
            for (int i = 0; i < item.Cards.Count; i++)
            {
                var data = item.Cards[i];
                var card = content[i];
                bool picked = item.Selected == i + 1, off = item.Dim || item.RowOff[i], quiet = data.Muted;
                card.style.backgroundColor = look[picked ? ModUiColor.CardSelected : data.Highlight ? ModUiColor.CardHighlight : ModUiColor.Card];
                ModUiTheme.Border(card, 1f, look[ModUiColor.CardOutline], look.Corner);
                card.style.borderLeftWidth = 3f;
                card.style.borderLeftColor = picked || data.Highlight ? look[ModUiColor.Gold] : data.BadgeColor != 0 ? look.Paint(data.BadgeColor) : look[ModUiColor.Outline];
                card.style.opacity = quiet && !off ? 0.7f : 1f;
                Color Words(ModUiColor c) => look[off ? ModUiColor.DisabledText : c];
                var badge = card[0][0][0];
                badge.style.backgroundColor = data.BadgeColor != 0 ? look.Paint(data.BadgeColor) : look[ModUiColor.Accent];
                badge.style.color = data.BadgeTextColor != 0 ? look.Paint(data.BadgeTextColor) : (Color)new Color32(10, 18, 22, 255);
                Round(badge, look.Corner);
                card[0][0][1].style.color = Words(picked ? ModUiColor.Gold : quiet ? ModUiColor.Muted : ModUiColor.Text);
                card[0][1].style.color = data.MarkColor != 0 && !off ? look.Paint(data.MarkColor) : Words(ModUiColor.Accent);
                card[2].style.color = Words(ModUiColor.Muted);
                badge.style.fontSize = card[0][0][1].style.fontSize = card[0][1].style.fontSize = card[2].style.fontSize = ModUiTheme.NoteText;
                var chips = card[1];
                for (int c = 0; c < data.Chips.Count; c++)
                {
                    var chip = data.Chips[c];
                    Color own = chip.Color != 0 ? look.Paint(chip.Color) : look[ModUiColor.Text];
                    chips[c].style.backgroundColor = look[chip.Muted ? ModUiColor.ChipMuted : ModUiColor.Chip];
                    ModUiTheme.Border(chips[c], 1f, chip.Color != 0 ? own : look[chip.Muted ? ModUiColor.ChipMutedOutline : ModUiColor.ChipOutline], look.Corner);
                    chips[c].style.color = off ? look[ModUiColor.DisabledText] : chip.Muted ? look[ModUiColor.Muted] : own;
                    chips[c].style.fontSize = ModUiTheme.NoteText;
                }
                Note66(chips, look);
            }
            Note66(content, look);
            Reveal(v, part, true);
        }

        private void Table66(View v, Part part, ScrollView scroll, ModItem item, ModUiLook look)
        {
            RenderTable(v, scroll, item);
            if (item.MaxHeight == 0 && part.In != null) scroll.style.maxHeight = HalfScreen(v.Window);
            var content = scroll.contentContainer;
            int cols = item.Columns.Count;
            bool grows = false;
            for (int c = 0; c < cols; c++) grows |= item.Columns[c].Grow > 0f;
            for (int r = 0; r <= item.Table.Count; r++)
            {
                var row = content[r];
                var data = r == 0 ? null : item.Table[r - 1];
                bool off = item.Dim || r > 0 && item.RowOff[r - 1], press = r > 0 && item.Handler != null && !off;
                if (r > 0 && item.Handler != null && row.userData == null)
                {
                    int at = r;
                    row.userData = part;
                    OnClick(row, () => _host.Click(v.Window, v.Window.Items.IndexOf(item), at));
                    Hot(v, part, row);
                }
                row.pickingMode = press ? PickingMode.Position : PickingMode.Ignore;
                row.style.backgroundColor = data == null ? look[ModUiColor.TableHead] : press && part.Hot == row ? look[ModUiColor.ControlHover]
                    : data.Highlight ? look[ModUiColor.CardHighlight] : (r & 1) == 0 ? look[ModUiColor.TableStripe] : Color.clear;
                row.style.opacity = data != null && data.Muted && !off ? 0.7f : 1f;
                for (int c = 0; c < cols; c++)
                {
                    var cellAt = row[c];
                    var label = cellAt[0];
                    var cell = data != null && c < data.Cells.Count ? data.Cells[c] : default;
                    label.style.color = off ? look[ModUiColor.DisabledText] : data == null ? look[ModUiColor.Title] : cell.Color != 0 ? look.Paint(cell.Color)
                        : data.Muted ? look[ModUiColor.Muted] : data.Color != 0 ? look.Paint(data.Color) : look[ModUiColor.Text];
                    cellAt[1].style.backgroundColor = look[ModUiColor.Track];
                    cellAt[1][0].style.backgroundColor = off ? look[ModUiColor.DisabledText] : cell.Color != 0 ? look.Paint(cell.Color) : look[ModUiColor.Accent];
                    if (!grows) continue;
                    // the mod says which columns share what is left; without a word the first one has it
                    float grow = item.Columns[c].Grow;
                    cellAt.style.flexGrow = grow;
                    cellAt.style.flexShrink = grow > 0f ? 1f : 0f;
                    cellAt.style.minWidth = grow > 0f ? Mathf.Min(FirstColumnMin, _colWidths[c]) : _colWidths[c];
                    label.style.whiteSpace = grow > 0f ? WhiteSpace.Normal : WhiteSpace.NoWrap;
                }
            }
            Note66(content, look);
        }

        // ---- a choice, a number --------------------------------------------------------------------------------------------------------

        private void Choice66(View v, Part part, ModItem item, ModUiLook look)
        {
            Label66(v, part, item, look);
            var box = (Button)part.A;
            string shown = item.Selected > 0 && item.Selected <= item.Rows.Count ? item.Rows[item.Selected - 1] : "";
            if (box.text != shown) box.text = shown;
            ModUiTheme.StyleControl(box, look, BoxState(part, box));
            box.style.flexGrow = 1; box.style.flexShrink = 1;
            box.style.whiteSpace = WhiteSpace.Normal;
            FoldMark.Set(FoldMark.Of(box), true, item.Open);
            ModUiTheme.StyleStep(part.B, look, StateOf(part, part.B));
            ModUiTheme.StyleStep(part.C, look, StateOf(part, part.C));
            var list = (ScrollView)part.E;
            list.style.display = item.Open ? DisplayStyle.Flex : DisplayStyle.None;
            Arrange(part);
            ModUiTheme.Border(list, 1f, look[ModUiColor.ControlOutline], look.Corner);
            list.style.backgroundColor = look[ModUiColor.Control];
            if (item.Open)
            {
                var options = list.contentContainer;
                DropCut(options);
                Options66(v, part, options, item, look, "mod-option", row => _host.Choose(v.Window, v.Window.Items.IndexOf(item), row));
                if (item.Cut > 0) SayCut(options, ModHost.CutNote(item.Cut, "option", "a choice keeps its first " + ModHost.MaxListRows));
                Note66(options, look);
            }
            Reveal(v, part, item.Open);
        }

        private void Number66(View v, Part part, ModItem item, ModUiLook look)
        {
            Label66(v, part, item, look);
            var value = (Label)part.A;
            if (value.text != item.Value) value.text = item.Value;
            ModUiTheme.StyleControl(value, look, BoxState(part, value));
            value.style.unityTextAlign = TextAnchor.MiddleCenter;
            bool presses = !item.Fixed;
            part.B.style.display = part.C.style.display = presses ? DisplayStyle.Flex : DisplayStyle.None;
            ModUiTheme.StyleStep(part.B, look, item.Number <= item.Min ? ModUiState.Disabled : StateOf(part, part.B));
            ModUiTheme.StyleStep(part.C, look, item.Number >= item.Max ? ModUiState.Disabled : StateOf(part, part.C));
            Arrange(part);
            float at = item.Slider && presses ? (float)((item.Number - item.Min) / (item.Max - item.Min)) : 0f;
            ModUiTheme.StyleTrack(part.D[0], part.E, look, at, BoxState(part, part.D));
        }

        /// <summary>A number or a choice where it has room: beside its label, else under it. Where even that is too narrow a number goes
        /// without its track and a choice without its two step buttons; what is left still sets every value. A number's words are never
        /// over its buttons: its box gives up its padding, and then the buttons stand over and under it (<see cref="Part.Squeeze"/>).</summary>
        private static void Arrange(Part part)
        {
            var item = part.Item;
            bool choice = item.Kind == ModItemKind.Choice;
            var row = (choice ? part.D : part.Root).style;
            row.flexDirection = part.Over ? FlexDirection.Column : FlexDirection.Row;
            row.alignItems = part.Over ? Align.Stretch : Align.Center;
            part.Label.style.width = part.Over || part.InLine ? new StyleLength(StyleKeyword.Auto) : new StyleLength(part.Column);
            part.Group.style.flexGrow = part.Over ? 0f : 1f;
            if (choice)
            {
                part.B.style.display = part.C.style.display = part.Squeeze > 0 ? DisplayStyle.None : DisplayStyle.Flex;
                part.A.style.marginLeft = part.A.style.marginRight = part.Squeeze > 0 ? 0f : StepGap;
                part.E.style.marginLeft = part.Over || part.InLine || item.Text.Length == 0 ? 0f : part.Column;
                return;
            }
            bool stack = part.Squeeze > 2;
            part.D.style.display = item.Slider && !item.Fixed && part.Squeeze == 0 ? DisplayStyle.Flex : DisplayStyle.None;
            // from its last to its first: the plus is the upper one
            part.Group.style.flexDirection = stack ? FlexDirection.ColumnReverse : FlexDirection.Row;
            part.Group.style.alignItems = stack ? Align.Stretch : Align.Center;
            part.B.style.width = part.C.style.width = stack ? new StyleLength(StyleKeyword.Auto) : new StyleLength(ModUiTheme.ControlHeight);
            var value = part.A.style;
            float edge = part.Squeeze < 2 ? ValueEdge : ValueEdgeLeast;
            value.paddingLeft = value.paddingRight = edge * 0.5f - 1f;
            value.width = stack ? new StyleLength(StyleKeyword.Auto) : new StyleLength(Mathf.Max(NumberWidth, part.Words + edge));
            value.minWidth = stack ? 0f : part.Squeeze > 0 ? part.Words + edge : Mathf.Max(NumberLeast, part.Words + edge);
            value.flexShrink = stack ? 0f : 1f;
            value.whiteSpace = stack ? WhiteSpace.Normal : WhiteSpace.NoWrap;
            value.marginLeft = stack || item.Fixed ? 0f : StepGap; // alone it starts where the other controls do
            value.marginRight = stack ? 0f : StepGap;
            value.marginTop = value.marginBottom = stack && !item.Fixed ? StepGap : 0f;
        }

        /// <summary>With the label columns: how each number and choice stands (<see cref="Arrange"/>), from the room it has
        /// (<see cref="RoomOf"/>). That is never the control's own doing, so the answer does not change it.</summary>
        private static void Fit66(View v)
        {
            for (int i = 0; i < v.Parts.Count; i++)
            {
                var part = v.Parts[i];
                var item = part.Item;
                bool choice = item.Kind == ModItemKind.Choice;
                if (!choice && item.Kind != ModItemKind.Number) continue;
                float words = choice ? 0f : TextWidth((Label)part.A, item.Value);
                if (words > 0f) words = Mathf.Ceil(words + Slack(part.A));
                bool over = part.Over;
                float room = RoomOf(v, part, out bool given);
                float beside = (item.Fixed && !choice ? 0f : 2f * ModUiTheme.ControlHeight) + 2f * StepGap; // the value, or a choice's box
                float least = choice ? ChoiceLeast : Mathf.Max(NumberLeast, words + ValueEdge);
                bool track = !choice && item.Slider && !item.Fixed;
                int squeeze = room <= 0f || beside + least + (track ? TrackLeast + 2f * TrackGap : 0f) <= room ? 0
                    : choice || beside + words + ValueEdge <= room ? 1 : beside + words + ValueEdgeLeast <= room ? 2 : 3;
                // neither the track nor a button goes from under the player's hand; the padding of a value that got longer does
                if (item.Editing) squeeze = part.Squeeze == 1 || part.Squeeze == 2 ? Mathf.Clamp(squeeze, 1, 2) : part.Squeeze;
                else
                {
                    float whole = choice && squeeze > 0 ? ChoiceLeast
                        : track && squeeze == 0 ? beside + Mathf.Max(NumberWidth, words + ValueEdge) + TrackShort + 2f * TrackGap : beside + least;
                    float label = item.Text.Length == 0 ? 0f : part.InLine ? TextWidth(part.Label, item.Text) + ModUiTheme.LabelGap : part.Column;
                    if (part.InLine && !given) label = Mathf.Min(label, room * ModUiTheme.LabelColumnShare); // (Labels66)
                    over = room > 0f && label > 0f && label + whole > room;
                }
                if (over == part.Over && squeeze == part.Squeeze && Mathf.Abs(words - part.Words) < 0.5f) continue;
                part.Over = over;
                part.Squeeze = squeeze;
                part.Words = words;
                Arrange(part);
            }
        }

        /// <summary>The number's button the player holds down: its part, which way, and the menus' own repeat.</summary>
        private Part _held;
        private ModWindow _heldWindow;
        private int _heldWay;
        private MenuRepeatState _heldRepeat;
        private readonly List<ModItem> _gone66 = new List<ModItem>();

        private void HoldStep(ModWindow w, Part part, VisualElement button, int way)
        {
            int pointer = -1;
            void End()
            {
                if (pointer < 0) return;
                int held = pointer;
                pointer = -1;
                if (button.HasPointerCapture(held)) button.ReleasePointer(held);
                if (_held == part) _held = null;
                _host.EndNumber(w, part.Item);
                KeepNameEntryKeys();
            }
            // before the button's own click, which has nothing to do here: a step comes with the press
            button.RegisterCallback<PointerDownEvent>(d =>
            {
                if (d.button != 0 || pointer >= 0 || part.Item.Dim) return;
                pointer = d.pointerId;
                button.CapturePointer(pointer);
                d.StopImmediatePropagation();
                _held = part;
                _heldWindow = w;
                _heldWay = way;
                _heldRepeat.Step(way, _lastNow, true);
                _host.StepNumber(w, w.Items.IndexOf(part.Item), way);
            }, TrickleDown.TrickleDown);
            button.RegisterCallback<PointerUpEvent>(u => { if (u.pointerId == pointer) { u.StopImmediatePropagation(); End(); } }, TrickleDown.TrickleDown);
            button.RegisterCallback<PointerCancelEvent>(_ => End());
            button.RegisterCallback<PointerCaptureOutEvent>(_ => End());
        }

        /// <summary>Each frame: a button held down steps on; not once the mod took the number out of the player's hand.</summary>
        private void StepHeld(double now)
        {
            if (_held == null) return;
            if (!_held.Item.Editing) { _held = null; return; }
            if (_heldRepeat.Step(_heldWay, now)) _host.StepNumber(_heldWindow, _heldWindow.Items.IndexOf(_held.Item), _heldWay);
        }

        private void Slide(ModWindow w, Part part, VisualElement track)
        {
            int pointer = -1;
            bool begun = false;
            void To(Vector2 at)
            {
                // the mod's own word under the player's hand ends the edit until the next press
                if (begun && !part.Item.Editing) return;
                begun = true;
                var bound = track.worldBound;
                if (bound.width > 1f) _host.SlideNumber(w, w.Items.IndexOf(part.Item), (at.x - bound.xMin) / bound.width);
            }
            void End()
            {
                if (pointer < 0) return;
                int held = pointer;
                pointer = -1;
                if (track.HasPointerCapture(held)) track.ReleasePointer(held);
                _host.EndNumber(w, part.Item);
                KeepNameEntryKeys();
            }
            track.RegisterCallback<PointerDownEvent>(d =>
            {
                if (d.button != 0 || pointer >= 0 || part.Item.Dim) return;
                d.StopPropagation();
                pointer = d.pointerId;
                begun = false;
                track.CapturePointer(pointer);
                To(d.position);
            });
            track.RegisterCallback<PointerMoveEvent>(m => { if (m.pointerId == pointer) To(m.position); });
            track.RegisterCallback<PointerUpEvent>(u => { if (u.pointerId == pointer) End(); });
            track.RegisterCallback<PointerCancelEvent>(_ => End());
            track.RegisterCallback<PointerCaptureOutEvent>(_ => End());
        }

        // ---- what the pointer is on: its help, and the keys -------------------------------------------------------------------------------

        private Label _tip;
        private string _tipText = "";
        private Vector2 _tipAt = NoPlace;
        private ModUiLook _tipLook;

        /// <summary>The pointer came onto an element of a window.</summary>
        private static void PointerOn(View v, VisualElement target)
        {
            v.OverElement = target;
            for (var e = target; e != null && e != v.Root; e = e.parent)
                foreach (var part in v.Parts)
                    if (part.Root == e) { v.Over = part; return; }
            v.Over = null;
        }

        /// <summary>Each frame: the <c>help</c> of the item under the pointer (or of what holds it), beside it and over everything of
        /// the mods'. A disabled item has its help too: it may say why.</summary>
        private void Help66()
        {
            var v = _hover;
            var over = v != null && v.Shown && v.Window.Modern && !v.Window.Collapsed ? v.Over : null;
            var item = over?.Item;
            while (item != null && item.Help.Length == 0) item = item.Parent >= 0 && item.Parent < v.Window.Count ? v.Window.Items[item.Parent] : null;
            if (item == null || !v.PartOf.TryGetValue(item, out var part) || LayerFor(v.Window) is not { } layer)
            {
                if (_tipText.Length == 0) return;
                _tipText = "";
                _tip.style.display = DisplayStyle.None;
                return;
            }
            if (_tip == null)
            {
                _tip = TextLabel(ModUiTheme.NoteText, Color.white);
                _tip.name = "mod-help";
                _tip.style.position = Position.Absolute;
                _tip.style.maxWidth = TipWidth;
                ModUiTheme.Padding(_tip, 8f, 4f);
            }
            if (_tip.parent != layer || layer[layer.childCount - 1] != _tip) layer.Add(_tip);
            if (!ReferenceEquals(_tipLook, v.Look))
            {
                _tipLook = v.Look;
                _tip.style.color = _tipLook[ModUiColor.Text];
                _tip.style.backgroundColor = _tipLook[ModUiColor.Section];
                ModUiTheme.Border(_tip, 1f, _tipLook[ModUiColor.Outline], _tipLook.Corner);
            }
            bool fresh = _tipText != item.Help;
            if (fresh)
            {
                _tipText = _tip.text = item.Help;
                _tip.style.display = DisplayStyle.Flex;
            }
            // its size is known the frame after: until then it is not seen, or it would jump
            bool measured = !fresh && _tip.layout.width > 0f;
            var seen = measured ? Visibility.Visible : Visibility.Hidden;
            if (_tip.style.visibility != seen) _tip.style.visibility = seen;
            var about = layer.WorldToLocal(part.Root.worldBound);
            var size = measured ? _tip.layout.size : Vector2.zero;
            float x = Mathf.Max(4f, Mathf.Min(about.xMin, layer.layout.width - size.x - 4f)), y = about.yMax + 4f;
            if (y + size.y > layer.layout.height - 4f) y = Mathf.Max(4f, about.yMin - size.y - 4f);
            if (Mathf.Abs(_tipAt.x - x) < 0.5f && Mathf.Abs(_tipAt.y - y) < 0.5f) return;
            _tipAt = new Vector2(x, y);
            _tip.style.left = x;
            _tip.style.top = y;
        }

        /// <summary>The control the keys go to now (its box has the gold frame), and the one a held direction is stepping.</summary>
        private Part _marked, _stepping;
        private ModWindow _steppingWindow;
        private int _steppingWay;
        private MenuRepeatState _stepRepeat;
        private Vector2 _pointerAt = NoPlace;
        private double _pointerUsed = double.NegativeInfinity;
        private Action<GameHost> _readKeys;
        /// <summary>EditMode tests: whether the mouse is in use.</summary>
        internal bool? PointerInUseForTest;
        /// <summary>EditMode tests: the clock the mouse's rest is counted on.</summary>
        internal double? NowForTest;

        /// <summary>
        /// Before the game's input goes out. The windows have no pad cursor, so the pointer says which control the keys are for, as
        /// it does for a text field (API 58): the player's Confirm presses the one it is on, Left and Right step it. Only while the
        /// mouse is in use, so one left lying on a window takes no key of a pad player's; a key on the control counts as use. The
        /// game and FFXU's screens never get such a press, nor one of a key the window names (<c>keys</c>), under the same rule.
        /// </summary>
        internal void ReadKeys(GameHost host)
        {
            bool free = host.Focused && !host.Captured && !host.PcCaptured && !_nameEntryOpen && !_pcOpen && FfxuKeys.ScreenInputFree();
            var (k, p) = free ? (FfxuKeys.ScreenKeyboard(), FfxuKeys.ScreenPad()) : (null, null);
            double now = Now66;
            WatchMouse(now); // whoever has the keys: a mouse that lay still while the player typed was not moved when that ends
            if (_stepping != null)
            {
                bool held = _steppingWay < 0 ? k?.leftArrowKey.isPressed == true || p?.dpad.left.isPressed == true
                    : k?.rightArrowKey.isPressed == true || p?.dpad.right.isPressed == true;
                int at = _steppingWindow.Items.IndexOf(_stepping.Item);
                if (held && at >= 0 && at < _steppingWindow.Count && !_stepping.Item.Dim && IsShown(_steppingWindow))
                {
                    _pointerUsed = now;
                    ModKeys.ClaimKeys();
                    if (_stepRepeat.Step(_steppingWay, now) && (_stepping.Item.Kind != ModItemKind.Number || _stepping.Item.Editing)) StepBy(_steppingWindow, at, _steppingWay);
                    return;
                }
                var done = _stepping;
                _stepping = null;
                if (done.Item.Kind == ModItemKind.Number) _host.EndNumber(_steppingWindow, done.Item);
            }
            var v = free && _hover != null && _hover.Shown && !_hover.Window.Collapsed ? _hover : null;
            if (v != null && v.Window.NamedKeys.Count > 0 && k != null && k.anyKey.wasPressedThisFrame && PointerInUse(now) && NamedKey(v.Window, k))
            {
                _pointerUsed = now;
                return;
            }
            var part = v?.Over;
            if (part != null && (part.Item.Dim || !(part.Item.Kind is ModItemKind.Checkbox or ModItemKind.Choice or ModItemKind.Number) || part.Item.Kind == ModItemKind.Number && part.Item.Fixed)) part = null;
            if (part != null && !PointerInUse(now)) part = null;
            if (_marked != part)
            {
                if (_marked != null) Redraw66(_marked);
                _marked = part;
                if (part != null) Redraw66(part);
            }
            if (part == null) return;
            var w = v.Window;
            int index = w.Items.IndexOf(part.Item);
            if (index < 0 || index >= w.Count) return;
            if (part.Item.Kind != ModItemKind.Number && GameInput.ConfirmPressedThisFrame())
            {
                GameInput.WithholdConfirmPress();
                ModKeys.ClaimKeys();
                _pointerUsed = now;
                if (part.Item.Kind == ModItemKind.Checkbox) _host.Toggle(w, index);
                else if (OptionAt(part, v.OverElement) is var row && row > 0) _host.Choose(w, index, row);
                else _host.OpenChoice(w, index, !part.Item.Open);
                return;
            }
            if (part.Item.Kind == ModItemKind.Checkbox) return;
            bool left = k?.leftArrowKey.wasPressedThisFrame == true || p?.dpad.left.wasPressedThisFrame == true;
            bool right = k?.rightArrowKey.wasPressedThisFrame == true || p?.dpad.right.wasPressedThisFrame == true;
            if (left == right) return;
            Withhold(left ? Key.LeftArrow : Key.RightArrow);
            GameInput.WithholdPadButtonUntilReleased((ushort)(left ? 0x4 : 0x8));
            ModKeys.ClaimKeys();
            _pointerUsed = now;
            _stepping = part;
            _steppingWindow = w;
            _steppingWay = left ? -1 : 1;
            _stepRepeat.Step(_steppingWay, now, true);
            StepBy(w, index, _steppingWay);
        }

        private void StepBy(ModWindow w, int index, int way)
        {
            if (w.Items[index].Kind == ModItemKind.Number) _host.StepNumber(w, index, way);
            else _host.StepChoice(w, index, way);
        }

        private void Redraw66(Part part)
        {
            part.Item.Dirty = true;
            foreach (var v in _views.Values) if (v.PartOf.TryGetValue(part.Item, out var own) && own == part) v.Window.Dirty = true;
        }

        private static void Withhold(Key key) { if (ScanCode.Of(key) is int scan) GameInput.WithholdUntilReleased(scan); }

        /// <summary>The keys a window names are its own while the pointer is over it and in use: they go to it here, and nowhere else.</summary>
        private bool NamedKey(ModWindow w, Keyboard k)
        {
            _namedNow.Clear();
            foreach (var pair in w.NamedKeys)
                if (k[pair.Key].wasPressedThisFrame && !FfxuKeys.IsKeyBlocked(k, pair.Key)) _namedNow.Add(pair.Key);
            if (_namedNow.Count == 0) return false;
            foreach (var key in _namedNow) Withhold(key);
            ModKeys.ClaimKeys();
            for (int i = 0; i < _namedNow.Count && _views.ContainsKey(w) && !ModKeys.QuestionHasKeys; i++) _host.WindowKey(w, _namedNow[i].ToString());
            return true;
        }

        private readonly List<Key> _namedNow = new List<Key>(4);

        private double Now66 => NowForTest ?? Time.realtimeSinceStartupAsDouble;

        /// <summary>Each frame: a mouse that is elsewhere than in the last one is in use, and one with a button down or its wheel turned,
        /// as the cursor counts it (<see cref="CursorPolicy"/>). Where it is first seen is no move.</summary>
        private void WatchMouse(double now)
        {
            if (Mouse.current is not { } mouse) return;
            var at = mouse.position.ReadValue();
            bool moved = at != _pointerAt && !float.IsNaN(_pointerAt.x);
            if (moved || mouse.leftButton.isPressed || mouse.rightButton.isPressed || mouse.middleButton.isPressed || mouse.scroll.ReadValue().sqrMagnitude > 0f)
                _pointerUsed = now;
            _pointerAt = at;
        }

        private bool PointerInUse(double now) => PointerInUseForTest ?? (Mouse.current != null && now - _pointerUsed < CursorPolicy.HideAfter);

        /// <summary>The option of an open choice an element is of (from 1), or 0.</summary>
        private static int OptionAt(Part part, VisualElement at)
        {
            var options = ((ScrollView)part.E).contentContainer;
            for (var e = at; e != null && e != part.Root; e = e.parent)
                if (e.parent == options && e.name == "mod-option") return options.IndexOf(e) + 1;
            return 0;
        }

        /// <summary>A window was closed: what the player held or pointed at in it is let go.</summary>
        private void Forget66(ModWindow w, View v)
        {
            if (_heldWindow == w) { _held = null; _heldWindow = null; }
            if (_steppingWindow == w) { _stepping = null; _steppingWindow = null; }
            if (_marked != null && v.PartOf.TryGetValue(_marked.Item, out var part) && part == _marked) _marked = null;
        }

        /// <summary>The input of the windows goes: a held button, a held key and the help with it.</summary>
        private void Dispose66()
        {
            _held = _marked = _stepping = null;
            _tip?.RemoveFromHierarchy();
            if (ModKeys.WindowKeys == _readKeys) ModKeys.WindowKeys = null;
        }
    }
}
