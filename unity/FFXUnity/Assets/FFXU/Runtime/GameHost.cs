// Ported from gd-ffx (https://github.com/yutamago/gd-ffx, commit dc64581), godot/src/GameHost.cs.
// Copyright (c) the gd-ffx contributors. Licensed under MIT OR Apache-2.0
// (see THIRD-PARTY-NOTICES.md). Changes for Unity: scene lifecycle, input/audio and private data paths.
#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using FFXU.Interop;
using UnityEngine;

namespace FFXU.Runtime
{
    [DefaultExecutionOrder(-1000)]
    [DisallowMultipleComponent]
    public sealed partial class GameHost : MonoBehaviour, Cameras.IFreeCamPauseHost
    {
        public static GameHost? Instance { get; private set; }
        public FfxGame? Game { get; private set; }
        public GameStateView View { get; } = new();
        public string? GameDirectory { get; private set; }
        public bool Started { get; private set; }
        public string Error { get; private set; } = "";
        /// <summary>Lane B220: true once a running native game thread has stopped unexpectedly.</summary>
        public bool GameStopped { get; private set; }
        public string StoppedReason { get; private set; } = "";
        public string StoppedReport { get; private set; } = "";
        /// <summary>Whether the game's start-up opening runs for FFXU's UI to draw (set at the boot; false on a reattach).</summary>
        public bool NativeOpening { get; private set; }
        internal bool BootsToDevSave { get; private set; }
        /// <summary>
        /// Asked once, just before the core starts (set it in a BeforeSceneLoad hook): true runs the game's opening
        /// for the UI to draw and finish; false or unset ends it on its first frame, as a developer save does.
        /// </summary>
        public static Func<bool>? WantNativeOpening { get; set; }
        public long AudioFrames => _audio == null ? 0 : _audio.PulledFrames;
        private GameInput _input = new();
        private readonly HashSet<object> _captors = new();
        private GameAudio? _audio;
        private BootSelfTest? _selfTest;
        private bool _focused, _assumeFocus, _requestOpen, _pcCaptured, _settingFocus;
        private int _devsave;
        /// <summary>
        /// True while the player window has the focus (<c>--assume-focus</c> keeps it true). A key pressed in the
        /// window proves it for the frame whatever Unity's last focus event said (<see cref="KeyPressedHere"/>), and
        /// that is settled on the frame's first read, here: the readers before <see cref="Update"/> (the test helper
        /// and the debug views, which run first) and the ones inside it (the PC menu's keys) all get the same answer.
        /// Lane B212: the regain came in Update, after the PC menu's keys were read, so the first Esc after a focus
        /// flap, the press that proved the focus, opened nothing.
        /// </summary>
        internal bool Focused => _focused || !_settingFocus && SettleFocus();
        private byte[]? _startupPack;
        private bool _startupPackClassic;
        private byte[]? _startupPackResult;
        private string _startupPackKey = "";
        private bool _wasOnTitleMap;
        private const double StartupPackTimeout = 15;
        private double _startupPackDeadline, _startupPackNextStart;
        private bool _startupPackSawTitle, _startupPackTrace;
        private (int Map, int PreviousMap, bool MapChange, uint EventFrame)? _startupPackLastWorld;
        internal bool StartupPackPending => _startupPack != null || _startupPackResult != null;
        private Vector2Int _sizeSent, _screenSent, _originSent;

        private void Awake()
        {
            // Lane B545, review B545: the host takes the game's answers through the shared drain, like every other
            // caller, so it drains no other caller's (the --battle-win shortcut's, the developer panel's); its own
            // answer is the developer save's, success and refusals alike, and only those close its wait.
            RequestAnswers.Add(OnRequestAnswers, new[] { "developer save" });
            BindSceneHost();
        }

        /// <summary>A frame's answers for the developer save the host asked for (<c>--devsave</c>).</summary>
        private void OnRequestAnswers(string[] answers)
        {
            if (!_requestOpen) return;
            foreach (var result in answers)
            {
                Debug.Log($"ffx: request: {result}");
                _requestOpen = false;
            }
        }

        private void BindSceneHost()
        {
            if (Instance == this) return;
            if (Instance != null) { Destroy(gameObject); return; }
            Instance = this;
            DontDestroyOnLoad(gameObject);
            GameStateView.Frozen = false;
            _assumeFocus = GameSettings.Flag("assume-focus");
            _focused = _assumeFocus || Application.isFocused;
        }

#if UNITY_EDITOR
        // An in-Play script recompile restores enabled components without rerunning Start.
        private void OnEnable()
        {
            if (!Application.isPlaying) return;
            BindSceneHost();
            if (Instance == this && !GameSettings.Flag("no-game") && EditorGameSession.TryGet(out _, out _)) Start(null);
        }
#endif

        private void Start()
        {
            if (Instance != this || Started) return;
            bool devsaveCheck = GameSettings.Flag("selftest-devsave");
            if (devsaveCheck || GameSettings.Flag("selftest")) _selfTest = new(devsaveCheck);
            if (GameSettings.Flag("no-game"))
            {
                _selfTest?.Finish(false, "--no-game disables the native game");
                return;
            }
            if (devsaveCheck && GameSettings.Int("devsave", 0) != 7)
            {
                Fail("use --selftest-devsave --devsave=7");
                return;
            }
            // Tooling and the headless scaffold retain the direct boot path. A normal launch owns
            // setup on a separate panel and calls StartPrepared once it has checked the folder.
            if (!UsesSetup)
            {
                if (Paths.ExplicitGame != null || _selfTest != null || GameSettings.Arg("loadpack") != null) Start(null);
                return;
            }
            Setup.SetupFlow.Begin(this);
        }

        internal static bool UsesSetup => !Boot.QuitAfterBoot() && !IsToolRun() && !GameSettings.Flag("no-game");

        /// <summary>
        /// The command-line half of the tool-run rule, from Boot's one self-ending list. --selftest-firstrun is the one
        /// exception: it is a self-test, but it must enter the real setup flow rather than bypass it.
        /// </summary>
        internal static bool IsToolRun(string[] args)
        {
            foreach (var arg in args)
                if (!arg.StartsWith("--selftest-firstrun", StringComparison.Ordinal)
                    && Boot.IsSelfEndingArg(arg)) return true;
            return false;
        }

