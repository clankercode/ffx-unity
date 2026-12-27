// FFXU (lane ui-api66-wire): mod API 66: a window's spec as the host takes it: checked whole (ModUiSchema.cs), then put into the
// window's items, which go with their ids; ffxu.ui.set, the stamp, and what the player does with an item. The mods below 66 are
// read in ModHost.Api2.cs.
using System;
using System.Collections.Generic;
using System.Globalization;
using MoonSharp.Interpreter;

namespace FFXU.Modding
{
    public sealed partial class ModHost
    {
        public sealed partial class Mod
        {
            /// <summary>API 66: <see cref="ModUiSpecCheck.ImageRefused"/> for this mod, and the pictures it found good (file, full path).</summary>
            internal Func<string, string> RefusedPicture;
            internal readonly Dictionary<string, string> Pictures = new Dictionary<string, string>(StringComparer.Ordinal);
            /// <summary>API 66: Lua's own <c>string.format</c>, for a number's <c>format</c>, whatever the mod does to its table.</summary>
            internal DynValue Format;
            /// <summary>API 66: runs a <c>build()</c> and answers whether it went well, and its spec or its error. An error that left
            /// a call of the host's own would leave that call's values on the interpreter's stack, and with
            /// <c>pcall(ffxu.ui.window, ...)</c> the mod's next statement was lost without a word.</summary>
            internal DynValue Try;
            /// <summary>API 66: a <c>build()</c> of <c>ffxu.ui.window(id, stamp, build)</c> runs.</summary>
            internal bool Building;
        }

        private readonly struct Setting66
        {
            internal readonly ModItem Item;
            internal readonly ModUiGiven Given;
            internal readonly int Cut;
            internal Setting66(ModItem item, in ModUiGiven given, int cut) { Item = item; Given = given; Cut = cut; }
        }

        // scratch, for one call at a time
        private readonly List<ModItem> _items66 = new List<ModItem>(ModUiSchema.MaxAllItems);
        private readonly Dictionary<string, ModItem> _named66 = new Dictionary<string, ModItem>(StringComparer.Ordinal);
        private readonly int[] _unnamed66 = new int[Enum.GetValues(typeof(ModItemKind)).Length];
        private readonly List<Setting66> _set66 = new List<Setting66>();

        private static DynValue Refuse(string why) => DynValue.NewTuple(DynValue.Nil, DynValue.NewString(why));

        // ---- ffxu.ui.window ----------------------------------------------------------------------------------------------------

        /// <summary><c>ffxu.ui.window(id, spec)</c>, or <c>(id, stamp, build)</c>: then <c>build()</c> runs for the spec only when
        /// the stamp is not the one the window was built for. A bad spec is an error, and changes nothing.</summary>
        private DynValue Window66(Mod m, CallbackArguments a)
        {
            UiCall(m, "window");
            string id = a.AsType(0, "window", DataType.String).String;
            var w = Find(m, id);
            bool stamped = a[1].Type == DataType.String || a[1].Type == DataType.Number;
            string text = a[1].Type == DataType.String ? a[1].String : null;
            double number = a[1].Type == DataType.Number ? a[1].Number : 0;
            Table spec;
            if (stamped)
            {
                if (w != null && w.Stamped && w.StampNumber.Equals(number) && string.Equals(w.StampText, text, StringComparison.Ordinal)) return DynValue.True;
                spec = Build(m, id, a[2]);
                w = Find(m, id); // build() may have closed it
            }
            else spec = a.AsType(1, "window", DataType.Table).Table;
            if (w == null && m.Windows.Count >= MaxWindows) throw new ScriptRuntimeException($"ffxu.ui.window: a mod has {MaxWindows} windows at most");
            var check = CheckFor(m);
            if (!check.Check(id, spec, m.Unknown)) throw new ScriptRuntimeException(check.Error);
            bool added = w == null;
            if (added) w = new ModWindow { ModId = m.Id, Id = id, Order = ++_windowOrder, Modern = true };
            try { Take66(m, w, spec, check, added); }
            finally { check.Clear(); }
            w.Stamped = stamped;
            w.StampText = text;
            w.StampNumber = number;
            if (added) { m.Windows.Add(w); _windows.Add(w); WindowsVersion++; }
            return DynValue.True;
        }

        private static Table Build(Mod m, string id, DynValue build)
        {
            if (build.Type != DataType.Function && build.Type != DataType.ClrFunction)
                throw new ScriptRuntimeException($"window '{id}': with a stamp, the third value must be a function that returns the spec");
            if (m.Building) throw new ScriptRuntimeException($"window '{id}': a build() must return its spec, and not draw a stamped window itself");
            m.Building = true;
            try
            {
                var answer = m.Script.Call(m.Try, build);
                var spec = answer.Type == DataType.Tuple && answer.Tuple.Length > 1 ? answer.Tuple[1].ToScalar() : DynValue.Nil;
                if (!answer.ToScalar().CastToBool()) throw new ScriptRuntimeException($"window '{id}': build(): {spec.ToPrintString()}");
                return spec.Type == DataType.Table ? spec.Table
                    : throw new ScriptRuntimeException($"window '{id}': build() must return the window's spec, a table");
            }
            finally { m.Building = false; }
        }

