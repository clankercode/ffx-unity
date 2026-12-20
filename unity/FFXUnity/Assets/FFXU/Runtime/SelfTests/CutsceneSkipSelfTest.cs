#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using FFXU.Api;
using FFXU.Runtime.Media;
using FFXU.Runtime.RoomMap;
using FFXU.Runtime.UI;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

namespace FFXU.Runtime
{
    /// <summary>
    /// Cutscene skip self-check:
    /// <list type="bullet">
    /// <item><c>--selftest-cutscene-skip [--skip-walk=MAP] [--skip-shot=PATH]</c>: reaches a cutscene, verifies
    /// start, "Skipping…" notice, speed ×16, cancel + restore to 1.5×, restart, and automatic stop with speed
    /// restoration when control returns.</item>
    /// <item><c>--selftest-cutscene-skip=natural [--skip-walk=MAP]</c>: plays the same scene naturally at 1×
    /// confirming plain dialogue, logging the same final state line (map, story, party) for comparison;
    /// <c>--skip-natural-speed=S</c> (0.25-16) plays it at S× instead. Lane B582: it logs how long each voiced line
    /// stays up after its voice has ended (<c>voice-line</c> lines, from native's <c>ffxu_message_voice_x1_ms</c>) and,
    /// above ×1, fails if one stays up more than <c>--skip-voice-linger-max=S</c> (0.5) seconds after it without
    /// waiting for Confirm (the voice-end hold before B582 kept a ×2 line up to its ×1 time, up to 4 s, unless Confirm
    /// was pressed; the natural run presses only lines that wait for it); <c>--skip-natural-max=S</c> also fails
    /// the run if the scene takes longer than S seconds (e.g. the ×1 time ÷ speed plus a margin).</item>
    /// <item><c>--selftest-cutscene-skip=movie</c>: triggers the skip chord during a playing movie and verifies
    /// <see cref="MovieView.Skip"/> ends it without starting fast-forward.</item>
    /// <item><c>--selftest-cutscene-skip=choice</c>: talks to an NPC / save sphere that displays a plain waiting line
    /// followed by a choice, starts skip on the plain line at ×16, and verifies skip stops with
    /// <see cref="CutsceneSkip.StopReason.Choice"/> with <c>Picked == -1</c> and <c>Choice == InitialChoice</c>.</item>
    /// <item>With <c>--devsave=N</c> the scene is the one the developer save opens in (<c>--devsave=6</c>, Besaid's
    /// arrival): the check waits for the save to leave the title's map and skips a movie that plays before the scene.
    /// While the skip or the natural run waits for the scene to end, a plain line that stays open for Confirm fails
    /// in 5 s (<c>--selftest-stall=S</c>), whatever the event's frame counter does. <c>--skip-plant-stall</c> drops
    /// every Confirm tap, so the check must fail that way (its live proof); <c>--skip-trace[=S]</c> logs the scene's
    /// state every S seconds (0.25).</item>
    /// <item><c>--skip-unfocused</c> (lane B322; the plain skip mode and <c>=choice</c>): right after the skip starts,
    /// the window loses the focus as a window manager would take it, and stays unfocused for the whole skip (the
    /// cancel, the restart, the taps, the end). The skip must keep its speed, its "Skipping…" notice and its input
    /// hold exactly as focused, and give the hold back when it ends; the line says how long it was unfocused and how
    /// many frames, game updates and taps that took. The plain mode's scene may have no line that waits for Confirm
    /// (<c>--devsave=6</c> and <c>22</c>: 0 taps focused too): the tap proof is <c>=choice</c>, where only the skip's
    /// tap brings the choice up. With <c>--background=save</c> (which installs the background frame limit for the
    /// run) the check also sees the 30 fps limit lifted for the skip and back within 1.5 s after it.
    /// <c>--skip-plant-hold</c> refuses the host's auto-input hold, as before lane B322, so the check must fail;
    /// <c>--skip-plant-cap</c> keeps the unfocused frame limit during the skip (to measure what it costs).</item>
    /// <item><c>--selftest-cutscene-skip=button</c> (lane B344): the "Skip cutscene" button. In the developer save's scene
    /// a virtual mouse moves before the scene has run 4 s (the button must stay hidden), then after (it must show, in
    /// the lower left, with no Skip FMV or Skip tutorial button up); it is clicked once, and the skip must start at
    /// ×16 with the button hidden, end on control and give back the 1.5× it started from. The PASS line says when it
    /// showed, where, and the skip's time and presses.</item>
    /// </list>
    /// <para>Lane B344: the skip runs at ×16 and its Confirm comes from the native pacer, so a PASS line's <c>taps</c> are
    /// the pacer's presses plus C#'s own.</para>
    /// </summary>
    [DefaultExecutionOrder(200)]
    internal sealed class CutsceneSkipSelfTest : MonoBehaviour
    {
        private enum Mode { Skip, Natural, Movie, Choice, Button }
        private const int Confirm = CutsceneSkip.ConfirmScan;
        private const int FieldTalkConfirm = 0x2e; // C key: field confirm
        private const double TestBaseSpeed = 1.5;
        private const double StallSeconds = 5.0;
        private const double MovieStartLimitSeconds = 20.0;
        private static readonly Key[] Arrows = { Key.UpArrow, Key.DownArrow, Key.LeftArrow, Key.RightArrow };

        private Mode _mode;
        private int _walkTarget;
        private int _choiceWorker = -1;
        private int _talkWorker = -1;
        private bool _talked;
        private string? _shotPath;
        private bool _shotTaken;
        private bool _walking, _walked, _finish;
        private string? _walkError;
        private int _phase;
        private double _started, _sceneStarted, _nextTap, _movieSince = -1, _movieSkipAt = -1;
        private double _nextTrace = double.MaxValue, _nextMovieSkip;
        private bool _hasControlSince;
        private uint _controlSinceUpdate;
        private uint _lastTapUpdate;
        private int _naturalTaps;
        private double _naturalSpeed = 1.0;
        // Lane B582: per message window (0..7), the real time its voiced line's voice was first seen ended (-1: none).
        private readonly double[] _voiceEndedAt = { -1, -1, -1, -1, -1, -1, -1, -1 };
        private readonly int[] _voiceX1Ms = new int[8];
        private int _voicedLines;
        private double _maxLinger, _lingerLimit = 0.5, _naturalMax;
        private string _maxLingerLine = "none";
        // Lane B582: --skip-clip=DIR records the natural run at 60 fps (FrameClip: DIR/NNNN.jpg + frames.csv) and
        // --skip-wav=FILE records the mix as pulled (heard even in a muted run), so a run can be watched and listened to.
        private string? _clipDir, _wavPath;
        private bool _clipDone = true;
        private double _waitSceneAt = -1;
        private double _choiceTalkAt = -1;
        private double _choiceVerifyAt = -1;
        private bool _plant;
        // Lane B322: --skip-unfocused (the window loses the focus for the whole skip), --skip-plant-hold and
        // --skip-plant-cap. _skipLimit is the frame limit while the skip ran (lifted only with --background=save).
        private bool _unfocused;
        private double _unfocusedAt, _restoredAt;
        private uint _unfocusedUpdate;
        private int _unfocusedFrame;
        // Lane B456: the game's update and Unity's frame the skip started at (the restart's failure line says how far it ran).
        private uint _skipStartUpdate;
        private int _skipStartFrame;
        private int _skipLimit;
        private string? _unfocusedLine;
        private string _finalState = "";
        // The stall rule's input of the frame: set by CheckProgressStall, read by HeldLegitimately in the same check.
        private bool _untappable;
        private Func<bool> _roomLoading = static () => false;
        private readonly bool[] _arrows = new bool[4];
        private readonly SelfTestProgress _stall = new("CutsceneSkip");

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (GameSettings.Flag("selftest-cutscene-skip") || GameSettings.Arg("selftest-cutscene-skip") != null)
                new GameObject("Cutscene skip check").AddComponent<CutsceneSkipSelfTest>();
        }

