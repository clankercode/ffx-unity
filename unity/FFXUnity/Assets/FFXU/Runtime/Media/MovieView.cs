// Ported from gd-ffx (https://github.com/yutamago/gd-ffx, commit dc64581), godot/src/Remaster/MovieView.cs.
// Copyright (c) the gd-ffx contributors. Licensed under MIT OR Apache-2.0
// (see THIRD-PARTY-NOTICES.md). Changes for Unity: also presents the stock picture using VideoPlayer.
#nullable enable
using System;
using System.IO;
using System.Threading.Tasks;
using FFXU.Interop;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;
using UnityEngine.Video;

namespace FFXU.Runtime.Media
{
    [DefaultExecutionOrder(100)]
    public sealed class MovieView : MonoBehaviour
    {
        public static MovieView? Instance { get; private set; }
        public MoviePlayback Playback { get; private set; } = new();
        /// <summary>True while a movie is open (playing or waiting for a skip to finish).</summary>
        public bool IsActive => _active != null;
        public bool PictureVisible => _visible;
        public string MovieName => _active?.name ?? "";
        /// <summary>The volume (0..1) of a replacement movie's own soundtrack (its VideoPlayer's AudioSource), on top
        /// of the game's master volume. The stock movie's sound is the game's mix and follows the native levels.</summary>
        public float Volume { get => _volume; set => _volume = float.IsNaN(value) ? 1 : Mathf.Clamp01(value); }
        private float _volume = 1;
        /// <summary>The game's opening story movie (movie list row 0, <c>OPN_us</c>/<c>OPN_jp</c>; it plays in
        /// room 371, znkd1300). "Skip the intro" skips it.</summary>
        public const uint OpeningMovieId = 0;
        /// <summary>Whether the opening story movie is skipped: by <c>--skip-opening</c>, by <c>--skip-intro=on</c>, or
        /// by a run that ends itself or loads a developer save (<see cref="UserSettings.Automated"/>) unless
        /// <c>--skip-intro=off</c>. The saved "Skip intro" setting skips only the start-up, never this story movie.</summary>
        internal static bool SkipsOpeningMovie(bool automated, bool skipOpening, string? skipIntroArg) =>
            skipOpening || UserSettings.Switch(skipIntroArg, automated);
        /// <summary>This run's <see cref="SkipsOpeningMovie"/>, read once (the movie's frame must not search the command line).</summary>
        private static bool? _skipsOpening;
        private static bool SkipsOpening => _skipsOpening ??=
            SkipsOpeningMovie(UserSettings.Automated, GameSettings.Flag("skip-opening"), GameSettings.Arg("skip-intro"));
        /// <summary>The Unity frame of the last skip press, and of the frame the picture went (the same frame).</summary>
        public int SkipPressFrame { get; private set; } = -1;
        public int SkipPictureFrame { get; private set; } = -1;
        private FfxGame? _game;
        private MovieEvent? _active;
        private VideoPlayer _video = null!;
        private AudioSource _sound = null!;
        private PanelSettings _settings = null!;
        private VisualElement _back = null!, _fade = null!;
        private Image _image = null!;
        private Task<string>? _stock;
        private AudioReplacements.Movie? _replacement;
        private bool _visible, _failed, _requested, _muted;
        /// <summary>A skip was asked for this open: the picture stays black and the movie muted until Close.</summary>
        private bool _skipping;
        private bool _ahead;
        private int _revision = -1;
        private readonly SeekGate _seek = new();
        private double _prepareDeadline;
        private double _traceAt;
        private double _latencyAt;
        private double _endedAt;
        private const double SecondsPerFrame = 1001.0 / 30000;
        private readonly RateMeter _rate = new();
        /// <summary>The movie time (seconds) the picture should show, from the last update; for the self-test.</summary>
        internal double TargetTime { get; private set; }
        /// <summary>The decoder's frame minus <see cref="TargetTime"/> in movie seconds, both from the last update (0 before
        /// the first frame); for the self-test.</summary>
        internal double ShownLead { get; private set; }
        /// <summary>Decoder seeks since start, and the wall seconds the last one at another speed took; for the self-test.</summary>
        internal int Seeks { get; private set; }
        internal double LastSeekTook => _seek.LastTook;
        /// <summary>What lies between the game's movie frame and what is heard: the native queue's mean plus Unity's
        /// DSP buffer, in seconds. The picture is shown that much later so it meets its sound.</summary>
        private double _soundDelay;
        private float _master = 1;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install() => new GameObject("MovieView").AddComponent<MovieView>();

