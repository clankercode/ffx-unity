#nullable enable
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using FFXU.Api;
using FFXU.Interop;
using FFXU.Runtime.Allocation;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;
using FFXU.Runtime.UI;

namespace FFXU.Runtime.RoomMap
{
    /// <summary>
    /// The minimap and the room map (lane B12). The minimap is a live 3D picture of the room around the player,
    /// in a corner; <see cref="OpenKey"/> (or the pad's right stick button) grows it into the room map, a large
    /// view of the whole room that can be orbited, zoomed and panned while the game is held. A left click on the
    /// minimap or its name opens the room map too (<see cref="MinimapClickable"/>), and the open map's Close button
    /// or a click outside its panel closes it.
    /// </summary>
    [DefaultExecutionOrder(150)] // after StateView3D and the game UI
    public sealed partial class MapView : MonoBehaviour
    {
        /// <summary>The room map's default key (M; the game's default bindings leave it free, ffx-rust, platform.md).
        /// The key in use is the Controls page's (<see cref="FfxuAction.RoomMap"/>, lane B54).</summary>
        public const Key OpenKey = Key.M;
        /// <summary>The key's name, its DirectInput scan code, and whether the game is kept from seeing it.</summary>
        public static Key OpenKeyNow => FfxuKeys.KeyOf(FfxuAction.RoomMap);
        public static string OpenKeyName => FfxuKeys.KeyName(OpenKeyNow);
        public static int? OpenKeyScan => ScanCode.Of(OpenKeyNow);
        public static bool OpenKeyIsOurs => GameInput.OwnKey(OpenKeyNow);
        public static MapView? Instance { get; private set; }
        /// <summary>
        /// The room map is up (or still holding the keys that closed it): it owns Escape and Back, so other
        /// screens must not act on them this frame.
        /// </summary>
        public static bool Active => Instance != null && (Instance._state.Active || Instance._holding);
        /// <summary>The minimap's container: 22 units from the top-right corner until a safe area takes it in.</summary>
        public static VisualElement? Corner => Instance?._corner;
        /// <summary>The place's name under the minimap (lane B248: a mod window under the minimap goes under it too).</summary>
        public static VisualElement? Caption => Instance?._caption;
        /// <summary>True while the corner minimap is actually drawn on screen (not off, faded out, or expanded into the room map).</summary>
        public static bool MinimapShown => Instance != null && Instance._shown > 0.01f && Instance._state.Eased < 0.01f
            && (Instance._picture == null || (Instance._picture.style.display != DisplayStyle.None
                && Instance._picture.resolvedStyle.display != DisplayStyle.None));

        /// <summary>The player turned the minimap off in the settings (lane B526 review: a mod window under it must not keep
        /// the place of a minimap that is not coming back). False while no map view exists.</summary>
        internal static bool MinimapSettingOff => Instance != null && !Instance.Settings.Enabled;

        private const float Margin = 22, MiniPitch = 56, RoomPitch = 52, Fov = 30, RoomCorner = 18;
        private const int MaxLabels = 24;
        private const float NearLift = 9, FarLift = 34;
        // the title is 88 units deep and the legend 44: the room keeps more than the arrow's size clear of both and of the sides
        private const float FreeSide = 48, FreeTop = 112, FreeBottom = 70;
        internal static readonly MarkerKind[] LegendKinds =
        {
            MarkerKind.Player, MarkerKind.Party, MarkerKind.Person, MarkerKind.Creature,
            MarkerKind.Destination, MarkerKind.SaveSphere, MarkerKind.Chest, MarkerKind.OpenedChest,
            MarkerKind.Exit, MarkerKind.Ping, MarkerKind.Primer, MarkerKind.Mod, MarkerKind.OneWay,
            MarkerKind.OtherPlayer, MarkerKind.Waypoint
        };
        internal static readonly string[] LegendNames =
        {
            "You", "Party", "People", "Creatures",
            "Objective", "Save sphere", "Treasure", "Opened",
            "Exit", "Ping", "Primer", "Mod marker", "One way",
            "Player", "Waypoint"
        };
        internal static readonly bool[] LegendAlways =
        {
            true, true, true, true,
            true, true, true, true,
            true, false, false, false, false,
            false, false
        };

        private readonly MapOpenState _state = new();
        private MapPauseClaim _claim;
        /// <summary>The map's own hold on the game (lane B31): releasing it never unpauses another owner's hold.</summary>
        private static readonly PauseHolds.Owner PauseOwner = new PauseHolds.Owner("the room map");
        private MapRenderer? _renderer;
        private MapBackdrop? _backdrop;
        private MapSettings? _run;
        private bool? _roomNumberOverride, _fogOfWarOverride;
        private float? _fogStrengthOverride;
        private bool _automated, _holding, _captured, _pauseRefused, _wasActive, _available;
        // owner 2026-12-15: the minimap opens and closes with the mouse. A click on the minimap (or its name) opens the
        // room map; the open map's Close button, or a click outside its panel that doesn't drag, closes it.
        private bool _clickOpen, _clickClose, _outsidePress;
        private Vector2 _outsidePressAt;
        private Button? _closeButton;
        private MapFoot? _foot;
        private const float ClickSlop = 6; // pixels a press may move and still be a click (more is an orbit or pan)

        // Lane B371 (map-fog): native guide fog bitmap and cached walkable share (zero alloc per frame).
        private readonly byte[] _fogBitmap = new byte[MapFog.BitmapBytes];
        private readonly ulong[] _fogWalkableMask = new ulong[MapFog.GridSize];
        private uint _fogGeneration;
        private bool _fogRoomActive, _fogWalkableBuilt, _fogLastEnabled = true, _fogLastClassic, _fogSnapNext = true;
        private int _fogRevealedBits, _fogWalkableRevealed, _fogWalkableTotal;
        private float _fogOriginX, _fogOriginZ, _fogCellSize = MapFog.DefaultCellSize;
        internal int FogUiRevision { get; private set; }
        internal bool FogOfWarEnabled => _fogOfWarOverride ?? UserSettings.Current.Minimap.FogOfWar;
        /// <summary>Lane B593: the fog's strength (0 = B539's relief look, 1 = the full veil), setting or override.</summary>
        internal float FogStrength => _fogStrengthOverride ?? MapSettings.ClampFogStrength(UserSettings.Current.Minimap.FogStrength);
        internal bool FogRoomActive => _fogRoomActive;
        internal bool FogMaskingNow => MapFog.ShouldMask(_fogRoomActive, FogOfWarEnabled);
        internal int FogRevealedBits => _fogRevealedBits;
        internal int FogWalkableRevealed => _fogWalkableRevealed;
        internal int FogWalkableTotal => _fogWalkableTotal;
        internal float FogRevealedShare => MapFog.RevealedShare(_fogRoomActive, _fogRevealedBits, _fogWalkableRevealed, _fogWalkableTotal);
        internal uint FogGeneration => _fogGeneration;
        internal bool FogPassActive => _renderer?.FogPassActive ?? false;
        internal bool FogAnimating => _renderer?.FogAnimating ?? false;
        /// <summary>Lane B501 census: the renderer behind this view, for <c>--map-fog-walls</c> read-backs.</summary>
        internal MapRenderer? RendererForChecks => _renderer;
        internal bool IsFogRevealed(Vector3 world) => !_fogRoomActive || MapFog.IsWorldRevealed(_fogBitmap, world.x, world.z, _fogOriginX, _fogOriginZ, _fogCellSize);
        internal string FogSummary =>
            $"active={_fogRoomActive} enabled={FogOfWarEnabled} masking={FogMaskingNow} bits={_fogRevealedBits} walkable={_fogWalkableRevealed}/{_fogWalkableTotal} share={FogRevealedShare:F3} gen={_fogGeneration} origin=({_fogOriginX:F1},{_fogOriginZ:F1}) cell={_fogCellSize:F1}";
        internal void NotifyFogSettingChanged()
        {
            FogUiRevision++;
            _fogSnapNext = true;
            if (_renderer != null)
            {
                _renderer.FogStrength = FogStrength;
                bool active = MapFog.ShouldMask(_fogRoomActive, FogOfWarEnabled);
                _renderer.SetFog(active, Looks.LiveLook.Classic, _fogOriginX, _fogOriginZ, _fogCellSize, _fogBitmap, false, Time.realtimeSinceStartupAsDouble, snap: true);
                if (active && _roomReady && _fogRevealedBits > 0) _fogSnapNext = false;
                _fogLastEnabled = FogOfWarEnabled;
                _fogLastClassic = Looks.LiveLook.Classic;
            }
        }

        // the room
        private string _level = "", _loadingLevel = "", _placesLanguage = "";
        private int _map = -1, _loadingMap = -1;
        private Task<(MapData? Data, WalkGeometry? Walk)>? _loading;
        private Task<Dictionary<int, string>>? _loadingPlaces;
        private Dictionary<int, string> _places = new();
        private MapData? _data;
        private WalkGeometry? _walk;
        private Bounds _bounds;
        private bool _roomReady, _roomWanted;
        /// <summary>Lane B111/B129: the pixel size and room of the last still drawn (<see cref="DrawStill"/>).</summary>
        private (int Width, int Height) _stillSize = (-1, -1);
        private string _stillLevel = "";
        private int _stillMap = -1;
        /// <summary>
        /// Lane B111/B129 (<see cref="KeepStill"/>): whether the still has the rail's own size for the current room;
        /// the window and UI scale it was last compared under; and frames remaining for layout to settle after a change.
        /// </summary>
        private bool _stillFits;
        private int _stillWindowWidth = -1, _stillWindowHeight = -1, _stillChecks;
        private float _stillScale = -1f;
        private int _stillLayout = int.MinValue;
        private const int StillChecks = 4;
        private int _roomReadyAt = -1, _lookRevision = -1, _foliageRevision = -1;
        private readonly List<Renderer> _found = new();
        private readonly List<long?> _foundKinds = new();

        // Lane B579 (sin-forced-paths): the room's forced passages (event lines its script lets the player cross one way
        // only). The native reader is asked once the room is in, and again later while it still reads the script (-2); the
        // arrows are worked out once per room and a frame only reads them.
        /// <summary>Most verdict rows one room is read at once; a room with more than this gets the first of them drawn.</summary>
        private const int ForcedRowCap = 32;
        /// <summary>Seconds between two asks while the room's script is still being read.</summary>
        internal const float ForcedAskEvery = .25f;
        private readonly int[] _forcedRows = new int[ForcedRowCap * MapForcedLines.RowInts];
        private readonly List<int> _forcedUnclear = new();
        private MapForcedLine[] _forced = Array.Empty<MapForcedLine>();
        private bool _forcedRead;
        private double _forcedAskAt;
        /// <summary>For the checks: the forced passages of the room shown, as the map draws them.</summary>
        internal MapForcedLine[] ForcedLinesForChecks => _forced;
        /// <summary>
        /// For the checks: answers <see cref="PollForcedLines"/> in place of the game (the room's number and its row buffer;
        /// the count, as <see cref="FfxGame.ReadForcedLines"/> gives it). Null, the game is asked.
        /// </summary>
        internal static Func<int, int[], int>? ForcedLinesReader;

        // the cameras
        private float _yaw, _yawVelocity, _shown, _userYaw, _userPitch = RoomPitch, _zoom = 1, _zoomTarget = 1, _openYaw;
        private Vector3 _pan, _player;
        private bool _hasPlayer, _snap = true;
        private MapPose _basePose, _picturePose;
        private int _baseW, _baseH, _pictureW = -1, _pictureH = -1, _pictureSignature;
        private float _pictureE = -1;
        private double _nextPlace;
        private double _nextBase, _nextTextureCheck;
        private float _pinch;

        // the markers: the game's own source first, then whatever else registered
        private readonly MapMarkerList _list = new(MarkerMesh.Capacity);
        private readonly GameMarkers _own = new();
        private readonly FfxGame.MapDestination[] _destinations = new FfxGame.MapDestination[16];
        private int _destinationCount;
        private readonly VisualElement?[] _legendItems = new VisualElement?[LegendKinds.Length];
        private string?[] _exitNames = Array.Empty<string?>();
        private readonly string?[] _labelText = new string?[MaxLabels];
        // each marker on the screen this frame (pixels from the picture's centre, y up), after they gave way to each other
        private readonly Vector2[] _at = new Vector2[MarkerMesh.Capacity], _spotAt = new Vector2[MarkerMesh.Capacity]; // _spotAt: before the rim and the pin
        private readonly float[] _radius = new float[MarkerMesh.Capacity], _alpha = new float[MarkerMesh.Capacity], _clear = new float[MarkerMesh.Capacity], _extent = new float[MarkerMesh.Capacity];
        private int _tagSide = 1, _tagShown, _chromeKey;
        private readonly byte[] _how = new byte[MarkerMesh.Capacity];
        private int _playerMarker = -1;
        private readonly Rect[] _taken = new Rect[MarkerMesh.Capacity + MaxLabels * 2 + 3];
        private VisualElement? _needle;
        private float _needleAngle = float.NaN;
        private readonly Rect[] _labelAt = new Rect[MaxLabels], _stemAt = new Rect[MaxLabels];
        private readonly VisualElement[] _stems = new VisualElement[MaxLabels];
        // what the room map frames: the floor's outline with the walls around it
        private Vector3[] _outline = Array.Empty<Vector3>();

        // the place's name: the one the game's save screen gives this spot (it can change inside a room)
        private int _place = int.MinValue;
        private string _placeLanguage = "", _fallbackName = "", _placeName = "";
        private readonly Dictionary<int, string> _placeNames = new();

        // the UI
        private VisualElement? _root, _dim, _corner, _chrome, _head, _compass, _pins, _caption, _pill;
        private Picture? _picture;
        private Label? _captionText, _title, _roomId, _you;
        private int _roomIdMap = int.MinValue;
        private string _roomIdLevel = "";
        private bool _roomIdVisible;
        private readonly Label[] _labels = new Label[MaxLabels];
        private int _labelCount;
        private RenderTexture? _icons;
        private Rect _pictureRect, _chromeRect, _captionRect;
        private float _compassShown = -1, _dimShown = -1, _chromeShown = -1, _pinsShown = -1, _captionShown = -1, _pictureShown = -1, _cornerSize = -1;
        private readonly int[] _counts = new int[MarkerKinds];
        private static readonly int MarkerKinds = Enum.GetValues(typeof(MarkerKind)).Length;
        internal int DestinationCount => _counts[(int)MarkerKind.Destination];

