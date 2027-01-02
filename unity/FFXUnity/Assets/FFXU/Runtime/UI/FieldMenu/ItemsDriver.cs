#nullable enable
using System;
using FFXU.Interop;

namespace FFXU.Runtime.UI.FieldMenu
{
    /// <summary>
    /// Plans and paces DirectInput scan codes to drive FFX's Triangle › Items page from mouse/touch clicks and wheel
    /// scrolls without ever writing inventory or party memory (lane B29 / lane B151).
    /// </summary>
    public sealed class ItemsDriver
    {
        public const int ScanConfirm = 0x1c;
        public const int ScanCancel = 0x2d;
        public const int ScanUp = 0xc8;
        public const int ScanDown = 0xd0;
        public const int ScanLeft = 0xcb;
        public const int ScanRight = 0xcd;

        public const int SettleUpdates = 5;
        public const double CommitHoldSeconds = 1.0;
        public const int MaxStalls = 6;

        private enum GoalKind : byte
        {
            None = 0,
            PickBarTab = 1,
            PickSortChoice = 2,
            PickGridCell = 3,
            PickGearRow = 4,
            PickTargetRow = 5,
            Cancel = 6,
            SingleTap = 7,
            Page = 8,
        }

        private GoalKind _goal;
        private int _target = -1;
        private bool _confirm;
        private ItemsFocus _originFocus;
        private byte _originPickCount;
        private int _singleTapScan;
        private int _lastDistance = -1;
        private int _stalls;
        private int _attempts;
        private double _startedAt;
        private uint _sentAt;
        private bool _waiting;

        // Cross-goal settle/commit gate.
        private bool _sentAny;
        private uint _lastSentUpdate;
        private bool _lastWasCommit;
        private uint _commitCtrl;
        private ItemsFocus _commitFocus;
        private int _commitCursor;
        private byte _commitPickCount;
        private double _commitAt;

        /// <summary>Lane menu-instant-select-lists: a click's way to its entry; the keys are what is left when it cannot be had.</summary>
        internal readonly ClickJump Jump = new ClickJump();

        public bool Busy => _goal != GoalKind.None;
        public int WrongWays { get; private set; }
        public int StallAborts { get; private set; }

        /// <summary>
        /// Shortest wrap-aware horizontal tap (<c>Left</c>/<c>Right</c>) from <paramref name="current"/> to
        /// <paramref name="target"/> over <paramref name="count"/> entries (matching <c>MenuSubCmd_FlipWindowCtrl</c>).
        /// </summary>
        public static int StepHorizontalWrap(int current, int target, int count)
        {
            if (count <= 1 || (uint)current >= (uint)count || (uint)target >= (uint)count || current == target)
                return 0;
            int right = (target - current + count) % count;
            int left = (current - target + count) % count;
            return right <= left ? ScanRight : ScanLeft;
        }

        public static int DistanceWrap(int current, int target, int count)
        {
            if (count <= 1 || (uint)current >= (uint)count || (uint)target >= (uint)count) return 0;
            int fwd = (target - current + count) % count;
            int bwd = (current - target + count) % count;
            return fwd <= bwd ? fwd : bwd;
        }

        /// <summary>Shortest wrap-aware vertical tap (<c>Up</c>/<c>Down</c>) for target select.</summary>
        public static int StepVerticalWrap(int current, int target, int count)
        {
            if (count <= 1 || (uint)current >= (uint)count || (uint)target >= (uint)count || current == target)
                return 0;
            int down = (target - current + count) % count;
            int up = (current - target + count) % count;
            return down <= up ? ScanDown : ScanUp;
        }

        /// <summary>
        /// Non-wrapping 2-column grid step (matching <c>MenuItem_ListWindowCtrl</c>): walks row first with
        /// <c>Up</c>/<c>Down</c>, then column with <c>Left</c>/<c>Right</c> so odd final rows never stall.
        /// </summary>
        public static int StepTwoColGrid(int current, int target, int total)
        {
            if (total <= 1 || (uint)current >= (uint)total || (uint)target >= (uint)total || current == target)
                return 0;
            int curRow = current / 2;
            int curCol = current % 2;
            int dstRow = target / 2;
            int dstCol = target % 2;
            if (curRow < dstRow) return ScanDown;
            if (curRow > dstRow) return ScanUp;
            if (curCol < dstCol) return ScanRight;
            if (curCol > dstCol) return ScanLeft;
            return 0;
        }

