// Ported from gd-ffx (https://github.com/yutamago/gd-ffx, commit dc64581), godot/src/StateView3D.cs.
// Copyright (c) the gd-ffx contributors. Licensed under MIT OR Apache-2.0
// (see THIRD-PARTY-NOTICES.md). Changes for Unity: glTFast scenes and Transform-based skinning.
#nullable enable
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using FFXU.Api;
using FFXU.Gd;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using Snapshot = FFXU.Api.Snapshot;
using Camera = UnityEngine.Camera;

namespace FFXU.Runtime
{
    [DefaultExecutionOrder(100)]
    public sealed partial class StateView3D : MonoBehaviour
    {
        private readonly CancellationTokenSource _cancel = new();
        private ClassicLibrary? _library;
        private Camera? _camera;
        private ClassicLibrary.Instance? _map, _parked;
        private readonly SkinMirrorCull _mapMirrorCull = new();
        private string _parkedLevel = "", _loadingLevel = "";
        private string _mapAssetLevel = "", _parkedAssetLevel = "", _loadingAssetLevel = "";
        private Task<ClassicLibrary.Instance?>? _loadingMap;
        private ClassicLibrary.Asset? _loadingAsset;
        // False once OnDestroy has started, so a late instantiate cannot Unload after the library is disposed.
        private bool _mapLoadsLive = true;
        private string _mapUnloadLater = "";
        private readonly MapLayers _layers = new();
        // lane B19: the shown 3D map's texture animations (null: it has none), and both kinds for the checks
        private TextureAnimations? _mapAnimations;
        internal TextureAnimations? MapAnimations => _mapAnimations;
        internal TextureAnimations? LayerAnimations => _layers.Animations;
        /// <summary>Checks only (lane B249): the shown room's 2D layers.</summary>
        internal MapLayers MapLayersForChecks => _layers;
        private readonly MapPrefetch _prefetch = new();
        private readonly Dictionary<(uint, int), MapObjectEntry> _objectNodes = new();
        private readonly Dictionary<uint, SceneObject> _previousObjects = new();
        private static readonly int MorphId = Shader.PropertyToID("_Morph"), UvOffsetId = Shader.PropertyToID("_UvOffset");
        private readonly MaterialPropertyBlock _morphBlock = new();
        private readonly Dictionary<Renderer, (int Kind, Vector2 Last)> _morphs = new();
        private Effects.UpdateCursor _animationCursor = Effects.UpdateCursor.Start;
        private string _animationLevel = "";
        private readonly Dictionary<ushort, ActorNode> _actors = new();
        private readonly Dictionary<ushort, (uint start, int updates)> _deathFades = new();
        private string _deathFadeLevel = "";
        private readonly List<ushort> _missing = new();
        private readonly HashSet<ushort> _liveSlots = new();
        private readonly List<(string Name, ActorNode Node)> _actorPool = new();
        private readonly PoseBatch _poseBatch = new(); // lane B77: Burst character posing batch
        private readonly HiddenParts _hidden = new(); // lane B22
        /// <summary>Lane B22, for before/after pictures: <c>--no-hidden-parts</c> draws every part, as before.</summary>
        private readonly bool _noHiddenParts = GameSettings.Flag("no-hidden-parts");
        private readonly VfxActorDraws _vfxActors = new(); // lane B181: VFX-drawn / mesh-alpha characters (aeon KO/dismiss/summon)
        /// <summary>Lane B181, for before/after pictures: <c>--no-vfx-actors</c> hides VFX-drawn actors when <c>Actor.Drawn</c> is false.</summary>
        private readonly bool _noVfxActors = GameSettings.Flag("no-vfx-actors");
        private readonly MeshMatrixDraws _meshMatrices = new(); // lane B419: off-world characters and graphicAddMeshMatrix draws (Mimics, weapon trails)
        /// <summary>Lane B419, for before/after pictures: <c>--no-mesh-matrices</c> disables off-world suppression and graphicAddMeshMatrix draws.</summary>
        internal bool DisableMeshMatrices = GameSettings.Flag("no-mesh-matrices");
        /// <summary>Lane B419: per-frame mesh-matrix draw manager (for diagnostics and self-tests).</summary>
        internal MeshMatrixDraws MeshMatrices => _meshMatrices;
        private Func<ushort, (ClassicLibrary.Instance? Instance, bool Active, int Layer)>? _meshMatrixLookup;
        private readonly ActorStoneLook _stoneLook = new(); // lane B193: game HSV pass and Remastered stone surface for petrified fighters
        private readonly CharacterTextureAnimations _charTexAnim = new(); // lane B324: per-character texture animation overlays
        /// <summary>Lane B193: true when the character in <paramref name="slot"/> is currently petrified.</summary>
        internal bool IsSlotPetrified(ushort slot) => _stoneLook.IsPetrified(slot);
        /// <summary>Lane B193: per-actor HSV/stone look controller (for diagnostics and self-tests).</summary>
        internal ActorStoneLook StoneLook => _stoneLook;
        /// <summary>Lane B324: per-actor character texture animation overlay controller (for diagnostics and self-tests).</summary>
        internal CharacterTextureAnimations CharTexAnim => _charTexAnim;
        private long _decoded = -1;
        private bool _lookBlends;
        private float _globalTime = -1;
        private BesaidTest? _test;
        private readonly bool _noMorph = GameSettings.Flag("no-morph");
        /// <summary><c>--no-hold</c>: show the map the moment it is ready, as before (the pop-in check's before clip).</summary>
        private readonly bool _noHold = GameSettings.Flag("no-hold");
        /// <summary><c>--no-load-hold</c>: do not pause game updates while a room loads (diagnostic toggle).</summary>
        private readonly bool _noLoadHold = GameSettings.Flag("no-load-hold");
        private readonly RoomLoadHold _loadHold = new();
        private readonly PauseHolds.Owner _loadHoldPauseOwner = new("room load");
        private GameHost? _loadHoldHost;
        private bool _waitingForFfxuAssets;
        private int _lastIncomingComing;
        private bool _fxHoldLogged;
        private string _incomingTrackLevel = "";
        private long _incomingEnterUpdate = -1;
        // lane B88: the shown map's sky renderers, the look's own clear colour, and the SkyToggle state applied
        private readonly List<Renderer> _sky = new();
        private Color _lookBackground = Color.black;
        private int _skyApplied = -1;
        // lane B120 (clear-gaps): far-scenery skirts and below-horizon empty-depth fill for own cameras
        private readonly bool _noClearGaps = GameSettings.Flag("no-clear-gaps");
        private HorizonFillPass? _horizonFill;
        private int _clearGapsApplied = -1;
        private readonly Dictionary<string, List<Task<ClassicLibrary.Instance?>>> _staging = new();
        private readonly List<(string Name, ActorNode Node)> _ready = new();
        private readonly List<ActorNode> _spareLoads = new();
        private double _wantShow = -1;
        private double _levelSince = -1;
        private string _holdLevel = "";
        private bool _holdLogged;
        private bool _everShown;
        private int _placedSeen = -1;
        private bool _placedGrew;
        private double _placedStableSince = -1;
        private int _revealFrame = -1;
        private string _revealLevel = "";
        private const double HoldLimit = 8;
        public string MapLevel { get; private set; } = "";
        /// <summary>
        /// Lane B329: the archive level path loaded for <see cref="MapLevel"/> after language substitution
        /// (e.g. <c>/map/hiku/hiku22/</c> for English when <see cref="MapLevel"/> is <c>/map/hiku/hiku21/</c>).
        /// </summary>
        internal string MapAssetLevel => _mapAssetLevel;
        /// <summary>
        /// The room is drawn from the game's 2D layers only, without a 3D map: a painted backdrop without depth, with
        /// B11's side fills beside it (Kilika's inn, ptkl14; lane B93: no underwater look there).
        /// </summary>
        public bool LayersOnly => _map == null && _layers.HasLayers && !_layers.RebuiltDrawing;
        /// <summary>Lane B395: a 3D map is loaded. A 2D room (layers only) and a room still loading are not.</summary>
        public bool Has3dMap => _map != null;
        /// <summary>Lane R13: the painted room is drawn rebuilt in 3D (planes at the layers' depths, the walk-mesh floor).</summary>
        public bool RoomRebuilt => _layers.RebuiltDrawing;
        /// <summary>
        /// Lane B149: true when the shown room has a 3D shadow-receiving floor (an active rebuilt walk-mesh floor, a
        /// pure 3D map, or a hybrid 3D+2D map with a non-prop 3D floor receiver). Hybrid rooms whose 3D model holds only
        /// small props (<c>slik04</c>, <c>swin04</c>) return false whenever the rebuild is not drawing.
        /// </summary>
        public bool HasShadowFloor =>
            (_layers.RebuiltDrawing && (_layers.Rebuilt?.HasActiveFloor ?? false))
            || (_map != null && (!_layers.HasLayers || Looks.ShadowSettings.Has3DFloorReceiver(_map.Parts)));
        /// <summary>Lane R13: the shown painted room's rebuild (for checks), or null.</summary>
        internal Rooms3D.RebuiltRoom? RebuiltRoom => _layers.Rebuilt;
        /// <summary>Lane B88: the shown map's sky renderers (<see cref="SkyToggle"/>), for the check.</summary>
        internal IReadOnlyList<Renderer> SkyRenderers => _sky;
        /// <summary>Lane B88: the shown map's sky meshes by name, for the log.</summary>
        internal string SkyNames()
        {
            var names = new List<string>(_sky.Count);
            foreach (var r in _sky) if (r != null) names.Add(r.name);
            return string.Join(", ", names);
        }
        /// <summary>Lane B26: the drawn room's parts (none while no room is drawn), for the third-person camera's
        /// view past the scenery.</summary>
        internal IReadOnlyList<ClassicLibrary.Part> MapParts => _map != null ? _map.Parts : (IReadOnlyList<ClassicLibrary.Part>)System.Array.Empty<ClassicLibrary.Part>();
        /// <summary>Lane B427: the parked field map's level and parts list (non-null while a pre-battle map stays alive).</summary>
        internal string ParkedMapLevel => _parkedLevel;
        internal IReadOnlyList<ClassicLibrary.Part>? ParkedMapParts => _parked != null && _parked.Root != null ? _parked.Parts : null;
        /// <summary>Lane B339: the active map instance (used by Cid's airship CTB avatar).</summary>
        internal ClassicLibrary.Instance? MapInstance => _map;
        /// <summary>The classic library (B8's loading showcase reads what it already holds).</summary>
        internal ClassicLibrary? Library => _library;
        public (int Models, int PosedBones) Posed { get; private set; }
        public (int Meshes, int Moved) Morphed { get; private set; }
        public int ObjectsPlaced { get; private set; }
        public int ObjectsUnmatched { get; private set; }
        public int ModelsPending { get; private set; }
        /// <summary>For the checks (lane R11): whether lane B95's room-load hold holds the game while the room loads.</summary>
        internal bool LoadHolding => _loadHold.Holding;
        /// <summary>
        /// Characters the game had placed (drawn, with a model) on a room's first frame who were not drawing yet.
        /// Empty when the room waited for them. <c>--no-hold</c> is the old reveal, for the before clip.
        /// </summary>
        public readonly List<string> PopIns = new();
        /// <summary>How long the last reveal waited for characters after the map was otherwise ready, in milliseconds (0: nothing missing).</summary>
        public double RevealHoldMs { get; private set; }
        public static StateView3D? Instance { get; private set; }
        /// <summary>A room load hold keeps the game until its room is in (the screen is not that room's yet).</summary>
        internal bool LoadHeld => _loadHold.Holding;
        public static Camera? ClassicCamera => Instance?._camera;
        /// <summary>Lane B186: un-interpolated 16:9 game View-Projection matrices (logical clip space, before
        /// CameraModes overrides) for the current and previous game snapshots, so FrameBuffer draws can recover
        /// exact per-vertex distortion offsets matching <c>Capture.Update</c> without 30 Hz interpolation drift.</summary>
        internal static Matrix4x4 GameViewProjection { get; private set; } = Matrix4x4.identity;
        internal static bool HasGameViewProjection { get; private set; }
        private static long _gameVpCurrentUpdate = -1, _gameVpPreviousUpdate = -1;
        private static Matrix4x4 _gameVpPrevious = Matrix4x4.identity;
        internal static bool IsGameCameraActive => Instance != null && Instance.CloseUp == null && !Cameras.KoFraming.Adjusting && !Cameras.DuelFraming.Active
            && (Cameras.CameraModes.Instance is not { } m || m.Drawn == Cameras.CameraMode.Game);

        internal static Matrix4x4 WorldToCameraOf(Vector3 origin, Quaternion rotation) =>
            Matrix4x4.Scale(new Vector3(1f, 1f, -1f)) * Matrix4x4.Rotate(Quaternion.Inverse(rotation)) * Matrix4x4.Translate(-origin);

        internal static Matrix4x4 GameViewProjectionFor(long captureUpdate) =>
            captureUpdate >= 0 && captureUpdate == _gameVpPreviousUpdate ? _gameVpPrevious : GameViewProjection;

        private static Matrix4x4 SnapshotGameVp(FFXU.Api.Camera cam, float near)
        {
            var t = GameStateView.CameraTransform(cam.World);
            float squeeze = cam.Squeezed ? 4f / 3f : 1f;
            float far = CameraFarClip(cam.Far * GameStateView.Scale);
            var proj = Viewport.Projection(Viewport.For(Viewport.GameAspect), cam.FovY, squeeze,
                new Vector2(cam.ShiftX, cam.ShiftY), cam.Squeezed ? cam.OffsetY : 0f, near, far);
            return proj * WorldToCameraOf(t.Origin, t.Rotation);
        }
        /// <summary>Lane B22, for the checks only: when set, the camera looks from <c>From</c> at <c>At</c> instead of the game's view.</summary>
        internal (Vector3 From, Vector3 At)? CloseUp;
        /// <summary>Lanes B90/B116: optional field of view (degrees) while <see cref="CloseUp"/> is active (default 30).</summary>
        internal float CloseUpFov = 30f;
        public bool HideCharacters { get; private set; }
        // lane B116: tracks LiveLook + ModelDetailSettings revisions so Smooth hands swaps live without restart.
        private int _detailLookRev = -1, _detailSettingsRev = -1;
        private bool _detailMeshSyncPending, _detailHair;
        // lane B231: tracks room, look, model-detail and battle transitions so ModelBounds drops stale swapped entries.
        private string _boundsLevel = "";
        private int _boundsLookRev = -1, _boundsSettingsRev = -1;
        private bool _boundsInBattle;
        // lane B85: reserve party slots temporarily staged on HiddenLayer for battle Party-swap (0xa) portraits
        private readonly HashSet<ushort> _portraitReserveSlots = new();
        private readonly HashSet<ushort> _reserveRestApplied = new();
        // lane B145: each staged reserve member's idle clip (null: none, rest pose), chosen when it is staged
        private readonly Dictionary<ushort, ReserveIdle.Clip?> _reserveClips = new();
        private readonly List<ushort> _reserveClipDrop = new();
        private ReserveIdle.Clock _reserveClock;
        // lane B272: each staged reserve holder's every SkeletonNode_N (gear attach elements, claws' joints)
        private readonly Dictionary<ushort, ReserveHolderCache> _reserveHolderCache = new();
        // lane B284: the reserve members' worn gear, loaded by FFXU (the game loads none for a member who starts in reserve)
        private readonly UI.Battle.ReserveGearStage _reserveGearStage = new();
        private readonly HashSet<ushort> _reserveHolderNodes = new();
        private readonly HashSet<ushort> _reserveWeaponPlaced = new();
        /// <summary>Lane B284: the reserve gear stage (the portraits draw its pieces; the checks read it).</summary>
        internal UI.Battle.ReserveGearStage ReserveGear => _reserveGearStage;

        private sealed class ReserveHolderCache
        {
            public ClassicLibrary.Instance? Instance;
            public readonly Dictionary<int, Transform> AllBones = new();
            public readonly List<(Transform Target, int Element)> ExtraBones = new();
            /// <summary>Lane B511: the portrait's figure by the rules every menu shares (null on the model's own skeleton).</summary>
            public UI.MenuFigure? Figure;
            public Animation.RetargetClipPose? RetargetClip => Figure?.Retarget;
        }

        /// <summary>Lane B145, for the cost check: reserve members hold their last pose instead of playing on.</summary>
        internal static bool ReserveIdleBenchOff;
        /// <summary>Lane B145, for the checks: how many reserve poses were played (it stops when the swap screen shuts).</summary>
        internal static long ReserveIdlePlays;

        internal bool IsPortraitReserveSlot(ushort slot) => _portraitReserveSlots.Contains(slot);

        /// <summary>True while a staged reserve slot is still waiting for its background clip read (prevents T-pose flash).</summary>
        internal bool IsReserveIdlePending(ushort slot) => _portraitReserveSlots.Contains(slot) && !_reserveRestApplied.Contains(slot);

        internal void SetPortraitReserveSlots(IReadOnlyList<int>? slots, IReadOnlyList<uint>? gear = null)
        {
            if (slots == null || slots.Count == 0)
            {
                if (_portraitReserveSlots.Count > 0)
                {
                    _portraitReserveSlots.Clear(); _reserveRestApplied.Clear(); _reserveClips.Clear();
                    _reserveHolderCache.Clear();
                }
                _reserveGearStage.HideAll();
                _reserveClock.Detach();
                return;
            }
            _reserveGearStage.SetWants(slots, gear);
            _portraitReserveSlots.Clear();
            for (int i = 0; i < slots.Count; i++)
                if (slots[i] >= 0 && slots[i] <= ushort.MaxValue) _portraitReserveSlots.Add((ushort)slots[i]);
            _reserveRestApplied.IntersectWith(_portraitReserveSlots);
            if (_reserveClips.Count > 0 || _reserveHolderCache.Count > 0)
            {
                _reserveClipDrop.Clear();
                foreach (var k in _reserveClips.Keys) if (!_portraitReserveSlots.Contains(k)) _reserveClipDrop.Add(k);
                foreach (var k in _reserveHolderCache.Keys)
                    if (!_portraitReserveSlots.Contains(k) && !_reserveClipDrop.Contains(k)) _reserveClipDrop.Add(k);
                for (int i = 0; i < _reserveClipDrop.Count; i++) ClearReserveSlot(_reserveClipDrop[i]);
            }
        }

        private void ClearReserveSlot(ushort slot)
        {
            _reserveRestApplied.Remove(slot);
            _reserveClips.Remove(slot);
            _reserveHolderCache.Remove(slot);
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            var host = GameHost.Instance;
            if (host != null && !GameSettings.Flag("no-game")) host.gameObject.AddComponent<StateView3D>();
        }
        private void Awake()
        {
            Instance = this;
            HasGameViewProjection = false;
            GameViewProjection = Matrix4x4.identity;
            _gameVpCurrentUpdate = -1;
            _gameVpPreviousUpdate = -1;
            _gameVpPrevious = Matrix4x4.identity;
            HideCharacters = GameSettings.Flag("hide-actors");
            _test = GameSettings.Flag("selftest-effects-battle") ? null : BesaidTest.Create(this);
        }
        private void StartCamera()
        {
            // Keep the no-game scaffold in Boot; it is not part of the live world or captures.
            var scaffold = FindFirstObjectByType<Boot>();
            if (scaffold != null) scaffold.gameObject.SetActive(false);
            _camera = Camera.main;
            if (_camera == null) _camera = new GameObject("Classic Camera").AddComponent<Camera>();
            if (BesaidTest.WantsShot && !GameSettings.Flag("selftest-effects-battle"))
            {
                foreach (var overlay in FindObjectsByType<StateOverlay>(FindObjectsSortMode.None)) overlay.enabled = false;
                foreach (var overlay in FindObjectsByType<FpsOverlay>(FindObjectsSortMode.None)) overlay.enabled = false;
                foreach (var document in FindObjectsByType<UnityEngine.UIElements.UIDocument>(FindObjectsSortMode.None)) document.enabled = false;
                foreach (var canvas in FindObjectsByType<Canvas>(FindObjectsSortMode.None)) canvas.enabled = false;
            }
            else if (_test == null) gameObject.AddComponent<ClassicFrameTimes>();
            ClassicMaterials.EnsureGlobals();
            _camera.clearFlags = CameraClearFlags.SolidColor;
            _camera.backgroundColor = Color.black;
            _camera.allowHDR = false;
            Looks.AntiAliasing.AntiAliasingRuntime.SyncCamera(_camera);
            _camera.nearClipPlane = NearFor(-1, true); // LateUpdate sets the game's own near plane (lane B163)
            // Layer 31 is the showcase and a character claimed for the next room. Skip it here: the loading
            // screen also clears it, but only after it has staged a model, and not at all with the screen off.
            _camera.cullingMask &= ~(1 << HiddenLayer);
            // lane R13: a rebuilt painted room's flat layers wait here, out of sight (B51's side fill still captures them)
            _camera.cullingMask &= ~(1 << Rooms3D.RebuiltRoom.FlatLayer);
            var additional = _camera.GetUniversalAdditionalCameraData();
            additional.renderPostProcessing = false;
            additional.requiresColorOption = CameraOverrideOption.On;
        }
        /// <summary>
        /// Clamps the game camera's far plane (<c>c.Far</c>: 65,536 on normal fields, 131,072 on wide scenes;
        /// Zanarkand sky domes extend past 33,000–53,000 units from the origin) while guarding against bad values.
        /// </summary>
        internal static float CameraFarClip(float gameFar) =>
            float.IsFinite(gameFar) ? Mathf.Clamp(gameFar, 100f, 200000f) : 65536f;

        /// <summary>The near plane FFXU's own camera modes draw with (third person, first person, free), and the
        /// floor under the game camera's own value in <see cref="NearFor"/> (lane B163). Debug cameras that are not
        /// the room camera (the room graph's) set their own.</summary>
        internal const float OwnModeNear = .5f;

        /// <summary>
        /// Lane B163: the near plane to draw with. The game camera uses the game's own (<c>gameNear</c>, read from its
        /// PCamera; 1 on the fields), unknown (≤ 0 or not finite) as 1: effects the game lays across the camera, such as
        /// lchb13's light shafts, pass between 0.5 and 1 in front of it and covered the view at FFXU's old 0.5. FFXU's
        /// own camera modes keep <see cref="OwnModeNear"/> (a boom close to walls). The game's value is floored at that
        /// old 0.5: mtgz00 reads under 0.01 for a frame while its camera changes, which would cost the depth buffer its
        /// precision against a far plane of 65,536.
        /// </summary>
        internal static float NearFor(float gameNear, bool gameCamera) =>
            !gameCamera ? OwnModeNear : float.IsFinite(gameNear) && gameNear > 0 ? Mathf.Clamp(gameNear, OwnModeNear, 100f) : 1f;

        private void LateUpdate()
        {
            long telemetryStart = TelemetryProbe.Begin();
            long poseTicks = 0L;
            try
            {
                LateUpdateCore(out poseTicks);
            }
            finally
            {
                if (telemetryStart != 0L)
                {
                    long total = System.Diagnostics.Stopwatch.GetTimestamp() - telemetryStart;
                    TelemetryProbe.AddTicks(TelemetryPart.PoseCloth, poseTicks);
                    TelemetryProbe.AddTicks(TelemetryPart.World, Math.Max(0L, total - poseTicks));
                }
            }
        }

        private void LateUpdateCore(out long poseTicks)
        {
            poseTicks = 0L;
            var host = GameHost.Instance;
            if (host == null) return;
            _test?.Tick(host);
            if (!host.Started || host.Game == null) return;
            if (_library == null)
            {
                // Localized opening text needs the archive before a world snapshot exists.
                if (host.GameDirectory is not string path) return;
                _library = new ClassicLibrary(host.Game, path, Paths.Classic);
            }
            if (host.View.Current is not { } s) return;
            if (_camera == null) StartCamera();
            _library.Poll();
            DebugTools.AeonModelCache.TickPreload(_library, s, MapLevel, _loadHold.Holding);
            // lane B414 review: the party's preload waits for the aeons' (unchanged since B392) to end, so the two never
            // compete for the library and each logs its own memory figure
            if (DebugTools.AeonModelCache.PreloadDone || DebugTools.AeonModelCache.Disabled)
                DebugTools.PartyModelCache.TickPreload(_library, s, MapLevel, _loadHold.Holding);
            PollBattleHair();
            var view = host.View;
            DecideWalk(view, s); // lane B483: who the field leader is drawn as this frame
            // The new room's characters start loading with the map, hidden, so the reveal is not waiting on them.
            if (MapLevel != s.World.Level) PrepareIncoming(view);
            UpdateMap(s, view);
            _prefetch.Tick(_library, host.Game, s, MapLevel, _mapAssetLevel, _parkedAssetLevel);
            // Keep the previous world and its camera until the incoming map is ready.
            if (MapLevel != s.World.Level)
            {
                TickLoadHold(host, s, view);
                if (MapLevel != s.World.Level) { SyncClearGaps(); return; }
            }
            var cam = view.Camera();
            if (cam is { } c && _camera != null)
            {
                _camera.transform.SetPositionAndRotation(c.Transform.Origin, c.Transform.Rotation);
                _camera.farClipPlane = CameraFarClip(c.Far);
                float near = NearFor(host.Game.CameraNear, Cameras.CameraModes.Instance is not { } modes
                    || modes.Drawn == Cameras.CameraMode.Game);
                if (near != _camera.nearClipPlane)
                {
                    // lane B163's census: the game's near plane per room and battle (it changes rarely)
                    Debug.Log(FormattableString.Invariant($"ffx camera: near plane {_camera.nearClipPlane:G4} -> {near:G4} at {s.World.Level} (battle {s.World.Battle})"));
                    _camera.nearClipPlane = near;
                }
                _camera.fieldOfView = c.FovY * Mathf.Rad2Deg;
                float squeeze = c.Squeezed ? 4f / 3 : 1;
                // lane B11: the one aspect policy (Viewport): the game's Hor+ from 4:3 up (unchanged), Vert- below
                // (2D rooms are capped at their painting's width by their own side fill, lane B51: no cutscene cap there;
                // nor under a playing movie, which covers the world and has its own pillarbox)
                var frame = Viewport.Update(_camera.aspect, !c.Squeezed && !_layers.HasLayers && Media.MovieView.Instance is not { IsActive: true }
                    && Viewport.IsCutscene(SceneHold.PlayerControl(s.World), s.World.Battle, s.World.MapChange,
                        s.World.SceneLoading || MapLevel != s.World.Level));
                _camera.projectionMatrix = Viewport.Projection(frame, c.FovY, squeeze, c.Shift, c.Squeezed ? c.OffsetY : 0,
                    _camera.nearClipPlane, _camera.farClipPlane);
                if (s.Camera is { Valid: true } rawCam)
                {
                    GameViewProjection = SnapshotGameVp(rawCam, _camera.nearClipPlane);
                    _gameVpCurrentUpdate = s.Update;
                    HasGameViewProjection = true;
                }
                if (view.Previous is { Camera: { Valid: true } prevCam } prevSnap)
                {
                    _gameVpPrevious = SnapshotGameVp(prevCam, _camera.nearClipPlane);
                    _gameVpPreviousUpdate = prevSnap.Update;
                }
                else
                {
                    _gameVpPreviousUpdate = -1;
                }
                CutsceneCap.Tick(frame, Time.unscaledDeltaTime);
                _layers.Tick(s, _camera.farClipPlane, c);
                // lane B22, checks only (--pose-closeup): look at one character's part from close by instead
                if (CloseUp is { } look)
                {
                    _camera.transform.SetPositionAndRotation(look.From, Quaternion.LookRotation(look.At - look.From, Vector3.up));
                    _camera.fieldOfView = CloseUpFov;
                    _camera.ResetProjectionMatrix();
                }
                // lane B425: a KO'd body kept in frame by FFXU's own idle shot (never a game camera that moves)
                // lane B624: a duel is drawn from behind the viewer's own team instead, and then needs no KO framing
                bool gameMode = Cameras.CameraModes.Instance is not { } framed || framed.Drawn == Cameras.CameraMode.Game;
                bool duel = Cameras.DuelFraming.Apply(_camera, s, view.Cut ? null : view.Previous, view.Alpha, Time.unscaledDeltaTime, gameMode, CloseUp != null);
                Cameras.KoFraming.Apply(_camera, s, Time.unscaledDeltaTime, gameMode && !duel, CloseUp != null, view.Cut);
            }
            else if (_camera != null)
            {
                // lane B214 (task #67): a room's first frames may have no game camera yet; the 2D layers follow the
                // snapshot all the same, in the window its layer block carries, instead of staying as imported until
                // the camera comes (every layer on, no pass, no runtime state)
                _layers.Tick(s, _camera.farClipPlane, null);
            }
            bool lookUpdate = false;
            if (_decoded != view.Decoded)
            {
                _decoded = view.Decoded;
                _lookBlends = !view.Cut && view.Previous is { } pl && ClassicMaterials.LookDiffers(pl.Look, s.Look);
                lookUpdate = true;
                _previousObjects.Clear();
                if (view.Previous is { } prev && prev.World.Level == s.World.Level)
                    foreach (var obj in prev.Objects) _previousObjects.TryAdd(obj.Id, obj);
            }
            if (lookUpdate || _lookBlends)
            {
                ClassicMaterials.SetLook(view.Previous?.Look, s.Look, view.Alpha, view.Cut, out var bg);
                if (s.Look.Valid && _camera != null)
                {
                    _lookBackground = new Color(bg.x, bg.y, bg.z).gamma;
                    _camera.backgroundColor = SkyToggle.Background(_lookBackground);
                }
            }
            // lane B88: the sky toggle, live (F12 or --no-sky): the shown map's sky and the clear colour
            if (_skyApplied != SkyToggle.Version && _camera != null)
            {
                _skyApplied = SkyToggle.Version;
                SkyToggle.Apply(_sky);
                _camera.backgroundColor = SkyToggle.Background(_lookBackground);
                _clearGapsApplied = -1;
            }
            SyncClearGaps();
            if (!s.Menus.EscMenu || _globalTime < 0) _globalTime = ClassicMaterials.SetTime(view.Previous, s, view.Alpha);
            // lane B19: the layers' and the map's texture animations take the frames the game shows
            // (the update drawn; held under the menu exactly as the materials' time above is)
            bool animationsHeld = s.Menus.EscMenu;
            // lane B27: above 1× the frames are taken update by update (Effects.UpdateCursor), so none is skipped where
            // the display keeps up; at 1× the newest, as before
            if (MapLevel != _animationLevel) { _animationCursor.Reset(); _animationLevel = MapLevel; }
            long animationUpdate = animationsHeld || Effects.EffectDrawView.NoCursor ? s.Update
                : _animationCursor.Next(s.Update, Effects.RunningSpeedNow.Of(host.Game));
            _layers.Animate(host.Game, view.Decoded, animationUpdate, animationsHeld);
            _mapAnimations?.Tick(host.Game, view.Decoded, animationUpdate, animationsHeld, _library.TextureRequests);
            long objectsProbe = BenchProbe.Begin();
            UpdateObjects(view, s);
            BenchProbe.End("objects/total", objectsProbe);
            long began = System.Diagnostics.Stopwatch.GetTimestamp();
            // lane B193/B326: read current + previous update's HSV/Petrify and shade tint before BeforeActors (RagdollDirector) checks IsSlotPetrified
            _stoneLook.Read(host.Game, view.Decoded, s.Update, view.Previous?.Update ?? s.Update);
            // Lane B585: the last drawn frame's lift of the cloth comes off before anything this frame reads or poses a joint
            // (the ragdolls, the game's pose and its between-update blend, sockets, the cloth), ticked again or not. A frame
            // that returns before here (a load hold) poses nothing and keeps the picture as it was drawn.
            Animation.ClothChainDriver.UnliftAll();
            BeforeActors?.Invoke(this, view);
            long actorsProbe = BenchProbe.Begin();
            UpdateActors(view);
            BenchProbe.End("pose/actors_total", actorsProbe);
            AfterActors?.Invoke(this, view);
            if (_directSocketProps.Count > 0) PlaceOnSockets(_directSocketProps);
            if (_replacementClothCount > 0)
            {
                // review (B302): its own probe; it ran after pose/actors_total ended, so swap cost had no name
                long clothProbe = BenchProbe.Begin();
                TickReplacementCloth(view);
                BenchProbe.End("pose/cloth", clothProbe);
            }
            NoteReveal(view, s);
            // what placing and posing the characters costs, for the checks (--selftest-pose): an average over a second or so
            poseTicks = System.Diagnostics.Stopwatch.GetTimestamp() - began;
            double ms = poseTicks * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            PoseMs = PoseMs <= 0 ? ms : PoseMs + (ms - PoseMs) * .03;
            if (_loadHold.Holding || _loadHold.HasTimedOut) TickLoadHold(host, s, view);
        }

