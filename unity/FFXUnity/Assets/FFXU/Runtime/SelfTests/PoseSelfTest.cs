#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using FFXU.Api;
using FFXU.Runtime.Effects;
using FFXU.Runtime.RoomMap;
using FFXU.Runtime.UI;
using FFXU.Runtime.UI.Battle;
using UnityEngine;
using UnityEngine.InputSystem;

namespace FFXU.Runtime
{
    /// <summary>
    /// The characters' pose check (lane B17): <c>--selftest-pose --devsave=N</c> waits for the field and logs, per
    /// character, what the snapshot gives its model: which bones are posed, which of its cloth surfaces the cloth
    /// frame matches, what a weapon is bound to and where an aeon stands. With <c>--battle=F,G,N</c> (and
    /// <c>--party=HEX</c>, eight bytes: the battle party first) it does the same in that battle; with
    /// <c>--pose-summon</c> it then has Yuna summon her first aeon and reports while it arrives.
    /// <c>--pose-shots=DIR</c> saves a picture with each report; <c>--pose-wait=S</c> waits S seconds in the field first.
    /// <c>--pose-then=N[,N...]</c> loads those developer saves one after another in the same process first, with a
    /// report in each (a character's second load takes the game's cached cloth buffers).
    /// <c>--pose-watch=S</c> instead follows the game for S seconds (a save pack's scene, with <c>--loadpack</c>): a
    /// report after each map change, whenever the count of unmatched cloth segments changes, and every ten seconds;
    /// <c>--pose-tap</c> presses Confirm meanwhile, to get through the talking.
    /// <c>--pose-fight</c> (with <c>--pose-tap</c>, lane B22) also chooses each fighter's Attack on the first target in a battle,
    /// to watch a scene past it: it changes what the game does, so only on a run's own data folder.
    /// <c>--pose-walk=MAP[,MAP...]</c> walks the player from the save's room through the exit to each map number in
    /// turn (a real room change, as a player makes it), with a report in each room. With <c>--pose-watch</c> (lane B447) it
    /// walks each room in turn first and then watches where it ends (a scene on the way starts, unlike a warp's).
    /// <c>--pose-repeat=N</c> runs the <c>--pose-then</c> list N times over (a long session in one process).
    /// Every report also logs the host's memory use (<c>ffx pose: ... memory</c>).
    /// In every mode, for the first ten seconds a room is shown, the cloth of each character is logged every 15
    /// updates (<c>ffx pose: trace</c>): whether segments without vertices last or recover.
    /// <c>--pose-size</c> (lane B22) also measures, in every report, how large each shown monster and aeon is drawn
    /// against the size the game poses it at (<see cref="StateView3D.MeasureSize"/>): the check fails when one differs by
    /// more than <see cref="SizeTolerance"/>, when no monster was measured, or when the game's update stops for
    /// <see cref="StallSeconds"/> seconds.
    /// <c>--pose-clip=N</c> (lane B40, with <c>--pose-closeup</c> and <c>--pose-shots</c>): the first close-up also keeps
    /// N frames at 60 fps (every drawn frame, <c>clip-*/NNNN.png</c> and <c>clip.csv</c> with each frame's update and real
    /// time), the camera turning half way round the head from the front, while the game plays on.
/// <c>--pose-clip-fade</c> (lane B447, with <c>--pose-watch-actor</c>) starts that clip when the game starts fading
/// the watched actor (a cutscene death) rather than when the watch starts.
/// <c>--pose-closeup-turn=DEG</c> (lane B225) starts the stills and the clip that far round the head from the front
/// (180: behind); <c>--pose-closeup-lift=P</c> lifts the camera by that share of its distance (50: 27 degrees down, the
/// owner's free camera); <c>--pose-closeup-distance=P</c> sets the distance as a share of the height and
/// <c>--pose-closeup-sweep=DEG</c> how far the clip turns. <c>--pose-lie=DEG</c> (lane B305) lays the close-up
/// character back by DEG about its side axis first (90: on its back; its own pose kept) and takes the shots
/// <c>--pose-lie-settle-ms=MS</c> (2500) later, from its sides with the world's up: the hanging hair test. The clip's JPEG rows come bottom first (flip them to read).
/// The turn is measured from the way the face points: the characters are built facing -z of their root, so the root's
/// forward is the back of the head (<see cref="FacingOf"/>); the mesh is read to confirm it and every shot's camera is
/// logged with where it stands (<see cref="LogShot"/>).
/// <c>--pose-warp=MAP,ENT</c> (lane B227, with <c>--pose-watch</c>) jumps to that room once the developer save's own
/// field is ready and follows it there instead, so a developer save can stand in for an owner's save in another room.
    /// </summary>
    [DefaultExecutionOrder(200)]
    internal sealed class PoseSelfTest : MonoBehaviour
    {
        private const int Confirm = 0x1c, Cancel = 0x2d, Up = 0xc8, Down = 0xd0, Right = 0xcd;
        private int _phase, _shots, _reports;
        private double _started, _entered, _readySince = -1, _nextTap, _nextReport;
        private uint _noControlUpdate;
        private double _noControlSince = -1, _waitingSince = -1, _battleReadySince = -1, _battleMessageSince = -1;
        private bool _finish, _summon;
        // lane B434: --pose-summon-load=S asks for a load (developer save --devsave, or the start screen with
        // --pose-summon-load-title) S seconds into a summon whose aeon has not come, and passes when it lands
        private int _summonLoad;
        private bool _summonLoadTitle, _summonLoadAsked;
        private double _summonLoadAt;
        private string? _shotDir, _battle, _party, _garments;
        private readonly List<GarmentAudit.Surface> _surfaces = new();
        private readonly StringBuilder _gline = new();
        private uint _aeonSince;
        private bool _aeonChecked;
        private int _summonRowId = -1;
        private SummonPlaces.Gone _gone;
        // lane B576: --pose-summon-aeon=N (row N of the aeon list), --pose-summon-exit=dismiss|fight|win (how the aeon
        // leaves, then Yuna must come home); the aeons' places are checked on every --pose-summon
        private int _summonAeon, _aeonDowns, _exitPresses;
        private bool _summonOpened, _winAsked;
        private string? _exit;
        private Vector3? _partyStart, _yunaStart;
        private float _yunaFar;
        private string _exitSeen = "", _exitLogged = "";
        private double _backSince = -1;
        private float _wait;
        private readonly Queue<int> _then = new();
        private string _thenFrom = "";
        private uint _thenAt;
        private float _watch;
        private bool _tap, _fight, _closing;
        private string? _closeUp, _watchActor;
        private int _clipFrames, _clipPending;
        private bool _watchClipping;
        // lane B447: --pose-clip-fade (with --pose-watch-actor and --pose-clip) starts the watch clip when the game
        // starts fading the watched actor (a cutscene death) instead of when the watch starts
        private bool _clipFade, _fadeClipped;
        private float _fadeAlpha = -1f;
        private bool _fightClipped;
        private double _closeUpWait = -1;
        private bool _closeUpUnderCover;
        private int _closeUpFrame = -1;
        private int _closeUps;
        private uint _lastTracedUpdate = uint.MaxValue;
        private StreamWriter? _actorTrace;
        private string _watchLevel = "";
        private int _watchUnmatched = -1;
        private double _watchSettle = -1;
        private string _traceLevel = "";
        private uint _traceUntil, _traceNext;
        private readonly StringBuilder _line = new();
        private readonly Queue<int> _walks = new();
        private bool _walking, _walked;
        private string _menuSeen = "";
        private uint _tapAt;
        private string? _walkError;
        private static readonly Key[] Arrows = { Key.UpArrow, Key.DownArrow, Key.LeftArrow, Key.RightArrow };
        private readonly bool[] _arrows = new bool[4];
        // lane B22: the size check
        internal const float SizeTolerance = .10f;
        private const double StallSeconds = 5;
        /// <summary>
        /// A playing cutscene with no control fails after this many game updates (120 s of game time at 30 Hz), counted
        /// in updates so a slow box is not failed sooner: developer save 6's beach gives control at update ~1970 on both
        /// boxes (66 s on local-box, 80 s on test-box).
        /// </summary>
        private const uint CutsceneUpdates = 3600;
        private bool _sizeCheck;
        /// <summary>Lane B252 (<c>--pose-gear</c>): each bound weapon's elements in its holder's element frame, from the game's matrices.</summary>
        private bool _gear;
        private readonly HashSet<string> _sized = new();
        private readonly List<string> _sizeFails = new();
        /// <summary>Lane B227: hair submeshes of the close-up model that still cast (0 unless the hair's cast state is wrong).</summary>
        private int _hairStillCasting;
        private double _nextSize;
        // lane B160: --pose-spikes=S, the census of monsters' bones that jump out and back for a frame
        private float _spikes;
        private double _spikesFrom = -1;
        private readonly SelfTests.SpikeCensus _census = new();
        // lane B191: --pose-idle (the census without fighting: the monsters idle while the command window waits),
        // --pose-battles=F,G,N;F,G,N;... (one battle after another in one process, each left as an escape) and
        // --pose-clip-still (the close-up clip holds its camera still in front instead of turning)
        // lane B203: --pose-spikes-all extends SpikeCensus to all drawn actors (field + battle, party/HD/retargeted)
        private bool _idle, _clipStill, _spikesAll;
        // lane B225: --pose-closeup-turn=DEG (the close-up starts that far round the head from the front; 180 is behind),
        // --pose-closeup-lift=P (the camera that share of its distance above the head; 50 looks down 27 degrees, the
        // owner's free camera), --pose-closeup-distance=P (the distance as a share of the character's height) and
        // --pose-closeup-sweep=DEG (how far the clip turns from there)
        private int _closeTurn, _closeSweep = 180, _closeDistance = 60, _closeLift = 10;
        private int _warpMap, _warpEntrance;
        // lane B305: --pose-lie=DEG (with --pose-closeup) lays the close-up character back by DEG about its side axis
        // (90: on its back), the game's pose kept, then waits --pose-lie-settle=S (2.5) for its hair to hang before
        // the shots, which look from its sides with the world's up
        private float _lie, _lieSettle = 2.5f, _lieHeight;
        private Vector3 _lieSide;
        private StateView3D.BodyOverride? _lieBody;
        private ushort _lieSlot;
        // lane B275: --pose-warp-scene: the room jumped to is a scene (a recorded sphere's own map plays with the game
        // holding the control), so the warp ends once its models are posed, control or not
        private bool _warping, _warpScene;
        private string? _warpError;
        private readonly Queue<string> _battles = new();
        private int _battlesDone, _battlesSkipped;
        // lane B325: --pose-wait-max-hp=N fights through battle phases with Supercharge + AutoBattle until an enemy
        // reaches MaxHp >= N, then pauses at the command window and shoots wide + bone-targeted close-ups in both looks.
        private int _waitMaxHp;
        private int[] _closeUpBones = Array.Empty<int>();
        private double[] _phaseSpeeds = Array.Empty<double>();
        private bool _phaseShotRunning, _phaseSpeedApplied, _phaseReached;
        private double _phaseReachedAt;
        private readonly SelfTestProgress _stall = new("Pose");

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (GameSettings.Flag("selftest-pose")) new GameObject("Pose check").AddComponent<PoseSelfTest>();
        }

        private void Awake()
        {
            _shotDir = GameSettings.Arg("pose-shots");
            _battle = GameSettings.Arg("battle");
            _party = GameSettings.Arg("party");
            _summon = GameSettings.Flag("pose-summon");
            _summonLoad = GameSettings.Int("pose-summon-load", 0);
            _summonAeon = Math.Max(0, GameSettings.Int("pose-summon-aeon", 0));
            _exit = GameSettings.Arg("pose-summon-exit") is { Length: > 0 } ex ? ex.ToLowerInvariant() : null;
            if (_exit is not (null or "dismiss" or "fight" or "win")) _exit = "bad";
            _summonLoadTitle = GameSettings.Flag("pose-summon-load-title");
            _wait = GameSettings.Int("pose-wait", 0);
            _watch = GameSettings.Int("pose-watch", 0);
            _tap = GameSettings.Flag("pose-tap");
            _fight = GameSettings.Flag("pose-fight");
            _closeUp = GameSettings.Arg("pose-closeup");
            _closeUpUnderCover = GameSettings.Flag("pose-closeup-under-cover");
            _watchActor = GameSettings.Arg("pose-watch-actor");
            _clipFrames = Math.Max(0, GameSettings.Int("pose-clip", 0));
            if (_clipFrames > 0) { QualitySettings.vSyncCount = 0; Application.targetFrameRate = 60; }
            _sizeCheck = GameSettings.Flag("pose-size");
            _gear = GameSettings.Flag("pose-gear");
            _spikes = GameSettings.Int("pose-spikes", 0);
            _spikesAll = GameSettings.Flag("pose-spikes-all");
            _idle = GameSettings.Flag("pose-idle");
            _clipStill = GameSettings.Flag("pose-clip-still");
            _clipFade = GameSettings.Flag("pose-clip-fade");
            _closeTurn = GameSettings.Int("pose-closeup-turn", 0);
            _closeSweep = GameSettings.Int("pose-closeup-sweep", 180);
            _closeDistance = Mathf.Clamp(GameSettings.Int("pose-closeup-distance", 60), 10, 1000);
            _closeLift = Mathf.Clamp(GameSettings.Int("pose-closeup-lift", 10), -50, 200);
            _warpScene = GameSettings.Flag("pose-warp-scene");
            _lie = Mathf.Clamp(GameSettings.Int("pose-lie", 0), -180, 180);
            _lieSettle = Mathf.Clamp(GameSettings.Int("pose-lie-settle-ms", 2500), 0, 20000) / 1000f;
            _waitMaxHp = Math.Max(0, GameSettings.Int("pose-wait-max-hp", 0));
            if (GameSettings.Arg("pose-closeup-bones") is { Length: > 0 } boneArg)
            {
                var blist = new List<int>();
                foreach (var p in boneArg.Split(','))
                    if (int.TryParse(p.Trim(), out int b) && b >= 0) blist.Add(b);
                _closeUpBones = blist.ToArray();
            }
            if (GameSettings.Arg("pose-phase-speeds") is { Length: > 0 } speedArg)
            {
                var slist = new List<double>();
                foreach (var p in speedArg.Split(','))
                    if (double.TryParse(p.Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double sp) && sp > 0) slist.Add(sp);
                _phaseSpeeds = slist.ToArray();
            }
            if (GameSettings.Arg("pose-warp") is { Length: > 0 } warp)
            {
                var wp = warp.Split(',');
                // a malformed value is refused once the game is up (Finish needs its view)
                if (wp.Length == 2 && int.TryParse(wp[0], out int map) && int.TryParse(wp[1], out int ent) && map > 0 && ent >= 0)
                { _warpMap = map; _warpEntrance = ent; }
                else _warpMap = -1;
            }
            foreach (var part in (GameSettings.Arg("pose-battles") ?? "").Split(';'))
                if (part.Split(',').Length == 3) _battles.Enqueue(part.Trim());
            if (_battle == null && _battles.Count > 0) _battle = _battles.Dequeue();
            for (int round = Math.Max(1, GameSettings.Int("pose-repeat", 1)); round > 0; round--)
                foreach (var part in (GameSettings.Arg("pose-then") ?? "").Split(','))
                    if (int.TryParse(part, out int save) && save > 0) _then.Enqueue(save);
            foreach (var part in (GameSettings.Arg("pose-walk") ?? "").Split(','))
                if (int.TryParse(part, out int map) && map > 0) _walks.Enqueue(map);
            // lane B247: --pose-garments[=MODELS] logs what drives each shown character's cloth surfaces (else the models named)
            _garments = GameSettings.Flag("pose-garments") ? "all" : GameSettings.Arg("pose-garments");
            _started = Time.realtimeSinceStartupAsDouble;
        }