        private void Awake()
        {
            string? arg = GameSettings.Arg("selftest-cutscene-skip");
            _mode = string.Equals(arg, "natural", StringComparison.OrdinalIgnoreCase) ? Mode.Natural
                : string.Equals(arg, "movie", StringComparison.OrdinalIgnoreCase) ? Mode.Movie
                : string.Equals(arg, "choice", StringComparison.OrdinalIgnoreCase) ? Mode.Choice
                : string.Equals(arg, "button", StringComparison.OrdinalIgnoreCase) ? Mode.Button
                : Mode.Skip;
            _walkTarget = GameSettings.Int("skip-walk", 0);
            // Review B294: natural mode at another speed, to compare a scene's time before/after a speed change.
            float naturalSpeed = GameSettings.Float("skip-natural-speed", 1f);
            _naturalSpeed = naturalSpeed >= UserSettings.MinSpeed && naturalSpeed <= UserSettings.MaxSpeed ? naturalSpeed : 1.0;
            float lingerLimit = GameSettings.Float("skip-voice-linger-max", 0.5f);
            if (lingerLimit > 0f) _lingerLimit = lingerLimit;
            _naturalMax = Math.Max(0f, GameSettings.Float("skip-natural-max", 0f));
            _clipDir = GameSettings.Arg("skip-clip");
            if (_clipDir != null) _clipDir = Path.GetFullPath(_clipDir);
            _wavPath = GameSettings.Arg("skip-wav");
            if (_wavPath != null) _wavPath = Path.GetFullPath(_wavPath);
            _choiceWorker = GameSettings.Int("choice-worker", -1);
            _talkWorker = GameSettings.Int("skip-talk", -1);
            _shotPath = GameSettings.Arg("skip-shot");
            if (_shotPath != null) _shotPath = Path.GetFullPath(_shotPath);
            if (GameSettings.Flag("skip-trace") || GameSettings.Arg("skip-trace") != null) _nextTrace = 0;
            _plant = GameSettings.Flag("skip-plant-stall");
            _unfocused = GameSettings.Flag("skip-unfocused");
            GameHost.PlantNoAutoInput = GameSettings.Flag("skip-plant-hold");
            if (GameHost.PlantNoAutoInput) Debug.Log("ffx selftest cutscene-skip: --skip-plant-hold: the host's auto-input hold is refused (the fault this check must find)");
            BackgroundPower.PlantNoLift = GameSettings.Flag("skip-plant-cap");
            if (BackgroundPower.PlantNoLift) Debug.Log("ffx selftest cutscene-skip: --skip-plant-cap: the unfocused frame limit is not lifted during the skip");
            // The shared rule's own hold (a room loading) stays; a window the taps cannot end is added to it.
            _roomLoading = _stall.Held;
            _stall.Held = HeldLegitimately;
            _started = Time.realtimeSinceStartupAsDouble;
        }

        private void OnDestroy()
        {
            if (_mouse != null) { InputSystem.RemoveDevice(_mouse); _mouse = null; }
            if (_savedBackground) InputSystem.settings.backgroundBehavior = _prevBackground;
            GameInput.DroppedTapScan = -1;
            GameHost.PlantNoAutoInput = false;
            BackgroundPower.PlantNoLift = false;
        }

        private void LateUpdate()
        {
            if (_finish || GameHost.Instance is not { } host || Ui.Instance is not { } ui) return;
            if (host.Error.Length != 0) { Finish(false, host.Error); return; }
            double now = Time.realtimeSinceStartupAsDouble;
            var s = host.View.Current;
            if (now - _started > GameSettings.Int("selftest-timeout", 180))
            {
                Finish(false, $"timed out in phase {_phase} (map={s?.World.Map}, level={s?.World.Level}, control={s?.World.PlayerControl}, skipping={ui.Pause.Skipping})");
                return;
            }
            if (host.StartupPackPending || host.Game is not { } game || s == null) return;
            if (_walkError != null) { Finish(false, _walkError); return; }
            if (_walking) return;
            if (_plant) GameInput.DroppedTapScan = Confirm;
            if (_phase > 0 && now >= _nextTrace)
            {
                _nextTrace = now + TraceSeconds();
                uint hidden = HiddenMessages(s);
                Debug.Log($"ffx selftest cutscene-skip: trace t={now - _started:F2} phase={_phase} speed={game.Speed:0.##} skipping={ui.Pause.Skipping} taps={ui.Pause.SkipTaps} naturalTaps={_naturalTaps} key={ProgressKey(s):x16} motion={StallMotion(s, hidden):x16} untappable={WaitsWithoutATap(s, hidden)} {Describe(s)}");
            }

            if (_mode == Mode.Movie) { TickMovie(host, game, ui, s, now); return; }

            if (_walkTarget > 0 && !_walked)
            {
                if (!FieldReady(s)) return;
                _walking = true;
                StartCoroutine(Walk(host, _walkTarget));
                return;
            }
            if (_talkWorker >= 0 && !_talked)
            {
                if (!FieldReady(s) || !ui.Pause.Warm) return;
                if (!game.PickupTestTalk(_talkWorker))
                { Finish(false, $"PickupTestTalk({_talkWorker}) refused: {game.LastError}"); return; }
                _talked = true;
                return;
            }

            if (_mode == Mode.Choice) { TickChoice(host, game, ui, s, now); return; }
            if (_mode == Mode.Button) { TickButton(host, game, ui, s, now); return; }
            if (_mode == Mode.Natural) { TickNatural(host, game, ui, s, now); return; }
            TickSkip(host, game, ui, s, now);
        }

        /// <summary><c>--skip-trace=S</c>: the seconds between trace lines (0.25 for a bare <c>--skip-trace</c>).</summary>
        private static double TraceSeconds() =>
            double.TryParse(GameSettings.Arg("skip-trace"), NumberStyles.Float, CultureInfo.InvariantCulture, out double seconds) && seconds > 0
                ? seconds : 0.25;

        /// <summary>
        /// The scene's state while the skip or the natural run waits for it to end: the map, the story, the running
        /// event's name, who has control, and every open window's state (its kind of wait, its text, its choice and
        /// cursor). Never a clock: the event's frame (<see cref="World.EventFrame"/>) goes up every update an event
        /// runs, so a line that never advances would always look like progress (lane B213).
        /// </summary>
        internal static ulong ProgressKey(Snapshot s)
        {
            ulong h = 14695981039346656037UL;
            h = (h ^ s.World.Map) * 1099511628211UL;
            h = (h ^ s.World.Story) * 1099511628211UL;
            h = (h ^ TextHash(s.World.Event)) * 1099511628211UL; // the event's id
            h = (h ^ (s.World.PlayerControl ? 1UL : 0UL)) * 1099511628211UL;
            h = (h ^ (s.World.MapChange ? 2UL : 0UL)) * 1099511628211UL;
            h = (h ^ (s.World.SceneLoading ? 4UL : 0UL)) * 1099511628211UL;
            h = (h ^ (s.World.Battle ? 8UL : 0UL)) * 1099511628211UL;
            h = (h ^ (s.World.Paused ? 16UL : 0UL)) * 1099511628211UL;
            h = (h ^ s.Menus.MainMask) * 1099511628211UL;
            var msgs = s.Messages;
            for (int i = 0; i < msgs.Count; i++)
            {
                var m = msgs[i];
                if (m.State == 0) continue;
                h = (h ^ m.Window) * 1099511628211UL;
                h = (h ^ m.State) * 1099511628211UL;
                h = (h ^ m.Mode) * 1099511628211UL;
                h = (h ^ m.Flags) * 1099511628211UL;
                h = (h ^ (ulong)(ushort)m.Choice) * 1099511628211UL;
                h = (h ^ (ulong)(ushort)m.Picked) * 1099511628211UL;
                for (int k = 0; k < m.Text.Length; k++) h = (h ^ m.Text[k]) * 1099511628211UL; // every byte
            }
            return h;
        }

        /// <summary>FNV-1a over a string's characters (0 for null or empty), allocating nothing: the live skip's, so both keys share it.</summary>
        internal static ulong TextHash(string? text) => CutsceneSkip.TextHash(text);

        /// <summary>
        /// The stall motion while the skip or the natural run waits for the scene to end: <see cref="ProgressKey"/>,
        /// and with no window open also the event's frame, because a scene may play on in silence for long (a camera
        /// move, a walk) and its frame is the only sign that it does. With a window open only the state counts.
        /// </summary>
        internal static long StallMotion(Snapshot s, uint hiddenMessages)
        {
            long key = unchecked((long)ProgressKey(s));
            return SelfTestProgress.HasOpenMessage(s) ? key : SelfTestProgress.Combine(key, s.World.EventFrame);
        }

        /// <summary>
        /// True while windows are open and none of them is a plain line waiting for Confirm
        /// (<see cref="CutsceneSkip.FindWaitingPlainWindow"/>): nothing the check taps can end them (a voiced line, a
        /// timed caption, a choice, a closing window), so standing there is the game's own wait, held like a room load
        /// for at most <see cref="SelfTestProgress.MaxHeldSeconds"/> of one still stretch.
        /// </summary>
        internal static bool WaitsWithoutATap(Snapshot s, uint hiddenMessages) =>
            SelfTestProgress.HasOpenMessage(s) && CutsceneSkip.FindWaitingPlainWindow(s, hiddenMessages) < 0;

