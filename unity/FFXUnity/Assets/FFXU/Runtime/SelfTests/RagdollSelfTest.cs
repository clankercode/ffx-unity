#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using FFXU.Api;
using FFXU.Runtime.Battle.Ragdolls;
using FFXU.Runtime.Cameras;
using FFXU.Runtime.UI;
using FFXU.Runtime.UI.Battle;
using Unity.Collections;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.Rendering;

namespace FFXU.Runtime
{
    /// <summary>
    /// Lane R5's check, <c>--selftest-ragdolls --devsave=12 --battle=34,0,0 --party=01000405ff020306</c>: in that battle
    /// (Yuna, Tidus, Wakka against the Besaid fiends) it KOs Tidus <b>in the drawing only</b> (FFXU draws him as KO'd;
    /// the game's Tidus is not KO'd and fights on), checks that the body falls and rests on the floor inside the arena,
    /// switches ragdolls off and on again (the body stands up as the game's and falls again), has Yuna summon Valefor
    /// through the menus (the party leaves; the body stays and is pushed when Valefor lands), dismisses Valefor (the
    /// party comes back; the body still lies), revives the body (the drawing-only KO ends), checks that it gets up where
    /// it lies, runs back and is handed to the game's pose with no jump before Tidus's next command, and lets the battle
    /// go on with the game's boosters to its end. Once a second it logs the game's own state (the update, HP, CTB, the
    /// turn order, the game's positions): the game advances across every switch.
    /// <para>
    /// <c>--ragdoll-shots=DIR</c>: stills at each step. <c>--ragdoll-clip=DIR</c>: every drawn frame of the fall, the
    /// aeon's landing and the way back (JPEG, read back without stalling the frame; the frame rate capped at 60), with
    /// each frame's game time in <c>DIR/frames.csv</c>. <c>--ragdoll-cost=S</c> instead KOs all three fighters in the
    /// drawing: at 60 fps it measures the ragdolls' own time and allocation a frame while they fall and come to rest
    /// (S/2 + 1 s), then while they lie (S/2 s); then, uncapped, the frame time over S seconds with ragdolls on and S off.
    /// </para>
    /// </summary>
    [DefaultExecutionOrder(210)]
    internal sealed class RagdollSelfTest : MonoBehaviour
    {
        private const int Confirm = 0x1c, Cancel = 0x2d, Up = 0xc8, Down = 0xd0, Right = 0xcd, F2 = 0x3c, F4 = 0x3e;
        private enum Step { Field, Battle, Fall, Switch, Refall, Summon, Arrive, Dismiss, Back, Revive, Return, Finish, Cost, Census, Done }
        private Step _step;
        private readonly SelfTestProgress _stall = new("Ragdoll");
        private double _started, _since, _nextLog, _nextTap, _deadline;
        private uint _tapAt, _lastUpdate;
        private int _motion;
        private string _progress = "", _menuSeen = "", _menuState = "";
        private string? _shotDir, _clipDir, _battle, _party;
        private int _ko, _shots, _switches, _rights, _rightsFor = -1, _hideWeapon = -1;
        private string _hiddenModel = "";
        private bool _finish, _waitingOnGame;
        private readonly StringBuilder _line = new();
        private Vector3 _restAt;
        private int _impulsesBefore, _pushesBefore;
        private uint _commandUpdate, _switchUpdate, _onUpdate;
        private double _switchAt;
        private readonly List<string> _verdicts = new();
        private bool _failed;
        private float _costSeconds;
        private int _costBodies = 3;
        private double _costOnMs, _costOffMs, _costHookMs, _costHookMost;
        private long _costFrames, _costOffFrames, _costBytes, _costBytesMost, _costHookFrames;
        private (double StepMs, double FollowMs, long Steps) _costSplit;
        private (long Frame, int Steps, double StepMs) _costSlowest;
        private int _costPhase;
        private ProfilerRecorder _recMain, _recWait, _recGfxWait, _recRender, _recGpu;
        private readonly List<double> _onMain = new(2048), _onRender = new(2048), _onGpu = new(2048), _onGap = new(2048);
        private readonly List<double> _offMain = new(2048), _offRender = new(2048), _offGpu = new(2048), _offGap = new(2048);

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (GameSettings.Flag("selftest-ragdolls")) new GameObject("Ragdoll check").AddComponent<RagdollSelfTest>();
        }

        private void Awake()
        {
            // relative folders go under the run's data folder (tools/test-box.sh (not published) fetch STAMP/data/DIR brings them back)
            _shotDir = Under(GameSettings.Arg("ragdoll-shots"));
            _clipDir = Under(GameSettings.Arg("ragdoll-clip"));
            _battle = GameSettings.Arg("battle") ?? "34,0,0";
            _party = GameSettings.Arg("party") ?? "01000405ff020306";
            _ko = GameSettings.Int("ragdoll-ko", 0);
            _costSeconds = GameSettings.Int("ragdoll-cost", 0);
            // lane B345: --ragdoll-census (each front-line fighter KO'd in turn, in the drawing only) or =low (first brought
            // under half its HP by the party's own attacks, so it falls from its low-HP pose)
            _census = GameSettings.Arg("ragdoll-census") is { } census ? census : GameSettings.Flag("ragdoll-census") ? "ko" : null;
            // lane B425: --ragdoll-shove=N throws each drawing-only KO sideways (N body sizes a second) out of the shot
            RagdollDirector.SimulatedShove = GameSettings.Float("ragdoll-shove", 0);
            _started = Time.realtimeSinceStartupAsDouble;
            RagdollDirector.Forced = true;
            if (_clipDir != null || _costSeconds > 0) { QualitySettings.vSyncCount = 0; Application.targetFrameRate = FrameRate; }
            if (_costSeconds > 0) StartCostRecorders();
            if (_clipDir != null) { _clip = new ClipWriter(Path.GetFullPath(_clipDir)); StartCoroutine(ClipFrames()); }
        }

        /// <summary>The clip's frames: each read at the end of its frame, as drawn.</summary>
        private IEnumerator ClipFrames()
        {
            var end = new WaitForEndOfFrame();
            while (!_finish)
            {
                yield return end;
                if (GameHost.Instance?.View is { Current: { } s } view) _clip!.Frame(s, view);
            }
        }

        private static string? Under(string? dir) => dir == null ? null : Path.IsPathRooted(dir) ? dir : Path.Combine(Paths.Data, dir);

        // ---- progress: the 5 s stall rule ------------------------------------------------------------------------------

        /// <summary>The check moved on: <paramref name="what"/> (logged once per change).</summary>
        private void Progress(string what)
        {
            if (what == _progress) return;
            _progress = what;
            _motion++;
            Debug.Log($"ffx selftest ragdolls: {what}");
        }

        /// <summary>
        /// The check waits for something the game is playing (a fall, an aeon's entry, the way back, a fiend's turn): the
        /// game's updates moving on count as progress, up to the step's deadline.
        /// </summary>
        private void WaitOnGame(double seconds) { _waitingOnGame = true; if (_deadline <= 0) _deadline = _since + seconds; }

        private void Verdict(bool ok, string what)
        {
            _verdicts.Add($"{(ok ? "ok" : "FAILED")}: {what}");
            Debug.Log($"ffx selftest ragdolls: check {(ok ? "ok" : "FAILED")}: {what}");
            if (!ok) _failed = true;
        }

