// FFXU (lane R7, shadows): before and after pictures, the walk clip and the cost, on the real game.
#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Unity.Collections;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.Rendering;

namespace FFXU.Runtime.Looks
{
    /// <summary>
    /// <c>--selftest-shadows --devsave=N --assume-focus [--shadow-shots=DIR] [--shadow-walk=S] [--shadow-cost=S]
    /// [--shadow-rooms=MAP,MAP...]</c>:
    /// <list type="number">
    /// <item>In each room (the save's, then the rooms walked to by map number), the game held: pictures with shadows
    /// Off, Low and High at the same update; the Off and High pictures must differ (a room whose rule gives a strength
    /// of 0 must not). The room's light is logged.</item>
    /// <item><c>--shadow-walk=S</c>: with High, the forward key held for S seconds with the camera turning (Third
    /// person), every frame kept as a JPEG at a 60 fps cap.</item>
    /// <item><c>--shadow-cost=S</c>: uncapped, S seconds each of Off, Low and High, the game held: frame-time mean and
    /// p95 (<c>ffx shadows: cost</c>).</item>
    /// </list>
    /// Any step without progress for 5 s fails at once and says where.
    /// </summary>
    [DefaultExecutionOrder(1100)]
    internal sealed class ShadowSelfTest : MonoBehaviour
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
            if (GameSettings.Flag("selftest-shadows")) new GameObject("Shadow check").AddComponent<ShadowSelfTest>();
        }

        private void Start()
        {
            string dir = GameSettings.Arg("shadow-shots") ?? "shadow-shots";
            _dir = Path.GetFullPath(Path.IsPathRooted(dir) ? dir : Path.Combine(Paths.Data, dir));
            Directory.CreateDirectory(_dir);
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = 60;
            StartCoroutine(Run());
            StartCoroutine(Watch());
        }

        private static void Log(string line) => Debug.Log("ffx selftest shadows: " + line);
        private void Progress(string where) { _where = where; _progress = Time.realtimeSinceStartupAsDouble; }

        private IEnumerator Watch()
        {
            _progress = Time.realtimeSinceStartupAsDouble + 250; // the boot, the developer save and its opening scene (Run fails at 240 s)
            while (!_finish)
            {
                if (Time.realtimeSinceStartupAsDouble - _progress > StallSeconds) { Finish(false, $"stuck {StallSeconds:F0} s at: {_where}"); yield break; }
                yield return null;
            }
        }

        private static GameHost Host => GameHost.Instance!;

        private static bool Settled() => GameHost.Instance is { Started: true } h && h.View.Current is { } s && s.World.PlayerControl
            && !s.World.MapChange && !s.World.SceneLoading && s.World.Level.StartsWith("/map/", StringComparison.Ordinal)
            && StateView3D.Instance is { } w && w.MapLevel == s.World.Level && w.ModelsPending == 0;

        private IEnumerator Seconds(double seconds, string where)
        {
            double end = Time.realtimeSinceStartupAsDouble + seconds;
            while (Time.realtimeSinceStartupAsDouble < end) { Progress(where); yield return null; }
        }

        private IEnumerator Run()
        {
            // a developer save may open on a scene: the field settles when the player has control (at most 4 minutes)
            while (!Settled())
            {
                if (Time.realtimeSinceStartupAsDouble > 240) { Finish(false, "the field never settled"); yield break; }
                Progress("waiting for the field (a scene may be playing)");
                yield return null;
            }
            Progress("settled");
            yield return Seconds(2, "the room settles");
            yield return Room();
            if (_finish) yield break;
            foreach (var maps in Rooms())
            {
                string map = string.Join("/", maps);
                var walker = RoomAnimTest.Walker(gameObject);
                bool done = false;
                double late = Time.realtimeSinceStartupAsDouble + 120;
                Progress($"walking to map {map}");
                StartCoroutine(WalkThen(walker, maps, () => Time.realtimeSinceStartupAsDouble > late, () => done = true));
                // the walker has its own stall guard (5 s without coming nearer); ours sees the walk as progress
                while (!done) { Progress($"walking to map {map}"); yield return null; }
                Destroy(walker);
                if (walker.Error != null) { Finish(false, $"walk to map {map}: {walker.Error}"); yield break; }
                while (!Settled()) { Progress($"map {map} settling"); yield return null; }
                yield return Seconds(2, "the room settles");
                yield return Room();
                if (_finish) yield break;
            }
            int walk = GameSettings.Int("shadow-walk", 0);
            if (walk > 0) yield return Walk(walk);
            int cost = GameSettings.Int("shadow-cost", 0);
            if (cost > 0) yield return Cost(cost);
            Finish(_failures.Count == 0, _failures.Count == 0 ? "every room drew its shadows" : string.Join("; ", _failures));
        }

        private static IEnumerator WalkThen(RoomAnimTest walker, List<int> maps, Func<bool> late, Action done)
        {
            yield return walker.Walk(GameHost.Instance!, maps, late);
            done();
        }

        /// <summary><c>--shadow-rooms=17/83,42/84,146</c>: each entry a room, <c>/</c> between alternatives (the story picks).</summary>
        private static IEnumerable<List<int>> Rooms()
        {
            foreach (var part in (GameSettings.Arg("shadow-rooms") ?? "").Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var alternatives = new List<int>();
                foreach (var one in part.Split('/'))
                    if (int.TryParse(one.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int map)) alternatives.Add(map);
                if (alternatives.Count > 0) yield return alternatives;
            }
        }

        /// <summary>The game held: Off, Low and High at one update, compared.</summary>
        private IEnumerator Room()
        {
            var s = Host.View.Current!;
            string key = ShadowRule.Key(s.World.Level);
            Host.HoldPause(this, true);
            var shots = new Texture2D?[3];
            for (int q = 0; q < 3; q++)
            {
                UI.OptionsPanel.ApplyShadowsForRun(q);
                yield return Seconds(.6, $"{key}: shadows {(ShadowLevel)q}");
                yield return Shot($"{key}-{((ShadowLevel)q).ToString().ToLowerInvariant()}", shots, q);
            }
            Host.HoldPause(this, false);
            var light = ShadowView.Current;
            int casters = 0, receivers = 0, renderers = 0;
            foreach (var r in FindObjectsByType<Renderer>(FindObjectsSortMode.None))
            {
                if (!r.enabled || !r.gameObject.activeInHierarchy) continue;
                renderers++;
                if (r.shadowCastingMode != ShadowCastingMode.Off) casters++;
                foreach (var m in r.sharedMaterials)
                    if (m != null && m.HasProperty("_ShadowReceive") && m.GetFloat("_ShadowReceive") > .5f) { receivers++; break; }
            }
            var sun = RenderSettings.sun;
            Log($"{key}: {renderers} renderers drawn, {casters} cast, {receivers} receive; sun {(sun != null ? sun.name + " " + sun.shadows + " " + sun.transform.forward.ToString("F2") : "none")}; "
                + $"keyword {Shader.IsKeywordEnabled("FFXU_SHADOWS")}; shadow distance {QualitySettings.shadowDistance} / URP {(UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline as UnityEngine.Rendering.Universal.UniversalRenderPipelineAsset)?.shadowDistance}");
            int lowDiff = Changed(shots[0], shots[1]), highDiff = Changed(shots[0], shots[2]);
            Log($"{key} (map {s.World.Map}): {light}; pixels changed by Low {lowDiff}, by High {highDiff} of {Screen.width * Screen.height}");
            foreach (var t in shots) if (t != null) Destroy(t);
            if (light.Strength > .05f && highDiff < 200) _failures.Add($"{key}: shadows on changed only {highDiff} pixels");
            if (light.Strength <= .001f && highDiff > 0) _failures.Add($"{key}: strength 0 but {highDiff} pixels changed");
            UI.OptionsPanel.ApplyShadowsForRun((int)ShadowLevel.High);
            yield return Seconds(.3, $"{key}: back to High");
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
            var pa = a.GetPixels32(); var pb = b.GetPixels32();
            int n = 0;
            for (int i = 0; i < pa.Length; i++)
                if (Math.Abs(pa[i].r - pb[i].r) + Math.Abs(pa[i].g - pb[i].g) + Math.Abs(pa[i].b - pb[i].b) > 6) n++;
            return n;
        }

        // ---- the walk clip --------------------------------------------------------------------------------------------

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

        /// <summary>
        /// Third person, the forward key held while the view orbits slowly, then the game's own camera, every frame kept.
        /// A walk that does not move for 5 s fails.
        /// </summary>
        private IEnumerator Walk(int seconds)
        {
            string key = ShadowRule.Key(Host.View.Current?.World.Level ?? "");
            string dir = Path.Combine(_dir, "walk-" + key);
            Directory.CreateDirectory(dir);
            UI.OptionsPanel.ApplyShadowsForRun((int)ShadowLevel.High);
            var modes = Cameras.CameraModes.Instance;
            modes?.Ask(Cameras.CameraMode.Third);
            yield return Seconds(.8, "third person");
            var clip = new Clip(dir);
            Vector3 last = Leader();
            double moved = Time.realtimeSinceStartupAsDouble, end = Time.realtimeSinceStartupAsDouble + seconds;
            int frames = 0;
            var turn = new[] { Key.UpArrow, Key.LeftArrow, Key.UpArrow, Key.RightArrow };
            while (Time.realtimeSinceStartupAsDouble < end)
            {
                int phase = (int)((end - Time.realtimeSinceStartupAsDouble) / 1.5) % turn.Length;
                Press(Key.UpArrow, turn[phase]);
                if (modes != null) modes.OrbitYaw += 25f * Time.unscaledDeltaTime;
                yield return new WaitForEndOfFrame();
                clip.Frame();
                frames++;
                var here = Leader();
                if ((here - last).sqrMagnitude > .25f) { last = here; moved = Time.realtimeSinceStartupAsDouble; }
                if (Time.realtimeSinceStartupAsDouble - moved > StallSeconds) { Press(); Finish(false, $"walk in {key}: the leader did not move for {StallSeconds:F0} s at {here}"); yield break; }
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

        // ---- the cost -----------------------------------------------------------------------------------------------

        private IEnumerator Cost(int seconds)
        {
            Application.targetFrameRate = -1;
            Host.HoldPause(this, true);
            var lines = new List<string>();
            foreach (var q in new[] { ShadowLevel.Off, ShadowLevel.Low, ShadowLevel.High, ShadowLevel.Off })
            {
                UI.OptionsPanel.ApplyShadowsForRun((int)q);
                yield return Seconds(1, $"cost {q}: warm");
                var times = new List<float>();
                double end = Time.realtimeSinceStartupAsDouble + seconds;
                while (Time.realtimeSinceStartupAsDouble < end) { yield return null; times.Add(Time.unscaledDeltaTime * 1000); Progress($"cost {q}"); }
                times.Sort();
                double sum = 0; foreach (var t in times) sum += t;
                string line = FormattableString.Invariant($"{q}: {times.Count} frames, mean {sum / times.Count:F3} ms, p95 {times[(int)(times.Count * .95)]:F3} ms");
                lines.Add(line);
                Debug.Log("ffx shadows: cost " + line + $" ({Screen.width}x{Screen.height})");
            }
            Host.HoldPause(this, false);
            Application.targetFrameRate = 60;
            File.WriteAllLines(Path.Combine(_dir, "cost.txt"), lines);
        }

        private void Finish(bool pass, string why)
        {
            if (_finish) return;
            _finish = true;
            GameHost.Instance?.HoldPause(this, false);
            Cameras.CameraModes.Instance?.Ask(Cameras.CameraMode.Game);
            if (_keys != null) InputSystem.QueueStateEvent(_keys, new KeyboardState());
            string line = $"ffx selftest: {(pass ? "PASS" : "FAIL")} (selftest-shadows: {why})";
            if (pass) Debug.Log(line); else Debug.LogError(line);
            StartCoroutine(Exit(pass));
        }

        private static IEnumerator Exit(bool pass)
        {
            yield return new WaitForSecondsRealtime(1.5f);
            Application.Quit(pass ? 0 : 1);
        }

        /// <summary>Every frame as a JPEG (the camera-cull check's writer).</summary>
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
                            var jpg = ImageConversion.EncodeNativeArrayToJPG(data, UnityEngine.Experimental.Rendering.GraphicsFormat.R8G8B8A8_SRGB, (uint)w, (uint)h, 0, 88);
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