        private static bool IsToolRun() =>
            IsToolRun(Environment.GetCommandLineArgs()) || GameSettings.Int("devsave", 0) != 0 || GameSettings.Flag("skip-opening")
            || GameSettings.Arg("loadpack") != null;

        internal bool StartPrepared(string gameDir) => StartGame(gameDir, 0, true);

        /// <summary>Launches the native game. The core may start only once per process.</summary>
        public bool Start(string? gameDir, int devsave = 0) => StartGame(gameDir, devsave, false);

        private bool StartGame(string? gameDir, int devsave, bool prepared)
        {
            if (Started) { UI.Ui.Install(); return true; }
            try
            {
                Error = "";
                bool reattached = false;
#if UNITY_EDITOR
                if (EditorGameSession.TryGet(out var handle, out var runningDirectory))
                {
                    Game = FfxGame.AttachEditorHandle(handle);
                    GameDirectory = runningDirectory;
                    reattached = true;
                    if (!Game.IsRunning) return Fail("the editor's native game has ended; restart the editor to boot again");
                }
#endif
                if (!reattached)
                {
                    gameDir ??= Paths.Game;
                    if (string.IsNullOrWhiteSpace(gameDir)) return Fail("set --game-dir= or FFX_GAME_DIR");
                    gameDir = Path.GetFullPath(gameDir);
                    if (!File.Exists(Path.Combine(gameDir, "FFX.exe")) || !File.Exists(Path.Combine(gameDir, "data", "FFX_Data.vbf")))
                        return Fail("game folder must contain FFX.exe and data/FFX_Data.vbf");
                    if (GameSettings.Arg("loadpack") is { } packPath)
                    {
                        if (devsave > 0 || GameSettings.Int("devsave", 0) > 0)
                            return Fail("Use either --loadpack or --devsave, not both.");
                        var book = GameSettings.Arg("loadpack-book") ?? "anywhere";
                        if (book != "classic" && book != "anywhere")
                            return Fail("--loadpack-book must be classic or anywhere.");
                        using var input = File.OpenRead(packPath);
                        if (input.Length != Saves.SaveLibrary.SaveSize)
                            return Fail("--loadpack requires a 0x6900-byte FFX save.");
                        using var reader = new BinaryReader(input);
                        _startupPack = reader.ReadBytes(Saves.SaveLibrary.SaveSize);
                        if (_startupPack.Length != Saves.SaveLibrary.SaveSize)
                            return Fail("--loadpack input was truncated.");
                        _startupPackClassic = book == "classic";
                        _startupPackKey = EquipmentMarks.EquipmentMarksStore.SaveKeyForLoadPack(packPath);
                        _startupPackTrace = Debug.isDebugBuild || GameSettings.Flag("loadpack-trace");
                        _startupPackDeadline = Time.realtimeSinceStartupAsDouble + 60;
                    }
                    // The environment the core is about to be configured from: a relaunch after a stop starts with
                    // this one, without the variables the flags below set (lane B220's review)
                    UI.GameStoppedRules.LaunchEnvironment ??= Environment.GetEnvironmentVariables();
                    Environment.SetEnvironmentVariable("FFX_NO_STEAM", "1");
                    // --host-hitch-ms=N (diagnostics): the host's hitch sampler reports updates over N ms with the main
                    // thread's stacks (default 100; B18 looks at movies' ~20 ms waits with it)
                    if (GameSettings.Arg("host-hitch-ms") is { } hitchMs && int.TryParse(hitchMs, out int hitch) && hitch >= 0)
                        Environment.SetEnvironmentVariable("FFX_HOST_HITCH_MS", hitch.ToString(System.Globalization.CultureInfo.InvariantCulture));
                    // --host-cost (diagnostics, lane N3): the native side times each part of the game's frame and starts the
                    // host's sampler (its files under the run's data folder, host-cost/samples.*); --selftest-host-cost reads it
                    if (GameSettings.Flag("host-cost") || GameSettings.Arg("selftest-host-cost") is { Length: > 0 })
                    {
                        Environment.SetEnvironmentVariable("FFXU_HOST_COST", "1");
                        var samples = Path.Combine(Paths.Data, "host-cost");
                        Directory.CreateDirectory(samples);
                        Environment.SetEnvironmentVariable("FFX_HOST_SAMPLE", Path.Combine(samples, "samples"));
                        if (GameSettings.Flag("host-cost-all-threads")) Environment.SetEnvironmentVariable("FFX_HOST_SAMPLE_MAIN", null);
                        else Environment.SetEnvironmentVariable("FFX_HOST_SAMPLE_MAIN", "1");
                    }
                    // --game-world-render (diagnostics, lane N3's A/B): the game draws its own 3D world again, as before N3
                    // (FFXU never shows that draw; skipping it makes a field frame much cheaper)
                    if (GameSettings.Flag("game-world-render")) Environment.SetEnvironmentVariable("FFXU_GAME_WORLD_RENDER", "1");
                    // --skip-vfx-draw (experiment, lane N3): the game's own draws of the effects' meshes are skipped too
                    // (their capture and draw events still run); off unless asked for (docs/performance.md)
                    if (GameSettings.Flag("skip-vfx-draw")) Environment.SetEnvironmentVariable("FFXU_SKIP_VFX_DRAW", "1");
                    // --hidden-keep-draw (diagnostics, lane B69's A/B): the game keeps its own draw while minimized
                    if (GameSettings.Flag("hidden-keep-draw")) Environment.SetEnvironmentVariable("FFXU_HIDDEN_KEEP_DRAW", "1");
                    // --battle-ui-profile (diagnostics, lane B21): the native battle view logs its game-thread cost
                    if (GameSettings.Flag("battle-ui-profile")) Environment.SetEnvironmentVariable("FFXU_BATTLE_PROFILE", "1");
                    // --game-movie-decode (diagnostics, B18's A/B): the game decodes the full-screen movie's picture as it
                    // did before slice 3 (FFXU never draws it: MovieView plays the movie)
                    if (GameSettings.Flag("game-movie-decode")) Environment.SetEnvironmentVariable("FFXU_GAME_MOVIE_DECODE", "1");
                    // --movie-speed-cap=N (diagnostics, B18's measurement): the highest speed a full-screen movie plays at
                    if (GameSettings.Arg("movie-speed-cap") is { } cap) Environment.SetEnvironmentVariable("FFXU_MOVIE_SPEED_CAP", cap);
                    // --minigame-profile[=b163|b170|b177] (diagnostics, lanes B170, B177): the mini-game observer logs its time per update;
                    // =b163 reads only B163's markers, =b170 B163's and B170's, =b177 all except the conveyor (a cost's before)
                    if (GameSettings.Arg("minigame-profile") is { Length: > 0 } mp) Environment.SetEnvironmentVariable("FFXU_MINIGAME_PROFILE", mp);
                    else if (GameSettings.Flag("minigame-profile")) Environment.SetEnvironmentVariable("FFXU_MINIGAME_PROFILE", "1");
                    // --no-fast-paths, --no-fast-skeleton-bounds, --no-fast-calc-element (lane B195's kill switches): the
                    // game's own updateBoundsFromSkeleton / Ch_CalcElement run instead of the native fast paths;
                    // --fast-paths-verify (review of B195): every fast call is compared byte for byte with the game's
                    // function, the game's result kept, counts in the log ("ffxu fast-verify:")
                    if (GameSettings.Flag("no-fast-paths") || GameSettings.Flag("no-fast-skeleton-bounds"))
                        Environment.SetEnvironmentVariable("FFXU_FAST_SKELETON_BOUNDS", "0");
                    if (GameSettings.Flag("no-fast-paths") || GameSettings.Flag("no-fast-calc-element"))
                        Environment.SetEnvironmentVariable("FFXU_FAST_CALC_ELEMENT", "0");
                    if (GameSettings.Flag("fast-paths-verify")) Environment.SetEnvironmentVariable("FFXU_FAST_VERIFY", "1");
                    // --no-fast-load, --fast-load-verify (review of B206): the load-stall hooks' off switch and their
                    // bit-exact check, which the core reads once at start (GameSettings.FastLoadEnv)
                    foreach (var (name, value) in GameSettings.FastLoadEnv()) Environment.SetEnvironmentVariable(name, value);
                    // --speed-up-refusals (review of B351): the game's own Sg_CanSpeedUp answer above x1, the A/B's
                    // before (GameSettings.SpeedUpEnv)
                    foreach (var (name, value) in GameSettings.SpeedUpEnv()) Environment.SetEnvironmentVariable(name, value);
                    // --log-tex-sizes (diagnostics, lane B112): logs game cluster PTexture2D and Unity texture sizes
                    if (GameSettings.Flag("log-tex-sizes")) Environment.SetEnvironmentVariable("FFXU_LOG_TEX_SIZES", "1");
                    // --audio-log (diagnostics, lane B517): the native media command log (FFX_AUDIO_LOG=1); says each soundtrack bank switch
                    if (GameSettings.Flag("audio-log")) Environment.SetEnvironmentVariable("FFX_AUDIO_LOG", "1");
                    // --selftest-input-speed / --selftest-hold-repeat / --input-trace (diagnostics, lane B333/B359): per-update pad trace
                    if (GameSettings.Flag("selftest-input-speed") || GameSettings.Flag("selftest-hold-repeat") || GameSettings.Flag("input-trace"))
                        Environment.SetEnvironmentVariable("FFXU_INPUT_TRACE", "1");
                    // --stop-game-at=SECONDS (dev/test hook, lane B220): stops the native game thread on purpose after SECONDS
                    if (GameSettings.Arg("stop-game-at") is { Length: > 0 } stopAt)
                        Environment.SetEnvironmentVariable("FFXU_STOP_GAME_AT", stopAt);
                    // --voice-log (diagnostics, lane B510): the native sound notes of every voice cue (the queued
                    // commands, the FMOD thread's read and start of each line); VoiceLog.cs logs the cues themselves
                    foreach (var (name, value) in GameSettings.VoiceLogEnv()) Environment.SetEnvironmentVariable(name, value);
                    // --language=CODE (jp en fr de it es kr ch): the game's language written into the sandbox's
                    // GameSetting.ini first, as gd-ffx's launcher does. When TextLanguage is "Game default", keep any
                    // existing Language= in GameSetting.ini, or fall back to SetupChoice.language / "en" (B256:
                    // without Language=, a fresh sandbox silently booted FFX in Japanese while FFXU UI ran in English).
                    // Always write Quality=VQ_CUSTOM and TextureQuality=TQ_HIGH on every boot (lane B112) so the game
                    // keeps its full top mip level and old sandbox files are upgraded too.
                    var preferences = UserSettings.Effective();
                    UI.OptionsPanel.ApplyBeforeGame(preferences);
                    string fallbackLanguage = GameSettings.EffectiveDefaultLanguage(
                        Setup.SetupChoice.Load(Paths.Data)?.language);
                    if (GameSettings.PrepareGameSettings(Paths.Documents, preferences.TextLanguage, gameDir,
                        fallbackLanguage) is { } settingsError)
                        Debug.LogError($"ffx: GameSetting.ini: {settingsError}");
                    // Lane B530 (lua-eval): memory stays fail-closed native-side unless this run asked
                    // for it with --lua-eval in a dev build (the one-shot enable in FfxGame.Start).
                    Game = new FfxGame(BuildFlavor.IsDev,
                        allowDevEval: BuildFlavor.IsDev && GameSettings.Flag("lua-eval")); // = Modding LuaEvalGate (Runtime cannot reference Modding)
                    // The game's start-up opening drawn by FFXU's UI (gd-ffx's GameHost): on when the UI asks for it
                    // (it then owns finishing it), unless a developer save or --skip-opening ends it on its first
                    // frame. The core reads it in Start.
                    NativeOpening = _startupPack == null && devsave <= 0 && GameSettings.Int("devsave", 0) <= 0 && !GameSettings.Flag("skip-opening")
                        && (GameSettings.Flag("selftest-firstrun") || (WantNativeOpening?.Invoke() ?? false));
                    Game.SetNativeOpening(NativeOpening);
                    Game.SetMessageSkip(UI.MessageSkip.Active);
                    Game.SetApShare(UI.ApShare.Active);
                    Game.SetAlwaysSensor(UI.AlwaysSensor.Active);
                    Game.SetBlitzAutoTechCopy(UI.Blitz.BlitzAutoTechCopy.Active);
                    if (BuildFlavor.IsDev && GameSettings.Flag("blitz-techcopy-watch")) Game.SetBlitzTechCopyWatch(true);
                    if (BuildFlavor.IsDev && GameSettings.Flag("atel-stall")) FfxGame.EnableAtelStallCheck();
                    // lane C2: the shadow replays the game's Atel interpreter, recorded from the boot on (docs/shadow.md)
                    if (GameSettings.Flag("shadow") && !FfxGame.EnableAtelShadow()) Debug.LogWarning("ffx shadow: the plug-in has no Atel record");
                    // lane B134: boot-time file mods (ffx_host::mods::setup) + live overlay hooks
                    FileModDiscovery.ConfigureBeforeStart(preferences);
                    if (!Game.Start(gameDir, Paths.Documents)) return Fail(Game.LastError);
                    Game.SetSpeed(preferences.Speed);
                    GameDirectory = gameDir;
#if UNITY_EDITOR
                    EditorGameSession.Remember(Game.EditorHandle, gameDir);
#endif
                }
                var game = Game!;
                UI.Ui.Install();
                Started = true;
                _devsave = reattached ? 0 : devsave > 0 ? devsave : GameSettings.Int("devsave", 0);
                BootsToDevSave = _devsave > 0;
                TellGameFocus();
                SendWindow(game);
                // --mute runs without the game's output at all (the sweep's and bench's timing): the core's feeder
                // follows the wall clock. Other muted runs (headless by default, AudioPolicy) still pull the mix, so
                // its timing stays a normal run's, and GameAudio hands Unity silence. --mute-pull keeps that with
                // --mute (lane B510): the sound engine's clock then follows the game's speed, as in an audible run.
                if (!GameSettings.Flag("mute") || GameSettings.PullsMutedMix())
                {
                    // Not `??`: in the editor a missing component is a fake-null Unity object that `??` keeps.
                    if (!TryGetComponent<GameAudio>(out var audio)) audio = gameObject.AddComponent<GameAudio>();
                    _audio = audio;
                    audio.Attach(game);
                }
                if (GetComponent<StateOverlay>() == null) gameObject.AddComponent<StateOverlay>();
                // lane B111 (pause-info): the bug report's key and box
                if (GetComponent<BugReports>() == null) gameObject.AddComponent<BugReports>();
                UI.OptionsPanel.ApplyStartedGame(game);
                Debug.Log($"ffx: {(reattached ? "reattached to" : "booting")} the game (native {game.Version.library_version})");
                return true;
            }
            catch (Exception e) { return Fail(e.Message); }
        }

