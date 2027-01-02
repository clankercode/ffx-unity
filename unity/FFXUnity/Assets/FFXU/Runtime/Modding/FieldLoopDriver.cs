// FFXU (lane B524, auto-run-until): walks the field circle a mod asked for through `ffxu.loop`
// (API 51). The host (ModHost.Api51) owns the run and its gates; this driver owns the feet: it
// plans a ring of waypoints on the room's walk mesh around the leader — every ring point snapped
// to open floor, clear of every exit trigger, consecutive points joined by a real walk-mesh path —
// then steers the leader around it with GameInput.SyntheticStick, in the active view's frame,
// exactly as click-to-move does (B70). A battle pauses the run (the ring is kept; steering stops
// and resumes after), and so does the battle results page after it (lane B553: a battle's tail). The
// stick stays still through both (lane B553 review: a page waited for takes the player's Confirm,
// which a steering driver read as a takeover), and off the field (the battle map of a battle's tail).
// It ends the run, through the host, when no safe circle exists here, when the leader is stuck twice
// running, or when the player takes the stick/pad/keys back.
#nullable enable
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using FFXU.Api;
using FFXU.Interop;
using FFXU.Runtime;
using FFXU.Runtime.Cameras;
using FFXU.Runtime.Field.ClickToMove;
using FFXU.Runtime.RoomMap;
using UnityEngine;

namespace FFXU.Modding
{
    /// <summary>The field auto-run driver (B524): one installed MonoBehaviour, idle until a mod's loop runs.</summary>
    [DefaultExecutionOrder(145)] // after click-to-move (140) has had its say, before the mods' tick (150)
    internal sealed class FieldLoopDriver : MonoBehaviour
    {
        private const int RingPoints = 12;
        private const double NavRetrySeconds = 1.0;  // a room with no mesh yet is asked again after this, not per frame
        private const double StuckRetrySeconds = 2.0;

        internal static FieldLoopDriver? Instance { get; private set; }

        private readonly AutoInputHold _hold = new AutoInputHold("the auto-run loop");
        private readonly List<Vector3> _ring = new List<Vector3>();
        private readonly List<Vector3> _path = new List<Vector3>();
        private readonly uint[] _kindMapBuf = new uint[WalkMesh.SwitchKinds];

        private WalkMeshNav? _nav;
        private MapExit[] _exits = Array.Empty<MapExit>();
        private string _navLevel = "";
        private int _navMap = -1;
        private Task<(WalkMeshNav? Nav, MapExit[] Exits)>? _navTask;
        private string _navTaskLevel = "";
        private int _navTaskMap = -1;
        private string _navNoneLevel = "";
        private int _navNoneMap = -1;
        private long _navNoneAt;

        private string _drivenOwner = "";
        private string _lastRoomLevel = "";
        private int _lastRoomMap = -1;
        private bool _planned;
        private bool _paused;
        private int _ringIndex;
        private int _pathIndex;
        private bool _hasProgress;
        private ClickToMoveMath.WalkProgress _progress;
        private int _stuckCount;
        private double _nextTryAt;
        private bool _steered; // the driver set GameInput.SyntheticStick and has not given it back yet

        /// <summary>Diagnostic: ring points planned for the current run (0 while none).</summary>
        internal int PlannedPoints => _planned ? _ring.Count : 0;
        /// <summary>Diagnostic: the last reason the driver ended a run ("" while none).</summary>
        internal string LastStopReason { get; private set; } = "";

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (Instance != null) return;
            var host = GameHost.Instance;
            if (host == null || GameSettings.Flag("no-game")) return;
            if (host.GetComponent<FieldLoopDriver>() == null)
                host.gameObject.AddComponent<FieldLoopDriver>();
        }

        private void Awake() => Instance = this;

        private void OnDestroy()
        {
            _hold.Release();
            ReleaseStick();
            if (Instance == this) Instance = null;
        }

