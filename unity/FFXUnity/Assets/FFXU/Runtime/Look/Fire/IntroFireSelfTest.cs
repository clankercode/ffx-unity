// FFXU (lane B59, intro-fire): self-test, still/60fps clip capture, and exclusive GPU cost benchmark
// for the opening black fade + credits, sped-up fire smoothness, Remastered fire look, and opening pyreflies.
#nullable enable
using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using FFXU.Runtime.Effects;
using FFXU.Runtime.Effects.Remaster;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;

namespace FFXU.Runtime.Looks.Fire
{
    internal sealed class IntroFireSelfTest : MonoBehaviour
    {
        private const int CampfireMap = 0x15d;

        private string? _outDir;
        private string? _clipMode;
        private string? _benchFile;
        private bool _done;

        private readonly ConcurrentQueue<(string Path, byte[] Pixels, int Width, int Height)> _queue =
            new ConcurrentQueue<(string, byte[], int, int)>();
        private readonly AutoResetEvent _wake = new AutoResetEvent(false);
        private readonly bool _flip = SystemInfo.graphicsUVStartsAtTop;
        private Thread? _encoder;
        private volatile bool _stop;
        private int _pending;

        internal static void Install(FireRuntime runtime)
        {
            string? dir = GameSettings.Arg("selftest-intro-fire");
            string? bench = GameSettings.Arg("intro-fire-bench");
            if (string.IsNullOrEmpty(dir) && string.IsNullOrEmpty(bench)) return;
            var test = runtime.gameObject.AddComponent<IntroFireSelfTest>();
            test._outDir = string.IsNullOrEmpty(dir) ? null : Path.GetFullPath(Path.Combine(Paths.Data, dir));
            test._clipMode = GameSettings.Arg("intro-clip-mode");
            test._benchFile = string.IsNullOrEmpty(bench) ? null : Path.GetFullPath(Path.Combine(Paths.Data, bench));
        }

        private void Start() => StartCoroutine(Run());

        private void OnDestroy()
        {
            _stop = true;
            _wake.Set();
        }

        private static void HideHudOverlays()
        {
            foreach (var o in FindObjectsByType<StateOverlay>(FindObjectsSortMode.None)) o.enabled = false;
            foreach (var o in FindObjectsByType<FpsOverlay>(FindObjectsSortMode.None)) o.enabled = false;
        }

        private IEnumerator Run()
        {
            double deadline = Time.realtimeSinceStartupAsDouble + GameSettings.Int("selftest-timeout", 180);
            bool Late() => Time.realtimeSinceStartupAsDouble > deadline;

            while (!Late() && (GameHost.Instance is not { Started: true } h || h.View.Current == null))
                yield return null;
            var host = GameHost.Instance;
            if (host?.Game == null || Late()) { Finish(false, "game never started"); yield break; }

            HideHudOverlays();
            if (_outDir != null) Directory.CreateDirectory(_outDir);

            // Wait for map 0x15d (opening campfire) to load and settle.
            while (!Late())
            {
                var s = host.View.Current;
                var w = StateView3D.Instance;
                if (s != null && s.World.Map == CampfireMap && !s.World.MapChange && w != null && w.MapLevel == s.World.Level && w.ModelsPending == 0)
                    break;
                yield return null;
            }
            if (Late()) { Finish(false, $"never reached map 0x15d (at map {host.View.Current?.World.Map})"); yield break; }

            var effects = EffectsRuntime.Instance;
            var fireRt = FireRuntime.Instance;
            if (effects == null || fireRt == null) { Finish(false, "EffectsRuntime or FireRuntime missing"); yield break; }

            // Mode A: Exclusive GPU cost benchmark on the campfire scene.
            if (!string.IsNullOrEmpty(_benchFile))
            {
                while (!Late() && (host.View.Current!.World.EventFrame < 500 || effects.Fade.OverlayBlackAlpha > 0.01f))
                    yield return null;
                if (Late()) { Finish(false, "never passed opening black fade for benchmark"); yield break; }
                yield return RunBench(host, fireRt);
                Finish(true, $"bench written to {_benchFile}");
                yield break;
            }

            // Mode B: 60 fps clip capture (fire x1/x2, or opening pyreflies classic/remaster).
            if (!string.IsNullOrEmpty(_clipMode))
            {
                _encoder = new Thread(EncodeLoop) { IsBackground = true, Name = "intro-fire clip encoder" };
                _encoder.Start();
                if (_clipMode == "fire")
                    yield return CaptureFireClips(host, effects, Late);
                else if (_clipMode == "pyreflies")
                    yield return CapturePyrefliesClip(host, effects, Late);
                else
                {
                    Finish(false, $"unknown --intro-clip-mode={_clipMode}");
                    yield break;
                }
                double drainEnd = Time.realtimeSinceStartupAsDouble + 60.0;
                while (_pending > 0 && Time.realtimeSinceStartupAsDouble < drainEnd) yield return null;
                Finish(true, $"clip mode {_clipMode} complete in {_outDir}");
                yield break;
            }

            // Mode C: Stills verification (black + credits, halfway fade, fire before/after, pyreflies before/after).
            yield return CaptureStills(host, effects, fireRt, Late);
        }

