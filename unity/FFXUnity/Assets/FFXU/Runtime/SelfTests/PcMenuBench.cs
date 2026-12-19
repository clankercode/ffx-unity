using System.Globalization;
using System.IO;
using FFXU.Runtime.UI;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

namespace FFXU.Runtime
{
    /// <summary>
    /// <c>--selftest-pc-menu-bench --devsave=7</c>: the PC menu's performance gates on this machine's GPU. It waits for
    /// the field, pauses the game with no menu (the reference edge and window), opens the menu cold with Escape (a
    /// virtual keyboard through the real input path), idles, moves between pages and rows, closes, opens it warm,
    /// idles again and closes. Each phase logs one parseable line; the run exits 0 when every gate holds, else 1.
    /// </summary>
    [DefaultExecutionOrder(1000)]
    internal sealed class PcMenuBench : MonoBehaviour
    {
        private const int Settle = 120, SettleScaleFrames = 60, SettleReportFrames = 20, EdgeSettle = 30, PauseEdgeSamples = 5, Window = 300, Baseline = 60, AfterOpen = 30;
        private const double OpenGateMs = 1.0;
        /// <summary>
        /// Lane B123: the open gate for this run. 1 ms on test-box's GPU; <c>--pc-menu-gate-ms=N</c> sets another for runs on a
        /// noisier box (the release check runs hidden on local-box, where a quiet open's own share still varies by a few ms; the
        /// regression it is there to catch, a big layer moved at the first open, cost 14-33 ms there).
        /// </summary>
        private static readonly double GateMs = double.TryParse(GameSettings.Arg("pc-menu-gate-ms"), NumberStyles.Float,
            CultureInfo.InvariantCulture, out var gate) && gate > 0 ? gate : OpenGateMs;
        /// <summary>Lane B129: still draw gate (catches cold-still or post-scale RT reallocation regressions) and report longest-frame gate.</summary>
        private static readonly double StillGateMs = System.Math.Max(3.0, GateMs);
        private static readonly double ReportGateMs = System.Math.Max(15.0, GateMs * 3.0);
        private enum Step
        {
            WaitField, SettleEdge, PauseEdge, Reference, Settle, OpenCold, AfterOpenCold, IdleCold, NavigateHome,
            Navigate, Close1, Settle2, OpenWarm, AfterOpenWarm, IdleWarm, Close2, SettleScale, OpenScaled, CloseScaled,
            SettleReport, ReportOpen, ReportWait, DragOpen, DragSettle, Drag, DragRest, DragHoldSettle, DragHold, Done,
        }
        private Step _step;
        private readonly SelfTestProgress _stall = new("PcMenuBench");
        private int _frames, _pressFrame = -1, _nav, _edgeCount, _reportReadyFrame = -1;
        private double _start, _baseline, _open0, _panel0, _pauseEdge, _reportStartedAt;
        private float _restoreScale = 1f;
        private string _slow0;
        private readonly double[] _recent = new double[Baseline];
        private readonly double[] _sorted = new double[Baseline];
        private readonly double[] _edgeSamples = new double[PauseEdgeSamples];
        private readonly double[] _edgeFrame0 = new double[PauseEdgeSamples];
        private readonly double[] _edgeFrame1 = new double[PauseEdgeSamples];
        private readonly double[] _edgeBase = new double[PauseEdgeSamples];
        private readonly System.Collections.Generic.List<string> _failures = new System.Collections.Generic.List<string>();
        private int _recentCount;
        private Keyboard _keys;
        private bool _pass = true;
        // Made once: KeyboardState(params Key[]) allocates its array on every call.
        private KeyboardState _none, _escape, _down, _up, _right, _left, _enter, _warmKey;
        private PcMenuMeasurements.Window _w;
        // Lane B123: the open frames as RULES asks (frame time is work, not the gap): the main thread less its waits, the
        // render thread, the GPU; each the profiler's last finished frame, read in the frame after. Lane B140: the box's
        // hold on that frame is out of the main thread's figure too, as it is out of the frame times the bench gates
        // (PcMenuMeasurements.LastFrameMs).
        private ProfilerRecorder _main, _present, _fps, _render, _gpu;
        private double _work0, _render0, _gpu0, _openHold;
        private static double Ms(ProfilerRecorder r) => r.Valid && r.LastValue > 0 ? r.LastValue * 1e-6 : 0;
        private double WorkMs(PcMenuMeasurements m) => System.Math.Max(0, Ms(_main) - Ms(_present) - Ms(_fps) - m.LastHoldMs);

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (!GameSettings.Flag("selftest-pc-menu-bench") || GameHost.Instance == null) return;
            GameHost.Instance.gameObject.AddComponent<PcMenuBench>();
        }

