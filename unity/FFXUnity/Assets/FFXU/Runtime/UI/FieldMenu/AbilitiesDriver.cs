#nullable enable
using System;
using FFXU.Interop;
using FFXU.Runtime.UI.Battle;

namespace FFXU.Runtime.UI.FieldMenu
{
    /// <summary>
    /// Walks FFX's Triangle › Abilities page from mouse/touch clicks and the wheel by pacing the same key taps a player
    /// would press (lane B29: taps, then Confirm), never writing game memory (lane B152).
    /// <para>
    /// The list (<c>MenuItem_ListWindowCtrl</c>) is two columns: Up/Down move a line, Left/Right a column. The target
    /// window (<c>MenuItem_TargetWindowCtrl</c>) moves with Up/Down and wraps. L1/R1 (<c>TkMenuSetPrev/NextPlayer</c>,
    /// pad bits 4/8 alone) show the previous/next member while the list waits.
    /// </para>
    /// </summary>
    public sealed class AbilitiesDriver
    {
        public const int ScanConfirm = CommandList.Confirm;
        public const int ScanCancel = 0x2d;
        public const int ScanUp = CommandList.Up;
        public const int ScanDown = CommandList.Down;
        public const int ScanLeft = CommandList.Left;
        public const int ScanRight = CommandList.Right;
        public const int ScanL1 = 0x1f;
        public const int ScanR1 = 0x20;

        public const int SettleUpdates = 5;
        public const double CommitHoldSeconds = 1.0;
        public const int MaxStalls = 6;

        private enum Goal : byte { None, Cell, Target, Member, Cancel, Tap }

        private Goal _goal;
        private int _target = -1;
        private bool _confirm;
        private bool _originTarget;
        private byte _originChr;
        private uint _originCtrl;
        private ushort _originCommand;
        private bool _originSingle;
        private bool _originAeons;
        private byte _originTargetChr = 0xff;
        private bool _sawReady;
        private int _tapScan;
        private int _lastDistance = -1;
        private int _stalls;
        private int _attempts;
        private double _startedAt;

        // settle/commit gate across goals (B102/B117: a double click must not confirm twice)
        private bool _sentAny;
        private uint _lastSentUpdate;
        private bool _lastWasCommit;
        private uint _commitCtrl;
        private int _commitCursor;
        private byte _commitChr;
        private double _commitAt;

        /// <summary>Lane menu-instant-select-lists: a click's way to its entry; the keys are what is left when it cannot be had.</summary>
        internal readonly ClickJump Jump = new ClickJump();

        public bool Busy => _goal != Goal.None;
        public int WrongWays { get; private set; }
        public int StallAborts { get; private set; }

        /// <summary>The tap that moves the target cursor one row toward <paramref name="to"/> over a wrapping list.</summary>
        public static int StepWrap(int from, int to, int count, int forward, int back)
        {
            if (count <= 1 || (uint)from >= (uint)count || (uint)to >= (uint)count || from == to) return 0;
            int fwd = (to - from + count) % count, bwd = (from - to + count) % count;
            return fwd <= bwd ? forward : back;
        }

        public static int DistanceWrap(int from, int to, int count)
        {
            if (count <= 1 || (uint)from >= (uint)count || (uint)to >= (uint)count) return 0;
            int fwd = (to - from + count) % count, bwd = (from - to + count) % count;
            return Math.Min(fwd, bwd);
        }

        public void Clear()
        {
            _goal = Goal.None; _target = -1; _confirm = false; _tapScan = 0;
            _originCtrl = 0; _originCommand = 0; _originSingle = false; _originAeons = false;
            _originTargetChr = 0xff; _sawReady = false;
            _lastDistance = -1; _stalls = 0; _attempts = 0;
        }

        public void Reset()
        {
            Clear();
            _sentAny = false;
            _lastWasCommit = false;
        }

        private bool InCommitHold(double now) => _lastWasCommit && now - _commitAt < CommitHoldSeconds;

        private static byte TargetChr(AbilitiesState s, int row) =>
            s.TargetAeons
                ? ((uint)row < AbilitiesState.MaxSummons ? s.Summons[row] : (byte)0xff)
                : ((uint)row < AbilitiesState.MaxPlayers ? s.Players[row] : (byte)0xff);

        /// <summary>
        /// A click on list entry <paramref name="index"/>: walk the cursor there, then Confirm only when the game marks
        /// the row usable (a field spell someone needs, with the MP for it); otherwise the click just shows its
        /// description, as hovering over a greyed row in the game's own list does.
        /// </summary>
        public bool ClickCell(int index, AbilitiesState s, double now)
        {
            Observe(s);
            if (s == null || !s.Open || s.TargetOpen || !s.ListReady || (uint)index >= (uint)s.RowCount) return false;
            if (InCommitHold(now)) return false;
            var r = s.Rows[index];
            Begin(Goal.Cell, index, r.Usable && r.FieldUse, s, now, r.Id);
            return true;
        }

