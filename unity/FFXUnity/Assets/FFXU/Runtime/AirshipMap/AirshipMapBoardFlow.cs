// FFXU (lane B463a, airship-world-map): when the 3D map stands in for the game's destination list on map 382
// (METHOD.md step 3). Pure: the frame's facts (room, the game's list and confirm layers, the NavMap read) come
// in; what to show, whether to hold the player's input from the game, and the one scan-code tap to send go out.
// The game keeps its script: the board only puts the game's own list cursor on the picked row and confirms it there;
// the game then asks its own "travel here?" question (L29), which the player answers with their own input.
// Lane menu-instant-select: that is one selection in one of the game's updates, with no key and no cursor sound
// (GameMenuJump). The walk with the Up/Down keys (NavMapLockStep) stays for when it cannot be had: a native library
// without it, a list not read yet, or a selection the game refused.
#nullable enable

namespace FFXU.Runtime.AirshipMap
{
    /// <summary>Where the board is in its hand-off with the game's list.</summary>
    internal enum BoardPhase
    {
        /// <summary>Not on the game's destination list: nothing shown, nothing held.</summary>
        Off,
        /// <summary>The list is up: the 3D map is shown over it and the player picks a place.</summary>
        Board,
        /// <summary>A place was picked: the game is taking the selection, or its cursor is being tapped to the row.</summary>
        Driving,
        /// <summary>The row was confirmed: the game's own question is up; the player answers it.</summary>
        GameAsks,
    }

    /// <summary>One frame's facts for <see cref="NavMapBoardFlow.Tick"/>.</summary>
    internal readonly struct BoardFacts
    {
        public readonly bool OnNavMap, ListShown, AskShown;
        public readonly NavMapRead Read;
        /// <summary>
        /// The input takes an Up/Down tap now: neither key has a tap queued, held or in its release gap
        /// (<see cref="AirshipMapBoardHost.KeysFree"/>). A tap asked for while one is in flight would be refused.
        /// </summary>
        public readonly bool KeysFree;
        /// <summary>
        /// Lane B463b: the game's whole list (destination ids in the list's order), <see cref="ListCount"/> rows of it;
        /// 0 rows when not read this frame (the lock-step then learns row by row from <see cref="Read"/>).
        /// </summary>
        public readonly byte[]? List;
        public readonly int ListCount;
        /// <summary>Lane menu-instant-select: how a selection of the board's stands (<see cref="GameMenuJump.Poll"/>).</summary>
        public readonly MenuJumpState Jump;

        public BoardFacts(bool onNavMap, bool listShown, bool askShown, NavMapRead read, bool keysFree = true,
            byte[]? list = null, int listCount = 0, MenuJumpState jump = MenuJumpState.Unavailable)
        {
            OnNavMap = onNavMap; ListShown = listShown; AskShown = askShown; Read = read; KeysFree = keysFree;
            List = list; ListCount = list == null ? 0 : listCount; Jump = jump;
        }

        /// <summary>The same facts with how the board's selection stands.</summary>
        public BoardFacts With(MenuJumpState jump) =>
            new BoardFacts(OnNavMap, ListShown, AskShown, Read, KeysFree, List, ListCount, jump);
    }

    /// <summary>What the host does this frame.</summary>
    internal readonly struct BoardAction
    {
        /// <summary>Draw the 3D map (stage + labels).</summary>
        public readonly bool ShowBoard;
        /// <summary>Hold the player's keys/pad/mouse from the game (the board's own taps still reach it).</summary>
        public readonly bool HoldInput;
        /// <summary>The scan code to tap this frame, 0 for none.</summary>
        public readonly int TapScan;
        /// <summary>1 + the row of the game's list to select and confirm this frame, 0 for none.</summary>
        private readonly int _trigger;
        /// <summary>The row of the game's list to select and confirm this frame (<see cref="GameMenuJump.Trigger"/>), -1
        /// for none.</summary>
        public int TriggerRow => _trigger - 1;

        public BoardAction(bool showBoard, bool holdInput, int tapScan, int triggerRow = -1)
        {
            ShowBoard = showBoard; HoldInput = holdInput; TapScan = tapScan; _trigger = triggerRow + 1;
        }
    }

