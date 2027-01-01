#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using FFXU.Modding;
using FFXU.Runtime.UI;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests
{
    /// <summary>
    /// Review of B250 / lane B263: a glyph first drawn after the font warm-up grows the dynamic atlas on that frame
    /// (the Triangle table's "—" cost its first open +45 ms and +7.4 MB). Every symbol FFXU's own UI code and
    /// shipped Lua mods draw must be in PauseView.WarmGlyphs (Lato) or PauseView.FallbackGlyphs (drawn once from
    /// the fallback font at warm-up).
    /// </summary>
    public sealed class UiWarmGlyphsTests
    {
        private static readonly Regex CSharpLiteral = new Regex("\"(?:[^\"\\\\\\n]|\\\\.)*\"|'(?:[^'\\\\\\n]|\\\\.)'",
            RegexOptions.CultureInvariant);
        private static readonly Regex CSharpSkipped = new Regex(@"^\s*(//|\*|/\*)|Debug\.Log|LogWarning|LogError|throw new",
            RegexOptions.CultureInvariant);
        private static readonly Regex LuaLogLine = new Regex(@"\bffxu\.log\s*\(", RegexOptions.CultureInvariant);
        private static readonly Regex LuaUnicodeEscape = new Regex(@"\\u\{([0-9A-Fa-f]{1,6})\}", RegexOptions.CultureInvariant);

        [Test]
        public void EveryUiSymbolIsWarmedOrKnownMissingFromLato()
        {
            string runtime = Path.GetFullPath(Path.Combine(Application.dataPath, "FFXU", "Runtime"));
            var files = new[] { "UI", "Operations", "Modding", "Saves" }
                .SelectMany(d => Directory.GetFiles(Path.Combine(runtime, d), "*.cs", SearchOption.AllDirectories))
                .Where(f => !Path.GetFileName(f).Contains("SelfTest"))
                .ToArray();
            Assert.That(files.Length, Is.GreaterThan(100), "expected FFXU's UI sources");

            var missing = new SortedDictionary<char, string>();
            foreach (string path in files)
            {
                string fileName = Path.GetFileName(path);
                string[] lines = File.ReadAllLines(path);
                for (int i = 0; i < lines.Length; i++)
                {
                    if (!HasSymbol(lines[i]) || CSharpSkipped.IsMatch(lines[i])) continue;
                    // PauseView.LanguageGlyphs lists per-language Western warm-up tables (validated by its own test).
                    if (fileName == "PauseView.cs" && lines[i].TrimStart().StartsWith("\"", StringComparison.Ordinal) && lines[i].Contains("=>"))
                        continue;
                    foreach (Match m in CSharpLiteral.Matches(lines[i]))
                        RecordUnwarmed(m.Value, $"{fileName}:{i + 1}", missing);
                }
            }
            Assert.That(missing.Select(p => $"'{p.Key}' U+{(int)p.Key:X4} at {p.Value}"), Is.Empty,
                "add the glyph to PauseView.WarmGlyphs (or FallbackGlyphs when Lato lacks it)");
        }

        [Test]
        public void EveryShippedLuaModSymbolIsWarmed()
        {
            string modsDir = Path.GetFullPath(Path.Combine(Application.streamingAssetsPath, "mods"));
            Assert.That(Directory.Exists(modsDir), Is.True, $"expected shipped mods folder at {modsDir}");
            string[] files = Directory.GetFiles(modsDir, "*.lua", SearchOption.AllDirectories);
            Array.Sort(files, StringComparer.Ordinal);
            Assert.That(files.Length, Is.GreaterThanOrEqualTo(2), "expected shipped Lua mod files under StreamingAssets/mods");

            var missing = new SortedDictionary<char, string>();
            foreach (string path in files)
            {
                string rel = Path.GetRelativePath(modsDir, path).Replace('\\', '/');
                ScanLuaSource(File.ReadAllText(path), rel, missing);
            }
            foreach (string toml in Directory.GetFiles(modsDir, "mod.toml", SearchOption.AllDirectories))
            {
                string rel = Path.GetRelativePath(modsDir, toml).Replace('\\', '/');
                var manifest = ModManifest.Parse(File.ReadAllText(toml), null, out _);
                if (manifest != null) RecordUnwarmed(manifest.Name, rel, missing);
            }
            Assert.That(missing.Select(p => $"'{p.Key}' U+{(int)p.Key:X4} at {p.Value}"), Is.Empty,
                "a shipped Lua mod draws an unwarmed glyph; add it to PauseView.WarmGlyphs (or FallbackGlyphs when Lato lacks it)");
        }

        [Test]
        public void LuaModScanCatchesUnwarmedGlyphInStringAndIgnoresCommentsAndLogs()
        {
            string source = string.Join("\n", new[]
            {
                "-- Comment with unwarmed symbol § should be ignored",
                "--[[ Block comment with ♦ should be ignored ]]",
                "ffxu.log(\"Log with unwarmed symbol § ignored\")",
                "ffxu.ui.window(\"t\", { title = \"Ok ·\", items = { {'text', 'Need §'} } })",
                "local s = [[Multi-line ♦ text]]",
            });
            var missing = new SortedDictionary<char, string>();
            ScanLuaSource(source, "sample/main.lua", missing);
            Assert.That(missing.Keys, Is.EquivalentTo(new[] { '§', '♦' }));
            Assert.That(missing['§'], Is.EqualTo("sample/main.lua:4"));
            Assert.That(missing['♦'], Is.EqualTo("sample/main.lua:5"));
        }

        /// <summary>
        /// Build 298: the multiplayer mod's tables of what it strips from others' names and chat hold control characters,
        /// zero-width and text-direction marks and line separators. They draw nothing, so there is no glyph to warm; a
        /// symbol that is drawn is still caught beside them, written as an escape or as itself.
        /// </summary>
        [Test]
        public void LuaModScanIgnoresCharactersThatDrawNothingAndStillCatchesSymbolsBesideThem()
        {
            string source = string.Join("\n", new[]
            {
                "local SHOWN = { [\"\\u{80}\"] = \" \", [\"\\u{9F}\"] = \" \", [\"\\u{2028}\"] = \" \", [\"\\u{2029}\"] = \" \" }",
                "local GONE = \"\\u{200B}\\u{200D}\\u{202E}\\u{2060}\\u{2069}\\u{FEFF}\"",
                "local raw = \"a\u0085b\u200Bc\u2028d\uFEFFe\"",
                "local drawn = \"\\u{200B}\\u{A7}\\u{FEFF}\"",
                "local drawn_raw = \"\u200B♦\u2028\"",
            });
            var missing = new SortedDictionary<char, string>();
            ScanLuaSource(source, "sample/strip.lua", missing);
            Assert.That(missing.Keys.Select(c => $"U+{(int)c:X4}"), Is.EquivalentTo(new[] { "U+00A7", "U+2666" }));
            Assert.That(missing['§'], Is.EqualTo("sample/strip.lua:4"));
            Assert.That(missing['♦'], Is.EqualTo("sample/strip.lua:5"));
        }

        [Test]
        public void FallbackGlyphsAreNotAlsoLatoGlyphs()
        {
            Assert.That(PauseView.FallbackGlyphs.Where(c => PauseView.WarmGlyphs.IndexOf(c) >= 0), Is.Empty);
        }

        [Test]
        public void WesternLanguageGlyphsStayNonCjkAndDoNotOverlapBaseLists()
        {
            foreach (string code in new[] { "de", "fr", "it", "sp", "es" })
            {
                string glyphs = PauseView.LanguageGlyphs(code);
                Assert.That(glyphs, Is.Not.Empty, $"expected Western game-text glyphs for {code}");
                Assert.That(glyphs.Distinct().Count(), Is.EqualTo(glyphs.Length), $"duplicate glyph in {code}");
                Assert.That(glyphs.Where(c => c < 0x80 || IsCjk(c)), Is.Empty, $"ASCII or CJK glyph in {code}");
                Assert.That(glyphs.Where(c => PauseView.WarmGlyphs.IndexOf(c) >= 0 || PauseView.FallbackGlyphs.IndexOf(c) >= 0),
                    Is.Empty, $"glyph in {code} already covered by base lists");
            }
            Assert.That(PauseView.LanguageGlyphs("es"), Is.EqualTo(PauseView.LanguageGlyphs("sp")));
            foreach (string cjk in new[] { "jp", "kr", "ch", "us", "en" })
                Assert.That(PauseView.LanguageGlyphs(cjk), Is.Empty, $"{cjk} must not add extra Lato glyphs");
        }

        [Test]
        public void BootAndLanguageGlyphWarmUpSpreadsAcrossMultipleUpdates()
        {
            var ttf = Resources.Load<Font>("Lato-Regular");
            Assert.That(ttf, Is.Not.Null, "Lato-Regular resource must exist");
            foreach (string lang in new[] { "de", "es" })
            {
                var font = UnityEngine.TextCore.Text.FontAsset.CreateFontAsset(ttf);
                var go = new GameObject("UiWarmGlyphsTests host");
                PauseView? view = null;
                try
                {
                    var ui = go.AddComponent<Ui>();
                    var root = new UnityEngine.UIElements.VisualElement();
                    view = new PauseView(root, ui);
                    string expected = PauseView.WarmGlyphs + PauseView.LanguageGlyphs(lang);

                    view.WarmUp(font, lang);
                    Assert.That(view.HasPendingGlyphWarm, Is.True, $"{lang}: WarmUp must queue glyphs instead of rasterizing all in one update");
                    Assert.That(view.WarmGlyphsSteps, Is.EqualTo(0), $"{lang}: no slice warmed synchronously inside WarmUp");
                    Assert.That(font.characterTable.Count, Is.EqualTo(0), $"{lang}: atlas empty before first WarmTick");

                    int steps = 0;
                    while (view.HasPendingGlyphWarm && steps < 200)
                    {
                        int before = font.characterTable.Count;
                        view.WarmTickForTest();
                        int added = font.characterTable.Count - before;
                        Assert.That(added, Is.LessThanOrEqualTo(PauseView.WarmGlyphSliceSize),
                            $"{lang}: step {steps} added {added} glyphs, over slice size {PauseView.WarmGlyphSliceSize}");
                        steps++;
                    }
                    int expectedGlyphSteps = (expected.Length + PauseView.WarmGlyphSliceSize - 1) / PauseView.WarmGlyphSliceSize;
                    Assert.That(view.HasPendingGlyphWarm, Is.False, $"{lang}: all queued glyphs warmed");
                    Assert.That(view.WarmGlyphsSteps, Is.EqualTo(expectedGlyphSteps), $"{lang}: glyph slices spread across expected updates");

                    var present = new HashSet<uint>();
                    for (int i = 0; i < font.characterTable.Count; i++) present.Add(font.characterTable[i].unicode);
                    foreach (char c in expected)
                        Assert.That(present.Contains(c), Is.True, $"{lang}: missing warmed glyph '{c}' (U+{(int)c:X4})");

                    // Switching to another Western language also spreads over updates rather than warming all at once.
                    string other = lang == "de" ? "es" : "de";
                    string otherGlyphs = PauseView.LanguageGlyphs(other);
                    view.WarmLanguageGlyphs(font, other);
                    Assert.That(view.HasPendingGlyphWarm, Is.True, $"{other}: language switch queues glyphs");
                    int switchSteps = 0;
                    while (view.HasPendingGlyphWarm && switchSteps < 50)
                    {
                        int before = font.characterTable.Count;
                        view.WarmTickForTest();
                        int added = font.characterTable.Count - before;
                        Assert.That(added, Is.LessThanOrEqualTo(PauseView.WarmGlyphSliceSize),
                            $"{other}: language switch step {switchSteps} added {added} glyphs");
                        switchSteps++;
                    }
                    Assert.That(switchSteps, Is.GreaterThanOrEqualTo(2), $"{other}: language switch spans multiple updates");
                    present.Clear();
                    for (int i = 0; i < font.characterTable.Count; i++) present.Add(font.characterTable[i].unicode);
                    foreach (char c in otherGlyphs)
                        Assert.That(present.Contains(c), Is.True, $"{other}: missing language-switch glyph '{c}' (U+{(int)c:X4})");
                }
                finally
                {
                    view?.Dispose();
                    UnityEngine.Object.DestroyImmediate(go);
                    TextCoreTestFonts.Destroy(font);
                }
            }
        }

        /// <summary>Review of B269: a menu opened before the slices finish takes every queued glyph in one call.</summary>
        [Test]
        public void AMenuOpenedBeforeTheSlicesFinishWarmsTheRestAtOnce()
        {
            var ttf = Resources.Load<Font>("Lato-Regular");
            Assert.That(ttf, Is.Not.Null, "Lato-Regular resource must exist");
            var font = UnityEngine.TextCore.Text.FontAsset.CreateFontAsset(ttf);
            var go = new GameObject("UiWarmGlyphsTests early open");
            PauseView? view = null;
            try
            {
                var ui = go.AddComponent<Ui>();
                view = new PauseView(new UnityEngine.UIElements.VisualElement(), ui);
                string expected = PauseView.WarmGlyphs + PauseView.LanguageGlyphs("de");
                view.WarmUp(font, "de");
                for (int i = 0; i < 3; i++) view.WarmTickForTest(); // step 0 and two slices
                Assert.That(view.HasPendingGlyphWarm, Is.True, "glyphs still queued after two slices");
                int before = font.characterTable.Count;
                view.FlushGlyphWarm();
                Assert.That(view.HasPendingGlyphWarm, Is.False, "the fallback empties the queue");
                Assert.That(view.GlyphFlushes, Is.EqualTo(1), "one synchronous batch");
                Assert.That(view.GlyphFlushAdded, Is.EqualTo(font.characterTable.Count - before));
                var present = new HashSet<uint>();
                for (int i = 0; i < font.characterTable.Count; i++) present.Add(font.characterTable[i].unicode);
                foreach (char c in expected)
                    Assert.That(present.Contains(c), Is.True, $"missing '{c}' (U+{(int)c:X4}) after the fallback");
                view.FlushGlyphWarm();
                Assert.That(view.GlyphFlushes, Is.EqualTo(1), "nothing queued: no second batch");
            }
            finally
            {
                view?.Dispose();
                UnityEngine.Object.DestroyImmediate(go);
                TextCoreTestFonts.Destroy(font);
            }
        }

        /// <summary>
        /// Scans Lua source for non-ASCII, non-CJK glyphs in string literals (<c>"..."</c>, <c>'...'</c>,
        /// <c>[[...]]</c>), skipping Lua comments and <c>ffxu.log(...)</c> lines.
        /// </summary>
        internal static void ScanLuaSource(string source, string label, SortedDictionary<char, string> missing)
        {
            int i = 0, line = 1, n = source.Length;
            while (i < n)
            {
                char ch = source[i];
                if (ch == '\n') { line++; i++; continue; }

                // Line or block comment: -- or --[=*[ ... ]=*]
                if (ch == '-' && i + 1 < n && source[i + 1] == '-')
                {
                    i += 2;
                    int eq = LongBracketEquals(source, i);
                    if (eq >= 0)
                    {
                        i += eq + 2;
                        SkipLongBracket(source, ref i, ref line, eq, null, label, missing);
                    }
                    else
                    {
                        while (i < n && source[i] != '\n') i++;
                    }
                    continue;
                }

                // Long bracket string literal: [=*[ ... ]=*]
                int strEq = LongBracketEquals(source, i);
                if (strEq >= 0)
                {
                    int startLine = line;
                    bool logLine = IsLuaLogLine(source, i);
                    i += strEq + 2;
                    SkipLongBracket(source, ref i, ref line, strEq, logLine ? null : label, $"{label}:{startLine}", missing);
                    continue;
                }

                // Quoted string literal: "..." or '...'
                if (ch == '"' || ch == '\'')
                {
                    char quote = ch;
                    int startLine = line;
                    bool logLine = IsLuaLogLine(source, i);
                    int start = ++i;
                    while (i < n)
                    {
                        if (source[i] == '\\' && i + 1 < n)
                        {
                            if (source[i + 1] == '\n') line++;
                            i += 2;
                            continue;
                        }
                        if (source[i] == quote) break;
                        if (source[i] == '\n') line++;
                        i++;
                    }
                    if (!logLine)
                    {
                        string text = source.Substring(start, i - start);
                        RecordLuaString(text, $"{label}:{startLine}", missing);
                    }
                    if (i < n && source[i] == quote) i++;
                    continue;
                }

                i++;
            }
        }

        private static bool IsLuaLogLine(string source, int pos)
        {
            int lineStart = pos;
            while (lineStart > 0 && source[lineStart - 1] != '\n') lineStart--;
            int lineEnd = pos;
            while (lineEnd < source.Length && source[lineEnd] != '\n') lineEnd++;
            return LuaLogLine.IsMatch(source.Substring(lineStart, lineEnd - lineStart));
        }

        private static int LongBracketEquals(string source, int pos)
        {
            if (pos >= source.Length || source[pos] != '[') return -1;
            int j = pos + 1;
            while (j < source.Length && source[j] == '=') j++;
            if (j < source.Length && source[j] == '[') return j - pos - 1;
            return -1;
        }

        private static void SkipLongBracket(string source, ref int i, ref int line, int eq,
            string? recordFile, string location, SortedDictionary<char, string> missing)
        {
            int start = i, n = source.Length;
            while (i < n)
            {
                if (source[i] == '\n') { line++; i++; continue; }
                if (source[i] == ']')
                {
                    int j = i + 1;
                    int k = 0;
                    while (k < eq && j < n && source[j] == '=') { j++; k++; }
                    if (k == eq && j < n && source[j] == ']')
                    {
                        if (recordFile != null) RecordUnwarmed(source.Substring(start, i - start), location, missing);
                        i = j + 1;
                        return;
                    }
                }
                i++;
            }
            if (recordFile != null) RecordUnwarmed(source.Substring(start, n - start), location, missing);
        }

        private static void RecordLuaString(string literal, string location, SortedDictionary<char, string> missing)
        {
            RecordUnwarmed(literal, location, missing);
            foreach (Match m in LuaUnicodeEscape.Matches(literal))
            {
                if (int.TryParse(m.Groups[1].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int cp)
                    && cp >= 0x80 && cp <= 0xFFFF)
                {
                    RecordChar((char)cp, location, missing);
                }
            }
        }

        /// <summary>Whether a line has a character <see cref="RecordChar"/> would look at (none under 0x80).</summary>
        private static bool HasSymbol(string line)
        {
            foreach (char c in line) if (c >= 0x80) return true;
            return false;
        }

        private static void RecordUnwarmed(string text, string location, SortedDictionary<char, string> missing)
        {
            foreach (char c in text) RecordChar(c, location, missing);
        }

        private static void RecordChar(char c, string location, SortedDictionary<char, string> missing)
        {
            if (c >= 0x80 && !IsCjk(c) && !DrawsNothing(c) && PauseView.WarmGlyphs.IndexOf(c) < 0 && PauseView.FallbackGlyphs.IndexOf(c) < 0
                && !missing.ContainsKey(c))
            {
                missing[c] = location;
            }
        }

        // Control characters, zero-width and text-direction marks, line and paragraph separators: no font has a glyph to warm.
        private static bool DrawsNothing(char c) =>
            char.IsControl(c) || CharUnicodeInfo.GetUnicodeCategory(c) is UnicodeCategory.Format
                or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator;

        // Japanese/Korean/Chinese text and full-width forms come from the CJK fallback fonts loaded per language.
        private static bool IsCjk(char c) =>
            (c >= 0x2E80 && c <= 0x9FFF) || (c >= 0xAC00 && c <= 0xD7AF) || (c >= 0xFF00 && c <= 0xFFEF);
    }
}
