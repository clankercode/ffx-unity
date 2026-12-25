// FFXU (lane ui-api66-foundations): mod API 66: the one table of what a mod's window and its items may say, the check of a
// whole spec against it before anything is drawn, the log line for a field nobody reads, and the ask rule. Nothing here draws
// or applies anything: the host hands in a Lua table and gets an answer.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using FFXU.Runtime;
using MoonSharp.Interpreter;

namespace FFXU.Modding
{
    /// <summary>What an item is. The first ones are <see cref="ModItemKind"/>'s, with the same numbers.</summary>
    public enum ModUiKind
    {
        Text, Row, Bar, Image, Button, List, Space, Tabs, Section, Cards, Table, Flow, TextInput,
        Checkbox, Choice, Number, Line, Columns,
    }

    /// <summary>What a field takes.</summary>
    public enum ModUiFieldType
    {
        /// <summary>A string or a number, drawn up to <see cref="ModUiField.Hi"/> characters.</summary>
        Text,
        /// <summary>A string of 1 to <see cref="ModUiField.Hi"/> characters. No number: a handler would get it back as text.</summary>
        Id,
        /// <summary>A number, held to <see cref="ModUiField.Lo"/>..<see cref="ModUiField.Hi"/> (<see cref="ModUiField.Clamp"/>).</summary>
        Number,
        /// <summary>true or false, and nothing that only counts as one of them.</summary>
        Flag,
        Function,
        /// <summary>One of <see cref="ModUiField.Names"/>.</summary>
        Name,
        /// <summary>A name of <see cref="ModColors"/> or a hex colour.</summary>
        Color,
        /// <summary>A row by its number or its id.</summary>
        Selected,
        /// <summary>One of <see cref="ModUiField.Names"/>, or a table of them.</summary>
        NameOrNames,
        /// <summary>A table of handlers by key name.</summary>
        Keys,
        /// <summary>A table of items.</summary>
        Items,
        /// <summary>An array whose elements are <see cref="ModUiField.Each"/>.</summary>
        Array,
        /// <summary>A table with <see cref="ModUiField.Inner"/>'s fields.</summary>
        Table,
    }

    /// <summary>One field of a window, an item, a row, ...: a name (or a place, see <see cref="Position"/>) and what it takes.</summary>
    public sealed class ModUiField
    {
        public readonly string Name;
        public readonly ModUiFieldType Type;
        /// <summary>0: given by name. Else its place in the table (<c>{ "row", label, value }</c>: 2 and 3).</summary>
        public int Position { get; internal set; }
        public bool Required { get; internal set; }
        public double Lo { get; internal set; }
        public double Hi { get; internal set; }
        public string[] Names { get; internal set; }
        internal ModUiElement Each;
        internal ModUiFields Inner;

        internal ModUiField(string name, ModUiFieldType type) { Name = name; Type = type; }

        internal ModUiField At(int position) { Position = position; return this; }
        internal ModUiField Must() { Required = true; return this; }

        /// <summary>A number as the host uses it: in the field's range (the least for one that is no number).</summary>
        public double Clamp(double v) => double.IsNaN(v) || v < Lo ? Lo : v > Hi ? Hi : v;
    }

    /// <summary>The fields one table may have.</summary>
    public sealed class ModUiFields
    {
        internal readonly ModUiField[] List;
        private readonly Dictionary<string, ModUiField> _named = new Dictionary<string, ModUiField>(StringComparer.Ordinal);

        internal ModUiFields(params ModUiField[] fields)
        {
            List = fields;
            foreach (var f in fields) if (f.Position == 0) _named.Add(f.Name, f);
        }

        public IReadOnlyList<ModUiField> All => List;
        /// <summary>The field given by this name, or null. One given by its place has a name only for the messages.</summary>
        public ModUiField Named(string name) => name != null && _named.TryGetValue(name, out var f) ? f : null;

        /// <summary>The same with those given by their place: <c>ui.set</c> names every field.</summary>
        internal ModUiField Any(string name)
        {
            foreach (var f in List) if (string.Equals(f.Name, name, StringComparison.Ordinal)) return f;
            return null;
        }

        internal bool HasPosition(int position)
        {
            foreach (var f in List) if (f.Position == position) return true;
            return false;
        }
    }

    /// <summary>What an array's elements are: a row, a tab, a node, ...</summary>
    internal sealed class ModUiElement
    {
        /// <summary>What a message calls one ("row 2").</summary>
        internal string Word;
        /// <summary>The fields of one written as a table; null when it is always plain text.</summary>
        internal ModUiFields Fields;
        /// <summary>One may be plain text.</summary>
        internal bool Plain;
        /// <summary>Plain text is the element's id as well (an option).</summary>
        internal bool PlainIsId;
        /// <summary>Two may not have the same id.</summary>
        internal bool OwnIds;
        /// <summary>The host reads this many; the rest are cut, which is told and is no error.</summary>
        internal int Most;
        /// <summary>The element is itself an array of these (a table row's cells).</summary>
        internal ModUiElement Cells;
    }

    /// <summary>One kind of item.</summary>
    public sealed class ModUiKindSpec
    {
        public readonly ModUiKind Kind;
        public readonly string Name;
        public readonly ModUiFields Fields;
        /// <summary>It holds a value, and state belongs to an id.</summary>
        public bool NeedsId { get; internal set; }
        /// <summary>It has something to press, so a bare window (which shows no box to press in) does not take it.</summary>
        public bool Pressed { get; internal set; }
        /// <summary>What a container holds, for the message; null for a single item.</summary>
        internal string Holds;
        /// <summary>The field that holds its rows (tabs, options), and the one that picks one of them; null for none.</summary>
        internal ModUiField Rows, Pick;
        /// <summary>The field a plain value of <c>ui.set</c> is for; null when the kind has none (a section takes two: <see cref="ModUiSpecCheck.CheckSet"/>).</summary>
        internal string Main;

        internal ModUiKindSpec Sets(string main) { Main = main; return this; }

        internal ModUiKindSpec With(string rows, string pick = null)
        {
            foreach (var f in Fields.List)
            {
                if (f.Name == rows) Rows = f;
                else if (f.Name == pick) Pick = f;
            }
            return this;
        }

        internal ModUiKindSpec(ModUiKind kind, string name, params ModUiField[] own)
        {
            Kind = kind;
            Name = name;
            var all = new ModUiField[own.Length + 3];
            all[0] = ModUiSchema.Id();
            all[1] = new ModUiField("disabled", ModUiFieldType.Flag);
            all[2] = ModUiSchema.Text("help");
            own.CopyTo(all, 3);
            Fields = new ModUiFields(all);
        }
    }

    /// <summary>
    /// Every field of a window (<see cref="Window"/>), of each kind of item (<see cref="Kinds"/>) and of a question
    /// (<see cref="Question"/>) at mod API 66. The check, its messages and the unknown-field warnings all read this, so a
    /// new field is one line here.
    /// </summary>
    public static class ModUiSchema
    {
        /// <summary>The items a window has at its top level, and with those in sections, lines and columns.</summary>
        public const int MaxTopItems = ModHost.MaxItems, MaxAllItems = 160;
        public const int IdLength = 64, FlowIdLength = 32;
        /// <summary>The most characters of a <c>text</c> item (the other texts: <see cref="ModHost.ItemTextLength"/>).</summary>
        public const int LongText = 1000;

        // ---- how a field is written below --------------------------------------------------------------------------------