        private void OnDestroy()
        {
            _stopTracking?.Invoke();
            _actorTrace?.Dispose(); _actorTrace = null;
        }

        private void LateUpdate()
        {
            if (_finish || GameHost.Instance is not { } host) return;
            if (host.Error.Length != 0) { Finish(false, host.Error); return; }
            double now = Time.realtimeSinceStartupAsDouble;
            var s = host.View.Current;
            if (now - _started > GameSettings.Int("selftest-timeout", 240))
            {
                if (s != null) Report(host, s, "timeout");
                Finish(false, $"timed out in phase {_phase} (battle {s?.World.Battle}, level {s?.World.Level})");
                return;
            }
            if (host.Game == null || s == null || StateView3D.Instance is not { } world) return;
            if (_phaseShotRunning) return;
            // One stall rule for every pose mode: a game update is motion; the phase is the step.
            if (_stall.Check(now, _phase, s.Update, "the pose step to advance (game update)"))
            { Report(host, s, "stalled"); Finish(false, _stall.Message); return; }
            var m = s.Menus;
            Trace(world, s);
            if (_sizeCheck && now >= _nextSize) { _nextSize = now + 2; SizeSweep(world, s); }
            if (_walkError != null) { Report(host, s, "walk-failed"); Finish(false, _walkError); return; }
            if (_warpError != null) { Report(host, s, "warp-failed"); Finish(false, _warpError); return; }
            if (_warping) return;
            if (_warpMap != 0)
            {
                if (_warpMap < 0) { Finish(false, "use --pose-warp=MAP,ENTRANCE"); return; }
                if (!Ready(world, s)) return;
                _warping = true;
                StartCoroutine(Warp(host, _warpMap, _warpEntrance));
                return;
            }
            ClipOnFade(host, s);
            if (_walking) return;
            // a scene in the room walked into: confirm through its talking
            if (_walked && _phase == 0 && !s.World.Battle && !s.World.PlayerControl && !s.World.MapChange && now >= _nextTap && SelfTestInput.TapIfIdle(host, Confirm, 2)) _nextTap = now + 0.7;
            // lane B447: --pose-walk with --pose-watch walks first (the room's own entrance starts its scene), then watches
            if (_watch > 0 && _walks.Count != 0 && _phase == 0 && s.World.PlayerControl && FieldReady(world, s, now))
            {
                _walking = _walked = true;
                StartCoroutine(Walk(host, _walks.Dequeue()));
                return;
            }
            if (_watch > 0) { Watch(host, world, s, now); return; }
            switch (_phase)
            {
                // a developer save asked for: wait until the game has left for it
                case 0 when _thenAt != 0:
                    if (s.World.Level != _thenFrom || !s.World.PlayerControl || s.Update > _thenAt + 900) { _thenAt = 0; _readySince = -1; }
                    break;
                case 0 when FieldReady(world, s, now):
                    _noControlSince = _waitingSince = -1;
                    Report(host, s, "field");
                    if (_then.Count != 0)
                    {
                        int save = _then.Dequeue();
                        if (!host.Game.RequestDevSave(save)) { Finish(false, $"cannot ask for developer save {save}"); break; }
                        Debug.Log($"ffx pose: developer save {save} asked at update {s.Update}");
                        _thenFrom = s.World.Level; _thenAt = s.Update;
                        break;
                    }
                    if (_walks.Count != 0)
                    {
                        _walking = _walked = true;
                        StartCoroutine(Walk(host, _walks.Dequeue()));
                        break;
                    }
                    if (_battle == null) { Finish(true, $"field {s.World.Level}: {_reports} report(s)"); break; }
                    string[] parts = _battle.Split(',');
                    if (parts.Length != 3 || !int.TryParse(parts[0], out int field) || !int.TryParse(parts[1], out int group) || !int.TryParse(parts[2], out int formation))
                    { Finish(false, "use --battle=FIELD,GROUP,FORMATION"); break; }
                    if (_party is { Length: 16 })
                    {
                        var bytes = new byte[8];
                        for (int i = 0; i < 8; i++) bytes[i] = Convert.ToByte(_party.Substring(2 * i, 2), 16);
                        Debug.Log(host.Game.SetBattleParty(bytes) ? $"ffx pose: battle party {_party}" : "ffx pose: --party not written");
                    }
                    if (!host.Game.RequestBattle(field, group, formation)) { Finish(false, "cannot queue the battle"); break; }
                    Next(now); break;
                case 0 when !_walked && !s.World.Battle && !s.World.PlayerControl && Ready(world, s)
                    && !s.World.MapChange && !world.LoadHolding
                    && !SelfTestProgress.IsTitleOrOpeningMap(s.World.Map)
                    && Media.MovieView.Instance is not { IsActive: true }:
                    // A scene that waits for a press (which this mode never gives) fails fast. A cutscene still playing
                    // hands control back by itself (developer save 6's beach: 66 s), as it did before the fast fail, so
                    // it fails only after CutsceneUpdates without control, not at the 5 s stall.
                    if (_noControlSince < 0) { _noControlSince = now; _noControlUpdate = s.Update; }
                    if (!SelfTestProgress.WaitsForPlayer(s)) _waitingSince = -1;
                    else if (_waitingSince < 0) _waitingSince = now;
                    if (_waitingSince >= 0 && now - _waitingSince >= StallSeconds)
                    {
                        Report(host, s, "cutscene");
                        Finish(false, $"dialogue waits for a press in {s.World.Level} (map {s.World.Map}) with no player control for {StallSeconds:0} s; use --pose-watch=S --pose-tap for cutscenes or a save with field control");
                    }
                    else if (unchecked(s.Update - _noControlUpdate) >= CutsceneUpdates)
                    {
                        Report(host, s, "cutscene");
                        Finish(false, $"cutscene in {s.World.Level} (map {s.World.Map}) gave no player control for {CutsceneUpdates} game updates ({now - _noControlSince:0} s); use --pose-watch=S for cutscenes or a save with field control");
                    }
                    break;
                case 0:
                    // a movie, a load or models still coming pause neither clock's start: only control or a battle
                    // ends the cutscene (they flicker through a long one, which then never reached CutsceneUpdates)
                    _waitingSince = -1;
                    if (s.World.PlayerControl || s.World.Battle) _noControlSince = -1;
                    break;
                // lane B325: fight through multi-phase boss until a living enemy reaches MaxHp >= _waitMaxHp
                case 1 when _waitMaxHp > 0 && s.World.Battle:
                    StepWaitMaxHp(host, world, s, now);
                    break;
                // lane B191: the idle census starts once the battle is drawn, whatever its window (a boss's talk included)
                case 1 when _idle && _spikes > 0 && s.World.Battle && Ready(world, s) && now - _entered > 3:
                    Report(host, s, "battle");
                    _census.NewScene();
                    // lane B191: the multi-part census: every monster bound to another (MsBindChrToChr), as the game has it
                    foreach (var part in s.Actors)
                    {
                        if (part.Kind != 1 || part.Parent < 0 || part.Parent == part.Slot) continue;
                        string to = "?";
                        foreach (var body in s.Actors) if (body.Slot == part.Parent) { to = body.Model; break; }
                        var own = world.ActorModel(part.Slot);
                        string size = own != null && UI.Battle.BattlePortraits.BodyBounds(own.Parts, out var box) ? box.size.magnitude.ToString("F1") : "none";
                        Debug.Log($"ffx pose: bound part in battle {_battle}: {part.Model}#{part.Slot} on {to}#{part.Parent} bone {part.ParentBone}, drawn box {size}");
                    }
                    _phase = 10; _entered = now; _spikesFrom = now;
                    if (_closeUp != null && _shotDir != null && !_closing) CloseUp(world, s);
                    break;
                case 1 when _battles.Count > 0 && !s.World.Battle && now - _entered >= 20.0:
                    Debug.Log($"ffx pose: idle census battle {_battle} did not start within 20 s (level {s.World.Level}): skipped");
                    _battlesSkipped++;
                    NextBattle(now);
                    break;
                // the command window is open: every fighter stands
                case 1 when s.World.Battle && Ready(world, s) && m.BattleWindow != 0 && m.BattleDepth == 0 && m.BattleIds.Length >= 2 && now - _entered > 3:
                    Report(host, s, "battle");
                    if (_spikes > 0) { _phase = 10; _entered = now; _spikesFrom = now; break; }
                    if (!_summon) { Finish(true, $"battle {s.World.Level}: {_reports} report(s)"); break; }
                    Next(now); break;
                case 1 when s.World.Battle && Ready(world, s) && m.BattleWindow == 0:
                    if (_battleReadySince < 0) _battleReadySince = now;
                    if (SelfTestProgress.HasOpenMessage(s))
                    {
                        if (_battleMessageSince < 0) _battleMessageSince = now;
                        else if (now - _battleMessageSince >= StallSeconds)
                        {
                            Report(host, s, "scripted-battle");
                            Finish(false, $"scripted battle in {s.World.Level} ({_battle}): tutorial/intro dialogue stayed open for {StallSeconds:0} s with no command window; use a non-scripted battle (e.g. 3,0,0) or --pose-watch with --pose-tap");
                        }
                    }
                    else _battleMessageSince = -1;
                    if (!_finish && now - _battleReadySince >= 15.0)
                    {
                        Report(host, s, "scripted-battle");
                        Finish(false, $"battle command window did not open in {s.World.Level} ({_battle}) within 15 s (scripted battle or cutscene)");
                    }
                    break;
                case 1 when !s.World.Battle && now - _entered >= 20.0:
                    Finish(false, $"requested battle {_battle} did not start within 20 s (level {s.World.Level})");
                    break;
                // Yuna's turn: the Summon row, then the first aeon. One short press at a time, each chosen from what
                // the game shows once the last one has settled: on a slow machine a held key repeats, and presses
                // queued ahead land on a later window.
                case 2 when s.World.Battle && now >= _nextTap && unchecked(s.Update - _tapAt) >= 10:
                    if (FindAeon(s) != null) { Next(now); break; }
                    int press = 0;
                    if (m.BattleTarget.Open) press = Confirm;
                    else if (m.BattleWindow != 0 && m.BattleIds.Length >= 2 && BattleData.Shared.View.ActingActor == BattleView.NoActor)
                    {
                        // another fighter's turn (no Summon): its first command; a list under Summon: its first row
                        int row = m.BattleDepth == 0 ? Math.Max(0, Row(m, "Summon")) : 0;
                        press = m.BattleCursor == row ? Confirm : m.BattleCursor < row ? Down : Up;
                        // lane B576: --pose-summon-aeon=N counts N presses down the aeon list from its first row (the
                        // cursor field stops while a long list scrolls)
                        if (m.BattleDepth > 0 && _summonOpened && _summonAeon > 0) press = _aeonDowns < _summonAeon ? Down : Confirm;
                        Debug.Log($"ffx pose: window of character {m.BattleCharacter}, level {m.BattleDepth}, cursor {m.BattleCursor}, row wanted {row}: {Rows(m)}");
                    }
                    if (press == 0) break;
                    // lane B576: where the party and Yuna stood before the summon, for the place and return checks
                    _partyStart ??= SummonPlaces.PartyCentre(s);
                    if (_yunaStart == null && BattleHudView.ActorOf(s, SummonPlaces.Yuna) is { } y0) _yunaStart = y0.Position;
                    // a row is confirmed only once the cursor has been seen on it twice
                    string seen = $"{m.BattleCharacter}/{m.BattleDepth}/{m.BattleCursor}/{m.BattleTarget.Open}";
                    bool settled = seen == _menuSeen;
                    _menuSeen = seen;
                    _nextTap = now + 0.7;
                    if (press == Confirm && !settled) break;
                    host.TapUpdates(press, 1);
                    _tapAt = s.Update;
                    // lane B576 review: the id of the aeon list's row the confirm lands on (the list shows only the aeons a
                    // save owns, so row N is another aeon's on a save without all of them); not the target window's confirm
                    if (press == Confirm && !m.BattleTarget.Open && m.BattleDepth > 0 && _summonOpened && m.BattleCursor >= 0
                        && 2 * m.BattleCursor + 1 < m.BattleIds.Length)
                        _summonRowId = Id(m, m.BattleCursor);
                    if (press == Down && m.BattleDepth > 0 && _summonOpened) _aeonDowns++;
                    if (press == Confirm && m.BattleDepth == 0)
                    {
                        _summonOpened = !m.BattleTarget.Open && Row(m, "Summon") is >= 0 and var r && m.BattleCursor == r;
                        _aeonDowns = 0;
                    }
                    break;
                case 2 when FindAeon(s) != null: Next(now); break;
                // lane B160: the spike census, fighting (Attack on the first target) so the monsters move and die
                case 10:
                    _census.Sample(world, s, host.View.Alpha, _spikesAll);
                    TraceWatchActor(host, world, s); // lane B300: --pose-watch-actor in the fight too (an ejected member)
                    // lane B300: --pose-clip=N records the fight too (N frames at 60 fps from the fight's start)
                    if (_clipFrames > 0 && _shotDir != null && !_watchClipping && !_fightClipped)
                    {
                        _watchClipping = _fightClipped = true;
                        StartCoroutine(WatchClip(host, _clipFrames));
                    }
                    if (!_idle && s.World.Battle && now >= _nextTap) FightOn(host, s, now);
                    if (_closing) break;
                    if ((now - _spikesFrom >= _spikes || !s.World.Battle && now - _spikesFrom > 3) && _battles.Count > 0)
                    {
                        _battlesDone++;
                        Debug.Log($"ffx pose: idle census battle {_battle} ({_battlesDone} done, {_battles.Count} to go): {_census.Summary()}");
                        if (s.World.Battle && !host.Game.RequestBattleLeave()) Debug.Log($"ffx pose: battle leave refused in {s.World.Level}");
                        _phase = 11; _entered = now;
                        break;
                    }
                    if (now - _spikesFrom >= _spikes || !s.World.Battle && now - _spikesFrom > 3)
                    {
                        foreach (var line in _census.Lines) Debug.Log($"ffx pose: spike {line}");
                        Debug.Log($"ffx pose: spike census: {_census.Summary()}");
                        string many = _battlesDone > 0 ? $"{_battlesDone + 1} battle(s), {_battlesSkipped} skipped: " : "";
                        string verdict = SelfTests.SpikeCensus.Verdict(_census.Models.Count, _census.GameUpdates);
                        string what = $"spike census in {s.World.Level}: {many}{_census.Summary()}";
                        if (verdict == "SKIP") Skip($"no monster model: {what}");
                        else Finish(verdict == "PASS", what);
                    }
                    break;
                // lane B576: the aeon leaves (--pose-summon-exit), then Yuna must come back to where she started
                case 4: SummonExit(host, s, now); break;
                case 5: SummonReturn(host, s, now); break;
                // lane B191: back in the field after a battle was left: the next battle on the list
                case 11 when FieldReady(world, s, now):
                    NextBattle(now);
                    break;
                case 11 when !s.World.Battle && !s.World.PlayerControl && now >= _nextTap && now - _entered > 2:
                    if (SelfTestInput.TapIfIdle(host, Confirm, 2)) _nextTap = now + 0.7;
                    if (now - _entered > 60) { Report(host, s, "leave-stuck"); Finish(false, $"no field control 60 s after leaving battle {_battle}: {_census.Summary()}"); }
                    break;
                // a battle with no escape: end it as a win through the game's own end (never by editing HP)
                case 11 when s.World.Battle && now - _entered > 6 && !_leaveWon:
                    _leaveWon = true;
                    Debug.Log($"ffx pose: battle {_battle} still on after the leave: ending it as a win ({(host.Game.RequestBattleWin() ? "asked" : "refused")})");
                    break;
                case 11 when s.World.Battle && now - _entered > 20:
                    Report(host, s, "leave-stuck");
                    Finish(false, $"battle {_battle} was not left within 20 s: {_census.Summary()}");
                    break;
                // lane B434: the load asked from the held summon lands: the field (or the title) with control
                case 3 when _summonLoadAsked:
                    if (now >= _nextReport)
                    {
                        _nextReport = now + 1;
                        var ui = UI.Ui.Instance;
                        Debug.Log($"ffx pose: summon load: {now - _summonLoadAt:0.0} s, battle {s.World.Battle}, level {s.World.Level}, control {s.World.PlayerControl}, waiting {ui?.LoadWaiting}, cover {Saves.LoadCover.Rule.Active} '{Saves.LoadCover.Note}', notice '{ui?.SaveNotice}'");
                        bool landed = !s.World.Battle && !(ui?.LoadWaiting ?? true) && !Saves.LoadCover.Rule.Active
                            && (_summonLoadTitle ? SelfTestProgress.IsTitleOrOpeningMap(s.World.Map) : s.World.PlayerControl);
                        if (landed) Finish(true, $"load from the held summon landed in {s.World.Level} {now - _summonLoadAt:0.0} s after it was asked");
                        else if (now - _summonLoadAt > 60) Finish(false, $"load from the held summon did not land in 60 s (battle {s.World.Battle}, level {s.World.Level}, notice '{ui?.SaveNotice}')");
                    }
                    break;
                case 3 when _summonLoad > 0 && now - _entered >= _summonLoad && !(FindAeon(s) is { } a0 && GameStateView.Drawn(a0)):
                {
                    var ui = UI.Ui.Instance;
                    int dev = GameSettings.Int("devsave", 0);
                    bool asked = ui != null && (_summonLoadTitle ? ui.QuitToTitle(host.Game) : ui.LoadDevSave(host.Game, dev));
                    Debug.Log($"ffx pose: summon load: the aeon has not come {now - _entered:0} s into the summon; {(_summonLoadTitle ? "quit to the start screen" : $"developer save {dev}")} {(asked ? "asked" : "refused")} (code {host.Game.LoadAvailability}, notice '{ui?.SaveNotice}')");
                    if (!asked) { Finish(false, "the load from the held summon was refused"); break; }
                    _summonLoadAsked = true; _summonLoadAt = now; _nextReport = now;
                    break;
                }
                // the aeon arrives: a report every second, until it has been drawn for a while
                case 3 when now >= _nextReport:
                    _nextReport = now + 1;
                    var aeon = FindAeon(s);
                    Report(host, s, "summon");
                    bool drawn = aeon != null && GameStateView.Drawn(aeon);
                    // lane B576: an aeon drawn off the stage fails at once; the Sisters' entrance hides and shows them
                    // in turn, so waiting for 240 drawn updates in a row would miss the bug
                    string aeonsAt = SummonPlaces.AeonPlaces(s, _partyStart, out _, out bool away);
                    if (away) { Report(host, s, "aeon-away"); Finish(false, $"summon in {s.World.Level}: an aeon stands away from the party: {aeonsAt}"); break; }
                    // lane B576: --pose-summon-aeon=N must have brought the aeon its row lists (a lost Down press would
                    // summon another and pass with the bug present). Review: the list's own row id decides the battler, as
                    // the list holds only the aeons a save owns; 8+N when no row id was seen
                    if (_summonAeon > 0 && !_aeonChecked && drawn)
                    {
                        var wanted = SummonPlaces.BattlersOf(_summonRowId);
                        if (wanted.Count == 0) wanted = new[] { AeonPreviewPane.FirstAeon + _summonAeon };
                        string on = SummonPlaces.AeonBattlers(s, wanted, out bool right);
                        string who = wanted.Count == 1 ? wanted[0].ToString() : string.Join("/", wanted);
                        string row = _summonRowId < 0 ? "unseen" : $"0x{_summonRowId:x}";
                        if (!right)
                        {
                            Finish(false, $"--pose-summon-aeon={_summonAeon} (list row {row}) wanted aeon battler {who}, on the field: {on}");
                            break;
                        }
                        _aeonChecked = true;
                        Debug.Log($"ffx pose: summon: aeon battler {who} on the field ({on})");
                    }
                    if (!drawn) _aeonSince = 0;
                    else if (_aeonSince == 0) _aeonSince = s.Update;
                    if (drawn && s.Update - _aeonSince > 240)
                    {
                        // lane B576: every aeon on the stage stands by the party, not at the stage's origin
                        string places = SummonPlaces.AeonPlaces(s, _partyStart, out bool near);
                        Debug.Log($"ffx pose: summon places: {places}");
                        if (!near) { Report(host, s, "aeon-away"); Finish(false, $"summon in {s.World.Level}: an aeon stands away from the party: {places}"); break; }
                        if (_exit == null) { Finish(true, $"summon in {s.World.Level}: {aeon!.Model} drawn from update {_aeonSince}; {places}; {_reports} report(s)"); break; }
                        if (_exit == "bad") { Finish(false, "use --pose-summon-exit=dismiss|fight|win"); break; }
                        Debug.Log($"ffx pose: summon exit {_exit}: aeons by the party ({places}); Yuna started at {_yunaStart}");
                        Next(now); _fightSince = now;
                        break;
                    }
                    else if (now - _entered > 90) Finish(false, $"the aeon {(aeon == null ? "left" : aeon.Model + " was not drawn for 240 updates")}");
                    break;
            }
        }

