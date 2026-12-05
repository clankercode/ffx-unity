#nullable enable
using System;
using System.Collections;
using System.Globalization;
using System.IO;
using System.Text;
using FFXU.Api;
using FFXU.Runtime.UI.Battle.Overdrive;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

namespace FFXU.Runtime.UI.Battle
{
    /// <summary>
    /// Lane B52's live check, <c>--selftest-battle-cameras --devsave=7 --battle=6,0,0</c> (the flag turns the toolbar on
    /// for the run). It waits for the battle's command window and its camera list, then:
    /// <list type="bullet">
    /// <item><b>Learn:</b> steps through every camera and checks each one shows: the first step through the key and
    /// the second through the pad's L3, each pressed on a device the check adds, then the rest with the toolbar's own
    /// step;</item>
    /// <item><b>Verify:</b> steps round again (auto, then every camera). Every place is known by now, so each shot is
    /// checked against where it stood before, by the module, by the state API's camera and by the camera the scene
    /// draws: the game's camera follows.</item>
    /// <item><b>Attack:</b> holds the last camera, lets one attack play (its own camera takes over meanwhile) and checks
    /// the pick is back when the attack ends;</item>
    /// <item><b>Auto:</b> sets auto and checks the game's own camera returns with nothing left written, then that a step
    /// works again.</item>
    /// </list>
    /// <c>--camera-shots=DIR</c> saves a picture of each camera and of the toolbar open; <c>--camera-clip=DIR</c>
    /// records every frame at 60 fps from the first step to the end, with the toolbar open. Fails within about 5 s when
    /// stuck (40 s while a battle opens, a message window waits or an action plays).
    /// </summary>
    internal sealed class BattleCameraSelfTest : MonoBehaviour
    {
        private const int Confirm = 0x1c, Cancel = 0x2d, Up = 0xc8;
        /// <summary>No progress for this long while the game waits for a command: stuck.</summary>
        private const double StallSeconds = 5.0;
        /// <summary>A battle's opening, a message window and one action (with the turns after it) may take this long.</summary>
        private const double SlowSeconds = 40.0;
        /// <summary>How long each camera stays before the next step, so a clip shows each one.</summary>
        private const double HoldSeconds = 0.4;

        private enum Phase { Start, Wait, Learn, Verify, Attack, Return, Auto, Again, Done }

        private Phase _phase;
        private int _frame, _count, _pick, _want, _held, _steps, _autos, _shots, _drawnChecks;
        private bool _finish, _asked, _pinBar, _barShot, _sawAction, _actionCamera, _pickDropped, _clipOn;
        private double _started, _readySince = -1, _readyAt = -1, _updateAt, _stepAt, _nextTap, _tapAt, _holdUntil, _actionAt = -1, _actionEnd, _backAt = -1;
        /// <summary>A camera arrived and its picture waits until the shot has shown through the hold.</summary>
        private bool _shotDue;
        /// <summary>
        /// Devices the check adds so that its first two steps go through the key and the pad's L3 as a player's would
        /// (the toolbar's own check each frame reads them). Each is removed as soon as its step has arrived.
        /// </summary>
        private Keyboard? _testKeys;
        private Gamepad? _testPad;
        /// <summary>Steps that arrived after the key or the pad's L3 was pressed on a device the check added.</summary>
        private int _byDevice;
        private float _drawnMin = float.MaxValue, _drawnMax;
        private uint _lastUpdate, _restores;
        private string _lastKey = "", _shotDir = "", _clipDir = "", _tag = "", _look = "remastered", _menuSeen = "";
        private Vector3? _startEye, _lastPlace, _lastDrawn;
        private readonly StringBuilder _names = new();
        private FrameClip? _clip;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (!GameSettings.Flag("selftest-battle-cameras") && GameSettings.Arg("selftest-battle-cameras") == null) return;
            new GameObject("Battle camera check").AddComponent<BattleCameraSelfTest>();
        }

