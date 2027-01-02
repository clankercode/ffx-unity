#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;

namespace FFXU.Runtime.UI.SphereGrid
{
    /// <summary>
    /// Pure B29 input-tapping state machine for the Sphere Grid: translates high-level user actions (switch character,
    /// move to node, activate with sphere, sweep route, click panel row) into paced DirectInput scan taps without ever
    /// writing game memory. 100% EditMode-testable via the <see cref="Tick"/> callback.
    /// </summary>
    internal sealed class SphereGridDriver
    {
        // DirectInput scan codes (matching FFX PC / ScanCode.cs / PartyPickerDriver.cs).
        internal const int ScanConfirm = 0x1c;
        internal const int ScanCancel = 0x2d;
        internal const int ScanUp = 0xc8;
        internal const int ScanDown = 0xd0;
        internal const int ScanLeft = 0xcb;
        internal const int ScanRight = 0xcd;
        internal const int ScanL1 = 0x1f;
        internal const int ScanR1 = 0x20;
        internal const int ScanSelect = 0x31;

        // Pacing and safety limits (combining ff33 GridPacing.Fast + FFXU B29 driver rules).
        internal const int HoldUpdates = 2;
        internal const int SettleUpdates = 6;
        /// <summary>
        /// Lane B417: game updates a cursor step is given to move the cursor before the step is tried again, at least.
        /// The wait grows with the reaction time the game has shown (that time plus
        /// <see cref="CursorSettleSlackUpdates"/>), so a slow game is waited for and a dropped tap is still retried.
        /// </summary>
        internal const int MinCursorSettleUpdates = HoldUpdates + SettleUpdates;
        internal const int CursorSettleSlackUpdates = 3;
        internal const int MaxCursorSettleUpdates = 60;
        /// <summary>
        /// Cursor taps a walk may spend beyond its first route's length: steps the game answered otherwise (a key held
        /// through a long frame moves the cursor twice) are re-planned from the node the cursor is really on, and a
        /// step that was not answered is tried again, until this runs out.
        /// </summary>
        internal const int CursorSlackSteps = 12;
        internal const int SameButtonGapUpdates = 3;
        internal const double ItemTweenCapSeconds = 0.5;
        internal const double CameraStuckSeconds = 2.0;
        internal const double StepStallSeconds = 10.0;
        /// <summary>
        /// Lane B417: longest time a single goal (a move, an activation) goes on without the game's state changing or
        /// a cursor step landing. Counted from the last change, never from the start of the goal.
        /// </summary>
        internal const double SingleGoalTimeoutSeconds = 20.0;
        /// <summary>
        /// Lane B417: the same for a sweep. A long sweep on a slow or loaded machine takes as long as the game keeps
        /// answering; a walk whose steps stop landing gives up this long after the last one did.
        /// </summary>
        internal const double SweepTimeoutSeconds = 120.0;
        internal const int MaxNoChangeTaps = 4;
        /// <summary>Lane B417: cursor taps in a row that each put the cursor back on the node the last one left.</summary>
        internal const int MaxCursorBounces = 4;
        /// <summary>
        /// Lane B417 (review): taps a goal that gives up may spend backing the grid out of the pick it holds (Cancel
        /// per screen, No on the game's own yes/no card) before it ends where it is. Leaving a pick takes three or
        /// four; when the game takes no notice of them either, the goal still ends, with its one notice.
        /// </summary>
        internal const int MaxBackOutTaps = 12;
        internal const int MaxR1Switches = 10;
        internal const int PreviewWaitUpdates = 30;
        internal const float CameraArriveEpsilon = 0.5f;

        private enum GoalKind : byte
        {
            None = 0,
            SwitchCharacter = 1,
            Move = 2,
            UseSphere = 3,
            Sweep = 4,
            PanelRow = 5,
            OpenCommandMenu = 6,
        }

        private enum StepKind : byte
        {
            Wait = 0,
            Tap = 1,
            Done = 2,
            Fail = 3,
        }

        private enum IssuedAction : byte
        {
            None = 0,
            MoveWalkConfirmed = 1,
            MoveAnswered = 2,
            MoveIncR1 = 3,
            UseConfirmed = 4,
            UseIncR1 = 5,
            SwitchIncR1 = 6,
            PanelConfirmed = 7,
        }

        private readonly struct StepDecision
        {
            internal readonly StepKind Kind;
            internal readonly int Scan1;
            internal readonly int Scan2;
            internal readonly int ExpectCursor;
            internal readonly IssuedAction OnIssued;
            internal readonly string Message;
            /// <summary>Lane B476: an extra tap of a cursor walk, fed quiet (the game's cursor sound is not started for it).</summary>
            internal readonly bool QuietTap;

            private StepDecision(StepKind kind, int scan1, int scan2, int expectCursor, IssuedAction onIssued, string message,
                bool quietTap = false)
            {
                Kind = kind;
                Scan1 = scan1;
                Scan2 = scan2;
                ExpectCursor = expectCursor;
                OnIssued = onIssued;
                Message = message;
                QuietTap = quietTap;
            }

            internal static StepDecision Wait() => new StepDecision(StepKind.Wait, 0, 0, -1, IssuedAction.None, "");
            internal static StepDecision Tap(int scan1, int scan2 = 0, int expectCursor = -1, IssuedAction onIssued = IssuedAction.None) =>
                new StepDecision(StepKind.Tap, scan1, scan2, expectCursor, onIssued, "");
            /// <summary>Lane B476: the same tap, fed quiet: an extra one of a cursor walk.</summary>
            internal static StepDecision Quiet(int scan1, int scan2, int expectCursor) =>
                new StepDecision(StepKind.Tap, scan1, scan2, expectCursor, IssuedAction.None, "", quietTap: true);

            internal static StepDecision Done(string notice = "") =>
                new StepDecision(StepKind.Done, 0, 0, -1, IssuedAction.None, notice);
            internal static StepDecision Fail(string reason) =>
                new StepDecision(StepKind.Fail, 0, 0, -1, IssuedAction.None, reason);
        }

        private struct SweepOp
        {
            internal bool IsMove;
            internal int Chr;
            internal int TargetNode;
            internal int ExpectedStandNode;
            internal int ExpectedSlv;
            internal int ItemId;
            internal string EffectLabel;
        }

        // Active goal state.
        private GoalKind _goal;
        private double _goalStartedAt = -1.0;
        private double _stepStartedAt = -1.0;
        private int _watchNode = -1;
        private int _watchItemId;

        // Cross-goal tap pacing (preserved across Cancel so consecutive actions still respect SameButtonGapUpdates).
        private readonly uint[] _scanCooldownUntil = new uint[256];
        private readonly bool[] _scanHasCooldown = new bool[256];
        private bool _tapPending;
        private bool _tapRetired;
        private uint _tapSentUpdate;
        private uint _tapRetiredUpdate;
        private int _activeScan1;
        private int _activeScan2;
        private ulong _preTapFingerprint;
        private int _preTapCursor = -1;
        private int _expectCursor = -1;

        private ulong _lastTickFingerprint;
        private bool _hasTickFingerprint;
        private int _noChangeCount;

        // Lane B417: a goal that gives up while a Move or Use op holds a pick (the game asking for a move target or a
        // node) first backs the grid out to Browse. The reason waits here until that is done; then it is the one toast.
        private string? _stopReason;
        // Lane B417: game updates a cursor step is given before it is tried again (see MinCursorSettleUpdates).
        private int _cursorSettleUpdates = MinCursorSettleUpdates;

        // SwitchCharacter state.
        private int _switchTargetChr = -1;
        private int _switchR1Count;

        // Move sub-goal state (shared by standalone Move and Sweep move ops).
        private int _moveChr = -1;
        private int _moveTarget = -1;
        private bool _moveConfirm = true;
        private bool _moveInitialized;
        private int _moveFromNode = -1;
        private int _moveExpectedSlv;
        private bool _moveHaveExpectedSlv;
        private bool _moveWalkConfirmed;
        private bool _moveAnswered;
        private bool _movePreviewWaitActive;
        private uint _movePreviewStartUpdate;
        private int _moveR1Count;
        private string? _moveAbortReason;

        // UseSphere sub-goal state (shared by standalone UseSphere and Sweep use ops).
        private int _useChr = -1;
        private int _useItemId;
        private int _useTarget = -1;
        private bool _useInitialized;
        private int _useHeldBefore;
        private byte _useActBefore;
        private ushort _useKindBefore;
        private ushort _useAtBefore;
        private bool _useConfirmed;
        private double _useTweenSince = -1.0;
        private int _useR1Count;
        private string? _useAbortReason;

        // Sweep state.
        private AutoFillPlan? _autoFill;
        internal bool IsAutoFill => _autoFill != null;
        internal bool Paused { get; private set; }
        internal void TogglePause()
        {
            if (_goal == GoalKind.Sweep && _stopReason == null) Paused = !Paused;
        }

        internal void StopAutoFill(double now)
        {
            Paused = false;
            if (_autoFill == null || !_sweepSubActive) Cancel();
            else if (_stopReason == null) StopGoal("Stopped by player", now);
        }

        private readonly List<SweepOp> _sweepOps = new List<SweepOp>(32);
        private int _sweepOpIndex = -1;
        private bool _sweepSubActive;
        private bool _sweepSubIsMove;
        private int _sweepMovesDone;
        private int _sweepLightsDone;
        private double _sweepStartedAt = -1.0;
        private int _sweepCursorTaps;
        private int _sweepReplans;
        private int _sweepRetries;
        private int _sweepSkips;

        // PanelRow state.
        private int _panelIndex = -1;
        private int _panelTargetRow = -1;
        private bool _panelConfirm;
        private bool _panelWheel; // lane B476: a wheel notch asked for this panel goal (one move of the player's each)
        private bool _panelConfirmed;