        internal static ModUiField Id(int most = IdLength) => new ModUiField("id", ModUiFieldType.Id) { Lo = 1, Hi = most };
        internal static ModUiField Text(string name, int most = ModHost.ItemTextLength) => new ModUiField(name, ModUiFieldType.Text) { Hi = most };
        private static ModUiField Number(string name, double lo = double.NegativeInfinity, double hi = double.PositiveInfinity) =>
            new ModUiField(name, ModUiFieldType.Number) { Lo = lo, Hi = hi };
        private static ModUiField Flag(string name) => new ModUiField(name, ModUiFieldType.Flag);
        private static ModUiField Handler(string name) => new ModUiField(name, ModUiFieldType.Function);
        private static ModUiField Color(string name = "color") => new ModUiField(name, ModUiFieldType.Color);
        private static ModUiField OneOf(string name, params string[] names) => new ModUiField(name, ModUiFieldType.Name) { Names = names };
        private static ModUiField Items() => new ModUiField("items", ModUiFieldType.Items);
        private static ModUiField Array(string name, ModUiElement each) => new ModUiField(name, ModUiFieldType.Array) { Each = each };
        private static ModUiField Selected() => new ModUiField("selected", ModUiFieldType.Selected);
        private static ModUiField Align() => OneOf("align", "left", "center", "right");
        private static ModUiField Label() => Text("label").At(2);

        // ---- what arrays hold ---------------------------------------------------------------------------------------------

        private static readonly ModUiElement ListRow = new ModUiElement
        {
            Word = "row", Plain = true, OwnIds = true, Most = ModHost.MaxListRows,
            Fields = new ModUiFields(Id(), Text("label"), Flag("disabled")),
        };

        private static readonly ModUiElement Card = new ModUiElement
        {
            Word = "card", OwnIds = true, Most = ModHost.MaxCards,
            Fields = new ModUiFields(Id(), Text("label"), Flag("disabled"), Text("badge", 8), Color("badge_color"), Color("badge_text_color"),
                Text("title"), Text("mark", 24), Color("mark_color"), Text("sub"), Flag("muted"), Flag("highlight"),
                Array("chips", new ModUiElement
                {
                    Word = "chip", Plain = true, Most = ModHost.MaxCardChips,
                    Fields = new ModUiFields(Text("text", 48), Color(), Flag("muted")),
                })),
        };

        private static readonly ModUiElement Tab = new ModUiElement
        {
            Word = "tab", OwnIds = true, Most = ModHost.MaxTabs,
            Fields = new ModUiFields(Id(), Text("label", 40), Flag("active"), Flag("disabled"), Color()),
        };

        private static readonly ModUiElement Option = new ModUiElement
        {
            Word = "option", Plain = true, PlainIsId = true, OwnIds = true, Most = ModHost.MaxListRows,
            Fields = new ModUiFields(Id().Must(), Text("label"), Flag("disabled")),
        };

        internal static readonly ModUiElement Column = new ModUiElement
        {
            Word = "column", Plain = true, Most = ModHost.MaxTableColumns,
            Fields = new ModUiFields(Text("label"), Align(), Number("width", 0, 1024), Number("grow", 0, 100)),
        };

        private static readonly ModUiElement TableRow = new ModUiElement
        {
            Word = "row", OwnIds = true, Most = ModHost.MaxTableRows,
            Fields = new ModUiFields(Id(), Color(), Flag("muted"), Flag("highlight"), Flag("disabled")),
            Cells = new ModUiElement
            {
                Word = "cell", Plain = true, Most = ModHost.MaxTableColumns,
                Fields = new ModUiFields(Text("text"), Color(), Number("bar", 0, 1)),
            },
        };

        internal static readonly ModUiElement Node = new ModUiElement
        {
            Word = "node", OwnIds = true, Most = ModHost.MaxFlowNodes,
            Fields = new ModUiFields(Id(FlowIdLength).Must(), Text("label"), OneOf("shape", "start", "box", "diamond", "end"), Color(), Flag("muted"),
                Number("w", 40, 400), Number("h", 18, 80)),
        };

        internal static readonly ModUiElement Edge = new ModUiElement
        {
            Word = "edge", Most = ModHost.MaxFlowEdges,
            Fields = new ModUiFields(Text("from", FlowIdLength).Must(), Text("to", FlowIdLength).Must(), Text("label", 24),
                OneOf("tone", "plain", "good", "bad", "gold")),
        };

        // the nodes come before the edges that name them: a table's fields are checked in this order
        private static readonly ModUiFields Graph = new ModUiFields(Number("width", 120, 900), Number("height", 0, 1200), Handler("on_click"),
            Array("nodes", Node).Must(), Array("edges", Edge),
            Array("path", new ModUiElement { Word = "step", Plain = true, Most = ModHost.MaxFlowNodes }));

        // ---- the kinds ------------------------------------------------------------------------------------------------------

        private static readonly ModUiKindSpec[] KindList =
        {
            new ModUiKindSpec(ModUiKind.Text, "text", Text("text", LongText).At(2), Number("size", 0, 512), Color(), Flag("bold"), Align(),
                OneOf("role", "heading", "note", "good", "warn", "muted"), Flag("wrap")).Sets("text"),
            new ModUiKindSpec(ModUiKind.Row, "row", Label(), Text("value").At(3), Number("size", 0, 512), Color(), Flag("bold"), Flag("highlight")).Sets("value"),
            new ModUiKindSpec(ModUiKind.Bar, "bar", Number("fill", 0, 1).At(2), Text("label"), Text("value"), Color(), Number("height", 0, 512)).Sets("fill"),
            new ModUiKindSpec(ModUiKind.Image, "image", Text("file").At(2), Number("height", 0, 512), Number("width", 0, 1024)).Sets("file"),
            new ModUiKindSpec(ModUiKind.Button, "button", Label(), OneOf("role", "primary", "danger"), Color(), Handler("on_click")) { Pressed = true }.Sets("label"),
            new ModUiKindSpec(ModUiKind.List, "list", Array("rows", ListRow).At(2).Must(), Selected(), Handler("on_select")) { Pressed = true }
                .With("rows", "selected").Sets("selected"),
            new ModUiKindSpec(ModUiKind.Space, "space", Number("height", 0, 400).At(2)).Sets("height"),
            new ModUiKindSpec(ModUiKind.Tabs, "tabs", Array("tabs", Tab).At(2).Must(), Text("selected", IdLength), OneOf("style", "chips"),
                Handler("on_click")) { Pressed = true }.With("tabs", "selected").Sets("selected"),
            new ModUiKindSpec(ModUiKind.Section, "section", Label(), Flag("collapsed"), Text("hint"), Color(), Number("max_height", 0, 900),
                Flag("stick_to_end"), Number("width", 0, 1024), Number("grow", 0, 100), Handler("on_toggle"), Items())
                { Pressed = true, Holds = "a section holds items and lines" },
            new ModUiKindSpec(ModUiKind.Cards, "cards", Array("rows", Card).At(2).Must(), Selected(), Number("max_height", 0, 900), Handler("on_select"))
                { Pressed = true }.With("rows", "selected").Sets("selected"),
            new ModUiKindSpec(ModUiKind.Table, "table", Array("columns", Column).At(2).Must(), Array("rows", TableRow).At(3).Must(), Number("size", 0, 512),
                Number("max_height", 0, 900), Handler("on_select")) { Pressed = true }.With("rows"),
            new ModUiKindSpec(ModUiKind.Flow, "flow", new ModUiField("graph", ModUiFieldType.Table) { Inner = Graph }.At(2).Must()) { Pressed = true },
            new ModUiKindSpec(ModUiKind.TextInput, "text_input", Label(), Text("value", ModTextInput.MaxLength),
                Text("placeholder", ModTextInput.PlaceholderLength), Number("max", 1, ModTextInput.MaxLength), Number("width", 0, 1024),
                Flag("password"), Flag("focus"), Handler("on_change"), Handler("on_submit")) { Pressed = true, NeedsId = true }.Sets("value"),
            new ModUiKindSpec(ModUiKind.Checkbox, "checkbox", Label(), Flag("value"), Handler("on_change")) { Pressed = true, NeedsId = true }.Sets("value"),
            new ModUiKindSpec(ModUiKind.Choice, "choice", Label(), Array("options", Option).Must(), Text("value", IdLength), Handler("on_change"))
                { Pressed = true, NeedsId = true }.With("options", "value").Sets("value"),
            new ModUiKindSpec(ModUiKind.Number, "number", Label(), Number("value"), Number("min"), Number("max"), Number("step"), Flag("slider"),
                Text("format", FormatLength), Handler("on_change")) { Pressed = true, NeedsId = true }.Sets("value"),
            new ModUiKindSpec(ModUiKind.Line, "line", Align(), Items().Must()) { Holds = "a line holds single items" },
            new ModUiKindSpec(ModUiKind.Columns, "columns", Items().Must()) { Holds = "columns hold sections" },
        };