        private void Start()
        {
            _start = Time.realtimeSinceStartupAsDouble;
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = -1;
            _none = new KeyboardState();
            _escape = new KeyboardState(Key.Escape);
            _down = new KeyboardState(Key.DownArrow);
            _up = new KeyboardState(Key.UpArrow);
            _right = new KeyboardState(Key.RightArrow);
            _left = new KeyboardState(Key.LeftArrow);
            _enter = new KeyboardState(Key.Enter);
            _warmKey = new KeyboardState(Key.F6);
            _main = ProfilerRecorder.StartNew(ProfilerCategory.Internal, "Main Thread");
            _present = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Gfx.WaitForPresentOnGfxThread");
            _fps = ProfilerRecorder.StartNew(ProfilerCategory.Internal, "WaitForTargetFPS");
            _render = ProfilerRecorder.StartNew(ProfilerCategory.Render, "CPU Render Thread Frame Time");
            _gpu = ProfilerRecorder.StartNew(ProfilerCategory.Render, "GPU Frame Time");
            Debug.Log($"ffx pc-menu bench: {SystemInfo.graphicsDeviceName} ({SystemInfo.graphicsDeviceType}), {Screen.width}x{Screen.height}");
        }

        private void LateUpdate()
        {
            if (_step == Step.Done) return;
            if (Time.realtimeSinceStartupAsDouble - _start > 240) { Finish(false, $"timed out in {_step}"); return; }
            var host = GameHost.Instance;
            var ui = Ui.Instance;
            var m = ui?.Pause?.Measurements;
            if (host == null || host.Error.Length != 0) { Finish(false, host?.Error ?? "no host"); return; }
            if (ui == null || m == null || host.View.Current is not { } s) return;
            // Frame time samples for the pre-open baseline (the last 60 whole frames before a press; skip unpause edge frames).
            if (_step is Step.Settle or Step.Settle2 or Step.SettleEdge or Step.SettleScale && m.LastFrameMs > 0
                && !(_step == Step.SettleEdge && _edgeCount > 0 && _frames < 2))
            {
                _recent[_recentCount % Baseline] = m.LastFrameMs; _recentCount++;
            }
            _frames++;
            if (_step == Step.WaitField)
            {
                if (_stall.Check(Time.realtimeSinceStartupAsDouble, (int)_step, 0, SelfTestProgress.BootStallSeconds, "the field, its models and the room map for the cold menu open"))
                { Finish(false, _stall.Message); return; }
            }
            else if (_stall.Check(Time.realtimeSinceStartupAsDouble, (int)_step, Time.frameCount, "the PC-menu benchmark to advance"))
            { Finish(false, _stall.Message); return; }
            switch (_step)
            {
                case Step.WaitField:
                    // lane B111: the rail's room map is a still of the room, which an automated run reads only when asked. Asked
                    // for now, and waited for (10 s at most): the cold open finds it in, as a player's first open does
                    if (RoomMap.MapView.Instance is { } map)
                    {
                        map.WantRoom();
                        if (_roomWantedAt == 0) _roomWantedAt = Time.realtimeSinceStartupAsDouble;
                        if (!map.RoomReady && Time.realtimeSinceStartupAsDouble - _roomWantedAt < 10) break;
                    }
                    if (s.World.Map == 70 && s.World.PlayerControl && ui.Pause.Warm && StateView3D.Instance is { Posed: { Models: > 0 } })
                    {
                        QualitySettings.vSyncCount = 0; Application.targetFrameRate = -1;
                        _restoreScale = ChangeLayout(ui);
                        _keys = _keys ?? AddKeyboard(); // added well before the press: adding a device is not the menu's cost
                        _recentCount = 0;
                        Next(Step.SettleEdge);
                    }
                    break;
                case Step.SettleEdge:
                    // Reference pause edges: the world paused the way the menu pauses it, with no menu. Taking the median of
                    // several edges keeps a one-off GC/OS spike from inflating pause_edge_ms and giving open_cold/open_warm a
                    // large negative phantom credit.
                    if (_frames < (_edgeCount == 0 ? Settle : EdgeSettle)) break;
                    _baseline = MedianRecent();
                    host.HoldPause(this, true);
                    _pressFrame = Time.frameCount;
                    Next(Step.PauseEdge);
                    break;
                case Step.PauseEdge:
                    if (Time.frameCount - _pressFrame == 1) _open0 = m.LastFrameMs;
                    if (Time.frameCount - _pressFrame < 2) break;
                    {
                        double frame1 = m.LastFrameMs, worst = System.Math.Max(_open0, frame1);
                        int k = _edgeCount++;
                        _edgeFrame0[k] = _open0; _edgeFrame1[k] = frame1; _edgeBase[k] = _baseline;
                        _edgeSamples[k] = System.Math.Max(0, worst - _baseline);
                        _open0 = 0;
                        if (_edgeCount < PauseEdgeSamples)
                        {
                            host.HoldPause(this, false);
                            Next(Step.SettleEdge);
                            break;
                        }
                        int mid = MedianIndex(_edgeSamples, PauseEdgeSamples);
                        _pauseEdge = _edgeSamples[mid];
                        double rawDelta = System.Math.Max(_edgeFrame0[mid], _edgeFrame1[mid]) - _edgeBase[mid];
                        Debug.Log(string.Format(CultureInfo.InvariantCulture,
                            "ffx pc-menu pause_edge: frame0_ms={0:F3} frame1_ms={1:F3} baseline_ms={2:F3} delta_ms={3:F3} samples={4} gate=reference",
                            _edgeFrame0[mid], _edgeFrame1[mid], _edgeBase[mid], rawDelta, PauseEdgeSamples));
                    }
                    // Then the reference window: the world held, the menu shut. It separates what the paused frame
                    // allocates anyway from what the open menu adds.
                    Next(Step.Reference);
                    break;
                case Step.Reference:
                    // One press of F6 (FFXU's quick save key, off in self-ending runs like this one; the game binds nothing to it) warms the new device's event path, as a keyboard
                    // in use already is; the first Escape then measures the menu, not the device's first event.
                    if (_frames == 2) InputSystem.QueueStateEvent(_keys, _warmKey);
                    if (_frames == 4) InputSystem.QueueStateEvent(_keys, _none);
                    // A player has pressed keys before their first Escape; the game is held here, so these do nothing.
                    if (_frames == 6) InputSystem.QueueStateEvent(_keys, _down);
                    if (_frames == 8) InputSystem.QueueStateEvent(_keys, _none);
                    if (_frames == 10) InputSystem.QueueStateEvent(_keys, _enter);
                    if (_frames == 12) InputSystem.QueueStateEvent(_keys, _none);
                    if (_frames == 60) { m.BeginWindow(); break; }
                    if (_frames < 60 + Window) break;
                    _reference = m.EndWindow("closed_paused");
                    Debug.Log(_reference.Format("closed_paused") + " gate=reference");
                    host.HoldPause(this, false);
                    _recentCount = 0;
                    Next(Step.Settle);
                    break;
                case Step.Settle:
                case Step.Settle2:
                    if (_frames < Settle) break;
                    m.LogSlowSystems(_step == Step.Settle ? "before_cold" : "before_warm");
                    _baseline = MedianRecent();
                    _keys = _keys ?? AddKeyboard();
                    InputSystem.QueueStateEvent(_keys, _escape);
                    _pressFrame = Time.frameCount;
                    Next(_step == Step.Settle ? Step.OpenCold : Step.OpenWarm);
                    break;
                case Step.OpenCold:
                case Step.OpenWarm:
                    // The press is read in this frame's Update; the frame after it is the first drawn with the menu.
                    if (!ui.Pause.Blocking)
                    {
                        if (Time.frameCount - _pressFrame > 2) { Finish(false, "Escape did not open the menu"); return; }
                        break;
                    }
                    // One frame after the open, LastFrameMs is the open frame itself (+0); one more, its first redraw (+1).
                    if (Time.frameCount - ui.Pause.OpenedAt == 1)
                    {
                        _open0 = m.LastFrameMs; _panel0 = m.LastPanelMs; _openHold = m.LastHoldMs;
                        _work0 = WorkMs(m); _render0 = Ms(_render); _gpu0 = Ms(_gpu);
                        // Kept, not logged: a log inside frame +1 would be counted in it.
                        _slow0 = m.SlowSystems(_step == Step.OpenCold ? "open_cold_frame0" : "open_warm_frame0");
                    }
                    if (Time.frameCount - ui.Pause.OpenedAt < 2) break;
                    if (_slow0 != null) Debug.Log(_slow0);
                    _slow0 = null;
                    m.LogSlowSystems(_step == Step.OpenCold ? "open_cold_frame1" : "open_warm_frame1");
                    InputSystem.QueueStateEvent(_keys, _none);
                    ReportOpen(_step == Step.OpenCold ? "open_cold" : "open_warm", ui, m);
                    m.BeginWindow();
                    Next(_step == Step.OpenCold ? Step.AfterOpenCold : Step.AfterOpenWarm);
                    break;
                case Step.AfterOpenCold:
                case Step.AfterOpenWarm:
                    // The open's own follow-up (the backdrop capture, B14's pre-menu save thumbnail readback): reported, not
                    // a steady state; the gated windows start after it.
                    if (_frames < AfterOpen) break;
                    string after = _step == Step.AfterOpenCold ? "after_open_cold" : "after_open_warm";
                    Debug.Log(m.EndWindow(after).Format(after) + " gate=reference");
                    m.BeginWindow();
                    Next(_step == Step.AfterOpenCold ? Step.IdleCold : Step.IdleWarm);
                    break;
                case Step.IdleCold:
                case Step.IdleWarm:
                    if (_frames < Window) break;
                    Gate(_step == Step.IdleCold ? "idle_cold" : "idle_warm", m.EndWindow(_step == Step.IdleCold ? "idle_cold" : "idle_warm"));
                    if (_step == Step.IdleCold) { m.BeginWindow(); Next(Step.NavigateHome); }
                    else { InputSystem.QueueStateEvent(_keys, _escape); Next(Step.Close2); }
                    break;
                case Step.NavigateHome:
                    // Up and down on Home only: the cursor moving, no page change.
                    if (_frames % 2 == 1) { InputSystem.QueueStateEvent(_keys, _none); break; }
                    InputSystem.QueueStateEvent(_keys, (_frames / 2) % 6 < 3 ? _down : _up);
                    if (_frames < Window) break;
                    InputSystem.QueueStateEvent(_keys, _none);
                    Gate("navigate_home", m.EndWindow("navigate_home"), Window / 2);
                    // Start the Settings cycle from Home's first row.
                    for (int i = 0; i < 8 && ui.Pause.Cursor != AboveSettings; i++) ui.Pause.HandleOpenInput(new PauseView.MenuKeys { Up = true });
                    m.BeginWindow();
                    Next(Step.Navigate);
                    break;
                case Step.Navigate:
                    // Every other frame a press, the frames between its release: Settings, categories, rows, back to Home.
                    if (_frames % 2 == 1) { InputSystem.QueueStateEvent(_keys, _none); break; }
                    // Each cycle starts on Home's first row, whatever row Back returned to (so Enter opens Settings).
                    if (_nav % 24 == 0)
                        for (int i = 0; i < 8 && ui.Pause.Cursor != AboveSettings; i++) ui.Pause.HandleOpenInput(new PauseView.MenuKeys { Up = true });
                    if (!ui.Pause.Blocking) { Finish(false, "the navigation cycle closed the menu"); return; }
                    InputSystem.QueueStateEvent(_keys, NavigationKey(_nav++));
                    if (_frames < Window) break;
                    InputSystem.QueueStateEvent(_keys, _none);
                    Gate("navigate_settings", m.EndWindow("navigate_settings"), Window / 2);
                    Next(Step.Close1);
                    break;
                case Step.Close1:
                case Step.Close2:
                case Step.CloseScaled:
                    if (ui.Pause.Blocking)
                    {
                        // Escape backs out page by page; press until the menu closes.
                        if (_frames % 2 == 0) InputSystem.QueueStateEvent(_keys, _escape);
                        else InputSystem.QueueStateEvent(_keys, _none);
                        if (_frames > 60) { Finish(false, "the menu did not close"); return; }
                        break;
                    }
                    InputSystem.QueueStateEvent(_keys, _none);
                    if (_step == Step.Close1)
                    {
                        _recentCount = 0;
                        Next(Step.Settle2);
                        break;
                    }
                    if (_step == Step.Close2)
                    {
                        // Lane B129: measure the first Esc open after a live UI-scale change (catches still/backdrop realloc regressions).
                        float nextScale = Mathf.Abs(_restoreScale - 1.25f) < 0.01f ? 1.0f : 1.25f;
                        ui.SetScale(nextScale);
                        Debug.Log(string.Format(CultureInfo.InvariantCulture, "ffx pc-menu bench: UI scale changed to {0:F2} for open_scaled", nextScale));
                        _recentCount = 0;
                        Next(Step.SettleScale);
                        break;
                    }
                    // CloseScaled -> restore UI scale and run short bug-report filing check.
                    ui.SetScale(_restoreScale);
                    Next(Step.SettleReport);
                    break;
                case Step.SettleScale:
                    if (_frames < SettleScaleFrames) break;
                    m.LogSlowSystems("before_scaled");
                    _baseline = MedianRecent();
                    _keys = _keys ?? AddKeyboard();
                    InputSystem.QueueStateEvent(_keys, _escape);
                    _pressFrame = Time.frameCount;
                    Next(Step.OpenScaled);
                    break;
                case Step.OpenScaled:
                    if (!ui.Pause.Blocking)
                    {
                        if (Time.frameCount - _pressFrame > 2) { Finish(false, "Escape did not open the menu (open_scaled)"); return; }
                        break;
                    }
                    if (Time.frameCount - ui.Pause.OpenedAt == 1)
                    {
                        _open0 = m.LastFrameMs; _panel0 = m.LastPanelMs; _openHold = m.LastHoldMs;
                        _work0 = WorkMs(m); _render0 = Ms(_render); _gpu0 = Ms(_gpu);
                        _slow0 = m.SlowSystems("open_scaled_frame0");
                    }
                    if (Time.frameCount - ui.Pause.OpenedAt < 2) break;
                    if (_slow0 != null) Debug.Log(_slow0);
                    _slow0 = null;
                    m.LogSlowSystems("open_scaled_frame1");
                    InputSystem.QueueStateEvent(_keys, _none);
                    ReportOpen("open_scaled", ui, m);
                    Next(Step.CloseScaled);
                    break;
                case Step.SettleReport:
                    if (_frames < SettleReportFrames) break;
                    if (BugReports.Instance is not { } reports || host.Game == null || !reports.StartBenchReport(host, host.Game))
                    {
                        Finish(false, "bug report could not start");
                        return;
                    }
                    _reportStartedAt = Time.realtimeSinceStartupAsDouble;
                    _reportReadyFrame = -1;
                    Next(Step.ReportOpen);
                    break;
                case Step.ReportOpen:
                    if (BugReports.Instance is not { } openReports) { Finish(false, "bug reports missing"); return; }
                    if (Time.realtimeSinceStartupAsDouble - _reportStartedAt > 10) { Finish(false, "bug report map did not settle"); return; }
                    if (!openReports.BenchMapReady) break;
                    if (_reportReadyFrame < 0) { _reportReadyFrame = Time.frameCount; break; }
                    if (Time.frameCount <= _reportReadyFrame) break; // wait 1 frame after deferred readback request
                    openReports.SubmitBenchReport("pc-menu-bench report check");
                    Next(Step.ReportWait);
                    break;
                case Step.ReportWait:
                    if (BugReports.Instance is not { } waitReports) { Finish(false, "bug reports missing"); return; }
                    if (waitReports.Busy)
                    {
                        if (Time.realtimeSinceStartupAsDouble - _reportStartedAt > 20) { Finish(false, "bug report timed out"); return; }
                        break;
                    }
                    ReportBugReport(waitReports);
                    // lane B280: a drag on the Interface scale slider, measured (reported, not gated)
                    InputSystem.QueueStateEvent(_keys, _escape);
                    Next(Step.DragOpen);
                    break;
                case Step.DragOpen:
                    // Settings › Interface, a press held on the scale slider (as the mouse's left button)
                    if (_frames == 1) InputSystem.QueueStateEvent(_keys, _none);
                    if (!ui.Pause.Blocking)
                    {
                        if (_frames > 30) { Finish(false, "the menu did not open for the drag"); return; }
                        break;
                    }
                    if (_frames == 2) ui.Pause.SelectHome(PauseView.HomeRow.Settings);
                    if (_frames == 6) ui.Pause.SetCategoryForTest(OptionsPanel.InterfacePage);
                    if (_frames < 30) break;
                    if (ui.Pause.Options is not { ScaleRowForTest: { } dragRow } dragOptions)
                    {
                        Finish(false, "no Interface scale row");
                        return;
                    }
                    _dragRow = dragRow;
                    // the drag's stops must not reach the player's settings.json: saving is held and the setting put
                    // back
                    _dragOptions = dragOptions; dragOptions.SuppressSaveForTest = true;
                    _dragSaved = UserSettings.Current.UiScale;
                    _dragFrom = InterfaceScale.ToPosition(_dragSaved);
                    FillDragStops();
                    _dragRow.PressForTest(); _dragRow.HoldForTest = true;
                    Next(Step.DragSettle);
                    break;
                case Step.DragSettle:
                    if (_frames < SettleScaleFrames) break;
                    m.BeginWindow();
                    Next(Step.Drag);
                    break;
                case Step.Drag:
                    // Held and moved to a new stop every frame, floor to top and back (the fastest drag): the knob and
                    // the value follow; the UI's size waits for the release (lane B395). The frame before is sampled each frame.
                    if (_frames > 1) SampleDrag(m);
                    if (_frames <= _dragStopCount * 2)
                    {
                        int k = _frames <= _dragStopCount ? _frames - 1 : _dragStopCount * 2 - _frames;
                        _dragRow.Dragged(_dragStops[k]);
                        break;
                    }
                    ReportDrag("drag_each_frame", m.EndWindow("drag_each_frame"));
                    m.BeginWindow();
                    Next(Step.DragRest);
                    break;
                case Step.DragRest:
                    // Held and resting on a stop: the UI does not take it (lane B395). The window still times the rest.
                    if (_frames > 1) SampleDrag(m);
                    if (_frames <= DragRests * DragRestFrames)
                    {
                        int r = (_frames - 1) / DragRestFrames;
                        int stop = (r + 1) * (_dragStopCount - 1) / (DragRests + 1);
                        if ((_frames - 1) % DragRestFrames == 0) _dragRow.Dragged(_dragStops[stop]);
                        break;
                    }
                    ReportDrag("drag_rest", m.EndWindow("drag_rest"));
                    _dragRow.Dragged(_dragFrom); // back to the setting the bench started at; applied on the later release
                    Next(Step.DragHoldSettle);
                    break;
                case Step.DragHoldSettle:
                    if (_frames < SettleScaleFrames) break;
                    m.BeginWindow();
                    Next(Step.DragHold);
                    break;
                case Step.DragHold:
                    // Held within one stop: the pointer moves a little each frame, the size stays
                    if (_frames > 1) SampleDrag(m);
                    if (_frames <= Window / 2)
                    {
                        _dragRow.Dragged(_dragFrom + ((_frames & 1) == 0 ? 1e-4f : 0f));
                        break;
                    }
                    ReportDrag("drag_hold", m.EndWindow("drag_hold"));
                    _dragRow.Release();
                    UserSettings.Current.UiScale = _dragSaved; // the drag's stops never stay in the player's settings
                    _dragOptions.SuppressSaveForTest = false;
                    ui.SetScale(_restoreScale);
                    Finish(_pass, _pass ? "gates" : string.Join("; ", _failures));
                    break;
            }
        }