        // Cursor walk state (reused across Move/Use sub-goals).
        private List<CursorTapStep>? _cursorRoute;
        private int _cursorReplans;
        private int _cursorRetries;
        private int _cursorSkips;
        private int _cursorTaps;
        private int _cursorBudget;
        private int _stepFrom = -1;
        private int _stepTo = -1;
        private uint _stepFirstSentUpdate;
        private bool _haveCam;
        private float _lastCamX;
        private float _lastCamY;
        private double _camStuckSince = -1.0;
        private SphereGridBoard? _filterBoard;
        private readonly Func<int, bool> _selectableFilter;
        /// <summary>Lane B417: the game repeated the last cursor key, so the route in hand plans two nodes per tap.</summary>
        private bool _cursorRepeat;
        private bool _cursorRouteRepeat;
        private int _cursorStepIdx = -1;
        /// <summary>Lane B417: the node a tap in flight ends on when the game does the other of one node and two.</summary>
        private int _stepMid = -1;
        private int _stepDouble = -1;
        private int _lastTapFrom = -1;
        private int _cursorBounces;
        private int _cursorLongTaps;
        // Lane B417 (review): taps the goal has spent backing the grid out of a pick it is leaving (see MaxBackOutTaps).
        private int _backOutTaps;

        internal SphereGridDriver()
        {
            _selectableFilter = IsNodeSelectable;
        }

        // Live status properties for UI.
        internal bool Active => _goal != GoalKind.None;
        internal string StatusTitle { get; private set; } = "";
        internal string StatusDetail { get; private set; } = "";
        internal int StepIndex { get; private set; }
        internal int StepCount { get; private set; }
        internal string LastNotice { get; private set; } = "";
        internal double LastNoticeAt { get; private set; }
        internal bool LastNoticeIsError { get; private set; }
        internal int PanelTargetRow => _goal == GoalKind.PanelRow ? _panelTargetRow : -1;
        /// <summary>True while stepping an open list panel via mouse wheel (non-confirming; silent UI, click-through).</summary>
        internal bool IsPanelWheelScroll => _goal == GoalKind.PanelRow && !_panelConfirm;
        /// <summary>
        /// Lane B417: receives one line per sweep op, per cursor step the game answered otherwise, and per stop with
        /// its backing out (the view logs them). Null by default: then nothing is built and nothing is allocated.
        /// </summary>
        internal Action<string>? Tracer { get; set; }

        /// <summary>Starts switching the active character on the Sphere Grid to <paramref name="targetChr"/> (0..6).</summary>
        internal bool StartSwitchCharacter(int targetChr)
        {
            if (targetChr < 0 || targetChr >= SphereGridBoard.MaxCharacters) return false;
            BeginGoal(GoalKind.SwitchCharacter, "Switching character...", "", 1);
            _switchTargetChr = targetChr;
            _switchR1Count = 0;
            return true;
        }

        /// <summary>Starts moving <paramref name="chr"/> to <paramref name="targetNode"/> (and confirming unless <paramref name="confirm"/> is false).</summary>
        internal bool StartMove(int chr, int targetNode, bool confirm = true)
        {
            if (chr < 0 || chr >= SphereGridBoard.MaxCharacters || targetNode < 0 || targetNode >= SphereGridBoard.MaxNodes)
                return false;
            BeginGoal(GoalKind.Move, "Moving...", string.Format(CultureInfo.InvariantCulture, "Target #{0}", targetNode), 1);
            InitMoveSubGoal(chr, targetNode, confirm, hasExpectedSlv: false, expectedSlv: 0);
            return true;
        }

        /// <summary>Starts using sphere <paramref name="itemId"/> on <paramref name="targetNode"/> for <paramref name="chr"/>.</summary>
        internal bool StartUseSphere(int chr, int itemId, int targetNode)
        {
            if (chr < 0 || chr >= SphereGridBoard.MaxCharacters || itemId <= 0 || targetNode < 0 || targetNode >= SphereGridBoard.MaxNodes)
                return false;
            BeginGoal(GoalKind.UseSphere, "Activating...", string.Format(CultureInfo.InvariantCulture, "Node #{0}", targetNode), 1);
            InitUseSubGoal(chr, itemId, targetNode);
            return true;
        }

        /// <summary>Starts executing every move and basic activation in an affordable <see cref="SweepPlan"/>.</summary>
        internal bool StartSweep(SweepPlan? plan)
        {
            if (plan == null || !plan.Reachable || !plan.CanAfford || !string.IsNullOrEmpty(plan.Refusal))
                return false;
            if (plan.Chr < 0 || plan.Chr >= SphereGridBoard.MaxCharacters) return false;

            int totalOps = 0;
            for (int i = 0; i < plan.Stops.Count; i++)
            {
                SweepStop stop = plan.Stops[i];
                if (stop.MovePath != null && stop.MovePath.Length > 1) totalOps++;
                totalOps += stop.Lights.Count;
            }

            if (totalOps == 0)
            {
                LastNotice = "Nothing to sweep";
                LastNoticeIsError = false;
                return false;
            }

            if (plan is AutoFillPlan fill && fill.Checkpoints.Count != totalOps + 1) return false;
            string title = plan is AutoFillPlan ? "Auto-fill" : string.Format(CultureInfo.InvariantCulture, "Sweeping to #{0}...", plan.Target);
            BeginGoal(GoalKind.Sweep, title, "", totalOps);
            _autoFill = plan as AutoFillPlan;

            for (int i = 0; i < plan.Stops.Count; i++)
            {
                SweepStop stop = plan.Stops[i];
                if (stop.MovePath != null && stop.MovePath.Length > 1)
                {
                    _sweepOps.Add(new SweepOp
                    {
                        IsMove = true,
                        Chr = plan.Chr,
                        TargetNode = stop.Node,
                        ExpectedStandNode = stop.MovePath[0],
                        ExpectedSlv = stop.SlvCost,
                        ItemId = 0,
                        EffectLabel = "",
                    });
                }
                for (int k = 0; k < stop.Lights.Count; k++)
                {
                    SweepLight light = stop.Lights[k];
                    _sweepOps.Add(new SweepOp
                    {
                        IsMove = false,
                        Chr = plan.Chr,
                        TargetNode = light.Node,
                        ExpectedStandNode = light.StandNode,
                        ExpectedSlv = 0,
                        ItemId = light.SphereItemId,
                        EffectLabel = light.EffectLabel,
                    });
                }
            }

            _sweepOpIndex = -1;
            _sweepSubActive = false;
            _sweepSubIsMove = false;
            _sweepMovesDone = 0;
            _sweepLightsDone = 0;
            return true;
        }

        /// <summary>Walks the cursor of open panel <paramref name="panelIndex"/> to <paramref name="targetRow"/> and optionally confirms.</summary>
        internal bool StartPanelRow(int panelIndex, int targetRow, bool confirm)
        {
            if (panelIndex < 0 || targetRow < 0 || targetRow >= SphereGridPanel.MaxEntries) return false;
            BeginGoal(GoalKind.PanelRow, "Selecting...", "", 1);
            _panelIndex = panelIndex;
            _panelTargetRow = targetRow;
            _panelConfirm = confirm;
            _panelConfirmed = false;
            _panelWheel = false;
            return true;
        }

        /// <summary>
        /// Steps an open interactive panel list cursor up or down by one row from a mouse wheel notch.
        /// Accumulates consecutive wheel notches onto an already-running non-confirming panel scroll goal without
        /// dropping in-flight taps; refuses to interrupt Move/Use/Sweep goals.
        /// </summary>
        internal bool StepPanelWheel(SphereGridPanel? panel, int deltaRows)
        {
            if (deltaRows == 0 || panel == null || !panel.Open || !panel.Shown
                || panel.Handler == 0 || panel.EntryCount <= 1)
                return false;

            int step = deltaRows > 0 ? 1 : -1;
            if (_goal == GoalKind.PanelRow && !_panelConfirm && _panelIndex == panel.Panel)
            {
                int next = Math.Clamp(_panelTargetRow + step, 0, panel.EntryCount - 1);
                if (next == _panelTargetRow) return false;
                _panelTargetRow = next;
                _panelWheel = true;
                return true;
            }

            if (_goal != GoalKind.None) return false;
            int target = Math.Clamp(panel.Cursor + step, 0, panel.EntryCount - 1);
            if (target == panel.Cursor) return false;
            if (!StartPanelRow(panel.Panel, target, confirm: false)) return false;
            _panelWheel = true;
            return true;
        }

        /// <summary>Opens the game's Command panel (Move / Use) using paced game inputs (mouse-only button).</summary>
        internal bool StartOpenCommandMenu()
        {
            BeginGoal(GoalKind.OpenCommandMenu, "Opening command menu...", "", 1);
            return true;
        }

        /// <summary>Immediately aborts any active goal and clears transient state while preserving tap-gap safety.</summary>
        internal void Cancel()
        {
            _goal = GoalKind.None;
            _goalStartedAt = -1.0;
            _stepStartedAt = -1.0;
            _watchNode = -1;
            _watchItemId = 0;
            _cursorRepeat = false;
            _tapPending = false;
            _tapRetired = false;
            _activeScan1 = 0;
            _activeScan2 = 0;
            _expectCursor = -1;
            _hasTickFingerprint = false;
            _noChangeCount = 0;
            _stopReason = null;
            _switchTargetChr = -1;
            _switchR1Count = 0;
            _moveInitialized = false;
            _movePreviewWaitActive = false;
            _movePreviewStartUpdate = 0;
            _moveAbortReason = null;
            _useInitialized = false;
            _useAbortReason = null;
            _useTweenSince = -1.0;
            _autoFill = null;
            Paused = false;
            _sweepOps.Clear();
            _sweepOpIndex = -1;
            _sweepSubActive = false;
            _sweepCursorTaps = 0;
            _sweepReplans = 0;
            _sweepRetries = 0;
            _sweepSkips = 0;
            _sweepStartedAt = -1.0;
            _panelIndex = -1;
            _panelTargetRow = -1;
            _panelConfirmed = false;
            _panelWheel = false;
            ResetCursorWalker();

            StatusTitle = "";
            StatusDetail = "";
            StepIndex = 0;
            StepCount = 0;
        _backOutTaps = 0;
        }

