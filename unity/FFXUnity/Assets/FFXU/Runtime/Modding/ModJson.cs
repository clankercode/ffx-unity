// FFXU (lane B596, mp-bytes): JSON for ffxu.json. A small strict reader and writer of Lua values.
//
// Not Newtonsoft, which the editors' own calls use: its reader takes more than JSON (comments, single quotes, bare
// names, NaN, trailing commas), so a mod would accept a peer's text that another client refuses. Not ffxu.store's
// either: its files carry the key's type in the key ("s:name").
using System;
using System.Globalization;
using System.Text;
using MoonSharp.Interpreter;

namespace FFXU.Modding
{
    /// <summary>JSON text to and from Lua values. Neither way throws for what the text or the value holds.</summary>
    public static class ModJson
    {
        /// <summary>The most characters of text, and how deep tables may nest (a plain value is 0, {} is 1).</summary>
        public const int MaxText = 64 << 10, MaxDepth = 8;

        /// <summary>The name in the script's registry of the metatable that marks a table as a list (<c>ffxu.json.list</c>).
        /// Lua can't tell an empty list from an empty object; JSON readers can.</summary>
        private const string ListMark = "ffxu.json.list";

        private static Table ListMeta(Script script)
        {
            var meta = script.Registry.Get(ListMark);
            if (meta.Type == DataType.Table) return meta.Table;
            var made = new Table(script);
            script.Registry.Set(ListMark, DynValue.NewTable(made));
            return made;
        }

        /// <summary>Marks a table as a list: without entries it is written <c>[]</c>, not <c>{}</c>. False when it has
        /// another metatable (a read-only view, a mod's own class), which is left alone.</summary>
        public static bool MarkList(Table t, Script script)
        {
            var mark = ListMeta(script);
            if (t.MetaTable != null && !ReferenceEquals(t.MetaTable, mark)) return false;
            t.MetaTable = mark;
            return true;
        }

        private static bool IsMarked(Table t) => t.MetaTable != null && ReferenceEquals(t.MetaTable, ListMeta(t.OwnerScript));

        /// <summary>The data behind one of FFXU's own read-only views (the metatable its prelude makes says so), or the table
        /// itself. A mod's own object is written as it is, whatever its class and its lock are.</summary>
        private static Table Behind(Table t) =>
            t.MetaTable is Table meta && meta.RawGet(ModHost.ViewMark) != null && meta.RawGet("__index") is { Type: DataType.Table } data
                ? data.Table : t;

        private sealed class Refusal : Exception { public Refusal(string why) : base(why) { } }

        /// <summary>
        /// The value as JSON, or null with <paramref name="why"/>. <paramref name="charge"/> is told of the table entries
        /// looked at, so a wide table is the mod's own cost, and of the text written, whether it was refused or not.
        /// </summary>
        public static string Encode(DynValue value, Action<int> charge, out string why)
        {
            var b = new StringBuilder();
            why = null;
            try { Write(b, value, 0, charge); }
            catch (Refusal r) { why = r.Message; }
            charge(b.Length >> 2);
            return why == null ? b.ToString() : null;
        }

        private static void Write(StringBuilder b, DynValue v, int depth, Action<int> charge)
        {
            switch (v.Type)
            {
                case DataType.Nil:
                case DataType.Void: b.Append("null"); break;
                case DataType.Boolean: b.Append(v.Boolean ? "true" : "false"); break;
                case DataType.Number: WriteNumber(b, v.Number); break;
                case DataType.String: WriteText(b, v.String); break;
                case DataType.Table: WriteTable(b, Behind(v.Table), depth + 1, charge); break;
                default: throw new Refusal("a " + v.Type.ToLuaTypeString() + " has no JSON");
            }
            if (b.Length > MaxText) throw new Refusal("over 64 KiB");
        }