        internal MapOpenState State => _state;
        internal bool Showing => _shown > .99f && _roomReady && _renderer is { HasBase: true };
        /// <summary>Lane B19, for the checks: how many times one of the map's room materials took another texture (an animation's frame).</summary>
        internal int TextureChanges => _renderer?.TextureChanges ?? 0;
        /// <summary>Lane B471, for the checks: the room map's still as it is kept (the picture the Esc menu's rail is given), or null.</summary>
        internal RenderTexture? StillPicture => _renderer?.StillPicture;
        /// <summary>Lane B471: the still as its maker last made it, in pixels; (-1, -1) while there is none. A picture
        /// asked for at another size frees this one, which the Esc menu's picture may be showing.</summary>
        internal static (int Width, int Height) KeptStillSize =>
            Instance?._renderer?.StillPicture is { } still ? (still.width, still.height) : (-1, -1);
        internal bool RoomReady => _roomReady;
        /// <summary>For the checks: a name shown in place of the place's (a long one, to see that it fits).</summary>
        internal string? NameForChecks { get; set; }
        /// <summary>For the checks: the room's data, the level it belongs to and where the player stands.</summary>
        internal MapData? RoomData => _data;
        internal string Level => _level;
        internal Vector3 PlayerAt => _player;
        internal bool ForceOff { get; set; }
        /// <summary>For the checks: the opening held at a point (null: the player's own input drives it).</summary>
        internal float? ForcedProgress { get; set; }
        /// <summary>For the GPU measurement: redraw the room's picture every frame, as if always in motion.</summary>
        internal bool AlwaysRedraw { get; set; }
        /// <summary>For the measurements: as if the player walked (the room's picture at its 20 Hz, the frame's every frame).</summary>
        internal bool Moving { get; set; }
        /// <summary>For the measurements: where the map's main-thread time goes (ticks), and how often each picture was drawn.</summary>
        internal (long Room, long Mark, long Picture, int Rooms, int Pictures) Parts;
        internal bool HoldsPause => _claim.Mine;
        internal string Summary => _renderer == null ? "" :
            $"{_level} (map 0x{_map:x}, place {_place} '{_placeName}'): {_renderer.RoomParts} room part(s) with {_renderer.RoomLayers} blended layer(s), {_renderer.FloorTriangles} floor triangle(s), {_walk?.BorderEdges ?? 0} rim edge(s), "
            + $"{_data?.Exits.Length ?? 0} exit(s) ({_labelCount} named), markers: {_counts[(int)MarkerKind.Party]} party, {_counts[(int)MarkerKind.Person]} people, "
            + $"{_counts[(int)MarkerKind.Creature]} creature(s), {_counts[(int)MarkerKind.SaveSphere]} save sphere(s), {_counts[(int)MarkerKind.Chest]} chest(s), {_counts[(int)MarkerKind.OpenedChest]} opened chest(s), {_counts[(int)MarkerKind.Primer]} primer(s), {_counts[(int)MarkerKind.Destination]} destination(s), {_counts[(int)MarkerKind.Mod]} mod marker(s), {_counts[(int)MarkerKind.OneWay]} one-way arrow(s), {_counts[(int)MarkerKind.OtherPlayer]} other player(s), {_counts[(int)MarkerKind.Ping]} ping(s), {_counts[(int)MarkerKind.Waypoint]} waypoint(s)";
        /// <summary>How far the room map opened turned from the minimap's heading (degrees, clockwise from above).</summary>
        internal float Turned => Mathf.DeltaAngle(_yaw, _openYaw);
        internal void Orbit(float yaw, float pitch, float zoom) { _userYaw = yaw; _userPitch = pitch; _zoom = _zoomTarget = zoom; }
        /// <summary>For the checks: where the player's arrow is on the panel (pixels from its centre, y up), and the compass's middle there.</summary>
        internal Vector2? ArrowOnPanel => _playerMarker >= 0 && _how[_playerMarker] != 0 ? _at[_playerMarker] : (Vector2?)null;
        internal Vector2 CompassOnPanel(float scale) { var c = CompassBox(_chromeRect.size).center; return new Vector2(c.x, -c.y) * scale; }
        /// <summary>For the checks: which side of the arrow the player's tag is on (0: not shown).</summary>
        internal int TagSideForChecks => _tagSide;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            var host = GameHost.Instance;
            if (host != null && !GameSettings.Flag("no-game")) host.gameObject.AddComponent<MapView>();
        }

        private void Awake()
        {
            Instance = this;
            var args = Environment.GetCommandLineArgs();
            // lane B501: the install list lives in MapSelfTest.CheckArgs (a flag missing there used to hang the run
            // silently); an unregistered --map- flag or a modifier with no check fails fast instead
            bool mapSelfTest = BuildFlavor.IsDev && GameSettings.Arg("selftest-minimap-dev") != null;
            foreach (var flag in MapSelfTest.CheckArgs)
                if (GameSettings.Arg(flag) != null) mapSelfTest = true;
            if (MapSelfTest.UnknownArgError(args) is { } bad) { Debug.LogError(bad); SelfTestExit.Quit(1); }
            bool own = mapSelfTest || GameSettings.Flag("selftest-hotkey-capture") || GameSettings.Flag("selftest-bug-report-overlays");
            // the checks' and the sweep's pictures stay as they are: no map unless a run asks for it
            _automated = FpsHud.IsAutomated(args) && !own && !GameSettings.Flag("selftest-cloister-manual") && GameSettings.Arg("minimap") != "on";
            foreach (var arg in args)
                if (arg.StartsWith("--minimap", StringComparison.Ordinal)) { _run = UserSettings.Current.Minimap.WithOverrides(GameSettings.Arg); break; }
            _roomNumberOverride = MapSettings.ParseSwitch(GameSettings.Arg("minimap-room-number"));
            _fogOfWarOverride = MapSettings.ParseSwitch(GameSettings.Arg("minimap-fog"));
            _fogStrengthOverride = MapSettings.ParseFogStrength(GameSettings.Arg("minimap-fog-strength"));
            if (mapSelfTest) gameObject.AddComponent<MapSelfTest>();
            // lane B44: the room map in the debug launcher (~); it opens where its own key would
            DebugTools.LauncherEntries.Add("room-map", "Room map (" + OpenKeyName + ")", "The room from above: you, people, exits and treasure.",
                () => _state.Open(), () => _automated ? "not in an automated run" : !_available ? "only in the field with control" : null);
        }

        private MapSettings Settings => _run ?? UserSettings.Current.Minimap;

        // ---- the frame ------------------------------------------------------------------------------------------------

        /// <summary>For the measurements: the map's own main-thread time and managed allocation, per frame.</summary>
        internal (int Frames, long Bytes, long Ticks) Cost;
        internal bool Measure { get; set; }

        private void LateUpdate()
        {
            if (!Measure) { Tick(); return; }
            long bytes = AllocCounter.TotalBytes(), ticks = System.Diagnostics.Stopwatch.GetTimestamp();
            Tick();
            long allocated = AllocCounter.Since(bytes);
            Cost = (Cost.Frames + 1, Cost.Bytes < 0 || allocated < 0 ? -1 : Cost.Bytes + allocated,
                Cost.Ticks + System.Diagnostics.Stopwatch.GetTimestamp() - ticks);
        }

        private void Tick()
        {
            if (GameHost.Instance is not { Started: true, Game: { } game } host || host.Error.Length != 0) { _backdrop?.Off(); return; }
            if (host.View.Current is not { } s) { _backdrop?.Off(); return; }
            if (s.World.MapChange || s.World.SceneLoading || s.World.MapLoading) _fogSnapNext = true;
            if (_automated)
            {
                // lane B111 (pause-info): an automated run shows no minimap, but the Esc menu's still of the room needs the
                // room read: from the menu's first open on it is, and nothing else of the map runs
                if (_roomWanted) LoadRoom(game, s);
                SyncRoomMaterials();
                double autoNow = Time.realtimeSinceStartupAsDouble;
                PollForcedLines(game, autoNow);
                PollFog(game, autoNow);
                TickFog(autoNow);
                _renderer?.TickFilmProbes();
                KeepStill();
                return;
            }
            if (!BuildUi()) { _backdrop?.Off(); return; }
            _renderer ??= new MapRenderer();
            if (!_renderer.Ready) { _backdrop?.Off(); return; }
            _backdrop ??= new MapBackdrop();
            float dt = Mathf.Min(Time.unscaledDeltaTime, .1f);
            double now = Time.realtimeSinceStartupAsDouble;
            var settings = Settings;
            var ui = UI.Ui.Instance;
            bool menu = ui != null && ui.Pause.Blocking || s.Menus.EscMenu;

            LoadRoom(game, s);
            SyncRoomMaterials();
            PollForcedLines(game, now);
            PollFog(game, now);
            TickFog(now);
            _renderer.TickFilmProbes();
            KeepStill(); // lane B111
            Place(game, s);
            UpdateRoomId();
            bool field = _roomReady && FieldAllows(s, menu) && !ForceOff;
            // the game hides its own minimap whenever the player is not in control (events, talks, cutscenes)
            // the actors' places once a frame: the view works them out anew at every call
            var actors = field ? host.View.Actors() : null;
            // (lane B444: nor in a scene the game holds through a hidden walker, a recorded sphere's playback)
            bool hasPlayer = field && FindPlayer(actors!);
            bool available = field && (SceneHold.PlayerControl(s.World) || _state.Active) && hasPlayer;
            _available = available;
            _inputFree = FfxuKeys.HotkeysFree(host); // the map key's own rule: a click on the minimap counts as that key

            // Snapshots stay frozen until the boundary resumes. Carry only an acknowledged drop.
            if (_placed.HasValue)
            {
                if (!_state.Active || s.Update != _placedUpdate || _map != _placedRoom) _placed = null;
                else _player = _placed.Value;
            }
            ReadInput(host, available, menu, dt);
            if (ForcedProgress is float forced && available) _state.Seek(forced);
            else _state.Advance(dt);
            if (_state.Active && !_wasActive)
            {
                // the room map frames the whole room, turned from the minimap's heading (as little as it takes) when
                // that lays the room's long side across the panel; the compass shows where the minimap's up went
                _openYaw = _walk is { Hull: { Length: >= 3 } floor } ? MapPose.YawToFill(floor, RoomPitch, FreeAspect(), _yaw) : _yaw;
                _userYaw = 0; _userPitch = RoomPitch; _zoom = _zoomTarget = 1; _pan = Vector3.zero;
            }
            _wasActive = _state.Active;
            Hold(game, menu);

            // Lane B526: the passive picture follows ShowsMinimap (field + player + setting), not control:
            // a field event that takes control (talks, lightning strikes) keeps the minimap where it was.
            // Opening/clicking the room map still goes through `available` above.
            bool wanted = ShowsMinimap(s, menu, hasPlayer, settings.Enabled, SceneHold.Holds) || _state.Active && available;
            _shown = Mathf.MoveTowards(_shown, wanted ? 1 : 0, dt / .18f);
            if (!available && !_state.Active) _snap = true;
            if (_shown <= 0 || _root == null || _renderer == null || !_roomReady) { Show(0, 0, settings, menu); return; }

            float w = _root.resolvedStyle.width, h = _root.resolvedStyle.height;
            if (float.IsNaN(w) || w <= 0 || h <= 0) { _backdrop?.Off(); return; }
            float scale = Screen.height / h, e = _state.Eased;
            if (_cornerSize != settings.Size) { _cornerSize = settings.Size; _corner!.style.width = _corner.style.height = settings.Size; }

            // the frame: from the corner's circle to the centred panel
            var corner = _corner!.worldBound;
            var origin = _root.worldBound.position;
            var mini = float.IsNaN(corner.width) || corner.width <= 0
                ? new Rect(w - Margin - settings.Size, Margin, settings.Size, settings.Size)
                : new Rect(corner.x - origin.x, corner.y - origin.y, corner.width, corner.height);
            var room = RoomRect(w, h);
            var rect = new Rect(Mathf.Lerp(mini.x, room.x, e), Mathf.Lerp(mini.y, room.y, e), Mathf.Lerp(mini.width, room.width, e), Mathf.Lerp(mini.height, room.height, e));
            int pw = Even(rect.width * scale), ph = Even(rect.height * scale);
            rect.width = pw / scale; rect.height = ph / scale;

            // the two cameras, and the one in between
            var miniPose = MiniPose(dt);
            var roomPose = RoomPose(room.width, room.height);
            var pose = e <= 0 ? miniPose : e >= 1 ? roomPose : MapPose.Lerp(miniPose, roomPose, e);

            // the room's picture: wider than the frame and redrawn a few times a second at rest, every frame in motion
            bool moving = _state.Current is MapOpenState.Phase.Opening or MapOpenState.Phase.Closing;
            float overscan = e <= 0 ? 1.3f : 1f, super = Mathf.Lerp(1.5f, 1.25f, e);
            int bw = Mathf.Min(Even(pw * overscan * super), 2560), bh = Even(bw * (float)ph / pw);
            int fullW = Even(room.width * scale), fullH = Even(room.height * scale);
            // Lane B129: size _live targets for the full room map up front and never shrink them back on M close,
            // so opening or closing the room map allocates zero render targets (DrawRoom/DrawPicture draw centred).
            int targetW = fullW >= 8 && fullH >= 8 ? Math.Max(fullW, pw) : pw;
            int targetH = fullW >= 8 && fullH >= 8 ? Math.Max(fullH, ph) : ph;
            int targetBaseW = fullW >= 8 && fullH >= 8 ? Math.Max(Mathf.Min(Even(fullW * 1.25f), 2560), bw) : bw;
            int targetBaseH = fullW >= 8 && fullH >= 8 ? Math.Max(Even(Mathf.Min(Even(fullW * 1.25f), 2560) * (float)fullH / fullW), bh) : bh;
            _renderer.EnsureTargets(targetBaseW, targetBaseH, targetW, targetH);
            float extent = Mathf.Max(_bounds.size.x, _bounds.size.z);
            var frame = new MapFrame
            {
                Pose = pose, Width = pw, Height = ph, BaseWidth = bw, BaseHeight = bh, Overscan = overscan, Extent = extent,
                Corner = Mathf.Lerp(mini.width * .5f, RoomCorner, e) * scale, Ring = Mathf.Lerp(2.2f, 1.5f, e) * scale,
                RingStrength = 1, Vignette = Mathf.Lerp(.5f, .3f, e)
            };
            bool changed = Moving || !_renderer.HasBase || bw != _baseW || bh != _baseH || Differs(pose, _basePose);
            long t0 = Measure ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
            bool redrawn = false;
            // (lane B19: a room material that took another texture, an animation's frame, is a change too; asked at
            // most 20 times a second, on its own clock: _nextBase only moves on a redraw, so it can't pace the check)
            bool mustRedraw = !_renderer.HasBase || moving || AlwaysRedraw || bw != _baseW || bh != _baseH, textures = false;
            if (!mustRedraw && now >= _nextBase && !changed && now < _nextBase + .45 && now >= _nextTextureCheck)
            {
                _nextTextureCheck = now + .05;
                textures = _renderer.RefreshTextures() > 0;
            }
            if (mustRedraw || now >= _nextBase && (changed || now >= _nextBase + .45 || textures))
            {
                _renderer.DrawRoom(frame);
                redrawn = true;
                _basePose = pose; _baseW = bw; _baseH = bh;
                _nextBase = now + (e > 0 ? 1.0 / 60 : .05);
            }

            long t1 = Measure ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
            _destinationCount = game.ReadMapDestinations(_destinations);
            Mark(actors!, frame, settings, scale, e);
            long t2 = Measure ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
            // the picture is drawn again only when something in it moved: a player standing still costs next to nothing
            int signature = _renderer.Markers.Signature;
            bool same = !redrawn && !Moving && _renderer.HasPicture && signature == _pictureSignature && pw == _pictureW && ph == _pictureH && e == _pictureE
                && (pose.Target - _picturePose.Target).sqrMagnitude < 1e-6f && Mathf.Abs(Mathf.DeltaAngle(pose.Yaw, _picturePose.Yaw)) < 1e-3f
                && Mathf.Abs(pose.Pitch - _picturePose.Pitch) < 1e-3f && Mathf.Abs(pose.Distance - _picturePose.Distance) < 1e-3f;
            if (!same)
            {
                _renderer.DrawPicture(frame);
                _picturePose = pose; _pictureSignature = signature; _pictureW = pw; _pictureH = ph; _pictureE = e;
            }
            if (Measure)
            {
                long t3 = System.Diagnostics.Stopwatch.GetTimestamp();
                Parts.Room += t1 - t0; Parts.Mark += t2 - t1; Parts.Picture += t3 - t2;
                if (redrawn) Parts.Rooms++;
                if (!same) Parts.Pictures++;
            }
            _picture!.Set(_renderer.Picture, _renderer.PictureUv(pw, ph), rect);
            _pictureRect = rect;
            Chrome(rect, e, scale, pose.Yaw); // the title and legend ride the growing frame, never outside it
            Show(_shown, e, settings, menu);
        }

