// FFXU (lane B35, camera-cull): FFXU's own cameras show what they see, checked on the real game.
#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using FFXU.Runtime.Cameras;
using Unity.Collections;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.Rendering;

namespace FFXU.Runtime
{
    /// <summary>
    /// <c>--selftest-camera-cull --devsave=8 --assume-focus</c> (Besaid village, NPCs and props all around):
    /// <list type="number">
    /// <item>Third person: the orbit is turned around the leader in steps of 30°, and the turn where most characters the
    /// game hid only for its camera (<see cref="GameStateView.CulledByGameCamera"/>) fall inside our view is kept. There
    /// a picture with the old rule (<see cref="GameStateView.GameCameraCull"/>: they are missing) and one with the new
    /// (they are drawn), the same spot and update; then the forward key is held with the view kept turned, every frame
    /// kept (<c>--cull-clip=DIR</c>, 60 fps).</item>
    /// <item>Free: the game held, the view turned all the way round from the game's: before and after pictures as above.</item>
    /// <item>With the game's camera, the characters shown are exactly those the game drew.</item>
    /// </list>
    /// <c>--cull-cost=S</c> measures frame times over S seconds in Third person at the kept turn, the new rule then the
    /// old. Any step without progress for 5 s fails at once and says where.
    /// </summary>
    [DefaultExecutionOrder(1100)]
    internal sealed class CameraCullTest : MonoBehaviour
    {
        private const double StallSeconds = 5;
        private string? _dir;
        private int _costSeconds;
        private bool _finish;
        private string _where = "starting";
        private double _progress;
        private Keyboard? _keys;
        private Clip? _clip;
        private readonly FrameStats _frames = new FrameStats(4096);

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (GameSettings.Flag("selftest-camera-cull")) new GameObject("Camera cull check").AddComponent<CameraCullTest>();
        }

        private void Start()
        {
            _dir = GameSettings.Arg("cull-clip") is { } dir ? Path.GetFullPath(Path.IsPathRooted(dir) ? dir : Path.Combine(Paths.Data, dir)) : null;
            _costSeconds = GameSettings.Int("cull-cost", 0);
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = 60;
            if (_dir != null) { Directory.CreateDirectory(_dir); _clip = new Clip(_dir); StartCoroutine(ClipFrames()); }
            StartCoroutine(Run());
            StartCoroutine(Watch());
        }

        private void Update() => _frames.Add(Time.unscaledDeltaTime);

        private void Progress(string where) { _where = where; _progress = Time.realtimeSinceStartupAsDouble; }

        private IEnumerator Watch()
        {
            _progress = Time.realtimeSinceStartupAsDouble + 120; // the boot and the developer save get two minutes
            while (!_finish)
            {
                if (Time.realtimeSinceStartupAsDouble - _progress > StallSeconds) { Finish(false, $"stuck {StallSeconds:F0} s at: {_where}"); yield break; }
                yield return null;
            }
        }

        private IEnumerator ClipFrames()
        {
            var end = new WaitForEndOfFrame();
            while (!_finish) { yield return end; _clip!.Frame(); }
        }

        private static GameHost Host => GameHost.Instance!;
        private static Api.Snapshot? State => GameHost.Instance?.View.Current;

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

        private IEnumerator Seconds(double seconds, string where)
        {
            double end = Time.realtimeSinceStartupAsDouble + seconds;
            while (Time.realtimeSinceStartupAsDouble < end) { Progress(where); yield return null; }
        }

        private static void Log(string line) => Debug.Log("ffx selftest camera-cull: " + line);

        private void Verdict(bool ok, string what)
        {
            Log($"{(ok ? "ok  " : "FAIL")} {what}");
            if (!ok) Finish(false, what);
        }

        /// <summary>What the view shows of the characters the game hid only for its camera, this frame.</summary>
        private struct Census
        {
            public int Culled, InView, Drawing, GameDrawn, Shown;
            public string Names;
            public override string ToString() => $"{Culled} hidden only by the game's camera, {InView} of them inside our view, {Drawing} of those drawing; {GameDrawn} drawn by the game, {Shown} shown in all";
        }

        private static Census Count(Camera camera)
        {
            var c = new Census { Names = "" };
            var view = Host.View;
            var world = StateView3D.Instance!;
            int magic = view.Current?.Effects.Magic ?? -1;
            var planes = GeometryUtility.CalculateFrustumPlanes(camera);
            var names = new List<string>();
            foreach (var f in view.Actors())
            {
                var a = f.Actor;
                if (GameStateView.Drawn(a)) c.GameDrawn++;
                if (f.Shown) c.Shown++;
                if (!GameStateView.CulledByGameCamera(a, magic)) continue;
                c.Culled++;
                // a box a little over a person's size around the place: inside our view when any of it is
                var box = new Bounds(f.Root.Origin + Vector3.up * 8, new Vector3(12, 20, 12));
                if (!GeometryUtility.TestPlanesAABB(planes, box)) continue;
                c.InView++;
                bool drawing = world.ActorRoot(a.Slot) is { } root && root.gameObject.activeInHierarchy;
                if (drawing) c.Drawing++;
                if (names.Count < 12) names.Add($"{a.Model}#{a.Slot} kind {a.Kind} hide 0x{a.Hidden:x}{(drawing ? "" : " (not drawing)")}");
            }
            c.Names = string.Join(", ", names);
            return c;
        }

