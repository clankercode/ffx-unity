// FFXU (lane R10, falling-water): --selftest-falling-water: the look live on the falls, its switch, its clips and cost.
#nullable enable
using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using FFXU.Runtime.Effects;
using UnityEngine;
using UnityEngine.Rendering;
using Unity.Profiling;

namespace FFXU.Runtime.Looks.FallingWater
{
    /// <summary>
    /// Lane R10: <c>--selftest-falling-water</c> (dev builds; the Remastered look). Reaches the falls
    /// (<see cref="FallingWaterPlace"/>: <c>--falling-water-walk</c>, <c>--battle</c>), frames the game's falls, and
    /// checks the look:
    /// <list type="bullet">
    /// <item>Remastered: shapes kept, the game's falls left out of the effect draws, the look drawn; the setting on
    /// Classic: the game's falls drawn again and nothing of the look, the next frame; F7's Classic: the same, then
    /// back.</item>
    /// <item>The water's clock: still while the game is held; at ×1, ×2 and ×4 it moves at about the normal rate
    /// (always-1x on; else the game's) and never steps back or jumps.</item>
    /// </list>
    /// <c>--falling-water-shots=DIR</c> keeps a still of Classic and Remastered (<c>DIR/classic.png</c>,
    /// <c>remastered.png</c>), and with <c>--falling-water-clip=S</c>, S seconds of 60 fps frames of each at each speed
    /// (<c>DIR/&lt;look&gt;-x&lt;speed&gt;/0000.jpg</c>; <c>ffmpeg -framerate 60</c>). <c>--falling-water-cost=S</c>
    /// measures S seconds each of off, on, off, on at 1×, uncapped: the main thread's work minus its waits, the
    /// render thread and the GPU, mean, p95 and p99 (<c>ffx falling-water cost:</c> lines, <c>DIR/cost.txt</c>).
    /// Every step fails after 5 s without progress; exits 0 on PASS.
    /// </summary>
    internal sealed class FallingWaterSelfTest : MonoBehaviour
    {
        internal static bool Wanted => BuildFlavor.IsDev && GameSettings.Flag("selftest-falling-water");

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (!Wanted || GameHost.Instance == null) return;
            var go = new GameObject("FFXU falling-water check");
            DontDestroyOnLoad(go);
            go.AddComponent<FallingWaterSelfTest>();
        }

        private bool _started, _done;
        private string? _dir;
        private readonly StringBuilder _report = new StringBuilder();
        private readonly FallingWaterPlace _place = new FallingWaterPlace();
        private double _progress = double.NaN;
        private string _stage = "start";
        private GameHost? _host;

        private void Update()
        {
            if (_started || GameHost.Instance is not { Started: true } host) return;
            _started = true;
            _host = host;
            if (GameSettings.Arg("falling-water-shots") is { Length: > 0 } shots)
            {
                _dir = Path.GetFullPath(Path.Combine(Paths.Data, shots));
                Directory.CreateDirectory(_dir);
            }
            StartCoroutine(Run(host));
        }

        private void Progress(string stage) { _stage = stage; _progress = Time.realtimeSinceStartupAsDouble; }

        private void LateUpdate()
        {
            if (!_done && !double.IsNaN(_progress) && Time.realtimeSinceStartupAsDouble - _progress > 5)
                Finish(false, $"no progress for 5 s ({_stage})");
        }

        private void Log(string line)
        {
            _report.AppendLine(line);
            Debug.Log("ffx selftest falling-water: " + line);
        }

