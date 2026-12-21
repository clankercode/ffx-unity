#nullable enable
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using FFXU.Api;
using FFXU.Interop;
using FFXU.Runtime.Cameras;
using FFXU.Runtime.Allocation;
using FFXU.Runtime.DebugTools;
using FFXU.Runtime.Operations;
using FFXU.Runtime.RoomMap;
using FFXU.Runtime.UI;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.UIElements;
using Camera = UnityEngine.Camera;

namespace FFXU.Runtime.Field.ClickToMove
{
    /// <summary>
    /// Field click-or-tap to walk and click-to-talk controller (lane B70).
    /// <list type="bullet">
    /// <item>Casts the pointer ray against the room's open walk mesh (or snaps to nearby open floor),
    /// routes via A* + funnel (<see cref="WalkMeshNav"/>), and feeds <see cref="GameInput.SyntheticStick"/>
    /// in the active camera's frame so Game, Third person, and First person all steer accurately.</item>
    /// <item>Holding the left mouse button drags/re-aims the destination continuously.</item>
    /// <item>Hovering a talkable NPC, chest, save sphere, or examine trigger (from the game's live Atel talk
    /// check, <see cref="FfxGame.ReadTalkTargets"/>) outlines it and updates the cursor; clicking walks into
    /// talk range, turns to face it, and presses Confirm once.</item>
    /// <item>At idle with a stationary pointer: zero allocations, zero raycasts, zero native queries.</item>
    /// </list>
    /// </summary>
    [DefaultExecutionOrder(140)] // after StateView3D (100) and CameraModes (120), before MapView (150)
    public sealed class ClickToMoveController : MonoBehaviour
    {
        public static ClickToMoveController? Instance { get; private set; }

        /// <summary>Command-line override (<c>--click-to-move=on|off</c>) when supplied.</summary>
        internal static bool? Forced;
        /// <summary>Whether click-to-move is active in this run (Settings › Controls › "Click to move", default on).</summary>
        public static bool Enabled => Forced ?? UserSettings.Current.ClickToMove;

        private enum Phase { Idle, Walking, TurningToTalk }

        private const int TalkBufferCapacity = 96;
        private const float FloorMarkerRadius = 5.5f;
        private const float TriggerHoverRadius = 6.0f;
        private const double DragReaimInterval = 0.08;
        private const float DragReaimPixelsSq = 64f; // 8 px
        private const float DragLeaveTalkPixelsSq = 256f; // 16 px
        private const double TapMaxSeconds = 0.40;
        private const float TapMaxMoveSq = 784f; // 28 px
        private const double TurnTimeoutSeconds = 0.55;

        // Room walk-mesh cache (loaded off-thread lazily when needed)
        private string _navLevel = "";
        private int _navMap = -1;
        private WalkMesh? _navSourceMesh;
        private WalkMeshNav? _nav;
        private Task<WalkMeshNav?>? _navLoading;
        private string _navLoadingLevel = "";
        private int _navLoadingMap = -1;
        /// <summary>How long a room whose read gave no walk mesh waits to be asked again (lane B378's review).</summary>
        private const double NavRetrySeconds = 1;
        // the room whose last read gave no walk mesh (none in its map's data, or a failed read), and when it answered
        private string _navNoneLevel = "";
        private int _navNoneMap = -1;
        private long _navNoneAt;

        // Pending click if the user clicked before the off-thread nav build completed
        private bool _hasPendingClick;
        private Vector2 _pendingClickScreen;
        private bool _pendingClickTouch;

        // Walk state
        private Phase _phase;
        private readonly List<Vector3> _waypoints = new List<Vector3>(32);
        private int _waypointIndex;
        private Vector3 _destination;
        /// <summary>The walk's progress toward its current waypoint, for the stuck rule (<see cref="ClickToMoveMath.WalkProgress"/>).</summary>
        private ClickToMoveMath.WalkProgress _progress;
        /// <summary>The path's corner a standing character keeps the leader from, as close as the leader has come (<see cref="AdvanceCorners"/>), or -1.</summary>
        private int _keptCorner, _keptBy;
        private WalkCancelReason _lastStopReason;
        private bool _dragging;
        private Vector2 _dragOriginScreen;
        private Vector2 _lastDragScreen;
        private double _nextDragReaim;

        // Talk state
        private bool _hasTalkGoal;
        private TalkTargetInfo _talkGoal;
        private Vector3 _talkAimPoint;
        private double _turnStartTime;
        private int _lastPredictedWinner = -1;
        private bool _lastTalkHadDifferentWinner;

        private readonly struct HeldProp
        {
            public readonly ushort PropSlot;
            public readonly int HolderSlot;
            public HeldProp(ushort propSlot, int holderSlot) { PropSlot = propSlot; HolderSlot = holderSlot; }
        }

        // Hover & talk target cache (refreshed at most once per snapshot update when pointer moves or walking to talk)
        private readonly TalkTargetInfo[] _talkBuf = new TalkTargetInfo[TalkBufferCapacity];
        private int _talkCount;
        private uint _talkSnapshotUpdate = uint.MaxValue;
        private string _talkLevel = "";
        private readonly List<HeldProp> _heldProps = new List<HeldProp>(16);
        private uint _holderSnapshotUpdate = uint.MaxValue;
        private string _holderLevel = "";
        private int _playerSlot = -1;
        private readonly List<Renderer> _boundsScratch = new List<Renderer>(16);
        private int _hoveredIndex = -1;
        private uint _hoverSnapshotUpdate = uint.MaxValue;
        private bool _hoverClassic;
        private Vector2 _lastMousePos = new Vector2(-1f, -1f);
        private bool _hadMousePos;

        // Touch tracking (one-finger short tap)
        private bool _touchTracking;
        private Vector2 _touchStartPos;
        private double _touchStartTime;

        // Visuals (created lazily on first use so sweeps and disabled runs create nothing)
        private WalkMarker? _walkMarker;
        private WalkMarker? _hoverTriggerMarker;
        private TalkHoverOutline? _hoverOutline;

        // Cached UIDocument reference for fast pointer-over-UI picking
        private UIDocument? _uiDoc;
        private string _lastRoomLevel = "";
        private int _lastRoomMap = -1;

