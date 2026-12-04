// FFXU (lane B26, ops-cameras): the operations menu and the camera modes, checked on the real game.
#nullable enable
using System;
using System.Collections;
using System.Globalization;
using System.IO;
using System.Text;
using FFXU.Runtime.Cameras;
using FFXU.Runtime.Operations;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.Rendering;
using Unity.Collections;

namespace FFXU.Runtime
{
    /// <summary>
    /// <c>--selftest-ops-cameras --devsave=7 --assume-focus</c> (Besaid, an open 3D map): each part of lane B26 on the
    /// real game, through a virtual keyboard so the keys take the player's path.
    /// <list type="number">
    /// <item>One tap of <c>\</c> reaches the game (one more press of DIK 0x2b sent) and opens nothing.</item>
    /// <item>A double tap opens the menu and sends the game nothing more; an arrow and Enter while it is open reach
    /// the game neither; a double tap closes it.</item>
    /// <item>Free: the camera moves (W held) while the game's update number stays put; leaving it, the game runs on.</item>
    /// <item>Third and First person: the leader walks (the forward key held), stays within a set distance of the
    /// camera, and walks away from the camera: the angle between its path and the view's forward is measured, with
    /// the orbit turned 90° from the game's view so the input turn is what makes it right.</item>
    /// <item>A battle (<c>--battle=F,G,N</c>, default 3,0,0) suspends Third person to Game; running from it (or its end)
    /// brings Third person back in the field.</item>
    /// </list>
    /// Any step without progress for <see cref="StallSeconds"/> fails at once and says where. <c>--ops-clip=DIR</c> keeps
    /// every rendered frame (60 fps cap) of each mode as JPEGs; <c>--ops-cost=S</c> measures the modes' cost per frame
    /// over S seconds in each mode.
    /// </summary>
    [DefaultExecutionOrder(1100)]
    internal sealed class OpsCamerasTest : MonoBehaviour
    {
        private const double StallSeconds = 5;
        private const float FollowLimit = 3.5f, WalkAngleLimit = 30;
        private const int FrameRate = 60;
        private Keyboard? _keys;
        private string? _clipDir;
        private int _costSeconds;
        private bool _finish;
        private string _where = "starting";
        private double _progress;
        private readonly StringBuilder _report = new StringBuilder();
        private ClipWriter? _clip;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (GameSettings.Flag("selftest-ops-cameras")) new GameObject("Operations and cameras check").AddComponent<OpsCamerasTest>();
        }

        private void Start()
        {
            _clipDir = GameSettings.Arg("ops-clip") is { } dir ? (Path.IsPathRooted(dir) ? dir : Path.Combine(Paths.Data, dir)) : null;
            _costSeconds = GameSettings.Int("ops-cost", 0);
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = FrameRate;
            if (_clipDir != null) { _clip = new ClipWriter(Path.GetFullPath(_clipDir)); StartCoroutine(ClipFrames()); }
            StartCoroutine(Run());
            StartCoroutine(Watch());
        }

        private void Progress(string where) { _where = where; _progress = Time.realtimeSinceStartupAsDouble; }