        /// <summary>The kinds, in <see cref="ModUiKind"/>'s order.</summary>
        public static readonly IReadOnlyList<ModUiKindSpec> Kinds = System.Array.AsReadOnly(KindList);
        public static ModUiKindSpec Of(ModUiKind kind) => KindList[(int)kind];

        private static readonly Dictionary<string, ModUiKindSpec> ByName = NamedKinds();
        private static Dictionary<string, ModUiKindSpec> NamedKinds()
        {
            var d = new Dictionary<string, ModUiKindSpec>(StringComparer.Ordinal);
            foreach (var k in KindList) d.Add(k.Name, k);
            return d;
        }

        public static bool TryKind(string name, out ModUiKindSpec kind)
        {
            kind = null;
            return name != null && ByName.TryGetValue(name, out kind);
        }

        /// <summary>The kinds' names, for a message.</summary>
        internal static string KindNames()
        {
            var b = new StringBuilder();
            foreach (var k in KindList) b.Append(b.Length > 0 ? ", " : "").Append(k.Name);
            return b.ToString();
        }

        /// <summary>Whether <paramref name="holder"/> may hold a <paramref name="child"/> directly: columns hold sections, a
        /// section items and lines, a line single items. So nothing nests deeper than columns, section, line, item.</summary>
        public static bool MayHold(ModUiKind holder, ModUiKind child) => holder switch
        {
            ModUiKind.Columns => child == ModUiKind.Section,
            ModUiKind.Section => child != ModUiKind.Section && child != ModUiKind.Columns,
            ModUiKind.Line => child != ModUiKind.Section && child != ModUiKind.Columns && child != ModUiKind.Line,
            _ => false,
        };

        // ---- the window, and the question ----------------------------------------------------------------------------------

        public static readonly ModUiFields Window = new ModUiFields(
            Text("title", ModHost.TitleLength),
            OneOf("anchor", "top_left", "top", "top_right", "left", "center", "right", "bottom_left", "bottom", "bottom_right", "under_minimap"),
            OneOf("area", "safe", "full"), Number("x", -4000, 4000), Number("y", -4000, 4000), Number("width", 0, 1600), Number("height", 0, 1200),
            new ModUiField("show", ModUiFieldType.NameOrNames) { Names = new[] { "field", "battle", "menus", "always", "password", "sphere", "pc_menu" } },
            Number("follow", -1, 31), Flag("avoid_hud"), Flag("bare"), OneOf("style", "default", "blitz"), OneOf("layer", "under", "over"),
            OneOf("preset", "tool"), Flag("collapsible"), Flag("collapsed"), Flag("draggable"), Number("drag_x", -4000, 4000), Number("drag_y", -4000, 4000),
            Number("max_height", 0, 1200), Flag("closable"), Text("close_setting", IdLength), Flag("remember"), Flag("resizable"),
            Number("min_width", 16, 1600), Number("min_height", 16, 1200), Number("max_width", 0, 1600), Number("size_w", 0, 1600), Number("size_h", 0, 1200),
            new ModUiField("keys", ModUiFieldType.Keys), Handler("on_key"), Handler("on_move"), Handler("on_fold"), Handler("on_close"), Items());

        /// <summary><c>ui.confirm</c>'s fields.</summary>
        public static readonly ModUiFields Question = new ModUiFields(Text("title").Must(), Text("text", LongText), Text("ok", 40), Text("cancel", 40),
            Flag("danger"), Handler("on_ok").Must(), Handler("on_cancel"));

        // ---- a number's format ----------------------------------------------------------------------------------------------

        internal const int FormatLength = 32;

        /// <summary>Whether <paramref name="format"/> (as Lua's <c>string.format</c> takes it) shows one number and nothing
        /// else: <c>"%d%%"</c>, <c>"%.1f s"</c>. As Lua's: five flags at most, and two digits at most in a width and in a
        /// precision. A point with no digit after it and a flag after a 0 are refused too: MoonSharp takes them and then
        /// prints the format as it stands.</summary>
        public static bool NumberFormat(string format)
        {
            if (string.IsNullOrEmpty(format) || format.Length > FormatLength) return false;
            int numbers = 0;
            for (int i = 0; i < format.Length; i++)
            {
                if (format[i] != '%') continue;
                if (++i < format.Length && format[i] == '%') continue;
                int flags = i;
                while (i < format.Length && "-+ #".IndexOf(format[i]) >= 0) i++;
                while (i < format.Length && format[i] == '0') i++;
                if (i - flags > 5) return false;
                Digits(format, ref i);
                if (i < format.Length && format[i] == '.')
                {
                    i++;
                    if (Digits(format, ref i) == 0) return false;
                }
                if (i >= format.Length || "difeEgG".IndexOf(format[i]) < 0) return false;
                numbers++;
            }
            return numbers == 1;
        }

        /// <summary>Goes past two digits at most, and says how many there were. ASCII only: .NET counts an Arabic three too.</summary>
        private static int Digits(string s, ref int i)
        {
            int n = 0;
            for (; n < 2 && i < s.Length && s[i] >= '0' && s[i] <= '9'; n++) i++;
            return n;
        }
    }

    /// <summary>
    /// What a mod gave that is no error and does nothing, each told once: a field nothing reads, for a window, a kind (or a row
    /// of one) and a name; a pick that is not there and rows past the cap, for an item (those without an id count as one). One a
    /// mod, made when it starts, so a reload says them again.
    /// </summary>
    public sealed class ModUiUnknownFields
    {
        /// <summary>The most lines of one mod's; after them one more says there are others.</summary>
        public const int MaxLines = 40;

        private readonly struct Key
        {
            internal readonly string Window, Name;
            internal readonly object Scope;
            internal readonly double Number;
            internal Key(string window, object scope, string name, double number) { Window = window; Scope = scope; Name = name; Number = number; }
        }

