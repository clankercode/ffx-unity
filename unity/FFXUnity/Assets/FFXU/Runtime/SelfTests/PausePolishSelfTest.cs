// FFXU (lane B418, pause-menu-polish): the pause menu's polish, live.
#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using FFXU.Runtime.Saves;
using FFXU.Runtime.UI;
using Unity.Collections;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;

namespace FFXU.Runtime
{
    /// <summary>
    /// <c>--selftest-pause-polish --devsave=7</c> (a save that starts in the field; run with <c>--assume-focus</c>):
    /// lane B418's items in a real player, through the player's own input and the menu's own rows.
    /// <list type="number">
    /// <item>Triangle at ×3: the game's speed before (×3), with the menu open (×1) and after it closed (×3 again).</item>
    /// <item>The game's own pause (Start) in the field at ×1 and ×4: the card's title ("Paused"), its alpha against the
    /// game's depth each frame (never ahead of it on the way in, never back up on the way out, no step of half or more),
    /// each fade's length against the game's 16 updates, and Enter on the settled card resuming the game.</item>
    /// <item>Quit to Start Screen under the game's own pause (review of B418): greyed, "Resume the game first", the
    /// cursor skips it; then the menu and the pause are resumed.</item>
    /// <item>Quit to Start Screen from the field, a battle (<c>--battle=F,G,M</c>, 8,0,4) and a cutscene (developer save
    /// 22, its movie skipped): the Esc menu's Quit page, its row, Confirm, and the title (map 0x17) with the load cover
    /// gone.</item>
    /// <item>The pause in that cutscene: "Cutscene paused", and Enter resumes.</item>
    /// </list>
    /// Pictures go to <c>selftest-shots/pause-polish-*.png</c> and every fade's frames to
    /// <c>selftest-shots/pause-polish-fade.csv</c>; <c>--pause-polish-clip</c> keeps every rendered frame of the field
    /// pauses (<c>selftest-shots/pause-polish-clip/x1</c>, <c>x4</c>) for a clip (with <c>--fps-cap=60</c>, 60 fps).
    /// </summary>
    [DefaultExecutionOrder(1100)]
    internal sealed class PausePolishSelfTest : MonoBehaviour
    {
        private const int TriangleScan = 0x2f, CancelScan = 0x2d, StartScan = 0x30;
        private const ushort TitleMap = 0x17;
        private bool _done;
        private Clip? _clip;
        private readonly List<string> _results = new();
        private readonly StringBuilder _csv = new("pause,speed,phase,t,depth,alpha,paused\n");
        private string _step = "boot";

        private static double Now => Time.realtimeSinceStartupAsDouble;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (GameSettings.Flag("selftest-pause-polish")) new GameObject("Pause polish check").AddComponent<PausePolishSelfTest>();
        }

        private IEnumerator Start()
        {
            if (GameSettings.Arg("devsave") == null) { Finish(false, "pass --devsave=7 (a save that starts in the field)"); yield break; }
            if (GameSettings.Flag("pause-polish-clip"))
            {
                _clip = new Clip(Path.Combine(Paths.Data, "selftest-shots", "pause-polish-clip"));
                StartCoroutine(ClipFrames());
            }
            StartCoroutine(Watch());
            yield return Field("the developer save's field", SelfTestProgress.BootStallSeconds);
            if (_done) yield break;

            yield return TriangleSpeed();
            if (_done) yield break;
            yield return Card("field-x1", 1, "Paused");
            if (_done) yield break;
            yield return Card("field-x4", 4, "Paused");
            if (_done) yield break;
            GameHost.Instance!.Game!.SetSpeed(1);
            yield return Wait(0.5);
            yield return TitleRefusedWhilePaused();
            if (_done) yield break;

            yield return TitleFrom("field");
            if (_done) yield break;

            yield return Dev(7);
            if (_done) yield break;
            yield return Field("developer save 7 again", 120);
            if (_done) yield break;
            yield return Battle();
            if (_done) yield break;
            yield return TitleFrom("battle");
            if (_done) yield break;

            yield return Dev(22);
            if (_done) yield break;
            yield return Cutscene();
            if (_done) yield break;
            yield return Card("cutscene", 1, "Cutscene paused");
            if (_done) yield break;
            yield return TitleFrom("cutscene");
            if (_done) yield break;

            Finish(true, string.Join(" | ", _results));
        }

        // ---- 1. Triangle at x3 ----