        // Diagnostics & self-test readouts
        internal bool IsWalking => _phase != Phase.Idle;
        internal bool HasNav => _nav != null;
        internal WalkMeshNav? Nav => _nav;
        internal Vector3 Destination => _destination;
        internal int WaypointCount => _waypoints.Count;
        internal int WaypointIndex => _waypointIndex;
        internal Vector3 Waypoint(int i) => _waypoints[i];
        internal WalkCancelReason LastStopReason => _lastStopReason;
        internal int HoveredTalkWorker => _hoveredIndex >= 0 && _hoveredIndex < _talkCount ? _talkBuf[_hoveredIndex].WorkerId : -1;
        internal int HoveredTalkSlot => _hoveredIndex >= 0 && _hoveredIndex < _talkCount ? _talkBuf[_hoveredIndex].ActorSlot : -1;
        internal bool MarkerVisible => _walkMarker != null && _walkMarker.Visible;
        internal long HoverOutlineFrames => _hoverOutline != null ? _hoverOutline.FramesDrawn : 0;
        internal bool LastTalkHadDifferentWinner => _lastTalkHadDifferentWinner;
        internal int LastPredictedTalkWinner => _lastPredictedWinner;
        internal int TalkTargetCount => _talkCount;
        internal TalkTargetInfo GetTalkTarget(int i) => _talkBuf[i];
        internal int RaycastsDone { get; private set; }
        internal int WalksStarted { get; private set; }
        /// <summary>Path corners passed as kept from the leader by a standing character (<see cref="AdvanceCorners"/>; lane B244).</summary>
        internal int KeptCorners { get; private set; }
        internal int ConfirmsSent { get; private set; }
        /// <summary>Talks refused because the game's own check would not pick the clicked worker (review).</summary>
        internal int TalksRefused { get; private set; }
        /// <summary>Native talk-target queries so far and their time (review: the hover cost).</summary>
        internal int TalkQueries { get; private set; }
        internal long TalkQueryTicks { get; private set; }
        /// <summary>How the last walk mesh arrived and how long it took from the first ask (ms; -1 none yet).</summary>
        internal string NavSource { get; private set; } = "";
        internal double NavMs { get; private set; } = -1;
        private long _navAskedAt;
        internal bool Measure { get; set; }
        internal (int Frames, long Bytes, long Ticks) Cost;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            var host = GameHost.Instance;
            if (host == null || GameSettings.Flag("no-game")) return;
            if (host.GetComponent<ClickToMoveController>() == null)
                host.gameObject.AddComponent<ClickToMoveController>();
        }

        private void Awake()
        {
            Instance = this;
            string? arg = GameSettings.Arg("click-to-move");
            if (arg != null) Forced = UserSettings.Switch(arg, true);
            GameInput.BeforeMousePoll += OnBeforeMousePoll; // lane B587: shared with the airship top menu's mouse
        }

        private void OnDestroy()
        {
            GameInput.BeforeMousePoll -= OnBeforeMousePoll;
            StopWalk(WalkCancelReason.Disabled);
            _walkMarker?.Dispose();
            _hoverTriggerMarker?.Dispose();
            _hoverOutline?.Dispose();
            if (Instance == this) Instance = null;
        }

        /// <summary>
        /// Runs inside <see cref="GameInput.MousePoll"/> right before mouse button 0 is forwarded to the game.
        /// If a left click goes down on the open field while click-to-move owns the pointer, withhold button 0
        /// from the game so the click never leaks to the game core.
        /// </summary>
        private void OnBeforeMousePoll()
        {
            if (!Enabled) return;
            var mouse = Mouse.current;
            if (mouse == null || !mouse.leftButton.wasPressedThisFrame) return;
            if (!CanAcceptFieldPointer(isTouch: false, out _, out _, out _)) return;
            Vector2 pos = mouse.position.ReadValue();
            if (!InsideScreen(pos) || IsPointerOverUi(pos)) return;
            GameInput.WithholdLeftMouse();
        }

        private void LateUpdate()
        {
            if (!Measure) { Tick(); return; }
            long bytes = AllocCounter.TotalBytes();
            long ticks = System.Diagnostics.Stopwatch.GetTimestamp();
            Tick();
            long allocated = AllocCounter.Since(bytes);
            Cost = (Cost.Frames + 1,
                Cost.Bytes < 0 || allocated < 0 ? -1 : Cost.Bytes + allocated,
                Cost.Ticks + (System.Diagnostics.Stopwatch.GetTimestamp() - ticks));
        }

        private void Tick()
        {
            if (!Enabled)
            {
                if (_phase != Phase.Idle) StopWalk(WalkCancelReason.Disabled);
                ClearHover();
                return;
            }

            var host = GameHost.Instance;
            if (host == null || !host.Started || host.Game is not { } game || host.Error.Length != 0)
            {
                if (_phase != Phase.Idle) StopWalk(WalkCancelReason.ControlLost);
                ClearHover();
                return;
            }

            var s = host.View.Current;
            if (s == null)
            {
                if (_phase != Phase.Idle) StopWalk(WalkCancelReason.ControlLost);
                ClearHover();
                return;
            }

            // Detect room changes immediately.
            bool roomChanged = s.World.Level != _lastRoomLevel || s.World.Map != _lastRoomMap;
            if (roomChanged)
            {
                _lastRoomLevel = s.World.Level;
                _lastRoomMap = s.World.Map;
                _hasPendingClick = false;
                if (_phase != Phase.Idle) StopWalk(WalkCancelReason.RoomChanged);
                ClearHover();
                InvalidateNav();
            }

            // Poll any completed off-thread nav build.
            PollNavTask(s);

            // Fast zero-cost idle early-out when no walk, no pending click, no mouse motion/press, no touch.
            var mouse = Mouse.current;
            var touch = Touchscreen.current;
            bool mousePressed = mouse != null && mouse.leftButton.wasPressedThisFrame;
            bool mouseHeld = mouse != null && mouse.leftButton.isPressed;
            bool mouseMoved = false;
            Vector2 mousePos = _lastMousePos;
            if (mouse != null)
            {
                mousePos = mouse.position.ReadValue();
                if (!_hadMousePos || (mousePos - _lastMousePos).sqrMagnitude > 0.25f)
                {
                    mouseMoved = true;
                    _lastMousePos = mousePos;
                    _hadMousePos = true;
                }
            }
            bool touchActive = touch != null && (touch.primaryTouch.press.isPressed || touch.primaryTouch.press.wasReleasedThisFrame || _touchTracking);

            if (_phase == Phase.Idle && !_hasPendingClick && !mousePressed && !mouseHeld && !mouseMoved && !touchActive)
            {
                // Still keep an active hover in sync (gate lost, F7 look switch, or prop drop/swap on a new snapshot).
                if (_hoveredIndex >= 0) RefreshStationaryHover(game, s, mousePos);
                return;
            }

            // Handle active walk & cancel checks.
            if (_phase != Phase.Idle)
            {
                TickActiveWalk(host, game, s, mouse, mousePos, mouseHeld);
            }

            // Handle touch tap (single finger, short).
            if (touchActive && touch != null)
            {
                TickTouch(host, game, s, touch);
            }

            // Handle mouse click / drag start / hover.
            if (mouse != null)
            {
                if (!mouseHeld) _dragging = false;

                bool canFieldMouse = CanAcceptFieldPointer(isTouch: false, out var cam, out _, out var playerPos);
                if (!canFieldMouse)
                {
                    ClearHover();
                    _dragging = false;
                }
                else
                {
                    // Lazily start loading the room's walk mesh once the player interacts with the field pointer.
                    if (_nav == null) EnsureNav(game, s);

                    bool inside = InsideScreen(mousePos);
                    bool overUi = !inside || IsPointerOverUi(mousePos);

                    if (mousePressed && !overUi)
                    {
                        GameInput.WithholdLeftMouse();
                        _dragging = true;
                        _dragOriginScreen = mousePos;
                        _lastDragScreen = mousePos;
                        _nextDragReaim = Time.realtimeSinceStartupAsDouble + DragReaimInterval;
                        HandlePointerClick(host, game, s, cam!, playerPos, mousePos, isTouch: false);
                    }
                    else if (_dragging && mouseHeld && !overUi && _phase != Phase.TurningToTalk)
                    {
                        double now = Time.realtimeSinceStartupAsDouble;
                        bool movedEnough = (mousePos - _lastDragScreen).sqrMagnitude >= DragReaimPixelsSq;
                        bool leftTalk = !_hasTalkGoal || (mousePos - _dragOriginScreen).sqrMagnitude >= DragLeaveTalkPixelsSq;
                        if (leftTalk && now >= _nextDragReaim && (movedEnough || _phase == Phase.Idle))
                        {
                            _lastDragScreen = mousePos;
                            _nextDragReaim = now + DragReaimInterval;
                            HandleDragAim(s, cam!, playerPos, mousePos);
                        }
                    }
                    else if (mouseMoved && !mouseHeld)
                    {
                        if (overUi) ClearHover();
                        else UpdateHover(game, s, cam!, mousePos);
                    }
                    else if (_hoveredIndex >= 0 && !mouseHeld)
                    {
                        if (overUi) ClearHover();
                        else RefreshStationaryHover(game, s, mousePos);
                    }
                }
            }

            // Execute a pending click as soon as the off-thread nav build finishes.
            if (_hasPendingClick && _nav != null)
            {
                _hasPendingClick = false;
                if (CanAcceptFieldPointer(_pendingClickTouch, out var cam, out _, out var playerPos))
                    HandlePointerClick(host, game, s, cam!, playerPos, _pendingClickScreen, _pendingClickTouch);
            }
        }

