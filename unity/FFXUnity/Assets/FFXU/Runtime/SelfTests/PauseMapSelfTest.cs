// FFXU (lane B471, pause-map-white): the Esc menu's room map after its sub-pages, live.
#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using FFXU.Runtime.Saves;
using FFXU.Runtime.UI;
using UnityEngine;
using UnityEngine.InputSystem;

namespace FFXU.Runtime
{
    /// <summary>
    /// <c>--selftest-pause-map --devsave=22</c> (a save that starts in a cutscene; run with <c>--assume-focus --mute</c>;
    /// <c>--devsave=7</c> for the field): lane B471's white box in a real player, through the Esc menu's own pages.
    /// <list type="number">
    /// <item>The owner's log: the Esc menu open, to Settings, two bug reports one after the other from there (the report's
    /// key over the menu, each closed with Esc), Back to Home.</item>
    /// <item>The room map's still asked for at another size while Settings is up (any other maker of it), Back to Home.</item>
    /// <item>Every other sub-page of the Home page, and back each time.</item>
    /// <item>A bug report from Home.</item>
    /// <item>The menu closed and opened again.</item>
    /// </list>
    /// At each return to Home the rail's picture is read (its texture exists, and a RenderTexture has its graphics
    /// resource) and the frame is taken: <c>selftest-shots/pause-map-N-*.png</c>. The map box's mean colour is logged, and a
    /// white box fails; so does a picture whose texture is gone while its box is shown.
    /// </summary>
    [DefaultExecutionOrder(1100)]
    internal sealed class PauseMapSelfTest : MonoBehaviour
    {
        /// <summary>A map box whose pixels average this bright (0..1) is the white box.</summary>
        internal const float White = 180f / 255f;
        /// <summary>A frame read back this dark is a read-back that came back empty (the hidden display does at times): taken again.</summary>
        internal const float Blank = 5f / 255f;
        private static readonly PauseView.HomeRow[] Rows =
        {
            PauseView.HomeRow.Saves, PauseView.HomeRow.Features, PauseView.HomeRow.Parameters,
            PauseView.HomeRow.Rename, PauseView.HomeRow.Mods, PauseView.HomeRow.Quit, PauseView.HomeRow.Settings,
        };
        private readonly SelfTestInput _input = new();
        private readonly List<string> _problems = new();
        private bool _done;
        private int _pictures, _reports;
        private float _brightest = -1f;
        private string _step = "boot";

        private static double Now => Time.realtimeSinceStartupAsDouble;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (GameSettings.Flag("selftest-pause-map")) new GameObject("Pause map check").AddComponent<PauseMapSelfTest>();
        }

        private IEnumerator Start()
        {
            if (!int.TryParse(GameSettings.Arg("devsave"), out int save) || save <= 0)
            { Finish("pass --devsave=22 (a save that starts in a cutscene) or --devsave=7 (the field)"); yield break; }
            _input.EnsureKeyboard();
            StartCoroutine(Watch());
            yield return InScene(save);
            if (_done) yield break;

            yield return OwnersWay();
            if (_done) yield break;
            yield return RemadeElsewhere();
            if (_done) yield break;
            yield return EveryPage();
            if (_done) yield break;
            yield return ReportFromHome();
            if (_done) yield break;
            yield return Reopen();
            if (_done) yield break;
            Finish(_problems.Count == 0 ? null : $"{_problems.Count} problem(s), each on its own line above; the first: {_problems[0]}");
        }

        // ---- 1. The owner's way ----

