// FFXU (lane B463b round 2, airship-map-design): our airship screen (AirshipUiScreen) on the board's seam
// (IAirshipMapScreen). Wherever the board runs (every player's game, seam 4; self-tests with --airship-map-board) the
// board host runs this instead of the core's own view, in the look Settings › Interface › "Airship map" names
// (AirshipMapChoice: Glass, or Minimal = the readout take), or --airship-ui=<take> for a self-test (glass, readout;
// off keeps the core's view, as does the core's own self-test). It opens over the game's 3D map, lists the rows of the
// game's own list (ListReader, the game's whole list in one read), starts on the row the game's cursor is on, and
// hands the board the row the player flies to (PlaceConfirmed, an index into World.Places: one place per row). While
// the board drives the game's cursor to the pick the screen holds still on it (Locked); a refused pick un-chooses it.
// Back goes to the board's Cancel. The look switch (TakeSwitch) cross-fades to the other take on the same row and
// choice and keeps the pick in the settings (AirshipMapChoice.Set); a change in Settings switches it the same way. A
// flight (the game asked, the list went, the room changed) goes to the front of the recent destinations
// (AirshipUiFlightWatch). The screen is made once per list and shown again on the next open, so opening costs no
// layout build.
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
        // --airship-ui named the take (a self-test): a switch is shown but never kept in the settings
        private bool _takeFromArg;
        private AirshipUiScreen? _screen;
        private readonly byte[] _read = new byte[ListMax];
        private readonly int[] _ids = new int[ListMax];
        // the list the shown screen was built from (a new list builds a new screen)
        private readonly int[] _cachedIds = new int[ListMax];
        private int _count = -1;
        private bool _open, _locked;
        private Func<IAirshipMapScreen?>? _previous;
        // the take switched away from, fading out (destroyed once gone)
        private AirshipUiScreen? _leaving;
        private AirshipUiFlightWatch _watch;

        public bool IsOpen => _open;
        /// <summary>The take this screen draws (the player's pick, or --airship-ui).</summary>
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
            string? arg = GameSettings.Arg("airship-ui");
            if (!InstallTake(arg, AirshipMapBoardHost.InstallsAtStart, GameSettings.Flag("selftest-airship-map"),
                    AirshipMapChoice.Current, out var take)) return;
            var s = new GameObject("Airship UI board screen").AddComponent<AirshipUiBoardScreen>();
            s._take = take;
            s._takeFromArg = TryTake(arg, out _);
        }

        /// <summary>The take that draws <paramref name="look"/> (Minimal is the readout take; the game's list keeps the
        /// glass take ready in case Settings brings the board back).</summary>
        internal static AirshipUiTake TakeOf(AirshipMapChoiceKind look) =>
            look == AirshipMapChoiceKind.Minimal ? AirshipUiTake.Readout : AirshipUiTake.Glass;

        /// <summary>The setting that keeps <paramref name="take"/>.</summary>
        internal static AirshipMapChoiceKind LookOf(AirshipUiTake take) =>
            take == AirshipUiTake.Readout ? AirshipMapChoiceKind.Minimal : AirshipMapChoiceKind.Glass;

        /// <summary>
        /// Whether our screen runs on the board, and in which take: <paramref name="arg"/> (--airship-ui) names one, or
        /// "off" keeps the core's view; with no arg it runs wherever the board host is made (<paramref name="board"/>)
        /// in the look the settings name (<paramref name="look"/>), except under the core's own self-test
        /// (<paramref name="coreSelfTest"/>, which checks the core's view against the game).
        /// </summary>
        internal static bool InstallTake(string? arg, bool board, bool coreSelfTest, AirshipMapChoiceKind look,
            out AirshipUiTake take)
        {
            take = AirshipUiTake.Glass;
            if (string.Equals(arg?.Trim(), "off", StringComparison.OrdinalIgnoreCase)) return false;
            if (TryTake(arg, out take)) return true;
            take = TakeOf(look);
            return board && !coreSelfTest;
        }

        /// <summary>The take <paramref name="arg"/> names (glass, readout; any case), or false.</summary>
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
            AirshipMapChoice.Changed += OnChoiceChanged;
        }

        private void OnDestroy()
        {
            AirshipMapChoice.Changed -= OnChoiceChanged;
            if (Instance == this) Instance = null;
            if (AirshipMapScreens.Factory == Answer) AirshipMapScreens.Factory = _previous;
            AirshipMapSelection.Clear();
            if (_screen != null) Destroy(_screen.gameObject);
            if (_leaving != null) Destroy(_leaving.gameObject);
        }

        public bool OpenLive()
        {
            if (GameHost.Instance is { Started: true, Game: { } game }) AirshipUiCursorSound.Warm(game);
            int count = ReadList(ListReader, _read, _ids);
            // a new list, or a look picked in Settings while the screen was shut or busy, builds the screen afresh
            if (_screen == null || !SameList(count) || _screen.Take != _take)
            {
                if (_screen != null) Destroy(_screen.gameObject);
                _screen = Make(_take, count);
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
            PublishSelection();
            return true;
        }

        /// <summary>A screen in <paramref name="take"/> for the list read (<see cref="_ids"/>), made hidden.</summary>
        private AirshipUiScreen Make(AirshipUiTake take, int count)
        {
            var s = count > 0 ? AirshipUiScreen.Create(take, _ids, count) : AirshipUiScreen.Create(take);
            s.transform.SetParent(transform, false);
            s.ReadDevices = ReadDevices;
            s.ShowPointer = ShowPointer;
            s.Show(false, snap: true); // made hidden: the open fades it in
            s.Flown += OnFlown;
            s.BackedOut += OnBackedOut;
            s.TakeSwitch += OnTakeSwitch;
            return s;
        }

        /// <summary>The other look: made for the same list, on the same row with the same choice, faded in as the old
        /// one fades out (then destroyed); kept as the player's pick.</summary>
        internal void SwitchTake()
        {
            if (!_open || _screen == null || _locked) return;
            var old = _screen;
            var next = old.Take == AirshipUiTake.Glass ? AirshipUiTake.Readout : AirshipUiTake.Glass;
            Array.Copy(_cachedIds, _ids, Math.Max(0, _count));
            var s = Make(next, _count);
            s.Cursor.Place(old.Cursor.Index);
            if (old.Cursor.Chosen >= 0) s.Cursor.Confirm(old.Cursor.Chosen);
            // the same view: a place picked on the map stays where it was held, not glided to the middle
            s.SnapLike(old);
            old.Flown -= OnFlown;
            old.BackedOut -= OnBackedOut;
            old.TakeSwitch -= OnTakeSwitch;
            old.ReadDevices = false;
            old.Show(false);
            if (_leaving != null) Destroy(_leaving.gameObject);
            _leaving = old;
            s.Show(true);
            _screen = s;
            _take = next;
            // kept for next time (the settings' Changed comes back here and finds the take already shown)
            if (!_takeFromArg) AirshipMapChoice.Set(LookOf(next));
        }

        private void OnTakeSwitch() => SwitchTake();

        /// <summary>Settings › Interface › "Airship map" changed: an open screen cross-fades to that look; a closed one
        /// opens in it next time. "The game's list" leaves the screen as it is: the board lets the list go at its next
        /// open (an open board runs to its end).</summary>
        private void OnChoiceChanged(AirshipMapChoiceKind look)
        {
            if (_takeFromArg || look == AirshipMapChoiceKind.Game) return;
            _take = TakeOf(look);
            // open and free: cross-fade now; shut or mid-pick: the next open builds it (OpenLive)
            if (_open && _screen != null && !_locked && _screen.Take != _take) SwitchTake();
        }

        public bool SelectPlace(int index)
        {
            if (!_open || _locked || _screen == null || !_screen.SelectRow(index)) return false; // a place is a row (WorldOf)
            PublishSelection();
            return true;
        }

        public void Close()
        {
            _open = false;
            _locked = false;
            AirshipMapSelection.Clear();
            if (_screen == null) return;
            _screen.Locked = false;
            _screen.Show(false);
        }

        private void Update()
        {
            if (_leaving != null && _leaving.Gone)
            {
                Destroy(_leaving.gameObject);
                _leaving = null;
            }
            WatchFlight();
            if (!_open || _screen == null) return;
            PublishSelection();
            // While the board drives the game's cursor to the pick, the screen holds still on it; when the board takes
            // the list back without a question (the pick was refused, or the cursor stalled), the pick is let go.
            bool driving = AirshipMapBoardHost.Instance is { } host && host.Flow.Phase == BoardPhase.Driving;
            if (driving == _locked) return;
            _locked = driving;
            _screen.Locked = driving;
            if (!driving && _screen.Cursor.Chosen >= 0) _screen.Cursor.Back();
        }

        /// <summary>Lane B572: mods read the row under OUR cursor (ffxu.progress.navmap()), not the game's hidden list
        /// cursor the board holds still; a handful of int writes a frame.</summary>
        private void PublishSelection()
        {
            if (_screen == null) { AirshipMapSelection.Clear(); return; }
            int row = _screen.Cursor.Index;
            var rows = _screen.Rows;
            AirshipMapSelection.Publish(row, rows.Length, row >= 0 && row < rows.Length ? rows[row].DestId : 0,
                _screen.Cursor.Top, _screen.Cursor.Visible);
        }

        /// <summary>The board's phase and the room, each frame: a flight lands in the recent destinations.</summary>
        private void WatchFlight()
        {
            if (AirshipMapBoardHost.Instance is not { } host) return;
            int map = 0;
            if (GameHost.Instance is { Started: true } h && h.View.Current is { } s && !s.World.MapChange && !s.World.SceneLoading)
                map = s.World.Map;
            // the game's own question on screen: only a pick it asked about can become a flight
            bool asked = GameHost.Instance?.View.Current is { } cur && AirshipMapBoardHost.LayerShown(cur, AirshipMapBoardHost.AskLayer);
            int flown = _watch.Step(host.Flow.Phase, host.Flow.TargetDest, asked, map, Time.realtimeSinceStartupAsDouble);
            if (flown > 0)
            {
                AirshipUiPrefs.Record(flown);
                Debug.Log("ffx airship ui: flew to destination " + flown + " (recent destinations updated)");
            }
        }

        private void OnFlown(int row)
        {
            if (!_open || _screen == null) return;
            PlaceConfirmed?.Invoke(row);
            // The board took it (Driving): hold still from this frame, so a refusal on the drive's first tick is an
            // edge Update sees. Refused at once (still Board): let the pick go.
            bool driving = AirshipMapBoardHost.Instance is { } host && host.Flow.Phase == BoardPhase.Driving;
            if (driving) { _locked = true; _screen.Locked = true; }
            else if (_screen.Cursor.Chosen >= 0) _screen.Cursor.Back();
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
