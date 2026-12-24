// FFXU (lane B463a, airship-world-map): the live host of the 3D board on the airship's NavMap (map 382, METHOD.md
// step 3). Each frame it gathers the facts (room, the game's list layers 10-12, its travel question L29, the NavMap
// read), runs NavMapBoardFlow, and carries out its action: open/close the board's screen, hold the player's input
// from the game (GameHost.Capture) and claim Esc while the board is up, and make the selection in the game's list
// (GameMenuJump) or send the one tap the flow asks for.
// The NavMap read comes through NavMapReader, by default ReadGame: B400's one native read (FfxGame.CompletionNavMap,
// ffxu_completion_navmap) parsed by NavMapRead.Parse. No game, a shut NavMap or an older native library read inactive,
// and then the board never shows, so the game's own list stays exactly as it is.
// Lane B463b (airship-map-design): the screen is an IAirshipMapScreen (AirshipMapScreens.Factory's, else the core's
// AirshipMapView), linked by BoardScreenLink; and while the flow is not Off the game's own 2D overlay and its HELP line
// are held hidden through the core's seams (MapLayers.SetUiOverlayHidden, MessageView.HideMessageWindow).
// Seam 4: the host runs in every player's game (Settings › Interface › "Airship map" picks the game's list or the
// board's look, AirshipMapChoice); self-ending runs keep the game's list unless asked (--airship-map-board).
#nullable enable
using System;
using FFXU.Api;
using FFXU.Interop;
using FFXU.Runtime.UI;
using UnityEngine;

namespace FFXU.Runtime.AirshipMap
{
    [DefaultExecutionOrder(1125)]
    internal sealed class AirshipMapBoardHost : MonoBehaviour
    {
        /// <summary>The game's list rows (layers 10..12) and its travel question (layer 29), map 382.</summary>
        internal const int ListLayerFirst = 10, ListLayerLast = 12, AskLayer = 29;
        /// <summary>
        /// The game's HELP line on the NavMap: message window 1. The script (hiku2100) opens only its help texts in
        /// it; its question's text is windows 0 and 2, which stay the game's while it asks.
        /// </summary>
        internal const int HelpWindow = 1;

        /// <summary>
        /// The NavMap read (cursor row, last row, destination id under the cursor): <see cref="ReadGame"/> unless a test
        /// swaps it; a null reader means the board never shows.
        /// </summary>
        internal static Func<NavMapRead>? NavMapReader = ReadGame;

        private static readonly byte[] NavRecord = new byte[NavMapRead.RecordBytes];

        /// <summary>
        /// Lane B463b (airship-map-design): the game's whole NavMap list into the buffer, its row count back (0: none):
        /// <see cref="ReadGameList"/> unless a test swaps it; null means the lock-step learns row by row.
        /// </summary>
        internal static Func<byte[], int>? NavMapListReader = ReadGameList;

        /// <summary>The longest list the board reads (the script lists at most 25 rows).</summary>
        internal const int ListMax = 64;
        private static readonly byte[] ListBuffer = new byte[ListMax];

        /// <summary>
        /// Lane B463b: the game's whole NavMap list (destination ids in the list's order) into <paramref name="ids"/>,
        /// its row count back. 0 without a started game, off the list, or on a native library without
        /// <c>ffxu_completion_navmap_list</c>. One native call, no allocation.
        /// </summary>
        internal static int ReadGameList(byte[] ids)
        {
            if (GameHost.Instance is not { Started: true, Game: { } game }) return 0;
            return game.CompletionNavMapList(ids);
        }

        /// <summary>
        /// B400's NavMap record from the running game, parsed (one native call, the one buffer reused: no allocation per
        /// frame). Inactive without a started game, while the NavMap is shut, or on a native library without the export.
        /// </summary>
        internal static NavMapRead ReadGame()
        {
            if (GameHost.Instance is not { Started: true, Game: { } game }) return default;
            Array.Clear(NavRecord, 0, NavRecord.Length);
            return game.CompletionNavMap(NavRecord) ? NavMapRead.Parse(NavRecord) : default;
        }

        internal static AirshipMapBoardHost? Instance { get; private set; }