        private void Awake()
        {
            Instance = this;
            _video = gameObject.AddComponent<VideoPlayer>();
            _video.playOnAwake = false;
            _video.waitForFirstFrame = true;
            _video.skipOnDrop = true;
            _video.renderMode = VideoRenderMode.APIOnly;
            _video.timeUpdateMode = VideoTimeUpdateMode.UnscaledGameTime;
            _video.errorReceived += OnError;
            _video.seekCompleted += OnSeekCompleted;
            _sound = gameObject.AddComponent<AudioSource>();
            _sound.playOnAwake = false;
            _sound.mute = AudioPolicy.Muted; // a replacement's own soundtrack follows the run's audio rule
            _settings = ScriptableObject.CreateInstance<PanelSettings>();
            _settings.themeStyleSheet = Resources.Load<ThemeStyleSheet>("GameUiTheme");
            _settings.sortingOrder = 5; // above world, below the game's messages and UI
            var document = gameObject.AddComponent<UIDocument>();
            document.panelSettings = _settings;
            var root = document.rootVisualElement;
            root.pickingMode = PickingMode.Ignore;
            root.style.flexGrow = 1;
            _back = Cover(root);
            _back.style.backgroundColor = Color.black;
            _back.style.alignItems = Align.Center;
            _back.style.justifyContent = Justify.Center;
            _image = new Image { scaleMode = ScaleMode.StretchToFill, pickingMode = PickingMode.Ignore };
            _back.Add(_image);
            _fade = Cover(_back);
            _back.style.display = DisplayStyle.None;
            root.RegisterCallback<GeometryChangedEvent>(e => Resize(e.newRect.width, e.newRect.height));
        }

        private static VisualElement Cover(VisualElement parent)
        {
            var v = new VisualElement { pickingMode = PickingMode.Ignore };
            v.style.position = Position.Absolute;
            v.style.left = v.style.top = v.style.right = v.style.bottom = 0;
            parent.Add(v);
            return v;
        }

        private void Resize(float width, float height)
        {
            float w = Mathf.Min(width, height * (16f / 9));
            _image.style.width = Mathf.Max(0, w);
            _image.style.height = Mathf.Max(0, w * (9f / 16));
        }

        /// <summary>Asks the game to skip the movie playing. The picture goes (black until the game ends the movie) and
        /// its sound with it, in this frame: the native side stops reading the movie's sound and drops the mixed sound not
        /// yet played; only what Unity's own DSP buffer already holds still plays out. False when the movie cannot be
        /// skipped (none, over, or forbidden here).</summary>
        public bool Skip()
        {
            if (_game == null || _active == null || _skipping || _active.player != Playback.player
                || _active.seq != Playback.seq || !Playback.playing || Playback.ended) return false;
            if (!_game.RequestMovieSkip(_active.player, _active.seq)) return false;
            _skipping = true;
            SkipPressFrame = SkipPictureFrame = Time.frameCount;
            Black();
            return true;
        }

