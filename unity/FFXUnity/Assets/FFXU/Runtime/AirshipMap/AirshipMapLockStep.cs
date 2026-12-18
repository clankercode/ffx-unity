// FFXU (lane B463a, airship-world-map): the game lock-step (METHOD.md step 3). The NavMap event script on
// map 382 keeps its own list; the 3D screen never picks for it. It drives the script's list cursor with the
// same Up/Down scan-code taps the list already takes until the cursor's row holds the destination the
// player chose on the map, then hands Confirm to the game. Pure: the read (row, last row, destination id
// at the cursor) comes in, the tap to send goes out, so it is tested without a game.
#nullable enable
using System;

namespace FFXU.Runtime.AirshipMap
{
    /// <summary>One read of the NavMap list: the script's cursor row, its last row and the destination id at
    /// the cursor (1..26), as <c>ffxu_completion_navmap</c> hands them out.</summary>
    internal readonly struct NavMapRead
    {
        public readonly bool Active;
        public readonly int Row, LastRow, DestId;

        public NavMapRead(bool active, int row, int lastRow, int destId)
        {
            Active = active; Row = row; LastRow = lastRow; DestId = destId;
        }

        /// <summary>Byte size of the record (B400's <c>ffxu_completion_navmap</c>, <c>FfxGame.CompletionNavMapBytes</c>).</summary>
        public const int RecordBytes = 20;

        /// <summary>
        /// The read from B400's record: u32 active @0, i32 row @4 (the script's v7), i32 last row @8 (v16), i32 destination
        /// id @12 (v18[row], 1..26), i32 map @16 (not used here). A shut NavMap, a short record or values out of their range
        /// give no read (default: inactive, no row), so the lock-step never learns a row from it.
        /// </summary>
        public static NavMapRead Parse(byte[]? record)
        {
            if (record == null || record.Length < RecordBytes || BitConverter.ToUInt32(record, 0) == 0) return default;
            int row = BitConverter.ToInt32(record, 4), last = BitConverter.ToInt32(record, 8);
            int dest = BitConverter.ToInt32(record, 12);
            if (row < 0 || last < 0 || row > last || dest < 1 || dest > NavMapDestinations.Count) return default;
            return new NavMapRead(true, row, last, dest);
        }
    }

    /// <summary>What the lock-step is doing for the current target.</summary>
    internal enum NavMapStepState
    {
        /// <summary>No list to drive (the script is not on its list, or nothing was asked).</summary>
        Idle,
        /// <summary>Taps are on their way toward the target's row.</summary>
        Moving,
        /// <summary>The cursor's row holds the target destination: the game's selection is the map's.</summary>
        OnTarget,
        /// <summary>Every row was seen and none holds the target (a locked place): never confirm.</summary>
        NotInList,
    }

    /// <summary>
    /// Turns "the player chose destination D" into the game's own list taps. It learns which destination each
    /// row holds from the reads (the script fills its list per save, so rows are never assumed), sends one tap
    /// at a time and waits for the cursor to move (or <see cref="RetapSeconds"/>) before the next, so a slow
    /// frame can never make it overshoot. Rows never seen are explored down, then up; it never relies on the
    /// list wrapping.
    /// The list's length is fixed by the first read after <see cref="Reset"/>: a read of another length is not this
    /// list (the game's Yes/No question reuses the cursor variables: row 0..1 of last row 1, live-chain-7), so it
    /// neither teaches nor moves the lock-step. Only a Reset starts another list.
    /// </summary>
    internal sealed class NavMapLockStep
    {
        public const int UpScan = 0xc8;
        public const int DownScan = 0xd0;
        /// <summary>A tap whose row change has not shown after this long is sent again.</summary>
        public const double RetapSeconds = 0.6;
        private const int MaxRows = 64;

        private readonly int[] _destOfRow = new int[MaxRows];
        private int _lastRow = -1;
        private int _pendingFromRow = -1;
        private double _pendingAt;

        public NavMapLockStep() => Reset();

        /// <summary>Forgets the learned rows and the list's length (a new list: the game left its list, or the board saw
        /// the list's read of another length with no pick in flight).</summary>
        public void Reset()
        {
            Array.Fill(_destOfRow, 0);
            _lastRow = -1;
            _pendingFromRow = -1;
        }

        /// <summary>The row known to hold <paramref name="destId"/>, or -1.</summary>
        public int RowOf(int destId)
        {
            if (destId <= 0) return -1;
            for (int r = 0; r <= _lastRow && r < MaxRows; r++)
                if (_destOfRow[r] == destId) return r;
            return -1;
        }

        /// <summary>The destination last seen on <paramref name="row"/>, or 0 when never seen.</summary>
        public int DestOf(int row) => (uint)row < MaxRows && row <= _lastRow ? _destOfRow[row] : 0;