        private IEnumerator CaptureStills(GameHost host, EffectsRuntime effects, FireRuntime fireRt, Func<bool> late)
        {
            // 1. Black overlay + title-card credits (EF >= 55 while OverlayBlackAlpha >= 0.95 and credits present).
            while (!late())
            {
                var s = host.View.Current!;
                if (s.World.EventFrame >= 55 && effects.Fade.OverlayBlackAlpha >= 0.95f && effects.Fade.Ui2dDrawCount >= 2 && (fireRt.Ui2d?.FramesDrawn ?? 0) >= 3)
                    break;
                yield return null;
            }
            if (late()) { Finish(false, $"black+credits never appeared (ef={host.View.Current?.World.EventFrame}, alpha={effects.Fade.OverlayBlackAlpha:F2}, ui2d={effects.Fade.Ui2dDrawCount})"); yield break; }
            Color32 blackMean = default;
            uint efBlack = host.View.Current!.World.EventFrame;
            yield return CapturePng("01-black-credits.png", c => blackMean = c);
            Debug.Log($"ffxu intro-fire: 01-black-credits ef={efBlack} alpha={effects.Fade.OverlayBlackAlpha:F3} ui2d={effects.Fade.Ui2dDrawCount} mean={blackMean.r}/{blackMean.g}/{blackMean.b}");

            // 2. Halfway faded black overlay (OverlayBlackAlpha ~ 0.50, around EF=315).
            while (!late())
            {
                var s = host.View.Current!;
                if (s.World.EventFrame >= 280 && effects.Fade.OverlayBlackAlpha > 0.35f && effects.Fade.OverlayBlackAlpha <= 0.54f)
                    break;
                yield return null;
            }
            if (late()) { Finish(false, $"halfway fade never reached (ef={host.View.Current?.World.EventFrame}, alpha={effects.Fade.OverlayBlackAlpha:F2})"); yield break; }
            Color32 halfMean = default;
            uint efHalf = host.View.Current!.World.EventFrame;
            yield return CapturePng("02-halfway-fade.png", c => halfMean = c);
            Debug.Log($"ffxu intro-fire: 02-halfway-fade ef={efHalf} alpha={effects.Fade.OverlayBlackAlpha:F3} ui2d={effects.Fade.Ui2dDrawCount} mean={halfMean.r}/{halfMean.g}/{halfMean.b}");

            // 3. Wait for clear campfire + party + pyreflies view (EF >= 560, black cover completely gone).
            while (!late())
            {
                var s = host.View.Current!;
                if (s.World.EventFrame >= 560 && effects.Fade.OverlayBlackAlpha <= 0.01f)
                    break;
                yield return null;
            }
            if (late()) { Finish(false, "never reached clear campfire view"); yield break; }

            // Pause at the exact same moment to take before/after stills.
            host.Game!.SetPaused(true);
            uint efCamp = host.View.Current!.World.EventFrame;
            for (int i = 0; i < 4; i++) yield return null;

            // Fire OFF (--fire=off before picture) + Pyreflies Classic
            FireLook.Override = false;
            EffectReplacements.SetEnabled(FireLook.Setting, false);
            EffectReplacements.SetEnabled(RemasterRuntime.PyrefliesSetting, false);
            for (int i = 0; i < 5; i++) yield return null;
            Color32 fireBefore = default;
            yield return CapturePng("03-fire-before.png", c => fireBefore = c);

            // Fire ON (Remastered campfire + warm light), Pyreflies Classic (isolates fire diff)
            FireLook.Override = true;
            EffectReplacements.SetEnabled(FireLook.Setting, true);
            for (int i = 0; i < 5; i++) yield return null;
            Color32 fireAfter = default;
            yield return CapturePng("04-fire-after.png", c => fireAfter = c);

            // Fire ON + Pyreflies Remastered (full Remastered opening)
            EffectReplacements.SetEnabled(RemasterRuntime.PyrefliesSetting, true);
            // Unpause briefly for 20 frames so PyreSmoke renders active rising trails cleanly, then pause again
            host.Game.SetPaused(false);
            for (int i = 0; i < 20; i++) yield return null;
            host.Game.SetPaused(true);
            for (int i = 0; i < 4; i++) yield return null;
            Color32 pyreAfter = default;
            yield return CapturePng("05-remaster-full.png", c => pyreAfter = c);

            FireLook.Override = null;
            host.Game.SetPaused(false);

            bool blackIsDark = (blackMean.r + blackMean.g + blackMean.b) / 3 < 30;
            bool halfIsBrighter = (halfMean.r + halfMean.g + halfMean.b) > (blackMean.r + blackMean.g + blackMean.b) + 3;
            bool fireDrawn = (fireRt.Fire?.FlamePassFrames ?? 0) > 0 && (fireRt.Fire?.LightPassFrames ?? 0) > 0;
            Debug.Log($"ffxu intro-fire: stills summary efCamp={efCamp} blackMean={blackMean.r}/{blackMean.g}/{blackMean.b} halfMean={halfMean.r}/{halfMean.g}/{halfMean.b} fireBefore={fireBefore.r}/{fireBefore.g}/{fireBefore.b} fireAfter={fireAfter.r}/{fireAfter.g}/{fireAfter.b} pyreAfter={pyreAfter.r}/{pyreAfter.g}/{pyreAfter.b} flamePasses={fireRt.Fire?.FlamePassFrames} lightPasses={fireRt.Fire?.LightPassFrames}");

            if (!blackIsDark) { Finish(false, $"black overlay was not dark (mean={blackMean.r}/{blackMean.g}/{blackMean.b})"); yield break; }
            if (!fireDrawn) { Finish(false, "Remastered fire passes did not draw"); yield break; }
            Finish(true, $"black ef={efBlack} dark={blackIsDark}, halfway ef={efHalf} brighter={halfIsBrighter}, fire passes={fireRt.Fire?.FlamePassFrames}/{fireRt.Fire?.LightPassFrames}");
        }