        private IEnumerator TriangleSpeed()
        {
            _step = "Triangle at x3";
            var host = GameHost.Instance!;
            var game = host.Game!;
            game.SetSpeed(3);
            yield return Wait(1);
            double before = game.Speed;
            if (Math.Abs(before - 3) > 0.01) { Finish(false, $"the speed did not take x3 (x{before:0.##})"); yield break; }
            double lastTap = -10;
            yield return Until(() =>
            {
                if ((Menus() & 2u) != 0) return true;
                if (Now - lastTap > 1.5 && SelfTestInput.TapIfIdle(host, TriangleScan)) lastTap = Now;
                return false;
            }, 20, "the Triangle menu opening");
            if (_done) yield break;
            yield return Wait(1);
            double during = game.Speed;
            Shot("pause-polish-triangle-x1");
            yield return Wait(0.3);
            lastTap = -10;
            yield return Until(() =>
            {
                if (Menus() == 0) return true;
                if (Now - lastTap > 1.5 && SelfTestInput.TapIfIdle(host, CancelScan)) lastTap = Now;
                return false;
            }, 20, "the Triangle menu closing");
            if (_done) yield break;
            yield return Wait(1.5);
            double after = game.Speed;
            string line = FormattableString.Invariant($"Triangle at x3: before x{before:0.##}, open x{during:0.##}, closed x{after:0.##}");
            Debug.Log("ffx selftest: pause polish: " + line);
            if (Math.Abs(during - 1) > 0.01) { Finish(false, line + ": the open menu did not run at x1"); yield break; }
            if (Math.Abs(after - 3) > 0.01) { Finish(false, line + ": the player's x3 did not come back"); yield break; }
            _results.Add(line);
            game.SetSpeed(1);
            yield return Wait(0.5);
        }

        // ---- 2 and 4. The game's own pause card ----

        private IEnumerator Card(string tag, double speed, string title)
        {
            _step = $"the pause card ({tag})";
            var host = GameHost.Instance!;
            var game = host.Game!;
            var ui = Ui.Instance!;
            if (Math.Abs(game.Speed - speed) > 0.01) { game.SetSpeed(speed); yield return Wait(0.5); }
            bool clip = _clip != null && tag.StartsWith("field", StringComparison.Ordinal);
            if (clip) _clip!.Start(tag.Substring(6));
            yield return Wait(clip ? 0.3 : 0);

            // in: Start, and the card follows the game's depth up to a settled card
            var fade = new FadeTrace(this, tag, speed, "in");
            double lastTap = -10;
            int resumes = ui.Pause.CardResumes;
            while (!_done)
            {
                int depth = game.PauseFade();
                bool paused = host.View.Current?.World.Paused == true;
                if (!paused && depth == 0 && Now - lastTap > 1.5 && SelfTestInput.TapIfIdle(host, StartScan)) lastTap = Now;
                if (!fade.Sample(depth, ui.Pause.CardAlpha, paused, rising: true)) yield break;
                if (ui.Pause.CardTakesConfirm && ui.Pause.CardAlpha >= 1) break;
                if (fade.Elapsed > 15) { Finish(false, $"{tag}: the card never settled ({fade.Last})"); yield break; }
                yield return null;
            }
            if (_done) yield break;
            if (!fade.Check(PauseCardFade.Seconds(speed))) yield break;
            if (ui.Pause.CardTitle != title) { Finish(false, $"{tag}: the card says \"{ui.Pause.CardTitle}\", not \"{title}\""); yield break; }
            yield return Wait(0.5);
            Shot($"pause-polish-card-{tag}");
            yield return Wait(0.4);

            // out: Enter on the card, and the card follows the game's depth back down
            // the trace samples from the frame Enter goes down: at x4 the game's whole fade out (0.133 s) is about as
            // long as the key's hold, so sampling only after the tap would see none of it
            var back = new FadeTrace(this, tag, speed, "out");
            var input = new SelfTestInput("pause-polish-kb");
            bool tapped = false;
            try
            {
                input.EnsureKeyboard();
                yield return null;
                StartCoroutine(TapThen(input.Tap(Key.Enter, SelfTestInput.GameHoldSeconds), () => tapped = true));
                while (!_done)
                {
                    int depth = game.PauseFade();
                    bool paused = host.View.Current?.World.Paused == true;
                    if (!back.Sample(depth, ui.Pause.CardAlpha, paused, rising: false)) yield break;
                    if (tapped && !paused && depth == 0 && ui.Pause.CardAlpha <= 0 && !ui.Pause.CardShown) break;
                    if (back.Elapsed > 10) { Finish(false, $"{tag}: the game did not come back from its pause ({back.Last})"); yield break; }
                    yield return null;
                }
            }
            finally
            {
                input.Dispose();
            }
            if (_done) yield break;
            if (ui.Pause.CardResumes == resumes) { Finish(false, $"{tag}: Enter on the settled card did not resume (screen '{ui.Pause.Screen}')"); yield break; }
            if (!back.Check(PauseCardFade.Seconds(speed))) yield break;
            yield return Wait(clip ? 0.3 : 0);
            if (clip) _clip!.Stop();
            string line = FormattableString.Invariant(
                $"{tag}: \"{title}\", in {fade.Seconds:0.000} s / out {back.Seconds:0.000} s (game x{speed:0.#}: {PauseCardFade.Seconds(speed):0.000} s), Enter resumed");
            Debug.Log("ffx selftest: pause polish: " + line);
            _results.Add(line);
            File.WriteAllText(Path.Combine(ShotsDir(), "pause-polish-fade.csv"), _csv.ToString());
        }

