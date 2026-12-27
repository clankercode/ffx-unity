// FFXU (lane B42, resume-control): a movie's view never outlives the game's movie;
// lane B223 (movie-black): and never stands black over one that plays;
// lane B226 (movie-watch): tells a slow read from a lost one, watches the picture move on, and shows a still.
#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading;
using FFXU.Runtime.Media;
using FFXU.Runtime.UI;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

namespace FFXU.Runtime
{
    /// <summary>
    /// <c>--selftest-movie-close</c> (with a save that reaches a movie, e.g. <c>--loadpack=SAVE --pose-watch=S
    /// --pose-tap</c> to get through the talking): once FFXU's movie view opens, it watches the game's own movie. When the
    /// game's movie is gone (not playing, ended, or another player or open) while the view still stands, the view must
    /// close within <see cref="CloseLimit"/> seconds; it fails at once otherwise. Lane B223 adds: the picture shows within
    /// <see cref="PictureLimit"/> seconds of the open while the game's movie plays (a line each second says what the view,
    /// the decoder and the game's movie do), and <c>--movie-skip=S</c> clicks Skip FMV S seconds after the open, which must
    /// end the movie and the view within <see cref="SkipLimit"/> seconds. <c>--movie-unfocus=S</c> takes the window's focus
    /// away for S seconds <c>--movie-unfocus-at=S</c> (3) seconds after the view opened, or from the talking on
    /// (<c>--movie-unfocus-at=talk</c>): the owner's movie of 2026-12-10 opened with the focus away. It passes when the view
    /// closed after the game's movie ended and the game ran on; fails after <c>--selftest-timeout</c> (240 s) without a movie.
    /// <para><c>--movie-walk=STEPS</c> (lane B223) walks a save that starts in the field into its scene first, as
    /// <c>--camera-cutscene-route</c> is: steps <c>u</c>, <c>r</c>, <c>d</c>, <c>l</c> with seconds (<c>u2.5,r1.5,u8</c>),
    /// each while the player has the control, until the game takes it; then <c>--movie-tap=S</c> (0.45; 0 for none) taps
    /// Confirm through the talking until the movie opens (<c>--movie-walks</c>, 12, walks at most when the scene gives the
    /// control back). <c>--movie-talk-all</c> walks a route of its own instead: up to every character drawn in the room,
    /// the nearest first, with Confirm tapped on the way and for <c>--movie-stand</c> (4) seconds by it, two rounds: a
    /// scene whose movie comes after a talk with each of several characters (the hall of guad06: five) is walked through
    /// them.</para>
    /// <para>The check's faults (lane B223's review: they act only in a run of this check): <c>--movie-import-delay=S</c>
    /// holds the stock file's import S seconds, and <c>--movie-hold-first-frame=S</c> makes the view act as a decoder that
    /// is started and gives no first frame until S running seconds into the movie. One that lasts past
    /// <see cref="MovieView.NoPictureLimit"/> must end the movie by it: the view then closes with the movie ended at 10 s,
    /// neither sooner (a false ending) nor much later. A shorter one must be survived, with its picture within
    /// <see cref="PictureLimit"/>. <c>--movie-no-watch</c> turns the view's watch off (the A/B). The check fails too when
    /// the view closes while its own movie still plays in the game, fault or none.</para>
    /// <para>Lane B226's faults and rules. A movie that plays on without its picture shows a still: a frame kept from its
    /// picture at once when the picture goes or stands still, else the card with the movie's name from its first second
    /// without one, and never a plain black screen (a run with none of these faults shows no still at all).
    /// <c>--movie-import-delay=S</c> with S of 4 or more is a read that brings nothing: the view ends that read four seconds
    /// after its last byte and asks for the file once more (<c>StockStops</c> 1), and ends the movie by the limit;
    /// <c>--movie-slow-import=S</c> one that keeps bringing bytes for S seconds: it is left alone (one ask, no read ended,
    /// the movie not given up) and the picture comes after it. <c>--movie-stall-frame=S</c> holds the decoder from S running
    /// seconds into the movie to its end (<c>S:E</c>: to E, which must be survived): the picture that stands still for two
    /// seconds is counted once (<c>Stalls</c> 1), a kept frame shows, the decoder is started again, and with no frame from
    /// then on the movie ends ten seconds after S. <c>--movie-refuse-end</c> stands for a game that does not end the movie
    /// when the view asks (with a lost read: the view stays with its card until Skip FMV ends it).
    /// <c>--movie-fill-pool=S</c> (lane B226's experiment) fills the thread pool from the moment the save's room is up, before
    /// its movie opens: with the picture due as in a run without it (the stock file is asked for on a thread of its own),
    /// and with <c>--movie-import-on-pool</c> (the file asked for on that pool, as before lane B223) a read that brings
    /// nothing, ended by the limit. <c>--movie-shots=DIR</c> keeps a picture of the window while the still shows and of the
    /// picture that follows it. <c>--movie-quit-after-picture=S</c> asks the player to quit S seconds after the movie's picture
    /// first showed, as the game's own Quit does (a seek in flight lands first, then the movie is closed and its decoder
    /// stopped: without that, asked 0.1 s after a picture that came late, the player did not end in 6 of 7 runs).
    /// <c>--movie-quit-menu=S</c> (the review of lane B226) has that quit made the way a player makes it: the Esc menu
    /// is opened at the quit moment and its Quit to desktop confirmed S seconds (1.5) later through the menu's own input,
    /// which calls <see cref="MovieView.Quit"/> itself. <c>--movie-quit-seek-unlanded</c> has the check's own quit
    /// (<c>--movie-quit-after-picture</c>) wait on a seek that never lands, the way of a decoder stopped with its seek
    /// still in flight: its wait is the seek's whole second, then the player quits 0.25 s after the stop (no real seek is
    /// in flight: the check shows the way, not the hang).
    /// <para>Lane B229 (movie-quit) adds, to run the ways that end the player from outside. <c>--movie-quit-ready=S</c>
    /// (0.1) has the check write the file <c>movie-quit-ready</c> into the run's data folder S seconds after the movie's
    /// picture first showed, and then only watch: the run script closes the window or signals the player when the file
    /// appears, and the check fails if the player is still running 5 s and the quit's bound later. The view's lines
    /// <c>ffx: movies: quit asked from outside ...</c> and <c>ffx: movies: quitting over ...</c> say what each ask found
    /// and which way it went; <c>--movie-quit-hook=off</c> is the A/B (the window's close quits the raw way, as before the
    /// lane). <c>--movie-burn-cpu=N</c> is the stand-in for a slow machine's seek: N threads of the player spin from the
    /// picture while the view's seek is unlanded (at most <c>--movie-burn-seconds</c>, 5), and the real seek lands late, or
    /// not within the quit's wait (<see cref="Burn"/>). A movie's close line and <c>--movie-trace</c> say how long its seeks
    /// took. <c>--movie-quit-raw</c> has <c>--movie-quit-after-picture</c> ask the player to quit the raw way
    /// (<c>Application.Quit</c> itself with exit code 0, or <c>--movie-quit-raw=CODE</c> with that code, as a self-test
    /// that does not know of <see cref="MovieView.Quit"/> ends the player; <c>--movie-quit-raw=fail</c> logs a failing
    /// verdict line first and then asks for 0: over a movie the player must end with 1). <c>--movie-quit-code=N</c>
    /// (lane B236, default 0) sets the exit code passed to <see cref="SelfTestExit.Quit"/> by
    /// <c>--movie-quit-after-picture</c> (without logging a FAIL line, proving a non-zero exit code is preserved over a
    /// playing movie). <c>--movie-quit-hook=off</c> is
    /// the A/B: the hook lets every quit through as it is.</para>
    /// The still card is read off the window half a second after it came: its name must not be empty, and the picture
    /// over its box must be dark and carry writing.</para>
    /// </summary>
    [DefaultExecutionOrder(1100)]
    internal sealed class MovieCloseTest : MonoBehaviour
    {
        private const double CloseLimit = 3;
        /// <summary>Lane B223: how long the view may stand without a picture over the game's playing movie.</summary>
        internal const double PictureLimit = 5;
        /// <summary>Lane B223: how long a click on Skip FMV may take to end the movie and its view.</summary>
        internal const double SkipLimit = 6;
        private const int Confirm = 0x1c;
        private static readonly string[] StepNames = { "u", "r", "d", "l" };
        private static readonly int[] StepCodes = { 0xc8, 0xcd, 0xd0, 0xcb };
        private readonly SelfTestProgress _stall = new("MovieClose");
        private readonly List<(string Name, int Code, float Seconds)> _route = new();
        private float _tap = .45f, _skipAt = -1;
        private string? _shots;
        private readonly HashSet<string> _shotTaken = new();
        private int _shotsWanted, _shotsWritten, _shotsDone; // the pictures asked for, on disk, and settled either way
        private double _opened = -1; // when the movie's view opened (for <see cref="FillPool"/>'s line)
        private int _poolHeld; // the thread pool's workers <see cref="FillPool"/> has busy, for the line each second
        private string _cardFault = ""; // what is wrong with the still card (<see cref="CheckCard"/>): the check fails on it
        private bool _fromTalk, _unfocused, _refocused, _talkAll;
        private Mouse? _mouse;
        private InputSettings.BackgroundBehavior _background;
        private bool _backgroundSet, _finished;
        private int _heldKey = -1;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (GameSettings.Flag("selftest-movie-close")) new GameObject("Movie close check").AddComponent<MovieCloseTest>();
        }