        /// <summary>A spec that was found good goes into its window. An item with an id is the one it was, wherever it stands now;
        /// one without is the next of its kind.</summary>
        private void Take66(Mod m, ModWindow w, Table spec, ModUiSpecCheck check, bool added)
        {
            ReadFrame(m, w, spec, added);
            var layer = spec.Get("layer");
            var over = layer.IsNil() ? ModWindowLayer.Host : layer.String == "over" ? ModWindowLayer.Over : ModWindowLayer.Under;
            if (w.Layer != over) { w.Layer = over; w.LayoutDirty = true; }
            w.NamedKeys.Clear();
            var keys = spec.Get("keys");
            if (!keys.IsNil())
                for (var pair = keys.Table.NextKey(DynValue.Nil); pair is { } p && !p.Key.IsNil(); pair = keys.Table.NextKey(p.Key))
                    w.NamedKeys[FFXU.Runtime.ModKeys.Parse(p.Key.String)] = p.Value;

            _items66.Clear();
            _named66.Clear();
            Array.Clear(_unnamed66, 0, _unnamed66.Length);
            for (int i = 0; i < w.Count; i++) if (w.Items[i].Id.Length > 0) _named66[w.Items[i].Id] = w.Items[i];
            UnseeInputs(w);
            bool moved = check.Items.Count != w.Count, interactive = w.WantsKeys;
            for (int i = 0; i < check.Items.Count; i++)
            {
                var from = check.Items[i];
                var kind = (ModItemKind)from.Kind;
                var item = from.Id.Length > 0 ? _named66.TryGetValue(from.Id, out var had) && had.Kind == kind ? had : null : NextUnnamed(w, kind);
                if (item == null)
                {
                    item = new ModItem();
                    item.Reset(kind);
                    item.Id = from.Id;
                }
                if (item.Parent != from.Parent) { item.Parent = from.Parent; moved = true; }
                moved |= i >= w.Count || !ReferenceEquals(w.Items[i], item);
                _items66.Add(item);
                if (Read66(m, w, item, new ModUiGiven(from.Spec, whole: true), from.Cut)) { item.Dirty = true; w.Dirty = true; }
                interactive |= ModUiSchema.Of(from.Kind).Pressed && (kind != ModItemKind.Section || item.Text.Length > 0);
            }
            if (moved)
            {
                w.Items.Clear();
                w.Items.AddRange(_items66);
                w.Count = _items66.Count;
                w.LayoutDirty = true;
            }
            _items66.Clear();
            _named66.Clear();
            DropInputs(w);
            if (w.Interactive != interactive) { w.Interactive = interactive; w.LayoutDirty = true; }
            Dim66(m, w);
        }

        private ModItem NextUnnamed(ModWindow w, ModItemKind kind)
        {
            ref int at = ref _unnamed66[(int)kind];
            while (at < w.Count)
            {
                var item = w.Items[at++];
                if (item.Kind == kind && item.Id.Length == 0) return item;
            }
            return null;
        }

        /// <summary><c>disabled</c> on what holds items covers them. What holds an item stands before it.</summary>
        private static void Dim66(Mod m, ModWindow w)
        {
            for (int i = 0; i < w.Count; i++)
            {
                var item = w.Items[i];
                bool dim = item.Disabled || item.Parent >= 0 && w.Items[item.Parent].Dim;
                if (dim == item.Dim) continue;
                item.Dim = dim;
                item.Dirty = true;
                w.Dirty = true;
                if (dim) item.Open = false;
                if (dim && item.Editing)
                {
                    // the mod hears of no edit any more, so it did not happen
                    item.Editing = false;
                    Number66(item, item.EditFrom);
                    item.Value = NumberWords(m, item);
                }
                if (item.Input != null) item.Input.Off = dim;
            }
        }

        // ---- one item: from a whole spec, or from ffxu.ui.set ---------------------------------------------------------------------

        private static bool Put<T>(ref T field, T value)
        {
            if (EqualityComparer<T>.Default.Equals(field, value)) return false;
            field = value;
            return true;
        }

        private static string Words66(DynValue v, int most) => Clip(v.Type == DataType.String ? v.String : v.ToPrintString(), most);

        private static bool PutText(in ModUiGiven g, string name, int place, ref string field, int most = ItemTextLength)
        {
            var v = g.Get(name, place);
            return v.IsNil() ? g.Whole && Put(ref field, "") : Put(ref field, Words66(v, most));
        }

        private static bool PutFlag(in ModUiGiven g, string name, ref bool field, bool none = false)
        {
            var v = g.Get(name);
            return v.IsNil() ? g.Whole && Put(ref field, none) : Put(ref field, v.Boolean);
        }

        /// <summary>A number the way its field takes it (<see cref="ModUiField.Clamp"/>).</summary>
        private static double Of66(ModItem item, string name, DynValue v) => ModUiSchema.Of((ModUiKind)item.Kind).Fields.Any(name).Clamp(v.Number);

        private static bool PutWhole(ModItem item, in ModUiGiven g, string name, ref int field)
        {
            var v = g.Get(name);
            return v.IsNil() ? g.Whole && Put(ref field, 0) : Put(ref field, (int)Of66(item, name, v));
        }

        private static bool PutNumber(ModItem item, in ModUiGiven g, string name, ref double field, double none, int place = 0)
        {
            var v = g.Get(name, place);
            return v.IsNil() ? g.Whole && Put(ref field, none) : Put(ref field, Of66(item, name, v));
        }

        private static bool PutHandler(in ModUiGiven g, string name, ref DynValue field)
        {
            var v = g.Get(name);
            if (!v.IsNil()) field = v;
            else if (g.Whole) field = null;
            return false; // nothing drawn
        }