        private void TickTouch(GameHost host, FfxGame game, Snapshot s, Touchscreen touch)
        {
            // Ignore multi-finger touches (pinch / two-finger camera orbit).
            int activeTouches = 0;
            var touches = touch.touches;
            for (int i = 0; i < touches.Count; i++)
                if (touches[i].press.isPressed) activeTouches++;
            if (activeTouches > 1) { _touchTracking = false; return; }

            TouchControl primary = touch.primaryTouch;
            double now = Time.realtimeSinceStartupAsDouble;
            if (primary.press.wasPressedThisFrame)
            {
                Vector2 pos = primary.position.ReadValue();
                if (InsideScreen(pos) && !IsPointerOverUi(pos) && CanAcceptFieldPointer(isTouch: true, out _, out _, out _))
                {
                    if (_nav == null) EnsureNav(game, s);
                    _touchTracking = true;
                    _touchStartPos = pos;
                    _touchStartTime = now;
                }
            }
            else if (_touchTracking && primary.press.wasReleasedThisFrame)
            {
                _touchTracking = false;
                Vector2 pos = primary.position.ReadValue();
                if (now - _touchStartTime <= TapMaxSeconds && (pos - _touchStartPos).sqrMagnitude <= TapMaxMoveSq
                    && InsideScreen(pos) && !IsPointerOverUi(pos)
                    && CanAcceptFieldPointer(isTouch: true, out var cam, out _, out var playerPos))
                {
                    HandlePointerClick(host, game, s, cam!, playerPos, pos, isTouch: true);
                }
            }
            else if (_touchTracking && !primary.press.isPressed)
            {
                _touchTracking = false;
            }
        }

        // ---- pointer click, drag, and hover -------------------------------------------------------------------------

        /// <summary>
        /// Public/internal entry for starting a walk directly to a Unity world point (used by tests across camera modes).
        /// </summary>
        internal bool StartWalkToWorldPoint(Vector3 worldGoal, int goalTriHint = -1)
        {
            var host = GameHost.Instance;
            if (host == null || !host.Started || host.Game is not { } game || host.View.Current is not { } s) return false;
            if (_nav == null) EnsureNav(game, s);
            if (_nav == null || !TryFindPlayer(host.View, out var playerPos, out _)) return false;
            return BeginFloorWalk(playerPos, worldGoal, goalTriHint, false, default);
        }

        /// <summary>
        /// Starts a click-to-talk walk to a specific live talk target (used by shop self-tests to approach a merchant cleanly).
        /// </summary>
        internal bool StartWalkToTalkTarget(TalkTargetInfo target)
        {
            var host = GameHost.Instance;
            if (host == null || !host.Started || host.Game is not { } game || host.View.Current is not { } s) return false;
            if (_nav == null) EnsureNav(game, s);
            if (_nav == null || !TryFindPlayer(host.View, out var playerPos, out _)) return false;
            RefreshKindMap();
            Vector3 approach = ClickToMoveMath.ApproachPointForTalk(target, playerPos, _nav);
            if (ClickToMoveMath.EvaluateTalkReach(target, playerPos, out Vector3 aimPoint, out _))
            {
                _talkAimPoint = aimPoint;
                _hasTalkGoal = true;
                _talkGoal = target;
                _destination = aimPoint;
                _waypoints.Clear();
                _waypointIndex = 0;
                _phase = Phase.TurningToTalk;
                _turnStartTime = Time.realtimeSinceStartupAsDouble;
                GameInput.SyntheticStick = Vector2.zero;
                WalksStarted++;
                return true;
            }
            return BeginFloorWalk(playerPos, approach, -1, true, target);
        }

        /// <summary>Ensures the room's walk mesh and live talk targets are loaded (helper for self-tests).</summary>
        internal void WarmUpNow()
        {
            if (GameHost.Instance is not { Started: true, Game: { } game } host || host.View.Current is not { } s) return;
            EnsureNav(game, s);
            RefreshTalkTargets(game, s, force: true);
        }

        /// <summary>Returns true if <paramref name="ray"/> hits any currently talkable target (for self-test floor picking).</summary>
        internal bool HitsTalkTarget(Ray ray) => PickTalkTarget(ray, out _);

        /// <summary>The talk target a click along <paramref name="ray"/> picks (self-tests; false: none).</summary>
        internal bool PickTalkForTest(Ray ray, out TalkTargetInfo target)
        {
            target = default;
            if (!PickTalkTarget(ray, out int i)) return false;
            target = _talkBuf[i];
            return true;
        }

        /// <summary>The worker the running walk talks to (-1: a floor walk or none).</summary>
        internal int TalkGoalWorker => _phase != Phase.Idle && _hasTalkGoal ? _talkGoal.WorkerId : -1;
        /// <summary>The character slot the hover outline draws (-1 none).</summary>
        internal int OutlinedSlot => _hoverOutline?.HoveredSlot ?? -1;

        /// <summary>Diagnostic summary of why a field pointer click would be refused (for self-tests).</summary>
        internal string DescribePointerGate(Vector2 screenPos)
        {
            var host = GameHost.Instance;
            var s = host?.View.Current;
            var camMode = CameraModes.Instance != null ? CameraModes.Instance.Drawn : CameraMode.Game;
            return $"enabled={Enabled}, focused={host?.Focused}, captured={host?.Captured}, textFocus={FfxuKeys.TextFieldFocused()}, ctrl={s?.World.PlayerControl}, "
                + $"msgs={s?.Messages.Count}, menu={(s != null && IsMenuOrOverlayOpen(s))}, cam={camMode}, "
                + $"lock={UnityEngine.Cursor.lockState}, inside={InsideScreen(screenPos)}, overUi={IsPointerOverUi(screenPos)}, "
                + $"mouse={Mouse.current?.name ?? "null"}, pos={Mouse.current?.position.ReadValue()}";
        }

