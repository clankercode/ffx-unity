// FFXU (lanes B61, B69, B81): far less CPU and GPU while the window is minimized or behind other windows,
// optional pause while minimized, and configurable unfocused frame limit.
#nullable enable
using System;
using System.Globalization;
using UnityEngine;
using UnityEngine.Rendering;

namespace FFXU.Runtime
{
    /// <summary>The window as <see cref="BackgroundPower"/> sees it.</summary>
    internal enum WindowState { Focused, Unfocused, Hidden }

    /// <summary>What the window system says about the player's own window (<see cref="WindowWatch"/>).</summary>
    internal enum WindowProbe { Unknown, Active, Inactive, Hidden }

    /// <summary>A frame pace: <c>Application.targetFrameRate</c>, <c>QualitySettings.vSyncCount</c> and
    /// <c>OnDemandRendering.renderFrameInterval</c> (1: every frame is drawn).</summary>
    internal readonly struct FramePace : IEquatable<FramePace>
    {
        public readonly int TargetFrameRate, VSyncCount, RenderInterval;
        public FramePace(int targetFrameRate, int vSyncCount, int renderInterval)
        {
            TargetFrameRate = targetFrameRate; VSyncCount = vSyncCount; RenderInterval = Math.Max(1, renderInterval);
        }
        public bool Equals(FramePace o) => TargetFrameRate == o.TargetFrameRate && VSyncCount == o.VSyncCount && RenderInterval == o.RenderInterval;
        public override bool Equals(object? o) => o is FramePace p && Equals(p);
        public override int GetHashCode() => (TargetFrameRate * 31 + VSyncCount) * 31 + RenderInterval;
        public override string ToString() => $"limit {(TargetFrameRate < 0 ? "none" : TargetFrameRate.ToString())}, vsync {VSyncCount}, "
            + (RenderInterval == 1 ? "every frame drawn" : $"1 frame in {RenderInterval} drawn");
    }

    /// <summary>
    /// The rules, kept pure for the EditMode tests. By default ("Pause while minimized" Off) the game itself is never
    /// slowed: it runs on its own thread in the native core, the mix is pulled on Unity's audio thread, and the
    /// autosave is the game's; only Unity's frame (and, while minimized with Save power, the game's null-device draw)
    /// is paced. With "Pause while minimized" On, minimizing (<see cref="WindowState.Hidden"/> only, never Unfocused)
    /// holds the game at its update boundary and holds its sound in place until restore.
    /// </summary>
    internal static class BackgroundPolicy
    {
        /// <summary>Default unfocused frame limit (30 fps). Hidden: the player loop at 10 Hz (input, the game's
        /// snapshots, the views' bookkeeping) and one frame in 10 drawn, one picture a second; 30 Hz while a movie is
        /// open and running (its decoder and a replacement's own soundtrack are paced by Unity's frame), still one
        /// picture a second.</summary>
        public const int DefaultUnfocusedCap = 30, HiddenLoopRate = 10, HiddenMovieLoopRate = 30;
        /// <summary>Seconds Unity's focus must stay lost before the unfocused cap applies (a KDE focus flap, lane B20,
        /// reports "lost" and "gained" within a frame or two), and seconds after a key or click in the window during
        /// which it counts as focused whatever the focus events said (build 033's lost focus with keys still arriving).</summary>
        public const double UnfocusedDelay = 0.5, InputGrace = 2;
        /// <summary>Seconds a fresh "focus gained" or a key outranks the window system's "hidden": the watch reads every
        /// 100 ms while hidden, so a restore is never held back by a stale reading, and a missing "focus lost" on minimize
        /// (focus events are not trusted on KDE) can't keep a minimized window at full speed.</summary>
        public const double FreshEvidence = 0.5;

        /// <summary>The window's state from Unity's focus, the window system's word (Unknown where there is none: a
        /// Wayland window, a headless run), how long Unity's focus has been lost while the window system didn't say
        /// Active, the seconds since the last key or click in the window, and since Unity last reported "focus gained".</summary>
        public static WindowState Classify(bool unityFocused, WindowProbe probe, double unfocusedFor, double sinceInput,
            double sinceGained = double.PositiveInfinity)
        {
            if (probe == WindowProbe.Hidden && sinceInput >= FreshEvidence && sinceGained >= FreshEvidence) return WindowState.Hidden;
            if (unityFocused || probe == WindowProbe.Active || sinceInput < InputGrace) return WindowState.Focused;
            if (probe == WindowProbe.Hidden) return WindowState.Focused; // fresh evidence of a return, focus not settled yet
            return unfocusedFor >= UnfocusedDelay ? WindowState.Unfocused : WindowState.Focused;
        }

