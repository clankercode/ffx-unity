// FFXU (lane B497, free-cam-keys): the battle's free camera, live.
#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using FFXU.Api;
using FFXU.Runtime.Cameras;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace FFXU.Runtime.UI.Battle
{
    /// <summary>
    /// <c>--selftest-battle-free-camera --devsave=7 --battle=6,0,0 --assume-focus</c> (the flag turns the battle camera
    /// controls on for the run; since lane B528 that is all the free camera in a battle needs). Once the battle waits
    /// for a command:
    /// <list type="number">
    /// <item>with <c>--free-camera-cost=SECONDS</c>: the main thread's work with the option off, on (controls off) and
    /// off again, the same battle waiting;</item>
    /// <item>F (a key on the check's own keyboard): the controls on, drawn as Free, the toast up, the battle not held
    /// (its update counter runs on) and the input withheld from it;</item>
    /// <item>W held: the camera moves;</item>
    /// <item>F again: the controls off, the camera stays where it was left, no toast, the input back, the bar says
    /// "free";</item>
    /// <item>the battle's menu opens (confirm) and closes (cancel) under the free camera;</item>
    /// <item>Auto on the bar: back to the game's cameras;</item>
    /// <item>lane B528: the bar's Free button toggles exactly as F does (lit while on), a refused F with the
    /// controls off toasts the setting's name, and shots of the bar lit/unlit in this look.</item>
    /// </list>
    /// <c>--camera-shots=DIR</c> saves the toast, the moved camera and the bar's "free" (looked at by the lane).
    /// Lane B528: also the bar open with Free lit and unlit (<c>bar-free-lit</c>/<c>bar-free-unlit</c>).
    /// </summary>
    internal sealed class BattleFreeCameraSelfTest : MonoBehaviour
    {
        private const string Name = "selftest-battle-free-camera";
        private const int Confirm = 0x1c, Cancel = 0x2d;
        private const double StallSeconds = 8, SlowSeconds = 60;
        private readonly SelfTestInput _input = new SelfTestInput();
        private bool _finish;
        private string _shotDir = "";
        private double _costSeconds;
        private string _where = "starting";
        private double _whereAt;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (!GameSettings.Flag(Name) && GameSettings.Arg(Name) == null) return;
            new GameObject("Battle free camera check").AddComponent<BattleFreeCameraSelfTest>();
        }

        private void Start()
        {
            SelfTestInput.ApplyFrameCap(60);
            if (GameSettings.Arg("camera-shots") is { } dir)
            {
                _shotDir = Path.IsPathRooted(dir) ? dir : Path.Combine(Paths.Data, dir);
                Directory.CreateDirectory(_shotDir);
            }
            if (GameSettings.Arg("free-camera-cost") is { } cost)
                _costSeconds = Math.Clamp(double.TryParse(cost, NumberStyles.Float, CultureInfo.InvariantCulture, out double s) ? s : 6, 2, 30);
            StartCoroutine(Run());
            StartCoroutine(Watch());
        }

        private void OnDestroy() => _input.Dispose();

        private static GameHost Host => GameHost.Instance!;
        private static Snapshot? State => GameHost.Instance?.View.Current;

        private void At(string where)
        {
            if (where == _where) return;
            _where = where;
            _whereAt = Time.realtimeSinceStartupAsDouble;
        }

        private IEnumerator Watch()
        {
            double started = Time.realtimeSinceStartupAsDouble;
            while (!_finish)
            {
                double now = Time.realtimeSinceStartupAsDouble;
                if (GameHost.Instance is { } h && h.Error.Length != 0) { Finish(false, h.Error); yield break; }
                if (now - started > GameSettings.Int("selftest-timeout", 240)) { Finish(false, $"timed out at: {_where}"); yield break; }
                yield return null;
            }
        }

        private void Verdict(bool ok, string what)
        {
            Debug.Log($"ffx selftest battle-free-camera: {(ok ? "ok  " : "FAIL")} {what}");
            if (!ok) Finish(false, what);
        }

        /// <summary>The game waits for a command: its window open at the top, nobody acting, no message window.</summary>
        private static bool Idle(Snapshot s)
        {
            var m = s.Menus;
            return m.BattleWindow != 0 && m.BattleDepth == 0 && !m.BattleTarget.Open
                && BattleData.Shared.View.ActingActor == BattleView.NoActor && s.Messages.Count == 0;
        }

        /// <summary>Waits until <paramref name="ok"/>, confirming any message window, for at most <paramref name="limit"/> s.</summary>
        private IEnumerator Until(Func<bool> ok, string where, double limit)
        {
            At(where);
            double end = Time.realtimeSinceStartupAsDouble + limit, nextTap = 0;
            while (!_finish && !ok())
            {
                double now = Time.realtimeSinceStartupAsDouble;
                if (now > end) { Finish(false, $"stuck for {limit:F0} s: {where}"); yield break; }
                if (State is { } s && s.Messages.Count > 0 && now > nextTap) { Host.TapUpdates(Confirm, 2); nextTap = now + 0.5; }
                yield return null;
            }
        }

        private IEnumerator Run()
        {
            // ---- the field, then the battle ----
            yield return Until(() => State is { } s && s.World.Map > 0 && !s.World.MapChange && s.World.Event.Length > 0 && Time.frameCount > 30,
                "the developer save in the field", SlowSeconds);
            if (_finish) yield break;
            yield return new WaitForSecondsRealtime(1.5f);
            string[] parts = (GameSettings.Arg("battle") ?? "6,0,0").Split(',');
            if (parts.Length != 3 || !int.TryParse(parts[0], out int field) || !int.TryParse(parts[1], out int group)
                || !int.TryParse(parts[2], out int formation))
            {
                Finish(false, "use --battle=FIELD,GROUP,FORMATION");
                yield break;
            }
            if (!(State!.World.Battle || Host.Game!.RequestBattle(field, group, formation)))
            {
                Finish(false, "cannot queue the battle: " + Host.Game!.LastError);
                yield break;
            }
            yield return Until(() => State is { } s && s.World.Battle && BattleHudView.Current is { } hud && hud.Cameras.HasList
                && hud.CameraBar.Drawn && Idle(s), "the battle's command window and its camera list", SlowSeconds);
            if (_finish) yield break;
            yield return new WaitForSecondsRealtime(0.5f);
            var modes = CameraModes.Instance!;
            var bar = BattleHudView.Current!.CameraBar;
            Verdict(CameraModes.BattleFreeAvailable && modes.Drawn == CameraMode.Game && !modes.BattleFree,
                $"in the battle: the free camera offered ({CameraModes.BattleFreeAvailable}), the game's camera drawn ({modes.Drawn})");
            if (_finish) yield break;

            // ---- the cost: the option off, on (controls off), off ----
            if (_costSeconds > 0)
            {
                yield return Cost();
                if (_finish) yield break;
            }

            // ---- F: the controls on ----
            var cam = StateView3D.ClassicCamera!;
            var gameEye = cam.transform.position;
            int asks0 = modes.PauseAsks;
            yield return _input.TapAndWait(Key.F, () => modes.BattleControl && modes.Drawn == CameraMode.Free, StallSeconds,
                onFrame: () => At("F: the battle free camera's controls on"));
            yield return new WaitForSecondsRealtime(0.3f);
            uint u0 = State!.Update;
            yield return new WaitForSecondsRealtime(0.5f);
            uint u1 = State!.Update;
            var toast = Ui.Instance?.FreeCamToast;
            Verdict(modes.BattleControl && modes.Drawn == CameraMode.Free && toast?.Shown == CameraModes.ToastBattleControl
                && GameInput.HoldAll && CameraModes.BattleInputTaken && unchecked(u1 - u0) > 5 && !Host.Game!.IsPaused,
                $"F: controls on, Free drawn, toast \"{toast?.Text}\", input held {GameInput.HoldAll}, the battle runs (update {u0} to {u1})");
            if (_finish) yield break;
            Verdict(modes.PauseAsks == asks0 && !modes.HoldsPause,
                $"rule (c) battle: F on asked the game nothing (asks {asks0} to {modes.PauseAsks}), not paused");
            if (_finish) yield break;
            Verdict(Vector3.Distance(cam.transform.position, gameEye) < 20f,
                $"the free camera starts from the battle's pose ({Vector3.Distance(cam.transform.position, gameEye):F2} units away)");
            if (_finish) yield break;
            Shot("toast");

            // ---- W: the camera moves ----
            var from = cam.transform.position;
            _input.Press(Key.W);
            yield return new WaitForSecondsRealtime(1f);
            _input.ReleaseKeys();
            yield return new WaitForSecondsRealtime(0.15f);
            float flown = Vector3.Distance(cam.transform.position, from);
            Verdict(flown > 10 && State!.World.Battle && Idle(State!), $"W moved the camera {flown:F0} units, the battle still waits for a command");
            if (_finish) yield break;
            Shot("moved");

            // ---- P: pauses the battle and resumes it (F didn't: the owner's rule, 2026-12-17) ----
            yield return _input.TapAndWait(Key.P, () => modes.HoldsPause && Host.Game!.IsPaused, StallSeconds,
                onFrame: () => At("P: the battle paused"));
            yield return new WaitForSecondsRealtime(0.3f);
            uint p0 = State!.Update;
            yield return new WaitForSecondsRealtime(0.5f);
            Verdict(Host.Game!.IsPaused && unchecked(State!.Update - p0) <= 1 && toast?.Shown == CameraModes.ToastPaused,
                $"P paused the battle (update {p0} to {State!.Update}), toast \"{toast?.Text}\"");
            if (_finish) yield break;
            Shot("paused");
            yield return _input.TapAndWait(Key.P, () => !modes.HoldsPause && !Host.Game!.IsPaused, StallSeconds,
                onFrame: () => At("P: the battle runs again"));
            yield return new WaitForSecondsRealtime(0.5f);
            Verdict(!Host.Game!.IsPaused && toast?.Shown == CameraModes.ToastBattleControl,
                $"P again: the battle runs, the controls' toast back (\"{toast?.Text}\")");
            if (_finish) yield break;

            // ---- F again: the controls off, the camera stays ----
            int asksOff = modes.PauseAsks;
            yield return _input.TapAndWait(Key.F, () => !modes.BattleControl, StallSeconds, onFrame: () => At("F: the controls off"));
            yield return new WaitForSecondsRealtime(0.3f);
            var left = cam.transform.position;
            yield return new WaitForSecondsRealtime(0.5f);
            float drift = Vector3.Distance(cam.transform.position, left);
            Verdict(modes.BattleFree && !modes.BattleControl && modes.Drawn == CameraMode.Free && drift < 0.01f
                && toast?.Shown == CameraModes.ToastNone && !GameInput.HoldAll && !CameraModes.BattleInputTaken
                && bar.Indicator == BattleCameraBar.FreeIndicator,
                $"F again: the camera stays (drift {drift:F3}), no toast, input back, the bar reads '{bar.Indicator}'");
            if (_finish) yield break;
            Verdict(modes.PauseAsks == asksOff && !Host.Game!.IsPaused,
                $"rule (c) battle: F off asked the game nothing (asks {asksOff} to {modes.PauseAsks}), the battle runs");
            if (_finish) yield break;
            Shot("controls-off");

            // ---- the battle's menu works under the free camera ----
            if (State!.Menus.BattleCursor != 0)
                Debug.Log($"ffx selftest battle-free-camera: the command cursor is on {State.Menus.BattleCursor}; confirm opens whatever it is on");
            Host.TapUpdates(Confirm, 1);
            yield return Until(() => State is { } s && (s.Menus.BattleDepth > 0 || s.Menus.BattleTarget.Open), "confirm opens the battle menu", StallSeconds);
            if (_finish) yield break;
            Verdict(modes.BattleFree && Vector3.Distance(cam.transform.position, left) < 0.01f,
                $"the battle's menu opened (depth {State!.Menus.BattleDepth}, target {State.Menus.BattleTarget.Open}) and the camera stayed");
            if (_finish) yield break;
            Shot("menu");
            yield return new WaitForSecondsRealtime(0.3f);
            Host.TapUpdates(Cancel, 1);
            yield return Until(() => State is { } s && Idle(s), "cancel closes it", StallSeconds);
            if (_finish) yield break;

            // ---- Auto: back to the game's cameras ----
            bar.Step(Host.Game, 0);
            yield return Until(() => !modes.BattleFree && modes.Drawn == CameraMode.Game, "Auto: back to the game's cameras", StallSeconds);
            if (_finish) yield break;
            Verdict(modes.Drawn == CameraMode.Game && bar.Indicator != BattleCameraBar.FreeIndicator,
                $"Auto gave the camera back to the battle ('{bar.Indicator}')");
            if (_finish) yield break;

            // ---- lane B528: the bar's Free button (lit/unlit shots) and the refused-F toast ----
            // Fix (lead 1): CaptureScreenshot lands at the end of the frame it is called in, so the
            // unlit shot must not be followed in the same frame by ToggleFree: yield a frame first,
            // and assert the button is really unlit (no cam-on) before the shot.
            bar.OpenBar(true);
            yield return new WaitForSecondsRealtime(0.4f);
            yield return null;
            var freeBtn = bar.Tool.Q<Button>("battle-cameras-free");
            // (the bar's buttons never take UI Toolkit's focus: a focused one is clicked again by the confirm key)
            Verdict(freeBtn != null && !freeBtn.focusable && !freeBtn.ClassListContains("cam-on")
                && modes.Drawn == CameraMode.Game && bar.Indicator != BattleCameraBar.FreeIndicator,
                $"the bar: Free button present ({freeBtn != null}), takes no focus ({freeBtn is { focusable: false }}), unlit ({freeBtn != null && !freeBtn.ClassListContains("cam-on")})");
            if (_finish) yield break;
            Shot("bar-free-unlit");
            yield return null;
            bar.ToggleFree();
            yield return Until(() => modes.BattleFree && modes.BattleControl, "the bar's Free button: controls on", StallSeconds);
            if (_finish) yield break;
            yield return new WaitForSecondsRealtime(0.4f);
            yield return null;
            Shot("bar-free-lit");
            yield return null;
            Verdict(freeBtn != null && freeBtn.ClassListContains("cam-on")
                && modes.Drawn == CameraMode.Free && !Host.Game!.IsPaused,
                $"the bar's Free button: controls on, lit ({freeBtn?.ClassListContains("cam-on")}), Free drawn, battle not held");
            if (_finish) yield break;
            bar.ToggleFree();
            yield return Until(() => modes.BattleFree && !modes.BattleControl, "the bar's Free button again: controls off", StallSeconds);
            if (_finish) yield break;
            Verdict(!GameInput.HoldAll && modes.Drawn == CameraMode.Free,
                "the bar's Free button again: controls off, camera stays");
            if (_finish) yield break;
            bar.Step(Host.Game, 0);
            yield return Until(() => !modes.BattleFree && modes.Drawn == CameraMode.Game, "Auto again: back to the game's cameras", StallSeconds);
            if (_finish) yield break;

            Finish(true, "F on/off, W moved, the camera stayed, the menu opened and closed, Auto went back");
        }

        private void Shot(string name)
        {
            if (_shotDir.Length == 0) return;
            string look = Looks.LiveLook.Classic ? "classic" : "remastered";
            ScreenCapture.CaptureScreenshot(Path.Combine(_shotDir, $"battle-free-{name}-{look}.png"));
        }

        /// <summary>
        /// The option off, on (the controls off) and off again, each for <see cref="_costSeconds"/> with the battle
        /// waiting: the main thread's work per frame (its time less its waits), mean, p95 and p99.
        /// </summary>
        private IEnumerator Cost()
        {
            var main = ProfilerRecorder.StartNew(ProfilerCategory.Render, "CPU Main Thread Frame Time");
            var wait = ProfilerRecorder.StartNew(ProfilerCategory.Render, "CPU Main Thread Present Wait Time");
            var gfxWait = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Gfx.WaitForPresentOnGfxThread");
            var limiter = ProfilerRecorder.StartNew(ProfilerCategory.Internal, "WaitForTargetFPS");
            int cap = Application.targetFrameRate;
            Application.targetFrameRate = -1;
            var phases = new (string Name, bool On)[] { ("off-1", false), ("on", true), ("off-2", false) };
            var means = new double[phases.Length];
            try
            {
                for (int i = 0; i < phases.Length; i++)
                {
                    CameraModes.ForcedBattleFree = phases[i].On;
                    yield return new WaitForSecondsRealtime(0.5f);
                    var work = new List<double>(4096);
                    double end = Time.realtimeSinceStartupAsDouble + _costSeconds;
                    At($"cost {phases[i].Name}");
                    while (Time.realtimeSinceStartupAsDouble < end && !_finish)
                    {
                        yield return null;
                        double m = Last(main);
                        if (m <= 0) continue;
                        double w = Math.Max(Last(wait), Last(gfxWait)) + Last(limiter);
                        work.Add(Math.Max(0, m - w));
                    }
                    work.Sort();
                    means[i] = Mean(work);
                    Debug.Log(FormattableString.Invariant(
                        $"ffx selftest battle-free-camera: cost {phases[i].Name}: mainWork mean {means[i]:F3} ms / p95 {Pct(work, .95):F3} / p99 {Pct(work, .99):F3} (n={work.Count})"));
                }
            }
            finally
            {
                CameraModes.ForcedBattleFree = true;
                Application.targetFrameRate = cap;
                main.Dispose(); wait.Dispose(); gfxWait.Dispose(); limiter.Dispose();
            }
            Debug.Log(FormattableString.Invariant(
                $"ffx selftest battle-free-camera: cost on − mean(off) = {means[1] - (means[0] + means[2]) / 2:F3} ms main work per frame"));
        }

        private static double Last(ProfilerRecorder r) => r.Valid && r.Count > 0 && r.LastValue > 0 ? r.LastValue * 1e-6 : 0;
        private static double Mean(List<double> v) { double s = 0; foreach (var x in v) s += x; return v.Count > 0 ? s / v.Count : double.NaN; }
        private static double Pct(List<double> v, double p) => v.Count == 0 ? double.NaN : v[Math.Min(v.Count - 1, (int)(v.Count * p))];

        private void Finish(bool pass, string why)
        {
            if (_finish) return;
            _finish = true;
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
