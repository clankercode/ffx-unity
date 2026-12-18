// FFXU (lane B463b round 2, airship-map-design): our airship screen (AirshipUiScreen) on the board's seam
// (IAirshipMapScreen). With --airship-ui=<take> (glass, console, readout) the board host runs this instead of the core's
// own view: it opens over the game's 3D map in that take's look, lists the rows of the game's own list (ListReader, the
// game's whole list in one read), starts on the row the game's cursor is on, and hands the board the row the player
// flies to (PlaceConfirmed, an index into World.Places: one place per row). While the board drives the game's cursor
// to the pick the screen holds still on it (Locked); a refused pick un-chooses it. Back goes to the board's Cancel.
// The screen is made once per list and shown again on the next open, so opening costs no layout build.
#nullable enable
using System;
using FFXU.Runtime.AirshipMap;
using UnityEngine;

namespace FFXU.Runtime.AirshipMapLooks
{
    [DefaultExecutionOrder(1126)]
    internal sealed class AirshipUiBoardScreen : MonoBehaviour, IAirshipMapScreen
    {
        /// <summary>The longest list the game shows (its script lists at most 25 ids).</summary>
        internal const int ListMax = 64;

        /// <summary>
        /// Reads the game's own list into the buffer (destination ids in the list's order) and answers how many; 0 for
        /// none (no game, the list shut, or a native library without the read). By default the board host's read
        /// (<see cref="AirshipMapBoardHost.NavMapListReader"/>, asked at open so a test's swap there reaches us too).
        /// Null, or a read of 0: every destination is listed, and the board refuses any the game's list lacks.
        /// </summary>
        internal static Func<byte[], int>? ListReader = HostList;

        private static int HostList(byte[] ids) => AirshipMapBoardHost.NavMapListReader?.Invoke(ids) ?? 0;

        internal static AirshipUiBoardScreen? Instance { get; private set; }

        // made once: the board host asks the factory every frame, so the answer must not allocate
        private static readonly Func<IAirshipMapScreen?> Answer = () => Instance;

        private AirshipUiTake _take;
        private AirshipUiScreen? _screen;
        private readonly byte[] _read = new byte[ListMax];
        private readonly int[] _ids = new int[ListMax];
        // the list the shown screen was built from (a new list builds a new screen)
        private readonly int[] _cachedIds = new int[ListMax];
        private int _count = -1;
        private bool _open, _locked;
        private Func<IAirshipMapScreen?>? _previous;

        public bool IsOpen => _open;
        /// <summary>The take this screen draws (--airship-ui).</summary>
        internal AirshipUiTake Take => _take;
        public AirshipMapWorld? World { get; private set; }
        public event Action<int>? PlaceConfirmed;
        public Action? CancelRequested { get; set; }

        /// <summary>The screen shown (null until the first open). Self-tests drive it.</summary>
        internal AirshipUiScreen? Screen => _screen;

        /// <summary>The screen reads the keyboard, pad and mouse (false: a self-test drives it), and draws a pointer
        /// mark where the self-test points (the system cursor is not in a capture). Set before the first open.</summary>
        internal bool ReadDevices = true, ShowPointer;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (!TryTake(GameSettings.Arg("airship-ui"), out var take)) return;
            var s = new GameObject("Airship UI board screen").AddComponent<AirshipUiBoardScreen>();
            s._take = take;
        }

        /// <summary>The take <paramref name="arg"/> names (glass, console, readout; any case), or false.</summary>
        internal static bool TryTake(string? arg, out AirshipUiTake take)
        {
            take = default;
            if (string.IsNullOrWhiteSpace(arg)) return false;
            foreach (AirshipUiTake t in Enum.GetValues(typeof(AirshipUiTake)))
                if (string.Equals(arg!.Trim(), AirshipUiSelfTest.Name(t), StringComparison.OrdinalIgnoreCase)) { take = t; return true; }
            return false;
        }

        private void Awake()
        {
            Instance = this;
            _previous = AirshipMapScreens.Factory;
            AirshipMapScreens.Factory = Answer;
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
            if (AirshipMapScreens.Factory == Answer) AirshipMapScreens.Factory = _previous;
            if (_screen != null) Destroy(_screen.gameObject);
        }