        /// <summary>Why the native game stopped, logged in full (the owner's build 010 ended with only "native game
        /// stopped", 2026-12-04): the core's outcome (what <c>run_game</c> returned, or a panic), the run's stop
        /// reason (<c>Stop</c>: a failed thread with its address, a hang, a milestone), the last error, and where the
        /// game was. Returns the most specific of them for the failure message.</summary>
        private static string StopReason(FfxGame game, out string details)
        {
            string error = game.LastError;
            details = "";
            try
            {
                var state = game.State;
                details = $"outcome: {state.Outcome}\nstop: {state.Stopped}\nerror: {state.Error}\n" +
                    $"map: {state.Map} (previous {state.PreviousMap}), entrance: {state.Entrance}, story: {state.Story}";
                Debug.LogError($"ffx: native game stopped: outcome '{state.Outcome}', stop '{state.Stopped}', error '{state.Error}', " +
                    $"map {state.Map} (previous {state.PreviousMap}), entrance {state.Entrance}, story {state.Story}");
                foreach (var why in new[] { error, state.Stopped, state.Outcome })
                    if (!string.IsNullOrEmpty(why)) return $"native game stopped: {why}";
            }
            catch (Exception e)
            {
                details = $"state unreadable: {e.Message}";
                Debug.LogError($"ffx: native game stopped; its state is unreadable ({e.Message})");
            }
            return error.Length > 0 ? error : "native game stopped (no reason given)";
        }