        /// <summary>The scene meshes the game draws now, of all (their draw link; the camera does not set it).</summary>
        private static string Meshes(Api.Snapshot s)
        {
            int all = 0, drawn = 0;
            foreach (var o in s.Objects) foreach (var m in o.Meshes) { all++; if (m.Drawn) drawn++; }
            return $"{drawn} of {all} scene meshes drawn by the game";
        }

        private IEnumerator Run()
        {
            _where = "waiting for the developer save in the field";
            double settleFrom = -1;
            while (!_finish)
            {
                var s = State;
                bool ready = s != null && s.World.PlayerControl && !s.World.Battle && s.World.Map != 0
                    && StateView3D.Instance is { } w && w.MapLevel == s.World.Level && w.ModelsPending == 0 && CameraModes.Instance != null;
                if (ready && settleFrom < 0) settleFrom = Time.realtimeSinceStartupAsDouble;
                if (!ready) settleFrom = -1;
                if (settleFrom >= 0 && Time.realtimeSinceStartupAsDouble - settleFrom > 2) break;
                yield return null;
            }
            if (_finish) yield break;
            var modes = CameraModes.Instance!;
            var cam = StateView3D.ClassicCamera!;
            Progress("in the field");
            Log($"in the field at {State!.World.Level} map {State.World.Map}, update {State.Update}; {Meshes(State)}");

            // ---- the game's camera: exactly what the game drew ----
            yield return Seconds(.5, "the game's camera");
            var game = Count(cam);
            Log($"game camera: {game}");
            Verdict(game.Shown == game.GameDrawn, $"with the game's camera the characters shown are those the game drew ({game.Shown} shown, {game.GameDrawn} drawn by the game)");
            Shot("game");

            // ---- Third person: find a turn that looks at what the game's camera left out ----
            modes.Ask(CameraMode.Third);
            double drawnBy = Time.realtimeSinceStartupAsDouble + 20;
            while (modes.Drawn != CameraMode.Third && Time.realtimeSinceStartupAsDouble < drawnBy && !_finish) { Progress($"waiting for Third person ({modes.Suspended})"); yield return null; }
            Verdict(modes.Drawn == CameraMode.Third, $"Third person is drawn ({modes.Drawn}, waiting on: {modes.Suspended})");
            if (_finish) yield break;
            var gf = modes.GameForward;
            float gameYaw = Mathf.Atan2(gf.x, gf.y) * Mathf.Rad2Deg;
            float bestYaw = gameYaw + 180;
            int bestIn = -1;
            for (int i = 0; i < 12 && !_finish; i++)
            {
                modes.OrbitYaw = gameYaw + i * 30;
                yield return Seconds(.5, $"third: turning ({i * 30}°)");
                var c = Count(cam);
                Log($"third at {i * 30}° from the game's view: {c}");
                if (c.InView > bestIn) { bestIn = c.InView; bestYaw = gameYaw + i * 30; }
            }
            modes.OrbitYaw = bestYaw;
            yield return Seconds(.8, "third: the kept turn");
            Log($"third: kept {Mathf.DeltaAngle(gameYaw, bestYaw):F0}° from the game's view; {Meshes(State!)}");
            yield return BeforeAfter(cam, "third");
            if (_finish) yield break;

            // ---- the walk with the view turned, every frame kept ----
            _clip?.Start("third-walk", 300);
            Press(Key.UpArrow);
            int worstMissing = 0, frames = 0;
            var startAt = Leader();
            double end = Time.realtimeSinceStartupAsDouble + 4.5;
            while (Time.realtimeSinceStartupAsDouble < end && !_finish)
            {
                Progress("third: walking with the view turned");
                yield return null;
                if (modes.Drawn != CameraMode.Third) { Log($"third: the walk ended: {modes.Suspended}"); break; }
                var c = Count(cam);
                worstMissing = Math.Max(worstMissing, c.InView - c.Drawing);
                frames++;
                // keep the view turned the same way while the leader walks: the walk follows the view's forward
            }
            Press();
            var walked = Leader() - startAt;
            Log($"third: walked {new Vector2(walked.x, walked.z).magnitude:F0} units over {frames} frames; at most {worstMissing} game-culled character(s) in our view not drawing in any frame; {Meshes(State!)}");
            Verdict(worstMissing == 0, $"third: walking, every character the game's camera left out that came into our view was drawn ({worstMissing} missing at worst)");
            yield return Seconds(.5, "third: stopped");

            if (_costSeconds > 0)
            {
                yield return Cost("third, new rule", false);
                yield return Cost("third, old rule", true);
            }

            // ---- Free: the game held, the view turned round ----
            modes.Ask(CameraMode.Free);
            yield return Seconds(.5, "free: entering");
            modes.OrbitYaw = gameYaw + 180;
            yield return Seconds(.8, "free: turned round");
            Verdict(modes.Drawn == CameraMode.Free, $"Free is drawn ({modes.Drawn})");
            yield return BeforeAfter(cam, "free");
            if (_finish) yield break;
            modes.Ask(CameraMode.Game);
            yield return Seconds(1, "back to the game's camera");
            var back = Count(cam);
            Verdict(back.Shown == back.GameDrawn, $"back in Game the characters shown are those the game drew ({back.Shown} shown, {back.GameDrawn} drawn by the game)");
            Finish(true, "own cameras draw what the game's camera culled; the game's camera keeps the game's choice");
        }