        private IEnumerator CaptureFireClips(GameHost host, EffectsRuntime effects, Func<bool> late)
        {
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = 60;
            int framesPerClip = GameSettings.Int("intro-clip-frames", 240); // 4 seconds at 60 fps
            int scale = Math.Max(1, GameSettings.Int("intro-clip-scale", 1));

            while (!late() && (host.View.Current!.World.EventFrame < 480 || effects.Fade.OverlayBlackAlpha > 0.01f))
                yield return null;
            if (late()) { Finish(false, "timed out waiting for campfire clip start"); yield break; }

            host.Game!.SetSpeed(1.0);
            for (int i = 0; i < 15; i++) yield return null;
            yield return RecordFrames(Path.Combine(_outDir!, "fire-x1"), framesPerClip, scale);

            host.Game.SetSpeed(2.0);
            for (int i = 0; i < 15; i++) yield return null;
            yield return RecordFrames(Path.Combine(_outDir!, "fire-x2"), framesPerClip, scale);

            host.Game.SetSpeed(1.0);
        }

        private IEnumerator CapturePyrefliesClip(GameHost host, EffectsRuntime effects, Func<bool> late)
        {
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = 60;
            int startEf = GameSettings.Int("intro-clip-start-ef", 460);
            int framesPerClip = GameSettings.Int("intro-clip-frames", 300); // 5 seconds at 60 fps
            int scale = Math.Max(1, GameSettings.Int("intro-clip-scale", 1));

            while (!late() && host.View.Current!.World.EventFrame < (uint)startEf)
                yield return null;
            if (late()) { Finish(false, $"timed out waiting for ef={startEf}"); yield break; }

            uint actualEf = host.View.Current!.World.EventFrame;
            Debug.Log($"ffxu intro-fire: recording pyreflies clip at ef={actualEf}, pyrefliesOn={EffectReplacements.IsEnabled(RemasterRuntime.PyrefliesSetting)}, fireOn={FireLook.On}");
            yield return RecordFrames(Path.Combine(_outDir!, "pyreflies"), framesPerClip, scale);
            Debug.Log($"ffxu intro-fire: finished pyreflies clip at ef={host.View.Current!.World.EventFrame}");
        }

