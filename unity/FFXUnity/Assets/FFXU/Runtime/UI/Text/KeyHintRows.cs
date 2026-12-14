// FFXU (lane B361, swim-hint): a game text that names keys, as rows of a key badge and the words after it.
using System.Collections.Generic;
using System.Text;

namespace FFXU.Runtime.UI.Text
{
    /// <summary>
    /// A key hint: a short game text whose every line is one button icon (<c>{0b:c}</c>, <see cref="ButtonCodes"/>)
    /// and the words after it, as Baaj's swim hint (Square: Surface, Cross: Dive). Lane B361: the owner found its
    /// keys drawn as marked-up letters and its lines not aligned, so such a window is drawn as one left-aligned
    /// block, each line a key badge (<see cref="ButtonGlyphs"/>: the player's bindings and pad) and its words.
    /// </summary>
    internal sealed class KeyHintRows
    {
        /// <summary>The most a hint has: lines, and characters of words on a line (more is a message).</summary>
        internal const int MaxLines = 6;
        internal const int MaxLineChars = 48;

        /// <summary>A line: the code of its button icon, and the words after it (trimmed).</summary>
        internal readonly struct Line
        {
            internal readonly byte Code;
            internal readonly string Words;
            internal Line(byte code, string words) { Code = code; Words = words; }
        }

        internal readonly Line[] Lines;
        internal int Count => Lines.Length;
        internal Line this[int line] => Lines[line];

        private KeyHintRows(List<Line> lines) => Lines = lines.ToArray();

        /// <summary>
        /// The key hint in <paramref name="raw"/>, or null: every non-empty line must begin with a button icon
        /// FFXU knows and hold nothing but words after it (blank lines are skipped), and there must be no other
        /// code (another colour, a pen, a pause): a sentence with a key in it stays the text it is.
        /// </summary>
        internal static KeyHintRows Parse(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return null;
            var lines = new List<Line>();
            var words = new StringBuilder();
            byte code = 0;
            bool keyed = false, bad = false, touched = false;
            int n = raw.Length;
            for (int i = 0; i <= n; i++)
            {
                char c = i < n ? raw[i] : '\n';
                if (c == '{')
                {
                    int close = raw.IndexOf('}', i + 1);
                    if (close < 0) { bad = true; break; }
                    if (Ignorable(raw, i + 1, close)) { i = close; continue; }
                    keyed = KeyToken(raw, i + 1, close, out code);
                    if (!keyed || touched) bad = true;
                    touched = true;
                    i = close;
                    continue;
                }
                if (c == '\n')
                {
                    if (touched)
                    {
                        if (!keyed || words.Length > MaxLineChars || lines.Count == MaxLines) bad = true;
                        else lines.Add(new Line(code, words.ToString().TrimEnd()));
                    }
                    words.Clear();
                    keyed = false;
                    touched = false;
                    continue;
                }
                if (c == ' ' || c == '\t')
                {
                    if (words.Length > 0) words.Append(c);
                    continue;
                }
                touched = true;
                if (!keyed) bad = true;
                words.Append(c);
            }
            return bad || lines.Count == 0 ? null : new KeyHintRows(lines);
        }

        /// <summary>Whether the token between <paramref name="from"/> and <paramref name="close"/> is a key.</summary>
        private static bool KeyToken(string raw, int from, int close, out byte code)
        {
            code = 0;
            if (close - from != 5 || raw[from] != '0' || raw[from + 1] != 'b' || raw[from + 2] != ':') return false;
            int hi = Hex(raw[from + 3]), lo = Hex(raw[from + 4]);
            if (hi < 0 || lo < 0) return false;
            code = (byte)(hi * 16 + lo);
            return ButtonCodes.Button(code) != null || code >= '@' && code <= 'O';
        }

        /// <summary>
        /// A code that says nothing for the words and leaves them as they are: one the text draws nothing for
        /// (<c>09</c>; Baaj's swim hint opens with <c>{09:30}</c>) and a colour code back to the default
        /// (<c>0a:x0</c>, <c>0a:x1</c>; it ends its lines with <c>{0a:41}</c>).
        /// </summary>
        private static bool Ignorable(string raw, int from, int close)
        {
            if (close - from != 5 || raw[from] != '0' || raw[from + 2] != ':') return false;
            int code = Hex(raw[from + 1]), low = Hex(raw[close - 1]);
            return code == 9 || code == 10 && (low == 0 || low == 1);
        }

        private static int Hex(char c) => c >= '0' && c <= '9' ? c - '0'
            : c >= 'a' && c <= 'f' ? c - 'a' + 10 : c >= 'A' && c <= 'F' ? c - 'A' + 10 : -1;

        /// <summary>Line <paramref name="line"/>'s badge: its button on <paramref name="device"/>.</summary>
        internal string Label(int line, UserSettings prefs, PromptDevice device) =>
            ButtonCodes.Label(Lines[line].Code, prefs, device);

        /// <summary>The line as plain text: the badge in brackets, then its words ("<c>[Z]: Surface</c>").</summary>
        internal string Plain(int line, UserSettings prefs, PromptDevice device) =>
            "[" + Label(line, prefs, device) + "]" + Lines[line].Words;
    }
}