        private static bool PutOneOf(in ModUiGiven g, string name, string[] names, ref int field)
        {
            var v = g.Get(name);
            return v.IsNil() ? g.Whole && Put(ref field, 0) : Put(ref field, Array.IndexOf(names, v.String));
        }

        /// <summary>A colour as an item at 66 keeps it: a name stays one, so F7 changes it (<see cref="ModUiLook.Paint"/>).</summary>
        private static uint Paint66(DynValue v) => !v.IsNil() && ModUiTheme.TryPaint(v.String, out uint kept) ? kept : 0;

        private static bool PutColor(in ModUiGiven g, string name, ref uint field)
        {
            var v = g.Get(name);
            return v.IsNil() ? g.Whole && Put(ref field, 0u) : Put(ref field, Paint66(v));
        }

        /// <summary>Puts what was given into its item; it was checked, so nothing here refuses it. True when what is drawn changed.</summary>
        private bool Read66(Mod m, ModWindow w, ModItem item, in ModUiGiven g, int cut)
        {
            m.Budget.Charge(8);
            bool changed = PutFlag(g, "disabled", ref item.Disabled) | PutText(g, "help", 0, ref item.Help);
            switch (item.Kind)
            {
                case ModItemKind.Text:
                {
                    changed |= PutText(g, "text", 2, ref item.Text, ModUiSchema.LongText) | PutWhole(item, g, "size", ref item.Size)
                        | PutColor(g, "color", ref item.Color) | PutFlag(g, "bold", ref item.Bold) | PutOneOf(g, "align", AlignNames, ref item.Align) | PutRole(g, item);
                    var wrap = g.Get("wrap");
                    changed |= wrap.IsNil() ? g.Whole && Put(ref item.NoWrap, false) : Put(ref item.NoWrap, !wrap.Boolean);
                    return changed;
                }
                case ModItemKind.Row:
                    return changed | PutText(g, "label", 2, ref item.Text) | PutText(g, "value", 3, ref item.Value) | PutWhole(item, g, "size", ref item.Size)
                        | PutColor(g, "color", ref item.Color) | PutFlag(g, "bold", ref item.Bold) | PutFlag(g, "highlight", ref item.Highlight);
                case ModItemKind.Bar:
                    return changed | PutNumber(item, g, "fill", ref item.Number, 0, 2) | PutText(g, "label", 0, ref item.Text) | PutText(g, "value", 0, ref item.Value)
                        | PutColor(g, "color", ref item.Color) | PutWhole(item, g, "height", ref item.Size);
                case ModItemKind.Image:
                    if (PutText(g, "file", 2, ref item.Text)) { item.ImagePath = m.Pictures.TryGetValue(item.Text, out string path) ? path : ""; changed = true; }
                    return changed | PutWhole(item, g, "height", ref item.Size) | PutWhole(item, g, "width", ref item.Width);
                case ModItemKind.Button:
                    return changed | PutText(g, "label", 2, ref item.Text) | PutRole(g, item) | PutColor(g, "color", ref item.Color) | PutHandler(g, "on_click", ref item.Handler);
                case ModItemKind.Space:
                    return changed | PutNumber(item, g, "height", ref item.Number, 8, 2);
                case ModItemKind.List:
                    PutHandler(g, "on_select", ref item.Handler);
                    return changed | Rows66(m, item, g.Get("rows", 2), cut) | Pick66(item, g, "selected");
                case ModItemKind.Cards:
                    PutHandler(g, "on_select", ref item.Handler);
                    return changed | Cards66(m, item, g.Get("rows", 2), cut) | Pick66(item, g, "selected") | PutWhole(item, g, "max_height", ref item.MaxHeight);
                case ModItemKind.Tabs:
                {
                    PutHandler(g, "on_click", ref item.Handler);
                    var style = g.Get("style");
                    if (g.Whole || !style.IsNil()) changed |= Put(ref item.Chips, !style.IsNil());
                    changed |= Tabs66(m, item, g.Get("tabs", 2), cut);
                    if (!g.Get("selected").IsNil()) changed |= Put(ref item.ByFlags, false);
                    return changed | Pick66(item, g, "selected");
                }
                case ModItemKind.Choice:
                    PutHandler(g, "on_change", ref item.Handler);
                    return changed | PutText(g, "label", 2, ref item.Text) | Rows66(m, item, g.Get("options"), cut) | Pick66(item, g, "value");
                case ModItemKind.Table:
                {
                    PutHandler(g, "on_select", ref item.Handler);
                    var columns = g.Get("columns", 2);
                    if (!columns.IsNil()) changed |= Columns66(m, item, columns.Table);
                    var rows = g.Get("rows", 3);
                    if (!rows.IsNil()) changed |= Table66(m, item, rows.Table, cut);
                    var size = g.Get("size");
                    if (g.Whole || !size.IsNil()) changed |= Put(ref item.Size, ModUiTheme.TextSize(size.IsNil() ? 0 : (int)Of66(item, "size", size), ModUiTheme.MinText));
                    return changed | PutWhole(item, g, "max_height", ref item.MaxHeight);
                }
                case ModItemKind.Flow:
                {
                    var graph = g.Get("graph", 2);
                    if (graph.IsNil()) return changed;
                    var holder = new Table(m.Script);
                    holder.Set(2, graph);
                    return changed | ReadFlowItem(m, item, holder, new Where(w.Id, item.Id), set: !g.Whole);
                }
                case ModItemKind.Section:
                {
                    PutHandler(g, "on_toggle", ref item.Handler);
                    bool scrolled = item.MaxHeight > 0;
                    changed |= PutText(g, "label", 2, ref item.Text) | PutText(g, "hint", 0, ref item.Hint) | PutColor(g, "color", ref item.Color)
                        | PutWhole(item, g, "max_height", ref item.MaxHeight) | PutFlag(g, "stick_to_end", ref item.StickToEnd) | PutWhole(item, g, "width", ref item.Width);
                    double grow = item.Grow;
                    if (PutNumber(item, g, "grow", ref grow, 0)) { item.Grow = (float)grow; changed = true; }
                    if (scrolled != item.MaxHeight > 0) w.LayoutDirty = true; // what it holds moves into the scroll area, or out
                    item.FlagState ??= new ModUiAskState<bool>(false);
                    var fold = g.Get("collapsed");
                    // without a label there is no head: nobody folds it but its mod, so each spec says what is
                    if (item.Text.Length == 0 && g.Whole) item.FlagState.Set(!fold.IsNil() && fold.Boolean);
                    else if (!fold.IsNil()) _ = g.Whole ? item.FlagState.Ask(fold.Boolean) : item.FlagState.Set(fold.Boolean);
                    return changed | Put(ref item.Collapsed, item.FlagState.Value);
                }
                case ModItemKind.Checkbox:
                {
                    PutHandler(g, "on_change", ref item.Handler);
                    item.FlagState ??= new ModUiAskState<bool>(false);
                    var v = g.Get("value");
                    if (!v.IsNil()) _ = g.Whole ? item.FlagState.Ask(v.Boolean) : item.FlagState.Set(v.Boolean);
                    return changed | PutText(g, "label", 2, ref item.Text) | Put(ref item.Checked, item.FlagState.Value);
                }
                case ModItemKind.Number:
                {
                    PutHandler(g, "on_change", ref item.Handler);
                    changed |= PutText(g, "label", 2, ref item.Text) | PutNumber(item, g, "min", ref item.Min, double.NegativeInfinity)
                        | PutNumber(item, g, "max", ref item.Max, double.PositiveInfinity) | PutNumber(item, g, "step", ref item.Step, 1)
                        | PutFlag(g, "slider", ref item.Slider) | PutText(g, "format", 0, ref item.Format, ModUiSchema.FormatLength);
                    item.NumberState ??= new ModUiAskState<double>(0);
                    var v = g.Get("value");
                    // the mod's word, new or by ui.set, ends what the player was doing to it
                    if (!v.IsNil() && (g.Whole ? item.NumberState.Ask(v.Number) : item.NumberState.Set(v.Number) || item.Editing)) item.Editing = false;
                    changed |= Number66(item, item.NumberState.Value);
                    return changed | Put(ref item.Value, NumberWords(m, item));
                }
                case ModItemKind.TextInput:
                    return changed | PutText(g, "label", 2, ref item.Text) | PutWhole(item, g, "width", ref item.Width) | Field66(m, w, item, g);
                case ModItemKind.Line:
                    return changed | PutOneOf(g, "align", AlignNames, ref item.Align);
                default: // columns: what they hold is all there is
                    return changed;
            }
        }

