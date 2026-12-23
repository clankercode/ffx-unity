// FFXU (lane B64, room-graph): full-screen UI Toolkit room graph viewer, opened from the debug launcher.
#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using FFXU.Runtime.UI;
using FFXU.Runtime.UI.Text;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;
using Debug = UnityEngine.Debug;

namespace FFXU.Runtime.DebugTools
{
    /// <summary>
    /// Full-screen debug room graph (<c>~</c> › Room graph, dev builds only): displays all FFX field rooms grouped
    /// into Spira world-map regions and linked by merged script-exit edges (line for two-way, arrow for one-way).
    /// Closed: zero per-frame work. Open: draws via <c>generateVisualContent</c> / <c>Painter2D</c> with pooled
    /// labels, holds game input via <see cref="GameHost.Capture"/> and claims Escape via <see cref="PcMenuRouting"/>.
    /// </summary>
    [DefaultExecutionOrder(-1085)] // before GameHost polls input
    public sealed class RoomGraphView : MonoBehaviour
    {
        public static RoomGraphView? Instance { get; private set; }
        /// <summary>The room graph is open (or its closing keys are still held).</summary>
        public static bool Open => Instance != null && (Instance._open || Instance._captured);

        public const float MinZoom = 0.22f;
        public const float MaxZoom = 3.50f;
        public const float DefaultRoomZoom = 1.15f;
        private const float DragThresholdPx = 5f;
        private const float RoomLabelZoomThreshold = 0.72f;
        private const int MaxSearchResults = 10;
        private const int MaxRoomLabelPool = 72;
        private const int MaxHoverExits = 10;
        private const float KeyZoomFactor = 1.20f;
        private const float TriggerZoomRate = 2.6f;
        private const float RightStickPanSpeedPx = 680f;
        private const float RightStickOrbitSpeedDeg = 95f;
        private const float KeyOrbitSpeedDeg = 75f;
        private const float MouseOrbitYawDegPerPx = 0.28f;
        private const float MouseOrbitPitchDegPerPx = 0.24f;
        private const float TopBarHeightPx = 46f;
        private const float StickNavThreshold = 0.55f;
        private const float StickPanDeadzone = 0.15f;
        private const float TriggerDeadzone = 0.12f;

        // Palette (harmonized with FFXU's dark-teal / cream / gold pc-menu styling).
        private static readonly Color BgColor = new Color32(0x0b, 0x1b, 0x24, 255);
        private static readonly Color BarBgColor = new Color32(0x10, 0x2c, 0x38, 255);
        private static readonly Color BarBorderColor = new Color32(0x3e, 0x6c, 0x73, 255);
        // opaque: room labels under the hover and details cards must not show through (review B64)
        private static readonly Color CardBgColor = new Color32(0x0f, 0x28, 0x34, 255);
        private static readonly Color GridLineColor = new Color(0.14f, 0.28f, 0.34f, 0.32f);
        private static readonly Color EdgeIntraTwoWay = new Color(0.56f, 0.83f, 0.82f, 0.62f);
        private static readonly Color EdgeIntraOneWay = new Color(0.92f, 0.72f, 0.42f, 0.68f);
        private static readonly Color EdgeCrossTwoWay = new Color(0.42f, 0.70f, 0.76f, 0.26f);
        private static readonly Color EdgeCrossOneWay = new Color(0.76f, 0.60f, 0.42f, 0.28f);
        private static readonly Color EdgeDimTwoWay = new Color(0.42f, 0.66f, 0.70f, 0.12f);
        private static readonly Color EdgeDimOneWay = new Color(0.68f, 0.54f, 0.38f, 0.13f);
        private static readonly Color EdgeHiTwoWay = new Color(0.44f, 0.96f, 0.84f, 0.96f);
        private static readonly Color EdgeHiOutOneWay = new Color(1.00f, 0.82f, 0.38f, 0.96f);
        private static readonly Color EdgeHiInOneWay = new Color(0.62f, 0.78f, 1.00f, 0.96f);
        private static readonly Color EdgeLockedColor = new Color(0.96f, 0.35f, 0.33f, 0.88f);
        private static readonly Color EdgeLockedDimColor = new Color(0.86f, 0.28f, 0.26f, 0.24f);
        private static readonly Color EdgeUnknownColor = new Color(0.56f, 0.66f, 0.72f, 0.58f);
        private static readonly Color EdgeUnknownDimColor = new Color(0.48f, 0.56f, 0.62f, 0.16f);
        private static readonly Color RefusedNodeRed = new Color32(0xf2, 0x4b, 0x54, 255);
        private static readonly Color CurrentGold = new Color32(0xff, 0xd8, 0x6b, 255);
        private static readonly Color CurrentGlow = new Color(1.0f, 0.84f, 0.38f, 0.34f);
        private static readonly Color HoverRingColor = new Color(1f, 1f, 1f, 0.95f);
        private static readonly Color SelectRingColor = new Color(1f, 0.86f, 0.52f, 0.95f);
        private static readonly Color CursorRingColor = new Color(0.55f, 0.98f, 0.92f, 0.98f);
        private static readonly Color RowFocusBg = new Color32(0x1f, 0x4e, 0x59, 255);
        private static readonly Color WarpFocusBg = new Color32(0x34, 0x73, 0x7e, 255);
        private static readonly Color WarpDisabledFocusBg = new Color32(0x20, 0x3b, 0x45, 255);
        private static readonly Color NodeOutlineDark = new Color(0.04f, 0.09f, 0.13f, 0.95f);
        private static readonly Color TextCream = new Color32(0xf1, 0xe9, 0xcd, 255);
        private static readonly Color TextSub = new Color32(0x9c, 0xcb, 0xc0, 255);
        private static readonly Color TextGold = new Color32(0xff, 0xd8, 0x6b, 255);
        private static readonly Color WarpAccentBg = new Color32(0x28, 0x5d, 0x66, 255);
        private static readonly Color WarpAccentBorder = new Color32(0xf3, 0xc7, 0x87, 255);
        private static readonly Color WarpDisabledBg = new Color32(0x16, 0x2b, 0x33, 255);
        private static readonly Color WarpDisabledBorder = new Color32(0x31, 0x4b, 0x52, 255);
        private static readonly Color WarpDisabledText = new Color32(0x7c, 0x97, 0x99, 255);
        private static readonly Color WarpErrorRed = new Color32(0xff, 0x7b, 0x72, 255);
        private static readonly Color WarpOkGreen = new Color32(0x74, 0xe8, 0xb0, 255);
        private static readonly Color WarpErrorBg = new Color32(0x33, 0x13, 0x16, 245);
        private static readonly Color WarpBannerBg = new Color32(0x0f, 0x28, 0x34, 242);
        /// <summary>The line under the Warp button: the jump itself sets no story flag, but the room's own event runs
        /// (save 7 to Kilika port moved story progress from 118 to 292), and there is no undo but a reload. The game
        /// rewrites its autosave on arrival, so only a save from before the warp undoes it.</summary>
        internal const string WarpWarningText =
            "The room's own event runs as if you walked in; it can change story progress. To undo, load a save from "
            + "before the warp (the autosave is rewritten on arrival).";

        private bool _open, _captured, _built;
        private Func<bool>? _previousClaim, _claim;

        // Data and layout (loaded once on first open, off the main thread).
        private RoomGraphModel? _model;
        private RoomGraphLayoutResult? _layout;
        private RoomGraphLayout3DResult? _layout3D;
        private readonly RoomGraphOrbitCamera _orbit = new RoomGraphOrbitCamera();
        private readonly RoomGraphScene3D _scene3D = new RoomGraphScene3D();
        private readonly RoomGraphLiveState _liveState = new RoomGraphLiveState();
        private bool _is3D = true;
        private bool _scene3DDirty = true;
        private bool _terrain3DReady;
        private bool _refusedLoaded;
        private int _lastStoryProgress = -1;
        private long _openStartedTicks;
        private double _lastOpenMs;
        private bool _lastOpenWasCold;
        private Task<(RoomGraphLoadResult Res, RoomGraphLayoutResult Layout, RoomGraphLayout3DResult Layout3D)>? _loadTask;
        private CancellationTokenSource? _loadCts;
        private string _loadedLanguage = "";
        private string _loadError = "";
        private bool _loadedFromCache;
        private double _loadElapsedMs;
        private double _lastLandMs;

        // Camera & interaction state.
        private Vector2 _pan;
        private float _zoom = 1f;
        private bool _hasCamera;
        private int _currentMap = -1;
        private int _hoveredMap = -1;
        private int _selectedMap = -1;
        private int _cursorMap = -1;
        private bool _hoverByMouse;
        private RoomGraphInputState _inputState = RoomGraphInputState.Graph;
        private MenuRepeatState _navRepeat;
        private MenuRepeatState _zoomRepeat;
        private int _slashFocusFrame = -100;
        private int _lastGlyphVersion = -1;
        private PromptDevice _promptDevice = PromptDevice.Keyboard;
        private string _lastHintText = "";
        private Vector2 _hoverPointer;
        private bool _dragging;
        private bool _dragMoved;
        private bool _dragOrbit3D;
        private Vector2 _dragStartPointer;
        private Vector2 _dragPrevPointer;
        private Vector2 _dragStartPan;
        private int _dragPointerId = -1;
        private bool _dirty;
        private bool _labelsDirty;
        private Vector2 _lastCanvasSize;
        private readonly Dictionary<int, Vector2> _screenPositions3D = new Dictionary<int, Vector2>(384);

        // UI Toolkit tree.
        private VisualElement? _layer;
        private VisualElement? _navRoot;
        private VisualElement? _canvas;
        private VisualElement? _labelLayer;
        private VisualElement? _hoverCard;
        private VisualElement? _hoverExitsBox;
        private Label? _hoverTitle, _hoverSub, _hoverExitsHeader;
        private VisualElement? _detailsCard;
        private Label? _detailsTitle, _detailsMeta;
        private VisualElement? _detailsWarpBox, _detailsEntranceRow, _detailsWarpFocusWrap;
        private Label? _detailsEntranceLabel, _detailsWarpReason, _detailsWarpWarning;
        private Button? _detailsWarpButton;
        private readonly List<RoomGraphCardRow> _cardRows = new List<RoomGraphCardRow>();
        private readonly List<VisualElement> _cardRowElements = new List<VisualElement>();
        private readonly List<string> _cardRowBaseTexts = new List<string>();
        private int _cardRowIndex = -1;
        private int[] _availableEntrances = Array.Empty<int>();
        private int _selectedEntrance;
        private string? _lastWarpRefusal;
        private bool _warpRefusalValid;
        private ScrollView? _detailsScroll;
        private VisualElement? _detailsLinksBox;
        private VisualElement? _warpBanner;
        private Label? _warpBannerLabel;
        private bool _warpBannerVisible;
        private double _warpBannerHideAt;
        private readonly RoomWarpTracker _warpTracker = new RoomWarpTracker();
        private readonly List<string> _warpAnswers = new List<string>();
        private bool _lastWarpOk;
        private string _lastWarpMessage = "";
        private int _warpFinishedCount;
        private VisualElement? _loadingBanner;
        private Label? _loadingLabel;
        private Label? _statsLabel;
        private Label? _hintLabel;
        private TextField? _searchField;
        private VisualElement? _searchDropdown;
        private Button? _modeToggleButton;
        private Button? _closeButton;
        private readonly List<RoomNode> _searchMatches = new List<RoomNode>();
        private readonly List<Button> _searchRowButtons = new List<Button>();
        private readonly List<string> _searchRowBaseTexts = new List<string>();
        private int _searchMatchIndex = -1;
        private readonly List<Label> _regionLabels = new List<Label>();
        private readonly List<Label> _roomLabels = new List<Label>();
        private readonly List<Rect> _occupiedLabelRects = new List<Rect>(96);
        private readonly List<int> _visibleRoomCandidates = new List<int>(256);
        private readonly HashSet<int> _highlightNeighbors = new HashSet<int>();
        private readonly List<RoomEdge> _hiTwoWay = new List<RoomEdge>();
        private readonly List<RoomEdge> _hiOutOneWay = new List<RoomEdge>();
        private readonly List<RoomEdge> _hiInOneWay = new List<RoomEdge>();

        // Open-cost measurement (used by self-test & profiling).
        private double _lastDrawMs;
        private double _lastLabelSyncMs;

        /// <summary>Public/internal inspection properties for tests and self-test.</summary>
        internal bool IsOpen => _open;
        internal bool IsLoading => _loadTask != null;
        internal string LoadError => _loadError;
        internal bool LoadedFromCache => _loadedFromCache;
        internal double LoadElapsedMs => _loadElapsedMs;
        /// <summary>Main-thread time of the frame the cold load landed in (model, meshes, labels set up).</summary>
        internal double LastLandMs => _lastLandMs;
        internal RoomGraphModel? Model => _model;
        internal RoomGraphLayoutResult? Layout => _layout;
        internal RoomGraphLayout3DResult? Layout3D => _layout3D;
        internal RoomGraphOrbitCamera OrbitCamera => _orbit;
        internal RoomGraphLiveState LiveState => _liveState;
        internal bool Is3DMode => _is3D;
        internal RoomGraphZoomLevel ZoomLevel3D => _orbit.ZoomLevel;
        internal double LastOpenMs => _lastOpenMs;
        internal bool LastOpenWasCold => _lastOpenWasCold;
        internal double LastScene3DBuildMs => _scene3D.LastDynamicBuildMs;
        internal int CurrentMap => _currentMap;
        internal int HoveredMap => _hoveredMap;
        internal int SelectedMap => _selectedMap;
        internal int CursorMap => _cursorMap;
        internal RoomGraphInputState InputState => _inputState;
        internal int CardRowCount => _cardRows.Count;
        internal int CardRowIndex => _cardRowIndex;
        internal RoomGraphCardRowKind? FocusedCardRowKind =>
            (uint)_cardRowIndex < (uint)_cardRows.Count ? _cardRows[_cardRowIndex].Kind : (RoomGraphCardRowKind?)null;
        internal int FocusedCardRowTargetMap =>
            (uint)_cardRowIndex < (uint)_cardRows.Count ? _cardRows[_cardRowIndex].TargetMap : -1;
        internal int SearchMatchIndex => _searchMatchIndex;
        internal Label? HintLabel => _hintLabel;
        internal PromptDevice ActivePromptDevice => _promptDevice;
        internal Vector2 Pan => _pan;
        internal float Zoom => _zoom;
        internal Button? CloseButton => _closeButton;
        internal TextField? SearchField => _searchField;
        internal IReadOnlyList<RoomNode> SearchMatches => _searchMatches;
        internal double LastDrawMs => _lastDrawMs;
        internal double LastLabelSyncMs => _lastLabelSyncMs;
        internal bool HoverCardVisible => _hoverCard != null && _hoverCard.style.display.value != DisplayStyle.None;
        internal bool DetailsCardVisible => _detailsCard != null && _detailsCard.style.display.value != DisplayStyle.None;
        internal Button? WarpButton => _detailsWarpButton;
        internal Label? WarpReasonLabel => _detailsWarpReason;
        internal Label? WarpWarningLabel => _detailsWarpWarning;
        internal VisualElement? EntrancePickerRow => _detailsEntranceRow;
        internal int SelectedEntrance => _selectedEntrance;
        internal RoomWarpTracker WarpTracker => _warpTracker;
        internal bool LastWarpOk => _lastWarpOk;
        internal string LastWarpMessage => _lastWarpMessage;
        internal int WarpFinishedCount => _warpFinishedCount;
        internal bool WarpBannerVisible => _warpBannerVisible;
        /// <summary>EditMode test overrides for native map-jump check and request.</summary>
        internal Func<int, int, string?>? WarpCheckOverride;
        internal Func<int, int, bool>? WarpRequestOverride;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (!BuildFlavor.IsDev || GameHost.Instance is not { } host || GameSettings.Flag("no-game")) return;
            if (host.GetComponent<RoomGraphView>() == null) host.gameObject.AddComponent<RoomGraphView>();
        }

        private void Awake()
        {
            Instance = this;
            LauncherEntries.Add(
                "room-graph",
                "Room graph",
                "World map of all rooms by region and their doorway exits.",
                () => { if (GameHost.Instance is { } host) Show(host); });
            _previousClaim = PcMenuRouting.EscapeClaimed;
            _claim = () => Open || _previousClaim?.Invoke() == true;
            PcMenuRouting.EscapeClaimed = _claim;
            // Lane B545, review B545: the jump's answers come through the shared drain, like every caller's, so the
            // graph takes no other caller's with them; only a jump's own line and refusals reach it.
            RequestAnswers.Add(OnRequestAnswers, JumpKinds);
        }

        private void OnDestroy()
        {
            RequestAnswers.Remove(OnRequestAnswers);
            if (Instance == this) Instance = null;
            _loadCts?.Cancel();
            _loadCts?.Dispose();
            _loadCts = null;
            if (GameHost.Instance is { } host) host.Capture(this, false);
            UnregisterNavBlocker();
            _scene3D.Dispose();
            _layer?.RemoveFromHierarchy();
            _warpBanner?.RemoveFromHierarchy();
            if (PcMenuRouting.EscapeClaimed == _claim) PcMenuRouting.EscapeClaimed = _previousClaim;
        }

        // ---- Open / Close -----------------------------------------------------------------------------------------------

        private bool _searchActive;

        internal void Show(GameHost host)
        {
            if (_open || Ui.Instance is not { } ui) return;
            _openStartedTicks = Stopwatch.GetTimestamp();
            _lastOpenWasCold = _model == null;
            if (!_built && !Build(ui.GetComponent<UIDocument>()?.rootVisualElement)) return;
            _open = true;
            if (!_captured) { _captured = true; host.Capture(this, true); }
            UiOrder.Forward(_layer!); // over another panel opened since; nothing when already on top
            Ui.Show(_layer, true);
            _hoveredMap = -1;
            _selectedMap = -1;
            _cursorMap = -1;
            _hoverByMouse = false;
            _navRepeat.Reset();
            _zoomRepeat.Reset();
            _inputState = RoomGraphInputState.Graph;
            _promptDevice = ButtonGlyphs.Current;
            _lastGlyphVersion = ButtonGlyphs.Version;
            ClearCardRows();
            if (_detailsCard != null) Ui.Show(_detailsCard, false);
            UpdateHoverCard();
            ClearSearch();

            var snap = host.View.Current;
            _currentMap = snap != null ? snap.World.Map : -1;
            _lastStoryProgress = snap != null ? snap.World.Story : -1;
            RefreshLiveSaveState(host);
            string language = snap != null ? MessageView.LanguageCode(snap.World.Language) : "us";

            ApplyViewModeVisuals();

            bool sameLanguage = string.Equals(_loadedLanguage, language, StringComparison.Ordinal);
            if (_loadTask != null && sameLanguage)
            {
                // closed and reopened while the first load runs: keep waiting for it (no second archive pass)
                UpdateHintLabel(force: true);
            }
            else if (_model == null || !sameLanguage)
            {
                BeginLoad(host, language);
                UpdateHintLabel(force: true);
            }
            else
            {
                Ensure3DSceneReady();
                CenterOnCurrentOrFit(immediate: true);
                ResetSelectionOnOpen();
                MarkDirty(labels: true, scene3D: true);
                _lastOpenMs = (Stopwatch.GetTimestamp() - _openStartedTicks) * 1000.0 / Stopwatch.Frequency;
                Debug.Log($"ffx room-graph: warm open in {_lastOpenMs:F2} ms (mode={(_is3D ? "3D" : "2D")}, story={_liveState.StoryProgress})");
            }
            Debug.Log($"ffx room-graph: opened (current map {_currentMap}, mode={(_is3D ? "3D" : "2D")})");
        }

        internal bool IsCanvasDirtyForTest => _dirty;
        internal RoomGraphScene3D Scene3DForTest => _scene3D;

        internal void Close()
        {
            if (!_open) return;
            _open = false;
            if (_dragPointerId >= 0) _canvas?.ReleasePointer(_dragPointerId);
            _dragging = false;
            _dragOrbit3D = false;
            _dragPointerId = -1;
            _hoveredMap = -1;
            _navRepeat.Reset();
            _zoomRepeat.Reset();
            _scene3D.SetActive(false);
            UpdateHoverCard();
            ClearSearch();
            if (_layer != null) Ui.Show(_layer, false);
            Debug.Log("ffx room-graph: closed");
        }

        /// <summary>Opens a built graph in EditMode tests with a synthetic model (no game host).</summary>
        internal void OpenForTest(RoomGraphModel model, int currentMap = -1, bool? is3D = null, int storyProgress = -1)
        {
            _model = model;
            _layout = RoomGraphLayout.Compute(model);
            _layout3D = RoomGraphLayout3D.Compute(model, _layout);
            ResetLabelTexts();
            _terrain3DReady = false;
            _loadedLanguage = model.Language;
            _currentMap = currentMap;
            _lastStoryProgress = storyProgress;
            _liveState.NoteLiveWorld(currentMap, storyProgress);
            if (is3D.HasValue) _is3D = is3D.Value;
            _open = true;
            _promptDevice = ButtonGlyphs.Current;
            _lastGlyphVersion = ButtonGlyphs.Version;
            if (_layer != null) Ui.Show(_layer, true);
            ApplyViewModeVisuals();
            UpdateStatsLabel();
            CenterOnCurrentOrFit(immediate: true);
            ResetSelectionOnOpen();
            MarkDirty(labels: true, scene3D: true);
        }

        /// <summary>
        /// Switches between the 3D and 2D views while preserving the shared data model, live lock state,
        /// selected room, cursor room, and open details card.
        /// </summary>
        internal void SetViewMode(bool is3D, bool immediate = false)
        {
            if (_is3D == is3D) return;
            _is3D = is3D;
            if (_dragPointerId >= 0) _canvas?.ReleasePointer(_dragPointerId);
            _dragging = false;
            _dragOrbit3D = false;
            _dragPointerId = -1;
            _hoverByMouse = false;
            _hoveredMap = -1;
            ApplyViewModeVisuals();
            // Always schedule a canvas repaint on mode switch so switching 2D -> 3D immediately
            // clears the previous 2D Painter2D mesh instead of leaving it overlaid on the 3D camera.
            _dirty = true;
            _canvas?.MarkDirtyRepaint();

            if (_open && _model != null && _layout != null)
            {
                if (_is3D) Ensure3DSceneReady();
                int focus = _selectedMap >= 0 ? _selectedMap : (_cursorMap >= 0 ? _cursorMap : _currentMap);
                if (focus >= 0 && _layout.Positions.ContainsKey(focus))
                {
                    if (_is3D && _layout3D != null && _layout3D.Positions.TryGetValue(focus, out Vector3 p3))
                    {
                        _orbit.FocusRoom(p3, Mathf.Min(_orbit.DesiredDistance, 28f), immediate: immediate);
                    }
                    else if (!_is3D)
                    {
                        _pan = _layout.Positions[focus];
                        _zoom = Mathf.Clamp(_zoom, MinZoom, MaxZoom);
                        _hasCamera = true;
                    }
                }
                else
                {
                    FitAll(immediate: immediate);
                }
                SyncCursorHoverCard();
                UpdateHintLabel(force: true);
                MarkDirty(labels: true, scene3D: true);
            }
            else
            {
                UpdateHintLabel(force: true);
            }
        }

