#nullable enable
using System;
using FFXU.Interop;

namespace FFXU.Runtime.UI.FieldMenu
{
    /// <summary>
    /// Plans and paces DirectInput scan codes to drive FFX's Triangle › Overdrive page (<c>TkMenuCtrlLimit</c>,
    /// lane B162) from mouse clicks without ever writing party or save memory (lane B29).
    /// </summary>
    public sealed class OverdriveDriver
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
            PickTab = 1,
            SelectMode = 2,
            FocusTech = 3,
            Cancel = 4,
            FocusMode = 5,
        }

        private GoalKind _goal;
        private int _target = -1;
        private byte _targetModeId;
        private bool _enterTab;
        private OverdriveFocus _originFocus;
        private byte _originChr;
        private int _lastDistance = -1;
        private int _stalls;
        private int _attempts;
        private uint _sentAt;
        private bool _waiting;
        private bool _sentAny;
        private uint _lastSentUpdate;
        private bool _lastWasCommit;
        private double _commitAt;
        private double _cancelAt = double.NegativeInfinity;
        private byte _commitMode;
        private OverdriveFocus _commitFocus;

        /// <summary>Lane menu-instant-select-lists: a click's way to its entry; the keys are what is left when it cannot be had.</summary>
        internal readonly ClickJump Jump = new ClickJump();

        public bool Busy => _goal != GoalKind.None;
        public int FocusedModeTarget => _goal == GoalKind.FocusMode ? _target : -1;
        public int StallAborts { get; private set; }

        /// <summary>
        /// Two-column grid step matching <c>TkMn2CtrlSelItemsWindow</c> (<c>sel_items_input</c> in <c>tk.rs</c>):
        /// walks rows first (<c>Up</c>/<c>Down</c>), then column (<c>Left</c>/<c>Right</c>).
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

        /// <summary>Horizontal wrap step over the 2-entry sub-command bar (0 = Overdrives, 1 = Overdrive Modes).</summary>
        public static int StepBar(int current, int target)
        {
            if (current == target || (uint)target > 1u) return 0;
            return target > current ? ScanRight : ScanLeft;
        }

        public void Clear()
        {
            _goal = GoalKind.None;
            _target = -1;
            _targetModeId = 0;
            _enterTab = false;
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
            _cancelAt = double.NegativeInfinity;
        }

        /// <summary>Clicks tab 0 (Overdrives) or 1 (Overdrive Modes).</summary>
        public bool ClickTab(int tab, OverdriveMenuState state, double now)
        {
            if (state == null || !state.Open || state.IsFallback || (uint)tab > 1u) return false;
            // If already in the bar on this tab, confirm to enter its list; otherwise switch to the tab.
            bool enter = state.Focus == OverdriveFocus.Bar && state.BarCursor == tab;
            BeginGoal(GoalKind.PickTab, tab, 0, enter, state, now);
            return true;
        }

        /// <summary>
        /// Clicks a learned Overdrive mode (at <paramref name="gameListIndex"/> in <c>LIMIT_WINDOW2</c>, id
        /// <paramref name="modeId"/>) to equip it through the game's own inputs. <paramref name="jump"/> false: a Confirm on
        /// the player's keys, during a walk of theirs.
        /// </summary>
        public bool ClickMode(int gameListIndex, byte modeId, OverdriveMenuState state, double now, bool jump = true)
        {
            if (state == null || !state.Open || state.IsFallback || state.IsAeon) return false;
            if (gameListIndex < 0 || gameListIndex >= state.LearnedModeCount) return false;
            BeginGoal(GoalKind.SelectMode, gameListIndex, modeId, false, state, now);
            if (!jump) Jump.Begin(false);
            return true;
        }

        /// <summary>
        /// Walks the game's <c>LIMIT_WINDOW2</c> cursor to <paramref name="gameListIndex"/> without confirming, used
        /// by layout-driven arrow navigation (lane B293) so pressing Up/Down/Left/Right follows FFXU's 17-mode grid.
        /// </summary>
        public bool FocusMode(int gameListIndex, OverdriveMenuState state, double now)
        {
            if (state == null || !state.Open || state.IsFallback || state.IsAeon) return false;
            if (state.Focus != OverdriveFocus.ModesList) return false;
            int total = Math.Max((int)state.ListTotal, (int)state.LearnedModeCount);
            if (gameListIndex < 0 || gameListIndex >= total) return false;
            if (_goal == GoalKind.FocusMode && _target == gameListIndex) return true;
            if (state.ListCursor == gameListIndex) { Clear(); return true; }
            BeginGoal(GoalKind.FocusMode, gameListIndex, 0, false, state, now);
            return true;
        }

        /// <summary>Clicks an Overdrive technique row in Tab 0 to focus it (does not confirm, as confirm exits Tab 0).</summary>
        public bool ClickTech(int flatIndex, OverdriveMenuState state, double now)
        {
            if (state == null || !state.Open || state.IsFallback) return false;
            if (flatIndex < 0 || flatIndex >= state.TechCount) return false;
            BeginGoal(GoalKind.FocusTech, flatIndex, 0, false, state, now);
            return true;
        }

        /// <summary>
        /// Sends a single Back/Cancel press (from list -> bar, from bar -> closes Overdrive page). Refused while a
        /// Cancel is pending or within <see cref="CommitHoldSeconds"/> of the last one sent, so a double click on Back
        /// is one step back, never a second press that closes the page.
        /// </summary>
        public bool RequestCancel(OverdriveMenuState state, double now)
        {
            if (state == null || !state.Open || state.IsFallback) return false;
            if (_goal == GoalKind.Cancel || now - _cancelAt < CommitHoldSeconds) return false;
            BeginGoal(GoalKind.Cancel, -1, 0, false, state, now);
            return true;
        }

        private void BeginGoal(GoalKind kind, int target, byte modeId, bool enterTab, OverdriveMenuState state, double now)
        {
            _goal = kind;
            _walk.Begin(); // lane B476: a new walk, for one move of the player's
            Jump.Begin(kind is GoalKind.PickTab or GoalKind.SelectMode or GoalKind.FocusTech);
            _target = target;
            _targetModeId = modeId;
            _enterTab = enterTab;
            _originFocus = state.Focus;
            _originChr = state.ChrId;
            _lastDistance = -1;
            _stalls = 0;
            _attempts = 0;
            _waiting = false;
            _ = now;
        }

        /// <summary>
        /// Returns the next DirectInput scan code to send on this frame, or 0 to wait.
        /// Never fires when closed, fallback, blocked, scrolling, or after player manual input.
        /// </summary>
        private CursorWalk _walk; // lane B476: this goal's walk of the game's cursor, for one move of the player's

        /// <summary>The same walk without its quiet flag (lane B476).</summary>
        public int NextScan(OverdriveMenuState state, bool pageOpen, bool blocked, bool playerActed, double now) =>
            NextScan(state, pageOpen, blocked, playerActed, now, out _);

        /// <summary>
        /// Lane B476 (menu-cursor-sound): <paramref name="quiet"/> is true when this tap is an extra one of the walk
        /// FFXU makes of the game's cursor for the player, to be fed quiet so the game's cursor sound is not started
        /// for it: the first direction tap the game answers keeps the sound, every later one of the walk is quiet.
        /// </summary>
        public int NextScan(OverdriveMenuState state, bool pageOpen, bool blocked, bool playerActed, double now, out bool quiet)
        {
            quiet = false;
            if (!pageOpen || state == null || !state.Open || state.IsFallback || blocked)
            {
                if (_goal != GoalKind.None) Clear();
                return 0;
            }
            if (playerActed)
            {
                if (_goal != GoalKind.None) Clear();
                return 0;
            }
            if (_goal == GoalKind.None) return 0;

            _walk.Observe((int)state.Focus, state.BarCursor, state.ListCursor, state.SelectedMode); // lane B476
            // Member changed underneath us (e.g. L1/R1 pressed): cancel stale goal.
            if (state.ChrId != _originChr)
            {
                Clear();
                return 0;
            }

            // Cross-goal commit settle check.
            if (_lastWasCommit)
            {
                bool settled = state.SelectedMode != _commitMode
                    || state.Focus != _commitFocus
                    || (now - _commitAt) >= CommitHoldSeconds;
                if (!settled) return 0;
                _lastWasCommit = false;
            }

            if (_waiting)
            {
                if (unchecked(state.Update - _sentAt) < SettleUpdates) return 0;
                _waiting = false;
            }

            if (Jump.Answering(state.Update)) return 0;
            // a key of the goal before may still be on its way: it would take the cursor on from where a click puts it
            if (Jump.Click && _sentAny && unchecked(state.Update - _lastSentUpdate) < SettleUpdates) return 0;
            if (!state.InputReady || state.ListScrolling) return 0;

            int scan = PlanStep(state, out bool isCommit, out int distance);
            if (scan == Carried) return 0;
            if (scan == 0)
            {
                Clear();
                return 0;
            }

            if (_lastDistance >= 0 && distance >= _lastDistance)
            {
                _stalls++;
                if (_stalls >= MaxStalls)
                {
                    StallAborts++;
                    Clear();
                    return 0;
                }
            }
            else
            {
                _stalls = 0;
            }
            _lastDistance = distance;
            _attempts++;
            if (_attempts > 48)
            {
                StallAborts++;
                Clear();
                return 0;
            }

            _sentAt = state.Update;
            _waiting = true;
            _sentAny = true;
            _lastSentUpdate = state.Update;
            if (_goal == GoalKind.Cancel) _cancelAt = now;
            if (isCommit)
            {
                _lastWasCommit = true;
                _commitAt = now;
                _commitMode = state.SelectedMode;
                _commitFocus = state.Focus;
                // Commit goals complete after sending confirm/cancel.
                if (_goal == GoalKind.Cancel
                    || (_goal == GoalKind.PickTab && state.Focus == OverdriveFocus.Bar && state.BarCursor == _target && _enterTab)
                    || (_goal == GoalKind.SelectMode && state.Focus == OverdriveFocus.ModesList && state.ListCursor == _target))
                {
                    Clear();
                }
            }
            quiet = _walk.Quiet(CursorWalk.MovesCursor(scan));
            return scan;
        }

        /// <summary>A step's answer: the game is putting the cursor there, and the goal goes on.</summary>
        private const int Carried = -1;

        /// <summary>The next step along the bar, and across a list, to the goal's entry: the game's own where a click asks for
        /// it (<see cref="ClickJump.Carries"/>), else a key.</summary>
        private int Bar(OverdriveMenuState s, int tab) =>
            Jump.Carries(GameMenuKind.MenuTabs, tab, s.BarCursor) ? Carried : StepBar(s.BarCursor, tab);

        private int Grid(GameMenuKind menu, OverdriveMenuState s, int total) =>
            Jump.Carries(menu, _target, s.ListCursor) ? Carried : StepTwoColGrid(s.ListCursor, _target, total);

        private int PlanStep(OverdriveMenuState s, out bool isCommit, out int distance)
        {
            isCommit = false;
            distance = 0;

            switch (_goal)
            {
                case GoalKind.Cancel:
                    if (s.Focus != _originFocus) return 0;
                    isCommit = true;
                    distance = 1;
                    return ScanCancel;

                case GoalKind.PickTab:
                    if (s.Focus is OverdriveFocus.OverdrivesList or OverdriveFocus.ModesList)
                    {
                        // If we're already inside the requested tab's list, done!
                        if ((_target == 0 && s.Focus == OverdriveFocus.OverdrivesList)
                            || (_target == 1 && s.Focus == OverdriveFocus.ModesList))
                            return 0;
                        distance = 3;
                        return ScanCancel;
                    }
                    if (s.Focus == OverdriveFocus.Bar)
                    {
                        if (s.BarCursor != _target)
                        {
                            distance = 2;
                            return Bar(s, _target);
                        }
                        if (_enterTab)
                        {
                            isCommit = true;
                            distance = 1;
                            return ScanConfirm;
                        }
                        return 0;
                    }
                    return 0;

                case GoalKind.SelectMode:
                    // Already equipped and we aren't just re-confirming? Still allow moving cursor & confirming,
                    // or finish immediately if already on the exact mode while in ModesList and mode matches.
                    if (s.Focus == OverdriveFocus.OverdrivesList)
                    {
                        distance = 100;
                        return ScanCancel;
                    }
                    if (s.Focus == OverdriveFocus.Bar)
                    {
                        if (s.BarCursor != 1)
                        {
                            distance = 90;
                            return Bar(s, 1);
                        }
                        distance = 80;
                        return ScanConfirm;
                    }
                    if (s.Focus == OverdriveFocus.ModesList)
                    {
                        int total = Math.Max((int)s.ListTotal, (int)s.LearnedModeCount);
                        if (_target < 0 || _target >= total) return 0;
                        int step = Grid(GameMenuKind.OverdriveModes, s, total);
                        if (step != 0)
                        {
                            distance = DistanceTwoColGrid(s.ListCursor, _target, total) + 1;
                            return step;
                        }
                        // Cursor is on target mode: if already equipped, stop cleanly without triggering FFX's buzzer.
                        if (s.SelectedMode == _targetModeId)
                            return 0;
                        isCommit = true;
                        distance = 1;
                        return ScanConfirm;
                    }
                    return 0;

                case GoalKind.FocusMode:
                    if (s.Focus != OverdriveFocus.ModesList) return 0;
                    {
                        int total = Math.Max((int)s.ListTotal, (int)s.LearnedModeCount);
                        if (_target < 0 || _target >= total) return 0;
                        int step = StepTwoColGrid(s.ListCursor, _target, total);
                        distance = DistanceTwoColGrid(s.ListCursor, _target, total);
                        return step;
                    }

                case GoalKind.FocusTech:
                    if (s.Focus == OverdriveFocus.ModesList)
                    {
                        distance = 100;
                        return ScanCancel;
                    }
                    if (s.Focus == OverdriveFocus.Bar)
                    {
                        if (s.BarCursor != 0)
                        {
                            distance = 90;
                            return Bar(s, 0);
                        }
                        distance = 80;
                        return ScanConfirm;
                    }
                    if (s.Focus == OverdriveFocus.OverdrivesList)
                    {
                        int total = Math.Max((int)s.ListTotal, s.TechCount);
                        if (_target < 0 || _target >= total) return 0;
                        int step = Grid(GameMenuKind.Overdrives, s, total);
                        distance = DistanceTwoColGrid(s.ListCursor, _target, total);
                        return step;
                    }
                    return 0;

                default:
                    return 0;
            }
        }
    }

    /// <summary>
    /// Minimal single-tap driver for Triangle › Status page buttons ("Abilities ›" / "Next Page ›" = Confirm,
    /// "Back" = Cancel; lane B29). One request at a time: a click while a tap is pending or settling, or within
    /// <see cref="CommitHoldSeconds"/> of the last accepted one, is refused, so a double click is one tap (a second
    /// Cancel in a sub-page would close Status; a second Confirm would skip a page).
    /// </summary>
    public sealed class StatusDriver
    {
        public const int ScanConfirm = 0x1c;
        public const int ScanCancel = 0x2d;
        public const int SettleUpdates = 5;
        public const double CommitHoldSeconds = 1.0;

        private int _pendingScan;
        private uint _sentAt;
        private bool _waiting;
        private bool _accepted;
        private double _acceptedAt;

        public bool Busy => _pendingScan != 0;

        public void Clear() { _pendingScan = 0; _waiting = false; }

        public bool RequestConfirm(StatusPageState state, double now) => Request(state, ScanConfirm, now);

        public bool RequestCancel(StatusPageState state, double now) => Request(state, ScanCancel, now);

        private bool Request(StatusPageState state, int scan, double now)
        {
            if (state == null || !state.Open || state.IsFallback) return false;
            if (_pendingScan != 0 || _waiting) return false;
            if (_accepted && now - _acceptedAt < CommitHoldSeconds) return false;
            _pendingScan = scan;
            _accepted = true;
            _acceptedAt = now;
            return true;
        }

        public int NextScan(StatusPageState state, bool pageOpen, bool blocked, bool playerActed)
        {
            if (!pageOpen || state == null || !state.Open || state.IsFallback || blocked || playerActed)
            {
                Clear();
                return 0;
            }
            if (_pendingScan == 0)
            {
                if (_waiting && unchecked(state.Update - _sentAt) >= SettleUpdates) _waiting = false;
                return 0;
            }
            if (!state.InputReady) return 0;
            int scan = _pendingScan;
            _pendingScan = 0;
            _sentAt = state.Update;
            _waiting = true;
            return scan;
        }
    }
}