        // ---- lane B280: the Interface scale drag ----
        private const int MaxDragStops = 200, DragRests = 4, DragRestFrames = 90;
        private const int DragSamples = MaxDragStops * 2 + Window;
        private PcMenuScaleRow _dragRow;
        private OptionsPanel _dragOptions;
        private float _dragFrom, _dragSaved;
        // the slider positions of the window's stops, floor to top (InterfaceScale.Step), so each frame is a new stop
        private readonly float[] _dragStops = new float[MaxDragStops];
        private int _dragStopCount;
        private readonly double[] _dragWork = new double[DragSamples], _dragRender = new double[DragSamples],
            _dragGpu = new double[DragSamples];
        private int _dragSamples;

        private void FillDragStops()
        {
            float floor = InterfaceScale.Shown(InterfaceScale.Min), at = floor; // the window's floor (0 reads as 100%)
            _dragStopCount = 0;
            while (_dragStopCount < MaxDragStops)
            {
                _dragStops[_dragStopCount++] = InterfaceScale.ToPosition(at);
                float next = InterfaceScale.Step(at, 1);
                if (!(next > at + 1e-4f)) break;
                at = next;
            }
            Debug.Log(string.Format(CultureInfo.InvariantCulture, "ffx pc-menu drag: {0} stops, {1} to {2}",
                _dragStopCount, InterfaceScale.Percent(floor), InterfaceScale.Percent(at)));
        }

