// FFXU (lane B26, ops-cameras): the camera modes: Game, Free, Third person and First person.
#nullable enable
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using FFXU.Interop;
using FFXU.Runtime.Operations;
using FFXU.Runtime.RoomMap;
using UnityEngine;
using UnityEngine.InputSystem;

namespace FFXU.Runtime.Cameras
{
    /// <summary>
    /// The camera modes (the owner, 2026-12-05: "camera modes: free cam, 3rd person, 1st person. can go in debug menu"),
    /// picked in the operations menu. Each frame the mode drawn is decided in Update (before <see cref="StateView3D"/>
    /// shows the characters by it), and after <see cref="StateView3D"/> has set the Unity camera from the game's and
    /// posed the characters (its order 100) and before the effects and the room map read the camera (150), a mode
    /// other than Game puts its own pose and projection on the same camera.
    /// <list type="bullet">
    /// <item><b>Game</b> (the default): the game's camera, as before; this component then only reads the mode.</item>
    /// <item><b>Free</b>: entering it in the field holds the game (<see cref="GameHost.HoldPause"/>) and takes the
    /// player's input (<see cref="GameInput.HoldAll"/>). In a battle (its free camera on) the game runs on until P
    /// holds it, and the player's input is the camera's only while the camera's controls are on (the key again gives
    /// the battle its menus back). P toggles the hold in the field too, and while Free is drawn it is FFXU's alone,
    /// kept from the game. WASD moves, Q/E go down and up, the mouse looks, Shift is faster; on a pad the left stick
    /// moves, the right stick looks, the triggers go down and up. Leaving it lets go of this camera's hold only, and
    /// the game goes on from the update it was held at, with its own camera.</item>
    /// <item><b>Third person</b>: behind and above the party leader, following with smoothing, its boom pulled in at
    /// the room's walls (the walk mesh's floor field: the walls stand at the floor's edge). The mouse or the right stick
    /// orbits, the wheel zooms.</item>
    /// <item><b>First person</b>: at the leader's eyes (their highest bone, a little down), the leader's model and what
    /// they hold hidden; the mouse or the right stick looks.</item>
    /// </list>
    /// The game steers the leader by its own camera's yaw, so in Third and First person the player's arrows, d-pad and
    /// left stick are turned from this view's frame into the game camera's (<see cref="GameInput.Turn"/>) before the game
    /// reads them. The game's camera wins in battles, scenes without the player's control, movies, menus, rooms drawn in
    /// 2D and room changes: Third and First suspend to Game there and come back when the game hands the control back
    /// (<see cref="CameraMath.Effective"/>). The mode asked is kept for the session only.
    /// </summary>
    [DefaultExecutionOrder(120)]
    public sealed class CameraModes : MonoBehaviour
    {
        public static CameraModes? Instance { get; private set; }
        /// <summary>The mode the player asked for: kept for the session (a static), never saved, so a launch starts in Game.</summary>
        public static CameraMode Asked { get; private set; } = CameraMode.Game;
        /// <summary>The mode drawn this frame (the asked one, or Game while the game's camera wins).</summary>
        public CameraMode Drawn { get; private set; } = CameraMode.Game;
        /// <summary>Why the asked mode is suspended ("" when it is not).</summary>
        public string Suspended { get; private set; } = "";
        /// <summary>The free camera holds the game.</summary>
        internal bool HoldsPause => _pause.Holding;
        /// <summary>Lane B497: how often Free asked the game to hold or let go (the live self-tests log it).</summary>
        internal int PauseAsks => _pause.Asks;
        /// <summary>The leader followed (-1: none), its place and height in world units.</summary>
        internal int LeaderSlot { get; private set; } = -1;
        internal Vector3 LeaderPosition { get; private set; }
        internal float LeaderHeight { get; private set; } = DefaultHeight;
        private Api.Actor? _leader, _leaderPrevious;
        private float _leaderAlpha;
        /// <summary>The ground directions the game's camera looks and its right (what the game steers by), this frame.</summary>
        internal Vector2 GameForward { get; private set; }
        internal Vector2 GameRight { get; private set; }
        /// <summary>Renderers hidden for the first person view.</summary>
        internal int HiddenRenderers => _hidden.Count;
        /// <summary>What a frame of the modes costs, in milliseconds (a running average; 0 while in Game).</summary>
        public double CostMs { get; private set; }
        /// <summary>For the self-check: the third-person orbit's yaw (degrees, Unity's) and zoom.</summary>
        internal float OrbitYaw { get => _yaw; set => _yaw = value; }

        /// <summary>Lane B503 (DecalFlickerSelfTest): pose the drawn third-person orbit at an explicit pivot and
        /// look, so the boom lands on the owner report's eye position with its own near rule. Set
        /// <see cref="PinOrbitForTest"/> too and the follow drift and the boom's scenery clamps are skipped:
        /// the drawn camera is exactly this pose every frame (the boom snaps instead of easing). Without the
        /// pin the follow step lerps the pivot back to the leader in LateUpdate — about 10% per frame of the
        /// whole leader distance — and the caller must re-pose every frame and accept the clamps.
        /// Test-only, per instance: nothing in the game sets it. Whoever sets it clears it on every way out
        /// (DecalFlickerSelfTest: try/finally and OnDestroy; RealDataIsolation resets it around each EditMode test).</summary>
        internal bool PinOrbitForTest;

        internal void PlaceOrbitForTest(Vector3 pivot, float yaw, float pitch)
        { _pivot = pivot; _hasPivot = true; _yaw = yaw; _pitch = Mathf.Clamp(pitch, -10, 70); }

        /// <summary>Self-tests (lane B445): put the drawn free camera at <paramref name="position"/>, looking at <paramref name="target"/>.</summary>
        internal void PlaceFreeForTest(Vector3 position, Vector3 target)
        {
            var look = Quaternion.LookRotation(target - position).eulerAngles;
            _freePosition = position;
            _yaw = Mathf.Repeat(look.y, 360);
            _pitch = Mathf.Clamp(Normal(look.x), -89f, 89f);
            _freeFromCamera = false;
        }

        /// <summary>Self-tests (lane B552): the free camera's field of view, which <see cref="PlaceFreeForTest"/> leaves alone.</summary>
        internal void SetFreeFovForTest(float fov)
        {
            _freeFov = _freeFovWanted = Mathf.Clamp(fov, 1f, 170f);
        }
        internal float Zoom { get => _zoom; set => _zoom = Mathf.Clamp(value, MinZoom, MaxZoom); }
        /// <summary>The walk mesh's floor field of the room is known (the boom's wall clamp works).</summary>
        internal bool HasWalls => _walk != null;
        /// <summary>For the self-check: how far the open floor runs from <paramref name="from"/> along the ground
        /// direction <paramref name="dir"/> (up to <paramref name="max"/>); -1 while the room's walk mesh is not read.</summary>
        internal float OpenRun(Vector3 from, Vector2 dir, float max)
        {
            if (_walk == null) return -1;
            if (_walk.SampleField(from.x, from.z).x > 6) Debug.Log($"ffx cameras: the leader at {from:F0} is {_walk.SampleField(from.x, from.z).x:F1} units off the walk mesh's floor (field {_walk.FieldRect}, bounds {_walk.Bounds})");
            // the field is coarse (a few units a texel): count a point within 6 units of the floor as on it
            for (float d = 0; d <= max; d += 2)
            {
                float x = from.x + dir.x * d, z = from.z + dir.y * d;
                if (_walk.SampleField(x, z).x > 6) return d;
                // an exit ahead ends the run too (the walk would leave the room); not one the leader stands at
                if (d >= 20)
                foreach (var e in _exits)
                {
                    var a = new Vector2(e.A.x, e.A.z); var b = new Vector2(e.B.x, e.B.z); var p = new Vector2(x, z);
                    var ab = b - a;
                    float t = ab.sqrMagnitude > 1e-4f ? Mathf.Clamp01(Vector2.Dot(p - a, ab) / ab.sqrMagnitude) : 0;
                    if ((a + ab * t - p).magnitude < 20) return d;
                }
            }
            return max;
        }

        internal const string Section = "Camera";
        private const float DefaultHeight = 18, FreeSpeed = 60, FastFactor = 4, LookDegreesPerPixel = .14f, PadLookDegrees = 150;
        private const float MinZoom = ThirdPersonView.MinZoom, MaxZoom = ThirdPersonView.MaxZoom, ThirdFov = 50, FirstFov = 70, SettleSeconds = .5f;
        // the shared pitch limits First and Third look with; the free camera takes its own, wider ones (PitchLimits)
        private const float MinPitch = -35, MaxPitch = 75;

