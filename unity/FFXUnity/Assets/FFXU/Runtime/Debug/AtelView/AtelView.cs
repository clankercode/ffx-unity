// FFXU (lane B68, atel-view): read-only Atel script viewer with live VM workers, opened from the debug launcher.
#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using FFXU.Interop;
using FFXU.Runtime.UI;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;
using Debug = UnityEngine.Debug;

namespace FFXU.Runtime.DebugTools
{
    /// <summary>
    /// Full-screen read-only Atel script viewer (<c>~</c> › Atel scripts, dev builds only): shows the running
    /// room's (or battle's) workers on the left with live PC movement and wait state, and the selected worker's
    /// annotated disassembly on the right with live PC highlight, follow toggle, search, and frame-boundary
    /// Pause / Step 1 / Resume through <see cref="GameHost.HoldPause(object, bool, out bool)"/>.
    /// Closed: zero per-frame work (no native calls, no allocations). Open: holds game input via
    /// <see cref="GameHost.Capture"/> and claims Escape via <see cref="PcMenuRouting"/>.
    /// </summary>
    [DefaultExecutionOrder(-1084)] // before GameHost polls input
    public sealed class AtelView : MonoBehaviour
    {
        public static AtelView? Instance { get; private set; }
        /// <summary>The Atel script viewer is open (or its closing keys are still held).</summary>
        public static bool Open => Instance != null && (Instance._open || Instance._captured);

        private static readonly PauseHolds.Owner PauseOwner = new PauseHolds.Owner("Atel scripts");

        private const float WorkerRowHeight = 46f;
        private const float DisasmRowHeight = 22f;
        private const int MaxEntryPills = 24;
        private const double RepeatDelay = 0.36;
        private const double RepeatEvery = 0.08;

        // Palette (harmonized with RoomGraphView / FFXU dark-teal, cream, and gold dev styling).
        private static readonly Color BgColor = new Color32(0x0b, 0x1b, 0x24, 248);
        private static readonly Color PanelBgColor = new Color32(0x0e, 0x23, 0x2e, 255);
        private static readonly Color BarBgColor = new Color32(0x10, 0x2c, 0x38, 255);
        private static readonly Color SubBarBgColor = new Color32(0x0d, 0x26, 0x31, 255);
        private static readonly Color BorderColor = new Color32(0x3e, 0x6c, 0x73, 255);
        private static readonly Color SubtleBorderColor = new Color32(0x21, 0x43, 0x4d, 255);
        private static readonly Color ButtonBg = new Color32(0x1c, 0x41, 0x4b, 255);
        private static readonly Color ButtonActiveBg = new Color32(0x3a, 0x5c, 0x38, 255);
        private static readonly Color ButtonPauseBg = new Color32(0x61, 0x4a, 0x1c, 255);
        private static readonly Color TextCream = new Color32(0xf1, 0xe9, 0xcd, 255);
        private static readonly Color TextSub = new Color32(0x9c, 0xcb, 0xc0, 255);
        private static readonly Color TextDim = new Color32(0x63, 0x82, 0x8b, 255);
        private static readonly Color TextGold = new Color32(0xff, 0xd8, 0x6b, 255);
        private static readonly Color TextLit = new Color32(0x88, 0xf5, 0xc8, 255);
        private static readonly Color TextNative = new Color32(0x7c, 0xe8, 0xd2, 255);
        private static readonly Color TextOffset = new Color32(0x6c, 0x99, 0xa3, 255);
        private static readonly Color RowSelectedBg = new Color32(0x19, 0x42, 0x50, 255);
        private static readonly Color RowMovedBg = new Color(0.18f, 0.44f, 0.36f, 0.36f);
        private static readonly Color RowPcBg = new Color(1.00f, 0.84f, 0.38f, 0.20f);
        private static readonly Color RowSearchBg = new Color(0.42f, 0.78f, 1.00f, 0.16f);
        private static readonly Color RowActiveSearchBg = new Color(0.42f, 0.78f, 1.00f, 0.30f);
        private static readonly Color EntryHeaderBg = new Color32(0x13, 0x34, 0x40, 255);
        private static readonly Color BadgeCamBg = new Color32(0x5a, 0x48, 0x1a, 255);
        private static readonly Color BadgeActorBg = new Color32(0x19, 0x47, 0x4c, 255);
        private static readonly Color BadgeWaitBg = new Color32(0x28, 0x36, 0x3e, 255);

        private bool _open, _captured, _built, _pauseHeld;
        private Func<bool>? _previousClaim, _claim;

        // Pure model + reusable native polling buffers (zero allocation per frame when open).
        private readonly AtelViewState _state = new AtelViewState();
        private byte[] _workersBuf = Array.Empty<byte>();
        private readonly List<AtelLiveWorker> _liveScratch = new List<AtelLiveWorker>(64);
        private readonly List<int> _workerIndexItems = new List<int>(64);
        private readonly List<int> _disasmLineItems = new List<int>(256);

        // Room/controller tracking for automatic reload on room change.
        private int _loadedMap = int.MinValue;
        private bool _loadedBattle;
        private string _loadedEvent = "";
        private string? _whichOverride;
        private int _lastPcLine = -1;
        private ulong _lastRenderedSeq;
        private bool _lastPausedShown;
        private int _repeatDir;
        private double _repeatAt;
        private bool _padUpWas, _padDownWas;

        // Cost diagnostics for self-test / profiling.
        private double _lastPollWorkersMs;
        private double _lastUiSyncMs;
        private long _nativePollCount;

        // UI Toolkit elements.
        private VisualElement? _layer;
        private Label? _roomTitleLabel, _scriptPathLabel, _workersHeaderLabel, _workerDetailLabel, _searchCountLabel, _statusLabel, _noticeLabel;
        private VisualElement? _controllersBar, _entryPillsBar, _noticeCard;
        private Button? _pauseBtn, _stepBtn, _followBtn, _prevMatchBtn, _nextMatchBtn, _closeBtn;
        private TextField? _searchField;
        private ListView? _workersList;
        private ListView? _disasmList;

        // Public/internal inspection for tests and self-test.
        internal bool IsOpen => _open;
        internal bool IsPauseHeld => _pauseHeld;
        internal AtelViewState State => _state;
        internal AtelScriptData? Script => _state.Script;
        internal int SelectedWorker => _state.SelectedWorker;
        internal bool Follow => _state.Follow;
        internal ulong LastSeq => _state.LastSeq;
        internal string StatusText => _statusLabel?.text ?? "";
        internal string NoticeText => _noticeLabel?.text ?? "";
        internal bool NoticeVisible => _noticeCard != null && _noticeCard.style.display.value != DisplayStyle.None;
        internal double LastPollWorkersMs => _lastPollWorkersMs;
        internal double LastUiSyncMs => _lastUiSyncMs;
        internal long NativePollCount => _nativePollCount;
        internal IReadOnlyList<AtelLiveWorker> LastLiveWorkers => _liveScratch;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (!BuildFlavor.IsDev || GameHost.Instance is not { } host || GameSettings.Flag("no-game")) return;
            if (host.GetComponent<AtelView>() == null) host.gameObject.AddComponent<AtelView>();
        }

        /// <summary>Called by the debug launcher's built-in "Atel scripts" entry.</summary>
        internal static void OpenFromLauncher()
        {
            if (GameHost.Instance is not { } host) return;
            if (Instance == null) host.gameObject.AddComponent<AtelView>();
            Instance?.Show(host);
        }

        private void Awake()
        {
            Instance = this;
            _previousClaim = PcMenuRouting.EscapeClaimed;
            _claim = () => Open || _previousClaim?.Invoke() == true;
            PcMenuRouting.EscapeClaimed = _claim;
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
            ReleasePause();
            if (GameHost.Instance is { } host) host.Capture(this, false);
            _layer?.RemoveFromHierarchy();
            if (PcMenuRouting.EscapeClaimed == _claim) PcMenuRouting.EscapeClaimed = _previousClaim;
        }