        private readonly NavMapBoardFlow _flow = new NavMapBoardFlow();
        /// <summary>Lane menu-instant-select: the pick, made in the game's list in one step.</summary>
        private readonly GameMenuJump _jump = new GameMenuJump();
        /// <summary>Made in Awake: a field initialiser cannot take the flow.</summary>
        private BoardScreenLink _link = null!;
        private bool _holding;
        private Func<bool>? _previousClaim, _claim;
        private BoardPhase _uiHeldFor = BoardPhase.Off;

        internal NavMapBoardFlow Flow => _flow;

        /// <summary>
        /// Lane B463b (seam 4): whether the host is made at start: for a player always (Settings › Interface › "Airship
        /// map" then decides at each open, <see cref="AirshipMapChoice.BoardWanted"/>); a self-ending run only with
        /// <c>--airship-map-board</c> or <c>--airship-map=glass|minimal</c>; never with <c>--airship-map=game</c>.
        /// </summary>
        internal static bool InstallsAtStart => AirshipMapChoice.HostInstalls(AirshipMapChoice.RunArg, AirshipMapChoice.RunBoardFlag,
            Boot.IsSelfEnding(Environment.GetCommandLineArgs()));

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (InstallsAtStart)
                new GameObject("Airship map board").AddComponent<AirshipMapBoardHost>();
        }

        /// <summary>Lane B463b (seam 4): the board takes the game's list (the setting, unless the command line pins it).
        /// Read only while the flow is Off: a change in Settings applies at the next open, never under an open board.</summary>
        private static bool Wanted() => AirshipMapChoice.BoardWanted(AirshipMapChoice.RunArg, AirshipMapChoice.RunBoardFlag,
            UserSettings.Current.AirshipMapScreen, AirshipMapScreens.Factory?.Invoke() != null);

        private void Awake()
        {
            Instance = this;
            _link = new BoardScreenLink(_flow);
            _previousClaim = PcMenuRouting.EscapeClaimed;
            _claim = () => _flow.Phase == BoardPhase.Board || _flow.Phase == BoardPhase.Driving
                || _previousClaim?.Invoke() == true;
            PcMenuRouting.EscapeClaimed = _claim;
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
            Hold(false);
            HoldGameUi(BoardPhase.Off);
            _link?.Unbind();
            if (PcMenuRouting.EscapeClaimed == _claim) PcMenuRouting.EscapeClaimed = _previousClaim;
        }

        /// <summary>
        /// The input takes an Up/Down tap now: neither key has a synthetic tap queued, held, in its release gap or
        /// wall-timed (<see cref="GameInput.IsScanTapBusy(int, double)"/>), so TapUpdatesIfIdle would queue it. One tap in
        /// flight at a time, whichever way it went (live-chain-8: taps asked for while the last was held were refused).
        /// </summary>
        internal static bool KeysFree(GameInput input, double now) =>
            !input.IsScanTapBusy(NavMapLockStep.UpScan, now) && !input.IsScanTapBusy(NavMapLockStep.DownScan, now);

        /// <summary>One frame's facts from the snapshot, the reader and the input's Up/Down state (pure: the tests feed
        /// them). Lane B463b: with a <paramref name="listReader"/>, the game's whole list too, on the frames the cursor
        /// read is used (the host passes one only until the lock-step knows every row).</summary>
        internal static BoardFacts FactsOf(Snapshot? s, Func<NavMapRead>? reader, bool keysFree = true,
            Func<byte[], int>? listReader = null)
        {
            if (s == null || s.World.Map != AirshipMapData.NavMapRoom || s.World.MapChange || s.World.SceneLoading)
                return default;
            bool list = false;
            for (int id = ListLayerFirst; id <= ListLayerLast && !list; id++) list = LayerShown(s, id);
            bool ask = LayerShown(s, AskLayer);
            // While the game asks, the script's cursor variables hold its two answers (row 0..1), not the list: that read
            // would name the list's first row and make the lock-step forget every row it learned. No read then. With
            // the list shut no read can be used either, so the native call is not made on those frames (on map 382 the
            // host otherwise reads every frame for the whole time the NavMap is up).
            NavMapRead read = reader != null && list && !ask ? reader() : default;
            if (!read.Active || listReader == null) return new BoardFacts(true, list, ask, read, keysFree);
            int rows = listReader(ListBuffer);
            return new BoardFacts(true, list, ask, read, keysFree, ListBuffer, Math.Min(Math.Max(rows, 0), ListMax));
        }

