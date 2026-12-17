// FFXU (lane B494, watermark-font-prewarm): the HUD view warms the watermarks a mod declares before they first show.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using FFXU.Runtime;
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
        //   one the asset cannot take (a fallback font draws it). So a text is scanned, one table lookup per character, on each
        //   frame until every character is ready; from then on its per-text flag ends the scan (lane B521), and nothing in it
        //   allocates. A draw that still finds a character missing (the watermark showed before
        //   its warm-up ended) adds the text's missing characters at once, as before, and the boss-bars self-test
        //   prints how many (ModFontRegistry.WatermarkCharactersAddedOnDraw).
        // - Once the font is warm, it draws the watermark once, unseen (WatermarkPrepareOpacity), in the place and at
        //   the size it will have, on a quiet frame (WatermarkPrepareGate: the battle's first frames are long for the
        //   game's own reasons, and this frame is the label's first blurred draw). That frame makes the label, lays its nine texts out and draws the blur filter for the
        //   first time. The first real draw then takes that same label (PlaceLabel prefers the one prepared for the
        //   word) and changes only its opacity. Once per font, text and count; a watermark that is drawn is never prepared.
        // - Diagnostics are off unless the player asks for them with --watermark-probe (lane B521). With it a warm-up
        //   that has gone quiet logs what it took, and the frame of a preparation and the frame of the label's first real
        //   draw are each timed for their own line. Without it no recorder is started and no line is written.
        //   (--no-watermark-prepare skips the preparations, to compare.)

        /// <summary>
        /// Main-thread time one frame's warm-up may take after its first character; a frame with a character to add
        /// always adds at least one, so every declared watermark is warm a few frames after it is declared.
        /// </summary>
        public const double WatermarkWarmBudgetMs = 0.75;

        /// <summary>Lane B494 (its review): the warm-up's clock for a test of its budget (<see cref="Stopwatch"/> ticks);
        /// null, and so the real clock, in the player.</summary>
        public static Func<long>? WarmClockForTest;

        private static long WarmNow() => WarmClockForTest != null ? WarmClockForTest() : Stopwatch.GetTimestamp();

        /// <summary>
        /// The opacity a watermark is prepared at: just above the HUD's cut-off for drawing a text at all (0.002), the
        /// opacity the first frame of a fade draws at. Nothing shows at it.
        /// </summary>
        public const float WatermarkPrepareOpacity = 0.0025f;

        private const string WarmCountChars = "0123456789,"; // what HudTextFormat.CachedNumber draws

        /// <summary>Characters this view's warm-up added to watermark font assets since the view was made.</summary>
        public int WatermarkWarmAdded { get; private set; }

        /// <summary>Lane B521 (item 6): characters the warm-up scanned (one per table lookup) since the view was made.</summary>
        public long WatermarkWarmScansForTest { get; private set; }

        /// <summary>Labels made for watermarks (lane B494: tests that a prepared one is all a word needs).</summary>
        public int WatermarkLabelsMade { get; private set; }

        /// <summary>Rings of copies made on watermark labels.</summary>
        public int WatermarkRingSetsMade { get; private set; }

        /// <summary>Times a watermark was drawn once, unseen, to prepare its label.</summary>
        public int WatermarkLabelsPrepared { get; private set; }

        private int _warmTick;
        private bool _preparedThisTick;
        private readonly WatermarkPrepareGate _prepareGate = new WatermarkPrepareGate();
        // Lane B494 (its review): a word waited at the gate since the last frame was noted; one that stops waiting
        // (it was drawn for real, or is gone) does not leave its wait behind for the next word
        private bool _gateAsked;

        /// <summary>Lane B521 (item 3): --watermark-probe turns the preparation/first-draw probes and the watermark
        /// log lines on; without it they are off, and nothing of them runs.</summary>
        public const string WatermarkProbeFlag = "watermark-probe";
        public static bool WatermarkProbeEnabled { get; } = GameSettings.Flag(WatermarkProbeFlag);

        /// <summary>The command-line switch that leaves every watermark's label to its first real draw.</summary>
        public const string NoWatermarkPrepareFlag = "no-watermark-prepare";

        /// <summary>
        /// Lane B494: false under <c>--no-watermark-prepare</c>, which skips the labels' preparations so that what they
        /// cost and buy can be compared (the font is still warmed).
        /// </summary>
        public static bool WatermarkPrepareEnabled { get; } = !GameSettings.Flag(NoWatermarkPrepareFlag);

        // A warm-up is under way from its first character or preparation until a frame finds nothing left to do. What
        // it took is logged then, once per font, with the probes only; the bookkeeping ends either way (lane B521).
        private bool _warmBusy, _warmQuiet;
        private readonly List<string> _warmFonts = new List<string>(2);

        /// <summary>Lane B521 (its review): fonts whose warm-up has not yet gone quiet (0 once it has).</summary>
        public int WarmFontsHeldForTest => _warmFonts.Count;

        /// <summary>
        /// Lane B494: adds to each declared watermark's font asset the characters it can draw that the asset lacks,
        /// a few per frame. Runs every frame from the frame a mod declares a watermark, before anything is placed.
        /// </summary>
        public void WarmWatermarkFonts()
        {
            _warmTick++;
            StepProbes();
            if (Application.isPlaying) _prepareGate.Note(Time.unscaledDeltaTime * 1000.0, _gateAsked); // the frame that just ended
            _gateAsked = false;
            if (_warmBusy && _warmQuiet) EndWarmUp();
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
                    // Lane B521 (item 6): a text warm for this cache generation is not scanned again.
                    if (ts.WarmDone && ts.WarmGen == ModFontRegistry.WatermarkWarmGeneration
                        && string.Equals(ts.WarmDoneFont, t.Font, StringComparison.Ordinal)
                        && string.Equals(ts.WarmDoneText, t.Text, StringComparison.Ordinal)
                        && ts.WarmDoneCount == t.UseCount) continue;
                    bool textComplete = true;
                    string upper = CachedCase(t.Text, true, ref ts.WarmUpperSrc, ref ts.WarmUpper);
                    string lower = CachedCase(t.Text, false, ref ts.WarmLowerSrc, ref ts.WarmLower);
                    var table = asset.characterLookupTable;
                    for (int v = 0; v < 4 && complete; v++)
                    {
                        string s = v == 0 ? t.Text : v == 1 ? upper : v == 2 ? lower : WarmCountChars;
                        if (v == 3 && !t.UseCount) break;
                        for (int k = 0; k < s.Length; k++)
                        {
                            WatermarkWarmScansForTest++;
                            char c = s[k];
                            if (table.ContainsKey(c) || char.IsControl(c) || ModFontRegistry.WatermarkCharacterReady(t.Font, c)) continue;
                            textComplete = false;
                            if (!timed)
                            {
                                budgetEnd = WarmNow() + (long)(WatermarkWarmBudgetMs * Stopwatch.Frequency / 1000.0);
                                timed = true;
                            }
                            else if (WarmNow() > budgetEnd) { complete = false; textComplete = false; break; } // the rest waits for the next frame
                            if (ModFontRegistry.AddWatermarkCharacter(t.Font, c))
                            {
                                WatermarkWarmAdded++;
                                added = true;
                                NoteWarmFont(t.Font);
                            }
                        }
                    }
                    if (textComplete)
                    {
                        ts.WarmDone = true;
                        ts.WarmGen = ModFontRegistry.WatermarkWarmGeneration;
                        ts.WarmDoneFont = t.Font;
                        ts.WarmDoneText = t.Text;
                        ts.WarmDoneCount = t.UseCount;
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

        // A warm-up has gone quiet. The report is a diagnostic and comes with the probes only (--watermark-probe); the
        // fonts' names are let go either way, so a view keeps none for its life when they are off.
        private void EndWarmUp()
        {
            if (WatermarkProbeEnabled) { LogWarmReport(); return; }
            _warmFonts.Clear();
            _warmBusy = false;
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
        /// once and unseen, so that its first real draw finds its label made and laid out. At most one a frame. One that
        /// counts (use_count) draws a number, never its text: its label is prepared for the number (lane B521, item 2).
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
                // Lane B521 (item 2): a count draws its number, so its label is prepared for the count, never its text.
                int preparedCount = t.UseCount ? t.CountTarget : int.MinValue;
                if (ts.PreparedCount == preparedCount && ts.PreparedUpper == t.Uppercase
                    && string.Equals(ts.PreparedSrc, t.Text, StringComparison.Ordinal)
                    && string.Equals(ts.PreparedFont, t.Font, StringComparison.Ordinal))
                    continue; // once per font and text (and count)
                string text = t.UseCount
                    ? HudTextFormat.CachedNumber(t.CountTarget, ref ts.CachedCountVal, ref ts.CachedCountStr)
                    : t.Uppercase ? CachedUpper(t.Text, ref ts.CachedUpperSrc, ref ts.CachedUpper) : t.Text;
                if (!ModFontRegistry.WatermarkHasCharacters(t.Font, text)) continue; // its glyphs first

                double ms = 0;
                long bytes = 0;
                if (!WatermarkPrepareEnabled)
                {
                    // --no-watermark-prepare: the label is left to its first real draw. The text is remembered all the
                    // same, so that this is asked once and the first draw's probe runs.
                    ts.PreparedSrc = t.Text;
                    ts.PreparedFont = t.Font;
                    ts.PreparedUpper = t.Uppercase;
                    ts.PreparedCount = preparedCount;
                    ts.PreparedDrawn = false;
                    _preparedThisTick = true;
                    if (WatermarkProbeEnabled) BeginProbe(ProbePrepare, "not prepared (--" + NoWatermarkPrepareFlag + ")", text, -1, 0);
                    return;
                }

                if (Application.isPlaying && !_prepareGate.Open)
                {
                    // That frame is the label's first blurred draw (some 10 ms however quiet the frame), and the first
                    // frames of a battle are long for the game's own reasons: wait for quiet ones.
                    _prepareGate.Arm();
                    _gateAsked = true;
                    return;
                }
                int waited = _prepareGate.Waited;
                _prepareGate.Disarm();

                TextMetrics(t, gs, out float fontSize, out float ls, out bool isCinzel, out float x, out float y);
                float textScale = ComputeTextScale(t, gs.DrawnRect, gs.Scale, text, fontSize, ls, isCinzel, out _);
                float drawSize = fontSize * textScale;
                // Lane B521 (item 4): a suffix draws left of itself; prepare where the real draw places it.
                float drawX = x;
                if (!string.IsNullOrEmpty(t.Suffix))
                {
                    float sSize = Mathf.Max(10f, t.SuffixSize * gs.Scale);
                    float estSuf = EstimateTextWidth(t.Suffix, sSize, 0f);
                    float suffixW = ts.SuffixMeasuredWidth > 1f && Mathf.Abs(ts.SuffixMeasuredWidth - estSuf) < estSuf * 0.6f
                        ? ts.SuffixMeasuredWidth : estSuf;
                    drawX = x - suffixW - 2f * gs.Scale;
                }
                long b0 = ModFontRegistry.ManagedBytesAllocated();
                long t0 = Stopwatch.GetTimestamp();
                PlaceLabel(text, t.Font, drawSize, ls * textScale, t.Color, WatermarkPrepareOpacity, drawX,
                    y - drawSize * (isCinzel ? 0.97f : 0.94f), t.Align, t.Outline, true, 1f, 1f, 0f, underLayer: true, word: ts);
                ms = (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency;
                long now = ModFontRegistry.ManagedBytesAllocated();
                bytes = b0 >= 0 && now >= b0 ? now - b0 : -1;

                ts.PreparedSrc = t.Text;
                ts.PreparedFont = t.Font;
                ts.PreparedUpper = t.Uppercase;
                ts.PreparedCount = preparedCount;
                ts.PreparedDrawn = false;
                WatermarkLabelsPrepared++;
                _preparedThisTick = true;
                _warmBusy = true;
                _warmQuiet = false;
                if (WatermarkProbeEnabled) BeginProbe(ProbePrepare, "prepared", text, ms, bytes, waited);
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

        // ---- The frames around a preparation and around the first draw after it ---------------------------------------------
        //
        // The frame-time recorders report a few frames late (BossBarsHitchLine measures how many), so such a frame cannot
        // be read off directly. Two probes each keep what the main-thread recorder gave for their first rows (work minus
        // the present wait; a few frames behind), the lengths of their own frame and the eight after it (Time
        // .unscaledDeltaTime of the next frame), the managed bytes allocated over the same nine frames, and the most
        // work of the twenty rows after those. One starts when a warm watermark is first found in a drawn group (with its
        // label's preparation, or without under --no-watermark-prepare), the other when that label is first drawn for
        // real. A probe replaced before it is done is dropped.

        private const int ProbeRows = 14, ProbeFrameLengths = 9, ProbeLaterFrames = 20;
        private const int ProbePrepare = 0, ProbeFirstDraw = 1;

        private struct PrepareProbe
        {
            internal ProfilerRecorder Work, Wait;
            internal int Ticks, Waited;
            internal double[] Rows, FrameLengths;
            internal long[] Allocs;
            internal long LastAlloc;
            internal double Later, PlaceMs;
            internal long Bytes;
            internal int Frame;
            internal string What, Text;
        }

        private readonly PrepareProbe[] _probes = new PrepareProbe[2];
        private long _firstDrawAlloc;

        private void BeginProbe(int slot, string what, string text, double placeMs, long bytes, int waited = 0)
        {
            if (!Application.isPlaying) return;
            ref PrepareProbe p = ref _probes[slot];
            if (p.Work.Valid) p.Work.Dispose();
            if (p.Wait.Valid) p.Wait.Dispose();
            p = default;
            p.Waited = waited;
            p.Work = Recorder("CPU Main Thread Frame Time");
            p.Wait = Recorder("CPU Main Thread Present Wait Time");
            p.Ticks = ProbeRows + ProbeLaterFrames;
            p.Rows = new double[ProbeRows];
            p.FrameLengths = new double[ProbeFrameLengths];
            p.Allocs = new long[ProbeFrameLengths];
            for (int i = 0; i < ProbeRows; i++) p.Rows[i] = -1;
            for (int i = 0; i < ProbeFrameLengths; i++) { p.FrameLengths[i] = -1; p.Allocs[i] = -1; }
            p.Later = -1;
            p.PlaceMs = placeMs;
            p.Bytes = bytes;
            p.Frame = Time.frameCount;
            p.What = what;
            p.Text = text;
            p.LastAlloc = ModFontRegistry.ManagedBytesAllocated();
        }

        // Lane B494: the first draw for real of a watermark whose label was prepared (or whose preparation was skipped)
        // starts the second probe; the time from here to EndFirstDrawProbe is the HUD's own code of that draw.
        private long BeginFirstDrawProbe(TextState ts)
        {
            if (!WatermarkProbeEnabled) return 0;
            if (ts.PreparedSrc == null || ts.PreparedDrawn) return 0;
            ts.PreparedDrawn = true;
            _firstDrawAlloc = ModFontRegistry.ManagedBytesAllocated();
            return Stopwatch.GetTimestamp();
        }

        private void EndFirstDrawProbe(TextState ts, string text, long t0)
        {
            if (t0 == 0) return;
            double ms = (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency;
            long now = ModFontRegistry.ManagedBytesAllocated();
            long bytes = now >= 0 && _firstDrawAlloc >= 0 && now >= _firstDrawAlloc ? now - _firstDrawAlloc : -1;
            BeginProbe(ProbeFirstDraw, WatermarkPrepareEnabled ? "first drawn after its preparation" : "first drawn, not prepared",
                text, ms, bytes);
        }

        private void StepProbes()
        {
            if (!WatermarkProbeEnabled) return;
            if (_probes[ProbePrepare].Ticks <= 0 && _probes[ProbeFirstDraw].Ticks <= 0) return;
            long alloc = ModFontRegistry.ManagedBytesAllocated();
            double frameMs = Time.unscaledDeltaTime * 1000.0;
            for (int i = 0; i < _probes.Length; i++)
                if (_probes[i].Ticks > 0) StepProbe(ref _probes[i], alloc, frameMs);
        }

        private void StepProbe(ref PrepareProbe p, long alloc, double frameMs)
        {
            int tick = ProbeRows + ProbeLaterFrames - p.Ticks; // 0 on the frame after the probe's own
            double work = Ms(p.Work), wait = Ms(p.Wait);
            if (work > 0)
            {
                double w = work - Math.Max(wait, 0);
                if (tick < ProbeRows) p.Rows[tick] = w;
                else if (w > p.Later) p.Later = w;
            }
            if (tick < ProbeFrameLengths)
            {
                p.FrameLengths[tick] = frameMs; // the frame that just ended: the probe's own when tick is 0
                if (alloc >= 0 && p.LastAlloc >= 0) p.Allocs[tick] = alloc - p.LastAlloc;
            }
            p.LastAlloc = alloc;
            if (--p.Ticks > 0) return;

            var ci = CultureInfo.InvariantCulture;
            var sb = new System.Text.StringBuilder(640);
            sb.Append("ffx mod-hud: frame ").Append(p.Frame.ToString(ci)).Append(": watermark label ").Append(p.What)
                .Append(": \"").Append(p.Text).Append('"');
            if (p.PlaceMs >= 0)
                sb.Append(": ").Append(p.PlaceMs.ToString("F2", ci)).Append(" ms in the HUD's own code, ").Append(BytesText(p.Bytes));
            sb.Append("; the main-thread recorder's next ").Append(ProbeRows.ToString(ci)).Append(" rows (a few frames behind): ")
                .Append(ValuesText(p.Rows));
            sb.Append("; the lengths of that frame and the ").Append((ProbeFrameLengths - 1).ToString(ci)).Append(" after it: ")
                .Append(ValuesText(p.FrameLengths));
            sb.Append("; the managed bytes allocated from that frame on, frame by frame: ").Append(ValuesText(p.Allocs));
            sb.Append("; main work at most ").Append(MsText(p.Later)).Append(" ms in the ")
                .Append(ProbeLaterFrames.ToString(ci)).Append(" rows after those");
            if (p.Waited > 0)
                sb.Append("; after waiting ").Append(p.Waited.ToString(ci)).Append(p.Waited == 1 ? " frame" : " frames")
                    .Append(" for a quiet one");
            Debug.Log(sb.ToString());
            if (p.Work.Valid) p.Work.Dispose();
            if (p.Wait.Valid) p.Wait.Dispose();
            p = default;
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

        private static string ValuesText(long[] values)
        {
            var sb = new System.Text.StringBuilder(values.Length * 8);
            for (int i = 0; i < values.Length; i++)
            {
                if (i > 0) sb.Append(' ');
                sb.Append(values[i] < 0 ? "n/a" : values[i].ToString(CultureInfo.InvariantCulture));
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

    /// <summary>
    /// Lane B494: says when a watermark's label may be prepared. That frame is the label's first blurred draw, some
    /// 10 ms however quiet the frame is, and the first frames of a battle are long for the game's own reasons (35-57 ms
    /// measured without a preparation), so a preparation waits for quiet frames: the last <see cref="QuietFrames"/>
    /// each at most <see cref="QuietFrameMs"/>. A game that never gets that quiet (a slow one) is not kept waiting
    /// for ever: after <see cref="PatienceFrames"/> frames the label is prepared all the same. Frames are rendered
    /// frames, at any game speed; the count runs from the frame a word first asked, whether or not it asks on each one
    /// (lane B521, item 5), and a word that has stopped asking for three frames in a row takes nothing of it along.
    /// The gate holds no watermark back: one shown before its preparation is drawn for real, as before lane B494.
    /// </summary>
    public sealed class WatermarkPrepareGate
    {
        /// <summary>Frames that must each be quiet before a label is prepared.</summary>
        public const int QuietFrames = 3;

        /// <summary>The longest frame (ms) that still passes for quiet: a 60 Hz frame with vsync is 16.7 ms.</summary>
        public const double QuietFrameMs = 20.0;

        /// <summary>Frames a preparation waits for quiet ones at most.</summary>
        public const int PatienceFrames = 90;

        private readonly double[] _lengths = new double[QuietFrames];
        private int _noted, _next, _waiting = -1;
        // Lane B521 (item 5): frames since a wait began, counted whether or not a word still asks on them; a word
        // gone for a few frames (drawn for real, or removed) drops its age with its wait, as fix 2 dropped the count.
        private int _age = -1, _offStreak;

        /// <summary>Frames since a preparation first found the frames too long (0 when none waits).</summary>
        public int Waited => _waiting < 0 ? 0 : _waiting;

        /// <summary>Notes the length of the frame that just ended. Allocates nothing.</summary>
        public void Note(double frameMs)
        {
            _lengths[_next] = frameMs;
            _next = (_next + 1) % QuietFrames;
            if (_noted < QuietFrames) _noted++;
            if (_waiting >= 0) _waiting++;
            if (_age >= 0) _age++;
        }

        /// <summary>
        /// Notes the length of the frame that just ended, and whether a word still waits at the gate. A wait lasts only
        /// while a word asks: when none does (the word was drawn for real before its preparation, or is gone), the wait
        /// is dropped, and the next word waits afresh. Allocates nothing.
        /// </summary>
        public void Note(double frameMs, bool waiting)
        {
            Note(frameMs);
            if (!waiting) _waiting = -1; // the age keeps running while the word asks on and off (item 5)
            if (waiting) _offStreak = 0;
            else if (_age >= 0 && ++_offStreak >= 3) { _age = -1; _offStreak = 0; }
        }

        /// <summary>A watermark is warm and its label is ready: it waits from this frame on if the frames are long, for
        /// as long as it keeps asking (once a frame).</summary>
        public void Arm()
        {
            if (_age < 0) _age = 0;
            if (_waiting < 0) _waiting = 0;
        }

        /// <summary>The label was prepared: the next one waits afresh.</summary>
        public void Disarm() { _waiting = -1; _age = -1; _offStreak = 0; }

        /// <summary>
        /// True once enough frames were noted to tell, when the last <see cref="QuietFrames"/> were each quiet, or when
        /// the preparation has waited its patience.
        /// </summary>
        public bool Open
        {
            get
            {
                if (_age >= PatienceFrames) return true;
                if (_waiting >= PatienceFrames) return true;
                if (_noted < QuietFrames) return false;
                for (int i = 0; i < QuietFrames; i++)
                    if (!(_lengths[i] <= QuietFrameMs)) return false; // a length that is not a number is not quiet
                return true;
            }
        }
    }
}