        private void LateUpdate()
        {
            var runtime = ModRuntime.Instance;
            var mh = runtime?.Host;
            var host = GameHost.Instance;
            if (mh == null || host == null || !host.Started || host.Game == null)
            {
                Idle();
                return;
            }
            var s = host.View.Current;
            if (s == null) { Idle(); return; }

            // Room tracking runs every frame, run or no run, so _lastRoom is always the room of the
            // previous frame: a room change only ends a run that is driving (see below). It freezes
            // while a battle or a map change is in flight — those pause the run, and the room they
            // land in is the same room (a battle reload is not a room change). MapLoading also
            // freezes (the level string can flicker mid-load). Lane B553 (live): the battle flag also
            // falls a beat BEFORE the field reloads, while the level is still the battle map
            // (/btlmap/...) — frozen too, or the battle's tail read as a room change and ended the run.
            string level = s.World.Level;
            int map = s.World.Map;
            bool roomChanged = SceneHold.RoomAdvance(level, map, ref _lastRoomLevel, ref _lastRoomMap,
                s.World.Battle, s.World.MapChange, s.World.MapLoading);

            string owner = mh.LoopOwner ?? "";
            if (owner.Length == 0)
            {
                Idle();
                return;
            }

            // A shared battle is armed before this frame's PollBattle (order 150) tells the mod to step
            // aside. Idle now: one more steered step would land after the share has begun.
            if (SharedBattleHoldsTheFeet(mh.BattleArmed))
            {
                Idle();
                return;
            }

            // A new run (or a different mod's) starts unplanned, in whatever room this is.
            if (!string.Equals(owner, _drivenOwner, StringComparison.Ordinal))
            {
                _drivenOwner = owner;
                _planned = false;
                _stuckCount = 0;
                _nextTryAt = 0;
            }

            // A room change ends the run at the host (its event fires from PollLoop); stop steering now.
            if (roomChanged)
            {
                mh.LoopRoomChanged();
                Idle();
                return;
            }

            // A battle pauses steering only. Any other loss of control also pauses here; PollLoop
            // ends the run (after its grace) if the loss is real, and steering resumes if it was
            // a flicker. A message/cutscene message likewise only pauses.
            // Lane B553: the battle results page is a battle's tail (its pages are message windows), so
            // it pauses steering like the battle does — the ring survives it either way, and the stick
            // stays still through it (review): the Confirm a waited-for page takes is the player's, not a
            // takeover. Nor does the driver steer off the field (the battle map of the battle's tail). The screen
            // counts in every form it has (SceneHold.ResultsScreenOpen: a battle's results, a gear exchange): none
            // of its pages is a frame to steer in, whichever of them also ends the run.
            bool resultsScreen = SceneHold.ResultsScreenOpen(s);
            bool control = SceneHold.LoopMaySteer(SceneHold.PlayerControl(s.World), s.World.Battle, resultsScreen, s.World.Paused,
                s.World.MapChange, s.World.SceneLoading, s.Messages.Count, SceneHold.FieldRoom(s.World.Level));
            var state = runtime.State;
            bool hardStop = state != null && (state.Menu || state.Movie);
            if ((hardStop || !control) && !_paused)
            {
                Debug.Log($"ffx auto-run: pausing update={s.Update} battle={s.World.Battle} results={resultsScreen} paused={s.World.Paused} pc={s.World.PlayerControl} msgs={s.Messages.Count} level={s.World.Level} menu={state?.Menu} movie={state?.Movie}");
            }
            if (!control || hardStop)
            {
                PauseSteering((s.World.Battle || resultsScreen) && !hardStop);
                return;
            }

            if (!TryFindPlayer(host.View, out Vector3 playerPos))
            {
                PauseSteering(true);
                return;
            }

            if (!_planned)
            {
                PlanOrWait(host, s, playerPos, mh);
            }
            else
            {
                Steer(s, playerPos, mh);
            }
            _paused = false;
        }

        /// <summary>Nothing running: give the stick and the auto-input hold back, forget the plan.</summary>
        private void Idle()
        {
            _drivenOwner = "";
            _planned = false;
            _ring.Clear();
            _path.Clear();
            _paused = false;
            _hold.Sync(GameHost.Instance, false);
            ReleaseStick();
        }

        /// <summary>Gives the stick back if this driver set it. Lane B588: an idle driver used to zero any stick every
        /// frame, so a stick another walker set (a self-test, the showcase walk) after GameHost's poll never reached it.</summary>
        private void ReleaseStick() => GameInput.SyntheticStick = ReleasedStick(GameInput.SyntheticStick, ref _steered);

