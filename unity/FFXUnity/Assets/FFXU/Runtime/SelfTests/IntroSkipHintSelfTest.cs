// FFXU (lane B323, intro-skip-hint): live self-test for the intro skip hint on cold start and after Game Over.
#nullable enable
using System;
using System.Collections;
using System.IO;
using FFXU.Runtime.Media;
using FFXU.Runtime.UI;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

namespace FFXU.Runtime
{
    /// <summary>
    /// <c>--selftest-intro-skip-hint</c>:
    /// <list type="bullet">
    ///   <item>Cold start (<c>--skip-intro=off --language=en --assume-focus [--intro-hint-shot-dir=DIR]</c>):
    ///     enters the intro (<c>0x15c</c>/<c>0x15d</c>), verifies the hint is hidden until a non-skip press, presses
    ///     a non-skip keyboard key, checks the bottom-right hint and badge (<c>B</c>), refreshes without stacking,
    ///     presses a non-skip pad button and checks the pad glyph (<c>Menu</c>), optionally captures keyboard and pad
    ///     stills, then presses skip (<c>B</c>) and verifies the intro ends on the idle Title menu with zero leaked
    ///     input.</item>
    ///   <item>After Game Over (<c>--devsave=7 --language=en --assume-focus</c>): settles on Besaid beach, triggers
    ///     <c>AtelJumpGameOver</c> (<c>SavesTestHook(1)</c>), waits for the re-entered intro (<c>0x15c</c>/<c>0x15d</c>),
    ///     presses a non-skip key, checks that the hint shows, presses skip, and verifies arrival at the idle Title
    ///     menu with zero leaked input.</item>
    /// </list>
    /// </summary>
    [DefaultExecutionOrder(250)]
    internal sealed class IntroSkipHintSelfTest : MonoBehaviour
    {
        private const int TitleMap = 0x17;
        private const double PhaseWaitSeconds = 45.0;
        private const double SkipSettleSeconds = 12.0;

        private bool _devsaveMode;
        private bool _fmvMode;
        private bool _waitCampfire;
        private float? _uiScale;
        private string? _shotDir;
        private Mouse? _mouse;
        private bool _done;
        private readonly SelfTestInput _input = new("IntroSkipHintKb", "IntroSkipHintPad");
        private readonly SelfTestProgress _stall = new("IntroSkipHint");

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (GameSettings.Flag("selftest-intro-skip-hint") || GameSettings.Arg("selftest-intro-skip-hint") != null)
                new GameObject("Intro skip hint self-check").AddComponent<IntroSkipHintSelfTest>();
        }

        private void Awake()
        {
            _devsaveMode = GameSettings.Int("devsave", 0) > 0;
            _fmvMode = GameSettings.Flag("intro-hint-fmv");
            _waitCampfire = GameSettings.Flag("intro-hint-wait-campfire");
            _uiScale = InterfaceScale.Parse(GameSettings.Arg("intro-hint-ui-scale"));
            string? dir = GameSettings.Arg("intro-hint-shot-dir");
            if (!string.IsNullOrEmpty(dir))
                _shotDir = Path.IsPathRooted(dir) ? dir : Path.Combine(Paths.Data, dir);
        }

        private void Start() => StartCoroutine(_fmvMode ? RunFmv() : Run());