        /// <summary>
        /// The pitch limits a mode's look uses. Unity pitch is positive looking down, so the negative bound is how far
        /// up the view can point. The free camera takes nearly the whole range now (the owner, 2026-12-16: it had a
        /// locked maximum angle and he wants to point it more "up"): 89 degrees each way, one short of vertical so the
        /// view never flips. First and Third keep the old limits; Third still narrows them again for its boom.
        /// </summary>
        internal static (float Min, float Max) PitchLimits(CameraMode mode) =>
            mode == CameraMode.Free ? (-89f, 89f) : (MinPitch, MaxPitch);
        /// <summary>The third-person boom at zoom 1, in leader heights (3.2 at first; the owner asked for 3× that, then
        /// a third of that again, 2026-12-05 evening: "it's very far away a lot of the time"). The distance row and the
        /// wheel take it from 0.45× to 10×. A third of the distance, not of the factor: the 9.6 was in heights of every
        /// element (Tidus 28 units), and the leader's height now counts only the skinned ones (about 16.8), so
        /// 9.6 × 28 / 3 ≈ 90 units is 5.3 of these heights (3.2 would have been a fifth).</summary>
        internal const float ThirdBoomHeights = 5.3f;
        /// <summary>
        /// The third-person boom also stops at the walkable floor's edge (the walk mesh), not only at the room's own
        /// scenery. Off by default (owner, 2026-12-05: "yes, we'll correct issues later if they arise"): on narrow paths
        /// the floor's edge kept the camera within about 2 body heights. The operations menu's Camera section toggles it.
        /// </summary>
        internal static bool StopAtFloorEdge;
        /// <summary>
        /// The camera lock (lane B41, Tab in Third and First person; owner, 2026-12-05 evening). Off (the default):
        /// the game's camera takes over for cutscenes and talks, and the cursor is free while something can be clicked
        /// (a choice, the cloister skip's offer). On: the own camera stays through them and the cursor stays locked
        /// (E/Q answer). Kept for the session, as the mode is.
        /// </summary>
        internal static bool CameraLocked;
        /// <summary>
        /// Scenery between the third-person camera and the leader (lane B41; owner, 2026-12-05: "3rd person camera
        /// colliding with geometry is ... quite distracting"): see-through (the default, <see cref="SeeThroughFade"/>)
        /// or the boom pulled in in front of it (as before). Either way the boom keeps clear of the floor below it.
        /// </summary>
        internal static bool PullInAtScenery;
        /// <summary>Third-person see-through circle size (lane B115; default Normal).</summary>
        internal static SeeThroughSize SeeThroughSize = ThirdPersonView.ParseSeeThroughSize(GameSettings.Arg("see-through-size"));
        /// <summary>The third-person boom's pivot (the leader's upper chest, smoothed), for the self-check.</summary>
        internal Vector3 Pivot => _pivot;
        private static readonly string[] SceneryChoices = { "See through", "Pull the camera in" };
        /// <summary>The cursor is free for a click now (a choice or an offer is up, the lock off).</summary>
        internal bool CursorFreed { get; private set; }
        // lane B497: Free's own hold on the game (F in the field, P in both), behind a seam the tests drive
        private readonly FreeCamPause _pause = new FreeCamPause();
        // lane B520 item 5: the wiring seam (null in the game: GameHost.Instance and GameInput themselves)
        private IFreeCamPauseHost? _host;
        /// <summary>The live pause/input host: the seam when a test drives one, else the game host.</summary>
        private IFreeCamPauseHost? WiringHost => _host ?? GameHost.Instance;
        /// <summary>The player's input is the camera's, through the seam (lane B520 item 5).</summary>
        private bool HoldAllInput { get => _host?.HoldAll ?? GameInput.HoldAll; set { if (_host != null) _host.HoldAll = value; else GameInput.HoldAll = value; } }
        /// <summary>What the player still holds stays until let go, through the seam (lane B520 item 5).</summary>
        private void BlockHeld() { if (_host != null) _host.BlockHeldInput(); else GameInput.BlockHeldInput(); }
        private bool _locked;
        /// <summary>Lane B110: dev flag to keep the game's field-effect camera cull even in own cameras (A/B cost runs).</summary>
        private static readonly bool NoVfxCullBypass = GameSettings.Flag("no-vfx-cull-bypass");
        /// <summary>Lane B110: self-test toggle to isolate VFX cull bypass cost without changing character culling.</summary>
        internal static bool ForceNoVfxCullBypass;
        /// <summary>Lane B393: dev flag to keep the game's camera matrix in <c>pppFpLoop</c> during own cameras (A/B runs).</summary>
        private static readonly bool NoOwnVfxCamera = GameSettings.Flag("no-own-vfx-camera");
        /// <summary>Lane B393: self-test toggle to compare own-camera VFX before and after in one run.</summary>
        internal static bool ForceNoOwnVfxCamera;
        private bool _vfxCullBypass;
        private readonly float[] _ownVfxView = new float[16];
        private bool _ownVfxCameraSent;
        private Vector3 _freePosition, _pivot, _eye;
        // the walls' distance field, cells a side: fine enough (a few units in a room) that the third-person boom stops
        // at the floor's edge and not in the bushes past it; built once a room, off the main thread
        private const int WallFieldSize = 192;
        private int _eyeBone = -1, _eyeBonePick;
        private readonly RoomColliders _room = new RoomColliders();
        private float _boom;
        private bool _hasBoom;
        /// <summary>How far the room's scenery pulls the third-person boom in now (units).</summary>
        public float BoomPulledIn { get; private set; }
        /// <summary>Whether the room's scenery stands between the drawn camera and the leader's chest (for the self-check).</summary>
        internal bool SceneryInTheWay(Camera camera) => _room.Blocks(Chest, camera.transform.position);
        /// <summary>The room's first hit on the line from the camera to the leader's chest, for the self-check.</summary>
        internal bool SceneryHit(Camera camera, out Vector3 point) => _room.FirstHit(camera.transform.position, Chest, out point);
        internal bool RoomCollidersReady => _room.Ready;
        private float _yaw, _pitch = 15, _zoom = 1, _freeFov = 60, _freeFovWanted = 60;
        private bool _hasPivot, _hasEye;
        private CameraMode _was = CameraMode.Game;
        private double _clearSince = -1;
        // the room's walk mesh, read off the main thread as the room map reads it
        private Task<(WalkGeometry?, MapExit[])>? _walkLoading;
        private string _walkLevel = "";
        private int _walkMap = -1;
        private WalkGeometry? _walk;
        private MapExit[] _exits = Array.Empty<MapExit>();
        private readonly Func<float, float, Vector2> _floor;
        private readonly List<Renderer> _hidden = new List<Renderer>(), _scan = new List<Renderer>();
        private int _hiddenSlot = -1, _hideScanFrame, _heightCheck;
        private readonly Dictionary<string, float> _heights = new Dictionary<string, float>();

        public CameraModes() => _floor = (x, z) => _walk != null ? _walk.SampleField(x, z) : new Vector2(0, float.NegativeInfinity);

        private void Awake()
        {
            Instance = this;
            OperationRows.Remove(Section);
            OperationRows.Add(Section, "Mode", ReadMode, StepMode);
            // lane B41: 0.45× to 10×, in steps that grow with the distance (about 15% each)
            OperationRows.Add(Section, "Third-person distance", () => _zoom.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) + "×",
                direction => _zoom = ThirdPersonView.StepZoom(_zoom, direction));
            OperationRows.Toggle(Section, "Boom stops at the floor's edge", () => StopAtFloorEdge, v => StopAtFloorEdge = v);
            OperationRows.Choice(Section, "Scenery in the way", SceneryChoices, () => PullInAtScenery ? 1 : 0, v => PullInAtScenery = v == 1);
            OperationRows.Choice(Section, "See-through size", ThirdPersonView.SeeSizeNames, () => (int)SeeThroughSize, v => SeeThroughSize = (SeeThroughSize)v);
            OperationRows.Add(Section, "Camera lock (Tab)", () => CameraLocked ? "Locked: scenes don't take over" : "Off: scenes take over",
                _ => SetLock(!CameraLocked));
            // lane B41: the Free camera's field of view (it starts at the game camera's each time Free is entered)
            OperationRows.Number(Section, "Free camera field of view", () => _freeFovWanted, v => _freeFovWanted = v,
                ThirdPersonView.MinFov, ThirdPersonView.MaxFov, ThirdPersonView.FovStep, "0", "°");
            // lane B221: a run may start in a mode (--camera=game|free|third|first, --camera-lock): the checks' and the
            // benches' players, which take no key (the mode is still kept for the session only)
            if (CameraMath.ParseMode(GameSettings.Arg("camera")) is { } asked) Ask(asked);
            CameraLocked |= GameSettings.Flag("camera-lock");
        }

        private string ReadMode()
        {
            string name = CameraMath.Names[(int)Asked];
            return Suspended.Length > 0 ? $"{name} (game camera: {Suspended})" : name;
        }

        /// <summary>The operations menu's Mode row: the next (or previous) mode in the menu's order.</summary>
        internal void StepMode(int direction) => Ask((CameraMode)(((int)Asked + Math.Sign(direction) + 4) % 4));

        /// <summary>
        /// Lane B497: the Free camera key (F): Free, or back to the mode asked before it. The same <see cref="Ask"/>
        /// the operations menu's row goes through, so both say the same and draw the same.
        /// </summary>
        internal void ToggleFree() => Ask(FreeToggleTarget(Asked, _beforeFree));

        /// <summary>Lane B497: what the Free camera key asks for: Free, or (from Free) the mode asked before it.</summary>
        internal static CameraMode FreeToggleTarget(CameraMode asked, CameraMode before) =>
            asked != CameraMode.Free ? CameraMode.Free : before == CameraMode.Free ? CameraMode.Game : before;

        /// <summary>Lane B497: the mode asked before Free (the key's way back); kept for the session as the mode is.</summary>
        private static CameraMode _beforeFree = CameraMode.Game;

        /// <summary>Asks for <paramref name="mode"/> (the operations menu's row and the self-check).</summary>
        public void Ask(CameraMode mode)
        {
            if (mode == Asked) return;
            if (mode == CameraMode.Free) _beforeFree = Asked;
            Asked = mode;
            _clearSince = -1;
            Suspended = "";
            Debug.Log($"ffx cameras: mode {CameraMath.Names[(int)mode]} asked");
            OperationRows.Say(mode switch
            {
                CameraMode.Free => FreeHelp(),
                CameraMode.Third => "Third person: the mouse or right stick orbits, the wheel zooms; WASD walk. E confirm, Q cancel, R menu, Tab locks the camera.",
                CameraMode.First => "First person: the mouse or right stick looks; WASD walk. E confirm, Q cancel, R menu, Tab locks the camera.",
                _ => "The game's camera.",
            });
        }