        internal void ToggleViewMode() => SetViewMode(!_is3D);

        private void ApplyViewModeVisuals()
        {
            if (_layer != null)
                _layer.style.backgroundColor = _is3D ? Color.clear : BgColor;
            if (_modeToggleButton != null)
                _modeToggleButton.text = _is3D ? "2D (Tab)" : "3D (Tab)";
            if (_open)
                _scene3D.SetActive(_is3D && _layout3D != null);
            else
                _scene3D.SetActive(false);
        }

        private void Ensure3DSceneReady()
        {
            if (!_is3D || _layout3D == null) return;
            if (!_terrain3DReady)
            {
                _scene3D.RebuildStaticTerrain(_layout3D);
                _terrain3DReady = true;
            }
            _scene3D.SetActive(_open && _is3D);
        }

        private void RefreshLiveSaveState(GameHost? host)
        {
            var game = host?.Game;
            if (!_refusedLoaded && game != null)
            {
                string? refusedJson = game.MapJumpRefusedRoomsJson();
                if (!string.IsNullOrEmpty(refusedJson))
                {
                    _liveState.SetRefusedRooms(RoomGraphLiveState.ParseRefusedRoomsJson(refusedJson));
                    _refusedLoaded = true;
                }
            }
            if (game != null)
            {
                string? saveJson = game.RoomGraphSaveStateJson();
                var saveSnap = RoomGraphSaveSnapshot.ParseJson(saveJson);
                if (saveSnap != null) _liveState.ApplySaveSnapshot(saveSnap);
            }
            var snap = host?.View.Current;
            if (snap != null)
                _liveState.NoteLiveWorld(snap.World.Map, snap.World.Story);
        }

        private void ResetSelectionOnOpen()
        {
            _selectedMap = -1;
            ClearCardRows();
            if (_detailsCard != null) Ui.Show(_detailsCard, false);
            _inputState = RoomGraphInputState.Graph;
            _navRepeat.Reset();
            _zoomRepeat.Reset();
            _hoverByMouse = false;
            _cursorMap = RoomGraphNavigation.InitialSelectionMap(_model, _layout, _currentMap);
            SyncCursorHoverCard();
            UpdateHintLabel(force: true);
        }

        private void BeginLoad(GameHost host, string language)
        {
            if (host.Game is not { } game) return;
            _loadCts?.Cancel();
            _loadCts?.Dispose();
            _loadCts = new CancellationTokenSource();
            _loadedLanguage = language;
            _loadError = "";
            ShowLoading("Loading room graph from game archive…");
            // The layouts (2D boxes, 3D seed and force pass) are pure math: compute them on the load's worker thread so
            // the frame the load lands in only builds meshes (review B137: they ran on the main thread there).
            var token = _loadCts.Token;
            _loadTask = RoomGraphData.LoadAsync(game, host.GameDirectory ?? Paths.Game, Paths.Data, language, token)
                .ContinueWith(t =>
                {
                    var res = t.GetAwaiter().GetResult(); // rethrows a failed load as itself (shown as the error)
                    token.ThrowIfCancellationRequested();
                    var layout = RoomGraphLayout.Compute(res.Model);
                    return (res, layout, RoomGraphLayout3D.Compute(res.Model, layout));
                }, token, TaskContinuationOptions.None, TaskScheduler.Default);
        }

        private void ShowLoading(string message)
        {
            if (_loadingBanner == null || _loadingLabel == null) return;
            Ui.Text(_loadingLabel, message);
            Ui.Show(_loadingBanner, true);
        }

        private void HideLoading()
        {
            if (_loadingBanner != null) Ui.Show(_loadingBanner, false);
        }

        // ---- Per-frame update (zero cost when closed) -------------------------------------------------------------------

        private void Update()
        {
            // Follow an active warp and auto-hide its banner even while the graph is closed.
            if (_warpTracker.Status == RoomWarpStatus.Pending) TickWarp();
            if (_warpBannerVisible && _warpTracker.Status != RoomWarpStatus.Pending
                && Time.realtimeSinceStartupAsDouble >= _warpBannerHideAt)
            {
                HideWarpBanner();
            }

            // Fast path when closed and input released: nothing per frame.
            if (!_open && !_captured) return;

            var host = GameHost.Instance;
            if (!_open)
            {
                var keys = Keyboard.current;
                var pad = Gamepad.current;
                var mouse = Mouse.current;
                bool held = keys != null && (keys.escapeKey.isPressed || FfxuKeys.Held(keys, FfxuAction.DebugLauncher))
                    || pad != null && (pad.buttonEast.isPressed || pad.selectButton.isPressed)
                    || mouse != null && (mouse.leftButton.isPressed || mouse.backButton.isPressed);
                if (!held)
                {
                    _captured = false;
                    host?.Capture(this, false);
                    GameInput.BlockHeldInput();
                }
                return;
            }

            // Poll background load completion.
            if (_loadTask is { IsCompleted: true } done)
            {
                _loadTask = null;
                if (done.IsCompletedSuccessfully)
                {
                    long landT0 = Stopwatch.GetTimestamp();
                    var (res, layout2D, layout3D) = done.Result;
                    _model = res.Model;
                    _layout = layout2D;
                    _layout3D = layout3D;
                    ResetLabelTexts();
                    _terrain3DReady = false;
                    _loadedFromCache = res.FromCache;
                    _loadElapsedMs = res.ElapsedMs;
                    HideLoading();
                    Ensure3DSceneReady();
                    UpdateStatsLabel();
                    CenterOnCurrentOrFit(immediate: true);
                    ResetSelectionOnOpen();
                    MarkDirty(labels: true, scene3D: true);
                    long landT1 = Stopwatch.GetTimestamp();
                    _lastOpenMs = (landT1 - _openStartedTicks) * 1000.0 / Stopwatch.Frequency;
                    _lastLandMs = (landT1 - landT0) * 1000.0 / Stopwatch.Frequency;
                    Debug.Log($"ffx room-graph: ready ({_model.Rooms.Count} rooms, {_model.Edges.Count} edges, {_layout.Regions.Count} regions; cache={res.FromCache}, load={res.ElapsedMs:F1} ms, cold_open={_lastOpenMs:F1} ms, main-thread land={_lastLandMs:F2} ms)");
                }
                else if (!done.IsCanceled)
                {
                    _loadError = done.Exception?.GetBaseException().Message ?? "load failed";
                    ShowLoading("Could not load room graph: " + _loadError);
                    Debug.LogWarning($"ffx room-graph: load failed ({_loadError})");
                }
            }

            // Track live current map and story progress changes if the game updates underneath.
            if (host?.View.Current is { } snap && (snap.World.Map != _currentMap || snap.World.Story != _lastStoryProgress))
            {
                bool mapChanged = snap.World.Map != _currentMap;
                _currentMap = snap.World.Map;
                _lastStoryProgress = snap.World.Story;
                if (mapChanged) RefreshLiveSaveState(host);
                else _liveState.NoteLiveWorld(_currentMap, _lastStoryProgress);
                UpdateStatsLabel();
                if (HoverCardVisible) UpdateHoverCard();
                if (DetailsCardVisible) UpdateDetailsCard();
                MarkDirty(labels: true, scene3D: true);
            }
            // Refresh the details card's Warp button refusal while open.
            if (_selectedMap >= 0 && DetailsCardVisible) RefreshWarpButtonState();

            // Read keyboard & gamepad navigation while open.
            var kb = Keyboard.current;
            var gp = Gamepad.current;
            SyncPromptDevice(kb, gp);
            if (HandleOpenInput(kb, gp)) return;

            // Detect canvas resize (including first layout pass after opening).
            Vector2 size = CanvasSize();
            if (size.x > 10f && size.y > 10f && (Mathf.Abs(size.x - _lastCanvasSize.x) > 0.5f || Mathf.Abs(size.y - _lastCanvasSize.y) > 0.5f))
            {
                _lastCanvasSize = size;
                if (!_hasCamera && _layout != null) CenterOnCurrentOrFit(immediate: true);
                SyncCursorHoverCard();
                MarkDirty(labels: true);
            }

            // Advance 3D orbit camera smoothing & sync 3D scene if active.
            if (_is3D && _layout3D != null)
            {
                if (_orbit.Tick(Time.unscaledDeltaTime))
                {
                    _labelsDirty = true;
                    if (!_hoverByMouse && _cursorMap >= 0 && !DetailsCardVisible) SyncCursorHoverCard();
                }
                _scene3D.SyncCamera(_orbit, TopBarHeightPx, PanelHeight());
                if (_scene3DDirty && _model != null)
                {
                    _scene3DDirty = false;
                    _scene3D.RebuildDynamicGraph(_model, _layout3D, _liveState, _hoveredMap, _selectedMap, _cursorMap);
                }
            }

            if (_dirty && _canvas != null)
            {
                _dirty = false;
                _canvas.MarkDirtyRepaint();
            }
            if (_labelsDirty)
            {
                _labelsDirty = false;
                SyncLabels();
            }
        }

        private bool IsSearchFocused()
        {
            if (_searchField == null) return false;
            if (_searchField.panel == null) return _searchActive;
            var focused = _searchField.panel.focusController?.focusedElement;
            return focused != null && (focused == _searchField || (focused is VisualElement ve && _searchField.Contains(ve)));
        }

        private void SyncPromptDevice(Keyboard? kb, Gamepad? gp)
        {
            PromptDevice next = _promptDevice;
            if (ButtonGlyphs.Version != _lastGlyphVersion)
            {
                _lastGlyphVersion = ButtonGlyphs.Version;
                next = ButtonGlyphs.Current;
            }
            else if (gp != null && HasPadActivity(gp))
            {
                next = gp is UnityEngine.InputSystem.DualShock.DualShockGamepad
                    ? PromptDevice.PlayStation
                    : PromptDevice.Xbox;
            }
            else if (kb != null && kb.anyKey.wasPressedThisFrame)
            {
                next = PromptDevice.Keyboard;
            }

            if (next != _promptDevice)
            {
                _promptDevice = next;
                UpdateHintLabel();
            }
        }

        private static bool HasPadActivity(Gamepad gp)
        {
            if (GameInput.PressedPad(gp) != 0) return true;
            if (gp.leftStick.ReadValue().sqrMagnitude > StickPanDeadzone * StickPanDeadzone) return true;
            if (gp.rightStick.ReadValue().sqrMagnitude > StickPanDeadzone * StickPanDeadzone) return true;
            if (gp.leftTrigger.ReadValue() > TriggerDeadzone || gp.rightTrigger.ReadValue() > TriggerDeadzone) return true;
            return false;
        }

        private bool HandleOpenInput(Keyboard? kb, Gamepad? gp)
        {
            if (BugReports.Active || ModKeys.TextInputFocused) return false; // lanes B183, B597: the bug report box, a mod's text field
            // Sync Search focus state with UI Toolkit focus (mouse clicks in/out of search field).
            bool searchFocused = IsSearchFocused();
            if (searchFocused && _inputState != RoomGraphInputState.Search)
            {
                _searchActive = true;
                _inputState = RoomGraphInputState.Search;
                _navRepeat.Reset();
                UpdateHintLabel();
            }
            else if (!searchFocused && _inputState == RoomGraphInputState.Search)
            {
                _searchActive = false;
                _inputState = DetailsCardVisible ? RoomGraphInputState.Card : RoomGraphInputState.Graph;
                _navRepeat.Reset();
                UpdateHintLabel();
            }

            // Pad Select closes the graph directly from any state (existing shortcut).
            if (gp != null && gp.selectButton.wasPressedThisFrame)
            {
                Close();
                return true;
            }

            double now = Time.realtimeSinceStartupAsDouble;
            switch (_inputState)
            {
                case RoomGraphInputState.Search:
                    return HandleSearchInput(kb, gp, now);
                case RoomGraphInputState.Card:
                    return HandleCardInput(kb, gp, now);
                default:
                    return HandleGraphInput(kb, gp, now);
            }
        }

        private bool HandleSearchInput(Keyboard? kb, Gamepad? gp, double now)
        {
            bool back = kb != null && kb.escapeKey.wasPressedThisFrame
                || gp != null && gp.buttonEast.wasPressedThisFrame
                || PcMenuRouting.MouseBack;
            if (back)
            {
                CancelSearch();
                return false;
            }

            bool confirm = kb != null && (kb.enterKey.wasPressedThisFrame || kb.numpadEnterKey.wasPressedThisFrame)
                || gp != null && gp.buttonSouth.wasPressedThisFrame;
            if (confirm)
            {
                if (_searchMatches.Count > 0) ConfirmSearchMatch();
                else CancelSearch();
                return false;
            }

            bool up = kb != null && kb.upArrowKey.isPressed
                || gp != null && (gp.dpad.up.isPressed || gp.leftStick.ReadValue().y > StickNavThreshold);
            bool down = kb != null && kb.downArrowKey.isPressed
                || gp != null && (gp.dpad.down.isPressed || gp.leftStick.ReadValue().y < -StickNavThreshold);
            int dir = up ? 1 : (down ? 2 : 0);
            if (PollNavRepeat(dir, now) && _searchMatches.Count > 0)
            {
                StepSearchMatch(dir == 1 ? -1 : 1);
            }
            return false;
        }

        private bool HandleCardInput(Keyboard? kb, Gamepad? gp, double now)
        {
            bool back = kb != null && kb.escapeKey.wasPressedThisFrame
                || gp != null && gp.buttonEast.wasPressedThisFrame
                || PcMenuRouting.MouseBack;
            if (back)
            {
                UnpinCard();
                return false;
            }

            bool toggleMode = kb != null && kb.tabKey.wasPressedThisFrame
                || gp != null && gp.leftShoulder.wasPressedThisFrame;
            if (toggleMode)
            {
                ToggleViewMode();
                return false;
            }

            bool openSearch = kb != null && kb.slashKey.wasPressedThisFrame
                || gp != null && gp.buttonNorth.wasPressedThisFrame;
            if (openSearch)
            {
                FocusSearch(fromSlash: kb != null && kb.slashKey.wasPressedThisFrame);
                return false;
            }

            bool apply = kb != null && (kb.enterKey.wasPressedThisFrame || kb.numpadEnterKey.wasPressedThisFrame || kb.spaceKey.wasPressedThisFrame)
                || gp != null && gp.buttonSouth.wasPressedThisFrame;
            if (apply)
            {
                ApplyFocusedCardRow();
                return !_open;
            }

            bool up = kb != null && (kb.upArrowKey.isPressed || kb.wKey.isPressed)
                || gp != null && (gp.dpad.up.isPressed || gp.leftStick.ReadValue().y > StickNavThreshold);
            bool down = kb != null && (kb.downArrowKey.isPressed || kb.sKey.isPressed)
                || gp != null && (gp.dpad.down.isPressed || gp.leftStick.ReadValue().y < -StickNavThreshold);
            bool left = kb != null && (kb.leftArrowKey.isPressed || kb.aKey.isPressed)
                || gp != null && (gp.dpad.left.isPressed || gp.leftStick.ReadValue().x < -StickNavThreshold);
            bool right = kb != null && (kb.rightArrowKey.isPressed || kb.dKey.isPressed)
                || gp != null && (gp.dpad.right.isPressed || gp.leftStick.ReadValue().x > StickNavThreshold);

            int dir = up ? 1 : (down ? 2 : (left ? 3 : (right ? 4 : 0)));
            if (PollNavRepeat(dir, now))
            {
                if (dir == 1) StepCardRow(-1);
                else if (dir == 2) StepCardRow(1);
                else if (dir == 3 && FocusedCardRowKind == RoomGraphCardRowKind.Entrance) StepEntrance(-1);
                else if (dir == 4 && FocusedCardRowKind == RoomGraphCardRowKind.Entrance) StepEntrance(1);
            }
            return false;
        }

        private bool HandleGraphInput(Keyboard? kb, Gamepad? gp, double now)
        {
            bool close = kb != null && kb.escapeKey.wasPressedThisFrame
                || gp != null && gp.buttonEast.wasPressedThisFrame
                || PcMenuRouting.MouseBack;
            if (close)
            {
                Close();
                return true;
            }

            bool toggleMode = kb != null && kb.tabKey.wasPressedThisFrame
                || gp != null && gp.leftShoulder.wasPressedThisFrame;
            if (toggleMode)
            {
                ToggleViewMode();
                return false;
            }

            bool openSearch = kb != null && kb.slashKey.wasPressedThisFrame
                || gp != null && gp.buttonNorth.wasPressedThisFrame;
            if (openSearch)
            {
                FocusSearch(fromSlash: kb != null && kb.slashKey.wasPressedThisFrame);
                return false;
            }

            bool openCard = kb != null && (kb.enterKey.wasPressedThisFrame || kb.numpadEnterKey.wasPressedThisFrame || kb.spaceKey.wasPressedThisFrame)
                || gp != null && gp.buttonSouth.wasPressedThisFrame;
            if (openCard)
            {
                OpenCardForCursor();
                return false;
            }

            bool fit = kb != null && kb.fKey.wasPressedThisFrame
                || gp != null && gp.buttonWest.wasPressedThisFrame;
            if (fit)
            {
                FitAll();
                SyncCursorHoverCard();
            }

            // RB (R1), not R3: R3 is the room map's toggle (FfxuKeys RoomMap), and the room map reads it without
            // asking who holds the input, so R3 here also opened the room map under the graph (review B72).
            bool center = kb != null && kb.cKey.wasPressedThisFrame
                || gp != null && gp.rightShoulder.wasPressedThisFrame;
            if (center)
            {
                CenterOnCurrentOrFit();
                if (_layout != null && _currentMap >= 0 && _layout.Positions.ContainsKey(_currentMap))
                {
                    _cursorMap = _currentMap;
                    _hoverByMouse = false;
                }
                SyncCursorHoverCard();
                MarkDirty(labels: true);
            }

            // Directional room selection (arrows / WASD / d-pad / left stick).
            Vector2 selDir = ReadSelectionDirection(kb, gp);
            int bucket = RoomGraphNavigation.DirectionBucket(selDir);
            if (PollNavRepeat(bucket, now) && bucket != 0)
            {
                MoveSelectionInDirection(selDir);
            }

            // Keyboard Q/E horizontal orbit in 3D mode (same "grab the world" sense as right-drag:
            // E turns the world right / camera orbits left, Q turns the world left / camera orbits right).
            if (_is3D && kb != null && _layout3D != null)
            {
                float orbitDir = (kb.eKey.isPressed ? 1f : 0f) - (kb.qKey.isPressed ? 1f : 0f);
                if (Mathf.Abs(orbitDir) > 0.1f)
                {
                    ApplyKeyboardOrbit3D(orbitDir, Mathf.Min(Time.unscaledDeltaTime, 0.1f));
                }
            }

            // Right stick continuous orbit (3D, same "grab the world" sense as right-drag) or pan (2D).
            if (gp != null && _layout != null)
            {
                Vector2 rs = gp.rightStick.ReadValue();
                if (rs.magnitude > StickPanDeadzone)
                {
                    float dt = Mathf.Min(Time.unscaledDeltaTime, 0.1f);
                    if (_is3D)
                    {
                        ApplyRightStickOrbit3D(rs, dt);
                    }
                    else
                    {
                        // Pad right stick +Y is up -> world -Y is up.
                        _pan += new Vector2(rs.x, -rs.y) * (RightStickPanSpeedPx * dt / Mathf.Max(_zoom, 0.01f));
                        _hasCamera = true;
                        SyncCursorHoverCard();
                        MarkDirty(labels: true);
                    }
                }
            }

            // Keyboard zoom (-/= and PageUp/PageDown) around selection.
            int zoomDir = 0;
            if (kb != null)
            {
                // - and = only while FFXU doesn't keep them for an always-on action: - is the FPS display's key by
                // default, and the HUD reads it whoever holds the input, so - zoomed and flipped the HUD (review B72).
                bool zoomIn = kb.pageUpKey.isPressed || kb.numpadPlusKey.isPressed
                    || kb.equalsKey.isPressed && !FfxuKeys.Withheld(Key.Equals);
                bool zoomOut = kb.pageDownKey.isPressed || kb.numpadMinusKey.isPressed
                    || kb.minusKey.isPressed && !FfxuKeys.Withheld(Key.Minus);
                if (zoomIn && !zoomOut) zoomDir = 1;
                else if (zoomOut && !zoomIn) zoomDir = -1;
            }
            if (PollZoomRepeat(zoomDir, now) && zoomDir != 0 && _layout != null)
            {
                ZoomAroundSelection(zoomDir > 0 ? KeyZoomFactor : (1f / KeyZoomFactor));
            }

            // Pad triggers continuous zoom around selection (RT/R2 zoom in, LT/L2 zoom out).
            if (gp != null && _layout != null)
            {
                float rt = gp.rightTrigger.ReadValue();
                float lt = gp.leftTrigger.ReadValue();
                float net = (rt > TriggerDeadzone ? rt : 0f) - (lt > TriggerDeadzone ? lt : 0f);
                if (Mathf.Abs(net) > TriggerDeadzone)
                {
                    float dt = Mathf.Min(Time.unscaledDeltaTime, 0.1f);
                    ZoomAroundSelection(Mathf.Pow(TriggerZoomRate, net * dt));
                }
            }

            return false;
        }

        private bool PollNavRepeat(int bucket, double now) => _navRepeat.Step(bucket, now);

        private bool PollZoomRepeat(int dir, double now) => _zoomRepeat.Step(dir, now);