        private IEnumerator RecordFrames(string dir, int count, int scale)
        {
            Directory.CreateDirectory(dir);
            RenderTexture? rt = null;
            RenderTexture? small = null;
            double t0 = Time.realtimeSinceStartupAsDouble;
            try
            {
                for (int f = 0; f < count; f++)
                {
                    yield return new WaitForEndOfFrame();
                    int w = Screen.width, h = Screen.height;
                    if (rt == null || rt.width != w || rt.height != h)
                    {
                        if (rt != null) { rt.Release(); Destroy(rt); }
                        if (small != null) { small.Release(); Destroy(small); }
                        rt = new RenderTexture(w, h, 0, RenderTextureFormat.ARGB32);
                        small = new RenderTexture(Mathf.Max(w / scale, 1), Mathf.Max(h / scale, 1), 0, RenderTextureFormat.ARGB32);
                    }
                    ScreenCapture.CaptureScreenshotIntoRenderTexture(rt);
                    Graphics.Blit(rt, small);
                    string path = Path.Combine(dir, $"{f:0000}.jpg");
                    int sw = small!.width, sh = small.height;
                    Interlocked.Increment(ref _pending);
                    AsyncGPUReadback.Request(small, 0, TextureFormat.RGBA32, r =>
                    {
                        if (r.hasError) { Interlocked.Decrement(ref _pending); return; }
                        _queue.Enqueue((path, r.GetData<byte>().ToArray(), sw, sh));
                        _wake.Set();
                    });
                }
            }
            finally
            {
                if (rt != null) { rt.Release(); Destroy(rt); }
                if (small != null) { small.Release(); Destroy(small); }
            }
            double elapsed = Time.realtimeSinceStartupAsDouble - t0;
            Debug.Log(string.Format(CultureInfo.InvariantCulture, "ffxu intro-fire: recorded {0} frames to {1} in {2:F2}s ({3:F1} fps)", count, dir, elapsed, count / Math.Max(elapsed, 1e-4)));
        }

        private IEnumerator CapturePng(string name, Action<Color32> onMean)
        {
            yield return new WaitForEndOfFrame();
            var tex = ScreenCapture.CaptureScreenshotAsTexture();
            var px = tex.GetPixels32();
            int w = tex.width, h = tex.height;
            long r = 0, g = 0, b = 0, n = 0;
            for (int y = h / 10; y < h * 9 / 10; y += 2)
                for (int x = w / 10; x < w * 9 / 10; x += 2)
                {
                    var c = px[y * w + x];
                    r += c.r; g += c.g; b += c.b; n++;
                }
            onMean(n > 0 ? new Color32((byte)(r / n), (byte)(g / n), (byte)(b / n), 255) : default);
            if (_outDir != null)
            {
                var rgb = new Texture2D(w, h, TextureFormat.RGB24, false);
                rgb.SetPixels32(px);
                rgb.Apply();
                File.WriteAllBytes(Path.Combine(_outDir, name), rgb.EncodeToPNG());
                Destroy(rgb);
            }
            Destroy(tex);
        }