        private IEnumerator Run()
        {
            string look = Looks.LiveLook.Classic ? "classic" : "remastered";
            string mode = _devsaveMode ? "gameover" : "coldstart";
            double started = Time.realtimeSinceStartupAsDouble;
            double timeout = GameSettings.Int("selftest-timeout", 120);
            bool TimedOut() => Time.realtimeSinceStartupAsDouble - started > timeout;

            if (!_devsaveMode && OptionsPanel.SkipIntro)
            {
                Finish(false, "cold-start mode requires --skip-intro=off (automated runs default SkipIntro on)");
                yield break;
            }

            // Wait for GameHost and Ui.
            while (GameHost.Instance is not { Started: true, Game: { } } || Ui.Instance is not { IntroSkipHint: { } })
            {
                if (GameHost.Instance is { Error: { Length: > 0 } } bad) { Finish(false, bad.Error); yield break; }
                if (TimedOut()) { Finish(false, "timed out waiting for GameHost/Ui"); yield break; }
                if (_stall.Check(Time.realtimeSinceStartupAsDouble, "boot", 0, SelfTestProgress.BootStallSeconds, "GameHost and Ui"))
                { Finish(false, _stall.Message); yield break; }
                yield return null;
            }

            var host = GameHost.Instance!;
            var game = host.Game!;
            var ui = Ui.Instance!;
            var hint = ui.IntroSkipHint!;
            if (_uiScale is float scale)
            {
                UserSettings.Current.UiScale = scale;
                ui.SetScale(scale);
            }

            if (_devsaveMode)
            {
                // Settle on Besaid beach, then trigger Game Over via AtelJumpGameOver (SavesTestHook(1)).
                double controlSince = 0;
                while (true)
                {
                    double now = Time.realtimeSinceStartupAsDouble;
                    if (host.Error.Length != 0) { Finish(false, host.Error); yield break; }
                    if (TimedOut()) { Finish(false, "timed out waiting for devsave field"); yield break; }
                    var s = host.View.Current;
                    if (_stall.Check(now, "devsave-field", s?.Update ?? 0, SelfTestProgress.BootStallSeconds, "devsave field control"))
                    { Finish(false, _stall.Message); yield break; }
                    bool ready = s != null && s.World.PlayerControl && !s.World.Battle && !s.World.MapLoading
                        && !s.World.MapChange && StateView3D.Instance?.MapLevel == s.World.Level
                        && game.SaveAvailability == 1;
                    if (!ready) controlSince = 0;
                    else if (controlSince == 0) controlSince = now;
                    if (controlSince > 0 && now - controlSince >= 1.0) break;
                    yield return null;
                }
                if (!game.SavesTestHook(1))
                {
                    Finish(false, $"AtelJumpGameOver hook refused: {game.LastError}");
                    yield break;
                }
                Debug.Log("ffx selftest intro-skip-hint: triggered AtelJumpGameOver from devsave");
            }

            // Wait for intro map (0x15c memochek or 0x15d loopdemo). If capturing campfire stills, wait for 0x15d.
            int enteredMap = 0;
            double waitStart = Time.realtimeSinceStartupAsDouble;
            while (true)
            {
                double now = Time.realtimeSinceStartupAsDouble;
                if (host.Error.Length != 0) { Finish(false, host.Error); yield break; }
                if (TimedOut() || now - waitStart > PhaseWaitSeconds)
                {
                    Finish(false, $"never reached intro map (mode={mode}, look={look}, map={host.View.Current?.World.Map}, phase={hint.ActivePhase})");
                    yield break;
                }
                var s = host.View.Current;
                if (_stall.Check(now, "wait-intro", s?.Update ?? 0, PhaseWaitSeconds, "intro map 0x15c/0x15d"))
                { Finish(false, _stall.Message); yield break; }
                bool onTarget = s != null
                    && (_waitCampfire ? s.World.Map == OpeningView.LoopDemoMap : s.World.Map is OpeningView.ProjectLogoMap or OpeningView.LoopDemoMap)
                    && !s.World.MapChange
                    && hint.ActivePhase == IntroSkipPhase.IntroMap
                    && StateView3D.Instance?.MapLevel == s.World.Level;
                if (onTarget && (!_waitCampfire || s!.World.EventFrame >= 160))
                {
                    enteredMap = s!.World.Map;
                    break;
                }
                yield return null;
            }

            // 1. Before any non-skip press, the hint must be hidden.
            yield return Frames(3);
            if (hint.Visible)
            {
                Finish(false, $"hint was already visible before any press (mode={mode}, map={enteredMap:x})");
                yield break;
            }

            // 2. Press a non-skip keyboard key (Space) and verify hint appears with badge "B" in bottom-right.
            yield return _input.Tap(Key.Space, holdSeconds: 0.08, releaseSeconds: 0.05);
            yield return _input.WaitUntil(() => hint.Visible && hint.Alpha >= 0.95f, timeoutSeconds: 2.0);
            if (!hint.Visible || hint.Alpha < 0.9f)
            {
                Finish(false, $"hint did not appear after Space press (visible={hint.Visible}, alpha={hint.Alpha:F2}, phase={hint.ActivePhase})");
                yield break;
            }
            if (hint.BadgeText != "B")
            {
                Finish(false, $"expected keyboard badge 'B', got '{hint.BadgeText}'");
                yield break;
            }

            // Verify bottom-right placement inside the panel.
            var boxBound = hint.Bounds;
            var rootBound = hint.Layer.panel?.visualTree.worldBound ?? default;
            if (boxBound.width <= 0 || boxBound.height <= 0
                || (rootBound.width > 0 && (boxBound.center.x <= rootBound.width * 0.5f || boxBound.center.y <= rootBound.height * 0.5f)))
            {
                Finish(false, $"hint bounds {boxBound} not in bottom-right of {rootBound}");
                yield break;
            }

            if (_shotDir != null)
            {
                yield return CaptureShot(Path.Combine(_shotDir, $"intro-skip-hint-kb-{look}.png"));
            }

            // 3. Press another non-skip key (Enter) and verify refresh without stacking.
            // If 0x15c naturally transitioned to 0x15d mid-check, wait for IntroMap to settle again.
            if (hint.ActivePhase != IntroSkipPhase.IntroMap)
            {
                yield return _input.WaitUntil(() => hint.ActivePhase == IntroSkipPhase.IntroMap, timeoutSeconds: 10.0);
                yield return _input.Tap(Key.Space, holdSeconds: 0.08, releaseSeconds: 0.05);
                yield return _input.WaitUntil(() => hint.Visible && hint.Alpha >= 0.95f, timeoutSeconds: 2.0);
            }
            int showsBefore = hint.Controller.ShowCount;
            int refreshesBefore = hint.Controller.RefreshCount;
            yield return _input.Tap(Key.Enter, holdSeconds: 0.08, releaseSeconds: 0.05);
            if (hint.ActivePhase == IntroSkipPhase.IntroMap
                && (hint.Controller.ShowCount != showsBefore || hint.Controller.RefreshCount <= refreshesBefore))
            {
                Finish(false, $"second non-skip press did not refresh cleanly (shows={hint.Controller.ShowCount}/{showsBefore}, refreshes={hint.Controller.RefreshCount}/{refreshesBefore})");
                yield break;
            }

            // 4. Press a non-skip gamepad button (South / A) and verify the badge switches to the pad glyph ("Menu").
            if (hint.ActivePhase != IntroSkipPhase.IntroMap)
                yield return _input.WaitUntil(() => hint.ActivePhase == IntroSkipPhase.IntroMap, timeoutSeconds: 10.0);
            yield return _input.TapPad(GamepadButton.South, holdSeconds: 0.08, releaseSeconds: 0.05);
            yield return _input.WaitUntil(() => hint.Visible && hint.Alpha >= 0.95f && hint.BadgeText == "Menu", timeoutSeconds: 2.0);
            if (!hint.Visible || hint.BadgeText != "Menu")
            {
                Finish(false, $"pad press did not switch badge to 'Menu' (visible={hint.Visible}, badge='{hint.BadgeText}')");
                yield break;
            }

            if (_shotDir != null)
            {
                yield return CaptureShot(Path.Combine(_shotDir, $"intro-skip-hint-pad-{look}.png"));
            }

            // 5. Press skip (B = Start) while still on the intro map and verify the intro ends cleanly on the idle Title menu.
            if (hint.ActivePhase != IntroSkipPhase.IntroMap)
                yield return _input.WaitUntil(() => hint.ActivePhase == IntroSkipPhase.IntroMap, timeoutSeconds: 10.0);
            int skipsBefore = hint.SkipsTriggered;
            yield return _input.Tap(Key.B, holdSeconds: 0.12, releaseSeconds: 0.05);
            if (hint.SkipsTriggered <= skipsBefore)
            {
                Finish(false, $"skip key B was not recognized (skips={hint.SkipsTriggered}, map={host.View.Current?.World.Map:x}, phase={hint.ActivePhase})");
                yield break;
            }

            double skipAt = Time.realtimeSinceStartupAsDouble;
            while (true)
            {
                double now = Time.realtimeSinceStartupAsDouble;
                if (host.Error.Length != 0) { Finish(false, host.Error); yield break; }
                var s = host.View.Current;
                if (s != null && s.World.Map == TitleMap && !s.World.MapChange && ui.Messages.TitleChoices.Cursor >= 0)
                    break;
                if (now - skipAt > SkipSettleSeconds)
                {
                    Finish(false, $"did not reach idle Title within {SkipSettleSeconds:F0}s after skip (map={s?.World.Map:x}, titleCursor={ui.Messages.TitleChoices.Cursor})");
                    yield break;
                }
                yield return null;
            }

            // Hold for 0.8 s on Title to confirm hint stays hidden and no prior press leaked into New Game / Load.
            yield return _input.WaitSeconds(0.8);
            var titleSnap = host.View.Current;
            if (hint.Visible || hint.ActivePhase != IntroSkipPhase.None)
            {
                Finish(false, $"hint remained active on Title (visible={hint.Visible}, phase={hint.ActivePhase})");
                yield break;
            }
            if (titleSnap == null || titleSnap.World.Map != TitleMap || ui.Messages.TitleChoices.Cursor < 0 || ui.OwnedSaveKind != 0)
            {
                Finish(false, $"input leaked into Title menu (map={titleSnap?.World.Map:x}, titleCursor={ui.Messages.TitleChoices.Cursor}, saveScreen={ui.OwnedSaveKind})");
                yield break;
            }

            Finish(true,
                $"mode={mode} look={look} introMap={enteredMap:x} kb='B' pad='Menu' bounds=({boxBound.x:F0},{boxBound.y:F0},{boxBound.width:F0}x{boxBound.height:F0}) titleCursor={ui.Messages.TitleChoices.Cursor}");
        }