        // ---- Open / Close -----------------------------------------------------------------------------------------------

        internal void Show(GameHost host, string? which = null)
        {
            if (_open || Ui.Instance is not { } ui) return;
            if (!_built && !Build(ui.GetComponent<UIDocument>()?.rootVisualElement)) return;
            _open = true;
            _whichOverride = string.IsNullOrWhiteSpace(which) ? null : which!.Trim();
            if (!_captured) { _captured = true; host.Capture(this, true); }
            _layer!.BringToFront();
            Ui.Show(_layer, true);
            _lastPcLine = -1;
            _lastRenderedSeq = 0;
            _repeatDir = 0;

            ReloadDisasm(host);
            PollLiveWorkers(host, forceUiSync: true);
            UpdatePauseButtons(host);
            Debug.Log($"ffx atel-view: opened (map {_loadedMap}, battle={_loadedBattle}, workers={_state.Script?.Workers.Length ?? 0})");
        }

        internal void Close()
        {
            if (!_open) return;
            _open = false;
            _repeatDir = 0;
            ReleasePause();
            if (_searchField != null) _searchField.Blur();
            if (_layer != null) Ui.Show(_layer, false);
            Debug.Log("ffx atel-view: closed");
        }

        /// <summary>Opens the view in EditMode tests with a synthetic model (no live GameHost).</summary>
        internal void OpenForTest(VisualElement root, AtelScriptData script)
        {
            if (!_built && !Build(root)) return;
            _open = true;
            _state.SetScript(script);
            Ui.Show(_layer!, true);
            SyncHeaderAndLists();
        }

        // ---- Pause / Step / Resume (always via GameHost.HoldPause) ------------------------------------------------------

        internal bool SetPause(bool on)
        {
            if (GameHost.Instance is not { Game: { } game } host) return false;
            if (on == _pauseHeld)
            {
                UpdatePauseButtons(host);
                return true;
            }
            if (on)
            {
                host.HoldPause(PauseOwner, true, out bool refused);
                if (refused)
                {
                    host.HoldPause(PauseOwner, false);
                    SetStatus("Pause refused: " + game.LastError);
                    UpdatePauseButtons(host);
                    return false;
                }
                _pauseHeld = true;
                SetStatus("Paused at frame boundary (held by Atel scripts).");
            }
            else
            {
                ReleasePause();
                string others = host.PauseHolds.Others(PauseOwner);
                SetStatus(string.IsNullOrEmpty(others) ? "Resumed." : "Released hold (still paused by " + others + ").");
            }
            UpdatePauseButtons(host);
            return true;
        }

        internal bool TogglePause() => SetPause(!_pauseHeld);

        internal bool StepOne()
        {
            if (GameHost.Instance is not { Game: { } game } host) return false;
            if (!_pauseHeld && !game.IsPaused)
            {
                SetStatus("Pause first before stepping.");
                return false;
            }
            if (!game.Step(1))
            {
                SetStatus("Step failed: " + game.LastError);
                return false;
            }
            SetStatus("Stepped 1 update.");
            UpdatePauseButtons(host);
            return true;
        }

        private void ReleasePause()
        {
            if (!_pauseHeld) return;
            _pauseHeld = false;
            if (GameHost.Instance is { } host) host.HoldPause(PauseOwner, false);
        }

        internal void SelectWorker(int index)
        {
            bool changed = _state.SelectWorker(index);
            if (!changed)
            {
                ScrollToPcIfFollowing(force: false);
                return;
            }
            _lastPcLine = -1;
            SyncDisasmForSelectedWorker();
            _workersList?.RefreshItems();
            _workersList?.ScrollToItem(index);
            ScrollToPcIfFollowing(force: true);
        }

        internal void SetFollow(bool on)
        {
            _state.SetFollow(on);
            UpdateFollowButton();
            if (on) ScrollToPcIfFollowing(force: true);
        }

        internal void SetSearchText(string query)
        {
            if (_searchField != null) _searchField.SetValueWithoutNotify(query);
            OnSearchChanged(query);
        }

        internal bool NextSearchMatch() => JumpSearchMatch(1);
        internal bool PrevSearchMatch() => JumpSearchMatch(-1);

        // ---- Per-frame update (ZERO cost when closed) -------------------------------------------------------------------

        private void Update()
        {
            // Fast path when closed and closing keys have been released: nothing per frame, zero allocations.
            if (!_open && !_captured) return;

            var host = GameHost.Instance;
            if (!_open)
            {
                var keys = Keyboard.current;
                var pad = Gamepad.current;
                var mouse = Mouse.current;
                bool held = keys != null && (keys.escapeKey.isPressed || FfxuKeys.Held(keys, FfxuAction.DebugLauncher))
                    || pad != null && pad.buttonEast.isPressed
                    || mouse != null && (mouse.leftButton.isPressed || mouse.backButton.isPressed);
                if (!held)
                {
                    _captured = false;
                    host?.Capture(this, false);
                    GameInput.BlockHeldInput();
                }
                return;
            }

            if (HandleInput()) return;

            if (host != null && host.Started && host.Game != null)
            {
                // Detect room or battle change and refresh disassembly (native cache drops on room change).
                var snap = host.View.Current;
                if (snap != null && _whichOverride == null)
                {
                    var w = snap.World;
                    if (w.Map != _loadedMap || w.Battle != _loadedBattle
                        || !string.Equals(w.Event, _loadedEvent, StringComparison.Ordinal))
                    {
                        ReloadDisasm(host);
                    }
                }

                PollLiveWorkers(host, forceUiSync: false);

                bool isPaused = host.Game.IsPaused || _pauseHeld;
                if (isPaused != _lastPausedShown) UpdatePauseButtons(host);
            }
        }

        private bool HandleInput()
        {
            var kb = Keyboard.current;
            var gp = Gamepad.current;

            bool close = kb != null && kb.escapeKey.wasPressedThisFrame
                || gp != null && gp.buttonEast.wasPressedThisFrame
                || PcMenuRouting.MouseBack;
            if (close)
            {
                Close();
                return true;
            }

            bool searchFocused = IsSearchFocused();

            // Keyboard shortcuts (when not typing in search box).
            if (kb != null && !searchFocused)
            {
                if (FfxuKeys.Pressed(kb, FfxuAction.DebugLauncher))
                {
                    Close();
                    return true;
                }
                if (kb.slashKey.wasPressedThisFrame
                    || ((kb.leftCtrlKey.isPressed || kb.rightCtrlKey.isPressed) && kb.fKey.wasPressedThisFrame))
                {
                    _searchField?.Focus();
                    return false;
                }
                if (kb.spaceKey.wasPressedThisFrame || kb.pKey.wasPressedThisFrame) TogglePause();
                else if (kb.periodKey.wasPressedThisFrame) StepOne();
                else if (kb.fKey.wasPressedThisFrame) SetFollow(!_state.Follow);
                else if (kb.f3Key.wasPressedThisFrame || kb.enterKey.wasPressedThisFrame || kb.numpadEnterKey.wasPressedThisFrame)
                {
                    bool shift = kb.leftShiftKey.isPressed || kb.rightShiftKey.isPressed;
                    JumpSearchMatch(shift ? -1 : 1);
                }
                else if (kb.pageDownKey.wasPressedThisFrame) ScrollDisasmByPages(1);
                else if (kb.pageUpKey.wasPressedThisFrame) ScrollDisasmByPages(-1);

                int dir = 0;
                if (kb.upArrowKey.isPressed || kb.wKey.isPressed) dir = -1;
                else if (kb.downArrowKey.isPressed || kb.sKey.isPressed) dir = 1;
                StepWorkerWithRepeat(dir);
            }
            else if (gp == null)
            {
                _repeatDir = 0;
            }

            // Gamepad controls.
            if (gp != null)
            {
                if (gp.buttonWest.wasPressedThisFrame) TogglePause();
                else if (gp.buttonNorth.wasPressedThisFrame) StepOne();
                else if (gp.buttonSouth.wasPressedThisFrame) SetFollow(!_state.Follow);
                else if (gp.leftShoulder.wasPressedThisFrame) CycleController(-1);
                else if (gp.rightShoulder.wasPressedThisFrame) CycleController(1);

                float ly = gp.leftStick.y.ReadValue();
                bool upNow = gp.dpad.up.isPressed || ly > 0.55f;
                bool downNow = gp.dpad.down.isPressed || ly < -0.55f;
                int padDir = upNow ? -1 : (downNow ? 1 : 0);
                if (padDir != 0)
                {
                    if ((padDir < 0 && !_padUpWas) || (padDir > 0 && !_padDownWas))
                    {
                        StepWorkerSelection(padDir);
                        _repeatDir = padDir;
                        _repeatAt = Time.realtimeSinceStartupAsDouble + RepeatDelay;
                    }
                    else if (Time.realtimeSinceStartupAsDouble >= _repeatAt)
                    {
                        StepWorkerSelection(padDir);
                        _repeatAt = Time.realtimeSinceStartupAsDouble + RepeatEvery;
                    }
                }
                _padUpWas = upNow;
                _padDownWas = downNow;

                float ry = gp.rightStick.y.ReadValue();
                if (Mathf.Abs(ry) > 0.25f) ScrollDisasmByPixels(-ry * 420f * Time.unscaledDeltaTime);
            }
            return false;
        }