        /// <summary>
        /// A shared battle holds the feet the moment it is armed. The driver runs before PollBattle (order 145, then 150),
        /// so the Lua <c>autobattle_suspended</c> event has not cleared the loop yet: idle, do not write a stick.
        /// </summary>
        internal static bool SharedBattleHoldsTheFeet(bool battleArmed) => battleArmed;

        /// <summary>The stick a driver leaves after giving back what it set: zero if it steered, else untouched.</summary>
        internal static Vector2 ReleasedStick(Vector2 current, ref bool steered)
        {
            if (!steered) return current;
            steered = false;
            return Vector2.zero;
        }

        private void PauseSteering(bool battle)
        {
            _paused = true;
            _hold.Sync(GameHost.Instance, false);
            ReleaseStick();
            if (battle)
            {
                // The ring survives a battle; the walk to its next point is replanned after, from
                // wherever the battle leaves the leader.
                _hasProgress = false;
                _path.Clear();
            }
        }

        private void PlanOrWait(GameHost host, Snapshot s, Vector3 playerPos, ModHost mh)
        {
            double now = Time.realtimeSinceStartupAsDouble;
            if (now < _nextTryAt) { _hold.Sync(host, false); return; }

            EnsureNav(host.Game, s);
            if (_nav == null) { _hold.Sync(host, false); return; }

            RefreshKindMap();
            if (TryPlanRing(playerPos, out string why))
            {
                _planned = true;
                _stuckCount = 0;
                _hasProgress = false;
                _path.Clear();
                Debug.Log(_isLeg
                    ? $"ffx auto-run: a there-and-back leg for {mh.LoopOwner}"
                    : $"ffx auto-run: a safe circle of {_ring.Count} points, radius {_plannedRadius:F0}, around {_ringCentre:F1} for {mh.LoopOwner}");
                return;
            }
            _nextTryAt = now + StuckRetrySeconds;
            _hold.Sync(host, false);
            if (why.Length != 0 && _stuckCount == 0)
            {
                // One clear statement, then quiet retries: the leader may walk somewhere a circle fits.
                _stuckCount = 1;
                Debug.Log($"ffx auto-run: {why} for {mh.LoopOwner}; trying again as it moves");
            }
            else if (why.Length != 0)
            {
                EndRun(mh, "no safe loop here");
            }
        }

        private float _plannedRadius;
        private Vector3 _ringCentre;
        private bool _isLeg;

        /// <summary>Plans the ring or leg (the planner, lane B524 review). Diagnostics name the centre.</summary>
        private bool TryPlanRing(Vector3 playerPos, out string why)
        {
            why = "";
            var nav = _nav;
            if (nav == null) return false;
            if (!nav.NearestOpenPoint(playerPos, FieldLoopPlanner.SnapRadius, out Vector3 centre0, out _))
            {
                why = "the leader is not on open floor";
                return false;
            }
            double asked = ModRuntime.Instance?.Host?.LoopRadius ?? ModHost.DefaultLoopRadius;
            if (FieldLoopPlanner.TryPlan(nav, _exits, playerPos, asked, out var ring, out bool isLeg, out float radius, out Vector3 centre))
            {
                _ring.Clear();
                _ring.AddRange(ring);
                _plannedRadius = radius;
                _isLeg = isLeg;
                _ringCentre = centre;
                _ringIndex = NearestRingIndex(playerPos);
                return true;
            }
            why = "no circle stays on the walk mesh clear of the exits here";
            Debug.Log($"ffx auto-run: no ring at centre {centre0} exits={_exits.Length}");
            return false;
        }

        private int NearestRingIndex(Vector3 playerPos)
        {
            int best = 0;
            float bestD = float.MaxValue;
            for (int i = 0; i < _ring.Count; i++)
            {
                float d = (_ring[i] - playerPos).sqrMagnitude;
                if (d < bestD) { bestD = d; best = i; }
            }
            return best;
        }

