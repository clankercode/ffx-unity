// FFXU (lane B455, clip-end-of-frame): the end-of-frame path scan, shared by the source rules that need it.
// ScreenCapture.CaptureScreenshotIntoRenderTexture and CaptureScreenshotAsTexture show the frame only once it is
// drawn: Unity says to wait until the frame rendering is complete, which is when a coroutine resumes from
// `yield return new WaitForEndOfFrame()`. Called earlier (Update, LateUpdate, after `yield return null`) the screen
// has nothing drawn on it yet, and B451's airship radar clips were near black in every frame.
// A call is on the path when the last `yield return` before it (in the block around it, then in each block around
// that one up to the method) yields a WaitForEndOfFrame and no other wait sits between that yield and the call.
// Comments and string literals are read as prose.
#nullable enable
using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

namespace FFXU.Tests.EditMode
{
    internal static class EndOfFrameScan
    {
        /// <summary>A call that is not on the end-of-frame path: its line and why.</summary>
        internal readonly struct OffPath
        {
            public readonly int Line;
            public readonly string Why;
            internal OffPath(int line, string why) { Line = line; Why = why; }
            public override string ToString() => Line + " (" + Why + ")";
        }

        private static readonly Regex Yield = new Regex(@"\byield\s+return\b", RegexOptions.Compiled);
        private static readonly Regex NewEndOfFrame = new Regex(@"^new\s+WaitForEndOfFrame\s*\(\s*\)$", RegexOptions.Compiled);
        // `var end = new WaitForEndOfFrame()`: a name a `yield return end;` can wait on
        private static readonly Regex EndOfFrameName = new Regex(@"\b([A-Za-z_]\w*)\s*=\s*new\s+WaitForEndOfFrame\s*\(", RegexOptions.Compiled);
        private static readonly Regex Identifier = new Regex(@"^[A-Za-z_]\w*$", RegexOptions.Compiled);
        private static readonly Regex BlankRun = new Regex(@"\s+", RegexOptions.Compiled);

        private static readonly HashSet<string> Control = new HashSet<string>(StringComparer.Ordinal)
        {
            "if", "else", "for", "foreach", "while", "do", "switch", "try", "catch", "finally", "lock", "using", "fixed",
            "get", "set", "add", "remove", "checked", "unchecked",
        };

        /// <summary>Every match of <paramref name="call"/> in <paramref name="source"/> that is not on the end-of-frame
        /// path, in order, with its line (1-based, in the source as written).</summary>
        internal static List<OffPath> Calls(string source, Regex call)
        {
            string code = Blanked(source);
            var waits = new HashSet<string>(StringComparer.Ordinal);
            foreach (Match m in EndOfFrameName.Matches(code)) waits.Add(m.Groups[1].Value);
            var found = new List<OffPath>();
            foreach (Match m in call.Matches(code))
            {
                string? why = Why(code, m.Index, waits);
                if (why != null) found.Add(new OffPath(LineOf(code, m.Index), why));
            }
            return found;
        }

        /// <summary>How many times <paramref name="call"/> matches the source's code (comments and literals aside).</summary>
        internal static int Count(string source, Regex call) => call.Matches(Blanked(source)).Count;

        /// <summary><paramref name="src"/> with its comments, string and char literals and preprocessor lines as
        /// blanks, line for line, so line numbers hold. A char literal and a string's prefix come out shorter, so a position
        /// in the result is not one in the source.</summary>
        internal static string Blanked(string src)
        {
            var sb = new StringBuilder(src.Length);
            int i = 0;
            Scan(src, ref i, sb, inHole: false);
            return sb.ToString();
        }

        /// <summary>Why the call at <paramref name="call"/> (in <paramref name="code"/>, already blanked) is off the
        /// end-of-frame path, or null when it is on it.</summary>
        internal static string? Why(string code, int call, HashSet<string> waits)
        {
            int edge = call;
            string method = "the enclosing method";
            foreach (var block in Blocks(code, call))
            {
                // the block's own statements (what sits in nested blocks blanked); their positions are the block's
                string own = OwnLevel(code, block.Open + 1, edge);
                var yields = Yields(own, 0, own.Length);
                if (yields.Count > 0)
                {
                    var last = yields[yields.Count - 1];
                    if (!EndOfFrame(last.Expression, waits)) return "after `yield return " + last.Expression + "`";
                    // from that yield to the call, nested blocks included: the first is the yield itself
                    var between = Yields(code, block.Open + 1 + last.At, call);
                    for (int k = 1; k < between.Count; k++)
                        if (!EndOfFrame(between[k].Expression, waits))
                            return "another wait (`yield return " + between[k].Expression + "`) can come between";
                    return null;
                }
                edge = block.Open;
                string first = block.Header.Length == 0 ? "" : block.Header.Split(' ')[0];
                if (block.Header.IndexOf('(') >= 0 && !Control.Contains(first)) { method = block.Header; break; }
            }
            return "before any WaitForEndOfFrame in " + method;
        }

        private static bool EndOfFrame(string expression, HashSet<string> waits) =>
            NewEndOfFrame.IsMatch(expression) || (Identifier.IsMatch(expression) && waits.Contains(expression));

        private readonly struct Block
        {
            public readonly int Open;
            public readonly string Header;
            internal Block(int open, string header) { Open = open; Header = header; }
        }

        /// <summary>The blocks around <paramref name="call"/> (its <c>{</c> and the text before it), innermost first.</summary>
        private static IEnumerable<Block> Blocks(string code, int call)
        {
            int depth = 0;
            for (int i = call - 1; i >= 0; i--)
            {
                char c = code[i];
                if (c == '}') depth++;
                else if (c == '{')
                {
                    if (depth == 0) yield return new Block(i, Header(code, i));
                    else depth--;
                }
            }
        }