        private void SyncClearGaps()
        {
            // lane B624: a duel's camera looks where the game's never does, as the free camera may
            var drawn = Cameras.DuelFraming.Active ? Cameras.CameraMode.Free : Cameras.CameraModes.Instance?.Drawn ?? Cameras.CameraMode.Game;
            bool active = HorizonFillPass.ShouldBeActive(drawn, SkyToggle.Hidden, LayersOnly, _map != null, _noClearGaps);
            int state = active ? 1 : 0;
            if (state == _clearGapsApplied) return;
            _clearGapsApplied = state;
            if (_map != null) FarScenerySkirt.ApplyVisibility(_map.Skirts, active);
            if (active && _horizonFill == null) _horizonFill = HorizonFillPass.Create();
            _horizonFill?.Sync(
                active,
                _map != null ? _map.HorizonFallback : FarScenerySkirt.DefaultFallbackColour,
                _map?.Root != null ? _map.Root.transform : null,
                _map != null ? _map.HorizonSeal : default);
        }

        private void TickLoadHold(GameHost host, Snapshot s, GameStateView view)
        {
            var w = s.World;
            bool isMap = MapPrefetch.IsMapLevel(w.Level);
            bool gameLoading = w.MapChange || w.SceneLoading || w.MapLoading || w.CharactersLoading != 0;
            bool roomInitialized = IsRoomInitialized(s, view);
            bool suppressed = _noHold || _noLoadHold || host.StartupPackPending
                || host.Game == null || !host.Game.IsRunning
                || Setup.SetupFlow.Instance is { Covering: true }
                || Media.MovieView.Instance is { IsActive: true };
            double now = Time.realtimeSinceStartupAsDouble;
            var decision = _loadHold.Step(
                w.Level, MapLevel, isMap, gameLoading, roomInitialized, _waitingForFfxuAssets, suppressed, s.Update, now);
            switch (decision)
            {
                case RoomLoadHold.Decision.Hold:
                    host.HoldPause(_loadHoldPauseOwner, true, out bool refused);
                    if (refused)
                    {
                        // lane B520 item 1: GameHost already took the refused hold back
                        _loadHold.ForceRelease(now);
                        Debug.LogWarning($"ffx: room load hold for {w.Level} refused: {host.Game?.LastError}");
                        return;
                    }
                    _loadHoldHost = host;
                    Debug.Log($"ffx: room load hold engaged for {w.Level}");
                    ClassicLibrary.MapTrace?.Invoke("hold-start", w.Level, "");
                    break;
                case RoomLoadHold.Decision.Release:
                    ReleaseLoadHoldHandles();
                    Debug.Log($"ffx: room load hold released for {w.Level} after {_loadHold.LastHoldMs:F0} ms");
                    ClassicLibrary.MapTrace?.Invoke("hold-end", w.Level, $"{_loadHold.LastHoldMs:F0} ms");
                    break;
                case RoomLoadHold.Decision.TimedOutRelease:
                    ReleaseLoadHoldHandles();
                    Debug.LogWarning($"ffx: room load hold for {w.Level} timed out after {_loadHold.LimitSeconds:F0}s; showing what is ready");
                    ClassicLibrary.MapTrace?.Invoke("hold-timeout", w.Level, $"{_loadHold.LastHoldMs:F0} ms");
                    if (MapLevel != w.Level && isMap)
                    {
                        string assetLevel = LocalizedAssets.MapLevel(w.Level, w.Language);
                        if (_loadingMap?.IsCompleted == true && _loadingLevel == w.Level && _loadingAssetLevel == assetLevel && Result(_loadingMap) is { } readyModel)
                        {
                            ShowMap(w.Level, assetLevel, readyModel);
                            ClearLoadingMap();
                        }
                        else if (w.Level == _parkedLevel && assetLevel == _parkedAssetLevel)
                        {
                            var parked = _parked;
                            _parked = null;
                            ShowMap(w.Level, assetLevel, parked);
                            DropStale(assetLevel);
                        }
                        // Still importing or instantiating: let the game run and leave the reveal to UpdateMap, as before
                        // the hold. Showing the room empty here would set MapLevel and the map would never be shown.
                    }
                    break;
                default:
                    break;
            }
        }

        private void ReleaseLoadHoldHandles()
        {
            (_loadHoldHost ?? GameHost.Instance)?.HoldPause(_loadHoldPauseOwner, false);
            _loadHoldHost = null;
        }

        private bool IsRoomInitialized(Snapshot s, GameStateView view)
        {
            if (s.World.PlayerControl) return true;
            if (MapLevel == s.World.Level) return true;
            if (view.Camera() is { } cam && cam.Transform.Origin.sqrMagnitude > 1e-4f) return true;
            foreach (var f in view.Actors())
                if (f.Shown && f.Actor.Model.Length > 0) return true;
            return false;
        }

        private bool DeferRevealForSetupTick(Snapshot s, GameStateView view)
        {
            if (_noHold) return false;
            var level = s.World.Level;
            if (_incomingTrackLevel != level)
            {
                _incomingTrackLevel = level;
                _incomingEnterUpdate = s.Update;
            }
            // Wait one game update before calling MayReveal when the room is still on its TkInitScene
            // snapshot (eye=(0,0,0), 0 actors), so prefetched/parked maps do not latch _placedSeen=0 and
            // incur MayReveal's 350 ms _placedGrew settling window once actors appear on the next tick.
            return s.Update == _incomingEnterUpdate && !IsRoomInitialized(s, view);
        }

        private void UpdateMap(Snapshot s, GameStateView view)
        {
            RetryMapUnload();
            _layers.RetryRelease();
            _waitingForFfxuAssets = false;
            _lastIncomingComing = 0;
            var level = s.World.Level;
            if (!MapPrefetch.IsMapLevel(level)) return;
            var assetLevel = LocalizedAssets.MapLevel(level, s.World.Language);
            _layers.Load(_library!, transform, assetLevel, _cancel.Token);
            if (_loadingMap?.IsCompleted == true)
            {
                var model = Result(_loadingMap);
                if (level == _loadingLevel && assetLevel == _loadingAssetLevel && model != null)
                {
                    ClassicLibrary.MapTrace?.Invoke("instantiate-ready", assetLevel, "");
                    if (DeferRevealForSetupTick(s, view)) return;
                    // Keep the instance until the characters are ready: dropping it would load it again.
                    if (MayReveal(view, level)) { ShowMap(level, assetLevel, model); ClearLoadingMap(); }
                    else { _waitingForFfxuAssets = _lastIncomingComing > 0; return; }
                }
                else
                {
                    var loadingAsset = _loadingAsset;
                    string loading = _loadingAssetLevel;
                    int generation = loadingAsset?.InstantiateGeneration ?? 0;
                    if (model != null)
                    {
                        model.DisposeSkirts();
                        Destroy(model.Root);
                    }
                    ClearLoadingMap();
                    if (model != null) FinishAbandoned(loading, loadingAsset, generation);
                }
            }
            if (MapLevel == level && _mapAssetLevel == assetLevel) return;
            if (level == _parkedLevel && assetLevel == _parkedAssetLevel)
            {
                if (DeferRevealForSetupTick(s, view)) return;
                if (!MayReveal(view, level)) { _waitingForFfxuAssets = _lastIncomingComing > 0; return; }
                var parked = _parked;
                _parked = null;
                ShowMap(level, assetLevel, parked);
                DropStale(assetLevel);
                return;
            }
            var task = _library!.Load("map", assetLevel, quiet: true);
            if (_loadingMap == null && task?.IsCompleted == true && Result(task) is { } asset)
            {
                _loadingLevel = level;
                _loadingAssetLevel = assetLevel;
                _loadingAsset = asset;
                ClassicLibrary.MapTrace?.Invoke("instantiate-start", assetLevel, "");
                _loadingMap = asset.Instantiate(transform, _cancel.Token);
                _waitingForFfxuAssets = true;
            }
            else if ((_library.Failed("map", assetLevel) || task?.IsCompleted == true && Result(task) == null) && _layers.Ready(assetLevel))
            {
                if (DeferRevealForSetupTick(s, view)) return;
                if (!MayReveal(view, level)) { _waitingForFfxuAssets = _lastIncomingComing > 0; return; }
                ShowMap(level, assetLevel, null);
                DropStale(assetLevel);
            }
            else
            {
                _waitingForFfxuAssets = true;
            }
        }

        /// <summary>A room that revealed without the instance in flight (parked, or layers only) drops that instance.</summary>
        private void DropStale(string assetLevel)
        {
            if (_loadingMap == null) return;
            var task = _loadingMap;
            var asset = _loadingAsset;
            string abandoned = _loadingAssetLevel;
            int generation = asset?.InstantiateGeneration ?? 0;
            ClearLoadingMap();
            if (task.IsCompleted)
            {
                if (task.IsCompletedSuccessfully && task.Result is { } model)
                {
                    model.DisposeSkirts();
                    Destroy(model.Root);
                    // The room just revealed owns this import. A newer instantiate does too.
                    if (abandoned != assetLevel) FinishAbandoned(abandoned, asset, generation);
                }
            }
            else
            {
                task.ContinueWith(t =>
                {
                    // Only this task's instance. A newer instantiate of the same asset is not this result.
                    if (t.IsCompletedSuccessfully && t.Result is { } late)
                    {
                        late.DisposeSkirts();
                        UnityEngine.Object.Destroy(late.Root);
                    }
                    if (asset != null && asset.InstantiateGeneration != generation) return;
                    FinishAbandoned(abandoned, asset, generation);
                }, TaskScheduler.FromCurrentSynchronizationContext());
            }
        }

        private void ClearLoadingMap()
        {
            _loadingMap = null;
            _loadingAsset = null;
            _loadingAssetLevel = "";
            _loadingLevel = "";
        }

        /// <summary>
        /// An abandoned instantiate may destroy its own instance, but must not unload the import while this view
        /// still shows, parks or is loading it, while another instantiate of it is in flight, or after shutdown.
        /// </summary>
        internal static bool MayUnloadAbandonedMap(
            bool viewAlive, bool libraryDisposed, string abandoned,
            string mapAsset, string parkedAsset, string loadingAsset,
            int instantiating, int generationAtDrop, int generationNow)
        {
            if (!viewAlive || libraryDisposed || abandoned.Length == 0) return false;
            if (generationNow != generationAtDrop || instantiating > 0) return false;
            if (abandoned == mapAsset || abandoned == parkedAsset || abandoned == loadingAsset) return false;
            return true;
        }

        private void FinishAbandoned(string level, ClassicLibrary.Asset? asset, int generation)
        {
            int now = asset?.InstantiateGeneration ?? generation;
            int inflight = asset?.Instantiating ?? 0;
            bool libraryGone = _library == null || _library.Disposed;
            if (MayUnloadAbandonedMap(_mapLoadsLive, libraryGone, level, _mapAssetLevel, _parkedAssetLevel, _loadingAssetLevel,
                    inflight, generation, now))
            {
                if (_library!.Unload("map", level))
                {
                    if (_mapUnloadLater == level) _mapUnloadLater = "";
                    return;
                }
            }
            // In flight, and nothing shown still names it: try again once that instantiate ends.
            // A moved generation means a newer instantiate owns the import.
            if (!_mapLoadsLive || libraryGone || level.Length == 0 || now != generation) return;
            if (level == _mapAssetLevel || level == _parkedAssetLevel || level == _loadingAssetLevel) return;
            _mapUnloadLater = level;
        }

        private void RetryMapUnload()
        {
            if (_mapUnloadLater.Length == 0 || !_mapLoadsLive || _library == null) return;
            var level = _mapUnloadLater;
            _mapUnloadLater = "";
            var held = _library.Held("map", level);
            FinishAbandoned(level, held, held?.InstantiateGeneration ?? 0);
        }
        private static T? Result<T>(Task<T?> task) where T : class => task.IsCompletedSuccessfully ? task.Result : null;
        private void ShowMap(string level, string assetLevel, ClassicLibrary.Instance? model)
        {
            // the map kept before is dropped with its import (meshes, textures, materials)
            string dropParked = _parkedAssetLevel;
            if (_parked != null) { _parked.DisposeSkirts(); Destroy(_parked.Root); }
            if (_map != null) FarScenerySkirt.ApplyVisibility(_map.Skirts, false);
            _mapMirrorCull.Dispose();
            _parked = _map; _parkedLevel = MapLevel; _parkedAssetLevel = _mapAssetLevel;
            _parked?.Root.SetActive(false);
            _map = model; MapLevel = level; _mapAssetLevel = assetLevel;
            // After the fields move, so a parked or shown import is not the one dropped. In-flight instantiates stay.
            TryUnloadMap(dropParked);
            // lane B88: the map left draws its sky again (a parked map may come back); the new one's sky is found once
            foreach (var r in _sky) if (r != null) r.forceRenderingOff = false;
            _sky.Clear();
            if (model != null)
            {
                SkyToggle.FindSky(model.Parts, _sky);
                if (!_noClearGaps) FarScenerySkirt.BuildForMap(model, level);
            }
            _skyApplied = -1;
            _clearGapsApplied = -1;
            if (model != null)
            {
                model.Root.transform.localScale = Vector3.one * ClassicLibrary.MapScale;
                model.Root.SetActive(true);
            }
            _everShown = true;
            // lane B19: the map left gets its own textures back; the one shown plays its animations
            _mapAnimations?.Dispose();
            _mapAnimations = model != null ? TextureAnimations.Load(_library!, "map", assetLevel) : null;
            _layers.Show(assetLevel, level, _parkedAssetLevel);
            IndexObjects();
            if (model != null) _mapMirrorCull.Sync(model, maybeBoneMirrored: false);
            string assetTag = assetLevel != level ? $" [assets {assetLevel}]" : "";
            Debug.Log($"ffx: map {level}{assetTag} shown{(model == null ? " (2D layers only)" : "")} (characters held {RevealHoldMs:F0} ms)");
            ClassicLibrary.MapTrace?.Invoke("shown", level, $"characters held {RevealHoldMs:F0} ms");
            if (_sky.Count > 0) Debug.Log($"ffx: sky: {level}: {_sky.Count} sky mesh(es) (hidden while F12's sky toggle or --no-sky is on)");
        }

        /// <summary>
        /// True when every character the game is drawing in <paramref name="view"/> already has an instance (or the
        /// model failed), so revealing now is no slower than revealing the moment the map is ready. A model still
        /// coming holds the previous picture (and the loading screen, once its delay has passed). <c>--no-hold</c>
        /// never holds. After <see cref="HoldLimit"/> the room shows anyway, and the miss is logged.
        /// </summary>
        private bool MayReveal(GameStateView view, string level)
        {
            if (_holdLevel != level)
            {
                _holdLevel = level; _wantShow = -1; _holdLogged = false; _fxHoldLogged = false;
                _levelSince = Time.realtimeSinceStartupAsDouble;
                _placedSeen = -1; _placedGrew = false; _placedStableSince = _levelSince;
            }
            if (_noHold || IncomingReady(view))
            {
                RevealHoldMs = _wantShow < 0 ? 0 : (Time.realtimeSinceStartupAsDouble - _wantShow) * 1000;
                _wantShow = -1;
                _holdLogged = false;
                return true;
            }
            if (_wantShow < 0) _wantShow = Time.realtimeSinceStartupAsDouble;
            double held = Time.realtimeSinceStartupAsDouble - _wantShow;
            if (held > HoldLimit)
            {
                RevealHoldMs = held * 1000;
                Debug.LogWarning($"ffx: map {level} shown after {HoldLimit:F0}s with characters still coming");
                _wantShow = -1;
                return true;
            }
            if (!_holdLogged)
            {
                _holdLogged = true;
                Debug.Log($"ffx: holding {level} until the characters the game placed are ready to draw");
            }
            return false;
        }

        /// <summary>
        /// The reveal rule, without a scene: the game has finished placing this entry, nothing is still coming,
        /// and every placed model is ready or failed. <paramref name="noHold"/> is the old behaviour.
        /// <paramref name="stillPlacing"/> is the game still loading characters, or a warm map whose people are not
        /// in the snapshot yet (a cached map is ready before the event jump places them).
        /// </summary>
        internal static bool RevealNow(int placed, int ready, int failed, int coming, bool stillPlacing, bool noHold) =>
            noHold || !stillPlacing && coming == 0 && ready + failed >= placed;

        private static bool IsBattleSnapshot(Snapshot? s) =>
            s != null && (s.World.Battle || Looks.ModelDetail.ModelDetailSettings.IsBattleLevel(s.World.Level));

        private static string VisualModelOf(string gameModel, bool inBattle) =>
            Looks.ModelDetail.ModelDetailSettings.ResolveModel(gameModel, inBattle);

        private static string PoolKeyOf(string gameModel, string visualModel) =>
            WalkModel.PoolKey(gameModel, visualModel) ?? Looks.ModelDetail.ModelDetailSettings.PoolKey(gameModel, visualModel);

        /// <summary>
        /// Lane B483: the model drawn for actor <paramref name="a"/>: the walking model on the field leader when
        /// <see cref="DecideWalk"/> chose it this frame, the model setting's pick for everyone else.
        /// </summary>
        private string VisualOf(Actor a, bool inBattle) =>
            a.Slot == _walkSlot && _walkVisual.Length > 0 ? _walkVisual : VisualModelOf(a.Model, inBattle);

        /// <summary>Lane B483: another party member's model on this one's actor (posed through the canonical rig).</summary>
        private static bool CanonicalSwap(string gameModel, string visualModel) =>
            Looks.ModelDetail.ModelDetailSettings.IsCanonicalSwapModel(visualModel) || WalkModel.IsCrossCharacter(gameModel, visualModel);

        private static (string GameModel, string VisualModel) SplitPoolKey(string key)
        {
            int sep = key.IndexOf('>');
            return sep >= 0 ? (key.Substring(0, sep), key.Substring(sep + 1)) : (key, key);
        }

        private Looks.ModelDetail.SkeletonRetargetMap? BuildModelRetarget(string gameModel, string visualModel) =>
            BuildModelRetarget(_library, gameModel, visualModel);

        /// <summary>Lane B600: the same (cached) bone match for a figure the room's actors do not own.</summary>
        internal static Looks.ModelDetail.SkeletonRetargetMap? BuildModelRetarget(ClassicLibrary? library, string gameModel, string visualModel)
        {
            if (string.Equals(gameModel, visualModel, StringComparison.OrdinalIgnoreCase) || library == null)
                return null;
            var lowPath = library.Path("chr", gameModel);
            var highPath = library.Path("chr", visualModel);
            if (lowPath == null || highPath == null) return null;
            return Looks.ModelDetail.ModelRetarget.Build(
                gameModel, lowPath, visualModel, highPath,
                Looks.ModelDetail.ModelDetailSettings.RetargetFingers,
                Looks.ModelDetail.ModelDetailSettings.RetargetJaw);
        }

        /// <summary>
        /// The eyelid blink of a swapped high-detail model (lane B116). Lane B166/B176: its lids are the shown model's
        /// <c>Eyelid.*</c> chains, read from its rig map (only for the few models that blink: never in Classic, where no
        /// model is swapped).
        /// </summary>
        private Looks.ModelDetail.ProceduralBlink? CreateBlink(ClassicLibrary.Instance inst, string gameModel, string visualModel, int seed, Animation.RigMap? shownMap = null)
        {
            if (string.Equals(gameModel, visualModel, StringComparison.OrdinalIgnoreCase)
                || !Looks.ModelDetail.ProceduralBlink.Supported(visualModel) || _library == null) return null;
            var map = shownMap ?? Animation.RigMaps.For(visualModel, _library.Path("chr", visualModel, quiet: true));
            return Looks.ModelDetail.ProceduralBlink.TryCreate(visualModel, inst.Root.transform, seed, map);
        }

        /// <summary>
        /// Lane B176: collects high-model element indices driven by live cloth or hair chains so unmapped-helper
        /// nearest-bone binding leaves cloth-driven bones untouched.
        /// </summary>
        private static HashSet<int>? CollectClothBoneElements(ClassicLibrary.Instance inst, Animation.RigMap? shownMap)
        {
            if (inst.Cloth.Count == 0 && inst.ClothRetarget == null) return null;
            var set = new HashSet<int>();
            if (shownMap != null)
            {
                foreach (var c in shownMap.Chains)
                {
                    if (c.Name.StartsWith("Cloth.", StringComparison.Ordinal) || c.Name.StartsWith("Hair.", StringComparison.Ordinal))
                        foreach (int e in c.Elements) set.Add(e);
                }
            }
            if (inst.ClothRetarget != null)
            {
                foreach (var kv in inst.ClothRetarget.DisplacementTargets)
                    if (kv.Value.HighBoneElement >= 0) set.Add(kv.Value.HighBoneElement);
            }
            return set.Count > 0 ? set : null;
        }

        /// <summary>
        /// Gives a node's freshly attached instance its bone driver, its blink and (lanes B166, B176) its rig view and
        /// retarget state. The classic path is unchanged; swapped high-detail <c>c10x</c> field models move through the
        /// animation layer (<see cref="Animation.RetargetRig.BuildFromMatch"/> + <see cref="Animation.RigMappedView"/>)
        /// using <see cref="Looks.ModelDetail.ModelRetarget"/> as a rig-map source.
        /// </summary>
        private static void RegisterActorBounds(ActorNode n)
        {
            if (n.Instance != null && n.Instance.HasLocalBounds && !string.IsNullOrEmpty(n.GameModel))
                GameStateView.RegisterModelBounds(n.GameModel, n.Instance.LocalBounds);
        }

        private void SyncModelBoundsRegistry(bool inBattle)
        {
            GameStateView.ClearModelBounds();
            _library?.RegisterLoadedActorBounds();
            foreach (var n in _actors.Values)
                if (n.Instance != null && n.GameModel.Length > 0 && n.PoolKey == PoolKeyOf(n.GameModel, VisualModelOf(n.GameModel, inBattle)))
                    RegisterActorBounds(n);
            foreach (var n in _claimed.Values)
                if (n.Instance != null && n.GameModel.Length > 0 && n.PoolKey == PoolKeyOf(n.GameModel, VisualModelOf(n.GameModel, inBattle)))
                    RegisterActorBounds(n);
        }

        private void Attach(ActorNode n, int seed)
        {
            // Lane B585: a drawing lift on the cloth driver this attach replaces or drops comes off before the new driver
            // reads the bones (normally already off: ClothChainDriver.UnliftAll runs first in the frame)
            n.ClothChains?.UnliftForDraw();
            RegisterActorBounds(n);
            n.RagdollCloth = null; n.RagdollClothMap = null;
            n.RagdollClothWanted = n.RagdollClothTried = n.RagdollClothStepping = false;
            // lane B168: the stand-in humanoid in place of a chosen character (dev switch, either look)
            if (Animation.StandInHumanoid.Wants(n.GameModel) && AttachStandIn(n)) return;
            bool swapped = !string.Equals(n.GameModel, n.Model, StringComparison.OrdinalIgnoreCase);
            // lane B439: the wedding dress (c043/c121) has its own skeleton too, so it takes the same canonical path
            // lane B483: so does another party member drawn on the field leader (the walking model)
            if (swapped && CanonicalSwap(n.GameModel, n.Model))
            {
                AttachX2Canonical(n, seed);
                return;
            }
            if (swapped)
            {
                var skelMap = BuildModelRetarget(n.GameModel, n.Model);
                var driver = new BoneDriver(n.Instance!, skelMap);
                var gameMap = _library != null ? Animation.RigMaps.For(n.GameModel, _library.Path("chr", n.GameModel, quiet: true)) : null;
                var importedHighMap = _library != null ? Animation.RigMaps.For(n.Model, _library.Path("chr", n.Model, quiet: true)) : null;
                var shownMap = skelMap != null && gameMap != null
                    ? Looks.ModelDetail.ModelRetarget.BuildRigMap(skelMap, gameMap, importedHighMap, out _) ?? importedHighMap
                    : importedHighMap;
                if (skelMap != null)
                {
                    var clothElems = CollectClothBoneElements(n.Instance!, shownMap);
                    var rig = Animation.RetargetRig.BuildFromMatch(
                        driver.Descs, driver.RawElements, skelMap, shownMap, n.Instance!.Root.transform.localRotation, clothElems);
                    driver.Retarget = new Animation.RetargetState(rig) { GameMap = gameMap };
                    driver.RetargetAlways = true;
                }
                n.Bones = driver;
                n.Blink = CreateBlink(n.Instance!, n.GameModel, n.Model, seed, shownMap);
                n.RetargetView = null;
                n.ClothChains = null;
                n.RagdollClothWanted = skelMap != null;
                n.MappedTried = true;
                n.MappedView = gameMap != null && shownMap != null
                    ? Animation.RigMappedView.Create(n, gameMap, shownMap, n.Instance!.Root.transform)
                    : null;
                return;
            }
            n.Bones = new BoneDriver(n.Instance!);
            n.Blink = null;
            n.RetargetView = null;
            n.ClothChains = null;
            n.MappedTried = WantsMappedView();
            n.MappedView = n.MappedTried ? CreateMappedView(n) : null;
            if (n.MappedTried) AttachIdentityRetarget(n);
        }

        /// <summary>
        /// Lane B302 / B439: drives an outfit model with its own skeleton (FFX-2 <c>x2_*</c>, the wedding dress) from FFX's live skeleton via canonical rig
        /// retargeting (<see cref="Animation.RetargetRig.Build"/>) plus gravity-draped <see cref="Animation.ClothChainDriver"/>
        /// for bone-skinned scarf, braid, hair, and skirt chains.
        /// </summary>
        private void AttachX2Canonical(ActorNode n, int seed)
        {
            var driver = new BoneDriver(n.Instance!);
            string? gamePath = _library?.Path("chr", n.GameModel, quiet: true);
            string? shownPath = _library?.Path("chr", n.Model, quiet: true);
            var gameMap = _library != null ? Animation.RigMaps.For(n.GameModel, gamePath) : null;
            var shownMap = _library != null ? Animation.RigMaps.For(n.Model, shownPath) : null;
            var rig = Animation.RetargetRig.TryBuildCanonical(gameMap, shownMap, driver.Descs, n.Instance!.Root.transform.localRotation,
                Animation.HipsScaling.LegLength, Animation.RetargetFingers.Skeleton.Read(gamePath),
                Animation.RetargetFingers.Skeleton.Read(shownPath));
            if (rig != null)
            {
                driver.Retarget = new Animation.RetargetState(rig) { GameMap = gameMap };
                driver.RetargetAlways = true;
            }
            else
            {
                Debug.LogWarning($"ffx x2-models: missing person RigMap for {n.GameModel} (has={gameMap != null}) or {n.Model} (has={shownMap != null})");
            }
            n.Bones = driver;
            n.Blink = CreateBlink(n.Instance!, n.GameModel, n.Model, seed, shownMap);
            n.RetargetView = null;
            n.MappedTried = true;
            n.MappedView = gameMap != null && shownMap != null
                ? Animation.RigMappedView.Create(n, gameMap, shownMap, n.Instance!.Root.transform)
                : null;
            if (rig != null && shownMap != null)
            {
                // lane B511: the menus build their figures' chains through this same rule (UI.MenuFigure)
                n.ClothChains = Animation.ClothChainDriver.CreateRetargeted(driver, n.GameModel, n.Model, shownMap, rig,
                    n.Instance!.Parts, n.MappedView);
                // Lane B589: lying, its hair and cloth chains hang from a ragdoll driver built from the same map
                n.RagdollClothMap = shownMap;
                n.RagdollClothWanted = true;
                Debug.Log($"ffx x2-models: retarget {n.GameModel} -> {n.Model} ({rig.Mapped} canonical bones, "
                    + $"{rig.Elements.Length} game elements, hips x{rig.HipsScale:F4}, followers={rig.HelperFollowers}, "
                    + $"cloth={n.Instance.Cloth.Count}, chains={n.ClothChains?.ChainCount ?? 0})");
            }
            else
            {
                n.ClothChains = null;
            }
        }

        /// <summary>Lane B168: <c>--rig-seam=identity</c> also poses the game's own skeleton through the retarget
        /// (Remastered only), so an identity rig must reproduce the game's pose (spec §7).</summary>
        private static void AttachIdentityRetarget(ActorNode n)
        {
            if (!Animation.RigSeam.Identity || n.Bones == null || n.Instance == null || n.Bones.Retarget != null) return;
            if (Animation.RetargetRig.IdentityOf(n.Bones.Descs, n.Instance.Root.transform.localRotation) is { Mapped: > 0 } identity)
                n.Bones.Retarget = new Animation.RetargetState(identity);
        }

        /// <summary>Lane B169: samples every active retargeted character into <paramref name="tracker"/> for <c>--selftest-game-frames</c>.</summary>
        internal void SampleRetargetSmoothness(Animation.RetargetSmoothness tracker, GameStateView view, int frameIndex)
        {
            if (_poseBatch.LastRetargeted <= 0 || view.Current is not { } cur) return;
            foreach (var kv in _actors)
            {
                var n = kv.Value;
                if (n.Bones is not { RetargetActive: true } b || n.Frame is not { } a || n.Root == null || !n.Root.activeInHierarchy) continue;
                tracker.Record(kv.Key, n.GameModel, b, a, cur.Update, view.Decoded, view.Cut, frameIndex);
            }
        }

