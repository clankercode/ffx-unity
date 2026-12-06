// FFXU (lane R11, water): --selftest-water: the Remastered water live, its switch, its pictures, clips and cost.
#nullable enable
using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using FFXU.Runtime.Looks.FallingWater;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.Rendering;

namespace FFXU.Runtime.Looks.Water
{
    /// <summary>
    /// Lane R11: <c>--selftest-water</c> (dev builds; the Remastered look). Reaches the room (a save, then
    /// <c>--falling-water-walk</c> / <c>--battle</c> as the falls' check does) and checks the water:
    /// <list type="bullet">
    /// <item>the room's water materials and plane are found; Classic leaves every material without the Remastered
    /// keyword and draws no mirror; Clear sets it; Clear with reflections draws the mirror each frame and hides the
    /// game's own mirrored copy; F7's Classic gives everything back the next frame;</item>
    /// <item>at ×1, ×2 and ×4 the mirror is drawn on every frame (smooth at every speed).</item>
    /// </list>
    /// <c>--water-shots=DIR</c> keeps a still of each option (<c>DIR/&lt;option&gt;.png</c>: the game's water, two
    /// clarity levels, reflections planar high and low, screen space, and the floor/reflection share views), and with
    /// <c>--water-clip=S</c>, S seconds of 60 fps frames of each (<c>DIR/&lt;option&gt;/0000.jpg</c>).
    /// <c>--water-cost=S</c> measures S seconds of each option uncapped: main-thread work minus its waits, the render
    /// thread and the GPU, mean, p95 and p99 (<c>ffx water cost:</c> lines, <c>DIR/cost.txt</c>). <c>--water-cam=
    /// fx,fy,fz,ax,ay,az</c> puts the camera (else the game's own view). Every step fails after 5 s without progress.
    /// </summary>
    internal sealed class WaterSelfTest : MonoBehaviour
    {
        internal static bool Wanted => BuildFlavor.IsDev && GameSettings.Flag("selftest-water");

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (!Wanted || GameHost.Instance == null) return;
            var go = new GameObject("FFXU water check");
            DontDestroyOnLoad(go);
            go.AddComponent<WaterSelfTest>();
        }

        /// <summary>One option the owner chooses between.</summary>
        internal readonly struct Option
        {
            public readonly string Name;
            public readonly WaterLook Look;
            public readonly WaterReflectionMethod Method;
            public readonly int Quality;
            public readonly bool Clearer;
            public readonly int Debug;
            public readonly float? F0;
            public Option(string name, WaterLook look, WaterReflectionMethod method = WaterReflectionMethod.Planar, int quality = 1,
                bool clearer = false, int debug = 0, float? f0 = null)
            { Name = name; Look = look; Method = method; Quality = quality; Clearer = clearer; Debug = debug; F0 = f0; }
        }