        private void OnGameStopped(FfxGame game)
        {
            string why = StopReason(game, out string details);
            GameStopped = true;
            SceneHold.Clear();
            LeaderVeil.Clear();
            StoppedReason = UI.GameStoppedRules.CleanReason(why);
            StoppedReport = UI.GameStoppedRules.BuildReport(StoppedReason, details, View.Current, BuildInfo.Line());
            _audio?.Detach();
            _input.ReleaseHeld(game);
            Fail(why);
        }

        private void Update()
        {
            if (!Started || Game is not { } game) return;
            long telemetryStart = TelemetryProbe.Begin();
            try
            {
                if (GameStopped)
                {
                    try
                    {
                        SendWindow(game);
                        FfxuKeys.TickBlocked();
                        if (!_focused && KeyPressedHere()) SetFocused(true, "a key was pressed in the window");
                        ModKeys.ReadTextInputPad(this); // lane B597: the pad's Cancel leaves a mod's text field here too
                        UI.Ui.Instance?.TickStoppedInput(this, game);
                    }
                    catch (Exception e) { Debug.LogException(e); }
                    return;
                }
                if (Error.Length != 0) return;
                try
                {
                    SendWindow(game);
                    View.Refresh(game);
                    if (!game.IsRunning) { OnGameStopped(game); return; }
                    if (View.Error.Length != 0) { Fail(View.Error); return; }
                    if (VoiceLog.On) VoiceLog.Shown(View.Current);
                    bool onTitleMap = View.Current is { World: { Map: UI.PcMenuRouting.TitleMap, MapChange: false } };
                    if (onTitleMap && !_wasOnTitleMap && !StartupPackPending)
                        EquipmentMarks.EquipmentMarksStore.Current.ClearMemory();
                    _wasOnTitleMap = onTitleMap;
                    if (StartupPackPending && !TickStartupPack(game)) return;
                    if (_devsave > 0 && View.Current is { Update: > 30 } s && s.World.Event.Length > 0)
                    {
                        if (!game.RequestDevSave(_devsave)) { Fail($"developer save {_devsave}: {game.LastError}"); return; }
                        EquipmentMarks.EquipmentMarksStore.Current.SetSaveIdentity(
                            EquipmentMarks.EquipmentMarksStore.SaveKeyForDevSave(_devsave), forceReload: true);
                        _requestOpen = true;
                        Debug.Log($"ffx: developer save {_devsave} asked");
                        _devsave = 0;
                    }
                    if (_requestOpen)
                        RequestAnswers.Pump(game.RequestResults, Time.frameCount);
                    // The focus a key press proves is settled before anything reads the frame's keys, the PC menu's first.
                    SettleFocus();
                    FfxuKeys.TickBlocked();
                    ModKeys.ReadTextInputPad(this); // lane B597: a mod window's text field takes its pad press before anything else
                    ModKeys.ReadWindowKeys(this); // lane ui-api66-wire: and so does the control under the pointer
                    UI.Ui.Instance?.Pause?.ReadOpenInput(this, game);
                    UI.Ui.Instance?.ReadIntroSkipInput(this, game);
                    bool paused = game.IsPaused || (View.Current?.World.Paused ?? false);
                    bool inputBlocked = GameInput.NavigationBlocked(_focused, StartupPackPending, _captors.Count,
                        UI.Ui.Instance?.Pause?.Blocking ?? false, RoomMap.MapView.Active, StateOverlay.FullOpen, GameInput.HoldAll);
                    UI.Ui.Instance?.Field?.SyncHorizontalNav(View.Current, game, inputBlocked);
                    // lane B391: Shop Sell-Marked / Favourite guard + favourites-first directional nav in Shop & Battle.
                    bool shopSuppressDir = UI.Ui.Instance?.Shop?.SyncPrePoll(this, View.Current, inputBlocked) ?? false;
                    bool battleGearSuppressDir = UI.Ui.Instance?.Battle?.SyncGearNav(View.Current, inputBlocked) ?? false;
                    if (shopSuppressDir || battleGearSuppressDir) GameInput.SuppressDirectionalInput = true;
                    // lane B444: a scene the game plays through a hidden walker (a recorded sphere) keeps the player's
                    // directions from the walker: the game's own script moves it and its camera
                    // lane mp-scene-actors: a leader only a mod hides is still the one who walks, and whom the cameras follow
                    Cameras.CameraModes.LeaderHiddenByMod = LeaderVeil.Tick(View.Current, game.IsLeaderHiddenByMod);
                    SceneHold.Tick(View.Current, game.SaveAvailability, Cameras.CameraModes.LeaderHiddenByMod);
                    if (SceneHold.Holds) GameInput.SuppressDirectionalInput = true;
                    // lane B374: the battle gil entry's mouse and a Confirm at 0 gil stay FFXU's (live native read, zero frame lag)
                    UI.BattleMenuView.GuardGilInput(game, View.Current, inputBlocked, _input.IsScanTapBusy);
                    // Lane B322: FFXU's own taps go on while the window is unfocused (a cutscene skip); the player's keys wait.
                    _input.Poll(game, _focused || StartupPackPending, StartupPackPending || _captors.Count != 0, View.Current?.Update ?? -1L, paused,
                        ffxuInput: _autoInput.Held);
                    if (!StartupPackPending) _selfTest?.Tick(this);
                }
                catch (Exception e) { Fail(e.Message); }
            }
            finally { TelemetryProbe.End(TelemetryPart.GameHost, telemetryStart); }
        }

