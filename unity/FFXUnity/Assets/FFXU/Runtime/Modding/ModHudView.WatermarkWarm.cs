// FFXU (lane B494, watermark-font-prewarm): the HUD view warms the watermarks a mod declares before they first show.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using FFXU.Runtime.UI;
using UnityEngine;
using Unity.Profiling;
using UnityEngine.TextCore.LowLevel;
using UnityEngine.TextCore.Text;
using Debug = UnityEngine.Debug;

namespace FFXU.Modding
{
    public sealed partial class ModHudView
    {
        // A watermark (ffxu.draw.text with watermark = true) draws from a second asset of its font (64 pt, 24 px
        // padding, 1024x1024) on a label of its own: a container with a blur filter, a stroke label and eight ring
        // copies. Until lane B494 all of that was first made on the frame the word was first placed. B491 measured
        // 20-33 ms of main-thread work when FINAL FORM first showed, against 4.4-7.5 ms for the frames around it, and
        // guessed the font; B494 measured both parts (the font was the smaller).
        // Mods declare a watermark before it shows (the bundled boss-bars from the battle's first frame, two forms
        // early), so the view now pays both before the word is first drawn:
        // - Every frame from the declaration it adds a few of the characters the watermark can draw to its font asset:
        //   the text as declared, then its upper- and lower-case forms (a mod may switch `uppercase`), then the digits
        //   and thousands comma of a count. Each character is tried once: the asset keeps it, or it is remembered as
        //   one the asset cannot take (a fallback font draws it). So a warm text costs its characters' table lookups
        //   per frame and allocates nothing. A draw that still finds a character missing (the watermark showed before
        //   its warm-up ended) adds the text's missing characters at once, as before, and the boss-bars self-test
        //   prints how many (ModFontRegistry.WatermarkCharactersAddedOnDraw).
        // - Once the font is warm, it draws the watermark once, unseen (WatermarkPrepareOpacity), in the place and at
        //   the size it will have. That frame makes the label, lays its nine texts out and draws the blur filter for the
        //   first time. The first real draw then takes that same label (PlaceLabel prefers the one prepared for the
        //   word) and changes only its opacity. Once per font and text; a watermark that is drawn is never prepared.
        // When a warm-up has gone quiet the view logs what it took, and each preparation's frame is timed for its own line.

        /// <summary>
        /// Main-thread time one frame's warm-up may take after its first character; a frame with a character to add
        /// always adds at least one, so every declared watermark is warm a few frames after it is declared.
        /// </summary>
        public const double WatermarkWarmBudgetMs = 0.75;

        /// <summary>
        /// The opacity a watermark is prepared at: just above the HUD's cut-off for drawing a text at all (0.002), the
        /// opacity the first frame of a fade draws at. Nothing shows at it.
        /// </summary>
        public const float WatermarkPrepareOpacity = 0.0025f;

        private const string WarmCountChars = "0123456789,"; // what HudTextFormat.CachedNumber draws

        /// <summary>Characters this view's warm-up added to watermark font assets since the view was made.</summary>
        public int WatermarkWarmAdded { get; private set; }

        /// <summary>Labels made for watermarks (lane B494: tests that a prepared one is all a word needs).</summary>
        public int WatermarkLabelsMade { get; private set; }

        /// <summary>Rings of copies made on watermark labels.</summary>
        public int WatermarkRingSetsMade { get; private set; }

        /// <summary>Times a watermark was drawn once, unseen, to prepare its label.</summary>
        public int WatermarkLabelsPrepared { get; private set; }

        private int _warmTick;
        private bool _preparedThisTick;

        // A warm-up is under way from its first character or preparation until a frame finds nothing left to do; what it
        // took is logged then, once per font.
        private bool _warmBusy, _warmQuiet;
        private readonly List<string> _warmFonts = new List<string>(2);

        private PrepareProbe _probe;

