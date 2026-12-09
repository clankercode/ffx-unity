#nullable enable
using System;
using System.Collections.Generic;
using System.Text;
using FFXU.Interop;

namespace FFXU.Runtime.UI
{
    /// <summary>
    /// Pure rules for FFXU's name-entry modal: title formatting, allowed-character filtering and
    /// normalization, length checks, empty-to-default fallback, and gamepad on-screen keyboard layout.
    /// </summary>
    internal static class NameEntryRules
    {
        internal const int OskColumns = 10;
        internal const int DenseOskColumns = 12;
        internal const int DenseOskThreshold = 50;
        internal const int OverLimitCapMultiplier = 2;
        internal const string OverflowColorHex = "#ff6b6b";

        internal static int OskColumnsFor(int keyCount) => keyCount > DenseOskThreshold ? DenseOskColumns : OskColumns;

        internal static int MaxChars(NameEntrySession session) => Math.Max(1, session.max_chars);

        /// <summary>Hard cap on characters kept in the input field so over-limit typing cannot grow unbounded.</summary>
        internal static int InputCap(NameEntrySession session) => MaxChars(session) * OverLimitCapMultiplier;

        internal static bool IsOverLimit(string? text, NameEntrySession session) =>
            (text?.Length ?? 0) > MaxChars(session);

        internal static bool CanConfirm(string? text, NameEntrySession session) =>
            !IsOverLimit(text, session);

        internal static string OverLimitHint(NameEntrySession session) =>
            $"Maximum {MaxChars(session)} characters.";

        internal static void SplitAtLimit(string? text, NameEntrySession session, out string withinLimit, out string overflow)
        {
            string s = text ?? "";
            int max = MaxChars(session);
            if (s.Length <= max)
            {
                withinLimit = s;
                overflow = "";
                return;
            }
            withinLimit = s.Substring(0, max);
            overflow = s.Substring(max);
        }

        /// <summary>
        /// Formats <paramref name="text"/> as UI Toolkit rich text with characters past <c>max_chars</c>
        /// colored with <see cref="OverflowColorHex"/>, escaping <c>&lt;</c> so game glyphs cannot break tags.
        /// </summary>
        internal static string FormatRichTextWithOverflow(string? text, NameEntrySession session)
        {
            SplitAtLimit(text, session, out string within, out string overflow);
            if (overflow.Length == 0)
                return EscapeRichText(within);
            return $"{EscapeRichText(within)}<color={OverflowColorHex}>{EscapeRichText(overflow)}</color>";
        }

        private static string EscapeRichText(string s)
        {
            if (s.IndexOf('<') < 0) return s;
            return s.Replace("<", "<noparse><</noparse>");
        }

        /// <summary>Gamepad action bar items below the on-screen keyboard grid.</summary>
        internal enum OskAction { Space, Backspace, Default, NextPage, Cancel, Confirm }

        internal sealed class OskPage
        {
            internal readonly string Label;
            internal readonly string[] Keys;
            internal OskPage(string label, string[] keys) { Label = label; Keys = keys; }
        }

        internal sealed class AllowedSet
        {
            private readonly HashSet<string> _direct = new(StringComparer.Ordinal);
            private readonly Dictionary<char, string> _aliases = new();
            internal bool HasSpace => TryResolve(' ', out _);

            internal AllowedSet(NameEntrySession session)
            {
                if (session.pages != null)
                    foreach (var p in session.pages)
                        if (p?.chars != null)
                            foreach (var ch in p.chars)
                                if (!string.IsNullOrEmpty(ch))
                                    _direct.Add(ch);
                AddStringChars(session.default_name);
                AddStringChars(session.current_name);
                // Fallback when a synthetic unit-test session carries no pages.
                if (_direct.Count == 0)
                    foreach (char c in "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789 !?'-.")
                        _direct.Add(c.ToString());
                RegisterAliases();
            }

            private void AddStringChars(string? s)
            {
                if (string.IsNullOrEmpty(s)) return;
                foreach (char c in s!)
                    if (!char.IsControl(c))
                        _direct.Add(c.ToString());
            }

            private void RegisterAliases()
            {
                TryAlias(' ', "\u3000");
                TryAlias('\'', "\u2019", "\u2018", "\uFF07");
                TryAlias('"', "\u201C", "\u201D", "\uFF02");
                TryAlias('-', "\u2212", "\u2013", "\u2014", "\uFF0D");
                TryAlias('~', "\u301C", "\uFF5E");
                TryAlias('!', "\uFF01");
                TryAlias('?', "\uFF1F");
                for (char c = '!'; c <= '~'; c++)
                    TryAlias(c, ((char)(c + 0xFEE0)).ToString());
            }