        /// <summary>Full reset (call when the Sphere Grid closes completely).</summary>
        internal void Reset()
        {
            Cancel();
            Array.Clear(_scanCooldownUntil, 0, _scanCooldownUntil.Length);
            Array.Clear(_scanHasCooldown, 0, _scanHasCooldown.Length);
            LastNotice = "";
            LastNoticeAt = 0.0;
            LastNoticeIsError = false;
        }

        /// <summary>
        /// Advances the driver by one frame. Emits DirectInput taps strictly through <paramref name="tap"/>(scan, holdUpdates).
        /// Immediately aborts if the grid is closed, input is blocked, or real player keyboard/pad input occurred.
        /// When <paramref name="isScanBusy"/> is provided, tap retirement and chord synchronization follow live input state.
        /// </summary>
        internal void Tick(SphereGridBoard board, SphereGridPanel? panel, bool blocked, bool playerActed,
            double now, Action<int, int> tap, Func<int, bool>? isScanBusy = null,
            Action<int, int, bool>? tapQuiet = null)
        {
            if (_goal == GoalKind.None) return;

            if (board == null || !board.Open)
            {
                Abort("Sphere Grid closed", isError: false, now);
                return;
            }
            if (blocked)
            {
                Abort("Input blocked", isError: false, now);
                return;
            }
            if (playerActed)
            {
                Abort("Stopped by player input", isError: false, now);
                return;
            }

            if (Paused)
            {
                _stepStartedAt = _goalStartedAt = now;
                return;
            }
            if (_goalStartedAt < 0.0)
            {
                _goalStartedAt = now;
                _sweepStartedAt = now;
            }
            if (_stepStartedAt < 0.0) _stepStartedAt = now;

            // Lane B417: both limits count from the last progress (any change of the game's state, a landed cursor step,
            // a finished sweep op), never from the start of the goal, so a long sweep on a slow or loaded machine runs
            // for as long as the game keeps answering. The stall clock only runs while the driver waits on the game with
            // nothing of its own in flight: the pacing of its taps (a key still down, the same-button gap) and a cursor
            // step not answered yet are bounded in game updates below, never by wall time, so a slow machine that runs
            // few game updates a second is not a stall.
            bool stopping = _stopReason != null;
            if (!stopping)
            {
                double goalLimit = _goal == GoalKind.Sweep ? SweepTimeoutSeconds : SingleGoalTimeoutSeconds;
                if (now - _goalStartedAt > goalLimit) StopGoal("Action timed out", now);
                else if (now - _stepStartedAt > StepStallSeconds) StopGoal("Action stalled", now);
                stopping = _stopReason != null;
            }

            SphereGridMode mode = board.ClassifyMode(panel);
            ulong fp = ComputeFingerprint(board, panel, mode);
            if (!_hasTickFingerprint || fp != _lastTickFingerprint)
            {
                _hasTickFingerprint = true;
                _lastTickFingerprint = fp;
                _stepStartedAt = now;
                _goalStartedAt = now;
            }

            if (stopping)
            {
                // Nothing is judged any more. The last key must be up (and its release gap over) before the pick the
                // goal still holds is backed out below, so no two buttons are ever down together.
                _tapPending = false;
                _expectCursor = -1;
                if (isScanBusy != null && IsAnyScanBusy(isScanBusy, _activeScan1, _activeScan2)) return;
            }
            else if (_tapPending)
            {
                // The driver's own pacing (a tap in flight): not a stall, whatever the frame rate.
                _stepStartedAt = now;
                if (!_tapRetired)
                {
                    if (isScanBusy != null)
                    {
                        if (IsAnyScanBusy(isScanBusy, _activeScan1, _activeScan2))
                            return;
                    }
                    else
                    {
                        uint sinceSent = unchecked(board.Update - _tapSentUpdate);
                        if (sinceSent < HoldUpdates) return;
                    }

                    _tapRetired = true;
                    _tapRetiredUpdate = board.Update;
                    uint readyUpdate = unchecked(board.Update + (uint)SameButtonGapUpdates);
                    RecordScanCooldown(_activeScan1, readyUpdate);
                    if (_activeScan2 != 0)
                        RecordScanCooldown(_activeScan2, readyUpdate);
                }

                bool changed = fp != _preTapFingerprint;
                if (_expectCursor >= 0)
                {
                    // Lane B417: a cursor step is judged on the game's own state. With the key up, wait for the game to
                    // react; once something changed, wait for that change to finish animating (no fading, nothing busy)
                    // before reading where the cursor is. Never a frame count, and never the first change.
                    if (changed)
                    {
                        if (board.Fading || board.Busy) return;
                    }
                    else if (unchecked(board.Update - _tapSentUpdate) < (uint)_cursorSettleUpdates)
                    {
                        return;
                    }
                }
                else if (!changed && unchecked(board.Update - _tapRetiredUpdate) < SettleUpdates)
                {
                    return;
                }

                if (_expectCursor >= 0)
                {
                    if (!JudgeCursorStep(board, now)) return;
                }
                else if (!changed)
                {
                    _noChangeCount++;
                    if (_noChangeCount >= MaxNoChangeTaps)
                    {
                        StopGoal("Game did not respond to input", now);
                        return;
                    }
                }
                else
                {
                    _noChangeCount = 0;
                }

                _tapPending = false;
                _expectCursor = -1;
            }

            // Global animation and panel-scroll gates: never tap while fading, busy, or scrolling.
            if (board.Fading || board.Busy) return;
            if (panel != null && panel.Open && panel.Handler != 0 && (panel.Scroll & 0xff) != 0) return;

            StepDecision step = EvaluateGoal(board, panel, mode, now);
            switch (step.Kind)
            {
                case StepKind.Wait:
                    return;

                case StepKind.Done:
                    Finish(step.Message, now);
                    return;

                case StepKind.Fail:
                    Abort(step.Message, isError: true, now);
                    return;

                case StepKind.Tap:
                    if (isScanBusy != null && IsAnyScanBusy(isScanBusy, step.Scan1, step.Scan2))
                    {
                        _stepStartedAt = now; // the driver's own pacing (the key is still down): not a stall
                        return;
                    }
                    if (IsScanCoolingDown(step.Scan1, board.Update)
                        || (step.Scan2 != 0 && IsScanCoolingDown(step.Scan2, board.Update)))
                    {
                        _stepStartedAt = now; // the driver's own pacing (same-button gap): not a stall
                        return;
                    }

                    // If switching to a different button, reset consecutive no-change count.
                    if (step.Scan1 != _activeScan1 || step.Scan2 != _activeScan2)
                        _noChangeCount = 0;

                    // Lane B476: an extra tap of a cursor walk goes quiet when the view can feed it so.
                    if (step.QuietTap && tapQuiet != null) tapQuiet(step.Scan1, HoldUpdates, true);
                    else tap(step.Scan1, HoldUpdates);
                    if (step.Scan2 != 0)
                    {
                        if (step.QuietTap && tapQuiet != null) tapQuiet(step.Scan2, HoldUpdates, true);
                        else tap(step.Scan2, HoldUpdates);
                    }

                    ApplyIssued(step.OnIssued);

                    _tapPending = true;
                    _tapRetired = false;
                    _tapSentUpdate = board.Update;
                    _activeScan1 = step.Scan1;
                    _activeScan2 = step.Scan2;
                    _preTapFingerprint = fp;
                    _preTapCursor = board.CursorNode;
                    _expectCursor = step.ExpectCursor;

                    if (_expectCursor >= 0)
                    {
                        // Lane B417: count the walk's cursor taps, and date the wait for the game's answer from the first
                        // tap sent for this route step (a retry of the same step keeps that date).
                        _cursorTaps++;
                        if (_expectCursor != _stepTo || _preTapCursor != _stepFrom)
                        {
                            _stepFrom = _preTapCursor;
                            _stepTo = _expectCursor;
                            _stepFirstSentUpdate = board.Update;
                        }
                    }

                    // Provisional cooldown protects cross-goal Cancel() before retirement; updated on actual retirement.
                    uint provisionalReady = unchecked(board.Update + (uint)(HoldUpdates + SameButtonGapUpdates));
                    RecordScanCooldown(step.Scan1, provisionalReady);
                    if (step.Scan2 != 0)
                        RecordScanCooldown(step.Scan2, provisionalReady);
                    return;
            }
        }

        private void BeginGoal(GoalKind kind, string title, string detail, int stepCount)
        {
            Cancel();
            _goal = kind;
            _goalStartedAt = -1.0;
            _stepStartedAt = -1.0;
            StatusTitle = title;
            StatusDetail = detail;
            StepIndex = stepCount > 0 ? 1 : 0;
            StepCount = stepCount;
        }

        private void Finish(string notice, double now)
        {
            TraceGoalEnd(notice, isError: false, now);
            if (!string.IsNullOrEmpty(notice))
            {
                LastNotice = notice;
                LastNoticeAt = now;
                LastNoticeIsError = false;
            }
            Cancel();
        }

        private void Abort(string reason, bool isError, double now)
        {
            TraceGoalEnd(reason, isError, now);
            if (!string.IsNullOrEmpty(reason))
            {
                LastNotice = reason;
                LastNoticeAt = now;
                LastNoticeIsError = isError;
            }
            Cancel();
        }