        /// <summary>
        /// The owner's log (the report of 16:28): the Esc menu open on Settings, two bug reports one after the other from
        /// there, Back to Home, and the map's box white. Whatever asks the room map for the still at another pixel size
        /// frees the still Home's picture shows (its targets are made for one size at a time); Home asks again only when
        /// its box is another size than it drew for, so it keeps showing the freed one.
        /// </summary>
        private IEnumerator OwnersWay()
        {
            _step = "the owner's way: Settings, two bug reports there, Back to Home";
            yield return Open();
            if (_done) yield break;
            var pause = Ui.Instance!.Pause;
            (int w, int h) home = pause.StillSize;
            yield return Read("home-first-open");
            if (_done) yield break;

            pause.SelectHome(PauseView.HomeRow.Settings);
            yield return Until(() => pause.PageForTest == "Options", 5, "the Settings page");
            if (_done) yield break;
            yield return Wait(0.6);
            (int w, int h) settings = pause.StillSize;
            Say($"Settings: the rail's box asks for the room map at {settings.w}x{settings.h} (Home's does at {home.w}x{home.h})");

            for (int report = 1; report <= 2 && !_done; report++)
            {
                yield return Report();
                if (_done) yield break;
                if (!pause.Blocking) { Finish("the bug report's Esc closed the Esc menu too"); yield break; }
                if (pause.PageForTest != "Options") { Finish($"the bug report's Esc left Settings for {pause.PageForTest}"); yield break; }
                yield return Read($"settings-after-report-{report}");
            }

            pause.BackForTest();
            yield return Until(() => pause.PageForTest == "Home", 5, "Home again");
            if (_done) yield break;
            yield return Read("home-back-from-settings");
        }

        /// <summary>
        /// The same by any other maker of the still: something asks the room map for it at another size while a sub-page
        /// is up (the warmer after a window or UI-scale change; a report while the rail has no size, which asks for
        /// 640x360). Home's box is as it drew for, so only a picture that is looked after shows the map again.
        /// </summary>
        private IEnumerator RemadeElsewhere()
        {
            _step = "the still made again at another size while Settings is up";
            var ui = Ui.Instance!;
            var pause = ui.Pause;
            var view = RoomMap.MapView.Instance;
            if (view == null) { _step += " (no room map in this run)"; yield break; }
            pause.SelectHome(PauseView.HomeRow.Settings);
            yield return Until(() => pause.PageForTest == "Options", 5, "the Settings page");
            if (_done) yield break;
            yield return Wait(0.6);
            (int w, int h) home = pause.StillSize;
            int wider = home.w * 12 / 10, taller = home.h * 12 / 10;
            var again = view.DrawStill(wider, taller, ui.PanelScale);
            var still = view.StillPicture;
            Say($"the room map was asked for the still at {wider}x{taller} while Settings is up (Home's picture shows {home.w}x{home.h}): "
                + $"{(again == null ? "nothing came" : "it was drawn")}; the room map's own still is now {(LivePicture.Live(still) ? $"{still!.width}x{still.height}" : "none")}");
            pause.BackForTest();
            yield return Until(() => pause.PageForTest == "Home", 5, "Home again");
            if (_done) yield break;
            yield return Read("home-back-from-settings-still-remade");
        }

        // ---- 3. Every sub-page and back ----

        private IEnumerator EveryPage()
        {
            _step = "every sub-page and back";
            var pause = Ui.Instance!.Pause;
            for (int i = 0; i < Rows.Length && !_done; i++)
            {
                string row = Rows[i].ToString().ToLowerInvariant();
                pause.SelectHome(Rows[i]);
                yield return Wait(0.6);
                string page = pause.PageForTest;
                if (page == "Home") { Say($"Home > {Rows[i]}: not opened from here"); continue; }
                for (int back = 0; back < 6 && pause.PageForTest != "Home"; back++) { pause.BackForTest(); yield return Wait(0.2); }
                yield return Wait(0.5);
                yield return Read($"home-back-from-{row}");
            }
        }

        // ---- 4. A bug report from Home ----

        private IEnumerator ReportFromHome()
        {
            _step = "a bug report from Home";
            var pause = Ui.Instance!.Pause;
            yield return Report();
            if (_done) yield break;
            if (!pause.Blocking) { Finish("the bug report's Esc closed the Esc menu too"); yield break; }
            yield return Wait(0.5);
            yield return Read("home-after-report");
        }

        // ---- 5. Closed and opened again ----

