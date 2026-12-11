#nullable enable
using System;
using System.Collections;
using System.Globalization;
using System.IO;
using System.Text;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;

namespace FFXU.Runtime.Looks.ScreenPasses
{
    /// <summary>
    /// <c>--screen-bench=FILE</c>: the screen passes' GPU cost on any field (a <c>--devsave</c>), the game held, vsync
    /// off. Each phase runs <c>--screen-bench-seconds</c> (5) after a second to settle:
    /// <list type="bullet">
    /// <item>none; the transition's field copy at the game's glass size (the default, every field frame), and at the
    /// picture's size;</item>
    /// <item>the flashback filter in each look, drawn from a stand-in of the game's state (its three full-screen
    /// layers as the game drew them at full strength in room 165: grain, sepia, vignette);</item>
    /// <item>eight copies a frame of a window-sized and of a 3840×2160 picture in the camera's colour format (the
    /// copy's own cost, measured where one copy is lost in the noise, and at 4K, which test-box's 1920×1080 screen cannot
    /// open as a window);</item>
    /// <item>none again.</item>
    /// </list>
    /// The transition itself is timed by <c>--selftest-shatter</c> (its frames against the field's before it).
    /// </summary>
    internal sealed class ScreenBench : MonoBehaviour
    {
        private const int Copies = 8;
        private ScreenPassesRuntime _runtime = null!;
        private string _file = "";

        internal static void Install(ScreenPassesRuntime runtime)
        {
            if (GameSettings.Arg("screen-bench") is not { } file) return;
            var bench = runtime.gameObject.AddComponent<ScreenBench>();
            bench._runtime = runtime;
            bench._file = file;
        }

        private void Start() => StartCoroutine(Run());

        private enum Kind { None, CopyGlass, CopyFull, DreamClassic, DreamRemastered, Blit4KGlass, Blit4K }

