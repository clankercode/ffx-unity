#nullable enable
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using FFXU.Runtime.UI;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests
{
    /// <summary>
    /// Review of B250: a glyph first drawn after the font warm-up grows the dynamic atlas on that frame (the Triangle
    /// table's "—" cost its first open +45 ms and +7.4 MB). Every symbol FFXU's own UI code writes must be warmed, or be
    /// listed here as one Lato lacks (drawn from a fallback font the warm-up does not reach yet).
    /// </summary>
    public sealed class UiWarmGlyphsTests
    {
        /// <summary>Glyphs not in Lato Regular: they come from the fallback font. Follow-up: warm that font too.</summary>
        private const string NotInLato = "␣▲△▶▼◀◂◆★✓✚";

        private static readonly Regex Literal = new Regex("\"(?:[^\"\\\\\\n]|\\\\.)*\"|'(?:[^'\\\\\\n]|\\\\.)'",
            RegexOptions.CultureInvariant);
        private static readonly Regex Skipped = new Regex(@"^\s*(//|\*|/\*)|Debug\.Log|LogWarning|LogError|throw new",
            RegexOptions.CultureInvariant);

        [Test]
        public void EveryUiSymbolIsWarmedOrKnownMissingFromLato()
        {
            string runtime = Path.GetFullPath(Path.Combine(Application.dataPath, "FFXU", "Runtime"));
            var files = new[] { "UI", "Operations" }
                .SelectMany(d => Directory.GetFiles(Path.Combine(runtime, d), "*.cs", SearchOption.AllDirectories))
                .Where(f => !Path.GetFileName(f).Contains("SelfTest"))
                .ToArray();
            Assert.That(files.Length, Is.GreaterThan(100), "expected FFXU's UI sources");

            var missing = new SortedDictionary<char, string>();
            foreach (string path in files)
            {
                string[] lines = File.ReadAllLines(path);
                for (int i = 0; i < lines.Length; i++)
                {
                    if (Skipped.IsMatch(lines[i])) continue;
                    foreach (Match m in Literal.Matches(lines[i]))
                        foreach (char c in m.Value)
                            if (c >= 0x80 && !IsCjk(c) && PauseView.WarmGlyphs.IndexOf(c) < 0 && NotInLato.IndexOf(c) < 0
                                && !missing.ContainsKey(c))
                                missing[c] = $"{Path.GetFileName(path)}:{i + 1}";
                }
            }
            Assert.That(missing.Select(p => $"'{p.Key}' U+{(int)p.Key:X4} at {p.Value}"), Is.Empty,
                "add the glyph to PauseView.WarmGlyphs (or to NotInLato when Lato lacks it)");
        }

        [Test]
        public void NotInLatoListsNoWarmedGlyph()
        {
            Assert.That(NotInLato.Where(c => PauseView.WarmGlyphs.IndexOf(c) >= 0), Is.Empty);
        }

        // Japanese/Korean/Chinese text and full-width forms come from the CJK fallback fonts loaded per language.
        private static bool IsCjk(char c) =>
            (c >= 0x2E80 && c <= 0x9FFF) || (c >= 0xAC00 && c <= 0xD7AF) || (c >= 0xFF00 && c <= 0xFFEF);
    }
}