        /// <summary>The pace for <paramref name="state"/>: the player's own when focused or when "In the background" is
        /// Full speed; else capped to <paramref name="unfocusedCap"/> (unfocused, never above the player's own limit;
        /// &lt;= 0 means Unlimited, keeping the player's pace) or nearly not drawn (hidden). <paramref name="autoInput"/>
        /// (lane B322): FFXU itself is sending input to the game (a cutscene skip's taps, decided once per frame), so
        /// an unfocused window keeps the player's pace until it stops; a hidden window is paced as before.</summary>
        public static FramePace Plan(WindowState state, bool savePower, FramePace player, bool movie = false,
            int unfocusedCap = DefaultUnfocusedCap, bool pauseWhenMinimized = false, bool autoInput = false)
        {
            if (!savePower || state == WindowState.Focused) return player;
            if (state == WindowState.Unfocused)
            {
                if (autoInput || unfocusedCap <= 0) return player;
                return new FramePace(player.TargetFrameRate > 0 ? Math.Min(player.TargetFrameRate, unfocusedCap) : unfocusedCap, 0, 1);
            }
            int rate = movie && !pauseWhenMinimized ? HiddenMovieLoopRate : HiddenLoopRate;
            return new FramePace(rate, 0, rate);
        }

        /// <summary><c>--background=full|save</c>: true for Full speed, false for Save power, null when absent or unknown.</summary>
        public static bool? ParseFullSpeed(string? value) => value?.Trim().ToLowerInvariant() switch
        {
            "full" or "full-speed" => true,
            "save" or "save-power" or "power" => false,
            _ => null,
        };

        /// <summary><c>--minimized=pause|run</c>: true to pause the game and its sound while minimized, false to keep
        /// running, null when absent or unknown.</summary>
        public static bool? ParsePauseMinimized(string? value) => value?.Trim().ToLowerInvariant() switch
        {
            "pause" or "paused" or "on" or "true" => true,
            "run" or "running" or "off" or "false" => false,
            _ => null,
        };

        /// <summary><c>--unfocused-fps=N|unlimited</c>: a positive frame cap (1..1000), -1 for Unlimited (no extra cap
        /// beyond the player's own frame limit), or null when absent or unknown.</summary>
        public static int? ParseUnfocusedFps(string? value)
        {
            if (string.IsNullOrWhiteSpace(value)) return null;
            string s = value.Trim().ToLowerInvariant();
            if (s is "unlimited" or "none" or "off" or "full" or "match" or "player" or "-1") return -1;
            if (int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out int fps) && fps >= 1 && fps <= 1000)
                return fps;
            return null;
        }

        /// <summary>Steps <paramref name="current"/> through <see cref="UserSettings.UnfocusedFrameLimits"/>.</summary>
        public static int StepUnfocusedCap(int current, int delta)
        {
            var caps = UserSettings.UnfocusedFrameLimits;
            int idx = Array.IndexOf(caps, current);
            if (idx < 0)
            {
                if (current <= 0) idx = caps.Length - 1;
                else
                {
                    idx = 0;
                    int best = int.MaxValue;
                    for (int i = 0; i < caps.Length; i++)
                    {
                        if (caps[i] <= 0) continue;
                        int diff = Math.Abs(caps[i] - current);
                        if (diff < best) { best = diff; idx = i; }
                    }
                }
            }
            int n = caps.Length;
            return caps[((idx + delta) % n + n) % n];
        }

        public static string UnfocusedLabel(int cap) => cap switch
        {
            <= 0 => "Unlimited",
            15 => "15 fps",
            30 => "30 fps",
            60 => "60 fps",
            90 => "90 fps",
            120 => "120 fps",
            _ => $"{cap} fps",
        };

        /// <summary>Whether this run may pace itself at all. Not in the editor or batch mode; not in self-checks and
        /// <c>--assume-focus</c> runs (their frame rates are theirs), unless the run asks for it (<c>--selftest-background</c>
        /// or an explicit <c>--background=</c>).</summary>
        public static bool Allowed(bool editor, bool batch, bool assumeFocus, bool selfEnding, bool asked) =>
            !editor && !batch && (asked || !(assumeFocus || selfEnding));