        private static bool PutRole(in ModUiGiven g, ModItem item)
        {
            var v = g.Get("role");
            if (v.IsNil()) return g.Whole && Put(ref item.Role, ModUiRole.None);
            ModUiTheme.TryRole(v.String, out var role);
            return Put(ref item.Role, role);
        }

        // ---- rows, and the one that is picked ------------------------------------------------------------------------------------

        /// <summary>Sets row <paramref name="i"/>'s id and whether it is no press (a new row is added); true when either
        /// changed. The rows past a count go in <c>Shorten</c>.</summary>
        private static bool RowOf(ModItem item, int i, string id, bool off)
        {
            if (i < item.RowIds.Count)
            {
                bool same = item.RowIds[i] == id && item.RowOff[i] == off;
                item.RowIds[i] = id;
                item.RowOff[i] = off;
                return !same;
            }
            item.RowIds.Add(id);
            item.RowOff.Add(off);
            return true;
        }

        private static bool Shorten(ModItem item, int count)
        {
            if (item.RowIds.Count <= count) return false;
            item.RowIds.RemoveRange(count, item.RowIds.Count - count);
            item.RowOff.RemoveRange(count, item.RowOff.Count - count);
            return true;
        }

        private static string IdOf(Table t) { var id = t.Get("id"); return id.IsNil() ? null : id.String; }
        private static bool Off(Table t) => t.Get("disabled").CastToBool();