        private IEnumerator Run()
        {
            double deadline = Time.realtimeSinceStartupAsDouble + GameSettings.Int("selftest-timeout", 200);
            while (Time.realtimeSinceStartupAsDouble < deadline && (GameHost.Instance is not { Started: true } h || h.View.Current is not { } s0 || !s0.World.PlayerControl || s0.World.MapChange || s0.World.Battle))
                yield return null;
            var host = GameHost.Instance;
            if (host?.Game == null || Time.realtimeSinceStartupAsDouble >= deadline) { Finish(false, "no field with the player's control in time"); yield break; }
            for (double t0 = Time.realtimeSinceStartupAsDouble; Time.realtimeSinceStartupAsDouble - t0 < 2;) yield return null;
            host.Game.SetPaused(true);
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = -1;
            // the stand-in dream: the game's layers at full strength (run 8, room 165, update 974)
            var full = new Rect(0, 0, DreamFilter.ScreenWidth, DreamFilter.ScreenHeight);
            byte[] dream = DreamFilter.Encode(974, 0, 165,
                (full, new Color32(0xbe, 0xbe, 0xbe, 0x1e), DreamFilter.Texture.Noise),
                (full, new Color32(0xba, 0x9e, 0x55, 0x5a), DreamFilter.Texture.None),
                (full, new Color32(0x80, 0x80, 0x80, 0xc8), DreamFilter.Texture.Vignette));
            // the classic look reads the game's textures first
            _runtime.DreamOverride = dream; _runtime.ForcedClassic = true;
            for (double t0 = Time.realtimeSinceStartupAsDouble; !_runtime.TexturesReady && Time.realtimeSinceStartupAsDouble - t0 < 15;) yield return null;
            _runtime.DreamOverride = null; _runtime.ForcedClassic = null;
            bool textures = _runtime.TexturesReady;

            var gpu = ProfilerRecorder.StartNew(ProfilerCategory.Render, "GPU Frame Time");
            var timings = new FrameTiming[1];
            float seconds = GameSettings.Int("screen-bench-seconds", 5);
            (string Name, Kind Kind)[] phases =
            {
                ("none", Kind.None), ($"copy at glass size", Kind.CopyGlass), ("copy at full size", Kind.CopyFull),
                ("dream classic", Kind.DreamClassic), ("dream remastered", Kind.DreamRemastered),
                ($"blit 3840x2160 to {ShatterCopy.GlassWidth}x{ShatterCopy.GlassHeight} x{Copies}", Kind.Blit4KGlass), ($"blit 3840x2160 x{Copies}", Kind.Blit4K),
                ("none again", Kind.None),
            };
            var gpuMs = new double[phases.Length];
            var frameMs = new double[phases.Length];
            var copies = new int[phases.Length];
            var report = new StringBuilder("{\n");
            var format = _runtime.FrameFormat != GraphicsFormat.None ? _runtime.FrameFormat : GraphicsFormat.B10G11R11_UFloatPack32;
            report.Append(string.Format(CultureInfo.InvariantCulture, "  \"gpu\": \"{0}\", \"api\": \"{1}\", \"width\": {2}, \"height\": {3}, \"textures\": {4},\n  \"phases\": [\n",
                SystemInfo.graphicsDeviceName, SystemInfo.graphicsDeviceType, Screen.width, Screen.height, textures ? "true" : "false"));
            RenderTexture? dstW = null, src4 = null, dst4 = null;
            Texture2D? noise = null;
            var cmd = new CommandBuffer { name = "FFXU screen bench copies" };
            try
            {
                for (int p = 0; p < phases.Length; p++)
                {
                    var kind = phases[p].Kind;
                    _runtime.Copy.Current = kind switch { Kind.CopyGlass => ShatterCopy.Mode.Glass, Kind.CopyFull => ShatterCopy.Mode.Full, _ => ShatterCopy.Mode.Off };
                    _runtime.DreamOverride = kind is Kind.DreamClassic or Kind.DreamRemastered ? dream : null;
                    _runtime.ForcedClassic = kind == Kind.DreamRemastered ? false : true;
                    if (_runtime.FrameFormat != GraphicsFormat.None) format = _runtime.FrameFormat;
                    RenderTexture? src = null, dst = null;
                    if (kind is Kind.Blit4KGlass or Kind.Blit4K)
                    {
                        noise ??= Noise();
                        src4 ??= Target(3840, 2160, format, noise);
                        if (kind == Kind.Blit4KGlass) { dstW ??= Target(ShatterCopy.GlassWidth, ShatterCopy.GlassHeight, format, null); dst = dstW; }
                        else { dst4 ??= Target(3840, 2160, format, null); dst = dst4; }
                        src = src4;
                    }
                    void Blits()
                    {
                        if (src == null || dst == null) return;
                        cmd.Clear();
                        for (int i = 0; i < Copies; i++) cmd.Blit(src, dst);
                        Graphics.ExecuteCommandBuffer(cmd);
                    }
                    for (float t = 0; t < 1f; t += Time.unscaledDeltaTime) { Blits(); yield return null; }
                    int copiesBefore = _runtime.CopiesMade;
                    double sum = 0; int n = 0, frames = 0;
                    double start = Time.realtimeSinceStartupAsDouble;
                    while (Time.realtimeSinceStartupAsDouble - start < seconds)
                    {
                        Blits();
                        yield return null;
                        frames++;
                        double g = gpu.Valid && gpu.LastValue > 0 ? gpu.LastValue * 1e-6 : 0;
                        if (g <= 0) { FrameTimingManager.CaptureFrameTimings(); if (FrameTimingManager.GetLatestTimings(1, timings) > 0) g = timings[0].gpuFrameTime; }
                        if (g > 0) { sum += g; n++; }
                    }
                    gpuMs[p] = n > 0 ? sum / n : -1;
                    frameMs[p] = (Time.realtimeSinceStartupAsDouble - start) / Math.Max(frames, 1) * 1000;
                    copies[p] = _runtime.CopiesMade - copiesBefore;
                    report.Append(string.Format(CultureInfo.InvariantCulture, "    {{\"phase\": \"{0}\", \"gpu_ms\": {1:F4}, \"frame_ms\": {2:F4}, \"fps\": {3:F1}, \"frames\": {4}, \"field_copies\": {5}}}{6}\n",
                        phases[p].Name, gpuMs[p], frameMs[p], 1000 / Math.Max(frameMs[p], 1e-6), frames, copies[p], p + 1 < phases.Length ? "," : ""));
                    Debug.Log(string.Format(CultureInfo.InvariantCulture, "ffxu screen bench: {0}: GPU {1:F3} ms, frame {2:F3} ms ({3:F0} fps), field copies {4} in {5} frames",
                        phases[p].Name, gpuMs[p], frameMs[p], 1000 / Math.Max(frameMs[p], 1e-6), copies[p], frames));
                }
            }
            finally
            {
                gpu.Dispose();
                cmd.Release();
                foreach (var rt in new[] { dstW, src4, dst4 }) if (rt != null) { rt.Release(); Destroy(rt); }
                if (noise != null) Destroy(noise);
                _runtime.DreamOverride = null; _runtime.ForcedClassic = null;
                _runtime.Copy.Current = ShatterCopy.Parse(GameSettings.Arg("shatter-copy"));
                host.Game.SetPaused(false);
            }
            double none = (gpuMs[0] + gpuMs[^1]) / 2;
            double Per(int p) => (gpuMs[p] - none) / Copies;
            string summary = string.Format(CultureInfo.InvariantCulture,
                "against none {0:F3} ms at {8}x{9}: field copy at glass size {1:+0.000;-0.000} ms ({2} copies), at full size {3:+0.000;-0.000} ms ({4} copies), dream classic {5:+0.000;-0.000} ms, remastered {6:+0.000;-0.000} ms; one 3840x2160 copy {7:F4} ms to 1280x720, {10:F4} ms at full size ({11}); slowest phase {12:F0} fps",
                none, gpuMs[1] - none, copies[1], gpuMs[2] - none, copies[2], gpuMs[3] - none, gpuMs[4] - none, Per(5), Screen.width, Screen.height, Per(6), format,
                1000 / Math.Max(Max(frameMs, 0, 5), 1e-6));
            report.Append(string.Format(CultureInfo.InvariantCulture,
                "  ],\n  \"none_gpu_ms\": {0:F4}, \"copy_glass_ms\": {1:F4}, \"copy_full_ms\": {2:F4}, \"dream_classic_ms\": {3:F4}, \"dream_remastered_ms\": {4:F4}, \"copy_4k_to_glass_ms\": {5:F4}, \"copy_4k_ms\": {6:F4}, \"format\": \"{7}\"\n}}\n",
                none, gpuMs[1] - none, gpuMs[2] - none, gpuMs[3] - none, gpuMs[4] - none, Per(5), Per(6), format));
            string file = Path.GetFullPath(_file);
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, report.ToString());
            bool valid = AllRead(gpuMs);
            Finish(valid && textures && copies[1] > 0, (valid ? "" : "no GPU time read; ") + (textures ? "" : "the game's dream textures did not read; ") + (copies[1] > 0 ? "" : "the field was never copied; ") + summary);
        }