        /// <summary>Checks and benches that end the run themselves but aren't <see cref="Boot.SelfEndingFlags"/>: each sets
        /// its own frame rate (most of them unlimited), and on the test box's desktop the focus moves whenever another
        /// player opens a window, so a throttle would cap their timings at 30 fps (LookTest fails on it).</summary>
        internal static readonly string[] CheckFlags =
        {
            "--look-test", "--screen-bench", "--fx-sandbox", "--map-chest-check", "--map-primer-check", "--pose-shots",
            "--setup-sea-stills", "--camera-cost",
        };

        /// <summary>Whether <paramref name="args"/> run a self-ending check: <see cref="Boot.IsSelfEnding"/>, the picture
        /// and timing checks (<see cref="Setup.LoadingScreen.PictureFlags"/>) and <see cref="CheckFlags"/>.</summary>
        public static bool IsCheckRun(string[] args)
        {
            if (Boot.IsSelfEnding(args)) return true;
            foreach (string arg in args)
            {
                foreach (string flag in Setup.LoadingScreen.PictureFlags) if (arg.StartsWith(flag, StringComparison.Ordinal)) return true;
                foreach (string flag in CheckFlags) if (arg.StartsWith(flag, StringComparison.Ordinal)) return true;
            }
            return false;
        }

        public static string Label(bool fullSpeed) => fullSpeed ? "Full speed" : "Save power";

        /// <summary>Whether the game's own picture work stops (lane B69, <c>ffxu_set_hidden</c>): only while the window is
        /// hidden, Save power is chosen, and the game is not paused while minimized. The game keeps its time, sound and
        /// autosave; the native core skips the draw that feeds its null device, from its next frame boundary.</summary>
        public static bool GameHidden(WindowState state, bool savePower, bool pauseWhenMinimized = false) =>
            savePower && !pauseWhenMinimized && state == WindowState.Hidden;

        /// <summary>Whether the game and its sound are held paused (lane B81): only while minimized
        /// (<see cref="WindowState.Hidden"/>) with "Pause while minimized" on; never while unfocused.</summary>
        public static bool GamePaused(WindowState state, bool pauseWhenMinimized) =>
            pauseWhenMinimized && state == WindowState.Hidden;

