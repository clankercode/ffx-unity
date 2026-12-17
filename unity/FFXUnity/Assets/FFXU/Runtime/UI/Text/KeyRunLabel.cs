// FFXU (lane B465, plain-label-key-icons): a plain label's game text with its keys as badges, as a message draws them.
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Runtime.UI.Text
{
    /// <summary>
    /// Lane B465: a plain label (battle help, the menus' help lines, a Sensor scan) that shows game text naming keys
    /// draws each key as B403 draws it in a message: a glyph run in the line's own text (<see cref="KeyRunText.Run"/>,
    /// bold in the look's key colour) with a badge behind it, on the line's baseline. The text is the plain text
    /// <c>MessageView.Clean</c> made (keys as <c>[label]</c>, remembered by <see cref="KeyRunText.Remember"/>); the
    /// label is set through <see cref="Ui.Text"/>, which hands such a text here. The label's lines are broken here
    /// (<see cref="KeyRunText.Wrap"/>, so the badge knows each run's line) at its own width, and the badges are placed
    /// as a window places them (<see cref="KeyRunText.Place"/>) and painted in the label's own draw, before its text:
    /// no element joins the view, and the label's size is its text's. A text that names no key gives the label back
    /// as it was (rich text, draw).
    /// </summary>
    internal sealed class KeyRunLabel
    {
        /// <summary>The class a label carries while it draws keys (and the cheap test for one that did).</summary>
        internal const string Class = "key-run-label";
        private static readonly ConditionalWeakTable<Label, KeyRunLabel> Attached =
            new ConditionalWeakTable<Label, KeyRunLabel>();

        private readonly Label _label;
        private readonly Action<MeshGenerationContext> _paint;
        private readonly EventCallback<GeometryChangedEvent> _moved;
        private readonly Func<string, float> _advance;
        private readonly List<KeyRunText.GlyphRun> _runs = new List<KeyRunText.GlyphRun>();
        private KeyRunText.RunBox[] _boxes = Array.Empty<KeyRunText.RunBox>();
        private float[] _ink = Array.Empty<float>();
        private Action<MeshGenerationContext> _textDraw;
        private bool _active, _richBefore, _wraps, _classic;
        private string _source, _rich, _laid;
        private int[] _spans = Array.Empty<int>();
        private int _count;
        private float _height, _block, _probe;
        // what the last layout was made for: the lines are broken and the badges placed again when one changes
        private float _width = float.NaN, _size = float.NaN, _perPoint = float.NaN;
        private UnityEngine.TextCore.Text.FontAsset _font;
        private TextAnchor _anchor;

        private KeyRunLabel(Label label)
        {
            _label = label;
            _paint = Paint;
            _moved = _ => Layout(false);
            _advance = Advance;
        }

        /// <summary>
        /// Shows <paramref name="text"/> on <paramref name="label"/> with its keys as badges when it is a game text
        /// that names keys (true: the label is set); otherwise gives back a label that drew keys before and returns
        /// false (the caller sets the text). No work and no allocation while the text and the look stay.
        /// </summary>
        internal static bool Show(Label label, string text)
        {
            // most texts name no key, on labels that never drew one: a scan and a class test
            if ((text == null || text.IndexOf('[') < 0) && !label.ClassListContains(Class)) return false;
            Attached.TryGetValue(label, out var state);
            bool classic = FFXU.Runtime.Looks.LiveLook.Classic;
            if (state != null && state._active && state._classic == classic
                && (ReferenceEquals(text, state._source) || string.Equals(text, state._source, StringComparison.Ordinal)))
            {
                state._source = text;
                return true;
            }
            int[] spans = KeyRunText.KeysOf(text);
            if (spans == null)
            {
                state?.Detach();
                return false;
            }
            if (state == null)
            {
                state = new KeyRunLabel(label);
                Attached.Add(label, state);
            }
            state.Set(text, spans, classic);
            return true;
        }

        /// <summary>
        /// Lane B509: the same for a text of FFXU's own that names its keys at <paramref name="keySpans"/> (a hint line:
        /// <see cref="HintLine"/>), which needs no remembered game text. No spans: as <see cref="Show(Label, string)"/>.
        /// </summary>
        internal static bool Show(Label label, string text, int[] keySpans)
        {
            if (keySpans == null || keySpans.Length < 2) return Show(label, text);
            Attached.TryGetValue(label, out var state);
            bool classic = FFXU.Runtime.Looks.LiveLook.Classic;
            if (state != null && state._active && state._classic == classic && SameSpans(state._spans, keySpans)
                && (ReferenceEquals(text, state._source) || string.Equals(text, state._source, StringComparison.Ordinal)))
                return true;
            if (state == null)
            {
                state = new KeyRunLabel(label);
                Attached.Add(label, state);
            }
            state.Set(text, keySpans, classic);
            return true;
        }

        private static bool SameSpans(int[] a, int[] b)
        {
            if (ReferenceEquals(a, b)) return true;
            if (a == null || a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) return false;
            return true;
        }

        private void Set(string text, int[] spans, bool classic)
        {
            _source = text;
            _spans = spans;
            _classic = classic;
            _rich = KeyRunText.Rich(text, spans, classic);
            if (!_active)
            {
                _active = true;
                _richBefore = _label.enableRichText;
                _label.enableRichText = true;
                _textDraw = _label.generateVisualContent;
                _label.generateVisualContent = _paint;
                _label.RegisterCallback(_moved);
                _label.AddToClassList(Class);
            }
            Layout(true);
        }

        private void Detach()
        {
            if (!_active) return;
            _active = false;
            _label.generateVisualContent = _textDraw;
            _textDraw = null;
            _label.UnregisterCallback(_moved);
            _label.RemoveFromClassList(Class);
            _label.enableRichText = _richBefore;
            _source = _rich = _laid = null;
            _count = 0;
            _width = float.NaN;
            _label.MarkDirtyRepaint();
        }

        /// <summary>
        /// The lines broken at the label's width and the badges placed (again only when the width, the size, the
        /// font, the screen's scale or the text changed).
        /// </summary>
        private void Layout(bool changed)
        {
            if (!_active) return;
            var style = _label.resolvedStyle;
            float width = _label.contentRect.width, size = style.fontSize;
            bool laidOut = _label.panel != null && width > 1f && float.IsFinite(width) && size > 0f;
            if (!laidOut)
            {
                // not laid out yet: the text as one run of lines; the badges come with the first layout
                if (_label.text != _rich) _label.text = _rich;
                _count = 0;
                _width = float.NaN;
                return;
            }
            float perPoint = PointsPerPixel;
            var font = style.unityFontDefinition.fontAsset;
            var anchor = style.unityTextAlign;
            if (!changed && Same(width, _width) && Same(size, _size) && Same(perPoint, _perPoint)
                && ReferenceEquals(font, _font) && anchor == _anchor)
                return;
            _width = width; _size = size; _perPoint = perPoint; _font = font; _anchor = anchor;
            // a label set never to break its lines keeps them; one that breaks them has them broken here, half a
            // point inside its width, so that it never breaks one again itself (a run's padding is no-break)
            _wraps = style.whiteSpace != WhiteSpace.NoWrap && style.whiteSpace != WhiteSpace.Pre;
            _probe = Measure("0");
            // Review of B465: a text whose every line fits is left as it is. A label as wide as its own text (in a
            // row, no width of its own) is exactly its widest line wide, so breaking half a point inside that width
            // broke the line, narrowed the label and broke it again at the next layout, down to a word a line.
            _laid = _wraps && Measure(_rich) > width + 0.5f ? KeyRunText.Wrap(_rich, width - 0.5f, Measure) : _rich;
            if (_label.text != _laid) _label.text = _laid;
            KeyRunText.Find(_laid, _runs);
            _count = _runs.Count;
            float natural = AdvanceOf();
            if (!(natural > 1f)) natural = size * 1.2f;
            float align = anchor == TextAnchor.UpperCenter || anchor == TextAnchor.MiddleCenter
                || anchor == TextAnchor.LowerCenter ? 0.5f
                : anchor == TextAnchor.UpperRight || anchor == TextAnchor.MiddleRight
                    || anchor == TextAnchor.LowerRight ? 1f : 0f;
            _height = KeyRunText.Place(_laid, _runs, font, size, 0f, natural, natural, width, perPoint, align, 0f,
                _advance, ref _boxes, ref _ink);
            _block = _label.MeasureTextSize(_laid, 0f, VisualElement.MeasureMode.Undefined, 0f,
                VisualElement.MeasureMode.Undefined).y;
            _label.MarkDirtyRepaint();
        }

        private float Measure(string text) =>
            _label.MeasureTextSize(text, 0f, VisualElement.MeasureMode.Undefined, 0f,
                VisualElement.MeasureMode.Undefined).x;

        /// <summary>How far <paramref name="text"/> moves the pen (as the window's measure, a digit after it).</summary>
        private float Advance(string text) => Measure(text + "0") - _probe;

        private const int PitchLines = 16;
        private static readonly string LinesBlock = BlockOf(PitchLines);

        private static string BlockOf(int lines)
        {
            var sb = new System.Text.StringBuilder(lines * 2);
            for (int i = 0; i < lines; i++) sb.Append(i == 0 ? "0" : "\n0");
            return sb.ToString();
        }

        /// <summary>
        /// How far apart the text engine lays the label's lines (points): many lines measured over the lines between
        /// (one line's box is rounded up to the pixel; B403's window measures the same way).
        /// </summary>
        private float AdvanceOf()
        {
            var mode = VisualElement.MeasureMode.Undefined;
            float one = _label.MeasureTextSize("0", 0f, mode, 0f, mode).y;
            float many = _label.MeasureTextSize(LinesBlock, 0f, mode, 0f, mode).y;
            float advance = (many - one) / (PitchLines - 1);
            return advance > 1f && float.IsFinite(advance) ? advance : 0f;
        }

        private float PointsPerPixel
        {
            get
            {
                float px = _label.panel != null ? _label.scaledPixelsPerPoint : 1f;
                return px > 0f && float.IsFinite(px) ? 1f / px : 1f;
            }
        }

        private static bool Same(float a, float b) => !float.IsNaN(a) && Mathf.Abs(a - b) < 0.01f;

        /// <summary>Where the text's top stands in the label's content box (its vertical alignment).</summary>
        private float TextTop(Rect content)
        {
            float row = _anchor == TextAnchor.MiddleLeft || _anchor == TextAnchor.MiddleCenter
                || _anchor == TextAnchor.MiddleRight ? 0.5f
                : _anchor == TextAnchor.LowerLeft || _anchor == TextAnchor.LowerCenter
                    || _anchor == TextAnchor.LowerRight ? 1f : 0f;
            return content.y + (content.height - _block) * row;
        }

        /// <summary>The badges, then the label's own text over them.</summary>
        private void Paint(MeshGenerationContext context)
        {
            if (_active && _count > 0 && _height > 0f)
            {
                var content = _label.contentRect;
                float top = TextTop(content);
                var p = context.painter2D;
                p.fillColor = _classic ? KeyRunText.ClassicFill : KeyRunText.RemasteredFill;
                p.strokeColor = _classic ? KeyRunText.ClassicEdge : KeyRunText.RemasteredEdge;
                p.lineWidth = 1f;
                float radius = _classic ? 0f : KeyRunText.RemasteredRadius;
                for (int i = 0; i < _count; i++)
                {
                    ref KeyRunText.RunBox at = ref _boxes[i];
                    // the edge's middle half a point inside the box, as a 1 px border is
                    Box(p, content.x + at.X + 0.5f, top + at.Y + 0.5f, at.W - 1f, at.H - 1f, radius);
                    p.Fill();
                    p.Stroke();
                }
            }
            _textDraw?.Invoke(context);
        }

        private static void Box(Painter2D p, float x, float y, float w, float h, float r)
        {
            r = Mathf.Min(r, w * 0.5f, h * 0.5f);
            p.BeginPath();
            if (r <= 0.01f)
            {
                p.MoveTo(new Vector2(x, y));
                p.LineTo(new Vector2(x + w, y));
                p.LineTo(new Vector2(x + w, y + h));
                p.LineTo(new Vector2(x, y + h));
                p.ClosePath();
                return;
            }
            p.MoveTo(new Vector2(x + r, y));
            p.LineTo(new Vector2(x + w - r, y));
            p.ArcTo(new Vector2(x + w, y), new Vector2(x + w, y + r), r);
            p.LineTo(new Vector2(x + w, y + h - r));
            p.ArcTo(new Vector2(x + w, y + h), new Vector2(x + w - r, y + h), r);
            p.LineTo(new Vector2(x + r, y + h));
            p.ArcTo(new Vector2(x, y + h), new Vector2(x, y + h - r), r);
            p.LineTo(new Vector2(x, y + r));
            p.ArcTo(new Vector2(x, y), new Vector2(x + r, y), r);
            p.ClosePath();
        }

        /// <summary>
        /// For the checks: <paramref name="label"/>'s badges as placed, in the label's own points (its border box's
        /// top left), with each one's line; false when it draws none.
        /// </summary>
        internal static bool BadgesForTest(Label label, out Rect[] boxes, out int[] lines, out float height)
        {
            boxes = null;
            lines = null;
            height = 0f;
            if (!Attached.TryGetValue(label, out var state) || !state._active) return false;
            state.Layout(false);
            if (state._count == 0) return false;
            var content = label.contentRect;
            float top = state.TextTop(content);
            boxes = new Rect[state._count];
            lines = new int[state._count];
            for (int i = 0; i < state._count; i++)
            {
                ref KeyRunText.RunBox at = ref state._boxes[i];
                boxes[i] = new Rect(content.x + at.X, top + at.Y, at.W, at.H);
                lines[i] = at.Line;
            }
            height = state._height;
            return true;
        }

        /// <summary>For the checks: what a layout of <paramref name="label"/> does (its geometry changed).</summary>
        internal static void RelayoutForTest(Label label)
        {
            if (Attached.TryGetValue(label, out var state)) state.Layout(false);
        }

        /// <summary>For the checks: whether <paramref name="label"/> draws keys now, and the source text it shows.</summary>
        internal static bool ActiveForTest(Label label, out string source) =>
            Attached.TryGetValue(label, out var state) && state._active
                ? (source = state._source) != null
                : (source = null) != null;

        /// <summary>For the checks: the label's own draw callback as it is now (its text's, or the badges' first).</summary>
        internal static bool PaintsForTest(Label label) =>
            Attached.TryGetValue(label, out var state) && state._active && label.generateVisualContent == state._paint;
    }
}