        private void LateUpdate()
        {
            var host = GameHost.Instance;
            var game = host?.Game;
            if (game != _game)
            {
                Close();
                _game = game;
            }
            if (game == null || !game.IsRunning) { if (_active != null) Close(); return; }
            foreach (var e in game.MovieEvents())
            {
                if (e.opened && !e.name.Contains("_480", StringComparison.OrdinalIgnoreCase))
                {
                    Close();
                    _active = e;
                    _revision = -1;
                    Debug.Log($"ffx: movies: opened {e.name} (open {e.seq})");
                }
                else if (!e.opened && e.player == _active?.player) Close();
            }
            if (_active == null) return;
            Playback = game.MovieState();
            var state = Playback;
            if (GameSettings.Flag("selftest-movie") && Time.realtimeSinceStartupAsDouble > _traceAt)
            {
                _traceAt = Time.realtimeSinceStartupAsDouble + 2;
                Debug.Log($"ffx: movie trace: native player={state.player:x}/{_active.player:x} open={state.seq}/{_active.seq} id={state.id} frame={state.frame} playing={state.playing} paused={state.paused} ended={state.ended} skip pending={state.skip_pending} applied={state.skip_applied} unity prepared={_video.isPrepared} frame={_video.frame} playing={_video.isPlaying} visible={_visible} delay={_soundDelay * 1000:F0}ms");
            }
            if (state.player != _active.player || state.seq != _active.seq) return;
            if (_skipping && (state.ended || !state.playing))
            {
                // Skipped: black until the script terminates the player (its event closes the view above), at most 2 s.
                if (_endedAt == 0) _endedAt = Time.realtimeSinceStartupAsDouble;
                else if (Time.realtimeSinceStartupAsDouble - _endedAt > 2) Close();
                return;
            }
            if (state.ended || (!state.playing && _visible)) { Close(); return; }
            if (_skipping)
            {
                // The native side refused the request it had accepted (the movie forbids skips): picture and sound back.
                if (state.skip_rejected && !state.skip_pending && !state.skip_applied)
                {
                    Debug.LogWarning($"ffx: movies: the skip of {MovieName} was refused; playing on");
                    _skipping = false;
                    _back.style.display = DisplayStyle.None;
                    _revision = -1;
                    _requested = false;
                }
                else return;
            }
            // The opening story movie is part of the story, not of the start-up "intro": the owner's "Skip intro" left
            // the Otherworld match unseen (2026-12-04). Only runs that end themselves (checks, devsaves) skip it now.
            if (state.playing && (Keyboard.current?.endKey.wasPressedThisFrame == true
                || (state.id == OpeningMovieId && SkipsOpening)) && Skip()) return;
            if (_failed)
            {
                // No picture to show: end the movie as soon as the game allows (retried each frame until it does).
                if (state.playing) Skip();
                return;
            }

            if (_revision != AudioReplacements.Revision)
            {
                _revision = AudioReplacements.Revision;
                var replacement = AudioReplacements.FindMovie(_active.name);
                if (!ReferenceEquals(replacement, _replacement) || !_requested)
                {
                    ClearPicture();
                    _replacement = replacement;
                    _failed = false;
                    _requested = true;
                    if (replacement != null) Prepare(replacement.Clip, replacement.LocalPath, replacement.ReplaceSound);
                    else ImportStock();
                }
            }
            if (_stock != null && _stock.IsCompleted)
            {
                string? path = _stock.IsCompletedSuccessfully ? _stock.Result : null;
                string why = _stock.Exception?.GetBaseException().Message ?? "the cache has no file";
                _stock = null;
                if (_replacement == null)
                {
                    if (path != null && File.Exists(path)) Prepare(null, path, false);
                    else
                    {
                        Debug.LogWarning($"ffx: movies: {MovieName} is unavailable in the local cache ({why}); ending the movie");
                        _failed = true;
                    }
                }
            }
            if (!_video.isPrepared && _prepareDeadline > 0 && Time.realtimeSinceStartupAsDouble >= _prepareDeadline)
                OnError(_video, "decoder did not prepare within 10 seconds");
            if (_failed || !_video.isPrepared || !state.playing) return;
            bool paused = state.paused || host?.View.Current?.World.Paused == true || game.IsPaused;
            if (Time.realtimeSinceStartupAsDouble >= _latencyAt)
            {
                _latencyAt = Time.realtimeSinceStartupAsDouble + .5;
                _soundDelay = SoundDelay(game);
            }
            // The stock movie's sound comes through the game's mix (its queue and Unity's DSP buffer); the picture
            // is shown that much behind the game's frame so the two meet. A replacement's own sound is Unity's.
            double speed = game.Speed;
            double now = Time.realtimeSinceStartupAsDouble;
            double rate = _rate.Observe(state.frame, now, paused, speed);
            bool follow = speed != 1 && _video.canSetPlaybackSpeed;
            double delay = _replacement?.ReplaceSound == true && _video.audioTrackCount > 0 ? 0 : _soundDelay;
            // Delay is measured in wall seconds; the playhead is in movie seconds.
            double time = Math.Max(0, Math.Max(0, state.frame) * SecondsPerFrame - delay * rate);
            double last = _video.length > 0 ? Math.Max(0, _video.length - 1 / Math.Max(1, _video.frameRate)) : 0;
            if (_active.looping && _video.length > 0) time %= _video.length;
            else if (_video.length > 0) time = Math.Min(time, last);
            // Start decoding before seeking. On Linux, setting time before the first frame
            // can leave the player prepared/playing indefinitely with frame == -1.
            double lead = _video.frame >= 0 ? _video.time - time : 0;
            if (follow && _active.looping && _video.length > 0)
                lead -= Math.Round(lead / _video.length) * _video.length;
            TargetTime = time;
            ShownLead = _video.frame >= 0 && _video.frameRate > 0 ? Wrap(_video.frame / _video.frameRate - time) : 0;
            if (_seek.Decide(_video.frame >= 0, _video.canSetTime, time, lead, now, follow, paused, rate, _active.looping,
                    _video.length, last) is double to)
            {
                if (follow)
                    Debug.Log(FormattableString.Invariant($"ffx: movies: {MovieName} seeks from {_video.time:F2} s to {to:F2} s (game {time:F2} s) at {speed:G}×"));
                _video.time = to;
                Seeks++;
                lead = _video.time - time;
            }
            float playbackSpeed = DecoderSpeed(follow, rate, lead);
            if (_video.canSetPlaybackSpeed && Math.Abs(_video.playbackSpeed - playbackSpeed) > .002f)
                _video.playbackSpeed = playbackSpeed;
            // A movie that does not loop holds its last frame: a VideoPlayer past its end would start over.
            bool atEnd = !_active.looping && _video.frameCount > 0 && _video.frame >= (long)_video.frameCount - 1;
            _ahead = HoldAhead(follow, _ahead, lead);
            if (paused || atEnd || _ahead) { if (_video.isPlaying) _video.Pause(); }
            else if (!_video.isPlaying) _video.Play();
            if (_replacement?.ReplaceSound == true && _video.audioTrackCount > 0)
            {
                _master = (float)game.AudioHolds().master;
                _sound.volume = Mathf.Clamp01(_master) * _volume;
                Mute(true);
            }
            if (_video.texture != null && _video.frame >= 0)
            {
                _image.image = _video.texture;
                _back.style.display = DisplayStyle.Flex;
                _visible = true;
                if (Effects.EffectsRuntime.Instance?.Fade is { } fade)
                    _fade.style.backgroundColor = fade.Colour;
            }
        }

