// FFXU (lane B61, background-power): far less CPU and GPU while the window is minimized or behind other windows.
#nullable enable
using System;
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
    /// The rules, kept pure for the EditMode tests. The game itself is never slowed: it runs on its own thread in the
    /// native core, the mix is pulled on Unity's audio thread, and the autosave is the game's. Only Unity's frame (the
    /// picture and the per-frame work that feeds it) is paced.
    /// </summary>
    internal static class BackgroundPolicy
    {
        /// <summary>Unfocused but visible: at most 30 frames a second. Hidden: the player loop at 10 Hz (input, the
        /// game's snapshots, the views' bookkeeping) and one frame in 10 drawn, one picture a second; 30 Hz while a movie
        /// is open (its decoder and a replacement's own soundtrack are paced by Unity's frame), still one picture a second.</summary>
        public const int UnfocusedCap = 30, HiddenLoopRate = 10, HiddenMovieLoopRate = 30;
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
        /// Full speed; else capped (unfocused) or nearly not drawn (hidden).</summary>
        public static FramePace Plan(WindowState state, bool savePower, FramePace player, bool movie = false)
        {
            if (!savePower || state == WindowState.Focused) return player;
            if (state == WindowState.Unfocused)
                return new FramePace(player.TargetFrameRate > 0 ? Math.Min(player.TargetFrameRate, UnfocusedCap) : UnfocusedCap, 0, 1);
            int rate = movie ? HiddenMovieLoopRate : HiddenLoopRate;
            return new FramePace(rate, 0, rate);
        }

        /// <summary><c>--background=full|save</c>: true for Full speed, false for Save power, null when absent or unknown.</summary>
        public static bool? ParseFullSpeed(string? value) => value?.Trim().ToLowerInvariant() switch
        {
            "full" or "full-speed" => true,
            "save" or "save-power" or "power" => false,
            _ => null,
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
            "--look-test", "--screen-bench", "--fx-sandbox", "--map-chest-check", "--pose-shots", "--setup-sea-stills",
            "--camera-cost",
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
        /// hidden and Save power is chosen. The game keeps its time, sound and autosave; the native core skips the draw
        /// that feeds its null device (the particle fill, the mesh draws, the shadow pass), from its next frame boundary.</summary>
        public static bool GameHidden(WindowState state, bool savePower) => savePower && state == WindowState.Hidden;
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

        private static bool? _argFullSpeed;
        private static bool _argRead;
        /// <summary>Full speed from <c>--background=</c>, or null when the command line doesn't say.</summary>
        internal static bool? CommandLineFullSpeed
        {
            get
            {
                if (!_argRead) { _argFullSpeed = BackgroundPolicy.ParseFullSpeed(GameSettings.Arg("background")); _argRead = true; }
                return _argFullSpeed;
            }
        }
        /// <summary>This run's choice: the command line over Settings (read live, so the row takes effect at once).</summary>
        internal static bool FullSpeed => CommandLineFullSpeed ?? UserSettings.Current.BackgroundFullSpeed;

        private WindowWatch? _watch;
        /// <summary>The game the hidden flag was last given to, and the value (lane B69): a game started later, or a
        /// new one after the title, is told again.</summary>
        private FFXU.Interop.FfxGame? _hiddenGame;
        private bool _hiddenSent;
        /// <summary>What the game was last told: its picture work stops (lane B69), for the self-check.</summary>
        internal static bool GameHiddenSent { get; private set; }
        private double _unfocusedSince = -1, _lastInput = double.NegativeInfinity, _lastGained = double.NegativeInfinity;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (Instance != null) return;
            // an unknown --background= value is not a request (it falls back to Settings, and a self-check stays unthrottled)
            if (GameSettings.Arg("background") is { } bg && BackgroundPolicy.ParseFullSpeed(bg) == null)
                Debug.LogWarning($"ffx: background: unknown --background={bg} (full or save); Settings' choice is used");
            bool asked = GameSettings.Flag("selftest-background") || CommandLineFullSpeed != null;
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
                + $"window state from {_watch?.Kind ?? "Unity's focus only"}");
        }

        private void OnApplicationQuit() => TellGame(false);

        private void OnDestroy()
        {
            if (Instance != this) return;
            GameHost.FocusChanged -= OnFocusChanged;
            _watch?.Dispose();
            _watch = null;
            Instance = null;
            State = WindowState.Focused;
            Apply(_player);
            TellGame(false);
            _hiddenGame = null;
            _hiddenSent = false;
            GameHiddenSent = false;
        }

        /// <summary>Settings' frame limit and VSync (OptionsPanel.ApplyFrameLimit): applied at once unless the window is
        /// in the background, where they are kept for its return.</summary>
        internal static void SetPlayerPace(int frameLimit, bool vsync)
        {
            _player = new FramePace(frameLimit, vsync ? 1 : 0, 1);
            _playerSet = true;
            // written even when unchanged, as before lane B61: a check may have set its own pace meanwhile
            Apply(Instance == null ? _player : BackgroundPolicy.Plan(State, !FullSpeed, _player, MovieOpen), force: true);
        }

        private void OnFocusChanged(bool focused) { if (focused) _lastGained = Time.realtimeSinceStartupAsDouble; }
        private void OnApplicationFocus(bool focused) { if (focused) _lastGained = Time.realtimeSinceStartupAsDouble; }

        private void Update()
        {
            if (OnDemandRendering.willCurrentFrameRender) RenderedFrames++;
            double now = Time.realtimeSinceStartupAsDouble;
            if (InputHere()) _lastInput = now;
            // while the player's pace is in force, a pace someone else set (a bench, a check) becomes the one to come back to
            if (_applied.Equals(BackgroundPolicy.Plan(State, !FullSpeed, _player, MovieOpen)) && _applied.Equals(_player))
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
            if (leavingHidden) TellGame(BackgroundPolicy.GameHidden(state, !FullSpeed));
            if (state != State)
            {
                State = state;
                ChangedFrame = Time.frameCount;
                ChangedAt = leavingHidden ? Time.realtimeSinceStartupAsDouble : now;
                var pace = BackgroundPolicy.Plan(state, !FullSpeed, _player, MovieOpen);
                Debug.Log($"ffx: background: {state} at frame {Time.frameCount} (focus {unityFocused}, window {probe}) -> {pace}");
            }
            // every frame: a change of the row ("In the background") takes effect at once; Apply returns when unchanged
            Apply(BackgroundPolicy.Plan(State, !FullSpeed, _player, MovieOpen));
            TellGame(BackgroundPolicy.GameHidden(State, !FullSpeed));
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