        private void LateUpdate()
        {
            if (_finish || GameHost.Instance is not { } host) return;
            if (host.Error.Length != 0) { Finish(false, host.Error); return; }
            // the clip's pace (one picture per 1/60 s) and the cost's frame rates, over whatever the settings set
            if ((_clipDir != null || _costSeconds > 0) && Application.targetFrameRate != FrameRate)
            {
                QualitySettings.vSyncCount = 0;
                Application.targetFrameRate = FrameRate;
            }
            double now = Time.realtimeSinceStartupAsDouble;
            var s = host.View.Current;
            if (now - _started > GameSettings.Int("selftest-timeout", 300)) { Finish(false, $"timed out at step {_step} ({_progress})"); return; }
            if (host.Game is not { } game || s == null || StateView3D.Instance is not { } world || RagdollDirector.Instance is not { } director) return;
            if (s.Update != _lastUpdate) { _lastUpdate = s.Update; if (_waitingOnGame) _motion++; }
            if (_deadline > 0 && now > _deadline) { Finish(false, $"step {_step} took too long ({_progress}), update {s.Update}"); return; }
            if (_stall.Check(now, (int)_step, _motion, $"{_progress} (game update {s.Update})"))
            { Finish(false, _stall.Message); return; }
            if (s.World.Battle && now >= _nextLog) { _nextLog = now + 1; State(s, director); }
            _waitingOnGame = false;
            switch (_step)
            {
                case Step.Field:
                    WaitOnGame(120);
                    Progress($"waiting for the field (level {s.World.Level})");
                    if (s.World.Battle || !s.World.PlayerControl || world.MapLevel != s.World.Level || world.Posed.Models == 0 || world.ModelsPending != 0) { _since = now; _deadline = 0; break; }
                    if (now - _since < 1.5) break;
                    var parts = _battle!.Split(',');
                    if (_party is { Length: 16 })
                    {
                        var party = new byte[8];
                        for (int i = 0; i < 8; i++) party[i] = Convert.ToByte(_party.Substring(2 * i, 2), 16);
                        game.SetBattleParty(party);
                    }
                    if (!game.RequestBattle(int.Parse(parts[0], CultureInfo.InvariantCulture), int.Parse(parts[1], CultureInfo.InvariantCulture),
                        int.Parse(parts[2], CultureInfo.InvariantCulture))) { Finish(false, "cannot queue the battle"); break; }
                    Debug.Log($"ffx selftest ragdolls: battle {_battle} asked at update {s.Update}, party {_party}");
                    Next(Step.Battle, now);
                    break;
                case Step.Battle:
                    WaitOnGame(90);
                    Progress("waiting for the battle's first command window");
                    if (!s.World.Battle || world.MapLevel != s.World.Level || world.ModelsPending != 0 || s.Menus.BattleWindow == 0) break;
                    if (now - _since < 2) break;
                    if (_census != null)
                    {
                        Debug.Log($"ffx selftest ragdolls: census ({_census}) from update {s.Update}: joints about the "
                            + $"{(RagdollRig.LegacyFallRest ? "fall pose (--ragdoll-rest=fall, before B345)" : "rest pose")}, battle water bits {BattleData.Shared.View.Water}");
                        Next(Step.Census, now);
                        break;
                    }
                    if (_costSeconds > 0)
                    {
                        // Lane B589: the front-line fighters drawn (a party battler's index is its character), not 0, 1 and 4
                        // only, so a --party with Rikku or Lulu in front measures their bodies too
                        uint front = 0;
                        foreach (var b in s.Battlers)
                            if (b.Index < BattlerInfo.FirstMonster && b.Index < 32 && b.Exists && !b.Dead
                                && BattleHudView.ActorOf(s, b.Index) is { } a && GameStateView.Drawn(a))
                                front |= 1u << b.Index;
                        RagdollDirector.SimulatedKo = front != 0 ? front : 1u << 0 | 1u << 1 | 1u << 4;
                        _costBodies = 0;
                        for (uint m = RagdollDirector.SimulatedKo; m != 0; m &= m - 1) _costBodies++;
                        director.TakeCost();
                        Debug.Log($"ffx selftest ragdolls: {_costBodies} front-line fighter(s) KO'd in the drawing only at update {s.Update}, for the cost");
                        Next(Step.Cost, now);
                        break;
                    }
                    Shot("before-ko", s);
                    _clip?.Start("fall", 150);
                    RagdollDirector.SimulatedKo = 1u << _ko;
                    Debug.Log($"ffx selftest ragdolls: battler {_ko} KO'd in the drawing only at update {s.Update} (the game's HP {Hp(s, _ko)}, not KO'd)");
                    Next(Step.Fall, now);
                    break;
                case Step.Fall:
                case Step.Refall:
                {
                    WaitOnGame(12);
                    var body = Body(director);
                    Progress(body == null ? "waiting for the ragdoll" : "falling");
                    if (body == null) { if (now - _since > 4) Finish(false, "no ragdoll was made for the KO"); break; }
                    // at rest: barely moving, at least two and a half seconds after the fall
                    if (now - _since < 2.5 || body.LastMotion > 3f || body.Rig is not { } rig) break;
                    float floorY = body.Floor;
                    float lowest = rig.Lowest() - floorY;
                    var hips = rig.Hips(1);
                    var d = hips - director.Arena.Centre; d.y = 0;
                    float inside = director.Arena.Radius - d.magnitude;
                    Verdict(Mathf.Abs(lowest) < 2.5f && hips.y > floorY && inside > 0,
                        $"{(_step == Step.Refall ? "after the switch the body fell again and" : "the body")} came to rest on the floor (its lowest point {lowest:F2} from it, "
                        + $"its hips {hips.y - floorY:F1} above, joints apart at most {rig.Stretch():F2}), inside the arena ({inside:F1} from its edge); "
                        + $"fastest {body.MostSpeed:F1} units/s, {director.Rescues} rescue(s) from under the floor");
                    _restAt = hips;
                    // the weapon in the hand: the blade's tip, as drawn, where the hand held it at the fall (a weapon drifting
                    // off the hand while the body lies). And the grip it was taken with against the grip from the game's own
                    // matrices (its weapon's root against its hand): the one a weapon the game hides at the fall is taken up
                    // by once shown. Each weapon on its own, at the far end, in units, by fixed limits; one held without a
                    // figure fails by name; one hidden at the fall is the game's
                    var lying = RagdollDirector.LyingFigures(body);
                    // the first fall's last weapon is hidden in the drawing for the re-fall: held back while the body lies,
                    // taken up on the way back (a weapon the game hides with its fighter and shows at the revive)
                    if (_step == Step.Fall)
                        for (int i = 0; i < body.WeaponCount; i++) if (body.Weapons[i].Slot >= 0) { _hideWeapon = body.Weapons[i].Slot; _hiddenModel = body.Weapons[i].Model; }
                    var lyingWhy = new StringBuilder();
                    var each = new StringBuilder();
                    foreach (var (name, drift, grip, waiting) in lying)
                        each.Append(each.Length == 0 ? "" : "; ").Append(name).Append(waiting ? ": hidden at the fall, left to the game"
                            : $": drift {drift:F2}, grip against the game's {grip:F2}");
                    Verdict(WeaponVerdict.Lying(lying, lyingWhy), lying.Count == 0 ? "no weapon held"
                        : $"its weapons stayed in its hand ({each}; limits: drift {WeaponVerdict.DriftLimit:F1}, grip {WeaponVerdict.GripLimit:F1}; a fighter is about 18 tall)"
                        + (lyingWhy.Length > 0 ? $"; failing: {lyingWhy}" : ""));
                    Shot(_step == Step.Refall ? "lying-again" : "lying", s);
                    Next(_step == Step.Refall ? Step.Summon : Step.Switch, now);
                    break;
                }
                case Step.Switch:
                {
                    // ragdolls off and on again while the body lies: the game runs on as before
                    WaitOnGame(10);
                    // the game's own clock across each switch: its game time keeps pace with real time (the update number
                    // is no measure: on the real clock the game runs one to several ticks an update, 10 to 30 updates a second)
                    if (_switches == 0 && _beforeAt == 0) { _beforeAt = now; _beforeTime = s.GameTime; _beforeUpdate = s.Update; }
                    if (_switches == 0 && now - _beforeAt > 2)
                    {
                        _paceBefore = (s.GameTime - _beforeTime) / (now - _beforeAt);
                        RagdollDirector.Forced = false; _switches = 1; _switchUpdate = s.Update; _switchTime = s.GameTime; _switchAt = now;
                        Debug.Log($"ffx selftest ragdolls: ragdolls switched OFF at update {s.Update} (game time {s.GameTime:F2}; the game's clock ran at {_paceBefore:F2} before)");
                    }
                    else if (_switches == 1 && now - _switchAt > 2)
                    {
                        double pace = (s.GameTime - _switchTime) / (now - _switchAt);
                        Verdict(director.Bodies.Count == 0 && s.Update > _switchUpdate && Math.Abs(pace - _paceBefore) < .1,
                            $"switched off: every body handed back; the game ran on (updates {_switchUpdate} to {s.Update}), its clock at {pace:F2} "
                            + $"(it ran at {_paceBefore:F2} before the switch)");
                        Shot("switched-off", s);
                        // drawing only: the re-fall treats this weapon as hidden by the game until the revive
                        if (_hideWeapon >= 0 && !GameSettings.Flag("ragdoll-no-hidden-weapon")) RagdollDirector.SimulatedHiddenWeapon = _hideWeapon;
                        RagdollDirector.Forced = true; _switches = 2; _onUpdate = s.Update; _switchTime = s.GameTime; _switchAt = now;
                        _clip?.Start("refall", 120);
                        Debug.Log($"ffx selftest ragdolls: ragdolls switched ON at update {s.Update} (game time {s.GameTime:F2})"
                            + (RagdollDirector.SimulatedHiddenWeapon >= 0 ? $"; weapon #{_hideWeapon} ({_hiddenModel}) treated as hidden by the game until the revive (drawing only)" : ""));
                    }
                    else if (_switches == 2 && now - _switchAt > 2)
                    {
                        double pace = (s.GameTime - _switchTime) / (now - _switchAt);
                        Verdict(s.Update > _onUpdate && Math.Abs(pace - _paceBefore) < .1,
                            $"switched on: the game ran on (updates {_onUpdate} to {s.Update}), its clock at {pace:F2} (it ran at {_paceBefore:F2} before the first switch)");
                        Next(Step.Refall, now);
                        _since = _switchAt;
                    }
                    Progress($"switching ragdolls off and on ({_switches} of 2)");
                    break;
                }
                case Step.Summon:
                    if (_deadline <= 0) _deadline = now + 90;
                    Progress("choosing Summon for Yuna");
                    if (Aeon(s) != null)
                    {
                        _impulsesBefore = director.Impulses; _pushesBefore = Body(director)?.Pushes ?? 0;
                        _clip?.Start("aeon", 600);
                        Next(Step.Arrive, now);
                        break;
                    }
                    Menu(host, s, now, "Summon", 0, 0, false);
                    break;
                case Step.Arrive:
                {
                    WaitOnGame(40);
                    var aeon = Aeon(s);
                    var body = Body(director);
                    Progress($"the aeon arrives ({(aeon == null ? "none" : $"{aeon.Model} {(GameStateView.Drawn(aeon) ? "shown" : "not shown")}")}, {director.Impulses - _impulsesBefore} push(es))");
                    if (body?.Rig is not { } rig) { Finish(false, "the body was dropped while the aeon came"); break; }
                    if (director.Impulses > _impulsesBefore && body.Pushes > _pushesBefore && _shots < 40 && !_pushedShot) { _pushedShot = true; Shot("pushed", s); }
                    // the aeon stands and its command window is open: the party is off the field
                    if (aeon == null || !GameStateView.Drawn(aeon) || s.Menus.BattleWindow == 0 || now - _since < 4) break;
                    var fighter = BattleHudView.ActorOf(s, _ko);
                    var hips = rig.Hips(1);
                    var gameAt = fighter == null ? hips : GameStateView.FieldPoint(fighter.Position);
                    float fromRest = Flat(hips - _restAt), fromGame = Flat(hips - gameAt);
                    Verdict(fighter != null && fromRest < 80f && (fighter.Hidden != 0 || !GameStateView.Drawn(fighter)),
                        $"the body stayed while the game took its fighter off: the game's {fighter?.Model} at {gameAt:F1}, hide 0x{fighter?.Hidden:x}; "
                        + $"the body {fromRest:F1} from where it rested, {fromGame:F1} from the game's fighter");
                    Verdict(director.Impulses > _impulsesBefore && body.Pushes > _pushesBefore,
                        $"the aeon's arrival pushed the body ({director.Impulses - _impulsesBefore} push(es): {director.LastImpulse}; kick {body.PushedSpeed:F1} units/s)");
                    Verdict(director.Shoves > 0, $"other characters' bodies shoved it: {director.Shoves} contact(s) with the capsules of a fiend, the aeon or a "
                        + $"standing fighter so far ({director.PushersAwake} awake now)");
                    Shot("aeon", s);
                    Next(Step.Dismiss, now);
                    break;
                }
                case Step.Dismiss:
                {
                    if (_deadline <= 0) _deadline = now + 60;
                    var aeon = Aeon(s);
                    Progress("dismissing the aeon");
                    if (aeon == null || !GameStateView.Drawn(aeon) && _dismissPresses > 0) { Next(Step.Back, now); break; }
                    Dismiss(host, s, now);
                    break;
                }
                case Step.Back:
                {
                    WaitOnGame(40);
                    var fighter = BattleHudView.ActorOf(s, _ko);
                    bool shown = fighter != null && GameStateView.Drawn(fighter);
                    Progress($"the party comes back (the game's fighter {(shown ? "shown" : "not shown")})");
                    if (!shown || s.Menus.BattleWindow == 0 || now - _since < 1.5) break;
                    // revive it while another fighter chooses: the way back plays at its own pace (its own window would hurry it)
                    if (s.Menus.BattleCharacter == _ko) { Menu(host, s, now, "Attack", 0, 0, false); break; }
                    var body = Body(director);
                    float fromRest = body?.Rig is { } rig ? Flat(rig.Hips(1) - _restAt) : float.NaN;
                    Verdict(body?.Rig != null && fromRest < 120f, $"after the aeon the body still lies where it was pushed ({fromRest:F1} from where it first rested)");
                    Shot("party-back", s);
                    _clip?.Start("return", 150);
                    RagdollDirector.SimulatedKo = 0;
                    Debug.Log($"ffx selftest ragdolls: battler {_ko} revived in the drawing only at update {s.Update}");
                    _revivedFrom = body?.Rig?.Hips(1) ?? Vector3.zero;
                    Next(Step.Revive, now);
                    break;
                }
                case Step.Revive:
                {
                    WaitOnGame(5);
                    var body = Body(director);
                    Progress("getting up");
                    if (body is { Returning: true })
                    {
                        Verdict(Flat(body.LiePoint - _revivedFrom) < 6f, $"it gets up where it lies ({body.LiePoint:F1}) and runs back over "
                            + $"{body.Way.Run:F2} s ({(body.Model.HasRun ? $"the game's own run, {body.Model.RunFrames} updates of it seen" : "hops: no run of it seen")})");
                        Next(Step.Return, now);
                    }
                    else if (body == null) Finish(false, "the body was handed back without a way back");
                    break;
                }
                case Step.Return:
                {
                    WaitOnGame(6);
                    if (s.Menus.BattleWindow != 0 && s.Menus.BattleCharacter == _ko && _commandUpdate == 0) _commandUpdate = s.Update;
                    var body = Body(director);
                    Progress(body == null ? "handed back" : "running back");
                    if (body != null || director.LastHandBack < 0) break;
                    uint at = director.LastHandBackUpdate;
                    // at the way back's start the game poses the weapon's parts again: each far end's move then, the grip's
                    // correction taken in (a part the game does not pose, or none to correct by, would show here). One figure
                    // per weapon that lay in the hand; one without a figure fails, by name
                    var why = new StringBuilder();
                    var switches = new StringBuilder();
                    foreach (var (name, move) in director.SwitchFigures) switches.Append(switches.Length == 0 ? "" : "; ").Append(name).Append(' ').Append(move.ToString("F2"));
                    bool switched = WeaponVerdict.Switch(director.SwitchFigures, why);
                    Verdict(switched, director.HandBackWeaponCount == 0 ? "no weapon held: nothing to switch to the game's pose of its parts"
                        : (director.SwitchFigures.Count > 0 ? $"the weapons' parts went back to the game's pose without a jump: each far end moved {switches} (limit {WeaponVerdict.SwitchLimit:F1})"
                            : "no weapon lay in the hand to switch")
                        + (why.Length > 0 ? $"; failing: {why}" : ""));
                    // a weapon that lay in the hand and that the game never showed on the way back: kept as it lay, in the
                    // hand to the end (its far end from where the hand holds it, on the last frame), then hidden by the game
                    // at the hand-back. One without a figure fails, by name
                    why.Clear();
                    var kept = new StringBuilder();
                    foreach (var (name, fromHand) in director.KeptFigures) kept.Append(kept.Length == 0 ? "" : "; ").Append(name).Append(' ').Append(fromHand.ToString("F2"));
                    Verdict(WeaponVerdict.Kept(director.KeptFigures, why), director.KeptFigures.Count == 0
                        ? "no weapon kept as it lay: the game showed each one that lay in the hand on the way back"
                        : $"kept as it lay, in the hand to the end, its far end from where the hand holds it on the last frame: {kept} "
                          + $"(limit {WeaponVerdict.HandLimit:F1}); hidden by the game at the hand-back"
                          + (why.Length > 0 ? $"; failing: {why}" : ""));
                    // the bones against their motion the frame before. Each weapon on its own, by fixed limits a pop can't
                    // hide in: on the last frame of the way back, its far end's distance from where the game's placement moved
                    // by Δ puts it (about 0: the weight is about 0 then), and its far end's jump at the hand-back. Every
                    // weapon handed back gives both figures, or fails by name
                    why.Clear();
                    bool bones = director.LastHandBack < 2f + 1.5f * director.LastHandBackMotion;
                    bool held = WeaponVerdict.HandBack(director.HandBackFigures, why);
                    Verdict(bones && held,
                        $"handed back to the game's pose at update {at}: the bones moved at most {director.LastHandBack:F2} units into it "
                        + $"(the frame before, {director.LastHandBackMotion:F2}); "
                        + (director.HandBackWeaponCount == 0 ? "no weapon held"
                            : $"each weapon's far end ({(director.LastHandBackWeapons.Length > 0 ? director.LastHandBackWeapons.ToString() : "none handed back")}; "
                              + $"limits: jump {WeaponVerdict.JumpLimit:F1}, from the game's placement {WeaponVerdict.FromGameLimit:F1})"
                              + (director.PendingAtHandBack.Length > 0 ? $"; hidden all the way back, left to the game: {director.PendingAtHandBack}" : "")
                              + (why.Length > 0 ? $"; failing: {why}" : ""))
                        + "; a fighter is about 18 tall");
                    // the weapon hidden (in the drawing) since the re-fall: taken up on the way back, it followed the body
                    // and the hand-back judged it (one of the figures above, by name)
                    if (RagdollDirector.SimulatedHiddenWeapon >= 0)
                    {
                        bool followed = false;
                        foreach (var (name, _, _) in director.HandBackFigures) if (name.StartsWith(_hiddenModel + " (taken on the way back)", StringComparison.Ordinal)) followed = true;
                        Verdict(followed, followed
                            ? $"the weapon hidden at the fall ({_hiddenModel}) followed the body on its way back once the game showed it, and the hand-back judged it"
                            : $"the weapon hidden at the fall ({_hiddenModel}) was not taken up on the way back"
                              + (director.PendingAtHandBack.Length > 0 ? " (the game did not show it before the hand-back)" : ""));
                    }
                    Verdict(_commandUpdate == 0 || at <= _commandUpdate + 8, _commandUpdate == 0 ? "handed back before the fighter's next command window"
                        : $"the fighter's command window opened at update {_commandUpdate}, the hand-back came at {at}");
                    // the weapon is the game's again: from here on, no weapon is treated as hidden (Finish clears it too)
                    RagdollDirector.SimulatedHiddenWeapon = -1;
                    Shot("back", s);
                    Next(Step.Finish, now);
                    break;
                }
                case Step.Finish:
                {
                    // the battle goes on (the game's own boosters fight it) for 20 s: the game's state keeps advancing, and
                    // a fighter the fiends KO for real falls as a ragdoll too
                    WaitOnGame(60);
                    if (_finishFrom == 0) { _finishFrom = s.Update; _fallsBefore = director.Falls; }
                    Progress("the battle goes on");
                    bool ended = !s.World.Battle || s.Menus.BattleEnd.Open;
                    if (ended || now - _since > 20)
                    {
                        int real = 0;
                        foreach (var b in s.Battlers) if (b.Index < BattlerInfo.FirstMonster && b.Dead) real++;
                        Verdict(s.Update - _finishFrom > 100, $"the game ran on: updates {_finishFrom} to {s.Update} in {now - _since:F0} s"
                            + (ended ? ", to the battle's end" : ", the battle still on"));
                        Debug.Log($"ffx selftest ragdolls: after the check: {director.Falls - _fallsBefore} fall(s) from KOs the game made itself, "
                            + $"{real} party member(s) KO'd by the game now, {director.Bodies.Count} body(ies) lying");
                        Shot("after", s);
                        Next(Step.Done, now);
                        break;
                    }
                    if (now >= _nextTap)
                    {
                        _nextTap = now + .55;
                        if (!s.Boosters.Powerup) host.Tap(F2);
                        else if (!s.Boosters.AutoBattle) host.Tap(F4);
                        else if (s.Menus.BattleWindow != 0) host.Tap(Confirm);
                    }
                    break;
                }
                case Step.Cost:
                    Cost(director, s, now);
                    break;
                case Step.Census:
                    Census(host, world, director, s, now);
                    break;
                case Step.Done:
                {
                    var (ms, most, frames, bytes, bytesMost) = director.TakeCost();
                    Finish(!_failed, $"{_verdicts.Count} check(s), {Failures()} failed; {director.Falls} fall(s), {director.Returns} hand-back(s), "
                        + $"{director.Impulses} push(es), {director.Shoves} shove(s), {director.Stepped} physics steps; the last second's ragdoll cost "
                        + $"{ms:F3} ms a frame (most {most:F3}) over {frames} frame(s), {bytes} bytes");
                    break;
                }
            }
        }

        // ---- lane B345: the census -------------------------------------------------------------------------------------

        private string? _census;
        private readonly List<int> _censusOrder = new();
        private readonly bool _afloat = GameSettings.Flag("ragdoll-afloat");
        // B462 review, --ragdoll-closeup: face stills from in front, about 0.6 m out at eye height: five of each census
        // fighter standing (0.1 s apart: eyes open, or a blink in one), then three of its KO'd body at rest (0.5 s apart:
        // shut in all three), each with an eye line in the log
        private readonly bool _closeup = GameSettings.Flag("ragdoll-closeup");
        private double _closeAt, _faceAt;
        private int _closeShots, _faceShots, _faceStage;
        private Transform? _faceBone;
        private Vector3 _faceLocalAt, _faceLocalDir;
        private float _faceDist;
        private ushort _faceSlot;
        private readonly List<Transform> _faceBones = new();
        private readonly List<int> _faceParents = new(), _faceElements = new();
        private readonly List<Matrix4x4> _faceRests = new();
        private readonly List<SkinnedMeshRenderer> _faceSkins = new();
        private double _afloatAt;
        private int _afloatStep;
        // lane B488, --ragdoll-afloat: where the body is drawn every 0.25 s of the hold (its sway in numbers, beside
        // --ragdoll-sway=sim's) and a still every 2 s
        private readonly List<Vector3> _afloatHips = new();
        private readonly List<float> _afloatTurn = new();
        private Quaternion _afloatTurn0;
        private double _afloatNext;
        private double _afloatJointsNext;   // lane B488: when the root's joints are next written (every 2 s)
        private int _afloatAsleep, _afloatShots;
        // ... and of the samples with the body simulated, what kept it so (RagdollSway.HeldStill .. HeldPusher)
        private readonly int[] _afloatHeld = new int[4];
        private int _afloatHeldAny;
         // lane B488, --ragdoll-sway=sim: beside the simulated body, the sways it would be drawn by (RagdollRig.Shadows of them),
        // from where it would have slept
        private Quaternion _shadowRoot0;
        private int _shadowCount;
        private float _shadowAt, _shadowSimEnd, _shadowHipsMost;
        private readonly float[] _shadowAway = new float[RagdollRig.Shadows], _shadowMost = new float[RagdollRig.Shadows],
            _shadowDrawnEnd = new float[RagdollRig.Shadows], _shadowDrawnSquare = new float[RagdollRig.Shadows], _shadowSimSquare = new float[RagdollRig.Shadows];
        private readonly Vector3[] _shadowDrawnSum = new Vector3[RagdollRig.Shadows], _shadowSimSum = new Vector3[RagdollRig.Shadows];
        private int _censusAt = -1, _censusPhase, _censusShots, _censusVictim = -1, _censusHits, _censusMeasured;
        private readonly List<int> _censusSkipped = new();
        private double _censusLowAt = -1, _censusFellAt, _censusTargetAt = -1, _censusAimedAt = -10, _censusTapAt;
        private string _censusSig = "";

        /// <summary>
        /// Lane B345 (<c>--ragdoll-census</c>, <c>=low</c>): each front-line party member KO'd in turn in the drawing only.
        /// With <c>=low</c> each is first brought under half its HP by the party's own Attacks (the game's low-HP pose: Yuna
        /// and Rikku kneel). For each body: its joints' bend from the rest pose (trunk and mean), how long it lies against
        /// its rest length, its hips and lowest point above the floor, whether its hips are in the camera's view, and
        /// pictures over its first 2.5 s and at rest. Then it is revived (drawing only) and the next falls.
        /// </summary>
        private void Census(GameHost host, StateView3D world, RagdollDirector director, Snapshot s, double now)
        {
            if (!s.World.Battle || s.Menus.BattleEnd.Open) { Finish(false, $"the battle ended during the census ({_censusAt + 1} of {_censusOrder.Count})"); return; }
            if (_censusOrder.Count == 0)
            {
                // the party's fighters in the battle (a party battler's index is its character: Rikku is 6), the smallest
                // HP first (=low: the quickest to bring down, before the fiends KO anyone)
                foreach (var b in s.Battlers)
                    if (b.Index < BattlerInfo.FirstMonster && b.Exists && !b.Dead && BattleHudView.ActorOf(s, b.Index) is { } a && GameStateView.Drawn(a))
                        _censusOrder.Add(b.Index);
                if (_censusOrder.Count == 0) { Finish(false, "no front-line fighter to census"); return; }
                if (_census == "low") _censusOrder.Sort((x, y) => MaxHp(s, x).CompareTo(MaxHp(s, y)));
                _censusAt = 0;
                _censusPhase = _census == "low" ? 0 : 1;
                Debug.Log($"ffx selftest ragdolls: census of battlers {string.Join(", ", _censusOrder)}");
            }
            if (_censusPhase == 0) { CensusLower(host, s, now); return; }
            int battler = _censusOrder[_censusAt];
            var body = Body(director, battler);
            switch (_censusPhase)
            {
                case 1:
                    // KO it in the drawing; the shots follow its fall
                    WaitOnGame(_closeup ? 40 : 12);
                    Progress($"census: battler {battler} falls");
                    if (_closeup && _faceStage == 0)
                    {
                        // B462 review: the living control first, the same face close-up while it stands
                        if (_faceAt == 0)
                        {
                            if (CaptureFace(world, s, battler)) { _faceAt = now; _faceShots = 0; }
                            else _faceStage = 1;
                        }
                        if (_faceStage == 0)
                        {
                            if (!AimFace(world)) { _faceStage = 1; world.CloseUp = null; }
                            else if (now - _faceAt >= .6 + .1 * _faceShots)
                            {
                                FaceShot($"face-b{battler}-alive-{_faceShots + 1}", s, world, battler);
                                if (++_faceShots == 5) { _faceStage = 1; world.CloseUp = null; }
                            }
                            if (_faceStage == 0) break;
                        }
                    }
                    if (RagdollDirector.SimulatedKo != 1u << battler)
                    {
                        RagdollDirector.SimulatedKo = 1u << battler;
                        Debug.Log($"ffx selftest ragdolls: census: battler {battler} KO'd in the drawing at update {s.Update} (HP {Hp(s, battler)} of {MaxHp(s, battler)})");
                        _censusFellAt = 0; _censusShots = 0;
                        // lane B425: --ragdoll-clip records each census fall too (the KO framing stepping back)
                        _clip?.Start($"census-b{battler}", 300);
                        break;
                    }
                    if (body?.Rig is not { } rig) { if (now - _since > 5) Finish(false, $"census: no ragdoll for battler {battler}"); break; }
                    if (_censusFellAt == 0) _censusFellAt = now;
                    double age = now - _censusFellAt;
                    // pictures over the first 2.5 s (the fall, the float), then at rest
                    if (_censusShots < 5 && age >= .1 + .5 * _censusShots) { Shot($"census-b{battler}-{_censusShots * 500:0000}ms", s); _censusShots++; }
                    bool water = rig.Medium.Water;
                    // at rest: barely moving, 3 s of game time in (under water: once its drift has faded, the medium's settle time)
                    double settle = water ? rig.Medium.Settle + 1 : 3;
                    if (_afloatAt == 0 && _closeAt == 0 && (body.Age < settle || body.LastMotion > 3f)) { if (age > settle + 10) Finish(false, $"census: battler {battler} never came to rest ({body.LastMotion:F1} units/s)"); break; }
                    if (_closeup && _closeAt >= 0 && _afloatAt == 0)
                    {
                        if (_closeAt == 0)
                        {
                            CensusLine(world, director, s, body, rig, battler);
                            Shot($"census-b{battler}-rest", s);
                            _closeAt = now; _closeShots = 0; _deadline = now + 15;
                        }
                        // B589 review: front, behind, above, each over the head (never under the ground)
                        var koView = _closeShots == 0 ? KoView.Front : _closeShots == 1 ? KoView.Behind : KoView.Above;
                        if (!AimFace(world, koView)) { Debug.Log($"ffx selftest ragdolls: no face close-up for battler {battler}"); _closeAt = -1; }
                        else if (now - _closeAt >= 1.0 + .5 * _closeShots)
                        {
                            FaceShot($"face-b{battler}-ko-{_closeShots + 1}", s, world, battler);
                            if (++_closeShots == 3) _closeAt = -1;
                        }
                        if (_closeAt >= 0) break;
                    }
                    if (_afloatAt == 0)
                    {
                        if (_closeAt < 0) world.CloseUp = null;
                        else { CensusLine(world, director, s, body, rig, battler); Shot($"census-b{battler}-rest", s); }
                        _closeAt = 0;
                        if (_afloat) { _afloatAt = now; _afloatStep = 0; _deadline = now + 15; _clip?.Start($"afloat-b{battler}", 690); } // the 11 s hold has its own time
                        _afloatHips.Clear(); _afloatTurn.Clear(); _afloatNext = 0; _afloatJointsNext = 2; _afloatAsleep = 0; _afloatShots = 0; _afloatHeldAny = 0; System.Array.Clear(_afloatHeld, 0, 4);
                        _shadowCount = 0; _shadowSimEnd = _shadowHipsMost = 0;
                        System.Array.Clear(_shadowAway, 0, RagdollRig.Shadows); System.Array.Clear(_shadowMost, 0, RagdollRig.Shadows); System.Array.Clear(_shadowDrawnEnd, 0, RagdollRig.Shadows);
                        System.Array.Clear(_shadowDrawnSquare, 0, RagdollRig.Shadows); System.Array.Clear(_shadowSimSquare, 0, RagdollRig.Shadows);
                        System.Array.Clear(_shadowDrawnSum, 0, RagdollRig.Shadows); System.Array.Clear(_shadowSimSum, 0, RagdollRig.Shadows);
                    }
                    // lane B462, --ragdoll-afloat: the body afloat in the current (eyes shut), then game cam -> free cam ->
                    // game cam, recorded, before the revive
                    if (_afloatAt > 0)
                    {
                        double held = now - _afloatAt;
                        Progress($"census: battler {battler} afloat, camera step {_afloatStep}");
                        // lane B488: the body's sway in numbers: where its hips are drawn and how far they are turned, every 0.25 s
                        if (held >= _afloatNext)
                        {
                            _afloatNext += .25;
                            rig.Drawn(0, out var drawn, out var drawnTurn);
                            if (_afloatHips.Count == 0) _afloatTurn0 = drawnTurn;
                            _afloatHips.Add(drawn); _afloatTurn.Add(Quaternion.Angle(_afloatTurn0, drawnTurn));
                            if (rig.Asleep) _afloatAsleep++;
                            else if (!RagdollDirector.SimulatedSway && (uint)rig.Sway.Held < 4u) { _afloatHeld[rig.Sway.Held]++; _afloatHeldAny++; }
                            Debug.Log($"ffx selftest ragdolls: afloat trace {body.Model.Name} battler {battler}: {held:F2} s hips ({drawn.x:F2}, {drawn.y:F2}, {drawn.z:F2}) "
                                + $"turned {_afloatTurn[_afloatTurn.Count - 1]:F1}° from the start, {(rig.Asleep ? "asleep and swaying" : "simulated")}"
                                + (rig.Asleep || RagdollDirector.SimulatedSway ? "" : HeldWhy(rig.Sway)));
                            // lane B488: every 2 s, the root's turn in each joint it has with a child of its own (swing/twist from the rest
                            // pose against the joint's limits), as drawn and as the bodies are
                            if (held >= _afloatJointsNext)
                            {
                                _afloatJointsNext += 2;
                                Debug.Log($"ffx selftest ragdolls: afloat joints {body.Model.Name} battler {battler}: {held:F2} s{RootJoints(rig, drawnTurn)}"
                                    + $" (damping {rig.Parts[0].Body.angularDamping:F2}, sway spin {rig.Sway.Spin.magnitude * Mathf.Rad2Deg:F1} deg/s, share {rig.TurnShare:F2})");
                            }
                             // lane B488, --ragdoll-sway=sim: beside it the sways it would be drawn by, from where it would have slept
                            if (RagdollDirector.SimulatedSway && rig.ShadowOn)
                            {
                                var simulatedHips = rig.Parts[0].Body.position;
                                var simulatedRoot = rig.Parts[0].Body.rotation;
                                if (_shadowCount == 0) { _shadowRoot0 = simulatedRoot; _shadowAt = (float)held; }
                                float rootSimulated = Quaternion.Angle(_shadowRoot0, simulatedRoot), hipsMost = 0;
                                var shadowRow = new StringBuilder();
                                for (int which = 0; which < rig.Shadow.Length; which++)
                                {
                                    var shadowHips = rig.ShadowHips(which);
                                    float rootDrawn = Quaternion.Angle(_shadowRoot0, rig.ShadowRoot(which)), rootAway = Mathf.Abs(rootDrawn - rootSimulated), shadowApart = Vector3.Distance(shadowHips, simulatedHips);
                                    _shadowAway[which] += rootAway; _shadowMost[which] = Mathf.Max(_shadowMost[which], rootAway); _shadowDrawnEnd[which] = rootDrawn;
                                    _shadowDrawnSum[which] += shadowHips; _shadowSimSum[which] += simulatedHips;
                                    _shadowDrawnSquare[which] += shadowHips.x * shadowHips.x + shadowHips.z * shadowHips.z;
                                    _shadowSimSquare[which] += simulatedHips.x * simulatedHips.x + simulatedHips.z * simulatedHips.z;
                                    hipsMost = Mathf.Max(hipsMost, shadowApart);
                                    shadowRow.Append($" at {rig.Shadow[which].Share:F2}: {rootDrawn:F1}° ({rootDrawn - rootSimulated:+0.0;-0.0;0.0}°)");
                                }
                                _shadowSimEnd = rootSimulated; _shadowHipsMost = Mathf.Max(_shadowHipsMost, hipsMost);
                                _shadowCount++;
                                Debug.Log($"ffx selftest ragdolls: afloat shadow {body.Model.Name} battler {battler}: {held:F2} s, from where it would have slept: the root simulated {rootSimulated:F1}°, drawn{shadowRow}; the hips at most {hipsMost:F2} units apart");
                            }
                            if (held >= 2 * _afloatShots + 1 && _afloatShots < 5) { Shot($"afloat-b{battler}-{(int)held:00}s", s); _afloatShots++; }
                        }
                        if (_afloatStep == 0 && held >= 3) { CameraModes.Instance?.Ask(CameraMode.Free); _afloatStep = 1; Debug.Log($"ffx selftest ragdolls: afloat: free cam at {held:F2} s"); }
                        if (_afloatStep == 1 && held >= 6.5) { CameraModes.Instance?.Ask(CameraMode.Game); _afloatStep = 2; Debug.Log($"ffx selftest ragdolls: afloat: game cam at {held:F2} s"); }
                        if (held < 11) break;
                        AfloatLine(body, rig, battler, held, s);
                        _afloatAt = 0;
                    }
                    RagdollDirector.SimulatedKo = 0;
                    _censusPhase = 2; _since = now; _deadline = 0;
                    break;
                case 2:
                    WaitOnGame(10);
                    Progress($"census: battler {battler} handed back");
                    if (body != null) break;
                    _censusMeasured++;
                    CensusNext(now);
                    break;
            }
        }

        private void CensusLine(StateView3D world, RagdollDirector director, Snapshot s, RagdollBody body, RagdollRig rig, int battler)
        {
            rig.Bend(out float mean, out float trunk, out float most);
            float spread = rig.Spread();
            float over = rig.Over(out int worst);
            var hips = rig.Hips(1);
            float above = hips.y - body.Floor, lowest = rig.Lowest() - body.Floor;
            var d = hips - director.Arena.Centre; d.y = 0;
            float inside = director.Arena.Radius - d.magnitude;
            bool inView = false;
            if (StateView3D.ClassicCamera is { } cam)
            {
                var v = cam.WorldToViewportPoint(hips);
                inView = v.z > 0 && v.x > 0 && v.x < 1 && v.y > 0 && v.y < 1;
            }
            int hp = Hp(s, battler), max = MaxHp(s, battler);
            bool low = hp > 0 && max > 0 && 2 * hp < max;
            // lane B425: every part's lowest point against the floor under it (a knee or ribbon held up), and whether
            // every part of the body is in the drawn camera's frame (the KO framing keeps it there)
            var (touch, raised) = RagdollDirector.AboveFloor(rig, body.Floor, director);
            bool allInView = BodyInView(rig);
            Debug.Log($"ffx selftest ragdolls: census {body.Model.Name} battler {battler}: HP {hp}/{max}{(low ? " (low)" : "")}, joints about the "
                + $"{(rig.FromRest ? "rest" : "fall")} pose, through {(rig.Medium.Water ? "water" : "air")}: most past its limits {over:F1}° ({rig.PartName(worst)}), trunk bend {trunk:F1}°, "
                + $"mean {mean:F1}°, most {most:F1}°, "
                + $"lying {spread:F2} of its length, hips {above:F1} above the floor, lowest {lowest:F1}, {inside:F1} inside the arena, "
                + $"{(inView ? "in" : "OUT OF")} the camera's view, size {rig.Size:F1}; B425: lowest part {touch:F2} and highest part's "
                + $"bottom {raised:F2} above the floor under them, any body asleep {Asleep(rig)}, asleep and swaying {(rig.Asleep ? "yes (B488)" : "no")}, woken {body.Wakes}, whole body "
                + $"{(allInView ? "seen in" : "NOT SEEN in")} the drawn frame (clear of the HUD), own shot {KoFraming.OwnShotNow}, KO framing {(KoFraming.Enabled ? "on" : "off")} back {KoFraming.Back:F1} "
                + $"wider x{KoFraming.Wider:F3} (needs back {KoFraming.NeedBack:F1} x{KoFraming.NeedWider:F3}, reachable {KoFraming.Reachable}, "
                + $"frames adjusted {KoFraming.FramesAdjusted}, needed {KoFraming.FramesNeeded})");
            if (RagdollRig.LegacyFallRest) return;
            // lane B425: on the battle's own idle shot, with the framing on and the body within its limits, it is seen
            if (KoFraming.Enabled && KoFraming.OwnShotNow && KoFraming.Reachable)
                Verdict(allInView, $"census {body.Model.Name}: the KO framing keeps the whole body seen (in the frame, clear of the HUD)");
            // without the rest pose the joints are about the pose it fell in, and "not curled" would hold by construction
            Verdict(rig.FromRest, $"census {body.Model.Name}: joints made about the rest pose (a rig without it can't be judged)");
            // the rules (B345): every joint unfolded to within its own limits about the rest pose (a few degrees of the
            // solver's give); under water it hangs off the floor and in the camera's view; in air it lies on the floor
            Verdict(over < 10f, $"census {body.Model.Name}{(low ? " at low HP" : "")}: not curled (most past its limits about the rest pose "
                + $"{over:F1}° at {rig.PartName(worst)}, under 10)");
            if (rig.Medium.Water)
                Verdict(lowest > .05f * rig.Size && above < 1.6f * rig.Size && inView && inside > 0,
                    $"census {body.Model.Name} under water: floats off the floor (lowest {lowest:F1}, hips {above:F1}), in view and in the arena");
            else
            {
                Verdict(Mathf.Abs(lowest) < 2.5f && inside > 0, $"census {body.Model.Name} in air: on the floor (lowest {lowest:F1}) inside the arena");
                // lane B425: at rest it lies on the floor: no part held up by cloth, a fiend's body or a stiff knee
                Verdict(touch <= RagdollDirector.TouchMargin * rig.Size + .25f && raised <= RagdollDirector.RaisedMargin * rig.Size,
                    $"census {body.Model.Name} in air: lies on the floor (lowest part {touch:F2}, highest part's bottom {raised:F2} above it, "
                    + $"under {RagdollDirector.TouchMargin * rig.Size + .25f:F2} and {RagdollDirector.RaisedMargin * rig.Size:F2})");
            }
        }

        /// <summary>
        /// Lane B488, <c>--ragdoll-afloat</c>: the body's sway over the hold, in numbers: the drawn hips' way about their
        /// mean, level (rms; the size of the sway), the farthest they are from where the hold began, how fast they turn (the
        /// mean of each 0.25 s sample's turn from the one before), and for how much of the hold the body was asleep and swaying
        /// (B488; with <c>--ragdoll-sway=sim</c> it is simulated throughout, as before B488: the two runs set side by side).
        /// </summary>
        private void AfloatLine(RagdollBody body, RagdollRig rig, int battler, double held, Snapshot s)
        {
            var mean = Vector3.zero;
            foreach (var p in _afloatHips) mean += p;
            mean /= Mathf.Max(1, _afloatHips.Count);
            float way = 0, away = 0, turn = 0;
            for (int i = 0; i < _afloatHips.Count; i++)
            {
                var d = _afloatHips[i] - mean; d.y = 0;
                way += d.sqrMagnitude;
                d = _afloatHips[i] - _afloatHips[0]; d.y = 0;
                away = Mathf.Max(away, d.magnitude);
                if (i > 0) turn += Mathf.Abs(_afloatTurn[i] - _afloatTurn[i - 1]);
            }
            float rms = Mathf.Sqrt(way / Mathf.Max(1, _afloatHips.Count));
            float rate = turn / Mathf.Max(1, _afloatTurn.Count - 1) * 4f;
            Shot($"afloat-b{battler}-end", s);
            Debug.Log($"ffx selftest ragdolls: afloat {body.Model.Name} battler {battler}: over {held:F1} s afloat the drawn hips sway {rms:F2} units rms about their mean, "
                + $"level ({rms / rig.Size * 100:F1}% of the body's {rig.Size:F1}), at most {away:F2} units from where the hold began; they turn {rate:F2} deg/s on average "
                + $"(the root shows {rig.TurnShare:F2} of a free root's turn) "
                + $"({_afloatTurn[_afloatTurn.Count - 1]:F1}° from the start at the end); the body is asleep and swaying for "
                + $"{(double)_afloatAsleep / Mathf.Max(1, _afloatHips.Count):P0} of it "
                + $"({(RagdollDirector.SimulatedSway ? "--ragdoll-sway=sim: simulated throughout, as before B488" : "it sleeps as it settles, B488")}{HeldShare()}; "
                + $"hips about ({mean.x:F2}, {mean.y:F2}, {mean.z:F2})");
             // lane B488, --ragdoll-sway=sim: the sways it would be drawn by against the simulated body, sample by sample
            if (!RagdollDirector.SimulatedSway || _shadowCount == 0) return;
            float count = _shadowCount;
            var shadowText = new StringBuilder();
            for (int which = 0; which < rig.Shadow.Length; which++)
            {
                var drawnMean = _shadowDrawnSum[which] / count; var simMean = _shadowSimSum[which] / count;
                float drawnRms = Mathf.Sqrt(Mathf.Max(0, _shadowDrawnSquare[which] / count - drawnMean.x * drawnMean.x - drawnMean.z * drawnMean.z));
                float simRms = Mathf.Sqrt(Mathf.Max(0, _shadowSimSquare[which] / count - simMean.x * simMean.x - simMean.z * simMean.z));
                shadowText.Append($" by {rig.Shadow[which].Share:F2}: {_shadowAway[which] / count:F1}/{_shadowMost[which]:F1}° ({_shadowDrawnEnd[which]:F1}° at the end; the hips' sway {drawnRms:F2} against {simRms:F2})");
            }
            Debug.Log($"ffx selftest ragdolls: afloat shadow {body.Model.Name} battler {battler}: over {count} samples from {_shadowAt:F2} s of the hold, where it would have slept, "
                + $"the root from there {_shadowSimEnd:F1}° simulated at the end; drawn against simulated, sample by sample, the root's turn from there "
                + $"(mean/most degrees; in brackets: at the end, and the hips' sway against the simulated body's, units rms level):{shadowText}; the hips at most {_shadowHipsMost:F2} units apart");
        }

        /// <summary>Lane B488: why a floating body was simulated on its last step, for the trace.</summary>
        // Lane B488: the root's turn in each joint it has with a child of its own: its swing and twist from the rest pose
        // against the joint's limits, as the body is drawn and as its bodies are.
        private static string RootJoints(RagdollRig rig, Quaternion drawnTurn)
        {
            var text = new StringBuilder();
            var root = rig.Parts[0].Body.rotation;
            for (int c = 1; c < rig.Parts.Length; c++)
            {
                var joint = rig.Parts[c].Joint;
                if (rig.Plan.Bodies[c].Parent != 0 || joint == null) continue;
                RagdollRig.SwingTwist(Quaternion.Inverse(rig.Parts[c].NowTurn) * drawnTurn * rig.Parts[c].RestTurn, joint.axis, out float swing, out float twist);
                RagdollRig.SwingTwist(Quaternion.Inverse(rig.Parts[c].Body.rotation) * root * rig.Parts[c].RestTurn, joint.axis, out float asBodies, out float asBodiesTwist);
                text.Append(text.Length > 0 ? ";" : "").Append($" {c}: drawn {swing:F0}/{twist:F0}, bodies {asBodies:F0}/{asBodiesTwist:F0} of {joint.angularYLimit.limit:F0}/{joint.highAngularXLimit.limit:F0}");
            }
            return text.ToString();
        }

        private static string HeldWhy(RagdollSway sway) => sway.Held switch
        {
            RagdollSway.HeldEasing => " (its joints' limits still easing)", RagdollSway.HeldWave => " (a wave coming for it)",
            RagdollSway.HeldPusher => " (a pusher's capsules within reach of its)", _ => $" (still settling: {sway.Calm:F1} calm s)",
        };

        /// <summary>Lane B488: of the hold's samples with the body simulated, what kept it so (nothing when it never was).</summary>
        private string HeldShare() => _afloatHeldAny == 0 ? ""
            : $"; simulated: a pusher's capsules in reach for {100d * _afloatHeld[RagdollSway.HeldPusher] / _afloatHeldAny:F0} % of the samples"
                + $", a wave coming {100d * _afloatHeld[RagdollSway.HeldWave] / _afloatHeldAny:F0} %, easing {100d * _afloatHeld[RagdollSway.HeldEasing] / _afloatHeldAny:F0} %"
                + $", still settling {100d * _afloatHeld[RagdollSway.HeldStill] / _afloatHeldAny:F0} %";

        /// <summary>Lane B425: whether any part of the rig sleeps.</summary>
        private static bool Asleep(RagdollRig rig)
        {
            foreach (var part in rig.Parts) if (part.Body != null && part.Body.IsSleeping()) return true;
            return false;
        }

        /// <summary>Lane B425: every part's centre inside the drawn camera's frame.</summary>
        private static readonly Vector3[] CensusCovers = new Vector3[8];

        /// <summary>
        /// Lane B425: every part of the rig inside the drawn frame and clear of the battle HUD's bottom panels (a body
        /// under the command menu is not seen).
        /// </summary>
        private static bool BodyInView(RagdollRig rig)
        {
            if (StateView3D.ClassicCamera is not { } cam) return false;
            int covers = KoFraming.GatherCovers(cam, CensusCovers);
            for (int b = 0; b < rig.Parts.Length; b++)
            {
                // lane B488: where each part is drawn (a body asleep and swaying is drawn from where its bodies sleep)
                rig.Drawn(b, out var drawn, out _);
                var v = cam.WorldToViewportPoint(drawn);
                if (!(v.z > 0 && v.x > 0 && v.x < 1 && v.y > 0 && v.y < 1)) return false;
                if (KoFraming.Covered(new Vector2(v.x * 2 - 1, v.y * 2 - 1), CensusCovers, covers)) return false;
            }
            return true;
        }

        /// <summary>The census moves to its next fighter (=low: brought down first), or ends.</summary>
        private void CensusNext(double now)
        {
            _censusAt++;
            _censusPhase = _census == "low" ? 0 : 1;
            _censusLowAt = -1; _censusHits = 0; _since = now; _deadline = 0;
            _faceStage = 0; _faceAt = 0; _faceBone = null;
            if (_censusAt < _censusOrder.Count) return;
            Debug.Log($"ffx selftest ragdolls: census done: {_censusMeasured} fighter(s) measured"
                + (_censusSkipped.Count > 0 ? $", skipped (KO'd by the game first): {string.Join(", ", _censusSkipped)}" : ""));
            Verdict(_censusMeasured > 0 && _censusMeasured * 2 >= _censusOrder.Count,
                $"census measured {_censusMeasured} of {_censusOrder.Count} fighter(s) (at least half)");
            Next(Step.Done, now);
        }

        /// <summary>
        /// Census =low: the party's own Attacks bring the next fighter under half its HP (the game's low-HP pose: Yuna and
        /// Rikku kneel), then it is measured at once, before the fiends' turns can KO it. A fighter the game KOs first
        /// is skipped (logged).
        /// </summary>
        private void CensusLower(GameHost host, Snapshot s, double now)
        {
            var ui = UI.Ui.Instance;
            var data = BattleData.Shared;
            if (ui?.Battle == null) { Finish(false, "census: no battle UI"); return; }
            int need = _censusOrder[_censusAt];
            bool dead = true, low = false;
            foreach (var b in s.Battlers)
                if (b.Index == need && b.Exists) { dead = b.Dead; low = b.Hp > 0 && 2 * b.Hp < b.MaxHp; }
            if (dead)
            {
                Debug.Log($"ffx selftest ragdolls: census: battler {need} KO'd by the game before it could be measured at low HP; skipped");
                _censusSkipped.Add(need);
                CensusNext(now);
                return;
            }
            string sig = $"{need}:{s.Menus.BattleWindow}:{s.Menus.BattleDepth}:{s.Menus.BattleTarget.Open}:{data.View.ActingActor}:{s.Messages.Count}:{_censusHits}";
            if (sig != _censusSig) { _censusSig = sig; _motion++; }
            WaitOnGame(180);
            Progress($"census: bringing battler {need}'s HP down ({_censusHits} hit(s))");
            if (low)
            {
                // a moment for the game to blend it into its low-HP pose
                if (_censusLowAt < 0)
                {
                    _censusLowAt = now;
                    Debug.Log($"ffx selftest ragdolls: census: battler {need} under half its HP ({Hp(s, need)}/{MaxHp(s, need)}) after {_censusHits} hit(s); "
                        + "settling into the low-HP pose");
                }
                if (now - _censusLowAt < 1.5) return;
                Shot($"census-b{need}-low-hp", s);
                _censusPhase = 1; _since = now; _deadline = 0;
                return;
            }
            if (s.Messages.Count > 0) { if (now >= _censusTapAt) { host.Tap(Confirm); _censusTapAt = now + .25; } return; }
            if (s.Menus.BattleTarget.Open && ui.Battle.TargetOpen)
            {
                if (_censusTargetAt < 0) { _censusTargetAt = now; return; }
                if (_censusVictim >= 0 && now - _censusTargetAt > .25 && now - _censusAimedAt > 1.5)
                {
                    _censusAimedAt = now; _censusHits++;
                    Debug.Log($"ffx selftest ragdolls: census: hit {_censusHits} on battler {_censusVictim} (HP {Hp(s, _censusVictim)}/{MaxHp(s, _censusVictim)})");
                    data.PickTarget?.Invoke(_censusVictim, true);
                }
                return;
            }
            _censusTargetAt = -1; _censusAimedAt = -10;
            if (s.Menus.BattleWindow == 0 || s.Menus.BattleDepth != 0 || data.View.ActingActor != BattleView.NoActor || !ui.Battle.PanelOpen) return;
            if (_censusHits > 40) { Finish(false, $"census: 40 hits and battler {need} still over half its HP"); return; }
            int actor = data.View.List.Actor;
            // the party's own Attack on it. On its own turn it hits the healthiest other fighter (a fiend only when no
            // other fighter stands), so the fiends live and the battle lasts until every fighter is measured.
            _censusVictim = need != actor ? need : -1;
            if (_censusVictim < 0)
            {
                int most = 0;
                foreach (var b in s.Battlers)
                    if (b.Exists && !b.Dead && b.Index < BattlerInfo.FirstMonster && b.Index != need && b.Hp > most) { most = b.Hp; _censusVictim = b.Index; }
            }
            if (_censusVictim < 0) foreach (var b in s.Battlers) if (b.Exists && !b.Dead && b.Index >= BattlerInfo.FirstMonster) { _censusVictim = b.Index; break; }
            if (now >= _censusTapAt)
            {
                if (ui.Battle.Commands.Cursor > 0) host.Tap(CommandList.Up);
                else host.Tap(Confirm);
                _censusTapAt = now + .25;
            }
        }

        private RagdollBody? Body(RagdollDirector director, int battler)
        {
            foreach (var b in director.Bodies) if (b.Battler == battler) return b;
            return null;
        }

        private static int MaxHp(Snapshot s, int battler)
        {
            foreach (var b in s.Battlers) if (b.Index == battler) return b.MaxHp;
            return -1;
        }

        private bool _pushedShot;
        private uint _finishFrom;
        private int _fallsBefore;
        private double _beforeAt, _paceBefore, _beforeTime, _switchTime;
        private uint _beforeUpdate;
        private int _dismissPresses;
        private string _dismissSeen = "";
        private Vector3 _revivedFrom;
        private ClipWriter? _clip;

        private int Failures() { int n = 0; foreach (var v in _verdicts) if (v.StartsWith("FAILED", StringComparison.Ordinal)) n++; return n; }

        private static float Flat(Vector3 v) { v.y = 0; return v.magnitude; }

        private void Next(Step step, double now) { _step = step; _since = now; _motion++; _deadline = 0; _menuSeen = _menuState = ""; }

        /// <summary>
        /// The cost, in three parts. At 60 fps (a frame carries one physics step), from the moment the three bodies
        /// fall: the ragdolls' own time a frame while they tumble and then lie (the budget, 0.3 ms) and what they
        /// allocate. Then uncapped, S seconds with ragdolls on and S with them off: the frame time.
        /// </summary>
        private void Cost(RagdollDirector director, Snapshot s, double now)
        {
            WaitOnGame(4 * _costSeconds + 30);
            float dt = Time.unscaledDeltaTime * 1000f;
            switch (_costPhase)
            {
                case 0:
                    // at 60 fps from the fall on (falling and coming to rest is the dearest part)
                    Progress($"three bodies falling, at 60 fps ({director.Bodies.Count})");
                    if (now - _since < 1 + _costSeconds * .5) break;
                    (_costHookMs, _costHookMost, _costHookFrames, _costBytes, _costBytesMost) = director.TakeCost(out _costSplit, out _costSlowest);
                    _costDrift = director.TakeDrift();
                    _costAsleep = director.TakeAsleep();
                    Verdict(director.Bodies.Count == _costBodies, $"{director.Bodies.Count} of {_costBodies} bodies lay through the measurement");
                    CostLine("falling and coming to rest, at 60 fps");
                    Debug.Log($"ffx selftest ragdolls: cost: the first KO's first two steps {director.FirstStepMs[0]:F3} and {director.FirstStepMs[1]:F3} ms "
                        + "(the session's first steps with ragdolls: a one-off)");
                    _costPhase = 1; _since = now;
                    break;
                case 1:
                    Progress($"three bodies lying, at 60 fps ({director.Bodies.Count})");
                    if (now - _since < _costSeconds * .5) break;
                    double fallingMs = _costHookMs;
                    long fallingBytes = _costBytes;
                    (_costHookMs, _costHookMost, _costHookFrames, _costBytes, _costBytesMost) = director.TakeCost(out _costSplit, out _costSlowest);
                    _costDrift = director.TakeDrift();
                    _costAsleep = director.TakeAsleep();
                    CostLine("lying, at 60 fps");
                    // The brief's budget was 0.3 ms. The owner accepted the cost as measured on 2026-12-04 (three falling:
                    // 0.316 ms at 8 and 2 solver iterations, 0.344 at the 12 and 4 the fall was reviewed with, which it
                    // keeps). The limit, 0.4 ms, passes those with room for run-to-run spread; lying stays under 0.2.
                    // Under water the bodies stayed awake to drift (B462: 0.64 ms measured) and the owner accepted 0.7 ms
                    // there on 2026-12-17 while a lane cut it (B488): a settled body now sleeps where it floats and is
                    // drawn swaying, so water is held to the same 0.4 ms again.
                    double accepted = .4;
                    Verdict(Math.Max(fallingMs, _costHookMs) < accepted,
                        $"three ragdolls cost {fallingMs:F3} ms a frame falling and {_costHookMs:F3} lying, at 60 fps (under {accepted:F1}, the owner's accepted cost)");
                    // B133 review: -1 is "not measurable in this build", which must not pass as "nothing allocated"
                    bool bytesKnown = fallingBytes >= 0 && _costBytes >= 0;
                    Verdict(bytesKnown && fallingBytes + _costBytes == 0, bytesKnown
                        ? $"nothing allocated a frame ({fallingBytes + _costBytes} bytes)"
                        : $"nothing allocated a frame: {FFXU.Runtime.Allocation.AllocCounter.NotMeasurable}");
                    _costFree = true;
                    _costPhase = 2; _since = now; _costFrames = 0; _costOnMs = 0;
                    Debug.Log($"ffx selftest ragdolls: cost: uncapped, {_costSeconds} s with ragdolls on from update {s.Update}");
                    break;
                case 2:
                    Progress("frame time, ragdolls on, uncapped");
                    if (now - _since < .5) break;
                    _costOnMs += dt; _costFrames++;
                    SampleCostFrame(dt, _onMain, _onRender, _onGpu, _onGap);
                    if (now - _since < _costSeconds + .5) break;
                    RagdollDirector.Forced = false;
                    _costPhase = 3; _since = now;
                    Debug.Log($"ffx selftest ragdolls: cost: ragdolls switched OFF at update {s.Update}");
                    break;
                case 3:
                    Progress("frame time, ragdolls off, uncapped");
                    if (now - _since < 1) break;
                    _costOffMs += dt; _costOffFrames++;
                    SampleCostFrame(dt, _offMain, _offRender, _offGpu, _offGap);
                    if (now - _since < _costSeconds + 1) break;
                    double on = _costOnMs / Math.Max(1, _costFrames), off = _costOffMs / Math.Max(1, _costOffFrames);
                    Debug.Log($"ffx selftest ragdolls: cost at {Screen.width}x{Screen.height} on {SystemInfo.graphicsDeviceName} ({SystemInfo.graphicsDeviceType}), uncapped: "
                        + $"ragdolls on {on:F3} ms a frame ({_costFrames} frames, {1000 / on:F0} fps), off {off:F3} ms ({_costOffFrames} frames, {1000 / off:F0} fps)");
                    Debug.Log($"ffx selftest ragdolls: work on  (3 KO, {StateView3D.Instance?.MapLevel}, {_onGap.Count} frames): mainWork {CostStat(_onMain)}, render {CostStat(_onRender)}, gpu {CostStat(_onGpu)}, gap {CostStat(_onGap)}");
                    Debug.Log($"ffx selftest ragdolls: work off (0 KO, {StateView3D.Instance?.MapLevel}, {_offGap.Count} frames): mainWork {CostStat(_offMain)}, render {CostStat(_offRender)}, gpu {CostStat(_offGpu)}, gap {CostStat(_offGap)}");
                    Next(Step.Done, now);
                    break;
            }
        }

        private bool _costFree;
        /// <summary>60 for the clip and the cost's budget (one physics step a frame); free for the cost's frame time.</summary>
        private int FrameRate => _costFree ? -1 : 60;

        private (double Mean, double P99, int Frames) _costDrift;
        /// <summary>Lane B488: of the floating bodies' steps in the phase, how many found each asleep and swaying, and how many there were.</summary>
        private (long Asleep, long Steps, long Still, long Easing, long Wave, long Pusher) _costAsleep;

        private void CostLine(string what) => Debug.Log($"ffx selftest ragdolls: cost {what}, at {Screen.width}x{Screen.height} on {SystemInfo.graphicsDeviceName}: "
            + $"the ragdolls' own time {_costHookMs:F3} ms a frame (most {_costHookMost:F3}, frame {_costSlowest.Frame} of the phase: {_costSlowest.Steps} step(s), "
            + $"Simulate {_costSlowest.StepMs:F3} of it) over {_costHookFrames} frames: Physics.Simulate {_costSplit.StepMs:F3}, "
            + $"the pushers and bounds {_costSplit.FollowMs:F3}, the rest {_costHookMs - _costSplit.StepMs - _costSplit.FollowMs:F3}; {_costSplit.Steps} physics steps "
            + $"({(double)_costSplit.Steps / Math.Max(1, _costHookFrames):F2} a frame); the floating bodies asleep and swaying (B488) for "
            + $"{_costAsleep.Asleep} of {_costAsleep.Steps} step(s) (the rest simulated: still settling {_costAsleep.Still}, easing {_costAsleep.Easing}, "
            + $"a wave {_costAsleep.Wave}, a pusher's capsules in reach {_costAsleep.Pusher}); drift (B462) {_costDrift.Mean:F4} ms a frame, p99 {_costDrift.P99:F4} "
            + $"over {_costDrift.Frames}; {(_costBytes < 0 ? FFXU.Runtime.Allocation.AllocCounter.NotMeasurable : $"{_costBytes} bytes allocated (most {_costBytesMost} in a frame)")}");

        private RagdollBody? Body(RagdollDirector director)
        {
            foreach (var b in director.Bodies) if (b.Battler == _ko) return b;
            return null;
        }

        private static Actor? Aeon(Snapshot s)
        {
            foreach (var a in s.Actors) if (a.Kind == 3) return a;
            return null;
        }

        private static int Hp(Snapshot s, int battler)
        {
            foreach (var b in s.Battlers) if (b.Index == battler) return b.Hp;
            return -1;
        }

        /// <summary>The game's own state, once a second: what must keep advancing whatever is drawn.</summary>
        private void State(Snapshot s, RagdollDirector director)
        {
            _line.Clear();
            _line.Append($"ffx selftest ragdolls: game update {s.Update} time {s.GameTime:F2}; ragdolls {(director.On ? "on" : "off")}, {director.Bodies.Count} body(ies); battlers");
            foreach (var b in s.Battlers)
            {
                if (!b.Exists) continue;
                _line.Append($" {b.Index}:hp{b.Hp}/ctb{b.Ctb}{(b.Dead ? "/KO" : "")}");
            }
            var v = BattleData.Shared.View;
            _line.Append("; order");
            for (int k = 0; k < v.TurnCount && k < 6; k++) _line.Append(' ').Append(v.Order[k].Actor);
            _line.Append("; the game's positions");
            foreach (var a in s.Actors)
            {
                if (a.Kind != 0 && a.Kind != 1 && a.Kind != 3 || !GameStateView.Drawn(a) && a.Kind != 0) continue;
                var p = GameStateView.FieldPoint(a.Position);
                _line.Append($" {a.Model}#{a.Slot}({p.x:F0},{p.y:F0},{p.z:F0})");
            }
            if (_step != Step.Cost)
            {
                var (ms, most, frames, bytes, _) = director.TakeCost();
                if (frames > 0) _line.Append($"; ragdolls {ms:F3} ms a frame (most {most:F3}) over {frames} frame(s), {bytes} bytes");
            }
            Debug.Log(_line.ToString());
        }

        /// <summary>
        /// One menu press at a time, chosen from what the game shows once the last press has settled (PoseSelfTest's
        /// way). On whoever's turn it is: the command <paramref name="row"/> by its name; without it, at the top level
        /// <paramref name="fallback"/> (or with <paramref name="sideways"/> one Right first: the side list), and in a
        /// list <paramref name="deep"/>. The 5 s rule: a window that stays the same with no press taken is no progress;
        /// while no window is open (someone acts) the game's updates are.
        /// </summary>
        private void Menu(GameHost host, Snapshot s, double now, string row, int fallback, int deep, bool sideways)
        {
            var m = s.Menus;
            string state = $"{m.BattleWindow:x}/{m.BattleCharacter}/{m.BattleDepth}/{m.BattleCursor}/{m.BattleTarget.Open}/{m.BattleIds.Length}";
            if (state != _menuState) { _menuState = state; _motion++; }
            if (m.BattleWindow == 0 || BattleData.Shared.View.ActingActor != BattleView.NoActor) { _waitingOnGame = true; return; }
            if (now < _nextTap || unchecked(s.Update - _tapAt) < 10) return;
            if (_rightsFor != m.BattleCharacter) { _rightsFor = m.BattleCharacter; _rights = 0; }
            int press = 0;
            if (m.BattleTarget.Open) press = Confirm;
            else if (m.BattleIds.Length >= 2)
            {
                int wanted = Row(m, row);
                if (wanted < 0 && m.BattleDepth == 0 && sideways && _rights == 0) press = Right;
                else
                {
                    if (wanted < 0) wanted = m.BattleDepth == 0 && !(sideways && _rights > 0) ? fallback : deep;
                    press = m.BattleCursor == wanted ? Confirm : m.BattleCursor < wanted ? Down : Up;
                }
                Debug.Log($"ffx selftest ragdolls: window of character {m.BattleCharacter}, level {m.BattleDepth}, cursor {m.BattleCursor}, for '{row}': {Rows(m)}");
            }
            if (press == 0) return;
            string seen = $"{m.BattleCharacter}/{m.BattleDepth}/{m.BattleCursor}/{m.BattleTarget.Open}/{m.BattleIds.Length}";
            bool settled = seen == _menuSeen;
            _menuSeen = seen;
            _nextTap = now + .7;
            if (press == Confirm && !settled) return;
            if (press == Right) _rights++;
            host.TapUpdates(press, 1);
            _tapAt = s.Update;
        }

        /// <summary>
        /// The aeon's Dismiss as ffx-rust's harness presses it (tools/replays/battle-overdrive.txt): on the aeon's command
        /// window, Right (its side list), Down twice, Confirm (Dismiss), Confirm (on itself). One press at a time, each
        /// once the window has settled; each logged with what the game shows after it.
        /// </summary>
        private void Dismiss(GameHost host, Snapshot s, double now)
        {
            var m = s.Menus;
            string state = $"{m.BattleWindow:x}/{m.BattleCharacter}/{m.BattleDepth}/{m.BattleCursor}/{m.BattleTarget.Open}/{m.BattleIds.Length}";
            if (state != _menuState) { _menuState = state; _motion++; Debug.Log($"ffx selftest ragdolls: dismiss: after {_dismissPresses} press(es) the window shows {state}: {Rows(m)}"); }
            if (_dismissPresses >= 12) { _waitingOnGame = true; return; }
            // only on the aeon's own window, nobody acting
            if (m.BattleWindow == 0 || BattleData.Shared.View.ActingActor != BattleView.NoActor || BattleHudView.ActorOf(s, m.BattleCharacter) is not { Kind: 3 })
            { _waitingOnGame = true; return; }
            if (now < _nextTap || unchecked(s.Update - _tapAt) < 12) return;
            // a press is taken once the window has shown the same thing twice
            bool settled = state == _dismissSeen;
            _dismissSeen = state;
            _nextTap = now + .5;
            if (!settled) return;
            // by what the window shows (a press the game drops is pressed again): the side list from the top level
            // (Right), Dismiss in it by name, then the target (Confirm). A list without Dismiss: back (Cancel).
            int dismiss = Row(m, "Dismiss");
            int press;
            if (m.BattleTarget.Open) press = Confirm;
            else if (dismiss >= 0) press = m.BattleCursor < dismiss ? Down : m.BattleCursor > dismiss ? Up : Confirm;
            else if (m.BattleDepth == 0) press = m.BattleCursor != 0 ? Up : Right;
            else press = Cancel;
            host.TapUpdates(press, 1);
            _tapAt = s.Update;
            _dismissPresses++;
            _dismissSeen = "";
        }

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
            for (int i = 0; 2 * i + 1 < m.BattleIds.Length; i++) sb.Append(i == 0 ? "" : ", ").Append(Text?.Kernel(Id(m, i)));
            return sb.ToString();
        }

