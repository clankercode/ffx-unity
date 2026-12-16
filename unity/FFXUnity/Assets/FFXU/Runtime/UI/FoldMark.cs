// FFXU (lane B460, small-ui-fixes-4): the fold mark of a foldable title or row, drawn as a chevron in a fixed-width box
// left of the text. The owner, 2026-12-16 (Calm Lands, "Smarter Autobattle"): the literal 'v' and '>' were different
// widths, so the title's words moved when it folded. A drawn chevron in its own box never moves the text: folded points
// right, open points down, and the box is the same width either way.
#nullable enable
using System.Runtime.CompilerServices;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Runtime.UI
{
    /// <summary>
    /// A fold mark for a <see cref="TextElement"/>: a chevron painted by the label itself (its generateVisualContent) in
    /// a box over its left padding. The label keeps its own text and gets no child element (a child would stop a Label
    /// measuring its text, so the row would shrink to the mark), and its words start at the same x folded and open.
    /// </summary>
    public static class FoldMark
    {
        /// <summary>One label's mark: its box width, whether it shows, which way it points, and an optional colour.</summary>
        public sealed class Mark
        {
            internal readonly TextElement Label;
            internal readonly float Box;
            internal bool Shown, Open;
            internal Color? Color;

            internal Mark(TextElement label, float box, Color? color)
            {
                Label = label; Box = box; Color = color;
            }

            internal void Draw(MeshGenerationContext ctx)
            {
                if (!Shown) return;
                var r = Label.layout;
                if (!(r.height > 0f)) return;
                float side = Mathf.Max(4f, Mathf.Round(Box * 0.42f));
                float cx = Label.resolvedStyle.borderLeftWidth + Box * 0.5f;
                float cy = r.height * 0.5f;
                float h = side * 0.5f, q = side * 0.25f;
                var p = ctx.painter2D;
                p.strokeColor = Color ?? Label.resolvedStyle.color;
                p.lineWidth = 2f;
                p.lineJoin = LineJoin.Miter;
                p.lineCap = LineCap.Butt;
                p.BeginPath();
                if (Open)
                {
                    p.MoveTo(new Vector2(cx - h, cy - q));
                    p.LineTo(new Vector2(cx, cy + q));
                    p.LineTo(new Vector2(cx + h, cy - q));
                }
                else
                {
                    p.MoveTo(new Vector2(cx - q, cy - h));
                    p.LineTo(new Vector2(cx + q, cy));
                    p.LineTo(new Vector2(cx - q, cy + h));
                }
                p.Stroke();
            }
        }

        private static readonly ConditionalWeakTable<VisualElement, Mark> Marks = new();

        /// <summary>
        /// Gives <paramref name="label"/> a fold mark <paramref name="box"/> px wide and returns it. The mark is hidden
        /// until <see cref="Set"/> shows it; <paramref name="color"/> null draws it in the label's text colour.
        /// </summary>
        public static Mark Attach(TextElement label, float box, Color? color = null)
        {
            if (Marks.TryGetValue(label, out var old)) return old;
            var mark = new Mark(label, box, color);
            Marks.Add(label, mark);
            label.generateVisualContent += mark.Draw;
            return mark;
        }

        /// <summary>The mark <see cref="Attach"/> gave <paramref name="label"/>, or null.</summary>
        public static Mark? Of(VisualElement? label) => label != null && Marks.TryGetValue(label, out var m) ? m : null;

        /// <summary>
        /// Shows or hides <paramref name="mark"/> and points it: down when <paramref name="open"/>, right when folded. The
        /// label's left padding is the box's width while shown and <paramref name="hiddenPadding"/> while not, so the words
        /// sit at one x whichever way the mark points.
        /// </summary>
        public static void Set(Mark? mark, bool shown, bool open, float hiddenPadding = 0f)
        {
            if (mark == null) return;
            float pad = shown ? mark.Box : hiddenPadding;
            if (mark.Label.style.paddingLeft.value.value != pad || mark.Label.style.paddingLeft.keyword != StyleKeyword.Undefined)
                mark.Label.style.paddingLeft = pad;
            if (mark.Shown == shown && mark.Open == open) return;
            mark.Shown = shown; mark.Open = open;
            mark.Label.MarkDirtyRepaint();
        }

        /// <summary>The marks a mod writes at the start of a list row or a menu label to ask for a fold mark.</summary>
        public const char Folded = '▸', Open = '▾';

        /// <summary>
        /// Lane B460: whether <paramref name="text"/> starts with a fold mark ("▸ " folded, "▾ " open), and the text after
        /// it. Rows and labels that start so draw a chevron in a box instead of the glyph, so their words never move.
        /// </summary>
        public static bool Split(string text, out bool open, out string rest)
        {
            open = false; rest = text;
            if (text == null || text.Length < 2 || text[1] != ' ' || (text[0] != Folded && text[0] != Open)) return false;
            open = text[0] == Open;
            rest = text.Substring(2);
            return true;
        }

        /// <summary>Colours the chevron apart from the label's text (null: the text colour, hover and all).</summary>
        public static void Tint(Mark? mark, Color? color)
        {
            if (mark == null || mark.Color == color) return;
            mark.Color = color;
            mark.Label.MarkDirtyRepaint();
        }

        /// <summary>Whether <paramref name="mark"/> shows (null when hidden) and points down (true) or right (false).</summary>
        public static bool? State(Mark? mark) => mark == null || !mark.Shown ? (bool?)null : mark.Open;

        /// <summary>The same for the mark on <paramref name="label"/>.</summary>
        public static bool? State(VisualElement? label) => State(Of(label));
    }
}