        /// <summary>One fade's frames: the card's alpha against the game's depth.</summary>
        private sealed class FadeTrace
        {
            private readonly PausePolishSelfTest _test;
            private readonly string _tag, _phase;
            private readonly double _speed, _began = Now;
            private double _first = -1, _last = -1;
            private float _alpha = -1, _maxStep;
            private int _frames;
            internal FadeTrace(PausePolishSelfTest test, string tag, double speed, string phase)
            { _test = test; _tag = tag; _speed = speed; _phase = phase; }

            internal double Elapsed => Now - _began;
            /// <summary>From the game's first step to its last (depth 4 to 64 in, 60 to 0 out).</summary>
            internal double Seconds => _first < 0 || _last < 0 ? -1 : _last - _first;
            internal string Last { get; private set; } = "";

            internal bool Sample(int depth, float alpha, bool paused, bool rising)
            {
                double t = Now;
                bool moving = rising ? depth > 0 : depth < PauseCardFade.FullDepth;
                bool ended = rising ? depth >= PauseCardFade.FullDepth : depth <= 0;
                if (moving && _first < 0) _first = t;
                if (ended && _first >= 0 && _last < 0) _last = t;
                Last = FormattableString.Invariant($"depth {depth}, alpha {alpha:0.000}, paused {paused}");
                if (_first >= 0 || alpha > 0)
                {
                    _frames++;
                    _test._csv.Append(FormattableString.Invariant(
                        $"{_tag},{_speed:0.#},{_phase},{(_first < 0 ? 0 : t - _first):0.0000},{depth},{alpha:0.0000},{(paused ? 1 : 0)}\n"));
                }
                if (_alpha >= 0)
                {
                    float step = alpha - _alpha;
                    _maxStep = Mathf.Max(_maxStep, Mathf.Abs(step));
                    if (rising && step < -1e-4f) return _test.Fail($"{_tag} in: the card went back down ({_alpha:0.000} → {alpha:0.000}): a flash");
                    if (!rising && step > 1e-4f) return _test.Fail($"{_tag} out: the card came back up ({_alpha:0.000} → {alpha:0.000}): a flash");
                }
                // the card follows the depth: on the way in it is never ahead of what the game has shown
                // (one frame's lag in the order of the reads is allowed: the card ticks before this check reads the depth)
                if (rising && depth >= 0 && alpha > depth / (float)PauseCardFade.FullDepth + 0.13f)
                    return _test.Fail($"{_tag} in: the card ({alpha:0.000}) ran ahead of the game ({depth}/64)");
                _alpha = alpha;
                return true;
            }

            internal bool Check(double expected)
            {
                if (_maxStep >= 0.5f) return _test.Fail($"{_tag} {_phase}: a step of {_maxStep:0.000} in one frame: a pop");
                // the game steps 15 more times after its first (16 updates): its own time, give or take a frame or two
                double want = expected * 15 / 16, slack = Math.Max(0.1, want * 0.35);
                if (Seconds < 0 || Math.Abs(Seconds - want) > slack)
                    return _test.Fail(FormattableString.Invariant(
                        $"{_tag} {_phase}: the game's fade took {Seconds:0.000} s, not {want:0.000} s (±{slack:0.000})"));
                Debug.Log(FormattableString.Invariant(
                    $"ffx selftest: pause polish: {_tag} {_phase}: {_frames} frames, game fade {Seconds:0.000} s (want {want:0.000}), largest step {_maxStep:0.000}"));
                return true;
            }
        }

