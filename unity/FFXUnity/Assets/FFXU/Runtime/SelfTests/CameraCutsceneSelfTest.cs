// FFXU (lane B221, fp-cutscene-lag): what a scene costs in each camera mode: the game's camera against FFXU's own.
#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using FFXU.Runtime.Cameras;
using FFXU.Runtime.Effects;
using FFXU.Runtime.Field.ClickToMove;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.Rendering;

namespace FFXU.Runtime
{
    /// <summary>
    /// <c>--selftest-camera-cutscene</c> (lane B221): plays the scene of the save a run starts with (<c>--loadpack=</c> or
    /// <c>--devsave=N</c>) and times it once per camera mode, the modes taking turns: one window of
    /// <c>--camera-cutscene-window</c> seconds (2) each, in the order of <c>--camera-cutscene-modes</c>
    /// (<c>game,first</c>), until <c>--camera-cutscene-seconds</c> seconds (40) are measured or the game hands the
    /// control back. In turn, every mode sees the whole scene, so what the scene itself changes (the shot, who is on
    /// screen) costs each of them the same.
    /// <list type="bullet">
    /// <item>Confirm is tapped while the game has the control (the talking) every <c>--camera-cutscene-tap</c> seconds
    /// (0.45; a long scene goes faster at 0.2), unless <c>--camera-cutscene-no-tap</c>;
    /// <c>--camera-cutscene-walk=MS</c> walks into the scene once the load's hold ends: up, right, down and left in
    /// turn, each for MS milliseconds, until the game takes the control. When the control comes back between two
    /// parts of the scene the walk starts again (eight walks at most). <c>--camera-cutscene-route=STEPS</c> walks a
    /// route instead: steps <c>u</c>, <c>r</c>, <c>d</c>, <c>l</c> with seconds (<c>u2.5,r1.5,u8</c>), until the game
    /// takes the control; the log names each step's end, every window the leader's place, and every room, story or
    /// event the run reaches.</item>
    /// <item><c>--camera-cutscene-lock</c> keeps the camera lock on (Tab) from the start: the own cameras stay through
    /// the scene, as the owner had it (build 119, guad06). Without it they give way to the game's camera as soon as the
    /// game takes the control, and the windows say so.</item>
    /// <item>Each window logs the game's updates a second, Unity's main-thread work minus its waits (mean, p95, p99),
    /// the render thread's and the GPU's time, the time between frames, the game's own main thread (<c>--host-cost</c>
    /// for it) and BenchProbe's spans; one line per mode sums them up. A frame counts for the camera drawn in it.</item>
    /// <item><c>--camera-cutscene-pause=S</c> holds the game paused for S seconds (<c>--camera-cutscene-pause-at=T</c>
    /// seconds into the scene, 10), the bug report's hold: the windows before and after it show what a pause changes.</item>
    /// <item>The rule (lane B221): the scene's frames (the game has the control; a full-screen movie's frames are never
    /// the rule's) in an own camera cost the Game camera's main-thread work within
    /// <c>--camera-cutscene-limit-ms</c> (1.0): in the mean, and in the p95 once both have <see cref="P95Frames"/> scene
    /// frames (<see cref="Rule"/>). The run's last line says PASS or FAIL. The frames in which the player walks are not
    /// the rule's: they are summed apart. Free holds the game still, so its scene frames lack the game's update: against
    /// the running Game camera they are not like for like, and the rule line says so (<see cref="UnlikeNote"/>).</item>
    /// <item>Lane B237: <c>--camera-cutscene-talk-all</c> walks to each non-player character in the room in turn
    /// (<see cref="TalkAllNext"/>; people only: the room's objects are talk targets too, and are skipped,
    /// <see cref="TalksTo"/>) so an event of many talks goes on into its scene; with <c>--camera-cutscene-until-movie</c>
    /// the run goes on until a full-screen movie has opened and closed (<see cref="TrackMovie"/>). A talk counts only
    /// when the walk arrived (<see cref="TalkCounts"/>, lane B240), and the farthest character whose path is clear is
    /// walked to next (<see cref="NextTalkTarget"/>), or one talked to before beside whom such a path starts. A run of
    /// failed walks with no talk between them gives the room up (<see cref="TalkGivesUp"/>): a check that walks stops
    /// when it is stuck.</item>
    /// </list>
    /// </summary>
    internal sealed class CameraCutsceneSelfTest : MonoBehaviour
    {
        private const int Confirm = 0x1c;

        /// <summary>The arrows' scan codes, the walk's order: up, right, down, left.</summary>
        private static readonly int[] Directions = { 0xc8, 0xcd, 0xd0, 0xcb };
        private static readonly string[] DirectionNames = { "up", "right", "down", "left" };
        /// <summary><c>--camera-cutscene-route</c>: the walk's steps (scan code, name, seconds); empty: the four directions.</summary>
        private readonly List<(int Code, string Name, float Seconds)> _route = new();
        private const int MaxWalks = 8;
        /// <summary><c>--camera-cutscene-walks</c>: how many walks into a scene a run may make.</summary>
        private int _maxWalks = MaxWalks;
        /// <summary><c>--camera-cutscene-exits</c>: the room's exits to walk to with click to move's path; null: none, empty: every exit.</summary>
        private List<int>? _exits;
        /// <summary><c>--camera-cutscene-look</c>: the degrees each step of the look around in place turns the view (0: none).</summary>
        private float _lookStep;
        /// <summary><c>--camera-cutscene-tour</c>: places (world x, z) to walk to and stand at, a counted window at each for the
        /// Game camera and for the first own camera asked turned to four sides.</summary>
        private readonly List<Vector2> _tour = new();
        private const float ExitWait = 45f;

        /// <summary>One drawn camera's frames, and one asked mode's windows.</summary>
        private sealed class Sum
        {
            /// <summary>Every frame's main-thread work minus its waits.</summary>
            internal readonly List<double> Work = new(4096);
            /// <summary>The frames in which the game had the control (the 3D scene, excluding full-screen FMV): the rule's frames.</summary>
            internal readonly List<double> SceneWork = new(4096), SceneRender = new(4096), SceneGpu = new(4096), SceneGap = new(4096);
            internal readonly List<double> Render = new(4096), Gpu = new(4096), Gap = new(4096), UpdateMs = new(512), UpdatesPerSecond = new(64);
            internal int Windows, Frames, NoControl;
            internal long Updates, Ticks;
            internal double Seconds, GameSeconds;
        }

        private readonly List<CameraMode> _modes = new();
        private readonly Dictionary<CameraMode, Sum> _sums = new();
        private readonly SelfTestProgress _stall = new("CameraCutscene");
        private string _stage = "camera-cutscene start", _stageWait = "the camera-cutscene setup";
        private double _stageLimit = SelfTestProgress.BootStallSeconds;
        private int _stageVersion;
        private bool _finished, _lock, _tap = true, _probes, _talkAll, _untilMovie;
        private readonly HashSet<int> _talked = new();
        private readonly HashSet<int> _talkSaid = new(); // the room's objects talk-all skipped, each said once
        /// <summary>talk-all (lane B240): where the walk to a character ended when it did not arrive, by worker id. The
        /// character is walked to again over a clear path, and only once the leader is further than
        /// <see cref="RetryFromElsewhere"/> from that place (<see cref="NextTalkTarget"/>).</summary>
        private readonly Dictionary<int, Vector3> _talkFailedFrom = new();
        /// <summary>why <see cref="NextTalkTarget"/> took a character talked to before, for the log: "leads" (from beside
        /// it an un-talked one has a clear path) or "away" (the leader stands where a walk to one ended).</summary>
        internal static string PickWhy = "";
        /// <summary>talk-all (lane B240): the characters talked to before that were walked to again since the last talk
        /// arrived, to bring the leader to a place an un-talked one has a clear path from (<see cref="NextTalkTarget"/>).
        /// Each is gone to once between two talks: a second walk there would end the same way.</summary>
        private readonly HashSet<int> _stonesTried = new();
        /// <summary>talk-all (lane B240's review): walks in a row that did not arrive, nobody talked to between them, since
        /// the last arrival, round or room. Past <see cref="TalkGivesUp"/> talk-all gives the room up.</summary>
        private int _talkFailedInARow;
        /// <summary>talk-all (lane B240's review): <see cref="TalkGivesUp"/> gave this room up. Talk-all's later calls in
        /// it return at once, so the failing walks are not started over, while the game is in the event part
        /// <see cref="_talkGivenUpIn"/> names; another part, or another room, starts the room over.</summary>
        private bool _talkGivenUp;
        /// <summary>talk-all: the room and the game's event part (<see cref="TalkPlace"/>) in which the room was given
        /// up.</summary>
        private string _talkGivenUpIn = "";
        /// <summary>talk-all: the round (1 or 2; 3: done), how many the round walked to, whether the room's people were ever
        /// walked to, the room <see cref="_talked"/> is for, and since when the player has held the control without a break
        /// (-1: not now).</summary>
        private int _talkRound = 1, _talkedInRound;
        private bool _talkedEver;
        private string _talkLevel = "";
        /// <summary>talk-all (lane B244): the walker's path searches of the leader's place (<see cref="TalkPaths"/>), where
        /// the leader stood for them (<see cref="TalkPathsAt"/>), the room, and how the room stood (targets and characters,
        /// <see cref="RoomStamp"/>): a pick at the same place, in a room that stands as it did, asks no path again.</summary>
        private TalkPaths? _talkPaths;
        private Vector3 _talkPathsAt;
        private string _talkPathsLevel = "";
        private int _talkPathsStamp;
        private double _controlSteady = -1;
        private bool _movieActive, _movieSeen, _movieClosed, _moviePictureShown;
        private string _movieName = "";
        private double _movieOpenAt, _movieClosedAt, _moviePicAt = -1, _movieBehindSum, _movieBehindMax;
        private long _movieFirstFrame = -1, _movieLastFrame = -1, _movieFirstDec = -1, _movieLastDec = -1;
        private int _movieBehindSamples;
        private readonly List<double> _movieWork = new(2048), _movieRender = new(2048), _movieGpu = new(2048);
        private float _window = 2f, _settle = .5f, _seconds = 40f, _walkMs, _pauseSeconds, _pauseAt = 10f, _controlWait = 30f, _tapEvery = .45f;
        private double _limitMs = 1.0, _sceneBegan = -1;
        private int _fps = 60, _windows, _walks;
        private double _lastTap;
        private string _where = "";
        private readonly StringBuilder _file = new();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (!GameSettings.Flag("selftest-camera-cutscene") || GameHost.Instance == null) return;
            var go = new GameObject("Camera cutscene check");
            DontDestroyOnLoad(go);
            go.AddComponent<CameraCutsceneSelfTest>().ReadArgs();
        }

        private void ReadArgs()
        {
            foreach (var name in (GameSettings.Arg("camera-cutscene-modes") ?? "game,first").Split(','))
            {
                if (CameraMath.ParseMode(name) is { } mode && !_modes.Contains(mode)) _modes.Add(mode);
                else Debug.LogWarning($"ffx camera-cutscene: unknown camera mode '{name}'");
            }
            if (_modes.Count == 0) _modes.Add(CameraMode.Game);
            _window = Mathf.Max(.2f, GameSettings.Float("camera-cutscene-window", _window));
            _settle = Mathf.Max(0f, GameSettings.Float("camera-cutscene-settle", _settle));
            _seconds = Mathf.Max(_window, GameSettings.Float("camera-cutscene-seconds", _seconds));
            _limitMs = Math.Max(0, GameSettings.Float("camera-cutscene-limit-ms", (float)_limitMs));
            _walkMs = Mathf.Max(0, GameSettings.Float("camera-cutscene-walk", 0));
            _controlWait = Mathf.Max(1f, GameSettings.Float("camera-cutscene-control-wait", _controlWait));
            _maxWalks = Mathf.Max(1, GameSettings.Int("camera-cutscene-walks", MaxWalks));
            _pauseSeconds = Mathf.Max(0, GameSettings.Float("camera-cutscene-pause", 0));
            _pauseAt = Mathf.Max(0, GameSettings.Float("camera-cutscene-pause-at", _pauseAt));
            _fps = GameSettings.Int("camera-cutscene-fps", _fps);
            _tapEvery = Mathf.Max(.05f, GameSettings.Float("camera-cutscene-tap", _tapEvery));
            _lock = GameSettings.Flag("camera-cutscene-lock");
            _lookStep = Mathf.Clamp(GameSettings.Float("camera-cutscene-look", 0), 0, 180);
            foreach (string place in (GameSettings.Arg("camera-cutscene-tour") ?? "").Split('|', ';'))
            {
                var parts = place.Split(',');
                if (parts.Length != 2 || !float.TryParse(parts[0].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out float x)
                    || !float.TryParse(parts[1].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out float z))
                {
                    if (place.Trim().Length > 0) Debug.LogWarning($"ffx camera-cutscene: tour place '{place}' is not x,z");
                    continue;
                }
                _tour.Add(new Vector2(x, z));
            }
            if (GameSettings.Flag("camera-cutscene-exits") || GameSettings.Arg("camera-cutscene-exits") != null)
            {
                _exits = new List<int>();
                foreach (string text in (GameSettings.Arg("camera-cutscene-exits") ?? "").Split(','))
                    if (int.TryParse(text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int i) && !_exits.Contains(i))
                        _exits.Add(i);
            }
            _tap = !GameSettings.Flag("camera-cutscene-no-tap");
            _probes = !GameSettings.Flag("camera-cutscene-no-probes");
            _talkAll = GameSettings.Flag("camera-cutscene-talk-all");
            _untilMovie = GameSettings.Flag("camera-cutscene-until-movie");
            foreach (string step in (GameSettings.Arg("camera-cutscene-route") ?? "").Split(','))
            {
                string text = step.Trim();
                if (text.Length == 0) continue;
                int d = "urdl".IndexOf(char.ToLowerInvariant(text[0]));
                float seconds = 1f;
                if (d < 0 || text.Length > 1 && (!float.TryParse(text.Substring(1), NumberStyles.Float, CultureInfo.InvariantCulture, out seconds)
                    || !(seconds > 0 && seconds <= 120)))
                {
                    Debug.LogWarning($"ffx camera-cutscene: route step '{step}' is not u, r, d or l with seconds");
                    continue;
                }
                _route.Add((Directions[d], DirectionNames[d], seconds));
            }
        }

        /// <summary>The leader's place in world units, for the log (the own cameras keep it current).</summary>
        private static string At()
        {
            var p = CameraModes.Instance?.LeaderPosition ?? Vector3.zero;
            return $"({p.x:F0}, {p.z:F0})";
        }

        /// <summary>Logs the room, story and event the game is in when they change (the first is the header line's).</summary>
        private void NoteWhere(GameHost host)
        {
            if (host.View.Current is not { } s) return;
            string where = $"{s.World.Level} (map {s.World.Map:x}, story {s.World.Story}, event {s.World.Event}), control {s.World.PlayerControl}, at {At()}";
            if (where == _where) return;
            bool first = _where.Length == 0;
            _where = where;
            if (!first) Log($"ffx camera-cutscene: now {where}, event frame {s.World.EventFrame}");
        }

        private void Stage(string stage, double limit, string waiting)
        {
            _stage = stage;
            _stageLimit = limit;
            _stageWait = waiting;
            _stageVersion++;
        }

        private IEnumerator Watch(GameHost host)
        {
            while (!_finished)
            {
                // talk-all's "the control back for good" (ControlForGood): a frame without the control starts that wait again
                if (!HasControl(host)) _controlSteady = -1;
                if (_stall.Check(Time.realtimeSinceStartupAsDouble, _stage, _stageVersion, _stageLimit, _stageWait))
                {
                    Finish(false, _stall.Message);
                    yield break;
                }
                yield return null;
            }
        }

        private void Update()
        {
            if (_finished || GameHost.Instance is not { Started: true } host) return;
            enabled = false;
            StartCoroutine(Run(host));
        }