        private static void WriteTable(StringBuilder b, Table t, int depth, Action<int> charge)
        {
            if (depth > MaxDepth) throw new Refusal("tables nest deeper than 8 (or hold themselves)");
            int length = t.Length, named = 0, seen = 0;
            foreach (var pair in t.Pairs)
            {
                if ((++seen & 63) == 0) charge(64);
                if (pair.Value.IsNil()) continue; // a removed entry
                if (pair.Key.Type == DataType.String) named++;
                else if (pair.Key.Type != DataType.Number || !(pair.Key.Number >= 1 && pair.Key.Number <= length)
                    || pair.Key.Number != Math.Floor(pair.Key.Number))
                    throw new Refusal("a table's keys must be 1 to n without a gap, or all text");
            }
            charge(seen & 63);
            if (length > 0 && named > 0) throw new Refusal("a table is a list or has names, not both");
            if (length > 0 || named == 0 && IsMarked(t))
            {
                b.Append('[');
                for (int i = 1; i <= length; i++)
                {
                    if (i > 1) b.Append(',');
                    Write(b, t.Get(i), depth, charge);
                }
                b.Append(']');
                return;
            }
            b.Append('{');
            bool first = true;
            foreach (var pair in t.Pairs)
            {
                if (pair.Value.IsNil()) continue;
                if (!first) b.Append(',');
                first = false;
                WriteText(b, pair.Key.String);
                b.Append(':');
                Write(b, pair.Value, depth, charge);
            }
            b.Append('}');
        }

        private static void WriteNumber(StringBuilder b, double n)
        {
            if (double.IsNaN(n) || double.IsInfinity(n)) throw new Refusal("NaN and infinity have no JSON");
            // a whole number without a point or an exponent, as every reader takes an integer
            if (n == Math.Floor(n) && Math.Abs(n) <= 9007199254740992.0) b.Append(((long)n).ToString(CultureInfo.InvariantCulture));
            else
            {
                string text = n.ToString("R", CultureInfo.InvariantCulture);
                // Mono's "R" drops a digit too many for a few numbers in a million
                bool exact = double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double back) && back == n;
                b.Append(exact ? text : n.ToString("G17", CultureInfo.InvariantCulture));
            }
        }

        private static void WriteText(StringBuilder b, string s)
        {
            if (s.Length > MaxText) throw new Refusal("over 64 KiB");
            b.Append('"');
            for (int i = 0; i < s.Length; i++)
            {
                if (b.Length > MaxText) throw new Refusal("over 64 KiB"); // escapes grow it to six times s
                char c = s[i];
                if (c == '"' || c == '\\') b.Append('\\').Append(c);
                else if (c == '\n') b.Append("\\n");
                else if (c == '\t') b.Append("\\t");
                else if (c == '\r') b.Append("\\r");
                else if (char.IsHighSurrogate(c) && i + 1 < s.Length && char.IsLowSurrogate(s[i + 1])) b.Append(c).Append(s[++i]);
                // half a surrogate pair has no UTF-8: escaped, the text is still valid once it is encoded
                else if (c < 0x20 || c == 0x7f || char.IsSurrogate(c)) b.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                else b.Append(c);
            }
            b.Append('"');
        }

        public static DynValue Decode(string text, Script script, out string why) => Decode(text, script, null, out why);

        /// <summary>The text's value, or null with <paramref name="why"/>, which says where. A JSON null is nil: an object's
        /// key is absent, a list has a gap. <paramref name="charge"/> is told of the values as they are read, since many
        /// small ones cost more than their characters.</summary>
        public static DynValue Decode(string text, Script script, Action<int> charge, out string why)
        {
            why = "over 64 KiB";
            if (text.Length > MaxText) return null;
            var r = new Reader(text, script, charge);
            try
            {
                var v = r.Value(0);
                r.End();
                charge?.Invoke(r.Values & 63);
                why = null;
                return v;
            }
            catch (Refusal e) { why = e.Message + " at character " + (r.At + 1).ToString(CultureInfo.InvariantCulture); return null; }
        }

        private sealed class Reader
        {
            private readonly string _s;
            private readonly Script _script;
            private readonly Action<int> _charge;
            public int At, Values;

            public Reader(string s, Script script, Action<int> charge) { _s = s; _script = script; _charge = charge; }

            private char Next => At < _s.Length ? _s[At] : '\0';

            private void Space()
            {
                while (At < _s.Length && (_s[At] == ' ' || _s[At] == '\n' || _s[At] == '\r' || _s[At] == '\t')) At++;
            }

            public void End()
            {
                Space();
                if (At != _s.Length) throw new Refusal("text after the value");
            }