        public static int DistanceTwoColGrid(int current, int target, int total)
        {
            if (total <= 1 || (uint)current >= (uint)total || (uint)target >= (uint)total) return 0;
            return Math.Abs(current / 2 - target / 2) + Math.Abs((current % 2) - (target % 2));
        }

        /// <summary>Non-wrapping 1-column step for the gear sort list.</summary>
        public static int StepLinear(int current, int target, int total)
        {
            if (total <= 1 || (uint)current >= (uint)total || (uint)target >= (uint)total || current == target)
                return 0;
            return current < target ? ScanDown : ScanUp;
        }

        public void Clear()
        {
            _goal = GoalKind.None;
            _target = -1;
            _confirm = false;
            _singleTapScan = 0;
            _lastDistance = -1;
            _stalls = 0;
            _attempts = 0;
            _waiting = false;
        }

        public void Reset()
        {
            Clear();
            _sentAny = false;
            _lastWasCommit = false;
        }

        /// <summary>
        /// Clicks top-bar tab <paramref name="tab"/> (0 Use, 1 Sort, 2 Sort Equipment, 3 Key Items).
        /// If focus is currently in a sub-list or sub-menu, cancels back to the top bar first, then picks the tab.
        /// </summary>
        public bool ClickBarTab(int tab, ItemsState state, double now)
        {
            if (state == null || !state.Open || state.SubMenuOpen) return false;
            if (!state.IsBarEntryEnabled(tab)) return false;
            // Already inside the exact clicked tab's view and not on the bar: nothing to switch.
            if (state.Focus == ItemsFocus.ItemListUse && tab == 0) return false;
            if (state.Focus == ItemsFocus.SortMenu && !state.SortIsGear && tab == 1) return false;
            if (state.Focus == ItemsFocus.SortMenu && state.SortIsGear && tab == 2) return false;
            if (state.Focus == ItemsFocus.KeyItems && tab == 3) return false;

            BeginGoal(GoalKind.PickBarTab, tab, confirm: true, state, now);
            return true;
        }

        /// <summary>Clicks a Sort sub-menu choice (0 Manual, 1 Auto).</summary>
        public bool ClickSortChoice(int choice, ItemsState state, double now)
        {
            if (state == null || !state.Open || state.Focus != ItemsFocus.SortMenu) return false;
            if ((uint)choice >= state.SortCount) return false;
            BeginGoal(GoalKind.PickSortChoice, choice, confirm: true, state, now);
            return true;
        }

        /// <summary>
        /// Clicks a 2-column Items or Key Items cell at flat slot <paramref name="flatIndex"/>.
        /// In Use mode, greyed/unusable items move the cursor to inspect without confirming; in Key Items,
        /// clicking moves the cursor to inspect without confirming (since Confirm exits Key Items).
        /// </summary>
        public bool ClickGridCell(int flatIndex, ItemsState state, double now)
        {
            if (state == null || !state.Open) return false;
            if (state.Focus is not (ItemsFocus.ItemListUse or ItemsFocus.ItemListSort or ItemsFocus.KeyItems))
                return false;
            if ((uint)flatIndex >= (uint)state.ListTotal) return false;

            var entry = state.Items[flatIndex];
            // Shop rule: a click on a cell the cursor is not on only moves there. Confirm is the click on the
            // cell it is already on (a usable item, or a sort-list pick). One click must not use an item or start a swap.
            bool onCursor = state.ListCursor == flatIndex;
            bool confirm;
            if (state.Focus == ItemsFocus.ItemListUse)
            {
                if (entry.Empty) return false;
                confirm = onCursor && entry.IsUsable;
            }
            else if (state.Focus == ItemsFocus.ItemListSort)
            {
                confirm = onCursor;
            }
            else // KeyItems: browse only (confirm would exit Key Items)
            {
                if (entry.Empty) return false;
                confirm = false;
            }

            BeginGoal(GoalKind.PickGridCell, flatIndex, confirm, state, now);
            return true;
        }

