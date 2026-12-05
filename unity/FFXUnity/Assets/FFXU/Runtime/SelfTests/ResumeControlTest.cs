// FFXU (lane B42, resume-control): after a load the leader answers the controls in the game's camera.
#nullable enable
using System;
using System.Collections;
using FFXU.Runtime.Cameras;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

namespace FFXU.Runtime
{
    /// <summary>
    /// <c>--selftest-resume-control</c> with <c>--loadpack=SAVE</c> (the title's load) or <c>--devsave=N</c>, and
    /// <c>--assume-focus</c> on a hidden run. Once the game hands the control to the player in the field, with the game's
    /// camera, it holds the up arrow for a second (a virtual keyboard: the player's path) and fails if the leader did not
    /// move. Each step logs what holds the input (<see cref="GameHost.InputState"/>). With <c>--resume-cycle</c> a leader
    /// that did not move is tried again after the camera modes are cycled (Free, Third, Game, as the owner did), to tell
    /// which state the cycle changed. Fails within about 5 s of no progress (RULES), and after <c>--selftest-timeout</c>
    /// (180 s) for the load.
    /// </summary>
    [DefaultExecutionOrder(1100)]
    internal sealed class ResumeControlTest : MonoBehaviour
    {
        private const float MoveLimit = 2f; // world units the leader must walk in the held second
        private Keyboard? _keys;
        private bool _finish;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (GameSettings.Flag("selftest-resume-control")) new GameObject("Resume control check").AddComponent<ResumeControlTest>();
        }

        private void Start() => StartCoroutine(Run());

        private static GameHost Host => GameHost.Instance!;

        private static Vector3? Leader()
        {
            foreach (var f in GameHost.Instance!.View.Actors())
                if (f.Actor.Player && f.Shown) return f.Root.Origin;
            return null;
        }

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

        private static void Say(string what) => Debug.Log($"ffx selftest resume-control: {what}");

        private static string State()
        {
            var host = Host;
            var s = host.View.Current;
            var modes = CameraModes.Instance;
            return $"update {s?.Update}, map {s?.World.Map} {s?.World.Level}, control {s?.World.PlayerControl}, battle {s?.World.Battle}, " +
                $"camera asked {CameraModes.Asked} drawn {modes?.Drawn} ({modes?.Suspended}), {host.InputState()}";
        }

        private bool Ready()
        {
            if (GameHost.Instance is not { Started: true } host || host.StartupPackPending || host.View.Current is not { } s) return false;
            return s.World.PlayerControl && !s.World.Battle && !s.World.MapChange && Leader() != null
                && StateView3D.Instance is { } w && w.MapLevel == s.World.Level && w.ModelsPending == 0;
        }

        /// <summary>Holds Up for a second; the leader's walk in world units (negative: no leader).</summary>
        private IEnumerator Walk(string tag, float[] result)
        {
            var from = Leader();
            Say($"{tag}: before Up: {State()}");
            Press(Key.UpArrow);
            double end = Time.realtimeSinceStartupAsDouble + 1;
            int frame = 0;
            // the farthest the leader got while shown: a walk that starts a scene or leaves the room hides it
            float farthest = from == null ? -1 : 0;
            while (Time.realtimeSinceStartupAsDouble < end)
            {
                if (frame++ == 10) Say($"{tag}: Up held: {State()}");
                if (from is { } a && Leader() is { } b) farthest = Mathf.Max(farthest, Vector3.Distance(a, b));
                yield return null;
            }
            Press();
            for (int i = 0; i < 20; i++) yield return null;
            result[0] = farthest;
            Say($"{tag}: the leader walked {farthest:F1} units (after: {State()})");
        }

        private IEnumerator Run()
        {
            double deadline = Time.realtimeSinceStartupAsDouble + GameSettings.Int("selftest-timeout", 180);
            double next = 0, readySince = -1;
            while (true)
            {
                double now = Time.realtimeSinceStartupAsDouble;
                if (now > deadline) { Finish(false, $"the field with the player's control never came: {State()}"); yield break; }
                if (GameHost.Instance is { Error: { Length: > 0 } error }) { Finish(false, $"the game failed: {error}"); yield break; }
                bool ready = Ready();
                if (ready && readySince < 0) readySince = now;
                if (!ready) readySince = -1;
                if (now >= next && GameHost.Instance is { Started: true }) { next = now + 1; Say($"waiting: {State()}"); }
                if (readySince >= 0 && now - readySince > 1.5) break;
                yield return null;
            }
            Say($"in the field: {State()}");
            var walked = new float[1];
            yield return Walk("game camera", walked);
            if (walked[0] >= MoveLimit) { Finish(true, $"the leader walked {walked[0]:F1} units with Up held for 1 s in the game's camera"); yield break; }
            string stuck = $"the leader walked {walked[0]:F1} units (under {MoveLimit}) with Up held for 1 s in the game's camera";
            if (!GameSettings.Flag("resume-cycle") || CameraModes.Instance is not { } modes) { Finish(false, stuck); yield break; }
            // the owner's way out: the camera modes cycled and back to the game's
            foreach (var mode in new[] { CameraMode.Free, CameraMode.Third, CameraMode.Game })
            {
                modes.Ask(mode);
                for (int i = 0; i < 40; i++) yield return null;
                Say($"after asking {mode}: {State()}");
            }
            yield return Walk("after the cycle", walked);
            Finish(false, $"{stuck}; after the camera modes' cycle it walked {walked[0]:F1}");
        }

        private void Finish(bool pass, string why)
        {
            if (_finish) return;
            _finish = true;
            if (_keys != null) InputSystem.QueueStateEvent(_keys, new KeyboardState());
            string line = $"ffx selftest: {(pass ? "PASS" : "FAIL")} (selftest-resume-control: {why})";
            if (pass) Debug.Log(line); else Debug.LogError(line);
            StartCoroutine(Exit(pass));
        }

        private static IEnumerator Exit(bool pass)
        {
            yield return new WaitForSecondsRealtime(1f);
            Application.Quit(pass ? 0 : 1);
        }
    }
}