        /// <summary>Lane B526: whether the passive minimap picture shows this frame. Unlike opening the room
        /// map, it needs no player control — only a field room, a player to centre on, and the setting.</summary>
        internal static bool ShowsMinimap(Snapshot s, bool menu, bool hasPlayer, bool settingsOn, bool sceneHeld = false)
            => FieldAllows(s, menu) && hasPlayer && settingsOn && !sceneHeld; // (review: a held scene hides the game's minimap on purpose)

        /// <summary>
        /// Whether this frame's state lets the map show (before the room is in and the player is found): a field room
        /// (<c>/map/</c>), no battle, pause, room change, scene load, menu (<paramref name="menu"/>: FFXU's own blocking
        /// ones or the Esc menu), game menu, save or load screen, or sphere grid. Read from the current frame alone, so
        /// nothing a room before left behind can keep the map hidden. A save screen is the save machine in a state with a
        /// screen (<see cref="UI.SaveLoadView.MachineShowsScreen"/>), not any state but 0: after the Al Bhed compilation
        /// sphere (Home's primer room, among others) the machine rests at 0x14, with no screen, until the next save or
        /// load, and the map stayed hidden in every room after it (lane B297).
        /// </summary>
        internal static bool FieldAllows(Snapshot s, bool menu)
        {
            var w = s.World;
            return w.Level.StartsWith("/map/", StringComparison.Ordinal) && !w.Battle && !w.Paused && !w.MapChange && !w.SceneLoading
                && !menu && s.Menus.MainMask == 0 && !UI.SaveLoadView.MachineShowsScreen(s.Menus.SaveState) && !s.SphereGrid.Open;
        }

        /// <summary>The room map's panel on a root of that size.</summary>
        private static Rect RoomRect(float w, float h)
        {
            float roomH = h - 88, roomW = Mathf.Min(w - 112, roomH * 1.72f);
            return new Rect((w - roomW) * .5f, (h - roomH) * .5f, roomW, roomH);
        }

        /// <summary>The width over the height of the part of the panel that the title and the legend leave free.</summary>
        private float FreeAspect()
        {
            float w = _root?.resolvedStyle.width ?? float.NaN, h = _root?.resolvedStyle.height ?? float.NaN;
            if (float.IsNaN(w) || float.IsNaN(h) || h < 300) return 2;
            var room = RoomRect(w, h);
            return Mathf.Max((room.width - 2 * FreeSide) / Mathf.Max(room.height - FreeTop - FreeBottom, 1), .2f);
        }

        private static int Even(float v) => Mathf.Max(2, Mathf.RoundToInt(v * .5f) * 2);
        private static bool Differs(in MapPose a, in MapPose b) =>
            (a.Target - b.Target).sqrMagnitude > .0025f || Mathf.Abs(Mathf.DeltaAngle(a.Yaw, b.Yaw)) > .02f
            || Mathf.Abs(a.Pitch - b.Pitch) > .01f || Mathf.Abs(a.Distance - b.Distance) > .01f;

        // ---- the room's data ------------------------------------------------------------------------------------------

        private void LoadRoom(FfxGame game, Snapshot s)
        {
            var world = StateView3D.Instance;
            // Lane B377: whether the 3D view has this level's map in is asked here and handed on as a fact, so the
            // frame's own code below runs in a test without the 3D view (MapViewLoadRoomTests)
            LoadRoom(game, s, world != null && world.MapLevel == s.World.Level);
        }

        /// <summary>
        /// One frame of the room's load. <paramref name="mapIn"/>: the 3D view (<see cref="StateView3D.Instance"/>) has
        /// this level's map in. The ways taken frame after frame (a room that is ready, no room with a map, a load in
        /// flight) allocate nothing (<see cref="PlaceNamesLoad"/> and <see cref="RoomLoad"/> say why); a load that
        /// starts or ends allocates, on those frames only.
        /// </summary>
        internal void LoadRoom(FfxGame game, Snapshot s, bool mapIn)
        {
            string level = s.World.Level;
            int map = s.World.Map;
            if (!mapIn || !level.StartsWith("/map/", StringComparison.Ordinal))
            {
                if (_level != "" && (level != _level || map != _map)) Forget();
                return;
            }
            if (level != _level || map != _map)
            {
                Forget();
                _level = level; _map = map;
            }
            string language = UI.MessageView.LanguageCode(s.World.Language);
            if (language != _placesLanguage && _loadingPlaces == null)
            {
                _placesLanguage = language;
                // the names come from the player's own files; parsing the catalogue is too slow for a frame
                _loadingPlaces = new PlaceNamesLoad(game, language).Start();
            }
            if (_loadingPlaces is { IsCompleted: true })
            {
                if (_loadingPlaces.IsCompletedSuccessfully) { _places = _loadingPlaces.Result; if (_roomReady) Name(); }
                else Debug.LogWarning($"ffx: map: the place names could not be read ({_loadingPlaces.Exception?.GetBaseException().Message})");
                _loadingPlaces = null;
            }
            if (_roomReady) return;
            if (_loading == null)
            {
                _loadingLevel = level; _loadingMap = map;
                _loading = new RoomLoad(game, level, map).Start();
                return;
            }
            if (!_loading.IsCompleted) return;
            var done = _loading;
            _loading = null;
            if (_loadingLevel != level || _loadingMap != map) return; // an answer for the room before: ask again
            if (!done.IsCompletedSuccessfully)
                Debug.LogWarning($"ffx: map: {level}: the room's data could not be read ({done.Exception?.GetBaseException().Message})");
            (_data, _walk) = done.IsCompletedSuccessfully ? done.Result : (null, null);
            // the 3D view, read where its room is first needed: it had this level's map in at the top of this call
            // (that is what mapIn says), and nothing in the call replaces it
            if (StateView3D.Instance is not { } world) return;
            _renderer ??= new MapRenderer();
            _found.Clear();
            _foundKinds.Clear();
            var parts = world.MapParts;
            if (parts.Count > 0)
            {
                var skies = world.SkyRenderers;
                for (int i = 0; i < parts.Count; i++)
                {
                    var part = parts[i];
                    if (part.Renderer == null || IsSkyRenderer(skies, part.Renderer)) continue;
                    _found.Add(part.Renderer);
                    _foundKinds.Add(part.Meta.DobjKind);
                }
                _renderer.SetRoom(_found.ToArray(), _foundKinds.ToArray());
            }
            else
            {
                string name = "map " + level;
                var parent = world.transform;
                for (int i = 0; i < parent.childCount; i++)
                {
                    var child = parent.GetChild(i);
                    if (!child.gameObject.activeSelf || child.name != name) continue;
                    child.GetComponentsInChildren(true, _found);
                    break;
                }
                _renderer.SetRoom(_found.ToArray());
            }
            _renderer.SetWalk(_walk);
            _bounds = _walk?.Bounds ?? RoomBounds();
            // the map still draws the ground and walls around the floor: frame those too, as far as they go
            bool walls = _renderer.RoomParts > 0;
            _outline = _walk is { Hull: { Length: >= 3 } hull }
                ? WalkGeometry.Outline(hull, walls ? _renderer.RoomShell : null, walls ? WalkGeometry.Reach(_bounds) * .6f : 0, walls ? 50 : 0)
                : Array.Empty<Vector3>();
            _roomReady = _walk != null || _renderer.RoomParts > 0;
            _roomReadyAt = Time.frameCount;
            _lookRevision = Looks.LiveLook.Revision;
            _foliageRevision = Looks.Foliage.FoliageRuntime.MaterialRevision;
            _snap = true;
            Name();
            Debug.Log($"ffx: map: {level}: {_renderer.RoomParts} room part(s) with {_renderer.RoomLayers} blended layer(s), {_renderer.FloorTriangles} floor triangle(s), {_data?.Exits.Length ?? 0} exit(s)");
        }

        /// <summary>
        /// Lane B377: the place names' load. Its inputs are kept in an object that is made when the load starts. They
        /// used to be kept by a lambda in <see cref="LoadRoom"/>, and C# makes a method's closures on entering the
        /// method: every frame, in every room, allocated for work that starts on a few frames (64 B a frame).
        /// </summary>
        private sealed class PlaceNamesLoad
        {
            private readonly FfxGame _game;
            private readonly string _language;

            internal PlaceNamesLoad(FfxGame game, string language) { _game = game; _language = language; }

            /// <summary>Reads the map catalogue's place names on a frame worker.</summary>
            internal Task<Dictionary<int, string>> Start() => FrameWorkers.Run<Dictionary<int, string>>(Read);

            private Dictionary<int, string> Read() => MapData.ParsePlaces(_game.ClassicMapCatalogue(_language));
        }

        /// <summary>
        /// Lane B377: the room's data load (the map's data and its walkable floor's geometry), made when the load
        /// starts like <see cref="PlaceNamesLoad"/>.
        /// </summary>
        private sealed class RoomLoad
        {
            private readonly FfxGame _game;
            private readonly string _level;
            private readonly int _map;

            internal RoomLoad(FfxGame game, string level, int map) { _game = game; _level = level; _map = map; }

            /// <summary>Reads the room on a frame worker.</summary>
            internal Task<(MapData? Data, WalkGeometry? Walk)> Start() => FrameWorkers.Run<(MapData? Data, WalkGeometry? Walk)>(Read);

            private (MapData? Data, WalkGeometry? Walk) Read()
            {
                var data = MapData.Parse(_game.ClassicMapGameData(_level), _map);
                return (data, data?.Walk != null ? WalkGeometry.Build(data.Walk, data.Exits) : null);
            }
        }

        internal static bool IsSkyRenderer(IReadOnlyList<Renderer>? skies, Renderer renderer)
        {
            if (skies == null || renderer == null) return false;
            for (int i = 0; i < skies.Count; i++)
                if (ReferenceEquals(skies[i], renderer)) return true;
            return false;
        }

        private Bounds RoomBounds()
        {
            if (_renderer?.RoomShell is { } shell) return shell;
            var b = new Bounds(_player, Vector3.one * 200);
            bool any = false;
            for (int i = 0; i < _found.Count; i++)
            {
                if (i < _foundKinds.Count && MapSurfaces.IsSky(_foundKinds[i])) continue;
                var r = _found[i];
                if (!any) { b = r.bounds; any = true; } else b.Encapsulate(r.bounds);
            }
            return b;
        }

        private void Forget()
        {
            _place = int.MinValue; _fallbackName = ""; _outline = Array.Empty<Vector3>();
            _placed = null; ResetDrawer();
            _level = ""; _map = -1; _data = null; _walk = null; _roomReady = false; _labelCount = 0; _exitNames = Array.Empty<string?>();
            _stillFits = false; _stillLevel = ""; _stillMap = -1; _stillChecks = 0;
            // lane B579: the next room's forced passages are asked for anew
            _forced = Array.Empty<MapForcedLine>(); _forcedRead = false; _forcedAskAt = 0;
            _fogRoomActive = false; _fogWalkableBuilt = false; _fogWalkableTotal = 0; _fogWalkableRevealed = 0; _fogRevealedBits = 0; _fogGeneration = 0; _fogSnapNext = true;
            _renderer?.SetFog(false, Looks.LiveLook.Classic, 0, 0, MapFog.DefaultCellSize, null, false);
            _renderer?.SetRoom(null);
            _renderer?.SetWalk(null);
            _backdrop?.Off();
            if (_state.Active) _state.Reset();
        }