        /// <summary>
        /// B462 review (<c>--ragdoll-closeup</c>): finds a standing fighter's face. Its eye height is the drawn skin's top
        /// twelfth; the way it faces is -z of its root (<see cref="PoseSelfTest.FacingOf"/>). Both are kept in the frame of
        /// its head bone (the rig's <c>Head</c>, else the skeleton bone nearest that point), so the same close-up follows
        /// the face wherever the KO'd body lies. False when it is not drawn.
        /// </summary>
        private bool CaptureFace(StateView3D world, Snapshot s, int battler)
        {
            _faceBone = null;
            if (BattleHudView.ActorOf(s, battler) is not { } a || world.ActorRoot(a.Slot) is not { } root
                || world.RigView(a.Slot) is not { } rig)
            {
                Debug.Log($"ffx selftest ragdolls: battler {battler} has no drawn face to close in on");
                return false;
            }
            _faceSkins.Clear();
            rig.SkinnedRenderers(_faceSkins);
            var box = new Bounds();
            bool any = false;
            foreach (var skin in _faceSkins)
            {
                if (skin == null || !skin.enabled || !skin.gameObject.activeInHierarchy) continue;
                if (!any) { box = skin.bounds; any = true; } else box.Encapsulate(skin.bounds);
            }
            if (!any) { Debug.Log($"ffx selftest ragdolls: battler {battler} shows no skin"); return false; }
            float height = box.size.y;
            var eye = new Vector3(box.center.x, box.max.y - height / 12, box.center.z);
            var bone = rig.Bone(Animation.CanonicalRig.Head);
            string how = "its rig's Head bone";
            if (bone == null)
            {
                _faceBones.Clear(); _faceParents.Clear(); _faceElements.Clear(); _faceRests.Clear();
                rig.Skeleton(_faceBones, _faceParents, _faceElements, _faceRests);
                float best = float.MaxValue;
                foreach (var t in _faceBones)
                    if (t != null && (t.position - eye).sqrMagnitude < best) { best = (t.position - eye).sqrMagnitude; bone = t; }
                how = "the skeleton bone nearest its eye height";
            }
            if (bone == null) { Debug.Log($"ffx selftest ragdolls: battler {battler} has no head bone"); return false; }
            // the head's middle over the bone (the skin's box middle is the body's, and a stance leans); the height
            // is kept near the head bone, since a skin's box can reach well over the head
            eye = new Vector3(bone.position.x, EyeHeight(box.max.y, height, bone.position.y), bone.position.z);
            var face = PoseSelfTest.FacingOf(root);
            _faceBone = bone;
            _faceSlot = a.Slot;
            _faceLocalAt = bone.InverseTransformPoint(eye);
            _faceLocalDir = bone.InverseTransformDirection(face);
            _faceDist = height / 3; // a fighter is about 1.8 m tall: 0.6 m out
            Debug.Log(FormattableString.Invariant(
                $"ffx selftest ragdolls: face of battler {battler} ({world.VisualModelName(a.Slot)}): head {bone.name} ({how}) at height {bone.position.y:F1}, skin top {box.max.y:F1}, eye at {eye:F1}, faces ({face.x:F2}, {face.z:F2}), height {height:F1}, camera {_faceDist:F1} out"));
            return true;
        }