        /// <summary>Lane B172: samples every clip-layered character into <paramref name="tracker"/> for <c>--selftest-game-frames</c>.</summary>
        internal void SampleClipStep(Animation.ClipStep tracker, GameStateView view, int frameIndex)
        {
            if (_poseBatch.LastClipLayered <= 0 || view.Current is not { } cur) return;
            foreach (var kv in _actors)
            {
                var n = kv.Value;
                if (n.Bones is not { RetargetActive: true } b || n.Frame is not { } a || n.Root == null || !n.Root.activeInHierarchy) continue;
                tracker.Record(kv.Key, n.GameModel, b, a, cur.Update, frameIndex);
            }
        }

        /// <summary>Lane B169: static helper for <see cref="ReportRetarget"/> (zero closure allocation).</summary>
        private static Matrix4x4 RetargetGameC(Actor a, Actor? prev, float alpha, int e, out float stepDeg, out Quaternion slerpRot)
        {
            stepDeg = 0f;
            var now0 = Animation.RetargetRig.Decode(a, e);
            if (now0.Has == 0 || now0.Hidden != 0) { slerpRot = Quaternion.identity; return Matrix4x4.zero; }
            slerpRot = now0.Rotation;
            if (prev != null)
            {
                var before = Animation.RetargetRig.Decode(prev, e);
                if (before.Has != 0 && before.Hidden == 0)
                {
                    var blended = Animation.RetargetJob.Blend(before, now0, alpha, false, out bool snapped);
                    stepDeg = Quaternion.Angle(before.Rotation, now0.Rotation);
                    slerpRot = snapped ? (Quaternion)blended.Rotation : Quaternion.Slerp(before.Rotation, now0.Rotation, alpha);
                    now0 = blended;
                }
            }
            return Matrix4x4.TRS(now0.Position, now0.Rotation, Vector3.one);
        }

        /// <summary>
        /// Lane B168 (<c>--anim-report</c>): the live checks. Identity rigs: each driven bone against the game's element in
        /// the character's space, blended as drawn. The stand-in: its feet against the game's feet (foot slide, spec §8).
        /// </summary>
        private void ReportRetarget()
        {
            float now = Time.unscaledTime, dt = Time.unscaledDeltaTime;
            foreach (var n in _actors.Values)
            {
                var b = n.Bones;
                if (b?.Retarget is not { } st || !b.RetargetActive || n.Frame is not { } a || n.Root == null) continue;
                var r = st.Report ??= new Animation.RetargetReport.Numbers { NextLog = now + 1f };
                var toC = n.Root.transform.worldToLocalMatrix;
                var prev = st.LastBlend && st.LastAlpha < 1f ? n.FramePrevious : null;
                float alpha = st.LastAlpha;
                if (st.Rig.Identity)
                {
                    var descs = b.Descs;
                    for (int i = 0; i < descs.Length; i++)
                    {
                        int e = descs[i].Element;
                        if (e < 0 || e >= a.Bones.Count) continue;
                        var raw = RowMajor(a.Bones[e].Matrix);
                        if (raw == Matrix4x4.identity || !Pose.FromBoneMatrix(raw).Solid) continue;
                        var drawn = toC * b.BoneTransform(i).localToWorldMatrix;
                        var gameC = RetargetGameC(a, prev, alpha, e, out float stepDeg, out var slerpRot);
                        var (ang, dist) = Animation.RetargetReport.Error(drawn, gameC);
                        r.MaxAngle = Mathf.Max(r.MaxAngle, ang); r.MaxDistance = Mathf.Max(r.MaxDistance, dist);
                        r.SumAngle += ang; r.Bones++;
                        float slerpDiff = Quaternion.Angle(drawn.rotation, slerpRot);
                        if (slerpDiff > r.MaxSlerpDiff) r.MaxSlerpDiff = slerpDiff;
                        if (slerpDiff > 0.05f && !r.SlerpPeakLogged)
                        {
                            r.SlerpPeakLogged = true;
                            Debug.Log(string.Format(System.Globalization.CultureInfo.InvariantCulture,
                                "ffx retarget slerp-peak: {0} elem={1} bone={2} slerpDiff={3:F4}deg nlerpErr={4:F4}deg step={5:F2}deg alpha={6:F3} mot=0x{7:x8} prevMot=0x{8:x8} hokan={9}",
                                n.GameModel, e, b.BoneTransform(i).name, slerpDiff, ang, stepDeg, alpha,
                                a.Motion, prev != null ? prev.Motion : a.Motion, a.MotionHokan));
                        }
                    }
                }
                else if (st.GameMap is { } map && map.TryBone(Animation.CanonicalRig.LeftFoot, out var gl)
                    && map.TryBone(Animation.CanonicalRig.RightFoot, out var gr)
                    && st.Rig.ByName.TryGetValue(Animation.CanonicalRig.LeftFoot, out int dl)
                    && st.Rig.ByName.TryGetValue(Animation.CanonicalRig.RightFoot, out int dr)
                    && gl.Element < a.Bones.Count && gr.Element < a.Bones.Count)
                {
                    r.Left.Add(RetargetGameC(a, prev, alpha, gl.Element, out _, out _).GetColumn(3), toC.MultiplyPoint3x4(b.BoneTransform(dl).position), dt);
                    r.Right.Add(RetargetGameC(a, prev, alpha, gr.Element, out _, out _).GetColumn(3), toC.MultiplyPoint3x4(b.BoneTransform(dr).position), dt);
                }
                r.Frames++;
                if (now >= r.NextLog)
                {
                    r.NextLog = now + 1f;
                    Debug.Log(Animation.RetargetReport.Line(n.GameModel, st.Rig.Identity, r,
                        Animation.StandInHumanoid.Height * Animation.StandInHumanoid.UnitsPerMetre));
                }
            }
        }

        /// <summary>
        /// Lane B168: replaces <paramref name="n"/>'s classic model by the stand-in humanoid, driven by the game's pose
        /// through the game model's rig map. False (the classic model stays) when the game model has no usable map.
        /// </summary>
        private bool AttachStandIn(ActorNode n)
        {
            if (_library == null || n.Instance == null) return false;
            var game = Animation.RigMaps.For(n.GameModel, _library.Path("chr", n.GameModel, quiet: true));
            if (game == null || game.Kind != Animation.RigKind.Person) return false;
            n.MirrorCull.Dispose();
            n.Instance.DisposeCloth();
            Destroy(n.Instance.Root);
            n.Instance = Animation.StandInHumanoid.Build(n.Root.transform);
            var driver = new BoneDriver(n.Instance);
            var bones = new Transform[driver.BoneCount];
            for (int i = 0; i < bones.Length; i++) bones[i] = driver.BoneTransform(i);
            var rig = Animation.RetargetRig.Build(game, Animation.StandInHumanoid.CanonicalNames(bones), driver.Descs,
                Animation.StandInHumanoid.Alignment, Animation.StandInHumanoid.UnitsPerMetre, Vector3.zero,
                Animation.StandInHumanoid.HipsMode);
            driver.Retarget = new Animation.RetargetState(rig) { GameMap = game };
            driver.RetargetAlways = true;
            n.Bones = driver;
            n.Blink = null;
            n.MappedTried = true;
            n.MappedView = null;
            n.RetargetView = new Animation.RetargetRigView(n, driver, driver.Retarget);
            n.ClothChains = Animation.ClothChainDriver.Create(driver, rig, n.RetargetView);
            Debug.Log($"ffx retarget: {n.GameModel} shown as the stand-in humanoid ({rig.Mapped} mapped of {bones.Length} bones, "
                + $"{rig.Elements.Length} game elements read, hips {Animation.StandInHumanoid.HipsMode} x{rig.HipsScale:F4}"
                + (n.ClothChains != null ? $", {n.ClothChains.ChainCount} cloth/hair chain(s)" : "") + ")");
            return true;
        }

        private static bool WantsMappedView() => Animation.RigSeam.Identity && !Looks.LiveLook.Classic;

        private Animation.RigMappedView? CreateMappedView(ActorNode n)
        {
            if (_library == null || n.Instance == null) return null;
            var game = Animation.RigMaps.For(n.GameModel, _library.Path("chr", n.GameModel, quiet: true));
            if (game == null) return null;
            var shown = string.Equals(n.GameModel, n.Model, StringComparison.OrdinalIgnoreCase)
                ? game : Animation.RigMaps.For(n.Model, _library.Path("chr", n.Model, quiet: true));
            return shown == null ? null : Animation.RigMappedView.Create(n, game, shown, n.Instance.Root.transform);
        }

        /// <summary>
        /// Lane B166: the rig seam of the character in <paramref name="slot"/> (null: no model attached there). Classic
        /// and Remastered without a replacement answer with today's numbers; a replacement by canonical names.
        /// </summary>
        internal Animation.IRigView? RigView(ushort slot) =>
            _actors.TryGetValue(slot, out var n) && n.Instance != null && n.Bones != null ? n.View : null;

        /// <summary>Models the incoming snapshot draws that do not yet have an instance, and how many do.</summary>
        private (int Placed, int Ready, int Failed, int Coming) Incoming(GameStateView view)
        {
            NoteLive(view);
            bool inBattle = IsBattleSnapshot(view.Current);
            var need = new Dictionary<string, int>();
            int placed = 0, failed = 0, ready = 0;
            foreach (var f in view.Actors())
            {
                if (!f.Shown || f.Actor.Model.Length == 0) continue;
                placed++;
                string visual = VisualOf(f.Actor, inBattle);
                string key = PoolKeyOf(f.Actor.Model, visual);
                if (Unreadable(key, visual)) { failed++; continue; }
                // a slot that already holds this model does not need another instance
                if (_actors.TryGetValue(f.Actor.Slot, out var held) && held.PoolKey == key && held.Instance != null)
                { ready++; continue; }
                need.TryGetValue(key, out int n);
                need[key] = n + 1;
            }
            int coming = 0;
            foreach (var pair in need)
            {
                int have = Available(pair.Key);
                ready += Math.Min(have, pair.Value);
                int inflight = Inflight(pair.Key);
                int missing = pair.Value - have;
                if (missing > 0) coming += missing;
                else if (inflight > 0) { /* a spare instantiate, not a miss */ }
            }
            return (placed, ready, failed, coming);
        }

        private bool IncomingReady(GameStateView view)
        {
            var c = Incoming(view);
            _lastIncomingComing = c.Coming;
            var w = view.Current?.World;
            bool loading = w != null && (w.SceneLoading || w.MapLoading || w.MapChange || w.CharactersLoading != 0);
            double now = Time.realtimeSinceStartupAsDouble;
            if (_placedSeen < 0) { _placedSeen = c.Placed; _placedStableSince = now; }
            else if (c.Placed != _placedSeen)
            {
                _placedSeen = c.Placed;
                _placedGrew = true;
                _placedStableSince = now;
            }
            // A cached map is ready on the snapshot that names the room, which is before the event jump places
            // anyone. Wait a moment for that burst, then for it to stop growing. A room that already has its
            // people on the first snapshot does not wait. An empty room waits at most the same moment.
            bool settling = false;
            if (_everShown && _levelSince >= 0 && now - _levelSince < 1.5)
            {
                double stable = now - _placedStableSince;
                if (c.Placed == 0 && now - _levelSince < 0.6) settling = true;
                else if (_placedGrew && stable < 0.35) settling = true;
            }
            // Lane B527: the room's first effect capture is part of the reveal too. Its textures (sins00's water,
            // fp/tex/trxtex_*) are asked for behind this hold by EffectsRuntime.PrefetchIncoming; until they land
            // the first drawn frames would miss those draws and pop them in about a second later. Bounded by the
            // same HoldLimit in MayReveal, and only while a room load is being held at all.
            bool fxWaiting = false;
            if (w != null && Effects.EffectsRuntime.Instance?.Draw is { } fx)
            {
                // Lane B527 review: this gate runs in Update, EffectsRuntime.PrefetchIncoming in LateUpdate, so a
                // gate that only reads what prefetch found can never hold on the first frame (and in practice never
                // did: the textures had landed by the time the gate next ran). Prefetch from here too, on this same
                // frame, when the room has not been revealed yet; a repeat call for the same capture only probes
                // the missing names, and once the room is shown MapLevel matches and this branch is skipped.
                if (MapLevel != w.Level)
                {
                    var host = GameHost.Instance;
                    if (host?.Game != null && view.Current != null)
                        fx.PrefetchIncoming(host.Game, view.Current, TextureRequests);
                }
                if (fx.IncomingNeedsTextures(w.Level))
                {
                    fxWaiting = true;
                    _lastIncomingComing = Math.Max(_lastIncomingComing, 1);
                    if (!_fxHoldLogged)
                    {
                        _fxHoldLogged = true;
                        Debug.Log($"ffx: holding {w.Level} until the room's effect textures are ready [{string.Join(",", fx.PendingTextureLoads())}]");
                    }
                }
            }
            return RevealNow(c.Placed, c.Ready, c.Failed, c.Coming, loading || settling || fxWaiting, false);
        }

        private readonly HashSet<string> _unreadable = new();
        private readonly Dictionary<string, int> _instantiateFails = new();
        /// <summary>Instances claimed for the incoming room, not yet on a live slot (the old picture still uses those).</summary>
        private readonly Dictionary<ushort, ActorNode> _claimed = new();
        /// <summary>Lane B462: this frame's knocked-out party members' slots (<see cref="KoEyes"/>).</summary>
        private readonly HashSet<ushort> _koEyes = new();
        private readonly HashSet<ushort> _claimKeep = new();
        private readonly List<ushort> _claimDrop = new();
        private string _claimLevel = "";

        /// <summary>A model the library or Unity's own read has given up on (not waited for).</summary>
        private bool Unreadable(string key, string visual) =>
            _unreadable.Contains(key) || _library != null && _library.Failed("chr", visual);

        /// <summary>
        /// Instances that can be given to a character who does not already hold one: the pool, the ones staged for
        /// this room, and any still on a slot the new snapshot does not keep with this model (those are pooled
        /// before the new room rents). An instance a remaining slot still needs is not free.
        /// </summary>
        private int Available(string key)
        {
            int n = 0;
            foreach (var p in _actorPool) if (p.Name == key && p.Node.Instance != null) n++;
            foreach (var p in _ready) if (p.Name == key && p.Node.Instance != null) n++;
            foreach (var pair in _actors)
            {
                var a = pair.Value;
                if (a.PoolKey != key || a.Instance == null) continue;
                if (!_liveSlots.Contains(pair.Key)) n++;
            }
            foreach (var pair in _claimed)
                if (pair.Value.PoolKey == key && pair.Value.Instance != null) n++;
            return n;
        }

        private int Inflight(string key) => _staging.TryGetValue(key, out var list) ? list.Count : 0;

        /// <summary>
        /// While the new room is not shown, instantiate the models the game is drawing there, hidden, one completion
        /// a frame so the old picture does not hitch. They sit in <see cref="_ready"/> until the reveal claims them.
        /// </summary>
        private void NoteLive(GameStateView view)
        {
            _liveSlots.Clear();
            foreach (var f in view.Actors()) _liveSlots.Add(f.Actor.Slot);
        }

        private void PrepareIncoming(GameStateView view)
        {
            if (_noHold || _library == null) return;
            // A new room gets its own two tries. Two failures hours apart must not make a model pop in forever.
            var incoming = view.Current?.World.Level ?? "";
            if (incoming != _claimLevel)
            {
                _claimLevel = incoming;
                ReleaseClaims();
                _unreadable.Clear();
                _instantiateFails.Clear();
            }
            NoteLive(view);
            DrainStaging();
            bool inBattle = IsBattleSnapshot(view.Current);
            var need = new Dictionary<string, int>();
            foreach (var f in view.Actors())
            {
                if (!f.Shown || f.Actor.Model.Length == 0) continue;
                string visual = VisualOf(f.Actor, inBattle);
                if (_library.Failed("chr", visual)) continue;
                string key = PoolKeyOf(f.Actor.Model, visual);
                need.TryGetValue(key, out int n);
                need[key] = n + 1;
            }
            int started = 0;
            foreach (var pair in need)
            {
                int missing = pair.Value - Available(pair.Key) - Inflight(pair.Key);
                if (missing <= 0) continue;
                var (gameModel, visual) = SplitPoolKey(pair.Key);
                bool swapped = !string.Equals(gameModel, visual, StringComparison.OrdinalIgnoreCase);
                bool lowReady = !swapped || _library.Path("chr", gameModel) != null || _library.Failed("chr", gameModel);
                // Ask for every model now (a request is cheap). Instantiate one a frame, so the picture
                // still showing does not hitch, and a room waits for the slowest import, not the sum.
                var asset = _library.Load("chr", visual);
                if (asset is { IsCompleted: true } && (asset.Result == null || !asset.IsCompletedSuccessfully))
                { _unreadable.Add(pair.Key); continue; }
                if (started >= 1 || !lowReady || asset is not { IsCompletedSuccessfully: true, Result: not null }) continue;
                bool drapeCloth = swapped && !CanonicalSwap(gameModel, visual);
                StartStage(pair.Key, asset.Result, drapeCloth);
                started++;
            }
            // Hold a staged instance aside, not on the live slot. The reveal counts it as ready; if the pool
            // drops it before the room is shown, the first frame has no instance (n032 on the way back to the village).
            // Replacing the slot here would take the old room's character out of the picture still on screen.
            ClaimForHold(view);
        }

        internal const int HiddenLayer = 31;

        /// <summary>Claims a staged or pooled instance for each shown slot. The old picture keeps its own nodes.</summary>
        private void ClaimForHold(GameStateView view)
        {
            _claimKeep.Clear();
            bool inBattle = IsBattleSnapshot(view.Current);
            foreach (var f in view.Actors())
            {
                var a = f.Actor;
                if (!f.Shown || a.Model.Length == 0) continue;
                string visual = VisualOf(a, inBattle);
                string key = PoolKeyOf(a.Model, visual);
                if (Unreadable(key, visual)) continue;
                if (_actors.TryGetValue(a.Slot, out var live) && live.PoolKey == key && live.Instance != null) continue;
                _claimed.TryGetValue(a.Slot, out var already);
                if (already != null && already.PoolKey == key && already.Instance != null)
                {
                    _claimKeep.Add(a.Slot);
                    continue;
                }
                if (TakeStaged(key, a.Id) is not { } staged) continue;
                if (already != null) ReleaseNode(already);
                Effects.ClothView.ResetBindings(staged.Instance!);
                SetLayer(staged.Root, HiddenLayer);
                staged.Root.SetActive(false);
                _claimed[a.Slot] = staged;
                _claimKeep.Add(a.Slot);
            }
            _claimDrop.Clear();
            foreach (var pair in _claimed)
                if (!_claimKeep.Contains(pair.Key)) _claimDrop.Add(pair.Key);
            foreach (var slot in _claimDrop)
            {
                ReleaseNode(_claimed[slot]);
                _claimed.Remove(slot);
            }
        }

        /// <summary>Puts claimed instances on their slots. The old picture has had its last frame.</summary>
        private void InstallClaims()
        {
            // A map change that never finished must not put that room's models on the room still showing.
            if (_claimLevel.Length > 0 && _claimLevel != MapLevel)
            {
                ReleaseClaims();
                return;
            }
            foreach (var pair in _claimed)
            {
                if (_actors.TryGetValue(pair.Key, out var held) && held != pair.Value) ReleaseNode(held);
                _actors[pair.Key] = pair.Value;
                RegisterActorBounds(pair.Value);
                _actorClothRevision++;
            }
            _claimed.Clear();
        }

        private void ReleaseClaims()
        {
            foreach (var pair in _claimed) ReleaseNode(pair.Value);
            _claimed.Clear();
        }

        /// <summary>An instance goes back to the pool. An empty node is destroyed. Cloth is kept with the instance.</summary>
        private void ReleaseNode(ActorNode n)
        {
            if (n.Instance != null) Pool(n);
            else if (n.Loading != null) _spareLoads.Add(n);
            else Destroy(n.Root);
        }

        private static readonly List<Transform> LayerTransforms = new(64);

        private static void SetLayer(GameObject root, int layer)
        {
            LayerTransforms.Clear();
            root.GetComponentsInChildren(true, LayerTransforms);
            for (int i = 0; i < LayerTransforms.Count; i++)
                LayerTransforms[i].gameObject.layer = layer;
            LayerTransforms.Clear();
        }

        private Looks.ModelDetail.ClothRetargetMap? BuildClothRetarget(string gameModel, string visualModel)
        {
            if (string.Equals(gameModel, visualModel, StringComparison.OrdinalIgnoreCase)
                || CanonicalSwap(gameModel, visualModel)
                || _library == null)
                return null;
            var lowPath = _library.Path("chr", gameModel);
            var highPath = _library.Path("chr", visualModel);
            if (lowPath == null || highPath == null) return null;
            var skel = Looks.ModelDetail.ModelRetarget.Build(
                gameModel, lowPath, visualModel, highPath,
                Looks.ModelDetail.ModelDetailSettings.RetargetFingers,
                Looks.ModelDetail.ModelDetailSettings.RetargetJaw);
            return Looks.ModelDetail.HighDetailClothRetarget.GetOrBuild(gameModel, lowPath, visualModel, highPath, skel);
        }

        private void StartStage(string key, ClassicLibrary.Asset asset, bool drapeCloth)
        {
            if (!_staging.TryGetValue(key, out var list)) _staging[key] = list = new();
            var (gameModel, visual) = SplitPoolKey(key);
            var clothRetarget = drapeCloth ? BuildClothRetarget(gameModel, visual) : null;
            list.Add(asset.Instantiate(transform, _cancel.Token, drapeCloth, clothRetarget));
            if (drapeCloth) PrewarmBattleHair(gameModel);
        }

        /// <summary>Lane B246: the party's battle models whose hair is being made ready (each asked once).</summary>
        private readonly List<(string Model, Task<ClassicLibrary.Asset?> Load)> _battleHair = new();

        /// <summary>
        /// Lane B246: a battle draws a party member's own model, which a room of swapped high-detail models never
        /// shows. Its hair is prepared in the background before a battle needs it, so that a battle does not start
        /// on the plain meshes.
        /// </summary>
        private void PrewarmBattleHair(string gameModel)
        {
            if (_library == null || Looks.LiveLook.Classic || string.IsNullOrEmpty(gameModel)) return;
            if (Looks.Hair.PartyHairProfile.ForModel(gameModel) == null) return;
            foreach (var entry in _battleHair) if (entry.Model == gameModel) return;
            var load = _library.Load("chr", gameModel);
            if (load != null) _battleHair.Add((gameModel, load));
        }

        private void PollBattleHair()
        {
            for (int i = _battleHair.Count - 1; i >= 0; i--)
            {
                var entry = _battleHair[i];
                if (!entry.Load.IsCompleted) continue;
                _battleHair.RemoveAt(i);
                if (entry.Load.IsCompletedSuccessfully) entry.Load.Result?.PrewarmHair();
            }
        }

        private void DrainStaging()
        {
            var done = new List<string>();
            int parked = 0;
            foreach (var pair in _staging)
            {
                var list = pair.Value;
                for (int i = list.Count - 1; i >= 0; i--)
                {
                    if (!list[i].IsCompleted) continue;
                    if (parked >= 1) continue;
                    var inst = Result(list[i]);
                    list.RemoveAt(i);
                    if (inst != null) { ParkReady(pair.Key, inst); parked++; _instantiateFails.Remove(pair.Key); }
                    else
                    {
                        _instantiateFails.TryGetValue(pair.Key, out int fails);
                        _instantiateFails[pair.Key] = ++fails;
                        if (fails >= 2) _unreadable.Add(pair.Key);
                    }
                }
                if (list.Count == 0) done.Add(pair.Key);
            }
            foreach (var name in done) _staging.Remove(name);
        }

        private void SyncAttachedDetailMesh(ActorNode n)
        {
            if (n.Instance == null || Looks.LiveLook.ClassicOnly) return;
            if (n.View.IsReplacement) { Animation.RigReadAudit.NoteLoopSubdividerSkipped(); return; }
            bool wantSmooth = Looks.ModelDetail.ModelDetailSettings.SmoothHandsEnabled;
            if (!SyncReattachedDetailMesh(n.Instance, wantSmooth)) _detailMeshSyncPending = true;
        }

        internal static bool SyncReattachedDetailMesh(ClassicLibrary.Instance instance, bool wantSmooth) =>
            StageDetailSync.Sync(instance, wantSmooth, out _);

        private void ParkReady(string key, ClassicLibrary.Instance inst)
        {
            var (gameModel, visual) = SplitPoolKey(key);
            var root = new GameObject("Actor " + visual);
            root.transform.SetParent(transform, false);
            root.SetActive(false);
            inst.Root.transform.SetParent(root.transform, false);
            inst.Root.transform.localRotation = Quaternion.Euler(0, 0, 180);
            inst.Root.SetActive(true);
            var node = new ActorNode(root, 0, gameModel, visual, key) { Instance = inst };
            Attach(node, key.GetHashCode());
            SyncAttachedDetailMesh(node);
            _ready.Add((key, node));
        }

        private void NoteReveal(GameStateView view, Snapshot s)
        {
            if (MapLevel != s.World.Level || MapLevel == _revealLevel && _revealFrame == Time.frameCount) return;
            if (_revealLevel == MapLevel) return;
            _revealLevel = MapLevel;
            _revealFrame = Time.frameCount;
            bool inBattle = IsBattleSnapshot(s);
            int placed = 0, drawing = 0;
            foreach (var f in view.Actors())
            {
                if (!f.Shown || f.Actor.Model.Length == 0) continue;
                placed++;
                string visual = VisualOf(f.Actor, inBattle);
                string key = PoolKeyOf(f.Actor.Model, visual);
                bool on = _actors.TryGetValue(f.Actor.Slot, out var n) && n.PoolKey == key && n.Instance != null && n.Root.activeInHierarchy;
                if (on) drawing++;
                else if (!Unreadable(key, visual))
                {
                    if (PopIns.Count < 32)
                    {
                        string why = n == null ? "no node" : n.Instance == null ? "no instance" : n.Root.activeSelf ? "root not in the hierarchy" : "root inactive";
                        PopIns.Add($"{MapLevel} {visual}#{f.Actor.Slot} not drawing on the room's first frame ({why})");
                    }
                }
            }
            Debug.Log($"ffx: room {MapLevel} first frame: {drawing}/{placed} placed character(s) drawing, hold {RevealHoldMs:F0} ms, "
                + $"characters loading {s.World.CharactersLoading}, scene {(s.World.SceneLoading ? 1 : 0)}");
        }
        internal sealed class MapObjectEntry
        {
            public readonly ClassicLibrary.Part[] Parts;
            public readonly bool[] HasMorph;
            public readonly bool AnyMorph;
            public readonly bool[] ParentDriven;
            public readonly bool AnyParentDriven;
            public readonly Matrix4x4[] StaticParentWorldToLocal;
            public bool HasApplied;
            public bool AppliedDrawn;
            public readonly float[] AppliedWorld = new float[12];
            public long CachedDecoded = -1;
            public bool Interpolates;
            public bool NeedsApply;
            public Pose CurPose, PrevPose;
            /// <summary>For EditMode tests: true when the last <c>ApplyObjectMesh</c> skipped transform and enabled writes.</summary>
            public bool LastSkipped;

            public MapObjectEntry(List<ClassicLibrary.Part> parts, Dictionary<Renderer, (int Kind, Vector2 Last)> morphs,
                Transform mapRoot, HashSet<Transform> drivenTransforms)
            {
                int n = parts.Count;
                Parts = parts.ToArray();
                HasMorph = new bool[n];
                ParentDriven = new bool[n];
                StaticParentWorldToLocal = new Matrix4x4[n];
                bool anyMorph = false, anyParentDriven = false;
                for (int i = 0; i < n; i++)
                {
                    var r = Parts[i].Renderer;
                    if (morphs.ContainsKey(r)) { HasMorph[i] = true; anyMorph = true; }
                    bool driven = false;
                    var t = r.transform;
                    for (var a = t.parent; a != null && a != mapRoot; a = a.parent)
                        if (drivenTransforms.Contains(a)) { driven = true; break; }
                    ParentDriven[i] = driven;
                    if (driven) anyParentDriven = true;
                    else StaticParentWorldToLocal[i] = t.parent != null ? t.parent.worldToLocalMatrix : Matrix4x4.identity;
                }
                AnyMorph = anyMorph;
                AnyParentDriven = anyParentDriven;
            }
        }

        internal static bool WorldEquals(float[] a, float[] b)
        {
            for (int i = 0; i < 12; i++)
                if (a[i] != b[i]) return false;
            return true;
        }

        private void IndexObjects()
        {
            _objectNodes.Clear();
            _morphs.Clear();
            if (_map == null) return;
            var byId = new Dictionary<uint, SortedDictionary<long, List<ClassicLibrary.Part>>>();
            var drivenTransforms = new HashSet<Transform>();
            foreach (var part in _map.Parts)
            {
                if (part.Meta.ObjId is not long id || part.Meta.Instance is not long instance) continue;
                if (!byId.TryGetValue((uint)id, out var group)) byId.Add((uint)id, group = new());
                if (!group.TryGetValue(instance, out var list)) group.Add(instance, list = new());
                list.Add(part);
                drivenTransforms.Add(part.Renderer.transform);
                if (part.Meta.AnimCt.GetValueOrDefault() <= 0) continue;
                int kind = 0;
                if (part.Meta.MimeCt == 1 && part.Mesh.blendShapeCount > 0) kind = 1;
                else foreach (var m in part.Renderer.sharedMaterials)
                {
                    if ((part.Meta.MimeCt == 3 || part.Meta.MimeCt == 4) && (m.IsKeywordEnabled("FFX_UV_MORPH") || m.IsKeywordEnabled("FFX_COLOUR_MORPH"))) { kind = 2; break; }
                    if ((part.Meta.DobjFlag.GetValueOrDefault() & 0x400) != 0 && m.IsKeywordEnabled("FFX_UV_SCROLL")) kind = 3;
                }
                if (kind != 0) _morphs.Add(part.Renderer, (kind, new Vector2(float.NaN, float.NaN)));
            }
            var mapRoot = _map.Root.transform;
            foreach (var pair in byId)
            {
                int k = 0;
                foreach (var meshes in pair.Value.Values)
                    _objectNodes.Add((pair.Key, k++), new MapObjectEntry(meshes, _morphs, mapRoot, drivenTransforms));
            }
        }