        private void HandlePointerClick(
            GameHost host,
            FfxGame game,
            Snapshot s,
            Camera cam,
            Vector3 playerPos,
            Vector2 screenPos,
            bool isTouch)
        {
            if (_nav == null)
            {
                EnsureNav(game, s);
                _hasPendingClick = true;
                _pendingClickScreen = screenPos;
                _pendingClickTouch = isTouch;
                return;
            }

            Ray ray = cam.ScreenPointToRay(screenPos);
            RaycastsDone++;

            // 1. Check talkable targets first (NPC, chest, save sphere, examine trigger).
            RefreshTalkTargets(game, s, force: false);
            if (PickTalkTarget(ray, out int talkIdx))
            {
                var target = _talkBuf[talkIdx];
                RefreshKindMap();
                Vector3 approach = ClickToMoveMath.ApproachPointForTalk(target, playerPos, _nav);
                Debug.Log(FormattableString.Invariant(
                    $"ffx click-move: click at ({screenPos.x:F0},{screenPos.y:F0}) picked worker {target.WorkerId} type {target.WorkerType} ({DescribeSlot(host.View, target.ActorSlot)}), worker at {MapData.World(target.PosX, target.PosY, target.PosZ):F1}, reach {target.Reach:F1}; approach {approach:F1}, player {playerPos:F1}"));
                ClickToMoveMath.EvaluateTalkReach(target, playerPos, out Vector3 aimPoint, out _);
                _talkAimPoint = aimPoint;
                if (ClickToMoveMath.EvaluateTalkReach(target, playerPos, out aimPoint, out _))
                {
                    // Already in talk range: turn to face it and confirm immediately.
                    _talkAimPoint = aimPoint;
                    _hasTalkGoal = true;
                    _talkGoal = target;
                    _destination = aimPoint;
                    _waypoints.Clear();
                    _waypointIndex = 0;
                    _phase = Phase.TurningToTalk;
                    _turnStartTime = Time.realtimeSinceStartupAsDouble;
                    GameInput.SyntheticStick = Vector2.zero;
                    EnsureVisuals();
                    _walkMarker?.Show(_destination, FloorMarkerRadius, true, GameSettings.ForceClassic, 0f);
                    WalksStarted++;
                    ClearHover();
                    return;
                }
                if (BeginFloorWalk(playerPos, approach, -1, true, target))
                {
                    ClearHover();
                    return;
                }
            }

            // 2. Otherwise cast against the walk mesh floor (with nearby open-floor snap).
            RefreshKindMap();
            if (_nav.Raycast(ray, out WalkRayHit hit, WalkMeshNav.DefaultSnapRadius, playerPos.y))
            {
                bool walked = BeginFloorWalk(playerPos, hit.Point, hit.Triangle, false, default);
                if (walked) ClearHover();
                Debug.Log(FormattableString.Invariant(
                    $"ffx click-move: click at ({screenPos.x:F0},{screenPos.y:F0}) on the floor at {hit.Point:F1} (triangle {hit.Triangle}{(hit.Snapped ? ", snapped" : "")}): {(walked ? $"walk, {_waypoints.Count} corners" : "no path")}"));
            }
            else
            {
                Debug.Log(FormattableString.Invariant($"ffx click-move: click at ({screenPos.x:F0},{screenPos.y:F0}) hit nothing to talk to and no floor: no walk"));
            }
        }

        /// <summary>One log line's worth about the character in <paramref name="slot"/> (click diagnostics; a click is rare).</summary>
        private static string DescribeSlot(GameStateView view, int slot)
        {
            if (slot < 0) return "no actor";
            foreach (var f in view.Actors())
                if (f.Actor.Slot == slot)
                    return FormattableString.Invariant(
                        $"actor #{slot} {f.Actor.Model} kind {f.Actor.Kind}, parent {f.Actor.Parent} element {f.Actor.ParentBone}, drawn at {f.Root.Origin:F1}{(f.Shown ? "" : ", hidden")}");
            return $"actor #{slot} not in the snapshot";
        }

        private void HandleDragAim(Snapshot s, Camera cam, Vector3 playerPos, Vector2 screenPos)
        {
            if (_nav == null) return;
            Ray ray = cam.ScreenPointToRay(screenPos);
            RaycastsDone++;
            RefreshKindMap();
            if (_nav.Raycast(ray, out WalkRayHit hit, WalkMeshNav.DefaultSnapRadius, playerPos.y))
            {
                BeginFloorWalk(playerPos, hit.Point, hit.Triangle, false, default);
            }
        }

        private bool BeginFloorWalk(
            Vector3 playerPos,
            Vector3 goal,
            int goalTriHint,
            bool isTalk,
            TalkTargetInfo talkTarget)
        {
            if (_nav == null) return false;
            RefreshKindMap();
            if (!_nav.FindPath(playerPos, goal, _waypoints, -1, goalTriHint)) return false;

            _waypointIndex = 0;
            _destination = goal;
            _hasTalkGoal = isTalk;
            _talkGoal = talkTarget;
            _phase = Phase.Walking;
            _progress = ClickToMoveMath.WalkProgress.Begin(new Vector2(playerPos.x, playerPos.z), HorizontalDistance(playerPos, _waypoints[0]),
                Time.realtimeSinceStartupAsDouble);
            _keptCorner = _keptBy = -1;
            _lastStopReason = WalkCancelReason.None;
            _lastTalkHadDifferentWinner = false;
            _lastPredictedWinner = -1;
            WalksStarted++;

            EnsureVisuals();
            _walkMarker?.Show(_destination, FloorMarkerRadius, isTalk, GameSettings.ForceClassic, 0f);
            return true;
        }

        private void UpdateHover(FfxGame game, Snapshot s, Camera cam, Vector2 screenPos)
        {
            RefreshTalkTargets(game, s, force: false);
            if (_talkCount == 0) { ClearHover(); return; }

            Ray ray = cam.ScreenPointToRay(screenPos);
            RaycastsDone++;
            if (PickTalkTarget(ray, out int idx))
            {
                _hoveredIndex = idx;
                _hoverSnapshotUpdate = s.Update;
                var target = _talkBuf[idx];
                EnsureVisuals();
                bool classic = GameSettings.ForceClassic;
                _hoverClassic = classic;
                _hoverOutline?.SetHover(target.ActorSlot, true, classic, (OldPropClick || ActorGroup.Disabled) ? null : CurrentActors());
                if (target.ActorSlot < 0)
                {
                    Vector3 worldPos = MapData.World(target.PosX, target.PosY, target.PosZ);
                    _hoverTriggerMarker?.Show(worldPos, TriggerHoverRadius, true, classic, Time.unscaledDeltaTime);
                }
                else
                {
                    _hoverTriggerMarker?.Hide();
                }
            }
            else
            {
                ClearHover();
            }
        }

        private void RefreshStationaryHover(FfxGame game, Snapshot s, Vector2 mousePos)
        {
            if (!CanAcceptFieldPointer(isTouch: false, out var cam, out _, out _)
                || !InsideScreen(mousePos) || IsPointerOverUi(mousePos))
            {
                ClearHover();
                return;
            }
            bool classic = GameSettings.ForceClassic;
            if (s.Update != _hoverSnapshotUpdate)
            {
                UpdateHover(game, s, cam!, mousePos);
                return;
            }
            if (classic != _hoverClassic)
            {
                _hoverClassic = classic;
                _hoverOutline?.SetLook(classic);
                if (_hoveredIndex >= 0 && _hoveredIndex < _talkCount && _talkBuf[_hoveredIndex].ActorSlot < 0)
                {
                    var target = _talkBuf[_hoveredIndex];
                    Vector3 worldPos = MapData.World(target.PosX, target.PosY, target.PosZ);
                    _hoverTriggerMarker?.Show(worldPos, TriggerHoverRadius, true, classic, 0f);
                }
            }
        }

