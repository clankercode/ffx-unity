// FFXU (lane B57, blob-shadows): visual checks, 60 fps walk clip, and per-frame work cost measurement on the real game.
#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Unity.Collections;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.Rendering;

namespace FFXU.Runtime.Looks
{
    /// <summary>
    /// <c>--selftest-ground-shadows --devsave=7 --assume-focus [--gs-shots=DIR] [--gs-walk=S] [--gs-cost=S]</c>:
    /// <list type="number">
    /// <item>Classic (<c>--look=classic</c>): held at Besaid beach, captures <c>classic-on.png</c> (ground shadows on)
    /// and <c>classic-off.png</c> (ground shadows suppressed at the same update) and verifies visible pixels changed.</item>
    /// <item>Remastered (no <c>--look=classic</c>): held at Besaid beach, captures <c>remastered-off.png</c> (Shadows
    /// Off, ground shadows active) and <c>remastered-high.png</c> (Shadows High, 0 ground-shadow boxes drawn and
    /// real-time shadows active).</item>
    /// <item><c>--gs-walk=S</c>: 60 fps walk clip on the beach so the ground shadow follows the feet.</item>
    /// <item><c>--gs-cost=S</c>: uncapped A/B cost measurement on test-box (<c>--exclusive</c>), reporting per-frame work
    /// (main thread minus waits, render thread, GPU; mean and p95) alongside frame gap, Classic off vs on.</item>
    /// </list>
    /// Fails immediately if any step stalls for 5 s.
    /// </summary>
    [DefaultExecutionOrder(1100)]
    internal sealed class GroundShadowSelfTest : MonoBehaviour
    {
        private const double StallSeconds = 5;
        private string _dir = "";
        private string _where = "starting";
        private double _progress;
        private bool _finish;
        private Keyboard? _keys;
        private readonly List<string> _failures = new List<string>();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (GameSettings.Flag("selftest-ground-shadows"))
                new GameObject("Ground shadow check").AddComponent<GroundShadowSelfTest>();
        }

        private void Start()
        {
            string dir = GameSettings.Arg("gs-shots") ?? "gs-shots";
            _dir = Path.GetFullPath(Path.IsPathRooted(dir) ? dir : Path.Combine(Paths.Data, dir));
            Directory.CreateDirectory(_dir);
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = 60;
            StartCoroutine(Run());
            StartCoroutine(Watch());
        }

        private static void Log(string line) => Debug.Log("ffx selftest ground-shadows: " + line);
        private void Progress(string where) { _where = where; _progress = Time.realtimeSinceStartupAsDouble; }

        private IEnumerator Watch()
        {
            _progress = Time.realtimeSinceStartupAsDouble + 250;
            while (!_finish)
            {
                if (Time.realtimeSinceStartupAsDouble - _progress > StallSeconds)
                {
                    Finish(false, $"stuck {StallSeconds:F0} s at: {_where}");
                    yield break;
                }
                yield return null;
            }
        }

        private static GameHost Host => GameHost.Instance!;

        private static bool Settled() =>
            GameHost.Instance is { Started: true } h && h.View.Current is { } s && s.World.PlayerControl
            && !s.World.MapChange && !s.World.SceneLoading && s.World.Level.StartsWith("/map/", StringComparison.Ordinal)
            && StateView3D.Instance is { } w && w.MapLevel == s.World.Level && w.ModelsPending == 0;

        private IEnumerator Seconds(double seconds, string where)
        {
            double end = Time.realtimeSinceStartupAsDouble + seconds;
            while (Time.realtimeSinceStartupAsDouble < end) { Progress(where); yield return null; }
        }