        // ---- 3. Quit to Start Screen ----

        /// <summary>
        /// Review of B418: under the game's own pause (Start) the Esc menu still opens, but Quit to Start Screen is greyed
        /// with "Resume the game first" (the game's jump to the title keeps its pause and the sounds it stopped), the
        /// cursor skips it and the map stays. Then the menu and the game's pause are resumed.
        /// </summary>
        private IEnumerator TitleRefusedWhilePaused()
        {
            _step = "Quit to Start Screen under the game's own pause";
            var host = GameHost.Instance!;
            var game = host.Game!;
            var ui = Ui.Instance!;
            double lastTap = -10;
            yield return Until(() =>
            {
                bool paused = host.View.Current?.World.Paused == true;
                if (!paused && Now - lastTap > 1.5 && SelfTestInput.TapIfIdle(host, StartScan)) lastTap = Now;
                return paused && ui.Pause.CardTakesConfirm;
            }, 15, "the game's own pause");
            if (_done) yield break;
            int from = Map();
            ui.Pause.Open(host, game, false);
            yield return Until(() => ui.Pause.Blocking, 5, "the Esc menu over the game's pause");
            if (_done) yield break;
            ui.Pause.SelectHome(PauseView.HomeRow.Quit);
            yield return Wait(0.4);
            if (ui.Pause.QuitRowEnabledForTest(PauseView.QuitTitleRow))
            { Finish(false, $"paused: Quit to Start Screen is not greyed under the game's pause ({Describe()})"); yield break; }
            if (ui.Pause.NoteForTest != PauseView.TitleGamePaused)
            { Finish(false, $"paused: the note says \"{ui.Pause.NoteForTest}\", not \"{PauseView.TitleGamePaused}\""); yield break; }
            // Down skips the greyed row (to Quit to desktop, never confirmed here): the cursor never rests on it
            ui.Pause.HandleOpenInput(new PauseView.MenuKeys { Down = true, AnyKey = true });
            if (ui.Pause.Cursor == PauseView.QuitTitleRow)
            { Finish(false, "paused: the cursor rests on the greyed Quit to Start Screen"); yield break; }
            ui.Pause.HandleOpenInput(new PauseView.MenuKeys { Up = true, AnyKey = true });
            yield return Wait(0.3);
            Shot("pause-polish-quit-page-paused");
            yield return Wait(1);
            if (Map() != from || ui.LoadWaiting) { Finish(false, $"paused: map {from} left under the game's pause ({Describe()})"); yield break; }
            ui.Pause.Resume();
            yield return Until(() => !ui.Pause.Blocking, 5, "the Esc menu closing");
            if (_done) yield break;
            // the game's own pause is still on: its card resumes it
            lastTap = -10;
            yield return Until(() =>
            {
                bool paused = host.View.Current?.World.Paused == true;
                if (paused && Now - lastTap > 1.5 && SelfTestInput.TapIfIdle(host, StartScan)) lastTap = Now;
                return !paused && game.PauseFade() == 0;
            }, 15, "the game coming back from its pause");
            if (_done) yield break;
            yield return Field("the field after the refused quit", 30);
            if (_done) yield break;
            const string line = "title refused under the game's own pause (greyed, \"Resume the game first\", map kept)";
            Debug.Log("ffx selftest: pause polish: " + line);
            _results.Add(line);
        }

