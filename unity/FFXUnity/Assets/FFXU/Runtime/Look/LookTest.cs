#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace FFXU.Runtime.Looks
{
    /// <summary>
    /// The looks' test view (dev builds): <c>--look-test=VIEW</c> shows a look full-screen over the world, or
    /// over a test card with <c>--no-game</c> or <c>--look-card</c>. Views: <c>caustic-glass</c>, <c>caustics</c>
    /// (the field as the blur reads it), <c>amount</c> (the blur amount) and <c>off</c> (the picture alone).
    /// <list type="bullet">
    /// <item><c>--look-json=FILE</c> or <c>--look-json={...}</c>: a look to show (the Developer page's "Copy as
    /// JSON"); fields left out keep the default's values.</item>
    /// <item><c>--look-polarity=sharp|blurred</c>.</item>
    /// <item><c>--look-clock=SECONDS</c>: a fixed field time, for pictures that repeat exactly.</item>
    /// <item><c>--look-shot=FILE.png</c>, <c>--look-shots=N</c>, <c>--look-shot-interval=SECONDS</c>: holds the
    /// world (at <c>--hold-update=N</c> when given), writes N pictures an interval apart, and quits.</item>
    /// <item><c>--look-parity</c>: logs the largest difference between the shader's field and
    /// <see cref="CausticsField.Evaluate"/> over a 64x64 texture.</item>
    /// <item><c>--look-bench=SECONDS</c>, <c>--look-bench-json=FILE</c>: frame and GPU times with the look off,
    /// on, and repeated, then quits.</item>
    /// </list>
    /// A relative file name is taken below the run's data folder (<c>--data-dir</c>).
    /// </summary>
    [DefaultExecutionOrder(900)]
    internal sealed class LookTest : MonoBehaviour
    {
        private enum View { Off, Glass, Caustics, Amount }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (!BuildFlavor.IsDev || GameSettings.Arg("look-test") == null) return;
            var host = new GameObject("Look test");
            DontDestroyOnLoad(host);
            host.AddComponent<LookTest>();
        }

        private readonly CausticGlass _glass = new CausticGlass();
        private View _view;
        private CausticGlassLook _look;
        private bool _noGame, _card, _fixedClock, _ready, _busy, _registered;
        private double _clock, _deadline, _heldSince = -1;
        private long _holdAt = -1;
        private bool _slowed;
        private int _readyFrames;
        private string? _shot;
        private float _benchSeconds;
        private Texture2D? _cardTexture;
        private RTHandle? _cardHandle;
        // the bench's extra work: a 512x512 caustics texture drawn several times a frame, in one command buffer
        private CausticsTexture? _benchTexture;
        private CommandBuffer? _benchCmd;
        private readonly MaterialPropertyBlock _benchBlock = new MaterialPropertyBlock();

        private void Awake()
        {
            string name = GameSettings.Arg("look-test") ?? "";
            switch (name)
            {
                case "caustic-glass": _view = View.Glass; break;
                case "caustics": _view = View.Caustics; break;
                case "amount": _view = View.Amount; break;
                case "off": _view = View.Off; break;
                default: Fail($"unknown view '{name}': use caustic-glass, caustics, amount or off"); return;
            }
            _look = CausticGlassLook.Default;
            if (GameSettings.Arg("look-json") is { } json)
            {
                try { _look = CausticGlassLook.FromJson(json.TrimStart().StartsWith("{", StringComparison.Ordinal) ? json : File.ReadAllText(InData(json)), _look); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { Fail($"--look-json: {e.Message}"); return; }
            }
            switch (GameSettings.Arg("look-polarity"))
            {
                case "sharp": _look.Blur.Polarity = MaskPolarity.BrightIsSharp; break;
                case "blurred": _look.Blur.Polarity = MaskPolarity.BrightIsBlurred; break;
                case null: break;
                default: Fail("--look-polarity takes sharp or blurred"); return;
            }
            if (_view == View.Caustics)
            {
                // the mask itself: no tone change, bright shown bright
                _look.Blur.ShowAmount = true; _look.Blur.Polarity = MaskPolarity.BrightIsBlurred;
                _look.Blur.MaskContrast = 1; _look.Blur.MaskBias = 0;
            }
            else if (_view == View.Amount) _look.Blur.ShowAmount = true;
            _noGame = GameSettings.Flag("no-game");
            _card = _noGame || GameSettings.Flag("look-card");
            _fixedClock = double.TryParse(GameSettings.Arg("look-clock"), NumberStyles.Float, CultureInfo.InvariantCulture, out _clock);
            _shot = GameSettings.Arg("look-shot");
            float.TryParse(GameSettings.Arg("look-bench"), NumberStyles.Float, CultureInfo.InvariantCulture, out _benchSeconds);
            _deadline = Time.realtimeSinceStartupAsDouble + GameSettings.Int("look-timeout", 180);
            if (_shot == null && GameSettings.Flag("look-shot")) { Fail("--look-shot takes a file: --look-shot=FILE.png"); return; }
            if (_benchSeconds <= 0 && (GameSettings.Flag("look-bench") || GameSettings.Arg("look-bench") != null))
            { Fail("--look-bench takes the seconds per phase: --look-bench=4"); return; }
            if (_shot != null && _benchSeconds > 0) { Fail("--look-shot and --look-bench are two runs: give one of them"); return; }
            if (_benchSeconds > 0 && _fixedClock) { Fail("--look-bench measures the moving look: leave --look-clock out"); return; }
            _glass.Look = _look;
            RenderPipelineManager.beginCameraRendering += OnCamera;
            Debug.Log($"ffx look-test: {name}, {SystemInfo.graphicsDeviceName} ({SystemInfo.graphicsDeviceType}), supported {CausticGlass.Supported}");
        }

        private void OnDestroy()
        {
            RenderPipelineManager.beginCameraRendering -= OnCamera;
            _glass.Dispose();
            _benchTexture?.Dispose();
            _benchCmd?.Release();
            _cardHandle?.Release();
            if (_cardTexture != null) Destroy(_cardTexture);
        }

        // Without the game there is no classic camera (ClassicPost enqueues the looks for that one): the
        // scaffold's camera gets the pass here.
        private void OnCamera(ScriptableRenderContext context, Camera camera)
        {
            if (!_registered || StateView3D.ClassicCamera != null || camera != Camera.main) return;
            camera.GetUniversalAdditionalCameraData().scriptableRenderer.EnqueuePass(_glass.Pass);
        }

        private void LateUpdate()
        {
            if (_busy && !_ready) return;
            double now = Time.realtimeSinceStartupAsDouble;
            if (!_ready)
            {
                if (now >= _deadline) { Fail("the world did not become ready"); return; }
                if (!WorldReady(now)) return;
                _ready = true;
                // a picture or a benchmark of a look the device could not draw would be of the plain world
                if (_view != View.Off && !CausticGlass.Supported) { Fail("this device cannot draw the look (a shader is missing or not supported)"); return; }
                if (_card) UseCard();
                if (GameSettings.Flag("look-parity") && !Parity()) return;
                // The work from here has its own deadline: a coroutine that stops (an error the pictures did not
                // expect) would otherwise leave the player running.
                if (_shot != null)
                {
                    float.TryParse(GameSettings.Arg("look-shot-interval"), NumberStyles.Float, CultureInfo.InvariantCulture, out float interval);
                    _busy = true; _deadline = now + 60 + Mathf.Max(1, GameSettings.Int("look-shots", 1)) * (2.0 + Mathf.Max(0, interval));
                    StartCoroutine(Shots(_shot));
                }
                else if (_benchSeconds > 0) { _busy = true; _deadline = now + 60 + 3 * 8 * (_benchSeconds + 2.0); StartCoroutine(Bench()); }
            }
            else if (_busy && now >= _deadline) { Fail("the pictures or the benchmark did not finish"); return; }
            Show(_view != View.Off);
            if (_benchCmd != null) Graphics.ExecuteCommandBuffer(_benchCmd);
        }

        private void SetBenchDraws(int draws)
        {
            _benchCmd?.Release();
            _benchCmd = null;
            if (draws <= 0 || _benchTexture == null || CausticsTexture.Material == null) return;
            _benchTexture.Field.Apply(_benchBlock);
            _benchCmd = new CommandBuffer { name = "Look bench: caustics" };
            _benchCmd.SetRenderTarget(_benchTexture.Texture.rt, 0);
            for (int i = 0; i < draws; i++)
                _benchCmd.DrawProcedural(Matrix4x4.identity, CausticsTexture.Material, 0, MeshTopology.Triangles, 3, 1, _benchBlock);
        }

        /// <summary>The two may differ by the texture's own steps and the two sines' rounding (measured: 0.002 in R16).</summary>
        private const float ParityLimit = .01f;

        /// <summary>
        /// The shader's field against the C# one, at the centres of a 64x64 texture's pixels. Fails the run when
        /// they differ by more than <see cref="ParityLimit"/>. (A device may hand the rows back either way up: the
        /// better of the two orders is the one compared.)
        /// </summary>
        private bool Parity()
        {
            if (CausticsTexture.Material == null) { Fail("parity: no caustics shader"); return false; }
            const int n = 64;
            var field = new CausticsField(_look.Caustics);
            field.SetClock(12.5);
            using var texture = new CausticsTexture(field, n, n, highPrecision: true, mips: false);
            texture.Draw();
            var saved = RenderTexture.active;
            var read = new Texture2D(n, n, TextureFormat.RGBAFloat, false, true);
            RenderTexture.active = texture.Texture.rt;
            read.ReadPixels(new Rect(0, 0, n, n), 0, 0);
            RenderTexture.active = saved;
            var pixels = read.GetPixels();
            Destroy(read);
            float upright = 0, flipped = 0;
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float gpu = pixels[y * n + x].r;
                    var uv = new Vector2((x + .5f) / n, (y + .5f) / n);
                    upright = Mathf.Max(upright, Mathf.Abs(gpu - field.Evaluate(uv, field.Clock)));
                    flipped = Mathf.Max(flipped, Mathf.Abs(gpu - field.Evaluate(new Vector2(uv.x, 1 - uv.y), field.Clock)));
                }
            Debug.Log($"ffx look-test: parity: shader against Evaluate, largest difference {F(Mathf.Min(upright, flipped))} "
                + $"({(upright <= flipped ? "rows as read" : "rows flipped")}; the other way {F(Mathf.Max(upright, flipped))}; format {texture.Texture.rt.graphicsFormat})");
            if (Mathf.Min(upright, flipped) <= ParityLimit) return true;
            Fail($"parity: the shader and Evaluate differ by {F(Mathf.Min(upright, flipped))} (limit {F(ParityLimit)})");
            return false;
        }

        private void Show(bool on)
        {
            if (on && CausticGlass.Supported)
            {
                // --look-clock is in real seconds: the field's own time runs at the look's speed
                if (_fixedClock) _glass.Field.SetClock(_clock * _look.Caustics.Speed);
                _glass.Update(Screen.width, Screen.height, animate: !_fixedClock);
                if (!_registered) { LookPasses.Add(_glass.Pass); _registered = true; }
            }
            else if (_registered) { LookPasses.Remove(_glass.Pass); _registered = false; }
        }

        /// <summary>The world shown and settled; with pictures or a benchmark wanted, also held still.</summary>
        private bool WorldReady(double now)
        {
            if (_noGame) return ++_readyFrames > 5;
            var host = GameHost.Instance;
            if (host == null) return false;
            if (host.Error.Length != 0) { Fail(host.Error); return false; }
            var world = StateView3D.Instance;
            if (!host.Started || world == null || host.View.Current is not { } s) return false;
            if (!MapPrefetch.IsMapLevel(s.World.Level) || world.MapLevel != s.World.Level || world.ModelsPending != 0
                || world.Posed.Models == 0 || !s.World.PlayerControl) return false;
            if (_shot == null && _benchSeconds <= 0) return true;
            if (_heldSince < 0)
            {
                // as --hold-shot: held at a named update, so two runs show the same moment
                if (_holdAt < 0) _holdAt = long.TryParse(GameSettings.Arg("hold-update"), out long u) ? u : s.Update + 150;
                if (s.Update < _holdAt)
                {
                    if (!_slowed && s.Update >= _holdAt - 30) { _slowed = true; host.Game?.SetSpeed(.25); }
                    return false;
                }
                host.View.HoldAtCurrent();
                if (_slowed) host.Game?.SetSpeed(1);
                _heldSince = now;
                Debug.Log($"ffx look-test: held at update {s.Update}");
            }
            return now >= _heldSince + .5;
        }

        private void UseCard()
        {
            _cardTexture = TestCard(1920, 1080);
            _cardHandle = RTHandles.Alloc(_cardTexture);
            _glass.Pass.Source = _cardHandle;
        }

        private IEnumerator Shots(string path)
        {
            int count = Mathf.Max(1, GameSettings.Int("look-shots", 1));
            if (!float.TryParse(GameSettings.Arg("look-shot-interval"), NumberStyles.Float, CultureInfo.InvariantCulture, out float interval)) interval = 1f;
            path = InData(path);
            string stem = Path.Combine(Path.GetDirectoryName(path)!, Path.GetFileNameWithoutExtension(path));
            double first = _clock;
            for (int i = 0; i < count; i++)
            {
                if (_fixedClock) _clock = first + i * interval;
                else if (i > 0) yield return new WaitForSecondsRealtime(interval);
                // two frames: the field drawn at this clock, then the picture that reads it
                yield return null;
                yield return null;
                yield return new WaitForEndOfFrame();
                string file = count == 1 ? path : $"{stem}-{i + 1}.png";
                Texture2D? texture = null, rgb = null;
                string? error = null;
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                    texture = ScreenCapture.CaptureScreenshotAsTexture();
                    rgb = new Texture2D(texture.width, texture.height, TextureFormat.RGB24, false);
                    rgb.SetPixels32(texture.GetPixels32());
                    rgb.Apply();
                    File.WriteAllBytes(file, rgb.EncodeToPNG());
                    Debug.Log($"ffx look-test: picture {file} (field clock {_glass.Field.Clock.ToString("F3", CultureInfo.InvariantCulture)})");
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { error = e.Message; }
                finally
                {
                    if (texture != null) Destroy(texture);
                    if (rgb != null) Destroy(rgb);
                }
                if (error != null) { Fail(error); yield break; }
            }
            Pass($"{count} picture(s)");
        }

        // Mono's GetAllocatedBytesForCurrentThread reads 0 in the players, and the profiler's per-frame GC counter
        // is not there either. Boehm's running total of bytes allocated (every thread, never decreases) is exact
        // where the player's Mono exports it (the Linux player does); -1 elsewhere.
        private static bool _boehm = Application.platform == RuntimePlatform.LinuxPlayer;
        [System.Runtime.InteropServices.DllImport("libmonobdwgc-2.0.so", EntryPoint = "GC_get_total_bytes")]
        private static extern UIntPtr BoehmTotalBytes();
        private static long Allocated()
        {
            if (!_boehm) return -1;
            try { return (long)BoehmTotalBytes(); }
            catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { _boehm = false; return -1; }
        }

        private sealed class Phase
        {
            public string Name = "";
            /// <summary>The glass is on, but its caustics texture is not redrawn (the cost of the update alone shows).</summary>
            public bool StillMask;
            public bool Glass;
            public int Repeat = 1, Draws;
            public double FrameMs, MedianMs, GpuMs, MainMs, RenderMs, WaitMs, GcBytes;
            public int Frames, GpuFrames, MaskDraws;
        }

        /// <summary>
        /// Frame and GPU times with the look off, on, and with its parts repeated. One pass's cost is the slope
        /// between two repeat counts (the frame is not always bound by the GPU, so a single difference can read 0).
        /// </summary>
        private IEnumerator Bench()
        {
            var phases = new List<Phase>
            {
                new Phase { Name = "off" },
                new Phase { Name = "glass", Glass = true },
                new Phase { Name = "glass-still-mask", Glass = true, StillMask = true },
                new Phase { Name = "glass-blur-x9", Glass = true, Repeat = 9 },
                new Phase { Name = "glass-blur-x17", Glass = true, Repeat = 17 },
                new Phase { Name = "caustics512-x1", Draws = 1 },
                new Phase { Name = "caustics512-x257", Draws = 257 },
                new Phase { Name = "caustics512-x513", Draws = 513 },
            };
            _benchTexture = new CausticsTexture(new CausticsField(_look.Caustics), 512, 512, mips: false);
            // (the frame is often bound by the CPU: the two threads' times say where a pass's cost on the frame goes)
            ProfilerRecorder gpu = Recorder("GPU Frame Time"), main = Recorder("CPU Main Thread Frame Time"),
                render = Recorder("CPU Render Thread Frame Time"), wait = Recorder("CPU Main Thread Present Wait Time");
            bool gcMeasured = Allocated() >= 0;
            var samples = new float[1 << 17];
            const int rounds = 3;
            for (int round = 0; round < rounds; round++)
            {
                foreach (var phase in phases)
                {
                    _view = phase.Glass ? View.Glass : View.Off;
                    _glass.Pass.Repeat = phase.Repeat;
                    SetBenchDraws(phase.Draws);
                    if (_glass.Texture != null) _glass.Texture.UpdateRate = phase.StillMask ? 1e-4f : 0f;
                    QualitySettings.vSyncCount = 0;
                    Application.targetFrameRate = -1;
                    yield return new WaitForSecondsRealtime(1f);
                    int n = 0, gpuFrames = 0, mainFrames = 0, renderFrames = 0, waitFrames = 0;
                    double sum = 0, gpuSum = 0, mainSum = 0, renderSum = 0, waitSum = 0, until = Time.realtimeSinceStartupAsDouble + _benchSeconds;
                    long allocatedAtStart = Allocated();
                    int drawsAtStart = _glass.Texture?.Draws ?? 0;
                    while (Time.realtimeSinceStartupAsDouble < until && n < samples.Length)
                    {
                        yield return null;
                        float ms = Time.unscaledDeltaTime * 1000f;
                        samples[n++] = ms; sum += ms;
                        if (gpu.Valid && gpu.Count > 0 && gpu.LastValue > 0) { gpuSum += gpu.LastValue * 1e-6; gpuFrames++; }
                        if (main.Valid && main.Count > 0 && main.LastValue > 0) { mainSum += main.LastValue * 1e-6; mainFrames++; }
                        if (render.Valid && render.Count > 0 && render.LastValue > 0) { renderSum += render.LastValue * 1e-6; renderFrames++; }
                        if (wait.Valid && wait.Count > 0) { waitSum += wait.LastValue * 1e-6; waitFrames++; }
                    }
                    if (QualitySettings.vSyncCount != 0 || Application.targetFrameRate > 0) { Fail("the frame rate was capped during the benchmark"); yield break; }
                    Array.Sort(samples, 0, n);
                    phase.FrameMs += sum / Math.Max(1, n) / rounds;
                    phase.MedianMs += (n > 0 ? samples[n / 2] : 0) / rounds;
                    if (gpuFrames > 0) phase.GpuMs += gpuSum / gpuFrames / rounds;
                    if (mainFrames > 0) phase.MainMs += mainSum / mainFrames / rounds;
                    if (renderFrames > 0) phase.RenderMs += renderSum / renderFrames / rounds;
                    if (waitFrames > 0) phase.WaitMs += waitSum / waitFrames / rounds;
                    // (the window's own loop allocates nothing: the samples array is made before it)
                    if (gcMeasured) phase.GcBytes += (Allocated() - allocatedAtStart) / (double)Math.Max(1, n) / rounds;
                    phase.Frames += n; phase.GpuFrames += gpuFrames;
                    phase.MaskDraws += (_glass.Texture?.Draws ?? 0) - drawsAtStart;
                }
            }
            if (gpu.Valid) gpu.Dispose();
            if (main.Valid) main.Dispose();
            if (render.Valid) render.Dispose();
            if (wait.Valid) wait.Dispose();
            if (_glass.Texture != null) _glass.Texture.UpdateRate = 0f;
            SetBenchDraws(0);
            var text = new StringBuilder();
            text.Append("{\n");
            text.Append($"  \"gpu\": \"{SystemInfo.graphicsDeviceName}\",\n  \"graphics_api\": \"{SystemInfo.graphicsDeviceType}\",\n");
            text.Append($"  \"width\": {Screen.width},\n  \"height\": {Screen.height},\n  \"seconds_per_phase\": {F(_benchSeconds * rounds)},\n");
            text.Append($"  \"mask\": \"{_glass.Texture?.Width}x{_glass.Texture?.Height}\",\n  \"phases\": [\n");
            for (int i = 0; i < phases.Count; i++)
            {
                var p = phases[i];
                text.Append($"    {{ \"name\": \"{p.Name}\", \"frame_ms\": {F(p.FrameMs)}, \"median_ms\": {F(p.MedianMs)}, \"fps\": {F(p.FrameMs > 0 ? 1000 / p.FrameMs : 0)}, "
                    + $"\"gpu_ms\": {F(p.GpuMs)}, \"cpu_main_ms\": {F(p.MainMs)}, \"cpu_render_ms\": {F(p.RenderMs)}, \"present_wait_ms\": {F(p.WaitMs)}, \"gc_bytes_per_frame\": {(gcMeasured ? F(p.GcBytes) : "null")}, \"frames\": {p.Frames}, \"gpu_frames\": {p.GpuFrames}, \"mask_draws\": {p.MaskDraws} }}{(i + 1 < phases.Count ? "," : "")}\n");
                Debug.Log($"ffx look-test: bench {p.Name}: {F(p.FrameMs)} ms mean, {F(p.MedianMs)} ms median, gpu {F(p.GpuMs)} ms, main {F(p.MainMs)} ms, render {F(p.RenderMs)} ms, present wait {F(p.WaitMs)} ms, gc {(gcMeasured ? F(p.GcBytes) : "n/a")} bytes a frame ({p.Frames} frames, {p.MaskDraws} mask draws)");
            }
            text.Append("  ]\n}\n");
            try
            {
                string path = InData(GameSettings.Arg("look-bench-json") ?? "look-bench.json");
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllText(path, text.ToString());
                Pass($"benchmark written to {path}");
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Fail(e.Message); }
        }

        private static ProfilerRecorder Recorder(string counter)
        {
            try { return ProfilerRecorder.StartNew(ProfilerCategory.Render, counter); }
            catch (ArgumentException) { return default; }
        }

        /// <summary>A file the run names: as given when absolute, otherwise below the run's data folder.</summary>
        private static string InData(string path) => Path.GetFullPath(Path.Combine(Paths.Data, path));

        private static string F(double value) => value.ToString("F4", CultureInfo.InvariantCulture);

        private void Pass(string note)
        {
            Debug.Log($"ffx look-test: PASS ({note})");
            Application.Quit(0);
        }

        private void Fail(string note)
        {
            _busy = true; _ready = false;
            enabled = false;
            Debug.LogError($"ffx look-test: FAIL ({note})");
            Application.Quit(1);
        }

        /// <summary>
        /// A test card, drawn here (nothing of the game): colour bars, a grey ramp (banding shows on it),
        /// checkerboards from 1 to 32 pixels, hairlines, a hard black and white edge and rings.
        /// </summary>
        internal static Texture2D TestCard(int width, int height)
        {
            var pixels = new Color32[width * height];
            Color32[] bars =
            {
                new Color32(235, 235, 235, 255), new Color32(235, 235, 16, 255), new Color32(16, 235, 235, 255), new Color32(16, 235, 16, 255),
                new Color32(235, 16, 235, 255), new Color32(235, 16, 16, 255), new Color32(16, 16, 235, 255), new Color32(16, 16, 16, 255),
            };
            for (int y = 0; y < height; y++)
            {
                float v = 1f - (y + .5f) / height; // 0 at the top (texture row 0 is the bottom)
                for (int x = 0; x < width; x++)
                {
                    float u = (x + .5f) / width;
                    Color32 c;
                    if (v < .16f) c = bars[Mathf.Min(7, (int)(u * 8))];
                    else if (v < .26f) { byte g = (byte)Mathf.RoundToInt(u * 255); c = new Color32(g, g, g, 255); }
                    else if (v < .46f)
                    {
                        int size = 1 << Mathf.Min(5, (int)(u * 6));
                        bool on = ((x / size) + (y / size)) % 2 == 0;
                        c = on ? new Color32(255, 255, 255, 255) : new Color32(0, 0, 0, 255);
                    }
                    else if (v < .66f)
                    {
                        if (u < .5f)
                        {
                            bool line = x % 40 == 0 || y % 40 == 0;
                            bool dark = u < .25f;
                            c = line == dark ? new Color32(255, 255, 255, 255) : new Color32(0, 0, 0, 255);
                        }
                        else c = u < .75f ? new Color32(0, 0, 0, 255) : new Color32(255, 255, 255, 255);
                    }
                    else
                    {
                        // rings on a sea-to-sky gradient
                        float dx = (u - .5f) * width / height, dy = v - .83f;
                        float r = Mathf.Sqrt(dx * dx + dy * dy);
                        float ring = .5f + .5f * Mathf.Cos(r * r * 900f);
                        var sea = Color.Lerp(new Color(.04f, .22f, .32f), new Color(.75f, .9f, .95f), u);
                        c = Color.Lerp(sea, Color.white, r < .16f ? ring : 0f);
                    }
                    pixels[y * width + x] = c;
                }
            }
            var card = new Texture2D(width, height, TextureFormat.RGBA32, false) { name = "Look test card", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            card.SetPixels32(pixels);
            card.Apply(false, true);
            return card;
        }
    }
}