        private static bool AllRead(double[] ms) { foreach (var m in ms) if (m <= 0) return false; return true; }

        private static double Max(double[] ms, int from, int to)
        {
            double m = 0;
            for (int i = from; i <= to; i++) m = Math.Max(m, ms[i]);
            return m;
        }

        private static Texture2D Noise()
        {
            var t = new Texture2D(256, 256, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Repeat, name = "bench noise" };
            var px = new Color32[256 * 256];
            var rng = new System.Random(23);
            for (int i = 0; i < px.Length; i++) px[i] = new Color32((byte)rng.Next(256), (byte)rng.Next(256), (byte)rng.Next(256), 255);
            t.SetPixels32(px);
            t.Apply(false, true);
            return t;
        }

        /// <summary>A picture to copy (filled with fine noise, so a compressed target cannot copy it as one colour).</summary>
        private static RenderTexture Target(int w, int h, GraphicsFormat format, Texture? fill)
        {
            var rt = new RenderTexture(w, h, 0, format) { name = $"bench {w}x{h}" };
            rt.Create();
            if (fill != null) Graphics.Blit(fill, rt, new Vector2(w / 256f, h / 256f), Vector2.zero);
            return rt;
        }

        private void Finish(bool pass, string why)
        {
            Debug.Log($"ffx selftest screen bench: {(pass ? "PASS" : "FAIL")} ({why})");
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
