// FFXU (lane B62, lua-mods): the part of TOML that mod.toml and settings.toml use.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace FFXU.Modding
{
    /// <summary>
    /// A small TOML reader for mod.toml and settings.toml: comments, <c>key = value</c> (bare, quoted and dotted keys),
    /// <c>[table]</c> headers, basic and literal strings on one line, integers, floats, booleans and arrays (which may run
    /// over several lines). Not supported (an error names the line): multi-line strings, inline tables, arrays of tables,
    /// dates. A table is a <see cref="Dictionary{TKey,TValue}"/> of string to value; a value is a string, a long, a
    /// double, a bool, a <see cref="List{T}"/> of values or a table.
    /// </summary>
    public static class MiniToml
    {
        public sealed class ParseError : Exception
        {
            public readonly int Line;
            public ParseError(int line, string message) : base($"line {line}: {message}") { Line = line; }
        }

        public static Dictionary<string, object> Parse(string text)
        {
            var r = new Reader(text ?? "");
            var root = new Dictionary<string, object>(StringComparer.Ordinal);
            var table = root;
            var headers = new HashSet<string>(StringComparer.Ordinal);
            while (true)
            {
                r.SkipBlankLines();
                if (r.End) break;
                int line = r.Line; // the statement's line, for errors found after its end
                if (r.Peek == '[')
                {
                    r.Next();
                    if (r.Peek == '[') throw r.Error("arrays of tables ([[...]]) are not supported");
                    r.SkipSpace();
                    var path = r.Keys();
                    r.SkipSpace();
                    if (r.Peek != ']') throw r.Error("expected ] after the table name");
                    r.Next();
                    r.EndOfLine();
                    string joined = string.Join(".", path);
                    if (!headers.Add(joined)) throw new ParseError(line, $"table [{joined}] is defined twice");
                    table = Descend(root, path, r);
                    continue;
                }
                var keys = r.Keys();
                r.SkipSpace();
                if (r.Peek != '=') throw r.Error("expected = after the key");
                r.Next();
                r.SkipSpace();
                object value = r.Value();
                r.EndOfLine();
                var into = keys.Count == 1 ? table : Descend(table, keys.GetRange(0, keys.Count - 1), r);
                string key = keys[keys.Count - 1];
                if (into.ContainsKey(key)) throw new ParseError(line, $"'{key}' is defined twice");
                into[key] = value;
            }
            return root;
        }

        private static Dictionary<string, object> Descend(Dictionary<string, object> from, List<string> path, Reader r)
        {
            var t = from;
            foreach (var part in path)
            {
                if (!t.TryGetValue(part, out var next))
                {
                    var made = new Dictionary<string, object>(StringComparer.Ordinal);
                    t[part] = made;
                    t = made;
                }
                else if (next is Dictionary<string, object> existing) t = existing;
                else throw r.Error($"'{part}' is a value, not a table");
            }
            return t;
        }

        private sealed class Reader
        {
            private readonly string _s;
            private int _i, _line = 1;
            internal Reader(string s) { _s = s; }
            internal bool End => _i >= _s.Length;
            internal int Line => _line;
            internal char Peek => _i < _s.Length ? _s[_i] : '\0';
            internal void Next() { if (_i < _s.Length && _s[_i] == '\n') _line++; _i++; }
            internal ParseError Error(string message) => new ParseError(_line, message);

            internal void SkipSpace() { while (!End && (Peek == ' ' || Peek == '\t')) Next(); }

            private void SkipComment() { if (Peek == '#') while (!End && Peek != '\n') Next(); }

            /// <summary>Blank lines and comment lines (between statements, and inside arrays).</summary>
            internal void SkipBlankLines()
            {
                while (!End)
                {
                    SkipSpace();
                    SkipComment();
                    if (Peek == '\r') Next();
                    if (Peek == '\n') { Next(); continue; }
                    break;
                }
            }

            internal void EndOfLine()
            {
                SkipSpace();
                SkipComment();
                if (Peek == '\r') Next();
                if (End) return;
                if (Peek != '\n') throw Error($"unexpected '{Peek}' after the value");
                Next();
            }

            internal List<string> Keys()
            {
                var keys = new List<string> { Key() };
                while (true)
                {
                    SkipSpace();
                    if (Peek != '.') return keys;
                    Next();
                    SkipSpace();
                    keys.Add(Key());
                }
            }

            private string Key()
            {
                if (Peek == '"') return BasicString();
                if (Peek == '\'') return LiteralString();
                int start = _i;
                while (!End && (char.IsLetterOrDigit(Peek) && Peek < 128 || Peek == '_' || Peek == '-')) Next();
                if (_i == start) throw Error(End || Peek == '\n' ? "expected a key" : $"unexpected '{Peek}' in a key");
                return _s.Substring(start, _i - start);
            }

            internal object Value()
            {
                char c = Peek;
                if (c == '"') { if (Ahead("\"\"\"")) throw Error("multi-line strings are not supported"); return BasicString(); }
                if (c == '\'') { if (Ahead("'''")) throw Error("multi-line strings are not supported"); return LiteralString(); }
                if (c == '[') return Array();
                if (c == '{') throw Error("inline tables ({ ... }) are not supported: use a [table]");
                if (Ahead("true")) { _i += 4; return true; }
                if (Ahead("false")) { _i += 5; return false; }
                return Number();
            }

            private bool Ahead(string word) => string.CompareOrdinal(_s, _i, word, 0, word.Length) == 0;

            private List<object> Array()
            {
                Next(); // [
                var list = new List<object>();
                while (true)
                {
                    SkipBlankLines();
                    if (End) throw Error("the array is not closed with ]");
                    if (Peek == ']') { Next(); return list; }
                    list.Add(Value());
                    SkipBlankLines();
                    if (Peek == ',') { Next(); continue; }
                    if (Peek == ']') { Next(); return list; }
                    throw Error(End ? "the array is not closed with ]" : $"expected , or ] in the array, not '{Peek}'");
                }
            }

            private string BasicString()
            {
                Next(); // "
                var b = new StringBuilder();
                while (true)
                {
                    if (End || Peek == '\n') throw Error("the string is not closed with \"");
                    char c = Peek; Next();
                    if (c == '"') return b.ToString();
                    if (c != '\\') { b.Append(c); continue; }
                    if (End) throw Error("the string is not closed with \"");
                    char e = Peek; Next();
                    switch (e)
                    {
                        case 'n': b.Append('\n'); break;
                        case 't': b.Append('\t'); break;
                        case 'r': b.Append('\r'); break;
                        case 'b': b.Append('\b'); break;
                        case 'f': b.Append('\f'); break;
                        case '"': b.Append('"'); break;
                        case '\\': b.Append('\\'); break;
                        case 'u': b.Append(Unicode(4)); break;
                        case 'U': b.Append(Unicode(8)); break;
                        default: throw Error($"unknown escape \\{e}");
                    }
                }
            }

            private string Unicode(int digits)
            {
                if (_i + digits > _s.Length || !int.TryParse(_s.Substring(_i, digits), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int code)
                    || code < 0 || code > 0x10ffff || code >= 0xd800 && code <= 0xdfff)
                    throw Error("bad \\u escape");
                _i += digits;
                return char.ConvertFromUtf32(code);
            }

            private string LiteralString()
            {
                Next(); // '
                int start = _i;
                while (!End && Peek != '\'' && Peek != '\n') Next();
                if (Peek != '\'') throw Error("the string is not closed with '");
                string s = _s.Substring(start, _i - start);
                Next();
                return s;
            }

            private object Number()
            {
                int start = _i;
                while (!End && "+-0123456789._eE".IndexOf(Peek) >= 0) Next();
                string raw = _s.Substring(start, _i - start);
                if (raw.Length == 0) throw Error(End || Peek == '\n' ? "expected a value" : $"unexpected '{Peek}': strings need quotes");
                if (raw.Contains("__") || raw.StartsWith("_") || raw.EndsWith("_")) throw Error($"bad number '{raw}'");
                string clean = raw.Replace("_", "");
                bool isFloat = clean.IndexOfAny(new[] { '.', 'e', 'E' }) >= 0;
                if (!isFloat && long.TryParse(clean, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long whole)) return whole;
                if (isFloat && double.TryParse(clean, NumberStyles.Float, CultureInfo.InvariantCulture, out double real)
                    && !double.IsInfinity(real) && !double.IsNaN(real)) return real;
                throw Error($"'{raw}' is not a value (strings need quotes)");
            }
        }
    }
}