        private void SampleDrag(PcMenuMeasurements m)
        {
            if (_dragSamples >= _dragWork.Length) return;
            _dragWork[_dragSamples] = WorkMs(m);
            _dragRender[_dragSamples] = Ms(_render);
            _dragGpu[_dragSamples] = Ms(_gpu);
            _dragSamples++;
        }

        /// <summary>One line per drag window: main-thread work, render thread and GPU, mean / p95 / p99 / max, and the
        /// window's heap growth and collections.</summary>
        private void ReportDrag(string name, PcMenuMeasurements.Window w)
        {
            var c = CultureInfo.InvariantCulture;
            Debug.Log(w.Format(name));
            Debug.Log(string.Format(c,
                "ffx pc-menu {0}: samples={1} work_ms {2} render_ms {3} gpu_ms {4} heap_growth_B={5} gc={6}",
                name, _dragSamples, Stats(_dragWork, _dragSamples), Stats(_dragRender, _dragSamples),
                Stats(_dragGpu, _dragSamples),
                w.HeapGrowth, w.Collections));
            _dragSamples = 0;
        }

        private static string Stats(double[] v, int n)
        {
            if (n == 0) return "none";
            var a = new double[n];
            System.Array.Copy(v, a, n);
            System.Array.Sort(a);
            double sum = 0;
            for (int i = 0; i < n; i++) sum += a[i];
            return string.Format(CultureInfo.InvariantCulture, "mean={0:F3} p95={1:F3} p99={2:F3} max={3:F3}",
                sum / n, a[(int)(0.95 * (n - 1))], a[(int)(0.99 * (n - 1))], a[n - 1]);
        }

