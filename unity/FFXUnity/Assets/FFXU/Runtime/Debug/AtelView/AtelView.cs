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
        private static readonly Color BpDotColor = new Color32(0xff, 0x5c, 0x5c, 255);
        private static readonly Color BpPendingColor = new Color32(0xff, 0xb8, 0x4d, 255);
        private static readonly Color HitBannerBg = new Color32(0x4b, 0x32, 0x12, 255);
        private static readonly Color RowHitBg = new Color(0.95f, 0.42f, 0.24f, 0.24f);
        private static readonly Color RowLineSelectedBg = new Color(0.28f, 0.56f, 0.66f, 0.22f);

        private bool _open, _captured, _built, _pauseHeld, _watchArmed;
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
        private ulong _lastBreaksSeq;
        private ulong _lastHandledHitSeq;
        private bool _lastPausedShown;
        private byte _watchWidth = 2;
        private int _repeatDir;
        private double _repeatAt;
        private bool _padUpWas, _padDownWas;

        // Cost diagnostics for self-test / profiling.
        private double _lastPollWorkersMs;
        private double _lastUiSyncMs;
        private long _nativePollCount;
        private long _breaksSeqPollCount;

        // UI Toolkit elements.
        private VisualElement? _layer;
        private Label? _roomTitleLabel, _scriptPathLabel, _workersHeaderLabel, _workerDetailLabel, _searchCountLabel, _statusLabel, _noticeLabel;
        private Label? _storyReadoutLabel, _bpHeaderLabel, _hitBannerLabel;
        private VisualElement? _controllersBar, _entryPillsBar, _noticeCard, _bpListContainer, _hitBanner;
        private Button? _pauseBtn, _stepBtn, _followBtn, _prevMatchBtn, _nextMatchBtn, _closeBtn;
        private Button? _watchToggleBtn, _watchWidthBtn, _clearBpsBtn;
        private TextField? _searchField, _watchTargetField, _watchOffsetField;
        private ListView? _workersList;
        private ListView? _disasmList;

        // Public/internal inspection for tests and self-test.
        internal bool IsOpen => _open;
        internal bool IsPauseHeld => _pauseHeld;
        internal bool WatchArmed => _watchArmed;
        internal AtelViewState State => _state;
        internal AtelScriptData? Script => _state.Script;
        internal int SelectedWorker => _state.SelectedWorker;
        internal bool Follow => _state.Follow;
        internal ulong LastSeq => _state.LastSeq;
        internal AtelBreakHit? ActiveHit => _state.ActiveHit;
        internal bool HitBannerVisible => _hitBanner != null && _hitBanner.style.display.value != DisplayStyle.None;
        internal string HitBannerText => _hitBannerLabel?.text ?? "";
        internal int ActiveBreakpointCount => _state.Breaks?.Breakpoints.Length ?? 0;
        internal string StatusText => _statusLabel?.text ?? "";
        internal string NoticeText => _noticeLabel?.text ?? "";
        internal bool NoticeVisible => _noticeCard != null && _noticeCard.style.display.value != DisplayStyle.None;
        internal double LastPollWorkersMs => _lastPollWorkersMs;
        internal double LastUiSyncMs => _lastUiSyncMs;
        internal long NativePollCount => _nativePollCount;
        internal long BreaksSeqPollCount => _breaksSeqPollCount;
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
            if (GameHost.Instance is { Game: { } g })
            {
                g.AtelBreakpointsClearAll();
                g.AtelWatchClear();
            }
            _watchArmed = false;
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
            UiOrder.Forward(_layer!); // over another panel opened since; nothing when already on top
            Ui.Show(_layer, true);
            FfxuKeys.SetInputFocusable(_searchField, true);
            FfxuKeys.SetInputFocusable(_watchTargetField, true);
            FfxuKeys.SetInputFocusable(_watchOffsetField, true);
            _lastPcLine = -1;
            _lastRenderedSeq = 0;
            _repeatDir = 0;

            ReloadDisasm(host);
            PollLiveWorkers(host, forceUiSync: true);
            RefreshBreaksState(host, handleNewHit: true);
            UpdatePauseButtons(host);
            Debug.Log($"ffx atel-view: opened (map {_loadedMap}, battle={_loadedBattle}, workers={_state.Script?.Workers.Length ?? 0})");
        }

        internal void Close()
        {
            if (!_open) return;
            _open = false;
            _repeatDir = 0;
            // Instruction breakpoints always clear on close so every written byte is restored.
            if (GameHost.Instance is { Game: { } g })
            {
                int cleared = g.AtelBreakpointsClearAll();
                if (cleared > 0)
                {
                    _lastBreaksSeq = g.AtelBreaksSeq();
                    var snap = AtelBreaksSnapshot.ParseJson(g.AtelBreaksState());
                    if (snap != null) _state.ApplyBreaksState(snap);
                }
            }
            ReleasePause();
            FfxuKeys.SetInputFocusable(_searchField, false);
            FfxuKeys.SetInputFocusable(_watchTargetField, false);
            FfxuKeys.SetInputFocusable(_watchOffsetField, false);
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
            SyncBreaksUi();
        }

        /// <summary>Applies a synthetic breaks/hit snapshot in EditMode tests.</summary>
        internal void ApplyBreaksForTest(AtelBreaksSnapshot? snapshot)
        {
            _state.ApplyBreaksState(snapshot);
            _watchArmed = snapshot != null && snapshot.Watch.Armed;
            SyncBreaksUi();
            _disasmList?.RefreshItems();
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

        // ---- Watch & Breakpoint actions ---------------------------------------------------------------------------------

        internal bool ArmStoryWatch(int targetValue = -1) =>
            ArmStorage0Watch(FfxGame.AtelStoryProgressStorage0Offset, 2, targetValue);

        internal bool ArmStorage0Watch(uint storage0Offset, byte width, int targetValue = -1)
        {
            if (GameHost.Instance is not { Game: { } game } host) return false;
            if (!game.AtelWatchSet(storage0Offset, width, targetValue))
            {
                SetStatus("Watch failed: " + game.LastError);
                return false;
            }
            _watchArmed = true;
            _watchWidth = width;
            if (_watchOffsetField != null)
                _watchOffsetField.SetValueWithoutNotify("0x" + storage0Offset.ToString("x4"));
            if (_watchTargetField != null)
                _watchTargetField.SetValueWithoutNotify(targetValue >= 0 ? targetValue.ToString() : "");
            RefreshBreaksState(host, handleNewHit: false);
            string what = (storage0Offset == FfxGame.AtelStoryProgressStorage0Offset && width == 2)
                ? "story progress"
                : ("S0+0x" + storage0Offset.ToString("x4") + " (u" + (width * 8) + ")");
            SetStatus(targetValue >= 0
                ? $"Watch armed: {what} becomes {targetValue}."
                : $"Watch armed: {what} changes.");
            return true;
        }

        internal bool DisarmWatch()
        {
            _watchArmed = false;
            if (GameHost.Instance is not { Game: { } game } host)
            {
                SyncBreaksUi();
                return true;
            }
            game.AtelWatchClear();
            RefreshBreaksState(host, handleNewHit: false);
            SetStatus("Watch disarmed.");
            return true;
        }

        internal bool ToggleWatchFromUi()
        {
            if (_watchArmed) return DisarmWatch();
            return ApplyWatchFromFields();
        }

        private bool ApplyWatchFromFields()
        {
            string offText = _watchOffsetField?.value ?? "0x0a00";
            if (!AtelViewState.ParseStorage0Offset(offText, out uint offset))
            {
                SetStatus("Invalid S0 offset (use 0x0000..0x0fff or 'story').");
                return false;
            }
            string targetText = _watchTargetField?.value ?? "";
            if (!AtelViewState.ParseTargetValue(targetText, out int target))
            {
                SetStatus("Invalid watch target (leave blank for any change, or enter a number).");
                return false;
            }
            return ArmStorage0Watch(offset, _watchWidth, target);
        }

        private void CycleWatchWidth()
        {
            _watchWidth = _watchWidth == 2 ? (byte)4 : (_watchWidth == 4 ? (byte)1 : (byte)2);
            UpdateWatchControls();
            if (_watchArmed) ApplyWatchFromFields();
        }

        internal bool SetBreakpoint(int controller, uint codeOffset)
        {
            if (controller < 0 || GameHost.Instance is not { Game: { } game } host) return false;
            if (!game.AtelBreakpointSet((uint)controller, codeOffset))
            {
                SetStatus("Breakpoint failed: " + game.LastError);
                return false;
            }
            RefreshBreaksState(host, handleNewHit: false);
            SetStatus($"Breakpoint set at ctrl {controller} @ 0x{codeOffset:x4}.");
            return true;
        }

        internal bool ClearBreakpoint(int controller, uint codeOffset)
        {
            if (controller < 0 || GameHost.Instance is not { Game: { } game } host) return false;
            bool ok = game.AtelBreakpointClear((uint)controller, codeOffset);
            RefreshBreaksState(host, handleNewHit: false);
            if (ok) SetStatus($"Breakpoint cleared at ctrl {controller} @ 0x{codeOffset:x4}.");
            return ok;
        }

        internal bool ToggleBreakpoint(int controller, uint codeOffset)
        {
            if (_state.HasBreakpoint(controller, codeOffset))
                return ClearBreakpoint(controller, codeOffset);
            return SetBreakpoint(controller, codeOffset);
        }

        internal bool ToggleBreakpointAtLine(int lineIndex)
        {
            var script = _state.Script;
            var w = _state.CurrentWorker;
            if (script == null || script.Controller < 0 || w == null) return false;
            if (lineIndex < 0 || lineIndex >= w.Lines.Length) return false;
            var line = w.Lines[lineIndex];
            if (line.Kind != AtelLineKind.Instruction)
            {
                SetStatus("Breakpoints can only be set on instruction lines.");
                return false;
            }
            SelectDisasmLine(lineIndex);
            return ToggleBreakpoint(script.Controller, line.Offset);
        }

        internal bool ToggleBreakpointOnSelectedOrPcLine()
        {
            int line = _state.SelectedLine;
            if (line < 0) line = _state.CurrentPcLineIndex(_state.SelectedWorker);
            if (line < 0)
            {
                var w = _state.CurrentWorker;
                if (w != null)
                {
                    for (int i = 0; i < w.Lines.Length; i++)
                    {
                        if (w.Lines[i].Kind == AtelLineKind.Instruction) { line = i; break; }
                    }
                }
            }
            return line >= 0 && ToggleBreakpointAtLine(line);
        }

        internal int ClearAllBreakpoints()
        {
            if (GameHost.Instance is not { Game: { } game } host) return 0;
            int n = game.AtelBreakpointsClearAll();
            RefreshBreaksState(host, handleNewHit: false);
            SetStatus(n > 0 ? $"Cleared {n} breakpoint(s) and restored script bytes." : "No breakpoints to clear.");
            return n;
        }

        internal void DismissHit()
        {
            if (_state.ActiveHit is not { } hit) return;
            if (GameHost.Instance is { Game: { } game } host)
            {
                game.AtelBreakAck(hit.Seq);
                RefreshBreaksState(host, handleNewHit: false);
            }
            else
            {
                SyncBreaksUi();
            }
        }

        private void SelectDisasmLine(int lineIndex)
        {
            int prev = _state.SelectedLine;
            if (!_state.SelectLine(lineIndex)) return;
            if (_disasmList != null)
            {
                if (prev >= 0 && prev < _disasmLineItems.Count) _disasmList.RefreshItem(prev);
                if (lineIndex >= 0 && lineIndex < _disasmLineItems.Count) _disasmList.RefreshItem(lineIndex);
            }
        }

        private void StepDisasmLine(int delta)
        {
            int prev = _state.SelectedLine;
            if (!_state.StepLine(delta)) return;
            int now = _state.SelectedLine;
            if (_disasmList != null)
            {
                if (prev >= 0 && prev < _disasmLineItems.Count) _disasmList.RefreshItem(prev);
                if (now >= 0 && now < _disasmLineItems.Count) _disasmList.RefreshItem(now);
            }
            ScrollDisasmToLine(now);
        }

        // ---- Per-frame update (ZERO cost when closed and unarmed) -------------------------------------------------------

        private void Update()
        {
            // Fast path when closed, closing keys released, and no watch armed: nothing per frame, zero allocations.
            if (!_open && !_captured && !_watchArmed) return;

            var host = GameHost.Instance;
            if (!_open)
            {
                if (_captured)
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
                }
                // If a story-progress / storage-0 watch is armed while closed, check the zero-alloc token
                // and auto-open + hold pause when a hit lands.
                if (_watchArmed && host != null && host.Started && host.Game != null)
                {
                    PollBreaksSeq(host);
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
                PollBreaksSeq(host);

                bool isPaused = host.Game.IsPaused || _pauseHeld;
                if (isPaused != _lastPausedShown) UpdatePauseButtons(host);
            }
        }

        private bool HandleInput()
        {
            if (BugReports.Active) return false; // lane B183: the bug report box owns all input while open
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

            bool textFocused = IsTextFieldFocused();

            // Keyboard shortcuts (when not typing in a text field).
            if (kb != null && !textFocused)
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
                bool shift = kb.leftShiftKey.isPressed || kb.rightShiftKey.isPressed;
                if (kb.spaceKey.wasPressedThisFrame || kb.pKey.wasPressedThisFrame) TogglePause();
                else if (kb.periodKey.wasPressedThisFrame) StepOne();
                else if (kb.fKey.wasPressedThisFrame) SetFollow(!_state.Follow);
                else if (kb.bKey.wasPressedThisFrame || kb.f9Key.wasPressedThisFrame) ToggleBreakpointOnSelectedOrPcLine();
                else if (kb.jKey.wasPressedThisFrame || (shift && kb.downArrowKey.wasPressedThisFrame)) StepDisasmLine(1);
                else if (kb.kKey.wasPressedThisFrame || (shift && kb.upArrowKey.wasPressedThisFrame)) StepDisasmLine(-1);
                else if (kb.f3Key.wasPressedThisFrame || kb.enterKey.wasPressedThisFrame || kb.numpadEnterKey.wasPressedThisFrame)
                {
                    JumpSearchMatch(shift ? -1 : 1);
                }
                else if (kb.pageDownKey.wasPressedThisFrame) ScrollDisasmByPages(1);
                else if (kb.pageUpKey.wasPressedThisFrame) ScrollDisasmByPages(-1);

                int dir = 0;
                if (!shift)
                {
                    if (kb.upArrowKey.isPressed || kb.wKey.isPressed) dir = -1;
                    else if (kb.downArrowKey.isPressed || kb.sKey.isPressed) dir = 1;
                }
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
                else if (gp.selectButton.wasPressedThisFrame || gp.rightStickButton.wasPressedThisFrame) ToggleBreakpointOnSelectedOrPcLine();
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

        private bool IsTextFieldFocused() =>
            IsFocusedIn(_searchField) || IsFocusedIn(_watchTargetField) || IsFocusedIn(_watchOffsetField);

        private static bool IsFocusedIn(VisualElement? field) =>
            field != null && field.panel != null && field.panel.focusController?.focusedElement != null
            && (field.panel.focusController.focusedElement == field
                || (field.panel.focusController.focusedElement is VisualElement ve && field.Contains(ve)));

        private void PollBreaksSeq(GameHost host)
        {
            if (host.Game is not { } game) return;
            _breaksSeqPollCount++;
            ulong seq = game.AtelBreaksSeq();
            if (seq == _lastBreaksSeq) return;
            _lastBreaksSeq = seq;
            RefreshBreaksState(host, handleNewHit: true);
        }

        private void RefreshBreaksState(GameHost host, bool handleNewHit)
        {
            if (host.Game is not { } game) return;
            _lastBreaksSeq = game.AtelBreaksSeq();
            var snap = AtelBreaksSnapshot.ParseJson(game.AtelBreaksState());
            if (snap == null) return;

            _state.ApplyBreaksState(snap);
            _watchArmed = snap.Watch.Armed;

            if (handleNewHit && snap.Hit is { } hit && hit.Seq != _lastHandledHitSeq)
            {
                _lastHandledHitSeq = hit.Seq;
                OnBreakHit(host, hit);
            }
            else if (_open)
            {
                SyncBreaksUi();
                _disasmList?.RefreshItems();
            }
        }

        private void OnBreakHit(GameHost host, AtelBreakHit hit)
        {
            // Auto-open if a story-progress / storage-0 watch fired while the view was closed.
            if (!_open) Show(host);
            // Claim our pause owner so Resume/Close release cleanly via GameHost.HoldPause.
            SetPause(true);

            // Switch controller / reload disassembly if the hit came from another room or controller.
            var snap = host.View.Current;
            bool roomDiffers = snap != null
                && (snap.World.Map != _loadedMap || snap.World.Battle != _loadedBattle
                    || !string.Equals(snap.World.Event, _loadedEvent, StringComparison.Ordinal));
            bool ctrlDiffers = _state.Script != null && hit.Controller >= 0 && _state.Script.Controller != hit.Controller;
            if (roomDiffers || ctrlDiffers)
            {
                _whichOverride = ctrlDiffers && !roomDiffers ? ("ctrl:" + hit.Controller) : null;
                ReloadDisasm(host);
            }

            PollLiveWorkers(host, forceUiSync: true);
            JumpToHitLocation();
            SyncBreaksUi();
            _disasmList?.RefreshItems();
            SetStatus(hit.FormatSummary());
            Debug.Log("ffx atel-breaks: " + hit.FormatSummary());
        }

        private void JumpToHitLocation()
        {
            if (!_state.TryResolveHitLocation(out int wIdx, out int lIdx)) return;
            if (wIdx >= 0) SelectWorker(wIdx);
            if (lIdx >= 0)
            {
                SelectDisasmLine(lIdx);
                ScrollDisasmToLine(lIdx);
            }
        }

        private void SyncBreaksUi()
        {
            UpdateWatchControls();
            RebuildBreakpointsPanel();
            UpdateHitBanner();
        }

        private void UpdateWatchControls()
        {
            var breaks = _state.Breaks;
            bool armed = breaks != null ? breaks.Watch.Armed : _watchArmed;
            if (_watchToggleBtn != null)
            {
                if (armed && breaks != null)
                {
                    var w = breaks.Watch;
                    string label = w.IsStoryProgress
                        ? (w.HasTarget ? $"Watching story = {w.Target}" : "Watching story")
                        : (w.HasTarget ? $"Watching S0+0x{w.Storage0Offset:x4} = {w.Target}" : $"Watching S0+0x{w.Storage0Offset:x4}");
                    _watchToggleBtn.text = label;
                    _watchToggleBtn.style.backgroundColor = ButtonPauseBg;
                    _watchToggleBtn.style.color = TextGold;
                }
                else
                {
                    _watchToggleBtn.text = "Break on story change";
                    _watchToggleBtn.style.backgroundColor = ButtonBg;
                    _watchToggleBtn.style.color = TextCream;
                }
            }
            if (_watchWidthBtn != null)
            {
                byte width = armed && breaks != null ? breaks.Watch.Width : _watchWidth;
                _watchWidthBtn.text = "u" + (width * 8);
            }
            if (_storyReadoutLabel != null)
            {
                if (breaks?.StoryProgress is { } sp)
                    Ui.Text(_storyReadoutLabel, "Story: " + sp);
                else
                    Ui.Text(_storyReadoutLabel, "Story: —");
            }
            if (_clearBpsBtn != null)
            {
                int total = breaks?.Breakpoints.Length ?? 0;
                int ctrlCount = _state.Script != null ? _state.BreakpointCountForController(_state.Script.Controller) : total;
                _clearBpsBtn.text = $"Clear BPs ({ctrlCount}/4)";
                _clearBpsBtn.SetEnabled(total > 0);
                _clearBpsBtn.style.opacity = total > 0 ? 1f : 0.45f;
            }
        }

        private void RebuildBreakpointsPanel()
        {
            if (_bpListContainer == null || _bpHeaderLabel == null) return;
            var bps = _state.Breaks?.Breakpoints ?? Array.Empty<AtelBreakpointEntry>();
            int ctrlId = _state.Script?.Controller ?? 0;
            int ctrlCount = _state.BreakpointCountForController(ctrlId);
            Ui.Text(_bpHeaderLabel, $"BREAKPOINTS ({ctrlCount}/4)");
            _bpListContainer.Clear();
            if (bps.Length == 0)
            {
                var empty = new Label("Click gutter or press B on a line (max 4/ctrl)") { pickingMode = PickingMode.Ignore };
                empty.style.fontSize = 10;
                empty.style.color = TextDim;
                empty.style.paddingLeft = 6; empty.style.paddingRight = 6;
                empty.style.paddingTop = 4; empty.style.paddingBottom = 4;
                _bpListContainer.Add(empty);
                return;
            }

            for (int i = 0; i < bps.Length; i++)
            {
                var bp = bps[i];
                var row = new VisualElement { pickingMode = PickingMode.Position };
                row.style.flexDirection = FlexDirection.Row;
                row.style.alignItems = Align.Center;
                row.style.paddingLeft = 6; row.style.paddingRight = 4;
                row.style.paddingTop = 2; row.style.paddingBottom = 2;
                row.style.borderBottomWidth = 1;
                row.style.borderBottomColor = SubtleBorderColor;

                var dot = new Label(bp.Applied ? "●" : "○") { pickingMode = PickingMode.Ignore };
                dot.style.color = bp.Applied ? BpDotColor : BpPendingColor;
                dot.style.fontSize = 11;
                dot.style.marginRight = 5;
                row.Add(dot);

                string workerTag = "";
                if (_state.Script != null && bp.Controller == _state.Script.Controller
                    && _state.FindWorkerAndLineForOffset(-1, bp.CodeOffset, out int wIdx, out _))
                {
                    workerTag = $"  w#{wIdx}";
                }
                var lbl = new Label($"C{bp.Controller}  0x{bp.CodeOffset:x4}{workerTag}") { pickingMode = PickingMode.Ignore };
                lbl.style.fontSize = 11;
                lbl.style.color = TextCream;
                lbl.style.flexGrow = 1;
                row.Add(lbl);

                int capturedCtrl = bp.Controller;
                uint capturedOff = bp.CodeOffset;
                row.RegisterCallback<PointerDownEvent>(e =>
                {
                    if (e.button != 0) return;
                    if (_state.Script != null && _state.Script.Controller == capturedCtrl
                        && _state.FindWorkerAndLineForOffset(-1, capturedOff, out int wi, out int li))
                    {
                        SelectWorker(wi);
                        SelectDisasmLine(li);
                        ScrollDisasmToLine(li);
                    }
                    e.StopPropagation();
                });

                var rm = new Button(() => ClearBreakpoint(capturedCtrl, capturedOff)) { text = "×", focusable = false };
                rm.style.width = 20; rm.style.height = 18;
                rm.style.paddingLeft = rm.style.paddingRight = rm.style.paddingTop = rm.style.paddingBottom = 0;
                rm.style.fontSize = 12;
                rm.style.color = TextSub;
                rm.style.backgroundColor = Color.clear;
                rm.style.borderTopWidth = rm.style.borderBottomWidth = rm.style.borderLeftWidth = rm.style.borderRightWidth = 0;
                row.Add(rm);

                _bpListContainer.Add(row);
            }
        }

        private void UpdateHitBanner()
        {
            if (_hitBanner == null || _hitBannerLabel == null) return;
            if (_state.ActiveHit is { } hit)
            {
                Ui.Text(_hitBannerLabel, hit.FormatSummary());
                Ui.Show(_hitBanner, true);
            }
            else
            {
                Ui.Show(_hitBanner, false);
            }
        }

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
            public Label Gutter = null!;
            public Label Marker = null!;
            public Label Offset = null!;
            public Label Code = null!;
            public Label Native = null!;
            public int LineIndex = -1;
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

            UiOrder.AddFront(root, _layer); // lane B123: a front layer, never moved behind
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

            // Row 2: story-progress / storage-0 watch bar + Clear BPs.
            var watchRow = new VisualElement { name = "atel-watch-bar", pickingMode = PickingMode.Position };
            watchRow.style.flexDirection = FlexDirection.Row;
            watchRow.style.alignItems = Align.Center;
            watchRow.style.marginTop = 6;
            top.Add(watchRow);

            _watchToggleBtn = MakeBarButton("Break on story change", () => ToggleWatchFromUi());
            _watchToggleBtn.name = "atel-watch-toggle";
            _watchToggleBtn.style.height = 24;
            _watchToggleBtn.style.fontSize = 11;
            _watchToggleBtn.style.marginRight = 6;
            watchRow.Add(_watchToggleBtn);

            var eqLbl = new Label("becomes") { pickingMode = PickingMode.Ignore };
            eqLbl.style.fontSize = 11;
            eqLbl.style.color = TextSub;
            eqLbl.style.marginRight = 4;
            watchRow.Add(eqLbl);

            _watchTargetField = MakeCompactInput("atel-watch-target", 64, "any");
            _watchTargetField.RegisterCallback<KeyDownEvent>(e =>
            {
                if (e.keyCode == KeyCode.Return || e.keyCode == KeyCode.KeypadEnter)
                {
                    ApplyWatchFromFields();
                    e.StopPropagation();
                }
                else if (e.keyCode == KeyCode.Escape)
                {
                    _watchTargetField.Blur();
                    e.StopPropagation();
                }
            });
            watchRow.Add(_watchTargetField);

            var offLbl = new Label("S0+") { pickingMode = PickingMode.Ignore };
            offLbl.style.fontSize = 11;
            offLbl.style.color = TextSub;
            offLbl.style.marginLeft = 10;
            offLbl.style.marginRight = 4;
            watchRow.Add(offLbl);

            _watchOffsetField = MakeCompactInput("atel-watch-offset", 68, "0x0a00");
            _watchOffsetField.SetValueWithoutNotify("0x0a00");
            _watchOffsetField.RegisterCallback<KeyDownEvent>(e =>
            {
                if (e.keyCode == KeyCode.Return || e.keyCode == KeyCode.KeypadEnter)
                {
                    ApplyWatchFromFields();
                    e.StopPropagation();
                }
                else if (e.keyCode == KeyCode.Escape)
                {
                    _watchOffsetField.Blur();
                    e.StopPropagation();
                }
            });
            watchRow.Add(_watchOffsetField);

            _watchWidthBtn = MakeBarButton("u16", CycleWatchWidth);
            _watchWidthBtn.name = "atel-watch-width";
            _watchWidthBtn.style.height = 24;
            _watchWidthBtn.style.width = 40;
            _watchWidthBtn.style.paddingLeft = _watchWidthBtn.style.paddingRight = 0;
            _watchWidthBtn.style.fontSize = 11;
            _watchWidthBtn.style.marginLeft = 4;
            watchRow.Add(_watchWidthBtn);

            _storyReadoutLabel = new Label("Story: —") { name = "atel-story-readout", pickingMode = PickingMode.Ignore };
            _storyReadoutLabel.style.fontSize = 11;
            _storyReadoutLabel.style.color = TextGold;
            _storyReadoutLabel.style.marginLeft = 12;
            _storyReadoutLabel.style.flexGrow = 1;
            watchRow.Add(_storyReadoutLabel);

            _clearBpsBtn = MakeBarButton("Clear BPs (0/4)", () => ClearAllBreakpoints());
            _clearBpsBtn.name = "atel-clear-bps";
            _clearBpsBtn.style.height = 24;
            _clearBpsBtn.style.fontSize = 11;
            watchRow.Add(_clearBpsBtn);

            // Row 3: optional controller switcher (shown in battles / multi-controller scenes).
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

            // Bottom of left pane: active instruction breakpoints panel.
            var bpPanel = new VisualElement { name = "atel-bp-panel", pickingMode = PickingMode.Position };
            bpPanel.style.flexShrink = 0;
            bpPanel.style.borderTopWidth = 1;
            bpPanel.style.borderTopColor = BorderColor;
            bpPanel.style.backgroundColor = SubBarBgColor;
            bpPanel.style.maxHeight = 132;
            bpPanel.style.flexDirection = FlexDirection.Column;
            left.Add(bpPanel);

            _bpHeaderLabel = new Label("BREAKPOINTS (0/4)") { name = "atel-bp-header", pickingMode = PickingMode.Ignore };
            _bpHeaderLabel.style.fontSize = 10;
            _bpHeaderLabel.style.unityFontStyleAndWeight = FontStyle.Bold;
            _bpHeaderLabel.style.color = TextSub;
            _bpHeaderLabel.style.paddingLeft = 10; _bpHeaderLabel.style.paddingRight = 10;
            _bpHeaderLabel.style.paddingTop = 4; _bpHeaderLabel.style.paddingBottom = 3;
            _bpHeaderLabel.style.borderBottomWidth = 1;
            _bpHeaderLabel.style.borderBottomColor = SubtleBorderColor;
            bpPanel.Add(_bpHeaderLabel);

            _bpListContainer = new VisualElement { name = "atel-bp-list", pickingMode = PickingMode.Ignore };
            _bpListContainer.style.flexDirection = FlexDirection.Column;
            _bpListContainer.style.paddingLeft = 4; _bpListContainer.style.paddingRight = 4;
            _bpListContainer.style.paddingBottom = 4;
            bpPanel.Add(_bpListContainer);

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

            // Hit banner (shown above disassembly when a watch or instruction breakpoint hits).
            _hitBanner = new VisualElement { name = "atel-hit-banner", pickingMode = PickingMode.Position };
            _hitBanner.style.flexShrink = 0;
            _hitBanner.style.flexDirection = FlexDirection.Row;
            _hitBanner.style.alignItems = Align.Center;
            _hitBanner.style.backgroundColor = HitBannerBg;
            _hitBanner.style.borderBottomWidth = 2;
            _hitBanner.style.borderBottomColor = TextGold;
            _hitBanner.style.paddingLeft = 12; _hitBanner.style.paddingRight = 10;
            _hitBanner.style.paddingTop = 6; _hitBanner.style.paddingBottom = 6;

            _hitBannerLabel = new Label("") { name = "atel-hit-banner-text", pickingMode = PickingMode.Ignore };
            _hitBannerLabel.style.fontSize = 12;
            _hitBannerLabel.style.unityFontStyleAndWeight = FontStyle.Bold;
            _hitBannerLabel.style.color = TextGold;
            _hitBannerLabel.style.flexGrow = 1;
            _hitBannerLabel.style.whiteSpace = WhiteSpace.Normal;
            _hitBanner.Add(_hitBannerLabel);

            var jumpHitBtn = MakeBarButton("Jump", JumpToHitLocation);
            jumpHitBtn.style.height = 22;
            jumpHitBtn.style.fontSize = 11;
            jumpHitBtn.style.marginLeft = 8;
            _hitBanner.Add(jumpHitBtn);

            var dismissHitBtn = MakeBarButton("Dismiss", DismissHit);
            dismissHitBtn.style.height = 22;
            dismissHitBtn.style.fontSize = 11;
            dismissHitBtn.style.marginLeft = 4;
            _hitBanner.Add(dismissHitBtn);

            Ui.Show(_hitBanner, false);
            right.Add(_hitBanner);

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

            var hints = new Label("↑↓ Workers   J/K Line   B Breakpoint   Space Pause   . Step 1   F Follow   / Search   Esc Close   |   Pad: D-Pad / Select BP / X Pause / Y Step / B Close")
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
            var row = new VisualElement { pickingMode = PickingMode.Position };
            row.style.height = DisasmRowHeight;
            row.style.flexDirection = FlexDirection.Row;
            row.style.alignItems = Align.Center;
            row.style.paddingLeft = 4; row.style.paddingRight = 10;
            row.style.borderLeftWidth = 3;
            row.style.borderLeftColor = Color.clear;

            var gutter = new Label("") { name = "atel-bp-gutter", pickingMode = PickingMode.Position };
            gutter.style.width = 20;
            gutter.style.height = DisasmRowHeight;
            gutter.style.fontSize = 12;
            gutter.style.unityFontStyleAndWeight = FontStyle.Bold;
            gutter.style.color = BpDotColor;
            gutter.style.unityTextAlign = TextAnchor.MiddleCenter;
            row.Add(gutter);

            var marker = new Label("") { pickingMode = PickingMode.Ignore };
            marker.style.width = 16;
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

            var widgets = new DisasmRowWidgets
            {
                Root = row,
                Gutter = gutter,
                Marker = marker,
                Offset = offset,
                Code = code,
                Native = native
            };
            row.userData = widgets;

            gutter.RegisterCallback<PointerDownEvent>(e =>
            {
                if (e.button == 0 && widgets.LineIndex >= 0)
                {
                    ToggleBreakpointAtLine(widgets.LineIndex);
                    e.StopPropagation();
                }
            });
            row.RegisterCallback<PointerDownEvent>(e =>
            {
                if (e.button == 0 && widgets.LineIndex >= 0)
                {
                    SelectDisasmLine(widgets.LineIndex);
                    e.StopPropagation();
                }
            });
            return row;
        }

        private void BindDisasmRow(VisualElement ve, int lineIndex)
        {
            if (ve.userData is not DisasmRowWidgets ui) return;
            ui.LineIndex = lineIndex;
            var worker = _state.CurrentWorker;
            if (worker == null || lineIndex < 0 || lineIndex >= worker.Lines.Length) return;

            var line = worker.Lines[lineIndex];
            bool isPc = lineIndex == _lastPcLine && line.Kind == AtelLineKind.Instruction;
            bool isSelectedLine = lineIndex == _state.SelectedLine && line.Kind == AtelLineKind.Instruction;
            bool isActiveMatch = _state.IsActiveSearchMatch(_state.SelectedWorker, lineIndex);
            bool isMatch = isActiveMatch || _state.IsLineSearchMatch(lineIndex);
            bool isHitLine = line.Kind == AtelLineKind.Instruction
                && _state.ActiveHit is { } hit
                && hit.HasPcOffset
                && (uint)hit.PcOffset == line.Offset
                && (_state.Script == null || hit.Controller == _state.Script.Controller);

            if (line.Kind == AtelLineKind.EntryHeader)
            {
                Ui.Text(ui.Gutter, "");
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
                Ui.Text(ui.Gutter, "");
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

            // Instruction row: gutter shows breakpoint dot (crimson when applied, amber when queued).
            int ctrlId = _state.Script?.Controller ?? -1;
            if (_state.TryGetBreakpoint(ctrlId, line.Offset, out var bp))
            {
                Ui.Text(ui.Gutter, bp.Applied ? "●" : "○");
                ui.Gutter.style.color = bp.Applied ? BpDotColor : BpPendingColor;
            }
            else
            {
                Ui.Text(ui.Gutter, "·");
                ui.Gutter.style.color = SubtleBorderColor;
            }

            Ui.Text(ui.Marker, isPc ? "▶" : (isMatch ? "•" : ""));
            ui.Marker.style.color = isPc ? TextGold : TextNative;
            Ui.Text(ui.Offset, "0x" + line.Offset.ToString("x4"));
            Ui.Text(ui.Code, "    " + line.Text);
            Ui.Text(ui.Native, line.NativeName != null ? ("; " + line.NativeName) : "");
            ui.Code.style.color = isHitLine || isPc ? TextGold : TextCream;
            ui.Code.style.unityFontStyleAndWeight = isHitLine || isPc ? FontStyle.Bold : FontStyle.Normal;

            if (isHitLine)
            {
                ui.Root.style.backgroundColor = RowHitBg;
                ui.Root.style.borderLeftColor = BpDotColor;
            }
            else if (isPc)
            {
                ui.Root.style.backgroundColor = RowPcBg;
                ui.Root.style.borderLeftColor = TextGold;
            }
            else if (isSelectedLine)
            {
                ui.Root.style.backgroundColor = RowLineSelectedBg;
                ui.Root.style.borderLeftColor = TextSub;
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

        private static TextField MakeCompactInput(string name, float width, string placeholder)
        {
            var tf = new TextField { name = name };
            tf.style.width = width;
            tf.style.height = 24;
            tf.style.marginTop = tf.style.marginBottom = 0;
            tf.style.fontSize = 11;
            tf.textEdition.placeholder = placeholder;
            if (tf.Q(className: TextField.inputUssClassName) is { } input)
            {
                input.style.backgroundColor = (Color)new Color32(0x16, 0x36, 0x42, 255);
                input.style.color = TextCream;
                input.style.borderTopWidth = input.style.borderBottomWidth = input.style.borderLeftWidth = input.style.borderRightWidth = 1;
                input.style.borderTopColor = input.style.borderBottomColor = input.style.borderLeftColor = input.style.borderRightColor = BorderColor;
                input.style.borderTopLeftRadius = input.style.borderTopRightRadius = input.style.borderBottomLeftRadius = input.style.borderBottomRightRadius = 4;
                input.style.paddingLeft = 6; input.style.paddingRight = 6;
                input.style.paddingTop = 1; input.style.paddingBottom = 1;
                input.style.unityTextAlign = TextAnchor.MiddleLeft;
                input.style.fontSize = 11;
            }
            return tf;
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