        /// <summary>
        /// Lane B417: a goal gives up. While a Move or Use op holds a pick (the game is asking for a move target or a
        /// node to use a sphere on) the grid is first backed out to Browse by <see cref="RecoverMoveAbort"/> or
        /// <see cref="RecoverUseAbort"/>: the view's card for the node under the cursor reads as a new pick of an
        /// intermediate node otherwise. The one toast follows once the grid is in Browse. When a stop is already under
        /// way and the game has stopped answering that too, the goal ends where it is.
        /// </summary>
        private void StopGoal(string reason, double now)
        {
            if (_stopReason != null || !HoldsPick())
            {
                Abort(GoalNotice(_stopReason ?? reason), isError: true, now);
                return;
            }

            _stopReason = reason;
            _backOutTaps = 0;
            if (Tracer != null)
                Tracer("stopping: " + reason + " (backing the grid out of the pick it is holding)");
        }

        /// <summary>The toast for a goal-level stop: a sweep says how far it got before the reason.</summary>
        private string GoalNotice(string reason) =>
            _goal == GoalKind.Sweep ? SweepStopPrefix() + reason : reason;

        /// <summary>
        /// Lane B417 (review): one tap of a back-out (a Cancel per screen, No on the game's own yes/no card). The game
        /// normally leaves a pick in three or four. Once <see cref="MaxBackOutTaps"/> went unanswered the goal ends
        /// where it is, with the notice that says why it stopped: a back-out the game ignores is not tapped for ever.
        /// </summary>
        private StepDecision BackOutTap(int scan, string reason, SphereGridMode mode)
        {
            if (_backOutTaps >= MaxBackOutTaps)
            {
                if (Tracer != null)
                    Tracer(string.Format(CultureInfo.InvariantCulture,
                        "the grid took no notice of {0} back-out taps on {1}: ending where it is", _backOutTaps, mode));
                return StepDecision.Fail(reason + " (the grid was left asking for a pick; Cancel leaves it)");
            }
            _backOutTaps++;
            return StepDecision.Tap(scan);
        }

        /// <summary>True while the goal has the game on a screen with a pending pick: a move target, a sphere, a node.</summary>
        private bool HoldsPick() =>
            _goal == GoalKind.Move || _goal == GoalKind.UseSphere
            || (_goal == GoalKind.Sweep && _sweepSubActive);

        /// <summary>
        /// Lane B417: reads where the game's cursor is once a cursor step has settled. Returns false when the goal ended.
        /// A landing on the node the route predicted is progress. A cursor that did not move gets the same step again,
        /// a bounded number of times. Any other node is not a failure: the game repeated a key that a long frame kept
        /// down, or a retried tap and its late answer both landed, and the walk goes on from the node the cursor is
        /// really on (the planned route when it is still on it, a new one otherwise).
        /// </summary>
        private bool JudgeCursorStep(SphereGridBoard board, double now)
        {
            int got = board.CursorNode;
            int expected = _expectCursor;
            if (got == _preTapCursor)
            {
                _cursorRetries++;
                _noChangeCount++;
                if (Tracer != null)
                    Tracer(string.Format(CultureInfo.InvariantCulture,
                        "step #{0} -> #{1}: the game did not move the cursor (try {2} of {3})",
                        _preTapCursor, expected, _noChangeCount, MaxNoChangeTaps));
                if (_noChangeCount >= MaxNoChangeTaps)
                {
                    StopGoal("Game did not respond to input", now);
                    return false;
                }
                return true;
            }

            _noChangeCount = 0;
            _goalStartedAt = now;
            uint latency = unchecked(board.Update - _stepFirstSentUpdate);
            NoteCursorLatency(latency);

            // Lane B417: a key that a long frame keeps down is repeated by the game, and the cursor goes on from the
            // node the route named in the same direction. The walk plans for whichever the game did last and reads
            // which it did now off the cursor: one node on a step planned for a repeat, two on a step planned for one.
            bool repeated = got == _stepDouble || (got == expected && _stepMid >= 0);
            if (got == _stepMid) _cursorRepeat = false;
            else if (repeated)
            {
                _cursorRepeat = true;
                _cursorLongTaps++;
            }
            else if (got == expected)
            {
                // A one-node step that lands on it says "not repeated" only where the key could have gone on: at the
                // end of a line the game's repeat moves nothing, so the walk keeps planning for it.
                if (_stepMid >= 0 || _stepDouble >= 0) _cursorRepeat = _stepMid >= 0;
            }

            // A cursor back on the node the last tap started from made no way at all (two nodes passing a key back).
            if (got == _lastTapFrom && _lastTapFrom >= 0)
            {
                if (++_cursorBounces >= MaxCursorBounces)
                {
                    StopGoal("The game repeats every cursor key (the frame rate is too low for a move)", now);
                    return false;
                }
            }
            else _cursorBounces = 0;
            _lastTapFrom = _preTapCursor;

            if (got == expected)
            {
                if (Tracer != null)
                    Tracer(string.Format(CultureInfo.InvariantCulture,
                        "step #{0} -> #{1} ({2} update{3} after the tap){4}", _preTapCursor, expected, latency,
                        latency == 1 ? "" : "s", _stepMid >= 0
                            ? " via #" + _stepMid.ToString(CultureInfo.InvariantCulture) + " (planned for a repeated key)"
                            : ""));
                return true;
            }

            // Only a node further along the route than the step in flight is a gain: the walk goes on from there.
            // Anything else is planned around from the node the cursor is really on.
            bool ahead = RouteIndexOf(_cursorRoute, got) > _cursorStepIdx;
            if (ahead) _cursorSkips++;
            if (Tracer != null)
            {
                if (ahead)
                    Tracer(string.Format(CultureInfo.InvariantCulture,
                        "step #{0} -> #{1}: the cursor went on to #{2}, still on the route", _preTapCursor, expected, got));
                else if (got == _stepMid)
                    Tracer(string.Format(CultureInfo.InvariantCulture,
                        "step #{0} -> #{1}: the cursor stopped on #{2}, one node short (the key was not repeated); a new route is planned from there",
                        _preTapCursor, expected, got));
                else if (got == _stepDouble)
                    Tracer(string.Format(CultureInfo.InvariantCulture,
                        "step #{0} -> #{1}: the cursor is on #{2}, off the route (the game repeated the key; a new one is planned from there)",
                        _preTapCursor, expected, got));
                else
                    Tracer(string.Format(CultureInfo.InvariantCulture,
                        "step #{0} -> #{1}: the cursor is on #{2}, off the route (a new one is planned from there{3})",
                        _preTapCursor, expected, got, _stepDouble >= 0
                            ? "; two nodes on would be #" + _stepDouble.ToString(CultureInfo.InvariantCulture)
                            : ""));
            }
            return true;
        }

        /// <summary>
        /// Learns how long the game took to answer a cursor step: the wait before a step is tried again stays at least
        /// the answer just seen plus a slack, and sinks back towards the minimum one update per prompt answer.
        /// </summary>
        private void NoteCursorLatency(uint latency)
        {
            int want = (int)Math.Min(latency, (uint)MaxCursorSettleUpdates) + CursorSettleSlackUpdates;
            if (want > _cursorSettleUpdates)
                _cursorSettleUpdates = Math.Min(want, MaxCursorSettleUpdates);
            else if (_cursorSettleUpdates > MinCursorSettleUpdates)
                _cursorSettleUpdates--;
        }

        private static int RouteIndexOf(List<CursorTapStep>? route, int node)
        {
            if (route == null) return -1;
            for (int i = 0; i < route.Count; i++)
                if (route[i].From == node || (i == route.Count - 1 && route[i].To == node)) return i;
            return -1;
        }

        private static string GoalName(GoalKind goal) =>
            goal == GoalKind.Move ? "move" : goal == GoalKind.UseSphere ? "activation" : "character switch";

        /// <summary>
        /// The start of a stopped goal's toast: how far the run got, under the name the player started it by
        /// (an Auto-fill is a sweep to the driver, not to the player).
        /// </summary>
        private string SweepStopPrefix() => _autoFill != null
            ? _sweepMovesDone > 0 || _sweepLightsDone > 0
                ? string.Format(CultureInfo.InvariantCulture, "Auto-fill stopped ({0} activated): ", _sweepLightsDone)
                : "Auto-fill failed: "
            : _sweepMovesDone > 0 || _sweepLightsDone > 0
                ? string.Format(CultureInfo.InvariantCulture, "Sweep stopped ({0} lit): ", _sweepLightsDone)
                : "Sweep failed: ";

        private void TraceGoalEnd(string notice, bool isError, double now)
        {
            if (Tracer == null) return;
            if (_goal != GoalKind.Sweep)
            {
                Tracer(string.Format(CultureInfo.InvariantCulture, "{0} {1}{2}", GoalName(_goal), isError ? "stopped" : "finished",
                    isError || !string.IsNullOrEmpty(notice) ? ": " + notice : ""));
                return;
            }
            Tracer(string.Format(CultureInfo.InvariantCulture,
                "{0} {1} after {2:0.0} s: moves {3}, lights {4}, cursor taps {5} (skipped {6}, re-planned {7}, retried {8}){9}",
                _autoFill == null ? "sweep" : "auto-fill", isError ? "stopped" : "finished", now - _sweepStartedAt, _sweepMovesDone,
                _sweepLightsDone, _sweepCursorTaps, _sweepSkips, _sweepReplans, _sweepRetries,
                isError ? "; " + notice : ""));
        }