        private void Steer(Snapshot s, Vector3 playerPos, ModHost mh)
        {
            var host = GameHost.Instance;
            var nav = _nav;
            if (nav == null) { PauseSteering(true); _planned = false; return; }
            double now = Time.realtimeSinceStartupAsDouble;

            // The ring's next point, and a walk-mesh path to it from here.
            if (_path.Count == 0 || _pathIndex >= _path.Count)
            {
                Vector3 goal = _ring[_ringIndex];
                RefreshKindMap();
                if (!nav.FindPath(playerPos, goal, _path))
                {
                    if (_stuckCount == 0)
                    {
                        _stuckCount++;
                        _nextTryAt = now + StuckRetrySeconds;
                        _planned = false;
                        _hold.Sync(host, false);
                        return;
                    }
                    EndRun(mh, "no path around the circle");
                    return;
                }
                _pathIndex = 0;
                _hasProgress = false;
            }

            Vector3 target = _path[_pathIndex];
            float dx = target.x - playerPos.x, dz = target.z - playerPos.z;
            float dist = (float)Math.Sqrt(dx * dx + dz * dz);
            bool isFinal = _pathIndex >= _path.Count - 1;

            // Stuck on this leg? Replan once (new path from here), then give up.
            if (!_hasProgress)
            {
                _progress = ClickToMoveMath.WalkProgress.Begin(new Vector2(playerPos.x, playerPos.z), dist, now);
                _hasProgress = true;
            }
            else if (_progress.Stuck(new Vector2(playerPos.x, playerPos.z), dist, now))
            {
                if (_stuckCount == 0)
                {
                    _stuckCount++;
                    _path.Clear();
                    _hasProgress = false;
                    _hold.Sync(host, false);
                    ReleaseStick();
                    return;
                }
                EndRun(mh, "stuck");
                return;
            }

            // Advance corners as click-to-move does.
            float stop = isFinal ? ClickToMoveMath.ArriveRadius : ClickToMoveMath.CornerRadius;
            if (dist <= stop)
            {
                if (isFinal)
                {
                    _ringIndex = (_ringIndex + 1) % _ring.Count;
                    _path.Clear();
                    _pathIndex = 0;
                    _hasProgress = false;
                    ReleaseStick();
                    _hold.Sync(host, false);
                    return;
                }
                _pathIndex++;
                _progress.Waypoint(HorizontalDistance(playerPos, _path[Math.Min(_pathIndex, _path.Count - 1)]), now);
                return;
            }

            // The player takes over: real key, stick or pad button ends the run.
            if (GameInput.LastPollHadRealKey || GameInput.LastPollHadRealStick || GameInput.LastPollHadRealPadButton)
            {
                EndRun(mh, "player took over");
                return;
            }
            if (ClickToMoveController.Instance is { IsWalking: true })
            {
                // A click-to-move walk owns the feet; let it finish, then resume the circle.
                _hold.Sync(host, false);
                ReleaseStick();
                _hasProgress = false;
                _path.Clear();
                return;
            }

            GetActiveViewBasis(s, host.View, out Vector2 viewFwd, out Vector2 viewRight);
            var dir = new Vector2(dx / dist, dz / dist);
            var actors = host.View.Actors();
            for (int i = 0; i < actors.Count; i++)
            {
                var af = actors[i];
                if (!af.Shown || af.Actor.Player || af.Actor.Parent >= 0) continue;
                Vector3 ap = af.Root.Origin;
                if (Math.Abs(ap.y - playerPos.y) > 16f) continue;
                dir = ClickToMoveMath.DeflectAroundObstacle(dir, dist, new Vector2(ap.x - playerPos.x, ap.z - playerPos.z));
            }
            Vector2 stick = ClickToMoveMath.StickForDirection(dir, dist, viewFwd, viewRight, isFinal);
            GameInput.SyntheticStick = stick;
            _steered = true;
            _hold.Sync(host, stick.sqrMagnitude > 0f);
        }

        private void EndRun(ModHost mh, string why)
        {
            LastStopReason = why;
            Debug.Log($"ffx auto-run: ending ({why})");
            _hold.Sync(GameHost.Instance, false);
            ReleaseStick();
            _planned = false;
            _ring.Clear();
            _path.Clear();
            mh.LoopDriverStopped(why);
        }

        // ---- walk mesh (the click-to-move loader's shape: MapView's mesh, else a worker parse) ------------------------

