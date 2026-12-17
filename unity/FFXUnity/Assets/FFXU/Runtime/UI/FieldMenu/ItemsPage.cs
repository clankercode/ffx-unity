#nullable enable
using System;
using FFXU.Api;
using FFXU.Interop;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace FFXU.Runtime.UI.FieldMenu
{
    /// <summary>
    /// Triangle › Items page (<c>MainMask</c> bit 3, <c>TkMenuCtrlItem</c>, lane B151).
    /// <para>
    /// Draws the complete Items page in both Remastered and Classic looks: top bar (Use / Sort / Sort Equipment /
    /// Key Items), Sort sub-menu (Manual / Auto), two-column Items and Key Items lists with 2D icons, counts,
    /// greying, manual-sort swap highlights, Equipment sort list, Target Select pane for party and aeons, scroll
    /// bar, and the game's localized help line. Hover highlights via CSS only; clicks and wheel scrolls walk the
    /// game's cursor via <see cref="ItemsDriver"/> without ever writing inventory or party memory (lane B29).
    /// </para>
    /// </summary>
    internal sealed class ItemsPage : IFieldMenuPage
    {
        private const float StickDeadzone = 0.55f;
        private const byte TapUp = 0x01;
        private const byte TapDown = 0x02;
        private const byte TapLeft = 0x04;
        private const byte TapRight = 0x08;
        private const byte TapConfirm = 0x10;
        private const byte TapCancel = 0x20;
        private const byte TapNav = TapUp | TapDown | TapLeft | TapRight | TapConfirm;
        private const byte TapAll = TapNav | TapCancel;

        private readonly VisualElement _layer, _panel;
        private readonly Label _title, _countBadge, _prompt;
        private readonly VisualElement _barRow;
        private readonly Button[] _barButtons = new Button[ItemsState.MaxBarEntries];
        private readonly VisualElement _sortRow;
        private readonly Button[] _sortButtons = new Button[ItemsState.MaxSortEntries];

        private readonly VisualElement _listPane, _listContentRow, _gridHost, _gearHost;
        private readonly MenuScrollBar _listScrollBar;
        private readonly Label _listHeading, _scrollLabel, _emptyLabel;
        private readonly GridSlot[] _gridSlots = new GridSlot[ItemsModel.MaxVisibleTwoColCells];
        private readonly GearSlot[] _gearSlots = new GearSlot[ItemsModel.MaxVisibleGearRows];

        private readonly VisualElement _targetPane, _targetContent, _targetList;
        private readonly MenuScrollBar _targetScrollBar;
        private readonly ItemIconElement _targetIcon;
        private readonly Label _targetHeader, _targetScrollLabel, _targetItemName, _targetItemCount, _targetSubPrompt;
        private readonly TargetSlot[] _targetSlots = new TargetSlot[ItemsState.MaxTargets];

        private readonly Label _helpLabel, _hintLabel;
        private readonly Button _backButton;

        private readonly ItemsState _state = new();
        private readonly ItemsModel _model = new();
        private readonly ItemsDriver _driver = new();
        private readonly UiTextAdapter _textAdapter = new();
        private byte[] _buffer = new byte[4096];

        private const float TwoColLinePixels = 39f;
        private const float GearLinePixels = 41f;
        private const float TargetLinePixels = 54f;

        private bool _sectionOpen;
        private bool _visible;
        private bool _wasOpenLogged;
        private ulong _lastChangeKey;
        private bool _hasChangeKey;
        private double _lastWheelAt;
        private int _listScrollOverride = -1;
        // lane B509: the page the page key last showed the gear list: the rows the window had, the row its walk
        // goes to, and whether that walk is under way. -1 rows: no page is shown (the window follows the cursor, or
        // the player's scroll). The page stays until the cursor moves by other input, the window's rows change, or
        // the walk ends short of its row.
        private int _pageRows = -1, _pageTarget = -1;
        private bool _pageWalking;
        private int _targetScrollOverride = -1;
        private int _hoveredFlatIndex = -1;
        private int _lastListCursor = -1;
        private ItemsListView _lastListView;
        private int _lastTargetCursor = -1;
        private bool _lastTargetOpen;
        private Snapshot? _lastSnap;
        private IItemsTextResolver? _lastText;
        private bool _lastClassic;
        private GameHost? _lastHost;
        private byte _ownedTapMask;

        /// <summary>Main-thread cost hooks for self-checks (stopwatch ticks per Render / Pump call).</summary>
        internal static Action<long>? RenderCost;
        internal static Action<long>? PumpCost;

        public int Bit => 3;
        public string Title => "Items";
        public bool Open => _visible;
        public MenuList? Rows => null;
        /// <summary>Lane B150: Items embeds no member strip ("on whom" uses the party picker's cards instead).</summary>
        public VisualElement? StripHost => null;
        public bool HasOwnBackButton => true;

        internal ItemsState State => _state;
        internal ItemsModel Model => _model;
        internal ItemsDriver Driver => _driver;
        internal Rect PanelBounds => _panel.worldBound;
        internal bool ClassicClassActive => _layer.ClassListContains("items-classic");
        internal Button BackButton => _backButton;
        internal Label HelpLabelForTest => _helpLabel;
        internal int HoveredFlatIndexForTest => _hoveredFlatIndex;
        internal void SetHoverItemForTest(int flatIndex) => SetHoverItem(flatIndex);
        internal void ClearHoverItemForTest() => ClearHoverItem();
        internal Button BarButton(int index) => _barButtons[index];
        internal Button SortButton(int index) => _sortButtons[index];
        internal VisualElement GridCellElement(int index) => _gridSlots[index].Root;
        internal VisualElement GearRowElement(int index) => _gearSlots[index].Root;
        internal VisualElement TargetRowElement(int index) => _targetSlots[index].Root;

        internal bool ClickBarTabForTest(int tab)
        {
            if (!_visible) return false;
            ClearHoverItem();
            return _driver.ClickBarTab(tab, _state, Time.realtimeSinceStartupAsDouble);
        }
        internal bool ClickSortChoiceForTest(int choice)
        {
            if (!_visible) return false;
            ClearHoverItem();
            return _driver.ClickSortChoice(choice, _state, Time.realtimeSinceStartupAsDouble);
        }
        internal bool ClickGridCellForTest(int flatIndex)
        {
            if (!_visible) return false;
            ClearHoverItem();
            return _driver.ClickGridCell(flatIndex, _state, Time.realtimeSinceStartupAsDouble);
        }
        internal bool ClickGearRowForTest(int row)
        {
            if (!_visible) return false;
            ClearHoverItem();
            return _driver.ClickGearRow(row, _state, Time.realtimeSinceStartupAsDouble);
        }
        internal bool ClickTargetRowForTest(int row) => _visible && _driver.ClickTargetRow(row, _state, Time.realtimeSinceStartupAsDouble);
        internal bool ClickBackForTest()
        {
            if (!_visible) return false;
            ClearHoverItem();
            return _driver.RequestCancel(_state, Time.realtimeSinceStartupAsDouble);
        }
        internal bool WheelForTest(int scan) => _visible && _driver.TapOnFocus(scan, _state, Time.realtimeSinceStartupAsDouble);

        internal ItemsPage(VisualElement safe, Ui? ui)
        {
            _ = ui;
            _layer = new VisualElement { name = "items-layer", pickingMode = PickingMode.Ignore };
            _layer.AddToClassList("items-layer");
            var sheet = Resources.Load<StyleSheet>("ffxu-items");
            if (sheet != null) _layer.styleSheets.Add(sheet);
            safe.Add(_layer);

            // Prevent UI Toolkit's built-in focus navigation from colliding with FFX's direct keyboard/pad controls.
            _layer.RegisterCallback<NavigationMoveEvent>(e => e.StopPropagation(), TrickleDown.TrickleDown);
            _layer.RegisterCallback<NavigationSubmitEvent>(e => e.StopPropagation(), TrickleDown.TrickleDown);
            _layer.RegisterCallback<NavigationCancelEvent>(e => e.StopPropagation(), TrickleDown.TrickleDown);

            _panel = Ui.Panel(_layer, "items-panel");
            _panel.pickingMode = PickingMode.Position;
            _panel.AddToClassList("items-panel");
            _panel.RegisterCallback<WheelEvent>(e => e.StopPropagation());

            // ---- Header: title + count + focus prompt ----
            var header = new VisualElement { name = "items-header" };
            header.AddToClassList("items-header");
            _panel.Add(header);

            var titleRow = new VisualElement { name = "items-title-row" };
            titleRow.AddToClassList("items-title-row");
            header.Add(titleRow);

            var titleGroup = new VisualElement();
            titleGroup.AddToClassList("items-title-group");
            titleRow.Add(titleGroup);
            _title = Ui.Label(titleGroup, "items-title", "Items");
            _countBadge = Ui.Label(titleGroup, "items-count-badge", "");
            _prompt = Ui.Label(titleRow, "items-prompt", "");

            // ---- Top bar (Use / Sort / Sort Equipment / Key Items) ----
            _barRow = new VisualElement { name = "items-bar" };
            _barRow.AddToClassList("items-bar");
            header.Add(_barRow);
            for (int i = 0; i < ItemsState.MaxBarEntries; i++)
            {
                int tabIndex = i;
                var btn = new Button(() => OnBarClick(tabIndex))
                {
                    name = "items-bar-" + i,
                    focusable = false,
                };
                btn.AddToClassList("items-tab");
                _barRow.Add(btn);
                _barButtons[i] = btn;
            }

            // ---- Sort sub-menu (Manual / Auto) ----
            _sortRow = new VisualElement { name = "items-sort-bar" };
            _sortRow.AddToClassList("items-sort-bar");
            header.Add(_sortRow);
            Ui.Label(_sortRow, "items-sort-label", "Sort:");
            for (int i = 0; i < ItemsState.MaxSortEntries; i++)
            {
                int choice = i;
                var btn = new Button(() => OnSortClick(choice))
                {
                    name = "items-sort-" + i,
                    focusable = false,
                };
                btn.AddToClassList("items-sort-btn");
                _sortRow.Add(btn);
                _sortButtons[i] = btn;
            }
            Ui.Show(_sortRow, false);

            // ---- Body (Main list pane + Target select pane) ----
            var body = new VisualElement { name = "items-body" };
            body.AddToClassList("items-body");
            _panel.Add(body);

            _listPane = new VisualElement { name = "items-list-pane" };
            _listPane.AddToClassList("items-list-pane");
            _listPane.RegisterCallback<WheelEvent>(OnListWheel);
            body.Add(_listPane);

            var listHead = new VisualElement { name = "items-list-head" };
            listHead.AddToClassList("items-list-head");
            _listPane.Add(listHead);
            _listHeading = Ui.Label(listHead, "items-list-heading", "INVENTORY");
            _scrollLabel = Ui.Label(listHead, "items-scroll-label", "");

            _emptyLabel = Ui.Label(_listPane, "items-empty", "");
            Ui.Show(_emptyLabel, false);

            _listContentRow = new VisualElement { name = "items-list-content" };
            _listContentRow.AddToClassList("items-list-content");
            _listPane.Add(_listContentRow);

            // 2-column grid for Items & Key Items (10 row pairs x 2 = 20 cells)
            _gridHost = new VisualElement { name = "items-grid" };
            _gridHost.AddToClassList("items-grid");
            _gridHost.RegisterCallback<PointerLeaveEvent>(_ => ClearHoverItem());
            _listContentRow.Add(_gridHost);
            for (int i = 0; i < _gridSlots.Length; i++)
            {
                var slot = new GridSlot(_gridHost, i);
                RegisterGridPointer(slot);
                _gridSlots[i] = slot;
            }

            // 1-column list for Equipment sort (9 visible rows)
            _gearHost = new VisualElement { name = "items-gear-list" };
            _gearHost.AddToClassList("items-gear-list");
            _listContentRow.Add(_gearHost);
            for (int i = 0; i < _gearSlots.Length; i++)
            {
                var slot = new GearSlot(_gearHost, i);
                RegisterGearPointer(slot);
                _gearSlots[i] = slot;
            }
            Ui.Show(_gearHost, false);

            // Proportional scrollbar track (shared MenuScrollBar with mouse click/drag)
            _listScrollBar = new MenuScrollBar(_listContentRow, "items-scroll-track", "items-scroll-track",
                "items-scroll-thumb", SeekListLine);

            // ---- Target select pane (party members / aeons) ----
            _targetPane = new VisualElement { name = "items-target-pane" };
            _targetPane.AddToClassList("items-target-pane");
            _targetPane.RegisterCallback<WheelEvent>(OnTargetWheel);
            body.Add(_targetPane);

            var targetTop = new VisualElement { name = "items-target-top" };
            targetTop.AddToClassList("items-target-top");
            _targetPane.Add(targetTop);
            var targetHeadRow = new VisualElement { name = "items-target-head-row" };
            targetHeadRow.AddToClassList("items-target-head-row");
            targetTop.Add(targetHeadRow);
            _targetHeader = Ui.Label(targetHeadRow, "items-target-header", "Use on Party");
            _targetScrollLabel = Ui.Label(targetHeadRow, "items-scroll-label", "");

            var targetItemRow = new VisualElement { name = "items-target-item" };
            targetItemRow.AddToClassList("items-target-item");
            targetTop.Add(targetItemRow);
            _targetIcon = new ItemIconElement();
            targetItemRow.Add(_targetIcon);
            _targetItemName = Ui.Label(targetItemRow, "items-target-item-name", "");
            _targetItemCount = Ui.Label(targetItemRow, "items-target-item-count", "");
            _targetSubPrompt = Ui.Label(targetTop, "items-target-sub", "");

            _targetContent = new VisualElement { name = "items-target-content" };
            _targetContent.AddToClassList("items-target-content");
            _targetPane.Add(_targetContent);
            _targetList = new VisualElement { name = "items-target-list" };
            _targetList.AddToClassList("items-target-list");
            _targetContent.Add(_targetList);
            for (int i = 0; i < _targetSlots.Length; i++)
            {
                var slot = new TargetSlot(_targetList, i);
                RegisterTargetPointer(slot);
                _targetSlots[i] = slot;
            }
            _targetScrollBar = new MenuScrollBar(_targetContent, "items-target-scroll-track", "items-scroll-track",
                "items-scroll-thumb", SeekTargetLine);
            Ui.Show(_targetPane, false);

            // ---- Footer: Help box + hint + Back button ----
            var footer = new VisualElement { name = "items-footer" };
            footer.AddToClassList("items-footer");
            _panel.Add(footer);

            var helpBox = new VisualElement { name = "items-help-box" };
            helpBox.AddToClassList("items-help-box");
            footer.Add(helpBox);
            _helpLabel = Ui.Label(helpBox, "items-help", "");

            var footerBottom = new VisualElement { name = "items-footer-bottom" };
            footerBottom.AddToClassList("items-footer-bottom");
            footer.Add(footerBottom);
            _hintLabel = Ui.Label(footerBottom, "items-hint", "");

            _backButton = new Button(OnBackClick)
            {
                name = "items-back-btn",
                text = "Back",
                focusable = false,
            };
            _backButton.AddToClassList("items-back-btn");
            footerBottom.Add(_backButton);

            _listContentRow.RegisterCallback<GeometryChangedEvent>(_ => FitLists());
            _targetContent.RegisterCallback<GeometryChangedEvent>(_ => FitTargets());

            SyncLook();
            Ui.Show(_layer, false);
        }

        private void FitLists()
        {
            float layer = _layer.contentRect.height, panel = _panel.layout.height, content = _listContentRow.layout.height;
            float avail;
            if (layer > 1f && panel > 1f && !float.IsNaN(content))
                avail = Math.Max(content, Math.Min(640f, layer * 0.92f) - (panel - content));
            else
                avail = _listContentRow.contentRect.height;
            if (!(avail > 1f)) return;
            int fitTwo = ListWindow.FitLines(avail, TwoColLinePixels, 1, ItemsModel.MaxVisibleTwoColRows);
            int fitGear = ListWindow.FitLines(avail, GearLinePixels, 1, ItemsModel.MaxVisibleGearRows);
            if (fitTwo != _model.FitTwoColLines || fitGear != _model.FitGearLines)
            {
                _model.FitTwoColLines = fitTwo;
                _model.FitGearLines = fitGear;
                _hasChangeKey = false;
            }
        }

        private void FitTargets()
        {
            float layer = _layer.contentRect.height, panel = _panel.layout.height, content = _targetContent.layout.height;
            float avail;
            if (layer > 1f && panel > 1f && !float.IsNaN(content))
                avail = Math.Max(content, Math.Min(640f, layer * 0.92f) - (panel - content));
            else
                avail = _targetContent.contentRect.height;
            if (!(avail > 1f)) return;
            int fit = ListWindow.FitLines(avail, TargetLinePixels, 1, ItemsState.MaxTargets);
            if (fit == _model.TargetFitLines) return;
            _model.TargetFitLines = fit;
            _hasChangeKey = false;
        }

        private void SeekListLine(int line)
        {
            if (!_visible || !_model.ListWindow.CanScroll) return;
            int clamped = ListWindow.Step(line, 0, _model.ListWindow.TotalLines, _model.ListWindow.VisibleLines);
            if (clamped == _listScrollOverride) return;
            _listScrollOverride = clamped;
            _pageRows = -1; // lane B509: the player seeks: the window is theirs until the page key again
            _pageWalking = false;
            _hoveredFlatIndex = -1;
            RefreshHover();
        }

        private void SeekTargetLine(int line)
        {
            if (!_visible || !_model.TargetOpen || !_model.TargetWindow.CanScroll) return;
            int clamped = ListWindow.Step(line, 0, _model.TargetWindow.TotalLines, _model.TargetWindow.VisibleLines);
            if (clamped == _targetScrollOverride) return;
            _targetScrollOverride = clamped;
            _hasChangeKey = false;
        }

        internal void SeekTargetForTest(int line) => SeekTargetLine(line);

        public void Show(bool show)
        {
            _sectionOpen = show;
            if (!show && (_visible || _driver.Busy || _ownedTapMask != 0))
                Hide();
        }

        public void SyncLook() => _layer.EnableInClassList("items-classic", Looks.LiveLook.Classic);

        public void Render(Snapshot s, UiText text) => Render(s, text?.Game, text!);

        public void Render(Snapshot s, FfxGame? game, UiText text)
        {
            if (!_sectionOpen && !_visible) return;
            if (RenderCost == null) { RenderCore(s, game, text); return; }
            long began = System.Diagnostics.Stopwatch.GetTimestamp();
            RenderCore(s, game, text);
            RenderCost(System.Diagnostics.Stopwatch.GetTimestamp() - began);
        }

        private void RenderCore(Snapshot s, FfxGame? game, UiText text)
        {
            if (!_sectionOpen || s.World.MapLoading || s.World.MapChange || s.World.SceneLoading)
            {
                if (_visible) Hide();
                return;
            }

            bool parsed = false;
            if (game != null)
            {
                int n = game.ItemsState(ref _buffer);
                parsed = n > 0 && _state.Parse(_buffer, n) && _state.Open;
            }
            if (!parsed)
            {
                // Lane B29: a made-up state never drives the game. Drop any walk planned on the last real state.
                PopulateFallback(s, _state);
                if (_driver.Busy) _driver.Clear();
            }

            _driver.Observe(_state);

            if (_state.ListCursor != _lastListCursor || _state.ListView != _lastListView)
            {
                _hoveredFlatIndex = -1;
                _lastListCursor = _state.ListCursor;
                _lastListView = _state.ListView;
                if (!_driver.Paging)
                {
                    _listScrollOverride = -1; // lane B509: a page walk keeps the page it shows; any other move gives it back
                    _pageRows = -1;
                    _pageWalking = false;
                }
            }

            // lane B509: a page gives its window back when the walk to its row ends short of it (the player moved
            // the cursor, a click, a timeout), or the window's rows change (a UI scale or aspect change): what it
            // showed is no longer a page with the cursor on it
            if (_pageRows >= 0 && _model.ListWindow.VisibleLines != _pageRows)
            {
                _pageRows = -1;
                _listScrollOverride = -1;
            }
            if (_pageRows >= 0 && _pageWalking && !_driver.Paging)
            {
                _pageWalking = false;
                if (_state.ListCursor != _pageTarget)
                {
                    _pageRows = -1;
                    _listScrollOverride = -1;
                }
            }
            if (_state.TargetCursor != _lastTargetCursor || _state.TargetOpen != _lastTargetOpen)
            {
                if (_state.TargetOpen) _hoveredFlatIndex = -1;
                _lastTargetCursor = _state.TargetCursor;
                _lastTargetOpen = _state.TargetOpen;
                _targetScrollOverride = -1;
            }

            bool classic = Looks.LiveLook.Classic;
            _layer.EnableInClassList("items-classic", classic);
            ulong key = ItemsModel.ChangeKey(_state, s, classic, _listScrollOverride, _targetScrollOverride, _hoveredFlatIndex);
            if (_visible && _hasChangeKey && key == _lastChangeKey)
                return;

            _hasChangeKey = true;
            _lastChangeKey = key;
            _textAdapter.Bind(text, s);
            _lastSnap = s;
            _lastText = _textAdapter;
            _lastClassic = classic;
            _model.Build(_state, s, _textAdapter, _listScrollOverride, _targetScrollOverride, _hoveredFlatIndex);
            if (!_model.Visible)
            {
                Hide();
                return;
            }
            ApplyModel(log: true);
        }

        /// <summary>EditMode / self-test staging hook: renders a pre-populated state without a live game.</summary>
        internal void RenderStagedForTest(ItemsState state, Snapshot? snapshot, IItemsTextResolver text, bool classic)
        {
            _layer.EnableInClassList("items-classic", classic);
            _state.CopyFrom(state);
            _hoveredFlatIndex = -1;
            _pageRows = -1; // lane B509: a staged render shows the window it is given
            _pageWalking = false;
            _lastSnap = snapshot;
            _lastText = text;
            _lastClassic = classic;
            _model.Build(_state, snapshot, text, _listScrollOverride, _targetScrollOverride, _hoveredFlatIndex);
            if (!_model.Visible)
            {
                _visible = false;
                _hasChangeKey = false;
                Ui.Show(_layer, false);
                return;
            }
            ApplyModel(log: false);
        }

        private void SetHoverItem(int flatIndex)
        {
            if (!_visible || _state.TargetOpen || _state.ListView == ItemsListView.Gear) return;
            if (flatIndex < 0 || flatIndex >= Math.Min(_state.ListTotal, ItemsState.MaxItems)) flatIndex = -1;
            if (flatIndex == _hoveredFlatIndex) return;
            _hoveredFlatIndex = flatIndex;
            RefreshHover();
        }

        private void ClearHoverItem()
        {
            if (_hoveredFlatIndex < 0) return;
            _hoveredFlatIndex = -1;
            RefreshHover();
        }

        private void RefreshHover()
        {
            if (!_visible || _lastText == null) { _hasChangeKey = false; return; }
            _lastChangeKey = ItemsModel.ChangeKey(_state, _lastSnap, _lastClassic, _listScrollOverride, _targetScrollOverride, _hoveredFlatIndex);
            _hasChangeKey = true;
            _model.Build(_state, _lastSnap, _lastText, _listScrollOverride, _targetScrollOverride, _hoveredFlatIndex);
            if (_model.Visible) ApplyModel(log: false);
        }

        public void Pump(GameHost host, Snapshot s, bool blocked, double now)
        {
            if (!_visible && !_driver.Busy && _ownedTapMask == 0) return;
            if (PumpCost == null) { PumpCore(host, s, blocked, now); return; }
            long began = System.Diagnostics.Stopwatch.GetTimestamp();
            PumpCore(host, s, blocked, now);
            PumpCost(System.Diagnostics.Stopwatch.GetTimestamp() - began);
        }

        private void PumpCore(GameHost host, Snapshot s, bool blocked, double now)
        {
            if (!_visible && !_driver.Busy && _ownedTapMask == 0) return;
            bool menuOpen = _visible && _sectionOpen && s.Save.Valid && !s.World.Battle && !s.World.MapLoading
                && !s.World.MapChange && !s.World.SceneLoading && !SaveLoadView.MachineShowsScreen(s.Menus.SaveState)
                && !s.Menus.EscMenu && (s.Menus.MainMask & (1u << Bit)) != 0 && _state.Open && !_state.SubMenuOpen;
            bool effectiveBlocked = blocked || host.Captured || RoomMap.MapView.Active || StateOverlay.FullOpen;
            bool playerActed = !effectiveBlocked && (_driver.Busy || _ownedTapMask != 0) && PlayerActedThisFrame();
            if (!menuOpen || effectiveBlocked)
                ClearOwnedTaps(host, TapAll);
            else if (playerActed)
                ClearOwnedTaps(host, TapNav);

            if (menuOpen && !effectiveBlocked && !playerActed && (!_driver.Busy || _driver.Paging)) PageKey(now);
            int scan = _driver.NextScan(_state, menuOpen, effectiveBlocked, playerActed, now, out bool quiet);
            if (scan != 0)
            {
                RecordOwnedTap(host, scan);
                host.TapUpdates(scan, 2, quiet);
            }
        }

        /// <summary>
        /// Lane B509: the player's page key pages FFXU's gear list (<see cref="ListPager"/>): the window shows the
        /// next full page at once and the driver walks the game's cursor to the row it keeps in it. The key is kept
        /// from the game, whose own page moves by the game's window (nine rows where FFXU draws eight: rows 2-9
        /// stayed, and Page Up did nothing).
        /// </summary>
        private void PageKey(double now)
        {
            if (_state.SubMenuOpen || _state.TargetOpen || _state.ListCursor < 0) return;
            var win = _model.ListWindow;
            if (win.Columns != 1 || !win.CanScroll || _state.ListTop < 0 || _state.ListVisibleRows <= 0) return;
            // read, and kept from the game, whenever the gear list pages here: in a walk too (a second press pages
            // on from the row the first is walking to) and while the list still scrolls (the game's own page would
            // move its window under FFXU's)
            int page = GameInput.ReadPagePress(withhold: true);
            if (page == 0 || _state.ListScrolling) return;
            // on a walk the page shows the row the cursor is walking to, so that row is where the next page is from
            int cursor = _driver.PageTarget >= 0 ? _driver.PageTarget : _state.ListCursor;
            int first = _listScrollOverride >= 0 ? _listScrollOverride : win.FirstLine;
            // the page shown from now; the next move of the cursor by other input gives the window back (as a wheel
            // scroll's)
            var move = ListPager.Page(page, cursor, first, win.TotalLines, win.VisibleLines);
            if (move == null || !_driver.Page(move.Value.Target, _state, now)) return;
            _pageRows = win.VisibleLines;
            _pageTarget = move.Value.Target;
            _pageWalking = true;
            if (move.Value.First != win.FirstLine)
            {
                _listScrollOverride = move.Value.First;
                _hasChangeKey = false;
            }
        }

        private void ApplyModel(bool log)
        {
            _visible = true;
            Ui.Show(_layer, true);

            if (log)
            {
                _wasOpenLogged = true;
                Debug.Log($"ffx: items: {ItemsModel.Describe(_state)}");
            }

            Ui.Text(_title, _model.Title);
            Ui.Text(_countBadge, _model.StatusBadge);
            Ui.Text(_prompt, _model.Prompt);
            _prompt.EnableInClassList("items-prompt-bar", _model.BarFocused);
            _prompt.EnableInClassList("items-prompt-picking",
                _model.TargetFocused || (_state.PickCount == 1 && _model.Focus is ItemsFocus.ItemListSort or ItemsFocus.GearListSort));

            // Top bar
            _barRow.EnableInClassList("items-bar-focused", _model.BarFocused);
            for (int i = 0; i < _barButtons.Length; i++)
            {
                var btn = _barButtons[i];
                bool shown = i < _model.BarTabs.Count;
                Ui.Show(btn, shown);
                if (!shown) continue;
                var tab = _model.BarTabs[i];
                string label = tab.Focused ? $"▸ {tab.Label}" : tab.Label;
                if (btn.text != label) btn.text = label;
                btn.EnableInClassList("items-tab-active", tab.Selected);
                btn.EnableInClassList("items-tab-focused", tab.Focused);
                btn.EnableInClassList("items-tab-disabled", !tab.Enabled);
            }

            // Sort sub-menu
            Ui.Show(_sortRow, _model.SortOpen);
            _sortRow.EnableInClassList("items-sort-focused", _model.SortFocused);
            for (int i = 0; i < _sortButtons.Length; i++)
            {
                var btn = _sortButtons[i];
                bool shown = _model.SortOpen && i < _model.SortChoices.Count;
                Ui.Show(btn, shown);
                if (!shown) continue;
                var choice = _model.SortChoices[i];
                string label = choice.Focused ? $"▸ {choice.Label}" : choice.Label;
                if (btn.text != label) btn.text = label;
                btn.EnableInClassList("items-sort-btn-active", choice.Selected);
                btn.EnableInClassList("items-sort-btn-focused", choice.Focused);
            }

            // Main list pane
            _listPane.EnableInClassList("items-list-focused", _model.ListFocused);
            _listPane.EnableInClassList("items-list-unfocused", !_model.ListFocused);

            string heading = _model.ListView switch
            {
                ItemsListView.KeyItems => "KEY ITEMS",
                ItemsListView.Gear => "EQUIPMENT",
                _ => _model.Focus == ItemsFocus.ItemListSort ? "ITEMS — MANUAL SORT" : "ITEMS",
            };
            Ui.Text(_listHeading, heading);
            Ui.Text(_scrollLabel, _model.ScrollText);

            bool hasEmpty = _model.EmptyMessage.Length > 0;
            Ui.Show(_emptyLabel, hasEmpty);
            if (hasEmpty) Ui.Text(_emptyLabel, _model.EmptyMessage);

            bool showGear = !hasEmpty && _model.ListView == ItemsListView.Gear;
            bool showGrid = !hasEmpty && !showGear;
            Ui.Show(_listContentRow, !hasEmpty);
            Ui.Show(_gridHost, showGrid);
            Ui.Show(_gearHost, showGear);

            if (showGrid)
            {
                for (int i = 0; i < _gridSlots.Length; i++)
                {
                    var slot = _gridSlots[i];
                    if (i < _model.GridCells.Count)
                        BindGridSlot(slot, _model.GridCells[i]);
                    else
                        HideGridSlot(slot);
                }
            }

            if (showGear)
            {
                for (int i = 0; i < _gearSlots.Length; i++)
                {
                    var slot = _gearSlots[i];
                    if (i < _model.GearRows.Count)
                        BindGearSlot(slot, _model.GearRows[i]);
                    else
                        HideGearSlot(slot);
                }
            }

            _listScrollBar.Apply(_model.ShowScrollBar ? _model.ListWindow : default);

            // Target select pane
            Ui.Show(_targetPane, _model.TargetOpen);
            _targetPane.EnableInClassList("items-target-focused", _model.TargetFocused);
            if (_model.TargetOpen)
            {
                Ui.Text(_targetHeader, _model.TargetHeader);
                Ui.Text(_targetScrollLabel, _model.TargetScrollText);
                _targetIcon.SetIcon(_model.TargetItemIcon);
                Ui.Text(_targetItemName, _model.TargetItemName);
                Ui.Text(_targetItemCount, _model.TargetItemCount);
                Ui.Text(_targetSubPrompt, _model.TargetSubPrompt);
                for (int i = 0; i < _targetSlots.Length; i++)
                {
                    var slot = _targetSlots[i];
                    if (i < _model.Targets.Count)
                        BindTargetSlot(slot, _model.Targets[i]);
                    else
                        HideTargetSlot(slot);
                }
                _targetScrollBar.Apply(_model.TargetWindow);
            }

            // Footer
            Ui.Text(_helpLabel, _model.HelpLine);
            Ui.Hint(_hintLabel, _model.Hint);
            if (_backButton.text != _model.BackLabel) _backButton.text = _model.BackLabel;
        }

        private static void BindGridSlot(GridSlot slot, in ItemsGridCell cell)
        {
            slot.FlatIndex = cell.FlatIndex;
            Ui.Show(slot.Root, true);
            slot.Root.EnableInClassList("items-cell-selected", cell.Selected);
            slot.Root.EnableInClassList("items-cell-picked", cell.Picked);
            slot.Root.EnableInClassList("items-cell-greyed", cell.Greyed);
            slot.Root.EnableInClassList("items-cell-empty", cell.Empty);

            Ui.Text(slot.Mark, cell.Picked ? "◆" : (cell.Selected ? "▸" : ""));
            slot.Icon.SetIcon(cell.IconIndex);
            Ui.Text(slot.Name, cell.Name);
            Ui.Text(slot.Count, cell.CountText);
            Ui.Show(slot.Count, cell.CountText.Length > 0);
            Ui.Show(slot.Badge, cell.Picked);
            if (cell.Picked) Ui.Text(slot.Badge, "MOVE");
        }

        private static void HideGridSlot(GridSlot slot)
        {
            slot.FlatIndex = -1;
            Ui.Show(slot.Root, false);
        }

        private static void BindGearSlot(GearSlot slot, in ItemsGearRow row)
        {
            slot.RowIndex = row.RowIndex;
            Ui.Show(slot.Root, true);
            slot.Root.EnableInClassList("items-gear-selected", row.Selected);
            slot.Root.EnableInClassList("items-gear-picked", row.Picked);
            slot.Root.EnableInClassList("items-gear-empty", row.Empty);

            Ui.Text(slot.Mark, row.Picked ? "◆" : (row.Selected ? "▸" : ""));
            Ui.Show(slot.Kind, row.KindBadge.Length > 0);
            Ui.Text(slot.Kind, row.KindBadge);
            Ui.Show(slot.Equipped, row.Equipped);
            Ui.Text(slot.Name, row.Name);
            Ui.Text(slot.Owner, row.Owner);
            Ui.Text(slot.Abilities, row.AbilitiesSummary);
            Ui.Show(slot.Badge, row.Picked);
            if (row.Picked) Ui.Text(slot.Badge, "MOVE");
        }

        private static void HideGearSlot(GearSlot slot)
        {
            slot.RowIndex = -1;
            Ui.Show(slot.Root, false);
        }

        private static void BindTargetSlot(TargetSlot slot, in ItemsTargetEntry t)
        {
            slot.RowIndex = t.RowIndex;
            Ui.Show(slot.Root, true);
            slot.Root.EnableInClassList("items-target-selected", t.Selected);
            slot.Root.EnableInClassList("items-target-invalid", !t.Valid);
            slot.Root.EnableInClassList("items-target-ko", t.Ko);

            Ui.Text(slot.Mark, t.Selected ? "▸" : "");
            Ui.Text(slot.Name, t.Name);
            Ui.Show(slot.KoBadge, t.Ko);
            Ui.Text(slot.HpText, $"HP {t.Hp}/{t.MaxHp}");
            slot.HpFill.style.width = Length.Percent(t.HpFill * 100f);
            Ui.Text(slot.MpText, $"MP {t.Mp}/{t.MaxMp}");
            slot.MpFill.style.width = Length.Percent(t.MpFill * 100f);
        }

        private static void HideTargetSlot(TargetSlot slot)
        {
            slot.RowIndex = -1;
            Ui.Show(slot.Root, false);
        }

        private void Hide()
        {
            _visible = false;
            _hasChangeKey = false;
            _listScrollOverride = -1;
            _pageRows = -1; // lane B509
            _pageWalking = false;
            _targetScrollOverride = -1;
            _hoveredFlatIndex = -1;
            _lastSnap = null;
            _lastText = null;
            _lastListCursor = -1;
            _lastTargetCursor = -1;
            _lastTargetOpen = false;
            _driver.Reset();
            ClearOwnedTaps(null, TapAll);
            Ui.Show(_layer, false);
            if (_wasOpenLogged)
            {
                _wasOpenLogged = false;
                Debug.Log("ffx: items: closed");
            }
        }

        private void OnBarClick(int tab)
        {
            if (!_visible) return;
            ClearHoverItem();
            _driver.ClickBarTab(tab, _state, Time.realtimeSinceStartupAsDouble);
        }

        private void OnSortClick(int choice)
        {
            if (!_visible) return;
            ClearHoverItem();
            _driver.ClickSortChoice(choice, _state, Time.realtimeSinceStartupAsDouble);
        }

        private void OnGridCellClick(int flatIndex)
        {
            if (!_visible || flatIndex < 0) return;
            ClearHoverItem();
            _driver.ClickGridCell(flatIndex, _state, Time.realtimeSinceStartupAsDouble);
        }

        private void OnGearRowClick(int row)
        {
            if (!_visible || row < 0) return;
            ClearHoverItem();
            _driver.ClickGearRow(row, _state, Time.realtimeSinceStartupAsDouble);
        }

        private void OnTargetRowClick(int row)
        {
            if (!_visible || row < 0) return;
            _driver.ClickTargetRow(row, _state, Time.realtimeSinceStartupAsDouble);
        }

        private void OnBackClick()
        {
            if (!_visible) return;
            ClearHoverItem();
            _driver.RequestCancel(_state, Time.realtimeSinceStartupAsDouble);
        }

        private void OnListWheel(WheelEvent e)
        {
            if (!_visible || !_model.ListFocused) return;
            double now = Time.realtimeSinceStartupAsDouble;
            if (now - _lastWheelAt < 0.06) { e.StopPropagation(); return; }
            _lastWheelAt = now;
            _listScrollOverride = -1;
            _pageRows = -1; // lane B509: the player scrolls: the window is theirs until the page key again
            _pageWalking = false;
            ClearHoverItem();
            if (e.delta.y > 0.01f) { _driver.TapOnFocus(ItemsDriver.ScanDown, _state, now); e.StopPropagation(); }
            else if (e.delta.y < -0.01f) { _driver.TapOnFocus(ItemsDriver.ScanUp, _state, now); e.StopPropagation(); }
        }

        private void OnTargetWheel(WheelEvent e)
        {
            if (!_visible || !_model.TargetFocused) return;
            e.StopPropagation();
            if (!_model.TargetSingle)
            {
                if (_model.TargetWindow.CanScroll && Math.Abs(e.delta.y) > 0.01f)
                {
                    int cur = _targetScrollOverride >= 0 ? _targetScrollOverride : _model.TargetWindow.FirstLine;
                    SeekTargetLine(ListWindow.Step(cur, e.delta.y > 0f ? 1 : -1, _model.TargetWindow.TotalLines, _model.TargetWindow.VisibleLines));
                }
                return;
            }
            double now = Time.realtimeSinceStartupAsDouble;
            if (now - _lastWheelAt < 0.06) return;
            _lastWheelAt = now;
            _targetScrollOverride = -1;
            if (e.delta.y > 0.01f) _driver.TapOnFocus(ItemsDriver.ScanDown, _state, now);
            else if (e.delta.y < -0.01f) _driver.TapOnFocus(ItemsDriver.ScanUp, _state, now);
        }

        private void RegisterGridPointer(GridSlot slot)
        {
            slot.Root.RegisterCallback<PointerEnterEvent>(_ => { if (slot.FlatIndex >= 0) SetHoverItem(slot.FlatIndex); });
            slot.Root.RegisterCallback<ClickEvent>(e =>
            {
                if (e.pointerType == UnityEngine.UIElements.PointerType.mouse && e.button == 0)
                {
                    if (e.clickCount <= 1) OnGridCellClick(slot.FlatIndex);
                    e.StopPropagation();
                }
            });
            slot.Root.RegisterCallback<PointerDownEvent>(e =>
            {
                if (e.pointerType == UnityEngine.UIElements.PointerType.touch && slot.TouchId < 0) slot.TouchId = e.pointerId;
            });
            slot.Root.RegisterCallback<PointerCancelEvent>(_ => slot.TouchId = -1);
            slot.Root.RegisterCallback<PointerLeaveEvent>(e =>
            {
                if (slot.TouchId == e.pointerId) slot.TouchId = -1;
                if (slot.FlatIndex >= 0 && _hoveredFlatIndex == slot.FlatIndex) ClearHoverItem();
            });
            slot.Root.RegisterCallback<PointerUpEvent>(e =>
            {
                if (slot.TouchId < 0 || e.pointerId != slot.TouchId) return;
                slot.TouchId = -1;
                OnGridCellClick(slot.FlatIndex);
                e.StopPropagation();
            });
        }

        private void RegisterGearPointer(GearSlot slot)
        {
            slot.Root.RegisterCallback<ClickEvent>(e =>
            {
                if (e.pointerType == UnityEngine.UIElements.PointerType.mouse && e.button == 0)
                {
                    if (e.clickCount <= 1) OnGearRowClick(slot.RowIndex);
                    e.StopPropagation();
                }
            });
            slot.Root.RegisterCallback<PointerDownEvent>(e =>
            {
                if (e.pointerType == UnityEngine.UIElements.PointerType.touch && slot.TouchId < 0) slot.TouchId = e.pointerId;
            });
            slot.Root.RegisterCallback<PointerCancelEvent>(_ => slot.TouchId = -1);
            slot.Root.RegisterCallback<PointerLeaveEvent>(e => { if (slot.TouchId == e.pointerId) slot.TouchId = -1; });
            slot.Root.RegisterCallback<PointerUpEvent>(e =>
            {
                if (slot.TouchId < 0 || e.pointerId != slot.TouchId) return;
                slot.TouchId = -1;
                OnGearRowClick(slot.RowIndex);
                e.StopPropagation();
            });
        }

        private void RegisterTargetPointer(TargetSlot slot)
        {
            slot.Root.RegisterCallback<ClickEvent>(e =>
            {
                if (e.pointerType == UnityEngine.UIElements.PointerType.mouse && e.button == 0)
                {
                    if (e.clickCount <= 1) OnTargetRowClick(slot.RowIndex);
                    e.StopPropagation();
                }
            });
            slot.Root.RegisterCallback<PointerDownEvent>(e =>
            {
                if (e.pointerType == UnityEngine.UIElements.PointerType.touch && slot.TouchId < 0) slot.TouchId = e.pointerId;
            });
            slot.Root.RegisterCallback<PointerCancelEvent>(_ => slot.TouchId = -1);
            slot.Root.RegisterCallback<PointerLeaveEvent>(e => { if (slot.TouchId == e.pointerId) slot.TouchId = -1; });
            slot.Root.RegisterCallback<PointerUpEvent>(e =>
            {
                if (slot.TouchId < 0 || e.pointerId != slot.TouchId) return;
                slot.TouchId = -1;
                OnTargetRowClick(slot.RowIndex);
                e.StopPropagation();
            });
        }

        private void RecordOwnedTap(GameHost host, int scan)
        {
            _lastHost = host;
            if (scan == ItemsDriver.ScanUp) _ownedTapMask |= TapUp;
            else if (scan == ItemsDriver.ScanDown) _ownedTapMask |= TapDown;
            else if (scan == ItemsDriver.ScanLeft) _ownedTapMask |= TapLeft;
            else if (scan == ItemsDriver.ScanRight) _ownedTapMask |= TapRight;
            else if (scan == ItemsDriver.ScanConfirm) _ownedTapMask |= TapConfirm;
            else if (scan == ItemsDriver.ScanCancel) _ownedTapMask |= TapCancel;
        }

        private void ClearOwnedTaps(GameHost? host, byte clearMask)
        {
            byte toClear = (byte)(_ownedTapMask & clearMask);
            if (toClear == 0) return;
            _ownedTapMask = (byte)(_ownedTapMask & ~toClear);
            var h = host ?? _lastHost;
            if (h == null) return;
            if ((toClear & TapUp) != 0) h.ClearTap(ItemsDriver.ScanUp);
            if ((toClear & TapDown) != 0) h.ClearTap(ItemsDriver.ScanDown);
            if ((toClear & TapLeft) != 0) h.ClearTap(ItemsDriver.ScanLeft);
            if ((toClear & TapRight) != 0) h.ClearTap(ItemsDriver.ScanRight);
            if ((toClear & TapConfirm) != 0) h.ClearTap(ItemsDriver.ScanConfirm);
            if ((toClear & TapCancel) != 0) h.ClearTap(ItemsDriver.ScanCancel);
        }

        private static bool PlayerActedThisFrame()
        {
            if (PcMenuRouting.MouseBack) return true;
            var kb = Keyboard.current;
            if (kb != null && (kb.upArrowKey.wasPressedThisFrame || kb.downArrowKey.wasPressedThisFrame
                || kb.leftArrowKey.wasPressedThisFrame || kb.rightArrowKey.wasPressedThisFrame
                || kb.wKey.wasPressedThisFrame || kb.aKey.wasPressedThisFrame
                || kb.sKey.wasPressedThisFrame || kb.dKey.wasPressedThisFrame
                || kb.enterKey.wasPressedThisFrame || kb.numpadEnterKey.wasPressedThisFrame
                || kb.cKey.wasPressedThisFrame || kb.xKey.wasPressedThisFrame
                || kb.escapeKey.wasPressedThisFrame))
                return true;
            var pad = Gamepad.current;
            if (pad != null && (pad.dpad.up.wasPressedThisFrame || pad.dpad.down.wasPressedThisFrame
                || pad.dpad.left.wasPressedThisFrame || pad.dpad.right.wasPressedThisFrame
                || pad.buttonSouth.wasPressedThisFrame || pad.buttonEast.wasPressedThisFrame
                || pad.buttonWest.wasPressedThisFrame || pad.buttonNorth.wasPressedThisFrame
                || pad.leftStick.ReadValue().sqrMagnitude > StickDeadzone * StickDeadzone))
                return true;
            return false;
        }

        /// <summary>
        /// Fallback snapshot builder if native <c>ffxu_items_state</c> is unavailable or its record failed to parse.
        /// Display only (lane B29): it knows neither the game's focus, cursor nor usability, so it is never input-ready
        /// and has no focused list, and the driver and the click handlers refuse it.
        /// </summary>
        internal static void PopulateFallback(Snapshot s, ItemsState dst)
        {
            dst.Clear();
            dst.Update = s.Update;
            dst.Flags = ItemsState.FlagOpen;
            dst.Focus = ItemsFocus.Transition;
            dst.ListView = ItemsListView.Items;
            dst.BarCount = 4;
            dst.BarCursor = -1;
            dst.ListColumns = 2;
            dst.ListVisibleRows = ItemsModel.MaxVisibleTwoColRows;
            int maxSlot = 0;
            foreach (var item in s.Save.Items)
            {
                if (item.Slot >= ItemsState.MaxItems) continue;
                dst.Items[item.Slot] = new ItemsListEntry { Id = item.Id, Count = item.Count, Usable = 1 };
                if (item.Slot + 1 > maxSlot) maxSlot = item.Slot + 1;
            }
            dst.ListTotal = maxSlot;
            dst.ListRows = (maxSlot + 1) / 2;
            dst.ListCursor = -1;
        }

        private sealed class GridSlot
        {
            internal readonly VisualElement Root;
            internal readonly Label Mark, Name, Count, Badge;
            internal readonly ItemIconElement Icon;
            internal int FlatIndex = -1;
            internal int TouchId = -1;

            internal GridSlot(VisualElement parent, int index)
            {
                Root = new VisualElement { name = "items-cell-" + index };
                Root.AddToClassList("items-cell");
                parent.Add(Root);

                Mark = Ui.Label(Root, "items-cell-mark", "");
                Icon = new ItemIconElement();
                Root.Add(Icon);
                Name = Ui.Label(Root, "items-cell-name", "");
                Badge = Ui.Label(Root, "items-cell-badge", "");
                Ui.Show(Badge, false);
                Count = Ui.Label(Root, "items-cell-count", "");
            }
        }

        private sealed class GearSlot
        {
            internal readonly VisualElement Root;
            internal readonly Label Mark, Kind, Equipped, Name, Owner, Abilities, Badge;
            internal int RowIndex = -1;
            internal int TouchId = -1;

            internal GearSlot(VisualElement parent, int index)
            {
                Root = new VisualElement { name = "items-gear-" + index };
                Root.AddToClassList("items-gear-row");
                parent.Add(Root);

                Mark = Ui.Label(Root, "items-gear-mark", "");
                Kind = Ui.Label(Root, "items-gear-kind", "");
                Equipped = Ui.Label(Root, "items-gear-eq", "E");
                Ui.Show(Equipped, false);
                Name = Ui.Label(Root, "items-gear-name", "");
                Owner = Ui.Label(Root, "items-gear-owner", "");
                Abilities = Ui.Label(Root, "items-gear-abilities", "");
                Badge = Ui.Label(Root, "items-cell-badge", "");
                Ui.Show(Badge, false);
            }
        }

        private sealed class TargetSlot
        {
            internal readonly VisualElement Root, HpFill, MpFill;
            internal readonly Label Mark, Name, KoBadge, HpText, MpText;
            internal int RowIndex = -1;
            internal int TouchId = -1;

            internal TargetSlot(VisualElement parent, int index)
            {
                Root = new VisualElement { name = "items-target-" + index };
                Root.AddToClassList("items-target-row");
                parent.Add(Root);

                var top = new VisualElement();
                top.AddToClassList("items-target-row-top");
                Root.Add(top);

                Mark = Ui.Label(top, "items-target-mark", "");
                Name = Ui.Label(top, "items-target-name", "");
                KoBadge = Ui.Label(top, "items-target-ko-badge", "KO");
                Ui.Show(KoBadge, false);

                var bars = new VisualElement();
                bars.AddToClassList("items-target-bars");
                Root.Add(bars);

                var hpCol = new VisualElement();
                hpCol.AddToClassList("items-target-stat");
                bars.Add(hpCol);
                HpText = Ui.Label(hpCol, "items-target-stat-text", "");
                var hpTrack = new VisualElement();
                hpTrack.AddToClassList("items-target-bar-track");
                hpCol.Add(hpTrack);
                HpFill = new VisualElement();
                HpFill.AddToClassList("items-target-hp-fill");
                hpTrack.Add(HpFill);

                var mpCol = new VisualElement();
                mpCol.AddToClassList("items-target-stat");
                bars.Add(mpCol);
                MpText = Ui.Label(mpCol, "items-target-stat-text", "");
                var mpTrack = new VisualElement();
                mpTrack.AddToClassList("items-target-bar-track");
                mpCol.Add(mpTrack);
                MpFill = new VisualElement();
                MpFill.AddToClassList("items-target-mp-fill");
                mpTrack.Add(MpFill);
            }
        }

        private sealed class UiTextAdapter : IItemsTextResolver
        {
            private UiText? _text;
            private Snapshot? _snapshot;

            internal void Bind(UiText text, Snapshot snapshot)
            {
                _text = text;
                _snapshot = snapshot;
            }

            public string Raw(byte[] bytes) => _text != null && bytes.Length > 0 ? _text.Raw(bytes) : "";
            public string Kernel(int id) => _text != null ? _text.Kernel(id) : "";
            public string KernelHelp(int id) => _text != null ? _text.KernelHelp(id) : "";
            public string GearName(long record) => _text != null ? _text.GearName(record) : "";
            public string Member(int chrId) => _text != null && _snapshot != null ? _text.Member(_snapshot, chrId) : $"#{chrId}";
            public int IconOf(int itemId) => ItemIcons.IconOf(itemId);
        }
    }
}
