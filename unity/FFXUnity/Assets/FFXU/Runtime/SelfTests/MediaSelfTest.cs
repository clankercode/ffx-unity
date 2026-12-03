#nullable enable
using System;
using System.IO;
using UnityEngine;
using FFXU.Runtime.Media;

namespace FFXU.Runtime
{
    [DefaultExecutionOrder(300)]
    internal sealed class MediaSelfTest : MonoBehaviour
    {
        internal const int Sea = 0xc355;
        private bool _audio, _movie, _done;
        private double _started, _warmup, _maxMix;
        private int _moviePhase, _requestFrame;
        private long _requestUpdate;
        private long _pulled, _underruns, _dropped, _firstFrame;
        private uint _initialMap;
        private IDisposable? _registration;
        private AudioClip? _tone;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            bool audio = GameSettings.Flag("selftest-audio"), movie = GameSettings.Flag("selftest-movie");
            if (!audio && !movie) return;
            var test = new GameObject("MediaSelfTest").AddComponent<MediaSelfTest>();
            test._audio = audio;
            test._movie = movie;
            test._started = Time.realtimeSinceStartupAsDouble;
            if (!audio || GameSettings.Flag("media-battle")) return;
            test._tone = AudioClip.Create("Synthetic sea stand-in", 48000, 1, 48000, false);
            var samples = new float[48000];
            for (int i = 0; i < samples.Length; i++) samples[i] = .08f * Mathf.Sin(2 * Mathf.PI * 140 * i / 48000);
            test._tone.SetData(samples, 0);
            test._registration = AudioReplacements.Register(AudioKind.Sfx, Sea, test._tone, loop: true);
        }

        private void Update()
        {
            if (_done) return;
            double now = Time.realtimeSinceStartupAsDouble;
            int seconds = Math.Max(2, GameSettings.Int("media-seconds", 5));
            if (now - _started > (_movie ? 180 : seconds + 90)) { Finish(false, $"timed out (movie phase {_moviePhase})"); return; }
            var host = GameHost.Instance;
            var game = host?.Game;
            var world = host?.View.Current?.World;
            if (host == null || game == null || world == null) return;
            if (_audio)
            {
                bool battle = GameSettings.Flag("media-battle");
                var view = AudioReplacementView.Instance;
                if (battle && !world.Battle && world.PlayerControl && _moviePhase == 0)
                {
                    _moviePhase = 1;
                    if (!game.RequestBattle(3, 0, 0)) Finish(false, "battle request rejected");
                }
                if (battle ? !world.Battle : world.Map != 70 || view == null || !view.TryGetSfx(Sea, out _)) return;
                if (_warmup == 0)
                {
                    var s = game.State;
                    _warmup = now;
                    (_pulled, _underruns, _dropped) = (host.AudioFrames, s.AudioUnderruns, s.AudioDropped);
                }
                _maxMix = Math.Max(_maxMix, game.AudioMixLevel());
                if (now - _warmup < seconds) return;
                var state = game.State;
                AudioSettings.GetDSPBufferSize(out int frames, out int buffers);
                double dsp = 1000.0 * frames * buffers / Math.Max(1, AudioSettings.outputSampleRate);
                float volume = 0;
                bool sea = view != null && view.TryGetSfx(Sea, out volume);
                long pulled = host.AudioFrames - _pulled;
                long underruns = state.AudioUnderruns - _underruns;
                string scene = battle ? "battle" : "Besaid";
                Finish(pulled > 0 && _maxMix > 1e-4 && underruns == 0 && (battle || sea && volume > .05f),
                    FormattableString.Invariant($"{scene}, {seconds}s, {pulled} pulled frames, {underruns} underruns, {state.AudioDropped - _dropped} dropped frames, mix peak {_maxMix:F5} RMS, native mean queue {state.AudioMeanQueuedMs:F2} ms; Unity DSP capacity {dsp:F2} ms ({frames} x {buffers} @ {AudioSettings.outputSampleRate} Hz; not measured device latency)"));
                return;
            }
            var movie = MovieView.Instance;
            if (movie == null) return;
            var playback = movie.Playback;
            switch (_moviePhase)
            {
                case 0 when movie.PictureVisible && playback.frame > 2:
                    _firstFrame = playback.frame;
                    _initialMap = world.Map;
                    _moviePhase++;
                    break;
                case 1 when movie.PictureVisible && playback.frame > _firstFrame + 12:
                    var shot = GameSettings.Arg("movie-screenshot");
                    if (!string.IsNullOrEmpty(shot)) ScreenCapture.CaptureScreenshot(Path.GetFullPath(shot));
                    _moviePhase = 4;
                    break;
                case 4:
                    _moviePhase = 2;
                    if (GameSettings.Flag("movie-natural")) break;
                    if (!movie.Skip()) { Finish(false, "skip request rejected"); break; }
                    _requestFrame = Time.frameCount;
                    _requestUpdate = game.SnapshotUpdate;
                    break;
                case 2 when !movie.PictureVisible && (!playback.playing || playback.ended):
                    if (!GameSettings.Flag("movie-natural"))
                        Debug.Log($"ffx: movie selftest: native end observed after {game.SnapshotUpdate - _requestUpdate} game update(s), {Time.frameCount - _requestFrame} Unity frame(s)");
                    _moviePhase++;
                    break;
                case 3 when world.Map != _initialMap || world.PlayerControl:
                    Finish(true, $"movie advanced from frame {_firstFrame}, cleared its picture, and game continued on map {world.Map}");
                    break;
            }
        }

        private void Finish(bool pass, string note)
        {
            _done = true;
            string line = $"ffx selftest: {(pass ? "PASS" : "FAIL")} ({(_audio ? "selftest-audio" : "selftest-movie")}: {note})";
            if (pass) Debug.Log(line); else Debug.LogError(line);
            Application.Quit(pass ? 0 : 1);
        }

        private void OnDestroy()
        {
            _registration?.Dispose();
            if (_tone != null) Destroy(_tone);
        }
    }
}