        /// <summary>The stall rule: no progress for <see cref="StallSeconds"/> fails the check where it stands.</summary>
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
            while (!_finish)
            {
                yield return end;
                if (GameHost.Instance?.View is { Current: { } s } view) _clip!.Frame(s, view);
            }
        }

        private static GameHost Host => GameHost.Instance!;
        private static Api.Snapshot? State => GameHost.Instance?.View.Current;

        private void Press(params Key[] keys)
        {
            _keys ??= InputSystem.AddDevice<Keyboard>();
            _keys.MakeCurrent();
            InputSystem.QueueStateEvent(_keys, new KeyboardState(keys));
        }

        private IEnumerator Frames(int n) { for (int i = 0; i < n; i++) yield return null; }

        private IEnumerator Seconds(double seconds, string where)
        {
            double end = Time.realtimeSinceStartupAsDouble + seconds;
            while (Time.realtimeSinceStartupAsDouble < end) { Progress(where); yield return null; }
        }

        private IEnumerator Tap(Key key, int hold = 3)
        {
            Press(key);
            yield return Frames(hold);
            Press();
            yield return Frames(2);
        }

        private static Vector3? Leader(Api.Snapshot s)
        {
            foreach (var f in GameHost.Instance!.View.Actors())
                if (f.Actor.Player && f.Shown) return f.Root.Origin;
            return null;
        }

        private void Verdict(bool ok, string what)
        {
            string line = $"{(ok ? "ok  " : "FAIL")} {what}";
            _report.AppendLine(line);
            Debug.Log($"ffx selftest ops-cameras: {line}");
            if (!ok) Finish(false, what);
        }

        private IEnumerator Run()
        {
            // ---- the developer save, settled ----
            _where = "waiting for developer save 7 in the field";
            double settleFrom = -1;
            while (!_finish)
            {
                var s = State;
                bool ready = s != null && s.World.Level.Contains("bsil") && s.World.PlayerControl && !s.World.Battle && Leader(s) != null
                    && StateView3D.Instance is { } w && w.MapLevel == s.World.Level && w.ModelsPending == 0 && OperationsMenu.Instance != null
                    && UI.Ui.Instance?.Pause.Warm == true;
                if (ready && settleFrom < 0) settleFrom = Time.realtimeSinceStartupAsDouble;
                if (!ready) settleFrom = -1;
                if (settleFrom >= 0 && Time.realtimeSinceStartupAsDouble - settleFrom > 1.5) break;
                yield return null;
            }
            if (_finish) yield break;
            var modes = CameraModes.Instance!;
            var menu = OperationsMenu.Instance!;
            Progress("in the field");
            Debug.Log($"ffx selftest ops-cameras: in the field at {State!.World.Level} map {State.World.Map}, update {State.Update}");

            // ---- 1. one tap reaches the game ----
            int before = GameInput.PressesSent[OperationsMenu.BackslashScan];
            yield return Tap(Key.Backslash);
            yield return Seconds(.6, "one tap of \\"); // past the double-tap window
            int after = GameInput.PressesSent[OperationsMenu.BackslashScan];
            Verdict(after == before + 1 && !OperationsMenu.Open, $"one tap of \\ reached the game ({after - before} press sent) and opened nothing (menu open: {OperationsMenu.Open})");

            // ---- 2. a double tap opens; the arrows and Enter stay the menu's; a double tap closes ----
            before = GameInput.PressesSent[OperationsMenu.BackslashScan];
            yield return Tap(Key.Backslash);
            yield return Tap(Key.Backslash);
            yield return Frames(2);
            int sentByDouble = GameInput.PressesSent[OperationsMenu.BackslashScan] - before;
            Verdict(OperationsMenu.Open, $"a double tap of \\ opened the menu (the first press went to the game as a single tap does: {sentByDouble} press sent, the second withheld)");
            Verdict(sentByDouble == 1, $"the double tap's second press was kept from the game ({sentByDouble} of 2 presses sent)");
            int downs = GameInput.PressesSent[0xd0], enters = GameInput.PressesSent[0x1c];
            int row = menu.Cursor;
            yield return Tap(Key.DownArrow);
            int moved = menu.Cursor;
            yield return Tap(Key.UpArrow);
            Verdict(GameInput.PressesSent[0xd0] == downs && moved != row, $"Down moved the menu's cursor ({row} to {moved}) and not the game's (Down presses sent: {GameInput.PressesSent[0xd0] - downs})");
            // Up from the first row comes round to the last (the state overlay's toggle): Enter flips it, twice
            var overlay = Host.GetComponent<StateOverlay>();
            bool shown = overlay != null && overlay.CompactShown;
            yield return Tap(Key.UpArrow);
            int last = menu.Cursor;
            yield return Tap(Key.Enter);
            bool flipped = overlay != null && overlay.CompactShown != shown;
            Shot("menu");
            yield return Tap(Key.Enter);
            yield return Tap(Key.DownArrow);
            Verdict(flipped && overlay!.CompactShown == shown, $"Enter applied the menu's row {last} (the state overlay shown, then hidden again)");
            yield return Seconds(.6, "menu open, past the double-tap window");
            yield return Tap(Key.Backslash);
            yield return Tap(Key.Backslash);
            yield return Frames(6);
            Verdict(!OperationsMenu.Open && GameInput.PressesSent[0x1c] == enters, $"a second double tap closed it (open: {OperationsMenu.Open}); no Enter reached the game ({GameInput.PressesSent[0x1c] - enters})");
            yield return Seconds(.6, "after closing");

            // ---- 3. Free: the camera moves, the game is held ----
            _clip?.Start("free", 240);
            modes.Ask(CameraMode.Free);
            yield return Frames(4);
            long held = State!.Update;
            var cam = StateView3D.ClassicCamera!;
            var from = cam.transform.position;
            Press(Key.W);
            yield return Seconds(1.5, "free camera, W held");
            Press(Key.W, Key.E);
            yield return Seconds(.7, "free camera, W and E held");
            Press();
            yield return Frames(4);
            float flown = (cam.transform.position - from).magnitude;
            long still = State!.Update;
            Verdict(modes.Drawn == CameraMode.Free && Host.Game!.IsPaused, $"Free is drawn and the game is held (paused: {Host.Game.IsPaused})");
            Verdict(flown > 20 && still - held <= 1, $"Free moved the camera {flown:F0} units while the game's update stayed at {held} (now {still})");
            yield return Cost(modes, "free");
            modes.Ask(CameraMode.Game);
            yield return Seconds(1, "back to Game from Free");
            Verdict(State!.Update > still + 10 && !Host.Game!.IsPaused, $"leaving Free, the game runs on from update {still} (now {State.Update})");

            // ---- 4. Third and First person: follow, and forward walks away from the camera ----
            yield return Walk(modes, CameraMode.Third, "third");
            if (_finish) yield break;
            yield return Walk(modes, CameraMode.First, "first");
            if (_finish) yield break;

            // ---- 5. a battle suspends Third person to Game, and its end brings it back ----
            modes.Ask(CameraMode.Third);
            yield return Seconds(1, "third person before the battle");
            Verdict(modes.Drawn == CameraMode.Third, $"Third person is drawn before the battle ({modes.Drawn}, waiting on: {modes.Suspended})");
            var parts = (GameSettings.Arg("battle") ?? "3,0,0").Split(',');
            if (!Host.Game!.RequestBattle(int.Parse(parts[0], CultureInfo.InvariantCulture), int.Parse(parts[1], CultureInfo.InvariantCulture), int.Parse(parts[2], CultureInfo.InvariantCulture)))
            { Finish(false, $"the battle was refused: {Host.Game.LastError}"); yield break; }
            _clip?.Start("battle", 300);
            bool suspended = false;
            double since = Time.realtimeSinceStartupAsDouble;
            while (!_finish)
            {
                var s = State!;
                if (s.World.Battle) { Progress("in the battle"); if (modes.Drawn != CameraMode.Game) { Verdict(false, $"Third person drawn in the battle ({modes.Drawn})"); yield break; } suspended = true; }
                else if (!suspended) Progress($"waiting for the battle ({Time.realtimeSinceStartupAsDouble - since:F0} s)");
                if (suspended && s.Menus.BattleWindow != 0) break;
                if (!suspended && Time.realtimeSinceStartupAsDouble - since > 30) { Finish(false, "no battle within 30 s"); yield break; }
                yield return null;
            }
            Verdict(suspended && modes.Suspended.Length > 0, $"the battle suspended Third person to Game ({modes.Suspended})");
            Shot("battle");
            // end it: Supercharge and Auto battle (the game's own boosters), confirming the turns and the results
            double nextTap = 0;
            while (!_finish)
            {
                var s = State!;
                double now = Time.realtimeSinceStartupAsDouble;
                if (!s.World.Battle && s.World.PlayerControl && modes.Drawn == CameraMode.Third) break;
                if (s.World.Battle || !s.World.PlayerControl || s.Menus.BattleEnd.Open || s.World.MapChange) Progress($"ending the battle (battle {s.World.Battle}, results {s.Menus.BattleEnd.Open}, drawn {modes.Drawn}, waiting on {modes.Suspended})");
                if (now >= nextTap)
                {
                    nextTap = now + .5;
                    if (s.World.Battle && !s.Boosters.Powerup) Host.Tap(0x3c);
                    else if (s.World.Battle && !s.Boosters.AutoBattle) Host.Tap(0x3e);
                    else Host.TapUpdates(0x1c, 2);
                }
                yield return null;
            }
            Verdict(modes.Drawn == CameraMode.Third, "after the battle, Third person came back in the field");
            Shot("after-battle");
            yield return Seconds(1, "third person after the battle");
            modes.Ask(CameraMode.Game);
            yield return Frames(4);
            Verdict(GameInput.Turn == GameInput.TurnIdentity && modes.HiddenRenderers == 0, "back in Game: no input turn, nothing hidden");
            Finish(true, "the operations menu, Free, Third and First person, and the battle's suspend");
        }

        /// <summary>
        /// A mode that follows the leader: the orbit turned 90° from the game's view (so a missing input turn would walk
        /// the leader sideways on the screen), the forward key held for 2.5 s, then the leader's path against the view.
        /// </summary>
        private IEnumerator Walk(CameraModes modes, CameraMode mode, string tag)
        {
            modes.Ask(mode);
            yield return Seconds(1, $"{tag}: settling");
            Verdict(modes.Drawn == mode, $"{CameraMath.Names[(int)mode]} is drawn ({modes.Drawn}, waiting on: {modes.Suspended})");
            if (_finish) yield break;
            var cam = StateView3D.ClassicCamera!;
            var game = modes.GameForward;
            // turn the view a quarter from the game's (the game's camera stays where it was)
            modes.OrbitYaw = Mathf.Atan2(game.x, game.y) * Mathf.Rad2Deg + 90;
            yield return Seconds(.6, $"{tag}: turned a quarter");
            Shot(tag + "-turned");
            _clip?.Start(tag, 240);
            var start = Leader(State!)!.Value;
            var viewForward = cam.transform.forward;
            float worst = 0;
            Press(Key.UpArrow);
            double end = Time.realtimeSinceStartupAsDouble + 2.5;
            var last = start;
            double lastMoved = Time.realtimeSinceStartupAsDouble;
            while (Time.realtimeSinceStartupAsDouble < end && !_finish)
            {
                if (State is not { } s || Leader(s) is not { } p) { yield return null; continue; }
                if ((p - last).sqrMagnitude > .25f) { last = p; lastMoved = Time.realtimeSinceStartupAsDouble; Progress($"{tag}: walking at {p:F0}"); }
                else if (Time.realtimeSinceStartupAsDouble - lastMoved > StallSeconds) break;
                if (!s.World.PlayerControl) break;
                float apart = (cam.transform.position - (p + Vector3.up * modes.LeaderHeight * .5f)).magnitude / Mathf.Max(1, modes.LeaderHeight);
                worst = Mathf.Max(worst, apart);
                yield return null;
            }
            Press();
            yield return Frames(6);
            var stop = Leader(State!)!.Value;
            var walked = stop - start;
            float angle = CameraMath.WalkAngle(walked, viewForward);
            float flat = new Vector2(walked.x, walked.z).magnitude;
            Debug.Log(string.Format(CultureInfo.InvariantCulture,
                "ffx selftest ops-cameras: {0}: walked {1:F1} units from {2:F0} to {3:F0}; view forward {4:F2}; game forward {5:F2}; angle {6:F1}°; turn {7}; camera at most {8:F2} leader heights away; cost {9:F3} ms",
                tag, flat, start, stop, viewForward, game, angle, GameInput.Turn, worst, modes.CostMs));
            Verdict(flat > modes.LeaderHeight * .8f, $"{tag}: the leader walked ({flat:F1} units)");
            Verdict(angle < WalkAngleLimit, $"{tag}: forward walked away from the camera (path {angle:F1}° from the view's forward, limit {WalkAngleLimit}°)");
            Verdict(worst < FollowLimit, $"{tag}: the camera followed within {FollowLimit} leader heights (at most {worst:F2})");
            if (mode == CameraMode.First) Verdict(modes.HiddenRenderers > 0, $"first: the leader's model is hidden ({modes.HiddenRenderers} renderers)");
            yield return Cost(modes, tag);
            modes.Ask(CameraMode.Game);
            yield return Seconds(.8, $"{tag}: back to Game");
            if (mode == CameraMode.First) Verdict(modes.HiddenRenderers == 0, "first: the leader's model shows again in Game");
        }

        private IEnumerator Cost(CameraModes modes, string tag)
        {
            if (_costSeconds <= 0) yield break;
            double end = Time.realtimeSinceStartupAsDouble + _costSeconds;
            double sum = 0, worst = 0;
            int frames = 0;
            while (Time.realtimeSinceStartupAsDouble < end)
            {
                Progress($"{tag}: measuring the cost");
                yield return null;
                double ms = modes.CostMs;
                sum += ms; worst = Math.Max(worst, ms); frames++;
            }
            Debug.Log(string.Format(CultureInfo.InvariantCulture, "ffx selftest ops-cameras: cost {0}: mean {1:F4} ms, worst running mean {2:F4} ms over {3} frames ({4:F1} fps)",
                tag, frames > 0 ? sum / frames : 0, worst, frames, frames / Math.Max(1.0, _costSeconds)));
        }

        private void Shot(string name)
        {
            if (_clipDir == null) return;
            ScreenCapture.CaptureScreenshot(Path.Combine(Path.GetFullPath(_clipDir), name + ".png"));
        }

        private void Finish(bool pass, string why)
        {
            if (_finish) return;
            _finish = true;
            CameraModes.Instance?.Ask(CameraMode.Game);
            if (_keys != null) InputSystem.QueueStateEvent(_keys, new KeyboardState());
            string line = $"ffx selftest: {(pass ? "PASS" : "FAIL")} (selftest-ops-cameras: {why})";
            if (pass) Debug.Log(line); else Debug.LogError(line);
            StartCoroutine(Exit(pass));
        }

        private static IEnumerator Exit(bool pass)
        {
            yield return new WaitForSecondsRealtime(1.5f); // the clip's last frames are written on worker threads
            Application.Quit(pass ? 0 : 1);
        }

        /// <summary>Every rendered frame of a part as a JPEG, with the game's update and time (lane R5's writer).</summary>
        private sealed class ClipWriter
        {
            private readonly string _dir;
            private string _tag = "";
            private int _left, _frame, _pending;
            private readonly StreamWriter _csv;
            public ClipWriter(string dir)
            {
                _dir = dir;
                Directory.CreateDirectory(dir);
                _csv = new StreamWriter(Path.Combine(dir, "frames.csv")) { AutoFlush = true };
                _csv.WriteLine($"# rows from the top: {!SystemInfo.graphicsUVStartsAtTop}; {SystemInfo.graphicsDeviceType}");
                _csv.WriteLine("clip,frame,update,mode,real_time_s");
            }
            public void Start(string tag, int frames) { _tag = tag; _left = frames; _frame = 0; Directory.CreateDirectory(Path.Combine(_dir, tag)); }
            public void Frame(Api.Snapshot s, GameStateView view)
            {
                if (_left <= 0) return;
                if (_pending > 24) { _csv.WriteLine($"{_tag},skipped,{s.Update},,{Time.realtimeSinceStartupAsDouble:F4}"); return; }
                _left--;
                var rt = RenderTexture.GetTemporary(Screen.width, Screen.height, 0, RenderTextureFormat.ARGB32);
                ScreenCapture.CaptureScreenshotIntoRenderTexture(rt);
                string file = Path.Combine(_dir, _tag, $"{_frame:0000}.jpg");
                _csv.WriteLine($"{_tag},{_frame},{s.Update},{CameraModes.Instance?.Drawn},{Time.realtimeSinceStartupAsDouble:F4}");
                _frame++;
                _pending++;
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
