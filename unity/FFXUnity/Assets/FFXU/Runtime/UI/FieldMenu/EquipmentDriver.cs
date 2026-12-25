#nullable enable
using System;
using FFXU.Interop;

namespace FFXU.Runtime.UI.FieldMenu
{
    /// <summary>
    /// Plans and paces the game's own DirectInput scan codes to drive FFX's Equipment page from mouse/touch clicks
    /// without ever writing inventory or party memory directly (lane B153, lane B29).
    /// <para>
    /// Hover highlights and fills the comparison pane only (never sends inputs). Clicking a slot flips to it and opens
    /// its list; clicking a gear row walks the game's non-wrapping list cursor (<c>TkMenuListWindowCtrl</c>) and
    /// confirms; clicking a member in the strip cancels out of any open list and walks shortest wrap-aware L1/R1 taps;
    /// clicking Yes/No answers the HP/MP drop confirmation dialog; Back sends the game's own Cancel.
    /// </para>
    /// </summary>
    public sealed class EquipmentDriver
    {
        public const int ScanConfirm = 0x1c;
        public const int ScanCancel = 0x2d;
        public const int ScanUp = 0xc8;
        public const int ScanDown = 0xd0;
        public const int ScanL1 = 0x1f;
        public const int ScanR1 = 0x20;
        public const int ScanL2 = 0xc9;
        public const int ScanR2 = 0xd1;

        public const int SettleUpdates = 5;
        public const double CommitHoldSeconds = 1.0;
        public const int MaxStalls = 6;

        private enum GoalKind : byte
        {
            None = 0,
            OpenSlot = 1,
            EquipRow = 2,
            SwitchMember = 3,
            AnswerDialog = 4,
            Cancel = 5,
            Page = 63,
        }

        private GoalKind _goal;
        private int _target;
        private bool _targetYes;
        private bool _originListOpen;
        private bool _originDialogOpen;
        private byte _originAltMode;
        private byte _originPlayerPos;
        private int _lastDistance = -1;
        private int _stalls;
        private int _attempts;
        private double _startedAt;
        private uint _sentAt;
        private bool _waiting;

        // Cross-goal settle/commit gate (preserved across Clear() so rapid clicks never bleed across phases).
        private bool _sentAny;
        private uint _lastSentUpdate;
        private bool _lastWasCommit;
        private uint _commitCtrl;
        private bool _commitListOpen;
        private bool _commitDialogOpen;
        private double _commitAt;

        /// <summary>Lane menu-instant-select-lists: a click's way to its entry; the keys are what is left when it cannot be had.</summary>
        internal readonly ClickJump Jump = new ClickJump();

        public bool Busy => _goal != GoalKind.None;
        public int WrongWays { get; private set; }
        public int StallAborts { get; private set; }

        /// <summary>
        /// Next tap to walk the game's non-wrapping gear list cursor from <paramref name="current"/> to
        /// <paramref name="target"/> in <paramref name="count"/> rows (uses L2/R2 page jumps when strictly faster
        /// and safe, otherwise Up/Down). Returns 0 when already on target or out of range.
        /// </summary>
        public static int ListStep(int current, int target, int count, int first = 0, int visible = 5)
        {
            if (count <= 1 || (uint)current >= (uint)count || (uint)target >= (uint)count || current == target)
                return 0;
            int page = visible > 1 ? visible : 5;
            if (target < current)
            {
                if (current - target >= page && first > 0)
                    return ScanL2;
                return ScanUp;
            }
            if (target - current >= page && first + page < count)
                return ScanR2;
            return ScanDown;
        }

        /// <summary>Shortest wrap-aware L1/R1 tap from <paramref name="currentPos"/> to <paramref name="targetPos"/>.</summary>
        public static int MemberStep(int currentPos, int targetPos, int count)
        {
            if (count <= 1 || (uint)currentPos >= (uint)count || (uint)targetPos >= (uint)count || currentPos == targetPos)
                return 0;
            int next = (targetPos - currentPos + count) % count;
            int prev = (currentPos - targetPos + count) % count;
            return next <= prev ? ScanR1 : ScanL1;
        }

        /// <summary>Minimum wrap-aware L1/R1 taps between member positions.</summary>
        public static int MemberDistance(int currentPos, int targetPos, int count)
        {
            if (count <= 1 || (uint)currentPos >= (uint)count || (uint)targetPos >= (uint)count)
                return 0;
            int next = (targetPos - currentPos + count) % count;
            int prev = (currentPos - targetPos + count) % count;
            return next <= prev ? next : prev;
        }