        /// <summary>The text before a block's <c>{</c>, back to the previous statement boundary outside parentheses.</summary>
        private static string Header(string code, int open)
        {
            int i = open - 1, depth = 0;
            for (; i >= 0; i--)
            {
                char c = code[i];
                if (c == ')') depth++;
                else if (c == '(') depth--;
                else if (depth == 0 && (c == ';' || c == '{' || c == '}')) break;
            }
            return BlankRun.Replace(code.Substring(i + 1, open - i - 1).Trim(), " ");
        }

        /// <summary><paramref name="code"/>[from, to) with what sits inside a nested <c>{ ... }</c> blanked: the block's
        /// own statements.</summary>
        private static string OwnLevel(string code, int from, int to)
        {
            var sb = new StringBuilder(Math.Max(0, to - from));
            int depth = 0;
            for (int i = from; i < to; i++)
            {
                char c = code[i];
                if (c == '{') { depth++; sb.Append(' '); }
                else if (c == '}') { if (depth > 0) depth--; sb.Append(' '); }
                else sb.Append(depth == 0 ? c : ' ');
            }
            return sb.ToString();
        }

        /// <summary>The <c>yield return X;</c> statements of <paramref name="code"/>[from, to), at any depth: where each
        /// starts and what it yields.</summary>
        private static List<(int At, string Expression)> Yields(string code, int from, int to)
        {
            var list = new List<(int, string)>();
            if (to <= from) return list;
            foreach (Match m in Yield.Matches(code.Substring(from, to - from)))
            {
                int at = from + m.Index;
                int i = at + m.Length, depth = 0;
                for (; i < to; i++)
                {
                    char c = code[i];
                    if (c == '(' || c == '[') depth++;
                    else if (c == ')' || c == ']') depth--;
                    else if (c == ';' && depth <= 0) break;
                }
                string expression = BlankRun.Replace(code.Substring(at + m.Length, i - at - m.Length).Trim(), " ");
                list.Add((at - from, expression));
            }
            return list;
        }

        private static int LineOf(string code, int index)
        {
            int line = 1;
            for (int i = 0; i < index; i++) if (code[i] == '\n') line++;
            return line;
        }

        /// <summary>Copies the code of <paramref name="src"/> from <paramref name="i"/> as blanks for what is not code.
        /// With <paramref name="inHole"/> it ends at the <c>}</c> that closes an interpolation hole.</summary>
        private static void Scan(string src, ref int i, StringBuilder sb, bool inHole)
        {
            int n = src.Length, braces = 0;
            bool lineStart = true;
            while (i < n)
            {
                char c = src[i];
                char next = i + 1 < n ? src[i + 1] : '\0';
                if (inHole && c == '}')
                {
                    if (braces == 0) return;
                    braces--;
                    sb.Append(' ');
                    i++;
                    continue;
                }
                if (inHole && c == '{') { braces++; sb.Append(' '); i++; continue; }
                if (c == '\n') { sb.Append(c); i++; lineStart = true; continue; }
                if (lineStart && c == '#')
                {
                    while (i < n && src[i] != '\n') { sb.Append(' '); i++; }
                    continue;
                }
                if (c == '/' && next == '/')
                {
                    while (i < n && src[i] != '\n') { sb.Append(' '); i++; }
                    continue;
                }
                if (c == '/' && next == '*')
                {
                    sb.Append("  ");
                    i += 2;
                    while (i < n && !(src[i] == '*' && i + 1 < n && src[i + 1] == '/'))
                    {
                        sb.Append(src[i] == '\n' ? '\n' : ' ');
                        i++;
                    }
                    if (i < n) { sb.Append("  "); i += 2; }
                    continue;
                }
                if (c == '\'')
                {
                    sb.Append(' ');
                    i++;
                    while (i < n)
                    {
                        char d = src[i];
                        if (d == '\\') { i += 2; continue; }
                        i++;
                        if (d == '\'') break;
                    }
                    lineStart = false;
                    continue;
                }
                int p = i;
                bool verbatim = false, interpolated = false;
                while (p < n && (src[p] == '$' || src[p] == '@'))
                {
                    if (src[p] == '@') verbatim = true; else interpolated = true;
                    p++;
                }
                if (p < n && src[p] == '"')
                {
                    i = p + 1;
                    Literal(src, ref i, sb, verbatim, interpolated);
                    lineStart = false;
                    continue;
                }
                sb.Append(c);
                i++;
                if (c != ' ' && c != '\t' && c != '\r') lineStart = false;
            }
        }

        /// <summary>A string literal from just after its opening quote, as blanks (an interpolation hole's code is scanned
        /// as code).</summary>
        private static void Literal(string src, ref int i, StringBuilder sb, bool verbatim, bool interpolated)
        {
            int n = src.Length;
            while (i < n)
            {
                char c = src[i];
                char next = i + 1 < n ? src[i + 1] : '\0';
                if (c == '\n') { sb.Append(c); i++; continue; }
                if (!verbatim && c == '\\') { sb.Append("  "); i += 2; continue; }
                if (interpolated && c == '{')
                {
                    if (next == '{') { sb.Append("  "); i += 2; continue; }
                    sb.Append(' ');
                    i++;
                    Scan(src, ref i, sb, inHole: true);
                    if (i < n && src[i] == '}') { sb.Append(' '); i++; }
                    continue;
                }
                if (interpolated && c == '}' && next == '}') { sb.Append("  "); i += 2; continue; }
                if (c == '"')
                {
                    if (verbatim && next == '"') { sb.Append("  "); i += 2; continue; }
                    sb.Append(' ');
                    i++;
                    return;
                }
                sb.Append(' ');
                i++;
            }
        }
    }
}