        /// <summary>Each character's cloth every 15 updates for the first 150 a room is shown.</summary>
        private void Trace(StateView3D world, Snapshot s)
        {
            if (world.MapLevel != s.World.Level || EffectsRuntime.Instance?.Cloth is not { } cloth) return;
            if (s.World.Level != _traceLevel) { _traceLevel = s.World.Level; _traceUntil = s.Update + 300; _traceNext = s.Update; }
            if (s.Update > _traceUntil || s.Update < _traceNext) return;
            _traceNext = s.Update + 15;
            foreach (var a in s.Actors)
            {
                if (!GameStateView.Drawn(a) || world.ActorModel(a.Slot) is not { } instance) continue;
                _line.Clear();
                cloth.Describe(a.Slot, instance, _line, false);
                // nothing to say about a character with no cloth surface and no segment in the frame
                if (instance.Cloth.Count == 0 && _line.ToString().Contains(": 0 segment(s)")) continue;
                Debug.Log($"ffx pose: trace {s.World.Level} update {s.Update} {a.Model}#{a.Slot}: {_line}");
            }
        }

        /// <summary>
        /// Lane B227 (<c>--pose-warp=MAP,ENT</c>): jumps to the room and ends once its models are posed; the watch
        /// starts there. The time limit is the jump's alone: a room that never settles fails the run.
        /// </summary>
        private IEnumerator Warp(GameHost host, int map, int entrance)
        {
            var world = StateView3D.Instance;
            string from = world.MapLevel;
            Debug.Log($"ffx pose: warp to map {map} entrance {entrance} asked from {from}");
            // lane B275: the native gate reads the field state only once asked, so a jump asked cold is refused; ask the
            // pre-check until it clears (as the room-warp self-test does), 10 s at most, and say why when it never does.
            // Any refusal is waited out, not only "checking": just after a load the gate also says fade or no control
            string? why = FFXU.Interop.FfxGame.MapJumpChecking;
            double asked = Time.realtimeSinceStartupAsDouble;
            while (!_finish && host.Game != null && Time.realtimeSinceStartupAsDouble - asked < 10
                   && (why = host.Game.MapJumpRefusal(map, entrance)) != null)
                yield return null;
            if (_finish) yield break;
            if (host.Game == null) { _warpError = $"cannot jump to map {map} entrance {entrance}: no game"; yield break; }
            if (why != null || !host.Game.RequestMapJump(map, entrance))
            {
                _warpError = $"cannot jump to map {map} entrance {entrance}: {why ?? host.Game.LastError}";
                yield break;
            }
            double start = Time.realtimeSinceStartupAsDouble;
            string seen = from;
            bool arrived = false;
            // B309 review: control as before (unless --pose-warp-scene), else the grace in rooms that open in a cutscene
            var gate = new WarpWait.ControlOrGrace();
            while (!_finish && Time.realtimeSinceStartupAsDouble - start < 60)
            {
                var s = host.View.Current;
                if (s != null)
                {
                    // lane B275: a sphere's own map can play in the very level the save stands in (bsmm0000, map 252,
                    // is a scene in bsil00), so the map number arriving counts too
                    if (!arrived && (s.World.Level != from || s.World.Map == map))
                    {
                        arrived = true;
                        seen = s.World.Level;
                        Debug.Log($"ffx pose: warped to {seen} (map {s.World.Map}) after {Time.realtimeSinceStartupAsDouble - start:F1} s");
                    }
                    if (arrived && s.World.Level != seen) seen = s.World.Level;
                    if (arrived && s.World.Level == seen && (_warpScene ? WarpWait.IsReady(host, map) : gate.Step(host, map, Time.realtimeSinceStartupAsDouble))
                        && Ready(world!, s))
                    {
                        // lane B227 review: the jump is done. The flag was never cleared, so the update went on returning
                        // at "warping" and the run neither watched nor failed (it ended at the run limit)
                        _warpMap = 0;
                        _warping = false;
                        yield break;
                    }
                }
                yield return null;
            }
            if (!_finish) _warpError = arrived
                ? $"{seen} (map {map} entrance {entrance}) gave no {(_warpScene ? "" : "field control with its ")}models posed in 60 s"
                : $"the jump to map {map} entrance {entrance} did not leave {from} in 60 s";
        }

        private void Watch(GameHost host, StateView3D world, Snapshot s, double now)
        {
            if (_entered == 0)
            {
                if (!Ready(world, s)) return;
                _entered = now;
                if (_clipFrames > 0 && _closeUp == null && _shotDir != null && !_watchClipping && !_clipFade)
                {
                    _watchClipping = true;
                    StartCoroutine(WatchClip(host, _clipFrames));
                }
            }
            TraceWatchActor(host, world, s);
            if (_spikesAll) _census.Sample(world, s, host.View.Alpha, allActors: true);
            bool watchElapsed = now - _entered > _watch;
            string cover = _closeUpWait >= 0 && !_closeUpUnderCover ? CoverText(s) : "";
            var watchEnd = EvaluateWatchEnd(
                watchElapsed, _watchClipping, _closing,
                waitingForCloseUp: _closeUpWait >= 0,
                hasCloseUp: _closeUps > 0,
                coverUp: cover.Length > 0,
                now: now,
                waitStart: _closeUpWait);
            if (watchEnd == WatchEndOutcome.Pass)
            {
                Report(host, s, "watch-end");
                if (_spikesAll)
                {
                    foreach (var line in _census.Lines) Debug.Log($"ffx pose: spike {line}");
                    Debug.Log($"ffx pose: spike census: {_census.Summary()}");
                }
                Finish(true, $"watched {_watch:F0} s, to {s.World.Level}: {_reports} report(s)" + (_spikesAll ? $"; {_census.Summary()}" : ""));
                return;
            }
            if (watchEnd == WatchEndOutcome.FailCover)
            {
                Report(host, s, "watch-end");
                string whyCover = cover.Length > 0 ? cover : "scene not ready after cover";
                Finish(false, $"close-up of {_closeUp} waited {CloseUpWaitSeconds:0} s for the screen cover after the watch ended ({whyCover})");
                return;
            }
            // --pose-fight chooses battle actions on purpose (in battle the game may report the player in control);
            // --pose-tap alone stays as it was: Confirm whenever the player has no control
            if (_tap && _fight && s.World.Battle && now >= _nextTap) FightOn(host, s, now);
            else if (_tap && now >= _nextTap && !s.World.PlayerControl && SelfTestInput.TapIfIdle(host, Confirm, 3)) _nextTap = now + 0.7;
            if (!Ready(world, s)) { _watchSettle = -1; return; }
            // lane B227: a close-up held back by a screen fade goes as soon as the screen is clear
            if (_closeUpWait >= 0 && !_closing) TryCloseUp(world, s, now);
            if (watchElapsed) return;
            int unmatched = EffectsRuntime.Instance?.Cloth.Shown.Unmatched ?? 0;
            string tag = s.World.Level != _watchLevel ? "watch-map" : unmatched != _watchUnmatched ? "watch-cloth" : now >= _nextReport ? "watch" : "";
            if (tag.Length == 0) { _watchSettle = -1; return; }
            // a moment for the new room's characters and their first cloth frames
            if (_watchSettle < 0) _watchSettle = now;
            if (now - _watchSettle < (tag == "watch" ? 0 : 1.0)) return;
            _watchSettle = -1; _watchLevel = s.World.Level; _watchUnmatched = unmatched; _nextReport = now + 10;
            Report(host, s, tag);
            TryCloseUp(world, s, now);
        }