        private void ClearHover()
        {
            _hoveredIndex = -1;
            _hoverSnapshotUpdate = uint.MaxValue;
            _hoverOutline?.Clear();
            _hoverTriggerMarker?.Hide();
        }

        // ---- active walk & talk execution ---------------------------------------------------------------------------

        private void TickActiveWalk(GameHost host, FfxGame game, Snapshot s, Mouse? mouse, Vector2 mousePos, bool mouseHeld)
        {
            double now = Time.realtimeSinceStartupAsDouble;
            var camMode = CameraModes.Instance != null ? CameraModes.Instance.Drawn : CameraMode.Game;
            bool menuOpen = IsMenuOrOverlayOpen(s);
            bool hasPlayer = TryFindPlayer(host.View, out Vector3 playerPos, out float playerFacing);

            bool stuck = false;
            if (_phase == Phase.Walking && hasPlayer)
            {
                // Corners first, then the stuck rule on the corner the walk is at (lane B244).
                AdvanceCorners(host.View.Actors(), playerPos, now);
                stuck = _progress.Stuck(new Vector2(playerPos.x, playerPos.z), HorizontalDistance(playerPos, _waypoints[_waypointIndex]), now);
            }
            var cancelState = new WalkCancelState
            {
                Enabled = Enabled,
                PlayerControl = SceneHold.PlayerControl(s.World) && hasPlayer && !s.World.Battle && !s.World.Paused && !s.World.MapChange && !s.World.SceneLoading && s.Messages.Count == 0,
                MenuOpen = menuOpen,
                RoomChanged = false,
                CameraFree = camMode == CameraMode.Free,
                RealKeyPressed = GameInput.LastPollHadRealKey,
                RealStickMoved = GameInput.LastPollHadRealStick,
                RealPadButtonPressed = GameInput.LastPollHadRealPadButton,
                StuckTimedOut = stuck,
            };

            WalkCancelReason cancel = ClickToMoveMath.CheckCancel(cancelState);
            if (cancel != WalkCancelReason.None)
            {
                StopWalk(cancel);
                return;
            }

            if (_phase == Phase.Walking)
            {
                // If walking to talk, refresh target & check whether we entered talk range.
                if (_hasTalkGoal)
                {
                    RefreshTalkTargets(game, s, force: false);
                    if (FindTalkByWorker(_talkGoal.WorkerId, out var updated))
                    {
                        _talkGoal = updated;
                        if (ClickToMoveMath.EvaluateTalkReach(_talkGoal, playerPos, out Vector3 aimPoint, out _))
                        {
                            _talkAimPoint = aimPoint;
                            _phase = Phase.TurningToTalk;
                            _turnStartTime = now;
                            GameInput.SyntheticStick = Vector2.zero;
                            _walkMarker?.Hide();
                            return;
                        }
                    }
                    else
                    {
                        // Target disappeared or lost its talk flag.
                        StopWalk(WalkCancelReason.ControlLost);
                        return;
                    }
                }

                bool isFinal = _waypointIndex >= _waypoints.Count - 1;
                Vector3 currentTarget = _waypoints[_waypointIndex];

                // Active view camera basis (Game, Third, or First person).
                // GameInput.PadPoll applies GameInput.Turn after reading SyntheticStick, rotating from view frame -> game camera frame.
                GetActiveViewBasis(s, host.View, out Vector2 viewFwd, out Vector2 viewRight);
                float dxGoal = currentTarget.x - playerPos.x;
                float dzGoal = currentTarget.z - playerPos.z;
                float distGoal = Mathf.Sqrt(dxGoal * dxGoal + dzGoal * dzGoal);
                Vector2 stick = Vector2.zero;
                float stopR = isFinal ? ClickToMoveMath.ArriveRadius : ClickToMoveMath.CornerRadius;
                if (distGoal > stopR)
                {
                    Vector2 dir = new Vector2(dxGoal / distGoal, dzGoal / distGoal);
                    // Smoothly sidestep around standing NPCs on the walk mesh (excluding the talk target itself).
                    var actors = host.View.Actors();
                    int talkSlot = _hasTalkGoal ? _talkGoal.ActorSlot : -1;
                    for (int i = 0; i < actors.Count; i++)
                    {
                        var af = actors[i];
                        if (!StepsAside(af, playerPos.y, talkSlot)) continue;
                        Vector3 ap = af.Root.Origin;
                        dir = ClickToMoveMath.DeflectAroundObstacle(dir, distGoal, new Vector2(ap.x - playerPos.x, ap.z - playerPos.z));
                    }
                    stick = ClickToMoveMath.StickForDirection(dir, distGoal, viewFwd, viewRight, isFinal);
                }
                if (stick == Vector2.zero)
                {
                    if (_hasTalkGoal)
                    {
                        if (ClickToMoveMath.EvaluateTalkReach(_talkGoal, playerPos, out Vector3 aimPoint, out _))
                        {
                            _talkAimPoint = aimPoint;
                            _phase = Phase.TurningToTalk;
                            _turnStartTime = now;
                            GameInput.SyntheticStick = Vector2.zero;
                            _walkMarker?.Hide();
                            return;
                        }
                        // Arrived at approach point just shy of talk range: step directly toward target for remaining distance.
                        Vector3 aim = MapData.World(_talkGoal.PosX, _talkGoal.PosY, _talkGoal.PosZ);
                        stick = ClickToMoveMath.StickForWaypoint(playerPos, aim, viewFwd, viewRight, true, 1.5f);
                        if (stick == Vector2.zero)
                        {
                            StopWalk(WalkCancelReason.Stuck);
                            return;
                        }
                    }
                    else
                    {
                        StopWalk(WalkCancelReason.Arrived);
                        return;
                    }
                }

                GameInput.SyntheticStick = stick;
                _walkMarker?.Show(_destination, FloorMarkerRadius, _hasTalkGoal, GameSettings.ForceClassic, Time.unscaledDeltaTime);
            }
            else if (_phase == Phase.TurningToTalk)
            {
                GameInput.SyntheticStick = Vector2.zero;
                RefreshTalkTargets(game, s, force: false);
                if (FindTalkByWorker(_talkGoal.WorkerId, out var updated))
                    _talkGoal = updated;
                ClickToMoveMath.EvaluateTalkReach(_talkGoal, playerPos, out _talkAimPoint, out _);

                float desiredHeading = ClickToMoveMath.GameHeadingTo(playerPos, _talkAimPoint);
                game.SetPlayerHeading(true, desiredHeading);

                float currentFacing = playerFacing;
                if (game.PlayerHeadingState(out _, out _, out float nativeFacing, out _))
                    currentFacing = nativeFacing;

                float tol = Mathf.Min(Mathf.Max(_talkGoal.AngleTol * 0.7f, 0.25f), 0.40f);
                bool facingOk = ClickToMoveMath.FacingWithin(
                    currentFacing,
                    tol,
                    new Vector2(playerPos.x, playerPos.z),
                    new Vector2(_talkAimPoint.x, _talkAimPoint.z));
                bool timedOut = (now - _turnStartTime) >= TurnTimeoutSeconds;

                if (facingOk || timedOut)
                {
                    int winner = ClickToMoveMath.PredictTalkWinner(_talkBuf, _talkCount, playerPos, currentFacing);
                    _lastPredictedWinner = winner;
                    _lastTalkHadDifferentWinner = winner >= 0 && winner != _talkGoal.WorkerId;
                    game.SetPlayerHeading(false, 0f);
                    // review: Confirm starts whatever the game's own check picks (ctx +0x1e8, nearest in reach and facing),
                    // so a tap with another worker winning would talk to the wrong person: refuse instead
                    if (ClickToMoveMath.ConfirmTalk(winner, _talkGoal.WorkerId))
                    {
                        host.TapUpdates(GameInput.ConfirmAction, 2);
                        ConfirmsSent++;
                        StopWalk(WalkCancelReason.Arrived);
                    }
                    else
                    {
                        TalksRefused++;
                        Debug.Log(winner >= 0
                            ? $"ffx click-move: worker {_talkGoal.WorkerId} clicked, but the game's talk check would pick worker {winner} from here: no Confirm"
                            : $"ffx click-move: worker {_talkGoal.WorkerId} clicked, but it isn't in the game's talk reach and facing from here: no Confirm");
                        StopWalk(WalkCancelReason.TalkRefused);
                    }
                }
            }
        }