        /// <summary>The decoder's playback speed: 1 at normal speed; otherwise the native movie's rate, trimmed by at most 8%
        /// against <paramref name="lead"/> (picture minus game, movie seconds). Trim rather than seek at nonstandard rates:
        /// a render hitch on the native side should not turn a smoothly running decoder into a visible jump.</summary>
        internal static float DecoderSpeed(bool follow, double rate, double lead)
            => (float)(follow ? rate * (1 - Math.Clamp(lead * .4, -.08, .08)) : 1);

        /// <summary>Whether the decoder holds its frame because the picture is ahead of the game (with hysteresis on
        /// <paramref name="held"/>, whether it held last update).</summary>
        internal static bool HoldAhead(bool follow, bool held, double lead)
            => follow ? lead > (held ? .12 : .32) : held ? lead > .02 && lead < 1 : lead > .1 && lead < 1;

        /// <summary>When and where the decoder seeks to the game's movie time (at most once every half second).
        /// <para>At normal speed the picture follows by seeking to the game's time when it is more than 0.25 s off (0.045 s
        /// while paused), as before.</para>
        /// <para>At other speeds it follows by trimming the decoder's rate, and seeks only to catch up from more than a second
        /// behind: the decoder started again at frame 0 (a refused skip, a replacement that appeared, went or failed) while the
        /// game's movie is seconds in. A seek takes time to land (0.07 to 0.35 s on test-box) while the game moves on at its
        /// speed, so the seek aims that far ahead: the rate times the longest recent seek (at most a second). While a seek is
        /// in flight the decoder still reports its old time, so no other seek starts until it lands (or a second has
        /// passed). Within two seconds of a catch-up's landing a picture still over 0.25 s behind seeks once more, once: a
        /// seek slower than its aim lands behind every time, and refining again would only chain freeze-and-jumps. A
        /// picture ahead is held, not sought back, unless it is more than a second of play ahead (the most a seek aims
        /// ahead). A pause doesn't move the lead and never refines, so at those speeds Escape never jumps.</para></summary>
        internal sealed class SeekGate
        {
            internal const double Interval = .5, Normal = .25, NormalPaused = .045, CatchUp = 1;
            /// <summary>Wall seconds: the first guess at a seek's time, the most it may aim ahead for (and the most play a
            /// picture ahead is held for instead of sought back), how long a seek may stay in flight, and the refine
            /// window.</summary>
            internal const double FirstSeek = .35, MostAhead = 1, InFlight = 1, Refine = 2;
            private double _next, _issued = -1, _landed = double.NegativeInfinity, _took = FirstSeek;
            private bool _refining;