        private void Awake()
        {
            _started = _updateAt = _stepAt = Time.realtimeSinceStartupAsDouble;
            _look = GameSettings.ForceClassic ? "classic" : "remastered";
            _tag = GameSettings.Arg("camera-tag") ?? "";
            if (GameSettings.Arg("camera-shots") is { } sdir)
                _shotDir = Path.IsPathRooted(sdir) ? sdir : Path.Combine(Paths.Data, sdir);
            if (_shotDir.Length > 0) Directory.CreateDirectory(_shotDir);
            if (GameSettings.Arg("camera-clip") is { } cdir)
            {
                _clipDir = Path.IsPathRooted(cdir) ? cdir : Path.Combine(Paths.Data, cdir);
                QualitySettings.vSyncCount = 0;
                Application.targetFrameRate = 60;
            }
        }

        private void OnDestroy() => _clip?.Close();

        private void LateUpdate()
        {
            if (_finish || _phase == Phase.Done || Ui.Instance == null || GameHost.Instance is not { } host) return;
            if (host.Error.Length != 0) { Finish(false, host.Error); return; }
            double now = Time.realtimeSinceStartupAsDouble;
            if (now - _started > GameSettings.Int("selftest-timeout", 180)) { Finish(false, $"timed out in phase {_phase}"); return; }
            if (host.Game == null || host.View.Current is not { } s) return;
            _frame++;
            if (s.Update != _lastUpdate) { _lastUpdate = s.Update; _updateAt = now; }
            else if (now - _updateAt > StallSeconds) { Finish(false, $"game update stopped at {s.Update} in phase {_phase}"); return; }
            switch (_phase)
            {
                case Phase.Start: RunStart(host, s, now); break;
                case Phase.Wait: RunWait(host, s, now); break;
                case Phase.Learn:
                case Phase.Verify: RunSteps(host, s, now); break;
                case Phase.Attack: RunAttack(host, s, now); break;
                case Phase.Return: RunReturn(host, s, now); break;
                case Phase.Auto: RunAuto(host, s, now); break;
                case Phase.Again: RunAgain(host, s, now); break;
            }
        }

        private void RunStart(GameHost host, Snapshot s, double now)
        {
            if (!BattleCameraBar.Enabled)
            {
                // (--battle-cameras=off wins over the flag): nothing is read or drawn, so there is nothing to check
                Finish(false, "the toolbar is off for this run: none of the battle's cameras is read or drawn");
                return;
            }
            if (s.World.Battle) { Next(Phase.Wait, now); return; }
            bool ready = s.World.Map > 0 && !s.World.MapChange && s.World.Event.Length > 0;
            if (!ready) { _readySince = -1; Progress("the field loads", now, SlowSeconds); return; }
            if (_readySince < 0) _readySince = now;
            if (now - _readySince < 1.5 || _frame < 30) return;
            string[] parts = (GameSettings.Arg("battle") ?? "6,0,0").Split(',');
            if (parts.Length != 3 || !int.TryParse(parts[0], out int field) || !int.TryParse(parts[1], out int group)
                || !int.TryParse(parts[2], out int formation))
            {
                Finish(false, "use --battle=FIELD,GROUP,FORMATION");
                return;
            }
            if (!host.Game!.RequestBattle(field, group, formation))
            {
                Finish(false, "cannot queue battle: " + host.Game.LastError);
                return;
            }
            Next(Phase.Wait, now);
        }