        /// <summary>Lane B497: the Free help line, with the keys as bound (built on an ask, never per frame).</summary>
        private static string FreeHelp()
        {
            string f = FfxuKeys.KeyName(FfxuKeys.KeyOf(FfxuAction.FreeCamera)), p = FfxuKeys.KeyName(FfxuKeys.KeyOf(FfxuAction.PauseGame));
            return $"Free camera ({f} on and off): {f} pauses the game in the field (not in a battle), {p} pauses and resumes it. "
                + "WASD move, Q/E down and up, the mouse looks, the wheel zooms, Shift is faster.";
        }

#if UNITY_EDITOR
        /// <summary>Tests: the session's statics as a launch has them.</summary>
        internal static void ResetForTest()
        {
            Asked = CameraMode.Game;
            _beforeFree = CameraMode.Game;
            ForcedBattleFree = null;
            LeaderHiddenByMod = false;
        }
#endif

        private void OnDestroy()
        {
            _battleFree = _battleControl = false;
            Leave(CameraMode.Game);
            SyncVfxCullBypass(CameraMode.Game);
            if (Instance == this) Instance = null;
        }

        private void OnApplicationFocus(bool focused) { if (!focused) Lock(false); }

        /// <summary>Turns the camera lock on or off and says which (Tab, the operations menu's row).</summary>
        internal static void SetLock(bool on)
        {
            CameraLocked = on;
            Debug.Log($"ffx cameras: camera lock {(on ? "on" : "off")}");
            // lane B54: the lock's key as the player bound it (Tab by default)
            string key = FfxuKeys.KeyName(FfxuKeys.KeyOf(FfxuAction.CameraLock));
            OperationRows.Say(on ? $"Camera locked: {key} to let scenes take over." : $"Camera follows scenes: {key} to lock.");
            CameraNotice.Show(on ? $"Camera locked: {key} to let scenes take over" : $"Camera follows scenes: {key} to lock");
        }

        /// <summary>The mode was decided this frame (<see cref="Update"/>): <see cref="LateUpdate"/> places the camera.</summary>
        private bool _decided, _freeFromCamera;
        private long _decideTicks;
        /// <summary>Lane B462: this frame both asked and drawn the game's camera (Update returned early).</summary>
        private bool _gameOnly;

        /// <summary>
        /// Decides the mode drawn this frame (<see cref="Drawn"/>), before any LateUpdate: <see cref="StateView3D"/> (100)
        /// shows the characters by it (<see cref="GameStateView.OwnCamera"/>, lane B35), and decided in this component's
        /// LateUpdate (120) it reached them a frame late: entering an own mode, the characters the game's camera culled
        /// were missing for the first frame; leaving one (every talk, scene, battle or menu), they stood in the game's
        /// view for a frame. Update runs after <see cref="GameHost"/>'s, so the snapshot is this frame's.
        /// </summary>
        private void Update()
        {
            _decided = false;
            _gameOnly = false;
            var host = GameHost.Instance;
            var world = StateView3D.Instance;
            var camera = StateView3D.ClassicCamera;
            if (host == null || !host.Started || host.View.Current is not { } s || world == null || camera == null)
            {
                // no game to draw: let go of the hold, the input turn, the hidden leader and the cursor once
                _battleFree = _battleControl = false;
                if (Drawn != CameraMode.Game) { Leave(CameraMode.Game); Drawn = CameraMode.Game; _clearSince = -1; }
                SyncVfxCullBypass(CameraMode.Game);
                return;
            }
            // lane B41: Tab and E/Q/R are FFXU's while Third or First is asked (drawn or waiting on a scene)
            GameInput.OwnModeKeys = Asked is CameraMode.Third or CameraMode.First;
            // (not while another screen has the keys: the Esc menu, name entry, the room map; as LateUpdate's input)
            if (GameInput.OwnModeKeys && HasInput(host) && FfxuKeys.PressedFree(host, FfxuAction.CameraLock))
                SetLock(!CameraLocked);
            // lane B497: F (as bound): the free camera in the field, its controls in a battle (lane B528: whenever the
            // battle camera controls are on). The key's own state first: nothing else is read on a frame it isn't pressed.
            bool battle = s.World.Battle;
            bool fPressed = KeyWentDown(FfxuAction.FreeCamera) && HasInput(host) && FfxuKeys.PressedFree(host, FfxuAction.FreeCamera);
            // (a Free asked in the field and still drawn in a battle the game ran into: F leaves it, as in the field)
            bool fieldKey = FreeKeyIsTheFields(battle, Asked);
            if (fPressed && fieldKey) ToggleFree();
            if (_battleFree || fPressed && !fieldKey)
                StepBattleFree(host, s, fPressed && !fieldKey);
            if (Asked == CameraMode.Game && Drawn == CameraMode.Game && !_battleFree) { SyncVfxCullBypass(CameraMode.Game); CostMs = 0; _gameOnly = true; return; }
            long began = System.Diagnostics.Stopwatch.GetTimestamp();
            var view = host.View;
            (GameForward, GameRight) = GameYaw(s, view);
            var leader = FindLeader(view, world);
            var scene = new CameraMath.Scene
            {
                Battle = s.World.Battle,
                PlayerControl = SceneHold.PlayerControl(s.World), // lane B444: a held scene (a recorded sphere) is a scene
                Menu = MenuUp(s),
                Movie = Media.MovieView.Instance?.PictureVisible == true,
                Scene3d = s.Camera.Scene3d,
                Loading = s.World.MapChange || s.World.SceneLoading || s.World.MapLoading || world.MapLevel != s.World.Level,
                Leader = leader,
            };
            double now = Time.realtimeSinceStartupAsDouble;
            var effective = CameraMath.Settled(Asked, CameraMath.Effective(Asked, scene, CameraLocked), now, SettleSeconds, ref _clearSince);
            var why = CameraMath.Effective(Asked, scene, CameraLocked) != Asked ? Why(scene) : effective != Asked ? "settling" : "";
            // lane B497: the battle's free camera is drawn as Free (the game's battle runs on: no hold)
            if (_battleFree) { effective = CameraMode.Free; why = ""; }
            if (why != Suspended && why != "settling")
                Debug.Log(why.Length > 0 ? $"ffx cameras: {CameraMath.Names[(int)Asked]} gives way to the game's camera: {why}" : $"ffx cameras: {CameraMath.Names[(int)Asked]} may come back");
            Suspended = why;
            bool wasBypass = _vfxCullBypass;
            SyncVfxCullBypass(effective);
            Draw(effective, wasBypass);
            // lane B497: P (as bound) holds the game in Free (field or battle) and lets it run on
            if (PauseKeyCounts(Drawn) && KeyWentDown(FfxuAction.PauseGame) && HasInput(host)
                && FfxuKeys.PressedFree(host, FfxuAction.PauseGame))
                PressPause(host);
            _decideTicks = System.Diagnostics.Stopwatch.GetTimestamp() - began;
            _decided = true;
        }

        /// <summary>
        /// The mode drawn this frame becomes <paramref name="effective"/>: a mode left lets go of what it took (Free:
        /// its hold on the game and the player's input), Free entered takes them as its kind says (lane B497), and while
        /// Free is drawn the pause key is FFXU's alone (lane B520 item 2). This is the game's own transition (its last
        /// step in <see cref="Update"/>) and the wiring tests' (<see cref="StepBattleFreeForTest"/> and
        /// <see cref="LeaveForTest"/> drive it through the seam), so a test checks what Update does, not a copy of it.
        /// </summary>
        private void Draw(CameraMode effective, bool wasVfxBypass)
        {
            // (the field's Free and the battle's are entered apart: F holds the field, never a battle)
            if (effective != _was || effective == CameraMode.Free && _battleFree != _enteredBattleFree) { Leave(effective); Enter(effective, wasVfxBypass); }
            Drawn = effective;
            // lane B520 item 2: the pause key is FFXU's alone while Free is drawn (the next Poll withholds it)
            if (WithholdsPauseKey(Drawn)) GameInput.WithholdPauseKeyNow();
        }

        // ---- lane B497: the free camera's keys (F, P) and the battle's free camera ----------------------------------

        /// <summary>The action's key went down this frame (the cheap first test: nothing else is read without it).</summary>
        private static bool KeyWentDown(FfxuAction a)
        {
            var k = Keyboard.current;
            if (k == null) return false;
            var key = FfxuKeys.KeyOf(a);
            return key != Key.None && k[key].wasPressedThisFrame;
        }

        /// <summary>P (as bound) counts only while Free is drawn: the field's Free or a battle's free camera (the
        /// owner, 2026-12-17: P pauses and resumes in both).</summary>
        internal static bool PauseKeyCounts(CameraMode drawn) => drawn == CameraMode.Free;

        /// <summary>Lane B520 item 2: while Free is drawn (field or battle, controls on or off) the pause key is
        /// withheld from the game, so a press reaches FFXU's pause or the game's action, never both. The cameras ask
        /// after Poll (their Update), every frame Free is drawn: the next Poll takes the ask up before its key loop, so
        /// a key pressed on a later frame is withheld on its own press frame and a held one stays withheld until let go.
        /// Only the frame Free is first drawn has no ask yet (its Poll ran before Free was drawn).</summary>
        internal static bool WithholdsPauseKey(CameraMode drawn) => PauseKeyCounts(drawn);

        /// <summary>
        /// Whether F turning Free on also pauses the game (the owner, 2026-12-17): in the field yes, as P would; in a
        /// battle no, the battle runs on until P. F turning it off lets go only of the pause still held by it (or by
        /// P): a game P let run stays running.
        /// </summary>
        internal static bool EnterHolds(bool battleFree) => !battleFree;

        /// <summary>None of the player's input reaches the game: the field's Free always (P or not), the battle's
        /// free camera only while its controls are on.</summary>
        internal static bool HoldsInput(CameraMode drawn, bool battleFree, bool battleControl) =>
            drawn == CameraMode.Free && (!battleFree || battleControl);

