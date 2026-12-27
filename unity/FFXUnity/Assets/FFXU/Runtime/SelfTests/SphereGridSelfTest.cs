#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using FFXU.Api;
using FFXU.Runtime.RoomMap;
using FFXU.Runtime.UI;
using FFXU.Runtime.UI.SphereGrid;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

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
        private bool _tutorialTrace, _normalRun, _upgradeRun, _gridLinesRun, _labelsRun, _stockRun, _mouseRun, _clipMode, _costMode, _panelOnly;
        private bool _gridLinesStarted, _labelsStarted, _stockStarted, _mouseStarted;
        /// <summary>Lane B515: <c>--selftest-sphere-grid=stats</c> opens the statistics panel, expands two types, switches character.</summary>
        private bool _statsRun, _statsStarted;
        private int _upgradeStep;
        private int _upgradeTarget = -1;
        private int _upgradeChr = -1;
        private int _upgradeLitBefore;
        private int _upgradePlannedLights;
        private int _upgradeLocksTotal;
        private bool _upgradeSweepStarted;
        /// <summary>Lane B417: <c>--grid-long</c> sweeps to the affordable target with the longest walk instead of a short one.</summary>
        private bool _longPick;
        /// <summary>
        /// Lane B417: <c>--grid-hitch=MS:EVERY</c> holds the main thread MS ms every EVERYth Unity frame while the live Move &amp;
        /// Sweep runs (1, or the part left out: every frame). A frame of 67 ms or more at x3 keeps a tapped direction key down
        /// for 6 game updates, and the game's own repeat moves the cursor a second time, as on the owner's loaded machine.
        /// </summary>
        private int _hitchMs, _hitchEvery = 1, _hitchedFrames;
    /// <summary>Lane B417: when the live sweep started and the worst Unity frame interval while it ran.</summary>
    private float _sweepAt, _sweepWorstFrame;
    private int _sweepFrame;
    /// <summary>Lane B417 (review): the confirm-move cards the game opened while the live sweep ran.</summary>
    private SphereGridConfirmCards _confirmCards;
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
            _gridLinesRun = _mode == "grid-lines";
            _labelsRun = _mode == "labels";
            _stockRun = _mode == "stock";
            _mouseRun = _mode == "mouse";
            _statsRun = _mode == "stats";
            _normalRun = _mode is "normal" or "panel-navigation" or "clip" or "cost" or "upgrade" or "grid-lines" or "labels" or "stock" or "mouse" or "autofill" or "stats" or "census";
            _panelOnly = _mode == "panel-navigation";
            _clipMode = _mode == "clip";
            _costMode = _mode == "cost";
            _skipMode = _mode is "skip" or "skip-grid";
            _skipAtGrid = _mode == "skip-grid";
            _actionScan = GameSettings.Int("sphere-action", Enter);
            _gridAction = GameSettings.Int("sphere-grid-action", int.MinValue);
            _shots = EvidencePath(GameSettings.Arg("sphere-shots"));
            // Lane B332: --grid-unfocused drops the window's focus one tick after the live Move & Sweep starts and keeps it unfocused
            // until the sweep ends; --grid-plant-hold refuses the host's auto-input hold, as before the lane, so the check
            // must fail
            _unfocused = GameSettings.Flag("grid-unfocused");
            _longPick = GameSettings.Flag("grid-long");
            string? hitch = GameSettings.Arg("grid-hitch");
            if (!string.IsNullOrEmpty(hitch))
            {
                string[] parts = hitch.Split(':');
                if (int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int ms) && ms > 0)
                {
                    _hitchMs = Math.Min(ms, 250);
                    if (parts.Length > 1 && int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int every) && every > 0)
                        _hitchEvery = Math.Min(every, 600);
                }
                if (_hitchMs > 0)
                    Debug.Log($"ffx selftest sphere-grid: --grid-hitch: the main thread is held {_hitchMs} ms every {_hitchEvery} frame(s) of the live Move & Sweep");
                else
                    Debug.Log($"ffx selftest sphere-grid: --grid-hitch '{hitch}' is not MS:EVERY; no frame is held");
            }
            GameHost.PlantNoAutoInput = GameSettings.Flag("grid-plant-hold");
            if (GameHost.PlantNoAutoInput) Debug.Log("ffx selftest sphere-grid: --grid-plant-hold: the host's auto-input hold is refused (the fault this check must find)");
            _started = Time.realtimeSinceStartupAsDouble;
            Debug.Log($"ffx selftest sphere-grid: mode {_mode} shots {_shots ?? "(none)"} action=0x{_actionScan:x} gridAction={(_gridAction == int.MinValue ? "(same)" : "0x" + _gridAction.ToString("x"))}");
        }

        /// <summary>Relative evidence paths belong under the run's data folder, which xleft fetches.</summary>
        private static string? EvidencePath(string? path)
        {
            if (path == null) return null;
            return Path.IsPathRooted(path) ? Path.GetFullPath(path) : Path.Combine(Paths.Data, path);
        }

        private void LateUpdate()
        {
            if (_finish || GameHost.Instance is not { } host || Ui.Instance is not { } ui) return;
            if (host.Error.Length != 0) { Finish(false, host.Error); return; }
            HoldFrameForHitch();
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
                if (_mode == "census")
                {
                    var grid = ui.Field.Grid;
                    if (grid.Board.Open && grid.Board.NodeCount > 0 && !grid.Board.Fading && !grid.Board.Busy)
                    {
                        _phase = 529;
                        StartCoroutine(RunCensus(grid, grid.Board));
                    }
                    else if (now - _phaseAt < 6) { _nextAction = now + 0.5; return; }
                    else Finish(false, "Census: board did not settle");
                    return;
                }
                if (_mode == "autofill")
                {
                    var grid = ui.Field.Grid;
                    if (grid.Board.Open && grid.Board.NodeCount > 0 && !grid.Board.Fading && !grid.Board.Busy)
                    {
                        _phase = 508;
                        StartCoroutine(RunAutoFill(grid, grid.Board));
                    }
                    else if (now - _phaseAt > 6) Finish(false, "Auto-fill: board did not settle");
                    return;
                }
                if (_labelsRun) { LabelsLateUpdate(host, ui, now); return; }
                if (_statsRun) { StatsLateUpdate(host, ui, now); return; }
                if (_stockRun) { StockLateUpdate(host, ui, now); return; }
                if (_mouseRun) { MouseLateUpdate(host, ui, now); return; }
                if (_gridLinesRun) { GridLinesLateUpdate(ui, now); return; }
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
                SweepPlan? bestSweep = null;
                int bestNode = _longPick ? FindLongSweepTarget(board, _upgradeChr, out bestSweep) : FindBestSweepTarget(board, _upgradeChr, out bestSweep);
                _upgradeTarget = bestNode;
                if (bestNode >= 0 && bestSweep != null)
                {
                    _upgradePlannedLights = bestSweep.AllLights.Count;
                    _confirmCards.Begin(bestSweep);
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
                    _sweepAt = (float)now; _sweepFrame = Time.frameCount;
                    Debug.Log($"ffx selftest sphere-grid: upgrade started live Move & Sweep to #{_upgradeTarget}");
                    // --grid-unfocused looks one tick later (step 31): this check runs after the UI's tick of its own frame, so
                    // the view has not yet ticked with the running driver. It takes the hold on that tick, before the next
                    // frame polls the first tap: every tap of the sweep is sent with the window unfocused.
                    _upgradeStep = _unfocused ? 31 : 4;
                    _upgradeStepAt = now + 1.2;
                }
                else
                {
                    _upgradeStep = 5;
                    _upgradeStepAt = now + 0.25;
                }
                return;
            }
            if (_upgradeStep == 31)
            {
                if (GameHost.Instance is { } gridHost)
                {
                    if (!gridHost.AutoInputHeld)
                    { Finish(false, $"--grid-unfocused: the sweep holds no auto input (autoInput={gridHost.AutoInputHeld})"); return; }
                    gridHost.ForceFocusForTest(false);
                    _unfocusedAt = now; _unfocusedFrame = Time.frameCount;
                    Debug.Log($"ffx selftest sphere-grid: --grid-unfocused: the window lost the focus one tick after the sweep started (focused={gridHost.Focused}, auto input {gridHost.AutoInputHeld})");
                }
                _upgradeStep = 4;
                return;
            }
            if (_upgradeStep == 4)
            {
                if (grid.DriverActive)
                {
                    // Lane B417: the sweep's own load. A Unity frame interval of six game updates or more keeps a tapped
                    // direction key down long enough for the game's own key repeat, so the worst interval is what the log must show.
                    if (Time.unscaledDeltaTime > _sweepWorstFrame) _sweepWorstFrame = Time.unscaledDeltaTime;
                    // Lane B417 (review): every confirm-move card the game opens is counted and placed. A sweep has one
                    // per move op, each on that op's target: a card on any other node is a confirm asked partway.
                    SphereGridPanel livePanel = grid.Panel;
                    if (_confirmCards.Observe(livePanel.Open && livePanel.Shown && livePanel.Panel == SphereGridPanel.ConfirmPanel,
                        board.CursorNode, out int cardIndex, out bool stray))
                    {
                        Debug.Log($"ffx selftest sphere-grid: confirm-move card {cardIndex} opened on #{board.CursorNode} while the sweep ran{(stray ? " (NOT one of the move targets)" : "")}");
                    }
                    if (_unfocused && GameHost.Instance is { } runHost)
                    {
                        if (runHost.Focused) { Finish(false, "--grid-unfocused: the window was focused again while the sweep still ran (the desktop gave it the focus back)"); return; }
                        if (!runHost.AutoInputHeld) { Finish(false, "--grid-unfocused: the sweep's input hold went while the sweep still ran"); return; }
                    }
                    if (_upgradeStepAt > 0 && now >= _upgradeStepAt)
                    {
                        // Lane B417 (review): taken while the game is on a cursor walk, not on whatever screen 1.2 s
                        // lands on. A short walk at x3 reaches its target by then, and the still showed the game's own
                        // yes/no card for that target under a banner still reading "Step 1/2", which reads as a confirm
                        // asked partway. Past the wait the still is named for the screen it shows.
                        SphereGridPanel shotPanel = grid.Panel;
                        string? still = MidSweepStillName(board.ClassifyMode(shotPanel), shotPanel.Open && shotPanel.Shown,
                            now - _upgradeStepAt);
                        if (still != null)
                        {
                            Shot(still);
                            _upgradeStepAt = -1; // capture once mid-sweep
                        }
                    }
                    if (now - _phaseAt > 120) Finish(false, "upgrade check: Move & Sweep timed out");
                    return;
                }
                if (_unfocused && GameHost.Instance is { } endHost)
                {
                    Debug.Log($"ffx selftest sphere-grid: --grid-unfocused: the whole sweep ran with the window unfocused: {now - _unfocusedAt:F2} s, {Time.frameCount - _unfocusedFrame} Unity frames, auto input {endHost.AutoInputHeld}, focused {endHost.Focused}");
                    if (endHost.AutoInputHeld) { Finish(false, "--grid-unfocused: the sweep's input hold outlived it"); return; }
                }
                int litAfter = CountActivated(board, _upgradeChr);
                int locksAfter = CountLocks(board);
                int standAfter = board.Characters[_upgradeChr].Node;
                Debug.Log($"ffx selftest sphere-grid: upgrade sweep finished stand=#{standAfter} (target=#{_upgradeTarget}) litBefore={_upgradeLitBefore} litAfter={litAfter} (+{litAfter - _upgradeLitBefore}) planned={_upgradePlannedLights} locksBefore={_upgradeLocksTotal} locksAfter={locksAfter} notice='{grid.Driver.LastNotice}' longPick={_longPick} hitchMs={_hitchMs} hitchedFrames={_hitchedFrames} ran={now - _sweepAt:F2} s frames={Time.frameCount - _sweepFrame} worstFrameMs={_sweepWorstFrame * 1000f:F0} confirmCards={_confirmCards.Cards}/{_confirmCards.Moves} strayCards={_confirmCards.Stray}");
                if (_confirmCards.Stray > 0)
                {
                    Finish(false, $"upgrade check: the game's confirm-move card opened on #{_confirmCards.FirstStray}, which is not a move target ({_confirmCards.Stray} of {_confirmCards.Cards} cards): a confirm was asked partway through a move");
                    return;
                }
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

        private void LabelsLateUpdate(GameHost host, Ui ui, double now)
        {
            if (_labelsStarted) return;
            var grid = ui.Field.Grid;
            var board = grid.Board;
            if (!board.Open || board.NodeCount == 0)
            {
                if (now - _phaseAt > 15) Finish(false, "labels check: FXSB board never populated");
                return;
            }
            if (board.Fading || board.Busy) return;
            _labelsStarted = true;
            StartCoroutine(RunLabelsCheck(host, ui, grid, board));
        }

        private void StatsLateUpdate(GameHost host, Ui ui, double now)
        {
            if (_statsStarted) return;
            var grid = ui.Field.Grid;
            var board = grid.Board;
            if (!board.Open || board.NodeCount == 0)
            {
                if (now - _phaseAt > 15) Finish(false, "stats check: FXSB board never populated");
                return;
            }
            if (board.Fading || board.Busy) return;
            _statsStarted = true;
            StartCoroutine(RunStatsCheck(host, ui, grid, board));
        }

        /// <summary>Lane B515: open panel, expand two types, switch character; panel must agree with pure model.</summary>
        private IEnumerator RunStatsCheck(GameHost host, Ui ui, SphereGridView grid, SphereGridBoard board)
        {
            yield return WaitFrames(10);
            int chr = board.CurrentChr < SphereGridBoard.MaxCharacters ? board.CurrentChr : 0;
            var panelModel = grid.StatsModelForTest;
            var direct = SphereGridStats.Compute(board, chr);
            Debug.Log($"ffx selftest sphere-grid: stats board nodes={board.NodeCount} chr={chr} joined=0x{board.JoinedMask:x} summary='{grid.StatsSummaryTextForTest}' (panel may be collapsed until opened)");
            if (grid.StatsPanelOpen)
            {
                Finish(false, "stats check: panel was open before the check opened it");
                yield break;
            }
            yield return CaptureShot("01-stats-collapsed-remastered");
            grid.StatsPanelOpen = true;
            yield return WaitFrames(12);
            panelModel = grid.StatsModelForTest;
            if (panelModel == null || panelModel.TotalNodes != direct.TotalNodes
                || panelModel.ActivatedByCharacter != direct.ActivatedByCharacter
                || panelModel.ActivatedByAnyone != direct.ActivatedByAnyone
                || panelModel.EmptyNodes != direct.EmptyNodes
                || panelModel.PlayerFilledMax != direct.PlayerFilledMax)
            {
                Finish(false, $"stats check: panel model disagrees chr={chr} panel={(panelModel == null ? "null" : panelModel.ActivatedByCharacter + "/" + panelModel.TotalNodes)} "
                    + $"direct={direct.ActivatedByCharacter}/{direct.TotalNodes} anyone panel={(panelModel?.ActivatedByAnyone ?? -1)} direct={direct.ActivatedByAnyone} "
                    + $"empty panel={(panelModel?.EmptyNodes ?? -1)} direct={direct.EmptyNodes}");
                yield break;
            }
            Debug.Log($"ffx selftest sphere-grid: stats PASS open chr={chr} activated={direct.ActivatedByCharacter}/{direct.TotalNodes} "
                + $"pct={direct.ActivatedPercent:0.0} anyone={direct.ActivatedByAnyone} empty={direct.EmptyNodes} filledAtMost={direct.PlayerFilledMax} "
                + $"locks=[{direct.Locks[1]},{direct.Locks[2]},{direct.Locks[3]},{direct.Locks[4]}] keys=[{direct.KeysHeld[1]},{direct.KeysHeld[2]},{direct.KeysHeld[3]},{direct.KeysHeld[4]}] "
                + $"summary='{grid.StatsSummaryTextForTest}'");
            // Lane B569: the T key itself closes and opens the panel while T is the grid's.
            yield return StatsKeyRound(grid);
            // Expand every type with per-amount data (the stills show the panel all-expanded).
            string first = "", second = "";
            int expandCount = 0;
            foreach (var t in direct.Types)
            {
                if (t.Amounts.Count == 0) continue;
                grid.ToggleStatsTypeForTest(t.Name);
                expandCount++;
                if (first.Length == 0) first = t.Name;
                else if (second.Length == 0) second = t.Name;
            }
            if (expandCount == 0 && direct.Types.Count > 1)
            {
                first = direct.Types[0].Name;
                second = direct.Types[1].Name;
                grid.ToggleStatsTypeForTest(first);
                grid.ToggleStatsTypeForTest(second);
                expandCount = 2;
            }
            yield return WaitFrames(8);
            bool expandedOk = expandCount > 0
                && (first.Length == 0 || grid.StatsTypeExpandedForTest(first))
                && (second.Length == 0 || grid.StatsTypeExpandedForTest(second));
            Debug.Log($"ffx selftest sphere-grid: stats expand all count={expandCount} first='{first}' second='{second}' expandedOk={expandedOk} header='{grid.StatsHeaderTextForTest}'");
            if (!expandedOk)
            {
                Finish(false, $"stats check: expanding types failed first='{first}' second='{second}'");
                yield break;
            }
            yield return CaptureShot("02-stats-allexpanded-remastered");
            FFXU.Runtime.Looks.LiveLook.Set(true, "selftest");
            ui.Field.SyncLook();
            yield return WaitFrames(10);
            yield return CaptureShot("03-stats-allexpanded-classic");
            FFXU.Runtime.Looks.LiveLook.Set(false, "selftest");
            ui.Field.SyncLook();
            yield return WaitFrames(8);
            // Switch to another joined character and re-check agreement.
            int other = -1;
            for (int c = 0; c < SphereGridBoard.MaxCharacters; c++)
                if (c != chr && board.IsJoined(c)) { other = c; break; }
            if (other >= 0)
            {
                yield return SwitchToChar(grid, board, other);
                yield return WaitFrames(12);
                int nowChr = board.CurrentChr < SphereGridBoard.MaxCharacters ? board.CurrentChr : 0;
                var direct2 = SphereGridStats.Compute(board, nowChr);
                var panel2 = grid.StatsModelForTest;
                bool agree = panel2 != null && panel2.TotalNodes == direct2.TotalNodes
                    && panel2.ActivatedByCharacter == direct2.ActivatedByCharacter
                    && panel2.ActivatedByAnyone == direct2.ActivatedByAnyone;
                Debug.Log($"ffx selftest sphere-grid: stats switch from={chr} to={nowChr} requested={other} agree={agree} "
                    + $"activated={direct2.ActivatedByCharacter}/{direct2.TotalNodes} summary='{grid.StatsSummaryTextForTest}'");
                if (!agree || nowChr != other)
                {
                    Finish(false, $"stats check: after switch panel disagrees chr={nowChr} requested={other}");
                    yield break;
                }
                yield return CaptureShot("04-stats-allexpanded-switched");
            }
            else Debug.Log("ffx selftest sphere-grid: stats switch skipped: only one joined character");
            Finish(true, $"stats pass: chr={chr} activated={direct.ActivatedByCharacter}/{direct.TotalNodes} types={direct.Types.Count} shots={_shotsTaken}");
        }

        /// <summary>
        /// Lane B569: taps the real T key (a keyboard of the self-test's own) and checks the panel follows it while
        /// the title names it, and is left alone while somebody else holds T (the title and the button leave "[T]" out
        /// then). The owner's report of 2026-12-18: "[T] key doesn't work for grid stats" (a mod's pause key had T, and
        /// the title still said "[T]"). With <c>--mods</c> the bundled Smarter Autobattle is on: T is the grid's. T is
        /// somebody else's when the saved settings put another holder on it (the EditMode test moves the free camera's
        /// key there). <c>--bind=</c> does not count for that: it changes where an action listens in this run only,
        /// the rule that asks who holds a key reads the saved settings, and so does this round.
        /// </summary>
        private IEnumerator StatsKeyRound(SphereGridView grid)
        {
            bool open = grid.StatsPanelOpen;
            bool free = SphereGridView.StatsKeyFreeForTest;
            bool autoFree = SphereGridView.AutoKeyFreeForTest;
            string header = grid.StatsHeaderTextForTest;
            string button = grid.StatsButtonTextForTest;
            string auto = grid.AutoButtonTextForTest;
            if (header.EndsWith("[T]", StringComparison.Ordinal) != free
                || button.EndsWith("[T]", StringComparison.Ordinal) != free
                || auto.EndsWith("[G]", StringComparison.Ordinal) != autoFree)
            {
                Finish(false, $"stats key check: title '{header}', button '{button}', Auto-fill '{auto}' but T free={free}, G free={autoFree}");
                yield break;
            }
            var keyboard = InputSystem.AddDevice<Keyboard>("FFXU sphere grid stats key self-test");
            try
            {
                keyboard.MakeCurrent();
                yield return WaitFrames(2); // the new keyboard current with nothing pressed, before the first tap
                for (int tap = 0; tap < (free ? 2 : 1); tap++)
                {
                    InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.T));
                    yield return WaitFrames(6);
                    InputSystem.QueueStateEvent(keyboard, new KeyboardState());
                    yield return WaitFrames(4);
                    bool now = grid.StatsPanelOpen;
                    // T the grid's: each tap flips the panel. Somebody else's: the grid leaves the panel alone. (The
                    // lane's round failed the second case, reading "left alone" as a key that did nothing wrong.)
                    bool followed = free ? now != open : now == open;
                    if (!followed)
                    {
                        Finish(false, free
                            ? $"stats key check: T is the grid's (header '{header}') but tap {tap + 1} left the panel {(now ? "open" : "closed")}"
                            : $"stats key check: T is somebody else's (header '{header}') but tap {tap + 1} {(now ? "opened" : "closed")} the panel");
                        yield break;
                    }
                    open = now;
                }
                Debug.Log($"ffx selftest sphere-grid: stats key T free={free} panel back to {grid.StatsPanelOpen} header='{grid.StatsHeaderTextForTest}' "
                    + $"button='{grid.StatsButtonTextForTest}' auto='{grid.AutoButtonTextForTest}'");
            }
            finally { InputSystem.RemoveDevice(keyboard); }
        }

        private void StockLateUpdate(GameHost host, Ui ui, double now)
        {
            if (_stockStarted) return;
            var grid = ui.Field.Grid;
            var board = grid.Board;
            if (!board.Open || board.NodeCount == 0)
            {
                if (now - _phaseAt > 15) Finish(false, "stock check: FXSB board never populated");
                return;
            }
            if (board.Fading || board.Busy) return;
            _stockStarted = true;
            StartCoroutine(RunStockCheck(host, ui, grid, board));
        }

        private void MouseLateUpdate(GameHost host, Ui ui, double now)
        {
            if (_mouseStarted) return;
            var grid = ui.Field.Grid;
            var board = grid.Board;
            if (!board.Open || board.NodeCount == 0)
            {
                if (now - _phaseAt > 15) Finish(false, "mouse check: FXSB board never populated");
                return;
            }
            if (board.Fading || board.Busy) return;
            _mouseStarted = true;
            StartCoroutine(RunMouseCheck(host, ui, grid, board));
        }

        private IEnumerator WaitForDriver(SphereGridView grid, double timeoutSec = 25.0)
        {
            // Lane B476 review: what the cursor sound hook did over the driver's run, logged once it is over
            var cs0 = GameHost.Instance!.Game!.CursorSoundStats();
            int taps0 = DirectionTaps();
            double t0 = Time.realtimeSinceStartupAsDouble;
            while (grid.DriverActive && Time.realtimeSinceStartupAsDouble - t0 < timeoutSec)
                yield return null;
            if (grid.DriverActive) grid.Driver.Cancel();
            yield return WaitFrames(10);
            var cs1 = GameHost.Instance!.Game!.CursorSoundStats();
            Debug.Log($"ffx selftest sphere-grid: driver run: direction taps fed {DirectionTaps() - taps0}, "
                + $"cursor sounds played {cs1.Played - cs0.Played}, dropped {cs1.Dropped - cs0.Dropped}, quiet windows {cs1.Asks - cs0.Asks}");
        }

        /// <summary>The four direction keys FFXU has pressed for the game since it started.</summary>
        private static int DirectionTaps() =>
            GameInput.PressesSent[0xc8] + GameInput.PressesSent[0xd0] + GameInput.PressesSent[0xcb] + GameInput.PressesSent[0xcd];

        private IEnumerator SwitchToChar(SphereGridView grid, SphereGridBoard board, int targetChr)
        {
            if (targetChr < 0 || targetChr >= SphereGridBoard.MaxCharacters || board.CurrentChr == targetChr)
                yield break;
            if (grid.Driver.StartSwitchCharacter(targetChr))
                yield return WaitForDriver(grid, 15.0);
        }

        // B529 census: for every joined character, plan an Auto-fill on this (developer-save) board
        // and count the gains left on or next to its route that Move & Sweep would take. Planning
        // only; nothing is confirmed or spent. Log line per character, then one summary line.
        private IEnumerator RunCensus(SphereGridView grid, SphereGridBoard board)
        {
            double start = Time.realtimeSinceStartupAsDouble;
            // Before picture of the grid around the first character with a plan.
            string? firstLeft = null;
            int members = 0, withPlan = 0, totalLeft = 0, totalLights = 0;
            double slowestMs = 0;
            for (int c = 0; c < SphereGridBoard.MaxCharacters; c++)
            {
                if (!board.IsJoined(c)) continue;
                members++;
                var copy = SphereGridPlanner.CopyBoard(board);
                double t0 = Time.realtimeSinceStartupAsDouble;
                var plan = SphereGridPlanner.PlanAutoFill(copy, c);
                double ms = (Time.realtimeSinceStartupAsDouble - t0) * 1000.0;
                if (plan == null || plan.AllLights.Count == 0) continue;
                withPlan++;
                int left = SphereGridPlanner.AutoFillLeftOnRoute(copy, c, plan);
                totalLeft += left;
                totalLights += plan.AllLights.Count;
                slowestMs = Math.Max(slowestMs, ms);
                Debug.Log($"ffx selftest census: chr={c} slv={copy.Characters[c].SlvAvail} lights={plan.AllLights.Count} " +
                    $"leftOnRoute={left} cost={plan.TotalSlv} keys={plan.Opened.Count} planMs={ms:F1}");
                if (firstLeft == null) firstLeft = c.ToString();
            }
            yield return CaptureShot("census-before");
            Debug.Log($"ffx selftest census: members={members} withPlan={withPlan} totalLights={totalLights} " +
                $"totalLeftOnRoute={totalLeft} slowestPlanMs={slowestMs:F1} wallS={(Time.realtimeSinceStartupAsDouble - start):F2}");
            Finish(totalLeft == 0, $"Census: leftOnRoute={totalLeft} over {withPlan} planned character(s)");
        }

        private IEnumerator RunAutoFill(SphereGridView grid, SphereGridBoard board)
        {
            int chr = board.CurrentChr;
            for (int c = 0; c < SphereGridBoard.MaxCharacters; c++)
                if (board.IsJoined(c) && board.Characters[c].SlvAvail > board.Characters[chr].SlvAvail) chr = c;
            chr = GameSettings.Int("grid-chr", chr);
            if (!board.IsJoined(chr)) { Finish(false, "Auto-fill: character not joined"); yield break; }
            yield return SwitchToChar(grid, board, chr);
            if (board.CurrentChr != chr) { Finish(false, "Auto-fill: character switch failed"); yield break; }
            int before = CountActivated(board, chr), levels = board.Characters[chr].SlvAvail;
            var stock = (BoardSphere[])board.Spheres.Clone();
            grid.InspectNodeForTest(board.Characters[chr].Node);
            yield return WaitFrames(4);
            double start = Time.realtimeSinceStartupAsDouble;
            grid.PreviewAutoFill();
            while (grid.AutoPreview == null && Time.realtimeSinceStartupAsDouble - start < 5) yield return null;
            var plan = grid.AutoPreview;
            if (plan == null || !plan.CanAfford || grid.DriverActive)
            { Finish(false, $"Auto-fill: no preview for {chr}, levels={levels}, stop={plan?.Stop}"); yield break; }
            Debug.Log($"ffx selftest Auto-fill: nodes={board.NodeCount} chr={chr} levels={levels} gains={plan.AllLights.Count} "
                + $"cost={plan.TotalSlv} keys={plan.Opened.Count} stops={plan.Stops.Count} reason={plan.Stop}");
            // B529: census of this live plan (planning only) and its plan time.
            int liveLeft = SphereGridPlanner.AutoFillLeftOnRoute(board, chr, plan);
            Debug.Log($"ffx selftest Auto-fill: leftOnRoute={liveLeft} planMs={(Time.realtimeSinceStartupAsDouble - start) * 1000.0:F1}");
            yield return new WaitForSecondsRealtime(0.65f);
            yield return CaptureShot("auto-preview");
            grid.Driver.Tracer = msg => Debug.Log("ffx selftest Auto-fill: " + msg);
            grid.ConfirmAutoFill();
            if (!grid.DriverActive) { Finish(false, "Auto-fill: confirmation refused"); yield break; }
            var playback = new SelfTestProgress("Auto-fill");
            while (grid.DriverActive)
            {
                // One Move or Use can span several menu selections and cursor hops.
                var mode = board.ClassifyMode(grid.Panel);
                long motion = SelfTestProgress.Combine((int)mode, (grid.Panel.Cursor << 16) | board.CursorNode);
                if (playback.Check(Time.realtimeSinceStartupAsDouble, grid.Driver.StepIndex, motion, "menu or grid cursor progress"))
                {
                    grid.Driver.Cancel();
                    Finish(false, $"{playback.Message} in {mode}"); yield break;
                }
                yield return null;
            }
            yield return WaitFrames(4);
            int lit = CountActivated(board, chr) - before, spent = levels - board.Characters[chr].SlvAvail;
            bool stockOk = true;
            for (int s = 0; s < board.SphereCount; s++)
            {
                int item = stock[s].ItemId;
                int used = stock[s].Count - board.SphereHeldCount(item);
                int need = plan.SphereNeeds.Find(n => n.ItemId == item)?.Need ?? 0;
                if (used != need) stockOk = false;
                if (used != 0 || need != 0) Debug.Log($"ffx selftest Auto-fill: item=0x{item:x} used={used}/{need}");
            }
            yield return CaptureShot("auto-after");
            bool ok = !grid.Driver.LastNoticeIsError && lit == plan.AllLights.Count && spent == plan.TotalSlv
                && stockOk && board.Characters[chr].Node == plan.Target && liveLeft == 0;
            Finish(ok, $"Auto-fill: activated={lit}/{plan.AllLights.Count} spent={spent}/{plan.TotalSlv} stock={stockOk} "
                + $"end={board.Characters[chr].Node}/{plan.Target} notice={grid.Driver.LastNotice}");
        }

        private IEnumerator RunMouseCheck(GameHost host, Ui ui, SphereGridView grid, SphereGridBoard board)
        {
            yield return WaitFrames(10);

            // Log held spheres & joined characters so the evidence log is self-contained.
            var spLog = new StringBuilder();
            for (int i = 0; i < board.SphereCount; i++)
            {
                var sp = board.Spheres[i];
                if (sp.Count == 0) continue;
                if (spLog.Length > 0) spLog.Append(", ");
                spLog.AppendFormat(CultureInfo.InvariantCulture, "0x{0:x4}(sp={1})={2}", sp.ItemId, sp.Special, sp.Count);
            }
            Debug.Log($"ffx selftest sphere-grid: mouse board nodes={board.NodeCount} joined=0x{board.JoinedMask:x} spheres=[{spLog}]");

            // 1. Lock sphere Activate: find a joined character adjacent to a lock (preferring one whose Key Sphere is held,
            //    or walking one character next to a lock if none starts adjacent).
            int lockChr = -1, lockNode = -1;
            bool lockCanActivate = false;
            int lockMoveTarget = -1;
            for (int c = 0; c < SphereGridBoard.MaxCharacters; c++)
            {
                if (!board.IsJoined(c)) continue;
                int home = board.Characters[c].Node;
                int deg = board.NeighborLinkCount(home);
                for (int k = 0; k < deg; k++)
                {
                    int nb = board.OtherEnd(board.NeighborLinkAt(home, k), home);
                    var lp = SphereGridPlanner.EvaluateLockActivation(board, c, nb);
                    if (!lp.IsLock) continue;
                    if (lp.CanActivate) { lockChr = c; lockNode = nb; lockCanActivate = true; break; }
                    if (lockNode < 0) { lockChr = c; lockNode = nb; }
                }
                if (lockCanActivate) break;
            }
            if (!lockCanActivate)
            {
                // Look for an affordable Move to a node adjacent to a lock whose Key Sphere we hold.
                int bestSlv = int.MaxValue;
                for (int c = 0; c < SphereGridBoard.MaxCharacters; c++)
                {
                    if (!board.IsJoined(c) || board.Characters[c].SlvAvail == 0) continue;
                    for (int i = 0; i < board.NodeCount; i++)
                    {
                        if (!board.Nodes[i].Valid || !board.TryGetKind(board.Nodes[i].Kind, out var bk) || !bk.IsLock) continue;
                        int lvl = bk.LockLevel;
                        if (lvl < 1 || lvl > 4) continue;
                        bool hasKey = false;
                        for (int s = 0; s < board.SphereCount; s++)
                            if (board.Spheres[s].IsKeySphere && board.Spheres[s].Special == lvl && board.Spheres[s].Count > 0)
                            { hasKey = true; break; }
                        if (!hasKey) continue;
                        int deg = board.NeighborLinkCount(i);
                        for (int k = 0; k < deg; k++)
                        {
                            int stand = board.OtherEnd(board.NeighborLinkAt(i, k), i);
                            var mp = SphereGridPlanner.PlanMove(board, c, stand);
                            if (mp.Reachable && mp.SlvCost < bestSlv)
                            {
                                bestSlv = mp.SlvCost;
                                lockChr = c;
                                lockNode = i;
                                lockMoveTarget = stand;
                                lockCanActivate = true;
                            }
                        }
                    }
                }
            }
            if (lockNode < 0)
            {
                // Fallback: any lock node on the board (will show greyed Activate with "Not adjacent").
                lockChr = board.CurrentChr < SphereGridBoard.MaxCharacters ? board.CurrentChr : 0;
                for (int i = 0; i < board.NodeCount; i++)
                {
                    if (board.Nodes[i].Valid && board.TryGetKind(board.Nodes[i].Kind, out var bk) && bk.IsLock)
                    { lockNode = i; break; }
                }
            }

            if (lockChr >= 0 && lockNode >= 0)
            {
                yield return SwitchToChar(grid, board, lockChr);
                if (lockMoveTarget >= 0 && board.Characters[lockChr].Node != lockMoveTarget)
                {
                    Debug.Log($"ffx selftest sphere-grid: mouse moving chr={lockChr} to #{lockMoveTarget} beside lock #{lockNode}");
                    if (grid.Driver.StartMove(lockChr, lockMoveTarget, confirm: true))
                        yield return WaitForDriver(grid, 25.0);
                }

                var ln = board.Nodes[lockNode];
                FFXU.Runtime.Looks.LiveLook.Set(false, "selftest");
                ui.Field.SyncLook();
                grid.SetCameraForTest(new Vector2(ln.X, ln.Y), 1.65f);
                grid.InspectNodeForTest(lockNode);
                yield return WaitFrames(10);
                var lpLive = grid.PreviewLock;
                Debug.Log($"ffx selftest sphere-grid: mouse lock preview chr={board.CurrentChr} node=#{lockNode} isLock={lpLive.IsLock} canActivate={lpLive.CanActivate} adj={lpLive.Adjacent} lvl={lpLive.LockLevel} held={lpLive.HeldCount} reason='{lpLive.Reason}'");
                yield return CaptureShot("01-lock-activate-remastered");

                FFXU.Runtime.Looks.LiveLook.Set(true, "selftest");
                ui.Field.SyncLook();
                yield return WaitFrames(8);
                yield return CaptureShot("02-lock-activate-classic");

                FFXU.Runtime.Looks.LiveLook.Set(false, "selftest");
                ui.Field.SyncLook();
                yield return WaitFrames(6);

                if (lpLive.CanActivate)
                {
                    int keyBefore = board.SphereHeldCount(lpLive.KeyItemId);
                    bool started = grid.ClickActivateForTest();
                    yield return WaitForDriver(grid, 25.0);
                    int keyAfter = board.SphereHeldCount(lpLive.KeyItemId);
                    bool nowEmpty = board.TryGetKind(board.Nodes[lockNode].Kind, out var afterKind) && afterKind.IsEmpty;
                    Debug.Log($"ffx selftest sphere-grid: mouse lock activated started={started} key=0x{lpLive.KeyItemId:x4} {keyBefore}->{keyAfter} nowEmpty={nowEmpty} notice='{grid.Driver.LastNotice}'");
                    if (!started || keyAfter >= keyBefore || !nowEmpty)
                    {
                        Finish(false, $"mouse check: lock Activate did not unlock #{lockNode} (key {keyBefore}->{keyAfter}, empty={nowEmpty})");
                        yield break;
                    }
                }
            }

            // 2. Empty-node fill section (collapsed by default, then expanded in both looks).
            int emptyChr = -1, emptyNode = -1;
            var fillScratch = new SphereStockEntry[12];
            for (int c = 0; c < SphereGridBoard.MaxCharacters; c++)
            {
                if (!board.IsJoined(c)) continue;
                int home = board.Characters[c].Node;
                if (SphereGridPlanner.CollectEmptyNodeFillSpheres(board, c, home, fillScratch) > 0)
                { emptyChr = c; emptyNode = home; break; }
                int deg = board.NeighborLinkCount(home);
                for (int k = 0; k < deg; k++)
                {
                    int nb = board.OtherEnd(board.NeighborLinkAt(home, k), home);
                    if (SphereGridPlanner.CollectEmptyNodeFillSpheres(board, c, nb, fillScratch) > 0)
                    { emptyChr = c; emptyNode = nb; break; }
                }
                if (emptyNode >= 0) break;
            }
            if (emptyNode >= 0 && emptyChr >= 0)
            {
                yield return SwitchToChar(grid, board, emptyChr);
                var en = board.Nodes[emptyNode];
                grid.SetCameraForTest(new Vector2(en.X, en.Y), 1.65f);
                grid.InspectNodeForTest(emptyNode);
                yield return WaitFrames(8);
                if (grid.EmptyFillExpanded)
                {
                    Finish(false, "mouse check: empty-node fill section was not collapsed by default");
                    yield break;
                }
                Debug.Log($"ffx selftest sphere-grid: mouse empty node chr={emptyChr} node=#{emptyNode} fillCount={grid.EmptyFillCount} collapsedByDefault=True");
                grid.EmptyFillExpanded = true;
                yield return WaitFrames(8);
                yield return CaptureShot("03-empty-node-remastered");

                FFXU.Runtime.Looks.LiveLook.Set(true, "selftest");
                ui.Field.SyncLook();
                yield return WaitFrames(8);
                yield return CaptureShot("04-empty-node-classic");

                FFXU.Runtime.Looks.LiveLook.Set(false, "selftest");
                ui.Field.SyncLook();
                yield return WaitFrames(6);

                // Actually use the first fill sphere live to prove end-to-end node placement.
                int fillItem = fillScratch[0].Sphere.ItemId;
                int fillBefore = board.SphereHeldCount(fillItem);
                bool fillStarted = grid.ClickEmptyFillForTest(0);
                yield return WaitForDriver(grid, 25.0);
                int fillAfter = board.SphereHeldCount(fillItem);
                bool nowFilled = board.TryGetKind(board.Nodes[emptyNode].Kind, out var filledKind) && !filledKind.IsEmpty;
                Debug.Log($"ffx selftest sphere-grid: mouse empty fill used started={fillStarted} item=0x{fillItem:x4} {fillBefore}->{fillAfter} nowFilled={nowFilled} kind='{filledKind.EffectLabel()}'");
                if (!fillStarted || fillAfter >= fillBefore || !nowFilled)
                {
                    Finish(false, $"mouse check: empty-node fill button did not place sphere at #{emptyNode}");
                    yield break;
                }
            }
            else
            {
                Debug.Log("ffx selftest sphere-grid: mouse empty node: no held fill spheres on this save");
            }

            // 3. Mouse-only Command menu + clickable Use row + mouse wheel stepping by 1.
            grid.InspectNodeForTest(-1);
            yield return WaitFrames(6);
            bool cmdClicked = grid.ClickCommandForTest();
            yield return WaitForDriver(grid, 15.0);
            if (!cmdClicked || !grid.Panel.Open || grid.Panel.Panel != SphereGridPanel.CommandPanel)
            {
                Finish(false, $"mouse check: Command button did not open CommandPanel (clicked={cmdClicked}, panel={grid.Panel.Panel})");
                yield break;
            }
            yield return WaitFrames(8);
            yield return CaptureShot("05-command-menu-remastered");

            FFXU.Runtime.Looks.LiveLook.Set(true, "selftest");
            ui.Field.SyncLook();
            yield return WaitFrames(8);
            yield return CaptureShot("06-command-menu-classic");

            FFXU.Runtime.Looks.LiveLook.Set(false, "selftest");
            ui.Field.SyncLook();
            yield return WaitFrames(6);

            // Click "Use" (row 1) -> ItemsPanel -> step down 1 row with mouse wheel.
            if (grid.Panel.EntryCount > 1 && !grid.Panel.Entries[1].Locked)
            {
                grid.Driver.StartPanelRow(SphereGridPanel.CommandPanel, 1, confirm: true);
                yield return WaitForDriver(grid, 15.0);
                yield return WaitFrames(10);
                if (grid.Panel.Open && grid.Panel.Panel == SphereGridPanel.ItemsPanel && grid.Panel.EntryCount > 1)
                {
                    int entries = grid.Panel.EntryCount;
                    int cursorBefore = grid.Panel.Cursor;
                    // Step away from the boundary first (e.g. if the game remembered the last row, scroll up then back down).
                    int firstDir = cursorBefore >= entries - 1 ? -1 : +1;
                    bool wheel1 = grid.HandlePanelWheelForTest(firstDir * 3f);
                    yield return WaitForDriver(grid, 10.0);
                    int cursorMid = grid.Panel.Cursor;
                    bool wheel2 = grid.HandlePanelWheelForTest(-firstDir * 3f);
                    yield return WaitForDriver(grid, 10.0);
                    int cursorAfter = grid.Panel.Cursor;
                    Debug.Log($"ffx selftest sphere-grid: mouse Use panel wheel ok=({wheel1},{wheel2}) dir={firstDir} cursor={cursorBefore}->{cursorMid}->{cursorAfter} entries={entries}");
                    if (!wheel1 || cursorMid != cursorBefore + firstDir || !wheel2 || cursorAfter != cursorBefore)
                    {
                        Finish(false, $"mouse check: wheel did not step Use list by 1 ({cursorBefore}->{cursorMid}->{cursorAfter}, dir={firstDir})");
                        yield break;
                    }
                    // Leave cursor stepped by 1 for the screenshot.
                    grid.HandlePanelWheelForTest(firstDir * 3f);
                    yield return WaitForDriver(grid, 10.0);
                    yield return CaptureShot("07-use-list-wheel-remastered");
                }
            }

            // Close interactive panels cleanly via Back.
            for (int closeStep = 0; closeStep < 3; closeStep++)
            {
                if (!grid.Panel.Open || grid.Panel.Handler == 0) break;
                grid.ClickBackForTest();
                yield return WaitFrames(24);
            }

            // 4. Long grouped sweep with a short sphere in red + "Stop before a skipped node (missing sphere)" checkbox.
            grid.SetStopBeforeSkipForTest(false);
            int bestSweepChr = -1, bestSweepNode = -1;
            int bestScore = -1;
            SweepPlan? bestPlan = null;
            var candidateNodes = new List<(int Node, int Cost)>(96);
            var seenCandidates = new HashSet<int>();
            for (int c = 0; c < SphereGridBoard.MaxCharacters; c++)
            {
                if (!board.IsJoined(c)) continue;
                int home = board.Characters[c].Node;
                int[] dist = SphereGridPlanner.Walk(board, c, int.MaxValue, null, home);
                candidateNodes.Clear();
                seenCandidates.Clear();
                // Prioritize unactivated nodes that consume a scarce sphere (held < 20, e.g. Fortune Sphere) so we
                // reliably find a long grouped sweep with a short sphere in red when one exists on the save.
                for (int i = 0; i < board.NodeCount; i++)
                {
                    if (i == home || dist[i] == int.MaxValue || dist[i] < 6) continue;
                    if (!board.Nodes[i].Valid || board.Nodes[i].IsActivatedBy(c)) continue;
                    if (!board.TryGetKind(board.Nodes[i].Kind, out var bk) || !bk.HasBasicGain) continue;
                    bool scarce = false;
                    for (int s = 0; s < board.SphereCount; s++)
                    {
                        var sp = board.Spheres[s];
                        if (sp.IsOrdinaryActivator && (sp.Activates & bk.Bits) != 0 && sp.Count < 20)
                        { scarce = true; break; }
                    }
                    if (scarce && seenCandidates.Add(i))
                        candidateNodes.Add((i, dist[i] + 10000));
                }
                for (int i = 0; i < board.NodeCount; i++)
                {
                    if (i == home || dist[i] == int.MaxValue || dist[i] < 16) continue;
                    if (seenCandidates.Add(i))
                        candidateNodes.Add((i, dist[i]));
                }
                candidateNodes.Sort((a, b) => b.Cost.CompareTo(a.Cost));
                int checkedForChr = 0;
                int scarceChecked = 0;
                for (int k = 0; k < candidateNodes.Count && checkedForChr < 40; k++)
                {
                    bool isScarce = candidateNodes[k].Cost >= 10000;
                    if (!isScarce && k > scarceChecked && ((k - scarceChecked) % Math.Max(1, (candidateNodes.Count - scarceChecked) / 24)) != 0)
                        continue;
                    if (isScarce) scarceChecked++;
                    int target = candidateNodes[k].Node;
                    var sp = SphereGridPlanner.PlanSweep(board, c, target, standOnTarget: true, leaveDark: true, stopBeforeSkipped: false);
                    checkedForChr++;
                    if (sp.Reachable && sp.AllLights.Count >= 6)
                    {
                        int score = (sp.HasShortSpheres ? 100000 : 0) + sp.AllLights.Count * 10 + sp.SphereNeeds.Count;
                        if (score > bestScore)
                        {
                            bestScore = score;
                            bestSweepChr = c;
                            bestSweepNode = target;
                            bestPlan = sp;
                        }
                    }
                    if ((checkedForChr & 7) == 0) yield return null;
                }
            }
            if (bestSweepChr >= 0 && bestSweepNode >= 0 && bestPlan != null)
            {
                yield return SwitchToChar(grid, board, bestSweepChr);
                var sn = board.Nodes[bestSweepNode];
                grid.SetCameraForTest(new Vector2(sn.X, sn.Y), 0.72f);
                grid.InspectNodeForTest(bestSweepNode);
                yield return WaitFrames(10);
                Debug.Log($"ffx selftest sphere-grid: mouse long sweep chr={bestSweepChr} target=#{bestSweepNode} lights={bestPlan.AllLights.Count} short={bestPlan.HasShortSpheres} skipped={bestPlan.SkippedDark.Count}");
                yield return CaptureShot("08-long-sweep-remastered");

                FFXU.Runtime.Looks.LiveLook.Set(true, "selftest");
                ui.Field.SyncLook();
                yield return WaitFrames(8);
                yield return CaptureShot("09-long-sweep-classic");

                FFXU.Runtime.Looks.LiveLook.Set(false, "selftest");
                ui.Field.SyncLook();
                if (bestPlan.HasShortSpheres)
                {
                    grid.SetStopBeforeSkipForTest(true);
                    yield return WaitFrames(8);
                    var halted = grid.PreviewSweep;
                    Debug.Log($"ffx selftest sphere-grid: mouse stop-before-skip halted={halted?.HaltedBeforeSkip} lights={bestPlan.AllLights.Count}->{halted?.AllLights.Count} haltNode=#{halted?.HaltNode}");
                    yield return CaptureShot("10-long-sweep-halted-remastered");
                    grid.SetStopBeforeSkipForTest(false);
                }
            }

            FFXU.Runtime.Looks.LiveLook.Set(false, "selftest");
            ui.Field.SyncLook();
            Finish(true, $"mouse pass: lock=#{lockNode} empty=#{emptyNode} sweep=#{bestSweepNode} (lights={bestPlan?.AllLights.Count ?? 0}, short={bestPlan?.HasShortSpheres ?? false}) shots={_shotsTaken}");
        }

        private IEnumerator RunStockCheck(GameHost host, Ui ui, SphereGridView grid, SphereGridBoard board)
        {
            yield return WaitFrames(10);

            var sb = new StringBuilder();
            int heldNonBasic = 0;
            for (int i = 0; i < board.SphereCount; i++)
            {
                BoardSphere sp = board.Spheres[i];
                if (sp.Count == 0) continue;
                if (sb.Length > 0) sb.Append(", ");
                sb.AppendFormat(CultureInfo.InvariantCulture, "0x{0:x4}(sid={1},b={2},r=0x{3:x},sp={4})={5}",
                    sp.ItemId, sp.SphereId, sp.Behaviour, sp.Range, sp.Special, sp.Count);
                if (!sp.IsOrdinaryActivator) heldNonBasic++;
            }
            Debug.Log($"ffx selftest sphere-grid: stock board spheres total={board.SphereCount} heldNonBasic={heldNonBasic} extraChips={grid.ExtraStockCount} list=[{sb}]");

            var chipLabels = new StringBuilder();
            for (int i = 0; i < grid.ExtraStockCount; i++)
            {
                if (i > 0) chipLabels.Append(" | ");
                chipLabels.Append(grid.ExtraStockLabelAt(i));
            }
            Debug.Log($"ffx selftest sphere-grid: stock extra chips=[{chipLabels}]");

            if (grid.ExtraStockCount != heldNonBasic)
            {
                Finish(false, $"stock check: expected {heldNonBasic} extra chips, saw {grid.ExtraStockCount}");
                yield break;
            }

            // 1. Remastered look: clean board + extra sphere stock chips beside stats.
            FFXU.Runtime.Looks.LiveLook.Set(false, "selftest");
            ui.Field.SyncLook();
            grid.ClearHoverForTest();
            grid.ClearStockHoverForTest();
            yield return WaitFrames(10);
            yield return CaptureShot("01-stock-remastered");

            // 2. Remastered look: hover first held extra sphere chip to verify full-name + count tooltip.
            int hoverItemId = grid.ExtraStockCount > 0 ? grid.ExtraStockItemIdAt(0) : 0x2046;
            grid.HoverStockChipForTest(hoverItemId);
            yield return WaitFrames(8);
            yield return CaptureShot("02-stock-tooltip-remastered");
            grid.ClearStockHoverForTest();

            // 3. Remastered look: open Use Sphere panel (Confirm -> select Use -> Confirm) to prove zero overlap.
            host.TapUpdates(C, 2);
            yield return WaitFrames(20);
            if (grid.Panel.Open && grid.Panel.Panel == SphereGridPanel.CommandPanel && grid.Panel.Cursor == 0)
            {
                host.TapUpdates(Down, 2);
                yield return WaitFrames(15);
            }
            host.TapUpdates(C, 2);
            yield return WaitFrames(24);
            yield return CaptureShot("03-stock-use-panel-remastered");
            // Close only active interactive panels (ItemsPanel / CommandPanel) so we never open Quit Confirm.
            for (int closeStep = 0; closeStep < 2; closeStep++)
            {
                if (!grid.Panel.Open || grid.Panel.Handler == 0) break;
                host.TapUpdates(X, 2);
                yield return WaitFrames(18);
            }

            // 4. Classic look: extra sphere stock chips + tooltip.
            FFXU.Runtime.Looks.LiveLook.Set(true, "selftest");
            ui.Field.SyncLook();
            grid.HoverStockChipForTest(hoverItemId);
            yield return WaitFrames(10);
            yield return CaptureShot("04-stock-classic");
            grid.ClearStockHoverForTest();
            FFXU.Runtime.Looks.LiveLook.Set(false, "selftest");
            ui.Field.SyncLook();
            yield return WaitFrames(8);

            // 5. Use a sphere live and verify its count drops in the board and top bar.
            int useChr = -1;
            int useItem = 0;
            int useNode = -1;
            TryPickUsableExtraSphere(board, out useChr, out useItem, out useNode);

            bool usedSphere = false;
            int countBefore = 0;
            int countAfter = 0;
            string usedLabelBefore = "";
            string usedLabelAfter = "";

            if (useItem > 0 && useChr >= 0 && useNode >= 0)
            {
                countBefore = board.SphereHeldCount(useItem);
                usedLabelBefore = FindExtraLabel(grid, useItem);
                Debug.Log($"ffx selftest sphere-grid: stock using extra sphere 0x{useItem:x4} (countBefore={countBefore}, label='{usedLabelBefore}') chr={useChr} node=#{useNode}");
                if (grid.Driver.StartUseSphere(useChr, useItem, useNode))
                {
                    double t0 = Time.realtimeSinceStartupAsDouble;
                    while (grid.DriverActive && Time.realtimeSinceStartupAsDouble - t0 < 30.0)
                        yield return null;
                    if (grid.DriverActive) grid.Driver.Cancel();
                    yield return WaitFrames(12);
                    countAfter = board.SphereHeldCount(useItem);
                    usedLabelAfter = FindExtraLabel(grid, useItem);
                    bool chipUpdated = countAfter == 0
                        ? usedLabelAfter == "(hidden)"
                        : usedLabelAfter.EndsWith(" " + countAfter.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal);
                    usedSphere = countAfter < countBefore && chipUpdated;
                    Debug.Log($"ffx selftest sphere-grid: stock after extra use 0x{useItem:x4} count={countBefore}->{countAfter} label='{usedLabelBefore}'->'{usedLabelAfter}' chipUpdated={chipUpdated} notice='{grid.Driver.LastNotice}'");
                }
            }

            if (!usedSphere)
            {
                // Fall back to a reachable Move & Sweep (spends basic sphere) if no non-basic sphere target was adjacent.
                int sweepChr = board.CurrentChr < SphereGridBoard.MaxCharacters ? board.CurrentChr : 0;
                int sweepNode = FindBestSweepTarget(board, sweepChr, out var sweepPlan);
                if (sweepNode < 0 || sweepPlan == null || sweepPlan.SphereNeeds.Count == 0)
                {
                    for (int c = 0; c < SphereGridBoard.MaxCharacters; c++)
                    {
                        if (!board.IsJoined(c)) continue;
                        sweepNode = FindBestSweepTarget(board, c, out sweepPlan);
                        if (sweepNode >= 0 && sweepPlan != null && sweepPlan.SphereNeeds.Count > 0)
                        {
                            sweepChr = c;
                            break;
                        }
                    }
                }
                if (sweepNode >= 0 && sweepPlan != null && sweepPlan.SphereNeeds.Count > 0)
                {
                    useItem = sweepPlan.SphereNeeds[0].ItemId;
                    countBefore = board.SphereHeldCount(useItem);
                    Debug.Log($"ffx selftest sphere-grid: stock fallback sweep chr={sweepChr} target=#{sweepNode} sphere=0x{useItem:x4} countBefore={countBefore}");
                    if (grid.Driver.StartSweep(sweepPlan))
                    {
                        double t0 = Time.realtimeSinceStartupAsDouble;
                        while (grid.DriverActive && Time.realtimeSinceStartupAsDouble - t0 < 45.0)
                            yield return null;
                        if (grid.DriverActive) grid.Driver.Cancel();
                        yield return WaitFrames(12);
                        countAfter = board.SphereHeldCount(useItem);
                        usedSphere = countAfter < countBefore;
                        Debug.Log($"ffx selftest sphere-grid: stock after sweep sphere=0x{useItem:x4} count={countBefore}->{countAfter} notice='{grid.Driver.LastNotice}'");
                    }
                }
            }

            if (!usedSphere)
            {
                Finish(false, "stock check: could not use a sphere and observe its count drop");
                yield break;
            }

            yield return CaptureShot("05-stock-after-use");
            Finish(true, $"stock pass: extraChips={grid.ExtraStockCount} heldNonBasic={heldNonBasic} used=0x{useItem:x4} count={countBefore}->{countAfter} shots={_shotsTaken}");
        }

        private static string FindExtraLabel(SphereGridView grid, int itemId)
        {
            for (int i = 0; i < grid.ExtraStockCount; i++)
                if (grid.ExtraStockItemIdAt(i) == itemId) return grid.ExtraStockLabelAt(i);
            return "(hidden)";
        }

        private static bool TryPickUsableExtraSphere(SphereGridBoard board, out int chrOut, out int itemOut, out int nodeOut)
        {
            chrOut = -1;
            itemOut = 0;
            nodeOut = -1;

            // 1. Prefer a held Key sphere (Special 1..4) next to any joined character's standing node.
            for (int c = 0; c < SphereGridBoard.MaxCharacters; c++)
            {
                if (!board.IsJoined(c)) continue;
                int home = board.Characters[c].Node;
                if (home < 0 || home >= board.NodeCount) continue;
                int deg = board.NeighborLinkCount(home);
                for (int k = 0; k < deg; k++)
                {
                    int nb = board.OtherEnd(board.NeighborLinkAt(home, k), home);
                    if (nb < 0 || nb >= board.NodeCount) continue;
                    if (!board.TryGetKind(board.Nodes[nb].Kind, out var bk)) continue;
                    if (bk.IsLock && bk.LockLevel >= 1 && bk.LockLevel <= 4)
                    {
                        for (int s = 0; s < board.SphereCount; s++)
                        {
                            BoardSphere sp = board.Spheres[s];
                            if (sp.Count > 0 && sp.Behaviour == 2 && sp.Special == bk.LockLevel)
                            {
                                chrOut = c;
                                itemOut = sp.ItemId;
                                nodeOut = nb;
                                return true;
                            }
                        }
                    }
                }
            }

            // 2. Otherwise prefer a held stat-creating sphere (Special 5..7, 16..22) on an empty node at/beside a joined character.
            for (int s = 0; s < board.SphereCount; s++)
            {
                BoardSphere sp = board.Spheres[s];
                bool isStatCreator = sp.Behaviour == 2 && ((sp.Special >= 5 && sp.Special <= 7) || (sp.Special >= 16 && sp.Special <= 22));
                if (sp.Count == 0 || !isStatCreator) continue;
                for (int c = 0; c < SphereGridBoard.MaxCharacters; c++)
                {
                    if (!board.IsJoined(c)) continue;
                    int home = board.Characters[c].Node;
                    if (home < 0 || home >= board.NodeCount) continue;
                    if (board.TryGetKind(board.Nodes[home].Kind, out var hk) && hk.IsEmpty)
                    {
                        chrOut = c;
                        itemOut = sp.ItemId;
                        nodeOut = home;
                        return true;
                    }
                    int deg = board.NeighborLinkCount(home);
                    for (int k = 0; k < deg; k++)
                    {
                        int nb = board.OtherEnd(board.NeighborLinkAt(home, k), home);
                        if (nb >= 0 && nb < board.NodeCount && board.TryGetKind(board.Nodes[nb].Kind, out var nk) && nk.IsEmpty)
                        {
                            chrOut = c;
                            itemOut = sp.ItemId;
                            nodeOut = nb;
                            return true;
                        }
                    }
                }
            }

            // 3. Otherwise prefer a held Special / Skill / Wht Magic / Blk Magic / Attribute / Master sphere
            //    (Behaviour 1, Range 0x20) on any node another character has already activated (or any basic gain for Master).
            int activeChr = board.CurrentChr < SphereGridBoard.MaxCharacters ? board.CurrentChr : 0;
            for (int s = 0; s < board.SphereCount; s++)
            {
                BoardSphere sp = board.Spheres[s];
                if (sp.Count == 0 || sp.Behaviour != 1 || sp.Range != 0x20) continue;
                for (int i = 0; i < board.NodeCount; i++)
                {
                    var node = board.Nodes[i];
                    if (!node.Valid || node.IsActivatedBy(activeChr)) continue;
                    if (!board.TryGetKind(node.Kind, out var bk) || bk.IsLock || bk.IsEmpty) continue;
                    bool match = false;
                    if (sp.Special == 0) // Master
                        match = SphereGridPlanner.HasBasicGain(board, activeChr, i, out _);
                    else if (sp.Special == 24) // Attribute
                        match = (bk.Bits & 0x03ff) != 0 && bk.Amount > 0 && node.IsActivatedByOther(activeChr);
                    else if (sp.Special == 8) // Special
                        match = bk.IsAbility && bk.Glyph == 0x0f && node.IsActivatedByOther(activeChr);
                    else if (sp.Special == 9) // Skill
                        match = bk.IsAbility && bk.Glyph == 0x0e && node.IsActivatedByOther(activeChr);
                    else if (sp.Special == 10) // Wht Magic
                        match = bk.IsAbility && bk.Glyph == 0x0c && node.IsActivatedByOther(activeChr);
                    else if (sp.Special == 11) // Blk Magic
                        match = bk.IsAbility && bk.Glyph == 0x0d && node.IsActivatedByOther(activeChr);
                    if (match)
                    {
                        chrOut = activeChr;
                        itemOut = sp.ItemId;
                        nodeOut = i;
                        return true;
                    }
                }
            }

            // 4. Otherwise prefer a held Return / Friend / Teleport / Warp sphere (Special 12..15).
            int activeHome = board.Characters[activeChr].Node;
            for (int s = 0; s < board.SphereCount; s++)
            {
                BoardSphere sp = board.Spheres[s];
                if (sp.Count == 0 || sp.Behaviour != 2 || sp.Special < 12 || sp.Special > 15) continue;
                for (int i = 0; i < board.NodeCount; i++)
                {
                    if (i == activeHome || !board.Nodes[i].Valid || SphereGridPlanner.BlocksMove(board, i)) continue;
                    bool match = false;
                    if (sp.Special == 12) // Return: any node activeChr already activated
                        match = board.Nodes[i].IsActivatedBy(activeChr);
                    else if (sp.Special == 14) // Friend: another joined character's standing node
                    {
                        for (int c = 0; c < SphereGridBoard.MaxCharacters; c++)
                            if (c != activeChr && board.IsJoined(c) && board.Characters[c].Node == i) { match = true; break; }
                    }
                    else if (sp.Special == 13) // Teleport: any node activated by another character
                        match = board.Nodes[i].IsActivatedByOther(activeChr);
                    else if (sp.Special == 15) // Warp: any non-lock node
                        match = true;
                    if (match)
                    {
                        chrOut = activeChr;
                        itemOut = sp.ItemId;
                        nodeOut = i;
                        return true;
                    }
                }
            }

            return false;
        }

        private static int CountNodeUnlocks(SphereGridBoard board, int nodeIdx)
        {
            if ((uint)nodeIdx >= (uint)board.NodeCount) return 0;
            var n = board.Nodes[nodeIdx];
            if (!n.Valid) return 0;
            if (board.TryGetKind(n.Kind, out var k) && (k.IsLock || k.IsEmpty)) return 0;
            int cnt = 0;
            for (int c = 0; c < SphereGridBoard.MaxCharacters; c++)
                if ((n.ActMask & (1 << c)) != 0) cnt++;
            return cnt;
        }

        private IEnumerator RunLabelsCheck(GameHost host, Ui ui, SphereGridView grid, SphereGridBoard board)
        {
            // Log every joined character's standing node unlock count and find the best multi-unlocked node on the board.
            int bestChr = board.CurrentChr < SphereGridBoard.MaxCharacters ? board.CurrentChr : 0;
            int bestChrUnlocks = CountNodeUnlocks(board, board.CursorNode);
            for (int c = 0; c < SphereGridBoard.MaxCharacters; c++)
            {
                if (!board.IsJoined(c)) continue;
                int u = CountNodeUnlocks(board, board.Characters[c].Node);
                Debug.Log($"ffx selftest sphere-grid: labels chr={c} node=#{board.Characters[c].Node} unlocks={u} actMask=0x{(board.Characters[c].Node < board.NodeCount ? board.Nodes[board.Characters[c].Node].ActMask : 0):x2}");
                if (u > bestChrUnlocks)
                {
                    bestChrUnlocks = u;
                    bestChr = c;
                }
            }

            // Switch via real R1 taps to the joined character standing on the most-unlocked node if better than current.
            if (bestChr != board.CurrentChr)
            {
                for (int tries = 0; tries < 8 && board.CurrentChr != bestChr; tries++)
                {
                    int before = board.CurrentChr;
                    host.TapUpdates(R1, 2);
                    double t0 = Time.realtimeSinceStartupAsDouble;
                    while (board.CurrentChr == before && Time.realtimeSinceStartupAsDouble - t0 < 2.5)
                        yield return null;
                    yield return WaitFrames(8);
                }
            }

            // Find the node on the board unlocked by the most characters (preferring >= 2) and nearest to current cursor.
            int bestNode = board.CursorNode < board.NodeCount ? board.CursorNode : 0;
            int bestNodeUnlocks = CountNodeUnlocks(board, bestNode);
            Vector2 startPos = bestNode < board.NodeCount ? new Vector2(board.Nodes[bestNode].X, board.Nodes[bestNode].Y) : Vector2.zero;
            float bestDist = float.MaxValue;
            for (int i = 0; i < board.NodeCount; i++)
            {
                int u = CountNodeUnlocks(board, i);
                if (u < 2) continue;
                float d = Vector2.Distance(new Vector2(board.Nodes[i].X, board.Nodes[i].Y), startPos);
                if (u > bestNodeUnlocks || (u == bestNodeUnlocks && d < bestDist))
                {
                    bestNodeUnlocks = u;
                    bestNode = i;
                    bestDist = d;
                }
            }

            // If cursor node has fewer than 2 unlocked characters and a multi-unlocked node exists, steer the real Browse
            // cursor toward it with directional taps (capped at 5s stall / 30 steps).
            if (CountNodeUnlocks(board, board.CursorNode) < 2 && bestNodeUnlocks >= 2 && bestNode != board.CursorNode)
            {
                Vector2 targetPos = new Vector2(board.Nodes[bestNode].X, board.Nodes[bestNode].Y);
                double lastMoveAt = Time.realtimeSinceStartupAsDouble;
                for (int step = 0; step < 30 && CountNodeUnlocks(board, board.CursorNode) < 2; step++)
                {
                    int cur = board.CursorNode;
                    if (cur < 0 || cur >= board.NodeCount) break;
                    Vector2 curPos = new Vector2(board.Nodes[cur].X, board.Nodes[cur].Y);
                    Vector2 delta = targetPos - curPos;
                    if (delta.sqrMagnitude < 1f) break;
                    int scan = Mathf.Abs(delta.x) >= Mathf.Abs(delta.y)
                        ? (delta.x >= 0f ? Right : Left)
                        : (delta.y >= 0f ? Down : Up);
                    host.TapUpdates(scan, 2);
                    double waitStart = Time.realtimeSinceStartupAsDouble;
                    while (board.CursorNode == cur && Time.realtimeSinceStartupAsDouble - waitStart < 0.6)
                        yield return null;
                    if (board.CursorNode != cur)
                        lastMoveAt = Time.realtimeSinceStartupAsDouble;
                    else if (Time.realtimeSinceStartupAsDouble - lastMoveAt > 5.0)
                        break;
                }
                yield return WaitFrames(8);
            }

            int finalCursor = board.CursorNode < board.NodeCount ? board.CursorNode : 0;
            int finalCursorUnlocks = CountNodeUnlocks(board, finalCursor);
            int hoverTarget = finalCursorUnlocks >= bestNodeUnlocks ? finalCursor : bestNode;
            Vector2 cursorPos = new Vector2(board.Nodes[finalCursor].X, board.Nodes[finalCursor].Y);
            Vector2 hoverPos = new Vector2(board.Nodes[hoverTarget].X, board.Nodes[hoverTarget].Y);

            Debug.Log($"ffx selftest sphere-grid: labels final chr={board.CurrentChr} cursor=#{finalCursor} cursorUnlocks={finalCursorUnlocks} actMask=0x{board.Nodes[finalCursor].ActMask:x2} hover=#{hoverTarget} hoverUnlocks={CountNodeUnlocks(board, hoverTarget)}");

            // 1. Remastered: no pointer hover -> no passive floating box; footer shows multi-unlocked node.
            FFXU.Runtime.Looks.LiveLook.Set(false, "selftest");
            ui.Field.SyncLook();
            grid.ClearHoverForTest();
            grid.SetCameraForTest(cursorPos, 1.45f);
            yield return WaitFrames(10);
            if (grid.HoverVisible)
            {
                Finish(false, "labels check: passive floating box was visible in Remastered with no pointer hover");
                yield break;
            }
            yield return CaptureShot("01-footer-nofloat-remastered");

            // 2. Remastered: explicit pointer hover over multi-unlocked node shows hover box cleanly.
            grid.SetCameraForTest(hoverPos, 1.45f);
            yield return WaitFrames(6);
            grid.HoverNodeForTest(hoverTarget);
            yield return WaitFrames(10);
            if (!grid.HoverVisible)
            {
                Finish(false, "labels check: pointer hover box did not show in Remastered");
                yield break;
            }
            yield return CaptureShot("02-hover-unlocked-remastered");

            // 3. Classic: no pointer hover -> no passive floating box; footer shows multi-unlocked node.
            FFXU.Runtime.Looks.LiveLook.Set(true, "selftest");
            ui.Field.SyncLook();
            grid.ClearHoverForTest();
            grid.SetCameraForTest(cursorPos, 1.45f);
            yield return WaitFrames(10);
            if (grid.HoverVisible)
            {
                Finish(false, "labels check: passive floating box was visible in Classic with no pointer hover");
                yield break;
            }
            yield return CaptureShot("03-footer-nofloat-classic");

            // 4. Classic: explicit pointer hover over multi-unlocked node shows hover box cleanly.
            grid.SetCameraForTest(hoverPos, 1.45f);
            yield return WaitFrames(6);
            grid.HoverNodeForTest(hoverTarget);
            yield return WaitFrames(10);
            if (!grid.HoverVisible)
            {
                Finish(false, "labels check: pointer hover box did not show in Classic");
                yield break;
            }
            yield return CaptureShot("04-hover-unlocked-classic");

            FFXU.Runtime.Looks.LiveLook.Set(false, "selftest");
            ui.Field.SyncLook();
            grid.ClearHoverForTest();
            Finish(true, $"labels pass: cursor=#{finalCursor} unlocks={finalCursorUnlocks} hover=#{hoverTarget} hoverUnlocks={CountNodeUnlocks(board, hoverTarget)} shots={_shotsTaken}");
        }

        private void GridLinesLateUpdate(Ui ui, double now)
        {
            if (_gridLinesStarted) return;
            var grid = ui.Field.Grid;
            var board = grid.Board;
            if (!board.Open || board.NodeCount == 0)
            {
                if (now - _phaseAt > 15) Finish(false, "grid-lines check: FXSB board never populated");
                return;
            }
            if (board.Fading || board.Busy) return;
            _gridLinesStarted = true;
            StartCoroutine(RunGridLines(ui, grid, board));
        }

        private IEnumerator RunGridLines(Ui ui, SphereGridView grid, SphereGridBoard board)
        {
            int activeChr = board.CurrentChr < SphereGridBoard.MaxCharacters ? board.CurrentChr : 0;
            int activeMask = 1 << activeChr;
            Vector2 cursorPos = board.CursorNode < board.NodeCount
                ? new Vector2(board.Nodes[board.CursorNode].X, board.Nodes[board.CursorNode].Y)
                : Vector2.zero;

            // 1. Pick a prominent curved travelled link (prefer active character's, longest sweep).
            int bestCurve = -1;
            float bestCurveScore = -1f;
            Vector2 curveMid = cursorPos;
            for (int j = 0; j < board.LinkCount; j++)
            {
                var l = board.Links[j];
                if (!l.HasAnchor || l.A >= board.NodeCount || l.B >= board.NodeCount || l.Anchor >= board.NodeCount) continue;
                bool activeTrav = (l.Travelled & activeMask) != 0;
                bool anyTrav = (l.Travelled & 0x7f) != 0;
                if (!anyTrav) continue;
                var na = board.Nodes[l.A];
                var nb = board.Nodes[l.B];
                var nc = board.Nodes[l.Anchor];
                Vector2 va = new Vector2(na.X - nc.X, na.Y - nc.Y);
                Vector2 vb = new Vector2(nb.X - nc.X, nb.Y - nc.Y);
                float ra = va.magnitude, rb = vb.magnitude;
                if (ra < 5f || rb < 5f) continue;
                float angA = Mathf.Atan2(va.y, va.x);
                float delta = Mathf.Atan2(vb.y, vb.x) - angA;
                while (delta > Mathf.PI) delta -= Mathf.PI * 2f;
                while (delta < -Mathf.PI) delta += Mathf.PI * 2f;
                float arcLen = Mathf.Abs(delta) * 0.5f * (ra + rb);
                float score = arcLen + (activeTrav ? 200f : 0f);
                if (score > bestCurveScore)
                {
                    bestCurveScore = score;
                    bestCurve = j;
                    float midAng = angA + delta * 0.5f;
                    float midR = 0.5f * (ra + rb);
                    curveMid = new Vector2(nc.X + Mathf.Cos(midAng) * midR, nc.Y + Mathf.Sin(midAng) * midR);
                }
            }

            // 2. Pick a default-zoom viewpoint near curved travelled paths AND lock-blocked links.
            Vector2 defaultCenter = cursorPos;
            float bestDefaultScore = float.MaxValue;
            for (int j = 0; j < board.LinkCount; j++)
            {
                var l = board.Links[j];
                if (l.A >= board.NodeCount || l.B >= board.NodeCount) continue;
                bool isLockLink = (l.Flags & BoardLink.FlagLockBlocked) != 0
                    || (board.TryGetKind(board.Nodes[l.A].Kind, out var ka) && ka.IsLock)
                    || (board.TryGetKind(board.Nodes[l.B].Kind, out var kb) && kb.IsLock);
                if (!isLockLink) continue;
                Vector2 mid = new Vector2(
                    0.5f * (board.Nodes[l.A].X + board.Nodes[l.B].X),
                    0.5f * (board.Nodes[l.A].Y + board.Nodes[l.B].Y));
                float d = Vector2.Distance(mid, curveMid);
                if (d < bestDefaultScore)
                {
                    bestDefaultScore = d;
                    defaultCenter = Vector2.Lerp(curveMid, mid, 0.45f);
                }
            }

            // 3. Pick a stat/ability node unlocked by the most characters (preferring >= 2).
            int unlockedNode = board.CursorNode < board.NodeCount ? board.CursorNode : 0;
            int bestActCount = -1;
            for (int i = 0; i < board.NodeCount; i++)
            {
                var n = board.Nodes[i];
                if (!n.Valid || (n.ActMask & 0x7f) == 0) continue;
                if (board.TryGetKind(n.Kind, out var k) && (k.IsLock || k.IsEmpty)) continue;
                int cnt = 0;
                for (int c = 0; c < SphereGridBoard.MaxCharacters; c++)
                    if ((n.ActMask & (1 << c)) != 0) cnt++;
                int tieBonus = n.IsActivatedBy(activeChr) ? 1 : 0;
                int total = cnt * 10 + tieBonus;
                if (total > bestActCount)
                {
                    bestActCount = total;
                    unlockedNode = i;
                }
            }

            Debug.Log(string.Format(CultureInfo.InvariantCulture,
                "ffx selftest sphere-grid: grid-lines targets chr={0} cursor={1} curveLink={2} curveMid=({3:F1},{4:F1}) defaultCenter=({5:F1},{6:F1}) unlockedNode={7} actMask=0x{8:x2}",
                activeChr, board.CursorNode, bestCurve, curveMid.x, curveMid.y, defaultCenter.x, defaultCenter.y,
                unlockedNode, board.Nodes[unlockedNode].ActMask));

            // Pictures in Remastered look
            FFXU.Runtime.Looks.LiveLook.Set(false, "selftest");
            ui.Field.SyncLook();
            grid.ClearHoverForTest();
            grid.SetCameraForTest(defaultCenter, 1.25f);
            yield return WaitFrames(8);
            yield return CaptureShot("01-default-remastered");

            grid.SetCameraForTest(curveMid, 3.0f);
            yield return WaitFrames(8);
            yield return CaptureShot("02-curve-zoomin-remastered");

            grid.ZoomToFitForTest();
            yield return WaitFrames(25);
            yield return CaptureShot("03-zoomout-remastered");

            Vector2 unlockedPos = new Vector2(board.Nodes[unlockedNode].X, board.Nodes[unlockedNode].Y);
            grid.SetCameraForTest(unlockedPos, 1.8f);
            yield return WaitFrames(6);
            grid.HoverNodeForTest(unlockedNode);
            yield return WaitFrames(6);
            yield return CaptureShot("04-hover-unlocked-remastered");

            grid.ClearHoverForTest();
            grid.SetCameraForTest(cursorPos, 1.8f);
            yield return WaitFrames(8);
            yield return CaptureShot("05-cursor-card-remastered");

            // Pictures in Classic look
            FFXU.Runtime.Looks.LiveLook.Set(true, "selftest");
            ui.Field.SyncLook();
            grid.SetCameraForTest(defaultCenter, 1.25f);
            yield return WaitFrames(8);
            yield return CaptureShot("06-default-classic");

            grid.ZoomToFitForTest();
            yield return WaitFrames(25);
            yield return CaptureShot("07-zoomout-classic");

            // Restore Remastered for cost measurement
            FFXU.Runtime.Looks.LiveLook.Set(false, "selftest");
            ui.Field.SyncLook();
            grid.ClearHoverForTest();

            if (GameSettings.Flag("sphere-grid-cost"))
            {
                QualitySettings.vSyncCount = 0;
                Application.targetFrameRate = -1;

                using var recMain = ProfilerRecorder.StartNew(ProfilerCategory.Internal, "Main Thread");
                using var recWaitPresent = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Gfx.WaitForPresentOnGfxThread");
                using var recPresentWait = ProfilerRecorder.StartNew(ProfilerCategory.Render, "CPU Main Thread Present Wait Time");
                using var recWaitFps = ProfilerRecorder.StartNew(ProfilerCategory.Internal, "WaitForTargetFPS");
                using var recRender = ProfilerRecorder.StartNew(ProfilerCategory.Render, "CPU Render Thread Frame Time");
                using var recGpu = ProfilerRecorder.StartNew(ProfilerCategory.Render, "GPU Frame Time");
                using var recGc = ProfilerRecorder.StartNew(ProfilerCategory.Memory, "GC Allocated In Frame");

                grid.SetCameraForTest(defaultCenter, 1.25f);
                yield return MeasureGridPhase("open_idle", 4.0, grid, recMain, recWaitPresent, recPresentWait, recWaitFps, recRender, recGpu, recGc, null);

                double panT0 = Time.realtimeSinceStartupAsDouble;
                yield return MeasureGridPhase("panning_default", 4.0, grid, recMain, recWaitPresent, recPresentWait, recWaitFps, recRender, recGpu, recGc, () =>
                {
                    float t = (float)(Time.realtimeSinceStartupAsDouble - panT0);
                    Vector2 off = new Vector2(Mathf.Cos(t * 1.4f) * 260f, Mathf.Sin(t * 1.1f) * 200f);
                    grid.SetCameraForTest(defaultCenter + off, 1.25f);
                });

                double panT1 = Time.realtimeSinceStartupAsDouble;
                yield return MeasureGridPhase("panning_zoomout", 4.0, grid, recMain, recWaitPresent, recPresentWait, recWaitFps, recRender, recGpu, recGc, () =>
                {
                    float t = (float)(Time.realtimeSinceStartupAsDouble - panT1);
                    Vector2 off = new Vector2(Mathf.Cos(t * 1.4f) * 180f, Mathf.Sin(t * 1.1f) * 140f);
                    grid.SetCameraForTest(defaultCenter + off, 0.35f);
                });
            }

            if (GameSettings.Flag("grid-lines-edges") && GameHost.Instance is { } edgeHost)
            {
                // Edge case 1: live F7 look toggle while the grid is open.
                FFXU.Runtime.Looks.LiveLook.Toggle("selftest-f7");
                yield return WaitFrames(8);
                bool toggledClassic = FFXU.Runtime.Looks.LiveLook.Classic;
                yield return CaptureShot("08-edge-f7-classic");
                FFXU.Runtime.Looks.LiveLook.Toggle("selftest-f7");
                yield return WaitFrames(8);
                if (!toggledClassic || FFXU.Runtime.Looks.LiveLook.Classic)
                {
                    Finish(false, "grid-lines edge: F7 live look toggle did not round-trip");
                    yield break;
                }

                // Edge case 2: window resize with the grid open (4:3 -> 21:9).
                Screen.SetResolution(1024, 768, false);
                yield return WaitFrames(12);
                grid.SetCameraForTest(defaultCenter, 1.25f);
                yield return WaitFrames(6);
                yield return CaptureShot("09-edge-resize-4x3");

                Screen.SetResolution(1920, 820, false);
                yield return WaitFrames(12);
                grid.SetCameraForTest(defaultCenter, 1.25f);
                yield return WaitFrames(6);
                yield return CaptureShot("10-edge-resize-21x9");

                // Edge case 3: close and reopen the Sphere Grid cleanly.
                edgeHost.TapUpdates(X, 2); // open Quit confirmation
                yield return WaitFrames(24);
                edgeHost.TapUpdates(C, 2); // confirm Yes (default cursor 0)
                double closeWait = Time.realtimeSinceStartupAsDouble;
                while (edgeHost.View.Current is { } cs && cs.SphereGrid.Open)
                {
                    if (Time.realtimeSinceStartupAsDouble - closeWait > 10.0)
                    {
                        Finish(false, "grid-lines edge: sphere grid did not close");
                        yield break;
                    }
                    yield return null;
                }
                yield return WaitFrames(12);
                // Reopen Sphere Grid from field menu (cursor is still on Sphere Grid; second Enter confirms character picker).
                double reopenWait = Time.realtimeSinceStartupAsDouble;
                double nextReopenTap = reopenWait;
                while (edgeHost.View.Current is not { } rs || !rs.SphereGrid.Open || !grid.Board.Open || grid.Board.NodeCount == 0 || grid.Board.Fading)
                {
                    double tNow = Time.realtimeSinceStartupAsDouble;
                    if (tNow >= nextReopenTap && (edgeHost.View.Current is not { } cur || !cur.SphereGrid.Open))
                    {
                        // lane B313: the timer moves only when a press was queued, never behind an Enter still in flight
                        if (SelfTestInput.TapIfIdle(edgeHost, Enter, 3))
                            nextReopenTap = tNow + 1.2;
                    }
                    if (tNow - reopenWait > 15.0)
                    {
                        Finish(false, "grid-lines edge: sphere grid did not reopen cleanly");
                        yield break;
                    }
                    yield return null;
                }
                yield return WaitFrames(10);
                yield return CaptureShot("11-edge-reopened");
                Debug.Log($"ffx selftest sphere-grid: edge checks PASS (f7 round-trip, resize 4:3+21:9, close+reopen nodes={grid.Board.NodeCount})");
            }

            Finish(true, $"grid-lines pass: nodes={board.NodeCount} links={board.LinkCount} shots={_shotsTaken}");
        }

        private IEnumerator WaitFrames(int count)
        {
            for (int i = 0; i < count; i++) yield return null;
        }

        private IEnumerator CaptureShot(string name)
        {
            if (_shots == null) yield break;
            _shotsTaken++;
            yield return Capture(Path.Combine(_shots, name + ".png"));
        }

        private IEnumerator MeasureGridPhase(string phase, double seconds, SphereGridView grid,
            ProfilerRecorder recMain, ProfilerRecorder recWaitPresent, ProfilerRecorder recPresentWait,
            ProfilerRecorder recWaitFps, ProfilerRecorder recRender, ProfilerRecorder recGpu, ProfilerRecorder recGc, Action? perFrame)
        {
            for (double w0 = Time.realtimeSinceStartupAsDouble; Time.realtimeSinceStartupAsDouble - w0 < 0.8;)
            {
                perFrame?.Invoke();
                yield return null;
            }
            var mainWork = new List<double>(1024);
            var renderMs = new List<double>(1024);
            var gpuMs = new List<double>(1024);
            var frameGap = new List<double>(1024);
            var drawMs = new List<double>(1024);
            long vertsSum = 0, indicesSum = 0, flushesSum = 0, gcSum = 0, gcMax = 0;
            int samples = 0, gcSamples = 0;
            double start = Time.realtimeSinceStartupAsDouble;
            while (Time.realtimeSinceStartupAsDouble - start < seconds)
            {
                perFrame?.Invoke();
                yield return null;
                frameGap.Add(Time.unscaledDeltaTime * 1000.0);
                if (recMain.Valid && recMain.LastValue > 0)
                {
                    double main = recMain.LastValue * 1e-6;
                    double wp = recWaitPresent.Valid && recWaitPresent.LastValue > 0 ? recWaitPresent.LastValue * 1e-6 : 0.0;
                    double pw = recPresentWait.Valid && recPresentWait.LastValue > 0 ? recPresentWait.LastValue * 1e-6 : 0.0;
                    double wf = recWaitFps.Valid && recWaitFps.LastValue > 0 ? recWaitFps.LastValue * 1e-6 : 0.0;
                    mainWork.Add(Math.Max(0.0, main - Math.Max(wp, pw) - wf));
                }
                if (recRender.Valid && recRender.LastValue > 0) renderMs.Add(recRender.LastValue * 1e-6);
                if (recGpu.Valid && recGpu.LastValue > 0) gpuMs.Add(recGpu.LastValue * 1e-6);
                if (recGc.Valid)
                {
                    long gcb = recGc.LastValue;
                    gcSum += gcb;
                    if (gcb > gcMax) gcMax = gcb;
                    gcSamples++;
                }
                drawMs.Add(grid.Canvas.LastDrawMs);
                vertsSum += grid.Canvas.LastVertexCount;
                indicesSum += grid.Canvas.LastIndexCount;
                flushesSum += grid.Canvas.LastFlushCount;
                samples++;
            }
            double gapMean = StatMean(frameGap);
            double fps = gapMean > 0.01 ? 1000.0 / gapMean : 0.0;
            double avgVerts = samples > 0 ? (double)vertsSum / samples : 0.0;
            double avgIndices = samples > 0 ? (double)indicesSum / samples : 0.0;
            double avgFlushes = samples > 0 ? (double)flushesSum / samples : 0.0;
            double avgGc = gcSamples > 0 ? (double)gcSum / gcSamples : -1.0;
            Debug.Log(string.Format(CultureInfo.InvariantCulture,
                "ffx selftest sphere-grid: cost phase={0} frames={1} {2}x{3} main_work mean={4:F3}ms p95={5:F3}ms | " +
                "render mean={6:F3}ms p95={7:F3}ms | gpu mean={8:F3}ms p95={9:F3}ms | " +
                "canvas_draw mean={10:F3}ms p95={11:F3}ms verts={12:F0} tris={13:F0} flushes={14:F1} | " +
                "gc_alloc mean={15:F0}B max={16}B | frame_gap mean={17:F3}ms ({18:F1} fps)",
                phase, frameGap.Count, Screen.width, Screen.height,
                StatMean(mainWork), StatPct(mainWork, 0.95),
                StatMean(renderMs), StatPct(renderMs, 0.95),
                StatMean(gpuMs), StatPct(gpuMs, 0.95),
                StatMean(drawMs), StatPct(drawMs, 0.95),
                avgVerts, avgIndices / 3.0, avgFlushes,
                avgGc, gcMax,
                gapMean, fps));
        }

        private static double StatMean(List<double> v)
        {
            if (v.Count == 0) return 0.0;
            double s = 0.0;
            for (int i = 0; i < v.Count; i++) s += v[i];
            return s / v.Count;
        }

        private static double StatPct(List<double> v, double p)
        {
            if (v.Count == 0) return 0.0;
            v.Sort();
            int idx = Mathf.Clamp((int)Math.Floor(p * (v.Count - 1)), 0, v.Count - 1);
            return v[idx];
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

        /// <summary>
        /// Lane B417 (<c>--grid-long</c>): the affordable sweep with the longest walk, so the live check has many cursor
        /// steps; ties go to the plan that lights more nodes.
        /// </summary>
        private static int FindLongSweepTarget(SphereGridBoard board, int chr, out SweepPlan? bestPlan)
        {
            bestPlan = null;
            if (chr < 0 || chr >= SphereGridBoard.MaxCharacters) return -1;
            int slv = board.Characters[chr].SlvAvail;
            if (slv <= 0) return -1;
            int home = board.Characters[chr].Node;
            int[] cost = SphereGridPlanner.Walk(board, chr, slv);
            int bestNode = -1, bestScore = 0;
            for (int n = 0; n < board.NodeCount; n++)
            {
                if (n == home || cost[n] == int.MaxValue || !board.Nodes[n].Valid) continue;
                var plan = SphereGridPlanner.PlanSweep(board, chr, n, standOnTarget: true, leaveDark: true);
                if (!plan.Reachable || !plan.CanAfford || plan.AllLights.Count == 0) continue;
                int steps = 0;
                for (int i = 0; i < plan.Stops.Count; i++)
                    if (plan.Stops[i].MovePath != null) steps += plan.Stops[i].MovePath.Length;
                int score = steps * 64 + Math.Min(plan.AllLights.Count, 63);
                if (score > bestScore) { bestScore = score; bestNode = n; bestPlan = plan; }
            }
            return bestNode;
        }

        /// <summary>Lane B417: <c>--grid-hitch=MS:EVERY</c> holds this frame while the live Move &amp; Sweep runs.</summary>
        private void HoldFrameForHitch()
        {
            if (_hitchMs <= 0 || _upgradeStep != 4 || !_upgradeSweepStarted) return;
            if (_hitchEvery > 1 && Time.frameCount % _hitchEvery != 0) return;
            _hitchedFrames++;
            System.Threading.Thread.Sleep(_hitchMs);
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
            // Skip and Auto-fill capture their own evidence (ship and preview). Synchronous PNGs
            // on every cursor change interfere with input pacing, particularly at ultrawide sizes.
            if (_shots != null && !_skipMode && _mode != "autofill")
                Shot("panel-" + _panel.Panel + "-zoom-" + _panel.Zoom + "-" + _shotsTaken);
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

        /// <summary>Lane B417 (review): how long the mid-sweep still waits for a cursor walk before it names the screen it sees.</summary>
        internal const double WalkShotWaitSeconds = 4.0;

        /// <summary>
        /// Lane B417 (review): the name of the mid-sweep still: "04-sweep-running" while the game is on a cursor walk
        /// (<paramref name="mode"/> is a move target or a node to use a sphere on) with no panel up
        /// (<paramref name="panelShown"/> false); else null until <see cref="WalkShotWaitSeconds"/>
        /// (<paramref name="sinceDue"/>) have passed, then the screen's own name, so a picture of the game's yes/no
        /// card is never titled a running sweep.
        /// </summary>
        internal static string? MidSweepStillName(SphereGridMode mode, bool panelShown, double sinceDue)
        {
            bool walk = (mode == SphereGridMode.ChooseMoveTarget || mode == SphereGridMode.ItemTarget) && !panelShown;
            if (walk) return "04-sweep-running";
            return sinceDue >= WalkShotWaitSeconds ? "04-sweep-" + mode : null;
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

        private bool _unfocused;
        private double _unfocusedAt;
        private int _unfocusedFrame;

        private void Finish(bool pass, string why)
        {
            _finish = true;
            GameHost.PlantNoAutoInput = false;
            var cs = GameHost.Instance?.Game?.CursorSoundStats() ?? (-1, -1, -1);
            Debug.Log($"ffx selftest sphere-grid: {(pass ? "PASS" : "FAIL")} ({why}); direction taps fed {DirectionTaps()}, "
                + $"cursor sounds played {cs.Played}, dropped {cs.Dropped}, quiet windows {cs.Asks}");
            StartCoroutine(Exit(pass));
        }

        private static IEnumerator Exit(bool pass)
        {
            yield return new WaitForEndOfFrame();
            yield return null;
            SelfTestExit.Quit(pass ? 0 : 1);
        }
    }

    /// <summary>
    /// Lane B417 (review): the confirm-move cards the game opens while a Move &amp; Sweep runs, as the self-test sees them
    /// each frame. A sweep asks for one confirm per move op, on that op's own target node. A card on any other node, or
    /// a second on a target, is the fault the lane fixed (the game asked again partway through a route) and fails the check.
    /// </summary>
    internal struct SphereGridConfirmCards
    {
        private int[] _targets;
        private bool[] _confirmed;
        private int _cards, _stray, _firstStray;
        private bool _wasShown;

        /// <summary>Move ops of the sweep this counts for.</summary>
        internal int Moves => _targets.Length;
        /// <summary>Confirm-move cards the game opened.</summary>
        internal int Cards => _cards;
        /// <summary>Cards that opened on a node no move op goes to, or again on a target already confirmed.</summary>
        internal int Stray => _stray;
        /// <summary>The node the first stray card opened on; -1 when there was none.</summary>
        internal int FirstStray => _firstStray;

        /// <summary>Starts counting for the move ops of <paramref name="plan"/> (nothing before the first call).</summary>
        internal void Begin(SweepPlan? plan)
        {
            int moves = 0;
            if (plan != null)
                for (int i = 0; i < plan.Stops.Count; i++)
                    if (plan.Stops[i].MovePath != null && plan.Stops[i].MovePath.Length > 1) moves++;
            _targets = new int[moves];
            _confirmed = new bool[moves];
            if (plan != null)
            {
                int k = 0;
                for (int i = 0; i < plan.Stops.Count; i++)
                    if (plan.Stops[i].MovePath != null && plan.Stops[i].MovePath.Length > 1) _targets[k++] = plan.Stops[i].Node;
            }
            _cards = 0;
            _stray = 0;
            _firstStray = -1;
            _wasShown = false;
        }

        /// <summary>
        /// One frame: whether the game's confirm-move card is <paramref name="shown"/> and where the cursor is. True on
        /// the frame a card opened; <paramref name="cardIndex"/> is then its number (1 first) and <paramref name="stray"/>
        /// says whether it is one the sweep had no reason to ask for.
        /// </summary>
        internal bool Observe(bool shown, int cursorNode, out int cardIndex, out bool stray)
        {
            cardIndex = 0;
            stray = false;
            bool opened = shown && !_wasShown;
            _wasShown = shown;
            if (!opened) return false;
            _cards++;
            cardIndex = _cards;
            int target = -1;
            for (int i = 0; i < _targets.Length; i++)
                if (_targets[i] == cursorNode) { target = i; break; }
            if (target >= 0 && !_confirmed[target]) _confirmed[target] = true;
            else
            {
                if (_stray == 0) _firstStray = cursorNode;
                _stray++;
                stray = true;
            }
            return true;
        }
    }
}