        /// <summary>
        /// B462 review: holds the drawn camera in front of the face found by <see cref="CaptureFace"/>, about 0.6 m out
        /// along the way the face points now (standing, or lying however the body fell), looking at eye height.
        /// </summary>
        private bool AimFace(StateView3D world, KoView view = KoView.Standing)
        {
            if (_faceBone == null || !_faceBone) return false;
            var at = _faceBone.TransformPoint(_faceLocalAt);
            var dir = _faceBone.TransformDirection(_faceLocalDir);
            if (!(dir.sqrMagnitude > 1e-8f) || !RagdollGuard.Finite(at)) return false;
            world.CloseUp = (CloseUpFrom(at, dir, _faceDist, view), at);
            world.CloseUpFov = 35f;
            return true;
        }

        /// <summary>The most the eye sits over the head bone, as a part of the skin's height (a head is about 1/8).</summary>
        internal const float EyeOverHead = .07f;

        /// <summary>
        /// B589 review: the eye height of a face close-up: the skin box's top twelfth, but never more than
        /// <see cref="EyeOverHead"/> of the height over the head bone, nor under it. HD Rikku's (c107) skins reach about 5
        /// units over her head (a box 21.2 high against Yuna's 17), so the top-twelfth eye sat in the air: the standing
        /// close-up showed only grass, and, kept in the head bone's frame, the KO close-up aimed at the ground beside her.
        /// </summary>
        internal static float EyeHeight(float boxTop, float height, float headY)
        {
            float eye = boxTop - height / 12;
            return Mathf.Clamp(eye, headY, headY + height * EyeOverHead);
        }