        /// <summary>A list's rows, or a choice's options: texts, or tables with an id and a label.</summary>
        private static bool Rows66(Mod m, ModItem item, DynValue rows, int cut)
        {
            if (rows.IsNil()) return false;
            int n = rows.Table.Length - cut;
            m.Budget.Charge(n * 4L);
            bool changed = Put(ref item.Cut, cut), options = item.Kind == ModItemKind.Choice;
            for (int i = 0; i < n; i++)
            {
                var v = rows.Table.Get(i + 1);
                string id = null, label;
                bool off = false;
                if (v.Type == DataType.Table)
                {
                    id = IdOf(v.Table);
                    off = Off(v.Table);
                    var words = v.Table.Get("label");
                    label = words.IsNil() ? id ?? "" : Words66(words, ItemTextLength);
                }
                else
                {
                    label = Words66(v, ItemTextLength);
                    if (options) id = v.Type == DataType.String ? v.String : v.ToPrintString();
                }
                changed |= RowOf(item, i, id, off);
                if (i >= item.Rows.Count) { item.Rows.Add(label); changed = true; }
                else if (item.Rows[i] != label) { item.Rows[i] = label; changed = true; }
            }
            if (item.Rows.Count > n) { item.Rows.RemoveRange(n, item.Rows.Count - n); changed = true; }
            return changed | Shorten(item, n);
        }

        private static bool Tabs66(Mod m, ModItem item, DynValue tabs, int cut)
        {
            if (tabs.IsNil()) return false;
            int n = tabs.Table.Length - cut;
            m.Budget.Charge(n * 8L);
            bool changed = Put(ref item.Cut, cut), flagged = false;
            for (int i = 0; i < n; i++)
            {
                var t = tabs.Table.Get(i + 1).Table;
                var label = t.Get("label");
                var tab = new ModTabEntry
                {
                    Id = IdOf(t) ?? (i + 1).ToString(CultureInfo.InvariantCulture), Label = label.IsNil() ? "" : Words66(label, 40),
                    Active = t.Get("active").CastToBool(), Disabled = Off(t), Color = Paint66(t.Get("color")),
                };
                flagged |= tab.Active;
                changed |= RowOf(item, i, tab.Id, tab.Disabled);
                if (i >= item.Tabs.Count) { item.Tabs.Add(tab); changed = true; }
                else if (!item.Tabs[i].SameAs(tab)) { item.Tabs[i] = tab; changed = true; }
            }
            if (item.Tabs.Count > n) { item.Tabs.RemoveRange(n, item.Tabs.Count - n); changed = true; }
            return changed | Shorten(item, n) | Put(ref item.ByFlags, flagged);
        }

        private static bool Cards66(Mod m, ModItem item, DynValue rows, int cut)
        {
            if (rows.IsNil()) return false;
            int n = rows.Table.Length - cut;
            m.Budget.Charge(n * 8L);
            bool changed = Put(ref item.Cut, cut);
            for (int i = 0; i < n; i++)
            {
                var t = rows.Table.Get(i + 1).Table;
                changed |= RowOf(item, i, IdOf(t), Off(t));
                if (i >= item.Cards.Count) { item.Cards.Add(new ModCardRow()); changed = true; }
                var card = item.Cards[i];
                var g = new ModUiGiven(t, whole: true);
                changed |= PutText(g, t.Get("title").IsNil() ? "label" : "title", 0, ref card.Title) | PutText(g, "badge", 0, ref card.Badge, 8)
                    | PutText(g, "mark", 0, ref card.Mark, 24) | PutText(g, "sub", 0, ref card.Sub) | PutColor(g, "badge_color", ref card.BadgeColor)
                    | PutColor(g, "badge_text_color", ref card.BadgeTextColor) | PutColor(g, "mark_color", ref card.MarkColor)
                    | PutFlag(g, "muted", ref card.Muted) | PutFlag(g, "highlight", ref card.Highlight);
                var chips = t.Get("chips");
                int given = chips.IsNil() ? 0 : chips.Table.Length, c = 0;
                for (; c < given && c < MaxCardChips; c++)
                {
                    var v = chips.Table.Get(c + 1);
                    var chip = v.Type != DataType.Table ? new ModCardChip { Text = Words66(v, 48) } : new ModCardChip
                    {
                        Text = v.Table.Get("text") is var words && words.IsNil() ? "" : Words66(words, 48),
                        Color = Paint66(v.Table.Get("color")), Muted = v.Table.Get("muted").CastToBool(),
                    };
                    if (c >= card.Chips.Count) { card.Chips.Add(chip); changed = true; }
                    else if (!card.Chips[c].SameAs(chip)) { card.Chips[c] = chip; changed = true; }
                }
                if (card.Chips.Count > c) { card.Chips.RemoveRange(c, card.Chips.Count - c); changed = true; }
                changed |= Put(ref card.CutChips, given - c);
            }
            if (item.Cards.Count > n) { item.Cards.RemoveRange(n, item.Cards.Count - n); changed = true; }
            return changed | Shorten(item, n);
        }

        private static bool Columns66(Mod m, ModItem item, Table columns)
        {
            int n = Math.Min(columns.Length, MaxTableColumns);
            m.Budget.Charge(n * 8L);
            bool changed = Put(ref item.CutColumns, columns.Length - n);
            for (int i = 0; i < n; i++)
            {
                var v = columns.Get(i + 1);
                var column = new ModTableColumn { Label = Clip(OneLine(Words66(v.Type == DataType.Table ? v.Table.Get("label") : v, ItemTextLength)), ItemTextLength) };
                if (v.Type == DataType.Table)
                {
                    var g = new ModUiGiven(v.Table, whole: true);
                    var fields = ModUiSchema.Column.Fields;
                    PutOneOf(g, "align", AlignNames, ref column.Align);
                    var width = g.Get("width");
                    var grow = g.Get("grow");
                    if (!width.IsNil()) column.Width = (int)fields.Any("width").Clamp(width.Number);
                    if (!grow.IsNil()) column.Grow = (float)fields.Any("grow").Clamp(grow.Number);
                }
                if (i >= item.Columns.Count) { item.Columns.Add(column); changed = true; }
                else if (!item.Columns[i].SameAs(column)) { item.Columns[i] = column; changed = true; }
            }
            if (item.Columns.Count > n) { item.Columns.RemoveRange(n, item.Columns.Count - n); changed = true; }
            return changed;
        }