        private void InitMoveSubGoal(int chr, int targetNode, bool confirm, bool hasExpectedSlv, int expectedSlv)
        {
            _moveChr = chr;
            _moveTarget = targetNode;
            _moveConfirm = confirm;
            _moveInitialized = false;
            _moveFromNode = -1;
            _moveExpectedSlv = expectedSlv;
            _moveHaveExpectedSlv = hasExpectedSlv;
            _moveWalkConfirmed = false;
            _moveAnswered = false;
            _movePreviewWaitActive = false;
            _movePreviewStartUpdate = 0;
            _moveR1Count = 0;
            _moveAbortReason = null;
            _watchNode = targetNode;
            _watchItemId = 0;
            ResetCursorWalker();
        }

        private void InitUseSubGoal(int chr, int itemId, int targetNode)
        {
            _useChr = chr;
            _useItemId = itemId;
            _useTarget = targetNode;
            _useInitialized = false;
            _useHeldBefore = 0;
            _useActBefore = 0;
            _useKindBefore = 0;
            _useAtBefore = 0;
            _useConfirmed = false;
            _useTweenSince = -1.0;
            _useR1Count = 0;
            _useAbortReason = null;
            _watchNode = targetNode;
            _watchItemId = itemId;
            ResetCursorWalker();
        }

        private CursorWalk _walk; // lane B476: this cursor walk's sound rule

        private void ResetCursorWalker()
        {
            _walk.Begin(); // lane B476: a walk of the cursor, for one move of the player's
            _cursorRoute = null;
            _cursorReplans = 0;
            _cursorRetries = 0;
            _cursorSkips = 0;
            _cursorTaps = 0;
            _cursorBudget = 0;
            _stepFrom = -1;
            _stepTo = -1;
            _cursorRouteRepeat = false;
            _cursorStepIdx = -1;
            _stepMid = -1;
            _stepDouble = -1;
            _lastTapFrom = -1;
            _cursorBounces = 0;
            _cursorLongTaps = 0;
            _haveCam = false;
            _camStuckSince = -1.0;
        }

        /// <summary>Lane B417: the route for the walk, planned for a game that repeats keys or for one that does not.</summary>
        private List<CursorTapStep>? PlanCursorRoute(SphereGridBoard board, int from, int to, bool filterSelectable)
        {
            Func<int, bool>? filter = filterSelectable ? _selectableFilter : null;
            _filterBoard = board;
            try
            {
                return _cursorRepeat
                    ? SphereGridPlanner.TapGraphRoute(board, from, to, filter, repeated: true)
                        ?? SphereGridPlanner.TapGraphRoute(board, from, to, filter)
                    : SphereGridPlanner.TapGraphRoute(board, from, to, filter);
            }
            finally
            {
                _filterBoard = null;
            }
        }

        private void ApplyIssued(IssuedAction action)
        {
            switch (action)
            {
                case IssuedAction.MoveWalkConfirmed: _moveWalkConfirmed = true; break;
                case IssuedAction.MoveAnswered: _moveAnswered = true; break;
                case IssuedAction.MoveIncR1: _moveR1Count++; break;
                case IssuedAction.UseConfirmed: _useConfirmed = true; break;
                case IssuedAction.UseIncR1: _useR1Count++; break;
                case IssuedAction.SwitchIncR1: _switchR1Count++; break;
                case IssuedAction.PanelConfirmed: _panelConfirmed = true; break;
            }
        }

        private static bool IsAnyScanBusy(Func<int, bool> isScanBusy, int scan1, int scan2)
        {
            if (scan1 != 0 && isScanBusy(scan1)) return true;
            if (scan2 != 0 && isScanBusy(scan2)) return true;
            return false;
        }

        private void RecordScanCooldown(int scan, uint readyUpdate)
        {
            if ((uint)scan >= (uint)_scanCooldownUntil.Length) return;
            _scanCooldownUntil[scan] = readyUpdate;
            _scanHasCooldown[scan] = true;
        }

        private bool IsScanCoolingDown(int scan, uint nowUpdate)
        {
            if ((uint)scan >= (uint)_scanCooldownUntil.Length) return false;
            if (!_scanHasCooldown[scan]) return false;
            if ((int)unchecked(_scanCooldownUntil[scan] - nowUpdate) > 0) return true;
            _scanHasCooldown[scan] = false;
            return false;
        }

        private StepDecision EvaluateGoal(SphereGridBoard board, SphereGridPanel? panel, SphereGridMode mode, double now)
        {
            switch (_goal)
            {
                case GoalKind.SwitchCharacter:
                    return StepSwitchCharacter(board, panel, mode);
                case GoalKind.Move:
                    return StepMove(board, panel, mode, now);
                case GoalKind.UseSphere:
                    return StepUseSphere(board, panel, mode, now);
                case GoalKind.Sweep:
                    return StepSweep(board, panel, mode, now);
                case GoalKind.PanelRow:
                    return StepPanelRow(panel);
                case GoalKind.OpenCommandMenu:
                    return StepOpenCommandMenu(mode, panel);
                default:
                    return StepDecision.Done();
            }
        }

        private StepDecision StepSwitchCharacter(SphereGridBoard board, SphereGridPanel? panel, SphereGridMode mode)
        {
            if (!board.IsJoined(_switchTargetChr))
                return StepDecision.Fail("Character has not joined");
            if (mode == SphereGridMode.ConfirmMove)
                return StepDecision.Fail("Confirm or cancel pending move first");
            if (mode == SphereGridMode.Browse || mode == SphereGridMode.CommandPanel)
            {
                if (board.CurrentChr == _switchTargetChr)
                    return StepDecision.Done();
                if (_switchR1Count >= MaxR1Switches)
                    return StepDecision.Fail("Could not switch to character");
                return StepDecision.Tap(ScanR1, onIssued: IssuedAction.SwitchIncR1);
            }
            return StepBackToBrowse(mode, panel);
        }

        private StepDecision StepMove(SphereGridBoard board, SphereGridPanel? panel, SphereGridMode mode, double now)
        {
            // A yes/no or item pick the leaked preview click opened is not this move. Answer it No (or back out) before
            // any init, so a later tick cannot treat that dialog as the move we asked for.
            if (_moveAbortReason != null)
                return RecoverMoveAbort(mode, panel);

            if (!_moveInitialized)
            {
                if (!board.IsJoined(_moveChr))
                    return StepDecision.Fail("Character has not joined");
                if (_moveTarget < 0 || _moveTarget >= board.NodeCount || !board.Nodes[_moveTarget].Valid)
                    return StepDecision.Fail("Target node does not exist");
                if (mode == SphereGridMode.ConfirmMove || mode == SphereGridMode.ItemTarget)
                {
                    _moveAbortReason = mode == SphereGridMode.ConfirmMove
                        ? "A move confirmation is already pending"
                        : "Unexpected item target";
                    return RecoverMoveAbort(mode, panel);
                }
                if (board.Characters[_moveChr].Node == _moveTarget)
                    return StepDecision.Done("Already at target");

                MovePlan mp = SphereGridPlanner.PlanMove(board, _moveChr, _moveTarget);
                if (!mp.Reachable)
                    return StepDecision.Fail(string.IsNullOrEmpty(mp.Refusal) ? "Target unreachable" : mp.Refusal);
                if (_moveHaveExpectedSlv && mp.SlvCost != _moveExpectedSlv)
                    return StepDecision.Fail("Move S.Lv cost changed");

                _moveFromNode = board.Characters[_moveChr].Node;
                _moveExpectedSlv = mp.SlvCost;
                _moveInitialized = true;
            }

            if (mode == SphereGridMode.Moving || mode == SphereGridMode.Activating
                || mode == SphereGridMode.ChangingNode || mode == SphereGridMode.Warping)
                return StepDecision.Wait();

            if ((mode == SphereGridMode.Homing || mode == SphereGridMode.SelectHoming) && _moveWalkConfirmed)
                return StepDecision.Wait();

            // Lane B417: a goal-level stop waits for a move the game is already making, then backs out of any pick.
            if (_stopReason != null)
                return RecoverMoveAbort(mode, panel);

            if (mode == SphereGridMode.ConfirmMove)
            {
                // The dialog is ours only after we confirmed the move target. One already up (the preview dismiss
                // click) is answered No, never Yes, and never with the Cancel that the game reads as Yes.
                if (!_moveWalkConfirmed)
                {
                    _moveAbortReason = "A move confirmation is already pending";
                    return RecoverMoveAbort(mode, panel);
                }
                if (panel == null || !panel.Open || panel.Panel != SphereGridPanel.ConfirmPanel)
                    return StepDecision.Wait();
                int wantRow = _moveConfirm ? 0 : 1;
                if (panel.Cursor != wantRow)
                    return PanelTap(panel, panel.Cursor < wantRow ? ScanDown : ScanUp);
                return StepDecision.Tap(ScanConfirm, onIssued: IssuedAction.MoveAnswered);
            }

            if (_moveAnswered)
            {
                if (mode != SphereGridMode.Browse) return StepDecision.Wait();
                int at = board.Characters[_moveChr].Node;
                int expect = _moveConfirm ? _moveTarget : _moveFromNode;
                if (at != expect)
                    return StepDecision.Fail(string.Format(CultureInfo.InvariantCulture,
                        "Character ended at #{0}, expected #{1}", at, expect));
                return StepDecision.Done(_moveConfirm
                    ? string.Format(CultureInfo.InvariantCulture, "Moved to #{0}", at)
                    : "Move cancelled");
            }

            if (mode == SphereGridMode.ChooseMoveTarget)
            {
                if (board.CurrentChr != _moveChr)
                {
                    ResetCursorWalker();
                    _movePreviewWaitActive = false;
                    _moveWalkConfirmed = false;
                    return StepDecision.Tap(ScanCancel);
                }

                StepDecision walkStep = StepCursorWalk(board, _moveTarget, filterSelectable: true, now);
                if (walkStep.Kind != StepKind.Done)
                {
                    _movePreviewWaitActive = false;
                    _moveWalkConfirmed = false;
                    if (walkStep.Kind == StepKind.Fail)
                    {
                        _moveAbortReason = walkStep.Message;
                        return StepDecision.Tap(ScanCancel);
                    }
                    return walkStep;
                }

                int markSlv = board.Nodes[_moveTarget].MoveCostSlv;
                if (markSlv < 0)
                {
                    _moveAbortReason = "Target marked unreachable by game";
                    return StepDecision.Tap(ScanCancel);
                }
                if (markSlv != _moveExpectedSlv)
                {
                    _moveAbortReason = string.Format(CultureInfo.InvariantCulture,
                        "Move cost mismatch (game {0} vs plan {1} S.Lv)", markSlv, _moveExpectedSlv);
                    return StepDecision.Tap(ScanCancel);
                }

                if (_moveWalkConfirmed)
                    return StepDecision.Tap(ScanConfirm);

                if (board.PendingSlv != markSlv)
                {
                    if (!_movePreviewWaitActive)
                    {
                        _movePreviewWaitActive = true;
                        _movePreviewStartUpdate = board.Update;
                    }
                    if (unchecked(board.Update - _movePreviewStartUpdate) < (uint)PreviewWaitUpdates)
                        return StepDecision.Wait();
                }
                else
                {
                    _movePreviewWaitActive = false;
                }

                return StepDecision.Tap(ScanConfirm, onIssued: IssuedAction.MoveWalkConfirmed);
            }

            _movePreviewWaitActive = false;

            if (mode == SphereGridMode.CommandPanel)
            {
                if (board.CurrentChr != _moveChr)
                {
                    if (_moveR1Count >= MaxR1Switches)
                        return StepDecision.Fail("Could not switch to character");
                    return StepDecision.Tap(ScanR1, onIssued: IssuedAction.MoveIncR1);
                }
                if (board.MoveLocked || (panel != null && panel.EntryCount > 0 && panel.Entries[0].Locked))
                    return StepDecision.Fail("Move is locked (no S.Lv)");
                if (panel != null && panel.Cursor != 0)
                    return PanelTap(panel, ScanUp);
                return StepDecision.Tap(ScanConfirm);
            }

            if (mode == SphereGridMode.Browse)
            {
                if (board.CurrentChr != _moveChr)
                {
                    if (_moveR1Count >= MaxR1Switches)
                        return StepDecision.Fail("Could not switch to character");
                    return StepDecision.Tap(ScanR1, onIssued: IssuedAction.MoveIncR1);
                }
                return StepDecision.Tap(ScanConfirm);
            }

            if (mode == SphereGridMode.ItemTarget)
            {
                _moveAbortReason = "Unexpected item target";
                return RecoverMoveAbort(mode, panel);
            }

            return StepBackToBrowse(mode, panel);
        }