        private IEnumerator Reopen()
        {
            _step = "closed and opened again";
            var pause = Ui.Instance!.Pause;
            pause.Resume();
            yield return Until(() => !pause.Blocking, 5, "the Esc menu closing");
            if (_done) yield break;
            yield return Wait(0.5);
            yield return Open();
            if (_done) yield break;
            yield return Read("home-opened-again");
        }

        // ---- the parts ----

        private IEnumerator Open()
        {
            var host = GameHost.Instance!;
            var game = host.Game!;
            var pause = Ui.Instance!.Pause;
            pause.Open(host, game, false);
            yield return Until(() => pause.Blocking, 5, "the Esc menu opening");
            if (_done) yield break;
            yield return Until(() => pause.InfoPicture != null, 10, "the room's map in the Esc menu's rail");
            if (_done) yield break;
            yield return Wait(0.5);
        }

        /// <summary>The bug report's key over whatever is open (as the owner presses it), then Esc, which drops the report.</summary>
        private IEnumerator Report()
        {
            var reports = BugReports.Instance;
            if (reports == null) { _step += " (the bug report box is not in this run)"; Say("no bug report box in this run"); yield break; }
            BugReports.AllowKeyForSelfTest = true;
            try
            {
                yield return _input.Tap(Key.Insert);
                yield return Until(() => reports.Shown, 15, "the bug report box");
                if (_done) yield break;
                yield return Wait(1.5); // its room map is drawn and read back
                DescribeStill($"report {++_reports}, from {Ui.Instance!.Pause.PageForTest}");
                yield return _input.Tap(Key.Escape);
                yield return Until(() => !reports.Busy, 10, "the bug report box closing");
            }
            finally { BugReports.AllowKeyForSelfTest = false; }
        }

        /// <summary>One line on the room map's still: the size the rail asks for, the size its maker last made, and what the
        /// rail's picture holds (the report asks for the still itself, at the rail's size or 640x360 while the rail has none).</summary>
        private static void DescribeStill(string what)
        {
            var pause = Ui.Instance!.Pause;
            var (width, height) = pause.StillSize;
            var still = RoomMap.MapView.Instance?.StillPicture;
            Texture? picture = pause.InfoPicture;
            string holds = LivePicture.Live(picture) ? $"live, {picture!.width}x{picture.height}" : pause.InfoPictureLost ? "a destroyed texture" : "none";
            Say($"{what}: the rail asks for {width}x{height}, the room map's own still is {(LivePicture.Live(still) ? $"{still!.width}x{still.height}" : "none")}"
                + $", the rail's picture holds {holds}");
        }

        /// <summary>What one return to Home shows. The box's colour is read with the frame's rows counted from the top
        /// (<see cref="Box"/>) and from the bottom (<see cref="Mirror"/>): a captured frame's first row is the bottom on
        /// some graphics APIs and the top on others, and the rail is dark both ways, so the white box shows in one of them.</summary>
        internal readonly struct Reading
        {
            internal readonly bool Shown, Hidden;
            internal readonly string State;
            internal readonly float Box, Mirror;
            internal Reading(bool shown, bool hidden, string state, float box, float mirror)
            { Shown = shown; Hidden = hidden; State = state; Box = box; Mirror = mirror; }
        }

        /// <summary>The verdict on one reading: null when all is well, else what is wrong.</summary>
        internal static string? Judge(in Reading r)
        {
            if (!r.Shown) return r.Hidden ? null : $"the rail's picture is not live ({r.State})";
            if (r.Box >= White) return $"the map box is white (mean {r.Box:0.000}: {r.State})";
            if (r.Mirror >= White) return $"the map box is white (mean {r.Mirror:0.000}, the frame's rows counted from the other end: {r.State})";
            return null;
        }