        internal static bool LayerShown(Snapshot s, int id)
        {
            if (!s.Layers.Valid) return false;
            foreach (var e in s.Layers.Entries)
                if (e.Scene == s.Layers.Scene && e.Id == id && e.Shown) return true;
            return false;
        }

        /// <summary>
        /// Lane B463b: the screen the board runs: the design lane's (<see cref="AirshipMapScreens.Factory"/>), else
        /// the core's own view. Null: none, or one whose Unity object is gone (an interface reference does not see
        /// Unity's null).
        /// </summary>
        internal static IAirshipMapScreen? Screen()
        {
            var screen = AirshipMapScreens.Factory?.Invoke() ?? AirshipMapView.Instance;
            return screen is UnityEngine.Object { } unity && unity == null ? null : screen;
        }

        /// <summary>
        /// Lane B463b: whether overlay layer <paramref name="layerId"/> stays on while the flow is in
        /// <paramref name="phase"/> and the host holds the game's overlay hidden: none in Board and Driving (the 3D map
        /// stands for the game's whole screen), in GameAsks the game's own question, so it shows on the bare map without
        /// the old sidebar. Off holds nothing and keeps none.
        /// </summary>
        internal static bool KeepsOverlayLayer(BoardPhase phase, int layerId) =>
            phase == BoardPhase.GameAsks && layerId == AskLayer;

        private static readonly Predicate<int> AskLayerKeep = KeepsAskLayer;
        private static bool KeepsAskLayer(int layerId) => KeepsOverlayLayer(BoardPhase.GameAsks, layerId);

        /// <summary>
        /// Lane B463b: the keep given <see cref="MapLayers.SetUiOverlayHidden"/> with the host's hold in
        /// <paramref name="phase"/>: null (nothing kept) unless a layer stays (<see cref="KeepsOverlayLayer"/>). One
        /// cached predicate, not a delegate per hold.
        /// </summary>
        internal static Predicate<int>? OverlayKeepFor(BoardPhase phase) =>
            phase == BoardPhase.GameAsks ? AskLayerKeep : null;

        /// <summary>
        /// Lane B463b: whether the host holds the game's own screen (its 2D overlay and its HELP line) while the flow
        /// is in <paramref name="phase"/>: in every phase but Off.
        /// </summary>
        internal static bool HoldsGameUi(BoardPhase phase) => phase != BoardPhase.Off;

        /// <summary>
        /// The log's word for the game's own screen while the flow is in <paramref name="phase"/> (lane B463b).
        /// </summary>
        private static string OverlayState(BoardPhase phase) =>
            phase == BoardPhase.Off ? "game" : OverlayKeepFor(phase) == null ? "hidden" : "hidden,keep=" + AskLayer;