        /// <summary>The room's name and its exits' labels: the destinations' names, where the game has them.</summary>
        private void Name()
        {
            // the catalogue's name for the room: used only where the game itself has no place for the spot
            _places.TryGetValue(_map, out var here);
            _fallbackName = here ?? "";
            _place = int.MinValue;
            _labelCount = 0;
            _exitNames = new string?[_data?.Exits.Length ?? 0];
            for (int i = 0; i < _exitNames.Length; i++)
            {
                string text = "";
                foreach (int map in _data!.Exits[i].Maps)
                {
                    if (!_places.TryGetValue(map, out var place) || text == place || text.Contains(" / ")) continue;
                    text = text.Length == 0 ? place : text + " / " + place;
                }
                if (text.Length == 0) continue; // the game has no name for it: the marker alone
                _exitNames[i] = text;
                _labelCount++;
            }
        }

        /// <summary>
        /// Lane B96: formats the small room identifier shown beside the room map's title
        /// (e.g. <c>"Map 53 · ptkl10"</c>, <c>"Map 43 · ptkl01"</c>). Empty when no map is loaded.
        /// </summary>
        public static string RoomNumberText(int map, string? level)
        {
            if (map < 0) return "";
            string key = MapData.ShortLevel(level);
            return key.Length > 0 ? $"Map {map} · {key}" : $"Map {map}";
        }

        private bool ShowsRoomNumber => _roomNumberOverride ?? UserSettings.Current.Minimap.ShowsRoomNumber(BuildFlavor.IsDev);

        private void UpdateRoomId()
        {
            if (_roomId == null) return;
            bool show = _roomReady && _map >= 0 && ShowsRoomNumber;
            if (show != _roomIdVisible)
            {
                _roomIdVisible = show;
                _roomId.style.display = show ? DisplayStyle.Flex : DisplayStyle.None;
            }
            if (!show) return;
            if (_map == _roomIdMap && _level == _roomIdLevel) return;
            _roomIdMap = _map;
            _roomIdLevel = _level;
            _roomId.text = RoomNumberText(_map, _level);
        }

        /// <summary>
        /// Lane B579 (sin-forced-paths): asks the native reader for the room's forced passages until it answers. The room's
        /// script is read on a thread the first time its map is asked for: -2 (<see cref="MapForcedLines.Reading"/>) means
        /// "ask again", and the view does every <see cref="ForcedAskEvery"/>. Any other count is the room's answer, kept for
        /// as long as the room is shown (-1 with no game, no archive or no export in the plug-in is "none", for good). A room
        /// without event line triggers is never asked. Once the answer is in this is two field reads: no frame allocates
        /// (<see cref="MapForcedLineTests"/>).
        /// </summary>
        internal void PollForcedLines(FfxGame? game, double now)
        {
            if (_forcedRead || !_roomReady) return;
            var lines = _data?.EventLines;
            if (lines == null || lines.Length == 0) { _forcedRead = true; return; }
            if (now < _forcedAskAt) return;
            _forcedAskAt = now + ForcedAskEvery;
            int n = ForcedLinesReader != null ? ForcedLinesReader(_map, _forcedRows)
                : game != null ? game.ReadForcedLines(_map, _forcedRows) : MapForcedLines.None;
            if (n == MapForcedLines.Reading) return;
            ApplyForcedLines(_forcedRows, n);
        }

        /// <summary>
        /// Lane B579: takes the reader's verdict rows (<see cref="MapForcedLines.RowInts"/> ints each) for the room shown, works
        /// out its arrows (<see cref="MapForcedLines.Resolve"/>) and keeps them; a count of 0 or less means none. Returns how
        /// many arrows the room has. A room the reader decided anything in logs once which lines became an arrow and which
        /// found no higher side (<c>ffx: map: ...</c>), so a live run's log tells without a picture. The checks call it with
        /// their own rows.
        /// </summary>
        internal int ApplyForcedLines(int[] rows, int count)
        {
            _forcedUnclear.Clear();
            _forced = MapForcedLines.Resolve(_data?.EventLines, _data?.Walk, rows, count, count > 0 ? _forcedUnclear : null);
            _forcedRead = true;
            if (count > 0)
                Debug.Log($"ffx: map: {_level}: forced lines: {count} verdict row(s), {_forced.Length} arrow(s)"
                    + (_forcedUnclear.Count > 0 ? $", no higher side under worker(s) {string.Join(", ", _forcedUnclear)}" : ""));
            return _forced.Length;
        }

        /// <summary>
        /// Lane B579, for the checks: the game's own markers of the room shown, with no actor in it and every kind on
        /// (<see cref="GameMarkers.Collect"/>), into <paramref name="into"/>; how many were added.
        /// </summary>
        internal int OwnMarkersForChecks(MapMarkerList into)
        {
            _own.Data = _data; _own.ExitNames = _exitNames;
            _own.Placement = null; _own.Actors = null; _own.Forced = _forced;
            _own.Destinations = null; _own.DestinationCount = 0; _own.All = true;
            int before = into.Count;
            _own.Collect(into);
            return into.Count - before;
        }

        /// <summary>
        /// The title and the minimap's caption: the place the game's own save screen names this spot
        /// (<c>ffxu_save_place</c>, then the same dictionary the save screens read), so the two never disagree.
        /// </summary>
        private void Place(FfxGame game, Snapshot s)
        {
            if (_title == null || !_roomReady) return;
            if (NameForChecks is { } shown)
            {
                if (_placeName != shown) { _placeName = shown; _title.text = shown; _captionText!.text = shown; _place = int.MinValue; }
                return;
            }
            // asked four times a second: it changes only as the player crosses from one place into the next
            // (a language change refreshes immediately so the pill never lags behind s.World.Language).
            double now = Time.realtimeSinceStartupAsDouble;
            string language = UI.MessageView.LanguageCode(s.World.Language);
            if (_place != int.MinValue && language == _placeLanguage && now < _nextPlace) return;
            _nextPlace = now + .25;
            int place = game.SavePlace;
            if (place == _place && language == _placeLanguage) return;
            if (language != _placeLanguage) { _placeNames.Clear(); _placeLanguage = language; }
            _place = place;
            string? name = null;
            if (place > 0 && !_placeNames.TryGetValue(place, out name))
                _placeNames[place] = name = UI.MessageView.Clean(game.PlaceName(place, language)).Trim();
            _placeName = string.IsNullOrEmpty(name) ? _fallbackName : name!;
            _title.text = _placeName;
            _captionText!.text = _placeName;
        }

        /// <summary>
        /// Lane B111: the Esc menu's still of the room is wanted. A player's run reads the room from the start; an automated
        /// run shows no minimap and reads it from the first call on (its checks' pictures stay as they were).
        /// </summary>
        internal void WantRoom() => _roomWanted = true;
        /// <summary>Lane B111: the map catalogue's name of the current room ("Kilika - Pilgrimage Road"), "" without one.</summary>
        internal string CatalogueName => _places.TryGetValue(_map, out var name) ? name : "";

        /// <summary>
        /// Lane B129: when F7 (<see cref="Looks.LiveLook.Revision"/>) or Foliage/Path quality
        /// (<see cref="Looks.Foliage.FoliageRuntime.MaterialRevision"/>) swaps the room's material instances in place,
        /// rebinds <see cref="MapRenderer"/>'s texture tracker to the live materials so animated textures keep running.
        /// </summary>
        private void SyncRoomMaterials()
        {
            if (!_roomReady || _renderer == null) return;
            int look = Looks.LiveLook.Revision, foliage = Looks.Foliage.FoliageRuntime.MaterialRevision;
            if (look == _lookRevision && foliage == _foliageRevision) return;
            _lookRevision = look;
            _foliageRevision = foliage;
            _renderer.RebindMaterials();
        }

        /// <summary>
        /// Lane B371 / B397 (map-fog / fog-reveal): polls the native guide fog state and updates the renderer mask
        /// only when the native generation, fog toggle, or Classic/Remastered look changed. Zero allocations; no-fog
        /// rooms return in 3 reads.
        /// </summary>
        internal bool PollFog(FfxGame game) => PollFog(game, Time.realtimeSinceStartupAsDouble);

        internal bool PollFog(FfxGame game, double now)
        {
            if (!game.ReadMapFog(_fogGeneration, out var info, _fogBitmap))
                return false;
            bool loading = GameHost.Instance?.View.Current is { } cur
                && (cur.World.MapChange || cur.World.SceneLoading || cur.World.MapLoading);
            return ApplyPolledFog(in info, loading, now);
        }

        /// <summary>
        /// Lane B539 checks (<c>--map-fog-paint=RADIUS</c>, developer builds only): marks every walkable fog cell
        /// within RADIUS world units of the player revealed in this view's copy of the bitmap (never the game's), so
        /// the look can be judged on a half-explored room without walking it first. Off (0) in normal play.
        /// </summary>
        internal static float FogPaintRadiusForChecks { get; set; }

        internal int PaintFogForChecks()
        {
            int painted = PaintFogBits();
            if (painted > 0 && _renderer != null)
            {
                _fogRevealedBits += painted;
                if (_fogWalkableBuilt && _fogWalkableTotal > 0) _fogWalkableRevealed = MapFog.CountWalkableRevealed(_fogBitmap, _fogWalkableMask);
                _renderer.SetFog(MapFog.ShouldMask(_fogRoomActive, FogOfWarEnabled), Looks.LiveLook.Classic, _fogOriginX, _fogOriginZ,
                    _fogCellSize, _fogBitmap, true, Time.realtimeSinceStartupAsDouble, snap: true);
                FogUiRevision++;
            }
            return painted;
        }

        private int PaintFogBits()
        {
            float r = FogPaintRadiusForChecks;
            if (r <= 0f || !_fogRoomActive || !_fogWalkableBuilt || !BuildFlavor.IsDev) return 0;
            int painted = 0;
            var p = _player;
            for (int cz = 0; cz < MapFog.GridSize; cz++)
            {
                ulong row = _fogWalkableMask[cz];
                if (row == 0) continue;
                for (int cx = 0; cx < MapFog.GridSize; cx++)
                {
                    if ((row & (1UL << cx)) == 0) continue;
                    float x = _fogOriginX + (cx + .5f) * _fogCellSize, z = _fogOriginZ - (cz + .5f) * _fogCellSize;
                    if ((x - p.x) * (x - p.x) + (z - p.z) * (z - p.z) > r * r) continue;
                    int bit = cz * MapFog.GridSize + cx;
                    if ((_fogBitmap[bit >> 3] & (1 << (bit & 7))) != 0) continue;
                    _fogBitmap[bit >> 3] |= (byte)(1 << (bit & 7));
                    painted++;
                }
            }
            return painted;
        }

        internal bool ApplyPolledFog(in FfxGame.MapFogInfo info, bool loading, double now)
        {
            if (loading) _fogSnapNext = true;

            bool active = info.IsActive;
            bool enabled = FogOfWarEnabled;
            if (_renderer != null) _renderer.FogStrength = FogStrength; // lane B593: O(1); redraws only on a change
            bool classic = Looks.LiveLook.Classic;
            bool bitmapChanged = active && info.IsChanged;
            bool stateChanged = active != _fogRoomActive || bitmapChanged;
            bool originChanged = active && (Mathf.Abs(info.OriginX - _fogOriginX) > 1e-3f
                || Mathf.Abs(info.OriginZ - _fogOriginZ) > 1e-3f
                || Mathf.Abs(info.CellSize - _fogCellSize) > 1e-3f);

            if (!stateChanged && !originChanged && enabled == _fogLastEnabled && classic == _fogLastClassic
                && (!active || _fogWalkableBuilt || _walk == null))
            {
                if (!loading && _roomReady && _fogRoomActive && _fogRevealedBits > 0
                    && _renderer != null && MapFog.ShouldMask(_fogRoomActive, enabled))
                {
                    _fogSnapNext = false;
                }
                return false;
            }

            _fogGeneration = info.Generation;
            _fogRoomActive = active;
            _fogRevealedBits = active ? (int)info.RevealedBits : 0;
            if (active)
            {
                _fogOriginX = info.OriginX;
                _fogOriginZ = info.OriginZ;
                _fogCellSize = info.CellSize > 0f ? info.CellSize : MapFog.DefaultCellSize;
                if (originChanged) _fogWalkableBuilt = false;
                if (!_fogWalkableBuilt && _walk != null)
                {
                    _fogWalkableTotal = MapFog.BuildWalkableCellMask(_walk, _fogOriginX, _fogOriginZ, _fogCellSize, _fogWalkableMask);
                    _fogWalkableBuilt = true;
                }
                // lane B539 checks: a fresh game bitmap would drop the painted cells, so paint again on each copy
                if (bitmapChanged || originChanged) _fogRevealedBits += PaintFogBits();
                _fogWalkableRevealed = _fogWalkableBuilt && _fogWalkableTotal > 0
                    ? MapFog.CountWalkableRevealed(_fogBitmap, _fogWalkableMask)
                    : 0;
            }
            else
            {
                _fogWalkableBuilt = false;
                _fogWalkableTotal = 0;
                _fogWalkableRevealed = 0;
                _fogSnapNext = true;
            }

            _fogLastEnabled = enabled;
            _fogLastClassic = classic;
            bool maskOn = MapFog.ShouldMask(active, enabled);
            bool snap = _fogSnapNext || originChanged || loading || !_roomReady || _fogRevealedBits == 0;
            bool rendererChanged = _renderer != null
                && _renderer.SetFog(maskOn, classic, _fogOriginX, _fogOriginZ, _fogCellSize, active ? _fogBitmap : null, bitmapChanged, now, snap);
            if (_renderer != null && maskOn && !loading && _roomReady && _fogRevealedBits > 0)
                _fogSnapNext = false;
            if (stateChanged || rendererChanged) FogUiRevision++;
            return stateChanged || rendererChanged;
        }

        /// <summary>Lane B397 (fog-reveal): advances the Remastered fog reveal fade on real time; O(1) no-op when settled.</summary>
        private void TickFog(double now)
        {
            if (_renderer == null) return;
            bool wasAnimating = _renderer.FogAnimating;
            if (_renderer.TickFog(now) || (wasAnimating && !_renderer.FogAnimating))
                FogUiRevision++;
        }