        private IEnumerator TitleFrom(string place)
        {
            _step = $"Quit to Start Screen from the {place}";
            var host = GameHost.Instance!;
            var game = host.Game!;
            var ui = Ui.Instance!;
            ui.Pause.Open(host, game, false);
            yield return Until(() => ui.Pause.Blocking, 5, $"{place}: the Esc menu opening");
            if (_done) yield break;
            yield return Wait(0.4);
            ui.Pause.SelectHome(PauseView.HomeRow.Quit);
            yield return Wait(0.4); // the open menu's ticks read the row's refusal
            if (!ui.Pause.QuitRowEnabledForTest(PauseView.QuitTitleRow))
            { Finish(false, $"{place}: Quit to Start Screen is greyed: \"{ui.Pause.NoteForTest}\" ({Describe()})"); yield break; }
            ui.Pause.HandleOpenInput(new PauseView.MenuKeys { Down = true, AnyKey = true });
            if (ui.Pause.Cursor != PauseView.QuitTitleRow)
            { Finish(false, $"{place}: Down from Keep playing went to row {ui.Pause.Cursor}, not Quit to Start Screen"); yield break; }
            yield return Wait(0.3);
            Shot($"pause-polish-quit-page-{place}");
            yield return Wait(0.3);
            int from = Map();
            double asked = Now;
            ui.Pause.HandleOpenInput(new PauseView.MenuKeys { Confirm = true, AnyKey = true });
            if (ui.Pause.Blocking) { Finish(false, $"{place}: Confirm on Quit to Start Screen kept the menu: \"{ui.Pause.NoteForTest}\""); yield break; }
            // the game's own reset (AtelJumpGameOver) runs its start-up route: the title (0x17), then on to the logo
            // (0x15c) and the opening (0x15d) as at boot; the title must be reached, and the cover gone
            bool sawTitle = false;
            yield return Until(() =>
            {
                int map = Map();
                if (map == TitleMap) sawTitle = true;
                return sawTitle && SelfTestProgress.IsTitleOrOpeningMap(map) && !LoadCover.Rule.Active && !ui.LoadWaiting
                    && !ui.SaveBusy;
            }, 90, $"{place}: the start screen");
            if (_done) yield break;
            double took = Now - asked;
            yield return Wait(1.5);
            Shot($"pause-polish-title-from-{place}");
            string line = FormattableString.Invariant($"title from the {place} (map {from}) in {took:0.0} s");
            Debug.Log("ffx selftest: pause polish: " + line);
            _results.Add(line);
            yield return Wait(0.5);
        }

        private IEnumerator Dev(int n)
        {
            _step = $"developer save {n}";
            var game = GameHost.Instance!.Game!;
            var ui = Ui.Instance!;
            double end = Now + 20;
            while (!ui.LoadDevSave(game, n))
            {
                if (Now > end) { Finish(false, $"developer save {n} was not asked (busy {ui.SaveBusy}, {Describe()})"); yield break; }
                yield return Wait(0.5);
            }
            yield return Wait(1);
        }

        private IEnumerator Battle()
        {
            _step = "the battle";
            var host = GameHost.Instance!;
            var game = host.Game!;
            var parts = (GameSettings.Arg("battle") ?? "8,0,4").Split(',');
            if (parts.Length != 3 || !int.TryParse(parts[0], out int f) || !int.TryParse(parts[1], out int g) || !int.TryParse(parts[2], out int m))
            { Finish(false, "use --battle=FIELD,GROUP,FORMATION"); yield break; }
            if (!game.RequestBattle(f, g, m)) { Finish(false, $"the battle was not queued: {game.LastError}"); yield break; }
            yield return Until(() => host.View.Current is { } s && s.World.Battle && StateView3D.Instance?.MapLevel == s.World.Level
                && game.LoadAvailability == 3, 60, "the battle");
            if (_done) yield break;
            yield return Wait(3);
        }

        private IEnumerator Cutscene()
        {
            _step = "developer save 22's cutscene";
            var host = GameHost.Instance!;
            var game = host.Game!;
            var ui = Ui.Instance!;
            int skips = 0;
            double since = -1, end = Now + 150;
            while (!_done)
            {
                if (Media.MovieView.Instance is { PictureVisible: true } movie && !movie.Skipping && skips < 3 && movie.Skip()) skips++;
                bool ready = host.View.Current is { } s && !s.World.PlayerControl && !s.World.Battle && !s.World.MapChange
                    && !s.World.MapLoading && s.World.EventFrame > 10 && game.LoadAvailability == 7
                    && Media.MovieView.Instance is not { IsActive: true } && StateView3D.Instance?.MapLevel == s.World.Level
                    && !ui.LoadWaiting && !LoadCover.Rule.Active;
                if (!ready) since = -1; else if (since < 0) since = Now; else if (Now - since > 1.5) break;
                if (Now > end) { Finish(false, $"the cutscene never came ({Describe()})"); yield break; }
                yield return null;
            }
            Debug.Log($"ffx selftest: pause polish: in developer save 22's scene ({Describe()}; movie skips {skips})");
        }

        // ---- helpers ----

