#nullable enable
using System;
using FFXU.Runtime.UI.Formation;

namespace FFXU.Runtime.UI.PartyPicker
{
    /// <summary>
    /// Drives the game's character selects with its own inputs (lane B150; B29's rule: never write game state). A click
    /// on a member walks the game's cursor there with up/down taps (wrap-aware, re-planned from the game's cursor on
    /// every settled update) and then confirms; a click on the strip in a member page taps L1/R1 until the game shows
    /// that member. Hover never sends anything. Aborts when the player acts, the state moves on, a tap goes the wrong
    /// way, or the cursor stalls.
    /// </summary>
    public sealed class PartyPickerDriver
    {
        public const int ScanConfirm = FormationDriver.ScanConfirm;
        public const int ScanCancel = FormationDriver.ScanCancel;
        public const int ScanUp = FormationDriver.ScanUp;
        public const int ScanDown = FormationDriver.ScanDown;
        /// <summary>The PC keys the game reads as L1 and R1 (S and D; <c>ButtonGlyphs</c>).</summary>
        public const int ScanL1 = 0x1f;
        public const int ScanR1 = 0x20;
        public const int SettleUpdates = FormationDriver.SettleUpdates;
        public const double CommitHoldSeconds = FormationDriver.CommitHoldSeconds;
        public const int MaxStalls = FormationDriver.MaxStalls;

        private enum Goal : byte { None, Pick, Switch, Cancel, Focus }

        private Goal _goal;
        private int _target = -1;
        private PickerMode _mode;
        private ushort _originOption;
        private bool _originSingle, _sawReady;
        private byte _originCharacter = 0xff;
        private int _lastDistance = -1, _stalls, _attempts;
        private double _startedAt;
        private bool _waiting;
        private uint _sentAt;
        // the settle/commit gate outlives a goal, so a second click waits for the last tap to land
        private bool _sentAny, _lastWasCommit;
        private uint _lastSentUpdate, _commitCtrl;
        private PickerMode _commitMode;
        private int _commitCursor;
        private double _commitAt;

        public bool Busy => _goal != Goal.None;
        public int TargetRow => _goal is Goal.Pick or Goal.Switch or Goal.Focus ? _target : -1;
        public int FocusedTargetRow => _goal == Goal.Focus ? _target : -1;
        public int WrongWays { get; private set; }
        public int StallAborts { get; private set; }

        /// <summary>
        /// The tap from <paramref name="current"/> toward <paramref name="target"/> over <paramref name="count"/> rows
        /// that wrap (the member select and the target window both wrap): the shorter way, down on a tie.
        /// </summary>
        public static int Step(int current, int target, int count) => FormationDriver.Step(current, target, count);

        public static int Distance(int current, int target, int count) => FormationDriver.Distance(current, target, count);

        /// <summary>The L1/R1 tap from the shown member toward <paramref name="target"/> (pages wrap over the selectable rows).</summary>
        public static int SwitchStep(int current, int target, int count)
        {
            int s = Step(current, target, count);
            return s == ScanDown ? ScanR1 : s == ScanUp ? ScanL1 : 0;
        }

        public void Clear()
        {
            _goal = Goal.None; _target = -1; _originOption = 0; _originSingle = false; _originCharacter = 0xff;
            _sawReady = false; _lastDistance = -1; _stalls = 0; _attempts = 0; _waiting = false;
        }

        public void Reset()
        {
            Clear();
            _sentAny = false; _lastWasCommit = false;
        }

        /// <summary>A click on the member in the game's row <paramref name="row"/>: refused when the game would refuse it.</summary>
        public bool Click(int row, PartyPickerState s, double now)
        {
            Observe(s);
            if (s == null || !s.Open || !s.CanChoose(row)) return false;
            if (s.Mode == PickerMode.Target && (!s.Single || !s.InputReady)) return false;
            if (_lastWasCommit && now - _commitAt < CommitHoldSeconds) return false;
            var goal = s.Mode == PickerMode.Page ? Goal.Switch : Goal.Pick;
            // A click on the card the cursor is already on confirms (the shop's rule). A repeat click while the
            // walk to that card is still going keeps the walk, so it is not reset.
            if (s.Cursor == row && goal == Goal.Pick)
            {
                Start(Goal.Pick, row, s, now);
                return true;
            }
            if (_goal == goal && _target == row && _mode == s.Mode) return true;
            Start(goal, row, s, now);
            return true;
        }

        /// <summary>
        /// The "use on all" confirm of an all-target command (it has no cursor): one confirm, when the game would take
        /// it (a coloured row).
        /// </summary>
        public bool ConfirmAll(PartyPickerState s, double now)
        {
            Observe(s);
            if (s == null || s.Mode != PickerMode.Target || s.Single || s.TargetMask == 0 || !s.InputReady) return false;
            if (_lastWasCommit && now - _commitAt < CommitHoldSeconds) return false;
            if (_goal == Goal.Pick && _target < 0 && _mode == s.Mode) return true;
            Start(Goal.Pick, -1, s, now);
            return true;
        }

        /// <summary>
        /// Walks the picker's cursor to <paramref name="row"/> without confirming, used by multi-row layout-driven
        /// directional navigation (lane B293) when the picker wraps onto two rows.
        /// </summary>
        public bool Focus(int row, PartyPickerState s, double now)
        {
            Observe(s);
            if (s == null || !s.Open || s.Mode == PickerMode.Page || !s.CanChoose(row)) return false;
            if (s.Mode == PickerMode.Target && (!s.Single || !s.InputReady)) return false;
            if (_goal == Goal.Focus && _target == row && _mode == s.Mode) return true;
            if (s.Cursor == row) { Clear(); return true; }
            Start(Goal.Focus, row, s, now);
            return true;
        }