        /// <summary>The windows a pickup toast hides: the skip's own rule for what it may tap.</summary>
        private static uint HiddenMessages(Snapshot s) =>
            PickupToasts.Active && GameHost.Instance?.Game is { } game ? game.PickupHidden(s.Update) : 0u;

        /// <summary>
        /// True once the developer save's scene has arrived: past the title's and the opening logo's maps, with no map
        /// change or scene load under way. Until then there is nothing to skip: the skip's rule refuses those maps, and
        /// a check that starts on them only gets <c>Ignored</c>.
        /// </summary>
        internal static bool SceneArrived(Snapshot s) =>
            !s.World.MapChange && !s.World.SceneLoading && !SelfTestProgress.IsTitleOrOpeningMap(s.World.Map);

        /// <summary><see cref="SceneArrived"/> with the PC menu warm (the skip starts through it).</summary>
        internal static bool InTheScene(Ui ui, Snapshot s) => SceneArrived(s) && ui.Pause.Warm;

        /// <summary>The scene's state for a trace or a failure line: what is open and how it waits.</summary>
        internal static string Describe(Snapshot s)
        {
            var sb = new StringBuilder(160);
            sb.Append($"map={s.World.Map} level={s.World.Level} event={s.World.Event} control={s.World.PlayerControl} update={s.Update} windows:");
            bool any = false;
            for (int i = 0; i < s.Messages.Count; i++)
            {
                var m = s.Messages[i];
                if (m.State == 0) continue;
                any = true;
                sb.Append($" [{m.Window}: state {m.State}, mode {m.Mode:x}, flags {m.Flags:x}, cursor {m.Choice}, picked {m.Picked}, {m.Text.Length} bytes]");
            }
            if (!any) sb.Append(" none");
            return sb.ToString();
        }

        /// <summary>
        /// Why the scene may stand still without a stall: a room loading (the shared rule's own hold), a window none of
        /// the check's taps can end, or a movie playing (the game waits for it).
        /// </summary>
        private bool HeldLegitimately() => _roomLoading() || _untappable || MovieView.Instance is { IsActive: true };

        private bool CheckProgressStall(Snapshot s, double now, string where)
        {
            uint hidden = HiddenMessages(s);
            _untappable = WaitsWithoutATap(s, hidden);
            if (!_stall.Check(now, where, StallMotion(s, hidden), $"{where} to advance")) return false;
            Finish(false, $"{_stall.Message} ({Describe(s)})");
            return true;
        }

        /// <summary>
        /// A movie before the scene (a developer save that opens on one): the chord skips movies, so the skip and the
        /// natural run both skip it and start on the in-engine scene. True while one is active.
        /// </summary>
        private bool SkipMovieBeforeScene(double now)
        {
            if (MovieView.Instance is not { IsActive: true } movie) return false;
            if (now >= _nextMovieSkip)
            {
                _nextMovieSkip = now + 1.0;
                if (movie.Skip())
                    Debug.Log($"ffx selftest cutscene-skip: skipped the movie before the scene ({movie.MovieName})");
            }
            return true;
        }

        private void TickMovie(GameHost host, Interop.FfxGame game, Ui ui, Snapshot s, double now)
        {
            var movie = MovieView.Instance;
            if (_phase == 0)
            {
                if (movie == null || !movie.IsActive || !movie.Playback.playing || movie.Playback.ended)
                {
                    if (now - _started > MovieStartLimitSeconds)
                        Finish(false, $"no movie started within {MovieStartLimitSeconds:F0}s (map={s.World.Map}, update={s.Update})");
                    return;
                }
                if (_movieSince < 0) { _movieSince = now; return; }
                if (now - _movieSince < 0.5) return;
                var result = ui.Pause.TriggerCutsceneSkipForTest(host, game);
                if (result != CutsceneSkip.TriggerResult.SkippedMovie || ui.Pause.Skipping)
                { Finish(false, $"movie chord returned {result}, skipping={ui.Pause.Skipping}"); return; }
                _movieSkipAt = now;
                _phase = 1;
                return;
            }
            if (movie == null || !movie.IsActive)
            {
                Finish(true, $"movie skipped via MovieView.Skip() in {now - _movieSkipAt:F2}s");
                return;
            }
            if (now - _movieSkipAt > StallSeconds)
                Finish(false, $"movie still active {StallSeconds:F0}s after Skip() (playing={movie.Playback.playing}, ended={movie.Playback.ended})");
        }

        private void TickChoice(GameHost host, Interop.FfxGame game, Ui ui, Snapshot s, double now)
        {
            switch (_phase)
            {
                case 0: // wait for field ready, then talk to NPC/object (default field confirm, or --choice-worker=W)
                    if (!FieldReady(s) || !ui.Pause.Warm)
                    {
                        if (CheckProgressStall(s, now, "choice wait field")) return;
                        return;
                    }
                    game.SetSpeed(TestBaseSpeed);
                    if (_choiceWorker >= 0)
                    {
                        if (!game.PickupTestTalk(_choiceWorker))
                        { Finish(false, $"PickupTestTalk({_choiceWorker}) refused: {game.LastError}"); return; }
                    }
                    else
                    {
                        host.TapUpdates(FieldTalkConfirm, 2);
                    }
                    _choiceTalkAt = now;
                    _phase = 1;
                    return;
                case 1: // wait for a plain waiting line and start cutscene skip on it
                    if (CutsceneSkip.HasChoice(s))
                    {
                        Finish(false, $"choice opened before any plain waiting line on map {s.World.Map}");
                        return;
                    }
                    if (!s.World.PlayerControl && CutsceneSkip.FindWaitingPlainWindow(s, 0) >= 0)
                    {
                        var start = ui.Pause.TriggerCutsceneSkipForTest(host, game);
                        if (start != CutsceneSkip.TriggerResult.Started || !ui.Pause.Skipping
                            || Math.Abs(game.Speed - CutsceneSkip.SkipSpeed) > 1e-6)
                        {
                            Finish(false, $"choice mode start failed: result={start} skipping={ui.Pause.Skipping} speed={game.Speed}");
                            return;
                        }
                        if (_unfocused && !LoseFocusForUnfocused(host, s, now)) return;
                        _phase = 2;
                        return;
                    }
                    if (now - _choiceTalkAt > StallSeconds)
                    {
                        Finish(false, $"no plain waiting line opened {StallSeconds:F0}s after talk on map {s.World.Map} (worker={_choiceWorker}, control={s.World.PlayerControl})");
                    }
                    return;
                case 2: // skip taps the plain line at ×16 and must stop cleanly on the following choice
                    if (CheckProgressStall(s, now, "choice skip phase 2")) return;
                    if (ui.Pause.Skipping)
                    {
                        if (_unfocused && host.Focused)
                        { Finish(false, RefocusedAgain(now)); return; }
                        if (_unfocused && !host.AutoInputHeld)
                        { Finish(false, $"--skip-unfocused: the skip did not go on unfocused: focused={host.Focused} autoInput={host.AutoInputHeld}"); return; }
                        return;
                    }
                    if (ui.Pause.LastSkipStop != CutsceneSkip.StopReason.Choice)
                    {
                        Finish(false, $"expected StopReason.Choice, got {ui.Pause.LastSkipStop} (worker={_choiceWorker}, taps={ui.Pause.SkipTaps}, map={s.World.Map})");
                        return;
                    }
                    if (ui.Pause.SkipTaps < 1)
                    {
                        Finish(false, $"choice stop occurred before any plain-line tap (taps={ui.Pause.SkipTaps})");
                        return;
                    }
                    if (Math.Abs(game.Speed - TestBaseSpeed) > 1e-6)
                    {
                        Finish(false, $"speed after Choice stop was {game.Speed}, expected {TestBaseSpeed}");
                        return;
                    }
                    _skipLimit = Application.targetFrameRate;
                    _choiceVerifyAt = now;
                    _phase = 3;
                    return;
                case 3: // hold 0.35s (~10 game updates) to prove no buffered tap leaks into the choice
                    if (now - _choiceVerifyAt < 0.35) return;
                    Message? choice = null;
                    for (int i = 0; i < s.Messages.Count; i++)
                        if (CutsceneSkip.IsChoice(s.Messages[i])) { choice = s.Messages[i]; break; }
                    if (choice == null)
                    {
                        Finish(false, $"choice window closed after Choice stop (a tap leaked into it; taps={ui.Pause.SkipTaps})");
                        return;
                    }
                    if (choice.Picked != -1 || choice.Choice != choice.InitialChoice)
                    {
                        Finish(false, $"choice mutated after Choice stop: picked={choice.Picked} cursor={choice.Choice} initial={choice.InitialChoice}");
                        return;
                    }
                    string line = $"choice-stop map={s.World.Map} level={s.World.Level} worker={_choiceWorker} window={choice.Window} state={choice.State} mode=0x{choice.Mode:x2} flags=0x{choice.Flags:x4} cursor={choice.Choice} initial={choice.InitialChoice} picked={choice.Picked} taps={ui.Pause.SkipTaps} speed={game.Speed:0.##}";
                    Debug.Log($"ffx selftest cutscene-skip: {line}");
                    _finalState = line;
                    if (_unfocused)
                    {
                        if (!UnfocusedSkipEnded(host, ui, s, now)) return;
                        _restoredAt = now;
                        _phase = 4;
                        return;
                    }
                    Finish(true, line);
                    return;
                case 4: // Lane B322: 1.5 s after the unfocused skip, the frame limit lifted for it must be back
                    UnfocusedLimitRestored(host, now);
                    return;
            }
        }