        /// <summary>Waits for the battle's command window, its list and the game's own camera showing.</summary>
        private void RunWait(GameHost host, Snapshot s, double now)
        {
            if (Talking(host, s, now)) return;
            var hud = BattleHudView.Current;
            if (hud == null || !s.World.Battle) { Progress($"the battle starts (in battle {s.World.Battle})", now, SlowSeconds); return; }
            var c = hud.Cameras;
            // a battle with no list to pick from is said at once, once its file has had three seconds to load
            if (c.Valid && c.Age > 90 && (c.NoShots == BattleCameras.None.NoIdleEntry || c.NoShots == BattleCameras.None.Malformed
                || c.NoShots == BattleCameras.None.NoSite || c.NoShots == BattleCameras.None.OneShot))
            {
                Finish(false, $"{(c.Name.Length > 0 ? c.Name : "this battle")} offers no camera list ({c.NoShots})");
                return;
            }
            bool idle = Idle(s);
            if (!c.HasList || !idle || c.Showing < 0 || c.Showing != c.GameShot)
            {
                _readyAt = -1;
                Progress($"the list and the idle camera (list {c.HasList}, idle {idle}, showing {c.Showing})", now, SlowSeconds);
                return;
            }
            // the HUD draws a decoded update after this check reads it: give its toolbar a moment to catch up
            if (_readyAt < 0) { _readyAt = now; return; }
            if (now - _readyAt < 0.3) return;
            int n = c.Shots.Count;
            _names.Clear();
            foreach (var shot in c.Shots) { if (_names.Length > 0) _names.Append(", "); _names.Append(shot.Name); }
            _startEye = s.Camera.Eye;
            Debug.Log($"ffx cameras: {c.Name} has {n} cameras: {_names}; the game's own is {c.GameShot} ({c.Shots[c.GameShot].Name})");
            if (!hud.CameraBar.Drawn || hud.CameraBar.Indicator != "Camera · auto")
            {
                Finish(false, $"the toolbar should read 'Camera · auto' while the game waits: drawn {hud.CameraBar.Drawn}, '{hud.CameraBar.Indicator}'"
                    + $" (enabled {BattleCameraBar.Enabled}, list {c.HasList}, showing {c.Showing}, pick {c.Pick}, pending {c.Pending},"
                    + $" menu mask {s.Menus.MainMask:x}, results {s.Menus.BattleEnd.Open}, PC menu {s.Menus.EscMenu},"
                    + $" messages {s.Messages.Count}, status line {BattleData.Shared.Text?.BattleStatus(s)?.Length ?? -1})");
                return;
            }
            if (!Near(s.Camera.Eye, c.Eye, 1f))
            {
                Finish(false, $"the module's camera {c.Eye} is not where the game's is {s.Camera.Eye}");
                return;
            }
            _pick = BattleCameraBar.Auto;
            _count = 0;
            if (_clipDir.Length > 0)
            {
                _clip = new FrameClip(_clipDir, 1800);
                _clipOn = true;
                StartCoroutine(RecordClip());
            }
            Next(Phase.Learn, now);
        }

        /// <summary>Learn: every camera once (its place is learned as it first shows). Verify: auto and every camera again.</summary>
        private void RunSteps(GameHost host, Snapshot s, double now)
        {
            if (!InBattle(s) || Talking(host, s, now)) return;
            var hud = BattleHudView.Current;
            if (hud == null) return;
            KeepBar(hud);
            if (!Idle(s)) { Progress("the command window", now, SlowSeconds); return; }
            int n = hud.Cameras.Shots.Count;
            if (_count >= (_phase == Phase.Learn ? n : n + 1))
            {
                // the last camera is pictured and checked like the others once it has settled (not counted as a pick that
                // showed again: the second round opens on it, still showing, and counts it there)
                if (now < _holdUntil || !Settled(s, hud.Cameras, false)) { Progress("the last camera's hold", now, StallSeconds); return; }
                Snap(hud);
                _held = n - 1;
                if (_phase == Phase.Learn) { _pinBar = true; _count = 0; Next(Phase.Verify, now); }
                else Next(Phase.Attack, now);
                return;
            }
            if (!StepAndCheck(host, s, now, 1, _phase == Phase.Verify)) return;
            _count++;
        }