        /// <summary>Lane B347: what failed about the movie's stock asks ("" when fine). Zero asks means the ask gate
        /// stayed shut, not that a slow read was interrupted.</summary>
        internal static string StockAskFault(string name, bool slowImport, bool reloaded, int asks, int stops)
        {
            if ((reloaded || slowImport) && asks == 0)
                return reloaded
                    ? $"{name}: the view never asked for the stock file after the earlier movie closed mid-read (asks 0, stops {stops}): the ask gate stayed shut"
                    : $"{name}: the view never asked for the stock file (asks 0, stops {stops}): the ask gate stayed shut";
            if (slowImport && (asks != 1 || stops != 0))
                return $"{name}: the stock file's read was slow, and the view asked for the file {asks} time(s) and ended {stops} read(s): a read that keeps bringing bytes is left alone";
            return "";
        }

        /// <summary><c>--movie-walk</c>'s steps: a direction (<c>u</c>, <c>r</c>, <c>d</c>, <c>l</c>) and seconds, apart
        /// by commas (<c>u2.5,r1.5,u8</c>); seconds alone (<c>3</c>) mean up. An empty or malformed step ends the route
        /// there, said in <paramref name="why"/>.</summary>
        internal static List<(string Name, int Code, float Seconds)> ParseRoute(string? text, out string why)
        {
            why = "";
            var route = new List<(string, int, float)>();
            foreach (string step in (text ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries))
            {
                string s = step.Trim().ToLowerInvariant();
                int d = Array.FindIndex(StepNames, n => s.StartsWith(n, StringComparison.Ordinal));
                string number = d < 0 ? s : s.Substring(1);
                if (d < 0 && number.Length == s.Length && s.Length > 0) d = 0; // "3" is "u3"
                if (!float.TryParse(number, NumberStyles.Float, CultureInfo.InvariantCulture, out float seconds) || seconds <= 0 || seconds > 120)
                {
                    why = $"route step '{step}' is not u, r, d or l with seconds";
                    break;
                }
                route.Add((StepNames[d], StepCodes[d], seconds));
            }
            return route;
        }

        private void Start() => StartCoroutine(Run());

        private static void Say(string what) => Debug.Log($"ffx selftest movie-close: {what}");

        private static bool HasControl(GameHost host) =>
            host.View is { Current: { World: { PlayerControl: true } } };

        private static string Where(GameHost host) =>
            host.View.Current is { } s ? $"{s.World.Level} (map {s.World.Map:x}, story {s.World.Story}, event {s.World.Event})" : "?";

        /// <summary>The leader's place in field space and its facing, from the snapshot the views draw (the report's).</summary>
        private static string At(GameHost host)
        {
            var actors = host.View.Actors();
            for (int i = 0; i < actors.Count; i++)
            {
                if (actors[i].Actor.Player != true) continue;
                var p = GameStateView.FieldPoint(actors[i].Root.Origin);
                return FormattableString.Invariant($"({p.x:F1}, {p.z:F1}) facing {actors[i].Actor.Yaw * Mathf.Rad2Deg:F0}°");
            }
            return "(no leader)";
        }

        /// <summary>The drawn actors and their places in field space, the leader first.</summary>
        private static string Actors(GameHost host)
        {
            var actors = host.View.Actors();
            var text = new System.Text.StringBuilder();
            for (int pass = 0; pass < 2; pass++)
                for (int i = 0; i < actors.Count; i++)
                {
                    bool leader = actors[i].Actor.Player == true;
                    if (leader != (pass == 0)) continue;
                    var p = GameStateView.FieldPoint(actors[i].Root.Origin);
                    text.Append(FormattableString.Invariant($"{actors[i].Actor.Model} ({p.x:F0}, {p.z:F0}){(leader ? " facing " + (actors[i].Actor.Yaw * Mathf.Rad2Deg).ToString("F0", CultureInfo.InvariantCulture) + "°" : "")}; "));
                }
            return text.ToString();
        }

