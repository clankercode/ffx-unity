#nullable enable
using System;
using System.Collections.Generic;
using FFXU.Interop;
using FFXU.Runtime.UI.Text;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace FFXU.Runtime.UI
{
    /// <summary>
    /// FFXU's modal name-entry dialog over the game scene (Tidus, aeons, airship password).
    /// Polls <see cref="FfxGame.NameEntrySeq"/> with zero allocations while closed, captures game input
    /// while open, enforces the game's length and allowed-character rules, falls back to the default name
    /// when submitted blank, and supports keyboard, mouse, and gamepad (via a built-in on-screen keyboard).
    /// </summary>
    internal sealed class NameEntryView
    {
        private const double ReleaseGuardCap = 0.5;
        private const float StickDeadzone = 0.55f;

        /// <summary>Lane B453: the key help as key badges, per mode (the game's naming, or a rename from the Esc menu:
        /// manual) and device (keyboard, Xbox-style pad, PlayStation pad), built once. Was a "[Enter] Confirm" text line.
        /// </summary>
        private static readonly KeyHint[][] Hints = BuildHints();
        private static KeyHint[][] BuildHints()
        {
            var sets = new KeyHint[6][];
            for (int manual = 0; manual < 2; manual++)
            {
                var keys = new List<KeyHint> { new KeyHint("", "Type a name or click keys"), new KeyHint(KeyBadgeRow.Enter, "Confirm") };
                if (manual == 1) keys.Add(new KeyHint(KeyBadgeRow.Esc, "Cancel"));
                keys.Add(new KeyHint("", "Blank uses default"));
                sets[manual * 3] = keys.ToArray();
                for (int d = 1; d < 3; d++)
                {
                    bool ps = d == 2;
                    var pad = new List<KeyHint>
                    {
                        new KeyHint(KeyBadgeRow.DPad + " / Stick", "Move"),
                        new KeyHint(KeyBadgeRow.PadSouth(ps), "Select"),
                        new KeyHint(KeyBadgeRow.PadEast(ps), "Backspace"),
                        new KeyHint(ps ? "L1 / R1" : "LB / RB", "Page"),
                        new KeyHint(ps ? "Options" : "Start", "Confirm"),
                    };
                    if (manual == 1) pad.Add(new KeyHint("", "Select Cancel to close"));
                    sets[manual * 3 + d] = pad.ToArray();
                }
            }
            return sets;
        }

        private readonly VisualElement _overlay, _panel, _tabsRow, _grid, _actionsRow;
        private readonly ScrollView _gridScroll;
        private readonly Label _title, _prompt, _counter, _status, _overflowLabel;
        private readonly KeyBadgeRow _help;
        private readonly TextField _input;
        private readonly List<Button> _tabButtons = new();
        private readonly List<Button> _keyButtons = new();
        private readonly List<(NameEntryRules.OskAction Action, Button Button)> _actionButtons = new();

        internal delegate bool SubmitSink(uint seq, string name, out string error);

        private Button? _confirmButton;
        private SubmitSink? _submitOverride;
        private Action? _manualClosed;
        private FfxGame? _game;
        private GameHost? _host;
        private NameEntrySession? _session;
        private NameEntryRules.AllowedSet? _allowed;
        private List<NameEntryRules.OskPage> _pages = new();

        private uint _activeSeq;
        private bool _open, _manual, _releasing, _suppressFilter, _padMode, _playStation, _inActions, _wasBlockedByPause;
        private int _pageIndex, _keyIndex, _actionIndex, _enterHandledFrame = -1, _cancelHandledFrame = -1, _openedFrame = -1, _manualClosedFrame = -1;
        private double _releaseUntil;
        private MenuRepeatState _padRepeat;
        private string _lastError = "";

        internal bool Open => _open;
        internal bool ManualOpen => _open && _manual;
        internal bool ManualBlocking => ManualOpen || _manualClosedFrame == Time.frameCount;
        internal VisualElement Layer => _overlay;
        internal uint SessionSeq => _activeSeq;
        internal NameEntrySession? Session => _session;
        internal string CurrentText => _input.value ?? "";
        internal string LastError => _lastError;
        internal Rect PanelBounds => _panel.worldBound;
        internal bool CanConfirm => _session != null && NameEntryRules.CanConfirm(CurrentText, _session);
        internal bool ConfirmButtonEnabled => _confirmButton != null && _confirmButton.enabledSelf;
        internal string CounterText => _counter.text ?? "";
        internal bool CounterIsOver => _counter.ClassListContains("name-entry-counter-over");
        internal string StatusText => _status.text ?? "";
        internal bool StatusIsOver => _status.ClassListContains("name-entry-status-over");
        internal string OverflowDisplayText => _overflowLabel.text ?? "";
        internal bool OverflowVisible => _overflowLabel.style.display != DisplayStyle.None;

        internal NameEntryView(VisualElement root)
        {
            _overlay = new VisualElement { name = "name-entry-layer" };
            _overlay.AddToClassList("ui-dimmer");
            _overlay.AddToClassList("name-entry-dimmer");
            root.Add(_overlay);

            // Prevent UI Toolkit's built-in navigation from acting alongside our explicit gamepad handler.
            _overlay.RegisterCallback<NavigationMoveEvent>(e => e.StopPropagation(), TrickleDown.TrickleDown);
            _overlay.RegisterCallback<NavigationSubmitEvent>(e => e.StopPropagation(), TrickleDown.TrickleDown);
            _overlay.RegisterCallback<NavigationCancelEvent>(e => e.StopPropagation(), TrickleDown.TrickleDown);

            var area = SafeArea.Create(_overlay, SafeAreaRole.Menu); // lane B11 / B84
            area.style.justifyContent = Justify.Center;
            area.style.alignItems = Align.Center;
            _panel = Ui.Panel(area, "name-entry-panel", 720);
            _panel.style.position = Position.Relative;
            _panel.AddToClassList("name-entry-panel");

            var header = new VisualElement();
            header.AddToClassList("name-entry-header");
            _panel.Add(header);

            _title = Ui.Label(header, "name-entry-title", "Name");
            _prompt = Ui.Label(header, "name-entry-prompt", "");

            var inputRow = new VisualElement();
            inputRow.AddToClassList("name-entry-input-row");
            _panel.Add(inputRow);

            var inputWrap = new VisualElement();
            inputWrap.AddToClassList("name-entry-input-wrap");
            inputRow.Add(inputWrap);

            _input = new TextField { name = "name-entry-input", isDelayed = false };
            // Lane B610: given the keys back inside a click (FocusInputEnd), the box hears of its focus after its caret was
            // put at the end, and selected all: the next letter replaced the password typed so far
            _input.selectAllOnFocus = false;
            _input.AddToClassList("name-entry-input");
            _input.RegisterValueChangedCallback(OnTextChanged);
            _input.RegisterCallback<KeyDownEvent>(OnInputKeyDown, TrickleDown.TrickleDown);
            FfxuKeys.SetInputFocusable(_input, false);
            inputWrap.Add(_input);

            _overflowLabel = new Label("") { enableRichText = true, pickingMode = PickingMode.Ignore };
            _overflowLabel.AddToClassList("name-entry-input-overlay");
            inputWrap.Add(_overflowLabel);
            Ui.Show(_overflowLabel, false);

            _counter = Ui.Label(inputRow, "name-entry-counter", "0 / 8");

            _status = Ui.Label(_panel, "name-entry-status", "");

            _tabsRow = new VisualElement();
            _tabsRow.AddToClassList("name-entry-tabs");
            _panel.Add(_tabsRow);

            _gridScroll = new ScrollView(ScrollViewMode.Vertical) { focusable = false };
            _gridScroll.AddToClassList("name-entry-grid-scroll");
            FfxuKeys.DisableFocusRecursive(_gridScroll);
            _panel.Add(_gridScroll);

            _grid = new VisualElement();
            _grid.AddToClassList("name-entry-grid");
            _gridScroll.Add(_grid);

            _actionsRow = new VisualElement();
            _actionsRow.AddToClassList("name-entry-actions");
            _panel.Add(_actionsRow);

            _help = new KeyBadgeRow(_panel, "name-entry-help", 6);
            _help.Show(Hints[0]);

            Ui.Show(_overlay, false);
        }

        internal void OpenManual(GameHost? host, NameEntrySession session, SubmitSink submit, Action? onClosed = null)
        {
            _host = host ?? _host;
            _manual = true;
            _submitOverride = submit;
            _manualClosed = onClosed;
            OpenSession(_host, session);
        }

        /// <summary>Esc in a manual rename: close and keep the name the box was opened with. Does not submit.</summary>
        private void DiscardManual()
        {
            if (!_open || !_manual) return;
            _cancelHandledFrame = Time.frameCount;
            CancelManual();
        }

        /// <summary>EditMode stand-in for Esc in a manual rename.</summary>
        internal void EscapeForTest() => DiscardManual();

        internal void CancelManual()
        {
            if (!_open || !_manual) return;
            _manual = false;
            _manualClosedFrame = Time.frameCount;
            _submitOverride = null;
            var onClosed = _manualClosed;
            _manualClosed = null;
            Close(_host, Time.realtimeSinceStartupAsDouble, keepReleaseGuard: true);
            onClosed?.Invoke();
        }

        internal void Tick(GameHost host, FfxGame game, bool blockedByPause, double now)
        {
            _host = host;
            _game = game;

            if (_releasing)
            {
                bool held = Keyboard.current?.enterKey.isPressed == true
                    || Keyboard.current?.numpadEnterKey.isPressed == true
                    || Keyboard.current?.escapeKey.isPressed == true
                    || Gamepad.current?.buttonSouth.isPressed == true
                    || Gamepad.current?.buttonEast.isPressed == true
                    || Gamepad.current?.startButton.isPressed == true;
                if (!held || now >= _releaseUntil)
                {
                    _releasing = false;
                    host.Capture(this, false);
                }
            }

            uint seq = game.NameEntrySeq();
            if (_manual)
            {
                if (seq != 0)
                {
                    CancelManual();
                }
                else
                {
                    if (!_open) return;
                    if (blockedByPause)
                    {
                        if (!_wasBlockedByPause) _input.Blur();
                        _wasBlockedByPause = true;
                        return;
                    }
                    if (_wasBlockedByPause)
                    {
                        _wasBlockedByPause = false;
                        if (!_padMode && host.Focused) FocusInputEnd();
                    }
                    if (!host.Focused) return;
                    if (Time.frameCount == _openedFrame) return;
                    PollInput(now);
                    return;
                }
            }

            if (seq == 0)
            {
                if (_open) Close(host, now, keepReleaseGuard: true);
                return;
            }

            if (!_open || seq != _activeSeq)
            {
                var info = game.NameEntryInfo();
                if (info == null)
                {
                    if (_open) Close(host, now, keepReleaseGuard: false);
                    return;
                }
                OpenSession(host, info);
            }

            if (!_open) return;
            if (blockedByPause)
            {
                if (!_wasBlockedByPause) _input.Blur();
                _wasBlockedByPause = true;
                return;
            }
            if (_wasBlockedByPause)
            {
                _wasBlockedByPause = false;
                if (!_padMode && host.Focused) FocusInputEnd();
            }
            if (!host.Focused) return;
            // Review of B183: Insert now opens the bug report over name entry (pad mode, no text field focused); its
            // Ctrl+Enter must not also submit the name, nor the pad move the grid behind the box.
            if (BugReports.Active) return;
            // The press that led into the screen (the dialogue's last confirm) neither types nor confirms here.
            if (Time.frameCount == _openedFrame) return;
            PollInput(now);
        }

        private void OpenSession(GameHost? host, NameEntrySession session)
        {
            _session = session;
            _allowed = new NameEntryRules.AllowedSet(session);
            _pages = NameEntryRules.BuildOskPages(session);
            _activeSeq = session.seq;
            _openedFrame = Time.frameCount;
            _enterHandledFrame = Time.frameCount;
            _cancelHandledFrame = Time.frameCount;
            _open = true;
            _releasing = false;
            _lastError = "";
            _pageIndex = 0;
            _keyIndex = 0;
            _inActions = false;
            _padRepeat.Reset();

            host?.Capture(this, true);

            Ui.Text(_title, _manual ? NameEntryRules.RenameTitle(session) : NameEntryRules.Title(session));
            string prompt = !string.IsNullOrWhiteSpace(session.prompt)
                ? session.prompt
                : (session.target < 0 ? "Enter a password." : "Enter a name.");
            Ui.Text(_prompt, prompt);

            RebuildTabs();
            RebuildActions();
            RebuildGrid();

            string initial = NameEntryRules.InitialText(session);
            SetText(initial, updateWarning: false);
            bool over = NameEntryRules.IsOverLimit(CurrentText, session);
            SetStatus(
                over ? NameEntryRules.OverLimitHint(session) : NameEntryRules.DefaultHint(session),
                isError: over,
                isOver: over);

            UpdateHelp();
            UpdateSelectionVisuals();

            Ui.Show(_overlay, true);
            FfxuKeys.SetInputFocusable(_input, true);
            FocusInputEnd();
        }

        private void Close(GameHost? host, double now, bool keepReleaseGuard)
        {
            _open = false;
            _manual = false;
            _activeSeq = 0;
            _session = null;
            _allowed = null;
            FfxuKeys.SetInputFocusable(_input, false);
            Ui.Show(_overlay, false);
            if (host == null)
            {
                _releasing = false;
                return;
            }
            if (keepReleaseGuard)
            {
                _releasing = true;
                _releaseUntil = now + ReleaseGuardCap;
            }
            else
            {
                _releasing = false;
                host.Capture(this, false);
            }
        }

        private void RebuildTabs()
        {
            _tabsRow.Clear();
            _tabButtons.Clear();
            bool showTabs = _pages.Count > 1;
            Ui.Show(_tabsRow, showTabs);
            if (!showTabs) return;
            for (int i = 0; i < _pages.Count; i++)
            {
                int index = i;
                var btn = new Button(() =>
                {
                    _padMode = false;
                    SwitchPage(index);
                    FocusInputEnd();
                }) { text = _pages[i].Label, focusable = false };
                btn.AddToClassList("name-entry-tab");
                _tabsRow.Add(btn);
                _tabButtons.Add(btn);
            }
            UpdateTabVisuals();
        }

        private void RebuildActions()
        {
            _actionsRow.Clear();
            _actionButtons.Clear();
            _confirmButton = null;
            if (_session == null || _allowed == null) return;

            if (_allowed.HasSpace)
                AddActionButton(NameEntryRules.OskAction.Space, "Space");
            AddActionButton(NameEntryRules.OskAction.Backspace, "Backspace");
            if (_session.target >= 0 && !string.IsNullOrEmpty(_session.default_name))
                AddActionButton(NameEntryRules.OskAction.Default, "Default");
            if (_pages.Count > 1)
                AddActionButton(NameEntryRules.OskAction.NextPage, "Next Page");
            if (_manual)
                AddActionButton(NameEntryRules.OskAction.Cancel, "Cancel");
            var confirm = AddActionButton(NameEntryRules.OskAction.Confirm, "Confirm");
            confirm.AddToClassList("name-entry-confirm");
            _confirmButton = confirm;

            _actionIndex = Math.Max(0, _actionButtons.Count - 1);
        }

        private Button AddActionButton(NameEntryRules.OskAction action, string label)
        {
            var btn = new Button(() =>
            {
                _padMode = false;
                RunAction(action);
            }) { text = label, focusable = false };
            btn.AddToClassList("save-button");
            btn.AddToClassList("name-entry-action");
            _actionsRow.Add(btn);
            _actionButtons.Add((action, btn));
            return btn;
        }

        private void RebuildGrid()
        {
            _grid.Clear();
            _keyButtons.Clear();
            if (_pages.Count == 0) return;
            _pageIndex = Math.Clamp(_pageIndex, 0, _pages.Count - 1);
            var page = _pages[_pageIndex];
            bool dense = page.Keys.Length > NameEntryRules.DenseOskThreshold;
            _grid.EnableInClassList("name-entry-grid-dense", dense);

            for (int i = 0; i < page.Keys.Length; i++)
            {
                string glyph = page.Keys[i];
                string display = glyph is " " or "\u3000" ? "␣" : glyph;
                var btn = new Button(() =>
                {
                    _padMode = false;
                    TypeGlyph(glyph);
                    FocusInputEnd();
                }) { text = display, focusable = false };
                btn.AddToClassList("name-entry-key");
                if (dense) btn.AddToClassList("name-entry-key-dense");
                _grid.Add(btn);
                _keyButtons.Add(btn);
            }
            _gridScroll.scrollOffset = Vector2.zero;

            if (_keyButtons.Count == 0) _inActions = true;
            else _keyIndex = Math.Clamp(_keyIndex, 0, _keyButtons.Count - 1);
            UpdateTabVisuals();
            UpdateSelectionVisuals();
        }

        private void SwitchPage(int index)
        {
            if (_pages.Count <= 1) return;
            _pageIndex = (index % _pages.Count + _pages.Count) % _pages.Count;
            RebuildGrid();
        }

        private void OnTextChanged(ChangeEvent<string> e)
        {
            if (_suppressFilter || _session == null || _allowed == null) return;
            _padMode = false;
            UpdateHelp();
            string filtered = NameEntryRules.FilterInput(e.newValue ?? "", _session, _allowed, out string warning);
            if (filtered != (e.newValue ?? ""))
            {
                _suppressFilter = true;
                _input.SetValueWithoutNotify(filtered);
                _suppressFilter = false;
                _input.SelectRange(filtered.Length, filtered.Length);
            }
            UpdateInputState();
            bool over = NameEntryRules.IsOverLimit(filtered, _session);
            if (warning.Length > 0) SetStatus(warning, isError: true, isOver: over);
            else SetStatus(NameEntryRules.DefaultHint(_session), isError: false, isOver: false);
        }

        private void OnInputKeyDown(KeyDownEvent e)
        {
            if (!_open) return;
            if (Time.frameCount == _openedFrame)
            {
                e.StopPropagation();
                return;
            }
            if (e.keyCode is KeyCode.Return or KeyCode.KeypadEnter)
            {
                e.StopPropagation();
                _enterHandledFrame = Time.frameCount;
                Submit();
            }
            else if (e.keyCode == KeyCode.Escape)
            {
                e.StopPropagation();
                if (_manual) DiscardManual(); // Esc backs out; Enter is the only key that saves (UI-10)
            }
        }

        private void PollInput(double now)
        {
            if (ModKeys.TextInputFocused) return; // lane B597: a mod window's text field over the password screen has the keys
            var kb = Keyboard.current;
            if (kb != null)
            {
                if (kb.anyKey.wasPressedThisFrame)
                {
                    if (_padMode) { _padMode = false; UpdateHelp(); UpdateSelectionVisuals(); }
                }
                if ((kb.enterKey.wasPressedThisFrame || kb.numpadEnterKey.wasPressedThisFrame)
                    && _enterHandledFrame != Time.frameCount)
                {
                    Submit();
                    return;
                }
                if (_manual && kb.escapeKey.wasPressedThisFrame && _cancelHandledFrame != Time.frameCount)
                {
                    DiscardManual();
                    return;
                }
            }

            var pad = Gamepad.current;
            if (pad == null) return;

            bool ps = pad is UnityEngine.InputSystem.DualShock.DualShockGamepad;
            int dx = 0, dy = 0;
            if (pad.dpad.left.isPressed || pad.leftStick.x.ReadValue() < -StickDeadzone) dx = -1;
            else if (pad.dpad.right.isPressed || pad.leftStick.x.ReadValue() > StickDeadzone) dx = 1;
            if (pad.dpad.up.isPressed || pad.leftStick.y.ReadValue() > StickDeadzone) dy = -1;
            else if (pad.dpad.down.isPressed || pad.leftStick.y.ReadValue() < -StickDeadzone) dy = 1;

            int dirCode = (dx + 1) + (dy + 1) * 3; // 4 = neutral (0, 0)
            int repeatDir = (dx != 0 || dy != 0) ? dirCode + 1 : 0;
            int moveDx = 0, moveDy = 0;
            if (_padRepeat.Step(repeatDir, now))
            {
                moveDx = dx;
                moveDy = dy;
            }

            bool south = pad.buttonSouth.wasPressedThisFrame;
            bool east = pad.buttonEast.wasPressedThisFrame || pad.buttonWest.wasPressedThisFrame;
            bool north = pad.buttonNorth.wasPressedThisFrame;
            bool start = pad.startButton.wasPressedThisFrame;
            int pageStep = pad.rightShoulder.wasPressedThisFrame ? 1 : pad.leftShoulder.wasPressedThisFrame ? -1 : 0;

            if (moveDx != 0 || moveDy != 0 || south || east || north || start || pageStep != 0)
            {
                _playStation = ps;
                ApplyPadStep(moveDx, moveDy, south, east, north, start, pageStep);
            }
        }

        private void ApplyPadStep(int dx, int dy, bool south, bool east, bool north, bool start, int pageStep)
        {
            if (!_open || _session == null) return;
            if (!_padMode)
            {
                _padMode = true;
                _input.Blur();
                UpdateHelp();
            }
            if (start) { Submit(); return; }
            if (pageStep != 0 && _pages.Count > 1) { SwitchPage(_pageIndex + pageStep); return; }
            if (east) { Backspace(); UpdateSelectionVisuals(); return; }
            if (north)
            {
                if (_allowed is { HasSpace: true })
                    TypeGlyph(" ");
                else
                {
                    _inActions = true;
                    _actionIndex = Math.Max(0, _actionButtons.Count - 1);
                }
                UpdateSelectionVisuals();
                return;
            }
            if (dx != 0 || dy != 0)
            {
                int cols = NameEntryRules.OskColumnsFor(_keyButtons.Count);
                NameEntryRules.MoveOsk(
                    ref _inActions,
                    ref _keyIndex,
                    ref _actionIndex,
                    _keyButtons.Count,
                    _actionButtons.Count,
                    cols,
                    dx,
                    dy);
                UpdateSelectionVisuals();
            }
            if (south)
            {
                if (_inActions && _actionIndex >= 0 && _actionIndex < _actionButtons.Count)
                    RunAction(_actionButtons[_actionIndex].Action);
                else if (!_inActions && _pages.Count > 0 && _keyIndex >= 0 && _keyIndex < _pages[_pageIndex].Keys.Length)
                    TypeGlyph(_pages[_pageIndex].Keys[_keyIndex]);
                UpdateSelectionVisuals();
            }
        }

        private void RunAction(NameEntryRules.OskAction action)
        {
            if (_session == null) return;
            switch (action)
            {
                case NameEntryRules.OskAction.Space:
                    TypeGlyph(" ");
                    if (!_padMode) FocusInputEnd();
                    break;
                case NameEntryRules.OskAction.Backspace:
                    Backspace();
                    if (!_padMode) FocusInputEnd();
                    break;
                case NameEntryRules.OskAction.Default:
                    SetText(_session.default_name ?? "", updateWarning: true);
                    if (!_padMode) FocusInputEnd();
                    break;
                case NameEntryRules.OskAction.NextPage:
                    SwitchPage(_pageIndex + 1);
                    if (!_padMode) FocusInputEnd();
                    break;
                case NameEntryRules.OskAction.Cancel:
                    CancelManual();
                    break;
                case NameEntryRules.OskAction.Confirm:
                    Submit();
                    break;
            }
        }

        private void TypeGlyph(string glyph)
        {
            if (_session == null || _allowed == null) return;
            string current = _input.value ?? "";
            int cap = NameEntryRules.InputCap(_session);
            if (current.Length >= cap)
            {
                SetStatus(NameEntryRules.OverLimitHint(_session), isError: true, isOver: true);
                return;
            }
            SetText(current + glyph, updateWarning: true);
        }

        private void Backspace()
        {
            if (_session == null) return;
            string current = _input.value ?? "";
            if (current.Length == 0) return;
            int cut = current.Length - 1;
            if (cut > 0 && char.IsLowSurrogate(current[cut]) && char.IsHighSurrogate(current[cut - 1]))
                cut--;
            SetText(current.Substring(0, cut), updateWarning: true);
        }

        private void SetText(string value, bool updateWarning)
        {
            if (_session == null || _allowed == null) return;
            string filtered = NameEntryRules.FilterInput(value ?? "", _session, _allowed, out string warning);
            _suppressFilter = true;
            _input.SetValueWithoutNotify(filtered);
            _suppressFilter = false;
            UpdateInputState();
            bool over = NameEntryRules.IsOverLimit(filtered, _session);
            if (updateWarning && warning.Length > 0) SetStatus(warning, isError: true, isOver: over);
            else if (updateWarning) SetStatus(NameEntryRules.DefaultHint(_session), isError: false, isOver: false);
        }

        private bool Submit()
        {
            if (!_open || _session == null || _allowed == null) return false;
            string text = _input.value ?? "";
            if (!NameEntryRules.ResolveForSubmit(text, _session, _allowed, out string finalText, out string error))
            {
                _lastError = error;
                SetStatus(error, isError: true, isOver: NameEntryRules.IsOverLimit(text, _session));
                return false;
            }
            if (_submitOverride != null)
            {
                if (!_submitOverride(_activeSeq, finalText, out string overrideError))
                {
                    _lastError = overrideError;
                    SetStatus(overrideError, isError: true, isOver: false);
                    return false;
                }
                _lastError = "";
                if (_manual)
                {
                    _manual = false;
                    _manualClosedFrame = Time.frameCount;
                    _submitOverride = null;
                    var onClosed = _manualClosed;
                    _manualClosed = null;
                    Close(_host, Time.realtimeSinceStartupAsDouble, keepReleaseGuard: true);
                    onClosed?.Invoke();
                }
                return true;
            }
            if (_game == null) return false;
            if (!_game.SubmitNameEntry(_activeSeq, finalText, out string nativeError))
            {
                _lastError = nativeError;
                SetStatus(nativeError, isError: true, isOver: false);
                return false;
            }
            _lastError = "";
            if (_host != null) Close(_host, Time.realtimeSinceStartupAsDouble, keepReleaseGuard: true);
            return true;
        }

        private void UpdateInputState()
        {
            string text = _input.value ?? "";
            int len = text.Length;
            int max = _session != null ? NameEntryRules.MaxChars(_session) : 8;
            bool over = _session != null && NameEntryRules.IsOverLimit(text, _session);
            bool canConfirm = !over;

            Ui.Text(_counter, $"{len} / {max}");
            _counter.EnableInClassList("name-entry-counter-full", len == max);
            _counter.EnableInClassList("name-entry-counter-over", over);

            _input.EnableInClassList("name-entry-input-over", over);
            if (over && _session != null)
            {
                Ui.Text(_overflowLabel, NameEntryRules.FormatRichTextWithOverflow(text, _session));
                Ui.Show(_overflowLabel, true);
            }
            else
            {
                Ui.Show(_overflowLabel, false);
            }

            if (_confirmButton != null)
            {
                _confirmButton.SetEnabled(canConfirm);
                _confirmButton.EnableInClassList("name-entry-confirm-disabled", !canConfirm);
            }
        }

        private void SetStatus(string text, bool isError, bool isOver = false)
        {
            Ui.Text(_status, text);
            _status.EnableInClassList("name-entry-status-error", isError && !isOver);
            _status.EnableInClassList("name-entry-status-over", isOver);
        }

        /// <summary>Lane B453: the key help as shown, as text, for the checks.</summary>
        internal string HelpTextForTest => _help.Text;

        private void UpdateHelp()
        {
            _help.Show(Hints[(_manual ? 3 : 0) + (!_padMode ? 0 : _playStation ? 2 : 1)]);
        }

        private void UpdateTabVisuals()
        {
            for (int i = 0; i < _tabButtons.Count; i++)
                _tabButtons[i].EnableInClassList("name-entry-tab-selected", i == _pageIndex);
        }

        private void UpdateSelectionVisuals()
        {
            for (int i = 0; i < _keyButtons.Count; i++)
                _keyButtons[i].EnableInClassList("name-entry-selected", _padMode && !_inActions && i == _keyIndex);
            for (int i = 0; i < _actionButtons.Count; i++)
                _actionButtons[i].Button.EnableInClassList("save-button-selected", _padMode && _inActions && i == _actionIndex);
            if (_padMode && !_inActions && _keyIndex >= 0 && _keyIndex < _keyButtons.Count && _gridScroll.panel != null)
                _gridScroll.ScrollToIfChild(_keyButtons[_keyIndex]);
        }

        /// <summary>Keeps keyboard focus in the text field after a click on an adjacent mod overlay (API 17).</summary>
        internal void RestoreFocusAfterOverlayClick()
        {
            if (!_open || _padMode) return;
            if (_host != null && !_host.Focused) return;
            FocusInputEnd();
        }

        private void FocusInputEnd()
        {
            _input.Focus();
            int len = (_input.value ?? "").Length;
            _input.SelectRange(len, len);
        }

        // ---- Self-test hooks ----
        internal void OpenForTest(NameEntrySession session, SubmitSink? submitOverride = null)
        {
            _manual = false;
            _manualClosed = null;
            _submitOverride = submitOverride;
            OpenSession(null, session);
        }

        internal bool HasActionForTest(NameEntryRules.OskAction action)
        {
            for (int i = 0; i < _actionButtons.Count; i++)
                if (_actionButtons[i].Action == action) return true;
            return false;
        }

        internal void RunActionForTest(NameEntryRules.OskAction action) => RunAction(action);

        internal void SetTextForTest(string value)
        {
            if (!_open) return;
            SetText(value, updateWarning: true);
            if (!_padMode) FocusInputEnd();
        }

        internal void TypeGlyphForTest(string glyph)
        {
            if (!_open) return;
            TypeGlyph(glyph);
        }

        internal void BackspaceForTest()
        {
            if (!_open) return;
            Backspace();
        }

        internal bool SubmitForTest() => Submit();

        internal void PadStepForTest(int dx, int dy, bool south = false, bool east = false, bool north = false, bool start = false, int pageStep = 0)
            => ApplyPadStep(dx, dy, south, east, north, start, pageStep);
        internal int KeyIndexForTest => _inActions ? 1000 + _actionIndex : _keyIndex;
        internal int KeyCountForTest => _keyButtons.Count;
    }
}