        private IEnumerator Field(string what, double seconds)
        {
            double since = -1, end = Now + seconds;
            while (!_done)
            {
                bool ok = GameHost.Instance is { Started: true, Game: { } } h && Ui.Instance is { } ui && h.View.Current is { } s
                    && s.Save.Valid && s.World.PlayerControl && !s.World.Battle && !s.World.MapLoading && !s.World.MapChange
                    && !s.World.Fading && !s.World.Paused && s.Menus.MainMask == 0 && !s.Menus.EscMenu
                    && StateView3D.Instance?.MapLevel == s.World.Level && !ui.SaveBusy && !ui.LoadWaiting && !LoadCover.Rule.Active;
                if (!ok) since = -1; else if (since < 0) since = Now; else if (Now - since > 2) yield break;
                if (Now > end) { Finish(false, $"{what}: no field control within {seconds:0} s ({Describe()})"); yield break; }
                yield return null;
            }
        }

        private IEnumerator Until(Func<bool> done, double seconds, string what)
        {
            double end = Now + seconds;
            while (!_done && !done())
            {
                if (Now > end) { Finish(false, $"{what}: not within {seconds:0} s ({Describe()})"); yield break; }
                yield return null;
            }
        }

        private static IEnumerator TapThen(IEnumerator tap, Action then)
        {
            yield return tap;
            then();
        }

        private static IEnumerator Wait(double seconds)
        {
            double end = Now + seconds;
            while (Now < end) yield return null;
        }

        private IEnumerator Watch()
        {
            double limit = GameSettings.Int("selftest-timeout", 600);
            while (!_done)
            {
                if (GameHost.Instance is { } h && h.Error.Length != 0) { Finish(false, h.Error); yield break; }
                if (Time.realtimeSinceStartupAsDouble > limit) { Finish(false, $"timed out at {_step} ({Describe()})"); yield break; }
                yield return null;
            }
        }

        private static uint Menus() => GameHost.Instance?.View.Current is { } s ? s.Menus.MainMask : 0;
        private static int Map() => GameHost.Instance?.View.Current is { } s ? s.World.Map : -1;

        private static string Describe()
        {
            if (GameHost.Instance is not { Game: { } game } h || h.View.Current is not { } s) return "no game";
            var w = s.World;
            return FormattableString.Invariant(
                $"map {w.Map}, battle {w.Battle}, control {w.PlayerControl}, paused {w.Paused}, depth {game.PauseFade()}, load code {game.LoadAvailability}, menus 0x{s.Menus.MainMask:x}, speed x{game.Speed:0.##}");
        }

        private static string ShotsDir()
        {
            string dir = Path.Combine(Paths.Data, "selftest-shots");
            Directory.CreateDirectory(dir);
            return dir;
        }

        private static void Shot(string name)
        {
            ScreenCapture.CaptureScreenshot(Path.Combine(ShotsDir(), name + ".png"));
            Debug.Log($"ffx selftest: pause polish: picture {name}.png");
        }

        private bool Fail(string why)
        {
            Finish(false, why);
            return false;
        }

        private void Finish(bool pass, string note)
        {
            if (_done) return;
            _done = true;
            try { File.WriteAllText(Path.Combine(ShotsDir(), "pause-polish-fade.csv"), _csv.ToString()); }
            catch (Exception e) { Debug.LogWarning($"ffx selftest: pause polish: the fade table was not written: {e.Message}"); }
            GameHost.Instance?.Game?.SetSpeed(1);
            Debug.Log($"ffx selftest: {(pass ? "PASS" : "FAIL")} (pause polish: {note})");
            SelfTestExit.Quit(pass ? 0 : 1);
        }

        private IEnumerator ClipFrames()
        {
            var end = new WaitForEndOfFrame();
            while (!_done)
            {
                yield return end;
                _clip?.Frame();
            }
        }

        /// <summary>Every rendered frame between <see cref="Start"/> and <see cref="Stop"/> as a JPEG (CameraCullTest's writer).</summary>
        private sealed class Clip
        {
            private const int MaxFrames = 900;
            private readonly string _dir;
            private string _tag = "";
            private bool _on;
            private int _frame, _pending;
            public Clip(string dir) { _dir = dir; }
            public void Start(string tag) { _tag = tag; _on = true; _frame = 0; Directory.CreateDirectory(Path.Combine(_dir, tag)); }
            public void Stop() => _on = false;
            public void Frame()
            {
                if (!_on || _frame >= MaxFrames || _pending > 24) return;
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