            private void TryAlias(char ascii, params string[] counterparts)
            {
                if (_direct.Contains(ascii.ToString())) return;
                foreach (string alt in counterparts)
                    if (_direct.Contains(alt)) { _aliases[ascii] = alt; return; }
            }

            internal bool TryResolve(char ch, out string resolved)
            {
                if (char.IsControl(ch)) { resolved = ""; return false; }
                string key = ch.ToString();
                if (_direct.Contains(key)) { resolved = key; return true; }
                if (_aliases.TryGetValue(ch, out string? mapped)) { resolved = mapped; return true; }
                resolved = "";
                return false;
            }
        }

        internal static string Title(NameEntrySession session)
        {
            if (session.target < 0) return "Enter Password";
            if (!string.IsNullOrWhiteSpace(session.default_name)) return $"Name {session.default_name}";
            return "Enter Name";
        }

        internal static string RenameTitle(NameEntrySession session)
        {
            if (!string.IsNullOrWhiteSpace(session.default_name)) return $"Rename {session.default_name}";
            if (!string.IsNullOrWhiteSpace(session.current_name)) return $"Rename {session.current_name}";
            return "Rename Character";
        }

        internal static string InitialText(NameEntrySession session)
        {
            if (!string.IsNullOrEmpty(session.current_name)) return session.current_name;
            return session.target >= 0 ? session.default_name ?? "" : "";
        }

        internal static string DefaultHint(NameEntrySession session) =>
            session.target >= 0 && !string.IsNullOrEmpty(session.default_name)
                ? $"Leave blank to use \"{session.default_name}\"."
                : "Enter a password and confirm.";

        /// <summary>
        /// Filters live user input so only allowed characters up to <see cref="InputCap"/> stay in the box.
        /// Characters past <c>max_chars</c> are kept (up to the cap) so the view can draw them in red and
        /// disable Confirm, returning a human-readable warning while over the limit or when anything was dropped.
        /// </summary>
        internal static string FilterInput(string raw, NameEntrySession session, AllowedSet allowed, out string warning)
        {
            warning = "";
            if (string.IsNullOrEmpty(raw)) return "";
            int max = MaxChars(session);
            int cap = InputCap(session);
            var sb = new StringBuilder(Math.Min(raw.Length, cap));
            char? rejected = null;
            bool truncated = false;
            foreach (char ch in raw)
            {
                if (!allowed.TryResolve(ch, out string resolved))
                {
                    rejected ??= ch;
                    continue;
                }
                if (sb.Length >= cap)
                {
                    truncated = true;
                    break;
                }
                sb.Append(resolved);
            }
            bool overLimit = sb.Length > max || truncated;
            if (rejected is char bad)
            {
                string rejectedMsg = char.IsControl(bad)
                    ? "Control characters are not allowed."
                    : $"Character '{bad}' is not allowed.";
                warning = overLimit ? $"{rejectedMsg} {OverLimitHint(session)}" : rejectedMsg;
            }
            else if (overLimit)
            {
                warning = OverLimitHint(session);
            }
            return sb.ToString();
        }

        /// <summary>
        /// Validates a final submission and applies the empty-to-default fallback for character targets.
        /// Never returns a name longer than <c>max_chars</c>.
        /// </summary>
        internal static bool ResolveForSubmit(
            string raw,
            NameEntrySession session,
            AllowedSet allowed,
            out string finalText,
            out string error)
        {
            error = "";
            int max = MaxChars(session);
            if (string.IsNullOrEmpty(raw) || (session.target >= 0 && raw.Length <= max && string.IsNullOrWhiteSpace(raw)))
            {
                if (session.target >= 0)
                {
                    finalText = session.default_name ?? "";
                    if (finalText.Length == 0)
                    {
                        error = "Name cannot be empty.";
                        return false;
                    }
                    return true;
                }
                finalText = "";
                return true;
            }

            var sb = new StringBuilder(raw.Length);
            foreach (char ch in raw)
            {
                if (!allowed.TryResolve(ch, out string resolved))
                {
                    finalText = "";
                    error = char.IsControl(ch) ? "Control characters are not allowed." : $"Character '{ch}' is not allowed.";
                    return false;
                }
                sb.Append(resolved);
            }
            if (sb.Length > max)
            {
                finalText = "";
                error = OverLimitHint(session);
                return false;
            }
            finalText = sb.ToString();
            return true;
        }