        internal static void ApplyObjectMesh(
            MapObjectEntry entry,
            SceneObject obj,
            SceneObject? prev,
            int meshIndex,
            long decoded,
            bool cut,
            float alpha,
            float span,
            bool noMorph,
            Dictionary<Renderer, (int Kind, Vector2 Last)> morphs,
            MaterialPropertyBlock morphBlock,
            ref int moved,
            bool probe,
            ref long tMatrix,
            ref long tTransform,
            ref long tMorph)
        {
            var m = obj.Meshes[meshIndex];
            if (entry.CachedDecoded != decoded)
            {
                long tm0 = probe ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
                entry.CachedDecoded = decoded;
                bool hasPrev = !cut && prev != null && meshIndex < prev.Meshes.Count;
                bool sameAsPrev = hasPrev && WorldEquals(m.World, prev!.Meshes[meshIndex].World);
                if (!hasPrev || sameAsPrev)
                {
                    entry.Interpolates = false;
                    if (!entry.HasApplied || entry.AnyParentDriven || !WorldEquals(m.World, entry.AppliedWorld))
                    {
                        entry.CurPose = ObjectMatrix(m.World);
                        entry.NeedsApply = true;
                    }
                    else
                    {
                        entry.NeedsApply = false;
                    }
                }
                else
                {
                    entry.CurPose = ObjectMatrix(m.World);
                    entry.PrevPose = ObjectMatrix(prev!.Meshes[meshIndex].World);
                    // lane B27: an update that folds several game ticks moves an object that much further
                    if (Vector3.Distance(entry.PrevPose.Position, entry.CurPose.Position) < GameStateView.WarpDistance * 4 * span)
                    {
                        entry.Interpolates = true;
                        entry.HasApplied = false;
                        entry.NeedsApply = true;
                    }
                    else
                    {
                        entry.Interpolates = false;
                        entry.NeedsApply = !entry.HasApplied || entry.AnyParentDriven || !WorldEquals(m.World, entry.AppliedWorld);
                    }
                }
                if (probe) tMatrix += System.Diagnostics.Stopwatch.GetTimestamp() - tm0;
            }

            if (entry.Interpolates)
            {
                long tm0 = probe ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
                var pose = Pose.Interpolate(entry.PrevPose, entry.CurPose, alpha);
                if (probe) tMatrix += System.Diagnostics.Stopwatch.GetTimestamp() - tm0;

                long tt0 = probe ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
                Matrix4x4 worldMat = pose.Solid ? pose.Matrix : default;
                var parts = entry.Parts;
                for (int i = 0; i < parts.Length; i++)
                {
                    var r = parts[i].Renderer;
                    r.enabled = m.Drawn;
                    if (pose.Solid)
                    {
                        var t = r.transform;
                        var parentW2L = entry.ParentDriven[i]
                            ? (t.parent != null ? t.parent.worldToLocalMatrix : Matrix4x4.identity)
                            : entry.StaticParentWorldToLocal[i];
                        // Snapshot matrices are world transforms, including map scale.
                        SetLocal(t, new Pose(parentW2L * worldMat));
                    }
                }
                entry.LastSkipped = false;
                if (probe) tTransform += System.Diagnostics.Stopwatch.GetTimestamp() - tt0;
            }
            else if (entry.NeedsApply || entry.AnyParentDriven)
            {
                long tt0 = probe ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
                var pose = entry.CurPose;
                Matrix4x4 worldMat = pose.Solid ? pose.Matrix : default;
                var parts = entry.Parts;
                for (int i = 0; i < parts.Length; i++)
                {
                    var r = parts[i].Renderer;
                    r.enabled = m.Drawn;
                    if (pose.Solid)
                    {
                        var t = r.transform;
                        var parentW2L = entry.ParentDriven[i]
                            ? (t.parent != null ? t.parent.worldToLocalMatrix : Matrix4x4.identity)
                            : entry.StaticParentWorldToLocal[i];
                        SetLocal(t, new Pose(parentW2L * worldMat));
                    }
                }
                Array.Copy(m.World, entry.AppliedWorld, 12);
                entry.AppliedDrawn = m.Drawn;
                entry.HasApplied = true;
                entry.NeedsApply = false;
                entry.LastSkipped = false;
                if (probe) tTransform += System.Diagnostics.Stopwatch.GetTimestamp() - tt0;
            }
            else if (entry.AppliedDrawn != m.Drawn)
            {
                long tt0 = probe ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
                var parts = entry.Parts;
                for (int i = 0; i < parts.Length; i++) parts[i].Renderer.enabled = m.Drawn;
                entry.AppliedDrawn = m.Drawn;
                entry.LastSkipped = false;
                if (probe) tTransform += System.Diagnostics.Stopwatch.GetTimestamp() - tt0;
            }
            else
            {
                entry.LastSkipped = true;
            }

            if (entry.AnyMorph)
            {
                long tmo0 = probe ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
                var v = noMorph || !obj.Dobj ? Vector2.zero : new Vector2(obj.Morph, obj.MorphV);
                if (!noMorph && !cut && obj.Dobj && prev?.Dobj == true
                    && Mathf.Abs(prev.Morph - v.x) < .5f && Mathf.Abs(prev.MorphV - v.y) < .5f)
                    v = Vector2.Lerp(new Vector2(prev.Morph, prev.MorphV), v, alpha);
                var parts = entry.Parts;
                for (int i = 0; i < parts.Length; i++)
                {
                    if (!entry.HasMorph[i]) continue;
                    var part = parts[i];
                    var r = part.Renderer;
                    if (!morphs.TryGetValue(r, out var morph)) continue;
                    if (v != Vector2.zero) moved++;
                    if (morph.Last == v) continue;
                    morphs[r] = (morph.Kind, v);
                    if (morph.Kind == 1 && r is SkinnedMeshRenderer skin)
                    {
                        int count = part.Mesh.blendShapeCount;
                        // glTFast creates blend-shape frames at weight 1, not Unity's usual 100.
                        skin.SetBlendShapeWeight(0, (count == 1 ? v.x : 1 - v.x) * part.Mesh.GetBlendShapeFrameWeight(0, 0));
                        if (count > 1) skin.SetBlendShapeWeight(1, v.x * part.Mesh.GetBlendShapeFrameWeight(1, 0));
                    }
                    else
                    {
                        r.GetPropertyBlock(morphBlock);
                        if (morph.Kind == 2) morphBlock.SetFloat(MorphId, v.x);
                        else morphBlock.SetVector(UvOffsetId, new Vector4(v.x, v.y, 0, 0));
                        r.SetPropertyBlock(morphBlock);
                    }
                }
                if (probe) tMorph += System.Diagnostics.Stopwatch.GetTimestamp() - tmo0;
            }
        }

        internal static bool HasNegativeMapObjectPose(MapObjectEntry entry) =>
            (entry.CurPose.Solid && entry.CurPose.Scale.x < 0f)
            || (entry.Interpolates && entry.PrevPose.Solid && entry.PrevPose.Scale.x < 0f);

        private void UpdateObjects(GameStateView view, Snapshot s)
        {
            int placed = 0, unmatched = 0, moved = 0;
            bool probe = BenchProbe.On;
            long tMatrix = 0, tTransform = 0, tMorph = 0;
            if (_map != null)
            {
                long decoded = view.Decoded;
                bool cut = view.Cut;
                float alpha = view.Alpha;
                float span = view.Span;
                bool anyNegativeScale = false;
                foreach (var obj in s.Objects)
                {
                    _previousObjects.TryGetValue(obj.Id, out var prev);
                    for (int k = 0; k < obj.Meshes.Count; k++)
                    {
                        if (!_objectNodes.TryGetValue((obj.Id, k), out var entry)) { unmatched++; continue; }
                        ApplyObjectMesh(entry, obj, prev, k, decoded, cut, alpha, span, _noMorph, _morphs, _morphBlock,
                            ref moved, probe, ref tMatrix, ref tTransform, ref tMorph);
                        if (HasNegativeMapObjectPose(entry)) anyNegativeScale = true;
                        placed++;
                    }
                }
                _mapMirrorCull.Sync(_map, maybeBoneMirrored: anyNegativeScale);
            }
            if (probe)
            {
                BenchProbe.AddTicks("objects/matrix", tMatrix);
                BenchProbe.AddTicks("objects/transform", tTransform);
                BenchProbe.AddTicks("objects/morph", tMorph);
            }
            ObjectsPlaced = placed; ObjectsUnmatched = unmatched; Morphed = (_morphs.Count, moved);
        }

        /// <summary>Lane B369: live drawn transform and interpolation state of a map object mesh (for self-tests).</summary>
        internal bool TryGetObjectTransform(uint objId, int meshIndex, out Transform? transform, out bool enabled, out bool interpolates)
        {
            if (_objectNodes.TryGetValue((objId, meshIndex), out var entry) && entry.Parts.Length > 0 && entry.Parts[0].Renderer != null)
            {
                var r = entry.Parts[0].Renderer;
                transform = r.transform;
                enabled = r.enabled && r.gameObject.activeInHierarchy;
                interpolates = entry.Interpolates;
                return true;
            }
            transform = null;
            enabled = false;
            interpolates = false;
            return false;
        }

        // This layout is shared by the camera and map objects, but an object has no -Z camera convention.
        // Direct sign flips match Gd.Space.Matrix (Mirror * M * Mirror) without two 4x4 matrix multiplies.
        internal static Pose ObjectMatrix(float[] m) => new(new Matrix4x4(
            new Vector4( m[3], -m[7], -m[11], 0),
            new Vector4(-m[0],  m[1],  m[2], 0),
            new Vector4(-m[4],  m[5],  m[6], 0),
            new Vector4(-m[8] * GameStateView.Scale, m[9] * GameStateView.Scale, m[10] * GameStateView.Scale, 1)));
        private static Matrix4x4 RowMajor(float[] m) => new Matrix4x4(
            new Vector4( m[0], -m[1], -m[2], 0),
            new Vector4(-m[4],  m[5],  m[6], 0),
            new Vector4(-m[8],  m[9],  m[10], 0),
            new Vector4(-m[12], m[13], m[14], 1));
        public static Matrix4x4 SplitPose(Matrix4x4 parent, Matrix4x4 global) => parent.inverse * global;
        private static void SetLocal(Transform t, Pose p) { t.SetLocalPositionAndRotation(p.Position, p.Rotation); t.localScale = p.Scale; }
        internal readonly struct Pose
        {
            public readonly Vector3 Position, Scale;
            public readonly Quaternion Rotation;
            public readonly bool Solid;
            public readonly bool Snap;
            public Matrix4x4 Matrix => Matrix4x4.TRS(Position, Rotation, Scale);
            public Pose(Matrix4x4 m, bool snap = false)
            {
                Position = m.GetColumn(3);
                Vector3 x = m.GetColumn(0), y = m.GetColumn(1), z = m.GetColumn(2);
                var det = Vector3.Dot(Vector3.Cross(x,y),z);
                Solid = Mathf.Abs(det) > 1e-10f;
                Snap = snap;
                var sign = det < 0 ? -1f : 1f;
                Scale = new Vector3(x.magnitude,y.magnitude,z.magnitude) * sign;
                Rotation = Solid ? Quaternion.LookRotation(z * sign,y * sign) : Quaternion.identity;
            }
            public Pose(Vector3 pos, Vector3 scale, Quaternion rot, bool snap = false) { Position=pos; Scale=scale; Rotation=rot; Solid=true; Snap=snap; }
            private Pose(Vector3 collapsedPos) { Position = collapsedPos; Scale = Vector3.zero; Rotation = Quaternion.identity; Solid = false; Snap = true; }
            /// <summary>Lane B203: decomposes a bone/rigid matrix using the shared collapse and near-singular snap rules.</summary>
            internal static Pose FromBoneMatrix(Matrix4x4 m)
            {
                Vector3 x = m.GetColumn(0), y = m.GetColumn(1), z = m.GetColumn(2);
                float det = Vector3.Dot(Vector3.Cross(x, y), z);
                if (PoseBlend.IsCollapsed(x, y, z, det)) return new Pose((Vector3)m.GetColumn(3));
                return new Pose(m, PoseBlend.NeedsSnapDet(det));
            }
            // lane B191 / B203: delegates to the single shared PoseBlend helper (same-hand blend, opposite-hand / snap-only snap)
            public static Pose Interpolate(Pose a, Pose b, float t)
            {
                if (!(a.Solid && b.Solid)) return b;
                PoseBlend.BlendTRS(
                    a.Position, a.Rotation, a.Scale, a.Snap,
                    b.Position, b.Rotation, b.Scale, b.Snap,
                    t, out var pos, out var rot, out var scale, out bool snapped);
                return snapped
                    ? (PoseBlend.PickFirst(t) ? a : b)
                    : new Pose(pos, scale, rot);
            }
            internal static bool OtherHand(Pose a, Pose b) =>
                PoseBlend.OtherHand(a.Scale, b.Scale);
        }

        /// <summary>
        /// Lane B22: a character's size as the game poses it against as drawn (<see cref="MeasureSize"/>). Ratio compares
        /// the drawn bones with the game's blended as Tick blends them; Unblended with the newest update alone; Blend is the
        /// weight of the newest update (1: none); Travel is the bones' mean move between the two updates, and Speed that
        /// move against the size (how fast the pose changed).
        /// </summary>
        internal readonly struct Size
        {
            public readonly float Game, Drawn, Ratio, Unblended, Blend, Travel, Speed;
            public readonly int Bones;
            public Size(float game, float drawn, float ratio, int bones, float unblended, float blend, float travel, float speed)
            { Game = game; Drawn = drawn; Ratio = ratio; Bones = bones; Unblended = unblended; Blend = blend; Travel = travel; Speed = speed; }
        }
        /// <summary>
        /// A slot's drawn character. It is its own classic rig view (lane B166): <see cref="Animation.ClassicRigView"/> holds
        /// the root, instance and bone driver, so Classic builds nothing for the seam. <see cref="Mapped"/> is the named
        /// view, made only for a replacement (or <c>--rig-seam=identity</c>).
        /// </summary>
        private sealed class ActorNode : Animation.ClassicRigView
        {
            public ushort Id;
            public string GameModel;
            public string Model;
            public string PoolKey;
            public bool Seen;
            public Task<ClassicLibrary.Instance?>? Loading;
            public Looks.ModelDetail.ProceduralBlink? Blink;
            /// <summary>Lane B166: the rig-map view of a replacement (null: classic, the node itself answers).</summary>
            public Animation.RigMappedView? MappedView;
            /// <summary>Lane B173: the rig view of a retargeted replacement (e.g. stand-in humanoid); active in either look.</summary>
            public Animation.RetargetRigView? RetargetView;
            /// <summary>Lane B173: cloth/hair chain driver on a replacement model (null on Classic: zero cost).</summary>
            public Animation.ClothChainDriver? ClothChains;
            /// <summary>
            /// Lane B589: a swapped high-detail model (<c>c10x</c> on its <c>c00x</c>'s motions) has no
            /// <see cref="ClothChains"/>: standing, the game poses its cloth (HD Rikku's strips take c007's strip elements).
            /// A ragdoll's Direct override stops that pose and moves only its bodies, so the cloth froze in the fall pose.
            /// This driver hangs its cloth runs while the body is a ragdoll (<see cref="RagdollClothWanted"/>), made on the
            /// first ragdolled frame and reset when the game poses it again.
            /// </summary>
            public Animation.ClothChainDriver? RagdollCloth;
            /// <summary>Lane B589: an outfit on the canonical rig (FFX-2, the wedding dress) also hangs its rig map's hair
            /// and cloth chains while lying; its standing <see cref="ClothChains"/> waits until the body gets up.</summary>
            public Animation.RigMap? RagdollClothMap;
            public bool RagdollClothWanted, RagdollClothTried, RagdollClothStepping;
            /// <summary>Whether <see cref="MappedView"/> was asked for (a node attached in Classic is asked on its first
            /// Remastered frame with the seam on).</summary>
            public bool MappedTried;
            /// <summary>Lane B166: the snapshot record this node was last placed from, and how it was blended.</summary>
            public Actor? Frame, FramePrevious;
            public float FrameAlpha = 1;
            /// <summary>The seam a reader asks: a retargeted replacement view, else the mapped view, else this node (today's numbers).</summary>
            public Animation.IRigView View => RetargetView != null ? RetargetView : MappedView != null && !Looks.LiveLook.Classic ? MappedView : this;
            /// <summary>Lane B22: the hidden models last applied to <see cref="Instance"/>'s submeshes.</summary>
            public ulong HiddenApplied;
            /// <summary>Lane B193/B326: last HSV pass, Remastered stone surface, and shade tint values applied to <see cref="Instance"/>.</summary>
            public Vector4 HsvApplied = ActorStoneLook.DefaultHsv;
            public Vector4 StoneApplied;
            public Vector4 TintApplied = ActorStoneLook.DefaultTint;
            public int StoneMeshSwaps = -1;
            /// <summary>Lane B324: hash of last character texture animation layers applied to <see cref="Instance"/>.</summary>
            public ulong CharTexAnimApplied;
            public BodyOverride? Override;
            public ActorFader? Fader;
            public readonly SkinMirrorCull MirrorCull = new();
            /// <summary>Lane B419: true while base parts are disabled because this slot lives in PhyreScene's off-world cluster (+0x1234).</summary>
            public bool OffWorldHidden;
            /// <summary>Lane B482: the game element whose shown bone is collapsed on a retargeted holder (-1: none), and
            /// the bone collapsed last frame (the pose job restores its scale once it is no longer collapsed).</summary>
            public int CollapseElement = -1;
            public Transform? Collapsed;
            public ActorNode(GameObject root, ushort id, string gameModel, string visualModel, string poolKey) : base(root)
            { Id = id; GameModel = gameModel; Model = visualModel; PoolKey = poolKey; }
        }
        /// <summary>Lane B188: bumped whenever an actor slot changes instance, attaches a mesh, swaps pool key, or changes detail mesh.</summary>
        internal int ActorClothRevision => _actorClothRevision + ClassicLibrary.MeshSwaps;
        private int _actorClothRevision;

        private void SyncActorDetailMeshes()
        {
            if (Looks.LiveLook.ClassicOnly) return;
            int lookRev = Looks.LiveLook.Revision;
            int setRev = Looks.ModelDetail.ModelDetailSettings.Revision;
            bool hair = Looks.Hair.PartyHairSettings.Enabled;
            if (lookRev == _detailLookRev && setRev == _detailSettingsRev && hair == _detailHair && !_detailMeshSyncPending) return;
            _detailHair = hair;
            _detailLookRev = lookRev;
            _detailSettingsRev = setRev;
            bool wantSmooth = Looks.ModelDetail.ModelDetailSettings.SmoothHandsEnabled;
            bool allReady = true;
            foreach (var n in _actors.Values)
                if (n.Instance != null && !n.View.IsReplacement && !n.Instance.SyncDetailMeshes(wantSmooth)) allReady = false;
            foreach (var n in _claimed.Values)
                if (n.Instance != null && !n.View.IsReplacement && !n.Instance.SyncDetailMeshes(wantSmooth)) allReady = false;
            _detailMeshSyncPending = !allReady;
            _actorClothRevision++;
        }
        private void UpdateActors(GameStateView view)
        {
            int models = 0, posed = 0, pending = 0, attaches = 0;
            if (_deathFadeLevel != MapLevel || view.Current is { World: { Battle: false } } || Looks.LiveLook.Classic)
            {
                _deathFades.Clear();
                _deathFadeLevel = MapLevel;
            }
            // The hold parked these off the live slots. Put them on now, and pool the picture that just ended.
            InstallClaims();
            bool inBattle = IsBattleSnapshot(view.Current);
            int boundsLookRev = Looks.LiveLook.Revision;
            int boundsSetRev = Looks.ModelDetail.ModelDetailSettings.Revision;
            if (_boundsLevel != MapLevel || _boundsLookRev != boundsLookRev || _boundsSettingsRev != boundsSetRev || _boundsInBattle != inBattle)
            {
                _boundsLevel = MapLevel;
                _boundsLookRev = boundsLookRev;
                _boundsSettingsRev = boundsSetRev;
                _boundsInBattle = inBattle;
                SyncModelBoundsRegistry(inBattle);
            }
            var actors = view.Actors();
            // Hand models the new room does not use back first, so its party takes them instead of loading copies.
            RetireUnseen(actors);
            DrainSpareLoads();
            SyncActorDetailMeshes();
            foreach (var n in _actors.Values) n.Seen = false;
            // lane B22: the parts the game hides, for the update drawn
            // lane B181: characters drawn/faded through PhyreScene_DrawMostVFX (aeon KO, dismiss, summon)
            // lane B193: per-character HSV pass state and Petrify (stone) status
            if (GameHost.Instance?.Game is { } game && view.Current is { } drawnState)
            {
                _hidden.Read(game, view.Decoded, drawnState.Update);
                if (!_noVfxActors) _vfxActors.Read(game, view.Decoded, drawnState.Update);
                _meshMatrices.Read(game, view.Decoded, drawnState.Update, view.Previous?.Update ?? drawnState.Update);
                _stoneLook.Read(game, view.Decoded, drawnState.Update, view.Previous?.Update ?? drawnState.Update);
                _charTexAnim.Read(game, view.Decoded, drawnState.Update, _library?.TextureRequests);
            }
            uint gameUpdate = view.Current?.Update ?? 0;
            // lane B462: who is knocked out this frame (their eyes are shut)
            KoEyes.Slots(view.Current, _koEyes);
            int magic = view.Current?.Effects.Magic ?? 0;
            var snapActors = view.Current?.Actors;
            var battleView = UI.Battle.BattleData.Shared.View;
            if (view.Current is { } stoneCur)
            {
                bool stonePaused = stoneCur.World.Paused || stoneCur.Menus.EscMenu || GameStateView.Frozen;
                double stoneTime = !view.Cut && view.Previous is { } stonePrev && stonePrev.World.Level == stoneCur.World.Level
                    ? stonePrev.GameTime + (stoneCur.GameTime - stonePrev.GameTime) * Mathf.Clamp01(view.Alpha)
                    : stoneCur.GameTime;
                _stoneLook.BeginFrame(inBattle, MapLevel, stoneTime, stonePaused, view.Cut);
            }
            if (view.Current is { World: { Battle: false } })
            {
                if (_portraitSlots.Count > 0) _portraitSlots.Clear();
                if (_portraitReserveSlots.Count > 0 || _reserveClips.Count > 0)
                {
                    _portraitReserveSlots.Clear();
                    _reserveRestApplied.Clear();
                    _reserveClips.Clear();
                    _reserveHolderCache.Clear();
                    _reserveClock.Detach();
                }
                // lane B284: the battle's gear models go with the battle
                if (_reserveGearStage.Count > 0) _reserveGearStage.Clear();
            }
            _poseBatch.BeginFrame();
            float actorAlpha = view.Cut ? 1 : view.Alpha;
            bool clipsAllowed = !Looks.LiveLook.Classic || Animation.ClipOverrides.AllowInClassic;
            bool mappedSeam = WantsMappedView();
            bool standIns = Animation.StandInHumanoid.Active;
            _socketProps.Clear();
            _directSocketProps.Clear();
            _collapseHolders.Clear();
            _reserveHolderNodes.Clear();
            _replacementClothCount = 0;
            double reserveTime = _portraitReserveSlots.Count > 0 && view.Current is { } reserveCur
                ? _reserveClock.Advance(view.Previous?.GameTime ?? reserveCur.GameTime, reserveCur.GameTime,
                    !view.Cut && view.Previous != null, actorAlpha, reserveCur.World.Paused || reserveCur.Menus.EscMenu)
                : _reserveClock.Seconds;
            foreach (var f in actors)
            {
                var a = f.Actor;
                string visual = a.Model.Length > 0 ? VisualOf(a, inBattle) : "";
                string key = visual.Length > 0 ? PoolKeyOf(a.Model, visual) : "";
                bool swapped = visual.Length > 0 && !string.Equals(a.Model, visual, StringComparison.OrdinalIgnoreCase);
                if (_actors.TryGetValue(a.Slot, out var n) && n.PoolKey == key && n.Instance != null && n.Id != a.Id)
                    n.Id = a.Id; // the reveal counted this instance; a new id must not drop it
                else if (n == null || n.Id != a.Id || n.PoolKey != key)
                {
                    _deathFades.Remove(a.Slot);
                    _stoneLook.ClearSlot(a.Slot);
                    _charTexAnim.ClearSlot(a.Slot);
                    ClearReserveSlot(a.Slot);
                    if (n != null) ReleaseNode(n);
                    n = Rent(a.Model, visual, key, a.Id, f.Shown);
                    _actors[a.Slot] = n;
                    _actorClothRevision++;
                }
                // A slot can already have an empty node while a spare instance sits staged. The reveal counts that
                // spare as ready; claim it, or the first frame draws the room without this character.
                // A hidden actor must not take the spare the reveal counted for a shown one; after reveal it may reuse _actorPool.
                if (n.Instance == null && visual.Length > 0 && TakeStaged(key, a.Id, f.Shown, _revealLevel == MapLevel) is { } staged)
                {
                    if (n.Loading != null) _spareLoads.Add(n);
                    else if (n != staged) Destroy(n.Root);
                    n = staged;
                    _actors[a.Slot] = n;
                    _actorClothRevision++;
                }
                n.Seen = true;
                // the room's first frame attaches every load that already finished; later frames stay at three so play does not hitch
                int attachCap = _revealLevel == MapLevel ? 3 : 64;
                if (n.Instance == null && n.Loading?.IsCompleted == true && attaches < attachCap)
                {
                    n.Instance = Result(n.Loading);
                    if (n.Instance != null)
                    {
                        n.Instance.Root.transform.localRotation = Quaternion.Euler(0, 0, 180); // exporter FlipXY, not a handedness conversion
                        Attach(n, a.Slot * 31 + n.Model.GetHashCode());
                        SyncAttachedDetailMesh(n);
                        n.Instance.Root.SetActive(true);
                        attaches++;
                        _actorClothRevision++;
                    }
                }
                else if (n.Instance != null && !n.Instance.Root.activeSelf)
                {
                    n.Instance.Root.SetActive(true);
                    _actorClothRevision++;
                }
                if (n.Instance == null && n.Loading == null && visual.Length != 0)
                {
                    // Request both visual (c10x) and low (c00x for retargeting) in parallel so imports overlap.
                    var visualLoad = _library!.Load("chr", visual);
                    bool lowReady = !swapped || _library.Path("chr", a.Model) != null || _library.Failed("chr", a.Model);
                    if (lowReady && visualLoad?.IsCompletedSuccessfully == true && visualLoad.Result != null)
                    {
                        bool drapeCloth = swapped && !CanonicalSwap(a.Model, visual);
                        var clothRetarget = drapeCloth ? BuildClothRetarget(a.Model, visual) : null;
                        // Lane B246: a room not shown yet waits for its characters' hair under the cover; a character that
                        // arrives in play is shown on the plain meshes at once and takes its hair when it is ready.
                        n.Loading = visualLoad.Result.Instantiate(n.Root.transform, _cancel.Token, drapeCloth, clothRetarget,
                            waitHair: _revealLevel != MapLevel);
                    }
                }
                if (n.Instance == null && visual.Length != 0 && !_library!.Failed("chr", visual) && f.Shown) pending++;
                // lane R5: a body someone else poses (a ragdoll) may stay drawn while the game hides it, at its own place.
                // lane B108: a battler (or its held weapon) culled only by the game's camera stays posed on HiddenLayer
                // while the CTB bar shows its avatar, so off-camera enemy/party avatars keep animating without drawing
                // into the main camera, shadows, outlines, or cloth.
                var over = n.Override;
                var previous = !view.Cut && f.Previous is { } p && view.Interpolates(p, a) ? p : null;
                bool vfxDrawn = !_noVfxActors && _vfxActors.IsDrawn(a.Slot)
                    && a.Hidden == 0 && (a.Flags2 & 0x20u) == 0 && !GameStateView.ZeroSize(a.World);
                bool prevShown = previous != null && (GameStateView.Drawn(previous) || (!_noVfxActors && _vfxActors.WasDrawn(a.Slot)));
                float vfxOpacity = _noVfxActors ? 1f : _vfxActors.Opacity(a.Slot, prevShown, f.Alpha, view.Cut);
                // review (B181): a body the game dissolves in its own VFX pass (an aeon's departure) follows the game's
                // alpha alone; a fallback death fade never hides it under the game's dissolve
                float forced = view.Current is { } current ? YieldToGame(ForcedFade(a.Slot, current.Update, actorAlpha), vfxDrawn) : -1f;
                bool shown = ((f.Shown || vfxDrawn) && vfxOpacity > VfxActorDraws.ZeroThreshold)
                    || over is { KeepShown: true } || forced > 0f;
                if (forced == 0f) shown = false;
                // Lane B572: a model one of our screens stands in for (the NavMap's route marks under our board) is held
                // out of the frame; the game's actor itself is untouched
                if (GameModelHolds.Any && GameModelHolds.Hidden(a.Model)) shown = false;
                // Lane B482: B302's hide of Rikku's claw on her FFX-2 swaps is gone; the swap's forearm is collapsed instead
                // (CollapseHiddenParts), as the game hides c007's forearm while the claw replaces it.
                bool portraitOnly = !shown && forced != 0f && !UI.Battle.BattlePortraits.OffscreenFreeze
                    && n.Instance != null && !HideCharacters
                    && IsPortraitSlot(a.Slot, a.Parent, snapActors, _portraitSlots, battleView)
                    && (GameStateView.CulledByGameCamera(a, magic) || GameStateView.HiddenByBattleCamera(a, magic));
                bool reservePortrait = !shown && !portraitOnly && _portraitReserveSlots.Contains(a.Slot) && n.Instance != null && !HideCharacters;
                // lane B284: a reserve member's gear is ReserveGearStage's (the save's worn gear), never the game's actors
                // (a member swapped out mid-battle may keep them, one who started in reserve has none: one rule for both)
                bool active = (shown || portraitOnly || reservePortrait) && n.Instance != null && !HideCharacters;
                if (n.Instance != null)
                {
                    if (shown && n.Root.layer != 0) SetLayer(n.Root, 0);
                    else if ((portraitOnly || reservePortrait) && n.Root.layer != HiddenLayer) SetLayer(n.Root, HiddenLayer);
                }
                n.Root.SetActive(active);
                if (reservePortrait)
                {
                    DisposeActorFade(ref n.Fader, n.MirrorCull);
                    n.Root.transform.SetPositionAndRotation(new Vector3(0f, -10000f, 0f), Quaternion.identity);
                    n.Root.transform.localScale = Vector3.one;
                    _reserveHolderNodes.Add(a.Slot);
                    if (!_noHiddenParts)
                    {
                        // lane B511: the reserve portrait's parts by the menus' one rule (its actor is always in the battle),
                        // lane B542: on the pose set of the idle it plays (a field idle the actor stood in takes the field's)
                        _reserveClips.TryGetValue(a.Slot, out var rClip);
                        ulong rMask = UI.MenuFigure.PartsMask(_hidden.Mask(a.Slot), n.GameModel, n.Model,
                            _reserveWeaponPlaced.Contains(a.Slot) && string.Equals(n.GameModel, "c007", StringComparison.OrdinalIgnoreCase),
                            UI.MenuFigure.PoseOf(rClip));
                        n.HiddenApplied = _hidden.Apply(n.Instance!, rMask, n.HiddenApplied);
                    }
                    bool reserveStoneForce = n.StoneMeshSwaps != ClassicLibrary.MeshSwaps
                        && !ActorStoneLook.IsDefault(n.HsvApplied, n.StoneApplied, n.TintApplied);
                    n.StoneMeshSwaps = ClassicLibrary.MeshSwaps;
                    _stoneLook.Apply(a.Slot, n.Instance!, inBattle, Looks.LiveLook.Classic, f.Alpha, view.Cut,
                        ref n.HsvApplied, ref n.StoneApplied, ref n.TintApplied, force: reserveStoneForce);
                    // lane B145: the member's own idle loop, every drawn frame, by the game's clock (blended GameTime:
                    // follows game speed, frozen while paused); clips load off the main thread so the first open never
                    // hitches and BattlePortraits skips drawing until the first pose is applied
                    bool applied = _reserveRestApplied.Contains(a.Slot);
                    if (n.Bones is { BoneCount: > 0 } reserveBones)
                    {
                        var cache = EnsureReserveHolderCache(a.Slot, n);
                        bool hasRetarget = cache.RetargetClip != null;
                        bool first = false;
                        if (!applied)
                        {
                            string idleModel = UI.PartyPicker.PartyPickerStage.ResolveIdleModel(n.GameModel, n.Model, hasRetarget);
                            uint fallbackMotion = string.Equals(idleModel, n.GameModel, StringComparison.OrdinalIgnoreCase) ? a.Motion : 0u;
                            if (!ReserveIdle.TryFor(idleModel, fallbackMotion, out var loaded))
                                continue;
                            _reserveRestApplied.Add(a.Slot);
                            _reserveClips[a.Slot] = loaded;
                            first = true;
                        }
                        if (_reserveClips.TryGetValue(a.Slot, out var idle) && idle != null && !(ReserveIdleBenchOff && !first))
                        {
                            long tIdle = BenchProbe.Begin();
                            // members start at different points of their loops, so the rows do not breathe in step
                            // (in double and wrapped to the loop, so hours of play keep the blend smooth)
                            double at = reserveTime + a.Slot * 0.37;
                            float seconds = (float)(at % idle.Length);
                            if (cache.RetargetClip != null)
                            {
                                posed += cache.RetargetClip.Evaluate(idle, seconds, reserveBones);
                                // review B511: the idle clock wraps at the loop's end: one step across the seam, not a cut
                                cache.Figure!.AfterPose(seconds, (float)idle.Length);
                            }
                            else
                            {
                                posed += reserveBones.Play(idle, seconds);
                                PoseReserveExtraBones(a.Slot, n, idle, seconds);
                            }
                            ReserveIdlePlays++;
                            BenchProbe.End("pose/reserve_idle", tIdle);
                        }
                        else if (first) { reserveBones.Invalidate(); reserveBones.Rest(); }
                    }
                    else
                    {
                        _reserveRestApplied.Add(a.Slot);
                    }
                    continue;
                }
                ClearReserveSlot(a.Slot);
                if (!active || n.Instance == null)
                {
                    DisposeActorFade(ref n.Fader, n.MirrorCull);
                    continue;
                }
                if (portraitOnly)
                {
                    // Off-camera CTB avatars posed only on HiddenLayer stay opaque and avoid cloning fade materials.
                    DisposeActorFade(ref n.Fader, n.MirrorCull);
                }
                else
                {
                    // The game's actor alpha is the body's own fade. Only interpolate it between two snapshots of
                    // the same actor; at a cut or a new actor the current update is the truth.
                    // lane B519: a body its owner holds on the field (a KO'd fighter lying through a summon) ignores the
                    // game's alpha (the party's fade out for an aeon and back in after it); the game's own dissolve and a
                    // fallback death fade still apply (Battle.Ragdolls.KoBodyDraw.Opacity)
                    float opacity = Battle.Ragdolls.KoBodyDraw.Opacity(over is { HoldOpaque: true },
                        ActorFader.Opacity(a, previous, f.Alpha, view.Cut), _noVfxActors ? 1f : vfxOpacity, forced);
                    ApplyActorFade(ref n.Fader, n.MirrorCull, n.Instance.Root, opacity);
                }
                if (over is { OwnsRoot: true }) n.Root.transform.SetPositionAndRotation(over.RootPosition, over.RootRotation);
                else n.Root.transform.SetPositionAndRotation(f.Root.Origin, f.Root.Rotation);
                n.Frame = a; n.FramePrevious = f.Previous; n.FrameAlpha = actorAlpha;
                if (mappedSeam && !n.MappedTried) { n.MappedTried = true; n.MappedView = CreateMappedView(n); AttachIdentityRetarget(n); }
                // lane B166: a prop the game holds is re-placed on its holder's socket after the poses (replacements only)
                // review (B168): and on the stand-in, in either look (it is retargeted in both)
                // lane B176: and on swapped high-detail field models (posed through the animation layer)
                // lane B482: on every retargeted holder, whatever setting made the swap (HD battle models, outfits);
                // PlaceOnSockets passes over a holder with neither a retarget nor a mapped view
                if (a.Parent >= 0 && Animation.HeldGear.PlanFor(
                        _actors.TryGetValue((ushort)a.Parent, out var heldBy) ? heldBy.Model : null, a.ParentBone,
                        overrideActive: over != null) == Animation.HeldGear.HeldPlan.Socket) _socketProps.Add(n);
                // the size the game gives the character in its root matrix (an aeon's: Valefor's is 4;
                // Sin's right fin carries a negative determinant: snap across handedness flips instead of lerping through zero)
                var size = RootScale(a.World);
                if (f.Previous != null)
                {
                    var prevSize = RootScale(f.Previous.World);
                    size = PoseBlend.OtherHand(prevSize, size)
                        ? (PoseBlend.PickFirst(f.Alpha) ? prevSize : size)
                        : Vector3.Lerp(prevSize, size, f.Alpha);
                }
                n.Root.transform.localScale = size;
                models++;
                n.CollapseElement = -1;
                if (!_noHiddenParts)
                {
                    ulong gameMask = _hidden.Mask(a.Slot);
                    ulong mask = Looks.ModelDetail.ModelDetailSettings.RemapHiddenPartsMask(n.GameModel, n.Model, gameMask);
                    // lane B568: the walking model hides its parts by the pose set it plays, not by the leader's models
                    if (a.Slot == _walkSlot && mask != ulong.MaxValue && WalkModel.IsCrossCharacter(n.GameModel, n.Model))
                        mask = WalkModel.WalkerHiddenParts(n.Model, WalkerPlaysOwnMove(n.Model, a.Motion));
                    n.HiddenApplied = _hidden.Apply(n.Instance, mask, n.HiddenApplied);
                    // lane B482: a swap cannot cut the hidden part away by model id; its bone is collapsed after the poses
                    if (swapped) n.CollapseElement = Looks.ModelDetail.ModelDetailSettings.HiddenPartElement(n.GameModel, gameMask);
                }
                if (n.CollapseElement >= 0 || n.Collapsed != null) _collapseHolders.Add(n);
                bool offWorld = !DisableMeshMatrices && _meshMatrices.IsOffWorld(a.Slot);
                if (n.OffWorldHidden != offWorld)
                {
                    n.OffWorldHidden = offWorld;
                    var baseParts = n.Instance.Parts;
                    for (int pi = 0; pi < baseParts.Count; pi++)
                        if (baseParts[pi].Renderer != null) baseParts[pi].Renderer.enabled = !offWorld;
                }
                int stoneHolder = (!Looks.LiveLook.Classic && inBattle && a.Parent >= 0 && _stoneLook.HasActiveTransitions && !ActorGroup.Disabled)
                    ? ActorGroup.HolderOf(snapActors, a.Slot, UI.Battle.BattleData.Shared.View)
                    : -1;
                bool stoneForce = n.StoneMeshSwaps != ClassicLibrary.MeshSwaps
                    && !ActorStoneLook.IsDefault(n.HsvApplied, n.StoneApplied, n.TintApplied);
                n.StoneMeshSwaps = ClassicLibrary.MeshSwaps;
                _stoneLook.Apply(a.Slot, n.Instance, inBattle, Looks.LiveLook.Classic, f.Alpha, view.Cut, ref n.HsvApplied, ref n.StoneApplied, ref n.TintApplied, stoneHolder, stoneForce);
                _charTexAnim.Apply(a.Slot, n.GameModel, n.Model, n.Instance, _library, ref n.CharTexAnimApplied, _koEyes.Contains(a.Slot));
                var bones = n.Bones!;
                if (bones.BoneCount > 0)
                    _poseBatch.Enqueue(bones, a, f.Previous, view.Decoded, actorAlpha, over,
                        bones.Retarget != null && (bones.RetargetAlways || !Looks.LiveLook.Classic),
                        // lane B172: pack clips never show in Classic
                        clipsAllowed, view.Span);
                bool ragdollCloth = n.RagdollClothWanted && WantsRagdollCloth(n);
                if (n.ClothChains != null || ragdollCloth) _replacementClothCount++;
                if (bones.RigidCount > 0)
                {
                    long tRigid = BenchProbe.Begin();
                    posed += bones.TickRigid(a, f.Previous, actorAlpha, over);
                    if (tRigid != 0)
                    {
                        long ticks = System.Diagnostics.Stopwatch.GetTimestamp() - tRigid;
                        BenchProbe.AddTicks("pose/rigid", ticks);
                        BenchProbe.AddTicks("pose/bones_total", ticks);
                    }
                }
            }
            posed += _poseBatch.Execute();
            // lane B514: the walking model moves as its own character (after the batch, before sockets and cloth)
            if (_walkSlot >= 0) posed += PoseWalkerOwnMove(view);
            _posedFrame = Time.frameCount;
            if (_poseBatch.LastRetargeted > 0 && Animation.RetargetReport.On) ReportRetarget();
            if (_collapseHolders.Count > 0) CollapseHiddenParts(_collapseHolders);
            if (_socketProps.Count > 0) PlaceOnSockets(_socketProps, deferDirect: true);
            PlaceReserveGear();
            // lane B116: procedural eyelid-bone blink on swapped c10x field models (after PoseBatch writes rest poses).
            // lane B339: keep single-sided skinned cull parity in sync with mirrored bones/bindposes (0 alloc steady state).
            float dt = Time.unscaledDeltaTime;
            bool worldPaused = view.Current?.World.Paused == true;
            foreach (var kv in _actors)
            {
                var n = kv.Value;
                if (n.Root != null && n.Root.activeSelf)
                {
                    if (n.Blink != null) { n.Blink.Shut = _koEyes.Contains(kv.Key); n.Blink.Tick(gameUpdate, dt, worldPaused); }
                    if (n.Instance != null)
                        n.MirrorCull.Sync(n.Instance, n.Fader, maybeBoneMirrored: n.Bones == null || n.Bones.HasMirroredBone);
                }
            }
            _meshMatrixLookup ??= LookupActorForMeshMatrix;
            _meshMatrices.Sync(transform, _meshMatrixLookup, view.Alpha, view.Cut, HideCharacters || DisableMeshMatrices);
            // lane B19: a room whose 2D layers are not shown yet, or whose animations' frame textures are still
            // read, is not complete either (a held picture taken before shows the room without its layers, or the
            // materials' own textures, by load timing). Unseen actors were already pooled at the start of this
            // update, so the new room can rent them.
            if (_layers.Pending(_mapAssetLevel) || _mapAnimations?.Loading == true || _layers.Animations?.Loading == true) pending++;
            Posed = (models, posed); ModelsPending = pending;
            if (models > 0) TrimReady();
            TrimPool();
        }