        /// <summary>
        /// One step of <paramref name="d"/> through the toolbar and its check: false while it is under way (the caller
        /// keeps calling, and its state in the key fails a stuck step), true once the camera shows and was checked.
        /// </summary>
        private bool StepAndCheck(GameHost host, Snapshot s, double now, int d, bool verify)
        {
            var hud = BattleHudView.Current;
            var bar = hud.CameraBar;
            var c = hud.Cameras;
            if (!_asked)
            {
                if (now < _holdUntil) return false;
                if (!Settled(s, c, verify)) return false;
                Snap(hud);
                _want = d == 0 ? BattleCameraBar.Auto : BattleCameraBar.Stepped(_pick, c.Shots.Count, d);
                if (!AskedByDevice()) bar.Step(host.Game, d);
                _asked = true;
                return false;
            }
            int place = _want < 0 ? c.GameShot : _want;
            if (c.Pick != _want || c.Pending || c.Showing != place)
            {
                Progress($"step to {_want}: pick {c.Pick}, pending {c.Pending}, showing {c.Showing}", now, StallSeconds);
                return false;
            }
            Arrived(s, c, bar, verify);
            if (_finish) return false;
            if (_testKeys != null || _testPad != null) { _byDevice++; DropDevices(); }
            _pick = _want;
            _asked = false;
            _shotDue = _shotDir.Length > 0 && _want >= 0;
            _holdUntil = now + HoldSeconds;
            return true;
        }

        /// <summary>
        /// In Learn, the first step is asked by the key and the second by the pad's L3, each pressed on a device the
        /// check adds: the toolbar's own check each frame has to read it and step, as it does for a player. True when
        /// this step is one of those.
        /// </summary>
        private bool AskedByDevice()
        {
            if (_phase != Phase.Learn || _count > 1) return false;
            var key = FfxuKeys.KeyOf(FfxuAction.CameraNext);
            if (_count == 0)
            {
                if (key == Key.None) return false;
                _testKeys = InputSystem.AddDevice<Keyboard>();
                InputSystem.QueueStateEvent(_testKeys, new KeyboardState(key));
            }
            else
            {
                _testPad = InputSystem.AddDevice<Gamepad>();
                InputSystem.QueueStateEvent(_testPad, new GamepadState().WithButton(GamepadButton.LeftStick));
            }
            return true;
        }

        /// <summary>The devices the check added, let go: the key and the button released, and each device removed.</summary>
        private void DropDevices()
        {
            if (_testKeys is { } keys) { InputSystem.QueueStateEvent(keys, new KeyboardState()); InputSystem.RemoveDevice(keys); _testKeys = null; }
            if (_testPad is { } pad) { InputSystem.QueueStateEvent(pad, new GamepadState()); InputSystem.RemoveDevice(pad); _testPad = null; }
        }

        /// <summary>The camera asked for shows, and the toolbar says so.</summary>
        private void Arrived(Snapshot s, BattleCameras c, BattleCameraBar bar, bool verify)
        {
            int n = c.Shots.Count;
            int place = _want < 0 ? c.GameShot : _want;
            string count = (_want + 1).ToString(CultureInfo.InvariantCulture) + " / " + n.ToString(CultureInfo.InvariantCulture);
            var shot = c.Shots[place];
            if (!bar.Drawn || bar.Indicator != (_want < 0 ? "Camera · auto" : "Camera " + count))
            {
                Finish(false, $"the toolbar should read '{(_want < 0 ? "Camera · auto" : "Camera " + count)}': drawn {bar.Drawn}, '{bar.Indicator}'");
                return;
            }
            if (shot.Place is not { } at)
            {
                Finish(false, $"camera {count} ({shot.Name}) shows, but its place is not known");
                return;
            }
            // the module's camera is where it says (a second time round: where that shot stood before)
            if (verify && !Near(c.Eye, at, 1f))
            {
                Finish(false, $"camera {count} ({shot.Name}): the module's camera {c.Eye} is not at the shot's place {at}");
                return;
            }
        }