        /// <summary>
        /// Builds ergonomic on-screen keyboard pages covering every character in <paramref name="session"/>.
        /// Multi-page scripts (e.g. Japanese かな / カナ / ABC) keep their native pages; large single-page
        /// Western tables split into Uppercase, Lowercase, and Digits &amp; Symbols so gamepad entry stays compact.
        /// </summary>
        internal static List<OskPage> BuildOskPages(NameEntrySession session)
        {
            var result = new List<OskPage>();
            if (session.pages == null || session.pages.Length == 0)
            {
                result.Add(new OskPage("ABC", SplitChars("ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789")));
                result.Add(new OskPage("abc", SplitChars("abcdefghijklmnopqrstuvwxyz0123456789")));
                result.Add(new OskPage("Sym", SplitChars("!?'-.,:&/()+=~ ")));
                return result;
            }

            if (session.pages.Length > 1)
            {
                foreach (var p in session.pages)
                {
                    if (p?.chars == null || p.chars.Length == 0) continue;
                    result.Add(new OskPage(string.IsNullOrEmpty(p.label) ? "Keys" : p.label, p.chars));
                }
                if (result.Count > 0) return result;
            }

            var all = session.pages[0]?.chars ?? Array.Empty<string>();
            if (all.Length <= 50)
            {
                result.Add(new OskPage(string.IsNullOrEmpty(session.pages[0]?.label) ? "Keys" : session.pages[0]!.label, all));
                return result;
            }

            var upper = new List<string>();
            var lower = new List<string>();
            var digits = new List<string>();
            var symbols = new List<string>();
            foreach (string s in all)
            {
                if (string.IsNullOrEmpty(s)) continue;
                char c = s[0];
                if (char.IsUpper(c)) upper.Add(s);
                else if (char.IsLower(c)) lower.Add(s);
                else if (char.IsDigit(c)) digits.Add(s);
                else symbols.Add(s);
            }

            if (upper.Count > 0 && lower.Count > 0)
            {
                var p1 = new List<string>(upper.Count + digits.Count);
                p1.AddRange(upper);
                p1.AddRange(digits);
                result.Add(new OskPage("ABC", p1.ToArray()));

                var p2 = new List<string>(lower.Count + digits.Count);
                p2.AddRange(lower);
                p2.AddRange(digits);
                result.Add(new OskPage("abc", p2.ToArray()));

                if (symbols.Count > 0)
                {
                    var p3 = new List<string>(digits.Count + symbols.Count);
                    p3.AddRange(digits);
                    p3.AddRange(symbols);
                    result.Add(new OskPage("123 & Sym", p3.ToArray()));
                }
                return result;
            }

            result.Add(new OskPage(string.IsNullOrEmpty(session.pages[0]?.label) ? "ABC" : session.pages[0]!.label, all));
            return result;
        }

        private static string[] SplitChars(string s)
        {
            var a = new string[s.Length];
            for (int i = 0; i < s.Length; i++) a[i] = s[i].ToString();
            return a;
        }

        /// <summary>Moves a cursor over a key grid (rows of <paramref name="cols"/>) plus a bottom action row.</summary>
        internal static void MoveOsk(
            ref bool inActions,
            ref int keyIndex,
            ref int actionIndex,
            int keyCount,
            int actionCount,
            int cols,
            int dx,
            int dy)
        {
            if (keyCount <= 0)
            {
                inActions = true;
                if (actionCount > 0 && dx != 0)
                    actionIndex = (actionIndex + dx % actionCount + actionCount) % actionCount;
                return;
            }
            cols = Math.Max(1, cols);
            int rows = (keyCount + cols - 1) / cols;

            if (inActions)
            {
                if (dx != 0 && actionCount > 0)
                    actionIndex = (actionIndex + dx % actionCount + actionCount) % actionCount;
                if (dy < 0)
                {
                    inActions = false;
                    int col = Math.Min(cols - 1, actionCount > 1 ? actionIndex * (cols - 1) / (actionCount - 1) : 0);
                    keyIndex = Math.Min(keyCount - 1, (rows - 1) * cols + col);
                }
                else if (dy > 0)
                {
                    inActions = false;
                    int col = Math.Min(cols - 1, actionCount > 1 ? actionIndex * (cols - 1) / (actionCount - 1) : 0);
                    keyIndex = Math.Min(keyCount - 1, col);
                }
                return;
            }

            keyIndex = Math.Clamp(keyIndex, 0, keyCount - 1);
            int row = keyIndex / cols;
            int c = keyIndex % cols;

            if (dx != 0)
            {
                int rowStart = row * cols;
                int rowLen = Math.Min(cols, keyCount - rowStart);
                c = (c + dx % rowLen + rowLen) % rowLen;
                keyIndex = rowStart + c;
            }
            if (dy != 0)
            {
                int nextRow = row + dy;
                if (nextRow < 0 || nextRow >= rows)
                {
                    if (actionCount > 0)
                    {
                        inActions = true;
                        actionIndex = Math.Clamp(c * actionCount / cols, 0, actionCount - 1);
                    }
                    else
                    {
                        nextRow = (nextRow + rows) % rows;
                        keyIndex = Math.Min(keyCount - 1, nextRow * cols + c);
                    }
                }
                else
                {
                    keyIndex = Math.Min(keyCount - 1, nextRow * cols + c);
                }
            }
        }
    }
}
