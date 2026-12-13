#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using FFXU.Api;
using FFXU.Runtime.RoomMap;
using FFXU.Runtime.UI;
using FFXU.Runtime.UI.SphereGrid;
using UnityEngine;

namespace FFXU.Runtime
{
    /// <summary>
    /// Lane B32's sphere grid check on the owner's Al Bhed ship saves (or any save): <c>--selftest-sphere-grid=explore</c>
    /// talks, advances the tutorial's plain lines, and logs the grid's zoom, panels and help with a picture at each
    /// change. It is the evidence run for the view; it never writes the save (loadpack copies only).
    /// Lane B259: the walk and talk needs the Al Bhed ship tutorial (map 71, Rikku); on any other save there is no
    /// tutorial NPC, so <c>explore</c> opens the grid from the field menu instead (the log says so) and checks the
    /// same zoom and panel steps. A battle during the walk fails at once.
    /// </summary>
    [DefaultExecutionOrder(200)]
    internal sealed class SphereGridSelfTest : MonoBehaviour
    {
        private const int Enter = 0x1c, C = 0x2e, X = 0x2d, V = 0x2f, Select = 0x31;
        private const int Up = 0xc8, Down = 0xd0, Left = 0xcb, Right = 0xcd;
        private const int Start = 0x30, Square = 0x2c, L1 = 0x1f, R1 = 0x20;
        private readonly byte[] _record = new byte[SphereGridPanel.Bytes];
        private readonly SphereGridPanel _panel = new();
        private string? _shots;
        private string _mode = "explore";
        private bool _tutorialTrace, _normalRun, _upgradeRun, _clipMode, _costMode, _panelOnly;
        private int _upgradeStep;
        private int _upgradeTarget = -1;
        private int _upgradeChr = -1;
        private int _upgradeLitBefore;
        private int _upgradePlannedLights;
        private int _upgradeLocksTotal;
        private bool _upgradeSweepStarted;
        private double _upgradeStepAt;
        private bool _clipping;
        private int _clipFrame;
        private int _nextClipFrame;
        private int _targetOption = -1;
        private bool _armed;
        private int _zoomSeen, _zoomFirst = -1, _zoomPresses;
        private int _scriptAt;
        private int _phase;
        private double _started, _phaseAt, _nextTap;
        private int _shotsTaken;
        private int _action;
        private double _nextAction;
        private bool _sawGrid;
        private double _gridClosedAt;
        private bool _finish;
        private bool _walking;
        private float _best = float.MaxValue;
        private double _progressAt, _logAt;
        private List<Vector3> _way = new();
        private int _wayIndex;
        private string _last = "";
        private string _lastPanel = "";
        private int _actionScan = Enter;
        private int _gridAction = int.MinValue;
        private bool _skipMode, _skipAtGrid, _skipStarted, _skipDone;
        private double _speedBefore = 1.0;
        private double _skipRetryAt, _skipLogAt, _skipFinishedAt;
        private ulong _probeKey;
        private double _probeAt;
        private readonly SelfTestProgress _stall = new("SphereGrid");
        private readonly SelfTestProgress _walkStall = new("SphereGrid walk");

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (GameSettings.Flag("selftest-sphere-grid") || GameSettings.Arg("selftest-sphere-grid") != null)
                new GameObject("Sphere grid check").AddComponent<SphereGridSelfTest>();
        }

        private void Awake()
        {
            _mode = (GameSettings.Arg("selftest-sphere-grid") ?? "explore").ToLowerInvariant();
            _tutorialTrace = _mode is "explore" or "tutorial-trace" or "skip" or "skip-grid";
            _upgradeRun = _mode == "upgrade";
            _normalRun = _mode is "normal" or "panel-navigation" or "clip" or "cost" or "upgrade";
            _panelOnly = _mode == "panel-navigation";
            _clipMode = _mode == "clip";
            _costMode = _mode == "cost";
            _skipMode = _mode is "skip" or "skip-grid";
            _skipAtGrid = _mode == "skip-grid";
            _actionScan = GameSettings.Int("sphere-action", Enter);
            _gridAction = GameSettings.Int("sphere-grid-action", int.MinValue);
            _shots = EvidencePath(GameSettings.Arg("sphere-shots"));
            _started = Time.realtimeSinceStartupAsDouble;
            Debug.Log($"ffx selftest sphere-grid: mode {_mode} shots {_shots ?? "(none)"} action=0x{_actionScan:x} gridAction={(_gridAction == int.MinValue ? "(same)" : "0x" + _gridAction.ToString("x"))}");
        }

        /// <summary>Relative evidence paths belong under the run's data folder, which testbox fetches.</summary>
        private static string? EvidencePath(string? path)
        {
            if (path == null) return null;
            return Path.IsPathRooted(path) ? Path.GetFullPath(path) : Path.Combine(Paths.Data, path);
        }