        private sealed class Same : IEqualityComparer<Key>
        {
            public bool Equals(Key a, Key b) => ReferenceEquals(a.Scope, b.Scope) && a.Name == b.Name && a.Number.Equals(b.Number) && a.Window == b.Window;
            public int GetHashCode(Key k) => (k.Window.GetHashCode() * 31 + (k.Name?.GetHashCode() ?? 0)) * 31 + k.Number.GetHashCode();
        }

        private readonly HashSet<Key> _seen = new HashSet<Key>(new Same());
        private readonly Action<string> _log;
        private bool _full;

        public ModUiUnknownFields(Action<string> log) { _log = log; }

        public void Clear() { _seen.Clear(); _full = false; }

        /// <summary>Whether this one is to be told now (<see cref="Tell"/>).</summary>
        internal bool First(string window, object scope, string name, double number)
        {
            if (_full) return false;
            var key = new Key(window, scope, name, number);
            if (_seen.Contains(key)) return false;
            if (_seen.Count >= MaxLines)
            {
                _full = true;
                Tell("more warnings like these are not listed");
                return false;
            }
            return _seen.Add(key);
        }

        internal void Tell(string line) => _log?.Invoke(line);
    }

    /// <summary>One item of a checked window.</summary>
    public readonly struct ModUiSpecItem
    {
        public readonly ModUiKind Kind;
        /// <summary>"" for none.</summary>
        public readonly string Id;
        /// <summary>The place in <see cref="ModUiSpecCheck.Items"/> of the container that holds it, or -1.</summary>
        public readonly int Parent;
        public readonly Table Spec;
        /// <summary>How many of its rows (cards, tabs, options) are past what the host reads, for a last line like "12 more".</summary>
        public readonly int Cut;
        internal ModUiSpecItem(ModUiKind kind, string id, int parent, Table spec, int cut) { Kind = kind; Id = id; Parent = parent; Spec = spec; Cut = cut; }
    }

    /// <summary>
    /// What a mod gave an item: its whole spec, or by <c>ui.set</c> a patch or the value of one field. The host reads all three
    /// the same way; only in a whole spec does a field that is not there go back to what the kind has without it.
    /// </summary>
    internal readonly struct ModUiGiven
    {
        private readonly Table _table;
        private readonly string _one;
        private readonly DynValue _value;
        internal readonly bool Whole;

        internal ModUiGiven(Table table, bool whole) { _table = table; Whole = whole; _one = null; _value = null; }
        internal ModUiGiven(string one, DynValue value) { _table = null; Whole = false; _one = one; _value = value; }

        /// <param name="place">Where a whole spec has it (<see cref="ModUiField.Position"/>); 0 when it is by its name there too.</param>
        internal DynValue Get(string name, int place = 0) =>
            _table == null ? string.Equals(name, _one, StringComparison.Ordinal) ? _value : DynValue.Nil
            : Whole && place > 0 ? _table.Get(place) : _table.Get(name);

        internal DynValue Get(ModUiField f) => Get(f.Name, f.Position);
    }

    /// <summary>
    /// Checks a whole spec against <see cref="ModUiSchema"/> and changes nothing, so the host applies a good one and a bad one
    /// leaves the window as it was. It is meant to be kept and used again: the same good spec costs no allocation.
    /// </summary>
    public sealed class ModUiSpecCheck
    {
        private readonly List<ModUiSpecItem> _items = new List<ModUiSpecItem>(ModUiSchema.MaxAllItems);
        private readonly Dictionary<string, int> _ids = new Dictionary<string, int>(ModUiSchema.MaxAllItems, StringComparer.Ordinal);
        private readonly HashSet<string> _elementIds = new HashSet<string>(StringComparer.Ordinal);
        /// <summary>The key each good name stands for: finding one out makes garbage.</summary>
        private readonly Dictionary<string, int> _keyNames = new Dictionary<string, int>(StringComparer.Ordinal);
        /// <summary>The name each key of the table being checked was given by.</summary>
        private readonly Dictionary<int, string> _keysHere = new Dictionary<int, string>();
        private ModUiUnknownFields _unknown;

        // where the check is, for a message: the window, its item, an element of that, an element of the element
        private string _window, _itemId, _word, _word2;
        private int _item, _index, _index2;
        /// <summary>It is <c>ui.set</c> that is checked: there every field has its name, those a spec gives by their place too.</summary>
        private bool _set;
        private bool _graphCut;
        // the rows of the item being checked: the field that holds them, how many the host reads, and how many it does not
        private ModUiField _rows;
        private int _read, _cut;
        /// <summary>How many columns the table being checked has: what of a row is past them is not drawn.</summary>
        private int _columns;

        /// <summary>The mod's budget, which pays for the work: a spec can name one large table many times over. Null: free.</summary>
        public ModBudget Budget;
        /// <summary>Why the host cannot draw this picture (a file of the mod's), or null when it can.</summary>
        public Func<string, string> ImageRefused;

        /// <summary>What is wrong with the last spec, naming its window, item and field; null when it is good.</summary>
        public string Error { get; private set; }
        /// <summary>The items of the last window checked, each container before what it holds; empty when it was bad.</summary>
        public IReadOnlyList<ModUiSpecItem> Items => _items;

        /// <summary>Lets go of the mod's tables.</summary>
        public void Clear() { _items.Clear(); _ids.Clear(); _elementIds.Clear(); _keysHere.Clear(); }

        /// <summary>Checks <c>ui.window(id, spec)</c>. False: <see cref="Error"/> says why.</summary>
        public bool Check(string id, Table spec, ModUiUnknownFields unknown)
        {
            Begin(id, unknown);
            if (string.IsNullOrEmpty(id) || id.Length > ModUiSchema.IdLength)
            {
                Error = $"a window's id must be text of 1 to {ModUiSchema.IdLength} characters";
                return false;
            }
            bool good = false;
            try { good = spec == null ? Fail("its spec must be a table") : CheckWindow(spec); }
            finally { if (!good) Clear(); }
            return good;
        }

        /// <summary>Checks <c>ui.confirm(spec)</c>.</summary>
        public bool CheckQuestion(Table spec, ModUiUnknownFields unknown)
        {
            Begin(null, unknown);
            if (spec == null) return Fail("its spec must be a table");
            if (!CheckFields(spec, ModUiSchema.Question, first: 0)) return false;
            return ModUiConfirm.TitleOf(TextOf(spec.Get("title"))).Length > 0 || Fail("'title' is blank");
        }

        // ---- ui.set -----------------------------------------------------------------------------------------------------------

        /// <summary>How many of the rows <see cref="CheckSet"/> was given are past what the host reads.</summary>
        internal int Cut => _cut;

        /// <summary>
        /// Checks <c>ui.set(window, id, value)</c> for the item at <paramref name="index"/>: a table with a first element, or an
        /// empty one, is its rows; any other table is a patch by the spec's own field names; anything else is its value. What a
        /// spec only has told (a pick that is not there) is refused here: the mod asked for this one thing.
        /// </summary>
        internal bool CheckSet(string window, int index, ModItem item, DynValue v, ModUiUnknownFields unknown, out ModUiGiven given)
        {
            Begin(window, unknown);
            _set = true;
            _item = index + 1;
            _itemId = item.Id;
            Budget?.Charge(8);
            var kind = ModUiSchema.Of((ModUiKind)item.Kind);
            _rows = kind.Rows;
            _read = _cut = 0;
            _columns = item.Columns.Count;
            // (a patch may name its rows before its columns)
            if (kind.Kind == ModUiKind.Table && v.Type == DataType.Table && v.Table.Get("columns") is { Type: DataType.Table } columns)
                _columns = Math.Min(columns.Table.Length, ModUiSchema.Column.Most);
            bool good = Form(kind, v, out given) && CheckGiven(kind, item, given);
            _elementIds.Clear();
            return good;
        }