        /// <summary>The same spot with the old rule, then the new: pictures, and what the view shows.</summary>
        private IEnumerator BeforeAfter(Camera cam, string tag)
        {
            Host.HoldPause(this, true);
            GameStateView.GameCameraCull = true;
            yield return Seconds(.4, $"{tag}: the old rule");
            var before = Count(cam);
            Log($"{tag} before (the game's culling): {before}");
            Shot(tag + "-before");
            yield return Seconds(.3, $"{tag}: picture");
            GameStateView.GameCameraCull = false;
            yield return Seconds(.4, $"{tag}: the new rule");
            var after = Count(cam);
            Log($"{tag} after (what our camera sees): {after}; {after.Names}");
            Shot(tag + "-after");
            yield return Seconds(.3, $"{tag}: picture");
            Host.HoldPause(this, false);
            Verdict(before.InView > 0, $"{tag}: our view holds characters the game's camera culled ({before.InView})");
            Verdict(before.Drawing == 0, $"{tag}: with the old rule they are missing ({before.Drawing} drawing)");
            Verdict(after.Drawing == after.InView && after.InView > 0, $"{tag}: with the new rule they are drawn ({after.Drawing} of {after.InView})");
        }

        private IEnumerator Cost(string tag, bool oldRule)
        {
            GameStateView.GameCameraCull = oldRule;
            yield return Seconds(1, $"cost {tag}: settling");
            _frames.Clear();
            yield return Seconds(_costSeconds, $"cost {tag}");
            var c = Count(StateView3D.ClassicCamera!);
            Log(string.Format(CultureInfo.InvariantCulture, "cost {0}: frame mean {1:F3} ms, p50 {2:F3}, p99 {3:F3} over {4} frames; {5} characters shown ({6} game-culled in view drawing); cameras {7:F4} ms",
                tag, _frames.Mean, _frames.P50, _frames.P99, _frames.Count, c.Shown, c.Drawing, CameraModes.Instance!.CostMs));
            GameStateView.GameCameraCull = false;
        }

        private static Vector3 Leader()
        {
            foreach (var f in Host.View.Actors()) if (f.Actor.Player && f.Shown) return f.Root.Origin;
            return Vector3.zero;
        }

        private void Shot(string name)
        {
            if (_dir == null) return;
            ScreenCapture.CaptureScreenshot(Path.Combine(_dir, name + ".png"));
        }

        private void Finish(bool pass, string why)
        {
            if (_finish) return;
            _finish = true;
            GameStateView.GameCameraCull = false;
            GameHost.Instance?.HoldPause(this, false);
            CameraModes.Instance?.Ask(CameraMode.Game);
            if (_keys != null) InputSystem.QueueStateEvent(_keys, new KeyboardState());
            string line = $"ffx selftest: {(pass ? "PASS" : "FAIL")} (selftest-camera-cull: {why})";
            if (pass) Debug.Log(line); else Debug.LogError(line);
            StartCoroutine(Exit(pass));
        }

        private static IEnumerator Exit(bool pass)
        {
            yield return new WaitForSecondsRealtime(1.5f); // the clip's last frames are written on worker threads
            Application.Quit(pass ? 0 : 1);
        }

        /// <summary>Every rendered frame of a part as a JPEG (lane B26's writer, trimmed).</summary>
        private sealed class Clip
        {
            private readonly string _dir;
            private string _tag = "";
            private int _left, _frame, _pending;
            public Clip(string dir) { _dir = dir; }
            public void Start(string tag, int frames) { _tag = tag; _left = frames; _frame = 0; Directory.CreateDirectory(Path.Combine(_dir, tag)); }
            public void Frame()
            {
                if (_left <= 0 || _pending > 24) return;
                _left--;
                var rt = RenderTexture.GetTemporary(Screen.width, Screen.height, 0, RenderTextureFormat.ARGB32);
                ScreenCapture.CaptureScreenshotIntoRenderTexture(rt);
                string file = Path.Combine(_dir, _tag, $"{_frame++:0000}.jpg");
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
        }
    }
}