    /// <summary>
    /// The board's state machine. Call <see cref="Tick"/> once a frame; <see cref="Choose"/> when the player confirms a
    /// found place, <see cref="Cancel"/> when they back out. The game only ever gets a selection in its own list, or the
    /// Up/Down/Confirm/Cancel taps that list takes, so what it acts on is its own list's row.
    /// </summary>
    internal sealed class NavMapBoardFlow
    {
        public const int ConfirmScan = 0x1c;
        public const int CancelScan = 0x2d;
        /// <summary>The game's question must show this soon after Confirm, else the tap was lost: back to the board.</summary>
        public const double AskWaitSeconds = 2.5;
        /// <summary>
        /// Driving gives up (back to the board) when the list's cursor has not moved for this long: the game took its
        /// input away or dropped every tap. Not a limit on the whole drive: a long list on a slow game takes as long as
        /// it takes while the cursor keeps moving (live-chain-8: a fixed 8 s limit gave up on row 14 of 23).
        /// </summary>
        public const double DriveStallSeconds = 3.0;
        /// <summary>The longest a drive can take while the cursor moves, for the self-test's wait: every row twice
        /// (<see cref="MaxDriveMoves"/>) at a slow game's pace, plus one stall.</summary>
        public static double DriveBoundSeconds(int lastRow) => MaxDriveMoves(lastRow) * 0.5 + DriveStallSeconds;
        /// <summary>
        /// No drive needs more row moves than down to the list's end and back up to its top, at most 2 × last row (the
        /// lock-step explores down first, then up, one row a tap, and stops on the target the frame it reads it); two more
        /// are slack. A cursor still moving past that is not going to the row (it bounces, or the list is not what the
        /// reads say), so the drive ends.
        /// </summary>
        public static int MaxDriveMoves(int lastRow) => 2 * (lastRow + 1);

        private readonly NavMapLockStep _step = new NavMapLockStep();
        private int _target;
        private bool _cancelPending, _askSeen;
        /// <summary>Driving: a selection was asked for; one was refused, so this drive goes on with the keys.</summary>
        private bool _jumping, _walk;
        private double _phaseAt;
        /// <summary>When GameAsks first waited for the list's own read after the question (NaN: not yet).</summary>
        private double _backAt = double.NaN;
        /// <summary>Driving: the list's cursor row last read (-1 none yet), when it last moved, and how many moves.</summary>
        private int _driveRow = -1, _driveMoves;
        private double _movedAt;

        public BoardPhase Phase { get; private set; } = BoardPhase.Off;
        /// <summary>The destination id (1..26) being driven to or asked about, 0 when none.</summary>
        public int TargetDest => _target;
        /// <summary>The last thing that went wrong, for logs and the self-test ("" when none).</summary>
        public string LastRefusal { get; private set; } = "";
        internal NavMapLockStep LockStep => _step;

        /// <summary>The player picked <paramref name="destId"/> on the map. False when the board cannot take it now.</summary>
        public bool Choose(int destId)
        {
            if (Phase != BoardPhase.Board || destId <= 0) return false;
            _target = destId;
            LastRefusal = "";
            Enter(BoardPhase.Driving, _phaseAt);
            return true;
        }

        /// <summary>The player backed out of the board: the game gets one Cancel and leaves its list. During a drive
        /// it abandons the pick the same way (one Cancel, no Confirm): the board claims Esc in Board and Driving, so
        /// backing out must work in both, or the player is held until the drive stalls or hits its move cap.</summary>
        public void Cancel()
        {
            if (Phase == BoardPhase.Board || Phase == BoardPhase.Driving) _cancelPending = true;
        }