        private bool Form(ModUiKindSpec kind, DynValue v, out ModUiGiven given)
        {
            given = default;
            if (v.IsNil()) return Fail("there is nothing to set");
            if (v.Type != DataType.Table)
            {
                string one = kind.Kind == ModUiKind.Section ? v.Type == DataType.Boolean ? "collapsed" : "label" : kind.Main;
                if (one == null) return Fail($"{A(kind)} takes no plain value{(kind.Rows != null ? ", but rows or a table like { disabled = true }" : "")}");
                given = new ModUiGiven(one, v);
                return CheckValue(kind.Fields.Any(one), v);
            }
            var t = v.Table;
            if (t.Length > 0 || !(t.NextKey(DynValue.Nil) is { } first) || first.Key.IsNil())
            {
                if (kind.Holds != null) return Fail("its 'items' come with ui.window");
                if (kind.Rows == null) return Fail($"{A(kind)} has no rows");
                given = new ModUiGiven(kind.Rows.Name, v);
                return CheckValue(kind.Rows, v);
            }
            if (kind.Kind == ModUiKind.Flow && !t.Get("nodes").IsNil())
            {
                given = new ModUiGiven("graph", v);
                return CheckValue(kind.Fields.Any("graph"), v);
            }
            given = new ModUiGiven(t, whole: false);
            long walked = 0;
            for (var pair = t.NextKey(DynValue.Nil); pair is { } p && !p.Key.IsNil(); pair = t.NextKey(p.Key))
            {
                walked++;
                var f = p.Key.Type == DataType.String ? kind.Fields.Any(p.Key.String) : null;
                if (f == null) return Fail($"{A(kind)} has no field '{Shown(p.Key.ToPrintString())}'");
                if (f.Type == ModUiFieldType.Items) return Fail("its 'items' come with ui.window");
                if (f.Type == ModUiFieldType.Id) return Fail("its 'id' stays what the spec said");
                if (!CheckValue(f, p.Value)) return false;
            }
            Budget?.Charge(walked);
            return true;
        }

        private static string A(ModUiKindSpec kind) => (kind.Kind == ModUiKind.Image ? "an " : "a ") + kind.Name;

        /// <summary>What the fields must be together, those that were not given being what the item has.</summary>
        private bool CheckGiven(ModUiKindSpec kind, ModItem item, in ModUiGiven given)
        {
            bool rows = kind.Rows != null && !given.Get(kind.Rows).IsNil();
            if (kind.Kind == ModUiKind.Choice && rows && _read == 0) return Fail("'options' needs an option");
            if (kind.Kind == ModUiKind.Table && given.Get("columns", 2) is { Type: DataType.Table } columns && columns.Table.Length == 0)
                return Fail("'columns' needs a column");
            if (kind.Pick != null && !given.Get(kind.Pick).IsNil())
            {
                var v = given.Get(kind.Pick);
                if (NoNumber(v)) return Fail($"{Called(kind.Pick)} must be the id of one of its {kind.Rows.Each.Word}s");
                int count = rows ? _read : item.RowIds.Count;
                bool there = kind.Pick.Type == ModUiFieldType.Selected && v.Type == DataType.Number ? v.Number >= 0 && v.Number < count + 1.0
                    : !rows ? item.RowIds.Contains(TextOf(v))
                    : _elementIds.Contains(TextOf(v)) || kind.Kind == ModUiKind.Tabs && TabByNumber(given.Get(kind.Rows).Table, TextOf(v));
                if (!there) return Fail($"there is no {kind.Rows.Each.Word} '{Shown(TextOf(v))}'");
            }
            return kind.Kind switch
            {
                ModUiKind.Image => CheckImage(given.Get("file", 2)),
                ModUiKind.Number => CheckNumber(given, item),
                _ => true,
            };
        }

        private void Begin(string window, ModUiUnknownFields unknown)
        {
            Clear();
            _set = false;
            Error = null;
            _unknown = unknown;
            _window = window;
            _item = 0;
            _word = _word2 = null;
            _rows = null;
        }

        // ---- the window -----------------------------------------------------------------------------------------------------

        private bool CheckWindow(Table spec)
        {
            if (!CheckFields(spec, ModUiSchema.Window, first: 0)) return false;
            bool bare = On(spec, "bare"), title = HasText(spec.Get("title"));
            var setting = spec.Get("close_setting");
            // a preset turns the [×] on, and the spec may still say no
            bool closable = spec.Get("closable").IsNil() ? !spec.Get("preset").IsNil() : On(spec, "closable");
            if (!setting.IsNil())
            {
                if (!SettingKey(TextOf(setting)))
                    return Fail("'close_setting' must be the key of one of the mod's bool settings (letters, digits, _ and -)");
                if (bare || !title || !closable)
                    return Fail("'close_setting' needs a [×]: a title and closable = true, on a window that is not bare");
            }
            if (On(spec, "resizable"))
            {
                if (bare || !title || (int)NumberOf(spec, ModUiSchema.Window, "follow", -1) >= 0)
                    return Fail("'resizable' needs a title, on a window that is not bare and does not follow a battler");
                if (NumberOf(spec, ModUiSchema.Window, "min_width", 96) > NumberOf(spec, ModUiSchema.Window, "max_width", 1600))
                    return Fail("'min_width' must not be over 'max_width'");
                double tallest = NumberOf(spec, ModUiSchema.Window, "max_height", 0); // 0 is no cap (API 28)
                if (tallest > 0 && NumberOf(spec, ModUiSchema.Window, "min_height", 64) > tallest)
                    return Fail("'min_height' must not be over 'max_height'");
            }
            if (bare && !(spec.Get("on_key").IsNil() && spec.Get("keys").IsNil()))
                return Fail("a bare window has nothing to press, so it takes no 'on_key' or 'keys'");
            var items = spec.Get("items");
            if (items.IsNil()) return true;
            int top = items.Table.Length;
            if (top > ModUiSchema.MaxTopItems)
                return Fail($"{top} items, and a window has {ModUiSchema.MaxTopItems} at most ({ModUiSchema.MaxAllItems} with those in sections, lines and columns)");
            return CheckItems(items.Table, -1, bare);
        }

        /// <summary>The items of a table, and after each what it holds. <see cref="ModUiSchema.MayHold"/> ends the nesting, so a
        /// table that holds itself does too.</summary>
        private bool CheckItems(Table items, int parent, bool bare)
        {
            for (int i = 1, n = items.Length; i <= n; i++)
            {
                if (_items.Count >= ModUiSchema.MaxAllItems)
                {
                    _item = 0;
                    return Fail($"over {ModUiSchema.MaxAllItems} items, those in sections, lines and columns counted");
                }
                _item = _items.Count + 1;
                _itemId = "";
                Budget?.Charge(8);
                var value = items.Get(i);
                if (value.Type != DataType.Table) return Fail("must be a table like { \"text\", \"Hello\" }");
                var t = value.Table;
                var id = t.Get("id");
                if (id.Type == DataType.String && id.String.Length <= ModUiSchema.IdLength) _itemId = id.String; // the message can name it
                var name = t.Get(1);
                if (name.Type != DataType.String) return Fail($"the first value must be its kind ({ModUiSchema.KindNames()})");
                if (!ModUiSchema.TryKind(name.String, out var kind)) return Fail($"there is no kind '{Shown(name.String)}' ({ModUiSchema.KindNames()})");
                if (parent >= 0 && !ModUiSchema.MayHold(_items[parent].Kind, kind.Kind))
                    return Fail($"{ModUiSchema.Of(_items[parent].Kind).Holds}, not a {kind.Name}");
                if (!CheckItem(t, kind, bare)) return false;
                int at = _items.Count;
                if (_itemId.Length > 0)
                {
                    if (_ids.TryGetValue(_itemId, out int other)) return Fail($"the id '{Shown(_itemId)}' is used twice (item #{other} has it)");
                    _ids.Add(_itemId, at + 1);
                }
                _items.Add(new ModUiSpecItem(kind.Kind, _itemId, parent, t, _cut));
                if (kind.Holds == null) continue;
                var children = t.Get("items");
                if (!children.IsNil() && !CheckItems(children.Table, at, bare)) return false;
            }
            return true;
        }