        /// <summary>
        /// Lane B111 (pause-info): a still of the room for the Esc menu's left rail or a bug report: the room framed as the
        /// room map frames it (turned so its long side lies across the picture), the leader with facing, the exits and the
        /// other markers as the player has them, and none of the panel's chrome. Drawn into the renderer's still targets,
        /// which belong to it (the minimap's are not touched); the picture stays until the next call. Null when the room's
        /// map is not in. <paramref name="scale"/>: screen pixels per panel unit (the markers' size, as the room map's).
        /// </summary>
        internal RenderTexture? DrawStill(int width, int height, float scale)
        {
            if (!_roomReady || _renderer == null || !_renderer.Ready || width < 8 || height < 8) return null;
            SyncRoomMaterials();
            double now = Time.realtimeSinceStartupAsDouble;
            if (GameHost.Instance?.Game is { } fogGame) PollFog(fogGame, now);
            TickFog(now);
            float aspect = (float)width / height;
            float yaw = _walk is { Hull: { Length: >= 3 } floor } ? MapPose.YawToFill(floor, RoomPitch, aspect, _yaw) : _yaw;
            MapPose fit;
            if (_outline.Length >= 3)
                fit = MapPose.FrameRoom(_walk!.Hull, _outline, _bounds.center, yaw, RoomPitch, Fov, aspect, new Rect(-.92f, -.92f, 1.84f, 1.84f));
            else
            {
                var b = _bounds;
                b.Expand(new Vector3(10, 0, 10));
                fit = new MapPose(_bounds.center, yaw, RoomPitch, MapPose.DistanceToFrame(b, yaw, RoomPitch, Fov, aspect, .9f), Fov);
            }
            int w = Even(width), h = Even(height), bw = Mathf.Min(Even(w * 1.25f), 1600), bh = Even(bw * (float)h / w);
            var frame = new MapFrame
            {
                Pose = fit, Width = w, Height = h, BaseWidth = bw, BaseHeight = bh, Overscan = 1,
                Extent = Mathf.Max(_bounds.size.x, _bounds.size.z),
                Corner = 8 * scale, Ring = 1.5f * scale, RingStrength = 1, Vignette = .25f
            };
            var actors = GameHost.Instance?.View.Actors();
            _destinationCount = GameHost.Instance?.Game?.ReadMapDestinations(_destinations) ?? 0;
            Mark(actors is { Count: > 0 } seen ? seen : GameStateView.ActorFrameList.Empty, frame, Settings, scale, 1f, still: true);
            var texture = _renderer.DrawStill(frame);
            _stillSize = (w, h); // once per size, made or not (the menu's own open asks again, with its retries)
            return texture;
        }

        /// <summary>
        /// Lane B111 (pause-info): the pixel size the Esc menu's rail shows its still at (<see cref="PauseView.StillSize"/> is
        /// behind it); null, or (0, 0), when that is not known.
        /// </summary>
        internal static Func<(int Width, int Height)>? StillSize;

        /// <summary>
        /// Lane B111 (pause-info): the UI scale the Esc menu's rail shows its still at (screen pixels per panel unit), for
        /// <see cref="KeepStill"/>; 1 when it is not known.
        /// </summary>
        internal static Func<float>? StillScale;

        /// <summary>Lane B129 review: the Esc rail's layout revision while shut (its lines were laid out anew): the still
        /// kept is measured again when it changes.</summary>
        internal static Func<int>? StillLayout;

        /// <summary>
        /// Lane B111/B129 (pause-info): pre-allocates and warms the Esc menu's still off the open frame — once per room
        /// (after film probes finish and two frames after room load) and once after any window-size or UI-scale change
        /// (waiting <see cref="StillChecks"/> frames so <see cref="UI.PauseInfoView.SyncClosedLayout"/> and Yoga finish
        /// laying out the rail first). While the room, window and scale are unchanged, this is four compares.
        /// </summary>
        private void KeepStill()
        {
            if (!_roomReady || StillSize == null || BugReports.MapReadPending) return;
            if (_renderer != null && _renderer.FilmProbesPending) return;
            int width = Screen.width, height = Screen.height;
            float scale = StillScale?.Invoke() ?? 1f;
            int layout = StillLayout?.Invoke() ?? 0;
            bool layoutChanged = width != _stillWindowWidth || height != _stillWindowHeight || Mathf.Abs(scale - _stillScale) >= 1e-4f
                || layout != _stillLayout;
            bool roomChanged = _stillLevel != _level || _stillMap != _map;
            if (layoutChanged)
            {
                _stillWindowWidth = width; _stillWindowHeight = height; _stillScale = scale; _stillLayout = layout;
                _stillFits = false;
                _stillChecks = StillChecks;
            }
            else if (_stillChecks == 0)
            {
                if (_stillFits && !roomChanged) return;
                _stillChecks = 1;
            }
            if (Time.frameCount < _roomReadyAt + 2) return;
            if (_stillChecks > 1) { _stillChecks--; return; }
            var size = StillSize();
            if (size.Width < 8 || size.Height < 8) return; // the rail is not laid out yet: asked again next frame
            if (size != _stillSize || roomChanged)
            {
                if (DrawStill(size.Width, size.Height, scale) == null) return; // the room's map is not in yet
                _stillLevel = _level; _stillMap = _map;
                Debug.Log($"ffx map: the Esc menu's still kept at {size.Width}x{size.Height} ({_level})");
            }
            _stillChecks = 0;
            _stillFits = true;
        }

        // ---- the cameras ----------------------------------------------------------------------------------------------

        private bool FindPlayer(IReadOnlyList<GameStateView.ActorFrame> actors)
        {
            for (int i = 0; i < actors.Count; i++)
                if (actors[i].Actor.Player) { _player = actors[i].Root.Origin; return _hasPlayer = true; }
            return _hasPlayer = false;
        }

        private MapPose MiniPose(float dt)
        {
            float heading = 0;
            if (Settings.HeadingUp)
            {
                var camera = StateView3D.ClassicCamera;
                heading = camera != null ? MapPose.Heading(camera.transform.forward, _yaw) : _yaw;
            }
            _yaw = _snap ? heading : Mathf.SmoothDampAngle(_yaw, heading, ref _yawVelocity, .14f, 2000, dt);
            if (_snap) _yawVelocity = 0;
            _snap = false;
            float radius = Mathf.Clamp(Mathf.Max(_bounds.size.x, _bounds.size.z) * .5f, 48, 165);
            return new MapPose(_player, _yaw, MiniPitch, MapPose.DistanceForRadius(radius, Fov), Fov);
        }

        /// <summary>The room framed in the part of the panel that the title (above) and the legend (below) leave free.</summary>
        private MapPose RoomPose(float width, float height)
        {
            float yaw = _openYaw + _userYaw, aspect = width / height;
            float side = 2 * FreeSide / width, top = 2 * FreeTop / height, bottom = 2 * FreeBottom / height;
            MapPose fit;
            if (_outline.Length >= 3)
                fit = MapPose.FrameRoom(_walk!.Hull, _outline, _bounds.center, yaw, _userPitch, Fov, aspect, new Rect(-1 + side, -1 + bottom, 2 - 2 * side, 2 - top - bottom));
            else
            {
                var b = _bounds;
                b.Expand(new Vector3(10, 0, 10));
                fit = new MapPose(_bounds.center, yaw, _userPitch, MapPose.DistanceToFrame(b, yaw, _userPitch, Fov, aspect, .86f), Fov);
            }
            fit.Target += _pan;
            fit.Distance *= _zoom;
            return fit;
        }

        // ---- input and the pause --------------------------------------------------------------------------------------

        private void ReadInput(GameHost host, bool available, bool menu, float dt)
        {
            if (BugReports.Active) { if (_dev != null) _dev.Dragging = false; _clickOpen = _clickClose = _outsidePress = false; return; } // lane B183: the bug report box owns all input while open
            var k = Keyboard.current;
            var pad = Gamepad.current;
            bool focused = host.Focused; // a key pressed in the window counts as focus (GameHost)
            bool toggle = _state.HoldsGame
                ? focused && !FfxuKeys.TextFieldFocused() && (FfxuKeys.Pressed(k, FfxuAction.RoomMap) || pad != null && pad.rightStickButton.wasPressedThisFrame)
                : FfxuKeys.PressedFree(host, k, FfxuAction.RoomMap) || FfxuKeys.PadPressedFree(host, pad, FfxuKeys.PadRightStick);
            bool back = focused && !FfxuKeys.TextFieldFocused() && (k != null && (k.escapeKey.wasPressedThisFrame || k.backspaceKey.wasPressedThisFrame || k.xKey.wasPressedThisFrame)
                || pad != null && (pad.buttonEast.wasPressedThisFrame || pad.startButton.wasPressedThisFrame)
                || UI.PcMenuRouting.MouseBack);
            _menuShown = menu;
            bool clickOpen = _clickOpen, clickClose = _clickClose || OutsideClick(Mouse.current, focused);
            _clickOpen = _clickClose = false;
            bool consumed = false;
            if (_state.Current == MapOpenState.Phase.Open && BuildFlavor.IsDev && available && !menu && !toggle && !clickClose)
                consumed = DeveloperInput(host, k, pad, focused && !FfxuKeys.TextFieldFocused(), dt, ref back);
            Decide(menu, available, toggle || clickOpen && !_state.HoldsGame, back || clickClose);
            if (!_state.HoldsGame && _dev?.Motion.Active == true) ResetDrawer();
            // the player's keys, mouse and pad go to the room map, not to the game, until the closing keys are let go
            bool held = k != null && (FfxuKeys.Held(k, FfxuAction.RoomMap) || k.escapeKey.isPressed || k.backspaceKey.isPressed || k.xKey.isPressed)
                || pad != null && (pad.buttonEast.isPressed || pad.startButton.isPressed || pad.rightStickButton.isPressed);
            _holding = !_state.Active && _captured && held;
            bool capture = _state.Active || _holding;
            if (capture != _captured) { _captured = capture; host.Capture(this, capture); }
            // lane B597: the arrows move the caret of a mod's text field, not the map under it
            if (_state.Current != MapOpenState.Phase.Open || !focused || consumed || ModKeys.TextInputFocused) return;

            var mouse = Mouse.current;
            float turn = 0, tilt = 0, zoom = 0;
            Vector2 slide = default;
            if (mouse != null)
            {
                var d = mouse.delta.ReadValue();
                if (mouse.leftButton.isPressed) { turn += d.x * .28f; tilt -= d.y * .22f; }
                else if (mouse.rightButton.isPressed || mouse.middleButton.isPressed) slide -= d;
                float wheel = mouse.scroll.ReadValue().y;
                if (wheel != 0) zoom -= Mathf.Sign(wheel);
            }
            if (pad != null)
            {
                var r = pad.rightStick.ReadValue();
                var l = pad.leftStick.ReadValue();
                turn += r.x * 150 * dt; tilt -= r.y * 90 * dt;
                slide += l * (900 * dt);
                zoom += (pad.leftTrigger.ReadValue() - pad.rightTrigger.ReadValue()) * 4 * dt;
            }
            if (k != null && _dev?.Motion.HoldsGame != true)
            {
                turn += ((k.rightArrowKey.isPressed ? 1 : 0) - (k.leftArrowKey.isPressed ? 1 : 0)) * 120 * dt;
                tilt += ((k.upArrowKey.isPressed ? 1 : 0) - (k.downArrowKey.isPressed ? 1 : 0)) * 70 * dt;
            }
            var touch = Touchscreen.current;
            if (touch != null)
            {
                var a = touch.touches[0];
                var b = touch.touches[1];
                if (a.press.isPressed && b.press.isPressed)
                {
                    float spread = (a.position.ReadValue() - b.position.ReadValue()).magnitude;
                    if (_pinch > 1 && spread > 1) _zoomTarget *= _pinch / spread;
                    _pinch = spread;
                    slide -= (a.delta.ReadValue() + b.delta.ReadValue()) * .5f;
                }
                else
                {
                    _pinch = 0;
                    if (a.press.isPressed) { var d = a.delta.ReadValue(); turn += d.x * .28f; tilt -= d.y * .22f; }
                }
            }
            _userYaw += turn;
            _userPitch = Mathf.Clamp(_userPitch + tilt, 24, 88);
            if (zoom != 0) _zoomTarget *= Mathf.Pow(1.16f, zoom);
            _zoomTarget = Mathf.Clamp(_zoomTarget, .16f, 1.35f);
            _zoom = Mathf.Lerp(_zoomTarget, _zoom, Mathf.Exp(-dt * 14));
            if (slide != default) Slide(slide);
        }

        /// <summary>
        /// One frame's open-or-close rule: an FFXU menu or a frame without the map shuts it at once; else
        /// <paramref name="open"/> (the map key, the pad's stick button, a click on the minimap) opens it and, while it is
        /// up, closes it, as <paramref name="close"/> (Esc, Back, the Close button, a click outside the panel) does.
        /// </summary>
        internal void Decide(bool menu, bool available, bool open, bool close)
        {
            if (menu || !available) { if (_state.Active) _state.Reset(); }
            else if (_state.HoldsGame && (open || close)) _state.Close();
            else if (!_state.HoldsGame && open) _state.Open();
        }

        private void OnMinimapPointerDown(PointerDownEvent e)
        {
            if (e.button != 0 || !MinimapClickable) return;
            GameInput.WithholdMouseButton(0); // the press is the map's: the game and click-to-move never see it
            ClickMinimap();
            e.StopPropagation();
        }

        /// <summary>The minimap and its name take clicks only while they can open the map; else clicks go through them.</summary>
        private void SyncPicking(bool on)
        {
            if (_pickable == on || _corner == null || _pill == null) return;
            _pickable = on;
            _corner.pickingMode = _pill.pickingMode = on ? PickingMode.Position : PickingMode.Ignore;
        }
        private bool _pickable;