        /// <summary>The Home row above Settings (lane B14 put Saves between Resume and Settings): one Down from it is Settings.</summary>
        private const int AboveSettings = (int)PauseView.HomeRow.Settings - 1;

        private KeyboardState NavigationKey(int n)
        {
            // A cycle through Home → Settings, the categories, into the rows and along them, then back to Home.
            switch (n % 24)
            {
                case 0: return _down;            // Home: Settings
                case 1: return _enter;           // open Settings
                case 2: case 3: case 4: case 5: return _down; // categories
                case 6: return _right;           // into the rows
                case 7: case 8: return _down;    // rows
                case 9: case 10: return _down;   // rows (moves only: changing a value is an edit, not navigation)
                case 11: return _up;
                case 12: return _escape;         // out of the rows
                case 13: case 14: return _up;    // categories
                case 15: return _right;
                case 16: return _down;
                case 17: return _escape;
                case 18: return _escape;         // back to Home
                case 19: case 20: return _down;  // Home rows (net zero; each cycle also starts from Home's first row)
                case 21: return _up;
                case 22: return _up;
                default: return _none;           // a rest frame
            }
        }

        private void ReportOpen(string name, Ui ui, PcMenuMeasurements m)
        {
            // Frame +0 is the open frame (the press read, the tree shown); frame +1 its first full repaint. Both count.
            // The gate is the menu's own share: the open's rise over the baseline less the rise the same pause makes
            // with no menu (pause_edge: the world and effects views settling on a held game).
            double frame1 = m.LastFrameMs, panel1 = m.LastPanelMs, hold = System.Math.Max(_openHold, m.LastHoldMs);
            // Lane B111: the rail's room map is drawn once, in frame +1. It is the rail's cost, not the menu's own: the gate
            // leaves it out of frame +1 and the line reports it (still_ms).
            // Lane B140: the box's hold during the still's draw is out of the still (still_raw_ms is the still as the clock saw
            // it), as the holds on the two frames are out of them: frame +1 here is already without its hold.
            double stillRaw = ui.Pause.InfoDrawMs, still = System.Math.Max(0, stillRaw - ui.Pause.InfoDrawHoldMs);
            double frame1Without = System.Math.Max(0, frame1 - still);
            double worst = System.Math.Max(_open0, frame1Without), delta = worst - _baseline, menu = delta - _pauseEdge;
            var c = CultureInfo.InvariantCulture;
            bool menuOk = _open0 > 0 && menu <= GateMs;
            bool stillOk = still <= StillGateMs;
            bool ok = menuOk && stillOk;
            _pass &= ok;
            if (!menuOk) _failures.Add(string.Format(c, "{0} menu_ms={1:F2}>{2:F1}", name, menu, GateMs));
            if (!stillOk) _failures.Add(string.Format(c, "{0} still_ms={1:F2}>{2:F1}", name, still, StillGateMs));
            // lane B140: box_hold_ms is what the box took from the two frames (taken out before they were measured, and named here)
            Debug.Log(string.Format(c, "ffx pc-menu {0}: frame0_ms={1:F3} frame1_ms={2:F3} baseline_ms={3:F3} delta_ms={4:F3} pause_edge_ms={5:F3} menu_ms={6:F3} panel0_ms={7:F3} panel1_ms={8:F3} open_call_ms={9:F3} first_tick_ms={10:F3} still_ms={11:F3} box_hold_ms={12:F3} gate={13} still_raw_ms={14:F3}",
                name, _open0, frame1, _baseline, delta, _pauseEdge, menu, _panel0, panel1, ui.Pause.OpenCallMs, ui.Pause.FirstTickMs, still, hold, ok ? "pass" : "fail", stillRaw));
            // lane B123: the same two frames as the profiler counts them (main thread less its waits, render thread, GPU)
            var map = ui.Pause.InfoMap;
            Debug.Log(string.Format(c, "ffx pc-menu {0}_threads: work0_ms={1:F3} work1_ms={2:F3} render0_ms={3:F3} render1_ms={4:F3} gpu0_ms={5:F3} gpu1_ms={6:F3} still={7}x{8}",
                name, _work0, WorkMs(m), _render0, Ms(_render), _gpu0, Ms(_gpu), map != null ? map.width : 0, map != null ? map.height : 0));
            _open0 = _panel0 = 0;
        }

