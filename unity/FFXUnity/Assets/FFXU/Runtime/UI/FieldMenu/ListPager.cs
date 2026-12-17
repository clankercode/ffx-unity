#nullable enable
using System;

namespace FFXU.Runtime.UI.FieldMenu
{
    /// <summary>
    /// Lane B509 (shop-lists): one page of a list, for every list that pages. The rule: a page key moves the window
    /// by one window page and the cursor keeps its row in it; at an end the window is the full first or last page.
    /// So Page Up on rows 2-9 shows rows 1-8. Before, the game's own page key went through: the game pages by its
    /// own window (nine rows) where FFXU draws fewer, which left the cursor on row 9 with rows 2-9 showing, and
    /// from there its Page Up did nothing.
    /// <para>
    /// A window of FFXU's own scrolls by <see cref="PageFirst"/>. A list of the game's, whose cursor FFXU can only
    /// move with taps, is walked to <see cref="PageCursor"/> the sooner way (<see cref="Step"/>): the game's page
    /// key (L2, R2) or one Up or Down at a time, by the game updates each needs from here (a page key that goes past
    /// the target and steps back included). The game pages from its own window (<c>top</c>, <c>rows</c>) and keeps
    /// the cursor's row in it. A page key that does not move the cursor the way that says ends this walk's trust
    /// in page keys.
    /// <para>
    /// The walk never writes the game's cursor: it only names taps, and a driver sends them one at a time, each after
    /// the game has taken the last (<c>NextScan</c>'s settle), under its own cap and stall limit.
    /// </para>
    /// </summary>
    internal struct ListPager
    {
        public const int ScanUp = 0xc8, ScanDown = 0xd0, ScanL2 = 0xc9, ScanR2 = 0xd1;

        private int _target, _lastScan, _lastCursor;
        private bool _pages, _begun, _done;

        /// <summary>The row this walk goes to.</summary>
        internal int Target => _target;

        /// <summary>Whether <see cref="Begin"/> was called for <see cref="Target"/> (a new pager trusts no page key).</summary>
        internal bool Begun => _begun;

        /// <summary>Whether this walk came to its row (a walk to the same row again is a new one: <see cref="Done"/>).</summary>
        internal bool Done => _done;

        /// <summary>The game's two page keys (L2, R2), DirectInput scan codes.</summary>
        internal static bool IsPage(int scan) => scan == ScanL2 || scan == ScanR2;

        /// <summary>The first line of the window after a page key: one window page on, or the list's first or last page.</summary>
        internal static int PageFirst(int firstLine, int totalLines, int visibleLines, bool up)
        {
            int maxFirst = Math.Max(0, totalLines - Math.Max(1, visibleLines));
            return up ? Math.Max(0, firstLine - visibleLines) : Math.Min(maxFirst, firstLine + visibleLines);
        }

        /// <summary>
        /// The row the cursor lands on after a page key: it keeps its row in the window, within the list. A cursor
        /// outside the window (the player scrolled the window away from it with the wheel) lands on the page shown,
        /// never beside it.
        /// </summary>
        internal static int PageCursor(int cursor, int firstLine, int totalLines, int visibleLines, bool up)
        {
            int moved = PageFirst(firstLine, totalLines, visibleLines, up) - firstLine;
            int shown = firstLine + moved;
            int last = totalLines > 0 ? Math.Min(shown + Math.Max(1, visibleLines) - 1, totalLines - 1) : 0;
            return Math.Clamp(cursor + moved, Math.Min(shown, last), last);
        }

        /// <summary>What one page key does: the row the cursor goes to, and the first line of the page shown.</summary>
        internal readonly struct PageMove
        {
            internal readonly int Target, First;
            internal PageMove(int target, int first) { Target = target; First = first; }
        }

        /// <summary>
        /// The page key <paramref name="page"/> (-1: up, +1: down) on a window from <paramref name="firstLine"/> of
        /// <paramref name="visibleLines"/> rows over <paramref name="totalLines"/>, the cursor on <paramref name="cursor"/>
        /// (on a walk: the row it goes to): the cursor's row on the next page and that page's first line. A window at
        /// that end (the page is the same) moves nothing: null.
        /// </summary>
        internal static PageMove? Page(int page, int cursor, int firstLine, int totalLines, int visibleLines)
        {
            int first = PageFirst(firstLine, totalLines, visibleLines, page < 0);
            if (first == firstLine) return null;
            return new PageMove(PageCursor(cursor, firstLine, totalLines, visibleLines, page < 0), first);
        }