        // Lane B344: --selftest-cutscene-skip=button
        private Mouse? _mouse;
        private InputSettings.BackgroundBehavior _prevBackground;
        private bool _savedBackground;
        private bool _buttonRunning;

        private void TickButton(GameHost host, Interop.FfxGame game, Ui ui, Snapshot s, double now)
        {
            if (_buttonRunning) return;
            if (SkipMovieBeforeScene(now)) return;
            bool inScene = InTheScene(ui, s);
            if (inScene && SkipCutsceneButton.InEngineCutscene(s, false, false))
            {
                game.SetSpeed(TestBaseSpeed);
                _sceneStarted = now;
                _buttonRunning = true;
                StartCoroutine(ButtonRun(host, game, ui));
                return;
            }
            if (inScene)
            {
                if (_waitSceneAt < 0) _waitSceneAt = now;
                else if (now - _waitSceneAt > StallSeconds)
                    Finish(false, $"button mode: no in-engine cutscene within {StallSeconds:F0}s ({Describe(s)})");
            }
        }

        private void MoveMouse(Vector2 to, Vector2 delta, int buttons = 0) =>
            InputSystem.QueueStateEvent(_mouse!, new MouseState { position = to, delta = delta, buttons = (ushort)buttons });

        private IEnumerator ButtonRun(GameHost host, Interop.FfxGame game, Ui ui)
        {
            _prevBackground = InputSystem.settings.backgroundBehavior;
            _savedBackground = true;
            InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            _mouse = InputSystem.AddDevice<Mouse>();
            _mouse.MakeCurrent();
            var button = SkipCutsceneButton.Instance;
            if (button == null) { Finish(false, "SkipCutsceneButton.Instance is null"); yield break; }
            var centre = new Vector2(Screen.width * 0.5f, Screen.height * 0.5f);
            double min = SkipCutsceneButton.Controller.MinSceneSeconds;

            // 1. The mouse moves while the scene is younger than 4 s: hidden throughout.
            int step = 0;
            while (Time.realtimeSinceStartupAsDouble - _sceneStarted < min - 0.5)
            {
                MoveMouse(centre + new Vector2(step % 2 == 0 ? 8 : -8, 0), new Vector2(step % 2 == 0 ? 8 : -8, 0));
                step++;
                yield return null;
                if (button.IsVisible)
                { Finish(false, $"button shown {Time.realtimeSinceStartupAsDouble - _sceneStarted:F2}s into the cutscene (before {min:F0}s)"); yield break; }
                if (!InScene(host)) { Finish(false, $"the cutscene ended {Time.realtimeSinceStartupAsDouble - _sceneStarted:F2}s in, before {min:F0}s ({Describe(host.View.Current!)})"); yield break; }
            }

            // 2. Past 4 s with the mouse moving: shown, lower left, nothing else in that corner.
            double shownAt = -1;
            double limit = Time.realtimeSinceStartupAsDouble + 5;
            while (Time.realtimeSinceStartupAsDouble < limit)
            {
                MoveMouse(centre + new Vector2(step % 2 == 0 ? 8 : -8, 4), new Vector2(step % 2 == 0 ? 8 : -8, 4));
                step++;
                yield return null;
                if (button.IsVisible && button.ButtonElement?.panel != null) { shownAt = Time.realtimeSinceStartupAsDouble - _sceneStarted; break; }
                if (!InScene(host)) { Finish(false, "the cutscene ended before the button showed"); yield break; }
            }
            if (shownAt < 0) { Finish(false, $"button not shown {min:F0}+5 s into the cutscene with the mouse moving ({Describe(host.View.Current!)})"); yield break; }
            if (shownAt < min) { Finish(false, $"button shown at {shownAt:F2}s, before {min:F0}s"); yield break; }
            if (SkipFmvButton.Instance is { IsVisible: true } || SkipTutorialButton.Instance is { IsVisible: true })
            { Finish(false, "another Skip button is up in the same corner"); yield break; }
            yield return null; // a frame for the layout
            var bound = button.ButtonElement!.worldBound;
            var root = button.ButtonElement.panel.visualTree.worldBound;
            if (bound.width <= 0 || bound.height <= 0 || bound.center.x >= root.width * 0.5f || bound.center.y <= root.height * 0.5f)
            { Finish(false, $"button bounds {bound} not in the lower left of {root}"); yield break; }
            if (_shotPath != null) yield return CaptureShot(_shotPath);

            // 3. Click it once (the pointer moves onto it, as Skip FMV's check does).
            var at = new Vector2(bound.center.x * Screen.width / root.width, Screen.height - bound.center.y * Screen.height / root.height);
            for (int k = 3; k >= 0; k--)
            {
                MoveMouse(at + new Vector2(k * 10, 0), new Vector2(-10, 0));
                yield return null;
                yield return null;
            }
            double clickAt = Time.realtimeSinceStartupAsDouble;
            MoveMouse(at, Vector2.zero, 1);
            for (int i = 0; i < 4; i++) yield return null;
            MoveMouse(at, Vector2.zero);
            yield return null;
            yield return null;
            if (button.ClickCount != 1 || !button.LastClickAccepted)
            { Finish(false, $"click not accepted (clicks={button.ClickCount}, accepted={button.LastClickAccepted}, skipping={ui.Pause.Skipping})"); yield break; }
            if (!ui.Pause.Skipping && ui.Pause.LastSkipStop == CutsceneSkip.StopReason.None)
            { Finish(false, "the click started no skip"); yield break; }
            if (ui.Pause.Skipping && Math.Abs(game.Speed - CutsceneSkip.SkipSpeed) > 1e-6)
            { Finish(false, $"skip speed {game.Speed}, expected x{CutsceneSkip.SkipSpeed}"); yield break; }
            if (button.IsVisible) { Finish(false, "button still shown while the skip runs"); yield break; }

            // 4. The skip runs to control and gives the 1.5x back.
            double end = Time.realtimeSinceStartupAsDouble + GameSettings.Int("selftest-timeout", 180);
            while (ui.Pause.Skipping && Time.realtimeSinceStartupAsDouble < end)
            {
                if (button.IsVisible) { Finish(false, "button shown while the skip runs"); yield break; }
                yield return null;
            }
            var s = host.View.Current!;
            if (ui.Pause.Skipping) { Finish(false, $"skip still running ({Describe(s)})"); yield break; }
            if (ui.Pause.LastSkipStop != CutsceneSkip.StopReason.Control)
            { Finish(false, $"skip stopped for {ui.Pause.LastSkipStop}, expected Control"); yield break; }
            if (Math.Abs(game.Speed - TestBaseSpeed) > 1e-6)
            { Finish(false, $"speed after the skip {game.Speed}, expected {TestBaseSpeed}"); yield break; }
            double skipFor = Time.realtimeSinceStartupAsDouble - clickAt;
            Finish(true, $"button shown at {shownAt:F2}s at ({bound.x:F0},{bound.y:F0},{bound.width:F0}x{bound.height:F0}) of {root.width:F0}x{root.height:F0}, "
                + $"clicked once; skip x{CutsceneSkip.SkipSpeed:0.##} {skipFor:F2}s to control, taps={ui.Pause.SkipTaps}, speed back {game.Speed:0.##}; "
                + FormatState("button", s, game.Speed, ui.Pause.SkipTaps, Time.realtimeSinceStartupAsDouble - _sceneStarted));
        }

        /// <summary>Still the in-engine cutscene (no control back, nothing the skip refuses): a choice or a line keeps it.</summary>
        private static bool InScene(GameHost host) =>
            host.View.Current is { } s && !s.World.PlayerControl && !s.World.Battle;

