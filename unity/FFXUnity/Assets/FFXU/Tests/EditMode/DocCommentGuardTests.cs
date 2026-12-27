// FFXU (lane audit-comments): a doc block has one summary, and names only its own member's parameters.
#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests.EditMode
{
    /// <summary>
    /// A doc that sits on the wrong member reads as a rule the member does not follow, and nothing compiled says so:
    /// a lane puts a new member between a doc and its own, or renames a parameter, and the old text stays. This reads
    /// every C# file under <c>Assets/FFXU</c> (outside <c>Plugins/</c> and the generated <c>GameStateApi.g.cs</c>) and
    /// fails on two <c>&lt;summary&gt;</c> elements in one doc block, and on a <c>&lt;paramref&gt;</c> or
    /// <c>&lt;param&gt;</c> that names no parameter of the member the block sits on. A block on a member without a
    /// parameter list (a type, a field, a property) is not asked for names: a class doc may name a parameter of a
    /// method it describes. It is a lexical rule: a doc on the wrong member that names nothing is not seen, and
    /// a <c>///</c> that starts a line inside a multi-line string is read as a doc line (keep a sample's code one
    /// string a line).
    /// </summary>
    public sealed class DocCommentGuardTests
    {
        // a line whose first token is a doc comment
        private static readonly Regex DocLine = new Regex(@"^[ \t]*///", RegexOptions.Compiled);
        private static readonly Regex Summary = new Regex(@"<summary>", RegexOptions.Compiled);
        private static readonly Regex Named = new Regex(@"<(?:paramref|param)\b[^>]*?\bname\s*=\s*""(\w+)""", RegexOptions.Compiled);
        private static readonly Regex NameEnding = new Regex(@"([A-Za-z_]\w*)\s*$", RegexOptions.Compiled);
        private static readonly Regex LastName = new Regex(@"[A-Za-z_]\w*", RegexOptions.Compiled);
        private static readonly Regex Operator = new Regex(@"operator\s*[+\-*/%=!<>&|^]+$", RegexOptions.Compiled);
        private static readonly Regex Attribute = new Regex(@"\[[^\]]*\]", RegexOptions.Compiled);
        private static readonly Regex Run = new Regex(@"\s+", RegexOptions.Compiled);

        // a "(" after a modifier is a tuple return type, not the parameter list
        private static readonly HashSet<string> Modifiers = new HashSet<string>(StringComparer.Ordinal)
        {
            "static", "public", "private", "internal", "protected", "async", "partial", "extern", "unsafe", "virtual",
            "override", "sealed", "abstract", "new", "readonly", "ref",
        };

        [Test]
        public void EveryDocBlockHasOneSummaryAndItsOwnParameters()
        {
            string root = Path.GetFullPath(Path.Combine(Application.dataPath, "FFXU"));
            Assert.That(Directory.Exists(root), Is.True, root);

            var faults = new List<string>();
            int scanned = 0;
            foreach (string file in Directory.GetFiles(root, "*.cs", SearchOption.AllDirectories))
            {
                string rel = Path.GetRelativePath(root, file).Replace('\\', '/');
                if (rel.StartsWith("Plugins/", StringComparison.Ordinal) || rel.EndsWith(".g.cs", StringComparison.Ordinal)) continue;
                scanned++;
                string source = File.ReadAllText(file);
                if (source.IndexOf("///", StringComparison.Ordinal) < 0) continue;
                foreach (string fault in Faults(source)) faults.Add($"{rel}: {fault}");
            }

            Assert.That(scanned, Is.GreaterThan(1500), "the whole of Assets/FFXU outside Plugins was read");
            Assert.That(faults, Is.Empty,
                "a doc block has one <summary>, and a <paramref> names a parameter of the member it sits on: move the " +
                "doc back to its member, or name the member (a class doc's <c>name</c>, not <paramref>)");
        }

        [Test]
        public void TheRuleSeesAFaultyDocBlockAndNothingElse()
        {
            // (one string a line: a /// at the start of a line inside a string would read as a doc line)
            string sample = string.Join("\n", new[]
            {
                "",
                "/// <summary>Fine: one summary, a parameter it has.</summary>",
                "public void Fine(int a) { }",
                "",
                "/// <summary>The first.</summary>",
                "/// <summary>The second: the lane put it below the other's doc.</summary>",
                "public void Two(int a) { }",
                "",
                "/// <summary>Renames <paramref name=\"a\"/> but not <paramref name=\"b\"/>: b is gone.</summary>",
                "public void Renamed(int a, int c) { }",
                "",
                "/// <param name=\"old\">A param tag counts too.</param>",
                "public void Tagged(int a) { }",
                "",
                "/// <summary>A field is not asked for <paramref name=\"anything\"/>: its initializer's call is not a list.</summary>",
                "private int _field = Foo(1, 2);",
                "",
                "/// <summary>A type is not asked either: <paramref name=\"x\"/> is a method's parameter.</summary>",
                "public sealed class Outer",
                "{",
                "    /// <summary>A tuple return type is not the list, so <paramref name=\"free\"/> is known.</summary>",
                "    public static (bool Free, bool Control) Step(bool free, bool control) => (free, control);",
                "",
                "    /// <summary>",
                "    /// An attribute is stepped over, and <paramref name=\"src\"/> is known.",
                "    /// </summary>",
                "    [Obsolete(\"x = 1; //\")]",
                "    internal static string Blanked(string src) => src;",
                "",
                "    /// <summary>Past two attributes, <paramref name=\"gone\"/> is still seen.</summary>",
                "    [Obsolete(\"]\")]",
                "    [Values(new[] { 1 })] internal static int Attributed(int kept) => kept;",
                "",
                "    /// <summary>Commas inside generic types: <paramref name=\"pred\"/>, <paramref name=\"pairs\"/>, <paramref name=\"d\"/> are known.</summary>",
                "    public void Generic<T>(Expression<Func<T, bool>> pred, Dictionary<(int, int), string> pairs, T d = default!) { }",
                "",
                "    /// <summary>An operator: <paramref name=\"a\"/> is known and <paramref name=\"b\"/> is not.</summary>",
                "    public static Outer operator +(Outer a, Outer wrong) => a;",
                "}",
            });
            Assert.That(Faults(sample), Is.EqualTo(new[]
            {
                "line 5: 2 <summary> elements in one doc block",
                "line 9: \"b\" is named, but the member takes (a, c): public void Renamed(int a, int c)",
                "line 12: \"old\" is named, but the member takes (a): public void Tagged(int a)",
                "line 30: \"gone\" is named, but the member takes (kept): internal static int Attributed(int kept)",
                "line 37: \"b\" is named, but the member takes (a, wrong): public static Outer operator +(Outer a, Outer wrong)",
            }));
        }

        /// <summary>The doc faults of one C# file, in file order: "line N: what" (the line is the block's first).</summary>
        private static List<string> Faults(string source)
        {
            string code = EndOfFrameScan.Blanked(source);
            string[] raw = source.Split('\n'), blank = code.Split('\n');
            var found = new List<string>();
            int pos = 0; // where line i starts in the blanked code (whose lines are shorter than the source's)
            for (int i = 0; i < raw.Length; i++)
            {
                pos += blank[i].Length + 1;
                if (!IsDoc(raw[i], blank[i]) || (i > 0 && IsDoc(raw[i - 1], blank[i - 1]))) continue;
                int j = i;
                while (j + 1 < raw.Length && IsDoc(raw[j + 1], blank[j + 1])) { j++; pos += blank[j].Length + 1; }
                var text = new List<string>(j - i + 1);
                for (int k = i; k <= j; k++) text.Add(raw[k].TrimStart().Substring(3).Trim());
                string body = string.Join(" ", text);

                int summaries = Summary.Matches(body).Count;
                if (summaries > 1) found.Add($"line {i + 1}: {summaries} <summary> elements in one doc block");

                if (!Named.IsMatch(body)) { i = j; continue; }
                // the member after the block (pos is its line): whitespace and attributes in between are stepped over
                int at = pos;
                while (at < code.Length)
                {
                    while (at < code.Length && char.IsWhiteSpace(code[at])) at++;
                    if (at >= code.Length || code[at] != '[') break;
                    int depth = 0;
                    do
                    {
                        if (code[at] == '[') depth++;
                        else if (code[at] == ']') depth--;
                        at++;
                    } while (at < code.Length && depth > 0);
                }
                if (at < code.Length && Parameters(code.Substring(at), out List<string> names, out string member))
                    foreach (Match m in Named.Matches(body))
                    {
                        string name = m.Groups[1].Value;
                        if (!names.Contains(name))
                            found.Add($"line {i + 1}: \"{name}\" is named, but the member takes ({string.Join(", ", names)}): {member}");
                    }
                i = j;
            }
            return found;
        }

        /// <summary>Whether <paramref name="rawLine"/> is a doc line: a <c>///</c> comment and nothing before it on
        /// the line (<c>////</c> is a commented-out doc, not one). Its three slashes are blank in the blanked code,
        /// as the text of a string would be too: a <c>///</c> that starts a line inside a multi-line string reads as
        /// a doc line here (the rule's one blind spot).</summary>
        private static bool IsDoc(string rawLine, string blankedLine)
        {
            Match m = DocLine.Match(rawLine);
            return m.Success && !(rawLine.Length > m.Length && rawLine[m.Length] == '/')
                && blankedLine.Length >= m.Length && blankedLine.Substring(m.Length - 3, 3) == "   ";
        }

        /// <summary>Whether the member declared at the start of <paramref name="code"/> (comments and literals
        /// blanked) takes parameters, and their names (<paramref name="member"/>: the declaration, for the message).
        /// A field's initializer (an <c>=</c> comes before its call) and a tuple return type (a <c>(</c> after a
        /// modifier) are not a parameter list.</summary>
        private static bool Parameters(string code, out List<string> names, out string member)
        {
            names = new List<string>();
            member = "";
            // the declaration runs to its body's brace, its semicolon or an expression body's arrow
            int depth = 0, end = code.Length;
            for (int i = 0; i < code.Length; i++)
            {
                char c = code[i];
                if (c == '(' || c == '[') depth++;
                else if (c == ')' || c == ']') depth--;
                else if (depth == 0 && (c == '{' || c == '}' || c == ';' || (c == '=' && i + 1 < code.Length && code[i + 1] == '>'))) { end = i; break; }
            }
            string decl = code.Substring(0, end);
            member = Run.Replace(decl.Trim(), " ");
            if (member.Length > 90) member = member.Substring(0, 90) + "...";

            // its first parameter list: a "(" right after a name, a generic list's ">" or an operator; an "=" first is
            // a field's or a property's value, and "(" after a keyword is a tuple return type
            int open = -1;
            depth = 0;
            for (int i = 0; i < decl.Length; i++)
            {
                char c = decl[i];
                if (depth == 0 && c == '=' && !(i + 1 < decl.Length && decl[i + 1] == '=') && !IsOperator(decl, i - 1)) return false;
                if (depth == 0 && c == '(')
                {
                    int k = i - 1;
                    while (k >= 0 && char.IsWhiteSpace(decl[k])) k--;
                    bool afterName = k >= 0 && (char.IsLetterOrDigit(decl[k]) || decl[k] == '_' || decl[k] == '>' || decl[k] == ']')
                        && !(NameEnding.Match(decl.Substring(0, k + 1)) is Match word && word.Success && Modifiers.Contains(word.Groups[1].Value));
                    if (afterName || Operator.IsMatch(decl.Substring(0, k + 1))) { open = i; break; }
                }
                if (c == '(' || c == '[' || c == '{') depth++;
                else if (c == ')' || c == ']' || c == '}') depth--;
            }
            if (open < 0) return false;

            // the list's inside, split at its own commas (a generic type's commas are nested)
            int close = open + 1;
            for (depth = 1; close < decl.Length && depth > 0; close++)
            {
                if (decl[close] == '(' || decl[close] == '[' || decl[close] == '{' || decl[close] == '<') depth++;
                else if (decl[close] == ')' || decl[close] == ']' || decl[close] == '}' || decl[close] == '>') depth--;
            }
            var part = new StringBuilder();
            depth = 0;
            bool inDefault = false;
            for (int i = open + 1; i < close; i++)
            {
                char c = decl[i];
                if (c == '(' || c == '[' || c == '{' || c == '<') depth++;
                else if (c == ')' || c == ']' || c == '}' || c == '>') depth = Math.Max(0, depth - 1);
                else if (depth == 0 && !inDefault && c == '=' && !(i + 1 < decl.Length && (decl[i + 1] == '=' || decl[i + 1] == '>')) && !IsOperator(decl, i - 1)) inDefault = true;
                if (depth == 0 && c == ',') { AddName(names, part.ToString()); part.Clear(); inDefault = false; }
                else if (!inDefault) part.Append(c);
            }
            AddName(names, part.ToString());
            return true;
        }

        // a parameter is what stands before its default value: the type, the modifiers and its name, last
        private static void AddName(List<string> names, string parameter)
        {
            MatchCollection ids = LastName.Matches(Attribute.Replace(parameter, " "));
            if (ids.Count > 0) names.Add(ids[ids.Count - 1].Value);
        }

        private static bool IsOperator(string text, int at) =>
            at >= 0 && "<>!=+-*/%&|^?".IndexOf(text[at]) >= 0;
    }
}
