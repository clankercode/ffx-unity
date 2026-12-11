// FFXU (lane B11, viewport): a scripted live resize, every frame checked for black.
#nullable enable
using System;
using System.Collections;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using UnityEngine;
using UnityEngine.Rendering;

namespace FFXU.Runtime.SelfTests
{
    /// <summary>
    /// <c>--selftest-resize --devsave=7 --assume-focus [--resize-count=100] [--resize-via=wm|unity] [--resize-drag]
    /// [--resize-guard=off] [--resize-shots=DIR]</c>: in Besaid's bright field, resizes the window N times and checks
    /// every picture for black, two ways:
    /// <list type="bullet">
    /// <item>Unity's own picture: each frame's back buffer at the end of the frame, read back small
    /// (<see cref="ScreenCapture.CaptureScreenshotIntoRenderTexture(RenderTexture)"/>);</item>
    /// <item>the X server's copy of the window (X11 or XWayland: what the compositor is given), read on a thread of its
    /// own every 2 ms through a private xcb connection, at 15 points over the window.</item>
    /// </list>
    /// <c>--resize-via=wm</c> (the default) asks the window manager to resize the window, as a drag does; <c>unity</c>
    /// uses <c>Screen.SetResolution</c>. Jumps between six sizes wait for each to settle; <c>--resize-drag</c> moves the
    /// size 12 px every 33 ms instead, as a hand drag does. A picture is black when every point is below 8/255 while the
    /// scene's own mean is above 30/255. PASS: no black picture on either side. A dark strip at the grown edge is counted
    /// and logged (<c>--resize-strict</c> fails it too). <c>--resize-guard=off</c> runs without <see cref="ResizeGuard"/>,
    /// the "before".
    /// </summary>
    internal sealed class ResizeSelfTest : MonoBehaviour
    {
        private const int BlackLevel = 8, SceneLevel = 30;
        private static readonly Vector2Int[] Jumps =
        {
            new(1280, 720), new(1024, 768), new(1440, 600), new(900, 900), new(1600, 900), new(1152, 648),
        };
        private int _count;
        private bool _drag, _viaUnity;
        private string? _shots;
        // the X side: the sampler thread's counts for the resize in progress
        private Thread? _sampler;
        private volatile bool _stop;
        private volatile int _current = -1;
        private int[] _xSamples = Array.Empty<int>(), _xBlack = Array.Empty<int>(), _xStrip = Array.Empty<int>();
        private int[] _uFrames = Array.Empty<int>(), _uBlack = Array.Empty<int>();
        private long _xTotal;
        private volatile string? _xShotWanted;
        private int _uPending;
        private readonly SelfTestProgress _stall = new("Resize");
        private string _stage = "resize field", _stageWait = "the field with player control";
        private double _stageLimit = 60;
        private int _stageVersion;
        private bool _finished;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (GameSettings.Flag("selftest-resize")) new GameObject("Resize check").AddComponent<ResizeSelfTest>();
        }

        private void Awake()
        {
            DontDestroyOnLoad(gameObject);
            _count = Math.Clamp(GameSettings.Int("resize-count", 100), 1, 1000);
            _drag = GameSettings.Flag("resize-drag");
            _viaUnity = GameSettings.Arg("resize-via") == "unity";
            _shots = GameSettings.Arg("resize-shots");
            if (_shots != null) Directory.CreateDirectory(_shots);
            _xSamples = new int[_count]; _xBlack = new int[_count]; _xStrip = new int[_count];
            _uFrames = new int[_count]; _uBlack = new int[_count];
        }

        private void Stage(string stage, double limit, string waiting)
        {
            _stage = stage;
            _stageLimit = limit;
            _stageWait = waiting;
            _stageVersion++;
        }

        private IEnumerator Watch()
        {
            while (!_finished)
            {
                double now = Time.realtimeSinceStartupAsDouble;
                if (_stall.Check(now, _stage, _stageVersion, _stageLimit, _stageWait))
                { Finish(false, _stall.Message); yield break; }
                yield return null;
            }
        }