        private void ReportBugReport(BugReports reports)
        {
            var r = reports.LastCosts;
            var c = CultureInfo.InvariantCulture;
            bool hasFiles = reports.LastError.Length == 0 && reports.LastFolder.Length > 0
                && File.Exists(Path.Combine(reports.LastFolder, BugReportFiles.MapFile))
                && File.Exists(Path.Combine(reports.LastFolder, BugReportFiles.ScreenshotFile));
            double longest = System.Math.Max(r.Longest, r.Done);
            bool timeOk = r.Frames > 0 && longest <= ReportGateMs;
            bool ok = hasFiles && timeOk;
            _pass &= ok;
            if (!hasFiles) _failures.Add("bug_report files missing" + (reports.LastError.Length > 0 ? ": " + reports.LastError : ""));
            if (!timeOk) _failures.Add(string.Format(c, "bug_report longest_ms={0:F2}>{1:F1}", longest, ReportGateMs));
            string heavy = r.Heavy.Length > 0 ? $" heavy=[{r.Heavy}] stages=[{r.Stages}]" : "";
            // lane B140: longest_ms is the report's own work (the box's hold on a frame, if any, is taken out and named);
            // raw_longest_ms is the profiler's figure as it was counted, for the record. Lane B567: the own work is the main
            // thread's CPU time in a frame where its clock is read (Linux), which leaves out a busy box's stalls and its waits
            // for workers; the "bug_report frames" line after this one says of the gated frame what it waited for
            Debug.Log(string.Format(c,
                "ffx pc-menu bug_report: longest_ms={0:F3} mean_ms={1:F3} p95_ms={2:F3} p99_ms={3:F3} key_ms={4:F2} box_ms={5:F2} submit_ms={6:F2} dump_ms={7:F2} map_ms={8:F3} render_mean_ms={9:F3} render_p95_ms={10:F3} render_p99_ms={11:F3} gpu_mean_ms={12:F3} gpu_p95_ms={13:F3} gpu_p99_ms={14:F3} wall_ms={15:F0} box_hold_ms={16:F3} raw_longest_ms={17:F3}{18} gate={19}",
                longest, r.Mean, r.P95, r.P99, r.KeyFrame, r.Box, r.Submit, r.Dump, reports.LastStillMs, r.RenderMean, r.RenderP95, r.RenderP99, r.GpuMean, r.GpuP95, r.GpuP99, r.Wall, r.Held, r.RawLongest, heavy, ok ? "pass" : "fail"));
            // lane B567: what the frame the gate read and the key's frame were made of, and the frame with the most time to
            // it by the clock when that is another frame (what it waited for), with or without the trace (the release check
            // runs without it)
            if (r.LongestFrame.Length > 0 || r.KeyFrameMadeOf.Length > 0 || r.LongestByTheClock.Length > 0)
                Debug.Log("ffx pc-menu bug_report frames: " + r.LongestFrame + "; " + r.KeyFrameMadeOf
                    + (r.LongestByTheClock.Length == 0 ? "" : "; " + r.LongestByTheClock));
        }