        private IEnumerator RunBench(GameHost host, FireRuntime fireRt)
        {
            host.Game!.SetPaused(true);
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = -1;
            float seconds = GameSettings.Int("intro-bench-seconds", 6);

            using var recMain = ProfilerRecorder.StartNew(ProfilerCategory.Internal, "Main Thread");
            using var recWaitPresent = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Gfx.WaitForPresentOnGfxThread");
            using var recWaitFps = ProfilerRecorder.StartNew(ProfilerCategory.Internal, "WaitForTargetFPS");
            using var recRender = ProfilerRecorder.StartNew(ProfilerCategory.Internal, "Render Thread");
            using var recGpu = ProfilerRecorder.StartNew(ProfilerCategory.Render, "GPU Frame Time");

            (string Name, bool FireOn)[] phases =
            {
                ("fire_off", false),
                ("fire_on", true),
                ("fire_off_again", false),
            };

            var sb = new StringBuilder();
            sb.Append("{\n");
            sb.Append(string.Format(CultureInfo.InvariantCulture,
                "  \"gpu\": \"{0}\", \"api\": \"{1}\", \"width\": {2}, \"height\": {3},\n  \"phases\": [\n",
                SystemInfo.graphicsDeviceName, SystemInfo.graphicsDeviceType, Screen.width, Screen.height));

            var mainSamples = new List<double>(4096);
            var renderSamples = new List<double>(4096);
            var gpuSamples = new List<double>(4096);

            double[] gpuMeans = new double[phases.Length];
            double[] mainMeans = new double[phases.Length];
            double[] renderMeans = new double[phases.Length];

            for (int p = 0; p < phases.Length; p++)
            {
                FireLook.Override = phases[p].FireOn;
                EffectReplacements.SetEnabled(FireLook.Setting, phases[p].FireOn);
                // 1.5s warmup
                for (double t0 = Time.realtimeSinceStartupAsDouble; Time.realtimeSinceStartupAsDouble - t0 < 1.5;)
                    yield return null;

                mainSamples.Clear();
                renderSamples.Clear();
                gpuSamples.Clear();
                int frames = 0;
                double start = Time.realtimeSinceStartupAsDouble;
                while (Time.realtimeSinceStartupAsDouble - start < seconds)
                {
                    yield return null;
                    frames++;
                    if (recMain.Valid && recMain.LastValue > 0)
                    {
                        double mainMs = recMain.LastValue * 1e-6;
                        double waitP = recWaitPresent.Valid && recWaitPresent.LastValue > 0 ? recWaitPresent.LastValue * 1e-6 : 0.0;
                        double waitF = recWaitFps.Valid && recWaitFps.LastValue > 0 ? recWaitFps.LastValue * 1e-6 : 0.0;
                        mainSamples.Add(Math.Max(0.0, mainMs - waitP - waitF));
                    }
                    if (recRender.Valid && recRender.LastValue > 0)
                        renderSamples.Add(recRender.LastValue * 1e-6);
                    if (recGpu.Valid && recGpu.LastValue > 0)
                        gpuSamples.Add(recGpu.LastValue * 1e-6);
                }

                Stats(mainSamples, out double mMean, out double mP95, out double mP99);
                Stats(renderSamples, out double rMean, out double rP95, out double rP99);
                Stats(gpuSamples, out double gMean, out double gP95, out double gP99);
                mainMeans[p] = mMean;
                renderMeans[p] = rMean;
                gpuMeans[p] = gMean;

                sb.Append(string.Format(CultureInfo.InvariantCulture,
                    "    {{\"phase\": \"{0}\", \"frames\": {1}, \"main_work_ms\": {{\"mean\": {2:F4}, \"p95\": {3:F4}, \"p99\": {4:F4}}}, \"render_ms\": {{\"mean\": {5:F4}, \"p95\": {6:F4}, \"p99\": {7:F4}}}, \"gpu_ms\": {{\"mean\": {8:F4}, \"p95\": {9:F4}, \"p99\": {10:F4}}}}}{11}\n",
                    phases[p].Name, frames, mMean, mP95, mP99, rMean, rP95, rP99, gMean, gP95, gP99, p + 1 < phases.Length ? "," : ""));
                Debug.Log(string.Format(CultureInfo.InvariantCulture,
                    "ffxu intro-fire bench {0}: frames={1} mainWork={2:F3}/{3:F3}/{4:F3}ms render={5:F3}/{6:F3}/{7:F3}ms gpu={8:F3}/{9:F3}/{10:F3}ms (mean/p95/p99)",
                    phases[p].Name, frames, mMean, mP95, mP99, rMean, rP95, rP99, gMean, gP95, gP99));
            }

            double baseMain = 0.5 * (mainMeans[0] + mainMeans[2]);
            double baseRender = 0.5 * (renderMeans[0] + renderMeans[2]);
            double baseGpu = 0.5 * (gpuMeans[0] + gpuMeans[2]);
            sb.Append(string.Format(CultureInfo.InvariantCulture,
                "  ],\n  \"delta_main_work_ms\": {0:F4}, \"delta_render_ms\": {1:F4}, \"delta_gpu_ms\": {2:F4}\n}}\n",
                mainMeans[1] - baseMain, renderMeans[1] - baseRender, gpuMeans[1] - baseGpu));
            Debug.Log(string.Format(CultureInfo.InvariantCulture,
                "ffxu intro-fire bench delta (fire_on - avg(fire_off)): mainWork={0:+0.000;-0.000}ms render={1:+0.000;-0.000}ms gpu={2:+0.000;-0.000}ms",
                mainMeans[1] - baseMain, renderMeans[1] - baseRender, gpuMeans[1] - baseGpu));

            Directory.CreateDirectory(Path.GetDirectoryName(_benchFile!)!);
            File.WriteAllText(_benchFile!, sb.ToString());
            FireLook.Override = null;
            host.Game.SetPaused(false);
        }