        /// <summary>Back: the game's own cancel, once.</summary>
        public bool Cancel(PartyPickerState s, double now)
        {
            Observe(s);
            if (s == null || !s.Open || s.Mode == PickerMode.Page) return false;
            if (_lastWasCommit && now - _commitAt < CommitHoldSeconds) return false;
            if (_goal == Goal.Cancel && _mode == s.Mode) return true;
            Start(Goal.Cancel, -1, s, now);
            return true;
        }

        private void Start(Goal goal, int target, PartyPickerState s, double now)
        {
            _goal = goal; _target = target; _mode = s.Mode;
            _walk.Begin(); // lane B476: a new walk, for one move of the player's
            _originOption = s.Option; _originSingle = s.Single;
            _originCharacter = target >= 0 && (uint)target < s.Rows ? s.Players[target] : (byte)0xff;
            _sawReady = false;
            _lastDistance = -1; _stalls = 0; _attempts = 0; _startedAt = now; _waiting = false;
        }

        /// <summary>Drops the post-commit hold once the game's state moved on (also while idle).</summary>
        public void Observe(PartyPickerState? s)
        {
            if (!_lastWasCommit || s == null) return;
            if (s.Mode != _commitMode || s.CtrlState != _commitCtrl || s.Cursor != _commitCursor) _lastWasCommit = false;
        }

        /// <summary>
        /// The next scan code to tap (0: wait or done). Sends nothing and clears while the game's select is not open,
        /// input is blocked, or the player pressed a key or button this frame.
        /// </summary>
        private CursorWalk _walk; // lane B476: this goal's walk of the game's cursor, for one move of the player's

        /// <summary>The same walk without its quiet flag (lane B476).</summary>
        public int NextScan(PartyPickerState s, bool menuOpen, bool blocked, bool playerActed, double now) =>
            NextScan(s, menuOpen, blocked, playerActed, now, out _);

        /// <summary>
        /// Lane B476 (menu-cursor-sound): <paramref name="quiet"/> is true when this tap is an extra one of the walk
        /// FFXU makes of the game's cursor for the player, to be fed quiet so the game's cursor sound is not started
        /// for it: the first direction tap the game answers keeps the sound, every later one of the walk is quiet.
        /// </summary>
        public int NextScan(PartyPickerState s, bool menuOpen, bool blocked, bool playerActed, double now, out bool quiet)
        {
            quiet = false;
            Observe(s);
            if (_goal == Goal.None) return 0;
            if (blocked || playerActed || !menuOpen || s == null || !s.Open || s.Mode != _mode
                || (s.Mode == PickerMode.Select && s.Option != _originOption)
                || (s.Mode == PickerMode.Target && s.Single != _originSingle)
                || (_target >= 0 && ((uint)_target >= s.Rows || s.Players[_target] != _originCharacter))
                || now - _startedAt > 4.0 || _attempts > 24)
            {
                Clear();
                return 0;
            }
            _walk.Observe(s.Cursor, (int)s.CtrlState); // lane B476
            if (!s.InputReady)
            {
                if (_sawReady) Clear();
                return 0;
            }
            _sawReady = true;
            if (_waiting && unchecked(s.Update - _sentAt) < SettleUpdates) return 0;
            _waiting = false;
            if (_sentAny)
            {
                if (unchecked(s.Update - _lastSentUpdate) < SettleUpdates) return 0;
                if (_lastWasCommit)
                {
                    bool same = s.Mode == _commitMode && s.CtrlState == _commitCtrl && s.Cursor == _commitCursor;
                    if (same && now - _commitAt < CommitHoldSeconds) return 0;
                    if (!same) _lastWasCommit = false;
                }
            }
            int scan = Plan(s);
            if (scan == 0) return 0;
            _attempts++;
            _sentAt = s.Update; _waiting = true;
            _sentAny = true; _lastSentUpdate = s.Update;
            _lastWasCommit = scan == ScanConfirm || scan == ScanCancel;
            _commitMode = s.Mode; _commitCtrl = s.CtrlState; _commitCursor = s.Cursor; _commitAt = now;
            quiet = _walk.Quiet(CursorWalk.MovesCursor(scan));
            return scan;
        }

        private int Plan(PartyPickerState s)
        {
            if (_goal == Goal.Cancel) { Clear(); return ScanCancel; }
            if (_goal == Goal.Pick && _target < 0) { Clear(); return ScanConfirm; }
            if (!s.CanChoose(_target)) { Clear(); return 0; }
            // the member select walks over every drawn row; the window and the pages over the selectable ones
            int count = s.Mode == PickerMode.Select ? s.Rows : s.Selectable;
            int current = s.Cursor;
            if ((uint)current >= (uint)count) { Clear(); return 0; }
            int dist = Distance(current, _target, count);
            if (_lastDistance >= 0)
            {
                if (dist > _lastDistance) { WrongWays++; Clear(); return 0; }
                if (dist == _lastDistance && dist > 0)
                {
                    if (++_stalls > MaxStalls) { StallAborts++; Clear(); return 0; }
                }
                else if (dist < _lastDistance) _stalls = 0;
            }
            _lastDistance = dist;
            if (dist == 0)
            {
                bool pick = _goal == Goal.Pick;
                Clear();
                return pick ? ScanConfirm : 0;
            }
            return _goal == Goal.Switch ? SwitchStep(current, _target, count) : Step(current, _target, count);
        }
    }
}