            /// <summary>Wall seconds the last seek took to land (negative before the first).</summary>
            public double LastTook { get; private set; } = -1;

            /// <summary>A new decode: seek at once when due. The learned seek time stays (it belongs to the decoder).</summary>
            public void Reset() => (_next, _issued, _landed, _refining) = (0, -1, double.NegativeInfinity, false);

            /// <summary>MovieView's seek decision: the time to seek the decoder to, or null to leave it. No seek before the
            /// decoder's first frame (on Linux a seek then can leave it prepared with frame -1 forever) or when it can't
            /// seek. <paramref name="time"/> is the game's movie time, <paramref name="lead"/> picture minus game, in movie
            /// seconds; <paramref name="length"/> 0 when unknown and <paramref name="last"/> the last frame's time.</summary>
            public double? Decide(bool started, bool canSeek, double time, double lead, double now, bool follow, bool paused,
                double rate, bool looping, double length, double last)
            {
                if (!started || !canSeek || !Due(lead, now, follow, paused, rate)) return null;
                double to = time + Ahead(follow, paused, rate);
                if (looping && length > 0) return to % length;
                return length > 0 ? Math.Min(to, last) : to;
            }

            /// <summary>True when the decoder should seek now; <paramref name="lead"/> is picture minus game, in movie
            /// seconds, <paramref name="follow"/> says the decoder follows the native rate (speed other than 1×), and
            /// <paramref name="rate"/> is the native movie's rate.</summary>
            public bool Due(double lead, double now, bool follow, bool paused, double rate)
            {
                if (now < _next) return false;
                bool far, refine = false;
                if (!follow) far = Math.Abs(lead) > (paused ? NormalPaused : Normal);
                else if (_issued >= 0 && now - _issued < InFlight) return false;
                else
                {
                    bool window = !paused && now - _landed <= Refine;
                    refine = window && lead >= -CatchUp && lead < -Normal;
                    far = refine || lead < -CatchUp || lead > Math.Max(CatchUp, rate * MostAhead);
                }
                if (!far) return false;
                _next = now + Interval;
                _issued = follow ? now : -1;
                _refining = refine;
                return true;
            }

            /// <summary>Movie seconds past the game's time to seek to: none at normal speed or paused.</summary>
            public double Ahead(bool follow, bool paused, double rate) => follow && !paused ? rate * _took : 0;

            /// <summary>The decoder reported a seek done (VideoPlayer.seekCompleted).</summary>
            public void Landed(double now)
            {
                if (_issued < 0) return;
                LastTook = now - _issued;
                // Biased long: aiming a little ahead is held for a moment; aiming behind needs another seek.
                _took = Math.Clamp(LastTook > _took ? LastTook : (_took + LastTook) / 2, .02, MostAhead);
                _issued = -1;
                // A refine's landing opens no window: at most one refine per catch-up.
                _landed = _refining ? double.NegativeInfinity : now;
                _refining = false;
            }
        }

        /// <summary>The native movie's measured rate (movie seconds per wall second), over windows of at least a quarter
        /// second: consecutive Unity updates usually see the same native frame, and their instantaneous derivative makes
        /// the decoder pulse or stop. The rate belongs to the native movie, not the decoder: a pause, a frame that goes
        /// back (a loop) and <see cref="Restart"/> (a new decode of the same movie) start a new window and keep the last
        /// rate, so the picture resumes or catches up at the rate the movie has. <see cref="Reset"/> (another movie)
        /// starts again from min(1, requested).</summary>
        internal sealed class RateMeter
        {
            private double _at, _rate = 1;
            private long _frame;
            private bool _ready, _fresh = true;

