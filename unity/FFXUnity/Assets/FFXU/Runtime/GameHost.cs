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
    public sealed class GameHost : MonoBehaviour
    {
        public static GameHost? Instance { get; private set; }
        public FfxGame? Game { get; private set; }
        public GameStateView View { get; } = new();
        public bool Started { get; private set; }
        public string Error { get; private set; } = "";
        public long AudioFrames => _audio == null ? 0 : _audio.PulledFrames;
        private readonly GameInput _input = new();
        private readonly HashSet<object> _captors = new();
        private GameAudio? _audio;
        private BootSelfTest? _selfTest;
        private bool _focused, _requestOpen;
        private int _devsave;
        private Vector2Int _sizeSent, _screenSent, _originSent;

        private void Awake()
        {
            if (Instance != null && Instance != this) { Destroy(gameObject); return; }
            Instance = this;
            DontDestroyOnLoad(gameObject);
            GameStateView.Frozen = false;
            _focused = Application.isFocused;
        }

        private void Start()
        {
            if (Instance != this) return;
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
            if (Paths.Game == null && _selfTest == null) return; // Keep scaffold boot usable without game data.
            Start(null);
        }

        /// <summary>Launches the native game. The core may start only once per process.</summary>
        public bool Start(string? gameDir, int devsave = 0)
        {
            if (Started) return true;
            try
            {
                gameDir ??= Paths.Game;
                if (string.IsNullOrWhiteSpace(gameDir)) return Fail("set --game-dir= or FFX_GAME_DIR");
                gameDir = Path.GetFullPath(gameDir);
                if (!File.Exists(Path.Combine(gameDir, "FFX.exe")) || !File.Exists(Path.Combine(gameDir, "data", "FFX_Data.vbf")))
                    return Fail("game folder must contain FFX.exe and data/FFX_Data.vbf");
                Environment.SetEnvironmentVariable("FFX_NO_STEAM", "1");
                Game = new FfxGame();
                // The native opening renderer is a later lane; finish it on its first frame for now.
                Game.SetNativeOpening(false);
                if (!Game.Start(gameDir, Paths.Documents)) return Fail(Game.LastError);
                Started = true;
                _devsave = devsave > 0 ? devsave : GameSettings.Int("devsave", 0);
                if (UserSettings.Current.Speed != 1) Game.SetSpeed(UserSettings.Current.Speed);
                Game.SetFocus(_focused);
                SendWindow(Game);
                if (!GameSettings.Flag("mute"))
                {
                    _audio = gameObject.AddComponent<GameAudio>();
                    _audio.Attach(Game);
                }
                gameObject.AddComponent<StateOverlay>();
                Debug.Log($"ffx: booting the game (native {Game.Version.library_version})");
                return true;
            }
            catch (Exception e) { return Fail(e.Message); }
        }

        private void Update()
        {
            if (!Started || Game is not { } game || Error.Length != 0) return;
            try
            {
                SendWindow(game);
                View.Refresh(game);
                if (!game.IsRunning) { Fail(game.LastError is { Length: > 0 } why ? why : "native game stopped"); return; }
                if (View.Error.Length != 0) { Fail(View.Error); return; }
                if (_devsave > 0 && View.Current is { Update: > 30 } s && s.World.Event.Length > 0)
                {
                    if (!game.RequestDevSave(_devsave)) { Fail($"developer save {_devsave}: {game.LastError}"); return; }
                    _requestOpen = true;
                    Debug.Log($"ffx: developer save {_devsave} asked");
                    _devsave = 0;
                }
                if (_requestOpen)
                    foreach (var result in game.RequestResults())
                    {
                        Debug.Log($"ffx: request: {result}");
                        _requestOpen = false;
                    }
                _input.Poll(game, _focused, _captors.Count != 0);
                _selfTest?.Tick(this);
            }
            catch (Exception e) { Fail(e.Message); }
        }

        private void SendWindow(FfxGame game)
        {
            var size = new Vector2Int(Screen.width, Screen.height);
            var display = Screen.mainWindowDisplayInfo;
            var screen = new Vector2Int(display.width, display.height);
            if (screen.x <= 0 || screen.y <= 0) screen = size;
            var origin = Screen.mainWindowPosition;
            if (size == _sizeSent && screen == _screenSent && origin == _originSent) return;
            game.SetWindow(size, screen, origin);
            _sizeSent = size; _screenSent = screen; _originSent = origin;
        }

        private void OnApplicationFocus(bool focused)
        {
            _focused = focused;
            if (!Started || Game == null) return;
            if (!focused) _input.ReleaseHeld(Game);
            Game.SetFocus(focused);
        }

        /// <summary>While any view captures input, the native game's input is released.</summary>
        public void Capture(object who, bool on)
        {
            if (on)
            {
                if (_captors.Add(who) && _captors.Count == 1 && Started && Game != null) _input.ReleaseHeld(Game);
            }
            else _captors.Remove(who);
        }
        public void Tap(int scan, double hold = 0.1) => _input.Tap(scan, Time.realtimeSinceStartupAsDouble + hold);

        private bool Fail(string why)
        {
            Error = why;
            if (_selfTest != null) _selfTest.Finish(false, why);
            else Debug.LogError($"ffx: {why}");
            return false;
        }
        private void OnApplicationQuit() => StopGame();
        private void OnDestroy()
        {
            if (Instance != this) return;
            StopGame();
            Instance = null;
        }
        private void StopGame()
        {
            _audio?.Detach();
            if (Game == null) return;
            try { Game.Dispose(); Game = null; Started = false; }
            catch (TimeoutException e) { Debug.LogError($"ffx: {e.Message}"); } // OnDestroy retries after OnApplicationQuit.
        }
    }
}
