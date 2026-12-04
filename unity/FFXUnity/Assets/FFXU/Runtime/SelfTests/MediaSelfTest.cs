#nullable enable
using System;
using System.IO;
using System.Text;
using System.Threading;
using UnityEngine;
using FFXU.Runtime.Media;

namespace FFXU.Runtime
{
    [DefaultExecutionOrder(300)]
    internal sealed class MediaSelfTest : MonoBehaviour
    {
        internal const int Sea = 0xc355;
        /// <summary>Unity frames traced after a skip press.</summary>
        private const int TraceFrames = 10;
        /// <summary>Seconds a natural end may take to reach the next map (healthy runs: well under a minute).</summary>
        private const double NaturalEndWait = 120;
        private const string StallIssue = "docs/lanes/known-issues/movie-natural-end-voice-stall.md";
        private bool _audio, _movie, _natural, _done;
        private double _started, _warmup, _maxMix, _skipAt, _endedAt;
        private double _pictureAt;
        private long _videoFrame = -1, _maxPictureStep, _firstVideoFrame, _startNativeFrame, _lastNativeFrame;
        private double _heldSeconds, _clipLength, _lastPictureAt;
        private int _largePictureSteps, _excusedPictureSteps;
        /// <summary>The longest wall time the decoder's frame stood still while the game's movie went on (not paused, the
        /// native frame advancing): a hold because the picture ran ahead, or a seek in flight.</summary>
        private double _stillSince = -1, _longestStill, _longestStillAt;
        private long _stillNativeFrom;
        private long _maxUnexplainedStep;
        private bool _speedCheck, _liveSpeed;
        private double _nextSpeed, _pauseAt;
        private bool _pauseCheck;
        private int _pausePhase;
        private long _pausedFrame;
        private string _misuse = "";
        /// <summary>Native movie seconds at which the catch-up check registers the stock movie as its own replacement
        /// (the decoder starts again at frame 0), and at which it removes it again (back to the stock decode).</summary>
        private const double CatchUpAppear = 5, CatchUpGo = 12;
        /// <summary>Most a restarted picture may take, from its first frame back, to come within
        /// <see cref="CatchUpNear"/> of the game's movie time.</summary>
        private const double CatchUpLimit = 1, CatchUpNear = .25;
        private bool _catchUp, _catchCleared;
        private int _catchPhase, _catchSeeks;
        private double _catchAt, _catchMovieTime, _catchBackAt, _catchBackLead, _catchWorstSettle, _catchTraceAt;
        /// <summary>The longest wall time the picture stood still after it came back while the game's movie went on (a seek
        /// in flight, or a hold after aiming ahead), over the whole catch-up check.</summary>
        private double _catchStillSince = -1, _catchLongestStill;
        private long _catchStillFrame = -1, _catchStillNative;
        private string _catchWhat = "";
        private System.Threading.Tasks.Task<string>? _catchImport;
        private IDisposable? _catchRegistration;
        private readonly StringBuilder _catchReport = new();
        private UnityEngine.InputSystem.Keyboard? _movieKeys;
        private int _moviePhase, _requestFrame, _traced;
        private long _requestUpdate;
        private long _pulled, _underruns, _dropped, _firstFrame;
        private uint _initialMap, _skippedSeq;
        private float _readPeakAfter, _readPeakBefore;
        private string _skippedName = "", _secondMovie = "";
        private readonly StringBuilder _trace = new();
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
            test._natural = GameSettings.Flag("movie-natural");
            test._speedCheck = GameSettings.Flag("movie-speed-check");
            test._liveSpeed = GameSettings.Flag("movie-speed-live");
            test._pauseCheck = GameSettings.Flag("movie-speed-pause");
            test._catchUp = GameSettings.Flag("movie-catch-up");
            // Without --movie-natural the movie is skipped in the press frame, before the pause check's steps run; the
            // catch-up check restarts the decoder on purpose, which the cadence check would count as a jump.
            if (test._pauseCheck && (!test._speedCheck || !test._natural))
                test._misuse = "--movie-speed-pause needs --movie-speed-check and --movie-natural";
            else if (test._catchUp && (!test._natural || test._speedCheck))
                test._misuse = "--movie-catch-up needs --movie-natural and runs without --movie-speed-check";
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
            if (_misuse.Length > 0) { Finish(false, _misuse); return; }
            double now = Time.realtimeSinceStartupAsDouble;
            int seconds = Math.Max(2, GameSettings.Int("media-seconds", 5));
            double limit = _movie ? (_natural ? 300 : 180) : seconds + 90;
            if (now - _started > limit) { Finish(false, $"timed out (movie phase {_moviePhase})"); return; }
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
            // the native state itself (MovieView resets its copy when it closes)
            var native = _moviePhase >= 2 ? game.MovieState() : playback;
            if (_requestFrame > 0) TraceSkip(movie, game, native);
            if (_speedCheck && movie.PictureVisible && _moviePhase < 3)
            {
                var video = movie.GetComponent<UnityEngine.Video.VideoPlayer>();
                if (_videoFrame < 0)
                {
                    _pictureAt = now;
                    _firstVideoFrame = video.frame;
                    _startNativeFrame = playback.frame;
                    _clipLength = video.length;
                }
                else
                {
                    long step = Math.Abs(video.frame - _videoFrame);
                    _maxPictureStep = Math.Max(_maxPictureStep, step);
                    if (step > 2)
                    {
                        double gap = now - _lastPictureAt;
                        // MovieView applies its rate in LateUpdate, after this probe's prior Update.
                        float intervalRate = video.playbackSpeed;
                        double due = gap * intervalRate * video.frameRate;
                        // Allow the unknown fractional source timestamp, but only after a gap longer than two frames.
                        bool excused = video.frame > _videoFrame && due > 2 && step <= Math.Ceiling(due);
                        if (excused) _excusedPictureSteps++;
                        else _maxUnexplainedStep = Math.Max(_maxUnexplainedStep, step);
                        if (_largePictureSteps++ < 8 || !excused)
                            Debug.Log(FormattableString.Invariant($"ffx: movie display gap: {_videoFrame}→{video.frame} after {gap * 1000:F1}ms, native {playback.frame}, decoder {intervalRate:F3}×, frames due {due:F2}, excused {excused}"));
                    }
                }
                if (video.frame != _videoFrame || game.IsPaused || playback.paused) _stillSince = -1;
                else if (_stillSince < 0) (_stillSince, _stillNativeFrom) = (now, playback.frame);
                else if (playback.frame > _stillNativeFrom && now - _stillSince > _longestStill)
                    (_longestStill, _longestStillAt) = (now - _stillSince, playback.frame * 1001.0 / 30000);
                _lastPictureAt = now;
                _videoFrame = video.frame;
                _lastNativeFrame = playback.frame;
            }
            if (_pauseCheck && _moviePhase == 2 && movie.PictureVisible && !CheckMoviePause(game, movie, now)) return;
            if (_catchUp && _moviePhase >= 1 && _moviePhase != 3 && !CheckCatchUp(game, movie, playback, now)) return;
            switch (_moviePhase)
            {
                case 0 when movie.PictureVisible && playback.frame > 2:
                    _firstFrame = playback.frame;
                    _initialMap = world.Map;
                    _moviePhase++;
                    break;
                case 1 when movie.PictureVisible && playback.frame > _firstFrame + 12:
                    if (GameSettings.Flag("movie-speed-check"))
                    {
                        var video = movie.GetComponent<UnityEngine.Video.VideoPlayer>();
                        if (game.Speed == 1 && Math.Abs(video.playbackSpeed - 1) > .001)
                        {
                            Finish(false, $"movie decoder speed {video.playbackSpeed:G}× at normal game speed");
                            break;
                        }
                        Debug.Log($"ffx: movie speed check: requested {game.Speed:G}×, decoder {video.playbackSpeed:G}×");
                        double liveTo = double.TryParse(GameSettings.Arg("movie-speed-live-to"), System.Globalization.NumberStyles.Float,
                            System.Globalization.CultureInfo.InvariantCulture, out var to) ? to : 2;
                        if (_liveSpeed) _nextSpeed = game.SetSpeed(game.Speed == 1 ? liveTo : 1);
                    }
                    var shot = GameSettings.Arg("movie-screenshot");
                    if (!string.IsNullOrEmpty(shot)) ScreenCapture.CaptureScreenshot(Path.GetFullPath(shot));
                    _moviePhase = 4;
                    break;
                case 4:
                    if (_speedCheck && _nextSpeed != 0)
                    {
                        var video = movie.GetComponent<UnityEngine.Video.VideoPlayer>();
                        if (game.Speed != _nextSpeed || !movie.PictureVisible)
                        {
                            Finish(false, $"live change to {_nextSpeed:G}× interrupted the movie");
                            break;
                        }
                        Debug.Log($"ffx: movie speed check: live request {_nextSpeed:G}×, decoder {video.playbackSpeed:G}× (follows measured native rate)");
                    }
                    _moviePhase = 2;
                    _skippedSeq = playback.seq;
                    if (_natural) break;
                    _readPeakBefore = playback.read_level;
                    if (!movie.Skip()) { Finish(false, "skip request rejected"); break; }
                    _requestFrame = Time.frameCount;
                    _requestUpdate = game.SnapshotUpdate;
                    _skippedName = movie.MovieName;
                    _skipAt = now;
                    if (movie.PictureVisible) { Finish(false, "the picture was still visible in the press frame"); break; }
                    break;
                case 2 when !movie.PictureVisible && (!playback.playing || playback.ended || movie.MovieName.Length == 0):
                    if (_speedCheck)
                    {
                        double visible = now - _pictureAt - _heldSeconds;
                        Debug.Log(FormattableString.Invariant($"ffx: movie speed check: active picture {visible:F3}s (clip {_clipLength:F3}s; ideal {(_liveSpeed ? "variable" : FormattableString.Invariant($"{_clipLength / game.Speed:F3}s"))}), native {(_lastNativeFrame - _startNativeFrame) / Math.Max(.001, visible):F2} frames/s, decoder frames {_firstVideoFrame}–{_videoFrame}, largest display step {_maxPictureStep} frames, excused steps {_excusedPictureSteps}/{_largePictureSteps}, longest still picture while the movie ran {_longestStill:F3}s (at movie {_longestStillAt:F2}s)"));
                    }
                    if (_speedCheck && (_maxUnexplainedStep > 2 || _pauseCheck && _pausePhase != 4))
                    {
                        Finish(false, $"movie cadence: largest step {_maxPictureStep}, largest unexplained step {_maxUnexplainedStep}, pause phase {_pausePhase}");
                        break;
                    }
                    if (_catchUp && _catchPhase != CatchDone)
                    {
                        Finish(false, $"the movie ended before the catch-up check finished (step {_catchPhase}; {_catchReport})");
                        break;
                    }
                    if (!_natural)
                        Debug.Log($"ffx: movie selftest: native end observed after {game.SnapshotUpdate - _requestUpdate} game update(s), {Time.frameCount - _requestFrame} Unity frame(s)");
                    _moviePhase++;
                    break;
                case 3:
                    // A later movie (a new open on the manager) must not read as ended at its start.
                    if (native.seq != _skippedSeq && native.seq != 0 && native.playing && _secondMovie.Length == 0)
                        _secondMovie = $"id {native.id} (open {native.seq}, frame {native.frame}, ended={native.ended})";
                    if (_endedAt == 0) _endedAt = now;
                    if (world.Map == _initialMap && !world.PlayerControl)
                    {
                        // The scene goes on to a new map after the movie; when it does not, it is the known stall (the
                        // first voice line after the movie never served), which this check is the detector for.
                        if (_natural && now - _endedAt > NaturalEndWait)
                            Finish(false, $"no map change within {NaturalEndWait:F0} s after the movie's natural end: see {StallIssue}");
                        break;
                    }
                    string second = _secondMovie.Length == 0 ? "no later movie reached" : "later movie " + _secondMovie;
                    if (_secondMovie.Contains("ended=True")) { Finish(false, "a later movie read as ended at its start: " + _secondMovie); break; }
                    if (_natural)
                        Finish(true, $"movie advanced from frame {_firstFrame}, cleared its picture after its natural end, and game continued on map {world.Map}{(_catchUp ? FormattableString.Invariant($"; catch-up at {game.Speed:G}×: {_catchReport}, worst {_catchWorstSettle:F2} s, longest still picture after it came back {_catchLongestStill:F3} s") : "")}");
                    else if (_readPeakAfter > 0)
                        Finish(false, FormattableString.Invariant($"the movie's reads were not silent after the press (peak RMS {_readPeakAfter:F5})"));
                    else
                        Finish(true, FormattableString.Invariant($"movie advanced from frame {_firstFrame}, skip silenced and cleared its picture in press frame {_requestFrame}, movie reads after the press peak RMS {_readPeakAfter:F5} (before {_readPeakBefore:F5}), game continued on map {world.Map}; {second}"));
                    break;
            }
        }

