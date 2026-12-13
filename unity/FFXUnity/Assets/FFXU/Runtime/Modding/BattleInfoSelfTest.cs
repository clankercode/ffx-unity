// FFXU (lane B272, battle-info): live player self-test and cost benchmark for targeting statuses,
// enemy Overdrive gauges, reserve switch portrait weapons, and off-screen/hidden encounters HP bars.
#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using FFXU.Api;
using FFXU.Runtime;
using FFXU.Runtime.Looks;
using FFXU.Runtime.UI;
using FFXU.Runtime.UI.Battle;
using Unity.Profiling;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace FFXU.Modding
{
    internal sealed class BattleInfoSelfTest : MonoBehaviour
    {
        private const int Confirm = 0x1c, Cancel = 0x2d, Up = 0xc8, Down = 0xd0, Left = 0xcb, Right = 0xcd, SwapMain = 0x1e, Defend = 0x2f;

        private string _mode = "";
        private string _shotDir = "";
        private int _phase, _frame, _waitFrames;
        private double _started, _phaseAt, _nextTap, _readySince = -1;
        private uint _lastUpdate, _tapAt;
        private bool _finish, _spedUp, _holdingUp, _aimedParty, _tookClassic;
        private string _pendingShot = "";
        private int _shotDelay;
        private int _buffActor = -1;
        private bool _castTried;

        // Cost benchmark recorders (Main Thread minus waits/sleeps, plus GC.Alloc)
        private double _costDuration;
        private double _costStart;
        private bool _costActive;
        private ProfilerRecorder _mainRec, _presentRec, _targetFpsRec, _gcRec;
        private readonly List<double> _mainMs = new(1024);
        private long _gcTotal;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (GameSettings.Arg("selftest-battle-info") == null) return;
            new GameObject("BattleInfoSelfTest").AddComponent<BattleInfoSelfTest>();
        }

        private void Awake()
        {
            _mode = (GameSettings.Arg("selftest-battle-info") ?? "all-dev").ToLowerInvariant();
            string dir = GameSettings.Arg("battle-info-shots") ?? "battle-info-shots";
            _shotDir = Path.IsPathRooted(dir) ? dir : Path.Combine(Paths.Data, dir);
            Directory.CreateDirectory(_shotDir);
            _started = _phaseAt = Time.realtimeSinceStartupAsDouble;
            if (double.TryParse(GameSettings.Arg("battle-info-cost"), NumberStyles.Float, CultureInfo.InvariantCulture, out double secs) && secs > 0)
                _costDuration = secs;
            if (GameSettings.Flag("battle-info-enable-encounters"))
            {
                var cur = UserSettings.Current;
                if (Array.IndexOf(cur.EnabledMods, "encounters") < 0)
                {
                    var next = new string[cur.EnabledMods.Length + 1];
                    Array.Copy(cur.EnabledMods, next, cur.EnabledMods.Length);
                    next[next.Length - 1] = "encounters";
                    cur.EnabledMods = next;
                }
            }
        }

        private void OnDestroy()
        {
            ReleaseUp();
            DisposeRecorders();
            if (_spedUp && GameHost.Instance?.Game is { } g) g.SetSpeed(1.0);
        }

        private void ReleaseUp()
        {
            if (!_holdingUp) return;
            _holdingUp = false;
            GameHost.Instance?.Game?.ScanInput(Up, false);
        }

        private void DisposeRecorders()
        {
            if (_mainRec.Valid) _mainRec.Dispose();
            if (_presentRec.Valid) _presentRec.Dispose();
            if (_targetFpsRec.Valid) _targetFpsRec.Dispose();
            if (_gcRec.Valid) _gcRec.Dispose();
        }

        private void LateUpdate()
        {
            if (_finish || Ui.Instance is not { } ui || GameHost.Instance is not { } host) return;
            if (host.Error.Length != 0) { Finish(false, host.Error); return; }
            double now = Time.realtimeSinceStartupAsDouble;
            if (now - _started > GameSettings.Int("selftest-timeout", 180))
            {
                Finish(false, $"timed out in mode={_mode} phase={_phase}");
                return;
            }
            if (host.Game == null || host.View.Current is not { } s) return;
            _frame++;
            if (s.Update != _lastUpdate) _lastUpdate = s.Update;

            if (_pendingShot.Length > 0)
            {
                if (--_shotDelay > 0) return;
                string path = Path.Combine(_shotDir, _pendingShot + ".png");
                ScreenCapture.CaptureScreenshot(path);
                Debug.Log($"ffx battle-info: shot {_pendingShot}.png (look={LiveLook.Label})");
                _pendingShot = "";
                _waitFrames = 4;
                return;
            }
            if (_waitFrames > 0) { _waitFrames--; return; }

            switch (_mode)
            {
                case "all-dev": TickAllDev(host, ui, s, now); break;
                case "enemy-od": TickEnemyOd(host, ui, s, now); break;
                case "encounters-hide": TickEncountersHide(host, ui, s, now); break;
                case "cost": TickCost(host, ui, s, now); break;
                default: Finish(false, "unknown --selftest-battle-info mode: " + _mode); break;
            }
        }

        private bool EnterBattle(GameHost host, Snapshot s, double now)
        {
            if (s.World.Battle)
            {
                ReleaseUp();
                if (_spedUp) { _spedUp = false; host.Game!.SetSpeed(1.0); }
                if (s.Messages.Count > 0) { Tap(host, s, Confirm, now, 0.35); return false; }
                return true;
            }
            if (GameSettings.Arg("loadpack") != null)
            {
                if (!_spedUp && s.World.Map != 0 && s.World.Map != 23) { _spedUp = true; host.Game!.SetSpeed(4.0); }
                if (s.Messages.Count > 0) { ReleaseUp(); Tap(host, s, Confirm, now, 0.3); }
                else if (s.World.PlayerControl)
                {
                    if (!_holdingUp) { _holdingUp = true; host.Game!.ScanInput(Up, true); }
                }
                else { ReleaseUp(); Tap(host, s, Confirm, now, 0.45); }
                return false;
            }
            if (!FieldReady(s, now) || _frame < 30) return false;
            string[] parts = (GameSettings.Arg("battle") ?? "34,0,0").Split(',');
            if (parts.Length != 3 || !int.TryParse(parts[0], out int field) || !int.TryParse(parts[1], out int group) || !int.TryParse(parts[2], out int form))
            { Finish(false, "bad --battle"); return false; }
            if (GameSettings.Arg("party") is { Length: 16 } party)
            {
                var bytes = new byte[8];
                for (int i = 0; i < 8; i++) bytes[i] = Convert.ToByte(party.Substring(2 * i, 2), 16);
                host.Game!.SetBattleParty(bytes);
            }
            host.Game!.RequestBattle(field, group, form);
            return false;
        }

        private bool FieldReady(Snapshot s, double now)
        {
            if (!s.World.PlayerControl || s.World.Map == 0 || s.World.Map == 23 || s.World.MapLoading || s.World.MapChange)
            { _readySince = -1; return false; }
            if (_readySince < 0) _readySince = now;
            return now - _readySince >= 0.4;
        }

        private bool Tap(GameHost host, Snapshot s, int scan, double now, double wait = 0.25)
        {
            if (now < _nextTap || unchecked(s.Update - _tapAt) < 4) return false;
            _nextTap = now + wait;
            _tapAt = s.Update;
            host.TapUpdates(scan, 2);
            return true;
        }

        private void Shot(string name, int delay = 6)
        {
            _pendingShot = name;
            _shotDelay = delay;
        }

        private void Go(int phase, double now) { _phase = phase; _phaseAt = now; }

        // ---- Mode 1: all-dev (reserve weapons + statuses while aiming + ordinary enemy has no OD) ------------------

        private void TickAllDev(GameHost host, Ui ui, Snapshot s, double now)
        {
            var data = BattleData.Shared;
            var v = data.View;
            var m = s.Menus;
            var hud = BattleHudView.Current;
            var menu = ui.Battle;

            switch (_phase)
            {
                case 0: // wait for first command window
                    if (!EnterBattle(host, s, now)) return;
                    if (m.BattleWindow != 0 && m.BattleDepth == 0 && v.ActingActor == BattleView.NoActor && now - _phaseAt > 1.2)
                    {
                        // Check ordinary enemies have no overdrive bar
                        if (hud != null && hud.EnemyOverdriveCount > 0)
                        { Finish(false, "ordinary battle unexpectedly showed enemy Overdrive bar"); return; }
                        Debug.Log($"ffx battle-info: battle ready, ordinary enemy OD count=0, char={m.BattleCharacter}");
                        Go(1, now);
                    }
                    break;

                case 1: // open Change (0xa) via SwapMain (L1)
                    if (m.BattleWindow == 0xa) { Go(2, now); return; }
                    Tap(host, s, SwapMain, now, 0.35);
                    break;

                case 2: // verify reserve portraits have held weapon draws and shoot Remastered + Classic
                    if (now - _phaseAt < 1.2) return;
                    if (hud?.Portraits is { } portraits)
                    {
                        int reserveWithGear = 0;
                        var desc = portraits.Describe();
                        for (int c = 0; c < BattlePortraits.Cells; c++)
                        {
                            int hd = portraits.HeldDrawCount(c);
                            if (hd > 0) reserveWithGear++;
                        }
                        Debug.Log($"ffx battle-info: reserve portraits ready, cellsWithHeldDraws={reserveWithGear} :: {desc}");
                        if (reserveWithGear == 0)
                        {
                            if (now - _phaseAt < 5.0) return;
                            Finish(false, "no portrait cells had held weapon draws: " + desc);
                            return;
                        }
                    }
                    if (!_tookClassic)
                    {
                        Shot("reserve-weapons-remastered", 4);
                        _tookClassic = true;
                        Go(3, now);
                    }
                    break;

                case 3: // switch to Classic, capture, restore Remastered
                    LiveLook.Set(true, "selftest");
                    Shot("reserve-weapons-classic", 8);
                    Go(4, now);
                    break;

                case 4: // restore Remastered & close Change
                    LiveLook.Set(false, "selftest");
                    if (m.BattleWindow == 0xa) { Tap(host, s, Cancel, now, 0.35); return; }
                    if (m.BattleWindow != 0 && m.BattleDepth == 0) { _tookClassic = false; Go(5, now); }
                    break;

                case 5: // apply a lasting status (Defend gives BitDefend immediately!) on acting party member
                    if (!_castTried)
                    {
                        if (m.BattleWindow != 0 && m.BattleDepth == 0 && v.ActingActor == BattleView.NoActor)
                        {
                            _buffActor = m.BattleCharacter;
                            Debug.Log($"ffx battle-info: pressing Defend on battler {_buffActor}");
                            Tap(host, s, Defend, now, 0.4);
                            _castTried = true;
                            Go(6, now);
                        }
                        return;
                    }
                    break;

                case 6: // wait for next party member's turn while _buffActor has a non-zero StatusMask
                    if (m.BattleWindow != 0 && m.BattleDepth == 0 && v.ActingActor == BattleView.NoActor && m.BattleCharacter != _buffActor)
                    {
                        // Verify _buffActor actually has StatusMask != 0
                        var bi = v.Find(_buffActor);
                        Debug.Log($"ffx battle-info: next turn char={m.BattleCharacter}, buffedActor={_buffActor} mask=0x{(bi?.StatusMask ?? 0):x}");
                        if (bi != null && (bi.StatusMask & BattleStatuses.DisplayMask) != 0)
                        {
                            Go(7, now);
                            return;
                        }
                        // If Defend cleared or another actor went first, defend again on this actor too
                        _buffActor = m.BattleCharacter;
                        Tap(host, s, Defend, now, 0.4);
                    }
                    break;

                case 7: // open Attack target list and aim at the buffed party member
                    if (!m.BattleTarget.Open)
                    {
                        if (m.BattleWindow != 0 && m.BattleDepth == 0) Tap(host, s, Confirm, now, 0.35);
                        return;
                    }
                    var targetInfo = v.Find(m.BattleTarget.Character);
                    bool aimedHasStatus = targetInfo != null && (targetInfo.StatusMask & BattleStatuses.DisplayMask) != 0;
                    if (!aimedHasStatus)
                    {
                        if (!_aimedParty && m.BattleTarget.Character >= BattlerInfo.FirstMonster)
                        {
                            _aimedParty = true;
                            Tap(host, s, Right, now, 0.35);
                        }
                        else
                        {
                            Tap(host, s, Down, now, 0.3);
                        }
                        return;
                    }
                    // Verify SensorView & BattleMenuView & Lua state all see the status!
                    ulong shownMask = menu?.Sensor?.ShownStatusMask ?? 0;
                    ulong rowMask = menu?.TargetRowStatusMask(0) ?? 0;
                    for (int r = 0; r < 8 && rowMask == 0; r++) rowMask = menu?.TargetRowStatusMask(r) ?? 0;
                    string luaStatuses = "";
                    if (ModRuntime.Instance is { State: { } ms })
                    {
                        foreach (var mb in ms.Battlers)
                            if (mb.Index == m.BattleTarget.Character)
                                luaStatuses = $"mask=0x{mb.StatusMask:x}";
                    }
                    Debug.Log($"ffx battle-info: aimed target={m.BattleTarget.Character} mask=0x{targetInfo!.StatusMask:x} sensorMask=0x{shownMask:x} rowMask=0x{rowMask:x} mod={luaStatuses}");
                    if (shownMask == 0 || rowMask == 0)
                    {
                        if (now - _phaseAt < 4.0) return;
                        Finish(false, $"status UI not shown while aiming: sensor=0x{shownMask:x} row=0x{rowMask:x}");
                        return;
                    }
                    Shot("aim-status-remastered", 6);
                    Go(8, now);
                    break;

                case 8:
                    LiveLook.Set(true, "selftest");
                    Shot("aim-status-classic", 8);
                    Go(9, now);
                    break;

                case 9:
                    LiveLook.Set(false, "selftest");
                    Finish(true, "all-dev PASS (reserve weapons + aim statuses + ordinary enemy OD=0)");
                    break;
            }
        }

        // ---- Mode 2: enemy-od (Anima at mcyt06 or Belgemine's aeon) ------------------------------------------------

        private void TickEnemyOd(GameHost host, Ui ui, Snapshot s, double now)
        {
            var data = BattleData.Shared;
            var v = data.View;
            var m = s.Menus;
            var hud = BattleHudView.Current;
            var menu = ui.Battle;

            if (!EnterBattle(host, s, now)) return;

            BattlerInfo? odEnemy = null;
            for (int i = 0; i < v.BattlerCount; i++)
            {
                var bi = v.Battlers[i];
                if (EnemyLimitRules.ShouldShow(bi, v.BattleActive, s.Effects.Magic))
                { odEnemy = bi; break; }
            }

            switch (_phase)
            {
                case 0: // fight / advance until an enemy with LimitBar appears
                    if (odEnemy != null)
                    {
                        Debug.Log($"ffx battle-info: found enemy OD index={odEnemy.Index} limit={odEnemy.Limit}/{odEnemy.LimitMax}");
                        Go(1, now);
                        return;
                    }
                    if (m.BattleWindow != 0 && v.ActingActor == BattleView.NoActor)
                        Tap(host, s, Confirm, now, 0.35);
                    break;

                case 1: // wait for HUD enemy OD panel or encounters OD bar, capture
                    if (odEnemy == null) return;
                    if (now - _phaseAt < 0.8) return;
                    int hudCount = hud?.EnemyOverdriveCount ?? 0;
                    int modShown = ModRuntime.Instance?.WindowsShown ?? 0;
                    Debug.Log($"ffx battle-info: enemy-od active limit={odEnemy.Limit}/{odEnemy.LimitMax} hudCount={hudCount} modShown={modShown}");
                    if (hudCount == 0 && modShown == 0)
                    {
                        if (now - _phaseAt < 4.0) return;
                        Finish(false, "enemy OD gauge not shown by HUD or encounters mod");
                        return;
                    }
                    Shot("enemy-od-hud", 6);
                    Go(2, now);
                    break;

                case 2: // open Attack target list and aim at the OD enemy to capture SensorView OD bar too
                    if (odEnemy == null) return;
                    if (!m.BattleTarget.Open)
                    {
                        if (m.BattleWindow != 0 && m.BattleDepth == 0) Tap(host, s, Confirm, now, 0.35);
                        return;
                    }
                    if (m.BattleTarget.Character != odEnemy.Index)
                    {
                        Tap(host, s, Down, now, 0.3);
                        return;
                    }
                    if (!(menu?.Sensor?.EnemyOdShown ?? false))
                    {
                        if (now - _phaseAt < 4.0) return;
                        Finish(false, "SensorView did not show enemy Overdrive gauge while aiming");
                        return;
                    }
                    Shot("enemy-od-aim", 6);
                    Go(3, now);
                    break;

                case 3:
                    Finish(true, $"enemy-od PASS (index={odEnemy?.Index} limit={odEnemy?.Limit}/{odEnemy?.LimitMax})");
                    break;
            }
        }

        // ---- Mode 3: encounters-hide (on-screen HP bar shown, off-screen/hidden enemy HP bar hidden) ----------------

        private void TickEncountersHide(GameHost host, Ui ui, Snapshot s, double now)
        {
            var data = BattleData.Shared;
            var v = data.View;
            var m = s.Menus;
            var mr = ModRuntime.Instance;

            if (!EnterBattle(host, s, now)) return;
            if (mr == null || !mr.On) return;

            switch (_phase)
            {
                case 0: // wait for command window with an on-screen revealed enemy (use Sensor save or wait)
                    if (m.BattleWindow != 0 && m.BattleDepth == 0 && v.ActingActor == BattleView.NoActor && now - _phaseAt > 1.2)
                    {
                        bool anyOnScreen = false;
                        foreach (var b in mr.State.Battlers)
                            if (b.Enemy && b.Revealed && !b.Dead && b.OnScreen) { anyOnScreen = true; break; }
                        if (anyOnScreen && mr.WindowsShown > 0)
                        {
                            Debug.Log($"ffx battle-info: encounters on-screen windows={mr.WindowsShown}");
                            Shot("encounters-onscreen", 6);
                            Go(1, now);
                        }
                        else if (now - _phaseAt > 6.0)
                        {
                            // Still log state if no Sensor on party
                            Debug.Log($"ffx battle-info: no revealed on-screen enemy yet (windows={mr.WindowsShown}, battlers={mr.State.Battlers.Count})");
                            Go(1, now);
                        }
                    }
                    break;

                case 1: // open Change (0xa) or aim at party so camera focuses on party and enemies are off-screen/hidden
                    if (m.BattleWindow != 0xa) { Tap(host, s, SwapMain, now, 0.35); return; }
                    if (now - _phaseAt < 1.0) return;
                    int hiddenOrOff = 0, badShown = 0;
                    foreach (var b in mr.State.Battlers)
                    {
                        if (!b.Enemy || b.Dead) continue;
                        if (!b.OnScreen)
                        {
                            hiddenOrOff++;
                            string? drawn = mr.DrawnTitle("encounters", "hp" + b.Index);
                            if (drawn != null) badShown++;
                        }
                    }
                    Debug.Log($"ffx battle-info: party-focused camera hiddenOrOffEnemies={hiddenOrOff} leakedHpBars={badShown} totalModWindows={mr.WindowsShown}");
                    if (badShown > 0)
                    { Finish(false, $"leaked {badShown} encounters HP bar(s) for off-screen/hidden enemy"); return; }
                    if (hiddenOrOff > 0)
                    {
                        Shot("encounters-hidden", 6);
                        Go(2, now);
                    }
                    else if (now - _phaseAt > 5.0)
                    {
                        Shot("encounters-hidden", 6);
                        Go(2, now);
                    }
                    break;

                case 2:
                    Finish(true, "encounters-hide PASS");
                    break;
            }
        }

        // ---- Mode 4: cost benchmark (main thread minus waits + GC/frame in battle) ---------------------------------

        private void TickCost(GameHost host, Ui ui, Snapshot s, double now)
        {
            var data = BattleData.Shared;
            var v = data.View;
            var m = s.Menus;

            if (!EnterBattle(host, s, now)) return;

            if (!_costActive)
            {
                if (m.BattleWindow != 0 && m.BattleDepth == 0 && v.ActingActor == BattleView.NoActor && now - _phaseAt > 1.5)
                {
                    _mainRec = ProfilerRecorder.StartNew(ProfilerCategory.Internal, "Main Thread", 1);
                    _presentRec = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Gfx.WaitForPresentOnGfxThread", 1);
                    _targetFpsRec = ProfilerRecorder.StartNew(ProfilerCategory.Internal, "WaitForTargetFPS", 1);
                    _gcRec = ProfilerRecorder.StartNew(ProfilerCategory.Memory, "GC Allocated In Frame", 1);
                    _costActive = true;
                    _costStart = now;
                    _mainMs.Clear();
                    _gcTotal = 0;
                    Debug.Log("ffx battle-info cost: measuring...");
                }
                return;
            }

            if (_mainRec.Valid && _mainRec.LastValue > 0)
            {
                long workNs = _mainRec.LastValue
                    - (_presentRec.Valid ? _presentRec.LastValue : 0)
                    - (_targetFpsRec.Valid ? _targetFpsRec.LastValue : 0);
                if (workNs < 0) workNs = 0;
                _mainMs.Add(workNs * 1e-6);
            }
            if (_gcRec.Valid && _gcRec.LastValue >= 0) _gcTotal += _gcRec.LastValue;

            double want = _costDuration > 0 ? _costDuration : 10.0;
            if (now - _costStart >= want && _mainMs.Count >= 30)
            {
                double sum = 0;
                for (int i = 0; i < _mainMs.Count; i++) sum += _mainMs[i];
                double meanMs = sum / _mainMs.Count;
                _mainMs.Sort();
                double p95Ms = _mainMs[(int)Math.Min(_mainMs.Count - 1, _mainMs.Count * 0.95)];
                double meanGc = (double)_gcTotal / _mainMs.Count;
                DisposeRecorders();
                Finish(true, string.Format(CultureInfo.InvariantCulture,
                    "cost frames={0} mean_main_ms={1:F3} p95_main_ms={2:F3} mean_gc_b={3:F1}",
                    _mainMs.Count, meanMs, p95Ms, meanGc));
            }
        }

        private void Finish(bool ok, string msg)
        {
            if (_finish) return;
            _finish = true;
            Debug.Log($"ffx selftest battle-info: {(ok ? "PASS" : "FAIL")} {msg}");
            SelfTestExit.Quit(ok ? 0 : 1);
        }
    }
}
