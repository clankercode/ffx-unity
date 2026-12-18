// FFXU (lane B463a, airship-world-map): the live host of the 3D board on the airship's NavMap (map 382, METHOD.md
// step 3). Each frame it gathers the facts (room, the game's list layers 10-12, its travel question L29, the NavMap
// read), runs NavMapBoardFlow, and carries out its action: open/close the AirshipMapView, hold the player's input
// from the game (GameHost.Capture) and claim Esc while the board is up, and send the one tap the flow asks for.
// The NavMap read comes through NavMapReader, by default ReadGame: B400's one native read (FfxGame.CompletionNavMap,
// ffxu_completion_navmap) parsed by NavMapRead.Parse. No game, a shut NavMap or an older native library read inactive,
// and then the board never shows, so the game's own list stays exactly as it is.
#nullable enable
using System;
using FFXU.Api;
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
        /// The NavMap read (cursor row, last row, destination id under the cursor): <see cref="ReadGame"/> unless a test
        /// swaps it; a null reader means the board never shows.
        /// </summary>
        internal static Func<NavMapRead>? NavMapReader = ReadGame;

        private static readonly byte[] NavRecord = new byte[NavMapRead.RecordBytes];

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
        private bool _holding, _viewOwned;
        private Func<bool>? _previousClaim, _claim;
        private AirshipMapView? _boundView;

        internal NavMapBoardFlow Flow => _flow;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (GameSettings.Flag("airship-map-board"))
                new GameObject("Airship map board").AddComponent<AirshipMapBoardHost>();
        }

        private void Awake()
        {
            Instance = this;
            _previousClaim = PcMenuRouting.EscapeClaimed;
            _claim = () => _flow.Phase == BoardPhase.Board || _flow.Phase == BoardPhase.Driving
                || _previousClaim?.Invoke() == true;
            PcMenuRouting.EscapeClaimed = _claim;
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
            Hold(false);
            Unbind();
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
        /// them).</summary>
        internal static BoardFacts FactsOf(Snapshot? s, Func<NavMapRead>? reader, bool keysFree = true)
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
            return new BoardFacts(true, list, ask, read, keysFree);
        }

        internal static bool LayerShown(Snapshot s, int id)
        {
            if (!s.Layers.Valid) return false;
            foreach (var e in s.Layers.Entries)
                if (e.Scene == s.Layers.Scene && e.Id == id && e.Shown) return true;
            return false;
        }

        private void Update()
        {
            if (GameHost.Instance is not { Started: true } host) return;
            double now = Time.realtimeSinceStartupAsDouble;
            BoardFacts facts = FactsOf(host.View.Current, NavMapReader, KeysFree(host.Input, now));
            BoardAction a = _flow.Tick(facts, now);

            var view = AirshipMapView.Instance;
            if (a.ShowBoard && view != null && !view.IsOpen)
            {
                _viewOwned = view.OpenLive();
                if (_viewOwned) Bind(view);
                else _flow.Cancel(); // the stage could not be built: give the game its list back
            }
            else if (!a.ShowBoard && _viewOwned && view != null && view.IsOpen)
            {
                view.Close();
                _viewOwned = false;
                Unbind();
            }

            Hold(a.HoldInput);
            // The flow asks for an Up/Down tap only when KeysFree said the input takes it, so this queues it (a refusal
            // now would mean the keys turned busy within the frame: the lock-step's retap window covers that).
            if (a.TapScan == NavMapLockStep.UpScan || a.TapScan == NavMapLockStep.DownScan)
                host.TapUpdatesIfIdle(a.TapScan, 2, quiet: true); // one walk of the cursor sounds once (B476)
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
                    + " row=" + facts.Read.Row + " last=" + facts.Read.LastRow);
            }
        }

        private string _lastLogged = "";
        private bool _listLogged;
        private BoardPhase _phaseLogged = BoardPhase.Off;

        private void Hold(bool on)
        {
            if (on == _holding) return;
            _holding = on;
            GameHost.Instance?.Capture(this, on);
        }

        private void Bind(AirshipMapView view)
        {
            if (_boundView == view) return;
            Unbind();
            _boundView = view;
            view.PlaceConfirmed += OnPlaceConfirmed;
            view.CancelRequested = OnCancel;
        }

        private void Unbind()
        {
            if (_boundView == null) return;
            _boundView.PlaceConfirmed -= OnPlaceConfirmed;
            if (_boundView.CancelRequested == (Action)OnCancel) _boundView.CancelRequested = null;
            _boundView = null;
        }

        private void OnPlaceConfirmed(int index)
        {
            var world = _boundView?.World;
            if (world == null || (uint)index >= (uint)world.Places.Length) return;
            int dest = world.Places[index].DestId;
            if (!_flow.Choose(dest))
                Debug.Log("ffx airship-map board: pick refused (phase=" + _flow.Phase + " dest=" + dest + ")");
        }

        private void OnCancel() => _flow.Cancel();
    }
}