        private void LateUpdate()
        {
            if (_finish || GameHost.Instance is not { } host || Ui.Instance is not { } ui) return;
            if (host.Error.Length != 0) { Finish(false, host.Error); return; }
            var s = host.View.Current;
            double now = Time.realtimeSinceStartupAsDouble;
            if (now - _started > GameSettings.Int("selftest-timeout", 240)) { Finish(false, "timeout in phase " + _phase); return; }
            if (host.StartupPackPending || host.Game is not { } game || s == null) return;
            if (_stall.Check(now, _phase, s.Update, "the sphere-grid step to advance (game update)"))
            { Finish(false, _stall.Message); return; }

            if (_normalRun)
            {
                NormalLateUpdate(host, ui, game, s, now);
                if (_clipping && _shots != null)
                {
                    Directory.CreateDirectory(_shots);
                    StartCoroutine(Capture(Path.Combine(_shots, $"frame-{_clipFrame++:D5}.png")));
                }
                return;
            }
            if (_phase == 0)
            {
                if (!s.World.PlayerControl || s.World.MapChange || s.World.SceneLoading) return;
                LogState(s, game, ui);
                if (ShouldUseMenuExplore(_mode, s))
                {
                    Debug.Log($"ffx selftest sphere-grid: no tutorial NPC on map {s.World.Map}; exploring sphere grid via field menu");
                    _normalRun = true;
                    _tutorialTrace = false;
                    _phase = 20;
                    _phaseAt = now;
                    _nextAction = now;
                    return;
                }
                if (!PlayerAt(s, out var p) || !TargetAt(s, out var target)) { Finish(false, $"no tutorial NPC on map {s.World.Map}"); return; }
                var data = MapData.Parse(game.ClassicMapGameData(s.World.Level), s.World.Map);
                if (data?.Walk == null) { Finish(false, "no walk mesh for this map"); return; }
                _way = Route(data.Walk, p, target);
                if (_way.Count == 0) { Finish(false, "no walk route to the NPC"); return; }
                _wayIndex = 0;
                Debug.Log($"ffx selftest sphere-grid: route to the NPC has {_way.Count} points");
                host.Capture(this, true);
                _walking = true;
                _best = float.MaxValue;
                _progressAt = now;
                _logAt = now;
                _phase = 1;
                _phaseAt = now;
                return;
            }
            if (_phase == 1)
            {
                if (s.World.Battle)
                {
                    StopWalk(host);
                    Finish(false, "a battle interrupted the walk to the NPC");
                    return;
                }
                if (!s.World.PlayerControl)
                {
                    StopWalk(host);
                    _phase = 3;
                    _phaseAt = now;
                    _nextTap = now + 0.5;
                    return;
                }
                if (!PlayerAt(s, out var p) || !TargetAt(s, out var target)) { Finish(false, "lost the player or NPC while walking"); return; }
                var delta = Flat(target - p);
                float left = delta.magnitude;
                if (left < 18f)
                {
                    StopWalk(host);
                    Debug.Log($"ffx selftest sphere-grid: reached the NPC ({left:F0} units)");
                    _phase = 2;
                    _phaseAt = now;
                    _nextTap = now + 0.5;
                    return;
                }
                if (left < _best - 1f) { _best = left; _progressAt = now; }
                if (_walkStall.Check(now, 1, Mathf.RoundToInt(_best), "the player to reach the NPC"))
                { Finish(false, _walkStall.Message); return; }
                while (_wayIndex < _way.Count - 1 && Flat(_way[_wayIndex] - p).magnitude < 25f) _wayIndex++;
                if (now >= _logAt)
                {
                    _logAt = now + 1;
                    Debug.Log($"ffx selftest sphere-grid: walking at {p} to {_way[_wayIndex]} (left {left:F0}, point {_wayIndex}/{_way.Count})");
                }
                Steer(host, _way[Mathf.Min(_wayIndex + 1, _way.Count - 1)] - p);
                return;
            }
            if (_phase == 2)
            {
                if (!s.World.PlayerControl)
                {
                    _phase = 3;
                    _phaseAt = now;
                    _nextTap = now + 0.5;
                    return;
                }
                if (now >= _nextTap && SelfTestInput.TapIfIdle(host, C, 2))
                {
                    _nextTap = now + 0.6;
                }
                if (now - _phaseAt > 15) Finish(false, "the NPC did not start the tutorial");
                return;
            }
            if (_phase == 3)
            {
                LogMessages(s, ui);
                if (_skipMode) { SkipTick(host, ui, game, s, now); return; }
                if (now >= _skipLogAt)
                {
                    _skipLogAt = now + 1;
                    LogState(s, game, ui);
                }
                if (s.SphereGrid.Open)
                {
                    _phase = 4;
                    _phaseAt = now;
                    _probeAt = now;
                    _probeKey = ProbeKey(s, _panel.Panel);
                    LogState(s, game, ui);
                    Shot("grid-open");
                    return;
                }
                if (now >= _nextTap)
                {
                    if (CutsceneSkip.HasChoice(s)) { Finish(false, "a choice opened while advancing the tutorial"); return; }
                    int scan = _gridAction != int.MinValue || _actionScan is -2 or -3 or -4 or -5 ? Enter
                        : _actionScan > 1 ? _actionScan : 0;
                    if (scan == 0 || SelfTestInput.TapIfIdle(host, scan, 2)) _nextTap = now + 0.8;
                }
                if (now - _phaseAt > (_actionScan == Enter ? 90 : 40)) Finish(false, $"action 0x{_actionScan:x}: the grid never opened");
                return;
            }
            if (_phase == 4)
            {
                LogMessages(s, ui);
                LogPanel(game, ui, s);
                _sawGrid |= s.SphereGrid.Open;
                if (s.SphereGrid.Open) _gridClosedAt = 0;
                else if (_sawGrid && _gridClosedAt == 0) _gridClosedAt = now;
                if (now >= _nextTap)
                {
                    if (CutsceneSkip.HasChoice(s)) { Finish(false, "a choice opened while advancing the tutorial"); return; }
                    int scan = 0;
                    if (_gridAction != int.MinValue)
                    {
                        if (_gridAction > 1) scan = _gridAction;
                    }
                    else if (_actionScan == -3)
                    {
                        if (AnyMessage(s, CutsceneSkip.WaitingModeBit)) scan = Enter;
                    }
                    else if (_actionScan == -4)
                    {
                        if (AnyMessage(s, 0)) scan = Enter;
                    }
                    else if (_actionScan == -5)
                    {
                        if (!PanelInteractive() && AnyMessage(s, 0)) scan = Enter;
                    }
                    else if (_actionScan > 1) scan = _actionScan;
                    if (scan == 0 || SelfTestInput.TapIfIdle(host, scan, 2)) _nextTap = now + 0.8;
                }
                ulong probe = ProbeKey(s, _panel.Panel);
                if (probe != _probeKey) { _probeKey = probe; _probeAt = now; }
                else if (now - _probeAt > 15) { Finish(false, $"action 0x{_actionScan:x}: no tutorial progress for 15 s"); return; }
                if (_sawGrid && _gridClosedAt > 0 && now - _gridClosedAt > 5) { Finish(true, "tutorial trace: the grid closed"); return; }
                if (now - _phaseAt > (_actionScan == Enter ? 170 : 150))
                    Finish(_actionScan == Enter, _actionScan == Enter ? "tutorial trace: time complete" : $"action 0x{_actionScan:x}: tutorial did not finish");
                return;
            }
        }