        private IEnumerator RunFmv()
        {
            string look = Looks.LiveLook.Classic ? "classic" : "remastered";
            double started = Time.realtimeSinceStartupAsDouble;
            double timeout = GameSettings.Int("selftest-timeout", 120);
            bool TimedOut() => Time.realtimeSinceStartupAsDouble - started > timeout;

            while (GameHost.Instance is not { Started: true, Game: { } } || Ui.Instance is not { IntroSkipHint: { } })
            {
                if (GameHost.Instance is { Error: { Length: > 0 } } bad) { Finish(false, bad.Error); yield break; }
                if (TimedOut()) { Finish(false, "timed out waiting for GameHost/Ui"); yield break; }
                yield return null;
            }

            var ui = Ui.Instance!;
            var hint = ui.IntroSkipHint!;
            if (_uiScale is float scale)
            {
                UserSettings.Current.UiScale = scale;
                ui.SetScale(scale);
            }

            // Wait for an active FMV picture (e.g. --devsave=22 LCI_us).
            MovieView? movie = null;
            while (true)
            {
                double now = Time.realtimeSinceStartupAsDouble;
                if (GameHost.Instance is { Error: { Length: > 0 } } bad) { Finish(false, bad.Error); yield break; }
                movie = MovieView.Instance;
                if (movie != null && movie.IsActive && movie.PictureVisible && movie.Playback.playing
                    && !movie.Playback.ended && hint.ActivePhase == IntroSkipPhase.Movie && movie.Playback.frame >= 45)
                    break;
                if (TimedOut() || now - started > PhaseWaitSeconds)
                {
                    Finish(false, $"no active skippable FMV within {PhaseWaitSeconds:F0}s (phase={hint.ActivePhase})");
                    yield break;
                }
                yield return null;
            }

            // 1. Press a non-skip keyboard key (Space) and verify FMV badge 'End' appears (also configures SelfTestInput).
            yield return _input.Tap(Key.Space, holdSeconds: 0.08, releaseSeconds: 0.05);
            yield return _input.WaitUntil(() => hint.Visible && hint.Alpha >= 0.95f && hint.BadgeText == "End", timeoutSeconds: 2.0);
            if (!hint.Visible || hint.BadgeText != "End")
            {
                Finish(false, $"FMV keyboard hint unexpected (visible={hint.Visible}, badge='{hint.BadgeText}')");
                yield break;
            }

            // 2. Move mouse to reveal Skip FMV button bottom-left, then click outside it (screen centre) so both
            //    Skip FMV (bottom-left) and the mouse FMV skip hint (bottom-right) show together without overlap.
            _mouse = InputSystem.AddDevice<Mouse>();
            _mouse.MakeCurrent();
            var centre = new Vector2(Screen.width * 0.5f, Screen.height * 0.5f);
            InputSystem.QueueStateEvent(_mouse, new MouseState { position = centre });
            yield return Frames(2);
            InputSystem.QueueStateEvent(_mouse, new MouseState { position = centre + new Vector2(30, 10), delta = new Vector2(30, 10) });
            yield return Frames(4);

            var skipBtn = SkipFmvButton.Instance;
            if (skipBtn == null || !skipBtn.IsVisible || skipBtn.ButtonElement == null)
            {
                Finish(false, "SkipFmvButton did not appear after mouse move during FMV");
                yield break;
            }

            InputSystem.QueueStateEvent(_mouse, new MouseState { position = centre + new Vector2(30, 10), buttons = 1 });
            yield return Frames(3);
            InputSystem.QueueStateEvent(_mouse, new MouseState { position = centre + new Vector2(30, 10), buttons = 0 });
            yield return _input.WaitUntil(() => hint.Visible && hint.Alpha >= 0.95f, timeoutSeconds: 2.0);
            if (!hint.Visible || hint.BadgeText != "End" || !hint.SuffixLabelText.Contains("Skip FMV"))
            {
                Finish(false, $"FMV mouse hint unexpected (visible={hint.Visible}, badge='{hint.BadgeText}', suffix='{hint.SuffixLabelText}')");
                yield break;
            }

            var hintBound = hint.Bounds;
            var skipBound = skipBtn.ButtonElement.worldBound;
            if (hintBound.Overlaps(skipBound))
            {
                Finish(false, $"FMV hint {hintBound} overlapped SkipFmvButton {skipBound}");
                yield break;
            }

            if (_shotDir != null)
            {
                yield return CaptureShot(Path.Combine(_shotDir, $"intro-skip-hint-fmv-mouse-{look}.png"));
            }

            // 2. Tap pad Start (Menu) to skip the FMV via MovieView.Skip().
            yield return _input.TapPad(GamepadButton.Start, holdSeconds: 0.12, releaseSeconds: 0.05);
            double skipAt = Time.realtimeSinceStartupAsDouble;
            while (movie!.IsActive && Time.realtimeSinceStartupAsDouble - skipAt < SkipSettleSeconds)
                yield return null;
            if (movie.IsActive)
            {
                Finish(false, "pad Start did not skip active FMV");
                yield break;
            }

            Finish(true,
                $"mode=fmv look={look} movie={movie.MovieName} badge='{hint.BadgeText}' skipBtn=({skipBound.x:F0},{skipBound.y:F0},{skipBound.width:F0}x{skipBound.height:F0}) hint=({hintBound.x:F0},{hintBound.y:F0},{hintBound.width:F0}x{hintBound.height:F0})");
        }