        private IEnumerator Run()
        {
            _route.AddRange(ParseRoute(GameSettings.Arg("movie-walk"), out string why));
            if (why.Length > 0) { Finish(false, why); yield break; }
            _tap = GameSettings.Float("movie-tap", .45f);
            _skipAt = GameSettings.Arg("movie-skip") != null ? GameSettings.Float("movie-skip", 1f) : -1f;
            // the check's faults (docs/dev-tools.md): the stock file's read lost (held S seconds) or slow (S), a decoder that
            // gives no first frame for S or no frame any more from S, a game that refuses to end the movie, the thread pool
            // filled, and the stock file asked for on that pool. One that keeps the picture away for good (`ends`) must end
            // the movie by the limit, counted from where its fault began (`limitFrom`); every other must be survived, with its
            // still and the picture it lets come
            double heldImport = GameSettings.Arg("movie-import-delay") != null ? GameSettings.Float("movie-import-delay", 0) : 0;
            double heldFrame = GameSettings.Arg("movie-hold-first-frame") != null ? GameSettings.Float("movie-hold-first-frame", 0) : 0;
            double slowImport = GameSettings.Arg("movie-slow-import") != null ? GameSettings.Float("movie-slow-import", 0) : 0;
            var stallAt = MovieView.ParseSpan(GameSettings.Arg("movie-stall-frame"));
            bool refuseEnd = GameSettings.Flag("movie-refuse-end"), onPool = GameSettings.Flag("movie-import-on-pool");
            float fillPool = GameSettings.Arg("movie-fill-pool") != null ? GameSettings.Float("movie-fill-pool", 30) : 0;
            _shots = GameSettings.Arg("movie-shots");
            bool lost = heldImport >= MovieView.ImportLimit, stallDead = stallAt.From > 0 && stallAt.Until <= 0;
            bool stallBack = stallAt.From > 0 && !stallDead, onPoolLost = onPool && fillPool > 0;
            bool ends = lost || stallDead || onPoolLost || heldFrame >= MovieView.NoPictureLimit;
            double limitFrom = stallDead ? stallAt.From : 0;
            string faultName = lost ? $"the stock file's read was lost ({heldImport:F0} s of nothing)"
                : stallDead ? $"the decoder gave no frame from {stallAt.From:F0} s on"
                : onPoolLost ? "the stock file was asked for on the filled thread pool"
                : $"the decoder gave no first frame for {heldFrame:F0} s";
            // a fault that may keep the picture away a while is planted (the pool filled alone is none of those: as in a run
            // without any, the picture must come and no still may show)
            bool planted = heldImport > 0 || slowImport > 0 || heldFrame > 0 || stallAt.From > 0 || onPoolLost;
            // a picture must come in every run but those that keep it away for good
            bool pictureDue = !ends;
            string survivedName = slowImport > 0 ? $"the stock file's read was slow ({slowImport:F0} s)"
                : stallBack ? $"the decoder gave no frame from {stallAt.From:F0} s to {stallAt.Until:F0} s"
                : refuseEnd ? "the game did not end the movie when asked" : "";
            float unfocus = GameSettings.Float("movie-unfocus", 0);
            float quitAfter = GameSettings.Arg("movie-quit-after-picture") != null ? GameSettings.Float("movie-quit-after-picture", .1f) : -1;
            // ... and through the game's pause menu, as a player quits: the menu opened S seconds before its Quit row is confirmed
            float quitMenu = GameSettings.Arg("movie-quit-menu") != null ? GameSettings.Float("movie-quit-menu", 1.5f) : -1;
            // lane B229: the file the run script waits for, then closes the window or signals the player; and the slow-seek stand-in
            float readyAfter = GameSettings.Arg("movie-quit-ready") != null ? GameSettings.Float("movie-quit-ready", .1f) : -1;
            int burn = GameSettings.Int("movie-burn-cpu", 0);
            _fromTalk = GameSettings.Arg("movie-unfocus-at") == "talk";
            float unfocusAt = _fromTalk ? 3f : GameSettings.Float("movie-unfocus-at", 3f);
            _refocused = unfocus <= 0;
            _talkAll = GameSettings.Flag("movie-talk-all");
            double deadline = Time.realtimeSinceStartupAsDouble + GameSettings.Int("selftest-timeout", 240);

            GameHost? host;
            while (true)
            {
                host = GameHost.Instance;
                if (host is { Started: true, Game: { IsRunning: true }, View: { Current: { } s0 } } && s0.World.Level.Length > 0
                    && !s0.World.Level.Contains("/titl/") && !s0.World.MapChange && !s0.World.SceneLoading) break;
                if (Time.realtimeSinceStartupAsDouble > deadline) { Finish(false, "the save's room never came"); yield break; }
                if (_stall.Check(Time.realtimeSinceStartupAsDouble, "movie-close boot", 0, SelfTestProgress.BootStallSeconds, "the save's room"))
                { Finish(false, _stall.Message); yield break; }
                yield return null;
            }

            // lane B226's experiment: from now (the save's room is up, its movie not open yet) the thread pool is filled for
            // fillPool seconds, or until the check ends
            double fillBegan = fillPool > 0 ? Time.realtimeSinceStartupAsDouble : -1;
            if (fillPool > 0) StartCoroutine(FillPool(fillPool, fillBegan));

            if (_route.Count > 0)
            {
                // a load's hold (the game keeps the control while the room comes up) ends first
                double began = Time.realtimeSinceStartupAsDouble;
                double until = began + 30;
                while (!HasControl(host) && MovieView.Instance is not { IsActive: true } && Time.realtimeSinceStartupAsDouble < until) yield return null;
                Say($"{(HasControl(host) ? "the control" : "no control")} {Time.realtimeSinceStartupAsDouble - began:F1} s in at {Where(host)}, speed {host.Game?.Speed:G}× (running {host.Game?.RunningSpeed:G}×); walking {GameSettings.Arg("movie-walk")}");
                Say($"actors: {Actors(host)}");
                if (_talkAll) yield return TalkToAll(host, deadline);
                else
                for (int walk = 1; walk <= GameSettings.Int("movie-walks", 12) && MovieView.Instance is not { IsActive: true }; walk++)
                {
                    if (HasControl(host)) yield return Walk(host, walk);
                    if (MovieView.Instance is { IsActive: true }) break;
                    if (_fromTalk && !_unfocused) TakeFocus(host, ref unfocus, "the talking");
                    yield return Talk(host, deadline);
                    if (_finished) yield break;
                }
            }
            // no route: the save's own scene opens the movie (a developer save's, a few frames after its room), with the
            // focus already away when asked for (lane B223: the census of other movies)
            if (_fromTalk && !_unfocused) TakeFocus(host!, ref unfocus, "before the movie");
            // lane B347: --movie-reload-at=S loads the run's developer save again S seconds after its movie opened, while
            // that movie's stock file is still being read (the owner's quick load over SIN_us at 0.5 s). The view closes over
            // the read; the save's movie opens again, and the check below then requires its picture: before the lane the
            // gate stayed shut and the second movie's file was never asked for (its card, then the end at 10 s)
            bool reloaded = GameSettings.Arg("movie-reload-at") != null;
            if (reloaded)
            {
                float reloadAt = GameSettings.Float("movie-reload-at", .5f);
                double firstBy = Time.realtimeSinceStartupAsDouble + 60;
                while (MovieView.Instance is not { IsActive: true } && Time.realtimeSinceStartupAsDouble < firstBy) yield return null;
                if (MovieView.Instance is not { IsActive: true } first) { Finish(false, "no movie opened before the reload"); yield break; }
                string firstName = first.MovieName;
                double firstOpened = Time.realtimeSinceStartupAsDouble;
                while (Time.realtimeSinceStartupAsDouble - firstOpened < reloadAt && first.IsActive) yield return null;
                if (!first.IsActive || first.StockRunningFor <= 0)
                {
                    Finish(false, $"{firstName}: its stock file was no longer being read {reloadAt:0.##} s in (active {first.IsActive}; {first.Stages()}): the reload must come while it is (a longer --movie-slow-import)");
                    yield break;
                }
                int save = GameSettings.Int("devsave", 22);
                Say($"{firstName}: its stock file being read ({first.Stages()}); loading developer save {save} over it, {Time.realtimeSinceStartupAsDouble - firstOpened:F2} s after the open");
                if (UI.Ui.Instance == null || host?.Game is not { } reloadGame || !UI.Ui.Instance.LoadDevSave(reloadGame, save))
                { Finish(false, $"{firstName}: the load of developer save {save} was refused"); yield break; }
                double closeBy = Time.realtimeSinceStartupAsDouble + 20;
                while (first.IsActive && Time.realtimeSinceStartupAsDouble < closeBy) yield return null;
                if (first.IsActive) { Finish(false, $"{firstName}: the view still stood 20 s after the load was asked for"); yield break; }
                Say($"{firstName}: the view closed for the load (the stock file asked for {MovieView.LastStockAsks} time(s)); waiting for the save's movie again");
            }
            double opensBy = Time.realtimeSinceStartupAsDouble + 60;
            while (MovieView.Instance is not { IsActive: true } && Time.realtimeSinceStartupAsDouble < opensBy) yield return null;
            if (MovieView.Instance is not { IsActive: true } view0) { Finish(false, "no movie opened"); yield break; }

            var view = view0;
            string name = view.MovieName;
            uint player = 0, seq = 0; // the game's movie once it names it (below)
            Say($"{name} opened at {Where(host)}");
            if (_skipAt >= 0)
            {
                // the button takes a pointer whatever the window system says of the focus (lane B60's click)
                _background = InputSystem.settings.backgroundBehavior;
                _backgroundSet = true;
                InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            }
            double opened = Time.realtimeSinceStartupAsDouble, goneAt = -1, nextLog = 0, clickedAt = -1;
            bool skipped = _skipAt < 0, cardSeen = false, pictureSeen = false;
            double stillWent = -1; // when the still gave way to the picture (-1: it has not yet)
            double quitAsked = -1; // when the player was asked to quit after the picture (--movie-quit-after-picture)
            double readyAsked = -1; // when the file for the run script was asked for (--movie-quit-ready, lane B229)
            bool burning = false; // the cpu burn began with the picture (--movie-burn-cpu)
            bool cardChecked = false; // the still card's reading asked for (once)
            _opened = opened;
            while (true)
            {
                double now = Time.realtimeSinceStartupAsDouble;
                if (host?.Game is not { IsRunning: true } game) { Finish(false, "the game stopped"); yield break; }
                if (unfocus > 0 && !_unfocused && now - opened > unfocusAt) TakeFocus(host, ref unfocus, $"{unfocusAt:0.#} s into the movie");
                if (_unfocused && !_refocused && now - opened > unfocusAt + unfocus)
                {
                    _refocused = true;
                    host!.ForceFocusForTest(true);
                    Say($"focus back at +{now - opened:F1} s");
                }
                var state = game.MovieState();
                if (_stall.Check(now, $"movie-close {name}", state.frame, Math.Max(30, unfocus + 10), "the movie and its view to finish"))
                { Finish(false, _stall.Message); yield break; }
                bool gameMovie = state.playing && !state.ended && state.player != 0;
                if (player == 0 && state.player != 0) { player = state.player; seq = state.seq; }
                var button = SkipFmvButton.Instance;
                if (now >= nextLog)
                {
                    nextLog = now + 1;
                    string pool = fillPool > 0 ? $"{Volatile.Read(ref _poolHeld)} pool workers held by the fill; " : "";
                    Say($"+{now - opened:F1} s: view active {view.IsActive} shown {view.PictureVisible} still {view.Still} asks {view.StockAsks} stops {view.StockStops} stalls {view.Stalls}; decoder prepared {view.DecoderPrepared} frame {view.DecoderFrame} playing {view.DecoderPlaying}; {view.Stages()}; {pool}" +
                        $"the game's movie player {state.player:x} open {state.seq} playing {state.playing} ended {state.ended} frame {state.frame}; " +
                        $"Skip FMV {(button is null ? "none" : SkipFmvButton.Enabled ? button.IsVisible ? "visible" : "hidden" : "off")}; focused {host.Focused}; seek in flight {view.SeekInFlightNow}; " +
                        $"speed {game.RunningSpeed:G}× (asked {game.Speed:G}×) paused {state.paused} held {game.IsPaused}; heard {view.HeardForTest:F2} s at ×{view.HeardRateForTest:G}, picture target {view.TargetTime:F2} s; " +
                        $"update {host.View.Current?.Update} {host.View.Current?.World.Level}; frame {Time.frameCount}");
                }
                if (!view.IsActive)
                {
                    double after = now - opened;
                    // the game's movie went with the view: ended, skipped, stopped, or another one took its place. A view that
                    // closes over its own movie still playing leaves that movie without its picture (lane B223's review)
                    bool movieWent = !state.playing || state.ended || state.skip_applied || state.player != player || state.seq != seq;
                    // a fault that keeps the picture away for good: the view ends the movie by the limit, neither sooner (a
                    // false ending) nor much later, unless the check's own Skip FMV click ended it (it must, where the game
                    // refuses to end the movie: the view then stays with its still until the click)
                    bool byTheLimit = !ends || clickedAt >= 0
                        || (after >= limitFrom + MovieView.NoPictureLimit - .5 && after <= limitFrom + MovieView.NoPictureLimit + 4);
                    // lane B226: what the view did about its stock file, its picture and its still, and what each fault must lead to
                    string did = $"the stock file asked for {MovieView.LastStockAsks} time(s), {MovieView.LastStockStops} read(s) ended, at most {view.StockReadsMost} at once; " +
                        (MovieView.LastStillAfter >= 0 ? $"the still ({MovieView.LastStill}) from {MovieView.LastStillAfter:F1} s for {MovieView.LastStillFor:F1} s" : "no still shown") +
                        (MovieView.LastStalls > 0 ? $"; the picture stood still {MovieView.LastStalls} time(s)" : "");
                    Say($"{name}: {did}");
                    string askFault = StockAskFault(name, slowImport > 0, reloaded, MovieView.LastStockAsks, MovieView.LastStockStops);
                    if (askFault.Length > 0)
                    {
                        Finish(false, askFault);
                        yield break;
                    }
                    if (lost && MovieView.LastStockStops != 1)
                    {
                        Finish(false, $"{name}: the stock file's read was lost, and the view ended {MovieView.LastStockStops} read(s) (asked {MovieView.LastStockAsks} time(s)): one read that brings nothing for {MovieView.ImportLimit:F0} s is ended, and one more is asked for");
                        yield break;
                    }
                    if (stallAt.From > 0 && MovieView.LastStalls != 1)
                    {
                        Finish(false, $"{name}: the decoder gave no frame from {stallAt.From:F0} s on, and the view counted {MovieView.LastStalls} stall(s): the picture is watched after its first frame");
                        yield break;
                    }
                    // the still (lane B226): the card with the movie's name when none of its frames was decoded by its second
                    // second, a frame kept from its picture when the picture stood still, and none in a run without a fault
                    // on the picture's way
                    if ((MovieView.LastPictureAfter < 0 || MovieView.LastPictureAfter > 1.5 + MovieView.StillShowsAfter)
                        && MovieView.LastStill != MovieView.StillKind.Card)
                    {
                        Finish(false, $"{name}: the picture was missing past its second second (it came {MovieView.LastPictureAfter:F2} s after the open) and the still was {MovieView.LastStill}, not the card with the movie's name");
                        yield break;
                    }
                    if (stallAt.From > 0 && MovieView.LastStill != MovieView.StillKind.Frame)
                    {
                        Finish(false, $"{name}: the decoder gave no frame from {stallAt.From:F0} s on, and the still was {MovieView.LastStill}, not a frame kept from the picture");
                        yield break;
                    }
                    if (!planted && MovieView.LastStillAfter >= 0)
                    {
                        Finish(false, $"{name}: no fault was planted on the picture's way, and a still showed {MovieView.LastStillAfter:F1} s after the open ({MovieView.LastStill}): a movie whose picture comes at once shows none");
                        yield break;
                    }
                    if (pictureDue && MovieView.LastPictureAfter < 0)
                    {
                        Finish(false, $"{name}: {survivedName}, and no picture ever came ({MovieView.LastPictureAfter:F2} s)");
                        yield break;
                    }
                    if (onPoolLost && MovieView.LastStockStops != 1)
                    {
                        Finish(false, $"{name}: the stock file was asked for on the filled thread pool, and the view ended {MovieView.LastStockStops} read(s) (asked {MovieView.LastStockAsks} time(s)): a read the pool holds back brings no byte and is ended like a lost one");
                        yield break;
                    }
                    Say($"{name}: the view closed {(goneAt < 0 ? "with the game's movie still up" : $"{now - goneAt:F2} s after the game's movie went")}" +
                        $" (picture {MovieView.LastPictureAfter:F2} s after the open)");
                    if (!_refocused) { _refocused = true; host.ForceFocusForTest(true); }
                    if (skipped && button is { ClickCount: >= 1, LastClickAccepted: true })
                        Say($"{name}: Skip FMV ended it ({button.ClickCount} click(s), the last accepted)");
                    // the game must go on: a few updates after the close
                    long from = host.View.Current?.Update ?? 0;
                    double until = now + 10;
                    while (Time.realtimeSinceStartupAsDouble < until && (host.View.Current?.Update ?? 0) < from + 10)
                    {
                        if (_stall.Check(Time.realtimeSinceStartupAsDouble, "movie-close game runs on", host.View.Current?.Update ?? 0, "the game to keep updating"))
                        { Finish(false, _stall.Message); yield break; }
                        yield return null;
                    }
                    long to = host.View.Current?.Update ?? 0;
                    if (!movieWent)
                    {
                        Finish(false, $"{name}: the view closed {after:F1} s after the open while its own movie still plays in the game (player " +
                            $"{state.player:x} open {state.seq} playing {state.playing} ended {state.ended} skip applied {state.skip_applied}): it must " +
                            $"stand until its movie went");
                        yield break;
                    }
                    // the pictures asked for (--movie-shots) are the lead's evidence: they must be on disk before the verdict
                    string pictures = "";
                    if (!string.IsNullOrEmpty(_shots))
                    {
                        double untilShots = Time.realtimeSinceStartupAsDouble + 3;
                        while (_shotsDone < _shotsWanted && Time.realtimeSinceStartupAsDouble < untilShots) yield return null;
                        pictures = $"; {_shotsWritten} of {_shotsWanted} picture(s) written under {_shots}";
                    }
                    if (_shotsDone < _shotsWanted)
                    {
                        Finish(false, $"{name}: {_shotsWritten} of {_shotsWanted} picture(s) asked for were written under {_shots}");
                        yield break;
                    }
                    if (!byTheLimit)
                    {
                        Finish(false, $"{name}: {faultName}, and the view closed {after:F1} s after the open, not by the " +
                            $"{MovieView.NoPictureLimit:F0} s limit from {(limitFrom > 0 ? $"{limitFrom:F0} s in" : "the open")}: a movie that is merely slow must not be ended sooner, nor one without a picture much later");
                        yield break;
                    }
                    if (ends && refuseEnd && clickedAt < 0)
                        Say($"{name}: the game did not end the movie when the view asked; it went by itself at {after:F1} s");
                    string how = ends ? faultName : survivedName.Length > 0 ? $"{survivedName}, survived" : "no fault";
                    Finish(to >= from + 10, $"{name}: {how}: the view closed {after:F1} s after the open with its movie gone, the game running on " +
                        $"(update {from} to {to}; the picture {MovieView.LastPictureAfter:F2} s after the open{(ends ? $"; skip applied {state.skip_applied}" : "")}; {did}{pictures})");
                    yield break;
                }
                bool held = state.paused || game.IsPaused || host.View.Current?.World.Paused == true;
                if (ends && !refuseEnd && now - opened > limitFrom + MovieView.NoPictureLimit + 5)
                {
                    Finish(false, $"{name}: {faultName}, and the view stood {now - opened:F1} s after the open over it ({view.Stages()}; " +
                        $"the game's movie playing {state.playing} ended {state.ended}; failed {view.Failed})");
                    yield break;
                }
                if (!planted && gameMovie && !view.PictureVisible && view.SkipPressFrame < 0 && !state.skip_applied && !held && now - opened > PictureLimit)
                {
                    Finish(false, $"{name}: the view showed no picture for {now - opened:F1} s over the playing movie (still {view.Still}; {view.Stages()}; " +
                        $"Skip FMV {(button is null ? "none" : SkipFmvButton.Enabled ? button.IsVisible ? "visible" : "hidden" : "off")}; focused {host.Focused})");
                    yield break;
                }
                // lane B226: a movie that plays on without its picture shows a still: never black
                if (gameMovie && !view.PictureVisible && view.Still == MovieView.StillKind.None && view.SkipPressFrame < 0 && !state.skip_applied && !held
                    && now - opened > 1.5 + MovieView.StillShowsAfter && (stillWent < 0 ? now - opened : now - stillWent) > 1.5 + MovieView.StillShowsAfter)
                {
                    Finish(false, $"{name}: the view stood black for {(stillWent < 0 ? now - opened : now - stillWent):F1} s over the playing movie with no still " +
                        $"({view.Stages()}; the decoder {(view.DecoderPrepared ? "ready" : "not ready")}; focused {host.Focused})");
                    yield break;
                }
                if (view.Still != MovieView.StillKind.None)
                {
                    cardSeen = true;
                    // the card is read off the window as it stands (lane B226: its first picture was a white box with no name)
                    if (view.Still == MovieView.StillKind.Card)
                    {
                        if (!cardChecked) { cardChecked = true; StartCoroutine(CheckCard(view, name, opened)); }
                    }
                    else if (!string.IsNullOrEmpty(_shots) && _shotTaken.Add($"still-{name}-{view.Still}"))
                        StartCoroutine(Shot($"{_shots}/{name}-still-{view.Still}.png", .5f, opened));
                }
                if (_cardFault.Length > 0) { Finish(false, $"{name}: the still card is not as it must be: {_cardFault}"); yield break; }
                if (view.PictureVisible)
                {
                    if (burn > 0 && !burning)
                    {
                        burning = true;
                        StartCoroutine(Burn(burn, name));
                    }
                    if (readyAfter >= 0 && readyAsked < 0)
                    {
                        readyAsked = now - opened;
                        Say($"{name}: the picture is up: movie-quit-ready is written {readyAfter:0.##} s from now, for the run script");
                        StartCoroutine(OutsideQuit(readyAfter, name));
                    }
                    if (quitAfter >= 0 && quitAsked < 0)
                    {
                        quitAsked = now - opened;
                        Say($"{name}: the picture is up: the player is asked to quit {quitAfter:0.##} s from now");
                        StartCoroutine(quitMenu >= 0 ? QuitByMenu(quitAfter, quitMenu) : QuitNow(quitAfter));
                    }
                    if (cardSeen && stillWent < 0)
                    {
                        stillWent = now - opened;
                        Say($"{name}: the still gave way to the picture at +{stillWent:F1} s ({view.Stages()})");
                        if (!string.IsNullOrEmpty(_shots) && _shotTaken.Add($"picture-{name}")) StartCoroutine(Shot($"{_shots}/{name}-picture-after-the-still.png", .5f, opened));
                    }
                    if (!pictureSeen && now - opened > 1)
                    {
                        // a picture of the movie itself, in the runs whose picture came without a still
                        if (!cardSeen && !string.IsNullOrEmpty(_shots) && _shotTaken.Add($"picture-{name}"))
                            StartCoroutine(Shot($"{_shots}/{name}-picture.png", 0, opened));
                        pictureSeen = true;
                    }
                }
                if (!skipped && now - opened >= _skipAt)
                {
                    skipped = true;
                    yield return ClickSkip(view);
                    clickedAt = now = Time.realtimeSinceStartupAsDouble;
                }
                if (clickedAt >= 0 && now - clickedAt > SkipLimit)
                {
                    Finish(false, $"{name}: Skip FMV was clicked, and the view stood {now - clickedAt:F1} s (clicks {button?.ClickCount}, accepted {button?.LastClickAccepted}, " +
                        $"the view skipping {view.Skipping}; the game's movie playing {state.playing} ended {state.ended})");
                    yield break;
                }
                if (!gameMovie && _refocused)
                {
                    if (goneAt < 0) { goneAt = now; Say($"the game's movie went (playing {state.playing}, ended {state.ended}, player {state.player:x})"); }
                    else if (now - goneAt > CloseLimit)
                    {
                        Finish(false, $"{name}: the view stood {now - goneAt:F1} s after the game's movie went (shown {view.PictureVisible}; the game's player {state.player:x} open {state.seq} playing {state.playing} ended {state.ended})");
                        yield break;
                    }
                }
                else goneAt = -1;
                if (now > deadline) { Finish(false, $"{name}: still open at the time limit"); yield break; }
                yield return null;
            }
        }