        /// <summary>Lane B322: whether <see cref="Plan"/> gives an unfocused window the player's pace because FFXU is
        /// sending input, where it would otherwise cap it (false for a hidden window, Full speed, or an Unlimited cap,
        /// where nothing is lifted).</summary>
        public static bool Lifted(WindowState state, bool savePower, int unfocusedCap, bool autoInput) =>
            savePower && state == WindowState.Unfocused && autoInput && unfocusedCap > 0;
    }

    /// <summary>
    /// Settings › Display › "In the background" (Save power by default; <c>--background=full|save</c>). While the
    /// window is minimized or otherwise hidden, Unity's frame runs at 10 Hz and draws one picture a second; while
    /// another window has the focus it is capped at 30 fps. Focused, nothing changes: the player's frame limit and VSync
    /// as Settings applied them. The window's state is read off the main thread (<see cref="WindowWatch"/>: the X11
    /// window's <c>WM_STATE</c>/<c>_NET_WM_STATE_HIDDEN</c> and the root's <c>_NET_ACTIVE_WINDOW</c>, or Windows'
    /// <c>IsIconic</c>/foreground window), a few times a second; Unity's focus events and keys pressed in the window
    /// count too. Coming back restores the player's pace at the next frame: no resolution is changed, so there is
    /// nothing to flash, and the last picture stays on screen until the first new one.
    /// </summary>
    [DefaultExecutionOrder(-2000)]
    [DisallowMultipleComponent]
    internal sealed class BackgroundPower : MonoBehaviour
    {
        internal static BackgroundPower? Instance { get; private set; }
        /// <summary>The player's own pace (Settings' frame limit and VSync).</summary>
        private static FramePace _player = new(-1, 0, 1);
        private static bool _playerSet;
        private static FramePace _applied = new(int.MinValue, -1, 1);
        internal static WindowState State { get; private set; } = WindowState.Focused;
        internal static FramePace Applied => _applied;
        internal static FramePace Player => _player;
        /// <summary>Frames whose picture was drawn (<see cref="OnDemandRendering.willCurrentFrameRender"/>), for the self-check.</summary>
        internal static long RenderedFrames { get; private set; }
        /// <summary>The frame and the time the state last changed, for the self-check.</summary>
        internal static int ChangedFrame { get; private set; } = -1;
        internal static double ChangedAt { get; private set; }

        // Self-check overrides (--selftest-background): Unity's focus and the window system's word as a test sets them.
        internal static bool? TestUnityFocus;
        internal static WindowProbe? TestProbe;
        // EditMode test overrides for command-line pinning in OptionsPanel.
        internal static bool? TestCommandLineFullSpeed;
        internal static bool? TestCommandLinePauseMinimized;
        internal static int? TestCommandLineUnfocusedFps;

        private static bool? _argFullSpeed, _argPauseMinimized;
        private static int? _argUnfocusedFps;
        private static bool _argRead, _argPauseRead, _argUnfocusedRead;
        /// <summary>Full speed from <c>--background=</c>, or null when the command line doesn't say.</summary>
        internal static bool? CommandLineFullSpeed
        {
            get
            {
                if (TestCommandLineFullSpeed != null) return TestCommandLineFullSpeed;
                if (!_argRead) { _argFullSpeed = BackgroundPolicy.ParseFullSpeed(GameSettings.Arg("background")); _argRead = true; }
                return _argFullSpeed;
            }
        }
        /// <summary>Pause while minimized from <c>--minimized=</c>, or null when the command line doesn't say.</summary>
        internal static bool? CommandLinePauseMinimized
        {
            get
            {
                if (TestCommandLinePauseMinimized != null) return TestCommandLinePauseMinimized;
                if (!_argPauseRead) { _argPauseMinimized = BackgroundPolicy.ParsePauseMinimized(GameSettings.Arg("minimized")); _argPauseRead = true; }
                return _argPauseMinimized;
            }
        }
        /// <summary>Unfocused frame limit from <c>--unfocused-fps=</c>, or null when the command line doesn't say.</summary>
        internal static int? CommandLineUnfocusedFps
        {
            get
            {
                if (TestCommandLineUnfocusedFps != null) return TestCommandLineUnfocusedFps;
                if (!_argUnfocusedRead) { _argUnfocusedFps = BackgroundPolicy.ParseUnfocusedFps(GameSettings.Arg("unfocused-fps")); _argUnfocusedRead = true; }
                return _argUnfocusedFps;
            }
        }
        /// <summary>This run's choices: the command line over Settings (read live, so the rows take effect at once).</summary>
        internal static bool FullSpeed => CommandLineFullSpeed ?? UserSettings.Current.BackgroundFullSpeed;
        internal static bool PauseWhileMinimized => CommandLinePauseMinimized ?? UserSettings.Current.PauseWhileMinimized;
        internal static int UnfocusedFps => CommandLineUnfocusedFps ?? UserSettings.Current.UnfocusedFrameLimit;

        private static readonly PauseHolds.Owner PauseOwner = new("Pause while minimized");
        private static readonly PauseHolds.Owner AudioOwner = new("Pause while minimized");
        private WindowWatch? _watch;
        /// <summary>The game the hidden flag was last given to, and the value (lane B69): a game started later, or a
        /// new one after the title, is told again.</summary>
        private FFXU.Interop.FfxGame? _hiddenGame;
        private bool _hiddenSent;
        /// <summary>The host/game we currently hold paused (lane B81), and whether our sound hold is active.</summary>
        private GameHost? _pausedHost;
        private FFXU.Interop.FfxGame? _pausedGame;
        private bool _pauseHeld, _audioHeld;
        /// <summary>What the game was last told: its picture work stops (lane B69), or it is paused (lane B81), for the self-check.</summary>
        internal static bool GameHiddenSent { get; private set; }
        internal static bool GamePausedSent { get; private set; }
        private double _unfocusedSince = -1, _lastInput = double.NegativeInfinity, _lastGained = double.NegativeInfinity;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (Instance != null) return;
            // unknown values are not requests (they fall back to Settings, and a self-check stays unthrottled)
            if (GameSettings.Arg("background") is { } bg && BackgroundPolicy.ParseFullSpeed(bg) == null)
                Debug.LogWarning($"ffx: background: unknown --background={bg} (full or save); Settings' choice is used");
            if (GameSettings.Arg("minimized") is { } min && BackgroundPolicy.ParsePauseMinimized(min) == null)
                Debug.LogWarning($"ffx: background: unknown --minimized={min} (pause or run); Settings' choice is used");
            if (GameSettings.Arg("unfocused-fps") is { } ufps && BackgroundPolicy.ParseUnfocusedFps(ufps) == null)
                Debug.LogWarning($"ffx: background: unknown --unfocused-fps={ufps} (1-1000 or unlimited); Settings' choice is used");
            bool asked = GameSettings.Flag("selftest-background")
                || CommandLineFullSpeed != null
                || CommandLinePauseMinimized != null
                || CommandLineUnfocusedFps != null;
            if (!BackgroundPolicy.Allowed(Application.isEditor, Application.isBatchMode, GameSettings.Flag("assume-focus"),
                    BackgroundPolicy.IsCheckRun(Environment.GetCommandLineArgs()), asked))
            {
                Debug.Log("ffx: background: off for this run (a self-check, --assume-focus, the editor or batch mode)");
                return;
            }
            var host = new GameObject("FFXU background power") { hideFlags = HideFlags.HideAndDontSave };
            DontDestroyOnLoad(host);
            host.AddComponent<BackgroundPower>();
        }

        private void Awake()
        {
            Instance = this;
            if (!_playerSet) _player = new FramePace(Application.targetFrameRate, QualitySettings.vSyncCount, 1);
            _watch = WindowWatch.Start();
            GameHost.FocusChanged += OnFocusChanged;
            Debug.Log($"ffx: background: {BackgroundPolicy.Label(FullSpeed)}{(CommandLineFullSpeed != null ? " (command line)" : "")}; "
                + $"pause while minimized {(PauseWhileMinimized ? "On" : "Off")}{(CommandLinePauseMinimized != null ? " (command line)" : "")}; "
                + $"unfocused limit {BackgroundPolicy.UnfocusedLabel(UnfocusedFps)}{(CommandLineUnfocusedFps != null ? " (command line)" : "")}; "
                + $"window state from {_watch?.Kind ?? "Unity's focus only"}");
        }

        private void OnApplicationQuit()
        {
            TellPause(false);
            TellGame(false);
        }

        private void OnDestroy()
        {
            if (Instance != this) return;
            GameHost.FocusChanged -= OnFocusChanged;
            _watch?.Dispose();
            _watch = null;
            Instance = null;
            State = WindowState.Focused;
            Apply(_player);
            TellPause(false);
            TellGame(false);
            _hiddenGame = null;
            _hiddenSent = false;
            GameHiddenSent = false;
            GamePausedSent = false;
        }

        /// <summary>Settings' frame limit and VSync (OptionsPanel.ApplyFrameLimit): applied at once unless the window is
        /// in the background, where they are kept for its return.</summary>
        internal static void SetPlayerPace(int frameLimit, bool vsync)
        {
            _player = new FramePace(frameLimit, vsync ? 1 : 0, 1);
            _playerSet = true;
            // written even when unchanged, as before lane B61: a check may have set its own pace meanwhile
            Apply(Instance == null ? _player : BackgroundPolicy.Plan(State, !FullSpeed, _player, MovieOpen, UnfocusedFps, PauseWhileMinimized, AutoInput), force: true);
        }

        private void OnFocusChanged(bool focused) { if (focused) _lastGained = Time.realtimeSinceStartupAsDouble; }
        private void OnApplicationFocus(bool focused) { if (focused) _lastGained = Time.realtimeSinceStartupAsDouble; }

        /// <summary>Lane B322: FFXU itself is sending input to the game (a cutscene skip running). Its taps are decided
        /// once per frame, so the unfocused frame limit would slow a skip in another window to a tap every few frames;
        /// while it runs the window keeps the player's pace.</summary>
        internal static bool AutoInput => !PlantNoLift && GameHost.Instance is { AutoInputHeld: true };

        /// <summary>Lane B322: <c>--selftest-cutscene-skip --skip-plant-cap</c> keeps the unfocused limit during a skip, to
        /// measure what the limit costs the skip.</summary>
        internal static bool PlantNoLift;
        /// <summary>Whether the lift was in force last frame (its two log lines are written at its changes only).</summary>
        private bool _liftLogged;

        private void Update()
        {
            if (OnDemandRendering.willCurrentFrameRender) RenderedFrames++;
            double now = Time.realtimeSinceStartupAsDouble;
            if (InputHere()) _lastInput = now;
            bool savePower = !FullSpeed, pauseMinimized = PauseWhileMinimized;
            int unfocusedCap = UnfocusedFps;
            bool autoInput = AutoInput;
            // while the player's pace is in force, a pace someone else set (a bench, a check) becomes the one to come back to
            if (_applied.Equals(BackgroundPolicy.Plan(State, savePower, _player, MovieOpen, unfocusedCap, pauseMinimized, autoInput)) && _applied.Equals(_player))
            {
                var real = new FramePace(Application.targetFrameRate, QualitySettings.vSyncCount, OnDemandRendering.renderFrameInterval);
                if (!real.Equals(_applied)) { _player = real; _applied = real; }
            }
            bool unityFocused = TestUnityFocus ?? (GameHost.Instance is { } host ? host.Focused : Application.isFocused);
            var probe = TestProbe ?? _watch?.Probe ?? WindowProbe.Unknown;
            if (!unityFocused && probe != WindowProbe.Active) { if (_unfocusedSince < 0) _unfocusedSince = now; }
            else _unfocusedSince = -1;
            bool test = TestUnityFocus != null;
            var state = BackgroundPolicy.Classify(unityFocused, probe, _unfocusedSince < 0 ? 0 : now - _unfocusedSince,
                test ? double.PositiveInfinity : now - _lastInput, test ? double.PositiveInfinity : now - _lastGained);
            bool leavingHidden = State == WindowState.Hidden && state != WindowState.Hidden;
            if (leavingHidden)
            {
                TellPause(BackgroundPolicy.GamePaused(state, pauseMinimized));
                TellGame(BackgroundPolicy.GameHidden(state, savePower, pauseMinimized));
            }
            bool lifted = BackgroundPolicy.Lifted(state, savePower, unfocusedCap, autoInput);
            if (state != State)
            {
                State = state;
                ChangedFrame = Time.frameCount;
                ChangedAt = leavingHidden ? Time.realtimeSinceStartupAsDouble : now;
                var pace = BackgroundPolicy.Plan(state, savePower, _player, MovieOpen, unfocusedCap, pauseMinimized, autoInput);
                string pauseNote = BackgroundPolicy.GamePaused(state, pauseMinimized) ? "; game paused" : "";
                string liftNote = lifted ? "; limit lifted (FFXU is sending input)" : "";
                Debug.Log($"ffx: background: {state} at frame {Time.frameCount} (focus {unityFocused}, window {probe}) -> {pace}{pauseNote}{liftNote}");
            }
            // Lane B322: the lift is said when it starts and ends for this window. Not for every skip: a focused or hidden
            // window, Full speed and an Unlimited limit have none to lift (review: it was said for each of those too).
            if (lifted != _liftLogged)
            {
                _liftLogged = lifted;
                Debug.Log(lifted
                    ? $"ffx: background: FFXU is sending input to the game (a cutscene skip): the unfocused frame limit is lifted until it stops (the window's own pace {_player})"
                    : $"ffx: background: the limit lifted for FFXU's input is over: the window's own pace applies again (unfocused limit {BackgroundPolicy.UnfocusedLabel(unfocusedCap)})");
            }
            // every frame: changes to the Display rows take effect at once; Apply/Tell* return when unchanged
            Apply(BackgroundPolicy.Plan(State, savePower, _player, MovieOpen, unfocusedCap, pauseMinimized, autoInput));
            TellPause(BackgroundPolicy.GamePaused(State, pauseMinimized));
            TellGame(BackgroundPolicy.GameHidden(State, savePower, pauseMinimized));
        }

        /// <summary>Holds or releases the game's update boundary (<see cref="GameHost.HoldPause"/>) and shared sound
        /// hold (<see cref="AudioPause"/>) while minimized with "Pause while minimized" on.</summary>
        private void TellPause(bool pause)
        {
            if (pause)
            {
                if (!_audioHeld)
                {
                    AudioPause.Hold(AudioOwner, true);
                    _audioHeld = true;
                }
                else
                {
                    AudioPause.SyncNative();
                }
                var host = GameHost.Instance;
                var game = host?.Game;
                if (host == null || !host.Started || game == null || !game.IsRunning)
                {
                    if (_pauseHeld && _pausedHost != null) _pausedHost.HoldPause(PauseOwner, false);
                    _pausedHost = null;
                    _pausedGame = null;
                    _pauseHeld = false;
                    GamePausedSent = false;
                    return;
                }
                if (_pauseHeld && ReferenceEquals(host, _pausedHost) && ReferenceEquals(game, _pausedGame)) return;
                if (_pauseHeld && _pausedHost != null) _pausedHost.HoldPause(PauseOwner, false);
                host.HoldPause(PauseOwner, true, out bool refused);
                if (refused)
                {
                    // lane B520 item 1: GameHost already took the refused hold back; nothing of ours is counted
                    _pausedHost = null;
                    _pausedGame = null;
                    _pauseHeld = false;
                    GamePausedSent = false;
                    return;
                }
                _pausedHost = host;
                _pausedGame = game;
                _pauseHeld = true;
                GamePausedSent = true;
                Debug.Log($"ffx: background: paused the game and sound while minimized (frame {Time.frameCount})");
            }
            else
            {
                bool wasPaused = _pauseHeld || _audioHeld;
                if (_audioHeld)
                {
                    AudioPause.Hold(AudioOwner, false);
                    _audioHeld = false;
                }
                if (_pauseHeld)
                {
                    (_pausedHost ?? GameHost.Instance)?.HoldPause(PauseOwner, false);
                    _pausedHost = null;
                    _pausedGame = null;
                    _pauseHeld = false;
                }
                GamePausedSent = false;
                if (wasPaused)
                    Debug.Log($"ffx: background: resumed the game and sound (frame {Time.frameCount})");
            }
        }

        /// <summary>Gives the game the hidden flag when it or the game changed (one native call per change).</summary>
        private void TellGame(bool hidden)
        {
            var game = GameHost.Instance?.Game;
            if (game == null || !game.IsRunning) { _hiddenGame = null; return; }
            if (ReferenceEquals(game, _hiddenGame) && hidden == _hiddenSent) return;
            double t0 = Time.realtimeSinceStartupAsDouble;
            if (!game.SetHidden(hidden)) return;
            double waitMs = (Time.realtimeSinceStartupAsDouble - t0) * 1000.0;
            Debug.Log(hidden
                ? $"ffx: background: the game's picture work stops (frame {Time.frameCount})"
                : $"ffx: background: the game's picture work runs (frame {Time.frameCount}, waited {waitMs:F1} ms)");
            _hiddenGame = game;
            _hiddenSent = hidden;
            GameHiddenSent = hidden;
        }

        private static bool MovieOpen => Media.MovieView.Instance is { IsActive: true };

        /// <summary>A key, mouse button or pad button pressed this frame, or a pad's stick held over halfway: someone is
        /// playing (a pad-only player keeps the window at full pace through a focus flap).</summary>
        private static bool InputHere()
        {
            var keys = UnityEngine.InputSystem.Keyboard.current;
            if (keys != null && keys.anyKey.wasPressedThisFrame) return true;
            var mouse = UnityEngine.InputSystem.Mouse.current;
            if (mouse != null && (mouse.leftButton.wasPressedThisFrame || mouse.rightButton.wasPressedThisFrame)) return true;
            foreach (var pad in UnityEngine.InputSystem.Gamepad.all)
            {
                if (GameInput.PressedPad(pad) != 0 || pad.leftTrigger.wasPressedThisFrame || pad.rightTrigger.wasPressedThisFrame) return true;
                if (pad.leftStick.ReadValue().sqrMagnitude > 0.25f || pad.rightStick.ReadValue().sqrMagnitude > 0.25f) return true;
            }
            return false;
        }

        private static void Apply(FramePace pace, bool force = false)
        {
            if (!force && pace.Equals(_applied)) return;
            _applied = pace;
            QualitySettings.vSyncCount = pace.VSyncCount;
            Application.targetFrameRate = pace.TargetFrameRate;
            if (OnDemandRendering.renderFrameInterval != pace.RenderInterval) OnDemandRendering.renderFrameInterval = pace.RenderInterval;
        }

        /// <summary>For the self-check: what reads the window's state ("X11 (xcb)", "Windows", or null).</summary>
        internal string? WatchKind => _watch?.Kind;
        /// <summary>For the self-check: asks the window manager to minimize the window (ICCCM <c>WM_CHANGE_STATE</c>
        /// Iconic, as <c>xdotool windowminimize</c> does). False where the window can't be reached.</summary>
        internal bool Minimize() => _watch?.Minimize() ?? false;
        /// <summary>For the self-check: maps the window again and asks for it to be activated.</summary>
        internal bool Restore() => _watch?.Restore() ?? false;
    }
}