        private bool CheckItem(Table t, ModUiKindSpec kind, bool bare)
        {
            if (kind.NeedsId && t.Get("id").IsNil()) return Fail($"a {kind.Name} needs an id: what it holds is kept by it");
            _rows = kind.Rows;
            _read = _cut = 0;
            if (!CheckFields(t, kind.Fields, first: 1)) return false;
            // a section with no label is a plain group: it has no head to press
            if (bare && kind.Pressed && !(kind.Kind == ModUiKind.Section && !HasText(t.Get(2))))
                return Fail($"a bare window has nothing to press, so it takes no {kind.Name}");
            if (t.Get("id").IsNil() && State(t, kind) is { } state)
                return Fail($"'{state}' needs the item to have an id: what the player changes is kept by it");
            if (kind.Kind == ModUiKind.Choice && _read == 0) return Fail("'options' needs an option");
            if (kind.Pick != null && !CheckPick(t, kind)) return false;
            switch (kind.Kind)
            {
                case ModUiKind.Table:
                    return t.Get(2).Table.Length > 0 || Fail("value 2 (its columns) needs a column");
                case ModUiKind.Image:
                    return CheckImage(t.Get(2));
                case ModUiKind.Number:
                    return CheckNumber(new ModUiGiven(t, whole: true), null);
                default:
                    return true;
            }
        }

        /// <summary>The field of this item that asks for something the player changes too, so the ask rule has to remember it;
        /// null for none. A section with no label has no head, so nobody folds it but its mod.</summary>
        private static string State(Table t, ModUiKindSpec kind)
        {
            if (kind.Pick != null) return t.Get(kind.Pick.Name).IsNil() ? null : kind.Pick.Name;
            return kind.Kind == ModUiKind.Section && HasText(t.Get(2)) && !t.Get("collapsed").IsNil() ? "collapsed" : null;
        }

        /// <summary>The row, tab or option an item says is picked. One that is not there is told, not refused: a mod's rows and
        /// its pick may be a frame apart.</summary>
        private bool CheckPick(Table t, ModUiKindSpec kind)
        {
            var pick = kind.Pick;
            var v = t.Get(pick.Name);
            if (v.IsNil()) return true;
            string word = kind.Rows.Each.Word;
            if (NoNumber(v)) return Fail($"{Called(pick)} must be the id of one of its {word}s"); // as text it would be "nan"
            // a list's row may be named by its number; 0 is none
            bool there = pick.Type == ModUiFieldType.Selected && v.Type == DataType.Number ? v.Number >= 0 && v.Number < _read + 1.0
                : _elementIds.Contains(TextOf(v)) || kind.Kind == ModUiKind.Tabs && TabByNumber(t.Get(kind.Rows.Position).Table, TextOf(v));
            if (!there && _unknown != null && _unknown.First(_window, pick, _itemId, 0))
                _unknown.Tell($"{Where()}: {Called(pick)}: there is no {word} '{Shown(TextOf(v))}'{(_cut > 0 ? $" among the {_read} that are read" : "")}");
            return true;
        }

        /// <summary>A tab without an id has its number as its id (<c>ModHost.ReadTabs</c>), and <c>on_click</c> hands that back.</summary>
        private bool TabByNumber(Table tabs, string id)
        {
            int at = 0;
            foreach (char c in id)
            {
                if (c < '0' || c > '9' || c == '0' && at == 0) return false;
                at = at * 10 + (c - '0');
                if (at > _read) return false;
            }
            return at > 0 && tabs.Get(at).Table.Get("id").IsNil();
        }

        private bool CheckImage(DynValue v)
        {
            string file = TextOf(v);
            string refused = file.Length > 0 ? ImageRefused?.Invoke(file) : null;
            return refused == null || Fail(refused);
        }

        /// <param name="was">The number as it is, for a <c>ui.set</c> that names only some of the fields; null for a whole spec.</param>
        private bool CheckNumber(in ModUiGiven given, ModItem was)
        {
            if (!Finite(given, "value") || !Finite(given, "min") || !Finite(given, "max") || !Finite(given, "step")) return false;
            var step = given.Get("step");
            if (!step.IsNil() && step.Number <= 0) return Fail("'step' must be over 0");
            var min = given.Get("min");
            var max = given.Get("max");
            double least = min.IsNil() ? was?.Min ?? double.NegativeInfinity : min.Number, most = max.IsNil() ? was?.Max ?? double.PositiveInfinity : max.Number;
            // the two may be the same: "1 to the number you own", when the player owns one
            if (least > most) return Fail("'min' must not be over 'max'");
            var slider = given.Get("slider");
            if ((slider.IsNil() ? was != null && was.Slider : slider.Boolean) && (double.IsInfinity(least) || double.IsInfinity(most)))
                return Fail("a slider needs 'min' and 'max'");
            var format = given.Get("format");
            return format.IsNil() || ModUiSchema.NumberFormat(TextOf(format)) || Fail("'format' must hold one number, like \"%d%%\" or \"%.1f\"");
        }

        private bool Finite(in ModUiGiven given, string name)
        {
            var v = given.Get(name);
            return v.Type != DataType.Number || !double.IsInfinity(v.Number) || Fail($"'{name}' must be a finite number");
        }

        // ---- fields -----------------------------------------------------------------------------------------------------------

        /// <summary>The fields of one table. <paramref name="first"/>: the leading places that are not fields (an item's kind).
        /// <paramref name="holder"/>: the field this table is the value of, when the message's place does not say it.</summary>
        private bool CheckFields(Table t, ModUiFields fields, int first, ModUiField holder = null)
        {
            TellStrays(t, fields, first, holder);
            foreach (var f in fields.List)
            {
                var v = f.Position > 0 ? t.Get(f.Position) : t.Get(f.Name);
                if (v.IsNil())
                {
                    if (f.Required) return Fail(Called(f) + " is missing");
                }
                else if (!CheckValue(f, v)) return false;
            }
            return true;
        }