        /// <summary>A picture of the window as it is <paramref name="after"/> seconds from now (0: this frame): the one
        /// <c>--movie-shots</c> asks for and counts (<c>Capture</c>'s <c>kept</c>), or the still card's (<see cref="CheckCard"/>),
        /// written by Unity at the end of a frame as the launcher's self-check asks for one, then waited for until
        /// its file is there and no longer growing. The check goes on meanwhile; at its end it waits for the pictures and
        /// says how many came (the verdict fails when one did not). A wait for the end of the frame itself never came
        /// back in the hidden runs, so none is used here.</summary>
        private IEnumerator Shot(string path, float after, double opened) => Capture(path, after, opened, true);

        private IEnumerator Capture(string path, float after, double opened, bool kept)
        {
            if (kept) _shotsWanted++;
            if (after > 0) yield return new WaitForSecondsRealtime(after);
            else yield return null;
            if (File.Exists(path)) File.Delete(path);
            ScreenCapture.CaptureScreenshot(path);
            double asked = Time.realtimeSinceStartupAsDouble - opened;
            long last = -1;
            double until = Time.realtimeSinceStartupAsDouble + 5;
            while (Time.realtimeSinceStartupAsDouble < until)
            {
                yield return null;
                var info = new FileInfo(path);
                long length = info.Exists ? info.Length : 0;
                if (length > 0 && length == last) break;
                last = length;
            }
            var file = new FileInfo(path);
            if (kept) _shotsDone++;
            if (file.Exists && file.Length > 0)
            {
                if (!kept) yield break;
                _shotsWritten++;
                Say($"picture {Path.GetFileName(path)}: the window {asked:F1} s after the movie's open, {file.Length / 1024} KiB");
            }
            else if (kept) Say($"picture {Path.GetFileName(path)}: the window {asked:F1} s after the movie's open was NOT written ({path})");
        }