        public void Clear()
        {
            _goal = GoalKind.None;
            _target = -1;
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

        /// <summary>Clicks Weapon (0) or Armour (1) slot: selects and opens its list (cancels other slot's list first).</summary>
        public bool ClickSlot(int slot, EquipmentState state, double now)
        {
            if (state == null || !state.Open || state.DialogOpen) return false;
            if (slot != 0 && slot != 1) return false;
            if (state.ListOpen && state.AltMode == slot) return false; // already open
            StartGoal(GoalKind.OpenSlot, slot, state, now);
            return true;
        }

        /// <summary>Clicks a gear row in the open list: walks the game's cursor to <paramref name="gameIndex"/> and confirms.</summary>
        public bool ClickGearRow(int gameIndex, EquipmentState state, double now)
        {
            if (state == null || !state.Open || !state.ListOpen || state.DialogOpen) return false;
            if ((uint)gameIndex >= (uint)state.Entries.Count) return false;
            StartGoal(GoalKind.EquipRow, gameIndex, state, now);
            return true;
        }

        /// <summary>Clicks a member in the top strip: cancels an open list if needed, then walks L1/R1 to <paramref name="targetPos"/>.</summary>
        public bool ClickMember(int targetPos, EquipmentState state, double now)
        {
            if (state == null || !state.Open || state.DialogOpen) return false;
            if (state.PlayerCount <= 1 || (uint)targetPos >= (uint)state.PlayerCount) return false;
            if (targetPos == state.PlayerPos && !state.ListOpen) return false;
            StartGoal(GoalKind.SwitchMember, targetPos, state, now);
            return true;
        }

        private ListPager _pager;

        /// <summary>Lane B509: whether a page walk is under way (the page keeps its window while the cursor walks).</summary>
        public bool Paging => _goal == GoalKind.Page;

        /// <summary>Lane B509: the row the page walk goes to (-1: none). A page key pressed while it walks pages on
        /// from here, as the row the cursor is walking to is the one the page shows for it.</summary>
        public int PageTarget => Paging ? _target : -1;

        /// <summary>
        /// Lane B509: walks the game's list cursor to <paramref name="target"/> with the fewest taps
        /// (<see cref="ListPager"/>: the game's page keys where they save steps), confirming nothing.
        /// </summary>
        public bool Page(int target, EquipmentState state, double now)
        {
            if (state == null || !state.Open || !state.ListOpen || state.DialogOpen || state.ListCursor < 0) return false;
            if (target < 0 || target >= state.Entries.Count || target == state.ListCursor) return false;
            StartGoal(GoalKind.Page, target, state, now);
            _pager.Begin(target);
            return true;
        }

        /// <summary>Answers the HP/MP drop Yes/No confirmation dialog.</summary>
        public bool AnswerDialog(bool yes, EquipmentState state, double now)
        {
            if (state == null || !state.Open || !state.DialogOpen) return false;
            StartGoal(GoalKind.AnswerDialog, 0, state, now);
            _targetYes = yes;
            return true;
        }

        /// <summary>Requests a single Cancel tap (closes dialog -> closes list -> closes Equipment page).</summary>
        public bool RequestCancel(EquipmentState state, double now)
        {
            if (state == null || !state.Open) return false;
            StartGoal(GoalKind.Cancel, -1, state, now);
            return true;
        }

        private void StartGoal(GoalKind kind, int target, EquipmentState state, double now)
        {
            _goal = kind;
            _walk.Begin(); // lane B476: a new walk, for one move of the player's
            Jump.Begin(kind == GoalKind.EquipRow);
            _target = target;
            _originListOpen = state.ListOpen;
            _originDialogOpen = state.DialogOpen;
            _originAltMode = state.AltMode;
            _originPlayerPos = state.PlayerPos;
            _lastDistance = -1;
            _stalls = 0;
            _attempts = 0;
            _startedAt = now;
            _waiting = false;
        }

        public void Observe(EquipmentState? state)
        {
            if (!_lastWasCommit || state == null || !state.Open) return;
            if (state.CtrlState != _commitCtrl
                || state.ListOpen != _commitListOpen
                || state.DialogOpen != _commitDialogOpen)
            {
                _lastWasCommit = false;
            }
        }

        /// <summary>
        /// Computes the next scan code to tap for <paramref name="state"/> (0: wait or finished).
        /// Enforces lane B29: clears and returns 0 whenever the Equipment page is not open, blocked, or player acted.
        /// </summary>
        private CursorWalk _walk; // lane B476: this goal's walk of the game's cursor, for one move of the player's

        /// <summary>The same walk without its quiet flag (lane B476).</summary>
        public int NextScan(EquipmentState state, bool equipMenuOpen, bool blocked, bool playerActed, double now) =>
            NextScan(state, equipMenuOpen, blocked, playerActed, now, out _);

        /// <summary>
        /// Lane B476 (menu-cursor-sound): <paramref name="quiet"/> is true when this tap is an extra one of the walk
        /// FFXU makes of the game's cursor for the player, to be fed quiet so the game's cursor sound is not started
        /// for it: the first direction tap the game answers keeps the sound, every later one of the walk is quiet.
        /// </summary>
        public int NextScan(EquipmentState state, bool equipMenuOpen, bool blocked, bool playerActed, double now, out bool quiet)
        {
            quiet = false;
            Observe(state);
            if (_goal == GoalKind.None) return 0;
            if (blocked || playerActed || !equipMenuOpen || state == null || !state.Open
                || now - _startedAt > 5.0 || _attempts > 80)
            {
                Clear();
                return 0;
            }

            _walk.Observe(state.ListCursor, state.PlayerPos, state.AltMode); // lane B476
            if (_waiting && unchecked(state.Update - _sentAt) < SettleUpdates) return 0;
            _waiting = false;

            if (Jump.Answering(state.Update)) return 0;
            if (!state.InputReady || state.ListScrolling) return 0;

            if (_sentAny)
            {
                if (unchecked(state.Update - _lastSentUpdate) < SettleUpdates) return 0;
                if (_lastWasCommit)
                {
                    bool same = state.CtrlState == _commitCtrl
                        && state.ListOpen == _commitListOpen
                        && state.DialogOpen == _commitDialogOpen;
                    if (same && now - _commitAt < CommitHoldSeconds)
                        return 0;
                    if (!same)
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
            _commitListOpen = state.ListOpen;
            _commitDialogOpen = state.DialogOpen;
            _commitAt = now;
            // lane B509: the game's page key moves its cursor too, so a walk's page tap is quiet as its steps are
            quiet = _walk.Quiet(CursorWalk.MovesCursor(scan) || ListPager.IsPage(scan));
            return scan;
        }

        private int PlanStep(EquipmentState s)
        {
            switch (_goal)
            {
                case GoalKind.Cancel:
                    if (s.ListOpen != _originListOpen || s.DialogOpen != _originDialogOpen)
                    {
                        Clear();
                        return 0;
                    }
                    Clear();
                    return ScanCancel;

                case GoalKind.AnswerDialog:
                    if (!s.DialogOpen)
                    {
                        Clear();
                        return 0;
                    }
                    if (!s.DialogIsYesNo)
                    {
                        Clear();
                        return ScanConfirm;
                    }
                    if (!_targetYes)
                    {
                        Clear();
                        return ScanCancel;
                    }
                    if (s.DialogCursor != 0) return ScanUp;
                    Clear();
                    return ScanConfirm;

                case GoalKind.Page:
                    if (!s.ListOpen || s.DialogOpen || s.AltMode != _originAltMode || s.PlayerPos != _originPlayerPos
                        || s.ListCursor < 0 || (uint)s.ListCursor >= (uint)s.Entries.Count
                        || (uint)_target >= (uint)s.Entries.Count)
                    {
                        Clear();
                        return 0;
                    }
                    if (s.ListCursor == _target)
                    {
                        Clear();
                        return 0;
                    }
                    return _pager.Step(s.ListCursor, s.ListFirst, s.ListVisible, s.Entries.Count);

                case GoalKind.OpenSlot:
                    if (s.DialogOpen) { Clear(); return 0; }
                    if (s.ListOpen)
                    {
                        if (s.AltMode == _target) { Clear(); return 0; }
                        return ScanCancel;
                    }
                    if (s.AltMode != _target)
                        return ScanDown; // Up/Down toggles Weapon <-> Armour in TkMenuCtrlEquip state 10
                    Clear();
                    return ScanConfirm;

                case GoalKind.SwitchMember:
                    if (s.DialogOpen || s.PlayerCount <= 1 || (uint)_target >= (uint)s.PlayerCount)
                    {
                        Clear();
                        return 0;
                    }
                    if (s.ListOpen) return ScanCancel;
                    if (s.PlayerPos == _target) { Clear(); return 0; }
                    if (!s.CanSwitchMember) return 0;
                    {
                        int dist = MemberDistance(s.PlayerPos, _target, s.PlayerCount);
                        if (!CheckProgress(dist)) return 0;
                        return MemberStep(s.PlayerPos, _target, s.PlayerCount);
                    }

                case GoalKind.EquipRow:
                    if (!s.ListOpen || s.DialogOpen || s.AltMode != _originAltMode || s.PlayerPos != _originPlayerPos)
                    {
                        Clear();
                        return 0;
                    }
                    int count = s.Entries.Count;
                    int cur = s.ListCursor;
                    if ((uint)_target >= (uint)count || (uint)cur >= (uint)count)
                    {
                        Clear();
                        return 0;
                    }
                    if (Jump.Carries(GameMenuKind.Equipment, _target, cur)) return 0;
                    int rowDist = Math.Abs(cur - _target);
                    if (!CheckProgress(rowDist)) return 0;
                    if (rowDist == 0)
                    {
                        Clear();
                        return ScanConfirm;
                    }
                    return ListStep(cur, _target, count, s.ListFirst, s.ListVisible);

                default:
                    Clear();
                    return 0;
            }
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
    }
}
