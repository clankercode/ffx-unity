// FFXU (lane B154, blitz-ui): the blitzball match self-test. Gets into room 62's match (a warp, or the story's own
// way in), then plays it: each update it logs what the game shows (its message windows and their choices, the menu
// mask, the event) and takes pictures; choice windows are answered with Confirm, so the game decides every play.
#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using FFXU.Api;
using FFXU.Runtime.Allocation;
using FFXU.Runtime.Field.ClickToMove;
using FFXU.Runtime.UI;
using UnityEngine;

namespace FFXU.Runtime.SelfTests
{
    /// <summary>
    /// <c>--selftest-blitz --devsave=N --assume-focus [--blitz-warp=MAP,ENT] [--blitz-shots=DIR]
    /// [--blitz-seconds=S] [--blitz-shot-every=S]</c>: waits for field control, warps when asked (room 62 entrance 0 is
    /// the story match), then for <c>--blitz-seconds</c> logs one line per second of game state and every change of
    /// message window, answering the game's choice windows with Confirm and plain waiting windows with Confirm too.
    /// Pictures every <c>--blitz-shot-every</c> seconds and at each new choice window. Passes when room 62 ran a
    /// <c>bltz</c> event and the game left it for room 124 (the story's return), or when the time ran out with the
    /// match still running (probe mode, <c>--blitz-probe</c>). Fails when nothing changes for 20 s.
    /// </summary>
    internal sealed partial class BlitzSelfTest : MonoBehaviour
    {
        private const int ConfirmScan = 0x1c;
        private const ushort MatchRoom = 62;
        private const ushort StoryReturnRoom = 124;
        private const ushort ResultRoom = 212;
        private const ushort HalftimeRoom = 347;
        internal const double StallSeconds = 20.0;