        private bool TickStartupPack(FfxGame game)
        {
            double now = Time.realtimeSinceStartupAsDouble;
            try
            {
                if (_startupPack is { } pack && View.Current?.World is { } world)
                {
                    var sample = (world.Map, world.PreviousMap, world.MapChange, world.EventFrame);
                    if (_startupPackTrace && _startupPackLastWorld != sample)
                        Debug.Log($"ffx: --loadpack title: map={sample.Map} previous={sample.PreviousMap} changing={sample.MapChange} eventFrame={sample.EventFrame} event={world.Event}");
                    _startupPackLastWorld = sample;
                    // Skip the project logo with the game's Start action. Do not depend on a UI
                    // document or window focus: private screenshot runs may have neither.
                    if (world is { Map: UI.OpeningView.ProjectLogoMap, MapChange: false } && now >= _startupPackNextStart)
                    {
                        TapUpdates(0x30, 3);
                        _startupPackNextStart = now + 0.6;
                    }
                    // The first test20 visit immediately jumps to memochek. Only the return visit can load.
                    if (world is { Map: 0x17, PreviousMap: 0x15c, MapChange: false })
                    {
                        if (!_startupPackSawTitle)
                        {
                            _startupPackSawTitle = true;
                            _startupPackDeadline = now + StartupPackTimeout;
                            // Do not leak the logo's Start pulse into the title menu.
                            _input.ReleaseHeld(game);
                        }
                        // lane B14: the game's own signal that the title's menu takes input (not a frame count): a
                        // title that is still fading in refuses the load.
                        if (world.EventFrame > 30 && game.LoadAvailability == 1)
                        {
                            Debug.Log("ffx: --loadpack: requesting load from the settled title");
                            if (!game.RequestSaveLoad(pack, _startupPackClassic))
                                return FailStartupPack(game.LastError);
                            _startupPackResult = new byte[2048];
                            _startupPack = null;
                            _startupPackDeadline = now + StartupPackTimeout;
                        }
                    }
                }
                if (_startupPackResult is { } result)
                {
                    int code = game.TakeSaveLoad(result);
                    if (code != 0)
                    {
                        string message = FfxGame.SaveResponseText(result);
                        if (code != 1) return FailStartupPack(message);
                        _startupPackResult = null;
                        if (_startupPackKey.Length > 0)
                            EquipmentMarks.EquipmentMarksStore.Current.SetSaveIdentity(_startupPackKey, forceReload: true);
                        TellGameFocus();
                        Debug.Log($"ffx: --loadpack: {message}");
                        return true;
                    }
                }
            }
            catch (EntryPointNotFoundException)
            {
                return FailStartupPack("the native plugin lacks the save-load ABI; rebuild and install it before building the player.");
            }
            if (now >= _startupPackDeadline)
                return FailStartupPack(_startupPackResult != null ? $"no native load result within {StartupPackTimeout}s."
                    : $"timed out waiting to request the load ({(_startupPackSawTitle ? "title did not settle" : "title not reached")}; last world: {_startupPackLastWorld}).");
            return true;
        }

        private bool FailStartupPack(string why)
        {
            Fail($"--loadpack: {why}");
#if !UNITY_EDITOR
            SelfTestExit.Quit(1);
#endif
            return false;
        }

        private void SendWindow(FfxGame game)
        {
            var size = new Vector2Int(Screen.width, Screen.height);
            var origin = Screen.mainWindowPosition;
            // Screen.mainWindowDisplayInfo carries the display's name (a string): read it only when the window
            // moved or resized, not every frame.
            if (size == _sizeSent && origin == _originSent && _screenSent != default) return;
            var display = Screen.mainWindowDisplayInfo;
            var screen = new Vector2Int(display.width, display.height);
            if (screen.x <= 0 || screen.y <= 0) screen = size;
            game.SetWindow(size, screen, origin);
            _sizeSent = size; _screenSent = screen; _originSent = origin;
        }