        private static bool Table66(Mod m, ModItem item, Table rows, int cut)
        {
            int n = rows.Length - cut;
            m.Budget.Charge(n * 16L);
            bool changed = Put(ref item.Cut, cut);
            for (int i = 0; i < n; i++)
            {
                var t = rows.Get(i + 1).Table;
                changed |= RowOf(item, i, IdOf(t), Off(t));
                if (i >= item.Table.Count) { item.Table.Add(new ModTableRow()); changed = true; }
                var row = item.Table[i];
                var g = new ModUiGiven(t, whole: true);
                changed |= PutColor(g, "color", ref row.Color) | PutFlag(g, "muted", ref row.Muted) | PutFlag(g, "highlight", ref row.Highlight);
                int cells = Math.Min(t.Length, item.Columns.Count);
                for (int c = 0; c < cells; c++)
                {
                    var v = t.Get(c + 1);
                    var cell = new ModTableCell { Text = "" };
                    var words = v.Type == DataType.Table ? v.Table.Get("text") : v;
                    if (!words.IsNil()) cell.Text = words.Type == DataType.Number ? NumberText(words.Number) : Clip(OneLine(words.String), ItemTextLength);
                    if (v.Type == DataType.Table)
                    {
                        cell.Color = Paint66(v.Table.Get("color"));
                        var bar = v.Table.Get("bar");
                        if (!bar.IsNil()) { cell.HasBar = true; cell.Fill = Clamp(bar.Number, 0, 1); }
                    }
                    if (c >= row.Cells.Count) { row.Cells.Add(cell); changed = true; }
                    else if (!row.Cells[c].SameAs(cell)) { row.Cells[c] = cell; changed = true; }
                }
                if (row.Cells.Count > cells) { row.Cells.RemoveRange(cells, row.Cells.Count - cells); changed = true; }
            }
            if (item.Table.Count > n) { item.Table.RemoveRange(n, item.Table.Count - n); changed = true; }
            return changed | Shorten(item, n);
        }

        /// <summary>The picked row, after the rows: the ask rule, by the row's id where it has one, so the pick goes with its row.</summary>
        private static bool Pick66(ModItem item, in ModUiGiven g, string field)
        {
            item.PickState ??= new ModUiAskState<ModUiPick>(default);
            var v = g.Get(field);
            if (!v.IsNil())
            {
                // a list's row may be named by its number; a tab's and an option's name is its id, which may look like one
                bool number = v.Type == DataType.Number && (item.Kind == ModItemKind.List || item.Kind == ModItemKind.Cards);
                var pick = number ? new ModUiPick((int)v.Number) : new ModUiPick(v.Type == DataType.String ? v.String : v.ToPrintString());
                _ = g.Whole ? item.PickState.Ask(pick) : item.PickState.Set(pick);
            }
            var now = item.PickState.Value;
            if (now.Id == null && now.Row > 0 && now.Row <= item.RowIds.Count && item.RowIds[now.Row - 1] is { } id) item.PickState.Set(now = new ModUiPick(id));
            return Put(ref item.Selected, now.Id != null ? item.RowIds.IndexOf(now.Id) + 1 : now.Row <= item.RowIds.Count ? now.Row : 0);
        }

        private static void Picked(ModItem item, int row)
        {
            item.PickState.Player(item.RowIds[row - 1] is { } id ? new ModUiPick(id) : new ModUiPick(row));
            item.Selected = row;
        }

        // ---- a text field, a number ------------------------------------------------------------------------------------------------

        /// <summary>A text field's own values (API 58's, and its rule for <c>value</c>, which is the ask rule).</summary>
        private static bool Field66(Mod m, ModWindow w, ModItem item, in ModUiGiven g)
        {
            var input = item.Input;
            bool changed = input == null;
            if (input == null) w.Inputs.Add(input = item.Input = new ModTextInput { Id = item.Id });
            input.Seen = true;
            PutHandler(g, "on_change", ref input.OnChange);
            PutHandler(g, "on_submit", ref input.OnSubmit);
            var words = g.Get("placeholder");
            if (g.Whole || !words.IsNil()) changed |= Put(ref input.Placeholder, words.IsNil() ? "" : InputText(m, Words66(words, int.MaxValue), ModTextInput.PlaceholderLength));
            var max = g.Get("max");
            if (g.Whole || !max.IsNil()) changed |= Put(ref input.Max, max.IsNil() ? ModTextInput.DefaultLength : (int)Of66(item, "max", max));
            changed |= PutFlag(g, "password", ref input.Password);
            var focus = g.Get("focus");
            if (g.Whole || !focus.IsNil())
            {
                bool wants = !focus.IsNil() && focus.Boolean;
                if (wants && !input.WantsKeys) m.Focus = new FocusAsk { Window = w, Input = input, Waits = true };
                input.WantsKeys = wants;
            }
            int version = input.TextVersion;
            input.SetText(ModTextInput.Clean(input.Text, input.Max));
            var value = g.Get("value");
            if (!value.IsNil())
            {
                string text = InputText(m, Words66(value, int.MaxValue), input.Max);
                if (!g.Whole) input.SetText(text);
                else if (text != input.Asked) { input.Asked = text; input.SetText(text); }
            }
            return changed || version != input.TextVersion;
        }