        private IEnumerator Run(GameHost host)
        {
            double deadline = Time.realtimeSinceStartupAsDouble + GameSettings.Int("selftest-timeout", 280);
            bool Late() => Time.realtimeSinceStartupAsDouble > deadline;
            // the walk and the battle have their own limits; the 5 s watch starts once there
            yield return _place.Reach(host, gameObject, Late);
            if (_place.Error != null) { Finish(false, _place.Error); yield break; }
            Progress("reached");
            var runtime = FallingWaterRuntime.Instance;
            var world = StateView3D.Instance;
            var draw = EffectsRuntime.Instance?.Draw;
            if (runtime == null || world == null || draw == null) { Finish(false, "no falling-water runtime (pinned Classic?)"); yield break; }
            if (LiveLook.Classic) { Finish(false, "the run starts in the Classic look: give --look=remastered"); yield break; }
            string room = world.MapLevel.Trim('/').Replace('/', '-');
            // frame the game's falls (Classic: every listed draw is in the capture)
            runtime.Override = FallingWaterLook.Classic;
            yield return Frames(4, "framing");
            var box = FallingWaterPlace.Falls(draw, sheetsOnly: GameSettings.Arg("falling-water-view") != "all");
            if (box == null) { Finish(false, $"no listed falls drawn in {room}"); yield break; }
            float zoom = GameSettings.Arg("falling-water-zoom") is { } z && float.TryParse(z, System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out float zz) ? zz : 1;
            if (_dir != null)
            {
                if (ParseCam(GameSettings.Arg("falling-water-cam")) is { } customCam)
                    world.CloseUp = customCam;
                else
                    FallingWaterPlace.Frame(world, box.Value, zoom);
                if (world.CloseUp is { } cu)
                    Log(FormattableString.Invariant($"camera: from ({cu.From.x:F1}, {cu.From.y:F1}, {cu.From.z:F1}) at ({cu.At.x:F1}, {cu.At.y:F1}, {cu.At.z:F1})"));
                HideUi();
            }
            Log(FormattableString.Invariant($"{room}: falls box {box.Value.size:F0} at {box.Value.center:F0}"));

            // ---- the switch: Classic, Remastered, the setting, F7 ----
            if (!GameFalls(draw)) { Finish(false, "Classic: the game's falls are not drawn"); yield break; }
            if (_dir != null) yield return Shot("classic");
            runtime.Override = FallingWaterLook.Remastered;
            // the shapes come from the next captures: a moment for them and the textures
            yield return Seconds(1.5, "remastered");
            string? why = Remastered(runtime, draw);
            if (why != null) { Finish(false, "Remastered: " + why); yield break; }
            Log($"remastered: {runtime.Shapes.Count} shape(s), {runtime.SheetTriangles} sheet triangles, {runtime.Particles} mist puffs, builds {runtime.Builds}");
            if (_dir != null) yield return Shot("remastered");
            // the setting on Classic: the next frame
            runtime.Override = FallingWaterLook.Classic;
            yield return Frames(2, "setting-classic");
            if (!GameFalls(draw) || runtime.Drawn >= Time.frameCount - 1)
            { Finish(false, "the setting on Classic: the game's falls did not come back, or the look still drew"); yield break; }
            runtime.Override = FallingWaterLook.Remastered;
            yield return Frames(2, "setting-back");
            why = Remastered(runtime, draw);
            if (why != null) { Finish(false, "the setting back to Remastered: " + why); yield break; }
            // F7: the live look (the setting stays Remastered: the look decides)
            runtime.Override = null;
            if (!LiveLook.Set(true, "falling-water selftest")) Log("F7 check skipped: the look is pinned");
            else
            {
                yield return Frames(2, "f7-classic");
                if (FallingWaterRuntime.Hides || !GameFalls(draw)) { Finish(false, "F7 Classic: the game's falls did not come back"); yield break; }
                LiveLook.Set(false, "falling-water selftest");
                yield return Frames(2, "f7-back");
                if (!FallingWaterRuntime.Hides) { Finish(false, "F7 back to Remastered: the look is off"); yield break; }
                Log("switch: setting and F7 each show the game's falls the next frame, and the look again");
            }
            runtime.Override = FallingWaterLook.Remastered;

            // ---- the water's clock: held, then x1, x2, x4 ----
            // the hold takes the game at its next update boundary and the view finishes showing the update in flight:
            // half a second to settle, then a second that must be still
            host.HoldPause(this, true);
            yield return Seconds(.5, "hold-settle");
            double at = runtime.Clock;
            yield return Seconds(1, "hold");
            host.HoldPause(this, false);
            if (Math.Abs(runtime.Clock - at) > 1e-6) { Finish(false, FormattableString.Invariant($"held: the water moved {runtime.Clock - at:F4} s")); yield break; }
            Log("held: the water holds still");
            int clip = GameSettings.Int("falling-water-clip", 0);
            foreach (double speed in new[] { 1.0, 2.0, 4.0 })
            {
                host.Game!.SetSpeed(speed);
                yield return Seconds(1, $"x{speed}-settle");
                why = null;
                yield return Rate(runtime, speed, r => why = r);
                if (why != null) { Finish(false, why); yield break; }
                // at >1x with Always 1x on, verify switching to Classic and back updates AtOne without vanishing or double-drawing
                if (speed > 2 && draw.AtOneActive)
                {
                    if (draw.AtOneShown().Draws != 0)
                    { Finish(false, $"x{speed}: AtOne still drew {draw.AtOneShown().Draws} fall draw(s) while Remastered was on"); yield break; }
                    runtime.Override = FallingWaterLook.Classic;
                    yield return Frames(2, $"x{speed}-classic");
                    if (draw.AtOneShown().Draws == 0 && !GameFalls(draw) || runtime.Drawn >= Time.frameCount - 1)
                    { Finish(false, $"x{speed}: Classic switch lost the game's falls or the look still drew"); yield break; }
                    runtime.Override = FallingWaterLook.Remastered;
                    yield return Frames(2, $"x{speed}-back");
                    why = Remastered(runtime, draw);
                    if (draw.AtOneShown().Draws != 0 || why != null)
                    { Finish(false, $"x{speed}: back to Remastered failed ({why ?? "AtOne still drew " + draw.AtOneShown().Draws})"); yield break; }
                    Log($"x{speed}: switch with Always 1x active refreshed AtOne without vanish or double-draw");
                }
                if (_dir != null && clip > 0)
                {
                    runtime.Override = FallingWaterLook.Classic;
                    yield return Seconds(.5, "clip");
                    yield return Record(FormattableString.Invariant($"classic-x{speed:0}"), clip);
                    runtime.Override = FallingWaterLook.Remastered;
                    yield return Seconds(.5, "clip");
                    yield return Record(FormattableString.Invariant($"remastered-x{speed:0}"), clip);
                }
            }
            host.Game!.SetSpeed(1);

            // ---- the cost: off, on, off, on ----
            int cost = GameSettings.Int("falling-water-cost", 0);
            if (cost > 0) yield return Cost(runtime, host, cost);
            runtime.Override = null;
            world.CloseUp = null;
            Finish(true, "falling water: switch, held, x1/x2/x4" + (cost > 0 ? ", cost" : ""));
        }