        /// <summary>Clicks a gear row during Equipment Manual Sort. Confirm only if the cursor is already on it.</summary>
        public bool ClickGearRow(int row, ItemsState state, double now)
        {
            if (state == null || !state.Open || state.Focus != ItemsFocus.GearListSort) return false;
            if ((uint)row >= (uint)state.ListTotal) return false;
            BeginGoal(GoalKind.PickGearRow, row, confirm: state.ListCursor == row, state, now);
            return true;
        }

        /// <summary>
        /// Clicks target row <paramref name="row"/> during Target Select.
        /// For all-target items, confirms when any target is valid; for single-target items, walks to the row and
        /// confirms only when <see cref="ItemsState.IsTargetValid"/> is true (hover/click on full-HP moves cursor only).
        /// </summary>
        public bool ClickTargetRow(int row, ItemsState state, double now)
        {
            if (state == null || !state.Open || state.Focus != ItemsFocus.TargetSelect) return false;
            if ((uint)row >= (uint)state.TargetCount) return false;
            bool confirm = state.TargetSingle ? state.IsTargetValid(row) : state.TargetMask != 0;
            BeginGoal(GoalKind.PickTargetRow, row, confirm, state, now);
            return true;
        }

        private ListPager _pager;

        /// <summary>Lane B509: whether a page walk is under way (the page keeps its window while the cursor walks).</summary>
        public bool Paging => _goal == GoalKind.Page;

        /// <summary>Lane B509: the row the page walk goes to (-1: none). A page key pressed while it walks pages on
        /// from here, as the row the cursor is walking to is the one the page shows for it.</summary>
        public int PageTarget => Paging ? _target : -1;

        /// <summary>
        /// Lane B509: walks the gear list's cursor to <paramref name="target"/> with the fewest taps
        /// (<see cref="ListPager"/>), confirming nothing.
        /// </summary>
        public bool Page(int target, ItemsState state, double now)
        {
            if (state == null || !state.Open || state.SubMenuOpen || state.ListCursor < 0) return false;
            if (target < 0 || target >= state.ListTotal || target == state.ListCursor) return false;
            BeginGoal(GoalKind.Page, target, confirm: false, state, now);
            _pager.Begin(target);
            return true;
        }

        /// <summary>Requests a single Cancel tap (matches keyboard X / Esc / mouse Back).</summary>
        public bool RequestCancel(ItemsState state, double now)
        {
            if (state == null || !state.Open || state.SubMenuOpen) return false;
            BeginGoal(GoalKind.Cancel, -1, confirm: false, state, now);
            return true;
        }

        /// <summary>Requests one scroll tap (<c>ScanUp</c>/<c>ScanDown</c>) for mouse wheel scrolling.</summary>
        public bool TapOnFocus(int scan, ItemsState state, double now)
        {
            if (state == null || !state.Open || state.SubMenuOpen) return false;
            if (scan == 0) return false;
            BeginGoal(GoalKind.SingleTap, -1, confirm: false, state, now);
            _singleTapScan = scan;
            return true;
        }

        private void BeginGoal(GoalKind kind, int target, bool confirm, ItemsState state, double now)
        {
            _goal = kind;
            _walk.Begin(); // lane B476: a new walk, for one move of the player's
            Jump.Begin(kind is GoalKind.PickBarTab or GoalKind.PickGridCell or GoalKind.PickGearRow);
            _target = target;
            _confirm = confirm;
            _originFocus = state.Focus;
            _originPickCount = state.PickCount;
            _singleTapScan = 0;
            _lastDistance = -1;
            _stalls = 0;
            _attempts = 0;
            _startedAt = now;
            _waiting = false;
        }

        public void Observe(ItemsState? state)
        {
            if (!_lastWasCommit || state == null || !state.Open) return;
            if (state.CtrlState != _commitCtrl
                || state.Focus != _commitFocus
                || state.PickCount != _commitPickCount
                || ActiveCursor(state) != _commitCursor)
            {
                _lastWasCommit = false;
            }
        }

        private CursorWalk _walk; // lane B476: this goal's walk of the game's cursor, for one move of the player's

        /// <summary>The same walk without its quiet flag (lane B476).</summary>
        public int NextScan(ItemsState state, bool itemsMenuOpen, bool blocked, bool playerActed, double now) =>
            NextScan(state, itemsMenuOpen, blocked, playerActed, now, out _);