        /// <summary>
        /// Restores <paramref name="mirrorCull"/> before <paramref name="fader"/> captures or releases materials so
        /// <see cref="ActorFader"/> always captures and restores the actor's real library materials rather than a
        /// <see cref="SkinMirrorCull"/> clone.
        /// </summary>
        internal static void ApplyActorFade(ref ActorFader? fader, SkinMirrorCull mirrorCull, GameObject root, float opacity)
        {
            if (opacity >= .999f)
            {
                DisposeActorFade(ref fader, mirrorCull);
                return;
            }
            if (fader == null)
            {
                mirrorCull.Restore();
                fader = new ActorFader();
            }
            fader.Apply(root, opacity);
        }

        internal static void DisposeActorFade(ref ActorFader? fader, SkinMirrorCull mirrorCull)
        {
            if (fader == null) return;
            mirrorCull.Restore(fader);
            fader.Dispose();
            fader = null;
        }

        /// <summary>The pool keeps a few models for the next room. Called after this frame has claimed what it needs.</summary>
        private void TrimPool()
        {
            while (_actorPool.Count > 16)
            {
                var n = _actorPool[0].Node;
                _actorPool.RemoveAt(0);
                n.MirrorCull.Dispose();
                n.Fader?.Dispose();
                n.Fader = null;
                n.Instance?.DisposeCloth();
                Destroy(n.Root);
            }
        }

        /// <summary>Staged models the room did not claim are dropped (a few are kept, for the next room of the same people).</summary>
        private void TrimReady()
        {
            while (_ready.Count > 4)
            {
                var n = _ready[0].Node;
                _ready.RemoveAt(0);
                n.MirrorCull.Dispose();
                n.Fader?.Dispose();
                n.Fader = null;
                n.Instance?.DisposeCloth();
                Destroy(n.Root);
            }
        }

        /// <summary>Actors the snapshot no longer has go back to the pool before the new room rents.</summary>
        private void RetireUnseen(IReadOnlyList<GameStateView.ActorFrame> actors)
        {
            _liveSlots.Clear();
            for (int i = 0; i < actors.Count; i++) _liveSlots.Add(actors[i].Actor.Slot);
            _missing.Clear();
            foreach (var pair in _actors)
                if (!_liveSlots.Contains(pair.Key))
                {
                    _deathFades.Remove(pair.Key);
                    _missing.Add(pair.Key);
                }
            foreach (var slot in _missing) { _stoneLook.ClearSlot(slot); _charTexAnim.ClearSlot(slot); ReleaseNode(_actors[slot]); _actors.Remove(slot); _actorClothRevision++; }
        }
        /// <summary>
        /// The size a character's root matrix carries on top of the game's model scale (its rotation x 0.001): each
        /// row's length x 1000, one a local axis. Most characters' is 1; the game draws an aeon larger this way
        /// (Valefor: 4). <see cref="GameStateView.FieldTransform"/> normalises the axes, so the placement applies
        /// it. One for an axis without a length (a parked object's matrix is all zero, and it is not drawn).
        /// </summary>
        public static Vector3 RootScale(float[] world)
        {
            static float Axis(float[] m, int r)
            {
                float x = m[4 * r], y = m[4 * r + 1], z = m[4 * r + 2];
                float length = Mathf.Sqrt(x * x + y * y + z * z) * 1000f;
                return length > 1e-3f && !float.IsNaN(length) && !float.IsInfinity(length) ? length : 1f;
            }
            float sx = Axis(world, 0), sy = Axis(world, 1), sz = Axis(world, 2);
            // Lane B339: GameStateView.FieldTransform preserves the reflection in its Basis, whose GetRotationQuaternion
            // negates all three columns so R(q) = -Basis (det +1). Carrying the negative determinant sign onto all three
            // scale components recovers R(q) * diag(-sx, -sy, -sz) = +Basis * diag(sx, sy, sz) for every reflection.
            // Use the normalised determinant with FieldTransform's 1e-5 fallback threshold so degenerate/sheared matrices
            // whose FieldTransform fell back to Basis.Identity (det +1) stay positive here too.
            Vector3 r0 = new(world[0], world[1], world[2]);
            Vector3 r1 = new(world[4], world[5], world[6]);
            Vector3 r2 = new(world[8], world[9], world[10]);
            float l0 = r0.magnitude, l1 = r1.magnitude, l2 = r2.magnitude;
            if (l0 > 1e-6f && l1 > 1e-6f && l2 > 1e-6f)
            {
                float normDet = Vector3.Dot(Vector3.Cross(r0 / l0, r1 / l1), r2 / l2);
                if (float.IsFinite(normDet) && normDet <= -1e-5f)
                    return new Vector3(-sx, -sy, -sz);
            }
            return new Vector3(sx, sy, sz);
        }
        /// <summary>The time a frame's character placement and posing takes, in milliseconds (a running average).</summary>
        public double PoseMs { get; private set; }
        public Transform? ActorRoot(ushort slot) => _actors.TryGetValue(slot, out var n) ? n.Root.transform : null;

        // ---- lane R5 (ragdolls): a body posed by someone other than the game ----

        /// <summary>
        /// A character's body in someone else's hands (lane R5's ragdolls). The game's pose is still decoded every
        /// update; what is drawn is the owner's pose, blended with the game's by <see cref="Weight"/>. A character
        /// without one costs a null check a frame.
        /// </summary>
        internal sealed class BodyOverride
        {
            /// <summary>The owner sets the bones' transforms itself (after the characters are posed): the game's pose is not written.</summary>
            public bool Direct;
            /// <summary>
            /// Without <see cref="Direct"/>: each bone is the game's pose blended towards <see cref="Position"/>,
            /// <see cref="Rotation"/> and <see cref="Scale"/> (its parent's space, one entry per driven bone) by this
            /// much. 0: the game's pose; 1: the owner's.
            /// </summary>
            public float Weight;
            /// <summary>The body is placed at <see cref="RootPosition"/> and <see cref="RootRotation"/>, not at the game's place.</summary>
            public bool OwnsRoot;
            /// <summary>The body stays drawn while the game hides the character.</summary>
            public bool KeepShown;
            /// <summary>
            /// Lane B519: the body is drawn opaque whatever the game's alpha for the character (the game's own dissolve and
            /// a fallback death fade still apply): set by its owner while the body is an object on the field.
            /// </summary>
            public bool HoldOpaque;
            public Vector3 RootPosition;
            public Quaternion RootRotation = Quaternion.identity;
            /// <summary>Where what is drawn on the character goes (a target marker, a damage number): the body's place on the ground.</summary>
            public Vector3 Anchor;
            public Vector3[] Position = Array.Empty<Vector3>(), Scale = Array.Empty<Vector3>();
            public Quaternion[] Rotation = Array.Empty<Quaternion>();
        }

        /// <summary>Called each frame a world is drawn, before and after the characters are placed and posed (lane R5).</summary>
        internal static Action<StateView3D, GameStateView>? BeforeActors, AfterActors;

        /// <summary>The body override of the character in <paramref name="slot"/> (null: the game poses it).</summary>
        internal BodyOverride? OverrideOf(ushort slot) => _actors.TryGetValue(slot, out var n) ? n.Override : null;

        /// <summary>
        /// Hands the character in <paramref name="slot"/> to <paramref name="over"/>, or back to the game (null: the
        /// bones the game does not pose go back to rest). False when no model is attached there. Called from
        /// <see cref="BeforeActors"/>, the change shows in the same frame.
        /// </summary>
        internal bool SetOverride(ushort slot, BodyOverride? over)
        {
            if (!_actors.TryGetValue(slot, out var n) || n.Instance == null || n.Bones == null) return false;
            bool wasOwning = n.Override is { OwnsRoot: true };
            if (over == null && n.Override != null) n.Bones.Rest();
            n.Override = over;
            if (wasOwning != (over is { OwnsRoot: true })) _actorClothRevision++;
            return true;
        }

        /// <summary>
        /// The driven bones of the character in <paramref name="slot"/>, in the order a <see cref="BodyOverride"/>'s
        /// arrays take: each bone, its parent's index (-1 none; a parent comes before its children) and its element
        /// in the snapshot (-1 none), and its rest matrix in its parent's space. False when no model is attached there.
        /// </summary>
        internal bool Skeleton(ushort slot, List<Transform> bones, List<int> parents, List<int> elements, List<Matrix4x4> rests)
        {
            bones.Clear(); parents.Clear(); elements.Clear(); rests.Clear();
            if (!_actors.TryGetValue(slot, out var n) || n.Instance == null || n.Bones == null) return false;
            n.Bones.List(bones, parents, elements, rests);
            return true;
        }

        /// <summary>
        /// The game's pose of the character in <paramref name="slot"/> at the newest update, bone by bone in its
        /// parent's space, in <see cref="Skeleton"/>'s order. False when no model is attached there.
        /// </summary>
        internal bool GamePose(ushort slot, Vector3[] position, Quaternion[] rotation, Vector3[] scale)
        {
            if (!_actors.TryGetValue(slot, out var n) || n.Instance == null || n.Bones == null) return false;
            n.Bones.Present(position, rotation, scale);
            return true;
        }

        /// <summary>Where the game has the character: its root's place, rotation and size, as a model is placed without an override.</summary>
        internal static Matrix4x4 GameRoot(Actor a)
        {
            var root = GameStateView.FieldTransform(a.World);
            return Matrix4x4.TRS(root.Origin, root.Rotation, RootScale(a.World));
        }

        /// <summary>Where the game has element <paramref name="element"/> of a character (what a weapon is bound to), in the world.</summary>
        internal static Matrix4x4 GameBone(Actor a, int element) =>
            GameRoot(a) * Matrix4x4.Rotate(Quaternion.Euler(0, 0, 180)) * RowMajor(a.Bones[element].Matrix);

        /// <summary>
        /// Lane R5: the part of the model in <paramref name="a"/>'s slot nearest its root that the game poses this update
        /// (<see cref="BoneDriver.Tick"/>): with a skeleton, the bone highest in it whose element <paramref name="a"/> has a
        /// solid matrix for; without one, the first rigid part. Null: none.
        /// </summary>
        internal Transform? PosedPart(Actor a)
        {
            if (!_actors.TryGetValue(a.Slot, out var n) || n.Instance == null || n.Bones == null) return null;
            return n.Bones.PosedPart(a, n.Root.transform);
        }

        /// <summary>
        /// Lane R5: where the game has element <paramref name="element"/> of a character in the world, as a place and a
        /// turn taken apart as the drawing takes a bone's matrix apart, between <paramref name="previous"/> (null: none)
        /// and <paramref name="a"/> by <paramref name="alpha"/>, as the characters are drawn. False when the element is
        /// not posed (outside the skeleton, or a matrix without size).
        /// </summary>
        internal static bool GameBonePose(Actor a, Actor? previous, float alpha, int element, out Vector3 position, out Quaternion rotation)
        {
            position = default; rotation = Quaternion.identity;
            if (element < 0 || element >= a.Bones.Count) return false;
            var now = Pose.FromBoneMatrix(GameBone(a, element));
            if (!now.Solid) return false;
            if (previous != null && element < previous.Bones.Count)
            {
                var before = Pose.FromBoneMatrix(GameBone(previous, element));
                if (before.Solid) now = Pose.Interpolate(before, now, alpha);
            }
            position = now.Position; rotation = now.Rotation;
            return true;
        }

        /// <summary>
        /// Lane B166: where a prop bound to element <paramref name="element"/> of the character in <paramref name="slot"/>
        /// hangs this frame. Classic (and any model without a rig map): the game's own element, blended as drawn
        /// (<see cref="GameBonePose"/>). A replacement: the shown model's socket the game map names on that element, else
        /// the nearest named one (gd-ffx's AttachMap rule). False when the slot has no placed character or the element
        /// is not posed.
        /// </summary>
        internal bool SocketFrame(ushort slot, int element, out Vector3 position, out Quaternion rotation)
        {
            position = default; rotation = Quaternion.identity;
            if (!_actors.TryGetValue(slot, out var n) || n.Frame is not { } a) return false;
            if (n.Bones is { RetargetActive: true, Retarget: { Rig: { Identity: false } } st })
            {
                bool blend = st.LastBlend && st.LastAlpha < 1f;
                return st.ElementFrame(element, n.Bones, a, blend ? n.FramePrevious : null, n.Bones.Decoded, st.LastAlpha, out position, out rotation);
            }
            if (n.MappedView is { } mapped && !Looks.LiveLook.Classic)
            {
                if (!mapped.ElementFrame(a, n.FramePrevious, n.FrameAlpha, element, out var frame)) return false;
                position = frame.GetColumn(3);
                rotation = frame.rotation;
                return true;
            }
            return GameBonePose(a, n.FramePrevious, n.FrameAlpha, element, out position, out rotation);
        }

        /// <summary>Lane B166: props placed on a replacement's socket this session, and the farthest from the game's place (units).</summary>
        internal int SocketPlaced { get; private set; }
        internal float SocketFarthest { get; private set; }
        private readonly List<ActorNode> _socketProps = new(8);
        private readonly List<ActorNode> _collapseHolders = new(4);
        private readonly List<ActorNode> _directSocketProps = new(4);

        /// <summary>
        /// Lane B482: a part the game hides by model id (c007's forearm while she holds a claw that replaces it) has no
        /// model id on an outfit swap, so the shown bone the game element poses is collapsed instead, after the poses
        /// (the pose job rewrites every bone's scale each frame, so a holder that stops hiding it gets its arm back).
        /// </summary>
        private static void CollapseHiddenParts(List<ActorNode> holders)
        {
            foreach (var n in holders)
            {
                Transform? bone = null;
                if (n.CollapseElement >= 0 && n.Bones is { Retarget: { } st } bones)
                {
                    int b = st.ShownBoneOf(n.CollapseElement);
                    if (b >= 0 && b < bones.BoneCount) bone = bones.BoneTransform(b);
                }
                if (bone != null) bone.localScale = Vector3.one * BoneDriver.HiddenScale;
                n.Collapsed = bone;
            }
            holders.Clear();
        }
        private readonly HashSet<string> _socketLogged = new(StringComparer.OrdinalIgnoreCase);
        private int _replacementClothCount;
        private double _clothLastGameTime = double.NaN;
        private bool _clothStepClampLogged;

        /// <summary>
        /// Lane B173: ticks cloth/hair chains on active replacement models after PoseBatch and AfterActors (ragdolls).
        /// Never runs on Classic (_replacementClothCount == 0). Uses the game clock so chains pause with the game and
        /// reset cleanly on room cuts.
        /// </summary>
        private void TickReplacementCloth(GameStateView view)
        {
            var cur = view.Current;
            if (cur == null) return;
            // Lane B438: the strictly drawn game clock, as the party hair has it. A frame with no new game time (F12's
            // hold, a held picture, a pause) holds the cloth; it used to step on wall-clock time there, so the cloth kept
            // swinging under F12's "Pause updates" (owner: "toggling F12 seemed to change the physics").
            bool paused = cur.World.Paused || cur.Menus.EscMenu || GameStateView.Frozen;
            double drawnTime = view.Previous is { } prev && !view.Cut
                ? prev.GameTime + (cur.GameTime - prev.GameTime) * Mathf.Clamp01(view.Alpha)
                : cur.GameTime;
            float dt = 0f;
            if (!paused && !view.Cut && !double.IsNaN(_clothLastGameTime))
            {
                double delta = drawnTime - _clothLastGameTime;
                dt = Animation.ClothChainDriver.GameStep(delta);
                if (delta > Animation.ClothChainDriver.MaxStepSeconds && dt > 0f && !_clothStepClampLogged)
                {
                    _clothStepClampLogged = true;
                    Debug.Log($"ffx cloth: a {delta:F3} s game step was clamped to {Animation.ClothChainDriver.MaxStepSeconds:F2} s");
                }
            }
            _clothLastGameTime = drawnTime;
            float alpha = view.Cut ? 1f : view.Alpha;
            var clothView = Effects.EffectsRuntime.Instance?.Cloth;
            // Lane B577: the room's walk mesh as the floor draped cloth rests on, in every room (a rebuilt 2D room's own
            // floor wins while it draws).
            Rooms3D.WalkMeshFloor.Tick(cur.World.Level, cur.World.Map, IsBattleSnapshot(cur));
            // Lane B585: a 3D room's drawn floor beside its walk mesh (the Airship's plating stands above its walk mesh)
            Rooms3D.DrawnFloor.Tick(MapParts, IsBattleSnapshot(cur));
            Animation.ClothChainDriver.TraceUpdate = cur.Update;
            foreach (var kv in _actors)
            {
                var n = kv.Value;
                if (n.RagdollCloth != null && n.Root != null && n.Root.activeInHierarchy
                    && TickRagdollCloth(n, kv.Key, dt, alpha, view.Cut, clothView)) continue;
                if (n.ClothChains == null || n.Root == null || !n.Root.activeInHierarchy) continue;
                // review (B511): a reserve portrait's chains are its figure's, stepped by the pose clock (MenuFigure.AfterPose).
                // The holder has no frame of its own here, and the world only ran while another actor had chains, so the
                // chains stepped twice a frame or once by what else was in the battle. A holder without a figure (the
                // identity rig seam) keeps the world's step, as before the lane.
                if (_reserveHolderNodes.Contains(kv.Key)
                    && _reserveHolderCache.TryGetValue(kv.Key, out var reserve) && reserve.Figure?.Chains != null) continue;
                // Lane B577: a body whose override owns the root is a ragdoll (KO'd, thrown): its cloth hangs along it.
                n.ClothChains.Ragdolled = n.Override is { OwnsRoot: true };
                n.ClothChains.Tick(n.Frame, kv.Key, dt, alpha, view.Cut, clothView, n.Root.transform);
                n.ClothChains.ContinueFromPose = false;
            }
        }

        /// <summary>Lane B589, <c>--no-ragdoll-cloth</c>: no ragdoll cloth driver (cost A/B against the same build).</summary>
        private static readonly bool NoRagdollCloth = GameSettings.Flag("no-ragdoll-cloth");

        /// <summary>
        /// Lane B589: whether a swapped high-detail node's ragdoll cloth steps this frame (its body a ragdoll), making the
        /// driver on the first such frame. Off the ragdoll, a driver that stepped is reset once, so the next fall starts
        /// from the pose the game gives it.
        /// </summary>
        private bool WantsRagdollCloth(ActorNode n)
        {
            bool lying = n.Override is { OwnsRoot: true } && Animation.ClothChainDriver.RagdollAware;
            if (!lying)
            {
                if (n.RagdollClothStepping)
                {
                    n.RagdollCloth?.Reset();
                    n.RagdollClothStepping = false;
                    // the standing driver waited while the body lay: it goes on from the pose the body gets up in
                    if (n.ClothChains != null) { n.ClothChains.Reset(); n.ClothChains.ContinueFromPose = true; }
                }
                return false;
            }
            if (!n.RagdollClothTried)
            {
                n.RagdollClothTried = true;
                if (NoRagdollCloth) return false; // the cost's A/B: lying bodies without B589's cloth
                var rig = n.Bones?.Retarget?.Rig;
                if (rig != null && n.Instance != null)
                {
                    n.RagdollCloth = Animation.ClothChainDriver.CreateForRagdoll(n.Bones!, rig, n.Instance.Parts, n.MappedView,
                        n.RagdollClothMap);
                    Debug.Log($"ffx ragdoll-cloth: {n.GameModel} -> {n.Model} {n.RagdollCloth?.ChainCount ?? 0} chain(s)");
                }
            }
            return n.RagdollCloth != null;
        }

        /// <summary>Lane B589: steps a ragdolled high-detail body's cloth (<see cref="ActorNode.RagdollCloth"/>). True when
        /// it stepped: the node's standing <see cref="ActorNode.ClothChains"/> then waits (it would pull the same bones).</summary>
        private static bool TickRagdollCloth(ActorNode n, ushort slot, float dt, float alpha, bool cut, Effects.ClothView? clothView)
        {
            if (n.Override is not { OwnsRoot: true } || !Animation.ClothChainDriver.RagdollAware) return false;
            n.RagdollCloth!.Ragdolled = true;
            n.RagdollCloth.Tick(n.Frame, slot, dt, alpha, cut, clothView, n.Root!.transform);
            n.RagdollClothStepping = true;
            return true;
        }