        /// <summary>True once every row of the list has been read.</summary>
        public bool AllRowsSeen
        {
            get
            {
                if (_lastRow < 0) return false;
                for (int r = 0; r <= _lastRow && r < MaxRows; r++) if (_destOfRow[r] == 0) return false;
                return true;
            }
        }

        /// <summary>True when <paramref name="read"/> is of the list being learned (any active read before the first).</summary>
        public bool IsThisList(in NavMapRead read) => read.Active && (_lastRow < 0 || read.LastRow == _lastRow);

        /// <summary>Records what the read shows (the row's destination; the list's length on the first read).</summary>
        public void Observe(in NavMapRead read)
        {
            if (!read.Active || read.Row < 0 || read.LastRow < 0 || read.Row > read.LastRow) return;
            // Another length is not this list (the game's question): nothing to learn from it. A new list comes by Reset.
            if (!IsThisList(read)) return;
            if (_lastRow < 0) _lastRow = Math.Min(read.LastRow, MaxRows - 1);
            if (read.Row < MaxRows) _destOfRow[read.Row] = read.DestId;
            if (_pendingFromRow >= 0 && read.Row != _pendingFromRow) _pendingFromRow = -1;
        }

        /// <summary>
        /// Lane B463b (airship-map-design): learns every row at once from the game's whole list (<paramref name="ids"/>,
        /// <paramref name="count"/> rows in the list's order, as <c>ffxu_completion_navmap_list</c> hands them out), so a
        /// drive goes straight to its row and a place the list lacks is <see cref="NavMapStepState.NotInList"/> without
        /// a tap. Taught only when the list agrees with <paramref name="read"/> (the same length, and the cursor's row
        /// holds the read's destination) and is the list being learned; anything else teaches nothing. Returns whether
        /// it taught.
        /// </summary>
        public bool Teach(in NavMapRead read, byte[]? ids, int count)
        {
            if (ids == null || count <= 0 || count > ids.Length || count > MaxRows) return false;
            if (!read.Active || read.LastRow != count - 1 || (uint)read.Row >= (uint)count || ids[read.Row] != read.DestId)
                return false;
            if (!IsThisList(read)) return false;
            for (int r = 0; r < count; r++)
                if (ids[r] < 1 || ids[r] > NavMapDestinations.Count) return false;
            _lastRow = count - 1;
            for (int r = 0; r < count; r++) _destOfRow[r] = ids[r];
            return true;
        }

        /// <summary>
        /// The state for <paramref name="targetDest"/> after <see cref="Observe"/> of the same read, and the scan
        /// code to tap now (0 for none). Call once per frame; send the tap only when it is not 0.
        /// <paramref name="keysFree"/> says the input takes an Up/Down tap now (no tap of either queued, held or in its
        /// release gap): while it is false no tap is asked for and no retap wait starts, so the next row's tap goes
        /// the frame the keys are free (live-chain-8: a tap asked for while the last was still held was refused, and the
        /// retap wait made every row cost <see cref="RetapSeconds"/>).
        /// </summary>
        public NavMapStepState Step(in NavMapRead read, int targetDest, double now, out int tapScan, bool keysFree = true)
        {
            tapScan = 0;
            if (!read.Active || targetDest <= 0 || read.LastRow < 0) return NavMapStepState.Idle;
            // Not this list's read (the question's cursor, whose row 0 names the list's first destination): never on
            // target, never a tap.
            if (!IsThisList(read)) return NavMapStepState.Idle;
            if (read.DestId == targetDest) { _pendingFromRow = -1; return NavMapStepState.OnTarget; }

            int targetRow = RowOf(targetDest);
            if (targetRow < 0 && AllRowsSeen) return NavMapStepState.NotInList;

            // One tap in flight at a time: wait for the cursor to leave the row it was sent from.
            if (_pendingFromRow == read.Row && now - _pendingAt < RetapSeconds) return NavMapStepState.Moving;
            // The input would refuse a tap now: ask for none, so no retap wait starts for a tap that never went.
            if (!keysFree) return NavMapStepState.Moving;

            int dir;
            if (targetRow >= 0) dir = targetRow > read.Row ? 1 : -1;
            else dir = FirstUnseenBelow(read.Row) >= 0 ? 1 : -1; // explore: down first, then up
            if (dir > 0 && read.Row >= read.LastRow) dir = -1;
            if (dir < 0 && read.Row <= 0) dir = 1;

            tapScan = dir > 0 ? DownScan : UpScan;
            _pendingFromRow = read.Row;
            _pendingAt = now;
            return NavMapStepState.Moving;
        }

        private int FirstUnseenBelow(int row)
        {
            for (int r = row + 1; r <= _lastRow && r < MaxRows; r++) if (_destOfRow[r] == 0) return r;
            return -1;
        }
    }
}