        private static Vector2 ReadSelectionDirection(Keyboard? kb, Gamepad? gp)
        {
            float x = 0f, y = 0f;
            if (kb != null)
            {
                if (kb.leftArrowKey.isPressed || kb.aKey.isPressed) x -= 1f;
                if (kb.rightArrowKey.isPressed || kb.dKey.isPressed) x += 1f;
                if (kb.upArrowKey.isPressed || kb.wKey.isPressed) y -= 1f;
                if (kb.downArrowKey.isPressed || kb.sKey.isPressed) y += 1f;
            }
            if (gp != null)
            {
                if (gp.dpad.left.isPressed) x -= 1f;
                if (gp.dpad.right.isPressed) x += 1f;
                if (gp.dpad.up.isPressed) y -= 1f;
                if (gp.dpad.down.isPressed) y += 1f;
                if (x == 0f && y == 0f)
                {
                    Vector2 stick = gp.leftStick.ReadValue();
                    if (stick.magnitude >= StickNavThreshold)
                    {
                        // Gamepad stick +Y is up; screen/world -Y is up.
                        x = stick.x;
                        y = -stick.y;
                    }
                }
            }
            return new Vector2(x, y);
        }

        internal bool MoveSelectionInDirection(Vector2 screenDir)
        {
            if (_layout == null || _model == null) return false;
            int from = _cursorMap >= 0 && _layout.Positions.ContainsKey(_cursorMap)
                ? _cursorMap
                : RoomGraphNavigation.InitialSelectionMap(_model, _layout, _currentMap);
            if (from < 0) return false;

            int next;
            if (_is3D && _layout3D != null)
            {
                Vector2 size = CanvasSize();
                _screenPositions3D.Clear();
                foreach (var kv in _layout3D.Positions)
                {
                    if (_orbit.WorldToCanvas(kv.Value, size, out Vector2 sp, out _))
                        _screenPositions3D[kv.Key] = sp;
                }
                next = _screenPositions3D.ContainsKey(from)
                    ? RoomGraphNavigation.PickNearestInDirection(from, _screenPositions3D, screenDir)
                    : RoomGraphNavigation.PickNearestInDirection(from, _layout.Positions, screenDir);
            }
            else
            {
                next = RoomGraphNavigation.PickNearestInDirection(from, _layout.Positions, screenDir);
            }

            if (next < 0)
            {
                // Still show the current cursor ring & hover card if the mouse had hidden hover on empty space.
                if (_hoverByMouse)
                {
                    _cursorMap = from;
                    _hoverByMouse = false;
                    SyncCursorHoverCard();
                    MarkDirty(labels: true, scene3D: true);
                }
                return false;
            }

            _cursorMap = next;
            _hoverByMouse = false;
            if (_is3D && _layout3D != null && _layout3D.Positions.TryGetValue(next, out Vector3 worldPos3))
            {
                // Follow smoothly in 3D when the selected room approaches the viewport edge (or is off-screen).
                Vector2 size = CanvasSize();
                bool onScreen = _orbit.WorldToCanvas(worldPos3, size, out Vector2 sp, out _);
                float mx = size.x * 0.18f;
                float my = size.y * 0.18f;
                if (!onScreen || sp.x < mx || sp.x > size.x - mx || sp.y < my || sp.y > size.y - my - 38f)
                {
                    _orbit.FocusRoom(worldPos3, _orbit.DesiredDistance, immediate: false);
                    _hasCamera = true;
                }
            }
            else if (_layout.Positions.TryGetValue(next, out Vector2 worldPos))
            {
                _pan = RoomGraphNavigation.EnsureVisiblePan(worldPos, _pan, _zoom, CanvasSize());
                _hasCamera = true;
            }
            SyncCursorHoverCard();
            MarkDirty(labels: true, scene3D: true);
            return true;
        }

        internal void ZoomAroundSelection(float factor)
        {
            if (_is3D && _layout3D != null)
            {
                _orbit.ZoomByFactor(factor);
                _hasCamera = true;
                SyncCursorHoverCard();
                _labelsDirty = true;
                return;
            }
            Vector2 size = CanvasSize();
            Vector2 anchor = size * 0.5f;
            if (_layout != null && _cursorMap >= 0 && _layout.Positions.TryGetValue(_cursorMap, out Vector2 worldPos))
            {
                Vector2 sp = WorldToScreen(worldPos, _pan, _zoom, size);
                if (sp.x >= 0f && sp.x <= size.x && sp.y >= 0f && sp.y <= size.y)
                    anchor = sp;
            }
            ZoomAt(anchor, factor);
            SyncCursorHoverCard();
        }

        internal void OpenCardForCursor()
        {
            if (_model == null || _layout == null) return;
            int target = _cursorMap >= 0 && _model.RoomsByMap.ContainsKey(_cursorMap)
                ? _cursorMap
                : (_hoveredMap >= 0 && _model.RoomsByMap.ContainsKey(_hoveredMap)
                    ? _hoveredMap
                    : RoomGraphNavigation.InitialSelectionMap(_model, _layout, _currentMap));
            if (target < 0) return;

            _cursorMap = target;
            _hoverByMouse = false;
            _hoveredMap = -1;
            UpdateHoverCard();
            _navRepeat.Reset();
            SelectRoom(target);
        }

        internal void UnpinCard()
        {
            _navRepeat.Reset();
            SelectRoom(-1);
        }

        private bool TryProjectRoomToCanvas(int map, Vector2 canvasSize, out Vector2 canvasPos)
        {
            if (_is3D && _layout3D != null && _layout3D.Positions.TryGetValue(map, out Vector3 p3))
                return _orbit.WorldToCanvas(p3, canvasSize, out canvasPos, out _);
            if (_layout != null && _layout.Positions.TryGetValue(map, out Vector2 p2))
            {
                canvasPos = WorldToScreen(p2, _pan, _zoom, canvasSize);
                return true;
            }
            canvasPos = Vector2.zero;
            return false;
        }

        private void SyncCursorHoverCard()
        {
            if (_hoverByMouse) return;
            if (DetailsCardVisible || _cursorMap < 0 || !TryProjectRoomToCanvas(_cursorMap, CanvasSize(), out Vector2 screenPos))
            {
                if (_hoveredMap >= 0)
                {
                    _hoveredMap = -1;
                    UpdateHoverCard();
                }
                return;
            }
            _hoverPointer = screenPos;
            // Same room as shown: only move the card. Stick pan and trigger zoom call this every frame, and a rebuild
            // makes new labels and strings each time (review B72).
            if (_hoveredMap == _cursorMap && HoverCardVisible)
            {
                PositionHoverCard();
                return;
            }
            _hoveredMap = _cursorMap;
            UpdateHoverCard();
        }

        private void UpdateHintLabel(bool force = false)
        {
            if (_hintLabel == null) return;
            bool hasPicker = DetailsCardVisible && _availableEntrances.Length > 1;
            string text = RoomGraphNavigation.HintText(_inputState, _promptDevice, hasPicker, _is3D);
            if (!force && string.Equals(text, _lastHintText, StringComparison.Ordinal)) return;
            _lastHintText = text;
            Ui.Text(_hintLabel, text);
        }

        /// <summary>Updates the hint device for EditMode tests (mirrors <see cref="ButtonGlyphs.UseForTest"/>).</summary>
        internal void SetPromptDeviceForTest(PromptDevice device)
        {
            _promptDevice = device;
            UpdateHintLabel(force: true);
        }

        private void MarkDirty(bool labels = false, bool scene3D = false)
        {
            if (!_is3D) _dirty = true;
            if (labels) _labelsDirty = true;
            if (scene3D) _scene3DDirty = true;
        }

        // ---- Camera helpers (pure math exposed for tests & self-test) ---------------------------------------------------

        public static Vector2 WorldToScreen(Vector2 world, Vector2 pan, float zoom, Vector2 viewSize) =>
            (world - pan) * zoom + viewSize * 0.5f;

        public static Vector2 ScreenToWorld(Vector2 screen, Vector2 pan, float zoom, Vector2 viewSize) =>
            (screen - viewSize * 0.5f) / zoom + pan;

        private Vector2 CanvasSize()
        {
            if (_canvas == null) return new Vector2(1280f, 674f);
            var r = _canvas.contentRect;
            if (float.IsNaN(r.width) || float.IsNaN(r.height) || r.width < 10f || r.height < 10f)
                return _lastCanvasSize.x > 10f ? _lastCanvasSize : new Vector2(1280f, 674f);
            return new Vector2(r.width, r.height);
        }

        private float PanelHeight()
        {
            if (_layer != null && !float.IsNaN(_layer.layout.height) && _layer.layout.height > 10f)
                return _layer.layout.height;
            Vector2 c = CanvasSize();
            return c.y + TopBarHeightPx;
        }

        /// <summary>Fits the entire world map inside the viewport.</summary>
        public void FitAll() => FitAll(immediate: false);

        internal void FitAll(bool immediate)
        {
            if (_layout == null) return;
            Vector2 size = CanvasSize();
            if (_is3D && _layout3D != null)
            {
                float aspect = size.x / Mathf.Max(size.y, 1f);
                _orbit.FitWorld(_layout3D.WorldBounds, aspect, immediate: immediate);
                _hasCamera = true;
                SyncCursorHoverCard();
                MarkDirty(labels: true);
                return;
            }
            Rect b = _layout.Bounds;
            float zx = (size.x - 36f) / Mathf.Max(b.width, 1f);
            float zy = (size.y - 36f) / Mathf.Max(b.height, 1f);
            _zoom = Mathf.Clamp(Mathf.Min(zx, zy), MinZoom, MaxZoom);
            _pan = b.center;
            _hasCamera = true;
            SyncCursorHoverCard();
            MarkDirty(labels: true);
        }

        /// <summary>Centers on the current room if known, otherwise fits the entire world map.</summary>
        public void CenterOnCurrentOrFit() => CenterOnCurrentOrFit(immediate: false);

        internal void CenterOnCurrentOrFit(bool immediate)
        {
            if (_layout != null && _currentMap >= 0 && _layout.Positions.ContainsKey(_currentMap))
            {
                CenterOnRoom(_currentMap, DefaultRoomZoom, immediate: immediate);
            }
            else
            {
                FitAll(immediate: immediate);
            }
        }

        /// <summary>Centers the viewport on room <paramref name="map"/> at <paramref name="zoom"/>.</summary>
        public bool CenterOnRoom(int map, float zoom = DefaultRoomZoom) => CenterOnRoom(map, zoom, immediate: false);

        internal bool CenterOnRoom(int map, float zoom, bool immediate)
        {
            if (_layout == null || !_layout.Positions.TryGetValue(map, out Vector2 pos)) return false;
            if (_is3D && _layout3D != null && _layout3D.Positions.TryGetValue(map, out Vector3 pos3))
            {
                float dist = Mathf.Clamp(RoomGraphOrbitCamera.DefaultRoomDistance / Mathf.Max(zoom / DefaultRoomZoom, 0.25f),
                    RoomGraphOrbitCamera.MinDistance, RoomGraphOrbitCamera.MaxDistance);
                _orbit.FocusRoom(pos3, dist, immediate: immediate);
                _hasCamera = true;
                SyncCursorHoverCard();
                MarkDirty(labels: true);
                return true;
            }
            _pan = pos;
            _zoom = Mathf.Clamp(zoom, MinZoom, MaxZoom);
            _hasCamera = true;
            SyncCursorHoverCard();
            MarkDirty(labels: true);
            return true;
        }

        /// <summary>Frames one region box cleanly in the viewport (used by navigation and self-test).</summary>
        public bool FocusRegion(string regionId) => FocusRegion(regionId, immediate: false);

        internal bool FocusRegion(string regionId, bool immediate)
        {
            if (_layout == null || !_layout.RegionsById.TryGetValue(regionId, out var box)) return false;
            Vector2 size = CanvasSize();
            if (_is3D && _layout3D != null && _layout3D.RegionsById.TryGetValue(regionId, out var reg3))
            {
                float aspect = size.x / Mathf.Max(size.y, 1f);
                _orbit.FocusRegion(reg3, aspect, immediate: immediate);
                _hasCamera = true;
                SyncCursorHoverCard();
                MarkDirty(labels: true);
                return true;
            }
            float zx = (size.x * 0.78f) / Mathf.Max(box.Rect.width, 1f);
            float zy = (size.y * 0.78f) / Mathf.Max(box.Rect.height, 1f);
            _zoom = Mathf.Clamp(Mathf.Min(zx, zy), MinZoom, 2.2f);
            _pan = box.Rect.center;
            _hasCamera = true;
            MarkDirty(labels: true);
            return true;
        }

        /// <summary>Zooms around a canvas-local screen point, keeping that world point pinned under the pointer.</summary>
        internal void ZoomAt(Vector2 screenPos, float factor)
        {
            if (_is3D && _layout3D != null)
            {
                _orbit.ZoomTowardCanvasPos(screenPos, CanvasSize(), factor);
                _orbit.ClampTarget(_layout3D.WorldBounds);
                _hasCamera = true;
                MarkDirty(labels: true);
                return;
            }
            Vector2 size = CanvasSize();
            Vector2 worldBefore = ScreenToWorld(screenPos, _pan, _zoom, size);
            float nextZoom = Mathf.Clamp(_zoom * factor, MinZoom, MaxZoom);
            if (Mathf.Approximately(nextZoom, _zoom)) return;
            _zoom = nextZoom;
            _pan = worldBefore - (screenPos - size * 0.5f) / _zoom;
            _hasCamera = true;
            MarkDirty(labels: true);
        }

        /// <summary>Sets pan directly (used by dragging and pan-cost self-test).</summary>
        internal void PanByScreenDelta(Vector2 screenDelta)
        {
            if (_is3D && _layout3D != null)
            {
                Vector2 size = CanvasSize();
                _orbit.PanGround(
                    screenDelta.x / Mathf.Max(size.x, 1f),
                    screenDelta.y / Mathf.Max(size.y, 1f),
                    size.x / Mathf.Max(size.y, 1f));
                _orbit.ClampTarget(_layout3D.WorldBounds);
                _hasCamera = true;
                MarkDirty(labels: true);
                return;
            }
            _pan -= screenDelta / Mathf.Max(_zoom, 0.01f);
            _hasCamera = true;
            MarkDirty(labels: true);
        }

        /// <summary>
        /// Applies keyboard Q/E horizontal orbit in 3D using the map-viewer "grab the world" convention:
        /// positive <paramref name="rightMinusLeft"/> (E) turns the world right (camera orbits left, negative yaw).
        /// </summary>
        internal void ApplyKeyboardOrbit3D(float rightMinusLeft, float dt)
        {
            if (!_is3D || _layout3D == null || dt <= 0f) return;
            _orbit.OrbitBy(-rightMinusLeft * KeyOrbitSpeedDeg * dt, 0f);
            _hasCamera = true;
            _labelsDirty = true;
        }

        /// <summary>
        /// Applies gamepad right-stick orbit in 3D using the map-viewer "grab the world" convention:
        /// stick right (+X) turns the world right (negative yaw); stick up (+Y) tilts camera more downward (positive pitch).
        /// </summary>
        internal void ApplyRightStickOrbit3D(Vector2 rightStick, float dt)
        {
            if (!_is3D || _layout3D == null || dt <= 0f) return;
            _orbit.OrbitBy(-rightStick.x * RightStickOrbitSpeedDeg * dt, rightStick.y * RightStickOrbitSpeedDeg * 0.65f * dt);
            _hasCamera = true;
            SyncCursorHoverCard();
            _labelsDirty = true;
        }

        /// <summary>Selects a room and opens its details card (-1 clears selection).</summary>
        internal void SelectRoom(int map)
        {
            if (_model == null || !_model.RoomsByMap.ContainsKey(map)) map = -1;
            if (_selectedMap == map && (map < 0 || DetailsCardVisible)) return;
            _selectedMap = map;
            if (map >= 0) _cursorMap = map;
            UpdateDetailsCard();
            if (map >= 0)
            {
                _inputState = _searchActive ? RoomGraphInputState.Search : RoomGraphInputState.Card;
                if (!_hoverByMouse && _hoveredMap >= 0)
                {
                    _hoveredMap = -1;
                    UpdateHoverCard();
                }
            }
            else
            {
                _inputState = _searchActive ? RoomGraphInputState.Search : RoomGraphInputState.Graph;
                SyncCursorHoverCard();
            }
            UpdateHintLabel();
            MarkDirty(labels: true, scene3D: true);
        }

        /// <summary>Programmatically hovers a room at its screen position (for self-test hover picture).</summary>
        internal void HoverRoomForTest(int map)
        {
            _hoverByMouse = true;
            if (_model == null || !TryProjectRoomToCanvas(map, CanvasSize(), out Vector2 sp))
            {
                _hoveredMap = -1;
                UpdateHoverCard();
                MarkDirty(labels: true, scene3D: true);
                return;
            }
            _hoveredMap = map;
            _cursorMap = map;
            _hoverPointer = sp;
            UpdateHoverCard();
            MarkDirty(labels: true, scene3D: true);
        }

        /// <summary>Filters rooms matching <paramref name="query"/> (place name, map number, event name, level, or region).</summary>
        public static List<RoomNode> SearchRooms(RoomGraphModel? model, string? query, int limit = MaxSearchResults)
        {
            var results = new List<RoomNode>();
            if (model == null || string.IsNullOrWhiteSpace(query)) return results;
            string q = query!.Trim();
            bool hasExactMap = int.TryParse(q, out int exactMap);

            // Priority 1: exact map number match.
            if (hasExactMap && model.RoomsByMap.TryGetValue(exactMap, out var exact))
                results.Add(exact);

            // Priority 2: place name / display name starts with query.
            foreach (var r in model.Rooms)
            {
                if (results.Count >= limit) return results;
                if (hasExactMap && r.Map == exactMap) continue;
                if (r.DisplayName.StartsWith(q, StringComparison.OrdinalIgnoreCase))
                    results.Add(r);
            }

            // Priority 3: substring match on place name, region name, level, event name, or map number.
            foreach (var r in model.Rooms)
            {
                if (results.Count >= limit) return results;
                if (results.Contains(r)) continue;
                string regionName = RoomGraphRegions.ByRegionId(r.RegionId).Name;
                if (r.DisplayName.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0
                    || regionName.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0
                    || r.Level.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0
                    || r.EventName.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0
                    || r.Map.ToString().IndexOf(q, StringComparison.Ordinal) >= 0)
                {
                    results.Add(r);
                }
            }
            return results;
        }

        // ---- UI Construction --------------------------------------------------------------------------------------------

        internal bool Build(VisualElement? root)
        {
            if (root == null) return false;
            _layer = new VisualElement { name = "room-graph-layer", pickingMode = PickingMode.Position };
            _layer.style.position = Position.Absolute;
            _layer.style.left = 0; _layer.style.right = 0; _layer.style.top = 0; _layer.style.bottom = 0;
            _layer.style.backgroundColor = BgColor;
            _layer.style.flexDirection = FlexDirection.Column;
            if (Resources.Load<StyleSheet>("pc-menu") is { } style) _layer.styleSheets.Add(style);
            _layer.RegisterCallback<NavigationMoveEvent>(StopNavEvent, TrickleDown.TrickleDown);
            _layer.RegisterCallback<NavigationSubmitEvent>(StopNavEvent, TrickleDown.TrickleDown);
            _layer.RegisterCallback<NavigationCancelEvent>(StopNavEvent, TrickleDown.TrickleDown);
            _layer.RegisterCallback<AttachToPanelEvent>(e => RegisterNavBlocker(e.destinationPanel?.visualTree));
            _layer.RegisterCallback<DetachFromPanelEvent>(_ => UnregisterNavBlocker());
            UiOrder.AddFront(root, _layer); // lane B123: a front layer, never moved behind
            if (_layer.panel != null) RegisterNavBlocker(_layer.panel.visualTree);

            BuildTopBar(_layer);
            BuildCanvasArea(_layer);
            BuildSearchDropdown(_layer);
            BuildWarpBanner(root);

            Ui.Show(_layer, false);
            _built = true;
            return true;
        }

        private void BuildWarpBanner(VisualElement root)
        {
            _warpBanner = new VisualElement { name = "room-graph-warp-banner", pickingMode = PickingMode.Ignore };
            _warpBanner.style.position = Position.Absolute;
            _warpBanner.style.left = Length.Percent(50);
            _warpBanner.style.top = 18;
            _warpBanner.style.translate = new Translate(Length.Percent(-50), 0);
            _warpBanner.style.maxWidth = 640;
            _warpBanner.style.paddingLeft = 14; _warpBanner.style.paddingRight = 14;
            _warpBanner.style.paddingTop = 7; _warpBanner.style.paddingBottom = 7;
            _warpBanner.style.backgroundColor = WarpBannerBg;
            _warpBanner.style.borderTopWidth = _warpBanner.style.borderBottomWidth = _warpBanner.style.borderLeftWidth = _warpBanner.style.borderRightWidth = 1;
            _warpBanner.style.borderTopColor = _warpBanner.style.borderBottomColor = _warpBanner.style.borderLeftColor = _warpBanner.style.borderRightColor = BarBorderColor;
            _warpBanner.style.borderTopLeftRadius = _warpBanner.style.borderTopRightRadius = _warpBanner.style.borderBottomLeftRadius = _warpBanner.style.borderBottomRightRadius = 5;

            _warpBannerLabel = new Label("") { pickingMode = PickingMode.Ignore };
            _warpBannerLabel.style.fontSize = 13;
            _warpBannerLabel.style.unityFontStyleAndWeight = FontStyle.Bold;
            _warpBannerLabel.style.color = TextCream;
            _warpBannerLabel.style.whiteSpace = WhiteSpace.Normal;
            _warpBanner.Add(_warpBannerLabel);

            Ui.Show(_warpBanner, false);
            _warpBannerVisible = false;
            root.Add(_warpBanner);
        }