        /// <summary>The toast shown: <see cref="ToastNone"/>, <see cref="ToastPaused"/> (Free holds the game, in the
        /// field or a battle; it comes first) or <see cref="ToastBattleControl"/> (the battle's free camera has the
        /// mouse and keys while the battle runs).</summary>
        internal static int ToastFor(CameraMode drawn, bool battleFree, bool battleControl, bool holding) =>
            drawn != CameraMode.Free ? ToastNone
            : holding ? ToastPaused
            : battleFree && battleControl ? ToastBattleControl : ToastNone;
        internal const int ToastNone = 0, ToastPaused = 1, ToastBattleControl = 2;
        /// <summary>The toast this frame (read by the UI's LateUpdate, after this component's Update).</summary>
        internal int Toast => ToastFor(Drawn, _battleFree, EffectiveBattleControl(_battleControl, _overdriveYield), _pause.Holding);

        /// <summary>P: holds the game in Free, or lets it run on (the input stays held from it either way).</summary>
        private void PressPause(GameHost host)
        {
            bool hold = _pause.Toggle(host);
            // (lane B497 review: a hold the game refused is taken back and not claimed; the line says so)
            Debug.Log(_pause.Refused
                ? $"ffx cameras: free camera holds nothing: the game would not change its pause (pause key, {host.Game?.LastError ?? "the game is not running"})"
                : $"ffx cameras: free camera {(hold ? "holds the game" : "lets the game run")} (pause key)");
            // a shared battle refuses the hold and only the log used to say so: the same sentence on screen
            NotePauseRefusal(_pause.Refused, host.Game?.LastError);
        }

        /// <summary>The pause key's refusal, on screen. A plain sentence when the game gave no reason.</summary>
        internal static string PauseRefusalNotice(string? lastError) =>
            string.IsNullOrEmpty(lastError) ? "The game would not pause." : lastError;

        /// <summary>Shows <see cref="PauseRefusalNotice"/> when the game refused the pause key. A test drives this
        /// without a running game.</summary>
        internal static void NotePauseRefusal(bool refused, string? lastError)
        {
            if (!refused) return;
            CameraNotice.Show(PauseRefusalNotice(lastError));
        }

        /// <summary>For the self-test: what the pause key does, without a key.</summary>
        internal void PressPauseForTest() { if (PauseKeyCounts(Drawn) && GameHost.Instance is { } host) PressPause(host); }

        /// <summary>Lane B520 item 5: P through the seam host, without a key or a drawn mode to gate it (the wiring
        /// test drives F, P and the battle's end together).</summary>
        internal void PressPauseForTest(IFreeCamPauseHost host)
        {
            _pause.Toggle(host);
            // the seam has no LastError; the live path passes the game's sentence
            NotePauseRefusal(_pause.Refused, null);
        }

        /// <summary>
        /// One step of the battle's free camera: <paramref name="free"/> (the camera is the player's, drawn as Free)
        /// and <paramref name="control"/> (the mouse and keys move it). F turns the controls on (the camera taken from
        /// the battle's) and off (the camera stays where it was left). The option switched off, the battle's end
        /// (its results), a game over or leaving the battle drop both: the next battle starts on the game's cameras.
        /// </summary>
        internal static (bool Free, bool Control) BattleFreeStep(bool free, bool control, bool option, bool inBattle,
            bool battleOver, bool fPressed)
        {
            if (!option || !inBattle || battleOver) return (false, false);
            if (!fPressed) return (free, control);
            return control ? (true, false) : (true, true);
        }

        /// <summary>Swordplay, Bushido, Fury and Slots need the battle's keys. The player's control choice is kept;
        /// this is only whether the camera may hold them this frame.</summary>
        internal static bool OverdriveTakesKeys(bool windowOpen, bool showing) => windowOpen || showing;

        /// <summary>Battle-free controls are off while an Overdrive window is up, so its presses reach the game.</summary>
        internal static bool EffectiveBattleControl(bool control, bool overdriveOpen) => control && !overdriveOpen;

        private static bool OverdriveWindowOpen()
        {
            var screens = UI.Battle.Overdrive.OverdriveScreens.Current;
            return screens != null && OverdriveTakesKeys(screens.Window.Open, screens.Showing);
        }

        /// <summary>A test names the window instead of reading <see cref="UI.Battle.Overdrive.OverdriveScreens"/>.</summary>
        internal void ApplyOverdriveYieldForTest(bool open) => ApplyOverdriveYield(open);

        /// <summary>
        /// While an Overdrive window is up, the battle's free camera does not hold the keys (UBC-3). The player's
        /// choice (<see cref="_battleControl"/>) stays, and comes back when the window closes. Ui renders the window
        /// in LateUpdate before this component, so the next poll already has the keys released.
        /// </summary>
        private void ApplyOverdriveYield(bool? forcedOpen = null)
        {
            bool open = _battleFree && (forcedOpen ?? OverdriveWindowOpen());
            if (!_battleFree || !_enteredBattleFree)
            {
                _overdriveYield = false;
                return;
            }
            bool changed = open != _overdriveYield;
            // a steady frame with the window closed leaves the hold where Enter and F put it
            if (!changed && !open) return;
            _overdriveYield = open;
            bool hold = HoldsInput(CameraMode.Free, battleFree: true, EffectiveBattleControl(_battleControl, open));
            if (HoldAllInput != hold) HoldAllInput = hold;
            if (changed) BlockHeld();
            if (!changed || !_battleControl) return;
            if (open)
            {
                Debug.Log("ffx cameras: battle free camera lets the keys through (an overdrive window)");
                CameraNotice.Show("Overdrive has the keys; the free camera waits.");
            }
            else Debug.Log("ffx cameras: battle free camera has the keys again (the overdrive window closed)");
        }

        /// <summary>The battle's free camera: <c>--battle-free-camera=on|off</c> or the self-test's, for the run (there is no saved
        /// setting since lane B528; the battle camera controls still gate it).</summary>
        internal static bool? ForcedBattleFree
        {
            get
            {
                if (!_forcedBattleFreeRead)
                {
                    _forcedBattleFreeRead = true;
                    string? arg = GameSettings.Arg("battle-free-camera");
                    _forcedBattleFree = arg != null ? UserSettings.Switch(arg, false)
                        : GameSettings.Flag("selftest-battle-free-camera") || GameSettings.Arg("selftest-battle-free-camera") != null ? true : (bool?)null;
                }
                return _forcedBattleFree;
            }
            set { _forcedBattleFreeRead = true; _forcedBattleFree = value; }
        }
        private static bool? _forcedBattleFree;
        private static bool _forcedBattleFreeRead;

        /// <summary>
        /// Lane B528: F in a battle works whenever the battle camera controls are on (their bar is the way back
        /// to the game's cameras, and shows "free" while the camera is the player's); the separate "Battle free
        /// camera" setting (lane B497) is gone. <c>--battle-free-camera=on|off</c> still forces it for a run.
        /// </summary>
        internal static bool BattleFreeAvailable =>
            UI.Battle.BattleCameraBar.Enabled && (ForcedBattleFree ?? true);

        /// <summary>Lane B528 item 2: the toast when F (or the bar's Free button) is refused in a battle.</summary>
        internal static string RefusalText() =>
            "Free camera in battle needs Settings \u203a Game \u203a Battle camera controls";

        /// <summary>
        /// Review of lane B528: refused for the run (<c>--battle-free-camera=off</c>), the controls on. No refusal of F in
        /// a battle is silent.
        /// </summary>
        internal const string ForcedOffText = "Free camera in battle is off for this run: started with --battle-free-camera=off";

        /// <summary>
        /// Lane B528 item 3: where the Free camera key is the field's toggle and where it is the battle's step:
        /// outside a battle always, and in a battle while Free is asked (a Free asked in the field and still drawn
        /// when the game ran into it: F leaves it, as in the field). Update and the bar's Free button both ask this,
        /// so the button does what F does where it is pressed.
        /// </summary>
        internal static bool FreeKeyIsTheFields(bool battle, CameraMode asked) => !battle || asked == CameraMode.Free;

        private bool _battleFree, _battleControl, _enteredBattleFree, _overdriveYield;
        /// <summary>The battle's camera is the player's (drawn as Free), and whether its controls are on.</summary>
        internal bool BattleFree => _battleFree;
        internal bool BattleControl => _battleControl;
        /// <summary>
        /// For the battle bar: the battle's camera is the player's now. One state for its indicator, its Free button
        /// and its Auto button (lane B547, review of lane B528): true for the battle's free camera, and for a Free
        /// asked in the field and still drawn when the game ran into the battle (lane B497: there the camera is the
        /// player's as well, and F leaves it, as in the field).
        /// </summary>
        internal static bool BattleFreeNow => Instance is { } modes && BattleCameraIsThePlayers(modes._battleFree, Asked);
        /// <summary>The rule behind <see cref="BattleFreeNow"/>: the battle's free camera, or Free asked.</summary>
        internal static bool BattleCameraIsThePlayers(bool battleFree, CameraMode asked) => battleFree || asked == CameraMode.Free;
        /// <summary>The battle's free camera has the mouse and keys: the battle's menus take no pointer pick.</summary>
        internal static bool BattleInputTaken => Instance is { } modes && modes._battleControl && !modes._overdriveYield;

        /// <summary>
        /// The battle bar picked a camera or Auto (or its step key): back to the game's cameras, from the battle's free
        /// camera and from a Free asked in the field and carried into the battle alike (lane B547: the bar says
        /// "Camera · free" for both, so Auto is the way back from both; F leaves the field's as it always did).
        /// </summary>
        internal static void DropBattleFree()
        {
            if (Instance is not { } modes) return;
            bool wasFree = modes._battleFree;
            modes._battleFree = modes._battleControl = false;
            // the field's Free asks the mode asked before it; Update's next step draws that (and lets its hold go)
            if (Asked == CameraMode.Free) modes.ToggleFree();
            if (wasFree) Debug.Log("ffx cameras: battle free camera dropped (a camera of the battle's picked)");
        }

        /// <summary>For the self-test: what F does in a battle, without a key.</summary>
        internal void PressBattleFreeForTest()
        {
            if (GameHost.Instance is { View: { Current: { } s } } host) StepBattleFree(host, s, true);
        }