        /// <summary>
        /// Backs the grid out of a move that is not made after all (a refusal the walk found, or a goal-level stop:
        /// lane B417), and ends the goal once the grid is in Browse, where no pick is pending and the view shows no
        /// confirm card for the node the cursor rests on.
        /// </summary>
        private StepDecision RecoverMoveAbort(SphereGridMode mode, SphereGridPanel? panel)
        {
            string reason = _stopReason ?? _moveAbortReason ?? "Move aborted";
            if (mode == SphereGridMode.Browse) return StepDecision.Fail(reason);
            if (mode == SphereGridMode.ConfirmMove)
            {
                // The game's own yes/no dialog is up for a move that is no longer wanted: answer No (row 1).
                if (panel == null || !panel.Open || panel.Panel != SphereGridPanel.ConfirmPanel)
                    return StepDecision.Wait();
                if (panel.Cursor != 1) return BackOutTap(panel.Cursor < 1 ? ScanDown : ScanUp, reason, mode);
                return BackOutTap(ScanConfirm, reason, mode);
            }
            if (mode == SphereGridMode.ChooseMoveTarget || mode == SphereGridMode.CommandPanel
                || mode == SphereGridMode.ItemTarget)
                return BackOutTap(ScanCancel, reason, mode);
            if (mode == SphereGridMode.Homing || mode == SphereGridMode.SelectHoming)
                return StepDecision.Wait();
            return StepDecision.Fail(reason);
        }

        private StepDecision StepUseSphere(SphereGridBoard board, SphereGridPanel? panel, SphereGridMode mode, double now)
        {
            if (!_useInitialized)
            {
                if (!board.IsJoined(_useChr))
                    return StepDecision.Fail("Character has not joined");
                if (_useTarget < 0 || _useTarget >= board.NodeCount || !board.Nodes[_useTarget].Valid)
                    return StepDecision.Fail("Target node does not exist");
                if (mode == SphereGridMode.ConfirmMove)
                {
                    _useAbortReason = "A move confirmation is already pending";
                    return RecoverUseAbort(mode, panel);
                }

                int held = board.SphereHeldCount(_useItemId);
                if (held <= 0)
                    return StepDecision.Fail("Required sphere is not held");

                _useHeldBefore = held;
                _useActBefore = board.Nodes[_useTarget].ActMask;
                _useKindBefore = board.Nodes[_useTarget].Kind;
                _useAtBefore = board.Characters[_useChr].Node;
                _useInitialized = true;
            }

            if (mode == SphereGridMode.Activating || mode == SphereGridMode.ChangingNode
                || mode == SphereGridMode.Warping || mode == SphereGridMode.Homing
                || mode == SphereGridMode.SelectHoming || mode == SphereGridMode.Moving)
                return StepDecision.Wait();

            if (_useConfirmed && mode != SphereGridMode.ItemTarget
                && (mode == SphereGridMode.Browse || mode == SphereGridMode.ItemsPanel))
            {
                // The Confirm went in: the sphere is used, or it is not (said once the game is back on a screen with
                // no pick on it). Checked before any stop, so an activation that took effect late still counts.
                int held = board.SphereHeldCount(_useItemId);
                byte act = board.Nodes[_useTarget].ActMask;
                ushort kind = board.Nodes[_useTarget].Kind;
                ushort at = board.Characters[_useChr].Node;
                bool changed = held < _useHeldBefore || act != _useActBefore || kind != _useKindBefore || at != _useAtBefore;
                if (!changed)
                    return StepDecision.Fail("Sphere activation did not take effect");
                return StepDecision.Done(string.Format(CultureInfo.InvariantCulture, "Activated #{0}", _useTarget));
            }

            // Lane B417: a walk that found a refusal, or a goal-level stop, backs the grid out of the sphere pick.
            if (_useAbortReason != null || _stopReason != null)
                return RecoverUseAbort(mode, panel);

            if (_useConfirmed && mode != SphereGridMode.ItemTarget)
                return StepDecision.Wait();

            if (mode == SphereGridMode.ItemTarget)
            {
                if (board.CurrentChr != _useChr
                    || (board.SelectedSphereItem != 0 && board.SelectedSphereItem != _useItemId))
                {
                    ResetCursorWalker();
                    _useTweenSince = -1.0;
                    _useConfirmed = false;
                    return StepDecision.Tap(ScanCancel);
                }

                if (board.ItemFrameTween)
                {
                    if (_useTweenSince < 0.0) _useTweenSince = now;
                    if (now - _useTweenSince < ItemTweenCapSeconds)
                        return StepDecision.Wait();
                }

                StepDecision walkStep = StepCursorWalk(board, _useTarget, filterSelectable: true, now);
                if (walkStep.Kind != StepKind.Done)
                {
                    _useConfirmed = false;
                    if (walkStep.Kind == StepKind.Fail)
                    {
                        // Lane B417: no confirm is tapped for a node that is not the target; the pick is cancelled
                        // screen by screen (RecoverUseAbort) and the one notice follows in Browse.
                        _useAbortReason = walkStep.Message;
                        return StepDecision.Tap(ScanCancel);
                    }
                    return walkStep;
                }

                if (!SphereGridPlanner.SphereCanLand(board, _useChr, _useItemId, _useTarget, out string why))
                {
                    // Reachable is not legal. Cancel the pick; do not confirm the game's "can't use that here".
                    _useAbortReason = string.IsNullOrEmpty(why) ? "Sphere cannot be used here" : why;
                    return RecoverUseAbort(mode, panel);
                }

                if (_useConfirmed)
                    return StepDecision.Tap(ScanConfirm);

                return StepDecision.Tap(ScanConfirm, onIssued: IssuedAction.UseConfirmed);
            }

            _useTweenSince = -1.0;

            if (mode == SphereGridMode.ItemsPanel)
            {
                if (panel == null || !panel.Open) return StepDecision.Wait();
                if (board.CurrentChr != _useChr) return StepDecision.Tap(ScanCancel);

                int row = -1;
                for (int i = 0; i < panel.EntryCount; i++)
                {
                    if (panel.Entries[i].B == (uint)_useItemId) { row = i; break; }
                }
                if (row < 0)
                    return StepDecision.Fail("Sphere not listed in item panel");
                if (panel.Entries[row].Locked)
                    return StepDecision.Fail("Sphere cannot be used here");
                if (panel.Cursor != row)
                    return PanelTap(panel, panel.Cursor < row ? ScanDown : ScanUp);
                return StepDecision.Tap(ScanConfirm);
            }

            if (mode == SphereGridMode.CommandPanel)
            {
                if (board.CurrentChr != _useChr)
                {
                    if (_useR1Count >= MaxR1Switches)
                        return StepDecision.Fail("Could not switch to character");
                    return StepDecision.Tap(ScanR1, onIssued: IssuedAction.UseIncR1);
                }
                if (board.UseLocked || (panel != null && panel.EntryCount > 1 && panel.Entries[1].Locked))
                    return StepDecision.Fail("Use is locked (no usable sphere)");
                if (panel != null && panel.Cursor != 1)
                    return PanelTap(panel, panel.Cursor < 1 ? ScanDown : ScanUp);
                return StepDecision.Tap(ScanConfirm);
            }

            if (mode == SphereGridMode.Browse)
            {
                if (board.CurrentChr != _useChr)
                {
                    if (_useR1Count >= MaxR1Switches)
                        return StepDecision.Fail("Could not switch to character");
                    return StepDecision.Tap(ScanR1, onIssued: IssuedAction.UseIncR1);
                }
                return StepDecision.Tap(ScanConfirm);
            }

            if (mode == SphereGridMode.ConfirmMove)
            {
                _useAbortReason = "A move confirmation is already pending";
                return RecoverUseAbort(mode, panel);
            }

            return StepBackToBrowse(mode, panel);
        }