        private IEnumerator Run()
        {
            while (!Settled())
            {
                if (Time.realtimeSinceStartupAsDouble > 240) { Finish(false, "the field never settled"); yield break; }
                Progress("waiting for the field");
                yield return null;
            }
            Progress("settled");
            yield return Seconds(2, "settling room");

            int cost = GameSettings.Int("gs-cost", 0);
            int walk = GameSettings.Int("gs-walk", 0);
            bool skipStills = GameSettings.Flag("gs-skip-stills");

            if (!skipStills)
            {
                if (GameSettings.ForceClassic) yield return CheckClassic();
                else yield return CheckRemastered();
                if (_finish) yield break;
            }
            if (walk > 0)
            {
                yield return Walk(walk);
                if (_finish) yield break;
            }
            if (cost > 0)
            {
                yield return Cost(cost);
                if (_finish) yield break;
            }
            Finish(_failures.Count == 0, _failures.Count == 0 ? "ok" : string.Join("; ", _failures));
        }

        private IEnumerator CheckClassic()
        {
            string key = ShadowRule.Key(Host.View.Current!.World.Level);
            Host.HoldPause(this, true);

            GroundShadowView.ForceDisabled = false;
            GroundShadowView.ResetCounters();
            yield return Seconds(0.6, $"{key}: classic on");
            int onCasters = GroundShadowView.CasterCount;
            long onBoxes = GroundShadowView.BoxesDrawn;
            var onShot = new Texture2D?[1];
            yield return Shot($"{key}-classic-on", onShot, 0);

            GroundShadowView.ForceDisabled = true;
            GroundShadowView.ResetCounters();
            yield return Seconds(0.6, $"{key}: classic off");
            long offBoxes = GroundShadowView.BoxesDrawn;
            var offShot = new Texture2D?[1];
            yield return Shot($"{key}-classic-off", offShot, 0);

            GroundShadowView.ForceDisabled = false;
            Host.HoldPause(this, false);

            int diff = Changed(onShot[0], offShot[0]);
            Log($"{key} classic: casters={onCasters}, onBoxes={onBoxes}, offBoxes={offBoxes}, pixelsChanged={diff} of {Screen.width * Screen.height}");
            if (onShot[0] != null) Destroy(onShot[0]);
            if (offShot[0] != null) Destroy(offShot[0]);

            if (onCasters <= 0 || onBoxes <= 0) _failures.Add($"{key}: Classic drew no ground shadows (casters={onCasters}, boxes={onBoxes})");
            if (offBoxes != 0) _failures.Add($"{key}: ForceDisabled still drew {offBoxes} boxes");
            if (diff < 150) _failures.Add($"{key}: Classic ground shadows changed only {diff} pixels");
        }

        private IEnumerator CheckRemastered()
        {
            string key = ShadowRule.Key(Host.View.Current!.World.Level);
            Host.HoldPause(this, true);

            // Remastered with Shadows Off -> ground shadows MUST draw.
            GroundShadowView.ForceDisabled = false;
            UI.OptionsPanel.ApplyShadowsForRun((int)ShadowLevel.Off);
            GroundShadowView.ResetCounters();
            yield return Seconds(0.6, $"{key}: remastered shadows off");
            int offCasters = GroundShadowView.CasterCount;
            long offBoxes = GroundShadowView.BoxesDrawn;
            var shots = new Texture2D?[3];
            yield return Shot($"{key}-remastered-off", shots, 0);

            // Same frame with ground shadows suppressed -> proves Remastered Off is drawing them.
            GroundShadowView.ForceDisabled = true;
            GroundShadowView.ResetCounters();
            yield return Seconds(0.5, $"{key}: remastered shadows off (no ground shadow)");
            yield return Shot($"{key}-remastered-off-none", shots, 1);

            // Remastered with Shadows High -> ground shadows MUST draw 0 boxes; real-time shadows active.
            GroundShadowView.ForceDisabled = false;
            UI.OptionsPanel.ApplyShadowsForRun((int)ShadowLevel.High);
            yield return Seconds(0.3, $"{key}: settle remastered high");
            GroundShadowView.ResetCounters();
            yield return Seconds(0.6, $"{key}: remastered shadows high");
            int highCasters = GroundShadowView.CasterCount;
            long highBoxes = GroundShadowView.BoxesDrawn;
            bool highRealtime = ShadowSettings.On && Shader.IsKeywordEnabled("FFXU_SHADOWS");
            yield return Shot($"{key}-remastered-high", shots, 2);

            Host.HoldPause(this, false);

            int offDiff = Changed(shots[0], shots[1]);
            int highDiff = Changed(shots[1], shots[2]);
            Log($"{key} remastered: off(casters={offCasters}, boxes={offBoxes}, diff={offDiff}), high(casters={highCasters}, boxes={highBoxes}, realtime={highRealtime}, diff={highDiff})");
            for (int i = 0; i < shots.Length; i++) if (shots[i] != null) Destroy(shots[i]);

            if (offCasters <= 0 || offBoxes <= 0) _failures.Add($"{key}: Remastered Off drew no ground shadows");
            if (offDiff < 150) _failures.Add($"{key}: Remastered Off changed only {offDiff} pixels");
            if (highCasters != 0 || highBoxes != 0) _failures.Add($"{key}: Remastered High drew ground shadows (casters={highCasters}, boxes={highBoxes})");
            if (!highRealtime) _failures.Add($"{key}: Remastered High did not enable real-time shadows");
        }

