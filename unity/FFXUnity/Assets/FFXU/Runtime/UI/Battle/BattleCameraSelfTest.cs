#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using FFXU.Api;
using FFXU.Runtime.UI.Battle.Overdrive;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using Unity.Profiling;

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
    /// With <c>--camera-cost=SECONDS</c> instead of the flag it measures what the toolbar costs (<see cref="MeasureCost"/>).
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
        /// <summary>
        /// The cost check's phases, in one battle that waits for a command: the setting off, on (the indicator), on
        /// with the bar open, and off again (the two off phases bracket the on ones).
        /// </summary>
        private static readonly (string Name, bool On, bool Bar)[] CostPhases =
            { ("off-1", false, false), ("on", true, false), ("on-bar", true, true), ("off-2", false, false) };

        private enum Phase { Start, Wait, Learn, Verify, Attack, Return, Auto, Again, Cost, Done }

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
        /// <summary>How the Input System treated the background before the check (it is put back when the check ends).</summary>
        private InputSettings.BackgroundBehavior _background;
        /// <summary>Once, while a step asked on a device of the check's has not arrived: what became of the device.</summary>
        private string _deviceNote = "";
        private float _drawnMin = float.MaxValue, _drawnMax;
        private uint _lastUpdate, _restores;
        private string _lastKey = "", _shotDir = "", _clipDir = "", _tag = "", _look = "remastered", _menuSeen = "";
        /// <summary>The cost check (<c>--camera-cost=SECONDS</c>): how long each phase is measured; 0: the check itself runs.</summary>
        private double _costSeconds;
        private Vector3? _startEye, _lastPlace, _lastDrawn;
        private readonly StringBuilder _names = new();
        private FrameClip? _clip;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (!GameSettings.Flag("selftest-battle-cameras") && GameSettings.Arg("selftest-battle-cameras") == null
                && GameSettings.Arg("camera-cost") == null) return;
            new GameObject("Battle camera check").AddComponent<BattleCameraSelfTest>();
        }

        private void Awake()
        {
            _started = _updateAt = _stepAt = Time.realtimeSinceStartupAsDouble;
            _look = GameSettings.ForceClassic ? "classic" : "remastered";
            _tag = GameSettings.Arg("camera-tag") ?? "";
            // The window can lose the desktop's focus while the check runs (2026-12-06: two other players opened beside
            // it on test-box, and the first run failed at its first step). The Input System then disables its devices, and
            // the key and the pad's L3 pressed on the check's devices never arrive. For the check they arrive as a focused
            // player's do: FFXU's --assume-focus keeps the toolbar looking, and this keeps the Input System listening.
            _background = InputSystem.settings.backgroundBehavior;
            InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            // the cost check: 2 to 40 s a phase (8)
            if (GameSettings.Arg("camera-cost") != null)
                _costSeconds = Math.Clamp(double.TryParse(GameSettings.Arg("camera-cost"), NumberStyles.Float, CultureInfo.InvariantCulture, out double seconds) ? seconds : 8, 2, 40);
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

        private void OnDestroy()
        {
            _clip?.Close();
            InputSystem.settings.backgroundBehavior = _background;
        }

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
                case Phase.Cost: break; // the cost check's own routine drives (MeasureCost)
            }
        }

        private void RunStart(GameHost host, Snapshot s, double now)
        {
            if (_costSeconds > 0 && BattleCameraBar.Forced != null)
            {
                Finish(false, "the cost check switches the setting itself: give it neither --battle-cameras nor --selftest-battle-cameras");
                return;
            }
            if (_costSeconds > 0) UserSettings.Current.BattleCameras = true;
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
            if (_costSeconds > 0) { Next(Phase.Cost, now); StartCoroutine(MeasureCost()); return; }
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
                if (_deviceNote.Length == 0 && (_testKeys != null || _testPad != null))
                {
                    bool keys = _testKeys != null, pad = _testPad != null;
                    _deviceNote = keys
                        ? $"; the key on the check's keyboard (enabled {_testKeys!.enabled}, current {Keyboard.current == _testKeys}, the window focused {Application.isFocused})"
                        : $"; L3 on the check's pad (enabled {_testPad!.enabled}, current {Gamepad.current == _testPad}, the window focused {Application.isFocused})";
                }
                Progress($"step to {_want}: pick {c.Pick}, pending {c.Pending}, showing {c.Showing}{_deviceNote}", now, StallSeconds);
                return false;
            }
            _deviceNote = "";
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

        // ---- the cost check ----------------------------------------------------------------------------------------

        /// <summary>
        /// <c>--camera-cost=SECONDS</c> (<c>docs/lanes/RULES.md</c>: frame time is the work, not the gap). In one
        /// battle that waits for a command, four phases (<see cref="CostPhases"/>), each measured SECONDS after 1.5 s
        /// with the frames uncapped (a capped frame's sleep hides a cost). Each frame gives the main thread's time less
        /// its waits (the limiter's sleep, the present waits), the render thread's and the GPU's; each is logged as
        /// mean, p95 and p99, the time between frames beside them. The setting is switched in memory as Settings ›
        /// Game's row switches it (nothing is saved). Then the toolbar's own code is timed on its own (<see
        /// cref="OwnCost"/>). Run it on test-box with <c>--exclusive</c> and cite the run's GPU line with its numbers.
        /// </summary>
        private IEnumerator MeasureCost()
        {
            var hud = BattleHudView.Current!;
            var host = GameHost.Instance!;
            bool saved = UserSettings.Current.BattleCameras;
            int vsync = QualitySettings.vSyncCount, cap = Application.targetFrameRate;
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = -1;
            var r = new CostRecorders
            {
                Main = Recorder("CPU Main Thread Frame Time"), Wait = Recorder("CPU Main Thread Present Wait Time"),
                GfxWait = Recorder("Gfx.WaitForPresentOnGfxThread"), FrameRate = Recorder("WaitForTargetFPS"),
                Render = Recorder("CPU Render Thread Frame Time"), Gpu = Recorder("GPU Frame Time"),
            };
            var phases = new List<(string Name, bool On, CostSamples Samples)>();
            string? failure = null;
            try
            {
                foreach (var (name, setting, bar) in CostPhases)
                {
                    UserSettings.Current.BattleCameras = setting;
                    hud.CameraBar.OpenBar(false);
                    // woken again, the module reads the battle anew and places the game's camera once it has stood still
                    double deadline = Time.realtimeSinceStartupAsDouble + 10;
                    while (failure == null && setting && !(hud.CameraBar.Drawn && hud.Cameras.Auto && hud.Cameras.Showing == hud.Cameras.GameShot))
                    {
                        if (Time.realtimeSinceStartupAsDouble > deadline) failure = $"{name}: the toolbar was not drawn again (drawn {hud.CameraBar.Drawn}, showing {hud.Cameras.Showing}, the game's own {hud.Cameras.GameShot})";
                        yield return null;
                    }
                    if (failure != null) break;
                    hud.CameraBar.OpenBar(bar);
                    yield return new WaitForSecondsRealtime(1.5f);
                    var samples = new CostSamples();
                    double end = Time.realtimeSinceStartupAsDouble + _costSeconds;
                    while (Time.realtimeSinceStartupAsDouble < end)
                    {
                        yield return null;
                        if (host.View.Current is not { } s) continue;
                        samples.Take(s, hud, r);
                    }
                    phases.Add((name, setting, samples));
                    Debug.Log("ffx camera-cost: " + samples.Line(name, _costSeconds));
                }
            }
            finally
            {
                r.Stop();
                QualitySettings.vSyncCount = vsync;
                Application.targetFrameRate = cap;
                UserSettings.Current.BattleCameras = saved;
                hud.CameraBar.OpenBar(false);
            }
            if (failure == null)
                foreach (var (name, _, samples) in phases)
                {
                    // a phase that measured something else is no baseline: the toolbar not as asked, or the game not waiting
                    if (!samples.AsAsked(name)) failure = $"{name}: the toolbar was drawn on {samples.Percent(samples.Drawn)} of frames and its bar open on {samples.Percent(samples.Open)}, the game waiting for a command on {samples.Percent(samples.Waiting)}";
                }
            if (failure != null) { Finish(false, "camera-cost: " + failure); yield break; }
            // off while nobody has read for a moment, then on again (the module wakes at the next boundary)
            UserSettings.Current.BattleCameras = false;
            yield return new WaitForSecondsRealtime(0.5f);
            string own = OwnCost(host, hud, false);
            UserSettings.Current.BattleCameras = true;
            double awake = Time.realtimeSinceStartupAsDouble + 10;
            while (!(hud.Cameras.HasList && hud.CameraBar.Drawn))
            {
                if (Time.realtimeSinceStartupAsDouble > awake) break;
                yield return null;
            }
            if (hud.Cameras.HasList) own += "; " + OwnCost(host, hud, true);
            else failure = "the list was not read back within 10 s of the setting switched on again";
            UserSettings.Current.BattleCameras = saved;
            Debug.Log("ffx camera-cost: the toolbar's own code: " + own);
            if (failure != null) { Finish(false, "camera-cost: " + failure); yield break; }
            var c = hud.Cameras;
            Finish(true, $"camera-cost: {c.Name} waiting for a command, {Screen.width}x{Screen.height}, {phases.Count} phases of {_costSeconds.ToString("F0", CultureInfo.InvariantCulture)} s uncapped:"
                + $" main-thread work {Averaged(phases, p => p.Work)}"
                + $"; render thread {Averaged(phases, p => p.Render)}"
                + $"; GPU {Averaged(phases, p => p.Gpu)}"
                + $"; the toolbar's own code {own}");
        }

        /// <summary>
        /// A counter's means over the phases, "off 6.120 ms, on 6.131 ms (+0.011), the bar open 6.140 ms (+0.020)":
        /// off is the mean of the two off phases, and the others' additions stand against it.
        /// </summary>
        private static string Averaged(List<(string Name, bool On, CostSamples Samples)> phases, Func<CostSamples, List<double>> list)
        {
            double off = 0, on = double.NaN, bar = double.NaN;
            int offs = 0;
            foreach (var (_, isOn, samples) in phases)
            {
                double v = CostSamples.Mean(list(samples));
                if (double.IsNaN(v)) return "n/a";
                if (isOn)
                {
                    if (samples.BarOpen) bar = v;
                    else on = v;
                }
                else { off += v; offs++; }
            }
            if (offs == 0 || double.IsNaN(on)) return "n/a";
            off /= offs;
            string delta(double v) => (v - off).ToString("+0.000;-0.000", CultureInfo.InvariantCulture);
            string ms(double v) => v.ToString("F3", CultureInfo.InvariantCulture) + " ms";
            return $"off {ms(off)}, on {ms(on)} ({delta(on)})" + (double.IsNaN(bar) ? "" : $", the bar open {ms(bar)} ({delta(bar)})");
        }

        /// <summary>
        /// The toolbar's own code on its own, the game waiting: per update what <see cref="BattleHudView"/> calls for it
        /// and per frame what it places, with the setting <paramref name="on"/>. The least of five batches (a
        /// collection in one would show in its time, not in the code's).
        /// </summary>
        private string OwnCost(GameHost host, BattleHudView hud, bool on)
        {
            UserSettings.Current.BattleCameras = on;
            var game = host.Game!;
            var s = host.View.Current!;
            var text = BattleData.Shared.Text!;
            // as BattleHudView calls them each update
            void Update()
            {
                hud.Cameras.Render(game, s, BattleCameras.Trace || BattleCameraBar.Enabled);
                hud.CameraBar.Render(s, game, BattleCameraBar.Enabled && text.BattleStatus(s).Length != 0);
            }
            // the least time and the least bytes of five batches: another thread's allocations in a batch only add
            double best = double.MaxValue;
            long least = long.MaxValue;
            const int updates = 1000;
            for (int batch = 0; batch < 5; batch++)
            {
                for (int i = 0; i < updates; i++) Update();
                long t0 = System.Diagnostics.Stopwatch.GetTimestamp(), b0 = Allocated();
                for (int i = 0; i < updates; i++) Update();
                double took = (System.Diagnostics.Stopwatch.GetTimestamp() - t0) * 1e6 / System.Diagnostics.Stopwatch.Frequency / updates;
                long allocated = Allocated() - b0;
                if (took < best) best = took;
                if (allocated >= 0 && allocated < least) least = allocated;
            }
            // per frame: the toolbar's place, as BattleHudView places it (no key or L3 is pressed)
            const int frames = 20000;
            for (int i = 0; i < 2000; i++) hud.CameraBar.Place(host);
            long f0 = System.Diagnostics.Stopwatch.GetTimestamp(), fb = Allocated();
            for (int i = 0; i < frames; i++) hud.CameraBar.Place(host);
            double perFrame = (System.Diagnostics.Stopwatch.GetTimestamp() - f0) * 1e6 / System.Diagnostics.Stopwatch.Frequency / frames;
            long frameBytes = Allocated() - fb;
            return FormattableString.Invariant(
                $"{(on ? "on" : "off")} {best:F2} us per update ({Bytes(least < 0 ? -1 : (least + updates / 2) / updates)}), {perFrame:F3} us per frame ({Bytes(frameBytes < 0 ? -1 : (frameBytes + frames / 2) / frames)})");
        }

        private static string Bytes(long bytes) => bytes < 0 ? "n/a" : bytes.ToString(CultureInfo.InvariantCulture) + " B";

        // Mono's GetAllocatedBytesForCurrentThread reads 0 in the players (it said "0 B" for a read that makes eleven
        // objects). Boehm's running total of bytes allocated (every thread, never decreases) is exact where the
        // player's Mono exports it (the Linux player does); -1 elsewhere, as Runtime/Look/LookTest.cs does.
        private static bool _boehm = Application.platform == RuntimePlatform.LinuxPlayer;

        [DllImport("libmonobdwgc-2.0.so", EntryPoint = "GC_get_total_bytes")]
        private static extern UIntPtr BoehmTotalBytes();

        private static long Allocated()
        {
            if (!_boehm) return -1;
            try { return (long)BoehmTotalBytes(); }
            catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { _boehm = false; return -1; }
        }

        /// <summary>One of the frame's counters: the render thread's and the main thread's (Render), or the limiter's sleep (Internal).</summary>
        private static ProfilerRecorder Recorder(string name)
        {
            try
            {
                return ProfilerRecorder.StartNew(name == "WaitForTargetFPS" ? ProfilerCategory.Internal : ProfilerCategory.Render, name);
            }
            catch (ArgumentException) { return default; }
        }

        private struct CostRecorders
        {
            internal ProfilerRecorder Main, Wait, GfxWait, FrameRate, Render, Gpu;

            internal void Stop()
            {
                if (Main.Valid) Main.Dispose();
                if (Wait.Valid) Wait.Dispose();
                if (GfxWait.Valid) GfxWait.Dispose();
                if (FrameRate.Valid) FrameRate.Dispose();
                if (Render.Valid) Render.Dispose();
                if (Gpu.Valid) Gpu.Dispose();
            }
        }

        /// <summary>
        /// One phase of the cost check: what was drawn and whether the game waited, and per frame the main thread's
        /// work (its time less its waits), that time and the waits, the render thread's time, the GPU's, and the time
        /// between frames.
        /// </summary>
        private sealed class CostSamples
        {
            private readonly List<double> _work = new(4096), _raw = new(4096), _wait = new(4096), _render = new(4096), _gpu = new(4096), _gap = new(4096);
            private uint _update;
            internal int Frames, Updates, Drawn, Open, Waiting;
            /// <summary>Whether the bar was open at all in the phase (the third phase pins it).</summary>
            internal bool BarOpen;
            internal List<double> Work => _work;
            internal List<double> Render => _render;
            internal List<double> Gpu => _gpu;

            /// <summary>The mean of a list, NaN when it is empty (a counter the player does not keep).</summary>
            internal static double Mean(List<double> values)
            {
                if (values.Count == 0) return double.NaN;
                double sum = 0;
                foreach (var v in values) sum += v;
                return sum / values.Count;
            }

            internal void Take(Snapshot s, BattleHudView hud, in CostRecorders r)
            {
                Frames++;
                if (s.Update != _update) { _update = s.Update; Updates++; }
                Drawn += hud.CameraBar.Drawn ? 1 : 0;
                Open += hud.CameraBar.Open ? 1 : 0;
                BarOpen |= hud.CameraBar.Open;
                Waiting += Idle(s) ? 1 : 0;
                _gap.Add(Time.unscaledDeltaTime * 1000.0);
                double main = Last(r.Main);
                if (main > 0)
                {
                    double wait = Math.Max(LastOrNothing(r.Wait), LastOrNothing(r.GfxWait)) + LastOrNothing(r.FrameRate);
                    _raw.Add(main);
                    _wait.Add(wait);
                    _work.Add(Math.Max(0.0, main - wait));
                }
                double render = Last(r.Render);
                if (render > 0) _render.Add(render);
                double gpu = Last(r.Gpu);
                if (gpu > 0) _gpu.Add(gpu);
            }

            /// <summary>The phase showed what it was meant to: the toolbar drawn (or not) and its bar open (or not) all through, and the game waiting.</summary>
            internal bool AsAsked(string name)
            {
                bool on = name == "on" || name == "on-bar", bar = name == "on-bar";
                return Frames > 0 && (on ? Drawn == Frames : Drawn == 0) && (bar ? Open == Frames : Open == 0) && Waiting >= Frames * 19 / 20;
            }

            internal string Percent(int part) => (100.0 * part / Math.Max(1, Frames)).ToString("F1", CultureInfo.InvariantCulture) + "%";

            internal string Line(string name, double seconds) => FormattableString.Invariant(
                $"{name} ({seconds:F0} s uncapped: {Frames} frames, {Updates} updates; the toolbar drawn on {Percent(Drawn)} of frames, its bar open on {Percent(Open)}, the game waiting on {Percent(Waiting)}):") + FormattableString.Invariant(
                $" mainWork {Stat(_work)}, mainRaw {Stat(_raw)}, wait {Stat(_wait)}, render {Stat(_render)}, gpu {Stat(_gpu)}, gap {Stat(_gap)} ({Screen.width}x{Screen.height})");

            /// <summary>The counter's last value in ms, negative without one.</summary>
            private static double Last(ProfilerRecorder r) => r.Valid && r.Count > 0 && r.LastValue > 0 ? r.LastValue * 1e-6 : -1;
            private static double LastOrNothing(ProfilerRecorder r) => r.Valid && r.Count > 0 && r.LastValue >= 0 ? r.LastValue * 1e-6 : 0;

            /// <summary>Mean, p95 and p99 of a phase's frames in ms.</summary>
            private static string Stat(List<double> values)
            {
                if (values.Count == 0) return "n/a";
                values.Sort();
                double mean = Mean(values);
                double p95 = values[Math.Min(values.Count - 1, (int)(values.Count * 0.95))];
                double p99 = values[Math.Min(values.Count - 1, (int)(values.Count * 0.99))];
                return FormattableString.Invariant($"mean {mean:F3} ms / p95 {p95:F3} ms / p99 {p99:F3} ms (n={values.Count})");
            }
        }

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
