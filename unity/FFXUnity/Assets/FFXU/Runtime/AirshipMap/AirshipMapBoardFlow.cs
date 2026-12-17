// FFXU (lane B463a, airship-world-map): when the 3D map stands in for the game's destination list on map 382
// (METHOD.md step 3). Pure: the frame's facts (room, the game's list and confirm layers, the NavMap read) come
// in; what to show, whether to hold the player's input from the game, and the one scan-code tap to send go out.
// The game keeps its script: the board only moves the game's own list cursor (NavMapLockStep) and taps Confirm;
// the game then asks its own "travel here?" question (L29), which the player answers with their own input.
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
        /// <summary>A place was picked: the game's cursor is being tapped to its row.</summary>
        Driving,
        /// <summary>Confirm was tapped on the row: the game's own question is up; the player answers it.</summary>
        GameAsks,
    }

    /// <summary>One frame's facts for <see cref="NavMapBoardFlow.Tick"/>.</summary>
    internal readonly struct BoardFacts
    {
        public readonly bool OnNavMap, ListShown, AskShown;
        public readonly NavMapRead Read;

        public BoardFacts(bool onNavMap, bool listShown, bool askShown, NavMapRead read)
        {
            OnNavMap = onNavMap; ListShown = listShown; AskShown = askShown; Read = read;
        }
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

        public BoardAction(bool showBoard, bool holdInput, int tapScan)
        {
            ShowBoard = showBoard; HoldInput = holdInput; TapScan = tapScan;
        }
    }

    /// <summary>
    /// The board's state machine. Call <see cref="Tick"/> once a frame; <see cref="Choose"/> when the player confirms a
    /// found place, <see cref="Cancel"/> when they back out. The game only ever gets Up/Down/Confirm/Cancel taps, the
    /// same ones its list takes, so the selection it acts on is its own list's.
    /// </summary>
    internal sealed class NavMapBoardFlow
    {
        public const int ConfirmScan = 0x1c;
        public const int CancelScan = 0x2d;
        /// <summary>The game's question must show this soon after Confirm, else the tap was lost: back to the board.</summary>
        public const double AskWaitSeconds = 2.5;
        /// <summary>Driving gives up (back to the board) when the cursor has not reached the row by then.</summary>
        public const double DriveLimitSeconds = 8.0;

        private readonly NavMapLockStep _step = new NavMapLockStep();
        private int _target;
        private bool _cancelPending, _askSeen;
        private double _phaseAt;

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

        /// <summary>The player backed out of the board: the game gets one Cancel and leaves its list.</summary>
        public void Cancel()
        {
            if (Phase == BoardPhase.Board) _cancelPending = true;
        }

        public BoardAction Tick(in BoardFacts f, double now)
        {
            _step.Observe(f.Read);
            if (!f.OnNavMap) { Enter(BoardPhase.Off, now); return default; }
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
                    var state = _step.Step(f.Read, _target, now, out int tap);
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
                    if (now - _phaseAt > DriveLimitSeconds)
                    {
                        LastRefusal = "the game's cursor did not reach destination " + _target;
                        _target = 0;
                        Enter(BoardPhase.Board, now);
                        return new BoardAction(true, true, 0);
                    }
                    return new BoardAction(true, true, tap);
                }

                case BoardPhase.GameAsks:
                    if (f.AskShown) { _askSeen = true; return new BoardAction(false, false, 0); }
                    if (!_askSeen && now - _phaseAt < AskWaitSeconds) return new BoardAction(false, false, 0);
                    // The question went away (the player said No) or never came (the tap was lost): the list again.
                    if (!_askSeen) LastRefusal = "the game did not ask after Confirm";
                    _target = 0;
                    if (f.ListShown && f.Read.Active) { Enter(BoardPhase.Board, now); return new BoardAction(true, true, 0); }
                    Enter(BoardPhase.Off, now);
                    return default;
            }
            return default;
        }

        private void Enter(BoardPhase phase, double now)
        {
            if (phase == Phase) return;
            Phase = phase;
            _phaseAt = now;
            _askSeen = false;
            _cancelPending = false;
            if (phase == BoardPhase.Off) { _target = 0; _step.Reset(); }
        }
    }
}
