// FFXU (lane R10, falling-water): step 2's gallery: each style on the same falls, a still and a 60 fps clip.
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

namespace FFXU.Runtime.Looks.FallingWater
{
    /// <summary>
    /// Lane R10: <c>--falling-water-gallery=DIR</c> (dev builds; Remastered). Reaches the falls as the probe does
    /// (<see cref="FallingWaterPlace"/>), frames them (<c>--falling-water-view=all|sheets|ID,ID</c>, the sheets by default;
    /// <c>--falling-water-zoom=Z</c>, 1), then for each style of <c>--falling-water-styles=classic,a,b,c</c> takes a
    /// still (<c>DIR/&lt;style&gt;.png</c>) and, with <c>--falling-water-clip=S</c>, keeps every frame of S seconds
    /// at a 60 fps cap (<c>DIR/&lt;style&gt;/0000.jpg</c>...; <c>ffmpeg -framerate 60</c>). Logs the look's shapes and
    /// meshes, fails after 5 s without progress, exits 0 on PASS.
    /// </summary>
    internal sealed class FallingWaterGallery : MonoBehaviour
    {
        internal static string? Wanted => GameSettings.Arg("falling-water-gallery");

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (Wanted is not { Length: > 0 } || GameHost.Instance == null) return;
            var go = new GameObject("FFXU falling-water gallery");
            DontDestroyOnLoad(go);
            go.AddComponent<FallingWaterGallery>();
        }

        private bool _started, _done, _watching;
        private string _dir = "";
        private readonly StringBuilder _report = new StringBuilder();
        private readonly FallingWaterPlace _place = new FallingWaterPlace();
        private double _progress;

        private void Update()
        {
            if (!_started && GameHost.Instance is { Started: true } host)
            {
                _started = true;
                _dir = Path.GetFullPath(Path.Combine(Paths.Data, Wanted!));
                Directory.CreateDirectory(_dir);
                _progress = Time.realtimeSinceStartupAsDouble;
                StartCoroutine(Run(host));
            }
        }

        private void Progress() => _progress = Time.realtimeSinceStartupAsDouble;