        /// <summary>
        /// Lane B494: adds to each declared watermark's font asset the characters it can draw that the asset lacks,
        /// a few per frame. Runs every frame from the frame a mod declares a watermark, before anything is placed.
        /// </summary>
        public void WarmWatermarkFonts()
        {
            _warmTick++;
            StepPrepareProbe();
            if (_warmBusy && _warmQuiet) LogWarmReport();
            _preparedThisTick = false;

            bool complete = true, added = false;
            var texts = _host != null ? _host.HudTexts : null;
            if (texts != null && texts.Count != 0)
            {
                long budgetEnd = 0;
                bool timed = false;
                for (int i = 0; i < texts.Count && complete; i++)
                {
                    var t = texts[i];
                    if (t == null || !t.Watermark || string.IsNullOrEmpty(t.Text) || !_texts.TryGetValue(t, out var ts)) continue;
                    var asset = ModFontRegistry.ResolveWatermarkAsset(t.Font);
                    if (asset == null || asset.atlasPopulationMode != AtlasPopulationMode.Dynamic) continue;
                    string upper = CachedCase(t.Text, true, ref ts.WarmUpperSrc, ref ts.WarmUpper);
                    string lower = CachedCase(t.Text, false, ref ts.WarmLowerSrc, ref ts.WarmLower);
                    var table = asset.characterLookupTable;
                    for (int v = 0; v < 4 && complete; v++)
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
                            else if (Stopwatch.GetTimestamp() > budgetEnd) { complete = false; break; } // the rest waits for the next frame
                            if (ModFontRegistry.AddWatermarkCharacter(t.Font, c))
                            {
                                WatermarkWarmAdded++;
                                added = true;
                                NoteWarmFont(t.Font);
                            }
                        }
                    }
                }
            }
            _warmQuiet = complete && !added;
        }

        // Names a font whose warm-up a draw added to: its report is logged once the warm-up has gone quiet.
        private void NoteWarmFont(string font)
        {
            _warmBusy = true;
            for (int i = 0; i < _warmFonts.Count; i++)
                if (string.Equals(_warmFonts[i], font, StringComparison.Ordinal)) return;
            _warmFonts.Add(font);
        }

        private void LogWarmReport()
        {
            for (int i = 0; i < _warmFonts.Count; i++)
            {
                string report = ModFontRegistry.WatermarkWarmReport(_warmFonts[i]);
                if (report != null) Debug.Log("ffx mod-hud: frame " + Time.frameCount + ": " + report);
            }
            _warmFonts.Clear();
            _warmBusy = false;
        }

        /// <summary>
        /// Lane B494: draws the first watermark of a group just drawn that is declared, warm and not drawn this frame,
        /// once and unseen, so that its first real draw finds its label made and laid out. At most one a frame.
        /// </summary>
        private void PrepareWatermarkLabel(GroupState gs)
        {
            if (_preparedThisTick) return;
            var texts = gs.Texts;
            for (int i = 0; i < texts.Count; i++)
            {
                var t = texts[i];
                if (t == null || !t.Watermark || string.IsNullOrEmpty(t.Text) || !_texts.TryGetValue(t, out var ts)) continue;
                if (ts.WmPlacedTick == _warmTick) continue; // drawn this frame
                if (ts.PreparedUpper == t.Uppercase && string.Equals(ts.PreparedSrc, t.Text, StringComparison.Ordinal)
                    && string.Equals(ts.PreparedFont, t.Font, StringComparison.Ordinal))
                    continue; // once per font and text
                string text = t.Uppercase ? CachedUpper(t.Text, ref ts.CachedUpperSrc, ref ts.CachedUpper) : t.Text;
                if (!ModFontRegistry.WatermarkHasCharacters(t.Font, text)) continue; // its glyphs first

                TextMetrics(t, gs, out float fontSize, out float ls, out bool isCinzel, out float x, out float y);
                float textScale = ComputeTextScale(t, gs.DrawnRect, gs.Scale, text, fontSize, ls, isCinzel, out _);
                float drawSize = fontSize * textScale;
                long b0 = ModFontRegistry.ManagedBytesAllocated();
                long t0 = Stopwatch.GetTimestamp();
                PlaceLabel(text, t.Font, drawSize, ls * textScale, t.Color, WatermarkPrepareOpacity, x,
                    y - drawSize * (isCinzel ? 0.97f : 0.94f), t.Align, t.Outline, true, 1f, 1f, 0f, underLayer: true);
                double ms = (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency;
                long now = ModFontRegistry.ManagedBytesAllocated();
                long bytes = b0 >= 0 && now >= b0 ? now - b0 : -1;

                ts.PreparedSrc = t.Text;
                ts.PreparedFont = t.Font;
                ts.PreparedUpper = t.Uppercase;
                WatermarkLabelsPrepared++;
                _preparedThisTick = true;
                _warmBusy = true;
                _warmQuiet = false;
                BeginPrepareProbe(text, ms, bytes);
                return;
            }
        }

        private static string CachedCase(string src, bool upper, ref string cachedSrc, ref string cached)
        {
            if (cached != null && string.Equals(cachedSrc, src, StringComparison.Ordinal)) return cached;
            cachedSrc = src;
            cached = upper ? src.ToUpperInvariant() : src.ToLowerInvariant();
            return cached;
        }

        // ---- The prepared frame's cost --------------------------------------------------------------------------------------
        //
        // The frame-time recorders report a few frames late (BossBarsHitchLine measures how many), so the prepared frame
        // cannot be read off directly. The probe keeps what the main-thread recorder gave for each of its first rows
        // (work minus the present wait; a few frames behind), the length of the prepared frame and the eight after it
        // (Time.unscaledDeltaTime of the next frame), and the most work of the twenty rows after those.

        private const int ProbeRows = 14, ProbeFrameLengths = 9, ProbeLaterFrames = 20;

        private struct PrepareProbe
        {
            internal ProfilerRecorder Work, Wait;
            internal int Ticks;
            internal double[] Rows, FrameLengths;
            internal double Later, PlaceMs;
            internal long Bytes;
            internal int Frame;
            internal string Text;
        }

        private void BeginPrepareProbe(string text, double placeMs, long bytes)
        {
            if (!Application.isPlaying) return;
            _probe.Work = Recorder("CPU Main Thread Frame Time");
            _probe.Wait = Recorder("CPU Main Thread Present Wait Time");
            _probe.Ticks = ProbeRows + ProbeLaterFrames;
            _probe.Rows = new double[ProbeRows];
            _probe.FrameLengths = new double[ProbeFrameLengths];
            for (int i = 0; i < ProbeRows; i++) _probe.Rows[i] = -1;
            for (int i = 0; i < ProbeFrameLengths; i++) _probe.FrameLengths[i] = -1;
            _probe.Later = -1;
            _probe.PlaceMs = placeMs;
            _probe.Bytes = bytes;
            _probe.Frame = Time.frameCount;
            _probe.Text = text;
        }

        private void StepPrepareProbe()
        {
            if (_probe.Ticks <= 0) return;
            int tick = ProbeRows + ProbeLaterFrames - _probe.Ticks; // 0 on the frame after the preparation
            double work = Ms(_probe.Work), wait = Ms(_probe.Wait);
            if (work > 0)
            {
                double w = work - Math.Max(wait, 0);
                if (tick < ProbeRows) _probe.Rows[tick] = w;
                else if (w > _probe.Later) _probe.Later = w;
            }
            if (tick < ProbeFrameLengths) _probe.FrameLengths[tick] = Time.unscaledDeltaTime * 1000.0; // frame tick - 1
            if (--_probe.Ticks > 0) return;

            var ci = CultureInfo.InvariantCulture;
            Debug.Log("ffx mod-hud: frame " + _probe.Frame.ToString(ci) + ": watermark label prepared: \"" + _probe.Text + "\": "
                + _probe.PlaceMs.ToString("F2", ci) + " ms in the HUD's own code, " + BytesText(_probe.Bytes)
                + "; the main-thread recorder's next " + ProbeRows.ToString(ci) + " rows (a few frames behind): "
                + ValuesText(_probe.Rows)
                + "; the lengths of that frame and the " + (ProbeFrameLengths - 1).ToString(ci) + " after it: "
                + ValuesText(_probe.FrameLengths)
                + "; main work at most " + MsText(_probe.Later) + " ms in the " + ProbeLaterFrames.ToString(ci) + " rows after those");
            if (_probe.Work.Valid) _probe.Work.Dispose();
            if (_probe.Wait.Valid) _probe.Wait.Dispose();
            _probe = default;
        }

        private static string MsText(double ms) => ms < 0 ? "n/a" : ms.ToString("F1", CultureInfo.InvariantCulture);

        private static string ValuesText(double[] values)
        {
            var sb = new System.Text.StringBuilder(values.Length * 8);
            for (int i = 0; i < values.Length; i++)
            {
                if (i > 0) sb.Append(' ');
                sb.Append(MsText(values[i]));
            }
            return sb.ToString();
        }

        private static string BytesText(long bytes) => bytes < 0 ? "n/a" : bytes.ToString(CultureInfo.InvariantCulture) + " B";

        private static double Ms(ProfilerRecorder r) => r.Valid && r.Count > 0 && r.LastValue > 0 ? r.LastValue * 1e-6 : -1;

        private static ProfilerRecorder Recorder(string name)
        {
            try { return ProfilerRecorder.StartNew(ProfilerCategory.Render, name); }
            catch (ArgumentException) { return default; }
        }
    }
}