        private void StepBattleFree(GameHost host, Api.Snapshot s, bool fPressed) =>
            StepBattleFreeCore(s, fPressed, host.Game?.LoadAvailability == GameOverAvailability);

        /// <summary>
        /// Lane B528 item 3: the battle bar's Free button in the game: what F does where it is pressed (Update's rule,
        /// <see cref="FreeKeyIsTheFields"/>), this frame's snapshot and game-over read off the host as Update reads them.
        /// </summary>
        internal void ToggleBattleFree()
        {
            if (GameHost.Instance is not { View: { Current: { } s } } host) return;
            if (FreeKeyIsTheFields(s.World.Battle, Asked)) ToggleFree();
            else StepBattleFree(host, s, fPressed: true);
        }

        /// <summary>Lane B528 item 3: what the bar's Free button does, without a click: F through the seam, Update's
        /// transition included.</summary>
        internal void ToggleBattleFreeForTest(IFreeCamPauseHost host, Api.Snapshot s)
        {
            if (!FreeKeyIsTheFields(s.World.Battle, Asked)) { StepBattleFreeForTest(host, s, fPressed: true); return; }
            // the field's toggle: Free is drawn while it is asked; left, a battle draws the game's camera
            _host = host;
            ToggleFree();
            Draw(Asked == CameraMode.Free ? CameraMode.Free : CameraMode.Game, wasVfxBypass: false);
        }

        /// <summary>Lane B520 item 5: one step of the battle's free camera through the seam (a test): the game over
        /// is named instead of read off the host. Update's transition follows in the same call, as it does in a frame:
        /// the camera drawn is Free from F on, so its input follows the controls.</summary>
        internal void StepBattleFreeForTest(IFreeCamPauseHost host, Api.Snapshot s, bool fPressed, bool gameOver = false)
        {
            _host = host;
            StepBattleFreeCore(s, fPressed, gameOver);
            // the mode Update would settle on in a battle: the free camera on, or a Free asked in the field, is drawn
            // as Free; else the game's camera (Third and First give way in a battle)
            Draw(_battleFree || Asked == CameraMode.Free ? CameraMode.Free : CameraMode.Game, wasVfxBypass: false);
        }

        private void StepBattleFreeCore(Api.Snapshot s, bool fPressed, bool gameOver)
        {
            // Lane B528 item 2: F pressed in a battle and refused says why, never silent: the battle camera controls
            // are off (the toast names the setting), or the run was started with --battle-free-camera=off.
            if (fPressed && s.World.Battle && !_battleFree && !BattleFreeAvailable)
                CameraNotice.Show(UI.Battle.BattleCameraBar.Enabled ? ForcedOffText : RefusalText());
            // the battle's end and a game over are read only while the camera is the player's
            bool over = _battleFree && (s.Menus.BattleEnd.Open || gameOver);
            var (free, control) = BattleFreeStep(_battleFree, _battleControl, BattleFreeAvailable, s.World.Battle, over, fPressed);
            if (free == _battleFree && control == _battleControl) return;
            bool wasControl = _battleControl;
            _battleFree = free;
            _battleControl = control;
            Debug.Log($"ffx cameras: battle free camera {(free ? control ? "controls on" : "controls off (the camera stays)" : "dropped")}");
            // the camera already drawn: only the input changes (entering and leaving Free set it otherwise)
            if (free && _enteredBattleFree)
            {
                HoldAllInput = HoldsInput(CameraMode.Free, true, control);
                // what the player still holds (WASD) stays from the battle until let go
                if (wasControl && !control) BlockHeld();
            }
        }
        /// <summary><see cref="FfxGame.LoadAvailability"/> while a battle's game over runs.</summary>
        private const int GameOverAvailability = 11;

        /// <summary>The mouse, keys and sticks are the modes' (no other screen holds them).</summary>
        private static bool HasInput(GameHost host) => FfxuKeys.HotkeysFree(host) && !OperationsMenu.Open
            && UI.Ui.Instance?.Pause.Blocking != true && UI.Ui.Instance?.NameEntry?.Open != true && !MapView.Active;

        private void LateUpdate()
        {
            if (!_decided)
            {
                // lane B462: the game's camera drawn, but KoFraming (applied in StateView3D's LateUpdate, before this
                // one) may have moved it: its camera-attached effects follow the drawn camera then, at once
                if (_gameOnly && GameHost.Instance is { Started: true } gameHost && StateView3D.ClassicCamera is { } drawnCamera)
                {
                    SyncVfxCullBypass(CameraMode.Game);
                    SyncOwnVfxCamera(gameHost.Game, CameraMode.Game, drawnCamera);
                }
                return;
            }
            if (GameHost.Instance is not { View: { Current: { } s } view } host || StateView3D.ClassicCamera is not { } camera) return;
            // after Ui's LateUpdate has drawn the Overdrive window: release its keys before this frame's look reads them
            ApplyOverdriveYield();
            long began = System.Diagnostics.Stopwatch.GetTimestamp() - _decideTicks;
            var effective = Drawn;
            if (_freeFromCamera && effective == CameraMode.Free)
            {
                var t = camera.transform;
                var e = t.rotation.eulerAngles;
                _freePosition = t.position; _yaw = e.y; _pitch = Normal(e.x); _freeFov = _freeFovWanted = camera.fieldOfView;
            }
            _freeFromCamera = false;
            float dt = Mathf.Min(Time.unscaledDeltaTime, .1f);
            // the mouse, keys and sticks are the mode's only while no other screen holds them (F12's panel and its fields,
            // the save screens, name entry, the room map, this menu): otherwise the cursor stays free for that screen
            bool input = HasInput(host);
            // lane B41: with the camera lock off, a choice window or the cloister skip's offer frees the cursor to click
            var ui = UI.Ui.Instance;
            bool clickable = ui != null && (ui.Messages?.Choices != null || ui.Cloister?.OfferVisible == true);
            // lane B497: the battle's free camera takes the mouse and keys only while its controls are on.
            // an Overdrive window suspends that hold (the choice itself stays, and returns when the window closes)
            bool battleControl = EffectiveBattleControl(_battleControl, _overdriveYield);
            bool own = input && effective != CameraMode.Game && (!_battleFree || battleControl);
            CursorFreed = own && !CameraMath.CursorLocked(true, CameraLocked, clickable);
            Lock(own && !CursorFreed);
            // a check's close-up (StateView3D.CloseUp) holds the camera; the mode still decides who is shown
            if (StateView3D.Instance is { CloseUp: not null }) effective = CameraMode.Game;
            switch (effective)
            {
                case CameraMode.Free: Free(host, camera, dt, input && (!_battleFree || battleControl)); break;
                case CameraMode.Third: Third(camera, dt, input, s); break;
                case CameraMode.First: EnsureWalk(s); First(camera, dt, input, view); break;
            }
            // lane B393: supply the drawn own-camera view matrix to pppFpLoop so camera-attached VFX
            // (e.g. Sanubia's sand sphere, rain, snow, infinite shells) and drawMdl 0x10 winding tests match the drawn camera.
            // B462 review: the bypass is asked again first: on the frame an own mode hands back to Game, Update saw last
            // frame's KoFraming.Adjusting (off in own modes), but StateView3D's snapped framing has moved the camera since
            // (Drawn, not a close-up's Game: Update's own answer, so a held close-up doesn't flip the bypass every frame)
            SyncVfxCullBypass(Drawn);
            SyncOwnVfxCamera(host.Game, effective, camera);
            // lane B41: with the camera lock on, First person stays through talks and scenes; the leader is turned only while the player walks
            TurnLeader(SceneHold.PlayerControl(s.World) ? effective : CameraMode.Game, host);
            // the input turn for the next frame's poll: the view's forward taken into the game camera's
            // (lane B41: only while the player walks: with the camera lock on, a talk's choices keep their own arrows)
            GameInput.OwnModeDrawn = effective is CameraMode.Third or CameraMode.First;
            GameInput.Turn = effective is CameraMode.Third or CameraMode.First && SceneHold.PlayerControl(s.World)
                ? CameraMath.TurnFor(CameraMath.Flat(camera.transform.forward), CameraMath.Flat(camera.transform.right), GameForward, GameRight)
                : GameInput.TurnIdentity;
            long camTicks = System.Diagnostics.Stopwatch.GetTimestamp() - began;
            TelemetryProbe.AddTicks(TelemetryPart.Cameras, camTicks);
            double ms = camTicks * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            CostMs = CostMs <= 0 ? ms : CostMs + (ms - CostMs) * .05;
        }

        // ---- the game's state ---------------------------------------------------------------------------------------

        /// <summary>A menu over the field: the game's (field menu, shops, sphere grid, save screens, its Esc menu) or
        /// FFXU's (the PC menu, the room map, a save screen).</summary>
        private static bool MenuUp(Api.Snapshot s)
        {
            var m = s.Menus;
            if (m.MainMask != 0 || s.SphereGrid.Open || m.EscMenu || UI.SaveLoadView.MachineShowsScreen(m.SaveState)) return true;
            if (UI.Ui.Instance is { } ui && (ui.Pause.Blocking || ui.OwnedSaveKind != 0 || ui.SavesPageOpen)) return true;
            return MapView.Active;
        }

        private string Why(in CameraMath.Scene s) =>
            s.Battle ? "battle" : s.Movie ? "movie" : s.Menu ? "menu" : s.Loading ? "room change" : !s.Scene3d ? "2D room"
            : !s.Leader ? "no leader" : !s.PlayerControl ? "scene" : "settling";

        /// <summary>The directions the game steers by (<c>MsCameraGetYaw</c>: its camera's look on the ground) and its
        /// right: the drawn game camera's, the transform the characters are placed by; the camera channel's look-at minus
        /// eye (its right a quarter clockwise, as Unity's) when there is no drawn camera.</summary>
        private static (Vector2, Vector2) GameYaw(Api.Snapshot s, GameStateView view)
        {
            if (view.Camera() is { } frame)
            {
                var rotation = frame.Transform.Rotation;
                Vector2 forward = CameraMath.Flat(rotation * Vector3.forward), right = CameraMath.Flat(rotation * Vector3.right);
                if (forward != Vector2.zero && right != Vector2.zero) return (forward, right);
            }
            var c = s.Camera;
            var f = CameraMath.Flat(GameStateView.FieldPoint(c.Target) - GameStateView.FieldPoint(c.Eye));
            return (f, new Vector2(f.y, -f.x));
        }