        /// <summary>Whether the capture shown draws any listed fall as the game's own (Classic).</summary>
        private static bool GameFalls(EffectDrawView draw)
        {
            foreach (var id in draw.Ids) if (FallingWaterRules.Effect(id)) return true;
            return false;
        }

        /// <summary>Null when the look is on, keeps shapes, draws, and the game's falls are left out; else why not.</summary>
        private static string? Remastered(FallingWaterRuntime runtime, EffectDrawView draw)
        {
            if (!FallingWaterRuntime.Hides) return "the look is off";
            if (runtime.Shapes.Count == 0) return "no shapes kept";
            if (runtime.SheetTriangles == 0) return "nothing to draw";
            if (runtime.Drawn < Time.frameCount - 1) return "the look's pass did not draw";
            if (GameFalls(draw)) return "the game's falls are still drawn";
            return null;
        }

        private static (Vector3 From, Vector3 At)? ParseCam(string? arg)
        {
            if (string.IsNullOrEmpty(arg)) return null;
            var p = arg.Split(',');
            if (p.Length != 6) return null;
            var v = new float[6];
            for (int i = 0; i < 6; i++)
                if (!float.TryParse(p[i], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out v[i]))
                    return null;
            return (new Vector3(v[0], v[1], v[2]), new Vector3(v[3], v[4], v[5]));
        }

