// FFXU (lane B424, battle-ui-small): context-based opening-quote rule matching native message_text::display (lane B16b).
// The Western FFX charset table stores U+201D (”) in the straight double-quote slot (0x0c) for both ends of a quotation.
// Native display decoding turns 0x0c at decode time; this helper applies the same context rule across every C# text path.
#nullable enable

namespace FFXU.Runtime.UI.Text
{
    public static class QuoteRules
    {
        public const char OpeningDoubleQuote = '\u201C';
        public const char ClosingDoubleQuote = '\u201D';

        /// <summary>
        /// Whether a Western table double quote (U+201D) immediately after <paramref name="ch"/> opens a quotation:
        /// after whitespace, an opening bracket/quote, or Spanish <c>¿</c>/<c>¡</c>.
        /// Matches <c>message_text::opens_after</c> in <c>native/ffx-unity-core/src/message_text.rs</c>.
        /// </summary>
        public static bool OpensAfter(char ch) =>
            char.IsWhiteSpace(ch)
            || ch == '(' || ch == '[' || ch == '{' || ch == '<'
            || ch == '\u00AB' || ch == '\u2018' || ch == '\u201C' || ch == '\u201E'
            || ch == '\u00BF' || ch == '\u00A1';

        /// <summary>
        /// Whether a double quote after TO control code (<paramref name="code"/>, <paramref name="arg"/>) opens a
        /// quotation: line/page breaks, choice markers and pen line restarts/tabs/spaces open (<c>true</c>);
        /// non-drawing codes (colour, waits, other pen codes) keep the previous context (<c>null</c>); drawing
        /// tokens (button icons, names, numbers) close (<c>false</c>).
        /// Matches <c>message_text::opens_after_code</c>.
        /// </summary>
        public static bool? OpensAfterCode(byte code, byte arg)
        {
            if (code >= 1 && code <= 3 || code == 0x10) return true;
            if (code == 7 && (arg == 0x31 || arg == 0x32 || arg == 0x38
                || (arg >= 0x40 && arg <= 0xbf) || (arg >= 0xe1 && arg <= 0xef)))
                return true;
            if ((code >= 5 && code <= 0x0f) || code == 0x11 || code == 0x14 || code == 0x15 || code == 0x18)
                return null;
            return false;
        }

        /// <summary>
        /// Turns context-opening U+201D double quotes into U+201C in plain text (zero-allocation fast path when
        /// nothing needs turning).
        /// </summary>
        public static string TurnOpeningQuotes(string? text)
        {
            if (string.IsNullOrEmpty(text)) return text ?? "";
            int first = text!.IndexOf(ClosingDoubleQuote);
            if (first < 0) return text;
            char[]? buf = null;
            bool opens = true;
            for (int i = 0; i < text.Length; i++)
            {
                char ch = text[i];
                if (ch == ClosingDoubleQuote && opens)
                {
                    if (buf == null) buf = text.ToCharArray();
                    ch = OpeningDoubleQuote;
                    buf[i] = ch;
                }
                opens = OpensAfter(ch);
            }
            return buf != null ? new string(buf) : text;
        }
    }
}