        private IEnumerator Shot(string name, Texture2D?[] into, int at)
        {
            yield return new WaitForEndOfFrame();
            var shot = ScreenCapture.CaptureScreenshotAsTexture();
            into[at] = shot;
            File.WriteAllBytes(Path.Combine(_dir, name + ".png"), shot.EncodeToPNG());
        }

        private static int Changed(Texture2D? a, Texture2D? b)
        {
            if (a == null || b == null || a.width != b.width || a.height != b.height) return -1;
            var pa = a.GetPixels32();
            var pb = b.GetPixels32();
            int n = 0;
            for (int i = 0; i < pa.Length; i++)
                if (Math.Abs(pa[i].r - pb[i].r) + Math.Abs(pa[i].g - pb[i].g) + Math.Abs(pa[i].b - pb[i].b) > 6) n++;
            return n;
        }

        // ---- 60 fps walk clip ---------------------------------------------------------------------------------------

        private void Press(params Key[] keys)
        {
            if (_keys == null)
            {
                InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
                _keys = InputSystem.AddDevice<Keyboard>();
            }
            _keys.MakeCurrent();
            InputSystem.QueueStateEvent(_keys, new KeyboardState(keys));
        }

        private IEnumerator Walk(int seconds)
        {
            string key = ShadowRule.Key(Host.View.Current?.World.Level ?? "");
            string dir = Path.Combine(_dir, "walk-" + key);
            Directory.CreateDirectory(dir);
            GroundShadowView.ForceDisabled = false;
            var modes = Cameras.CameraModes.Instance;
            modes?.Ask(Cameras.CameraMode.Third);
            yield return Seconds(0.8, "third person");

            var clip = new Clip(dir);
            Vector3 last = Leader();
            double moved = Time.realtimeSinceStartupAsDouble, end = Time.realtimeSinceStartupAsDouble + seconds;
            int frames = 0;
            var turn = new[] { Key.UpArrow, Key.LeftArrow, Key.UpArrow, Key.RightArrow };
            while (Time.realtimeSinceStartupAsDouble < end)
            {
                int phase = (int)((end - Time.realtimeSinceStartupAsDouble) / 1.5) % turn.Length;
                Press(Key.UpArrow, turn[phase]);
                if (modes != null) modes.OrbitYaw += 20f * Time.unscaledDeltaTime;
                yield return new WaitForEndOfFrame();
                clip.Frame();
                frames++;
                var here = Leader();
                if ((here - last).sqrMagnitude > 0.25f) { last = here; moved = Time.realtimeSinceStartupAsDouble; }
                if (Time.realtimeSinceStartupAsDouble - moved > StallSeconds)
                {
                    Press();
                    Finish(false, $"walk in {key}: the leader did not move for {StallSeconds:F0} s at {here}");
                    yield break;
                }
                Progress($"walk in {key}");
            }
            Press();
            modes?.Ask(Cameras.CameraMode.Game);
            yield return clip.Drain();
            Log($"walk {key}: {frames} frames kept in {dir} (60 fps cap)");
        }