        private void OnApplicationFocus(bool focused)
        {
            // Each focus event Unity reports, for the owner's logs (build 017's "has focus 1/0" pairs on KDE came from a
            // window-manager script handing the focus back to another window: this line tells such a flap apart).
            SetFocused(focused, $"Application.isFocused {Application.isFocused}");
        }

        /// <summary>The EditMode tests' stand-in for "a key was pressed in the window this frame" (null in a player).</summary>
        internal static Func<bool>? KeyPressedHereForTest;
        /// <summary>
        /// A key pressed in the window this frame. A keyboard press reaches only the window that has the keyboard, so it
        /// is focused whatever Unity's last focus event said. On the owner's KDE desktop (build 033, 2026-12-05) Unity
        /// reported "focus lost" at frame 1, just after the display mode was applied again, and no "gained" for three
        /// minutes while the keys kept coming: FFXU's own keys (Esc, the speed keys, the skip) worked, and the game's
        /// (walking, confirm) were held back as for an unfocused window.
        /// </summary>
        private static bool KeyPressedHere() =>
            KeyPressedHereForTest?.Invoke() ?? (UnityEngine.InputSystem.Keyboard.current?.anyKey.wasPressedThisFrame == true);

        /// <summary>
        /// Regains the focus when a key was pressed in the window this frame (<see cref="KeyPressedHere"/>) and Unity's
        /// last word was a loss; true once the window counts as focused. <see cref="Focused"/> calls it on the frame's
        /// first read and <see cref="Update"/> first in its input turn, so nothing acts on the frame's keys before it.
        /// </summary>
        internal bool SettleFocus()
        {
            if (!_focused && KeyPressedHere()) SetFocused(true, "a key was pressed in the window");
            return _focused;
        }

        /// <summary>For the self-checks (lane B42): the window's focus lost or regained as a window manager would, even
        /// under <c>--assume-focus</c> (which otherwise keeps every run focused).</summary>
        internal void ForceFocusForTest(bool focused)
        {
            bool assumed = _assumeFocus;
            _assumeFocus = false;
            try { SetFocused(focused, "a self-check"); }
            finally { _assumeFocus = assumed; }
        }

        private void SetFocused(bool focused, string why)
        {
            Debug.Log($"ffx: focus {(focused ? "gained" : "lost")} at frame {Time.frameCount} ({why})");
            // --assume-focus (the self-checks under a private Xvfb, which has no window manager focus to give): the
            // window is treated as focused throughout, as gd-ffx's headless runs never lose it.
            if (_assumeFocus) focused = true;
            _focused = focused;
            // While the change is told, a reader of Focused takes the flag as it is: a key pressed this frame is
            // settled once the telling is over, not in the middle of it.
            _settingFocus = true;
            try { FocusChanged?.Invoke(focused); }
            finally { _settingFocus = false; }
            if (!focused && !StartupPackPending && !_autoInput.Held) ReleaseHeldGame();
            TellGameFocus();
        }

        /// <summary>Lets go of everything held and queued (lane B322: only while nothing stands in for the window's
        /// focus; see <see cref="HoldAutoInput"/>).</summary>
        private void ReleaseHeldGame()
        {
            if (Started && Game != null) _input.ReleaseHeld(Game);
        }

        /// <summary>
        /// The EditMode tests' record of the focus the native game is given (null in a player), told each time it is
        /// worked out, started or not.
        /// </summary>
        internal static Action<bool>? FocusSentForTest;

        /// <summary>
        /// Tells the native game the focus it is given: the window's own, or (lane B322) FFXU's own input standing in
        /// while a cutscene skip runs unfocused. Without the focus the core answers the game's DirectInput with
        /// "another application has priority", so no key it is sent is read (<c>platform.rs</c>,
        /// <c>the_keyboard_reads_only_with_the_focus</c>). One place for all callers, so nothing forgets a hold.
        /// </summary>
        private void TellGameFocus()
        {
            bool focused = GameFocused;
            FocusSentForTest?.Invoke(focused);
            if (Started) Game?.SetFocus(focused);
        }