        /// <summary><c>--movie-quit-after-picture=S</c>: <paramref name="after"/> seconds after the movie's picture first
        /// showed the player is asked to quit as the game's own Quit does (<see cref="MovieView.Quit"/>: a seek in flight
        /// lands first, then a movie that shows is closed and its decoder stopped), said so when it is still running 5 s
        /// later (lane B226: without
        /// that, where the picture came late, after a second without one, and the quit followed within 0.1 s, 6 of 7 such
        /// runs never ended). <c>--movie-quit-seek-unlanded</c> (the review of lane B226) first notes a seek as asked for
        /// that never lands (no real one is: <see cref="MovieView.SeekUnlandedForTest"/>), so the quit waits the seek's
        /// whole second and then goes the way of one that did not land: the decoder stopped with it in flight and the
        /// player quitting 0.25 s after that stop. The check shows that way's line and that the player ends; the hang
        /// itself needs a real seek in flight, which no fault makes.</summary>
        private IEnumerator QuitNow(float after)
        {
            yield return new WaitForSecondsRealtime(after);
            bool unlanded = GameSettings.Flag("movie-quit-seek-unlanded");
            bool raw = GameSettings.Arg("movie-quit-raw") != null; // with a value: the exit code it asks for

            // the stand-in is noted only once no real seek is in flight: a real one landing would report it landed
            while (unlanded && MovieView.Instance is { SeekInFlightNow: true }) yield return null;
            if (unlanded && MovieView.Instance is { } noted) noted.SeekUnlandedForTest();
            if (raw)
            {
                // lane B229: the raw way, as the self-tests that do not know of MovieView.Quit end the player
                string rawArg = GameSettings.Arg("movie-quit-raw");
                // --movie-quit-raw=fail: a failing verdict line first, then the raw quit with code 0, as a self-test
                // that failed elsewhere and then ended with a 0 would: the movie view's hook begins that quit again,
                // and the exit code then follows the verdict line (1)
                bool plantedFail = rawArg == "fail";
                int code = plantedFail ? 0 : GameSettings.Int("movie-quit-raw", 0);
                if (plantedFail)
                    Debug.LogError("ffx selftest: FAIL (selftest-movie-close: a planted failing line (--movie-quit-raw=fail), to see which exit code a raw quit over a movie ends with)");
                Say($"the player is asked to quit the raw way (Application.Quit itself, exit code {code}{(plantedFail ? ", after a planted failing line" : "")}; a seek in flight {MovieView.Instance is { SeekInFlightNow: true }})");
                Application.Quit(code);
                yield return new WaitForSecondsRealtime(5f);
                Say("the player is still running 5 s after it was asked to quit the raw way");
                yield break;
            }
            int quitCode = GameSettings.Int("movie-quit-code", 0);
            Say($"the player is asked to quit as the game's Quit does (exit code {quitCode}; {(MovieView.Instance is { IsActive: true } ? "a seek in flight lands, then its movie is closed and its decoder stopped" : "no movie shows")}{(unlanded ? "; a seek that never lands is noted as in flight (--movie-quit-seek-unlanded; no real one is)" : "")})");
            SelfTestExit.Quit(quitCode);
            yield return new WaitForSecondsRealtime(5f);
            Say("the player is still running 5 s after it was asked to quit");
        }

        /// <summary><c>--movie-quit-menu=S</c> with <c>--movie-quit-after-picture</c> (the review of lane B226: the lane's
        /// quits were the check's own call, not the menu's): the quit is made the way a player makes it, through the game's
        /// pause menu. <paramref name="after"/> seconds after the picture the check opens the Esc menu as Escape does (the
        /// game pauses, and the decoder with it), waits <paramref name="wait"/> seconds as a player does to find the row,
        /// then walks the menu's own input to "Quit to desktop" and confirms it, so the menu's own code asks the player to
        /// quit (<see cref="MovieView.Quit"/>). Each step says what it found, among it whether a seek is in flight; the last
        /// says so when the player is still running 5 s later. A walk that loses its way says so and quits directly.</summary>
        private IEnumerator QuitByMenu(float after, float wait)
        {
            yield return new WaitForSecondsRealtime(after);
            var host = GameHost.Instance;
            if (host == null || host.Game is not { IsRunning: true } game || Ui.Instance is not { } ui)
            {
                Say($"the pause menu cannot be opened here ({(host == null ? "no host" : host.Game is not { IsRunning: true } ? "the game is not running" : "no UI")}): quitting directly");
                MovieView.Quit(0);
                yield break;
            }
            string Seek() => MovieView.Instance is { SeekInFlightNow: true } ? "a seek in flight" : "no seek in flight";
            Say($"the pause menu is opened as Escape does ({Seek()}), to confirm its Quit to desktop {wait:0.##} s later");
            ui.Pause.Open(host, game, false);
            yield return new WaitForSecondsRealtime(wait);
            if (!ui.Pause.Blocking) { Say("the pause menu did not open: quitting directly"); MovieView.Quit(0); yield break; }
            // Home: one row up from its first is its last, "Quit…" (the Quit page), whatever rows are off in between
            ui.Pause.HandleOpenInput(new PauseView.MenuKeys { Up = true, AnyKey = true });
            yield return null;
            if (ui.Pause.Cursor != (int)PauseView.HomeRow.Quit)
            {
                Say($"the pause menu's walk lost its way (its cursor on row {ui.Pause.Cursor} of Home, not Quit…): quitting directly");
                MovieView.Quit(0);
                yield break;
            }
            ui.Pause.HandleOpenInput(new PauseView.MenuKeys { Confirm = true, AnyKey = true });
            yield return null;
            // lane B418: "Quit to Start Screen" sits between (greyed rows are skipped): Down until Quit to desktop
            for (int down = 0; down < 3 && ui.Pause.Cursor != PauseView.QuitDesktopRow; down++)
            {
                ui.Pause.HandleOpenInput(new PauseView.MenuKeys { Down = true, AnyKey = true });
                yield return null;
            }
            if (ui.Pause.Cursor != PauseView.QuitDesktopRow)
            {
                Say($"the pause menu's walk lost its way (its cursor on row {ui.Pause.Cursor} of the Quit page, not Quit to desktop): quitting directly");
                MovieView.Quit(0);
                yield break;
            }
            Say($"Quit to desktop is confirmed through the menu ({Seek()}; the game paused {game.IsPaused})");
            ui.Pause.HandleOpenInput(new PauseView.MenuKeys { Confirm = true, AnyKey = true });
            yield return new WaitForSecondsRealtime(5f);
            Say("the player is still running 5 s after the menu was asked to quit");
        }