        private IEnumerator Run(GameHost host)
        {
            double deadline = Time.realtimeSinceStartupAsDouble + GameSettings.Int("selftest-timeout", 280);
            bool Late() => Time.realtimeSinceStartupAsDouble > deadline;
            // the walk and the battle have their own limits (the walker's, selftest-timeout); the 5 s watch starts here
            yield return _place.Reach(host, gameObject, Late);
            if (_place.Error != null) { Finish(false, _place.Error); yield break; }
            Progress(); _watching = true;
            var runtime = FallingWaterRuntime.Instance;
            var world = StateView3D.Instance;
            var draw = EffectsRuntime.Instance?.Draw;
            if (runtime == null || world == null || draw == null) { Finish(false, "no falling-water runtime (the Classic look?)"); yield break; }
            string room = world.MapLevel.Trim('/').Replace('/', '-');
            // the view: framed on the falls as the game draws them (Classic first: every listed draw is in the capture)
            runtime.Override = FallingWaterStyle.Classic;
            for (int f = 0; f < 4; f++) { Progress(); yield return null; }
            string view = GameSettings.Arg("falling-water-view") ?? "sheets";
            var ids = view is "all" or "sheets" ? null : new HashSet<string>(view.Split(','), StringComparer.Ordinal);
            var box = FallingWaterPlace.Falls(draw, view == "sheets", ids);
            if (box == null) { Finish(false, $"no listed falls drawn in {room}"); yield break; }
            float zoom = GameSettings.Arg("falling-water-zoom") is { } z && float.TryParse(z, System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out float zz) ? zz : 1;
            FallingWaterPlace.Frame(world, box.Value, zoom);
            // the pictures show the falls, not the windows over them (the battle's tutorial, the HUD): FFXU's own UI
            // is switched off for the rest of the run (the check quits when it is done)
            HideUi();
            _report.AppendLine(FormattableString.Invariant($"{room}: falls box {box.Value.size:F0} at {box.Value.center:F0}, view {view}, zoom {zoom:F2}"));
            int clip = GameSettings.Int("falling-water-clip", 0);
            var taken = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var styleName in (GameSettings.Arg("falling-water-styles") ?? "classic,a,b,c").Split(','))
            {
                // a style may come again (the game's own effects change over a battle: Classic last as well as first);
                // its second pictures are <style>-2
                taken.TryGetValue(styleName, out int times);
                taken[styleName] = ++times;
                string name = times == 1 ? styleName : styleName + "-" + times;
                if (FallingWaterRuntime.ParseStyle(styleName) is not { } style) { Finish(false, "unknown style " + styleName); yield break; }
                runtime.Override = style;
                // the shapes come from the next captures: a moment for them and for the textures
                double settle = Time.realtimeSinceStartupAsDouble + 1.5;
                while (Time.realtimeSinceStartupAsDouble < settle) { Progress(); yield return null; }
                if (style != FallingWaterStyle.Classic && runtime.Shapes.Count == 0) { Finish(false, $"style {name}: no shapes kept"); yield break; }
                _report.AppendLine(FormattableString.Invariant(
                    $"  {name}: {runtime.Shapes.Count} shape(s), {runtime.SheetTriangles} sheet triangles, {runtime.Particles} particles, builds {runtime.Builds}, clock {runtime.Clock:F2} s"));
                if (style != FallingWaterStyle.Classic)
                    foreach (var s in runtime.Shapes.All)
                    {
                        var m = FallingWaterRuntime.Measure(s);
                        _report.AppendLine(FormattableString.Invariant(
                            $"    {s.Id} {s.Part}: {s.Triangles.Count / 3} tris, height {m.Height:F0}, width {m.Width:F0}, scroll {m.Scroll.x:F3},{m.Scroll.y:F3}/s (game {s.Velocity.x:F4},{s.Velocity.y:F4}/update x{s.Measures}), texture {(s.TextureObject != null ? "yes" : "no")}, strength {s.Strength:F3} loop {s.Loop.Count}/{s.LoopFilled}, blend {s.Blend} form {s.Form}, draws {s.Draws}, offered {s.Offered}, out {s.OutOfRange}, unsound {s.Unsound}, recent [{string.Join(" ", s.Recent)}], box {s.Box.min:F0}..{s.Box.max:F0},{s.DrawLog}"));
                    }
                if (style == FallingWaterStyle.Classic) LogCapture(draw);
                if (GameSettings.Arg("falling-water-dump") is { } dump) Dump(draw, runtime, dump, style);
                yield return Shot(name);
                if (clip > 0) yield return Record(name, clip);
            }
            runtime.Override = null;
            world.CloseUp = null;
            Finish(true, "gallery taken");
        }

        /// <summary>The listed draws of the capture shown, as the classic path draws them (for the report).</summary>
        private void LogCapture(EffectDrawView draw)
        {
            var c = draw.Capture;
            var scratch = new int[Math.Max(c.IndexCount, 16)];
            for (int i = 0; i < c.Draws.Count; i++)
            {
                string? id = draw.IdOf(i);
                if (!FallingWaterRules.Effect(id)) continue;
                var d = c.Draws[i];
                int drawn = EffectDrawView.AppendPrimitives(c, d, scratch, 0) / (d.LineList ? 2 : 3);
                var head = new StringBuilder();
                for (int k = 0; k < Math.Min(d.IndexCount, 24); k++) head.Append(c.Indices[d.IndexFirst + k]).Append(' ');
                var look = EffectDrawView.LookOf(d, c.Blends);
                Bounds bb = default; bool any = false;
                for (int k = d.First; k < d.First + d.Vertices && k < c.VertexCount; k++)
                {
                    if (!EffectDrawView.Blendable(c.Positions[k], c.Colours[k]) || c.Colours[k].a <= 0) continue;
                    if (!any) { bb = new Bounds(c.Positions[k], Vector3.zero); any = true; } else bb.Encapsulate(c.Positions[k]);
                }
                if (any) head.Append(FormattableString.Invariant($"| lit min {bb.min:F0} max {bb.max:F0}"));
                double alpha = 0;
                for (int k = 0; k < drawn * 3; k++) alpha += c.Colours[scratch[k]].a;
                head.Append(FormattableString.Invariant($" alpha {(drawn > 0 ? alpha / (drawn * 3) : 0):F3}"));
                _report.AppendLine($"    classic {id} update {c.Update}: {d.Vertices}v {d.IndexCount}i drawn {drawn} pass {d.Pass} test {look.Test} write {look.Write} src {look.Src} dst {look.Dst} op {look.Op} form {look.Form} idx {head}");
            }
        }

        /// <summary>For the checks: every vertex of one effect, as captured (Classic) and as kept (a style).</summary>
        private void Dump(EffectDrawView draw, FallingWaterRuntime runtime, string id, FallingWaterStyle style)
        {
            var sb = new StringBuilder();
            static string V(Vector3 p, Vector2 uv, Color c) =>
                FormattableString.Invariant($"{p.x:F1} {p.y:F1} {p.z:F1} | {uv.x:F3} {uv.y:F3} | {c.r:F2} {c.g:F2} {c.b:F2} {c.a:F3}");
            if (style == FallingWaterStyle.Classic)
            {
                var c = draw.Capture; int n = 0;
                for (int i = 0; i < c.Draws.Count; i++)
                {
                    if (draw.IdOf(i) != id) continue;
                    var d = c.Draws[i];
                    sb.AppendLine($"draw {n++} first {d.First} v {d.Vertices}");
                    for (int k = d.First; k < d.First + d.Vertices && k < c.VertexCount; k++)
                        sb.AppendLine($"{k - d.First}: {V(c.Positions[k], c.Uvs[k], c.Colours[k])}");
                    sb.Append("idx");
                    for (int k = 0; k < d.IndexCount; k++) sb.Append(' ').Append(c.Indices[d.IndexFirst + k]);
                    sb.AppendLine();
                }
            }
            else
                foreach (var s in runtime.Shapes.All)
                {
                    if (s.Effect != id) continue;
                    sb.AppendLine($"shape {s.Id} v {s.Positions.Count}");
                    for (int k = 0; k < s.Positions.Count; k++) sb.AppendLine($"{k}: {V(s.Positions[k], s.Uvs[k], s.Colours[k])}");
                    sb.AppendLine("tri " + string.Join(" ", s.Triangles));
                }
            File.WriteAllText(Path.Combine(_dir, $"dump-{style}.txt"), sb.ToString());
        }

        private void LateUpdate()
        {
            if (_watching && !_done && Time.realtimeSinceStartupAsDouble - _progress > 5) Finish(false, "no progress for 5 s");
        }

        private IEnumerator Shot(string name)
        {
            yield return new WaitForEndOfFrame();
            var rgba = ScreenCapture.CaptureScreenshotAsTexture();
            try
            {
                var rgb = new Texture2D(rgba.width, rgba.height, TextureFormat.RGB24, false);
                rgb.SetPixels32(rgba.GetPixels32()); rgb.Apply();
                File.WriteAllBytes(Path.Combine(_dir, name + ".png"), rgb.EncodeToPNG());
                Destroy(rgb);
            }
            finally { Destroy(rgba); }
            Progress();
            _report.AppendLine($"  picture {name}.png");
        }

        // ---- the clip: every frame at a 60 fps cap, written off the main thread -----------------------------------------

        private readonly ConcurrentQueue<(string Path, byte[] Data, int W, int H)> _pictures = new();
        private int _pending;
        private volatile bool _stopWriter;

        private IEnumerator Record(string name, int seconds)
        {
            string dir = Path.Combine(_dir, name);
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
                Progress();
            }
            double waitUntil = Time.realtimeSinceStartupAsDouble + 20;
            while (Volatile.Read(ref _pending) > 0 && Time.realtimeSinceStartupAsDouble < waitUntil) { Progress(); yield return null; }
            _stopWriter = true;
            writer.Join(5000);
            if (rt != null) { rt.Release(); Destroy(rt); }
            if (small != null) { small.Release(); Destroy(small); }
            Application.targetFrameRate = was;
            QualitySettings.vSyncCount = vsync;
            gaps.Sort();
            double median = gaps.Count > 0 ? gaps[gaps.Count / 2] : 0, p95 = gaps.Count > 0 ? gaps[(int)(gaps.Count * .95)] : 0;
            _report.AppendLine(FormattableString.Invariant(
                $"  clip {name}: {kept} frames in {seconds} s, frame gap median {median:F1} ms, p95 {p95:F1} ms"));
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
            if (StateView3D.Instance is { } w) w.CloseUp = null;
            if (FallingWaterRuntime.Instance is { } r) r.Override = null;
            if (_dir.Length > 0) File.WriteAllText(Path.Combine(_dir, "gallery.txt"), _report.ToString());
            Debug.Log("ffx falling-water gallery:\n" + _report);
            Debug.Log($"ffx selftest: {(pass ? "PASS" : "FAIL")} (falling-water gallery: {why})");
            Application.Quit(pass ? 0 : 1);
        }
    }
}