        private void BuildTopBar(VisualElement parent)
        {
            var bar = new VisualElement { name = "room-graph-topbar", pickingMode = PickingMode.Position };
            bar.style.flexDirection = FlexDirection.Row;
            bar.style.alignItems = Align.Center;
            bar.style.height = 46;
            bar.style.flexShrink = 0;
            bar.style.paddingLeft = 14;
            bar.style.paddingRight = 10;
            bar.style.backgroundColor = BarBgColor;
            bar.style.borderBottomWidth = 1;
            bar.style.borderBottomColor = BarBorderColor;
            parent.Add(bar);

            var title = new Label("Room graph") { pickingMode = PickingMode.Ignore };
            title.style.fontSize = 18;
            title.style.unityFontStyleAndWeight = FontStyle.Bold;
            title.style.color = TextCream;
            title.style.marginRight = 12;
            bar.Add(title);

            _statsLabel = new Label("") { pickingMode = PickingMode.Ignore };
            _statsLabel.style.fontSize = 12;
            _statsLabel.style.color = TextSub;
            _statsLabel.style.marginRight = 14;
            bar.Add(_statsLabel);

            _searchField = new TextField { name = "room-graph-search", focusable = false };
            _searchField.style.width = 195;
            _searchField.style.height = 28;
            _searchField.style.marginRight = 8;
            _searchField.style.flexShrink = 1;
            _searchField.style.marginTop = _searchField.style.marginBottom = 0;
            _searchField.style.fontSize = 13;
            _searchField.textEdition.placeholder = "Search place, level, or map #…";
            if (_searchField.Q(className: TextField.inputUssClassName) is { } searchInput)
            {
                searchInput.focusable = false;
                searchInput.style.backgroundColor = (Color)new Color32(0x16, 0x36, 0x42, 255);
                searchInput.style.color = TextCream;
                searchInput.style.borderTopWidth = searchInput.style.borderBottomWidth = searchInput.style.borderLeftWidth = searchInput.style.borderRightWidth = 1;
                searchInput.style.borderTopColor = searchInput.style.borderBottomColor = searchInput.style.borderLeftColor = searchInput.style.borderRightColor = BarBorderColor;
                searchInput.style.borderTopLeftRadius = searchInput.style.borderTopRightRadius = searchInput.style.borderBottomLeftRadius = searchInput.style.borderBottomRightRadius = 4;
                searchInput.style.paddingLeft = 8; searchInput.style.paddingRight = 8;
                searchInput.style.paddingTop = 2; searchInput.style.paddingBottom = 2;
                searchInput.style.unityTextAlign = TextAnchor.MiddleLeft;
                searchInput.style.fontSize = 13;
            }
            _searchField.RegisterCallback<PointerDownEvent>(_ => FocusSearch(fromSlash: false), TrickleDown.TrickleDown);
            _searchField.RegisterCallback<FocusOutEvent>(_ =>
            {
                if (_searchActive && !IsSearchFocused())
                {
                    SetSearchFocusable(false);
                }
            });
            _searchField.RegisterValueChangedCallback(e => OnSearchChanged(e.newValue));
            _searchField.RegisterCallback<KeyDownEvent>(e =>
            {
                if (e.keyCode == KeyCode.Return || e.keyCode == KeyCode.KeypadEnter
                    || e.keyCode == KeyCode.Escape
                    || e.keyCode == KeyCode.UpArrow || e.keyCode == KeyCode.DownArrow)
                {
                    // Handled uniformly in Update() for keyboard, virtual keyboard, and pad.
                    e.StopPropagation();
                }
                else if (e.keyCode == KeyCode.Slash && Time.frameCount <= _slashFocusFrame + 1)
                {
                    e.StopPropagation();
                }
            }, TrickleDown.TrickleDown);
            bar.Add(_searchField);

            var spacer = new VisualElement { pickingMode = PickingMode.Ignore };
            spacer.style.flexGrow = 1;
            bar.Add(spacer);

            // Legend strip (lock state + current marker; compact & flexShrink=0 so chips never overlap).
            AddLegendChip(bar, "━", EdgeHiTwoWay, "Open");
            AddLegendChip(bar, "▸", EdgeIntraOneWay, "1-way");
            AddLegendChip(bar, "━", EdgeLockedColor, "Locked");
            AddLegendChip(bar, "━", EdgeUnknownColor, "Unknown");
            AddLegendChip(bar, "◉", CurrentGold, "Current");

            _modeToggleButton = MakeBarButton(_is3D ? "2D (Tab)" : "3D (Tab)", ToggleViewMode);
            _modeToggleButton.name = "room-graph-mode-toggle";
            _modeToggleButton.style.marginLeft = 6;
            bar.Add(_modeToggleButton);

            var currentBtn = MakeBarButton("Current (C)", () => CenterOnCurrentOrFit(immediate: false));
            currentBtn.style.marginLeft = 6;
            bar.Add(currentBtn);

            var fitBtn = MakeBarButton("Fit (F)", () => FitAll(immediate: false));
            fitBtn.style.marginLeft = 6;
            bar.Add(fitBtn);

            _closeButton = new Button(Close) { name = "room-graph-close", text = "×", focusable = false };
            _closeButton.tooltip = "Close (Esc)";
            _closeButton.style.width = 30;
            _closeButton.style.height = 28;
            _closeButton.style.marginLeft = 8;
            _closeButton.style.paddingLeft = _closeButton.style.paddingRight = 0;
            _closeButton.style.paddingTop = 0; _closeButton.style.paddingBottom = 2;
            _closeButton.style.fontSize = 20;
            _closeButton.style.unityFontStyleAndWeight = FontStyle.Bold;
            _closeButton.style.color = TextSub;
            _closeButton.style.backgroundColor = (Color)new Color32(0x1c, 0x41, 0x4b, 255);
            _closeButton.style.borderTopWidth = _closeButton.style.borderBottomWidth = _closeButton.style.borderLeftWidth = _closeButton.style.borderRightWidth = 1;
            _closeButton.style.borderTopColor = _closeButton.style.borderBottomColor = _closeButton.style.borderLeftColor = _closeButton.style.borderRightColor = BarBorderColor;
            _closeButton.style.borderTopLeftRadius = _closeButton.style.borderTopRightRadius = _closeButton.style.borderBottomLeftRadius = _closeButton.style.borderBottomRightRadius = 4;
            bar.Add(_closeButton);
        }

        private static void AddLegendChip(VisualElement parent, string glyph, Color glyphColor, string caption)
        {
            var chip = new VisualElement { pickingMode = PickingMode.Ignore };
            chip.style.flexDirection = FlexDirection.Row;
            chip.style.alignItems = Align.Center;
            chip.style.flexShrink = 0;
            chip.style.marginRight = 8;
            var g = new Label(glyph) { pickingMode = PickingMode.Ignore };
            g.style.fontSize = 12;
            g.style.color = glyphColor;
            g.style.marginRight = 3;
            g.style.unityFontStyleAndWeight = FontStyle.Bold;
            var t = new Label(caption) { pickingMode = PickingMode.Ignore };
            t.style.fontSize = 11;
            t.style.color = TextSub;
            chip.Add(g);
            chip.Add(t);
            parent.Add(chip);
        }

        private static Button MakeBarButton(string text, Action onClick)
        {
            var b = new Button(onClick) { text = text, focusable = false };
            b.style.flexShrink = 0;
            b.style.height = 28;
            b.style.paddingLeft = 10; b.style.paddingRight = 10;
            b.style.paddingTop = 2; b.style.paddingBottom = 2;
            b.style.fontSize = 12;
            b.style.color = TextCream;
            b.style.backgroundColor = (Color)new Color32(0x1c, 0x41, 0x4b, 255);
            b.style.borderTopWidth = b.style.borderBottomWidth = b.style.borderLeftWidth = b.style.borderRightWidth = 1;
            b.style.borderTopColor = b.style.borderBottomColor = b.style.borderLeftColor = b.style.borderRightColor = BarBorderColor;
            b.style.borderTopLeftRadius = b.style.borderTopRightRadius = b.style.borderBottomLeftRadius = b.style.borderBottomRightRadius = 4;
            return b;
        }

        private void BuildCanvasArea(VisualElement parent)
        {
            _canvas = new VisualElement { name = "room-graph-canvas", pickingMode = PickingMode.Position };
            _canvas.style.flexGrow = 1;
            _canvas.style.position = Position.Relative;
            _canvas.style.overflow = Overflow.Hidden;
            _canvas.generateVisualContent += DrawCanvas;
            parent.Add(_canvas);

            _canvas.RegisterCallback<WheelEvent>(OnCanvasWheel);
            _canvas.RegisterCallback<PointerDownEvent>(OnCanvasPointerDown);
            _canvas.RegisterCallback<PointerMoveEvent>(OnCanvasPointerMove);
            _canvas.RegisterCallback<PointerCaptureOutEvent>(OnCanvasPointerCaptureOut);
            _canvas.RegisterCallback<PointerUpEvent>(OnCanvasPointerUp);
            _canvas.RegisterCallback<PointerLeaveEvent>(_ =>
            {
                if (_hoverByMouse && _hoveredMap >= 0)
                {
                    _hoveredMap = -1;
                    UpdateHoverCard();
                    MarkDirty(labels: true);
                }
            });

            // Pooled crisp text labels layer (region headers + zoomed room short names).
            _labelLayer = new VisualElement { name = "room-graph-labels", pickingMode = PickingMode.Ignore };
            _labelLayer.style.position = Position.Absolute;
            _labelLayer.style.left = 0; _labelLayer.style.right = 0; _labelLayer.style.top = 0; _labelLayer.style.bottom = 0;
            _canvas.Add(_labelLayer);

            // Hint strip (bottom-left; updates dynamically per state and last input device).
            _hintLabel = new Label(RoomGraphNavigation.HintText(RoomGraphInputState.Graph, PromptDevice.Keyboard))
            {
                name = "room-graph-hint",
                pickingMode = PickingMode.Ignore
            };
            _hintLabel.style.position = Position.Absolute;
            _hintLabel.style.left = 12;
            _hintLabel.style.bottom = 10;
            _hintLabel.style.paddingLeft = 10; _hintLabel.style.paddingRight = 10;
            _hintLabel.style.paddingTop = 4; _hintLabel.style.paddingBottom = 4;
            _hintLabel.style.fontSize = 11;
            _hintLabel.style.color = TextSub;
            _hintLabel.style.backgroundColor = new Color(0.06f, 0.16f, 0.21f, 0.85f);
            _hintLabel.style.borderTopWidth = _hintLabel.style.borderBottomWidth = _hintLabel.style.borderLeftWidth = _hintLabel.style.borderRightWidth = 1;
            _hintLabel.style.borderTopColor = _hintLabel.style.borderBottomColor = _hintLabel.style.borderLeftColor = _hintLabel.style.borderRightColor = new Color(0.24f, 0.44f, 0.47f, 0.7f);
            _hintLabel.style.borderTopLeftRadius = _hintLabel.style.borderTopRightRadius = _hintLabel.style.borderBottomLeftRadius = _hintLabel.style.borderBottomRightRadius = 4;
            _canvas.Add(_hintLabel);

            // Loading / error banner.
            _loadingBanner = new VisualElement { name = "room-graph-loading", pickingMode = PickingMode.Ignore };
            _loadingBanner.style.position = Position.Absolute;
            _loadingBanner.style.left = Length.Percent(50);
            _loadingBanner.style.top = Length.Percent(50);
            _loadingBanner.style.translate = new Translate(Length.Percent(-50), Length.Percent(-50));
            _loadingBanner.style.paddingLeft = 22; _loadingBanner.style.paddingRight = 22;
            _loadingBanner.style.paddingTop = 14; _loadingBanner.style.paddingBottom = 14;
            _loadingBanner.style.backgroundColor = CardBgColor;
            _loadingBanner.style.borderTopWidth = _loadingBanner.style.borderBottomWidth = _loadingBanner.style.borderLeftWidth = _loadingBanner.style.borderRightWidth = 1;
            _loadingBanner.style.borderTopColor = _loadingBanner.style.borderBottomColor = _loadingBanner.style.borderLeftColor = _loadingBanner.style.borderRightColor = BarBorderColor;
            _loadingBanner.style.borderTopLeftRadius = _loadingBanner.style.borderTopRightRadius = _loadingBanner.style.borderBottomLeftRadius = _loadingBanner.style.borderBottomRightRadius = 6;
            _loadingLabel = new Label("Loading room graph…") { pickingMode = PickingMode.Ignore };
            _loadingLabel.style.fontSize = 15;
            _loadingLabel.style.color = TextCream;
            _loadingBanner.Add(_loadingLabel);
            Ui.Show(_loadingBanner, false);
            _canvas.Add(_loadingBanner);

            BuildDetailsCard(_canvas);
            BuildHoverCard(_canvas);
        }

        private void BuildHoverCard(VisualElement parent)
        {
            _hoverCard = new VisualElement { name = "room-graph-hover", pickingMode = PickingMode.Ignore };
            _hoverCard.style.position = Position.Absolute;
            _hoverCard.style.width = 300;
            _hoverCard.style.paddingLeft = 11; _hoverCard.style.paddingRight = 11;
            _hoverCard.style.paddingTop = 8; _hoverCard.style.paddingBottom = 8;
            _hoverCard.style.backgroundColor = CardBgColor;
            _hoverCard.style.borderTopWidth = _hoverCard.style.borderBottomWidth = _hoverCard.style.borderLeftWidth = _hoverCard.style.borderRightWidth = 1;
            _hoverCard.style.borderTopColor = _hoverCard.style.borderBottomColor = _hoverCard.style.borderLeftColor = _hoverCard.style.borderRightColor = (Color)new Color32(0x6b, 0xc7, 0xb8, 255);
            _hoverCard.style.borderTopLeftRadius = _hoverCard.style.borderTopRightRadius = _hoverCard.style.borderBottomLeftRadius = _hoverCard.style.borderBottomRightRadius = 5;

            _hoverTitle = new Label("") { pickingMode = PickingMode.Ignore };
            _hoverTitle.style.fontSize = 14;
            _hoverTitle.style.unityFontStyleAndWeight = FontStyle.Bold;
            _hoverTitle.style.color = TextCream;
            _hoverTitle.style.whiteSpace = WhiteSpace.Normal;
            _hoverCard.Add(_hoverTitle);

            _hoverSub = new Label("") { pickingMode = PickingMode.Ignore };
            _hoverSub.style.fontSize = 11;
            _hoverSub.style.color = TextSub;
            _hoverSub.style.marginTop = 2;
            _hoverSub.style.whiteSpace = WhiteSpace.Normal;
            _hoverCard.Add(_hoverSub);

            _hoverExitsHeader = new Label("") { pickingMode = PickingMode.Ignore };
            _hoverExitsHeader.style.fontSize = 11;
            _hoverExitsHeader.style.unityFontStyleAndWeight = FontStyle.Bold;
            _hoverExitsHeader.style.color = TextGold;
            _hoverExitsHeader.style.marginTop = 6;
            _hoverCard.Add(_hoverExitsHeader);

            _hoverExitsBox = new VisualElement { pickingMode = PickingMode.Ignore };
            _hoverExitsBox.style.marginTop = 2;
            _hoverCard.Add(_hoverExitsBox);

            Ui.Show(_hoverCard, false);
            parent.Add(_hoverCard);
        }

        private void BuildDetailsCard(VisualElement parent)
        {
            _detailsCard = new VisualElement { name = "room-graph-details", pickingMode = PickingMode.Position };
            _detailsCard.style.position = Position.Absolute;
            _detailsCard.style.right = 12;
            _detailsCard.style.bottom = 12;
            _detailsCard.style.width = 320;
            _detailsCard.style.maxHeight = 460;
            _detailsCard.style.paddingLeft = 12; _detailsCard.style.paddingRight = 12;
            _detailsCard.style.paddingTop = 10; _detailsCard.style.paddingBottom = 10;
            _detailsCard.style.backgroundColor = CardBgColor;
            _detailsCard.style.borderTopWidth = _detailsCard.style.borderBottomWidth = _detailsCard.style.borderLeftWidth = _detailsCard.style.borderRightWidth = 1;
            _detailsCard.style.borderTopColor = _detailsCard.style.borderBottomColor = _detailsCard.style.borderLeftColor = _detailsCard.style.borderRightColor = (Color)new Color32(0xf3, 0xc7, 0x87, 220);
            _detailsCard.style.borderTopLeftRadius = _detailsCard.style.borderTopRightRadius = _detailsCard.style.borderBottomLeftRadius = _detailsCard.style.borderBottomRightRadius = 5;

            // Stop clicks/wheel inside details card from panning or zooming the canvas underneath.
            _detailsCard.RegisterCallback<PointerDownEvent>(e => e.StopPropagation());
            _detailsCard.RegisterCallback<WheelEvent>(e => e.StopPropagation());

            var header = new VisualElement { pickingMode = PickingMode.Ignore };
            header.style.flexDirection = FlexDirection.Row;
            header.style.alignItems = Align.FlexStart;
            header.style.flexShrink = 0;
            _detailsCard.Add(header);

            _detailsTitle = new Label("") { pickingMode = PickingMode.Ignore };
            _detailsTitle.style.flexGrow = 1;
            _detailsTitle.style.fontSize = 15;
            _detailsTitle.style.unityFontStyleAndWeight = FontStyle.Bold;
            _detailsTitle.style.color = TextCream;
            _detailsTitle.style.whiteSpace = WhiteSpace.Normal;
            header.Add(_detailsTitle);

            var dismiss = new Button(() => SelectRoom(-1)) { text = "×", focusable = false };
            dismiss.style.width = 22; dismiss.style.height = 22;
            dismiss.style.paddingLeft = dismiss.style.paddingRight = dismiss.style.paddingTop = dismiss.style.paddingBottom = 0;
            dismiss.style.fontSize = 15;
            dismiss.style.color = TextSub;
            dismiss.style.backgroundColor = Color.clear;
            dismiss.style.borderTopWidth = dismiss.style.borderBottomWidth = dismiss.style.borderLeftWidth = dismiss.style.borderRightWidth = 0;
            header.Add(dismiss);

            _detailsMeta = new Label("") { pickingMode = PickingMode.Ignore };
            _detailsMeta.style.fontSize = 12;
            _detailsMeta.style.color = TextSub;
            _detailsMeta.style.marginTop = 3;
            _detailsMeta.style.marginBottom = 6;
            _detailsMeta.style.whiteSpace = WhiteSpace.Normal;
            _detailsMeta.style.flexShrink = 0;
            _detailsCard.Add(_detailsMeta);

            // Warp controls: optional entrance picker (only when >1 known entrance), Warp here button, refusal reason.
            _detailsWarpBox = new VisualElement { name = "room-graph-warp-box", pickingMode = PickingMode.Position };
            _detailsWarpBox.style.marginTop = 2;
            _detailsWarpBox.style.marginBottom = 6;
            _detailsWarpBox.style.paddingTop = 6;
            _detailsWarpBox.style.paddingBottom = 6;
            _detailsWarpBox.style.flexShrink = 0;
            _detailsWarpBox.style.borderTopWidth = 1;
            _detailsWarpBox.style.borderBottomWidth = 1;
            _detailsWarpBox.style.borderTopColor = _detailsWarpBox.style.borderBottomColor = new Color(0.24f, 0.44f, 0.48f, 0.55f);
            _detailsCard.Add(_detailsWarpBox);

            _detailsEntranceRow = new VisualElement { name = "room-graph-entrance-row", pickingMode = PickingMode.Position };
            _detailsEntranceRow.style.flexDirection = FlexDirection.Row;
            _detailsEntranceRow.style.alignItems = Align.Center;
            _detailsEntranceRow.style.marginBottom = 6;
            _detailsEntranceRow.style.paddingLeft = 5; _detailsEntranceRow.style.paddingRight = 4;
            _detailsEntranceRow.style.paddingTop = 2; _detailsEntranceRow.style.paddingBottom = 2;
            _detailsEntranceRow.style.borderTopWidth = _detailsEntranceRow.style.borderBottomWidth = _detailsEntranceRow.style.borderLeftWidth = _detailsEntranceRow.style.borderRightWidth = 1;
            _detailsEntranceRow.style.borderTopColor = _detailsEntranceRow.style.borderBottomColor = _detailsEntranceRow.style.borderLeftColor = _detailsEntranceRow.style.borderRightColor = Color.clear;
            _detailsEntranceRow.style.borderTopLeftRadius = _detailsEntranceRow.style.borderTopRightRadius = _detailsEntranceRow.style.borderBottomLeftRadius = _detailsEntranceRow.style.borderBottomRightRadius = 4;
            _detailsEntranceRow.style.flexShrink = 0;
            var entCaption = new Label("Entrance") { pickingMode = PickingMode.Ignore };
            entCaption.style.fontSize = 12;
            entCaption.style.color = TextSub;
            entCaption.style.flexGrow = 1;
            _detailsEntranceRow.Add(entCaption);
            var prevEnt = MakeSmallStepButton("◀", () => StepEntrance(-1));
            _detailsEntranceRow.Add(prevEnt);
            _detailsEntranceLabel = new Label("0") { name = "room-graph-entrance-value", pickingMode = PickingMode.Ignore };
            _detailsEntranceLabel.style.fontSize = 12;
            _detailsEntranceLabel.style.unityFontStyleAndWeight = FontStyle.Bold;
            _detailsEntranceLabel.style.color = TextCream;
            _detailsEntranceLabel.style.minWidth = 54;
            _detailsEntranceLabel.style.unityTextAlign = TextAnchor.MiddleCenter;
            _detailsEntranceRow.Add(_detailsEntranceLabel);
            var nextEnt = MakeSmallStepButton("▶", () => StepEntrance(1));
            _detailsEntranceRow.Add(nextEnt);
            Ui.Show(_detailsEntranceRow, false);
            _detailsWarpBox.Add(_detailsEntranceRow);

            // Outer focus ring wrapper stays full-brightness even when _detailsWarpButton is disabled/greyed.
            _detailsWarpFocusWrap = new VisualElement { name = "room-graph-warp-focus", pickingMode = PickingMode.Ignore };
            _detailsWarpFocusWrap.style.flexShrink = 0;
            _detailsWarpFocusWrap.style.paddingLeft = _detailsWarpFocusWrap.style.paddingRight = _detailsWarpFocusWrap.style.paddingTop = _detailsWarpFocusWrap.style.paddingBottom = 1;
            _detailsWarpFocusWrap.style.borderTopWidth = _detailsWarpFocusWrap.style.borderBottomWidth = _detailsWarpFocusWrap.style.borderLeftWidth = _detailsWarpFocusWrap.style.borderRightWidth = 2;
            _detailsWarpFocusWrap.style.borderTopColor = _detailsWarpFocusWrap.style.borderBottomColor = _detailsWarpFocusWrap.style.borderLeftColor = _detailsWarpFocusWrap.style.borderRightColor = Color.clear;
            _detailsWarpFocusWrap.style.borderTopLeftRadius = _detailsWarpFocusWrap.style.borderTopRightRadius = _detailsWarpFocusWrap.style.borderBottomLeftRadius = _detailsWarpFocusWrap.style.borderBottomRightRadius = 5;

            _detailsWarpButton = new Button(OnWarpClicked) { name = "room-graph-warp", text = "Warp here", focusable = false };
            _detailsWarpButton.style.height = 28;
            _detailsWarpButton.style.flexShrink = 0;
            _detailsWarpButton.style.fontSize = 13;
            _detailsWarpButton.style.unityFontStyleAndWeight = FontStyle.Bold;
            _detailsWarpButton.style.color = TextGold;
            _detailsWarpButton.style.backgroundColor = WarpAccentBg;
            _detailsWarpButton.style.borderTopWidth = _detailsWarpButton.style.borderBottomWidth = _detailsWarpButton.style.borderLeftWidth = _detailsWarpButton.style.borderRightWidth = 1;
            _detailsWarpButton.style.borderTopColor = _detailsWarpButton.style.borderBottomColor = _detailsWarpButton.style.borderLeftColor = _detailsWarpButton.style.borderRightColor = WarpAccentBorder;
            _detailsWarpButton.style.borderTopLeftRadius = _detailsWarpButton.style.borderTopRightRadius = _detailsWarpButton.style.borderBottomLeftRadius = _detailsWarpButton.style.borderBottomRightRadius = 4;
            _detailsWarpButton.style.marginLeft = _detailsWarpButton.style.marginRight = _detailsWarpButton.style.marginTop = _detailsWarpButton.style.marginBottom = 0;
            _detailsWarpFocusWrap.Add(_detailsWarpButton);
            _detailsWarpBox.Add(_detailsWarpFocusWrap);

            _detailsWarpReason = new Label("") { name = "room-graph-warp-reason", pickingMode = PickingMode.Ignore };
            _detailsWarpReason.style.fontSize = 11;
            _detailsWarpReason.style.color = WarpErrorRed;
            _detailsWarpReason.style.marginTop = 4;
            _detailsWarpReason.style.whiteSpace = WhiteSpace.Normal;
            _detailsWarpReason.style.flexShrink = 0;
            Ui.Show(_detailsWarpReason, false);
            _detailsWarpBox.Add(_detailsWarpReason);

            _detailsScroll = new ScrollView(ScrollViewMode.Vertical);
            _detailsScroll.horizontalScrollerVisibility = ScrollerVisibility.Hidden;
            _detailsScroll.style.flexShrink = 1;
            _detailsScroll.style.minHeight = 0;
            _detailsCard.Add(_detailsScroll);

            _detailsLinksBox = new VisualElement { pickingMode = PickingMode.Ignore };
            _detailsScroll.Add(_detailsLinksBox);

            _detailsWarpWarning = new Label(WarpWarningText)
            {
                name = "room-graph-warp-warning",
                pickingMode = PickingMode.Ignore
            };
            _detailsWarpWarning.style.fontSize = 10;
            _detailsWarpWarning.style.color = TextSub;
            _detailsWarpWarning.style.marginTop = 6;
            _detailsWarpWarning.style.paddingTop = 5;
            _detailsWarpWarning.style.borderTopWidth = 1;
            _detailsWarpWarning.style.borderTopColor = new Color(0.24f, 0.44f, 0.48f, 0.45f);
            _detailsWarpWarning.style.whiteSpace = WhiteSpace.Normal;
            _detailsWarpWarning.style.flexShrink = 0;
            _detailsCard.Add(_detailsWarpWarning);

            Ui.Show(_detailsCard, false);
            parent.Add(_detailsCard);
        }