        /// <summary>The number shows <paramref name="value"/>, held to its ends.</summary>
        private static bool Number66(ModItem item, double value)
        {
            value = Clamp(value, item.Min, item.Max);
            item.NumberState.Set(value);
            return Put(ref item.Number, value);
        }

        /// <summary>The number as its <c>format</c> writes it: Lua's own, so it is what the mod's own text would say.</summary>
        private static string NumberWords(Mod m, ModItem item)
        {
            double n = item.Number + 0.0; // no "-0"
            if (item.Format.Length > 0)
                try { return Clip(OneLine(m.Script.Call(m.Format, DynValue.NewString(item.Format), DynValue.NewNumber(n)).ToPrintString()), ItemTextLength); }
                catch (Exception e) when (e is InterpreterException || e is FormatException || e is OverflowException) { } // then as it is
            return Math.Abs(n) < 1e15 ? n.ToString("0.##########", CultureInfo.InvariantCulture) : n.ToString("R", CultureInfo.InvariantCulture);
        }

        // ---- ffxu.ui.set ---------------------------------------------------------------------------------------------------------------

        /// <summary><c>ffxu.ui.set(window, id, value)</c> or <c>(window, { id = value, ... })</c>, one UI call either way. True, or nil
        /// and why; then nothing changed.</summary>
        private DynValue Set66(Mod m, CallbackArguments a)
        {
            UiCall(m, "set");
            string window = a.AsType(0, "set", DataType.String).String;
            string why;
            if (a[1].Type == DataType.Table)
            {
                var values = a[1].Table;
                why = Find(m, window) == null ? $"no window '{window}'" : null;
                _set66.Clear();
                for (var pair = values.NextKey(DynValue.Nil); why == null && pair is { } p && !p.Key.IsNil(); pair = values.NextKey(p.Key))
                    why = p.Key.Type == DataType.String ? Plan66(m, window, p.Key.String, p.Value) : "the several-items form is { id = value, ... }: every key is an item's id";
            }
            else
            {
                string id = a.AsType(1, "set", DataType.String).String;
                _set66.Clear();
                why = Plan66(m, window, id, a[2]);
            }
            return Apply66(m, window, why) is { } refused ? Refuse(refused) : DynValue.True;
        }

        /// <summary>One item's part of a <c>ui.set</c>, checked; null, or why not.</summary>
        private string Plan66(Mod m, string window, string id, DynValue value)
        {
            var w = Find(m, window);
            if (w == null) return $"no window '{window}'";
            for (int i = 0; i < w.Count; i++)
            {
                if (id.Length == 0 || w.Items[i].Id != id) continue;
                var check = CheckFor(m);
                if (!check.CheckSet(window, i, w.Items[i], value ?? DynValue.Nil, m.Unknown, out var given)) return check.Error;
                _set66.Add(new Setting66(w.Items[i], given, check.Cut));
                return null;
            }
            return $"no item '{id}' in window '{window}'";
        }

        private string Apply66(Mod m, string window, string why)
        {
            if (why == null)
            {
                var w = Find(m, window);
                foreach (var set in _set66)
                    if (Read66(m, w, set.Item, set.Given, set.Cut)) { set.Item.Dirty = true; w.Dirty = true; }
                Dim66(m, w);
            }
            _set66.Clear();
            return why;
        }

        // ---- what the player does -------------------------------------------------------------------------------------------------------

        /// <summary>The item the player pressed, when its mod is there to hear of it and it is not disabled.</summary>
        private Mod Pressed66(ModWindow w, int index, out ModItem item)
        {
            item = null;
            var m = Find(w.ModId);
            if (m == null || !m.Running || !m.Windows.Contains(w) || index < 0 || index >= w.Count || w.Items[index].Dim) return null;
            item = w.Items[index];
            return m;
        }

        private static void Redraw(ModWindow w, ModItem item) { item.Dirty = true; w.Dirty = true; }

        private static DynValue IdValue(string id) => string.IsNullOrEmpty(id) ? DynValue.Nil : DynValue.NewString(id);

        /// <summary>What changed first, the item's id last.</summary>
        private void Tell66(Mod m, ModItem item, DynValue fn, DynValue what, string name)
        {
            if (fn == null) return;
            PlayerActs(m);
            PushState(m);
            m.Args2[0] = what;
            m.Args2[1] = IdValue(item.Id);
            InvokeByPlayer(m, fn, m.Args2, name);
        }

        /// <summary>A press on a button (<paramref name="row"/> 0), or on a row of a list, of cards or of a table (from 1).</summary>
        private void Press66(ModWindow w, int index, int row)
        {
            if (!(Pressed66(w, index, out var item) is { } m)) return;
            if (item.Kind == ModItemKind.Button)
            {
                if (item.Handler == null) return;
                PlayerActs(m);
                PushState(m);
                m.Args1[0] = IdValue(item.Id);
                InvokeByPlayer(m, item.Handler, m.Args1, "on_click");
                return;
            }
            if (item.Kind != ModItemKind.List && item.Kind != ModItemKind.Cards && item.Kind != ModItemKind.Table) return;
            if (row < 1 || row > item.RowIds.Count || item.RowOff[row - 1]) return;
            if (item.Kind != ModItemKind.Table && item.Selected != row) { Picked(item, row); Redraw(w, item); }
            if (item.Handler == null) return;
            PlayerActs(m);
            PushState(m);
            m.Args3[0] = DynValue.NewNumber(row);
            m.Args3[1] = IdValue(item.RowIds[row - 1]);
            m.Args3[2] = IdValue(item.Id);
            InvokeByPlayer(m, item.Handler, m.Args3, "on_select");
        }