        private void StepWorkerWithRepeat(int dir)
        {
            if (dir == 0)
            {
                _repeatDir = 0;
                return;
            }
            double now = Time.realtimeSinceStartupAsDouble;
            if (dir != _repeatDir)
            {
                _repeatDir = dir;
                _repeatAt = now + RepeatDelay;
                StepWorkerSelection(dir);
            }
            else if (now >= _repeatAt)
            {
                _repeatAt = now + RepeatEvery;
                StepWorkerSelection(dir);
            }
        }

        private void StepWorkerSelection(int delta)
        {
            if (_state.StepWorker(delta))
            {
                _lastPcLine = -1;
                SyncDisasmForSelectedWorker();
                _workersList?.RefreshItems();
                _workersList?.ScrollToItem(_state.SelectedWorker);
                ScrollToPcIfFollowing(force: true);
            }
        }

        private void ScrollDisasmByPages(int pages)
        {
            if (_disasmList == null) return;
            var sv = _disasmList.Q<ScrollView>();
            if (sv == null) return;
            float pageH = Mathf.Max(120f, _disasmList.contentRect.height - DisasmRowHeight * 2f);
            sv.scrollOffset = new Vector2(sv.scrollOffset.x, Mathf.Max(0f, sv.scrollOffset.y + pages * pageH));
        }

        private void ScrollDisasmByPixels(float dy)
        {
            if (_disasmList == null) return;
            var sv = _disasmList.Q<ScrollView>();
            if (sv == null) return;
            sv.scrollOffset = new Vector2(sv.scrollOffset.x, Mathf.Max(0f, sv.scrollOffset.y + dy));
        }

        private void CycleController(int delta)
        {
            var script = _state.Script;
            if (script == null || script.Controllers.Length <= 1 || GameHost.Instance is not { } host) return;
            int idx = 0;
            for (int i = 0; i < script.Controllers.Length; i++)
            {
                if (script.Controllers[i].Controller == script.Controller) { idx = i; break; }
            }
            idx = (idx + delta + script.Controllers.Length) % script.Controllers.Length;
            int nextCtrl = script.Controllers[idx].Controller;
            _whichOverride = "ctrl:" + nextCtrl;
            ReloadDisasm(host);
            PollLiveWorkers(host, forceUiSync: true);
        }

        private bool IsSearchFocused() =>
            _searchField != null && _searchField.panel != null && _searchField.panel.focusController?.focusedElement != null
            && (_searchField.panel.focusController.focusedElement == _searchField
                || (_searchField.panel.focusController.focusedElement is VisualElement ve && _searchField.Contains(ve)));

        // ---- Native data loading & live polling -------------------------------------------------------------------------

        private void ReloadDisasm(GameHost host)
        {
            if (host.Game is not { } game) return;
            var snap = host.View.Current;
            _loadedMap = snap != null ? snap.World.Map : -1;
            _loadedBattle = snap != null && snap.World.Battle;
            _loadedEvent = snap?.World.Event ?? "";

            string json = game.AtelDisasm(_whichOverride);
            var parsed = AtelScriptData.ParseJson(json);
            if (parsed == null)
            {
                parsed = new AtelScriptData(
                    ready: false,
                    battle: _loadedBattle,
                    map: _loadedMap,
                    ev: _loadedEvent,
                    place: "",
                    level: snap?.World.Level ?? "",
                    source: "",
                    controller: -1,
                    cameraWorker: -1,
                    actorCount: 0,
                    reason: string.IsNullOrEmpty(json)
                        ? "Native plugin does not export ffxu_atel_disasm."
                        : "Could not parse disassembly response.",
                    controllers: Array.Empty<AtelControllerInfo>(),
                    workers: Array.Empty<AtelWorkerData>());
            }
            _state.SetScript(parsed);
            _lastPcLine = -1;
            SyncHeaderAndLists();
        }

        private void PollLiveWorkers(GameHost host, bool forceUiSync)
        {
            if (host.Game is not { } game) return;

            _nativePollCount++;
            long t0 = Stopwatch.GetTimestamp();
            int len = game.AtelWorkersInto(ref _workersBuf);
            ulong seq = 0;
            bool decoded = len > 0 && AtelWorkersCodec.Decode(_workersBuf, len, _liveScratch, out seq);
            long t1 = Stopwatch.GetTimestamp();
            _lastPollWorkersMs = (t1 - t0) * 1000.0 / Stopwatch.Frequency;

            if (!decoded)
            {
                _lastUiSyncMs = 0;
                return;
            }

            long t2 = Stopwatch.GetTimestamp();
            bool changed = _state.ApplyLiveWorkers(_liveScratch, seq);
            if (changed || forceUiSync || seq != _lastRenderedSeq)
            {
                _lastRenderedSeq = seq;
                UpdateWorkersHeader(host);
                _workersList?.RefreshItems();

                int newPcLine = _state.CurrentPcLineIndex(_state.SelectedWorker);
                if (newPcLine != _lastPcLine)
                {
                    int oldPcLine = _lastPcLine;
                    _lastPcLine = newPcLine;
                    if (_disasmList != null)
                    {
                        if (oldPcLine >= 0 && oldPcLine < _disasmLineItems.Count) _disasmList.RefreshItem(oldPcLine);
                        if (newPcLine >= 0 && newPcLine < _disasmLineItems.Count) _disasmList.RefreshItem(newPcLine);
                    }
                    if (_state.Follow && newPcLine >= 0) ScrollDisasmToLine(newPcLine);
                }
                UpdateWorkerDetailHeader();
            }
            long t3 = Stopwatch.GetTimestamp();
            _lastUiSyncMs = (t3 - t2) * 1000.0 / Stopwatch.Frequency;
        }

        // ---- UI syncing -------------------------------------------------------------------------------------------------