        /// <summary>
        /// Just before a step away from the camera that has shown through the hold, when everything has settled (the
        /// scene's camera and the state API's follow the game's a frame behind): the game's camera is at the shot's
        /// place, and the camera the scene draws moved as the game's did since the shot before.
        /// </summary>
        private bool Settled(Snapshot s, BattleCameras c, bool verify)
        {
            int shown = _pick < 0 ? c.GameShot : _pick;
            string count = (_pick + 1).ToString(CultureInfo.InvariantCulture) + " / " + c.Shots.Count;
            if (c.Showing != shown || c.Shots[shown].Place is not { } at)
            {
                Finish(false, $"camera {count} ({c.Shots[shown].Name}) should be showing before the next step: showing {c.Showing}");
                return false;
            }
            if (!Near(c.Eye, at, 1f))
            {
                Finish(false, $"camera {count} ({c.Shots[shown].Name}): the module's camera {c.Eye} is not at the shot's place {at}");
                return false;
            }
            if (!Near(s.Camera.Eye, at, 1f))
            {
                Finish(false, $"camera {count} ({c.Shots[shown].Name}): the game's camera {s.Camera.Eye} is not at the shot's place {at}");
                return false;
            }
            Vector3 drawn = Drawn(s);
            if (_lastPlace is { } lastAt && Vector3.Distance(lastAt, at) > 2f && _lastDrawn is { } lastDrawn)
            {
                float game = Vector3.Distance(lastAt, at), scene = Vector3.Distance(lastDrawn, drawn);
                if (scene < 1e-4f)
                {
                    Finish(false, $"camera {count} ({c.Shots[shown].Name}): the scene's camera stayed at {drawn} while the game's moved {game.ToString("F1", CultureInfo.InvariantCulture)} units");
                    return false;
                }
                _drawnChecks++;
                _drawnMin = Math.Min(_drawnMin, scene / game);
                _drawnMax = Math.Max(_drawnMax, scene / game);
            }
            _lastPlace = at;
            _lastDrawn = drawn;
            // the first camera of the battle again after auto: where it stood when the battle began
            if (_pick < 0 && _phase == Phase.Again && _count == 0 && _startEye is { } start && !Near(s.Camera.Eye, start, 1f))
            {
                Finish(false, $"auto should bring the game's own camera back: {s.Camera.Eye}, was {start}");
                return false;
            }
            if (verify) { if (_pick >= 0) _steps++; else _autos++; }
            return true;
        }

        /// <summary>Attack with the last camera held: Attack is the first row; the battle view's own walk aims at a fiend and confirms.</summary>
        private void RunAttack(GameHost host, Snapshot s, double now)
        {
            if (!InBattle(s)) return;
            var view = BattleData.Shared.View;
            var hud = BattleHudView.Current;
            if (hud == null) return;
            KeepBar(hud);
            if (view.ActingActor != BattleView.NoActor)
            {
                _sawAction = true;
                if (_actionAt < 0) _actionAt = now;
                Watch(hud.Cameras, "the attack plays", now);
                return;
            }
            if (_sawAction) { _actionEnd = now; Next(Phase.Return, now); return; }
            if (Talking(host, s, now)) return;
            if (_lastPlace != null)
            {
                // the held camera has shown through the hold: check it, then let the action's cameras take over
                if (now < _holdUntil) return;
                if (!Settled(s, hud.Cameras, false)) return;
                _lastPlace = null;
            }
            var m = s.Menus;
            if (m.BattleTarget.Open)
            {
                if (now >= _nextTap)
                {
                    int fiend = -1;
                    foreach (var b in s.Battlers)
                        if (b.Exists && !b.Dead && b.Index >= BattleHudView.FirstMonster) { fiend = b.Index; break; }
                    if (fiend < 0) { Finish(false, "no fiend is up to attack"); return; }
                    BattleData.Shared.PickTarget?.Invoke(fiend, true);
                    _nextTap = now + 0.6;
                }
                Progress($"the target window (side {m.BattleTarget.Side}, cursor {m.BattleTarget.Character})", now, StallSeconds);
                return;
            }
            if (m.BattleWindow == 0 || m.BattleIds.Length < 2) { Progress("the command window", now, SlowSeconds); return; }
            if (m.BattleDepth > 0) { Tap(host, s, Cancel, now, 0.5); Progress($"back from depth {m.BattleDepth}", now, StallSeconds); return; }
            var list = view.List;
            if (list.Open && list.Depth == 0 && list.Count > 0 && list.Cells[0].Locked) { Finish(false, "Attack is locked in this battle"); return; }
            TapSettled(host, s, m, m.BattleCursor == 0 ? Confirm : Up, now);
            Progress($"choose Attack (row {m.BattleCursor}, character {m.BattleCharacter})", now, StallSeconds);
        }