        private static bool AnyMessage(Snapshot s, byte mask)
        {
            foreach (var m in s.Messages)
                if (m.State == 2 && (mask == 0 || (m.Mode & mask) != 0)) return true;
            return false;
        }

        private bool PanelInteractive() => _panel.Open && _panel.Handler != 0;

        private static ulong ProbeKey(Snapshot s, int panel)
        {
            ulong h = 14695981039346656037UL;
            void Mix(ulong v) { h = (h ^ v) * 1099511628211UL; }
            Mix(s.World.Map); Mix(s.World.Story); Mix(s.World.PlayerControl ? 1UL : 0UL);
            Mix(s.Menus.MainMask); Mix(s.SphereGrid.Open ? 1UL : 0UL); Mix(s.SphereGrid.Cursor);
            Mix(s.SphereGrid.Current); Mix((ulong)(panel + 1));
            foreach (var m in s.Messages)
            {
                Mix(m.Window); Mix(m.State); Mix(m.Mode); Mix((ulong)(m.Choice + 1)); Mix((ulong)m.Text.Length);
            }
            return h;
        }

        /// <summary>Step 4: trigger FFXU's real skip chord on tutorial dialogue or the tutorial grid and verify the end state.</summary>
        private void SkipTick(GameHost host, Ui ui, FFXU.Interop.FfxGame game, Snapshot s, double now)
        {
            LogPanel(game, ui, s);
            if (CutsceneSkip.HasChoice(s)) { Finish(false, "ordinary choice picked/opened during skip"); return; }
            if (now >= _skipLogAt)
            {
                _skipLogAt = now + 1;
                Debug.Log($"ffx selftest sphere-grid: skip state update={s.Update} map={s.World.Map} control={s.World.PlayerControl} mapChange={s.World.MapChange} loading={s.World.SceneLoading} paused={s.World.Paused} focus={host.Focused} captured={host.Captured} claimed={PcMenuRouting.Claimed} saveScreen={game.SaveScreen} mask=0x{s.Menus.MainMask:x} grid={s.SphereGrid.Open} speed={game.Speed:0.###} skipping={ui.Pause.Skipping} last={ui.Pause.LastSkipStop} taps={ui.Pause.SkipTaps} messages={MessageStates(s)}");
            }
            if (!_skipStarted)
            {
                // The grid-only variant reaches the tutorial's grid with the same plain Confirm taps as the
                // exploration run, then invokes the chord while that grid is already open.
                if (_skipAtGrid && !s.SphereGrid.Open && !s.World.PlayerControl && !s.World.MapChange && !s.World.SceneLoading)
                {
                    if (now >= _nextTap)
                    {
                        if (CutsceneSkip.HasChoice(s)) { Finish(false, "a choice opened while reaching the tutorial grid"); return; }
                        if (SelfTestInput.TapIfIdle(host, Enter, 2)) _nextTap = now + 0.8;
                    }
                    return;
                }
                bool ready = _skipAtGrid
                    ? s.SphereGrid.Open
                    : !s.World.PlayerControl && !s.World.MapChange && !s.World.SceneLoading && s.Messages.Count > 0;
                if (!ready || now < _skipRetryAt) return;
                _skipRetryAt = now + 0.5;
                _speedBefore = game.Speed;
                var result = ui.Pause.TriggerCutsceneSkipForTest(host, game);
                Debug.Log($"ffx selftest sphere-grid: trigger skip ({(_skipAtGrid ? "grid" : "dialogue")}) -> {result}");
                if (result == CutsceneSkip.TriggerResult.Started)
                {
                    _skipStarted = true;
                    _phaseAt = now;
                    _skipLogAt = 0;
                }
                else if (result == CutsceneSkip.TriggerResult.Cancelled)
                {
                    Finish(false, "the skip chord cancelled instead of starting");
                }
                else if (now - _phaseAt > 60) Finish(false, "the skip never started");
                return;
            }
            if (ui.Pause.Skipping) { _skipFinishedAt = 0; return; }
            if (_skipFinishedAt == 0) { _skipFinishedAt = now; Debug.Log($"ffx selftest sphere-grid: skip stopped with {ui.Pause.LastSkipStop}"); }
            if (now - _skipFinishedAt < 1.0) return;
            uint tutorialBits = (1u << 0x16) | (1u << 0x13);
            bool pass = ui.Pause.LastSkipStop == CutsceneSkip.StopReason.Control
                && s.World.Map == 71
                && s.World.PlayerControl
                && !s.SphereGrid.Open
                && (s.Menus.MainMask & tutorialBits) == 0
                && Math.Abs(game.Speed - _speedBefore) < 1e-6
                && !ui.Pause.SkipNoticeShown
                && !CutsceneSkip.HasChoice(s);
            Shot("final");
            Finish(pass, $"skip end last={ui.Pause.LastSkipStop} map={s.World.Map} control={s.World.PlayerControl} grid={s.SphereGrid.Open} mask=0x{s.Menus.MainMask:x} speed={game.Speed:0.###} before={_speedBefore:0.###} notice={ui.Pause.SkipNoticeShown} taps={ui.Pause.SkipTaps}");
        }

        private static readonly (int Scan, string What)[] PanelScript = 
        {
            (C, "confirm on the node: the Use/Move command panel"),
            (Down, "cursor down to Use"),
            (C, "Use: the sphere/item panel"),
            (X, "cancel the item panel"),
            (X, "close the command panel"),
            (X, "cancel on the grid: the quit confirmation panel"),
            (X, "cancel moves the quit cursor to No"),
            (C, "confirm No: close the quit confirmation"),
            (V, "help page 1"),
            (V, "help page 2"),
            (V, "help page 3"),
            (V, "help page 4"),
            (V, "help page 5"),
            (V, "help page 0"),
        };