        /// <summary>Lane mp-scene-actors: a mod hides the leader (API 69), and the game itself would show him
        /// (<see cref="LeaderVeil"/>; <see cref="GameHost"/> says so each frame).</summary>
        internal static bool LeaderHiddenByMod { get; set; }

        /// <summary>
        /// Whom the own cameras follow, as an index of <paramref name="actors"/>; -1 for nobody. The leader drawn, or
        /// hidden by a mod only. Lane B41: during a talk or cutscene with the camera lock on (<paramref name="locked"/>) the
        /// game may stop marking the party leader as the player's: the one followed <paramref name="before"/> (a slot) is
        /// kept while it is still shown.
        /// </summary>
        internal static int LeaderIn(GameStateView.ActorFrameList actors, bool locked, int before)
        {
            bool anyPlayer = false;
            foreach (var f in actors) if (f.Actor.Player && Follows(f)) { anyPlayer = true; break; }
            for (int i = 0; i < actors.Count; i++)
            {
                var f = actors[i];
                if (Follows(f) && (f.Actor.Player || !anyPlayer && locked && before >= 0 && f.Actor.Slot == before)) return i;
            }
            return -1;
        }

        private static bool Follows(in GameStateView.ActorFrame f) =>
            f.Shown || LeaderHiddenByMod && f.Actor.Player && LeaderVeil.Hides(f.Actor);

        /// <summary>The party leader followed now (<see cref="LeaderIn"/>): its place (interpolated), height and eyes.</summary>
        private bool FindLeader(GameStateView view, StateView3D world)
        {
            var actors = view.Actors();
            int at = LeaderIn(actors, CameraLocked, LeaderSlot);
            if (at >= 0)
            {
                var f = actors[at];
                var a = f.Actor;
                if (a.Slot != LeaderSlot || _leader == null || _leader.Model != a.Model) _eyeBone = -1;
                LeaderSlot = a.Slot;
                LeaderPosition = f.Root.Origin;
                _leader = a; _leaderPrevious = f.Previous; _leaderAlpha = f.Alpha;
                // the body's size: its farthest bone from its place, the largest seen of this model, measured again a few
                // times a second. The highest bone above its place (as before) is small while it swims, lies or crouches,
                // and a first look then kept the boom short for the rest of the session (owner, 2026-12-05).
                // (lane B41, from the B39 review: only the elements the drawn skin follows; Tidus's element 111, an
                // attach point 22 units up, made him 28 tall against about 18 drawn and the boom half as long again)
                bool known = _heights.TryGetValue(a.Model, out float height);
                if (!known || Time.frameCount >= _heightCheck)
                {
                    _heightCheck = Time.frameCount + 15;
                    var used = SkinnedElements(a);
                    float now = Reach(a, used);
                    // lane B166: a replacement is at least as tall as its own head (the game's skeleton may be shorter)
                    if (MappedEye(a, out var head)) now = Mathf.Max(now, (head - f.Root.Origin).magnitude);
                    bool valid = now > 2 && now < 400;
                    if (!known) height = valid ? now : DefaultHeight;
                    else if (valid && now > height) height = now;
                    // kept only once the skin is known and the reach is valid: never cache the DefaultHeight fallback
                    // (it is taller than Tidus/Yuna/Rikku and would block real measurements forever)
                    if (used != null && valid) _heights[a.Model] = height;
                }
                LeaderHeight = height;
                return true;
            }
            LeaderSlot = -1;
            _leader = _leaderPrevious = null;
            return false;
        }

        /// <summary>The highest bone's height (and place) of a character, between its last two updates.</summary>
        private static float TopBone(Api.Actor a, Api.Actor? previous, float alpha, out Vector3 top) => TopBone(a, previous, alpha, out top, out _);

        /// <summary>How far the character's farthest bone is from its place: its height standing, its length lying.</summary>
        private static float Reach(Api.Actor a, bool[]? used)
        {
            var origin = GameStateView.FieldTransform(a.World).Origin;
            float best = 0;
            for (int i = 0; i < a.Bones.Count; i++)
                if (CameraMath.Counts(used, i))
                    best = Mathf.Max(best, (GameStateView.BonePoint(a.World, a.Bones[i].Matrix) - origin).sqrMagnitude);
            return Mathf.Sqrt(best);
        }

        /// <summary>One bone's place, between the character's last two updates.</summary>
        private static Vector3 BoneAt(Api.Actor a, Api.Actor? previous, float alpha, int bone)
        {
            var p = GameStateView.BonePoint(a.World, a.Bones[bone].Matrix);
            return previous != null && previous.Bones.Count == a.Bones.Count
                ? Vector3.Lerp(GameStateView.BonePoint(previous.World, previous.Bones[bone].Matrix), p, alpha) : p;
        }

        private static float TopBone(Api.Actor a, Api.Actor? previous, float alpha, out Vector3 top, out int at)
        {
            top = GameStateView.FieldTransform(a.World).Origin;
            float best = float.NegativeInfinity;
            at = -1;
            for (int i = 0; i < a.Bones.Count; i++)
            {
                var p = GameStateView.BonePoint(a.World, a.Bones[i].Matrix);
                if (p.y > best) { best = p.y; at = i; top = p; }
            }
            if (at >= 0 && previous != null && previous.Bones.Count == a.Bones.Count)
                top = Vector3.Lerp(GameStateView.BonePoint(previous.World, previous.Bones[at].Matrix), top, alpha);
            return at >= 0 ? best : top.y;
        }

        // ---- entering and leaving ---------------------------------------------------------------------------------------

        private void SyncVfxCullBypass(CameraMode mode)
        {
            bool want = CameraMath.BypassVfxCull(mode, GameStateView.GameCameraCull || NoVfxCullBypass || ForceNoVfxCullBypass,
                KoFraming.Adjusting);
            if (!want && _ownVfxCameraSent)
            {
                _ownVfxCameraSent = false;
                GameHost.Instance?.Game?.SetOwnVfxCamera(false, null);
            }
            if (want == _vfxCullBypass) return;
            var game = GameHost.Instance?.Game;
            if (want && game == null) return;
            _vfxCullBypass = want;
            game?.SetFxCullBypass(want);
        }

        private void SyncOwnVfxCamera(FfxGame? game, CameraMode effective, Camera? camera)
        {
            bool want = _vfxCullBypass && camera != null && game != null && CameraMath.SendDrawnCamera(effective,
                GameStateView.GameCameraCull || NoVfxCullBypass || ForceNoVfxCullBypass, NoOwnVfxCamera || ForceNoOwnVfxCamera,
                KoFraming.Adjusting);
            if (want && CameraMath.BuildFieldViewMatrix(camera!.transform.position, camera.transform.forward, camera.transform.up, _ownVfxView))
            {
                game!.SetOwnVfxCamera(true, _ownVfxView);
                _ownVfxCameraSent = true;
            }
            else if (_ownVfxCameraSent)
            {
                _ownVfxCameraSent = false;
                game?.SetOwnVfxCamera(false, null);
            }
        }

        private void Enter(CameraMode mode, bool wasVfxBypass)
        {
            _was = mode;
            switch (mode)
            {
                case CameraMode.Free:
                    // the pose is taken in LateUpdate, once StateView3D has put the game's camera on it this frame
                    _freeFromCamera = true;
                    _enteredBattleFree = _battleFree;
                    if (!EnterHolds(_battleFree))
                    {
                        // lane B497: F in a battle leaves the battle running (P pauses it); the player's input is
                        // the camera's only while its controls are on
                        HoldAllInput = HoldsInput(CameraMode.Free, true, _battleControl);
                        break;
                    }
                    if (WiringHost is { } host)
                    {
                        // in the game the host is GameHost: the step below reads its game; through a seam there is none
                        bool alreadyPaused = _host == null && GameHost.Instance?.Game?.IsPaused == true;
                        _pause.Enter(host, battleFree: false);
                        // lane B110: if we just entered Free from Game (turning the cull bypass on), run one game
                        // update before parking so field effects outside the game camera populate the frozen capture.
                        if (!alreadyPaused && !wasVfxBypass && _vfxCullBypass && _host == null)
                            GameHost.Instance?.Game?.Step(1);
                    }
                    HoldAllInput = true;
                    break;
                case CameraMode.Third:
                case CameraMode.First:
                    // start looking where the game looked; First person that turns the leader starts where the leader
                    // faces, so entering it doesn't turn him
                    if (GameForward != Vector2.zero) _yaw = Mathf.Atan2(GameForward.x, GameForward.y) * Mathf.Rad2Deg;
                    if (mode == CameraMode.First && TurnsLeader && _leader != null && float.IsFinite(_leader.Yaw))
                        _yaw = Mathf.Repeat(CameraMath.ViewYawForHeading(_leader.Yaw), 360);
                    _pitch = mode == CameraMode.Third ? 15 : 0;
                    _hasPivot = _hasEye = false;
                    break;
            }
            Debug.Log($"ffx cameras: drawing {CameraMath.Names[(int)mode]}" + (Suspended.Length > 0 ? $" ({Asked} waits: {Suspended})" : ""));
        }

        /// <summary>Lane B520 item 5: enter or leave a mode through the seam (a test), by the transition Update makes
        /// (<see cref="Draw"/>): Free entered holds the game (the field) and takes the input; left, both are let go and
        /// what the player still holds stays from the game until let go. The rest of leaving (the hidden leader, the
        /// room colliders) is what Leave does in the game too.</summary>
        internal void LeaveForTest(IFreeCamPauseHost host, CameraMode mode)
        {
            _host = host;
            Draw(mode, wasVfxBypass: false);
        }

