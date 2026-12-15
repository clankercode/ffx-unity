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
        internal const int SameButtonGapUpdates = 3;
        internal const double ItemTweenCapSeconds = 0.5;
        internal const double CameraStuckSeconds = 2.0;
        internal const double StepStallSeconds = 10.0;
        internal const double SingleGoalTimeoutSeconds = 20.0;
        internal const double SweepTimeoutSeconds = 120.0;
        internal const int MaxNoChangeTaps = 4;
        internal const int MaxCursorMismatches = 2;
        internal const int MaxCursorReplans = 3;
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

            private StepDecision(StepKind kind, int scan1, int scan2, int expectCursor, IssuedAction onIssued, string message)
            {
                Kind = kind;
                Scan1 = scan1;
                Scan2 = scan2;
                ExpectCursor = expectCursor;
                OnIssued = onIssued;
                Message = message;
            }

            internal static StepDecision Wait() => new StepDecision(StepKind.Wait, 0, 0, -1, IssuedAction.None, "");
            internal static StepDecision Tap(int scan1, int scan2 = 0, int expectCursor = -1, IssuedAction onIssued = IssuedAction.None) =>
                new StepDecision(StepKind.Tap, scan1, scan2, expectCursor, onIssued, "");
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
        private int _cursorMismatches;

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

        // Sweep state.
        private readonly List<SweepOp> _sweepOps = new List<SweepOp>(32);
        private int _sweepOpIndex = -1;
        private bool _sweepSubActive;
        private bool _sweepSubIsMove;
        private int _sweepMovesDone;
        private int _sweepLightsDone;

        // PanelRow state.
        private int _panelIndex = -1;
        private int _panelTargetRow = -1;
        private bool _panelConfirm;
        private bool _panelConfirmed;

        // Cursor walk state (reused across Move/Use sub-goals).
        private List<CursorTapStep>? _cursorRoute;
        private int _cursorReplans;
        private bool _haveCam;
        private float _lastCamX;
        private float _lastCamY;
        private double _camStuckSince = -1.0;
        private SphereGridBoard? _filterBoard;
        private readonly Func<int, bool> _selectableFilter;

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

            string title = string.Format(CultureInfo.InvariantCulture, "Sweeping to #{0}...", plan.Target);
            BeginGoal(GoalKind.Sweep, title, "", totalOps);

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
                return true;
            }

            if (_goal != GoalKind.None) return false;
            int target = Math.Clamp(panel.Cursor + step, 0, panel.EntryCount - 1);
            if (target == panel.Cursor) return false;
            return StartPanelRow(panel.Panel, target, confirm: false);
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
            _tapPending = false;
            _tapRetired = false;
            _activeScan1 = 0;
            _activeScan2 = 0;
            _expectCursor = -1;
            _hasTickFingerprint = false;
            _noChangeCount = 0;
            _cursorMismatches = 0;
            _switchTargetChr = -1;
            _switchR1Count = 0;
            _moveInitialized = false;
            _movePreviewWaitActive = false;
            _movePreviewStartUpdate = 0;
            _moveAbortReason = null;
            _useInitialized = false;
            _useTweenSince = -1.0;
            _sweepOps.Clear();
            _sweepOpIndex = -1;
            _sweepSubActive = false;
            _panelIndex = -1;
            _panelTargetRow = -1;
            _panelConfirmed = false;
            ResetCursorWalker();

            StatusTitle = "";
            StatusDetail = "";
            StepIndex = 0;
            StepCount = 0;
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
            double now, Action<int, int> tap, Func<int, bool>? isScanBusy = null)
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
                Abort("Cancelled by player input", isError: false, now);
                return;
            }

            if (_goalStartedAt < 0.0) _goalStartedAt = now;
            if (_stepStartedAt < 0.0) _stepStartedAt = now;

            double goalLimit = _goal == GoalKind.Sweep ? SweepTimeoutSeconds : SingleGoalTimeoutSeconds;
            if (now - _goalStartedAt > goalLimit)
            {
                Abort("Action timed out", isError: true, now);
                return;
            }
            if (now - _stepStartedAt > StepStallSeconds)
            {
                Abort("Action stalled", isError: true, now);
                return;
            }

            SphereGridMode mode = board.ClassifyMode(panel);
            ulong fp = ComputeFingerprint(board, panel, mode);
            if (!_hasTickFingerprint || fp != _lastTickFingerprint)
            {
                _hasTickFingerprint = true;
                _lastTickFingerprint = fp;
                _stepStartedAt = now;
            }

            if (_tapPending)
            {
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
                uint sinceRetire = unchecked(board.Update - _tapRetiredUpdate);
                if (!changed && sinceRetire < SettleUpdates) return;

                if (_expectCursor >= 0)
                {
                    int got = board.CursorNode;
                    if (got != _expectCursor && got != _preTapCursor)
                    {
                        _cursorMismatches++;
                        if (_cursorMismatches >= MaxCursorMismatches)
                        {
                            Abort(string.Format(CultureInfo.InvariantCulture,
                                "Cursor landed on #{0} instead of #{1}", got, _expectCursor), isError: true, now);
                            return;
                        }
                    }
                }

                if (!changed)
                {
                    _noChangeCount++;
                    if (_noChangeCount >= MaxNoChangeTaps)
                    {
                        Abort("Game did not respond to input", isError: true, now);
                        return;
                    }
                }
                else
                {
                    _noChangeCount = 0;
                    _stepStartedAt = now;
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
                        return;
                    if (IsScanCoolingDown(step.Scan1, board.Update)
                        || (step.Scan2 != 0 && IsScanCoolingDown(step.Scan2, board.Update)))
                        return;

                    // If switching to a different button, reset consecutive no-change count.
                    if (step.Scan1 != _activeScan1 || step.Scan2 != _activeScan2)
                        _noChangeCount = 0;

                    tap(step.Scan1, HoldUpdates);
                    if (step.Scan2 != 0) tap(step.Scan2, HoldUpdates);

                    ApplyIssued(step.OnIssued);

                    _tapPending = true;
                    _tapRetired = false;
                    _tapSentUpdate = board.Update;
                    _activeScan1 = step.Scan1;
                    _activeScan2 = step.Scan2;
                    _preTapFingerprint = fp;
                    _preTapCursor = board.CursorNode;
                    _expectCursor = step.ExpectCursor;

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
            if (!string.IsNullOrEmpty(reason))
            {
                LastNotice = reason;
                LastNoticeAt = now;
                LastNoticeIsError = isError;
            }
            Cancel();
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
            _watchNode = targetNode;
            _watchItemId = itemId;
            ResetCursorWalker();
        }

        private void ResetCursorWalker()
        {
            _cursorRoute = null;
            _cursorReplans = 0;
            _haveCam = false;
            _camStuckSince = -1.0;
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
            if (!_moveInitialized)
            {
                if (!board.IsJoined(_moveChr))
                    return StepDecision.Fail("Character has not joined");
                if (_moveTarget < 0 || _moveTarget >= board.NodeCount || !board.Nodes[_moveTarget].Valid)
                    return StepDecision.Fail("Target node does not exist");
                if (mode == SphereGridMode.ConfirmMove)
                    return StepDecision.Fail("A move confirmation is already pending");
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

            if (_moveAbortReason != null)
                return RecoverMoveAbort(mode, panel);

            if (mode == SphereGridMode.Moving || mode == SphereGridMode.Activating
                || mode == SphereGridMode.ChangingNode || mode == SphereGridMode.Warping)
                return StepDecision.Wait();

            if ((mode == SphereGridMode.Homing || mode == SphereGridMode.SelectHoming) && _moveWalkConfirmed)
                return StepDecision.Wait();

            if (mode == SphereGridMode.ConfirmMove)
            {
                if (panel == null || !panel.Open || panel.Panel != SphereGridPanel.ConfirmPanel)
                    return StepDecision.Wait();
                int wantRow = _moveConfirm ? 0 : 1;
                if (panel.Cursor != wantRow)
                    return StepDecision.Tap(panel.Cursor < wantRow ? ScanDown : ScanUp);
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
                    return StepDecision.Tap(ScanUp);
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

            return StepBackToBrowse(mode, panel);
        }

        private StepDecision RecoverMoveAbort(SphereGridMode mode, SphereGridPanel? panel)
        {
            string reason = _moveAbortReason ?? "Move aborted";
            if (mode == SphereGridMode.Browse) return StepDecision.Fail(reason);
            if (mode == SphereGridMode.ChooseMoveTarget || mode == SphereGridMode.CommandPanel)
                return StepDecision.Tap(ScanCancel);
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
                    return StepDecision.Fail("A move confirmation is already pending");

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

            if (_useConfirmed && mode != SphereGridMode.ItemTarget)
            {
                if (mode != SphereGridMode.Browse && mode != SphereGridMode.ItemsPanel)
                    return StepDecision.Wait();

                int held = board.SphereHeldCount(_useItemId);
                byte act = board.Nodes[_useTarget].ActMask;
                ushort kind = board.Nodes[_useTarget].Kind;
                ushort at = board.Characters[_useChr].Node;
                bool changed = held < _useHeldBefore || act != _useActBefore || kind != _useKindBefore || at != _useAtBefore;
                if (!changed)
                    return StepDecision.Fail("Sphere activation did not take effect");
                return StepDecision.Done(string.Format(CultureInfo.InvariantCulture, "Activated #{0}", _useTarget));
            }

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
                    return walkStep;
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
                    return StepDecision.Tap(panel.Cursor < row ? ScanDown : ScanUp);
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
                    return StepDecision.Tap(panel.Cursor < 1 ? ScanDown : ScanUp);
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

            return StepBackToBrowse(mode, panel);
        }

        private StepDecision StepSweep(SphereGridBoard board, SphereGridPanel? panel, SphereGridMode mode, double now)
        {
            // Loop allows immediately advancing to the next op when an op completes on the current observation.
            for (int guard = 0; guard <= _sweepOps.Count; guard++)
            {
                if (_sweepSubActive)
                {
                    StepDecision sub = _sweepSubIsMove
                        ? StepMove(board, panel, mode, now)
                        : StepUseSphere(board, panel, mode, now);

                    if (sub.Kind == StepKind.Done)
                    {
                        if (_sweepSubIsMove) _sweepMovesDone++;
                        else _sweepLightsDone++;
                        _sweepSubActive = false;
                        continue;
                    }

                    if (sub.Kind == StepKind.Fail)
                    {
                        string prefix = _sweepMovesDone > 0 || _sweepLightsDone > 0
                            ? string.Format(CultureInfo.InvariantCulture, "Sweep stopped ({0} lit): ", _sweepLightsDone)
                            : "Sweep failed: ";
                        return StepDecision.Fail(prefix + sub.Message);
                    }

                    return sub;
                }

                _sweepOpIndex++;
                if (_sweepOpIndex >= _sweepOps.Count)
                {
                    return StepDecision.Done(string.Format(CultureInfo.InvariantCulture,
                        "Sweep complete: {0} activated", _sweepLightsDone));
                }

                SweepOp op = _sweepOps[_sweepOpIndex];
                int actualNode = board.Characters[op.Chr].Node;
                if (actualNode != op.ExpectedStandNode)
                {
                    return StepDecision.Fail(string.Format(CultureInfo.InvariantCulture,
                        "Grid changed during sweep (at #{0}, expected #{1})", actualNode, op.ExpectedStandNode));
                }

                _noChangeCount = 0;
                _cursorMismatches = 0;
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
                return StepDecision.Tap(cur < _panelTargetRow ? ScanDown : ScanUp);

            int curRow = cur / cols;
            int tgtRow = _panelTargetRow / cols;
            if (curRow != tgtRow)
                return StepDecision.Tap(curRow < tgtRow ? ScanDown : ScanUp);
            int curCol = cur % cols;
            int tgtCol = _panelTargetRow % cols;
            return StepDecision.Tap(curCol < tgtCol ? ScanRight : ScanLeft);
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
                for (int i = 0; i < route.Count; i++)
                {
                    if (route[i].From == cur) { routeIdx = i; break; }
                }
            }

            if (routeIdx < 0)
            {
                if (++_cursorReplans > MaxCursorReplans)
                    return StepDecision.Fail(string.Format(CultureInfo.InvariantCulture,
                        "No cursor path from #{0} to #{1}", cur, targetNode));

                _filterBoard = board;
                try
                {
                    route = SphereGridPlanner.TapGraphRoute(board, cur, targetNode,
                        filterSelectable ? _selectableFilter : null);
                    _cursorRoute = route;
                }
                finally
                {
                    _filterBoard = null;
                }

                if (route == null || route.Count == 0)
                    return StepDecision.Fail(string.Format(CultureInfo.InvariantCulture,
                        "No cursor path from #{0} to #{1}", cur, targetNode));
                routeIdx = 0;
            }

            if (route == null)
                return StepDecision.Fail(string.Format(CultureInfo.InvariantCulture,
                    "No cursor path from #{0} to #{1}", cur, targetNode));

            CursorTapStep step = route[routeIdx];
            return StepDecision.Tap(step.Scan1, step.Scan2, expectCursor: step.To);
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