        /// <summary>
        /// The menu's own share, against the closed_paused reference (the world paused the same way, menu shut):
        /// steady windows may not grow the heap more than the reference did (one 4 KB heap block of slack: Boehm grows
        /// the heap a block at a time), and the UI Toolkit panel phase must average under 0.3 ms. Navigation windows
        /// are reported with their allocation per key press and not gated (the lead's ruling: navigation may allocate
        /// on input). No collection may run in any window.
        /// </summary>
        private void Gate(string name, PcMenuMeasurements.Window w, int presses = 0)
        {
            long menu = w.HeapGrowth - Mathf.Max(0, (int)_reference.HeapGrowth);
            var c = CultureInfo.InvariantCulture;
            string verdict;
            if (presses > 0)
            {
                bool ok = w.Collections == 0 && w.Frames >= Window - 2;
                _pass &= ok;
                if (!ok) _failures.Add(string.Format(c, "{0} gc={1} frames={2}", name, w.Collections, w.Frames));
                verdict = string.Format(c, " menu_B={0} presses={1} B_per_press={2:F0} gate={3}", menu, presses,
                    presses == 0 ? 0 : (double)w.HeapGrowth / presses, ok ? "reported" : "fail");
            }
            else
            {
                bool ok = menu <= MenuSlack && w.Collections == 0 && w.Frames >= Window - 2 && w.UiMeanMs < UiGateMs;
                _pass &= ok;
                if (!ok) _failures.Add(string.Format(c, "{0} menu_B={1} gc={2} ui_ms={3:F3}", name, menu, w.Collections, w.UiMeanMs));
                verdict = string.Format(c, " menu_B={0} ref_B={1} gate={2}", menu, _reference.HeapGrowth, ok ? "pass" : "fail");
            }
            Debug.Log(w.Format(name) + verdict);
        }
        private const long MenuSlack = 4096;
        private const double UiGateMs = 0.3;
        private PcMenuMeasurements.Window _reference;
        private double _roomWantedAt;