        private static IEnumerator Frames(int count)
        {
            for (int i = 0; i < count; i++) yield return null;
        }

        private static IEnumerator CaptureShot(string path)
        {
            yield return new WaitForEndOfFrame();
            Texture2D? tex = null, rgb = null;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                tex = ScreenCapture.CaptureScreenshotAsTexture();
                rgb = new Texture2D(tex.width, tex.height, TextureFormat.RGB24, false);
                rgb.SetPixels32(tex.GetPixels32());
                rgb.Apply();
                File.WriteAllBytes(path, rgb.EncodeToPNG());
                Debug.Log($"ffx selftest intro-skip-hint: picture {path} ({tex.width}x{tex.height})");
            }
            finally
            {
                if (tex != null) Destroy(tex);
                if (rgb != null) Destroy(rgb);
            }
        }

        private void Finish(bool pass, string why)
        {
            if (_done) return;
            _done = true;
            string line = $"ffx selftest intro-skip-hint: {(pass ? "PASS" : "FAIL")} ({why})";
            if (pass) Debug.Log(line); else Debug.LogError(line);
            StartCoroutine(Exit(pass));
        }

        private static IEnumerator Exit(bool pass)
        {
            yield return new WaitForEndOfFrame();
            yield return null;
            SelfTestExit.Quit(pass ? 0 : 1);
        }

        private void OnDestroy()
        {
            if (_mouse != null) { InputSystem.RemoveDevice(_mouse); _mouse = null; }
            _input.Dispose();
        }
    }
}