        /// <summary>A click on a category tab: walk the cursor to the category's first row (no Confirm).</summary>
        public bool ClickTab(int tab, AbilitiesState s, double now)
        {
            Observe(s);
            if (s == null || !s.Open || s.TargetOpen || !s.ListReady) return false;
            if (InCommitHold(now)) return false;
            int first = AbilitiesModel.FirstOfTab(s, tab);
            if (first < 0) return false;
            Begin(Goal.Cell, first, false, s, now, s.Rows[first].Id);
            return true;
        }

        /// <summary>
        /// A click on target row <paramref name="row"/>: one-target spells walk there and Confirm only on a row the game's
        /// mask allows (a full-HP member is never confirmed); all-target spells Confirm when anyone can take it.
        /// </summary>
        public bool ClickTarget(int row, AbilitiesState s, double now)
        {
            Observe(s);
            if (s == null || !s.Open || !s.TargetOpen || !s.TargetReady || (uint)row >= (uint)s.TargetCount) return false;
            if (InCommitHold(now)) return false;
            bool confirm = s.TargetSingle ? s.IsTargetValid(row) : s.TargetMask != 0;
            Begin(Goal.Target, row, confirm, s, now, s.Command);
            return true;
        }

        /// <summary>A click on member <paramref name="pos"/> (index in the game's player list): L1/R1 taps to it.</summary>
        public bool ClickMember(int pos, AbilitiesState s, double now)
        {
            Observe(s);
            if (s == null || !s.Open || s.TargetOpen || !s.ListReady || s.Members <= 1 || (uint)pos >= s.Members || pos == s.PlayerPos)
                return false;
            if (InCommitHold(now)) return false;
            Begin(Goal.Member, pos, false, s, now, 0);
            return true;
        }

        /// <summary>Back: one Cancel tap (closes the target window, or leaves the page), as X / Esc / mouse back do.</summary>
        public bool RequestCancel(AbilitiesState s, double now)
        {
            Observe(s);
            if (s == null || !s.Open) return false;
            if (InCommitHold(now)) return false;
            Begin(Goal.Cancel, -1, false, s, now, 0);
            return true;
        }

        /// <summary>One tap for the wheel (Up/Down in the list or the target window).</summary>
        public bool Tap(int scan, AbilitiesState s, double now)
        {
            Observe(s);
            if (s == null || !s.Open || scan == 0 || !s.InputReady) return false;
            if (InCommitHold(now)) return false;
            Begin(Goal.Tap, -1, false, s, now, 0);
            _tapScan = scan;
            return true;
        }

        private void Begin(Goal goal, int target, bool confirm, AbilitiesState s, double now, ushort command)
        {
            _goal = goal; _target = target; _confirm = confirm; _tapScan = 0;
            _walk.Begin(); // lane B476: a new walk, for one move of the player's
            Jump.Begin(goal == Goal.Cell);
            _originTarget = s.TargetOpen; _originChr = s.Chr;
            _originCtrl = s.CtrlState; _originCommand = command;
            _originSingle = s.TargetSingle; _originAeons = s.TargetAeons;
            _originTargetChr = goal == Goal.Target && target >= 0 ? TargetChr(s, target) : (byte)0xff;
            _sawReady = false;
            _lastDistance = -1; _stalls = 0; _attempts = 0; _startedAt = now;
        }

        private static int ActiveCursor(AbilitiesState s) => s.TargetOpen ? s.TargetCursor : s.Cursor;

        public void Observe(AbilitiesState? s)
        {
            if (!_lastWasCommit || s == null || !s.Open) return;
            if (s.CtrlState != _commitCtrl || ActiveCursor(s) != _commitCursor || s.Chr != _commitChr)
                _lastWasCommit = false;
        }

        private CursorWalk _walk; // lane B476: this goal's walk of the game's cursor, for one move of the player's

        /// <summary>
        /// The next tap to send this frame (0 none). <paramref name="playerActed"/> hands control back at once. The overload
        /// below without its quiet flag (lane B476).
        /// </summary>
        public int NextScan(AbilitiesState s, bool menuOpen, bool blocked, bool playerActed, double now) =>
            NextScan(s, menuOpen, blocked, playerActed, now, out _);

