#nullable enable
using System;
using System.Collections.Generic;

namespace FFXU.Runtime.UI.Arena
{
    /// <summary>
    /// Plans and paces the game's own keyboard scan codes to drive FFX's Monster Arena (<c>sa_menu</c>, slot
    /// <c>0xb</c>) from mouse/touch clicks without ever mutating guest memory (lane B289).
    /// <para>
    /// Follows lane B29 (sends inputs only while slot <c>0xb</c> is open and ready) and lanes B70/B85 (hover never
    /// sends inputs; first click on an unselected cell/row walks the cursor via BFS over the page's live navigation
    /// graph; second click on the already-selected item confirms with a settle + commit-hold gate so a double click
    /// never bleeds into the newly opened dialog or next page).
    /// </para>
    /// </summary>
    public sealed class ArenaDriver
    {
        public const int ScanConfirm = 0x1c;
        public const int ScanCancel = 0x2d;
        public const int ScanUp = 0xc8;
        public const int ScanDown = 0xd0;
        public const int ScanLeft = 0xcb;
        public const int ScanRight = 0xcd;

        internal const int SettleUpdates = 5;
        internal const double CommitHoldSeconds = 1.0;

        private enum GoalKind : byte
        {
            None = 0,
            FocusItem = 1,
            ConfirmItem = 2,
            SingleTap = 3,
            AnswerDialog = 4,
        }

        private GoalKind _goal;
        private int _targetRec = -1;
        private int _singleScan;
        private uint _originPage;
        private bool _originDialog;
        private int _attempts;
        private double _startedAt;
        private bool _waiting;
        private uint _sentAt;

        private bool _sentAny;
        private uint _lastSentUpdate;
        private bool _lastWasCommit;
        private uint _commitPage;
        private bool _commitDialog;
        private int _commitTarget = -1;
        private double _commitAt;

        private readonly Queue<int> _bfsQueue = new Queue<int>(32);
        private readonly Dictionary<int, int> _firstDir = new Dictionary<int, int>(32);

        public bool Busy => _goal != GoalKind.None;