        /// <summary>
        /// Two seconds of the water's clock at <paramref name="speed"/>: its rate against the wall clock (always-1x on:
        /// about 1; off: matches the game's actual update rate) and the largest step a frame. Fails on a step back or a jump over 0.25 s.
        /// </summary>
        private IEnumerator Rate(FallingWaterRuntime runtime, double speed, Action<string> fail)
        {
            long u0 = _host?.View.Current?.Update ?? 0;
            double start = runtime.Clock, wall = Time.realtimeSinceStartupAsDouble, last = start, most = 0;
            int frames = 0;
            while (Time.realtimeSinceStartupAsDouble - wall < 2)
            {
                yield return null;
                double now = runtime.Clock, step = now - last;
                if (step < -FallingWaterRuntime.ClockWrap / 2) step += FallingWaterRuntime.ClockWrap;
                if (step < 0) { fail(FormattableString.Invariant($"x{speed}: the water stepped back {step:F4} s")); yield break; }
                most = Math.Max(most, step);
                last = now; frames++;
                Progress($"x{speed}-rate");
            }
            double elapsed = Time.realtimeSinceStartupAsDouble - wall;
            double moved = last - start;
            if (moved < 0) moved += FallingWaterRuntime.ClockWrap;
            double rate = moved / elapsed;
            long u1 = _host?.View.Current?.Update ?? u0;
            double gameRate = u1 > u0 ? (u1 - u0) / (Effects.Remaster.EffectClock.UpdatesPerSecond * elapsed) : speed;
            double expected = AlwaysAtOne.On || speed <= 1.001 ? 1 : Math.Min(speed, Math.Max(gameRate, 1));
            Log(FormattableString.Invariant($"x{speed}: water {rate:F3} s a second (expected {expected:F2}, game {gameRate:F2}x), largest frame step {most * 1000:F1} ms over {frames} frames"));
            if (!AlwaysAtOne.On && speed > 1.5 && gameRate < 1.1) fail(FormattableString.Invariant($"x{speed}: the game itself only ran at {gameRate:F2}x"));
            else if (rate < expected * .7 || rate > expected * 1.3) fail(FormattableString.Invariant($"x{speed}: the water ran at {rate:F2}x, not about {expected:F2}x"));
            else if (most > .25) fail(FormattableString.Invariant($"x{speed}: the water jumped {most * 1000:F0} ms in a frame"));
        }

        private IEnumerator Frames(int n, string stage)
        {
            for (int i = 0; i < n; i++) { Progress(stage); yield return null; }
        }

        private IEnumerator Seconds(double s, string stage)
        {
            double end = Time.realtimeSinceStartupAsDouble + s;
            while (Time.realtimeSinceStartupAsDouble < end) { Progress(stage); yield return null; }
        }

        // ---- the cost ---------------------------------------------------------------------------------------------------

        private static ProfilerRecorder Recorder(ProfilerCategory category, string name)
        {
            try { return ProfilerRecorder.StartNew(category, name); }
            catch (ArgumentException) { return default; }
        }

        private static double Ms(ProfilerRecorder r) => r.Valid && r.Count > 0 && r.LastValue > 0 ? r.LastValue * 1e-6 : -1;

