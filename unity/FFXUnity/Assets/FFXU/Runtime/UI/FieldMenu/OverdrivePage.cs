#nullable enable
using System;
using System.Diagnostics;
using FFXU.Api;
using FFXU.Interop;
using FFXU.Runtime.Looks;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace FFXU.Runtime.UI.FieldMenu
{
    /// <summary>
    /// Triangle › Overdrive page (<c>MainMask</c> bit 21, <c>TkMenuCtrlLimit</c>, lane B162).
    /// <para>
    /// Draws the complete Overdrive page in both Remastered and Classic looks with B150's member strip on top:
    /// Overdrive gauge and current mode header, two-tab bar (Overdrives / Overdrive Modes), the full 17-mode grid
    /// showing learned modes, the equipped mode, and progress bars toward learning unlearned modes, plus the
    /// character's Overdrives (or Yuna's Aeons / Kimahri's Ronso Rages) list. Clicking any learned mode selects it
    /// through the game's own inputs via <see cref="OverdriveDriver"/> (lane B29).
    /// </para>
    /// </summary>
    internal sealed class OverdrivePage : IFieldMenuPage
    {
        private readonly VisualElement _layer, _panel, _stripSlot;
        private readonly Label _title, _categoryBadge, _countBadge;
        private readonly Label _gaugeVal, _equippedBadge;
        private readonly VisualElement _gaugeFill, _tabBar, _body;
        private readonly Button[] _tabButtons = new Button[2];

        private readonly VisualElement _bodyRow, _gridHost, _modesGrid, _techsGrid;
        private readonly MenuScrollBar _scrollBar;
        private readonly Label _scrollLabel, _emptyNote;
        private readonly ModeCard[] _modeCards = new ModeCard[OverdriveMenuState.MaxModes];
        private readonly TechCell[] _techCells = new TechCell[OverdriveMenuState.MaxTechs];

        private readonly Label _helpLabel, _hintLabel;
        private readonly Button _backBtn;

        private readonly OverdriveMenuState _state = new();
        private readonly OverdriveMenuState _navState = new();
        private readonly OverdrivePageModel _model = new();
        private readonly OverdriveDriver _driver = new();
        private readonly StatusPage.UiTextBridge _textBridge = new();
        private byte[] _buffer = new byte[4096];
        private byte[] _navBuffer = new byte[4096];
        private MenuNavRepeat _navRepeat;
        private bool _navActive;
        private bool _navWaitRelease;
        private int _confirmTakenFrame = -1;

        private const byte TapUp = 1 << 0, TapDown = 1 << 1, TapLeft = 1 << 2, TapRight = 1 << 3;
        private const byte TapConfirm = 1 << 4, TapCancel = 1 << 5;
        private const byte TapNav = TapUp | TapDown | TapLeft | TapRight;
        private const byte TapAll = TapNav | TapConfirm | TapCancel;
        private const float ModeLinePixels = 47f;
        private const float ModeLinePixelsCompact = 38f;
        private const float TechLinePixels = 39f;
        private const float TechLinePixelsCompact = 31f;

        private bool _sectionOpen;
        private bool _visible;
        private int _inspectedModeId = -1;
        private int _hoveredModeId = -1;
        private int _hoveredTechIndex = -1;
        private int _lastFocusKey = -1;
        private byte _lastChrId = 0xff;
        private int _lastActiveTab = -1;
        private int _scrollOverride = -1;
        private int _fitModeLines = 6;
        private int _fitTechLines = 7;
        private ListWindow _window;
        private ulong _lastChangeKey;
        private bool _hasChangeKey;
        private bool _lastClassic;
        private bool _lastCompact;
        private OverdriveMenuState? _lastState;
        private Snapshot? _lastSnap;
        private IStatusOverdriveText? _lastText;
        private GameHost? _lastHost;
        private byte _ownedTapMask;

        /// <summary>Main-thread cost hooks for self-checks (stopwatch ticks per Render / Pump call).</summary>
        internal static Action<long>? RenderCost;
        internal static Action<long>? PumpCost;

        public int Bit => 21;
        public string Title => "Overdrive";
        public bool Open => _visible;
        public MenuList? Rows => null;
        /// <summary>Lane B150/B162: hosts the member strip atop the Overdrive page (L1/R1 switches member).</summary>
        public VisualElement? StripHost => _stripSlot;
        public bool HasOwnBackButton => true;

        internal OverdriveMenuState State => _state;
        internal OverdrivePageModel Model => _model;
        internal OverdriveDriver Driver => _driver;
        internal Rect PanelBounds => _panel.worldBound;
        internal bool ClassicClassActive => _layer.ClassListContains(StatusOverdriveTheme.ClassicClass);
        internal bool CompactClassActive => _layer.ClassListContains(StatusOverdriveTheme.CompactClass);
        internal Button BackButton => _backBtn;
        internal Button TabButton(int index) => _tabButtons[index];
        internal Label HelpLabelForTest => _helpLabel;
        internal int HoveredModeIdForTest => _hoveredModeId;
        internal int HoveredTechIndexForTest => _hoveredTechIndex;
        internal void SetHoverModeForTest(int cardIndex) => OnModeHoverEnter(cardIndex);
        internal void ClearHoverModeForTest() => ClearModeHover();
        internal void SetHoverTechForTest(int techIndex) => OnTechHoverEnter(techIndex);
        internal void ClearHoverTechForTest() => ClearTechHover();
        internal ListWindow WindowForTest => _window;
        internal void ScrollForTest(int deltaLines) => StepScroll(deltaLines);
        internal void SeekForTest(int line) => SeekLine(line);
        internal void SetFitLinesForTest(int modeLines, int techLines)
        {
            _fitModeLines = Math.Max(1, modeLines);
            _fitTechLines = Math.Max(1, techLines);
            _hasChangeKey = false;
        }

        internal bool ClickTabForTest(int tab)
        {
            if (!_visible) return false;
            ClearAllHover();
            return _driver.ClickTab(tab, _state, Time.realtimeSinceStartupAsDouble);
        }
        internal bool ClickModeForTest(int gameListIndex, byte modeId)
        {
            if (!_visible) return false;
            ClearAllHover();
            return _driver.ClickMode(gameListIndex, modeId, _state, Time.realtimeSinceStartupAsDouble);
        }
        internal bool ClickBackForTest()
        {
            if (!_visible) return false;
            ClearAllHover();
            return _driver.RequestCancel(_state, Time.realtimeSinceStartupAsDouble);
        }
        internal bool LayoutNavActive => _navActive;

        /// <summary>
        /// Pure rule (lane B293): whether arrow/pad directions should be routed through FFXU's 17-mode layout
        /// instead of the game's packed learned-only <c>LIMIT_WINDOW2</c> grid.
        /// </summary>
        public static bool ShouldUseLayoutNav(OverdriveMenuState? s) =>
            s != null && s.Open && !s.IsFallback && !s.IsAeon
            && s.Focus == OverdriveFocus.ModesList && s.LearnedModeCount > 0;

        /// <summary>
        /// Resolves a directional press over FFXU's 2-column 17-mode grid to the target mode's game list index
        /// (<see cref="OverdriveModeRecord.GameListIndex"/>), or <c>-1</c> if no learned mode lies in that direction.
        /// </summary>
        public static int ResolveLayoutMove(OverdriveMenuState? state, int currentGameIndex, MenuNavDirection direction)
        {
            if (state == null || direction == MenuNavDirection.None) return -1;
            int total = Math.Min((int)state.ModeCount, OverdriveMenuState.MaxModes);
            if (total <= 0) return -1;
            Span<MenuNavSlot> slots = stackalloc MenuNavSlot[OverdriveMenuState.MaxModes];
            int count = 0;
            for (int i = 0; i < total; i++)
            {
                var r = state.Modes[i];
                if (!r.Learned || r.GameListIndex < 0) continue;
                slots[count++] = new MenuNavSlot(r.GameListIndex, i % 2, i / 2);
            }
            return MenuLayoutNav.FindTarget(slots.Slice(0, count), currentGameIndex, direction);
        }

        /// <summary>
        /// Called right before <see cref="GameInput.Poll"/> (via <see cref="FieldMenuView.SyncHorizontalNav"/>) so
        /// raw arrow keys never leak into <c>LIMIT_WINDOW2</c>'s packed grid order while Set Mode is focused.
        /// </summary>
        internal bool SyncLayoutNav(Snapshot s, FfxGame game, bool blocked, double now)
        {
            if (blocked || (s.Menus.MainMask & (1u << Bit)) == 0)
            {
                ResetLayoutNav();
                return false;
            }
            int n = game.OverdriveMenuState(ref _navBuffer);
            if (n <= 0 || !_navState.Parse(_navBuffer, n) || !ShouldUseLayoutNav(_navState))
            {
                ResetLayoutNav();
                return false;
            }

            // Review fix (B293): a layout move walks the game's cursor through the modes between (one tap per grid step,
            // a few updates apart), so a raw Confirm in that window would equip a mode the player never saw lit. While a
            // walk is in flight, Confirm is FFXU's: walk on to the drawn highlight, then confirm there.
            if (_driver.FocusedModeTarget >= 0 && GameInput.ConfirmPressedThisFrame() && TakeConfirmDuringWalk(_navState, now))
            {
                GameInput.WithholdConfirmPress();
                _confirmTakenFrame = Time.frameCount;
            }

            var held = GameInput.ReadHeldDirection();
            if (!_navActive)
            {
                _navActive = true;
                _navRepeat.Reset();
                _navWaitRelease = held != MenuNavDirection.None;
            }
            if (_navWaitRelease)
            {
                if (held == MenuNavDirection.None) _navWaitRelease = false;
                return true;
            }

            var step = MenuLayoutNav.StepRepeat(ref _navRepeat, held, now);
            if (step != MenuNavDirection.None)
                ApplyLayoutDirection(_navState, step, now);
            return true;
        }

        /// <summary>
        /// Turns a Confirm pressed while a layout walk is in flight into "walk to the drawn highlight, then confirm"
        /// (the driver's click-to-equip goal). False when no walk is in flight or the target mode is unknown.
        /// </summary>
        internal bool TakeConfirmDuringWalk(OverdriveMenuState st, double now)
        {
            int target = _driver.FocusedModeTarget;
            if (target < 0 || !ShouldUseLayoutNav(st)) return false;
            int total = Math.Min((int)st.ModeCount, OverdriveMenuState.MaxModes);
            for (int i = 0; i < total; i++)
            {
                var r = st.Modes[i];
                if (r.Learned && r.GameListIndex == target)
                    return _driver.ClickMode(target, r.ModeId, st, now, jump: false);
            }
            return false;
        }

        internal int StepLayoutDirectionForTest(MenuNavDirection direction, double now) =>
            ApplyLayoutDirection(_state, direction, now);

        internal int StepLayoutDirectionForTest(OverdriveMenuState state, MenuNavDirection direction, double now) =>
            ApplyLayoutDirection(state, direction, now);

        private int ApplyLayoutDirection(OverdriveMenuState st, MenuNavDirection direction, double now)
        {
            if (!ShouldUseLayoutNav(st) || direction == MenuNavDirection.None) return -1;
            if (_inspectedModeId >= 0)
            {
                _inspectedModeId = -1;
                _hasChangeKey = false;
            }
            int origin = _driver.FocusedModeTarget >= 0 ? _driver.FocusedModeTarget : st.ListCursor;
            int target = ResolveLayoutMove(st, origin, direction);
            if (target >= 0)
            {
                _driver.FocusMode(target, st, now);
                return target;
            }
            // No learned mode in that direction: stay put (cancel any pending mouse click-to-equip).
            if (_driver.Busy && _driver.FocusedModeTarget < 0) _driver.Clear();
            return -1;
        }

        internal void ResetLayoutNav()
        {
            _navActive = false;
            _navWaitRelease = false;
            _navRepeat.Reset();
        }

        internal OverdrivePage(VisualElement safe, Ui? ui)
        {
            _ = ui;
            _layer = new VisualElement { name = "overdrive-layer", pickingMode = PickingMode.Ignore };
            _layer.AddToClassList("so-layer");
            var sheet = Resources.Load<StyleSheet>(StatusOverdriveTheme.StylesheetResource);
            if (sheet != null) _layer.styleSheets.Add(sheet);
            safe.Add(_layer);

            _layer.RegisterCallback<NavigationMoveEvent>(e => e.StopPropagation(), TrickleDown.TrickleDown);
            _layer.RegisterCallback<NavigationSubmitEvent>(e => e.StopPropagation(), TrickleDown.TrickleDown);
            _layer.RegisterCallback<NavigationCancelEvent>(e => e.StopPropagation(), TrickleDown.TrickleDown);

            _panel = Ui.Panel(_layer, "overdrive-panel");
            _panel.pickingMode = PickingMode.Position;
            _panel.AddToClassList("so-panel");
            _panel.AddToClassList("so-overdrive-panel");

            _stripSlot = new VisualElement { name = "overdrive-strip-slot" };
            _stripSlot.AddToClassList("so-strip-slot");
            _panel.Add(_stripSlot);

            // Header
            var header = new VisualElement { name = "overdrive-header" };
            header.AddToClassList("so-header");
            _panel.Add(header);

            var titleRow = new VisualElement();
            titleRow.AddToClassList("so-title-row");
            header.Add(titleRow);

            var titleGroup = new VisualElement();
            titleGroup.AddToClassList("so-title-group");
            titleRow.Add(titleGroup);
            _title = Ui.Label(titleGroup, "so-title", "Overdrive");
            _categoryBadge = Ui.Label(titleGroup, "so-badge", "");
            _countBadge = Ui.Label(titleRow, "so-badge", "");

            // Overdrive gauge & equipped mode strip
            var gaugeRow = new VisualElement();
            gaugeRow.AddToClassList("so-od-gauge-row");
            header.Add(gaugeRow);

            var gaugeWrap = new VisualElement();
            gaugeWrap.AddToClassList("so-od-gauge-wrap");
            gaugeRow.Add(gaugeWrap);
            var gaugeTop = new VisualElement();
            gaugeTop.AddToClassList("so-vital-top");
            gaugeWrap.Add(gaugeTop);
            Ui.Label(gaugeTop, "so-vital-label", "Gauge");
            _gaugeVal = Ui.Label(gaugeTop, "so-vital-val", "0 / 100");
            var track = new VisualElement();
            track.AddToClassList("so-bar-track");
            gaugeWrap.Add(track);
            _gaugeFill = new VisualElement();
            _gaugeFill.AddToClassList("so-bar-fill");
            _gaugeFill.AddToClassList("so-bar-od");
            track.Add(_gaugeFill);

            _equippedBadge = Ui.Label(gaugeRow, "so-badge", "");
            _equippedBadge.AddToClassList("so-badge-gold");

            // 2-tab bar (Overdrives / Overdrive Modes)
            _tabBar = new VisualElement { name = "overdrive-tabs" };
            _tabBar.AddToClassList("so-od-tabs");
            header.Add(_tabBar);
            for (int i = 0; i < 2; i++)
            {
                int tabIndex = i;
                var btn = new Button(() => OnTabClick(tabIndex))
                {
                    name = "overdrive-tab-" + i,
                    text = i == 0 ? "Overdrives" : "Overdrive Modes",
                    focusable = false,
                };
                btn.AddToClassList("so-tab-btn");
                _tabBar.Add(btn);
                _tabButtons[i] = btn;
            }
            _scrollLabel = Ui.Label(_tabBar, "so-scroll-label", "");

            // Body (windowed 2-column grid of modes or techniques + shared MenuScrollBar)
            _body = new VisualElement { name = "overdrive-body" };
            _body.AddToClassList("so-od-body");
            _body.RegisterCallback<WheelEvent>(OnBodyWheel);
            _panel.Add(_body);

            _bodyRow = new VisualElement { name = "overdrive-body-row" };
            _bodyRow.AddToClassList("so-list-row");
            _body.Add(_bodyRow);

            _gridHost = new VisualElement { name = "overdrive-grid-host" };
            _gridHost.AddToClassList("so-list-host");
            _bodyRow.Add(_gridHost);

            _modesGrid = new VisualElement { name = "overdrive-modes-grid" };
            _modesGrid.AddToClassList("so-modes-grid");
            _modesGrid.RegisterCallback<PointerLeaveEvent>(_ => ClearModeHover());
            _gridHost.Add(_modesGrid);
            for (int i = 0; i < _modeCards.Length; i++)
                _modeCards[i] = new ModeCard(_modesGrid, i, OnModeClick, OnModeHoverEnter, OnModeHoverLeave);

            _techsGrid = new VisualElement { name = "overdrive-techs-grid" };
            _techsGrid.AddToClassList("so-modes-grid");
            _techsGrid.RegisterCallback<PointerLeaveEvent>(_ => ClearTechHover());
            _gridHost.Add(_techsGrid);
            for (int i = 0; i < _techCells.Length; i++)
                _techCells[i] = new TechCell(_techsGrid, i, OnTechClick, OnTechHoverEnter, OnTechHoverLeave);

            _emptyNote = Ui.Label(_gridHost, "so-muted", "");
            Ui.Show(_emptyNote, false);

            _scrollBar = new MenuScrollBar(_bodyRow, "overdrive-scroll-track", "so-scroll-track",
                "so-scroll-thumb", SeekLine);
            _bodyRow.RegisterCallback<GeometryChangedEvent>(_ => FitList());

            // Help box
            var helpBox = new VisualElement { name = "overdrive-help-box" };
            helpBox.AddToClassList("so-help-box");
            _panel.Add(helpBox);
            _helpLabel = Ui.Label(helpBox, "so-help-text", "");

            // Footer
            var footer = new VisualElement { name = "overdrive-footer" };
            footer.AddToClassList("so-footer");
            _panel.Add(footer);
            _hintLabel = Ui.Label(footer, "so-hint", "");
            var btns = new VisualElement();
            btns.AddToClassList("so-footer-btns");
            footer.Add(btns);
            _backBtn = new Button(OnBackClick) { name = "overdrive-back-btn", text = "Back", focusable = false };
            _backBtn.AddToClassList("so-btn");
            btns.Add(_backBtn);

            SyncLook();
            Ui.Show(_layer, false);
        }

        public void Show(bool show)
        {
            _sectionOpen = show;
            if (!show)
            {
                _visible = false;
                _hasChangeKey = false;
                _inspectedModeId = -1;
                _hoveredModeId = -1;
                _hoveredTechIndex = -1;
                _lastFocusKey = -1;
                _lastChrId = 0xff;
                _lastActiveTab = -1;
                _scrollOverride = -1;
                _window = default;
                _lastState = null;
                _lastSnap = null;
                _lastText = null;
                ResetLayoutNav();
                _driver.Reset();
                ClearOwnedTaps(_lastHost, TapAll);
                _state.Clear();
                Ui.Show(_layer, false);
            }
        }

        public void SyncLook()
        {
            _layer.EnableInClassList(StatusOverdriveTheme.ClassicClass, LiveLook.Classic);
            _hasChangeKey = false;
        }

        public void Render(Snapshot s, UiText text) => Render(s, null, text);

        public void Render(Snapshot s, FfxGame? game, UiText text)
        {
            if (!_sectionOpen && !_visible) return;
            if (RenderCost == null) { RenderCore(s, game, text); return; }
            long t0 = Stopwatch.GetTimestamp();
            RenderCore(s, game, text);
            RenderCost(Stopwatch.GetTimestamp() - t0);
        }

        private void RenderCore(Snapshot s, FfxGame? game, UiText text)
        {
            if (!_sectionOpen)
            {
                if (_visible) { _visible = false; Ui.Show(_layer, false); }
                return;
            }

            bool parsed = false;
            if (game != null)
            {
                int n = game.OverdriveMenuState(ref _buffer);
                if (n > 0) parsed = _state.Parse(_buffer, n);
            }
            if (!parsed) OverdriveMenuState.PopulateFallback(s, _state);

            if (!_state.Open || _state.ChrId >= 18)
            {
                if (_visible) { _visible = false; Ui.Show(_layer, false); }
                return;
            }

            _textBridge.Text = text;
            bool classic = LiveLook.Classic;
            bool compact = IsCompactViewport();
            Present(_state, s, _textBridge, classic, compact);
        }

        internal void RenderStagedForTest(OverdriveMenuState state, Snapshot? snapshot, IStatusOverdriveText text, bool classic, bool compact = false)
        {
            _sectionOpen = state.Open;
            if (!state.Open) { _visible = false; _hoveredModeId = -1; _hoveredTechIndex = -1; _lastState = null; Ui.Show(_layer, false); return; }
            Present(state, snapshot, text, classic, compact);
        }

        private void Present(OverdriveMenuState st, Snapshot? snap, IStatusOverdriveText text, bool classic, bool compact)
        {
            if (!_visible)
            {
                _visible = true;
                Ui.Show(_layer, true);
                _hasChangeKey = false;
            }

            _layer.EnableInClassList(StatusOverdriveTheme.ClassicClass, classic);
            _layer.EnableInClassList(StatusOverdriveTheme.CompactClass, compact);
            _lastClassic = classic;
            _lastCompact = compact;
            _lastState = st;
            _lastSnap = snap;
            _lastText = text;

            int activeTab = st.Focus == OverdriveFocus.ModesList ? 1
                : (st.Focus == OverdriveFocus.OverdrivesList ? 0 : (st.BarCursor == 1 ? 1 : 0));
            if (st.ChrId != _lastChrId || activeTab != _lastActiveTab)
            {
                _lastChrId = st.ChrId;
                _lastActiveTab = activeTab;
                _hoveredModeId = -1;
                _hoveredTechIndex = -1;
            }

            int focusKey = (st.ChrId << 16) | ((int)st.Focus << 12) | ((st.BarCursor & 0xf) << 8)
                | (st.ListCursor & 0xff);
            if (focusKey != _lastFocusKey)
            {
                _lastFocusKey = focusKey;
                _scrollOverride = -1;
                _inspectedModeId = -1;
                _hoveredModeId = -1;
                _hoveredTechIndex = -1;
            }

            int effectiveModeId = activeTab == 1
                ? (_hoveredModeId >= 0 ? _hoveredModeId : _inspectedModeId)
                : -1;
            int effectiveTechIdx = activeTab == 0 ? _hoveredTechIndex : -1;

            ulong key = OverdrivePageModel.ChangeKey(st, snap, classic, compact, effectiveModeId, effectiveTechIdx)
                ^ ((ulong)(uint)(_scrollOverride + 2) * 1099511628211UL)
                ^ ((ulong)(uint)(_fitModeLines * 31 + _fitTechLines) * 14695981039346656037UL);
            if (_hasChangeKey && key == _lastChangeKey) return;
            _lastChangeKey = key;
            _hasChangeKey = true;

            _model.Build(st, snap, text, effectiveModeId, effectiveTechIdx);

            Ui.Text(_title, _model.Title);
            Ui.Text(_categoryBadge, _model.CategoryName);
            Ui.Show(_categoryBadge, !string.IsNullOrEmpty(_model.CategoryName));
            Ui.Text(_countBadge, _model.ModeCountBadge);

            Ui.Text(_gaugeVal, _model.LimitText);
            _gaugeFill.style.width = Length.Percent(_model.LimitRatio * 100f);
            _gaugeFill.EnableInClassList("so-bar-od-full", _model.LimitFull);
            Ui.Text(_equippedBadge, _model.IsAeon ? "Aeon" : $"Mode: {_model.SelectedModeName}");

            // Tabs
            _tabBar.EnableInClassList("so-od-tabs-focused", _model.BarFocused);
            for (int i = 0; i < 2; i++)
            {
                var btn = _tabButtons[i];
                btn.text = _model.TabLabels[i];
                bool active = _model.ActiveTab == i;
                bool focused = _model.BarFocused && st.BarCursor == i;
                btn.EnableInClassList("so-tab-active", active && !focused);
                btn.EnableInClassList("so-tab-focused", focused);
            }

            // Body view: Modes (tab 1) vs Overdrives/Aeons (tab 0)
            bool showModes = _model.ActiveTab == 1;
            _body.EnableInClassList("so-od-body-focused", _model.ModesFocused || _model.TechsFocused);
            Ui.Show(_modesGrid, showModes);
            Ui.Show(_techsGrid, !showModes);

            if (showModes)
            {
                bool empty = _model.Modes.Count == 0;
                Ui.Show(_emptyNote, empty);
                if (empty) Ui.Text(_emptyNote, _model.IsAeon ? "Aeons do not use Overdrive Modes." : "No Overdrive Modes available.");
                int focusedIdx = -1;
                for (int i = 0; i < _model.Modes.Count; i++)
                    if (_model.Modes[i].Focused) { focusedIdx = i; break; }
                int prefFirst = _scrollOverride >= 0 ? _scrollOverride : _window.FirstLine;
                _window = ListWindow.Compute(_model.Modes.Count, 2, _fitModeLines, prefFirst, focusedIdx,
                    pinCursor: _scrollOverride < 0 && focusedIdx >= 0);
                int start = _window.FirstItem;
                int count = _window.ItemCount;
                for (int i = 0; i < _modeCards.Length; i++)
                {
                    if (i < count && start + i < _model.Modes.Count)
                        _modeCards[i].Present(_model.Modes[start + i], start + i);
                    else
                        _modeCards[i].Hide();
                }
            }
            else
            {
                bool empty = _model.Techs.Count == 0;
                Ui.Show(_emptyNote, empty);
                if (empty) Ui.Text(_emptyNote, _model.IsYunaAeons ? "No Aeons unlocked." : "No Overdrives learned.");
                int focusedIdx = -1;
                for (int i = 0; i < _model.Techs.Count; i++)
                    if (_model.Techs[i].Focused) { focusedIdx = i; break; }
                int prefFirst = _scrollOverride >= 0 ? _scrollOverride : _window.FirstLine;
                _window = ListWindow.Compute(_model.Techs.Count, 2, _fitTechLines, prefFirst, focusedIdx,
                    pinCursor: _scrollOverride < 0 && focusedIdx >= 0);
                int start = _window.FirstItem;
                int count = _window.ItemCount;
                for (int i = 0; i < _techCells.Length; i++)
                {
                    if (i < count && start + i < _model.Techs.Count)
                        _techCells[i].Present(_model.Techs[start + i], start + i);
                    else
                        _techCells[i].Hide();
                }
            }
            _scrollBar.Apply(_window);
            Ui.Text(_scrollLabel, _window.ItemRangeText());

            Ui.Text(_helpLabel, string.IsNullOrEmpty(_model.HelpLine) ? " " : _model.HelpLine);
            Ui.Hint(_hintLabel, _model.Hint);
            _backBtn.text = _model.BackLabel;
        }

        public void Pump(GameHost host, Snapshot s, bool blocked, double now)
        {
            if (!_sectionOpen && !_visible && !_driver.Busy && _ownedTapMask == 0) return;
            if (PumpCost == null) { PumpCore(host, s, blocked, now); return; }
            long t0 = Stopwatch.GetTimestamp();
            PumpCore(host, s, blocked, now);
            PumpCost(Stopwatch.GetTimestamp() - t0);
        }

        private void PumpCore(GameHost host, Snapshot s, bool blocked, double now)
        {
            _lastHost = host;
            bool menuOpen = _visible && _sectionOpen && s.Save.Valid && !s.World.Battle && !s.World.MapLoading
                && !s.World.MapChange && !s.World.SceneLoading && !SaveLoadView.MachineShowsScreen(s.Menus.SaveState)
                && !s.Menus.EscMenu && (s.Menus.MainMask & (1u << Bit)) != 0 && _state.Open && !_state.IsFallback;
            bool effectiveBlocked = blocked || host.Captured || RoomMap.MapView.Active || StateOverlay.FullOpen;
            // The Confirm the layout walk took this frame (SyncLayoutNav) is the goal's own, not a player override.
            bool confirmTaken = _confirmTakenFrame == Time.frameCount;
            bool playerActed = !effectiveBlocked && (_driver.Busy || _ownedTapMask != 0 || _inspectedModeId >= 0)
                && (_navActive ? PlayerPressedNonDirectionalNavKey(confirmTaken) : PlayerPressedNavKey());
            if (playerActed && _inspectedModeId >= 0)
            {
                _inspectedModeId = -1;
                _hasChangeKey = false;
            }
            if (!menuOpen || effectiveBlocked)
                ClearOwnedTaps(host, TapAll);
            else if (playerActed)
                ClearOwnedTaps(host, TapNav);

            int scan = _driver.NextScan(_state, menuOpen, effectiveBlocked, playerActed, now, out bool quiet);
            if (scan != 0)
            {
                RecordOwnedTap(host, scan);
                host.TapUpdates(scan, 2, quiet);
            }
        }

        private void RecordOwnedTap(GameHost host, int scan)
        {
            _lastHost = host;
            if (scan == OverdriveDriver.ScanUp) _ownedTapMask |= TapUp;
            else if (scan == OverdriveDriver.ScanDown) _ownedTapMask |= TapDown;
            else if (scan == OverdriveDriver.ScanLeft) _ownedTapMask |= TapLeft;
            else if (scan == OverdriveDriver.ScanRight) _ownedTapMask |= TapRight;
            else if (scan == OverdriveDriver.ScanConfirm) _ownedTapMask |= TapConfirm;
            else if (scan == OverdriveDriver.ScanCancel) _ownedTapMask |= TapCancel;
        }

        private void ClearOwnedTaps(GameHost? host, byte clearMask)
        {
            byte toClear = (byte)(_ownedTapMask & clearMask);
            if (toClear == 0) return;
            _ownedTapMask = (byte)(_ownedTapMask & ~toClear);
            var h = host ?? _lastHost;
            if (h == null) return;
            if ((toClear & TapUp) != 0) h.ClearTap(OverdriveDriver.ScanUp);
            if ((toClear & TapDown) != 0) h.ClearTap(OverdriveDriver.ScanDown);
            if ((toClear & TapLeft) != 0) h.ClearTap(OverdriveDriver.ScanLeft);
            if ((toClear & TapRight) != 0) h.ClearTap(OverdriveDriver.ScanRight);
            if ((toClear & TapConfirm) != 0) h.ClearTap(OverdriveDriver.ScanConfirm);
            if ((toClear & TapCancel) != 0) h.ClearTap(OverdriveDriver.ScanCancel);
        }

        private void OnTabClick(int tab)
        {
            if (!_visible || _state.IsFallback) return;
            _inspectedModeId = -1;
            _hoveredModeId = -1;
            _hoveredTechIndex = -1;
            _hasChangeKey = false;
            _driver.ClickTab(tab, _state, Time.realtimeSinceStartupAsDouble);
        }

        private void OnModeHoverEnter(int cardIndex)
        {
            if (!_visible || (uint)cardIndex >= (uint)_model.Modes.Count) return;
            int modeId = _model.Modes[cardIndex].ModeId;
            if (modeId == _hoveredModeId) return;
            _hoveredModeId = modeId;
            RefreshHover();
        }

        private void OnModeHoverLeave(int cardIndex)
        {
            if (_hoveredModeId < 0) return;
            if ((uint)cardIndex < (uint)_model.Modes.Count && _model.Modes[cardIndex].ModeId != _hoveredModeId) return;
            ClearModeHover();
        }

        private void ClearModeHover()
        {
            if (_hoveredModeId < 0) return;
            _hoveredModeId = -1;
            RefreshHover();
        }

        private void OnTechHoverEnter(int techIndex)
        {
            if (!_visible || (uint)techIndex >= (uint)_model.Techs.Count) return;
            if (techIndex == _hoveredTechIndex) return;
            _hoveredTechIndex = techIndex;
            RefreshHover();
        }

        private void OnTechHoverLeave(int techIndex)
        {
            if (_hoveredTechIndex != techIndex) return;
            ClearTechHover();
        }

        private void ClearTechHover()
        {
            if (_hoveredTechIndex < 0) return;
            _hoveredTechIndex = -1;
            RefreshHover();
        }

        private void ClearAllHover()
        {
            if (_hoveredModeId < 0 && _hoveredTechIndex < 0) return;
            _hoveredModeId = -1;
            _hoveredTechIndex = -1;
            RefreshHover();
        }

        private void RefreshHover()
        {
            _hasChangeKey = false;
            if (_visible && _lastState != null && _lastText != null)
                Present(_lastState, _lastSnap, _lastText, _lastClassic, _lastCompact);
        }

        private void OnModeClick(int cardIndex)
        {
            if (!_visible || _state.IsFallback || (uint)cardIndex >= (uint)_model.Modes.Count) return;
            var item = _model.Modes[cardIndex];
            if (item.Learned && item.GameListIndex >= 0)
            {
                _inspectedModeId = -1;
                _hoveredModeId = -1;
                _hoveredTechIndex = -1;
                RefreshHover();
                _driver.ClickMode(item.GameListIndex, item.ModeId, _state, Time.realtimeSinceStartupAsDouble);
            }
            else
            {
                // Unlearned mode: inspect its description & learning progress in the help box (no invalid input).
                _inspectedModeId = item.ModeId;
                _hoveredModeId = -1;
                RefreshHover();
            }
        }

        private void OnTechClick(int techIndex)
        {
            if (!_visible || _state.IsFallback || (uint)techIndex >= (uint)_model.Techs.Count) return;
            _inspectedModeId = -1;
            ClearAllHover();
            _driver.ClickTech(techIndex, _state, Time.realtimeSinceStartupAsDouble);
        }

        private void FitList()
        {
            float layer = _layer.contentRect.height, panel = _panel.layout.height, content = _bodyRow.layout.height;
            float avail;
            if (layer > 1f && panel > 1f && !float.IsNaN(content))
                avail = Math.Max(content, Math.Min(680f, layer * (_lastCompact ? 0.96f : 0.94f)) - (panel - content));
            else
                avail = _bodyRow.contentRect.height;
            if (!(avail > 1f)) return;
            float modePitch = _lastCompact ? ModeLinePixelsCompact : ModeLinePixels;
            float techPitch = _lastCompact ? TechLinePixelsCompact : TechLinePixels;
            int fitMode = ListWindow.FitLines(avail, modePitch, 1, (OverdriveMenuState.MaxModes + 1) / 2);
            int fitTech = ListWindow.FitLines(avail, techPitch, 1, (OverdriveMenuState.MaxTechs + 1) / 2);
            if (fitMode == _fitModeLines && fitTech == _fitTechLines) return;
            _fitModeLines = fitMode;
            _fitTechLines = fitTech;
            _hasChangeKey = false;
        }

        private void StepScroll(int deltaLines)
        {
            if (!_visible || !_window.CanScroll) return;
            int cur = _scrollOverride >= 0 ? _scrollOverride : _window.FirstLine;
            SeekLine(ListWindow.Step(cur, deltaLines, _window.TotalLines, _window.VisibleLines));
        }

        private void SeekLine(int line)
        {
            if (!_visible || !_window.CanScroll) return;
            int clamped = ListWindow.Step(line, 0, _window.TotalLines, _window.VisibleLines);
            if (clamped == _scrollOverride) return;
            _scrollOverride = clamped;
            _hoveredModeId = -1;
            _hoveredTechIndex = -1;
            RefreshHover();
        }

        private void OnBodyWheel(WheelEvent e)
        {
            if (!_visible) return;
            e.StopPropagation();
            if (!_window.CanScroll || Math.Abs(e.delta.y) < 0.01f) return;
            StepScroll(e.delta.y > 0f ? 1 : -1);
        }

        private void OnBackClick()
        {
            if (!_visible || _state.IsFallback) return;
            _inspectedModeId = -1;
            _hoveredModeId = -1;
            _hoveredTechIndex = -1;
            _driver.RequestCancel(_state, Time.realtimeSinceStartupAsDouble);
        }

        private bool IsCompactViewport()
        {
            Rect tree = _panel.panel != null ? _panel.panel.visualTree.worldBound : default;
            float h = tree.height > 0f ? tree.height : Screen.height;
            float w = tree.width > 0f ? tree.width : Screen.width;
            return (h > 0f && h <= StatusOverdriveTheme.CompactViewportHeight)
                || (w > 0f && w <= StatusOverdriveTheme.CompactViewportWidth);
        }

        private static bool PlayerPressedNonDirectionalNavKey(bool confirmTaken)
        {
            if (PcMenuRouting.MouseBack) return true;
            var kb = FfxuKeys.ScreenKeyboard();
            if (kb != null && (kb.xKey.wasPressedThisFrame || kb.escapeKey.wasPressedThisFrame))
                return true;
            if (!confirmTaken && kb != null && (kb.enterKey.wasPressedThisFrame || kb.numpadEnterKey.wasPressedThisFrame
                || kb.cKey.wasPressedThisFrame))
                return true;
            var pad = FfxuKeys.ScreenPad();
            if (pad != null && (pad.buttonEast.wasPressedThisFrame
                || pad.leftShoulder.wasPressedThisFrame || pad.rightShoulder.wasPressedThisFrame))
                return true;
            if (!confirmTaken && pad != null && pad.buttonSouth.wasPressedThisFrame)
                return true;
            return false;
        }

        private static bool PlayerPressedNavKey()
        {
            if (PcMenuRouting.MouseBack) return true;
            var kb = FfxuKeys.ScreenKeyboard();
            if (kb != null && (kb.upArrowKey.wasPressedThisFrame || kb.downArrowKey.wasPressedThisFrame
                || kb.leftArrowKey.wasPressedThisFrame || kb.rightArrowKey.wasPressedThisFrame
                || kb.wKey.wasPressedThisFrame || kb.aKey.wasPressedThisFrame
                || kb.sKey.wasPressedThisFrame || kb.dKey.wasPressedThisFrame
                || kb.enterKey.wasPressedThisFrame || kb.numpadEnterKey.wasPressedThisFrame
                || kb.cKey.wasPressedThisFrame || kb.xKey.wasPressedThisFrame || kb.escapeKey.wasPressedThisFrame))
                return true;
            var pad = FfxuKeys.ScreenPad();
            if (pad != null && (pad.dpad.up.wasPressedThisFrame || pad.dpad.down.wasPressedThisFrame
                || pad.dpad.left.wasPressedThisFrame || pad.dpad.right.wasPressedThisFrame
                || pad.buttonSouth.wasPressedThisFrame || pad.buttonEast.wasPressedThisFrame
                || pad.leftShoulder.wasPressedThisFrame || pad.rightShoulder.wasPressedThisFrame
                || pad.leftStick.ReadValue().sqrMagnitude > 0.25f))
                return true;
            return false;
        }

        private sealed class ModeCard
        {
            internal readonly VisualElement Root;
            private readonly VisualElement _fill;
            private readonly Label _mark, _name, _prog;
            private int _modelIndex = -1;

            internal ModeCard(VisualElement parent, int index, Action<int> onClick, Action<int> onHoverEnter, Action<int> onHoverLeave)
            {
                Root = new VisualElement { name = "overdrive-mode-" + index };
                Root.AddToClassList("so-mode-card");
                Root.RegisterCallback<PointerEnterEvent>(_ => { if (_modelIndex >= 0) onHoverEnter(_modelIndex); });
                Root.RegisterCallback<PointerLeaveEvent>(_ => { if (_modelIndex >= 0) onHoverLeave(_modelIndex); });
                Root.RegisterCallback<ClickEvent>(e =>
                {
                    if (e.button != 0 || e.clickCount > 1 || _modelIndex < 0) return;
                    e.StopPropagation();
                    onClick(_modelIndex);
                });
                parent.Add(Root);

                var top = new VisualElement();
                top.AddToClassList("so-mode-top");
                Root.Add(top);

                var left = new VisualElement();
                left.AddToClassList("so-mode-left");
                top.Add(left);
                _mark = Ui.Label(left, "so-mode-mark", "");
                _name = Ui.Label(left, "so-mode-name", "");
                _prog = Ui.Label(top, "so-mode-prog", "");

                var track = new VisualElement();
                track.AddToClassList("so-bar-track");
                Root.Add(track);
                _fill = new VisualElement();
                _fill.AddToClassList("so-bar-fill");
                track.Add(_fill);
                Ui.Show(Root, false);
            }

            internal void Present(OverdriveModeItem item, int modelIndex)
            {
                _modelIndex = modelIndex;
                Ui.Show(Root, true);
                Ui.Text(_mark, item.Focused ? "▸" : (item.Selected ? "★" : ""));
                Ui.Text(_name, item.Name);
                Ui.Text(_prog, item.ProgressText);

                Root.EnableInClassList("so-mode-learned", item.Learned);
                Root.EnableInClassList("so-mode-selected", item.Selected);
                Root.EnableInClassList("so-mode-focused", item.Focused);
                Root.EnableInClassList("so-mode-unlearned", !item.Learned);

                _fill.style.width = Length.Percent(item.ProgressRatio * 100f);
                _fill.EnableInClassList("so-bar-mode-selected", item.Selected);
                _fill.EnableInClassList("so-bar-mode-learned", item.Learned && !item.Selected);
                _fill.EnableInClassList("so-bar-mode-progress", !item.Learned);
            }

            internal void Hide()
            {
                _modelIndex = -1;
                Ui.Show(Root, false);
            }
        }

        private sealed class TechCell
        {
            internal readonly VisualElement Root;
            private readonly Label _mark, _name;
            private int _modelIndex = -1;

            internal TechCell(VisualElement parent, int index, Action<int> onClick, Action<int> onHoverEnter, Action<int> onHoverLeave)
            {
                Root = new VisualElement { name = "overdrive-tech-" + index };
                Root.AddToClassList("so-tech-cell");
                Root.RegisterCallback<PointerEnterEvent>(_ => { if (_modelIndex >= 0) onHoverEnter(_modelIndex); });
                Root.RegisterCallback<PointerLeaveEvent>(_ => { if (_modelIndex >= 0) onHoverLeave(_modelIndex); });
                Root.RegisterCallback<ClickEvent>(e =>
                {
                    if (e.button != 0 || e.clickCount > 1 || _modelIndex < 0) return;
                    e.StopPropagation();
                    onClick(_modelIndex);
                });
                parent.Add(Root);
                _mark = Ui.Label(Root, "so-mode-mark", "");
                _name = Ui.Label(Root, "so-tech-name", "");
                Ui.Show(Root, false);
            }

            internal void Present(OverdriveTechItem item, int modelIndex)
            {
                _modelIndex = modelIndex;
                Ui.Show(Root, true);
                Ui.Text(_mark, item.Focused ? "▸" : "");
                Ui.Text(_name, item.Name);
                Root.EnableInClassList("so-tech-focused", item.Focused);
                Root.EnableInClassList("so-tech-gap", !item.Learned);
            }

            internal void Hide()
            {
                _modelIndex = -1;
                Ui.Show(Root, false);
            }
        }
    }
}