        /// <summary>The attack is over: the pick is still held and its camera is back.</summary>
        private void RunReturn(GameHost host, Snapshot s, double now)
        {
            if (!InBattle(s)) return;
            var hud = BattleHudView.Current;
            if (hud == null) return;
            KeepBar(hud);
            var view = BattleData.Shared.View;
            var c = hud.Cameras;
            if (view.ActingActor != BattleView.NoActor) { Watch(c, "a turn after the attack plays", now); return; }
            if (c.Pick != _held)
            {
                Finish(false, $"the pick was dropped {(_pickDropped ? "while" : "after")} the attack played: pick {c.Pick}, wanted {_held}");
                return;
            }
            if (c.Pending || c.Showing != _held)
            {
                Progress($"the pick's return: pending {c.Pending}, showing {c.Showing} (wanted {_held})", now, StallSeconds);
                return;
            }
            if (_backAt < 0) _backAt = now;
            if (Talking(host, s, now)) return;
            if (!Idle(s)) { Progress("the command window after the attack", now, SlowSeconds); return; }
            if (!hud.CameraBar.Drawn || hud.CameraBar.Indicator != "Camera " + (_held + 1).ToString(CultureInfo.InvariantCulture) + " / " + c.Shots.Count)
            {
                Finish(false, $"after the attack the toolbar should read 'Camera {_held + 1} / {c.Shots.Count}': drawn {hud.CameraBar.Drawn}, '{hud.CameraBar.Indicator}'");
                return;
            }
            if (!_sawAction) { Finish(false, "no action played: nothing to check the pick's return against"); return; }
            if (!_actionCamera)
            {
                Finish(false, "the attack played without its own camera taking over: a shot of the list showed all through it");
                return;
            }
            _pick = _held;
            _asked = false;
            _holdUntil = now + HoldSeconds;
            Next(Phase.Auto, now);
        }

        /// <summary>Auto: the game's bytes go back, and its own camera returns.</summary>
        private void RunAuto(GameHost host, Snapshot s, double now)
        {
            if (!InBattle(s) || Talking(host, s, now)) return;
            var hud = BattleHudView.Current;
            if (hud == null) return;
            KeepBar(hud);
            if (!Idle(s)) { Progress("the command window", now, SlowSeconds); return; }
            var c = hud.Cameras;
            if (!_asked)
            {
                if (now < _holdUntil) return;
                // the held camera is back where it was, by the game's own camera too
                if (!Settled(s, c, false)) return;
                _restores = c.Restores;
                _want = BattleCameraBar.Auto;
                hud.CameraBar.Step(host.Game, 0);
                _asked = true;
                return;
            }
            if (c.Pick >= 0 || c.Written || c.Pending || c.Showing != c.GameShot)
            {
                Progress($"auto: pick {c.Pick}, written {c.Written}, pending {c.Pending}, showing {c.Showing} (the game's own {c.GameShot})", now, StallSeconds);
                return;
            }
            if (c.Restores != _restores + 1)
            {
                Finish(false, $"auto should put the game's bytes back once: restores {c.Restores}, were {_restores}");
                return;
            }
            if (!hud.CameraBar.Drawn || hud.CameraBar.Indicator != "Camera · auto")
            {
                Finish(false, $"auto should read 'Camera · auto': drawn {hud.CameraBar.Drawn}, '{hud.CameraBar.Indicator}'");
                return;
            }
            Debug.Log("ffx cameras: auto brought the game's own camera back, nothing left written");
            _pick = BattleCameraBar.Auto;
            _asked = false;
            _count = 0;
            _holdUntil = now + HoldSeconds;
            Next(Phase.Again, now);
        }