        private void Leave(CameraMode next)
        {
            if (_was == CameraMode.Free)
            {
                // lane B497: leaving Free lets go of its own pause only (F's or P's); a game P let run stays running
                _pause.Leave(WiringHost);
                _enteredBattleFree = false;
                HoldAllInput = false;
                // what the player still holds stays from the game until let go
                BlockHeld();
            }
            if (next != CameraMode.First) { Unhide(); StopTurningLeader(); }
            if (next != CameraMode.Third) { _room.Clear(); _hasBoom = false; BoomPulledIn = 0; SeeThroughFade.Off(); }
            if (next is not (CameraMode.Third or CameraMode.First)) { GameInput.Turn = GameInput.TurnIdentity; GameInput.OwnModeDrawn = false; }
            if (next == CameraMode.Game) Lock(false);
            _was = next;
        }

        private void Lock(bool on)
        {
            if (on == _locked) return;
            _locked = on;
            Cursor.lockState = on ? CursorLockMode.Locked : CursorLockMode.None;
        }

        private static float Normal(float degrees) => Mathf.DeltaAngle(0, degrees);

        // ---- looking and moving -------------------------------------------------------------------------------------

        /// <summary>The look this frame from the mouse (moved while locked) and the right stick, clamped to the
        /// looking mode's own pitch limits (lane B458: the free camera takes nearly the whole range).</summary>
        private void Look(float dt, (float Min, float Max) pitch)
        {
            var mouse = Mouse.current;
            if (mouse != null && _locked)
            {
                var d = mouse.delta.ReadValue();
                _yaw += d.x * LookDegreesPerPixel;
                _pitch -= d.y * LookDegreesPerPixel;
            }
            if (!ModWindowInput.RightStick && Gamepad.current is { } pad) // lane B610: a stick that scrolls a mod window turns nothing
            {
                var r = pad.rightStick.ReadValue();
                if (r.sqrMagnitude > .04f) { _yaw += r.x * PadLookDegrees * dt; _pitch -= r.y * PadLookDegrees * .6f * dt; }
            }
            _yaw = Mathf.Repeat(_yaw, 360);
            _pitch = Mathf.Clamp(_pitch, pitch.Min, pitch.Max);
        }

        private void Free(GameHost host, Camera camera, float dt, bool input)
        {
            if (input)
            {
                Look(dt, PitchLimits(CameraMode.Free));
                var k = Keyboard.current;
                var move = Vector3.zero;
                bool fast = false;
                if (k != null)
                {
                    move.z += (FfxuKeys.HeldFree(host, k, FfxuAction.MoveForward) ? 1 : 0) - (FfxuKeys.HeldFree(host, k, FfxuAction.MoveBack) ? 1 : 0);
                    move.x += (FfxuKeys.HeldFree(host, k, FfxuAction.MoveRight) ? 1 : 0) - (FfxuKeys.HeldFree(host, k, FfxuAction.MoveLeft) ? 1 : 0);
                    move.y += (FfxuKeys.HeldFree(host, k, FfxuAction.FreeUp) ? 1 : 0) - (FfxuKeys.HeldFree(host, k, FfxuAction.FreeDown) ? 1 : 0);
                    fast = k.shiftKey.isPressed;
                }
                // lane B41: the wheel narrows or widens the view (owner, 2026-12-05: "in freecam, scrolling should change FoV")
                if (Wheel() is var wheel && wheel != 0) _freeFovWanted = ThirdPersonView.WheelFov(_freeFovWanted, wheel);
                if (Gamepad.current is { } pad)
                {
                    var l = pad.leftStick.ReadValue();
                    if (l.sqrMagnitude > .04f) { move.x += l.x; move.z += l.y; }
                    move.y += (ModWindowInput.RightTrigger ? 0 : pad.rightTrigger.ReadValue()) - (ModWindowInput.LeftTrigger ? 0 : pad.leftTrigger.ReadValue());
                    fast |= FfxuKeys.PadHeldFree(host, pad, FfxuKeys.PadLeftStick);
                }
                var rotation = Quaternion.Euler(_pitch, _yaw, 0);
                var flat = Quaternion.Euler(0, _yaw, 0);
                float speed = FreeSpeed * Mathf.Max(1, LeaderHeight / DefaultHeight) * (fast ? FastFactor : 1);
                _freePosition += (rotation * new Vector3(0, 0, move.z) + flat * new Vector3(move.x, 0, 0) + Vector3.up * move.y) * speed * dt;
            }
            _freeFov = Mathf.Lerp(_freeFov, _freeFovWanted, CameraMath.Follow(dt, .08f));
            Place(camera, _freePosition, Quaternion.Euler(_pitch, _yaw, 0), _freeFov);
        }

        private void Third(Camera camera, float dt, bool input, Api.Snapshot s)
        {
            if (input)
            {
                Look(dt, PitchLimits(CameraMode.Third));
                if (Wheel() is var wheel && wheel != 0) _zoom = ThirdPersonView.WheelZoom(_zoom, wheel);
            }
            EnsureWalk(s);
            float h = LeaderHeight;
            // the pivot is the leader's upper chest, from its pose: 85% of the way from its place up to its highest bone
            // (its head standing; its body while it swims or lies), so the view centres on the body, never the feet
            var target = LeaderPosition + Vector3.up * (h * .85f);
            if (_leader != null && _leader.Bones.Count > 0)
            {
                TopBone(_leader, _leaderPrevious, _leaderAlpha, out var top);
                target = new Vector3(LeaderPosition.x, Mathf.Lerp(LeaderPosition.y, top.y, .85f), LeaderPosition.z);
            }
            if (!PinOrbitForTest) _pivot = _hasPivot ? Vector3.Lerp(_pivot, target, CameraMath.Follow(dt, .1f)) : target;
            _hasPivot = true;
            float pitch = Mathf.Clamp(_pitch, -10, 70);
            var wanted = CameraMath.Orbit(_pivot, _yaw, pitch, h * ThirdBoomHeights * _zoom);
            Vector3 at;
            float full;
            if (PinOrbitForTest)
            {
                // B503 (DecalFlickerSelfTest): a pinned orbit draws exactly the pose the test set this
                // frame — no follow drift, no boom easing, no floor/scenery clamps.
                at = wanted;
                full = (wanted - _pivot).magnitude;
                _boom = full;
                _hasBoom = true;
                BoomPulledIn = 0;
            }
            else
            {
                // the boom stops at the floor's edge (the walk mesh), and in front of the room's own plants, rocks and
                // overhangs (its triangles): pulled in at once, let out again slowly so it doesn't pump
                // past the floor's edge the boom still keeps clear of the floor below it (the room's triangles stop it at walls)
                at = CameraMath.ClampBoom(_pivot, wanted, _floor, StopAtFloorEdge ? 0 : float.PositiveInfinity, h * .2f, h * .6f);
                _room.Tick(StateView3D.Instance);
                full = (at - _pivot).magnitude;
                // lane B41: see-through (the default) keeps the boom whole; the scenery in the way fades instead
                float reach = PullInAtScenery ? Mathf.Max(_room.Reach(_pivot, at, h * .12f), Mathf.Min(full, h * .3f)) : full;
                // see-through: the boom is the whole distance at once (the zoom's own steps); pulled in: in at once, out slowly
                _boom = !_hasBoom || reach < _boom || !PullInAtScenery ? reach : Mathf.Lerp(_boom, reach, CameraMath.Follow(dt, .35f));
                _hasBoom = true;
                BoomPulledIn = full - _boom;
            }
            if (full > 1e-4f) at = _pivot + (at - _pivot) * (Mathf.Min(_boom, full) / full);
            Place(camera, at, Quaternion.LookRotation(_pivot - at, Vector3.up), ThirdFov);
            if (PullInAtScenery) SeeThroughFade.Off();
            else SeeThroughFade.Set(camera, at, Chest, LeaderPosition.y, h, SeeThroughSize);
        }

        /// <summary>The leader's chest: the see-through fade's far end and the self-check's target (60% of its height).</summary>
        internal Vector3 Chest => LeaderPosition + Vector3.up * (LeaderHeight * .6f);

        private void First(Camera camera, float dt, bool input, GameStateView view)
        {
            if (input) Look(dt, PitchLimits(CameraMode.First));
            var eye = LeaderPosition + Vector3.up * (LeaderHeight * .9f);
            if (_leader != null && _leader.Bones.Count > 0)
            {
                // the eye bone: the highest one, picked again a few times a second (it changes only with the pose's
                // big moves); between picks only that bone is read
                if (_eyeBone < 0 || _eyeBone >= _leader.Bones.Count || Time.frameCount >= _eyeBonePick)
                {
                    _eyeBone = EyeBone(_leader, out bool skinned);
                    _eyeBonePick = Time.frameCount + 15;
                    if (OldEye) TopBone(_leader, null, 0, out _, out _eyeBone);
                    else if (!skinned) _eyeBone = -1; // the model isn't drawn yet: the place-and-height guess below, asked again
                }
                if (MappedEye(_leader, out var mappedEye))
                {
                    eye = mappedEye;
                    EyeAbove = eye.y - LeaderPosition.y;
                }
                else if (_eyeBone >= 0)
                {
                    // the top of the skull (the highest bone the skin follows) is about eye level: Tidus's is 15.9 units up
                    // standing, his hair's tips 18.2
                    eye = BoneAt(_leader, _leaderPrevious, _leaderAlpha, _eyeBone);
                    if (OldEye) eye -= Vector3.up * (LeaderHeight * .06f);
                    EyeAbove = eye.y - LeaderPosition.y;
                }
            }
            _eye = _hasEye ? Vector3.Lerp(_eye, eye, CameraMath.Follow(dt, .04f)) : eye;
            _hasEye = true;
            var rotation = Quaternion.Euler(_pitch, _yaw, 0);
            // a little ahead of the head, so its own neck and hair stay behind the near plane
            Place(camera, _eye + rotation * Vector3.forward * (LeaderHeight * .08f), rotation, FirstFov);
            Hide(view);
        }