        /// <summary>
        /// For the game's mouse poll (which runs before the UI's events): a left press at this screen point (Input
        /// System coordinates, y up) is the minimap's, so the game must not see it.
        /// </summary>
        internal static bool ClaimsPress(Vector2 screenPos)
        {
            var me = Instance;
            if (me == null || !me._pickable || me._root?.panel is not { } panel) return false;
            var at = RuntimePanelUtils.ScreenToPanel(panel, new Vector2(screenPos.x, Screen.height - screenPos.y));
            return InCircle(me._corner!.worldBound, at)
                || me._caption!.resolvedStyle.display != DisplayStyle.None && me._pill!.worldBound.Contains(at);
        }

        /// <summary>
        /// Whether <paramref name="at"/> lies in the circle inscribed in <paramref name="square"/> (both in one space).
        /// The minimap's picture is that circle, drawn in its square's bounds with its ring inside the edge. A square
        /// never laid out, or hidden, takes nothing.
        /// </summary>
        internal static bool InCircle(Rect square, Vector2 at)
        {
            float radius = Mathf.Min(square.width, square.height) * .5f;
            if (radius <= 0) return false;
            return (at - square.center).sqrMagnitude <= radius * radius;
        }

        /// <summary>The minimap or its name was clicked: the room map opens on the next frame's input.</summary>
        internal void ClickMinimap() { if (MinimapClickable) _clickOpen = true; }

        /// <summary>The open room map's Close button was clicked.</summary>
        internal void ClickClose() { if (_state.HoldsGame) _clickClose = true; }

        /// <summary>
        /// The minimap at rest takes clicks: shown, the map closed, no menu, the player in control (<c>_available</c>, as
        /// <see cref="Decide"/> asks) and the input free (<see cref="FfxuKeys.HotkeysFree(GameHost)"/>, the map key's own
        /// rule: no other screen owns the input, no text field has the keys, the window is focused). Hidden, fading out,
        /// growing or spoken for, it lets them through.
        /// </summary>
        internal bool MinimapClickable => _shown > .5f && _state.Current == MapOpenState.Phase.Closed && !_menuShown && _available && _inputFree;
        private bool _menuShown, _inputFree;

        /// <summary>
        /// Whether a left press and its release make a click outside the panel: both outside it, and the pointer moved
        /// at most <paramref name="slop"/> (more is a drag, which orbits the map). Points are on the map's root.
        /// </summary>
        internal static bool IsOutsideClick(Rect panel, Vector2 pressAt, Vector2 releaseAt, float slop) =>
            !panel.Contains(pressAt) && !panel.Contains(releaseAt) && (releaseAt - pressAt).sqrMagnitude <= slop * slop;

        /// <summary>A left click on the dimmed room outside the open map's panel (its release this frame).</summary>
        private bool OutsideClick(Mouse? mouse, bool focused)
        {
            if (mouse == null || !focused || _state.Current != MapOpenState.Phase.Open || _root?.panel == null) { _outsidePress = false; return false; }
            if (!mouse.leftButton.wasPressedThisFrame && !mouse.leftButton.wasReleasedThisFrame) return false;
            var p = mouse.position.ReadValue();
            var at = RuntimePanelUtils.ScreenToPanel(_root.panel, new Vector2(p.x, Screen.height - p.y)) - _root.worldBound.position;
            if (mouse.leftButton.wasPressedThisFrame)
            {
                _outsidePress = !_pictureRect.Contains(at);
                _outsidePressAt = at;
            }
            if (!_outsidePress || !mouse.leftButton.wasReleasedThisFrame) return false;
            _outsidePress = false;
            return IsOutsideClick(_pictureRect, _outsidePressAt, at, ClickSlop);
        }

        /// <summary>Slides the room under the panel by a drag of that many pixels (the opposite way: a drag pulls the picture along).</summary>
        internal void Slide(Vector2 slide)
        {
            float perPixel = 2 * _basePose.Distance * Mathf.Tan(Fov * .5f * Mathf.Deg2Rad) / Mathf.Max(Screen.height * .8f, 1);
            var flat = Quaternion.Euler(0, _openYaw + _userYaw, 0);
            _pan += (flat * new Vector3(slide.x, 0, slide.y / Mathf.Sin(_userPitch * Mathf.Deg2Rad))) * perPixel;
            var limit = _bounds.extents;
            _pan = new Vector3(Mathf.Clamp(_pan.x, -limit.x, limit.x), 0, Mathf.Clamp(_pan.z, -limit.z, limit.z));
        }

        /// <summary>The game is held while the room map is up; the Esc menu's pause comes first (one owner at a time).</summary>
        private void Hold(FfxGame game, bool menu)
        {
            bool want = _state.HoldsGame;
            if (!want && !_claim.Mine && !menu) { _claim.Update(false, false, false); return; }
            var host = GameHost.Instance;
            switch (_claim.Update(want, menu, want && game.IsPaused))
            {
                case MapPauseClaim.Action.Pause:
                    bool refused = true;
                    if (host != null)
                    {
                        host.HoldPause(PauseOwner, true, out refused);
                        // lane B520 item 1: GameHost took a refused hold back itself, so the map asks again next time
                    }
                    if (refused && !_pauseRefused)
                    {
                        _pauseRefused = true;
                        Debug.LogWarning($"ffx: map: the game did not take the pause ({game.LastError})");
                    }
                    break;
                case MapPauseClaim.Action.Resume: host?.HoldPause(PauseOwner, false); break;
            }
        }

        // ---- the markers ----------------------------------------------------------------------------------------------

        /// <summary>The game's own markers: the room's exits, its forced passages (lane B579), active story destinations, and the snapshot's actors.</summary>
        private sealed class GameMarkers : IMapMarkerSource
        {
            public MapData? Data;
            public string?[] ExitNames = Array.Empty<string?>();
            /// <summary>Lane B579: the room's one-way arrows, worked out once per room (<see cref="MapView.ApplyForcedLines"/>).</summary>
            public MapForcedLine[] Forced = Array.Empty<MapForcedLine>();
            public IReadOnlyList<GameStateView.ActorFrame>? Actors;
            public FfxGame.MapDestination[]? Destinations;
            public int DestinationCount;
            /// <summary>Off: only the player.</summary>
            public bool All;
            public Vector3? Placement;

            public void Collect(MapMarkerList markers)
            {
                if (All && Data != null)
                    for (int i = 0; i < Data.Exits.Length; i++)
                    {
                        var exit = MapMarker.Of(MarkerKind.Exit, Data.Exits[i].Middle + Vector3.up * 2);
                        exit.Label = i < ExitNames.Length ? ExitNames[i] : null;
                        markers.Add(exit);
                    }
                if (All)
                    for (int i = 0; i < Forced.Length; i++) markers.Add(Forced[i].Marker);
                if (All && Destinations != null)
                    for (int i = 0; i < DestinationCount && i < Destinations.Length; i++)
                    {
                        ref readonly var d = ref Destinations[i];
                        var dest = MapMarker.AtField(MarkerKind.Destination, new Vector3(d.X, d.Y, d.Z));
                        if (d.IsLine)
                        {
                            dest.HasLine = true;
                            dest.LineStart = GameStateView.FieldPoint(new Vector3(d.StartX, d.Y, d.StartZ));
                            dest.LineEnd = GameStateView.FieldPoint(new Vector3(d.EndX, d.Y, d.EndZ));
                        }
                        markers.Add(dest);
                    }
                if (Actors is not { } actors) return;
                for (int i = 0; i < actors.Count; i++)
                {
                    var a = actors[i].Actor;
                    var kind = MapMarkers.Classify(a.Kind, a.Model, a.Player, a.Motion);
                    if (kind == MarkerKind.None || kind != MarkerKind.Player && (!All || !MapMarkers.Present(a))) continue;
                    var marker = MapMarker.Of(kind, kind == MarkerKind.Player && Placement.HasValue ? Placement.Value : actors[i].Root.Origin);
                    if (kind == MarkerKind.Player)
                    {
                        float yaw = a.Yaw;
                        if (actors[i].Previous is { } before) yaw = Mathf.LerpAngle(before.Yaw * Mathf.Rad2Deg, yaw * Mathf.Rad2Deg, actors[i].Alpha) * Mathf.Deg2Rad;
                        marker.Facing = yaw;
                    }
                    markers.Add(marker);
                }
            }
        }

        internal void Mark(IReadOnlyList<GameStateView.ActorFrame> actors, in MapFrame frame, MapSettings settings, float scale, float e, bool still = false)
        {
            var mesh = _renderer!.Markers;
            mesh.Clear();
            Array.Clear(_counts, 0, _counts.Length);
            _list.Clear();
            _own.Placement = still ? null : _placed;
            _own.Data = _data; _own.ExitNames = _exitNames; _own.Actors = actors;
            _own.Forced = _forced;
            _own.Destinations = _destinations; _own.DestinationCount = _destinationCount; _own.All = settings.Markers || still;
            _own.Collect(_list);
            if (settings.Markers)
            {
                var others = MapMarkers.Sources;
                for (int i = 0; i < others.Count; i++) others[i].Collect(_list);
            }
            var projector = new MapProjector(frame.Pose, new Vector2(frame.Width, frame.Height), frame.Extent);
            float size = scale * Mathf.Lerp(1, 1.5f, e), radius = frame.Width * .5f;
            bool round = e <= 0;
            float legend = still ? 0 : Mathf.SmoothStep(0, 1, Mathf.InverseLerp(.78f, 1, e)); // as the room map's frame comes in
            var panel = new Vector2(frame.Width, frame.Height) / scale;
            var head = legend > 0 ? HeadSize() : default;
            // where each one goes on the screen
            bool fogMask = FogMaskingNow;
            bool fogFadeMarkers = fogMask && _renderer.FogAnimating;
            double fogNow = fogFadeMarkers ? Time.realtimeSinceStartupAsDouble : 0.0;
            _playerMarker = -1;
            for (int i = 0; i < _list.Count; i++)
            {
                ref readonly var m = ref _list[i];
                _how[i] = 0;
                if (fogMask && !MapFog.ShowsMarker(true, _fogBitmap, _fogOriginX, _fogOriginZ, _fogCellSize, m))
                    continue;
                if (!projector.Project(m.Position, out var at)) continue;
                float r = MapMarkers.RadiusOf(m) * size * (m.Size > 0 ? m.Size : 1), alpha = m.Colour.a / 255f;
                _spotAt[i] = at;
                if (fogFadeMarkers && !MapFog.AlwaysVisible(m))
                {
                    alpha *= _renderer.SampleFogMarkerAlpha(m.Position, fogNow);
                    if (alpha < .02f) continue;
                }
                byte how = MapMarkers.Drawn;
                if (round)
                {
                    if (!MapMarkers.PlaceInCircle(at, radius, r + size * 7.5f, m.Pinned, out var placed, out float fade, out bool pinned)) continue;
                    // the story destination arrow never fades out on the rim (matches rcbgGuideDrawPlayer)
                    if (m.Icon != MarkerKind.Destination) alpha *= fade;
                    at = placed;
                    if (pinned) how |= MapMarkers.OnRim;
                }
                // lane B602: a waypoint's pin stands with its tip on the spot (on the rim the pointer says where)
                at = MapMarkers.Standing(m, at, r, (how & MapMarkers.OnRim) != 0);
                if (m.Layer != 1 && !MapMarkers.StandsStill(m)) how |= MapMarkers.Thing;
                if (MapMarkers.IsGround(m.Icon)) how |= MapMarkers.Ground;
                if (m.Icon == MarkerKind.Player && _playerMarker < 0) _playerMarker = i;
                int named = (int)MapMarkers.LegendOf(m);
                if (named < _counts.Length) _counts[named]++;
                // under the room map's legend bar only the player is marked: a dot there reads as part of the legend;
                // the same under its title and under the badge and compass, which would be drawn over the marker
                if (legend > 0 && m.Icon != MarkerKind.Player && UnderChrome(new Rect((at.x - r) / scale, (-at.y - r) / scale, r * 2 / scale, r * 2 / scale), panel, head))
                {
                    alpha *= 1 - legend;
                    if (alpha < .02f) continue;
                }
                _at[i] = at; _radius[i] = r; _extent[i] = r * MapMarkers.ReachOf(m); _alpha[i] = alpha; _how[i] = how;
            }
            // an exit, a save sphere and a chest on one spot sit side by side, clear of the player's arrow; what the player stands on stays under it
            MapMarkers.Spread(_at, _radius, _how, _clear, _list.Count, _playerMarker, size * 1.5f, _extent); // by what each shape covers: the arrow's point, a sphere's ring
            // lane B602: other players close to the player's own arrow are drawn smaller
            if (_playerMarker >= 0 && _how[_playerMarker] != 0)
                for (int i = 0; i < _list.Count; i++)
                {
                    if (_how[i] == 0 || (_how[i] & MapMarkers.OnRim) != 0 || !MapMarkers.IsOtherPlayer(_list[i])) continue;
                    float peer = MapMarkers.PeerScale(Vector2.Distance(_at[i], _at[_playerMarker]), _extent[i], _extent[_playerMarker], size);
                    _radius[i] *= peer; _extent[i] *= peer;
                }
            // and the rings of mods' pings under everything, once every arrow has the size it is drawn with (lane B617)
            float pingPhase = MapMarkers.PingPhase(Time.unscaledTimeAsDouble);
            for (int i = 0; i < _list.Count; i++)
            {
                ref readonly var m = ref _list[i];
                if (_how[i] != 0 && m.Icon == MarkerKind.Mod && m.Pulses)
                    MapMarkers.AddPingRing(mesh, _at[i], RingOf(i), m.Colour, _alpha[i], pingPhase);
            }
            for (int order = 0; order < MapMarkers.Orders; order++)
                for (int i = 0; i < _list.Count; i++)
                {
                    ref readonly var m = ref _list[i];
                    if (_how[i] == 0 || MapMarkers.OrderOf(m) != order) continue;
                    var at = _at[i];
                    float r = _radius[i];
                    var colour = m.Colour;
                    colour.a = (byte)(255 * _alpha[i]);
                    var up = Vector2.up;
                    if ((_how[i] & MapMarkers.OnRim) != 0)
                    {
                        var outward = at.normalized;
                        if (m.Icon == MarkerKind.Destination)
                        {
                            // the destination arrow itself points outward from the rim toward the objective
                            up = outward;
                        }
                        else
                        {
                            // on the rim: a small pointer towards it, then the marker
                            // the pointer says which way: larger than a dot's detail, and never faded with its marker
                            mesh.Add(at + outward * (r + size * 2.6f), outward, MapMarkers.PointerShape, size * 3.3f, m.Colour);
                            r *= MapMarkers.RimScale;
                        }
                    }
                    else if (m.Icon == MarkerKind.Destination)
                    {
                        if (projector.Project(_player, out var pAt))
                        {
                            Vector2 la = default, lb = default;
                            bool gotLine = m.HasLine && projector.Project(m.LineStart, out la) && projector.Project(m.LineEnd, out lb);
                            up = MapMarkers.DestinationDirection(pAt, at, la, lb, gotLine, radius);
                        }
                    }
                    if (!float.IsNaN(m.Facing) && MapMarkers.TryHeading(projector, m.Position, _spotAt[i], m.Facing, out var ahead))
                    {
                        if (MapMarkers.Turns(m)) up = ahead;
                        else if ((_how[i] & MapMarkers.OnRim) == 0) // lane B602: an upright icon's heading, a small pointer beside it
                            mesh.Add(at + ahead * (_extent[i] + size * 1.6f), ahead, MapMarkers.PointerShape, size * 2.6f, colour);
                    }
                    if (m.Icon == MarkerKind.Player && !still && _dev is { Dragging: true })
                    {
                        // Leave a faint origin while its lifted twin follows the target.
                        colour.a = (byte)(colour.a * .32f);
                        _ghost.style.rotate = new Rotate(new Angle(Mathf.Atan2(up.x, up.y) * Mathf.Rad2Deg, AngleUnit.Degree));
                    }
                    if (m.Icon == MarkerKind.Ping || m.Icon == MarkerKind.Destination || m.Icon == MarkerKind.Player && e > 0)
                    {
                        // a ring that spreads from it: a ping or story destination always, the player in the room map ("you are here")
                        var ring = colour;
                        if (m.Icon == MarkerKind.Player) ring.a = (byte)(ring.a * Mathf.Clamp01(e * 2 - 1));
                        float pulseRate = m.Icon == MarkerKind.Destination ? 1.1f : .7f;
                        float pulseRadius = m.Icon == MarkerKind.Destination ? r * 1.75f : MapMarkers.Radius(MarkerKind.Player) * size * 1.7f;
                        float phase = still && m.Icon == MarkerKind.Destination ? .35f : Mathf.Repeat(Time.unscaledTime * pulseRate, 1);
                        mesh.Add(at, Vector2.up, MapMarkers.PulseShape, pulseRadius, ring, 0, phase);
                    }
                    // lane B602: the player's own arrow is drawn last (layer 4) on a dark halo, so it reads over another player's
                    if (m.Icon == MarkerKind.Player) mesh.Add(at, up, MapMarkers.ShapeOf(m), r + size, new Color32(4, 15, 20, colour.a));
                    mesh.Add(at, up, MapMarkers.ShapeOf(m), r, colour, MapMarkers.Variant(MapMarkers.LookOf(m)));
                }
            SyncLegendItems();
        }