        private bool CheckValue(ModUiField f, DynValue v)
        {
            switch (f.Type)
            {
                case ModUiFieldType.Text:
                    return IsText(v) || Fail(Called(f) + " must be text");
                case ModUiFieldType.Id:
                    return v.Type == DataType.String && v.String.Length >= 1 && v.String.Length <= f.Hi || Fail($"{Called(f)} must be text of 1 to {(int)f.Hi} characters");
                case ModUiFieldType.Number:
                    return v.Type == DataType.Number && !NoNumber(v) || Fail(Called(f) + " must be a number");
                case ModUiFieldType.Flag:
                    return v.Type == DataType.Boolean || Fail(Called(f) + " must be true or false");
                case ModUiFieldType.Function:
                    return IsFunction(v) || Fail(Called(f) + " must be a function");
                case ModUiFieldType.Name:
                    return IsOneOf(f, v) || Fail($"{Called(f)} must be one of {string.Join(", ", f.Names)}");
                case ModUiFieldType.Color:
                    return v.Type == DataType.String && ModColors.TryParse(v.String, out _)
                        || Fail($"{Called(f)} must be #rgb, #rrggbb, #rrggbbaa or one of {ModColors.Names}");
                case ModUiFieldType.Selected:
                    return IsText(v) && !NoNumber(v) || Fail(Called(f) + " must be a row's number or its id");
                case ModUiFieldType.NameOrNames:
                    return CheckNames(f, v);
                case ModUiFieldType.Keys:
                    return CheckKeys(f, v);
            }
            if (v.Type != DataType.Table) return Fail(Called(f) + " must be a table");
            return f.Type switch
            {
                ModUiFieldType.Table => CheckFields(v.Table, f.Inner, first: 0, holder: f),
                ModUiFieldType.Array => CheckArray(f, v.Table),
                _ => CheckPlaces(v.Table, null, f), // items: each is checked after the fields of what holds them
            };
        }

        private bool CheckNames(ModUiField f, DynValue v)
        {
            bool good = IsOneOf(f, v);
            if (!good && v.Type == DataType.Table)
            {
                if (!CheckPlaces(v.Table, null, f)) return false;
                int n = v.Table.Length;
                good = n <= 16;
                for (int i = 1; good && i <= n; i++) good = IsOneOf(f, v.Table.Get(i));
            }
            return good || Fail($"{Called(f)} must be one of {string.Join(", ", f.Names)}, or a table of them");
        }

        private bool CheckKeys(ModUiField f, DynValue v)
        {
            if (v.Type != DataType.Table) return Fail(Called(f) + " must be a table like { Space = fn }");
            _keysHere.Clear();
            long walked = 0;
            for (var pair = v.Table.NextKey(DynValue.Nil); pair is { } p && !p.Key.IsNil(); pair = v.Table.NextKey(p.Key))
            {
                walked++;
                if (p.Key.Type != DataType.String) return Fail(Called(f) + " must be a table like { Space = fn }");
                string name = p.Key.String;
                if (!_keyNames.TryGetValue(name, out int key))
                {
                    var parsed = ModKeys.Parse(name);
                    if (parsed == UnityEngine.InputSystem.Key.None) return Fail($"{Called(f)}: '{Shown(name)}' is not a key name (H, F5, Numpad7, ...)");
                    if (parsed == UnityEngine.InputSystem.Key.Escape) return Fail($"{Called(f)}: Escape is the player's way out, so no window gets it");
                    if (_keyNames.Count >= 256) _keyNames.Clear(); // the same key in many spellings
                    _keyNames.Add(name, key = (int)parsed);
                }
                // Lua sees two names, and one of the two handlers would never run
                if (_keysHere.TryGetValue(key, out string other)) return Fail($"{Called(f)}: '{Shown(other)}' and '{Shown(name)}' are the same key");
                _keysHere.Add(key, name);
                if (!IsFunction(p.Value)) return Fail($"{Called(f)}: {Shown(name)} must be a function");
            }
            Budget?.Charge(walked);
            return true;
        }

        // ---- arrays -----------------------------------------------------------------------------------------------------------

        private bool CheckArray(ModUiField f, Table rows)
        {
            if (!CheckPlaces(rows, null, f)) return false;
            var each = f.Each;
            if (each.OwnIds) _elementIds.Clear();
            int total = rows.Length, n = Math.Min(total, each.Most);
            if (each == ModUiSchema.Column) _columns = n; // they come before the rows
            if (f == _rows) { _read = n; _cut = total - n; }
            if (total > n && FirstCut(each)) _unknown.Tell($"{Where()}: {Called(f)} has {total}, and only the first {n} are read");
            // an edge of a graph that was cut to the host's cap may name a node that is gone
            if (each == ModUiSchema.Node) _graphCut = total > n;
            else if (each == ModUiSchema.Edge) _graphCut |= total > n;
            Budget?.Charge(n * 4L);
            for (int i = 1; i <= n; i++)
            {
                Enter(each.Word, i);
                if (!CheckElement(each, rows.Get(i))) return false;
                Leave();
            }
            return true;
        }

        /// <summary>Whether elements of this sort were cut in this item for the first time.</summary>
        private bool FirstCut(ModUiElement each) => _unknown != null && _unknown.First(_window ?? "", each, _itemId, 0);

        private bool CheckElement(ModUiElement each, DynValue v)
        {
            if (each.Plain && IsText(v))
            {
                if (each == ModUiSchema.Column && !HasWords(v)) return Fail("has no label");
                if (!each.PlainIsId) return true;
                string plain = TextOf(v);
                return plain.Length >= 1 && plain.Length <= ModUiSchema.IdLength ? OwnId(plain)
                    : Fail($"must be text of 1 to {ModUiSchema.IdLength} characters, which is its id too, or a table like {{ id =, label = }}");
            }
            if (each.Fields == null || v.Type != DataType.Table)
                return Fail(each.Fields == null ? "must be text" : each.Plain ? "must be text or a table" : "must be a table");
            var t = v.Table;
            if (each.Cells != null)
            {
                if (!CheckPlaces(t, each.Fields, null) || !CheckNamed(t, each.Fields)) return false;
                int cells = Math.Min(t.Length, each.Cells.Most), drawn = Math.Min(cells, _columns);
                if (t.Length > drawn && drawn > 0 && FirstCut(each.Cells))
                    _unknown.Tell($"{Where()}: has {t.Length} {each.Cells.Word}s, and only the first {(drawn == 1 ? "is" : drawn + " are")} read");
                for (int i = 1; i <= cells; i++)
                {
                    Enter(each.Cells.Word, i);
                    if (!CheckElement(each.Cells, t.Get(i))) return false;
                    Leave();
                }
            }
            else if (!CheckFields(t, each.Fields, first: 0)) return false;
            if (each == ModUiSchema.Column) return HasWords(t.Get("label")) || Fail("has no label");
            if (each == ModUiSchema.Edge) return _graphCut || Joined(t.Get("from")) && Joined(t.Get("to"));
            if (!each.OwnIds) return true;
            var id = t.Get("id");
            return id.IsNil() || OwnId(id.String);
        }

        private bool Joined(DynValue node) => _elementIds.Contains(TextOf(node)) || Fail($"there is no node '{Shown(TextOf(node))}'");

        private bool OwnId(string id) => _elementIds.Add(id) || Fail($"the id '{Shown(id)}' is used twice");

        private bool CheckNamed(Table t, ModUiFields fields)
        {
            foreach (var f in fields.List)
            {
                var v = t.Get(f.Name);
                if (!v.IsNil() && !CheckValue(f, v)) return false;
            }
            return true;
        }

        // ---- what a table has that nobody reads --------------------------------------------------------------------------------