        /// <summary>B589 review: where a face close-up looks from.</summary>
        internal enum KoView { Standing, Front, Behind, Above }

        /// <summary>The least rise of a KO close-up over the head (sin 20°): never under the ground the body lies on.</summary>
        internal const float KoMinRise = .34f;

        /// <summary>
        /// B589 review: the camera of a face close-up, <paramref name="dist"/> from <paramref name="at"/> (the head).
        /// Standing: along the face. A KO'd body's face can point into the ground (lying face down), where the old
        /// close-up put the camera under the floor and showed a boot or a cloth strip against the sky; so a KO view
        /// rises at least <see cref="KoMinRise"/> over the head: Front on the face's side, Behind on the back of the
        /// head (the owner's 0214/0216 view), Above nearly straight down.
        /// </summary>
        internal static Vector3 CloseUpFrom(Vector3 at, Vector3 face, float dist, KoView view)
        {
            var dir = face.sqrMagnitude > 1e-8f ? face.normalized : Vector3.back;
            var flat = new Vector3(dir.x, 0, dir.z);
            flat = flat.sqrMagnitude > 1e-6f ? flat.normalized : Vector3.back;
            switch (view)
            {
                case KoView.Behind:
                    dir = -dir;
                    flat = -flat;
                    break;
                case KoView.Above:
                    // a hair off the vertical toward the face, so the view keeps a steady roll
                    dir = (Vector3.up + flat * .05f).normalized;
                    break;
            }
            if (view != KoView.Standing && dir.y < KoMinRise)
                dir = flat * Mathf.Sqrt(1 - KoMinRise * KoMinRise) + Vector3.up * KoMinRise;
            // a face turned straight up (lying on its back): look down from a hair off the vertical, so the view keeps
            // a steady roll
            var from = at + dir * dist;
            if (view != KoView.Above && Mathf.Abs(dir.y) > .97f) from += Vector3.forward * (dist * .05f);
            return from;
        }