        private static Button MakeSmallStepButton(string text, Action onClick)
        {
            var b = new Button(onClick) { text = text, focusable = false };
            b.style.width = 24; b.style.height = 22;
            b.style.paddingLeft = b.style.paddingRight = b.style.paddingTop = b.style.paddingBottom = 0;
            b.style.marginLeft = b.style.marginRight = b.style.marginTop = b.style.marginBottom = 0;
            b.style.fontSize = 11;
            b.style.color = TextCream;
            b.style.backgroundColor = (Color)new Color32(0x1c, 0x41, 0x4b, 255);
            b.style.borderTopWidth = b.style.borderBottomWidth = b.style.borderLeftWidth = b.style.borderRightWidth = 1;
            b.style.borderTopColor = b.style.borderBottomColor = b.style.borderLeftColor = b.style.borderRightColor = BarBorderColor;
            b.style.borderTopLeftRadius = b.style.borderTopRightRadius = b.style.borderBottomLeftRadius = b.style.borderBottomRightRadius = 3;
            return b;
        }

        private void BuildSearchDropdown(VisualElement parent)
        {
            _searchDropdown = new VisualElement { name = "room-graph-search-results", pickingMode = PickingMode.Position };
            _searchDropdown.style.position = Position.Absolute;
            _searchDropdown.style.left = 290;
            _searchDropdown.style.top = 46;
            _searchDropdown.style.width = 330;
            _searchDropdown.style.maxHeight = 290;
            _searchDropdown.style.paddingTop = 4; _searchDropdown.style.paddingBottom = 4;
            _searchDropdown.style.backgroundColor = CardBgColor;
            _searchDropdown.style.borderTopWidth = _searchDropdown.style.borderBottomWidth = _searchDropdown.style.borderLeftWidth = _searchDropdown.style.borderRightWidth = 1;
            _searchDropdown.style.borderTopColor = _searchDropdown.style.borderBottomColor = _searchDropdown.style.borderLeftColor = _searchDropdown.style.borderRightColor = BarBorderColor;
            _searchDropdown.style.borderBottomLeftRadius = _searchDropdown.style.borderBottomRightRadius = 5;
            _searchDropdown.RegisterCallback<PointerDownEvent>(e => e.StopPropagation());
            Ui.Show(_searchDropdown, false);
            parent.Add(_searchDropdown);
        }

        // ---- Search -----------------------------------------------------------------------------------------------------

        private void StopNavEvent(EventBase e)
        {
            if (_open) e.StopPropagation();
        }

        private void RegisterNavBlocker(VisualElement? visualTree)
        {
            if (visualTree == _navRoot) return;
            UnregisterNavBlocker();
            _navRoot = visualTree;
            if (_navRoot == null) return;
            _navRoot.RegisterCallback<NavigationMoveEvent>(StopNavEvent, TrickleDown.TrickleDown);
            _navRoot.RegisterCallback<NavigationSubmitEvent>(StopNavEvent, TrickleDown.TrickleDown);
            _navRoot.RegisterCallback<NavigationCancelEvent>(StopNavEvent, TrickleDown.TrickleDown);
        }

        private void UnregisterNavBlocker()
        {
            if (_navRoot == null) return;
            _navRoot.UnregisterCallback<NavigationMoveEvent>(StopNavEvent, TrickleDown.TrickleDown);
            _navRoot.UnregisterCallback<NavigationSubmitEvent>(StopNavEvent, TrickleDown.TrickleDown);
            _navRoot.UnregisterCallback<NavigationCancelEvent>(StopNavEvent, TrickleDown.TrickleDown);
            _navRoot = null;
        }

        private void SetSearchFocusable(bool focusable) => FfxuKeys.SetInputFocusable(_searchField, focusable);

        internal void FocusSearch(bool fromSlash = false)
        {
            if (_searchField == null) return;
            SetSearchFocusable(true);
            _searchActive = true;
            _inputState = RoomGraphInputState.Search;
            _navRepeat.Reset();
            if (fromSlash) _slashFocusFrame = Time.frameCount;
            _searchField.Focus();
            int len = (_searchField.value ?? "").Length;
            _searchField.SelectRange(0, len);
            if (_searchMatches.Count > 0 && _searchDropdown != null)
                Ui.Show(_searchDropdown, true);
            UpdateHintLabel();
        }

        internal void CancelSearch()
        {
            ClearSearch();
            _inputState = DetailsCardVisible ? RoomGraphInputState.Card : RoomGraphInputState.Graph;
            _navRepeat.Reset();
            if (!DetailsCardVisible) SyncCursorHoverCard();
            UpdateHintLabel();
        }

        internal void StepSearchMatch(int delta)
        {
            if (_searchMatches.Count == 0) return;
            _searchMatchIndex = RoomGraphNavigation.StepIndex(_searchMatchIndex, delta, _searchMatches.Count);
            UpdateSearchRowVisuals();
        }

        internal bool ConfirmSearchMatch()
        {
            if (_searchMatches.Count == 0) return false;
            int idx = Mathf.Clamp(_searchMatchIndex, 0, _searchMatches.Count - 1);
            JumpToSearchMatch(_searchMatches[idx]);
            return true;
        }

        internal void SetSearchQueryForTest(string query)
        {
            _searchField?.SetValueWithoutNotify(query);
            OnSearchChanged(query);
        }

        private void OnSearchChanged(string? query)
        {
            if (_slashFocusFrame >= 0 && Time.frameCount <= _slashFocusFrame + 1
                && string.Equals(query, "/", StringComparison.Ordinal))
            {
                _searchField?.SetValueWithoutNotify("");
                return;
            }

            _searchMatches.Clear();
            _searchRowButtons.Clear();
            _searchRowBaseTexts.Clear();
            _searchMatchIndex = -1;
            if (_searchDropdown == null) return;
            _searchDropdown.Clear();
            if (string.IsNullOrWhiteSpace(query) || _model == null)
            {
                Ui.Show(_searchDropdown, false);
                return;
            }
            var found = SearchRooms(_model, query, MaxSearchResults);
            _searchMatches.AddRange(found);
            if (_searchMatches.Count == 0)
            {
                var none = new Label("No matching rooms") { pickingMode = PickingMode.Ignore };
                none.style.fontSize = 12;
                none.style.color = TextSub;
                none.style.paddingLeft = 10; none.style.paddingTop = 5; none.style.paddingBottom = 5;
                _searchDropdown.Add(none);
            }
            else
            {
                _searchMatchIndex = 0;
                for (int i = 0; i < _searchMatches.Count; i++)
                {
                    int rowIdx = i;
                    var room = _searchMatches[i];
                    var row = new Button(() => JumpToSearchMatch(room)) { focusable = false };
                    string region = RoomGraphRegions.ByRegionId(room.RegionId).Name;
                    string baseText = $"#{room.Map}  {room.DisplayName}  ({region})";
                    row.text = baseText;
                    row.style.unityTextAlign = TextAnchor.MiddleLeft;
                    row.style.fontSize = 12;
                    row.style.color = TextCream;
                    row.style.backgroundColor = Color.clear;
                    row.style.borderTopWidth = row.style.borderBottomWidth = row.style.borderLeftWidth = row.style.borderRightWidth = 0;
                    row.style.paddingLeft = 10; row.style.paddingRight = 10;
                    row.style.paddingTop = 4; row.style.paddingBottom = 4;
                    row.style.marginTop = row.style.marginBottom = row.style.marginLeft = row.style.marginRight = 0;
                    row.RegisterCallback<PointerEnterEvent>(_ =>
                    {
                        if (_searchMatchIndex != rowIdx)
                        {
                            _searchMatchIndex = rowIdx;
                            UpdateSearchRowVisuals();
                        }
                    });
                    _searchDropdown.Add(row);
                    _searchRowButtons.Add(row);
                    _searchRowBaseTexts.Add(baseText);
                }
                UpdateSearchRowVisuals();
            }
            // Align dropdown horizontally under the search field once laid out.
            if (_searchField != null && !float.IsNaN(_searchField.layout.x) && _searchField.layout.x > 0)
                _searchDropdown.style.left = _searchField.layout.x;
            Ui.Show(_searchDropdown, true);
        }

        private void UpdateSearchRowVisuals()
        {
            for (int i = 0; i < _searchRowButtons.Count; i++)
            {
                bool focused = i == _searchMatchIndex;
                var btn = _searchRowButtons[i];
                btn.text = focused ? ("▸ " + _searchRowBaseTexts[i]) : _searchRowBaseTexts[i];
                btn.style.backgroundColor = focused ? RowFocusBg : Color.clear;
                btn.style.color = focused ? TextGold : TextCream;
            }
        }

        private void JumpToSearchMatch(RoomNode room)
        {
            ClearSearch();
            _cursorMap = room.Map;
            _hoverByMouse = false;
            _hoveredMap = -1;
            UpdateHoverCard();
            CenterOnRoom(room.Map, Mathf.Max(_zoom, 1.35f));
            SelectRoom(room.Map);
        }

        private void ClearSearch()
        {
            _searchActive = false;
            _searchMatches.Clear();
            _searchRowButtons.Clear();
            _searchRowBaseTexts.Clear();
            _searchMatchIndex = -1;
            if (_searchField != null)
            {
                _searchField.SetValueWithoutNotify("");
                _searchField.Blur();
                SetSearchFocusable(false);
            }
            if (_searchDropdown != null)
            {
                _searchDropdown.Clear();
                Ui.Show(_searchDropdown, false);
            }
        }

        // ---- Pointer & Wheel Input on Canvas ----------------------------------------------------------------------------

        private void OnCanvasWheel(WheelEvent e)
        {
            if (_layout == null) return;
            float factor = e.delta.y < 0 ? 1.15f : (1f / 1.15f);
            ZoomAt(e.localMousePosition, factor);
            e.StopPropagation();
        }

        private void OnCanvasPointerDown(PointerDownEvent e)
        {
            if (!HandleCanvasPointerDown(e.button, e.localPosition, e.pointerId)) return;
            _canvas?.CapturePointer(e.pointerId);
            e.StopPropagation();
        }

        private void OnCanvasPointerMove(PointerMoveEvent e)
        {
            if (HandleCanvasPointerMove(e.localPosition, e.pointerId, e.deltaPosition, e.pressedButtons))
                e.StopPropagation();
        }

        private void OnCanvasPointerCaptureOut(PointerCaptureOutEvent e)
        {
            if (_dragging && e.pointerId == _dragPointerId) CancelCanvasDrag();
        }

        private void OnCanvasPointerUp(PointerUpEvent e)
        {
            if (!HandleCanvasPointerUp(e.button, e.localPosition, e.pointerId)) return;
            _canvas?.ReleasePointer(e.pointerId);
            e.StopPropagation();
        }

        /// <summary>
        /// Begins a canvas pointer interaction (map-viewer convention, lane B147):
        /// in 3D, left-drag (0) and middle-drag (2) pan on the ground plane, right-drag (1) orbits;
        /// in 2D, left-drag (0) and middle-drag (2) pan, right-drag (1) is ignored.
        /// </summary>
        internal bool HandleCanvasPointerDown(int button, Vector2 localPos, int pointerId = 0)
        {
            if (button != 0 && button != 2 && !(button == 1 && _is3D)) return false;
            _searchActive = false;
            _searchField?.Blur();
            SetSearchFocusable(false);
            if (_searchDropdown != null) Ui.Show(_searchDropdown, false);
            if (_inputState == RoomGraphInputState.Search)
            {
                _inputState = DetailsCardVisible ? RoomGraphInputState.Card : RoomGraphInputState.Graph;
                UpdateHintLabel();
            }
            _dragging = true;
            _dragMoved = false;
            _dragOrbit3D = _is3D && button == 1;
            _dragStartPointer = localPos;
            _dragPrevPointer = localPos;
            _dragStartPan = _pan;
            _dragPointerId = pointerId;
            return true;
        }

        /// <summary>
        /// Continues a canvas drag or updates hover. Returns true when an active drag consumed the move.
        /// Map-viewer "grab the world" directions in 3D:
        /// - pan (left/middle drag): keeps the ground point under the pointer pinned while dragging;
        /// - orbit (right drag): drag right (+X) turns the world right (camera goes left, negative yaw);
        ///   drag up (-Y in canvas coords) tilts the far side away (camera looks more downward, positive pitch).
        /// </summary>
        internal bool HandleCanvasPointerMove(
            Vector2 localPos, int pointerId = 0, Vector2 deltaPosition = default, int pressedButtons = -1)
        {
            if (_layout == null) return false;
            // A move with no button held means the release never reached us (focus lost mid-drag, or the
            // capture was taken away): end the drag instead of panning or orbiting on a plain hover.
            if (_dragging && pointerId == _dragPointerId && pressedButtons == 0) CancelCanvasDrag();
            if (_dragging && pointerId == _dragPointerId)
            {
                bool wasMoved = _dragMoved;
                Vector2 prevPointer = _dragPrevPointer;
                Vector2 totalDelta = localPos - _dragStartPointer;
                Vector2 stepDelta = localPos - prevPointer;
                _dragPrevPointer = localPos;
                if (!_dragMoved && totalDelta.sqrMagnitude >= DragThresholdPx * DragThresholdPx) _dragMoved = true;
                if (_dragMoved)
                {
                    if (_is3D && _layout3D != null)
                    {
                        if (_dragOrbit3D)
                        {
                            _orbit.OrbitBy(-stepDelta.x * MouseOrbitYawDegPerPx, -stepDelta.y * MouseOrbitPitchDegPerPx);
                        }
                        else
                        {
                            // On the frame we cross the drag threshold, anchor from _dragStartPointer so the grabbed
                            // ground point does not slip during the initial DragThresholdPx movement.
                            _orbit.PanGroundDrag(wasMoved ? prevPointer : _dragStartPointer, localPos, CanvasSize());
                            _orbit.ClampTarget(_layout3D.WorldBounds);
                        }
                        _hasCamera = true;
                        if (_hoveredMap >= 0) { _hoveredMap = -1; UpdateHoverCard(); MarkDirty(labels: true, scene3D: true); }
                        else _labelsDirty = true;
                    }
                    else
                    {
                        _pan = _dragStartPan - totalDelta / Mathf.Max(_zoom, 0.01f);
                        _hasCamera = true;
                        if (_hoveredMap >= 0) { _hoveredMap = -1; UpdateHoverCard(); }
                        MarkDirty(labels: true);
                    }
                }
                return true;
            }

            // Mouse move hands selection back to hover (ignore zero-delta layout events).
            if (!_hoverByMouse && deltaPosition.sqrMagnitude < 0.01f) return false;
            _hoverByMouse = true;
            if (_promptDevice != PromptDevice.Keyboard)
            {
                _promptDevice = PromptDevice.Keyboard;
                UpdateHintLabel();
            }

            Vector2 size = CanvasSize();
            int hit;
            if (_is3D && _layout3D != null)
            {
                hit = _orbit.FindRoomAtCanvasPos(_layout3D, localPos, size, maxScreenRadiusPx: 18f);
            }
            else
            {
                Vector2 world = ScreenToWorld(localPos, _pan, _zoom, size);
                float hitRadiusWorld = Mathf.Max(14f / Mathf.Max(_zoom, 0.1f), 10f);
                hit = _layout.FindRoomAt(world, hitRadiusWorld);
            }
            _hoverPointer = localPos;
            if (hit >= 0) _cursorMap = hit;
            if (hit != _hoveredMap)
            {
                _hoveredMap = hit;
                UpdateHoverCard();
                MarkDirty(labels: true, scene3D: true);
            }
            else if (_hoveredMap >= 0)
            {
                PositionHoverCard();
            }
            return false;
        }

        /// <summary>Ends a canvas drag without a click (lost release or capture), releasing the pointer capture.</summary>
        internal void CancelCanvasDrag()
        {
            if (!_dragging) return;
            int id = _dragPointerId;
            _dragging = false;
            _dragOrbit3D = false;
            _dragPointerId = -1;
            if (id >= 0 && _canvas != null && _canvas.HasPointerCapture(id)) _canvas.ReleasePointer(id);
        }

        /// <summary>Finishes a canvas pointer interaction; a left click without movement selects the room under the pointer.</summary>
        internal bool HandleCanvasPointerUp(int button, Vector2 localPos, int pointerId = 0)
        {
            if (!_dragging || pointerId != _dragPointerId) return false;
            _dragging = false;
            _dragOrbit3D = false;
            _dragPointerId = -1;
            if (!_dragMoved && button == 0 && _layout != null)
            {
                int hit;
                if (_is3D && _layout3D != null)
                {
                    hit = _orbit.FindRoomAtCanvasPos(_layout3D, localPos, CanvasSize(), maxScreenRadiusPx: 20f);
                }
                else
                {
                    Vector2 world = ScreenToWorld(localPos, _pan, _zoom, CanvasSize());
                    float hitRadiusWorld = Mathf.Max(15f / Mathf.Max(_zoom, 0.1f), 11f);
                    hit = _layout.FindRoomAt(world, hitRadiusWorld);
                }
                SelectRoom(hit);
            }
            return true;
        }

        // ---- Hover & Details Cards --------------------------------------------------------------------------------------

        private void UpdateStatsLabel()
        {
            if (_statsLabel == null || _model == null || _layout == null) return;
            string storyPart = _liveState.StoryProgress >= 0 ? $" · story {_liveState.StoryProgress}" : "";
            Ui.Text(_statsLabel, $"{_model.Rooms.Count} rooms · {_model.Edges.Count} edges · {_layout.Regions.Count} regions{storyPart}");
        }

        private Color ExitLockColor(ExitLockState state, bool twoWay, bool outgoing)
        {
            if (state == ExitLockState.Locked) return EdgeLockedColor;
            if (state == ExitLockState.Unknown) return EdgeUnknownColor;
            return twoWay ? EdgeHiTwoWay : (outgoing ? EdgeHiOutOneWay : EdgeHiInOneWay);
        }

        private static string ExitLockShortTag(ExitLockState state) => state switch
        {
            ExitLockState.Open => "Open",
            ExitLockState.Locked => "Locked",
            _ => "Unknown",
        };