        private void NormalLateUpdate(GameHost host, Ui ui, FFXU.Interop.FfxGame game, Snapshot s, double now)
        {
            LogPanel(game, ui, s);
            if (_phase == 0)
            {
                if (!s.World.PlayerControl || s.World.MapChange || s.World.SceneLoading) return;
                LogState(s, game, ui);
                _phase = 20;
                _phaseAt = now;
                _nextAction = now;
                return;
            }
            if (_phase == 20)
            {
                if ((s.Menus.MainMask & 2) == 0)
                {
                    if (now >= _nextAction && SelfTestInput.TapIfIdle(host, V, 2)) _nextAction = now + 0.6;
                    if (now - _phaseAt > 20) Finish(false, "the field menu did not open");
                    return;
                }
                Debug.Log("ffx selftest sphere-grid: field menu options " + OptionList(s, ui));
                _phase = 21;
                _phaseAt = now;
                _nextAction = now + 0.8;
                return;
            }
            if (_phase == 21)
            {
                if (now < _nextAction) return;
                Debug.Log("ffx selftest sphere-grid: waking the field menu cursor");
                _armed = false;
                _phase = 22;
                _phaseAt = now;
                _nextAction = now + 0.8;
                return;
            }
            if (_phase == 22)
            {
                if (now < _nextAction) return;
                int target = SphereGridOption(s, ui);
                if (target < 0) { Finish(false, "no Sphere Grid option in " + OptionList(s, ui)); return; }
                _targetOption = target;
                int cursor = s.Menus.MainCursor;
                if (!_armed)
                {
                    if (cursor != 0) { _armed = true; Debug.Log($"ffx selftest sphere-grid: menu cursor woke at {cursor}"); return; }
                    Debug.Log($"ffx selftest sphere-grid: menu cursor {cursor} field {ui.Field.Choices.Cursor} options {s.Menus.MainOptions} sentDown {GameInput.PressesSent[Down]} sentEnter {GameInput.PressesSent[Enter]}");
                    if (SelfTestInput.TapIfIdle(host, Down, 3))
                        _nextAction = now + 0.7;
                    if (now - _phaseAt > 20) Finish(false, "the field menu cursor never moved");
                    return;
                }
                if (cursor == target)
                {
                    if (!SelfTestInput.TapIfIdle(host, Enter, 3)) return;
                    Debug.Log($"ffx selftest sphere-grid: choosing the Sphere Grid option {target} (cursor {cursor})");
                    _phase = 25;
                    _phaseAt = now;
                    _nextAction = now + 1.5;
                    return;
                }
                if (SelfTestInput.TapIfIdle(host, target > cursor ? Down : Up, 3))
                    _nextAction = now + 0.35;
                if (now - _phaseAt > 20) Finish(false, $"could not reach the Sphere Grid option (cursor {cursor}, target {target})");
                return;
            }
            if (_phase == 25)
            {
                if (s.SphereGrid.Open)
                {
                    LogState(s, game, ui);
                    _phase = 23;
                    _phaseAt = now;
                    _nextAction = now + 1.2;
                    _zoomSeen = 0;
                    _zoomFirst = -1;
                    _zoomPresses = 0;
                    return;
                }
                if (now >= _nextAction && now - _phaseAt < 12 && SelfTestInput.TapIfIdle(host, Enter, 3))
                {
                    Debug.Log("ffx selftest sphere-grid: confirming the Sphere Grid option again");
                    _nextAction = now + 1.2;
                }
                if (now - _phaseAt > 20) Finish(false, $"the sphere grid did not open from the menu (mask 0x{s.Menus.MainMask:x}, cursor {s.Menus.MainCursor}, field cursor {ui.Field.Choices.Cursor})");
                return;
            }
            if (_phase == 23)
            {
                if (now < _nextAction) return;
                if (_upgradeRun) { UpgradeLateUpdate(host, ui, game, s, now); return; }
                if (_clipMode) { StartClip(now); return; }
                if (_costMode) { StartCost(now); return; }
                if (_panelOnly) { StartPanels(now); return; }
                if (!ReadPanel(game)) { _nextAction = now + 0.5; return; }
                if (_zoomFirst < 0)
                {
                    _zoomFirst = _panel.Zoom;
                    _zoomSeen = 1 << _zoomFirst;
                    Debug.Log($"ffx selftest sphere-grid: zoom {_panel.Zoom} scale {SphereGridPanel.ZoomScale(_panel.Zoom)}");
                    if (_shots != null) Shot($"zoom-{_panel.Zoom}");
                    _nextAction = now + 1.2;
                    return;
                }
                if (_zoomPresses >= 6) { StartPanels(now); return; }
                if (!SelfTestInput.TapIfIdle(host, Select, 2)) return;
                _zoomPresses++;
                _nextAction = now + 1.2;
                _phase = 24;
                return;
            }
            if (_phase == 24)
            {
                if (now < _nextAction) return;
                if (!ReadPanel(game)) { _nextAction = now + 0.5; return; }
                int zoom = _panel.Zoom;
                bool fresh = zoom >= 0 && zoom < 31 && (_zoomSeen & (1 << zoom)) == 0;
                if (fresh)
                {
                    _zoomSeen |= 1 << zoom;
                    Debug.Log($"ffx selftest sphere-grid: zoom {zoom} scale {SphereGridPanel.ZoomScale(zoom)}");
                    if (_shots != null) Shot($"zoom-{zoom}");
                }
                _phase = 23;
                _nextAction = now + 1.2;
                if (_zoomPresses >= 2 && zoom == _zoomFirst) StartPanels(now);
                return;
            }
            if (_phase == 30)
            {
                if (now < _nextAction) return;
                if (_scriptAt < PanelScript.Length)
                {
                    var step = PanelScript[_scriptAt];
                    if (!SelfTestInput.TapIfIdle(host, step.Scan, 2)) return;
                    _scriptAt++;
                    Debug.Log("ffx selftest sphere-grid: " + step.What);
                    _nextAction = now + 1.8;
                    return;
                }
                _phase = 31;
                _nextAction = now + 2;
                return;
            }
            if (_phase == 31)
            {
                if (now >= _nextAction) Finish(true, $"normal panel run: zooms 0x{_zoomSeen:x}, panels logged");
                return;
            }
            if (_phase == 40)
            {
                if (_clipFrame < _nextClipFrame) return;
                if (_action < 4 || _action is >= 5 and < 8)
                {
                    Debug.Log("ffx selftest sphere-grid: clip cursor right");
                    host.TapUpdates(Right, 2);
                    _nextClipFrame = _clipFrame + 12;
                }
                else if (_action is 4 or 8)
                {
                    Debug.Log("ffx selftest sphere-grid: clip zoom");
                    host.TapUpdates(Select, 2);
                    _nextClipFrame = _clipFrame + 30;
                }
                else if (_action == 9) { _nextClipFrame = _clipFrame + 30; }
                else { _clipping = false; Time.captureFramerate = 0; Finish(true, $"clip frames {_clipFrame}"); return; }
                _action++;
                return;
            }
            if (_phase == 50)
            {
                Debug.Log("ffx selftest sphere-grid: cost run: opening a panel");
                host.TapUpdates(C, 3);
                _phase = 51;
                _phaseAt = now;
                return;
            }
            if (_phase == 51)
            {
                if (now - _phaseAt > 20) Finish(true, "cost run complete");
            }
        }