        /// <summary>The ring runs on: a step takes the first camera (checked against its known place), and auto works again.</summary>
        private void RunAgain(GameHost host, Snapshot s, double now)
        {
            if (!InBattle(s) || Talking(host, s, now)) return;
            var hud = BattleHudView.Current;
            if (hud == null) return;
            KeepBar(hud);
            if (!Idle(s)) { Progress("the command window", now, SlowSeconds); return; }
            // the first step leaves auto, whose camera is checked as it leaves
            if (!StepAndCheck(host, s, now, _count == 0 ? 1 : 0, _count == 1)) return;
            _count++;
            if (_count < 2) return;
            var c = hud.Cameras;
            string summary = $"{c.Name}: {c.Shots.Count} cameras ({_names}); {_steps} picks showed again where each was learned"
                + (_drawnChecks > 0 ? $" (the scene's camera followed {_drawnChecks} times, moving {(_drawnMin * 100).ToString("F0", CultureInfo.InvariantCulture)}-{(_drawnMax * 100).ToString("F0", CultureInfo.InvariantCulture)}% of the game's)" : "")
                + $"; the attack took {(_actionEnd - _actionAt).ToString("F1", CultureInfo.InvariantCulture)} s"
                + $" with its own camera {(_actionCamera ? "showing meanwhile" : "not seen")}"
                + $"; camera {_held + 1} was back {Math.Max(0, _backAt - _actionEnd).ToString("F2", CultureInfo.InvariantCulture)} s after it ended"
                + "; auto restored the game's own camera (restores +1); a step works again"
                + (_byDevice > 0 ? $"; {_byDevice} step(s) came from the key and the pad's L3 pressed on devices the check added" : "");
            _clipOn = false;
            if (_clip != null) { _finish = true; StartCoroutine(DrainAndFinish(summary)); return; }
            Finish(true, summary + SummaryShots());
        }

        /// <summary>While an action plays: the pick stays held, and the action's own camera (no shot of the list) shows.</summary>
        private void Watch(BattleCameras c, string key, double now)
        {
            if (c.Pick != _held && !_pickDropped)
            {
                _pickDropped = true;
                Debug.Log($"ffx cameras: the pick changed while an action played: pick {c.Pick} (held {_held}), showing {c.Showing},"
                    + $" file '{c.Name}', serial {c.Serial}, age {c.Age}, writes {c.Writes}, restores {c.Restores}, requests {c.Requests},"
                    + $" pending {c.Pending}, written {c.Written}, list {c.HasList}, why {c.NoShots}");
            }
            if (c.Showing < 0) _actionCamera = true;
            Progress(key, now, SlowSeconds);
        }

        private IEnumerator RecordClip()
        {
            var eof = new WaitForEndOfFrame();
            while (_clipOn && _clip != null)
            {
                yield return eof;
                if (!_clipOn || _clip == null) break;
                QualitySettings.vSyncCount = 0;
                Application.targetFrameRate = 60;
                _clip.Frame(GameHost.Instance?.View.Current?.Update ?? 0);
            }
        }

        private IEnumerator DrainAndFinish(string summary)
        {
            double deadline = Time.realtimeSinceStartupAsDouble + 20;
            while (_clip != null && _clip.Pending > 0 && Time.realtimeSinceStartupAsDouble < deadline) yield return null;
            summary += SummaryShots() + $"; clip {_clip?.Frames ?? 0} frame(s), {_clip?.Skipped ?? 0} skipped";
            _clip?.Close();
            _clip = null;
            _finish = false;
            Finish(true, summary);
        }

        private string SummaryShots() => _shots > 0 ? $"; {_shots} picture(s) in {_shotDir}" : "";

        // ---- the helpers -------------------------------------------------------------------------------------------

        /// <summary>The game waits for a command: its window open at the top, nobody acting, no message window.</summary>
        private static bool Idle(Snapshot s)
        {
            var m = s.Menus;
            return m.BattleWindow != 0 && m.BattleDepth == 0 && !m.BattleTarget.Open
                && BattleData.Shared.View.ActingActor == BattleView.NoActor && s.Messages.Count == 0;
        }

        /// <summary>A message window: confirm it. True while one is open.</summary>
        private bool Talking(GameHost host, Snapshot s, double now)
        {
            if (s.Messages.Count == 0) return false;
            Tap(host, s, Confirm, now, 0.45);
            Progress($"a message window ({s.Messages.Count})", now, SlowSeconds);
            return true;
        }