        /// <summary>
        /// Lane B417: backs the grid out of a sphere pick that is not made (the walk found no way to the target, or
        /// the game stopped answering), and ends the goal once the grid is in Browse: the target screen's cursor on
        /// some other node must not be left for the view to show as a pick.
        /// </summary>
        private StepDecision RecoverUseAbort(SphereGridMode mode, SphereGridPanel? panel)
        {
            string reason = _stopReason ?? _useAbortReason ?? "Activation aborted";
            if (mode == SphereGridMode.Browse) return StepDecision.Fail(reason);
            if (mode == SphereGridMode.ItemTarget || mode == SphereGridMode.ItemsPanel
                || mode == SphereGridMode.CommandPanel)
                return BackOutTap(ScanCancel, reason, mode);
            if (mode == SphereGridMode.ConfirmMove)
            {
                if (panel == null || !panel.Open || panel.Panel != SphereGridPanel.ConfirmPanel)
                    return StepDecision.Wait();
                if (panel.Cursor != 1) return BackOutTap(panel.Cursor < 1 ? ScanDown : ScanUp, reason, mode);
                return BackOutTap(ScanConfirm, reason, mode);
            }
            if (mode == SphereGridMode.Homing || mode == SphereGridMode.SelectHoming
                || mode == SphereGridMode.Moving || mode == SphereGridMode.Activating
                || mode == SphereGridMode.ChangingNode || mode == SphereGridMode.Warping)
                return StepDecision.Wait();
            return StepDecision.Fail(reason);
        }

        private bool MatchesCheckpoint(SphereGridBoard board, int index) => _autoFill == null ||
            (board.CurrentChr == _autoFill.Chr && AutoFillPlan.Stamp(board, _autoFill.Chr) == _autoFill.Checkpoints[index]);

        private bool MatchesPick(SphereGridBoard board, SphereGridMode mode)
        {
            if (_autoFill == null) return true;
            if (mode == SphereGridMode.ConfirmMove)
            {
                // At Yes/No the game has already moved and marked the path travelled.
                // Only the S.Lv charge is pending. Check the entire proposed result before Yes.
                return _sweepSubIsMove && _moveWalkConfirmed && board.CurrentChr == _moveChr
                    && board.Characters[_moveChr].Node == _moveTarget
                    && board.PendingSlv == _moveExpectedSlv && board.Characters[_moveChr].SlvAvail >= _moveExpectedSlv
                    && AutoFillPlan.Stamp(board, _moveChr, board.PendingSlv) == _autoFill.Checkpoints[_sweepOpIndex + 1];
            }
            return MatchesCheckpoint(board, _sweepOpIndex)
                && (mode != SphereGridMode.ItemTarget || (!_sweepSubIsMove && board.SelectedSphereItem == _useItemId));
        }

        private StepDecision StepSweep(SphereGridBoard board, SphereGridPanel? panel, SphereGridMode mode, double now)
        {
            // Loop allows immediately advancing to the next op when an op completes on the current observation.
            for (int guard = 0; guard <= _sweepOps.Count; guard++)
            {
                if (_sweepSubActive)
                {
                    // A pick may have been open for many frames (or paused). Never confirm against
                    // changed stock, activation masks, links, levels or a different character.
                    if (_autoFill != null && _stopReason == null &&
                        (mode == SphereGridMode.ItemTarget || mode == SphereGridMode.ConfirmMove ||
                         mode == SphereGridMode.ChooseMoveTarget || mode == SphereGridMode.ItemsPanel ||
                         mode == SphereGridMode.CommandPanel) &&
                        !(_useConfirmed && !_sweepSubIsMove && mode == SphereGridMode.ItemsPanel) &&
                        !MatchesPick(board, mode))
                    {
                        Tracer?.Invoke($"Changed in {mode}: chr={board.CurrentChr} at={board.Characters[_autoFill.Chr].Node} "
                            + $"levels={board.Characters[_autoFill.Chr].SlvAvail} pending={board.PendingSlv} item={board.SelectedSphereItem:x}");
                        StopGoal("Grid changed during Auto-fill", now);
                    }
                    StepDecision sub = _sweepSubIsMove
                        ? StepMove(board, panel, mode, now)
                        : StepUseSphere(board, panel, mode, now);

                    if (sub.Kind == StepKind.Done)
                    {
                        if (!MatchesCheckpoint(board, _sweepOpIndex + 1))
                            return StepDecision.Fail(SweepStopPrefix() + "Unexpected Auto-fill result at step " + StepIndex);
                        if (_sweepSubIsMove) _sweepMovesDone++;
                        else if (_autoFill == null || !_autoFill.Opened.Contains(_useTarget)) _sweepLightsDone++;
                        if (_stopReason != null) return StepDecision.Fail(SweepStopPrefix() + _stopReason);
                        _sweepSubActive = false;
                        // Lane B417: the sweep's time budget starts again at every op that came off.
                        _goalStartedAt = now;
                        _sweepCursorTaps += _cursorTaps;
                        _sweepReplans += _cursorReplans;
                        _sweepRetries += _cursorRetries;
                        _sweepSkips += _cursorSkips;
                        continue;
                    }

                    if (sub.Kind == StepKind.Fail)
                        return StepDecision.Fail(SweepStopPrefix() + sub.Message);

                    return sub;
                }

                _sweepOpIndex++;
                if (_sweepOpIndex >= _sweepOps.Count)
                {
                    return StepDecision.Done(string.Format(CultureInfo.InvariantCulture,
                        _autoFill == null ? "Sweep complete: {0} activated" : "Auto-fill complete: {0} activated", _sweepLightsDone));
                }

                if (!MatchesCheckpoint(board, _sweepOpIndex))
                    return StepDecision.Fail(SweepStopPrefix() + "Grid changed since Auto-fill preview");
                SweepOp op = _sweepOps[_sweepOpIndex];
                int actualNode = board.Characters[op.Chr].Node;
                if (actualNode != op.ExpectedStandNode)
                {
                    return StepDecision.Fail(string.Format(CultureInfo.InvariantCulture,
                        "Grid changed during sweep (at #{0}, expected #{1})", actualNode, op.ExpectedStandNode));
                }

                if (Tracer != null)
                {
                    Tracer(string.Format(CultureInfo.InvariantCulture, "op {0}/{1}: {2}", _sweepOpIndex + 1, _sweepOps.Count,
                        op.IsMove
                            ? string.Format(CultureInfo.InvariantCulture, "move #{0} -> #{1}", op.ExpectedStandNode, op.TargetNode)
                            : string.Format(CultureInfo.InvariantCulture, "activate #{0} with item 0x{1:x}", op.TargetNode, op.ItemId)));
                }

                _noChangeCount = 0;
                _stepStartedAt = now;
                StepIndex = _sweepOpIndex + 1;
                _sweepSubIsMove = op.IsMove;
                _sweepSubActive = true;

                if (op.IsMove)
                {
                    StatusDetail = string.Format(CultureInfo.InvariantCulture,
                        "Step {0}/{1} · Moving to #{2}", StepIndex, StepCount, op.TargetNode);
                    InitMoveSubGoal(op.Chr, op.TargetNode, confirm: true, hasExpectedSlv: true, expectedSlv: op.ExpectedSlv);
                }
                else
                {
                    StatusDetail = string.IsNullOrEmpty(op.EffectLabel)
                        ? string.Format(CultureInfo.InvariantCulture,
                            "Step {0}/{1} · Activating #{2}", StepIndex, StepCount, op.TargetNode)
                        : string.Format(CultureInfo.InvariantCulture,
                            "Step {0}/{1} · Activating {2}", StepIndex, StepCount, op.EffectLabel);
                    InitUseSubGoal(op.Chr, op.ItemId, op.TargetNode);
                }
            }

            return StepDecision.Done();
        }

        /// <summary>
        /// Lane B476 review: one direction tap of the panel on screen. A request of the player's is one walk
        /// whatever screens it crosses (the command card's row, the sphere list's rows, the node route, the
        /// confirm card's row): the first tap the game answers sounds, the others are fed quiet
        /// (<see cref="CursorWalk"/>).
        /// </summary>
        private StepDecision PanelTap(SphereGridPanel? panel, int scan)
        {
            if (panel != null) _walk.Observe(panel.Cursor, panel.Panel);
            return _walk.Quiet(CursorWalk.MovesCursor(scan)) ? StepDecision.Quiet(scan, 0, -1) : StepDecision.Tap(scan);
        }

        /// <summary>
        /// A panel list walked for the player. A click is one walk; every wheel notch is one move of the player's,
        /// so a goal the wheel asked for sounds each of its taps.
        /// </summary>
        private StepDecision PanelStep(SphereGridPanel? panel, int scan) =>
            _panelWheel ? StepDecision.Tap(scan) : PanelTap(panel, scan);