        private void UpgradeLateUpdate(GameHost host, Ui ui, FFXU.Interop.FfxGame game, Snapshot s, double now)
        {
            var grid = ui.Field.Grid;
            var board = grid.Board;
            if (!board.Open || board.NodeCount == 0)
            {
                if (now - _phaseAt > 15) Finish(false, "upgrade check: FXSB board never populated");
                return;
            }
            if (_upgradeStep == 0)
            {
                if (board.Fading || board.Busy) return;
                _upgradeChr = board.CurrentChr;
                _upgradeLocksTotal = CountLocks(board);
                Debug.Log($"ffx selftest sphere-grid: upgrade board kind={board.GridKind} nodes={board.NodeCount} links={board.LinkCount} clusters={board.ClusterCount} kinds={board.KindCount} spheres={board.SphereCount} joined=0x{board.JoinedMask:x} chr={_upgradeChr} slv={board.Characters[_upgradeChr].SlvAvail} locks={_upgradeLocksTotal} scale={grid.ViewScale:F2}");
                Shot("01-closest-blur");
                _upgradeStep = 1;
                _upgradeStepAt = now + 0.35;
                return;
            }
            if (now < _upgradeStepAt) return;

            if (_upgradeStep == 1)
            {
                // Zoom out + enable Character Regions overlay.
                grid.ShowRegions = true;
                grid.ZoomToFitForTest();
                _upgradeStep = 2;
                _upgradeStepAt = now + 0.9;
                return;
            }
            if (_upgradeStep == 2)
            {
                // Capture regions overview BEFORE changing state (WaitForEndOfFrame runs after LateUpdate!).
                Shot("02-zoom-out-regions");
                _upgradeStep = 20;
                _upgradeStepAt = now + 0.25;
                return;
            }
            if (_upgradeStep == 20)
            {
                grid.ShowRegions = false;
                // Find a reachable target for the current character that has basic gains to sweep.
                int bestNode = FindBestSweepTarget(board, _upgradeChr, out var bestSweep);
                _upgradeTarget = bestNode;
                if (bestNode >= 0 && bestSweep != null)
                {
                    _upgradePlannedLights = bestSweep.AllLights.Count;
                    _upgradeLitBefore = CountActivated(board, _upgradeChr);
                    var n = board.Nodes[bestNode];
                    grid.SetCameraForTest(new Vector2(n.X, n.Y), 1.45f);
                    grid.InspectNodeForTest(bestNode);
                    Debug.Log($"ffx selftest sphere-grid: upgrade inspect target=#{bestNode} moveSlv={bestSweep.OneMoveSlv} sweepSlv={bestSweep.TotalSlv} lights={bestSweep.AllLights.Count} skipped={bestSweep.SkippedDark.Count}");
                }
                else
                {
                    int home = board.Characters[_upgradeChr].Node;
                    int near = home;
                    if (board.NeighborLinkCount(home) > 0)
                        near = board.OtherEnd(board.NeighborLinkAt(home, 0), home);
                    grid.SetCameraForTest(new Vector2(board.Nodes[near].X, board.Nodes[near].Y), 1.6f);
                    grid.InspectNodeForTest(near);
                    Debug.Log($"ffx selftest sphere-grid: upgrade no affordable sweep target on chr={_upgradeChr} (slv={board.Characters[_upgradeChr].SlvAvail}); inspecting #{near}");
                }
                _upgradeStep = 3;
                _upgradeStepAt = now + 0.7;
                return;
            }
            if (_upgradeStep == 3)
            {
                Shot("03-route-sweep-preview");
                _upgradeStep = 30;
                _upgradeStepAt = now + 0.25;
                return;
            }
            if (_upgradeStep == 30)
            {
                if (_upgradeTarget >= 0 && grid.StartSweepForTest())
                {
                    _upgradeSweepStarted = true;
                    Debug.Log($"ffx selftest sphere-grid: upgrade started live Move & Sweep to #{_upgradeTarget}");
                    _upgradeStep = 4;
                    _upgradeStepAt = now + 1.2;
                }
                else
                {
                    _upgradeStep = 5;
                    _upgradeStepAt = now + 0.25;
                }
                return;
            }
            if (_upgradeStep == 4)
            {
                if (grid.DriverActive)
                {
                    if (_upgradeStepAt > 0 && now >= _upgradeStepAt)
                    {
                        Shot("04-sweep-running");
                        _upgradeStepAt = -1; // capture once mid-sweep
                    }
                    if (now - _phaseAt > 120) Finish(false, "upgrade check: Move & Sweep timed out");
                    return;
                }
                int litAfter = CountActivated(board, _upgradeChr);
                int locksAfter = CountLocks(board);
                int standAfter = board.Characters[_upgradeChr].Node;
                Debug.Log($"ffx selftest sphere-grid: upgrade sweep finished stand=#{standAfter} (target=#{_upgradeTarget}) litBefore={_upgradeLitBefore} litAfter={litAfter} (+{litAfter - _upgradeLitBefore}) planned={_upgradePlannedLights} locksBefore={_upgradeLocksTotal} locksAfter={locksAfter} notice='{grid.Driver.LastNotice}'");
                if (locksAfter != _upgradeLocksTotal)
                {
                    Finish(false, $"upgrade check: Move & Sweep modified locks ({_upgradeLocksTotal} -> {locksAfter})");
                    return;
                }
                if (_upgradePlannedLights > 0 && litAfter <= _upgradeLitBefore)
                {
                    Finish(false, $"upgrade check: Move & Sweep activated 0 nodes (planned {_upgradePlannedLights}, notice='{grid.Driver.LastNotice}')");
                    return;
                }
                grid.SetCameraForTest(new Vector2(board.Nodes[standAfter].X, board.Nodes[standAfter].Y), 2.1f);
                _upgradeStep = 5;
                _upgradeStepAt = now + 0.6;
                return;
            }
            if (_upgradeStep == 5)
            {
                if (_upgradeSweepStarted) Shot("05-after-sweep");
                _upgradeStep = 50;
                _upgradeStepAt = now + 0.25;
                return;
            }
            if (_upgradeStep == 50)
            {
                // Test optional vanilla sphere grid background!
                SphereGridBackgroundRules.TestOverride = true;
                int cur = board.Characters[_upgradeChr].Node;
                grid.SetCameraForTest(new Vector2(board.Nodes[cur].X, board.Nodes[cur].Y), 1.35f);
                _upgradeStep = 6;
                _upgradeStepAt = now + 2.2; // allow VBF textures to decode
                return;
            }
            if (_upgradeStep == 6)
            {
                Shot("06-vanilla-bg");
                _upgradeStep = 60;
                _upgradeStepAt = now + 0.25;
                return;
            }
            if (_upgradeStep == 60)
            {
                // Switch to Classic look (and turn vanilla bg back off).
                SphereGridBackgroundRules.TestOverride = false;
                FFXU.Runtime.Looks.LiveLook.Set(true, "selftest");
                ui.Field.SyncLook();
                _upgradeStep = 7;
                _upgradeStepAt = now + 0.8;
                return;
            }
            if (_upgradeStep == 7)
            {
                Shot("07-classic-look");
                _upgradeStep = 70;
                _upgradeStepAt = now + 0.25;
                return;
            }
            if (_upgradeStep == 70)
            {
                FFXU.Runtime.Looks.LiveLook.Set(false, "selftest");
                ui.Field.SyncLook();
                Finish(true, $"upgrade pass: nodes={board.NodeCount} links={board.LinkCount} sweepStarted={_upgradeSweepStarted} litDelta={(CountActivated(board, _upgradeChr) - _upgradeLitBefore)}");
            }
        }

