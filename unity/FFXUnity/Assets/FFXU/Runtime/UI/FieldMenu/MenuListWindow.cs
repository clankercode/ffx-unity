#nullable enable
using System;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Runtime.UI.FieldMenu
{
    /// <summary>
    /// Shared windowing math for every scrollable Triangle-menu list (lane B171): targets (party / aeons), items,
    /// abilities, equipment, overdrive modes/techs, status learned-abilities sub-page, and configuration rows.
    /// <para>
    /// Pure, allocation-free value type so models can compute identical scroll ranges, cursor-pinned windows, wheel /
    /// key / pad steps, scrollbar thumb geometry, and viewport-fit line counts in both runtime and EditMode tests.
    /// </para>
    /// </summary>
    public readonly struct ListWindow
    {
        public readonly int TotalItems;
        public readonly int Columns;
        public readonly int TotalLines;
        public readonly int VisibleLines;
        public readonly int FirstLine;
        public readonly int FirstItem;
        public readonly int ItemCount;
        public readonly int MaxFirstLine;

        public bool CanScroll => TotalLines > VisibleLines;
        public int AboveLines => FirstLine;
        public int BelowLines => Math.Max(0, TotalLines - (FirstLine + VisibleLines));
        public float ScrollFraction => MaxFirstLine > 0 ? Math.Clamp((float)FirstLine / MaxFirstLine, 0f, 1f) : 0f;
        public float ThumbFraction => TotalLines > 0 ? Math.Clamp((float)VisibleLines / TotalLines, 0.12f, 1f) : 1f;

        private ListWindow(
            int totalItems,
            int columns,
            int totalLines,
            int visibleLines,
            int firstLine,
            int firstItem,
            int itemCount,
            int maxFirstLine)
        {
            TotalItems = totalItems;
            Columns = columns;
            TotalLines = totalLines;
            VisibleLines = visibleLines;
            FirstLine = firstLine;
            FirstItem = firstItem;
            ItemCount = itemCount;
            MaxFirstLine = maxFirstLine;
        }

        /// <summary>
        /// Computes a clamped window of <paramref name="visibleLines"/> lines over <paramref name="totalItems"/> laid
        /// out in <paramref name="columns"/> columns. When <paramref name="pinCursor"/> is true and
        /// <paramref name="cursorItem"/> is in range, the window shifts just enough to keep the cursor's line visible
        /// (handling cases where the game's own top-line lags a scroll or does not scroll the list at all).
        /// </summary>
        public static ListWindow Compute(
            int totalItems,
            int columns,
            int visibleLines,
            int preferredFirstLine,
            int cursorItem,
            bool pinCursor = true)
        {
            int cols = Math.Max(1, columns);
            int total = Math.Max(0, totalItems);
            int vis = Math.Max(1, visibleLines);
            int totalLines = total > 0 ? (total + cols - 1) / cols : 0;
            int maxFirst = Math.Max(0, totalLines - vis);
            int first = Math.Clamp(preferredFirstLine, 0, maxFirst);

            if (pinCursor && cursorItem >= 0 && cursorItem < total)
            {
                int cursorLine = cursorItem / cols;
                if (cursorLine < first) first = cursorLine;
                else if (cursorLine >= first + vis) first = cursorLine - vis + 1;
                first = Math.Clamp(first, 0, maxFirst);
            }

            int firstItem = first * cols;
            int count = total > firstItem ? Math.Min(total - firstItem, vis * cols) : 0;
            return new ListWindow(total, cols, totalLines, vis, first, firstItem, count, maxFirst);
        }

        /// <summary>Steps a window's first line by <paramref name="deltaLines"/>, clamped to valid bounds.</summary>
        public static int Step(int currentFirstLine, int deltaLines, int totalLines, int visibleLines)
        {
            int maxFirst = Math.Max(0, totalLines - Math.Max(1, visibleLines));
            return Math.Clamp(currentFirstLine + deltaLines, 0, maxFirst);
        }

        /// <summary>Maps a normalized [0, 1] pointer position along a scrollbar track to a first-line index.</summary>
        public static int LineFromPointerFraction(float fraction, int totalLines, int visibleLines)
        {
            int maxFirst = Math.Max(0, totalLines - Math.Max(1, visibleLines));
            if (maxFirst <= 0) return 0;
            return Math.Clamp((int)Math.Round(Math.Clamp(fraction, 0f, 1f) * maxFirst), 0, maxFirst);
        }

        /// <summary>How many lines of height <paramref name="linePitch"/> fit in <paramref name="availableHeight"/>.</summary>
        public static int FitLines(float availableHeight, float linePitch, int minLines = 1, int maxLines = int.MaxValue)
        {
            int lo = Math.Max(1, minLines);
            int hi = Math.Max(lo, maxLines);
            if (!(availableHeight > 1f) || !(linePitch > 1f)) return lo;
            int fit = (int)((availableHeight + 2f) / linePitch);
            return Math.Clamp(fit, lo, hi);
        }

        /// <summary>1-based line range text (e.g. "1–8 / 14") when scrollable, else "".</summary>
        public string LineRangeText()
        {
            if (!CanScroll || TotalLines <= 0) return "";
            int end = Math.Min(TotalLines, FirstLine + VisibleLines);
            return $"{FirstLine + 1}–{end} / {TotalLines}";
        }

        /// <summary>1-based item range text (e.g. "1–5 / 10") when scrollable, else "".</summary>
        public string ItemRangeText()
        {
            if (!CanScroll || TotalItems <= 0 || ItemCount <= 0) return "";
            int end = Math.Min(TotalItems, FirstItem + ItemCount);
            return $"{FirstItem + 1}–{end} / {TotalItems}";
        }

        /// <summary>1-based item range text whenever there is at least one item, else "".</summary>
        public string AlwaysItemRangeText()
        {
            if (TotalItems <= 0 || ItemCount <= 0) return "";
            int end = Math.Min(TotalItems, FirstItem + ItemCount);
            return $"{FirstItem + 1}–{end} / {TotalItems}";
        }
    }

    /// <summary>
    /// Proportional vertical scrollbar driven by <see cref="ListWindow"/> with mouse click and drag support.
    /// Styled via the caller's track and thumb USS classes so every page keeps its Remastered and Classic palette.
    /// </summary>
    internal sealed class MenuScrollBar
    {
        internal readonly VisualElement Track;
        internal readonly VisualElement Thumb;

        private readonly Action<int>? _onSeekLine;
        private ListWindow _window;
        private int _dragPointerId = -1;
        private float _appliedThumbPct = -1f, _appliedTopPct = -1f;

        /// <summary>True while a pointer is actively dragging the scrollbar thumb.</summary>
        internal bool IsDragging => _dragPointerId >= 0;

        internal MenuScrollBar(
            VisualElement parent,
            string name,
            string trackClass,
            string thumbClass,
            Action<int>? onSeekLine)
        {
            _onSeekLine = onSeekLine;
            Track = new VisualElement
            {
                name = name,
                pickingMode = onSeekLine != null ? PickingMode.Position : PickingMode.Ignore,
            };
            Track.AddToClassList(trackClass);
            Thumb = new VisualElement
            {
                name = name + "-thumb",
                pickingMode = PickingMode.Ignore,
            };
            Thumb.AddToClassList(thumbClass);
            Track.Add(Thumb);
            parent.Add(Track);
            Ui.Show(Track, false);

            if (onSeekLine != null)
            {
                Track.RegisterCallback<PointerDownEvent>(OnPointerDown);
                Track.RegisterCallback<PointerMoveEvent>(OnPointerMove);
                Track.RegisterCallback<PointerUpEvent>(OnPointerUp);
                Track.RegisterCallback<PointerCancelEvent>(OnPointerCancel);
            }
        }

        internal void Apply(in ListWindow window)
        {
            _window = window;
            bool show = window.CanScroll;
            Ui.Show(Track, show);
            if (!show) return;
            float thumbPct = window.ThumbFraction * 100f;
            float topPct = window.ScrollFraction * (100f - thumbPct);
            if (Math.Abs(thumbPct - _appliedThumbPct) > 0.01f)
            {
                _appliedThumbPct = thumbPct;
                Thumb.style.height = Length.Percent(thumbPct);
            }
            if (Math.Abs(topPct - _appliedTopPct) > 0.01f)
            {
                _appliedTopPct = topPct;
                Thumb.style.top = Length.Percent(topPct);
            }
        }

        private void OnPointerDown(PointerDownEvent e)
        {
            if (e.button != 0 || !_window.CanScroll || _onSeekLine == null) return;
            _dragPointerId = e.pointerId;
            Track.CapturePointer(e.pointerId);
            SeekFromLocalY(e.localPosition.y);
            e.StopPropagation();
        }

        private void OnPointerMove(PointerMoveEvent e)
        {
            if (_dragPointerId < 0 || e.pointerId != _dragPointerId || !_window.CanScroll || _onSeekLine == null) return;
            SeekFromLocalY(e.localPosition.y);
            e.StopPropagation();
        }

        private void OnPointerUp(PointerUpEvent e)
        {
            if (_dragPointerId < 0 || e.pointerId != _dragPointerId) return;
            _dragPointerId = -1;
            if (Track.HasPointerCapture(e.pointerId)) Track.ReleasePointer(e.pointerId);
            e.StopPropagation();
        }

        private void OnPointerCancel(PointerCancelEvent e)
        {
            if (_dragPointerId < 0 || e.pointerId != _dragPointerId) return;
            _dragPointerId = -1;
            if (Track.HasPointerCapture(e.pointerId)) Track.ReleasePointer(e.pointerId);
        }

        private void SeekFromLocalY(float localY)
        {
            float height = Track.contentRect.height;
            if (!(height > 1f) || _onSeekLine == null) return;
            float thumbH = Math.Clamp(_window.ThumbFraction, 0.12f, 1f) * height;
            float travel = Math.Max(1f, height - thumbH);
            float frac = Math.Clamp((localY - thumbH * 0.5f) / travel, 0f, 1f);
            int line = ListWindow.LineFromPointerFraction(frac, _window.TotalLines, _window.VisibleLines);
            _onSeekLine(line);
        }
    }

    /// <summary>Cardinal direction for layout-driven menu navigation (lane B293).</summary>
    public enum MenuNavDirection : byte
    {
        None = 0,
        Up = 1,
        Down = 2,
        Left = 3,
        Right = 4,
    }

    /// <summary>
    /// One selectable entry in an FFXU-drawn menu layout whose visual 2D position differs from the game's native
    /// list or grid order (for example Overdrive Set Mode's 17-mode grid over the game's packed learned-only
    /// <c>LIMIT_WINDOW2</c>, or PartyPicker's multi-row card grid over the game's 1-column member list).
    /// </summary>
    public readonly struct MenuNavSlot
    {
        public readonly int GameIndex;
        public readonly float X;
        public readonly float Y;

        public MenuNavSlot(int gameIndex, float x, float y)
        {
            GameIndex = gameIndex;
            X = x;
            Y = y;
        }
    }

    /// <summary>Key-repeat pacing state for layout-driven directional presses (value type, zero allocation),
    /// backed by the single shared <see cref="MenuRepeatState"/> (lane B359).</summary>
    public struct MenuNavRepeat
    {
        private MenuRepeatState _state;

        public MenuNavDirection Held => (MenuNavDirection)_state.Held;

        public void Reset() => _state.Reset();

        internal bool Step(MenuNavDirection held, double now) => _state.Step((int)held, now);
    }

    /// <summary>
    /// Shared directional navigation helper for every FFXU list that redraws a game grid or list in another shape
    /// (lane B293). Given the drawn 2D coordinates of each selectable entry, picks the nearest entry in the pressed
    /// direction: aligned entries in the same lane (column for Up/Down, row for Left/Right) take priority over
    /// cross-lane entries so vertical traversal stays in its column and horizontal presses hop cleanly to the
    /// nearest selectable entry in the adjacent column.
    /// </summary>
    public static class MenuLayoutNav
    {
        private const float DirectionEpsilon = 0.01f;
        private const float SameLaneThreshold = 0.25f;
        private const float CrossAxisWeight = 2f;

        /// <summary>
        /// Returns the <see cref="MenuNavSlot.GameIndex"/> of the selectable entry in <paramref name="direction"/>
        /// from <paramref name="currentGameIndex"/>, or <c>-1</c> if no selectable entry lies in that direction.
        /// </summary>
        public static int FindTarget(ReadOnlySpan<MenuNavSlot> slots, int currentGameIndex, MenuNavDirection direction)
        {
            if (direction == MenuNavDirection.None || slots.Length < 2) return -1;

            int curIdx = -1;
            for (int i = 0; i < slots.Length; i++)
            {
                if (slots[i].GameIndex == currentGameIndex) { curIdx = i; break; }
            }
            if (curIdx < 0) return -1;

            float cx = slots[curIdx].X;
            float cy = slots[curIdx].Y;

            // Pass 1: same-lane candidates (cross <= SameLaneThreshold) — smallest primary distance wins.
            int sameLaneBest = -1;
            float sameLanePrimary = float.MaxValue;
            float sameLaneCross = float.MaxValue;

            // Pass 2: cross-lane fallback when no same-lane candidate exists — smallest (primary + 2 * cross) wins.
            int fallbackBest = -1;
            float fallbackScore = float.MaxValue;
            float fallbackCross = float.MaxValue;
            float fallbackPrimary = float.MaxValue;

            for (int i = 0; i < slots.Length; i++)
            {
                if (i == curIdx) continue;
                var s = slots[i];
                if (s.GameIndex == currentGameIndex) continue;

                float primary, cross;
                switch (direction)
                {
                    case MenuNavDirection.Up:
                        primary = cy - s.Y;
                        cross = Math.Abs(s.X - cx);
                        break;
                    case MenuNavDirection.Down:
                        primary = s.Y - cy;
                        cross = Math.Abs(s.X - cx);
                        break;
                    case MenuNavDirection.Left:
                        primary = cx - s.X;
                        cross = Math.Abs(s.Y - cy);
                        break;
                    case MenuNavDirection.Right:
                        primary = s.X - cx;
                        cross = Math.Abs(s.Y - cy);
                        break;
                    default:
                        return -1;
                }

                if (primary <= DirectionEpsilon) continue;

                if (cross <= SameLaneThreshold)
                {
                    if (primary < sameLanePrimary - 1e-4f
                        || (Math.Abs(primary - sameLanePrimary) <= 1e-4f && cross < sameLaneCross - 1e-4f)
                        || (Math.Abs(primary - sameLanePrimary) <= 1e-4f && Math.Abs(cross - sameLaneCross) <= 1e-4f
                            && (sameLaneBest < 0 || s.GameIndex < sameLaneBest)))
                    {
                        sameLaneBest = s.GameIndex;
                        sameLanePrimary = primary;
                        sameLaneCross = cross;
                    }
                }
                else
                {
                    float score = primary + cross * CrossAxisWeight;
                    if (score < fallbackScore - 1e-4f
                        || (Math.Abs(score - fallbackScore) <= 1e-4f && cross < fallbackCross - 1e-4f)
                        || (Math.Abs(score - fallbackScore) <= 1e-4f && Math.Abs(cross - fallbackCross) <= 1e-4f
                            && primary < fallbackPrimary - 1e-4f)
                        || (Math.Abs(score - fallbackScore) <= 1e-4f && Math.Abs(cross - fallbackCross) <= 1e-4f
                            && Math.Abs(primary - fallbackPrimary) <= 1e-4f
                            && (fallbackBest < 0 || s.GameIndex < fallbackBest)))
                    {
                        fallbackBest = s.GameIndex;
                        fallbackScore = score;
                        fallbackCross = cross;
                        fallbackPrimary = primary;
                    }
                }
            }

            return sameLaneBest >= 0 ? sameLaneBest : fallbackBest;
        }

        /// <summary>
        /// Steps key-repeat state for a held direction using the shared <see cref="MenuRepeat"/> profile:
        /// fires immediately on initial press or direction change, then repeats and accelerates on long holds.
        /// </summary>
        public static MenuNavDirection StepRepeat(ref MenuNavRepeat state, MenuNavDirection held, double now) =>
            state.Step(held, now) ? held : MenuNavDirection.None;
    }
}