        private StepDecision StepPanelRow(SphereGridPanel? panel)
        {
            if (_panelConfirmed) return StepDecision.Done();
            if (panel == null || !panel.Open || panel.Panel != _panelIndex)
                return StepDecision.Fail("Panel closed");
            if (_panelTargetRow < 0 || _panelTargetRow >= panel.EntryCount)
                return StepDecision.Fail("Panel row out of range");
            if (_panelConfirm && panel.Entries[_panelTargetRow].Locked)
                return StepDecision.Fail("Panel entry is locked");

            int cur = panel.Cursor;
            if (cur == _panelTargetRow)
            {
                if (!_panelConfirm) return StepDecision.Done();
                return StepDecision.Tap(ScanConfirm, onIssued: IssuedAction.PanelConfirmed);
            }

            int cols = panel.Columns > 1 ? panel.Columns : 1;
            if (cols == 1)
                return PanelStep(panel, cur < _panelTargetRow ? ScanDown : ScanUp);

            int curRow = cur / cols;
            int tgtRow = _panelTargetRow / cols;
            if (curRow != tgtRow)
                return PanelStep(panel, curRow < tgtRow ? ScanDown : ScanUp);
            int curCol = cur % cols;
            int tgtCol = _panelTargetRow % cols;
            return PanelStep(panel, curCol < tgtCol ? ScanRight : ScanLeft);
        }

        private static StepDecision StepOpenCommandMenu(SphereGridMode mode, SphereGridPanel? panel)
        {
            if (mode == SphereGridMode.CommandPanel)
                return StepDecision.Done();
            if (mode == SphereGridMode.ConfirmMove || mode == SphereGridMode.QuitConfirm)
                return StepDecision.Fail("Confirm or cancel pending dialog first");
            if (mode == SphereGridMode.Browse)
                return StepDecision.Tap(ScanConfirm);
            if (mode == SphereGridMode.ItemsPanel)
                return StepDecision.Tap(ScanCancel);
            return StepBackToBrowse(mode, panel);
        }

        private static StepDecision StepBackToBrowse(SphereGridMode mode, SphereGridPanel? panel)
        {
            if (mode == SphereGridMode.ConfirmMove)
                return StepDecision.Fail("A move confirmation is already pending");
            if (mode == SphereGridMode.Homing || mode == SphereGridMode.SelectHoming
                || mode == SphereGridMode.Moving || mode == SphereGridMode.Activating
                || mode == SphereGridMode.ChangingNode || mode == SphereGridMode.Warping)
                return StepDecision.Wait();
            if (mode == SphereGridMode.QuitConfirm)
            {
                // Quit panel carries AbmapPadCtrl flag 4: Cancel only moves cursor to No; must confirm No (row 1).
                if (panel == null || !panel.Open
                    || panel.Panel != SphereGridPanel.ConfirmPanel
                    || panel.Handler != SphereGridBoard.HandlerQuit)
                    return StepDecision.Wait();
                if (panel.Cursor != 1) return StepDecision.Tap(panel.Cursor < 1 ? ScanDown : ScanUp);
                return StepDecision.Tap(ScanConfirm);
            }
            if (mode == SphereGridMode.Browse) return StepDecision.Wait();
            return StepDecision.Tap(ScanCancel);
        }

        private StepDecision StepCursorWalk(SphereGridBoard board, int targetNode, bool filterSelectable, double now)
        {
            int cur = board.CursorNode;
            if (cur < 0 || cur >= board.NodeCount) return StepDecision.Wait();
            _walk.Observe(cur); // lane B476

            // Wait for camera to arrive within 0.5 units of the cursor node so directional search matches the game.
            float nx = board.Nodes[cur].X;
            float ny = board.Nodes[cur].Y;
            if (Math.Abs(board.CamX - nx) > CameraArriveEpsilon || Math.Abs(board.CamY - ny) > CameraArriveEpsilon)
            {
                bool moving = _haveCam && (Math.Abs(board.CamX - _lastCamX) > 0.05f || Math.Abs(board.CamY - _lastCamY) > 0.05f);
                _haveCam = true;
                _lastCamX = board.CamX;
                _lastCamY = board.CamY;
                if (moving) _camStuckSince = -1.0;
                else if (_camStuckSince < 0.0) _camStuckSince = now;
                else if (now - _camStuckSince > CameraStuckSeconds)
                    return StepDecision.Fail("Camera stuck off cursor node");
                return StepDecision.Wait();
            }

            _camStuckSince = -1.0;
            if (cur == targetNode) return StepDecision.Done();

            if (filterSelectable && !board.Nodes[targetNode].Selectable)
                return StepDecision.Fail(string.Format(CultureInfo.InvariantCulture, "Node #{0} is not selectable", targetNode));

            List<CursorTapStep>? route = _cursorRoute;
            int routeIdx = -1;
            if (route != null)
            {
                // Lane B417: a route is good for the game it was planned for. When the game starts or stops repeating
                // keys, it is planned again from where the cursor is.
                if (_cursorRouteRepeat != _cursorRepeat) route = null;
                else
                {
                    for (int i = 0; i < route.Count; i++)
                    {
                        if (route[i].From == cur) { routeIdx = i; break; }
                    }
                }
            }

            if (routeIdx < 0)
            {
                // Lane B417: a landing off the planned route is planned around as often as it takes, within the walk's
                // tap budget (set at the first plan of this walk: the route's nodes plus a slack).
                route = PlanCursorRoute(board, cur, targetNode, filterSelectable);
                _cursorRoute = route;
                _cursorRouteRepeat = _cursorRepeat;

                if (route == null || route.Count == 0)
                    return StepDecision.Fail(string.Format(CultureInfo.InvariantCulture,
                        "No cursor path from #{0} to #{1}", cur, targetNode));
                if (_cursorBudget == 0)
                {
                    foreach (CursorTapStep first in route) _cursorBudget += first.Mid >= 0 ? 2 : 1;
                    _cursorBudget += CursorSlackSteps;
                }
                else _cursorReplans++;
                routeIdx = 0;
            }

            if (route == null)
                return StepDecision.Fail(string.Format(CultureInfo.InvariantCulture,
                    "No cursor path from #{0} to #{1}", cur, targetNode));

            if (_cursorTaps >= _cursorBudget)
                return StepDecision.Fail(_cursorLongTaps >= MaxCursorBounces
                    ? "The game repeats every cursor key (the frame rate is too low for a move)"
                    : string.Format(CultureInfo.InvariantCulture,
                        "The game's cursor would not follow a route to #{0} ({1} steps)", targetNode, _cursorTaps));

            CursorTapStep step = route[routeIdx];
            _cursorStepIdx = routeIdx;
            // Lane B417: where this key lands when the game does the other of one node and two.
            _stepMid = step.Mid;
            _stepDouble = -1;
            if (_stepMid < 0)
            {
                _filterBoard = board;
                try
                {
                    _stepDouble = SphereGridPlanner.KeyLanding(board, cur, step.Scan1, step.Scan2, repeated: true,
                        filterSelectable ? _selectableFilter : null);
                }
                finally
                {
                    _filterBoard = null;
                }
            }
            // Lane B476: the first step of the walk the game answers sounds; the rest are fed quiet.
            return _walk.Quiet(true) ? StepDecision.Quiet(step.Scan1, step.Scan2, step.To)
                : StepDecision.Tap(step.Scan1, step.Scan2, expectCursor: step.To);
        }

        private bool IsNodeSelectable(int node) =>
            _filterBoard != null && (uint)node < (uint)_filterBoard.NodeCount && _filterBoard.Nodes[node].Selectable;

        /// <summary>Zero-allocation 64-bit FNV-1a fingerprint of the live screen state relevant to settling taps.</summary>
        private ulong ComputeFingerprint(SphereGridBoard board, SphereGridPanel? panel, SphereGridMode mode)
        {
            ulong h = 14695981039346656037UL;
            h = Mix(h, board.Open ? 1UL : 0UL);
            h = Mix(h, (ulong)(int)mode);
            h = Mix(h, board.StateRva);
            h = Mix(h, board.SavedStateRva);
            h = Mix(h, board.BusyFlags);
            h = Mix(h, board.Fading ? 1UL : 0UL);
            h = Mix(h, board.CurrentChr);
            h = Mix(h, board.CursorNode);
            h = Mix(h, (ulong)(uint)board.PendingSlv);
            h = Mix(h, board.SelectedSphereItem);
            h = Mix(h, board.CmdPanelLocked);

            if (panel != null && panel.Open)
            {
                h = Mix(h, 1UL);
                h = Mix(h, (ulong)(ushort)panel.Panel);
                h = Mix(h, panel.Handler);
                h = Mix(h, panel.Shown ? 1UL : 0UL);
                h = Mix(h, (ulong)(ushort)panel.Cursor);
                h = Mix(h, (ulong)(ushort)panel.Count);
                h = Mix(h, (ulong)panel.EntryCount);
                h = Mix(h, (panel.Scroll & 0xff) != 0 ? 1UL : 0UL);
            }
            else
            {
                h = Mix(h, 0UL);
            }

            for (int c = 0; c < SphereGridBoard.MaxCharacters; c++)
            {
                h = Mix(h, ((ulong)board.Characters[c].Node) | (((ulong)board.Characters[c].SlvAvail) << 16));
            }

            if (_watchNode >= 0 && _watchNode < board.NodeCount)
            {
                h = Mix(h, ((ulong)board.Nodes[_watchNode].Kind) | (((ulong)board.Nodes[_watchNode].ActMask) << 16));
            }
            if (_watchItemId > 0)
            {
                h = Mix(h, (ulong)board.SphereHeldCount(_watchItemId));
            }

            return h;
        }

        private static ulong Mix(ulong h, ulong v) => unchecked((h ^ v) * 1099511628211UL);
    }
}
