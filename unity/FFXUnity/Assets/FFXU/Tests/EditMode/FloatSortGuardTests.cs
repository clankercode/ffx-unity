// FFXU (lane B315, float-sort-rest): no float sort outside FloatSort on a runtime path under Assets/FFXU/Runtime.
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
    /// Lane B315: Unity's Mono <c>Array.Sort</c> and <c>List&lt;float&gt;.Sort()</c> allocate a comparer on every call,
    /// so code that runs in play sorts floats with <c>FFXU.Runtime.Effects.FloatSort</c> (lane B312). This reads every
    /// C# file under <c>Assets/FFXU/Runtime</c> and fails on a sort of a float array or <c>List&lt;float&gt;</c> the
    /// file declares, outside the tests (which may keep Mono sorts) and the allow-list below (FloatSort's own NaN
    /// case, and checks and benches, each with a reason). It is a lexical rule: a float sorted through another name
    /// is not seen.
    /// </summary>
    public sealed class FloatSortGuardTests
    {
        // Every Mono sort of floats allowed under Assets/FFXU/Runtime outside the tests, with its count and reason.
        private static readonly Dictionary<string, (int Count, string Reason)> AllowList = new(StringComparer.Ordinal)
        {
            ["Debug/BenchSamples.cs"] = (1, "BenchSeries.Dist: benches and self-tests only, never play"),
            ["Effects/FloatSort.cs"] = (2, "FloatSort.Sort: with a NaN in the range it gives Mono's own order (review B315)"),
            ["Look/Foliage/FoliageViews.cs"] = (1, "Densest: the foliage self-check's picture views"),
            ["Media/MovieView.cs"] = (1, "CardPicture.Read: the movie card self-check's reading of a picture"),
        };

        // a declaration of a float array or a List<float> (its namespace spelled out or not, nullable or not): its names
        // (several can share one statement; an initialiser runs to the next comma outside brackets). Review B404: the
        // guard did not see "List<float>? values", and a Mono sort hid behind the "?".
        private const string FloatCollection = @"(?:[\w.]+\s*\.\s*)?(?:float\s*\[\s*\]|List\s*<\s*float\s*>)(?:\s*\?)?";
        private const string Initialiser = @"(?:=\s*(?:[^,;{}()]+|\([^()]*(?:\([^()]*\)[^()]*)*\))*)?";
        private static readonly Regex Declaration = new(
            FloatCollection + @"\s+(?<name>@?\w+)\s*" + Initialiser + @"(?:,\s*(?<also>@?\w+)\s*" + Initialiser + @")*",
            RegexOptions.Compiled);
        // var x = new float[n]; var ys = new List<float>(n);
        private static readonly Regex VarNew = new(
            @"\bvar\s+(?<name>@?\w+)\s*=\s*new\s+(?:(?:[\w.]+\s*\.\s*)?float\s*\[|(?:[\w.]+\s*\.\s*)?List\s*<\s*float\s*>\s*\()",
            RegexOptions.Compiled);
        private static readonly Regex ArraySort = new(@"\bArray\s*\.\s*Sort\s*\(\s*@?(?<name>\w+)", RegexOptions.Compiled);
        // x.Sort() for any x, and this.x.Sort() / base.x.Sort(): the guard before review B315 did not see "this."
        private static readonly Regex ListSort = new(
            @"(?:(?<![\w.])@?(?<name>\w+)|\b(?:this|base)\s*\.\s*@?(?<name>\w+))\s*\??\s*\.\s*Sort\s*\(", RegexOptions.Compiled);

        // What any hit has in its file's text as written. A comment counts as the space it is blanked to, so a "/" may
        // stand where the rules above allow a space.
        private static readonly Regex SortWord = new(@"(?<=[.\s/])Sort(?=[\s(/])", RegexOptions.Compiled);
        private static readonly Regex FloatWord = new(@"float\s*[\[>/]", RegexOptions.Compiled);

        private static bool IsTest(string relativePath) =>
            relativePath.StartsWith("SelfTests/", StringComparison.Ordinal) || relativePath.Contains("/SelfTests/")
            || relativePath.EndsWith("Test.cs", StringComparison.Ordinal);

        /// <summary>The Mono float sorts of one file's code, in file order: "line N: name".</summary>
        private static List<string> MonoFloatSorts(string code)
        {
            // the sorts first: a file without one needs no list of its float collections, which is what costs
            MatchCollection arraySorts = ArraySort.Matches(code), listSorts = ListSort.Matches(code);
            if (arraySorts.Count + listSorts.Count == 0) return new List<string>();
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (Match m in Declaration.Matches(code))
            {
                names.Add(m.Groups["name"].Value);
                foreach (Capture c in m.Groups["also"].Captures) names.Add(c.Value);
            }
            foreach (Match m in VarNew.Matches(code)) names.Add(m.Groups["name"].Value);

            var hits = new List<(int At, string Text)>();
            void Note(Match m)
            {
                string name = m.Groups["name"].Value;
                if (!names.Contains(name)) return;
                int line = 1;
                for (int i = 0; i < m.Index; i++) if (code[i] == '\n') line++;
                hits.Add((m.Index, $"line {line}: {name}"));
            }
            foreach (Match m in arraySorts) Note(m);
            foreach (Match m in listSorts) Note(m);
            hits.Sort((a, b) => a.At.CompareTo(b.At));
            return hits.ConvertAll(h => h.Text);
        }

        [Test]
        public void EveryRuntimeFloatSortGoesThroughFloatSort()
        {
            string runtimeRoot = Path.GetFullPath(Path.Combine(Application.dataPath, "FFXU", "Runtime"));
            Assert.That(Directory.Exists(runtimeRoot), Is.True, runtimeRoot);

            var unexpected = new List<string>();
            var allowCounts = new Dictionary<string, int>(StringComparer.Ordinal);
            int scanned = 0;
            foreach (string file in Directory.GetFiles(runtimeRoot, "*.cs", SearchOption.AllDirectories))
            {
                string rel = Path.GetRelativePath(runtimeRoot, file).Replace('\\', '/');
                if (IsTest(rel)) continue;
                scanned++;
                string source = File.ReadAllText(file);
                // a hit needs a call of Sort and a float collection: a file whose whole text, comments and strings
                // included, lacks either has none, and most of the tree does
                List<string> hits = SortWord.IsMatch(source) && FloatWord.IsMatch(source)
                    ? MonoFloatSorts(CodeOnly(source)) : new List<string>();
                if (AllowList.TryGetValue(rel, out var allowed))
                {
                    allowCounts[rel] = hits.Count;
                    if (hits.Count != allowed.Count)
                        unexpected.Add($"{rel}: {hits.Count} found, {allowed.Count} allowed ({allowed.Reason}): {string.Join("; ", hits)}");
                }
                else foreach (string hit in hits) unexpected.Add($"{rel}:{hit}");
            }
            foreach (var entry in AllowList)
                Assert.That(allowCounts.TryGetValue(entry.Key, out int n) && n == entry.Value.Count, Is.True,
                    $"allow-listed {entry.Key} must have exactly {entry.Value.Count} ({entry.Value.Reason}); it has {allowCounts.GetValueOrDefault(entry.Key)}");

            Assert.That(scanned, Is.GreaterThan(200), "the whole of Assets/FFXU/Runtime outside the tests was read");
            Assert.That(unexpected, Is.Empty,
                "a Mono sort of floats allocates a comparer on every call: FFXU.Runtime.Effects.FloatSort.Sort gives the " +
                "same order and allocates nothing (lane B315); a check or a bench that keeps one goes into the allow-list with a reason");
        }

        [Test]
        public void TheRuleSeesSortedFloatsAndNothingElse()
        {
            const string sample = @"
float[] _ring, _sorted;
private readonly float[] _dists = new float[4];
var xs = new List<float>(8);
var dists = new float[n];
List<float> proj = new(), perp = new();
float[] also = Make(a, b), second;
int[] bones = new int[8];
double[] gap = new double[4];
var sorted = new int[4];
var later = new List<float>(4); later.Add(1);
var greys = new System.Collections.Generic.List<float>(16);
// Array.Sort(_sorted, 0, Count); xs.Sort();   in a comment
/* perp.Sort(); */
string note = ""xs.Sort(); Array.Sort(dists)"";
char q = '""';
string raw = @""in a verbatim string: Array.Sort(also); xs.Sort();"" + ""and on"";
var s = $""{(ok ? ""xs.Sort()"" : ""no"")} Array.Sort(second)"";
var t = $""a {{literal}} brace, {Gap(bones)} {gap.Count} and {(x > 0 ? ""{"" : """")} nest"";
Array.Sort(_sorted, 0, Count);
Array.Sort(dists);
xs.Sort();
perp.Sort();
FloatSort.Sort(xs);
Array.Sort(bones);
gap.Sort();
if (ok) { Array.Sort ( also ); }
second.Sort();
later.Sort();
greys.Sort();
System.Array.Sort(_dists);
this.later.Sort(); this.sorted.Sort();
base . later . Sort ( );
";
            Assert.That(MonoFloatSorts(CodeOnly(sample)), Is.EqualTo(new[]
            {
                "line 20: _sorted", "line 21: dists", "line 22: xs", "line 23: perp", "line 27: also", "line 28: second", "line 29: later", "line 30: greys", "line 31: _dists",
                "line 32: later", "line 33: later",
            }));
            // nullable collections and null-conditional sorts (review B404)
            Assert.That(MonoFloatSorts(CodeOnly(
                "static float Median(List<float>? values) { values.Sort(); }\nfloat[]? m = null; Array.Sort(m); var lists = new List<float>?[4];\n" +
                "List<float> ? q = null; q?.Sort();")), Is.EqualTo(new[] { "line 1: values", "line 2: m", "line 3: q" }));
            // a float sorted through another name is not seen (the rule reads names, not types)
            Assert.That(MonoFloatSorts(CodeOnly("float[] a = new float[3]; var b = a; Array.Sort(b);")), Is.Empty);
        }

        /// <summary>The code of a C# file: comments, strings and character literals blanked, line for line the same
        /// (the braces of an interpolated string's holes are code and stay).</summary>
        private static string CodeOnly(string source) => new Lexer(source).Run();

        private sealed class Lexer
        {
            private readonly string _s;
            private readonly StringBuilder _out;
            private int _i;

            internal Lexer(string source) { _s = source; _out = new StringBuilder(source.Length); } // the outer class makes one

            internal string Run() // the outer class's CodeOnly is the one caller
            {
                Code(until: '\0');
                return _out.ToString();
            }

            /// <summary>Code up to an unpaired <paramref name="until"/> brace (none: to the end).</summary>
            private void Code(char until)
            {
                int depth = 0;
                while (_i < _s.Length)
                {
                    char c = _s[_i], d = _i + 1 < _s.Length ? _s[_i + 1] : '\0';
                    if (until != '\0' && depth == 0 && c == until) { Put(c); return; }
                    if (c == '{') depth++;
                    else if (c == '}' && depth > 0) depth--;
                    if (c == '/' && d == '/') { while (_i < _s.Length && _s[_i] != '\n') Blank(); }
                    else if (c == '/' && d == '*')
                    {
                        int end = _s.IndexOf("*/", _i + 2, StringComparison.Ordinal);
                        end = end < 0 ? _s.Length : end + 2;
                        while (_i < end) Blank();
                    }
                    else if (c == '$' && d == '"') Interpolated(verbatim: false);
                    else if (c == '$' && d == '@' && At(_i + 2) == '"') Interpolated(verbatim: true);
                    else if (c == '@' && d == '$' && At(_i + 2) == '"') Interpolated(verbatim: true);
                    else if (c == '"') String(verbatim: false);
                    else if (c == '@' && d == '"') String(verbatim: true);
                    else if (c == '\'') Char();
                    else Put(c);
                }
            }

            private char At(int at) => at < _s.Length ? _s[at] : '\0';

            private void Put(char c) { _out.Append(c); _i++; }

            private void Blank()
            {
                _out.Append(_s[_i] == '\n' ? '\n' : ' ');
                _i++;
            }

            // the text of a string at the character under the cursor (true: the closing quote, consumed too)
            private bool StringText(bool verbatim)
            {
                char c = _s[_i];
                if (c == '\n') { Put(c); return false; }
                Blank();
                if (!verbatim)
                {
                    if (c == '\\' && _i < _s.Length) Blank(); // the escaped character
                    return c == '"';
                }
                if (c != '"') return false;
                if (At(_i) == '"') { Blank(); return false; } // a quote written twice is a quote, not the end
                return true;
            }

            private void String(bool verbatim)
            {
                if (verbatim) Blank(); // the @ of @" (the caller saw both)
                Blank(); // the quote
                while (_i < _s.Length && !StringText(verbatim)) { }
            }

            // $"...": its text is blanked, a single brace opens a hole whose code is read as code
            private void Interpolated(bool verbatim)
            {
                while (_i < _s.Length && _s[_i] != '"') Blank(); // $, $@ or @$
                if (_i >= _s.Length) return;
                Blank(); // the quote
                while (_i < _s.Length)
                {
                    char c = _s[_i], d = _i + 1 < _s.Length ? _s[_i + 1] : '\0';
                    if (c == '{' && d == '{') { Blank(); Blank(); continue; } // a literal brace
                    if (c == '}' && d == '}') { Blank(); Blank(); continue; }
                    if (c == '{') { Put(c); Code(until: '}'); continue; }
                    if (StringText(verbatim)) return;
                }
            }

            private void Char()
            {
                Blank(); // the quote
                while (_i < _s.Length)
                {
                    char c = _s[_i];
                    Blank();
                    if (c == '\\' && _i < _s.Length) Blank();
                    else if (c == '\'') return;
                }
            }
        }
    }
}