        private void EnsureNav(FfxGame game, Snapshot s)
        {
            string level = s.World.Level;
            int map = s.World.Map;
            if (!SceneHold.FieldRoom(level)) return;
            if (_nav != null && _navLevel == level && _navMap == map) return;

            if (MapView.Instance is { RoomReady: true, RoomData: { } viewData } mv && mv.Level == level && viewData.Map == map)
            {
                if (viewData.Walk is { } walk)
                {
                    _nav = new WalkMeshNav(walk);
                    _exits = viewData.Exits;
                    _navLevel = level;
                    _navMap = map;
                    _navTask = null;
                    Debug.Log($"ffx auto-run: walk mesh ready (MapView) for {level} map {map}");
                    return;
                }
            }

            PollNavTask(s);
            if (_navTask != null && _navTaskLevel == level && _navTaskMap == map) return;
            long since = System.Diagnostics.Stopwatch.GetTimestamp() - _navNoneAt;
            if (_navNoneLevel == level && _navNoneMap == map
                && since < (long)(NavRetrySeconds * System.Diagnostics.Stopwatch.Frequency)) return;
            _navNoneLevel = "";
            _navNoneMap = -1;
            _navTaskLevel = level;
            _navTaskMap = map;
            _navTask = ReadNav(game, level, map);
        }

        private static Task<(WalkMeshNav? Nav, MapExit[] Exits)> ReadNav(FfxGame game, string level, int map) => Task.Run(() =>
        {
            var data = MapData.Parse(game.ClassicMapGameData(level), map);
            if (data?.Walk == null) return (null, data?.Exits ?? Array.Empty<MapExit>());
            return ((WalkMeshNav?)new WalkMeshNav(data.Walk), data.Exits);
        });

        private void PollNavTask(Snapshot s)
        {
            if (_navTask == null || !_navTask.IsCompleted) return;
            var done = _navTask;
            _navTask = null;
            if (_navTaskLevel != s.World.Level || _navTaskMap != s.World.Map) return;
            if (done.IsCompletedSuccessfully && done.Result.Nav != null)
            {
                _nav = done.Result.Nav;
                _exits = done.Result.Exits;
                Debug.Log($"ffx auto-run: walk mesh ready (worker) for {_navTaskLevel} map {_navTaskMap}");
                _navLevel = _navTaskLevel;
                _navMap = _navTaskMap;
                _navNoneLevel = "";
                _navNoneMap = -1;
                return;
            }
            _navNoneLevel = _navTaskLevel;
            _navNoneMap = _navTaskMap;
            _navNoneAt = System.Diagnostics.Stopwatch.GetTimestamp();
        }

        private void RefreshKindMap()
        {
            if (_nav == null || _nav.SwitchTriangleCount == 0) return;
            if (GameHost.Instance is not { Game: { } game }) return;
            if (!game.ReadWalkKindMap(_kindMapBuf)) return;
            _nav.SetKindMap(_kindMapBuf);
        }

        // ---- the leader and the camera frame (click-to-move's own reads) ----------------------------------------------

        private static bool TryFindPlayer(GameStateView view, out Vector3 position)
        {
            foreach (var f in view.Actors())
            {
                if (!f.Actor.Player) continue;
                position = f.Root.Origin;
                return true;
            }
            position = default;
            return false;
        }

        private static void GetActiveViewBasis(Snapshot s, GameStateView view, out Vector2 forward, out Vector2 right)
        {
            var camera = StateView3D.ClassicCamera;
            if (camera != null)
            {
                forward = CameraMath.Flat(camera.transform.forward);
                right = CameraMath.Flat(camera.transform.right);
                if (forward != Vector2.zero && right != Vector2.zero) return;
            }
            if (view.Camera() is { } frame)
            {
                forward = CameraMath.Flat(frame.Transform.Rotation * Vector3.forward);
                right = CameraMath.Flat(frame.Transform.Rotation * Vector3.right);
                if (forward != Vector2.zero && right != Vector2.zero) return;
            }
            var c = s.Camera;
            forward = CameraMath.Flat(GameStateView.FieldPoint(c.Target) - GameStateView.FieldPoint(c.Eye));
            right = new Vector2(forward.y, -forward.x);
        }

        private static float HorizontalDistance(Vector3 a, Vector3 b)
        {
            float dx = a.x - b.x, dz = a.z - b.z;
            return Mathf.Sqrt(dx * dx + dz * dz);
        }
    }
}