        private void UpdateHoverCard()
        {
            if (_hoverCard == null || _hoverTitle == null || _hoverSub == null || _hoverExitsHeader == null || _hoverExitsBox == null)
                return;
            if (_hoveredMap < 0 || _model == null || !_model.RoomsByMap.TryGetValue(_hoveredMap, out var room))
            {
                Ui.Show(_hoverCard, false);
                return;
            }
            string regionName = RoomGraphRegions.ByRegionId(room.RegionId).Name;
            string? staticRefusal = _liveState.RefusalOf(room.Map);
            string badge = room.Map == _currentMap
                ? "  [Current]"
                : (staticRefusal != null ? "  [Warp refused]" : "");
            Ui.Text(_hoverTitle, room.DisplayName + badge);
            _hoverTitle.style.color = room.Map == _currentMap
                ? TextGold
                : (staticRefusal != null ? WarpErrorRed : TextCream);

            string visitText = _liveState.VisitSummaryOf(room.Map);
            string airshipText = AirshipDestinationTable.FormatForRegion(room.RegionId, _liveState.AirshipDestinations);
            string sub = $"Map {room.Map}  ·  {room.Level}  ·  {regionName}\n{visitText}";
            if (airshipText.Length > 0) sub += $"  ·  Airship: {airshipText}";
            if (staticRefusal != null) sub += $"\nRefused: {staticRefusal}";
            Ui.Text(_hoverSub, sub);

            _hoverExitsBox.Clear();
            int totalExits = room.Exits.Length + room.ExternalExits.Length;
            Ui.Text(_hoverExitsHeader, totalExits > 0 ? $"Exits ({totalExits}):" : "No script exits");
            int shown = 0;
            for (int i = 0; i < room.Exits.Length && shown < MaxHoverExits; i++)
            {
                int target = room.Exits[i];
                if (!_model.RoomsByMap.TryGetValue(target, out var dest)) continue;
                bool twoWay = Array.BinarySearch(dest.Exits, room.Map) >= 0;
                string arrow = twoWay ? "↔" : "→";
                string cross = !string.Equals(dest.RegionId, room.RegionId, StringComparison.Ordinal)
                    ? $" [{RoomGraphRegions.ByRegionId(dest.RegionId).Name}]"
                    : "";
                var cond = _model.GetExitCondition(room.Map, target);
                var lockState = cond.Evaluate(_liveState.StoryProgress);
                var line = new Label($"{arrow} #{target} {dest.DisplayName}{cross}  [{ExitLockShortTag(lockState)}]") { pickingMode = PickingMode.Ignore };
                line.style.fontSize = 11;
                line.style.color = ExitLockColor(lockState, twoWay, outgoing: true);
                line.style.whiteSpace = WhiteSpace.Normal;
                line.style.marginTop = 1;
                _hoverExitsBox.Add(line);
                shown++;
            }
            for (int i = 0; i < room.ExternalExits.Length && shown < MaxHoverExits; i++)
            {
                int target = room.ExternalExits[i];
                var cond = _model.GetExitCondition(room.Map, target);
                var lockState = cond.Evaluate(_liveState.StoryProgress);
                var line = new Label($"→ #{target} (non-field event)  [{ExitLockShortTag(lockState)}]") { pickingMode = PickingMode.Ignore };
                line.style.fontSize = 11;
                line.style.color = lockState == ExitLockState.Locked ? EdgeLockedColor : TextSub;
                line.style.marginTop = 1;
                _hoverExitsBox.Add(line);
                shown++;
            }
            if (totalExits > shown)
            {
                var more = new Label($"… +{totalExits - shown} more (click room for full list)") { pickingMode = PickingMode.Ignore };
                more.style.fontSize = 11;
                more.style.color = TextSub;
                more.style.marginTop = 2;
                _hoverExitsBox.Add(more);
            }

            Ui.Show(_hoverCard, true);
            PositionHoverCard();
        }

        private void PositionHoverCard()
        {
            if (_hoverCard == null) return;
            Vector2 size = CanvasSize();
            float cardW = 300f;
            float estH = 95f + (_hoverExitsBox != null ? _hoverExitsBox.childCount * 17f : 0f);
            // Offset cleanly clear of the node dot and its short-name label below it.
            float x = _hoverPointer.x + 22f;
            float y = _hoverPointer.y - estH - 18f;
            if (y < 10f) y = _hoverPointer.y + 30f;
            if (x + cardW > size.x - 10f) x = _hoverPointer.x - cardW - 22f;
            if (y + estH > size.y - 10f) y = size.y - estH - 10f;
            // Avoid overlapping the bottom-right details card when both are visible.
            if (DetailsCardVisible && x + cardW > size.x - 344f && y + estH > size.y - 320f)
            {
                float altX = _hoverPointer.x - cardW - 24f;
                if (altX >= 10f) x = altX;
                else y = Mathf.Max(10f, size.y - 340f - estH);
            }
            x = Mathf.Clamp(x, 10f, Mathf.Max(10f, size.x - cardW - 10f));
            y = Mathf.Clamp(y, 10f, Mathf.Max(10f, size.y - estH - 10f));
            _hoverCard.style.left = x;
            _hoverCard.style.top = y;
        }

        private void UpdateDetailsCard()
        {
            if (_detailsCard == null || _detailsTitle == null || _detailsMeta == null || _detailsLinksBox == null)
                return;
            if (_selectedMap < 0 || _model == null || !_model.RoomsByMap.TryGetValue(_selectedMap, out var room))
            {
                ClearCardRows();
                Ui.Show(_detailsCard, false);
                return;
            }
            string regionName = RoomGraphRegions.ByRegionId(room.RegionId).Name;
            string? staticRefusal = _liveState.RefusalOf(room.Map);
            string badge = room.Map == _currentMap
                ? "  [Current room]"
                : (staticRefusal != null ? "  [Warp refused]" : "");
            Ui.Text(_detailsTitle, room.DisplayName + badge);
            _detailsTitle.style.color = room.Map == _currentMap
                ? TextGold
                : (staticRefusal != null ? WarpErrorRed : TextCream);

            string visitLine = _liveState.VisitSummaryOf(room.Map);
            string storyLine = _liveState.StoryProgress >= 0 ? $" · Story {_liveState.StoryProgress}" : "";
            string airshipUnlocked = AirshipDestinationTable.FormatForRegion(room.RegionId, _liveState.AirshipDestinations);
            string meta = $"Map {room.Map} ({room.EventName})\nLevel: {room.Level}\nRegion: {regionName}\nStatus: {visitLine}{storyLine}";
            if (airshipUnlocked.Length > 0) meta += $"\nAirship unlocked: {airshipUnlocked}";
            if (staticRefusal != null) meta += $"\nNative refusal: {staticRefusal}";
            Ui.Text(_detailsMeta, meta);

            _availableEntrances = RoomWarpRules.PickerEntrances(room);
            _selectedEntrance = RoomWarpRules.DefaultEntrance(room);
            UpdateEntrancePickerUi();
            _warpRefusalValid = false;
            RefreshWarpButtonState();

            ClearCardRows();
            if (_availableEntrances.Length > 1 && _detailsEntranceRow != null)
            {
                _cardRows.Add(new RoomGraphCardRow(RoomGraphCardRowKind.Entrance));
                _cardRowElements.Add(_detailsEntranceRow);
                _cardRowBaseTexts.Add("");
            }
            if (_detailsWarpFocusWrap != null)
            {
                _cardRows.Add(new RoomGraphCardRow(RoomGraphCardRowKind.Warp));
                _cardRowElements.Add(_detailsWarpFocusWrap);
                _cardRowBaseTexts.Add("");
            }

            _detailsLinksBox.Clear();
            AddDetailsSection("Exits", room.Exits, room, outgoing: true);
            if (room.ExternalExits.Length > 0)
            {
                AddDetailsHeader($"Other script jumps ({room.ExternalExits.Length})");
                foreach (int ext in room.ExternalExits)
                {
                    var cond = _model.GetExitCondition(room.Map, ext);
                    var lockState = cond.Evaluate(_liveState.StoryProgress);
                    var lbl = new Label($"→ #{ext} (non-field / cutscene event)  [{ExitLockShortTag(lockState)}]") { pickingMode = PickingMode.Ignore };
                    lbl.style.fontSize = 11;
                    lbl.style.color = lockState == ExitLockState.Locked ? EdgeLockedColor : TextSub;
                    lbl.style.marginTop = 2;
                    _detailsLinksBox.Add(lbl);
                }
            }

            // One-way incoming rooms (two-way neighbours already listed under Exits with ↔).
            var oneWayIn = new List<int>();
            foreach (int src in room.Incoming)
                if (Array.BinarySearch(room.Exits, src) < 0) oneWayIn.Add(src);
            if (oneWayIn.Count > 0) AddDetailsSection("One-way incoming", oneWayIn, room, outgoing: false);

            _cardRowIndex = RoomGraphNavigation.DefaultCardRowIndex(_cardRows);
            Ui.Show(_detailsCard, true);
            UpdateCardFocusVisuals();
        }

        private void ClearCardRows()
        {
            _cardRows.Clear();
            _cardRowElements.Clear();
            _cardRowBaseTexts.Clear();
            _cardRowIndex = -1;
        }

        internal void StepCardRow(int delta)
        {
            if (_cardRows.Count == 0) return;
            _cardRowIndex = RoomGraphNavigation.StepIndex(_cardRowIndex, delta, _cardRows.Count);
            UpdateCardFocusVisuals();
            if ((uint)_cardRowIndex < (uint)_cardRowElements.Count
                && _cardRows[_cardRowIndex].Kind == RoomGraphCardRowKind.Link
                && _detailsScroll?.panel != null)
            {
                _detailsScroll.ScrollToIfChild(_cardRowElements[_cardRowIndex]);
            }
        }

        internal void ApplyFocusedCardRow()
        {
            if ((uint)_cardRowIndex >= (uint)_cardRows.Count) return;
            var row = _cardRows[_cardRowIndex];
            switch (row.Kind)
            {
                case RoomGraphCardRowKind.Entrance:
                    StepEntrance(1);
                    break;
                case RoomGraphCardRowKind.Warp:
                    OnWarpClicked();
                    break;
                case RoomGraphCardRowKind.Link:
                    if (row.TargetMap >= 0)
                    {
                        _cursorMap = row.TargetMap;
                        _hoverByMouse = false;
                        CenterOnRoom(row.TargetMap, Mathf.Max(_zoom, 1.25f));
                        SelectRoom(row.TargetMap);
                    }
                    break;
            }
        }

        private void UpdateCardFocusVisuals()
        {
            for (int i = 0; i < _cardRows.Count && i < _cardRowElements.Count; i++)
            {
                bool focused = i == _cardRowIndex;
                var row = _cardRows[i];
                var el = _cardRowElements[i];
                switch (row.Kind)
                {
                    case RoomGraphCardRowKind.Entrance:
                        el.style.backgroundColor = focused ? RowFocusBg : Color.clear;
                        el.style.borderTopColor = el.style.borderBottomColor =
                            el.style.borderLeftColor = el.style.borderRightColor =
                            focused ? CurrentGold : Color.clear;
                        break;
                    case RoomGraphCardRowKind.Warp:
                        el.style.borderTopColor = el.style.borderBottomColor =
                            el.style.borderLeftColor = el.style.borderRightColor =
                            focused ? CurrentGold : Color.clear;
                        if (_detailsWarpButton != null)
                        {
                            bool allowed = _detailsWarpButton.enabledSelf;
                            _detailsWarpButton.text = focused ? "▸ Warp here" : "Warp here";
                            _detailsWarpButton.style.backgroundColor = allowed
                                ? (focused ? WarpFocusBg : WarpAccentBg)
                                : (focused ? WarpDisabledFocusBg : WarpDisabledBg);
                        }
                        break;
                    case RoomGraphCardRowKind.Link:
                        if (el is Button btn)
                        {
                            string baseText = i < _cardRowBaseTexts.Count ? _cardRowBaseTexts[i] : btn.text;
                            btn.text = focused ? ("▸ " + baseText) : baseText;
                            btn.style.backgroundColor = focused
                                ? RowFocusBg
                                : new Color(0.11f, 0.25f, 0.30f, 0.65f);
                            btn.style.borderTopColor = btn.style.borderBottomColor =
                                btn.style.borderLeftColor = btn.style.borderRightColor =
                                focused ? CurrentGold : new Color(0.24f, 0.44f, 0.48f, 0.6f);
                        }
                        break;
                }
            }
        }

        // ---- Room Warp controls & follow-up (lane B66) ------------------------------------------------------------------

        private void UpdateEntrancePickerUi()
        {
            if (_detailsEntranceRow == null || _detailsEntranceLabel == null) return;
            bool showPicker = _availableEntrances.Length > 1;
            Ui.Show(_detailsEntranceRow, showPicker);
            if (!showPicker) return;
            int idx = Array.IndexOf(_availableEntrances, _selectedEntrance);
            if (idx < 0) { idx = 0; _selectedEntrance = _availableEntrances[0]; }
            Ui.Text(_detailsEntranceLabel, $"{_selectedEntrance} ({idx + 1}/{_availableEntrances.Length})");
        }

        internal void StepEntrance(int delta)
        {
            if (_availableEntrances.Length <= 1) return;
            int idx = Array.IndexOf(_availableEntrances, _selectedEntrance);
            idx = RoomGraphNavigation.StepIndex(idx, delta, _availableEntrances.Length);
            _selectedEntrance = _availableEntrances[idx];
            UpdateEntrancePickerUi();
            _warpRefusalValid = false;
            RefreshWarpButtonState();
        }

        internal void SelectEntranceForTest(int entrance)
        {
            _selectedEntrance = entrance;
            UpdateEntrancePickerUi();
            _warpRefusalValid = false;
            RefreshWarpButtonState();
        }

        private string? QueryWarpRefusal(int map, int entrance)
        {
            if (WarpCheckOverride != null) return WarpCheckOverride(map, entrance);
            var host = GameHost.Instance;
            var game = host?.Game;
            if (host?.GameStopped == true || (game != null && !game.IsRunning)) return UI.GameStoppedRules.StoppedLabel;
            if (game == null) return "Game is not running";
            return game.MapJumpRefusal(map, entrance);
        }

        internal void RefreshWarpButtonState()
        {
            if (_detailsWarpButton == null || _detailsWarpReason == null) return;
            if (_selectedMap < 0) return;
            string? refusal = QueryWarpRefusal(_selectedMap, _selectedEntrance);
            if (_warpRefusalValid && string.Equals(refusal, _lastWarpRefusal, StringComparison.Ordinal)) return;
            _warpRefusalValid = true;
            _lastWarpRefusal = refusal;

            bool allowed = RoomWarpRules.CanWarp(refusal);
            _detailsWarpButton.SetEnabled(allowed);
            _detailsWarpButton.tooltip = allowed ? $"Warp to map {_selectedMap} (entrance {_selectedEntrance})" : (refusal ?? "");
            _detailsWarpButton.style.color = allowed ? TextGold : WarpDisabledText;
            _detailsWarpButton.style.backgroundColor = allowed ? WarpAccentBg : WarpDisabledBg;
            _detailsWarpButton.style.borderTopColor = _detailsWarpButton.style.borderBottomColor =
                _detailsWarpButton.style.borderLeftColor = _detailsWarpButton.style.borderRightColor =
                allowed ? WarpAccentBorder : WarpDisabledBorder;

            if (allowed)
            {
                Ui.Text(_detailsWarpReason, "");
                Ui.Show(_detailsWarpReason, false);
            }
            else
            {
                // The first ask after a while answers "checking" (the native gate is read only while asked): grey, not red.
                bool checking = refusal == FFXU.Interop.FfxGame.MapJumpChecking;
                _detailsWarpReason.style.color = checking ? TextSub : WarpErrorRed;
                Ui.Text(_detailsWarpReason, checking ? "Checking the game's state…" : refusal ?? "Warp unavailable");
                Ui.Show(_detailsWarpReason, true);
            }
            UpdateCardFocusVisuals();
        }

        internal bool TriggerWarpForTest()
        {
            if (_selectedMap < 0) return false;
            RefreshWarpButtonState();
            if (_detailsWarpButton != null && !_detailsWarpButton.enabledSelf) return false;
            OnWarpClicked();
            return true;
        }

        private void OnWarpClicked()
        {
            if (_selectedMap < 0 || _model == null || !_model.RoomsByMap.TryGetValue(_selectedMap, out var room))
                return;
            int targetMap = room.Map;
            int entrance = _availableEntrances.Length > 1 ? _selectedEntrance : 0;
            string targetName = room.DisplayName;

            // Re-check refusal before closing.
            string? refusal = QueryWarpRefusal(targetMap, entrance);
            if (!RoomWarpRules.CanWarp(refusal))
            {
                RefreshWarpButtonState();
                ShowWarpBanner($"Warp refused: {refusal}", isError: true, durationSeconds: 6.0);
                Debug.LogWarning($"ffx room-warp: refused map {targetMap} entrance {entrance}: {refusal}");
                return;
            }

            // Close the graph and immediately release its input hold so the target room takes control cleanly.
            Close();
            var host = GameHost.Instance;
            if (_captured)
            {
                _captured = false;
                host?.Capture(this, false);
                GameInput.BlockHeldInput();
            }

            if (WarpRequestOverride != null)
            {
                bool ok = WarpRequestOverride(targetMap, entrance);
                if (!ok)
                {
                    FinishWarp(false, $"Warp to #{targetMap} {targetName} refused.");
                    return;
                }
                _warpTracker.Start(targetMap, entrance, targetName, _currentMap, 0, 0, Time.realtimeSinceStartupAsDouble);
                ShowWarpBanner(_warpTracker.Message, isError: false, durationSeconds: 12.0);
                return;
            }

            var game = host?.Game;
            if (host == null || game == null)
            {
                FinishWarp(false, "Warp failed: no game running.");
                return;
            }

            // Lane B545: what is still queued belongs to whoever asked for it (the host's developer save, the
            // --battle-win shortcut), so it is handed round, not thrown away; this jump's answers count from its ask.
            try { _ = RequestAnswers.Take(game.RequestResults); } catch (Exception) { }
            _warpAnswers.Clear();

            var snap = host.View.Current;
            int fromMap = snap != null ? snap.World.Map : _currentMap;
            uint startUpdate = snap != null ? snap.Update : 0u;
            uint startEventFrame = snap != null ? snap.World.EventFrame : 0u;

            if (!game.RequestMapJump(targetMap, entrance))
            {
                string why = game.LastError;
                FinishWarp(false, $"Warp to #{targetMap} {targetName} refused: {why}");
                return;
            }

            _warpTracker.Start(targetMap, entrance, targetName, fromMap, startUpdate, startEventFrame, Time.realtimeSinceStartupAsDouble);
            ShowWarpBanner(_warpTracker.Message, isError: false, durationSeconds: 12.0);
            Debug.Log($"ffx room-warp: requested map {targetMap} ({targetName}, entrance {entrance}) from map {fromMap}");
        }

        /// <summary>Review B545: a map jump's answers — its queued line and every refusal the native gate, target
        /// check or arming can return — so a pending jump is settled only by its own, never by another kind's.</summary>
        internal static readonly string[] JumpKinds =
        {
            "map jump queued:", "cannot warp", "a room change is already in progress", "a screen fade is in progress",
            "game has not loaded a field yet", "no active script context", "AtelSetEventJump2 failed:",
            "the game did not queue the jump", "entrance ", "room ",
        };

        /// <summary>Lane B545: keeps a read's answers while a jump this graph asked for is on its way; the next
        /// <see cref="TickWarp"/> goes through them. Another caller's answers reach its own listener the same way.</summary>
        private void OnRequestAnswers(string[] answers)
        {
            if (_warpTracker.Status != RoomWarpStatus.Pending) return;
            for (int i = 0; i < answers.Length && _warpAnswers.Count < 64; i++) _warpAnswers.Add(answers[i]);
        }

        private void TickWarp()
        {
            var host = GameHost.Instance;
            if (host == null || host.Game == null)
            {
                FinishWarp(false, $"Warp to #{_warpTracker.TargetMap} {_warpTracker.TargetName} failed: game host gone.");
                return;
            }

            string? nativeErr = null;
            try
            {
                // Lane B545: the queue is read once a frame for every caller; what the reads brought is this list
                RequestAnswers.Pump(host.Game.RequestResults, Time.frameCount);
                for (int i = 0; i < _warpAnswers.Count; i++)
                {
                    string r = _warpAnswers[i];
                    if (r.StartsWith("err ", StringComparison.Ordinal))
                    {
                        nativeErr = r.Substring(4);
                        break;
                    }
                    if (r.StartsWith("map jump queued:", StringComparison.Ordinal))
                        Debug.Log($"ffx room-warp: {r}");
                }
            }
            catch (Exception) { }
            _warpAnswers.Clear();

            var snap = host.View.Current;
            var sample = new RoomWarpSample(
                update: snap != null ? snap.Update : 0u,
                map: snap != null ? snap.World.Map : _currentMap,
                eventFrame: snap != null ? snap.World.EventFrame : 0u,
                playerControl: snap != null && snap.World.PlayerControl,
                mapChange: snap != null && snap.World.MapChange,
                sceneLoading: snap != null && snap.World.SceneLoading,
                battle: snap != null && snap.World.Battle,
                hostError: host.Error.Length > 0 ? host.Error : null,
                nativeError: nativeErr);

            var status = _warpTracker.Tick(in sample, Time.realtimeSinceStartupAsDouble);
            if (status == RoomWarpStatus.Arrived)
                FinishWarp(true, _warpTracker.Message);
            else if (status == RoomWarpStatus.Failed)
                FinishWarp(false, _warpTracker.Message);
        }

        private void FinishWarp(bool ok, string message)
        {
            _lastWarpOk = ok;
            _lastWarpMessage = message;
            _warpFinishedCount++;
            _warpAnswers.Clear();
            ShowWarpBanner(message, isError: !ok, durationSeconds: ok ? 4.0 : 8.0);
            if (ok) Debug.Log($"ffx room-warp: {message}");
            else Debug.LogError($"ffx room-warp: {message}");
        }

        private void ShowWarpBanner(string message, bool isError, double durationSeconds)
        {
            if (_warpBanner == null || _warpBannerLabel == null) return;
            Ui.Text(_warpBannerLabel, message);
            _warpBannerLabel.style.color = isError ? WarpErrorRed : (_warpTracker.Status == RoomWarpStatus.Arrived ? WarpOkGreen : TextCream);
            _warpBanner.style.backgroundColor = isError ? WarpErrorBg : WarpBannerBg;
            _warpBanner.style.borderTopColor = _warpBanner.style.borderBottomColor =
                _warpBanner.style.borderLeftColor = _warpBanner.style.borderRightColor =
                isError ? WarpErrorRed : (_warpTracker.Status == RoomWarpStatus.Arrived ? WarpOkGreen : BarBorderColor);
            UiOrder.Forward(_warpBanner);
            Ui.Show(_warpBanner, true);
            _warpBannerVisible = true;
            _warpBannerHideAt = Time.realtimeSinceStartupAsDouble + durationSeconds;
        }

        private void HideWarpBanner()
        {
            _warpBannerVisible = false;
            if (_warpBanner != null) Ui.Show(_warpBanner, false);
        }

        private void AddDetailsHeader(string text)
        {
            if (_detailsLinksBox == null) return;
            var h = new Label(text) { pickingMode = PickingMode.Ignore };
            h.style.fontSize = 12;
            h.style.unityFontStyleAndWeight = FontStyle.Bold;
            h.style.color = TextGold;
            h.style.marginTop = 8;
            h.style.marginBottom = 3;
            _detailsLinksBox.Add(h);
        }