        private IEnumerator Cost(FallingWaterRuntime runtime, GameHost host, int seconds)
        {
            int was = Application.targetFrameRate, vsync = QualitySettings.vSyncCount;
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = -1;
            // the game runs at 1x: the look's work on each new capture (its shapes) counts as well as its drawing
            var main = Recorder(ProfilerCategory.Render, "CPU Main Thread Frame Time");
            var present = Recorder(ProfilerCategory.Render, "CPU Main Thread Present Wait Time");
            var gfxWait = Recorder(ProfilerCategory.Render, "Gfx.WaitForPresentOnGfxThread");
            var fpsWait = Recorder(ProfilerCategory.Internal, "WaitForTargetFPS");
            var render = Recorder(ProfilerCategory.Render, "CPU Render Thread Frame Time");
            var gpu = Recorder(ProfilerCategory.Render, "GPU Frame Time");
            var timings = new FrameTiming[1];
            var lines = new List<string>();
            try
            {
                foreach (var (name, look) in new[] { ("off-1", FallingWaterLook.Classic), ("on-1", FallingWaterLook.Remastered),
                             ("off-2", FallingWaterLook.Classic), ("on-2", FallingWaterLook.Remastered) })
                {
                    runtime.Override = look;
                    yield return Seconds(1.5, "cost-" + name + "-warm");
                    var work = new List<double>(8192); var renderMs = new List<double>(8192);
                    var gpuMs = new List<double>(8192); var gap = new List<double>(8192);
                    int drawn = 0;
                    double end = Time.realtimeSinceStartupAsDouble + seconds;
                    while (Time.realtimeSinceStartupAsDouble < end)
                    {
                        yield return null;
                        gap.Add(Time.unscaledDeltaTime * 1000);
                        double m = Ms(main);
                        double waits = Math.Max(Math.Max(Ms(present), 0), Math.Max(Ms(gfxWait), 0)) + Math.Max(Ms(fpsWait), 0);
                        if (m > 0) work.Add(Math.Max(0, m - waits));
                        double rt = Ms(render);
                        if (rt > 0) renderMs.Add(rt);
                        double g = Ms(gpu);
                        if (g <= 0)
                        {
                            FrameTimingManager.CaptureFrameTimings();
                            if (FrameTimingManager.GetLatestTimings(1, timings) > 0 && timings[0].gpuFrameTime > 0) g = timings[0].gpuFrameTime;
                        }
                        if (g > 0) gpuMs.Add(g);
                        if (runtime.Drawn == Time.frameCount - 1) drawn++;
                        Progress("cost-" + name);
                    }
                    string line = FormattableString.Invariant(
                        $"{name} ({look}, {gap.Count} frames, look drawn in {drawn}): main work {Stat(work)}; render {Stat(renderMs)}; gpu {Stat(gpuMs)}; gap {Stat(gap)} ({Screen.width}x{Screen.height} {SystemInfo.graphicsDeviceType})");
                    lines.Add(line);
                    Debug.Log("ffx falling-water cost: " + line);
                    _report.AppendLine("cost " + line);
                }
            }
            finally
            {
                foreach (var r in new[] { main, present, gfxWait, fpsWait, render, gpu }) if (r.Valid) r.Dispose();
                Application.targetFrameRate = was;
                QualitySettings.vSyncCount = vsync;
            }
            if (_dir != null) File.WriteAllLines(Path.Combine(_dir, "cost.txt"), lines);
        }

        private static string Stat(List<double> v)
        {
            if (v.Count == 0) return "n/a";
            v.Sort();
            double sum = 0;
            foreach (var x in v) sum += x;
            return FormattableString.Invariant(
                $"mean {sum / v.Count:F3} / p95 {v[Math.Min(v.Count - 1, (int)(v.Count * .95))]:F3} / p99 {v[Math.Min(v.Count - 1, (int)(v.Count * .99))]:F3} ms");
        }

        // ---- pictures ---------------------------------------------------------------------------------------------------

        private IEnumerator Shot(string name)
        {
            yield return new WaitForEndOfFrame();
            var rgba = ScreenCapture.CaptureScreenshotAsTexture();
            try
            {
                var rgb = new Texture2D(rgba.width, rgba.height, TextureFormat.RGB24, false);
                rgb.SetPixels32(rgba.GetPixels32()); rgb.Apply();
                File.WriteAllBytes(Path.Combine(_dir!, name + ".png"), rgb.EncodeToPNG());
                Destroy(rgb);
            }
            finally { Destroy(rgba); }
            Progress("shot-" + name);
            Log($"picture {name}.png");
        }

        private readonly ConcurrentQueue<(string Path, byte[] Data, int W, int H)> _pictures = new();
        private int _pending;
        private volatile bool _stopWriter;

