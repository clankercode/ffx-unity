// FFXU (lane T1, fast-release): a short camera check for progress builds, beside lane B26's full one.
#nullable enable
using System.Collections;
using System.Globalization;
using FFXU.Runtime.Cameras;
using FFXU.Runtime.Operations;
using UnityEngine;
using UnityEngine.InputSystem;

namespace FFXU.Runtime
{
    /// <summary>
    /// <c>--selftest-ops-cameras=quick --devsave=7 --assume-focus</c>: each camera mode once, for a progress build, in
    /// well under 90 s (the full <c>--selftest-ops-cameras</c>, <see cref="OpsCamerasTest"/>, takes about 7 minutes and
    /// stays the lanes' check). A separate entry: it shares none of the full check's stages.
    /// <list type="number">
    /// <item>The operations menu: a double tap of <c>\</c> opens it, a second double tap closes it.</item>
    /// <item>Free: the camera moves (W held) while the game is held; leaving it, the game runs on.</item>
    /// <item>Third and First person: drawn, the leader walks with the forward key, and back in Game; First person hides
    /// the leader's model and Game shows it again.</item>
    /// </list>
    /// No battle, no look-around, no follow limits. Any step without progress for <see cref="StallSeconds"/> fails at
    /// once and says where.
    /// </summary>
    [DefaultExecutionOrder(1100)]
    internal sealed class OpsCamerasQuickTest : MonoBehaviour
    {
        private const double StallSeconds = 5;
        private const string Name = "selftest-ops-cameras=quick";
        private readonly SelfTestInput _input = new SelfTestInput();
        private bool _finish;
        private string _where = "starting";
        private int _progressVersion;
        private bool _progressSeen;
        private double _started;
        private int _startFrame;
        private readonly SelfTestProgress _stall = new("OpsCamerasQuick");

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (GameSettings.Arg("selftest-ops-cameras") == "quick") new GameObject("Quick camera check").AddComponent<OpsCamerasQuickTest>();
        }

        private void Start()
        {
            SelfTestInput.ApplyFrameCap(60);
            StartCoroutine(Run());
            StartCoroutine(Watch());
        }

        private void OnDestroy() => _input.Dispose();

        private static GameHost Host => GameHost.Instance!;
        private static Api.Snapshot? State => GameHost.Instance?.View.Current;

        private void Progress(string where) { _where = where; _progressVersion++; _progressSeen = true; }

        private IEnumerator Watch()
        {
            while (!_finish)
            {
                double now = Time.realtimeSinceStartupAsDouble;
                bool stalled = _progressSeen
                    ? _stall.Check(now, _where, _progressVersion, "the camera check to advance")
                    : _stall.Check(now, "boot", 0, SelfTestProgress.BootStallSeconds, "the developer save and the field");
                if (stalled) { Finish(false, _stall.Message); yield break; }
                yield return null;
            }
        }

        private IEnumerator Seconds(double seconds, string where) =>
            _input.WaitSeconds(seconds, () => Progress(where));

        private static Vector3? Leader()
        {
            foreach (var f in GameHost.Instance!.View.Actors())
                if (f.Actor.Player && f.Shown) return f.Root.Origin;
            return null;
        }

        private void Verdict(bool ok, string what)
        {
            Debug.Log($"ffx selftest ops-cameras-quick: {(ok ? "ok  " : "FAIL")} {what}");
            if (!ok) Finish(false, what);
        }

        private IEnumerator Run()
        {
            _where = "waiting for the developer save in the field";
            double settleFrom = -1;
            while (!_finish)
            {
                var s = State;
                bool ready = s != null && s.World.PlayerControl && !s.World.Battle && Leader() != null
                    && StateView3D.Instance is { } w && w.MapLevel == s.World.Level && w.ModelsPending == 0 && OperationsMenu.Instance != null
                    && UI.Ui.Instance?.Pause.Warm == true;
                if (ready && settleFrom < 0) settleFrom = Time.realtimeSinceStartupAsDouble;
                if (!ready) settleFrom = -1;
                if (settleFrom >= 0 && Time.realtimeSinceStartupAsDouble - settleFrom > 1.5) break;
                yield return null;
            }
            if (_finish) yield break;
            _started = Time.realtimeSinceStartupAsDouble;
            _startFrame = Time.frameCount;
            var modes = CameraModes.Instance!;
            Progress("in the field");
            Debug.Log($"ffx selftest ops-cameras-quick: in the field at {State!.World.Level}, update {State.Update}");

            // ---- the operations menu: open and close ----
            yield return _input.DoubleTapAndWait(Key.Backslash, () => OperationsMenu.Open, StallSeconds,
                onFrame: () => Progress("opening the operations menu"));
            Verdict(OperationsMenu.Open, "a double tap of \\ opened the operations menu");
            if (_finish) yield break;
            yield return Seconds(.6, "menu open, past the double-tap window");
            yield return _input.DoubleTapAndWait(Key.Backslash, () => !OperationsMenu.Open && !Host.Captured, StallSeconds,
                onFrame: () => Progress("closing the operations menu"));
            Verdict(!OperationsMenu.Open, "a second double tap closed it");
            if (_finish) yield break;
            yield return Seconds(.6, "after closing the menu");

            // ---- Free: the camera moves, the game is held, and runs on after ----
            modes.Ask(CameraMode.Free);
            yield return _input.WaitUntil(() => modes.Drawn == CameraMode.Free && Host.Game!.IsPaused, StallSeconds,
                () => Progress("waiting for Free camera and game pause"));
            long held = State!.Update;
            var cam = StateView3D.ClassicCamera!;
            var from = cam.transform.position;
            _input.Press(Key.W);
            yield return Seconds(1, "free camera, W held");
            _input.ReleaseKeys();
            yield return Seconds(.08, "free camera stopped");
            float flown = (cam.transform.position - from).magnitude;
            long still = State!.Update;
            Verdict(modes.Drawn == CameraMode.Free && flown > 10 && still - held <= 1,
                $"Free is drawn and moved {flown:F0} units while the game stayed at update {held} (now {still})");
            if (_finish) yield break;
            modes.Ask(CameraMode.Game);
            yield return Seconds(1, "back to Game from Free");
            Verdict(State!.Update > still + 10 && !Host.Game!.IsPaused, $"leaving Free, the game runs on (update {still} to {State.Update})");
            if (_finish) yield break;

            // ---- Third and First person: drawn, walk, leave ----
            yield return Walk(modes, CameraMode.Third);
            if (_finish) yield break;
            yield return Walk(modes, CameraMode.First);
            if (_finish) yield break;

            Verdict(GameInput.Turn == GameInput.TurnIdentity && modes.HiddenRenderers == 0, "back in Game: no input turn, nothing hidden");
            if (_finish) yield break;
            double elapsed = Time.realtimeSinceStartupAsDouble - _started;
            double fps = elapsed > 0.1 ? (Time.frameCount - _startFrame) / elapsed : 0;
            Finish(true, string.Format(CultureInfo.InvariantCulture,
                "the operations menu, Free, Third and First person, each once ({0:F0} s after the save settled, avg {1:F1} fps)", elapsed, fps));
        }