        /// <summary>
        /// Lane B229: <c>--movie-quit-ready=S</c>. S seconds after the movie's picture first showed the check writes the file
        /// <c>movie-quit-ready</c> into the run's data folder and leaves the ending to the run script, which closes the
        /// window or signals the player when the file appears (no check inside the player can: the window manager's close
        /// and a signal come from outside). The check judges nothing but the time: it fails when the player is still
        /// running 5 s and the quit's bound (<see cref="MovieView.QuitBound"/>) later. The view's lines say what the ask
        /// found (<c>ffx: movies: quit asked from outside ...</c>) and which way it went (<c>ffx: movies: quitting over
        /// ...</c>). When the movie view says that ask was refused and the quit over the movie begun
        /// (<see cref="MovieView.QuitFromOutside"/>), the check passes and ends without asking a quit of its own: the
        /// one from outside ends the player. A player that hangs says neither's end, and its run ends by the timeout.
        /// </summary>
        private IEnumerator OutsideQuit(float after, string name)
        {
            yield return new WaitForSecondsRealtime(after);
            string file = Path.Combine(Paths.Data, "movie-quit-ready");
            bool seek = MovieView.Instance is { SeekInFlightNow: true };
            double wrote = Time.realtimeSinceStartupAsDouble;
            File.WriteAllText(file, FormattableString.Invariant($"{Time.realtimeSinceStartupAsDouble:F3} seek in flight {seek}\n"));
            Say($"movie-quit-ready is written into the run's data folder: the run script may close the window or signal the player now (a seek in flight {seek})");
            float wait = 5f + (float)MovieView.QuitBound;
            while (Time.realtimeSinceStartupAsDouble - wrote < wait)
            {
                if (MovieView.Instance is { QuitFromOutside: true })
                {
                    Finish(true, $"{name}: a quit asked from outside {Time.realtimeSinceStartupAsDouble - wrote:F2} s after movie-quit-ready was written " +
                        $"(a seek in flight {seek} then) was begun the safe way: the player ends with it", end: false);
                    yield break;
                }
                yield return null;
            }
            Say($"the player is still running {wait:F0} s after movie-quit-ready was written");
            Finish(false, $"{name}: the player was still running {wait:F0} s after the run script was told it may end it from outside (a window close or a signal)");
        }

        /// <summary>
        /// Lane B229: <c>--movie-burn-cpu=N</c>, the check's stand-in for a slow machine's seek. From the movie's first
        /// picture N threads of the player spin while the view's seek is unlanded (<see cref="MovieView.SeekUnlandedNow"/>:
        /// the one the view asks for the moment a late picture comes, 0.00 s to where the game's movie is), for at most
        /// <c>--movie-burn-seconds</c> (5). The decoder's own threads get their share of the run's cores with them, and the
        /// real seek lands late, or not within a quit's wait. Without <c>--movie-quit-after-picture</c> a run shows how
        /// late (<c>the seek landed after</c>, and the movie's close line); with it, the quit's wait is seen to follow the
        /// slow seek. The burn ends with the seek: a decoder stopped by the quit is not starved while it stops.
        /// </summary>
        private IEnumerator Burn(int threads, string name)
        {
            float seconds = GameSettings.Float("movie-burn-seconds", 5f);
            var stop = new ManualResetEventSlim(false);
            var spinners = new Thread[threads];
            for (int i = 0; i < threads; i++)
                spinners[i] = new Thread(() => { while (!stop.IsSet) { } }) { IsBackground = true, Name = "movie-close cpu burn" };
            foreach (var t in spinners) t.Start();
            // the view asks for its seek the moment the late picture comes; the picture's frame may come first
            double began = Time.realtimeSinceStartupAsDouble;
            while (Time.realtimeSinceStartupAsDouble - began < 1 && !_finished && MovieView.Instance is not { SeekUnlandedNow: true }) yield return null;
            double from = Time.realtimeSinceStartupAsDouble;
            Say($"{name}: the cpu burn is on ({threads} threads, {from - began:F2} s after the picture): it spins while a seek of the view's is unlanded, at most {seconds:0.#} s");
            while (Time.realtimeSinceStartupAsDouble - from < seconds && !_finished && MovieView.Instance is { SeekUnlandedNow: true }) yield return null;
            stop.Set();
            foreach (var t in spinners) t.Join();
            Say($"{name}: the cpu burn ended after {Time.realtimeSinceStartupAsDouble - from:F2} s (the view: {(MovieView.Instance is { } v ? $"a seek in flight {v.SeekInFlightNow}, unlanded {v.SeekUnlandedNow}" : "gone")})");
        }

        /// <summary>Lane B226: the still card as it stands on the window, read half a second after it came, off the picture
        /// <c>--movie-shots</c> asks for (<c>NAME-still-Card.png</c>) or one of the temporary folder that is not kept. The
        /// card's name must not be empty, and over the card's own box the picture must be dark and carry writing
        /// (<see cref="MovieView.CardPicture"/>). The lane's first card was white with white writing (its byte colours had
        /// gone into the float colour constructor), and nothing measured it. Lane B235: a picture that is black all over
        /// is always judged a fault, including while <c>--movie-fill-pool</c> fills the pool. What is wrong goes to
        /// <see cref="_cardFault"/>, which the check fails on.</summary>
        private IEnumerator CheckCard(MovieView view, string name, double opened)
        {
            bool kept = !string.IsNullOrEmpty(_shots);
            string file = kept ? $"{_shots}/{name}-still-Card.png" : Path.Combine(Application.temporaryCachePath, "movie-still-card.png");
            yield return Capture(file, .5f, opened, kept);
            if (_finished) yield break;
            if (view.Still != MovieView.StillKind.Card) { Say("the card gave way before its picture was taken: not judged"); yield break; }
            Rect box = view.CardBox;
            string text = view.CardName, fault = "";
            var picture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            try
            {
                if (!File.Exists(file)) fault = $"its picture {Path.GetFileName(file)} was not written";
                else if (!picture.LoadImage(File.ReadAllBytes(file))) fault = $"its picture {Path.GetFileName(file)} could not be read back";
                else
                {
                    // the picture has the window's pixels, the box the panel's
                    int wide = Mathf.Max(1, Screen.width), high = Mathf.Max(1, Screen.height);
                    var onPicture = new Rect(box.x * picture.width / wide, box.y * picture.height / high, box.width * picture.width / wide, box.height * picture.height / high);
                    var reading = MovieView.CardPicture.Read(picture.GetPixels32(), picture.width, picture.height, onPicture);
                    Say($"the card '{text}': its box {box.width:F0} x {box.height:F0} px at ({box.x:F0}, {box.y:F0}) of {wide} x {high}; mean grey {reading.Mean:F0}, its own grey {reading.Own:F0}, {reading.Ink} px of writing" +
                        (reading.Black ? "; the picture is black all over" : ""));
                    fault = MovieView.CardPicture.Fault(text, reading);
                }
            }
            catch (System.Exception e) { fault = $"its picture {Path.GetFileName(file)} could not be read ({e.GetType().Name})"; }
            finally { Destroy(picture); }
            _cardFault = fault;
        }