        public void Clear()
        {
            _goal = GoalKind.None;
            _targetRec = -1;
            _singleScan = 0;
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
        /// B85 click rule on an Area cell or Fiend row: first click on an unselected item walks the cursor there
        /// without confirming; clicking the already-selected item confirms it when <paramref name="allowConfirm"/> is true.
        /// </summary>
        public void ClickItem(int recIndex, bool allowConfirm, ArenaState state, double now)
        {
            if (recIndex < 0 || !state.Open || !state.Ready || state.Busy) return;
            if (state.TargetRec == recIndex && allowConfirm)
                StartGoal(GoalKind.ConfirmItem, recIndex, state, now);
            else
                StartGoal(GoalKind.FocusItem, recIndex, state, now);
        }

        /// <summary>Sends a single bounded navigation tap (Prev/Next page, Back/Exit, wheel step).</summary>
        public void Tap(int scan, ArenaState state, double now)
        {
            if (scan <= 0 || !state.Open || !state.Ready || state.Busy) return;
            StartGoal(GoalKind.SingleTap, -1, state, now);
            _singleScan = scan;
        }

        /// <summary>Clicks Yes/No (or OK on a notice) inside the active modal dialog without bleeding past it.</summary>
        public void AnswerDialog(int recIndex, ArenaState state, double now)
        {
            if (!state.Open || !state.Ready || state.Busy || !state.DialogOpen) return;
            if (recIndex < 0)
            {
                Tap(ScanConfirm, state, now);
                return;
            }
            StartGoal(GoalKind.AnswerDialog, recIndex, state, now);
        }

        private void StartGoal(GoalKind kind, int targetRec, ArenaState state, double now)
        {
            _goal = kind;
            _walk.Begin(); // lane B476: a new walk, for one move of the player's
            _targetRec = targetRec;
            _singleScan = 0;
            _originPage = state.Page;
            _originDialog = state.DialogOpen;
            _attempts = 0;
            _startedAt = now;
            _waiting = false;
        }

        /// <summary>
        /// Computes the next scan code to tap for <paramref name="state"/> (0: wait or finished).
        /// Enforces B29: returns 0 and clears whenever the menu closes, blocks, or the player acts.
        /// </summary>
        private CursorWalk _walk; // lane B476: this goal's walk of the game's cursor, for one move of the player's

        /// <summary>The same walk without its quiet flag (lane B476).</summary>
        public int NextScan(ArenaState state, bool maskUp, bool blocked, bool playerActed, double now) =>
            NextScan(state, maskUp, blocked, playerActed, now, out _);

        /// <summary>
        /// Lane B476 (menu-cursor-sound): <paramref name="quiet"/> is true when this tap is an extra one of the walk
        /// FFXU makes of the game's cursor for the player, to be fed quiet so the game's cursor sound is not started
        /// for it: the first direction tap the game answers keeps the sound, every later one of the walk is quiet.
        /// </summary>
        public int NextScan(ArenaState state, bool maskUp, bool blocked, bool playerActed, double now, out bool quiet)
        {
            quiet = false;
            if (_goal == GoalKind.None) return 0;
            _walk.Observe((int)state.Page, state.TargetRec); // lane B476
            if (blocked || playerActed || !maskUp || !state.Open || !state.Ready || state.Busy
                || now - _startedAt > 4.0 || _attempts > 48)
            {
                Clear();
                return 0;
            }

            if (_sentAny && unchecked(state.Update - _lastSentUpdate) < SettleUpdates)
                return 0;

            if (_lastWasCommit)
            {
                bool moved = state.Page != _commitPage || state.DialogOpen != _commitDialog || state.TargetRec != _commitTarget;
                if (!moved && now - _commitAt < CommitHoldSeconds)
                    return 0;
                _lastWasCommit = false;
            }

            if (_waiting && unchecked(state.Update - _sentAt) < SettleUpdates)
                return 0;
            _waiting = false;

            if (state.Page != _originPage || state.DialogOpen != _originDialog)
            {
                Clear();
                return 0;
            }

            switch (_goal)
            {
                case GoalKind.SingleTap:
                {
                    int scan = _singleScan;
                    bool isCommit = scan == ScanConfirm || scan == ScanCancel;
                    Clear();
                    return Emit(scan, state, isCommit, now, out quiet);
                }
                case GoalKind.FocusItem:
                {
                    if (state.TargetRec == _targetRec)
                    {
                        Clear();
                        return 0;
                    }
                    int dirScan = NextStepScan(state, state.TargetRec, _targetRec);
                    if (dirScan == 0)
                    {
                        Clear();
                        return 0;
                    }
                    return Emit(dirScan, state, false, now, out quiet);
                }
                case GoalKind.ConfirmItem:
                {
                    if (state.TargetRec != _targetRec)
                    {
                        // B85 safety: abort if the cursor moved away between click and emit so an unintended item is never confirmed.
                        Clear();
                        return 0;
                    }
                    Clear();
                    return Emit(ScanConfirm, state, true, now, out quiet);
                }
                case GoalKind.AnswerDialog:
                {
                    if (!state.DialogOpen)
                    {
                        Clear();
                        return 0;
                    }
                    if (state.TargetRec != _targetRec)
                    {
                        int dirScan = NextStepScan(state, state.TargetRec, _targetRec);
                        if (dirScan == 0)
                        {
                            Clear();
                            return 0;
                        }
                        return Emit(dirScan, state, false, now, out quiet);
                    }
                    Clear();
                    return Emit(ScanConfirm, state, true, now, out quiet);
                }
                default:
                    Clear();
                    return 0;
            }
        }

        private int Emit(int scan, ArenaState state, bool isCommit, double now, out bool quiet)
        {
            quiet = false;
            if (scan <= 0) return 0;
            _attempts++;
            _waiting = true;
            _sentAt = state.Update;
            _sentAny = true;
            _lastSentUpdate = state.Update;
            if (isCommit)
            {
                _lastWasCommit = true;
                _commitPage = state.Page;
                _commitDialog = state.DialogOpen;
                _commitTarget = state.TargetRec;
                _commitAt = now;
            }
            quiet = _walk.Quiet(CursorWalk.MovesCursor(scan));
            return scan;
        }

        /// <summary>
        /// Computes the first directional scan code along a shortest path from <paramref name="fromRec"/> to
        /// <paramref name="toRec"/> using the current page's live 4-way navigation links (<c>Nav[0..4]</c>).
        /// </summary>
        public int NextStepScan(ArenaState state, int fromRec, int toRec)
        {
            if (fromRec < 0 || toRec < 0 || fromRec == toRec) return 0;
            _bfsQueue.Clear();
            _firstDir.Clear();

            var start = state.FindByRec(fromRec);
            if (start == null) return 0;

            _firstDir[fromRec] = -1;
            for (int d = 0; d < 4; d++)
            {
                int next = start.Nav[d];
                if (next < 0) continue;
                if (next == toRec) return DirToScan(d);
                if (!_firstDir.ContainsKey(next))
                {
                    _firstDir[next] = d;
                    _bfsQueue.Enqueue(next);
                }
            }

            while (_bfsQueue.Count > 0)
            {
                int cur = _bfsQueue.Dequeue();
                int rootDir = _firstDir[cur];
                var item = state.FindByRec(cur);
                if (item == null) continue;
                for (int d = 0; d < 4; d++)
                {
                    int next = item.Nav[d];
                    if (next < 0) continue;
                    if (next == toRec) return DirToScan(rootDir);
                    if (!_firstDir.ContainsKey(next))
                    {
                        _firstDir[next] = rootDir;
                        _bfsQueue.Enqueue(next);
                    }
                }
            }
            return 0;
        }

        private static int DirToScan(int dir) => dir switch
        {
            0 => ScanUp,
            1 => ScanDown,
            2 => ScanLeft,
            3 => ScanRight,
            _ => 0,
        };
    }
}