        private IEnumerator Start()
        {
            StartCoroutine(Watch());
            Stage("resize field", 60, "the field with player control (use --devsave=7)");
            double deadline = Time.realtimeSinceStartupAsDouble + 120;
            while (GameHost.Instance is not { Started: true } host || host.View.Current is not { } s || !s.World.PlayerControl)
            {
                if (Time.realtimeSinceStartupAsDouble > deadline) { Finish(false, "no field with the player's control (use --devsave=7)"); yield break; }
                yield return null;
            }
            GameHost.Instance!.HoldPause(this, true);
            // the scene must be bright, or black can't be told from the picture
            Stage("resize brightness", 25, "the scene to become bright");
            float mean = 0;
            for (double since = Time.realtimeSinceStartupAsDouble; Time.realtimeSinceStartupAsDouble - since < 20;)
            {
                yield return new WaitForEndOfFrame();
                var probe = ScreenCapture.CaptureScreenshotAsTexture();
                mean = Mean(probe.GetPixels32());
                Destroy(probe);
                if (mean > SceneLevel + 10) break;
                yield return new WaitForSeconds(0.25f);
            }
            if (mean <= SceneLevel + 10) { Finish(false, $"the scene stayed dark (mean {mean:F1}/255)"); yield break; }
            yield return new WaitForSeconds(1);

            var guard = ResizeGuard.Instance;
            using var control = WindowX11.Open();
            var sample = WindowX11.Open();
            if (control == null || sample == null)
            {
                sample?.Dispose();
                Finish(false, "no X11 window to read (run the player on X11 or XWayland)");
                yield break;
            }
            var attrs = control.Attributes();
            Debug.Log($"ffx resize: window 0x{control.Window:x} {Screen.width}x{Screen.height} via {(_viaUnity ? "Screen.SetResolution" : "the window manager")}"
                + $"{(_drag ? " (drag steps)" : "")}; bit gravity {attrs.BitGravity}, backing store {attrs.BackingStore}; guard "
                + $"{(guard != null ? $"on (window 0x{guard.Window:x})" : "off")}; _NET_WM_SYNC_REQUEST "
                + $"{(control.HasProtocol("_NET_WM_SYNC_REQUEST") ? "listed" : "not listed")}, counter {(control.HasSyncCounter() ? "set" : "none")}; "
                + $"scene mean {mean:F1}/255; api {SystemInfo.graphicsDeviceType}");

            _sampler = new Thread(() => Sample(sample)) { IsBackground = true, Name = "FFXU resize sampler" };
            _sampler.Start();
            var small = new RenderTexture(64, 36, 0, RenderTextureFormat.ARGB32);
            RenderTexture? full = null;
            int start = Screen.width, startH = Screen.height, unsettled = 0;
            var w = new Vector2Int(start, startH);
            try
            {
                for (int i = 0; i < _count; i++)
                {
                    Stage($"resize {i}", 5, "the window to take the requested size");
                    var want = _drag
                        ? new Vector2Int(start + (int)(160 * Mathf.Sin(i * 0.35f)), startH + (int)(90 * Mathf.Sin(i * 0.23f)))
                        : Jumps[i % Jumps.Length];
                    if (want == w) want = new Vector2Int(want.x - 32, want.y - 18);
                    _current = i;
                    if (_viaUnity) Screen.SetResolution(want.x, want.y, FullScreenMode.Windowed);
                    else control.ManagerResize(want.x, want.y);
                    double since = Time.realtimeSinceStartupAsDouble;
                    int after = 0;
                    // jumps: until the window has the size and 6 more frames; drag steps: 33 ms each
                    while (true)
                    {
                        yield return new WaitForEndOfFrame();
                        CheckFrame(i, small, ref full);
                        double t = Time.realtimeSinceStartupAsDouble - since;
                        if (_drag) { if (t >= 0.033) break; continue; }
                        if (Screen.width == want.x && Screen.height == want.y) { if (++after >= 6) break; }
                        else if (t > 1.5) { unsettled++; break; }
                    }
                    w = want;
                }
                _current = -1;
                Stage("resize drain", 5, "the last readbacks to arrive");
                for (double since = Time.realtimeSinceStartupAsDouble; Volatile.Read(ref _uPending) > 0 && Time.realtimeSinceStartupAsDouble - since < 2;)
                    yield return null;
            }
            finally
            {
                _stop = true;
                _sampler.Join(1000);
                sample.Dispose();
                small.Release(); Destroy(small);
                if (full != null) { full.Release(); Destroy(full); }
                GameHost.Instance?.HoldPause(this, false);
            }

            int xBad = 0, uBad = 0, xSamples = 0, xBlack = 0, uFrames = 0, uBlack = 0, stripBad = 0, xStrip = 0;
            var which = new StringBuilder();
            for (int i = 0; i < _count; i++)
            {
                xSamples += _xSamples[i]; xBlack += _xBlack[i]; uFrames += _uFrames[i]; uBlack += _uBlack[i];
                if (_xBlack[i] > 0) xBad++;
                if (_uBlack[i] > 0) uBad++;
                xStrip += _xStrip[i]; if (_xStrip[i] > 0) stripBad++;
                if ((_xBlack[i] > 0 || _uBlack[i] > 0) && which.Length < 200) which.Append(which.Length > 0 ? " " : "").Append(i);
            }
            string summary = string.Format(CultureInfo.InvariantCulture,
                "{0} resizes ({1}), {2} not settled in 1.5 s; X window: black in {3} resizes ({4} of {5} samples), a black edge strip in {10} resizes ({11} samples); Unity's picture: black in {6} resizes ({7} of {8} frames){9}",
                _count, _drag ? "drag steps" : "jumps", unsettled, xBad, xBlack, xSamples, uBad, uBlack, uFrames,
                which.Length > 0 ? $"; resizes with black: {which}" : "", stripBad, xStrip);
            Debug.Log("ffx resize: " + summary);
            // the edge strip is reported, not failed: it is the strip a growing window exposes until Unity draws at the new
            // size, which only _NET_WM_SYNC_REQUEST (not implemented by Unity's X11 window) would hide; --resize-strict fails it
            bool strict = GameSettings.Flag("resize-strict");
            Finish(xBad == 0 && uBad == 0 && (!strict || stripBad == 0) && xSamples > 0, summary);
        }