        internal static readonly Option[] Options =
        {
            new Option("classic", WaterLook.Classic),
            new Option("clear", WaterLook.Clear),
            new Option("clearer", WaterLook.Clear, clearer: true),
            new Option("reflections-planar-high", WaterLook.ClearReflections),
            new Option("reflections-planar-low", WaterLook.ClearReflections, quality: 0),
            new Option("reflections-ssr", WaterLook.ClearReflections, WaterReflectionMethod.ScreenSpace),
            // the physical reflectance (0.04) is faint from the game's high cameras: a stronger step for the owner to judge
            new Option("reflections-planar-strong", WaterLook.ClearReflections, f0: .15f),
        };
        private static readonly Option[] Views =
        {
            new Option("view-floor-share", WaterLook.ClearReflections, debug: 1),
            new Option("view-reflection-share", WaterLook.ClearReflections, debug: 2),
        };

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
            if (GameSettings.Arg("water-shots") is { Length: > 0 } shots)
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
            Debug.Log("ffx selftest water: " + line);
        }

        private static void Use(WaterRuntime r, Option o)
        {
            r.Override = o.Look;
            r.MethodOverride = o.Method;
            r.QualityOverride = o.Quality;
            r.ClarityOverride = o.Clearer ? WaterRules.Clarity.Clearer : WaterRules.Clarity.Default;
            r.DebugView = o.Debug;
            r.F0Override = o.F0;
        }

        private IEnumerator Run(GameHost host)
        {
            double deadline = Time.realtimeSinceStartupAsDouble + GameSettings.Int("selftest-timeout", 280);
            bool Late() => Time.realtimeSinceStartupAsDouble > deadline;
            yield return _place.Reach(host, gameObject, Late);
            if (_place.Error != null) { Finish(false, _place.Error); yield break; }
            if (GameSettings.Int("water-warp", -1) is int warp && warp >= 0)
            {
                string? error = null;
                yield return Warp(host, warp, Late, e => error = e);
                if (error != null) { Finish(false, $"warp to map {warp}: {error}"); yield break; }
            }
            var world = StateView3D.Instance;
            // the room shown whole (lane B95): no load hold, the game not loading, every model placed
            while (!Late() && world != null && (world.LoadHolding || world.ModelsPending > 0
                || host.View.Current is not { } now || now.World.MapLoading || now.World.SceneLoading || now.World.MapChange
                || world.MapLevel != now.World.Level))
            { Progress("room-shown"); yield return null; }
            Progress("reached");
            var runtime = WaterRuntime.Instance;
            if (runtime == null || world == null) { Finish(false, "no water runtime (pinned Classic?)"); yield break; }
            if (LiveLook.Classic) { Finish(false, "the run starts in the Classic look: give --look=remastered"); yield break; }
            yield return Frames(4, "scan");
            string room = world.MapLevel.Trim('/').Replace('/', '-');
            if (runtime.Materials == 0) { Finish(false, $"no water materials in {room}"); yield break; }
            var plane = runtime.MirrorPlane;
            Log(FormattableString.Invariant($"{room}: {runtime.Materials} water material(s), plane ")
                + (plane is { } p
                    ? FormattableString.Invariant($"y {p.Height:F1}, {p.Area.width:F0}x{p.Area.height:F0}, {p.Covered:F0} covered")
                    : "none"));
            if (ParseCam(GameSettings.Arg("water-cam")) is { } cam)
            {
                world.CloseUp = cam;
                Log(FormattableString.Invariant($"camera: from {cam.From:F1} at {cam.At:F1}"));
            }
            if (_dir != null) HideUi();

            // ---- the switch -------------------------------------------------------------------------------------------
            Use(runtime, Options[0]);
            yield return Frames(3, "classic");
            string? why = Classic(runtime);
            if (why != null) { Finish(false, "Classic: " + why); yield break; }
            Use(runtime, Options[1]);
            yield return Frames(2, "clear");
            if (!AllKeyed(runtime)) { Finish(false, "Clear: a water material lacks the Remastered keyword"); yield break; }
            if (runtime.MirrorFrame >= Time.frameCount - 1) { Finish(false, "Clear: the mirror drew"); yield break; }
            Use(runtime, Options[3]);
            yield return Frames(3, "reflections");
            if (plane != null)
            {
                why = Mirrored(runtime);
                if (why != null) { Finish(false, "Clear with reflections: " + why); yield break; }
                Log(FormattableString.Invariant($"reflections: mirror {runtime.MirrorSize.x}x{runtime.MirrorSize.y}, the game's mirrored parts {runtime.MirroredParts} (hidden {runtime.MirroredHidden})"));
            }
            // F7: the live look (the setting stays on reflections)
            runtime.Override = null;
            if (!LiveLook.Set(true, "water selftest")) Log("F7 check skipped: the look is pinned");
            else
            {
                yield return Frames(3, "f7-classic");
                why = Classic(runtime);
                if (why != null) { LiveLook.Set(false, "water selftest"); Finish(false, "F7 Classic: " + why); yield break; }
                LiveLook.Set(false, "water selftest");
                yield return Frames(3, "f7-back");
                if (!AllKeyed(runtime) && runtime.Look != WaterLook.Classic) { Finish(false, "F7 back: the keyword did not come back"); yield break; }
                Log("switch: Classic (setting and F7) restores the game's water the next frame, and the look again");
            }

            // ---- every speed: the mirror each frame ---------------------------------------------------------------------
            if (plane != null)
            {
                Use(runtime, Options[3]);
                foreach (double speed in new[] { 1.0, 2.0, 4.0 })
                {
                    host.Game!.SetSpeed(speed);
                    yield return Seconds(.5, $"x{speed}-settle");
                    int frames = 0, drawn = 0;
                    double end = Time.realtimeSinceStartupAsDouble + 1.5;
                    while (Time.realtimeSinceStartupAsDouble < end)
                    {
                        yield return null;
                        frames++;
                        if (runtime.MirrorFrame >= Time.frameCount - 1) drawn++;
                        Progress($"x{speed}");
                    }
                    Log(FormattableString.Invariant($"x{speed}: mirror drawn in {drawn}/{frames} frames"));
                    if (drawn < frames - 1 && MirrorWanted(world)) { Finish(false, FormattableString.Invariant($"x{speed}: the mirror skipped frames")); yield break; }
                }
                host.Game!.SetSpeed(1);
            }

            // ---- pictures and clips -------------------------------------------------------------------------------------
            int clip = GameSettings.Int("water-clip", 0);
            if (_dir != null)
            {
                foreach (var o in Options)
                {
                    Use(runtime, o);
                    yield return Seconds(.6, "shot-" + o.Name);
                    yield return Shot(o.Name);
                    if (clip > 0) yield return Record(o.Name, clip);
                }
                foreach (var o in Views)
                {
                    Use(runtime, o);
                    yield return Seconds(.3, "shot-" + o.Name);
                    yield return Shot(o.Name);
                }
                runtime.DebugView = 0;
            }

            // ---- the cost ---------------------------------------------------------------------------------------------
            int cost = GameSettings.Int("water-cost", 0);
            if (cost > 0) yield return Cost(runtime, cost);
            Finish(true, "water: switch, F7, x1/x2/x4" + (_dir != null ? ", pictures" : "") + (cost > 0 ? ", cost" : ""));
        }

        /// <summary>
        /// <c>--water-warp=MAP</c>: the room graph's jump (the game's own map change at the frame boundary) to another
        /// room with water, e.g. Luca's docks from save 7; then the room settles as after a walk.
        /// </summary>
        private IEnumerator Warp(GameHost host, int map, Func<bool> late, Action<string> fail)
        {
            var game = host.Game!;
            string? check = game.MapJumpRefusal(map, 0);
            while (check == FFXU.Interop.FfxGame.MapJumpChecking && !late()) { Progress("warp-check"); yield return null; check = game.MapJumpRefusal(map, 0); }
            if (!string.IsNullOrEmpty(check)) { fail(check!); yield break; }
            if (!game.RequestMapJump(map, 0)) { fail(game.LastError); yield break; }
            while (!late() && host.View.Current?.World.Map != map) { Progress("warp"); yield return null; }
            while (!late() && !_place.Settled(host)) { Progress("warp-settle"); yield return null; }
            double settle = Time.realtimeSinceStartupAsDouble + 3;
            while (Time.realtimeSinceStartupAsDouble < settle) { Progress("warp-settle"); yield return null; }
            if (late()) fail("timed out");
            else Log(FormattableString.Invariant($"warped to map {map} ({host.View.Current?.World.Level})"));
        }

        /// <summary>Whether the eye is above the plane (the mirror is only drawn then).</summary>
        private static bool MirrorWanted(StateView3D world) =>
            StateView3D.ClassicCamera is { } c && WaterRuntime.Instance?.MirrorPlane is { } p && c.transform.position.y > p.Height + .5f;

        private static bool AllKeyed(WaterRuntime r) => r.KeyedMaterials == r.Materials;

        private static string? Classic(WaterRuntime r)
        {
            if (r.KeyedMaterials != 0) return $"{r.KeyedMaterials} water material(s) keep the Remastered keyword";
            if (r.MirrorFrame >= Time.frameCount - 1) return "the mirror still drew";
            if (r.MirroredHidden != 0) return "the game's mirrored parts are still hidden";
            return null;
        }

        private static string? Mirrored(WaterRuntime r)
        {
            if (!AllKeyed(r)) return "a water material lacks the Remastered keyword";
            if (r.MirrorFrame < Time.frameCount - 1 && StateView3D.Instance is { } w && MirrorWanted(w)) return "the mirror did not draw";
            if (r.MirroredHidden != r.MirroredParts) return "the game's mirrored parts are not all hidden";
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

        private IEnumerator Frames(int n, string stage)
        {
            for (int i = 0; i < n; i++) { Progress(stage); yield return null; }
        }

        private IEnumerator Seconds(double s, string stage)
        {
            double end = Time.realtimeSinceStartupAsDouble + s;
            while (Time.realtimeSinceStartupAsDouble < end) { Progress(stage); yield return null; }
        }

        // ---- the cost -------------------------------------------------------------------------------------------------

        private static ProfilerRecorder Recorder(ProfilerCategory category, string name)
        {
            try { return ProfilerRecorder.StartNew(category, name); }
            catch (ArgumentException) { return default; }
        }

        private static double Ms(ProfilerRecorder r) => r.Valid && r.Count > 0 && r.LastValue > 0 ? r.LastValue * 1e-6 : -1;

        private IEnumerator Cost(WaterRuntime runtime, int seconds)
        {
            int was = Application.targetFrameRate, vsync = QualitySettings.vSyncCount;
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = -1;
            var main = Recorder(ProfilerCategory.Render, "CPU Main Thread Frame Time");
            var present = Recorder(ProfilerCategory.Render, "CPU Main Thread Present Wait Time");
            var gfxWait = Recorder(ProfilerCategory.Render, "Gfx.WaitForPresentOnGfxThread");
            var fpsWait = Recorder(ProfilerCategory.Internal, "WaitForTargetFPS");
            var render = Recorder(ProfilerCategory.Render, "CPU Render Thread Frame Time");
            var gpu = Recorder(ProfilerCategory.Render, "GPU Frame Time");
            var timings = new FrameTiming[1];
            var lines = new List<string>();
            // classic first and last: the drift of the box over the run shows against the two
            var order = new List<Option>(Options) { Options[0] };
            try
            {
                foreach (var o in order)
                {
                    Use(runtime, o);
                    yield return Seconds(1.5, "cost-" + o.Name + "-warm");
                    var work = new List<double>(8192); var renderMs = new List<double>(8192);
                    var gpuMs = new List<double>(8192); var gap = new List<double>(8192);
                    int mirror = 0;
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
                        if (runtime.MirrorFrame >= Time.frameCount - 1) mirror++;
                        Progress("cost-" + o.Name);
                    }
                    string line = FormattableString.Invariant(
                        $"{o.Name} ({gap.Count} frames, mirror in {mirror}): main work {Stat(work)}; render {Stat(renderMs)}; gpu {Stat(gpuMs)}; gap {Stat(gap)} ({Screen.width}x{Screen.height} {SystemInfo.graphicsDeviceType})");
                    lines.Add(line);
                    Debug.Log("ffx water cost: " + line);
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

        // ---- pictures -------------------------------------------------------------------------------------------------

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
            _host?.Game?.SetSpeed(1);
            if (StateView3D.Instance is { } w) w.CloseUp = null;
            if (WaterRuntime.Instance is { } r)
            {
                r.Override = null; r.MethodOverride = null; r.QualityOverride = null; r.ClarityOverride = null; r.DebugView = 0; r.F0Override = null;
            }
            if (_dir != null) File.WriteAllText(Path.Combine(_dir, "report.txt"), _report.ToString());
            Debug.Log($"ffx selftest: {(pass ? "PASS" : "FAIL")} (water: {why})");
            Application.Quit(pass ? 0 : 1);
        }
    }
}