        /// <summary>Parses <c>--blitz-warp=MAP[,ENT]</c>; true only when an explicit non-negative map id is given.</summary>
        internal static bool ParseWarp(string? warp, out int map, out int entrance)
        {
            map = -1; entrance = 0;
            if (string.IsNullOrWhiteSpace(warp)) return false;
            var parts = warp.Split(',');
            if (!int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int m) || m < 0) return false;
            map = m;
            if (parts.Length >= 2 && int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int e) && e >= 0)
                entrance = e;
            return true;
        }

        /// <summary>Whether the self-test has gone past <see cref="StallSeconds"/> without any observed change.</summary>
        internal static bool HasStalled(double now, double lastChange) => now - lastChange > StallSeconds;

        /// <summary>Whether the game is actually inside the blitzball match room (room 62, not the map 355 tutorial).</summary>
        internal static bool IsInMatchRoom(int map, string? ev) =>
            map == MatchRoom && ev != null && ev.IndexOf("bltz", StringComparison.Ordinal) >= 0;

        private string? _shots;
        private bool _done, _probe;
        private int _warpMap = -1, _warpEntrance, _warpStory;
        private double _seconds = 600, _shotEvery = 5;
        private int _shot;
        private double _speed = 1, _matchSpeed = 1;
        private double _costSeconds;
        private readonly List<Vector2Int> _sizes = new();
        private float _uiScale;
        private bool _sizesDone, _costInDone, _costing;
        // lane B167: the sizes once more on the half-time set-up menu (room 347) and each results screen (room 212), the
        // windows held still (keyed by room and visit), so one run of the recipe pictures every blitzball window
        private readonly HashSet<int> _sizedVisits = new HashSet<int>();
        private string _stillKey = "";
        private uint _stillSince;
        private int _halftimeVisits;
        // the tutorial's topic to play once before its last row ends it (--blitz-drill, 0 none; 3 = passing)
        private int _drill = 3;
        private bool _drillPicked;
        private bool _kickoffLogged;
        private bool _sleep, _sleepDone, _realSleepShot; // lane B362: --blitz-sleep and whether its drill ran
        private bool _diagonals, _diagonalsDone; // lane B366: --blitz-diagonals 8-direction probe
        private bool _techMenuProbe, _techMenuDone; // lane B389: --blitz-tech-menu live Set Techs verification
        private int _exhibition = -1; // lane B362: --blitz-exhibition=TEAM (0..4 in bltz0200 msg 8)
        private string _asleepKey = "";
        private long _matchKey = -1;
        private bool _sizesOnBare;
        // --blitz-test-line=TEXT (with --blitz-sizes-bare): a bare line drawn by FFXU at the game's subtitle point once the
        // field is in control, for the contrast check in rooms where the developer save speaks no line (snow, ice)
        private string? _testLine;
        private bool _testLineShown;
        // lane B184: --blitz-battle=F,G,FM: that battle asked for once the field is in control (devsave 7's Garuda
        // tutorial, 8,0,4), so --blitz-sizes-bare pictures the battle's own subtitles
        private int[]? _battle;
        private bool _battleAsked;
        private string _bareKey = "";
        private int _bareShots;
        // --blitz-talk=MAP:WORKER|MAP@X;Y;Z[,...]: story points the run goes to once it has control in that room: a talk
        // target (walk there and talk) or a point in game space (walk into it: the game's area triggers, type-3 workers)
        internal readonly struct StoryPoint
        {
            public readonly int Map, Worker;
            public readonly Vector3 Game;
            public StoryPoint(int map, int worker, Vector3 game) { Map = map; Worker = worker; Game = game; }
            public bool IsPoint => Worker < 0;
            public override string ToString() => IsPoint
                ? string.Format(CultureInfo.InvariantCulture, "{0}@{1:F1};{2:F1};{3:F1}", Map, Game.x, Game.y, Game.z)
                : string.Format(CultureInfo.InvariantCulture, "{0}:{1}", Map, Worker);
        }
        private readonly List<StoryPoint> _talks = new();
        private readonly HashSet<int> _talked = new();
        private bool _talking;

        /// <summary>Parses <c>--blitz-talk=MAP:WORKER|MAP@X;Y;Z[,...]</c>; bad entries are skipped.</summary>
        internal static List<StoryPoint> ParseTalks(string? arg)
        {
            var list = new List<StoryPoint>();
            if (string.IsNullOrWhiteSpace(arg)) return list;
            const NumberStyles F = NumberStyles.Float;
            var inv = CultureInfo.InvariantCulture;
            foreach (var one in arg!.Split(','))
            {
                int at = one.IndexOf('@');
                if (at > 0)
                {
                    var xyz = one.Substring(at + 1).Split(';');
                    if (int.TryParse(one.Substring(0, at), NumberStyles.Integer, inv, out int pm) && pm >= 0 && xyz.Length == 3
                        && float.TryParse(xyz[0], F, inv, out float x) && float.TryParse(xyz[1], F, inv, out float y)
                        && float.TryParse(xyz[2], F, inv, out float z) && float.IsFinite(x) && float.IsFinite(y) && float.IsFinite(z))
                        list.Add(new StoryPoint(pm, -1, new Vector3(x, y, z)));
                    continue;
                }
                var mw = one.Split(':');
                if (mw.Length == 2 && int.TryParse(mw[0], NumberStyles.Integer, inv, out int m) && m >= 0
                    && int.TryParse(mw[1], NumberStyles.Integer, inv, out int w) && w >= 0)
                    list.Add(new StoryPoint(m, w, default));
            }
            return list;
        }

        // lane B385: --blitz-skip-button holds every half-time screen (room 212's score card, the team menus in 347)
        // for SkipHoldSeconds without a tap, so the Skip cutscene button has its 4 s to come up, and fails if it shows
        // once the match has begun
        private bool _skipButton;
        private double _skipHoldUntil = -1;
        private ushort _skipHoldRoom;
        private const double SkipHoldSeconds = 8.0;

        /// <summary>Lane B385: whether the run is still holding the half-time screen the game is on (no tap while it is).</summary>
        private bool Holding(Snapshot s, double now)
        {
            if (!_skipButton) return false;
            ushort map = s.World.Map;
            if (map != ResultRoom && map != HalftimeRoom) return false;
            if (_skipHoldRoom != map)
            {
                _skipHoldRoom = map;
                _skipHoldUntil = now + SkipHoldSeconds;
            }
            return now < _skipHoldUntil;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (GameSettings.Flag("selftest-blitz"))
                new GameObject("Blitz self-test").AddComponent<BlitzSelfTest>();
        }

        private void Start()
        {
            _shots = GameSettings.Arg("blitz-shots");
            if (_shots != null)
            {
                _shots = Path.GetFullPath(Path.IsPathRooted(_shots) ? _shots : Path.Combine(Paths.Data, _shots));
                Directory.CreateDirectory(_shots);
            }
            _probe = GameSettings.Flag("blitz-probe");
            if (ParseWarp(GameSettings.Arg("blitz-warp"), out int warpMap, out int warpEnt))
            {
                _warpMap = warpMap;
                _warpEntrance = warpEnt;
            }
            _warpStory = GameSettings.Int("blitz-warp-story", 0);
            _seconds = Math.Max(10, GameSettings.Int("blitz-seconds", 600));
            _shotEvery = Math.Max(1, GameSettings.Int("blitz-shot-every", 5));
            _speed = Math.Clamp(GameSettings.Int("blitz-speed", 1), 1, 8);
            // the match itself at ×1 unless asked (--blitz-match-speed: a whole-match proof run in less time)
            _matchSpeed = Math.Clamp(GameSettings.Int("blitz-match-speed", 1), 1, 8);
            _costSeconds = Math.Clamp(GameSettings.Int("blitz-cost", 0), 0, 60);
            _drill = Math.Max(0, GameSettings.Int("blitz-drill", 3));
            _sizesOnBare = GameSettings.Flag("blitz-sizes-bare");
            // lane B200: --blitz-ui-scale=P (percent, or min/max): the Interface scale for this run's pictures, not
            // saved
            if (FFXU.Runtime.UI.InterfaceScale.Parse(GameSettings.Arg("blitz-ui-scale")) is float uiScale)
                _uiScale = uiScale;
            // lane B180: walk the half-time team menus with the game's cursor and check the match's cards and arrows
            _menus = GameSettings.Flag("blitz-menus");
            _markAll = GameSettings.Flag("blitz-mark-all"); // lane B283
            _sleep = GameSettings.Flag("blitz-sleep"); // lane B362: the sleep marker's drill, which ends the run
            _diagonals = GameSettings.Flag("blitz-diagonals"); // lane B366: 8-direction keyboard/pad probe
            _skipButton = GameSettings.Flag("blitz-skip-button"); // lane B385: hold the half-time screens for the Skip button
            _techMenuProbe = GameSettings.Flag("blitz-tech-menu"); // lane B389: Set Techs UI & cost verification
            _exhibition = GameSettings.Int("blitz-exhibition", -1);
            if (GameSettings.Arg("blitz-test-line") is { Length: > 0 } testLine) _testLine = testLine;
            if (GameSettings.Arg("blitz-battle") is { Length: > 0 } battleArg)
            {
                var bp = battleArg.Split(',');
                var b = new int[3];
                for (int i = 0; i < bp.Length && i < 3; i++)
                    int.TryParse(bp[i], NumberStyles.Integer, CultureInfo.InvariantCulture, out b[i]);
                _battle = b;
            }
            _talks.AddRange(ParseTalks(GameSettings.Arg("blitz-talk")));
            if (GameSettings.Arg("blitz-sizes") is { Length: > 0 } sizes)
                foreach (var one in sizes.Split(','))
                {
                    var wh = one.Split('x');
                    if (wh.Length == 2 && int.TryParse(wh[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int w)
                        && int.TryParse(wh[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int h) && w > 0 && h > 0)
                        _sizes.Add(new Vector2Int(w, h));
                }
            StartCoroutine(Run());
        }

        private IEnumerator Run()
        {
            double deadline = Time.realtimeSinceStartupAsDouble + 150;
            GameHost? host = null;
            while (Time.realtimeSinceStartupAsDouble < deadline)
            {
                host = GameHost.Instance;
                if (host is { Error: { Length: > 0 } err }) { Finish(false, $"host error: {err}"); yield break; }
                if (host is { Started: true } && host.View.Current is { } s && s.World.Level.StartsWith("/map/", StringComparison.Ordinal)) break;
                yield return null;
            }
            if (host?.View.Current is not { } first) { Finish(false, "no field room within 150 s"); yield break; }
            Log($"start: map {first.World.Map} event {first.World.Event} story {first.World.Story} ctl {first.World.PlayerControl}");
            if (_uiScale > 0 && Ui.Instance is { } scaled)
            {
                UserSettings.Current.UiScale = _uiScale;
                scaled.SetScale(_uiScale);
                Log($"ui scale {_uiScale:0.##}");
            }
            // the radar's cost outside a match: it must be one string test a frame
            if (_costSeconds > 0) yield return MeasureCost("outside", host, Math.Min(_costSeconds, 10));
            bool warped = _warpMap < 0;
            double nextWarp = 0;

            bool sawMatch = false, sawBltz = false, sawResults = false;
            int resultVisits = 0;
            ushort lastMap = 0;
            double end = Time.realtimeSinceStartupAsDouble + _seconds;
            double nextLine = 0, nextShot = 0, lastChange = Time.realtimeSinceStartupAsDouble;
            string lastKey = "";
            uint lastTapUpdate = 0;
            var ui = Ui.Instance;
            while (Time.realtimeSinceStartupAsDouble < end)
            {
                yield return null;
                double now = Time.realtimeSinceStartupAsDouble;
                if (host.Error.Length != 0) { Finish(false, $"host error: {host.Error}"); yield break; }
                if (HasStalled(now, lastChange) && !(_sizesOnBare && !_sizesDone))
                {
                    // a bare-picture run is done once its sizes and some lines are in
                    if (_sizesOnBare && _sizesDone) { Finish(true, $"bare pictures: sizes and {_bareShots} lines"); yield break; }
                    Finish(false, $"no state change for {StallSeconds:F0} s: {lastKey}"); yield break;
                }
                if (host.View.Current is not { } s) continue;
                if (!warped && now >= nextWarp && s.World.PlayerControl && s.World.Story >= _warpStory)
                {
                    nextWarp = now + 2;
                    if (host.Game!.RequestMapJump(_warpMap, _warpEntrance)) { warped = true; Log($"warp accepted to {_warpMap},{_warpEntrance}"); }
                    else Log($"warp refused: {host.Game.LastError}");
                }
                // a story point the game waits for the player to reach (devsave 28: lchb13's worker 33 at story 518)
                if (!_talking && s.World.PlayerControl && s.Messages.Count == 0 && !s.World.Fading)
                    for (int ti = 0; ti < _talks.Count; ti++)
                        if (_talks[ti].Map == s.World.Map && _talked.Add(ti))
                        {
                            yield return Talk(host, s, _talks[ti]);
                            lastChange = Time.realtimeSinceStartupAsDouble;
                            break;
                        }
                if (_battle != null && !_battleAsked && s.World.PlayerControl && !s.World.Fading && s.Messages.Count == 0
                    && now - lastChange > 2)
                {
                    _battleAsked = true;
                    bool asked = host.Game!.RequestBattle(_battle[0], _battle[1], _battle[2]);
                    Log($"battle {_battle[0]},{_battle[1]},{_battle[2]} {(asked ? "asked" : "refused: " + host.Game.LastError)}");
                    lastChange = Time.realtimeSinceStartupAsDouble;
                }
                bool inMatch = IsInMatchRoom(s.World.Map, s.World.Event);
                // any bltz event (the matches and the tutorial): the radar's steps (sizes, cost, pictures) run there
                bool inBltz = s.World.Event.IndexOf("bltz", StringComparison.Ordinal) >= 0;
                // open play can pass 20 s without a window: the match clock or the holder moving is progress too
                if (ui?.Blitz is { } live && live.State.Active)
                {
                    long matchKey = (long)live.State.Clock << 8 | live.State.Holder;
                    if (matchKey != _matchKey) { _matchKey = matchKey; lastChange = now; }
                }
                if (s.World.Map == MatchRoom && !sawMatch)
                {
                    sawMatch = true;
                    _kickoffLogged = false;
                    if (_speed != _matchSpeed) host.Game!.SetSpeed(_matchSpeed);
                }
                else if (!sawMatch && _speed != 1 && Math.Abs(host.Game!.Speed - _speed) > 0.01) host.Game.SetSpeed(_speed);
                if (inMatch) sawBltz = true;
                // room 212 shows the half-time score and the final results; 347 is the half-time set-up menu
                if (s.World.Map == ResultRoom && sawMatch && lastMap != ResultRoom) { resultVisits++; Log($"results: room {ResultRoom} shown ({resultVisits})"); }
                if (s.World.Map == HalftimeRoom && sawMatch && lastMap != HalftimeRoom) _halftimeVisits++;
                if (s.World.Map == ResultRoom && sawMatch) sawResults = true;
                lastMap = s.World.Map;
                // lane B385: the owner's report ("skip cutscene button comes up in blitzball intermission screen"): no
                // blitzball screen is a cutscene, so the button must never show once the match has begun
                if (_skipButton && sawMatch && SkipCutsceneButton.Instance is { IsVisible: true })
                {
                    Finish(false, $"Skip cutscene button shown in room {s.World.Map} (event {s.World.Event}, control {s.World.PlayerControl})");
                    yield break;
                }
                // a warped match (--blitz-warp skips the story set-up): after the results the game hands field control
                // back in whatever room its script leaves the party (grid00 with no story return); that is the match's end
                if (_warpMap >= 0 && sawResults && !_probe && s.World.Map != ResultRoom && s.World.Map != MatchRoom
                    && s.World.Map != HalftimeRoom && s.World.PlayerControl && s.Messages.Count == 0)
                {
                    yield return Capture("zz-after-results");
                    Finish(true, $"warped match: room {MatchRoom} played, room {ResultRoom} shown {resultVisits}x (half-time + results), field control back in room {s.World.Map}");
                    yield break;
                }
                if (sawBltz && s.World.Map == StoryReturnRoom && !_probe)
                {
                    yield return Capture("zz-returned");
                    Finish(true, $"match ran in room {MatchRoom} and the story returned to room {StoryReturnRoom}");
                    yield break;
                }
                bool frames = host.Game!.ReadMessageWindows(s.Update, _frames);
                string key = Describe(s, ui, frames ? _frames : null);
                if (key != lastKey)
                {
                    Log($"u{s.Update} {key}");
                    lastKey = key;
                    lastChange = now;
                }
                if (key != _stillKey) { _stillKey = key; _stillSince = s.Update; }
                int visit = s.World.Map == HalftimeRoom ? _halftimeVisits : s.World.Map == ResultRoom ? resultVisits : 0;
                if (_sizes.Count > 0 && !_sizesOnBare && sawMatch && visit > 0 && s.Messages.Count > 0
                    && unchecked(s.Update - _stillSince) >= ChoiceHoldUpdates / 2 && _sizedVisits.Add(s.World.Map * 16 + visit))
                {
                    string where = s.World.Map == HalftimeRoom ? $"-halftime{visit}" : $"-results{visit}";
                    Log($"sizes{where}: room {s.World.Map} held, {s.Messages.Count} window(s): {key}");
                    yield return Sizes(host, where);
                    lastChange = Time.realtimeSinceStartupAsDouble;
                }
                // a choice window open (state 2) for ChoiceHoldUpdates: its picture, fully drawn, then the answer
                int openFor = ChoiceOpenFor(s, ref _choiceSince, ref _choiceText, ui);
                if (_menus && ui != null)
                {
                    if (!_kickoffLogged && ui.Blitz.State.Active && ui.Blitz.PlayersForTest() >= 8)
                    {
                        _kickoffLogged = true;
                        Log(KickoffLine(ui.Blitz));
                    }
                    yield return MatchChecks(host, ui);
                    if (MenuShotWanted(s, openFor))
                    {
                        _menuShotText = _choiceText;
                        Log($"menu u{s.Update}{MenuLine(s, ui)}");
                        yield return Capture($"menu-msg{MenuMessage(s, ui)}");
                    }
                }
                // lane B362: the sleep marker's direct-state drill, once the radar shows the match (--blitz-sleep)
                if (_sleep && !_sleepDone && ui != null && s.World.Map == MatchRoom && !s.World.Battle
                    && SleepDrillReady(ui.Blitz.State, ui.Blitz.Shown, s.World.Fading))
                {
                    _sleepDone = true;
                    yield return SleepDrill(ui.Blitz);
                }
                // lane B366: 8-direction keyboard and gamepad probe once a match is running (--blitz-diagonals)
                if (_diagonals && !_diagonalsDone && ui != null && s.World.Map == MatchRoom && !s.World.Battle
                    && SleepDrillReady(ui.Blitz.State, ui.Blitz.Shown, s.World.Fading))
                {
                    _diagonalsDone = true;
                    yield return DiagonalsDrill(host, ui);
                    yield break;
                }
                if (openFor >= ChoiceHoldUpdates / 2 && !_choiceShot && sawMatch)
                {
                    _choiceShot = true;
                    yield return Capture("choice");
                }
                // --blitz-test-line: the bare line drawn once the save's room is in control and settled (no fade, no window)
                if (_testLine != null && !_testLineShown && ui?.Messages is { } tm && s.World.PlayerControl && !s.World.Fading
                    && s.Messages.Count == 0 && now - lastChange > 2)
                {
                    _testLineShown = true;
                    tm.ShowForTest(_testLine, 256, 448, bare: true);
                    Log($"test line drawn bare at 256,448 in room {s.World.Map}");
                    yield return null;
                    yield return null;
                    // lane B216: how it is drawn in the run's look (font, stroke, fill, band, name gap)
                    Log($"bare-style {tm.BareStyleForTest()}");
                    // lane B184: --blitz-cost with a test line measures the frame with the bare line up (main-thread work,
                    // render thread, GPU); run once with --subtitle-background=on and once off for the band's cost
                    if (_costSeconds > 0)
                        yield return MeasureCost(FFXU.Runtime.UI.MessageView.BandWanted() ? "subtitle-band" : "subtitle-clear",
                            host, Math.Min(_costSeconds, 20));
                }
                // the sizes and looks once the radar is up in open play (after the cost window, which they would disturb);
                // with --blitz-sizes-bare, at the first fully drawn bare window instead (subtitles, prompts: any room)
                bool sizesNow = _sizesOnBare
                    ? ui?.Messages is { } mv && mv.BareShownForTest()
                    : inBltz && s.World.Map == MatchRoom && ui?.Blitz is { Shown: true } rb && openFor < 0 && !_costing
                      && (_costSeconds <= 0 || _costInDone) && PlayFor(rb, now) > 3
                      && ui.Messages is { } nm && nm.BareShownForTest();
                if (!_sizesDone && _sizes.Count > 0 && sizesNow)
                {
                    _sizesDone = true;
                    yield return Sizes(host);
                }
                // with --blitz-sizes-bare: one picture per new fully drawn bare line too (the contrast measure's samples)
                if (_sizesOnBare && _bareShots < 24 && key != _bareKey && ui?.Messages is { } bm && bm.BareShownForTest())
                {
                    _bareKey = key;
                    _bareShots++;
                    yield return Capture("bare");
                    // lane B216: the same line again in the other look, as F7 shows it while a line is up
                    yield return OtherLook("bare");
                }
                // the match's cost, measured once beside the play (the radar up, choices still answered); in the match
                // room itself (62), not the tutorial (355), whose event is a bltz one too
                if (_costSeconds > 0 && !_costInDone && IsInMatchRoom(s.World.Map, s.World.Event)
                    && ui?.Blitz is { Shown: true } && openFor < 0)
                {
                    _costInDone = true;
                    StartCoroutine(MeasureCost("match", host, _costSeconds));
                }
                if (openFor < 0) _choiceShot = false;
                if (now >= nextLine)
                {
                    nextLine = now + 1;
                    if (_menus && ui?.Blitz is { } fr && fr.State.Active) Log(FacingLine(fr.State));
                    Log($"tick u{s.Update} map {s.World.Map} ev {s.World.Event} story {s.World.Story} ctl {s.World.PlayerControl}"
                        + $" fade {s.World.Fading} mask 0x{s.Menus.MainMask:x} msgs {s.Messages.Count} fx {PassCounts()}"
                        + (_skipButton ? $" skipbtn {(SkipCutsceneButton.Instance is { IsVisible: true } ? "visible" : "hidden")}"
                            + $" scene {SkipCutsceneButton.InEngineCutscene(s, false, false)}{(Holding(s, now) ? " held" : "")}" : ""));
                    if (ui?.Blitz is { } radar && radar.State.Active) Log(DescribeMatch(radar));
                    if (ui?.Blitz is { } sr && sr.State.Active)
                    {
                        LogSleepChange(sr);
                        if (!_sleep && !_realSleepShot && AsleepNow(sr.State) > 0 && _shots != null)
                        {
                            _realSleepShot = true;
                            yield return Capture("real-sleep");
                        }
                    }
                }
                if (now >= nextShot && (sawMatch || inBltz))
                {
                    nextShot = now + _shotEvery;
                    yield return Capture("t");
                }
                // lane B389: Set Techs menu probe (--blitz-tech-menu) once window 4 opens on msg 33/34
                if (_techMenuProbe && !_techMenuDone && ui != null && s.World.Map == HalftimeRoom
                    && (Showing(s, ui.Blitz.State, TechGrid) ?? Showing(s, ui.Blitz.State, TechGridNext)) != null
                    && ui.Blitz.TechMenu.GridOpen && openFor >= ChoiceHoldUpdates / 2)
                {
                    _techMenuDone = true;
                    yield return TechMenuDrill(host, ui);
                    yield break;
                }
                // answer the game's windows: a choice or a plain waiting window, one Confirm tap at a time
                if (unchecked(s.Update - lastTapUpdate) >= 20 && (openFor < 0 || openFor >= ChoiceHoldUpdates) && !Holding(s, now))
                {
                    // lane B180: the tour's own key in the team menus first (it walks the game's cursor), its pictures
                    int tour = 0;
                    if (_techMenuProbe && !_techMenuDone && ui != null && s.World.Map == HalftimeRoom)
                        tour = TechMenuNavKey(s, ui);
                    else if (_menus && ui != null && s.World.Map == HalftimeRoom && _halftimeVisits == 1)
                    {
                        tour = MenuKey(s, ui, out string? tourShot, out string? tourSized);
                        if (tourShot != null || tourSized != null)
                        {
                            Log($"tour u{s.Update}{MenuLine(s, ui)}");
                            if (tourShot != null) yield return Capture(tourShot);
                            if (tourSized != null && _sizes.Count > 0 && _menuSized.Add(tourSized))
                                yield return Sizes(host, tourSized);
                            lastChange = Time.realtimeSinceStartupAsDouble;
                        }
                    }
                    if (tour == 0 && _markAll && ui != null && s.World.Map == HalftimeRoom && _halftimeVisits == 1)
                        tour = MarkAllKey(s, ui);
                    bool pickedDrill = false;
                    int scan = tour == Hold ? 0 : tour != 0 ? tour : KeyFor(s, ui, _drillPicked ? -1 : _drill, _exhibition, out pickedDrill);
                    if (pickedDrill) { _drillPicked = true; Log($"tutorial: topic {_drill} picked"); }
                    if (scan != 0)
                    {
                        lastTapUpdate = s.Update;
                        host.TapUpdates(scan, 2);
                    }
                }
            }
            if (_probe && sawMatch && sawBltz) { Finish(true, $"probe: room {MatchRoom} seen (bltz event {sawBltz})"); yield break; }
            if (_sizesOnBare && _sizesDone) { Finish(true, $"bare pictures: sizes and {_bareShots} lines"); yield break; }
            Finish(false, $"time out: match room seen {sawMatch}, bltz event {sawBltz}, last {lastKey}");
        }

        /// <summary>The leader's flat distance to <paramref name="goal"/> and its position, for the walk's log lines.</summary>
        private static string LeaderDistance(GameHost host, Vector3 goal)
        {
            if (host.View == null) return "?";
            foreach (var f in host.View.Actors())
            {
                if (!f.Actor.Player) continue;
                Vector3 p = f.Root.Origin;
                float d = new Vector2(p.x - goal.x, p.z - goal.z).magnitude;
                return string.Format(CultureInfo.InvariantCulture, "{0:F1} away at ({1:F1}, {2:F1}, {3:F1})", d, p.x, p.y, p.z);
            }
            return "not found";
        }

        /// <summary>The leader's flat distance to <paramref name="goal"/> (infinity when not found).</summary>
        private static float LeaderDistanceTo(GameHost host, Vector3 goal)
        {
            if (host.View == null) return float.PositiveInfinity;
            foreach (var f in host.View.Actors())
            {
                if (!f.Actor.Player) continue;
                Vector3 p = f.Root.Origin;
                return new Vector2(p.x - goal.x, p.z - goal.z).magnitude;
            }
            return float.PositiveInfinity;
        }

        /// <summary>Shown non-player actors within 12 units of the leader (the walk swerves around them).</summary>
        private static string NearActors(GameHost host)
        {
            var actors = host.View.Actors();
            Vector3 lead = default;
            bool found = false;
            foreach (var f in actors) if (f.Actor.Player) { lead = f.Root.Origin; found = true; break; }
            if (!found) return " ?";
            var b = new StringBuilder();
            foreach (var f in actors)
            {
                if (!f.Shown || f.Actor.Player || f.Actor.Parent >= 0) continue;
                Vector3 p = f.Root.Origin;
                float d = new Vector2(p.x - lead.x, p.z - lead.z).magnitude;
                if (d > 12f) continue;
                b.Append(string.Format(CultureInfo.InvariantCulture, " #{0}@({1:F1}, {2:F1}) {3:F1}", f.Actor.Slot, p.x, p.z, d));
            }
            return b.Length == 0 ? " none" : b.ToString();
        }

        private static string Corners(ClickToMoveController ctrl)
        {
            var b = new StringBuilder();
            for (int i = 0; i < ctrl.WaypointCount; i++)
            {
                Vector3 w = ctrl.Waypoint(i);
                b.Append(string.Format(CultureInfo.InvariantCulture, " ({0:F1}, {1:F1}, {2:F1})", w.x, w.y, w.z));
            }
            return b.Length == 0 ? "none" : b.ToString();
        }

        /// <summary>
        /// Walks to the room's talk target for <paramref name="point"/>'s worker with click-to-move (its walk mesh path and its
        /// own Confirm on arrival), then taps Confirm once more if the game still gives control. A point without a worker
        /// (<see cref="StoryPoint.IsPoint"/>) is walked to itself, and Confirm is tapped there.
        /// </summary>
        private IEnumerator Talk(GameHost host, Snapshot s0, StoryPoint point)
        {
            _talking = true;
            try
            {
                var ctrl = ClickToMoveController.Instance;
                if (ctrl == null) { Log($"talk {point}: no click-to-move"); yield break; }
                ctrl.WarmUpNow();
                double until = Time.realtimeSinceStartupAsDouble + 10;
                while (!ctrl.HasNav && Time.realtimeSinceStartupAsDouble < until) { yield return null; ctrl.WarmUpNow(); }
                if (point.IsPoint)
                {
                    // Walk to the point, then press Confirm there (lane B167): a type-3 worker such as lchb13's worker 33
                    // runs its entry 2 on a talk (the type's default table: talk 2, touch 5), not on entry, so the
                    // scene starts only when the player confirms in its range. Click-to-move steers once per
                    // drawn frame and its stuck timer is wall-clock, so on a loaded box (x-left at 0.7 fps, x-boss at
                    // 2.5) a sped-up game overshoots between corrections: walk at x1, restart a walk that stops short,
                    // and bound the step by game updates (about 60 s of game time), not seconds.
                    Vector3 goal = FFXU.Runtime.RoomMap.MapData.World(point.Game.x, point.Game.y, point.Game.z);
                    int story0 = s0.World.Story, walks = 0;
                    double speed0 = host.Game!.Speed;
                    if (Math.Abs(speed0 - 1) > 0.01) host.Game.SetSpeed(1);
                    uint u0 = s0.Update, lastTrace = s0.Update;
                    int lastCorner = -1, heldTraces = 0, confirms = 0;
                    try
                    {
                        while (walks < 60 && host.View.Current is { World: { PlayerControl: true } } cur
                               && cur.World.Map == point.Map && cur.World.Story == story0
                               && unchecked(cur.Update - u0) < 1800)
                        {
                            if (!ctrl.IsWalking && walks > 0 && ctrl.LastStopReason == WalkCancelReason.Arrived
                                && confirms < 6 && LeaderDistanceTo(host, goal) < 8f)
                            {
                                // arrived in range: Confirm, as a player talks to the trigger, then give the game a moment
                                confirms++;
                                host.TapUpdates(ConfirmScan, 2);
                                Log($"talk {point}: Confirm {confirms} leader {LeaderDistance(host, goal)}");
                                uint tapped = cur.Update;
                                while (host.View.Current is { } w && unchecked(w.Update - tapped) < 30) yield return null;
                                continue;
                            }
                            if (!ctrl.IsWalking)
                            {
                                bool walking = ctrl.StartWalkToWorldPoint(goal);
                                walks++;
                                if (walks == 1 || walks % 10 == 0 || !walking)
                                    Log($"talk {point}: walk {walks} to {goal:F1} {(walking ? "started" : "refused")}"
                                        + $" leader {LeaderDistance(host, goal)}");
                                if (!walking) yield break;
                                if (walks == 1) Log($"talk {point}: path {Corners(ctrl)}");
                            }
                            else if (unchecked(cur.Update - lastTrace) >= 60)
                            {
                                lastTrace = cur.Update;
                                int corner = ctrl.WaypointIndex;
                                Log($"talk {point}: u{unchecked(cur.Update - u0)} corner {corner}/{ctrl.WaypointCount}"
                                    + $" leader {LeaderDistance(host, goal)} near{NearActors(host)}");
                                // Held off a corner (an actor or a wall edge keeps the leader swinging, never stuck):
                                // walk straight to the next corner, then path again from there.
                                if (corner == lastCorner && ++heldTraces >= 3 && corner + 1 < ctrl.WaypointCount)
                                {
                                    Vector3 next = ctrl.Waypoint(corner + 1);
                                    ctrl.StopWalk(WalkCancelReason.Stuck);
                                    bool skip = ctrl.StartWalkToWorldPoint(next);
                                    walks++;
                                    heldTraces = 0;
                                    Log($"talk {point}: held at corner {corner}; walk {walks} to the next corner {next:F1}"
                                        + $" {(skip ? "started" : "refused")}, path {Corners(ctrl)}");
                                }
                                else if (corner != lastCorner) { lastCorner = corner; heldTraces = 0; }
                            }
                            yield return null;
                        }
                    }
                    finally
                    {
                        if (Math.Abs(speed0 - 1) > 0.01) host.Game.SetSpeed(speed0);
                    }
                    if (ctrl.IsWalking) ctrl.StopWalk(WalkCancelReason.Stuck);
                    Log($"talk {point}: {walks} walk(s), {confirms} Confirm(s), last {ctrl.LastStopReason}, story {host.View.Current?.World.Story}"
                        + $" ctl {host.View.Current?.World.PlayerControl} leader {LeaderDistance(host, goal)}");
                    yield break;
                }
                int worker = point.Worker;
                FFXU.Interop.TalkTargetInfo target = default;
                bool found = false;
                for (int i = 0; i < ctrl.TalkTargetCount; i++)
                {
                    var t = ctrl.GetTalkTarget(i);
                    if (t.WorkerId == worker) { target = t; found = true; break; }
                }
                if (!found)
                {
                    var b = new StringBuilder();
                    for (int i = 0; i < ctrl.TalkTargetCount; i++) b.Append(' ').Append(ctrl.GetTalkTarget(i).WorkerId);
                    Log($"talk {s0.World.Map}:{worker}: not a talk target now (targets:{b})");
                    yield break;
                }
                bool started = ctrl.StartWalkToTalkTarget(target);
                Log($"talk {s0.World.Map}:{worker}: walk {(started ? "started" : "refused")} type {target.WorkerType} reach {target.Reach:F1}");
                if (!started) yield break;
                until = Time.realtimeSinceStartupAsDouble + 30;
                while (ctrl.IsWalking && Time.realtimeSinceStartupAsDouble < until) yield return null;
                if (ctrl.IsWalking) ctrl.StopWalk(WalkCancelReason.Stuck);
                Log($"talk {s0.World.Map}:{worker}: walk ended {ctrl.LastStopReason} confirms {ctrl.ConfirmsSent} story {host.View.Current?.World.Story}");
                yield return new WaitForSeconds(1f);
                if (host.View.Current is { } s1 && s1.World.PlayerControl && s1.World.Story == s0.World.Story)
                {
                    host.TapUpdates(ConfirmScan, 2);
                    Log($"talk {s0.World.Map}:{worker}: Confirm");
                }
            }
            finally { _talking = false; }
        }

        private const int ChoiceHoldUpdates = 15;
        private readonly FFXU.Interop.MessageWindows _frames = new();
        private uint _choiceSince;
        private string? _choiceText;
        private bool _choiceShot;

        /// <summary>Updates the open choice window (state 2) has been open with its text, -1 none.</summary>
        private static int ChoiceOpenFor(Snapshot s, ref uint since, ref string? text, Ui? ui)
        {
            foreach (var m in s.Messages)
            {
                if (m.State != 2 || m.Choice < 0 || (m.Flags >> 8) == 0) continue;
                string t = ui?.GameText is { } g ? g.Message(s, m) : m.Window.ToString(CultureInfo.InvariantCulture);
                if (t != text) { text = t; since = s.Update; }
                return (int)unchecked(s.Update - since);
            }
            text = null;
            return -1;
        }

        // the effect capture's draws by pass (Main, Dtt, AfterPost, Ui2d, Undrawn): where the game's 2D sprites go
        private static string PassCounts()
        {
            var frame = FFXU.Runtime.Effects.EffectsRuntime.Instance?.Draw?.Capture;
            if (frame == null) return "-";
            Span<int> n = stackalloc int[5];
            foreach (var d in frame.Draws)
                if (d.Pass >= 0 && d.Pass < 5) n[d.Pass]++;
            return $"{n[0]}/{n[1]}/{n[2]}/{n[3]}/{n[4]}";
        }

        private const int DownScan = 0xd0, UpScan = 0xc8, TriangleScan = 0x2f;

        /// <summary>
        /// Navigates <c>bltz0200</c>'s stadium menu (msg 0/1 -> row 2 Exhibition) and opponent list (msg 8 ->
        /// <paramref name="team"/>, e.g. 2 = Al Bhed Psyches) when <c>--blitz-exhibition=TEAM</c> is set.
        /// </summary>
        internal static int ExhibitionKey(int msg, int choice, int rows, int team)
        {
            if (team < 0 || choice < 0) return 0;
            if ((msg == 0 || msg == 1) && rows >= 3)
                return choice < 2 ? DownScan : choice > 2 ? UpScan : ConfirmScan;
            if (msg == 8 && team < rows)
                return choice < team ? DownScan : choice > team ? UpScan : ConfirmScan;
            return 0;
        }

        // The key the game waits for: in the tutorial's topic list (bltz0005, the last row ends it) the drill's row
        // once, then the last row; a "press [V]" prompt gets Triangle (V); any other choice or waiting window Confirm.
        private static int KeyFor(Snapshot s, Ui? ui, int drill, int exhibition, out bool pickedDrill)
        {
            pickedDrill = false;
            bool tutorial = s.World.Event.IndexOf("bltz0005", StringComparison.Ordinal) >= 0;
            foreach (var m in s.Messages)
            {
                if (m.State != 2) continue;
                int rows = (int)(m.Flags >> 8);
                if (exhibition >= 0 && ui?.Blitz.State is { SetUp: true } setup)
                {
                    int exKey = ExhibitionKey(setup.MessageIn(m.Window), m.Choice, rows, exhibition);
                    if (exKey != 0) return exKey;
                }
                if (tutorial && m.Choice >= 0 && rows > 4)
                {
                    // one topic first (its drill shows the swimmers), then the last row
                    int target = drill > 0 && drill < rows - 1 ? drill : rows - 1;
                    if (m.Choice < target) return DownScan;
                    if (m.Choice > target) return UpScan;
                    pickedDrill = target != rows - 1;
                    return ConfirmScan;
                }
                string text = ui?.GameText is { } t ? MessageView.Clean(t.Message(s, m)) : "";
                if (text.IndexOf("[V]", StringComparison.Ordinal) >= 0) return TriangleScan;
                // the half-time / set-up menu (room 347, bltz0200: "ability setting, the six players, OK"): Down to OK,
                // else Confirm opens a player's ability list again and again
                string trimmed = text.TrimEnd();
                if (m.Choice >= 0 && rows > 2 && m.Choice < rows - 1
                    && (IsTeamList(ui, m) || trimmed.EndsWith("ＯＫ", StringComparison.Ordinal)
                        || trimmed.EndsWith("OK", StringComparison.Ordinal)))
                    return DownScan;
            }
            // the result screens (room 212, bltz0201) wait for a button with no waiting window: Confirm moves them on
            return WantsConfirm(s) || s.World.Map == ResultRoom ? ConfirmScan : 0;
        }

        // lane B283: the half-time team lists (Set Techs, Set Mark) by the game's message number, in every language: their
        // last row leaves the list ("Done" in English, not "OK"), any other row opens a player's grid again and again
        private static bool IsTeamList(Ui? ui, Message m)
        {
            if (ui?.Blitz.State is not { SetUp: true } state) return false;
            int msg = state.MessageIn(m.Window);
            return msg == SetTechsList || msg == SetMarkList;
        }

        private static bool WantsConfirm(Snapshot s)
        {
            foreach (var m in s.Messages)
            {
                if (m.State != 2) continue;
                if (m.Choice >= 0 && (m.Flags >> 8) > 0) return true;
                if ((m.Mode & 0x10) != 0) return true;
            }
            return false;
        }

        private static string Describe(Snapshot s, Ui? ui, FFXU.Interop.MessageWindows? frames)
        {
            var b = new StringBuilder();
            b.Append("map ").Append(s.World.Map).Append(" ev ").Append(s.World.Event);
            foreach (var m in s.Messages)
            {
                if (m.State == 0) continue;
                b.Append(" | w").Append(m.Window).Append(" st").Append(m.State).Append(" mode 0x").Append(m.Mode.ToString("x"))
                    .Append(" at ").Append(m.X).Append(',').Append(m.Y);
                if (frames != null && m.Window < FFXU.Interop.MessageWindows.Count && frames.Frames[m.Window].Known)
                    b.Append(" a").Append(frames.Frames[m.Window].Anchor).Append(" k").Append(frames.Frames[m.Window].Kind);
                if (m.Choice >= 0 && (m.Flags >> 8) > 0)
                    b.Append(" choice ").Append(m.Choice).Append('/').Append(m.Flags >> 8);
                string text = ui?.GameText is { } t ? MessageView.Clean(t.Message(s, m)) : "";
                text = text.Replace('\n', ' ');
                if (text.Length > 90) text = text.Substring(0, 90);
                b.Append(" \"").Append(text).Append('"');
            }
            return b.ToString();
        }

        private IEnumerator Capture(string tag)
        {
            if (_shots == null) yield break;
            string path = Path.Combine(_shots, $"{_shot++:D3}-{tag}.png");
            // lane B154: a bare line's picture and its glyph-free twin are one frozen frame: the game held still across
            // both (a twin taken while the game ran showed the line closing, its band gone, and measured 3.13:1)
            var mv = Ui.Instance?.Messages;
            bool bareNow = mv != null && mv.BareBoxesForTest().Length > 0;
            var host = bareNow ? GameHost.Instance : null;
            bool held = host != null && host.HoldPause(this, true);
            try
            {
                if (held) { yield return null; yield return null; }
                yield return new WaitForEndOfFrame();
                // only a fully open line counts as a sample (one fading in or out is not what the player reads)
                string bare = mv != null && mv.BareShownForTest() ? mv.BareBoxesForTest() : "";
                if (!Shoot(path)) yield break;
                Log($"picture {path}" + (bare.Length > 0 ? $" bare {bare}" : ""));
                // lane B216: how the line is drawn in the look of the picture (font, stroke, fill, band, name gap)
                if (bare.Length > 0 && mv != null) Log($"bare-style {mv.BareStyleForTest()}");
                if (bare.Length == 0 || mv == null) yield break;
                // the same frame without the glyphs (band kept): the contrast measure's true background
                string under = Path.ChangeExtension(path, null) + "-under.png";
                mv.HideBareTextForTest(true);
                try
                {
                    yield return null;
                    yield return new WaitForEndOfFrame();
                    if (!Shoot(under)) yield break;
                }
                finally { mv.HideBareTextForTest(false); }
                if (mv.BareBoxesForTest() != bare || !mv.BareShownForTest())
                {
                    File.Delete(under);
                    Log($"backdrop {under} dropped: the line moved or closed between the two frames");
                }
                else Log($"backdrop {under}");
            }
            finally
            {
                if (held) host!.HoldPause(this, false);
            }
        }

        /// <summary>
        /// Lane B216: the line just pictured, held still, in the other look (what F7 shows while a line is up): its style
        /// line, a picture <c>NNN-TAG-LOOK.png</c> and its glyph-free twin, then the look as it was. Nothing with a
        /// pinned look, without a picture folder, or when the line has closed since.
        /// </summary>
        private IEnumerator OtherLook(string tag)
        {
            if (_shots == null || !FFXU.Runtime.Looks.LiveLook.Switchable) yield break;
            var mv = Ui.Instance?.Messages;
            var host = GameHost.Instance;
            if (mv == null || host == null || !mv.BareShownForTest()) yield break;
            bool classic0 = FFXU.Runtime.Looks.LiveLook.Classic;
            bool held = host.HoldPause(this, true);
            try
            {
                if (held) { yield return null; yield return null; }
                FFXU.Runtime.Looks.LiveLook.Set(!classic0, "blitz self-test");
                for (int i = 0; i < 20; i++) yield return null;
                yield return new WaitForSeconds(0.5f);
                string look = FFXU.Runtime.Looks.LiveLook.Classic ? "classic" : "remastered";
                if (!mv.BareShownForTest()) { Log($"other-look {look}: the line closed before its picture"); yield break; }
                Log($"bare-style {mv.BareStyleForTest()}");
                yield return new WaitForEndOfFrame();
                string path = Path.Combine(_shots, $"{_shot++:D3}-{tag}-{look}.png");
                if (!Shoot(path)) yield break;
                Log($"picture {path} (F7: the same line in the other look)");
                // and the same frame without the glyphs (as Capture keeps for the run's own look), so the two looks'
                // glyph masks can be counted against each other without a picture being opened
                string under = Path.ChangeExtension(path, null) + "-under.png";
                mv.HideBareTextForTest(true);
                try
                {
                    yield return null;
                    yield return new WaitForEndOfFrame();
                    if (Shoot(under)) Log($"backdrop {under}");
                }
                finally { mv.HideBareTextForTest(false); }
            }
            finally
            {
                FFXU.Runtime.Looks.LiveLook.Set(classic0, "blitz self-test");
                if (held) host!.HoldPause(this, false);
            }
            yield return null;
        }

        private static bool Shoot(string path)
        {
            Texture2D? tex = null, rgb = null;
            try
            {
                tex = ScreenCapture.CaptureScreenshotAsTexture();
                rgb = new Texture2D(tex.width, tex.height, TextureFormat.RGB24, false);
                rgb.SetPixels32(tex.GetPixels32());
                rgb.Apply();
                File.WriteAllBytes(path, rgb.EncodeToPNG());
                return true;
            }
            finally
            {
                if (tex != null) Destroy(tex);
                if (rgb != null) Destroy(rgb);
            }
        }

        // lane B154: the size pictures wait for open play: the swimmers placed (a radar of only the ball and goals at the
        // match's first frame proved nothing) and held a few seconds, so the name tags beside the stat rows are drawn
        private double _playSince = -1;
        private double PlayFor(FFXU.Runtime.UI.Blitz.BlitzRadar radar, double now)
        {
            if (radar.PlayersForTest() < 8) { _playSince = -1; return 0; }
            if (_playSince < 0) _playSince = now;
            return now - _playSince;
        }

        /// <summary>
        /// With the game held on a choice window: a picture at each <c>--blitz-sizes</c> size in both looks, then the window
        /// and the look as they were.
        /// </summary>
        private IEnumerator Sizes(GameHost host, string where = "")
        {
            int w0 = Screen.width, h0 = Screen.height;
            bool classic0 = FFXU.Runtime.Looks.LiveLook.Classic;
            host.HoldPause(this, true);
            try
            {
                foreach (var size in _sizes)
                {
                    Screen.SetResolution(size.x, size.y, FullScreenMode.Windowed);
                    double since = Time.realtimeSinceStartupAsDouble;
                    bool asked = false;
                    while (Screen.width != size.x || Screen.height != size.y)
                    {
                        double t = Time.realtimeSinceStartupAsDouble - since;
                        if (!asked && t > 1)
                        {
                            asked = true;
                            using var x = WindowX11.Open();
                            x?.ManagerResize(size.x, size.y);
                        }
                        if (t > 3) break;
                        yield return null;
                    }
                    foreach (bool classic in new[] { false, true })
                    {
                        bool switched = FFXU.Runtime.Looks.LiveLook.Classic == classic
                            || FFXU.Runtime.Looks.LiveLook.Set(classic, "blitz self-test");
                        for (int i = 0; i < 20; i++) yield return null;
                        yield return new WaitForSeconds(0.5f);
                        string look = FFXU.Runtime.Looks.LiveLook.Classic ? "classic" : "remastered";
                        Log($"size{where} {Screen.width}x{Screen.height} (asked {size.x}x{size.y}) look {look}{(switched ? "" : " (refused)")}"
                            + $" radar {(Ui.Instance?.Blitz?.Box.worldBound.ToString() ?? "-")}");
                        yield return Capture($"size{where}-{Screen.width}x{Screen.height}-{look}");
                    }
                }
            }
            finally
            {
                FFXU.Runtime.Looks.LiveLook.Set(classic0, "blitz self-test");
                Screen.SetResolution(w0, h0, FullScreenMode.Windowed);
                host.HoldPause(this, false);
            }
            // the same sizes with the game running (lead 02:4x): a resize between game updates, then a picture once the
            // game has drawn a few updates at the new size, in the look the run is in (the tags must follow live too)
            foreach (var size in _sizes)
            {
                Screen.SetResolution(size.x, size.y, FullScreenMode.Windowed);
                double since = Time.realtimeSinceStartupAsDouble;
                bool asked = false;
                while (Screen.width != size.x || Screen.height != size.y)
                {
                    double t = Time.realtimeSinceStartupAsDouble - since;
                    if (!asked && t > 1)
                    {
                        asked = true;
                        using var x = WindowX11.Open();
                        x?.ManagerResize(size.x, size.y);
                    }
                    if (t > 3) break;
                    yield return null;
                }
                uint u0 = host.View.Current?.Update ?? 0;
                double wait = Time.realtimeSinceStartupAsDouble;
                while ((host.View.Current?.Update ?? 0) < u0 + 4 && Time.realtimeSinceStartupAsDouble - wait < 3) yield return null;
                string look = FFXU.Runtime.Looks.LiveLook.Classic ? "classic" : "remastered";
                Log($"size {Screen.width}x{Screen.height} (asked {size.x}x{size.y}) running look {look}");
                yield return Capture($"size{where}-{Screen.width}x{Screen.height}-{look}-running");
            }
            Screen.SetResolution(w0, h0, FullScreenMode.Windowed);
        }

        /// <summary>
        /// Frame cost over <paramref name="seconds"/>, uncapped: the main thread's work (less the wait for present), the
        /// render thread, the GPU, and the radar's own time (its render and its plot), as mean / p95 / p99.
        /// </summary>
        private IEnumerator MeasureCost(string label, GameHost host, double seconds)
        {
            if (_costing) yield break;
            _costing = true;
            int cap = Application.targetFrameRate, vsync = QualitySettings.vSyncCount;
            Application.targetFrameRate = -1;
            QualitySettings.vSyncCount = 0;
            for (int i = 0; i < 30; i++) yield return null;
            var work = new List<double>(8192);
            var render = new List<double>(8192);
            var gpu = new List<double>(8192);
            var radar = new List<double>(8192);
            long radarTicks = 0;
            FFXU.Runtime.UI.Blitz.BlitzRadar.RenderCost = t => radarTicks += t;
            var main = Unity.Profiling.ProfilerRecorder.StartNew(Unity.Profiling.ProfilerCategory.Internal, "Main Thread", 4);
            var wait = Unity.Profiling.ProfilerRecorder.StartNew(Unity.Profiling.ProfilerCategory.Render, "Gfx.WaitForPresentOnGfxThread", 4);
            var rt = Unity.Profiling.ProfilerRecorder.StartNew(Unity.Profiling.ProfilerCategory.Render, "CPU Render Thread Frame Time", 4);
            var gp = Unity.Profiling.ProfilerRecorder.StartNew(Unity.Profiling.ProfilerCategory.Render, "GPU Frame Time", 4);
            int frames = 0, shown = 0;
            // lane B216: the managed bytes a frame allocates, from the shared counter, beside the times
            bool gcKnown = AllocCounter.Available;
            long gcLast = AllocCounter.TotalBytes(), gcBytes = 0;
            double until = Time.realtimeSinceStartupAsDouble + seconds;
            yield return null;
            radarTicks = 0;
            while (Time.realtimeSinceStartupAsDouble < until && !_done)
            {
                yield return null;
                frames++;
                if (Ui.Instance?.Blitz is { Shown: true }) shown++;
                if (main.Valid && main.Count > 0) work.Add(Math.Max(0, main.LastValue - (wait.Valid ? wait.LastValue : 0)) * 1e-6);
                if (rt.Valid && rt.Count > 0 && rt.LastValue > 0) render.Add(rt.LastValue * 1e-6);
                if (gp.Valid && gp.Count > 0 && gp.LastValue > 0) gpu.Add(gp.LastValue * 1e-6);
                if (gcKnown)
                {
                    long allocated = AllocCounter.TotalBytes();
                    if (allocated >= gcLast) { gcBytes += allocated - gcLast; gcLast = allocated; } else gcKnown = false;
                }
                radar.Add(radarTicks * 1000.0 / System.Diagnostics.Stopwatch.Frequency);
                radarTicks = 0;
            }
            FFXU.Runtime.UI.Blitz.BlitzRadar.RenderCost = null;
            main.Dispose(); wait.Dispose(); rt.Dispose(); gp.Dispose();
            Application.targetFrameRate = cap; QualitySettings.vSyncCount = vsync;
            Log($"cost {label} frames={frames} radar-shown={shown} map {host.View.Current?.World.Map} "
                + $"main-work {Dist(work)} render {Dist(render)} gpu {Dist(gpu)} radar {Dist(radar)}"
                + (gcKnown ? $" gc {(frames > 0 ? gcBytes / (double)frames : 0):F0} B/frame ({gcBytes} B)" : " " + AllocCounter.NotMeasurable));
            _costing = false;
        }

        private static string Dist(List<double> v)
        {
            if (v.Count == 0) return "n/a";
            v.Sort();
            double sum = 0;
            foreach (var x in v) sum += x;
            double At(double r) => v[Math.Max(0, (int)Math.Ceiling(r * v.Count) - 1)];
            return string.Format(CultureInfo.InvariantCulture, "mean {0:F4} p95 {1:F4} p99 {2:F4} ms (n={3})",
                sum / v.Count, At(.95), At(.99), v.Count);
        }

        /// <summary>The native match record in one line: score, clock, holder, decisions, four swimmers, stats.</summary>
        private static string DescribeMatch(FFXU.Runtime.UI.Blitz.BlitzRadar radar)
        {
            var m = radar.State;
            var b = new System.Text.StringBuilder(256);
            b.Append("match ").Append(m.ScoreA).Append('-').Append(m.ScoreB)
                .Append(" clock ").Append(m.Clock).Append('/').Append(m.HalfLength).Append(" left ").Append(m.SecondsLeft)
                .Append(" holder ").Append(m.Holder).Append(" base ").Append(m.SlotBase).Append(" flags 0x").Append(m.Flags.ToString("x"))
                .Append(" move ").Append(m.Movement).Append(" met ").Append(m.Met)
                .Append(" bt ").Append(m.Breakthrough).Append(" act ").Append(m.Action).Append(" pass ").Append(m.PassTo)
                .Append(" aim ").Append(m.AimX).Append(',').Append(m.AimY).Append(" keeper ").Append(m.Keeper)
                .Append(" mask 0x").Append(m.SlotMask.ToString("x4")).Append(" shown ").Append(radar.Shown);
            b.Append(" ball ").Append(m.BallX.ToString("0")).Append(',').Append(m.BallY.ToString("0")).Append(',').Append(m.BallZ.ToString("0"));
            foreach (int i in new[] { 0, 4, 5, 8, 13 })
                b.Append(" s").Append(i).Append(' ').Append(m.X[i].ToString("0")).Append(',').Append(m.Y[i].ToString("0"))
                    .Append(',').Append(m.Z[i].ToString("0"));
            for (int st = 0; st < FFXU.Runtime.UI.Blitz.BlitzState.Stats; st++)
                b.Append(" st").Append(st).Append(' ').Append(m.StatOf(st, 0)).Append('/').Append(m.StatOf(st, 8));
            // lane B283: the record's Tech Copy counts (chances/presses/copied/missed, state bits, the window's half)
            b.Append(" techcopy ").Append(m.TechCopyChances).Append('/').Append(m.TechCopyPresses).Append('/')
                .Append(m.TechCopyCopied).Append('/').Append(m.TechCopyMissed).Append(" 0x").Append(m.TechCopyFlags.ToString("x"))
                .Append(" h").Append(m.TechCopyPhase);
            // lane B362: who is asleep, only while someone is
            for (int i = 0; i < FFXU.Runtime.UI.Blitz.BlitzState.Slots; i++)
                if (Placed(m, i) && m.Asleep(i)) b.Append(" asleep s").Append(i).Append('=').Append(m.Sleep[i]);
            return b.ToString();
        }

        private static bool Placed(FFXU.Runtime.UI.Blitz.BlitzState s, int i) =>
            FFXU.Runtime.UI.Blitz.BlitzRadar.Drawn(i) && s.HasSlot(i);

        private static int PlacedCount(FFXU.Runtime.UI.Blitz.BlitzState s)
        {
            int n = 0;
            for (int i = 0; i < FFXU.Runtime.UI.Blitz.BlitzState.Slots; i++)
                if (Placed(s, i)) n++;
            return n;
        }

        private static bool Ours(FFXU.Runtime.UI.Blitz.BlitzRadar radar, int i) =>
            FFXU.Runtime.UI.Blitz.BlitzRadar.IsOurs(i, radar.State.Tutorial, radar.PlayerIsTeamB);

        private static string Look() => FFXU.Runtime.Looks.LiveLook.Classic ? "classic" : "remastered";

        private static string Hex(byte v) => v.ToString("x2", CultureInfo.InvariantCulture);

        /// <summary>
        /// Every placed swimmer's sleep state and marker colour, as text: slot, team (o ours, t theirs), <c>Z</c>
        /// and his ticks while asleep, then the colour.
        /// </summary>
        private static string SleepLine(FFXU.Runtime.UI.Blitz.BlitzRadar radar)
        {
            var s = radar.State;
            var b = new StringBuilder(256);
            for (int i = 0; i < FFXU.Runtime.UI.Blitz.BlitzState.Slots; i++)
            {
                if (!Placed(s, i)) continue;
                var c = FFXU.Runtime.UI.Blitz.BlitzRadar.MarkerColour(Ours(radar, i), s.Asleep(i));
                b.Append(' ').Append(i).Append(Ours(radar, i) ? "o" : "t").Append(s.Asleep(i) ? "Z" : "-");
                if (s.Asleep(i)) b.Append(s.Sleep[i].ToString(CultureInfo.InvariantCulture));
                b.Append(Hex(c.r)).Append(Hex(c.g)).Append(Hex(c.b));
            }
            return b.ToString();
        }

        /// <summary>
        /// Lane B362, while a match runs: a line whenever the game puts a swimmer to sleep or wakes him (a sleep tech
        /// landing), naming each swimmer asleep now and his ticks. The swimmers are watched, not the ticks.
        /// </summary>
        private void LogSleepChange(FFXU.Runtime.UI.Blitz.BlitzRadar radar)
        {
            var s = radar.State;
            var set = new StringBuilder(32);
            var now = new StringBuilder(64);
            for (int i = 0; i < FFXU.Runtime.UI.Blitz.BlitzState.Slots; i++)
                if (Placed(s, i) && s.Asleep(i))
                {
                    set.Append(' ').Append(i);
                    now.Append(' ').Append(i).Append(Ours(radar, i) ? "o" : "t").Append(':')
                        .Append(s.Sleep[i].ToString(CultureInfo.InvariantCulture));
                }
            string who = set.ToString();
            if (who == _asleepKey) return;
            Log(who.Length == 0 ? "sleep change: none asleep" : "sleep change: asleep now (slot, team, ticks):" + now);
            _asleepKey = who;
        }

        /// <summary>
        /// Waits for the radar to show a game update decoded since now (the drill's, or the game's own after it); with
        /// <paramref name="asleep"/>, one where a swimmer reads asleep.
        /// </summary>
        private static IEnumerator SleepSettled(FFXU.Runtime.UI.Blitz.BlitzRadar radar, bool asleep)
        {
            uint update = radar.State.Update;
            for (int i = 0; i < 900; i++)
            {
                yield return null;
                if (radar.State.Active && radar.State.Update != update && (!asleep || AsleepNow(radar.State) > 0))
                    break;
            }
            yield return new WaitForEndOfFrame();
        }

        private static int AsleepNow(FFXU.Runtime.UI.Blitz.BlitzState s)
        {
            int n = 0;
            for (int i = 0; i < FFXU.Runtime.UI.Blitz.BlitzState.Slots; i++)
                if (s.Asleep(i)) n++;
            return n;
        }

        /// <summary>
        /// Whether the match has settled enough for the sleep drill's screenshots and marker check: the radar is shown,
        /// the screen is not fading, the script has initialized the half length, all 12 swimmers are placed, and field
        /// swimmers have spread out from the pre-kickoff origin stack.
        /// </summary>
        internal static bool SleepDrillReady(FFXU.Runtime.UI.Blitz.BlitzState state, bool radarShown, bool fading)
        {
            if (state == null || !state.Active || state.Tutorial || !radarShown || fading
                || state.HalfLength <= 0 || PlacedCount(state) < 12)
                return false;
            float minX = float.PositiveInfinity, maxX = float.NegativeInfinity;
            float minZ = float.PositiveInfinity, maxZ = float.NegativeInfinity;
            int field = 0;
            for (int i = 0; i <= 12; i++)
            {
                if ((i > 4 && i < 8) || !Placed(state, i)) continue;
                field++;
                float x = state.X[i], z = state.Z[i];
                if (x < minX) minX = x;
                if (x > maxX) maxX = x;
                if (z < minZ) minZ = z;
                if (z > maxZ) maxZ = z;
            }
            return field >= 8 && Math.Max(maxX - minX, maxZ - minZ) >= 150f;
        }

        private static int PickTeamFieldSlot(FFXU.Runtime.UI.Blitz.BlitzState state, int first, int last)
        {
            int best = -1;
            bool bestNonHolder = false;
            float bestClearance = -1f;
            for (int i = first; i <= last; i++)
            {
                if (!Placed(state, i)) continue;
                bool nonHolder = i != state.Holder;
                float minDistSq = float.PositiveInfinity;
                for (int j = 0; j < FFXU.Runtime.UI.Blitz.BlitzState.Slots; j++)
                {
                    if (j == i || !Placed(state, j)) continue;
                    float dx = state.X[i] - state.X[j], dz = state.Z[i] - state.Z[j];
                    float d2 = dx * dx + dz * dz;
                    if (d2 < minDistSq) minDistSq = d2;
                }
                if (best < 0 || (nonHolder && !bestNonHolder)
                    || (nonHolder == bestNonHolder && minDistSq > bestClearance))
                {
                    best = i;
                    bestNonHolder = nonHolder;
                    bestClearance = minDistSq;
                }
            }
            return best;
        }

        /// <summary>
        /// Picks three live swimmers (one of ours, one of theirs, and a keeper) for the sleep drill, preferring
        /// non-holders with the largest clearance from other swimmers so their darkened markers and arrows are clear.
        /// </summary>
        internal static int[] PickSleepDrillSlots(FFXU.Runtime.UI.Blitz.BlitzState state)
        {
            int ours = PickTeamFieldSlot(state, 0, 4);
            int theirs = PickTeamFieldSlot(state, 8, 12);
            int keeper = state.HasSlot(5) ? 5 : state.HasSlot(13) ? 13 : -1;
            var slots = new List<int>();
            if (ours >= 0) slots.Add(ours);
            if (theirs >= 0) slots.Add(theirs);
            if (keeper >= 0) slots.Add(keeper);
            return slots.ToArray();
        }

        private static int[] AsleepSlots(FFXU.Runtime.UI.Blitz.BlitzState s)
        {
            var list = new List<int>();
            for (int i = 0; i < FFXU.Runtime.UI.Blitz.BlitzState.Slots; i++)
                if (Placed(s, i) && s.Asleep(i)) list.Add(i);
            return list.ToArray();
        }

        private static int[] UnionSlots(int[] a, int[] b)
        {
            var list = new List<int>(a.Length + b.Length);
            foreach (int x in a) if (!list.Contains(x)) list.Add(x);
            foreach (int x in b) if (!list.Contains(x)) list.Add(x);
            return list.ToArray();
        }

        /// <summary>What is wrong with the markers now: a drill swimmer's is darkened, no other swimmer's is.</summary>
        internal static string SleepWrong(FFXU.Runtime.UI.Blitz.BlitzState state, bool playerIsTeamB, int[] drill)
        {
            var b = new StringBuilder(64);
            for (int i = 0; i < FFXU.Runtime.UI.Blitz.BlitzState.Slots; i++)
            {
                if (!Placed(state, i)) continue;
                bool asleep = Array.IndexOf(drill, i) >= 0;
                bool ours = FFXU.Runtime.UI.Blitz.BlitzRadar.IsOurs(i, state.Tutorial, playerIsTeamB);
                var shown = FFXU.Runtime.UI.Blitz.BlitzRadar.MarkerColour(ours, state.Asleep(i));
                var want = FFXU.Runtime.UI.Blitz.BlitzRadar.MarkerColour(ours, asleep);
                if (!shown.Equals(want)) b.Append(" s").Append(i).Append(asleep ? " not darkened" : " darkened");
            }
            return b.ToString();
        }

        private static string SleepWrong(FFXU.Runtime.UI.Blitz.BlitzRadar radar, int[] drill) =>
            SleepWrong(radar.State, radar.PlayerIsTeamB, drill);

        /// <summary>What is wrong with the markers after clearing the drill override (all drill slots back to awake).</summary>
        internal static string SleepAfterWrong(FFXU.Runtime.UI.Blitz.BlitzState state, bool playerIsTeamB, int[] beforeAsleep) =>
            SleepWrong(state, playerIsTeamB, beforeAsleep);

        private IEnumerator SleepPicture(string tag = "sleep")
        {
            if (_shots == null) yield break;
            string path = Path.Combine(_shots, $"{_shot++:D3}-{tag}-{Look()}.png");
            if (Shoot(path)) Log($"picture {path} (the sleep drill)");
        }

        /// <summary>
        /// Lane B362 (--blitz-sleep): the sleep marker's direct-state drill, once the radar shows a match, so a run
        /// needn't land a sleep tech. Three swimmers of the live match (one of ours, one of theirs and a keeper) are
        /// drawn asleep for a few frames, a picture in each look, then the game's own state again. Every swimmer's
        /// sleep state and marker colour is logged before, during and after. The run passes when each drill swimmer's
        /// marker is his team's colour darkened, no other marker is, and all are back to normal after; it fails
        /// otherwise. Nothing is written to the game.
        /// </summary>
        private IEnumerator SleepDrill(FFXU.Runtime.UI.Blitz.BlitzRadar radar)
        {
            var state = radar.State;
            int[] drill = PickSleepDrillSlots(state);
            if (drill.Length == 0) { Finish(false, "sleep drill: no swimmer is placed"); yield break; }
            int[] beforeAsleep = AsleepSlots(state);
            int[] expectedDuring = UnionSlots(beforeAsleep, drill);
            bool classic0 = FFXU.Runtime.Looks.LiveLook.Classic;
            bool switched = false;
            string wrong = "";
            Log("sleep drill: swimmers " + string.Join(",", drill) + " drawn asleep");
            Log("sleep drill before: " + SleepLine(radar));
            try
            {
                radar.AsleepForTest = drill;
                yield return SleepSettled(radar, true);
                Log("sleep drill during (" + Look() + "): " + SleepLine(radar));
                wrong += SleepWrong(radar, expectedDuring);
                yield return SleepPicture();
                if (FFXU.Runtime.Looks.LiveLook.Switchable)
                {
                    FFXU.Runtime.Looks.LiveLook.Set(!classic0, "blitz self-test");
                    switched = true;
                    yield return SleepSettled(radar, true);
                    Log("sleep drill during (" + Look() + "): " + SleepLine(radar));
                    wrong += SleepWrong(radar, expectedDuring);
                    yield return SleepPicture();
                    FFXU.Runtime.Looks.LiveLook.Set(classic0, "blitz self-test");
                    switched = false;
                }
                radar.AsleepForTest = null;
                yield return SleepSettled(radar, false);
                Log("sleep drill after (" + Look() + "): " + SleepLine(radar));
                wrong += SleepAfterWrong(radar.State, radar.PlayerIsTeamB, beforeAsleep);
                yield return SleepPicture("sleep-after");
            }
            finally
            {
                radar.AsleepForTest = null;
                if (switched) FFXU.Runtime.Looks.LiveLook.Set(classic0, "blitz self-test");
            }
            if (wrong.Length > 0) Finish(false, "sleep drill: wrong markers:" + wrong);
            else Finish(true, "sleep drill: swimmers " + string.Join(",", drill)
                + " darkened while asleep, every marker back to normal after");
        }

        private static void Log(string line) => Debug.Log("ffx selftest blitz: " + line);

        private void Finish(bool pass, string why)
        {
            if (_done) return;
            _done = true;
            Log($"{(pass ? "PASS" : "FAIL")} ({why})");
            StartCoroutine(Exit(pass));
        }

        private static IEnumerator Exit(bool pass)
        {
            yield return null;
            SelfTestExit.Quit(pass ? 0 : 1);
        }
    }
}
