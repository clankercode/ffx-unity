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
    /// Triangle › Status page (<c>MainMask</c> bit 6, <c>TkMenuCtrlStatus</c>, lane B162).
    /// <para>
    /// Draws the complete Status page in both Remastered and Classic looks with B150's member strip on top:
    /// HP/MP/AP/S.Lv/Overdrive vitals, grouped level-free stats with equipment bonuses, elemental affinities,
    /// active/auto/SOS statuses, status immunities and wards from armour, equipped weapon and armour with
    /// auto-abilities, learned abilities summary, and the game's Confirm-opened ability sub-pages.
    /// </para>
    /// </summary>
    internal sealed class StatusPage : IFieldMenuPage
    {
        private readonly VisualElement _layer, _panel, _stripSlot;
        private readonly Label _title, _slvBadge, _modeBadge;
        private readonly VisualElement _mainBody, _subBody, _gearCard, _abilitiesStrip;

        // Vitals
        private readonly Label _hpVal, _hpBonus, _mpVal, _mpBonus;
        private readonly VisualElement _hpFill, _mpFill, _apFill, _odFill;
        private readonly Label _apSlv, _apTotal, _apNext, _odVal, _odMode;

        // Stats (8 cells)
        private readonly StatCell[] _statCells = new StatCell[8];

        // Elements (up to 5 chips)
        private readonly ElemChip[] _elemChips = new ElemChip[5];

        // Statuses & immunities
        private readonly VisualElement _activeGroup, _immunityGroup;
        private readonly Label _activeNone, _immunityNone;
        private readonly Label[] _activePills = new Label[12];
        private readonly Label[] _immunityPills = new Label[24];

        // Gear
        private readonly GearBlock _weaponBlock, _armorBlock;
        private readonly Label _aeonGearNote;

        // Learned abilities summary & sub-page
        private readonly Label _abilitiesSummary, _subTitle, _subCount, _subEmpty;
        private readonly VisualElement _subRow, _subGrid;
        private readonly MenuScrollBar _subScrollBar;
        private readonly SubCell[] _subCells = new SubCell[StatusPageState.MaxSubCommands];

        // Footer
        private readonly Label _hint;
        private readonly Button _renameBtn, _actionBtn, _backBtn;
        internal Action<byte>? RenameRequested;

        private readonly StatusPageState _state = new();
        private readonly StatusPageModel _model = new();
        private readonly StatusDriver _driver = new();
        private readonly UiTextBridge _textBridge = new();
        private byte[] _buffer = new byte[2048];

        private const byte TapConfirm = 1 << 0, TapCancel = 1 << 1, TapAll = TapConfirm | TapCancel;
        private const float SubLinePixels = 52f;
        private const float SubLinePixelsCompact = 44f;

        private bool _sectionOpen;
        private bool _visible;
        private bool _lastCompact;
        private int _subFitLines = 6;
        private int _subScrollLine;
        private int _lastSubKey = -1;
        private MenuRepeatState _subScrollRepeat;
        private ListWindow _subWindow;
        private ulong _lastChangeKey;
        private bool _hasChangeKey;
        private long _holdSince;
        private bool _drawn;
        private GameHost? _lastHost;
        private byte _ownedTapMask;

        /// <summary>Main-thread cost hooks for self-checks (stopwatch ticks per Render / Pump call).</summary>
        internal static Action<long>? RenderCost;
        internal static Action<long>? PumpCost;

        public int Bit => 6;
        public string Title => "Status";
        public bool Open => _visible;
        public MenuList? Rows => null;
        /// <summary>Lane B150/B162: hosts the member strip atop the Status page while on main Status.</summary>
        public VisualElement? StripHost => _model.InSubPage ? null : _stripSlot;
        public bool HasOwnBackButton => true;

        internal StatusPageState State => _state;
        internal StatusPageModel Model => _model;
        internal Rect PanelBounds => _panel.worldBound;
        internal bool ClassicClassActive => _layer.ClassListContains(StatusOverdriveTheme.ClassicClass);
        internal bool CompactClassActive => _layer.ClassListContains(StatusOverdriveTheme.CompactClass);
        internal Button BackButton => _backBtn;
        internal Button ActionButton => _actionBtn;
        internal Button RenameButton => _renameBtn;
        internal ListWindow SubWindowForTest => _subWindow;
        internal void ScrollSubForTest(int deltaLines) => StepSubScroll(deltaLines);
        internal void SeekSubForTest(int line) => SeekSubLine(line);
        internal void SetSubFitLinesForTest(int lines)
        {
            _subFitLines = Math.Max(1, lines);
            _hasChangeKey = false;
        }

        internal bool ClickRenameForTest()
        {
            if (!_visible || _model.InSubPage || _state.IsFallback || _model.ChrId >= 18 || RenameRequested == null)
                return false;
            RenameRequested(_model.ChrId);
            return true;
        }
        internal bool ClickActionForTest() => _visible && _driver.RequestConfirm(_state, Time.realtimeSinceStartupAsDouble);
        internal bool ClickBackForTest() => _visible && _driver.RequestCancel(_state, Time.realtimeSinceStartupAsDouble);

        internal StatusPage(VisualElement safe, Ui? ui)
        {
            _ = ui;
            _layer = new VisualElement { name = "status-layer", pickingMode = PickingMode.Ignore };
            _layer.AddToClassList("so-layer");
            var sheet = Resources.Load<StyleSheet>(StatusOverdriveTheme.StylesheetResource);
            if (sheet != null) _layer.styleSheets.Add(sheet);
            safe.Add(_layer);

            _layer.RegisterCallback<NavigationMoveEvent>(e => e.StopPropagation(), TrickleDown.TrickleDown);
            _layer.RegisterCallback<NavigationSubmitEvent>(e => e.StopPropagation(), TrickleDown.TrickleDown);
            _layer.RegisterCallback<NavigationCancelEvent>(e => e.StopPropagation(), TrickleDown.TrickleDown);

            _panel = Ui.Panel(_layer, "status-panel");
            _panel.pickingMode = PickingMode.Position;
            _panel.AddToClassList("so-panel");
            _panel.AddToClassList("so-status-panel");

            _stripSlot = new VisualElement { name = "status-strip-slot" };
            _stripSlot.AddToClassList("so-strip-slot");
            _panel.Add(_stripSlot);

            // Header
            var header = new VisualElement { name = "status-header" };
            header.AddToClassList("so-header");
            _panel.Add(header);

            var titleRow = new VisualElement();
            titleRow.AddToClassList("so-title-row");
            header.Add(titleRow);

            var titleGroup = new VisualElement();
            titleGroup.AddToClassList("so-title-group");
            titleRow.Add(titleGroup);
            _title = Ui.Label(titleGroup, "so-title", "Status");
            _slvBadge = Ui.Label(titleGroup, "so-badge", "");
            _modeBadge = Ui.Label(titleRow, "so-badge");
            _modeBadge.AddToClassList("so-badge-gold");

            // Main body (2 columns)
            _mainBody = new VisualElement { name = "status-main-body" };
            _mainBody.AddToClassList("so-status-body");
            _panel.Add(_mainBody);

            var colLeft = new VisualElement { name = "status-col-left" };
            colLeft.AddToClassList("so-col-left");
            _mainBody.Add(colLeft);

            var colRightScroll = new ScrollView(ScrollViewMode.Vertical) { name = "status-col-right" };
            colRightScroll.AddToClassList("so-col-right");
            colRightScroll.AddToClassList("so-col-scroll");
            // The game's keys stay the game's: a ScrollView's scrollers are focusable by default, and the page is only ever
            // hidden (never removed), so they sat in the UI as hidden focusable controls (B306: the cloister manual
            // self-check failed on them).
            FfxuKeys.DisableFocusRecursive(colRightScroll);
            _mainBody.Add(colRightScroll);
            var colRight = colRightScroll.contentContainer;

            // ---- Left 1: Vitals card (HP, MP, AP/S.Lv, Overdrive) ----
            var vitalsCard = MakeCard(colLeft, "Vitals & Growth", "");
            (_hpVal, _hpBonus, _hpFill) = MakeVitalRow(vitalsCard, "HP", "so-bar-hp");
            (_mpVal, _mpBonus, _mpFill) = MakeVitalRow(vitalsCard, "MP", "so-bar-mp");

            var apRow = new VisualElement();
            apRow.AddToClassList("so-vital-row");
            vitalsCard.Add(apRow);
            var apTop = new VisualElement();
            apTop.AddToClassList("so-ap-grid");
            apRow.Add(apTop);
            _apSlv = Ui.Label(apTop, "so-ap-item", "S.Lv 0");
            _apTotal = Ui.Label(apTop, "so-ap-item", "AP 0");
            _apNext = Ui.Label(apTop, "so-ap-item", "Next —");
            _apFill = MakeBar(apRow, "so-bar-ap");

            var odRow = new VisualElement();
            odRow.AddToClassList("so-vital-row");
            vitalsCard.Add(odRow);
            var odTop = new VisualElement();
            odTop.AddToClassList("so-vital-top");
            odRow.Add(odTop);
            Ui.Label(odTop, "so-vital-label", "Overdrive");
            var odVals = new VisualElement();
            odVals.AddToClassList("so-stat-nums");
            odTop.Add(odVals);
            _odVal = Ui.Label(odVals, "so-vital-val", "0/100");
            _odMode = Ui.Label(odVals, "so-vital-bonus", "");
            _odFill = MakeBar(odRow, "so-bar-od");

            // ---- Left 2: Grouped 8 Stats ----
            var statsCard = MakeCard(colLeft, "Attributes", "Base + Equipment");
            var statsGrid = new VisualElement { name = "status-stats-grid" };
            statsGrid.AddToClassList("so-stats-grid");
            statsCard.Add(statsGrid);
            for (int i = 0; i < 8; i++)
                _statCells[i] = new StatCell(statsGrid, i);

            // ---- Right 1: Elemental Affinities ----
            var elemCard = MakeCard(colRight, "Elemental Affinities", "");
            var elemRow = new VisualElement { name = "status-elements" };
            elemRow.AddToClassList("so-elem-row");
            elemCard.Add(elemRow);
            for (int i = 0; i < 5; i++)
                _elemChips[i] = new ElemChip(elemRow, i);

            // ---- Right 2: Statuses & Armour Immunities ----
            var statusCard = MakeCard(colRight, "Statuses & Immunities", "");
            Ui.Label(statusCard, "so-sublabel", "Current & Auto Statuses");
            _activeGroup = new VisualElement { name = "status-active-group" };
            _activeGroup.AddToClassList("so-pill-group");
            statusCard.Add(_activeGroup);
            _activeNone = Ui.Label(_activeGroup, "so-muted", "Normal");
            for (int i = 0; i < _activePills.Length; i++)
            {
                var l = Ui.Label(_activeGroup, "so-pill", "");
                Ui.Show(l, false);
                _activePills[i] = l;
            }

            Ui.Label(statusCard, "so-sublabel", "Armour Immunities & Wards");
            _immunityGroup = new VisualElement { name = "status-immunity-group" };
            _immunityGroup.AddToClassList("so-pill-group");
            statusCard.Add(_immunityGroup);
            _immunityNone = Ui.Label(_immunityGroup, "so-muted", "None");
            for (int i = 0; i < _immunityPills.Length; i++)
            {
                var l = Ui.Label(_immunityGroup, "so-pill", "");
                Ui.Show(l, false);
                _immunityPills[i] = l;
            }

            // ---- Right 3: Equipment (Weapon + Armor) ----
            _gearCard = MakeCard(colRight, "Equipment", "Auto-Abilities");
            _weaponBlock = new GearBlock(_gearCard, "weapon");
            _armorBlock = new GearBlock(_gearCard, "armor");
            _aeonGearNote = Ui.Label(_gearCard, "so-muted", "Aeons do not equip weapons or armour.");
            Ui.Show(_aeonGearNote, false);

            // ---- Right 4: Learned Abilities summary ----
            _abilitiesStrip = new VisualElement { name = "status-abilities-strip" };
            _abilitiesStrip.AddToClassList("so-abilities-strip");
            colRight.Add(_abilitiesStrip);
            _abilitiesSummary = Ui.Label(_abilitiesStrip, "so-abilities-text", "");

            // ---- Sub-page body (pages 0..4 opened by Confirm, windowed via shared ListWindow) ----
            _subBody = new VisualElement { name = "status-subpage-body" };
            _subBody.AddToClassList("so-subpage-body");
            _subBody.RegisterCallback<WheelEvent>(OnSubWheel);
            _panel.Add(_subBody);
            var subHead = new VisualElement();
            subHead.AddToClassList("so-card-head");
            _subBody.Add(subHead);
            _subTitle = Ui.Label(subHead, "so-card-title", "");
            _subCount = Ui.Label(subHead, "so-card-sub", "");
            _subRow = new VisualElement { name = "status-subpage-row" };
            _subRow.AddToClassList("so-list-row");
            _subBody.Add(_subRow);
            var subHost = new VisualElement { name = "status-subpage-host" };
            subHost.AddToClassList("so-list-host");
            _subRow.Add(subHost);
            _subGrid = new VisualElement { name = "status-subpage-grid" };
            _subGrid.AddToClassList("so-subpage-grid");
            subHost.Add(_subGrid);
            _subEmpty = Ui.Label(_subGrid, "so-muted", "None learned.");
            Ui.Show(_subEmpty, false);
            for (int i = 0; i < _subCells.Length; i++)
                _subCells[i] = new SubCell(_subGrid, i);
            _subScrollBar = new MenuScrollBar(_subRow, "status-subpage-scroll-track", "so-scroll-track",
                "so-scroll-thumb", SeekSubLine);
            _subRow.RegisterCallback<GeometryChangedEvent>(_ => FitSubList());
            Ui.Show(_subBody, false);

            // ---- Footer ----
            var footer = new VisualElement { name = "status-footer" };
            footer.AddToClassList("so-footer");
            _panel.Add(footer);
            _hint = Ui.Label(footer, "so-hint", "");
            var footerBtns = new VisualElement();
            footerBtns.AddToClassList("so-footer-btns");
            footer.Add(footerBtns);
            _renameBtn = new Button(OnRenameClick) { name = "status-rename-btn", text = "Rename", focusable = false };
            _renameBtn.AddToClassList("so-btn");
            Ui.Show(_renameBtn, false);
            footerBtns.Add(_renameBtn);
            _actionBtn = new Button(OnActionClick) { name = "status-action-btn", text = "Abilities ›", focusable = false };
            _actionBtn.AddToClassList("so-btn");
            footerBtns.Add(_actionBtn);
            _backBtn = new Button(OnBackClick) { name = "status-back-btn", text = "Back", focusable = false };
            _backBtn.AddToClassList("so-btn");
            footerBtns.Add(_backBtn);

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
                _drawn = false;
                _holdSince = 0;
                _model.InSubPage = false;
                _subScrollLine = 0;
                _lastSubKey = -1;
                _subWindow = default;
                _driver.Clear();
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
                int n = game.StatusState(ref _buffer);
                if (n > 0) parsed = _state.Parse(_buffer, n);
            }
            if (!parsed) StatusPageState.PopulateFallback(s, _state);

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

        internal void RenderStagedForTest(StatusPageState state, Snapshot? snapshot, IStatusOverdriveText text, bool classic, bool compact = false)
        {
            _sectionOpen = state.Open;
            if (!state.Open) { _visible = false; Ui.Show(_layer, false); return; }
            Present(state, snapshot, text, classic, compact);
        }

        private void Present(StatusPageState st, Snapshot? snap, IStatusOverdriveText text, bool classic, bool compact)
        {
            if (!_visible)
            {
                _visible = true;
                Ui.Show(_layer, true);
                _hasChangeKey = false;
            }

            _layer.EnableInClassList(StatusOverdriveTheme.ClassicClass, classic);
            _layer.EnableInClassList(StatusOverdriveTheme.CompactClass, compact);
            _lastCompact = compact;

            // lane B373: a state between two pages keeps the page last drawn (its size), never the main body's,
            // for at most a quarter second (a state the game stays in that isn't listed draws after that). The game
            // sets the sub-page flag only at its waits, so a record that says "in a sub-page" always draws. _drawn,
            // not the change key: a relayout (the sub-list's fit) clears the key on exactly the frames between pages.
            if (_drawn && !st.Settled && !st.InSubPage && st.ChrId == _model.ChrId)
            {
                long now = System.Diagnostics.Stopwatch.GetTimestamp();
                if (_holdSince == 0) _holdSince = now;
                if (now - _holdSince <= (long)(ExtraStyledPage.MaxHoldSeconds * System.Diagnostics.Stopwatch.Frequency))
                    return;
            }
            _holdSince = 0;

            int subKey = (st.ChrId << 8) | (st.InSubPage ? (st.SubPage + 1) : 0);
            if (subKey != _lastSubKey)
            {
                _lastSubKey = subKey;
                _subScrollLine = 0;
            }

            ulong key = StatusPageModel.ChangeKey(st, snap, classic, compact)
                ^ ((ulong)(uint)(_subScrollLine + 2) * 1099511628211UL)
                ^ ((ulong)(uint)_subFitLines * 14695981039346656037UL);
            if (_hasChangeKey && key == _lastChangeKey) return;
            _lastChangeKey = key;
            _hasChangeKey = true;
            _drawn = true;

            _model.Build(st, snap, text);

            Ui.Text(_title, _model.Title);
            Ui.Text(_slvBadge, _model.IsAeon ? "Aeon" : $"S.Lv {_model.SlvText}");
            Ui.Show(_modeBadge, !_model.IsAeon && !string.IsNullOrEmpty(_model.ModeName));
            Ui.Text(_modeBadge, _model.ModeName);

            bool sub = _model.InSubPage;
            Ui.Show(_mainBody, !sub);
            Ui.Show(_subBody, sub);

            if (!sub)
            {
                // Vitals
                Ui.Text(_hpVal, _model.HpText);
                Ui.Text(_hpBonus, _model.HpBonusText);
                Ui.Show(_hpBonus, !string.IsNullOrEmpty(_model.HpBonusText));
                _hpFill.style.width = Length.Percent(_model.HpRatio * 100f);

                Ui.Text(_mpVal, _model.MpText);
                Ui.Text(_mpBonus, _model.MpBonusText);
                Ui.Show(_mpBonus, !string.IsNullOrEmpty(_model.MpBonusText));
                _mpFill.style.width = Length.Percent(_model.MpRatio * 100f);

                Ui.Text(_apSlv, $"S.Lv {_model.SlvText}");
                Ui.Text(_apTotal, $"Total AP {_model.TotalApText}");
                Ui.Text(_apNext, $"Next {_model.NextApText}");
                _apFill.style.width = Length.Percent(_model.NextApRatio * 100f);

                Ui.Text(_odVal, _model.LimitText);
                Ui.Text(_odMode, _model.IsAeon ? "" : _model.ModeName);
                Ui.Show(_odMode, !_model.IsAeon && !string.IsNullOrEmpty(_model.ModeName));
                _odFill.style.width = Length.Percent(_model.LimitRatio * 100f);
                _odFill.EnableInClassList("so-bar-od-full", _model.LimitFull);

                // Stats
                for (int i = 0; i < 8; i++)
                    _statCells[i].Present(_model.Stats[i], compact);

                // Elements
                for (int i = 0; i < _elemChips.Length; i++)
                {
                    if (i < _model.Elements.Count)
                        _elemChips[i].Present(_model.Elements[i]);
                    else
                        _elemChips[i].Hide();
                }

                // Active/Auto/SOS statuses
                PresentPills(_model.CurrentStatuses, _activePills, _activeNone);
                // Immunities & Wards
                PresentPills(_model.Immunities, _immunityPills, _immunityNone);

                // Gear
                Ui.Show(_aeonGearNote, _model.IsAeon);
                _weaponBlock.Present(_model.Weapon, !_model.IsAeon);
                _armorBlock.Present(_model.Armor, !_model.IsAeon);

                Ui.Text(_abilitiesSummary, _model.AbilitiesSummary);
                Ui.Show(_abilitiesStrip, !_model.IsAeon);
            }
            else
            {
                Ui.Text(_subTitle, _model.SubPageTitle);
                _subWindow = ListWindow.Compute(_model.SubCommands.Count, 2, _subFitLines, _subScrollLine, -1, pinCursor: false);
                _subScrollLine = _subWindow.FirstLine;
                string range = _subWindow.ItemRangeText();
                Ui.Text(_subCount, range.Length > 0
                    ? $"{_model.SubCommands.Count} learned  ·  {range}"
                    : $"{_model.SubCommands.Count} learned");
                Ui.Show(_subEmpty, _model.SubCommands.Count == 0);
                int start = _subWindow.FirstItem;
                int count = _subWindow.ItemCount;
                for (int i = 0; i < _subCells.Length; i++)
                {
                    if (i < count && start + i < _model.SubCommands.Count)
                        _subCells[i].Present(_model.SubCommands[start + i]);
                    else
                        _subCells[i].Hide();
                }
                _subScrollBar.Apply(_subWindow);
            }

            Ui.Hint(_hint, _model.Hint);
            Ui.Show(_renameBtn, !sub && !st.IsFallback && st.ChrId < 18 && RenameRequested != null);
            Ui.Show(_actionBtn, !string.IsNullOrEmpty(_model.ActionLabel));
            _actionBtn.text = _model.ActionLabel;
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

            if (menuOpen && !effectiveBlocked && !_model.InSubPage && _model.ChrId < 18 && RenameRequested != null
                && FfxuKeys.ScreenKeyboard()?.rKey.wasPressedThisFrame == true && !FfxuKeys.TextFieldFocused())
            {
                ClearOwnedTaps(host, TapAll);
                RenameRequested(_model.ChrId);
                return;
            }

            if (menuOpen && !effectiveBlocked && _model.InSubPage && _subWindow.CanScroll)
                PollSubScrollInput(now);

            bool playerActed = !effectiveBlocked && (_driver.Busy || _ownedTapMask != 0) && PlayerPressedNavKey();
            if (!menuOpen || effectiveBlocked || playerActed)
                ClearOwnedTaps(host, TapAll);

            int scan = _driver.NextScan(_state, menuOpen, effectiveBlocked, playerActed);
            if (scan != 0)
            {
                RecordOwnedTap(host, scan);
                host.TapUpdates(scan);
            }
        }

        private void PollSubScrollInput(double now)
        {
            var kb = FfxuKeys.ScreenKeyboard();
            if (kb != null)
            {
                if (kb.pageUpKey.wasPressedThisFrame) { _subScrollRepeat.Reset(); StepSubScroll(-Math.Max(1, _subWindow.VisibleLines - 1)); return; }
                if (kb.pageDownKey.wasPressedThisFrame) { _subScrollRepeat.Reset(); StepSubScroll(Math.Max(1, _subWindow.VisibleLines - 1)); return; }
            }
            int dir = 0;
            if (kb != null)
            {
                if (kb.upArrowKey.isPressed || kb.wKey.isPressed) dir = -1;
                else if (kb.downArrowKey.isPressed || kb.sKey.isPressed) dir = 1;
            }
            if (dir == 0)
            {
                var pad = FfxuKeys.ScreenPad();
                if (pad != null)
                {
                    int padDir = GameInput.HeldPadDir(pad);
                    if (padDir == 1) dir = -1;
                    else if (padDir == 2) dir = 1;
                }
            }
            if (_subScrollRepeat.Step(dir, now))
                StepSubScroll(dir);
        }

        private void FitSubList()
        {
            float layer = _layer.contentRect.height, panel = _panel.layout.height, content = _subRow.layout.height;
            float avail;
            if (layer > 1f && panel > 1f && !float.IsNaN(content))
                avail = Math.Max(content, Math.Min(680f, layer * (_lastCompact ? 0.96f : 0.94f)) - (panel - content));
            else
                avail = _subRow.contentRect.height;
            if (!(avail > 1f)) return;
            float pitch = _lastCompact ? SubLinePixelsCompact : SubLinePixels;
            int fit = ListWindow.FitLines(avail, pitch, 1, (StatusPageState.MaxSubCommands + 1) / 2);
            if (fit == _subFitLines) return;
            _subFitLines = fit;
            _hasChangeKey = false;
        }

        private void StepSubScroll(int deltaLines)
        {
            if (!_visible || !_model.InSubPage || !_subWindow.CanScroll) return;
            SeekSubLine(ListWindow.Step(_subScrollLine, deltaLines, _subWindow.TotalLines, _subWindow.VisibleLines));
        }

        private void SeekSubLine(int line)
        {
            if (!_visible || !_model.InSubPage || !_subWindow.CanScroll) return;
            int clamped = ListWindow.Step(line, 0, _subWindow.TotalLines, _subWindow.VisibleLines);
            if (clamped == _subScrollLine) return;
            _subScrollLine = clamped;
            _hasChangeKey = false;
        }

        private void OnSubWheel(WheelEvent e)
        {
            if (!_visible || !_model.InSubPage) return;
            e.StopPropagation();
            if (!_subWindow.CanScroll || Math.Abs(e.delta.y) < 0.01f) return;
            StepSubScroll(e.delta.y > 0f ? 1 : -1);
        }

        private void RecordOwnedTap(GameHost host, int scan)
        {
            _lastHost = host;
            if (scan == StatusDriver.ScanConfirm) _ownedTapMask |= TapConfirm;
            else if (scan == StatusDriver.ScanCancel) _ownedTapMask |= TapCancel;
        }

        private void ClearOwnedTaps(GameHost? host, byte clearMask)
        {
            byte toClear = (byte)(_ownedTapMask & clearMask);
            if (toClear == 0) return;
            _ownedTapMask = (byte)(_ownedTapMask & ~toClear);
            var h = host ?? _lastHost;
            if (h == null) return;
            if ((toClear & TapConfirm) != 0) h.ClearTap(StatusDriver.ScanConfirm);
            if ((toClear & TapCancel) != 0) h.ClearTap(StatusDriver.ScanCancel);
        }

        private void OnRenameClick()
        {
            if (!_visible || _model.InSubPage || _state.IsFallback || _model.ChrId >= 18) return;
            RenameRequested?.Invoke(_model.ChrId);
        }

        private void OnActionClick()
        {
            if (!_visible || _state.IsFallback) return;
            _driver.RequestConfirm(_state, Time.realtimeSinceStartupAsDouble);
        }

        private void OnBackClick()
        {
            if (!_visible || _state.IsFallback) return;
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

        private static bool PlayerPressedNavKey()
        {
            if (PcMenuRouting.MouseBack) return true;
            var kb = FfxuKeys.ScreenKeyboard();
            if (kb != null && (kb.enterKey.wasPressedThisFrame || kb.numpadEnterKey.wasPressedThisFrame
                || kb.cKey.wasPressedThisFrame || kb.xKey.wasPressedThisFrame || kb.escapeKey.wasPressedThisFrame
                || kb.wKey.wasPressedThisFrame || kb.aKey.wasPressedThisFrame
                || kb.sKey.wasPressedThisFrame || kb.dKey.wasPressedThisFrame))
                return true;
            var pad = FfxuKeys.ScreenPad();
            if (pad != null && (pad.buttonSouth.wasPressedThisFrame || pad.buttonEast.wasPressedThisFrame
                || pad.leftShoulder.wasPressedThisFrame || pad.rightShoulder.wasPressedThisFrame
                || pad.leftStick.ReadValue().sqrMagnitude > 0.25f))
                return true;
            return false;
        }

        private static VisualElement MakeCard(VisualElement parent, string title, string sub)
        {
            var card = new VisualElement();
            card.AddToClassList("so-card");
            parent.Add(card);
            var head = new VisualElement();
            head.AddToClassList("so-card-head");
            card.Add(head);
            Ui.Label(head, "so-card-title", title);
            if (!string.IsNullOrEmpty(sub)) Ui.Label(head, "so-card-sub", sub);
            return card;
        }

        private static (Label val, Label bonus, VisualElement fill) MakeVitalRow(VisualElement parent, string label, string fillClass)
        {
            var row = new VisualElement();
            row.AddToClassList("so-vital-row");
            parent.Add(row);
            var top = new VisualElement();
            top.AddToClassList("so-vital-top");
            row.Add(top);
            Ui.Label(top, "so-vital-label", label);
            var right = new VisualElement();
            right.AddToClassList("so-stat-nums");
            top.Add(right);
            var val = Ui.Label(right, "so-vital-val", "0 / 0");
            var bonus = Ui.Label(right, "so-vital-bonus", "");
            Ui.Show(bonus, false);
            var fill = MakeBar(row, fillClass);
            return (val, bonus, fill);
        }

        private static VisualElement MakeBar(VisualElement parent, string fillClass)
        {
            var track = new VisualElement();
            track.AddToClassList("so-bar-track");
            parent.Add(track);
            var fill = new VisualElement();
            fill.AddToClassList("so-bar-fill");
            fill.AddToClassList(fillClass);
            track.Add(fill);
            return fill;
        }

        private static void PresentPills(System.Collections.Generic.List<StatusBadge> badges, Label[] pool, Label noneLabel)
        {
            Ui.Show(noneLabel, badges.Count == 0);
            bool overflow = badges.Count > pool.Length;
            int shown = overflow ? pool.Length - 1 : badges.Count;
            for (int i = 0; i < pool.Length; i++)
            {
                var p = pool[i];
                if (i >= badges.Count) { Ui.Show(p, false); continue; }
                Ui.Show(p, true);
                if (overflow && i == pool.Length - 1)
                {
                    int remaining = badges.Count - shown;
                    Ui.Text(p, $"+{remaining} more");
                    p.EnableInClassList("so-badge-active", false);
                    p.EnableInClassList("so-badge-auto", false);
                    p.EnableInClassList("so-badge-sos", false);
                    p.EnableInClassList("so-badge-immune", true);
                    p.EnableInClassList("so-badge-ward", false);
                    continue;
                }
                var b = badges[i];
                Ui.Text(p, string.IsNullOrEmpty(b.Tag) || b.Tag == "Active" ? b.Name : $"{b.Name} · {b.Tag}");
                p.EnableInClassList("so-badge-active", b.CssClass == "so-badge-active");
                p.EnableInClassList("so-badge-auto", b.CssClass == "so-badge-auto");
                p.EnableInClassList("so-badge-sos", b.CssClass == "so-badge-sos");
                p.EnableInClassList("so-badge-immune", b.CssClass == "so-badge-immune");
                p.EnableInClassList("so-badge-ward", b.CssClass == "so-badge-ward");
            }
        }

        private sealed class StatCell
        {
            private readonly Label _name, _val, _bonus;
            private readonly VisualElement _fill;

            internal StatCell(VisualElement parent, int index)
            {
                var root = new VisualElement { name = "status-stat-" + index };
                root.AddToClassList("so-stat-cell");
                parent.Add(root);
                var top = new VisualElement();
                top.AddToClassList("so-stat-top");
                root.Add(top);
                _name = Ui.Label(top, "so-stat-name", StatusOverdriveTheme.StatNames[index]);
                var nums = new VisualElement();
                nums.AddToClassList("so-stat-nums");
                top.Add(nums);
                _val = Ui.Label(nums, "so-stat-val", "0");
                _bonus = Ui.Label(nums, "so-stat-bonus", "");
                Ui.Show(_bonus, false);
                _fill = MakeBar(root, "so-bar-stat");
            }

            internal void Present(StatusStatRow r, bool compact)
            {
                Ui.Text(_name, compact ? r.ShortName : r.Name);
                Ui.Text(_val, r.Effective.ToString());
                Ui.Text(_bonus, r.BonusText);
                Ui.Show(_bonus, r.HasBonus);
                _fill.style.width = Length.Percent(r.FillRatio * 100f);
                _fill.EnableInClassList("so-bar-stat-boosted", r.HasBonus);
            }
        }

        private sealed class ElemChip
        {
            private readonly VisualElement _root;
            private readonly Label _name, _tag;

            internal ElemChip(VisualElement parent, int index)
            {
                _root = new VisualElement { name = "status-elem-" + index };
                _root.AddToClassList("so-elem-chip");
                _root.AddToClassList(StatusOverdriveTheme.ElementClasses[index]);
                parent.Add(_root);
                var dot = new VisualElement();
                dot.AddToClassList("so-elem-dot");
                _root.Add(dot);
                _name = Ui.Label(_root, "so-elem-name", StatusOverdriveTheme.ElementNames[index]);
                _tag = Ui.Label(_root, "so-elem-tag", "—");
            }

            internal void Present(StatusElementChip c)
            {
                Ui.Show(_root, true);
                Ui.Text(_name, c.Name);
                Ui.Text(_tag, c.Label);
                _root.EnableInClassList("so-aff-weak", c.Affinity == ElementAffinity.Weak);
                _root.EnableInClassList("so-aff-resist", c.Affinity == ElementAffinity.Resist);
                _root.EnableInClassList("so-aff-immune", c.Affinity == ElementAffinity.Immune);
                _root.EnableInClassList("so-aff-absorb", c.Affinity == ElementAffinity.Absorb);
                _root.EnableInClassList("so-aff-strike", c.Strike);
            }

            internal void Hide() => Ui.Show(_root, false);
        }

        private sealed class GearBlock
        {
            private readonly bool _isArmor;
            private readonly VisualElement _root, _abRow;
            private readonly Label _kind, _name, _meta, _empty;
            private readonly Label[] _abilities = new Label[4];

            internal GearBlock(VisualElement parent, string id)
            {
                _isArmor = id == "armor";
                _root = new VisualElement { name = "status-gear-" + id };
                _root.AddToClassList("so-gear-row");
                parent.Add(_root);
                var head = new VisualElement();
                head.AddToClassList("so-gear-head");
                _root.Add(head);
                _kind = Ui.Label(head, "so-gear-kind", id == "weapon" ? "Weapon" : "Armor");
                _name = Ui.Label(head, "so-gear-name", "None");
                _meta = Ui.Label(head, "so-gear-meta", "");
                _abRow = new VisualElement();
                _abRow.AddToClassList("so-gear-abilities");
                _root.Add(_abRow);
                _empty = Ui.Label(_abRow, "so-muted", "No auto-abilities");
                Ui.Show(_empty, false);
                for (int i = 0; i < 4; i++)
                {
                    var l = Ui.Label(_abRow, "so-gear-ab", "");
                    Ui.Show(l, false);
                    _abilities[i] = l;
                }
            }

            internal void Present(StatusGearModel g, bool show)
            {
                Ui.Show(_root, show);
                if (!show) return;
                Ui.Text(_kind, g.Caption);
                Ui.Text(_name, g.Name);
                if (g.Present)
                {
                    string pips = BuildSlotPips(g.Slots, g.AbilityCount);
                    Ui.Text(_meta, !_isArmor && g.Power > 0 ? $"ATK {g.Power}  {pips}" : pips);
                    Ui.Show(_abRow, true);
                    Ui.Show(_empty, g.AbilityCount == 0);
                    for (int i = 0; i < 4; i++)
                    {
                        bool has = i < g.AbilityCount && !string.IsNullOrEmpty(g.Abilities[i]);
                        Ui.Show(_abilities[i], has);
                        if (has) Ui.Text(_abilities[i], g.Abilities[i]);
                    }
                }
                else
                {
                    Ui.Text(_meta, "");
                    Ui.Show(_abRow, false);
                }
            }

            private static string BuildSlotPips(byte slots, int used)
            {
                if (slots == 0) return "";
                int total = Math.Min((int)slots, 4);
                int filled = Math.Min(used, total);
                var chars = new char[total];
                for (int i = 0; i < total; i++) chars[i] = i < filled ? '●' : '○';
                return new string(chars);
            }
        }

        private sealed class SubCell
        {
            private readonly VisualElement _root;
            private readonly Label _name, _help;

            internal SubCell(VisualElement parent, int index)
            {
                _root = new VisualElement { name = "status-sub-" + index };
                _root.AddToClassList("so-sub-cell");
                parent.Add(_root);
                _name = Ui.Label(_root, "so-sub-name", "");
                _help = Ui.Label(_root, "so-sub-help", "");
                Ui.Show(_root, false);
            }

            internal void Present(StatusSubCommandEntry e)
            {
                Ui.Show(_root, true);
                Ui.Text(_name, e.Name);
                Ui.Show(_help, !string.IsNullOrEmpty(e.Help));
                Ui.Text(_help, e.Help);
            }

            internal void Hide() => Ui.Show(_root, false);
        }

        internal sealed class UiTextBridge : IStatusOverdriveText
        {
            internal UiText Text = null!;
            public string Raw(byte[] bytes) => bytes != null && bytes.Length > 0 ? Text.Raw(bytes) : "";
            public string KernelName(int id) => Text.Kernel(id);
            public string KernelHelp(int id) => Text.KernelHelp(id);
            public string Member(Snapshot? s, int index) => s != null ? Text.Member(s, index) : $"#{index}";
            public string GearName(uint gearNameRec) => gearNameRec != 0 ? Text.GearName(gearNameRec) : "";
        }
    }
}