        private void SyncHeaderAndLists()
        {
            var script = _state.Script;
            var host = GameHost.Instance;
            if (script == null)
            {
                Ui.Text(_roomTitleLabel!, "Atel scripts");
                Ui.Text(_scriptPathLabel!, "");
                ShowNotice("No script data available.");
                return;
            }

            string roomHeader;
            if (script.Battle)
            {
                roomHeader = $"Battle  ·  map {script.Map}  ·  {(string.IsNullOrEmpty(script.Event) ? "battle" : script.Event)}";
            }
            else
            {
                string title = !string.IsNullOrEmpty(script.Place)
                    ? script.Place
                    : (!string.IsNullOrEmpty(script.Level) ? script.Level : (host?.View.Current?.World.Level ?? ""));
                string evTag = string.IsNullOrEmpty(script.Event) ? "event" : script.Event;
                roomHeader = string.IsNullOrEmpty(title)
                    ? $"Map {script.Map}  ·  {evTag}"
                    : $"{title}  ·  map {script.Map}  ·  {evTag}";
            }
            Ui.Text(_roomTitleLabel!, roomHeader);
            Ui.Text(_scriptPathLabel!, string.IsNullOrEmpty(script.Source) ? "(no script source)" : script.Source);

            RebuildControllerChips(script);

            _workerIndexItems.Clear();
            for (int i = 0; i < script.Workers.Length; i++) _workerIndexItems.Add(i);
            if (_workersList != null)
            {
                _workersList.itemsSource = _workerIndexItems;
                _workersList.Rebuild();
            }

            if (!script.Ready)
            {
                ShowNotice(string.IsNullOrEmpty(script.Reason)
                    ? "Disassembly is not available for this scene yet."
                    : script.Reason);
                _disasmLineItems.Clear();
                if (_disasmList != null)
                {
                    _disasmList.itemsSource = _disasmLineItems;
                    _disasmList.Rebuild();
                }
                UpdateWorkerDetailHeader();
            }
            else
            {
                HideNotice();
                SyncDisasmForSelectedWorker();
                ScrollToPcIfFollowing(force: true);
            }

            UpdateWorkersHeader(host);
            UpdateSearchCountLabel();
        }

        private void RebuildControllerChips(AtelScriptData script)
        {
            if (_controllersBar == null) return;
            _controllersBar.Clear();
            if (script.Controllers.Length <= 1)
            {
                Ui.Show(_controllersBar, false);
                return;
            }
            Ui.Show(_controllersBar, true);
            var lbl = new Label("Controllers:") { pickingMode = PickingMode.Ignore };
            lbl.style.fontSize = 11;
            lbl.style.color = TextSub;
            lbl.style.marginRight = 6;
            _controllersBar.Add(lbl);

            for (int i = 0; i < script.Controllers.Length; i++)
            {
                var c = script.Controllers[i];
                int ctrlId = c.Controller;
                bool active = ctrlId == script.Controller;
                var btn = MakeBarButton($"Ctrl {ctrlId} ({c.Workers}w)", () =>
                {
                    if (GameHost.Instance is not { } h) return;
                    _whichOverride = "ctrl:" + ctrlId;
                    ReloadDisasm(h);
                    PollLiveWorkers(h, forceUiSync: true);
                });
                btn.style.height = 22;
                btn.style.fontSize = 11;
                btn.style.marginRight = 4;
                if (active)
                {
                    btn.style.backgroundColor = ButtonPauseBg;
                    btn.style.color = TextGold;
                    btn.style.borderTopColor = btn.style.borderBottomColor = btn.style.borderLeftColor = btn.style.borderRightColor = TextGold;
                }
                _controllersBar.Add(btn);
            }
        }

        private void SyncDisasmForSelectedWorker()
        {
            _disasmLineItems.Clear();
            var w = _state.CurrentWorker;
            if (w != null)
            {
                for (int i = 0; i < w.Lines.Length; i++) _disasmLineItems.Add(i);
            }
            // Compute the live PC line BEFORE Rebuild() so BindDisasmRow highlights it immediately.
            _lastPcLine = _state.CurrentPcLineIndex(_state.SelectedWorker);
            if (_disasmList != null)
            {
                _disasmList.itemsSource = _disasmLineItems;
                _disasmList.Rebuild();
            }
            RebuildEntryPills(w);
            UpdateWorkerDetailHeader();
        }

        private void RebuildEntryPills(AtelWorkerData? w)
        {
            if (_entryPillsBar == null) return;
            _entryPillsBar.Clear();
            if (w == null || w.Entries.Length == 0)
            {
                Ui.Show(_entryPillsBar, false);
                return;
            }
            Ui.Show(_entryPillsBar, true);
            int limit = Math.Min(w.Entries.Length, MaxEntryPills);
            for (int i = 0; i < limit; i++)
            {
                int entryIdx = w.Entries[i].Index;
                var pill = MakeBarButton("e" + entryIdx, () =>
                {
                    int line = w.FindLineByEntry(entryIdx);
                    if (line >= 0) ScrollDisasmToLine(line);
                });
                pill.style.height = 20;
                pill.style.paddingLeft = pill.style.paddingRight = 6;
                pill.style.fontSize = 11;
                pill.style.marginRight = 4;
                _entryPillsBar.Add(pill);
            }
            if (w.Entries.Length > limit)
            {
                var more = new Label("+" + (w.Entries.Length - limit) + " more") { pickingMode = PickingMode.Ignore };
                more.style.fontSize = 11;
                more.style.color = TextDim;
                more.style.unityTextAlign = TextAnchor.MiddleLeft;
                _entryPillsBar.Add(more);
            }
        }

        private void UpdateWorkersHeader(GameHost? host)
        {
            if (_workersHeaderLabel == null) return;
            int count = _state.Script?.Workers.Length ?? 0;
            bool paused = _pauseHeld || host?.Game?.IsPaused == true;
            string suffix = paused ? "PAUSED" : ("seq #" + _state.LastSeq);
            Ui.Text(_workersHeaderLabel, $"WORKERS ({count})  ·  {suffix}");
        }

        private void UpdateWorkerDetailHeader()
        {
            if (_workerDetailLabel == null) return;
            var w = _state.CurrentWorker;
            if (w == null)
            {
                Ui.Text(_workerDetailLabel, "No worker selected");
                return;
            }
            string tags = "";
            if (w.IsCamera) tags += "  [CAM]";
            if (w.IsActor) tags += "  [ACTOR]";

            string liveStr;
            if (_state.TryGetLiveWorker(w.Index, out var live))
            {
                string pcStr = live.HasPcOffset ? ("0x" + live.PcOffset.ToString("x4"))
                    : (live.Pc != 0 ? ("0x" + live.Pc.ToString("x8")) : "none");
                string stateStr = live.PcMoved ? "MOVED"
                    : (live.Wait != 0 ? ("WAIT(" + live.Wait + ")")
                    : (live.NativeWaiting ? "WAIT"
                    : (live.Pc != 0 ? "RUN" : "IDLE")));
                liveStr = $"e{live.Entry}  L{live.Level}  PC {pcStr}  {stateStr}";
            }
            else
            {
                liveStr = "no live sample";
            }

            Ui.Text(_workerDetailLabel, $"Worker #{w.Index} · {w.KindName}{tags} · {w.Entries.Length} entries · {w.Instructions.Length} insns  |  {liveStr}");
        }

        private void UpdatePauseButtons(GameHost? host)
        {
            bool paused = _pauseHeld || host?.Game?.IsPaused == true;
            _lastPausedShown = paused;
            if (_pauseBtn != null)
            {
                _pauseBtn.text = _pauseHeld ? "Resume (Space)" : (paused ? "Pause (other)" : "Pause (Space)");
                _pauseBtn.style.backgroundColor = _pauseHeld ? ButtonPauseBg : ButtonBg;
                _pauseBtn.style.color = _pauseHeld ? TextGold : TextCream;
            }
            if (_stepBtn != null)
            {
                _stepBtn.SetEnabled(paused);
                _stepBtn.style.opacity = paused ? 1f : 0.45f;
            }
            UpdateWorkersHeader(host);
        }

        private void UpdateFollowButton()
        {
            if (_followBtn == null) return;
            bool on = _state.Follow;
            _followBtn.text = on ? "Follow: ON (F)" : "Follow: OFF (F)";
            _followBtn.style.backgroundColor = on ? ButtonActiveBg : ButtonBg;
            _followBtn.style.color = on ? TextLit : TextCream;
        }

