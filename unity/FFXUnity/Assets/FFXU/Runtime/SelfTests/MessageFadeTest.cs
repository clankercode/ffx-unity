// FFXU (lane B29, message-text): the game's message windows opening and closing, captured at 60 fps.
#nullable enable
using System.Collections;
using System.Globalization;
using System.IO;
using FFXU.Runtime.UI;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UIElements;

namespace FFXU.Runtime.SelfTests
{
    /// <summary>
    /// <c>--selftest-message-fade --language=en --assume-focus [--fade-clip=DIR] [--message-cost]</c>: from the title,
    /// New Game, then the
    /// new-game choices (the sphere grid's and those after it): each opens, is confirmed and closes; it ends when no
    /// choice has followed for 3 s. Every frame (a 60 fps cap) logs each message window's game state and the opacity
    /// FFXU drew it at (<c>DIR/frames.csv</c>), and with <c>--fade-clip</c> is kept as a JPEG. It fails when a step stops for 5 s, and when a window's opacity jumped
    /// by more than <see cref="MaxStep"/> between two frames while the game opened or closed it.
    /// </summary>
    internal sealed class MessageFadeTest : MonoBehaviour
    {
        private const int FrameRate = 60, Frames = 900;
        /// <summary>The most a window's opacity may change in one 60 fps frame while it opens or closes.</summary>
        internal const float MaxStep = 0.34f;
        private enum Phase { Title, Choices, Done }
        private Phase _phase = Phase.Title;
        private double _nextPress, _openSince = -1;
        private bool _pressed;
        private int _confirms, _frame, _pending, _jumps, _windows;
        private uint _lastUpdate;
        private int _progressVersion;
        private readonly SelfTestProgress _stall = new("MessageFade");
        private float _worstStep;
        private string _worst = "";
        private readonly float[] _last = { -1, -1, -1, -1, -1, -1, -1, -1 };
        private string? _dir;
        private bool _pictures;
        private StreamWriter? _csv;
        private readonly System.Collections.Generic.List<long> _costs = new(4096), _renders = new(4096), _ticks = new(4096);

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (GameSettings.Flag("selftest-message-fade")) new GameObject("Message fade check").AddComponent<MessageFadeTest>();
        }

        private void Start()
        {
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = FrameRate;
            string? clip = GameSettings.Arg("fade-clip");
            _pictures = clip != null;
            _dir = Path.GetFullPath(clip == null ? Path.Combine(Paths.Data, "message-fade")
                : Path.IsPathRooted(clip) ? clip : Path.Combine(Paths.Data, clip));
            Directory.CreateDirectory(_dir);
            _csv = new StreamWriter(Path.Combine(_dir, "frames.csv")) { AutoFlush = true };
            _csv.WriteLine($"# rows from the top: {!SystemInfo.graphicsUVStartsAtTop}; {SystemInfo.graphicsDeviceType}");
            _csv.WriteLine("frame,real_time_s,update,phase,window,state,opacity,openness");
            // --message-cost: the message view's own time each frame a game window is up (Ui.MessageCost)
            if (GameSettings.Flag("message-cost")) Ui.MessageCost = (render, tick, windows) => { if (windows > 0 && _pressed) { _costs.Add(render + tick); _renders.Add(render); _ticks.Add(tick); } };
            StartCoroutine(Capture());
        }

        private void Progress() => _progressVersion++;