        /// <summary>
        /// Passes the path's corners the leader has come to (<see cref="ClickToMoveMath.CornerRadius"/>) or is kept from by a
        /// standing character (<see cref="ClickToMoveMath.CornerKeptAway"/>), up to the last one but not the goal, and starts
        /// the stuck rule's measure afresh at the corner the walk is at next. Lane B244: steered at a corner a character
        /// keeps it from, the walker circled it instead of reaching it. A kept corner is passed only once the leader has
        /// settled (<see cref="ClickToMoveMath.WalkProgress.Settled"/>: for <see cref="ClickToMoveMath.StuckSeconds"/> it
        /// has neither moved nor come closer): while the leader still comes closer to it, it may be reached (the review
        /// of lane B244). After a kept corner both measures start afresh; after one the leader came
        /// to, only the closing.
        /// </summary>
        private void AdvanceCorners(GameStateView.ActorFrameList actors, Vector3 playerPos, double now)
        {
            int talkSlot = _hasTalkGoal ? _talkGoal.ActorSlot : -1;
            while (_waypointIndex < _waypoints.Count - 1)
            {
                Vector3 wp = _waypoints[_waypointIndex];
                int passed = _waypointIndex;
                if (HorizontalDistance(playerPos, wp) > ClickToMoveMath.CornerRadius)
                {
                    int keeper = KeptBy(actors, playerPos, wp, talkSlot);
                    if (keeper >= 0) { _keptCorner = _waypointIndex; _keptBy = keeper; }
                    if (_keptCorner != _waypointIndex || !_progress.Settled(now)) break;
                    KeptCorners++;
                    Debug.Log(FormattableString.Invariant(
                        $"ffx click-move: corner {passed} of {_waypoints.Count} at ({wp.x:F1},{wp.z:F1}) is kept by actor {_keptBy}: passed with the leader at ({playerPos.x:F1},{playerPos.z:F1})"));
                    _waypointIndex++;
                    _keptCorner = _keptBy = -1;
                    // The leader settled here and may have stopped: the rest of the walk starts from where it stands.
                    _progress = ClickToMoveMath.WalkProgress.Begin(new Vector2(playerPos.x, playerPos.z),
                        HorizontalDistance(playerPos, _waypoints[_waypointIndex]), now);
                    continue;
                }
                _waypointIndex++;
                _keptCorner = _keptBy = -1;
                _progress.Waypoint(HorizontalDistance(playerPos, _waypoints[_waypointIndex]), now);
            }
        }

        /// <summary>The slot of the first character the walk steps aside from that keeps the leader from the corner as far
        /// as it has come (<see cref="ClickToMoveMath.CornerKeptAway"/>), or -1.</summary>
        private static int KeptBy(GameStateView.ActorFrameList actors, Vector3 playerPos, Vector3 corner, int talkSlot)
        {
            var leader = new Vector2(playerPos.x, playerPos.z);
            var at = new Vector2(corner.x, corner.z);
            foreach (var af in actors)
            {
                if (!StepsAside(af, playerPos.y, talkSlot)) continue;
                Vector3 ap = af.Root.Origin;
                if (ClickToMoveMath.CornerKeptAway(leader, at, new Vector2(ap.x, ap.z))) return af.Actor.Slot;
            }
            return -1;
        }

        /// <summary>
        /// Whether the walk steps aside from this character (<see cref="ClickToMoveMath.DeflectAroundObstacle"/>,
        /// <see cref="KeptBy"/>): one drawn on the leader's floor that is neither the leader, a held part, nor the walk's own
        /// talk target.
        /// </summary>
        private static bool StepsAside(GameStateView.ActorFrame af, float playerY, int talkSlot)
        {
            if (!af.Shown || af.Actor.Player || af.Actor.Parent >= 0) return false;
            if (talkSlot >= 0 && af.Actor.Slot == talkSlot) return false;
            return Mathf.Abs(af.Root.Origin.y - playerY) <= 16f;
        }

        /// <summary>Distance on the floor between two points.</summary>
        private static float HorizontalDistance(Vector3 a, Vector3 b)
        {
            float dx = a.x - b.x, dz = a.z - b.z;
            return Mathf.Sqrt(dx * dx + dz * dz);
        }

        internal void StopWalk(WalkCancelReason reason)
        {
            if (_phase == Phase.TurningToTalk && GameHost.Instance?.Game is { } g)
                g.SetPlayerHeading(false, 0f);
            _phase = Phase.Idle;
            _hasTalkGoal = false;
            _waypoints.Clear();
            _waypointIndex = 0;
            _lastStopReason = reason;
            GameInput.SyntheticStick = Vector2.zero;
            _walkMarker?.Hide();
        }

        // ---- pointer gating, UI picking, talk target picking --------------------------------------------------------

        private bool CanAcceptFieldPointer(bool isTouch, out Camera? cam, out Snapshot? snap, out Vector3 playerPos)
        {
            cam = null;
            snap = null;
            playerPos = default;
            if (!Enabled) return false;
            var host = GameHost.Instance;
            if (host == null || !host.Started || host.Game == null || host.Error.Length != 0) return false;
            // lane B74's rule: window focused, no view capturing input (PC menu, name entry included) and no text
            // field with keyboard focus
            if (!FfxuKeys.HotkeysFree(host) || host.StartupPackPending || GameInput.HoldAll) return false;
            var s = host.View.Current;
            if (s == null) return false;
            if (!SceneHold.PlayerControl(s.World) || s.World.Battle || s.World.Paused || s.World.MapChange || s.World.SceneLoading || s.World.MapLoading)
                return false;
            if (!s.World.Level.StartsWith("/map/", StringComparison.Ordinal)) return false;
            if (StateView3D.Instance == null || StateView3D.Instance.MapLevel != s.World.Level) return false;
            if (s.Messages.Count != 0) return false;
            if (IsMenuOrOverlayOpen(s)) return false;

            var camMode = CameraModes.Instance != null ? CameraModes.Instance.Drawn : CameraMode.Game;
            bool locked = UnityEngine.Cursor.lockState == CursorLockMode.Locked;
            if (!ClickToMoveMath.PointerAllowedForCamera(camMode, locked, isTouch)) return false;

            var camera = StateView3D.ClassicCamera;
            if (camera == null || !camera.enabled) return false;
            if (!TryFindPlayer(host.View, out playerPos, out _)) return false;

            cam = camera;
            snap = s;
            return true;
        }

