// FFXU (lane B403, game-text-key-icons): a button's glyph run in a line of game text, and the lines it breaks into.
// Lane B465 (plain-label-key-icons): where its badges stand (Place), for a message window and a plain label alike, and
// the keys of a plain text (Remember, KeysOf, Rich).
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace FFXU.Runtime.UI.Text
{
    /// <summary>
    /// Lane B403: how a message draws a button its text names (<c>{0b:c}</c>, <see cref="ButtonCodes"/>): a glyph run
    /// in the line's own text, so it has the line's size and sits on the line's baseline, with a badge behind it
    /// (<c>.message-key-run</c>, the key hint's badge look). The run is a no-break space, the label bold in the key
    /// colour, another no-break space: the spaces are the badge's padding and never break, so a line ends before a key
    /// or after it, never inside it. Two keys the game writes one after the other get a thin space between their runs.
    /// A text with runs has its lines broken here (<see cref="Wrap"/>), not by the label, so that the badge knows
    /// each run's line: after spaces and dashes, between CJK characters, never before closing punctuation.
    /// </summary>
    internal static class KeyRunText
    {
        /// <summary>A run's padding: a no-break space, so that a break can never fall inside a run.</summary>
        internal const char Pad = '\u00a0';
        /// <summary>
        /// Between two runs the game writes back to back (a d-pad's four arrows): a thin space, the gap between their
        /// badges.
        /// </summary>
        internal const char Thin = '\u2009';
        /// <summary>The key's colour, as the key hint's badge (Remastered) and the Classic badge write it.</summary>
        internal const string Remastered = "#ffe1aa", Classic = "#ffffff";
        private const string Bold = "<b>";
        /// <summary>What closes a run's label.</summary>
        internal const string Unbold = "</b></color>";
        private static readonly string OpenRemastered = "<color=" + Remastered + ">" + Bold;
        private static readonly string OpenClassic = "<color=" + Classic + ">" + Bold;
        /// <summary>
        /// The longest label a run holds (Backspace, or a d-pad code's four arrows): past it a bold span is the text's
        /// own.
        /// </summary>
        private const int MaxLabel = 12;

        /// <summary>
        /// Lato's ascent, the part of its line box above the baseline (hhea: ascender 1974, descender -426 of 2000).
        /// </summary>
        internal const float AscentRatio = 1974f / 2400f;
        /// <summary>
        /// A badge's box around its glyph, in em of the line's font size. Where the font tells how the glyph's ink
        /// stands (<see cref="Ink"/>): the badges of one text are one height (<see
        /// cref="BoxHeightEm(float, float, float, float)"/>: the room the ink asks, as far as the lines leave) and
        /// each has
        /// the ink of its glyph in its middle (<see cref="BoxTopEm"/>), with the room <see cref="PadEm"/> says around
        /// it: a letter, an arrow and a pad's sign each sit centred. Where it tells not, the box is <see
        /// cref="TopEm"/> em above the baseline and <see cref="HeightEm"/> em high: it holds every glyph the labels
        /// use (the arrows rise to 0.784 em in the bold face, the descenders of PgUp reach -0.182 em; the tests read
        /// the same figures from the font).
        /// </summary>
        internal const float TopEm = 0.87f, HeightEm = 1.14f;
        /// <summary>
        /// The room between a badge's edge and its glyph's ink, in em of the line's font size: with it an arrow's
        /// badge (the tallest, 0.9 em of ink) stays inside the line pitch of the game's lists (1.17 em).
        /// </summary>
        internal const float PadEm = 0.12f;
        /// <summary>The least height of a badge, in em of the line's font size.</summary>
        internal const float LeastHeightEm = 1.04f;
        /// <summary>
        /// What a heavy line's stroke keeps inside the badge past the glyph (em): the stroke is under the badge.
        /// </summary>
        private const float PastStrokeEm = 0.03f;
        /// <summary>
        /// How far a badge reaches past its run's padding on each side (em): 1 px at the body's size.
        /// </summary>
        internal const float ExtraEm = 0.05f;

        /// <summary>Where a run's label opens, in the look's key colour.</summary>
        internal static string Open(bool classic) => classic ? OpenClassic : OpenRemastered;

        /// <summary>A key's run: its padding, its label bold in the key colour, its padding.</summary>
        internal static string Run(string label, bool classic) => Pad + Open(classic) + label + Unbold + Pad;

        /// <summary>
        /// The ink of <paramref name="label"/> in <paramref name="font"/>: how far its highest glyph rises above the
        /// baseline (<paramref name="top"/> em of the font size) and its lowest sinks below it (<paramref
        /// name="bottom"/> em, 0 or less), from the font's own figures. False when the font has none of them.
        /// </summary>
        internal static bool Ink(UnityEngine.TextCore.Text.FontAsset font, string label, out float top,
            out float bottom)
        {
            top = 0f;
            bottom = 0f;
            return label != null && Ink(font, label, 0, label.Length, ref top, ref bottom);
        }

        /// <summary>
        /// The same for the label of the run <paramref name="run"/> in a laid-out <paramref name="text"/> (the bold
        /// span inside the run).
        /// </summary>
        internal static bool Ink(UnityEngine.TextCore.Text.FontAsset font, string text, GlyphRun run, out float top,
            out float bottom)
        {
            top = 0f;
            bottom = 0f;
            if (string.IsNullOrEmpty(text) || run.End > text.Length) return false;
            int at = run.Start + (text[run.Start] == Pad ? 1 : 0) + OpenRemastered.Length;
            int close = text.IndexOf(Unbold, at, StringComparison.Ordinal);
            if (close < at || close > run.End) return false;
            return Ink(font, text, at, close, ref top, ref bottom);
        }

        private static bool Ink(UnityEngine.TextCore.Text.FontAsset font, string text, int from, int to, ref float top,
            ref float bottom)
        {
            if (font == null) return false;
            float units = font.faceInfo.pointSize;
            if (!(units > 0f)) return false;
            bool any = false;
            for (int i = from; i < to; i++)
            {
                char c = text[i];
                if (!font.characterLookupTable.TryGetValue(c, out var character))
                {
                    // a font filled as the text is drawn: the glyph goes in as the text engine puts it
                    if (font.sourceFontFile == null || !font.sourceFontFile.HasCharacter(c)
                        || !font.TryAddCharacters(c.ToString())
                        || !font.characterLookupTable.TryGetValue(c, out character))
                        continue;
                }
                var metrics = character.glyph.metrics;
                if (character.glyph.index == 0 || !(metrics.height > 0f)) continue;
                top = Math.Max(top, metrics.horizontalBearingY / units);
                bottom = Math.Min(bottom, (metrics.horizontalBearingY - metrics.height) / units);
                any = true;
            }
            return any;
        }

        /// <summary>
        /// The height of the badges of one text, in em: the room (<see cref="PadEm"/>, or a heavy line's half stroke
        /// <paramref name="stroke"/> and a little more when that is wider) above and below its tallest ink (<paramref
        /// name="tallest"/> em), at least <see cref="LeastHeightEm"/>.
        /// </summary>
        internal static float BoxHeightEm(float tallest, float stroke) =>
            Math.Max(LeastHeightEm, tallest + 2f * RoomEm(stroke));

        /// <summary>
        /// The least room between the badges of two lines, in em of the line's font size.
        /// </summary>
        internal const float GapEm = 0.045f;

        /// <summary>
        /// The same height (<see cref="BoxHeightEm(float, float)"/>), no taller than the lines leave: a line's
        /// baseline lies <paramref name="pitchEm"/> em below the one before it, and a badge may stand <paramref
        /// name="stagger"/> em lower than one on the line before it (a letter's after an arrow's), so the two keep
        /// <see cref="GapEm"/> between them while the tallest ink keeps a little room of its own.
        /// </summary>
        internal static float BoxHeightEm(float tallest, float stroke, float pitchEm, float stagger)
        {
            float height = BoxHeightEm(tallest, stroke);
            if (!(pitchEm > tallest) || !float.IsFinite(pitchEm)) return height;
            float least = tallest + 0.04f, room = pitchEm - stagger - GapEm;
            return room >= height ? height : room > least ? room : least;
        }

        /// <summary>
        /// The room above and below the ink, in em: the stroke of a heavy line stays inside the badge.
        /// </summary>
        internal static float RoomEm(float stroke) => Math.Max(PadEm, stroke + PastStrokeEm);

        /// <summary>
        /// Where a badge <paramref name="height"/> em high stands around ink that rises to <paramref name="inkTop"/>
        /// em and sinks to <paramref name="inkBottom"/> em (the baseline at 0): its top above the baseline, in em,
        /// the ink in the middle of the box.
        /// </summary>
        internal static float BoxTopEm(float inkTop, float inkBottom, float height) =>
            (inkTop + inkBottom + height) * 0.5f;

        /// <summary>Whether <paramref name="text"/> holds a run (either look's colour).</summary>
        internal static bool Has(string text) => !string.IsNullOrEmpty(text)
            && (text.IndexOf(OpenRemastered, StringComparison.Ordinal) >= 0
                || text.IndexOf(OpenClassic, StringComparison.Ordinal) >= 0);

        /// <summary>
        /// A run in a laid-out text: from its first character (its padding, when it has one) to just past its last.
        /// </summary>
        internal readonly struct GlyphRun
        {
            public readonly int Start, End;
            internal GlyphRun(int start, int end) { Start = start; End = end; }
        }

        /// <summary><paramref name="text"/>'s runs, in order, in <paramref name="runs"/> (cleared first).</summary>
        internal static void Find(string text, List<GlyphRun> runs)
        {
            runs.Clear();
            if (string.IsNullOrEmpty(text)) return;
            int i = 0;
            while (i < text.Length)
            {
                int a = text.IndexOf(OpenRemastered, i, StringComparison.Ordinal);
                int b = text.IndexOf(OpenClassic, i, StringComparison.Ordinal);
                int open = a < 0 ? b : b < 0 ? a : Math.Min(a, b);
                if (open < 0) break;
                int label = open + OpenRemastered.Length;
                int close = text.IndexOf(Unbold, label, StringComparison.Ordinal);
                if (close >= label && close - label <= MaxLabel)
                {
                    int end = close + Unbold.Length;
                    if (end < text.Length && text[end] == Pad) end++;
                    runs.Add(new GlyphRun(open > 0 && text[open - 1] == Pad ? open - 1 : open, end));
                    i = end;
                }
                else i = label;
            }
        }

        // Characters that cannot start a line, and cannot end one
        // Characters a line cannot start with (closing punctuation, the small kana), and cannot end with
        private const string NoStart =
            ".,;:!?)%]}\u00a2\u00b0\u2019\u201d\u2030\u2026\u00bb\u203a\u3001\u3002\u3009\u300b\u300d\u300f"
            + "\u3011\u3015\u301e\u301f\u30fb\u30fc\uff01\uff09\uff0c\uff0e\uff1a\uff1b\uff1f\uff3d\uff5d";
        private const string NoEnd =
            "([{\u00a3\u00a5\u2018\u201c\u00ab\u2039\u3008\u300a\u300c\u300e\u3010\u3014\uff08\uff3b\uff5b";
        private const string SmallKana =
            "\u3041\u3043\u3045\u3047\u3049\u3063\u3083\u3085\u3087\u308e\u3095\u3096\u30a1\u30a3\u30a5\u30a7"
            + "\u30a9\u30c3\u30e3\u30e5\u30e7\u30ee\u30f5\u30f6";

        private static bool Wide(char c) =>
            (c >= 0x2E80 && c <= 0x9FFF) || (c >= 0xAC00 && c <= 0xD7AF) || (c >= 0xF900 && c <= 0xFAFF)
            || (c >= 0xFF00 && c <= 0xFFEF);

        /// <summary>
        /// Whether a line may break between the characters <paramref name="a"/> and <paramref name="b"/> that follow
        /// each other: after a space or a dash; between CJK, Korean and full-width characters; never inside a run
        /// (its padding is no-break), before a character that cannot start a line, or after one that cannot end it.
        /// </summary>
        internal static bool BreakBetween(char a, char b)
        {
            if (a == Pad || a == Thin) return false;
            if (b == Pad || b == Thin) return a == ' ';
            if (NoStart.IndexOf(b) >= 0 || SmallKana.IndexOf(b) >= 0) return false;
            if (a == ' ' || a == '-') return true;
            if (NoEnd.IndexOf(a) >= 0) return false;
            return Wide(a) || Wide(b);
        }

        /// <summary>
        /// <paramref name="rich"/> with a line break added wherever a line is wider than <paramref name="width"/> (the
        /// label measures each beginning of a line with <paramref name="measure"/>), the same string when none is.
        /// The lines the text already has are kept. No line keeps the spaces before its end (an invisible one still
        /// takes room in a line that is centred or set to the right), and none begins with one after a break.
        /// </summary>
        internal static string Wrap(string rich, float width, Func<string, float> measure)
        {
            if (string.IsNullOrEmpty(rich) || !(width > 1f) || !float.IsFinite(width)) return rich;
            var runs = new List<GlyphRun>();
            Find(rich, runs);
            var cuts = new List<int>();
            var cells = new List<int>();
            StringBuilder sb = null;
            int copied = 0, lineStart = 0, n = rich.Length, run = 0;
            // a line from its start to <paramref name="at"/> without the spaces before that end
            int End(int at)
            {
                while (at > lineStart && rich[at - 1] == ' ') at--;
                return at;
            }
            int Fit(int at) => measure(rich.Substring(lineStart, End(at) - lineStart)) <= width ? 1 : 0;
            while (lineStart < n)
            {
                int lineEnd = rich.IndexOf('\n', lineStart);
                if (lineEnd < 0) lineEnd = n;
                while (run < runs.Count && runs[run].End <= lineStart) run++;
                int runOnLine = run < runs.Count && runs[run].Start < lineEnd ? run : runs.Count;
                // where the line may break, and every character a forced break may fall before (a run is one)
                cuts.Clear();
                cells.Clear();
                char prev = '\0';
                bool noBreak = false;
                for (int i = lineStart; i < lineEnd;)
                {
                    if (runOnLine < runs.Count && i == runs[runOnLine].Start)
                    {
                        if (i > lineStart && !noBreak && BreakBetween(prev, Pad)) cuts.Add(i);
                        cells.Add(i);
                        prev = Pad;
                        i = runs[runOnLine].End;
                        runOnLine = runOnLine + 1 < runs.Count && runs[runOnLine + 1].Start < lineEnd
                            ? runOnLine + 1 : runs.Count;
                        noBreak = false;
                        continue;
                    }
                    char c = rich[i];
                    if (c == '<')
                    {
                        // a tag: <noparse> holds one of the text's own characters, <pos> keeps the next one
                        // on this line
                        int close = rich.IndexOf('>', i + 1);
                        if (close < 0 || close >= lineEnd) break;
                        if (string.Compare(rich, i, "<noparse>", 0, 8, StringComparison.Ordinal) == 0)
                        {
                            int inner = i + 8;
                            int end = inner < lineEnd
                                ? rich.IndexOf("</noparse>", inner, StringComparison.Ordinal) : -1;
                            if (end < 0 || end + 9 > lineEnd || inner >= end) break;
                            if (inner > lineStart && !noBreak && BreakBetween(prev, rich[inner])) cuts.Add(inner);
                            cells.Add(inner);
                            prev = rich[inner];
                            i = end + 9;
                            noBreak = false;
                            continue;
                        }
                        if (string.Compare(rich, i, "<pos", 0, 4, StringComparison.Ordinal) == 0) noBreak = true;
                        i = close + 1;
                        continue;
                    }
                    if (i > lineStart && !noBreak && BreakBetween(prev, c)) cuts.Add(i);
                    cells.Add(i);
                    prev = c;
                    noBreak = false;
                    i++;
                }
                cuts.Add(lineEnd);
                int cut = lineEnd;
                if (Fit(cut) == 0)
                {
                    cut = cuts[0];
                    if (Fit(cut) == 0)
                    {
                        // no allowed break fits: the most characters that do
                        cut = cells.Count > 1 ? cells[1] : lineEnd;
                        if (cells.Count > 2)
                        {
                            int lo = 1, hi = cells.Count - 1;
                            while (hi - lo > 1)
                            {
                                int mid = (lo + hi) / 2;
                                if (Fit(cells[mid]) == 1) lo = mid;
                                else hi = mid;
                            }
                            cut = cells[lo];
                        }
                    }
                    else
                    {
                        // the last allowed break that fits
                        int lo = 0, hi = cuts.Count - 1;
                        while (hi - lo > 1)
                        {
                            int mid = (lo + hi) / 2;
                            if (Fit(cuts[mid]) == 1) lo = mid;
                            else hi = mid;
                        }
                        cut = cuts[lo];
                    }
                }
                // the line ends before the spaces of its break, the next one begins after them
                int next = cut;
                cut = End(cut);
                while (next < lineEnd && rich[next] == ' ') next++;
                if (next >= lineEnd)
                {
                    if (cut == lineEnd) { lineStart = lineEnd + 1; continue; }
                    // a line the text already has: copied without the spaces at its end
                    sb ??= new StringBuilder(rich.Length + 32);
                    sb.Append(rich, copied, cut - copied);
                    copied = lineEnd;
                    if (lineEnd == n) break;
                    sb.Append('\n');
                    copied++;
                    lineStart = copied;
                    continue;
                }
                sb ??= new StringBuilder(rich.Length + 32);
                sb.Append(rich, copied, cut - copied).Append('\n');
                copied = next;
                lineStart = next;
            }
            return sb == null ? rich : sb.Append(rich, copied, n - copied).ToString();
        }

        /// <summary>Lane B465: a badge as placed: its line, and its box in points from the text's top left.</summary>
        internal struct RunBox
        {
            public int Line;
            public float X, Y, W, H;
        }

        /// <summary>
        /// Lane B403, shared by lane B465: a badge behind each run (<paramref name="runs"/>, <see cref="Find"/>) of the
        /// laid-out <paramref name="text"/> (its lines broken, <see cref="Wrap"/>), from the label's own measures of
        /// its line (<paramref name="advance"/>: how far a text moves the pen, in points): where the run's padding
        /// begins and ends (a pen move or pen spaces before it are honoured, their px the screen's pixels,
        /// <paramref name="perPoint"/> points each; a right-aligned line, and a label set to the centre or the right
        /// by <paramref name="align"/> 0.5 or 1, is taken from its right edge, <paramref name="content"/> the text's
        /// width), and on its line around its glyph: the text's badges one height (over the tallest of their inks,
        /// <paramref name="font"/>'s figures, <see cref="Ink(UnityEngine.TextCore.Text.FontAsset, string, GlyphRun,
        /// out float, out float)"/>, and no taller than the lines leave, <see cref="BoxHeightEm(float, float, float,
        /// float)"/>, at least <paramref name="least"/> points), each with the ink of its glyph in its middle
        /// (<see cref="BoxTopEm"/>; where the font tells not, <see cref="TopEm"/> em above the line's baseline,
        /// <see cref="HeightEm"/> em high), the first line's baseline its share of the font's
        /// <paramref name="natural"/> line below the text's top and the lines <paramref name="pitch"/> apart, never
        /// narrower than high. Fills <paramref name="boxes"/> (grown as needed) and returns the badges' height in
        /// points (0 when there are none). <paramref name="ink"/> is its scratch.
        /// </summary>
        internal static float Place(string text, List<GlyphRun> runs, UnityEngine.TextCore.Text.FontAsset font,
            float size, float stroke, float natural, float pitch, float content, float perPoint, float align,
            float least, Func<string, float> advance, ref RunBox[] boxes, ref float[] ink)
        {
            int n = runs.Count;
            if (boxes.Length < n) Array.Resize(ref boxes, Math.Max(n, boxes.Length * 2));
            if (ink.Length < 2 * n) Array.Resize(ref ink, Math.Max(2 * n, ink.Length * 2));
            float ascent = AscentRatio * natural, outset = ExtraEm * size, tallest = 0f;
            // where each run's ink stands: the badges of the text take one height over the tallest of them
            for (int i = 0; i < n; i++)
            {
                if (Ink(font, text, runs[i], out float inkTop, out float inkBottom))
                {
                    ink[2 * i] = inkTop;
                    ink[2 * i + 1] = inkBottom;
                    tallest = Math.Max(tallest, inkTop - inkBottom);
                }
                else ink[2 * i] = ink[2 * i + 1] = float.NaN;
            }
            int line = 0, lineStart = 0;
            for (int i = 0; i < n; i++)
            {
                var run = runs[i];
                for (int k = lineStart; k < run.Start; k++)
                    if (text[k] == '\n') { line++; lineStart = k + 1; }
                int lineEnd = text.IndexOf('\n', lineStart);
                if (lineEnd < 0) lineEnd = text.Length;
                BeforeRun(text, lineStart, run.Start, out int visibleEnd, out float pen, out float spaces,
                    out bool right);
                float x0 = pen >= 0f ? pen * perPoint
                    : visibleEnd > lineStart ? advance(text.Substring(lineStart, visibleEnd - lineStart)) : 0f;
                x0 += spaces * perPoint;
                float x1 = pen >= 0f ? x0 + advance(text.Substring(run.Start, run.End - run.Start))
                    : advance(text.Substring(lineStart, run.End - lineStart));
                if (right || align > 0f)
                {
                    float edge = content - advance(text.Substring(lineStart, lineEnd - lineStart));
                    if (!right) edge *= align;
                    x0 += edge;
                    x1 += edge;
                }
                // until the badges' height is known: the run's line, where its ink begins and how wide it is
                ref RunBox at = ref boxes[i];
                at.Line = line;
                at.X = x0;
                at.W = x1 - x0;
            }
            // how much lower the badge of a line stands than one on the line before it that shares its column (a
            // letter's after an arrow's): the badges of two lines keep a gap between them
            float stagger = 0f;
            for (int i = 0; i < n; i++)
                for (int j = 0; j < n; j++)
                    if (boxes[j].Line == boxes[i].Line + 1 && boxes[j].X < boxes[i].X + boxes[i].W
                        && boxes[i].X < boxes[j].X + boxes[j].W && !float.IsNaN(ink[2 * i])
                        && !float.IsNaN(ink[2 * j]))
                        stagger = Math.Max(stagger, (ink[2 * i] + ink[2 * i + 1] - ink[2 * j] - ink[2 * j + 1])
                            * 0.5f);
            float heightEm = tallest > 0f ? BoxHeightEm(tallest, stroke, pitch / size, stagger) : HeightEm;
            float height = Math.Max(least, heightEm * size);
            for (int i = 0; i < n; i++)
            {
                ref RunBox at = ref boxes[i];
                float middle = at.X + at.W * 0.5f;
                at.W = Math.Max(height, at.W + 2f * outset);
                at.X = middle - at.W * 0.5f;
                float top = float.IsNaN(ink[2 * i]) ? TopEm : BoxTopEm(ink[2 * i], ink[2 * i + 1], heightEm);
                at.Y = ascent - top * size + at.Line * pitch;
                at.H = height;
            }
            return n > 0 ? height : 0f;
        }

        /// <summary>
        /// Lane B403: the head of a line, from <paramref name="lineStart"/> up to a run at <paramref name="run"/>:
        /// <paramref name="visibleEnd"/> is where its last character before the run ends (the line's start: none),
        /// and what the tags after that say for the run's place: a pen position (<c>&lt;pos=Npx&gt;</c>; -1 none)
        /// with the pen spaces (<c>&lt;space=Npx&gt;</c>) after it, both in the tag's px (pixels on the screen),
        /// and whether the line is right-aligned there.
        /// </summary>
        private static void BeforeRun(string text, int lineStart, int run, out int visibleEnd, out float pen,
            out float spaces, out bool right)
        {
            visibleEnd = lineStart;
            pen = -1f;
            spaces = 0f;
            right = false;
            for (int i = lineStart; i < run;)
            {
                if (text[i] != '<') { visibleEnd = ++i; pen = -1f; spaces = 0f; continue; }
                int close = text.IndexOf('>', i + 1);
                if (close < 0 || close >= run) break;
                int length = close - i + 1;
                if (NumberTag(text, i, "<pos=", length, out float at)) { pen = at; spaces = 0f; }
                else if (NumberTag(text, i, "<space=", length, out float by)) spaces += by;
                else if (IsTag(text, i, "<align=right>", length)) right = true;
                else if (IsTag(text, i, "</align>", length)) right = false;
                else if (IsTag(text, i, "<noparse>", length))
                {
                    int end = text.IndexOf("</noparse>", i + 8, StringComparison.Ordinal);
                    if (end < 0 || end + 9 > run) break;
                    i = end + 9;
                    visibleEnd = i;
                    pen = -1f;
                    spaces = 0f;
                    continue;
                }
                i = close + 1;
            }
        }

        private static bool IsTag(string text, int at, string tag, int length) =>
            length == tag.Length && string.Compare(text, at, tag, 0, length, StringComparison.Ordinal) == 0;

        /// <summary>
        /// The number of a tag <c>&lt;<paramref name="name"/>N.Npx&gt;</c> of <paramref name="length"/> at
        /// <paramref name="at"/>.
        /// </summary>
        private static bool NumberTag(string text, int at, string name, int length, out float value)
        {
            value = 0f;
            int digits = length - name.Length - 3;
            if (digits <= 0 || !IsTag(text, at, name, name.Length) || text[at + length - 3] != 'p'
                || text[at + length - 2] != 'x' || text[at + length - 1] != '>')
                return false;
            return float.TryParse(text.Substring(at + name.Length, digits), NumberStyles.Float,
                CultureInfo.InvariantCulture, out value);
        }

        // Lane B465: the plain texts that name keys, as MessageView.Clean made them: each key's [label] from its '['
        // to just past its ']'. Plain texts go on as they are (logs, the mod API, comparisons); a label set through
        // Ui.Text shows the keys of one as badges (KeyRunLabel). A text read again (a device's labels, another
        // language) is remembered again.
        // Review of B465: two generations of at most KeyedLimit texts each. When the newer is full it becomes the
        // older and the older goes; a text remembered or looked up again moves to the newer. So a text a cache holds
        // (a menu's help line) keeps its keys while at least KeyedLimit other keyed texts are read, never all at once
        // (a clear of everything lost the keys of every cached help line until the next language or device change).
        // The lock is for a text cleaned off the main thread; every caller today is on it, so it is never contended.
        private static Dictionary<string, int[]> _keyed = new Dictionary<string, int[]>(StringComparer.Ordinal),
            _keyedOlder = new Dictionary<string, int[]>(StringComparer.Ordinal);
        private static readonly object KeyedLock = new object();
        internal const int KeyedLimit = 1024;

        /// <summary>
        /// Lane B465: <paramref name="plain"/> names keys at <paramref name="spans"/> (pairs: a <c>[label]</c>'s
        /// <c>[</c> and the index just past its <c>]</c>), as <c>MessageView.Clean</c> wrote them. A text remembered
        /// already with the same keys costs nothing (the game's messages are cleaned again at every update).
        /// </summary>
        internal static void Remember(string plain, List<int> spans)
        {
            if (string.IsNullOrEmpty(plain) || spans == null || spans.Count < 2) return;
            lock (KeyedLock)
            {
                if (Find(plain, out var known) && Same(known, spans)) return;
                var copy = spans.ToArray();
                Put(plain, copy);
                // and as a reader that trims it has it (the menus' help lines trim every white space)
                string trimmed = plain.Trim();
                if (trimmed.Length != plain.Length && trimmed.Length > 0)
                {
                    int lead = plain.IndexOf(trimmed, StringComparison.Ordinal);
                    var shifted = new int[copy.Length];
                    for (int k = 0; k < copy.Length; k++) shifted[k] = copy[k] - lead;
                    Put(trimmed, shifted);
                }
            }
        }

        /// <summary>
        /// Lane B465: the keys <paramref name="plain"/> names (see <see cref="Remember"/>), null for a text that names
        /// none or that no game text made (a <c>[</c> of FFXU's own is no key).
        /// </summary>
        internal static int[] KeysOf(string plain)
        {
            if (plain == null || plain.IndexOf('[') < 0) return null;
            lock (KeyedLock) return Find(plain, out var spans) ? spans : null;
        }

        /// <summary>A remembered text's keys; one found in the older generation moves to the newer (under the lock).</summary>
        private static bool Find(string plain, out int[] spans)
        {
            if (_keyed.TryGetValue(plain, out spans)) return true;
            if (!_keyedOlder.TryGetValue(plain, out spans)) return false;
            _keyedOlder.Remove(plain);
            Put(plain, spans);
            return true;
        }

        private static void Put(string plain, int[] spans)
        {
            if (_keyed.Count >= KeyedLimit && !_keyed.ContainsKey(plain))
            {
                var older = _keyedOlder;
                older.Clear();
                _keyedOlder = _keyed;
                _keyed = older;
            }
            _keyed[plain] = spans;
        }

        private static bool Same(int[] known, List<int> spans)
        {
            if (known.Length != spans.Count) return false;
            for (int k = 0; k < known.Length; k++)
                if (known[k] != spans[k]) return false;
            return true;
        }

        /// <summary>
        /// Lane B465: <paramref name="plain"/> as rich text, its keys at <paramref name="spans"/> glyph runs in the
        /// look's key colour (<see cref="Run"/>; two the text writes back to back with a thin space between), every
        /// other character as written (a <c>&lt;</c> is no tag).
        /// </summary>
        internal static string Rich(string plain, int[] spans, bool classic)
        {
            var sb = new StringBuilder(plain.Length + spans.Length * 16);
            int at = 0, previous = -1;
            for (int k = 0; k + 1 < spans.Length; k += 2)
            {
                int start = spans[k], end = spans[k + 1];
                if (start < at || end > plain.Length || end - start < 3 || plain[start] != '['
                    || plain[end - 1] != ']')
                    continue;
                Plain(sb, plain, at, start);
                if (start == previous) sb.Append(Thin);
                sb.Append(Pad).Append(Open(classic)).Append(plain, start + 1, end - start - 2).Append(Unbold)
                    .Append(Pad);
                at = previous = end;
                if (end < plain.Length && HugsKey(plain[end])) sb.Append(Thin);
            }
            Plain(sb, plain, at, plain.Length);
            return sb.ToString();
        }

        /// <summary>
        /// Review of B465: a mark written right after a key ("V: Display Status", "Press [X].") would touch its badge,
        /// which reaches past the run's padding; a thin space keeps it clear (both paths: MessageView's runs and
        /// <see cref="Rich"/>). It never breaks: a line breaks neither after a run's padding nor after a thin space.
        /// </summary>
        internal static bool HugsKey(char c) => c == ':' || c == '.' || c == ',' || c == ';' || c == '!' || c == '?';

        private static void Plain(StringBuilder sb, string text, int from, int to)
        {
            for (int i = from; i < to; i++)
            {
                if (text[i] == '<') sb.Append("<noparse><</noparse>");
                else sb.Append(text[i]);
            }
        }

        /// <summary>
        /// Lane B465: the badge's look (<c>.message-key-run</c> in ffxu.uss, the key hint's), for a badge that is
        /// painted: its fill, its 1 px edge and its corner's radius, Remastered and Classic.
        /// </summary>
        internal static readonly UnityEngine.Color RemasteredFill = new UnityEngine.Color(9f / 255f, 26f / 255f,
                33f / 255f, 0.92f),
            RemasteredEdge = new UnityEngine.Color32(0x84, 0xc8, 0xba, 0xff),
            ClassicFill = new UnityEngine.Color(24f / 255f, 32f / 255f, 48f / 255f, 0.95f),
            ClassicEdge = new UnityEngine.Color32(0xc8, 0xd8, 0xf0, 0xff);
        internal const float RemasteredRadius = 3f;
    }
}