            public void Restart() => _ready = false;
            public void Reset() => (_ready, _fresh) = (false, true);

            public double Observe(long frame, double now, bool paused, double requested)
            {
                if (_fresh)
                {
                    _rate = Math.Min(1, requested);
                    _fresh = false;
                }
                if (!_ready || paused || frame < _frame)
                {
                    _ready = !paused;
                    _at = now;
                    _frame = frame;
                }
                double elapsed = now - _at;
                if (elapsed >= .25)
                {
                    double sample = (frame - _frame) * SecondsPerFrame / elapsed;
                    _rate += .5 * (Math.Clamp(sample, .125, 8) - _rate);
                    _at = now;
                    _frame = frame;
                }
                return requested == 1 ? 1 : _rate;
            }
        }

        /// <summary>The native queue's mean delay plus Unity's DSP buffer, in seconds (capped at half a second).</summary>
        private static double SoundDelay(FfxGame game)
        {
            AudioSettings.GetDSPBufferSize(out int frames, out int buffers);
            double dsp = (double)frames * buffers / Math.Max(1, AudioSettings.outputSampleRate);
            double queue = 0;
            try { queue = game.State.AudioMeanQueuedMs / 1000; }
            catch (InvalidOperationException) { }
            return Math.Clamp(queue + dsp, 0, .5);
        }

        private void ImportStock()
        {
            if (_stock != null || _game == null || _active == null) return;
            _stock = _game.ImportMovie(_active.name);
        }

        private void Prepare(VideoClip? clip, string? path, bool sound)
        {
            if (clip == null && (path == null || !File.Exists(path))) return;
            _video.source = clip != null ? VideoSource.VideoClip : VideoSource.Url;
            if (clip != null) _video.clip = clip;
            else _video.url = new Uri(path!).AbsoluteUri;
            _video.audioOutputMode = sound ? VideoAudioOutputMode.AudioSource : VideoAudioOutputMode.None;
            _video.controlledAudioTrackCount = (ushort)(sound ? 1 : 0);
            if (sound) _video.SetTargetAudioSource(0, _sound);
            _video.isLooping = _active?.looping == true;
            _prepareDeadline = Time.realtimeSinceStartupAsDouble + 10;
            _video.Prepare();
        }

        private void OnSeekCompleted(VideoPlayer player) => _seek.Landed(Time.realtimeSinceStartupAsDouble);

        /// <summary>A lead in movie seconds, for a looping movie the nearest way round the loop.</summary>
        private double Wrap(double lead) => _active?.looping == true && _video.length > 0
            ? lead - Math.Round(lead / _video.length) * _video.length : lead;

        private void OnError(VideoPlayer player, string error)
        {
            Debug.LogWarning($"ffx: movies: could not decode {MovieName}: {error}");
            if (_skipping) { _failed = true; return; } // already black and silent until the native end
            ClearPicture();
            if (_replacement != null) { _replacement = null; ImportStock(); }
            else _failed = true;
        }

        private void Mute(bool value)
        {
            if (_muted == value) return;
            _muted = value;
            if (_game?.IsRunning == true) _game.SetMovieMuted(value);
        }

        /// <summary>The movie's frame gone, the black backdrop kept (no stale world behind a skipped movie), and the
        /// replacement's own sound stopped with the player. A muted stock sound stays muted.</summary>
        private void Black()
        {
            _video.Stop();
            _prepareDeadline = 0;
            _image.image = null;
            _back.style.display = DisplayStyle.Flex;
            _fade.style.backgroundColor = Color.clear;
            _visible = false;
            _seek.Reset();
            _ahead = false;
            _rate.Restart();
        }

        private void ClearPicture()
        {
            Black();
            _back.style.display = DisplayStyle.None;
            Mute(false);
        }

        private void Close()
        {
            ClearPicture();
            _rate.Reset();
            _active = null;
            _stock = null;
            _replacement = null;
            _failed = _requested = _skipping = false;
            _endedAt = 0;
            Playback = new MoviePlayback();
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
            _video.errorReceived -= OnError;
            _video.seekCompleted -= OnSeekCompleted;
            Mute(false);
            Destroy(_settings);
        }
    }
}
