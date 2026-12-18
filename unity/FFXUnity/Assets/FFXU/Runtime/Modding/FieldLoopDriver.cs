// FFXU (lane B524, auto-run-until): walks the field circle a mod asked for through `ffxu.loop`
// (API 51). The host (ModHost.Api51) owns the run and its gates; this driver owns the feet: it
// plans a ring of waypoints on the room's walk mesh around the leader — every ring point snapped
// to open floor, clear of every exit trigger, consecutive points joined by a real walk-mesh path —
// then steers the leader around it with GameInput.SyntheticStick, in the active view's frame,
// exactly as click-to-move does (B70). A battle pauses the run (the ring is kept; steering stops
// and resumes after). It ends the run, through the host, when no safe circle exists here, when the
// leader is stuck twice running, or when the player takes the stick/pad/keys back.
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
        private const float SnapTolerance = 6f;      // a ring point must snap within this of its ideal place
        private const float ExitMargin = 25f;        // ring points stay this far from any exit trigger
        private const float SnapRadius = 24f;        // nearest-open-floor search for the centre
        private const double NavRetrySeconds = 1.0;  // a room with no mesh yet is asked again after this, not per frame
        private const double StuckRetrySeconds = 2.0;

        internal static FieldLoopDriver? Instance { get; private set; }

        private readonly AutoInputHold _hold = new AutoInputHold("the auto-run loop");
        private readonly List<Vector3> _ring = new List<Vector3>();
        private readonly List<Vector3> _path = new List<Vector3>();
        private readonly List<Vector3> _scratch = new List<Vector3>();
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
        // B524 diagnostics (to remove before ready): per-frame trace of the driver's control facts
        // while driving, so a live stop can be read frame by frame.
        private bool _traceOn;
        private bool _tracePc, _traceCtl, _traceLdr, _traceBat, _tracePau, _traceMsg, _traceHard;
        private uint _traceUpd = uint.MaxValue;
        private Vector3 _tracePos;
        private bool _traceFirst = true;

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
            GameInput.SyntheticStick = Vector2.zero;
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
            // freezes (the level string can flicker mid-load).
            string level = s.World.Level;
            int map = s.World.Map;
            bool roomFrozen = s.World.Battle || s.World.MapChange || s.World.MapLoading;
            bool roomChanged = !roomFrozen && (level != _lastRoomLevel || map != _lastRoomMap);
            if (!roomFrozen)
            {
                _lastRoomLevel = level;
                _lastRoomMap = map;
            }

            string owner = mh.LoopOwner ?? "";
            if (owner.Length == 0)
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

            _traceOn = true; // B524 diagnostics
            // A battle pauses steering only. Any other loss of control also pauses here; PollLoop
            // ends the run (after its grace) if the loss is real, and steering resumes if it was
            // a flicker. A message/cutscene message likewise only pauses.
            bool control = SceneHold.PlayerControl(s.World) && !s.World.Battle && !s.World.Paused
                && !s.World.MapChange && !s.World.SceneLoading && s.Messages.Count == 0;
            var state = runtime.State;
            bool hardStop = state != null && (state.Menu || state.Movie);
            Trace(s, control, state, hardStop); // B524 diagnostics
            if ((hardStop || !control) && !_paused)
            {
                Debug.Log($"ffx auto-run: pausing update={s.Update} pc={s.World.PlayerControl} holds={SceneHold.Holds} battle={s.World.Battle} paused={s.World.Paused} menu={state?.Menu} movie={state?.Movie} mapchange={s.World.MapChange} sceneload={s.World.SceneLoading} msgs={s.Messages.Count} event={s.World.Event} evframe={s.World.EventFrame} faded={s.World.Fading} assets={s.World.AssetsLoading} chars={s.World.CharactersLoading} leaderX={state?.LeaderX:F1} leaderZ={state?.LeaderZ:F1} hasLdr={state?.HasLeader}");
            }
            if (!control || hardStop)
            {
                PauseSteering(s.World.Battle && !hardStop);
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

        // B524 diagnostics: while driving, log the first frame of each new update when any traced
        // fact differs from the previous frame's (or the leader crossed 100 units from the trace
        // anchor away), so a live stop can be read update by update. Turned on by the first plan.
        private void Trace(Snapshot s, bool control, ModState? state, bool hardStop)
        {
            if (!_traceOn) return;
            bool pc = s.World.PlayerControl;
            bool ctl = state != null && state.Control;
            bool ldr = state != null && state.HasLeader;
            if (s.Update == _traceUpd && !_traceFirst) return;
            if (!_traceFirst && pc == _tracePc && ctl == _traceCtl && ldr == _traceLdr
                && s.World.Battle == _traceBat && s.World.Paused == _tracePau
                && (s.Messages.Count > 0) == _traceMsg && hardStop == _traceHard) return;
            Vector3 pos = state != null ? new Vector3(state.LeaderX, state.LeaderY, state.LeaderZ) : Vector3.zero;
            Debug.Log($"ffx auto-run: trace upd={s.Update} pc={pc} ctl={ctl} ldr={ldr} bat={s.World.Battle} pau={s.World.Paused} msgs={s.Messages.Count} hard={hardStop} ev={s.World.Event} pos={pos:F1}");
            _traceFirst = false;
            _tracePc = pc; _traceCtl = ctl; _traceLdr = ldr;
            _traceBat = s.World.Battle; _tracePau = s.World.Paused;
            _traceMsg = s.Messages.Count > 0; _traceHard = hardStop;
            _traceUpd = s.Update;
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
            if (GameInput.SyntheticStick.sqrMagnitude > 0f) GameInput.SyntheticStick = Vector2.zero;
        }

        private void PauseSteering(bool battle)
        {
            _paused = true;
            _hold.Sync(GameHost.Instance, false);
            if (GameInput.SyntheticStick.sqrMagnitude > 0f) GameInput.SyntheticStick = Vector2.zero;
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

        /// <summary>
        /// Plans the ring: centre on the leader's open floor, radii from the asked one down to the
        /// smallest allowed, 12 points a ring, each snapped to open floor within tolerance and clear
        /// of every exit, consecutive points joined by a walk-mesh path. First ring that holds wins.
        /// </summary>
        private bool TryPlanRing(Vector3 playerPos, out string why)
        {
            why = "";
            var nav = _nav;
            if (nav == null) return false;
            if (!nav.NearestOpenPoint(playerPos, SnapRadius, out Vector3 centre, out _))
            {
                why = "the leader is not on open floor";
                return false;
            }
            double asked = ModRuntime.Instance?.Host?.LoopRadius ?? ModHost.DefaultLoopRadius;
            var tries = new[] { asked, 60.0, 45.0, 30.0, ModHost.MinLoopRadius };
            var ring = new List<Vector3>(RingPoints);
            string diag = "";
            // Centres: the leader's floor first, then offsets toward the room's open-floor middle
            // (a leader standing at a mesh edge has no centred circle; one whose centre sits in
            // the middle of the floor often does). Offsets are toward OpenBounds' centre, capped.
            var openCentre = centre;
            if (nav.HasOpenFloor)
            {
                openCentre = (nav.OpenBounds.min + nav.OpenBounds.max) * 0.5f;
                openCentre.y = centre.y;
            }
            var offsets = new[] { 0.0, 0.5, 1.0 };
            foreach (double off in offsets)
            {
                var c = new Vector3(centre.x + (openCentre.x - centre.x) * (float)off, centre.y,
                    centre.z + (openCentre.z - centre.z) * (float)off);
                if (!nav.NearestOpenPoint(c, SnapRadius, out Vector3 cand, out _)) continue;
                if (off > 0 && (cand - centre).sqrMagnitude < 1f) continue; // same floor point as before
                if (TryRingAt(cand, tries, ring, ref diag))
                {
                    _ringCentre = cand;
                    _ringIndex = NearestRingIndex(playerPos);
                    return true;
                }
            }
            // No circle at any tried centre: fall back to a there-and-back leg, which still keeps
            // the leader moving (encounters keep firing) on open floor clear of the exits.
            if (TryPlanLeg(playerPos, centre))
            {
                _ringCentre = centre;
                _ringIndex = NearestRingIndex(playerPos);
                return true;
            }
            why = "no circle stays on the walk mesh clear of the exits here";
            Debug.Log($"ffx auto-run: no ring at centre {centre} exits={_exits.Length}:{diag}");
            return false;
        }

        /// <summary>Every radius at one centre: points snapped within tolerance, clear of exits,
        /// consecutive pairs joined by a walk-mesh path clear of exits. First radius that holds wins
        /// (sets _ring/_plannedRadius/_isLeg=false). Failures append to <paramref name="diag"/>.</summary>
        private bool TryRingAt(Vector3 centre, double[] tries, List<Vector3> ring, ref string diag)
        {
            var nav = _nav;
            foreach (double r in tries)
            {
                if (r < ModHost.MinLoopRadius - 0.01) continue;
                ring.Clear();
                bool ok = true;
                string failAt = "";
                for (int i = 0; i < RingPoints && ok; i++)
                {
                    double a = 2.0 * Math.PI * i / RingPoints;
                    var ideal = new Vector3(centre.x + (float)(r * Math.Cos(a)), centre.y, centre.z + (float)(r * Math.Sin(a)));
                    if (!nav.NearestOpenPoint(ideal, SnapTolerance + 2f, out Vector3 snapped, out _)) { ok = false; failAt = "nosnap"; break; }
                    float dx = snapped.x - ideal.x, dz = snapped.z - ideal.z;
                    if (dx * dx + dz * dz > SnapTolerance * SnapTolerance) { ok = false; failAt = "far:" + i; break; }
                    if (NearExit(snapped)) { ok = false; failAt = "exit:" + i; break; }
                    ring.Add(snapped);
                }
                for (int i = 0; ok && i < RingPoints; i++)
                {
                    var next = ring[(i + 1) % RingPoints];
                    if (!nav.FindPath(ring[i], next, _scratch)) { ok = false; failAt = "path:" + i; break; }
                    // The funnelled path must not wander near an exit either.
                    for (int k = 0; k < _scratch.Count; k++)
                        if (NearExit(_scratch[k])) { ok = false; failAt = "pathexit:" + i; break; }
                    if (!ok) break;
                }
                if (!ok) { diag += $" r{r:F0}={failAt}"; continue; }
                _ring.Clear();
                _ring.AddRange(ring);
                _plannedRadius = (float)r;
                _isLeg = false;
                return true;
            }
            diag += $" @({centre.x:F0},{centre.z:F0})";
            return false;
        }

        /// <summary>Fallback when no circle fits: a point on open floor clear of exits whose
        /// there-and-back path from the leader stays clear too, as a 2-point ring (walk out and
        /// back). Tries points 40-240 units (XZ) away in 16 compass directions.</summary>
        private bool TryPlanLeg(Vector3 playerPos, Vector3 centre)
        {
            var nav = _nav;
            var leg = _scratch;
            for (int ringI = 0; ringI < 6; ringI++)
            {
                float dist = 40f + ringI * 40f;
                for (int k = 0; k < 16; k++)
                {
                    double a = 2.0 * Math.PI * k / 16;
                    var ideal = new Vector3(centre.x + dist * (float)Math.Cos(a), centre.y, centre.z + dist * (float)Math.Sin(a));
                    if (!nav.NearestOpenPoint(ideal, SnapRadius, out Vector3 pt, out _)) continue;
                    if (NearExit(pt)) continue;
                    if (!nav.FindPath(playerPos, pt, leg)) continue;
                    bool clear = true;
                    for (int i = 0; i < leg.Count; i++)
                        if (NearExit(leg[i])) { clear = false; break; }
                    if (!clear || leg.Count < 1) continue;
                    _ring.Clear();
                    _ring.Add(centre);
                    _ring.Add(pt);
                    _plannedRadius = dist;
                    _isLeg = true;
                    Debug.Log($"ffx auto-run: no circle fits; leg A={centre:F1} B={pt:F1} ({dist:F0} out) pathpoints={leg.Count}");
                    return true;
                }
            }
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

        private bool NearExit(Vector3 p)
        {
            for (int i = 0; i < _exits.Length; i++)
            {
                var e = _exits[i];
                if (SegmentDistanceXZ(p, e.A, e.B) < ExitMargin) return true;
            }
            return false;
        }

        private static float SegmentDistanceXZ(Vector3 p, Vector3 a, Vector3 b)
        {
            float abx = b.x - a.x, abz = b.z - a.z;
            float apx = p.x - a.x, apz = p.z - a.z;
            float lenSq = abx * abx + abz * abz;
            float t = lenSq > 1e-6f ? Math.Clamp((apx * abx + apz * abz) / lenSq, 0f, 1f) : 0f;
            float dx = apx - abx * t, dz = apz - abz * t;
            return (float)Math.Sqrt(dx * dx + dz * dz);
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
                    GameInput.SyntheticStick = Vector2.zero;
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
                    GameInput.SyntheticStick = Vector2.zero;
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
                GameInput.SyntheticStick = Vector2.zero;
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
            _hold.Sync(host, stick.sqrMagnitude > 0f);
        }

        private void EndRun(ModHost mh, string why)
        {
            LastStopReason = why;
            Debug.Log($"ffx auto-run: ending ({why})");
            _hold.Sync(GameHost.Instance, false);
            GameInput.SyntheticStick = Vector2.zero;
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
            if (!level.StartsWith("/map/", StringComparison.Ordinal)) return;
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