        /// <summary>An array's places: a gap in them is an error (Lua's <c>#</c> stops there, and what follows was lost without
        /// a word); a name among them that is none of <paramref name="named"/>'s is told.</summary>
        private bool CheckPlaces(Table t, ModUiFields named, ModUiField holder)
        {
            int length = t.Length;
            double after = 0;
            long walked = 0;
            for (var pair = t.NextKey(DynValue.Nil); pair is { } p && !p.Key.IsNil(); pair = t.NextKey(p.Key))
            {
                walked++;
                var key = p.Key;
                if (Place(key))
                {
                    if (key.Number > length && (after == 0 || key.Number < after)) after = key.Number;
                }
                else if (key.Type != DataType.String || named?.Named(key.String) == null) TellStray(key, (object)holder ?? named, holder);
            }
            Budget?.Charge(walked);
            if (after == 0) return true;
            string called = holder != null ? Called(holder) + " " : "";
            return Fail($"{called}has nothing at {length + 1} but something at {after.ToString(CultureInfo.InvariantCulture)}: what follows a nil is lost");
        }

        private void TellStrays(Table t, ModUiFields fields, int first, ModUiField holder)
        {
            long walked = 0;
            for (var pair = t.NextKey(DynValue.Nil); pair is { } p && !p.Key.IsNil(); pair = t.NextKey(p.Key))
            {
                walked++;
                var key = p.Key;
                if (key.Type == DataType.String ? fields.Named(key.String) != null
                    : Place(key) && (key.Number <= first || key.Number < 100 && fields.HasPosition((int)key.Number))) continue;
                TellStray(key, fields, holder);
            }
            Budget?.Charge(walked);
        }

        private static bool Place(DynValue key) => key.Type == DataType.Number && key.Number >= 1 && key.Number == Math.Floor(key.Number);

        private void TellStray(DynValue key, object scope, ModUiField holder)
        {
            if (_unknown == null) return;
            string name = key.Type == DataType.String ? key.String : key.Type == DataType.Number ? null : key.Type.ToString();
            double number = name == null ? key.Number : 0;
            if (!_unknown.First(_window ?? "", scope, name, number)) return;
            _unknown.Tell($"{Where()}: unknown field '{Shown(name ?? number.ToString(CultureInfo.InvariantCulture))}'{(holder != null ? " in " + Called(holder) : "")}");
        }

        // ---- messages ----------------------------------------------------------------------------------------------------------

        private void Enter(string word, int index)
        {
            if (_word == null) { _word = word; _index = index; }
            else { _word2 = word; _index2 = index; }
        }

        private void Leave()
        {
            if (_word2 != null) _word2 = null;
            else _word = null;
        }

        private bool Fail(string why)
        {
            Error = Where() + ": " + why;
            return false;
        }

        private string Where()
        {
            if (_window == null) return "ffxu.ui.confirm";
            var b = new StringBuilder("window '").Append(Shown(_window, ModUiSchema.IdLength)).Append('\'');
            if (_item > 0)
            {
                b.Append(", item ");
                if (_itemId.Length > 0) b.Append('\'').Append(Shown(_itemId, ModUiSchema.IdLength)).Append("' (#").Append(_item).Append(')');
                else b.Append('#').Append(_item);
            }
            if (_word != null) b.Append(", ").Append(_word).Append(' ').Append(_index);
            if (_word2 != null) b.Append(", ").Append(_word2).Append(' ').Append(_index2);
            return b.ToString();
        }

        private string Called(ModUiField f) => f.Position > 0 && !_set ? $"value {f.Position} (its {f.Name})" : $"'{f.Name}'";

        /// <summary>A mod's own words in a message: one line of it, and not much.</summary>
        private static string Shown(string s, int most = 40)
        {
            var b = new StringBuilder(Math.Min(s.Length, most) + 1);
            for (int i = 0; i < s.Length && i < most; i++) b.Append(char.IsControl(s[i]) ? ' ' : s[i]);
            if (s.Length > most)
            {
                if (char.IsHighSurrogate(b[b.Length - 1])) b.Length--;
                b.Append('…');
            }
            return b.ToString();
        }

        // ---- values --------------------------------------------------------------------------------------------------------------

        private static bool IsText(DynValue v) => v.Type == DataType.String || v.Type == DataType.Number;
        /// <summary>0/0: a number to Lua, and none to anybody else.</summary>
        private static bool NoNumber(DynValue v) => v.Type == DataType.Number && double.IsNaN(v.Number);
        private static bool IsFunction(DynValue v) => v.Type == DataType.Function || v.Type == DataType.ClrFunction;
        private static string TextOf(DynValue v) => v.Type == DataType.String ? v.String : v.IsNil() ? "" : v.ToPrintString();
        /// <summary>Asked of every spec, so a number is not made a text for it.</summary>
        private static bool HasText(DynValue v) => v.Type == DataType.Number || v.Type == DataType.String && v.String.Length > 0;
        private static bool HasWords(DynValue v) => v.Type == DataType.Number || v.Type == DataType.String && !string.IsNullOrWhiteSpace(v.String);
        private static bool On(Table t, string name) { var v = t.Get(name); return v.Type == DataType.Boolean && v.Boolean; }

        private static double NumberOf(Table t, ModUiFields fields, string name, double none)
        {
            var v = t.Get(name);
            return v.Type == DataType.Number ? fields.Named(name).Clamp(v.Number) : none;
        }

        private static bool IsOneOf(ModUiField f, DynValue v)
        {
            if (v.Type != DataType.String) return false;
            foreach (string name in f.Names) if (string.Equals(name, v.String, StringComparison.Ordinal)) return true;
            return false;
        }

        private static bool SettingKey(string s)
        {
            if (s.Length == 0 || s.Length > ModUiSchema.IdLength) return false;
            foreach (char c in s)
                if (!(c >= 'a' && c <= 'z' || c >= 'A' && c <= 'Z' || c >= '0' && c <= '9' || c == '_' || c == '-')) return false;
            return true;
        }
    }

    /// <summary>
    /// The ask rule, for one value both the mod and the player change (a checkbox, a picked row, a fold). The field in a spec
    /// is an ask, and only an ask that differs from the last one counts:
    /// <list type="bullet">
    /// <item>the same ask again leaves the player's change alone (<see cref="Ask"/>);</item>
    /// <item>a new ask wins, and so does <c>ui.set</c>, always (<see cref="Set"/>);</item>
    /// <item>a spec without the field asks nothing: the host does not call <see cref="Ask"/>, and what is there stays.</item>
    /// </list>
    /// So repeating the old value in a spec does not undo an edit; <c>ui.set</c> with it does. Kept by the item's id, and
    /// dropped with it. Each method answers whether what is drawn changed.
    /// </summary>
    public sealed class ModUiAskState<T>
    {
        private T _asked;
        private bool _hasAsked;

        /// <summary>What is shown.</summary>
        public T Value { get; private set; }

        /// <param name="none">What the kind shows when nobody has said anything.</param>
        public ModUiAskState(T none) { Value = none; }

        /// <summary>A spec with the field.</summary>
        public bool Ask(T value)
        {
            if (_hasAsked && EqualityComparer<T>.Default.Equals(value, _asked)) return false;
            _hasAsked = true;
            _asked = value;
            return Take(value);
        }

        /// <summary><c>ui.set</c>. It is no ask: the spec's last one stays the one a next is compared with.</summary>
        public bool Set(T value) => Take(value);

        /// <summary>The player's own change. False when it is what was there: then no <c>on_change</c> runs.</summary>
        public bool Player(T value) => Take(value);

        private bool Take(T value)
        {
            if (EqualityComparer<T>.Default.Equals(value, Value)) return false;
            Value = value;
            return true;
        }
    }
}