        /// <summary>
        /// While any view captures input, the player's keys, mouse and pads do not reach the game (those held are
        /// let go); the views' own <see cref="Tap"/>s and <see cref="TapUpdates"/> still do, as gd-ffx's.
        /// </summary>
        public void Capture(object who, bool on)
        {
            if (on)
            {
                if (_captors.Add(who) && _captors.Count == 1 && Started && Game != null)
                    _input.ReleaseForCapture(Game, _focused, View.Current?.Update ?? -1L, _autoInput.Held);
            }
            // FFXU's hotkeys held at release stay quiet until let go; the game's own keys are not blocked here (a
            // direction or stick held through the loading screen walks on after it), views that want that call
            // GameInput.BlockHeldInput themselves (the launcher, the room graph, the Atel view, the operations menu)
            else if (_captors.Remove(who) && _captors.Count == 0) FfxuKeys.BlockHeld();
        }
        internal void CapturePcMenu(bool on)
        {
            bool was = _pcCaptured;
            _pcCaptured = on;
            if (Started && Game != null) _input.SetPcCapture(Game, on);
            if (was && !on) FfxuKeys.BlockHeld();
        }
        /// <summary>A view other than the PC menu holds the player's input (the setup flow, a dialog).</summary>
        internal bool Captured => _captors.Count != 0;
        /// <summary>A view other than <paramref name="who"/> holds the player's input too.</summary>
        internal bool CapturedBesides(object who) => _captors.Count > (_captors.Contains(who) ? 1 : 0);
        /// <summary>The PC menu (Esc / Settings) holds the player's input.</summary>
        internal bool PcCaptured => _pcCaptured;
        /// <summary>True while FFXU's non-capturing hotkeys may fire (focused, uncaptured, and no UI Toolkit text field focused).</summary>
        internal bool HotkeysFree => FfxuKeys.HotkeysFree(this);
        /// <summary>The input's state for a log line (lane B42): focus, captors, pause holds and <see cref="GameInput"/>'s holds.</summary>
        internal string InputState()
        {
            var captors = new System.Text.StringBuilder();
            foreach (var c in _captors) { if (captors.Length > 0) captors.Append(", "); captors.Append(c.GetType().Name); }
            return $"focused {_focused}, auto input {(_autoInputOff ? "switched off (the UI's tick failed)" : _autoInput.Held ? "held by " + _autoInput.Others(null) : "off")}, " +
                $"captors [{captors}], pause held {_pausers.Held} ({_pausers.Others(null)}), native paused {Game?.IsPaused}, " +
                $"startup pack pending {StartupPackPending}, {_input.Describe()}";
        }

        private readonly PauseHolds _pausers = new();
        /// <summary>Who holds the game (F12's status line: "still held by ...").</summary>
        internal PauseHolds PauseHolds => _pausers;
        /// <summary><see cref="HoldPause(object, bool, out bool)"/> for a caller that does not ask whether the game refused.</summary>
        internal bool HoldPause(object owner, bool on) => HoldPause(owner, on, out _);
        // lane B497: the free camera's pause seam (FreeCamPause), so its tests can record what it asks
        bool Cameras.IFreeCamPauseHost.HoldPause(object owner, bool on, out bool refused) => HoldPause(owner, on, out refused);
        // lane B520 item 5: the cameras' input seam, in the game GameInput itself
        bool Cameras.IFreeCamPauseHost.HoldAll { get => GameInput.HoldAll; set => GameInput.HoldAll = value; }
        void Cameras.IFreeCamPauseHost.BlockHeldInput() => GameInput.BlockHeldInput();
        /// <summary>
        /// Holds the game at its frame boundary for <paramref name="owner"/> (the native pause is one shared flag): it
        /// resumes only when every owner has let go, so one view never unpauses another's hold. Returns whether the ask
        /// changed the set of owners (true also for a hold the game refused: the host takes that back at once, so
        /// nothing stays counted, and <paramref name="refused"/> says it was). Every view that pauses goes through this
        /// (lane B31: F12's "Pause updates" and the room map too); only the self-tests and benchmarks, which run alone,
        /// call <see cref="FfxGame.SetPaused"/> directly.
        /// </summary>
        /// <param name="refused">The game refused to change its native pause (<see cref="FfxGame.LastError"/> says why).</param>
        internal bool HoldPause(object owner, bool on, out bool refused)
        {
            refused = false;
            bool changed = _pausers.Set(owner, on, out bool flip);
            if (flip && Game != null && Started) refused = !Game.SetPaused(on);
            // lane B520 item 1: a hold the game refused is taken back here, in this one place (the owner counted
            // above while the game would not pause stays counted otherwise, and every holder used to let go itself)
            if (on && refused) _pausers.Set(owner, false, out _);
            return changed;
        }

        private readonly PauseHolds _autoInput = new();
        /// <summary>
        /// Lane B322: true while FFXU itself sends input to the game (a running cutscene skip's Confirm taps). The game
        /// is then told its window is active, and the taps go on whether or not the player's window has the focus. The
        /// player's own keys, mouse and pads still wait for it (<see cref="GameInput.Gates"/> keeps the two apart), and
        /// FFXU's hotkeys too (<see cref="Focused"/> is not changed).
        /// </summary>
        internal bool AutoInputHeld => _autoInput.Held;
        /// <summary>A self-check's planted fault (<c>--selftest-cutscene-skip --skip-unfocused --skip-plant-hold</c>):
        /// every hold is refused, as before lane B322, so that check must fail its unfocused skip.</summary>
        internal static bool PlantNoAutoInput;
        /// <summary>
        /// Lane B322: lets FFXU's own taps reach the game while the window is unfocused, for <paramref name="owner"/> (the
        /// cutscene skip; as <see cref="StartupPackPending"/> does for <c>--loadpack</c>). While any owner holds it the
        /// native game is told its window is active; when the last one lets go of an unfocused window, what is held is
        /// let go, as a focus loss does, and the game is told the focus it really has. Returns whether the set changed.
        /// </summary>
        internal bool HoldAutoInput(object owner, bool on)
        {
            if (PlantNoAutoInput || _autoInputOff) return false;
            if (!_autoInput.Set(owner, on, out bool flip)) return false;
            if (!flip) return true;
            // Lane B332: one line when the first owner takes the hold and one when the last lets go (the live runs' proof;
            // a flip is rare, so the line costs nothing per frame)
            Debug.Log($"ffx input: FFXU's own input {(on ? "held by " + _autoInput.Others(null) : "let go by " + Name(owner))}, " +
                $"the window {(_focused ? "focused" : "unfocused")}");
            if (!on && !_focused && !StartupPackPending) ReleaseHeldGame();
            TellGameFocus();
            return true;
        }
        private static string Name(object owner) => owner is PauseHolds.Owner named ? named.Name : "another view";
        private bool _autoInputOff;
        /// <summary>
        /// Lane B332 review: true from <see cref="DisableAutoInput"/> until the UI's tick has run clean for <see cref="AutoInputRecoveryTicks"/>
        /// ticks (<see cref="UiTickBegan"/>); meanwhile no hold is taken.
        /// </summary>
        internal bool AutoInputOff => _autoInputOff;
        /// <summary>
        /// Lane B332: FFXU's own input is switched off and every hold goes: for the UI's tick failing two ticks running
        /// (<see cref="UiTickFailed"/>). A failure that goes on keeps the views after its line from ever ticking, so a run of FFXU's own
        /// input there could never let its hold go. One tick that fails and then ticks that run, now and then, switch nothing off: the
        /// views all tick again. It is not for good either: once the tick has run clean for <see cref="AutoInputRecoveryTicks"/> ticks
        /// the input is allowed again (<see cref="EnableAutoInput"/>), and a run that still goes takes its hold again on its next tick.
        /// </summary>
        internal void DisableAutoInput()
        {
            // the count is in the line, so the log says what will happen whatever the frame rate is
            if (!_autoInputOff) Debug.Log("ffx input: FFXU's own input is switched off (the UI's tick failed two ticks running); " +
                "it comes back after " + AutoInputRecoveryTicks + " clean ticks");
            _autoInputOff = true;
            DropAutoInput();
        }
        /// <summary>
        /// Lane B332 review: the UI's tick runs clean again: holds may be taken once more (the host keeps no hold from before: each
        /// view's <see cref="AutoInputHold"/> asks for its own again on its next tick).
        /// </summary>
        internal void EnableAutoInput()
        {
            if (!_autoInputOff) return;
            _autoInputOff = false;
            Debug.Log("ffx input: FFXU's own input is allowed again (the UI's tick has run clean for its last " +
                AutoInputRecoveryTicks + " ticks)");
        }
        /// <summary>
        /// Lane B332 review: the UI's ticks that must begin after the last failed one, without one failing, before switched-off input
        /// comes back (a second at 60 fps; a frame count, not a clock, so it is the same in a test as in the game).
        /// </summary>
        internal const int AutoInputRecoveryTicks = 60;
        private int _uiTicks;
        private int _uiFailedTick = -1;
        /// <summary>
        /// Lane B332 review: a tick of the UI begins (<c>Ui.LateUpdate</c>, first thing in its try, once a frame while the game
        /// runs). While FFXU's own input is switched off it comes back once <see cref="AutoInputRecoveryTicks"/> ticks have begun after
        /// the last one that failed (<see cref="UiTickFailed"/>). Allocates nothing.
        /// </summary>
        internal void UiTickBegan()
        {
            _uiTicks++;
            if (_autoInputOff && _uiTicks - _uiFailedTick >= AutoInputRecoveryTicks) EnableAutoInput();
        }
        /// <summary>
        /// Lane B332 review: the UI's tick that began last threw. True when the tick before it threw too, with none running cleanly
        /// between (two in a row: what switches FFXU's own input off); false for a failure that stands alone.
        /// </summary>
        internal bool UiTickFailed()
        {
            bool inARow = _uiTicks > 0 && _uiFailedTick == _uiTicks - 1;
            _uiFailedTick = _uiTicks;
            return inARow;
        }
        /// <summary>Lane B332: whether <paramref name="owner"/> is one of the owners now (a view's <see cref="AutoInputHold"/>
        /// asks before it keeps a hold: the host drops every hold when it fails or its game stops).</summary>
        internal bool AutoInputHeldBy(object owner) => _autoInput.HeldBy(owner);
        /// <summary>
        /// Lane B322 review: every owner's auto-input hold lets go at once, as the last owner's release would, without
        /// asking the owners: for <see cref="Fail"/>, after which nothing ticks that could (an exception in a frame's
        /// work while a cutscene skip ran unfocused left the game told active and the unfocused frame limit lifted for
        /// as long as the window stayed open). Returns whether anything was held.
        /// </summary>
        internal bool DropAutoInput()
        {
            if (!_autoInput.Held) return false;
            // Lane B332: the names go in the line before the set is cleared
            Debug.Log($"ffx input: FFXU's own input dropped ({_autoInput.Others(null)}): nothing ticks to let it go");
            _autoInput.Clear();
            if (!_focused && !StartupPackPending) ReleaseHeldGame();
            TellGameFocus();
            return true;
        }
        /// <summary>The EditMode tests' way in to <see cref="Fail"/> (it logs an error, as a failed host does).</summary>
        internal void FailForTest(string why) => Fail(why);
        /// <summary>The EditMode tests' way in to <see cref="StopGame"/> (without a game it only lets the holds go).</summary>
        internal void StopGameForTest() => StopGame();
        /// <summary>The focus the native game is told it has: the window's, or FFXU's own input standing in.</summary>
        private bool GameFocused => _focused || StartupPackPending || _autoInput.Held;
        /// <summary>Raised when the window gains or loses focus (after <c>--assume-focus</c> is applied).</summary>
        internal static event Action<bool>? FocusChanged;

        public void Tap(int scan, double hold = 0.1) => _input.Tap(scan, Time.realtimeSinceStartupAsDouble + hold);
        /// <summary>
        /// One press of a DirectInput scan code held for <paramref name="updates"/> of the game's updates and released
        /// for at least two before the key's next queued press (paced by the snapshots' update numbers, not wall time).
        /// Presses queue: two calls make two distinct presses. Cleared when the window loses focus (not when a view
        /// captures, and not while <see cref="HoldAutoInput">FFXU's own input holds</see> the game's focus).
        /// </summary>
        public void TapUpdates(int scan, int updates = 2) => _input.TapUpdates(scan, updates);
        /// <summary>
        /// Lane B476: the same press, queued quiet: an extra tap of a walk FFXU makes of the game's cursor for the
        /// player. The game's cursor sound is not started for it: one walk is one move of the player's and sounds
        /// once.
        /// </summary>
        public void TapUpdates(int scan, int updates, bool quiet) => _input.TapUpdates(scan, updates, quiet);
        internal bool TapUpdatesIfIdle(int scan, int updates = 2) => _input.TapUpdatesIfIdle(scan, updates);

        /// <summary>
        /// Lane B476: the same press, queued quiet (an extra tap of a walk FFXU makes of the game's cursor for the
        /// player; the game's cursor sound is not started for it).
        /// </summary>
        internal bool TapUpdatesIfIdle(int scan, int updates, bool quiet) => _input.TapUpdatesIfIdle(scan, updates, quiet);
        internal void ClearTap(int scan) => _input.ClearTap(scan);
        internal bool IsScanTapBusy(int scan) => _input.IsScanTapBusy(scan);
        internal GameInput Input => _input;

        private bool Fail(string why)
        {
            Error = why;
            // The host does not tick again after a failure, so no view would let go of FFXU's own input hold (a cutscene
            // skip that was running): it goes here (lane B322 review, <see cref="DropAutoInput"/>).
            DropAutoInput();
            if (_selfTest != null) _selfTest.Finish(false, why);
            else Debug.LogError($"ffx: {why}");
            return false;
        }
        private void OnApplicationQuit()
        {
#if UNITY_EDITOR
            // Unity also sends this when leaving Play mode without quitting the editor.
            SuspendEditorGame();
#else
            StopGame();
#endif
        }

        private void OnDestroy()
        {
            RequestAnswers.Remove(OnRequestAnswers);
            if (Instance == this)
            {
#if UNITY_EDITOR
                SuspendEditorGame();
#else
                StopGame();
#endif
                Instance = null;
            }
            _input.Dispose();
        }

        private void StopGame()
        {
            _audio?.Detach();
            // Lane B322 review: nobody sends input to a game that is going (a cutscene skip's auto-input hold goes with it)
            _autoInput.Clear();
            if (Game == null) return;
            try { _input.ReleaseHeld(Game); }
            finally
            {
                try { Game.Dispose(); }
                catch (TimeoutException e) { Debug.LogError($"ffx: {e.Message}"); }
                finally { Game = null; Started = false; }
            }
        }
    }
}