        /// <summary>
        /// Lane B456: why a skip cannot start now, rule by rule, for a failure line. The scene's rules are
        /// <see cref="CutsceneSkip"/>'s own (the clauses of <see cref="CutsceneSkip.CanStartInEngine"/>, in its order),
        /// read beside what blocks the chord itself (<c>PauseView.TriggerCutsceneSkip</c>'s refusals: the PC menu, a
        /// captor of the host's input, an FFXU screen that holds it, the game's save screen, the cloister skip) and a
        /// movie. Empty when nothing keeps a skip from starting.
        /// </summary>
        internal static string StartRefusals(Snapshot? s, bool pauseOpen, bool captured, bool claimed, bool saveScreen,
            bool cloisterSkip, bool movieActive, int minigame)
        {
            if (s == null) return "no snapshot";
            var why = new StringBuilder(96);
            void Say(bool refused, string rule)
            {
                if (!refused) return;
                if (why.Length > 0) why.Append(", ");
                why.Append(rule);
            }
            Say(pauseOpen, "the PC menu is open");
            Say(captured, "another screen holds the host's input");
            Say(claimed, "an FFXU screen holds the input");
            Say(saveScreen, "the game's save screen is up");
            Say(cloisterSkip, "the cloister skip runs");
            Say(movieActive, "a movie plays");
            var w = s.World;
            Say(w.PlayerControl, "the player has control");
            Say(w.Battle, "a battle runs");
            Say(w.Paused, "the game is paused");
            Say(CutsceneSkip.IsTitleOrBootMap(w.Map), $"map {w.Map} is the title's or the opening's");
            CutsceneSkip.StopReason notScene = CutsceneSkip.NotCutsceneReason(s);
            Say(notScene != CutsceneSkip.StopReason.None, $"room {w.Map} or event {w.Event} is not a cutscene ({notScene})");
            Say(CutsceneSkip.MinigameLoop(minigame), $"a mini-game's loop runs (marker {minigame})");
            Say(CutsceneSkip.HasBlockingMenu(s), $"a menu is up (slots 0x{s.Menus.MainMask:x})");
            Say(CutsceneSkip.HasChoice(s), "a choice is up");
            return why.ToString();
        }

        private static string NothingIfEmpty(string why) => why.Length > 0 ? why : "nothing";

        /// <summary>
        /// Lane B456: whether the cutscene-skip self-check may cancel and restart the skip in this frame: the scene is
        /// the one the developer save opens in, the player has no control, and the skip's own start rule lets it.
        /// </summary>
        internal static bool RestartReady(bool inTheScene, bool playerControl, bool startable) =>
            inTheScene && !playerControl && startable;

        /// <summary>Lane B456: how long the cancel and the restart may wait for such a frame.</summary>
        internal const double RestartWaitSeconds = 3;

        /// <summary>B456 review: what the cancel-and-restart step does in a frame.</summary>
        internal enum RestartStep { Go, Wait, SkipEnded, Refused }

        /// <summary>
        /// B456 review: the restart wait's whole rule, so a test can plant a refusal. A frame the start rule takes: go. Else
        /// the skip must still run (one that ended by itself fails at once), and a refusal that outlasts
        /// <see cref="RestartWaitSeconds"/> fails: a late frame is waited for, a refused restart is never passed.
        /// </summary>
        internal static RestartStep RestartWait(bool ready, bool skipping, double waited) =>
            ready ? RestartStep.Go
            : !skipping ? RestartStep.SkipEnded
            : waited > RestartWaitSeconds ? RestartStep.Refused
            : RestartStep.Wait;

        /// <summary>Lane B456: when the wait for a startable frame began (-1: not waiting).</summary>
        private double _restartWaitAt = -1;

        /// <summary>Lane B456: <see cref="StartRefusals"/> read from the live game, with the skip button's mini-game marker.</summary>
        private static string StartRefusals(GameHost host, Snapshot? s) => StartRefusals(s,
            Ui.Instance?.Pause is { Blocking: true }, host.Captured, PcMenuRouting.Claimed, host.Game?.SaveScreen != 0,
            Ui.Instance?.Cloister is { SkipActive: true }, Media.MovieView.Instance is { IsActive: true },
            SkipCutsceneButton.MinigameReason(host.Game));

        private void TickSkip(GameHost host, Interop.FfxGame game, Ui ui, Snapshot s, double now)
        {
            switch (_phase)
            {
                case 0:
                    // The scene the developer save opens in: a movie before it is skipped, the title's map is not a scene,
                    // and the skip starts when its own rule lets it (nothing it refuses lies over the scene).
                    if (SkipMovieBeforeScene(now)) return;
                    bool inScene = InTheScene(ui, s);
                    if (RestartReady(inScene, s.World.PlayerControl, CutsceneSkip.CanStartInEngine(s, false, false)))
                    {
                        game.SetSpeed(TestBaseSpeed);
                        _sceneStarted = now;
                        var start = ui.Pause.TriggerCutsceneSkipForTest(host, game);
                        if (start != CutsceneSkip.TriggerResult.Started || !ui.Pause.Skipping
                            || !ui.Pause.SkipNoticeShown || ui.Pause.SkipNotice != "Skipping…"
                            || Math.Abs(game.Speed - CutsceneSkip.SkipSpeed) > 1e-6)
                        {
                            Finish(false, $"start failed: result={start} skipping={ui.Pause.Skipping} notice={ui.Pause.SkipNoticeShown}/'{ui.Pause.SkipNotice}' speed={game.Speed} captured={host.Captured} claimed={PcMenuRouting.Claimed} saveScreen={game.SaveScreen} ({Describe(s)}); kept from starting: {NothingIfEmpty(StartRefusals(host, s))}");
                            return;
                        }
                        _skipStartUpdate = s.Update; _skipStartFrame = Time.frameCount;
                        if (_unfocused && !LoseFocusForUnfocused(host, s, now)) return;
                        _phase = _talkWorker >= 0 ? 2 : 1;
                        return;
                    }
                    // Not there yet: the title's map or a load; or in play with nothing the skip may start on (control
                    // back, a choice, a menu), which is this check's fault when it lasts.
                    if (inScene)
                    {
                        if (_waitSceneAt < 0) _waitSceneAt = now;
                        else if (now - _waitSceneAt > StallSeconds)
                        {
                            Finish(false, s.World.PlayerControl
                                ? $"no cutscene started within {StallSeconds:F0}s (map={s.World.Map}, level={s.World.Level})"
                                : $"cutscene not startable within {StallSeconds:F0}s (choice={CutsceneSkip.HasChoice(s)} mainMask={s.Menus.MainMask:x} captured={host.Captured} claimed={PcMenuRouting.Claimed}; {Describe(s)})");
                        }
                    }
                    return;
                case 1:
                    // Lane B456: the cancel and the restart wait for a frame the scene takes a skip in again (phase 0's
                    // rule). The frame after the start can differ from the start's: a moment's control inside the scene,
                    // or a menu the running skip taps through (it stops on control only after 15 updates), and a start
                    // is refused there while the skip still runs: the restart came back Ignored about one run in three.
                    // Waiting keeps the skip on, so the scene goes on as a player's own skip takes it.
                    bool ready = RestartReady(InTheScene(ui, s), s.World.PlayerControl, CutsceneSkip.CanStartInEngine(s, false, false));
                    if (!ready && _restartWaitAt < 0) _restartWaitAt = now;
                    switch (RestartWait(ready, ui.Pause.Skipping, ready ? 0 : now - _restartWaitAt))
                    {
                        case RestartStep.SkipEnded:
                            Finish(false, $"the skip ended by itself {unchecked(s.Update - _skipStartUpdate)} game updates and "
                                + $"{Time.frameCount - _skipStartFrame} frames after the start, before the cancel ({Describe(s)})");
                            return;
                        case RestartStep.Refused:
                            Finish(false, $"the scene took no restart within {RestartWaitSeconds:F0}s after the start "
                                + $"({now - _sceneStarted:F2}s in; kept from starting: {NothingIfEmpty(StartRefusals(host, s))}; {Describe(s)})");
                            return;
                        case RestartStep.Wait:
                            return;
                    }
                    // Verify cancel + speed restoration, then restart skip.
                    if (!ui.Pause.CancelCutsceneSkipForTest(game))
                    { Finish(false, "cancel returned false while skipping"); return; }
                    if (ui.Pause.Skipping || ui.Pause.SkipNoticeShown || Math.Abs(game.Speed - TestBaseSpeed) > 1e-6)
                    { Finish(false, $"after cancel: skipping={ui.Pause.Skipping} notice={ui.Pause.SkipNoticeShown} speed={game.Speed}"); return; }
                    var restart = ui.Pause.TriggerCutsceneSkipForTest(host, game);
                    if (restart != CutsceneSkip.TriggerResult.Started || !ui.Pause.Skipping
                        || !ui.Pause.SkipNoticeShown || Math.Abs(game.Speed - CutsceneSkip.SkipSpeed) > 1e-6)
                    {
                        // Lane B456: the line says which rule kept the restart (a plain "Ignored" sent two lanes guessing)
                        // and how far the scene ran since the start: game updates, Unity frames and wall time.
                        Finish(false, $"restart failed: result={restart} skipping={ui.Pause.Skipping} notice={ui.Pause.SkipNoticeShown} speed={game.Speed}; "
                            + $"{unchecked(s.Update - _skipStartUpdate)} game updates and {Time.frameCount - _skipStartFrame} frames, {now - _sceneStarted:F3} s after the start; "
                            + $"kept from starting: {NothingIfEmpty(StartRefusals(host, s))} ({Describe(s)})"); return;
                    }
                    if (_unfocused && (host.Focused || !host.AutoInputHeld))
                    { Finish(false, $"--skip-unfocused: after the restart focused={host.Focused} autoInput={host.AutoInputHeld}"); return; }
                    // The PASS line describes the restarted skip (its taps are counted from here too).
                    _unfocusedAt = now; _unfocusedUpdate = s.Update; _unfocusedFrame = Time.frameCount;
                    _phase = 2;
                    break;
                case 2:
                    // Lane B322: unfocused, the skip must run exactly as focused: speed, notice and input hold. While it
                    // runs only: on the frame it ends by itself the notice is gone and the speed is back, as below.
                    if (ui.Pause.Skipping && _unfocused && host.Focused)
                    { Finish(false, RefocusedAgain(now)); return; }
                    if (ui.Pause.Skipping && _unfocused && (!host.AutoInputHeld
                        || Math.Abs(game.Speed - CutsceneSkip.SkipSpeed) > 1e-6 || !ui.Pause.SkipNoticeShown))
                    {
                        Finish(false, $"--skip-unfocused: the skip did not go on unfocused: focused={host.Focused} autoInput={host.AutoInputHeld} speed={game.Speed:0.##} notice={ui.Pause.SkipNoticeShown} '{ui.Pause.SkipNotice}' ({Describe(s)})");
                        return;
                    }
                    if (CheckProgressStall(s, now, "skip phase 2")) return;
                    if (_shotPath != null && !_shotTaken && ui.Pause.SkipNoticeShown)
                    {
                        _shotTaken = true;
                        StartCoroutine(CaptureShot(_shotPath));
                    }
                    if (ui.Pause.Skipping) return;
                    if (ui.Pause.LastSkipStop != CutsceneSkip.StopReason.Control)
                    { Finish(false, $"stopped for {ui.Pause.LastSkipStop}, expected Control (map={s.World.Map}, story={s.World.Story})"); return; }
                    if (ui.Pause.SkipNoticeShown)
                    { Finish(false, "Skipping… notice stayed visible after stop"); return; }
                    if (Math.Abs(game.Speed - TestBaseSpeed) > 1e-6)
                    { Finish(false, $"speed after stop was {game.Speed}, expected {TestBaseSpeed}"); return; }
                    if (!s.World.PlayerControl)
                    { Finish(false, "player control false after Control stop"); return; }
                    _skipLimit = Application.targetFrameRate; // read as the skip ends: the limit it ran under
                    _finalState = FormatState("skip", s, game.Speed, ui.Pause.SkipTaps, now - _sceneStarted);
                    if (!_unfocused)
                    {
                        Debug.Log(_finalState);
                        Finish(true, _finalState);
                        break;
                    }
                    if (!UnfocusedSkipEnded(host, ui, s, now)) return;
                    if (ui.Pause.SkipTaps < 1)
                        _unfocusedLine += "; no line to tap in this scene (the focused run taps 0 too): =choice proves the taps";
                    Debug.Log(_finalState);
                    _restoredAt = now;
                    _phase = 3;
                    break;
                case 3:
                    UnfocusedLimitRestored(host, now);
                    break;
            }
        }