        private void OnSearchChanged(string query)
        {
            _state.SetSearch(query);
            UpdateSearchCountLabel();
            _disasmList?.RefreshItems();
            if (_state.Matches.Count > 0 && _state.ActiveMatchIndex >= 0)
            {
                var m = _state.Matches[_state.ActiveMatchIndex];
                if (m.WorkerIndex == _state.SelectedWorker) ScrollDisasmToLine(m.LineIndex);
            }
            else if (string.IsNullOrEmpty(_state.SearchQuery))
            {
                ScrollToPcIfFollowing(force: false);
            }
        }

        private bool JumpSearchMatch(int delta)
        {
            if (!_state.StepSearchMatch(delta, out var match)) return false;
            SyncDisasmForSelectedWorker();
            _workersList?.RefreshItems();
            _workersList?.ScrollToItem(match.WorkerIndex);
            ScrollDisasmToLine(match.LineIndex);
            UpdateSearchCountLabel();
            return true;
        }

        private void UpdateSearchCountLabel()
        {
            if (_searchCountLabel == null) return;
            if (string.IsNullOrEmpty(_state.SearchQuery))
            {
                Ui.Text(_searchCountLabel, "");
                return;
            }
            int total = _state.Matches.Count;
            if (total == 0) Ui.Text(_searchCountLabel, "0 matches");
            else Ui.Text(_searchCountLabel, $"{_state.ActiveMatchIndex + 1}/{total}");
        }

        private void ScrollToPcIfFollowing(bool force)
        {
            if (!_state.Follow && !force) return;
            int line = _state.CurrentPcLineIndex(_state.SelectedWorker);
            if (line >= 0) ScrollDisasmToLine(line);
        }

        private void ScrollDisasmToLine(int line)
        {
            if (_disasmList == null || line < 0 || line >= _disasmLineItems.Count) return;
            var sv = _disasmList.Q<ScrollView>();
            float viewH = _disasmList.contentRect.height;
            if (sv != null && !float.IsNaN(viewH) && viewH > DisasmRowHeight * 2f)
            {
                float targetY = Mathf.Max(0f, line * DisasmRowHeight - viewH * 0.4f);
                sv.scrollOffset = new Vector2(sv.scrollOffset.x, targetY);
            }
            else
            {
                _disasmList.ScrollToItem(line);
            }
        }

        private void ShowNotice(string message)
        {
            if (_noticeCard == null || _noticeLabel == null) return;
            Ui.Text(_noticeLabel, message);
            Ui.Show(_noticeCard, true);
        }

        private void HideNotice()
        {
            if (_noticeCard != null) Ui.Show(_noticeCard, false);
        }

        private void SetStatus(string text)
        {
            if (_statusLabel != null) Ui.Text(_statusLabel, text);
        }

        // ---- UI Toolkit construction ------------------------------------------------------------------------------------

        private sealed class WorkerRowWidgets
        {
            public VisualElement Root = null!;
            public Label Title = null!;
            public Label BadgeCam = null!;
            public Label BadgeActor = null!;
            public Label Entries = null!;
            public Label LiveLine = null!;
            public Label StateTag = null!;
        }

        private sealed class DisasmRowWidgets
        {
            public VisualElement Root = null!;
            public Label Marker = null!;
            public Label Offset = null!;
            public Label Code = null!;
            public Label Native = null!;
        }

        private bool Build(VisualElement? root)
        {
            if (root == null) return false;

            _layer = new VisualElement { name = "atel-view-layer", pickingMode = PickingMode.Position };
            _layer.style.position = Position.Absolute;
            _layer.style.left = 0; _layer.style.right = 0; _layer.style.top = 0; _layer.style.bottom = 0;
            _layer.style.backgroundColor = BgColor;
            _layer.style.flexDirection = FlexDirection.Column;
            Ui.Show(_layer, false);

            BuildTopBar(_layer);
            BuildBody(_layer);
            BuildFooter(_layer);

            root.Add(_layer);
            _built = true;
            UpdateFollowButton();
            return true;
        }

        private void BuildTopBar(VisualElement parent)
        {
            var top = new VisualElement { name = "atel-view-topbar", pickingMode = PickingMode.Position };
            top.style.flexShrink = 0;
            top.style.backgroundColor = BarBgColor;
            top.style.borderBottomWidth = 1;
            top.style.borderBottomColor = BorderColor;
            top.style.paddingLeft = 14; top.style.paddingRight = 12;
            top.style.paddingTop = 8; top.style.paddingBottom = 8;
            top.style.flexDirection = FlexDirection.Column;
            parent.Add(top);

            // Row 1: Room info + Pause/Step/Follow + Search + Close
            var row1 = new VisualElement { pickingMode = PickingMode.Ignore };
            row1.style.flexDirection = FlexDirection.Row;
            row1.style.alignItems = Align.Center;
            top.Add(row1);

            var titleBox = new VisualElement { pickingMode = PickingMode.Ignore };
            titleBox.style.flexDirection = FlexDirection.Column;
            titleBox.style.flexGrow = 1;
            titleBox.style.flexShrink = 1;
            titleBox.style.marginRight = 10;
            row1.Add(titleBox);

            _roomTitleLabel = new Label("Atel scripts") { name = "atel-room-title", pickingMode = PickingMode.Ignore };
            _roomTitleLabel.style.fontSize = 15;
            _roomTitleLabel.style.unityFontStyleAndWeight = FontStyle.Bold;
            _roomTitleLabel.style.color = TextCream;
            _roomTitleLabel.style.overflow = Overflow.Hidden;
            titleBox.Add(_roomTitleLabel);

            _scriptPathLabel = new Label("") { name = "atel-script-path", pickingMode = PickingMode.Ignore };
            _scriptPathLabel.style.fontSize = 11;
            _scriptPathLabel.style.color = TextSub;
            _scriptPathLabel.style.overflow = Overflow.Hidden;
            titleBox.Add(_scriptPathLabel);

            _pauseBtn = MakeBarButton("Pause (Space)", () => TogglePause());
            _pauseBtn.name = "atel-pause-btn";
            _pauseBtn.style.marginRight = 6;
            row1.Add(_pauseBtn);

            _stepBtn = MakeBarButton("Step 1 (.)", () => StepOne());
            _stepBtn.name = "atel-step-btn";
            _stepBtn.style.marginRight = 6;
            row1.Add(_stepBtn);

            _followBtn = MakeBarButton("Follow: ON (F)", () => SetFollow(!_state.Follow));
            _followBtn.name = "atel-follow-btn";
            _followBtn.style.marginRight = 10;
            row1.Add(_followBtn);

            _searchField = new TextField { name = "atel-search" };
            _searchField.style.width = 210;
            _searchField.style.height = 28;
            _searchField.style.marginRight = 4;
            _searchField.style.marginTop = _searchField.style.marginBottom = 0;
            _searchField.style.fontSize = 12;
            _searchField.textEdition.placeholder = "Search text or native…";
            if (_searchField.Q(className: TextField.inputUssClassName) is { } searchInput)
            {
                searchInput.style.backgroundColor = (Color)new Color32(0x16, 0x36, 0x42, 255);
                searchInput.style.color = TextCream;
                searchInput.style.borderTopWidth = searchInput.style.borderBottomWidth = searchInput.style.borderLeftWidth = searchInput.style.borderRightWidth = 1;
                searchInput.style.borderTopColor = searchInput.style.borderBottomColor = searchInput.style.borderLeftColor = searchInput.style.borderRightColor = BorderColor;
                searchInput.style.borderTopLeftRadius = searchInput.style.borderTopRightRadius = searchInput.style.borderBottomLeftRadius = searchInput.style.borderBottomRightRadius = 4;
                searchInput.style.paddingLeft = 8; searchInput.style.paddingRight = 8;
                searchInput.style.paddingTop = 2; searchInput.style.paddingBottom = 2;
                searchInput.style.unityTextAlign = TextAnchor.MiddleLeft;
                searchInput.style.fontSize = 12;
            }
            _searchField.RegisterValueChangedCallback(e => OnSearchChanged(e.newValue));
            _searchField.RegisterCallback<KeyDownEvent>(e =>
            {
                if (e.keyCode == KeyCode.Return || e.keyCode == KeyCode.KeypadEnter)
                {
                    JumpSearchMatch(e.shiftKey ? -1 : 1);
                    e.StopPropagation();
                }
                else if (e.keyCode == KeyCode.Escape)
                {
                    Close();
                    e.StopPropagation();
                }
            });
            row1.Add(_searchField);

            _searchCountLabel = new Label("") { name = "atel-search-count", pickingMode = PickingMode.Ignore };
            _searchCountLabel.style.minWidth = 52;
            _searchCountLabel.style.fontSize = 11;
            _searchCountLabel.style.color = TextSub;
            _searchCountLabel.style.unityTextAlign = TextAnchor.MiddleCenter;
            _searchCountLabel.style.marginRight = 4;
            row1.Add(_searchCountLabel);

            _prevMatchBtn = MakeBarButton("◀", () => JumpSearchMatch(-1));
            _prevMatchBtn.style.width = 26;
            _prevMatchBtn.style.paddingLeft = _prevMatchBtn.style.paddingRight = 0;
            _prevMatchBtn.style.marginRight = 3;
            row1.Add(_prevMatchBtn);

            _nextMatchBtn = MakeBarButton("▶", () => JumpSearchMatch(1));
            _nextMatchBtn.style.width = 26;
            _nextMatchBtn.style.paddingLeft = _nextMatchBtn.style.paddingRight = 0;
            _nextMatchBtn.style.marginRight = 8;
            row1.Add(_nextMatchBtn);

            _closeBtn = new Button(Close) { name = "atel-close-btn", text = "×", focusable = false };
            _closeBtn.tooltip = "Close (Esc)";
            _closeBtn.style.width = 30;
            _closeBtn.style.height = 28;
            _closeBtn.style.paddingLeft = _closeBtn.style.paddingRight = 0;
            _closeBtn.style.paddingTop = 0; _closeBtn.style.paddingBottom = 2;
            _closeBtn.style.fontSize = 20;
            _closeBtn.style.unityFontStyleAndWeight = FontStyle.Bold;
            _closeBtn.style.color = TextSub;
            _closeBtn.style.backgroundColor = ButtonBg;
            _closeBtn.style.borderTopWidth = _closeBtn.style.borderBottomWidth = _closeBtn.style.borderLeftWidth = _closeBtn.style.borderRightWidth = 1;
            _closeBtn.style.borderTopColor = _closeBtn.style.borderBottomColor = _closeBtn.style.borderLeftColor = _closeBtn.style.borderRightColor = BorderColor;
            _closeBtn.style.borderTopLeftRadius = _closeBtn.style.borderTopRightRadius = _closeBtn.style.borderBottomLeftRadius = _closeBtn.style.borderBottomRightRadius = 4;
            row1.Add(_closeBtn);

            // Row 2: optional controller switcher (shown in battles / multi-controller scenes).
            _controllersBar = new VisualElement { name = "atel-controllers-bar", pickingMode = PickingMode.Ignore };
            _controllersBar.style.flexDirection = FlexDirection.Row;
            _controllersBar.style.alignItems = Align.Center;
            _controllersBar.style.marginTop = 6;
            Ui.Show(_controllersBar, false);
            top.Add(_controllersBar);
        }

