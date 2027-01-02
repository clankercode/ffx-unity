#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Threading.Tasks;
using FFXU.Api;
using FFXU.Interop;
using FFXU.Runtime;
using FFXU.Runtime.Looks;
using FFXU.Runtime.UI.SphereGrid;
using FFXU.Runtime.UI.Text;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace FFXU.Runtime.UI
{
    /// <summary>
    /// Upgraded, interactive Sphere Grid view: batched GPU-mesh canvas with high-DPI node icons, true curved &amp;
    /// straight traversed edges, all joined characters' positions &amp; name tags, toggleable Standard/Expert character
    /// regions overlay, mouse drag-to-pan + cursor-anchored scroll-to-zoom, click-to-inspect route &amp; Move-and-Sweep
    /// preview, clickable game panels, and B29 input-tapping execution (zero game memory writes).
    /// </summary>
    internal sealed class SphereGridView : IDisposable
    {
        /// <summary>Pixels per game coordinate unit at closest game zoom (0): 2.4x closer than the legacy 1.0x view.</summary>
        internal const float BaseScale = 2.4f;
        internal const float MinScale = 0.18f;
        internal const float MaxScale = 3.20f;
        /// <summary>Seconds of the view's ease toward the cursor and the zoom level.</summary>
        internal const float EaseTime = 0.075f;

        private const int MaxRows = 16;
        private const int MaxNodeTags = 72;
        private const float DragThresholdPx = 6f;
        private const int ScanSquare = 0x2c;
        private const ushort PadSquareBit = 0x4000;
        private const int ScanNumpadPlus = 0x4e;
        private const int ScanNumpadMinus = 0x4a;
        private static Key[]? _scanToKey;
        private static readonly int[] BasicSphereItems = new int[] { 0x2046, 0x2047, 0x2048, 0x2049, 0x204a };
        private static readonly string[] BasicSphereTags = new string[] { "Pwr", "Mna", "Spd", "Abl", "Frt" };
        private static readonly Color[] BasicSphereColors = new Color[]
        {
            new Color(0.95f, 0.38f, 0.28f, 1f), // Power (Str/Def/HP)
            new Color(0.58f, 0.56f, 1.00f, 1f), // Mana (Mag/MDef/MP)
            new Color(0.28f, 0.90f, 0.66f, 1f), // Speed (Agi/Eva/Acc)
            new Color(1.00f, 0.72f, 0.28f, 1f), // Ability
            new Color(1.00f, 0.86f, 0.32f, 1f), // Fortune (Luck)
        };
        private static readonly string[] DefaultChrNames = new string[]
        {
            "Tidus", "Yuna", "Auron", "Kimahri", "Wakka", "Lulu", "Rikku",
        };
        private static readonly Color[] RegionSwatchColors = new Color[]
        {
            new Color(0.25f, 0.72f, 0.94f, 1f),
            new Color(0.82f, 0.78f, 1.00f, 1f),
            new Color(0.93f, 0.33f, 0.22f, 1f),
            new Color(0.33f, 0.47f, 1.00f, 1f),
            new Color(0.95f, 0.71f, 0.25f, 1f),
            new Color(0.78f, 0.41f, 0.94f, 1f),
            new Color(0.28f, 0.86f, 0.49f, 1f),
        };

        // Root & visual layers
        private readonly VisualElement _root;
        private readonly VisualElement _canvasEl;
        private readonly VisualElement _labelLayer;
        private readonly SphereGridCanvas _canvas = new SphereGridCanvas();
        private readonly SphereGridPanel _panel = new SphereGridPanel();
        private readonly SphereGridBoard _board = new SphereGridBoard();
        private readonly SphereGridDriver _driver = CreateDriver();

        /// <summary>The driver's own account of a goal (every cursor landing, every op, how it ended) goes to the log.</summary>
        private static SphereGridDriver CreateDriver()
        {
            var driver = new SphereGridDriver();
            driver.Tracer = line => Debug.Log("ffx sphere grid: " + line);
            return driver;
        }
        private readonly byte[] _panelRecord = new byte[SphereGridPanel.Bytes];
        private readonly byte[] _boardRecord = new byte[SphereGridBoard.Bytes];

        // Top HUD column (_topBar + _dockArea in flex flow so docks never overlap the stats row)
        private readonly VisualElement _hudColumn;
        private readonly VisualElement _dockArea;
        private readonly VisualElement _topBar;
        private readonly VisualElement _subRow;
        private readonly VisualElement _heroAccent;
        private readonly Label _heroName;
        private readonly Label _heroSlv;
        private readonly Label _heroMode;
        private readonly VisualElement _stats;
        private readonly VisualElement _extraStockBar;
        private readonly Label[] _statValues = new Label[10];
        private readonly long[] _shownStats = new long[10];
        private readonly PartyPill[] _partyPills = new PartyPill[SphereGridBoard.MaxCharacters];
        private readonly StockChip[] _stockChips = new StockChip[5];
        private readonly StockChip[] _extraStockChips = new StockChip[SphereGridBoard.MaxSpheres];
        private readonly SphereStockEntry[] _extraStockEntries = new SphereStockEntry[SphereGridBoard.MaxSpheres];
        private int _extraStockCount;
        private bool _statsVisible;
        private readonly Dictionary<int, (string ShortTag, string FullName)> _sphereLabelCache =
            new Dictionary<int, (string ShortTag, string FullName)>(SphereGridBoard.MaxSpheres);
        private string _sphereLabelLang = "";
        private string _sphereCommonPrefix = "";
        private string _sphereCommonSuffix = "";
        private bool _sphereAffixLoaded;
        private readonly VisualElement _stockTooltip;
        private readonly VisualElement _stockTooltipDot;
        private readonly Label _stockTooltipText;
        private StockChip? _hoveredStockChip;
        private int _hoveredStockItemId;
        private bool _stockTooltipVisible;
        private int _stockTooltipLastItemId;
        private int _stockTooltipLastCount = int.MinValue;
        private string _stockTooltipLastName = "";
        private Color _stockTooltipLastColor;
        private bool _stockTooltipHasColor;

        // Sweep progress banner & transient notice toast
        private readonly VisualElement _sweepBanner;
        private readonly Label _sweepText;
        private readonly VisualElement _toastHost;
        private readonly Label _toastText;

        // Left dock: Node Inspector & Route / Sweep Preview card
        private readonly VisualElement _inspectorBox;
        private readonly VisualElement _inspSwatch;
        private readonly Label _inspTitle;
        private readonly Label _inspSub;
        private readonly VisualElement _inspUnlockedWrap;
        private readonly Label _inspUnlockedLabel;
        private readonly UnlockChip[] _inspUnlockChips = new UnlockChip[SphereGridBoard.MaxCharacters];
        private readonly UnlockedChipRow _inspChipRow;
        private readonly Label _inspCost;
        private readonly Label _inspSweepDetail;
        private const int MaxInspSphereItems = 8;
        private readonly VisualElement _inspSpheresRow;
        private readonly Label _inspSpheresPrefix;
        private readonly Label[] _inspSphereSeps = new Label[MaxInspSphereItems];
        private readonly Label[] _inspSphereItems = new Label[MaxInspSphereItems];
        private readonly Label _inspSpheresSuffix;
        private readonly Button _btnMove;
        private readonly Button _btnSweep;
        private readonly Button _btnAuto, _btnFillConfirm, _btnPause;
        private readonly VisualElement _fillBox;
        private readonly Label _fillTitle, _fillTotals, _fillStock, _fillLocks, _fillReason;
        private Task<AutoFillPlan>? _fillJob;
        private AutoFillPlan? _fillPlan;
        private int _fillChr;
        private SphereGridMode _fillMode;
        private Vector2 _beforeFillCenter;
        private float _beforeFillScale;
        private bool _beforeFillFree;
        internal AutoFillPlan? AutoPreview => _fillPlan;
        private bool PreviewingFill => _fillJob != null || _fillPlan != null;
        /// <summary>The open grid whose Auto-fill preview a left press must not confirm on the game's move-target screen.</summary>
        private static SphereGridView _previewMouseOwner;
        private int _fillDismissFrame = -1;
        private bool CanPlanFill => _open && !_driver.Active && _board.IsJoined(_board.CurrentChr)
            && (_mode == SphereGridMode.Browse || _mode == SphereGridMode.ChooseMoveTarget);
        private readonly Button _btnActivate;
        private readonly UnlockedChipRow _inspActionsRow;
        private readonly Toggle _stopBeforeSkipToggle;
        private const int MaxEmptyFillButtons = 12;
        private readonly VisualElement _emptyFillSection;
        private readonly Button _emptyFillToggle;
        private readonly VisualElement _emptyFillBody;
        private readonly FillSphereButton[] _emptyFillButtons = new FillSphereButton[MaxEmptyFillButtons];
        private readonly SphereStockEntry[] _emptyFillEntries = new SphereStockEntry[MaxEmptyFillButtons];
        private int _emptyFillCount;
        private bool _emptyFillExpanded;

        // Lane B515: completionist statistics panel (bottom-left dock, clear of the left inspector /
        // B508 preview and the right game panel). Pooled rows; recomputed only on board/character change.
        private readonly VisualElement _statsPanelBox;
        private readonly Button _statsToggle;
        private readonly ScrollView _statsBody;
        private readonly Label _statsSummary;
        private readonly Label _statsLocks;
        private readonly Label _statsNote;
        private const int MaxStatsRows = 24;
        private const int MaxStatsSubRows = 8;
        private readonly StatsTypeRow[] _statsRows = new StatsTypeRow[MaxStatsRows];
        private bool _statsOpen = UserSettings.Current.SphereGridStatsOpen;
        private SphereGridStats? _statsModel;
        private ulong _statsStamp;
        private bool _statsHasStamp;
        private string _statsSummaryShown = "";
        private string _statsLocksShown = "";
        internal SphereGridStats? StatsModelForTest => _statsModel;

        // Right dock: Game list panel (Command / Items / Confirm / Help)
        private readonly VisualElement _panelBox;
        private readonly Label _panelHeader;
        private readonly VisualElement _panelRowsHost;
        private readonly List<PanelRow> _rows = new List<PanelRow>(MaxRows);

        // Hover tooltip (pointer hover only; current cursor details live in the lower-left footer)
        private readonly VisualElement _hoverBox;
        private readonly Label _hoverTitle;
        private readonly Label _hoverSub;
        private readonly VisualElement _hoverUnlockedWrap;
        private readonly Label _hoverUnlockedLabel;
        private readonly VisualElement _hoverUnlockedChipsHost;
        private readonly UnlockChip[] _hoverUnlockChips = new UnlockChip[SphereGridBoard.MaxCharacters];
        private readonly UnlockedChipRow _hoverChipRow;

        // Bottom-left cursor info & hints
        private readonly VisualElement _footerLeft;
        private readonly Label _footerNode;
        private readonly Label _footerHelp;
        private readonly VisualElement _footerUnlockedWrap;
        private readonly Label _footerUnlockedLabel;
        private readonly UnlockChip[] _footerUnlockChips = new UnlockChip[SphereGridBoard.MaxCharacters];
        private readonly UnlockedChipRow _footerChipRow;
        private readonly Label _footerHints;
        private readonly int[] _unlockedScratch = new int[SphereGridBoard.MaxCharacters];

        // Bottom-right unobtrusive zoom & view controls
        private readonly VisualElement _toolbar;
        private readonly Button _btnZoomReadout;
        private readonly Button _btnRegions;
        private readonly Button _btnStats;
        private readonly Button _btnCommand;
        private readonly Button _btnBack;
        private bool _backRequested;
        private double _backHoldUntil;
        private const double BackHoldSeconds = 0.35;
        internal Button CommandButton => _btnCommand;
        internal Button BackButton => _btnBack;
        internal Toggle StopBeforeSkipToggle => _stopBeforeSkipToggle;
        /// <summary>EditMode test seam: intercepts Back button Cancel taps (scan, updates) when no GameHost is running.</summary>
        internal Action<int, int>? BackTapForTest;
        internal bool ClickBackForTest(double now = -1.0) =>
            RequestBack(now < 0.0 ? Time.realtimeSinceStartupAsDouble : now);

        // Pooled world-space floating labels (zero per-frame alloc)
        private readonly ChrTag[] _chrTags = new ChrTag[SphereGridBoard.MaxCharacters];
        private readonly Label[] _nodeTags = new Label[MaxNodeTags];
        private readonly Label[] _regionTags = new Label[SphereGridBoard.MaxCharacters];
        private readonly int[] _nodeTagLastNode = new int[MaxNodeTags];
        private readonly ushort[] _nodeTagLastKind = new ushort[MaxNodeTags];

        // Camera & interaction state
        private bool _open;
        private bool _classic;
        private bool _viewValid;
        private bool _freePan;
        private bool _showRegions;
        private Vector2 _center;
        private Vector2 _targetCenter;
        private float _scale = BaseScale;
        private float _targetScale = BaseScale;
        private int _lastGameZoom = -1;
        private int _lastGameCursor = -1;
        private int _lastGameMember = -1;
        private int _hoveredNode = -1;
        private int _inspectedNode = -1;

        // Lane B417: a goal (a move, a sweep, an activation) gave up while the game was still asking for a move target.
        // The card for the node under the cursor would read as a fresh pick of an intermediate node (Confirm Move, Move
        // & Sweep), so it stays off, and Square starts no sweep, until the cursor moves, the screen changes or the player
        // picks a node. The driver backs the grid out to Browse first; this is for a back-out that did not finish.
        private bool _pickMuted;
        private int _pickMutedNode = -1;
        private Vector2 _lastPointerPos;
        private bool _pointerInside;
        private bool _pointerDown;
        private bool _dragging;
        private Vector2 _downPos;
        private Vector2 _lastDragPos;
        private int _activePointerId = -1;

        // Cached preview & regions (recomputed only on state change, never per frame)
        private SphereGridRegionMap? _regions;
        private int _previewNode = -1;
        private int _previewChr = -1;
        private ulong _previewStateKey;
        private MovePlan? _previewMove;
        private SweepPlan? _previewSweep;
        private bool _previewCanActivateNow;
        private int _previewActivateItem;
        private LockActivationPlan _previewLock;
        private int[]? _previewRouteLinks;
        private bool _previewAffordable;

        // Cached panel & text keys (zero per-frame decode / string alloc)
        private ulong _panelKey;
        private bool _hasPanelKey;
        private readonly byte[] _helpShown = new byte[SphereGridPanel.HelpBytes];
        private int _helpShownLength = -1;
        private int _footerMember = int.MinValue;
        private int _footerKind = int.MinValue;
        private int _footerCursor = int.MinValue;
        private int _footerMode = int.MinValue;
        private int _footerActMask = int.MinValue;
        private string _footerLang = "";
        private int _footerKeys = -1;
        // Lane B569: when the labels that name G and T were last checked (RefreshKeyHints), and the last answer.
        private int _keyHintsFfxu = int.MinValue, _keyHintsMods = int.MinValue, _keyHintsFrame = int.MinValue;
        private bool _autoKeyFree = true, _statsKeyFree = true;
        private bool _hoverVisible;
        private float _lastHoverTx = float.NaN;
        private float _lastHoverTy = float.NaN;
        private int _shownRows;
        private int _firstRow;
        private int _rowCursor = int.MinValue;
        private int _rowIconAtlasVersion = -1;
        private readonly List<string> _rowNames = new List<string>(MaxRows);
        private readonly List<int> _rowIcons = new List<int>(MaxRows);
        private readonly List<int> _rowQtys = new List<int>(MaxRows);
        private readonly string[] _chrNames = new string[SphereGridBoard.MaxCharacters];
        private bool _chrNamesLoaded;
        private string _chrNamesLang = "";
        private ulong _topBarKey;
        private bool _hasTopBarKey;
        private int _lastZoomPct = -1;
        private int _lastToolbarFlags = -1;
        private string _panelHelp = "";
        private string _lastStatusTitle = "";
        private string _lastStatusDetail = "";
        private string _lastToastShown = "";
        private double _toastUntil;
        private (int Node, ushort Kind, int Character, byte Activation, string? Language)? _hoverKey;
        private bool _lastVanillaBg;
        private float _lastMaxHeightArea = -1f;
        private float _lastFooterMaxAreaW = -1f;
        private float _lastInspMaxW = -1f;
        private float _lastDockTop = -1f;
        private float _lastHudBottom = -1f;
        private float _lastDockMinHeight = -1f;
        private int _topBarDensity = -1;
        internal const float CompactTopBarWidth = 1140f;
        internal const float TightTopBarWidth = 860f;
        private Vector2 _lastCanvasSize;
        private ulong _lastVisualHash;
        private bool _hasVisualHash;
        private readonly float[] _placedChrX = new float[SphereGridBoard.MaxCharacters];
        private readonly float[] _placedChrY = new float[SphereGridBoard.MaxCharacters];
        private readonly bool[] _placedChrVisible = new bool[SphereGridBoard.MaxCharacters];
        private int _startedShortcutFrame = -1;
        private GameHost? _scanBusyHost;
        private Action<int, int>? _tapUpdatesDel;
        private Action<int, int, bool>? _tapQuietDel; // lane B476
        private Func<int, bool>? _scanBusyDel;
        private SphereGridMode _lastMode;
        private readonly StringBuilder _sb = new StringBuilder(256);

        // Latest snapshot refs for button callbacks
        private UiText? _lastText;
        private Snapshot? _lastSnapshot;
        private SphereGridMode _mode;

        // Opt-in render cost seam (--sphere-grid-cost)
        private readonly bool _cost;
        private long _costTicks;
        private int _costFrames;
        private double _costMs;

        internal SphereGridView(VisualElement root)
        {
            var sheet = Resources.Load<StyleSheet>("ffxu-sphere-grid");

            _root = new VisualElement { name = "sphere-grid", pickingMode = PickingMode.Ignore };
            _root.AddToClassList("sg-root");
            if (sheet != null) _root.styleSheets.Add(sheet);
            root.Add(_root);

            // 1. Interactive canvas layer (batched custom GPU mesh)
            _canvasEl = new VisualElement { name = "sphere-grid-canvas", pickingMode = PickingMode.Position };
            _canvasEl.AddToClassList("sg-canvas");
            _canvasEl.generateVisualContent += Draw;
            _canvasEl.RegisterCallback<PointerDownEvent>(OnPointerDown);
            _canvasEl.RegisterCallback<PointerMoveEvent>(OnPointerMove);
            _canvasEl.RegisterCallback<PointerUpEvent>(OnPointerUp);
            _canvasEl.RegisterCallback<PointerCaptureOutEvent>(OnPointerCaptureOut);
            _canvasEl.RegisterCallback<PointerLeaveEvent>(OnPointerLeave);
            _canvasEl.RegisterCallback<WheelEvent>(OnWheel);
            _canvasEl.RegisterCallback<GeometryChangedEvent>(e => SyncFooterMaxWidth(e.newRect.width));
            _root.Add(_canvasEl);

            // 2. Pooled world-space labels layer
            _labelLayer = new VisualElement { name = "sphere-grid-labels", pickingMode = PickingMode.Ignore };
            _labelLayer.AddToClassList("sg-labels");
            _root.Add(_labelLayer);

            for (int c = 0; c < SphereGridBoard.MaxCharacters; c++)
            {
                _chrNames[c] = DefaultChrNames[c];
                var rTag = new Label { pickingMode = PickingMode.Ignore };
                rTag.AddToClassList("sg-region-tag");
                rTag.usageHints = UsageHints.DynamicTransform;
                Ui.Show(rTag, false);
                _labelLayer.Add(rTag);
                _regionTags[c] = rTag;
            }

            for (int i = 0; i < MaxNodeTags; i++)
            {
                var nTag = new Label { pickingMode = PickingMode.Ignore };
                nTag.AddToClassList("sg-node-tag");
                nTag.usageHints = UsageHints.DynamicTransform;
                Ui.Show(nTag, false);
                _labelLayer.Add(nTag);
                _nodeTags[i] = nTag;
                _nodeTagLastNode[i] = -1;
                _nodeTagLastKind[i] = 0xffff;
            }

            for (int c = 0; c < SphereGridBoard.MaxCharacters; c++)
            {
                int chrId = c;
                _chrTags[c] = new ChrTag(_labelLayer, () => OnCharacterClicked(chrId));
            }

            // 3. Top HUD column: _topBar and _dockArea in flex flow so right/left docks ([V] status hint,
            //    command/item/confirm/status panels, inspector, sweep banner) always sit below _topBar's real
            //    height on Frame 0 and at every aspect ratio (4:3, 16:9, 21:9) with zero hardcoded offsets.
            _hudColumn = new VisualElement { name = "sphere-hud-column", pickingMode = PickingMode.Ignore };
            _hudColumn.AddToClassList("sg-hud-column");
            _root.Add(_hudColumn);

            _topBar = new VisualElement { name = "sphere-topbar", pickingMode = PickingMode.Position };
            _topBar.AddToClassList("sg-topbar");
            _topBar.RegisterCallback<GeometryChangedEvent>(e =>
            {
                SyncTopBarDensity(e.newRect.width);
                if (_stockTooltipVisible) PositionStockTooltip();
            });
            _hudColumn.Add(_topBar);

            var header = new VisualElement { name = "sphere-topbar-header", pickingMode = PickingMode.Ignore };
            header.AddToClassList("sg-topbar-header");
            _topBar.Add(header);

            var hero = new VisualElement { pickingMode = PickingMode.Ignore };
            hero.AddToClassList("sg-hero");
            header.Add(hero);

            _heroAccent = new VisualElement { pickingMode = PickingMode.Ignore };
            _heroAccent.AddToClassList("sg-hero-accent");
            hero.Add(_heroAccent);

            var heroCol = new VisualElement { pickingMode = PickingMode.Ignore };
            heroCol.AddToClassList("sg-hero-col");
            hero.Add(heroCol);

            var heroRow = new VisualElement { pickingMode = PickingMode.Ignore };
            heroRow.AddToClassList("sg-hero-row");
            heroCol.Add(heroRow);

            _heroName = new Label { pickingMode = PickingMode.Ignore };
            _heroName.AddToClassList("sg-hero-name");
            heroRow.Add(_heroName);

            _heroSlv = new Label { pickingMode = PickingMode.Ignore };
            _heroSlv.AddToClassList("sg-slv-pill");
            heroRow.Add(_heroSlv);

            _heroMode = new Label { pickingMode = PickingMode.Ignore };
            _heroMode.AddToClassList("sg-mode-pill");
            heroRow.Add(_heroMode);

            var partyBar = new VisualElement { name = "sphere-party-bar", pickingMode = PickingMode.Ignore };
            partyBar.AddToClassList("sg-party-bar");
            header.Add(partyBar);
            for (int c = 0; c < SphereGridBoard.MaxCharacters; c++)
            {
                int chrId = c;
                _partyPills[c] = new PartyPill(partyBar, () => OnCharacterClicked(chrId));
            }

            var stockBar = new VisualElement { name = "sphere-stock-bar", pickingMode = PickingMode.Ignore };
            stockBar.AddToClassList("sg-stock-bar");
            header.Add(stockBar);
            for (int i = 0; i < 5; i++)
                _stockChips[i] = new StockChip(stockBar, BasicSphereItems[i], BasicSphereColors[i], BasicSphereTags[i],
                    OnStockChipEnter, OnStockChipLeave, OnStockChipGeometryChanged);

            _subRow = new VisualElement { name = "sphere-topbar-subrow", pickingMode = PickingMode.Ignore };
            _subRow.AddToClassList("sg-topbar-subrow");
            _topBar.Add(_subRow);

            _stats = new VisualElement { name = "sphere-stats", pickingMode = PickingMode.Ignore };
            _stats.AddToClassList("sg-stats");
            _subRow.Add(_stats);
            for (int i = 0; i < _statValues.Length; i++)
            {
                var cell = new VisualElement { pickingMode = PickingMode.Ignore };
                cell.AddToClassList("sg-stat-cell");
                _stats.Add(cell);
                string title = i == 0 ? "HP" : i == 1 ? "MP" : FieldMenu.StatusOverdriveTheme.StatNames[i - 2];
                Ui.Label(cell, "sg-stat-name", title);
                _statValues[i] = Ui.Label(cell, "sg-stat-value", "—");
                _statValues[i].name = $"sphere-stat-{i}";
                _shownStats[i] = -1;
            }
            Ui.Show(_stats, false);

            _extraStockBar = new VisualElement { name = "sphere-extra-stock-bar", pickingMode = PickingMode.Ignore };
            _extraStockBar.AddToClassList("sg-extra-stock-bar");
            _subRow.Add(_extraStockBar);
            for (int i = 0; i < SphereGridBoard.MaxSpheres; i++)
            {
                var chip = new StockChip(_extraStockBar, 0, Color.white, "",
                    OnStockChipEnter, OnStockChipLeave, OnStockChipGeometryChanged);
                chip.Root.name = $"sphere-extra-stock-{i}";
                Ui.Show(chip.Root, false);
                _extraStockChips[i] = chip;
            }
            Ui.Show(_extraStockBar, false);
            Ui.Show(_subRow, false);

            _dockArea = new VisualElement { name = "sphere-dock-area", pickingMode = PickingMode.Ignore };
            _dockArea.AddToClassList("sg-dock-area");
            _hudColumn.Add(_dockArea);

            // 4. Sweep progress banner (top-center, shown only while driving a Move/Sweep/Use)
            _sweepBanner = new VisualElement { pickingMode = PickingMode.Ignore };
            _sweepBanner.AddToClassList("sg-sweep-banner");
            var sweepPill = new VisualElement { pickingMode = PickingMode.Position };
            sweepPill.AddToClassList("sg-sweep-pill");
            _sweepText = new Label { pickingMode = PickingMode.Ignore };
            _sweepText.AddToClassList("sg-sweep-text");
            sweepPill.Add(_sweepText);
            _btnPause = new Button(_driver.TogglePause) { text = "Pause", focusable = false };
            _btnPause.AddToClassList("sg-btn");
            sweepPill.Add(_btnPause);
            var stopBtn = new Button(OnStopDriverClicked) { text = "Stop [Esc]", focusable = false };
            stopBtn.AddToClassList("sg-sweep-stop");
            sweepPill.Add(stopBtn);
            _sweepBanner.Add(sweepPill);
            Ui.Show(_sweepBanner, false);
            _dockArea.Add(_sweepBanner);

            // 5. Transient notice toast
            _toastHost = new VisualElement { pickingMode = PickingMode.Ignore };
            _toastHost.AddToClassList("sg-toast-host");
            var toastCard = new VisualElement { pickingMode = PickingMode.Ignore };
            toastCard.AddToClassList("sg-toast");
            _toastText = new Label { pickingMode = PickingMode.Ignore };
            _toastText.AddToClassList("sg-toast-text");
            toastCard.Add(_toastText);
            _toastHost.Add(toastCard);
            Ui.Show(_toastHost, false);
            _dockArea.Add(_toastHost);

            // 6. Left dock: Node Inspector & Route / Sweep Preview card
            _inspectorBox = new VisualElement { name = "sphere-inspector", pickingMode = PickingMode.Position };
            _inspectorBox.AddToClassList("sg-inspector");
            _dockArea.Add(_inspectorBox);

            var inspHead = new VisualElement { pickingMode = PickingMode.Ignore };
            inspHead.AddToClassList("sg-insp-head");
            _inspectorBox.Add(inspHead);

            var inspTitleWrap = new VisualElement { pickingMode = PickingMode.Ignore };
            inspTitleWrap.AddToClassList("sg-insp-title-wrap");
            inspHead.Add(inspTitleWrap);

            _inspSwatch = new VisualElement { pickingMode = PickingMode.Ignore };
            _inspSwatch.AddToClassList("sg-insp-swatch");
            inspTitleWrap.Add(_inspSwatch);

            _inspTitle = new Label { pickingMode = PickingMode.Ignore };
            _inspTitle.AddToClassList("sg-insp-title");
            inspTitleWrap.Add(_inspTitle);

            var closeInsp = new Button(DismissInspector) { text = "×", focusable = false };
            closeInsp.AddToClassList("sg-insp-close");
            inspHead.Add(closeInsp);

            _inspSub = new Label { pickingMode = PickingMode.Ignore };
            _inspSub.AddToClassList("sg-insp-sub");
            _inspectorBox.Add(_inspSub);

            _inspUnlockedWrap = new VisualElement { name = "sphere-insp-unlocked", pickingMode = PickingMode.Ignore };
            _inspUnlockedWrap.AddToClassList("sg-insp-unlocked");
            _inspUnlockedLabel = new Label { name = "sphere-insp-unlocked-label", pickingMode = PickingMode.Ignore };
            _inspUnlockedLabel.AddToClassList("sg-hover-unlocked-label");
            _inspUnlockedWrap.Add(_inspUnlockedLabel);
            for (int c = 0; c < SphereGridBoard.MaxCharacters; c++)
                _inspUnlockChips[c] = new UnlockChip(_inspUnlockedWrap, $"sphere-insp-unlock-{c}");
            Ui.Show(_inspUnlockedWrap, false);
            _inspectorBox.Add(_inspUnlockedWrap);
            _inspChipRow = new UnlockedChipRow(_inspectorBox, _inspUnlockedWrap, _inspUnlockChips, _inspUnlockedLabel);

            var rule = new VisualElement { pickingMode = PickingMode.Ignore };
            rule.AddToClassList("sg-insp-rule");
            _inspectorBox.Add(rule);

            var secLbl = new Label("ROUTE & SWEEP PREVIEW") { pickingMode = PickingMode.Ignore };
            secLbl.AddToClassList("sg-insp-section");
            _inspectorBox.Add(secLbl);

            _inspCost = new Label { pickingMode = PickingMode.Ignore };
            _inspCost.AddToClassList("sg-insp-cost");
            _inspectorBox.Add(_inspCost);

            _inspSweepDetail = new Label { pickingMode = PickingMode.Ignore };
            _inspSweepDetail.AddToClassList("sg-insp-sweep-detail");
            _inspectorBox.Add(_inspSweepDetail);

            _inspSpheresRow = new VisualElement { name = "sphere-insp-spheres", pickingMode = PickingMode.Ignore };
            _inspSpheresRow.AddToClassList("sg-insp-spheres-row");
            _inspSpheresPrefix = new Label("Spheres:") { pickingMode = PickingMode.Ignore };
            _inspSpheresPrefix.AddToClassList("sg-insp-spheres");
            _inspSpheresPrefix.AddToClassList("sg-insp-spheres-prefix");
            _inspSpheresRow.Add(_inspSpheresPrefix);
            for (int i = 0; i < MaxInspSphereItems; i++)
            {
                var sep = new Label("·") { pickingMode = PickingMode.Ignore };
                sep.AddToClassList("sg-insp-spheres");
                sep.AddToClassList("sg-insp-spheres-sep");
                Ui.Show(sep, false);
                _inspSpheresRow.Add(sep);
                _inspSphereSeps[i] = sep;

                var item = new Label { name = $"sphere-insp-sphere-{i}", pickingMode = PickingMode.Ignore };
                item.AddToClassList("sg-insp-spheres");
                Ui.Show(item, false);
                _inspSpheresRow.Add(item);
                _inspSphereItems[i] = item;
            }
            _inspSpheresSuffix = new Label("· Locks skipped") { pickingMode = PickingMode.Ignore };
            _inspSpheresSuffix.AddToClassList("sg-insp-spheres");
            _inspSpheresSuffix.AddToClassList("sg-insp-spheres-suffix");
            _inspSpheresRow.Add(_inspSpheresSuffix);
            Ui.Show(_inspSpheresRow, false);
            _inspectorBox.Add(_inspSpheresRow);

            var actions = new VisualElement { pickingMode = PickingMode.Ignore };
            actions.AddToClassList("sg-insp-actions");
            _inspectorBox.Add(actions);

            _btnMove = new Button(OnMoveButtonClicked) { text = "Move Here", focusable = false };
            _btnMove.AddToClassList("sg-btn");
            actions.Add(_btnMove);

            _btnSweep = new Button(OnSweepButtonClicked) { text = "Move & Sweep", focusable = false };
            _btnSweep.AddToClassList("sg-btn");
            _btnSweep.AddToClassList("sg-btn-primary");
            actions.Add(_btnSweep);
            _btnAuto = new Button(PreviewAutoFill) { name = "sphere-auto-fill", text = "Auto-fill" + AutoKeyHint(), focusable = false };
            _btnAuto.AddToClassList("sg-btn");
            actions.Add(_btnAuto);

            _btnActivate = new Button(OnActivateButtonClicked) { text = "Activate Now", focusable = false };
            _btnActivate.AddToClassList("sg-btn");
            _btnActivate.AddToClassList("sg-btn-gold");
            actions.Add(_btnActivate);

            _inspActionsRow = new UnlockedChipRow(_inspectorBox, actions, new VisualElement[] { _btnMove, _btnSweep, _btnAuto, _btnActivate });

            _fillBox = new VisualElement { name = "sphere-auto-preview" };
            _fillBox.AddToClassList("sg-inspector");
            _fillBox.AddToClassList("sg-auto-preview");
            _dockArea.Add(_fillBox);
            _fillTitle = Ui.Label(_fillBox, "sg-insp-title");
            _fillTotals = Ui.Label(_fillBox, "sg-insp-cost");
            _fillStock = Ui.Label(_fillBox, "sg-insp-sweep-detail");
            var fillRule = new VisualElement();
            fillRule.AddToClassList("sg-insp-rule");
            _fillBox.Add(fillRule);
            _fillLocks = Ui.Label(_fillBox, "sg-insp-sweep-detail");
            _fillReason = Ui.Label(_fillBox, "sg-insp-sub");
            var fillActions = new VisualElement();
            fillActions.AddToClassList("sg-insp-actions");
            _fillBox.Add(fillActions);
            _btnFillConfirm = new Button(ConfirmAutoFill) { text = "Start Auto-fill", focusable = false };
            _btnFillConfirm.AddToClassList("sg-btn");
            _btnFillConfirm.AddToClassList("sg-btn-primary");
            fillActions.Add(_btnFillConfirm);
            var fillCancel = new Button(CloseAutoFill) { text = "Cancel", focusable = false };
            fillCancel.AddToClassList("sg-btn");
            fillActions.Add(fillCancel);
            Ui.Show(_fillBox, false);

            _stopBeforeSkipToggle = new Toggle
            {
                name = "sphere-stop-before-skip",
                text = "Stop before a skipped node (missing sphere)",
                value = StopBeforeSkipSetting(),
                focusable = false,
                delegatesFocus = false,
            };
            var toggleInput = _stopBeforeSkipToggle.Q(className: Toggle.inputUssClassName);
            if (toggleInput != null) toggleInput.focusable = false;
            _stopBeforeSkipToggle.AddToClassList("sg-insp-checkbox");
            _stopBeforeSkipToggle.RegisterCallback<PointerDownEvent>(e => e.StopPropagation());
            _stopBeforeSkipToggle.RegisterValueChangedCallback(OnStopBeforeSkipChanged);
            Ui.Show(_stopBeforeSkipToggle, false);
            _inspectorBox.Add(_stopBeforeSkipToggle);

            _emptyFillSection = new VisualElement { name = "sphere-empty-fill", pickingMode = PickingMode.Ignore };
            _emptyFillSection.AddToClassList("sg-empty-fill");
            _emptyFillToggle = new Button(OnEmptyFillToggleClicked)
            {
                name = "sphere-empty-fill-toggle",
                text = "▸ Fill Empty Node",
                focusable = false,
            };
            _emptyFillToggle.AddToClassList("sg-empty-fill-toggle");
            _emptyFillToggle.RegisterCallback<PointerDownEvent>(e => e.StopPropagation());
            _emptyFillSection.Add(_emptyFillToggle);

            _emptyFillBody = new VisualElement { name = "sphere-empty-fill-body", pickingMode = PickingMode.Ignore };
            _emptyFillBody.AddToClassList("sg-empty-fill-body");
            for (int i = 0; i < MaxEmptyFillButtons; i++)
            {
                int slot = i;
                _emptyFillButtons[i] = new FillSphereButton(_emptyFillBody, $"sphere-empty-fill-btn-{i}",
                    () => OnEmptyFillSphereClicked(slot));
            }
            Ui.Show(_emptyFillBody, false);
            _emptyFillSection.Add(_emptyFillBody);
            Ui.Show(_emptyFillSection, false);
            _inspectorBox.Add(_emptyFillSection);

            Ui.Show(_inspectorBox, false);

            // 7. Right dock: Clickable game list panel
            _panelBox = new VisualElement { name = "sphere-panel", pickingMode = PickingMode.Position };
            _panelBox.AddToClassList("sg-panel");
            _panelBox.RegisterCallback<WheelEvent>(OnPanelWheel);
            _panelHeader = new Label { pickingMode = PickingMode.Ignore };
            _panelHeader.AddToClassList("sg-panel-header");
            _panelBox.Add(_panelHeader);
            _panelRowsHost = new VisualElement { pickingMode = PickingMode.Ignore };
            _panelRowsHost.AddToClassList("sg-panel-rows");
            _panelBox.Add(_panelRowsHost);
            _panelBox.RegisterCallback<GeometryChangedEvent>(_ => SyncInspectorMaxWidth());
            Ui.Show(_panelBox, false);
            _dockArea.Add(_panelBox);

            // 7b. Lane B515: statistics panel docked bottom-left of the dock area (the inspector and
            // B508 preview own the top-left; the game list panel owns the right).
            _statsPanelBox = new VisualElement { name = "sphere-stats-panel", pickingMode = PickingMode.Position };
            _statsPanelBox.AddToClassList("sg-stats-panel");
            _statsToggle = new Button(ToggleStatsPanel) { name = "sphere-stats-toggle", focusable = false };
            _statsToggle.AddToClassList("sg-stats-toggle");
            _statsToggle.RegisterCallback<PointerDownEvent>(e => e.StopPropagation());
            _statsPanelBox.Add(_statsToggle);
            // B515 review: the body scrolls (wheel over the panel scrolls it, never the grid zoom);
            // rows beyond the panel's max-height were clipped unreachable with no scroll affordance.
            _statsBody = new ScrollView(ScrollViewMode.Vertical) { name = "sphere-stats-body", pickingMode = PickingMode.Position, focusable = false };
            _statsBody.AddToClassList("sg-stats-body");
            _statsBody.verticalScrollerVisibility = ScrollerVisibility.Hidden;
            _statsBody.RegisterCallback<WheelEvent>(e => e.StopPropagation());
            _statsSummary = Ui.Label(_statsBody, "sg-stats-summary");
            for (int i = 0; i < MaxStatsRows; i++)
                _statsRows[i] = new StatsTypeRow(_statsBody, i, ToggleStatsType);
            _statsLocks = Ui.Label(_statsBody, "sg-stats-locks");
            _statsNote = Ui.Label(_statsBody, "sg-stats-note");
            _statsPanelBox.Add(_statsBody);
            ApplyStatsPanelVisibility();
            _dockArea.Add(_statsPanelBox);

            // 8. Lightweight hover tooltip (pointer hover only)
            _hoverBox = new VisualElement { name = "sphere-hover", pickingMode = PickingMode.Ignore };
            _hoverBox.AddToClassList("sg-hover");
            _hoverBox.usageHints = UsageHints.DynamicTransform;
            _hoverBox.RegisterCallback<GeometryChangedEvent>(_ => { if (_hoverVisible) PositionHoverBox(); });
            _hoverTitle = new Label { name = "sphere-hover-title", pickingMode = PickingMode.Ignore };
            _hoverTitle.AddToClassList("sg-hover-title");
            _hoverBox.Add(_hoverTitle);
            _hoverSub = new Label { name = "sphere-hover-sub", pickingMode = PickingMode.Ignore };
            _hoverSub.AddToClassList("sg-hover-sub");
            _hoverBox.Add(_hoverSub);

            _hoverUnlockedWrap = new VisualElement { name = "sphere-hover-unlocked", pickingMode = PickingMode.Ignore };
            _hoverUnlockedWrap.AddToClassList("sg-hover-unlocked");
            _hoverUnlockedLabel = new Label { name = "sphere-hover-unlocked-label", pickingMode = PickingMode.Ignore };
            _hoverUnlockedLabel.AddToClassList("sg-hover-unlocked-label");
            _hoverUnlockedWrap.Add(_hoverUnlockedLabel);
            _hoverUnlockedChipsHost = new VisualElement { name = "sphere-hover-unlocked-chips", pickingMode = PickingMode.Ignore };
            _hoverUnlockedChipsHost.AddToClassList("sg-hover-unlocked-chips");
            _hoverUnlockedWrap.Add(_hoverUnlockedChipsHost);
            for (int c = 0; c < SphereGridBoard.MaxCharacters; c++)
                _hoverUnlockChips[c] = new UnlockChip(_hoverUnlockedChipsHost, $"sphere-hover-unlock-{c}");
            Ui.Show(_hoverUnlockedWrap, false);
            _hoverBox.Add(_hoverUnlockedWrap);
            _hoverChipRow = new UnlockedChipRow(_hoverBox, _hoverUnlockedChipsHost, _hoverUnlockChips, null);

            Ui.Show(_hoverBox, false);
            _root.Add(_hoverBox);

            // 8b. Lightweight sphere stock chip hover tooltip (full game name + held count)
            _stockTooltip = new VisualElement { name = "sphere-stock-tooltip", pickingMode = PickingMode.Ignore };
            _stockTooltip.AddToClassList("sg-stock-tooltip");
            _stockTooltip.usageHints = UsageHints.DynamicTransform;
            _stockTooltip.RegisterCallback<GeometryChangedEvent>(_ => { if (_stockTooltipVisible) PositionStockTooltip(); });
            _stockTooltipDot = new VisualElement { pickingMode = PickingMode.Ignore };
            _stockTooltipDot.AddToClassList("sg-stock-tooltip-dot");
            _stockTooltip.Add(_stockTooltipDot);
            _stockTooltipText = new Label { name = "sphere-stock-tooltip-text", pickingMode = PickingMode.Ignore };
            _stockTooltipText.AddToClassList("sg-stock-tooltip-text");
            _stockTooltip.Add(_stockTooltipText);
            Ui.Show(_stockTooltip, false);
            _root.Add(_stockTooltip);

            // 9. Bottom-left cursor node & hints strip
            _footerLeft = new VisualElement { name = "sphere-title", pickingMode = PickingMode.Ignore };
            _footerLeft.AddToClassList("sg-footer-left");
            _footerNode = new Label { pickingMode = PickingMode.Ignore };
            _footerNode.AddToClassList("sg-footer-node");
            _footerLeft.Add(_footerNode);
            _footerHelp = new Label { pickingMode = PickingMode.Ignore };
            _footerHelp.AddToClassList("sg-footer-help");
            _footerLeft.Add(_footerHelp);

            _footerUnlockedWrap = new VisualElement { name = "sphere-footer-unlocked", pickingMode = PickingMode.Ignore };
            _footerUnlockedWrap.AddToClassList("sg-footer-unlocked");
            _footerUnlockedLabel = new Label { name = "sphere-footer-unlocked-label", pickingMode = PickingMode.Ignore };
            _footerUnlockedLabel.AddToClassList("sg-hover-unlocked-label");
            _footerUnlockedWrap.Add(_footerUnlockedLabel);
            for (int c = 0; c < SphereGridBoard.MaxCharacters; c++)
                _footerUnlockChips[c] = new UnlockChip(_footerUnlockedWrap, $"sphere-footer-unlock-{c}");
            Ui.Show(_footerUnlockedWrap, false);
            _footerLeft.Add(_footerUnlockedWrap);
            _footerChipRow = new UnlockedChipRow(_footerLeft, _footerUnlockedWrap, _footerUnlockChips, _footerUnlockedLabel);

            _footerHints = new Label("")
            {
                pickingMode = PickingMode.Ignore,
            };
            _footerHints.AddToClassList("sg-footer-hints");
            _footerLeft.Add(_footerHints);
            _root.Add(_footerLeft);
            _footerLeft.RegisterCallback<GeometryChangedEvent>(_ => SyncFooterReserve());

            // 10. Bottom-right unobtrusive zoom & view controls
            _toolbar = new VisualElement { name = "sphere-toolbar", pickingMode = PickingMode.Position };
            _toolbar.AddToClassList("sg-toolbar");

            var btnOut = new Button(() => StepZoom(1f / 1.35f)) { text = "−", focusable = false };
            btnOut.AddToClassList("sg-tool-btn");
            _toolbar.Add(btnOut);

            _btnZoomReadout = new Button(ToggleCloseOrFit) { text = "240%", focusable = false };
            _btnZoomReadout.AddToClassList("sg-tool-btn");
            _btnZoomReadout.AddToClassList("sg-tool-zoom");
            _toolbar.Add(_btnZoomReadout);

            var btnIn = new Button(() => StepZoom(1.35f)) { text = "+", focusable = false };
            btnIn.AddToClassList("sg-tool-btn");
            _toolbar.Add(btnIn);

            var sep1 = new VisualElement { pickingMode = PickingMode.Ignore };
            sep1.AddToClassList("sg-tool-sep");
            _toolbar.Add(sep1);

            var btnFit = new Button(ZoomToFit) { text = "Fit", focusable = false };
            btnFit.AddToClassList("sg-tool-btn");
            _toolbar.Add(btnFit);

            var btnCenter = new Button(RecenterOnCursor) { text = "Center", focusable = false };
            btnCenter.AddToClassList("sg-tool-btn");
            _toolbar.Add(btnCenter);

            var sep2 = new VisualElement { pickingMode = PickingMode.Ignore };
            sep2.AddToClassList("sg-tool-sep");
            _toolbar.Add(sep2);

            _btnRegions = new Button(ToggleRegions) { text = "Regions", focusable = false };
            _btnRegions.AddToClassList("sg-tool-btn");
            _toolbar.Add(_btnRegions);

            _btnStats = new Button(ToggleStatsPanel) { name = "sphere-stats-btn", text = "Stats" + StatsKeyHint(), focusable = false };
            _btnStats.AddToClassList("sg-tool-btn");
            _btnStats.RegisterCallback<PointerDownEvent>(e => e.StopPropagation());
            _toolbar.Add(_btnStats);

            var sep3 = new VisualElement { pickingMode = PickingMode.Ignore };
            sep3.AddToClassList("sg-tool-sep");
            _toolbar.Add(sep3);

            _btnCommand = new Button(OnCommandButtonClicked) { name = "sphere-command-btn", text = "Command", focusable = false };
            _btnCommand.AddToClassList("sg-tool-btn");
            _btnCommand.RegisterCallback<PointerDownEvent>(e => e.StopPropagation());
            _toolbar.Add(_btnCommand);

            _btnBack = new Button(OnBackClicked) { name = "sphere-back-btn", text = "Back", focusable = false };
            _btnBack.AddToClassList("sg-tool-btn");
            _btnBack.RegisterCallback<PointerDownEvent>(e => e.StopPropagation());
            _toolbar.Add(_btnBack);

            _root.Add(_toolbar);
            _toolbar.RegisterCallback<GeometryChangedEvent>(e =>
            {
                if (Mathf.Abs(e.newRect.width - e.oldRect.width) <= 0.5f) return;
                float w = _lastFooterMaxAreaW;
                _lastFooterMaxAreaW = -1f;
                SyncFooterMaxWidth(w > 100f ? w : _canvasEl.contentRect.width);
            });

            Ui.Show(_root, false);
            _cost = GameSettings.Flag("sphere-grid-cost");
            SyncLook();
        }

        // ---- Public / Internal test seams (preserving B32 invariants + new seams) ----
        internal SphereGridPanel Panel => _panel;
        internal SphereGridBoard Board => _board;
        internal SphereGridCanvas Canvas => _canvas;
        internal SphereGridDriver Driver => _driver;
        /// <summary>Lane B332: the view's hold on the host's auto-input, kept while a goal of <see cref="Driver"/> runs, so
        /// its taps go on in an unfocused window (<see cref="Pump"/> keeps it in step every frame the grid is up).</summary>
        private readonly AutoInputHold _input = new("the Sphere Grid");
        /// <summary>For the checks (lane B332): true while the view holds the host's auto-input for a running goal.</summary>
        internal bool AutoInputHeld => _input.Held;
        /// <summary>Lane B332: the hold follows the driver: taken while a goal runs, let go the tick it ends.</summary>
        internal void SyncAutoInput(GameHost host) => _input.Sync(host, _driver.Active);
        internal bool Open => _open;
        internal bool HoverVisible => _hoverVisible;
        internal bool DriverActive => _driver.Active;
        private bool DriverBusyForUi => _driver.Active && !_driver.IsPanelWheelScroll;
        internal Vector2 ViewCenter => _center;
        internal float ViewScale => _scale;
        internal bool CostMeasuring => _cost;
        internal double LastCostMs => _costMs;
        internal int InspectedNode => _inspectedNode;

        /// <summary>For self-tests: selects a node to show its Route &amp; Sweep inspector card immediately.</summary>
        internal void InspectNodeForTest(int node)
        {
            _inspectedNode = node;
            _pickMuted = false;
            _previewStateKey = 0;
            if (_open && _lastText != null && node >= 0 && node < _board.NodeCount)
            {
                int chr = _board.CurrentChr < SphereGridBoard.MaxCharacters ? _board.CurrentChr : 0;
                UpdateRoutePreview(chr, _board.CursorNode, _lastText);
                _targetCenter = new Vector2(_board.Nodes[node].X, _board.Nodes[node].Y);
                _freePan = true;
            }
            _canvasEl.MarkDirtyRepaint();
        }

        /// <summary>For self-tests: starts Move &amp; Sweep on the currently previewed sweep plan.</summary>
        internal bool StartSweepForTest()
        {
            if (!_open || _driver.Active || _previewSweep == null || !_previewSweep.Reachable || !_previewSweep.CanAfford)
                return false;
            _freePan = false;
            return _driver.StartSweep(_previewSweep);
        }

        /// <summary>For self-tests: fits the whole grid into the viewport.</summary>
        internal void ZoomToFitForTest() => ZoomToFit();

        /// <summary>For self-tests: pans to the given world coordinate and zoom scale immediately.</summary>
        internal void SetCameraForTest(Vector2 center, float scale)
        {
            _freePan = true;
            _center = _targetCenter = ClampCenter(center);
            _scale = _targetScale = Mathf.Clamp(scale, MinScale, MaxScale);
            if (_lastText != null)
            {
                int chr = _board.CurrentChr < SphereGridBoard.MaxCharacters ? _board.CurrentChr : 0;
                UpdateWorldLabels(_lastText, chr);
                UpdateHoverTooltip(_lastText, chr);
            }
            _canvasEl.MarkDirtyRepaint();
        }

        /// <summary>For self-tests: hovers the given node with a synthetic pointer position so the hover card appears.</summary>
        internal void HoverNodeForTest(int node)
        {
            if (node < 0 || node >= _board.NodeCount || !_board.Nodes[node].Valid)
            {
                ClearHoverForTest();
                return;
            }
            Rect area = _canvasEl.contentRect;
            Vector2 origin = CanvasOrigin(area);
            var n = _board.Nodes[node];
            _pointerInside = true;
            _dragging = false;
            _inspectedNode = -1;
            _hoveredNode = node;
            _lastPointerPos = Map(new Vector2(n.X, n.Y), _center, _scale, origin);
            _hoverKey = null;
            if (_lastText != null)
            {
                int chr = _board.CurrentChr < SphereGridBoard.MaxCharacters ? _board.CurrentChr : 0;
                UpdateHoverTooltip(_lastText, chr);
            }
            _canvasEl.MarkDirtyRepaint();
        }

        /// <summary>For self-tests: clears any synthetic pointer hover.</summary>
        internal void ClearHoverForTest()
        {
            _pointerInside = false;
            _hoveredNode = -1;
            _hoverKey = null;
            if (_lastText != null)
            {
                int chr = _board.CurrentChr < SphereGridBoard.MaxCharacters ? _board.CurrentChr : 0;
                UpdateHoverTooltip(_lastText, chr);
            }
            else
            {
                HideHoverBox();
            }
            _canvasEl.MarkDirtyRepaint();
        }

        /// <summary>For EditMode and live self-tests: hovers a top-bar sphere stock chip by item id to show its tooltip.</summary>
        internal bool HoverStockChipForTest(int itemId)
        {
            if (itemId <= 0)
            {
                ClearStockHoverForTest();
                return false;
            }
            for (int i = 0; i < _stockChips.Length; i++)
            {
                if (_stockChips[i].ItemId == itemId)
                {
                    OnStockChipEnter(_stockChips[i]);
                    return true;
                }
            }
            for (int i = 0; i < _extraStockCount; i++)
            {
                if (_extraStockChips[i].ItemId == itemId)
                {
                    OnStockChipEnter(_extraStockChips[i]);
                    return true;
                }
            }
            ClearStockHoverForTest();
            return false;
        }

        /// <summary>For EditMode and live self-tests: hides the sphere stock chip hover tooltip.</summary>
        internal void ClearStockHoverForTest()
        {
            _hoveredStockChip = null;
            _hoveredStockItemId = 0;
            HideStockTooltip();
        }

        /// <summary>Count of currently visible non-basic sphere stock chips in the top bar.</summary>
        internal int ExtraStockCount => _extraStockCount;

        /// <summary>Returns the item id of the extra sphere stock chip at <paramref name="index"/>, or 0.</summary>
        internal int ExtraStockItemIdAt(int index) =>
            (uint)index < (uint)_extraStockCount ? _extraStockChips[index].ItemId : 0;

        /// <summary>Returns the displayed label text of the extra sphere stock chip at <paramref name="index"/>.</summary>
        internal string ExtraStockLabelAt(int index) =>
            (uint)index < (uint)_extraStockCount ? _extraStockChips[index].LabelText : "";

        internal SweepPlan? PreviewSweep => _previewSweep;
        internal MovePlan? PreviewMove => _previewMove;
        internal LockActivationPlan PreviewLock => _previewLock;
        internal int EmptyFillCount => _emptyFillCount;
        internal bool EmptyFillExpanded
        {
            get => _emptyFillExpanded;
            set
            {
                if (_emptyFillExpanded == value) return;
                _emptyFillExpanded = value;
                _previewStateKey = 0;
                if (_open && _lastText != null && _previewNode >= 0)
                {
                    int chr = _board.CurrentChr < SphereGridBoard.MaxCharacters ? _board.CurrentChr : 0;
                    UpdateRoutePreview(chr, _board.CursorNode, _lastText);
                }
            }
        }

        // Lane B515 test/self-test seams.
        internal bool StatsPanelOpen
        {
            get => _statsOpen;
            set { if (_statsOpen != value) { _statsOpen = value; ApplyStatsPanelVisibility(); } }
        }
        internal VisualElement? StatsTypeRowForTest(string name)
        {
            EnsureStatsRowsSeeded();
            for (int i = 0; i < _statsRows.Length; i++)
                if (_statsRows[i].TypeName == name) return _statsRows[i].Root;
            return null;
        }

        /// <summary>Seeds row names from an empty-board model so tests/self-tests can find rows before the first Pump.</summary>
        private void EnsureStatsRowsSeeded()
        {
            if (_statsModel != null) return;
            _statsModel = SphereGridStats.Compute(_board, 0);
            RefreshStatsPanelText(0);
        }
        internal bool StatsTypeExpandedForTest(string name)
        {
            for (int i = 0; i < _statsRows.Length; i++)
                if (_statsRows[i].TypeName == name) return _statsRows[i].Expanded;
            return false;
        }
        internal void ToggleStatsTypeForTest(string name) => ToggleStatsType(name);
        internal string StatsSummaryTextForTest => _statsSummary.text;
        internal string StatsHeaderTextForTest => _statsToggle.text;
        // Lane B569: the labels that name the keys, whether the keys are this screen's, and the G and T reads apart
        // from the rest (a test presses them on a view with no game snapshot behind it).
        internal string StatsButtonTextForTest => _btnStats.text;
        internal string AutoButtonTextForTest => _btnAuto.text;
        internal static bool StatsKeyFreeForTest => StatsKeyFree();
        internal static bool AutoKeyFreeForTest => AutoKeyFree();
        internal void RefreshKeyHintsForTest() => UpdateKeyHints(Time.frameCount);
        internal bool ReadLetterKeysForTest() => ReadLetterKeys();

        internal bool HandlePanelWheelForTest(float deltaY) => StepPanelWheel(deltaY);
        internal bool ClickCommandForTest() => RequestOpenCommandMenu();
        internal void SetStopBeforeSkipForTest(bool value)
        {
            _stopBeforeSkipToggle.SetValueWithoutNotify(value);
            ApplyStopBeforeSkip(value);
        }
        internal bool ClickActivateForTest()
        {
            if (!_open || _driver.Active || _previewNode < 0) return false;
            OnActivateButtonClicked();
            return _driver.Active;
        }
        internal bool ClickEmptyFillForTest(int slot)
        {
            if (!_open || _driver.Active || _previewNode < 0 || (uint)slot >= (uint)_emptyFillCount) return false;
            OnEmptyFillSphereClicked(slot);
            return _driver.Active;
        }
        internal bool ShowRegions
        {
            get => _showRegions;
            set
            {
                if (_showRegions == value) return;
                _showRegions = value;
                _btnRegions.EnableInClassList("sg-tool-btn-on", _showRegions);
                _canvasEl.MarkDirtyRepaint();
            }
        }

        /// <summary>Maps FFX's game zoom tier (0..3) to upgraded pixels-per-world-unit scale.</summary>
        internal static float ZoomTargetScale(int level)
        {
            switch (level)
            {
                case 0: return BaseScale;  // 2.40x — deep close-up with crisp icons & badges
                case 1: return 1.25f;      // Medium neighborhood view
                case 2: return 0.62f;      // Regional view with traversed paths & party positions
                case 3: return 0.26f;      // Full-grid strategic overview
                default: return BaseScale;
            }
        }

        internal void SyncLook()
        {
            bool classic = LiveLook.Classic;
            if (classic == _classic && _root.ClassListContains("sg-classic") == classic) return;
            _classic = classic;
            _root.EnableInClassList("sg-classic", classic);
            if (_open) _canvasEl.MarkDirtyRepaint();
        }

        /// <summary>
        /// Called from <see cref="PauseView.ReadOpenInput"/> on Escape: cancels an active automated Move/Sweep
        /// without forwarding Cancel into FFX's quit dialog. Returns true if consumed.
        /// </summary>
        internal bool HandleEscape()
        {
            if (!_open) return false;
            if (PreviewingFill) { CloseAutoFill(); return true; }
            if (!_driver.Active) return false;
            if (_driver.IsAutoFill) _driver.StopAutoFill(Time.realtimeSinceStartupAsDouble);
            else _driver.Cancel();
            ShowToast("Stopped", Time.realtimeSinceStartupAsDouble);
            return true;
        }

        private void OnBackClicked() => RequestBack(Time.realtimeSinceStartupAsDouble);

        private bool RequestBack(double now)
        {
            if (!_open || now < _backHoldUntil) return false;
            if (HandleEscape())
            {
                _backHoldUntil = now + BackHoldSeconds;
                return true;
            }
            if (BackTapForTest != null)
            {
                _backHoldUntil = now + BackHoldSeconds;
                BackTapForTest(PcMenuRouting.CancelScan, 2);
                return true;
            }
            _backRequested = true;
            return true;
        }

        /// <summary>
        /// Runs inside <c>GameHost.Update</c> BEFORE <see cref="GameInput.Poll"/> so Sphere Grid shortcuts (Square
        /// Move &amp; Sweep in Move mode, Numpad +/- zoom) are withheld on frame 0 without leaking to FFX or
        /// triggering <see cref="GameInput.LastPollHadRealKey"/> self-cancellation. G and T are read in
        /// <see cref="ReadLetterKeys"/> (lane B569), each only while the key is this screen's.
        /// </summary>
        internal void ReadPrePollShortcuts(Snapshot s, bool blocked)
        {
            if (!_open) return;
            RefreshKeyHints(); // lane B569: the labels that name G and T follow their key
            if (blocked || s == null || !s.SphereGrid.Open || FfxuKeys.TextFieldFocused()) return;

            var kb = FfxuKeys.ScreenKeyboard();
            if (kb != null)
            {
                if (kb.numpadPlusKey.wasPressedThisFrame)
                {
                    GameInput.WithholdUntilReleased(ScanNumpadPlus);
                    StepZoom(1.30f);
                }
                else if (kb.numpadMinusKey.wasPressedThisFrame)
                {
                    GameInput.WithholdUntilReleased(ScanNumpadMinus);
                    StepZoom(1f / 1.30f);
                }
            }

            if ((PreviewingFill || _driver.IsAutoFill) && GameInput.CancelPressedThisFrame())
            {
                GameInput.WithholdCancelPress();
                HandleEscape();
                return;
            }
            if (PreviewingFill)
            {
                // A click that only dismisses the preview is not "Start Auto-fill", even if confirm arrived with it.
                bool dismissing = DismissingPreviewClick() || _fillDismissFrame == Time.frameCount;
                if (dismissing)
                    GameInput.WithholdLeftMouse();
                if (ConfirmStartsAutoFill(true, GameInput.ConfirmPressedThisFrame(), dismissing))
                {
                    GameInput.WithholdConfirmPress();
                    ConfirmAutoFill();
                }
                else if (GameInput.ConfirmPressedThisFrame())
                    GameInput.WithholdConfirmPress();
                return;
            }
            if (ReadLetterKeys()) return;
            if (_driver.Active || _pickMuted || _mode != SphereGridMode.ChooseMoveTarget) return;
            if (_previewSweep == null || !_previewSweep.Reachable || !_previewSweep.CanAfford || _previewSweep.AllLights.Count == 0)
                return;

            bool squarePressed = false;
            int boundKbScan = GameInput.ControlOf(UserSettings.Current, ScanSquare, pad: false);
            if (boundKbScan == 0) boundKbScan = ScanSquare;
            if (kb != null)
            {
                Key boundKey = KeyOfScan(boundKbScan);
                if (boundKey != Key.None && kb[boundKey].wasPressedThisFrame)
                {
                    GameInput.WithholdUntilReleased(boundKbScan);
                    squarePressed = true;
                }
            }

            int boundPadBit = GameInput.ControlOf(UserSettings.Current, PadSquareBit, pad: true);
            if (boundPadBit == 0) boundPadBit = PadSquareBit;
            if (!squarePressed && IsPadBitPressedThisFrame(FfxuKeys.ScreenPad(), (ushort)boundPadBit))
            {
                GameInput.WithholdPadButtonUntilReleased((ushort)boundPadBit);
                squarePressed = true;
            }

            if (squarePressed && _driver.StartSweep(_previewSweep))
            {
                _startedShortcutFrame = Time.frameCount;
                _freePan = false;
                ShowToast($"Move & Sweep: {_previewSweep.AllLights.Count} {(_previewSweep.AllLights.Count == 1 ? "node" : "nodes")}", Time.realtimeSinceStartupAsDouble);
            }
        }

        internal void Pump(GameHost host, Snapshot s, bool blocked, double now)
        {
            if (!_open || !s.SphereGrid.Open || blocked)
            {
                _backRequested = false;
                if (_driver.Active) _driver.Cancel();
                // Lane B332: the grid is closed, gone or blocked, or the goal was stopped: the hold goes with the run
                SyncAutoInput(host);
                return;
            }

            if (_backRequested)
            {
                _backRequested = false;
                if (host != null && !host.Captured && !RoomMap.MapView.Active && !StateOverlay.FullOpen
                    && s.Save.Valid && !s.World.Battle && !s.World.MapLoading && !s.World.MapChange
                    && !s.World.SceneLoading && !SaveLoadView.MachineShowsScreen(s.Menus.SaveState)
                    && !s.Menus.EscMenu && (s.Menus.MainMask & (0x3000u | CutsceneSkip.NameEntryMask)) == 0
                    && now >= _backHoldUntil)
                {
                    if (HandleEscape())
                    {
                        _backHoldUntil = now + BackHoldSeconds;
                    }
                    else if (host.TapUpdatesIfIdle(PcMenuRouting.CancelScan, 2))
                    {
                        _backHoldUntil = now + BackHoldSeconds;
                    }
                }
            }

            // Smooth 60-160 FPS camera/zoom ease, world-space label tracking, hover tooltip & animations every frame!
            StepCameraAndVisuals(now);

            // Cache zero-alloc delegates bound to this GameHost.
            if (!ReferenceEquals(_scanBusyHost, host))
            {
                _scanBusyHost = host;
                _tapUpdatesDel = host.TapUpdates;
                _tapQuietDel = host.TapUpdates;
                _scanBusyDel = host.IsScanTapBusy;
            }

            // Tick B29 input-tapping driver (real keyboard/pad input yields control to the player;
            // ignore the triggering shortcut frame itself).
            bool triggeredThisFrame = _startedShortcutFrame == Time.frameCount;
            bool playerActed = !triggeredThisFrame
                && (GameInput.LastPollHadRealKey || GameInput.LastPollHadRealPadButton || GameInput.LastPollHadRealStick);
            bool wasActive = _driver.Active;
            _driver.Tick(_board, _panel, blocked, playerActed, now, _tapUpdatesDel!, _scanBusyDel, _tapQuietDel);
            // Lane B332: FFXU's own taps go on while the window is unfocused. The view holds the host's auto-input from the
            // tick a goal (a sweep, a move, a use, a character switch, a panel row) starts to the tick it ends, is cancelled
            // or gives up, so the game is never left told active with nobody sending input.
            SyncAutoInput(host);
            if (wasActive && !_driver.Active)
            {
                if (!string.IsNullOrEmpty(_driver.LastNotice)) ShowToast(_driver.LastNotice, now);
                NoteGoalEnded(_driver.LastNoticeIsError, _mode, _board.CursorNode);
            }
            else if (!wasActive && _driver.Active)
            {
                _pickMuted = false;
            }
            RenderSweepBannerAndToast(now);
        }

        private void StepCameraAndVisuals(double now)
        {
            if (!_viewValid) return;

            bool moved = false;
            float dt = Mathf.Min(Time.unscaledDeltaTime, 0.1f);
            float k = 1f - Mathf.Exp(-dt / EaseTime);

            if (!_dragging)
            {
                Vector2 nextCenter = Vector2.Lerp(_center, _targetCenter, k);
                if ((nextCenter - _center).sqrMagnitude > 1e-4f)
                {
                    _center = nextCenter;
                    moved = true;
                }
                else if ((_targetCenter - _center).sqrMagnitude > 0f)
                {
                    _center = _targetCenter;
                    moved = true;
                }
            }

            float nextScale = Mathf.Lerp(_scale, _targetScale, k);
            if (Mathf.Abs(nextScale - _scale) > 1e-4f)
            {
                _scale = nextScale;
                moved = true;
            }
            else if (Mathf.Abs(_targetScale - _scale) > 0f)
            {
                _scale = _targetScale;
                moved = true;
            }

            bool wantVanillaBg = SphereGridBackgroundRules.Active();
            bool vanillaUpdated = false;
            if (wantVanillaBg)
                vanillaUpdated = _canvas.PollVanillaReady(true, _board.TexSet);
            else if (_lastVanillaBg)
            {
                _canvas.VanillaBackdrop.Release();
                vanillaUpdated = true;
            }
            _lastVanillaBg = wantVanillaBg;

            Rect area = _canvasEl.contentRect;
            bool resized = area.width > 1f && area.height > 1f
                && (Mathf.Abs(area.width - _lastCanvasSize.x) > 0.5f || Mathf.Abs(area.height - _lastCanvasSize.y) > 0.5f);
            if (resized)
            {
                _lastCanvasSize = area.size;
                _hasVisualHash = false;
            }
            SyncFooterReserve(area);
            bool dockMoved = SyncDockLayout(area);
            SyncFooterMaxWidth(area.width);
            RenderToolbar();
            if (_lastText != null)
            {
                int activeChr = _board.CurrentChr < SphereGridBoard.MaxCharacters ? _board.CurrentChr : 0;
                if (moved || _dragging || dockMoved || resized)
                    UpdateWorldLabels(_lastText, activeChr);
                UpdateHoverTooltip(_lastText, activeChr);
            }

            bool animated = moved || _dragging || resized || vanillaUpdated || wantVanillaBg
                || _previewRouteLinks != null || _driver.Active
                || _mode == SphereGridMode.ChooseMoveTarget || _mode == SphereGridMode.ItemTarget
                || _mode == SphereGridMode.Moving || _mode == SphereGridMode.Warping
                || _board.TargetPulse || _inspectedNode >= 0;
            if (animated)
                _canvasEl.MarkDirtyRepaint();
        }

        private static Key KeyOfScan(int scan)
        {
            if (_scanToKey == null)
            {
                var map = new Key[256];
                foreach (Key k in Enum.GetValues(typeof(Key)))
                {
                    if (k == Key.None) continue;
                    int? sc = ScanCode.Of(k);
                    if (sc.HasValue && (uint)sc.Value < 256 && map[sc.Value] == Key.None)
                        map[sc.Value] = k;
                }
                _scanToKey = map;
            }
            return (uint)scan < 256 ? _scanToKey[scan] : Key.None;
        }

        private static bool IsPadBitPressedThisFrame(Gamepad? pad, ushort bit)
        {
            if (pad == null) return false;
            switch (bit)
            {
                case 0x4000: return pad.buttonWest.wasPressedThisFrame;
                case 0x8000: return pad.buttonNorth.wasPressedThisFrame;
                case 0x1000: return pad.buttonSouth.wasPressedThisFrame;
                case 0x2000: return pad.buttonEast.wasPressedThisFrame;
                case 0x0100: return pad.leftShoulder.wasPressedThisFrame;
                case 0x0200: return pad.rightShoulder.wasPressedThisFrame;
                default: return false;
            }
        }

        internal void Render(Snapshot s, UiText text, bool open)
        {
            if (!_cost) { RenderInner(s, text, open); return; }
            long start = System.Diagnostics.Stopwatch.GetTimestamp();
            RenderInner(s, text, open);
            _costTicks += System.Diagnostics.Stopwatch.GetTimestamp() - start;
            if (++_costFrames < 300) return;
            _costMs = _costTicks * 1000.0 / (System.Diagnostics.Stopwatch.Frequency * _costFrames);
            Debug.Log($"ffx sphere grid: render+draw cost mean {_costMs:F3} ms over {_costFrames} frames");
            _costTicks = 0;
            _costFrames = 0;
        }

        private void RenderInner(Snapshot s, UiText text, bool open)
        {
            var g = s.SphereGrid;
            bool show = open && g.Open;
            _open = show;
            Ui.Show(_root, show);
            if (!show)
            {
                CloseAutoFill();
                _backRequested = false;
                if (_viewValid)
                {
                    _viewValid = false;
                    _freePan = false;
                    _dragging = false;
                    _pointerDown = false;
                    _pointerInside = false;
                    _hoveredNode = -1;
                    _inspectedNode = -1;
                    _previewNode = -1;
                    _previewMove = null;
                    _previewSweep = null;
                    _previewLock = default;
                    _previewRouteLinks = null;
                    _emptyFillCount = 0;
                    _emptyFillExpanded = false;
                    _hasPanelKey = false;
                    _hasTopBarKey = false;
                    _chrNamesLoaded = false;
                    _sphereAffixLoaded = false;
                    _sphereLabelCache.Clear();
                    _sphereCommonPrefix = "";
                    _sphereCommonSuffix = "";
                    _extraStockCount = 0;
                    for (int i = 0; i < _extraStockChips.Length; i++)
                    {
                        _extraStockChips[i].Clear();
                        Ui.Show(_extraStockChips[i].Root, false);
                    }
                    _hoveredStockChip = null;
                    _hoveredStockItemId = 0;
                    _stockTooltipLastItemId = 0;
                    _stockTooltipLastCount = int.MinValue;
                    _stockTooltipLastName = "";
                    _stockTooltipHasColor = false;
                    HideStockTooltip();
                    _helpShownLength = -1;
                    _footerMember = _footerKind = _footerCursor = _footerMode = _footerActMask = int.MinValue;
                    _footerLang = "";
                    _hoverKey = null;
                    HideHoverBox();
                    _lastGameZoom = -1;
                    _lastGameCursor = -1;
                    _lastGameMember = -1;
                    _lastZoomPct = -1;
                    _lastToolbarFlags = -1;
                    _lastMaxHeightArea = -1f;
                    _lastFooterMaxAreaW = -1f;
                    _lastInspMaxW = -1f;
                    _lastDockTop = -1f;
                    _lastHudBottom = -1f;
                    // B540 review: the close path above hides _root, so the footer's GeometryChangedEvent
                    // never fires to lower the reserve; without this the raised bottom from a tall footer
                    // would survive into the next open until the footer re-lays out (a one-open dock lift).
                    _lastDockMinHeight = -1f;
                    _hudColumn.style.bottom = StyleKeyword.Null;
                    _dockArea.style.minHeight = StyleKeyword.Null;
                    _lastCanvasSize = Vector2.zero;
                    _hasVisualHash = false;
                    _lastMode = SphereGridMode.Closed;
                    _driver.Reset();
                    _input.Release(); // lane B332: the grid closed under a running goal
                    if (_lastVanillaBg)
                    {
                        _canvas.VanillaBackdrop.Release();
                        _lastVanillaBg = false;
                    }
                    Ui.Show(_panelBox, false);
                    Ui.Show(_inspectorBox, false);
                    HideHoverBox();
                    Ui.Show(_sweepBanner, false);
                    Ui.Show(_toastHost, false);
                }
                return;
            }

            _lastSnapshot = s;
            _lastText = text;
            SyncLook();

            var game = text.Game;
            int panelBytes = game == null ? 0 : game.SphereGridPanel(_panelRecord);
            bool panelRead = panelBytes >= SphereGridPanel.Bytes && _panel.Parse(_panelRecord, panelBytes) && _panel.Open;
            if (!panelRead)
            {
                _panel.Close();
                Ui.Show(_panelBox, false);
                SyncInspectorMaxWidth();
            }

            int boardBytes = game == null ? 0 : game.SphereGridBoard(_boardRecord);
            bool boardParsed = boardBytes >= SphereGridBoard.Bytes && _board.Parse(_boardRecord, boardBytes);
            if (boardParsed && !_board.Open)
            {
                // Native FXSB already observed grid close while Snapshot is 1 frame behind: avoid flashing fallback.
                return;
            }
            if (!boardParsed)
            {
                PopulateBoardFallbackFromSnapshot(s, panelRead);
            }

            SphereGridMode prevMode = _lastMode;
            _mode = _board.ClassifyMode(panelRead ? _panel : null);
            _lastMode = _mode;
            int activeChr = _board.CurrentChr < SphereGridBoard.MaxCharacters ? _board.CurrentChr : (int)g.Current;
            int cursorNode = _board.CursorNode < _board.NodeCount ? _board.CursorNode : (int)g.Cursor;

            // Clear stale clicked node upon entering ChooseMoveTarget so keyboard/pad Move always previews cursorNode.
            if (_mode == SphereGridMode.ChooseMoveTarget && prevMode != SphereGridMode.ChooseMoveTarget)
                _inspectedNode = -1;

            // Cache character names once per open (or language change) — 0 B/frame in steady state!
            string lang = text.Language ?? "";
            if (!_chrNamesLoaded || _chrNamesLang != lang)
            {
                _chrNamesLoaded = true;
                _chrNamesLang = lang;
                for (int c = 0; c < SphereGridBoard.MaxCharacters; c++)
                {
                    string nm = text.Member(s, c);
                    _chrNames[c] = !string.IsNullOrEmpty(nm) && nm[0] != '#' ? nm : DefaultChrNames[c];
                }
            }

            // Sync camera targets with game zoom/cursor changes while preserving mouse drag & scroll zoom.
            int gameZoom = panelRead ? _panel.Zoom : _board.Zoom;
            if (!_viewValid)
            {
                _lastGameZoom = gameZoom;
                _lastGameCursor = cursorNode;
                _lastGameMember = activeChr;
                _targetScale = _scale = ZoomTargetScale(gameZoom);
                _targetCenter = _center = cursorNode >= 0 && cursorNode < _board.NodeCount
                    ? new Vector2(_board.Nodes[cursorNode].X, _board.Nodes[cursorNode].Y)
                    : Vector2.zero;
                _freePan = false;
                _viewValid = true;
            }
            else
            {
                if (gameZoom != _lastGameZoom)
                {
                    _lastGameZoom = gameZoom;
                    _targetScale = ZoomTargetScale(gameZoom);
                }
                NoteCursor(_mode, cursorNode);
                if (cursorNode != _lastGameCursor || activeChr != _lastGameMember)
                {
                    bool memberSwitched = activeChr != _lastGameMember;
                    _lastGameCursor = cursorNode;
                    _lastGameMember = activeChr;
                    if (!_dragging) _freePan = false;
                    if (memberSwitched || _mode == SphereGridMode.ChooseMoveTarget) _inspectedNode = -1;
                }
                if (!_freePan && cursorNode >= 0 && cursorNode < _board.NodeCount)
                {
                    _targetCenter = new Vector2(_board.Nodes[cursorNode].X, _board.Nodes[cursorNode].Y);
                }
            }

            // Compute / reuse character regions when Regions overlay is on.
            if (_showRegions)
                SphereGridRegions.GetOrCompute(_board, ref _regions);

            // Bound panel & inspector position + height dynamically below _topBar (handles 2-row wrap at 1024x768 / UiScale 1.3).
            Rect contentArea = _canvasEl.contentRect;
            SyncDockLayout(contentArea);
            SyncFooterMaxWidth(contentArea.width);

            // Update route & sweep preview (for clicked node OR active ChooseMoveTarget cursor).
            UpdateRoutePreview(activeChr, cursorNode, text);

            // Update HUD elements (change-keyed, zero per-frame string churn).
            RenderTopBar(activeChr);
            RenderStats(s, activeChr);
            if (panelRead) RenderPanel(text);
            RenderFooter(s, text, activeChr, cursorNode, panelRead);
            RenderToolbar();
            RenderStatsPanel(activeChr);
            RenderSweepBannerAndToast(Time.realtimeSinceStartupAsDouble);

            // Only update world-space labels and repaint canvas when visible board/UI state actually changed
            // (and never latch visual hash before UI Toolkit finishes frame-0 layout of _canvasEl).
            Rect canvasArea = _canvasEl.contentRect;
            bool layoutReady = canvasArea.width > 1f && canvasArea.height > 1f;
            ulong visualHash = ComputeVisualHash(activeChr, cursorNode);
            if (!layoutReady || !_hasVisualHash || visualHash != _lastVisualHash)
            {
                if (layoutReady)
                {
                    _lastCanvasSize = canvasArea.size;
                    _hasVisualHash = true;
                    _lastVisualHash = visualHash;
                    UpdateWorldLabels(text, activeChr);
                    UpdateHoverTooltip(text, activeChr);
                }
                _canvasEl.MarkDirtyRepaint();
            }
        }

        private bool SyncDockLayout(Rect area) => SyncDockLayout(area, _dockArea.worldBound.y);

        // Lane B540: the dock's bottom follows the footer's measured height, so nothing docked at the bottom of the
        // dock (the Grid Stats panel) ever overlaps the node info strip under it. The stylesheet's 114 px reserve
        // fits a short footer; a taller one (long names, seven "Unlocked by" chips, a hint line wrapped over more
        // lines on a narrow window) raises the dock by the difference.
        private const float HudTopMargin = 14f;
        private const float HudBottomReserve = 114f;
        private const float FooterBottomMargin = 14f;
        private const float FooterDockGap = 8f;
        private const float DockTopMargin = 10f;
        private const float DockMinHeight = 160f;

        /// <summary>Raises the HUD column's bottom to the footer's measured top (less a gap) when the footer is
        /// taller than the stylesheet's reserve, and keeps the dock's minimum height inside what the column has.</summary>
        private void SyncFooterReserve() => SyncFooterReserve(_canvasEl.contentRect);

        private void SyncFooterReserve(Rect area)
        {
            float footerH = _footerLeft.layout.height;
            if (float.IsNaN(footerH) || footerH <= 1f || area.height <= 100f) return;
            float bottom = Mathf.Max(HudBottomReserve, footerH + FooterBottomMargin + FooterDockGap);
            float topBarH = _topBar.layout.height;
            if (float.IsNaN(topBarH) || topBarH < 0f) topBarH = 0f;
            // B540 review: the column height is area - top margin - bottom. The dock (flex-grow) plus the
            // topbar must fit it; if the footer is taller than the window, a positive min-height would push
            // the dock past the column bottom and into the footer again. Clamp to what actually remains.
            float columnH = area.height - HudTopMargin - bottom;
            float dockMin = Mathf.Clamp(columnH - topBarH - DockTopMargin, 0f, DockMinHeight);
            if (_lastHudBottom < 0f || Mathf.Abs(bottom - _lastHudBottom) > 0.5f)
            {
                _lastHudBottom = bottom;
                _hudColumn.style.bottom = bottom;
            }
            if (_lastDockMinHeight < 0f || Mathf.Abs(dockMin - _lastDockMinHeight) > 0.5f)
            {
                _lastDockMinHeight = dockMin;
                _dockArea.style.minHeight = dockMin;
            }
        }

        private void SyncFooterMaxWidth(float areaWidth)
        {
            if (areaWidth <= 100f || Mathf.Abs(areaWidth - _lastFooterMaxAreaW) <= 1f) return;
            _lastFooterMaxAreaW = areaWidth;
            // Reserve room for the bottom-right zoom toolbar (its measured width + 18px margins + a gap) while letting
            // the footer expand rightwards up to the cap at every aspect ratio and Interface scale.
            float footerMaxW = Mathf.Clamp(areaWidth - ToolbarReserve(), 220f, Mathf.Max(220f, areaWidth - 36f));
            _footerLeft.style.maxWidth = footerMaxW;
            _footerChipRow.SetBoxMaxWidth(footerMaxW);

            float hoverMaxW = Mathf.Max(220f, areaWidth - 24f);
            _hoverBox.style.maxWidth = hoverMaxW;
            _hoverChipRow.SetBoxMaxWidth(hoverMaxW);

            SyncInspectorMaxWidth(areaWidth);
        }

        // Width the bottom-right toolbar takes from the bottom row: its measured width (any buttons a later change
        // adds count too), its 18px right margin, the footer's 18px left margin and an 8px gap.
        private float ToolbarReserve()
        {
            float tw = _toolbar.layout.width;
            if (float.IsNaN(tw) || tw < 1f) tw = 400f;
            return tw + 18f + 18f + 8f;
        }

        private const float InspectorMaxWidthCap = 620f;

        private void SyncInspectorMaxWidth(float areaWidth = -1f)
        {
            if (areaWidth <= 100f)
                areaWidth = _lastFooterMaxAreaW > 100f ? _lastFooterMaxAreaW : _canvasEl.contentRect.width;
            if (areaWidth <= 100f) return;

            float dockW = Mathf.Max(220f, areaWidth - 36f);
            bool panelWide = _panelBox.style.display != DisplayStyle.None && _panelBox.ClassListContains("sg-panel-wide");
            float rightReserve = panelWide
                ? Mathf.Min(460f, dockW * 0.52f) + 16f
                : 356f;
            float avail = Mathf.Max(220f, dockW - rightReserve);
            float inspMaxW = Mathf.Min(InspectorMaxWidthCap, Mathf.Clamp(avail, Mathf.Min(300f, avail), dockW));
            if (Mathf.Abs(inspMaxW - _lastInspMaxW) <= 0.5f) return;
            _lastInspMaxW = inspMaxW;
            _inspectorBox.style.maxWidth = inspMaxW;
            _inspChipRow.SetBoxMaxWidth(inspMaxW);
            _inspActionsRow.SetBoxMaxWidth(inspMaxW);
        }

        private bool SyncDockLayout(Rect area, float dockWorldY)
        {
            if (area.height <= 100f || float.IsNaN(dockWorldY) || dockWorldY <= 1f) return false;
            float dockTop = Mathf.Round(dockWorldY);
            if (Mathf.Abs(dockTop - _lastDockTop) <= 1f && Mathf.Abs(area.height - _lastMaxHeightArea) <= 2f)
                return false;

            _lastDockTop = dockTop;
            _lastMaxHeightArea = area.height;
            return true;
        }

        private ulong ComputeVisualHash(int activeChr, int cursorNode)
        {
            ulong h = 14695981039346656037UL;
            h = Mix(h, _board.GeometryVersion);
            h = Mix(h, (ulong)activeChr);
            h = Mix(h, (ulong)cursorNode);
            h = Mix(h, (ulong)_mode);
            h = Mix(h, _showRegions ? 1UL : 0UL);
            h = Mix(h, _classic ? 1UL : 0UL);
            h = Mix(h, _previewStateKey);
            h = Mix(h, (ulong)(_hoveredNode + 1));
            h = Mix(h, (ulong)(_inspectedNode + 1));
            h = Mix(h, _board.TargetPulse ? 1UL : 0UL);
            h = Mix(h, _driver.Active ? 1UL : 0UL);
            h = Mix(h, _board.JoinedMask);
            for (int c = 0; c < SphereGridBoard.MaxCharacters; c++)
            {
                var ch = _board.Characters[c];
                h = Mix(h, ch.Node);
                h = Mix(h, ch.SlvAvail);
                if (!float.IsNaN(ch.WorldX) && !float.IsInfinity(ch.WorldX)
                    && !float.IsNaN(ch.WorldY) && !float.IsInfinity(ch.WorldY))
                {
                    h = Mix(h, (uint)Mathf.RoundToInt(ch.WorldX * 4f));
                    h = Mix(h, (uint)Mathf.RoundToInt(ch.WorldY * 4f));
                }
            }
            for (int i = 0; i < _board.NodeCount; i++)
            {
                var n = _board.Nodes[i];
                h = Mix(h, ((ulong)n.Kind << 16) | ((ulong)n.ActMask << 8) | n.MoveCost);
            }
            for (int j = 0; j < _board.LinkCount; j++)
            {
                var l = _board.Links[j];
                h = Mix(h, ((ulong)l.Travelled << 8) | l.Flags);
            }
            return h;
        }

        private void PopulateBoardFallbackFromSnapshot(Snapshot s, bool panelRead)
        {
            var g = s.SphereGrid;
            if (_board.Open && _board.Update == s.Update && _board.NodeCount == g.Nodes.Count) return;
            _board.ResetSynthetic(gridKind: 1);
            _board.Update = s.Update;
            _board.CurrentChr = g.Current;
            _board.CursorNode = g.Cursor;
            _board.JoinedMask = (byte)(1 << Math.Min((int)g.Current, 6));
            for (int i = 0; i < g.Nodes.Count && i < SphereGridBoard.MaxNodes; i++)
            {
                var n = g.Nodes[i];
                _board.AddNode(n.X, n.Y, n.Kind, actMask: (byte)(n.Flags >> 8));
            }
            for (int j = 0; j < g.Links.Count && j < SphereGridBoard.MaxLinks; j++)
            {
                var l = g.Links[j];
                _board.AddLink(l.A, l.B);
            }
            if (g.Current < SphereGridBoard.MaxCharacters)
            {
                int slv = g.Current < s.Save.Members.Count ? s.Save.Members[g.Current].SphereLevels : 0;
                ushort chrNode = panelRead ? _panel.ChrNode : g.Cursor;
                _board.SetCharacter(g.Current, chrNode, (byte)slv);
            }
            _board.RebuildAdjacencyIfNeeded();
        }

        /// <summary>True while the move-target screen's live card is held off after a goal that gave up (lane B417).</summary>
        internal bool PickMuted => _pickMuted;

        /// <summary>
        /// Lane B417: a goal just ended. A goal that ended with an error while the game is still on the move-target
        /// screen leaves a pick the player never made (the node the cursor rests on): its card is held off. The end of
        /// every goal is logged with where it left the game.
        /// </summary>
        internal void NoteGoalEnded(bool error, SphereGridMode mode, int cursorNode)
        {
            Debug.Log($"ffx sphere grid: goal ended error={error} notice='{_driver.LastNotice}' mode={mode} cursor=#{cursorNode}");
            if (!error || mode != SphereGridMode.ChooseMoveTarget || cursorNode < 0)
            {
                _pickMuted = false;
                return;
            }
            if (!_pickMuted) Debug.Log("ffx sphere grid: the move card stays off until the cursor moves (the goal gave up on the move-target screen)");
            _pickMuted = true;
            _pickMutedNode = cursorNode;
        }

        /// <summary>
        /// Lane B417: the game's cursor and screen, each frame: once the cursor leaves the node the failed goal left it
        /// on, or the game leaves the move-target screen, what is under the cursor is the player's own pick again.
        /// </summary>
        internal void NoteCursor(SphereGridMode mode, int cursorNode)
        {
            if (_pickMuted && (cursorNode != _pickMutedNode || mode != SphereGridMode.ChooseMoveTarget)) _pickMuted = false;
        }

        private void UpdateRoutePreview(int activeChr, int cursorNode, UiText text)
        {
            if (PreviewingFill)
            {
                if (!CanPlanFill || _fillMode != _mode || activeChr != _fillChr) CloseAutoFill();
                else { PollAutoFill(text); return; }
            }
            // Target node to preview: explicitly clicked node takes priority; otherwise live preview in ChooseMoveTarget!
            int target = _inspectedNode;
            bool fromMoveMode = false;
            if (target < 0 && _mode == SphereGridMode.ChooseMoveTarget && !_pickMuted
                && cursorNode >= 0 && cursorNode < _board.NodeCount)
            {
                target = cursorNode;
                fromMoveMode = true;
            }

            // Hide inspector cleanly during Quit confirmation, ItemTarget selection, or active Move/Sweep banner so nothing overlaps.
            if (_mode == SphereGridMode.QuitConfirm || _mode == SphereGridMode.ItemTarget || DriverBusyForUi)
            {
                _previewStateKey = 0;
                Ui.Show(_inspectorBox, false);
                return;
            }
            if (target < 0 || target >= _board.NodeCount || !_board.Nodes[target].Valid)
            {
                if (_previewNode != -1)
                {
                    _previewNode = -1;
                    _previewMove = null;
                    _previewSweep = null;
                    _previewLock = default;
                    _previewRouteLinks = null;
                    _previewCanActivateNow = false;
                    _emptyFillCount = 0;
                    _emptyFillExpanded = false;
                    Ui.Show(_inspectorBox, false);
                }
                return;
            }

            // Collapse the empty-node fill section whenever selecting a different node.
            if (target != _previewNode)
                _emptyFillExpanded = false;

            // Recompute preview only when target, character, position, S.Lv, node kind/act, or sphere counts change.
            bool stopBeforeSkip = StopBeforeSkipSetting();
            ulong key = ComputePreviewKey(activeChr, target, fromMoveMode, stopBeforeSkip);
            if (target == _previewNode && activeChr == _previewChr && key == _previewStateKey)
                return;

            _previewNode = target;
            _previewChr = activeChr;
            _previewStateKey = key;

            _previewMove = SphereGridPlanner.PlanMove(_board, activeChr, target);
            _previewSweep = SphereGridPlanner.PlanSweep(_board, activeChr, target,
                standOnTarget: true, leaveDark: true, stopBeforeSkipped: stopBeforeSkip);
            _previewCanActivateNow = SphereGridPlanner.TryPlanActivateNow(_board, activeChr, target, out _previewActivateItem);
            _previewLock = SphereGridPlanner.EvaluateLockActivation(_board, activeChr, target);

            // Choose best route links to visualize on canvas:
            // When halted before a skipped node with lights before the halt, draw the halted route and its affordability;
            // otherwise show exact Move route, or unbounded route when unaffordable for S.Lv only.
            if (_previewSweep.HaltedBeforeSkip && _previewSweep.AllLights.Count > 0)
            {
                _previewRouteLinks = _previewSweep.RouteLinks.Length > 0 ? _previewSweep.RouteLinks : null;
                _previewAffordable = _previewSweep.CanAfford;
            }
            else if (_previewMove.Reachable && _previewMove.PathLinks.Length > 0)
            {
                _previewRouteLinks = _previewMove.PathLinks;
                _previewAffordable = true;
            }
            else if (!_previewMove.Reachable && _previewMove.RequiredSlv > 0 && _previewMove.BlockingLockNode < 0)
            {
                var unb = SphereGridPlanner.PlanMove(_board, activeChr, target, slvOverride: 999);
                _previewRouteLinks = unb.Reachable ? unb.PathLinks : null;
                _previewAffordable = false;
            }
            else
            {
                _previewRouteLinks = null;
                _previewAffordable = false;
            }

            PopulateInspectorCard(activeChr, target, fromMoveMode, text);
        }

        private static bool _stopBeforeSkipCliParsed;
        private static bool? _stopBeforeSkipCliOverride;
        private static bool? _stopBeforeSkipTestCliOverride;
        private static bool _stopBeforeSkipUserToggled;

        internal static void SetStopBeforeSkipCliForTest(bool? value)
        {
            _stopBeforeSkipTestCliOverride = value;
            _stopBeforeSkipUserToggled = false;
        }

        internal static void ResetStopBeforeSkipForTest()
        {
            _stopBeforeSkipTestCliOverride = null;
            _stopBeforeSkipUserToggled = false;
        }

        private static bool? StopBeforeSkipCliOverride()
        {
            if (_stopBeforeSkipTestCliOverride.HasValue)
                return _stopBeforeSkipTestCliOverride;
            if (!_stopBeforeSkipCliParsed)
            {
                _stopBeforeSkipCliOverride = SphereGridBackgroundRules.Parse(GameSettings.Arg("sphere-grid-stop-before-skip"));
                _stopBeforeSkipCliParsed = true;
            }
            return _stopBeforeSkipCliOverride;
        }

        private static bool StopBeforeSkipSetting()
        {
            if (!_stopBeforeSkipUserToggled && StopBeforeSkipCliOverride() is bool cli)
                return cli;
            return UserSettings.Current.SphereGridStopBeforeSkip;
        }

        private ulong ComputePreviewKey(int chr, int target, bool fromMoveMode, bool stopBeforeSkip)
        {
            ulong h = 14695981039346656037UL;
            h = Mix(h, (ulong)chr);
            h = Mix(h, (ulong)target);
            h = Mix(h, fromMoveMode ? 1UL : 0UL);
            h = Mix(h, stopBeforeSkip ? 1UL : 0UL);
            h = Mix(h, _emptyFillExpanded ? 1UL : 0UL);
            h = Mix(h, (ulong)_mode);
            h = Mix(h, DriverBusyForUi ? 1UL : 0UL);
            h = Mix(h, _board.GeometryVersion);
            if ((uint)chr < SphereGridBoard.MaxCharacters)
            {
                h = Mix(h, _board.Characters[chr].Node);
                h = Mix(h, _board.Characters[chr].SlvAvail);
            }
            if ((uint)target < (uint)_board.NodeCount)
            {
                h = Mix(h, _board.Nodes[target].Kind);
                h = Mix(h, _board.Nodes[target].ActMask);
                h = Mix(h, _board.Nodes[target].MoveCost);
            }
            for (int i = 0; i < _board.SphereCount; i++)
                h = Mix(h, ((ulong)_board.Spheres[i].ItemId << 8) | _board.Spheres[i].Count);
            h = Mix(h, (ulong)ButtonGlyphs.Version);
            return h;
        }

        private void PopulateInspectorCard(int chr, int target, bool fromMoveMode, UiText text)
        {
            var node = _board.Nodes[target];
            bool hasKind = _board.TryGetKind(node.Kind, out var kind);
            byte glyph = hasKind ? kind.Glyph : (byte)0x01;
            _inspSwatch.style.backgroundColor = SphereGridIconAtlas.GlyphColor(glyph);

            string nodeName = NodeDisplayName(text, node.Kind, hasKind, kind);
            Ui.Text(_inspTitle, nodeName);

            // Subtitle: lock/empty note, or intact unlocked-character chips (never splitting names mid-word).
            if (hasKind && kind.IsLock)
            {
                _sb.Clear();
                _sb.Append("Lv.").Append(kind.LockLevel).Append(" Lock  ·  Skipped automatically by Move & Sweep");
                Ui.Text(_inspSub, _sb.ToString());
                Ui.Show(_inspSub, true);
                Ui.Show(_inspUnlockedWrap, false);
            }
            else if (hasKind && kind.IsEmpty)
            {
                Ui.Text(_inspSub, "Empty socket node");
                Ui.Show(_inspSub, true);
                Ui.Show(_inspUnlockedWrap, false);
            }
            else
            {
                Ui.Show(_inspSub, false);
                PopulateUnlockedRow(_inspUnlockedWrap, _inspUnlockedLabel, null, _inspUnlockChips, _inspChipRow, target, chr);
            }

            int slvHave = (uint)chr < SphereGridBoard.MaxCharacters ? _board.Characters[chr].SlvAvail : 0;
            bool standingHere = _previewMove != null && _previewMove.Already;

            // Cost line
            bool costWarn = false;
            if (standingHere)
            {
                Ui.Text(_inspCost, $"{_chrNames[chr]} is standing on this node");
            }
            else if (_previewMove != null && _previewMove.Reachable)
            {
                int moveSteps = _previewMove.Path.Length - 1;
                Ui.Text(_inspCost, $"Move Cost: {_previewMove.SlvCost} S.Lv  (have {slvHave})  ·  {moveSteps} {(moveSteps == 1 ? "step" : "steps")}");
            }
            else if (_previewMove != null)
            {
                costWarn = true;
                if (_previewMove.BlockingLockNode >= 0)
                    Ui.Text(_inspCost, $"Blocked by Lv.{_previewMove.BlockingLockLevel} Lock");
                else if (_previewMove.RequiredSlv > 0)
                    Ui.Text(_inspCost, $"Needs {_previewMove.RequiredSlv} S.Lv  (have {slvHave})");
                else
                    Ui.Text(_inspCost, string.IsNullOrEmpty(_previewMove.Refusal) ? "Unreachable" : _previewMove.Refusal);
            }
            _inspCost.EnableInClassList("sg-insp-cost-warn", costWarn);

            // Sweep preview breakdown (grouped by stat type with summed values — never "+N more")
            int sweepLights = _previewSweep != null ? _previewSweep.AllLights.Count : 0;
            int sweepSkipped = _previewSweep != null ? _previewSweep.SkippedDark.Count : 0;
            bool haltedBeforeSkip = _previewSweep != null && _previewSweep.HaltedBeforeSkip;
            bool canSweep = _previewSweep != null && _previewSweep.Reachable && _previewSweep.CanAfford && sweepLights > 0;
            bool canMove = _previewMove != null && _previewMove.Reachable && !standingHere;

            if (sweepLights > 0 && _previewSweep != null)
            {
                _sb.Clear();
                if (_previewSweep.CanAfford)
                {
                    _sb.Append("Sweep unlocks ").Append(sweepLights).Append(sweepLights == 1 ? " basic node" : " basic nodes")
                        .Append(" (").Append(_previewSweep.TotalSlv).Append(" S.Lv");
                    if (haltedBeforeSkip) _sb.Append(" · stops before skipped node");
                    _sb.Append("): ");
                }
                else
                {
                    _sb.Append("Sweep needs ").Append(_previewSweep.TotalSlv).Append(" S.Lv (have ").Append(slvHave)
                        .Append(") for ").Append(sweepLights).Append(sweepLights == 1 ? " node" : " nodes");
                    if (haltedBeforeSkip) _sb.Append(" (stops before skipped node)");
                    _sb.Append(": ");
                }

                string grouped = SphereGridPlanner.FormatSweepSummary(_board, _previewSweep.AllLights,
                    (k, bk) => NodeDisplayName(text, k, true, bk));
                _sb.Append(grouped);
                if (sweepSkipped > 0 && !haltedBeforeSkip)
                    _sb.Append("  (").Append(sweepSkipped).Append(" skipped: short spheres)");
                Ui.Text(_inspSweepDetail, _sb.ToString());
                Ui.Show(_inspSweepDetail, true);
            }
            else if (haltedBeforeSkip && _previewSweep != null)
            {
                Ui.Text(_inspSweepDetail, "Sweep stops before a skipped node (short of spheres).");
                Ui.Show(_inspSweepDetail, true);
            }
            else if (sweepSkipped > 0 && _previewSweep != null)
            {
                Ui.Text(_inspSweepDetail, $"{sweepSkipped} basic {(sweepSkipped == 1 ? "node" : "nodes")} on path skipped (missing required spheres).");
                Ui.Show(_inspSweepDetail, true);
            }
            else
            {
                Ui.Text(_inspSweepDetail, standingHere
                    ? "No unactivated basic nodes adjacent to redeem."
                    : "No unactivated basic nodes along or beside this route.");
                Ui.Show(_inspSweepDetail, _previewMove != null && _previewMove.Reachable);
            }

            // Needed-spheres row: highlight any short-stock sphere in red (even when halted or 0 lights).
            bool showSpheres = _previewSweep != null && _previewSweep.SphereNeeds.Count > 0
                && (sweepLights > 0 || sweepSkipped > 0 || haltedBeforeSkip);
            Ui.Show(_inspSpheresRow, showSpheres);
            if (showSpheres && _previewSweep != null)
            {
                int needCount = Math.Min(_previewSweep.SphereNeeds.Count, MaxInspSphereItems);
                for (int i = 0; i < MaxInspSphereItems; i++)
                {
                    bool vis = i < needCount;
                    Ui.Show(_inspSphereSeps[i], vis && i > 0);
                    Ui.Show(_inspSphereItems[i], vis);
                    if (!vis) continue;
                    var need = _previewSweep.SphereNeeds[i];
                    string spName = SphereShortName(text, need.ItemId);
                    _sb.Clear();
                    _sb.Append(need.Need).Append('×').Append(' ').Append(spName)
                        .Append(" (").Append(need.Held).Append(" held)");
                    Ui.Text(_inspSphereItems[i], _sb.ToString());
                    _inspSphereItems[i].EnableInClassList("sg-insp-sphere-short", need.IsShort);
                }
            }

            bool confirmBlocking = _mode == SphereGridMode.ConfirmMove || _mode == SphereGridMode.QuitConfirm;

            // Action buttons
            Ui.Show(_btnMove, canMove);
            if (canMove && _previewMove != null)
            {
                _btnMove.text = fromMoveMode
                    ? $"Confirm Move ({_previewMove.SlvCost} S.Lv)"
                    : $"Move Here ({_previewMove.SlvCost} S.Lv)";
                bool enabled = !_driver.Active && !confirmBlocking;
                _btnMove.SetEnabled(enabled);
                _btnMove.EnableInClassList("sg-btn-disabled", !enabled);
            }

            bool showSweepBtn = _previewSweep != null && _previewSweep.Reachable && (sweepLights > 0 || haltedBeforeSkip);
            Ui.Show(_btnSweep, showSweepBtn);
            if (showSweepBtn && _previewSweep != null)
            {
                string keyHint = fromMoveMode ? "[" + ButtonGlyphs.Label(GameButton.Square) + "] " : "";
                string verb = standingHere ? "Sweep Here" : "Move & Sweep";
                _btnSweep.text = sweepLights > 0
                    ? $"{keyHint}{verb} (+{sweepLights}, {_previewSweep.TotalSlv} S.Lv)"
                    : $"{verb} (Halted: short spheres)";
                bool enabled = canSweep && !_driver.Active && !confirmBlocking;
                _btnSweep.SetEnabled(enabled);
                _btnSweep.EnableInClassList("sg-btn-disabled", !enabled);
            }

            bool showActivate = _previewCanActivateNow || _previewLock.IsLock;
            Ui.Show(_btnActivate, showActivate);
            if (_previewCanActivateNow)
            {
                string spName = SphereShortName(text, _previewActivateItem);
                _btnActivate.text = $"Activate ({spName})";
                bool enabled = !_driver.Active && !confirmBlocking;
                _btnActivate.SetEnabled(enabled);
                _btnActivate.EnableInClassList("sg-btn-disabled", !enabled);
            }
            else if (_previewLock.IsLock)
            {
                if (_previewLock.CanActivate)
                {
                    string spName = SphereShortName(text, _previewLock.KeyItemId);
                    _btnActivate.text = $"Activate ({spName})";
                    bool enabled = !_driver.Active && !confirmBlocking;
                    _btnActivate.SetEnabled(enabled);
                    _btnActivate.EnableInClassList("sg-btn-disabled", !enabled);
                }
                else
                {
                    string reason = _previewLock.Adjacent && _previewLock.KeyItemId > 0
                        ? $"Need {SphereShortName(text, _previewLock.KeyItemId)}"
                        : _previewLock.Reason;
                    _btnActivate.text = $"Activate ({reason})";
                    _btnActivate.SetEnabled(false);
                    _btnActivate.EnableInClassList("sg-btn-disabled", true);
                }
            }

            Ui.Show(_btnAuto, CanPlanFill);
            _btnAuto.text = "Auto-fill" + AutoKeyHint();
            _inspActionsRow.ResetForContentChange();

            // Checkbox under Move & Sweep: "Stop before a skipped node (missing sphere)" (persisted in UserSettings).
            bool showStopToggle = _previewSweep != null && _previewSweep.Reachable
                && (sweepLights > 0 || sweepSkipped > 0 || haltedBeforeSkip);
            Ui.Show(_stopBeforeSkipToggle, showStopToggle);
            if (showStopToggle)
                _stopBeforeSkipToggle.SetValueWithoutNotify(StopBeforeSkipSetting());

            // Collapsible empty-node fill-sphere section (collapsed by default).
            _emptyFillCount = SphereGridPlanner.CollectEmptyNodeFillSpheres(_board, chr, target, _emptyFillEntries);
            bool showEmptyFill = _emptyFillCount > 0;
            Ui.Show(_emptyFillSection, showEmptyFill);
            if (showEmptyFill)
            {
                _emptyFillToggle.text = (_emptyFillExpanded ? "▾ " : "▸ ") + $"Fill Empty Node ({_emptyFillCount})";
                Ui.Show(_emptyFillBody, _emptyFillExpanded);
                bool fillEnabled = !_driver.Active && !confirmBlocking;
                for (int i = 0; i < MaxEmptyFillButtons; i++)
                {
                    bool vis = i < _emptyFillCount;
                    var btn = _emptyFillButtons[i];
                    Ui.Show(btn.Root, vis);
                    if (!vis) continue;
                    var entry = _emptyFillEntries[i];
                    string spName = SphereShortName(text, entry.Sphere.ItemId);
                    btn.Set(entry.Color, $"{spName} ×{entry.Sphere.Count}", fillEnabled);
                }
            }
            else
            {
                Ui.Show(_emptyFillBody, false);
            }

            Ui.Show(_inspectorBox, true);
        }

        /// <summary>
        /// Renders the selected character's effective (equipment-adjusted) max HP/MP and eight stats from
        /// <c>s.Save.Members[activeChr]</c> (<c>ply_save +0x24/+0x28/+0x2f..+0x36</c>, written by
        /// <c>MsSetSaveParam</c> <c>0x007860f0</c> and read by the game's own Sphere Grid status panel
        /// <c>AbmapPadEntryDrawStat</c> <c>0x00a4fa30</c>).
        /// </summary>
        private void RenderStats(Snapshot s, int activeChr)
        {
            bool valid = s.Save.Valid && (uint)activeChr < (uint)s.Save.Members.Count;
            _statsVisible = valid;
            Ui.Show(_stats, valid);
            SyncSubRowVisibility();
            if (!valid) return;
            var member = s.Save.Members[activeChr];
            for (int i = 0; i < _statValues.Length; i++)
            {
                long value = i switch
                {
                    0 => member.MaxHp,
                    1 => member.MaxMp,
                    _ => i - 2 < member.Stats.Length ? member.Stats[i - 2] : -1,
                };
                if (_shownStats[i] == value) continue;
                _shownStats[i] = value;
                Ui.Text(_statValues[i], value < 0 ? "—" : value.ToString(CultureInfo.InvariantCulture));
            }
        }

        private void SyncSubRowVisibility()
        {
            Ui.Show(_subRow, _statsVisible || _extraStockCount > 0);
        }

        /// <summary>Lane B293: 0 normal (&gt;= 1140 px), 1 compact (&lt; 1140 px), 2 tight (&lt; 860 px).</summary>
        internal static int TopBarDensity(float width) =>
            width > 1f && width < TightTopBarWidth ? 2
            : width > 1f && width < CompactTopBarWidth ? 1
            : 0;

        internal void SyncTopBarDensity(float width)
        {
            int density = TopBarDensity(width);
            if (density == _topBarDensity) return;
            _topBarDensity = density;
            _topBar.EnableInClassList("sg-topbar-compact", density >= 1);
            _topBar.EnableInClassList("sg-topbar-tight", density >= 2);
        }

        internal ulong ComputeTopBarKey(int activeChr)
        {
            ulong key = 14695981039346656037UL;
            key = Mix(key, (ulong)activeChr);
            key = Mix(key, _board.JoinedMask);
            key = Mix(key, (ulong)_mode);
            key = Mix(key, (ulong)_board.PendingSlv);
            for (int c = 0; c < SphereGridBoard.MaxCharacters; c++)
                key = Mix(key, _board.Characters[c].SlvAvail);
            for (int i = 0; i < BasicSphereItems.Length; i++)
                key = Mix(key, (ulong)HeldCountOf(BasicSphereItems[i]));
            int sphereCount = Math.Min(_board.SphereCount, SphereGridBoard.MaxSpheres);
            key = Mix(key, (ulong)sphereCount);
            for (int i = 0; i < sphereCount; i++)
            {
                BoardSphere sp = _board.Spheres[i];
                ulong packed = ((ulong)sp.ItemId << 32) | ((ulong)sp.Count << 24)
                    | ((ulong)(sp.Behaviour & 0xff) << 16) | ((ulong)sp.Range << 8) | sp.Special;
                key = Mix(key, packed);
            }
            return key;
        }

        private void RenderTopBar(int activeChr)
        {
            SyncTopBarDensity(_topBar.layout.width);
            string lang = _lastText?.Language ?? "";
            bool langChanged = lang != _sphereLabelLang;
            bool needAffix = !_sphereAffixLoaded && _lastText != null && _board.SphereCount > 0;
            ulong key = ComputeTopBarKey(activeChr);
            if (_hasTopBarKey && key == _topBarKey && !langChanged && !needAffix) return;
            _hasTopBarKey = true;
            _topBarKey = key;

            if (langChanged)
            {
                _sphereLabelLang = lang;
                _sphereLabelCache.Clear();
                _sphereAffixLoaded = false;
                _sphereCommonPrefix = "";
                _sphereCommonSuffix = "";
            }
            if (!_sphereAffixLoaded && _lastText != null && _board.SphereCount > 0)
            {
                SphereGridStock.FindCommonSphereAffix(_lastText, _board, out _sphereCommonPrefix, out _sphereCommonSuffix);
                _sphereAffixLoaded = true;
            }

            Color chrCol = SphereGridBoard.CharacterColor(activeChr);
            _heroAccent.style.backgroundColor = chrCol;
            Ui.Text(_heroName, (uint)activeChr < SphereGridBoard.MaxCharacters ? _chrNames[activeChr] : "Sphere Grid");

            int slv = (uint)activeChr < SphereGridBoard.MaxCharacters ? _board.Characters[activeChr].SlvAvail : 0;
            if ((_mode == SphereGridMode.ChooseMoveTarget || _mode == SphereGridMode.ConfirmMove) && _board.PendingSlv > 0)
                Ui.Text(_heroSlv, $"S.Lv {slv} → {Math.Max(0, slv - _board.PendingSlv)}");
            else
                Ui.Text(_heroSlv, $"S.Lv {slv}");

            Ui.Text(_heroMode, ModeLabel(_mode));

            for (int c = 0; c < SphereGridBoard.MaxCharacters; c++)
            {
                bool joined = _board.IsJoined(c);
                var pill = _partyPills[c];
                Ui.Show(pill.Root, joined);
                if (!joined) continue;
                pill.Set(_chrNames[c], _board.Characters[c].SlvAvail, SphereGridBoard.CharacterColor(c), c == activeChr);
            }

            for (int i = 0; i < BasicSphereItems.Length; i++)
            {
                int itemId = BasicSphereItems[i];
                int count = HeldCountOf(itemId);
                string basicFull = SphereGridStock.SafeKernelName(_lastText, itemId);
                if (string.IsNullOrEmpty(basicFull)) basicFull = BasicSphereTags[i];
                _stockChips[i].SetFullName(basicFull);
                _stockChips[i].SetCount(count);
            }

            // Lane B358: extra row of held non-basic spheres discovered from item.bin / sphere.bin.
            int extraCount = SphereGridStock.CollectHeldExtras(_board, _extraStockEntries);
            _extraStockCount = extraCount;
            SphereStockGroup prevGroup = SphereStockGroup.Special;
            for (int i = 0; i < extraCount; i++)
            {
                SphereStockEntry entry = _extraStockEntries[i];
                ResolveSphereLabels(in entry.Sphere, out string shortTag, out string fullName);
                bool groupStart = i > 0 && entry.Group != prevGroup;
                prevGroup = entry.Group;
                var chip = _extraStockChips[i];
                chip.Set(entry.Sphere.ItemId, entry.Color, shortTag, fullName, entry.Sphere.Count, groupStart);
                Ui.Show(chip.Root, true);
            }
            for (int i = extraCount; i < _extraStockChips.Length; i++)
            {
                _extraStockChips[i].Clear();
                Ui.Show(_extraStockChips[i].Root, false);
            }
            Ui.Show(_extraStockBar, extraCount > 0);
            SyncSubRowVisibility();

            // Refresh or hide stock tooltip if the hovered chip changed count, shifted to another item, or disappeared.
            if (_hoveredStockChip != null)
            {
                if (_hoveredStockChip.Root.style.display == DisplayStyle.None
                    || _hoveredStockChip.ItemId != _hoveredStockItemId)
                {
                    _hoveredStockChip = null;
                    _hoveredStockItemId = 0;
                    HideStockTooltip();
                }
                else
                {
                    ShowStockTooltip(_hoveredStockChip);
                }
            }
        }

        private void ResolveSphereLabels(in BoardSphere sp, out string shortTag, out string fullName)
        {
            if (_sphereLabelCache.TryGetValue(sp.ItemId, out var cached))
            {
                shortTag = cached.ShortTag;
                fullName = cached.FullName;
                return;
            }
            string gameName = SphereGridStock.SafeKernelName(_lastText, sp.ItemId);
            fullName = !string.IsNullOrEmpty(gameName) ? gameName : $"#{sp.ItemId:x}";
            shortTag = SphereGridStock.ShortTag(gameName, in sp, _sphereCommonPrefix, _sphereCommonSuffix);
            if (!string.IsNullOrEmpty(gameName))
                _sphereLabelCache[sp.ItemId] = (shortTag, fullName);
        }

        private void OnStockChipEnter(StockChip chip)
        {
            _hoveredStockChip = chip;
            _hoveredStockItemId = chip.ItemId;
            ShowStockTooltip(chip);
        }

        private void OnStockChipLeave(StockChip chip)
        {
            if (ReferenceEquals(_hoveredStockChip, chip))
            {
                _hoveredStockChip = null;
                _hoveredStockItemId = 0;
                HideStockTooltip();
            }
        }

        private void OnStockChipGeometryChanged(StockChip chip)
        {
            if (_stockTooltipVisible && ReferenceEquals(_hoveredStockChip, chip))
                PositionStockTooltip();
        }

        private void ShowStockTooltip(StockChip chip)
        {
            if (!_stockTooltipHasColor || chip.DotColor != _stockTooltipLastColor)
            {
                _stockTooltipHasColor = true;
                _stockTooltipLastColor = chip.DotColor;
                _stockTooltipDot.style.backgroundColor = chip.DotColor;
            }
            if (chip.ItemId != _stockTooltipLastItemId
                || chip.Count != _stockTooltipLastCount
                || !string.Equals(chip.FullName, _stockTooltipLastName, StringComparison.Ordinal))
            {
                _stockTooltipLastItemId = chip.ItemId;
                _stockTooltipLastCount = chip.Count;
                _stockTooltipLastName = chip.FullName;
                Ui.Text(_stockTooltipText, $"{chip.FullName}  ×{chip.Count}");
            }
            if (!_stockTooltipVisible)
            {
                _stockTooltipVisible = true;
                Ui.Show(_stockTooltip, true);
            }
            PositionStockTooltip();
        }

        private void HideStockTooltip()
        {
            _stockTooltipVisible = false;
            Ui.Show(_stockTooltip, false);
        }

        private void PositionStockTooltip()
        {
            if (_hoveredStockChip == null) return;
            Rect rootR = _root.worldBound;
            Rect chipR = _hoveredStockChip.Root.worldBound;
            if (float.IsNaN(rootR.width) || rootR.width <= 1f || float.IsNaN(chipR.width) || chipR.width <= 0.1f)
            {
                _stockTooltip.style.translate = new Translate(12f, 76f);
                return;
            }
            float tipW = _stockTooltip.layout.width > 10f ? _stockTooltip.layout.width : 160f;
            float tipH = _stockTooltip.layout.height > 8f ? _stockTooltip.layout.height : 28f;
            float tx = chipR.xMin - rootR.xMin;
            tx = Mathf.Clamp(tx, 8f, Mathf.Max(8f, rootR.width - tipW - 8f));
            float ty = chipR.yMax - rootR.yMin + 6f;
            if (!float.IsNaN(rootR.height) && rootR.height > 1f)
                ty = Mathf.Clamp(ty, 8f, Mathf.Max(8f, rootR.height - tipH - 8f));
            _stockTooltip.style.translate = new Translate(tx, ty);
        }

        /// <summary>
        /// The footer's hint line, a template (lane B509: <see cref="Ui.Hint"/> names its game keys by
        /// <see cref="ButtonGlyphs"/> for the player's device and bindings, lane B361, and draws each as a badge);
        /// the other words are fixed.
        /// </summary>
        private static string FooterHints(bool choosing) => choosing
            ? "Confirm: Move  ·  [Square]: Move & Sweep  ·  Drag: Pan  ·  Scroll: Zoom  ·  [Esc]: Cancel"
            : "Drag: Pan  ·  Scroll: Zoom  ·  Click Node: Route & Sweep  ·  " + (AutoKeyFree() ? "[G]: Auto-fill  ·  " : "")
            + "[L1]/[R1]: Switch  ·  [Esc]: Back";

        private void RenderFooter(Snapshot s, UiText text, int activeChr, int cursorNode, bool panelRead)
        {
            var node = cursorNode >= 0 && cursorNode < _board.NodeCount ? _board.Nodes[cursorNode] : default;
            int kind = cursorNode >= 0 && cursorNode < _board.NodeCount ? node.Kind : 0xffff;
            int actMask = cursorNode >= 0 && cursorNode < _board.NodeCount ? node.ActMask : 0;
            string lang = text.Language ?? "";
            if (activeChr != _footerMember || kind != _footerKind || cursorNode != _footerCursor
                || (int)_mode != _footerMode || actMask != _footerActMask || lang != _footerLang
                || ButtonGlyphs.Version != _footerKeys)
            {
                _footerMember = activeChr;
                _footerKind = kind;
                _footerCursor = cursorNode;
                _footerMode = (int)_mode;
                _footerActMask = actMask;
                _footerLang = lang;
                _footerKeys = ButtonGlyphs.Version;

                bool hasKind = _board.TryGetKind((ushort)kind, out var bkind);
                string named = NodeDisplayName(text, (ushort)kind, hasKind, bkind);
                Ui.Text(_footerNode, $"{_chrNames[Math.Clamp(activeChr, 0, 6)]}   ▸   {named}");

                PopulateUnlockedRow(_footerUnlockedWrap, _footerUnlockedLabel, null,
                    _footerUnlockChips, _footerChipRow, cursorNode, activeChr);

                Ui.Hint(_footerHints, FooterHints(_mode == SphereGridMode.ChooseMoveTarget));
            }

            if (panelRead)
            {
                if (!SameHelp())
                {
                    _helpShownLength = _panel.HelpLength;
                    Array.Copy(_panel.Help, _helpShown, _panel.HelpLength);
                    _panelHelp = _panel.HelpLength > 0 ? Decode(text, _panel.Help, _panel.HelpLength) : "";
                }
                Ui.Text(_footerHelp, _panelHelp);
                Ui.Show(_footerHelp, _panelHelp.Length > 0);
            }
            else
            {
                Ui.Text(_footerHelp, "");
                Ui.Show(_footerHelp, false);
            }
        }

        private void RenderToolbar()
        {
            int pct = Mathf.RoundToInt(_scale * 100f);
            if (pct != _lastZoomPct)
            {
                _lastZoomPct = pct;
                _btnZoomReadout.text = $"{pct}%";
            }
            bool cmdOpen = _mode == SphereGridMode.CommandPanel;
            bool cmdEnabled = !DriverBusyForUi && _mode != SphereGridMode.ConfirmMove && _mode != SphereGridMode.QuitConfirm;
            int flags = (_showRegions ? 1 : 0) | (cmdOpen ? 2 : 0) | (cmdEnabled ? 4 : 0);
            if (flags != _lastToolbarFlags)
            {
                _lastToolbarFlags = flags;
                _btnRegions.EnableInClassList("sg-tool-btn-on", _showRegions);
                _btnCommand.EnableInClassList("sg-tool-btn-on", cmdOpen);
                _btnCommand.SetEnabled(cmdEnabled);
                _btnCommand.EnableInClassList("sg-btn-disabled", !cmdEnabled);
            }
        }

        private void RenderSweepBannerAndToast(double now)
        {
            if (DriverBusyForUi)
            {
                Ui.Show(_btnPause, _driver.IsAutoFill);
                string pauseLabel = _driver.Paused ? "Resume" : "Pause";
                if (_btnPause.text != pauseLabel) _btnPause.text = pauseLabel;
                string title = _driver.Paused ? "Auto-fill paused" : _driver.StatusTitle;
                string detail = _driver.StatusDetail;
                if (!ReferenceEquals(title, _lastStatusTitle) || !ReferenceEquals(detail, _lastStatusDetail))
                {
                    _lastStatusTitle = title;
                    _lastStatusDetail = detail;
                    string line = string.IsNullOrEmpty(detail) ? title : $"{title}  ·  {detail}";
                    Ui.Text(_sweepText, line);
                }
                Ui.Show(_sweepBanner, true);
                Ui.Show(_toastHost, false);
            }
            else
            {
                Ui.Show(_sweepBanner, false);
                bool showToast = _toastUntil > now && !string.IsNullOrEmpty(_lastToastShown);
                Ui.Show(_toastHost, showToast);
                if (showToast) Ui.Text(_toastText, _lastToastShown);
            }
        }

        private void ShowToast(string msg, double now)
        {
            _lastToastShown = msg;
            _toastUntil = now + 3.2;
            Ui.Text(_toastText, msg);
            Ui.Show(_toastHost, !DriverBusyForUi);
        }

        private void UpdateWorldLabels(UiText text, int activeChr)
        {
            Rect area = _canvasEl.contentRect;
            if (area.width <= 1f || area.height <= 1f) return;
            Vector2 origin = CanvasOrigin(area);
            float nodeR = SphereGridCanvas.NodeRadiusForScale(_scale);

            // 1. Joined character floating name badges (smart radial spreading + pill collision avoidance).
            float topSafe = Mathf.Max(68f, _lastDockTop > 0f ? _lastDockTop : 68f);
            for (int c = 0; c < SphereGridBoard.MaxCharacters; c++)
            {
                _placedChrVisible[c] = false;
                var tag = _chrTags[c];
                if (!_board.IsJoined(c) || _board.Characters[c].Node >= _board.NodeCount)
                {
                    Ui.Show(tag.Root, false);
                    continue;
                }

                Vector2 worldPos = SphereGridCanvas.CharacterWorldPosition(_board, c);
                Vector2 at = Map(worldPos, _center, _scale, origin);
                if (at.x < -80f || at.x > area.width + 80f || at.y < -40f || at.y > area.height + 40f)
                {
                    Ui.Show(tag.Root, false);
                    continue;
                }

                // Count stack slot among joined characters on the same or very close screen spot.
                int stackIdx = 0;
                int stackTotal = 1;
                for (int o = 0; o < SphereGridBoard.MaxCharacters; o++)
                {
                    if (o == c || !_board.IsJoined(o) || _board.Characters[o].Node >= _board.NodeCount) continue;
                    Vector2 op = Map(SphereGridCanvas.CharacterWorldPosition(_board, o), _center, _scale, origin);
                    if ((op - at).sqrMagnitude < 400f)
                    {
                        stackTotal++;
                        if (o < c) stackIdx++;
                    }
                }

                float offsetX, offsetY;
                if (stackTotal <= 1)
                {
                    offsetX = -26f;
                    offsetY = -(Mathf.Max(nodeR * 1.65f, 14f) + 22f);
                }
                else
                {
                    // Spread stacked characters cleanly around a ring so every name badge is legible.
                    float ang = -Mathf.PI * 0.5f + (stackIdx * (Mathf.PI * 2f) / stackTotal);
                    float spreadR = Mathf.Max(nodeR * 1.9f, 24f) + 18f;
                    offsetX = Mathf.Cos(ang) * spreadR - 26f;
                    offsetY = Mathf.Sin(ang) * spreadR - 11f;
                }

                tag.Set(_chrNames[c], SphereGridBoard.CharacterColor(c), c == activeChr);
                float tagX = Mathf.Clamp(at.x + offsetX, 8f, area.width - 96f);
                float botLimit = tagX < area.width * 0.62f ? area.height - 134f : area.height - 76f;
                float tagY = Mathf.Clamp(at.y + offsetY, topSafe, Math.Max(topSafe, botLimit));

                // Separate adjacent-node character pills horizontally/vertically if their pill rects collide.
                for (int attempt = 0; attempt < 4; attempt++)
                {
                    bool hit = false;
                    for (int p = 0; p < c; p++)
                    {
                        if (!_placedChrVisible[p]) continue;
                        if (Mathf.Abs(tagX - _placedChrX[p]) < 92f && Mathf.Abs(tagY - _placedChrY[p]) < 24f)
                        {
                            hit = true;
                            break;
                        }
                    }
                    if (!hit) break;
                    tagY = attempt == 0
                        ? Mathf.Clamp(at.y + Mathf.Max(nodeR * 1.4f, 14f) + 10f, topSafe, Math.Max(topSafe, botLimit))
                        : Mathf.Clamp(tagY + 25f, topSafe, Math.Max(topSafe, botLimit));
                }

                _placedChrX[c] = tagX;
                _placedChrY[c] = tagY;
                _placedChrVisible[c] = true;
                tag.SetPosition(tagX, tagY);
                Ui.Show(tag.Root, true);
            }

            // 2. Zoomed-in node micro-labels (+4, +200, Lv.2, or short ability name) when zoomed in close!
            int usedTags = 0;
            if (_scale >= 1.30f)
            {
                float yOff = nodeR + 2f;
                for (int i = 0; i < _board.NodeCount && usedTags < MaxNodeTags; i++)
                {
                    var node = _board.Nodes[i];
                    if (!node.Valid) continue;
                    if (!_board.TryGetKind(node.Kind, out var bkind) || bkind.IsEmpty) continue;

                    Vector2 at = Map(new Vector2(node.X, node.Y), _center, _scale, origin);
                    float maxTagY = at.x < area.width * 0.62f ? area.height - 134f : area.height - 72f;
                    if (at.x < 44f || at.x > area.width - 44f || at.y < topSafe + 2f || at.y + yOff > maxTagY) continue;

                    var lbl = _nodeTags[usedTags];
                    if (_nodeTagLastNode[usedTags] != i || _nodeTagLastKind[usedTags] != node.Kind)
                    {
                        _nodeTagLastNode[usedTags] = i;
                        _nodeTagLastKind[usedTags] = node.Kind;
                        string badge = bkind.IsAbility
                            ? ShortAbilityTag(text, node.Kind, bkind)
                            : bkind.ShortStatBadge();
                        Ui.Text(lbl, badge);
                    }
                    lbl.EnableInClassList("sg-node-tag-lit", node.IsActivatedBy(activeChr));
                    lbl.EnableInClassList("sg-node-tag-lock", bkind.IsLock);
                    lbl.style.translate = new Translate(at.x - 42f, at.y + yOff);
                    Ui.Show(lbl, true);
                    usedTags++;
                }
            }
            for (int i = usedTags; i < MaxNodeTags; i++)
            {
                Ui.Show(_nodeTags[i], false);
            }

            // 3. Character Region watermark labels (when Regions overlay enabled & not zoomed way in).
            bool showRegionLabels = _showRegions && _regions != null && _scale <= 1.45f;
            float regionAlpha = Mathf.Clamp01(1.48f - _scale * 0.72f);
            for (int c = 0; c < SphereGridBoard.MaxCharacters; c++)
            {
                var rLbl = _regionTags[c];
                if (!showRegionLabels || _regions == null || !_regions.Summaries[c].Valid || regionAlpha < 0.08f)
                {
                    Ui.Show(rLbl, false);
                    continue;
                }
                var sum = _regions.Summaries[c];
                Vector2 at = Map(sum.Centroid, _center, _scale, origin);
                if (at.x < -80f || at.x > area.width + 80f || at.y < topSafe || at.y > area.height - 76f)
                {
                    Ui.Show(rLbl, false);
                    continue;
                }
                Color col = RegionSwatchColors[c];
                Ui.Text(rLbl, _chrNames[c]);
                rLbl.style.color = Color.Lerp(col, Color.white, 0.45f);
                rLbl.style.borderTopColor = rLbl.style.borderBottomColor =
                    rLbl.style.borderLeftColor = rLbl.style.borderRightColor = new Color(col.r, col.g, col.b, 0.55f);
                rLbl.style.opacity = regionAlpha;
                rLbl.style.translate = new Translate(at.x - 56f, at.y - 14f);
                Ui.Show(rLbl, true);
            }
        }

        private void HideHoverBox()
        {
            _hoverVisible = false;
            _lastHoverTx = float.NaN;
            _lastHoverTy = float.NaN;
            Ui.Show(_hoverBox, false);
        }

        private void UpdateHoverTooltip(UiText text, int activeChr)
        {
            if (_dragging || !_pointerInside || _hoveredNode < 0 || _hoveredNode >= _board.NodeCount || _hoveredNode == _inspectedNode)
            {
                HideHoverBox();
                return;
            }

            var node = _board.Nodes[_hoveredNode];
            if (!node.Valid) { HideHoverBox(); return; }

            // Hashing node and kind with XOR first made (0, 0) and (1, 1) identical.
            var key = (_hoveredNode, node.Kind, activeChr, node.ActMask, text.Language);
            if (key != _hoverKey)
            {
                _hoverKey = key;
                bool hasKind = _board.TryGetKind(node.Kind, out var bkind);
                Ui.Text(_hoverTitle, NodeDisplayName(text, node.Kind, hasKind, bkind));
                if (hasKind && bkind.IsLock)
                    Ui.Text(_hoverSub, $"Lv.{bkind.LockLevel} Lock  ·  Click to inspect");
                else if (hasKind && bkind.IsEmpty)
                    Ui.Text(_hoverSub, "Empty node  ·  Click to preview route");
                else if (node.IsActivatedBy(activeChr))
                    Ui.Text(_hoverSub, "Activated  ·  Click to preview route");
                else
                    Ui.Text(_hoverSub, "Click to preview route & Move/Sweep");

                PopulateUnlockedRow(_hoverUnlockedWrap, _hoverUnlockedLabel, _hoverUnlockedChipsHost,
                    _hoverUnlockChips, _hoverChipRow, _hoveredNode, activeChr);
            }

            PositionHoverBox();
            if (!_hoverVisible)
            {
                _hoverVisible = true;
                Ui.Show(_hoverBox, true);
            }
        }

        private void PositionHoverBox()
        {
            Rect area = _canvasEl.contentRect;
            bool hasLayout = area.width > 1f && area.height > 1f;
            float topSafe = Mathf.Max(68f, _lastDockTop > 0f ? _lastDockTop : 68f);
            float cardW = _hoverBox.layout.width > 10f ? _hoverBox.layout.width : 260f;
            float cardH = _hoverBox.layout.height > 10f ? _hoverBox.layout.height : 88f;

            float tx = _lastPointerPos.x + 18f;
            if (hasLayout && tx + cardW > area.width - 12f)
                tx = _lastPointerPos.x - 18f - cardW;
            if (hasLayout)
            {
                tx = Mathf.Clamp(tx, 12f, Mathf.Max(12f, area.width - cardW - 12f));
            }
            else
            {
                tx = Mathf.Max(12f, tx);
            }
            float ty = hasLayout
                ? Mathf.Clamp(_lastPointerPos.y - 12f, topSafe, Mathf.Max(topSafe, area.height - cardH - 14f))
                : Mathf.Max(topSafe, _lastPointerPos.y - 12f);

            if (!_hoverVisible || Mathf.Abs(tx - _lastHoverTx) > 0.25f || Mathf.Abs(ty - _lastHoverTy) > 0.25f)
            {
                _lastHoverTx = tx;
                _lastHoverTy = ty;
                _hoverBox.style.translate = new Translate(tx, ty);
            }
        }

        private void PopulateUnlockedRow(VisualElement wrap, Label label, VisualElement? chipsHost,
            UnlockChip[] chips, UnlockedChipRow chipRow, int nodeIdx, int activeChr)
        {
            if ((uint)nodeIdx >= (uint)_board.NodeCount || !_board.Nodes[nodeIdx].Valid)
            {
                Ui.Show(wrap, false);
                return;
            }
            var node = _board.Nodes[nodeIdx];
            if (_board.TryGetKind(node.Kind, out var bkind) && (bkind.IsLock || bkind.IsEmpty))
            {
                Ui.Show(wrap, false);
                return;
            }

            int count = _board.UnlockedCharactersOf(nodeIdx, _unlockedScratch);
            Ui.Show(wrap, true);
            for (int c = 0; c < chips.Length; c++)
                Ui.Show(chips[c].Root, false);

            if (count <= 0)
            {
                Ui.Text(label, "Not yet unlocked");
                label.EnableInClassList("sg-hover-unlocked-none", true);
                if (chipsHost != null) Ui.Show(chipsHost, false);
                chipRow.ResetForContentChange();
                return;
            }

            Ui.Text(label, "Unlocked by");
            label.EnableInClassList("sg-hover-unlocked-none", false);
            if (chipsHost != null) Ui.Show(chipsHost, true);
            for (int i = 0; i < count; i++)
            {
                int c = _unlockedScratch[i];
                if ((uint)c >= (uint)chips.Length) continue;
                chips[c].Set(_chrNames[c], SphereGridBoard.CharacterColor(c), c == activeChr);
                Ui.Show(chips[c].Root, true);
            }
            chipRow.ResetForContentChange();
        }

        // ---- Pointer & Mouse Control Callbacks ----

        private void OnPointerDown(PointerDownEvent evt)
        {
            if (!_open) return;
            if (evt.button == 1)
            {
                // Right-click dismisses inspection or cancels active sweep cleanly.
                if (!HandleEscape() && _inspectedNode >= 0)
                {
                    DismissInspector();
                }
                evt.StopPropagation();
                return;
            }
            if (evt.button != 0 && evt.button != 2) return;

            _pointerDown = true;
            _dragging = false;
            _downPos = evt.localPosition;
            _lastDragPos = evt.localPosition;
            _lastPointerPos = evt.localPosition;
            _activePointerId = evt.pointerId;
            _canvasEl.CapturePointer(evt.pointerId);
            evt.StopPropagation();
        }

        private void OnPointerMove(PointerMoveEvent evt)
        {
            if (!_open) return;
            _pointerInside = true;
            _lastPointerPos = evt.localPosition;

            if (_pointerDown && evt.pointerId == _activePointerId)
            {
                Vector2 delta = (Vector2)evt.localPosition - _downPos;
                if (!_dragging && delta.sqrMagnitude >= DragThresholdPx * DragThresholdPx)
                {
                    _dragging = true;
                    _freePan = true;
                    _hoveredNode = -1;
                    _lastDragPos = _downPos;
                    HideHoverBox();
                }
                if (_dragging)
                {
                    Vector2 step = (Vector2)evt.localPosition - _lastDragPos;
                    _lastDragPos = evt.localPosition;
                    Vector2 next = _center - step / Mathf.Max(0.05f, _scale);
                    _center = _targetCenter = ClampCenter(next);
                    if (_lastText != null)
                        UpdateWorldLabels(_lastText, _board.CurrentChr < SphereGridBoard.MaxCharacters ? _board.CurrentChr : 0);
                    _canvasEl.MarkDirtyRepaint();
                }
                evt.StopPropagation();
                return;
            }

            int hit = HitTestNode(evt.localPosition);
            if (hit != _hoveredNode)
            {
                _hoveredNode = hit;
                _canvasEl.MarkDirtyRepaint();
            }
        }

        private void OnPointerUp(PointerUpEvent evt)
        {
            if (!_pointerDown || evt.pointerId != _activePointerId) return;
            bool wasDrag = _dragging;
            _pointerDown = false;
            _dragging = false;
            if (_canvasEl.HasPointerCapture(evt.pointerId))
                _canvasEl.ReleasePointer(evt.pointerId);
            _activePointerId = -1;

            if (!wasDrag && evt.button == 0)
            {
                if (PreviewingFill)
                {
                    // Dismiss only. Do not select the node under the cursor, and do not let this press confirm the
                    // game's move-target screen (that Yes spends the move, then a sweep spends the spheres).
                    _fillDismissFrame = Time.frameCount;
                    GameInput.WithholdLeftMouse();
                    CloseAutoFill();
                    evt.StopPropagation();
                    return;
                }
                int hit = HitTestNode(evt.localPosition);
                if (hit >= 0)
                {
                    // In ItemTarget mode (e.g. after choosing a sphere from Command -> Use), clicking a valid
                    // target node confirms it with the mouse instead of opening the Move/Sweep card.
                    if (_mode == SphereGridMode.ItemTarget && !_driver.Active && _board.SelectedSphereItem > 0)
                    {
                        if (_board.Nodes[hit].Selectable)
                        {
                            int chr = _board.CurrentChr < SphereGridBoard.MaxCharacters ? _board.CurrentChr : 0;
                            if (!SphereGridPlanner.SphereCanLand(_board, chr, _board.SelectedSphereItem, hit, out string why))
                                ShowToast(string.IsNullOrEmpty(why) ? "Sphere cannot be used here" : why,
                                    Time.realtimeSinceStartupAsDouble);
                            else if (_driver.StartUseSphere(chr, _board.SelectedSphereItem, hit))
                                ShowToast("Using sphere...", Time.realtimeSinceStartupAsDouble);
                        }
                        else
                        {
                            ShowToast("Node is not a valid target", Time.realtimeSinceStartupAsDouble);
                        }
                        evt.StopPropagation();
                        return;
                    }

                    _inspectedNode = hit;
                    _pickMuted = false;
                    _previewStateKey = 0; // force fresh inspector update
                    if (_lastText != null)
                    {
                        int chr = _board.CurrentChr < SphereGridBoard.MaxCharacters ? _board.CurrentChr : 0;
                        UpdateRoutePreview(chr, _board.CursorNode, _lastText);
                    }
                }
                else
                {
                    DismissInspector();
                }
                _canvasEl.MarkDirtyRepaint();
            }
            evt.StopPropagation();
        }

        private void OnPointerCaptureOut(PointerCaptureOutEvent evt)
        {
            _pointerDown = false;
            _dragging = false;
            _activePointerId = -1;
        }

        private void OnPointerLeave(PointerLeaveEvent evt)
        {
            _pointerInside = false;
            if (_hoveredNode != -1)
            {
                _hoveredNode = -1;
                if (_lastText != null)
                {
                    int chr = _board.CurrentChr < SphereGridBoard.MaxCharacters ? _board.CurrentChr : 0;
                    UpdateHoverTooltip(_lastText, chr);
                }
                else
                {
                    HideHoverBox();
                }
                _canvasEl.MarkDirtyRepaint();
            }
        }

        private void OnWheel(WheelEvent evt)
        {
            if (!_open) return;
            float dy = evt.delta.y;
            if (Mathf.Abs(dy) < 1e-4f) return;

            // Proportional zoom step so both mouse wheel notches (delta ~3) and fine trackpad gestures feel natural.
            float steps = Mathf.Clamp(-dy / 3f, -2f, 2f);
            float factor = Mathf.Pow(1.18f, steps);
            ZoomAroundPoint(evt.localMousePosition, factor);
            evt.StopPropagation();
        }

        private void ZoomAroundPoint(Vector2 localPos, float factor)
        {
            Rect area = _canvasEl.contentRect;
            if (area.width <= 1f || area.height <= 1f) return;
            ZoomAroundPoint(localPos, factor, area);
        }

        private void ZoomAroundPoint(Vector2 localPos, float factor, Rect area)
        {
            Vector2 origin = CanvasOrigin(area);
            float oldScale = Mathf.Max(0.05f, _dragging ? _scale : _targetScale);
            float newScale = Mathf.Clamp(oldScale * factor, MinScale, MaxScale);
            if (Mathf.Approximately(newScale, oldScale)) return;

            // Anchor the world coordinate directly under the cursor while zooming!
            Vector2 baseCenter = _dragging ? _center : _targetCenter;
            Vector2 worldAtCursor = baseCenter + (localPos - origin) / oldScale;
            _targetScale = newScale;
            Vector2 anchoredCenter = ClampCenter(worldAtCursor - (localPos - origin) / newScale);
            _targetCenter = anchoredCenter;
            if (_dragging)
            {
                // Apply immediately during drag so subsequent pointer moves pan smoothly from the new zoom anchor.
                _scale = newScale;
                _center = anchoredCenter;
                _lastDragPos = _lastPointerPos;
            }
            _freePan = true;
            _canvasEl.MarkDirtyRepaint();
        }

        private void StepZoom(float factor)
        {
            Rect area = _canvasEl.contentRect;
            ZoomAroundPoint(CanvasOrigin(area), factor);
        }

        private void ZoomToFit()
        {
            Rect area = _canvasEl.contentRect;
            if (area.width <= 1f || area.height <= 1f || _board.NodeCount <= 0) return;
            Vector2 span = _board.BoundsMax - _board.BoundsMin;
            if (span.x < 10f || span.y < 10f) return;
            float fitX = (area.width - 140f) / span.x;
            float fitY = (area.height - 150f) / span.y;
            _targetScale = Mathf.Clamp(Mathf.Min(fitX, fitY), MinScale, MaxScale);
            _targetCenter = (_board.BoundsMin + _board.BoundsMax) * 0.5f;
            _freePan = true;
            _canvasEl.MarkDirtyRepaint();
        }

        private void ToggleCloseOrFit()
        {
            if (_targetScale < 0.7f)
            {
                _targetScale = BaseScale;
                RecenterOnCursor();
            }
            else
            {
                ZoomToFit();
            }
        }

        private void RecenterOnCursor()
        {
            _freePan = false;
            int idx = _board.CursorNode;
            if (idx < 0 || idx >= _board.NodeCount)
            {
                int chr = _board.CurrentChr;
                idx = (uint)chr < SphereGridBoard.MaxCharacters ? _board.Characters[chr].Node : 0;
            }
            if ((uint)idx < (uint)_board.NodeCount)
                _targetCenter = new Vector2(_board.Nodes[idx].X, _board.Nodes[idx].Y);
            _canvasEl.MarkDirtyRepaint();
        }

        private void ToggleRegions()
        {
            ShowRegions = !_showRegions;
            // When turning Regions ON while zoomed in closely, gently zoom out to regional view so territories show!
            if (_showRegions && _targetScale > 1.05f)
            {
                _targetScale = 0.58f;
                _freePan = true;
            }
        }

        private void DismissInspector()
        {
            _inspectedNode = -1;
            _previewStateKey = 0;
            _emptyFillExpanded = false;
            if (_mode != SphereGridMode.ChooseMoveTarget)
            {
                _previewNode = -1;
                _previewMove = null;
                _previewSweep = null;
                _previewLock = default;
                _previewRouteLinks = null;
                _emptyFillCount = 0;
                Ui.Show(_inspectorBox, false);
            }
            _canvasEl.MarkDirtyRepaint();
        }

        // ---- Action Button Callbacks (B29 Input-Driving) ----

        private void OnCharacterClicked(int chr)
        {
            if (!_open || _driver.Active || !_board.IsJoined(chr)) return;
            if (_board.Characters[chr].Node < _board.NodeCount)
            {
                var n = _board.Nodes[_board.Characters[chr].Node];
                _targetCenter = new Vector2(n.X, n.Y);
                _freePan = true;
            }
            if (chr != _board.CurrentChr)
            {
                _inspectedNode = -1;
                _driver.StartSwitchCharacter(chr);
            }
        }

        private void OnMoveButtonClicked()
        {
            if (!_open || _driver.Active || _previewMove == null || !_previewMove.Reachable || _previewMove.Already) return;
            int chr = _board.CurrentChr;
            if (_driver.StartMove(chr, _previewNode, confirm: true))
            {
                _freePan = false;
                ShowToast($"Moving {_chrNames[Math.Clamp(chr, 0, 6)]} ({_previewMove.SlvCost} S.Lv)", Time.realtimeSinceStartupAsDouble);
            }
        }

        /// <summary>
        /// G is this screen's while no mod holds it and no FFXU action or game key sits on it. The key is in
        /// <see cref="FfxuKeys.ScreenKeys"/> with T, so every mod's bind is refused with this screen named as the
        /// holder (<c>FfxuKeys.ModConflict</c>); <see cref="FfxuKeys.ScreenKeyFree"/> leaves the screen's own claim
        /// out, or the key would refuse itself.
        /// </summary>
        private static bool AutoKeyFree() => FfxuKeys.ScreenKeyFree(UserSettings.Current, Key.G);

        /// <summary>T is this screen's: see <see cref="AutoKeyFree"/>.</summary>
        private static bool StatsKeyFree() => FfxuKeys.ScreenKeyFree(UserSettings.Current, Key.T);

        /// <summary>The hint that names the key, or nothing while the key is someone else's (lane B569: the stats
        /// panel's title and its toolbar button kept "[T]" after a mod had taken T). Labels come from these two.
        /// </summary>
        private static string AutoKeyHint() => AutoKeyFree() ? " [G]" : "";
        private static string StatsKeyHint() => StatsKeyFree() ? " [T]" : "";

        /// <summary>
        /// Keeps the labels that name G and T (the Auto-fill button, the stats panel's title, its toolbar button and
        /// the footer's hint line) in step with the key while the grid is open. Checked when FFXU's or the mods' key
        /// tables change and otherwise once in 30 frames (a game key moved onto T shows the same way); the labels are
        /// written only when a key's holder changes.
        /// </summary>
        private void RefreshKeyHints()
        {
            int frame = Time.frameCount;
            if (FfxuKeys.Version == _keyHintsFfxu && ModKeys.Version == _keyHintsMods && (uint)(frame - _keyHintsFrame) < 30u)
                return;
            UpdateKeyHints(frame);
        }

        private void UpdateKeyHints(int frame)
        {
            _keyHintsFrame = frame;
            _keyHintsFfxu = FfxuKeys.Version;
            _keyHintsMods = ModKeys.Version;
            bool auto = AutoKeyFree(), stats = StatsKeyFree();
            if (auto == _autoKeyFree && stats == _statsKeyFree) return;
            _autoKeyFree = auto;
            _statsKeyFree = stats;
            ApplyKeyHints();
        }

        private void ApplyKeyHints()
        {
            _btnAuto.text = "Auto-fill" + AutoKeyHint();
            _statsToggle.text = (_statsOpen ? "▾ " : "▸ ") + "Grid Stats" + StatsKeyHint();
            _btnStats.text = "Stats" + StatsKeyHint();
            _footerKeys = ~ButtonGlyphs.Version; // not the current stamp: the footer writes its hint line again
        }

        /// <summary>
        /// Lane B569: G previews Auto-fill and T toggles the stats panel, each only while the key is this screen's
        /// (a mod's key, an FFXU action or a game key on it keeps it). True when one of them acted.
        /// </summary>
        private bool ReadLetterKeys()
        {
            var kb = FfxuKeys.ScreenKeyboard();
            if (kb == null) return false;
            if (kb.gKey.wasPressedThisFrame && CanPlanFill && AutoKeyFree())
            {
                GameInput.WithholdUntilReleased(0x22);
                PreviewAutoFill();
                return true;
            }
            if (kb.tKey.wasPressedThisFrame && !_driver.Active && StatsKeyFree())
            {
                GameInput.WithholdUntilReleased(0x14);
                ToggleStatsPanel();
                return true;
            }
            return false;
        }

        internal void PreviewAutoFill()
        {
            if (!CanPlanFill || PreviewingFill) return;
            _previewMouseOwner = this;
            var snapshot = SphereGridPlanner.CopyBoard(_board);
            int chr = _fillChr = snapshot.CurrentChr;
            _fillMode = _mode;
            _beforeFillCenter = _targetCenter;
            _beforeFillScale = _targetScale;
            _beforeFillFree = _freePan;
            _fillJob = Task.Run(() => SphereGridPlanner.PlanAutoFill(snapshot, chr));
            Ui.Text(_fillTitle, $"Auto-fill  ·  {_chrNames[chr]}");
            Ui.Text(_fillTotals, "Planning route…");
            Ui.Text(_fillStock, ""); Ui.Text(_fillLocks, ""); Ui.Text(_fillReason, "");
            Ui.Show(_btnFillConfirm, false);
            Ui.Show(_inspectorBox, false);
            Ui.Show(_fillBox, true);
            _canvasEl.MarkDirtyRepaint();
        }

        private void PollAutoFill(UiText text)
        {
            if (_fillJob == null || !_fillJob.IsCompleted) return;
            if (_fillJob.IsFaulted || _fillJob.IsCanceled)
            {
                Debug.LogWarning("Auto-fill planning stopped: " + _fillJob.Exception?.GetBaseException().Message);
                CloseAutoFill();
                ShowToast("Could not plan Auto-fill", Time.realtimeSinceStartupAsDouble);
                return;
            }
            var plan = _fillPlan = _fillJob.Result;
            _fillJob = null;
            Ui.Text(_fillTotals, $"{plan.AllLights.Count} nodes  ·  {plan.TotalSlv} of {plan.SlvHave} S.Lv");
            _sb.Clear();
            foreach (var need in plan.SphereNeeds)
            {
                if (!_board.TryFindSphere(need.ItemId, out int s) || _board.Spheres[s].IsKeySphere) continue;
                if (_sb.Length > 0) _sb.Append("  ·  ");
                _sb.Append(SphereShortName(text, need.ItemId)).Append(" ×").Append(need.Need);
            }
            Ui.Text(_fillStock, _sb.ToString());
            _sb.Clear();
            for (int level = 1; level <= 4; level++)
            {
                int used = plan.KeysUsed[level], held = plan.Held[level], locks = plan.Locks[level];
                if (used == 0 && held >= locks) continue;
                if (_sb.Length != 0) _sb.AppendLine();
                _sb.Append(used > 0 ? $"Lv.{level} Key ×{used}  (have {held}, {locks} locks left)"
                    : $"Lv.{level} locks kept: {held} {(held == 1 ? "key" : "keys")}, {locks} {(locks == 1 ? "lock" : "locks")}");
            }
            Ui.Text(_fillLocks, _sb.Length == 0 ? "No keys needed" : _sb.ToString());
            Ui.Text(_fillReason, plan.Refusal.Length > 0 ? plan.Refusal : plan.Stop switch
            {
                AutoFillStop.Levels => "Stops when more S.Lv are needed.",
                AutoFillStop.Stock => $"Out of {SphereShortName(text, plan.MissingItem)} spheres.",
                _ => "No further gains reachable."
            });
            Ui.Show(_btnFillConfirm, plan.CanAfford);
            if (plan.CanAfford) FrameAutoFill(plan);
            _canvasEl.MarkDirtyRepaint();
        }

        // Fit the planned links and adjacent gains in the space beside the confirmation card.
        private void FrameAutoFill(AutoFillPlan plan)
        {
            Rect area = _canvasEl.contentRect;
            if (area.width < 500 || area.height < 300) return;
            Vector2 lo = new Vector2(float.MaxValue, float.MaxValue), hi = -lo;
            void Include(int i)
            {
                var pt = new Vector2(_board.Nodes[i].X, _board.Nodes[i].Y);
                lo = Vector2.Min(lo, pt); hi = Vector2.Max(hi, pt);
            }
            foreach (int node in plan.Route) Include(node);
            foreach (var gain in plan.AllLights) Include(gain.Node);
            float left = Mathf.Min(430f, area.width * 0.5f);
            float top = Mathf.Max(110, _lastDockTop);
            float fit = Mathf.Min((area.width - left - 110) / Mathf.Max(1, hi.x - lo.x),
                (area.height - top - 200) / Mathf.Max(1, hi.y - lo.y));
            _targetScale = Mathf.Clamp(fit, MinScale, BaseScale);
            _targetCenter = (lo + hi) * 0.5f - new Vector2(left * 0.5f, (top - 110) * 0.5f - 16) / _targetScale;
            _freePan = true;
        }

        internal void ConfirmAutoFill()
        {
            var plan = _fillPlan;
            if (plan == null || !plan.CanAfford || !CanPlanFill) return;
            CloseAutoFill();
            if (_board.CurrentChr != plan.Chr || _mode != _fillMode ||
                AutoFillPlan.Stamp(_board, plan.Chr) != plan.Checkpoints[0])
            {
                ShowToast("Grid changed. Preview Auto-fill again.", Time.realtimeSinceStartupAsDouble);
                return;
            }
            if (_driver.StartSweep(plan))
            {
                _startedShortcutFrame = Time.frameCount;
                _freePan = false;
                DismissInspector();
            }
        }

        /// <summary>
        /// A left press while an Auto-fill preview is up is the preview's dismiss, not the game's confirm on the
        /// move-target screen. <see cref="GameInput.MousePoll"/> asks this before it forwards button 0.
        /// </summary>
        internal static bool ClaimsPreviewPress()
        {
            var me = _previewMouseOwner;
            return me != null && me._open && me.PreviewingFill;
        }

        /// <summary>Confirm starts Auto-fill only while the preview is up and this frame is not dismissing it.</summary>
        internal static bool ConfirmStartsAutoFill(bool previewing, bool confirmPressed, bool dismissing) =>
            previewing && confirmPressed && !dismissing;

        private static bool DismissingPreviewClick()
        {
            var mouse = Mouse.current;
            return mouse != null && (mouse.leftButton.wasPressedThisFrame || mouse.leftButton.wasReleasedThisFrame);
        }

        private void CloseAutoFill()
        {
            if (!PreviewingFill) return;
            if (ReferenceEquals(_previewMouseOwner, this)) _previewMouseOwner = null;
            _fillPlan = null; _fillJob = null;
            _targetCenter = _beforeFillCenter; _targetScale = _beforeFillScale; _freePan = _beforeFillFree;
            Ui.Show(_fillBox, false);
            _previewStateKey = 0;
            _canvasEl.MarkDirtyRepaint();
        }

        private void OnSweepButtonClicked()
        {
            if (!_open || _driver.Active || _previewSweep == null || !_previewSweep.Reachable || !_previewSweep.CanAfford) return;
            if (_driver.StartSweep(_previewSweep))
            {
                _freePan = false;
                ShowToast($"Move & Sweep: {_previewSweep.AllLights.Count} nodes ({_previewSweep.TotalSlv} S.Lv)", Time.realtimeSinceStartupAsDouble);
            }
        }

        private void OnActivateButtonClicked()
        {
            if (!_open || _driver.Active || _previewNode < 0) return;
            int chr = _board.CurrentChr;
            if (_previewCanActivateNow)
            {
                if (_driver.StartUseSphere(chr, _previewActivateItem, _previewNode))
                    ShowToast("Activating node...", Time.realtimeSinceStartupAsDouble);
            }
            else if (_previewLock.IsLock && _previewLock.CanActivate && _previewLock.KeyItemId > 0)
            {
                if (_driver.StartUseSphere(chr, _previewLock.KeyItemId, _previewNode))
                    ShowToast($"Unlocking Lv.{_previewLock.LockLevel} Lock...", Time.realtimeSinceStartupAsDouble);
            }
        }

        private void OnEmptyFillToggleClicked()
        {
            if (!_open || _emptyFillCount <= 0) return;
            _emptyFillExpanded = !_emptyFillExpanded;
            _previewStateKey = 0;
            if (_lastText != null && _previewNode >= 0)
            {
                int chr = _board.CurrentChr < SphereGridBoard.MaxCharacters ? _board.CurrentChr : 0;
                UpdateRoutePreview(chr, _board.CursorNode, _lastText);
            }
        }

        private void OnEmptyFillSphereClicked(int slot)
        {
            if (!_open || _driver.Active || _previewNode < 0 || (uint)slot >= (uint)_emptyFillCount) return;
            int chr = _board.CurrentChr;
            int itemId = _emptyFillEntries[slot].Sphere.ItemId;
            if (itemId <= 0) return;
            if (_driver.StartUseSphere(chr, itemId, _previewNode))
            {
                string spName = _lastText != null ? SphereShortName(_lastText, itemId) : "Sphere";
                ShowToast($"Placing {spName} node...", Time.realtimeSinceStartupAsDouble);
            }
        }

        // ---- Lane B515: statistics panel ----

        private void ToggleStatsPanel()
        {
            _statsOpen = !_statsOpen;
            ApplyStatsPanelVisibility();
            var settings = UserSettings.Current;
            if (settings.SphereGridStatsOpen != _statsOpen)
            {
                settings.SphereGridStatsOpen = _statsOpen;
                try { settings.Save(Paths.Data); }
                catch (Exception e) { Debug.LogWarning($"ffx sphere grid: could not save settings ({e.GetType().Name})"); }
            }
            if (_statsOpen) _statsHasStamp = false; // force one recompute on open
        }

        private void ApplyStatsPanelVisibility()
        {
            _statsToggle.text = (_statsOpen ? "▾ " : "▸ ") + "Grid Stats" + StatsKeyHint();
            Ui.Show(_statsBody, _statsOpen);
            _btnStats?.EnableInClassList("sg-tool-btn-on", _statsOpen);
        }

        private void ToggleStatsType(string name)
        {
            for (int i = 0; i < _statsRows.Length; i++)
            {
                if (_statsRows[i].TypeName != name) continue;
                _statsRows[i].Expanded = !_statsRows[i].Expanded;
                _statsRows[i].RefreshArrow();
                SyncStatsSubRows(_statsRows[i]);
                return;
            }
        }

        private void SyncStatsSubRows(StatsTypeRow row)
        {
            var model = _statsModel;
            var type = model?.FindType(row.TypeName);
            for (int a = 0; a < MaxStatsSubRows; a++)
            {
                if (row.Expanded && type != null && a < type.Amounts.Count)
                {
                    var amt = type.Amounts[a];
                    Ui.Show(row.SubRoots[a], true);
                    string name = type.Name + " +" + amt.DisplayAmount;
                    if (row.SubNameTexts[a] != name) { row.SubNameTexts[a] = name; row.SubNames[a].text = name; }
                    string count = amt.Activated + "/" + amt.Total;
                    if (row.SubCountTexts[a] != count) { row.SubCountTexts[a] = count; row.SubCounts[a].text = count; }
                    row.SubFills[a].style.width = new Length(type.Total == 0 ? 0f : 100f * amt.Activated / Math.Max(1, amt.Total), LengthUnit.Percent);
                }
                else Ui.Show(row.SubRoots[a], false);
            }
        }

        /// <summary>
        /// Lane B515 review: the stats key covers ONLY what the model reads (chr, node kind+actmask,
        /// sphere item/count/special) — not cursor position, link travelled flags or activation bits,
        /// which changed the old AutoFillPlan stamp every step of a sweep and recomputed the model.
        /// </summary>
        internal ulong ComputeStatsKey(int chr)
        {
            ulong h = 14695981039346656037UL;
            h = Mix(h, (ulong)chr);
            h = Mix(h, (ulong)_board.NodeCount);
            h = Mix(h, (ulong)_board.SphereCount);
            for (int i = 0; i < _board.NodeCount; i++)
            {
                var n = _board.Nodes[i];
                h = Mix(h, (ulong)n.Kind | ((ulong)n.ActMask << 16));
            }
            int sc = Math.Min(_board.SphereCount, SphereGridBoard.MaxSpheres);
            for (int i = 0; i < sc; i++)
            {
                var sp = _board.Spheres[i];
                h = Mix(h, (ulong)sp.ItemId | ((ulong)sp.Count << 16) | ((ulong)sp.Special << 24));
            }
            return h;
        }

        private void RenderStatsPanel(int chr)
        {
            if (!_statsOpen) return;
            ulong stamp = ComputeStatsKey(chr);
            if (!_statsHasStamp || stamp != _statsStamp)
            {
                _statsHasStamp = true;
                _statsStamp = stamp;
                _statsModel = SphereGridStats.Compute(_board, chr);
                RefreshStatsPanelText(chr);
            }
        }

        private void RefreshStatsPanelText(int chr)
        {
            var m = _statsModel;
            if (m == null) return;
            string chrName = chr >= 0 && chr < _chrNames.Length ? _chrNames[chr] : "Character";
            string summary = chrName + ": " + m.ActivatedByCharacter + "/" + m.TotalNodes + " nodes (" +
                m.ActivatedPercent.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + "%)  ·  " +
                m.RemainingForCharacter + " left  ·  party " + m.ActivatedByAnyone + "  ·  empty " + m.EmptyNodes;
            if (summary != _statsSummaryShown) { _statsSummaryShown = summary; _statsSummary.text = summary; }

            int shown = 0;
            for (int i = 0; i < m.Types.Count && shown < MaxStatsRows; i++)
            {
                var t = m.Types[i];
                var row = _statsRows[shown++];
                row.TypeName = t.Name;
                Ui.Show(row.Root, true);
                string counts = t.Activated + "/" + t.Total;
                if (row.CountShown != counts) { row.CountShown = counts; row.CountLabel.text = counts; }
                if (row.NameShown != t.Name) { row.NameShown = t.Name; row.NameLabel.text = t.Name; }
                string extra = t.StatLeft > 0 ? "+" + t.StatLeft + " left" : "";
                if (row.ExtraShown != extra) { row.ExtraShown = extra; row.ExtraLabel.text = extra; }
                row.Fill.style.width = new Length(t.Total == 0 ? 0f : 100f * t.Activated / t.Total, LengthUnit.Percent);
                row.Toggle.SetEnabled(t.Amounts.Count > 0);
                SyncStatsSubRows(row);
            }
            for (int i = shown; i < MaxStatsRows; i++) Ui.Show(_statsRows[i].Root, false);

            var lb = new System.Text.StringBuilder(96);
            lb.Append("Locks left / keys held: ");
            for (int lvl = 1; lvl <= 4; lvl++)
            {
                if (lvl > 1) lb.Append("  ·  ");
                lb.Append("Lv.").Append(lvl).Append(' ').Append(m.Locks[lvl]).Append(" / ").Append(m.KeysHeld[lvl]);
            }
            string locks = lb.ToString();
            if (locks != _statsLocksShown) { _statsLocksShown = locks; _statsLocks.text = locks; }
            if (_statsNote.text != m.PlayerFilledNote) _statsNote.text = m.PlayerFilledNote;
        }

        private void OnStopBeforeSkipChanged(ChangeEvent<bool> evt) => ApplyStopBeforeSkip(evt.newValue);

        private void ApplyStopBeforeSkip(bool value)
        {
            _stopBeforeSkipUserToggled = true;
            var settings = UserSettings.Current;
            if (settings.SphereGridStopBeforeSkip != value)
            {
                settings.SphereGridStopBeforeSkip = value;
                try { settings.Save(Paths.Data); }
                catch (Exception e) { Debug.LogWarning($"ffx sphere grid: could not save settings ({e.GetType().Name})"); }
            }
            _previewStateKey = 0;
            if (_open && _lastText != null && _previewNode >= 0)
            {
                int chr = _board.CurrentChr < SphereGridBoard.MaxCharacters ? _board.CurrentChr : 0;
                UpdateRoutePreview(chr, _board.CursorNode, _lastText);
            }
            _canvasEl.MarkDirtyRepaint();
        }

        private void OnCommandButtonClicked() => RequestOpenCommandMenu();

        private bool RequestOpenCommandMenu()
        {
            if (!_open || DriverBusyForUi) return false;
            if (_mode == SphereGridMode.ConfirmMove || _mode == SphereGridMode.QuitConfirm) return false;
            if (_mode == SphereGridMode.CommandPanel) return true;
            DismissInspector();
            _freePan = false;
            return _driver.StartOpenCommandMenu();
        }

        private void OnPanelWheel(WheelEvent evt)
        {
            if (!_open) return;
            if (!_panel.Open || !_panel.Shown || _panel.Handler == 0) return;
            evt.StopPropagation();
            StepPanelWheel(evt.delta.y);
        }

        private bool StepPanelWheel(float deltaY)
        {
            if (!_open || Mathf.Abs(deltaY) < 1e-4f) return false;
            if (!_panel.Open || !_panel.Shown || _panel.Handler == 0 || _panel.EntryCount <= 1) return false;
            return _driver.StepPanelWheel(_panel, deltaY > 0f ? 1 : -1);
        }

        private void OnStopDriverClicked()
        {
            if (!_driver.Active) return;
            HandleEscape();
        }

        private void OnPanelRowClicked(int shownSlot)
        {
            if (!_open || DriverBusyForUi || !_panel.Open || !_panel.Shown || _panel.Handler == 0) return;
            int rowIndex = _firstRow + shownSlot;
            if (rowIndex < 0 || rowIndex >= _panel.EntryCount) return;
            if (_panel.Entries[rowIndex].Locked) return;
            _driver.StartPanelRow(_panel.Panel, rowIndex, confirm: true);
        }

        private int HitTestNode(Vector2 localPos)
        {
            Rect area = _canvasEl.contentRect;
            if (area.width <= 1f || area.height <= 1f || _board.NodeCount <= 0) return -1;
            Vector2 origin = CanvasOrigin(area);
            float maxDist = Mathf.Max(20f, SphereGridCanvas.NodeRadiusForScale(_scale) * 1.45f);
            float bestD2 = maxDist * maxDist;
            int best = -1;
            for (int i = 0; i < _board.NodeCount; i++)
            {
                var n = _board.Nodes[i];
                if (!n.Valid) continue;
                Vector2 at = Map(new Vector2(n.X, n.Y), _center, _scale, origin);
                float dx = at.x - localPos.x;
                float dy = at.y - localPos.y;
                float d2 = dx * dx + dy * dy;
                if (d2 < bestD2)
                {
                    bestD2 = d2;
                    best = i;
                }
            }
            return best;
        }

        private Vector2 ClampCenter(Vector2 c)
        {
            if (_board.NodeCount <= 0) return c;
            const float margin = 380f;
            return new Vector2(
                Mathf.Clamp(c.x, _board.BoundsMin.x - margin, _board.BoundsMax.x + margin),
                Mathf.Clamp(c.y, _board.BoundsMin.y - margin, _board.BoundsMax.y + margin));
        }

        private static Vector2 CanvasOrigin(Rect area) => area.center + new Vector2(0f, 16f);

        // ---- Existing B32 Panel Key / Row Name Seams ----

        private static string Decode(UiText text, byte[] bytes, int length)
        {
            var copy = new byte[length];
            Array.Copy(bytes, copy, length);
            return text.Raw(copy);
        }

        private bool SameHelp()
        {
            if (_helpShownLength != _panel.HelpLength) return false;
            for (int i = 0; i < _helpShownLength; i++)
                if (_helpShown[i] != _panel.Help[i]) return false;
            return true;
        }

        private static ulong Mix(ulong h, ulong v) => unchecked((h ^ v) * 1099511628211UL);

        /// <summary>
        /// What the panel's rows show (not the update counter, the cursor or the scroll animation): the rows are
        /// rebuilt, and their names decoded, only when this changes.
        /// </summary>
        internal static ulong PanelKey(SphereGridPanel p)
        {
            ulong h = 14695981039346656037UL;
            h = Mix(h, (ulong)(ushort)p.Panel);
            h = Mix(h, p.Handler);
            h = Mix(h, (ulong)(ushort)p.First);
            h = Mix(h, (ulong)(ushort)p.Count);
            h = Mix(h, (ulong)(ushort)p.Rows);
            h = Mix(h, p.Columns);
            h = Mix(h, (ulong)p.EntryCount);
            for (int i = 0; i < p.EntryCount; i++)
            {
                var e = p.Entries[i];
                h = Mix(h, e.A);
                h = Mix(h, e.B);
                h = Mix(h, e.Locked ? 1UL : 0UL);
                h = Mix(h, (ulong)e.NameLength);
                for (int k = 0; k < e.NameLength; k++) h = Mix(h, e.Name[k]);
            }
            return h;
        }

        /// <summary>
        /// A panel row's name from the source the game uses for that panel: menu text 9 on panels 6/7/9/10/11, the
        /// item id B on panel 8 and the command id A on panels 2..5.
        /// </summary>
        internal static string RowName(int panel, uint a, uint b, string nativeName, string abilityName, string itemName)
        {
            string name;
            uint id;
            if (SphereGridPanel.MenuTextPanel(panel)) { name = nativeName; id = b; }
            else if (panel == SphereGridPanel.ItemsPanel) { name = itemName; id = b; }
            else if (SphereGridPanel.AbilityPanel(panel)) { name = abilityName; id = a; }
            else { name = ""; id = b; }
            if (name.Length > 0) return name;
            return id == 0 || UiText.Empty((int)id) ? "" : $"#{id}";
        }

        private void RenderPanel(UiText text)
        {
            ulong key = PanelKey(_panel);
            if (!_hasPanelKey || key != _panelKey || (_panel.Panel == SphereGridPanel.ItemsPanel && _rowIconAtlasVersion != ItemIcons.AtlasVersion))
            {
                _panelKey = key;
                _hasPanelKey = true;
                _rowIconAtlasVersion = ItemIcons.AtlasVersion;
                _rowCursor = int.MinValue;
                int page = Mathf.Max(1, (int)_panel.Rows) * Mathf.Max(1, (int)_panel.Columns);
                _firstRow = Mathf.Clamp(_panel.First, 0, Math.Max(0, _panel.EntryCount - 1));
                _shownRows = Mathf.Clamp(Math.Min(page, _panel.EntryCount - _firstRow), 0, MaxRows);
                while (_rows.Count < _shownRows)
                {
                    int slot = _rows.Count;
                    _rows.Add(new PanelRow(_panelRowsHost, () => OnPanelRowClicked(slot)));
                }
                bool compactHint = _panel.Panel == 6 && _panel.Handler == 0;
                int cols = Mathf.Clamp((int)_panel.Columns, 1, 4);
                bool multiCol = !compactHint && cols > 1;
                _panelBox.EnableInClassList("sg-panel-compact", compactHint);
                _panelBox.EnableInClassList("sg-panel-wide", multiCol);
                _panelRowsHost.EnableInClassList("sg-panel-rows-multi", multiCol);
                _rowNames.Clear();
                _rowIcons.Clear();
                _rowQtys.Clear();
                string headerText = compactHint ? "" : PanelHeaderText(_panel);
                if (!compactHint && headerText.Length > 0 && _panel.EntryCount > page && _shownRows > 0)
                    headerText = $"{headerText}  ({_firstRow + 1}–{_firstRow + _shownRows} / {_panel.EntryCount})";
                Ui.Text(_panelHeader, headerText);
                Ui.Show(_panelHeader, !compactHint && _panelHeader.text.Length > 0);
                for (int i = 0; i < _shownRows; i++)
                {
                    int index = _firstRow + i;
                    var entry = _panel.Entries[index];
                    string nativeName = entry.NameLength > 0 ? Decode(text, entry.Name, entry.NameLength) : "";
                    string abilityName = SphereGridPanel.AbilityPanel(_panel.Panel) && entry.A != 0
                        ? text.Kernel((int)entry.A) : "";
                    string itemName = _panel.Panel == SphereGridPanel.ItemsPanel && entry.B != 0
                        ? text.Kernel((int)entry.B) : "";
                    _rowNames.Add(RowName(_panel.Panel, entry.A, entry.B, nativeName, abilityName, itemName));
                    _rowIcons.Add(_panel.Panel == SphereGridPanel.ItemsPanel && entry.B != 0
                        ? ItemIcons.IconOf((int)entry.B) : -1);
                    _rowQtys.Add(_panel.Panel == SphereGridPanel.ItemsPanel && entry.B != 0
                        ? HeldCountOf((int)entry.B) : -1);
                }
                for (int i = 0; i < _rows.Count; i++)
                {
                    var row = _rows[i];
                    Ui.Show(row.Root, i < _shownRows);
                    if (i >= _shownRows) continue;
                    row.Root.EnableInClassList("sg-panel-row-col2", multiCol && cols == 2);
                    row.Root.EnableInClassList("sg-panel-row-col3", multiCol && cols == 3);
                    row.Root.EnableInClassList("sg-panel-row-col4", multiCol && cols >= 4);
                    row.Icon.SetIcon(_rowIcons[i]);
                    int qty = _rowQtys[i];
                    Ui.Show(row.Qty, qty >= 0);
                    if (qty >= 0) Ui.Text(row.Qty, $"×{qty}");
                }
            }
            if (_rowCursor != _panel.Cursor)
            {
                _rowCursor = _panel.Cursor;
                for (int i = 0; i < _shownRows; i++)
                {
                    int index = _firstRow + i;
                    var entry = _panel.Entries[index];
                    bool cursor = index == _panel.Cursor && _panel.Handler != 0;
                    var row = _rows[i];
                    row.Mark.text = cursor ? "▸" : "";
                    row.Label.text = _rowNames[i];
                    row.Root.EnableInClassList("sg-panel-row-selected", cursor);
                    row.Root.EnableInClassList("sg-panel-row-locked", entry.Locked);
                }
            }
            Ui.Show(_panelBox, _panel.Shown && _panel.EntryCount > 0);
            SyncInspectorMaxWidth();
        }

        internal static string PanelHeaderText(SphereGridPanel p)
        {
            if (p.Panel == SphereGridPanel.CommandPanel) return "COMMAND";
            if (p.Panel == SphereGridPanel.ItemsPanel) return "USE SPHERE";
            if (p.Panel == SphereGridPanel.ConfirmPanel)
                return p.Handler == SphereGridBoard.HandlerQuit ? "EXIT SPHERE GRID?" : "CONFIRM MOVE?";
            if (p.Panel == SphereGridPanel.SpecialPanel) return "SPECIAL";
            if (p.Panel == SphereGridPanel.SkillPanel) return "SKILL";
            if (p.Panel == SphereGridPanel.WhiteMagicPanel) return "WHITE MAGIC";
            if (p.Panel == SphereGridPanel.BlackMagicPanel) return "BLACK MAGIC";
            if (p.Panel == SphereGridPanel.StatusPanel) return "STATUS";
            return "";
        }

        private int HeldCountOf(int itemId)
        {
            for (int i = 0; i < _board.SphereCount; i++)
                if (_board.Spheres[i].ItemId == itemId) return _board.Spheres[i].Count;
            if (_lastSnapshot != null)
            {
                var items = _lastSnapshot.Save.Items;
                for (int i = 0; i < items.Count; i++)
                    if (items[i].Id == itemId) return items[i].Count;
            }
            return 0;
        }

        private static string NodeDisplayName(UiText text, ushort kind, bool hasKind, BoardKind bkind)
        {
            if (kind == 0xffff || kind == 0xff) return "Empty";
            string fromGame = text.Grid(kind);
            if (!string.IsNullOrEmpty(fromGame)) return fromGame;
            if (hasKind) return bkind.EffectLabel();
            return $"Node #{kind}";
        }

        private static string ShortAbilityTag(UiText text, ushort kind, BoardKind bkind)
        {
            string s = text.Grid(kind);
            if (string.IsNullOrEmpty(s)) s = bkind.Command != 0 ? text.Kernel(bkind.Command) : "Abl";
            if (string.IsNullOrEmpty(s)) return "Abl";
            return s.Length <= 8 ? s : s.Substring(0, 7) + "…";
        }

        private static string SphereShortName(UiText text, int itemId)
        {
            string s = SphereGridStock.SafeKernelName(text, itemId);
            if (!string.IsNullOrEmpty(s))
            {
                if (s.EndsWith(" Sphere", StringComparison.OrdinalIgnoreCase) && s.Length > 7)
                    return s.Substring(0, s.Length - 7);
                return s;
            }
            switch (itemId)
            {
                case 0x2046: return "Power";
                case 0x2047: return "Mana";
                case 0x2048: return "Speed";
                case 0x2049: return "Ability";
                case 0x204a: return "Fortune";
                case 0x2051: return "Lv. 1 Key";
                case 0x2052: return "Lv. 2 Key";
                case 0x2053: return "Lv. 3 Key";
                case 0x2054: return "Lv. 4 Key";
                case 0x2055: return "HP";
                case 0x2056: return "MP";
                case 0x2057: return "Strength";
                case 0x2058: return "Defense";
                case 0x2059: return "Magic";
                case 0x205a: return "Magic Def";
                case 0x205b: return "Agility";
                case 0x205c: return "Evasion";
                case 0x205d: return "Accuracy";
                case 0x205e: return "Luck";
                default: return $"#{itemId}";
            }
        }

        private static string ModeLabel(SphereGridMode mode)
        {
            switch (mode)
            {
                case SphereGridMode.Browse: return "Browse";
                case SphereGridMode.CommandPanel: return "Command";
                case SphereGridMode.ChooseMoveTarget: return "Move";
                case SphereGridMode.Moving: return "Moving";
                case SphereGridMode.ConfirmMove: return "Confirm Move";
                case SphereGridMode.ItemsPanel: return "Use Sphere";
                case SphereGridMode.ItemTarget: return "Pick Target";
                case SphereGridMode.Activating:
                case SphereGridMode.ChangingNode: return "Activating";
                case SphereGridMode.Warping: return "Warping";
                case SphereGridMode.QuitConfirm: return "Quit";
                default: return "Grid";
            }
        }

        /// <summary>A game node's point on the surface: the origin, plus its offset from the view centre at the
        /// view's scale (pixels per game coordinate unit).</summary>
        internal static Vector2 Map(Vector2 node, Vector2 center, float scale, Vector2 origin) =>
            origin + (node - center) * scale;

        private void Draw(MeshGenerationContext context)
        {
            if (!_cost) { DrawInner(context); return; }
            long start = System.Diagnostics.Stopwatch.GetTimestamp();
            DrawInner(context);
            _costTicks += System.Diagnostics.Stopwatch.GetTimestamp() - start;
        }

        private void DrawInner(MeshGenerationContext context)
        {
            Rect area = _canvasEl.contentRect;
            if (area.width <= 1f || area.height <= 1f) return;

            var dp = new SphereGridCanvas.DrawParams
            {
                Area = area,
                Center = _center,
                Scale = _scale,
                Origin = CanvasOrigin(area),
                AnimTime = Time.realtimeSinceStartup,
                Classic = _classic,
                VanillaBg = SphereGridBackgroundRules.Active(),
                ShowRegions = _showRegions,
                ActiveChr = _board.CurrentChr < SphereGridBoard.MaxCharacters ? _board.CurrentChr : 0,
                CursorNode = _board.CursorNode < _board.NodeCount ? _board.CursorNode : -1,
                HoveredNode = _hoveredNode,
                InspectedNode = _inspectedNode,
                InMoveOrItemTarget = _mode == SphereGridMode.ChooseMoveTarget || _mode == SphereGridMode.ItemTarget || _board.TargetPulse,
                PreviewAffordable = _fillPlan != null || _previewAffordable,
                PreviewRouteLinks = PreviewingFill ? _fillPlan?.RouteLinks : _previewRouteLinks,
                PreviewSweep = PreviewingFill ? _fillPlan : _previewSweep,
                Regions = _regions,
            };
            _canvas.Draw(context, _board, in dp);
        }

        public void Dispose()
        {
            _driver.Reset();
            _input.Release();
            _canvas.Dispose();
        }

        // ---- Lightweight pooled UI sub-widgets ----

        /// <summary>
        /// Single-row-first layout controller for an "Unlocked by" label and/or character chips.
        /// Keeps <c>flex-wrap: nowrap</c> whenever all visible items fit within the enclosing box's max inner width
        /// (preventing Unity UI Toolkit Yoga's sub-pixel false-wrap and vertical-overflow bug on auto-width containers
        /// at non-1.0 panel scales such as 0.80), and switches to definite-width <c>flex-wrap: wrap</c> only when the
        /// total single-line width exceeds the box's cap so wrapping occurs cleanly between whole chips.
        /// </summary>
        private sealed class UnlockedChipRow
        {
            private readonly VisualElement _box;
            private readonly VisualElement _row;
            private float _boxMaxWidth;
            private bool _wrapping;

            internal UnlockedChipRow(VisualElement box, VisualElement row, UnlockChip[] chips, Label? prefixLabel)
            {
                _box = box;
                _row = row;
                _box.RegisterCallback<GeometryChangedEvent>(OnGeometryChanged);
                _row.RegisterCallback<GeometryChangedEvent>(OnGeometryChanged);
                if (prefixLabel != null)
                    prefixLabel.RegisterCallback<GeometryChangedEvent>(OnGeometryChanged);
                for (int i = 0; i < chips.Length; i++)
                    chips[i].Root.RegisterCallback<GeometryChangedEvent>(OnGeometryChanged);
            }

            internal UnlockedChipRow(VisualElement box, VisualElement row, VisualElement[] items)
            {
                _box = box;
                _row = row;
                _box.RegisterCallback<GeometryChangedEvent>(OnGeometryChanged);
                _row.RegisterCallback<GeometryChangedEvent>(OnGeometryChanged);
                for (int i = 0; i < items.Length; i++)
                    items[i].RegisterCallback<GeometryChangedEvent>(OnGeometryChanged);
            }

            internal void SetBoxMaxWidth(float maxWidth)
            {
                if (maxWidth <= 1f || Mathf.Abs(maxWidth - _boxMaxWidth) <= 0.5f) return;
                _boxMaxWidth = maxWidth;
                Evaluate();
            }

            internal void ResetForContentChange()
            {
                if (_wrapping)
                {
                    _wrapping = false;
                    _row.RemoveFromClassList("sg-unlocked-chips-wrap");
                    _row.style.width = StyleKeyword.Auto;
                }
                Evaluate();
            }

            private void OnGeometryChanged(GeometryChangedEvent evt) => Evaluate();

            internal void Evaluate()
            {
                if (_box.resolvedStyle.display == DisplayStyle.None || _row.resolvedStyle.display == DisplayStyle.None)
                    return;

                float maxBoxW = _boxMaxWidth;
                if (maxBoxW <= 1f)
                {
                    var smw = _box.resolvedStyle.maxWidth;
                    if (smw.keyword == StyleKeyword.Undefined && smw.value > 1f)
                        maxBoxW = smw.value;
                    else
                        return;
                }

                float padL = _box.resolvedStyle.paddingLeft;
                float padR = _box.resolvedStyle.paddingRight;
                float bdrL = _box.resolvedStyle.borderLeftWidth;
                float bdrR = _box.resolvedStyle.borderRightWidth;
                float horizInset = (float.IsNaN(padL) ? 14f : padL) + (float.IsNaN(padR) ? 14f : padR)
                    + (float.IsNaN(bdrL) ? 2f : bdrL) + (float.IsNaN(bdrR) ? 2f : bdrR);
                float maxInnerW = Mathf.Max(80f, maxBoxW - horizInset);

                float neededW = 0f;
                int visibleCount = 0;
                int childCount = _row.childCount;
                for (int i = 0; i < childCount; i++)
                {
                    var child = _row[i];
                    if (child.resolvedStyle.display == DisplayStyle.None) continue;
                    float cw = child.layout.width;
                    if (float.IsNaN(cw) || cw <= 0.1f) return;
                    float ml = child.resolvedStyle.marginLeft;
                    float mr = child.resolvedStyle.marginRight;
                    neededW += cw + (float.IsNaN(ml) ? 0f : ml) + (float.IsNaN(mr) ? 0f : mr);
                    visibleCount++;
                }

                if (visibleCount <= 1)
                {
                    if (_wrapping)
                    {
                        _wrapping = false;
                        _row.RemoveFromClassList("sg-unlocked-chips-wrap");
                        _row.style.width = StyleKeyword.Auto;
                    }
                    return;
                }

                bool needWrap = _wrapping ? neededW > maxInnerW - 3f : neededW > maxInnerW + 0.5f;
                if (needWrap)
                {
                    if (!_wrapping)
                    {
                        _wrapping = true;
                        _row.AddToClassList("sg-unlocked-chips-wrap");
                    }
                    if (_row.style.width.keyword != StyleKeyword.Undefined || Mathf.Abs(_row.style.width.value.value - maxInnerW) > 0.5f)
                        _row.style.width = maxInnerW;
                }
                else if (_wrapping)
                {
                    _wrapping = false;
                    _row.RemoveFromClassList("sg-unlocked-chips-wrap");
                    _row.style.width = StyleKeyword.Auto;
                }
            }
        }

        private sealed class UnlockChip
        {
            internal readonly VisualElement Root;
            private readonly VisualElement _dot;
            private readonly Label _name;
            private string _lastName = "";
            private Color _lastColor;
            private bool _hasColor;
            private bool _lastActive;

            internal UnlockChip(VisualElement parent, string name)
            {
                Root = new VisualElement { name = name, pickingMode = PickingMode.Ignore };
                Root.AddToClassList("sg-unlock-chip");

                _dot = new VisualElement { pickingMode = PickingMode.Ignore };
                _dot.AddToClassList("sg-unlock-dot");
                Root.Add(_dot);

                _name = new Label { pickingMode = PickingMode.Ignore };
                _name.AddToClassList("sg-unlock-name");
                Root.Add(_name);

                Ui.Show(Root, false);
                parent.Add(Root);
            }

            internal void Set(string chrName, Color color, bool active)
            {
                if (!_hasColor || color != _lastColor)
                {
                    _hasColor = true;
                    _lastColor = color;
                    _dot.style.backgroundColor = color;
                }
                if (chrName != _lastName)
                {
                    _lastName = chrName;
                    _name.text = chrName;
                }
                if (active != _lastActive)
                {
                    _lastActive = active;
                    Root.EnableInClassList("sg-unlock-chip-active", active);
                }
            }
        }

        private sealed class PanelRow
        {
            internal readonly VisualElement Root;
            internal readonly Label Mark, Label, Qty;
            internal readonly ItemIconElement Icon;

            internal PanelRow(VisualElement parent, Action onClick)
            {
                Root = new VisualElement { pickingMode = PickingMode.Position };
                Root.AddToClassList("sg-panel-row");
                Root.RegisterCallback<ClickEvent>(evt => { onClick(); evt.StopPropagation(); });

                Mark = new Label { pickingMode = PickingMode.Ignore };
                Mark.AddToClassList("sg-panel-mark");
                Root.Add(Mark);

                Icon = new ItemIconElement();
                Root.Add(Icon);

                Label = new Label { pickingMode = PickingMode.Ignore };
                Label.AddToClassList("sg-panel-label");
                Root.Add(Label);

                Qty = new Label { pickingMode = PickingMode.Ignore };
                Qty.AddToClassList("sg-panel-qty");
                Ui.Show(Qty, false);
                Root.Add(Qty);

                parent.Add(Root);
            }
        }

        private sealed class PartyPill
        {
            internal readonly VisualElement Root;
            private readonly VisualElement _dot;
            private readonly Label _name;
            private readonly Label _slv;
            private string _lastName = "";
            private int _lastSlv = -1;
            private bool _lastActive;

            internal PartyPill(VisualElement parent, Action onClick)
            {
                Root = new VisualElement { pickingMode = PickingMode.Position };
                Root.AddToClassList("sg-party-pill");
                Root.RegisterCallback<ClickEvent>(evt => { onClick(); evt.StopPropagation(); });

                _dot = new VisualElement { pickingMode = PickingMode.Ignore };
                _dot.AddToClassList("sg-party-dot");
                Root.Add(_dot);

                _name = new Label { pickingMode = PickingMode.Ignore };
                _name.AddToClassList("sg-party-name");
                Root.Add(_name);

                _slv = new Label { pickingMode = PickingMode.Ignore };
                _slv.AddToClassList("sg-party-slv");
                Root.Add(_slv);

                Ui.Show(Root, false);
                parent.Add(Root);
            }

            internal void Set(string name, int slv, Color color, bool active)
            {
                _dot.style.backgroundColor = color;
                if (name != _lastName) { _lastName = name; _name.text = name; }
                if (slv != _lastSlv) { _lastSlv = slv; _slv.text = slv.ToString(CultureInfo.InvariantCulture); }
                if (active != _lastActive)
                {
                    _lastActive = active;
                    Root.EnableInClassList("sg-party-pill-active", active);
                }
            }
        }

        private sealed class StockChip
        {
            internal readonly VisualElement Root;
            private readonly VisualElement _dot;
            private readonly Label _label;
            private string _tag;
            private Color _lastColor;
            private bool _hasColor;
            private bool _lastGroupStart;
            private int _lastCount = int.MinValue;

            internal int ItemId { get; private set; }
            internal string FullName { get; private set; }
            internal int Count => _lastCount == int.MinValue ? 0 : _lastCount;
            internal Color DotColor => _lastColor;
            internal string LabelText => _label.text;

            internal StockChip(VisualElement parent, int itemId, Color color, string tag,
                Action<StockChip> onEnter, Action<StockChip> onLeave, Action<StockChip> onGeometryChanged)
            {
                ItemId = itemId;
                _tag = tag;
                FullName = tag;
                _lastColor = color;
                _hasColor = true;
                Root = new VisualElement { pickingMode = PickingMode.Position };
                Root.AddToClassList("sg-stock-chip");
                Root.RegisterCallback<PointerEnterEvent>(_ => onEnter(this));
                Root.RegisterCallback<PointerLeaveEvent>(_ => onLeave(this));
                Root.RegisterCallback<GeometryChangedEvent>(_ => onGeometryChanged(this));

                _dot = new VisualElement { pickingMode = PickingMode.Ignore };
                _dot.AddToClassList("sg-stock-dot");
                _dot.style.backgroundColor = color;
                Root.Add(_dot);

                _label = new Label { pickingMode = PickingMode.Ignore };
                _label.AddToClassList("sg-stock-text");
                Root.Add(_label);

                parent.Add(Root);
            }

            internal void SetFullName(string fullName)
            {
                FullName = fullName;
            }

            internal void Clear()
            {
                ItemId = 0;
                FullName = "";
            }

            internal void SetCount(int count)
            {
                if (count == _lastCount) return;
                _lastCount = count;
                _label.text = $"{_tag} {count}";
                Root.EnableInClassList("sg-stock-zero", count <= 0);
            }

            internal void Set(int itemId, Color color, string tag, string fullName, int count, bool groupStart)
            {
                ItemId = itemId;
                FullName = fullName;
                if (!_hasColor || color != _lastColor)
                {
                    _hasColor = true;
                    _lastColor = color;
                    _dot.style.backgroundColor = color;
                }
                if (groupStart != _lastGroupStart)
                {
                    _lastGroupStart = groupStart;
                    Root.EnableInClassList("sg-stock-group-start", groupStart);
                }
                if (tag != _tag || count != _lastCount)
                {
                    _tag = tag;
                    _lastCount = count;
                    _label.text = $"{tag} {count}";
                    Root.EnableInClassList("sg-stock-zero", count <= 0);
                }
            }
        }

        private sealed class ChrTag
        {
            internal readonly VisualElement Root;
            private readonly VisualElement _dot;
            private readonly Label _label;
            private string _lastName = "";
            private bool _lastActive;

            internal ChrTag(VisualElement parent, Action onClick)
            {
                Root = new VisualElement { pickingMode = PickingMode.Position };
                Root.AddToClassList("sg-chr-tag");
                Root.usageHints = UsageHints.DynamicTransform;
                Root.RegisterCallback<ClickEvent>(evt => { onClick(); evt.StopPropagation(); });

                _dot = new VisualElement { pickingMode = PickingMode.Ignore };
                _dot.AddToClassList("sg-chr-tag-dot");
                Root.Add(_dot);

                _label = new Label { pickingMode = PickingMode.Ignore };
                _label.AddToClassList("sg-chr-tag-name");
                Root.Add(_label);

                Ui.Show(Root, false);
                parent.Add(Root);
            }

            internal void Set(string name, Color color, bool active)
            {
                _dot.style.backgroundColor = color;
                if (name != _lastName) { _lastName = name; _label.text = name; }
                if (active != _lastActive)
                {
                    _lastActive = active;
                    Root.EnableInClassList("sg-chr-tag-active", active);
                }
            }

            internal void SetPosition(float x, float y)
            {
                Root.style.translate = new Translate(x, y);
            }
        }

        /// <summary>Lane B515: one pooled statistics type row with bar and expandable amount sub-rows.</summary>
        private sealed class StatsTypeRow
        {
            internal readonly VisualElement Root;
            internal readonly Button Toggle;
            internal readonly Label NameLabel;
            internal readonly Label CountLabel;
            internal readonly Label ExtraLabel;
            internal readonly VisualElement Fill;
            internal readonly VisualElement[] SubRoots = new VisualElement[MaxStatsSubRows];
            internal readonly Label[] SubNames = new Label[MaxStatsSubRows];
            internal readonly Label[] SubCounts = new Label[MaxStatsSubRows];
            internal readonly VisualElement[] SubFills = new VisualElement[MaxStatsSubRows];
            internal readonly string[] SubNameTexts = new string[MaxStatsSubRows];
            internal readonly string[] SubCountTexts = new string[MaxStatsSubRows];
            internal string TypeName = "";
            internal string NameShown = "", CountShown = "", ExtraShown = "";
            internal bool Expanded;
            internal bool Visible => Root.style.display.value != DisplayStyle.None;

            internal StatsTypeRow(VisualElement parent, int slot, Action<string> onToggle)
            {
                Root = new VisualElement { name = "sphere-stats-row-" + slot, pickingMode = PickingMode.Ignore };
                Root.AddToClassList("sg-stats-row");
                Toggle = new Button { focusable = false };
                Toggle.AddToClassList("sg-stats-arrow");
                Toggle.RegisterCallback<PointerDownEvent>(e => e.StopPropagation());
                Root.Add(Toggle);
                NameLabel = new Label { pickingMode = PickingMode.Ignore };
                NameLabel.AddToClassList("sg-stats-name");
                Root.Add(NameLabel);
                var track = new VisualElement { pickingMode = PickingMode.Ignore };
                track.AddToClassList("sg-stats-track");
                Fill = new VisualElement { pickingMode = PickingMode.Ignore };
                Fill.AddToClassList("sg-stats-fill");
                track.Add(Fill);
                Root.Add(track);
                CountLabel = new Label { pickingMode = PickingMode.Ignore };
                CountLabel.AddToClassList("sg-stats-count");
                Root.Add(CountLabel);
                ExtraLabel = new Label { pickingMode = PickingMode.Ignore };
                ExtraLabel.AddToClassList("sg-stats-extra");
                Root.Add(ExtraLabel);
                parent.Add(Root);
                // Sub-rows live after the row in the same column and use the same grid cells:
                // only the label is indented; bar, count and the empty "+N left" cell share the
                // parent rows' columns (B515 send-back: one grid for every row).
                for (int a = 0; a < MaxStatsSubRows; a++)
                {
                    var sub = new VisualElement { pickingMode = PickingMode.Ignore };
                    sub.AddToClassList("sg-stats-subrow");
                    var spacer = new VisualElement { pickingMode = PickingMode.Ignore };
                    spacer.AddToClassList("sg-stats-spacer");
                    sub.Add(spacer);
                    SubNames[a] = new Label { pickingMode = PickingMode.Ignore };
                    SubNames[a].AddToClassList("sg-stats-subname");
                    sub.Add(SubNames[a]);
                    var sTrack = new VisualElement { pickingMode = PickingMode.Ignore };
                    sTrack.AddToClassList("sg-stats-track");
                    SubFills[a] = new VisualElement { pickingMode = PickingMode.Ignore };
                    SubFills[a].AddToClassList("sg-stats-fill");
                    sTrack.Add(SubFills[a]);
                    sub.Add(sTrack);
                    SubCounts[a] = new Label { pickingMode = PickingMode.Ignore };
                    SubCounts[a].AddToClassList("sg-stats-count");
                    sub.Add(SubCounts[a]);
                    var subExtra = new Label { pickingMode = PickingMode.Ignore };
                    subExtra.AddToClassList("sg-stats-extra");
                    sub.Add(subExtra);
                    SubRoots[a] = sub;
                    SubNameTexts[a] = "";
                    SubCountTexts[a] = "";
                    Ui.Show(sub, false);
                    parent.Add(sub);
                }
                Ui.Show(Root, false);
                RefreshArrow(); // B515 review: pooled rows showed blank arrows until first toggle
                // Bind late: TypeName changes as rows are reused.
                Toggle.RegisterCallback<ClickEvent>(_ => onToggle(TypeName));
            }

            internal void RefreshArrow() => Toggle.text = Expanded ? "▾" : "▸";
        }

        private sealed class FillSphereButton
        {
            internal readonly Button Root;
            private readonly VisualElement _dot;
            private readonly Label _label;
            private Color _lastColor;
            private bool _hasColor;
            private string _lastText = "";

            internal FillSphereButton(VisualElement parent, string name, Action onClick)
            {
                Root = new Button(onClick) { name = name, focusable = false };
                Root.AddToClassList("sg-empty-fill-btn");
                Root.RegisterCallback<PointerDownEvent>(e => e.StopPropagation());

                _dot = new VisualElement { pickingMode = PickingMode.Ignore };
                _dot.AddToClassList("sg-empty-fill-dot");
                Root.Add(_dot);

                _label = new Label { pickingMode = PickingMode.Ignore };
                _label.AddToClassList("sg-empty-fill-label");
                Root.Add(_label);

                Ui.Show(Root, false);
                parent.Add(Root);
            }

            internal void Set(Color color, string text, bool enabled)
            {
                if (!_hasColor || color != _lastColor)
                {
                    _hasColor = true;
                    _lastColor = color;
                    _dot.style.backgroundColor = color;
                }
                if (!string.Equals(text, _lastText, StringComparison.Ordinal))
                {
                    _lastText = text;
                    _label.text = text;
                }
                Root.SetEnabled(enabled);
                Root.EnableInClassList("sg-btn-disabled", !enabled);
            }
        }
    }
}