        private void AddDetailsSection(string title, IReadOnlyList<int> targets, RoomNode room, bool outgoing)
        {
            if (_detailsLinksBox == null || _model == null) return;
            AddDetailsHeader($"{title} ({targets.Count})");
            if (targets.Count == 0)
            {
                var none = new Label("None") { pickingMode = PickingMode.Ignore };
                none.style.fontSize = 11;
                none.style.color = TextSub;
                _detailsLinksBox.Add(none);
                return;
            }
            for (int i = 0; i < targets.Count; i++)
            {
                int targetMap = targets[i];
                if (!_model.RoomsByMap.TryGetValue(targetMap, out var other)) continue;
                bool twoWay = outgoing && Array.BinarySearch(other.Exits, room.Map) >= 0;
                string glyph = twoWay ? "↔" : (outgoing ? "→" : "←");
                string cross = !string.Equals(other.RegionId, room.RegionId, StringComparison.Ordinal)
                    ? $" [{RoomGraphRegions.ByRegionId(other.RegionId).Name}]"
                    : "";
                int fromMap = outgoing ? room.Map : targetMap;
                int toMap = outgoing ? targetMap : room.Map;
                var cond = _model.GetExitCondition(fromMap, toMap);
                var lockState = cond.Evaluate(_liveState.StoryProgress);
                string condDesc = cond.Describe(_liveState.StoryProgress);
                int jumpMap = targetMap;
                string baseText = $"{glyph} #{targetMap}  {other.DisplayName}{cross}  [{ExitLockShortTag(lockState)}]";
                var btn = new Button(() => { _cursorMap = jumpMap; CenterOnRoom(jumpMap, Mathf.Max(_zoom, 1.25f)); SelectRoom(jumpMap); })
                {
                    text = baseText,
                    tooltip = condDesc,
                    focusable = false
                };
                btn.style.unityTextAlign = TextAnchor.MiddleLeft;
                btn.style.fontSize = 12;
                btn.style.color = ExitLockColor(lockState, twoWay, outgoing);
                btn.style.backgroundColor = new Color(0.11f, 0.25f, 0.30f, 0.65f);
                btn.style.borderTopWidth = btn.style.borderBottomWidth = btn.style.borderLeftWidth = btn.style.borderRightWidth = 1;
                btn.style.borderTopColor = btn.style.borderBottomColor = btn.style.borderLeftColor = btn.style.borderRightColor = new Color(0.24f, 0.44f, 0.48f, 0.6f);
                btn.style.borderTopLeftRadius = btn.style.borderTopRightRadius = btn.style.borderBottomLeftRadius = btn.style.borderBottomRightRadius = 3;
                btn.style.paddingLeft = 7; btn.style.paddingRight = 7;
                btn.style.paddingTop = 3; btn.style.paddingBottom = 3;
                btn.style.marginTop = 2; btn.style.marginBottom = 1;
                btn.style.marginLeft = btn.style.marginRight = 0;
                btn.style.whiteSpace = WhiteSpace.Normal;
                _detailsLinksBox.Add(btn);
                _cardRows.Add(new RoomGraphCardRow(RoomGraphCardRowKind.Link, jumpMap));
                _cardRowElements.Add(btn);
                _cardRowBaseTexts.Add(baseText);
            }
        }

        // ---- Vector Rendering via Painter2D -----------------------------------------------------------------------------