        private void BuildBody(VisualElement parent)
        {
            var body = new VisualElement { name = "atel-view-body", pickingMode = PickingMode.Ignore };
            body.style.flexGrow = 1;
            body.style.flexDirection = FlexDirection.Row;
            body.style.overflow = Overflow.Hidden;
            parent.Add(body);

            // Left pane: workers list.
            var left = new VisualElement { name = "atel-workers-pane", pickingMode = PickingMode.Position };
            left.style.width = 310;
            left.style.flexShrink = 0;
            left.style.backgroundColor = PanelBgColor;
            left.style.borderRightWidth = 1;
            left.style.borderRightColor = BorderColor;
            left.style.flexDirection = FlexDirection.Column;
            body.Add(left);

            var leftHdr = new VisualElement { pickingMode = PickingMode.Ignore };
            leftHdr.style.backgroundColor = SubBarBgColor;
            leftHdr.style.borderBottomWidth = 1;
            leftHdr.style.borderBottomColor = SubtleBorderColor;
            leftHdr.style.paddingLeft = 10; leftHdr.style.paddingRight = 10;
            leftHdr.style.paddingTop = 6; leftHdr.style.paddingBottom = 6;
            _workersHeaderLabel = new Label("WORKERS (0)") { name = "atel-workers-header", pickingMode = PickingMode.Ignore };
            _workersHeaderLabel.style.fontSize = 11;
            _workersHeaderLabel.style.unityFontStyleAndWeight = FontStyle.Bold;
            _workersHeaderLabel.style.color = TextSub;
            leftHdr.Add(_workersHeaderLabel);
            left.Add(leftHdr);

            _workersList = new ListView
            {
                name = "atel-workers-list",
                fixedItemHeight = WorkerRowHeight,
                virtualizationMethod = CollectionVirtualizationMethod.FixedHeight,
                selectionType = SelectionType.None,
                makeItem = MakeWorkerRow,
                bindItem = BindWorkerRow
            };
            _workersList.style.flexGrow = 1;
            left.Add(_workersList);

            // Right pane: disassembly view.
            var right = new VisualElement { name = "atel-disasm-pane", pickingMode = PickingMode.Position };
            right.style.flexGrow = 1;
            right.style.flexShrink = 1;
            right.style.flexDirection = FlexDirection.Column;
            right.style.backgroundColor = BgColor;
            body.Add(right);

            var rightHdr = new VisualElement { pickingMode = PickingMode.Ignore };
            rightHdr.style.backgroundColor = SubBarBgColor;
            rightHdr.style.borderBottomWidth = 1;
            rightHdr.style.borderBottomColor = SubtleBorderColor;
            rightHdr.style.paddingLeft = 12; rightHdr.style.paddingRight = 12;
            rightHdr.style.paddingTop = 6; rightHdr.style.paddingBottom = 6;
            rightHdr.style.flexDirection = FlexDirection.Column;
            right.Add(rightHdr);

            _workerDetailLabel = new Label("No worker selected") { name = "atel-worker-detail", pickingMode = PickingMode.Ignore };
            _workerDetailLabel.style.fontSize = 12;
            _workerDetailLabel.style.unityFontStyleAndWeight = FontStyle.Bold;
            _workerDetailLabel.style.color = TextCream;
            rightHdr.Add(_workerDetailLabel);

            _entryPillsBar = new VisualElement { name = "atel-entry-pills", pickingMode = PickingMode.Ignore };
            _entryPillsBar.style.flexDirection = FlexDirection.Row;
            _entryPillsBar.style.flexWrap = Wrap.Wrap;
            _entryPillsBar.style.marginTop = 5;
            Ui.Show(_entryPillsBar, false);
            rightHdr.Add(_entryPillsBar);

            var disasmContainer = new VisualElement { pickingMode = PickingMode.Ignore };
            disasmContainer.style.flexGrow = 1;
            right.Add(disasmContainer);

            _disasmList = new ListView
            {
                name = "atel-disasm-list",
                fixedItemHeight = DisasmRowHeight,
                virtualizationMethod = CollectionVirtualizationMethod.FixedHeight,
                selectionType = SelectionType.None,
                makeItem = MakeDisasmRow,
                bindItem = BindDisasmRow
            };
            _disasmList.style.flexGrow = 1;
            disasmContainer.Add(_disasmList);

            // Centered notice banner (shown when a script cannot be disassembled, e.g. unsupported battle layout).
            _noticeCard = new VisualElement { name = "atel-notice-card", pickingMode = PickingMode.Ignore };
            _noticeCard.style.position = Position.Absolute;
            _noticeCard.style.left = Length.Percent(50);
            _noticeCard.style.top = Length.Percent(50);
            _noticeCard.style.translate = new Translate(Length.Percent(-50), Length.Percent(-50));
            _noticeCard.style.maxWidth = 560;
            _noticeCard.style.paddingLeft = 22; _noticeCard.style.paddingRight = 22;
            _noticeCard.style.paddingTop = 14; _noticeCard.style.paddingBottom = 14;
            _noticeCard.style.backgroundColor = BarBgColor;
            _noticeCard.style.borderTopWidth = _noticeCard.style.borderBottomWidth = _noticeCard.style.borderLeftWidth = _noticeCard.style.borderRightWidth = 1;
            _noticeCard.style.borderTopColor = _noticeCard.style.borderBottomColor = _noticeCard.style.borderLeftColor = _noticeCard.style.borderRightColor = BorderColor;
            _noticeCard.style.borderTopLeftRadius = _noticeCard.style.borderTopRightRadius = _noticeCard.style.borderBottomLeftRadius = _noticeCard.style.borderBottomRightRadius = 6;
            _noticeLabel = new Label("") { pickingMode = PickingMode.Ignore };
            _noticeLabel.style.fontSize = 14;
            _noticeLabel.style.color = TextCream;
            _noticeLabel.style.whiteSpace = WhiteSpace.Normal;
            _noticeCard.Add(_noticeLabel);
            Ui.Show(_noticeCard, false);
            disasmContainer.Add(_noticeCard);
        }

