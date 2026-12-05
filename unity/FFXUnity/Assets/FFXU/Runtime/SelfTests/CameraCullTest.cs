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
            StartCoroutine(Consistency());
        }

        // frames where a character the game hid only for its camera was drawn against the mode drawn (a frame late)
        private int _inconsistentFrames, _checkedFrames;
        private string _firstInconsistent = "";

        /// <summary>
        /// Every rendered frame: a character the game hid only for its camera is drawn exactly when an own camera draws
        /// (<see cref="GameStateView.OwnCamera"/>, as decided for this frame). The mode was once decided after the
        /// characters were shown, so every switch drew a frame with the other mode's characters.
        /// </summary>
        private IEnumerator Consistency()
        {
            var end = new WaitForEndOfFrame();
            while (!_finish)
            {
                yield return end;
                if (GameHost.Instance is not { View: { Current: { } s } view } || StateView3D.Instance is not { } world
                    || world.MapLevel != s.World.Level || CameraModes.Instance == null) continue;
                bool own = GameStateView.OwnCamera;
                int magic = s.Effects.Magic;
                bool any = false;
                foreach (var a in s.Actors)
                {
                    if (!GameStateView.CulledByGameCamera(a, magic) || world.ActorModel(a.Slot) == null || world.ActorRoot(a.Slot) is not { } root) continue;
                    any = true;
                    if (root.gameObject.activeInHierarchy == own) continue;
                    if (_inconsistentFrames++ == 0)
                        _firstInconsistent = $"{a.Model}#{a.Slot} {(own ? "missing" : "drawn")} with {CameraModes.Instance.Drawn} drawn (frame {Time.frameCount})";
                    break;
                }
                if (any) _checkedFrames++;
            }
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

            // ---- Free: the game held, the view turned from where the game's camera stands ----
            modes.Ask(CameraMode.Free);
            yield return Seconds(.5, "free: entering");
            Verdict(modes.Drawn == CameraMode.Free, $"Free is drawn ({modes.Drawn})");
            if (_finish) yield break;
            // the turn with the most game-culled characters in view (a fixed half turn looked at the tent's wall)
            float freeYaw = modes.OrbitYaw, freeBest = freeYaw;
            int freeIn = -1;
            for (int i = 0; i < 12 && !_finish; i++)
            {
                modes.OrbitYaw = freeYaw + i * 30;
                yield return Seconds(.3, $"free: turning ({i * 30}°)");
                var c = Count(cam);
                if (c.InView > freeIn) { freeIn = c.InView; freeBest = freeYaw + i * 30; }
            }
            modes.OrbitYaw = freeBest;
            yield return Seconds(.5, "free: the kept turn");
            Log($"free: kept {Mathf.DeltaAngle(freeYaw, freeBest):F0}° from the game's view");
            yield return BeforeAfter(cam, "free");
            if (_finish) yield break;
            modes.Ask(CameraMode.Game);
            yield return Seconds(1, "back to the game's camera");
            var back = Count(cam);
            Verdict(back.Shown == back.GameDrawn, $"back in Game the characters shown are those the game drew ({back.Shown} shown, {back.GameDrawn} drawn by the game)");
            // every mode switch above (Game to Third, Third to Free, Free to Game, the rule switched for the pictures)
            Log($"switches: {_checkedFrames} frame(s) with game-culled characters checked, {_inconsistentFrames} drawn against the mode drawn{(_inconsistentFrames > 0 ? ": first " + _firstInconsistent : "")}");
            Verdict(_checkedFrames > 0 && _inconsistentFrames == 0, $"no frame draws a game-culled character against the mode drawn ({_inconsistentFrames} of {_checkedFrames})");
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
            var shots = new Texture2D?[2];
            yield return Shot(tag + "-before", shots, 0);
            yield return Seconds(.3, $"{tag}: picture");
            GameStateView.GameCameraCull = false;
            yield return Seconds(.4, $"{tag}: the new rule");
            var after = Count(cam);
            Log($"{tag} after (what our camera sees): {after}; {after.Names}");
            yield return Shot(tag + "-after", shots, 1);
            yield return Seconds(.3, $"{tag}: picture");
            Host.HoldPause(this, false);
            int changed = Changed(shots[0], shots[1]);
            foreach (var t in shots) if (t != null) Destroy(t);
            Log($"{tag}: {changed} pixel(s) differ between the old rule's picture and the new's");
            Verdict(before.InView > 0, $"{tag}: our view holds characters the game's camera culled ({before.InView})");
            Verdict(before.Drawing == 0, $"{tag}: with the old rule they are missing ({before.Drawing} drawing)");
            Verdict(after.Drawing == after.InView && after.InView > 0, $"{tag}: with the new rule they are drawn ({after.Drawing} of {after.InView})");
            // drawing is not seeing: a character behind a wall or just outside the box test counts above and changes
            // nothing on screen (the first run's Free pictures were the same file). The pictures must differ.
            Verdict(changed >= MinChangedPixels, $"{tag}: the new rule's picture shows more than the old's ({changed} pixel(s) differ, at least {MinChangedPixels})");
        }

        /// <summary>Pixels that must differ between the before and after pictures: a far character is a few hundred.</summary>
        private const int MinChangedPixels = 200;

        /// <summary>The pixels whose colour differs by more than a little between two pictures (-1 without both).</summary>
        private static int Changed(Texture2D? a, Texture2D? b)
        {
            if (a == null || b == null || a.width != b.width || a.height != b.height) return -1;
            var pa = a.GetPixels32();
            var pb = b.GetPixels32();
            int n = 0;
            for (int i = 0; i < pa.Length; i++)
                if (Math.Abs(pa[i].r - pb[i].r) + Math.Abs(pa[i].g - pb[i].g) + Math.Abs(pa[i].b - pb[i].b) > 24) n++;
            return n;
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

        /// <summary>The picture on screen this frame (also kept as a PNG under <c>--cull-clip</c>), compared afterwards.</summary>
        private IEnumerator Shot(string name, Texture2D?[] into, int at)
        {
            yield return new WaitForEndOfFrame();
            var shot = ScreenCapture.CaptureScreenshotAsTexture();
            into[at] = shot;
            if (_dir != null) File.WriteAllBytes(Path.Combine(_dir, name + ".png"), shot.EncodeToPNG());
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