        public BoardAction Tick(in BoardFacts f, double now)
        {
            if (!f.OnNavMap) { Enter(BoardPhase.Off, now); return default; }
            Learn(f.Read);
            if (f.ListCount > 0) _step.Teach(f.Read, f.List, f.ListCount);
            switch (Phase)
            {
                case BoardPhase.Off:
                    if (f.ListShown && f.Read.Active && !f.AskShown)
                    {
                        Enter(BoardPhase.Board, now);
                        return new BoardAction(true, true, 0);
                    }
                    return default;

                case BoardPhase.Board:
                    if (!f.ListShown || !f.Read.Active) { Enter(BoardPhase.Off, now); return default; }
                    if (_cancelPending)
                    {
                        _cancelPending = false;
                        return new BoardAction(true, true, CancelScan);
                    }
                    _phaseAt = now;
                    return new BoardAction(true, true, 0);

                case BoardPhase.Driving:
                {
                    if (!f.ListShown) { Enter(BoardPhase.Off, now); return default; }
                    if (_jumping)
                    {
                        // No limit of our own: the native side refuses a selection the game does not get to.
                        if (f.Jump == MenuJumpState.Pending) return new BoardAction(true, true, 0);
                        _jumping = false;
                        if (f.Jump == MenuJumpState.Done)
                        {
                            // Backed out while the game was at it: its question is up by now, and Cancel is its No.
                            int no = _cancelPending ? CancelScan : 0;
                            Enter(BoardPhase.GameAsks, now);
                            return new BoardAction(false, false, no);
                        }
                        _walk = true;
                        _movedAt = now;
                    }
                    if (_cancelPending)
                    {
                        _cancelPending = false;
                        _target = 0;
                        Enter(BoardPhase.Board, now);
                        return new BoardAction(true, true, CancelScan);
                    }
                    // A direction still on its way to the game would move the question's cursor: wait it out.
                    if (f.Jump == MenuJumpState.Free && !_walk && f.KeysFree && _step.IsThisList(f.Read)
                        && _step.RowOf(_target) is var row && row >= 0)
                    {
                        _jumping = true;
                        return new BoardAction(true, true, 0, row);
                    }
                    var state = _step.Step(f.Read, _target, now, out int tap, f.KeysFree);
                    if (state == NavMapStepState.OnTarget)
                    {
                        Enter(BoardPhase.GameAsks, now);
                        return new BoardAction(false, false, ConfirmScan);
                    }
                    if (state == NavMapStepState.NotInList)
                    {
                        LastRefusal = "destination " + _target + " is not in the game's list";
                        _target = 0;
                        Enter(BoardPhase.Board, now);
                        return new BoardAction(true, true, 0);
                    }
                    if (DriveStalled(f.Read, now))
                    {
                        LastRefusal = "the game's cursor did not reach destination " + _target;
                        _target = 0;
                        Enter(BoardPhase.Board, now);
                        return new BoardAction(true, true, 0);
                    }
                    return new BoardAction(true, true, tap);
                }

                case BoardPhase.GameAsks:
                {
                    if (f.AskShown) { _askSeen = true; _backAt = double.NaN; return new BoardAction(false, false, 0); }
                    if (!_askSeen && now - _phaseAt < AskWaitSeconds) return new BoardAction(false, false, 0);
                    // The question went away (the player said No) or never came (the tap was lost): the list again, but
                    // only on the list's own read. For a few frames around the question the read is still its answers
                    // (another length, live-chain-7); the board waits for the list's read, then gives up to Off.
                    if (!_askSeen) LastRefusal = "the game did not ask after Confirm";
                    if (f.ListShown && _step.IsThisList(f.Read))
                    {
                        _target = 0;
                        Enter(BoardPhase.Board, now);
                        return new BoardAction(true, true, 0);
                    }
                    if (double.IsNaN(_backAt)) _backAt = now;
                    if (f.ListShown && f.Read.Active && now - _backAt < AskWaitSeconds) return new BoardAction(false, false, 0);
                    Enter(BoardPhase.Off, now);
                    return default;
                }
            }
            return default;
        }

        /// <summary>
        /// Teaches the lock-step the frame's read. A read of another length is not the list being driven (the game's
        /// question reuses the list's cursor variables, and shows a few frames after its read does): while a pick is in
        /// flight (Driving, GameAsks) the lock-step ignores it. Off or on the board, with nothing in flight, it is a new
        /// list (the first read was a stray one, or the list changed) and is learned afresh.
        /// </summary>
        private void Learn(in NavMapRead read)
        {
            if (!read.Active) return;
            if (!_step.IsThisList(read) && (Phase == BoardPhase.Off || Phase == BoardPhase.Board)) _step.Reset();
            _step.Observe(read);
        }

        /// <summary>
        /// True when the drive should end: the list's cursor has not moved for <see cref="DriveStallSeconds"/>, or it has
        /// moved more than <see cref="MaxDriveMoves"/> rows without reaching the target. Only the list's own reads count.
        /// </summary>
        private bool DriveStalled(in NavMapRead read, double now)
        {
            if (_step.IsThisList(read))
            {
                if (read.Row != _driveRow)
                {
                    // The first read is where the drive starts, not a move: the stall clock runs from the pick.
                    if (_driveRow >= 0) { _driveMoves++; _movedAt = now; }
                    _driveRow = read.Row;
                }
                if (_driveMoves > MaxDriveMoves(read.LastRow)) return true;
            }
            return now - _movedAt > DriveStallSeconds;
        }

        private void Enter(BoardPhase phase, double now)
        {
            if (phase == Phase) return;
            Phase = phase;
            _phaseAt = now;
            _movedAt = now;
            _driveRow = -1;
            _driveMoves = 0;
            _askSeen = false;
            _backAt = double.NaN;
            _cancelPending = false;
            _jumping = _walk = false;
            if (phase == BoardPhase.Off) { _target = 0; _step.Reset(); }
        }
    }
}