        private void Tab66(ModWindow w, int index, string tab)
        {
            if (!(Pressed66(w, index, out var item) is { } m) || item.Kind != ModItemKind.Tabs) return;
            int row = item.RowIds.IndexOf(tab) + 1;
            if (row < 1 || item.RowOff[row - 1]) return;
            if (!item.ByFlags && item.Selected != row) { Picked(item, row); Redraw(w, item); }
            Tell66(m, item, item.Handler, DynValue.NewString(tab), "on_click");
        }

        private void Fold66(ModWindow w, int index)
        {
            if (!(Pressed66(w, index, out var item) is { } m) || item.Kind != ModItemKind.Section || item.Text.Length == 0) return;
            item.FlagState.Player(!item.Collapsed);
            item.Collapsed = item.FlagState.Value;
            Redraw(w, item);
            Tell66(m, item, item.Handler, DynValue.NewBoolean(item.Collapsed), "on_toggle");
        }

        /// <summary>The player pressed a checkbox.</summary>
        internal void Toggle(ModWindow w, int index)
        {
            if (!(Pressed66(w, index, out var item) is { } m) || item.Kind != ModItemKind.Checkbox) return;
            item.FlagState.Player(!item.Checked);
            item.Checked = item.FlagState.Value;
            Redraw(w, item);
            Tell66(m, item, item.Handler, DynValue.NewBoolean(item.Checked), "on_change");
        }

        /// <summary>The player opened a choice, or shut it.</summary>
        internal void OpenChoice(ModWindow w, int index, bool open)
        {
            if (Pressed66(w, index, out var item) == null || item.Kind != ModItemKind.Choice || item.Open == open) return;
            item.Open = open;
            Redraw(w, item);
        }

        /// <summary>The player picked an option (from 1). It shuts the choice; the one that was picked is no change.</summary>
        internal void Choose(ModWindow w, int index, int row)
        {
            if (!(Pressed66(w, index, out var item) is { } m) || item.Kind != ModItemKind.Choice) return;
            if (row < 1 || row > item.RowIds.Count || item.RowOff[row - 1]) return;
            bool changed = item.Selected != row;
            if (changed) Picked(item, row);
            item.Open = false;
            Redraw(w, item);
            if (changed) Tell66(m, item, item.Handler, IdValue(item.RowIds[row - 1]), "on_change");
        }

        /// <summary>The next option that is not disabled, that way, and round.</summary>
        internal void StepChoice(ModWindow w, int index, int way)
        {
            if (Pressed66(w, index, out var item) == null || item.Kind != ModItemKind.Choice) return;
            int n = item.RowIds.Count;
            for (int k = 1; k <= n; k++)
            {
                int row = item.Selected == 0 ? (way > 0 ? k : n + 1 - k) : ((item.Selected - 1 + way * k) % n + n) % n + 1;
                if (item.RowOff[row - 1]) continue;
                bool open = item.Open;
                if (row != item.Selected) Choose(w, index, row);
                if (open && w.Items.Contains(item)) OpenChoice(w, w.Items.IndexOf(item), true); // stepped through while it is open
                return;
            }
        }

        /// <summary>One step of a number, that way. The mod hears of it when the edit ends (<see cref="EndNumber"/>).</summary>
        internal void StepNumber(ModWindow w, int index, int way)
        {
            if (Pressed66(w, index, out var item) == null || item.Kind != ModItemKind.Number || item.Fixed) return;
            Edit66(w, item, Math.Round(item.Number + way * item.Step, 10)); // (0.7 + 0.1 is 0.7999999999999999)
        }

        /// <summary>The player has the slider at a part of its way (0 to 1): the nearest step.</summary>
        internal void SlideNumber(ModWindow w, int index, double part)
        {
            if (Pressed66(w, index, out var item) == null || item.Kind != ModItemKind.Number || item.Fixed || !item.Slider) return;
            part = Clamp(part, 0, 1);
            Edit66(w, item, part >= 1 ? item.Max : Math.Round(item.Min + Math.Round(part * (item.Max - item.Min) / item.Step) * item.Step, 10));
        }

        private void Edit66(ModWindow w, ModItem item, double value)
        {
            if (!item.Editing) { item.Editing = true; item.EditFrom = item.Number; }
            if (!Number66(item, value)) return;
            item.Value = NumberWords(Find(w.ModId), item);
            Redraw(w, item);
        }

        /// <summary>The player let go of a number: <c>on_change(n, id)</c>, once, when it is another than before.</summary>
        internal void EndNumber(ModWindow w, ModItem item)
        {
            Redraw(w, item); // out of the player's hand it is fitted to its value again, also when the mod's own word ended the edit
            if (!item.Editing) return;
            item.Editing = false;
            if (item.Number.Equals(item.EditFrom) || !(Pressed66(w, w.Items.IndexOf(item), out _) is { } m)) return;
            Tell66(m, item, item.Handler, DynValue.NewNumber(item.Number), "on_change");
        }
    }
}