        /// <summary><c>--movie-fill-pool=S</c> (lane B226's experiment): from <paramref name="began"/> for S seconds (or until
        /// the check ends) the thread pool is kept busy the way other blocking work keeps it: blocking tasks are queued until
        /// <see cref="FillBusy"/> run at once, more than the pool has threads (each worker it has, and each it adds while it
        /// is filled, takes one and stands on it), and <see cref="FillBacklog"/> more wait in its queue, so anything asked of
        /// the pool then waits until the check lets them go. The pool's own count of free workers does not size it: that is
        /// the most it may have less its busy threads, some 1550 with the fill on, where it had some 50 (the first fill
        /// queued a task for each of them, a million and a half in 20 s).</summary>
        private IEnumerator FillPool(float seconds, double began)
        {
            // never disposed: a task that begins after this ended stands on the event until it is set, and a disposed one throws
            var go = new ManualResetEventSlim(false);
            int queued = 0, begunCount = 0, endedCount = 0, mostRunning = 0, mostWaiting = 0;
            bool filling = true;
            var filler = new Thread(() =>
            {
                while (filling)
                {
                    int waiting = Volatile.Read(ref queued) - Volatile.Read(ref begunCount);
                    int running = Volatile.Read(ref begunCount) - Volatile.Read(ref endedCount);
                    mostWaiting = Math.Max(mostWaiting, waiting);
                    mostRunning = Math.Max(mostRunning, running);
                    Volatile.Write(ref _poolHeld, running);
                    for (int i = waiting; i < FillBusy + FillBacklog; i++)
                    {
                        Interlocked.Increment(ref queued);
                        System.Threading.Tasks.Task.Run(() => { Interlocked.Increment(ref begunCount); go.Wait(); Interlocked.Increment(ref endedCount); });
                    }
                    Thread.Sleep(20);
                }
            }) { IsBackground = true, Name = "movie-close pool fill" };
            filler.Start();
            double now = began;
            while ((now = Time.realtimeSinceStartupAsDouble) < began + seconds && !_finished) yield return null;
            filling = false;
            filler.Join();
            go.Set();
            Volatile.Write(ref _poolHeld, 0);
            string when = _opened < 0 ? "before the movie opened" : $"{_opened - began:F2} s before the movie's open";
            Say($"the thread pool was filled for {now - began:F1} s, begun {when} and let go {(_opened < 0 ? "before it opened" : $"{now - _opened:F1} s after it")}: " +
                $"at most {mostRunning} of the pool's workers busy with it, at most {mostWaiting} of its tasks waiting at once");
            // and a picture once the pool is free again, to set beside the one taken while it was filled
            if (!_finished && !string.IsNullOrEmpty(_shots) && _shotTaken.Add("after-the-fill"))
                StartCoroutine(Shot($"{_shots}/after-the-fill.png", 2f, _opened));
        }

        /// <summary><see cref="FillPool"/>: the blocking tasks it keeps running at once (more than the pool has threads).</summary>
        private const int FillBusy = 64;

        /// <summary><see cref="FillPool"/>: the blocking tasks kept waiting in the pool's queue on top of those.</summary>
        private const int FillBacklog = 40;

        private void TakeFocus(GameHost host, ref float unfocus, string when)
        {
            _unfocused = true;
            host.ForceFocusForTest(false);
            Say($"focus taken for {unfocus:0.#} s ({when})");
        }

        /// <summary>Walks the route, each step while the player has the control, until the game takes it.</summary>
        private IEnumerator Walk(GameHost host, int walk)
        {
            var game = host.Game!;
            double began = Time.realtimeSinceStartupAsDouble;
            Say($"walk {walk} from {Where(host)}, {At(host)}");
            for (int d = 0; d < _route.Count && HasControl(host); d++)
            {
                (string name, int code, float seconds) = _route[d];
                _heldKey = code;
                game.ScanInput(code, true);
                double until = Time.realtimeSinceStartupAsDouble + seconds;
                while (Time.realtimeSinceStartupAsDouble < until && HasControl(host))
                {
                    long update = host.View.Current?.Update ?? 0;
                    if (_stall.Check(Time.realtimeSinceStartupAsDouble, $"movie-close walk {walk} {name}", update, 5, "the walk to go on"))
                    { Release(); Finish(false, _stall.Message); yield break; }
                    yield return null;
                }
                Release();
                if (!HasControl(host)) break;
                Say($"walk {walk} step {name} {seconds:0.#} s: still the control, at {At(host)}, event frame {host.View.Current?.World.EventFrame}");
            }
            var s = host.View.Current;
            if (!HasControl(host)) Say($"walk {walk}: {Time.realtimeSinceStartupAsDouble - began:F1} s, the game took the control (event {s?.World.Event} frame {s?.World.EventFrame}, at {At(host)})");
            else Say($"walk {walk}: {Time.realtimeSinceStartupAsDouble - began:F1} s, the route's end, still the control (event {s?.World.Event} frame {s?.World.EventFrame}, at {At(host)})");
        }

        /// <summary>Taps Confirm through the scene's talking until the movie's view opens; ends when the player gets the
        /// control back (the caller walks again).</summary>
        private IEnumerator Talk(GameHost host, double deadline)
        {
            int talks = 0;
            while (true)
            {
                yield return TalkOnce(host, deadline, ++talks);
                if (_finished || MovieView.Instance is { IsActive: true }) yield break;
                // the control came back: the character may have more to say, so tap on where the player stands
                double until = Time.realtimeSinceStartupAsDouble + GameSettings.Float("movie-stand", 4), lastTap = Time.realtimeSinceStartupAsDouble;
                while (Time.realtimeSinceStartupAsDouble < until && HasControl(host) && MovieView.Instance is not { IsActive: true })
                {
                    double now = Time.realtimeSinceStartupAsDouble;
                    if (now > deadline) { Finish(false, "no movie opened"); yield break; }
                    if (_tap > 0 && now - lastTap >= _tap && SelfTestInput.TapIfIdle(host, Confirm, 2)) lastTap = now;
                    yield return null;
                }
                if (HasControl(host) && MovieView.Instance is not { IsActive: true }) yield break;
            }
        }

        /// <summary>Taps Confirm through one talk (or scene) until the player gets the control back or the movie's view
        /// opens.</summary>
        private IEnumerator TalkOnce(GameHost host, double deadline, int talk)
        {
            double began = Time.realtimeSinceStartupAsDouble, lastTap = Time.realtimeSinceStartupAsDouble, nextLog = 0;
            while (MovieView.Instance is not { IsActive: true })
            {
                double now = Time.realtimeSinceStartupAsDouble;
                if (now > deadline) { Finish(false, "no movie opened"); yield break; }
                var s = host.View.Current;
                if (s == null || s.World.PlayerControl)
                {
                    Say($"talk {talk}: the scene gave the control back {now - began:F1} s in at {Where(host)}, event frame {s?.World.EventFrame}");
                    yield break;
                }
                if (_tap > 0 && now - lastTap >= _tap && SelfTestInput.TapIfIdle(host, Confirm, 2)) lastTap = now;
                if (_stall.Check(now, "movie-close talk", s.World.EventFrame, 30, "the talking to go on"))
                { Finish(false, _stall.Message); yield break; }
                if (now >= nextLog)
                {
                    nextLog = now + 10;
                    Say($"talking {now - began:F0} s: {Where(host)}, event frame {s.World.EventFrame}, update {s.Update}, at {At(host)}");
                }
                yield return null;
            }
            Say($"the movie opened {Time.realtimeSinceStartupAsDouble - began:F1} s into talk {talk}");
        }

        /// <summary>Where the four keys walk to on the screen: up, right, down, left.</summary>
        private static readonly Vector2[] KeyDirections = { new(0, 1), new(1, 0), new(0, -1), new(-1, 0) };

        /// <summary>Field units from a character within which Confirm talks to it.</summary>
        private const float TalkRange = 16;

        /// <summary>The characters drawn other than the leader, the nearest first.</summary>
        private static List<(string Model, Vector2 Place)> Characters(GameHost host, out Vector2 me, out bool found)
        {
            var list = new List<(string, Vector2)>();
            var actors = host.View.Actors();
            me = Vector2.zero;
            found = false;
            for (int i = 0; i < actors.Count; i++)
            {
                var p = GameStateView.FieldPoint(actors[i].Root.Origin);
                if (actors[i].Actor.Player == true) { me = new Vector2(p.x, p.z); found = true; }
                else list.Add((actors[i].Actor.Model, new Vector2(p.x, p.z)));
            }
            Vector2 at = me;
            list.Sort((a, b) => (a.Item2 - at).sqrMagnitude.CompareTo((b.Item2 - at).sqrMagnitude));
            return list;
        }

        /// <summary>Taps Confirm where the player stands for up to <paramref name="seconds"/>, until the game takes the
        /// control or the movie's view opens: whether one of the two happened.</summary>
        private IEnumerator TapStanding(GameHost host, double seconds)
        {
            double began = Time.realtimeSinceStartupAsDouble, lastTap = began;
            while (Time.realtimeSinceStartupAsDouble - began < seconds && HasControl(host) && MovieView.Instance is not { IsActive: true })
            {
                double now = Time.realtimeSinceStartupAsDouble;
                if (_tap > 0 && now - lastTap >= _tap && SelfTestInput.TapIfIdle(host, Confirm, 2)) lastTap = now;
                yield return null;
            }
        }