        /// <summary>The ring of ping <paramref name="ping"/>: large enough for the largest of the players' arrows that
        /// lie over it, our own or another's. Whoever pings stands on their ping, so on every other map it is their
        /// arrow that covers it.</summary>
        private float RingOf(int ping)
        {
            float Drawn(int i) => (_how[i] & MapMarkers.OnRim) != 0 ? MapMarkers.RimScale : 1;
            float dot = _radius[ping] * Drawn(ping), ring = MapMarkers.PingRing(dot);
            for (int i = 0; i < _list.Count; i++)
                if (_how[i] != 0 && (i == _playerMarker || MapMarkers.IsOtherPlayer(_list[i])))
                    ring = Mathf.Max(ring, MapMarkers.PingRing(dot, Vector2.Distance(_at[ping], _at[i]), _extent[i] * Drawn(i)));
            return ring;
        }

        private void SyncLegendItems()
        {
            for (int i = 0; i < LegendKinds.Length; i++)
            {
                if (LegendAlways[i] || _legendItems[i] is not { } item) continue;
                int kind = (int)LegendKinds[i];
                var want = kind < _counts.Length && _counts[kind] > 0 ? DisplayStyle.Flex : DisplayStyle.None;
                if (item.style.display.value != want) item.style.display = want;
            }
            _foot?.Fit();
        }

        // ---- the UI ---------------------------------------------------------------------------------------------------

        private bool BuildUi()
        {
            if (_root != null) return _root.panel != null;
            var ui = UI.Ui.Instance;
            if (ui == null || !ui.TryGetComponent<UIDocument>(out var document) || document.rootVisualElement == null) return false;
            var parent = document.rootVisualElement;
            _root = new VisualElement { name = "map", pickingMode = PickingMode.Ignore };
            _root.AddToClassList("map-root");
            var sheet = Resources.Load<StyleSheet>("ffxu-map");
            if (sheet != null) _root.styleSheets.Add(sheet);
            parent.Insert(0, _root); // behind every game screen: messages, menus and the pause dimmer cover the map

            _dim = Element(_root, "map-dim");
            // the minimap's square is its own kind of element: a click in a corner beside its circle goes on to the room
            _corner = new MinimapTarget();
            _corner.AddToClassList("map-corner");
            _root.Add(_corner);
            _corner.style.position = Position.Absolute;
            _corner.style.right = Margin; _corner.style.top = Margin;
            _picture = new Picture();
            _picture.AddToClassList("map-picture");
            _root.Add(_picture);
            _caption = Element(_root, "map-caption");
            _pill = Element(_caption, "map-caption-pill");
            // owner 2026-12-15: a left click on the minimap or its name opens the room map (they take clicks only while
            // the minimap is up at rest: see SyncPicking); the press never reaches the game or click-to-move
            _corner.RegisterCallback<PointerDownEvent>(OnMinimapPointerDown);
            _pill.RegisterCallback<PointerDownEvent>(OnMinimapPointerDown);
            Text(_pill, "map-key", "M");
            _captionText = Text(_pill, "map-caption-text", "");

            _chrome = Element(_root, "map-chrome");
            _head = Element(_chrome, "map-head");
            Text(_head, "map-kicker", "ROOM MAP");
            var titleRow = Element(_head, "map-title-row");
            _title = Text(titleRow, "map-title", "");
            _roomId = Text(titleRow, "map-room-id", "");
            _roomId.style.display = DisplayStyle.None;
            Text(_chrome, "map-badge", "GAME HELD");
            var compass = _compass = Element(_chrome, "map-compass");
            _needle = new Needle();
            _needle.AddToClassList("map-needle");
            compass.Add(_needle);
            Text(compass, "map-compass-text", "MINIMAP UP");
            _pins = Element(_chrome, "map-pins");
            _pins.style.position = Position.Absolute;
            _pins.style.left = _pins.style.top = _pins.style.right = _pins.style.bottom = 0;
            for (int i = 0; i < MaxLabels; i++)
            {
                _stems[i] = Element(_pins, "map-stem");
                _labels[i] = Text(_pins, "map-exit", "");
                _labelAt[i] = _stemAt[i] = new Rect(float.NaN, float.NaN, 0, 0);
                Visible(_stems[i], false); Visible(_labels[i], false);
            }
            var you = Element(_pins, "map-pin");
            _you = Text(you, "map-you", "YOU");
            var foot = Element(_chrome, "map-foot");
            var legend = Element(foot, "map-row");
            _renderer ??= new MapRenderer();
            _icons = _renderer.DrawIcons(LegendKinds, 48);
            for (int i = 0; i < LegendKinds.Length; i++)
            {
                _legendItems[i] = MapFoot.Item(legend, LegendNames[i], LegendAlways[i]);
                LegendIcon(_legendItems[i]!, i);
                if (LegendKinds[i] == MarkerKind.OtherPlayer) LegendIcon(_legendItems[i]!, LegendKinds.Length); // and the ring of one without a heading
            }
            if (BuildFlavor.IsDev) Text(_chrome, "map-dev-key", "~  /  Y    Tools");
            var hints = Element(foot, "map-row");
            Hint(hints, "Drag", "Orbit"); Hint(hints, "Wheel", "Zoom"); Hint(hints, "Right-drag", "Pan");
            // the last hint is a button: M (or Esc) closes the map, and so does a click on it
            _closeButton = new Button(ClickClose) { name = "map-close", focusable = false };
            _closeButton.AddToClassList("map-close");
            Text(_closeButton, "map-key", "M");
            Text(_closeButton, "map-hint", "Close");
            _closeButton.RegisterCallback<PointerDownEvent>(e => { if (e.button == 0) GameInput.WithholdMouseButton(0); }, TrickleDown.TrickleDown);
            hints.Add(_closeButton);
            _foot = new MapFoot(foot, legend, hints);
            _pickable = true; SyncPicking(false);
            Show(0, 0, Settings, false);
            return true;
        }

        /// <summary>The icon atlas's cells: one a legend kind, and the ring of another player without a heading.</summary>
        internal static int LegendCells => LegendKinds.Length + 1;

        /// <summary>Cell <paramref name="cell"/> of the icon atlas, before the item's text.</summary>
        private void LegendIcon(VisualElement item, int cell)
        {
            var icon = new Image { uv = new Rect((float)cell / LegendCells, 0, 1f / LegendCells, 1), pickingMode = PickingMode.Ignore };
            LivePicture.Show(icon, _icons); // lane B471: through the one door
            icon.AddToClassList("map-icon");
            item.Insert(item.childCount - 1, icon);
        }

        private static VisualElement Element(VisualElement parent, string style)
        {
            var e = new VisualElement { pickingMode = PickingMode.Ignore };
            e.AddToClassList(style);
            parent.Add(e);
            return e;
        }

        private static Label Text(VisualElement parent, string style, string text)
        {
            var label = new Label(text) { enableRichText = false, pickingMode = PickingMode.Ignore };
            label.AddToClassList(style);
            parent.Add(label);
            return label;
        }

        private static void Hint(VisualElement parent, string key, string what)
        {
            Text(parent, "map-key", key);
            Text(parent, "map-hint", what);
        }

        /// <summary>The room map's frame, title, legend and the exits' names, placed over the picture.</summary>
        private void Chrome(Rect room, float e, float scale, float yaw)
        {
            if (e <= 0 || _chrome == null) return;
            // the compass: its bright end is the minimap's up, wherever the room map was turned or dragged to
            float up = Mathf.DeltaAngle(yaw, _yaw);
            if (float.IsNaN(_needleAngle) || Mathf.Abs(Mathf.DeltaAngle(up, _needleAngle)) > .1f)
            {
                _needleAngle = up;
                _needle!.style.rotate = new Rotate(new Angle(up, AngleUnit.Degree));
            }
            if (room != _chromeRect)
            {
                _chromeRect = room;
                var style = _chrome.style;
                style.left = room.x; style.top = room.y; style.width = room.width; style.height = room.height;
                // Keep the title block (place name + optional room number pill) clear of the top-right badge & compass.
                if (_head != null) _head.style.maxWidth = HeadMaxWidth(room.width);
            }
            if (e < .9f) { _chromeKey = 0; return; }
            // what a label and its line must not touch: the player's arrow, its tag, the markers, and what was placed before
            int taken = 0;
            bool player = _playerMarker >= 0 && _how[_playerMarker] != 0;
            var me = player ? new Vector2(_at[_playerMarker].x, -_at[_playerMarker].y) / scale : default;
            Rect arrow = default, group = default, tag = default;
            // the labels and the player's tag may use the panel between the title and the legend
            var free = Rect.MinMaxRect(-room.width * .5f + 14, -room.height * .5f + 84, room.width * .5f - 14, room.height * .5f - 52);
            // the markers first (the first two places are the arrow's and its tag's)
            taken = 2;
            for (int i = 0; i < _list.Count && taken < MarkerMesh.Capacity; i++)
                if (i != _playerMarker && _how[i] != 0) _taken[taken++] = Spot(i, scale);
            if (taken >= _taken.Length - MaxLabels * 2) taken = _taken.Length - MaxLabels * 2 - 1;
            // the compass, in the panel's top right corner under the badge: the tag and the labels keep off it too
            _taken[taken++] = CompassBox(room.size);
            int side = 0;
            if (player)
            {
                float r = _extent[_playerMarker] / scale;
                arrow = new Rect(me.x - r, me.y - r, r * 2, r * 2);
                // the tag hangs under the arrow; over it or beside it when a marker or the legend is in the way; not shown with no room
                side = _tagSide = MapLabels.TagSide(TagBox(me, 1), TagBox(me, -1), TagBox(me, 2), TagBox(me, -2), _taken, 2, taken, free, _tagSide);
                tag = side != 0 ? TagBox(me, side) : arrow;
                group = MapLabels.Union(arrow, tag);
            }
            // the compass steps back while the player's arrow is under it (the room slid there): the arrow is the one thing always shown
            Fade(_compass!, ref _compassShown, player && arrow.Overlaps(CompassBox(room.size)) ? .22f : 1);
            _taken[0] = arrow; _taken[1] = tag;
            // nothing moved since the labels were placed (the room map at rest): they, their lines and the tag stay
            int key = taken * 397 ^ room.GetHashCode() ^ side * 7919;
            for (int i = 0; i < taken; i++) key = key * 31 + _taken[i].GetHashCode();
            for (int i = 0, n = 0; i < _list.Count && n < MaxLabels; i++)
            {
                if (_list[i].Label is not { } text) continue;
                key = key * 31 + System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(text) + _labels[n].resolvedStyle.width.GetHashCode() * 17 + _how[i];
                n++;
            }
            if (key == _chromeKey) return;
            _chromeKey = key;
            int used = 0;
            for (int i = 0; i < _list.Count && used < MaxLabels; i++)
            {
                ref readonly var m = ref _list[i];
                if (m.Label == null) continue;
                var label = _labels[used];
                if (!ReferenceEquals(_labelText[used], m.Label)) label.text = _labelText[used] = m.Label;
                var spot = Spot(i, scale);
                // a marker anywhere on the panel above the legend is named; the name itself stays between the title and the legend
                bool seen = _how[i] != 0 && Mathf.Abs(spot.center.x) < room.width * .5f - 8 && spot.center.y > -room.height * .5f + 8 && spot.yMax < room.height * .5f - LegendBar;
                // an exit the player stands on, or one under the player's tag, is named beside the arrow and tag, not through them
                var own = player && (spot.Overlaps(arrow) || spot.Overlaps(tag)) ? MapLabels.Union(group, spot) : spot;
                var placed = default(MapLabels.Placed);
                if (seen)
                {
                    var size = new Vector2(label.resolvedStyle.width, label.resolvedStyle.height);
                    if (float.IsNaN(size.x) || size.x <= 0) size = new Vector2(m.Label.Length * 8.2f + 20, 25);
                    placed = MapLabels.Place(own, size, _taken, taken, free, NearLift, FarLift);
                    // no free place: no name, rather than one over the arrow, a marker or the compass
                    seen = placed.Fits;
                }
                if (seen)
                {
                    // the next label keeps a gap from this one: two that touch read as one block
                    if (taken + 2 <= _taken.Length) { _taken[taken++] = MapLabels.Grown(placed.Label, LabelGap); _taken[taken++] = placed.Leader; }
                    Move(label, ref _labelAt[used], new Rect(placed.Label.position, Vector2.zero));
                    // the line stops a little short of the marker
                    var line = placed.Leader;
                    if (line.width > line.height) { line.xMin += line.xMin >= own.xMax - .01f ? 2 : 0; line.xMax -= line.xMax <= own.xMin + .01f ? 2 : 0; }
                    else { line.yMin += line.yMin >= own.yMax - .01f ? 2 : 0; line.yMax -= line.yMax <= own.yMin + .01f ? 2 : 0; }
                    Move(_stems[used], ref _stemAt[used], line);
                }
                Visible(label, seen); Visible(_stems[used], seen);
                used++;
            }
            for (int i = used; i < MaxLabels && _labels[i].style.visibility.value != Visibility.Hidden; i++) { Visible(_labels[i], false); Visible(_stems[i], false); }
            if (side != 0 && side != _tagShown)
            {
                _tagShown = side;
                var you = _you!.style;
                you.top = side == 1 ? TagDrop : side == -1 ? -TagDrop - TagHeight : -TagHeight * .5f;
                you.left = side == 2 ? TagDrop + 2 : new StyleLength(StyleKeyword.Auto);
                you.right = side == -2 ? TagDrop + 2 : new StyleLength(StyleKeyword.Auto);
            }
            Pin(_you!.parent, player && side != 0, me);
        }

