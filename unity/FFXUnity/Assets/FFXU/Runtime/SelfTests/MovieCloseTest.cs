// FFXU (lane B42, resume-control): a movie's view never outlives the game's movie;
// lane B223 (movie-black): and never stands black over one that plays.
#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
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
            // the check's faults (docs/dev-tools.md): the stock file's import held S seconds, or a decoder that gives no first
            // frame for S. One that lasts past the limit must end the movie by it; a shorter one must be survived, with the
            // picture (the watch starts the decoder again)
            bool heldImport = GameSettings.Arg("movie-import-delay") != null;
            double heldFrame = GameSettings.Arg("movie-hold-first-frame") != null ? GameSettings.Float("movie-hold-first-frame", 0) : 0;
            bool fault = heldImport || heldFrame >= MovieView.NoPictureLimit;
            string faultName = heldImport ? $"the stock file was held {GameSettings.Float("movie-import-delay", 0):F0} s"
                : $"the decoder gave no first frame for {heldFrame:F0} s";
            float unfocus = GameSettings.Float("movie-unfocus", 0);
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
            bool skipped = _skipAt < 0;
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
                    Say($"+{now - opened:F1} s: view active {view.IsActive} shown {view.PictureVisible}; decoder prepared {view.DecoderPrepared} frame {view.DecoderFrame} playing {view.DecoderPlaying}; {view.Stages()}; " +
                        $"the game's movie player {state.player:x} open {state.seq} playing {state.playing} ended {state.ended} frame {state.frame}; " +
                        $"Skip FMV {(button is null ? "none" : SkipFmvButton.Enabled ? button.IsVisible ? "visible" : "hidden" : "off")}; focused {host.Focused}; " +
                        $"speed {game.RunningSpeed:G}× (asked {game.Speed:G}×) paused {state.paused} held {game.IsPaused}; heard {view.HeardForTest:F2} s at ×{view.HeardRateForTest:G}, picture target {view.TargetTime:F2} s; " +
                        $"update {host.View.Current?.Update} {host.View.Current?.World.Level}");
                }
                if (!view.IsActive)
                {
                    double after = now - opened;
                    // the game's movie went with the view: ended, skipped, stopped, or another one took its place. A view that
                    // closes over its own movie still playing leaves that movie without its picture (lane B223's review)
                    bool movieWent = !state.playing || state.ended || state.skip_applied || state.player != player || state.seq != seq;
                    // a fault that lasts past the limit: the view ends the movie by the limit, neither sooner (a false
                    // ending) nor much later, unless the check's own Skip FMV click ended it
                    bool byTheLimit = !fault || clickedAt >= 0
                        || (after >= MovieView.NoPictureLimit - .5 && after <= MovieView.NoPictureLimit + 4);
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
                    if (!byTheLimit)
                    {
                        Finish(false, $"{name}: {faultName}, and the view closed {after:F1} s after the open, not by the " +
                            $"{MovieView.NoPictureLimit:F0} s limit: a movie that is merely slow must not be ended sooner, nor a black one much later");
                        yield break;
                    }
                    Finish(to >= from + 10, $"{name}: {(fault ? $"{faultName}, no picture came, and the view closed {after:F1} s after the open with the movie ended (skip applied {state.skip_applied})" : "the view closed and the game ran on")} (update {from} to {to}{(fault ? "" : $"; the picture {MovieView.LastPictureAfter:F2} s after the open")})");
                    yield break;
                }
                bool held = state.paused || game.IsPaused || host.View.Current?.World.Paused == true;
                if (fault && now - opened > MovieView.NoPictureLimit + 5)
                {
                    Finish(false, $"{name}: {faultName}, and the view stood {now - opened:F1} s after the open over it ({view.Stages()}; " +
                        $"the game's movie playing {state.playing} ended {state.ended}; failed {view.Failed})");
                    yield break;
                }
                if (!fault && gameMovie && !view.PictureVisible && view.SkipPressFrame < 0 && !state.skip_applied && !held && now - opened > PictureLimit)
                {
                    Finish(false, $"{name}: the view stood black for {now - opened:F1} s over the playing movie ({view.Stages()}; " +
                        $"Skip FMV {(button is null ? "none" : SkipFmvButton.Enabled ? button.IsVisible ? "visible" : "hidden" : "off")}; focused {host.Focused})");
                    yield break;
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
                    if (_tap > 0 && now - lastTap >= _tap) { lastTap = now; host.TapUpdates(Confirm, 2); }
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
                if (_tap > 0 && now - lastTap >= _tap) { lastTap = now; host.TapUpdates(Confirm, 2); }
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
                if (_tap > 0 && now - lastTap >= _tap) { lastTap = now; host.TapUpdates(Confirm, 2); }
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
                if (_tap > 0 && now - lastTap >= _tap) { lastTap = now; host.TapUpdates(Confirm, 2); }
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

        private void Finish(bool pass, string why)
        {
            if (_finished) return;
            _finished = true;
            Release();
            if (_mouse != null) { InputSystem.RemoveDevice(_mouse); _mouse = null; }
            if (_backgroundSet) { InputSystem.settings.backgroundBehavior = _background; _backgroundSet = false; }
            string line = $"ffx selftest: {(pass ? "PASS" : "FAIL")} (selftest-movie-close: {why})";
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