        private static Vector3 Leader()
        {
            foreach (var a in GameHost.Instance!.View.Actors())
                if (a.Actor.Player) return a.Root.Origin;
            return Vector3.zero;
        }

        // ---- per-frame work cost measurement (RULES: main minus waits, render thread, GPU; mean & p95) --------------

        private static ProfilerRecorder TryRecorder(ProfilerCategory cat, string name)
        {
            try { return ProfilerRecorder.StartNew(cat, name); }
            catch (ArgumentException) { return default; }
        }

        private IEnumerator Cost(int seconds)
        {
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = -1;
            Host.HoldPause(this, true);

            var mainRec = TryRecorder(ProfilerCategory.Render, "CPU Main Thread Frame Time");
            var waitRec = TryRecorder(ProfilerCategory.Render, "CPU Main Thread Present Wait Time");
            var gfxWaitRec = TryRecorder(ProfilerCategory.Render, "Gfx.WaitForPresentOnGfxThread");
            var renderRec = TryRecorder(ProfilerCategory.Render, "CPU Render Thread Frame Time");
            var gpuRec = TryRecorder(ProfilerCategory.Render, "GPU Frame Time");
            var timings = new FrameTiming[1];

            var lines = new List<string>();
            var phases = new (string Name, bool Disabled)[]
            {
                ("off-1", true),
                ("on-1", false),
                ("off-2", true),
                ("on-2", false),
            };

            try
            {
                foreach (var p in phases)
                {
                    GroundShadowView.ForceDisabled = p.Disabled;
                    GroundShadowView.ResetCounters();
                    yield return Seconds(1.5, $"cost {p.Name}: warm");
                    GroundShadowView.ResetCounters();

                    var gapMs = new List<double>(4096);
                    var mainWorkMs = new List<double>(4096);
                    var mainRawMs = new List<double>(4096);
                    var waitMs = new List<double>(4096);
                    var renderMs = new List<double>(4096);
                    var gpuMs = new List<double>(4096);

                    double end = Time.realtimeSinceStartupAsDouble + seconds;
                    while (Time.realtimeSinceStartupAsDouble < end)
                    {
                        yield return null;
                        gapMs.Add(Time.unscaledDeltaTime * 1000.0);

                        double m = mainRec.Valid && mainRec.Count > 0 && mainRec.LastValue > 0 ? mainRec.LastValue * 1e-6 : -1;
                        double wPresent = waitRec.Valid && waitRec.Count > 0 && waitRec.LastValue >= 0 ? waitRec.LastValue * 1e-6 : 0;
                        double wGfx = gfxWaitRec.Valid && gfxWaitRec.Count > 0 && gfxWaitRec.LastValue >= 0 ? gfxWaitRec.LastValue * 1e-6 : 0;
                        double w = Math.Max(wPresent, wGfx);
                        if (m > 0)
                        {
                            mainRawMs.Add(m);
                            waitMs.Add(w);
                            mainWorkMs.Add(Math.Max(0.0, m - w));
                        }

                        if (renderRec.Valid && renderRec.Count > 0 && renderRec.LastValue > 0)
                            renderMs.Add(renderRec.LastValue * 1e-6);

                        double g = gpuRec.Valid && gpuRec.Count > 0 && gpuRec.LastValue > 0 ? gpuRec.LastValue * 1e-6 : -1;
                        if (g <= 0)
                        {
                            FrameTimingManager.CaptureFrameTimings();
                            if (FrameTimingManager.GetLatestTimings(1, timings) > 0 && timings[0].gpuFrameTime > 0)
                                g = timings[0].gpuFrameTime;
                        }
                        if (g > 0) gpuMs.Add(g);

                        Progress($"cost {p.Name}");
                    }

                    string line = FormattableString.Invariant(
                        $"{p.Name} (casters={GroundShadowView.CasterCount}, boxes={GroundShadowView.BoxesDrawn}, frames={gapMs.Count}): mainWork {Stat(mainWorkMs)}, mainRaw {Stat(mainRawMs)}, wait {Stat(waitMs)}, render {Stat(renderMs)}, gpu {Stat(gpuMs)}, gap {Stat(gapMs)} ({Screen.width}x{Screen.height} {SystemInfo.graphicsDeviceType})");
                    lines.Add(line);
                    Debug.Log("ffx ground-shadows: cost " + line);
                }
            }
            finally
            {
                if (mainRec.Valid) mainRec.Dispose();
                if (waitRec.Valid) waitRec.Dispose();
                if (gfxWaitRec.Valid) gfxWaitRec.Dispose();
                if (renderRec.Valid) renderRec.Dispose();
                if (gpuRec.Valid) gpuRec.Dispose();
                GroundShadowView.ForceDisabled = false;
                Host.HoldPause(this, false);
                Application.targetFrameRate = 60;
            }
            File.WriteAllLines(Path.Combine(_dir, "cost.txt"), lines);
        }