        /// <summary>Lane B322: the window loses the focus right after the skip started, as a window manager takes it.
        /// False when the check ended (no input hold stands in for the focus).</summary>
        /// <summary>Lane B322: the desktop gave the window its focus back while the skip still ran (a window of the test
        /// box's desktop closed), so the run was not unfocused throughout: the check asks for the run again.</summary>
        private string RefocusedAgain(double now) =>
            $"--skip-unfocused: the window was focused again at t={now - _started:F2} s while the skip still ran (the desktop "
            + "gave the focus back; see the \"focus gained\" line): not a clean unfocused run, run it again";

        private bool LoseFocusForUnfocused(GameHost host, Snapshot s, double now)
        {
            if (!host.AutoInputHeld)
            { Finish(false, $"--skip-unfocused: the skip holds no auto input (autoInput={host.AutoInputHeld})"); return false; }
            // Nothing is sent to the desktop's own focus.
            host.ForceFocusForTest(false);
            _unfocusedAt = now; _unfocusedUpdate = s.Update; _unfocusedFrame = Time.frameCount;
            Debug.Log($"ffx selftest cutscene-skip: --skip-unfocused: the window lost the focus at t={now - _started:F2} (focused={host.Focused}, auto input {host.AutoInputHeld})");
            return true;
        }

        /// <summary>Lane B322: a skip that ran with the window unfocused has ended: still unfocused, the input hold given
        /// back. Writes the line for the PASS. False when the check ended.</summary>
        private bool UnfocusedSkipEnded(GameHost host, Ui ui, Snapshot s, double now)
        {
            if (host.Focused)
            { Finish(false, "--skip-unfocused: the window was focused again before the skip ended"); return false; }
            if (host.AutoInputHeld || ui.Pause.SkipInputHeld)
            { Finish(false, $"--skip-unfocused: the skip's input hold outlived it (autoInput={host.AutoInputHeld})"); return false; }
            double unfocusedFor = Math.Max(now - _unfocusedAt, 1e-3);
            int frames = Time.frameCount - _unfocusedFrame;
            uint updates = unchecked(s.Update - _unfocusedUpdate);
            _unfocusedLine = $"--skip-unfocused: the whole skip ran with the window unfocused: {unfocusedFor:F2} s, {frames} Unity frames "
                + $"({frames / unfocusedFor:F0} fps, frame limit {_skipLimit} during the skip and {Application.targetFrameRate} after it), "
                + $"{updates} game updates ({updates / unfocusedFor:F0} upd/s at x{CutsceneSkip.SkipSpeed:0.##}), {ui.Pause.SkipTaps} taps";
            Debug.Log($"ffx selftest cutscene-skip: {_unfocusedLine}");
            return true;
        }

        /// <summary>Lane B322: 1.5 s after an unfocused skip ended, the background frame limit lifted for it must be back
        /// (only a run with <c>--background=save</c> has one). Ends the check once it has looked.</summary>
        private void UnfocusedLimitRestored(GameHost host, double now)
        {
            if (now - _restoredAt < 1.5) return;
            string pace = BackgroundPower.Instance == null
                ? "no background frame limit in this run (add --background=save to check the lift)"
                : $"background {BackgroundPower.State}, frame limit {Application.targetFrameRate}";
            Debug.Log($"ffx selftest cutscene-skip: --skip-unfocused: 1.5 s after the skip: {pace}");
            if (BackgroundPower.Instance != null && BackgroundPower.State == WindowState.Unfocused
                && Application.targetFrameRate > BackgroundPolicy.DefaultUnfocusedCap)
            { Finish(false, $"--skip-unfocused: the frame limit lifted for the skip stayed after it ({pace})"); return; }
            host.ForceFocusForTest(true); // the window's focus back for the exit
            _unfocused = false;
            Finish(true, $"{_finalState}; {_unfocusedLine}; after it: {pace}");
        }

