// Ported from gd-ffx (https://github.com/yutamago/gd-ffx, commit dc64581), godot/src/Remaster/MovieView.cs.
// Copyright (c) the gd-ffx contributors. Licensed under MIT OR Apache-2.0
// (see THIRD-PARTY-NOTICES.md). Changes for Unity: also presents the stock picture using VideoPlayer.
#nullable enable
using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using FFXU.Interop;
using FFXU.Runtime.Looks;
using FFXU.Runtime.Looks.FrameGen;
using FFXU.Runtime.Looks.Upscale;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;
using UnityEngine.Video;
using FFXU.Runtime.UI;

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
        /// <summary>Lane B235: true while the movie view is showing either the movie's picture or its still (a kept
        /// frame or the dark card with the movie's name). Covers above MovieView (OpeningView's boot curtain,
        /// LoadingScreen) yield while this is true.</summary>
        internal bool Showing => _visible || Still != StillKind.None;
        /// <summary>Lane B223, for the checks and the trace: the open movie's decoder, its stock file's import and
        /// the moments of its picture, in seconds from the movie's begin (-1: not yet).</summary>
        internal bool DecoderPrepared => _video != null && _video.isPrepared;
        internal long DecoderFrame => _video != null ? _video.frame : -1;
        internal bool DecoderPlaying => _video != null && _video.isPlaying;
        internal bool Failed => _failed;
        internal bool Skipping => _skipping;
        internal double OpenFor => _active != null ? Math.Max(0, Time.realtimeSinceStartupAsDouble - _openedAt) : 0;
        /// <summary>Seconds the stock movie's import took (-1: not asked, still running, or none was needed).</summary>
        internal double StockTook => _stockTook;
        /// <summary>Seconds the stock movie's import has been running for (0 when none does).</summary>
        internal double StockRunningFor => _stock is { IsCompleted: false }
            ? Math.Max(0, Time.realtimeSinceStartupAsDouble - _stockAt) : 0;
        /// <summary>Lane B226: the stock file's read as the view last saw it (its bytes; for the checks).</summary>
        internal MovieReadProgress StockRead => _read;
        /// <summary>Lane B226: the stock file asked for this many times in this movie, and its read told to end this many times.</summary>
        internal int StockAsks => _asks.Count;
        internal int StockStops { get; private set; }
        /// <summary>Lane B226: the most stock movie reads the library had going at once, as the view's last look at a read saw it.</summary>
        internal int StockReadsMost => _read.Most;
        /// <summary>Lane B226: the still while there is no picture: a decoded frame of the movie, or the dark card with its
        /// name (none while the picture is up or the movie is skipped).</summary>
        internal StillKind Still { get; private set; }
        /// <summary>Lane B226: the still's kinds.</summary>
        internal enum StillKind : byte { None, Frame, Card }
        /// <summary>Lane B226: when the still first showed in this movie (running seconds from the begin; -1: it never did),
        /// and for how many running seconds it showed.</summary>
        internal double StillAfterOpen => _stillAfter;
        internal double StillForSeconds => _stillFor;
        /// <summary>Lane B226: how many times the picture stood still (<see cref="FrameStallLimit"/> s with no new frame).</summary>
        internal int Stalls { get; private set; }
        internal double PreparedAfter => _preparedAfter;
        internal double PictureAfter => _pictureAfter;
        /// <summary>How long a movie may stay without its picture before the view says so in the log.</summary>
        internal const double LatePictureSeconds = 1;

        /// <summary>The way to the picture so far, each stage in seconds from the movie's begin.</summary>
        internal string Stages() =>
            FormattableString.Invariant($"the stock file {(_stockTook >= 0 ? $"came after {_stockTook:F2} s ({ReadText(_read)})" : StockRunningFor > 0 ? $"being read ({ReadText(_read)}) after {StockRunningFor:F2} s" : "not asked for")}, ")
            + FormattableString.Invariant($"the decoder {(DecoderPrepared ? $"ready at {_preparedAfter:F2} s" : _prepareDeadline > 0 ? "preparing" : "not asked to prepare")}, ")
            + FormattableString.Invariant($"decoder frame {DecoderFrame}");

        /// <summary>Lane B226: a stock read's bytes for the log: how many of the file's MB (the whole file for one that is
        /// over, "no byte yet" for one that brought none).</summary>
        internal static string ReadText(MovieReadProgress read)
        {
            const double mb = 1048576.0;
            if (read.Total == 0) return "no byte yet";
            return read.Done >= read.Total ? $"the whole {read.Total / mb:F1} MB" : $"{read.Done / mb:F1} of {read.Total / mb:F1} MB";
        }

        /// <summary>The thread pool's free workers and its size, for the log.</summary>
        internal static string ThreadPoolWorkers()
        {
            System.Threading.ThreadPool.GetAvailableThreads(out int workers, out _);
            System.Threading.ThreadPool.GetMaxThreads(out int max, out _);
            return $"thread pool {workers} of {max} workers free";
        }

        /// <summary>A stock file's import as its thread brings it back: the cache path, and the seconds the read itself took.
        /// The worker writes nothing of the view (lane B223's review: a task dropped at a movie's end used to write its
        /// times into the next movie's).</summary>
        internal readonly struct StockImport
        {
            public readonly string Path;
            public readonly double Read;
            public StockImport(string path, double read) { Path = path; Read = read; }
        }
        /// <summary>What a start of the decoder plays: the movie's replacement, else the stock file; nothing before that came.</summary>
        internal enum DecoderSource : byte { None, Stock, Replacement }
        /// <summary>What the view does when the watch has given the picture up: the game is asked to end the movie, or a
        /// replacement that gave no picture gives way to the stock movie.</summary>
        internal enum NoPictureEnd : byte { AskTheGame, StockInstead }
        /// <summary>A game movie is open (playing, skipped or ending, until the game closes its player): lane B148's load
        /// skips it and waits for it to close first.</summary>
        internal bool Playing => _active != null;
        public string MovieName => _active?.name ?? "";
        /// <summary>Lane B226: the name on the still card, and the card's box on the window (the panel's coordinates, from
        /// its top left) while it shows: for the self-check's reading of the card's picture.</summary>
        internal string CardName => _stillLabel.text;
        internal Rect CardBox => _stillBox.worldBound;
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
        private TextureVideo _textureVideo = null!;
        private AudioSource _sound = null!;
        private PanelSettings _settings = null!;
        private VisualElement _back = null!, _fade = null!;
        private Image _image = null!;
        /// <summary>Lane B11: the pillarbox fill, the same frame stretched over the whole window, darkened (behind the picture).</summary>
        private Image _fill = null!;
        /// <summary>The fill's tint: dark enough that the 16:9 picture stays the picture, light enough to read as light.</summary>
        internal static readonly Color FillTint = new(0.30f, 0.30f, 0.30f, 1f);
        /// <summary><c>--movie-fill=off</c>: plain black bars, as before lane B11; default is smooth blurred fill.</summary>
        internal static readonly MovieFillMode FillMode = MovieSideFill.ParseMode(GameSettings.Arg("movie-fill"));
        internal static readonly bool FillOn = FillMode != MovieFillMode.Off;
        /// <summary>Lane B155: progressive downsample + separable Gaussian blur + cubic upsample/dither for movie bars.</summary>
        private MovieSideFill? _sideFill;
        internal MovieSideFill SideFill => _sideFill ??= new MovieSideFill();
        private int _panelW, _panelH;
        /// <summary>The stock file's one ask (lane B226: never two reads of one file at a time): null when none goes on, set
        /// until its thread has ended even when the view told it to (<see cref="StopRead"/>). The ask itself
        /// (<see cref="StockAsk"/>) is the thread's and the view's; the task touches nothing else of the view.</summary>
        private Task<StockImport>? _stock;
        private StockAsk? _ask;
        /// <summary>The view told the ask to end: its answer is dropped, and the file asked for again once its thread has ended.</summary>
        private bool _stockStopped;
        /// <summary>When the stock file may be asked for: one ask at a time (<see cref="OneAsk"/>).</summary>
        private readonly OneAsk _asks = new();
        /// <summary>The ask's read as last seen while it goes on (polled each update).</summary>
        private MovieReadProgress _read;
        private AudioReplacements.Movie? _replacement;
        private bool _visible, _failed, _requested, _muted;
        /// <summary>The movie speed cap has been logged (once a run).</summary>
        private static bool _capLogged;
        /// <summary>A skip was asked for this open: the picture stays black and the movie muted until Close.</summary>
        private bool _skipping;
        private bool _ahead;
        private readonly HeardPace _heardPace = new();
        private int _revision = -1;
        private readonly SeekGate _seek = new();
        private double _prepareDeadline;
        // lane B223 (movie-black): when the open movie began, when its stock file was asked for and came, and when
        // the decoder was ready and the picture first showed (seconds from the begin): the trace and the checks
        // name the slow stage, where the owner's log of a movie that stayed black named none
        private double _openedAt, _stockAt, _stockTook = -1, _preparedAfter = -1, _pictureAfter = -1;
        /// <summary>The last movie's first picture, seconds after its open (kept past <see cref="Close"/>, for the checks).</summary>
        internal static double LastPictureAfter = -1;
        /// <summary>Lane B226: the last movie's stock asks, reads the view ended, stills the picture stood, and its still (kept
        /// past <see cref="Close"/>, for the checks).</summary>
        internal static int LastStockAsks, LastStockStops, LastStalls;
        internal static double LastStillAfter = -1, LastStillFor;
        internal static StillKind LastStill;
        /// <summary>Lane B226: a stock file's read that brought no byte for this many running seconds has stopped (a slow one
        /// brings a 64 KiB block many times a second; the owner's of 2026-12-10 took 24 s for 74 MB): it is ended and the file
        /// asked for again, once. A read that keeps bringing bytes is left alone, however long it takes.</summary>
        internal const double ImportLimit = 4;
        /// <summary>Lane B226: the decoder must bring a new frame at least this often, in the movie's running seconds. Every
        /// stock movie is 29.97 fps: the longest gap between two frames of any of the 89 (95 with the soundless texture
        /// videos) is 33.4 ms, measured from their timestamps (none over 100 ms). Two seconds is sixty frames of one, and
        /// twice a seek's longest flight (SeekGate.InFlight, 1 s), which holds the picture while it lasts.</summary>
        internal const double FrameStallLimit = 2;
        /// <summary>Lane B226: the card with the movie's name shows this many running seconds after the movie began without a
        /// frame of it to show (a movie whose picture comes at once shows no still). A frame kept from the picture shows
        /// at once when the picture goes.</summary>
        internal const double StillShowsAfter = LatePictureSeconds;
        /// <summary>Lane B226: the frame kept for the still is renewed this often while the picture plays (running seconds).</summary>
        private const double StillEvery = .5;
        /// <summary>Lane B223: a decoder that has started must give its first frame this many movie seconds after, or it
        /// is started again, at most <see cref="MaxRestarts"/> times.</summary>
        internal const double FirstFrameLimit = 3;
        /// <summary>Lane B223: how often the decoder may be started again.</summary>
        internal const int MaxRestarts = 2;
        /// <summary>Lane B223: a movie this many running seconds in with no picture shown is ended, as one whose
        /// file cannot be decoded is: the game goes on, nobody looks at a black screen.</summary>
        internal const double NoPictureLimit = 10;
        private const double SayAfter = 3, SayEvery = 5;
        /// <summary>The self-check's faults (<c>--movie-import-delay</c>, <c>--movie-no-watch</c>,
        /// <c>--movie-hold-first-frame</c>; <c>docs/dev-tools.md</c>, <c>--selftest-movie-close</c>) act only in a run of
        /// that check: never in a player's own run, whatever its command line says (lane B223's review).</summary>
        private static readonly bool CloseCheck = GameSettings.Flag("selftest-movie-close");
        private static readonly double ImportDelay = CloseCheck ? GameSettings.Float("movie-import-delay", 0) : 0;
        private static readonly double FirstFrameFault = CloseCheck ? GameSettings.Float("movie-hold-first-frame", 0) : 0;
        /// <summary>Lane B226's faults, for that check alone: <c>--movie-slow-import=S</c> a stock read that brings its bytes
        /// slowly for S seconds (the ask's thread holds the file back and counts its bytes growing), <c>--movie-stall-frame=S[:E]</c>
        /// a decoder that brings no frame from S running seconds into the movie to E (to its end without E),
        /// <c>--movie-refuse-end</c> a game that does not end the movie when the watch asks, and
        /// <c>--movie-import-on-pool</c> the stock file asked for on the shared thread pool, as before lane B223.</summary>
        private static readonly double SlowImport = CloseCheck ? GameSettings.Float("movie-slow-import", 0) : 0;
        private static readonly (double From, double Until) FrameStallFault = CloseCheck
            ? ParseSpan(GameSettings.Arg("movie-stall-frame")) : (0, 0);
        private static readonly bool RefuseEnd = CloseCheck && GameSettings.Flag("movie-refuse-end");
        private static readonly bool ImportOnPool = CloseCheck && GameSettings.Flag("movie-import-on-pool");
        /// <summary><c>S</c>, or <c>S:E</c>: seconds of a span and its end (0: open).</summary>
        internal static (double From, double Until) ParseSpan(string? text)
        {
            if (string.IsNullOrEmpty(text)) return (0, 0);
            string[] parts = text.Split(':');
            bool ok = double.TryParse(parts[0], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double from);
            return ok ? (from, parts.Length > 1 && double.TryParse(parts[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double until) ? until : 0) : (0, 0);
        }
        private string? _stockPath;
        /// <summary>Lane B223: the present source's picture has come (set in <see cref="FirstPicture"/>, cleared with the
        /// picture in <see cref="ClearPicture"/>): until then the movie is watched (<see cref="NoPictureWatch"/>).</summary>
        private bool _everPicture;
        private readonly NoPictureWatch _watch = new();
        /// <summary>Lane B226: the picture is watched for standing still (<see cref="StallWatch"/>), and when it stands the
        /// last seek was issued (wall time; a seek holds the picture up to <see cref="SeekGate.InFlight"/>).</summary>
        private readonly StallWatch _stall = new();
        /// <summary>Lane B226: the wall time of the last seek asked for, and negative infinity again once the decoder
        /// reported it landed or the picture was cleared: <see cref="SeekInFlight"/>.</summary>
        private double _seekAt = double.NegativeInfinity;
        /// <summary>Lane B226: the still card's colours, the game's own panel look, as bytes through <see cref="Color32"/>.
        /// They must not go into <c>new Color(r, g, b)</c> as they are: that one takes floats from 0 to 1 and clamps each
        /// to 1, which made the card white with white writing (the lead's reading of the lane's first pictures).</summary>
        internal static readonly Color CardBack = new Color32(13, 36, 45, 242);
        /// <summary>The card's lighter top edge.</summary>
        internal static readonly Color CardTop = new Color32(0x84, 0xc8, 0xba, 255);
        /// <summary>The card's other three edges.</summary>
        internal static readonly Color CardSide = new Color32(0x42, 0x6a, 0x70, 255);
        /// <summary>The movie's name on the card.</summary>
        internal static readonly Color CardText = new Color32(0xf4, 0xf5, 0xec, 255);
        /// <summary>Lane B226: the still: the movie's last decoded frame (kept while the picture plays, at most twice a second),
        /// when it showed, and for how long of the movie's running time.</summary>
        private Image _stillImage = null!;
        private VisualElement _stillCard = null!, _stillBox = null!;
        private Label _stillLabel = null!;
        private RenderTexture? _stillRt;
        private double _stillKeptAt = double.NegativeInfinity, _stillAfter = -1, _stillFor, _stillInto;
        private bool _stillShown;
        /// <summary>The still that showed in this movie (Frame once a frame did, else Card; None: none did).</summary>
        private StillKind _stillEver;
        private double _traceAt;
        private double _endedAt;
        private readonly FadeRing _fades = new();
        /// <summary>When a movie the game ended stops playing out its last frames (0: not ending).</summary>
        private double _tailUntil;
        private const double SecondsPerFrame = 1001.0 / 30000;
        private readonly RateMeter _rate = new();
        /// <summary>The movie time (seconds) the picture should show, from the last update; for the self-test.</summary>
        internal double TargetTime { get; private set; }
        /// <summary>For the checks: the movie sound heard (seconds) and the rate it is heard at, as the follower last used them.</summary>
        internal double HeardForTest { get; private set; }
        internal double HeardRateForTest { get; private set; }
        /// <summary>The decoder's frame minus <see cref="TargetTime"/> in movie seconds, both from the last update (0 before
        /// the first frame); for the self-test.</summary>
        internal double ShownLead { get; private set; }
        /// <summary>Decoder seeks since start, and the wall seconds the last one at another speed took; for the self-test.</summary>
        internal int Seeks { get; private set; }
        internal double LastSeekTook => _seek.LastTook;
        /// <summary>Movie seconds the picture is held behind the game's movie frame for its sound (the heard sound's clock),
        /// from the last update; for the self-test.</summary>
        internal double HeardBehind { get; private set; }
        /// <summary>For the checks: the picture is held (a frame ahead of the heard sound), and how many holds so far.</summary>
        internal bool HoldingForTest => _ahead;
        internal int HoldsForTest { get; private set; }
        private float _master = 1;
        private MovieUpscaler? _upscaler;
        internal MovieUpscaler Upscaler => _upscaler ??= new MovieUpscaler();
        // lane B119 (movie-fsr3): live 30 -> 60 fps interpolation at 720p before FSR 1 upscaling
        private MovieFrameGenerator? _frameGen;
        internal MovieFrameGenerator FrameGen => _frameGen ??= new MovieFrameGenerator();
        private readonly MidpointSchedule _midpoint = new();
        private readonly FrameBudgetGuard _fgBudget = new();
        private long _lastFgVideoFrame = -1;
        private bool _fgHasIngested;
        private bool _fgWasActive;
        private bool _fgBudgetLogged;
        private MovieClipRecorder? _clipRecorder;
        private string? _clipDir;
        /// <summary>Movie time (seconds) actually displayed on screen this frame (tracks midpoint when FG is active).</summary>
        internal double ShownMovieTime { get; private set; }
        /// <summary>True when the frame currently shown on screen was generated by FSR 3.</summary>
        internal bool LastFrameGenerated { get; private set; }
        /// <summary>Source decoder frame behind the picture currently shown on screen.</summary>
        internal long LastShownSourceFrame { get; private set; } = -1;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install() => new GameObject("MovieView").AddComponent<MovieView>();

        private void Awake()
        {
            Instance = this;
            _textureVideo = TextureVideo.Create(transform);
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
            _settings.scaleMode = PanelScaleMode.ConstantPixelSize;
            _settings.sortingOrder = FFXU.Runtime.UI.PanelSortOrder.Movie; // above world, below the game's messages and UI
            var document = gameObject.AddComponent<UIDocument>();
            document.panelSettings = _settings;
            var root = document.rootVisualElement;
            root.pickingMode = PickingMode.Ignore;
            root.style.flexGrow = 1;
            _back = Cover(root);
            _back.style.backgroundColor = Color.black;
            _back.style.alignItems = Align.Center;
            _back.style.justifyContent = Justify.Center;
            // lane B11 / B155: beside a 16:9 movie on a wider (or taller) window, a soft, blurred, darkened continuation
            // of the movie's own frame behind the bars rather than hard black.
            _fill = new Image { scaleMode = ScaleMode.ScaleAndCrop, pickingMode = PickingMode.Ignore, tintColor = FillMode == MovieFillMode.Legacy ? FillTint : Color.white };
            _fill.style.position = Position.Absolute;
            _fill.style.left = _fill.style.top = _fill.style.right = _fill.style.bottom = 0;
            _fill.style.display = DisplayStyle.None;
            _back.Add(_fill);
            _image = new Image { scaleMode = ScaleMode.StretchToFill, pickingMode = PickingMode.Ignore };
            _back.Add(_image);
            // lane B226: what shows while the movie has no picture: its last decoded frame, else a dark card with its
            // name (the game's own panel look, ffxu.uss .ui-panel), under the game's fade, as the picture is
            _stillImage = new Image { scaleMode = ScaleMode.StretchToFill, pickingMode = PickingMode.Ignore };
            _stillImage.style.display = DisplayStyle.None;
            _back.Add(_stillImage);
            _stillCard = Cover(_back);
            _stillCard.style.alignItems = Align.Center;
            _stillCard.style.justifyContent = Justify.Center;
            _stillCard.style.display = DisplayStyle.None;
            // the card's colours are bytes through Color32 (CardBack and the others): in the float constructor each of
            // them clamps to 1, which made a white card with white writing
            _stillBox = new VisualElement { pickingMode = PickingMode.Ignore };
            _stillBox.style.paddingTop = _stillBox.style.paddingBottom = 16;
            _stillBox.style.paddingLeft = _stillBox.style.paddingRight = 36;
            _stillBox.style.backgroundColor = CardBack;
            _stillBox.style.borderTopWidth = 3;
            _stillBox.style.borderTopColor = CardTop;
            _stillBox.style.borderLeftWidth = _stillBox.style.borderRightWidth = _stillBox.style.borderBottomWidth = 1;
            _stillBox.style.borderLeftColor = _stillBox.style.borderRightColor = _stillBox.style.borderBottomColor = CardSide;
            _stillBox.style.borderTopLeftRadius = _stillBox.style.borderTopRightRadius = _stillBox.style.borderBottomRightRadius = 4;
            _stillBox.style.borderBottomLeftRadius = 12;
            _stillLabel = new Label { pickingMode = PickingMode.Ignore };
            _stillLabel.style.fontSize = 26;
            _stillLabel.style.marginTop = _stillLabel.style.marginBottom = 0;
            _stillLabel.style.color = CardText;
            _stillLabel.style.unityTextAlign = TextAnchor.MiddleCenter;
            _stillBox.Add(_stillLabel);
            _stillCard.Add(_stillBox);
            _fade = Cover(_back);
            _back.style.display = DisplayStyle.None;
            root.RegisterCallback<GeometryChangedEvent>(e => Resize(e.newRect.width, e.newRect.height));
            _clipDir = GameSettings.Arg("movie-clip");
            LiveLook.Changed += OnLookChanged;
            MovieFrameGenRuntime.Changed += OnFrameGenModeChanged;
#if !UNITY_EDITOR
            // lane B229: the window's close and a stop signal end the player through the same way as the game's own Quit
            // (the Editor's Play mode has no window close to refuse: its Application.Quit does nothing)
            Application.wantsToQuit += WantsToQuit;
            Application.logMessageReceived += OnLogLine;
#endif
        }

        private void OnLookChanged(bool classic)
        {
            if (classic) ReleaseFrameGen();
        }

        private void OnFrameGenModeChanged(MovieFrameGenMode mode)
        {
            if (mode == MovieFrameGenMode.Off) ReleaseFrameGen();
        }

        private void ResetFrameGenHistory()
        {
            _frameGen?.ResetHistory();
            _midpoint.Reset();
            _lastFgVideoFrame = -1;
            _fgHasIngested = false;
            LastFrameGenerated = false;
        }

        private void ReleaseFrameGen()
        {
            if (_image != null && _frameGen != null
                && (_image.image == _frameGen.PreviousFrame
                    || _image.image == _frameGen.CurrentFrame
                    || _image.image == _frameGen.InterpolatedFrame))
            {
                LivePicture.Show(_image, _video != null && _video.isPrepared ? _video.texture : null); // lane B471: through the one door
            }
            _frameGen?.ReleaseWorkingRts();
            _midpoint.Reset();
            _lastFgVideoFrame = -1;
            _fgHasIngested = false;
            _fgWasActive = false;
            LastFrameGenerated = false;
        }

        private static VisualElement Cover(VisualElement parent)
        {
            var v = new VisualElement { pickingMode = PickingMode.Ignore };
            v.style.position = Position.Absolute;
            v.style.left = v.style.top = v.style.right = v.style.bottom = 0;
            parent.Add(v);
            return v;
        }

        /// <summary>Lane B11: bars of at least 2 px on a side (a window that isn't 16:9) get the fill.</summary>
        internal static bool NeedsFill(float width, float height, Vector2Int picture) =>
            width - picture.x >= 4 || height - picture.y >= 4;

        private void Resize(float width, float height)
        {
            _panelW = Mathf.RoundToInt(width);
            _panelH = Mathf.RoundToInt(height);
            var size = UpscaleSettings.MovieTargetSize(_panelW, _panelH);
            _image.style.width = _stillImage.style.width = size.x;
            _image.style.height = _stillImage.style.height = size.y;
            bool showFill = FillOn && NeedsFill(width, height, size);
            _fill.style.display = showFill ? DisplayStyle.Flex : DisplayStyle.None;
            if (!showFill)
            {
                LivePicture.Show(_fill, null);
                _sideFill?.ReleaseWorkingRts();
            }
            else
            {
                _sideFill?.InvalidateCache();
            }
        }

        /// <summary>Lane B435: the Luca Theater's movie-sphere room (map 184, <c>lchb12</c>). Its films end on the game's
        /// own cancel and the engine refuses to skip them: no "Skip FMV" is offered there.</summary>
        internal const int TheaterMap = 184;
        /// <summary>Lane B435: the engine refused to skip the film that is on; the button stays away for the rest of it.</summary>
        internal bool SkipRefused { get; private set; }
        /// <summary>Lane B435: a film of the Luca Theater is on (the game ends it on cancel).</summary>
        internal bool TheaterMovie =>
            IsActive && GameHost.Instance is { } host && host.View.Current.World.Map == TheaterMap;

        /// <summary>Asks the game to skip the movie playing. The picture goes (black until the game ends the movie) and
        /// its sound with it, in this frame: the native side stops reading the movie's sound and drops the mixed sound not
        /// yet played; only what Unity's own DSP buffer already holds still plays out. False when the movie cannot be
        /// skipped (none, over, or forbidden here).</summary>
        public bool Skip() => Skip(false);

        /// <summary><see cref="Skip"/>; <paramref name="byWatch"/> true when the watch ends a movie that gave no picture (the
        /// check's <c>--movie-refuse-end</c> stands for a game that refuses that).</summary>
        private bool Skip(bool byWatch)
        {
            if (_game == null || _active == null || _skipping || _active.player != Playback.player
                || _active.seq != Playback.seq || !Playback.playing || Playback.ended) return false;
            if (byWatch && RefuseEnd) return false;
            if (!_game.RequestMovieSkip(_active.player, _active.seq)) { SkipRefused = true; return false; }
            _skipping = true;
            SkipPressFrame = SkipPictureFrame = Time.frameCount;
            Black();
            return true;
        }

        private void LateUpdate()
        {
            // lane B229: the player asked to quit itself two frames ago and still runs (another hook refused it): a quit
            // asked from outside is judged again from now, with a movie or without (its review: the line stood behind the
            // movie's own return below, so after a quit over a movie, which closes it, it never ran)
            if (_quitThrough && !OwnQuitBeingAsked(_quitFrame, Time.frameCount)) _quitThrough = false;
            var host = GameHost.Instance;
            var game = host?.Game;
            if (game != _game)
            {
                Close();
                _textureVideo.Close("game changed");
                _game = game;
            }
            if (game == null || !game.IsRunning) { if (_active != null) Close(); _textureVideo.Close("game stopped"); return; }
            foreach (var e in game.MovieEvents())
            {
                // lane B163: the soundless *_480 texture videos play on room geometry, not over the screen: the effect
                // pass draws them (TextureVideo), and a close for their player goes there too
                if (e.opened && TextureVideo.IsTextureVideo(e.name)) { _textureVideo.Open(game, e); continue; }
                if (!e.opened) _textureVideo.Closed(e.player);
                if (e.opened)
                {
                    Close();
                    _active = e;
                    SkipRefused = false;
                    _revision = -1;
                    _openedAt = Time.realtimeSinceStartupAsDouble;
                    _quitAttempts = 0; // lane B229: the quits from outside are counted per movie
                    QuitFromOutside = false;
                    Debug.Log($"ffx: movies: opened {e.name} (open {e.seq})");
                }
                else if (!e.opened && e.player == _active?.player) Close();
            }
            if (_active == null) return;
            if (_quitting) return; // lane B226: no other seek is asked for while the player quits over this movie
            Playback = game.MovieState();
            var state = Playback;
            if ((GameSettings.Flag("selftest-movie") || GameSettings.Flag("movie-trace")) && Time.realtimeSinceStartupAsDouble > _traceAt)
            {
                _traceAt = Time.realtimeSinceStartupAsDouble + 1;
                Debug.Log($"ffx: movie trace: native player={state.player:x}/{_active.player:x} open={state.seq}/{_active.seq} id={state.id} frame={state.frame} playing={state.playing} paused={state.paused} ended={state.ended} skip pending={state.skip_pending} applied={state.skip_applied} unity prepared={_video.isPrepared} frame={_video.frame} playing={_video.isPlaying} visible={_visible} behind={HeardBehind * 1000:F0}ms; open {OpenFor:F1} s ago; heard {HeardForTest:F2} s at ×{HeardRateForTest:G}, picture target {TargetTime:F2} s, decoder time {_video.time:F2} s at ×{_video.playbackSpeed:G}, behind {HeardBehind * 1000:F0} ms; {Stages()}; {ThreadPoolWorkers()}");
            }
            double clock = Time.realtimeSinceStartupAsDouble;
            _watch.Look(state.frame, clock, BackgroundPower.State != WindowState.Hidden); // lane B223: the movie's running time
            if (GoneFromGame(_active.player, _active.seq, state.player, state.seq, ref _goneSince, clock))
            {
                // lane B42: the game's movie is another one or none, and no close came for ours (a lost or filtered
                // event): the view would stand over the game for good, its last frame (or black) on top
                Debug.Log($"ffx: movies: {MovieName} (player {_active.player:x}, open {_active.seq}) is no longer the game's movie (player {state.player:x}, open {state.seq}, playing {state.playing}); closing the view");
                Close();
                return;
            }
            if (_goneSince >= 0) return;
            if (_skipping && (state.ended || !state.playing))
            {
                // Skipped: black until the script terminates the player (its event closes the view above), at most 2 s.
                if (_endedAt == 0) _endedAt = Time.realtimeSinceStartupAsDouble;
                else if (Time.realtimeSinceStartupAsDouble - _endedAt > 2) Close();
                return;
            }
            // lane B42: a movie the game stopped before its picture came up (the decoder not prepared, a long unfocused
            // pause) closes too, after the same grace: the black backdrop must not outlive the game's movie
            if (!state.playing && !_visible && !_skipping
                && GoneFromGame(_active.player, _active.seq, 0, 0, ref _stoppedSince, Time.realtimeSinceStartupAsDouble))
            {
                Debug.Log($"ffx: movies: the game stopped {MovieName} before its picture showed; closing the view");
                Close();
                return;
            }
            if (state.playing) _stoppedSince = -1;
            if (state.ended || (!state.playing && _visible))
            {
                // The picture follows the heard sound, which is still in the queue when the game ends the movie: its last
                // frames play out with it (at most what was behind, in wall seconds), then the view closes.
                if (_tailUntil == 0 && _visible && !_failed && !_skipping && _video.isPlaying)
                    _tailUntil = Time.realtimeSinceStartupAsDouble + EndTail(HeardBehind, _rate.Rate);
                bool atLast = _video.frameCount > 0 && _video.frame >= (long)_video.frameCount - 1;
                if (_tailUntil > 0 && Time.realtimeSinceStartupAsDouble < _tailUntil && !atLast) return;
                Close();
                return;
            }
            if (_skipping)
            {
                // The native side refused the request it had accepted (the movie forbids skips): picture and sound back.
                if (state.skip_rejected && !state.skip_pending && !state.skip_applied)
                {
                    Debug.LogWarning($"ffx: movies: the skip of {MovieName} was refused; playing on");
                    SkipRefused = true; // lane B435: the button does not offer a second time in this film
                    _skipping = false;
                    _back.style.display = DisplayStyle.None;
                    _revision = -1;
                    _requested = false;
                }
                else return;
            }
            // The opening story movie is part of the story, not of the start-up "intro": the owner's "Skip intro" left
            // the Otherworld match unseen (2026-12-04). Only runs that end themselves (checks, devsaves) skip it now.
            if (state.playing && (FfxuKeys.PressedFree(GameHost.Instance, FfxuAction.SkipMovie)
                || UI.IntroSkipRules.PadMovieSkipPressed(GameHost.Instance, Gamepad.current)
                || (state.id == OpeningMovieId && SkipsOpening)) && Skip()) return;
            if (_failed)
            {
                // No picture to show: end the movie as soon as the game allows (retried each frame until it does). Until it
                // does the still shows (lane B226: a movie the game lets nobody end must not stand black)
                PresentStill();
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
            // lane B226: the one ask for the stock file. Its read is looked at as it goes on (its bytes tell a slow read
            // from a lost one); over, it brings the file, or is asked for again: when the view ended it, or when it failed
            // once (a read that fails twice ends the movie, as one that cannot be decoded does)
            if (_stock != null)
            {
                _read = ReadProgress();
                if (_stock.IsCompleted)
                {
                    bool stopped = _stockStopped;
                    string? path = _stock.IsCompletedSuccessfully ? _stock.Result.Path : null;
                    string why = stopped ? "" : _stock.Exception?.GetBaseException().Message ?? "the cache has no file";
                    if (!stopped)
                    {
                        _read = ReadProgress(); // the read's last count (a file in the cache counts whole at its end)
                        _stockTook = Math.Max(0, Time.realtimeSinceStartupAsDouble - _stockAt);
                    }
                    bool gotFile = false, again = false;
                    if (_replacement == null)
                    {
                        if (!stopped && path != null && File.Exists(path))
                        {
                            gotFile = true;
                            _stockPath = path;
                            if (_stockTook >= LatePictureSeconds)
                                Debug.LogWarning(FormattableString.Invariant($"ffx: movies: {MovieName}: its stock file came after {_stockTook:F1} s ({ReadText(_read)}; {ThreadPoolWorkers()})"));
                            Prepare(null, path, false);
                        }
                        else if (stopped || _watch.AskAgain())
                        {
                            if (!stopped) Debug.LogWarning($"ffx: movies: {MovieName}: its stock file's read failed ({why}); asking for it again on a thread of its own ({ThreadPoolWorkers()})");
                            again = true;
                        }
                        else
                        {
                            Debug.LogWarning($"ffx: movies: {MovieName} is unavailable in the local cache ({why}), its file asked for twice; ending the movie");
                            _failed = true;
                        }
                    }
                    _stock = null;
                    _stockStopped = false;
                    _ask = null;
                    if (gotFile) _asks.Satisfied();
                    else _asks.Ended(again);
                }
            }
            AskStock();
            WatchAsk(); // lane B347: a movie whose file nobody reads is asked for it anyway
            // lane B223: the game's movie plays on while FFXU's picture is missing, so every stage that can stand
            // without one is watched (NoPictureWatch); a hidden window is left alone (its picture is not wanted now)
            if (!_skipping && !_failed && state.playing && !_everPicture && BackgroundPower.State != WindowState.Hidden)
            {
                var step = CloseCheck && GameSettings.Flag("movie-no-watch") ? NoPictureStep.None
                    : _watch.Tick(_stock != null, _read.Done, _video.isPrepared, clock);
                double into = _watch.Into;
                if ((step & NoPictureStep.Say) != 0)
                    Debug.LogWarning($"ffx: movies: {MovieName}: no picture {into:F0} s into the movie ({Stages()}; the decoder {(DecoderPlaying ? "playing" : "stopped")}; {StillText()})");
                if ((step & NoPictureStep.StopRead) != 0)
                {
                    StockStops++;
                    Debug.LogWarning($"ffx: movies: {MovieName}: its stock file's read brought no byte for {ImportLimit:F0} s, {into:F0} s into the movie ({Stages()}; {ThreadPoolWorkers()}); ending that read, to ask for the file again once it has ended");
                    StopRead();
                }
                if ((step & NoPictureStep.RestartDecoder) != 0)
                {
                    Debug.LogWarning($"ffx: movies: {MovieName}: the decoder gave no first frame {FirstFrameLimit:F0} s after it started; starting it again with {(_replacement != null ? "the replacement" : "the stock file")} ({_watch.Restarts} of {MaxRestarts}; {Stages()})");
                    RestartDecoder();
                }
                if ((step & NoPictureStep.GiveUp) != 0 && GiveUp(into)) return;
            }
            PresentStill();
            if (!_video.isPrepared && _prepareDeadline > 0 && Time.realtimeSinceStartupAsDouble >= _prepareDeadline)
                OnError(_video, "decoder did not prepare within 10 seconds");
            if (_failed || !_video.isPrepared || !state.playing) return;
            if (_preparedAfter < 0) _preparedAfter = clock - _openedAt;
            // the self-check's stand-in for a decoder that is started and gives no first frame (--movie-hold-first-frame):
            // started, as the watch counts it, and no frame (lane B223's review: the restart had never run live)
            if (HoldsFirstFrame)
            {
                if (_video.isPlaying) _video.Pause();
                if (_watch.StartedAt < 0) _watch.Started();
                return;
            }
            bool paused = state.paused || host?.View.Current?.World.Paused == true || game.IsPaused;
            // The stock movie's sound comes through the game's mix (the native queue, the time-stretch, Unity's DSP
            // buffer): the heard sound is the picture's clock (B18), so lip-sync holds by construction whatever the
            // game's speed does. A replacement with its own soundtrack is Unity's sound: the game's frame as it is.
            // the speed the game runs at (a full-screen movie may cap the one asked for)
            double speed = game.RunningSpeed;
            if (!_capLogged && speed < game.Speed - 1e-6)
            {
                _capLogged = true;
                Debug.Log(FormattableString.Invariant($"ffx: movies: {MovieName} plays at most at ×{speed:G} (asked ×{game.Speed:G}): the picture keeps lip sync up to there"));
            }
            double now = Time.realtimeSinceStartupAsDouble;
            double measured = _rate.Observe(state.frame, now, paused, speed);
            bool ownSound = _replacement?.ReplaceSound == true && _video.audioTrackCount > 0;
            double heard = FfxGame.MovieHeard(out double heardRate);
            // the stock movie's sound is the clock (B18): the decoder follows it at every speed, at the rate it is heard
            bool onSound = !ownSound && heard >= 0 && _video.canSetPlaybackSpeed;
            double heardPace = _heardPace.Observe(heard, now, paused);
            if (onSound && heardPace > 0) heardRate = heardPace;
            bool follow = (speed != 1 || onSound) && _video.canSetPlaybackSpeed;
            AudioSettings.GetDSPBufferSize(out int dspFrames, out int dspBuffers);
            double dsp = (double)dspFrames * dspBuffers / Math.Max(1, AudioSettings.outputSampleRate);
            double gameTime = state.frame * SecondsPerFrame;
            var (time, rate) = SoundClock(gameTime, ownSound, heard, dsp, heardRate, measured);
            HeardBehind = ownSound || heard < 0 ? 0 : Math.Max(0, gameTime - time);
            double last = _video.length > 0 ? Math.Max(0, _video.length - 1 / Math.Max(1, _video.frameRate)) : 0;
            if (_active.looping && _video.length > 0) time %= _video.length;
            else if (_video.length > 0) time = Math.Min(time, last);

            // lane B119 (movie-fsr3): Remastered-only, 1x speed only. Interpolation buffers 1 source frame (33.4 ms),
            // so advance the decoder target by +1 source frame to keep the shown picture locked to the heard sound clock.
            var fgMode = MovieFrameGenRuntime.Effective;
            bool fgGpuSupported = fgMode != MovieFrameGenMode.Off && !LiveLook.Classic && MovieFrameGenResources.IsSupported;
            bool seekInFlight = _seek.IsInFlight(now);
            bool fgEligible = MovieFrameGenSettings.ShouldGenerate(
                LiveLook.Classic, fgMode, speed, paused, seekInFlight,
                fgGpuSupported, budgetFallback: false, sourceFrameRate: _video.frameRate);
            bool fgActive = fgEligible && !_fgBudget.FallbackActive;

            if (fgMode == MovieFrameGenMode.Off || LiveLook.Classic)
            {
                if (_frameGen != null && _frameGen.HasAllocatedResources) ReleaseFrameGen();
                else if (_fgWasActive) ResetFrameGenHistory();
            }
            else if (!fgActive && _fgWasActive)
            {
                // Transient pause or seek keeps RTs resident to avoid GPU allocation thrash; speed != 1x or budget fallback frees them.
                if (paused || seekInFlight) ResetFrameGenHistory();
                else ReleaseFrameGen();
            }
            _fgWasActive = fgActive;

            double fgLead = MovieFrameGenSettings.DecoderLeadSeconds(fgActive, _video.frameRate);
            double decoderTarget = time + fgLead;
            if (_active.looping && _video.length > 0) decoderTarget %= _video.length;
            else if (_video.length > 0) decoderTarget = Math.Min(decoderTarget, last);

            // Start decoding before seeking. On Linux, setting time before the first frame
            // can leave the player prepared/playing indefinitely with frame == -1.
            double lead = _video.frame >= 0 ? _video.time - decoderTarget : 0;
            if (follow && _active.looping && _video.length > 0)
                lead -= Math.Round(lead / _video.length) * _video.length;
            TargetTime = time;
            (HeardForTest, HeardRateForTest) = (heard, heardRate);
            // the check's stand-in for a decoder that brings no new frame mid-movie (--movie-stall-frame=S[:E]): from S to E
            // the decoder is held as a stalled one is, giving no frame and completing no seek (the view asks a decoder whose
            // time fell behind to seek, and one that does shows a new frame each time); started again, it brings no first
            // frame while the fault lasts
            bool stallFault = FrameStallFault.From > 0 && _watch.Into >= FrameStallFault.From
                && (FrameStallFault.Until <= 0 || _watch.Into < FrameStallFault.Until);
            if (!stallFault && _seek.Decide(_video.frame >= 0, _video.canSetTime, decoderTarget, lead, now, follow, paused, rate, _active.looping,
                    _video.length, last) is double to)
            {
                if (follow)
                    Debug.Log(FormattableString.Invariant($"ffx: movies: {MovieName} seeks from {_video.time:F2} s to {to:F2} s (game {time:F2} s) at {speed:G}×"));
                _video.time = to;
                Seeks++;
                _seekAt = now;
                lead = _video.time - decoderTarget;
                if (fgActive)
                {
                    ResetFrameGenHistory();
                    fgActive = false;
                }
            }
            float playbackSpeed = onSound ? FollowSpeed(rate, lead) : DecoderSpeed(follow, rate, lead);
            if (_video.canSetPlaybackSpeed && Math.Abs(_video.playbackSpeed - playbackSpeed) > .002f)
                _video.playbackSpeed = playbackSpeed;
            // A movie that does not loop holds its last frame: a VideoPlayer past its end would start over.
            bool atEnd = !_active.looping && _video.frameCount > 0 && _video.frame >= (long)_video.frameCount - 1;
            bool wasAhead = _ahead;
            _ahead = onSound ? HoldOnSound(_ahead, lead, _video.frameRate, rate) : HoldAhead(follow, _ahead, lead);
            if (_ahead && !wasAhead) HoldsForTest++;
            if (paused || atEnd || _ahead || stallFault) { if (_video.isPlaying) _video.Pause(); }
            else if (!_video.isPlaying) _video.Play();
            if (_watch.StartedAt < 0) _watch.Started();
            // lane B226: the picture, once up, must move on. A decoder that brings no new frame for FrameStallLimit s while
            // the movie plays and nothing of the view holds it (a pause, its last frame, a picture ahead of its sound) is
            // started again, and the movie ended when no picture comes: as one that gave no first frame is. A seek in flight
            // holds the watch for one seek's time at most (the gate's own), taken before this frame's own seek was decided
            if (_everPicture && BackgroundPower.State != WindowState.Hidden
                && _stall.Stalled(_video.frame, paused || atEnd || _ahead, seekInFlight, _watch.Into))
            {
                Stalled(_watch.Into);
                PresentStill(); // the kept frame takes the picture's place this frame
                return;
            }
            if (stallFault) return;
            if (_replacement?.ReplaceSound == true && _video.audioTrackCount > 0)
            {
                _master = (float)game.AudioHolds().master;
                _sound.volume = Mathf.Clamp01(_master) * _volume;
                Mute(true);
            }
            if (_video.texture != null && _video.frame >= 0)
            {
                Texture presentSource = _video.texture;
                long presentKey = _video.frame * 2;
                double shownTime = _video.frameRate > 0 ? _video.frame / _video.frameRate : 0.0;
                bool generated = false;
                long sourceFrame = _video.frame;
                bool capAllows60 = Application.targetFrameRate <= 0 || Application.targetFrameRate >= 50;

                if (fgActive)
                {
                    long vf = _video.frame;
                    bool isNew = vf != _lastFgVideoFrame;
                    bool consecutive = _lastFgVideoFrame >= 0 && vf == _lastFgVideoFrame + 1;
                    if (isNew)
                    {
                        _fgHasIngested = FrameGen.IngestSourceFrame(_video.texture, consecutive);
                        _lastFgVideoFrame = vf;
                    }
                    if (_fgHasIngested)
                    {
                        var dec = _midpoint.Update(vf, _video.frameRate, now, Time.unscaledDeltaTime, atEnd, true);
                        if (capAllows60 && !paused)
                        {
                            _fgBudget.Observe(Time.unscaledDeltaTime * 1000.0, _midpoint.LastPairMissedMidpoint, pairCompleted: isNew);
                            if (_fgBudget.FallbackActive && !_fgBudgetLogged)
                            {
                                _fgBudgetLogged = true;
                                Debug.LogWarning(_fgBudget.Latched
                                    ? "ffx: movie-fg: frame budget exceeded repeatedly; staying at plain 30 fps for this movie"
                                    : "ffx: movie-fg: frame budget exceeded; falling back to plain 30 fps");
                            }
                        }
                        if (dec.NeedsMidpointCompute)
                            FrameGen.GenerateMidpoint(fgMode);
                        presentSource = dec.Slot switch
                        {
                            MovieFrameSlot.Previous => (Texture?)FrameGen.PreviousFrame ?? _video.texture,
                            MovieFrameSlot.Midpoint => (Texture?)FrameGen.InterpolatedFrame ?? (Texture?)FrameGen.PreviousFrame ?? _video.texture,
                            _ => (Texture?)FrameGen.CurrentFrame ?? _video.texture,
                        };
                        presentKey = dec.DisplayKey;
                        shownTime = dec.ShownMovieTime;
                        generated = dec.IsGenerated;
                        sourceFrame = dec.SourceFrame;
                    }
                }
                else
                {
                    _midpoint.Update(_video.frame, _video.frameRate, now, Time.unscaledDeltaTime, atEnd, false);
                    if (fgEligible && _fgBudget.FallbackActive && capAllows60 && !paused)
                    {
                        _fgBudget.Observe(Time.unscaledDeltaTime * 1000.0, missedMidpoint: false, pairCompleted: false);
                        if (!_fgBudget.FallbackActive)
                        {
                            _fgBudgetLogged = false;
                            Debug.Log("ffx: movie-fg: frame times recovered; resuming 60 fps interpolation");
                        }
                    }
                }

                ShownMovieTime = shownTime;
                LastFrameGenerated = generated;
                LastShownSourceFrame = sourceFrame;
                ShownLead = _video.frame >= 0 && _video.frameRate > 0 ? Wrap(shownTime - time) : 0;

                LivePicture.Show(_image, Upscaler.Present(presentSource, presentKey, _active.seq, Screen.width, Screen.height, UpscalerRuntime.Effective)); // lane B471: through the one door
                if (_fill.style.display == DisplayStyle.Flex)
                {
                    int fw = _panelW > 0 ? _panelW : Screen.width;
                    int fh = _panelH > 0 ? _panelH : Screen.height;
                    _fill.tintColor = FillMode == MovieFillMode.Legacy || !MovieSideFill.BlurShaderSupported ? FillTint : Color.white;
                    LivePicture.Show(_fill, SideFill.Present(presentSource, presentKey, fw, fh, FillMode, FillTint));
                }
                if (!string.IsNullOrEmpty(_clipDir) && _image.image != null)
                {
                    _clipRecorder ??= new MovieClipRecorder(_clipDir!);
                    _clipRecorder.Capture(_image.image, shownTime, sourceFrame, generated, false, now);
                }
                _back.style.display = DisplayStyle.Flex;
                if (_stillShown) HideStill();
                if (!_visible) FirstPicture(clock);
                _visible = true;
                if (_stillRt == null || _watch.Into - _stillKeptAt >= StillEvery) KeepStill(_video.texture);
                // the game's fade follows its frame; shown at the picture's moment (behind it, the heard sound's clock), so a
                // fade-out never darkens before its frames
                if (Effects.EffectsRuntime.Instance?.Fade is { } fade)
                    _fade.style.backgroundColor = _fades.At(state.frame * SecondsPerFrame, time, fade.Colour);
            }
        }

        /// <summary>The movie time the picture shows and the rate it plays at. The stock movie's sound is a voice in the
        /// game's mix, so the picture follows the heard sound (the master clock): <paramref name="heard"/>, the movie
        /// seconds of it heard out of the native queue and the time-stretch (where its reads fell in the mix: not the
        /// game's movie frame, which follows the game's own picture decoder and drifts from the sound above 1×), less
        /// Unity's DSP buffer <paramref name="dsp"/> (wall seconds, played at the stretch's <paramref name="heardRate"/>);
        /// the picture plays at that rate too. Before the sound starts (<paramref name="heard"/> -2) the first frame
        /// waits for it, at most half a second behind the game. A movie with no sound track (-1) or a replacement with
        /// its own (<paramref name="ownSound"/>, Unity's sound) keeps the game's movie time <paramref name="game"/>, at
        /// the native movie's <paramref name="measured"/> rate. Movie seconds.</summary>
        internal static (double time, double rate) SoundClock(double game, bool ownSound, double heard, double dsp,
            double heardRate, double measured)
        {
            game = Math.Max(0, game);
            double rate = double.IsFinite(heardRate) && heardRate > 0 ? heardRate : 1;
            if (ownSound || !double.IsFinite(heard) || heard == -1) return (game, measured);
            if (heard < 0) return (Math.Max(0, game - .5), rate);
            return (Math.Max(0, heard - dsp * rate), rate);
        }

        /// <summary>Lane B223: what <see cref="NoPictureWatch.Tick"/> asks for now (<see cref="StopRead"/>: lane B226).</summary>
        [Flags]
        internal enum NoPictureStep : byte { None = 0, Say = 1, StopRead = 2, RestartDecoder = 4, GiveUp = 8 }

        /// <summary>
        /// Lane B223: watches the game's movie while FFXU's picture has not come. Time is the movie's running seconds
        /// (wall time while the game's movie frame moves: a pause or a hold takes none, and every game speed is the
        /// same), for the owner's movie of 2026-12-10 stood black for its whole length with the stock file's import and
        /// the decoder's first frame unwatched, and nothing in the log said which stood.
        /// <list type="bullet">
        /// <item>lane B226: the stock file's read is told slow from lost by its bytes. One that brought no byte for
        /// <see cref="ImportLimit"/> s has stopped: it is ended (<see cref="NoPictureStep.StopRead"/>) and the file asked
        /// for again, once (<see cref="AskAgain"/>: a read that fails is too). One that keeps bringing bytes is left
        /// alone, and the running seconds in which it brings them are not counted against the limit: a slow read is waited
        /// for, however long it takes (the still shows);</item>
        /// <item>the decoder started (prepared and told to play) and no first frame <see cref="FirstFrameLimit"/> s after:
        /// started again (<see cref="NoPictureStep.RestartDecoder"/>, at most <see cref="MaxRestarts"/> times) with what it
        /// plays (<see cref="SourceToStart"/>: the replacement when the movie has one, else the stock file);</item>
        /// <item><see cref="NoPictureLimit"/> s of a source with no picture: <see cref="NoPictureStep.GiveUp"/>, and
        /// then <see cref="EndOf"/>: a replacement gives way to the stock movie and every stage is watched again
        /// (<see cref="Again"/>), else the game is asked to end the movie (<see cref="EndDue"/>: at once, and again
        /// each second while it refuses). A movie the game lets nobody end keeps its view, which shows the picture if
        /// it still comes: the view is not left failed over it (the review of lane B223);</item>
        /// <item>a picture that goes while its movie plays (its source changes) is watched for again
        /// (<see cref="Again"/>), and (lane B226) one that stands still (<see cref="Stalled"/>);</item>
        /// <item>from 3 s in, <see cref="NoPictureStep.Say"/> every 5 s.</item>
        /// </list>
        /// Free of Unity objects, for the EditMode tests.
        /// </summary>
        internal sealed class NoPictureWatch
        {
            /// <summary>Two moves of the movie's frame further apart than this are a pause or a hold between them.</summary>
            internal const double StillAfter = 1;
            /// <summary>Seconds between two asks to end the movie once the limit is reached: the game may refuse one
            /// (a movie it lets nobody skip, a player not ready), and is asked again.</summary>
            internal const double AskAgainEvery = 1;

            /// <summary>How long the movie has run since it was opened (wall seconds in which its frame moved).</summary>
            internal double Into { get; private set; }
            /// <summary>The running seconds of the picture's present source: the movie's since its begin, or since the stock
            /// movie took a replacement's place (<see cref="Again"/>) or the picture stood still (<see cref="Stalled"/>).</summary>
            internal double Without => Into - _from;
            /// <summary>The source's seconds that count against <see cref="NoPictureLimit"/>: <see cref="Without"/> less those
            /// in which the stock file's read was bringing its bytes.</summary>
            internal double Tried => Without - _spared;
            /// <summary>The running seconds not counted against the limit (the stock read's progress).</summary>
            internal double Spared => _spared;
            /// <summary>When the decoder was started, in the movie's running seconds (-1: it is not started).</summary>
            internal double StartedAt { get; private set; } = -1;
            /// <summary>How many times the decoder was started again.</summary>
            internal int Restarts { get; private set; }
            /// <summary>Whether the stock file was asked for again (a stopped or failed read is asked for once).</summary>
            internal bool Retried { get; private set; }
            /// <summary>Whether the game refused to end the movie once it was asked.</summary>
            internal bool Refused { get; private set; }
            private double _from, _lastSaid = double.NegativeInfinity, _askedAt = double.NegativeInfinity, _movedAt;
            private double _lastInto, _spared, _grewAt = double.NegativeInfinity, _pictureAt = -1;
            private ulong _readDone;
            private long _lastFrame = long.MinValue;
            /// <summary>The present source's picture came (<see cref="Picture"/>) and did not go: <see cref="Tick"/> asks for nothing.</summary>
            private bool _pictured;

            /// <summary>What a start of the decoder plays: the movie's replacement when it has one, else the stock file
            /// (<paramref name="stockFile"/>: the view has its path); nothing before that came.</summary>
            internal static DecoderSource SourceToStart(bool replacement, bool stockFile) => replacement ? DecoderSource.Replacement
                : stockFile ? DecoderSource.Stock : DecoderSource.None;

            /// <summary>What the view does at the limit: a replacement that gave no picture gives way to the stock movie
            /// (as one that cannot be decoded does, <c>OnError</c>); else the game is asked to end the movie.</summary>
            internal static NoPictureEnd EndOf(bool replacement) => replacement ? NoPictureEnd.StockInstead : NoPictureEnd.AskTheGame;

            /// <summary>A look at the game's movie at its frame <paramref name="movieFrame"/> and the wall time
            /// <paramref name="now"/>: when the frame moved, the time since its last move counts, if that was within
            /// <see cref="StillAfter"/> and <paramref name="wanted"/> (the window is not hidden: its picture is wanted).</summary>
            internal void Look(long movieFrame, double now, bool wanted)
            {
                if (movieFrame == _lastFrame) return;
                if (wanted && _lastFrame != long.MinValue && now - _movedAt <= StillAfter) Into += Math.Min(now - _movedAt, .5);
                _movedAt = now;
                _lastFrame = movieFrame;
            }

            /// <summary>The decoder was told to play.</summary>
            internal void Started() => StartedAt = Into;

            /// <summary>The decoder was stopped: it is not started.</summary>
            internal void NotStarted() => StartedAt = -1;

            /// <summary>The stock file was asked for: its read has <see cref="ImportLimit"/> running seconds for its first byte,
            /// and as long again for every next one.</summary>
            internal void Asked()
            {
                _askedAt = Into;
                _grewAt = double.NegativeInfinity;
                _readDone = 0;
            }

            /// <summary>A read of the stock file is over without its file: true when it is to be asked for again (its first
            /// failure; a read the view ended was asked for again already, and counts).</summary>
            internal bool AskAgain()
            {
                if (Retried) return false;
                Retried = true;
                return true;
            }

            /// <summary>The picture came at <paramref name="into"/> (the view's FirstPicture): from here the watch asks for
            /// nothing until the picture goes (<see cref="Stalled"/>, <see cref="Again"/>), and the decoder may be started
            /// again twice for a picture that stands still.</summary>
            internal void Picture(double into)
            {
                _pictureAt = into;
                _pictured = true;
            }

            /// <summary>Lane B226: the picture stood still at <paramref name="into"/> (the movie's running seconds): it is
            /// lost, and the source is watched again from the still frame (<see cref="NoPictureLimit"/> from it ends the
            /// movie). True when the decoder is to be started again: not when it was started again <see cref="MaxRestarts"/>
            /// times since the picture last came (<see cref="Picture"/>) unless that picture then ran for
            /// <see cref="NoPictureLimit"/>, which starts the count over.</summary>
            internal bool Stalled(double into)
            {
                bool fresh = _pictureAt < 0 || into - _pictureAt >= NoPictureLimit;
                _from = Math.Max(0, into - FrameStallLimit);
                _spared = 0;
                _lastInto = Into;
                StartedAt = -1;
                _pictureAt = -1;
                _pictured = false;
                if (fresh) Restarts = 0;
                else if (Restarts >= MaxRestarts) return false;
                Restarts++;
                return true;
            }

            /// <summary>A new movie: everything is watched again.</summary>
            internal void Reset()
            {
                Into = 0; StartedAt = -1; Restarts = 0; Retried = Refused = false;
                _lastSaid = _askedAt = double.NegativeInfinity;
                _from = _movedAt = 0; _lastFrame = long.MinValue;
                _spared = _lastInto = 0; _readDone = 0;
                _grewAt = double.NegativeInfinity; _pictureAt = -1; _pictured = false;
            }

            /// <summary>The picture's source changes while the movie plays (the stock file after its replacement gave no
            /// picture, a replacement changed or one that failed, a skip the game refused): every stage is watched again
            /// and the limits are counted from here; the movie's own time (<see cref="Into"/>) and the lines' cadence go
            /// on.</summary>
            internal void Again()
            {
                _from = Into; StartedAt = -1; Restarts = 0; Retried = Refused = false; _askedAt = double.NegativeInfinity;
                _spared = 0; _lastInto = Into; _readDone = 0; _grewAt = double.NegativeInfinity;
                _pictureAt = -1; _pictured = false;
            }

            /// <summary>Whether to ask the game to end the movie now: from <see cref="NoPictureLimit"/> of the present
            /// source on, at once and then at most every <see cref="AskAgainEvery"/> seconds while no picture comes (a
            /// refusal does not end the asking).</summary>
            internal bool EndDue(double now)
            {
                if (Tried < NoPictureLimit || now - _askedAt < AskAgainEvery) return false;
                _askedAt = now;
                return true;
            }

            /// <summary>The game refused to end the movie: true the first time (to say so once).</summary>
            internal bool RefusedEnd()
            {
                bool first = !Refused;
                Refused = true;
                return first;
            }

            /// <summary>What to do now: <paramref name="asked"/> true while the stock file is being read and
            /// <paramref name="readDone"/> the bytes its read brought so far, <paramref name="prepared"/> whether the
            /// decoder is ready, and <paramref name="now"/> wall seconds. While the movie is paused or held (its frame still
            /// for over a second) nothing is said or tried but the give-up, which was reached before. Nothing at all while
            /// the picture is up (<see cref="Picture"/>).</summary>
            internal NoPictureStep Tick(bool asked, ulong readDone, bool prepared, double now)
            {
                if (_pictured) return NoPictureStep.None; // a decoder with a frame is left alone
                double into = Into;
                bool running = now - _movedAt <= StillAfter;
                // the stock read's progress: its bytes grew since the last look, and when they last did
                if (asked && readDone != _readDone)
                {
                    if (readDone > _readDone) _grewAt = into;
                    _readDone = readDone;
                }
                bool progressing = asked && _readDone > 0 && _grewAt >= 0 && into - _grewAt < ImportLimit;
                // the running seconds in which the read brings bytes are not counted against the limit
                double delta = Math.Max(0, into - _lastInto);
                _lastInto = into;
                if (progressing) _spared += delta;
                NoPictureStep step = Tried >= NoPictureLimit ? NoPictureStep.GiveUp : NoPictureStep.None;
                if (step == NoPictureStep.None && running)
                {
                    // a read that brought no byte for ImportLimit s has stopped: it is ended, and the file asked for again
                    // once. Its last ImportLimit s were no progress (they only waited for a byte): they count again
                    double silent = into - Math.Max(_askedAt, _grewAt);
                    if (asked && !Retried && !progressing && (_askedAt >= 0 || _grewAt >= 0) && silent >= ImportLimit)
                    {
                        Retried = true;
                        _spared = Math.Max(0, _spared - silent);
                        step |= NoPictureStep.StopRead;
                    }
                    if (prepared && StartedAt >= 0 && Restarts < MaxRestarts && Into - StartedAt >= FirstFrameLimit)
                    { Restarts++; step |= NoPictureStep.RestartDecoder; }
                }
                if (running && Into >= SayAfter && now - _lastSaid >= SayEvery) { _lastSaid = now; step |= NoPictureStep.Say; }
                return step;
            }
        }

        /// <summary>
        /// Lane B226: the picture is watched for standing still. The decoder's frame must change at least every
        /// <see cref="FrameStallLimit"/> running seconds of the movie; one that does not (while nothing holds the picture)
        /// is a stalled decoder. Free of Unity objects, for the EditMode tests.
        /// </summary>
        internal sealed class StallWatch
        {
            private long _frame = long.MinValue;
            /// <summary>The seconds seeks in flight held the watch since the decoder's frame last changed.</summary>
            private double _seekHeld, _lastInto = -1;
            /// <summary>The movie's running seconds at which the decoder's frame last changed (-1: it never did).</summary>
            internal double FrameAt { get; private set; } = -1;

            /// <summary>A look at the decoder's frame: true when no new frame came for <see cref="FrameStallLimit"/> running
            /// seconds and nothing holds the picture. <paramref name="held"/> (a pause, the movie's last frame, a picture
            /// ahead of its sound): no time is lost, the frame counts as new from when it ends. <paramref name="seekHeld"/> (a
            /// seek in flight): the frame may stand for one seek's time (<see cref="SeekGate.InFlight"/>) since it last
            /// changed, and no longer. The view asks a decoder whose time fell behind to seek, again and again, and a decoder
            /// that answers none of them must not be hidden by that.</summary>
            internal bool Stalled(long decoderFrame, bool held, bool seekHeld, double into)
            {
                double step = _lastInto < 0 ? 0 : Math.Max(0, into - _lastInto);
                _lastInto = into;
                bool changed = decoderFrame != _frame;
                if (changed)
                {
                    _frame = decoderFrame;
                    FrameAt = into;
                    _seekHeld = 0;
                }
                if (held)
                {
                    // the hold's seconds are not the decoder's: the frame counts as new from when it ends
                    if (FrameAt >= 0) FrameAt = into;
                    _seekHeld = 0;
                    return false;
                }
                // the look this call is: when the frame changed in it, the time since the last look was the old frame's
                if (seekHeld && !changed && FrameAt >= 0 && _seekHeld < SeekGate.InFlight)
                {
                    // the seek's time is the seek's, as far as one seek goes
                    double spare = Math.Min(step, SeekGate.InFlight - _seekHeld);
                    _seekHeld += spare;
                    FrameAt += spare;
                }
                return FrameAt >= 0 && into - FrameAt >= FrameStallLimit;
            }

            /// <summary>Another decoder (the picture's source changed): its first frame is not a change of this one's.</summary>
            internal void Reset() => (_frame, FrameAt, _seekHeld, _lastInto) = (long.MinValue, -1, 0, -1);
        }

        /// <summary>The game's fade colours by the movie time they came at (a short ring): what the fade was at an earlier
        /// movie time, so the overlay meets the picture shown behind the game's frame.</summary>
        internal sealed class FadeRing
        {
            private const int Size = 64;
            private readonly (double at, Color colour)[] _ring = new (double, Color)[Size];
            private int _next, _count;

            public void Clear() => _next = _count = 0;

            /// <summary>Records <paramref name="now"/>'s colour at the game's movie time <paramref name="gameTime"/> and
            /// returns the one current at <paramref name="shown"/>, the picture's movie time: the newest recorded at or
            /// before it (the oldest kept, if all are later; <paramref name="now"/>'s if none).</summary>
            public Color At(double gameTime, double shown, Color now)
            {
                int last = (_next + Size - 1) % Size;
                if (_count == 0 || _ring[last].at != gameTime || _ring[last].colour != now)
                {
                    if (_count > 0 && gameTime < _ring[last].at) Clear(); // a restart or seek back: start again
                    _ring[_next] = (gameTime, now);
                    _next = (_next + 1) % Size;
                    _count = Math.Min(Size, _count + 1);
                }
                for (int k = 1; k <= _count; k++)
                {
                    var (at, colour) = _ring[(_next + Size - k) % Size];
                    if (at <= shown) return colour;
                }
                return _ring[(_next + Size - _count) % Size].colour;
            }
        }

        /// <summary>Wall seconds a movie the game ended keeps playing (its last frames, whose sound is still queued):
        /// <paramref name="behind"/> movie seconds at <paramref name="rate"/>, at most half a second.</summary>
        internal static double EndTail(double behind, double rate)
            => Math.Clamp((double.IsFinite(behind) ? behind : 0) / Math.Max(.25, double.IsFinite(rate) ? rate : 1), 0, .5);

        /// <summary>The decoder's playback speed: 1 at normal speed; otherwise the native movie's rate, trimmed by at most 8%
        /// against <paramref name="lead"/> (picture minus game, movie seconds). Trim rather than seek at nonstandard rates:
        /// a render hitch on the native side should not turn a smoothly running decoder into a visible jump.</summary>
        internal static float DecoderSpeed(bool follow, double rate, double lead)
            => (float)(follow ? rate * (1 - Math.Clamp(lead * .4, -.08, .08)) : 1);

        /// <summary>The decoder's speed on the heard sound's clock: the rate the sound is heard at (<paramref name="rate"/>,
        /// measured), less <paramref name="lead"/> (picture minus heard, movie seconds) closed over a fifth of a second,
        /// by at most half the rate either way. The sound's rate steps with the game's decode waits above 1×; an 8% trim
        /// left the picture 150 ms behind it (test-box round 9).</summary>
        internal static float FollowSpeed(double rate, double lead)
        {
            double r = double.IsFinite(rate) && rate > 0 ? rate : 1;
            double l = double.IsFinite(lead) ? lead : 0;
            return (float)Math.Max(.1, r - Math.Clamp(l / .2, -.5 * r, .5 * r));
        }

        /// <summary>On the heard sound's clock the picture holds once it is a frame ahead of the sound (until it is half a
        /// frame ahead): it never shows a mouth before its sound. Further ahead than the seek's threshold at
        /// <paramref name="rate"/> (<see cref="SeekGate.Due"/>), a seek brings it back instead; the two meet, so no lead
        /// is left to the follower's halved rate alone.</summary>
        internal static bool HoldOnSound(bool held, double lead, double frameRate, double rate = 1)
        {
            double frame = 1 / (double.IsFinite(frameRate) && frameRate > 0 ? frameRate : 30);
            double r = double.IsFinite(rate) && rate > 0 ? rate : 1;
            return lead > (held ? frame / 2 : frame) && lead <= Math.Max(SeekGate.CatchUp, r * SeekGate.MostAhead);
        }

        /// <summary>The rate the movie's sound is heard at: its heard movie seconds over the last third of a second of wall
        /// time (0 before there is that much, or when the movie changed and it went back).</summary>
        internal sealed class HeardPace
        {
            private const int Size = 128;
            private readonly (double at, double heard)[] _ring = new (double, double)[Size];
            private int _next, _count;

            public void Reset() => _next = _count = 0;

            public double Observe(double heard, double now, bool paused)
            {
                if (heard < 0 || paused) { Reset(); return 0; }
                int last = (_next + Size - 1) % Size;
                if (_count > 0 && heard < _ring[last].heard - .05) Reset();
                _ring[_next] = (now, heard);
                _next = (_next + 1) % Size;
                _count = Math.Min(Size, _count + 1);
                for (int k = 2; k <= _count; k++)
                {
                    var (at, h) = _ring[(_next + Size - k) % Size];
                    if (now - at >= .33) return Math.Max(0, (heard - h) / (now - at));
                }
                return 0;
            }
        }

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
            /// <summary>True while a seek issued by this gate is still in flight (bounded by <see cref="InFlight"/>).</summary>
            public bool IsInFlight(double now) => _issued >= 0 && now - _issued < InFlight;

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
                // A refine closes the window it opened from: one that never lands can't start another.
                if (refine) _landed = double.NegativeInfinity;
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
            /// <summary>The last rate measured (movie seconds a wall second).</summary>
            public double Rate => _rate;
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
                    _rate += .5 * (Math.Clamp(sample, .125, UserSettings.MaxSpeed) - _rate); // lane B318: the speeds the game takes
                    _at = now;
                    _frame = frame;
                }
                return requested == 1 ? 1 : _rate;
            }
        }

        /// <summary>The movie's first picture, <paramref name="clock"/> now (lane B223): said in the log when it came late,
        /// with the stage that took the time; with <c>--movie-trace</c> always.</summary>
        private void FirstPicture(double clock)
        {
            double after = clock - _openedAt;
            _everPicture = true; // the present source's picture is up: the watch is off until it goes (ClearPicture)
            _watch.Picture(_watch.Into); // lane B226: from here the decoder may be started again twice for a still picture
            // the movie's first picture, which the close line and the checks name: a later source's does not move it
            bool first = _pictureAfter < 0;
            if (first) { _pictureAfter = after; LastPictureAfter = after; }
            bool trace = GameSettings.Flag("movie-trace") || GameSettings.Flag("selftest-movie");
            if (after >= LatePictureSeconds)
                Debug.LogWarning(FormattableString.Invariant($"ffx: movies: {MovieName}: the picture came {after:F1} s after the movie began ({Stages()})"));
            else if (trace)
                Debug.Log(FormattableString.Invariant($"ffx: movies: {MovieName}: the picture came {after:F2} s after the movie began ({Stages()})"));
        }

        /// <summary>An ask for the stock file, the view's and its thread's own (lane B226): the thread touches nothing else of
        /// the view (lane B223's review: a task dropped at a movie's end used to write its times into the next movie's).
        /// <see cref="Stop"/> ends it: the check's delays see it at once, the native read at its next block.</summary>
        private sealed class StockAsk
        {
            /// <summary>The ask's number: the native read is asked for, watched and ended by it.</summary>
            internal readonly ulong Number;
            /// <summary>The check's slow read (<c>--movie-slow-import</c>): the thread counts the file's bytes growing.</summary>
            internal readonly bool Slow;
            internal volatile bool Stop;
            internal long Total, Done;
            internal StockAsk(ulong number, bool slow) { Number = number; Slow = slow; }
        }

        /// <summary>Lane B226: when the stock file may be asked for. One ask at a time: the file is asked for when wanted
        /// (<see cref="Want"/>) and no read is going on (<see cref="TakeTurn"/>): the view's own ask, live until its thread has
        /// ended, told to or not (<see cref="Ended"/>), or the read of a movie the view closed (<see cref="Park"/>), until its
        /// task has ended: never two reads of one file at a time, not even across two movies. Lane B347: the gate itself
        /// lets the parked read go when its task ends; before, the view dropped it and left <see cref="Live"/> true for the
        /// rest of the session, and no later movie's file was asked for. Free of Unity objects, for the EditMode tests.</summary>
        internal sealed class OneAsk
        {
            private bool _wanted;
            /// <summary>The read of a movie the view closed while its thread still ran (<see cref="Park"/>), and its file.</summary>
            private Task? _left;
            private string _leftFile = "";
            /// <summary>The view's own ask's thread has begun and not ended.</summary>
            internal bool Live { get; private set; }
            /// <summary>The asks begun since <see cref="NewMovie"/>.</summary>
            internal int Count { get; private set; }
            /// <summary>A read is going on: the view's own, or one it parked whose task has not ended.</summary>
            internal bool Busy => Live || _left is { IsCompleted: false };
            /// <summary>The gate rightly waits: no ask of the view is live, and a closed movie's read still runs (the next
            /// ask begins the turn after it ends). The watchdog holds off then.</summary>
            internal bool WaitsOnParked { get { Settle(); return !Live && _left != null; } }
            /// <summary>The stock file is (to be) asked for: now, or when the read going on has ended.</summary>
            internal void Want() => _wanted = true;
            /// <summary>The view closes its movie: <paramref name="read"/> is its ask's read still going on (null: none). Nothing
            /// it brings is used, but it is the one read until its task has ended (the gate watches it from now: the view's
            /// ask is no longer live). With none, no ask of the view is live either, whatever a path forgot to say.</summary>
            internal void Park(Task? read, string file = "")
            {
                Live = false;
                // a close with no read of its own keeps an older parked read (two closes in a row); a close with one cannot
                // find an older one still running (its ask began only after that one had ended)
                if (read == null || read.IsCompleted) { Forget(read); return; }
                _left = read;
                _leftFile = file;
            }
            /// <summary>A parked read whose task has ended is let go (its fault, if any, is no news).</summary>
            private void Settle()
            {
                if (_left is { IsCompleted: true } left) { Forget(left); _left = null; _leftFile = ""; }
            }
            private static void Forget(Task? read)
            {
                if (read is { IsCompleted: true }) _ = read.Exception;
            }
            /// <summary>The view's turn: true when an ask is to begin now (one is wanted and no read is going on).</summary>
            internal bool TakeTurn()
            {
                Settle();
                if (!_wanted || Busy) return false;
                _wanted = false;
                Live = true;
                Count++;
                return true;
            }
            /// <summary>The ask's thread ended. <paramref name="again"/>: the file is to be asked for again (the view ended
            /// that read, or it failed once).</summary>
            internal void Ended(bool again)
            {
                Live = false;
                _wanted |= again;
            }
            /// <summary>The ask's thread brought the stock file: the gate is free and any queued want for the same movie is
            /// satisfied (e.g. a refused skip or replacement fallback that called <see cref="Want"/> while this read ran).</summary>
            internal void Satisfied() => (Live, _wanted) = (false, false);
            /// <summary>Another movie: the count starts over. An ask still live stays live until its thread ends.</summary>
            internal void NewMovie() => (_wanted, Count) = (false, 0);
            /// <summary>The gate as it stands, for the log.</summary>
            internal string State()
            {
                Settle();
                return $"wanted {_wanted}, the view's ask live {Live}, "
                    + (_left != null ? $"the read of {(_leftFile.Length > 0 ? _leftFile : "a closed movie")} still going on" : "no closed movie's read going on")
                    + $", {Count} ask(s) in this movie";
            }
            /// <summary>Lane B347's watchdog: the open movie has no read going on that the view knows of and no picture on its
            /// way. A gate that says an ask of the view is live is wrong then (a path that ended its read without
            /// <see cref="Ended"/>): it is freed. The file is wanted either way. True when an ask may begin now; false while a
            /// closed movie's read still runs (the ask then begins the turn after it ends: never two reads at a time).
            /// <paramref name="state"/> is the gate as the watchdog found it.</summary>
            internal bool Unstick(out string state)
            {
                state = State();
                Live = false;
                _wanted = true;
                return !Busy;
            }
        }

        private void AskStock()
        {
            // lane B226: the read a closed movie left behind goes on until its thread has ended: no other begins before it
            // (the gate keeps it, OneAsk.Park)
            if (_game == null || _active == null || !_asks.TakeTurn()) return;
            _stockAt = Time.realtimeSinceStartupAsDouble;
            _stockTook = -1;
            _read = default;
            _watch.Asked();
            try { _stock = Import(); }
            catch (Exception e)
            {
                // lane B347: the ask never began (no thread runs): the gate must not stay shut on it. Asked again once,
                // and failed on the second throw (matching a read that fails twice), so the watchdog does not retry a third time
                _stock = null;
                _ask = null;
                string why = e.GetBaseException().Message;
                if (StockStartFailed(_asks, _watch))
                {
                    Debug.LogWarning($"ffx: movies: {MovieName}: its stock file could not be asked for ({why}), asked for twice; ending the movie");
                    _failed = true;
                }
                else
                    Debug.LogWarning($"ffx: movies: {MovieName}: its stock file could not be asked for ({why}); asking for it again");
            }
        }

        /// <summary>Lane B347: an ask whose read failed to start (<see cref="AskStock"/>): frees the gate, asks again once
        /// (<see cref="NoPictureWatch.AskAgain"/>), and returns true when the movie has failed (asked twice, no more tries).</summary>
        internal static bool StockStartFailed(OneAsk asks, NoPictureWatch watch)
        {
            bool again = watch.AskAgain();
            asks.Ended(again);
            return !again;
        }

        /// <summary>Lane B347: a movie open this many wall seconds with no read of its stock file going on, no replacement, no
        /// stock file and no decoder asked to prepare is asked for its file anyway (<see cref="WatchAsk"/>).</summary>
        internal const double AskWatchSeconds = 3;
        private bool _askWatched;

        /// <summary>Lane B347's belt: a movie that should be reading its stock file and is not (the gate shut by a path that
        /// forgot to open it) says so once, with the gate's state, and asks anyway; a closed movie's read still going on is
        /// waited for first (never two reads of one file at a time).</summary>
        private void WatchAsk()
        {
            if (_askWatched || _active == null || _game == null || !_requested || _failed || _skipping) return;
            if (_replacement != null || _stock != null || _stockPath != null || _prepareDeadline > 0 || _video.isPrepared) return;
            if (OpenFor < AskWatchSeconds || _asks.WaitsOnParked) return; // a long parked read is no stall: keep the watch
            _askWatched = true;
            bool now = _asks.Unstick(out string state);
            Debug.LogWarning(FormattableString.Invariant($"ffx: movies: {MovieName}: open {OpenFor:F1} s with no read of its stock file going on, no replacement and the decoder not asked to prepare ({state}); asking for the file {(now ? "now" : "as soon as that read ends")}"));
            AskStock();
        }

        /// <summary>Asks for the open movie's stock file on a thread of its own (lane B223: not the thread pool, where other
        /// work can hold the ask back for as long as it likes, and the picture cannot come until the file is there), as a
        /// read the view watches by its number (lane B226). <c>--movie-import-delay=S</c> holds the work S seconds first: the
        /// check's stand-in for a lost read. <c>--movie-slow-import=S</c>, its stand-in for a slow one. The thread reads its
        /// own clock (<see cref="System.Diagnostics.Stopwatch"/>) and brings the read's seconds back in its task.</summary>
        private Task<StockImport> Import()
        {
            var game = _game!;
            string name = _active!.name;
            double delay = ImportDelay, slow = SlowImport;
            var ask = new StockAsk(game.NextMovieAsk(), slow > 0);
            _ask = ask;
            System.Func<StockImport> work = () =>
            {
                var clock = System.Diagnostics.Stopwatch.StartNew();
                while (delay > 0 && clock.Elapsed.TotalSeconds < delay && !ask.Stop) Thread.Sleep(20);
                if (ask.Stop) throw new OperationCanceledException("cancelled: the read was stopped before it began");
                string path = game.ImportMovieWatched(ask.Number, name);
                double read = clock.Elapsed.TotalSeconds - delay;
                if (slow > 0)
                {
                    // the file is there: the check holds it back for S seconds in all, its bytes counted as growing
                    Interlocked.Exchange(ref ask.Total, new FileInfo(path).Length);
                    double left;
                    while ((left = slow - clock.Elapsed.TotalSeconds) > 0 && !ask.Stop)
                    {
                        Thread.Sleep((int)Math.Min(40, Math.Max(1, left * 1000)));
                        Interlocked.Exchange(ref ask.Done, (long)(ask.Total * Math.Min(1, clock.Elapsed.TotalSeconds / slow)));
                    }
                    read = slow;
                }
                return new StockImport(path, Math.Max(0, read));
            };
            // the check's A/B (--movie-import-on-pool): the ask on the shared thread pool, as before lane B223
            return ImportOnPool ? Task.Run(work)
                : Task.Factory.StartNew(work, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        }

        /// <summary>The ask's read as the view tells it: the native read's count, or (the check's <c>--movie-slow-import</c>) the
        /// count its thread makes up while it holds the file back.</summary>
        private MovieReadProgress ReadProgress()
        {
            var read = _game != null && _ask != null ? _game.MovieRead(_ask.Number) : default;
            if (_ask is not { Slow: true } ask) return read;
            bool over = _stock is { IsCompleted: true };
            return new MovieReadProgress
            {
                Done = over ? (ulong)Math.Max(0, Interlocked.Read(ref ask.Total)) : (ulong)Math.Max(0, Interlocked.Read(ref ask.Done)),
                Total = (ulong)Math.Max(0, Interlocked.Read(ref ask.Total)),
                Going = !over,
                Running = read.Running,
                Most = read.Most,
            };
        }

        /// <summary>Lane B226: the ask's read has stopped bringing bytes (or the movie is over and its file is not wanted): the
        /// native read is told to end at its next block and the ask's thread ends. The task stays the view's ask until it has
        /// ended, so no second read of the file begins before it: its answer is dropped (<see cref="MovieView.LateUpdate"/>).</summary>
        private void StopRead()
        {
            if (_stock == null || _stockStopped) return;
            _stockStopped = true;
            if (_ask != null) _ask.Stop = true;
            _game?.CancelMovieRead(_ask?.Number ?? 0);
        }

        /// <summary>Lane B226: the decoder brought no new frame for <see cref="FrameStallLimit"/> s while the movie played and
        /// nothing held the picture (<see cref="StallWatch"/>): the picture is lost (the still shows) and the decoder is
        /// started again unless it was started again twice since the picture last ran well
        /// (<see cref="NoPictureWatch.Stalled"/>, which also starts the limit's clock at the still frame).</summary>
        private void Stalled(double into)
        {
            Stalls++;
            bool again = _watch.Stalled(into);
            _everPicture = false;
            Debug.LogWarning($"ffx: movies: {MovieName}: the picture stood still for {FrameStallLimit:F0} s, {into:F0} s into the movie (decoder frame {DecoderFrame}, {(DecoderPlaying ? "playing" : "paused")}; {Stages()}); "
                + (again ? $"starting it again with {(_replacement != null ? "the replacement" : "the stock file")} ({_watch.Restarts} of {MaxRestarts})" : $"it was started again {MaxRestarts} times since its picture came: the movie ends {NoPictureLimit:F0} s after the frame stood"));
            if (again) RestartDecoder();
            else Black();
        }

        /// <summary>The self-check's stand-in for a decoder that gives no first frame (<c>--movie-hold-first-frame=S</c>):
        /// from the decoder's start to S running seconds into the movie the view acts as if the decoder were started and
        /// had no frame (the watch starts it again), then the decoder's frames show.</summary>
        private bool HoldsFirstFrame => FirstFrameFault > 0 && !_everPicture && _watch.Into < FirstFrameFault;

        /// <summary>Stops the decoder and starts it again with what the open movie plays (<see cref="NoPictureWatch.SourceToStart"/>):
        /// the replacement (its clip or file, its own soundtrack as before), else the stock file. Lane B223's review: the
        /// restart used to stop a replacement's decoder for good, which left the movie black until it was ended.</summary>
        private void RestartDecoder()
        {
            Black();
            switch (NoPictureWatch.SourceToStart(_replacement != null, _stockPath != null))
            {
                case DecoderSource.Replacement:
                    Prepare(_replacement!.Clip, _replacement.LocalPath, _replacement.ReplaceSound);
                    break;
                case DecoderSource.Stock:
                    Prepare(null, _stockPath, false);
                    break;
            }
        }

        /// <summary>What the view does when the watch has given its picture up (lane B223; <see cref="NoPictureWatch.EndOf"/>):
        /// a replacement that gave none gives way to the stock movie, as one that cannot be decoded does, and the stages
        /// are watched again; else the game is asked to end the movie, as Skip FMV asks (only where the game allows a
        /// skip), at once and again each second while it refuses. A refusal fails nothing: the view stays, shows its
        /// picture if it still comes (on the heard sound's clock) and leaves the game's sound alone. True while the movie
        /// is being skipped.</summary>
        private bool GiveUp(double into)
        {
            if (NoPictureWatch.EndOf(_replacement != null) == NoPictureEnd.StockInstead)
            {
                Debug.LogWarning($"ffx: movies: {MovieName}: no picture {into:F0} s into the movie ({Stages()}); its replacement gave none: playing the stock movie instead");
                _replacement = null;
                _stockPath = null;
                ClearPicture();
                ImportStock();
                return false;
            }
            // the game ends the movie only where it allows a skip (as Skip FMV asks): at once, and again each second
            // while it does not. The line is said with the first ask only: a movie that refuses for a minute would say
            // it sixty times
            if (!_watch.EndDue(Time.realtimeSinceStartupAsDouble)) return false;
            bool refusedBefore = _watch.Refused;
            if (!refusedBefore)
                Debug.LogWarning($"ffx: movies: {MovieName}: no picture {into:F0} s into the movie ({Stages()}); ending the movie, as one that cannot be decoded is ended");
            if (Skip(byWatch: true))
            {
                if (refusedBefore) Debug.Log($"ffx: movies: {MovieName}: the game ends the movie now, asked again");
                return true;
            }
            if (_watch.RefusedEnd())
                Debug.LogWarning($"ffx: movies: {MovieName}: the game does not end this movie when asked (one it lets nobody skip, or not ready yet): the view stays, {StillText()}, shows its picture if it comes, and asks again each second");
            return false;
        }

        /// <summary>Asks for the open movie's stock file (again: see <see cref="AskStock"/>).</summary>
        private void ImportStock()
        {
            // This movie already has an unstopped read running (e.g. skip refused or replacement failed mid-read): keep
            // waiting on it and re-arm the stalled-read watch after ClearPicture() rather than queueing a second read.
            if (_stock != null && !_stockStopped)
            {
                _watch.Asked();
                return;
            }
            _asks.Want();
            AskStock();
        }

        /// <summary>Lane B226: what shows while the picture is missing, for the log ("a decoded frame is shown", "a card with
        /// the movie's name is shown", "nothing is shown").</summary>
        private string StillText() => Still switch
        {
            StillKind.Frame => "a decoded frame of it is shown",
            StillKind.Card => "a card with its name is shown",
            _ => "nothing is shown",
        };

        /// <summary>Lane B226: what shows over the movie when its picture has not been up for <paramref name="without"/> running
        /// seconds. A frame kept from its picture (<paramref name="hasFrame"/>) shows at once: the picture went, or its
        /// decoder is started again, and the movie seems to stand still rather than flash black. Without one, nothing before
        /// <see cref="StillShowsAfter"/> (a movie whose picture comes at once shows none), then the dark card with its name.
        /// Never while the picture is up or the movie is being skipped (black until the game ends it, as before).</summary>
        internal static StillKind StillFor(double without, bool picture, bool skipping, bool hasFrame)
        {
            if (picture || skipping) return StillKind.None;
            if (hasFrame) return StillKind.Frame;
            return without < StillShowsAfter ? StillKind.None : StillKind.Card;
        }

        /// <summary>Lane B226: the still (<see cref="StillFor"/>) while the movie has no picture. A hidden window shows nothing.</summary>
        private void PresentStill()
        {
            if (BackgroundPower.State == WindowState.Hidden) return;
            double into = _watch.Into;
            if (_stillShown) _stillFor += Math.Max(0, into - _stillInto);
            _stillInto = into;
            var kind = StillFor(_watch.Without, _everPicture, _skipping, _stillRt != null);
            if (kind == StillKind.None) { if (_stillShown) HideStill(); return; }
            _back.style.display = DisplayStyle.Flex;
            _image.style.display = DisplayStyle.None;
            _stillImage.style.display = kind == StillKind.Frame ? DisplayStyle.Flex : DisplayStyle.None;
            _stillCard.style.display = kind == StillKind.Card ? DisplayStyle.Flex : DisplayStyle.None;
            if (!_stillShown)
            {
                _stillShown = true;
                _stillInto = into;
                if (kind == StillKind.Card)
                {
                    // the name in the panel's own font (as Skip FMV has it): no font asset is made for it (one asset
                    // fewer per view; the card's picture is the same)
                    _stillLabel.text = MovieName;
                }
                if (_stillAfter < 0) _stillAfter = into;
                if (kind == StillKind.Frame || _stillEver == StillKind.None) _stillEver = kind;
                Debug.Log($"ffx: movies: {MovieName}: {StillText()} {into:F1} s into the movie, its picture missing ({Stages()})");
            }
            Still = kind;
        }

        private void HideStill()
        {
            _stillShown = false;
            Still = StillKind.None;
            _stillImage.style.display = _stillCard.style.display = DisplayStyle.None;
            _image.style.display = DisplayStyle.Flex;
        }

        /// <summary>Lane B226: keeps <paramref name="frame"/> (the decoder's, while the picture plays) as the still: in a
        /// render texture of the frame's size, made once for the movie.</summary>
        private void KeepStill(Texture frame)
        {
            if (_stillRt == null || _stillRt.width != frame.width || _stillRt.height != frame.height
                || _stillRt.graphicsFormat != frame.graphicsFormat)
            {
                ReleaseStill();
                // the decoder's own format (sRGB or not): the still shows the picture's colours
                _stillRt = new RenderTexture(new RenderTextureDescriptor(frame.width, frame.height, frame.graphicsFormat, 0))
                    { name = "Movie still" };
                _stillRt.Create();
                LivePicture.Show(_stillImage, _stillRt);
            }
            Graphics.Blit(frame, _stillRt);
            _stillKeptAt = _watch.Into;
        }

        private void ReleaseStill()
        {
            if (_stillRt == null) return;
            LivePicture.Show(_stillImage, null);
            _stillRt.Release();
            Destroy(_stillRt);
            _stillRt = null;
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

        private void OnSeekCompleted(VideoPlayer player)
        {
            double now = Time.realtimeSinceStartupAsDouble;
            // lane B229: how long the seek took, for the movie's close line and the checks (the longest real seek)
            double took = SeekUnlanded(_seekAt) ? now - _seekAt : -1;
            _seek.Landed(now);
            _seekAt = double.NegativeInfinity;
            _seekLands++;
            if (took < 0) return;
            if (took > _longestSeek) _longestSeek = took;
            if (took > LongestSeek) LongestSeek = took;
            if (GameSettings.Flag("movie-trace") || GameSettings.Flag("selftest-movie"))
                Debug.Log(FormattableString.Invariant($"ffx: movies: {MovieName}: the seek landed after {took:F3} s"));
        }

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
            // lane B229: the decoder is stopped with a seek still in flight: a quit asked within QuitSettle of this
            // moment waits the rest of it (SettleLeft), as the quit that stops it itself does. Any seek the decoder has
            // not reported landed, however old (SeekStoppedAt; its review)
            double now = Time.realtimeSinceStartupAsDouble;
            double seekStoppedAt = SeekStoppedAt(_seekAt, now);
            if (seekStoppedAt > double.NegativeInfinity) _seekStopAt = seekStoppedAt;
            _video.Stop();
            _watch.NotStarted();
            _stall.Reset();
            _prepareDeadline = 0;
            LivePicture.Show(_image, null);
            LivePicture.Show(_fill, null);
            _sideFill?.ReleaseWorkingRts();
            _upscaler?.ReleaseWorkingRts(); // the upscaled frame's targets go with the movie (made again at the next one)
            ReleaseFrameGen();
            _back.style.display = DisplayStyle.Flex;
            _fade.style.backgroundColor = Color.clear;
            _visible = false;
            if (_stillShown) HideStill();
            _seek.Reset();
            _seekAt = double.NegativeInfinity;
            _ahead = false;
            _heardPace.Reset();
            _rate.Restart();
        }

        private void ClearPicture()
        {
            Black();
            _back.style.display = DisplayStyle.None;
            Mute(false);
            // the movie plays on without its picture, and another source is to bring it (a replacement changed or one
            // that failed, a skip the game refused after the picture had gone for it): it is waited for as a first one,
            // the watch's stages run again and its limits count from here (lane B223's review: a picture lost after the
            // first one came was never watched, and the movie could stand black to its end)
            _everPicture = false;
            _watch.Again();
        }

        private double _goneSince = -1, _stoppedSince = -1;
        /// <summary>How long the game may name another movie (or none) before the view lets ours go, in seconds.</summary>
        internal const double GoneGrace = 1;

        /// <summary>
        /// Whether the open movie (<paramref name="player"/>, <paramref name="seq"/>) has left the game: the game's movie
        /// state names another player or open (or none) for <see cref="GoneGrace"/> seconds. <paramref name="since"/>
        /// keeps when that began (-1 while the game's movie is ours).
        /// </summary>
        internal static bool GoneFromGame(uint player, uint seq, uint gamePlayer, uint gameSeq, ref double since, double now)
        {
            if (gamePlayer == player && gameSeq == seq) { since = -1; return false; }
            if (since < 0) since = now;
            return now - since >= GoneGrace;
        }

        private void Close()
        {
            // "picture shown": whether this movie's picture ever came (and when), not whether it is up now: a movie skipped
            // after its picture was up closes with it down (lane B223's review: the line read as "never shown")
            bool shown = _pictureAfter >= 0;
            if (_active != null) Debug.Log($"ffx: movies: closed {MovieName} (open {_active.seq}; picture shown {shown}{(shown ? $" from {_pictureAfter:F2} s after the open" : "")}"
                + (_stillAfter >= 0 ? $"; {(_stillEver == StillKind.Frame ? "a decoded frame" : "a card with the movie's name")} was shown from {_stillAfter:F2} s for {_stillFor:F1} s" : "")
                + (Stalls > 0 ? $"; the picture stood still {Stalls} time(s)" : "")
                + (_longestSeek >= 0 ? FormattableString.Invariant($"; its longest seek took {_longestSeek:F3} s") : "")
                + (StockAsks > 0 ? $"; the stock file asked for {StockAsks} time(s){(StockStops > 0 ? $", {StockStops} read(s) ended" : "")}" : "") + ")");
            // lane B226: a read still going on is not wanted (its thread ends by itself; nothing it brings is used), but it
            // is the one read that goes on until its thread has ended. Lane B347: the gate watches it from here and lets it
            // go when its task ends (the view used to drop it and leave the gate shut for good)
            if (_stock != null) StopRead();
            _asks.Park(_stock, MovieName);
            (LastStockAsks, LastStockStops, LastStalls) = (StockAsks, StockStops, Stalls);
            (LastStillAfter, LastStillFor, LastStill) = (_stillAfter, _stillFor, _stillEver);
            HideStill();
            ReleaseStill();
            ClearPicture();
            _clipRecorder?.Dispose();
            _clipRecorder = null;
            _fgBudget.Reset();
            _fgBudgetLogged = false;
            _rate.Reset();
            _active = null;
            _stock = null;
            _ask = null;
            _replacement = null;
            _failed = _requested = _skipping = false;
            SkipRefused = false;
            _endedAt = _tailUntil = 0;
            _goneSince = _stoppedSince = -1;
            _watch.Reset();
            _stall.Reset();
            _seekAt = double.NegativeInfinity;
            _longestSeek = -1;
            _stockPath = null;
            _stockStopped = false;
            _asks.NewMovie();
            _askWatched = false;
            StockStops = Stalls = 0;
            _stillShown = false;
            Still = _stillEver = StillKind.None;
            _stillFor = 0;
            _stillAfter = -1;
            _stillKeptAt = double.NegativeInfinity;
            _everPicture = false;
            _stockTook = _preparedAfter = _pictureAfter = -1;
            _fades.Clear();
            Playback = new MoviePlayback();
        }

        /// <summary>Lane B226: whether the decoder may be busy: a movie shows, or its decoder is started.</summary>
        internal bool DecoderBusy => _active != null || (_video != null && (_video.isPlaying || _video.isPrepared));
        /// <summary>Lane B226: a seek the view asked for is in flight now (<see cref="SeekInFlight"/>); for the checks.</summary>
        internal bool SeekInFlightNow => SeekInFlight(_seekAt, Time.realtimeSinceStartupAsDouble);
        /// <summary>Lane B229: the decoder was asked for a seek it has not reported landed, whatever its own time (the
        /// check's <c>--movie-burn-cpu</c> burns while one goes on); for the checks.</summary>
        internal bool SeekUnlandedNow => SeekUnlanded(_seekAt);
        /// <summary>Lane B226: the close check's stand-in for a seek the decoder takes longer than its own time to land
        /// (<c>--movie-quit-seek-unlanded</c>): a seek is noted as asked for this moment and none is, so nothing reports
        /// it landed, and a quit asked from here waits the seek's whole time and then takes the way of one that did not
        /// land. (No seek is really in flight then: the check shows that way's wait and its line, not the hang.)</summary>
        internal void SeekUnlandedForTest() => _seekAt = Time.realtimeSinceStartupAsDouble;

        /// <summary>Lane B226: quits the player as <see cref="Application.Quit"/> does. A player that quit while a seek of
        /// its decoder was in flight did not end: in 6 of 7 runs asked 0.1 s after a picture that came late, and in 4 of 4
        /// with the decoder stopped first and the quit on the next frame. Its main thread was held by no thread and no
        /// lock: it ran on in the player's own teardown, round a list that did not get shorter, with every other thread
        /// asleep. A quit with no seek in flight ended every time (6 of 6 with the decoder stopped and the quit on the
        /// next frame, 0.1 s and 3 s after a picture). So over a movie the view asks for no other seek and waits for the
        /// one in flight to land (at most <see cref="SeekGate.InFlight"/> seconds), then stops the decoder on frames the
        /// player still runs and quits on the next frame. A seek that did not land in its own time is still in flight at
        /// that stop, and that is the stop the quit on the next frame did not end (4 of 4): the player then quits
        /// <see cref="QuitSettle"/> seconds after the stop (the lane's runs: 10 of 10 ended). Without a busy decoder the
        /// quit is made at once. A second ask while the first is under way (<see cref="QuitUnderWay"/>) is left to it.
        /// <para>Lane B229: a seek in flight when the quit was asked is waited for until it lands or
        /// <see cref="QuitSeekMost"/> seconds after it was asked (a slow machine's lands late: before, one that outlived
        /// its own second was given up on, and the quit may then hang); a decoder stopped with a seek still in flight less
        /// than <see cref="QuitSettle"/> ago is waited for too (<see cref="SettleLeft"/>), whoever stopped it; and a quit
        /// asked from outside (<see cref="WantsToQuit"/>) takes this same way.</para></summary>
        internal static void Quit(int exitCode = 0)
        {
#if !UNITY_EDITOR
            if (exitCode != 0) Environment.ExitCode = exitCode;
#endif
            var view = Instance;
            if (view == null)
            {
                Application.Quit(exitCode);
                return;
            }
            view.QuitFrom(FromGame, exitCode, Time.realtimeSinceStartupAsDouble);
        }

        /// <summary>Lane B236: whether <see cref="QuitFrom"/> quits at once rather than beginning or joining
        /// <see cref="QuitOverMovie"/>. An inactive view (<paramref name="canWait"/> false) cannot run a coroutine and
        /// quits directly; otherwise an active quit under way (<paramref name="quitUnderWay"/>) is joined so its settle
        /// and exit code are preserved, and a busy decoder or active settle waits.</summary>
        internal static bool ShouldQuitAtOnce(bool decoderBusy, double settleLeft, bool canWait, bool quitUnderWay = false)
            => !canWait || (!quitUnderWay && !decoderBusy && settleLeft <= 0);

        /// <summary>Lane B236 review: exit code when <see cref="QuitFrom"/> quits directly. If a quit is already under way
        /// (e.g. an inactive view falling back to direct quit), a 0 ask preserves the in-flight non-zero code; once no quit
        /// is under way, the new ask replaces any prior code.</summary>
        internal static int ResolveQuitCode(int current, int requested, bool underWay)
            => underWay && requested == 0 ? current : requested;

        /// <summary>Who asked the player to quit: its own code (the pause menu, the stopped view, a self-test), or what is
        /// outside it (the window's close, a stop signal: <see cref="WantsToQuit"/>).</summary>
        private const string FromGame = "the game's own quit", FromOutside = "a window's close, a stop signal or a raw Application.Quit";

        /// <summary>
        /// Lane B229 / B236: a quit asked (<paramref name="from"/>: who by). With no busy decoder
        /// (<see cref="DecoderBusy"/>), none stopped with a seek still in flight for <see cref="QuitSettle"/> and no
        /// quit already under way, or when the view cannot run a coroutine, it is <see cref="Application.Quit"/> at once,
        /// as before lane B226; else the quit over the movie is begun or joined (<see cref="BeginQuit"/>), which ends the
        /// player.
        /// </summary>
        private void QuitFrom(string from, int exitCode, double now)
        {
            double settleLeft = SettleLeft(_seekStopAt, now);
            bool underWay = QuitUnderWay(_quitAskedAt, now);
            if (ShouldQuitAtOnce(DecoderBusy, settleLeft, isActiveAndEnabled, underWay))
            {
                string why = !isActiveAndEnabled ? "the view cannot run its wait" : "no movie's decoder is busy";
                Debug.Log($"ffx: movies: quitting ({from}): {why}, at once");
                _quitCode = ResolveQuitCode(_quitCode, exitCode, underWay);
                QuitNow();
                return;
            }
            BeginQuit(from, exitCode, now);
        }

        /// <summary><see cref="Application.Quit"/> with the code of the quit (<see cref="_quitCode"/>), asked by the player's own
        /// code: the hook (<see cref="WantsToQuit"/>) lets it through, whenever the player raises it for this call.</summary>
        private void QuitNow()
        {
            _quitThrough = true;
            _quitFrame = Time.frameCount;
#if !UNITY_EDITOR
            if (_quitCode != 0) Environment.ExitCode = _quitCode;
#endif
            Application.Quit(_quitCode);
        }

        /// <summary>
        /// Lane B229: begins a quit over the movie (<see cref="QuitOverMovie"/>) unless one is under way
        /// (<see cref="QuitUnderWay"/>): that ask is left to the first (a second coroutine would find the seek forgotten and
        /// quit on the next frame, inside the first one's wait). An ask already under way keeps its exit code, unless this
        /// one failed (a 0 lost is nothing; a 1 lost is a failing check taken for passing).
        /// </summary>
        private void BeginQuit(string from, int exitCode, double now)
        {
            if (QuitUnderWay(_quitAskedAt, now))
            {
                if (exitCode != 0) _quitCode = exitCode;
                return;
            }
            _quitAskedAt = now;
            _quitCode = exitCode;
            StartCoroutine(QuitOverMovie(from, now));
        }

        /// <summary>
        /// Lane B229: <see cref="Application.wantsToQuit"/>. The player is asked from outside to end: the window's close
        /// (the close button, the window manager) or a stop signal. With no movie it lets the quit through at once, as
        /// before this lane. While a movie's decoder is busy (or one was stopped with a seek still in flight just now) the
        /// first ask is refused and the game's own way is run (<see cref="BeginQuit"/>, as the pause menu's Quit does),
        /// whose own <see cref="Application.Quit"/> is let through (<see cref="_quitThrough"/>). A second ask while that
        /// one is under way is left to it. The hook never refuses for good: one quitting holds the player at most
        /// <see cref="QuitBound"/>, and after <see cref="QuitAttemptsMost"/> begun over a movie the next ask goes through
        /// as it is.
        /// </summary>
        private bool WantsToQuit()
        {
            double now = Time.realtimeSinceStartupAsDouble;
            if (_quitThrough) return true; // the quit over the movie's own last call
            string through = OutsideQuit(DecoderBusy, _seekStopAt, _quitAskedAt, _quitAttempts, isActiveAndEnabled, QuitHookOff, now);
            if (through.Length > 0) { SayQuit(through); return true; }
            // refused: a quit over the movie is begun, or one is under way and left to
            _quitAttempts += QuitUnderWay(_quitAskedAt, now) ? 0 : 1;
            string state = !DecoderBusy ? "the decoder was stopped with a seek still in flight just now"
                : $"a movie's decoder is busy ({(SeekInFlightNow ? "a seek in flight" : "no seek in flight")})";
            SayQuit(QuitUnderWay(_quitAskedAt, now)
                ? $"refused: a quit is under way, left to it ({state})"
                : $"refused: {state}; the quit over the movie is begun");
            QuitFromOutside = true;
            BeginQuit(FromOutside, OutsideExitCode(_runFailed, Environment.ExitCode), now);
            return false;
        }

        private void SayQuit(string what) => Debug.Log(FormattableString.Invariant(
            $"ffx: movies: quit asked from outside ({FromOutside}): {what} (frame {Time.frameCount}; the process exit code reads {Environment.ExitCode}; a failing self-test line was logged: {(_runFailed ? "yes" : "no")}; asked through {AskedThrough()})"));

        /// <summary>Lane B229: the methods above the hook at an ask from outside, the nearest first. Measured on the Linux
        /// player: a script's own <see cref="Application.Quit"/> and a window manager's close are both raised off the
        /// script's stack, on the player loop's, and the line names only these two (<c>SayQuit &lt; Internal_ApplicationWantsToQuit</c>),
        /// so a run tells which of the two it was by what else it logged.</summary>
        private static string AskedThrough()
        {
            var frames = new System.Diagnostics.StackTrace(1, false).GetFrames();
            if (frames == null) return "?";
            var names = new System.Text.StringBuilder();
            for (int i = 0; i < frames.Length && names.Length < 200; i++)
            {
                string? name = frames[i].GetMethod()?.Name;
                if (name == null || name == nameof(WantsToQuit) || name == "CallWantsToQuit") continue;
                if (names.Length > 0) names.Append(" < ");
                names.Append(name);
            }
            return names.ToString();
        }

        /// <summary>
        /// Lane B229: the judgement of a quit asked from outside (<see cref="WantsToQuit"/>) on the view's state alone
        /// (no Unity objects): why it is let through, or "" when it is refused. With no busy decoder
        /// (<paramref name="decoderBusy"/>), and none stopped with a seek still in flight less than
        /// <see cref="QuitSettle"/> ago (<paramref name="stoppedAt"/>; negative infinity: never), it goes through at
        /// once, as before this lane: a quit with no movie is as it was. <paramref name="hookOff"/> is the check's A/B
        /// (<see cref="QuitHookOff"/>). A quit under way (<paramref name="askedAt"/>; <see cref="QuitUnderWay"/>) is
        /// left to it. The refusal never lasts for good: a view that cannot run the wait (<paramref name="canWait"/>)
        /// lets the quit go, and so does the view after <see cref="QuitAttemptsMost"/> quits were begun over one movie
        /// (<paramref name="attempts"/>): a begun quit ends the player within <see cref="QuitBound"/>.
        /// </summary>
        internal static string OutsideQuit(bool decoderBusy, double stoppedAt, double askedAt, int attempts, bool canWait, bool hookOff, double now)
        {
            if (!decoderBusy && SettleLeft(stoppedAt, now) <= 0) return "let through at once: no movie's decoder is busy";
            if (hookOff) return "let through as it is (--movie-quit-hook=off, as before lane B229)";
            if (QuitUnderWay(askedAt, now)) return ""; // refused: left to the quit under way
            if (!canWait) return "let through as it is: the view cannot run its wait";
            if (attempts >= QuitAttemptsMost) return $"let through as it is: {attempts} quits were begun over this movie and the player still runs";
            return ""; // refused: a quit over the movie is begun
        }

        /// <summary>The close check's A/B (lane B229): <c>--movie-quit-hook=off</c> has the hook let every quit through, as before it.</summary>
        private static readonly bool QuitHookOff = CloseCheck && GameSettings.Arg("movie-quit-hook") == "off";

        /// <summary>
        /// Lane B229 / B236: the exit code of a quit the hook began (<see cref="WantsToQuit"/>) names: an explicit non-zero
        /// <paramref name="processExitCode"/> (<see cref="Environment.ExitCode"/>) first, else 1 when the run logged a
        /// failing self-test line (<see cref="IsFailVerdict"/>, <see cref="_runFailed"/>), else 0. A window's close and a
        /// stop signal leave <see cref="Environment.ExitCode"/> at 0: the player ends with 0 unless a check failed or set
        /// an exit code. All self-tests and failure paths under <c>Runtime/</c> end through <see cref="SelfTestExit.Quit"/>,
        /// which both passes the code directly to <see cref="Quit"/> and records non-zero codes in
        /// <see cref="Environment.ExitCode"/>.
        /// </summary>
        internal static int OutsideExitCode(bool failed, int processExitCode = 0)
            => processExitCode != 0 ? processExitCode : (failed ? 1 : 0);

        /// <summary>
        /// Lane B229: whether what was logged is a failing self-test's verdict: a message that names the player (<c>ffx</c>,
        /// whatever its case: <c>ffx</c>, <c>FFXU</c>) and whose first verdict word is <c>FAIL</c>, on its own and in upper
        /// case (<see cref="OwnWord"/>). The lane knew one spelling (<c>ffx selftest: FAIL (the check's name: why)</c>); its
        /// review counted 53 of the 107 files that keep a raw <see cref="Application.Quit"/> writing theirs another way
        /// (<c>ffx selftest room-warp FAIL: ...</c>, <c>ffx selftest: msg-skip FAIL: ...</c>, <c>ffx map: FAIL (...)</c>,
        /// <c>FFXU ssao self-test: FAIL (...)</c>), so a message is judged by its words. A message whose first verdict word
        /// is <c>PASS</c> passes whatever it says after it, and one with no verdict word in upper case is none (<c>failed</c>
        /// is not a verdict).
        /// </summary>
        internal static bool IsFailVerdict(string message)
        {
            // most lines end here: no FAIL in them, or not the player's line
            if (message == null || message.IndexOf("FAIL", StringComparison.Ordinal) < 0
                || message.IndexOf("ffx", StringComparison.OrdinalIgnoreCase) < 0) return false;
            int pass = OwnWord(message, "PASS"), fail = OwnWord(message, "FAIL");
            return fail >= 0 && (pass < 0 || fail < pass);
        }

        /// <summary>Where <paramref name="word"/> first stands on its own in <paramref name="message"/> (the characters
        /// next to it are neither letters, digits nor underscores); -1 when it does not.</summary>
        private static int OwnWord(string message, string word)
        {
            for (int at = message.IndexOf(word, StringComparison.Ordinal); at >= 0; at = message.IndexOf(word, at + 1, StringComparison.Ordinal))
            {
                int after = at + word.Length;
                if ((at == 0 || !IsNameChar(message[at - 1])) && (after == message.Length || !IsNameChar(message[after]))) return at;
            }
            return -1;
        }

        private static bool IsNameChar(char c) => (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '_';

        /// <summary>Lane B229: every line the player logs, for the verdicts (<see cref="IsFailVerdict"/>): one ordinal
        /// search of a short literal per line for most of them (no <c>FAIL</c> in it, or not the player's line).</summary>
        private void OnLogLine(string message, string stack, LogType type)
        {
            if (IsFailVerdict(message)) _runFailed = true;
        }

        /// <summary>When a quit over a movie was last asked (wall time; negative infinity: never).</summary>
        private double _quitAskedAt = double.NegativeInfinity;
        /// <summary>Lane B229: the exit code the quit under way ends the player with (<see cref="BeginQuit"/>).</summary>
        private int _quitCode;
        /// <summary>Lane B229: a failing self-test line was logged in this run (<see cref="OutsideExitCode"/>).</summary>
        private bool _runFailed;
        /// <summary>Lane B229: a quit from outside (<see cref="WantsToQuit"/>) was refused over this movie and begun the
        /// safe way; the checks read it to say a run passed. Forget a movie's quits when the next opens.</summary>
        internal bool QuitFromOutside { get; private set; }
        /// <summary>Lane B229: the quit over the movie's own <see cref="Application.Quit"/> is being asked: the hook
        /// (<see cref="WantsToQuit"/>) lets it through, whenever the player raises it for that call.</summary>
        private bool _quitThrough;
        private int _quitFrame;
        /// <summary>
        /// Lane B229: whether the view's own quit (<see cref="QuitNow"/>) is still being asked: it was asked in frame
        /// <paramref name="asked"/> or the frame after (the player raises the hook for it off the script's stack, on its
        /// own loop). Two frames later the player still runs only if another hook refused it, and a quit asked from outside
        /// is judged again from then on, whatever else is true of the view (the review of lane B229: the clearing stood
        /// behind the movie's own return in <see cref="LateUpdate"/>, so after a quit over a movie, which closes it, it
        /// never ran).
        /// </summary>
        internal static bool OwnQuitBeingAsked(int asked, int now) => asked <= now && now <= asked + 1;
        /// <summary>Lane B229: how many quits from outside were begun over this movie (<see cref="QuitAttemptsMost"/>).</summary>
        private int _quitAttempts;
        /// <summary>Lane B229: when the decoder was last stopped with a seek still in flight (<see cref="Black"/>; wall time;
        /// negative infinity: never).</summary>
        private double _seekStopAt = double.NegativeInfinity;
        /// <summary>Lane B229: the longest seek of this movie in seconds, as the decoder reported it landed (-1: none).</summary>
        private double _longestSeek = -1;
        /// <summary>Lane B229: the longest seek of the run in seconds (-1: none); kept past <see cref="Close"/>, for the checks.</summary>
        internal static double LongestSeek = -1;

        /// <summary>
        /// Lane B229: how long a quit asked at <paramref name="now"/> must still wait for a decoder that is no longer busy:
        /// one stopped with a seek still in flight (<see cref="Black"/>) is not done stopping when <c>Stop()</c> returns
        /// (lane B226: stopped so and quit on the next frame, 0 of 4 players ended; 0.25 s later, 10 of 10), so the rest of
        /// <see cref="QuitSettle"/> since that stop (<paramref name="stoppedAt"/>; negative infinity: never) is waited.
        /// </summary>
        internal static double SettleLeft(double stoppedAt, double now)
            => stoppedAt > double.NegativeInfinity && now - stoppedAt < QuitSettle ? QuitSettle - (now - stoppedAt) : 0;

        /// <summary>
        /// Lane B229's review: the decoder is stopped at <paramref name="now"/> while the seek asked for at
        /// <paramref name="seekAt"/> (wall time; negative infinity: none unlanded) has not been reported landed: the moment
        /// a quit counts <see cref="QuitSettle"/> from (<see cref="SettleLeft"/>), else negative infinity (the stop leaves no
        /// seek in flight, and an earlier such moment stands). Any unlanded seek, however old, as the quit's own settle
        /// judges it (<see cref="QuitWait.Unlanded"/>): by the seek's own time (<see cref="SeekInFlight"/>) a slow machine's
        /// seek was left out when its movie was skipped or ended more than a second after it was asked, and a quit within
        /// <see cref="QuitSettle"/> of that stop went at once.
        /// </summary>
        internal static double SeekStoppedAt(double seekAt, double now) => SeekUnlanded(seekAt) ? now : double.NegativeInfinity;

        /// <summary>True from the quit asked until the player is told to quit: the view asks for no other seek and
        /// starts no other decoder meanwhile (one asked for as another lands would keep the player waiting for good).</summary>
        private bool _quitting;

        /// <summary>Lane B226: how many seeks the decoder has reported landed (<see cref="OnSeekCompleted"/>; it never
        /// goes back): a quit over a movie tells whether its seek landed by it.</summary>
        private long _seekLands;

        /// <summary>Lane B226: whether a seek was asked for at <paramref name="issued"/> (wall time; negative infinity:
        /// none unlanded).</summary>
        internal static bool SeekUnlanded(double issued) => issued > double.NegativeInfinity;

        /// <summary>Lane B226: whether a seek asked for at <paramref name="issued"/> (wall time; negative infinity: none
        /// unlanded) is in flight at <paramref name="now"/>: it is until it lands or its own time is over.</summary>
        internal static bool SeekInFlight(double issued, double now)
            => SeekUnlanded(issued) && now - issued < SeekGate.InFlight;

        /// <summary>Lane B226: how long the player still runs after its decoder was stopped with a seek in flight for a
        /// quit. Stopped so and quit on the next frame, 4 of 4 players did not end; quit this much later, 10 of 10 did.</summary>
        internal const double QuitSettle = 0.25;

        /// <summary>
        /// Lane B229: how long a quit waits for a seek that outlives its own time (<see cref="SeekGate.InFlight"/>). A seek
        /// in flight when the quit was asked is waited for until the decoder reports it landed, or this long after it was
        /// asked: before, it was given up on at its own second, the decoder was stopped with it still in flight and the quit
        /// might hang (the way that ended 0 of 4 players in lane B226). The longest real seeks measured (lane B229: a
        /// catch-up seek of 5 s) are 0.07 to 0.19 s on either box, 0.39 s with 8 threads spinning beside the player,
        /// 0.97 s with 16 on test-box's 16 cores and 0.73 s with 31 on local-box's 32: only a seek slower than any measured
        /// waits past its own second, and the quit still always ends, by <see cref="QuitBound"/> at the latest.
        /// </summary>
        internal const double QuitSeekMost = 3;

        /// <summary>
        /// Lane B229: the longest one quitting holds the player: the seek's wait, the settle and a tenth of a second for the
        /// frames. A seek that lands in its own time ends the player within the old bound (<see cref="SeekGate.InFlight"/>
        /// and the settle); only one that outlives it holds the window longer, to here.
        /// </summary>
        internal const double QuitBound = QuitSeekMost + QuitSettle + .1;

        /// <summary>
        /// Lane B229: how many quits from outside (<see cref="WantsToQuit"/>) are begun over one movie before the next is let
        /// through as it is: a begun quit ends the player within <see cref="QuitBound"/>, so one still running after two was
        /// not run (its wait never got a frame); the hook must not keep refusing for good.
        /// </summary>
        internal const int QuitAttemptsMost = 2;

        /// <summary>
        /// Lane B226: the wait of a quit over a movie (no Unity objects; wall times). It begins with the seek asked for
        /// when the quit was asked (<see cref="SeekAt"/>; negative infinity: none), with how many landings the decoder
        /// had reported then (<see cref="Lands"/>) and with when that was (<see cref="Asked"/>). The player runs on while
        /// that seek is unlanded (<see cref="Waiting"/>). Then the decoder is stopped: was the seek never reported landed
        /// (<see cref="Unlanded"/>: the movie went meanwhile and stopped the decoder with it), the player runs on
        /// <see cref="QuitSettle"/> more (<see cref="Settle"/>); did it land, or was none asked for, the quit is on the
        /// next frame.
        /// </summary>
        internal readonly struct QuitWait
        {
            internal QuitWait(double seekAt, long lands, double asked) { SeekAt = seekAt; Lands = lands; Asked = asked; }
            /// <summary>The wall time of the seek asked for when the quit was asked (negative infinity: none).</summary>
            internal double SeekAt { get; }
            /// <summary>How many landings the decoder had reported when the quit was asked.</summary>
            internal long Lands { get; }
            /// <summary>When the quit was asked (wall time).</summary>
            internal double Asked { get; }
            /// <summary>A seek was asked for when the quit was asked.</summary>
            internal bool Sought => SeekUnlanded(SeekAt);
            /// <summary>Lane B229: the seek was in flight by its own time (<see cref="SeekGate.InFlight"/>) when the quit
            /// was asked, however old.</summary>
            private bool Fresh => SeekInFlight(SeekAt, Asked);
            /// <summary>The seek is still to be waited for at <paramref name="now"/> (<paramref name="lands"/>: the
            /// landings the decoder has reported by then): until it lands. Lane B229: one in flight by its own time when
            /// the quit was asked is waited for until <see cref="QuitSeekMost"/> after it was asked, a slow one to land;
            /// one older than its own time already only until that time is over (as before: it is given up on).</summary>
            internal bool Waiting(double now, long lands) => Sought && lands == Lands && now - SeekAt < (Fresh ? QuitSeekMost : SeekGate.InFlight);
            /// <summary>The decoder never reported the seek landed (<paramref name="lands"/>: the landings it has reported
            /// by the stop): it is stopped with it in flight.</summary>
            internal bool Unlanded(long lands) => Sought && lands == Lands;
            /// <summary>How long the player still runs after the decoder was stopped for this quit
            /// (<paramref name="lands"/> as for <see cref="Unlanded"/>).</summary>
            internal double Settle(long lands) => Unlanded(lands) ? QuitSettle : 0;
        }

        /// <summary>Lane B226: whether a quit asked over a movie at <paramref name="askedAt"/> (wall time; negative
        /// infinity: never) is under way at <paramref name="now"/>: for as long as its wait can last
        /// (<see cref="QuitBound"/>, lane B229) and no longer, so that an ask whose wait never ended does not keep a later
        /// one from quitting.</summary>
        internal static bool QuitUnderWay(double askedAt, double now)
            => askedAt > double.NegativeInfinity && now - askedAt < QuitBound;

        /// <summary>
        /// The quit over the movie, asked at <paramref name="asked"/> (<paramref name="from"/>: who by). While a movie's
        /// decoder is busy, no other seek is asked for (<see cref="_quitting"/>) and the one in flight is waited for
        /// (<see cref="QuitWait.Waiting"/>); then the movie is closed (its decoder stopped: <see cref="Black"/> notes a seek
        /// still in flight, <see cref="SettleLeft"/>) and the player quits <see cref="QuitSettle"/> after a stop with a seek
        /// in flight, else on the next frame. A decoder stopped with a seek still in flight for less than that when the quit
        /// was asked (the movie had just closed by itself) gets the rest of that time, whoever stopped it (lane B229).
        /// </summary>
        private System.Collections.IEnumerator QuitOverMovie(string from, double asked)
        {
            double now = asked, settle = 0;
            _quitting = true;
            while (true)
            {
                double left = DecoderBusy ? 0 : SettleLeft(_seekStopAt, now);
                if (left > 0)
                {
                    Debug.Log(FormattableString.Invariant($"ffx: movies: quitting ({from}): the decoder was stopped with a seek still in flight {now - _seekStopAt:F2} s ago: the player quits {left:0.##} s later"));
                    yield return new WaitForSecondsRealtime((float)left);
                    yield return null;
                    now = Time.realtimeSinceStartupAsDouble;
                    if (!DecoderBusy && SettleLeft(_seekStopAt, now) <= 0) break; // a movie that opened meanwhile is quit over as any other
                    continue;
                }
                if (!DecoderBusy) break;
                var wait = new QuitWait(_seekAt, _seekLands, asked);
                while (wait.Waiting(now = Time.realtimeSinceStartupAsDouble, _seekLands)) yield return null;
                settle = wait.Settle(_seekLands); // asked before Close() forgets the seek
                // the line names the way taken: a decoder stopped with its seek still in flight is the case that did
                // not end the player in lane B226's runs, so a player that does not end says which way its quit went
                Debug.Log(!wait.Sought
                    ? $"ffx: movies: quitting over {MovieName} ({from}): no seek in flight"
                    : settle > 0
                        ? FormattableString.Invariant($"ffx: movies: quitting over {MovieName} ({from}): the seek in flight did not land {QuitSeekMost:0.##} s after it was asked (this quit waited {now - asked:F2} s); the decoder is stopped with it in flight and the player quits {settle:0.##} s later")
                        : FormattableString.Invariant($"ffx: movies: quitting over {MovieName} ({from}): the seek in flight landed after {now - asked:F2} s"));
                Close();
                Mute(true); // the movie's sound stays muted with its picture gone, to the quit
                settle = Math.Max(settle, SettleLeft(_seekStopAt, Time.realtimeSinceStartupAsDouble));
                if (settle > 0) yield return new WaitForSecondsRealtime((float)settle);
                break;
            }
            yield return null;
            QuitNow();
            _quitting = false;
        }

        /// <summary>Lane B226: what a picture of the window shows over the still card's box, and whether that is a card as
        /// it must be: the self-check's reading of the card (its rules, no Unity objects).</summary>
        internal static class CardPicture
        {
            /// <summary>A card's box may not be lighter than this on average (grey, 0-255).</summary>
            internal const float MeanMost = 128;
            /// <summary>How many pixels of writing a card's box shows at least, and how far in grey writing lies from the
            /// grey the box mostly is.</summary>
            internal const int InkLeast = 40, InkFar = 64;
            /// <summary>The box's edge, in pixels, left out of the reading: the card's own border is 3 at most.</summary>
            private const int Edge = 4;

            /// <summary>The box's mean grey, the grey the box mostly is (the card's own), its pixels of writing, and whether
            /// the whole picture is black.</summary>
            internal readonly struct Reading
            {
                internal readonly float Mean, Own;
                internal readonly int Ink;
                internal readonly bool Black;
                internal Reading(float mean, float own, int ink, bool black) { Mean = mean; Own = own; Ink = ink; Black = black; }
            }

            /// <summary>Reads the box (<paramref name="box"/>: the panel's rectangle, from its top left) off a picture of
            /// the whole window (<paramref name="pixels"/>: rows from the bottom).</summary>
            internal static Reading Read(Color32[] pixels, int width, int height, Rect box)
            {
                bool black = true;
                for (int i = 0; i < pixels.Length; i++)
                    if ((pixels[i].r | pixels[i].g | pixels[i].b) != 0) { black = false; break; }
                int x0 = Mathf.Clamp(Mathf.CeilToInt(box.xMin) + Edge, 0, width), x1 = Mathf.Clamp(Mathf.FloorToInt(box.xMax) - Edge, 0, width);
                int y0 = Mathf.Clamp(height - Mathf.FloorToInt(box.yMax) + Edge, 0, height), y1 = Mathf.Clamp(height - Mathf.CeilToInt(box.yMin) - Edge, 0, height);
                var greys = new System.Collections.Generic.List<float>(Mathf.Max(0, (x1 - x0) * (y1 - y0)));
                float sum = 0;
                for (int y = y0; y < y1; y++)
                    for (int x = x0; x < x1; x++)
                    {
                        if (x < 0 || y < 0 || x >= width || y >= height) continue;
                        Color32 p = pixels[y * width + x];
                        float grey = (p.r + p.g + p.b) / 3f;
                        greys.Add(grey);
                        sum += grey;
                    }
                if (greys.Count == 0) return new Reading(0, 0, 0, black);
                greys.Sort();
                float own = greys[greys.Count / 2];
                int ink = 0;
                foreach (float grey in greys) if (Math.Abs(grey - own) >= InkFar) ink++;
                return new Reading(sum / greys.Count, own, ink, black);
            }

            /// <summary>What is wrong with a card whose name is <paramref name="name"/> and whose picture read
            /// <paramref name="reading"/>: "" when nothing is. Lane B235: a picture that is black all over is always a
            /// fault, including while the thread pool is filled.</summary>
            internal static string Fault(string name, Reading reading)
            {
                if (name.Length == 0) return "the card shows no name (its text is empty)";
                if (reading.Black) return "the window's picture is black all over while the card shows";
                if (reading.Mean >= MeanMost) return $"the card is light (mean grey {reading.Mean:F0} over its box, {MeanMost:F0} at most)";
                if (reading.Ink < InkLeast) return $"the card shows no writing ({reading.Ink} px of it over its box, {InkLeast} at least)";
                return "";
            }
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
            LiveLook.Changed -= OnLookChanged;
            MovieFrameGenRuntime.Changed -= OnFrameGenModeChanged;
#if !UNITY_EDITOR
            Application.wantsToQuit -= WantsToQuit;
            Application.logMessageReceived -= OnLogLine;
#endif
            _video.errorReceived -= OnError;
            _video.seekCompleted -= OnSeekCompleted;
            Mute(false);
            _clipRecorder?.Dispose();
            _clipRecorder = null;
            _frameGen?.Dispose();
            _frameGen = null;
            _upscaler?.Dispose();
            _upscaler = null;
            _sideFill?.Dispose();
            _sideFill = null;
            ReleaseStill();
            Destroy(_settings);
        }
    }
}
