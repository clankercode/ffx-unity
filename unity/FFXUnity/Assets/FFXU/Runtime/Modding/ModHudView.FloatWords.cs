// FFXU (lane B412, capture-float): float words (mod API 32). A word condenses over a battler while a ring closes in or
// a net draws shut, holds, then rises away. Fixed slots and pooled labels: nothing is allocated once a word has started
// and nothing is done while no word is live. OVERKILL's letters (B338) go through the same layout and placement.
using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace FFXU.Modding
{
    /// <summary>Where a battler is drawn on the HUD canvas (pixels), for words that play over it.</summary>
    public struct HudBattlerPoints
    {
        public float HeadX, HeadY;
        /// <summary>The middle of the fiend: a little above half way from its feet to its head.</summary>
        public float CentreX, CentreY;
        /// <summary>Half the battler's drawn height in pixels (0 when only the head is known).</summary>
        public float Reach;
        public float Depth;
    }

    /// <summary>
    /// Letter-by-letter layout of a tracked Cinzel word (OVERKILL, float words): each letter is its own label, set
    /// down with the font's measured advances and a tracking gap. Zero allocation.
    /// </summary>
    public static class HudWordLayout
    {
        public const int MaxLetters = 16;
        private static readonly string[] Glyphs = BuildGlyphs();

        private static string[] BuildGlyphs()
        {
            var g = new string[95];
            for (int i = 0; i < g.Length; i++) g[i] = ((char)(0x20 + i)).ToString();
            return g;
        }

        /// <summary>The one-character string for a printable ASCII character (never a new string).</summary>
        public static string Glyph(char c) => c >= 0x20 && c <= 0x7E ? Glyphs[c - 0x20] : c.ToString();

        /// <summary>
        /// The left edge of each of <paramref name="n"/> letters: letter <c>i</c> is <c>em[i] * sizePx * k</c> wide
        /// and followed by <paramref name="trackingPx"/> (none after the last). Answers the word's width.
        /// </summary>
        public static float Layout(float[] em, int n, float sizePx, float k, float trackingPx, float[] xs)
        {
            float x = 0f;
            for (int i = 0; i < n; i++)
            {
                xs[i] = x;
                x += em[i] * sizePx * k + (i < n - 1 ? trackingPx : 0f);
            }
            return x;
        }
    }

    /// <summary>A float word's timing: the same clock drives every style (real seconds since the word started).</summary>
    public static class HudFloatWordAnim
    {
        /// <summary>The ring finishes closing / the net draws shut this many seconds after the word starts.</summary>
        public const float SealSec = 0.34f;
        /// <summary>The word starts condensing this many seconds after it starts, and takes <see cref="WordInSec"/> to settle.</summary>
        public const float WordInAt = 0.12f, WordInSec = 0.34f;
        /// <summary>The word follows its battler this long, then stays where the battler last was drawn.</summary>
        public const float TrackSec = 0.6f;
        /// <summary>The word rises away and fades over this many seconds.</summary>
        public const float FadeSec = 0.75f;

        /// <summary>When the settled word starts to rise away.</summary>
        public static float HoldEnd(float duration) => WordInAt + WordInSec + duration;

        /// <summary>When nothing of the word is left.</summary>
        public static float TotalSec(float duration) => HoldEnd(duration) + FadeSec;

        /// <summary>
        /// The word at <paramref name="t"/> seconds: its <paramref name="alpha"/> (0 before it starts, 0 again at
        /// <see cref="TotalSec"/>), the <paramref name="scale"/> and <paramref name="spread"/> it condenses from (both
        /// 1 once settled), how white-hot it is (<paramref name="heat"/>: 1 white, 0 its colour) and how far its rise
        /// has gone (<paramref name="rise"/>, 0..1).
        /// </summary>
        public static void Word(float t, float duration, out float alpha, out float scale, out float spread, out float heat, out float rise)
        {
            if (t < WordInAt)
            {
                alpha = 0f; scale = 1.30f; spread = 2.30f; heat = 1f; rise = 0f;
                return;
            }
            float u = HudGeom.Clamp01((t - WordInAt) / WordInSec);
            float e = HudGeom.EaseOutCubic(u);
            scale = 1f + 0.30f * (1f - e);
            spread = 1f + 1.30f * (1f - e);
            heat = 1f - HudGeom.Smooth(u);
            alpha = HudGeom.Smooth(u / 0.45f);
            float f = (t - HoldEnd(duration)) / FadeSec;
            rise = f <= 0f ? 0f : HudGeom.EaseInOutCubic(f);
            if (f > 0f) alpha *= 1f - HudGeom.Smooth(f);
        }

        /// <summary>The glow behind the word: up as the seal lands, away over the second that follows. 0 before and after.</summary>
        public static float Bloom(float t) =>
            HudGeom.Smooth((t - (SealSec - 0.10)) / 0.14) * (1f - HudGeom.Smooth((t - SealSec) / 0.95));

        /// <summary>0..1 while the ring closes in / the net draws shut (<see cref="SealSec"/>); 1 once it has.</summary>
        public static float Closing(float t) => HudGeom.Clamp01(t / SealSec);

        /// <summary>0..1 over the <paramref name="seconds"/> after the seal; 1 once that time has passed.</summary>
        public static float Since(float t, float seconds) => HudGeom.Clamp01((t - SealSec) / seconds);
    }

    public sealed partial class ModHudView
    {
        /// <summary>Where a battler is drawn on a canvas of <paramref name="canvasW"/> x <paramref name="canvasH"/> pixels; false when it is not on screen.</summary>
        public delegate bool BattlerPointsProvider(int battler, float canvasW, float canvasH, out HudBattlerPoints pt);
        private BattlerPointsProvider _battlerPoints;
        /// <summary>The runtime's: where a battler is drawn this frame. Null in tests that give none.</summary>
        internal BattlerPointsProvider BattlerPoints { get => _battlerPoints; set => _battlerPoints = value; }

        private const int MaxLiveWords = 8, WordMotes = 9;
        private const float WordHaloPx = 3.2f, WordRy = 0.66f;

        private sealed class WordSlot
        {
            internal bool Live;
            internal string ModId, Text;
            internal int Battler, Count;
            internal ModHudWordStyle Style;
            internal ModHudWordAnchor Anchor;
            internal uint Rgb;
            internal float Size, Spacing, Duration, Rise, X, Y, Scale, Glow;
            internal double Start;
            /// <summary>Whether the word was drawn in the frame just drawn (false while the HUD is hidden).</summary>
            internal bool Drawn;
            /// <summary>Where the word is drawn (canvas pixels) and half its battler's drawn height when it started.</summary>
            internal float Ax, Ay, Reach;
            /// <summary>The generation of the mod's HUD when the word started: a stop or ffxu.draw.clear() moves it on.</summary>
            internal int ClearSeq;
            internal readonly string[] Letters = new string[ModHost.FloatWordTextMaxLength];
            internal readonly float[] Em = new float[ModHost.FloatWordTextMaxLength];
            internal readonly float[] Xs = new float[ModHost.FloatWordTextMaxLength];
        }

        private readonly WordSlot[] _words = new WordSlot[MaxLiveWords];
        private int _liveWords;
        private long _lastWordSeq;
        private int _wordsStarted, _wordsDropped;
        // OVERKILL's per-letter burn, read into these before the shared letter placement (no allocation per frame)
        private readonly float[] _wordGlyphAlpha = new float[OverkillLetters.Length];
        private readonly float[] _wordGlyphDy = new float[OverkillLetters.Length];
        private readonly uint[] _wordGlyphCol = new uint[OverkillLetters.Length];

        /// <summary>A tracked word as the shared placement reads it.</summary>
        private struct TrackedWord
        {
            public string[] Letters;
            public int Count;
            public float[] Xs;
            public float Size, Scale, Left, Top, Unit;
            public uint Rgb;
            public float Alpha;
            public float[] GlyphAlpha, GlyphDy;
            public uint[] GlyphCol;
            public bool UnderLayer;
            public float HaloPx;
        }

        /// <summary>
        /// Lays a tracked word's letters down, one pooled label each (align left, scaled about its own top-left corner, a
        /// dark outline and a coloured halo behind). A letter with no alpha of its own (<see cref="TrackedWord.GlyphAlpha"/>)
        /// is skipped; one with a dy rides up or down by it.
        /// </summary>
        private void PlaceTrackedWord(in TrackedWord w)
        {
            bool burn = w.GlyphAlpha != null;
            for (int i = 0; i < w.Count; i++)
            {
                if (burn && w.GlyphAlpha[i] <= 0.004f) continue;
                float a = w.Alpha * (burn ? w.GlyphAlpha[i] : 1f);
                if (a <= 0.003f) continue;
                uint col = w.GlyphCol != null ? w.GlyphCol[i] : w.Rgb;
                PlaceLabel(w.Letters[i], "cinzel", w.Size, 0f, col, a,
                    w.Left + w.Xs[i], w.Top + (w.GlyphDy != null ? w.GlyphDy[i] * w.Unit : 0f), 0, true, false, w.Scale, w.Scale, 0f,
                    underLayer: w.UnderLayer, haloRadius: w.HaloPx, haloColor: col);
            }
        }

        // ---- starting, following and ending --------------------------------------------------------------------------

        /// <summary>
        /// Lane B478, for <c>--float-word-trace</c>: what the view last did with a word (started, dropped, ended, cleared),
        /// until the runtime's trace prints it. Nothing is written while that trace is off.
        /// </summary>
        internal string WordNote { get; private set; }

        private void NoteWord(string note)
        {
            if (ModRuntime.WordTrace) WordNote = WordNote == null ? note : WordNote + "; " + note;
        }

        /// <summary>The notes since this was last asked (null: none), for the runtime's next trace line.</summary>
        internal string TakeWordNote()
        {
            string note = WordNote;
            WordNote = null;
            return note;
        }

        private void ConsumeFloatWords(double now, bool battle)
        {
            var list = _host.HudWords;
            if (list.Count == 0) return;
            for (int i = 0; i < list.Count; i++)
            {
                var t = list[i];
                if (t.Seq <= _lastWordSeq) continue;
                _lastWordSeq = t.Seq;
                if ((battle || _host.BattleTail) && _host.Find(t.ModId) is { Running: true } mod) StartWord(t, mod.HudClearSeq, now);
                else if (ModRuntime.WordTrace) NoteWord($"not started '{t.Text}'@{t.Battler}: {(battle ? "its mod stopped" : "not in a battle")}");
            }
            _host.ClearConsumedWords(_lastWordSeq);
        }

        /// <summary>
        /// Starts a word in a free slot (or over the same mod's word for the same battler, or its oldest). False when
        /// its battler is not on screen now: nothing to float over, so the word is dropped.
        /// </summary>
        private bool StartWord(in ModHudWordTrigger t, int clearSeq, double now)
        {
            if (!TryWordAnchor(t.Battler, t.Anchor, out float ax, out float ay, out float reach))
            {
                _wordsDropped++;
                if (ModRuntime.WordTrace) NoteWord($"dropped '{t.Text}'@{t.Battler}: nothing to float over");
                return false;
            }
            WordSlot w = null;
            int modLive = 0, oldestMod = -1, oldestAny = -1;
            double oldestModAt = double.PositiveInfinity, oldestAnyAt = double.PositiveInfinity;
            for (int i = 0; i < _words.Length; i++)
            {
                var s = _words[i];
                if (s == null || !s.Live)
                {
                    if (w == null) w = s ?? (_words[i] = new WordSlot());
                    continue;
                }
                if (s.ModId == t.ModId)
                {
                    if (s.Battler == t.Battler) { w = s; break; }
                    modLive++;
                    if (s.Start < oldestModAt) { oldestModAt = s.Start; oldestMod = i; }
                }
                if (s.Start < oldestAnyAt) { oldestAnyAt = s.Start; oldestAny = i; }
            }
            if (w == null) w = _words[modLive >= ModHost.MaxHudWordsPerMod && oldestMod >= 0 ? oldestMod : oldestAny];

            if (!w.Live) _liveWords++;
            else if (ModRuntime.WordTrace) NoteWord($"ended '{w.Text}'@{w.Battler}: its slot was taken");
            w.Live = true;
            w.Drawn = false;
            w.ModId = t.ModId;
            w.Battler = t.Battler;
            w.ClearSeq = clearSeq;
            w.Text = t.Text;
            w.Count = System.Math.Min(t.Text.Length, ModHost.FloatWordTextMaxLength);
            for (int i = 0; i < w.Count; i++)
            {
                char c = t.Text[i];
                w.Letters[i] = HudWordLayout.Glyph(c);
                w.Em[i] = HudGeom.CinzelAdvanceEm(c);
            }
            w.Style = t.Style;
            w.Anchor = t.Anchor;
            w.Rgb = t.Rgb;
            w.Size = t.Size;
            w.Spacing = t.Spacing;
            w.Duration = t.Duration;
            w.Rise = t.Rise;
            w.X = t.X;
            w.Y = t.Y;
            w.Scale = t.Scale;
            w.Glow = t.Glow;
            w.Start = now;
            w.Ax = ax;
            w.Ay = ay;
            w.Reach = reach;
            _wordsStarted++;
            if (ModRuntime.WordTrace) NoteWord($"started '{t.Text}'@{t.Battler}");
            return true;
        }

        /// <summary>Clears every live word (another battle began, the room changed, the view goes away).</summary>
        private void ClearFloatWords()
        {
            int live = _liveWords;
            for (int i = 0; i < _words.Length; i++) if (_words[i] != null) _words[i].Live = false;
            _liveWords = 0;
            if (live > 0 && ModRuntime.WordTrace) NoteWord($"cleared {live} live word(s)");
        }

        /// <summary>Lane B472: the live words over one battler go (another monster took its slot).</summary>
        private void ClearBattlerWords(int battler)
        {
            for (int i = 0; i < _words.Length; i++)
            {
                var w = _words[i];
                if (w != null && w.Live && w.Battler == battler) { w.Live = false; _liveWords--; }
            }
        }

        /// <summary>The word's battler on the canvas now; false when it is not drawn (then the word keeps its last place).</summary>
        private bool TryWordAnchor(int battler, ModHudWordAnchor anchor, out float ax, out float ay, out float reach)
        {
            ax = ay = reach = 0f;
            if (_battlerPoints != null)
            {
                if (!_battlerPoints(battler, _canvasW, _canvasH, out var pt) || !Finite(pt.CentreX) || !Finite(pt.CentreY)) return false;
                if (anchor == ModHudWordAnchor.Head && Finite(pt.HeadX) && Finite(pt.HeadY)) { ax = pt.HeadX; ay = pt.HeadY; }
                else { ax = pt.CentreX; ay = pt.CentreY; }
                reach = pt.Reach;
                return true;
            }
            if (!TryProjectBattler(battler, out ax, out ay, out _)) return false;
            if (anchor != ModHudWordAnchor.Head) ay += 30f * Mathf.Max(0.35f, _canvasH / 1080f);
            return true;
        }

        private static bool Finite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);

        /// <summary>
        /// Pass 3c (lane B412): follows and draws the live float words. A word ends when its time is up or its mod
        /// stopped or cleared its HUD; it outlives the battle it was floated in (lane B478). Returns whether any is
        /// still live.
        /// </summary>
        private bool DrawFloatWords(bool hidden, float scale, double now, double dt)
        {
            if (_liveWords == 0) return false;
            bool any = false;
            float follow = 1f - Mathf.Exp(-Mathf.Max(0f, (float)dt) * 16f);
            for (int i = 0; i < _words.Length; i++)
            {
                var w = _words[i];
                if (w == null || !w.Live) continue;
                w.Drawn = false;
                if (now - w.Start >= HudFloatWordAnim.TotalSec(w.Duration))
                {
                    w.Live = false;
                    _liveWords--;
                    if (ModRuntime.WordTrace) NoteWord($"ended '{w.Text}'@{w.Battler}: its time is up");
                    continue;
                }
                var mod = _host.Find(w.ModId);
                if (mod is not { Running: true } || mod.HudClearSeq != w.ClearSeq)
                {
                    w.Live = false;
                    _liveWords--;
                    if (ModRuntime.WordTrace) NoteWord($"ended '{w.Text}'@{w.Battler}: {(mod == null ? "its mod stopped" : "its HUD was cleared")}");
                    continue;
                }
                any = true;
                if (hidden) continue; // lane B478: a live word is drawn on after its battle, over the results
                if (now - w.Start < HudFloatWordAnim.TrackSec && TryWordAnchor(w.Battler, w.Anchor, out float ax, out float ay, out _))
                {
                    w.Ax += (ax - w.Ax) * follow;
                    w.Ay += (ay - w.Ay) * follow;
                }
                DrawFloatWord(w, scale, now);
                w.Drawn = true;
            }
            return any;
        }

        /// <summary>
        /// Lane B478, for <c>--float-word-trace</c>: each live word as <c>'TEXT'@battler age alpha drawn|not-drawn</c>,
        /// appended to <paramref name="sb"/>.
        /// </summary>
        internal void TraceWords(StringBuilder sb, double now)
        {
            for (int i = 0; i < _words.Length; i++)
            {
                var w = _words[i];
                if (w == null || !w.Live) continue;
                if (sb.Length > 0 && sb[sb.Length - 1] != ' ') sb.Append("; ");
                HudFloatWordAnim.Word((float)(now - w.Start), w.Duration, out float alpha, out _, out _, out _, out _);
                sb.Append('\'').Append(w.Text).Append("'@").Append(w.Battler).Append(" age=").Append((now - w.Start).ToString("F3"))
                    .Append(" alpha=").Append(alpha.ToString("F2")).Append(w.Drawn ? " drawn" : " NOT drawn");
            }
        }

        /// <summary>One word: its effect around the battler's middle, then the word itself, centred there.</summary>
        private void DrawFloatWord(WordSlot w, float scale, double now)
        {
            float t = (float)(now - w.Start);
            float us = scale * w.Scale;
            float reach = w.Reach > 0.5f ? Mathf.Clamp(w.Reach, 26f * us, 150f * us) : 64f * us;
            float cx = w.Ax + w.X * us;
            float cy = w.Ay + w.Y * us;
            float effect = w.Glow <= 0.004f ? 0f : Mathf.Min(1f, w.Glow);

            if (effect > 0f)
            {
                float bloom = HudFloatWordAnim.Bloom(t) * effect;
                if (bloom > 0.004f) AddGlowFan(cx, cy, reach * 1.7f, reach * 1.15f, w.Rgb, 0.50f * bloom);
                if (w.Style == ModHudWordStyle.Ring) DrawWordRing(w.Rgb, t, cx, cy, reach, us, effect);
                else if (w.Style == ModHudWordStyle.Net) DrawWordNet(w.Rgb, t, cx, cy, reach, us, effect);
                DrawWordMotes(w.Rgb, t, cx, cy, reach, us, effect);
            }

            HudFloatWordAnim.Word(t, w.Duration, out float alpha, out float k, out float spread, out float heat, out float rise);
            if (alpha <= 0.003f) return;
            cy -= w.Rise * us * rise;

            // The word condenses: letters come in large and widely spaced, then settle at their size and tracking.
            float fontPx = Mathf.Max(10f, w.Size * us);
            float tracking = w.Spacing * spread * fontPx;
            float width = HudWordLayout.Layout(w.Em, w.Count, fontPx * k, 1f, tracking, w.Xs);
            float cur = fontPx * k;
            // White-hot as it lands, cooling to its colour
            uint col = HudGeom.MixRgb(w.Rgb, 0xFFFFFFu, heat * 0.85f);
            AddGlowFan(cx, cy, width * 0.55f + 8f * us, cur * 0.9f + 6f * us, w.Rgb, 0.30f * alpha * effect);
            PlaceTrackedWord(new TrackedWord
            {
                Letters = w.Letters, Count = w.Count, Xs = w.Xs, Size = fontPx, Scale = k,
                Left = cx - width * 0.5f, Top = cy - 0.57f * cur, Rgb = col, Alpha = alpha,
                UnderLayer = false, HaloPx = WordHaloPx * us,
            });
        }

        /// <summary><c>ring</c>: a soft ring closes in on the fiend, lands as a seal, and a ripple goes out from it.</summary>
        private void DrawWordRing(uint rgb, float t, float cx, float cy, float reach, float us, float effect)
        {
            if (t < HudFloatWordAnim.SealSec)
            {
                float p = HudFloatWordAnim.Closing(t);
                float r = Mathf.Lerp(reach * 2.1f, reach * 0.42f, p * p);
                AddEllipseOutline(cx, cy, r, r * WordRy, (1.4f + 1.8f * p) * us, HudGeom.Rgb(rgb, (0.25f + 0.55f * p) * effect), 48);
                AddEllipseOutline(cx, cy, r * 1.35f, r * 1.35f * WordRy, 1f * us, HudGeom.Rgb(rgb, 0.20f * (1f - p) * effect), 48);
                return;
            }
            float q = HudFloatWordAnim.Since(t, 0.60f);
            if (q < 1f)
            {
                float r = reach * (0.42f + 0.10f * HudGeom.EaseOutCubic(q));
                AddEllipseOutline(cx, cy, r, r * WordRy, (3f * (1f - q) + 0.8f) * us, HudGeom.Rgb(rgb, 0.85f * (1f - HudGeom.Smooth(q)) * effect), 48);
            }
            float ripple = HudFloatWordAnim.Since(t, 0.80f);
            if (ripple < 1f)
            {
                float r = reach * (0.5f + 1.5f * HudGeom.EaseOutCubic(ripple));
                AddEllipseOutline(cx, cy, r, r * WordRy, (2f * (1f - ripple) + 0.5f) * us, HudGeom.Rgb(rgb, 0.45f * (1f - ripple) * effect), 48);
            }
        }

        /// <summary>
        /// <c>net</c>: a diamond lattice draws in around the fiend, hurrying as it shuts, then snaps into a bright
        /// diamond with its knots flying out. Drawn over the labels so it reads as thrown over the fiend.
        /// </summary>
        private void DrawWordNet(uint rgb, float t, float cx, float cy, float reach, float us, float effect)
        {
            if (t < HudFloatWordAnim.SealSec)
            {
                float p = HudFloatWordAnim.Closing(t);
                float half = Mathf.Lerp(reach * 2.2f, reach * 0.2f, p * p);
                float gap = half / 3f;
                float width = (1.2f + 1.6f * p) * us;
                var col = HudGeom.Rgb(rgb, (0.30f + 0.55f * p) * effect);
                for (int k = -3; k <= 3; k++)
                {
                    // x + y = k * gap and x - y = k * gap, each cut to the square [-half, half]
                    float c = k * gap;
                    float x0 = Mathf.Max(-half, c - half), x1 = Mathf.Min(half, c + half);
                    if (x1 > x0)
                    {
                        AddFrontLine(cx + x0, cy + c - x0, cx + x1, cy + c - x1, width, col);
                        AddFrontLine(cx + x0, cy + x0 - c, cx + x1, cy + x1 - c, width, col);
                    }
                }
                return;
            }
            float q = HudFloatWordAnim.Since(t, 0.55f);
            if (q >= 1f) return;
            float e = HudGeom.EaseOutCubic(q);
            float a = (1f - HudGeom.Smooth(q)) * effect;
            float rx = reach * (0.26f + 0.60f * e), ry = reach * (0.17f + 0.40f * e);
            _polyE[0] = new Vector2(cx, cy - ry);
            _polyE[1] = new Vector2(cx + rx, cy);
            _polyE[2] = new Vector2(cx, cy + ry);
            _polyE[3] = new Vector2(cx - rx, cy);
            for (int i = 0; i < 4; i++)
                AddFrontLine(_polyE[i].x, _polyE[i].y, _polyE[(i + 1) & 3].x, _polyE[(i + 1) & 3].y, (3.2f * (1f - q) + 0.8f) * us, HudGeom.Rgb(rgb, 0.95f * a));
            AddFrontCircle(cx, cy, reach * 0.22f * (0.6f + e), HudGeom.Rgb(rgb, 0.30f * a), 20);
            // The knots: where the lattice met, thrown out from the middle
            for (int i = 0; i < 8; i++)
            {
                float ang = i * (Mathf.PI * 0.25f) + Mathf.PI * 0.125f;
                float d = reach * (0.25f + 0.95f * e);
                AddFrontCircle(cx + Mathf.Cos(ang) * d, cy + Mathf.Sin(ang) * d * WordRy, (2.4f * (1f - q) + 0.8f) * us,
                    HudGeom.Rgb(i % 2 == 0 ? 0xF4F5F9u : rgb, a), 8);
            }
        }

        /// <summary>Small lights that rise off the seal's rim while the word holds (every style).</summary>
        private void DrawWordMotes(uint rgb, float t, float cx, float cy, float reach, float us, float effect)
        {
            const float length = 1.0f, life = 0.7f;
            float tt = t - HudFloatWordAnim.SealSec;
            if (tt < 0f || tt > length) return;
            float window = 1f - tt / length;
            for (int i = 0; i < WordMotes; i++)
            {
                float age = tt - (i % 3) * 0.12f;
                if (age < 0f || age > life) continue;
                float p = age / life;
                float ang = i * (Mathf.PI * 2f / WordMotes) + 0.35f;
                float x = cx + Mathf.Cos(ang) * reach * (0.62f + 0.25f * p);
                float y = cy + Mathf.Sin(ang) * reach * WordRy * (0.62f + 0.10f * p) - 14f * us * p;
                float a = Mathf.Min(1f, p * 6f) * (1f - p) * window * effect;
                AddFrontCircle(x, y, (1.3f + 0.9f * (1f - p)) * us, HudGeom.Rgb(i % 3 == 0 ? 0xF4F5F9u : rgb, a), 8);
            }
        }

        // ---- What the tests and the live checks read -----------------------------------------------------------------

        /// <summary>A live float word, for the tests and the live checks.</summary>
        public struct HudFloatWordInfo
        {
            public string ModId, Text;
            public int Battler;
            public ModHudWordStyle Style;
            /// <summary>Where the word's effect is centred (canvas pixels, before its x/y offset).</summary>
            public float X, Y, Reach;
            public float Alpha;
            public double Age;
            /// <summary>Lane B478: drawn in the frame just drawn (false while the HUD is hidden).</summary>
            public bool Drawn;
        }

        /// <summary>
        /// Lane B478, for the self-test: every live word of <paramref name="modId"/> (any mod when null), as
        /// <see cref="TryGetLiveFloatWord"/> reads them.
        /// </summary>
        public void CopyLiveFloatWords(string modId, double now, List<HudFloatWordInfo> into)
        {
            for (int i = 0; i < _words.Length; i++)
            {
                var w = _words[i];
                if (w == null || !w.Live || (modId != null && w.ModId != modId)) continue;
                var info = new HudFloatWordInfo
                {
                    ModId = w.ModId, Text = w.Text, Battler = w.Battler, Style = w.Style,
                    X = w.Ax, Y = w.Ay, Reach = w.Reach, Age = now - w.Start, Drawn = w.Drawn,
                };
                HudFloatWordAnim.Word((float)info.Age, w.Duration, out info.Alpha, out _, out _, out _, out _);
                into.Add(info);
            }
        }

        /// <summary>The first live word of <paramref name="modId"/> (any mod when null) on <paramref name="battler"/> (any when negative).</summary>
        public bool TryGetLiveFloatWord(string modId, int battler, double now, out HudFloatWordInfo info)
        {
            info = default;
            for (int i = 0; i < _words.Length; i++)
            {
                var w = _words[i];
                if (w == null || !w.Live) continue;
                if (modId != null && w.ModId != modId) continue;
                if (battler >= 0 && w.Battler != battler) continue;
                info = new HudFloatWordInfo
                {
                    ModId = w.ModId, Text = w.Text, Battler = w.Battler, Style = w.Style,
                    X = w.Ax, Y = w.Ay, Reach = w.Reach, Age = now - w.Start, Drawn = w.Drawn,
                };
                HudFloatWordAnim.Word((float)info.Age, w.Duration, out info.Alpha, out _, out _, out _, out _);
                return true;
            }
            return false;
        }

        /// <summary>EditMode inspection: where a battler is drawn, for the words (normally the runtime's).</summary>
        public BattlerPointsProvider BattlerPointsForTest { get => _battlerPoints; set => _battlerPoints = value; }

        public int LiveFloatWordCount => _liveWords;

        /// <summary>
        /// Lane B412, for the live check: words this view has started, and words it dropped because their battler was
        /// not on screen when they arrived. Both only go up while the view lives.
        /// </summary>
        public int FloatWordsStarted => _wordsStarted;
        public int FloatWordsDropped => _wordsDropped;

        /// <summary>The canvas size the view last drew at (the runtime asks it to place a word's battler).</summary>
        public void CanvasSize(out float w, out float h) { w = _canvasW; h = _canvasH; }

        /// <summary>Vertices drawn this frame in front of the labels (OVERKILL embers, a net) and behind them.</summary>
        public int FrontVertexCount => _frontCanvas != null ? _frontCanvas.VertCount : 0;
        public int MainVertexCount => _canvas != null ? _canvas.VertCount : 0;

        /// <summary>Whether anything of the view is still on screen: a word playing, a float outliving its bar, a fading group.</summary>
        public bool HasTransientContent(double now) =>
            _liveWords > 0 || _groups.Count > 0 || _detached.ActiveCount(now) > 0;
    }
}
