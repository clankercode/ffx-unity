using System.Globalization;
using FFXU.Runtime.UI;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

namespace FFXU.Runtime
{
    /// <summary>
    /// <c>--selftest-pc-menu-bench --devsave=7</c>: the PC menu's performance gates on this machine's GPU. It waits for
    /// the field, opens the menu cold with Escape (a virtual keyboard through the real input path), idles, moves
    /// between pages and rows, closes, opens it warm, idles again and closes. Each phase logs one parseable line;
    /// the run exits 0 when every gate holds, else 1.
    /// </summary>
    [DefaultExecutionOrder(1000)]
    internal sealed class PcMenuBench : MonoBehaviour
    {
        private const int Settle = 120, Window = 300, Baseline = 60, AfterOpen = 30;
        private const double OpenGateMs = 1.0;
        private enum Step { WaitField, Reference, Settle, OpenCold, AfterOpenCold, IdleCold, NavigateHome, Navigate, Close1, Settle2, OpenWarm, AfterOpenWarm, IdleWarm, Close2, Done }
        private Step _step;
        private int _frames, _pressFrame = -1, _nav;
        private double _start, _baseline, _open0, _panel0;
        private readonly double[] _recent = new double[Baseline];
        private int _recentCount;
        private Keyboard _keys;
        private bool _pass = true;
        // Made once: KeyboardState(params Key[]) allocates its array on every call.
        private KeyboardState _none, _escape, _down, _up, _right, _left, _enter, _warmKey;
        private PcMenuMeasurements.Window _w;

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
            // Frame time samples for the pre-open baseline (the last 60 whole frames before a press).
            if (_step is Step.Settle or Step.Settle2 && m.LastFrameMs > 0)
            {
                _recent[_recentCount % Baseline] = m.LastFrameMs; _recentCount++;
            }
            _frames++;
            switch (_step)
            {
                case Step.WaitField:
                    if (s.World.Map == 70 && s.World.PlayerControl && ui.Pause.Warm && StateView3D.Instance is { Posed: { Models: > 0 } })
                    {
                        QualitySettings.vSyncCount = 0; Application.targetFrameRate = -1;
                        _keys = _keys ?? AddKeyboard(); // added well before the press: adding a device is not the menu's cost
                        // A reference first: the world paused the way the menu pauses it, with the menu shut. Not gated;
                        // it separates what the paused frame allocates anyway from what the open menu adds.
                        host.HoldPause(this, true);
                        Next(Step.Reference);
                    }
                    break;
                case Step.Reference:
                    // One press of a key neither FFXU nor the game binds (F6, DIK 0x40) warms the new device's event path, as a keyboard
                    // in use already is; the first Escape then measures the menu, not the device's first event.
                    if (_frames == 2) InputSystem.QueueStateEvent(_keys, _warmKey);
                    if (_frames == 4) InputSystem.QueueStateEvent(_keys, _none);
                    if (_frames == 60) { m.BeginWindow(); break; }
                    if (_frames < 60 + Window) break;
                    Debug.Log(m.EndWindow("closed_paused").Format("closed_paused") + " gate=reference");
                    host.HoldPause(this, false);
                    Next(Step.Settle);
                    break;
                case Step.Settle:
                case Step.Settle2:
                    if (_frames < Settle) break;
                    m.LogSlowSystems(_step == Step.Settle ? "before_cold" : "before_warm");
                    _baseline = Mean();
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
                        _open0 = m.LastFrameMs; _panel0 = m.LastPanelMs;
                        m.LogSlowSystems(_step == Step.OpenCold ? "open_cold_frame0" : "open_warm_frame0");
                    }
                    if (Time.frameCount - ui.Pause.OpenedAt < 2) break;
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
                    Gate("navigate_home", m.EndWindow("navigate_home"));
                    // Start the Settings cycle from Home's first row.
                    for (int i = 0; i < 8 && ui.Pause.Cursor != 0; i++) ui.Pause.HandleOpenInput(new PauseView.MenuKeys { Up = true });
                    m.BeginWindow();
                    Next(Step.Navigate);
                    break;
                case Step.Navigate:
                    // Every other frame a press, the frames between its release: Settings, categories, rows, back to Home.
                    if (_frames % 2 == 1) { InputSystem.QueueStateEvent(_keys, _none); break; }
                    // Each cycle starts on Home's first row, whatever row Back returned to (so Enter opens Settings).
                    if (_nav % 24 == 0)
                        for (int i = 0; i < 8 && ui.Pause.Cursor != 0; i++) ui.Pause.HandleOpenInput(new PauseView.MenuKeys { Up = true });
                    if (!ui.Pause.Blocking) { Finish(false, "the navigation cycle closed the menu"); return; }
                    InputSystem.QueueStateEvent(_keys, NavigationKey(_nav++));
                    if (_frames < Window) break;
                    InputSystem.QueueStateEvent(_keys, _none);
                    Gate("navigate_settings", m.EndWindow("navigate_settings"));
                    Next(Step.Close1);
                    break;
                case Step.Close1:
                case Step.Close2:
                    if (ui.Pause.Blocking)
                    {
                        // Escape backs out page by page; press until the menu closes.
                        if (_frames % 2 == 0) InputSystem.QueueStateEvent(_keys, _escape);
                        else InputSystem.QueueStateEvent(_keys, _none);
                        if (_frames > 60) { Finish(false, "the menu did not close"); return; }
                        break;
                    }
                    InputSystem.QueueStateEvent(_keys, _none);
                    if (_step == Step.Close2) { Finish(_pass, "gates"); return; }
                    _recentCount = 0;
                    Next(Step.Settle2);
                    break;
            }
        }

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
            double frame1 = m.LastFrameMs, panel1 = m.LastPanelMs;
            double worst = System.Math.Max(_open0, frame1);
            var c = CultureInfo.InvariantCulture;
            bool ok = _open0 > 0 && worst - _baseline <= OpenGateMs;
            _pass &= ok;
            Debug.Log(string.Format(c, "ffx pc-menu {0}: frame0_ms={1:F3} frame1_ms={2:F3} baseline_ms={3:F3} delta_ms={4:F3} panel0_ms={5:F3} panel1_ms={6:F3} gate={7}",
                name, _open0, frame1, _baseline, worst - _baseline, _panel0, panel1, ok ? "pass" : "fail"));
            _open0 = _panel0 = 0;
        }

        private void Gate(string name, PcMenuMeasurements.Window w)
        {
            bool ok = w.HeapGrowth <= 0 && w.Collections == 0 && w.Frames >= Window - 2 && (w.Allocated <= 0);
            _pass &= ok;
            Debug.Log(w.Format(name) + (ok ? " gate=pass" : " gate=fail"));
        }

        private double Mean()
        {
            int n = Mathf.Min(_recentCount, Baseline);
            if (n == 0) return 0;
            double sum = 0;
            for (int i = 0; i < n; i++) sum += _recent[i];
            return sum / n;
        }

        private Keyboard AddKeyboard()
        {
            var keyboard = InputSystem.AddDevice<Keyboard>("PC menu bench keyboard");
            keyboard.MakeCurrent();
            return keyboard;
        }

        private void Next(Step step) { _step = step; _frames = 0; }

        private void Finish(bool pass, string why)
        {
            _step = Step.Done;
            if (_keys != null) { InputSystem.QueueStateEvent(_keys, _none); InputSystem.RemoveDevice(_keys); _keys = null; }
            Debug.Log($"ffx pc-menu bench: {(pass ? "PASS" : "FAIL")} ({why})");
            Application.Quit(pass ? 0 : 1);
        }
    }
}