        private void TickNatural(GameHost host, Interop.FfxGame game, Ui ui, Snapshot s, double now)
        {
            if (_phase == 0)
            {
                if (SkipMovieBeforeScene(now)) return;
                bool inScene = InTheScene(ui, s);
                if (s.World.PlayerControl || !inScene)
                {
                    if (s.World.PlayerControl && inScene)
                    {
                        if (_waitSceneAt < 0) _waitSceneAt = now;
                        else if (now - _waitSceneAt > StallSeconds)
                            Finish(false, $"no cutscene started within {StallSeconds:F0}s in natural mode (map={s.World.Map}, level={s.World.Level})");
                    }
                    return;
                }
                _waitSceneAt = -1;
                game.SetSpeed(_naturalSpeed);
                _sceneStarted = now;
                _phase = 1;
                if (_wavPath != null) GameAudio.BeginCapture(GameSettings.Int("selftest-timeout", 180));
                if (_clipDir != null) { _clipDone = false; StartCoroutine(RecordClip(_clipDir)); }
                return;
            }
            if (CheckProgressStall(s, now, "natural phase 1")) return;
            if (TrackVoiceLinger(game, s, now)) return;
            if (_naturalMax > 0 && now - _sceneStarted > _naturalMax)
            {
                Finish(false, $"natural run at x{_naturalSpeed:0.##} took over --skip-natural-max={_naturalMax:0.##}s "
                    + $"(map={s.World.Map}; {VoiceSummary()})");
                return;
            }
            if (CutsceneSkip.HasChoice(s) || CutsceneSkip.HasBlockingMenu(s))
            {
                Finish(false, $"natural run hit choice/menu (map={s.World.Map}, mainMask={s.Menus.MainMask:x})");
                return;
            }
            if (s.World.PlayerControl && !s.World.MapChange && !s.World.SceneLoading)
            {
                if (!_hasControlSince)
                {
                    _hasControlSince = true;
                    _controlSinceUpdate = s.Update;
                }
                else if (unchecked(s.Update - _controlSinceUpdate) >= CutsceneSkip.ControlHoldUpdates)
                {
                    string state = FormatState("natural", s, game.Speed, _naturalTaps, now - _sceneStarted) + " " + VoiceSummary();
                    Debug.Log(state);
                    Finish(true, state);
                }
                return;
            }
            _hasControlSince = false;
            uint hiddenMessages = PickupToasts.Active ? game.PickupHidden(s.Update) : 0u;
            bool canTap = _talkWorker >= 0
                ? HasOpenNonChoiceMessage(s, hiddenMessages)
                : CutsceneSkip.HasPlainOpenMessage(s, hiddenMessages);
            if (!s.World.MapChange && !s.World.SceneLoading
                && canTap
                && now >= _nextTap && unchecked(s.Update - _lastTapUpdate) >= CutsceneSkip.TapGapUpdates)
            {
                _nextTap = now + 0.5;
                _lastTapUpdate = s.Update;
                _naturalTaps++;
                host.TapUpdates(Confirm, 1);
            }
        }

        /// <summary>
        /// Lane B582: follows each message window's voiced line. Native's <c>voice_x1_ms</c> is above 0 from the first
        /// update the line's voice reads as ended until the page turns or the window closes, so the real time it stays
        /// above 0 is how long the line stayed up after its voice. Above ×1 a line kept more than
        /// <c>--skip-voice-linger-max</c> seconds past its voice fails the run (true: finished), unless the line waits
        /// for Confirm (the game's waiting bit): that wait is the reader's, and the run's own tap ends it.
        /// </summary>
        private bool TrackVoiceLinger(Interop.FfxGame game, Snapshot s, double now)
        {
            uint waiting = 0;
            var list = s.Messages;
            for (int i = 0; i < list.Count; i++)
            {
                var m = list[i];
                if (m.Window < 8 && m.State == 2 && (m.Mode & CutsceneSkip.WaitingModeBit) != 0) waiting |= 1u << m.Window;
            }
            for (int w = 0; w < 8; w++)
            {
                int ms = game.MessageVoiceX1Ms((uint)w);
                if (ms <= 0)
                {
                    if (_voiceEndedAt[w] >= 0) EndVoicedLine(w, now);
                    continue;
                }
                if (_voiceEndedAt[w] < 0)
                {
                    _voiceEndedAt[w] = now;
                    _voiceX1Ms[w] = ms;
                    _voicedLines++;
                    continue;
                }
                double linger = now - _voiceEndedAt[w];
                if (_naturalSpeed > 1.01 && linger > _lingerLimit && (waiting & (1u << w)) == 0)
                {
                    Finish(false, string.Format(CultureInfo.InvariantCulture,
                        "voiced line in window {0} (x1 voice {1:F2}s) still up {2:F2}s after its voice ended at x{3:0.##} "
                        + "(--skip-voice-linger-max={4:0.##}s): the line waits past its sped-up voice; {5}",
                        w, ms / 1000.0, linger, _naturalSpeed, _lingerLimit, VoiceSummary()));
                    return true;
                }
            }
            return false;
        }

        private void EndVoicedLine(int w, double now)
        {
            double linger = now - _voiceEndedAt[w];
            Debug.Log(string.Format(CultureInfo.InvariantCulture,
                "ffx selftest cutscene-skip: voice-line w={0} x1={1:F2}s up-after-voice={2:F3}s speed={3:0.##} t={4:F2}s",
                w, _voiceX1Ms[w] / 1000.0, linger, _naturalSpeed, now - _sceneStarted));
            if (linger > _maxLinger)
            {
                _maxLinger = linger;
                _maxLingerLine = string.Format(CultureInfo.InvariantCulture, "w{0} x1 {1:F2}s", w, _voiceX1Ms[w] / 1000.0);
            }
            _voiceEndedAt[w] = -1;
        }

        private string VoiceSummary() => string.Format(CultureInfo.InvariantCulture,
            "voiced={0} max-up-after-voice={1:F3}s ({2})", _voicedLines, _maxLinger, _maxLingerLine);

        private static bool HasOpenNonChoiceMessage(Snapshot s, uint hiddenMessages)
        {
            var list = s.Messages;
            for (int i = 0; i < list.Count; i++)
            {
                var m = list[i];
                if (m.State != 2 || CutsceneSkip.IsChoice(m) || m.Text.Length == 0) continue;
                if (m.Window < 32 && (hiddenMessages & (1u << m.Window)) != 0) continue;
                return true;
            }
            return false;
        }

        private static string FormatState(string mode, Snapshot s, double speed, int taps, double elapsed)
        {
            var sb = new StringBuilder();
            sb.Append($"ffx selftest cutscene-skip state: mode={mode} map={s.World.Map} level={s.World.Level} story={s.World.Story} party=");
            foreach (byte b in s.Save.Frontline) sb.Append(b.ToString("x2"));
            sb.Append('/');
            foreach (byte b in s.Save.Backline) sb.Append(b.ToString("x2"));
            sb.Append($" gil={s.Save.Gil} speed={speed:0.##} taps={taps} elapsed={elapsed:F2}s");
            return sb.ToString();
        }

        private static bool FieldReady(Snapshot s) =>
            s.World.PlayerControl && !s.World.Battle && !s.World.MapChange && !s.World.SceneLoading
            && StateView3D.Instance is { } w && w.MapLevel == s.World.Level && w.ModelsPending == 0;

