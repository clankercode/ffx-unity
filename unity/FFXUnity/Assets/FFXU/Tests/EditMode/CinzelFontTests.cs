// FFXU (lane B491, boss-bars-nits): the HUD's Cinzel advance table (HudGeom.CinzelUpperEm, measured from the bundled
// Cinzel-Bold.ttf) is pinned to that font file. The test reads the font's own tables (head, hhea, maxp, hmtx and a Unicode
// cmap), so a font swapped under the same name, or a retyped table, fails here instead of silently squeezing plate names
// and spacing float words by wrong widths (review B429, follow-up 5).
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using FFXU.Modding;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests.EditMode
{
    public class CinzelFontTests
    {
        private static string BundledFont(string file) =>
            Path.GetFullPath(Path.Combine(Application.dataPath, "FFXU", "Runtime", "UI", "Resources", file));

        // Each capital's table entry is its advance in the bundled font, to the hundredth of an em (the table's two
        // decimals). The letters must all be in the font: a cmap that lost them is a swap too.
        [Test]
        public void CinzelAdvanceTableIsTheBundledFontsHmtx()
        {
            TrueTypeFont font = TrueTypeFont.Read(File.ReadAllBytes(BundledFont("Cinzel-Bold.ttf")));
            TestContext.WriteLine($"Cinzel-Bold.ttf: unitsPerEm {font.UnitsPerEm}, glyphs {font.GlyphCount}, hmtx metrics {font.HMetricCount}");
            Assert.That(font.UnitsPerEm, Is.GreaterThan(0));
            float maxDiff = 0f;
            int measured = 0;
            for (char c = 'A'; c <= 'Z'; c++)
            {
                float table = HudGeom.CinzelMeasuredAdvanceEm(c);
                float hmtx = font.AdvanceEm(c);
                Assert.That(float.IsNaN(hmtx), Is.False, $"{c}: the font's cmap has the letter");
                Assert.That(table, Is.EqualTo(hmtx).Within(0.0051f), $"{c}: the table says {table:0.00} em, the font's hmtx {hmtx:0.0000} em");
                maxDiff = Mathf.Max(maxDiff, Mathf.Abs(table - hmtx));
                measured++;
            }
            Assert.That(measured, Is.EqualTo(26));
            TestContext.WriteLine($"Cinzel-Bold.ttf: 26 capitals, max |table - hmtx| {maxDiff:0.0000} em");

            // Only the capitals are measured; the rest of CinzelAdvanceEm is estimated
            Assert.That(float.IsNaN(HudGeom.CinzelMeasuredAdvanceEm('a')), Is.True, "the lower case is not in the measured table");
            Assert.That(float.IsNaN(HudGeom.CinzelMeasuredAdvanceEm(' ')), Is.True, "the space is not in the measured table");
            Assert.That(float.IsNaN(HudGeom.CinzelMeasuredAdvanceEm('Ä')), Is.True, "a letter outside A..Z is not in the measured table");
            Assert.That(HudGeom.CinzelAdvanceEm('W'), Is.EqualTo(HudGeom.CinzelMeasuredAdvanceEm('W')), "the layout reads the pinned table");
        }

        // What a swap looks like: the same letters read from another bundled font do not pass the pin. If this ever
        // passed, the first test would not catch a font swapped under the name.
        [TestCase("Lato-Bold.ttf")]
        [TestCase("BarlowSemiCondensed-Bold.ttf")]
        [TestCase("Rubik-SemiBold.ttf")]
        public void AnotherFontsHmtxDoesNotPassTheCinzelPin(string file)
        {
            TrueTypeFont other = TrueTypeFont.Read(File.ReadAllBytes(BundledFont(file)));
            int differ = 0, widest = 0;
            for (char c = 'A'; c <= 'Z'; c++)
            {
                float hmtx = other.AdvanceEm(c);
                if (float.IsNaN(hmtx) || Mathf.Abs(HudGeom.CinzelMeasuredAdvanceEm(c) - hmtx) > 0.0051f) differ++;
                if (!float.IsNaN(hmtx) && Mathf.Abs(HudGeom.CinzelMeasuredAdvanceEm(c) - hmtx) > 0.05f) widest++;
            }
            TestContext.WriteLine($"{file}: unitsPerEm {other.UnitsPerEm}, {differ} of 26 capitals differ, {widest} by more than 0.05 em");
            // measured: Lato 25, Barlow 26, Rubik 25 of 26 capitals fall outside the pin's tolerance
            Assert.That(differ, Is.GreaterThanOrEqualTo(20), file + ": a swapped font fails the pin on most capitals");
        }

        // The reader itself, on a file it is known to read: the reader's hmtx answers agree with an independent reading
        // of the same tables done for this lane (a Python parse of Cinzel-Bold.ttf), for a spread of letters.
        [Test]
        public void TrueTypeReaderAgreesWithAnIndependentReadingOfCinzel()
        {
            TrueTypeFont font = TrueTypeFont.Read(File.ReadAllBytes(BundledFont("Cinzel-Bold.ttf")));
            // glyph id / advance in units, from the Python reading of the same file (unitsPerEm 1000)
            Assert.That(font.UnitsPerEm, Is.EqualTo(1000));
            Assert.That(font.GlyphCount, Is.EqualTo(548));
            Assert.That(font.HMetricCount, Is.EqualTo(548));
            var known = new Dictionary<char, (int Glyph, int Advance)>
            {
                ['A'] = (1, 717), ['I'] = (38, 387), ['M'] = (56, 953), ['W'] = (100, 971), ['Z'] = (111, 661),
            };
            foreach (var kv in known)
                Assert.That(font.AdvanceEm(kv.Key), Is.EqualTo(kv.Value.Advance / 1000f).Within(1e-6f), kv.Key.ToString());
            Assert.That(font.AdvanceEm('£'), Is.EqualTo(font.AdvanceUnits('£') / 1000f).Within(1e-6f), "em is units over units per em");
        }
    }

    /// <summary>
    /// What a test needs from a TrueType or OpenType font file: its units per em and a character's advance width in em,
    /// read from the table directory and the <c>head</c>, <c>hhea</c>, <c>maxp</c>, <c>hmtx</c> tables, with the glyph id
    /// from a Unicode <c>cmap</c> subtable (format 4 or 12). Big-endian, as the format is.
    /// </summary>
    internal sealed class TrueTypeFont
    {
        private readonly byte[] _data;
        private readonly Dictionary<string, (int Offset, int Length)> _tables = new Dictionary<string, (int Offset, int Length)>(StringComparer.Ordinal);
        private readonly int _cmap, _cmapFormat;

        private TrueTypeFont(byte[] data)
        {
            _data = data;
            uint sfnt = U32(0);
            Assert.That(sfnt == 0x00010000u || sfnt == 0x4F54544Fu /* 'OTTO' */ || sfnt == 0x74727565u /* 'true' */, Is.True,
                $"a TrueType or OpenType file (sfnt version 0x{sfnt:X8})");
            int tables = U16(4);
            Assert.That(tables, Is.GreaterThan(0));
            for (int i = 0; i < tables; i++)
            {
                int at = 12 + i * 16;
                string tag = Encoding.ASCII.GetString(_data, at, 4);
                _tables[tag] = ((int)U32(at + 8), (int)U32(at + 12));
            }
            UnitsPerEm = U16(Table("head") + 18);
            GlyphCount = U16(Table("maxp") + 4);
            HMetricCount = U16(Table("hhea") + 34);
            int cmap = Table("cmap");
            int subtables = U16(cmap + 2);
            _cmap = -1;
            for (int i = 0; i < subtables && _cmap < 0; i++)
            {
                int at = cmap + 4 + i * 8;
                int platform = U16(at), encoding = U16(at + 2);
                int sub = cmap + (int)U32(at + 4);
                int format = U16(sub);
                bool unicode = (platform == 3 && (encoding == 1 || encoding == 10)) || (platform == 0 && (encoding == 3 || encoding == 4));
                if (unicode && (format == 4 || format == 12))
                {
                    _cmap = sub;
                    _cmapFormat = format;
                }
            }
            Assert.That(_cmap, Is.GreaterThanOrEqualTo(0), "a Unicode cmap subtable (format 4 or 12)");
        }

        public int UnitsPerEm { get; }
        public int GlyphCount { get; }
        /// <summary>How many glyphs have their own hmtx record; the rest share the last one's advance.</summary>
        public int HMetricCount { get; }

        public static TrueTypeFont Read(byte[] data) => new TrueTypeFont(data);

        /// <summary>The glyph id of <paramref name="c"/> in the Unicode cmap, or -1 when the font has no glyph for it.</summary>
        public int GlyphId(int c)
        {
            if (_cmapFormat == 4)
            {
                int segX2 = U16(_cmap + 6), seg = segX2 / 2;
                int ends = _cmap + 14, starts = ends + segX2 + 2, deltas = starts + segX2, ranges = deltas + segX2;
                for (int i = 0; i < seg; i++)
                {
                    int end = U16(ends + i * 2), start = U16(starts + i * 2);
                    if (c < start || c > end) continue;
                    int range = U16(ranges + i * 2);
                    if (range == 0) return ((c + U16(deltas + i * 2)) & 0xFFFF) == 0 ? -1 : (c + U16(deltas + i * 2)) & 0xFFFF;
                    int glyph = U16(ranges + i * 2 + range + (c - start) * 2);
                    return glyph == 0 ? -1 : (glyph + U16(deltas + i * 2)) & 0xFFFF;
                }
                return -1;
            }
            int groups = (int)U32(_cmap + 12);
            for (int i = 0; i < groups; i++)
            {
                int at = _cmap + 16 + i * 12;
                uint start = U32(at), end = U32(at + 4);
                if ((uint)c < start || (uint)c > end) continue;
                uint glyph = U32(at + 8) + (uint)c - start;
                return glyph == 0 ? -1 : (int)glyph;
            }
            return -1;
        }

        /// <summary>The advance width of <paramref name="c"/> in font units, or NaN when the font has no glyph for it.</summary>
        public float AdvanceUnits(char c)
        {
            int glyph = GlyphId(c);
            if (glyph < 0 || UnitsPerEm <= 0) return float.NaN;
            int metric = Math.Min(glyph, Math.Max(0, HMetricCount - 1));
            return U16(Table("hmtx") + metric * 4);
        }

        /// <summary>The advance width of <paramref name="c"/> in em (font units over units per em), or NaN without a glyph.</summary>
        public float AdvanceEm(char c)
        {
            float units = AdvanceUnits(c);
            return float.IsNaN(units) ? units : units / UnitsPerEm;
        }

        private int Table(string tag)
        {
            Assert.That(_tables.TryGetValue(tag, out var table), Is.True, $"the font has a {tag} table");
            Assert.That(table.Offset >= 0 && table.Length >= 0 && (long)table.Offset + table.Length <= _data.Length, Is.True, $"a {tag} table inside the file");
            return table.Offset;
        }

        private ushort U16(int at) => (ushort)((_data[at] << 8) | _data[at + 1]);
        private uint U32(int at) => ((uint)_data[at] << 24) | ((uint)_data[at + 1] << 16) | ((uint)_data[at + 2] << 8) | _data[at + 3];
    }
}