            private bool Eat(char c)
            {
                Space();
                if (At >= _s.Length || _s[At] != c) return false;
                At++;
                return true;
            }

            private bool Word(string w)
            {
                if (string.CompareOrdinal(_s, At, w, 0, w.Length) != 0) return false;
                At += w.Length;
                return true;
            }

            public DynValue Value(int depth)
            {
                if ((++Values & 63) == 0) _charge?.Invoke(64);
                Space();
                char c = Next;
                if (c == '"') return DynValue.NewString(Text());
                if (c == '-' || c >= '0' && c <= '9') return DynValue.NewNumber(Number());
                if (c == '{' || c == '[')
                {
                    if (depth >= MaxDepth) throw new Refusal("nested deeper than 8");
                    At++;
                    return DynValue.NewTable(c == '{' ? Object(depth + 1) : List(depth + 1));
                }
                if (Word("true")) return DynValue.True;
                if (Word("false")) return DynValue.False;
                if (Word("null")) return DynValue.Nil;
                throw new Refusal("a value is missing");
            }

            private Table Object(int depth)
            {
                var t = new Table(_script);
                if (Eat('}')) return t;
                do
                {
                    Space();
                    if (Next != '"') throw new Refusal("a name in quotes is missing");
                    string key = Text();
                    if (!Eat(':')) throw new Refusal("':' is missing");
                    t.Set(key, Value(depth)); // a name said twice: the last one counts
                } while (Eat(','));
                if (!Eat('}')) throw new Refusal("',' or '}' is missing");
                return t;
            }

            private Table List(int depth)
            {
                var t = new Table(_script);
                MarkList(t, _script); // so that it is written back as a list, empty or emptied later
                if (Eat(']')) return t;
                int i = 0;
                do t.Set(++i, Value(depth)); while (Eat(','));
                if (!Eat(']')) throw new Refusal("',' or ']' is missing");
                return t;
            }

            private bool Digits()
            {
                int from = At;
                while (Next >= '0' && Next <= '9') At++;
                return At > from;
            }

            private double Number()
            {
                int from = At;
                if (Next == '-') At++;
                if (Next == '0') At++; // no leading zeros: "01" ends here, and the 1 is refused after it
                else if (!Digits()) throw new Refusal("a digit is missing");
                if (Next == '.')
                {
                    At++;
                    if (!Digits()) throw new Refusal("a digit is missing");
                }
                if (Next == 'e' || Next == 'E')
                {
                    At++;
                    if (Next == '+' || Next == '-') At++;
                    if (!Digits()) throw new Refusal("a digit is missing");
                }
                if (double.TryParse(_s.Substring(from, At - from), NumberStyles.Float, CultureInfo.InvariantCulture, out double n)
                    && !double.IsInfinity(n)) return n;
                throw new Refusal("the number is too large");
            }

            private string Text()
            {
                int from = ++At;
                while (Next >= 0x20 && Next != '"' && Next != '\\') At++;
                if (Next == '"') return _s.Substring(from, At++ - from); // nothing escaped: most text
                var b = new StringBuilder(_s, from, At - from, 256);
                while (true)
                {
                    if (At >= _s.Length) throw new Refusal("the text is not closed");
                    char c = _s[At];
                    if (c < 0x20) throw new Refusal("a control character in text");
                    At++;
                    if (c == '"') return b.ToString();
                    if (c != '\\') { b.Append(c); continue; }
                    switch (Next)
                    {
                        case '"': case '\\': case '/': b.Append(Next); break;
                        case 'b': b.Append('\b'); break;
                        case 'f': b.Append('\f'); break;
                        case 'n': b.Append('\n'); break;
                        case 'r': b.Append('\r'); break;
                        case 't': b.Append('\t'); break;
                        case 'u':
                            int code = 0;
                            for (int i = 0; i < 4; i++)
                            {
                                At++;
                                int digit = ModBytes.HexDigit(Next);
                                if (digit < 0) throw new Refusal("four hex digits are missing");
                                code = code << 4 | digit;
                            }
                            b.Append((char)code);
                            break;
                        default: throw new Refusal("an unknown escape");
                    }
                    At++;
                }
            }
        }
    }
}
