// FFXU (lane B60, skip-fmv): live check for the lower-left "Skip FMV" button on a playing movie.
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
    /// <c>--selftest-skip-fmv [--skip-fmv-shot=PATH]</c> (with e.g. <c>--devsave=22 --language=en --assume-focus</c>):
    /// waits for a movie to play, checks that the "Skip FMV" button stays hidden until the mouse moves, moves a virtual
    /// mouse so the button appears in the lower left, optionally captures a PNG, then clicks the button with the virtual
    /// mouse and verifies <see cref="MovieView.Skip"/> closes the movie. With <c>--selftest-skip-fmv=off</c> and
    /// <c>--skip-fmv=off</c>, checks that moving the mouse never reveals the button.
    /// </summary>
    [DefaultExecutionOrder(250)]
    internal sealed class SkipFmvSelfTest : MonoBehaviour
    {
        private const double MovieStartLimitSeconds = 25.0;
        private const double StallSeconds = 5.0;

        private bool _expectOff, _settingsMode;
        private string? _shotPath;
        private Mouse? _mouse;
        private InputSettings.BackgroundBehavior _prevBackground;
        private bool _savedBackground;
        private bool _done;
        private readonly SelfTestProgress _stall = new("SkipFmv");

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (GameSettings.Flag("selftest-skip-fmv") || GameSettings.Arg("selftest-skip-fmv") != null)
                new GameObject("Skip FMV self-check").AddComponent<SkipFmvSelfTest>();
        }

        private void Awake()
        {
            string? arg = GameSettings.Arg("selftest-skip-fmv");
            _expectOff = string.Equals(arg, "off", StringComparison.OrdinalIgnoreCase);
            _settingsMode = string.Equals(arg, "settings", StringComparison.OrdinalIgnoreCase);
            string? shot = GameSettings.Arg("skip-fmv-shot");
            if (!string.IsNullOrEmpty(shot))
                _shotPath = Path.IsPathRooted(shot) ? shot : Path.Combine(Paths.Data, shot);
        }

        private void Start() => StartCoroutine(_settingsMode ? RunSettings() : Run());

        private IEnumerator RunSettings()
        {
            double started = Time.realtimeSinceStartupAsDouble;
            double timeout = GameSettings.Int("selftest-timeout", 90);
            while (Ui.Instance is not { Pause: { Warm: true } } || GameHost.Instance is not { Started: true, View: { Current: { World: { PlayerControl: true, MapLoading: false } } } })
            {
                if (GameHost.Instance is { Error: { Length: > 0 } } bad) { Finish(false, bad.Error); yield break; }
                if (Time.realtimeSinceStartupAsDouble - started > timeout) { Finish(false, "timed out waiting for field"); yield break; }
                if (_stall.Check(Time.realtimeSinceStartupAsDouble, "skip-fmv settings field", 0, SelfTestProgress.BootStallSeconds, "the field and warm settings"))
                { Finish(false, _stall.Message); yield break; }
                yield return null;
            }
            var ui = Ui.Instance!;
            ui.Pause.OpenSettings();
            yield return Frames(4);
            ui.Pause.SetCategoryForTest(OptionsPanel.GraphicsPage);
            yield return Frames(4);
            if (!ui.Pause.Options.FocusAndStepRowForTest(OptionsPanel.GraphicsPage, "Skip FMV button", 0))
            { Finish(false, "Skip FMV button row not found on Graphics page"); yield break; }
            yield return Frames(6);
            ui.Pause.Options.TryRowTextForTest(OptionsPanel.GraphicsPage, "Skip FMV button", out string text);
            if (_shotPath != null) yield return CaptureShot(_shotPath);
            Finish(true, $"Graphics page row: \"{text}\"");
        }

        private IEnumerator Run()
        {
            string look = Looks.LiveLook.Classic ? "classic" : "remastered";
            double started = Time.realtimeSinceStartupAsDouble;
            double timeout = GameSettings.Int("selftest-timeout", 90);

            _prevBackground = InputSystem.settings.backgroundBehavior;
            _savedBackground = true;
            InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            _mouse = InputSystem.AddDevice<Mouse>();
            _mouse.MakeCurrent();

            // Wait for a movie to open and draw at least a second of frames so the picture is past any opening fade.
            MovieView? movie = null;
            while (true)
            {
                double now = Time.realtimeSinceStartupAsDouble;
                if (GameHost.Instance is { Error: { Length: > 0 } } bad) { Finish(false, bad.Error); yield break; }
                movie = MovieView.Instance;
                if (movie != null && movie.IsActive && movie.PictureVisible && movie.Playback.playing && !movie.Playback.ended)
                {
                    if (_stall.Check(now, "skip-fmv movie frames", movie.Playback.frame, "the movie frame to advance"))
                    { Finish(false, _stall.Message); yield break; }
                    if (movie.Playback.frame >= 45) break;
                }
                else
                {
                    double startLimit = Math.Min(MovieStartLimitSeconds, timeout);
                    if (_stall.Check(now, "skip-fmv movie start", 0, startLimit, "a movie picture"))
                    { Finish(false, _stall.Message); yield break; }
                    if (now - started > startLimit)
                    { Finish(false, $"no movie picture within {MovieStartLimitSeconds:F0}s (look={look})"); yield break; }
                }
                yield return null;
            }

            var button = SkipFmvButton.Instance;
            if (button == null) { Finish(false, "SkipFmvButton.Instance is null"); yield break; }
            string movieName = movie!.MovieName;

            // 1. Before any mouse movement, the button must be hidden.
            yield return Frames(4);
            if (button.IsVisible)
            { Finish(false, $"button visible before mouse moved on {movieName} (look={look})"); yield break; }

            // 2. Move the virtual mouse away from the corner first so we observe the normal reveal.
            var revealStart = new Vector2(Screen.width * 0.5f, Screen.height * 0.5f);
            InputSystem.QueueStateEvent(_mouse, new MouseState { position = revealStart });
            yield return Frames(2);
            InputSystem.QueueStateEvent(_mouse, new MouseState { position = revealStart + new Vector2(36, 12), delta = new Vector2(36, 12) });
            yield return Frames(4);

            if (_expectOff)
            {
                if (button.IsVisible)
                { Finish(false, $"button appeared despite --skip-fmv=off on {movieName} (look={look})"); yield break; }
                Finish(true, $"look={look} movie={movieName}: stayed hidden with --skip-fmv=off after mouse move");
                yield break;
            }

            if (!button.IsVisible || button.ButtonElement == null || button.ButtonElement.panel == null)
            { Finish(false, $"button did not appear after mouse move on {movieName} (look={look})"); yield break; }

            var bound = button.ButtonElement.worldBound;
            var root = button.ButtonElement.panel.visualTree.worldBound;
            if (bound.width <= 0 || bound.height <= 0 || bound.center.x >= root.width * 0.5f || bound.center.y <= root.height * 0.5f)
            { Finish(false, $"button bounds {bound} not in lower-left of {root}"); yield break; }

            if (_shotPath != null)
            {
                yield return CaptureShot(_shotPath);
            }

            // 3. Move the virtual mouse onto the button center and left-click it.
            var at = new Vector2(
                bound.center.x * Screen.width / root.width,
                Screen.height - bound.center.y * Screen.height / root.height);
            for (int k = 3; k >= 0; k--)
            {
                var p = at + new Vector2(k * 10, 0);
                InputSystem.QueueStateEvent(_mouse, new MouseState { position = p, delta = new Vector2(-10, 0) });
                yield return Frames(2);
            }
            InputSystem.QueueStateEvent(_mouse, new MouseState { position = at, buttons = 1 });
            yield return Frames(5);
            InputSystem.QueueStateEvent(_mouse, new MouseState { position = at });
            yield return Frames(2);

            double clickAt = Time.realtimeSinceStartupAsDouble;
            while (Time.realtimeSinceStartupAsDouble - clickAt < StallSeconds)
            {
                if (!movie.IsActive)
                {
                    double took = Time.realtimeSinceStartupAsDouble - clickAt;
                    if (button.ClickCount < 1 || !button.LastClickAccepted)
                    { Finish(false, $"movie ended without accepted button click (clicks={button.ClickCount}, accepted={button.LastClickAccepted})"); yield break; }
                    yield return Frames(2);
                    if (button.IsVisible)
                    { Finish(false, "button remained visible after movie closed"); yield break; }
                    Finish(true, $"look={look} movie={movieName} bounds=({bound.x:F0},{bound.y:F0},{bound.width:F0}x{bound.height:F0}) clicked-at=({at.x:F0},{at.y:F0}) clicks={button.ClickCount} closed-in={took:F2}s");
                    yield break;
                }
                yield return null;
            }
            Finish(false, $"movie {movieName} still active {StallSeconds:F0}s after click (clicks={button.ClickCount}, accepted={button.LastClickAccepted}, playing={movie.Playback.playing}, ended={movie.Playback.ended})");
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
                Debug.Log($"ffx selftest skip-fmv: picture {path} ({tex.width}x{tex.height})");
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
            string line = $"ffx selftest skip-fmv: {(pass ? "PASS" : "FAIL")} ({why})";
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
            if (_savedBackground) InputSystem.settings.backgroundBehavior = _prevBackground;
        }
    }
}