        /// <summary>
        /// Lane B227: the close-up goes once nothing covers the screen, and at most 20 s after it was first asked. The
        /// guad06 opening scene's clips caught the game's own fade-in from black (its screen filter's fade slot): a
        /// clip begun at game update 168 started at x 0.77 of its brightness and needed 18 frames to clear it, one
        /// begun at 170 at x 0.89, one at 173 with nothing, the hair sway on or off alike. The update a clip began at
        /// was a matter of when the HD models had finished loading. <c>--pose-closeup-under-cover</c> keeps the old
        /// way for a "before" picture.
        /// </summary>
        private void TryCloseUp(StateView3D world, Snapshot s, double now)
        {
            if (_closeUp == null || _shotDir == null || _closing || _closeUpFrame == Time.frameCount) return;
            string cover = _closeUpUnderCover ? "" : CoverText(s);
            bool firstSight = cover.Length > 0 && _closeUpWait < 0;
            if (CloseUpWaits(cover.Length > 0, now, ref _closeUpWait))
            {
                if (firstSight) Debug.Log($"ffx pose: close-up of {_closeUp} waits for the screen: {cover}");
                return;
            }
            if (cover.Length > 0) Debug.LogError($"ffx pose: close-up under a cover still up after 20 s: {cover}");
            else if (_closeUpWait >= 0) Debug.Log($"ffx pose: close-up: the screen cleared after {now - _closeUpWait:F2} s");
            _closeUpWait = -1;
            _closeUpFrame = Time.frameCount;
            CloseUp(world, s);
        }

        /// <summary>Lane B230 (e): watch-end outcome when checking pending clips, close-ups, and screen-cover waits.</summary>
        internal enum WatchEndOutcome
        {
            Continue,
            Wait,
            Pass,
            FailCover,
        }

        internal const double CloseUpWaitSeconds = 20.0;

        /// <summary>
        /// Lane B230 (e): decides whether <see cref="Watch"/> continues, waits for an in-flight clip/close-up or a
        /// screen cover within <see cref="CloseUpWaitSeconds"/>, finishes as PASS, or FAILS because a cover outlasted
        /// both the watch and the wait bound without a close-up being taken.
        /// </summary>
        internal static WatchEndOutcome EvaluateWatchEnd(
            bool watchElapsed,
            bool watchClipping,
            bool closing,
            bool waitingForCloseUp,
            bool hasCloseUp,
            bool coverUp,
            double now,
            double waitStart)
        {
            if (!watchElapsed) return WatchEndOutcome.Continue;
            if (watchClipping || closing) return WatchEndOutcome.Wait;
            if (waitingForCloseUp && !hasCloseUp)
            {
                if (waitStart >= 0 && now - waitStart < CloseUpWaitSeconds)
                    return WatchEndOutcome.Wait;
                if (!coverUp && waitStart >= 0 && now - waitStart < CloseUpWaitSeconds + 1.0)
                    return WatchEndOutcome.Wait;
                return WatchEndOutcome.FailCover;
            }
            return WatchEndOutcome.Pass;
        }

        /// <summary>
        /// Lane B227 (review): whether the close-up waits for the screen. A cover holds it for at most 20 s from the first
        /// frame it was seen: <paramref name="waitStart"/> is that moment (-1 while no wait has begun) and is set here.
        /// The lane counted the 20 s from -1, so a cover first seen 19 s or later after the player started (a slow first
        /// load, a room warp) let the close-up go at once, under the fade it was to miss.
        /// </summary>
        internal static bool CloseUpWaits(bool coverUp, double now, ref double waitStart)
        {
            if (!coverUp) return false;
            if (waitStart < 0) waitStart = now;
            return now - waitStart < CloseUpWaitSeconds;
        }

        /// <summary>
        /// What covers the screen, each 0..1: the game's own fade (the screen filter's fade slot in the update shown),
        /// the effects' screen fade and full-screen black cover, FFXU's loading screen.
        /// </summary>
        private static (float Game, float Fade, float Black, float Loading) Cover(Snapshot? s)
        {
            var f = EffectsRuntime.Instance?.Fade;
            return (global::FFXU.Runtime.Looks.Foliage.FoliageRuntime.FadeFilterAlpha(s), f?.Colour.a ?? 0f, f?.OverlayBlackAlpha ?? 0f,
                global::FFXU.Runtime.Setup.LoadingScreen.Instance is { Shown: true } load ? load.Alpha : 0f);
        }

        /// <summary>What covers the screen (empty when nothing does).</summary>
        private static string CoverText(Snapshot? s)
        {
            var c = Cover(s);
            bool held = ScreenFilterView.HoldBlack;
            float most = Mathf.Max(Mathf.Max(c.Game, c.Fade), Mathf.Max(c.Black, c.Loading));
            if (most <= 0.02f && !held) return "";
            return $"cover {most:F2} (game fade {c.Game:F2}, effects fade {c.Fade:F2}, black cover {c.Black:F2}, "
              + $"loading screen {c.Loading:F2}{(held ? ", black held" : "")})";
        }

        /// <summary>
        /// Lane B22 (<c>--pose-closeup=MODEL</c>, with <c>--pose-shots</c>): after a watch report, pictures of that
        /// character's head from the front and from behind, to show which of its parts are drawn (Rikku's goggles).
        /// The camera is moved for those frames only.
        /// </summary>
        private void CloseUp(StateView3D world, Snapshot s)
        {
            foreach (var a in s.Actors)
            {
                if (a.Model != _closeUp || !GameStateView.Drawn(a) || world.ActorModel(a.Slot) is not { } model) continue;
                var bounds = new Bounds();
                bool any = false;
                foreach (var part in model.Parts)
                {
                    if (part.Renderer == null || !part.Renderer.enabled) continue;
                    if (!any) { bounds = part.Renderer.bounds; any = true; } else bounds.Encapsulate(part.Renderer.bounds);
                }
                if (!any) return;
                // the head: the top sixth of the character, faced the way the character faces
                float h = bounds.size.y;
                var head = new Vector3(bounds.center.x, bounds.max.y - h / 12, bounds.center.z);
                if (_lie != 0f && _lieBody == null)
                {
                    // lane B305: lay the body down first (its root turned about its side axis, lifted a little so it
                    // lies on the floor, not in it), let the hair hang, then come back here for the shots
                    var root = model.Root.transform;
                    _lieSide = root.right; _lieSide.y = 0;
                    if (_lieSide.sqrMagnitude < 1e-6f) _lieSide = Vector3.right;
                    _lieSide.Normalize();
                    _lieHeight = h;
                    _lieSlot = a.Slot;
                    _lieBody = new StateView3D.BodyOverride
                    {
                        OwnsRoot = true,
                        RootPosition = root.position + Vector3.up * h * .08f,
                        RootRotation = Quaternion.AngleAxis(_lie, _lieSide) * root.rotation,
                    };
                    _lieBody.Anchor = _lieBody.RootPosition;
                    if (!world.SetOverride(a.Slot, _lieBody)) { Finish(false, $"cannot lay {a.Model} down"); return; }
                    Debug.Log($"ffx pose: lie {a.Model} back {_lie:0} degrees about ({_lieSide.x:F2}, {_lieSide.z:F2}); shots in {_lieSettle:F1} s");
                    _closing = true;
                    StartCoroutine(AfterLying(world));
                    return;
                }
                var facing = Facing(model, a.Model);
                float distance = h * _closeDistance * .01f;
                if (_lieBody != null)
                {
                    // the head from its bone (the bounds lie along the floor now), the camera beside the body
                    h = _lieHeight;
                    distance = h * _closeDistance * .01f;
                    facing = _lieSide;
                    if (model.HairInfo is { } li && model.HairRenderer != null && model.HairRenderer.bones[li.HeadUnityBone] is { } hb)
                        head = (hb.localToWorldMatrix * li.HeadBindPose).MultiplyPoint3x4(li.HeadCenterBind);
                    var prev = _stopTracking;
                    var body = _lieBody; var slot = _lieSlot;
                    _stopTracking = () => { prev?.Invoke(); if (world != null && world.OverrideOf(slot) == body) world.SetOverride(slot, null); };
                }
                // lane B191: a still clip frames the whole body from its front quarter (every vertex in view)
                if (_clipStill) { head = bounds.center; facing = Quaternion.AngleAxis(50f, Vector3.up) * facing; distance = bounds.extents.magnitude * 3.4f; }
                // lane B225: what the close-up draws, one line per renderer, so the picture can be read against the
                // material rule (blend, cut, queue, the card variant, the shadow caster)
                int srcId = Shader.PropertyToID("_SrcBlend"), dstId = Shader.PropertyToID("_DstBlend"), cutId = Shader.PropertyToID("_AlphaThreshold");
                foreach (var part in model.Parts)
                {
                    if (part.Renderer == null || !part.Renderer.enabled || part.Renderer.sharedMaterials.Length == 0) continue;
                    var sb = new System.Text.StringBuilder(160);
                    // lane B227: the hair submeshes say so and print their real cast state (the material's caster pass and
                    // the renderer's mode); the run fails when a hair submesh still casts
                    bool rendererCasts = part.Renderer.shadowCastingMode == UnityEngine.Rendering.ShadowCastingMode.On;
                    int[]? hairSubs = null;
                    if (model.HairSubmeshesByRenderer != null && model.HairSubmeshesByRenderer.TryGetValue(part.Renderer, out var byRenderer))
                        hairSubs = byRenderer;
                    else if (ReferenceEquals(model.HairRenderer, part.Renderer) && model.HairInfo != null)
                        hairSubs = model.HairInfo.HairSubmeshes;
                    var materials = part.Renderer.sharedMaterials;
                    for (int i = 0; i < materials.Length; i++)
                    {
                        var m = materials[i];
                        if (m == null) { sb.Append(" [null]"); continue; }
                        float src = m.HasProperty(srcId) ? m.GetFloat(srcId) : -1, dst = m.HasProperty(dstId) ? m.GetFloat(dstId) : -1;
                        float cut = m.HasProperty(cutId) ? m.GetFloat(cutId) : -1;
                        bool hair = hairSubs != null && Array.IndexOf(hairSubs, i) >= 0;
                        bool casts = rendererCasts && m.GetShaderPassEnabled("ShadowCaster");
                        if (hair && casts) _hairStillCasting++;
                        sb.Append($" [{m.shader.name} b={src:0}/{dst:0} cut={cut:F2} q{m.renderQueue}")
                          .Append(m.IsKeywordEnabled("FFX_CHAR_GLASS") ? " GLASS" : "")
                          .Append(hair ? (casts ? " HAIR casts" : " HAIR no cast") : casts ? " casts" : "").Append(']');
                    }
                    Debug.Log($"ffx pose: close-up materials {a.Model}: {sb} (renderer {(rendererCasts ? "casts" : "does not cast")})");
                }
                // --pose-head: follow the actual skinned head, not the bounds of long accessories; distance in tenths of a head radius.
                if (GameSettings.Flag("pose-head") && model.HairInfo != null && model.HairRenderer != null)
                {
                    var info = model.HairInfo;
                    var bone = model.HairRenderer.bones[info.HeadUnityBone];
                    // Optional diagnostic replay: the party normally stands still in a command window.
                    // Supply a per-character walk motion number, then stage a repeatable turn over the clip.
                    int motion = GameSettings.Int("pose-stride", -1);
                    var walk = motion < 0 ? null : ReserveIdle.Clip.Parse(Interop.FfxGame.ClassicMotionClip(a.Model, motion));
                    if (motion >= 0 && walk == null) { Finish(false, $"missing {a.Model} stride {motion:x}"); return; }
                    var root = world.ActorRoot(a.Slot)!;
                    var initial = root.position;
                    var rotation = root.rotation;
                    var body = new StateView3D.BodyOverride { Direct = true, OwnsRoot = true };
                    var bones = new List<Transform>();
                    var elements = new List<int>();
                    if (walk != null)
                    {
                        if (world.OverrideOf(a.Slot) != null || !world.Skeleton(a.Slot, bones, new List<int>(), elements, new List<Matrix4x4>()))
                        { Finish(false, $"cannot stage {a.Model}"); return; }
                        Debug.Log($"ffx pose: stride {a.Model} {motion:x}, {walk.Frames} frames at {walk.Fps} Hz");
                    }
                    void Place(StateView3D view, GameStateView state)
                    {
                        if (walk == null || _strideFrame < 0 || view != world || view.ActorModel(a.Slot) != model) return;
                        float angle = Mathf.PI * Mathf.Clamp01(_strideFrame / 120f);
                        body.RootPosition = initial + rotation * (new Vector3(Mathf.Cos(angle) - 1f, 0, -Mathf.Sin(angle)) * 6f);
                        body.RootRotation = rotation * Quaternion.AngleAxis(angle * Mathf.Rad2Deg, Vector3.up);
                        body.Anchor = body.RootPosition;
                        if (view.OverrideOf(a.Slot) == null) view.SetOverride(a.Slot, body);
                    }
                    void TrackHead(StateView3D view, GameStateView state)
                    {
                        if (bone == null || StateView3D.ClassicCamera is not { } cam) return;
                        if (walk != null && view.OverrideOf(a.Slot) == body)
                            for (int i = 0; i < bones.Count; i++)
                            {
                                if (bones[i] == null || (uint)elements[i] >= (uint)walk.Bones) continue;
                                walk.Sample(elements[i], _strideFrame / 60f, out var pos, out var rot, out var scale);
                                bones[i].SetLocalPositionAndRotation(pos, rot);
                                bones[i].localScale = scale;
                            }
                        var matrix = bone.localToWorldMatrix * info.HeadBindPose;
                        var at = matrix.MultiplyPoint3x4(info.HeadCenterBind);
                        var forward = matrix.MultiplyVector(Vector3.back).normalized;
                        var up = matrix.MultiplyVector(Vector3.down).normalized;
                        var direction = Quaternion.AngleAxis(_headAngle, up) * forward + up * (_closeLift * .01f);
                        var eye = at + direction * (matrix.MultiplyVector(Vector3.right).magnitude * info.Profile.HeadColliderRadius * _closeDistance * .1f);
                        cam.transform.SetPositionAndRotation(eye, Quaternion.LookRotation(at - eye, up));
                    }
                    if (model.HairDraws != null && _clipFrames > 0)
                        _sheetProbe = new Looks.Hair.PartyHairRootsSelfTest.SheetProbe(model);
                    StateView3D.AfterActors += TrackHead;
                    if (walk != null) StateView3D.BeforeActors += Place;
                    _stopTracking = () =>
                    {
                        StateView3D.AfterActors -= TrackHead;
                        StateView3D.BeforeActors -= Place;
                        if (world != null && world.OverrideOf(a.Slot) == body) world.SetOverride(a.Slot, null);
                        _strideFrame = -1;
                    };
                }
                _closeUps++;
                StartCoroutine(CloseUpShots(world, head, facing, distance, $"closeup-{a.Model}-{++_shots:00}", s.Update));
                return;
            }
        }
        /// <summary>
        /// The horizontal way a character's face points. The game builds its characters facing -z of their root (the bind
        /// pose is y-down, rolled half a turn about z, which leaves z where it was), so the root's forward is the back of
        /// the head. Until the B225 review the close-up took it for the front and photographed the face from "behind".
        /// </summary>
        internal static Vector3 FacingOf(Transform root)
        {
            var facing = -root.forward; facing.y = 0;
            if (facing.sqrMagnitude < 1e-6f) facing = Vector3.back;
            return facing.normalized;
        }

