// FFXU (lane B54, controls-extra): FFXU's own keys rebind on the Controls page and take effect in play.
#nullable enable
using System;
using System.Collections;
using System.IO;
using FFXU.Runtime.UI;
using UnityEngine;
using UnityEngine.InputSystem;

namespace FFXU.Runtime
{
    /// <summary>
    /// <c>--selftest-controls --devsave=N --assume-focus [--controls-shot=DIR] [--bind=fps:KEY]</c>. Once the field has
    /// the player's control it opens Settings › Controls (a picture with <c>--controls-shot</c>), asks the FPS display's
    /// row for C (the game's Confirm: it must be refused and name it), then for K (bound). With <c>--bind=fps:KEY</c>
    /// the page is left alone and the run's binding is used instead. Back in play, through a virtual keyboard, the
    /// FPS display's old key (-) must not toggle it and its new key must, twice. Every step fails after 5 s without
    /// progress; the whole run after <c>--selftest-timeout</c> (180 s).
    /// </summary>
    [DefaultExecutionOrder(1100)]
    internal sealed class ControlsTest : MonoBehaviour
    {
        private const double StepLimit = 5;
        private readonly SelfTestInput _input = new SelfTestInput();
        private bool _finish;
        private int _waitSerial;
        private readonly SelfTestProgress _stall = new("Controls");

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (GameSettings.Flag("selftest-controls")) new GameObject("Controls check").AddComponent<ControlsTest>();
        }

        private void Start() => StartCoroutine(Run());

        private void OnDestroy() => _input.Dispose();

        private static void Say(string what) => Debug.Log($"ffx selftest controls: {what}");

        private static bool Ready() =>
            GameHost.Instance is { Started: true } host && !host.StartupPackPending && host.View.Current is { } s
            && s.World.PlayerControl && !s.World.Battle && !s.World.MapChange && Ui.Instance is { Pause: { Warm: true } };

        private IEnumerator WaitUntil(Func<bool> condition, string step)
        {
            int serial = ++_waitSerial;
            while (!condition())
            {
                if (_stall.Check(Time.realtimeSinceStartupAsDouble, step, serial, $"{step} to complete"))
                { Finish(false, _stall.Message); yield break; }
                yield return null;
            }
        }

        /// <summary>Taps <paramref name="key"/> and waits; true when the FPS display's wish flipped.</summary>
        private IEnumerator Tap(Key key, bool[] flipped)
        {
            bool before = FpsHud.Requested;
            yield return _input.TapAndWait(key, () => FpsHud.Requested != before, 0.5);
            flipped[0] = FpsHud.Requested != before;
            Say($"{key}: FPS display {(flipped[0] ? "toggled" : "unchanged")} ({before} -> {FpsHud.Requested})");
            yield return _input.WaitSeconds(0.08);
        }