        private void BuildFooter(VisualElement parent)
        {
            var footer = new VisualElement { name = "atel-view-footer", pickingMode = PickingMode.Ignore };
            footer.style.flexShrink = 0;
            footer.style.backgroundColor = BarBgColor;
            footer.style.borderTopWidth = 1;
            footer.style.borderTopColor = BorderColor;
            footer.style.paddingLeft = 14; footer.style.paddingRight = 14;
            footer.style.paddingTop = 5; footer.style.paddingBottom = 5;
            footer.style.flexDirection = FlexDirection.Row;
            footer.style.alignItems = Align.Center;
            parent.Add(footer);

            var hints = new Label("↑↓ Workers   PgUp/PgDn Scroll   Space Pause   . Step 1   F Follow   / Search   Esc Close   |   Pad: D-Pad / X Pause / Y Step / A Follow / B Close")
            {
                pickingMode = PickingMode.Ignore
            };
            hints.style.fontSize = 11;
            hints.style.color = TextSub;
            hints.style.flexGrow = 1;
            footer.Add(hints);

            _statusLabel = new Label("Ready") { name = "atel-status-label", pickingMode = PickingMode.Ignore };
            _statusLabel.style.fontSize = 11;
            _statusLabel.style.color = TextGold;
            _statusLabel.style.marginLeft = 12;
            footer.Add(_statusLabel);
        }

        private VisualElement MakeWorkerRow()
        {
            var row = new VisualElement { pickingMode = PickingMode.Position };
            row.style.height = WorkerRowHeight;
            row.style.paddingLeft = 8; row.style.paddingRight = 8;
            row.style.paddingTop = 4; row.style.paddingBottom = 4;
            row.style.borderBottomWidth = 1;
            row.style.borderBottomColor = SubtleBorderColor;
            row.style.borderLeftWidth = 3;
            row.style.borderLeftColor = Color.clear;
            row.style.flexDirection = FlexDirection.Column;
            row.style.justifyContent = Justify.Center;

            var top = new VisualElement { pickingMode = PickingMode.Ignore };
            top.style.flexDirection = FlexDirection.Row;
            top.style.alignItems = Align.Center;
            row.Add(top);

            var title = new Label("") { pickingMode = PickingMode.Ignore };
            title.style.fontSize = 12;
            title.style.unityFontStyleAndWeight = FontStyle.Bold;
            title.style.color = TextCream;
            title.style.marginRight = 6;
            top.Add(title);

            var badgeCam = MakeBadge("CAM", BadgeCamBg, TextGold);
            top.Add(badgeCam);

            var badgeActor = MakeBadge("ACTOR", BadgeActorBg, TextSub);
            top.Add(badgeActor);

            var spacer = new VisualElement { pickingMode = PickingMode.Ignore };
            spacer.style.flexGrow = 1;
            top.Add(spacer);

            var entries = new Label("") { pickingMode = PickingMode.Ignore };
            entries.style.fontSize = 11;
            entries.style.color = TextSub;
            top.Add(entries);

            var bot = new VisualElement { pickingMode = PickingMode.Ignore };
            bot.style.flexDirection = FlexDirection.Row;
            bot.style.alignItems = Align.Center;
            bot.style.marginTop = 2;
            row.Add(bot);

            var liveLine = new Label("") { pickingMode = PickingMode.Ignore };
            liveLine.style.fontSize = 11;
            liveLine.style.color = TextDim;
            liveLine.style.flexGrow = 1;
            bot.Add(liveLine);

            var stateTag = new Label("") { pickingMode = PickingMode.Ignore };
            stateTag.style.fontSize = 10;
            stateTag.style.unityFontStyleAndWeight = FontStyle.Bold;
            stateTag.style.paddingLeft = 4; stateTag.style.paddingRight = 4;
            stateTag.style.borderTopLeftRadius = stateTag.style.borderTopRightRadius = stateTag.style.borderBottomLeftRadius = stateTag.style.borderBottomRightRadius = 3;
            bot.Add(stateTag);

            var w = new WorkerRowWidgets
            {
                Root = row,
                Title = title,
                BadgeCam = badgeCam,
                BadgeActor = badgeActor,
                Entries = entries,
                LiveLine = liveLine,
                StateTag = stateTag
            };
            row.userData = w;
            row.RegisterCallback<PointerDownEvent>(e =>
            {
                if (e.button == 0 && row.userData is WorkerRowWidgets rw && rw.Root.tooltip != null
                    && int.TryParse(rw.Root.tooltip, out int idx))
                {
                    SelectWorker(idx);
                    e.StopPropagation();
                }
            });
            return row;
        }

        private void BindWorkerRow(VisualElement ve, int listIndex)
        {
            if (ve.userData is not WorkerRowWidgets ui || _state.Script == null) return;
            if (listIndex < 0 || listIndex >= _state.Script.Workers.Length) return;

            var worker = _state.Script.Workers[listIndex];
            ui.Root.tooltip = listIndex.ToString();

            bool selected = listIndex == _state.SelectedWorker;
            bool hasLive = _state.TryGetLiveWorker(worker.Index, out var live);
            bool moved = hasLive && live.PcMoved;
            bool waiting = hasLive && live.IsWaiting;

            Ui.Text(ui.Title, $"#{worker.Index}  {worker.KindName}");
            Ui.Show(ui.BadgeCam, worker.IsCamera);
            Ui.Show(ui.BadgeActor, worker.IsActor && !worker.IsCamera);
            Ui.Text(ui.Entries, worker.Entries.Length + "e");

            if (hasLive)
            {
                string pcStr = live.HasPcOffset ? ("0x" + live.PcOffset.ToString("x4"))
                    : (live.Pc != 0 ? ("0x" + live.Pc.ToString("x8")) : "—");
                Ui.Text(ui.LiveLine, $"e{live.Entry} L{live.Level}  @{pcStr}");
                if (moved)
                {
                    Ui.Text(ui.StateTag, "MOVED");
                    ui.StateTag.style.color = TextLit;
                    ui.StateTag.style.backgroundColor = ButtonActiveBg;
                    Ui.Show(ui.StateTag, true);
                }
                else if (waiting)
                {
                    Ui.Text(ui.StateTag, live.Wait != 0 ? ("WAIT " + live.Wait) : "WAIT");
                    ui.StateTag.style.color = TextDim;
                    ui.StateTag.style.backgroundColor = BadgeWaitBg;
                    Ui.Show(ui.StateTag, true);
                }
                else if (live.Pc != 0)
                {
                    Ui.Text(ui.StateTag, "RUN");
                    ui.StateTag.style.color = TextSub;
                    ui.StateTag.style.backgroundColor = Color.clear;
                    Ui.Show(ui.StateTag, true);
                }
                else
                {
                    Ui.Show(ui.StateTag, false);
                }
            }
            else
            {
                Ui.Text(ui.LiveLine, "idle");
                Ui.Show(ui.StateTag, false);
            }

            // Visual emphasis: moved workers lit, waiting workers dimmed, selected worker highlighted.
            if (selected)
            {
                ui.Root.style.backgroundColor = RowSelectedBg;
                ui.Root.style.borderLeftColor = moved ? TextLit : TextGold;
                ui.Title.style.color = moved ? TextLit : TextGold;
                ui.LiveLine.style.color = TextCream;
                ui.Root.style.opacity = 1f;
            }
            else if (moved)
            {
                ui.Root.style.backgroundColor = RowMovedBg;
                ui.Root.style.borderLeftColor = TextLit;
                ui.Title.style.color = TextLit;
                ui.LiveLine.style.color = TextCream;
                ui.Root.style.opacity = 1f;
            }
            else if (waiting)
            {
                ui.Root.style.backgroundColor = Color.clear;
                ui.Root.style.borderLeftColor = Color.clear;
                ui.Title.style.color = TextDim;
                ui.LiveLine.style.color = TextDim;
                ui.Root.style.opacity = 0.65f;
            }
            else
            {
                ui.Root.style.backgroundColor = Color.clear;
                ui.Root.style.borderLeftColor = Color.clear;
                ui.Title.style.color = TextCream;
                ui.LiveLine.style.color = TextSub;
                ui.Root.style.opacity = 1f;
            }
        }