        public bool OpenLive()
        {
            int count = ReadList(ListReader, _read, _ids);
            if (_screen == null || !SameList(count))
            {
                if (_screen != null) Destroy(_screen.gameObject);
                _screen = count > 0
                    ? AirshipUiScreen.Create(_take, _ids, count)
                    : AirshipUiScreen.Create(_take);
                _screen.transform.SetParent(transform, false);
                _screen.ReadDevices = ReadDevices;
                _screen.ShowPointer = ShowPointer;
                _screen.Show(false, snap: true); // made hidden: the open below fades it in
                _screen.Flown += OnFlown;
                _screen.BackedOut += OnBackedOut;
                _count = count;
                Array.Copy(_ids, _cachedIds, Math.Max(0, count));
                World = WorldOf(_screen.Rows);
            }
            if (_screen.Rows.Length == 0) return false;
            _locked = false;
            _screen.Locked = false;
            var read = AirshipMapBoardHost.NavMapReader?.Invoke() ?? default;
            int row = read.Active ? RowOfDest(_screen.Rows, read.DestId) : -1;
            _screen.Cursor.Place(row >= 0 ? row : 0);
            _screen.SnapToCursor();
            _screen.Show(true);
            _open = true;
            return true;
        }

        public void Close()
        {
            _open = false;
            _locked = false;
            if (_screen == null) return;
            _screen.Locked = false;
            _screen.Show(false);
        }

        private void Update()
        {
            if (!_open || _screen == null) return;
            // While the board drives the game's cursor to the pick, the screen holds still on it; when the board takes
            // the list back without a question (the pick was refused, or the cursor stalled), the pick is let go.
            bool driving = AirshipMapBoardHost.Instance is { } host && host.Flow.Phase == BoardPhase.Driving;
            if (driving == _locked) return;
            _locked = driving;
            _screen.Locked = driving;
            if (!driving && _screen.Cursor.Chosen >= 0) _screen.Cursor.Back();
        }

        private void OnFlown(int row)
        {
            if (!_open) return;
            PlaceConfirmed?.Invoke(row);
        }

        private void OnBackedOut()
        {
            if (!_open) return;
            if (CancelRequested != null) CancelRequested();
            else Close();
        }

        private bool SameList(int count)
        {
            if (count != _count) return false;
            for (int i = 0; i < count; i++) if (_ids[i] != _cachedIds[i]) return false;
            return true;
        }

        /// <summary>
        /// The game's list through <paramref name="reader"/> into <paramref name="ids"/> (as ints): how many rows, 0 when
        /// there is no reader, it read nothing, or the count is out of range. Ids are passed on as read; the model skips
        /// ids that name no destination.
        /// </summary>
        internal static int ReadList(Func<byte[], int>? reader, byte[] buffer, int[] ids)
        {
            if (reader == null) return 0;
            Array.Clear(buffer, 0, buffer.Length);
            int n = reader(buffer);
            if (n <= 0 || n > buffer.Length || n > ids.Length) return 0;
            for (int i = 0; i < n; i++) ids[i] = buffer[i];
            return n;
        }

        /// <summary>The row whose destination is <paramref name="dest"/>, or -1.</summary>
        internal static int RowOfDest(AirshipUiRow[] rows, int dest)
        {
            if (dest <= 0) return -1;
            for (int i = 0; i < rows.Length; i++) if (rows[i].DestId == dest) return i;
            return -1;
        }

        /// <summary>The board's world: one place per row, in the list's order, each carrying the row's destination id
        /// (the board's PlaceConfirmed index is the row).</summary>
        internal static AirshipMapWorld WorldOf(AirshipUiRow[] rows)
        {
            var places = new AirshipMapPlace[rows.Length];
            for (int i = 0; i < rows.Length; i++)
            {
                var r = rows[i];
                int bit = NavMapDestinations.BitOf(r.DestId);
                places[i] = new AirshipMapPlace
                {
                    Id = "dest" + r.DestId,
                    Name = r.Name,
                    Uv = r.Uv,
                    Found = true,
                    Row = i,
                    Bit = bit,
                    DestId = r.DestId,
                };
            }
            return new AirshipMapWorld { Places = places, FromGame = true };
        }
    }
}