        /// <summary>The Unity frames after a skip press: picture, mix and output levels, the movie's reads, and the
        /// native skip's progress in game updates.</summary>
        private void TraceSkip(MovieView movie, Interop.FfxGame game, Interop.MoviePlayback p)
        {
            bool ours = p.seq == _skippedSeq;
            if (ours) _readPeakAfter = Math.Max(_readPeakAfter, p.skip_read_peak);
            if (_traced > TraceFrames) return;
            _trace.Clear();
            _trace.Append(FormattableString.Invariant(
                $"ffx: movie skip trace: unity frame {Time.frameCount} (+{Time.frameCount - _requestFrame}, {1000 * (Time.realtimeSinceStartupAsDouble - _skipAt):F0} ms) picture={(movie.PictureVisible ? "shown" : "gone")}"));
            _trace.Append(FormattableString.Invariant(
                $" press frame {movie.SkipPressFrame} picture-gone frame {movie.SkipPictureFrame} mix={game.AudioMixLevel():F5} output={p.output_level:F5}"));
            if (ours)
                _trace.Append(FormattableString.Invariant(
                    $" read={p.read_level:F5} reads-after-press={p.skip_reads} read-peak={p.skip_read_peak:F5} held={p.skip_held} silenced-after={p.skip_silenced_after} flushed={p.skip_flushed} applied-after={p.skip_applied_after} ended-after={p.skip_ended_after} updates={game.SnapshotUpdate - _requestUpdate}"));
            else
                _trace.Append($" movie {(_skippedName.Length > 0 ? _skippedName : "-")} gone (open now {p.seq}) updates={game.SnapshotUpdate - _requestUpdate}");
            Debug.Log(_trace.ToString());
            _traced++;
        }

