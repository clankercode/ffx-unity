#nullable enable
using System;

namespace FFXU.Runtime.UI.Formation
{
    /// <summary>
    /// Plans and paces the game's own DirectInput scan codes to drive FFX's Formation page from mouse/touch clicks
    /// without ever writing party memory directly (lane B117).
    /// <para>
    /// Enforces lane B29 (sends inputs only while the game's Formation menu is open and ready), hover-never-sends
    /// (CSS hover only), wrap-aware shortest-path cursor walking re-planned from the game's authoritative cursor on
    /// every settled update, wrong-way/stall aborts, and a commit gate so rapid clicks never bleed across phases.
    /// </para>
    /// </summary>
    public sealed class FormationDriver
    {
        public const int ScanConfirm = 0x1c;
        public const int ScanCancel = 0x2d;
        public const int ScanUp = 0xc8;
        public const int ScanDown = 0xd0;

        /// <summary>Game updates to wait between consecutive taps so the game samples press + release cleanly.</summary>
        public const int SettleUpdates = 5;
        /// <summary>Max seconds to hold after Confirm/Cancel waiting for the game's state to move on.</summary>
        public const double CommitHoldSeconds = 1.0;
        /// <summary>Max consecutive movement taps that leave the game's cursor unmoved before aborting.</summary>
        public const int MaxStalls = 6;

        private enum GoalKind : byte
        {
            None = 0,
            PickRow = 1,
            Cancel = 2,
        }

        private GoalKind _goal;
        private int _target = -1;
        private bool _originPickingSecond;
        private int _originPendingPick = -1;
        private int _lastDistance = -1;
        private int _stalls;
        private int _attempts;
        private double _startedAt;
        private uint _sentAt;
        private bool _waiting;

        // Cross-goal settle/commit gate (preserved across Clear() so rapid clicks wait for the last tap to land).
        private bool _sentAny;
        private uint _lastSentUpdate;
        private bool _lastWasCommit;
        private uint _commitCtrl;
        private int _commitFrom;
        private int _commitTo;
        private double _commitAt;

        public bool Busy => _goal != GoalKind.None;
        public int TargetRow => _goal == GoalKind.PickRow ? _target : -1;
        public int WrongWays { get; private set; }
        public int StallAborts { get; private set; }

        /// <summary>
        /// Shortest wrap-aware tap from <paramref name="current"/> to <paramref name="target"/> in a list of
        /// <paramref name="count"/> rows (matching <c>TkMenuCtrlMain</c>'s wrapping up/down over <c>ListMax2</c>).
        /// Returns 0 when already on target or out of range.
        /// </summary>
        public static int Step(int current, int target, int count)
        {
            if (count <= 1 || (uint)current >= (uint)count || (uint)target >= (uint)count || current == target)
                return 0;
            int down = (target - current + count) % count;
            int up = (current - target + count) % count;
            return down <= up ? ScanDown : ScanUp;
        }

        /// <summary>Minimum up/down taps from <paramref name="current"/> to <paramref name="target"/> with wrap.</summary>
        public static int Distance(int current, int target, int count)
        {
            if (count <= 1 || (uint)current >= (uint)count || (uint)target >= (uint)count)
                return 0;
            int down = (target - current + count) % count;
            int up = (current - target + count) % count;
            return down <= up ? down : up;
        }

        public void Clear()
        {
            _goal = GoalKind.None;
            _target = -1;
            _originPickingSecond = false;
            _originPendingPick = -1;
            _lastDistance = -1;
            _stalls = 0;
            _attempts = 0;
            _waiting = false;
        }

        /// <summary>Resets all state including the cross-goal settle gate (when Formation closes).</summary>
        public void Reset()
        {
            Clear();
            _sentAny = false;
            _lastWasCommit = false;
        }

        /// <summary>
        /// Requests picking (or swapping with) <paramref name="row"/> via mouse/touch click.
        /// Refuses locked/greyed rows and refuses clicking the already-grabbed first pick.
        /// </summary>
        public bool ClickRow(int row, FormationState state, double now)
        {
            if (state == null || !state.Open) return false;
            int count = state.RowCount;
            if ((uint)row >= (uint)count) return false;
            if (state.IsLocked(row)) return false;
            if (state.PickingSecond && row == state.PendingPick) return false;

            _goal = GoalKind.PickRow;
            _walk.Begin(); // lane B476: a new walk, for one move of the player's
            _target = row;
            _originPickingSecond = state.PickingSecond;
            _originPendingPick = state.PendingPick;
            _lastDistance = -1;
            _stalls = 0;
            _attempts = 0;
            _startedAt = now;
            _waiting = false;
            return true;
        }