        private void Update()
        {
            // No started game: the flow cannot tick, and nothing of the game's screen may stay held (cutscene
            // dialogue opens on window 1 in 34 rooms), so the holds are let go.
            if (GameHost.Instance is not { Started: true } host) { HoldGameUi(BoardPhase.Off); return; }
            double now = Time.realtimeSinceStartupAsDouble;
            // seam 4: with "Airship map" on the game's own list the board sees no list, so it stays Off (one that is up
            // runs to its end first)
            BoardFacts facts = _flow.Phase != BoardPhase.Off || Wanted()
                ? FactsOf(host.View.Current, NavMapReader, KeysFree(host.Input, now),
                    _flow.LockStep.AllRowsSeen ? null : NavMapListReader).With(_jump.Poll(host.Game))
                : default;
            BoardPhase was = _flow.Phase;
            BoardAction a = _flow.Tick(facts, now);
            if (facts.Jump == MenuJumpState.Refused)
                Debug.Log("ffx airship-map board: the game did not take the selection (" + _jump.Why + "): the keys walk there");
            if (a.TriggerRow >= 0) _jump.Trigger(host.Game, GameMenuKind.AirshipList, a.TriggerRow);

            _link.Step(Screen(), a);
            HoldGameUi(_flow.Phase);
            Hold(a.HoldInput);
            // The question comes up within a frame or two of the pick, sooner than the key, button or click that made it is
            // let go: held on, that press would be the question's answer.
            if (was == BoardPhase.Driving && _flow.Phase == BoardPhase.GameAsks) GameInput.BlockHeldInput();
            // The flow asks for an Up/Down tap only when KeysFree said the input takes it, so this queues it (a refusal
            // now would mean the keys turned busy within the frame: the lock-step's retap window covers that).
            if (a.TapScan == NavMapLockStep.UpScan || a.TapScan == NavMapLockStep.DownScan)
                host.TapUpdatesIfIdle(a.TapScan, 2, quiet: true); // no cursor sound at all: every tap here is quiet, and 0x47 is one (cursor_sound.rs)
            else if (a.TapScan != 0)
                host.TapUpdates(a.TapScan, 2);
            if (_flow.LastRefusal.Length > 0 && _lastLogged != _flow.LastRefusal)
            {
                _lastLogged = _flow.LastRefusal;
                Debug.Log("ffx airship-map board: " + _lastLogged);
            }
            if (facts.ListShown != _listLogged || _flow.Phase != _phaseLogged)
            {
                _listLogged = facts.ListShown;
                _phaseLogged = _flow.Phase;
                Debug.Log("ffx airship-map board: list=" + (facts.ListShown ? "shown" : "hidden") + " phase=" + _flow.Phase
                    + " reader=" + (NavMapReader != null ? "wired" : "none") + " active=" + facts.Read.Active
                    + " row=" + facts.Read.Row + " last=" + facts.Read.LastRow + " overlay=" + OverlayState(_flow.Phase));
            }
        }

        /// <summary>
        /// Lane menu-instant-select (mod API 67): while the board stands for the game's list, the list's cursor is the one
        /// on our screen, as <c>ffxu.progress.navmap()</c> has it (<see cref="AirshipMapSelection"/>), and the rows shown are
        /// our list's, the cursor's always among them; while a pick is on its way no other can be made.
        /// </summary>
        internal static void OverlayMenu(NavMapBoardFlow flow, ref GameMenuState menu)
        {
            if (menu.Kind != GameMenuKind.AirshipList || flow.Phase is not (BoardPhase.Board or BoardPhase.Driving)) return;
            int row = AirshipMapSelection.Active ? flow.LockStep.RowOf(AirshipMapSelection.DestId) : -1;
            if (row >= 0)
            {
                menu.Row = row;
                if (AirshipMapSelection.Visible > 0)
                {
                    menu.Top = AirshipMapSelection.Top;
                    menu.Visible = AirshipMapSelection.Visible;
                }
                // our list's wheel scrolls it off its cursor, which the game's never does: then the nearest window that
                // shows the entry
                menu.Visible = Math.Clamp(menu.Visible, 1, Math.Max(1, menu.Count));
                menu.Top = Math.Clamp(Math.Clamp(menu.Top, row - menu.Visible + 1, row), 0, Math.Max(0, menu.Count - menu.Visible));
            }
            menu.Selectable = menu.Triggerable = flow.Phase == BoardPhase.Board;
        }

        /// <summary>
        /// The board's half of a mod's selection: our screen's cursor on <paramref name="row"/> of the game's list, and with
        /// <paramref name="trigger"/> the pick a player makes there. Null when done, else why not.
        /// </summary>
        internal static string? SelectMenuRow(NavMapBoardFlow flow, IAirshipMapScreen? screen, int row, bool trigger)
        {
            const string busy = "the airship's list is busy";
            int dest = flow.LockStep.DestOf(row);
            if (flow.Phase != BoardPhase.Board || dest <= 0 || screen?.World is not { } world) return busy;
            int place = Array.FindIndex(world.Places, p => p.DestId == dest);
            if (place < 0 || !screen.SelectPlace(place)) return busy;
            return !trigger || flow.Choose(dest) ? null : busy;
        }

        /// <summary><see cref="SelectMenuRow(NavMapBoardFlow, IAirshipMapScreen, int, bool)"/> on the live board.</summary>
        internal string? SelectMenuRow(int row, bool trigger) => SelectMenuRow(_flow, _link.Bound, row, trigger);

        private string _lastLogged = "";
        private bool _listLogged;
        private BoardPhase _phaseLogged = BoardPhase.Off;

        private void Hold(bool on)
        {
            if (on == _holding) return;
            _holding = on;
            GameHost.Instance?.Capture(this, on);
        }