        private void DrawCanvas(MeshGenerationContext context)
        {
            if (_is3D || _model == null || _layout == null || _canvas == null) return;
            Rect area = _canvas.contentRect;
            if (area.width <= 1f || area.height <= 1f) return;

            long t0 = Stopwatch.GetTimestamp();
            Vector2 viewSize = new Vector2(area.width, area.height);
            var painter = context.painter2D;

            // 1. Subtle world-space reference grid.
            DrawGrid(painter, viewSize);

            // 2. Region boxes (fills, header strips, borders).
            int focusMap = _hoveredMap >= 0 ? _hoveredMap : (_selectedMap >= 0 ? _selectedMap : _cursorMap);
            string focusRegion = focusMap >= 0 && _model.RoomsByMap.TryGetValue(focusMap, out var fr) ? fr.RegionId : "";
            string currentRegion = _currentMap >= 0 && _model.RoomsByMap.TryGetValue(_currentMap, out var cr) ? cr.RegionId : "";
            DrawRegions(painter, viewSize, focusRegion, currentRegion);

            // 3. Edges (batched by style: cross-region curves, intra-region lines, arrowheads, highlighted incident edges).
            float nodeRadius = NodeScreenRadius(_zoom);
            DrawEdges(painter, viewSize, focusMap, nodeRadius);

            // 4. Room nodes (normal, neighbors, selected, hovered, current-room golden halo).
            DrawRooms(painter, viewSize, focusMap, nodeRadius);

            _lastDrawMs = (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency;
        }

        private static float NodeScreenRadius(float zoom) => Mathf.Clamp(5.2f * Mathf.Sqrt(zoom), 3.0f, 9.5f);

        private void DrawGrid(Painter2D painter, Vector2 viewSize)
        {
            float step = 200f;
            Vector2 topLeft = ScreenToWorld(Vector2.zero, _pan, _zoom, viewSize);
            Vector2 botRight = ScreenToWorld(viewSize, _pan, _zoom, viewSize);
            float startX = Mathf.Floor(topLeft.x / step) * step;
            float startY = Mathf.Floor(topLeft.y / step) * step;

            painter.lineWidth = 1f;
            painter.strokeColor = GridLineColor;
            painter.BeginPath();
            for (float x = startX; x <= botRight.x; x += step)
            {
                float sx = (x - _pan.x) * _zoom + viewSize.x * 0.5f;
                painter.MoveTo(new Vector2(sx, 0f));
                painter.LineTo(new Vector2(sx, viewSize.y));
            }
            for (float y = startY; y <= botRight.y; y += step)
            {
                float sy = (y - _pan.y) * _zoom + viewSize.y * 0.5f;
                painter.MoveTo(new Vector2(0f, sy));
                painter.LineTo(new Vector2(viewSize.x, sy));
            }
            painter.Stroke();
        }

        private void DrawRegions(Painter2D painter, Vector2 viewSize, string focusRegion, string currentRegion)
        {
            var regions = _layout!.Regions;
            float headerScreenH = Mathf.Clamp(RoomGraphLayout.HeaderHeight * _zoom, 15f, 34f);

            for (int i = 0; i < regions.Count; i++)
            {
                var box = regions[i];
                Vector2 tl = WorldToScreen(new Vector2(box.Rect.xMin, box.Rect.yMin), _pan, _zoom, viewSize);
                Vector2 br = WorldToScreen(new Vector2(box.Rect.xMax, box.Rect.yMax), _pan, _zoom, viewSize);
                if (br.x < -8f || tl.x > viewSize.x + 8f || br.y < -8f || tl.y > viewSize.y + 8f) continue;

                float w = br.x - tl.x;
                float h = br.y - tl.y;
                Color accent = box.Info.Color;
                bool isFocus = box.Info.Id == focusRegion;
                bool isCurrent = box.Info.Id == currentRegion;

                // Region body fill.
                Color fill = new Color(
                    Mathf.Lerp(0.07f, accent.r, 0.14f),
                    Mathf.Lerp(0.15f, accent.g, 0.14f),
                    Mathf.Lerp(0.20f, accent.b, 0.14f),
                    0.82f);
                painter.fillColor = fill;
                painter.BeginPath();
                painter.MoveTo(new Vector2(tl.x, tl.y));
                painter.LineTo(new Vector2(br.x, tl.y));
                painter.LineTo(new Vector2(br.x, br.y));
                painter.LineTo(new Vector2(tl.x, br.y));
                painter.ClosePath();
                painter.Fill();

                // Region header strip.
                float hh = Mathf.Min(headerScreenH, h * 0.45f);
                painter.fillColor = new Color(accent.r, accent.g, accent.b, isFocus || isCurrent ? 0.28f : 0.17f);
                painter.BeginPath();
                painter.MoveTo(new Vector2(tl.x, tl.y));
                painter.LineTo(new Vector2(br.x, tl.y));
                painter.LineTo(new Vector2(br.x, tl.y + hh));
                painter.LineTo(new Vector2(tl.x, tl.y + hh));
                painter.ClosePath();
                painter.Fill();

                // Border.
                painter.lineWidth = isFocus || isCurrent ? 1.8f : 1.15f;
                painter.strokeColor = isCurrent
                    ? new Color(CurrentGold.r, CurrentGold.g, CurrentGold.b, 0.85f)
                    : new Color(accent.r, accent.g, accent.b, isFocus ? 0.88f : 0.52f);
                painter.BeginPath();
                painter.MoveTo(new Vector2(tl.x, tl.y));
                painter.LineTo(new Vector2(br.x, tl.y));
                painter.LineTo(new Vector2(br.x, br.y));
                painter.LineTo(new Vector2(tl.x, br.y));
                painter.ClosePath();
                painter.Stroke();
            }
        }

        private void DrawEdges(Painter2D painter, Vector2 viewSize, int focusMap, float nodeRadius)
        {
            var edges = _model!.Edges;
            var pos = _layout!.Positions;
            bool dimmed = focusMap >= 0;

            _hiTwoWay.Clear();
            _hiOutOneWay.Clear();
            _hiInOneWay.Clear();
            _highlightNeighbors.Clear();

            // Batch 1: cross-region two-way curves (Open only; Locked & Unknown drawn in their own batches).
            painter.lineWidth = 1.1f;
            painter.strokeColor = dimmed ? EdgeDimTwoWay : EdgeCrossTwoWay;
            painter.BeginPath();
            for (int i = 0; i < edges.Count; i++)
            {
                var e = edges[i];
                if (!e.CrossRegion || !e.TwoWay) continue;
                if (IsIncident(e, focusMap)) { _hiTwoWay.Add(e); RecordNeighbor(e, focusMap); continue; }
                if (_liveState.EvaluateEdge(_model, e) != ExitLockState.Open) continue;
                AddEdgePath(painter, pos[e.From], pos[e.To], viewSize, curved: true);
            }
            painter.Stroke();

            // Batch 2: cross-region one-way curves + arrowheads (Open only).
            painter.lineWidth = 1.1f;
            painter.strokeColor = dimmed ? EdgeDimOneWay : EdgeCrossOneWay;
            painter.BeginPath();
            for (int i = 0; i < edges.Count; i++)
            {
                var e = edges[i];
                if (!e.CrossRegion || e.TwoWay) continue;
                if (IsIncident(e, focusMap))
                {
                    if (e.From == focusMap) _hiOutOneWay.Add(e); else _hiInOneWay.Add(e);
                    RecordNeighbor(e, focusMap);
                    continue;
                }
                if (_liveState.EvaluateEdge(_model, e) != ExitLockState.Open) continue;
                AddEdgePath(painter, pos[e.From], pos[e.To], viewSize, curved: true, arrow: true, nodeRadius: nodeRadius);
            }
            painter.Stroke();

            // Batch 3: intra-region two-way lines (Open only).
            painter.lineWidth = Mathf.Clamp(1.35f * Mathf.Sqrt(_zoom), 1.0f, 2.2f);
            painter.strokeColor = dimmed ? EdgeDimTwoWay : EdgeIntraTwoWay;
            painter.BeginPath();
            for (int i = 0; i < edges.Count; i++)
            {
                var e = edges[i];
                if (e.CrossRegion || !e.TwoWay) continue;
                if (IsIncident(e, focusMap)) { _hiTwoWay.Add(e); RecordNeighbor(e, focusMap); continue; }
                if (_liveState.EvaluateEdge(_model, e) != ExitLockState.Open) continue;
                AddEdgePath(painter, pos[e.From], pos[e.To], viewSize, curved: false);
            }
            painter.Stroke();

            // Batch 4: intra-region one-way lines + arrowheads (Open only).
            painter.lineWidth = Mathf.Clamp(1.35f * Mathf.Sqrt(_zoom), 1.0f, 2.2f);
            painter.strokeColor = dimmed ? EdgeDimOneWay : EdgeIntraOneWay;
            painter.BeginPath();
            for (int i = 0; i < edges.Count; i++)
            {
                var e = edges[i];
                if (e.CrossRegion || e.TwoWay) continue;
                if (IsIncident(e, focusMap))
                {
                    if (e.From == focusMap) _hiOutOneWay.Add(e); else _hiInOneWay.Add(e);
                    RecordNeighbor(e, focusMap);
                    continue;
                }
                if (_liveState.EvaluateEdge(_model, e) != ExitLockState.Open) continue;
                AddEdgePath(painter, pos[e.From], pos[e.To], viewSize, curved: false, arrow: true, nodeRadius: nodeRadius);
            }
            painter.Stroke();

            // Batch 4a: unknown-condition edges drawn in muted slate-grey (matching 3D and top-bar legend).
            painter.lineWidth = Mathf.Clamp(1.25f * Mathf.Sqrt(_zoom), 0.95f, 2.0f);
            painter.strokeColor = dimmed ? EdgeUnknownDimColor : EdgeUnknownColor;
            painter.BeginPath();
            for (int i = 0; i < edges.Count; i++)
            {
                var e = edges[i];
                if (IsIncident(e, focusMap)) continue;
                if (_liveState.EvaluateEdge(_model, e) != ExitLockState.Unknown) continue;
                AddEdgePath(painter, pos[e.From], pos[e.To], viewSize, curved: e.CrossRegion, arrow: !e.TwoWay, nodeRadius: nodeRadius);
            }
            painter.Stroke();

            // Batch 4b: locked edges (story-progress check fails against live story) drawn distinctly in red.
            painter.lineWidth = Mathf.Clamp(1.65f * Mathf.Sqrt(_zoom), 1.2f, 2.5f);
            painter.strokeColor = dimmed ? EdgeLockedDimColor : EdgeLockedColor;
            painter.BeginPath();
            for (int i = 0; i < edges.Count; i++)
            {
                var e = edges[i];
                if (IsIncident(e, focusMap)) continue;
                if (_liveState.EvaluateEdge(_model, e) != ExitLockState.Locked) continue;
                AddEdgePath(painter, pos[e.From], pos[e.To], viewSize, curved: e.CrossRegion, arrow: !e.TwoWay, nodeRadius: nodeRadius);
            }
            painter.Stroke();

            // Batch 5: highlighted edges incident to hovered/selected room.
            float hiWidth = Mathf.Clamp(2.3f * Mathf.Sqrt(_zoom), 1.8f, 3.2f);
            if (_hiTwoWay.Count > 0)
            {
                painter.lineWidth = hiWidth;
                painter.strokeColor = EdgeHiTwoWay;
                painter.BeginPath();
                for (int i = 0; i < _hiTwoWay.Count; i++)
                {
                    var e = _hiTwoWay[i];
                    if (_liveState.EvaluateEdge(_model, e) != ExitLockState.Open) continue;
                    AddEdgePath(painter, pos[e.From], pos[e.To], viewSize, curved: e.CrossRegion);
                }
                painter.Stroke();
            }
            if (_hiOutOneWay.Count > 0)
            {
                painter.lineWidth = hiWidth;
                painter.strokeColor = EdgeHiOutOneWay;
                painter.BeginPath();
                for (int i = 0; i < _hiOutOneWay.Count; i++)
                {
                    var e = _hiOutOneWay[i];
                    if (_liveState.EvaluateEdge(_model, e) != ExitLockState.Open) continue;
                    AddEdgePath(painter, pos[e.From], pos[e.To], viewSize, curved: e.CrossRegion, arrow: true, nodeRadius: nodeRadius, arrowScale: 1.25f);
                }
                painter.Stroke();
            }
            if (_hiInOneWay.Count > 0)
            {
                painter.lineWidth = hiWidth;
                painter.strokeColor = EdgeHiInOneWay;
                painter.BeginPath();
                for (int i = 0; i < _hiInOneWay.Count; i++)
                {
                    var e = _hiInOneWay[i];
                    if (_liveState.EvaluateEdge(_model, e) != ExitLockState.Open) continue;
                    AddEdgePath(painter, pos[e.From], pos[e.To], viewSize, curved: e.CrossRegion, arrow: true, nodeRadius: nodeRadius, arrowScale: 1.25f);
                }
                painter.Stroke();
            }
            // Highlighted unknown incident edges in slate-grey.
            painter.lineWidth = hiWidth;
            painter.strokeColor = EdgeUnknownColor;
            painter.BeginPath();
            for (int i = 0; i < _hiTwoWay.Count; i++)
                if (_liveState.EvaluateEdge(_model, _hiTwoWay[i]) == ExitLockState.Unknown)
                    AddEdgePath(painter, pos[_hiTwoWay[i].From], pos[_hiTwoWay[i].To], viewSize, curved: _hiTwoWay[i].CrossRegion);
            for (int i = 0; i < _hiOutOneWay.Count; i++)
                if (_liveState.EvaluateEdge(_model, _hiOutOneWay[i]) == ExitLockState.Unknown)
                    AddEdgePath(painter, pos[_hiOutOneWay[i].From], pos[_hiOutOneWay[i].To], viewSize, curved: _hiOutOneWay[i].CrossRegion, arrow: true, nodeRadius: nodeRadius, arrowScale: 1.25f);
            for (int i = 0; i < _hiInOneWay.Count; i++)
                if (_liveState.EvaluateEdge(_model, _hiInOneWay[i]) == ExitLockState.Unknown)
                    AddEdgePath(painter, pos[_hiInOneWay[i].From], pos[_hiInOneWay[i].To], viewSize, curved: _hiInOneWay[i].CrossRegion, arrow: true, nodeRadius: nodeRadius, arrowScale: 1.25f);
            painter.Stroke();
            // Highlighted locked incident edges in vivid red.
            painter.lineWidth = hiWidth;
            painter.strokeColor = EdgeLockedColor;
            painter.BeginPath();
            for (int i = 0; i < _hiTwoWay.Count; i++)
                if (_liveState.EvaluateEdge(_model, _hiTwoWay[i]) == ExitLockState.Locked)
                    AddEdgePath(painter, pos[_hiTwoWay[i].From], pos[_hiTwoWay[i].To], viewSize, curved: _hiTwoWay[i].CrossRegion);
            for (int i = 0; i < _hiOutOneWay.Count; i++)
                if (_liveState.EvaluateEdge(_model, _hiOutOneWay[i]) == ExitLockState.Locked)
                    AddEdgePath(painter, pos[_hiOutOneWay[i].From], pos[_hiOutOneWay[i].To], viewSize, curved: _hiOutOneWay[i].CrossRegion, arrow: true, nodeRadius: nodeRadius, arrowScale: 1.25f);
            for (int i = 0; i < _hiInOneWay.Count; i++)
                if (_liveState.EvaluateEdge(_model, _hiInOneWay[i]) == ExitLockState.Locked)
                    AddEdgePath(painter, pos[_hiInOneWay[i].From], pos[_hiInOneWay[i].To], viewSize, curved: _hiInOneWay[i].CrossRegion, arrow: true, nodeRadius: nodeRadius, arrowScale: 1.25f);
            painter.Stroke();
        }

        private static bool IsIncident(RoomEdge e, int map) => map >= 0 && (e.From == map || e.To == map);

        private void RecordNeighbor(RoomEdge e, int focusMap)
        {
            _highlightNeighbors.Add(e.From == focusMap ? e.To : e.From);
        }

        private void AddEdgePath(
            Painter2D painter,
            Vector2 worldA,
            Vector2 worldB,
            Vector2 viewSize,
            bool curved,
            bool arrow = false,
            float nodeRadius = 5f,
            float arrowScale = 1f)
        {
            Vector2 a = WorldToScreen(worldA, _pan, _zoom, viewSize);
            Vector2 b = WorldToScreen(worldB, _pan, _zoom, viewSize);
            const float pad = 60f;
            if (Mathf.Max(a.x, b.x) < -pad || Mathf.Min(a.x, b.x) > viewSize.x + pad
                || Mathf.Max(a.y, b.y) < -pad || Mathf.Min(a.y, b.y) > viewSize.y + pad)
                return;

            Vector2 dirAtEnd;
            if (curved)
            {
                Vector2 delta = b - a;
                float dist = delta.magnitude;
                if (dist < 1f) return;
                Vector2 perp = new Vector2(-delta.y, delta.x) / dist;
                float curveAmt = Mathf.Min(dist * 0.14f, 44f * _zoom);
                Vector2 ctrl = (a + b) * 0.5f + perp * curveAmt;
                painter.MoveTo(a);
                painter.QuadraticCurveTo(ctrl, b);
                dirAtEnd = (b - ctrl).normalized;
            }
            else
            {
                Vector2 delta = b - a;
                float dist = delta.magnitude;
                if (dist < 1f) return;
                painter.MoveTo(a);
                painter.LineTo(b);
                dirAtEnd = delta / dist;
            }

            if (arrow)
            {
                float headLen = Mathf.Clamp(6.5f * Mathf.Sqrt(_zoom) * arrowScale, 4.5f, 11f);
                float headHalfW = headLen * 0.52f;
                Vector2 tip = b - dirAtEnd * (nodeRadius + 2.5f);
                Vector2 basePt = tip - dirAtEnd * headLen;
                Vector2 perp = new Vector2(-dirAtEnd.y, dirAtEnd.x);
                painter.MoveTo(basePt + perp * headHalfW);
                painter.LineTo(tip);
                painter.LineTo(basePt - perp * headHalfW);
            }
        }

        private void DrawRooms(Painter2D painter, Vector2 viewSize, int focusMap, float radius)
        {
            var rooms = _model!.Rooms;
            var pos = _layout!.Positions;
            bool dimmed = focusMap >= 0;

            for (int i = 0; i < rooms.Count; i++)
            {
                var room = rooms[i];
                Vector2 p = WorldToScreen(pos[room.Map], _pan, _zoom, viewSize);
                if (p.x < -20f || p.x > viewSize.x + 20f || p.y < -20f || p.y > viewSize.y + 20f) continue;

                bool isCurrent = room.Map == _currentMap;
                bool isHovered = room.Map == _hoveredMap;
                bool isSelected = room.Map == _selectedMap;
                bool isCursor = room.Map == _cursorMap;
                bool isNeighbor = dimmed && _highlightNeighbors.Contains(room.Map);
                bool isRefused = _liveState.IsRefused(room.Map);
                RoomVisitState visit = _liveState.VisitStateOf(room.Map);

                Color c = RoomGraphRegions.ByRegionId(room.RegionId).Color;
                if (isCurrent) c = CurrentGold;
                else if (isRefused) c = RefusedNodeRed;
                else
                {
                    if (visit == RoomVisitState.Unrecorded)
                        c = Color.Lerp(c, new Color(0.32f, 0.42f, 0.48f, 1f), 0.30f);
                    if (dimmed && !isHovered && !isSelected && !isCursor && !isNeighbor)
                        c = new Color(c.r * 0.55f, c.g * 0.55f, c.b * 0.55f, 0.80f);
                    else if (isNeighbor || isHovered || isSelected || isCursor)
                        c = Color.Lerp(c, Color.white, 0.25f);
                }

                float r = isCurrent ? radius + 1.8f : (isHovered || isSelected || isCursor ? radius + 1.5f : (isNeighbor ? radius + 0.8f : radius));

                if (isCurrent)
                {
                    // Distinct golden glow + outer beacon ring so current room stands out at any zoom.
                    painter.fillColor = CurrentGlow;
                    painter.BeginPath();
                    painter.Arc(p, r + 6.5f, 0f, 360f);
                    painter.Fill();

                    painter.lineWidth = 2.0f;
                    painter.strokeColor = CurrentGold;
                    painter.BeginPath();
                    painter.Arc(p, r + 4.5f, 0f, 360f);
                    painter.Stroke();
                }

                // Node fill + crisp dark rim.
                painter.fillColor = c;
                painter.BeginPath();
                painter.Arc(p, r, 0f, 360f);
                painter.Fill();

                painter.lineWidth = isNeighbor ? 1.5f : 1.0f;
                painter.strokeColor = isNeighbor ? HoverRingColor : NodeOutlineDark;
                painter.BeginPath();
                painter.Arc(p, r, 0f, 360f);
                painter.Stroke();

                if (isSelected)
                {
                    painter.lineWidth = 2.0f;
                    painter.strokeColor = SelectRingColor;
                    painter.BeginPath();
                    painter.Arc(p, isCurrent ? r + 7.2f : r + 3.5f, 0f, 360f);
                    painter.Stroke();
                }
                if (isCursor && !isSelected)
                {
                    painter.lineWidth = 2.2f;
                    painter.strokeColor = CursorRingColor;
                    painter.BeginPath();
                    painter.Arc(p, isCurrent ? r + 7.5f : r + 4.6f, 0f, 360f);
                    painter.Stroke();
                }
                if (isHovered && (!isCursor || _hoverByMouse))
                {
                    painter.lineWidth = 2.0f;
                    painter.strokeColor = HoverRingColor;
                    painter.BeginPath();
                    painter.Arc(p, isCurrent ? r + 7.5f : r + 4.2f, 0f, 360f);
                    painter.Stroke();
                }
            }
        }

        // ---- Pooled Region & Zoomed Room Labels (zero overlap) ----------------------------------------------------------

        private void SyncLabels()
        {
            if (_labelLayer == null || _model == null || _layout == null) return;
            long t0 = Stopwatch.GetTimestamp();
            Vector2 viewSize = CanvasSize();
            _occupiedLabelRects.Clear();

            if (_is3D && _layout3D != null)
            {
                SyncLabels3D(viewSize);
                _lastLabelSyncMs = (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency;
                return;
            }

            // 1. Region header labels.
            var regions = _layout.Regions;
            while (_regionLabels.Count < regions.Count)
            {
                var lbl = new Label("") { pickingMode = PickingMode.Ignore };
                lbl.style.position = Position.Absolute;
                lbl.style.unityFontStyleAndWeight = FontStyle.Bold;
                lbl.style.marginTop = lbl.style.marginBottom = lbl.style.marginLeft = lbl.style.marginRight = 0;
                lbl.style.paddingTop = lbl.style.paddingBottom = lbl.style.paddingLeft = lbl.style.paddingRight = 0;
                lbl.style.overflow = Overflow.Hidden;
                lbl.style.textOverflow = TextOverflow.Ellipsis;
                lbl.style.whiteSpace = WhiteSpace.NoWrap;
                _labelLayer.Add(lbl);
                _regionLabels.Add(lbl);
            }

            float headerFontSize = Mathf.Clamp(7.5f + _zoom * 4.8f, 8.5f, 14.5f);
            float headerH = Mathf.Clamp(RoomGraphLayout.HeaderHeight * _zoom, 15f, 34f);

            for (int i = 0; i < _regionLabels.Count; i++)
            {
                var lbl = _regionLabels[i];
                if (i >= regions.Count) { Ui.Show(lbl, false); continue; }
                var box = regions[i];
                Vector2 tl = WorldToScreen(new Vector2(box.Rect.xMin, box.Rect.yMin), _pan, _zoom, viewSize);
                Vector2 br = WorldToScreen(new Vector2(box.Rect.xMax, box.Rect.yMax), _pan, _zoom, viewSize);
                float w = br.x - tl.x;
                bool visible = br.x > 4f && tl.x < viewSize.x - 4f && br.y > 4f && tl.y < viewSize.y - 4f && w >= 28f;
                Ui.Show(lbl, visible);
                if (!visible) continue;

                string text = _zoom >= 0.55f ? $"{box.Info.Name} ({box.RoomMaps.Count})" : box.Info.Name;
                Ui.Text(lbl, text);
                lbl.style.fontSize = headerFontSize;
                Color accent = box.Info.Color;
                lbl.style.color = Color.Lerp(accent, TextCream, 0.55f);
                // Reset 3D chip styles so switching 3D -> 2D never leaves dark chip boxes over 2D region headers.
                lbl.style.backgroundColor = Color.clear;
                lbl.style.paddingLeft = lbl.style.paddingRight = 0;
                lbl.style.paddingTop = lbl.style.paddingBottom = 0;
                lbl.style.borderTopLeftRadius = lbl.style.borderTopRightRadius = lbl.style.borderBottomLeftRadius = lbl.style.borderBottomRightRadius = 0;
                float lx = tl.x + 5f;
                float ly = tl.y + Mathf.Max(1f, (headerH - headerFontSize - 3f) * 0.5f);
                float maxW = Mathf.Max(20f, w - 10f);
                lbl.style.left = lx;
                lbl.style.top = ly;
                lbl.style.maxWidth = maxW;
                _occupiedLabelRects.Add(new Rect(tl.x, tl.y, w, headerH + 2f));
            }

            // 2. Room short-name labels (always consider current/selected/cursor/hovered; show all visible when zoomed in).
            _visibleRoomCandidates.Clear();
            int focusMap = _hoveredMap >= 0 ? _hoveredMap : (_selectedMap >= 0 ? _selectedMap : _cursorMap);
            if (_currentMap >= 0 && _layout.Positions.ContainsKey(_currentMap)) _visibleRoomCandidates.Add(_currentMap);
            if (_selectedMap >= 0 && !_visibleRoomCandidates.Contains(_selectedMap) && _layout.Positions.ContainsKey(_selectedMap)) _visibleRoomCandidates.Add(_selectedMap);
            if (_cursorMap >= 0 && !_visibleRoomCandidates.Contains(_cursorMap) && _layout.Positions.ContainsKey(_cursorMap)) _visibleRoomCandidates.Add(_cursorMap);
            if (_hoveredMap >= 0 && !_visibleRoomCandidates.Contains(_hoveredMap) && _layout.Positions.ContainsKey(_hoveredMap)) _visibleRoomCandidates.Add(_hoveredMap);

            if (_zoom >= RoomLabelZoomThreshold)
            {
                // Neighbors of focused room first, then all other visible rooms.
                if (focusMap >= 0 && _model.RoomsByMap.TryGetValue(focusMap, out var froom))
                {
                    foreach (int nb in froom.Exits)
                        if (!_visibleRoomCandidates.Contains(nb)) _visibleRoomCandidates.Add(nb);
                    foreach (int nb in froom.Incoming)
                        if (!_visibleRoomCandidates.Contains(nb)) _visibleRoomCandidates.Add(nb);
                }
                for (int i = 0; i < _model.Rooms.Count; i++)
                {
                    int m = _model.Rooms[i].Map;
                    if (_visibleRoomCandidates.Contains(m)) continue;
                    Vector2 sp = WorldToScreen(_layout.Positions[m], _pan, _zoom, viewSize);
                    if (sp.x >= -10f && sp.x <= viewSize.x + 10f && sp.y >= -10f && sp.y <= viewSize.y + 10f)
                        _visibleRoomCandidates.Add(m);
                }
            }

            float nodeR = NodeScreenRadius(_zoom);
            float roomFontSize = Mathf.Clamp(9.5f + (_zoom - 0.7f) * 2.5f, 9.5f, 12.5f);
            int used = 0;

            for (int c = 0; c < _visibleRoomCandidates.Count && used < MaxRoomLabelPool; c++)
            {
                int map = _visibleRoomCandidates[c];
                if (!_model.RoomsByMap.TryGetValue(map, out var room)) continue;
                Vector2 sp = WorldToScreen(_layout.Positions[map], _pan, _zoom, viewSize);
                if (sp.x < 8f || sp.x > viewSize.x - 8f || sp.y < 8f || sp.y > viewSize.y - 22f) continue;

                bool priority = map == _currentMap || map == _selectedMap || map == _cursorMap || map == _hoveredMap;
                string shortText = RoomLabelText(map, room.ShortName, map == _currentMap);
                float estW = Mathf.Clamp(EstimateLabelWidth(shortText, roomFontSize) + 14f, 44f, 200f);
                float estH = roomFontSize + 6f;
                float lx = Mathf.Clamp(sp.x - estW * 0.5f, 4f, Mathf.Max(4f, viewSize.x - estW - 4f));
                float ly = sp.y + nodeR + 3f;
                var rect = new Rect(lx - 2f, ly - 1f, estW + 4f, estH + 2f);

                if (!priority && OverlapsAny(rect)) continue;
                if (priority && OverlapsAny(rect))
                {
                    // Try above the node for priority labels (e.g. current room near bottom of region box).
                    float altY = sp.y - nodeR - estH - 3f;
                    var altRect = new Rect(lx - 2f, altY - 1f, estW + 4f, estH + 2f);
                    if (!OverlapsAny(altRect)) { ly = altY; rect = altRect; }
                }

                _occupiedLabelRects.Add(rect);
                var lbl = GetOrCreateRoomLabel(used++);
                Ui.Show(lbl, true);
                Ui.Text(lbl, shortText);
                lbl.style.fontSize = roomFontSize;
                lbl.style.color = map == _currentMap ? TextGold : TextCream;
                lbl.style.backgroundColor = map == _currentMap
                    ? new Color(0.14f, 0.24f, 0.28f, 0.90f)
                    : new Color(0.05f, 0.13f, 0.18f, 0.74f);
                lbl.style.left = lx;
                lbl.style.top = ly;
                lbl.style.maxWidth = estW;
            }

            for (int i = used; i < _roomLabels.Count; i++) Ui.Show(_roomLabels[i], false);
            _lastLabelSyncMs = (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency;
        }

        private void SyncLabels3D(Vector2 viewSize)
        {
            var regions3 = _layout3D!.Regions;
            while (_regionLabels.Count < regions3.Count)
            {
                var lbl = new Label("") { pickingMode = PickingMode.Ignore };
                lbl.style.position = Position.Absolute;
                lbl.style.unityFontStyleAndWeight = FontStyle.Bold;
                lbl.style.marginTop = lbl.style.marginBottom = lbl.style.marginLeft = lbl.style.marginRight = 0;
                lbl.style.paddingLeft = 5; lbl.style.paddingRight = 5;
                lbl.style.paddingTop = 1; lbl.style.paddingBottom = 1;
                lbl.style.borderTopLeftRadius = lbl.style.borderTopRightRadius = lbl.style.borderBottomLeftRadius = lbl.style.borderBottomRightRadius = 3;
                lbl.style.overflow = Overflow.Hidden;
                lbl.style.textOverflow = TextOverflow.Ellipsis;
                lbl.style.whiteSpace = WhiteSpace.NoWrap;
                _labelLayer!.Add(lbl);
                _regionLabels.Add(lbl);
            }

            RoomGraphZoomLevel zoomLevel = _orbit.ZoomLevel;
            float regionFont = zoomLevel == RoomGraphZoomLevel.Spira ? 11.5f : 13.0f;

            // 1. 3D-projected region title chips (centered over each region plateau's front edge).
            for (int i = 0; i < _regionLabels.Count; i++)
            {
                var lbl = _regionLabels[i];
                if (i >= regions3.Count) { Ui.Show(lbl, false); continue; }
                var reg = regions3[i];
                Vector3 anchor = new Vector3(reg.Center.x, reg.BaseY + 0.5f, reg.Center.z + reg.SizeXZ.y * 0.42f);
                if (!_orbit.WorldToCanvas(anchor, viewSize, out Vector2 sp, out float depth)
                    || sp.x < -20f || sp.x > viewSize.x + 20f || sp.y < 4f || sp.y > viewSize.y - 26f)
                {
                    Ui.Show(lbl, false);
                    continue;
                }

                string text = zoomLevel == RoomGraphZoomLevel.Spira ? reg.Info.Name : RegionCountText(i, reg);
                float estW = Mathf.Clamp(EstimateLabelWidth(text, regionFont) + 24f, 48f, 210f);
                float estH = regionFont + 6f;
                float lx = Mathf.Clamp(sp.x - estW * 0.5f, 4f, Mathf.Max(4f, viewSize.x - estW - 4f));
                float ly = Mathf.Clamp(sp.y - estH * 0.5f, 4f, Mathf.Max(4f, viewSize.y - estH - 28f));
                var rect = new Rect(lx - 2f, ly - 1f, estW + 4f, estH + 2f);

                if (zoomLevel == RoomGraphZoomLevel.Spira && OverlapsAny(rect))
                {
                    Ui.Show(lbl, false);
                    continue;
                }
                _occupiedLabelRects.Add(rect);

                Ui.Show(lbl, true);
                Ui.Text(lbl, text);
                lbl.style.fontSize = regionFont;
                Color accent = reg.Info.Color;
                lbl.style.color = Color.Lerp(accent, TextCream, 0.58f);
                lbl.style.backgroundColor = new Color(0.05f, 0.13f, 0.19f, 0.78f);
                lbl.style.paddingLeft = lbl.style.paddingRight = 5;
                lbl.style.paddingTop = lbl.style.paddingBottom = 1;
                lbl.style.borderTopLeftRadius = lbl.style.borderTopRightRadius = lbl.style.borderBottomLeftRadius = lbl.style.borderBottomRightRadius = 3;
                lbl.style.left = lx;
                lbl.style.top = ly;
                lbl.style.maxWidth = estW;
            }

            // 2. 3D-projected room short-name labels (priority rooms always; neighbours & local rooms as you zoom in).
            _visibleRoomCandidates.Clear();
            int focusMap = _hoveredMap >= 0 ? _hoveredMap : (_selectedMap >= 0 ? _selectedMap : _cursorMap);
            if (_currentMap >= 0 && _layout3D.Positions.ContainsKey(_currentMap)) _visibleRoomCandidates.Add(_currentMap);
            if (_selectedMap >= 0 && !_visibleRoomCandidates.Contains(_selectedMap) && _layout3D.Positions.ContainsKey(_selectedMap)) _visibleRoomCandidates.Add(_selectedMap);
            if (_cursorMap >= 0 && !_visibleRoomCandidates.Contains(_cursorMap) && _layout3D.Positions.ContainsKey(_cursorMap)) _visibleRoomCandidates.Add(_cursorMap);
            if (_hoveredMap >= 0 && !_visibleRoomCandidates.Contains(_hoveredMap) && _layout3D.Positions.ContainsKey(_hoveredMap)) _visibleRoomCandidates.Add(_hoveredMap);

            if (zoomLevel != RoomGraphZoomLevel.Spira)
            {
                if (focusMap >= 0 && _model!.RoomsByMap.TryGetValue(focusMap, out var froom))
                {
                    foreach (int nb in froom.Exits)
                        if (!_visibleRoomCandidates.Contains(nb) && _layout3D.Positions.ContainsKey(nb)) _visibleRoomCandidates.Add(nb);
                    foreach (int nb in froom.Incoming)
                        if (!_visibleRoomCandidates.Contains(nb) && _layout3D.Positions.ContainsKey(nb)) _visibleRoomCandidates.Add(nb);
                }
                float maxDistSq = zoomLevel == RoomGraphZoomLevel.Room ? 36f * 36f : 56f * 56f;
                for (int i = 0; i < _model!.Rooms.Count; i++)
                {
                    int m = _model.Rooms[i].Map;
                    if (_visibleRoomCandidates.Contains(m) || !_layout3D.Positions.TryGetValue(m, out Vector3 rp)) continue;
                    if ((rp - _orbit.Target).sqrMagnitude > maxDistSq) continue;
                    if (_orbit.WorldToCanvas(rp, viewSize, out Vector2 sp, out _)
                        && sp.x >= 8f && sp.x <= viewSize.x - 8f && sp.y >= 8f && sp.y <= viewSize.y - 26f)
                    {
                        _visibleRoomCandidates.Add(m);
                    }
                }
            }

            float roomFontSize = zoomLevel == RoomGraphZoomLevel.Room ? 11.5f : 10.5f;
            int used = 0;
            for (int c = 0; c < _visibleRoomCandidates.Count && used < MaxRoomLabelPool; c++)
            {
                int map = _visibleRoomCandidates[c];
                if (!_model!.RoomsByMap.TryGetValue(map, out var room) || !_layout3D.Positions.TryGetValue(map, out Vector3 rp)) continue;
                if (!_orbit.WorldToCanvas(rp, viewSize, out Vector2 sp, out _)) continue;
                if (sp.x < 8f || sp.x > viewSize.x - 8f || sp.y < 8f || sp.y > viewSize.y - 28f) continue;

                bool priority = map == _currentMap || map == _selectedMap || map == _cursorMap || map == _hoveredMap;
                string shortText = RoomLabelText(map, room.ShortName, map == _currentMap);
                float estW = Mathf.Clamp(EstimateLabelWidth(shortText, roomFontSize) + 14f, 44f, 200f);
                float estH = roomFontSize + 6f;
                float lx = Mathf.Clamp(sp.x - estW * 0.5f, 4f, Mathf.Max(4f, viewSize.x - estW - 4f));
                float ly = sp.y + 12f;
                var rect = new Rect(lx - 2f, ly - 1f, estW + 4f, estH + 2f);

                if (!priority && OverlapsAny(rect)) continue;
                if (priority && OverlapsAny(rect))
                {
                    float altY = sp.y - estH - 12f;
                    var altRect = new Rect(lx - 2f, altY - 1f, estW + 4f, estH + 2f);
                    if (!OverlapsAny(altRect)) { ly = altY; rect = altRect; }
                }

                _occupiedLabelRects.Add(rect);
                var lbl = GetOrCreateRoomLabel(used++);
                Ui.Show(lbl, true);
                Ui.Text(lbl, shortText);
                lbl.style.fontSize = roomFontSize;
                lbl.style.color = map == _currentMap ? TextGold : (_liveState.IsRefused(map) ? WarpErrorRed : TextCream);
                lbl.style.backgroundColor = map == _currentMap
                    ? new Color(0.14f, 0.24f, 0.28f, 0.90f)
                    : new Color(0.05f, 0.13f, 0.18f, 0.80f);
                lbl.style.left = lx;
                lbl.style.top = ly;
                lbl.style.maxWidth = estW;
            }

            for (int i = used; i < _roomLabels.Count; i++) Ui.Show(_roomLabels[i], false);
        }

        // Label strings are made once per region/room, not per frame: the 3D labels re-sync every frame the camera
        // moves (review B137: 20+ strings a frame while orbiting).
        private string[] _regionCountTexts = Array.Empty<string>();
        private readonly Dictionary<int, string> _roomLabelTexts = new Dictionary<int, string>();
        private int _currentLabelMap = -1;
        private string _currentLabelText = "";

        private void ResetLabelTexts()
        {
            _regionCountTexts = Array.Empty<string>();
            _roomLabelTexts.Clear();
            _currentLabelMap = -1;
        }

        private string RegionCountText(int index, RegionPlatform3D reg)
        {
            if (_regionCountTexts.Length != _layout3D!.Regions.Count) _regionCountTexts = new string[_layout3D.Regions.Count];
            return _regionCountTexts[index] ??= $"{reg.Info.Name} ({reg.RoomMaps.Count})";
        }

        private string RoomLabelText(int map, string shortName, bool current)
        {
            if (current)
            {
                if (map != _currentLabelMap) { _currentLabelMap = map; _currentLabelText = $"★ {shortName} (#{map})"; }
                return _currentLabelText;
            }
            if (!_roomLabelTexts.TryGetValue(map, out string? text))
            {
                text = shortName.Length > 24 ? shortName.Substring(0, 23) + "…" : shortName;
                _roomLabelTexts[map] = text;
            }
            return text;
        }

        private static float EstimateLabelWidth(string text, float fontSize)
        {
            float w = 0f;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                w += c > 0x2E7F ? fontSize * 1.05f : (char.IsUpper(c) ? fontSize * 0.68f : fontSize * 0.58f);
            }
            return w;
        }

        private bool OverlapsAny(Rect r)
        {
            for (int i = 0; i < _occupiedLabelRects.Count; i++)
                if (_occupiedLabelRects[i].Overlaps(r)) return true;
            return false;
        }

        private Label GetOrCreateRoomLabel(int index)
        {
            while (_roomLabels.Count <= index)
            {
                var lbl = new Label("") { pickingMode = PickingMode.Ignore };
                lbl.style.position = Position.Absolute;
                lbl.style.marginTop = lbl.style.marginBottom = lbl.style.marginLeft = lbl.style.marginRight = 0;
                lbl.style.paddingLeft = 4; lbl.style.paddingRight = 4;
                lbl.style.paddingTop = 1; lbl.style.paddingBottom = 1;
                lbl.style.borderTopLeftRadius = lbl.style.borderTopRightRadius = lbl.style.borderBottomLeftRadius = lbl.style.borderBottomRightRadius = 3;
                lbl.style.overflow = Overflow.Hidden;
                lbl.style.textOverflow = TextOverflow.Ellipsis;
                lbl.style.whiteSpace = WhiteSpace.NoWrap;
                lbl.style.unityTextAlign = TextAnchor.MiddleCenter;
                _labelLayer!.Add(lbl);
                _roomLabels.Add(lbl);
            }
            return _roomLabels[index];
        }
    }
}
