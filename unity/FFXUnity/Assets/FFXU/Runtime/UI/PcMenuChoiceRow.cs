// FFXU (lane B318 speed-16x; lane B357 mods-ui): a Settings row with a button per choice across Settings & Mods.
#nullable enable
using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Runtime.UI
{
    /// <summary>
    /// One Settings row with a button per choice: the name, then the buttons, the chosen one marked. Left/Right, the pad and
    /// the wheel pick the neighbour and apply it at once, as every Settings row changes on Left/Right (round the ends, as
    /// they do); confirm takes the next; a click picks at once and tells the page (<paramref name="onPick"/>), which moves
    /// its cursor there and saves. Nothing here allocates once the row is built.
    /// <para>The layout is the style sheet's (<c>pc-choice-*</c> in <c>pc-menu.uss</c>): the buttons share the line after the
    /// name; where they don't fit beside it they go under it; where the buttons from <paramref name="split"/> on don't fit on
    /// that line, they make a second one. A row of more than <see cref="MostOnTwoLines"/> buttons is not split: they follow one
    /// another over the lines they need (<c>pc-choice-long</c>). A button is never made narrower than its label: the self-check
    /// reads it back (<see cref="LayoutReport"/>).</para>
    /// <para>Lane B357: switching the chosen button animates the selection mark smoothly over ~120 ms on unscaled time
    /// (<see cref="Tick"/>) and does zero per-frame work once settled.</para>
    /// </summary>
    internal sealed class PcMenuChoiceRow
    {
        internal const double SelectionAnimDuration = 0.12;
        /// <summary>The most buttons a row keeps on two lines, whatever the interface scale. One with more (the Walking model mod's 17)
        /// may take up to <see cref="MostLinesOfALongRow"/>.</summary>
        internal const int MostOnTwoLines = 10;
        internal const int MostLinesOfALongRow = 4;

        internal readonly VisualElement Root;
        private readonly Label _name;
        private readonly Label _note;
        private readonly VisualElement _line;
        private readonly VisualElement _mark;
        private readonly Button[] _buttons;
        private readonly Func<int> _read;
        private readonly Action<int> _write;
        private readonly Action<int>? _onPick;
        private readonly bool _wrap;
        private int _marked = -1;
        private string? _shownNote;
        private Func<int, bool>? _available;
        private bool[]? _shownUnavailable;

        // Selection transition animation (120 ms, cubic ease-out, unscaled time, 0 alloc).
        private bool _animating;
        private int _animFrom = -1, _animTo = -1;
        private double _animStart;

        internal string Name { get; }
        /// <summary>The number of buttons (the choices).</summary>
        internal int Count => _buttons.Length;
        /// <summary>Whether the row has more buttons than two lines are sure to hold.</summary>
        internal bool IsLong => _buttons.Length > MostOnTwoLines;
        /// <summary>The index chosen now (<see paramref name="read"/>), kept to the buttons there are.</summary>
        internal int Chosen => Keep(_read(), _buttons.Length);
        /// <summary>The chosen button's label: the row's value, as tests read it.</summary>
        internal string ValueText => _buttons.Length > 0 ? _buttons[Chosen].text : "";
        /// <summary>The buttons, in order.</summary>
        internal IReadOnlyList<Button> Buttons => _buttons;
        /// <summary>True while the selection mark is mid-transition.</summary>
        internal bool IsAnimating => _animating;

        /// <summary>
        /// Lane B439: which buttons can be picked now (none given: all). A button that can't is greyed
        /// (<c>pc-choice-unavailable</c>), steps pass over it and a click on it does nothing; the chosen one stays marked.
        /// </summary>
        internal Func<int, bool>? ChoiceAvailable
        {
            get => _available;
            set
            {
                if (value == null && _shownUnavailable != null)
                    for (int i = 0; i < _buttons.Length; i++) _buttons[i].RemoveFromClassList("pc-choice-unavailable");
                _available = value;
                _shownUnavailable = null;
                RefreshAvailability();
            }
        }

        /// <summary>Whether button <paramref name="index"/> can be picked now.</summary>
        internal bool IsChoiceAvailable(int index) => _available == null || _available(index);

        /// <param name="read">The index chosen now.</param>
        /// <param name="write">Applies the index picked.</param>
        /// <param name="split">Where the row is narrow, the buttons from this index go on a line of their own (none: -1; auto-balanced when -1 and labels are wide).</param>
        /// <param name="suffix">Added to the name (the Settings pages' "(command line)").</param>
        /// <param name="onPick">A button was clicked: the page's own way of applying it (none: the click applies it here).</param>
        /// <param name="wrap">Left at the first choice is the last, and Right at the last the first (as the other Settings rows).</param>
        internal PcMenuChoiceRow(VisualElement parent, string name, string[] labels, Func<int> read, Action<int> write,
            int split = -1, string? suffix = null, Action<int>? onPick = null, bool wrap = true, bool wheelSteps = true)
        {
            Name = name; _read = read; _write = write; _onPick = onPick; _wrap = wrap;
            Root = new VisualElement { name = "choice-" + name.ToLowerInvariant().Replace(' ', '-') };
            Root.AddToClassList("pc-setting");
            Root.AddToClassList("pc-choice-row");

            var nameBox = new VisualElement { pickingMode = PickingMode.Ignore };
            nameBox.AddToClassList("pc-choice-header");
            Root.Add(nameBox);

            _name = new Label(string.IsNullOrEmpty(suffix) ? name : name + suffix) { enableRichText = false, pickingMode = PickingMode.Ignore };
            _name.AddToClassList("pc-choice-name");
            nameBox.Add(_name);

            _note = new Label("") { enableRichText = false, pickingMode = PickingMode.Ignore };
            _note.AddToClassList("pc-choice-note");
            _note.style.display = DisplayStyle.None;
            nameBox.Add(_note);

            _line = new VisualElement { pickingMode = PickingMode.Ignore };
            _line.AddToClassList("pc-choice-line");
            Root.Add(_line);

            int count = labels.Length;
            int resolvedSplit = ResolveSplit(labels, split);
            int first = resolvedSplit > 0 && resolvedSplit < count ? resolvedSplit : count;
            _buttons = new Button[count];
            Root.EnableInClassList("pc-choice-long", IsLong);
            VisualElement? group = null;
            for (int i = 0; i < count; i++)
            {
                if (group == null || i == first)
                {
                    group = new VisualElement { pickingMode = PickingMode.Ignore };
                    group.AddToClassList("pc-choice-group");
                    _line.Add(group);
                }
                int index = i;
                var button = new Button { text = labels[i], tooltip = name + ": " + labels[i], enableRichText = false, focusable = false, usageHints = UsageHints.DynamicColor };
                button.AddToClassList("pc-choice");
                // A click is the ClickEvent the panel sends after a press and a release on the same button (mouse, pen or
                // touch), handled as the page's other rows handle theirs.
                button.RegisterCallback<ClickEvent>(e => { Click(index); e.StopPropagation(); });
                group.Add(button);
                _buttons[i] = button;
            }

            _mark = new VisualElement { pickingMode = PickingMode.Ignore, usageHints = UsageHints.DynamicTransform | UsageHints.DynamicColor };
            _mark.AddToClassList("pc-choice-mark");
            _mark.style.display = DisplayStyle.None;
            _line.Add(_mark);

            if (wheelSteps)
            {
                Root.RegisterCallback<WheelEvent>(e =>
                {
                    if (Wheel(e.delta.y)) e.StopPropagation();
                });
            }
            FfxuKeys.DisableFocusRecursive(Root);
            parent.Add(Root);
            Refresh();
        }

        private static int ResolveSplit(string[] labels, int requested)
        {
            if (labels.Length > MostOnTwoLines) return -1; // its one group wraps by itself
            if (requested > 0 && requested < labels.Length) return requested;
            int count = labels.Length;
            if (count < 3) return -1;
            int totalChars = 0;
            for (int i = 0; i < count; i++) totalChars += labels[i]?.Length ?? 0;
            // Balanced two-group wrap when labels are wide enough that one rigid row would squeeze at 1280x720.
            if (count >= 4 && totalChars >= 28) return (count + 1) / 2;
            if (count == 3 && totalChars >= 30) return 2;
            return -1;
        }

        /// <summary>Optional muted status tag beside the row name (e.g. "Classic look", "Unsupported"); null/empty hides it.</summary>
        internal void SetNote(string? note)
        {
            string normalized = note ?? "";
            if (string.Equals(_shownNote, normalized, StringComparison.Ordinal)) return;
            _shownNote = normalized;
            _note.text = normalized;
            _note.style.display = normalized.Length > 0 ? DisplayStyle.Flex : DisplayStyle.None;
        }

        /// <summary>An index kept to the choices there are (0 when there are none).</summary>
        internal static int Keep(int index, int count) => count <= 0 ? 0 : Math.Max(0, Math.Min(count - 1, index));

        /// <summary>
        /// The choice one step from <paramref name="index"/>: its neighbour; past an end, round to the other end when
        /// <paramref name="wrap"/>, else kept at that end. No step (0) is no change.
        /// </summary>
        internal static int Step(int index, int direction, int count, bool wrap)
        {
            index = Keep(index, count);
            if (count <= 1 || direction == 0) return index;
            int next = index + Math.Sign(direction);
            return wrap ? (next + count) % count : Math.Max(0, Math.Min(count - 1, next));
        }

        /// <summary>Left/Right or the pad: picks the neighbour and applies it.</summary>
        internal void Step(int direction)
        {
            if (direction == 0 || _buttons.Length == 0) return;
            int chosen = Chosen, next = StepAvailable(chosen, direction);
            if (next != chosen) Pick(next); // kept at an end it does not wrap from: nothing changes, nothing is applied
        }

        /// <summary>The nearest button that can be picked one or more steps from <paramref name="chosen"/> (itself if none).</summary>
        private int StepAvailable(int chosen, int direction)
        {
            int next = chosen;
            for (int tries = 0; tries < _buttons.Length; tries++)
            {
                int after = Step(next, direction, _buttons.Length, _wrap);
                if (after == next) return chosen; // stopped at an end it does not wrap from
                next = after;
                if (next == chosen) return chosen;
                if (IsChoiceAvailable(next)) return next;
            }
            return chosen;
        }

        /// <summary>One wheel notch of <paramref name="deltaY"/>: steps through the page's handler when it has one (so
        /// row availability, cursor focus and saving match a click), else applies the step here.</summary>
        internal bool Wheel(float deltaY)
        {
            int direction = PcMenuAudioRow.WheelStep(deltaY);
            if (direction == 0 || _buttons.Length == 0) return false;
            int chosen = Chosen, next = StepAvailable(chosen, direction);
            if (next != chosen) Click(next);
            return true;
        }

        /// <summary>Picks the choice <paramref name="index"/> (kept to the buttons there are) and marks it.</summary>
        internal void Pick(int index)
        {
            index = Keep(index, _buttons.Length);
            if (!IsChoiceAvailable(index)) return;
            int prev = _marked;
            _write(index);
            _marked = prev;
            Refresh();
        }

        /// <summary>A button was clicked: the page's way (its cursor and save), or else the pick itself.</summary>
        private void Click(int index)
        {
            if (!IsChoiceAvailable(Keep(index, _buttons.Length))) return;
            if (_onPick != null) _onPick(Keep(index, _buttons.Length));
            else Pick(index);
        }

        /// <summary>Tests and the self-check: as a click on button <paramref name="index"/> (through the page, as the mouse's is).</summary>
        internal void ClickForTest(int index) => Click(index);

        /// <summary>Marks the chosen button (nothing to do while it is the one marked; starts the 120 ms transition on change when <paramref name="animate"/> is true).</summary>
        internal void Refresh(bool animate = true)
        {
            RefreshAvailability();
            int chosen = Chosen;
            if (chosen == _marked) return;
            int prev = _marked;
            if (_animating)
            {
                if (_animTo >= 0 && _animTo < _buttons.Length) _buttons[_animTo].style.opacity = StyleKeyword.Null;
                if (_animFrom >= 0 && _animFrom < _buttons.Length) _buttons[_animFrom].style.opacity = StyleKeyword.Null;
                _mark.style.display = DisplayStyle.None;
                _animating = false;
            }
            for (int i = 0; i < _buttons.Length; i++) _buttons[i].EnableInClassList("pc-choice-on", i == chosen);
            _marked = chosen;
            if (animate && prev >= 0 && prev < _buttons.Length && chosen >= 0 && chosen < _buttons.Length)
            {
                _animFrom = prev;
                _animTo = chosen;
                _animStart = -1;
                _animating = true;
            }
        }

        /// <summary>Greys the buttons that can't be picked now (a class change only when one changes: nothing allocated).</summary>
        private void RefreshAvailability()
        {
            if (_available == null && _shownUnavailable == null) return;
            _shownUnavailable ??= new bool[_buttons.Length];
            for (int i = 0; i < _buttons.Length; i++)
            {
                bool off = !IsChoiceAvailable(i);
                if (off == _shownUnavailable[i]) continue;
                _shownUnavailable[i] = off;
                _buttons[i].EnableInClassList("pc-choice-unavailable", off);
            }
        }

        /// <summary>Advances the ~120 ms selection indicator transition on unscaled real time. Returns true while still animating.</summary>
        internal bool Tick(double now)
        {
            if (!_animating) return false;
            if (_animStart < 0) _animStart = now;
            double elapsed = now - _animStart;
            float u = elapsed <= 0 ? 0f : (float)(elapsed / SelectionAnimDuration);
            if (u >= 1f)
            {
                _animating = false;
                if (_animTo >= 0 && _animTo < _buttons.Length) _buttons[_animTo].style.opacity = StyleKeyword.Null;
                if (_animFrom >= 0 && _animFrom < _buttons.Length) _buttons[_animFrom].style.opacity = StyleKeyword.Null;
                _mark.style.display = DisplayStyle.None;
                return false;
            }
            float inv = 1f - u;
            float eased = 1f - inv * inv * inv;
            if (_animTo >= 0 && _animTo < _buttons.Length)
                _buttons[_animTo].style.opacity = 0.72f + 0.28f * eased;
            if (_animFrom >= 0 && _animFrom < _buttons.Length && _animTo >= 0 && _animTo < _buttons.Length)
            {
                var lineRect = _line.worldBound;
                var fromRect = _buttons[_animFrom].worldBound;
                var toRect = _buttons[_animTo].worldBound;
                if (lineRect.width > 1f && fromRect.width > 1f && toRect.width > 1f)
                {
                    float fx = fromRect.xMin - lineRect.xMin;
                    float tx = toRect.xMin - lineRect.xMin;
                    float fy = fromRect.yMax - lineRect.yMin - 3f;
                    float ty = toRect.yMax - lineRect.yMin - 3f;
                    bool sameLine = Math.Abs(fromRect.yMin - toRect.yMin) < 4f;
                    _mark.style.display = DisplayStyle.Flex;
                    if (sameLine)
                    {
                        _mark.style.left = fx + (tx - fx) * eased;
                        _mark.style.top = ty;
                        _mark.style.width = fromRect.width + (toRect.width - fromRect.width) * eased;
                        _mark.style.opacity = 1f - 0.3f * u;
                    }
                    else
                    {
                        _mark.style.left = tx;
                        _mark.style.top = ty;
                        _mark.style.width = toRect.width;
                        _mark.style.opacity = eased;
                    }
                }
            }
            return true;
        }

        /// <summary>The row's selection (the keyboard's and the pad's cursor is on it).</summary>
        internal void Select(bool selected) => Root.EnableInClassList("ui-row-selected", selected);

        /// <summary>
        /// The self-check's reading of the row as laid out now (in the player, after a layout pass). <paramref name="fits"/>
        /// is false, and the text says what is wrong, when a label is not whole inside its button or a button is not inside
        /// its row, or the row not inside its page's width; when the row shows a chip (a note), the chip beside its name
        /// on the name's line (lane B461); the text also says how the row wrapped (the buttons beside the name or under
        /// it, on how many lines).
        /// </summary>
        internal string LayoutReport(out bool fits)
        {
            fits = true;
            var page = Root.parent;
            if (Root.panel == null || page == null || _buttons.Length == 0) return "not laid out here (no panel)";
            var row = Root.worldBound;
            var wide = page.worldBound;
            var text = new StringBuilder(240);
            if (row.xMin < wide.xMin - 0.5f || row.xMax > wide.xMax + 0.5f)
            {
                fits = false;
                text.Append($" the row {row.xMin:0.0}..{row.xMax:0.0} is outside its page {wide.xMin:0.0}..{wide.xMax:0.0};");
            }
            int lines = 1;
            float top = _buttons[0].worldBound.yMin, narrowest = float.MaxValue, widest = 0f, widestLabel = 0f, widestRoom = 0f;
            for (int i = 0; i < _buttons.Length; i++)
            {
                var b = _buttons[i];
                var style = b.resolvedStyle;
                var bound = b.worldBound;
                if (bound.yMin - top > 1f) { lines++; top = bound.yMin; }
                // the label as the style draws it (its font, size and weight), and the room the button's box leaves it
                Vector2 need = b.MeasureTextSize(b.text, 0f, VisualElement.MeasureMode.Undefined, 0f, VisualElement.MeasureMode.Undefined);
                float room = b.layout.width - style.paddingLeft - style.paddingRight - style.borderLeftWidth - style.borderRightWidth;
                // the layout rounds a box to whole pixels and the measure does not: a pixel and a half of difference is rounding
                bool whole = need.x <= room + 1.5f && bound.xMin >= row.xMin - 0.5f && bound.xMax <= row.xMax + 0.5f
                    && bound.yMin >= row.yMin - 0.5f && bound.yMax <= row.yMax + 0.5f;
                narrowest = Math.Min(narrowest, b.layout.width);
                widest = Math.Max(widest, b.layout.width);
                widestLabel = Math.Max(widestLabel, need.x);
                widestRoom = Math.Max(widestRoom, room);
                if (!whole)
                {
                    fits = false;
                    text.Append($" button {i} '{b.text}': its label {need.x:0.0} px in {room:0.0} px, {bound.width:0.0} px wide at {bound.xMin:0.0}..{bound.xMax:0.0} of the row {row.xMin:0.0}..{row.xMax:0.0};");
                }
            }
            int most = IsLong ? MostLinesOfALongRow : 2;
            if (lines > most) { fits = false; text.Append($" the buttons take {lines} lines (at most {most} do);"); }
            var name = _name.worldBound;
            // Lane B461 review: the name keeps its width (the chip is what gives way), so it has to stay inside the row
            if (name.xMax > row.xMax + 0.5f)
            {
                fits = false;
                text.Append($" the name '{_name.text}' {name.xMin:0.0}..{name.xMax:0.0} runs past the row"
                    + $" {row.xMin:0.0}..{row.xMax:0.0};");
            }
            // Lane B461: the chip (a note such as "Classic (Classic look)") is on the name's line, after the name, whole
            // inside the row (the owner, 2026-12-16: chips "on the next line instead of same line")
            var chip = _note.worldBound;
            bool chipBeside = _note.resolvedStyle.display == DisplayStyle.None
                || name.xMax <= chip.xMin + 0.5f && chip.yMin >= name.yMin - 0.5f && chip.yMax <= name.yMax + 0.5f;
            if (!chipBeside || chip.xMax > row.xMax + 0.5f)
            {
                fits = false;
                text.Append($" the chip '{_note.text}' {chip.xMin:0.0}..{chip.xMax:0.0} x {chip.yMin:0.0}..{chip.yMax:0.0} is not beside the name"
                    + $" {name.xMin:0.0}..{name.xMax:0.0} x {name.yMin:0.0}..{name.yMax:0.0} in a header {_name.parent.layout.width:0.0} wide of the row {row.xMin:0.0}..{row.xMax:0.0};");
            }
            var first = _buttons[0].worldBound;
            bool beside = name.xMax <= first.xMin + 0.5f && name.yMax >= first.yMin - 0.5f && name.yMin <= first.yMax + 0.5f;
            return text.Insert(0, $"{_buttons.Length} buttons {(beside ? "beside the name" : "under the name")} on {lines} line(s), "
                + $"{narrowest:0}..{widest:0} px wide, the widest label {widestLabel:0.0} px of the {widestRoom:0.0} px it has; "
                + $"row {Root.layout.width:0.0} x {Root.layout.height:0.0} in a page {page.layout.width:0.0} wide;").ToString();
        }
    }
}