        private void Finish(bool pass, string note)
        {
            if (_done) return;
            _done = true;
            string line = $"ffx selftest: {(pass ? "PASS" : "FAIL")} ({(_audio ? "selftest-audio" : "selftest-movie")}: {note})";
            if (pass) Debug.Log(line); else Debug.LogError(line);
            int code = pass ? 0 : 1;
            Application.Quit(code);
#if !UNITY_EDITOR
            // Application.Quit stops the native game on the way out (bounded at 2 s); should the quit path still
            // stall, the verdict is already logged: leave with its code after 15 s.
            new Thread(() => { Thread.Sleep(15000); Debug.LogWarning("ffx selftest: quit took over 15 s; exiting"); Environment.Exit(code); })
                { IsBackground = true, Name = "ffx selftest exit" }.Start();
#endif
        }

        private bool CheckMoviePause(Interop.FfxGame game, MovieView movie, double now)
        {
            var video = movie.GetComponent<UnityEngine.Video.VideoPlayer>();
            switch (_pausePhase)
            {
                case 0:
                    _movieKeys = UnityEngine.InputSystem.InputSystem.AddDevice<UnityEngine.InputSystem.Keyboard>();
                    _movieKeys.MakeCurrent();
                    MovieEscape(true);
                    _pauseAt = now;
                    _pausePhase++;
                    break;
                case 1:
                    MovieEscape(false);
                    if (!game.IsPaused || video.isPlaying)
                    {
                        if (now - _pauseAt > 2) Finish(false, "Escape did not hold the movie");
                        break;
                    }
                    _pauseAt = now;
                    _pausedFrame = video.frame;
                    _pausePhase++;
                    break;
                case 2:
                    if (video.frame != _pausedFrame || !game.IsPaused) { Finish(false, "movie advanced in the Esc menu"); break; }
                    if (now - _pauseAt < .5) break;
                    _heldSeconds += now - _pauseAt;
                    MovieEscape(true);
                    _pauseAt = now;
                    _pausePhase++;
                    break;
                case 3:
                    MovieEscape(false);
                    if (!game.IsPaused && video.frame > _pausedFrame)
                    {
                        if (video.frame - _pausedFrame > 2) { Finish(false, "movie jumped when the Esc menu closed"); break; }
                        Debug.Log($"ffx: movie speed check: Escape paused at {_pausedFrame}; resumed at {video.frame}");
                        _pausePhase++;
                    }
                    else if (now - _pauseAt > 2) Finish(false, "movie did not resume after Escape");
                    break;
            }
            return !_done;
        }