        /// <summary>A following mode: drawn, the forward key held for a second (towards the most open floor), and back to Game.</summary>
        private IEnumerator Walk(CameraModes modes, CameraMode mode)
        {
            string tag = CameraMath.Names[(int)mode];
            modes.Ask(mode);
            double drawnBy = Time.realtimeSinceStartupAsDouble + 10;
            while (modes.Drawn != mode && Time.realtimeSinceStartupAsDouble < drawnBy && !_finish)
            {
                Progress($"{tag}: waiting to be drawn ({modes.Suspended})");
                yield return null;
            }
            Verdict(modes.Drawn == mode, $"{tag} is drawn ({modes.Drawn}, waiting on: {modes.Suspended})");
            if (_finish) yield break;
            // face the longest run of open floor, so a wall doesn't stop the walk
            var here = Leader()!.Value;
            var game = modes.GameForward;
            float gameYaw = Mathf.Atan2(game.x, game.y) * Mathf.Rad2Deg, bestYaw = gameYaw, bestRun = -1;
            foreach (float offset in new[] { 0f, 90f, -90f, 180f })
            {
                float yaw = gameYaw + offset;
                float run = modes.OpenRun(here, new Vector2(Mathf.Sin(yaw * Mathf.Deg2Rad), Mathf.Cos(yaw * Mathf.Deg2Rad)), 200);
                if (run > bestRun) { bestRun = run; bestYaw = yaw; }
            }
            modes.OrbitYaw = bestYaw;
            yield return Seconds(.5, $"{tag}: turned to the open floor ({bestRun:F0} units)");
            var start = Leader()!.Value;
            var last = start;
            _input.Press(Key.UpArrow);
            double end = Time.realtimeSinceStartupAsDouble + 1.2, lastMoved = Time.realtimeSinceStartupAsDouble;
            while (Time.realtimeSinceStartupAsDouble < end && !_finish)
            {
                yield return null;
                if (Leader() is not { } p) continue;
                if ((p - last).sqrMagnitude > .25f) { last = p; lastMoved = Time.realtimeSinceStartupAsDouble; Progress($"{tag}: walking"); }
                else if (Time.realtimeSinceStartupAsDouble - lastMoved > 2) break;
            }
            _input.ReleaseKeys();
            yield return Seconds(.1, $"{tag}: walk stopped");
            float walked = new Vector2(last.x - start.x, last.z - start.z).magnitude;
            Verdict(walked > 10, $"{tag}: the leader walked ({walked:F1} units)");
            if (mode == CameraMode.First) Verdict(modes.HiddenRenderers > 0, $"{tag}: the leader's model is hidden ({modes.HiddenRenderers} renderers)");
            if (_finish) yield break;
            modes.Ask(CameraMode.Game);
            yield return Seconds(.8, $"{tag}: back to Game");
            Verdict(modes.Drawn == CameraMode.Game, $"{tag}: left for Game ({modes.Drawn})");
        }

        private void Finish(bool pass, string why)
        {
            if (_finish) return;
            _finish = true;
            CameraModes.Instance?.Ask(CameraMode.Game);
            _input.Dispose();
            string line = $"ffx selftest: {(pass ? "PASS" : "FAIL")} ({Name}: {why})";
            if (pass) Debug.Log(line); else Debug.LogError(line);
            StartCoroutine(Exit(pass));
        }

        private static IEnumerator Exit(bool pass)
        {
            yield return new WaitForSecondsRealtime(.5f);
            SelfTestExit.Quit(pass ? 0 : 1);
        }
    }
}
