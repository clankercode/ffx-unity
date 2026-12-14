// FFXU (lane B220, farplane-stop): live self-tests for the stopped-game recovery screen (--selftest-game-stop)
// and the Farplane entrance/exit repro (--selftest-farplane).
#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using FFXU.Runtime.Looks;
using FFXU.Runtime.Saves;
using FFXU.Runtime.UI;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace FFXU.Runtime
{
    /// <summary>
    /// <c>--selftest-game-stop</c> (pair with <c>--stop-game-at=SECONDS</c> and <c>--devsave=7</c> or similar):
    /// waits for the native game thread to stop, then walks the stopped-game screen:
    /// verifies headline and both looks, verifies Save refusal is a plain message (not raw stack) and Room graph
    /// refusal says stopped, exercises Copy report, presses Esc twice (verifying Pause opens and closes without getting
    /// stuck), opens Load a save (verifying relaunch args for a save and Back returning to the stopped screen), and
    /// triggers Return to title (verifying relaunch args).
    /// Lane B266: with <c>--stop-sizes=WxH,...</c> (and <c>--stop-ui-scales=1,1.5</c>, <c>--stop-shots-dir=DIR</c>) it
    /// first shows a long caller-chain stop (the owner's crash had 20 callers) and, at each window size, UI scale and
    /// look, checks the layout (<see cref="GameStoppedRules.LayoutProblems(VisualElement)"/>: the panel on screen, every
    /// button and the key hints whole and apart, the report box at least a few lines, the headline at most two lines)
    /// and takes a picture. A fault fails the run, after every size has been pictured.
    /// </summary>
    [DefaultExecutionOrder(1100)]
    internal sealed class GameStoppedSelfTest : MonoBehaviour
    {
        private readonly SelfTestInput _input = new SelfTestInput();
        private bool _finished;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (GameSettings.Flag("selftest-game-stop"))
                new GameObject("Game stopped self-test").AddComponent<GameStoppedSelfTest>();
            if (GameSettings.Flag("selftest-farplane"))
                new GameObject("Farplane self-test").AddComponent<FarplaneSelfTest>();
        }

        private void Start() => StartCoroutine(Run());
        private void OnDestroy() => _input.Dispose();

        private static void Say(string msg) => Debug.Log($"ffx selftest game-stop: {msg}");

        private void Finish(bool ok, string msg)
        {
            if (_finished) return;
            _finished = true;
            Debug.Log(ok ? $"FFXU game-stop selftest PASS: {msg}" : $"FFXU game-stop selftest FAIL: {msg}");
#if !UNITY_EDITOR
            SelfTestExit.Quit(ok ? 0 : 1);
#endif
        }

        private IEnumerator Run()
        {
            double timeout = GameSettings.Int("selftest-timeout", 90);
            double deadline = Time.realtimeSinceStartupAsDouble + timeout;

            // 1. Wait for GameHost to report GameStopped and Ui.Stopped to appear.
            while (GameHost.Instance is not { GameStopped: true } || Ui.Instance is not { Stopped: { Open: true } })
            {
                if (Time.realtimeSinceStartupAsDouble > deadline)
                {
                    Finish(false, $"timed out waiting for stopped-game screen (stopped={GameHost.Instance?.GameStopped}, open={Ui.Instance?.Stopped?.Open})");
                    yield break;
                }
                yield return null;
            }

            var host = GameHost.Instance!;
            var ui = Ui.Instance!;
            var game = host.Game!;
            var stopped = ui.Stopped;
            Say($"stopped screen opened: headline='{stopped.HeadlineText}'");

            if (!stopped.HeadlineText.StartsWith("The game stopped:", StringComparison.Ordinal))
            {
                Finish(false, $"unexpected headline: '{stopped.HeadlineText}'");
                yield break;
            }

            // 1b. Lane B266: the layout at every window size, UI scale and look, with a long caller chain.
            if (GameSettings.Arg("stop-sizes") is { Length: > 0 } sizes)
            {
                var faults = new List<string>();
                yield return CheckLayouts(ui, stopped, sizes, faults);
                if (faults.Count > 0)
                {
                    Finish(false, $"stopped-screen layout: {faults.Count} fault(s); first: {faults[0]}");
                    yield break;
                }
                stopped.ShowStopped(host.StoppedReason, host.StoppedReport, LiveLook.Classic);
                yield return null;
            }

            // 2. Verify Save refusal is a plain message (never raw stack) and MapJump says stopped.
            string saveReply = ui.SaveNow(game);
            Say($"SaveNow reply: '{saveReply}'");
            if (saveReply != GameStoppedRules.SaveRefusalMessage || saveReply.Contains("<-", StringComparison.Ordinal))
            {
                Finish(false, $"unexpected SaveNow reply: '{saveReply}'");
                yield break;
            }
            string? warpRefusal = game.MapJumpRefusal(257, 0);
            Say($"MapJumpRefusal: '{warpRefusal}'");
            if (string.IsNullOrEmpty(warpRefusal) || warpRefusal.IndexOf("stopped", StringComparison.OrdinalIgnoreCase) < 0)
            {
                Finish(false, $"expected stopped refusal from MapJumpRefusal, got '{warpRefusal}'");
                yield break;
            }

            // 3. Verify both looks render cleanly on the stopped screen.
            bool initialClassic = LiveLook.Classic;
            stopped.SyncLook(!initialClassic);
            yield return null;
            if (stopped.IsClassic == initialClassic)
            {
                Finish(false, "SyncLook did not toggle Classic/Modern state");
                yield break;
            }
            stopped.SyncLook(initialClassic);
            yield return null;

            // 4. Exercise Copy report.
            stopped.Activate((int)GameStoppedRules.RecoveryAction.CopyReport);
            yield return null;
            if (!stopped.StatusText.Contains("copied", StringComparison.OrdinalIgnoreCase))
            {
                Finish(false, $"Copy report status unexpected: '{stopped.StatusText}'");
                yield break;
            }
            Say($"Copy report ok: '{stopped.StatusText}'");

            // 5. Walk Esc twice: PauseView opens cleanly on 1st Esc and closes cleanly on 2nd Esc (never stuck).
            yield return _input.Tap(Key.Escape);
            yield return WaitFrames(3);
            if (!ui.Pause.Blocking)
            {
                Finish(false, "1st Escape did not open PauseView from stopped screen");
                yield break;
            }
            Say("1st Escape opened PauseView");
            yield return _input.Tap(Key.Escape);
            yield return WaitFrames(3);
            if (ui.Pause.Blocking)
            {
                Finish(false, "2nd Escape failed to close PauseView (stuck!)");
                yield break;
            }
            if (!stopped.Open)
            {
                Finish(false, "stopped screen did not stay visible after closing PauseView");
                yield break;
            }
            Say("2nd Escape closed PauseView cleanly");

            // 5b. Verify F10 opens Settings and Esc closes it cleanly while stopped.
            yield return _input.Tap(Key.F10);
            yield return WaitFrames(3);
            if (!ui.Pause.Blocking || ui.Pause.Screen != "Options")
            {
                Finish(false, $"F10 did not open Settings while stopped (blocking={ui.Pause.Blocking}, screen={ui.Pause.Screen})");
                yield break;
            }
            yield return _input.Tap(Key.Escape);
            yield return WaitFrames(3);
            if (ui.Pause.Blocking)
            {
                Finish(false, "Escape did not close Settings opened via F10 while stopped");
                yield break;
            }
            Say("F10 Settings open/close verified");

            // 6. Intercept relaunch so we can test BOTH Load a save and Return to title in one run.
            var relaunches = new List<(string Exe, string[] Args, IDictionary<string, string?> Environment)>();
            ui.RelaunchOverride = (exe, args, environment) =>
            {
                relaunches.Add((exe, args, environment));
                return (true, "Relaunch intercepted by self-test.");
            };

            // 7. Walk Load a save: open saves view from the stopped screen, verify Back returns cleanly,
            //    and verify RelaunchWithSave passes --loadpack=<file>.
            stopped.Activate((int)GameStoppedRules.RecoveryAction.LoadSave);
            yield return WaitFrames(3);
            if (!ui.StoppedSavesOpen)
            {
                Finish(false, "Load a save did not open StoppedSaves");
                yield break;
            }
            Say("Load a save opened saves browser");

            // Press Escape to go Back from saves browser -> must return cleanly to stopped screen (never stuck in Pause).
            yield return _input.Tap(Key.Escape);
            yield return WaitFrames(3);
            if (ui.StoppedSavesOpen || ui.Pause.Blocking || !stopped.Open)
            {
                Finish(false, $"Back from saves browser left bad state (stoppedSaves={ui.StoppedSavesOpen}, pause={ui.Pause.Blocking}, stopped={stopped.Open})");
                yield break;
            }
            Say("Back from saves browser returned cleanly to stopped screen");

            // Create a synthetic 0x6900-byte save file in temp dir to exercise the RelaunchWithSave path end-to-end.
            string tempSave = Path.Combine(Paths.Data, "selftest-stopped-load.bin");
            File.WriteAllBytes(tempSave, new byte[SaveLibrary.SaveSize]);
            try
            {
                var synthetic = new SaveEntry { id = "1", label = "SelfTest", File = tempSave, Classic = false };
                ui.RelaunchWithSave(synthetic);
                yield return null;
                if (relaunches.Count != 1 || Array.IndexOf(relaunches[0].Args, "--loadpack=" + tempSave) < 0)
                {
                    Finish(false, $"Load a save did not invoke relaunch with --loadpack (count={relaunches.Count})");
                    yield break;
                }
                // The new player gets the launch environment, not this process's: --stop-game-at set FFXU_STOP_GAME_AT
                // here, and a relaunch that inherited it would stop the game again at once.
                const string stopVariable = "FFXU_STOP_GAME_AT";
                bool inProcess = Environment.GetEnvironmentVariable(stopVariable) != null;
                bool inRelaunch = relaunches[0].Environment.ContainsKey(stopVariable);
                Say($"relaunch environment: {stopVariable} in this process={inProcess}, in the relaunch={inRelaunch}");
                if (inRelaunch)
                {
                    Finish(false, $"The relaunch environment carries {stopVariable}: the new player would stop again");
                    yield break;
                }
                Say($"Load a save relaunch verified: {string.Join(" ", relaunches[0].Args)}");
            }
            finally
            {
                if (File.Exists(tempSave)) File.Delete(tempSave);
            }

            // 8. Walk Return to title.
            stopped.Activate((int)GameStoppedRules.RecoveryAction.ReturnToTitle);
            yield return null;
            if (relaunches.Count != 2 || Array.IndexOf(relaunches[1].Args, "--skip-opening") < 0)
            {
                Finish(false, $"Return to title did not invoke relaunch with --skip-opening (count={relaunches.Count})");
                yield break;
            }
            Say($"Return to title relaunch verified: {string.Join(" ", relaunches[1].Args)}");

            // 9. Verify BugReports (Insert) can open and cancel cleanly while stopped.
            if (BugReports.Instance is { } reports)
            {
                BugReports.AllowKeyForSelfTest = true;
                yield return _input.Tap(Key.Insert);
                yield return WaitFrames(6);
                bool opened = reports.Busy || reports.Open;
                Say($"Insert bug report while stopped: busy={reports.Busy}, open={reports.Open}");
                if (!opened)
                {
                    BugReports.AllowKeyForSelfTest = false;
                    Finish(false, "Insert did not trigger BugReports while stopped");
                    yield break;
                }
                yield return _input.Tap(Key.Escape);
                yield return WaitFrames(6);
                BugReports.AllowKeyForSelfTest = false;
            }

            ui.RelaunchOverride = null;
            Finish(true, $"headline='{stopped.HeadlineText}', esc2=ok, loadSave=ok, returnToTitle=ok, copyReport=ok, saveRefusal=ok, warpRefusal='{warpRefusal}'");
        }

        /// <summary>A caller chain as long as the owner's (2026-12-13), made up: twenty callers, each "name (address)".</summary>
        internal static string LongChainReason()
        {
            var sb = new StringBuilder("native game stopped: unported address 0x030003fc (MSVCR110.dll!_CIcos, an import) called from ");
            for (int i = 0; i < 20; i++)
            {
                if (i > 0) sb.Append(" <- ");
                uint address = 0x007e0000u + (uint)i * 0x1530u;
                sb.Append(string.Format(CultureInfo.InvariantCulture, "selftest_caller_{0:x8} (0x{0:x8})", address));
            }
            return sb.Append(" (eip 0x030003fc)").ToString();
        }

        private static IEnumerator CheckLayouts(Ui ui, GameStoppedView stopped, string sizes, List<string> faults)
        {
            string reason = LongChainReason();
            string report = GameStoppedRules.BuildReport(reason, "outcome: selftest\nstop: long chain", null, "selftest");
            string dir = GameSettings.Arg("stop-shots-dir") ?? "stop-screen";
            if (!Path.IsPathRooted(dir)) dir = Path.Combine(Paths.Data, dir);
            Directory.CreateDirectory(dir);
            var scales = new List<float>();
            foreach (var part in (GameSettings.Arg("stop-ui-scales") ?? "1").Split(','))
                if (float.TryParse(part, NumberStyles.Float, CultureInfo.InvariantCulture, out float f) && f > 0) scales.Add(f);
            if (scales.Count == 0) scales.Add(1f);
            bool startClassic = LiveLook.Classic;
            int checks = 0;
            foreach (var size in sizes.Split(','))
            {
                string[] wh = size.Trim().Split('x');
                if (wh.Length != 2 || !int.TryParse(wh[0], out int w) || !int.TryParse(wh[1], out int h))
                {
                    faults.Add($"bad size '{size}'");
                    continue;
                }
                yield return Resize(w, h);
                foreach (float scale in scales)
                {
                    ui.SetScale(scale);
                    foreach (bool classic in new[] { false, true })
                    {
                        stopped.ShowStopped(reason, report, classic);
                        for (int i = 0; i < 6; i++) yield return null;
                        yield return new WaitForEndOfFrame();
                        string tag = string.Format(CultureInfo.InvariantCulture, "{0}x{1}-ui{2:0.##}-{3}",
                            Screen.width, Screen.height, scale, classic ? "classic" : "remastered");
                        var picture = ScreenCapture.CaptureScreenshotAsTexture();
                        File.WriteAllBytes(Path.Combine(dir, $"stop-{tag}.png"), picture.EncodeToPNG());
                        Destroy(picture);
                        var problems = GameStoppedRules.LayoutProblems(stopped);
                        checks++;
                        Say($"layout {tag} (asked {w}x{h}): compact={stopped.Compact} " +
                            (problems.Count == 0 ? "ok" : "FAIL " + string.Join("; ", problems)));
                        foreach (var problem in problems) faults.Add($"{tag}: {problem}");
                    }
                }
            }
            ui.SetScale(UserSettings.Current.UiScale);
            stopped.SyncLook(startClassic);
            Say($"layout checks: {checks}, faults: {faults.Count}");
        }

        private static IEnumerator Resize(int w, int h)
        {
            if (Screen.width == w && Screen.height == h) yield break;
            Screen.SetResolution(w, h, FullScreenMode.Windowed);
            double since = Time.realtimeSinceStartupAsDouble;
            bool asked = false;
            while (Screen.width != w || Screen.height != h)
            {
                double t = Time.realtimeSinceStartupAsDouble - since;
                // a window manager that ignores the player's own request is asked directly (X11/XWayland)
                if (!asked && t > 1)
                {
                    asked = true;
                    using var x = WindowX11.Open();
                    x?.ManagerResize(w, h);
                }
                if (t > 3) break;
                yield return null;
            }
            if (Screen.width != w || Screen.height != h)
                Say($"window is {Screen.width}x{Screen.height}, asked {w}x{h}");
            for (int i = 0; i < 10; i++) yield return null;
        }

        private static IEnumerator WaitFrames(int count)
        {
            for (int i = 0; i < count; i++) yield return null;
        }
    }

    /// <summary>
    /// <c>--selftest-farplane</c> (pair with <c>--loadpack=SAVE</c>):
    /// waits for field control after load, holds Up arrow ~2 s to trigger the Farplane entrance cutscene (map 257
    /// <c>ikai01</c>, story 1132), advances any cutscene dialogue until player control returns on map 257, then walks
    /// back South to trigger leaving the Farplane (exercising native <c>0x802c</c> set-bit0 / <c>0x00638f80</c> too).
    /// Fails immediately if the game thread stops at any point.
    /// </summary>
    [DefaultExecutionOrder(1100)]
    internal sealed class FarplaneSelfTest : MonoBehaviour
    {
        private readonly SelfTestInput _input = new SelfTestInput();
        private bool _finished;

        private void Start() => StartCoroutine(Run());
        private void OnDestroy() => _input.Dispose();

        private static void Say(string msg) => Debug.Log($"ffx selftest farplane: {msg}");

        private void Finish(bool ok, string msg)
        {
            if (_finished) return;
            _finished = true;
            _input.ReleaseKeys();
            Debug.Log(ok ? $"FFXU farplane selftest PASS: {msg}" : $"FFXU farplane selftest FAIL: {msg}");
#if !UNITY_EDITOR
            SelfTestExit.Quit(ok ? 0 : 1);
#endif
        }

        private bool CheckStopped()
        {
            if (GameHost.Instance is { GameStopped: true } h)
            {
                Finish(false, $"game stopped: {h.StoppedReason}");
                return true;
            }
            return false;
        }

        private IEnumerator Run()
        {
            double timeout = GameSettings.Int("selftest-timeout", 180);
            double deadline = Time.realtimeSinceStartupAsDouble + timeout;

            // 1. Wait for loadpack to settle into player control in the field.
            while (true)
            {
                if (CheckStopped()) yield break;
                if (Time.realtimeSinceStartupAsDouble > deadline) { Finish(false, "timed out waiting for field control after load"); yield break; }
                if (GameHost.Instance is { Started: true, StartupPackPending: false } host
                    && host.View.Current is { } s
                    && s.World.PlayerControl && !s.World.Battle && !s.World.MapChange && !s.World.MapLoading
                    && StateView3D.Instance is { } w && w.MapLevel == s.World.Level && w.ModelsPending == 0)
                {
                    Say($"field ready: map={s.World.Map} ({s.World.Level}) story={s.World.Story} update={s.Update}");
                    break;
                }
                yield return null;
            }

            // Use 4x speed during the cutscene test so the event plays quickly within timeout.
            GameHost.Instance?.Game?.SetSpeed(4.0);
            yield return _input.WaitSeconds(0.25);

            // 2. Walk forward (Up arrow) until control is taken by the Farplane cutscene or map changes.
            int startMap = GameHost.Instance!.View.Current!.World.Map;
            Say($"holding Up arrow from map {startMap}");
            _input.Press(Key.UpArrow);
            double walkEnd = Time.realtimeSinceStartupAsDouble + 5.0;
            bool enteredEvent = false;
            while (Time.realtimeSinceStartupAsDouble < walkEnd)
            {
                if (CheckStopped()) yield break;
                var cur = GameHost.Instance!.View.Current;
                if (cur != null && (!cur.World.PlayerControl || cur.World.Map != startMap || cur.World.MapChange))
                {
                    enteredEvent = true;
                    Say($"event/transition triggered: map={cur.World.Map} ({cur.World.Level}) story={cur.World.Story} control={cur.World.PlayerControl} change={cur.World.MapChange}");
                    break;
                }
                yield return null;
            }
            _input.ReleaseKeys();
            if (!enteredEvent)
            {
                Finish(false, $"holding Up arrow for 5s did not trigger Farplane cutscene (still on map {GameHost.Instance?.View.Current?.World.Map})");
                yield break;
            }

            // 3. Let the Farplane entrance event play through to player control on map 257 (ikai01),
            //    tapping Confirm whenever a message window is shown so dialogue advances.
            bool sawMap257 = false;
            double nextTap = 0;
            int lastMap = -1, lastStory = -1;
            bool lastControl = false;
            while (true)
            {
                if (CheckStopped()) yield break;
                double now = Time.realtimeSinceStartupAsDouble;
                if (now > deadline)
                {
                    var cur = GameHost.Instance?.View.Current;
                    Finish(false, $"timed out waiting for control after Farplane cutscene (map={cur?.World.Map}, story={cur?.World.Story}, control={cur?.World.PlayerControl}, saw257={sawMap257})");
                    yield break;
                }
                var s = GameHost.Instance?.View.Current;
                if (s != null)
                {
                    if (s.World.Map == 257) sawMap257 = true;
                    if (s.World.Map != lastMap || s.World.Story != lastStory || s.World.PlayerControl != lastControl)
                    {
                        lastMap = s.World.Map; lastStory = s.World.Story; lastControl = s.World.PlayerControl;
                        Say($"state: map={lastMap} ({s.World.Level}) story={lastStory} control={lastControl} msgs={s.Messages.Count} update={s.Update}");
                    }
                    if (sawMap257 && s.World.PlayerControl && !s.World.MapChange && !s.World.MapLoading && s.Messages.Count == 0)
                    {
                        Say($"control regained on map 257 (story={s.World.Story}, update={s.Update})");
                        break;
                    }
                    if (now >= nextTap && !s.World.PlayerControl && !s.World.MapChange && !s.World.MapLoading
                        && SelfTestInput.TapIfIdle(GameHost.Instance!, 0x2e, 2))
                    {
                        // Tap Confirm (C / Enter -> game confirm) periodically to advance cutscene dialogue lines.
                        nextTap = now + 0.35;
                    }
                }
                yield return null;
            }

            // 4. Optional exit walk: try walking South (Down arrow) briefly to exercise leaving map 257 (0x802c set side).
            Say("walking South briefly to exercise Farplane exit (native 0x802c)");
            _input.Press(Key.DownArrow);
            double exitEnd = Time.realtimeSinceStartupAsDouble + 4.0;
            bool left257 = false;
            while (Time.realtimeSinceStartupAsDouble < exitEnd)
            {
                if (CheckStopped()) yield break;
                var s = GameHost.Instance?.View.Current;
                if (s != null && (s.World.Map != 257 || s.World.MapChange))
                {
                    left257 = true;
                    Say($"exit transition triggered: map={s.World.Map} ({s.World.Level}) change={s.World.MapChange}");
                    break;
                }
                yield return null;
            }
            _input.ReleaseKeys();
            yield return _input.WaitSeconds(1.5);
            if (CheckStopped()) yield break;

            var finalSnap = GameHost.Instance?.View.Current;
            Finish(true, $"sawMap257={sawMap257}, left257={left257}, finalMap={finalSnap?.World.Map} ({finalSnap?.World.Level}), story={finalSnap?.World.Story}, look={(LiveLook.Classic ? "classic" : "modern")}");
        }
    }
}