        /// <summary>B462 review: a face still and its eye line (HP, the drawing-only KO bit, lids and closed-eye frame).</summary>
        private void FaceShot(string tag, Snapshot s, StateView3D world, int battler)
        {
            Shot(tag, s);
            var dir = _faceBone != null ? _faceBone.TransformDirection(_faceLocalDir).normalized : Vector3.zero;
            Debug.Log(FormattableString.Invariant(
                $"ffx selftest ragdolls: {tag}: battler {battler} HP {Hp(s, battler)}/{MaxHp(s, battler)}, drawing-only KO {(battler < 32 && (RagdollDirector.SimulatedKo >> battler & 1u) != 0)}, face points ({dir.x:F2}, {dir.y:F2}, {dir.z:F2}); {world.EyeReport(_faceSlot)}"));
        }

        // ---- pictures ---------------------------------------------------------------------------------------------------

        private void Shot(string tag, Snapshot s)
        {
            if (_shotDir == null) return;
            Directory.CreateDirectory(_shotDir);
            string file = Path.Combine(Path.GetFullPath(_shotDir), $"{++_shots:00}-{tag}.png");
            StartCoroutine(Capture(file, s.Update));
        }

        private static IEnumerator Capture(string file, uint update)
        {
            yield return new WaitForEndOfFrame();
            Texture2D? rgba = null, rgb = null;
            try
            {
                rgba = ScreenCapture.CaptureScreenshotAsTexture();
                // the classic target's alpha is a blend channel, not the picture's transparency
                rgb = new Texture2D(rgba.width, rgba.height, TextureFormat.RGB24, false);
                rgb.SetPixels32(rgba.GetPixels32()); rgb.Apply();
                File.WriteAllBytes(file, rgb.EncodeToPNG());
                Debug.Log($"ffx selftest ragdolls: picture {file} at update {update}");
            }
            finally
            {
                if (rgba != null) Destroy(rgba);
                if (rgb != null) Destroy(rgb);
            }
        }

