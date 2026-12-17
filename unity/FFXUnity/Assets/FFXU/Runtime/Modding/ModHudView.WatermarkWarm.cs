// FFXU (lane B494, watermark-font-prewarm): the HUD view warms the fonts of the watermarks a mod declares.
using System;
using System.Diagnostics;
using FFXU.Runtime.UI;
using UnityEngine;
using UnityEngine.TextCore.LowLevel;
using Debug = UnityEngine.Debug;
using UnityEngine.TextCore.Text;

namespace FFXU.Modding
{
    public sealed partial class ModHudView
    {
        // A watermark (ffxu.draw.text with watermark = true) draws from a second asset of its font (64 pt, 24 px
        // padding, 1024x1024). Until lane B494 the first watermark placed in a session made that asset and rasterised
        // its glyphs on its own frame: 18-33 ms of main-thread work when FINAL FORM first showed (B491's hitch line
        // read that frame's number four frames late; see BossBarsSelfTest).
        // Mods declare a watermark before it shows (the bundled boss-bars from the battle's first frame, two forms
        // early), so every frame the view adds a few of the characters a declared watermark can draw to its font
        // asset: the text as declared, then its upper- and lower-case forms (a mod may switch `uppercase`), then the
        // digits and thousands comma of a count. Each character is tried once: the asset keeps it, or it is remembered
        // as one the asset cannot take (a fallback font draws it). So a warm text costs its characters' table lookups
        // per frame and allocates nothing. A draw that still finds a character missing
        // (the watermark showed before its warm-up ended) adds the text's missing characters at once, as before, and
        // the boss-bars self-test prints how many (ModFontRegistry.WatermarkCharactersAddedOnDraw).

        /// <summary>
        /// Main-thread time one frame's warm-up may take after its first character; a frame with a character to add
        /// always adds at least one, so every declared watermark is warm a few frames after it is declared.
        /// </summary>
        public const double WatermarkWarmBudgetMs = 0.75;

        private const string WarmCountChars = "0123456789,"; // what HudTextFormat.CachedNumber draws

        /// <summary>Characters this view's warm-up added to watermark font assets since the view was made.</summary>
        public int WatermarkWarmAdded { get; private set; }

        /// <summary>Labels made for watermarks (lane B494: tests that a prepared one is all a word needs).</summary>
        public int WatermarkLabelsMade { get; private set; }

        /// <summary>Rings of copies made on watermark labels.</summary>
        public int WatermarkRingSetsMade { get; private set; }

        /// <summary>Times a watermark was drawn once, unseen, to prepare its label.</summary>
        public int WatermarkLabelsPrepared { get; private set; }

        // The font whose warm-up report is due on the next call (a line in the log once the warm-up has gone quiet).
        private string _warmReportFont;

        /// <summary>
        /// Lane B494: adds to each declared watermark's font asset the characters it can draw that the asset lacks,
        /// a few per frame. Runs every frame from the frame a mod declares a watermark, before anything is placed.
        /// </summary>
        public void WarmWatermarkFonts()
        {
            if (_warmReportFont != null)
            {
                string report = ModFontRegistry.WatermarkWarmReport(_warmReportFont);
                _warmReportFont = null;
                if (report != null) Debug.Log("ffx mod-hud: frame " + Time.frameCount + ": " + report);
            }
            var texts = _host != null ? _host.HudTexts : null;
            if (texts == null || texts.Count == 0) return;
            long budgetEnd = 0;
            bool timed = false;
            for (int i = 0; i < texts.Count; i++)
            {
                var t = texts[i];
                if (t == null || !t.Watermark || string.IsNullOrEmpty(t.Text) || !_texts.TryGetValue(t, out var ts)) continue;
                var asset = ModFontRegistry.ResolveWatermarkAsset(t.Font);
                if (asset == null || asset.atlasPopulationMode != AtlasPopulationMode.Dynamic) continue;
                string upper = CachedCase(t.Text, true, ref ts.WarmUpperSrc, ref ts.WarmUpper);
                string lower = CachedCase(t.Text, false, ref ts.WarmLowerSrc, ref ts.WarmLower);
                var table = asset.characterLookupTable;
                for (int v = 0; v < 4; v++)
                {
                    string s = v == 0 ? t.Text : v == 1 ? upper : v == 2 ? lower : WarmCountChars;
                    if (v == 3 && !t.UseCount) break;
                    for (int k = 0; k < s.Length; k++)
                    {
                        char c = s[k];
                        if (table.ContainsKey(c) || char.IsControl(c) || ModFontRegistry.WatermarkCharacterReady(t.Font, c)) continue;
                        if (!timed)
                        {
                            budgetEnd = Stopwatch.GetTimestamp() + (long)(WatermarkWarmBudgetMs * Stopwatch.Frequency / 1000.0);
                            timed = true;
                        }
                        else if (Stopwatch.GetTimestamp() > budgetEnd) return; // the rest waits for the next frame
                        if (ModFontRegistry.AddWatermarkCharacter(t.Font, c))
                        {
                            WatermarkWarmAdded++;
                            _warmReportFont = t.Font;
                        }
                    }
                }
            }
        }

        private static string CachedCase(string src, bool upper, ref string cachedSrc, ref string cached)
        {
            if (cached != null && string.Equals(cachedSrc, src, StringComparison.Ordinal)) return cached;
            cachedSrc = src;
            cached = upper ? src.ToUpperInvariant() : src.ToLowerInvariant();
            return cached;
        }
    }
}