        /// <summary>Requests a single Cancel tap (drops a pending pick, or closes Formation if none is pending).</summary>
        public bool RequestCancel(FormationState state, double now)
        {
            if (state == null || !state.Open) return false;
            _goal = GoalKind.Cancel;
            _walk.Begin(); // lane B476: a new walk, for one move of the player's
            _target = -1;
            _originPickingSecond = state.PickingSecond;
            _originPendingPick = state.PendingPick;
            _lastDistance = -1;
            _stalls = 0;
            _attempts = 0;
            _startedAt = now;
            _waiting = false;
            return true;
        }

        /// <summary>
        /// Refreshes the post-commit hold gate when the game's state has moved on (even while the driver is idle,
        /// e.g. after picking by mouse and cancelling by keyboard).
        /// </summary>
        public void Observe(FormationState? state)
        {
            if (!_lastWasCommit || state == null || !state.Open) return;
            if (state.CtrlState != _commitCtrl || state.SwapFrom != _commitFrom || state.SwapTo != _commitTo)
                _lastWasCommit = false;
        }

        /// <summary>
        /// Computes the next scan code to tap for <paramref name="state"/> (0: wait or finished).
        /// Enforces B29: returns 0 and clears whenever <paramref name="formationMenuOpen"/> is false or
        /// <paramref name="blocked"/> / <paramref name="playerActed"/> is true.
        /// </summary>
        private CursorWalk _walk; // lane B476: this goal's walk of the game's cursor, for one move of the player's

        /// <summary>The same walk without its quiet flag (lane B476).</summary>
        public int NextScan(FormationState state, bool formationMenuOpen, bool blocked, bool playerActed, double now) =>
            NextScan(state, formationMenuOpen, blocked, playerActed, now, out _);

        /// <summary>
        /// Lane B476 (menu-cursor-sound): <paramref name="quiet"/> is true when this tap is an extra one of the walk
        /// FFXU makes of the game's cursor for the player, to be fed quiet so the game's cursor sound is not started
        /// for it: the first direction tap the game answers keeps the sound, every later one of the walk is quiet.
        /// </summary>
        public int NextScan(FormationState state, bool formationMenuOpen, bool blocked, bool playerActed, double now, out bool quiet)
        {
            quiet = false;
            Observe(state);
            if (_goal == GoalKind.None) return 0;
            if (blocked || playerActed || !formationMenuOpen || state == null || !state.Open
                || state.RowCount <= 0 || now - _startedAt > 4.0 || _attempts > 24)
            {
                Clear();
                return 0;
            }

            _walk.Observe(state.ActiveCursor, (int)state.CtrlState); // lane B476
            if (_waiting && unchecked(state.Update - _sentAt) < SettleUpdates) return 0;
            _waiting = false;

            // Never tap during 1-update transition states (0x0a..0x0d, 0x11..0x13, 0x15..0x18).
            if (!state.InputReady) return 0;

            if (_sentAny)
            {
                if (unchecked(state.Update - _lastSentUpdate) < SettleUpdates) return 0;
                if (_lastWasCommit)
                {
                    bool sameCommitState = state.CtrlState == _commitCtrl
                        && state.SwapFrom == _commitFrom
                        && state.SwapTo == _commitTo;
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
            _commitFrom = state.SwapFrom;
            _commitTo = state.SwapTo;
            _commitAt = now;
            quiet = _walk.Quiet(CursorWalk.MovesCursor(scan));
            return scan;
        }

        private int PlanStep(FormationState s)
        {
            if (_goal == GoalKind.Cancel)
            {
                if (s.PickingSecond != _originPickingSecond || s.PendingPick != _originPendingPick)
                {
                    Clear();
                    return 0;
                }
                Clear();
                return ScanCancel;
            }

            if (_goal == GoalKind.PickRow)
            {
                // Phase moved on (e.g. a prior confirm took effect or user cancelled): abort instead of tapping blind.
                if (s.PickingSecond != _originPickingSecond || s.PendingPick != _originPendingPick)
                {
                    Clear();
                    return 0;
                }
                int count = s.RowCount;
                if ((uint)_target >= (uint)count || s.IsLocked(_target) || (s.PickingSecond && _target == s.PendingPick))
                {
                    Clear();
                    return 0;
                }
                int current = s.ActiveCursor;
                if ((uint)current >= (uint)count)
                {
                    Clear();
                    return 0;
                }

                int dist = Distance(current, _target, count);
                if (_lastDistance >= 0)
                {
                    if (dist > _lastDistance)
                    {
                        WrongWays++;
                        Clear();
                        return 0;
                    }
                    if (dist == _lastDistance && dist > 0)
                    {
                        if (++_stalls > MaxStalls)
                        {
                            StallAborts++;
                            Clear();
                            return 0;
                        }
                    }
                    else if (dist < _lastDistance)
                    {
                        _stalls = 0;
                    }
                }
                _lastDistance = dist;

                if (dist == 0)
                {
                    Clear();
                    return ScanConfirm;
                }
                return Step(current, _target, count);
            }

            Clear();
            return 0;
        }
    }
}