        /// <summary>The map box's mean colour (0..1) as the frame shows it, counted from the top and from the bottom, and
        /// the whole frame's mean. <paramref name="box"/> is in screen pixels, from the top-left corner.</summary>
        internal static (float Box, float Mirror, float Frame) Means(Texture2D frame, Rect box)
        {
            int width = frame.width, height = frame.height;
            Color32[] px = frame.GetPixels32();
            var inner = new Rect(box.x + box.width * .1f, box.y + box.height * .1f, box.width * .8f, box.height * .8f);
            int step = Mathf.Max(1, Mathf.RoundToInt(Mathf.Min(inner.width, inner.height) / 24f));
            double top = 0, bottom = 0, whole = 0;
            int n = 0, m = 0;
            for (int y = Mathf.Max(0, Mathf.CeilToInt(inner.yMin)); y < Mathf.Min(height, inner.yMax); y += step)
                for (int x = Mathf.Max(0, Mathf.CeilToInt(inner.xMin)); x < Mathf.Min(width, inner.xMax); x += step)
                {
                    top += Luma(px[(height - 1 - y) * width + x]);
                    bottom += Luma(px[y * width + x]);
                    n++;
                }
            for (int y = 0; y < height; y += 16)
                for (int x = 0; x < width; x += 16) { whole += Luma(px[y * width + x]); m++; }
            return (n == 0 ? -1f : (float)(top / n), n == 0 ? -1f : (float)(bottom / n), m == 0 ? 0f : (float)(whole / m));
        }

        private static double Luma(Color32 c) => (c.r + c.g + c.b) / (3d * 255d);

        /// <summary>Reads the rail's picture, takes the frame and judges it: a white box, or a picture whose texture is
        /// gone under a shown box, is a problem.</summary>
        private IEnumerator Read(string tag)
        {
            yield return Wait(0.7); // the page's layout, and a draw of its own if it asks for one
            var ui = Ui.Instance!;
            var pause = ui.Pause;
            var view = RoomMap.MapView.Instance;
            Texture? picture = pause.InfoPicture;
            bool hidden = !pause.InfoMapShown;
            bool live = LivePicture.Live(picture);
            string state = picture == null
                ? (pause.InfoPictureLost ? "its texture was destroyed under it" : "it was given none")
                : live ? $"live, {picture.width}x{picture.height}" : $"{picture.name} {picture.width}x{picture.height}, which is released";
            var still = view?.StillPicture;
            string line = $"{tag}: page {pause.PageForTest}; the rail's picture {(hidden ? "its box is hidden; " : "")}{state}"
                + $"; the rail asks for {pause.StillSize.Width}x{pause.StillSize.Height}, the room map's own still is {(LivePicture.Live(still) ? $"{still!.width}x{still.height}" : "none")}";
            float box = -1f, mirror = -1f, frameMean;
            if (!hidden)
            {
                Rect units = pause.InfoMapWorldBounds;
                var pixels = new Rect(units.x * ui.PanelScale, units.y * ui.PanelScale, units.width * ui.PanelScale, units.height * ui.PanelScale);
                line += $"; its box {pixels.x:0},{pixels.y:0} {pixels.width:0}x{pixels.height:0} px";
                for (int attempt = 0; attempt < 3 && !_done; attempt++)
                {
                    if (attempt > 0) { Say($"{tag}: the frame read back blank (attempt {attempt}); taking it again"); yield return Wait(0.3); }
                    yield return new WaitForEndOfFrame();
                    Texture2D shot = ScreenCapture.CaptureScreenshotAsTexture();
                    if (shot == null) continue;
                    try
                    {
                        (box, mirror, frameMean) = Means(shot, pixels);
                        if (frameMean < Blank && attempt < 2) continue;
                        string file = $"pause-map-{++_pictures:00}-{tag}.png";
                        File.WriteAllBytes(Path.Combine(ShotsDir(), file), shot.EncodeToPNG());
                        line += $"; the box's mean colour {box:0.000} (rows from the top), {mirror:0.000} (from the bottom); picture {file}";
                    }
                    finally { Destroy(shot); }
                    break;
                }
                if (box >= 0f) _brightest = Mathf.Max(_brightest, Mathf.Max(box, mirror));
            }
            var reading = new Reading(live, hidden, state, box, mirror);
            string? problem = Judge(reading);
            Say(line + (problem == null ? "" : $" PROBLEM: {problem}"));
            if (problem != null) _problems.Add($"{tag}: {problem}");
        }