        /// <summary>
        /// Lane B476 (menu-cursor-sound): <paramref name="quiet"/> is true when this tap is an extra one of the walk
        /// FFXU makes of the game's cursor for the player, to be fed quiet so the game's cursor sound is not started
        /// for it: the first direction tap the game answers keeps the sound, every later one of the walk is quiet.
        /// </summary>
        public int NextScan(ItemsState state, bool itemsMenuOpen, bool blocked, bool playerActed, double now, out bool quiet)
        {
            quiet = false;
            Observe(state);
            if (_goal == GoalKind.None) return 0;
            if (blocked || playerActed || !itemsMenuOpen || state == null || !state.Open || state.SubMenuOpen
                || now - _startedAt > 5.0 || _attempts > 48)
            {
                Clear();
                return 0;
            }

            _walk.Observe(ActiveCursor(state), state.BarCursor, state.SortCursor, state.TargetCursor); // lane B476
            if (_waiting && unchecked(state.Update - _sentAt) < SettleUpdates) return 0;
            _waiting = false;

            if (Jump.Answering(state.Update)) return 0;
            if (!state.InputReady || state.ListScrolling) return 0;

            if (_sentAny)
            {
                if (unchecked(state.Update - _lastSentUpdate) < SettleUpdates) return 0;
                if (_lastWasCommit)
                {
                    bool sameCommitState = state.CtrlState == _commitCtrl
                        && state.Focus == _commitFocus
                        && state.PickCount == _commitPickCount
                        && ActiveCursor(state) == _commitCursor;
                    if (sameCommitState && now - _commitAt < CommitHoldSeconds)
                        return 0;
                    if (!sameCommitState)
                        _lastWasCommit = false;
                }
            }

            int scan = PlanStep(state);
            if (scan == 0) return 0;

            _attempts++;
            _sentAt = state.Update;
            _waiting = true;
            _sentAny = true;
            _lastSentUpdate = state.Update;
            _lastWasCommit = scan == ScanConfirm || scan == ScanCancel;
            _commitCtrl = state.CtrlState;
            _commitFocus = state.Focus;
            _commitCursor = ActiveCursor(state);
            _commitPickCount = state.PickCount;
            _commitAt = now;
            // lane B509: the game's page key moves its cursor too, so a walk's page tap is quiet as its steps are
            quiet = _walk.Quiet(CursorWalk.MovesCursor(scan) || ListPager.IsPage(scan));
            return scan;
        }

        private int PlanStep(ItemsState s)
        {
            switch (_goal)
            {
                case GoalKind.Cancel:
                    if (s.Focus != _originFocus || s.PickCount != _originPickCount) { Clear(); return 0; }
                    Clear();
                    return ScanCancel;

                case GoalKind.SingleTap:
                    if (s.Focus != _originFocus) { Clear(); return 0; }
                    int tap = _singleTapScan;
                    Clear();
                    return tap;

                case GoalKind.Page:
                    if (s.Focus != _originFocus || s.SubMenuOpen || s.ListCursor < 0 || s.ListCursor >= s.ListTotal
                        || _target < 0 || _target >= s.ListTotal)
                    {
                        Clear();
                        return 0;
                    }
                    if (s.ListCursor == _target)
                    {
                        Clear();
                        return 0;
                    }
                    return _pager.Step(s.ListCursor, s.ListTop, s.ListVisibleRows, s.ListTotal);

                case GoalKind.PickBarTab:
                    if (!s.IsBarEntryEnabled(_target)) { Clear(); return 0; }
                    if (s.Focus != ItemsFocus.Bar)
                    {
                        // Pop out of current sub-focus (target / list / sort menu) back up to the top bar.
                        _lastDistance = -1;
                        _stalls = 0;
                        return ScanCancel;
                    }
                    if (Jump.Carries(GameMenuKind.MenuTabs, _target, s.BarCursor)) return 0;
                    return WalkWrapHorizontal(s.BarCursor, _target, s.BarCount, confirm: true);

                case GoalKind.PickSortChoice:
                    if (s.Focus != ItemsFocus.SortMenu || (uint)_target >= s.SortCount) { Clear(); return 0; }
                    return WalkWrapHorizontal(s.SortCursor, _target, s.SortCount, confirm: true);

                case GoalKind.PickGridCell:
                    if (s.Focus != _originFocus || s.PickCount != _originPickCount) { Clear(); return 0; }
                    if (Jump.Carries(GridMenu(s.Focus), _target, s.ListCursor)) return 0;
                    return WalkTwoCol(s.ListCursor, _target, s.ListTotal, _confirm);

                case GoalKind.PickGearRow:
                    if (s.Focus != ItemsFocus.GearListSort || s.PickCount != _originPickCount) { Clear(); return 0; }
                    if (Jump.Carries(GameMenuKind.GearSort, _target, s.ListCursor)) return 0;
                    return WalkLinear(s.ListCursor, _target, s.ListTotal, _confirm);

                case GoalKind.PickTargetRow:
                    if (s.Focus != ItemsFocus.TargetSelect) { Clear(); return 0; }
                    if (!s.TargetSingle)
                    {
                        Clear();
                        return _confirm && s.TargetMask != 0 ? ScanConfirm : 0;
                    }
                    return WalkWrapVertical(s.TargetCursor, _target, s.TargetCount, _confirm);

                default:
                    Clear();
                    return 0;
            }
        }

