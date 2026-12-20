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
    /// (<see cref="KeyRunText.Wrap"/>, so the badge knows each run's line) where they fit, and the badges are placed
    /// as a window places them (<see cref="KeyRunText.Place"/>) and painted in the label's own draw, before its text:
    /// no element joins the view, and the label's size is its text's. A text that names no key gives the label back
    /// as it was (rich text, draw).
    /// <para>
    /// Lane B575: where a line may end. A label with a width of its own breaks its lines inside that width. A label
    /// exactly as wide as its text (a footer's hint at the end of a row, no width of its own) breaks them inside the
    /// room its parent leaves it (<see cref="Room"/>), never inside the width its own text gives it: that width is
    /// the last line's (or the last text's) once the lines are broken, and breaking the text again there narrowed the
    /// Monster Arena's hint at every layout, to two letters a line under an empty footer (the owner, 2026-12-17).
    /// Any other label (a width from a sheet, stretched in a column) breaks its lines inside its own width, as before.
    /// </para>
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
        // Lane B575: the width the lines were broken inside (NaN while the text is shown whole) and the room its parent
        // left the label then; the lines are kept while the room stays
        private float _offer = float.NaN, _room = float.NaN;
        // Lane B575: the parents whose geometry is followed (a label only as wide as its content changes shape
        // when its row does, without a geometry change of its own). Each is a ParentWatch, which holds the label's
        // state and the parent weakly (review of B575): the follow keeps neither alive, a row its hint left nor a
        // hint taken out of its row.
        private readonly List<ParentWatch> _watched = new List<ParentWatch>(1);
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
            foreach (ParentWatch watch in _watched) watch.Off();
            _watched.Clear();
            _label.RemoveFromClassList(Class);
            _label.enableRichText = _richBefore;
            _source = _rich = _laid = null;
            _count = 0;
            _width = float.NaN;
            _offer = _room = float.NaN;
            _label.MarkDirtyRepaint();
        }

        /// <summary>Whether the label shows its text as it is, no line of its own broken yet.</summary>
        private bool Whole => string.Equals(_label.text, _rich, StringComparison.Ordinal);

        /// <summary>
        /// The lines broken where they fit and the badges placed (again only when the label's size, the font, the
        /// screen's scale, the room its parent leaves it or the text changed).
        /// </summary>
        private void Layout(bool changed)
        {
            if (!_active) return;
            var style = _label.resolvedStyle;
            float width = _label.contentRect.width, size = style.fontSize;
            bool laidOut = _label.panel != null && width > 1f && float.IsFinite(width) && size > 0f;
            float perPoint = PointsPerPixel;
            var font = style.unityFontDefinition.fontAsset;
            var anchor = style.unityTextAlign;
            float offer = width;
            // Lane B575: a label as wide as its text (its lines broken before: as wide as the lines it shows) breaks
            // its lines inside the room its parent leaves it. The room is not in the label's own geometry, so it is
            // read on every call, and its parent's geometry is followed for it (Watch).
            bool wraps = Wraps(style), byContent = false, exact = false;
            float room = float.NaN;
            if (laidOut && wraps)
            {
                exact = AsWideAsItsText(_label);
                if (exact || SizedByContent(_label))
                {
                    byContent = true;
                    room = Room(_label);
                    Watch(_label.parent);
                }
            }
            if (laidOut)
            {
                if (!changed && Same(width, _width) && Same(size, _size) && Same(perPoint, _perPoint)
                    && ReferenceEquals(font, _font) && anchor == _anchor
                    && (!byContent || Same(room, _room)))
                    return;
                _width = width; _size = size; _perPoint = perPoint; _font = font; _anchor = anchor;
                // a label set never to break its lines (NoWrap, Pre: the Abilities and Items pages' hints) keeps them,
                // as before this lane; one that breaks them has them broken here, where they fit (review of B575:
                // the lane broke a never-breaking label's lines too, the comment above notwithstanding)
                _wraps = wraps;
                if (byContent)
                {
                    if (!(room > 1f) || !float.IsFinite(room)) laidOut = false; // its parent is not laid out yet
                    else if (exact)
                    {
                        // as wide as its text: the room is the measure, at a new text too (the last text's width is
                        // no measure); lines broken before stay in a room that stays, and go whole or are broken
                        // again in one that changed
                        bool keep = !changed && !Whole && Same(room, _room);
                        offer = keep ? _offer : changed || !Whole ? room : Mathf.Min(room, width);
                    }
                    else offer = width; // its box is a width of its own (a sheet's, or shrunk by its row): the lines fit it
                    _room = room;
                }
            }
            if (!laidOut)
            {
                // not laid out yet: the text as one run of lines; the badges come with the next layout
                _offer = float.NaN;
                _count = 0;
                _width = float.NaN;
                if (_label.text != _rich) _label.text = _rich;
                return;
            }
            _probe = Measure("0");
            // Review of B465: a text whose every line fits is left as it is.
            if (_wraps && Measure(_rich) > offer + 0.5f)
            {
                _laid = KeyRunText.Wrap(_rich, offer - 0.5f, Measure);
                _offer = offer;
            }
            else
            {
                _laid = _rich;
                _offer = float.NaN;
            }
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

        private static bool Wraps(IResolvedStyle style) =>
            style.whiteSpace != WhiteSpace.NoWrap && style.whiteSpace != WhiteSpace.Pre;

        /// <summary>Lane B575: follows <paramref name="parent"/>'s geometry, unless it is followed already.</summary>
        private void Watch(VisualElement parent)
        {
            if (parent == null) return;
            for (int i = _watched.Count - 1; i >= 0; i--)
            {
                if (_watched[i].Is(parent)) return;
                _watched[i].Off(); // the label sits in another parent now
                _watched.RemoveAt(i);
            }
            var watch = new ParentWatch(parent, this);
            _watched.Add(watch);
            parent.RegisterCallback(watch.Moved);
        }

        /// <summary>
        /// Lane B575 (review): the geometry of <paramref name="watch"/>'s parent moved. The label is laid out again
        /// while it shows keys in that parent; a watch whose label was collected, or sits in another parent now, is
        /// dropped and takes itself off that parent.
        /// </summary>
        private void ParentMoved(ParentWatch watch)
        {
            if (_active && watch.Is(_label.parent)) Layout(false);
            else
            {
                _watched.Remove(watch);
                watch.Off();
            }
        }

        /// <summary>
        /// Lane B575 (review): one parent whose geometry a label follows. The parent holds this object through its
        /// callback, and the label's state holds it while the label sits in that parent; this holds neither strongly:
        /// a hint taken out of a row that stays (a list's pooled row, a page that rebuilds its footer) is collected
        /// all the same, and so is a row whose hint left it.
        /// </summary>
        private sealed class ParentWatch
        {
            private readonly WeakReference<VisualElement> _parent;
            private readonly WeakReference<KeyRunLabel> _state;
            public readonly EventCallback<GeometryChangedEvent> Moved;

            public ParentWatch(VisualElement parent, KeyRunLabel state)
            {
                _parent = new WeakReference<VisualElement>(parent);
                _state = new WeakReference<KeyRunLabel>(state);
                Moved = OnMoved;
            }

            /// <summary>Whether this watch follows <paramref name="parent"/>.</summary>
            public bool Is(VisualElement parent) =>
                parent != null && _parent.TryGetTarget(out var watched) && ReferenceEquals(watched, parent);

            /// <summary>Takes this watch off its parent (a parent that is gone has nothing left to take it off).</summary>
            public void Off()
            {
                if (_parent.TryGetTarget(out var parent)) parent.UnregisterCallback(Moved);
            }

            private void OnMoved(GeometryChangedEvent _)
            {
                if (_state.TryGetTarget(out var state)) state.ParentMoved(this);
                else Off();
            }
        }

        /// <summary>
        /// Lane B575: whether no width of <paramref name="e"/>'s own is set in its inline style (a width, a flex
        /// basis): a box is then sized by the layout, by a sheet, or by its content. (A sheet's width is not told
        /// apart here: the box shows it, see <see cref="AsWideAsItsText"/> and <see cref="SizedByContent"/>.)
        /// </summary>
        private static bool NoWidthOfItsOwn(VisualElement e)
        {
            var inline = e.style;
            if (inline.width.keyword == StyleKeyword.Undefined && inline.width.value.value != 0f) return false;
            return !(inline.flexBasis.keyword == StyleKeyword.Undefined && inline.flexBasis.value.value != 0f);
        }

        /// <summary>
        /// Lane B575: how wide <paramref name="e"/>'s content is, in points: a label's text on one line (its lines'
        /// widest), a box's children side by side (a row) or over one another (a column), inside its padding and
        /// border. A child with a width of its own counts as that width. NaN when a text cannot be measured yet.
        /// (Review of B575: a column's frame is added to its widest child, not lost: a padded column sized by its
        /// content was taken for a box with a width of its own, and the Sphere Grid's footer hints were broken at the
        /// width of the line before them.)
        /// </summary>
        private static float NaturalWidth(VisualElement e)
        {
            var s = e.resolvedStyle;
            float frame = s.paddingLeft + s.paddingRight + s.borderLeftWidth + s.borderRightWidth;
            if (e is Label label)
            {
                var mode = VisualElement.MeasureMode.Undefined;
                return label.MeasureTextSize(label.text, 0f, mode, 0f, mode).x + frame;
            }
            bool row = s.flexDirection == FlexDirection.Row || s.flexDirection == FlexDirection.RowReverse;
            float natural = frame;
            for (int i = 0; i < e.childCount; i++)
            {
                var c = e[i];
                var cs = c.resolvedStyle;
                if (cs.display == DisplayStyle.None || cs.position == Position.Absolute) continue;
                float inner = NoWidthOfItsOwn(c) ? NaturalWidth(c) : c.layout.width;
                float outer = inner + cs.marginLeft + cs.marginRight;
                natural = row ? natural + outer : Mathf.Max(natural, frame + outer);
            }
            return natural;
        }

        /// <summary>
        /// Lane B575: whether <paramref name="label"/> is exactly as wide as its text (the hint at the end of a
        /// footer's row, no width of its own): then its own width is the width of the text before, never the room
        /// for the text to come.
        /// </summary>
        private static bool AsWideAsItsText(Label label)
        {
            if (!NoWidthOfItsOwn(label)) return false;
            float natural = NaturalWidth(label), used = label.layout.width;
            return !float.IsNaN(natural) && Mathf.Abs(natural - used) <= 2f;
        }

        /// <summary>
        /// Lane B575: whether <paramref name="e"/> is no wider than its content (as wide as it, or shrunk below it
        /// by a row that has no room): a parent that is, has no more room than its own parent leaves it.
        /// </summary>
        private static bool SizedByContent(VisualElement e)
        {
            if (!NoWidthOfItsOwn(e)) return false;
            float natural = NaturalWidth(e);
            return !float.IsNaN(natural) && natural >= e.layout.width - 2f;
        }

        /// <summary>A number style that says something (not auto, not unset, not zero, not a percentage).</summary>
        private static bool SaysSomething(StyleFloat style) =>
            style.keyword == StyleKeyword.Undefined && style.value != 0f && float.IsFinite(style.value);

        /// <summary>
        /// Lane B575: the room <paramref name="e"/>'s parent leaves it, in points: the parent's width (or, for a
        /// parent no wider than its content, the room that parent has) less its padding and what e's siblings take
        /// in a row (a sibling that grows takes what is left, so only a basis or a minimum of its own counts), held
        /// to e's own maximum and minimum width.
        /// </summary>
        private static float Room(VisualElement e)
        {
            var p = e.parent;
            if (p == null) return e.layout.width;
            var ps = p.resolvedStyle;
            var s = e.resolvedStyle;
            float room = p.contentRect.width;
            if (SizedByContent(p))
            {
                room = Room(p) - ps.paddingLeft - ps.paddingRight - ps.borderLeftWidth - ps.borderRightWidth;
            }
            room -= s.marginLeft + s.marginRight;
            if ((ps.flexDirection == FlexDirection.Row || ps.flexDirection == FlexDirection.RowReverse)
                && ps.flexWrap != Wrap.Wrap && ps.flexWrap != Wrap.WrapReverse)
            {
                for (int i = 0; i < p.childCount; i++)
                {
                    var c = p[i];
                    if (c == e) continue;
                    var cs = c.resolvedStyle;
                    if (cs.display == DisplayStyle.None || cs.position == Position.Absolute) continue;
                    float taken = c.layout.width;
                    if (cs.flexGrow > 0f)
                    {
                        taken = 0f;
                        if (SaysSomething(cs.flexBasis) && cs.flexBasis.value > 0f) taken = cs.flexBasis.value;
                    }
                    if (SaysSomething(cs.minWidth) && cs.minWidth.value > taken) taken = cs.minWidth.value;
                    room -= taken + cs.marginLeft + cs.marginRight;
                }
            }
            if (SaysSomething(s.maxWidth) && s.maxWidth.value > 0f) room = Mathf.Min(room, s.maxWidth.value);
            if (SaysSomething(s.minWidth) && s.minWidth.value > 0f) room = Mathf.Max(room, s.minWidth.value);
            return room;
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

        /// <summary>
        /// Lane B575, for the checks: the width the lines of <paramref name="label"/> may fill (the room its parent
        /// leaves it, or its own width), and whether it stands exactly as wide as its text. False when it draws no keys.
        /// </summary>
        internal static bool RoomForTest(Label label, out float room, out bool byContent)
        {
            room = float.NaN;
            byContent = false;
            if (!Attached.TryGetValue(label, out var state) || !state._active) return false;
            state.Layout(false);
            byContent = AsWideAsItsText(label);
            room = byContent ? Room(label) : label.contentRect.width;
            return true;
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