        private static int FindBestSweepTarget(SphereGridBoard board, int chr, out SweepPlan? bestPlan)
        {
            bestPlan = null;
            if (chr < 0 || chr >= SphereGridBoard.MaxCharacters) return -1;
            int slv = board.Characters[chr].SlvAvail;
            if (slv <= 0) return -1;
            int home = board.Characters[chr].Node;
            int[] cost = SphereGridPlanner.Walk(board, chr, Math.Min(slv, 5) << 2);
            int bestNode = -1;
            int bestScore = 0;
            for (int n = 0; n < board.NodeCount; n++)
            {
                if (n == home || cost[n] == int.MaxValue || !board.Nodes[n].Valid) continue;
                var plan = SphereGridPlanner.PlanSweep(board, chr, n, standOnTarget: true, leaveDark: true);
                if (!plan.Reachable || !plan.CanAfford || plan.AllLights.Count == 0) continue;
                // Prefer a crisp 2..5 node sweep so the live test proves both moving and multiple basic activations quickly.
                int lights = plan.AllLights.Count;
                int score = lights <= 5 ? lights * 100 - plan.TotalSlv : 400 - lights;
                if (score > bestScore)
                {
                    bestScore = score;
                    bestNode = n;
                    bestPlan = plan;
                }
            }
            return bestNode;
        }

        private static int CountActivated(SphereGridBoard board, int chr)
        {
            int count = 0;
            for (int i = 0; i < board.NodeCount; i++)
                if (board.Nodes[i].Valid && board.Nodes[i].IsActivatedBy(chr)) count++;
            return count;
        }

        private static int CountLocks(SphereGridBoard board)
        {
            int count = 0;
            for (int i = 0; i < board.NodeCount; i++)
                if (board.Nodes[i].Valid && board.TryGetKind(board.Nodes[i].Kind, out var k) && k.IsLock) count++;
            return count;
        }

        private void StartPanels(double now)
        {
            _phase = 30;
            _phaseAt = now;
            _nextAction = now + 0.8;
            _scriptAt = 0;
        }

        private void StartClip(double now)
        {
            _phase = 40;
            _phaseAt = now;
            _nextAction = now;
            _action = 0;
            _clipFrame = 0;
            _nextClipFrame = 0;
            _clipping = true;
            Application.targetFrameRate = 60;
            QualitySettings.vSyncCount = 0;
            Time.captureFramerate = 60;
            Debug.Log("ffx selftest sphere-grid: clip start (every rendered frame, 60 fps)");
        }

        private void StartCost(double now)
        {
            if (!GameSettings.Flag("sphere-grid-cost")) Debug.Log("ffx selftest sphere-grid: cost run without --sphere-grid-cost: the view does not measure");
            _phase = 50;
            _phaseAt = now;
            _nextAction = now;
        }

        private bool ReadPanel(FFXU.Interop.FfxGame game)
        {
            int n = game.SphereGridPanel(_record);
            return n >= SphereGridPanel.Bytes && _panel.Parse(_record, n) && _panel.Open;
        }

        private static string OptionList(Snapshot s, Ui ui)
        {
            var sb = new StringBuilder();
            for (int i = 0; i < s.Menus.MainOptionList.Count; i++)
            {
                var o = s.Menus.MainOptionList[i];
                string name = o.Name.Length > 0 ? ui.GameText.Raw(o.Name) : "";
                if (name.Length == 0) name = ui.GameText.Kernel(o.Id);
                sb.Append($" [{i}] id=0x{o.Id:x} enabled={o.Enabled} name={name}");
            }
            return sb.ToString();
        }