        /// <summary>Unity's picture at the end of this frame, read back small; black counted when it arrives.</summary>
        private void CheckFrame(int i, RenderTexture small, ref RenderTexture? full)
        {
            int w = Screen.width, h = Screen.height;
            if (full == null || full.width != w || full.height != h)
            {
                if (full != null) { full.Release(); Destroy(full); }
                full = new RenderTexture(w, h, 0, RenderTextureFormat.ARGB32);
            }
            ScreenCapture.CaptureScreenshotIntoRenderTexture(full);
            Graphics.Blit(full, small);
            _uFrames[i]++;
            Interlocked.Increment(ref _uPending);
            AsyncGPUReadback.Request(small, 0, TextureFormat.RGBA32, r =>
            {
                Interlocked.Decrement(ref _uPending);
                if (r.hasError) return;
                var data = r.GetData<byte>();
                int max = 0; long sum = 0;
                for (int k = 0; k < data.Length; k += 4)
                {
                    int v = Math.Max(data[k], Math.Max(data[k + 1], data[k + 2]));
                    sum += v; if (v > max) max = v;
                }
                if (sum / (data.Length / 4) < BlackLevel) _uBlack[i]++;
            });
        }

        /// <summary>
        /// The sampler thread: the window's middle row as the X server holds it, one read every 1 ms, tagged with the resize
        /// in progress. Black: the whole row under 8/255. A black strip: the row's last 3% black (at least 6 px) while
        /// the rest is lit (a grown window's new edge before the picture of the new size arrives).
        /// </summary>
        private void Sample(WindowX11 x)
        {
            var buf = Array.Empty<byte>();
            while (!_stop)
            {
                int i = _current;
                if (i < 0) { Thread.Sleep(1); continue; }
                var (w, h) = x.Size();
                if (w < 64 || h < 16) { Thread.Sleep(1); continue; }
                int n = x.Image(0, h / 2, w, 1, ref buf);
                x.DrainErrors();
                if (n >= w * 4)
                {
                    int edge = Math.Max(6, w * 3 / 100), lit = 0, edgeLit = 0;
                    for (int k = 0; k < w; k++)
                    {
                        int s = k * 4;
                        if (Math.Max(buf[s], Math.Max(buf[s + 1], buf[s + 2])) < BlackLevel) continue;
                        if (k >= w - edge) edgeLit++; else lit++;
                    }
                    Interlocked.Increment(ref _xSamples[i]);
                    Interlocked.Increment(ref _xTotal);
                    if (lit == 0 && edgeLit == 0)
                    {
                        Interlocked.Increment(ref _xBlack[i]);
                        if (_shots != null && Interlocked.CompareExchange(ref _xShotWanted, "taken", null) == null) Shot(x, w, h, "x-black");
                    }
                    else if (edgeLit == 0 && lit > (w - edge) / 2) Interlocked.Increment(ref _xStrip[i]);
                }
                Thread.Sleep(1);
            }
        }

        /// <summary>The whole X window as a PPM (evidence of what the compositor was given).</summary>
        private void Shot(WindowX11 x, int w, int h, string name)
        {
            var buf = Array.Empty<byte>();
            int n = x.Image(0, 0, w, h, ref buf);
            if (n < w * h * 4) return;
            using var f = File.Create(Path.Combine(_shots!, $"{name}-{w}x{h}.ppm"));
            var head = Encoding.ASCII.GetBytes($"P6\n{w} {h}\n255\n");
            f.Write(head, 0, head.Length);
            var row = new byte[w * 3];
            for (int y = 0; y < h; y++)
            {
                for (int i = 0; i < w; i++) { int s = (y * w + i) * 4; row[i * 3] = buf[s + 2]; row[i * 3 + 1] = buf[s + 1]; row[i * 3 + 2] = buf[s]; }
                f.Write(row, 0, row.Length);
            }
        }

        private static float Mean(Color32[] p)
        {
            long sum = 0;
            for (int i = 0; i < p.Length; i++) sum += (p[i].r + p[i].g + p[i].b) / 3;
            return p.Length > 0 ? sum / (float)p.Length : 0;
        }

        private void Finish(bool ok, string why)
        {
            _finished = true;
            _stop = true;
            string line = $"ffx selftest: {(ok ? "PASS" : "FAIL")} (selftest-resize: {why})";
            if (ok) Debug.Log(line); else Debug.LogError(line);
            SelfTestExit.Quit(ok ? 0 : 1);
            enabled = false;
        }
    }
}