        /// <summary><c>--movie-talk-all</c>: walks up to each character in the room in turn (the nearest first) and taps
        /// Confirm by it, once each: a scene whose movie comes after a first talk with each of several characters (the hall
        /// of guad06 takes five) is walked through them. Every character is tried again in a second round.</summary>
        private IEnumerator TalkToAll(GameHost host, double deadline)
        {
            int talks = 0;
            for (int round = 1; round <= 2 && MovieView.Instance is not { IsActive: true }; round++)
            {
                var characters = Characters(host, out Vector2 me, out bool found);
                Say($"round {round}: {characters.Count} character(s) to talk to" + (found ? $" from ({me.x:F0}, {me.y:F0})" : ""));
                foreach (var (model, place) in characters)
                {
                    if (MovieView.Instance is { IsActive: true }) yield break;
                    if (Time.realtimeSinceStartupAsDouble > deadline) { Finish(false, "no movie opened"); yield break; }
                    if (!HasControl(host)) { yield return TalkOnce(host, deadline, ++talks); if (_finished) yield break; continue; }
                    yield return Approach(host, model, deadline);
                    if (_finished || MovieView.Instance is { IsActive: true }) yield break;
                    if (HasControl(host))
                    {
                        yield return TapStanding(host, GameSettings.Float("movie-stand", 4));
                        if (MovieView.Instance is { IsActive: true }) yield break;
                        if (!HasControl(host)) Say($"a talk began standing by {model}, at {At(host)}");
                    }
                    if (!HasControl(host)) { yield return TalkOnce(host, deadline, ++talks); if (_finished) yield break; }
                }
            }
            if (MovieView.Instance is not { IsActive: true }) Say($"no movie after {talks} talk(s) with every character twice");
        }

        /// <summary>Walks up to the character <paramref name="model"/> with Confirm tapped, choosing the key that points at
        /// it on the drawn camera's screen; stops within <see cref="TalkRange"/>, when the game takes the control, when
        /// nothing moves the player for 3.5 s, or after 12 s.</summary>
        private IEnumerator Approach(GameHost host, string model, double deadline)
        {
            var game = host.Game!;
            var camera = Camera.main;
            double began = Time.realtimeSinceStartupAsDouble, lastKey = 0, lastTap = began, movedAt = began, badUntil = 0;
            int bad = -1, held = -1;
            string how = "not found";
            var actors = host.View.Actors();
            Vector2 start = Vector2.zero;
            for (int i = 0; i < actors.Count && camera != null; i++)
            {
                if (actors[i].Actor.Player != true) continue;
                var q = GameStateView.FieldPoint(actors[i].Root.Origin);
                start = new Vector2(q.x, q.z);
                var a = camera.WorldToScreenPoint(actors[i].Root.Origin);
                for (int j = 0; j < actors.Count; j++)
                {
                    if (actors[j].Actor.Model != model) continue;
                    var b = camera.WorldToScreenPoint(actors[j].Root.Origin);
                    if (b.z > 0) Say($"{model} is {(b.x - a.x):F0} px right and {(b.y - a.y):F0} px up on the screen from ({start.x:F0}, {start.y:F0})");
                }
            }
            while (Time.realtimeSinceStartupAsDouble - began < 12 && HasControl(host) && MovieView.Instance is not { IsActive: true })
            {
                double now = Time.realtimeSinceStartupAsDouble;
                if (now > deadline) { Finish(false, "no movie opened"); yield break; }
                actors = host.View.Actors();
                int leader = -1, other = -1;
                for (int i = 0; i < actors.Count; i++)
                {
                    if (actors[i].Actor.Player == true) leader = i;
                    else if (actors[i].Actor.Model == model && other < 0) other = i;
                }
                if (leader < 0 || other < 0 || camera == null) { how = "not drawn"; break; }
                Vector3 from = actors[leader].Root.Origin, to = actors[other].Root.Origin;
                var fa = GameStateView.FieldPoint(from);
                var fb = GameStateView.FieldPoint(to);
                float distance = Vector2.Distance(new Vector2(fa.x, fa.z), new Vector2(fb.x, fb.z));
                if (distance < TalkRange) { how = $"{distance:F0} units from it"; break; }
                if (now - lastKey >= .2)
                {
                    lastKey = now;
                    Vector3 a = camera.WorldToScreenPoint(from), b = camera.WorldToScreenPoint(to);
                    Vector2 want = new Vector2(b.x - a.x, b.y - a.y);
                    int best = -1;
                    float bestDot = -2;
                    for (int k = 0; k < KeyDirections.Length; k++)
                    {
                        if (k == bad && now < badUntil) continue;
                        float dot = Vector2.Dot(want.normalized, KeyDirections[k]);
                        if (dot > bestDot) { bestDot = dot; best = k; }
                    }
                    if (best >= 0 && best != held)
                    {
                        Release();
                        held = best;
                        _heldKey = StepCodes[best];
                        game.ScanInput(_heldKey, true);
                    }
                    if (b.z < 0) { how = "behind the camera"; break; }
                }
                if (Vector2.Distance(new Vector2(fa.x, fa.z), start) > 4) { start = new Vector2(fa.x, fa.z); movedAt = now; }
                else if (now - movedAt >= .7 && held >= 0) { bad = held; badUntil = now + 1; movedAt = now; }
                if (now - began > 3.5 && now - movedAt > 3) { how = "stuck"; break; }
                if (_tap > 0 && now - lastTap >= _tap && SelfTestInput.TapIfIdle(host, Confirm, 2)) lastTap = now;
                if (_stall.Check(now, $"movie-close walk to {model}", host.View.Current?.Update ?? 0, 5, "the walk to go on"))
                { Release(); Finish(false, _stall.Message); yield break; }
                yield return null;
            }
            Release();
            if (Time.realtimeSinceStartupAsDouble - began >= 12) how = "12 s";
            var s = host.View.Current;
            Say($"walked at {model} for {Time.realtimeSinceStartupAsDouble - began:F1} s: {how}{(HasControl(host) ? "" : $"; the game took the control (event {s?.World.Event} frame {s?.World.EventFrame})")}, at {At(host)}");
        }

        /// <summary>Moves a virtual mouse, shows Skip FMV and clicks it (lane B60's click).</summary>
        private IEnumerator ClickSkip(MovieView view)
        {
            var button = SkipFmvButton.Instance;
            if (button == null || !SkipFmvButton.Enabled) { Say("Skip FMV is off in this run: not clicked"); yield break; }
            _mouse = InputSystem.AddDevice<Mouse>();
            _mouse.MakeCurrent();
            var mid = new Vector2(Screen.width * .5f, Screen.height * .5f);
            Move(mid, Vector2.zero);
            yield return Frames(2);
            Move(mid + new Vector2(36, 12), new Vector2(36, 12));
            yield return Frames(4);
            if (!button.IsVisible || button.ButtonElement is not { panel: not null } element)
            {
                Say($"Skip FMV did not show after the mouse moved (view active {view.IsActive}, shown {view.PictureVisible})");
                yield break;
            }
            var bound = element.worldBound;
            var root = element.panel.visualTree.worldBound;
            var at = new Vector2(bound.center.x * Screen.width / root.width, Screen.height - bound.center.y * Screen.height / root.height);
            for (int k = 3; k >= 0; k--)
            {
                Move(at + new Vector2(k * 10, 0), new Vector2(-10, 0));
                yield return Frames(2);
            }
            InputSystem.QueueStateEvent(_mouse, new MouseState { position = at, buttons = 1 });
            yield return Frames(5);
            InputSystem.QueueStateEvent(_mouse, new MouseState { position = at });
            yield return Frames(2);
            Say($"Skip FMV clicked at ({at.x:F0}, {at.y:F0}): clicks {button.ClickCount}, accepted {button.LastClickAccepted}, the view skipping {view.Skipping}, shown {view.PictureVisible}");
        }

        private void Move(Vector2 at, Vector2 delta) =>
            InputSystem.QueueStateEvent(_mouse!, new MouseState { position = at, delta = delta });

        private static IEnumerator Frames(int count)
        {
            for (int i = 0; i < count; i++) yield return null;
        }

        private void Release()
        {
            if (_heldKey < 0) return;
            GameHost.Instance?.Game?.ScanInput(_heldKey, false);
            _heldKey = -1;
        }

        /// <param name="why">The check's last words, in its verdict line.</param>
        /// <param name="end">Lane B229: false when a quit from outside is ending the player already (<see cref="OutsideQuit"/>):
        /// then the check says its verdict and asks no quit of its own.</param>
        private void Finish(bool pass, string why, bool end = true)
        {
            if (_finished) return;
            _finished = true;
            Release();
            if (_mouse != null) { InputSystem.RemoveDevice(_mouse); _mouse = null; }
            if (_backgroundSet) { InputSystem.settings.backgroundBehavior = _background; _backgroundSet = false; }
            string line = $"ffx selftest: {(pass ? "PASS" : "FAIL")} (selftest-movie-close: {why})";
            if (pass) Debug.Log(line); else Debug.LogError(line);
            if (end) StartCoroutine(Exit(pass));
        }

        private static IEnumerator Exit(bool pass)
        {
            yield return new WaitForSecondsRealtime(1f);
            SelfTestExit.Quit(pass ? 0 : 1);
        }
    }
}