        /// <summary>
        /// Lane B476 (menu-cursor-sound): <paramref name="quiet"/> is true when this tap is an extra one of the walk
        /// FFXU makes of the game's cursor for the player, to be fed quiet so the game's cursor sound is not started
        /// for it: the first direction tap the game answers keeps the sound, every later one of the walk is quiet.
        /// </summary>
        public int NextScan(AbilitiesState s, bool menuOpen, bool blocked, bool playerActed, double now, out bool quiet)
        {
            quiet = false;
            Observe(s);
            if (_goal == Goal.None) return 0;
            if (blocked || playerActed || !menuOpen || s == null || !s.Open || now - _startedAt > 5.0 || _attempts > 64)
            {
                Clear();
                return 0;
            }
            _walk.Observe(ActiveCursor(s), s.PlayerPos, s.Chr); // lane B476
            // the window must be the one the goal was planned in (a cast or a cancel moved on: stop)
            if (s.TargetOpen != _originTarget) { Clear(); return 0; }
            if (_goal == Goal.Cell && (s.CtrlState != AbilitiesState.CtrlList || s.Chr != _originChr))
            { Clear(); return 0; }
            if (_goal == Goal.Target && (s.CtrlState != _originCtrl || s.Command != _originCommand
                || s.TargetSingle != _originSingle || s.TargetAeons != _originAeons))
            { Clear(); return 0; }
            if (!s.InputReady)
            {
                if (_goal == Goal.Target && _sawReady) Clear();
                return 0;
            }
            _sawReady = true;
            if (Jump.Answering(s.Update)) return 0;
            if (_sentAny)
            {
                if (unchecked(s.Update - _lastSentUpdate) < SettleUpdates) return 0;
                if (_lastWasCommit)
                {
                    bool same = s.CtrlState == _commitCtrl && ActiveCursor(s) == _commitCursor && s.Chr == _commitChr;
                    if (same && now - _commitAt < CommitHoldSeconds) return 0;
                    if (!same) _lastWasCommit = false;
                }
            }

            int scan = Plan(s);
            if (scan == 0) return 0;
            _attempts++;
            _sentAny = true;
            _lastSentUpdate = s.Update;
            _lastWasCommit = scan == ScanConfirm || scan == ScanCancel;
            _commitCtrl = s.CtrlState;
            _commitCursor = ActiveCursor(s);
            _commitChr = s.Chr;
            _commitAt = now;
            quiet = _walk.Quiet(CursorWalk.MovesCursor(scan));
            return scan;
        }

        private int Plan(AbilitiesState s)
        {
            switch (_goal)
            {
                case Goal.Cancel:
                    Clear();
                    return ScanCancel;

                case Goal.Tap:
                {
                    int tap = _tapScan;
                    Clear();
                    return tap;
                }

                case Goal.Cell:
                {
                    if (!s.ListReady || s.Chr != _originChr || (uint)_target >= (uint)s.RowCount
                        || s.Rows[_target].Id != _originCommand) { Clear(); return 0; }
                    int from = s.Cursor;
                    if (from < 0) { Clear(); return 0; }
                    if (Jump.Carries(GameMenuKind.Abilities, _target, from)) return 0;
                    int dist = CommandList.Distance(from, _target, AbilitiesModel.Columns);
                    if (!Progress(dist)) return 0;
                    if (dist == 0)
                    {
                        var r = s.Rows[_target];
                        bool confirm = _confirm && r.Usable && r.FieldUse;
                        Clear();
                        return confirm ? ScanConfirm : 0;
                    }
                    return CommandList.Step(from, _target, AbilitiesModel.Columns, s.RowCount);
                }

                case Goal.Target:
                {
                    if (!s.TargetReady) return 0;
                    if (!s.TargetSingle)
                    {
                        bool any = _confirm && s.TargetMask != 0;
                        Clear();
                        return any ? ScanConfirm : 0;
                    }
                    int n = s.TargetCount;
                    if ((uint)_target >= (uint)n || (uint)s.TargetCursor >= (uint)n
                        || TargetChr(s, _target) != _originTargetChr) { Clear(); return 0; }
                    int dist = DistanceWrap(s.TargetCursor, _target, n);
                    if (!Progress(dist)) return 0;
                    if (dist == 0)
                    {
                        bool confirm = _confirm && s.IsTargetValid(_target);
                        Clear();
                        return confirm ? ScanConfirm : 0;
                    }
                    return StepWrap(s.TargetCursor, _target, n, ScanDown, ScanUp);
                }

                case Goal.Member:
                {
                    if (!s.ListReady || (uint)_target >= s.Members) { Clear(); return 0; }
                    int dist = DistanceWrap(s.PlayerPos, _target, s.Members);
                    if (!Progress(dist)) return 0;
                    if (dist == 0) { Clear(); return 0; }
                    return StepWrap(s.PlayerPos, _target, s.Members, ScanR1, ScanL1);
                }

                default:
                    Clear();
                    return 0;
            }
        }

        private bool Progress(int dist)
        {
            if (_lastDistance >= 0)
            {
                if (dist > _lastDistance) { WrongWays++; Clear(); return false; }
                if (dist == _lastDistance && dist > 0)
                {
                    if (++_stalls > MaxStalls) { StallAborts++; Clear(); return false; }
                }
                else if (dist < _lastDistance) _stalls = 0;
            }
            _lastDistance = dist;
            return true;
        }
    }
}