        /// <summary>
        /// The page a page key showed (Equipment, Items): the rows the window had, the row its walk goes to, and
        /// whether that walk is under way. The page stays shown until the window's rows change, or its walk ends
        /// short of its row (Esc, a click, the cap); a cursor moved by other input gives the window back itself.
        /// </summary>
        internal struct PageShown
        {
            private bool _shown, _walking;
            private int _rows, _target;

            internal bool Shown => _shown;

            internal void Show(int rows, int target)
            {
                _shown = true;
                _rows = rows;
                _target = target;
                _walking = true;
            }

            /// <summary>
            /// Asked as the window is drawn, for <paramref name="visibleLines"/> rows, the walk under way or not,
            /// the cursor on <paramref name="cursor"/>: false when the page held is no longer a page with the cursor
            /// on it, and the window is the player's again.
            /// </summary>
            internal bool Kept(int visibleLines, bool walking, int cursor)
            {
                if (!_shown) return true;
                if (visibleLines != _rows || (_walking && !walking && cursor != _target))
                {
                    this = default;
                    return false;
                }
                if (!walking) _walking = false;
                return true;
            }
        }

        /// <summary>A walk to <paramref name="target"/>: page keys are trusted until one misbehaves.</summary>
        internal void Begin(int target)
        {
            _target = target;
            _lastScan = 0;
            _pages = true;
            _begun = true;
            _done = false;
        }

        /// <summary>
        /// The next tap toward <see cref="Target"/> from the game's cursor <paramref name="cursor"/>, the game's
        /// list window showing <paramref name="rows"/> rows from <paramref name="top"/> of <paramref name="count"/>
        /// (0: the cursor is there). Call again every update; a tap's result is read off the next cursor.
        /// </summary>
        internal int Step(int cursor, int top, int rows, int count)
        {
            if (_lastScan == ScanL2 || _lastScan == ScanR2)
            {
                // the game's list window did not do what a page key does there: no more of them on this walk
                int moved = cursor - _lastCursor;
                if (moved == 0 || (_lastScan == ScanR2 ? moved < 0 : moved > 0)) _pages = false;
            }
            if (cursor == _target)
            {
                _done = true;
                return 0;
            }
            bool down = _target > cursor;
            int far = Math.Abs(_target - cursor);
            rows = Math.Max(1, rows);
            // how far the game's page key moves the cursor from here (0 at an end, where it does nothing)
            int last = Math.Max(0, count - rows);
            int reach = down ? (top < last ? Math.Min(rows, last - top) : 0) : (top > 0 ? Math.Min(rows, top) : 0);
            bool page = false;
            if (_pages && reach >= 2)
            {
                int after = cursor + (down ? reach : -reach), topAfter = top + (down ? reach : -reach);
                int pageCost = down ? DownPageUpdates : UpPageUpdates;
                pageCost += reach > far
                    ? (reach - far) * RowUpdates
                    : StepsCost(after, _target, topAfter, rows);
                page = pageCost < StepsCost(cursor, _target, top, rows);
            }
            _lastScan = page ? (down ? ScanR2 : ScanL2) : (down ? ScanDown : ScanUp);
            _lastCursor = cursor;
            return _lastScan;
        }

        // the game updates a tap costs a walk: a row the window does not scroll after (the settle after the tap),
        // a row it scrolls after, and the game's two page keys (their scroll is longer)
        private const int RowUpdates = 6, ScrollUpdates = 17, DownPageUpdates = 29, UpPageUpdates = 21;

        /// <summary>The updates of walking in a straight line from <paramref name="cursor"/> to <paramref name="target"/>.</summary>
        private static int StepsCost(int cursor, int target, int top, int rows)
        {
            int far = Math.Abs(target - cursor);
            int scrolling = target > cursor ? Math.Max(0, target - (top + rows - 1)) : Math.Max(0, top - target);
            return scrolling * ScrollUpdates + (far - scrolling) * RowUpdates;
        }
    }
}