        /// <summary>
        /// Where a camera stands relative to the head: along the way the face points (negative: behind it) and above it.
        /// </summary>
        internal static (float Along, float Above) Offset(Vector3 eye, Vector3 head, Vector3 facing) =>
            (Vector3.Dot(eye - head, facing), eye.y - head.y);

        /// <summary>
        /// The mesh's own word on the facing, from its bind pose: the top tenth of the figure's height is its head and the
        /// tenth under that its neck; returns where the head's centre stands beside the neck's, flattened (zero when a band
        /// is empty). A face and nose are ahead of the neck; a horn, a mane or hair rolled up at the back are not.
        /// </summary>
        internal static Vector3 AheadOfNeck(IReadOnlyList<Vector3> points)
        {
            if (points.Count < 4) return Vector3.zero;
            float top = float.NegativeInfinity, bottom = float.PositiveInfinity;
            foreach (var p in points) { if (p.y > top) top = p.y; if (p.y < bottom) bottom = p.y; }
            float band = (top - bottom) / 10;
            var head = Vector3.zero; var neck = Vector3.zero; int heads = 0, necks = 0;
            foreach (var p in points)
            {
                if (p.y >= top - band) { head += p; heads++; }
                else if (p.y >= top - 2 * band) { neck += p; necks++; }
            }
            if (heads == 0 || necks == 0) return Vector3.zero;
            var d = head / heads - neck / necks; d.y = 0;
            return d;
        }

        /// <summary>The close-up model's vertices in its bind pose, in the world (every main bone's, at most a few thousand).</summary>
        private static List<Vector3> BindPoints(ClassicLibrary.Instance model)
        {
            var points = new List<Vector3>();
            foreach (var part in model.Parts)
            {
                if (part.Renderer is not SkinnedMeshRenderer skin || skin.sharedMesh is not { isReadable: true } mesh) continue;
                var bind = mesh.bindposes; var bones = skin.bones; var weights = mesh.boneWeights; var vertices = mesh.vertices;
                if (bind == null || bones == null || weights == null || vertices == null || bind.Length != bones.Length) continue;
                int stride = Math.Max(1, vertices.Length / 4000);
                for (int i = 0; i < vertices.Length && i < weights.Length; i += stride)
                {
                    int bone = weights[i].boneIndex0;
                    if ((uint)bone >= (uint)bind.Length) continue;
                    points.Add(skin.transform.TransformPoint(bind[bone].inverse.MultiplyPoint3x4(vertices[i])));
                }
            }
            return points;
        }

        private Vector3 Facing(ClassicLibrary.Instance model, string name)
        {
            var facing = FacingOf(model.Root.transform);
            var root = model.Root.transform.forward; root.y = 0;
            var mesh = AheadOfNeck(BindPoints(model));
            float angle = mesh.sqrMagnitude > 1e-10f ? Vector3.Angle(mesh, facing) : -1f;
            string says = angle < 0 ? "no skinned mesh" : angle > 90f ? "the other way, DISAGREES" : "the same way";
            Debug.Log($"ffx pose: close-up facing {name}: root forward ({root.x:F2}, {root.z:F2}), used -root forward ({facing.x:F2}, {facing.z:F2}); "
              + $"mesh: the head's centre stands {mesh.magnitude:F3} from the neck's centre toward ({mesh.x:F2}, {mesh.z:F2}), {angle:0} degrees from it: {says}");
            return facing;
        }

        /// <summary>
        /// Lane B225: where the close-up camera stands for <paramref name="turn"/> degrees round the head from the way the
        /// character faces (0 in front, 180 behind), lifted by <paramref name="lift"/> of its <paramref name="distance"/>.
        /// </summary>
        internal static Vector3 CloseUpFrom(Vector3 head, Vector3 facing, float distance, float turn, float lift) =>
            head + Quaternion.AngleAxis(turn, Vector3.up) * facing * distance + Vector3.up * distance * lift;

        private Action? _stopTracking;

        private IEnumerator AfterLying(StateView3D world)
        {
            float until = Time.realtimeSinceStartup + _lieSettle;
            while (Time.realtimeSinceStartup < until) yield return null;
            _closing = false;
            if (GameHost.Instance?.View.Current is { } now && world != null) CloseUp(world, now);
        }
        private float _headAngle;
        private int _strideFrame = -1;
        private Looks.Hair.PartyHairRootsSelfTest.SheetProbe? _sheetProbe;

        private IEnumerator CloseUpShots(StateView3D world, Vector3 head, Vector3 facing, float distance, string name, uint update)
        {
            _closing = true;
            float start = _clipStill ? 0f : _closeTurn, lift = _clipStill ? .1f : _closeLift * .01f;
            // the two stills: from the start angle and from its opposite (from the front as before; else named by angle)
            foreach (float turn in _stopTracking == null ? new[] { start, start + 180f } : new[] { start, start + 180f, start + 270f })
            {
                string side = start == 0f && _stopTracking == null ? (turn == 0f ? "front" : "back") : $"t{turn % 360f:000}";
                Vector3 eye = CloseUpFrom(head, facing, distance, turn, lift);
                _headAngle = turn;
                world.CloseUp = (eye, head);
                yield return null; yield return null;
                yield return new WaitForEndOfFrame();
                string file = Path.Combine(Path.GetFullPath(_shotDir!), $"{name}-{side}.png");
                ScreenCapture.CaptureScreenshot(file);
                yield return null;
                string cover = CoverText(GameHost.Instance?.View.Current);
                Debug.Log($"ffx pose: close-up {file} at update {update}, screen {(cover.Length > 0 ? cover : "clear")}");
                LogShot($"{name}-{side}", eye, head, facing, turn, lift);
                // lane B305: what the hanging strands did for this picture
                Debug.Log($"ffx pose: close-up {name}-{side} strands: {Looks.Hair.PartyHairRuntime.ActiveStrands} stepped"
                    + $"{(Looks.Hair.PartyHairRuntime.StrandsEnabled ? "" : " (off)")}, hang {Looks.Hair.PartyHairRuntime.LastHang:F2}, "
                    + $"largest offset {Looks.Hair.PartyHairRuntime.LastMaxStrandOffset:F2}");
            }
            if (_clipFrames > 0)
            {
                // lane B40: one clip, the camera turning from the front half way round the head, every frame at 60 fps
                int frames = _clipFrames;
                _clipFrames = 0;
                string dir = Path.Combine(Path.GetFullPath(_shotDir!), $"clip-{name}");
                Directory.CreateDirectory(dir);
                using var csv = new StreamWriter(Path.Combine(dir, "clip.csv"));
                csv.WriteLine("frame,update,real_time_s,gamefade,fade,black,loading");
                for (int k = 0; k < frames; k++)
                {
                    float turn = start + (_clipStill ? 0f : _closeSweep * k / Math.Max(1, frames - 1));
                    Vector3 eye = CloseUpFrom(head, facing, distance, turn, lift);
                    _headAngle = turn;
                    _strideFrame = k;
                    world.CloseUp = (eye, head);
                    if (k == 0 || k == frames - 1) LogShot($"{name} clip frame {k}", eye, head, facing, turn, lift);
                    yield return new WaitForEndOfFrame();
                    _sheetProbe?.Sample();
                    // read back on the GPU and encode off the main thread, so keeping a frame does not stall the next
                    var rt = RenderTexture.GetTemporary(Screen.width, Screen.height, 0, RenderTextureFormat.ARGB32);
                    ScreenCapture.CaptureScreenshotIntoRenderTexture(rt);
                    string file = Path.Combine(dir, $"{k:0000}.jpg");
                    int w = rt.width, h = rt.height;
                    System.Threading.Interlocked.Increment(ref _clipPending);
                    UnityEngine.Rendering.AsyncGPUReadback.Request(rt, 0, TextureFormat.RGBA32, request =>
                    {
                        RenderTexture.ReleaseTemporary(rt);
                        if (request.hasError) { System.Threading.Interlocked.Decrement(ref _clipPending); return; }
                        var data = new Unity.Collections.NativeArray<byte>(request.GetData<byte>(), Unity.Collections.Allocator.Persistent);
                        System.Threading.Tasks.Task.Run(() =>
                        {
                            try
                            {
                                var jpg = ImageConversion.EncodeNativeArrayToJPG(data, UnityEngine.Experimental.Rendering.GraphicsFormat.R8G8B8A8_SRGB, (uint)w, (uint)h, 0, 92);
                                File.WriteAllBytes(file, jpg.ToArray());
                                jpg.Dispose();
                            }
                            finally { data.Dispose(); System.Threading.Interlocked.Decrement(ref _clipPending); }
                        });
                    });
                    var cover = Cover(GameHost.Instance?.View.Current);
                    csv.WriteLine($"{k},{GameHost.Instance?.View.Current?.Update ?? 0},{Time.realtimeSinceStartupAsDouble:F4},{cover.Game:F3},{cover.Fade:F3},{cover.Black:F3},{cover.Loading:F3}");
                }
                for (int wait = 0; wait < 600 && System.Threading.Volatile.Read(ref _clipPending) > 0; wait++) yield return null;
                csv.WriteLine($"# rows from the top: {!SystemInfo.graphicsUVStartsAtTop}");
                _sheetProbe?.Report(name);
                _sheetProbe = null;
                Debug.Log($"ffx pose: clip {dir}, {frames} frame(s) at update {update}");
            }
            _stopTracking?.Invoke();
            _stopTracking = null;
            world.CloseUp = null;
            _closing = false;
        }

        /// <summary>
        /// The camera's numbers for one shot (where it stands along the facing and above the head), and an error when a shot
        /// asked from behind stands in front or one asked from above under the head.
        /// </summary>
        private static void LogShot(string shot, Vector3 eye, Vector3 head, Vector3 facing, float turn, float lift)
        {
            var offset = Offset(eye, head, facing);
            bool behind = Mathf.Abs(Mathf.DeltaAngle(turn, 180f)) < 90f;
            Debug.Log($"ffx pose: close-up {shot}: turn {turn:0}, lift {lift:0.00}: eye ({eye.x:F2}, {eye.y:F2}, {eye.z:F2}), head ({head.x:F2}, {head.y:F2}, "
              + $"{head.z:F2}), facing ({facing.x:F2}, {facing.z:F2}): {offset.Along:F2} along the facing ({(behind ? "behind" : "in front")}), {offset.Above:F2} above the head");
            if (Mathf.Abs(Mathf.Cos(turn * Mathf.Deg2Rad)) > 1e-5f && (behind ? offset.Along >= 0f : offset.Along <= 0f))
                Debug.LogError($"ffx pose: close-up {shot}: turn {turn:0} must stand {(behind ? "behind" : "in front of")} the head, it stands {offset.Along:F2} along the facing");
            if (lift > 0f ? offset.Above <= 0f : lift < 0f && offset.Above >= 0f)
                Debug.LogError($"ffx pose: close-up {shot}: lift {lift:0.00} must stand {(lift > 0f ? "above" : "under")} the head, it stands {offset.Above:F2} above it");
        }