        // ---- the scene ----

        private IEnumerator InScene(int save)
        {
            _step = save == 22 ? "developer save 22's cutscene" : $"developer save {save}'s field";
            var host = GameHost.Instance!;
            var game = host.Game!;
            var ui = Ui.Instance!;
            int skips = 0;
            double cutscene = -1, field = -1, end = Now + 150;
            while (!_done)
            {
                if (Media.MovieView.Instance is { PictureVisible: true } movie && !movie.Skipping && skips < 3 && movie.Skip()) skips++;
                if (host.View.Current is { } s)
                {
                    bool settled = !s.World.Battle && !s.World.MapChange && !s.World.MapLoading && game.LoadAvailability > 0
                        && Media.MovieView.Instance is not { IsActive: true } && StateView3D.Instance?.MapLevel == s.World.Level
                        && !ui.LoadWaiting && !LoadCover.Rule.Active;
                    bool inCutscene = settled && !s.World.PlayerControl && s.World.EventFrame > 10 && game.LoadAvailability == 7;
                    bool inField = settled && s.World.PlayerControl && !s.World.Fading && !s.World.Paused && s.Menus.MainMask == 0
                        && !s.Menus.EscMenu && s.Save.Valid && !ui.SaveBusy;
                    cutscene = inCutscene ? (cutscene < 0 ? Now : cutscene) : -1;
                    field = inField ? (field < 0 ? Now : field) : -1;
                    if (cutscene >= 0 && Now - cutscene > 1.5) { Say($"in developer save {save}'s scene, a cutscene ({Describe()}; movie skips {skips})"); yield break; }
                    if (field >= 0 && Now - field > 2) { Say($"in developer save {save}'s scene, the field ({Describe()}; movie skips {skips})"); yield break; }
                }
                if (Now > end) { Finish($"developer save {save}'s scene never settled ({Describe()})"); yield break; }
                yield return null;
            }
        }

        // ---- helpers ----

        private IEnumerator Until(Func<bool> done, double seconds, string what)
        {
            double end = Now + seconds;
            while (!_done && !done())
            {
                if (Now > end) { Finish($"{what}: not within {seconds:0} s ({Describe()})"); yield break; }
                yield return null;
            }
        }

        private static IEnumerator Wait(double seconds)
        {
            double end = Now + seconds;
            while (Now < end) yield return null;
        }

        private IEnumerator Watch()
        {
            // counted from here, as every other self-test's is: the player's own start-up is not taken out of the limit
            // (review: the limit was held against the clock itself, so it ran out that much sooner)
            double end = Now + GameSettings.Int("selftest-timeout", 600);
            while (!_done)
            {
                if (GameHost.Instance is { } h && h.Error.Length != 0) { Finish(h.Error); yield break; }
                if (Now > end) { Finish($"timed out at {_step} ({Describe()})"); yield break; }
                yield return null;
            }
        }

        private static string Describe()
        {
            if (GameHost.Instance is not { Game: { } game } h || h.View.Current is not { } s) return "no game";
            var w = s.World;
            return FormattableString.Invariant(
                $"map {w.Map}, battle {w.Battle}, control {w.PlayerControl}, paused {w.Paused}, depth {game.PauseFade()}, load code {game.LoadAvailability}, menus 0x{s.Menus.MainMask:x}");
        }

        private static string ShotsDir()
        {
            string dir = Path.Combine(Paths.Data, "selftest-shots");
            Directory.CreateDirectory(dir);
            return dir;
        }

        private static void Say(string line) => Debug.Log("ffx selftest: pause map: " + line);

        private void Finish(string? why)
        {
            if (_done) return;
            _done = true;
            _input.Dispose();
            string note = why ?? FormattableString.Invariant(
                $"{_pictures} pictures, the rail's picture live at each, no box white (the brightest mean {_brightest:0.000}, white is {White:0.000})");
            Debug.Log($"ffx selftest: {(why == null ? "PASS" : "FAIL")} (pause map: {note})");
            SelfTestExit.Quit(why == null ? 0 : 1);
        }
    }
}