        private static bool IsMenuOrOverlayOpen(Snapshot s)
        {
            var m = s.Menus;
            if (m.MainMask != 0 || m.EscMenu || SaveLoadView.MachineShowsScreen(m.SaveState) || s.SphereGrid.Open)
                return true;
            if (Media.MovieView.Instance != null && Media.MovieView.Instance.PictureVisible)
                return true;
            if (Ui.Instance is { } ui)
            {
                if (ui.Pause is { Blocking: true } || ui.OwnedSaveKind != 0 || ui.SavesPageOpen
                    || ui.NameEntry is { Open: true } || ui.Cloister is { OfferVisible: true }
                    || ui.MenuUpForTest)
                    return true;
            }
            if (MapView.Active || OperationsMenu.Open || DebugLauncher.Open || TestHelper.Open
                || RoomGraphView.Open || StateOverlay.FullOpen)
                return true;
            return false;
        }

        private static bool InsideScreen(Vector2 pos) =>
            pos.x >= 0f && pos.y >= 0f && pos.x < Screen.width && pos.y < Screen.height;

        private bool IsPointerOverUi(Vector2 screenPos)
        {
            // lane B408: the FPS card's tabs and plot take their own clicks; a press there never walks.
            if (FpsHud.ClaimsPress(screenPos)) return true;
            // lane B433: the Frame Telemetry panel takes its own clicks and drags; a press there never walks.
            if (FrameTelemetryView.ClaimsPress(screenPos)) return true;
            if (_uiDoc == null && Ui.Instance != null)
                _uiDoc = Ui.Instance.GetComponent<UIDocument>();
            if (_uiDoc == null || !_uiDoc.enabled || _uiDoc.rootVisualElement?.panel is not { } panel)
                return false;
            // Input System screen coords have y=0 at bottom; RuntimePanelUtils.ScreenToPanel expects top-left y=0.
            Vector2 topLeft = new Vector2(screenPos.x, Screen.height - screenPos.y);
            Vector2 panelPos = RuntimePanelUtils.ScreenToPanel(panel, topLeft);
            VisualElement? hit = panel.Pick(panelPos);
            return hit != null;
        }

        private void RefreshTalkTargets(FfxGame game, Snapshot s, bool force)
        {
            if (!force && _talkSnapshotUpdate == s.Update && _talkLevel == s.World.Level) return;
            _talkSnapshotUpdate = s.Update;
            _talkLevel = s.World.Level;
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            _talkCount = game.ReadTalkTargets(_talkBuf);
            TalkQueryTicks += System.Diagnostics.Stopwatch.GetTimestamp() - t0;
            TalkQueries++;
        }

        private bool FindTalkByWorker(ushort workerId, out TalkTargetInfo found)
        {
            for (int i = 0; i < _talkCount; i++)
                if (_talkBuf[i].WorkerId == workerId) { found = _talkBuf[i]; return true; }
            found = default;
            return false;
        }

        /// <summary>Lane B99: <c>--old-prop-click</c> picks as B70 did (a held prop's own worker is a target; for before pictures).</summary>
        internal static bool OldPropClick => _oldPropClick ??= GameSettings.Flag("old-prop-click");
        private static bool? _oldPropClick;

        /// <summary>The current snapshot's characters (empty without one), for the held-prop rule.</summary>
        private static IReadOnlyList<Actor> CurrentActors() =>
            GameHost.Instance?.View.Current?.Actors ?? (IReadOnlyList<Actor>)Array.Empty<Actor>();

        private void EnsureHolders(Snapshot? s)
        {
            if (s == null)
            {
                _heldProps.Clear();
                _playerSlot = -1;
                _holderSnapshotUpdate = uint.MaxValue;
                _holderLevel = "";
                return;
            }
            if (_holderSnapshotUpdate == s.Update && _holderLevel == s.World.Level) return;
            _holderSnapshotUpdate = s.Update;
            _holderLevel = s.World.Level;
            _heldProps.Clear();
            _playerSlot = -1;
            var actors = s.Actors;
            for (int i = 0; i < actors.Count; i++)
            {
                var a = actors[i];
                if (a.Player) _playerSlot = a.Slot;
                if (a.Parent < 0) continue;
                int holder = ClickToMoveMath.HolderOf(actors, a.Slot);
                if (holder >= 0 && holder != a.Slot)
                    _heldProps.Add(new HeldProp(a.Slot, holder));
            }
        }

        private bool IsCachedHeldProp(int slot)
        {
            for (int i = 0; i < _heldProps.Count; i++)
                if (_heldProps[i].PropSlot == slot) return true;
            return false;
        }

        private bool PickTalkTarget(Ray ray, out int bestIndex)
        {
            bestIndex = -1;
            float bestDist = float.PositiveInfinity;
            var world = StateView3D.Instance;
            bool props = !OldPropClick && !ActorGroup.Disabled;
            if (props) EnsureHolders(GameHost.Instance?.View.Current);

            for (int i = 0; i < _talkCount; i++)
            {
                var t = _talkBuf[i];
                bool hit = false;
                float dist = float.PositiveInfinity;
                // lane B99: a held prop's own worker is no target (the game keeps its place where the prop was made, not
                // in the hand: the walk went there); the prop is picked as part of its holder below. Nor is the leader.
                if (props && t.WorkerType == 1 && t.ActorSlot >= 0
                    && (t.ActorSlot == _playerSlot || IsCachedHeldProp(t.ActorSlot)))
                    continue;

                if (t.WorkerType == 1)
                {
                    if (t.ActorSlot >= 0 && world != null
                        && TryHitHolderBounds(world, (ushort)t.ActorSlot, props, ray, out bool hitBounds, out float hitDist))
                    {
                        hit = hitBounds;
                        dist = hitDist;
                    }
                    else
                    {
                        Vector3 center = MapData.World(t.PosX, t.PosY, t.PosZ) + Vector3.up * 8.5f;
                        hit = ClickToMoveMath.RaySphere(ray, center, 7f, out dist);
                    }
                }
                else if (t.WorkerType == 2)
                {
                    Vector3 a = MapData.World(t.PosX, t.PosY, t.PosZ) + Vector3.up * 5f;
                    Vector3 b = MapData.World(t.AuxX, t.AuxY, t.AuxZ) + Vector3.up * 5f;
                    float rad = Mathf.Clamp(t.Reach * 0.45f, 4f, 12f);
                    hit = ClickToMoveMath.RayCapsuleSegment(ray, a, b, rad, out dist);
                }
                else if (t.WorkerType == 3)
                {
                    Vector3 c = MapData.World(t.PosX, t.PosY, t.PosZ) + Vector3.up * 5f;
                    float rad = Mathf.Clamp(Mathf.Max(t.AuxX, t.AuxZ) + 2f, 5f, 16f);
                    hit = ClickToMoveMath.RaySphere(ray, c, rad, out dist);
                }

                if (hit && dist < bestDist)
                {
                    bestDist = dist;
                    bestIndex = i;
                }
            }
            return bestIndex >= 0;
        }