        /// <summary>The game's menu a two-column list is.</summary>
        private static GameMenuKind GridMenu(ItemsFocus focus) => focus switch
        {
            ItemsFocus.ItemListUse => GameMenuKind.Items,
            ItemsFocus.ItemListSort => GameMenuKind.ItemSort,
            ItemsFocus.KeyItems => GameMenuKind.KeyItems,
            _ => GameMenuKind.None,
        };

        private int WalkWrapHorizontal(int current, int target, int count, bool confirm)
        {
            if ((uint)current >= (uint)count || (uint)target >= (uint)count) { Clear(); return 0; }
            int dist = DistanceWrap(current, target, count);
            if (!CheckProgress(dist)) return 0;
            if (dist == 0) { Clear(); return confirm ? ScanConfirm : 0; }
            return StepHorizontalWrap(current, target, count);
        }

        private int WalkWrapVertical(int current, int target, int count, bool confirm)
        {
            if ((uint)current >= (uint)count || (uint)target >= (uint)count) { Clear(); return 0; }
            int dist = DistanceWrap(current, target, count);
            if (!CheckProgress(dist)) return 0;
            if (dist == 0) { Clear(); return confirm ? ScanConfirm : 0; }
            return StepVerticalWrap(current, target, count);
        }

        private int WalkTwoCol(int current, int target, int total, bool confirm)
        {
            if ((uint)current >= (uint)total || (uint)target >= (uint)total) { Clear(); return 0; }
            int dist = DistanceTwoColGrid(current, target, total);
            if (!CheckProgress(dist)) return 0;
            if (dist == 0) { Clear(); return confirm ? ScanConfirm : 0; }
            return StepTwoColGrid(current, target, total);
        }

        private int WalkLinear(int current, int target, int total, bool confirm)
        {
            if ((uint)current >= (uint)total || (uint)target >= (uint)total) { Clear(); return 0; }
            int dist = Math.Abs(current - target);
            if (!CheckProgress(dist)) return 0;
            if (dist == 0) { Clear(); return confirm ? ScanConfirm : 0; }
            return StepLinear(current, target, total);
        }

        private bool CheckProgress(int dist)
        {
            if (_lastDistance >= 0)
            {
                if (dist > _lastDistance)
                {
                    WrongWays++;
                    Clear();
                    return false;
                }
                if (dist == _lastDistance && dist > 0)
                {
                    if (++_stalls > MaxStalls)
                    {
                        StallAborts++;
                        Clear();
                        return false;
                    }
                }
                else if (dist < _lastDistance)
                {
                    _stalls = 0;
                }
            }
            _lastDistance = dist;
            return true;
        }

        private static int ActiveCursor(ItemsState s) => s.Focus switch
        {
            ItemsFocus.Bar => s.BarCursor,
            ItemsFocus.SortMenu => s.SortCursor,
            ItemsFocus.TargetSelect => s.TargetCursor,
            _ => s.ListCursor,
        };
    }
}