        private double MedianRecent()
        {
            int n = Mathf.Min(_recentCount, Baseline);
            if (n == 0) return 0;
            System.Array.Copy(_recent, _sorted, n);
            System.Array.Sort(_sorted, 0, n);
            return (n & 1) == 1 ? _sorted[n / 2] : 0.5 * (_sorted[n / 2 - 1] + _sorted[n / 2]);
        }

        private static int MedianIndex(double[] values, int count)
        {
            // Small fixed count (5): simple selection of the median index without allocating.
            int half = count / 2;
            for (int i = 0; i < count; i++)
            {
                int less = 0, equalBefore = 0;
                for (int j = 0; j < count; j++)
                {
                    if (values[j] < values[i]) less++;
                    else if (values[j] == values[i] && j < i) equalBefore++;
                }
                if (less + equalBefore == half) return i;
            }
            return 0;
        }

        private Keyboard AddKeyboard()
        {
            var keyboard = InputSystem.AddDevice<Keyboard>("PC menu bench keyboard");
            keyboard.MakeCurrent();
            return keyboard;
        }

        private void Next(Step step) { _step = step; _frames = 0; }

        /// <summary>
        /// Lane B123: <c>--pc-menu-ui-scale=S</c> and <c>--pc-menu-window=WxH</c> change the UI scale or the window after the
        /// menu's boot warm-up and before the reference edge (a few seconds before the cold open): the cold open is then the
        /// first open after such a change, which must pass too.
        /// </summary>
        private static float ChangeLayout(Ui ui)
        {
            var c = CultureInfo.InvariantCulture;
            float applied = UserSettings.Current.UiScale; // lane B273: the Interface scale setting, not a panel scale
            if (float.TryParse(GameSettings.Arg("pc-menu-ui-scale"), NumberStyles.Float, c, out float scale) && scale > 0)
            {
                ui.SetScale(scale);
                applied = scale;
                Debug.Log(string.Format(c, "ffx pc-menu bench: UI scale set to {0:F2} before the cold open", scale));
            }
            string window = GameSettings.Arg("pc-menu-window") ?? "";
            int x = window.IndexOf('x');
            if (x > 0 && int.TryParse(window.Substring(0, x), out int w) && int.TryParse(window.Substring(x + 1), out int h) && w > 0 && h > 0)
            {
                Screen.SetResolution(w, h, FullScreenMode.Windowed);
                Debug.Log($"ffx pc-menu bench: window set to {w}x{h} before the cold open (was {Screen.width}x{Screen.height})");
            }
            return applied;
        }

        private void OnDestroy() { _main.Dispose(); _present.Dispose(); _fps.Dispose(); _render.Dispose(); _gpu.Dispose(); }

        private void Finish(bool pass, string why)
        {
            _step = Step.Done;
            if (_keys != null) { InputSystem.QueueStateEvent(_keys, _none); InputSystem.RemoveDevice(_keys); _keys = null; }
            Debug.Log($"ffx pc-menu bench: {(pass ? "PASS" : "FAIL")} ({why})");
            // lane B123: the line every self-check ends with, which tools/release.sh's checks read
            Debug.Log($"ffx selftest: {(pass ? "PASS" : "FAIL")} (pc-menu-bench: {why})");
            SelfTestExit.Quit(pass ? 0 : 1);
        }
    }
}