        private IEnumerator WatchClip(GameHost host, int frames)
        {
            string dir = Path.Combine(Path.GetFullPath(_shotDir!), "watch-clip");
            Directory.CreateDirectory(dir);
            using var csv = new StreamWriter(Path.Combine(dir, "clip.csv"));
            csv.WriteLine("frame,update,alpha,cut,real_time_s");
            for (int k = 0; k < frames && !_finish; k++)
            {
                yield return new WaitForEndOfFrame();
                if (_finish) break;
                var rt = RenderTexture.GetTemporary(Screen.width, Screen.height, 0, RenderTextureFormat.ARGB32);
                ScreenCapture.CaptureScreenshotIntoRenderTexture(rt);
                string file = Path.Combine(dir, $"{k:0000}.jpg");
                int w = rt.width, h = rt.height;
                System.Threading.Interlocked.Increment(ref _clipPending);
                UnityEngine.Rendering.AsyncGPUReadback.Request(rt, 0, TextureFormat.RGBA32, request =>
                {
                    RenderTexture.ReleaseTemporary(rt);
                    if (request.hasError) { System.Threading.Interlocked.Decrement(ref _clipPending); return; }
                    var data = new Unity.Collections.NativeArray<byte>(request.GetData<byte>(), Unity.Collections.Allocator.Persistent);
                    System.Threading.Tasks.Task.Run(() =>
                    {
                        Unity.Collections.NativeArray<byte> jpg = default;
                        try
                        {
                            jpg = ImageConversion.EncodeNativeArrayToJPG(data, UnityEngine.Experimental.Rendering.GraphicsFormat.R8G8B8A8_SRGB, (uint)w, (uint)h, 0, 90);
                            File.WriteAllBytes(file, jpg.ToArray());
                        }
                        finally
                        {
                            if (jpg.IsCreated) jpg.Dispose();
                            data.Dispose();
                            System.Threading.Interlocked.Decrement(ref _clipPending);
                        }
                    });
                });
                var v = host.View;
                csv.WriteLine($"{k},{v.Current?.Update ?? 0},{v.Alpha:F3},{(v.Cut ? 1 : 0)},{Time.realtimeSinceStartupAsDouble:F4}");
            }
            for (int wait = 0; wait < 600 && System.Threading.Volatile.Read(ref _clipPending) > 0; wait++) yield return null;
            csv.WriteLine($"# rows from the top: {!SystemInfo.graphicsUVStartsAtTop}");
            Debug.Log($"ffx pose: watch clip {dir}, {frames} frame(s)");
            _watchClipping = false;
        }

        /// <summary>
        /// Lane B447: <c>--pose-clip-fade</c> starts the watch clip on the update the game starts fading the watched
        /// actor (a cutscene death), during a walk too (a scene the walk set off plays while it still waits).
        /// </summary>
        private void ClipOnFade(GameHost host, Snapshot s)
        {
            if (!_clipFade || _fadeClipped || _watchActor == null || _clipFrames <= 0 || _shotDir == null || _watchClipping) return;
            foreach (var a in s.Actors)
            {
                if (a.Model != _watchActor) continue;
                if (_fadeAlpha >= 0f && a.Drawn && _fadeAlpha - a.Alpha > 0.01f)
                {
                    _watchClipping = _fadeClipped = true;
                    Debug.Log($"ffx pose: {a.Model} fades ({_fadeAlpha:F2} -> {a.Alpha:F2}) at update {s.Update}: clip starts");
                    StartCoroutine(WatchClip(host, _clipFrames));
                }
                _fadeAlpha = a.Alpha;
                return;
            }
        }

        private void TraceWatchActor(GameHost host, StateView3D world, Snapshot s)
        {
            if (_watchActor == null || s.Update == _lastTracedUpdate) return;
            _lastTracedUpdate = s.Update;
            if (_actorTrace == null && _shotDir != null)
            {
                Directory.CreateDirectory(_shotDir);
                _actorTrace = new StreamWriter(Path.Combine(Path.GetFullPath(_shotDir), $"trace-{_watchActor.Replace(',', '+')}.txt")) { AutoFlush = true };
            }
            var cloth = EffectsRuntime.Instance?.Cloth;
            foreach (var a in s.Actors)
            {
                // lane B300: a comma list of models (every party member, to catch the one a monster ejects)
                if (a.Model != _watchActor && Array.IndexOf(_watchActor.Split(','), a.Model) < 0) continue;
                var sb = new StringBuilder();
                if (_watchActor.IndexOf(',') >= 0) sb.Append(a.Model).Append(' ');
                var rootPos = GameStateView.FieldPoint(new Vector3(a.Position[0], a.Position[1], a.Position[2]));
                var rootM = GameStateView.FieldTransform(a.World);
                sb.Append($"u={s.Update} t={Time.realtimeSinceStartupAsDouble - _entered:F3}s cut={(host.View.Cut ? 1 : 0)} alpha={host.View.Alpha:F2} ");
                sb.Append($"id=0x{a.Id:x} slot={a.Slot} drawn={(a.Drawn ? 1 : 0)} hide=0x{a.Hidden:x} mot=0x{a.Motion:x}@{a.MotionFrame:F1} ");
                sb.Append($"par={a.Parent}:{a.ParentBone} pos={rootPos:F2} wPos={rootM.Origin:F2} ");
                // lane B300: what FFXU draws of it (root on/off, its layer, the game's alpha and flags)
                var drawnRoot = world.ActorRoot(a.Slot);
                sb.Append($"a={a.Alpha:F2} f2=0x{a.Flags2:x} ffxu={(drawnRoot == null ? "-" : drawnRoot.gameObject.activeInHierarchy ? "on" : "off")}");
                if (drawnRoot != null) sb.Append($":L{drawnRoot.gameObject.layer}@{drawnRoot.position:F1}");
                sb.Append(' ').Append(world.VfxTrace(a.Slot)).Append(' ');
                sb.Append("mdls=[");
                for (int i = 0; i < a.Models.Count; i++) sb.Append(i == 0 ? "" : ",").Append($"{i}:b{a.Models[i].Base}:{(a.Models[i].Skinned ? "S" : "R")}");
                sb.Append("] bones=[");
                for (int i = 0; i < a.Bones.Count; i++)
                {
                    var bm = a.Bones[i].Matrix;
                    var bp = GameStateView.BonePoint(a.World, bm);
                    sb.Append(i == 0 ? "" : " ").Append($"{i}:({bp.x:F2},{bp.y:F2},{bp.z:F2})");
                }
                sb.Append("] ");
                if (cloth != null && world.ActorModel(a.Slot) is { } inst)
                    cloth.TraceActor(a.Slot, inst, rootM.Origin, sb);
                if (_actorTrace != null) _actorTrace.WriteLine(sb.ToString());
                else Debug.Log($"ffx pose: actor {sb}");
            }
        }

        private static Actor? FindAeon(Snapshot s)
        {
            // lane B576: an aeon's own body first; a summon's prop (kind 3 too) only when no body is listed
            foreach (var a in s.Actors) if (SummonPlaces.IsAeon(a)) return a;
            foreach (var a in s.Actors) if (a.Kind == 3) return a;
            return null;
        }

        /// <summary>Lane B325 (<c>--pose-wait-max-hp=N</c>): fights through boss phases using Supercharge + AutoBattle + 8x
        /// speed until a living enemy has <c>MaxHp &gt;= N</c>, then turns off AutoBattle, settles at the command
        /// window, and shoots same-frame Remastered and Classic wide + close-up pictures.
        /// </summary>
        private void StepWaitMaxHp(GameHost host, StateView3D world, Snapshot s, double now)
        {
            bool reached = false;
            foreach (var b in s.Battlers)
                if (b.Index >= 20 && b.Exists && !b.Dead && b.MaxHp >= _waitMaxHp) { reached = true; break; }
            if (!reached)
            {
                if (!_phaseSpeedApplied) { host.Game!.SetSpeed(8.0); _phaseSpeedApplied = true; }
                if (now >= _nextTap)
                {
                    _nextTap = now + 0.45;
                    if (!s.Boosters.Powerup) host.Tap(0x3c); // F2 Supercharge
                    else if (!s.Boosters.AutoBattle) host.Tap(0x3e); // F4 AutoBattle
                    else SelfTestInput.TapIfIdle(host, Confirm, 2);
                }
                return;
            }
            if (!_phaseReached)
            {
                _phaseReached = true;
                _phaseReachedAt = now;
                host.Game!.SetSpeed(8.0);
                Debug.Log($"ffx pose: target phase MaxHp >= {_waitMaxHp} reached at update {s.Update}");
            }
            if (s.Boosters.AutoBattle && now >= _nextTap)
            {
                _nextTap = now + 0.5;
                host.Tap(0x3e); // turn AutoBattle off so the phase settles at a command window
                return;
            }
            if (!Ready(world, s)) return;
            // Wait for the phase-transition animation/cutscene to finish and the command window to open
            // (fallback 45 s if a boss phase has no immediate player turn).
            if (s.Menus.BattleWindow == 0 && now - _phaseReachedAt < 45.0) return;
            host.Game!.SetSpeed(1.0);
            _phaseShotRunning = true;
            StartCoroutine(CapturePhaseBothLooks(host, world));
        }

        private IEnumerator CapturePhaseBothLooks(GameHost host, StateView3D world)
        {
            var game = host.Game!;
            // Freeze game first and wait for any in-flight native update to settle so both looks see the exact same update
            game.SetPaused(true);
            float pauseWait = Time.realtimeSinceStartup + 0.6f;
            while (Time.realtimeSinceStartup < pauseWait || !game.IsPaused)
            {
                if (Time.realtimeSinceStartup > pauseWait + 2.0f) break;
                yield return null;
            }
            for (int i = 0; i < 4; i++) yield return null;

            var s = host.View.Current!;
            string dir = Path.GetFullPath(Path.Combine(Paths.Data, _shotDir ?? "phase-shots"));
            Directory.CreateDirectory(dir);
            Report(host, s, "phase");
            // Log every SkinnedMeshRenderer bounds and target bone world positions on the close-up actor
            Actor? target = null;
            foreach (var a in s.Actors)
                if (!string.IsNullOrEmpty(_closeUp) ? a.Model == _closeUp : a.Kind == 1 && GameStateView.Drawn(a))
                { target = a; break; }
            if (target == null || world.ActorModel(target.Slot) is not { } model)
            {
                game.SetPaused(false);
                Finish(false, $"phase actor '{_closeUp ?? "(monster)"}' not drawn");
                yield break;
            }
            foreach (var part in model.Parts)
            {
                if (part.Renderer == null) continue;
                var b = part.Renderer.bounds;
                Debug.Log($"ffx pose: phase part {target.Model} '{part.Renderer.name}' enabled={part.Renderer.enabled} center={b.center:F2} size={b.size:F2}");
            }
            var facing = FacingOf(model.Root.transform);
            Vector3 ComputeFocus(Snapshot snap, bool log)
            {
                Actor? cur = null;
                foreach (var a in snap.Actors) if (a.Slot == target.Slot) { cur = a; break; }
                cur ??= target;
                Vector3 pt = Vector3.zero;
                int count = 0;
                foreach (int e in _closeUpBones)
                {
                    if (e >= 0 && e < cur.Bones.Count)
                    {
                        var gp = GameStateView.BonePoint(cur.World, cur.Bones[e].Matrix);
                        if (log) Debug.Log($"ffx pose: phase bone {cur.Model} elem {e} gamePos={gp:F2}");
                        pt += gp; count++;
                    }
                }
                if (count > 0) return pt / count;
                var ab = new Bounds(); bool any = false;
                foreach (var p in model.Parts) if (p.Renderer != null && p.Renderer.enabled) { if (!any) { ab = p.Renderer.bounds; any = true; } else ab.Encapsulate(p.Renderer.bounds); }
                return new Vector3(ab.center.x, ab.max.y - ab.size.y / 6f, ab.center.z);
            }
            Vector3 focus = ComputeFocus(s, log: true);

            string[] looks = { "remastered", "classic" };
            for (int li = 0; li < looks.Length; li++)
            {
                bool classic = li == 1;
                Looks.LiveLook.Set(classic, "selftest-pose");
                // Wide shot (game camera)
                world.CloseUp = null;
                for (int i = 0; i < 6; i++) yield return null;
                yield return new WaitForEndOfFrame();
                string wideFile = Path.Combine(dir, $"wide-{looks[li]}.png");
                ScreenCapture.CaptureScreenshot(wideFile);
                yield return null;
                Debug.Log($"ffx pose: phase shot {wideFile} (look={looks[li]}, upd={host.View.Current?.Update ?? 0})");

                // Mid-face shot (whole head + eyes + mouth)
                Vector3 midEye = focus + facing * 42f + Vector3.up * 1.0f;
                world.CloseUp = (midEye, focus);
                for (int i = 0; i < 4; i++) yield return null;
                yield return new WaitForEndOfFrame();
                string midFile = Path.Combine(dir, $"face-{looks[li]}.png");
                ScreenCapture.CaptureScreenshot(midFile);
                yield return null;
                Debug.Log($"ffx pose: phase shot {midFile} eye={midEye:F2} at={focus:F2}");

                // Close-up on the eyes
                Vector3 closeEye = focus + facing * 20f + Vector3.up * 0.5f;
                world.CloseUp = (closeEye, focus);
                for (int i = 0; i < 4; i++) yield return null;
                yield return new WaitForEndOfFrame();
                string closeFile = Path.Combine(dir, $"eyes-{looks[li]}.png");
                ScreenCapture.CaptureScreenshot(closeFile);
                yield return null;
                Debug.Log($"ffx pose: phase shot {closeFile} eye={closeEye:F2} at={focus:F2}");
            }
            // Optional speed sweep (x1, x2, x4) in Remastered while unpaused
            Looks.LiveLook.Set(false, "selftest-pose");
            game.SetPaused(false);
            foreach (double sp in _phaseSpeeds)
            {
                game.SetSpeed(sp);
                float end = Time.realtimeSinceStartup + 1.2f;
                while (Time.realtimeSinceStartup < end)
                {
                    var curFocus = host.View.Current is { } curS ? ComputeFocus(curS, log: false) : focus;
                    world.CloseUp = (curFocus + facing * 28f + Vector3.up * 1.0f, curFocus);
                    yield return null;
                }
                yield return new WaitForEndOfFrame();
                string spFile = Path.Combine(dir, string.Format(System.Globalization.CultureInfo.InvariantCulture, "eyes-x{0:0.##}.png", sp));
                ScreenCapture.CaptureScreenshot(spFile);
                yield return null;
                Debug.Log($"ffx pose: phase speed shot {spFile} speed={sp}x upd={host.View.Current?.Update ?? 0}");
            }
            world.CloseUp = null;
            for (int i = 0; i < 4; i++) yield return null;
            Finish(true, $"phase MaxHp>={_waitMaxHp} captured ({target.Model})");
        }