        /// <summary>Lane B514 (for self-tests): largest deflection from hanging of a draped cloth chain on the walker.</summary>
        internal float WalkerDrapeAngleDeg() =>
            _walkSlot >= 0 && _actors.TryGetValue((ushort)_walkSlot, out var n) && n.ClothChains != null
                ? n.ClothChains.LastMaxDrapeAngleDeg : -1f;

        /// <summary>Lane B514 (for self-tests): mean deflection from hanging over the walker's draped links, and the links
        /// the walk floor held up, in the last cloth tick.</summary>
        internal float WalkerDrapeMeanDeg(out int floorContacts)
        {
            floorContacts = 0;
            if (_walkSlot < 0 || !_actors.TryGetValue((ushort)_walkSlot, out var n) || n.ClothChains == null) return -1f;
            floorContacts = n.ClothChains.LastFloorContacts;
            return n.ClothChains.LastMeanDrapeAngleDeg;
        }

        /// <summary>Lane B173 (for self-tests): largest cloth/hair chain deflection angle across active replacements.</summary>
        internal float MaxReplacementClothAngleDeg()
        {
            float best = 0f;
            foreach (var n in _actors.Values)
                if (n.ClothChains != null && n.ClothChains.LastMaxAngleDeg > best)
                    best = n.ClothChains.LastMaxAngleDeg;
            return best;
        }

        /// <summary>
        /// Lane B166: a prop's root at <paramref name="rootAt"/>/<paramref name="rootTurn"/>, gripped in the frame of the
        /// game element at <paramref name="handAt"/>/<paramref name="handTurn"/>, carried onto the shown model's frame of
        /// that element (<see cref="Animation.RigMappedView.ElementFrame"/>): the same grip, rotations and world units only.
        /// </summary>
        internal static void CarryGrip(Vector3 handAt, Quaternion handTurn, Matrix4x4 shownElement, Vector3 rootAt,
            Quaternion rootTurn, out Vector3 at, out Quaternion turn) =>
            CarryGrip(handAt, handTurn, shownElement.GetColumn(3), shownElement.rotation, rootAt, rootTurn, out at, out turn);

        /// <summary>Lane B169: matrix-free overload of <see cref="CarryGrip(Vector3,Quaternion,Matrix4x4,Vector3,Quaternion,out Vector3,out Quaternion)"/>.</summary>
        internal static void CarryGrip(Vector3 handAt, Quaternion handTurn, Vector3 sockPos, Quaternion sockRot,
            Vector3 rootAt, Quaternion rootTurn, out Vector3 at, out Quaternion turn)
        {
            var inverse = Quaternion.Inverse(handTurn);
            at = sockPos + sockRot * (inverse * (rootAt - handAt));
            turn = sockRot * (inverse * rootTurn);
        }

        /// <summary>
        /// Lane B166/B169: a held prop on a replacement keeps the game's grip (its root in the frame of the element it is
        /// bound to, from the game's matrices) and hangs from the shown model's socket. Runs after the poses, so the socket
        /// is this frame's. For retargeted holders, reads the shown bone directly from the Burst job output and reuses the
        /// per-update cached attach relation at the retarget's own <c>LastBlend</c>/<c>LastAlpha</c> so props stay locked
        /// across motion cuts too. Classic never gets here: held weapons stay on the game's <c>Actor.World</c>.
        /// </summary>
        private void PlaceOnSockets(List<ActorNode> props, bool deferDirect = false)
        {
            foreach (var prop in props)
            {
                if (prop.Frame is not { } w || !_actors.TryGetValue((ushort)w.Parent, out var holder)
                    || holder.Frame is not { } h || holder.Instance == null
                    || holder.Root == null || !holder.Root.activeInHierarchy) continue;
                // Lane B173: when the holder has a Direct BodyOverride (ragdoll physics), its transforms are written in
                // AfterActors; defer socket placement until right after AfterActors so held props follow on the same frame.
                if (deferDirect && holder.Override is { Direct: true })
                {
                    _directSocketProps.Add(prop);
                    continue;
                }
                // review (B168): a retargeted holder (the stand-in) has no mapped view; its frame comes from the retarget
                var retarget = holder.Bones is { RetargetActive: true, Retarget: { Rig: { Identity: false } } st } ? st : null;
                var mapped = holder.MappedView;
                if (retarget == null && mapped == null) continue;
                var root = prop.Root.transform;
                Vector3 at;
                Quaternion turn;
                // review (B482): the game's weapon frame the grip was carried from, for the off hand's grip
                Vector3 gameAt = root.position;
                Quaternion gameTurn = root.rotation;
                if (retarget != null)
                {
                    bool blendProp = retarget.LastBlend && retarget.LastAlpha < 1f && prop.FramePrevious != null;
                    var prev = blendProp ? holder.FramePrevious : null;
                    float alpha = blendProp ? retarget.LastAlpha : 1f;
                    long decoded = holder.Bones!.Decoded;
                    if (!retarget.ElementFrame(w.ParentBone, holder.Bones!, h, prev, decoded, alpha, out var sockPos, out var sockRot)) continue;
                    if (blendProp)
                    {
                        if (!retarget.GameElementWorldPose(w.ParentBone, holder.Bones!, holder.Root.transform, h, prev, decoded, alpha, out var handAt, out var handTurn)) continue;
                        CarryGrip(handAt, handTurn, sockPos, sockRot, root.position, root.rotation, out at, out turn);
                    }
                    else
                    {
                        // Motion cut or prop warp: measure grip strictly at current update (t=1.0) so a holder's motion
                        // snap and an interpolated prop root never disagree and detach the weapon.
                        if (!GameBonePose(h, null, 1f, w.ParentBone, out var handAt, out var handTurn)) continue;
                        var wCur = GameStateView.FieldTransform(w.World);
                        gameAt = wCur.Origin; gameTurn = wCur.Rotation;
                        CarryGrip(handAt, handTurn, sockPos, sockRot, wCur.Origin, wCur.Rotation, out at, out turn);
                    }
                }
                else
                {
                    if (!GameBonePose(h, holder.FramePrevious, holder.FrameAlpha, w.ParentBone, out var handAt, out var handTurn)) continue;
                    if (!mapped!.ElementFrame(h, holder.FramePrevious, holder.FrameAlpha, w.ParentBone, out var socket)) continue;
                    CarryGrip(handAt, handTurn, socket, root.position, root.rotation, out at, out turn);
                }
                float moved = (at - root.position).magnitude;
                root.SetPositionAndRotation(at, turn);
                if (retarget != null) HoldOnSwap(prop, w, holder, h, retarget, gameAt, gameTurn, at, turn, moved);
                SocketPlaced++;
                Animation.RigReadAudit.NoteSocketPlaced();
                if (moved > SocketFarthest) SocketFarthest = moved;
                if (_socketLogged.Add(prop.Model))
                    Debug.Log(string.Format(System.Globalization.CultureInfo.InvariantCulture,
                        "ffx rig: {0} held by {1} on element {2} placed on socket {3}, {4:F3} units from the game's place",
                        prop.Model, holder.Model, w.ParentBone,
                        (mapped != null ? mapped.Game : retarget!.GameMap) is { } gm && Animation.RigSeam.NameOn(gm, w.ParentBone) is { Length: > 0 } name
                            ? name : "(via nearest)", moved));
            }
            props.Clear();
        }

        private readonly Dictionary<(string Holder, string Prop), (int GearElement, int HolderElement)[]> _followPairs = new();
        private readonly List<(int GearElement, int HolderElement)> _followScratch = new(8);
        private readonly List<(int GearElement, int HolderElement)> _followUse = new(8);
        private readonly Dictionary<(string Holder, string Prop), HoldCensus> _holdCensus = new();
        /// <summary>Lane B482: frames a holder and weapon pair is held before its census line is logged.</summary>
        internal const int HoldCensusFrames = 90;
        private sealed class HoldCensus
        {
            public int Frames, Gripped, Follow, Measured, NoLine, NoArm, Stage;
            public float MaxMoved, MaxGame, MaxBefore, MaxAfter, MinWeight = 1f;
            public float MinRatio = float.MaxValue, MaxRatio;
            public bool Logged;
        }
        /// <summary>Lane B482, for the checks: off-hand grips closed this session, and the last grip's numbers.</summary>
        internal int GripsClosed { get; private set; }
        internal Animation.HeldGear.GripResult LastGrip { get; private set; }

        /// <summary>
        /// Lane B482: after a retargeted holder's weapon is on its socket, the weapon's own joints that the game poses on
        /// the holder's arm (Rikku's claws) bend along the shown arm, and the off hand closes on the weapon where the
        /// game's off hand holds it (both hands on a staff). One census line per holder and weapon.
        /// </summary>
        private void HoldOnSwap(ActorNode prop, Actor w, ActorNode holder, Actor h, Animation.RetargetState st,
            Vector3 gameAt, Quaternion gameTurn, Vector3 weaponAt, Quaternion weaponTurn, float moved)
        {
            var shown = holder.Bones!;
            int follow = 0;
            if (prop.Bones is { BoneCount: > 0 } gear)
            {
                var key = (holder.Model, prop.Model);
                if (!_followPairs.TryGetValue(key, out var pairs))
                {
                    Animation.HeldGear.MatchFollow(h, w, w.ParentBone, gear, _followScratch);
                    pairs = _followScratch.ToArray();
                    _followPairs[key] = pairs;
                }
                if (pairs.Length > 0)
                {
                    _followUse.Clear();
                    for (int i = 0; i < pairs.Length; i++) _followUse.Add(pairs[i]);
                    follow = Animation.HeldGear.PoseFollow(st, shown, h, holder.FramePrevious, holder.FrameAlpha, w, gear, _followUse);
                }
            }
            bool gripped = false, hasLine = false, hasArm = false;
            Animation.HeldGear.GripResult grip = default;
            hasLine = WeaponLine(w.Slot, out var part, out var lg, out var lt, out _) && part != null;
            if (hasLine && Animation.HeldGear.OffArm(st.GameMap, h, w.ParentBone, out var off))
            {
                hasArm = true;
                // review (B482): the game's hand as drawn (blended as the shown arm is), so a grip eases in and out
                // between updates instead of stepping once an update
                var handPrev = st.LastBlend && st.LastAlpha < 1f ? holder.FramePrevious : null;
                gripped = Animation.HeldGear.CloseOffHand(st, shown, h, handPrev, st.LastAlpha, off, gameAt, gameTurn, weaponAt, weaponTurn,
                    part!.TransformPoint(lg), part!.TransformPoint(lt), out grip);
                if (gripped) { GripsClosed++; LastGrip = grip; }
            }
            var censusKey = (holder.Model, prop.Model);
            if (!_holdCensus.TryGetValue(censusKey, out var c)) _holdCensus[censusKey] = c = new HoldCensus();
            if (c.Logged) return;
            c.Frames++;
            c.Follow = Math.Max(c.Follow, follow);
            c.MaxMoved = Mathf.Max(c.MaxMoved, moved);
            if (!hasLine) c.NoLine++;
            else if (!hasArm) c.NoArm++;
            else c.Stage = Math.Max(c.Stage, grip.Stage);
            if (grip.Stage == 3 && grip.Forearm > 1e-4f)
            {
                c.Measured++;
                float ratio = grip.GameDistance / grip.Forearm;
                c.MinRatio = Mathf.Min(c.MinRatio, ratio);
                c.MaxRatio = Mathf.Max(c.MaxRatio, ratio);
            }
            if (gripped)
            {
                c.Gripped++;
                c.MaxGame = Mathf.Max(c.MaxGame, grip.GameDistance);
                c.MaxBefore = Mathf.Max(c.MaxBefore, grip.ShownBefore);
                c.MaxAfter = Mathf.Max(c.MaxAfter, grip.ShownAfter);
                c.MinWeight = Mathf.Min(c.MinWeight, grip.Weight);
            }
            if (c.Frames < HoldCensusFrames) return;
            c.Logged = true;
            Debug.Log(string.Format(System.Globalization.CultureInfo.InvariantCulture,
                "ffx hold: {0} ({1}) holds {2} on element {3} ({4}) over {5} frames: max {6:F3} from the game's place; " +
                "follow joints {7}; off hand gripped {8}/{5}, max game {9:F3} shown {10:F3} -> {11:F3}, min weight {12:F2}; " +
                "measured {13}/{5} (no line {14}, no off arm {15}, stage {16}), game hand to line {17:F2}-{18:F2} forearms",
                holder.Model, holder.GameModel, prop.Model, w.ParentBone,
                st.GameMap is { } gm && Animation.RigSeam.NameOn(gm, w.ParentBone) is { Length: > 0 } nm ? nm : "via nearest",
                c.Frames, c.MaxMoved, c.Follow, c.Gripped, c.MaxGame, c.MaxBefore, c.MaxAfter,
                c.Gripped > 0 ? c.MinWeight : 0f, c.Measured, c.NoLine, c.NoArm, c.Stage,
                c.Measured > 0 ? c.MinRatio : -1f, c.Measured > 0 ? c.MaxRatio : -1f));
        }

        private readonly List<ushort> _groupSlots = new(8);
        private readonly HashSet<ushort> _portraitSlots = new();

        /// <summary>
        /// Lane B108: registers the actor slots (battlers and their held weapons) whose CTB avatars are currently in
        /// use, so actors culled only by the game's camera keep posing on <see cref="HiddenLayer"/> for their avatars.
        /// </summary>
        internal void SetPortraitSlots(IReadOnlyList<ushort> slots)
        {
            _portraitSlots.Clear();
            for (int i = 0; i < slots.Count; i++) _portraitSlots.Add(slots[i]);
        }

        internal void ClearPortraitSlots()
        {
            if (_portraitSlots.Count > 0) _portraitSlots.Clear();
        }

        /// <summary>
        /// Lane B108: whether a non-drawn actor should stay posed on <see cref="HiddenLayer"/> for CTB avatars this
        /// frame. For held weapons/props, evaluates the holder's current-frame drawn state directly so a camera cut away
        /// from (or back to) a holder never blinks the weapon for 1 frame even when <see cref="StateView3D"/> runs before
        /// <see cref="UI.BattleHudView"/>, while keeping hidden weapons on drawn holders (e.g. Wakka's thrown Blitzball)
        /// deactivated immediately.
        /// </summary>
        internal static bool IsPortraitSlot(
            ushort slot,
            short parent,
            IReadOnlyList<Actor>? snapActors,
            HashSet<ushort> portraitSlots,
            UI.Battle.BattleView? battle)
        {
            if (portraitSlots.Count == 0) return false;
            if (!ActorGroup.Disabled && parent >= 0 && snapActors != null)
            {
                int holderSlot = ActorGroup.HolderOf(snapActors, slot, battle);
                if (holderSlot >= 0 && holderSlot != slot)
                {
                    if (!portraitSlots.Contains((ushort)holderSlot)) return false;
                    for (int i = 0; i < snapActors.Count; i++)
                        if (snapActors[i].Slot == holderSlot)
                            return !GameStateView.Drawn(snapActors[i]);
                    return false;
                }
            }
            return portraitSlots.Contains(slot);
        }

        /// <summary>Lane B419: the model, whether it is drawn, and its layer, for a slot's <c>graphicAddMeshMatrix</c> pieces.</summary>
        private (ClassicLibrary.Instance? Instance, bool Active, int Layer) LookupActorForMeshMatrix(ushort slot)
        {
            if (!_actors.TryGetValue(slot, out var n) || n.Instance == null || n.Root == null || !n.Root.activeSelf)
                return (null, false, 0);
            return (n.Instance, true, n.Root.layer);
        }

        /// <summary>
        /// Review (B419): the <c>graphicAddMeshMatrix</c> pieces drawn for <paramref name="slot"/> while its base parts are
        /// hidden because the game keeps them off-world (Omega Ruins Mimics), each with its mesh; false for any other slot.
        /// The CTB portrait (<c>BattlePortraits</c>) draws these instead of the hidden base parts.
        /// </summary>
        internal bool OffWorldMeshMatrixDraws(ushort slot, List<(Renderer Renderer, Mesh Mesh)> into)
        {
            if (DisableMeshMatrices || !_actors.TryGetValue(slot, out var n) || !n.OffWorldHidden || n.Instance == null
                || n.Root == null || !n.Root.activeInHierarchy) return false;
            return _meshMatrices.AppendRendererMeshes(slot, into);
        }

        /// <summary>
        /// Lane B28: the renderers drawing the model in <paramref name="slot"/>'s actor (enabled and shown ones), added
        /// to <paramref name="into"/>. False when no model is attached there or it is posed on <see cref="HiddenLayer"/>
        /// for CTB avatars only.
        /// </summary>
        internal bool Renderers(ushort slot, List<Renderer> into)
        {
            if (!_actors.TryGetValue(slot, out var n) || n.Instance == null || n.Root == null
                || !n.Root.activeInHierarchy || n.Root.layer == HiddenLayer) return false;
            int before = into.Count;
            foreach (var p in n.Instance.Parts)
                if (p.Renderer != null && p.Renderer.enabled && p.Renderer.gameObject.activeInHierarchy) into.Add(p.Renderer);
            if (!DisableMeshMatrices) _meshMatrices.AppendRenderers(slot, into);
            return into.Count > before;
        }

        private readonly Dictionary<string, float> _weaponElongation = new(16, StringComparer.Ordinal);

        /// <summary>
        /// Lane B178 (review): fast per-frame visibility check for a held weapon actor (no bounds or mesh scan).
        /// </summary>
        internal bool IsWeaponShown(ushort slot)
        {
            if (!_actors.TryGetValue(slot, out var n) || n.Instance == null || n.Root == null
                || !n.Root.activeInHierarchy || n.Root.layer == HiddenLayer) return false;
            var parts = n.Instance.Parts;
            for (int i = 0; i < parts.Count; i++)
            {
                var r = parts[i].Renderer;
                if (r != null && r.enabled && r.gameObject.activeInHierarchy) return true;
            }
            return false;
        }

        /// <summary>
        /// Lane B178: whether actor <paramref name="slot"/> (a held weapon) is drawn in the world this frame: placed,
        /// active, not on <see cref="HiddenLayer"/> (posed only for its CTB portrait) and with a shown part. Gives its
        /// shown parts' world bounds and how elongated its largest mesh is (longest local extent over the middle one,
        /// cached per model).
        /// </summary>
        internal bool WeaponShown(ushort slot, out Bounds worldBounds, out float elongation)
        {
            worldBounds = default;
            elongation = 1f;
            if (!_actors.TryGetValue(slot, out var n) || n.Instance == null || n.Root == null
                || !n.Root.activeInHierarchy || n.Root.layer == HiddenLayer) return false;
            var parts = n.Instance.Parts;
            bool any = false;
            bool cached = !string.IsNullOrEmpty(n.PoolKey) && _weaponElongation.TryGetValue(n.PoolKey, out elongation);
            float biggest = -1f;
            for (int i = 0; i < parts.Count; i++)
            {
                var p = parts[i];
                var r = p.Renderer;
                if (r == null || !r.enabled || !r.gameObject.activeInHierarchy) continue;
                if (!any) { worldBounds = r.bounds; any = true; } else worldBounds.Encapsulate(r.bounds);
                if (cached) continue;
                var mesh = p.Mesh != null ? p.Mesh
                    : r is SkinnedMeshRenderer skin ? skin.sharedMesh
                    : r.TryGetComponent<MeshFilter>(out var mf) ? mf.sharedMesh : null;
                if (mesh == null) continue;
                Vector3 e = mesh.bounds.size;
                float vol = e.x * e.y * e.z + e.sqrMagnitude;
                if (vol <= biggest) continue;
                biggest = vol;
                elongation = Elongation(e);
            }
            if (!any) return false;
            if (!cached && biggest >= 0f && !string.IsNullOrEmpty(n.PoolKey))
                _weaponElongation[n.PoolKey] = elongation;
            return true;
        }

        private readonly Dictionary<string, int> _weaponLinePart = new(16, StringComparer.Ordinal);

        /// <summary>
        /// Lane B276: a held weapon's own line as drawn this frame. <paramref name="part"/> is the transform of its largest
        /// shown mesh (the blade of a sword, the shaft of a spear, the body of a doll), posed and interpolated like
        /// the rest of the model; <paramref name="localGrip"/> and <paramref name="localTip"/> are the two ends of that
        /// mesh's longest local extent (the grip the end nearer the weapon's root, the hand) and
        /// <paramref name="localCentre"/> its bounds' centre, all in <paramref name="part"/>'s space. A flame placed
        /// through <paramref name="part"/> each frame sits on the mesh exactly as it is drawn. False when the weapon is
        /// not shown (see <see cref="WeaponShown"/>) or has no readable mesh.
        /// </summary>
        internal bool WeaponLine(ushort slot, out Transform? part, out Vector3 localGrip, out Vector3 localTip, out Vector3 localCentre)
        {
            part = null; localGrip = localTip = localCentre = Vector3.zero;
            if (!_actors.TryGetValue(slot, out var n) || n.Instance == null || n.Root == null
                || !n.Root.activeInHierarchy || n.Root.layer == HiddenLayer) return false;
            var parts = n.Instance.Parts;
            int best = -1;
            if (!string.IsNullOrEmpty(n.PoolKey) && _weaponLinePart.TryGetValue(n.PoolKey, out int cachedPart)
                && cachedPart < parts.Count && MeshOf(parts[cachedPart]) != null)
                best = cachedPart;
            else
            {
                float biggest = -1f;
                for (int i = 0; i < parts.Count; i++)
                {
                    var mesh = MeshOf(parts[i]);
                    if (mesh == null) continue;
                    Vector3 e = mesh.bounds.size;
                    float vol = e.x * e.y * e.z + e.sqrMagnitude;
                    if (vol > biggest) { biggest = vol; best = i; }
                }
                if (best >= 0 && !string.IsNullOrEmpty(n.PoolKey)) _weaponLinePart[n.PoolKey] = best;
            }
            if (best < 0) return false;
            var r = parts[best].Renderer;
            if (r == null || !r.enabled || !r.gameObject.activeInHierarchy) return false;
            // a skinned part's bounds are in its root bone's space (weapons are rigid; a replacement may be skinned)
            Bounds b;
            if (r is SkinnedMeshRenderer sk) { b = sk.localBounds; part = sk.rootBone != null ? sk.rootBone : r.transform; }
            else { b = MeshOf(parts[best])!.bounds; part = r.transform; }
            Vector3 ext = b.extents;
            Vector3 axis = ext.x >= ext.y && ext.x >= ext.z ? new Vector3(ext.x, 0f, 0f)
                : ext.y >= ext.z ? new Vector3(0f, ext.y, 0f) : new Vector3(0f, 0f, ext.z);
            localCentre = b.center;
            Vector3 a0 = b.center - axis, a1 = b.center + axis;
            // the grip is the end nearer the hand (the weapon's root sits at the holder's bone)
            Vector3 hand = part.InverseTransformPoint(n.Root.transform.position);
            bool flip = (a1 - hand).sqrMagnitude < (a0 - hand).sqrMagnitude;
            localGrip = flip ? a1 : a0;
            localTip = flip ? a0 : a1;
            return true;
        }

        private static Mesh? MeshOf(in ClassicLibrary.Part p)
        {
            var r = p.Renderer;
            if (r == null) return null;
            return p.Mesh != null ? p.Mesh
                : r is SkinnedMeshRenderer skin ? skin.sharedMesh
                : r.TryGetComponent<MeshFilter>(out var mf) ? mf.sharedMesh : null;
        }

        /// <summary>Lane B178: a box's longest side over its middle one (1 for a cube; a sword is 5-15).</summary>
        internal static float Elongation(Vector3 size)
        {
            float a = Mathf.Abs(size.x), b = Mathf.Abs(size.y), c = Mathf.Abs(size.z);
            float max = Mathf.Max(a, Mathf.Max(b, c));
            float min = Mathf.Min(a, Mathf.Min(b, c));
            float mid = a + b + c - max - min;
            return max / Mathf.Max(mid, 1e-3f);
        }

        /// <summary>
        /// Lane B108: the enabled, shown renderers of <paramref name="slot"/> plus every actor bound to it in
        /// <paramref name="actors"/> (weapons and other held props, following <see cref="Actor.Parent"/> chains via
        /// <see cref="ActorGroup"/>), added to <paramref name="into"/>. Hidden or disabled actors and parts are skipped.
        /// Allocation-free per frame when callers reuse <paramref name="into"/>.
        /// </summary>
        internal bool GroupRenderers(ushort slot, IReadOnlyList<Actor>? actors, List<Renderer> into)
        {
            int before = into.Count;
            Renderers(slot, into);
            if (!ActorGroup.Disabled && actors != null)
            {
                _groupSlots.Clear();
                ActorGroup.CollectHeldSlots(actors, slot, _groupSlots, UI.Battle.BattleData.Shared.View);
                for (int i = 0; i < _groupSlots.Count; i++)
                    Renderers(_groupSlots[i], into);
            }
            return into.Count > before;
        }

        /// <summary>
        /// Where a character is drawn: its body's place while someone else poses it, else the game's position blended
        /// between the last two updates as its model is (lane B146; it was the newest update's alone, so whatever was
        /// put over the body stepped at the game's rate while the body moved smoothly). <paramref name="a"/> is one of
        /// the drawn snapshot's characters.
        /// </summary>
        internal static Vector3 BodyPoint(Actor a) =>
            Instance is { } world && world._actors.TryGetValue(a.Slot, out var n) && n.Override is { OwnsRoot: true } over
                ? over.Anchor
                : GameStateView.FieldPoint(GameHost.Instance?.View is { } view ? view.DrawnPosition(a) : a.Position);

        /// <summary>
        /// Lane B146: where element <paramref name="element"/> of the model in <paramref name="slot"/> is drawn this
        /// frame (its skeleton node's world place, as posed in this frame's LateUpdate: blended at the models' alpha,
        /// or a ragdoll's own). False when no shown model is there, it has no such node, or it was not posed this frame.
        /// </summary>
        internal static bool DrawnBone(ushort slot, int element, out Vector3 at)
        {
            at = default;
            if (element < 0 || Instance is not { } world || world._posedFrame != Time.frameCount
                || !world._actors.TryGetValue(slot, out var n) || n.Instance == null || n.Bones == null
                || n.Root == null || !n.Root.activeInHierarchy || n.Root.layer == HiddenLayer) return false;
            var t = n.Bones.ElementTransform(element);
            if (t == null) return false;
            at = t.position;
            return true;
        }

        /// <summary>Lane B146: the frame whose characters this view last posed (<see cref="DrawnBone"/> reads only those).</summary>
        private int _posedFrame = -1;
        /// <summary>
        /// For the checks (<c>--selftest-pose</c>): how the model of the character in <paramref name="a"/>'s slot
        /// takes its bones from the snapshot. False when no model is attached.
        /// </summary>
        internal bool DescribePose(Actor a, System.Text.StringBuilder into)
        {
            if (!_actors.TryGetValue(a.Slot, out var n) || n.Instance == null || n.Bones == null)
            {
                string checkModel = n != null && n.Model.Length > 0 ? n.Model : a.Model;
                into.Append(checkModel.Length == 0 ? "no model name" : _library != null && _library.Failed("chr", checkModel) ? "model failed to load"
                    : n == null ? "no node" : n.Loading != null ? "model instantiating" : "model loading");
                return false;
            }
            var t = n.Root.transform;
            into.Append($"root {(n.Root.activeSelf ? "on" : "off")} at {t.position:F1} scale {t.lossyScale.x:F3}, ");
            n.Bones.Describe(a, into);
            // lane B22: the parts the game hides, the size drawn against the game's, and what each part draws
            into.Append($"; hidden models {HiddenParts.Describe(_hidden.Mask(a.Slot))} (applied {HiddenParts.Describe(n.HiddenApplied)})");
            if (MeasureSize(a) is { } size) into.Append($"; size game {size.Game:F2} drawn {size.Drawn:F2} ratio {size.Ratio:F2} over {size.Bones} bone(s)");
            into.Append("; parts");
            foreach (var part in n.Instance.Parts)
            {
                var r = part.Renderer;
                if (r == null) continue;
                into.Append($" [{part.Meta.ModelId?.ToString() ?? "-"} {(r.enabled && r.gameObject.activeInHierarchy ? "on" : "off")} {r.bounds.size.magnitude:F1}]");
            }
            return true;
        }

        /// <summary>
        /// For the checks (lane B22): how large the character in <paramref name="a"/>'s slot is drawn against the size
        /// the game poses it at: the mean distance of its driven bones from their centre, from the game's matrices
        /// (<see cref="GameStateView.BonePoint"/>) and from the bones' transforms as drawn. Null without a model or with
        /// fewer than four driven bones (a rigid model, a weapon).
        /// </summary>
        internal Size? MeasureSize(Actor a)
        {
            if (!_actors.TryGetValue(a.Slot, out var n) || n.Instance == null || n.Bones == null) return null;
            // the drawn bones are the blend of the last two updates (BoneDriver.Tick): the game's points blended alike
            Actor? prev = null;
            float alpha = 1;
            if (GameHost.Instance?.View is { } view && !view.Cut && view.Previous is { } p)
            {
                // only where Tick blends: the same actor, not warped (GameStateView.Interpolates)
                foreach (var b in p.Actors) if (b.Slot == a.Slot && view.Interpolates(b, a)) { prev = b; break; }
                alpha = view.Alpha;
            }
            return n.Bones.MeasureSize(a, prev, alpha);
        }
        private void Pool(ActorNode n)
        {
            n.MirrorCull.Dispose();
            n.Fader?.Dispose();
            n.Fader = null;
            if (n.Instance == null) { Destroy(n.Root); return; }
            if (n.OffWorldHidden)
            {
                n.OffWorldHidden = false;
                var baseParts = n.Instance.Parts;
                for (int pi = 0; pi < baseParts.Count; pi++)
                    if (baseParts[pi].Renderer != null) baseParts[pi].Renderer.enabled = true;
            }
            Effects.ClothView.ResetBindings(n.Instance);
            if (!ActorStoneLook.IsDefault(n.HsvApplied, n.StoneApplied, n.TintApplied))
            {
                ActorStoneLook.ResetModel(n.Instance);
                n.HsvApplied = ActorStoneLook.DefaultHsv;
                n.StoneApplied = Vector4.zero;
                n.TintApplied = ActorStoneLook.DefaultTint;
            }
            n.StoneMeshSwaps = -1;
            if (n.CharTexAnimApplied != 0)
                _charTexAnim.ClearInstance(n.Instance, ref n.CharTexAnimApplied);
            if (n.Override != null) { n.Override = null; n.Bones!.Rest(); }
            n.Root.SetActive(false); n.Bones!.Invalidate();
            n.ClothChains?.Reset();
            n.RagdollCloth?.Reset(); n.RagdollClothStepping = false;
            n.Frame = null; n.FramePrevious = null; // lane B166: a pooled node answers no socket from its last room
            _actorPool.Add((n.PoolKey, n));
            // trimmed after this frame's rents: dropping the oldest here can destroy the model the new room is about to claim
        }
        /// <summary>
        /// Review B382: shared take rule for <see cref="TakeStaged"/>. Before reveal, hidden actors take nothing (so
        /// they never steal spares counted for shown actors). After reveal, hidden/reserve actors may reuse an
        /// already-pooled instance from <paramref name="pool"/> (never <paramref name="ready"/>), avoiding repeated
        /// re-instantiation and GameObject growth when toggling replacement models live.
        /// </summary>
        internal static T? TakeFromLists<T>(List<(string Name, T Node)> ready, List<(string Name, T Node)> pool,
            string key, bool shown, bool revealed) where T : class
        {
            if (shown)
            {
                for (int i = ready.Count - 1; i >= 0; i--)
                    if (ready[i].Name == key)
                    {
                        var n = ready[i].Node; ready.RemoveAt(i);
                        return n;
                    }
            }
            if (shown || revealed)
            {
                for (int i = pool.Count - 1; i >= 0; i--)
                    if (pool[i].Name == key)
                    {
                        var n = pool[i].Node; pool.RemoveAt(i);
                        return n;
                    }
            }
            return null;
        }