        private static void Stats(List<double> samples, out double mean, out double p95, out double p99)
        {
            if (samples.Count == 0) { mean = p95 = p99 = -1; return; }
            samples.Sort();
            double sum = 0;
            for (int i = 0; i < samples.Count; i++) sum += samples[i];
            mean = sum / samples.Count;
            p95 = samples[Math.Min(samples.Count - 1, (int)(samples.Count * 0.95))];
            p99 = samples[Math.Min(samples.Count - 1, (int)(samples.Count * 0.99))];
        }

        private void EncodeLoop()
        {
            while (!_stop || !_queue.IsEmpty)
            {
                _wake.WaitOne(250);
                while (_queue.TryDequeue(out var item))
                {
                    try
                    {
                        if (_flip) FlipRows(item.Pixels, item.Width * 4, item.Height);
                        var jpg = ImageConversion.EncodeArrayToJPG(item.Pixels, GraphicsFormat.R8G8B8A8_UNorm, (uint)item.Width, (uint)item.Height, 0, 92);
                        File.WriteAllBytes(item.Path, jpg);
                    }
                    catch (Exception e) { Debug.LogWarning($"ffxu intro-fire: {item.Path}: {e.Message}"); }
                    Interlocked.Decrement(ref _pending);
                }
            }
        }

        private static void FlipRows(byte[] pixels, int stride, int rows)
        {
            var row = new byte[stride];
            for (int top = 0, bottom = rows - 1; top < bottom; top++, bottom--)
            {
                Buffer.BlockCopy(pixels, top * stride, row, 0, stride);
                Buffer.BlockCopy(pixels, bottom * stride, pixels, top * stride, stride);
                Buffer.BlockCopy(row, 0, pixels, bottom * stride, stride);
            }
        }

        private void Finish(bool pass, string why)
        {
            if (_done) return;
            _done = true;
            _stop = true;
            _wake.Set();
            Debug.Log($"ffx selftest intro-fire: {(pass ? "PASS" : "FAIL")} ({why})");
            StartCoroutine(QuitSoon(pass));
        }

        private static IEnumerator QuitSoon(bool pass)
        {
            yield return new WaitForEndOfFrame();
            yield return null;
            Application.Quit(pass ? 0 : 1);
        }
    }
}