        private VisualElement MakeDisasmRow()
        {
            var row = new VisualElement { pickingMode = PickingMode.Ignore };
            row.style.height = DisasmRowHeight;
            row.style.flexDirection = FlexDirection.Row;
            row.style.alignItems = Align.Center;
            row.style.paddingLeft = 8; row.style.paddingRight = 10;
            row.style.borderLeftWidth = 3;
            row.style.borderLeftColor = Color.clear;

            var marker = new Label("") { pickingMode = PickingMode.Ignore };
            marker.style.width = 18;
            marker.style.fontSize = 12;
            marker.style.unityFontStyleAndWeight = FontStyle.Bold;
            marker.style.color = TextGold;
            marker.style.unityTextAlign = TextAnchor.MiddleCenter;
            row.Add(marker);

            var offset = new Label("") { pickingMode = PickingMode.Ignore };
            offset.style.width = 64;
            offset.style.fontSize = 12;
            offset.style.color = TextOffset;
            offset.style.marginRight = 8;
            row.Add(offset);

            var code = new Label("") { pickingMode = PickingMode.Ignore, enableRichText = false };
            code.style.fontSize = 12;
            code.style.color = TextCream;
            code.style.minWidth = 240;
            code.style.marginRight = 12;
            row.Add(code);

            var native = new Label("") { pickingMode = PickingMode.Ignore, enableRichText = false };
            native.style.fontSize = 12;
            native.style.color = TextNative;
            native.style.flexGrow = 1;
            row.Add(native);

            row.userData = new DisasmRowWidgets
            {
                Root = row,
                Marker = marker,
                Offset = offset,
                Code = code,
                Native = native
            };
            return row;
        }

        private void BindDisasmRow(VisualElement ve, int lineIndex)
        {
            if (ve.userData is not DisasmRowWidgets ui) return;
            var worker = _state.CurrentWorker;
            if (worker == null || lineIndex < 0 || lineIndex >= worker.Lines.Length) return;

            var line = worker.Lines[lineIndex];
            bool isPc = lineIndex == _lastPcLine && line.Kind == AtelLineKind.Instruction;
            bool isActiveMatch = _state.IsActiveSearchMatch(_state.SelectedWorker, lineIndex);
            bool isMatch = isActiveMatch || _state.IsLineSearchMatch(lineIndex);

            if (line.Kind == AtelLineKind.EntryHeader)
            {
                Ui.Text(ui.Marker, "");
                Ui.Text(ui.Offset, "0x" + line.Offset.ToString("x4"));
                Ui.Text(ui.Code, line.Text);
                Ui.Text(ui.Native, "");
                ui.Code.style.color = TextGold;
                ui.Code.style.unityFontStyleAndWeight = FontStyle.Bold;
                ui.Root.style.backgroundColor = isActiveMatch ? RowActiveSearchBg : (isMatch ? RowSearchBg : EntryHeaderBg);
                ui.Root.style.borderLeftColor = TextGold;
                return;
            }

            if (line.Kind == AtelLineKind.LabelHeader)
            {
                Ui.Text(ui.Marker, "");
                Ui.Text(ui.Offset, "0x" + line.Offset.ToString("x4"));
                Ui.Text(ui.Code, "  " + line.Text);
                Ui.Text(ui.Native, "");
                ui.Code.style.color = TextSub;
                ui.Code.style.unityFontStyleAndWeight = FontStyle.Normal;
                ui.Root.style.backgroundColor = isActiveMatch ? RowActiveSearchBg : (isMatch ? RowSearchBg : Color.clear);
                ui.Root.style.borderLeftColor = Color.clear;
                return;
            }

            // Instruction row.
            Ui.Text(ui.Marker, isPc ? "▶" : (isMatch ? "•" : ""));
            ui.Marker.style.color = isPc ? TextGold : TextNative;
            Ui.Text(ui.Offset, "0x" + line.Offset.ToString("x4"));
            Ui.Text(ui.Code, "    " + line.Text);
            Ui.Text(ui.Native, line.NativeName != null ? ("; " + line.NativeName) : "");
            ui.Code.style.color = isPc ? TextGold : TextCream;
            ui.Code.style.unityFontStyleAndWeight = isPc ? FontStyle.Bold : FontStyle.Normal;

            if (isPc)
            {
                ui.Root.style.backgroundColor = RowPcBg;
                ui.Root.style.borderLeftColor = TextGold;
            }
            else if (isActiveMatch)
            {
                ui.Root.style.backgroundColor = RowActiveSearchBg;
                ui.Root.style.borderLeftColor = TextNative;
            }
            else if (isMatch)
            {
                ui.Root.style.backgroundColor = RowSearchBg;
                ui.Root.style.borderLeftColor = Color.clear;
            }
            else
            {
                ui.Root.style.backgroundColor = Color.clear;
                ui.Root.style.borderLeftColor = Color.clear;
            }
        }

        private static Label MakeBadge(string text, Color bg, Color fg)
        {
            var b = new Label(text) { pickingMode = PickingMode.Ignore };
            b.style.fontSize = 9;
            b.style.unityFontStyleAndWeight = FontStyle.Bold;
            b.style.color = fg;
            b.style.backgroundColor = bg;
            b.style.paddingLeft = 4; b.style.paddingRight = 4;
            b.style.paddingTop = 1; b.style.paddingBottom = 1;
            b.style.marginRight = 4;
            b.style.borderTopLeftRadius = b.style.borderTopRightRadius = b.style.borderBottomLeftRadius = b.style.borderBottomRightRadius = 3;
            Ui.Show(b, false);
            return b;
        }

        private static Button MakeBarButton(string text, Action onClick)
        {
            var b = new Button(onClick) { text = text, focusable = false };
            b.style.height = 28;
            b.style.paddingLeft = 10; b.style.paddingRight = 10;
            b.style.paddingTop = 2; b.style.paddingBottom = 2;
            b.style.fontSize = 12;
            b.style.color = TextCream;
            b.style.backgroundColor = ButtonBg;
            b.style.borderTopWidth = b.style.borderBottomWidth = b.style.borderLeftWidth = b.style.borderRightWidth = 1;
            b.style.borderTopColor = b.style.borderBottomColor = b.style.borderLeftColor = b.style.borderRightColor = BorderColor;
            b.style.borderTopLeftRadius = b.style.borderTopRightRadius = b.style.borderBottomLeftRadius = b.style.borderBottomRightRadius = 4;
            return b;
        }
    }
}