        /// <summary>Every frame of <paramref name="seconds"/> at a 60 fps cap, half size, written off the main thread.</summary>
        private IEnumerator Record(string name, int seconds)
        {
            string dir = Path.Combine(_dir!, name);
            Directory.CreateDirectory(dir);
            _stopWriter = false;
            int was = Application.targetFrameRate, vsync = QualitySettings.vSyncCount;
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = 60;
            var writer = new Thread(() =>
            {
                while (true)
                {
                    while (_pictures.TryDequeue(out var p))
                    {
                        var bytes = ImageConversion.EncodeArrayToJPG(p.Data, UnityEngine.Experimental.Rendering.GraphicsFormat.R8G8B8A8_UNorm,
                            (uint)p.W, (uint)p.H, 0, 90);
                        File.WriteAllBytes(p.Path, bytes);
                        Interlocked.Decrement(ref _pending);
                    }
                    if (_stopWriter) break;
                    Thread.Sleep(5);
                }
            }) { IsBackground = true };
            writer.Start();
            RenderTexture? rt = null, small = null;
            int kept = 0;
            var gaps = new List<double>();
            double start = Time.realtimeSinceStartupAsDouble;
            while (Time.realtimeSinceStartupAsDouble - start < seconds)
            {
                yield return new WaitForEndOfFrame();
                gaps.Add(Time.unscaledDeltaTime * 1000);
                int w = Screen.width, h = Screen.height;
                if (rt == null || rt.width != w || rt.height != h)
                {
                    if (rt != null) { rt.Release(); Destroy(rt); }
                    if (small != null) { small.Release(); Destroy(small); }
                    rt = new RenderTexture(w, h, 0, RenderTextureFormat.ARGB32);
                    small = new RenderTexture(Mathf.Max(w / 2, 1), Mathf.Max(h / 2, 1), 0, RenderTextureFormat.ARGB32);
                }
                ScreenCapture.CaptureScreenshotIntoRenderTexture(rt);
                Graphics.Blit(rt, small);
                string path = Path.Combine(dir, $"{kept:0000}.jpg");
                int sw = small!.width, sh = small.height;
                Interlocked.Increment(ref _pending);
                AsyncGPUReadback.Request(small, 0, TextureFormat.RGBA32, r =>
                {
                    if (r.hasError) { Interlocked.Decrement(ref _pending); return; }
                    // the screen grab comes back upside down where UVs start at the top (Vulkan on the test boxes)
                    var data = r.GetData<byte>().ToArray();
                    if (SystemInfo.graphicsUVStartsAtTop) FlipRows(data, sw * 4, sh);
                    _pictures.Enqueue((path, data, sw, sh));
                });
                kept++;
                Progress("clip-" + name);
            }
            double waitUntil = Time.realtimeSinceStartupAsDouble + 20;
            while (Volatile.Read(ref _pending) > 0 && Time.realtimeSinceStartupAsDouble < waitUntil) { Progress("clip-write"); yield return null; }
            _stopWriter = true;
            writer.Join(5000);
            if (rt != null) { rt.Release(); Destroy(rt); }
            if (small != null) { small.Release(); Destroy(small); }
            Application.targetFrameRate = was;
            QualitySettings.vSyncCount = vsync;
            gaps.Sort();
            double median = gaps.Count > 0 ? gaps[gaps.Count / 2] : 0, p95 = gaps.Count > 0 ? gaps[(int)(gaps.Count * .95)] : 0;
            Log(FormattableString.Invariant($"clip {name}: {kept} frames in {seconds} s, frame gap median {median:F1} ms, p95 {p95:F1} ms"));
        }

        private static void FlipRows(byte[] data, int stride, int rows)
        {
            var row = new byte[stride];
            for (int top = 0, bottom = rows - 1; top < bottom; top++, bottom--)
            {
                Buffer.BlockCopy(data, top * stride, row, 0, stride);
                Buffer.BlockCopy(data, bottom * stride, data, top * stride, stride);
                Buffer.BlockCopy(row, 0, data, bottom * stride, stride);
            }
        }

        /// <summary>The pictures show the falls, not the windows over them: FFXU's own UI is off for the rest of the run.</summary>
        private static void HideUi()
        {
            foreach (var d in FindObjectsByType<UnityEngine.UIElements.UIDocument>(FindObjectsSortMode.None)) d.enabled = false;
            foreach (var c in FindObjectsByType<Canvas>(FindObjectsSortMode.None)) c.enabled = false;
        }

        private void Finish(bool pass, string why)
        {
            if (_done) return;
            _done = true;
            StopAllCoroutines();
            _host?.HoldPause(this, false);
            _host?.Game?.SetSpeed(1);
            if (StateView3D.Instance is { } w) w.CloseUp = null;
            if (FallingWaterRuntime.Instance is { } r) r.Override = null;
            if (_dir != null) File.WriteAllText(Path.Combine(_dir, "report.txt"), _report.ToString());
            Debug.Log($"ffx selftest: {(pass ? "PASS" : "FAIL")} (falling-water: {why})");
            SelfTestExit.Quit(pass ? 0 : 1);
        }
    }
}