        /// <summary>The legend bar's height; the tag's distance from the arrow's middle, its height and half its width (UI units).</summary>
        private const float LegendBar = 46, TagDrop = 17, TagHeight = 16, TagHalf = 22;

        /// <summary>How far one exit's name stays from the next (UI units).</summary>
        private const float LabelGap = 6;

        // The room map's fixed parts, in UI units from the panel's centre, y down (they follow ffxu-map.uss).

        /// <summary>The compass and its caption on their backing, under the badge in the top right corner.</summary>
        public static Rect CompassBox(Vector2 panel) => new Rect(panel.x * .5f - 22 - 96, -panel.y * .5f + 52, 96, 70);

        /// <summary>The badge and the compass together.</summary>
        public static Rect CornerBox(Vector2 panel) => Rect.MinMaxRect(panel.x * .5f - 28 - 110, -panel.y * .5f + 22, panel.x * .5f - 20, -panel.y * .5f + 124);

        /// <summary>Maximum width of the title block so a long place name + room number stays clear of the top-right badge.</summary>
        internal static float HeadMaxWidth(float roomWidth) => Mathf.Max(120f, roomWidth - 172f);

        /// <summary>The kicker and the title, as large as they were laid out (<paramref name="head"/>).</summary>
        public static Rect HeadBox(Vector2 panel, Vector2 head) => new Rect(-panel.x * .5f + 16, -panel.y * .5f + 12, head.x + 4, head.y + 4);

        /// <summary>Whether a marker's square lies under the legend bar, the title, the badge or the compass.</summary>
        public static bool UnderChrome(Rect spot, Vector2 panel, Vector2 head) =>
            spot.yMax > panel.y * .5f - LegendBar || spot.Overlaps(HeadBox(panel, head)) || spot.Overlaps(CornerBox(panel));

        /// <summary>The title block's size; an estimate from its text before its first layout.</summary>
        private Vector2 HeadSize()
        {
            float w = _head!.resolvedStyle.width, h = _head.resolvedStyle.height;
            return float.IsNaN(w) || w <= 0 || float.IsNaN(h) || h <= 0
                ? new Vector2(Mathf.Max(90, _title!.text.Length * 16 + (_roomIdVisible ? 130 : 0)), 56)
                : new Vector2(w, h);
        }

        /// <summary>The "YOU" tag's box on the panel: below (1), above (-1), right (2) or left (-2) of the arrow.</summary>
        private static Rect TagBox(Vector2 me, int side) => side switch
        {
            1 => new Rect(me.x - TagHalf, me.y + TagDrop - 1, TagHalf * 2, TagHeight + 2),
            -1 => new Rect(me.x - TagHalf, me.y - TagDrop - TagHeight - 1, TagHalf * 2, TagHeight + 2),
            2 => new Rect(me.x + TagDrop + 1, me.y - TagHeight * .5f - 1, TagHalf * 2, TagHeight + 2),
            _ => new Rect(me.x - TagDrop - 1 - TagHalf * 2, me.y - TagHeight * .5f - 1, TagHalf * 2, TagHeight + 2)
        };

        /// <summary>A marker's square on the panel, as far as its shape reaches: UI units from the picture's centre, y down.</summary>
        private Rect Spot(int index, float scale)
        {
            float r = _extent[index] / scale + 1;
            return new Rect(_at[index].x / scale - r, -_at[index].y / scale - r, r * 2, r * 2);
        }

        private static void Visible(VisualElement element, bool on)
        {
            var want = on ? Visibility.Visible : Visibility.Hidden;
            if (element.style.visibility.value != want || element.style.visibility.keyword == StyleKeyword.Null) element.style.visibility = want;
        }

        /// <summary>Puts an element at a place on the panel (from its centre); a size of zero keeps the element's own.</summary>
        private static void Move(VisualElement element, ref Rect now, Rect to)
        {
            if (Mathf.Abs(now.x - to.x) < .05f && Mathf.Abs(now.y - to.y) < .05f && Mathf.Abs(now.width - to.width) < .05f && Mathf.Abs(now.height - to.height) < .05f) return;
            now = to;
            element.style.translate = new Translate(to.x, to.y);
            if (to.width <= 0) return;
            element.style.width = to.width; element.style.height = to.height;
        }

        private static void Pin(VisualElement pin, bool seen, Vector2 at)
        {
            var display = seen ? DisplayStyle.Flex : DisplayStyle.None;
            if (pin.style.display.value != display) pin.style.display = display;
            if (!seen) return;
            var old = pin.style.translate.value;
            if (Mathf.Abs(old.x.value - at.x) > .05f || Mathf.Abs(old.y.value - at.y) > .05f) pin.style.translate = new Translate(at.x, at.y);
        }

        private void Show(float shown, float e, MapSettings settings, bool menu)
        {
            if (_root == null) return;
            Fade(_picture!, ref _pictureShown, shown * Mathf.Lerp(settings.Opacity, 1, e));
            float dimAlpha = _backdrop != null ? _backdrop.Sync(shown * e, menu) : shown * e * MapBackdrop.FallbackDim;
            Fade(_dim!, ref _dimShown, dimAlpha);
            Fade(_chrome!, ref _chromeShown, shown * Mathf.SmoothStep(0, 1, Mathf.InverseLerp(.78f, 1, e)));
            Fade(_pins!, ref _pinsShown, Mathf.InverseLerp(.9f, 1, e));
            // gone as the panel starts to grow: its edge reaches the caption within a frame
            Fade(_caption!, ref _captionShown, e > 0 || _captionText!.text.Length == 0 ? 0 : shown);
            SyncPicking(MinimapClickable);
            if (shown <= 0 || e > 0) return;
            // the place's name hangs just under the circle (on its edge it covered the markers pinned to the lower rim),
            // centred under it, and a long name is moved in from the screen's edge rather than cut off by it
            float width = _pill!.resolvedStyle.width, all = _root.resolvedStyle.width;
            if (float.IsNaN(all)) return;
            if (float.IsNaN(width) || width <= 0) width = 47 + 6.3f * _captionText.text.Length; // before its first layout
            var place = new Rect(CaptionLeft(_pictureRect.center.x, width, all, Margin), _pictureRect.yMax + 5, width, 0);
            if (place == _captionRect) return;
            _captionRect = place;
            var c = _caption!.style;
            c.left = place.x; c.top = place.y;
        }

        /// <summary>The caption's left edge: centred on <paramref name="centre"/>, kept <paramref name="margin"/> inside a root of that width.</summary>
        public static float CaptionLeft(float centre, float width, float all, float margin) =>
            Mathf.Clamp(centre - width * .5f, margin, Mathf.Max(margin, all - margin - width));

        private static void Fade(VisualElement element, ref float current, float value)
        {
            value = Mathf.Clamp01(value);
            if (current >= 0 && Mathf.Abs(current - value) < .002f && (value > 0 || current == 0)) return;
            if (current < 0 || current <= 0 != value <= 0) element.style.display = value <= 0 ? DisplayStyle.None : DisplayStyle.Flex;
            current = value;
            element.style.opacity = value;
        }

        /// <summary>
        /// The minimap's square. The picture in it is the circle inscribed in the square, so a click in a corner beside
        /// the circle is a click on the room: <see cref="ContainsPoint(Vector2)"/> answers for the circle only, for the
        /// UI's pointer events and for click-to-move's pointer-over-UI test alike (<see cref="ClaimsPress"/> asks the
        /// same circle for the game's mouse poll).
        /// </summary>
        private sealed class MinimapTarget : VisualElement
        {
            public MinimapTarget()
            {
                pickingMode = PickingMode.Ignore; // as every map element, until the minimap can be clicked (SyncPicking)
            }

            /// <summary>UI Toolkit asks with the point in this element's own space (its corner is 0, 0), not the panel's.</summary>
            public override bool ContainsPoint(Vector2 localPoint) => InCircle(new Rect(Vector2.zero, layout.size), localPoint);
        }

        /// <summary>The compass: a ring and a needle whose bright end points up; the element is turned as a whole.</summary>
        private sealed class Needle : VisualElement
        {
            public Needle()
            {
                pickingMode = PickingMode.Ignore;
                generateVisualContent += Draw;
            }

            private static void Draw(MeshGenerationContext context)
            {
                var r = context.visualElement.contentRect;
                float unit = Mathf.Min(r.width, r.height) / 40;
                if (unit <= 0 || float.IsNaN(unit)) return;
                var c = r.center;
                var p = context.painter2D;
                p.lineWidth = 1.5f * unit;
                p.strokeColor = new Color(.52f, .78f, .73f, .75f);
                p.BeginPath(); p.Arc(c, 18 * unit, 0, 360); p.Stroke();
                p.fillColor = new Color(.96f, .97f, .93f, 1);
                p.BeginPath(); p.MoveTo(c + new Vector2(0, -15) * unit); p.LineTo(c + new Vector2(5.5f, 1) * unit); p.LineTo(c + new Vector2(-5.5f, 1) * unit); p.ClosePath(); p.Fill();
                p.fillColor = new Color(.52f, .78f, .73f, .5f);
                p.BeginPath(); p.MoveTo(c + new Vector2(0, 12) * unit); p.LineTo(c + new Vector2(5.5f, 1) * unit); p.LineTo(c + new Vector2(-5.5f, 1) * unit); p.ClosePath(); p.Fill();
            }
        }

        /// <summary>The map's picture: a part of its render texture, drawn as one quad.</summary>
        private sealed class Picture : VisualElement
        {
            private Texture? _texture;
            private Rect _uv = new(0, 0, 1, 1), _rect;

            public Picture()
            {
                pickingMode = PickingMode.Ignore;
                generateVisualContent += Draw;
            }

            public void Set(Texture? texture, Rect uv, Rect rect)
            {
                if (rect != _rect)
                {
                    _rect = rect;
                    style.left = rect.x; style.top = rect.y; style.width = rect.width; style.height = rect.height;
                }
                if (ReferenceEquals(texture, _texture) && uv == _uv) return;
                _texture = texture; _uv = uv;
                LivePicture.Watch(this, texture); // lane B471: through the one door (a freed picture hides it, never white)
                MarkDirtyRepaint();
            }

            private void Draw(MeshGenerationContext context)
            {
                var r = contentRect;
                if (!LivePicture.Live(_texture) || r.width <= 0 || r.height <= 0) return; // lane B471
                var mesh = context.Allocate(4, 6, _texture);
                float u0 = _uv.xMin, u1 = _uv.xMax, v0 = _uv.yMin, v1 = _uv.yMax;
                mesh.SetNextVertex(new Vertex { position = new Vector3(r.xMin, r.yMax, Vertex.nearZ), tint = Color.white, uv = new Vector2(u0, v0) });
                mesh.SetNextVertex(new Vertex { position = new Vector3(r.xMin, r.yMin, Vertex.nearZ), tint = Color.white, uv = new Vector2(u0, v1) });
                mesh.SetNextVertex(new Vertex { position = new Vector3(r.xMax, r.yMin, Vertex.nearZ), tint = Color.white, uv = new Vector2(u1, v1) });
                mesh.SetNextVertex(new Vertex { position = new Vector3(r.xMax, r.yMax, Vertex.nearZ), tint = Color.white, uv = new Vector2(u1, v0) });
                mesh.SetNextIndex(0); mesh.SetNextIndex(1); mesh.SetNextIndex(2);
                mesh.SetNextIndex(2); mesh.SetNextIndex(3); mesh.SetNextIndex(0);
            }
        }

        private void OnDisable() => _backdrop?.Off();

        private void OnDestroy()
        {
            // let go of the map's own hold (another owner's stays)
            GameHost.Instance?.HoldPause(PauseOwner, false);
            if (_captured) GameHost.Instance?.Capture(this, false);
            _root?.RemoveFromHierarchy();
            if (_icons != null) { _icons.Release(); Destroy(_icons); }
            _backdrop?.Dispose();
            _backdrop = null;
            _renderer?.Dispose();
            if (Instance == this) Instance = null;
        }
    }
}