        private void LateUpdate()
        {
            if (_phase == Phase.Done) return;
            double now = Time.realtimeSinceStartupAsDouble;
            if (GameHost.Instance is not { Started: true, Game: { } } host || Ui.Instance is not { } ui) return;
            if (host.View.Current is not { } s) return;
            if (_stall.Check(now, (int)_phase, _progressVersion, "the message-fade step to make progress"))
            { Finish(false, _stall.Message); return; }
            var choice = s.Messages.Find(m => m.Window == 1 && m.Choice >= 0 && m.Text.Length > 0);
            switch (_phase)
            {
                case Phase.Title:
                    if (choice != null) { Progress(); _phase = Phase.Choices; Debug.Log("ffx: message-fade: the sphere grid's choice is opening"); return; }
                    if (ui.Messages.TitleChoices.Cursor < 0 || s.World.Fading)
                    {
                        // the title on its way in, or New Game taken and the choice not up yet: the game still runs
                        if (s.Update != _lastUpdate) { _lastUpdate = s.Update; Progress(); }
                        return;
                    }
                    Progress();
                    if (now < _nextPress || StateView3D.Instance?.MapLevel != s.World.Level) return;
                    if (!PressRow(ui.Messages.TitleChoices, 0)) return;
                    _nextPress = now + 1.5;
                    _pressed = true;
                    Debug.Log("ffx: message-fade: New Game");
                    return;
                case Phase.Choices:
                    if (choice == null || choice.State != 2)
                    {
                        // between the windows (one closing, the next opening) the game runs on: its updates are the
                        // progress; with no choice for 3 s after the last confirm the new game has begun
                        if (s.Update != _lastUpdate) { _lastUpdate = s.Update; Progress(); }
                        _openSince = -1;
                        if (_windows > 0 && choice == null && now - _nextPress > 3) Finish(_jumps == 0,
                            _jumps == 0 ? $"{_windows} choice window(s) opened and closed; largest opacity step {_worstStep:F2} ({_worst})"
                                : $"{_jumps} frames jumped more than {MaxStep:F2} (largest {_worstStep:F2}: {_worst})");
                        return;
                    }
                    Progress();
                    if (_openSince < 0) { _openSince = now; _confirms = 0; }
                    // held open a second, so the clip shows it at rest, then confirmed the way a player does (again
                    // after 1.5 s if the game took no tap)
                    if (now - _openSince < 1 || now < _nextPress) return;
                    if (_confirms >= 4) { Finish(false, $"choice window {_windows + 1} took no confirm"); return; }
                    if (_confirms == 0 && _windows >= 6) { Finish(false, "more than 6 choice windows"); return; }
                    if (!SelfTestInput.TapIfIdle(host, 0x1c)) return;
                    if (++_confirms == 1) _windows++;
                    _nextPress = now + 1.5;
                    Debug.Log($"ffx: message-fade: confirm {_confirms} in choice window {_windows}");
                    return;
            }
        }

        private IEnumerator Capture()
        {
            var end = new WaitForEndOfFrame();
            while (_phase != Phase.Done)
            {
                yield return end;
                if (!_pressed || _frame >= Frames) continue;
                if (GameHost.Instance?.View.Current is not { } s || Ui.Instance is not { } ui) continue;
                double t = Time.realtimeSinceStartupAsDouble;
                foreach (var m in s.Messages)
                {
                    if (m.Window >= 8) continue;
                    float opacity = ui.Messages.OpacityForTest(m.Window), openness = ui.Messages.OpennessForTest(m.Window);
                    _csv!.WriteLine(string.Format(CultureInfo.InvariantCulture, "{0},{1:F4},{2},{3},{4},{5},{6:F3},{7:F3}",
                        _frame, t, s.Update, _phase, m.Window, m.State, opacity, openness));
                    float last = _last[m.Window];
                    if (last >= 0 && opacity >= 0 && m.State != 2 && Mathf.Abs(opacity - last) > _worstStep)
                    {
                        _worstStep = Mathf.Abs(opacity - last);
                        _worst = $"window {m.Window} state {m.State} frame {_frame}: {last:F2} to {opacity:F2}";
                    }
                    if (last >= 0 && opacity >= 0 && m.State != 2 && Mathf.Abs(opacity - last) > MaxStep) _jumps++;
                    _last[m.Window] = opacity;
                }
                if (_pictures) Picture(_frame);
                _frame++;
            }
        }