        /// <summary>
        /// Every drawn frame of a clip, read back from the GPU without waiting for it and written as JPEG on a worker
        /// thread, so the capture does not slow the frames it captures; each frame's game time goes to frames.csv.
        /// </summary>
        private sealed class ClipWriter
        {
            private readonly string _dir;
            private string _tag = "";
            private int _left, _frame;
            private readonly StreamWriter _csv;
            private int _pending;
            public ClipWriter(string dir)
            {
                _dir = dir;
                Directory.CreateDirectory(dir);
                _csv = new StreamWriter(Path.Combine(dir, "frames.csv")) { AutoFlush = true };
                // the picture's rows: read back bottom first on some graphics APIs (flip them when encoding the clip)
                _csv.WriteLine($"# rows from the top: {!SystemInfo.graphicsUVStartsAtTop}; {SystemInfo.graphicsDeviceType}");
                _csv.WriteLine("clip,frame,update,alpha,game_time_s,real_time_s");
            }
            /// <summary>The game time of the moment drawn: between the last two snapshots' clocks, as the characters are.</summary>
            private static double Drawn(GameStateView view) =>
                view.Previous is { } p && view.Current is { } c ? p.GameTime + (c.GameTime - p.GameTime) * view.Alpha : view.Current?.GameTime ?? 0;
            public void Start(string tag, int frames) { _tag = tag; _left = frames; _frame = 0; Directory.CreateDirectory(Path.Combine(_dir, tag)); }
            public void Frame(Snapshot s, GameStateView view)
            {
                if (_left <= 0) return;
                if (_pending > 24) { _csv.WriteLine($"{_tag},skipped,{s.Update},{view.Alpha:F3},,{Time.realtimeSinceStartupAsDouble:F4}"); return; }
                _left--;
                var rt = RenderTexture.GetTemporary(Screen.width, Screen.height, 0, RenderTextureFormat.ARGB32);
                ScreenCapture.CaptureScreenshotIntoRenderTexture(rt);
                string file = Path.Combine(_dir, _tag, $"{_frame:0000}.jpg");
                _csv.WriteLine($"{_tag},{_frame},{s.Update},{view.Alpha:F3},{Drawn(view):F4},{Time.realtimeSinceStartupAsDouble:F4}");
                _frame++;
                _pending++;
                int w = rt.width, h = rt.height;
                AsyncGPUReadback.Request(rt, 0, TextureFormat.RGBA32, request =>
                {
                    RenderTexture.ReleaseTemporary(rt);
                    if (request.hasError) { _pending--; return; }
                    var data = new NativeArray<byte>(request.GetData<byte>(), Allocator.Persistent);
                    System.Threading.Tasks.Task.Run(() =>
                    {
                        try
                        {
                            var jpg = ImageConversion.EncodeNativeArrayToJPG(data, UnityEngine.Experimental.Rendering.GraphicsFormat.R8G8B8A8_SRGB, (uint)w, (uint)h, 0, 88);
                            File.WriteAllBytes(file, jpg.ToArray());
                            jpg.Dispose();
                        }
                        finally { data.Dispose(); System.Threading.Interlocked.Decrement(ref _pending); }
                    });
                });
            }
        }

