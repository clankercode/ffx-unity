// FFXU (lane B42, resume-control): a movie's view never outlives the game's movie.
#nullable enable
using System;
using System.Collections;
using FFXU.Runtime.Media;
using UnityEngine;

namespace FFXU.Runtime
{
    /// <summary>
    /// <c>--selftest-movie-close</c> (with a save that reaches a movie, e.g. <c>--loadpack=SAVE --pose-watch=S
    /// --pose-tap</c> to get through the talking): once FFXU's movie view opens, it watches the game's own movie. When the
    /// game's movie is gone (not playing, ended, or another player or open) while the view still stands, the view must
    /// close within <see cref="CloseLimit"/> seconds; it fails at once otherwise. <c>--movie-unfocus=S</c> takes the
    /// window's focus away for S seconds a few seconds into the movie (the owner's save 44: the movie went on after a
    /// long unfocused pause, at ×4). It passes when the view closed after the game's movie ended and the game ran on;
    /// fails after <c>--selftest-timeout</c> (240 s) without a movie.
    /// </summary>
    [DefaultExecutionOrder(1100)]
    internal sealed class MovieCloseTest : MonoBehaviour
    {
        private const double CloseLimit = 3;
        private readonly SelfTestProgress _stall = new("MovieClose");

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (GameSettings.Flag("selftest-movie-close")) new GameObject("Movie close check").AddComponent<MovieCloseTest>();
        }

        private void Start() => StartCoroutine(Run());

        private static void Say(string what) => Debug.Log($"ffx selftest movie-close: {what}");

        private IEnumerator Run()
        {
            double deadline = Time.realtimeSinceStartupAsDouble + GameSettings.Int("selftest-timeout", 240);
            int unfocus = GameSettings.Int("movie-unfocus", 0);
            while (MovieView.Instance is not { IsActive: true })
            {
                if (Time.realtimeSinceStartupAsDouble > deadline) { Finish(false, "no movie opened"); yield break; }
                if (_stall.Check(Time.realtimeSinceStartupAsDouble, "movie-close wait", 0, 240, "a movie to open"))
                { Finish(false, _stall.Message); yield break; }
                yield return null;
            }
            var view = MovieView.Instance!;
            string name = view.MovieName;
            uint player = view.Playback.player;
            Say($"{name} opened");
            double opened = Time.realtimeSinceStartupAsDouble, goneAt = -1, nextLog = 0;
            bool unfocused = false, refocused = unfocus <= 0;
            while (true)
            {
                double now = Time.realtimeSinceStartupAsDouble;
                var host = GameHost.Instance;
                if (host?.Game is not { IsRunning: true } game) { Finish(false, "the game stopped"); yield break; }
                if (unfocus > 0 && !unfocused && now - opened > 3) { unfocused = true; host.ForceFocusForTest(false); Say($"focus taken for {unfocus} s"); }
                if (unfocused && !refocused && now - opened > 3 + unfocus) { refocused = true; host.ForceFocusForTest(true); Say("focus back"); }
                var state = game.MovieState();
                if (_stall.Check(now, $"movie-close {name}", state.frame, Math.Max(30, unfocus + 10), "the movie and its view to finish"))
                { Finish(false, _stall.Message); yield break; }
                bool gameMovie = state.playing && !state.ended && state.player != 0;
                if (player == 0 && state.player != 0) player = state.player;
                if (now >= nextLog)
                {
                    nextLog = now + 2;
                    Say($"view active {view.IsActive} shown {view.PictureVisible}; the game's movie player {state.player:x} open {state.seq} playing {state.playing} ended {state.ended} frame {state.frame}; update {host.View.Current?.Update} map {host.View.Current?.World.Level}");
                }
                if (!view.IsActive)
                {
                    Say($"{name}: the view closed {(goneAt < 0 ? "with the game's movie still up" : $"{now - goneAt:F2} s after the game's movie went")}");
                    if (!refocused) { refocused = true; host.ForceFocusForTest(true); }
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
                    Finish(to >= from + 10, $"{name}: the view closed and the game ran on (update {from} to {to})");
                    yield break;
                }
                if (!gameMovie && refocused)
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

        private void Finish(bool pass, string why)
        {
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