        private static int SphereGridOption(Snapshot s, Ui ui)
        {
            int fallback = -1;
            for (int i = 0; i < s.Menus.MainOptionList.Count; i++)
            {
                var o = s.Menus.MainOptionList[i];
                string name = o.Name.Length > 0 ? ui.GameText.Raw(o.Name) : "";
                if (name.IndexOf("Sphere Grid", StringComparison.OrdinalIgnoreCase) >= 0) return i;
                if (o.Id == 0x3) fallback = i;
            }
            return fallback;
        }

        private void LogState(Snapshot s, FFXU.Interop.FfxGame game, Ui ui)
        {
            var sb = new StringBuilder();
            sb.Append($"update={s.Update} map={s.World.Map} level={s.World.Level} story={s.World.Story} event={s.World.Event} control={s.World.PlayerControl} mainMask=0x{s.Menus.MainMask:x} grid={s.SphereGrid.Open} cursor={s.SphereGrid.Cursor} current={s.SphereGrid.Current} nodes={s.SphereGrid.Nodes.Count}");
            foreach (var a in s.Actors)
                if (a.Kind == 0) sb.Append($" | actor id={a.Id} slot={a.Slot} pos=({a.Position.x:F0},{a.Position.y:F0},{a.Position.z:F0})");
            if (s.SphereGrid.Nodes.Count > 0)
            {
                int minX = int.MaxValue, minY = int.MaxValue, maxX = int.MinValue, maxY = int.MinValue;
                foreach (var n in s.SphereGrid.Nodes)
                {
                    minX = Math.Min(minX, n.X); maxX = Math.Max(maxX, n.X);
                    minY = Math.Min(minY, n.Y); maxY = Math.Max(maxY, n.Y);
                }
                var cursor = s.SphereGrid.Cursor < s.SphereGrid.Nodes.Count ? s.SphereGrid.Nodes[s.SphereGrid.Cursor] : null;
                sb.Append($" | node bounds=({minX},{minY})..({maxX},{maxY}) cursorNode={(cursor == null ? "?" : $"({cursor.X},{cursor.Y}) kind=0x{cursor.Kind:x}")}");
            }
            Debug.Log("ffx selftest sphere-grid: " + sb);
        }

        private void LogMessages(Snapshot s, Ui ui)
        {
            foreach (var m in s.Messages)
            {
                if (m.State == 0) continue;
                string text = ui.GameText.Message(s, m).Replace("\n", " / ");
                string line = $"message window={m.Window} state={m.State} mode=0x{m.Mode:x2} choice={m.Choice} text={text}";
                if (line == _last) continue;
                _last = line;
                Debug.Log($"ffx selftest sphere-grid: update={s.Update} " + line);
            }
        }

        private void LogPanel(FFXU.Interop.FfxGame game, Ui ui, Snapshot s)
        {
            int n = game.SphereGridPanel(_record);
            if (n < SphereGridPanel.Bytes || !_panel.Parse(_record, n) || !_panel.Open) return;
            var sb = new StringBuilder();
            sb.Append($"grid open={_panel.Open} zoom={_panel.Zoom} panel={_panel.Panel} handler=0x{_panel.Handler:x} shown={_panel.Shown} rows={_panel.Rows} cols={_panel.Columns} cursor={_panel.Cursor} first={_panel.First} count={_panel.Count} entries={_panel.EntryCount} chrNode={_panel.ChrNode} mainMask=0x{s.Menus.MainMask:x} tutorial={((s.Menus.MainMask & (1u << 0x16)) != 0)} help={Decode(_panel.Help, _panel.HelpLength)}");
            for (int i = 0; i < _panel.EntryCount; i++)
            {
                var e = _panel.Entries[i];
                string name = e.NameLength > 0 ? Decode(e.Name, e.NameLength) : "";
                sb.Append($" | [{i}] a=0x{e.A:x} b=0x{e.B:x} locked={e.Locked} name={name} row={RowLabel(e)}");
            }
            string line = sb.ToString();
            if (line == _lastPanel) return;
            _lastPanel = line;
            Debug.Log($"ffx selftest sphere-grid: update={s.Update} " + line);
            // Skip evidence keeps only the final ship picture: a capture at every tutorial panel stalls the
            // game long enough to trip the skip's no-progress guard and changes the run being measured.
            if (_shots != null && !_skipMode) Shot("panel-" + _panel.Panel + "-zoom-" + _panel.Zoom + "-" + _shotsTaken);
        }

        private string RowLabel(SphereGridPanelEntry e)
        {
            var text = Ui.Instance != null ? Ui.Instance.GameText : null;
            int panel = _panel.Panel;
            if (panel is 6 or 7 or 9 or 10 or 11)
                return e.NameLength > 0 ? Decode(e.Name, e.NameLength) : $"#{e.B}";
            if (panel == 8) return text != null ? text.Kernel((int)e.B) : $"#{e.B}";
            if (panel is 2 or 3 or 4 or 5) return text != null ? text.Kernel((int)e.A) : $"#{e.A}";
            return $"#{e.B}";
        }

        private void StopWalk(GameHost host)
        {
            if (!_walking) return;
            _walking = false;
            Steer(host, Vector3.zero);
            host.Capture(this, false);
        }

        private static bool PlayerAt(Snapshot s, out Vector3 position)
        {
            foreach (var a in s.Actors)
                if (a.Kind == 0 && a.Id == 1) { position = GameStateView.FieldPoint(a.Position); return true; }
            position = Vector3.zero;
            return false;
        }

        internal static bool TargetAt(Snapshot s, out Vector3 position)
        {
            // Rikku is actor 41 on the Al Bhed ship tutorial saves (map 71); save 34 has another NPC nearer
            // the player, so prefer her. Never target party slots (1..7) or off-map actors parked at (0,0,0).
            foreach (var a in s.Actors)
                if (a.Kind == 0 && a.Id == 41 && a.Position.sqrMagnitude > 1e-4f)
                { position = GameStateView.FieldPoint(a.Position); return true; }
            if (s.World.Map == 71)
            {
                foreach (var a in s.Actors)
                    if (a.Kind == 0 && a.Id > 7 && a.Position.sqrMagnitude > 1e-4f)
                    { position = GameStateView.FieldPoint(a.Position); return true; }
            }
            position = Vector3.zero;
            return false;
        }