        /// <summary>
        /// Lane B99: tests <paramref name="ray"/> against the character in <paramref name="slot"/> and each prop it
        /// holds separately (expanded by 2.5 units each, nearest hit). Returns false only when neither the character nor
        /// any held prop has visible renderers, so the caller can fall back to the sphere check.
        /// </summary>
        private bool TryHitHolderBounds(StateView3D world, ushort slot, bool includeProps, Ray ray, out bool hit, out float dist)
        {
            hit = false;
            dist = float.PositiveInfinity;
            bool any = false;
            if (TryGetActorBounds(world, slot, out Bounds hb))
            {
                any = true;
                if (ClickToMoveMath.IntersectExpandedBounds(ray, hb, 2.5f, out float d) && d < dist)
                {
                    hit = true;
                    dist = d;
                }
            }
            if (includeProps)
            {
                for (int i = 0; i < _heldProps.Count; i++)
                {
                    if (_heldProps[i].HolderSlot != slot) continue;
                    if (!TryGetActorBounds(world, _heldProps[i].PropSlot, out Bounds pb)) continue;
                    any = true;
                    if (ClickToMoveMath.IntersectExpandedBounds(ray, pb, 2.5f, out float d) && d < dist)
                    {
                        hit = true;
                        dist = d;
                    }
                }
            }
            return any;
        }

        private bool TryGetActorBounds(StateView3D world, ushort slot, out Bounds combined)
        {
            combined = default;
            _boundsScratch.Clear();
            if (!world.Renderers(slot, _boundsScratch)) return false;
            bool any = false;
            for (int i = 0; i < _boundsScratch.Count; i++)
            {
                var r = _boundsScratch[i];
                if (r == null) continue;
                if (!any) { combined = r.bounds; any = true; }
                else combined.Encapsulate(r.bounds);
            }
            _boundsScratch.Clear();
            return any;
        }

        private static bool TryFindPlayer(GameStateView view, out Vector3 position, out float facing)
        {
            foreach (var f in view.Actors())
            {
                if (!f.Actor.Player) continue;
                position = f.Root.Origin;
                facing = f.Actor.Yaw;
                return true;
            }
            position = default;
            facing = 0f;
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

        // ---- walk mesh loading (off-thread, cached per room) --------------------------------------------------------

        private void EnsureNav(FfxGame game, Snapshot s)
        {
            string level = s.World.Level;
            int map = s.World.Map;
            if (!level.StartsWith("/map/", StringComparison.Ordinal)) return;

            if (_nav != null && _navLevel == level && _navMap == map) return;

            // Fast path: reuse MapView's parsed WalkMesh if it already loaded this room.
            if (MapView.Instance is { RoomReady: true, RoomData: { Walk: { } mapWalk } } mv
                && mv.Level == level && mv.RoomData.Map == map)
            {
                if (!ReferenceEquals(_navSourceMesh, mapWalk))
                {
                    long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
                    _navSourceMesh = mapWalk;
                    _navLevel = level;
                    _navMap = map;
                    _nav = new WalkMeshNav(mapWalk);
                    _navLoading = null;
                    _navNoneLevel = ""; _navNoneMap = -1;
                    NavSource = "MapView's mesh, built on the main thread";
                    NavMs = (System.Diagnostics.Stopwatch.GetTimestamp() - t0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
                }
                return;
            }

            if (_navLoading != null && _navLoadingLevel == level && _navLoadingMap == map) return;
            // Lane B378: a room whose read gave no mesh is asked again a second later, not a frame later. Asking
            // every frame was a task and its closure a frame, and a parse of the map's data on a worker, in a
            // room that has none.
            long since = System.Diagnostics.Stopwatch.GetTimestamp() - _navNoneAt;
            if (_navNoneLevel == level && _navNoneMap == map
                && since < NavRetrySeconds * System.Diagnostics.Stopwatch.Frequency) return;
            _navNoneLevel = ""; _navNoneMap = -1;
            _navLoadingLevel = level;
            _navLoadingMap = map;
            _navAskedAt = System.Diagnostics.Stopwatch.GetTimestamp();
            _navLoading = ReadNav(game, level, map);
        }

        /// <summary>
        /// The room's walk mesh, parsed on a worker. A method of its own, called only when a room's read starts: the
        /// lambda takes the room with it, and C# makes a method's closure on entering the method that holds the lambda.
        /// In <see cref="EnsureNav"/>, on every frame the pointer is over a field room whose mesh is not in yet (a
        /// room's first frames, and before its review every frame of one that has none), that was every call (48 B;
        /// lane B378). A room whose read gave no mesh is now asked again a second later
        /// (<see cref="NavRetrySeconds"/>).
        /// </summary>
        private Task<WalkMeshNav?> ReadNav(FfxGame game, string level, int map) => Task.Run(() =>
        {
            var data = MapData.Parse(game.ClassicMapGameData(level), map);
            return data?.Walk != null ? new WalkMeshNav(data.Walk) : null;
        });

        private void PollNavTask(Snapshot s)
        {
            if (_navLoading == null || !_navLoading.IsCompleted) return;
            var done = _navLoading;
            _navLoading = null;
            if (_navLoadingLevel != s.World.Level || _navLoadingMap != s.World.Map) return;
            if (done.IsCompletedSuccessfully && done.Result != null)
            {
                _nav = done.Result;
                _navSourceMesh = _nav.Mesh;
                _navLevel = _navLoadingLevel;
                _navMap = _navLoadingMap;
                NavSource = "parsed off the main thread";
                NavMs = (System.Diagnostics.Stopwatch.GetTimestamp() - _navAskedAt) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
                return;
            }
            // no walk mesh in the map's data, or the read failed: remembered, so the room is not asked again at once
            _navNoneLevel = _navLoadingLevel;
            _navNoneMap = _navLoadingMap;
            _navNoneAt = System.Diagnostics.Stopwatch.GetTimestamp();
        }

        private readonly uint[] _kindMapBuf = new uint[WalkMesh.SwitchKinds];

        /// <summary>Times the live kind map closed or opened a switch triangle (self-tests and the log).</summary>
        internal int KindMapChanges { get; private set; }

        /// <summary>
        /// Lane B167: resolves the room's switch-kind triangles (0x30..0x3f) through the game's live kind map before a
        /// click is placed or a path is searched, so parts of a room a script has closed or opened (lchb13's dock)
        /// count as the game counts them. One native read of 16 words; nothing in rooms without switch triangles.
        /// </summary>
        private void RefreshKindMap()
        {
            if (_nav == null || _nav.SwitchTriangleCount == 0) return;
            if (GameHost.Instance is not { Game: { } game }) return;
            if (!game.ReadWalkKindMap(_kindMapBuf)) return;
            if (!_nav.SetKindMap(_kindMapBuf)) return;
            KindMapChanges++;
            Debug.Log(FormattableString.Invariant(
                $"[FFXU] Click-to-move: the room's kind map changed ({_nav.SwitchTriangleCount} switch triangles; 0x30..0x3f = {string.Join(",", _kindMapBuf)})"));
        }

        private void InvalidateNav()
        {
            _nav = null;
            _navSourceMesh = null;
            _navLevel = "";
            _navMap = -1;
            _navLoading = null;
            _navLoadingLevel = "";
            _navLoadingMap = -1;
            _navNoneLevel = "";
            _navNoneMap = -1;
            _talkCount = 0;
            _talkSnapshotUpdate = uint.MaxValue;
            _heldProps.Clear();
            _holderSnapshotUpdate = uint.MaxValue;
            _holderLevel = "";
            _playerSlot = -1;
        }

        private void EnsureVisuals()
        {
            _walkMarker ??= new WalkMarker(transform, "FFXU click-to-move marker");
            _hoverTriggerMarker ??= new WalkMarker(transform, "FFXU talk-trigger hover");
            _hoverOutline ??= new TalkHoverOutline();
        }
    }
}