        private IEnumerator Run()
        {
            double deadline = Time.realtimeSinceStartupAsDouble + GameSettings.Int("selftest-timeout", 180);
            double readySince = -1;
            while (true)
            {
                double now = Time.realtimeSinceStartupAsDouble;
                if (now > deadline) { Finish(false, "the field with the player's control never came"); yield break; }
                if (GameHost.Instance is { Error: { Length: > 0 } error }) { Finish(false, $"the game failed: {error}"); yield break; }
                if (_stall.Check(now, "controls boot", 0, SelfTestProgress.BootStallSeconds, "the field with player control"))
                { Finish(false, _stall.Message); yield break; }
                if (Ready()) { if (readySince < 0) readySince = now; } else readySince = -1;
                if (readySince >= 0 && now - readySince > 1.5) break;
                yield return null;
            }
            var ui = Ui.Instance!;
            // an automated run never installs the FPS HUD (and so never reads its key): the check installs its key reader
            if (FindAnyObjectByType<FpsOverlay>() is { } overlay) FpsHud.InstallForTest(overlay);
            else { Finish(false, "the FPS overlay was not installed"); yield break; }
            for (int i = 0; i < 3; i++) yield return null;
            var defaults = new UserSettings();
            Say($"in the field; FPS display key {FfxuKeys.KeyOf(FfxuAction.FpsHud)}, default {FfxuKeys.KeyOf(defaults, FfxuAction.FpsHud)}");

            // the Controls page: a picture, a refused key, a bound one
            string? shotDir = GameSettings.Arg("controls-shot");
            bool fromArg = GameSettings.Arg("bind") != null;
            // F10 opens Settings: the table's key, through the player's path
            yield return _input.Tap(FfxuKeys.KeyOf(FfxuAction.Settings));
            yield return WaitUntil(() => ui.Pause.Screen == "Options", "Settings to open");
            if (_finish) yield break;
            if (ui.Pause.Screen != "Options") { Finish(false, $"Settings did not open (screen '{ui.Pause.Screen}')"); yield break; }
            ui.Pause.SetCategoryForTest(OptionsPanel.ControlsPage);
            for (int i = 0; i < 20; i++) yield return null;
            if (shotDir != null)
            {
                Directory.CreateDirectory(shotDir);
                string file = Path.Combine(shotDir, $"controls-{Screen.width}x{Screen.height}.png");
                ScreenCapture.CaptureScreenshot(file);
                Say($"picture {file}");
                for (int i = 0; i < 3; i++) yield return null;
            }
            var options = ui.Pause.Options;
            options.BeginFfxuBindingForTest(FfxuAction.FpsHud);
            if (!options.Editing) { Finish(false, "the FPS display's row did not start a capture"); yield break; }
            options.CaptureBinding(false, Key.C, 0);
            if (!options.Editing || options.BindingNote == null || !options.BindingNote.Contains("Gameplay: Confirm"))
            { Finish(false, $"C was not refused for the FPS display (note '{options.BindingNote}')"); yield break; }
            Say($"ok   C refused: {options.BindingNote}");
            if (fromArg) options.CaptureBinding(true, Key.None, 0);
            else
            {
                options.CaptureBinding(false, Key.K, 0);
                if (options.Editing || FfxuKeys.KeyOf(UserSettings.Current, FfxuAction.FpsHud) != Key.K)
                { Finish(false, "K was not bound to the FPS display"); yield break; }
                if (FfxuKeys.KeyOf(UserSettings.Load(Paths.Data), FfxuAction.FpsHud) != Key.K)
                { Finish(false, "the rebind was not saved to settings.json"); yield break; }
                Say("ok   K bound to the FPS display and saved");
            }
            if (shotDir != null)
            {
                for (int i = 0; i < 5; i++) yield return null;
                ScreenCapture.CaptureScreenshot(Path.Combine(shotDir, $"controls-bound-{Screen.width}x{Screen.height}.png"));
                for (int i = 0; i < 3; i++) yield return null;
            }
            ui.Pause.BackForTest(); ui.Pause.BackForTest(); ui.Pause.Resume();
            yield return WaitUntil(() => !ui.Pause.Blocking, "the Esc menu to close");
            if (_finish) yield break;
            if (ui.Pause.Blocking) { Finish(false, "the Esc menu did not close"); yield break; }
            yield return _input.WaitSeconds(0.35);

            // in play: the old key does nothing, the new key toggles (twice, back to where it was)
            var bound = FfxuKeys.KeyOf(FfxuAction.FpsHud);
            if (bound == Key.Minus) { Finish(false, "the FPS display is still on its default key"); yield break; }
            var flipped = new bool[1];
            yield return Tap(Key.Minus, flipped);
            if (flipped[0]) { Finish(false, "the old key (-) still toggles the FPS display"); yield break; }
            yield return Tap(bound, flipped);
            if (!flipped[0]) { Finish(false, $"the new key ({bound}) did not toggle the FPS display"); yield break; }
            yield return Tap(bound, flipped);
            if (!flipped[0]) { Finish(false, $"the new key ({bound}) did not toggle the FPS display back"); yield break; }
            Finish(true, $"the FPS display moved from - to {bound}: - does nothing, {bound} toggles it");
        }

        private void Finish(bool pass, string why)
        {
            if (_finish) return;
            _finish = true;
            _input.Dispose();
            string line = $"ffx selftest: {(pass ? "PASS" : "FAIL")} (selftest-controls: {why})";
            if (pass) Debug.Log(line); else Debug.LogError(line);
            StartCoroutine(Exit(pass));
        }

        private static IEnumerator Exit(bool pass)
        {
            yield return new WaitForSecondsRealtime(1f);
            SelfTestExit.Quit(pass ? 0 : 1);
        }
    }
}