        /// <summary>For a before-and-after picture only: <c>--first-eye-old</c> puts the eye where it was before the owner's
        /// 2026-12-05 report (the highest element of all, less 6% of the reach).</summary>
        private static readonly bool OldEye = GameSettings.Flag("first-eye-old");
        /// <summary>The First person eye's height above the leader's place (units; for the self-check and the log).</summary>
        internal float EyeAbove { get; private set; }
        // per model: which of the game's skeleton elements the drawn skin follows (the snapshot sends every element, and
        // the ones no skin uses, such as attach and effect points, can stand well above the head)
        private readonly Dictionary<string, bool[]> _skinnedElements = new Dictionary<string, bool[]>();
        private readonly HashSet<string> _eyeLogged = new HashSet<string>();
        private float[] _heightsScratch = new float[0];

        /// <summary>Which of the leader's skeleton elements its drawn skin follows (per model, kept once found), or null
        /// while the model isn't drawn yet.</summary>
        private bool[]? SkinnedElements(Api.Actor a)
        {
            var world = StateView3D.Instance;
            string visual = world?.VisualModelName(a.Slot) ?? a.Model;
            string cacheKey = Looks.ModelDetail.ModelDetailSettings.PoolKey(a.Model, visual);
            if (_skinnedElements.TryGetValue(cacheKey, out var used)) return used;
            // lane B166: read through the rig seam (the same rule, moved: Animation.ClassicRigView.SkinnedElements)
            if (world?.RigView(a.Slot) is not { } rig) return null;
            used = rig.SkinnedElements(a.Bones.Count);
            if (used == null) return null;
            _skinnedElements[cacheKey] = used;
            return used;
        }

        /// <summary>
        /// Lane B166: a replacement's eye is its own <c>Head</c> socket as drawn (the shown model's head, whatever its
        /// skeleton). False in Classic and Remastered without one: the eye stays the highest skinned element (lane B39).
        /// </summary>
        private static bool MappedEye(Api.Actor a, out Vector3 eye)
        {
            eye = default;
            if (StateView3D.Instance?.RigView(a.Slot) is { Mapped: true } rig
                && rig.SocketFrame(Animation.CanonicalRig.SocketHead, out eye, out _))
            {
                Animation.RigReadAudit.NoteCameraEyeMapped();
                return true;
            }
            return false;
        }

        /// <summary>
        /// The leader's eye bone: the highest of the elements its drawn skin follows (the owner, 2026-12-05: the view sat
        /// about a foot above Tidus's eyes when it took the highest element of all). <paramref name="skinned"/> is false
        /// while the model isn't drawn yet; the highest element of all is returned then.
        /// </summary>
        private int EyeBone(Api.Actor a, out bool skinned)
        {
            float topAll = TopBone(a, null, 0, out _, out int all);
            skinned = false;
            if (SkinnedElements(a) is not { } used) return all;
            float origin = GameStateView.FieldTransform(a.World).Origin.y;
            if (_heightsScratch.Length < a.Bones.Count) _heightsScratch = new float[a.Bones.Count];
            for (int i = 0; i < a.Bones.Count; i++) _heightsScratch[i] = GameStateView.BonePoint(a.World, a.Bones[i].Matrix).y;
            int at = CameraMath.HighestUsedBone(_heightsScratch, a.Bones.Count, used);
            if (at < 0) return all;
            float best = _heightsScratch[at];
            skinned = true;
            if (_eyeLogged.Add(a.Model))
                Debug.Log(string.Format(System.Globalization.CultureInfo.InvariantCulture,
                    "ffx cameras: first person eye for {0}: skinned bone {1} at {2:F2} units up (the highest element of all: {3} at {4:F2})",
                    a.Model, at, best - origin, all, topAll - origin));
            return at;
        }

        /// <summary>The wheel this frame, from every mouse (not only the last one used: a second mouse, or the self-check's
        /// virtual one on a box whose own mouse moved, turns it too). None of it over a mod window (lane B610).</summary>
        private static float Wheel()
        {
            if (ModWindowInput.Wheel) return 0;
            float sum = 0;
            foreach (var d in InputSystem.devices) if (d is Mouse m) sum += m.scroll.ReadValue().y;
            return sum;
        }

        private static void Place(Camera camera, Vector3 position, Quaternion rotation, float fov)
        {
            camera.transform.SetPositionAndRotation(position, rotation);
            camera.fieldOfView = fov;
            camera.ResetProjectionMatrix();
        }

        // ---- the leader turned to the view (lane B39) ------------------------------------------------------------------

        /// <summary>First person turns the leader (Settings › Controls; <c>--first-person-turn=on|off</c> for a run).</summary>
        internal static bool TurnsLeader => ForcedTurn ?? UserSettings.Current.FirstPersonTurnsLeader;
        private static bool? _forcedTurn;
        private static bool _forcedRead;
        internal static bool? ForcedTurn
        {
            get
            {
                if (!_forcedRead) { _forcedRead = true; _forcedTurn = GameSettings.Arg("first-person-turn") switch { "on" => true, "off" => false, _ => (bool?)null }; }
                return _forcedTurn;
            }
            set { _forcedRead = true; _forcedTurn = value; }
        }
        private bool _turning;
        /// <summary>The heading asked of the game this frame (radians, the game's direction; NaN: none).</summary>
        internal float AskedHeading { get; private set; } = float.NaN;
        /// <summary>For the self-check only: a heading asked while Third person is drawn (NaN: none).</summary>
        internal float TestHeading = float.NaN;

        /// <summary>
        /// In First person the leader, standing, turns to face where the view looks: the game's direction for the
        /// view's yaw is handed to the game thread each frame (<see cref="Interop.FfxGame.SetPlayerHeading"/>), which
        /// writes it only while the player stands with the control; the game then turns the leader at its own rate.
        /// Walking needs nothing: the input turn already walks him where the view looks. Every other mode, and a
        /// suspended First person (a menu, a message, a scene, a battle), asks nothing, so he keeps his heading.
        /// </summary>
        private void TurnLeader(CameraMode effective, GameHost host)
        {
            // the self-check's clip: the same turn asked from Third person, so it can be seen from behind
            bool test = effective == CameraMode.Third && !float.IsNaN(TestHeading);
            if (!test && (effective != CameraMode.First || !TurnsLeader) || host.Game is not { } game) { StopTurningLeader(); return; }
            AskedHeading = test ? TestHeading : CameraMath.HeadingForViewYaw(_yaw);
            _turning = game.SetPlayerHeading(true, AskedHeading);
        }

        private void StopTurningLeader()
        {
            AskedHeading = float.NaN;
            if (!_turning) return;
            _turning = false;
            GameHost.Instance?.Game?.SetPlayerHeading(false, 0);
        }

        // ---- the room's walls -------------------------------------------------------------------------------------------

        private void EnsureWalk(Api.Snapshot s)
        {
            string level = s.World.Level;
            int map = s.World.Map;
            if (level == _walkLevel && map == _walkMap)
            {
                if (_walkLoading is { IsCompleted: true } done)
                {
                    (_walk, _exits) = done.IsCompletedSuccessfully ? done.Result : (null, Array.Empty<MapExit>());
                    _walkLoading = null;
                    Debug.Log(_walk != null ? $"ffx cameras: {level}: the walls are the walk mesh's ({_walk.OpenTriangles} open triangles, {_exits.Length} exits, cells of {_walk.FieldRect.z / _walk.FieldSize:F1} units)"
                        : $"ffx cameras: {level}: no walk mesh ({done.Exception?.GetBaseException().Message ?? "none in the map's data"}): the boom is not clamped");
                }
                return;
            }
            _walkLevel = level; _walkMap = map; _walk = null; _exits = Array.Empty<MapExit>();
            if (GameHost.Instance?.Game is not { } game || level.Length == 0) return;
            _walkLoading = ReadWalls(game, level, map);
        }

        /// <summary>
        /// The room's walls and exits, read on a frame worker. A method of its own, called only when a room is first
        /// seen: the lambda takes the room with it, and C# makes a method's closure on entering the method that holds
        /// the lambda. In <see cref="EnsureWalk"/>, on every frame of the first and third person views, that was every
        /// frame (48 B a frame; lane B378).
        /// </summary>
        private Task<(WalkGeometry?, MapExit[])> ReadWalls(FfxGame game, string level, int map) => FrameWorkers.Run(() =>
        {
            var data = MapData.Parse(game.ClassicMapGameData(level), map);
            return (data?.Walk != null ? WalkGeometry.Build(data.Walk, null, WallFieldSize) : null, data?.Exits ?? Array.Empty<MapExit>());
        });

        // ---- the leader hidden in first person ------------------------------------------------------------------------

        private void Hide(GameStateView view)
        {
            var world = StateView3D.Instance;
            if (world == null) return;
            if (LeaderSlot != _hiddenSlot) { Unhide(); _hiddenSlot = LeaderSlot; _hideScanFrame = 0; }
            // models attach late and weapons come and go: look again a few times a second
            if (Time.frameCount < _hideScanFrame) return;
            _hideScanFrame = Time.frameCount + 10;
            foreach (var f in view.Actors())
            {
                bool mine = f.Actor.Slot == LeaderSlot || f.Actor.Parent == LeaderSlot && LeaderSlot >= 0;
                if (!mine || world.ActorRoot(f.Actor.Slot) is not { } root) continue;
                root.GetComponentsInChildren(true, _scan);
                foreach (var r in _scan)
                    if (!r.forceRenderingOff) { r.forceRenderingOff = true; _hidden.Add(r); }
            }
        }

        private void Unhide()
        {
            foreach (var r in _hidden) if (r != null) r.forceRenderingOff = false;
            _hidden.Clear();
            _hiddenSlot = -1;
        }
    }
}