        /// <summary>Restarts the decoder from frame 0 while the game's movie is seconds in, twice, the way a pack or F8 does:
        /// the stock movie's own file registered as its replacement (sound kept on the game's mix), then removed again (back
        /// to the stock decode). Each time the picture must come back and be within <see cref="CatchUpNear"/> s of the
        /// game's movie time no later than <see cref="CatchUpLimit"/> s after its first frame. False once it has failed.</summary>
        private bool CheckCatchUp(Interop.FfxGame game, MovieView movie, Interop.MoviePlayback playback, double now)
        {
            const double secondsPerFrame = 1001.0 / 30000;
            double movieTime = playback.frame * secondsPerFrame;
            var video = movie.GetComponent<UnityEngine.Video.VideoPlayer>();
            // MovieView's own frame against its own target, both from its last LateUpdate (this Update runs before it).
            double lead = movie.ShownLead;
            // From the picture's return until 5 s of movie after the last restart (not the end-of-movie hold).
            if (_catchPhase is CatchSettle or CatchGo or CatchDone && movie.PictureVisible && !game.IsPaused
                && movieTime < _catchMovieTime + 5)
            {
                if (video.frame != _catchStillFrame) (_catchStillSince, _catchStillFrame, _catchStillNative) = (now, video.frame, playback.frame);
                else if (playback.frame > _catchStillNative) _catchLongestStill = Math.Max(_catchLongestStill, now - _catchStillSince);
            }
            else _catchStillFrame = -1;
            switch (_catchPhase)
            {
                case CatchImport:
                    if (!movie.PictureVisible || movie.MovieName.Length == 0) break;
                    _catchImport = game.ImportMovie(movie.MovieName); // the cache file the stock decode already uses
                    _catchPhase = CatchAppear;
                    break;
                case CatchAppear:
                    if (_catchImport is not { IsCompleted: true } || movieTime < CatchUpAppear) break;
                    if (!_catchImport.IsCompletedSuccessfully) { Finish(false, $"catch-up: no movie file ({_catchImport.Exception?.GetBaseException().Message})"); break; }
                    string file = Path.GetFullPath(_catchImport.Result);
                    try { _catchRegistration = AudioReplacements.RegisterMovieFile(movie.MovieName, file, replaceSound: false, root: Path.GetDirectoryName(file)); }
                    catch (ArgumentException e) { Finish(false, "catch-up: " + e.Message); break; }
                    Restarted("a replacement appeared", movie, movieTime, now);
                    break;
                case CatchBack:
                    if (!movie.PictureVisible) _catchCleared = true;
                    else if (_catchCleared)
                    {
                        _catchBackAt = now;
                        _catchBackLead = lead;
                        _catchTraceAt = 0;
                        _catchPhase = CatchSettle;
                        break;
                    }
                    if (now - _catchAt > 5) Finish(false, $"catch-up: the picture did not come back within 5 s after {_catchWhat} (cleared {_catchCleared})");
                    break;
                case CatchSettle:
                    if (now >= _catchTraceAt)
                    {
                        _catchTraceAt = now + .1;
                        Debug.Log(FormattableString.Invariant(
                            $"ffx: movie catch-up trace: +{now - _catchBackAt:F3}s frame {video.frame} target {movie.TargetTime:F3}s native {movieTime:F3}s lead {lead:+0.000;-0.000} decoder {video.playbackSpeed:F3}× playing {video.isPlaying} seeks {movie.Seeks - _catchSeeks}, last took {movie.LastSeekTook:F3}s"));
                    }
                    if (Math.Abs(lead) <= CatchUpNear)
                    {
                        double settle = now - _catchBackAt;
                        _catchWorstSettle = Math.Max(_catchWorstSettle, settle);
                        string line = FormattableString.Invariant(
                            $"{_catchWhat} at movie {_catchMovieTime:F2} s: picture back {_catchBackAt - _catchAt:F2} s later at {_catchBackLead:+0.00;-0.00} s, within {CatchUpNear:F2} s after {settle:F2} s ({lead:+0.000;-0.000} s), {movie.Seeks - _catchSeeks} seek(s), last took {movie.LastSeekTook:F3} s");
                        Debug.Log("ffx: movie catch-up: " + line);
                        _catchReport.Append(_catchReport.Length > 0 ? "; " : "").Append(line);
                        _catchPhase = _catchRegistration != null ? CatchGo : CatchDone;
                    }
                    else if (now - _catchBackAt > CatchUpLimit)
                        Finish(false, FormattableString.Invariant(
                            $"catch-up: the picture was still {lead:+0.00;-0.00} s off the game's movie time {now - _catchBackAt:F2} s after it came back ({_catchWhat} at movie {_catchMovieTime:F2} s, back at {_catchBackLead:+0.00;-0.00} s, {movie.Seeks - _catchSeeks} seek(s))"));
                    break;
                case CatchGo when movieTime >= CatchUpGo:
                    _catchRegistration!.Dispose();
                    _catchRegistration = null;
                    Restarted("the replacement went", movie, movieTime, now);
                    break;
            }
            return !_done;
        }

        private const int CatchImport = 0, CatchAppear = 1, CatchBack = 2, CatchSettle = 3, CatchGo = 4, CatchDone = 5;

        private void Restarted(string what, MovieView movie, double movieTime, double now)
        {
            _catchWhat = what;
            _catchAt = now;
            _catchMovieTime = movieTime;
            _catchSeeks = movie.Seeks;
            _catchCleared = false;
            _catchPhase = CatchBack;
        }

        private void MovieEscape(bool pressed) => UnityEngine.InputSystem.InputSystem.QueueStateEvent(_movieKeys!,
            pressed ? new UnityEngine.InputSystem.LowLevel.KeyboardState(UnityEngine.InputSystem.Key.Escape)
                : new UnityEngine.InputSystem.LowLevel.KeyboardState());

        private void OnDestroy()
        {
            if (_movieKeys != null) UnityEngine.InputSystem.InputSystem.RemoveDevice(_movieKeys);
            _registration?.Dispose();
            _catchRegistration?.Dispose();
            if (_tone != null) Destroy(_tone);
        }
    }
}
