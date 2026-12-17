// FFXU (lane C1, shadow-harness): runs the C# answers beside the native game and reports where they differ.
#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using FFXU.Game.Archive;
using FFXU.Interop;
using FFXU.Runtime;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace FFXU.Shadow
{
    /// <summary>
    /// The shadow harness (<c>--shadow</c>; off by default, and nothing of it exists then). Once a frame it takes the
    /// newest snapshot the game published, and when its update is new, hands it to every checkpoint; each compares what
    /// the C# libraries (C0) answer with what the native game has for that same update. Updates the player drew no frame
    /// for are counted as skipped. The report goes to <c>shadow-report.json</c> in the run's data folder with one log
    /// line, <c>ffx shadow: N checks, M match, ...</c>, when <c>--shadow-seconds=S</c> runs out (then the player quits),
    /// or when the player quits (with 1 under <c>--shadow-strict</c> when anything mismatched, else 0). Mismatches are
    /// only reported: nothing here writes to the game, except that
    /// <c>--battle=F,G,N</c> asks for that battle as the self-tests do.
    /// </summary>
    [DefaultExecutionOrder(1150)]
    public sealed class ShadowHarness : MonoBehaviour
    {
        private static readonly List<IShadowCheckpoint> Extra = new();

        /// <summary>Adds a checkpoint to every harness that starts later (C2's VM comparisons; docs/shadow.md).</summary>
        public static void Register(IShadowCheckpoint checkpoint) => Extra.Add(checkpoint);

        public static ShadowHarness? Instance { get; private set; }

        private readonly List<IShadowCheckpoint> _checkpoints = new();
        private readonly ShadowReport _report = new();
        private readonly Stopwatch _clock = new();
        private ShadowContext? _context;
        private VbfArchive? _archive;
        private long _lastUpdate = -1;
        private double _deadline = double.PositiveInfinity;
        private bool _finished, _broken;
        // lane C2: --shadow-lockstep holds the game at every boundary until the update is checked, then steps one
        private bool _lockstep, _held;
        private long _stepAsked = -1;
        private double _stepAt;
        private string? _pendingResult;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (GameSettings.Flag("shadow")) new GameObject("Shadow harness").AddComponent<ShadowHarness>();
        }

        private void Awake()
        {
            Instance = this;
            DontDestroyOnLoad(gameObject);
            _checkpoints.Add(new SaveLoadCheckpoint());
            _checkpoints.Add(new RoomScriptCheckpoint());
            _checkpoints.Add(new BattleStartCheckpoint());
            _checkpoints.Add(new MessageCheckpoint());
            _lockstep = GameSettings.Flag("shadow-lockstep");
            _checkpoints.Add(new AtelVmCheckpoint(_lockstep, GameSettings.Int("shadow-plant", -1), GameSettings.Flag("shadow-reseed")));
            _checkpoints.AddRange(Extra);
            int seconds = GameSettings.Int("shadow-seconds", 0);
            if (seconds > 0) _deadline = Time.realtimeSinceStartupAsDouble + seconds;
            _report.Replay = ReplayArgs();
            Application.logMessageReceived += OnLog;
            Debug.Log($"ffx shadow: on ({_checkpoints.Count} checkpoints); replay: {_report.Replay}");
        }

        private void OnDestroy()
        {
            ReleaseHold();
            Application.logMessageReceived -= OnLog;
            if (Instance == this) Instance = null;
            _archive?.Dispose();
        }

        // GameHost logs every answer it drains from the native request queue; the developer save's is the one we
        // need (the first answer: a devboot note is not one, and RequestResults leaves those out already).
        private void OnLog(string line, string stack, LogType type)
        {
            const string prefix = "ffx: request: ";
            if (!line.StartsWith(prefix, StringComparison.Ordinal) || _context is not { RequestResultUpdate: < 0 }
                || _pendingResult != null) return;
            string result = line.Substring(prefix.Length);
            if (FfxGame.IsDevBootNote(result)) return;
            _pendingResult = result;
        }

        private void Update()
        {
            if (_finished || _broken) return;
            if (Time.realtimeSinceStartupAsDouble >= _deadline) { Finish(quit: true); return; }
            if (GameHost.Instance is not { Started: true, Game: { } game } host) return;
            if (host.View.Current is not { } snapshot) return;
            if (_context == null && !Begin(host, game)) return;
            var c = _context!;
            if (_lockstep && !Hold(host, game, snapshot.Update)) return;
            if (_pendingResult != null)
            {
                c.RequestResult = _pendingResult;
                c.RequestResultUpdate = snapshot.Update;
                _pendingResult = null;
                _report.Note($"developer save answered at update {snapshot.Update}: {c.RequestResult}");
            }
            if (snapshot.Update == _lastUpdate) return;
            if (_lastUpdate >= 0 && snapshot.Update > _lastUpdate + 1) _report.SkippedUpdates += snapshot.Update - _lastUpdate - 1;
            _lastUpdate = snapshot.Update;
            _report.UpdatesSeen++;
            c.Snapshot = snapshot;
            foreach (var cp in _checkpoints)
            {
                _clock.Restart();
                bool active;
                try { active = cp.Observe(c); }
                catch (Exception e)
                {
                    active = true;
                    _report.Note($"{cp.Name} threw at update {snapshot.Update}: {e.GetType().Name}: {e.Message}");
                    _report.MissingSample(new ShadowSample(snapshot.Update, cp.Name, "exception"), "exception", e.Message);
                }
                _report.Cost(cp.Name, active, _clock.Elapsed.TotalMilliseconds);
            }
            if (_lockstep) StepOne(game, snapshot.Update);
        }

        /// <summary>Lockstep: the game is held at a boundary before an update is looked at. False while waiting for
        /// the hold or for the step asked to arrive (a step lands as the next snapshot).</summary>
        private bool Hold(GameHost host, FfxGame game, uint update)
        {
            if (!_held)
            {
                host.HoldPause(this, true, out bool refused);
                if (refused)
                {
                    _lockstep = false;
                    _report.Note("lockstep refused by the game: " + game.LastError);
                    return true;
                }
                _held = true;
                _report.Run["lockstep"] = "on";
            }
            if (!game.IsPaused) return false;
            if (_stepAsked >= 0 && update <= _stepAsked)
            {
                // the step has not shown yet; a lost one is asked for again after a second
                if (Time.realtimeSinceStartupAsDouble - _stepAt > 1.0) { _stepAsked = -1; StepOne(game, update); }
                return false;
            }
            return true;
        }

        private void StepOne(FfxGame game, uint update)
        {
            _stepAsked = update;
            _stepAt = Time.realtimeSinceStartupAsDouble;
            if (!game.Step(1))
                _report.Note($"lockstep: the step after update {update} was refused: {game.LastError}");
        }

        private bool Begin(GameHost host, FfxGame game)
        {
            string? dir = host.GameDirectory;
            if (string.IsNullOrEmpty(dir)) return false;
            var sw = Stopwatch.StartNew();
            try { _archive = Game.Atel.GameData.OpenArchive(dir!); }
            catch (Exception e)
            {
                _broken = true;
                Debug.LogError($"ffx shadow: the C# side cannot open the archive: {e.Message}");
                return false;
            }
            var archive = _archive;
            _context = new ShadowContext(_report, new ShadowSources(archive.Read), new NativeGame(game))
            {
                DevSave = GameSettings.Int("devsave", 0),
                Battle = ParseBattle(GameSettings.Arg("battle")),
            };
            _report.Run["archiveOpenMs"] = sw.Elapsed.TotalMilliseconds.ToString("0.###", CultureInfo.InvariantCulture);
            _report.Run["build"] = Application.version;
            _report.Run["devsave"] = _context.DevSave.ToString(CultureInfo.InvariantCulture);
            _report.Run["pairing"] = "by update: the snapshot the player drew, native answers of that update; others skipped";
            return true;
        }

        private void OnApplicationQuit() => Finish(quit: false);

        private void ReleaseHold()
        {
            if (!_held) return;
            _held = false;
            if (GameHost.Instance is { } host) host.HoldPause(this, false);
        }

        /// <summary>Ends the run: the checkpoints report what never came, the report is written and summarised.</summary>
        public void Finish(bool quit)
        {
            if (_finished) return;
            _finished = true;
            ReleaseHold();
            if (_context != null)
                foreach (var cp in _checkpoints)
                {
                    try { cp.Finish(_context); }
                    catch (Exception e) { _report.Note($"{cp.Name} threw finishing: {e.Message}"); }
                }
            string path = Path.Combine(Paths.Data, "shadow-report.json");
            try
            {
                Directory.CreateDirectory(Paths.Data);
                File.WriteAllText(path, _report.ToJson());
            }
            catch (Exception e)
            {
                Debug.LogError($"ffx shadow: the report could not be written: {e.Message}");
                path = "(not written)";
            }
            Debug.Log(_report.SummaryLine(path));
            foreach (var kv in _report.Checkpoints)
            {
                var s = kv.Value;
                Debug.Log(string.Format(CultureInfo.InvariantCulture,
                    "ffx shadow cost: {0}: {1} active calls {2:0.###} ms (max {3:0.###}), {4} idle calls {5:0.###} ms (max {6:0.###})",
                    kv.Key, s.ActiveCalls, s.ActiveMs, s.ActiveMaxMs, s.IdleCalls, s.IdleMs, s.IdleMaxMs));
            }
#if !UNITY_EDITOR
            if (quit) SelfTestExit.Quit(GameSettings.Flag("shadow-strict") && _report.Mismatches > 0 ? 1 : 0);
#endif
        }

        public static (int, int, int)? ParseBattle(string? arg)
        {
            if (string.IsNullOrEmpty(arg)) return null;
            var p = arg!.Split(',');
            return p.Length == 3 && int.TryParse(p[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int f)
                && int.TryParse(p[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int g)
                && int.TryParse(p[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) ? (f, g, n) : null;
        }

        private static string ReplayArgs()
        {
            var parts = new List<string> { "--shadow" };
            if (GameSettings.Flag("shadow-lockstep")) parts.Add("--shadow-lockstep");
            if (GameSettings.Flag("shadow-reseed")) parts.Add("--shadow-reseed");
            foreach (var name in new[] { "devsave", "battle", "language", "look", "shadow-plant" })
                if (GameSettings.Arg(name) is { } v) parts.Add($"--{name}={v}");
            return string.Join(" ", parts);
        }

        private sealed class NativeGame : IShadowNative
        {
            private readonly FfxGame _game;
            public NativeGame(FfxGame game) => _game = game;
            public string AtelDisasm(string which) => _game.AtelDisasm(which.Length == 0 ? null : which);
            public string? MessageText(uint update, uint window, string language) => _game.MessageText(update, window, language);
            public int BattleView(ref byte[] buffer) => _game.BattleView(ref buffer);
            public int BattleCameras(byte[] buffer) => _game.BattleCameras(buffer);
            public bool RequestBattle(int field, int group, int formation) => _game.RequestBattle(field, group, formation);
            public int AtelWorkers(ref byte[] buffer) => _game.AtelWorkersInto(ref buffer);
            public int AtelShadowLog(uint update, ref byte[] buffer) => FfxGame.AtelShadowLogInto(update, ref buffer);
        }
    }
}