        private void StartCostRecorders()
        {
            RagdollJit.Prepare();   // lane B488: compiled now, not in a frame the phase measures
            _recMain = TryRecorder(ProfilerCategory.Render, "CPU Main Thread Frame Time");
            _recWait = TryRecorder(ProfilerCategory.Render, "CPU Main Thread Present Wait Time");
            _recGfxWait = TryRecorder(ProfilerCategory.Render, "Gfx.WaitForPresentOnGfxThread");
            _recRender = TryRecorder(ProfilerCategory.Render, "CPU Render Thread Frame Time");
            _recGpu = TryRecorder(ProfilerCategory.Render, "GPU Frame Time");
        }

        private void DisposeCostRecorders()
        {
            if (_recMain.Valid) _recMain.Dispose();
            if (_recWait.Valid) _recWait.Dispose();
            if (_recGfxWait.Valid) _recGfxWait.Dispose();
            if (_recRender.Valid) _recRender.Dispose();
            if (_recGpu.Valid) _recGpu.Dispose();
        }

        private static ProfilerRecorder TryRecorder(ProfilerCategory cat, string name)
        {
            try { return ProfilerRecorder.StartNew(cat, name, 1); }
            catch { return default; }
        }

        private void SampleCostFrame(float dtMs, List<double> mainOut, List<double> renderOut, List<double> gpuOut, List<double> gapOut)
        {
            gapOut.Add(dtMs);
            double m = _recMain.Valid && _recMain.Count > 0 && _recMain.LastValue > 0 ? _recMain.LastValue * 1e-6 : -1;
            double wPresent = _recWait.Valid && _recWait.Count > 0 && _recWait.LastValue >= 0 ? _recWait.LastValue * 1e-6 : 0;
            double wGfx = _recGfxWait.Valid && _recGfxWait.Count > 0 && _recGfxWait.LastValue >= 0 ? _recGfxWait.LastValue * 1e-6 : 0;
            if (m > 0) mainOut.Add(Math.Max(0.0, m - Math.Max(wPresent, wGfx)));
            if (_recRender.Valid && _recRender.Count > 0 && _recRender.LastValue > 0) renderOut.Add(_recRender.LastValue * 1e-6);
            double g = _recGpu.Valid && _recGpu.Count > 0 && _recGpu.LastValue > 0 ? _recGpu.LastValue * 1e-6 : -1;
            if (g > 0) gpuOut.Add(g);
        }

        private static string CostStat(List<double> values)
        {
            if (values.Count == 0) return "n/a";
            double sum = 0;
            for (int i = 0; i < values.Count; i++) sum += values[i];
            values.Sort();
            double mean = sum / values.Count;
            double p95 = values[Math.Min(values.Count - 1, (int)Math.Ceiling(0.95 * values.Count) - 1)];
            double p99 = values[Math.Min(values.Count - 1, (int)Math.Ceiling(0.99 * values.Count) - 1)];
            return FormattableString.Invariant($"{mean:F3} ms (p95 {p95:F3}, p99 {p99:F3})");
        }

        private void OnDestroy() => DisposeCostRecorders();

        private void Finish(bool pass, string why)
        {
            if (_finish) return;
            _finish = true;
            DisposeCostRecorders();
            RagdollDirector.SimulatedKo = 0;
            RagdollDirector.SimulatedHiddenWeapon = -1;
            foreach (var v in _verdicts) Debug.Log($"ffx selftest ragdolls: {v}");
            Debug.Log($"ffx selftest ragdolls: {(pass ? "PASS" : "FAIL")} ({why})");
            StartCoroutine(Exit(pass));
        }

        private static IEnumerator Exit(bool pass)
        {
            // the clip's last frames are written on worker threads
            yield return new WaitForSecondsRealtime(1.5f);
            SelfTestExit.Quit(pass ? 0 : 1);
        }
    }
}