        private static string Stat(List<double> values)
        {
            if (values.Count == 0) return "n/a";
            values.Sort();
            double sum = 0;
            for (int i = 0; i < values.Count; i++) sum += values[i];
            double mean = sum / values.Count;
            double p95 = values[Math.Min(values.Count - 1, (int)(values.Count * 0.95))];
            double p99 = values[Math.Min(values.Count - 1, (int)(values.Count * 0.99))];
            return FormattableString.Invariant($"mean {mean:F3} ms / p95 {p95:F3} ms / p99 {p99:F3} ms (n={values.Count})");
        }

        private void Finish(bool pass, string why)
        {
            if (_finish) return;
            _finish = true;
            GroundShadowView.ForceDisabled = false;
            GameHost.Instance?.HoldPause(this, false);
            Cameras.CameraModes.Instance?.Ask(Cameras.CameraMode.Game);
            if (_keys != null) InputSystem.QueueStateEvent(_keys, new KeyboardState());
            string line = $"ffx selftest: {(pass ? "PASS" : "FAIL")} (selftest-ground-shadows: {why})";
            if (pass) Debug.Log(line); else Debug.LogError(line);
            StartCoroutine(Exit(pass));
        }

        private static IEnumerator Exit(bool pass)
        {
            yield return new WaitForSecondsRealtime(1.5f);
            Application.Quit(pass ? 0 : 1);
        }

        private sealed class Clip
        {
            private readonly string _dir;
            private int _frame, _pending;
            public Clip(string dir) { _dir = dir; }
            public void Frame()
            {
                if (_pending > 24) return;
                var rt = RenderTexture.GetTemporary(Screen.width, Screen.height, 0, RenderTextureFormat.ARGB32);
                ScreenCapture.CaptureScreenshotIntoRenderTexture(rt);
                string file = Path.Combine(_dir, $"{_frame++:0000}.jpg");
                System.Threading.Interlocked.Increment(ref _pending);
                int w = rt.width, h = rt.height;
                AsyncGPUReadback.Request(rt, 0, TextureFormat.RGBA32, request =>
                {
                    RenderTexture.ReleaseTemporary(rt);
                    if (request.hasError) { System.Threading.Interlocked.Decrement(ref _pending); return; }
                    var data = new NativeArray<byte>(request.GetData<byte>(), Allocator.Persistent);
                    System.Threading.Tasks.Task.Run(() =>
                    {
                        try
                        {
                            var jpg = ImageConversion.EncodeNativeArrayToJPG(
                                data, UnityEngine.Experimental.Rendering.GraphicsFormat.R8G8B8A8_SRGB, (uint)w, (uint)h, 0, 88);
                            File.WriteAllBytes(file, jpg.ToArray());
                            jpg.Dispose();
                        }
                        finally { data.Dispose(); System.Threading.Interlocked.Decrement(ref _pending); }
                    });
                });
            }
            public IEnumerator Drain()
            {
                double end = Time.realtimeSinceStartupAsDouble + 10;
                while (_pending > 0 && Time.realtimeSinceStartupAsDouble < end) yield return null;
            }
        }
    }
}
