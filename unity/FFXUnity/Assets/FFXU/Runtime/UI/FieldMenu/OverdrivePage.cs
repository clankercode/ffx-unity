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

        private readonly VisualElement _modesGrid, _techsGrid;
        private readonly ScrollView _bodyScroll;
        private readonly Label _emptyNote;
        private readonly ModeCard[] _modeCards = new ModeCard[OverdriveMenuState.MaxModes];
        private readonly TechCell[] _techCells = new TechCell[OverdriveMenuState.MaxTechs];

        private readonly Label _helpLabel, _hintLabel;
        private readonly Button _backBtn;

        private readonly OverdriveMenuState _state = new();
        private readonly OverdrivePageModel _model = new();
        private readonly OverdriveDriver _driver = new();
        private readonly StatusPage.UiTextBridge _textBridge = new();
        private byte[] _buffer = new byte[4096];

        private bool _sectionOpen;
        private bool _visible;
        private int _inspectedModeId = -1;
        private ulong _lastChangeKey;
        private bool _hasChangeKey;
        private GameHost? _lastHost;

        /// <summary>Main-thread cost hooks for self-checks (stopwatch ticks per Render / Pump call).</summary>
        internal static Action<long>? RenderCost;
        internal static Action<long>? PumpCost;

        public int Bit => 21;
        public string Title => "Overdrive";
        public bool Open => _visible;
        public MenuList? Rows => null;
        /// <summary>Lane B150/B162: hosts the member strip atop the Overdrive page (L1/R1 switches member).</summary>
        public VisualElement? StripHost => _stripSlot;

        internal OverdriveMenuState State => _state;
        internal OverdrivePageModel Model => _model;
        internal OverdriveDriver Driver => _driver;
        internal Rect PanelBounds => _panel.worldBound;
        internal bool ClassicClassActive => _layer.ClassListContains(StatusOverdriveTheme.ClassicClass);
        internal bool CompactClassActive => _layer.ClassListContains(StatusOverdriveTheme.CompactClass);
        internal Button BackButton => _backBtn;
        internal Button TabButton(int index) => _tabButtons[index];

        internal bool ClickTabForTest(int tab) => _visible && _driver.ClickTab(tab, _state, Time.realtimeSinceStartupAsDouble);
        internal bool ClickModeForTest(int gameListIndex, byte modeId) => _visible && _driver.ClickMode(gameListIndex, modeId, _state, Time.realtimeSinceStartupAsDouble);
        internal bool ClickBackForTest() => _visible && _driver.RequestCancel(_state, Time.realtimeSinceStartupAsDouble);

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

            // Body (scrollable grid of modes or techniques)
            _body = new VisualElement { name = "overdrive-body" };
            _body.AddToClassList("so-od-body");
            _panel.Add(_body);

            _bodyScroll = new ScrollView(ScrollViewMode.Vertical) { name = "overdrive-scroll" };
            _bodyScroll.AddToClassList("so-od-scroll");
            _body.Add(_bodyScroll);

            _modesGrid = new VisualElement { name = "overdrive-modes-grid" };
            _modesGrid.AddToClassList("so-modes-grid");
            _bodyScroll.Add(_modesGrid);
            for (int i = 0; i < _modeCards.Length; i++)
                _modeCards[i] = new ModeCard(_modesGrid, i, OnModeClick);

            _techsGrid = new VisualElement { name = "overdrive-techs-grid" };
            _techsGrid.AddToClassList("so-modes-grid");
            _bodyScroll.Add(_techsGrid);
            for (int i = 0; i < _techCells.Length; i++)
                _techCells[i] = new TechCell(_techsGrid, i, OnTechClick);

            _emptyNote = Ui.Label(_bodyScroll, "so-muted", "");
            Ui.Show(_emptyNote, false);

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
                _driver.Reset();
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
            if (!state.Open) { _visible = false; Ui.Show(_layer, false); return; }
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

            ulong key = OverdrivePageModel.ChangeKey(st, snap, classic, compact, _inspectedModeId);
            if (_hasChangeKey && key == _lastChangeKey) return;
            _lastChangeKey = key;
            _hasChangeKey = true;

            _model.Build(st, snap, text, _inspectedModeId);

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
                for (int i = 0; i < _modeCards.Length; i++)
                {
                    if (i < _model.Modes.Count)
                        _modeCards[i].Present(_model.Modes[i]);
                    else
                        _modeCards[i].Hide();
                }
            }
            else
            {
                bool empty = _model.Techs.Count == 0;
                Ui.Show(_emptyNote, empty);
                if (empty) Ui.Text(_emptyNote, _model.IsYunaAeons ? "No Aeons unlocked." : "No Overdrives learned.");
                for (int i = 0; i < _techCells.Length; i++)
                {
                    if (i < _model.Techs.Count)
                        _techCells[i].Present(_model.Techs[i]);
                    else
                        _techCells[i].Hide();
                }
            }

            Ui.Text(_helpLabel, string.IsNullOrEmpty(_model.HelpLine) ? " " : _model.HelpLine);
            Ui.Text(_hintLabel, _model.Hint);
            _backBtn.text = _model.BackLabel;
        }

        public void Pump(GameHost host, Snapshot s, bool blocked, double now)
        {
            if (PumpCost == null) { PumpCore(host, s, blocked, now); return; }
            long t0 = Stopwatch.GetTimestamp();
            PumpCore(host, s, blocked, now);
            PumpCost(Stopwatch.GetTimestamp() - t0);
        }

        private void PumpCore(GameHost host, Snapshot s, bool blocked, double now)
        {
            _ = s;
            _lastHost = host;
            if (!_visible || !_sectionOpen || !_state.Open || _state.IsFallback)
            {
                _driver.Clear();
                return;
            }
            bool playerActed = PlayerPressedNavKey();
            if (playerActed && _inspectedModeId >= 0)
            {
                _inspectedModeId = -1;
                _hasChangeKey = false;
            }
            int scan = _driver.NextScan(_state, _visible, blocked, playerActed, now);
            if (scan != 0) host.TapUpdates(scan);
        }

        private void OnTabClick(int tab)
        {
            if (!_visible || _state.IsFallback) return;
            _inspectedModeId = -1;
            _hasChangeKey = false;
            _driver.ClickTab(tab, _state, Time.realtimeSinceStartupAsDouble);
            PumpNowIfReady();
        }

        private void OnModeClick(int cardIndex)
        {
            if (!_visible || _state.IsFallback || (uint)cardIndex >= (uint)_model.Modes.Count) return;
            var item = _model.Modes[cardIndex];
            if (item.Learned && item.GameListIndex >= 0)
            {
                _inspectedModeId = -1;
                _hasChangeKey = false;
                _driver.ClickMode(item.GameListIndex, item.ModeId, _state, Time.realtimeSinceStartupAsDouble);
                PumpNowIfReady();
            }
            else
            {
                // Unlearned mode: inspect its description & learning progress in the help box (no invalid input).
                _inspectedModeId = item.ModeId;
                _hasChangeKey = false;
            }
        }

        private void OnTechClick(int techIndex)
        {
            if (!_visible || _state.IsFallback || (uint)techIndex >= (uint)_model.Techs.Count) return;
            _inspectedModeId = -1;
            _driver.ClickTech(techIndex, _state, Time.realtimeSinceStartupAsDouble);
            PumpNowIfReady();
        }

        private void OnBackClick()
        {
            if (!_visible || _state.IsFallback) return;
            _inspectedModeId = -1;
            _driver.RequestCancel(_state, Time.realtimeSinceStartupAsDouble);
            PumpNowIfReady();
        }

        private void PumpNowIfReady()
        {
            if (_lastHost == null || !_state.InputReady) return;
            int scan = _driver.NextScan(_state, _visible, false, false, Time.realtimeSinceStartupAsDouble);
            if (scan != 0) _lastHost.TapUpdates(scan);
        }

        private bool IsCompactViewport()
        {
            float h = _panel.panel != null ? _panel.panel.visualTree.worldBound.height : 0f;
            if (h <= 0f) h = Screen.height;
            return h > 0f && h <= StatusOverdriveTheme.CompactViewportHeight;
        }

        private static bool PlayerPressedNavKey()
        {
            var kb = Keyboard.current;
            if (kb != null && (kb.upArrowKey.wasPressedThisFrame || kb.downArrowKey.wasPressedThisFrame
                || kb.leftArrowKey.wasPressedThisFrame || kb.rightArrowKey.wasPressedThisFrame
                || kb.enterKey.wasPressedThisFrame || kb.xKey.wasPressedThisFrame || kb.escapeKey.wasPressedThisFrame
                || kb.sKey.wasPressedThisFrame || kb.dKey.wasPressedThisFrame))
                return true;
            var pad = Gamepad.current;
            if (pad != null && (pad.dpad.up.wasPressedThisFrame || pad.dpad.down.wasPressedThisFrame
                || pad.dpad.left.wasPressedThisFrame || pad.dpad.right.wasPressedThisFrame
                || pad.buttonSouth.wasPressedThisFrame || pad.buttonEast.wasPressedThisFrame
                || pad.leftShoulder.wasPressedThisFrame || pad.rightShoulder.wasPressedThisFrame))
                return true;
            return false;
        }

        private sealed class ModeCard
        {
            private readonly VisualElement _root, _fill;
            private readonly Label _mark, _name, _prog;

            internal ModeCard(VisualElement parent, int index, Action<int> onClick)
            {
                _root = new VisualElement { name = "overdrive-mode-" + index };
                _root.AddToClassList("so-mode-card");
                int idx = index;
                _root.RegisterCallback<ClickEvent>(_ => onClick(idx));
                parent.Add(_root);

                var top = new VisualElement();
                top.AddToClassList("so-mode-top");
                _root.Add(top);

                var left = new VisualElement();
                left.AddToClassList("so-mode-left");
                top.Add(left);
                _mark = Ui.Label(left, "so-mode-mark", "");
                _name = Ui.Label(left, "so-mode-name", "");
                _prog = Ui.Label(top, "so-mode-prog", "");

                var track = new VisualElement();
                track.AddToClassList("so-bar-track");
                _root.Add(track);
                _fill = new VisualElement();
                _fill.AddToClassList("so-bar-fill");
                track.Add(_fill);
                Ui.Show(_root, false);
            }

            internal void Present(OverdriveModeItem item)
            {
                Ui.Show(_root, true);
                Ui.Text(_mark, item.Focused ? "▸" : (item.Selected ? "★" : ""));
                Ui.Text(_name, item.Name);
                Ui.Text(_prog, item.ProgressText);

                _root.EnableInClassList("so-mode-learned", item.Learned);
                _root.EnableInClassList("so-mode-selected", item.Selected);
                _root.EnableInClassList("so-mode-focused", item.Focused);
                _root.EnableInClassList("so-mode-unlearned", !item.Learned);

                _fill.style.width = Length.Percent(item.ProgressRatio * 100f);
                _fill.EnableInClassList("so-bar-mode-selected", item.Selected);
                _fill.EnableInClassList("so-bar-mode-learned", item.Learned && !item.Selected);
                _fill.EnableInClassList("so-bar-mode-progress", !item.Learned);
            }

            internal void Hide() => Ui.Show(_root, false);
        }

        private sealed class TechCell
        {
            private readonly VisualElement _root;
            private readonly Label _mark, _name;

            internal TechCell(VisualElement parent, int index, Action<int> onClick)
            {
                _root = new VisualElement { name = "overdrive-tech-" + index };
                _root.AddToClassList("so-tech-cell");
                int idx = index;
                _root.RegisterCallback<ClickEvent>(_ => onClick(idx));
                parent.Add(_root);
                _mark = Ui.Label(_root, "so-mode-mark", "");
                _name = Ui.Label(_root, "so-tech-name", "");
                Ui.Show(_root, false);
            }

            internal void Present(OverdriveTechItem item)
            {
                Ui.Show(_root, true);
                Ui.Text(_mark, item.Focused ? "▸" : "");
                Ui.Text(_name, item.Name);
                _root.EnableInClassList("so-tech-focused", item.Focused);
                _root.EnableInClassList("so-tech-gap", !item.Learned);
            }

            internal void Hide() => Ui.Show(_root, false);
        }
    }
}
