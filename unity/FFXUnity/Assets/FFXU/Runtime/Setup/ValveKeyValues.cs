#nullable enable
using System;
using System.Collections.Generic;
using System.Text;

namespace FFXU.Runtime.Setup
{
    // Steam's textual KeyValues: nested ordered pairs, quoted/bare tokens and // comments.
    internal sealed class ValveKeyValues
    {
        internal string? Text { get; }
        internal IReadOnlyList<KeyValuePair<string, ValveKeyValues>>? Children { get; }
        private ValveKeyValues(string text) => Text = text;
        private ValveKeyValues(IReadOnlyList<KeyValuePair<string, ValveKeyValues>> children) => Children = children;
        internal ValveKeyValues? Child(string key)
        {
            if (Children != null)
                foreach (var item in Children)
                    if (key.Equals(item.Key, StringComparison.OrdinalIgnoreCase)) return item.Value;
            return null;
        }

        internal static ValveKeyValues? Parse(string text)
        {
            try { return new Reader(text).Object(0); }
            catch (FormatException) { return null; }
        }

        private sealed class Reader
        {
            private readonly string _text;
            private int _pos;
            internal Reader(string text) => _text = text;
            private char Peek => _pos < _text.Length ? _text[_pos] : '\0';
            private void Skip()
            {
                while (_pos < _text.Length)
                {
                    if (char.IsWhiteSpace(Peek) || Peek == '\uFEFF') { _pos++; continue; }
                    if (Peek != '/' || _pos + 1 >= _text.Length || _text[_pos + 1] != '/') return;
                    while (_pos < _text.Length && Peek != '\n') _pos++;
                }
            }

            internal ValveKeyValues Object(int depth)
            {
                if (depth > 32) throw new FormatException();
                var pairs = new List<KeyValuePair<string, ValveKeyValues>>();
                while (true)
                {
                    Skip();
                    if (depth == 0 && _pos == _text.Length) return new ValveKeyValues(pairs);
                    if (depth > 0 && Peek == '}') { _pos++; return new ValveKeyValues(pairs); }
                    var key = Token();
                    Skip();
                    ValveKeyValues value;
                    if (Peek == '{') { _pos++; value = Object(depth + 1); }
                    else value = new ValveKeyValues(Token());
                    pairs.Add(new KeyValuePair<string, ValveKeyValues>(key, value));
                }
            }

            private string Token()
            {
                if (Peek == '"')
                {
                    _pos++;
                    var value = new StringBuilder();
                    while (_pos < _text.Length)
                    {
                        var c = _text[_pos++];
                        if (c == '"') return value.ToString();
                        if (c == '\\' && Peek is '\\' or '"') c = _text[_pos++];
                        value.Append(c);
                    }
                    throw new FormatException();
                }
                var start = _pos;
                while (_pos < _text.Length && !char.IsWhiteSpace(Peek) && Peek is not ('{' or '}' or '"')) _pos++;
                if (start == _pos) throw new FormatException();
                return _text.Substring(start, _pos - start);
            }
        }
    }
}