        /// <summary>
        /// <c>--pose-fight</c> in a battle (lane B22: a scene past a battle, as Baaj's after Klikk): each fighter attacks
        /// the first target. One short press at a time, a row confirmed once the cursor has been seen on it twice, as
        /// the summon's walk does; Confirm through the battle's own talking.
        /// </summary>
        private void FightOn(GameHost host, Snapshot s, double now)
        {
            if (unchecked(s.Update - _tapAt) < 10) return;
            var m = s.Menus;
            _nextTap = now + 0.7;
            int press = Confirm;
            if (!m.BattleTarget.Open && m.BattleWindow != 0 && m.BattleIds.Length >= 2)
            {
                // the command list: its first row (Attack), which opens no list under it
                if (m.BattleDepth == 0 && m.BattleCursor != 0) press = Up;
            }
            string seen = $"{m.BattleCharacter}/{m.BattleDepth}/{m.BattleCursor}/{m.BattleTarget.Open}";
            bool settled = seen == _menuSeen;
            _menuSeen = seen;
            // RULES: a check that presses stops when stuck: a command window our presses no longer move (nobody acting)
            if (m.BattleWindow == 0 || !settled || BattleData.Shared.View.ActingActor != BattleView.NoActor) _fightSince = now;
            else if (now - _fightSince > StallSeconds) { Report(host, s, "fight-stuck"); Finish(false, $"--pose-fight stuck at window {m.BattleWindow}, {seen} in {s.World.Level} at update {s.Update}"); return; }
            if (press == Confirm && m.BattleWindow != 0 && !settled) return;
            if (seen != _fightLogged)
            {
                _fightLogged = seen;
                Debug.Log($"ffx pose: fight at update {s.Update}: window {m.BattleWindow} of character {m.BattleCharacter}, level {m.BattleDepth}, cursor {m.BattleCursor}, target {(m.BattleTarget.Open ? "open" : "closed")}, control {s.World.PlayerControl}: {(press == Confirm ? "Confirm" : "Up")}");
            }
            host.TapUpdates(press, 1);
            _tapAt = s.Update;
        }
        private string _fightLogged = "";

        /// <summary>Lane B576: the aeon leaves by <c>--pose-summon-exit</c>: Dismiss, a fight to its end, or a forced win.</summary>
        private void SummonExit(GameHost host, Snapshot s, double now)
        {
            TrackYuna(s);
            var m = s.Menus;
            // lane B576: gone = no aeon body drawn for 60 updates in a row (the Sisters hide and show in turn mid-fight,
            // so one undrawn actor is not a departure); a dismiss needs its own press first. SummonPlaces.Gone holds the rule
            bool hidden = !SummonPlaces.AnyAeonDrawn(s) && (_exit != "dismiss" || _exitPresses > 0);
            bool gone = _gone.Step(hidden, s.Update);
            if (!s.World.Battle || m.BattleEnd.Open)
            {
                // the battle's end (a won fight, a forced win): Yuna never ran off on the way
                Debug.Log($"ffx pose: summon exit {_exit}: the battle ended at update {s.Update}; Yuna at most {_yunaFar:F0} from her start");
                Finish(_yunaFar <= SummonPlaces.Reach, $"summon exit {_exit} in {_battle}: the battle ended; Yuna at most {_yunaFar:F0} from her start (limit {SummonPlaces.Reach})");
                return;
            }
            if (gone && _exit != "win")
            {
                Debug.Log($"ffx pose: summon exit {_exit}: the aeon left at update {s.Update} after {_exitPresses} press(es)");
                Report(host, s, "aeon-left");
                Next(now); _backSince = -1;
                return;
            }
            if (now - _entered > 120) { Report(host, s, "exit-stuck"); Finish(false, $"summon exit {_exit}: the aeon did not leave in 120 s ({_exitPresses} press(es), window {m.BattleWindow}/{m.BattleCharacter}/{m.BattleDepth}/{m.BattleCursor})"); return; }
            switch (_exit)
            {
                case "win":
                    if (!_winAsked) { _winAsked = true; Debug.Log($"ffx pose: summon exit win: battle win {(host.Game!.RequestBattleWin() ? "asked" : "refused")}"); }
                    break;
                case "fight":
                    if (s.Messages.Count > 0) { if (now >= _nextTap && SelfTestInput.TapIfIdle(host, Confirm, 1)) _nextTap = now + 0.45; break; }
                    if (now >= _nextTap) FightOn(host, s, now);
                    break;
                default:
                    DismissStep(host, s, now);
                    break;
            }
        }

        /// <summary>The aeon's Dismiss through its menu (as the aeon KO check does): Dismiss, Confirm on itself, one settle at a time.</summary>
        private void DismissStep(GameHost host, Snapshot s, double now)
        {
            var m = s.Menus;
            string state = $"{m.BattleWindow:x}/{m.BattleCharacter}/{m.BattleDepth}/{m.BattleCursor}/{m.BattleTarget.Open}/{m.BattleIds.Length}";
            if (state != _exitLogged) { _exitLogged = state; Debug.Log($"ffx pose: summon exit dismiss: window after {_exitPresses} press(es): {state}: {Rows(m)}"); }
            if (_exitPresses >= 16 || now < _nextTap || unchecked(s.Update - _tapAt) < 12) return;
            if (m.BattleWindow == 0 || BattleData.Shared.View.ActingActor != BattleView.NoActor
                || BattleHudView.ActorOf(s, m.BattleCharacter) is not { Kind: 3 }) return;
            bool settled = state == _exitSeen;
            _exitSeen = state;
            _nextTap = now + 0.5;
            if (!settled) return;
            int dismiss = Row(m, "Dismiss");
            int press;
            if (m.BattleTarget.Open) press = Confirm;
            else if (dismiss >= 0) press = m.BattleCursor < dismiss ? Down : m.BattleCursor > dismiss ? Up : Confirm;
            else if (m.BattleDepth == 0) press = m.BattleCursor != 0 ? Up : Right;
            else press = Cancel;
            host.TapUpdates(press, 2);
            _tapAt = s.Update;
            _exitPresses++;
            _exitSeen = "";
        }

        /// <summary>Lane B576: after the aeon left, Yuna is back at her own spot once the party's window opens again.</summary>
        private void SummonReturn(GameHost host, Snapshot s, double now)
        {
            TrackYuna(s);
            var m = s.Menus;
            var yuna = BattleHudView.ActorOf(s, SummonPlaces.Yuna);
            if (!s.World.Battle || m.BattleEnd.Open)
            {
                Finish(_yunaFar <= SummonPlaces.Reach, $"summon exit {_exit} in {_battle}: the battle ended after the aeon left; Yuna at most {_yunaFar:F0} from her start (limit {SummonPlaces.Reach})");
                return;
            }
            bool settled = yuna != null && GameStateView.Drawn(yuna) && m.BattleWindow != 0 && BattleData.Shared.View.ActingActor == BattleView.NoActor;
            if (!settled) _backSince = -1;
            else if (_backSince < 0) _backSince = now;
            if (settled && now - _backSince > 1.5)
            {
                float home = _yunaStart is { } at ? SummonPlaces.Flat(yuna!.Position, at) : float.MaxValue;
                Report(host, s, "party-back");
                bool ok = home <= SummonPlaces.Home && _yunaFar <= SummonPlaces.Reach;
                Finish(ok, $"summon exit {_exit} in {_battle}: Yuna back {home:F0} from her start (limit {SummonPlaces.Home}), at most {_yunaFar:F0} away (limit {SummonPlaces.Reach}); {_reports} report(s)");
                return;
            }
            if (now - _entered > 60)
            {
                Report(host, s, "yuna-away");
                float d = yuna != null && _yunaStart is { } at ? SummonPlaces.Flat(yuna.Position, at) : -1;
                Finish(false, $"summon exit {_exit} in {_battle}: the party's window did not come back with Yuna home in 60 s (Yuna {d:F0} from her start, at most {_yunaFar:F0})");
            }
        }

        private void TrackYuna(Snapshot s)
        {
            if (_yunaStart is not { } at || BattleHudView.ActorOf(s, SummonPlaces.Yuna) is not { } y || !GameStateView.Drawn(y)) return;
            _yunaFar = Math.Max(_yunaFar, SummonPlaces.Flat(y.Position, at));
        }
        private double _fightSince;

        private static UiText? Text => BattleData.Shared.Text;
        private static int Id(Menus m, int row) => m.BattleIds[2 * row] | m.BattleIds[2 * row + 1] << 8;
        private static int Row(Menus m, string name)
        {
            if (Text is not { } text) return -1;
            for (int i = 0; 2 * i + 1 < m.BattleIds.Length; i++)
                if (string.Equals(text.Kernel(Id(m, i)), name, StringComparison.OrdinalIgnoreCase)) return i;
            return -1;
        }
        private static string Rows(Menus m)
        {
            var sb = new StringBuilder();
            for (int i = 0; 2 * i + 1 < m.BattleIds.Length; i++)
                sb.Append(i == 0 ? "" : ", ").Append($"0x{Id(m, i):x4} {Text?.Kernel(Id(m, i))}");
            return sb.ToString();
        }

        private bool FieldReady(StateView3D world, Snapshot s, double now)
        {
            if (s.World.Battle || !s.World.PlayerControl || !Ready(world, s)) { _readySince = -1; return false; }
            if (_readySince < 0) _readySince = now;
            return now - _readySince > 1.4 + _wait;
        }
        private static bool Ready(StateView3D world, Snapshot s) =>
            world.MapLevel == s.World.Level && world.Posed.Models > 0 && world.ModelsPending == 0;

        /// <summary>One line per character: its state, bones, cloth and binding (and a picture).</summary>
        private void Report(GameHost host, Snapshot s, string tag)
        {
            var world = StateView3D.Instance!;
            var cloth = EffectsRuntime.Instance?.Cloth;
            _reports++;
            var cam = StateView3D.ClassicCamera;
            Debug.Log($"ffx pose: {tag} report {_reports} at update {s.Update} in {s.World.Level}: {s.Actors.Count} character(s), "
                + $"{world.Posed.Models} model(s) posed ({world.Posed.PosedBones} bones) in {world.PoseMs:F3} ms, camera at {(cam != null ? cam.transform.position.ToString("F1") : "none")}"
                + (cloth != null ? $", cloth {cloth.Shown.Characters} character(s) {cloth.Shown.Segments} segment(s) {cloth.Shown.Weighted} weighted {cloth.Shown.Unmatched} unmatched" : ""));
            // what the host has used of the game's memory: a long session's growth, per report
            Debug.Log($"ffx pose: {tag} report {_reports} memory {host.Game?.HostMemory}");
            foreach (var a in s.Actors)
            {
                bool shown = GameStateView.Drawn(a);
                // the map's parked props and hidden people are not the subject: characters, aeons, weapons, and what is shown
                if (!shown && a.Kind != 0 && a.Kind != 3 && a.Kind != 4) continue;
                _line.Clear();
                _line.Append($"ffx pose: {tag} {a.Model}#{a.Slot} kind {a.Kind} id 0x{a.Id:x} {(shown ? "shown" : "hidden")} (drawn {a.Drawn} hide 0x{a.Hidden:x} alpha {a.Alpha:F2}"
                    + $"{(GameStateView.ZeroSize(a.World) ? " zero matrix" : "")}) at {GameStateView.FieldPoint(new Vector3(a.Position[0], a.Position[1], a.Position[2])):F1}"
                    + $" scale {a.Scale[0]:F2}/{a.Scale[1]:F2}/{a.Scale[2]:F2} world rows x1000 {RowLength(a.World, 0):F2}/{RowLength(a.World, 1):F2}/{RowLength(a.World, 2):F2}"
                    + $" motion 0x{a.Motion:x} frame {a.MotionFrame:F1}");
                if (cam != null) { var v = cam.WorldToViewportPoint(GameStateView.FieldPoint(new Vector3(a.Position[0], a.Position[1], a.Position[2]))); _line.Append($" view ({v.x:F2}, {v.y:F2}, {v.z:F0})"); }
                if (a.Parent >= 0)
                {
                    _line.Append($"; bound to slot {a.Parent} element {a.ParentBone}");
                    foreach (var p in s.Actors)
                    {
                        if (p.Slot != a.Parent) continue;
                        if (a.ParentBone < p.Bones.Count)
                        {
                            var bone = GameStateView.BonePoint(p.World, p.Bones[a.ParentBone].Matrix);
                            var own = GameStateView.FieldPoint(new Vector3(a.World[12], a.World[13], a.World[14]));
                            _line.Append($" ({p.Model}: its element at {bone:F1}, this root at {own:F1}, {Vector3.Distance(bone, own):F2} apart)");
                        }
                        else _line.Append($" ({p.Model} has {p.Bones.Count} element(s))");
                    }
                }
                _line.Append("; ");
                bool model = world.DescribePose(a, _line);
                if (model && cloth != null && world.ActorModel(a.Slot) is { } instance)
                {
                    _line.Append("; cloth: ");
                    cloth.Describe(a.Slot, instance, _line);
                    if (WantsGarments(a.Model)) Garments(a, instance, cloth);
                }
                Debug.Log(_line.ToString());
                if (_gear && a.Parent >= 0) GearFrames(world, s, a);
                if (_sizeCheck && shown && model && (a.Kind == 1 || a.Kind == 3)) CheckSize(world, a, s, tag);
            }
            // the people and objects left out above, with the game's own flags: a model that is missing has its reason
            _line.Clear();
            int unseen = 0;
            foreach (var a in s.Actors)
            {
                if (GameStateView.Drawn(a) || a.Kind == 0 || a.Kind == 3 || a.Kind == 4) continue;
                unseen++;
                _line.Append($" {a.Model}#{a.Slot} kind {a.Kind} (drawn {a.Drawn} hide 0x{a.Hidden:x} alpha {a.Alpha:F2}"
                    + $"{(GameStateView.ZeroSize(a.World) ? " zero matrix" : "")}, {(world.ActorModel(a.Slot) != null ? "model loaded" : "no model")}"
                    + $", at {GameStateView.FieldPoint(new Vector3(a.Position[0], a.Position[1], a.Position[2])):F1})");
            }
            Debug.Log($"ffx pose: {tag} report {_reports}: {unseen} not shown by the game:{_line}");
            if (_shotDir == null) return;
            Directory.CreateDirectory(_shotDir);
            string file = Path.Combine(Path.GetFullPath(_shotDir), $"{tag}-{++_shots:00}.png");
            ScreenCapture.CaptureScreenshot(file);
            Debug.Log($"ffx pose: picture {file} at update {s.Update}");
        }