        /// <summary>A staged or pooled instance of <paramref name="key"/>, or null when the room still has to load one.</summary>
        private ActorNode? TakeStaged(string key, ushort id, bool shown = true, bool revealed = true)
        {
            var n = TakeFromLists(_ready, _actorPool, key, shown, revealed);
            if (n == null) return null;
            n.Id = id;
            SyncAttachedDetailMesh(n);
            RegisterActorBounds(n);
            return n;
        }

        /// <summary>A load that lost its slot to a spare instance, parked once it finishes so the mesh is not leaked.</summary>
        private void DrainSpareLoads()
        {
            for (int i = _spareLoads.Count - 1; i >= 0; i--)
            {
                var n = _spareLoads[i];
                if (n.Loading == null || !n.Loading.IsCompleted) continue;
                _spareLoads.RemoveAt(i);
                n.Instance = Result(n.Loading);
                n.Loading = null;
                if (n.Instance != null)
                {
                    n.Instance.Root.transform.localRotation = Quaternion.Euler(0, 0, 180);
                    Attach(n, n.PoolKey.GetHashCode());
                    SyncAttachedDetailMesh(n);
                    Pool(n);
                }
                else Destroy(n.Root);
            }
        }

        private ActorNode Rent(string gameModel, string visualModel, string key, ushort id, bool shown)
        {
            // A hidden actor must not take the spare the reveal counted for a shown one,
            // but once the room has revealed it may reuse an already-pooled instance from _actorPool.
            if (TakeStaged(key, id, shown, _revealLevel == MapLevel) is { } staged) return staged;
            var root = new GameObject("Actor " + visualModel);
            root.transform.SetParent(transform, false);
            return new ActorNode(root, id, gameModel, visualModel, key);
        }
        internal sealed class BoneDriver
        {
            /// <summary>Lane B159 diagnostic A/B: <c>--missing-geo-legacy</c> restores skipping rigid parts on mixed skinned+rigid models.</summary>
            internal static bool LegacySkipMixedRigid = GameSettings.Flag("missing-geo-legacy");
            private readonly (Transform Target, int Parent, int Element, Matrix4x4 RestMatrix)[] _bones;
            private readonly int[] _rawElements;
            private readonly Dictionary<Transform, int> _boneElements = new();
            private readonly Dictionary<int, Transform> _elementTransforms = new();
            private readonly (Transform Target, int Model, Matrix4x4 ParentInv)[] _rigid;
            private readonly Matrix4x4[] _globals;
            private readonly Pose[] _rest;
            // swapped, not copied, when a new update's past is the update posed before (lane B71)
            private Pose[] _present, _past;
            private long _decoded = -1;
            // the character _present was worked out from (lane B71): the next update's past when it is the same one
            private Actor? _presentOf;
            // lane B77: batch-facing descriptors and saved poses (no unmanaged resources live on BoneDriver)
            private readonly NativeBoneDesc[] _descs;
            private readonly NativePose[] _savedPresent, _savedPast;
            internal readonly Transform InstanceRoot;
            private PoseBatch? _batch;
            internal int BoneCount => _bones.Length;
            internal int RigidCount => _rigid.Length;
            internal bool IsAlive => _bones.Length > 0 && _bones[0].Target != null;
            internal bool AllBonesAlive()
            {
                if (_bones.Length == 0) return false;
                for (int i = 0; i < _bones.Length; i++)
                    if (_bones[i].Target == null) return false;
                return true;
            }
            internal Transform BoneTransform(int i) => _bones[i].Target;
            /// <summary>Lane B146: the node posed from game element <paramref name="element"/> (null: none; prefers primary <c>SkeletonNode_N</c> over numbered copies; O(1), zero GC).</summary>
            internal Transform? ElementTransform(int element) =>
                _elementTransforms.TryGetValue(element, out var t) && t != null ? t : null;
            internal NativeBoneDesc[] Descs => _descs;
            internal int[] RawElements => _rawElements;
            internal NativePose[] SavedPresent => _savedPresent;
            internal NativePose[] SavedPast => _savedPast;
            internal bool PresentInBuf1;
            internal bool HasBatchPose;
            internal int PresentSolidCount, PastSolidCount;
            internal bool HasRestMirroredBone { get; }
            internal bool PresentHasMirroredBone, PastHasMirroredBone, OverrideHasMirroredBone;
            /// <summary>Lane B339: true iff any rest, decoded, or override bone carries a negative determinant.</summary>
            internal bool HasMirroredBone => HasRestMirroredBone || PresentHasMirroredBone || PastHasMirroredBone || OverrideHasMirroredBone || DirectOverride;
            internal long Decoded { get => _decoded; set => _decoded = value; }
            internal Actor? PresentOf { get => _presentOf; set => _presentOf = value; }
            internal int BatchOffset { get; private set; }
            internal void AttachBatch(PoseBatch batch, int offset) { _batch = batch; BatchOffset = offset; HasBatchPose = true; }
            internal void DetachBatch() { _batch = null; BatchOffset = 0; }
            /// <summary>Lane B173: true while a Direct BodyOverride owns this driver's bone Transforms (so job globals are stale).</summary>
            internal bool DirectOverride;
            /// <summary>Lane B169/B173: reads the Burst retarget job's shown bone global pose (instance-root space) without touching Transforms. Returns false while a Direct override owns the Transforms.</summary>
            internal bool TryReadRetargetGlobal(int bone, out Vector3 skelPosition, out Quaternion skelRotation)
            {
                if (_batch != null && RetargetActive && !DirectOverride && bone >= 0 && bone < _bones.Length
                    && _batch.TryReadRetargetGlobal(BatchOffset + bone, out var p, out var r))
                {
                    skelPosition = p;
                    skelRotation = r;
                    return true;
                }
                skelPosition = default;
                skelRotation = Quaternion.identity;
                return false;
            }
            /// <summary>
            /// Lane B173: composes the pure (pre-override) retargeted global pose of <paramref name="bone"/> in
            /// instance-root space by walking its parent chain in the batch's present buffer (at most a handful of hops;
            /// used only during a ragdoll return's weapon target calculation).
            /// </summary>
            internal bool TryReadPreOverrideGlobal(int bone, out Vector3 skelPosition, out Quaternion skelRotation)
            {
                skelPosition = default;
                skelRotation = Quaternion.identity;
                if (bone < 0 || bone >= _bones.Length || _decoded < 0) return false;
                Span<int> chain = stackalloc int[64];
                int len = 0;
                for (int cur = bone; cur >= 0 && len < chain.Length; cur = _bones[cur].Parent)
                    chain[len++] = cur;
                Vector3 gp = Vector3.zero;
                Quaternion gr = Quaternion.identity;
                Vector3 gs = Vector3.one;
                for (int k = len - 1; k >= 0; k--)
                {
                    int idx = chain[k];
                    var p = CurrentPose(idx);
                    if (!p.Solid) p = _rest[idx];
                    gp += gr * Vector3.Scale(p.Position, gs);
                    gr = gr * p.Rotation;
                    gs = Vector3.Scale(gs, p.Scale);
                }
                skelPosition = gp;
                skelRotation = gr;
                return true;
            }
            /// <summary>Lane B169: reads a mapped element's already-decoded present and past poses from the batch buffers.</summary>
            internal bool TryReadRetargetElement(int slot, out Animation.RetargetElement present, out Animation.RetargetElement past)
            {
                if (_batch != null && RetargetActive && Retarget is { } st
                    && slot >= 0 && slot < st.Rig.Elements.Length
                    && _batch.TryReadRetargetElement(st.BatchElementOffset + slot, st.PresentInBuf1, out present, out past))
                    return true;
                present = default;
                past = default;
                return false;
            }
            /// <summary>Lane B168: the retarget that poses this driver's bones for a replacement (null: classic, always in
            /// the Classic look unless <see cref="RetargetAlways"/>). Built only for a replacement or the identity check.</summary>
            internal Animation.RetargetState? Retarget;
            /// <summary>Lane B168: retargeted in either look (the stand-in); else only while the look is Remastered.</summary>
            internal bool RetargetAlways;
            /// <summary>Lane B168: whether the batch posed this driver by its retarget last frame.</summary>
            internal bool RetargetActive;
            /// <summary>For the tests: whether the last decode swapped <c>_present</c> into <c>_past</c> instead of recomputing.</summary>
            internal bool LastReusedPast { get; set; }
            internal Looks.ModelDetail.SkeletonRetargetMap? RetargetMap { get; }
            /// <summary>
            /// Lane B325: parses a character skeleton node name (<c>SkeletonNode_N</c> or a numbered copy such as
            /// <c>SkeletonNode2_N</c> on Yunalesca's <c>m130</c> eye/tongue mesh) into its non-negative game bone
            /// element id. Mirrors <c>ChrMeshInstances_buildSuffixes_006a2390</c>, which reads the number past the
            /// prefix's <c>_</c> rather than hardcoding <c>"SkeletonNode_"</c>.
            /// </summary>
            internal static bool TryParseSkeletonElement(string? name, out int element) =>
                TryParseSkeletonElement(name, out element, out _);

            /// <summary>
            /// Parses a skeleton node name and reports whether it belongs to the primary skeleton
            /// (<c>SkeletonNode_N</c>, <paramref name="isPrimary"/> = true) or a numbered copy
            /// (<c>SkeletonNode2_N</c>, <paramref name="isPrimary"/> = false). Zero-alloc; leaves
            /// <paramref name="element"/> = -1 on any failure including integer overflow.
            /// </summary>
            internal static bool TryParseSkeletonElement(string? name, out int element, out bool isPrimary)
            {
                element = -1;
                isPrimary = false;
                const string stem = "SkeletonNode";
                if (string.IsNullOrEmpty(name) || !name.StartsWith(stem, StringComparison.Ordinal))
                    return false;
                int i = stem.Length;
                while (i < name.Length && name[i] >= '0' && name[i] <= '9') i++;
                if (i >= name.Length - 1 || name[i] != '_')
                    return false;
                bool primary = i == stem.Length;
                int val = 0;
                for (int j = i + 1; j < name.Length; j++)
                {
                    int d = name[j] - '0';
                    if ((uint)d > 9u) return false;
                    if (val > (int.MaxValue - d) / 10) return false;
                    val = val * 10 + d;
                }
                element = val;
                isPrimary = primary;
                return true;
            }
            public BoneDriver(ClassicLibrary.Instance instance, Looks.ModelDetail.SkeletonRetargetMap? retarget = null)
            {
                RetargetMap = retarget;
                var root = instance.Root.transform;
                InstanceRoot = root;
                var bones = new List<(Transform, int, int, Matrix4x4)>();
                var rawElements = new List<int>();
                var map = new Dictionary<Transform, int>();
                var elementPrimary = new HashSet<int>();
                int Add(Transform t)
                {
                    if (t == root || t == null) return -1;
                    if (map.TryGetValue(t, out int i)) return i;
                    int parent = Add(t.parent);
                    bool parsed = TryParseSkeletonElement(t.name, out var e, out bool isPrimary);
                    int rawElement = parsed ? e : -1;
                    int element = rawElement;
                    Quaternion restRot = t.localRotation;
                    if (retarget != null && rawElement >= 0)
                    {
                        if (!retarget.HighToLowElement.TryGetValue(rawElement, out element))
                            element = -1;
                        if (element < 0 && retarget.RestRotationOverrides.TryGetValue(rawElement, out Quaternion fixedRot))
                        {
                            restRot = fixedRot;
                            t.localRotation = fixedRot;
                        }
                    }
                    i = bones.Count; map.Add(t, i);
                    _boneElements[t] = element;
                    if (element >= 0)
                    {
                        if (!_elementTransforms.ContainsKey(element))
                        {
                            _elementTransforms[element] = t;
                            if (isPrimary) elementPrimary.Add(element);
                        }
                        else if (isPrimary && elementPrimary.Add(element))
                        {
                            _elementTransforms[element] = t;
                        }
                    }
                    rawElements.Add(rawElement);
                    bones.Add((t, parent, element, Matrix4x4.TRS(t.localPosition, restRot, t.localScale)));
                    return i;
                }
                foreach (var p in instance.Parts)
                    if (p.Renderer is SkinnedMeshRenderer skin)
                        foreach (var t in skin.bones) Add(t);
                _bones = bones.ToArray();
                _rawElements = rawElements.ToArray();
                _globals = new Matrix4x4[_bones.Length]; _present = new Pose[_bones.Length]; _past = new Pose[_bones.Length];
                _rest = new Pose[_bones.Length];
                _descs = new NativeBoneDesc[_bones.Length];
                _savedPresent = new NativePose[_bones.Length];
                _savedPast = new NativePose[_bones.Length];
                bool restMirrored = false;
                for (int i = 0; i < _bones.Length; i++)
                {
                    var rm = _bones[i].RestMatrix;
                    _rest[i] = new Pose(rm);
                    var rp = NativePose.FromMatrix(rm);
                    if (rp.Scale.x * rp.Scale.y * rp.Scale.z < 0f) restMirrored = true;
                    _descs[i] = new NativeBoneDesc
                    {
                        Parent = _bones[i].Parent,
                        Element = _bones[i].Element,
                        RestMatrix = rm,
                        RestPose = rp,
                    };
                }
                HasRestMirroredBone = restMirrored;
                // Lane B159: mixed skinned+rigid models (32 models including m133 Crane, m110 Oblitzerator, m111, m131,
                // m132, s006/s024/s026..s028) carry both a SkinnedMeshRenderer and rigid MeshRenderers driven by
                // Models[id].Base. Always build rigid entries for non-skinned parts.
                _rigid = (_bones.Length == 0 || !LegacySkipMixedRigid)
                    ? BuildRigid(root, instance.Parts)
                    : Array.Empty<(Transform, int, Matrix4x4)>();
            }
            internal bool TryMappedElement(Transform bone, out int element) => _boneElements.TryGetValue(bone, out element);
            /// <summary>
            /// Lane B46 &amp; B159: the transforms of rigid (unskinned) parts that <see cref="BoneDriver"/> drives directly
            /// (both on skinless models and on mixed skinned+rigid models). Skinned renderers are driven by <see cref="_bones"/>
            /// and skipped here. glTFast puts primitive 0 of a mesh on the glTF node itself and extra primitives
            /// (<c>Number &gt; 0</c>, such as Brotherhood's cloth tassels on <c>w001</c>) as child GameObjects under that node
            /// with an identity local transform. Driving those children too applies the model's bone matrix twice (<c>M * M</c>),
            /// pulling unsimulated (weight-0) cloth anchors and culling bounds away from the weapon. Any extra primitive
            /// parented under a driven primary primitive inherits its transform and is skipped here.
            /// </summary>
            internal static (Transform Target, int Model, Matrix4x4 ParentInv)[] BuildRigid(
                Transform root, IReadOnlyList<ClassicLibrary.Part> parts)
            {
                var driven = new HashSet<Transform>();
                foreach (var p in parts)
                    if (p.Number == 0 && p.Renderer != null && p.Renderer is not SkinnedMeshRenderer) driven.Add(p.Renderer.transform);
                var rigid = new List<(Transform, int, Matrix4x4)>();
                foreach (var p in parts)
                {
                    if (p.Renderer == null || p.Renderer is SkinnedMeshRenderer) continue;
                    var t = p.Renderer.transform;
                    if (p.Number > 0)
                    {
                        bool hasDrivenParent = false;
                        for (var a = t.parent; a != null && a != root; a = a.parent)
                            if (driven.Contains(a)) { hasDrivenParent = true; break; }
                        if (hasDrivenParent) continue;
                    }
                    int id = p.Meta.ModelId is long x && x >= 0 && x < int.MaxValue ? (int)x : rigid.Count;
                    rigid.Add((t, id, t.parent != null ? t.parent.worldToLocalMatrix * root.localToWorldMatrix : Matrix4x4.identity));
                }
                return rigid.ToArray();
            }
            public void Invalidate() { _decoded = -1; _presentOf = null; PresentHasMirroredBone = PastHasMirroredBone = OverrideHasMirroredBone = false; Retarget?.ResetDecoded(); }
            private Pose CurrentPose(int i)
            {
                if (_batch != null)
                {
                    var p = _batch.ReadPresent(BatchOffset + i, PresentInBuf1);
                    return p.Solid != 0 ? new Pose(p.Position, p.Scale, p.Rotation, p.Solid == NativePose.SnapOnly) : default;
                }
                if (HasBatchPose)
                {
                    var p = _savedPresent[i];
                    return p.Solid != 0 ? new Pose(p.Position, p.Scale, p.Rotation, p.Solid == NativePose.SnapOnly) : default;
                }
                return _present[i];
            }
            /// <summary>The game element driving bone <paramref name="i"/> (-1 if unmapped): classic element or retarget slot.</summary>
            private int EffectiveElement(int i)
            {
                int e = _bones[i].Element;
                if (e >= 0) return e;
                if (RetargetActive && Retarget is { } st && i < st.Rig.Bones.Length)
                {
                    int slot = st.Rig.Bones[i].Slot;
                    if (slot >= 0 && slot < st.Rig.Elements.Length) return st.Rig.Elements[slot];
                }
                return -1;
            }
            /// <summary>The game's spread of the driven bones against the drawn one (<see cref="StateView3D.MeasureSize"/>).</summary>
            public Size? MeasureSize(Actor a, Actor? prev = null, float alpha = 1)
            {
                var game = new List<Vector3>(); var drawn = new List<Vector3>(); var latest = new List<Vector3>();
                float travel = 0; int moved = 0;
                bool blend = prev != null && prev.Bones.Count == a.Bones.Count && alpha < 1;
                for (int i = 0; i < _bones.Length; i++)
                {
                    var target = _bones[i].Target;
                    int element = EffectiveElement(i);
                    if (element < 0 || element >= a.Bones.Count || target == null) continue;
                    var m = a.Bones[element].Matrix;
                    var global = RowMajor(m);
                    // only bones the game poses and shows: an identity or zero matrix says nothing of the size
                    if (global == Matrix4x4.identity || !new Pose(global).Solid) continue;
                    var point = GameStateView.BonePoint(a.World, m);
                    latest.Add(point);
                    if (prev != null && prev.Bones.Count == a.Bones.Count)
                    {
                        var pm = prev.Bones[element].Matrix;
                        var pg = RowMajor(pm);
                        if (pg != Matrix4x4.identity && new Pose(pg).Solid)
                        {
                            var before = GameStateView.BonePoint(prev.World, pm);
                            travel += Vector3.Distance(before, point); moved++;
                            if (blend) point = Vector3.Lerp(before, point, alpha);
                        }
                    }
                    game.Add(point);
                    drawn.Add(target.position);
                }
                if (game.Count < 4) return null;
                static float Spread(List<Vector3> points)
                {
                    var c = Vector3.zero;
                    foreach (var p in points) c += p;
                    c /= points.Count;
                    float sum = 0;
                    foreach (var p in points) sum += Vector3.Distance(p, c);
                    return sum / points.Count;
                }
                float g = Spread(game), d = Spread(drawn), l = Spread(latest);
                return new Size(g, d, g > 1e-4f ? d / g : 0, game.Count, l > 1e-4f ? d / l : 0, blend ? alpha : 1, moved > 0 ? travel / moved : 0, travel > 0 && l > 1e-4f ? travel / moved / l : 0);
            }
            /// <summary>
            /// Lane R5: the part nearest <paramref name="root"/> that <see cref="Tick"/> poses for <paramref name="a"/> (null:
            /// none), by Tick's own tests: a bone whose local pose the last decode found solid (<see cref="Locals"/>), or a
            /// rigid part whose matrix is solid (a zero matrix hides it).
            /// </summary>
            public Transform? PosedPart(Actor a, Transform root)
            {
                Transform? best = null; int least = int.MaxValue;
                if (_bones.Length != 0 && _decoded >= 0)
                {
                    for (int i = 0; i < _bones.Length; i++)
                    {
                        if (!CurrentPose(i).Solid) continue;
                        // lane B22: a bone the game hides (a zero matrix) is posed too, shrunk to a point: not a reference
                        int e = EffectiveElement(i);
                        if (e < 0 || e >= a.Bones.Count || !new Pose(RowMajor(a.Bones[e].Matrix)).Solid) continue;
                        int depth = 0;
                        for (var t = _bones[i].Target; t != null && t != root; t = t.parent) depth++;
                        if (depth < least) { least = depth; best = _bones[i].Target; }
                    }
                    if (best != null) return best;
                }
                foreach (var (t, id, inv) in _rigid)
                {
                    if (id >= a.Models.Count || a.Models[id].Skinned) continue;
                    int i = a.Models[id].Base;
                    if (i < a.Bones.Count && new Pose(inv * RowMajor(a.Bones[i].Matrix)).Solid) return t;
                }
                return null;
            }
            /// <summary>Lane B145, for the checks: a sum of the bones' local rotations.</summary>
        internal float PoseSignature()
        {
            float sum = 0;
            for (int i = 0; i < _bones.Length; i++)
            {
                var t = _bones[i].Target;
                if (t == null) continue;
                var q = t.localRotation;
                sum += q.x * 1.3f + q.y * 1.7f + q.z * 2.3f + q.w;
            }
            return sum;
        }

            /// <summary>
            /// Lane B145: poses the bones from <paramref name="clip"/> at <paramref name="seconds"/> into its loop (a reserve
            /// member on the swap screen, which the game does not pose). Each bone takes the clip's bone of its element;
            /// a bone with none, or past the clip's bones, keeps its rest pose. The skeleton is the clip's own (the game's
            /// battle model, never a high-detail swap), so no retarget is needed. Returns the bones posed.
            /// </summary>
        internal int Play(ReserveIdle.Clip clip, float seconds)
            {
                int posed = 0;
                for (int i = 0; i < _bones.Length; i++)
                {
                    var target = _bones[i].Target;
                    if (target == null) continue;
                    int e = _bones[i].Element;
                    if (e < 0 || e >= clip.Bones) { SetLocal(target, _rest[i]); continue; }
                    clip.Sample(e, seconds, out var p, out var r, out var s);
                    target.SetLocalPositionAndRotation(p, r);
                    target.localScale = s;
                    posed++;
                }
                if (_clipBases != null) posed += PlaceClipRigid(clip, seconds);
                // the batch's saved pose is the game's, from before: drop it, so the next game pose starts afresh
                Invalidate();
                return posed;
            }

            // lane B298: the model's base elements (.chr model table) for clip-posed rigid parts, and the skeleton
            // nodes no skin binds (a part's base may be one), posed from the clip beside the skin bones
            private ushort[]? _clipBases;
            private readonly List<(Transform Node, int Element)> _clipNodes = new List<(Transform, int)>();
            private readonly Dictionary<int, Transform> _clipNodeByElement = new Dictionary<int, Transform>();
            // review (B298): each rigid part's base node, resolved once in AttachClipBases (null: none), so Play looks
            // nothing up per frame
            private Transform?[] _clipRigidNode = Array.Empty<Transform?>();

            /// <summary>Lane B298: whether <see cref="AttachClipBases"/> gave this driver its model's base elements.</summary>
            internal bool HasClipBases => _clipBases != null;

            /// <summary>
            /// Lane B298: gives a clip-posed driver (<see cref="Play"/>: the aeon page, the summon card) its model's base
            /// elements (<see cref="FFXU.Interop.FfxGame.ClassicModelBases"/>), so <see cref="Play"/> puts each rigid
            /// part where the game draws it, as <see cref="TickRigid"/> does in the world. Without it a rigid part kept
            /// the file's rest at the model's root: Bahamut's wheel (a rigid part on his back element) sat at his feet.
            /// The skeleton nodes no skin binds are indexed too, since a part's base can be one of them.
            /// </summary>
            internal void AttachClipBases(ushort[]? bases)
            {
                _clipBases = bases is { Length: > 0 } && _rigid.Length > 0 ? bases : null;
                _clipNodes.Clear();
                _clipNodeByElement.Clear();
                _clipRigidNode = Array.Empty<Transform?>();
                if (_clipBases == null) return;
                foreach (var t in InstanceRoot.GetComponentsInChildren<Transform>(true))
                {
                    if (!TryParseSkeletonElement(t.name, out int e, out bool isPrimary)) continue;
                    if (!_clipNodeByElement.TryGetValue(e, out var existing))
                        _clipNodeByElement.Add(e, t);
                    else if (isPrimary && (!TryParseSkeletonElement(existing.name, out _, out bool existingPrimary) || !existingPrimary))
                        _clipNodeByElement[e] = t;
                    if (!_boneElements.ContainsKey(t)) _clipNodes.Add((t, e));
                }
                _clipRigidNode = new Transform?[_rigid.Length];
                for (int i = 0; i < _rigid.Length; i++)
                {
                    int id = _rigid[i].Model;
                    if (id >= 0 && id < _clipBases.Length && _clipNodeByElement.TryGetValue(_clipBases[id], out var node))
                        _clipRigidNode[i] = node;
                }
            }

            private int PlaceClipRigid(ReserveIdle.Clip clip, float seconds)
            {
                for (int i = 0; i < _clipNodes.Count; i++)
                {
                    var (node, e) = _clipNodes[i];
                    if (node == null || e >= clip.Bones) continue;
                    clip.Sample(e, seconds, out var p, out var r, out var s);
                    node.SetLocalPositionAndRotation(p, r);
                    node.localScale = s;
                }
                int placed = 0;
                for (int i = 0; i < _clipRigidNode.Length; i++)
                {
                    var t = _rigid[i].Target;
                    var node = _clipRigidNode[i];
                    if (t == null || node == null) continue;
                    var local = (t.parent != null ? t.parent.worldToLocalMatrix : Matrix4x4.identity) * node.localToWorldMatrix;
                    var m = Pose.FromBoneMatrix(local);
                    if (m.Solid) SetLocal(t, m);
                    else { t.localPosition = m.Position; t.localScale = Vector3.one * 1e-4f; }
                    placed++;
                }
                return placed;
            }
            /// <summary>
            /// The bones the game does not pose back at the model's rest pose (after an override; the next
            /// <see cref="Tick"/> poses the others). Call it before the characters are posed, or the frame shows them.
            /// </summary>
            public void Rest()
            {
                for (int i = 0; i < _bones.Length; i++)
                    if (!CurrentPose(i).Solid || _decoded < 0) SetLocal(_bones[i].Target, _rest[i]);
            }
            /// <summary>The game's pose of the newest update, bone by bone in its parent's space (rest where the game has none).</summary>
            public void Present(Vector3[] position, Quaternion[] rotation, Vector3[] scale)
            {
                for (int i = 0; i < _bones.Length && i < position.Length; i++)
                {
                    var cur = CurrentPose(i);
                    var p = cur.Solid ? cur : _rest[i];
                    position[i] = p.Position; rotation[i] = p.Rotation; scale[i] = p.Scale;
                }
            }
            public void List(List<Transform> bones, List<int> parents, List<int> elements, List<Matrix4x4> rests)
            {
                foreach (var (target, parent, element, rest) in _bones) { bones.Add(target); parents.Add(parent); elements.Add(element); rests.Add(rest); }
            }
            /// <summary>The driven bones by what the snapshot holds for them (the checks; allocates).</summary>
            public void Describe(Actor a, System.Text.StringBuilder sb)
            {
                int posed = 0, none = 0;
                List<int> identity = new(), zero = new(), outside = new();
                foreach (var (_, _, element, _) in _bones)
                {
                    if (element < 0) { none++; continue; }
                    if (element >= a.Bones.Count) { outside.Add(element); continue; }
                    var global = RowMajor(a.Bones[element].Matrix);
                    if (global == Matrix4x4.identity) identity.Add(element);
                    else if (!new Pose(global).Solid) zero.Add(element);
                    else posed++;
                }
                sb.Append($"driven {_bones.Length} of {a.Bones.Count} element(s): {posed} posed, {none} without an element");
                void List(string name, List<int> list)
                {
                    if (list.Count == 0) return;
                    sb.Append($", {list.Count} {name} [");
                    for (int i = 0; i < list.Count && i < 40; i++) sb.Append(i == 0 ? "" : " ").Append(list[i]);
                    sb.Append(list.Count > 40 ? " ...]" : "]");
                }
                List("identity", identity); List("zero", zero); List("out of range", outside);
                if (_rigid.Length != 0) sb.Append($"; {_rigid.Length} rigid part(s)");
            }
            private void Locals(Actor a, Pose[] into)
            {
                bool probe = BenchProbe.On;
                long tRow = 0, tGlobal = 0, tSplit = 0;
                for (int i = 0; i < _bones.Length; i++)
                {
                    var (_, parent, element, rest) = _bones[i];
                    var p = parent < 0 ? Matrix4x4.identity : _globals[parent];
                    bool parentSnap = parent >= 0 && (into[parent].Snap || PoseBlend.NeedsSnapDet(p.determinant));
                    into[i] = default;
                    if (element >= 0 && element < a.Bones.Count)
                    {
                        if (!probe)
                        {
                            var rm = RowMajor(a.Bones[element].Matrix);
                            if (GameGlobal(rm, out bool snap) is { } global)
                            {
                                var local = new Pose(SplitPose(p, global), snap || parentSnap);
                                if (local.Solid) { into[i] = local; _globals[i] = p * local.Matrix; continue; }
                            }
                        }
                        else
                        {
                            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
                            var rm = RowMajor(a.Bones[element].Matrix);
                            long t1 = System.Diagnostics.Stopwatch.GetTimestamp();
                            tRow += t1 - t0;
                            var global = GameGlobal(rm, out bool snap);
                            long t2 = System.Diagnostics.Stopwatch.GetTimestamp();
                            tGlobal += t2 - t1;
                            if (global is { } g)
                            {
                                var local = new Pose(SplitPose(p, g), snap || parentSnap);
                                if (local.Solid)
                                {
                                    into[i] = local;
                                    _globals[i] = p * local.Matrix;
                                    tSplit += System.Diagnostics.Stopwatch.GetTimestamp() - t2;
                                    continue;
                                }
                            }
                            tSplit += System.Diagnostics.Stopwatch.GetTimestamp() - t2;
                        }
                    }
                    // not posed by the game this update: the model's own (rest) pose, which Tick gives the bone too
                    _globals[i] = p * rest;
                }
                if (probe)
                {
                    BenchProbe.AddTicks("pose/locals.row_major", tRow);
                    BenchProbe.AddTicks("pose/locals.game_global", tGlobal);
                    BenchProbe.AddTicks("pose/locals.split_pose", tSplit);
                }
            }
            /// <summary>The size a hidden (zero-matrix) bone is drawn at: its part shrinks to a point at its place.</summary>
            internal const float HiddenScale = 1e-3f;
            /// <summary>
            /// Lane B22: the global pose a bone takes from the game's matrix for it, or null when the game leaves it
            /// unposed (the identity): the bone then keeps its rest pose. A zero matrix is the game hiding the bone's part
            /// (gd-ffx's Solid): a tiny scale at its place, so the part shrinks to a point and its children follow.
            /// </summary>
            internal static Matrix4x4? GameGlobal(Matrix4x4 global) => GameGlobal(global, out _);