        private IEnumerator CaptureShot(string path)
        {
            yield return new WaitForEndOfFrame();
            Texture2D? tex = null, rgb = null;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                tex = ScreenCapture.CaptureScreenshotAsTexture();
                rgb = new Texture2D(tex.width, tex.height, TextureFormat.RGB24, false);
                rgb.SetPixels32(tex.GetPixels32());
                rgb.Apply();
                File.WriteAllBytes(path, rgb.EncodeToPNG());
                Debug.Log($"ffx selftest cutscene-skip: picture {path}");
            }
            finally
            {
                if (tex != null) Destroy(tex);
                if (rgb != null) Destroy(rgb);
            }
        }

        private IEnumerator Walk(GameHost host, int target)
        {
            var s0 = host.View.Current!;
            string from = s0.World.Level;
            var data = MapData.Parse(host.Game!.ClassicMapGameData(from), s0.World.Map);
            MapExit? found = null;
            if (data != null)
                foreach (var e in data.Exits)
                    if (Array.IndexOf(e.Maps, target) >= 0) { found = e; break; }
            if (data?.Walk == null || found is not { } door || !PlayerAt(s0, out var start))
            { _walkError = $"{from} (map {s0.World.Map}) has no exit to map {target}"; _walking = false; yield break; }

            var way = Route(data.Walk, start, door.Middle);
            if (way.Count == 0) { _walkError = $"no walk route to exit {target}"; _walking = false; yield break; }
            var through = Flat(door.Middle - (way.Count > 1 ? way[way.Count - 2] : start));
            way.Add(door.Middle + (through.sqrMagnitude > 1e-4f ? through.normalized : Vector3.forward) * 40);

            host.Capture(this, true);
            float side = 1, best = float.MaxValue;
            double progressed = Time.realtimeSinceStartupAsDouble;
            bool flipped = false;
            while (!_finish && host.View.Current is { } s && s.World.Level == from && !s.World.MapChange)
            {
                double now = Time.realtimeSinceStartupAsDouble;
                if (!s.World.PlayerControl || !PlayerAt(s, out var p))
                {
                    Steer(host, Vector3.zero, side);
                    break;
                }
                int near = 0;
                float nearest = float.MaxValue;
                for (int i = 0; i < way.Count; i++)
                {
                    float d = Flat(way[i] - p).sqrMagnitude;
                    if (d < nearest) { nearest = d; near = i; }
                }
                float left = Flat(way[way.Count - 1] - p).magnitude + (way.Count - 1 - near) * 1000f;
                if (left < best - 1) { best = left; progressed = now; }
                else if (!flipped && now - progressed > 2.0)
                {
                    flipped = true; side = -side; best = float.MaxValue; progressed = now;
                }
                else if (now - progressed > StallSeconds)
                {
                    _walkError = $"walk stuck for {StallSeconds:F0}s at {p:F0} heading to map {target}";
                    break;
                }
                Steer(host, Flat(way[Mathf.Min(near + 2, way.Count - 1)] - p), side);
                yield return null;
            }
            Steer(host, Vector3.zero, side);
            host.Capture(this, false);
            _walking = false;
            _walked = true;
        }

        private static bool PlayerAt(Snapshot s, out Vector3 position)
        {
            foreach (var a in s.Actors)
                if (a.Kind == 0 && a.Id == 1) { position = new Vector3(a.Position.x, a.Position.y, -a.Position.z); return true; }
            position = Vector3.zero;
            return false;
        }

        private static Vector3 Flat(Vector3 v) => new(v.x, 0, v.z);

        private void Steer(GameHost host, Vector3 direction, float side)
        {
            float ahead = 0, across = 0;
            if (direction.sqrMagnitude > 1e-6f && StateView3D.ClassicCamera is { } camera)
            {
                direction.Normalize();
                ahead = Vector3.Dot(direction, Flat(camera.transform.forward).normalized);
                across = Vector3.Dot(direction, Flat(camera.transform.right).normalized) * side;
            }
            Hold(host, 0, ahead > .38f); Hold(host, 1, ahead < -.38f); Hold(host, 2, across < -.38f); Hold(host, 3, across > .38f);
        }

        private void Hold(GameHost host, int arrow, bool down)
        {
            if (_arrows[arrow] == down) return;
            _arrows[arrow] = down;
            host.Game?.ScanInput(ScanCode.Of(Arrows[arrow])!.Value, down);
        }

        private static List<Vector3> Route(WalkMesh mesh, Vector3 from, Vector3 to)
        {
            var way = new List<Vector3>();
            int n = mesh.TriangleCount;
            int start = Nearest(mesh, from), goal = Nearest(mesh, to);
            if (start < 0 || goal < 0) return way;
            var next = new int[n];
            for (int i = 0; i < n; i++) next[i] = -2;
            var queue = new Queue<int>();
            next[goal] = -1;
            queue.Enqueue(goal);
            while (queue.Count > 0 && next[start] == -2)
            {
                int t = queue.Dequeue();
                for (int k = 0; k < 3; k++)
                {
                    int o = mesh.Triangles[t * 7 + 3 + k];
                    if (o < 0 || o >= n || mesh.Blocked(o) || next[o] != -2) continue;
                    next[o] = t;
                    queue.Enqueue(o);
                }
            }
            if (next[start] == -2) return way;
            for (int t = start; t != goal; t = next[t]) way.Add(Between(mesh, t, next[t]));
            way.Add(to);
            return way;
        }

        private static Vector3 Corner(WalkMesh mesh, int triangle, int k)
        {
            int v = mesh.Triangles[triangle * 7 + k] * 3;
            return MapData.World(mesh.Vertices[v], mesh.Vertices[v + 1], mesh.Vertices[v + 2]);
        }

        private static Vector3 Between(WalkMesh mesh, int a, int b)
        {
            for (int pass = 0; pass < 2; pass++, (a, b) = (b, a))
                for (int k = 0; k < 3; k++)
                    if (mesh.Triangles[a * 7 + 3 + k] == b) return (Corner(mesh, a, k) + Corner(mesh, a, (k + 1) % 3)) * .5f;
            return (Corner(mesh, b, 0) + Corner(mesh, b, 1) + Corner(mesh, b, 2)) / 3;
        }

        private static int Nearest(WalkMesh mesh, Vector3 p)
        {
            int best = -1, under = -1;
            float bestDistance = float.MaxValue, underHeight = float.MaxValue;
            for (int t = 0; t < mesh.TriangleCount; t++)
            {
                if (mesh.Blocked(t)) continue;
                Vector3 a = Corner(mesh, t, 0), b = Corner(mesh, t, 1), c = Corner(mesh, t, 2), m = (a + b + c) / 3;
                float d = (m.x - p.x) * (m.x - p.x) + (m.z - p.z) * (m.z - p.z);
                if (d < bestDistance) { bestDistance = d; best = t; }
                float s0 = Side(a, b, p), s1 = Side(b, c, p), s2 = Side(c, a, p);
                bool inside = s0 >= 0 && s1 >= 0 && s2 >= 0 || s0 <= 0 && s1 <= 0 && s2 <= 0;
                if (inside && Mathf.Abs(m.y - p.y) < underHeight) { underHeight = Mathf.Abs(m.y - p.y); under = t; }
            }
            return under >= 0 ? under : best;
        }

        private static float Side(Vector3 a, Vector3 b, Vector3 p) => (b.x - a.x) * (p.z - a.z) - (b.z - a.z) * (p.x - a.x);

        private void Finish(bool pass, string why)
        {
            _finish = true;
            GameInput.DroppedTapScan = -1;
            Debug.Log($"ffx selftest cutscene-skip: {(pass ? "PASS" : "FAIL")} ({why})");
            StartCoroutine(Exit(pass));
        }

        private IEnumerator Exit(bool pass)
        {
            yield return new WaitForEndOfFrame();
            yield return null;
            if (_wavPath != null)
            {
                float[] pcm = GameAudio.EndCapture(out int channels, out int rate);
                WriteWav(_wavPath, pcm, channels, rate);
                Debug.Log(string.Format(CultureInfo.InvariantCulture,
                    "ffx selftest cutscene-skip: wav {0} ({1:F2}s, {2} Hz, {3} ch, from the scene's start)",
                    _wavPath, pcm.Length / (double)Math.Max(1, channels * rate), rate, channels));
            }
            double drainEnd = Time.realtimeSinceStartupAsDouble + 30.0;
            while (!_clipDone && Time.realtimeSinceStartupAsDouble < drainEnd) yield return null;
            SelfTestExit.Quit(pass ? 0 : 1);
        }

        /// <summary>Lane B582 (<c>--skip-clip</c>): one frame per drawn frame at 60 fps from the scene's start to the
        /// verdict; frames.csv gives each frame's game update and real time. Review B582: however the clip ends (its
        /// folder cannot be made, a frame throws), the player's frame rate comes back and <c>Exit</c> does not sit
        /// out its 30 s clip wait.</summary>
        private IEnumerator RecordClip(string dir)
        {
            int wasRate = Application.targetFrameRate, wasVsync = QualitySettings.vSyncCount;
            try
            {
                var clip = new UI.Battle.Overdrive.FrameClip(dir, 60 * 180);
                QualitySettings.vSyncCount = 0;
                Application.targetFrameRate = 60;
                var end = new WaitForEndOfFrame();
                while (!_finish)
                {
                    yield return end;
                    clip.Frame(GameHost.Instance?.View.Current is { } s ? s.Update : 0u);
                }
                double drainEnd = Time.realtimeSinceStartupAsDouble + 25.0;
                while (clip.Pending > 0 && Time.realtimeSinceStartupAsDouble < drainEnd) yield return null;
                clip.Close();
                Debug.Log($"ffx selftest cutscene-skip: clip {dir} frames={clip.Frames} skipped={clip.Skipped} refused={clip.Refused} pending={clip.Pending}");
            }
            finally
            {
                Application.targetFrameRate = wasRate;
                QualitySettings.vSyncCount = wasVsync;
                _clipDone = true;
            }
        }

        private static void WriteWav(string path, float[] pcm, int channels, int rate)
        {
            string? dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            channels = Math.Max(1, channels);
            int dataBytes = pcm.Length * 2;
            using var fs = File.Create(path);
            using var bw = new BinaryWriter(fs);
            bw.Write(Encoding.ASCII.GetBytes("RIFF"));
            bw.Write(36 + dataBytes);
            bw.Write(Encoding.ASCII.GetBytes("WAVEfmt "));
            bw.Write(16);
            bw.Write((short)1);
            bw.Write((short)channels);
            bw.Write(rate);
            bw.Write(rate * channels * 2);
            bw.Write((short)(channels * 2));
            bw.Write((short)16);
            bw.Write(Encoding.ASCII.GetBytes("data"));
            bw.Write(dataBytes);
            for (int i = 0; i < pcm.Length; i++)
                bw.Write((short)Mathf.RoundToInt(Mathf.Clamp(pcm[i], -1f, 1f) * 32767f));
        }
    }
}