        private void Picture(int frame)
        {
            if (_pending > 24) return;
            var rt = RenderTexture.GetTemporary(Screen.width, Screen.height, 0, RenderTextureFormat.ARGB32);
            ScreenCapture.CaptureScreenshotIntoRenderTexture(rt);
            string file = Path.Combine(_dir!, $"{frame:0000}.jpg");
            int w = rt.width, h = rt.height;
            _pending++;
            AsyncGPUReadback.Request(rt, 0, TextureFormat.RGBA32, request =>
            {
                RenderTexture.ReleaseTemporary(rt);
                if (request.hasError) { System.Threading.Interlocked.Decrement(ref _pending); return; }
                var data = new NativeArray<byte>(request.GetData<byte>(), Allocator.Persistent);
                System.Threading.Tasks.Task.Run(() =>
                {
                    try
                    {
                        var jpg = ImageConversion.EncodeNativeArrayToJPG(data, UnityEngine.Experimental.Rendering.GraphicsFormat.R8G8B8A8_SRGB, (uint)w, (uint)h, 0, 88);
                        File.WriteAllBytes(file, jpg.ToArray());
                        jpg.Dispose();
                    }
                    finally { data.Dispose(); System.Threading.Interlocked.Decrement(ref _pending); }
                });
            });
        }

        /// <summary>A touch on a row: MenuList turns it into the game's taps (as the title check does).</summary>
        internal static bool PressRow(MenuList list, int row)
        {
            var element = list.Root.Q("row-" + row);
            if (element == null || element.worldBound.width < 1) return false;
            var at = element.worldBound.center;
            var touch = new Touch { fingerId = 0, phase = TouchPhase.Began, tapCount = 1, position = at, rawPosition = at };
            using (var down = PointerDownEvent.GetPooled(touch, default)) { down.target = element; element.SendEvent(down); }
            touch.phase = TouchPhase.Ended;
            using (var up = PointerUpEvent.GetPooled(touch, default)) { up.target = element; element.SendEvent(up); }
            return true;
        }

        private void Finish(bool ok, string detail)
        {
            if (_phase == Phase.Done) return;
            _phase = Phase.Done;
            Ui.MessageCost = null;
            if (_costs.Count > 0)
            {
                double ms = 1000.0 / System.Diagnostics.Stopwatch.Frequency, sum = 0;
                var order = new System.Collections.Generic.List<int>(_costs.Count);
                for (int i = 0; i < _costs.Count; i++) order.Add(i);
                order.Sort((a, b) => _costs[b].CompareTo(_costs[a]));
                for (int k = 0; k < 6 && k < order.Count; k++)
                    Debug.Log(string.Format(CultureInfo.InvariantCulture, "ffx: message-cost: slow frame {0}: render {1:F4} ms, tick {2:F4} ms",
                        order[k], _renders[order[k]] * ms, _ticks[order[k]] * ms));
                long renderSum = 0, tickSum = 0; int renderFrames = 0;
                for (int i = 0; i < _costs.Count; i++) { renderSum += _renders[i]; tickSum += _ticks[i]; if (_renders[i] > 0) renderFrames++; }
                Debug.Log(string.Format(CultureInfo.InvariantCulture, "ffx: message-cost: render {0:F4} ms a frame ({1} render frames), tick {2:F4} ms a frame",
                    renderSum * ms / _costs.Count, renderFrames, tickSum * ms / _costs.Count));
                _costs.Sort();
                foreach (long c in _costs) sum += c;
                Debug.Log(string.Format(CultureInfo.InvariantCulture,
                    "ffx: message-cost: {0} frames with a window up: mean {1:F4} ms, p50 {2:F4}, p95 {3:F4}, max {4:F4} ms",
                    _costs.Count, sum / _costs.Count * ms, _costs[_costs.Count / 2] * ms, _costs[(int)(_costs.Count * 0.95)] * ms, _costs[^1] * ms));
            }
            string line = $"ffx selftest: message-fade {(ok ? "PASS" : "FAIL")}: {detail} ({_frame} frames in {_dir})";
            if (ok) Debug.Log(line); else Debug.LogError(line);
            StartCoroutine(Exit(ok));
        }

        private static IEnumerator Exit(bool ok)
        {
            yield return new WaitForSecondsRealtime(1.5f); // the last pictures are written on worker threads
            SelfTestExit.Quit(ok ? 0 : 1);
        }
    }
}