            internal static Matrix4x4? GameGlobal(Matrix4x4 global, out bool snap)
            {
                snap = false;
                if (global == Matrix4x4.identity) return null;
                Vector3 x = global.GetColumn(0), y = global.GetColumn(1), z = global.GetColumn(2);
                float det = Vector3.Dot(Vector3.Cross(x, y), z);
                bool collapsed = PoseBlend.IsCollapsed(x, y, z, det);
                snap = collapsed || PoseBlend.NeedsSnapDet(det);
                return !collapsed ? global : Matrix4x4.TRS(global.GetColumn(3), Quaternion.identity, Vector3.one * HiddenScale);
            }
            public int Tick(Actor a, Actor? prev, long decoded, float alpha, BodyOverride? over = null)
            {
                bool blend = prev != null && prev.Bones.Count == a.Bones.Count;
                if (_decoded != decoded)
                {
                    long tLocals = BenchProbe.Begin();
                    // lane B71: the update before is, nearly always, the one this driver posed at the last decode (the
                    // view keeps that snapshot as Previous, untouched): its locals are _present already, so they become
                    // _past instead of being worked out again (half of the bone work of an update frame)
                    bool reuse = blend && _decoded >= 0 && decoded == _decoded + 1 && ReferenceEquals(prev, _presentOf);
                    LastReusedPast = reuse;
                    _decoded = decoded;
                    if (reuse) (_past, _present) = (_present, _past);
                    Locals(a,_present);
                    if (blend && !reuse) Locals(prev!,_past);
                    _presentOf = a;
                    BenchProbe.End("pose/locals", tLocals);
                }
                int posed = 0;
                // lane R5: a direct override keeps the bones (its owner sets them); another is mixed in by its weight
                if (over is { Direct: true }) return 0;
                bool mix = over != null && over.Weight > 0f && over.Position.Length == _bones.Length;
                long tApply = BenchProbe.Begin();
                for (int i = 0; i < _bones.Length; i++)
                {
                    // lane B22: a bone the game leaves unposed (the identity, or no element) goes back to its rest pose,
                    // the parent Locals placed its children under. Kept where an earlier update posed it, every child
                    // was drawn moved and scaled by that stale pose (Klikk in battle: element 1, posed in the field).
                    // Lane R5 mixes an override in from that same rest pose.
                    if (!_present[i].Solid)
                    {
                        if (mix)
                        {
                            var os = over!.Scale[i];
                            SetLocal(_bones[i].Target, Pose.Interpolate(_rest[i], new Pose(over.Position[i], os, over.Rotation[i], PoseBlend.NeedsSnapDet(os.x * os.y * os.z)), over.Weight));
                        }
                        else SetLocal(_bones[i].Target, _rest[i]);
                        continue;
                    }
                    var pose = blend ? Pose.Interpolate(_past[i],_present[i],alpha) : _present[i];
                    if (mix)
                    {
                        var os = over!.Scale[i];
                        pose = Pose.Interpolate(pose, new Pose(over.Position[i], os, over.Rotation[i], PoseBlend.NeedsSnapDet(os.x * os.y * os.z)), over.Weight);
                    }
                    SetLocal(_bones[i].Target,pose);
                    posed++;
                }
                BenchProbe.End("pose/apply_bones", tApply);
                if (_rigid.Length != 0)
                {
                    long tRigid = BenchProbe.Begin();
                    posed += TickRigid(a, prev, alpha, over);
                    BenchProbe.End("pose/rigid", tRigid);
                }
                return posed;
            }
            internal int TickRigid(Actor a, Actor? prev, float alpha, BodyOverride? over = null)
            {
                if (_rigid.Length == 0 || over is { Direct: true }) return 0;
                bool blend = prev != null && prev.Bones.Count == a.Bones.Count;
                int posed = 0;
                foreach (var (t, id, inv) in _rigid)
                {
                    if (id >= a.Models.Count || a.Models[id].Skinned) continue;
                    int i = a.Models[id].Base;
                    if (i >= a.Bones.Count) continue;
                    var m = Pose.FromBoneMatrix(inv * RowMajor(a.Bones[i].Matrix));
                    if (blend) m = Pose.Interpolate(Pose.FromBoneMatrix(inv * RowMajor(prev!.Bones[i].Matrix)), m, alpha);
                    if (m.Solid) SetLocal(t, m);
                    // the game hides a part with a zero matrix: gd-ffx's Solid, a tiny scale at its place
                    else { t.localPosition = m.Position; t.localScale = Vector3.one * 1e-4f; }
                    posed++;
                }
                return posed;
            }
        }
        private void TryUnloadMap(string level)
        {
            if (level.Length == 0 || _library == null) return;
            var held = _library.Held("map", level);
            FinishAbandoned(level, held, held?.InstantiateGeneration ?? 0);
        }

        private void OnDestroy()
        {
            _mapLoadsLive = false;
            _mapUnloadLater = "";
            _loadingMap = null;
            _loadingAsset = null;
            if (Instance == this)
            {
                Rooms3D.WalkMeshFloor.Clear();
                Rooms3D.DrawnFloor.Clear();
                HasGameViewProjection = false;
                GameViewProjection = Matrix4x4.identity;
                _gameVpCurrentUpdate = -1;
                _gameVpPreviousUpdate = -1;
                _gameVpPrevious = Matrix4x4.identity;
            }
            _portraitReserveSlots.Clear();
            _reserveRestApplied.Clear();
            _reserveClips.Clear();
            _reserveHolderCache.Clear();
            _reserveGearStage.Clear();
            if (_loadHold.Holding)
            {
                _loadHold.ForceRelease(Time.realtimeSinceStartupAsDouble);
                ReleaseLoadHoldHandles();
            }
            _poseBatch.Dispose();
            _deathFades.Clear();
            foreach (var actor in _actors.Values) { actor.MirrorCull.Dispose(); actor.Fader?.Dispose(); actor.Fader = null; actor.Instance?.DisposeCloth(); }
            foreach (var actor in _actorPool) { actor.Node.MirrorCull.Dispose(); actor.Node.Fader?.Dispose(); actor.Node.Fader = null; actor.Node.Instance?.DisposeCloth(); }
            foreach (var actor in _ready) { actor.Node.MirrorCull.Dispose(); actor.Node.Fader?.Dispose(); actor.Node.Fader = null; actor.Node.Instance?.DisposeCloth(); }
            foreach (var actor in _claimed.Values) { actor.MirrorCull.Dispose(); actor.Fader?.Dispose(); actor.Fader = null; actor.Instance?.DisposeCloth(); }
            foreach (var actor in _spareLoads) { actor.MirrorCull.Dispose(); actor.Fader?.Dispose(); actor.Fader = null; actor.Instance?.DisposeCloth(); }
            foreach (var list in _staging.Values)
                foreach (var task in list)
                    if (task.IsCompletedSuccessfully) task.Result?.DisposeCloth();
            _horizonFill?.Dispose(); _horizonFill = null;
            _mapMirrorCull.Dispose();
            _map?.DisposeSkirts(); _parked?.DisposeSkirts();
            _mapAnimations?.Dispose(); _layers.Dispose(); // lane B19: the frames' textures
            _charTexAnim.Dispose(); // lane B324: character texture animation patches
            _meshMatrices.Dispose(); // lane B419: pooled graphicAddMeshMatrix renderers
            DebugTools.AeonModelCache.Dispose();
            DebugTools.PartyModelCache.Dispose();
            _cancel.Cancel(); _library?.Dispose(); _cancel.Dispose();
            if (Instance == this) Instance = null;
        }
        // Phase C: plug remastered materials, rebuilt rooms and overrides in at ShowMap / actor attachment.
        /// <summary>
        /// A death the game did not give an alpha curve (a boss removed by its battle script): fade the actor's
        /// model over <paramref name="updates"/> game updates in Remastered only, then keep it hidden while the game
        /// still lists it. Classic stays the game's own look; the game's own alpha still wins where it is lower.
        /// </summary>
        internal void FadeActor(ushort slot, uint update, int updates)
        {
            if (Looks.LiveLook.Classic) return;
            updates = Math.Max(1, updates);
            _deathFades[slot] = (update, updates);
            Debug.Log($"ffx actor fade: slot {slot} starts at update {update} over {updates} updates (the game gave no alpha)");
        }

        private float ForcedFade(ushort slot, uint update, float subUpdate)
        {
            if (Looks.LiveLook.Classic || !_deathFades.TryGetValue(slot, out var fade)) return -1f;
            if (update < fade.start)
            {
                if (fade.start - update > 300u) { _deathFades.Remove(slot); return -1f; }
                return 1f;
            }
            float elapsed = (update - fade.start) + Mathf.Clamp01(subUpdate);
            return elapsed >= fade.updates ? 0f : 1f - elapsed / fade.updates;
        }

        /// <summary>
        /// Review (B181): a fallback death fade (<paramref name="forced"/>, -1 none) as it applies to a body the game
        /// hands to its VFX pass (<paramref name="vfxDrawn"/>): not at all, the game's own dissolve is its fade.
        /// </summary>
        internal static float YieldToGame(float forced, bool vfxDrawn) => vfxDrawn ? -1f : forced;

        /// <summary>Review (B181): whether the game draws <paramref name="slot"/> in its VFX pass this update (its own dissolve).</summary>
        internal bool GameDissolves(ushort slot) => !_noVfxActors && _vfxActors.IsDrawn(slot);

        /// <summary>Lane B300 (pose trace): the game's VFX-pass draw of <paramref name="slot"/> this update and its mesh alpha.</summary>
        internal string VfxTrace(ushort slot) => _vfxActors.Trace(slot);

        internal ClassicLibrary.Instance? ActorModel(ushort slot) => _actors.TryGetValue(slot, out var node) ? node.Instance : null;

        /// <summary>
        /// B462 review, for the ragdoll self-test's face stills only: what slot <paramref name="slot"/>'s eyes are doing
        /// this frame (KO eyes on or off, how far its lids are closed and why, the game's own eye layers). Allocates.
        /// </summary>
        internal string EyeReport(ushort slot)
        {
            if (!_actors.TryGetValue(slot, out var n)) return "no actor";
            string lids = n.Blink is { } b ? $"lid bones closed {b.LastWeight:F2} (KO shut part {b.ShutWeight:F2})" : "no lid bones";
            return $"{n.Model} (game {n.GameModel}): KO eyes {(_koEyes.Contains(slot) ? "ON" : "off")}, {lids}, "
                + $"closed-eye frame drawn {_charTexAnim.ShowsClosedEye(slot)}, game eye layers [{_charTexAnim.DescribeSlot(slot)}]";
        }

        /// <summary>Lane B159: per-room geometry audit counts comparing game drawn state vs FFXU drawn state.</summary>
        internal readonly struct SceneGeometryAudit
        {
            public readonly int GameObjMeshes, FfxuObjMeshes, UnmatchedObjMeshes, ForceOffObjMeshes, WaterMirroredHidden;
            public readonly int GameActorsDrawn, WiderFrustumActors, FfxuActorsDrawn;
            public readonly int ActorRigidParts, ActorRigidPosed;
            public readonly string MissingNames;

            public SceneGeometryAudit(
                int gameObjMeshes, int ffxuObjMeshes, int unmatchedObjMeshes, int forceOffObjMeshes, int waterMirroredHidden,
                int gameActorsDrawn, int widerFrustumActors, int ffxuActorsDrawn,
                int actorRigidParts, int actorRigidPosed, string missingNames)
            {
                GameObjMeshes = gameObjMeshes; FfxuObjMeshes = ffxuObjMeshes;
                UnmatchedObjMeshes = unmatchedObjMeshes; ForceOffObjMeshes = forceOffObjMeshes;
                WaterMirroredHidden = waterMirroredHidden;
                GameActorsDrawn = gameActorsDrawn; WiderFrustumActors = widerFrustumActors;
                FfxuActorsDrawn = ffxuActorsDrawn;
                ActorRigidParts = actorRigidParts; ActorRigidPosed = actorRigidPosed;
                MissingNames = missingNames;
            }
        }

        /// <summary>Lane B159: counts the game's drawn map meshes and actors against FFXU's active renderers.</summary>
        internal SceneGeometryAudit AuditSceneGeometry(Snapshot s, GameStateView view)
        {
            int gameObj = 0, ffxuObj = 0, unmatchedObj = 0, forceOffObj = 0;
            var notes = new List<string>();
            if (_map != null)
            {
                foreach (var obj in s.Objects)
                {
                    for (int k = 0; k < obj.Meshes.Count; k++)
                    {
                        if (!obj.Meshes[k].Drawn) continue;
                        gameObj++;
                        if (!_objectNodes.TryGetValue((obj.Id, k), out var entry))
                        {
                            unmatchedObj++;
                            if (notes.Count < 12) notes.Add($"unmatched:obj{obj.Id}#{k}");
                            continue;
                        }
                        bool anyVisible = false, anyForceOff = false;
                        string firstName = "";
                        for (int i = 0; i < entry.Parts.Length; i++)
                        {
                            var r = entry.Parts[i].Renderer;
                            if (r == null) continue;
                            if (firstName.Length == 0) firstName = r.gameObject.name;
                            if (r.enabled && !r.forceRenderingOff && r.gameObject.activeInHierarchy) anyVisible = true;
                            else if (r.forceRenderingOff) anyForceOff = true;
                        }
                        if (anyVisible) ffxuObj++;
                        else
                        {
                            if (anyForceOff) forceOffObj++;
                            if (notes.Count < 12) notes.Add($"{(anyForceOff ? "forceOff" : "disabled")}:obj{obj.Id}#{k}({firstName})");
                        }
                    }
                }
            }
            int waterMirrored = Looks.Water.WaterRuntime.Instance?.MirroredHidden ?? 0;

            int gameActors = 0, widerFrustum = 0, ffxuActors = 0, rigidParts = 0, rigidPosed = 0;
            int magic = s.Effects.Magic;
            var vpFrame = Viewport.Current;
            bool checkWider = s.Camera.Valid && GameStateView.ViewWiderThanGame(vpFrame, s.Camera.Aspect);
            Plane[]? planes = null;
            if (checkWider && view.Camera() is { } camFrame)
            {
                planes = new Plane[6];
                GameStateView.GameFrustumPlanes(camFrame, vpFrame, planes);
            }
            foreach (var f in view.Actors())
            {
                var a = f.Actor;
                bool gDrawn = GameStateView.Drawn(a);
                if (gDrawn) gameActors++;
                bool wFrustum = planes != null && GameStateView.CulledByGameFrustum(a, magic)
                    && GameStateView.InPaddedFrustum(planes, f.Root.Origin);
                if (wFrustum) widerFrustum++;

                bool active = _actors.TryGetValue(a.Slot, out var n) && n.Instance != null
                    && n.Root.activeInHierarchy && n.Root.layer == 0;
                if (active)
                {
                    ffxuActors++;
                    if (n!.Bones != null && n.Instance != null)
                    {
                        var expectedRigid = BoneDriver.BuildRigid(n.Instance.Root.transform, n.Instance.Parts);
                        rigidParts += expectedRigid.Length;
                        rigidPosed += n.Bones.RigidCount;
                        if (n.Bones.RigidCount < expectedRigid.Length && notes.Count < 12)
                            notes.Add($"unposedRigid:{a.Model}#{a.Slot}({n.Bones.RigidCount}/{expectedRigid.Length})");
                    }
                }
                else if (gDrawn || wFrustum)
                {
                    if (notes.Count < 12) notes.Add($"actorMissing:{a.Model}#{a.Slot}(h=0x{a.Hidden:x})");
                }
            }
            return new SceneGeometryAudit(gameObj, ffxuObj, unmatchedObj, forceOffObj, waterMirrored,
                gameActors, widerFrustum, ffxuActors, rigidParts, rigidPosed, string.Join(",", notes));
        }

        /// <summary>
        /// Lane B272: indexes every <c>SkeletonNode_N</c> transform under a staged reserve holder (including unskinned
        /// leaf attach sockets skipped by <see cref="BoneDriver"/> and the c005 model's pruned <c>56 -&gt; 57</c> weapon chain
        /// under right palm <c>SkeletonNode_50</c>) so reserve portraits attach equipped weapons/armour cleanly.
        /// </summary>
        private ReserveHolderCache EnsureReserveHolderCache(ushort slot, ActorNode holder)
        {
            if (!_reserveHolderCache.TryGetValue(slot, out var cache))
                _reserveHolderCache[slot] = cache = new ReserveHolderCache();
            if (ReferenceEquals(cache.Instance, holder.Instance) || holder.Instance == null) return cache;
            cache.Instance = holder.Instance;
            cache.AllBones.Clear();
            cache.ExtraBones.Clear();
            var all = holder.Instance.Root.GetComponentsInChildren<Transform>(true);
            for (int i = 0; i < all.Length; i++)
            {
                var t = all[i];
                if (!BoneDriver.TryParseSkeletonElement(t.name, out int elem, out bool isPrimary)) continue;
                if (!cache.AllBones.TryGetValue(elem, out var existing))
                    cache.AllBones.Add(elem, t);
                else if (isPrimary && (!BoneDriver.TryParseSkeletonElement(existing.name, out _, out bool existingPrimary) || !existingPrimary))
                    cache.AllBones[elem] = t;
                if (holder.Bones != null && !holder.Bones.TryMappedElement(t, out _))
                    cache.ExtraBones.Add((t, elem));
            }
            if (string.Equals(holder.GameModel, "c005", StringComparison.OrdinalIgnoreCase)
                && !cache.AllBones.ContainsKey(57) && cache.AllBones.TryGetValue(50, out var palm))
            {
                if (!cache.AllBones.TryGetValue(56, out var b56))
                {
                    var go56 = new GameObject("SkeletonNode_56") { layer = HiddenLayer, hideFlags = HideFlags.HideAndDontSave };
                    b56 = go56.transform;
                    b56.SetParent(palm, false);
                    cache.AllBones[56] = b56;
                    cache.ExtraBones.Add((b56, 56));
                }
                var go57 = new GameObject("SkeletonNode_57") { layer = HiddenLayer, hideFlags = HideFlags.HideAndDontSave };
                var b57 = go57.transform;
                b57.SetParent(b56, false);
                cache.AllBones[57] = b57;
                cache.ExtraBones.Add((b57, 57));
            }
            cache.Figure = null;
            if (holder.Bones?.Retarget is { Rig: { Identity: false } rig })
            {
                var retargetClip = Animation.RetargetClipPose.TryCreate(holder.GameModel, rig, _library);
                if (retargetClip != null && _library != null)
                {
                    var shownMap = Animation.RigMaps.For(holder.Model, _library.Path("chr", holder.Model, quiet: true));
                    // lane B511: by the menus' one rule; the holder's own field driver is stepped by the figure (AfterPose),
                    // review B511: the world passes this holder over (TickReplacementCloth), so its chains move once a frame
                    cache.Figure = UI.MenuFigure.OnRig(holder.GameModel, holder.Model, holder.Instance, holder.Bones!, retargetClip,
                        rig, shownMap, Array.Empty<Transform[]>(), holder.ClothChains);
                }
            }
            return cache;
        }

        private void PoseReserveExtraBones(ushort slot, ActorNode holder, ReserveIdle.Clip clip, float seconds)
        {
            var cache = EnsureReserveHolderCache(slot, holder);
            for (int i = 0; i < cache.ExtraBones.Count; i++)
            {
                var (target, elem) = cache.ExtraBones[i];
                if (target == null || elem < 0 || elem >= clip.Bones) continue;
                clip.Sample(elem, seconds, out var p, out var r, out _);
                target.SetLocalPositionAndRotation(p, r);
                target.localScale = Vector3.one;
            }
        }

        /// <summary>
        /// Lane B511, for menus (<see cref="UI.MenuFigure.PartsMask"/>): the game's hidden models of the character with game
        /// model <paramref name="gameModel"/> as the field draws it (its own actor's), or null when none is in the room.
        /// No allocation.
        /// </summary>
        internal ulong? LiveHiddenMask(string gameModel) =>
            TryLiveActor(gameModel, out ushort slot, out _) ? (_noHiddenParts ? 0UL : _hidden.Mask(slot)) : (ulong?)null;

        /// <summary>
        /// Review B511, the picker's census (<see cref="UI.PartyPicker.PartyPickerStage.PartsCensus"/>): the character with
        /// game model <paramref name="gameModel"/> as the field draws it: the game's hidden models (<paramref name="game"/>),
        /// the model it is shown on (<paramref name="model"/>) and that instance, by the same choice
        /// <see cref="LiveHiddenMask"/> makes. False when none is in the room. No allocation.
        /// </summary>
        internal bool TryHiddenParts(string gameModel, out ulong game, out string model, out ClassicLibrary.Instance? instance)
        {
            if (TryLiveActor(gameModel, out ushort slot, out var n))
            {
                game = _noHiddenParts ? 0UL : _hidden.Mask(slot);
                model = n.Model;
                instance = n.Instance;
                return true;
            }
            game = 0UL;
            model = "";
            instance = null;
            return false;
        }

        /// <summary>
        /// Lane B511, review B511: the field's actor of game model <paramref name="gameModel"/>: one drawn now (its root
        /// active: on screen, kept for a portrait) before any other, so a second, hidden actor of the same model (a
        /// stand-in) never answers for the character the player sees; else the first one staged. The hidden-parts switch
        /// is not looked at here (<see cref="TryHiddenParts"/> answers the field's none then).
        /// </summary>
        private bool TryLiveActor(string gameModel, out ushort slot, out ActorNode n)
        {
            slot = 0;
            n = null!;
            ActorNode? staged = null;
            foreach (var kv in _actors)
            {
                var a = kv.Value;
                if (a.Instance == null || !string.Equals(a.GameModel, gameModel, StringComparison.OrdinalIgnoreCase)) continue;
                if (a.Root is { activeInHierarchy: true }) { slot = kv.Key; n = a; return true; }
                if (staged == null) { staged = a; slot = kv.Key; }
            }
            if (staged == null) return false;
            n = staged;
            return true;
        }

        /// <summary>
        /// Lane B511, for the checks: every staged character's slot, model (and shown model), the game's hidden models and
        /// those applied, its submeshes by model id (<see cref="UI.PartyPicker.PartyPickerStage.PartsOf"/>) and how many
        /// chains its driver moves. Allocates.
        /// </summary>
        internal string HiddenPartsReport()
        {
            var sb = new System.Text.StringBuilder();
            foreach (var kv in _actors)
            {
                var n = kv.Value;
                if (n.Instance == null) continue;
                if (sb.Length > 0) sb.Append("; ");
                sb.Append(kv.Key).Append(' ').Append(n.GameModel);
                if (!string.Equals(n.GameModel, n.Model, StringComparison.OrdinalIgnoreCase)) sb.Append('>').Append(n.Model);
                sb.Append(" hidden ").Append(HiddenParts.Describe(_hidden.Mask(kv.Key)))
                    .Append(" applied ").Append(HiddenParts.Describe(n.HiddenApplied))
                    .Append(" parts [").Append(UI.PartyPicker.PartyPickerStage.PartsOf(n.Instance)).Append(']')
                    .Append(" chains ").Append(n.ClothChains?.ChainCount ?? 0);
                // lane B511: the field's chain angles, to compare with a menu figure's (PartyPickerStage.ModelsReport)
                if (n.ClothChains != null && n.Bones != null && n.Instance != null && _library != null)
                {
                    var shownMap = Animation.RigMaps.For(n.Model, _library.Path("chr", n.Model, quiet: true));
                    if (shownMap != null)
                    {
                        var reportBones = new Dictionary<int, Transform>();
                        UI.PartyPicker.PartyPickerStage.IndexBones(reportBones, n.Instance.Root.transform);
                        sb.Append(UI.PartyPicker.PartyPickerStage.ChainAngles(shownMap, reportBones, n.Bones));
                    }
                }
            }
            return sb.ToString();
        }

        /// <summary>
        /// Lane B284: loads the reserve members' worn weapons and armour (<see cref="UI.Battle.ReserveGearStage"/>) and
        /// binds them to each posed holder's attach elements (points 0x0e/0x0f) on <see cref="HiddenLayer"/>, after the
        /// holders' idles are applied. A holder still waiting for its idle keeps its gear hidden.
        /// </summary>
        private void PlaceReserveGear()
        {
            var stage = _reserveGearStage;
            if (stage.Holders.Count == 0 && stage.Count == 0) { _reserveWeaponPlaced.Clear(); return; }
            if (!UI.Battle.ReserveGearStage.Measure) { PlaceReserveGearNow(stage); return; }
            long ticks = System.Diagnostics.Stopwatch.GetTimestamp(), bytes = Allocation.AllocCounter.TotalBytes();
            PlaceReserveGearNow(stage);
            UI.Battle.ReserveGearStage.Ticks += System.Diagnostics.Stopwatch.GetTimestamp() - ticks;
            long allocated = Allocation.AllocCounter.Since(bytes);
            if (allocated >= 0 && UI.Battle.ReserveGearStage.Bytes >= 0) UI.Battle.ReserveGearStage.Bytes += allocated;
            else UI.Battle.ReserveGearStage.Bytes = -1;
            UI.Battle.ReserveGearStage.Frames++;
        }

        private void PlaceReserveGearNow(UI.Battle.ReserveGearStage stage)
        {
            stage.Tick(_library, transform, HiddenLayer, _cancel.Token);
            stage.SyncDetail();
            _reserveWeaponPlaced.Clear();
            var holders = stage.Holders;
            for (int i = 0; i < holders.Count; i++)
            {
                ushort slot = holders[i];
                bool posed = _reserveHolderNodes.Contains(slot) && _reserveRestApplied.Contains(slot)
                    && _actors.TryGetValue(slot, out var holder) && holder.Instance != null && holder.Root.activeInHierarchy;
                if (!posed || !_actors.TryGetValue(slot, out holder) || holder.Instance == null)
                {
                    stage.Place(slot, null, null, null, default, show: false);
                    continue;
                }
                var cache = EnsureReserveHolderCache(slot, holder);
                string pointsModel = cache.RetargetClip != null ? holder.GameModel : holder.Model;
                var points = UI.PartyPicker.PartyPickerStage.PointsOf(pointsModel);
                if (stage.Place(slot, holder.Instance, holder.Bones, cache.AllBones, points, show: true, cache.RetargetClip))
                    _reserveWeaponPlaced.Add(slot);
            }
        }

        /// <summary>Lane B284, for the checks: the reserve slots staged and the gear stage's pieces (allocates).</summary>
        internal string DescribeReserveGear()
        {
            var sb = new System.Text.StringBuilder();
            sb.Append("reserve slots");
            foreach (var slot in _portraitReserveSlots) sb.Append(' ').Append(slot);
            sb.Append("; ").Append(_reserveGearStage.Describe());
            return sb.ToString();
        }

        /// <summary>
        /// Lane B145, for the checks: each staged reserve member's slot, model, the motion it plays (-1: rest pose) and
        /// a sum of its bones' local rotations (it changes from frame to frame while the idle plays).
        /// </summary>
        internal void DescribeReserveIdles(List<(ushort Slot, string Model, int Motion, float Pose)> into)
        {
            into.Clear();
            foreach (var slot in _portraitReserveSlots)
            {
                if (!_actors.TryGetValue(slot, out var n) || n.Bones == null || !_reserveRestApplied.Contains(slot)) continue;
                int motion = _reserveClips.TryGetValue(slot, out var clip) && clip != null ? clip.Motion : -1;
                into.Add((slot, n.GameModel, motion, n.Bones.PoseSignature()));
            }
        }
        internal bool IsModelSwapped(ushort slot) =>
            _actors.TryGetValue(slot, out var n) && !string.Equals(n.GameModel, n.Model, StringComparison.OrdinalIgnoreCase);
        internal string? VisualModelName(ushort slot) => _actors.TryGetValue(slot, out var n) ? n.Model : null;
        internal Looks.ModelDetail.SkeletonRetargetMap? ActorRetargetMap(ushort slot) =>
            _actors.TryGetValue(slot, out var n) ? n.Bones?.RetargetMap : null;
        internal Transform? ActorRawBoneTransform(ushort slot, int rawElement)
        {
            if (!_actors.TryGetValue(slot, out var n) || n.Instance == null || rawElement < 0) return null;
            Transform? fallback = null;
            if (n.Bones != null)
            {
                var raw = n.Bones.RawElements;
                for (int i = 0; i < raw.Length; i++)
                {
                    if (raw[i] != rawElement) continue;
                    var bt = n.Bones.BoneTransform(i);
                    if (bt != null && BoneDriver.TryParseSkeletonElement(bt.name, out _, out bool isPrimary) && isPrimary)
                        return bt;
                    if (fallback == null) fallback = bt;
                }
                if (fallback != null) return fallback;
            }
            foreach (var t in n.Instance.Root.GetComponentsInChildren<Transform>(true))
            {
                if (!BoneDriver.TryParseSkeletonElement(t.name, out int e, out bool isPrimary) || e != rawElement) continue;
                if (isPrimary) return t;
                if (fallback == null) fallback = t;
            }
            return fallback;
        }
        internal void ActorClothStats(ushort slot, out int activeSurfaces, out int activeDisplacements)
        {
            activeSurfaces = 0; activeDisplacements = 0;
            if (!_actors.TryGetValue(slot, out var n) || n.Instance == null) return;
            foreach (var b in n.Instance.Cloth)
            {
                if (b.Base == int.MinValue) continue;
                if (b.DisplacementGroup != null) activeDisplacements++;
                else activeSurfaces++;
            }
        }
        internal bool TryResolveSnapshotElement(ushort slot, Transform? bone, out int element)
        {
            if (bone != null && _actors.TryGetValue(slot, out var n) && n.Bones != null && n.Bones.TryMappedElement(bone, out element))
                return element >= 0;
            if (bone != null && BoneDriver.TryParseSkeletonElement(bone.name, out element))
                return true;
            element = -1;
            return false;
        }
        internal TextureFetcher? TextureRequests => _library?.TextureRequests;
    }
}