        private static bool MapSettled(GameHost host) =>
            host.View.Current is { } s && !s.World.MapChange && !s.World.SceneLoading && !s.World.MapLoading
            && s.World.Level.Length > 0 && !s.World.Level.Contains("/titl/")
            && StateView3D.Instance is { } world && world.MapLevel == s.World.Level && world.ModelsPending == 0;

        private static bool HasControl(GameHost host) =>
            GameHost.Instance is { View: { Current: { World: { PlayerControl: true } } } };

        private IEnumerator Run(GameHost host)
        {
            StartCoroutine(Watch(host));
            foreach (var overlay in FindObjectsByType<StateOverlay>(FindObjectsSortMode.None)) overlay.enabled = false;
            foreach (var overlay in FindObjectsByType<FpsOverlay>(FindObjectsSortMode.None)) overlay.enabled = false;
            var modes = CameraModes.Instance;
            if (modes == null) { Finish(false, "the scene has no CameraModes"); yield break; }
            Directory.CreateDirectory(Paths.Data);
            double deadline = Time.realtimeSinceStartupAsDouble + GameSettings.Int("selftest-timeout", 420);

            Stage("the save's room", SelfTestProgress.BootStallSeconds, "the save's room to load");
            while (!MapSettled(host))
            {
                if (Time.realtimeSinceStartupAsDouble > deadline) { Finish(false, "the save's room never settled"); yield break; }
                yield return null;
            }
            yield return Wait(1.0);
            var s0 = host.View.Current!;
            Log($"ffx camera-cutscene: {s0.World.Level} (map {s0.World.Map:x}, story {s0.World.Story}, event {s0.World.Event}), control {s0.World.PlayerControl}, speed {GameSettings.Arg("speed") ?? "setting"}, window {Screen.width}x{Screen.height} ({SystemInfo.graphicsDeviceType}): modes {string.Join(",", _modes)}, lock {(_lock ? "on" : "off")}, windows of {_window:0.##} s");

            // the camera lock from the start, before the game takes the control: the leader followed is kept through the scene
            CameraModes.CameraLocked = _lock;
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = _fps > 0 ? _fps : -1;
            _sceneBegan = Time.realtimeSinceStartupAsDouble;

            if (_walkMs > 0 || _route.Count > 0 || _exits != null || _lookStep > 0 || _tour.Count > 0 || _talkAll)
            {
                // a load's hold (the game keeps the control while the room comes up) ends first
                Stage("waiting for the control", _controlWait + 10, "the control after the load");
                double until = Time.realtimeSinceStartupAsDouble + _controlWait;
                while (!HasControl(host) && Time.realtimeSinceStartupAsDouble < until) yield return null;
                var s1 = host.View.Current;
                Log($"ffx camera-cutscene: {(HasControl(host) ? "the control" : "no control")} {Time.realtimeSinceStartupAsDouble - _sceneBegan:F1} s in (event {s1?.World.Event} frame {s1?.World.EventFrame}); {(_talkAll ? "talking to every character in the room" : _exits != null ? "walking to the room's exits" : _tour.Count > 0 ? $"walking to {_tour.Count} places of the tour" : _lookStep > 0 ? $"looking around in steps of {_lookStep:0.#}" : _route.Count > 0 ? "walking the route " + GameSettings.Arg("camera-cutscene-route") : $"walking up to {_walkMs:0} ms a direction")}");
                if (_tour.Count > 0) yield return Tour(host);
                if (_lookStep > 0) yield return LookAround(host);
                if (_exits != null) yield return Exits(host);
                else if (_talkAll) yield return TalkAllNext(host, deadline);
                else if (_walkMs > 0 || _route.Count > 0) yield return Walk(host);
            }

            Stage("the scene", _seconds + 60, "the scene's windows");
            BenchProbe.Reset();
            BenchProbe.On = _probes;
            _sceneBegan = Time.realtimeSinceStartupAsDouble;
            bool paused = _pauseSeconds <= 0;
            int index = 0;
            while (Time.realtimeSinceStartupAsDouble - _sceneBegan < _seconds)
            {
                TrackMovie();
                if (_untilMovie && _movieClosed && Time.realtimeSinceStartupAsDouble - _movieClosedAt >= 2.0) break;
                bool inMovie = Media.MovieView.Instance is { IsActive: true };
                if (_talkAll && HasControl(host) && !inMovie)
                {
                    yield return TalkAllNext(host, deadline);
                    if (_finished) yield break;
                    if (_talkRound > 2 && HasControl(host) && !_untilMovie) break;
                    Stage("the scene", _seconds + 60, "the scene's windows");
                    inMovie = Media.MovieView.Instance is { IsActive: true };
                }
                var mode = _modes[index++ % _modes.Count];
                // Free camera holds the game paused: keep Game active during a full-screen FMV so the movie plays at its rate.
                if (inMovie && mode == CameraMode.Free) mode = CameraMode.Game;
                // entering an own mode waits for the scene to be clear for half a second (CameraMath.Settled)
                if (CameraModes.Asked != mode)
                {
                    modes.Ask(mode);
                    double until = Time.realtimeSinceStartupAsDouble + 2.5;
                    // talk-all taps only once it has walked to a character (lane B239): a tap at a moment of the control
                    // begins the one-line talk of whoever stands near (the Great Hall), not of the character walked to
                    while (modes.Drawn != mode && Time.realtimeSinceStartupAsDouble < until)
                    {
                        if (TalkAllTaps(_talkAll, HasControl(host))) Tap(host);
                        TrackMovie();
                        yield return null;
                    }
                }
                NoteWhere(host);
                yield return Measure(host, mode, _settle, false);
                if (!paused && Time.realtimeSinceStartupAsDouble - _sceneBegan >= _pauseAt)
                {
                    paused = true;
                    yield return Hold(host, _pauseSeconds);
                }
                yield return Measure(host, mode, _window, true);
                TrackMovie();
                if (_untilMovie && _movieClosed && Time.realtimeSinceStartupAsDouble - _movieClosedAt >= 2.0) break;
                if (_talkAll && HasControl(host) && Media.MovieView.Instance is not { IsActive: true })
                {
                    yield return TalkAllNext(host, deadline);
                    if (_finished) yield break;
                    if (_talkRound > 2 && HasControl(host) && !_untilMovie) break;
                    Stage("the scene", _seconds + 60, "the scene's windows");
                }
                else if (!StillInScene(host) && !_untilMovie)
                {
                    // the scene ended (or a save that starts in the field met nothing): walk into the next part
                    if (_walkMs <= 0 && _route.Count == 0 || _walks >= _maxWalks) break;
                    yield return Walk(host);
                    if (!StillInScene(host)) break;
                    Stage("the scene", _seconds + 60, "the scene's windows");
                }
                if (Time.realtimeSinceStartupAsDouble > deadline) { Finish(false, "timed out in the scene"); yield break; }
            }
            TrackMovie();
            BenchProbe.On = false;
            modes.Ask(CameraMode.Game);
            Summarize();
        }

        private Sum SumOf(CameraMode mode)
        {
            if (!_sums.TryGetValue(mode, out var sum)) _sums[mode] = sum = new Sum();
            return sum;
        }

        /// <summary>Lane B237: follows a full-screen movie while it plays and logs one line when it closes: how long, its
        /// two frame rates (the game's own movie clock and the decoder's), and how far the picture is held behind that
        /// clock for its sound (<see cref="Media.MovieView.HeardBehind"/>: a hold by design, the stock movie's sound being
        /// the clock, lane B18). The hold is no lip-sync measurement (the movie self-test's is).</summary>
        private void TrackMovie()
        {
            var mv = Media.MovieView.Instance;
            bool active = mv is { IsActive: true };
            double now = Time.realtimeSinceStartupAsDouble;
            if (active && !_movieActive)
            {
                _movieActive = true;
                _movieSeen = true;
                _movieClosed = false;
                _movieName = mv!.MovieName;
                _movieOpenAt = now;
                _moviePicAt = mv.PictureVisible ? now : -1;
                _moviePictureShown = mv.PictureVisible;
                _movieFirstFrame = mv.Playback.frame;
                _movieLastFrame = mv.Playback.frame;
                _movieFirstDec = mv.DecoderFrame;
                _movieLastDec = mv.DecoderFrame;
                _movieBehindSum = 0;
                _movieBehindMax = 0;
                _movieBehindSamples = 0;
                Log($"ffx camera-cutscene: movie opened {_movieName} at {now - _sceneBegan:F1} s");
            }
            if (active && mv != null)
            {
                if (mv.PictureVisible)
                {
                    if (!_moviePictureShown) { _moviePictureShown = true; _moviePicAt = now; }
                    if (_movieFirstFrame <= 0 && mv.Playback.frame > 0) _movieFirstFrame = mv.Playback.frame;
                    if (mv.Playback.frame > _movieLastFrame) _movieLastFrame = mv.Playback.frame;
                    if (_movieFirstDec < 0 && mv.DecoderFrame >= 0) _movieFirstDec = mv.DecoderFrame;
                    if (mv.DecoderFrame > _movieLastDec) _movieLastDec = mv.DecoderFrame;
                    double behindMs = Math.Abs(mv.HeardBehind) * 1000.0;
                    _movieBehindSum += behindMs;
                    if (behindMs > _movieBehindMax) _movieBehindMax = behindMs;
                    _movieBehindSamples++;
                }
            }
            else if (!active && _movieActive)
            {
                _movieActive = false;
                _movieClosed = true;
                _movieClosedAt = now;
                double wall = Math.Max(now - _movieOpenAt, 1e-3);
                double picWall = _moviePicAt >= 0 ? Math.Max(now - _moviePicAt, 1e-3) : wall;
                long nativeDelta = Math.Max(0, _movieLastFrame - Math.Max(0, _movieFirstFrame));
                long decDelta = _movieFirstDec >= 0 && _movieLastDec >= _movieFirstDec ? _movieLastDec - _movieFirstDec : 0;
                double meanBehind = _movieBehindSamples > 0 ? _movieBehindSum / _movieBehindSamples : 0;
                Log(string.Format(CultureInfo.InvariantCulture,
                    "ffx camera-cutscene: movie closed {0}: played {1:F2} s (picture {2:F2} s), native frames {3}..{4} ({5:F2} fps), " +
                    "decoder frames {6}..{7} ({8:F2} fps), the picture held {9:F0} ms behind the game's movie clock for its sound (mean; max {10:F0} ms), picture shown {11}",
                    _movieName, wall, picWall, _movieFirstFrame, _movieLastFrame, nativeDelta / picWall,
                    _movieFirstDec, _movieLastDec, decDelta / picWall, meanBehind, _movieBehindMax, _moviePictureShown));
            }
        }

        /// <summary>talk-all, when nobody un-talked is offered (<see cref="TalkAllNext"/>).</summary>
        internal enum TalkStep { Wait, NextRound, Finished }

        /// <summary>
        /// What talk-all does when nobody un-talked is offered. A round is over only once it has walked to someone: a moment
        /// without a talk target at all, between two parts of an event, ends no round (before the review it spent the second
        /// round, and the run ended at the Great Hall's first gap). Talk-all ends when the second round is over, when the room's
        /// people were never walked to, or when a round that has walked to nobody finds the control back for good; else the
        /// windows ask again.
        /// </summary>
        internal static TalkStep NoTarget(bool talkedThisRound, int round, bool talkedEver, bool controlForGood) =>
            talkedThisRound ? (round >= 2 ? TalkStep.Finished : TalkStep.NextRound)
            : !talkedEver || controlForGood ? TalkStep.Finished
            : TalkStep.Wait;

        /// <summary>True once the player has held the control for 2.5 s without a break (the scene's "over" wait); a frame
        /// without it starts the wait again.</summary>
        private bool ControlForGood(GameHost host)
        {
            if (!HasControl(host)) { _controlSteady = -1; return false; }
            if (_controlSteady < 0) _controlSteady = Time.realtimeSinceStartupAsDouble;
            return Time.realtimeSinceStartupAsDouble - _controlSteady >= 2.5;
        }

        /// <summary>The game's actor kind of a thing in the room (the save sphere, a chest), not a person: party models
        /// are 0, people 2, what a character holds 4.</summary>
        internal const int ObjectKind = 5;

        /// <summary>Whether talk-all walks to a talk target whose actor has <paramref name="kind"/> (-1: the game shows
        /// no actor for it): people, and what has no actor. The game offers its things as talk targets too (Besaid beach's
        /// nearest is its save sphere, worker 18), and their Confirm opens menus that never give the control back: before
        /// the review a run there measured the sphere's menu until its time was up.</summary>
        internal static bool TalksTo(int kind) => kind != ObjectKind;

        /// <summary>Whether the run taps Confirm now. talk-all taps only while the game has the control (lane B239): a tap
        /// in a moment of the player's control talks to whoever stands near (the Great Hall's one-line talks) and cuts the
        /// walk to the next character short. A run without talk-all taps as it always did, whoever has the control.</summary>
        internal static bool TalkAllTaps(bool talkAll, bool playerHasControl) => !talkAll || !playerHasControl;

        /// <summary>Takes the character out of this round's talked again: its walk was no talk.</summary>
        private static void Untalk(int workerId, HashSet<int> talked, ref int talkedInRound, bool talkedEverBefore, ref bool talkedEver)
        {
            talked.Remove(workerId);
            talkedInRound--;
            talkedEver = talkedEverBefore;
        }

        /// <summary>A walk the game cut short by taking the control while the walker was still on its way is no talk (lane
        /// B239): the walker had not reached the character and confirmed nothing, and a talk begins only by Confirm. The
        /// character stops counting as talked, so the next moment of the control walks to it again. A walk that stopped
        /// while the player still has the control (no path, out of time: the stick walk takes over) and a walk whose
        /// walker confirmed are judged by <see cref="TalkCounts"/>. Says whether the walk was cut short.</summary>
        internal static bool TalkCutShort(bool playerHasControl, bool walkerIsWalking, int workerId, HashSet<int> talked,
            ref int talkedInRound, bool talkedEverBefore, ref bool talkedEver)
        {
            if (playerHasControl || !walkerIsWalking) return false;
            Untalk(workerId, talked, ref talkedInRound, talkedEverBefore, ref talkedEver);
            return true;
        }

        /// <summary>Whether a talk-all walk counts as a talk: only on arrival (lane B240). The walker confirmed (it reached
        /// the character, turned to it and pressed Confirm), or the game's stick brought the leader into the character's
        /// talk range. Before, any walk that ended with the player still in control counted, and the Confirm tapped at the
        /// stand began the one-line talk of whoever stood near: in the Great Hall two walks to c005 were counted as talks
        /// and the character was never reached.</summary>
        internal static bool TalkCounts(bool walkerConfirmed, bool stickInRange) => walkerConfirmed || stickInRange;

        /// <summary>How far from the end of a walk that did not arrive the leader must have moved before the character is
        /// walked to again (lane B240): the same walk from the same place ends the same way.</summary>
        internal const float RetryFromElsewhere = 15f;

        /// <summary>The least a walk the game or the player ended may go on for and still not count as a failure of its
        /// character's (lane B240, <see cref="TalkFailed"/>): the Great Hall gives the control back for three frames
        /// between two parts of its event, and the walker stops at once.</summary>
        internal const float TriedSeconds = 1f;

        /// <summary>Whether a talk-all walk that did not arrive is a failure of the character's from where it began (lane
        /// B240): the character is then left un-talked and walked to again only over a clear path, from further than
        /// <see cref="RetryFromElsewhere"/> from where the walk ended. A walk that went on for <see cref="TriedSeconds"/>
        /// is one, whatever ended it. A shorter one is one only when the walker took it and ended it itself (it refused
        /// the talk, arrived short, gave up stuck): from the same place it would end the same way, and walking there
        /// again and again would keep the room from being finished. A short walk the game or the player ended (the control
        /// taken, a key, a menu) is not one. A stick walk's (lane B244: the game's stick for the walker, which found no
        /// path) is one whatever its time: before, one under <see cref="TriedSeconds"/> was none, and the next window made
        /// it again from the same place until the run's time was up.</summary>
        internal static bool TalkFailed(double ranSeconds, bool walkerStarted, WalkCancelReason stop) =>
            !walkerStarted || ranSeconds >= TriedSeconds || EndedByWalker(stop);

        /// <summary>
        /// talk-all (lane B244): the walker's path searches of one leader place, each made once. <see cref="NextTalkTarget"/>
        /// asked the same search more than once while it picked (where a stone stands the leader, once per un-talked it may
        /// lead to, and its own path beside that) and asked them all again at the next pick from the same place: a stick
        /// walk that ends where it began, every window. Each of <paramref name="clear"/> (a character's path from here is
        /// clear), <paramref name="standing"/> (where a walk to a character stands the leader) and <paramref name="leads"/>
        /// (from beside a character the path to another is clear) is called once a character, or pair, and kept while
        /// <see cref="TalkPathsAt"/> says the leader stands where they were made.
        /// </summary>
        internal sealed class TalkPaths
        {
            private readonly Func<int, bool> _clear;
            private readonly Func<int, Vector3> _standing;
            private readonly Func<int, int, bool> _leads;
            private readonly Dictionary<int, bool> _cleared = new();
            private readonly Dictionary<int, Vector3> _stood = new();
            private readonly Dictionary<ulong, bool> _led = new();

            internal TalkPaths(Func<int, bool> clear, Func<int, Vector3> standing, Func<int, int, bool> leads)
            {
                _clear = clear;
                _standing = standing;
                _leads = leads;
            }

            /// <summary>The path searches made so far.</summary>
            internal int Searches { get; private set; }

            internal bool Clear(int i)
            {
                if (!_cleared.TryGetValue(i, out bool clear)) { clear = _clear(i); _cleared[i] = clear; Searches++; }
                return clear;
            }

            internal Vector3 Standing(int i)
            {
                if (!_stood.TryGetValue(i, out Vector3 at)) { at = _standing(i); _stood[i] = at; Searches++; }
                return at;
            }

            internal bool Leads(int i, int j)
            {
                ulong key = ((ulong)(uint)i << 32) | (uint)j;
                if (!_led.TryGetValue(key, out bool leads)) { leads = _leads(i, j); _led[key] = leads; Searches++; }
                return leads;
            }
        }

        /// <summary>talk-all (lane B244): how far the leader may move for its path searches to be the same ones
        /// (<see cref="TalkPathsAt"/>): a walk that ends where it began, to well under this.</summary>
        internal const float SamePlace = 0.5f;

        /// <summary>talk-all (lane B244): whether the leader at <paramref name="me"/> stands where <paramref name="paths"/>
        /// were searched (<paramref name="there"/>): within <see cref="SamePlace"/>.</summary>
        internal static bool TalkPathsAt(Vector3 there, Vector3 me) => (me - there).sqrMagnitude <= SamePlace * SamePlace;

        /// <summary>
        /// talk-all (lane B244): the next round in the same room, for <see cref="NoTarget"/>'s NextRound. Who was talked to
        /// (<paramref name="talked"/>) stays talked to: a round is no new pass over the room's people. The Great Hall gives
        /// the control back for three frames between two parts of its event; nobody un-talked is offered in them, so the
        /// round ended there, and round 2 walked to c003, c007 and c006 again (lane B240's First run: 11 walks for 6 people,
        /// the Third run's 6). The new round counts its own talks (<paramref name="talkedInRound"/>) and is over by the rule
        /// of before. Returns the round's number.</summary>
        internal static int NewRound(int round, ref int talkedInRound, HashSet<int> talked)
        {
            talkedInRound = 0;
            return round + 1;
        }

        /// <summary>The stop reasons that are the walker's own (the walk came to its end), against those of the game, the
        /// player and the room.</summary>
        private static bool EndedByWalker(WalkCancelReason stop) => stop == WalkCancelReason.Arrived
            || stop == WalkCancelReason.Stuck || stop == WalkCancelReason.TalkRefused || stop == WalkCancelReason.None;

        /// <summary>Failed walks in a row that talk-all makes besides one for every person not talked to before it gives the
        /// room up (<see cref="TalkGivesUp"/>).</summary>
        internal const int FailedWalksEach = 3;

        /// <summary>
        /// Whether talk-all gives the room up (lane B240's review): <paramref name="failedInARow"/> walks in a row did not
        /// arrive and nobody was talked to between them, more than one for each person not talked to
        /// (<paramref name="unTalked"/>) and <see cref="FailedWalksEach"/> more. So each of them is walked to once before it.
        /// After that the choice is the last resort of <see cref="NextTalkTarget"/>: the character itself, walked to again
        /// from where its last walk ended, or two characters whose walks failed, walked to in turn. Each of those walks ends
        /// as the one before did, several a second when the walker refuses a talk at once, and left alone they would go on
        /// until the run's time was up. A check that walks stops when it is stuck (RULES); the room's people who were never
        /// reached are in the log. The give-up stands while the game is in the same event part of the room
        /// (<see cref="GivenUpStands"/>): in another part, or another room, the walks start over.
        /// </summary>
        internal static bool TalkGivesUp(int failedInARow, int unTalked) => failedInARow > unTalked + FailedWalksEach;

        /// <summary>The room and the game's event part that talk-all is in: where a room given up (<see cref="TalkGivesUp"/>)
        /// was given up, and what must change for the room to be started over (<see cref="GivenUpStands"/>).</summary>
        internal static string TalkPlace(GameHost host, string level) => level + " " + host.View.Current?.World.Event;

        /// <summary>Whether a room that talk-all gave up (<see cref="TalkGivesUp"/>) stays given up: while the game is in
        /// the event part it was given up in. In another part of the event in the same room the people may stand elsewhere
        /// or the game keep the leader off other ground, so there the walks are tried again from the first round.</summary>
        internal static bool GivenUpStands(string givenUpIn, string place) => givenUpIn == place;

        /// <summary>Whether a stick walk's arrival is the walk's arrival by itself (lane B240's review): the stick walk
        /// brought the leader into the character's talk range (<paramref name="stickInRange"/>) and the walker could not
        /// take over from there (<paramref name="walkerTurns"/> false: a room without a walk mesh, where the walker cannot
        /// run), so the stand's Confirm is given as before lane B240. When the walker takes over, it turns the leader to
        /// the character and confirms, or refuses when the game's own talk check would pick another: its word stands.</summary>
        internal static bool StickArrived(bool stickInRange, bool walkerTurns) => stickInRange && !walkerTurns;

        /// <summary>talk-all (lane B244): the walker's path searches of the leader's place (<see cref="TalkPaths"/>), kept
        /// while the leader stands within <see cref="SamePlace"/> of where they were made (<see cref="TalkPathsAt"/>) in a
        /// room that stands as it did (<see cref="RoomStamp"/>): the pick after a control gap, or after a walk that ended
        /// where it began, asks none again.</summary>
        private TalkPaths PathsFrom(GameHost host, ClickToMoveController ctrl, Vector3 me, string level)
        {
            int stamp = RoomStamp(host, ctrl);
            if (_talkPaths != null && level == _talkPathsLevel && stamp == _talkPathsStamp && TalkPathsAt(_talkPathsAt, me))
                return _talkPaths;
            _talkPathsAt = me;
            _talkPathsLevel = level;
            _talkPathsStamp = stamp;
            _talkPaths = new TalkPaths(
                i => PathClear(host, ctrl, ctrl.GetTalkTarget(i), me, out _),
                i => StandingAt(host, ctrl, ctrl.GetTalkTarget(i), me),
                (s, u) => StoneLeads(host, ctrl, ctrl.GetTalkTarget(s), ctrl.GetTalkTarget(u), me));
            return _talkPaths;
        }

        /// <summary>talk-all (lane B244): how the room stands for the walker's paths: every talk target's worker, slot and
        /// place and every character's slot and place, to the half unit, in one number. The same number, the same paths.</summary>
        private static int RoomStamp(GameHost host, ClickToMoveController ctrl)
        {
            int stamp = ctrl.TalkTargetCount * 39;
            for (int i = 0; i < ctrl.TalkTargetCount; i++)
            {
                var t = ctrl.GetTalkTarget(i);
                unchecked
                {
                    stamp = stamp * 31 + t.WorkerId;
                    stamp = stamp * 31 + t.ActorSlot;
                    stamp = stamp * 31 + Mathf.FloorToInt(t.PosX * 2f);
                    stamp = stamp * 31 + Mathf.FloorToInt(t.PosZ * 2f);
                }
            }
            foreach (var f in host.View.Actors())
            {
                if (!f.Shown || f.Actor.Player || f.Actor.Parent >= 0) continue;
                Vector3 at = f.Root.Origin;
                unchecked
                {
                    stamp = stamp * 31 + f.Actor.Slot;
                    stamp = stamp * 31 + Mathf.FloorToInt(at.x * 2f);
                    stamp = stamp * 31 + Mathf.FloorToInt(at.z * 2f);
                }
            }
            return stamp;
        }

        /// <summary>
        /// talk-all (lane B240): the character walked to next, or -1 when nobody un-talked is offered. A character whose
        /// walk failed before (<paramref name="failedFrom"/>: where it ended) is not walked to again while the leader is
        /// within <see cref="RetryFromElsewhere"/> of that place, nor over a path that is not clear while another can be
        /// had. Of the offered: first a character whose walk failed before, now that <paramref name="pathClear"/> holds for
        /// it; else the farthest one whose path is clear. When no path is clear, a character talked to before comes next
        /// that has a clear path from here and one from beside it to an un-talked character (<paramref name="stoneLeads"/>;
        /// each once, <paramref name="stonesTried"/>, and never beside the place a walk failed): the leader is brought
        /// round to a place the path is clear from. When there is none, the farthest un-talked is tried once all the same,
        /// those that never failed first. Last, with every un-talked character one whose walk ended where the leader
        /// stands, a character talked to before is walked to again to bring the leader away from that place
        /// (<see cref="EscapeStone"/>) and, failing that, the nearest un-talked one is walked to again all the same: the
        /// room may have changed, and talk-all never stands still while somebody is un-talked until a run of failed walks
    /// gives the room up (<see cref="TalkGivesUp"/>). Nearest first (before)
        /// took c005 across the Great Hall from beside c006, and that walk never arrived; farthest first crosses the room
        /// once and works back. Every path search (<paramref name="pathClear"/>, <paramref name="stoneLeads"/>,
        /// <paramref name="standingAt"/>) is made once a pick, through <paramref name="paths"/> (lane B244,
        /// <see cref="TalkPaths"/>): a new one when none is given; one kept from the last pick at the same place asks none.
        /// </summary>
        internal static int NextTalkTarget(int count, Func<int, Interop.TalkTargetInfo> target, Func<int, int> kindOf,
            HashSet<int> talked, IReadOnlyDictionary<int, Vector3> failedFrom, Vector3 me, HashSet<int> stonesTried, TalkPaths paths) =>
            NextTalkTarget(count, target, kindOf, talked, failedFrom, me, paths.Clear, stonesTried, paths.Leads, paths.Standing, paths);

        internal static int NextTalkTarget(int count, Func<int, Interop.TalkTargetInfo> target, Func<int, int> kindOf,
            HashSet<int> talked, IReadOnlyDictionary<int, Vector3> failedFrom, Vector3 me, Func<int, bool> pathClear,
            HashSet<int> stonesTried, Func<int, int, bool> stoneLeads, Func<int, Vector3> standingAt, TalkPaths? paths = null)
        {
            PickWhy = "";
            TalkPaths search = paths ?? new TalkPaths(pathClear, standingAt, stoneLeads);
            int retry = -1, clear = -1, any = -1, far = -1, nearest = -1, stone;
            float retryD2 = -1f, clearD2 = -1f, anyD2 = -1f, farD2 = -1f, nearD2 = float.MaxValue;
            List<int> unclear = new();
            for (int i = 0; i < count; i++)
            {
                var t = target(i);
                if (t.WorkerType != 1 || talked.Contains(t.WorkerId) || !TalksTo(kindOf(t.ActorSlot))) continue;
                float dx = t.PosX - me.x, dz = t.PosZ - me.z;
                float d2 = dx * dx + dz * dz;
                bool failed = failedFrom.ContainsKey(t.WorkerId);
                bool byFailure = FailedNear(failedFrom, t.WorkerId, me);
                if (byFailure && d2 < nearD2) { nearD2 = d2; nearest = i; }
                if (!search.Clear(i))
                {
                    // not clear: a character talked to before may lead to a clear path, and it is tried once all the same
                    unclear.Add(i);
                    if (byFailure) continue;
                    if (failed) { if (d2 > farD2) { farD2 = d2; far = i; } }
                    else if (d2 > anyD2) { anyD2 = d2; any = i; }
                    continue;
                }
                // clear, but the leader stands where its last walk ended: that one would end the same way
                if (byFailure) continue;
                if (failed) { if (d2 > retryD2) { retryD2 = d2; retry = i; } }
                else if (d2 > clearD2) { clearD2 = d2; clear = i; }
            }
            if (retry >= 0) return retry;
            if (clear >= 0) return clear;
            stone = NextStone(count, target, kindOf, talked, failedFrom, me, search.Clear, stonesTried, search.Leads, search.Standing, unclear);
            if (stone >= 0) { PickWhy = "leads"; return stone; }
            if (any >= 0) return any;
            if (far >= 0) return far;
            if (nearest >= 0)
            {
                stone = EscapeStone(count, target, kindOf, talked, failedFrom, me, search.Clear, stonesTried, search.Standing);
                if (stone >= 0) { PickWhy = "away"; return stone; }
            }
            return nearest;
        }

        /// <summary>The character talked to before that <see cref="NextTalkTarget"/> walks to again: it has a clear path
        /// from the leader (<paramref name="me"/>) and, from where the walker stands the leader beside it
        /// (<paramref name="standingAt"/>), a clear path to one of the un-talked whose own path is not clear
        /// (<paramref name="unclear"/>) and no place the walk to that one failed before (<paramref name="failedFrom"/>).
        /// Of those that lead to the farthest un-talked the nearest is taken; -1 when there is none (<paramref name="stoneLeads"/>
        /// says which leads where, <paramref name="stonesTried"/> which were gone to already).</summary>
        private static int NextStone(int count, Func<int, Interop.TalkTargetInfo> target, Func<int, int> kindOf,
            HashSet<int> talked, IReadOnlyDictionary<int, Vector3> failedFrom, Vector3 me, Func<int, bool> pathClear,
            HashSet<int> stonesTried, Func<int, int, bool> stoneLeads, Func<int, Vector3> standingAt, List<int> unclear)
        {
            int stone = -1;
            float ledD2 = -1f, stoneD2 = 0f;
            foreach (int j in unclear)
            {
                var u = target(j);
                float ux = u.PosX - me.x, uz = u.PosZ - me.z, uD2 = ux * ux + uz * uz;
                if (uD2 < ledD2) continue;
                for (int i = 0; i < count; i++)
                {
                    var s = target(i);
                    if (s.WorkerType != 1 || !talked.Contains(s.WorkerId) || stonesTried.Contains(s.WorkerId) || !TalksTo(kindOf(s.ActorSlot))) continue;
                    // its own path first: that search is one a character, the leading one a pair (lane B244)
                    if (!pathClear(i) || !stoneLeads(i, j)) continue;
                    // where the leader is to stand: not by the place the walk to that character ended
                    if (FailedNear(failedFrom, u.WorkerId, standingAt(i))) continue;
                    float sx = s.PosX - me.x, sz = s.PosZ - me.z, sD2 = sx * sx + sz * sz;
                    if (uD2 > ledD2 || sD2 < stoneD2) { stone = i; ledD2 = uD2; stoneD2 = sD2; }
                }
            }
            return stone;
        }

        /// <summary>talk-all (lane B240): the character talked to before that <see cref="NextTalkTarget"/> walks to again
        /// when every un-talked character is one whose walk ended where the leader (<paramref name="me"/>) stands: the
        /// nearest with a clear path (<paramref name="pathClear"/>) that was not gone to since the last talk
        /// (<paramref name="stonesTried"/>) and that stands the leader (<paramref name="standingAt"/>) further than
        /// <see cref="RetryFromElsewhere"/> from every such place (<paramref name="failedFrom"/>). -1 when there is none.
        /// </summary>
        private static int EscapeStone(int count, Func<int, Interop.TalkTargetInfo> target, Func<int, int> kindOf,
            HashSet<int> talked, IReadOnlyDictionary<int, Vector3> failedFrom, Vector3 me, Func<int, bool> pathClear,
            HashSet<int> stonesTried, Func<int, Vector3> standingAt)
        {
            int stone = -1;
            float d2Min = float.MaxValue;
            for (int i = 0; i < count; i++)
            {
                var s = target(i);
                if (s.WorkerType != 1 || !talked.Contains(s.WorkerId) || stonesTried.Contains(s.WorkerId) || !TalksTo(kindOf(s.ActorSlot))) continue;
                if (!pathClear(i)) continue;
                Vector3 at = standingAt(i);
                bool away = true;
                foreach (var failure in failedFrom)
                    if (!talked.Contains(failure.Key) && FailedNear(failedFrom, failure.Key, at)) { away = false; break; }
                if (!away) continue;
                float dx = s.PosX - me.x, dz = s.PosZ - me.z, d2 = dx * dx + dz * dz;
                if (d2 < d2Min) { d2Min = d2; stone = i; }
            }
            return stone;
        }

        /// <summary>Whether the leader at <paramref name="me"/> is within <see cref="RetryFromElsewhere"/> of the place
        /// where the walk to the character ended.</summary>
        private static bool FailedNear(IReadOnlyDictionary<int, Vector3> failedFrom, int workerId, Vector3 me)
        {
            if (!failedFrom.TryGetValue(workerId, out Vector3 failed)) return false;
            float dx = failed.x - me.x, dz = failed.z - me.z;
            return dx * dx + dz * dz <= RetryFromElsewhere * RetryFromElsewhere;
        }

        /// <summary>Where the path's first corners are, for the walk's log line (the last six at most).</summary>
        private static string Corners(ClickToMoveController ctrl)
        {
            if (!ctrl.HasNav) return "no walk mesh";
            if (!ctrl.IsWalking) return "no path";
            var text = new StringBuilder($"{ctrl.WaypointCount} corners");
            for (int c = 0; c < ctrl.WaypointCount && c < 6; c++) text.Append($" ({ctrl.Waypoint(c).x:F0}, {ctrl.Waypoint(c).z:F0})");
            return text.ToString();
        }

        private static readonly List<Vector3> TalkPath = new();
        /// <summary>the walker's path to a character talked to before, while the place it ends is found.</summary>
        private static readonly List<Vector3> StonePath = new();

        /// <summary>Whether the walker's path from <paramref name="me"/> to the talk target <paramref name="target"/> has
        /// no corner a standing character other than the target stands within the walker's avoid radius of. The game keeps
        /// the leader out of a circle about a standing character (8.5 units about Auron in the Great Hall, lane B240's
        /// trace: a corner nearer to him than that is never reached, the walker steers at it round and round, and since
        /// the leader keeps moving its stuck rule never fires). The walker's own obstacle rule does not see such a
        /// character: he is further off than the corner. <paramref name="by"/> names the first one found. No walk mesh is
        /// clear; no path is not.</summary>
        private static bool PathClear(GameHost host, ClickToMoveController ctrl, Interop.TalkTargetInfo target, Vector3 me, out string by)
        {
            by = "";
            // within the character's talk range already: the walker only turns to it and confirms, no path is walked
            if (InTalkRange(target, me)) return true;
            var nav = ctrl.Nav;
            if (nav == null) return true;
            TalkPath.Clear();
            if (!nav.FindPath(me, ClickToMoveMath.ApproachPointForTalk(target, me, nav), TalkPath, -1, -1)) { by = "no path"; return false; }
            var actors = host.View.Actors();
            foreach (var corner in TalkPath)
            {
                for (int i = 0; i < actors.Count; i++)
                {
                    var f = actors[i];
                    if (!f.Shown || f.Actor.Player || f.Actor.Parent >= 0 || f.Actor.Slot == target.ActorSlot) continue;
                    Vector3 ap = f.Root.Origin;
                    if (Mathf.Abs(ap.y - me.y) > 16f) continue;
                    float dx = ap.x - corner.x, dz = ap.z - corner.z;
                    if (dx * dx + dz * dz >= ClickToMoveMath.AvoidRadius * ClickToMoveMath.AvoidRadius) continue;
                    by = $"{f.Actor.Model}/a{f.Actor.Slot} stands at ({ap.x:F0}, {ap.z:F0}) by the corner ({corner.x:F0}, {corner.z:F0})";
                    return false;
                }
            }
            return true;
        }

        /// <summary>Whether the leader at <paramref name="me"/> is within the talk range of <paramref name="target"/> (the
        /// game's own check): the walker then only turns to the character and confirms.</summary>
        internal static bool InTalkRange(in Interop.TalkTargetInfo target, Vector3 me) =>
            ClickToMoveMath.EvaluateTalkReach(target, me, out _, out _);

        /// <summary>Where the walker ends a walk started from <paramref name="me"/> to the character
        /// <paramref name="stone"/> (<see cref="StandingAlong"/> over the walker's path to it): the leader's place now
        /// when there is no walk mesh, no path, or the character is in talk range already.</summary>
        private static Vector3 StandingAt(GameHost host, ClickToMoveController ctrl, Interop.TalkTargetInfo stone, Vector3 me)
        {
            var nav = ctrl.Nav;
            if (nav == null) return me;
            StonePath.Clear();
            return nav.FindPath(me, ClickToMoveMath.ApproachPointForTalk(stone, me, nav), StonePath, -1, -1)
                ? StandingAlong(stone, me, StonePath) : me;
        }

        /// <summary>Where the walker ends a walk to <paramref name="stone"/> started from <paramref name="me"/> along the
        /// walker's path (<paramref name="path"/>: its corners): the first point of it in the character's talk range, a
        /// quarter of a unit at a time, for the walker stops there and only turns; the path's end when none is. The
        /// leader's place now when already in range. The point the walker is given, 55 per cent of the reach, is never
        /// reached (lane B240: in the Great Hall a walk to c006 was said to lead to c005 when the leader, standing 11
        /// units from him, had no clear path there).</summary>
        internal static Vector3 StandingAlong(in Interop.TalkTargetInfo stone, Vector3 me, IReadOnlyList<Vector3> path)
        {
            if (InTalkRange(stone, me)) return me;
            Vector3 from = me;
            for (int c = 0; c < path.Count; c++)
            {
                Vector3 corner = path[c];
                Vector3 step = corner - from;
                int steps = Mathf.Max(1, Mathf.CeilToInt(new Vector2(step.x, step.z).magnitude * 4f));
                for (int k = 1; k <= steps; k++)
                {
                    Vector3 p = from + step * (k / (float)steps);
                    if (InTalkRange(stone, p)) return p;
                }
                from = corner;
            }
            return from;
        }

        /// <summary>Whether the walker's path from beside <paramref name="stone"/> (walked to from <paramref name="me"/>) to
        /// the un-talked <paramref name="target"/> is clear (<see cref="PathClear"/>).</summary>
        private static bool StoneLeads(GameHost host, ClickToMoveController ctrl, Interop.TalkTargetInfo stone,
            Interop.TalkTargetInfo target, Vector3 me) =>
            ctrl.Nav != null && PathClear(host, ctrl, target, StandingAt(host, ctrl, stone, me), out _);

        /// <summary>The log's name of a talk worker: its model and worker id (w2 alone when the room no longer offers it).</summary>
        private static string TagOf(GameHost host, ClickToMoveController? ctrl, int workerId)
        {
            if (ctrl != null)
                for (int i = 0; i < ctrl.TalkTargetCount; i++)
                {
                    var t = ctrl.GetTalkTarget(i);
                    if (t.WorkerId != workerId) continue;
                    string model = ModelOf(host, t.ActorSlot);
                    return model != "?" ? $"{model}/w{workerId}" : $"w{workerId}";
                }
            return $"w{workerId}";
        }

        /// <summary>talk-all (lane B240): the people whose last walk did not arrive and whom nobody talked to since, for the
        /// log; "" when there is none.</summary>
        private string NeverReached(GameHost host, ClickToMoveController? ctrl)
        {
            string never = "";
            foreach (var failure in _talkFailedFrom)
                if (!_talked.Contains(failure.Key))
                    never += $"{(never.Length > 0 ? "; " : "")}{TagOf(host, ctrl, failure.Key)} (its last walk ended at ({failure.Value.x:F0}, {failure.Value.z:F0}))";
            return never;
        }

        /// <summary>talk-all: how many of the room's people among its talk targets (<see cref="TalksTo"/>) are not talked
        /// to (<see cref="TalkGivesUp"/>).</summary>
        private int UnTalked(GameHost host, ClickToMoveController ctrl)
        {
            int unTalked = 0;
            for (int i = 0; i < ctrl.TalkTargetCount; i++)
            {
                var t = ctrl.GetTalkTarget(i);
                if (t.WorkerType == 1 && !_talked.Contains(t.WorkerId) && TalksTo(KindOf(host, t.ActorSlot))) unTalked++;
            }
            return unTalked;
        }

        /// <summary>Why a walk that did not arrive ended as it did, for the log (<paramref name="walkerRan"/>: the walker
        /// walked, or turned the leader to the character after a stick walk).</summary>
        private static string NotArrived(bool walkerRan, bool stillWalking, ClickToMoveController ctrl, string stickEnd) =>
            !walkerRan ? "no path for the walker; the stick walk " + stickEnd
            : stillWalking ? "the walker was still on its way when the walk ran out of its 15 s"
            : ctrl.LastStopReason == WalkCancelReason.Stuck ? "the walker gave up, stuck"
            : ctrl.LastStopReason == WalkCancelReason.TalkRefused ? "the walker reached it, but the game's talk check would pick another character from there"
            : "the walker stopped: " + ctrl.LastStopReason;

        private static int KindOf(GameHost host, int slot)
        {
            foreach (var f in host.View.Actors()) if (f.Actor.Slot == slot) return f.Actor.Kind;
            return -1;
        }

        /// <summary>The event frame of the game's snapshot, for the walk's log lines.</summary>
        private static int Frame(GameHost host) => (int)(host.View.Current?.World.EventFrame ?? 0);

        private static string ModelOf(GameHost host, int slot)
        {
            foreach (var f in host.View.Actors()) if (f.Actor.Slot == slot) return f.Actor.Model;
            return "?";
        }

        /// <summary>Lane B237: walks to the room's un-talked people in turn via ClickToMove's talk-target walker (which
        /// routes over the walk mesh, faces the character and confirms once), with the game's stick when the walk mesh
        /// gives no path. <see cref="NextTalkTarget"/> says who is next (farthest first over clear paths, a character
        /// talked to before when that brings the leader to a place an un-talked one has a clear path from, lane B240) and
        /// <see cref="NoTarget"/> rules the moments nobody is offered. A talk counts only when the walk arrived (lane
        /// B240, <see cref="TalkCounts"/>): the Confirm at the stand is given only then, a walk that ended anywhere else
        /// leaves the character un-talked and is logged, and a walk the game cuts short is no talk either (lane B239).
        /// Between two walks the run taps only while the game has the control. A run of failed walks with no talk between
        /// them gives the room up (<see cref="TalkGivesUp"/>). Who was talked to stays so across a round in the same room
        /// (<see cref="NewRound"/>; lane B244), the pick's path searches are made once a leader place (<see cref="PathsFrom"/>),
        /// and a stick walk that does not arrive is a failed walk whatever its time (<see cref="TalkFailed"/>).</summary>
        private IEnumerator TalkAllNext(GameHost host, double deadline)
        {
            var modes = CameraModes.Instance;
            if (modes != null && CameraModes.Asked == CameraMode.Free)
            {
                modes.Ask(CameraMode.Game);
                double until = Time.realtimeSinceStartupAsDouble + 1.5;
                while (modes.Drawn != CameraMode.Game && Time.realtimeSinceStartupAsDouble < until) yield return null;
            }
            string level = host.View.Current?.World.Level ?? "";
            // another room: its workers are numbered from 1 again, so the people walked to in the one before count for nothing
            if (level != _talkLevel)
            {
                if (_talkLevel.Length > 0 && _talkedEver) Log($"ffx camera-cutscene: talk-all: the room changed from {_talkLevel} to {level}: starting over");
                _talkLevel = level;
                _talked.Clear();
                _talkSaid.Clear();
                _talkFailedFrom.Clear();
                _stonesTried.Clear();
                _talkFailedInARow = 0;
                _talkGivenUp = false;
                _talkGivenUpIn = "";
                _talkRound = 1;
                _talkedInRound = 0;
                _talkedEver = false;
                _talkPaths = null;
            }
            while (HasControl(host) && Media.MovieView.Instance is not { IsActive: true } && Time.realtimeSinceStartupAsDouble < deadline)
            {
                // gave this room up (TalkGivesUp): no walk is started in it again while the game is in the event part it
                // was given up in. Another part of the event in the same room may stand the people elsewhere: start over
                if (_talkGivenUp)
                {
                    string place = TalkPlace(host, level);
                    if (GivenUpStands(_talkGivenUpIn, place)) yield break;
                    Log($"ffx camera-cutscene: talk-all: the game came from {_talkGivenUpIn} to {place} after the room was given up: starting over");
                    _talkGivenUp = false;
                    _talkFailedInARow = 0;
                    _talkRound = 1;
                    _talked.Clear();
                    _talkedInRound = 0;
                    _talkFailedFrom.Clear();
                    _stonesTried.Clear();
                }
                var ctrl = ClickToMoveController.Instance;
                if (ctrl != null) ctrl.WarmUpNow();
                Vector3 me = Leader(host);
                // the room's things are talk targets too: said once, then left alone
                if (ctrl != null)
                    for (int i = 0; i < ctrl.TalkTargetCount; i++)
                    {
                        var thing = ctrl.GetTalkTarget(i);
                        if (thing.WorkerType != 1 || _talked.Contains(thing.WorkerId) || TalksTo(KindOf(host, thing.ActorSlot))) continue;
                        if (_talkSaid.Add(thing.WorkerId))
                            Log($"ffx camera-cutscene: talk-all: not walking to w{thing.WorkerId} ({ModelOf(host, thing.ActorSlot)}, kind {KindOf(host, thing.ActorSlot)}): an object, not a character; its Confirm opens a menu");
                    }
                TalkPaths? paths = ctrl != null ? PathsFrom(host, ctrl, me, level) : null;
                int searched = paths?.Searches ?? 0;
                int pick = paths != null
                    ? NextTalkTarget(ctrl!.TalkTargetCount, ctrl.GetTalkTarget, slot => KindOf(host, slot), _talked, _talkFailedFrom, me, _stonesTried, paths)
                    : -1;
                searched = (paths?.Searches ?? 0) - searched;
                if (pick < 0)
                {
                    // no un-talked character is offered: one whose walk failed is taken again all the same, so that is
                    // never why nobody is picked
                    if (_talkRound > 2) yield break;
                    switch (NoTarget(_talkedInRound > 0, _talkRound, _talkedEver, ControlForGood(host)))
                    {
                        case TalkStep.NextRound:
                            // who was talked to stays so (NewRound, lane B244): a control gap between two parts of the
                            // event is no new pass over the room's people
                            _talkRound = NewRound(_talkRound, ref _talkedInRound, _talked);
                            _stonesTried.Clear();
                            _talkFailedInARow = 0;
                            Log($"ffx camera-cutscene: talk-all round {_talkRound} (talked to before, and still: {_talked.Count})");
                            continue;
                        case TalkStep.Finished:
                            string never = NeverReached(host, ctrl);
                            Log(_talkedEver
                                ? $"ffx camera-cutscene: talk-all: done in {level} after round {_talkRound}{(never.Length > 0 ? "; never reached: " + never : "")}"
                                : $"ffx camera-cutscene: talk-all: nobody to talk to in {level}");
                            _talkRound = 3;
                            yield break;
                        default:
                            yield break;
                    }
                }
                var chosen = ctrl!.GetTalkTarget(pick);
                if (_talkRound > 2)
                {
                    // done, and the room offers somebody new (a run that goes on until a movie): one pass over the rest.
                    // Those talked to before stay so (lane B244): only who is new is walked to
                    _talkRound = 2;
                    _talkedInRound = 0;
                    _stonesTried.Clear();
                    _talkFailedInARow = 0;
                }
                // a character talked to before is walked to again only to bring the leader to a place an un-talked one has a
                // clear path from, or away from where a walk failed (NextTalkTarget); it stays talked to, come what may
                bool again = _talked.Contains(chosen.WorkerId);
                bool talkedEverBefore = _talkedEver;
                _talked.Add(chosen.WorkerId);
                _talkedInRound++;
                _talkedEver = true;
                _controlSteady = -1;
                string tag = TagOf(host, ctrl, chosen.WorkerId);
                if (again)
                {
                    _stonesTried.Add(chosen.WorkerId);
                    string whyAgain = PickWhy == "away"
                        ? "the leader stands where the walk to somebody un-talked ended, and from beside it that walk starts from further off"
                        : "nobody un-talked has a clear path from here, and one of them has one from beside it";
                    Log($"ffx camera-cutscene: talk-all: walking to {tag} again, talked to before: {whyAgain}");
                }
                // the stick walk gives itself up after ExitWait seconds: the stall watch must outlast it
                Stage($"talk-all {tag}", ExitWait + 20, $"walking to {tag}");
                double walkStart = Time.realtimeSinceStartupAsDouble;
                int confirms0 = ctrl.ConfirmsSent;
                bool started = ctrl.StartWalkToTalkTarget(chosen);
                string stickEnd = "none";
                Log($"ffx camera-cutscene: talk-all round {_talkRound}: walking to {tag} (slot {chosen.ActorSlot}) at ({chosen.PosX:F0}, {chosen.PosZ:F0}) from ({me.x:F0}, {me.z:F0}), event frame {Frame(host)}: StartWalkToTalkTarget {started}, stop {ctrl.LastStopReason}, confirms {confirms0}, {(!started ? (ctrl.HasNav ? "no path" : "no walk mesh") : Corners(ctrl))}, stick walk {(started ? "none" : "next")}, path searches {searched} ({paths?.Searches} at this place), kept corners {ctrl.KeptCorners}");
                if (!PathClear(host, ctrl, chosen, me, out string by))
                    Log($"ffx camera-cutscene: talk-all {tag}: the path from here is not clear ({by}); walked to anyway: nobody is offered over a clear path");
                bool cutShort = false, confirmed = false, stickInRange = false, stillWalking = false, walkerTurns = false;
                if (started)
                {
                    while (HasControl(host) && Media.MovieView.Instance is not { IsActive: true } && ctrl.IsWalking
                        && Time.realtimeSinceStartupAsDouble - walkStart < 15)
                    {
                        yield return null;
                        TrackMovie();
                    }
                    stillWalking = ctrl.IsWalking;
                    // the game took the control while the walk was still on its way (lane B239): the walker had not
                    // reached the character and confirmed nothing, so no talk of ours began
                    cutShort = !HasControl(host) && stillWalking;
                    if (cutShort && !again)
                        TalkCutShort(false, true, chosen.WorkerId, _talked, ref _talkedInRound, talkedEverBefore, ref _talkedEver);
                    if (stillWalking) ctrl.StopWalk(WalkCancelReason.Stuck);
                }
                else
                {
                    yield return StickWalk(host, new Vector3(chosen.PosX, me.y, chosen.PosZ), level);
                    stickEnd = _stickEnd;
                    // the stick walk may have brought the leader into the character's talk range: the walker turns the
                    // leader to it and confirms, as after a walk of its own
                    // Where the walker cannot run (no walk mesh), the stick's arrival is the walk's arrival: the stand's
                    // Confirm is given as before lane B240 (StickArrived)
                    stickInRange = HasControl(host) && Media.MovieView.Instance is not { IsActive: true }
                        && ClickToMoveMath.EvaluateTalkReach(chosen, Leader(host), out _, out _);
                    walkerTurns = stickInRange && ctrl.StartWalkToTalkTarget(chosen);
                    if (walkerTurns)
                    {
                        double turnUntil = Time.realtimeSinceStartupAsDouble + 5;
                        while (HasControl(host) && Media.MovieView.Instance is not { IsActive: true } && ctrl.IsWalking
                            && Time.realtimeSinceStartupAsDouble < turnUntil)
                        {
                            yield return null;
                            TrackMovie();
                        }
                        if (ctrl.IsWalking) ctrl.StopWalk(WalkCancelReason.Stuck);
                    }
                }
                // the walker walked, or turned the leader to the character after a stick walk
                bool walkerRan = started || walkerTurns;
                confirmed = ctrl.ConfirmsSent > confirms0;
                Vector3 endAt = Leader(host);
                float endDx = chosen.PosX - endAt.x, endDz = chosen.PosZ - endAt.z;
                double ran = Time.realtimeSinceStartupAsDouble - walkStart;
                Log($"ffx camera-cutscene: talk-all {tag}: the walk ended {ran:F1} s at ({endAt.x:F1}, {endAt.z:F1}), event frame {Frame(host)}: StartWalkToTalkTarget {started}, stop {ctrl.LastStopReason}, confirms {ctrl.ConfirmsSent} (before {confirms0}), {(confirmed ? "the walker confirmed" : "the walker confirmed nothing")}{(stickInRange ? $", and the stick walk brought the leader into the talk range{(walkerTurns ? " (the walker turned him from there)" : " (the walker cannot run: no walk mesh)")}" : "")}, stick walk {stickEnd}, {(endAt - me).magnitude:F0} units from the start, {Mathf.Sqrt(endDx * endDx + endDz * endDz):F0} from the target (reach {chosen.Reach:F0}), {(HasControl(host) ? "the control" : "the game has the control")}, messages {host.View.Current?.Messages.Count ?? 0}");
                if (cutShort)
                {
                    // TalkCutShort took the character out of this round's talked: the next moment of the control
                    // walks to it again. A character walked to again as a way to another may be gone to again too:
                    // the game, not the walk, ended this one
                    if (again) _stonesTried.Remove(chosen.WorkerId);
                    Log($"ffx camera-cutscene: talk-all {tag}: the game took the control at {At()} before the walk arrived: not a talk, walked to again");
                    yield break;
                }
                if (!TalkCounts(confirmed, StickArrived(stickInRange, walkerTurns)))
                {
                    // no talk (lane B240): the character is not counted, and nothing is tapped at the stand. A walk that
                    // went on for a while could not reach the character from where it began: it is walked to again over a
                    // clear path, from further than RetryFromElsewhere from where this one ended.
                    bool tried = TalkFailed(ran, walkerRan, ctrl.LastStopReason);
                    string left;
                    if (again)
                    {
                        // it stays talked to; gone to again as a way to another only when the game cut this walk short
                        // at once, and never more between two talks
                        if (!tried) _stonesTried.Remove(chosen.WorkerId);
                        left = "talked to before, and it stays so";
                    }
                    else
                    {
                        Untalk(chosen.WorkerId, _talked, ref _talkedInRound, talkedEverBefore, ref _talkedEver);
                        if (tried) _talkFailedFrom[chosen.WorkerId] = endAt;
                        left = "the character is left un-talked" + (tried
                            ? $" and walked to again over a clear path from further than {RetryFromElsewhere:F0} units from ({endAt.x:F0}, {endAt.z:F0})"
                            : "");
                    }
                    Log($"ffx camera-cutscene: talk-all {tag}: no talk: {NotArrived(walkerRan, stillWalking, ctrl, stickEnd)}; {left}");
                    if (!HasControl(host) || Media.MovieView.Instance is not { IsActive: true })
                    {
                        // the game's own scene began, with nothing of ours on its way
                        var s = host.View.Current;
                        Log($"ffx camera-cutscene: talk-all: the game took the control at {At()} (event {s?.World.Event} frame {s?.World.EventFrame}, story {s?.World.Story}, movie {Media.MovieView.Instance?.IsActive == true})");
                        yield break;
                    }
                    if (!tried) yield break;
                    // a run of failed walks with no talk between them gives the room up (TalkGivesUp): from here each
                    // walk would end as the last did
                    if (TalkGivesUp(++_talkFailedInARow, UnTalked(host, ctrl)))
                    {
                        string unreached = NeverReached(host, ctrl);
                        _talkGivenUp = true;
                        _talkGivenUpIn = TalkPlace(host, level);
                        _talkRound = 3;
                        Log($"ffx camera-cutscene: talk-all: {_talkFailedInARow} walks in a row did not arrive in {level} ({UnTalked(host, ctrl)} not talked to): giving up{(unreached.Length > 0 ? "; never reached: " + unreached : "")}");
                        yield break;
                    }
                    continue;
                }
                // arrived: the stand's taps go on while the game has the control. A talk with somebody new ends the pass
                // over the characters walked to again as a way to another
                if (!again) _stonesTried.Clear();
                _talkFailedInARow = 0;
                double standUntil = Time.realtimeSinceStartupAsDouble + 2.0;
                while (HasControl(host) && Media.MovieView.Instance is not { IsActive: true } && Time.realtimeSinceStartupAsDouble < standUntil)
                {
                    Tap(host);
                    TrackMovie();
                    yield return null;
                }
                if (!HasControl(host) || Media.MovieView.Instance is not { IsActive: true })
                {
                    var s = host.View.Current;
                    Log($"ffx camera-cutscene: talk-all {tag} started scene (event {s?.World.Event} frame {s?.World.EventFrame}, story {s?.World.Story}, movie {Media.MovieView.Instance?.IsActive == true})");
                    yield break;
                }
                Log($"ffx camera-cutscene: talk-all {tag} ended still in control at {At()} (stop={ctrl.LastStopReason})");
            }
        }

        /// <summary>Walks into the scene: up, right, down and left in turn, each for <c>--camera-cutscene-walk</c>
        /// milliseconds with Confirm tapped, until the game takes the control.</summary>
        private IEnumerator Walk(GameHost host)
        {
            var game = host.Game!;
            _walks++;
            int steps = _route.Count > 0 ? _route.Count : Directions.Length;
            float routeSeconds = 0;
            foreach (var step in _route) routeSeconds += step.Seconds;
            Stage("walking", (_route.Count > 0 ? routeSeconds : Directions.Length * _walkMs / 1000f) + 10, "the walk into the scene");
            double began = Time.realtimeSinceStartupAsDouble;
            for (int d = 0; d < steps; d++)
            {
                int code = _route.Count > 0 ? _route[d].Code : Directions[d];
                string name = _route.Count > 0 ? _route[d].Name : DirectionNames[d];
                float seconds = _route.Count > 0 ? _route[d].Seconds : _walkMs / 1000;
                game.ScanInput(code, true);
                double until = Time.realtimeSinceStartupAsDouble + seconds;
                bool took = false;
                while (Time.realtimeSinceStartupAsDouble < until)
                {
                    if (!HasControl(host)) { took = true; break; }
                    Tap(host);
                    yield return null;
                }
                game.ScanInput(code, false);
                if (!took)
                {
                    if (_route.Count > 0)
                        Log($"ffx camera-cutscene: walk {_walks} step {d + 1}/{steps}: {name} {seconds:0.#} s, at {At()}, {(HasControl(host) ? "the control" : "no control")}");
                    continue;
                }
                yield return Wait(.5);
                var s = host.View.Current;
                Log($"ffx camera-cutscene: walk {_walks}: {Time.realtimeSinceStartupAsDouble - began:F1} s, {name} took the game the control (event {s?.World.Event} frame {s?.World.EventFrame}, drawn {CameraModes.Instance?.Drawn}, asked {CameraModes.Asked}, at {At()})");
                yield break;
            }
            var last = host.View.Current;
            Log($"ffx camera-cutscene: walk {_walks}: {Time.realtimeSinceStartupAsDouble - began:F1} s, {(_route.Count > 0 ? "the route" : "four directions")}, still in control (event {last?.World.Event} frame {last?.World.EventFrame}, at {At()})");
        }

        /// <summary>Turns the first own camera asked in place, <c>--camera-cutscene-look</c> degrees a step, with a
        /// counted window at each direction (First person that turns the leader turns him to face it).</summary>
        private IEnumerator LookAround(GameHost host)
        {
            var modes = CameraModes.Instance!;
            var own = CameraMode.Game;
            foreach (var mode in _modes) if (mode != CameraMode.Game) { own = mode; break; }
            int steps = Mathf.Max(1, Mathf.RoundToInt(360f / _lookStep));
            Stage("looking around", steps * (_window + 5) + 10, "the look around");
            if (CameraModes.Asked != own) modes.Ask(own);
            double until = Time.realtimeSinceStartupAsDouble + 2.5;
            while (modes.Drawn != own && Time.realtimeSinceStartupAsDouble < until) yield return null;
            float first = modes.OrbitYaw;
            for (int k = 0; k < steps; k++)
            {
                float yaw = first + k * _lookStep;
                modes.OrbitYaw = yaw;
                yield return Wait(1.0);
                NoteWhere(host);
                Log($"ffx camera-cutscene: look {k + 1}/{steps}: {own} turned to yaw {Mathf.Repeat(yaw, 360f):F0} (from {Mathf.Repeat(first, 360f):F0}), drawn {modes.Drawn}, at {At()}");
                yield return Measure(host, modes.Drawn, _window, true);
                if (!HasControl(host)) yield break;
            }
        }

        /// <summary>What a walk to an exit ended in.</summary>
        private enum WalkEnd { Open, Scene, Room }

        private string _stickEnd = "";

        /// <summary>The scene began, the room changed, or neither: the log's words for it are <paramref name="end"/>.</summary>
        private WalkEnd EndOf(GameHost host, string level, out string end)
        {
            var s = host.View.Current;
            if (s != null && s.World.Level != level)
            {
                end = $"the room changed to {s.World.Level} (map {s.World.Map:x}, story {s.World.Story}, event {s.World.Event} frame {s.World.EventFrame})";
                return WalkEnd.Room;
            }
            if (!HasControl(host))
            {
                end = $"the game took the control (event {s?.World.Event} frame {s?.World.EventFrame})";
                return WalkEnd.Scene;
            }
            end = "";
            return WalkEnd.Open;
        }

        /// <summary>What the walk mesh lets the leader reach: the open triangles joined to the one under
        /// <paramref name="from"/> (click to move's rules), and whether the exit's triangle is among them: a door the
        /// story closed is an island. The mesh's kinds are listed with their counts.</summary>
        private static string Reach(ClickToMoveController ctrl, Vector3 from, int exitTriangle)
        {
            if (ctrl.Nav is not { } nav) return "no walk mesh";
            var mesh = nav.Mesh;
            int n = nav.TriangleCount;
            int start = nav.FindTriangle(from);
            if (start < 0) return "the leader stands on no triangle of the walk mesh";
            var seen = new bool[n];
            var queue = new Queue<int>();
            seen[start] = true;
            queue.Enqueue(start);
            int joined = 0;
            while (queue.Count > 0)
            {
                int t = queue.Dequeue();
                joined++;
                for (int k = 0; k < 3; k++)
                {
                    int nb = mesh.Triangles[t * 7 + 3 + k];
                    if ((uint)nb >= (uint)n || seen[nb] || nav.IsBlocked(nb)) continue;
                    seen[nb] = true;
                    queue.Enqueue(nb);
                }
            }
            int open = 0;
            var kinds = new SortedDictionary<int, int>();
            for (int t = 0; t < n; t++)
            {
                if (!nav.IsBlocked(t)) open++;
                int kind = mesh.Kind(t);
                kinds[kind] = kinds.TryGetValue(kind, out int count) ? count + 1 : 1;
            }
            var text = new StringBuilder();
            foreach (var pair in kinds)
                text.Append(text.Length > 0 ? "/" : "").Append(pair.Key.ToString("x")).Append(':').Append(pair.Value);
            string exit = exitTriangle < 0 ? "no open triangle near it"
                : exitTriangle < n && seen[exitTriangle] ? "joined to the leader's" : "an island";
            return $"{joined} of {open} open triangles (the mesh has {n}; kinds {text}) are joined to the leader's triangle {start}; the exit's triangle {exitTriangle}: {exit}";
        }

        /// <summary>Walks to each of the room's exits (click to move's path over the walk mesh, or straight at it with the
        /// game's stick when the mesh gives no path), until the game takes the control or the room changes. Through a door
        /// it goes on to the way back (the exit that leads to the room it came from), so the scene at either door is
        /// the one the windows time.</summary>
        private IEnumerator Exits(GameHost host)
        {
            _walks++;
            var modes = CameraModes.Instance!;
            var ctrl = ClickToMoveController.Instance;
            if (ctrl == null || host.Game is not { } game || host.View.Current is not { } start)
            {
                Log("ffx camera-cutscene: exits: no click to move, no game or no snapshot");
                yield break;
            }
            string first = start.World.Level;
            int cameFrom = -1;
            for (int hop = 0; hop < 4; hop++)
            {
                var s = host.View.Current!;
                string level = s.World.Level;
                int map = s.World.Map;
                var data = RoomMap.MapData.Parse(game.ClassicMapGameData(level), map);
                var exits = data?.Exits ?? Array.Empty<RoomMap.MapExit>();
                Log($"ffx camera-cutscene: exits in {level} (map {map:x}, story {s.World.Story}, event {s.World.Event}): {exits.Length}, entrances {data?.Entrances.Length ?? 0}, from {At()}");
                var order = new List<int>();
                for (int i = 0; i < exits.Length; i++)
                {
                    var e = exits[i];
                    // the first room: the exits asked for (every one unless a list names some); a room walked into: the way back
                    bool asked = level == first ? _exits!.Count == 0 || _exits.Contains(i) : cameFrom >= 0 && Array.IndexOf(e.Maps, cameFrom) >= 0;
                    Log($"ffx camera-cutscene: exit {i}: A ({e.A.x:F0}, {e.A.z:F0}) B ({e.B.x:F0}, {e.B.z:F0}) middle ({e.Middle.x:F0}, {e.Middle.z:F0}), maps [{string.Join(", ", e.Maps)}]{(asked ? "" : ", not asked")}");
                    if (asked) order.Add(i);
                }
                bool moved = false;
                foreach (int i in order)
                {
                    // the exit's middle, then (the game keeping the control there) on 25 units past it, away from where it began
                    Vector3 middle = exits[i].Middle;
                    Vector3 away = middle - modes.LeaderPosition;
                    away.y = 0;
                    Vector3[] goals = { middle, middle + (away.sqrMagnitude > 1 ? away.normalized * 25f : Vector3.zero) };
                    for (int g = 0; g < goals.Length; g++)
                    {
                        Stage("walking to an exit", ExitWait * 2 + 10, "the walk to the exit");
                        double began = Time.realtimeSinceStartupAsDouble;
                        Vector3 goal = goals[g];
                        bool started = ctrl.StartWalkToWorldPoint(goal);
                        string how = g == 0 ? "the middle" : "25 units past it";
                        int exitTriangle = -1;
                        if (!started && ctrl.Nav is { } nav && nav.NearestOpenPoint(goal, 80f, out var open, out int triangle))
                        {
                            started = ctrl.StartWalkToWorldPoint(open, triangle);
                            goal = open;
                            exitTriangle = triangle;
                            how += " (the open floor nearest)";
                        }
                        string end;
                        if (started)
                        {
                            while (true)
                            {
                                yield return null;
                                if (!HasControl(host) || host.View.Current is not { } now || now.World.Level != level) break;
                                if (!ctrl.IsWalking) break;
                                if (Time.realtimeSinceStartupAsDouble - began > ExitWait) { ctrl.StopWalk(WalkCancelReason.Stuck); break; }
                            }
                            end = ctrl.IsWalking ? "given up" : "the walk stopped: " + ctrl.LastStopReason;
                            yield return Wait(.5);
                        }
                        else
                        {
                            end = "no path over the walk mesh (" + Reach(ctrl, modes.LeaderPosition, exitTriangle) + ")";
                            Log($"ffx camera-cutscene: exit {i}: {Time.realtimeSinceStartupAsDouble - began:F1} s, at {At()}, drawn {modes.Drawn}: {end}; straight at it with the game's stick instead");
                            yield return StickWalk(host, goals[g], level);
                            end = "the stick walk " + _stickEnd;
                            yield return Wait(.5);
                        }
                        var ended = EndOf(host, level, out string state);
                        Log($"ffx camera-cutscene: exit {i}: {Time.realtimeSinceStartupAsDouble - began:F1} s walking to {how} ({goal.x:F0}, {goal.z:F0}), at {At()}, drawn {modes.Drawn}, asked {CameraModes.Asked}: {(ended == WalkEnd.Open ? end : state)}");
                        if (ended != WalkEnd.Open) { moved = ended == WalkEnd.Room; break; }
                    }
                    if (!HasControl(host) || host.View.Current is not { } after || after.World.Level != level) break;
                }
                if (!moved) yield break;
                cameFrom = map;
                // the room that was walked into comes up; a scene at its door keeps the control and is timed by the windows
                yield return Wait(1.0);
                double until = Time.realtimeSinceStartupAsDouble + 60;
                while (HasControl(host) && !MapSettled(host) && Time.realtimeSinceStartupAsDouble < until) yield return null;
                var into = host.View.Current;
                Log($"ffx camera-cutscene: came into {into?.World.Level} (map {into?.World.Map:x}, story {into?.World.Story}), {(HasControl(host) ? "the control" : "the game has the control")}, at {At()}");
                if (!HasControl(host)) yield break;
            }
        }

        /// <summary>Walks straight at <paramref name="goal"/> with the game's stick, in the drawn camera's frame (the way
        /// the player walks to a door); how it ended is in <see cref="_stickEnd"/>.</summary>
        private IEnumerator StickWalk(GameHost host, Vector3 goal, string level)
        {
            double began = Time.realtimeSinceStartupAsDouble, anchorAt = began;
            Vector3 anchor = Leader(host);
            _stickEnd = "given up";
            while (true)
            {
                yield return null;
                double now = Time.realtimeSinceStartupAsDouble;
                Vector3 p = Leader(host);
                float dx = goal.x - p.x, dz = goal.z - p.z, dist = Mathf.Sqrt(dx * dx + dz * dz);
                var camera = StateView3D.ClassicCamera;
                Vector2 forward = camera != null ? CameraMath.Flat(camera.transform.forward) : Vector2.zero;
                Vector2 right = camera != null ? CameraMath.Flat(camera.transform.right) : Vector2.zero;
                if (!HasControl(host) || host.View.Current is not { } here || here.World.Level != level)
                {
                    _stickEnd = "ended when the game took the control or the room changed";
                    break;
                }
                if (dist < 6f) { _stickEnd = "arrived"; break; }
                if (forward == Vector2.zero || right == Vector2.zero) { _stickEnd = "had no camera to walk by"; break; }
                GameInput.SyntheticStick = ClickToMoveMath.StickForDirection(new Vector2(dx / dist, dz / dist), dist, forward, right, false);
                if ((p - anchor).sqrMagnitude >= 16f) { anchor = p; anchorAt = now; }
                else if (now - anchorAt > 1.5) { _stickEnd = $"was stopped by the room {dist:F0} units short, at ({p.x:F0}, {p.z:F0})"; break; }
                if (now - began > ExitWait) { _stickEnd = $"was given up after {ExitWait:F0} s, at ({p.x:F0}, {p.z:F0})"; break; }
            }
            GameInput.SyntheticStick = Vector2.zero;
        }

        /// <summary>The leader's place: the own camera's followed leader while one draws, else the player's actor.</summary>
        private static Vector3 Leader(GameHost host)
        {
            var modes = CameraModes.Instance;
            if (modes != null && modes.Drawn != CameraMode.Game) return modes.LeaderPosition;
            foreach (var f in host.View.Actors())
                if (f.Actor.Player) return f.Root.Origin;
            return modes?.LeaderPosition ?? Vector3.zero;
        }

        /// <summary>The tour (<c>--camera-cutscene-tour</c>): walks to each place with the game's stick and stands there for
        /// a counted window with the Game camera and one with the first own camera asked turned to each of four sides:
        /// which places and views of a room cost.</summary>
        private IEnumerator Tour(GameHost host)
        {
            var modes = CameraModes.Instance!;
            var own = CameraMode.Game;
            foreach (var mode in _modes) if (mode != CameraMode.Game) { own = mode; break; }
            string level = host.View.Current?.World.Level ?? "";
            for (int k = 0; k < _tour.Count; k++)
            {
                var place = _tour[k];
                Stage("walking the tour", ExitWait * 2 + 10, "the walk to a place of the tour");
                double began = Time.realtimeSinceStartupAsDouble;
                var goal = new Vector3(place.x, Leader(host).y, place.y);
                yield return StickWalk(host, goal, level);
                yield return Wait(1.0);
                var ended = EndOf(host, level, out string state);
                Log($"ffx camera-cutscene: tour {k + 1}/{_tour.Count}: {Time.realtimeSinceStartupAsDouble - began:F1} s to ({place.x:F0}, {place.y:F0}), at {At()}: the stick walk {_stickEnd}{(ended == WalkEnd.Open ? "" : "; " + state)}");
                if (ended != WalkEnd.Open) yield break;
                if (CameraModes.Asked != CameraMode.Game || modes.Drawn != CameraMode.Game)
                {
                    modes.Ask(CameraMode.Game);
                    double until = Time.realtimeSinceStartupAsDouble + 2.5;
                    while (modes.Drawn != CameraMode.Game && Time.realtimeSinceStartupAsDouble < until) yield return null;
                }
                yield return Wait(1.0);
                Log($"ffx camera-cutscene: tour {k + 1}/{_tour.Count}: the Game camera at {At()}");
                yield return Measure(host, CameraMode.Game, _window, true);
                if (own == CameraMode.Game) continue;
                if (modes.Drawn != own)
                {
                    modes.Ask(own);
                    double until = Time.realtimeSinceStartupAsDouble + 2.5;
                    while (modes.Drawn != own && Time.realtimeSinceStartupAsDouble < until) yield return null;
                }
                float first = modes.OrbitYaw;
                for (int side = 0; side < 4; side++)
                {
                    float yaw = first + 90f * side;
                    modes.OrbitYaw = yaw;
                    yield return Wait(1.0);
                    NoteWhere(host);
                    Log($"ffx camera-cutscene: tour {k + 1}/{_tour.Count}: {own} turned to yaw {Mathf.Repeat(yaw, 360f):F0}, drawn {modes.Drawn}, at {At()}");
                    yield return Measure(host, modes.Drawn, _window, true);
                    if (!HasControl(host)) yield break;
                }
            }
            modes.Ask(CameraMode.Game);
        }

        /// <summary>The scene still runs: until the game has had the control once nothing ends the run (a save that starts in
        /// the field); after it, the control back for good (two and a half seconds) does.</summary>
        private bool StillInScene(GameHost host)
        {
            if (GameHost.Instance is not { View: { Current: { } s } }) return false;
            if (!s.World.PlayerControl) { _sawScene = true; _controlBack = -1; return true; }
            if (!_sawScene) return true;
            if (_controlBack < 0) _controlBack = Time.realtimeSinceStartupAsDouble;
            return Time.realtimeSinceStartupAsDouble - _controlBack < 2.5;
        }
        private double _controlBack = -1;
        private bool _sawScene;

        private static IEnumerator Wait(double seconds)
        {
            for (double t = Time.realtimeSinceStartupAsDouble; Time.realtimeSinceStartupAsDouble - t < seconds;) yield return null;
        }

        private void Tap(GameHost host)
        {
            if (!_tap) return;
            double every = _tapEvery;
            double now = Time.realtimeSinceStartupAsDouble;
            if (now - _lastTap < every) return;
            _lastTap = now;
            host.TapUpdates(Confirm, 2);
        }

        /// <summary>The bug report's hold: the game parked at its frame boundary for <paramref name="seconds"/>.</summary>
        private IEnumerator Hold(GameHost host, float seconds)
        {
            var modes = CameraModes.Instance;
            string before = $"asked {CameraModes.Asked}, drawn {modes?.Drawn} ({modes?.Suspended})";
            host.HoldPause(this, true);
            Log($"ffx camera-cutscene: hold for {seconds:0.#} s at {Time.realtimeSinceStartupAsDouble - _sceneBegan:F1} s into the scene ({before}; the bug report's hold)");
            yield return Wait(seconds);
            host.HoldPause(this, false);
            yield return Wait(.5);
            Log($"ffx camera-cutscene: released at {Time.realtimeSinceStartupAsDouble - _sceneBegan:F1} s (drawn {modes?.Drawn}, asked {CameraModes.Asked}, suspended '{modes?.Suspended}')");
        }

        /// <summary>Times <paramref name="seconds"/> of frames with <paramref name="mode"/> asked; <paramref name="count"/>
        /// adds them to the sums, each frame to the camera drawn in it.</summary>
        private IEnumerator Measure(GameHost host, CameraMode mode, float seconds, bool count)
        {
            var game = host.Game!;
            using var recMain = ProfilerRecorder.StartNew(ProfilerCategory.Internal, "Main Thread");
            using var recPresent = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Gfx.WaitForPresentOnGfxThread");
            using var recFps = ProfilerRecorder.StartNew(ProfilerCategory.Internal, "WaitForTargetFPS");
            using var recRender = ProfilerRecorder.StartNew(ProfilerCategory.Render, "CPU Render Thread Frame Time");
            using var recGpu = ProfilerRecorder.StartNew(ProfilerCategory.Render, "GPU Frame Time");
            bool counted = false;
            bool hasDraws = false, hasBatches = false, hasSetPass = false, hasTris = false;
            ProfilerRecorder recDraws = default, recBatches = default, recSetPass = default, recTris = default;
            if (_probes)
            {
                // lane B240: what a camera draws, from Unity's own counters. They are Unity's profiling statistics of a
                // frame: a development player and the Editor keep them, a release player does not, and there the recorders
                // are invalid from StartNew on (lane B244; said once a run by SayCounters)
                recDraws = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Draw Calls Count");
                recBatches = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Total Batches Count");
                recSetPass = ProfilerRecorder.StartNew(ProfilerCategory.Render, "SetPass Calls Count");
                recTris = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Triangles Count");
                // each where it exists (lane B244): the Editor keeps three of the four, a release player none
                hasDraws = recDraws.Valid; hasBatches = recBatches.Valid; hasSetPass = recSetPass.Valid; hasTris = recTris.Valid;
                counted = hasDraws || hasBatches || hasSetPass || hasTris;
                SayCounters(hasDraws, hasBatches, hasSetPass, hasTris);
            }
            var work = new List<double>(512);
            var sceneWork = new List<double>(512);
            var render = new List<double>(512);
            var gpu = new List<double>(512);
            var gap = new List<double>(512);
            var endOfFrame = new WaitForEndOfFrame();
            game.HostCost(); // the window starts here
            game.Timing();
            long updates0 = host.View.Current?.Update ?? 0;
            double ticks0 = LastTicks(game), gameTime0 = host.View.Current?.GameTime ?? 0;
            ulong bypassed0 = game.FxCullBypassed;
            int frames = 0, noControl = 0, fxDraws = 0, fxUpdate = 0, shown = 0, running = 0, rendered = 0;
            double clothMs = 0;
            int clothFrames = 0, clothSurfaces = 0, clothSlots = 0;
            double clothPoseMs = 0, clothJobMs = 0, clothWriteMs = 0, clothUploadMs = 0;
            double clothPackMs = 0, clothStepMs = 0, clothBackMs = 0, clothWaitMs = 0;
            int clothStepFrames = 0;
            double clothRunMs = 0;
            int clothRunFrames = 0, clothOffScreen = 0, clothStarts = 0, clothFar = 0, clothHeld = 0;
            // lane B242: the cloth list's parts in the frames that built it (ClothView's stamps of the frame)
            var listMs = new List<double>(512); var listRead = new List<double>(512); var listSwap = new List<double>(512); var listMatch = new List<double>(512);
            var listDecode = new List<double>(512); var listGame = new List<double>(512); var listBlock = new List<double>(512); var listUnmatched = new List<double>(512);
            int listBuilt = 0, rebuilds0 = ClothView.ListRebuilds, refreshes0 = ClothView.ListRefreshes;
            int[] why0 = (int[])ClothView.ListRebuildWhy.Clone();
            bool wasMeasuringList = ClothView.MeasureList;
            ClothView.MeasureList = true;
            long draws = 0, batches = 0, setPass = 0, tris = 0;
            double poseMs = 0;
            var drawnNames = new Dictionary<string, int>();
            var cameraNames = new Dictionary<string, int>();
            string why = "";
            double started = Time.realtimeSinceStartupAsDouble;
            if (count) BenchProbe.ClearSamples();
            FrameMarks.Begin(cameraNames);
            Coroutine? clock = _probes ? StartCoroutine(FrameMarks.Clock()) : null;
            try
            {
                while (Time.realtimeSinceStartupAsDouble - started < seconds)
                {
                    if (TalkAllTaps(_talkAll, HasControl(host))) Tap(host);
                    yield return endOfFrame;
                    // the cameras this frame drew: FrameMarks.Close clears the count
                    rendered += FrameMarks.Rendered;
                    FrameMarks.Close();
                    BenchProbe.EndFrame();
                    TrackMovie();
                    if (hasDraws) draws += recDraws.LastValue;
                    if (hasBatches) batches += recBatches.LastValue;
                    if (hasSetPass) setPass += recSetPass.LastValue;
                    if (hasTris) tris += recTris.LastValue;
                    // the cloth simulation's own timing of this frame (EffectsRuntime), its counter at the frame's end,
                    // and its parts when the C# cloth stepped in this frame (ClothView)
                    if (EffectsRuntime.Instance is { } effects && effects.ClothCpu.Last > 0)
                    {
                        clothMs += effects.ClothCpu.Last;
                        clothUploadMs += ClothView.UploadMs;
                        if (ClothView.FallbackFrame == Time.frameCount)
                        {
                            clothFrames++;
                            clothSurfaces += effects.Cloth.FallbackShown.Surfaces;
                            clothSlots += effects.Cloth.FallbackShown.Slots;
                            clothPoseMs += ClothView.FallbackPoseMs;
                            clothJobMs += ClothView.FallbackJobMs;
                            clothPackMs += ClothView.FallbackPackMs; clothBackMs += ClothView.FallbackBackMs;
                            if (ClothView.FallbackStepScheduled) { clothStepMs += ClothView.FallbackStepMs; clothStepFrames++; }
                            else { clothRunMs += ClothView.FallbackStepMs; clothRunFrames++; }
                            clothWaitMs += ClothView.FallbackWaitMs;
                            clothOffScreen += effects.Cloth.FallbackOffScreen;
                            clothFar += ClothView.FallbackFar; clothHeld += ClothView.FallbackFarHeld;
                            clothStarts += ClothView.FallbackStarts;
                            clothWriteMs += ClothView.FallbackWriteMs;
                        }
                        // the list's parts as this frame's share: zero in a frame that kept it
                        if (ClothView.ListFrame == Time.frameCount)
                        {
                            listBuilt++;
                            listMs.Add(ClothView.ListMs); listRead.Add(ClothView.ListReadMs); listSwap.Add(ClothView.ListSwapMs); listMatch.Add(ClothView.ListMatchMs);
                            listDecode.Add(ClothView.ListDecodeMs); listGame.Add(ClothView.ListGameMs); listBlock.Add(ClothView.ListBlockMs); listUnmatched.Add(ClothView.ListUnmatchedMs);
                        }
                        else
                        {
                            listMs.Add(0); listRead.Add(0); listSwap.Add(0); listMatch.Add(0); listDecode.Add(0); listGame.Add(0); listBlock.Add(0); listUnmatched.Add(0);
                        }
                    }
                    if (GameHost.Instance is not { View: { Current: { } s } }) continue;
                    frames++;
                    bool control = s.World.PlayerControl;
                    bool inMovie = Media.MovieView.Instance is { IsActive: true };
                    if (_talkAll && control && !inMovie) break;
                    bool in3dScene = !control && !inMovie;
                    if (!control) noControl++;
                    var drawnNow = CameraModes.Instance?.Drawn ?? CameraMode.Game;
                    string drawnName = CameraMath.Names[(int)drawnNow];
                    drawnNames[drawnName] = drawnNames.TryGetValue(drawnName, out int times) ? times + 1 : 1;
                    Sum? sum = count ? SumOf(drawnNow) : null;
                    if (sum != null)
                    {
                        sum.Frames++;
                        if (!control) { sum.NoControl++; _sawScene = true; }
                    }
                    fxDraws = Math.Max(fxDraws, EffectsRuntime.Instance?.Draw?.Capture?.Draws.Count ?? 0);
                    fxUpdate = (int)Math.Max(fxUpdate, EffectsRuntime.Instance?.Draw?.Capture?.Update ?? 0L);
                    running = Math.Max(running, s.Effects.Running.Count);
                    why = CameraModes.Instance?.Suspended ?? "";
                    poseMs = StateView3D.Instance?.PoseMs ?? 0;
                    shown = 0;
                    foreach (var f in host.View.Actors()) if (f.Shown) shown++;
                    double presentMs = Ms(recPresent), fpsWaitMs = Ms(recFps);
                    double mainMs = Ms(recMain);
                    double workSample = -1;
                    if (mainMs > 0)
                    {
                        workSample = Math.Max(0, mainMs - presentMs - fpsWaitMs);
                        work.Add(workSample);
                        if (in3dScene) sceneWork.Add(workSample);
                        if (sum != null)
                        {
                            sum.Work.Add(workSample);
                            if (in3dScene) sum.SceneWork.Add(workSample);
                            else if (inMovie) _movieWork.Add(workSample);
                        }
                    }
                    double renderMs = Ms(recRender), gpuMs = Ms(recGpu);
                    if (renderMs > 0) render.Add(renderMs);
                    if (gpuMs > 0) gpu.Add(gpuMs);
                    double gapMs = Time.unscaledDeltaTime * 1000.0;
                    gap.Add(gapMs);
                    if (sum != null)
                    {
                        if (renderMs > 0)
                        {
                            sum.Render.Add(renderMs);
                            if (in3dScene) sum.SceneRender.Add(renderMs);
                            else if (inMovie) _movieRender.Add(renderMs);
                        }
                        if (gpuMs > 0)
                        {
                            sum.Gpu.Add(gpuMs);
                            if (in3dScene) sum.SceneGpu.Add(gpuMs);
                            else if (inMovie) _movieGpu.Add(gpuMs);
                        }
                        sum.Gap.Add(gapMs);
                        if (in3dScene) sum.SceneGap.Add(gapMs);
                    }
                }
            }
            finally
            {
                ClothView.MeasureList = wasMeasuringList;
                if (clock != null) StopCoroutine(clock);
                FrameMarks.End();
                if (_probes)
                {
                    recDraws.Dispose(); recBatches.Dispose(); recSetPass.Dispose(); recTris.Dispose();
                }
            }
            double elapsed = Time.realtimeSinceStartupAsDouble - started;
            string hostLine = game.HostCost($"{CameraMath.Names[(int)mode]}-{_windows}");
            string timing = game.Timing();
            long updates = Math.Max(0, (host.View.Current?.Update ?? 0) - updates0);
            double ticks = Math.Max(0, LastTicks(game) - ticks0);
            double gameSeconds = Math.Max(0, (host.View.Current?.GameTime ?? 0) - gameTime0);
            var probes = new List<BenchCost>();
            if (_probes)
            {
                BenchProbe.Report(probes, Math.Max(frames, 1));
                probes.Sort((a, b) => b.ms_per_frame.CompareTo(a.ms_per_frame));
            }
            double hostUpdateMs = HostCostTest.Field(timing, "update_ms") ?? -1;
            if (count && frames > 0)
            {
                // the window's game time and the game's own update cost: the asked mode's (the camera does not change them)
                var asked = SumOf(mode);
                asked.Updates += updates; asked.Ticks += (long)ticks; asked.Seconds += elapsed; asked.GameSeconds += gameSeconds; asked.Windows++;
                if (hostUpdateMs >= 0) asked.UpdateMs.Add(hostUpdateMs);
                if (updates > 0) asked.UpdatesPerSecond.Add(updates / elapsed);
            }
            var (wMean, wP95, wP99, wMax) = Stats(work);
            var (sMean, sP95, sP99, _) = Stats(sceneWork);
            var (rMean, rP95, rP99, _) = Stats(render);
            var (gMean, gP95, gP99, _) = Stats(gpu);
            var (dMean, dP95, dP99, _) = Stats(gap);
            var probeText = new StringBuilder();
            if (_probes)
                for (int i = 0; i < probes.Count && i < 10; i++)
                {
                    if (probes[i].ms_per_frame < .01) break;
                    probeText.Append(i == 0 ? " | probes: " : ", ").Append(probes[i].marker.Substring(6)).Append(' ').Append(F(probes[i].ms_per_frame));
                }
            string at = $"{Time.realtimeSinceStartupAsDouble - _sceneBegan:F1}";
            Vector3 place = CameraModes.Instance?.LeaderPosition ?? Vector3.zero;
            var drawnText = new StringBuilder();
            foreach (var pair in drawnNames) drawnText.Append(drawnText.Length > 0 ? "/" : "").Append(pair.Key);
            // lane B240: the cameras the pipeline rendered a frame and what they drew (Unity's render counters; a
            // frame's mean), so a window says how much more of the room a camera draws
            var cameraText = new StringBuilder();
            foreach (var pair in cameraNames) cameraText.Append(cameraText.Length > 0 ? "/" : "").Append(pair.Key);
            int someFrames = Math.Max(frames, 1);
            string drew = !_probes ? "" : string.Format(CultureInfo.InvariantCulture, " | rendered {0:F1} cameras a frame ({1})",
                (double)rendered / someFrames, cameraText)
                + CountersText(hasDraws, hasBatches, hasSetPass, hasTris, Debug.isDebugBuild, (double)draws / someFrames,
                    (double)batches / someFrames, (double)setPass / someFrames, tris / 1000.0 / someFrames);
            // lane B240: the cloth simulation's cost a frame and, when the C# cloth runs (a character the game's camera
            // does not draw), the surfaces and vertices it stepped a frame and its own parts
            double stepped = Math.Max(clothFrames, 1);
            string clothText = !_probes ? "" : string.Format(CultureInfo.InvariantCulture,
                " | cloth {0:F2} ms a frame (C# cloth {1:F0} surfaces, {2:F0} vertices a frame: pose {3:F2}, job {4:F2}, write {5:F2} ms,"
                + " in {6} of {7} frames; the atlas upload {8:F2} ms)",
                clothMs / someFrames, clothSurfaces / stepped, clothSlots / stepped, clothPoseMs / stepped, clothJobMs / stepped,
                clothWriteMs / stepped, clothFrames, frames, clothUploadMs / someFrames)
                // lane B241: the job's own parts (the surfaces packed in, the Burst step, the state copied back), the step
                // when it ran on the main thread (--cloth-job=run) beside the scheduled one (--cloth-job=abab), the job
                // system's workers, and the surfaces a frame skipped as off screen
                + string.Format(CultureInfo.InvariantCulture, " [job: pack {0:F2}, step {1:F2}, back {2:F2} ms; off screen {3:F1}, started {4:F2} a frame; the main thread waited {5:F2} ms; far {6:F1}, held {7:F2} a frame]",
                clothPackMs / stepped, clothStepMs / Math.Max(clothStepFrames, 1), clothBackMs / stepped, clothOffScreen / stepped, clothStarts / stepped,
                clothWaitMs / Math.Max(clothStepFrames, 1), clothFar / stepped, clothHeld / stepped)
                + string.Format(CultureInfo.InvariantCulture, " [run: step {0:F2} ms in {1} of {2} frames; {3} workers]",
                clothRunMs / Math.Max(clothRunFrames, 1), clothRunFrames, clothFrames, ClothFallbackJob.Workers)
                // lane B242: the list's own parts (ClothView.Tick outside the C# cloth's step): a frame's share as mean / p95, and
                // a built frame's mean
                + ListSplit(listBuilt, ClothView.ListRebuilds - rebuilds0, ClothView.ListRefreshes - refreshes0, ClothView.RebuildsSince(why0), listMs, listRead, listSwap, listMatch, listDecode, listGame, listBlock, listUnmatched);
            Log(string.Format(CultureInfo.InvariantCulture,
                "ffx camera-cutscene: {0} {1} asked {2} drawn {3}{4} at {5} s, control {6}, event frame {7}: {8}f {9:F1} fps, game {10:F1} upd/s {11:F1} ticks/s ({12:F2}x) | " +
                "work {13}/{14}/{15}/max {16:F1} ms render {17}/{18}/{19} gpu {20}/{21}/{22} gap {23}/{24}/{25} | " +
                "shown {26} fx draws {27} update {28} running {29} bypassed +{30} pose {31:F2} | scene {32}f work {33}/{34}/{35}{36}{37} | at ({38:F0}, {39:F0}) | cameras {40:F2}{41}{42}",
                count ? "window" : "settle", _windows, CameraMath.Names[(int)mode], drawnText,
                why.Length > 0 ? $" ({why})" : "", at, noControl * 100 / Math.Max(frames, 1),
                (long)(host.View.Current?.World.EventFrame ?? 0), frames, frames / Math.Max(elapsed, 1e-3),
                updates / Math.Max(elapsed, 1e-3), ticks / Math.Max(elapsed, 1e-3), gameSeconds / Math.Max(elapsed, 1e-3),
                F(wMean), F(wP95), F(wP99), wMax, F(rMean), F(rP95), F(rP99), F(gMean), F(gP95), F(gP99), F(dMean), F(dP95), F(dP99),
                shown, fxDraws, fxUpdate, running, game.FxCullBypassed - bypassed0, poseMs,
                sceneWork.Count, F(sMean), F(sP95), F(sP99), probeText,
                hostLine.Length > 0 ? " | host: " + hostLine : "", place.x, place.z, CameraModes.Instance?.CostMs ?? 0, drew, clothText));
            if (count) _windows++;
        }

        private static double Ms(ProfilerRecorder r) => r.Valid && r.LastValue > 0 ? r.LastValue * 1e-6 : 0.0;

        private static bool _countersSaid;

        /// <summary> lane B244: which of the four render counters this player keeps, said once a run: why the window lines
        /// have counters or not. They are Unity's profiling statistics of a frame: a release player keeps none (its
        /// recorders are invalid from StartNew on, for Unity records these only for the Profiler, which it has not), the
        /// Editor three of the four (its EditMode test: Total Batches Count is not among them).</summary>
        private void SayCounters(bool draws, bool batches, bool setPass, bool tris)
        {
            if (_countersSaid) return;
            _countersSaid = true;
            bool any = draws || batches || setPass || tris, all = draws && batches && setPass && tris;
            // bools and words only: nothing here depends on the culture
            string said =
                $"ffx camera-cutscene: render counters (lane B244): draws {draws}, batches {batches}, setpass {setPass}, tris {tris} kept by this player; " +
                $"a {(Debug.isDebugBuild ? "development" : "release")} player: " +
                (all
                    ? "all kept, and read"
                    : any
                        ? "the kept ones are read, the others say n/a in the window lines"
                        : Debug.isDebugBuild
                            ? "none kept: the window lines say so"
                            : "none kept: Unity records these frame statistics only for the Profiler, which a release player has not, so the window lines say counters: n/a (release)");
            Log(said);
        }

        /// <summary>The window line's counters (lane B244): a frame's means where the player keeps each counter, <c>n/a</c>
        /// where it keeps one not, and with none <c>counters: n/a (release)</c> (a development player that keeps none says
        /// so): zeros would read as a camera that draws nothing.</summary>
        internal static string CountersText(bool draws, bool batches, bool setPass, bool tris, bool debugBuild,
            double nDraws, double nBatches, double nSetPass, double nTris)
        {
            if (!(draws || batches || setPass || tris))
                return debugBuild ? " | counters: n/a (this development player keeps none)" : " | counters: n/a (release)";
            string d = draws ? nDraws.ToString("F0", CultureInfo.InvariantCulture) : "n/a";
            string b = batches ? nBatches.ToString("F0", CultureInfo.InvariantCulture) : "n/a";
            string p = setPass ? nSetPass.ToString("F0", CultureInfo.InvariantCulture) : "n/a";
            string t = tris ? nTris.ToString("F0", CultureInfo.InvariantCulture) + "k" : "n/a";
            return " | counters: draws " + d + " batches " + b + " setpass " + p + " tris " + t + " a frame";
        }


        /// <summary>
        /// Lane B240: the parts of a frame's main-thread work that no probe of ours covers, as spans a frame. A clock
        /// coroutine stamps the frame after its Update phase and <see cref="Application.onBeforeRender"/> stamps it when
        /// the render pipeline is about to start: the two make <c>frame/late</c> (the late update, Unity's animation,
        /// the camera). The pipeline's own callbacks bracket its rendering: <c>render/frame</c> (culling, the passes'
        /// recording, the submission). The work beyond both is the update phase and the frame's end.
        /// </summary>
        private static class FrameMarks
        {
            private static long _afterUpdate, _beforeRender, _frameBegan, _renderTicks;
            private static Dictionary<string, int> _names = new();
            /// <summary>the cameras the pipeline rendered since the last <see cref="Close"/>.</summary>
            internal static int Rendered;

            internal static void Begin(Dictionary<string, int> names)
            {
                _names = names;
                Clear();
                Application.onBeforeRender += BeforeRender;
                RenderPipelineManager.beginFrameRendering += FrameBegan;
                RenderPipelineManager.endFrameRendering += FrameEnded;
                RenderPipelineManager.endCameraRendering += CameraEnded;
            }

            internal static void End()
            {
                Application.onBeforeRender -= BeforeRender;
                RenderPipelineManager.beginFrameRendering -= FrameBegan;
                RenderPipelineManager.endFrameRendering -= FrameEnded;
                RenderPipelineManager.endCameraRendering -= CameraEnded;
            }

            /// <summary>Runs while a window is timed: one stamp a frame, after the frame's Update phase.</summary>
            internal static IEnumerator Clock()
            {
                while (true)
                {
                    _afterUpdate = System.Diagnostics.Stopwatch.GetTimestamp();
                    yield return null;
                }
            }

            // the first call a frame (a pipeline may call it once a camera)
            private static void BeforeRender()
            {
                if (_beforeRender == 0) _beforeRender = System.Diagnostics.Stopwatch.GetTimestamp();
            }
            private static void FrameBegan(ScriptableRenderContext context, Camera[] cameras)
            {
                // no stamp from onBeforeRender in a pipeline: the frame's rendering starts at the same point
                if (_beforeRender == 0) _beforeRender = System.Diagnostics.Stopwatch.GetTimestamp();
                _frameBegan = _beforeRender;
            }
            private static void FrameEnded(ScriptableRenderContext context, Camera[] cameras)
            {
                _renderTicks += System.Diagnostics.Stopwatch.GetTimestamp() - _frameBegan;
            }

            private static void CameraEnded(ScriptableRenderContext _, Camera camera)
            {
                Rendered++;
                string name = camera.name;
                _names[name] = _names.TryGetValue(name, out int times) ? times + 1 : 1;
            }

            /// <summary>Closes the frame's stamps into its spans (before <see cref="BenchProbe.EndFrame"/>).</summary>
            internal static void Close()
            {
                if (_afterUpdate != 0 && _beforeRender > _afterUpdate) BenchProbe.AddTicks("frame/late", _beforeRender - _afterUpdate);
                BenchProbe.AddTicks("render/frame", _renderTicks);
                Clear();
            }

            private static void Clear()
            {
                _afterUpdate = _beforeRender = _frameBegan = _renderTicks = 0;
                Rendered = 0;
            }
        }

        private static double LastTicks(Interop.FfxGame game)
        {
            var t = game.State.SnapshotTicks;
            return t is { Length: > 0 } ? t[t.Length - 1] : 0;
        }

        private static string F(double v) => v.ToString("0.00", CultureInfo.InvariantCulture);

        private static (double Mean, double P95, double P99, double Max) Stats(List<double> xs)
        {
            if (xs.Count == 0) return (0, 0, 0, 0);
            xs.Sort();
            double sum = 0;
            foreach (var x in xs) sum += x;
            return (sum / xs.Count, xs[Math.Min(xs.Count - 1, (int)(xs.Count * .95))], xs[Math.Min(xs.Count - 1, (int)(xs.Count * .99))], xs[xs.Count - 1]);
        }

        /// <summary>Scene frames both cameras need before the rule judges the p95: under it the percentile rests on a few frames.</summary>
        internal const int P95Frames = 200;

        /// <summary>
        /// Lane B242: the cloth list's parts of a window (ClothView's stamps of the frames that built the list, as every
        /// frame's share): each as mean / p95, then the mean of a frame that built the list.
        /// </summary>
        private static string ListSplit(int built, int again, int kept, string why, params List<double>[] parts)
        {
            if (built == 0 || parts.Length == 0) return "";
            var frame = new StringBuilder(" [list worked in ").Append(built).Append(" frames: built again in ").Append(again).Append(" (").Append(why).Append("), a plain update kept it in ")
                .Append(kept).Append("; a frame mean/p95 ms: ");
            var builtMean = new StringBuilder("; a list frame ms: ");
            string[] names = { "list", "read", "swapped", "match", "decode", "game", "blocks", "unmatched" };
            for (int i = 0; i < parts.Length; i++)
            {
                string name = i < names.Length ? names[i] : i.ToString();
                var (mean, p95, _, _) = Stats(parts[i]);
                double sum = 0;
                foreach (var x in parts[i]) sum += x;
                if (i > 0) { frame.Append(", "); builtMean.Append(", "); }
                frame.Append(name).Append(' ').Append(F(mean)).Append('/').Append(F(p95));
                builtMean.Append(name).Append(' ').Append(F(sum / built));
            }
            return frame.Append(builtMean).Append(']').ToString();
        }

        /// <summary>
        /// The rule's verdict for one own camera against the Game camera, over their scene frames (main-thread work a frame).
        /// The mean may be at most <paramref name="limitMs"/> over the Game camera's, and so may the p95 once both have
        /// <see cref="P95Frames"/> frames: a camera that is fine on average and over the limit on the slow frames is worse to
        /// play. Under that the p95 is reported and not judged. A cheaper camera passes: the rule is one-sided (B237).
        /// <paramref name="pass"/> is false when a judged figure is over.
        /// </summary>
        internal static string Rule(double ownMean, double ownP95, int ownFrames, double gameMean, double gameP95, int gameFrames,
            double limitMs, out bool pass)
        {
            double delta = ownMean - gameMean, p95Delta = ownP95 - gameP95;
            bool meanOk = delta <= limitMs;
            bool judgeP95 = ownFrames >= P95Frames && gameFrames >= P95Frames;
            bool p95Ok = !judgeP95 || p95Delta <= limitMs;
            pass = meanOk && p95Ok;
            string p95Verdict = judgeP95
                ? string.Format(CultureInfo.InvariantCulture, "limit {0:F2}: {1}", limitMs, p95Ok ? "within" : "OVER")
                : string.Format(CultureInfo.InvariantCulture, "not checked: {0} and {1} scene frames, under {2}", ownFrames, gameFrames, P95Frames);
            return string.Format(CultureInfo.InvariantCulture,
                "{0:+0.00;-0.00} ms (limit {1:F2}) {2}; p95 {3:F2} vs {4:F2} ({5:+0.00;-0.00} ms, {6})",
                delta, limitMs, meanOk ? "within" : "OVER", ownP95, gameP95, p95Delta, p95Verdict);
        }

        /// <summary>
        /// The rule line's note when the own camera's windows ran the game at under a tenth of the Game camera's updates a
        /// second (Free holds the game still): its scene frames then lack the game's update, so the two are not like for like.
        /// A pass on that shows little; an OVER stands, since the camera costs more with less to do. Null when they ran alike.
        /// </summary>
        internal static string? UnlikeNote(string name, double ownUps, double gameUps) =>
            gameUps > 0 && ownUps < gameUps / 10
                ? string.Format(CultureInfo.InvariantCulture,
                    "; not like for like: {0} held the game still ({1:F1} upd/s in its windows, the Game camera's {2:F1}), " +
                    "so its scene frames lack the game's update: a pass here shows little, an OVER stands",
                    name, ownUps, gameUps)
                : null;

        private void Summarize()
        {
            Sum? game = null;
            if (_sums.TryGetValue(CameraMode.Game, out var g) && g.SceneWork.Count > 0) game = g;
            var summary = new StringBuilder();
            bool pass = game != null;
            foreach (var pair in _sums)
            {
                var sum = pair.Value;
                if (sum.Windows == 0 && sum.Frames == 0) continue;
                var (wMean, wP95, wP99, _) = Stats(new List<double>(sum.Work));
                var (sMean, sP95, sP99, sMax) = Stats(new List<double>(sum.SceneWork));
                var (rMean, rP95, rP99, rMax) = Stats(new List<double>(sum.SceneRender.Count > 0 ? sum.SceneRender : sum.Render));
                var gpuSrc = sum.SceneGpu.Count > 0 ? sum.SceneGpu : sum.Gpu;
                var (gMean, gP95, gP99, gMax) = Stats(new List<double>(gpuSrc));
                var (dMean, dP95, dP99, _) = Stats(new List<double>(sum.SceneGap.Count > 0 ? sum.SceneGap : sum.Gap));
                var (uMean, _, _, uMax) = Stats(new List<double>(sum.UpdateMs));
                var (upsMean, _, _, _) = Stats(new List<double>(sum.UpdatesPerSecond));
                string gpuText = gpuSrc.Count > 0
                    ? string.Format(CultureInfo.InvariantCulture, "{0}/{1}/{2}/max {3:F1}", F(gMean), F(gP95), F(gP99), gMax)
                    : FrameTimeSnapshot.GpuUnavailableLabel(SystemInfo.graphicsDeviceType);
                string line = string.Format(CultureInfo.InvariantCulture,
                    "mode {0}: {1} frames ({2} in the scene), the game {3:F1} upd/s, its update {4:F2} ms (max {5:F1}) | " +
                    "scene work {6}/{7}/{8}/max {9:F1} ms render {10}/{11}/{12}/max {13:F1} gpu {14} gap {15}/{16}/{17} | all frames work {18}/{19}/{20}",
                    CameraMath.Names[(int)pair.Key], sum.Frames, sum.SceneWork.Count, upsMean, uMean, uMax,
                    F(sMean), F(sP95), F(sP99), sMax, F(rMean), F(rP95), F(rP99), rMax, gpuText,
                    F(dMean), F(dP95), F(dP99), F(wMean), F(wP95), F(wP99));
                Log($"ffx camera-cutscene: {line}");
                summary.Append(line).Append(" | ");
            }
            if (_movieSeen)
            {
                var (mwMean, mwP95, mwP99, mwMax) = Stats(new List<double>(_movieWork));
                var (mrMean, mrP95, mrP99, _) = Stats(new List<double>(_movieRender));
                var (mgMean, mgP95, mgP99, _) = Stats(new List<double>(_movieGpu));
                Log(string.Format(CultureInfo.InvariantCulture,
                    "ffx camera-cutscene: movie summary {0} (closed {1}, {2} frames): work {3}/{4}/{5}/max {6:F1} ms render {7}/{8}/{9} gpu {10}/{11}/{12}",
                    _movieName, _movieClosed, _movieWork.Count, F(mwMean), F(mwP95), F(mwP99), mwMax,
                    F(mrMean), F(mrP95), F(mrP99), F(mgMean), F(mgP95), F(mgP99)));
            }
            // the rule: every own mode asked is held to it, also one that gave way the whole scene (then it drew nothing of its own)
            foreach (var askedMode in _modes)
            {
                if (askedMode == CameraMode.Game) continue;
                string name = CameraMath.Names[(int)askedMode];
                _sums.TryGetValue(askedMode, out var own);
                int ownFrames = own?.SceneWork.Count ?? 0;
                if (game == null || ownFrames < 30)
                {
                    pass = false;
                    Log($"ffx camera-cutscene: rule: {name} drew {ownFrames} scene frames of its own against the Game camera's {(game?.SceneWork.Count ?? 0)}: not checked (a scene needs 30 frames in both)");
                    continue;
                }
                var (gameMean, gameP95, _, _) = Stats(new List<double>(game.SceneWork));
                var (ownMean, ownP95, _, _) = Stats(new List<double>(own!.SceneWork));
                var (gameUps, _, _, _) = Stats(new List<double>(game.UpdatesPerSecond));
                var (ownUps, _, _, _) = Stats(new List<double>(own.UpdatesPerSecond));
                string verdict = Rule(ownMean, ownP95, ownFrames, gameMean, gameP95, game.SceneWork.Count, _limitMs, out bool ok);
                pass &= ok;
                // Free holds the game still: its scene frames lack the game's update, so they are not the Game camera's like for like
                string unlike = UnlikeNote(name, ownUps, gameUps) ?? "";
                Log(string.Format(CultureInfo.InvariantCulture,
                    "ffx camera-cutscene: rule: the scene in {0} ({1} frames) costs {2:F2} ms of main-thread work a frame against the Game camera's {3:F2} ms ({4} frames): {5}{6}",
                    name, ownFrames, ownMean, gameMean, game.SceneWork.Count, verdict, unlike));
            }
            if (_untilMovie && !_movieClosed)
            {
                pass = false;
                Log($"ffx camera-cutscene: rule: --camera-cutscene-until-movie asked, movie seen={_movieSeen}, closed={_movieClosed}");
            }
            if (game == null) Log("ffx camera-cutscene: rule: the Game camera drew no scene frame: not checked");
            File.WriteAllText(Path.Combine(Paths.Data, "camera-cutscene.txt"), _file.ToString());
            Finish(pass, summary.ToString());
        }

        private static double Mean(List<double> xs)
        {
            if (xs.Count == 0) return 0;
            double sum = 0;
            foreach (var x in xs) sum += x;
            return sum / xs.Count;
        }

        private void Log(string line)
        {
            Debug.Log(line);
            _file.Append(line).Append('\n');
        }

        private void Finish(bool pass, string why)
        {
            _finished = true;
            BenchProbe.On = false;
            Debug.Log($"ffx selftest: {(pass ? "PASS" : "FAIL")} (camera-cutscene: {why})");
            SelfTestExit.Quit(pass ? 0 : 1);
        }
    }
}