        internal static bool ShouldUseMenuExplore(string mode, Snapshot s)
            => string.Equals(mode, "explore", StringComparison.OrdinalIgnoreCase) && !TargetAt(s, out _);

        private static Vector3 Flat(Vector3 v) => new(v.x, 0, v.z);

        private static List<Vector3> Route(WalkMesh mesh, Vector3 from, Vector3 to)
        {
            var way = new List<Vector3>();
            int n = mesh.TriangleCount;
            int start = Nearest(mesh, from), goal = Nearest(mesh, to);
            if (start < 0 || goal < 0) return way;
            var next = new int[n];
            for (int i = 0; i < n; i++) next[i] = -2;
            var queue = new Queue<int>();
            next[goal] = -1;
            queue.Enqueue(goal);
            while (queue.Count > 0 && next[start] == -2)
            {
                int t = queue.Dequeue();
                for (int k = 0; k < 3; k++)
                {
                    int o = mesh.Triangles[t * 7 + 3 + k];
                    if (o < 0 || o >= n || mesh.Blocked(o) || next[o] != -2) continue;
                    next[o] = t;
                    queue.Enqueue(o);
                }
            }
            if (next[start] == -2) return way;
            for (int t = start; t != goal; t = next[t]) way.Add(Between(mesh, t, next[t]));
            way.Add(to);
            return way;
        }

        private static Vector3 Corner(WalkMesh mesh, int triangle, int k)
        {
            int v = mesh.Triangles[triangle * 7 + k] * 3;
            return MapData.World(mesh.Vertices[v], mesh.Vertices[v + 1], mesh.Vertices[v + 2]);
        }

        private static Vector3 Between(WalkMesh mesh, int a, int b)
        {
            for (int pass = 0; pass < 2; pass++, (a, b) = (b, a))
                for (int k = 0; k < 3; k++)
                    if (mesh.Triangles[a * 7 + 3 + k] == b) return (Corner(mesh, a, k) + Corner(mesh, a, (k + 1) % 3)) * .5f;
            return (Corner(mesh, b, 0) + Corner(mesh, b, 1) + Corner(mesh, b, 2)) / 3;
        }

        private static int Nearest(WalkMesh mesh, Vector3 p)
        {
            int best = -1, under = -1;
            float bestDistance = float.MaxValue, underHeight = float.MaxValue;
            for (int t = 0; t < mesh.TriangleCount; t++)
            {
                if (mesh.Blocked(t)) continue;
                Vector3 a = Corner(mesh, t, 0), b = Corner(mesh, t, 1), c = Corner(mesh, t, 2), m = (a + b + c) / 3;
                float d = (m.x - p.x) * (m.x - p.x) + (m.z - p.z) * (m.z - p.z);
                if (d < bestDistance) { bestDistance = d; best = t; }
                float s0 = Side(a, b, p), s1 = Side(b, c, p), s2 = Side(c, a, p);
                bool inside = s0 >= 0 && s1 >= 0 && s2 >= 0 || s0 <= 0 && s1 <= 0 && s2 <= 0;
                if (inside && Mathf.Abs(m.y - p.y) < underHeight) { underHeight = Mathf.Abs(m.y - p.y); under = t; }
            }
            return under >= 0 ? under : best;
        }

        private static float Side(Vector3 a, Vector3 b, Vector3 p) => (b.x - a.x) * (p.z - a.z) - (b.z - a.z) * (p.x - a.x);

        private void Steer(GameHost host, Vector3 direction)
        {
            float ahead = 0, across = 0;
            if (direction.sqrMagnitude > 1e-6f && StateView3D.ClassicCamera is { } camera)
            {
                direction.Normalize();
                ahead = Vector3.Dot(direction, Flat(camera.transform.forward).normalized);
                across = Vector3.Dot(direction, Flat(camera.transform.right).normalized);
            }
            Hold(host, 0xc8, ahead > .38f);
            Hold(host, 0xd0, ahead < -.38f);
            Hold(host, 0xcb, across < -.38f);
            Hold(host, 0xcd, across > .38f);
        }

        private void Hold(GameHost host, int scan, bool down)
        {
            if (_held[scan] == down) return;
            _held[scan] = down;
            host.Game?.ScanInput(scan, down);
        }

        private readonly bool[] _held = new bool[256];

        private static string MessageStates(Snapshot s)
        {
            var sb = new StringBuilder();
            foreach (var m in s.Messages)
                sb.Append($" [w{m.Window} st{m.State} mode=0x{m.Mode:x} ch{m.Choice} fl=0x{m.Flags:x} len{m.Text.Length}]");
            return sb.ToString();
        }

        private string Decode(byte[] bytes, int length)
        {
            var copy = new byte[length];
            Array.Copy(bytes, copy, length);
            return Ui.Instance != null ? Ui.Instance.GameText.Raw(copy) : "";
        }

        private void Shot(string name)
        {
            if (_shots == null) return;
            _shotsTaken++;
            StartCoroutine(Capture(Path.Combine(_shots, name + ".png")));
        }

        private IEnumerator Capture(string path)
        {
            yield return new WaitForEndOfFrame();
            Texture2D? tex = null, rgb = null;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                tex = ScreenCapture.CaptureScreenshotAsTexture();
                rgb = new Texture2D(tex.width, tex.height, TextureFormat.RGB24, false);
                rgb.SetPixels32(tex.GetPixels32());
                rgb.Apply();
                File.WriteAllBytes(path, rgb.EncodeToPNG());
                Debug.Log("ffx selftest sphere-grid: picture " + path);
            }
            finally
            {
                if (tex != null) Destroy(tex);
                if (rgb != null) Destroy(rgb);
            }
        }

        private void Finish(bool pass, string why)
        {
            _finish = true;
            Debug.Log($"ffx selftest sphere-grid: {(pass ? "PASS" : "FAIL")} ({why})");
            StartCoroutine(Exit(pass));
        }

        private static IEnumerator Exit(bool pass)
        {
            yield return new WaitForEndOfFrame();
            yield return null;
            SelfTestExit.Quit(pass ? 0 : 1);
        }
    }
}