        private bool InBattle(Snapshot s)
        {
            if (s.World.Battle) return true;
            Finish(false, $"the battle ended during {_phase} (step {_count})");
            return false;
        }

        /// <summary>The same state for longer than <paramref name="limit"/> is stuck.</summary>
        private bool Progress(string key, double now, double limit)
        {
            if (key != _lastKey) { _lastKey = key; _stepAt = now; return true; }
            if (now - _stepAt <= limit) return true;
            Finish(false, $"stuck in {_phase} for {(now - _stepAt).ToString("F1", CultureInfo.InvariantCulture)} s: {key}");
            return false;
        }

        private void Next(Phase phase, double now)
        {
            _phase = phase;
            _lastKey = "";
            _stepAt = now;
        }

        /// <summary>With the toolbar pinned (from the second round on) it stays open, as a click on the indicator leaves it.</summary>
        private void KeepBar(BattleHudView hud)
        {
            if (_pinBar) hud.CameraBar.OpenBar(true);
        }

        /// <summary>
        /// The picture of the camera that arrived. It is taken once the shot has shown through the hold, never on the
        /// frame it appears: a screenshot of that frame was black in one run (the scene not drawn yet after a far
        /// cut), while the frames around it, recorded at 60 fps, all showed the shot.
        /// </summary>
        private void Snap(BattleHudView hud)
        {
            if (!_shotDue) return;
            _shotDue = false;
            Picture(hud, _phase == Phase.Learn);
        }

        private void Picture(BattleHudView hud, bool clean)
        {
            var c = hud.Cameras;
            if (clean)
            {
                // a picture of the camera alone
                ScreenCapture.CaptureScreenshot(ShotPath(_want.ToString(CultureInfo.InvariantCulture) + "-" + Safe(c.Shots[_want].Name)));
                _shots++;
                return;
            }
            // then the toolbar open, as a click leaves it, on the first camera of the second round
            if (_barShot || _want < 0) return;
            _barShot = true;
            ScreenCapture.CaptureScreenshot(ShotPath(_want.ToString(CultureInfo.InvariantCulture) + "-" + Safe(c.Shots[_want].Name) + "-toolbar"));
            _shots++;
        }

        private string ShotPath(string name) => Path.Combine(_shotDir, $"cameras-{_tag}-{name}-{_look}.png");

        private static string Safe(string name)
        {
            foreach (char c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '-');
            return name.Replace(' ', '-');
        }

        /// <summary>Where the scene's camera is (its world matrix's position, <c>Camera.World</c>).</summary>
        private static Vector3 Drawn(Snapshot s)
        {
            var w = s.Camera.World;
            return new Vector3(w[8], w[9], w[10]);
        }

        private static bool Near(Vector3 a, Vector3 b, float limit) => Vector3.Distance(a, b) < limit;

        private void Tap(GameHost host, Snapshot s, int key, double now, double gap)
        {
            if (now < _nextTap || unchecked(s.Update - _tapAt) < 8) return;
            host.TapUpdates(key, 2);
            _tapAt = s.Update;
            _nextTap = now + gap;
        }

        private void TapSettled(GameHost host, Snapshot s, Menus m, int key, double now)
        {
            if (now < _nextTap || unchecked(s.Update - _tapAt) < 8) return;
            string seen = $"{m.BattleCharacter}/{m.BattleDepth}/{m.BattleCursor}/{m.BattleTarget.Open}";
            bool settled = seen == _menuSeen;
            _menuSeen = seen;
            _nextTap = now + 0.55;
            if (key == Confirm && !settled) return;
            host.TapUpdates(key, 1);
            _tapAt = s.Update;
        }

        private void Finish(bool ok, string why)
        {
            if (_finish) return;
            _finish = true;
            DropDevices();
            _phase = Phase.Done;
            Debug.Log($"ffx selftest: {(ok ? "PASS" : "FAIL")} (selftest-battle-cameras: {why})");
            Application.Quit(ok ? 0 : 1);
        }
    }
}