        /// <summary>
        /// Lane B252 (<c>--pose-gear</c>): a bound part's root and each model's base element in the holder's element frame
        /// (the game's matrices), beside the model's own rest frame of that element: what a menu must rebuild to hold it so.
        /// </summary>
        private static void GearFrames(StateView3D world, Snapshot s, Actor w)
        {
            Actor? holder = null;
            foreach (var p in s.Actors) if (p.Slot == w.Parent) { holder = p; break; }
            if (holder == null || w.ParentBone >= holder.Bones.Count) return;
            var flip = Matrix4x4.Rotate(Quaternion.Euler(0, 0, 180));
            var hand = StateView3D.GameBone(holder, w.ParentBone);
            var root = StateView3D.GameRoot(w) * flip;
            var inst = world.ActorModel(w.Slot);
            var modelRoot = world.ActorRoot(w.Slot);
            var sb = new StringBuilder();
            sb.Append($"ffx pose: gear {w.Model} on {holder.Model} element {w.ParentBone} motion 0x{w.Motion:x}: root {Frame(hand.inverse * root)}");
            for (int k = 0; k < w.Models.Count; k++)
            {
                int b = w.Models[k].Base;
                sb.Append($"; model {k} base {b} {(w.Models[k].Skinned ? "skinned" : "rigid")}");
                if (b >= w.Bones.Count) continue;
                var game = root.inverse * StateView3D.GameBone(w, b);
                sb.Append($" game {Frame(game)}");
                if (inst != null && modelRoot != null)
                    foreach (var t in modelRoot.GetComponentsInChildren<Transform>(true))
                        if (StateView3D.BoneDriver.TryParseSkeletonElement(t.name, out int elem) && elem == b) { sb.Append($" rest {Frame(modelRoot.worldToLocalMatrix * t.localToWorldMatrix)}"); break; }
            }
            for (int e = 0; e < w.Bones.Count; e++) sb.Append(e == 0 ? "; elements " : " ").Append($"{e}:{Frame(root.inverse * StateView3D.GameBone(w, e))}");
            Debug.Log(sb.ToString());
        }

        private static string Frame(Matrix4x4 m)
        {
            var p = (Vector3)m.GetColumn(3);
            var r = m.rotation.eulerAngles;
            return string.Format(System.Globalization.CultureInfo.InvariantCulture, "[p {0:F2},{1:F2},{2:F2} r {3:F0},{4:F0},{5:F0} s {6:F2}]",
                p.x, p.y, p.z, r.x, r.y, r.z, ((Vector3)m.GetColumn(0)).magnitude);
        }

        /// <summary>Lane B247 (<c>--pose-garments[=MODELS]</c>): whether a character's cloth is logged where it is drawn.</summary>
        private bool WantsGarments(string name) =>
            _garments != null && (_garments is "" or "all" || $",{_garments},".Contains($",{name},", StringComparison.OrdinalIgnoreCase));

        /// <summary>
        /// Lane B247: one line with what drives each of the character's cloth surfaces, then one per surface with how it is
        /// drawn (<see cref="GarmentAudit"/>): where the atlas moves it, how far its edges stretch, its seams open and its
        /// pins leave their skin.
        /// </summary>
        private void Garments(Actor a, ClassicLibrary.Instance instance, ClothView cloth)
        {
            var view = GameHost.Instance?.View;
            _gline.Clear();
            _gline.Append($"ffx pose: garments {a.Model}#{a.Slot}: drivers:");
            cloth.DescribeSources(instance, _gline);
            Debug.Log(_gline.ToString());
            _surfaces.Clear();
            GarmentAudit.Measure(instance, instance.Cloth, cloth.TexelsForCheck, view != null && !view.Cut ? view.Alpha : 1f, _surfaces);
            foreach (var f in _surfaces) Debug.Log($"ffx pose: garments {a.Model}#{a.Slot} " + GarmentAudit.Describe(f));
        }

        private static float RowLength(float[] m, int r) => 1000 * new Vector3(m[4 * r], m[4 * r + 1], m[4 * r + 2]).magnitude;

        // ---- walking to another room (the map lane's walker, lane/map MapSelfTest.Walk and MapRoute) ----------------

        private static Vector3 Flat(Vector3 v) => new(v.x, 0, v.z);
        private static bool PlayerAt(Snapshot s, out Vector3 at)
        {
            foreach (var a in s.Actors)
                if (a.Player) { at = GameStateView.FieldPoint(new Vector3(a.Position[0], a.Position[1], a.Position[2])); return true; }
            at = default;
            return false;
        }

        private IEnumerator Walk(GameHost host, int target)
        {
            var s0 = host.View.Current!;
            string from = s0.World.Level;
            var data = MapData.Parse(host.Game!.ClassicMapGameData(from), s0.World.Map);
            MapExit? found = null;
            var leads = new List<string>();
            if (data != null)
                foreach (var e in data.Exits)
                {
                    leads.Add(string.Join("/", e.Maps));
                    if (found == null && Array.IndexOf(e.Maps, target) >= 0) found = e;
                }
            // lane B447: a random battle on the way would end the walk in a battle map: the encounter booster (F3) to none
            for (int tries = 0; tries < 6 && host.View.Current is { } sb && sb.Boosters.Encounters != 0; tries++)
            {
                SelfTestInput.TapIfIdle(host, 0x3d, 3);
                double until = Time.realtimeSinceStartupAsDouble + 0.6;
                while (Time.realtimeSinceStartupAsDouble < until) yield return null;
            }
            Debug.Log($"ffx pose: encounters {host.View.Current?.Boosters.Encounters} for the walk");
            if (data?.Walk == null || found is not { } door || !PlayerAt(s0, out var start))
            { _walkError = $"{from} (map {s0.World.Map}) has no exit to map {target} (its exits lead to {string.Join(", ", leads)})"; yield break; }
            var way = Route(data.Walk, start, door.Middle);
            if (way.Count == 0) { _walkError = $"no open floor joins the player to the exit to map {target}"; yield break; }
            // the trigger is a line to cross: keep going past it
            var through = Flat(door.Middle - (way.Count > 1 ? way[way.Count - 2] : start));
            way.Add(door.Middle + (through.sqrMagnitude > 1e-4f ? through.normalized : Vector3.forward) * 40);
            Debug.Log($"ffx pose: walking {way.Count} step(s) from {start:F0} to the exit to map {target} at {door.Middle:F0} (exits lead to {string.Join(", ", leads)})");
            host.Capture(this, true);
            float side = 1, best = float.MaxValue;
            double progressed = Time.realtimeSinceStartupAsDouble, tapped = 0;
            int flips = 0;
            while (!_finish && host.View.Current is { } s && s.World.Level == from && !s.World.MapChange)
            {
                double now = Time.realtimeSinceStartupAsDouble;
                if (!s.World.PlayerControl || !PlayerAt(s, out var p))
                {
                    // someone speaks on the way: let go, and confirm until control comes back
                    Steer(host, Vector3.zero, side);
                    if (now - tapped > .6 && SelfTestInput.TapIfIdle(host, Confirm, 2)) tapped = now;
                    progressed = now;
                    yield return null;
                    continue;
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
                else if (now - progressed > 4)
                {
                    // no nearer for four seconds: the keys' left and right are the other way round here, or a wall
                    if (++flips > 3) { _walkError = $"the player is stuck at {p:F0}, step {near} of {way.Count}"; break; }
                    side = -side; best = float.MaxValue; progressed = now;
                    Debug.Log($"ffx pose: stuck at {p:F0}; steering mirrored ({side})");
                }
                Steer(host, Flat(way[Mathf.Min(near + 2, way.Count - 1)] - p), side);
                yield return null;
            }
            Steer(host, Vector3.zero, side);
            host.Capture(this, false);
            if (_walkError != null) yield break;
            double left0 = Time.realtimeSinceStartupAsDouble;
            while (!_finish && (host.View.Current is not { } s || s.World.Level == from || s.World.MapChange))
            {
                // a scene may play in the new room: confirm through its talking
                double now = Time.realtimeSinceStartupAsDouble;
                if (now - tapped > .7 && now - left0 > 2 && host.View.Current is { World: { PlayerControl: false, MapChange: false } } && SelfTestInput.TapIfIdle(host, Confirm, 2)) tapped = now;
                yield return null;
            }
            Debug.Log($"ffx pose: walked from {from} to {host.View.Current?.World.Level} (map {host.View.Current?.World.Map}) at update {host.View.Current?.Update}");
            _readySince = -1;
            _walking = false;
        }

        /// <summary>Holds the arrow keys for a direction on the ground, as the game's camera sees it (zero: lets go).</summary>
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

        /// <summary>Points to walk through over the walk mesh's open triangles: the middle of each edge crossed, then the goal.</summary>
        private static List<Vector3> Route(WalkMesh mesh, Vector3 from, Vector3 to)
        {
            var way = new List<Vector3>();
            int n = mesh.TriangleCount;
            int start = Nearest(mesh, from), goal = Nearest(mesh, to);
            if (start < 0 || goal < 0) return way;
            // breadth first from the goal: each triangle's next step towards it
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

        /// <summary>Lane B22: a shown monster's or aeon's drawn size against the game's (<c>--pose-size</c>).</summary>
        private void CheckSize(StateView3D world, Actor a, Snapshot s, string tag)
        {
            if (world.MeasureSize(a) is not { } size) return;
            _sized.Add(a.Model);
            // a character placed somewhere else between the two updates (its bones moved more than its own size) is not a
            // blend Tick shows for long: there the newest update alone is the measure
            float judged = JudgedRatio(size.Ratio, size.Unblended, size.Speed);
            bool ok = SizeMatches(judged);
            Debug.Log($"ffx pose: size {tag} {a.Model}#{a.Slot} in {s.World.Level}{(s.World.Battle ? " (battle)" : "")} at update {s.Update}: game {size.Game:F2}, drawn {size.Drawn:F2}, ratio {size.Ratio:F2} over {size.Bones} bone(s)"
                + $" (newest update alone {size.Unblended:F2}, blend {size.Blend:F2}, bones moved {size.Travel:F2} a update, {size.Speed:F2} of the size{(judged != size.Ratio ? ", judged on the newest update: a jump" : "")}): {(ok ? "ok" : "DIFFERS")}");
            if (!ok && _sizeFails.Count < 20) _sizeFails.Add($"{a.Model}#{a.Slot} ratio {judged:F2} at update {s.Update}");
        }
        /// <summary>Every two seconds between reports: each shown monster and aeon whose pose is complete.</summary>
        private void SizeSweep(StateView3D world, Snapshot s)
        {
            if (world.MapLevel != s.World.Level || world.ModelsPending != 0) return;
            foreach (var a in s.Actors)
                if ((a.Kind == 1 || a.Kind == 3) && GameStateView.Drawn(a) && world.ActorModel(a.Slot) != null) CheckSize(world, a, s, "sweep");
        }
        /// <summary>A drawn size within <see cref="SizeTolerance"/> of the game's.</summary>
        internal static bool SizeMatches(float ratio) => Mathf.Abs(ratio - 1) <= SizeTolerance;
        /// <summary>
        /// The ratio the check judges: the blended one (as drawn), unless the bones moved more than the character's own size
        /// in one update (a jump to another place, not a move; owner save 19, Klikk: 144 units in one update, blended 0.74,
        /// newest update alone 0.93). Then the newest update alone.
        /// </summary>
        internal static float JudgedRatio(float blended, float newest, float speed) => speed > 1 ? newest : blended;

        /// <summary>Lane B191: the next battle of <c>--pose-battles</c>, asked for from the field (phase 0 asks).</summary>
        private void NextBattle(double now)
        {
            _battle = _battles.Count > 0 ? _battles.Dequeue() : null;
            if (_battle == null) { Finish(true, $"idle census: {_battlesDone} battle(s), {_battlesSkipped} skipped: {_census.Summary()}"); return; }
            _phase = 0; _entered = now; _readySince = -1; _leaveWon = false;
            // the field after an escaped battle keeps the game's encounter request set and never starts the next one
            // (`no battle after 600 updates`): every battle after the first starts from the run's save, loaded again
            if (GameSettings.Int("devsave", 0) is int save && save > 0) _then.Enqueue(save);
        }
        private bool _leaveWon;
        private void Next(double now) { _phase++; _entered = now; _nextTap = now + 0.5; _battleReadySince = -1; _battleMessageSince = -1; }
        private void Finish(bool pass, string why)
        {
            if (_sizeCheck && pass)
            {
                if (_sizeFails.Count != 0) { pass = false; why += $"; drawn sizes differ from the game's: {string.Join(", ", _sizeFails)}"; }
                else if (_sized.Count == 0) { pass = false; why += "; no monster or aeon was measured"; }
                else why += $"; sizes match for {string.Join(", ", _sized)}";
            }
            if (pass && _hairStillCasting > 0 && !Looks.ShadowSettings.CastsCard(true, true))
            { pass = false; why += $"; hair submeshes still cast shadows: {_hairStillCasting}"; }
            _finish = true;
            _actorTrace?.Dispose(); _actorTrace = null;
            Debug.Log($"ffx selftest pose: {(pass ? "PASS" : "FAIL")} ({why})");
            StartCoroutine(Exit(pass));
        }
        /// <summary>Lane B191: nothing to measure (a census battle without a monster model): neither a pass nor a fault.</summary>
        private void Skip(string why)
        {
            _finish = true;
            _actorTrace?.Dispose(); _actorTrace = null;
            Debug.Log($"ffx selftest pose: SKIP ({why})");
            StartCoroutine(Exit(true));
        }
        private IEnumerator Exit(bool pass)
        {
            for (int wait = 0; wait < 600 && System.Threading.Volatile.Read(ref _clipPending) > 0; wait++) yield return null;
            yield return new WaitForEndOfFrame();
            yield return null;
            SelfTestExit.Quit(pass ? 0 : 1);
        }
    }
}