        /// <summary>
        /// Lane B463b: while the flow is not Off (<paramref name="phase"/>), the game's own screen gives way to the
        /// board: its 2D overlay is held hidden (in GameAsks all but the game's question) and its HELP line with it. The
        /// host is one owner of each seam, so another holder's hold stands when it releases. Set when the phase changes;
        /// Off releases both.
        /// </summary>
        private void HoldGameUi(BoardPhase phase)
        {
            if (phase == _uiHeldFor) return;
            _uiHeldFor = phase;
            bool held = HoldsGameUi(phase);
            MapLayers.SetUiOverlayHidden(this, held, OverlayKeepFor(phase));
            MessageView.HideMessageWindow(this, HelpWindow, held);
            GameModelHolds.Set(this, RouteMarksHidden(phase), RouteMarkModels);
        }

        /// <summary>
        /// Lane B572: the game's own route and selection marks on the NavMap, which our board draws its own way: f110,
        /// the ball trail from the ship to the hovered place (17 actors of one model, room 382's probe, devsave 108), and
        /// f176, the red arrow over it (B459). f172, the airship, is not a mark and stays. Held out of the frame whenever
        /// the board holds the game's screen (<see cref="HoldsGameUi"/>), so "The game's" (flow Off) keeps them.
        /// </summary>
        /// <summary>Lane B572: whether <see cref="RouteMarkModels"/> are held out of the frame in <paramref name="phase"/>:
        /// exactly while the board holds the game's screen, never under "The game's" (flow Off).</summary>
        internal static bool RouteMarksHidden(BoardPhase phase) => HoldsGameUi(phase);

        internal static readonly string[] RouteMarkModels = { "f110", AirshipMapArrowProbe.ArrowModel };
    }

    /// <summary>
    /// Lane B463b (airship-map-design): the board host's link to the screen it runs (<see cref="IAirshipMapScreen"/>).
    /// While the flow shows the board, the link has the screen opened and bound: the place the player confirms on it is
    /// the flow's pick (by its destination id), and the screen's cancel goes to the flow. Plain C#, so the EditMode tests
    /// run it on a fake screen.
    /// </summary>
    internal sealed class BoardScreenLink
    {
        private readonly NavMapBoardFlow _flow;
        private IAirshipMapScreen? _bound;
        private bool _owned;

        internal BoardScreenLink(NavMapBoardFlow flow) => _flow = flow;

        /// <summary>The screen the link opened and is still bound to (null: none).</summary>
        internal IAirshipMapScreen? Bound => _bound;

        /// <summary>
        /// One frame: carries <paramref name="action"/> out on <paramref name="screen"/> (null: none to run).
        /// </summary>
        internal void Step(IAirshipMapScreen? screen, BoardAction action)
        {
            if (action.ShowBoard)
            {
                if (screen == null || screen.IsOpen) return;
                _owned = screen.OpenLive();
                if (_owned) Bind(screen);
                else _flow.Cancel(); // the stage could not be built: give the game its list back
            }
            else if (_owned && screen != null && screen.IsOpen)
            {
                screen.Close();
                _owned = false;
                Unbind();
            }
        }

        /// <summary>Lets the bound screen go: its events no longer reach the flow. Harmless twice.</summary>
        internal void Unbind()
        {
            var bound = _bound;
            if (bound == null) return;
            _bound = null;
            bound.PlaceConfirmed -= OnPlaceConfirmed;
            if (bound.CancelRequested == (Action)OnCancel) bound.CancelRequested = null;
        }

        private void Bind(IAirshipMapScreen screen)
        {
            if (_bound == screen) return;
            Unbind();
            _bound = screen;
            screen.PlaceConfirmed += OnPlaceConfirmed;
            screen.CancelRequested = OnCancel;
        }

        private void OnPlaceConfirmed(int index)
        {
            var world = _bound?.World;
            if (world == null || (uint)index >= (uint)world.Places.Length) return;
            int dest = world.Places[index].DestId;
            if (!_flow.Choose(dest))
                Debug.Log("ffx airship-map board: pick refused (phase=" + _flow.Phase + " dest=" + dest + ")");
        }

        private void OnCancel() => _flow.Cancel();
    }
}
